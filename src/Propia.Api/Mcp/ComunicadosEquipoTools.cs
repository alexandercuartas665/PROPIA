using System.ComponentModel;
using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Application.Common;
using Propia.Application.Comunicaciones;
using Propia.Application.InfraestructuraIa;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using static Propia.Api.Mcp.McpEquipo;

namespace Propia.Api.Mcp;

/// <summary>
/// Comunicados por medio de Paty: carga un archivo adjunto (o un texto) como comunicado y lo deja programado. RN-05: la IA
/// no envia; propone con destinatarios, conteo y hora, y sale solo cuando la persona pulsa el boton.
/// </summary>
[McpServerToolType]
public sealed class ComunicadosEquipoTools
{
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);

    [McpServerTool(Name = "comunicado_crear")]
    [Description("Crea un comunicado a los residentes en Comunicaciones, con los archivos originales que adjunto el usuario (PDF, JPG, PNG), y lo programa o lo envia por correo y WhatsApp. Pregunta a quien va y cuando sale si el usuario no lo dijo. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> Crear(
        IComunicacionesService svc, IPatyContextoService paty, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Asunto, de 5 a 150 caracteres.")] string asunto,
        [Description("Texto corto que acompana al archivo: 2 a 4 frases en texto plano, con todas las tildes. Parrafos separados por una linea en blanco.")] string texto,
        CancellationToken ct,
        [Description("A quien va, solo lo que dijo el usuario. Un filtro por elemento: todos, propietarios, residentes, arrendatarios, torre 1, piso 3, unidad 1-0101, en mora, al dia, con acuerdo, etiqueta X. Filtros distintos se cruzan.")] List<string>? destinatarios = null,
        [Description("Cuando sale, solo lo que dijo el usuario: fecha y hora de Colombia yyyy-MM-dd HH:mm, 'ahora', o 'borrador' para dejarlo sin enviar.")] string? envio = null,
        [Description("adjuntoId de cada archivo que debe ir en el comunicado.")] List<Guid>? adjuntoIds = null,
        [Description("Circular, Aviso operativo, Anuncio general o Comunicado urgente.")] string tipo = "Circular",
        [Description("true si piden acuse de recibo.")] bool requiereAcuse = false,
        [Description("Si true (por defecto) solo propone. Pasa false para crearlo.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.Comunicaciones, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        if (!Guid.TryParse(http.HttpContext?.User.FindFirst("user_id")?.Value, out var usuario)) return Fail(dryRun, "Esta accion solo la hace el equipo dentro de PROPIA.");
        asunto = (asunto ?? "").Trim();
        if (asunto.Length is < 5 or > 150) return Fail(dryRun, "El asunto debe tener entre 5 y 150 caracteres.");
        texto = (texto ?? "").Trim();
        if (texto.Length < 20) return Fail(dryRun, "El texto del comunicado es muy corto: escribe al menos una frase.");
        if (Tipo(tipo) is not { } t) return Fail(dryRun, $"No existe el tipo '{tipo}'. Usa Circular, Aviso operativo, Anuncio general o Comunicado urgente.");

        // Cuando sale.
        DateTimeOffset? fecha = null;
        var cuando = Norm(envio);
        var (borrador, ahora) = (cuando is "borrador" or "enborrador", cuando is "ahora" or "ahoramismo" or "yamismo" or "ya" or "inmediato" or "deinmediato");
        if (cuando.Length == 0) return Fail(dryRun, "Falta saber cuando sale el comunicado. Pregunta la fecha y la hora, o si lo enviamos ya mismo o lo dejamos en borrador.");
        if (!borrador && !ahora)
        {
            if (!DateTime.TryParseExact(envio!.Trim(), new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "dd/MM/yyyy HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
                return Fail(dryRun, $"No entendi cuando sale ('{envio}'). Usa yyyy-MM-dd HH:mm; si falta la hora, preguntala.");
            fecha = new DateTimeOffset(f, Colombia);
            if (fecha <= DateTimeOffset.UtcNow.AddMinutes(5)) return Fail(dryRun, $"Esa hora ({Legible(fecha.Value)}) ya paso o esta a menos de 5 minutos. Pregunta otra, o si sale ya mismo.");
            if (fecha > DateTimeOffset.UtcNow.AddYears(1)) return Fail(dryRun, "Esa fecha es a mas de un ano. Confirma el ano con el usuario.");
        }
        // En la pantalla enviar y programar tambien es un permiso aparte.
        if (!borrador && await FaltaAsync(tenant, roles, http, ModuloCodigo.Comunicaciones, AccionPermiso.Aprobar, ct) is not null)
            return Fail(dryRun, "Tu rol puede redactar comunicados, pero no enviarlos ni programarlos. Puedo dejarlo en borrador para que lo envie quien tenga el permiso.");

        // A quien. En borrador es opcional: se elige despues en la pantalla.
        IReadOnlyList<AgregarSegmentoRequest> segmentos = Array.Empty<AgregarSegmentoRequest>();
        PreviewDestinatariosDto? alcance = null;
        if (!borrador || destinatarios is { Count: > 0 })
        {
            (segmentos, var error) = SegmentoDicho.Leer(destinatarios, await svc.GetSegmentoOpcionesAsync(ct));
            if (error is not null) return Fail(dryRun, error);
            alcance = await svc.AlcanceAsync(segmentos, ct);
            if (alcance.Total == 0 && !borrador) return Fail(dryRun, "Ninguno de esos destinatarios tiene correo ni WhatsApp autorizado, asi que no le llegaria a nadie. Diselo al usuario y pregunta si lo deja en borrador.");
        }

        // Los archivos: solo los que el propio usuario adjunto al chat.
        var archivos = new List<PatyArchivoOriginal>();
        foreach (var id in (adjuntoIds ?? new()).Distinct())
        {
            if (await paty.OriginalAsync(usuario, id, !dryRun, ct) is not { } a) return Fail(dryRun, "Ese archivo no esta adjunto en la conversacion. Usa el adjuntoId que aparece junto al documento.");
            if (a.Problema is not null) return Fail(dryRun, $"No puedo adjuntar '{a.Nombre}': {a.Problema}.");
            archivos.Add(a);
        }
        if (archivos.Count > ArchivoComunicado.Maximo) return Fail(dryRun, "Un comunicado admite maximo 5 archivos.");

        var para = segmentos.Count == 0 ? "sin destinatarios" : string.Join(" + ", segmentos.Select(s => SegmentoComunicado.Texto(s.Tipo, s.ValorJson)));
        var sale = borrador ? "queda en borrador" : ahora ? "sale en los proximos minutos" : "sale el " + Legible(fecha!.Value);
        var detalle = new
        {
            asunto,
            texto,
            tipo = NombreTipo(t),
            archivos = archivos.Select(a => a.Nombre),
            para,
            sale,
            personas = alcance?.Total,
            porCorreo = alcance?.PorCorreo,
            porWhatsapp = alcance?.PorWhatsapp,
            sinCorreoNiWhatsapp = alcance?.SinCanal,
            whatsapp = alcance?.AvisoWhatsapp is { } w ? "No sale por WhatsApp: " + w : null
        };
        if (dryRun)
        {
            var aviso = $"el asunto, el texto completo, los archivos, a quien va ({para}) y que {sale}";
            if (alcance is not null) aviso += $"; que le llega a {alcance.Total} personas ({alcance.PorCorreo} por correo, {alcance.PorWhatsapp} por WhatsApp)"
                + (alcance.SinCanal > 0 ? $" y que {alcance.SinCanal} quedan por fuera porque no tienen correo ni WhatsApp autorizado" : "")
                + (alcance.AvisoWhatsapp is null ? "" : $"; que por WhatsApp no sale porque {alcance.AvisoWhatsapp}");
            return Propuesta($"Comunicado listo para confirmar: {sale}.", aviso + ".", detalle);
        }

        // Confirmar dos veces no puede enviar dos veces a toda la comunidad.
        var hace = DateTimeOffset.UtcNow.AddMinutes(-15);
        if (await db.Comunicados.AsNoTracking().AnyAsync(c => c.CreadoPorUsuarioId == usuario && c.Asunto == asunto && c.CreatedAt > hace && c.Estado != EstadoComunicado.Cancelado, ct))
            return Fail(false, $"Ya creaste un comunicado con el asunto '{asunto}' hace un momento. Esta en Comunicaciones.");

        var html = string.Concat(texto.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(p => $"<p>{WebUtility.HtmlEncode(p.Trim()).Replace("\n", "<br>")}</p>"));
        Guid creado;
        try
        {
            var c = await svc.CrearBorradorAsync(new CrearBorradorRequest(null, t, asunto, html, null, requiereAcuse), ct);
            creado = c.Id;
        }
        catch (InvalidOperationException ex) { return Fail(false, ex.Message); }
        try
        {
            foreach (var s in segmentos) await svc.AgregarSegmentoAsync(creado, s, ct);
            foreach (var a in archivos) await svc.AdjuntarArchivoAsync(creado, a.Nombre, a.Contenido!, ct);
            if (!borrador) await svc.EnviarAsync(creado, new EnviarRequest(fecha), ct);
        }
        catch (InvalidOperationException ex)
        {
            return Hecho($"El comunicado '{asunto}' quedo en BORRADOR y NO se envio ni se programo: {ex.Message} Se puede terminar en Comunicaciones.", new { id = creado, estado = "Borrador" });
        }
        return Hecho($"Comunicado '{asunto}' creado con {archivos.Count} archivo(s): {sale}."
            + (borrador ? " Se termina y se envia desde Comunicaciones." : $" Le llega a {alcance!.Total} personas. Hasta que salga se puede cancelar en Comunicaciones."), new { id = creado, detalle });
    }

    private static TipoComunicadoBase? Tipo(string? s)
    {
        var q = Norm(s);
        return q.Contains("urgente") || q.Contains("emergencia") ? TipoComunicadoBase.ComunicadoUrgente
            : q.Contains("aviso") || q.Contains("operativo") ? TipoComunicadoBase.AvisoOperativo
            : q.Contains("anuncio") || q.Contains("general") ? TipoComunicadoBase.AnuncioGeneral
            : q.Length == 0 || q.Contains("circular") || q == "comunicado" ? TipoComunicadoBase.Circular
            : null;
    }

    private static string NombreTipo(TipoComunicadoBase t) => t switch
    {
        TipoComunicadoBase.AvisoOperativo => "Aviso operativo",
        TipoComunicadoBase.AnuncioGeneral => "Anuncio general",
        TipoComunicadoBase.ComunicadoUrgente => "Comunicado urgente",
        _ => "Circular"
    };

    private static string Legible(DateTimeOffset f)
        => f.ToOffset(Colombia).ToString("dddd d 'de' MMMM 'de' yyyy 'a las' h:mm tt", CultureInfo.GetCultureInfo("es-CO"));
}
