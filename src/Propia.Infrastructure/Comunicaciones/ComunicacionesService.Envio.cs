using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Propia.Application.Comunicaciones;
using Propia.Application.Notificaciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Comunicaciones;

/// <summary>
/// Envio real de los comunicados. Confirmar solo cambia el estado; los mensajes los manda EnvioComunicadosJob por pasadas
/// (RN-10). Cada persona recibe un enlace propio (/c/{token}) por correo y, si aplica, por WhatsApp. Un destinatario se toma
/// en la BD antes de enviarle: si el proceso se corta, se prefiere no enviarle a enviarle dos veces.
/// </summary>
public sealed partial class ComunicacionesService
{
    /// <summary>Un programado que se paso por mas de esto (proceso caido) no sale tarde: vuelve a borrador y se avisa.</summary>
    public static readonly TimeSpan ToleranciaProgramado = TimeSpan.FromHours(2);
    private const int MaxIntentos = 3;
    private const int MinutosEntreIntentos = 5;
    private static readonly TimeSpan TomadoSinCerrar = TimeSpan.FromMinutes(15);
    private const string SinAlcance = "Ninguno de los destinatarios elegidos tiene correo ni WhatsApp autorizado.";

    public async Task<bool> EnviarAsync(Guid id, EnviarRequest req, CancellationToken ct)
    {
        var c = await _db.Comunicados.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        AsegurarEditable(c);

        var ahora = DateTimeOffset.UtcNow;
        if (req.FechaProgramada is { } f && f <= ahora.AddMinutes(5))
            throw new InvalidOperationException("La fecha programada debe ser al menos 5 minutos en el futuro.");
        var segmentos = await _db.ComunicadoSegmentos.AsNoTracking().Where(s => s.ComunicadoId == id).ToListAsync(ct);
        if (segmentos.Count == 0) throw new InvalidOperationException("Define al menos un filtro de destinatarios.");
        if ((await AlcanceDeAsync(segmentos, ct)).Total == 0) throw new InvalidOperationException(SinAlcance);
        if (EnvioReal && BaseUrl() is null) throw new InvalidOperationException("Falta configurar la direcci\u00f3n p\u00fablica de PROPIA para armar los enlaces. Avisa a soporte.");

        if (req.FechaProgramada is { } fecha)
        {
            c.FechaProgramada = fecha.ToUniversalTime();
            c.Estado = EstadoComunicado.Programado;
            c.UpdatedAt = ahora;
            await _db.SaveChangesAsync(ct);
            return true;
        }
        if (!await IniciarEnvioAsync(id, c.Estado, segmentos, ct)) throw new InvalidOperationException("El comunicado cambi\u00f3 mientras lo enviabas. Vuelve a abrirlo.");
        await _db.Entry(c).ReloadAsync(ct);
        return true;
    }

    public async Task<int> ReenviarAPendientesAsync(Guid id, CancellationToken ct, bool soloSinEntregar = false)
    {
        var c = await _db.Comunicados.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null || c.Estado != EstadoComunicado.Enviado)
            throw new InvalidOperationException("Solo se puede reenviar un comunicado que ya termin\u00f3 de enviarse.");

        var pendientes = await _db.ComunicadoDestinatarios
            .Where(d => d.ComunicadoId == id && !_db.ComunicadoAcuses.Any(a => a.DestinatarioId == d.Id)
                && (!soloSinEntregar || d.EstadoEntrega == EstadoEntregaDestinatario.Fallido)).ToListAsync(ct);
        // Los comunicados de cuando el envio era simulado no tienen canales: se calculan ahora.
        if (pendientes.Any(d => d.Correo is null && d.Whatsapp is null))
        {
            var personas = (await ResolverDestinatariosAsync(new List<ComunicadoSegmento>(), ct)).ToDictionary(p => p.PersonaId);
            var conWa = (await CanalWhatsappAsync(ct)).Canal is not null;
            foreach (var d in pendientes.Where(d => d.Correo is null && d.Whatsapp is null))
                if (personas.TryGetValue(d.PersonaId, out var p))
                {
                    d.Correo = p.TieneCorreo ? EstadoCanalComunicado.Pendiente : null;
                    d.Whatsapp = conWa && p.RecibeWhatsapp ? EstadoCanalComunicado.Pendiente : null;
                }
        }
        pendientes = pendientes.Where(d => d.Correo is not null || d.Whatsapp is not null).ToList();
        if (pendientes.Count == 0) return 0;
        var ahora = DateTimeOffset.UtcNow;
        foreach (var d in pendientes)
        {
            if (d.Correo is not null) d.Correo = EstadoCanalComunicado.Pendiente;
            if (d.Whatsapp is not null) d.Whatsapp = EstadoCanalComunicado.Pendiente;
            d.Intentos = 0;
            d.ErrorEnvio = null;
            d.UpdatedAt = ahora;
            d.TokenExpiraAt = ahora.AddDays(TokenDiasExpiracion);
        }
        c.Estado = EstadoComunicado.Enviando;
        c.UpdatedAt = ahora;
        await _db.SaveChangesAsync(ct);
        return pendientes.Count;
    }

    // ===================== Proceso de envio =====================

    public async Task<EnvioPendientesDto> ProcesarPendientesAsync(TimeSpan tiempo, CancellationToken ct)
    {
        try { return await ProcesarAsync(tiempo, ct); }
        finally { _db.ChangeTracker.Clear(); }   // los estados se cambian directo en la BD: lo cargado antes quedo viejo
    }

    private async Task<EnvioPendientesDto> ProcesarAsync(TimeSpan tiempo, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var hasta = ahora + tiempo;
        int iniciados = 0, devueltos = 0, enviados = 0, fallidos = 0, completados = 0;

        var vencidos = await _db.Comunicados.AsNoTracking().Where(c => c.Estado == EstadoComunicado.Programado && c.FechaProgramada != null && c.FechaProgramada <= ahora)
            .Select(c => new { c.Id, c.FechaProgramada }).ToListAsync(ct);
        foreach (var v in vencidos)
        {
            if (v.FechaProgramada < ahora - ToleranciaProgramado)
            {
                if (await DevolverABorradorAsync(v.Id, "no sali\u00f3 a la hora programada", ct)) devueltos++;
                continue;
            }
            var segmentos = await _db.ComunicadoSegmentos.AsNoTracking().Where(s => s.ComunicadoId == v.Id).ToListAsync(ct);
            if (segmentos.Count == 0 || (await AlcanceDeAsync(segmentos, ct)).Total == 0)
            {
                if (await DevolverABorradorAsync(v.Id, "ninguno de sus destinatarios tiene correo ni WhatsApp autorizado", ct)) devueltos++;
            }
            else if (await IniciarEnvioAsync(v.Id, EstadoComunicado.Programado, segmentos, ct)) iniciados++;
        }

        var enCurso = await _db.Comunicados.AsNoTracking().Where(c => c.Estado == EstadoComunicado.Enviando).OrderBy(c => c.FechaEnvio).ToListAsync(ct);
        if (enCurso.Count == 0) return new(iniciados, devueltos, 0, 0, 0);
        if (EnvioReal && BaseUrl() is null) throw new InvalidOperationException("Comunicados: falta App:PublicBaseUrl; no se pueden armar los enlaces.");
        var tenantId = enCurso[0].TenantId;
        var copropiedad = await _db.Tenants.AsNoTracking().Where(t => t.Id == tenantId).Select(t => t.Nombre).FirstOrDefaultAsync(ct) ?? "Tu copropiedad";
        var (canal, _) = await CanalWhatsappAsync(ct);

        foreach (var c in enCurso)
        {
            await CerrarInterrumpidosAsync(c.Id, ct);
            var adjuntos = await _db.ComunicadoAdjuntos.AsNoTracking().Where(a => a.ComunicadoId == c.Id).OrderBy(a => a.CreatedAt).Select(a => a.NombreArchivo).ToListAsync(ct);
            // Tras un fallo se espera mas en cada intento: una caida corta del correo no quema los tres.
            var tras1 = DateTimeOffset.UtcNow.AddMinutes(-MinutosEntreIntentos);
            var tras2 = DateTimeOffset.UtcNow.AddMinutes(-2 * MinutosEntreIntentos);
            var pendientes = await _db.ComunicadoDestinatarios.AsNoTracking()
                .Where(d => d.ComunicadoId == c.Id && (d.Correo == EstadoCanalComunicado.Pendiente || d.Whatsapp == EstadoCanalComunicado.Pendiente))
                .Where(d => d.Intentos == 0 || (d.Intentos == 1 && d.UpdatedAt < tras1) || (d.Intentos > 1 && d.UpdatedAt < tras2))
                .OrderBy(d => d.Intentos).ThenBy(d => d.CreatedAt).Select(d => d.Id).ToListAsync(ct);
            foreach (var destinatario in pendientes)
            {
                if (DateTimeOffset.UtcNow >= hasta) break;
                var llego = await EnviarADestinatarioAsync(destinatario, new Mensaje(c, copropiedad, adjuntos), canal, ct);
                if (llego == true) enviados++;
                else if (llego == false) fallidos++;
            }
            var faltan = await _db.ComunicadoDestinatarios.AnyAsync(d => d.ComunicadoId == c.Id
                && (d.Correo == EstadoCanalComunicado.Pendiente || d.Correo == EstadoCanalComunicado.EnCurso
                    || d.Whatsapp == EstadoCanalComunicado.Pendiente || d.Whatsapp == EstadoCanalComunicado.EnCurso), ct);
            if (!faltan && await CompletarAsync(c, ct)) completados++;
            if (DateTimeOffset.UtcNow >= hasta) break;
        }
        return new(iniciados, devueltos, enviados, fallidos, completados);
    }

    /// <summary>Los que quedaron tomados porque el proceso murio a mitad del envio: no se repiten, quedan fallidos con el motivo.</summary>
    private Task<int> CerrarInterrumpidosAsync(Guid comunicadoId, CancellationToken ct)
    {
        var limite = DateTimeOffset.UtcNow - TomadoSinCerrar;
        return _db.ComunicadoDestinatarios.Where(d => d.ComunicadoId == comunicadoId && d.UpdatedAt < limite
                && (d.Correo == EstadoCanalComunicado.EnCurso || d.Whatsapp == EstadoCanalComunicado.EnCurso))
            .ExecuteUpdateAsync(s => s
                .SetProperty(d => d.Correo, d => d.Correo == EstadoCanalComunicado.EnCurso ? EstadoCanalComunicado.Fallido : d.Correo)
                .SetProperty(d => d.Whatsapp, d => d.Whatsapp == EstadoCanalComunicado.EnCurso ? EstadoCanalComunicado.Fallido : d.Whatsapp)
                .SetProperty(d => d.EstadoEntrega, d => d.FechaEntrega != null ? EstadoEntregaDestinatario.Entregado : EstadoEntregaDestinatario.Fallido)
                .SetProperty(d => d.ErrorEnvio, "El env\u00edo se interrumpi\u00f3 y no se sabe si lleg\u00f3."), ct);
    }

    /// <summary>Pasa el comunicado a Enviando y crea sus destinatarios, todo o nada. False = otro proceso ya lo tomo.</summary>
    private async Task<bool> IniciarEnvioAsync(Guid id, EstadoComunicado desde, List<ComunicadoSegmento> segmentos, CancellationToken ct)
    {
        var personas = await ResolverDestinatariosAsync(segmentos, ct);
        var (canal, _) = await CanalWhatsappAsync(ct);
        var destinos = personas.Select(p => (p.PersonaId, Correo: p.TieneCorreo, Wa: canal is not null && p.RecibeWhatsapp)).Where(p => p.Correo || p.Wa).ToList();
        var ahora = DateTimeOffset.UtcNow;
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var tomado = await _db.Comunicados.Where(c => c.Id == id && c.Estado == desde).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Estado, EstadoComunicado.Enviando).SetProperty(c => c.FechaEnvio, ahora)
            .SetProperty(c => c.TotalDestinatarios, destinos.Count).SetProperty(c => c.UpdatedAt, ahora), ct);
        if (tomado == 0) return false;
        foreach (var d in destinos)
            _db.ComunicadoDestinatarios.Add(new ComunicadoDestinatario
            {
                ComunicadoId = id,
                PersonaId = d.PersonaId,
                TokenExpiraAt = ahora.AddDays(TokenDiasExpiracion),
                Correo = d.Correo ? EstadoCanalComunicado.Pendiente : null,
                Whatsapp = d.Wa ? EstadoCanalComunicado.Pendiente : null
            });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<bool> DevolverABorradorAsync(Guid id, string motivo, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var n = await _db.Comunicados.Where(c => c.Id == id && c.Estado == EstadoComunicado.Programado).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Estado, EstadoComunicado.Borrador).SetProperty(c => c.FechaProgramada, (DateTimeOffset?)null).SetProperty(c => c.UpdatedAt, ahora), ct);
        if (n == 0) return false;
        var c = await _db.Comunicados.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        await AvisarAutorAsync(c, "Comunicado sin enviar", $"\u00ab{c.Asunto}\u00bb volvi\u00f3 a borrador: {motivo}. Rev\u00edsalo en Comunicaciones y progr\u00e1malo de nuevo.", null, ct);
        return true;
    }

    private async Task<bool> CompletarAsync(Comunicado c, CancellationToken ct)
    {
        var total = await _db.ComunicadoDestinatarios.CountAsync(d => d.ComunicadoId == c.Id, ct);
        var entregados = await _db.ComunicadoDestinatarios.CountAsync(d => d.ComunicadoId == c.Id && d.EstadoEntrega == EstadoEntregaDestinatario.Entregado, ct);
        var ahora = DateTimeOffset.UtcNow;
        var n = await _db.Comunicados.Where(x => x.Id == c.Id && x.Estado == EstadoComunicado.Enviando).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Estado, EstadoComunicado.Enviado).SetProperty(x => x.FechaCompletado, ahora).SetProperty(x => x.UpdatedAt, ahora)
            .SetProperty(x => x.TotalEntregados, entregados).SetProperty(x => x.TotalFallidos, total - entregados), ct);
        if (n == 0) return false;
        await AvisarAutorAsync(c, "Comunicado enviado", $"\u00ab{c.Asunto}\u00bb le lleg\u00f3 a {entregados} de {total} personas."
            + (entregados < total ? " En Comunicaciones puedes ver a qui\u00e9n no le lleg\u00f3 y por qu\u00e9." : ""), c.Id, ct);
        return true;
    }

    /// <summary>Aviso dentro de la app a quien lo creo. Un fallo aqui no cambia el envio.</summary>
    private async Task AvisarAutorAsync(Comunicado c, string asunto, string texto, Guid? origen, CancellationToken ct)
    {
        if (c.CreadoPorUsuarioId == Guid.Empty) return;
        try
        {
            await _notiDispatcher.EnviarAsync(new EnviarNotificacionRequest(Canal: CanalNotificacion.InApp, Cuerpo: texto, TenantId: c.TenantId,
                UsuarioDestinatarioId: c.CreadoPorUsuarioId, Asunto: asunto, ModuloOrigenCodigo: "2.14", EntidadOrigenId: origen), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log?.LogWarning(ex, "Comunicados: no se pudo avisar al autor de {Comunicado}", c.Id); }
    }

    // ===================== Un destinatario =====================

    private sealed record Mensaje(Comunicado Comunicado, string Copropiedad, IReadOnlyList<string> Adjuntos);

    /// <summary>True = le llego por algun canal; false = fallo (se reintenta o queda fallido); null = lo tomo otro proceso.</summary>
    private async Task<bool?> EnviarADestinatarioAsync(Guid id, Mensaje m, CanalWa? canal, CancellationToken ct)
    {
        var d = await _db.ComunicadoDestinatarios.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var porCorreo = d.Correo == EstadoCanalComunicado.Pendiente;
        var porWa = d.Whatsapp == EstadoCanalComunicado.Pendiente;
        var (correoTomado, waTomado) = (porCorreo ? EstadoCanalComunicado.EnCurso : d.Correo, porWa ? EstadoCanalComunicado.EnCurso : d.Whatsapp);
        var (intento, ahora) = (d.Intentos + 1, DateTimeOffset.UtcNow);
        // Se toma tal como se leyo: si otra instancia se adelanto, los intentos ya no coinciden y no se envia.
        var tomado = await _db.ComunicadoDestinatarios.Where(x => x.Id == id && x.Intentos == d.Intentos && (x.Correo == EstadoCanalComunicado.Pendiente || x.Whatsapp == EstadoCanalComunicado.Pendiente))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Correo, correoTomado).SetProperty(x => x.Whatsapp, waTomado)
                .SetProperty(x => x.Intentos, intento).SetProperty(x => x.UpdatedAt, ahora), ct);
        if (tomado == 0) return null;

        var p = await _db.Personas.AsNoTracking().Where(x => x.Id == d.PersonaId).Select(x => new { x.Nombres, x.Email }).FirstAsync(ct);
        var contactos = await _db.DirectorioContactos.AsNoTracking()
            .Where(x => x.EntidadTipo == EntidadDirectorio.Persona && x.EntidadId == d.PersonaId && x.Activo && (x.Tipo == TipoContacto.Email || x.Tipo == TipoContacto.Whatsapp))
            .OrderByDescending(x => x.EsPrincipal).Select(x => new { x.Tipo, x.Valor }).ToListAsync(ct);
        var correo = string.IsNullOrWhiteSpace(p.Email) ? contactos.FirstOrDefault(x => x.Tipo == TipoContacto.Email)?.Valor : p.Email;
        var numero = Telefono(contactos.FirstOrDefault(x => x.Tipo == TipoContacto.Whatsapp)?.Valor);
        var link = $"{BaseUrl()}/c/{d.Token}";

        var errores = new List<string>();
        async Task<EstadoCanalComunicado> PorAsync(string nombre, Func<Task<string?>> enviar)
        {
            string? error;
            try { error = EnvioReal ? await enviar() : null; }
            catch (Exception ex)
            {
                _log?.LogWarning(ex, "Comunicados: fallo el envio por {Canal} al destinatario {Destinatario}", nombre, id);
                error = "no se pudo enviar.";
            }
            if (error is null) return EstadoCanalComunicado.Enviado;
            errores.Add($"{nombre}: {error}");
            return intento >= MaxIntentos ? EstadoCanalComunicado.Fallido : EstadoCanalComunicado.Pendiente;
        }

        if (porCorreo) d.Correo = await PorAsync("Correo", () => CorreoAsync(correo, p.Nombres, m, link, ct));
        if (porWa) d.Whatsapp = await PorAsync("WhatsApp", () => WhatsappAsync(canal, numero, p.Nombres, m, link, ct));
        var llego = d.Correo == EstadoCanalComunicado.Enviado || d.Whatsapp == EstadoCanalComunicado.Enviado;
        var cerrado = d.Correo != EstadoCanalComunicado.Pendiente && d.Whatsapp != EstadoCanalComunicado.Pendiente;
        var entrega = llego || d.FechaEntrega is not null ? EstadoEntregaDestinatario.Entregado : cerrado ? EstadoEntregaDestinatario.Fallido : EstadoEntregaDestinatario.Pendiente;
        var fechaEntrega = d.FechaEntrega ?? (llego ? DateTimeOffset.UtcNow : null);
        var detalle = errores.Count > 0 ? string.Join(" ", errores) : EnvioReal ? null : "En desarrollo no se env\u00edan mensajes.";
        if (detalle?.Length > 300) detalle = detalle[..300];
        var cierre = DateTimeOffset.UtcNow;
        // Sin el token de cancelacion: lo que ya salio se anota aunque la app se este apagando.
        await _db.ComunicadoDestinatarios.Where(x => x.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.Correo, d.Correo).SetProperty(x => x.Whatsapp, d.Whatsapp).SetProperty(x => x.EstadoEntrega, entrega)
            .SetProperty(x => x.FechaEntrega, fechaEntrega).SetProperty(x => x.ErrorEnvio, detalle).SetProperty(x => x.UpdatedAt, cierre), CancellationToken.None);
        return llego;
    }

    private async Task<string?> CorreoAsync(string? para, string? nombre, Mensaje m, string link, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(para)) return "la persona ya no tiene correo.";
        if (_email is null) return "el correo saliente no est\u00e1 configurado.";
        var r = await _email.SendAsync(para.Trim(), $"{m.Copropiedad}: {m.Comunicado.Asunto}", HtmlCorreo(nombre, m, link), ct);
        if (r.Success) return null;
        // El detalle es de la plataforma (servidor, cuenta): queda en el log, no en la pantalla de la copropiedad.
        _log?.LogWarning("Comunicados: el correo del comunicado {Comunicado} no salio: {Error}", m.Comunicado.Id, r.Error);
        return "el servidor de correo no lo acept\u00f3. Revisa que la direcci\u00f3n est\u00e9 bien escrita.";
    }

    private static string HtmlCorreo(string? nombre, Mensaje m, string link)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var c = m.Comunicado;
        var resumen = c.CuerpoTextoPlano.StartsWith(c.Asunto, StringComparison.Ordinal) ? c.CuerpoTextoPlano[c.Asunto.Length..].Trim() : c.CuerpoTextoPlano.Trim();
        var adjuntos = m.Adjuntos.Count == 0 ? "" : $"<p style=\"color:#4b5563\">{(m.Adjuntos.Count == 1 ? "Documento adjunto" : "Documentos adjuntos")}: <strong>{E(string.Join(", ", m.Adjuntos))}</strong></p>";
        return "<div style=\"font-family:Segoe UI,Arial,sans-serif;max-width:560px;margin:0 auto;color:#1f2937\">"
            + $"<p style=\"color:#6b7280;margin-bottom:4px\">{E(m.Copropiedad)}</p><h2 style=\"color:#111827;margin-top:0\">{E(c.Asunto)}</h2>"
            + $"<p>Hola {E(nombre)},</p><p>{E(resumen).Replace("\n", "<br>")}</p>{adjuntos}"
            + $"<p style=\"margin:28px 0\"><a href=\"{E(link)}\" style=\"background:#6D4FE3;color:#ffffff;padding:12px 22px;border-radius:8px;text-decoration:none;font-weight:600\">{(m.Adjuntos.Count == 0 ? "Leer el comunicado" : "Ver el comunicado y el documento")}</a></p>"
            + $"<p style=\"font-size:12px;color:#6b7280\">Si el bot\u00f3n no funciona, copia este enlace en tu navegador:<br>{E(link)}</p>"
            + $"<p style=\"font-size:12px;color:#6b7280;margin-top:28px\">Recibes este mensaje porque est\u00e1s registrado en {E(m.Copropiedad)}. El enlace es personal: no lo reenv\u00edes.</p></div>";
    }

    // ===================== WhatsApp =====================

    /// <summary>Plantilla null = linea sin plantillas (Evolution): sale el texto.</summary>
    private sealed record CanalWa(Guid LineaId, string? Plantilla, string Idioma);

    private async Task<(CanalWa? Canal, string? Motivo)> CanalWhatsappAsync(CancellationToken ct)
    {
        var plantilla = await _db.PlantillasWhatsApp.AsNoTracking()
            .Where(p => p.Name == PlantillaComunicado.Nombre && p.Activa && p.Estado == PlantillaWaEstado.Approved)
            .OrderByDescending(p => p.Language == "es").Select(p => new { p.WhatsAppLineId, p.Language }).FirstOrDefaultAsync(ct);
        if (plantilla is not null) return (new CanalWa(plantilla.WhatsAppLineId, PlantillaComunicado.Nombre, plantilla.Language), null);
        var lineas = await _db.WhatsAppLines.AsNoTracking().Where(l => l.Status == WhatsAppLineStatus.Connected).OrderBy(l => l.CreatedAt).Select(l => new { l.Id, l.Provider }).ToListAsync(ct);
        if (lineas.FirstOrDefault(l => l.Provider == WhatsAppProvider.Evolution) is { } libre) return (new CanalWa(libre.Id, null, "es"), null);
        return (null, lineas.Count == 0 ? "la copropiedad no tiene una l\u00ednea de WhatsApp conectada" : $"falta la plantilla aprobada {PlantillaComunicado.Nombre}");
    }

    private async Task<string?> WhatsappAsync(CanalWa? canal, string numero, string? nombre, Mensaje m, string link, CancellationToken ct)
    {
        if (_whatsapp is null || canal is null) return "la copropiedad ya no tiene c\u00f3mo enviar por WhatsApp.";
        if (numero.Length == 0) return "la persona ya no tiene WhatsApp.";
        var asunto = Espacios().Replace(m.Comunicado.Asunto, " ");   // Meta rechaza saltos de linea en las variables
        var quien = string.IsNullOrWhiteSpace(nombre) ? "vecino" : nombre.Trim();
        var texto = $"*{m.Copropiedad}*\nHola {quien}, hay un nuevo comunicado: {asunto}.\nL\u00e9elo aqu\u00ed: {link}";
        var r = canal.Plantilla is null
            ? await _whatsapp.SendTestAsync(canal.LineaId, numero, texto, ct)
            : await _whatsapp.SendTemplateAsync(canal.LineaId, numero, canal.Plantilla, canal.Idioma, new[] { quien, m.Copropiedad, asunto, link }, texto, ct);
        if (r.Ok) return null;
        _log?.LogWarning("Comunicados: el WhatsApp del comunicado {Comunicado} no salio: {Error}", m.Comunicado.Id, r.Error);
        return "WhatsApp no acept\u00f3 el mensaje. Revisa el n\u00famero y el estado de la l\u00ednea.";
    }

    /// <summary>Solo digitos; un celular colombiano de 10 digitos se completa con el indicativo 57.</summary>
    private static string Telefono(string? raw)
    {
        var d = new string((raw ?? "").Where(char.IsDigit).ToArray());
        return d.Length == 10 && d[0] == '3' ? "57" + d : d;
    }

    // ===================== Seguimiento y configuracion =====================

    private async Task<EnvioCanalesComunicadoDto> EnvioAsync(Guid id, CancellationToken ct)
    {
        var filas = await _db.ComunicadoDestinatarios.AsNoTracking().Where(d => d.ComunicadoId == id)
            .Select(d => new { d.Correo, d.Whatsapp, d.EstadoEntrega, d.ErrorEnvio, Nombre = d.Persona == null ? "" : d.Persona.Nombres + " " + d.Persona.Apellidos }).ToListAsync(ct);
        static bool Falta(EstadoCanalComunicado? e) => e is EstadoCanalComunicado.Pendiente or EstadoCanalComunicado.EnCurso;
        return new EnvioCanalesComunicadoDto(
            filas.Count(f => f.Correo == EstadoCanalComunicado.Enviado), filas.Count(f => f.Whatsapp == EstadoCanalComunicado.Enviado),
            filas.Count(f => Falta(f.Correo) || Falta(f.Whatsapp)),
            filas.Where(f => f.EstadoEntrega == EstadoEntregaDestinatario.Fallido).Select(f => new ComunicadoSinEntregarDto(f.Nombre.Trim(), f.ErrorEnvio)).OrderBy(f => f.NombreCompleto).ToList());
    }

    /// <summary>En desarrollo el correo saliente es real y las copias traen residentes reales: no se envia nada, salvo que se
    /// pida con Comunicados:EnviarEnDesarrollo=true.</summary>
    private bool EnvioReal => _env is null || !_env.IsDevelopment() || string.Equals(_config?["Comunicados:EnviarEnDesarrollo"], "true", StringComparison.OrdinalIgnoreCase);

    private string? BaseUrl()
    {
        var u = (_config?["App:PublicBaseUrl"] ?? "").Trim().TrimEnd('/');
        return Uri.TryCreate(u, UriKind.Absolute, out _) ? u : null;
    }

    // ===================== Archivo adjunto =====================

    public async Task<AdjuntoDto> AdjuntarArchivoAsync(Guid comunicadoId, string nombre, byte[] contenido, CancellationToken ct)
    {
        if (_storage is null) throw new InvalidOperationException("El almacenamiento de archivos no est\u00e1 disponible.");
        var tenantId = _tenantContext.CurrentTenantId ?? throw new InvalidOperationException("No hay copropiedad activa.");
        var c = await _db.Comunicados.AsNoTracking().FirstOrDefaultAsync(x => x.Id == comunicadoId, ct) ?? throw new InvalidOperationException("Comunicado no encontrado.");
        AsegurarEditable(c);
        if (contenido.LongLength > ArchivoComunicado.MaxBytes) throw new InvalidOperationException("El archivo pesa m\u00e1s de 10 MB.");
        // El tipo sale del contenido, no del nombre ni de lo que diga el navegador.
        if (ArchivoComunicado.Tipo(contenido) is not { } tipo) throw new InvalidOperationException("Solo se pueden adjuntar archivos PDF, JPG o PNG.");
        nombre = Path.GetFileName((nombre ?? "").Trim());
        if (nombre.Length == 0) nombre = "documento" + tipo.Extension;
        if (nombre.Length > 255) nombre = nombre[^255..];
        if (await _db.ComunicadoAdjuntos.CountAsync(a => a.ComunicadoId == comunicadoId, ct) >= ArchivoComunicado.Maximo) throw new InvalidOperationException("Un comunicado admite m\u00e1ximo 5 adjuntos.");
        using var ms = new MemoryStream(contenido);
        var url = await _storage.UploadAsync($"tenants/{tenantId:N}/comunicados/{comunicadoId:N}/{Guid.NewGuid():N}{tipo.Extension}", ms, tipo.Mime, ct);
        return await AgregarAdjuntoAsync(comunicadoId, new CrearAdjuntoRequest(nombre, tipo.Mime, contenido.LongLength, url), ct);
    }

    public async Task<ArchivoAdjuntoDto?> DescargarAdjuntoAsync(Guid comunicadoId, Guid adjuntoId, CancellationToken ct)
    {
        var a = await _db.ComunicadoAdjuntos.AsNoTracking().Where(x => x.Id == adjuntoId && x.ComunicadoId == comunicadoId)
            .Select(x => new { x.NombreArchivo, x.TipoMime, x.UrlStorage }).FirstOrDefaultAsync(ct);
        if (a is null || _storage?.KeyDe(a.UrlStorage) is not { } key) return null;
        return await _storage.DownloadAsync(key, ct) is { Length: > 0 } bytes ? new ArchivoAdjuntoDto(a.NombreArchivo, a.TipoMime, bytes) : null;
    }

    public async Task<ArchivoAdjuntoDto?> DescargarAdjuntoPublicoAsync(Guid token, Guid adjuntoId, CancellationToken ct)
    {
        if (await FilaPublicaAsync(token, ct) is not { } fila) return null;
        _tenantContext.SetTenant(fila.TenantIdCol);
        await _db.Database.CloseConnectionAsync();   // el interceptor aplica app.tenant_id al reabrir
        return await DescargarAdjuntoAsync(fila.ComunicadoId, adjuntoId, ct);
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Espacios();
}
