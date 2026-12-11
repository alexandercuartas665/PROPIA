using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Pqrsd;

// Particion de PqrsdService por area (clase parcial: comparte _db/_tenantContext/_http/_noti/_tareas/_membrete
// y los helpers transversales del archivo principal). Mismo comportamiento.
public partial class PqrsdService
{
    // Respuestas tipo correo (borradores enriquecidos), plantillas de respuesta y config del formulario publico.
    // ===================== Respuestas tipo correo (borradores con editor enriquecido) =====================

    public async Task<IReadOnlyList<PqrsdRespuestaDto>> ListarRespuestasAsync(Guid expedienteId, CancellationToken ct)
    {
        var respuestas = await _db.PqrsdRespuestas.AsNoTracking()
            .Where(r => r.ExpedienteId == expedienteId)
            .Include(r => r.Adjuntos)
            .Include(r => r.Destinatarios)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

        // Nombre del autor: resuelve por AutorUsuarioId (User -> Persona) para que salga en todas
        // las respuestas (incluidas las viejas sin AutorNombre guardado). Fallback: email o "Sistema".
        var autorNombres = await ResolverNombresUsuariosAsync(
            respuestas.Select(r => r.AutorUsuarioId).Where(g => g != Guid.Empty), ct);

        // Numero de version actual por respuesta (para el badge "vN"). Sin historial => 1.
        var respIds = respuestas.Select(r => r.Id).ToList();
        var verMax = await _db.PqrsdRespuestaVersiones.AsNoTracking()
            .Where(v => respIds.Contains(v.RespuestaId))
            .GroupBy(v => v.RespuestaId)
            .Select(g => new { RespuestaId = g.Key, Max = g.Max(x => x.Numero) })
            .ToDictionaryAsync(x => x.RespuestaId, x => x.Max, ct);

        return respuestas.Select(r => new PqrsdRespuestaDto(
            r.Id, r.Asunto, r.CuerpoHtml,
            !string.IsNullOrWhiteSpace(r.AutorNombre) ? r.AutorNombre
                : (r.AutorUsuarioId != Guid.Empty && autorNombres.TryGetValue(r.AutorUsuarioId, out var an) ? an : null),
            r.CreatedAt, r.Enviada, r.EnviadaAt,
            r.Adjuntos.OrderBy(a => a.CreatedAt).Select(a => new PqrsdAdjuntoDto(
                a.Id, a.NombreArchivo, a.TipoMime, a.TamanioBytes, a.UrlStorage, a.CreatedAt,
                null, a.SubidoPorUsuarioId == Guid.Empty ? null : a.SubidoPorUsuarioId, a.Texto, a.Compartido)).ToList(),
            r.Archivada, r.ArchivadaAt, verMax.GetValueOrDefault(r.Id, 1),
            r.Destinatarios.Select(d => new DestinatarioRespuestaDto(d.PersonaId, d.Nombre, d.Email, d.Telefono, d.EnviarCorreo, d.EnviarWhatsApp)).ToList(),
            r.NumeroRadicado))
            .ToList();
    }

    // Mapea las tarjetas de contacto del request a entidades. Un contacto puede llevar ambos canales.
    // Se conserva la tarjeta si al menos un canal activo tiene un dato valido (correo con '@' / telefono >=7 digitos).
    private static IEnumerable<PqrsdRespuestaDestinatario> MapDestinatarios(IEnumerable<DestinatarioRespuestaDto>? dtos)
    {
        if (dtos is null) yield break;
        foreach (var d in dtos)
        {
            var email = d.Email?.Trim();
            var tel = d.Telefono?.Trim();
            var digits = new string((tel ?? "").Where(char.IsDigit).ToArray());
            var emailOk = !string.IsNullOrWhiteSpace(email) && email.Contains('@');
            var telOk = digits.Length >= 7;

            var enviarCorreo = d.EnviarCorreo && emailOk;
            var enviarWa = d.EnviarWhatsApp && telOk;
            if (!enviarCorreo && !enviarWa) continue;   // tarjeta sin ningun canal utilizable

            yield return new PqrsdRespuestaDestinatario
            {
                PersonaId = d.PersonaId,
                Nombre = string.IsNullOrWhiteSpace(d.Nombre) ? null : d.Nombre.Trim(),
                Email = emailOk ? email! : "",
                Telefono = telOk ? digits : null,
                EnviarCorreo = enviarCorreo,
                EnviarWhatsApp = enviarWa
            };
        }
    }

    // Resuelve nombres legibles de usuarios (User.Id -> Persona "Nombres Apellidos", fallback email).
    private async Task<Dictionary<Guid, string>> ResolverNombresUsuariosAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        var res = new Dictionary<Guid, string>();
        if (ids.Count == 0) return res;
        var users = await _db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.PersonaId, u.Email })
            .ToListAsync(ct);
        var personaIds = users.Where(u => u.PersonaId != null).Select(u => u.PersonaId!.Value).Distinct().ToList();
        var personas = personaIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Personas.AsNoTracking().Where(p => personaIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => $"{p.Nombres} {p.Apellidos}".Trim(), ct);
        foreach (var u in users)
        {
            string? nombre = null;
            if (u.PersonaId is { } pid && personas.TryGetValue(pid, out var pn) && !string.IsNullOrWhiteSpace(pn))
                nombre = pn;
            nombre ??= u.Email;
            if (!string.IsNullOrWhiteSpace(nombre)) res[u.Id] = nombre!;
        }
        return res;
    }

    // Archiva/desarchiva una respuesta. Las archivadas salen de las tarjetas activas y van a la tabla de archivados.
    public async Task<bool> ArchivarRespuestaAsync(Guid expedienteId, Guid respuestaId, bool archivar, CancellationToken ct)
    {
        var r = await _db.PqrsdRespuestas.FirstOrDefaultAsync(x => x.Id == respuestaId && x.ExpedienteId == expedienteId, ct);
        if (r is null) return false;
        r.Archivada = archivar;
        r.ArchivadaAt = archivar ? DateTimeOffset.UtcNow : null;
        r.ArchivadaPorUsuarioId = archivar ? ActorActual().UsuarioId : null;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PqrsdRespuestaDto?> CrearRespuestaBorradorAsync(Guid expedienteId, CrearRespuestaBorradorRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.CuerpoHtml)) return null;
        var exp = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == expedienteId, ct);
        if (exp is null) return null;
        var (uid, _) = ActorActual();
        var nombre = await ResolverNombreActorAsync(ct);
        // G-13: el consecutivo de la respuesta se serializa por (tenant, anio) con un advisory lock
        // transaccional que toma GenerarNumeroRadicadoRespuestaAsync; exige esta transaccion abierta.
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var numeroRadicado = await GenerarNumeroRadicadoRespuestaAsync(ct);   // consecutivo propio de la respuesta
        var r = new PqrsdRespuesta
        {
            ExpedienteId = expedienteId,
            NumeroRadicado = numeroRadicado,
            Asunto = string.IsNullOrWhiteSpace(req.Asunto) ? null : req.Asunto.Trim(),
            CuerpoHtml = Common.HtmlSanitization.Clean(req.CuerpoHtml)!,  // S-19: sanear al guardar
            AutorUsuarioId = uid ?? Guid.Empty,
            AutorNombre = nombre
        };
        // v1: snapshot inicial del documento.
        r.Versiones.Add(new PqrsdRespuestaVersion
        {
            Numero = 1,
            CuerpoHtml = r.CuerpoHtml,
            Asunto = r.Asunto,
            AutorUsuarioId = r.AutorUsuarioId,
            AutorNombre = nombre
        });
        foreach (var dst in MapDestinatarios(req.Destinatarios)) r.Destinatarios.Add(dst);
        _db.PqrsdRespuestas.Add(r);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);   // G-13: libera el advisory lock del consecutivo
        return new PqrsdRespuestaDto(r.Id, r.Asunto, r.CuerpoHtml, r.AutorNombre, r.CreatedAt,
            r.Enviada, r.EnviadaAt, new List<PqrsdAdjuntoDto>(), false, null, 1,
            r.Destinatarios.Select(d => new DestinatarioRespuestaDto(d.PersonaId, d.Nombre, d.Email, d.Telefono, d.EnviarCorreo, d.EnviarWhatsApp)).ToList(),
            r.NumeroRadicado);
    }

    public async Task<PqrsdRespuestaDto?> ActualizarRespuestaBorradorAsync(Guid expedienteId, Guid respuestaId, CrearRespuestaBorradorRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.CuerpoHtml)) return null;
        var r = await _db.PqrsdRespuestas
            .Include(x => x.Adjuntos)
            .Include(x => x.Destinatarios)
            .FirstOrDefaultAsync(x => x.Id == respuestaId && x.ExpedienteId == expedienteId, ct);
        if (r is null || r.Enviada) return null;   // una respuesta ya enviada no se edita

        // Snapshot del estado previo antes de sobrescribir (para el historial de versiones).
        var oldCuerpo = r.CuerpoHtml;
        var oldAsunto = r.Asunto;

        r.Asunto = string.IsNullOrWhiteSpace(req.Asunto) ? null : req.Asunto.Trim();
        r.CuerpoHtml = Common.HtmlSanitization.Clean(req.CuerpoHtml)!;  // S-19: sanear al guardar

        var existentes = await _db.PqrsdRespuestaVersiones
            .Where(v => v.RespuestaId == r.Id).Select(v => v.Numero).ToListAsync(ct);
        int nextNum;
        if (existentes.Count == 0)
        {
            // Respuesta creada antes de existir el historial: siembra v1 con el estado previo.
            _db.PqrsdRespuestaVersiones.Add(new PqrsdRespuestaVersion
            {
                RespuestaId = r.Id,
                Numero = 1,
                CuerpoHtml = oldCuerpo,
                Asunto = oldAsunto,
                AutorUsuarioId = r.AutorUsuarioId,
                AutorNombre = r.AutorNombre
            });
            nextNum = 2;
        }
        else nextNum = existentes.Max() + 1;

        var (uid, _) = ActorActual();
        var editorNombre = await ResolverNombreActorAsync(ct);
        _db.PqrsdRespuestaVersiones.Add(new PqrsdRespuestaVersion
        {
            RespuestaId = r.Id,
            Numero = nextNum,
            CuerpoHtml = r.CuerpoHtml,
            Asunto = r.Asunto,
            AutorUsuarioId = uid ?? Guid.Empty,
            AutorNombre = editorNombre
        });

        // Reemplaza los destinatarios por los enviados (si el request los trae).
        if (req.Destinatarios is not null)
        {
            _db.PqrsdRespuestaDestinatarios.RemoveRange(r.Destinatarios);
            r.Destinatarios.Clear();
            // Por el DbSet y no por la navegacion: el Id ya viene asignado (BaseEntity) y, colgado de una respuesta que
            // YA existe, EF lo tomaba como modificado (UPDATE de 0 filas) y guardar la respuesta fallaba siempre.
            foreach (var dst in MapDestinatarios(req.Destinatarios))
            {
                dst.RespuestaId = r.Id;
                _db.PqrsdRespuestaDestinatarios.Add(dst);
            }
        }

        await _db.SaveChangesAsync(ct);
        return new PqrsdRespuestaDto(r.Id, r.Asunto, r.CuerpoHtml, r.AutorNombre, r.CreatedAt, r.Enviada, r.EnviadaAt,
            r.Adjuntos.OrderBy(a => a.CreatedAt).Select(a => new PqrsdAdjuntoDto(
                a.Id, a.NombreArchivo, a.TipoMime, a.TamanioBytes, a.UrlStorage, a.CreatedAt,
                null, a.SubidoPorUsuarioId == Guid.Empty ? null : a.SubidoPorUsuarioId, a.Texto, a.Compartido)).ToList(),
            r.Archivada, r.ArchivadaAt, nextNum,
            r.Destinatarios.Select(d => new DestinatarioRespuestaDto(d.PersonaId, d.Nombre, d.Email, d.Telefono, d.EnviarCorreo, d.EnviarWhatsApp)).ToList(),
            r.NumeroRadicado);
    }

    // Lista el historial de versiones de una respuesta (mas reciente primero).
    public async Task<IReadOnlyList<PqrsdRespuestaVersionDto>> ListarVersionesRespuestaAsync(Guid expedienteId, Guid respuestaId, CancellationToken ct)
    {
        var existe = await _db.PqrsdRespuestas.AsNoTracking()
            .AnyAsync(x => x.Id == respuestaId && x.ExpedienteId == expedienteId, ct);
        if (!existe) return Array.Empty<PqrsdRespuestaVersionDto>();

        var vs = await _db.PqrsdRespuestaVersiones.AsNoTracking()
            .Where(v => v.RespuestaId == respuestaId)
            .OrderByDescending(v => v.Numero)
            .ToListAsync(ct);
        var nombres = await ResolverNombresUsuariosAsync(vs.Select(v => v.AutorUsuarioId).Where(g => g != Guid.Empty), ct);
        return vs.Select(v => new PqrsdRespuestaVersionDto(
            v.Numero, v.Asunto, v.CuerpoHtml,
            !string.IsNullOrWhiteSpace(v.AutorNombre) ? v.AutorNombre
                : (v.AutorUsuarioId != Guid.Empty && nombres.TryGetValue(v.AutorUsuarioId, out var n) ? n : null),
            v.CreatedAt)).ToList();
    }

    // Compone el HTML del documento oficial (encabezado + cuerpo + pie) para vista previa o generacion de PDF.
    // Encabezado y pie = los PREDETERMINADOS de la copropiedad (Configuracion > Plantillas de documentos >
    // Encabezados y pies); el cuerpoHtml es el texto de la respuesta.
    public async Task<string?> ComponerDocumentoRespuestaAsync(Guid expedienteId, string cuerpoHtml, CancellationToken ct)
    {
        var exp = await _db.PqrsdExpedientes.AsNoTracking()
            .Include(e => e.TipoConfig)
            .Include(e => e.RadicadorPersona)
            .FirstOrDefaultAsync(e => e.Id == expedienteId, ct);
        if (exp is null) return null;

        var tenant = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == exp.TenantId, ct);
        if (tenant is null) return null;

        var tipoNombre = exp.TipoConfig?.Nombre ?? exp.Tipo.ToString();
        var destinatario = exp.IdentidadReservada
            ? "Identidad reservada"
            : exp.RadicadorPersona is null
                ? null
                : $"{exp.RadicadorPersona.Nombres} {exp.RadicadorPersona.Apellidos}".Trim();

        // Las plantillas suelen empezar con "Ciudad, fecha" y "Senor(a) Nombre": si la carta ya los trae, el membrete
        // no los repite.
        var inicio = ResumenPlano(cuerpoHtml, 400);
        var traeFecha = System.Text.RegularExpressions.Regex.IsMatch(inicio, @"\b\d{1,2} de \p{L}+ (de|del) \d{4}\b");
        var saluda = System.Text.RegularExpressions.Regex.IsMatch(inicio, @"\b(Se\u00f1or|Se\u00f1ora|Se\u00f1ores|Se\u00f1or\(a\))(?![\p{L}])",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (destinatario is not null && (saluda || inicio.Contains(destinatario, StringComparison.OrdinalIgnoreCase))) destinatario = null;

        var contenido = new Propia.Application.Documents.MembreteDocContenido(
            TipoBadge: "Respuesta PQRSD",
            RadicadoLabel: "Radicado",
            Radicado: exp.NumeroRadicado,
            Fecha: exp.RespuestaAdminAt ?? DateTimeOffset.UtcNow,
            CuerpoHtml: cuerpoHtml ?? "",
            DestinatarioNombre: destinatario,
            // Referencia del expediente (tipo) como linea del destinatario; el badge dice "Respuesta PQRSD".
            DestinatarioLinea: string.IsNullOrWhiteSpace(tipoNombre) ? null : $"Ref. {tipoNombre} - {exp.NumeroRadicado}",
            OmitirFecha: traeFecha);

        var gestorNombre = await ResolverNombreActorAsync(ct);
        // Mismo contexto (db + tenant) que este servicio: sin inyectarlo, para no cambiar su constructor.
        var membretes = new Plantillas.MembretesService(_db, _tenantContext);
        var (enc, pie) = await membretes.ParaDocumentoAsync(null,
            new Dictionary<string, string> { ["administrador.nombre"] = gestorNombre ?? "", ["gestor.nombre"] = gestorNombre ?? "" }, ct);
        return _membrete.Construir(tenant, contenido, enc, pie);
    }

    // ===================== Plantillas de respuesta (combinacion de correspondencia) =====================
    // El CRUD de plantillas vive ahora en el catalogo central (PlantillasDocumentoService, /api/plantillas).
    // PQRSD solo RESUELVE una plantilla de categoria "pqrsd" sobre un expediente.

    public async Task<string?> ResolverPlantillaAsync(Guid expedienteId, Guid plantillaId, CancellationToken ct)
    {
        var plantilla = await _db.PlantillasDocumento.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == plantillaId && p.Categoria == Application.Plantillas.PlantillasCatalogo.Pqrsd, ct);
        if (plantilla is null) return null;
        var exp = await _db.PqrsdExpedientes.AsNoTracking()
            .Include(e => e.Categoria).Include(e => e.TipoConfig).Include(e => e.RadicadorPersona)
            .FirstOrDefaultAsync(e => e.Id == expedienteId, ct);
        if (exp is null) return null;
        var tenant = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == exp.TenantId, ct);
        var gestorNombre = await ResolverNombreActorAsync(ct);
        var esCO = new System.Globalization.CultureInfo("es-CO");

        // 'unidadTorre' queda siempre vacio: ya no existe la entidad Torre. La variable de plantilla
        // {unidad.torre} sigue declarada por compatibilidad, pero resuelve a cadena vacia.
        string unidadNum = "", unidadTorre = "", propietario = "";
        // Identidad reservada: la unidad y su propietario delatan a quien denuncia; no salen en el documento.
        if (exp.UnidadPrivadaId is { } uid && !exp.IdentidadReservada)
        {
            var unidad = await _db.UnidadesPrivadas.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid, ct);
            if (unidad is not null) { unidadNum = unidad.Numero; }
            var propId = await _db.UnidadPersonas.AsNoTracking()
                .Where(up => up.UnidadId == uid && up.Rol == Domain.Enums.RolUnidadPersona.Propietario && up.PersonaId != null)
                .Select(up => up.PersonaId).FirstOrDefaultAsync(ct);
            if (propId is { } pid)
            {
                var prop = await _db.Personas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid, ct);
                if (prop is not null) propietario = $"{prop.Nombres} {prop.Apellidos}".Trim();
            }
        }

        var rad = exp.RadicadorPersona;
        var solNombre = exp.IdentidadReservada ? "(reservada)" : (rad is null ? "" : $"{rad.Nombres} {rad.Apellidos}".Trim());
        var solDoc = exp.IdentidadReservada ? "" : (rad?.Documento ?? "");

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["copropiedad.nombre"] = tenant?.Nombre ?? "",
            ["copropiedad.nit"] = tenant?.Nit ?? "",
            ["copropiedad.direccion"] = tenant?.Direccion ?? "",
            ["copropiedad.ciudad"] = tenant?.Ciudad ?? "",
            ["copropiedad.telefono"] = tenant?.TelefonoContacto ?? "",
            ["copropiedad.correo"] = tenant?.EmailContacto ?? "",
            ["radicado.numero"] = exp.NumeroRadicado,
            ["radicado.tipo"] = exp.TipoConfig?.Nombre ?? exp.Tipo.ToString(),
            ["radicado.categoria"] = exp.Categoria?.Nombre ?? "",
            ["radicado.fecha"] = HoraColombia(exp.CreatedAt).ToString("dd 'de' MMMM 'de' yyyy", esCO),
            ["radicado.estado"] = exp.Estado.ToString(),
            ["radicado.vencimiento"] = exp.FechaVencimiento.ToString("dd 'de' MMMM 'de' yyyy", esCO),
            ["solicitante.nombre"] = solNombre,
            ["solicitante.identificacion"] = solDoc,
            ["solicitante.correo"] = exp.IdentidadReservada ? "" : (rad?.Email ?? ""),
            ["solicitante.telefono"] = exp.IdentidadReservada ? "" : (rad?.Telefono ?? ""),
            ["usuario.nombre"] = solNombre,
            ["usuario.identificacion"] = solDoc,
            ["unidad.numero"] = unidadNum,
            ["unidad.torre"] = unidadTorre,
            ["unidad_privada.propietario"] = propietario,
            ["unidad.propietario"] = propietario,
            ["gestor.nombre"] = gestorNombre ?? "",
            // Dato comun del catalogo central: firmante del membrete; si no hay, quien responde.
            ["administrador.nombre"] = string.IsNullOrWhiteSpace(tenant?.MembreteFirmanteNombre) ? (gestorNombre ?? "") : tenant!.MembreteFirmanteNombre!,
            ["fecha.hoy"] = HoraColombia(DateTimeOffset.UtcNow).ToString("dd 'de' MMMM 'de' yyyy", esCO),
        };

        return System.Text.RegularExpressions.Regex.Replace(plantilla.CuerpoHtml, @"\{([a-zA-Z_]+\.[a-zA-Z_]+)\}", m =>
        {
            var key = m.Groups[1].Value;
            if (key.Equals("copropiedad.logo", StringComparison.OrdinalIgnoreCase) && tenant is not null) return Documents.MembreteTokens.LogoHtml(tenant);
            return map.TryGetValue(key, out var val) ? System.Net.WebUtility.HtmlEncode(val) : m.Value;
        });
    }

    // ---- Config del formulario publico (admin): campos opcionales + textos + orden de campos fijos ----
    // Claves canonicas de los campos FIJOS del formulario publico, en su orden por defecto.
    private static readonly string[] CamposFijosDefault =
        { "tipo", "categoria", "torre", "unidad", "tipoDoc", "documento", "nombres", "apellidos", "correo", "telefono", "descripcion" };

    // Campos FIJOS que la copropiedad puede ocultar en el formulario publico (Alex 2026-11-23). Torre/correo/
    // telefono se guardan en sus columnas Mostrar*; apellidos y tipoDoc en el JSON ("ocultos"). Tipo, categoria,
    // unidad, documento, nombres y descripcion siempre se piden (los exige RadicarPublicoAsync).
    private static readonly string[] CamposFijosOcultablesJson = { "apellidos", "tipoDoc" };

    private sealed record FormularioPublicoJson(List<string>? Orden, List<string>? Ocultos);

    // Clave valida del orden: un campo fijo o "c:<guid>" (campo propio, intercalado con los fijos).
    private static bool EsClaveFormularioValida(string k)
        => CamposFijosDefault.Contains(k) || (k.StartsWith("c:", StringComparison.Ordinal) && Guid.TryParse(k.AsSpan(2), out _));

    // OrdenCamposFijosJson admite el formato viejo (lista de claves fijas) y el nuevo {"orden":[...],"ocultos":[...]}.
    // Devuelve el orden mezclado (fijos + "c:<guid>") con los fijos que falten al final, y los fijos ocultos.
    private static (List<string> Orden, List<string> Ocultos) ParseFormularioPublicoJson(string? json)
    {
        List<string>? orden = null, ocultos = null;
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                if (json.TrimStart().StartsWith('['))
                    orden = System.Text.Json.JsonSerializer.Deserialize<List<string>>(json);
                else
                {
                    var o = System.Text.Json.JsonSerializer.Deserialize<FormularioPublicoJson>(json,
                        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    orden = o?.Orden; ocultos = o?.Ocultos;
                }
            }
            catch { }
        }
        var res = (orden ?? new List<string>()).Where(EsClaveFormularioValida).Distinct().ToList();
        foreach (var k in CamposFijosDefault) if (!res.Contains(k)) res.Add(k);
        var oc = (ocultos ?? new List<string>()).Where(CamposFijosOcultablesJson.Contains).Distinct().ToList();
        return (res, oc);
    }

    public async Task<PqrsdFormularioPublicoConfigDto> GetFormularioPublicoConfigAsync(CancellationToken ct)
    {
        var c = await _db.PqrsdFormularioPublicoConfigs.AsNoTracking().FirstOrDefaultAsync(ct);
        var (orden, ocultos) = ParseFormularioPublicoJson(c?.OrdenCamposFijosJson);
        return new PqrsdFormularioPublicoConfigDto(
            c?.MostrarTorre ?? true, c?.MostrarCorreo ?? true, c?.MostrarTelefono ?? true,
            c?.EncabezadoTexto, c?.PieTexto, orden, ocultos);
    }

    public async Task<bool> GuardarFormularioPublicoConfigAsync(PqrsdFormularioPublicoConfigDto req, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId ?? throw new InvalidOperationException("No hay copropiedad activa.");
        var c = await _db.PqrsdFormularioPublicoConfigs.FirstOrDefaultAsync(ct);
        if (c is null)
        {
            c = new PqrsdFormularioPublicoConfig { TenantId = tenantId };
            _db.PqrsdFormularioPublicoConfigs.Add(c);
        }
        c.MostrarTorre = req.MostrarTorre;
        c.MostrarCorreo = req.MostrarCorreo;
        c.MostrarTelefono = req.MostrarTelefono;
        c.EncabezadoTexto = string.IsNullOrWhiteSpace(req.EncabezadoTexto) ? null : req.EncabezadoTexto.Trim();
        c.PieTexto = string.IsNullOrWhiteSpace(req.PieTexto) ? null : req.PieTexto.Trim();
        // Orden mezclado (fijos + campos propios "c:<guid>") y fijos ocultos: solo claves conocidas; null si
        // todo esta por defecto (orden de fabrica, sin campos propios intercalados, nada oculto).
        var orden = (req.OrdenCamposFijos ?? new List<string>()).Where(EsClaveFormularioValida).Distinct().ToList();
        var ocultos = (req.CamposOcultos ?? new List<string>()).Where(CamposFijosOcultablesJson.Contains).Distinct().ToList();
        var ordenDefault = orden.Count == 0 || orden.SequenceEqual(CamposFijosDefault);
        c.OrdenCamposFijosJson = (ordenDefault && ocultos.Count == 0)
            ? null
            : System.Text.Json.JsonSerializer.Serialize(new { orden = ordenDefault ? CamposFijosDefault.ToList() : orden, ocultos });
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // Marca/desmarca un campo dinamico para que se pida (o no) en el formulario publico.
    public async Task<bool> SetCampoPublicoAsync(Guid campoId, bool mostrar, CancellationToken ct)
    {
        var c = await _db.PqrsdCampos.FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (c is null) return false;
        c.MostrarEnPublico = mostrar;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<RadicarPublicoResultDto> RadicarPublicoAsync(Guid tenantId, RadicarPublicoRequest req, string? ipOrigen, CancellationToken ct)
    {
        // Honeypot: bots que llenan el campo oculto se descartan silenciosamente (no es error visible).
        if (!string.IsNullOrWhiteSpace(req.Website))
            throw new InvalidOperationException("No se pudo procesar la solicitud.");

        var tenant = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || tenant.Estado != EstadoCopropiedad.Activa)
            throw new InvalidOperationException("La copropiedad no esta disponible para radicar.");

        if (!req.AceptaTratamiento)
            throw new InvalidOperationException("Debes autorizar el tratamiento de tus datos personales para radicar.");
        if (string.IsNullOrWhiteSpace(req.Documento))
            throw new InvalidOperationException("El n\u00famero de identificaci\u00f3n es obligatorio.");
        if (string.IsNullOrWhiteSpace(req.Nombres))
            throw new InvalidOperationException("El nombre es obligatorio.");
        if (string.IsNullOrWhiteSpace(req.UnidadTexto))
            throw new InvalidOperationException("Debes indicar tu unidad (ej. 101, A-203).");
        var descr = (req.Descripcion ?? "").Trim();
        if (descr.Length < 20)
            throw new InvalidOperationException("La descripci\u00f3n debe tener al menos 20 caracteres.");

        await ActivarTenantPublicoAsync(tenantId);
        await AsegurarCatalogoBaseAsync(ct);

        var tipo = await _db.PqrsdTipos.AsNoTracking().FirstOrDefaultAsync(t => t.Id == req.TipoId && t.Activo, ct)
            ?? throw new InvalidOperationException("El tipo de solicitud seleccionado no es v\u00e1lido.");
        var categoria = await _db.PqrsdCategorias.AsNoTracking().FirstOrDefaultAsync(c => c.Id == req.CategoriaId && c.Activa, ct)
            ?? throw new InvalidOperationException("La categor\u00eda seleccionada no es v\u00e1lida.");

        // --- Radicador: resolver/crear la Persona GLOBAL por (tipoDocumento, documento) ---
        var doc = req.Documento.Trim();
        var persona = await _db.Personas.FirstOrDefaultAsync(p => p.TipoDocumento == req.TipoDocumento && p.Documento == doc, ct);
        var email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim();
        var telefono = string.IsNullOrWhiteSpace(req.Telefono) ? null : req.Telefono.Trim();
        if (persona is null)
        {
            // Email es unico global (citext): si ya lo usa otra persona, no lo asignamos para no romper el indice.
            if (email is not null && await _db.Personas.AnyAsync(p => p.Email == email, ct)) email = null;
            persona = new Persona
            {
                TipoDocumento = req.TipoDocumento,
                Documento = doc,
                Nombres = req.Nombres.Trim(),
                Apellidos = (req.Apellidos ?? "").Trim(),
                Email = email,
                Telefono = telefono,
                PerfilIncompleto = true,
                EstadoDirectorio = EstadoDirectorio.Activo,
                AceptoTratamientoDatos = true,
                FechaAceptacionDatos = DateTimeOffset.UtcNow,
                CanalAceptacion = CanalAceptacionDatos.FormularioWeb,
                IpAceptacion = ipOrigen
            };
            _db.Personas.Add(persona);
            await _db.SaveChangesAsync(ct);
        }
        else
        {
            // No sobreescribir datos existentes: solo completar contacto vacio.
            var cambio = false;
            if (string.IsNullOrWhiteSpace(persona.Email) && email is not null
                && !await _db.Personas.AnyAsync(p => p.Id != persona.Id && p.Email == email, ct))
            { persona.Email = email; cambio = true; }
            if (string.IsNullOrWhiteSpace(persona.Telefono) && telefono is not null)
            { persona.Telefono = telefono; cambio = true; }
            if (cambio) await _db.SaveChangesAsync(ct);
        }

        // --- Unidad: match EXACTO por numero (el codigo de la unidad ES su Numero). El campo de texto
        // 'TorreTexto' del formulario publico se conserva solo para el encabezado del radicado externo. ---
        var unidadTxt = req.UnidadTexto.Trim();
        var torreTxt = req.TorreTexto?.Trim();
        var unidadTxtLower = unidadTxt.ToLower();
        var qUnidad = _db.UnidadesPrivadas.AsNoTracking().Where(u => u.Numero.ToLower() == unidadTxtLower);
        var unidadId = await qUnidad.Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);

        // Si no se pudo enlazar la unidad, conservamos el dato escrito al inicio de la descripcion (no se pierde).
        if (unidadId is null)
        {
            // Con identidad reservada la unidad escrita delataria al denunciante: no se pone en la descripcion.
            var encab = req.IdentidadReservada && tipo.Legal == TipoPqrsd.Denuncia
                ? "[Radicado externo] La unidad que indic\u00f3 el solicitante no existe en la copropiedad (dato reservado)."
                : string.IsNullOrWhiteSpace(torreTxt)
                ? $"[Radicado externo] Unidad indicada por el solicitante: {unidadTxt}"
                : $"[Radicado externo] Unidad indicada por el solicitante: {torreTxt} - {unidadTxt}";
            descr = (encab + "\n\n" + descr);
            if (descr.Length > 2000) descr = descr[..2000];
        }

        // Campos dinamicos del formulario publico: solo se aceptan los que realmente estan marcados
        // para el publico (seguridad: un submit externo no puede setear cualquier campo interno).
        List<PqrsdCampoValorDto>? camposVals = null;
        if (req.CamposDinamicos is { Count: > 0 })
        {
            var permitidos = (await _db.PqrsdCampos.AsNoTracking()
                .Where(c => c.Activo && c.MostrarEnPublico).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
            camposVals = req.CamposDinamicos
                .Where(kv => permitidos.Contains(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                .Select(kv => new PqrsdCampoValorDto(kv.Key, kv.Value)).ToList();
            if (camposVals.Count == 0) camposVals = null;
        }

        var radReq = new RadicarPqrsdRequest(
            Tipo: tipo.Legal,
            CategoriaId: categoria.Id,
            Descripcion: descr,
            IdentidadReservada: req.IdentidadReservada && tipo.Legal == TipoPqrsd.Denuncia,
            Adjuntos: null,
            UnidadPrivadaId: unidadId,
            RadicadorPersonaId: persona.Id,
            Campos: camposVals,
            TipoId: tipo.Id,
            // Bitacora legal: el formulario publico (/pqr) es el portal web de la copropiedad.
            MedioRecepcion: MedioRecepcionPqrsd.PortalWeb);

        var detalle = await RadicarAsync(radReq, ct);
        return new RadicarPublicoResultDto(detalle.NumeroRadicado);
    }

    // ===== Consecutivos de radicado (expediente y respuesta), configurables por copropiedad =====

    private static string FormatRadicado(string prefijo, bool incluirAnio, int padding, int seq, int year)
    {
        var num = seq.ToString().PadLeft(Math.Clamp(padding, 1, 10), '0');
        return incluirAnio ? $"{prefijo}-{year}-{num}" : $"{prefijo}-{num}";
    }

    /// <summary>Devuelve la config de consecutivos, creandola con valores por defecto si aun no existe.
    /// Al crearla, siembra el proximo consecutivo del EXPEDIENTE continuando el maximo ya emitido este
    /// anio (para no reiniciar en copropiedades con radicados previos).</summary>
    private async Task<PqrsdConsecutivoConfig> EnsureConsecutivoConfigAsync(CancellationToken ct)
    {
        var cfg = await _db.PqrsdConsecutivoConfigs.FirstOrDefaultAsync(ct);
        if (cfg is not null) return cfg;

        var tenantId = _tenantContext.CurrentTenantId ?? throw new InvalidOperationException("No hay copropiedad activa.");
        var year = HoyColombia().Year;
        var maxExp = await MaxRadicadoExpedienteDelAnioAsync(year, ct);
        cfg = new PqrsdConsecutivoConfig
        {
            TenantId = tenantId,
            ExpedienteAnio = year,
            ExpedienteProximo = maxExp + 1,
            RespuestaAnio = year,
            RespuestaProximo = 1
        };
        _db.PqrsdConsecutivoConfigs.Add(cfg);
        await _db.SaveChangesAsync(ct);
        return cfg;
    }

    /// <summary>Maximo consecutivo de radicado de expediente ya emitido en el anio (prefijos PQRSD-/PQRS- legacy).</summary>
    private async Task<int> MaxRadicadoExpedienteDelAnioAsync(int year, CancellationToken ct)
    {
        var pref = $"PQRSD-{year}-";
        var prefLegacy = $"PQRS-{year}-";
        var ultimos = await _db.PqrsdExpedientes.AsNoTracking()
            .Where(x => x.NumeroRadicado.StartsWith(pref) || x.NumeroRadicado.StartsWith(prefLegacy))
            .Select(x => x.NumeroRadicado)
            .ToListAsync(ct);
        int max = 0;
        foreach (var n in ultimos)
            if (int.TryParse(n[(n.LastIndexOf('-') + 1)..], out var s) && s > max) max = s;
        return max;
    }

    // G-13: classids fijos de los advisory locks de los consecutivos de PQRSD, para que
    // pg_advisory_xact_lock por (tenant, anio) no colisione con otros advisory locks del sistema
    // (ej. Tareas T-10 usa 21000010). Expediente y respuesta llevan lock distinto: no se serializan
    // entre si (tocan columnas distintas de la misma fila de config).
    private const int LockClassRadicadoExpediente = 29000010;
    private const int LockClassRadicadoRespuesta = 29000011;

    // G-13: serializa leer-incrementar-guardar un consecutivo por (tenant, anio). El lock es TRANSACCIONAL
    // (se libera solo al COMMIT/ROLLBACK): EXIGE que el llamador tenga una transaccion abierta; sin ella el
    // lock se soltaria de inmediato y no protegeria nada. Mismo patron que ATLAS T-10.
    private Task TomarLockConsecutivoAsync(int classId, int year, CancellationToken ct)
        => _db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock({0}, hashtext(COALESCE(current_setting('app.tenant_id', true), '') || ':' || {1}))",
            new object[] { classId, year.ToString() }, ct);

    private async Task<string> GenerarNumeroRadicadoAsync(CancellationToken ct)
    {
        var year = HoyColombia().Year;
        await TomarLockConsecutivoAsync(LockClassRadicadoExpediente, year, ct);   // G-13: antes de leer/incrementar
        var cfg = await EnsureConsecutivoConfigAsync(ct);
        if (cfg.ExpedienteReinicioAnual && cfg.ExpedienteAnio != year)
        {
            cfg.ExpedienteAnio = year;
            cfg.ExpedienteProximo = 1;
        }
        // Si alguien bajo el "proximo numero" a uno ya usado, se salta hasta el primero libre: antes el numero
        // repetido reventaba el guardado y NADIE podia volver a radicar.
        var seq = cfg.ExpedienteProximo;
        string numero;
        while (true)
        {
            numero = FormatRadicado(cfg.ExpedientePrefijo, cfg.ExpedienteIncluirAnio, cfg.ExpedientePadding, seq, year);
            if (!await _db.PqrsdExpedientes.AsNoTracking().AnyAsync(x => x.NumeroRadicado == numero, ct)) break;
            seq++;
        }
        cfg.ExpedienteProximo = seq + 1;   // se persiste en el SaveChanges del llamador (radicacion)
        return numero;
    }

    private async Task<string> GenerarNumeroRadicadoRespuestaAsync(CancellationToken ct)
    {
        var year = HoyColombia().Year;
        await TomarLockConsecutivoAsync(LockClassRadicadoRespuesta, year, ct);   // G-13: antes de leer/incrementar
        var cfg = await EnsureConsecutivoConfigAsync(ct);
        if (cfg.RespuestaReinicioAnual && cfg.RespuestaAnio != year)
        {
            cfg.RespuestaAnio = year;
            cfg.RespuestaProximo = 1;
        }
        var seq = cfg.RespuestaProximo;
        string numero;
        while (true)
        {
            numero = FormatRadicado(cfg.RespuestaPrefijo, cfg.RespuestaIncluirAnio, cfg.RespuestaPadding, seq, year);
            if (!await _db.PqrsdRespuestas.AsNoTracking().AnyAsync(x => x.NumeroRadicado == numero, ct)) break;
            seq++;
        }
        cfg.RespuestaProximo = seq + 1;
        return numero;
    }

    public async Task<PqrsdConsecutivoConfigDto> GetConsecutivoConfigAsync(CancellationToken ct)
    {
        var c = await EnsureConsecutivoConfigAsync(ct);
        return new PqrsdConsecutivoConfigDto(
            c.ExpedientePrefijo, c.ExpedienteIncluirAnio, c.ExpedientePadding, c.ExpedienteReinicioAnual, c.ExpedienteProximo,
            c.RespuestaPrefijo, c.RespuestaIncluirAnio, c.RespuestaPadding, c.RespuestaReinicioAnual, c.RespuestaProximo);
    }

    public async Task<bool> GuardarConsecutivoConfigAsync(PqrsdConsecutivoConfigDto req, CancellationToken ct)
    {
        var c = await EnsureConsecutivoConfigAsync(ct);
        static string Pref(string? p, string def)
        {
            var v = (p ?? "").Trim().ToUpperInvariant();
            // Solo letras/numeros/guion; sin espacios. Si queda vacio, usa el default. Maximo 12: con el anio y las
            // cifras, un prefijo mas largo no cabia en el numero de radicado y no dejaba radicar.
            v = new string(v.Where(ch => char.IsLetterOrDigit(ch) || ch == '-').ToArray());
            return string.IsNullOrWhiteSpace(v) ? def : (v.Length > 12 ? v[..12] : v);
        }
        c.ExpedientePrefijo = Pref(req.ExpedientePrefijo, "PQRSD");
        c.ExpedienteIncluirAnio = req.ExpedienteIncluirAnio;
        c.ExpedientePadding = Math.Clamp(req.ExpedientePadding, 1, 8);
        c.ExpedienteReinicioAnual = req.ExpedienteReinicioAnual;
        c.ExpedienteProximo = Math.Max(1, req.ExpedienteProximo);
        c.RespuestaPrefijo = Pref(req.RespuestaPrefijo, "RESP");
        c.RespuestaIncluirAnio = req.RespuestaIncluirAnio;
        c.RespuestaPadding = Math.Clamp(req.RespuestaPadding, 1, 8);
        c.RespuestaReinicioAnual = req.RespuestaReinicioAnual;
        c.RespuestaProximo = Math.Max(1, req.RespuestaProximo);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ===== Config de envio por WhatsApp (plantilla aprobada de Meta + linea) =====

    public async Task<PqrsdWhatsAppConfigDto> GetWhatsAppConfigAsync(CancellationToken ct)
    {
        var c = await _db.PqrsdWhatsAppConfigs.AsNoTracking().FirstOrDefaultAsync(ct);
        return new PqrsdWhatsAppConfigDto(c?.PlantillaNombre, c?.PlantillaIdioma ?? "es", c?.LineaId);
    }

    public async Task<bool> GuardarWhatsAppConfigAsync(PqrsdWhatsAppConfigDto req, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId ?? throw new InvalidOperationException("No hay copropiedad activa.");
        var c = await _db.PqrsdWhatsAppConfigs.FirstOrDefaultAsync(ct);
        if (c is null) { c = new PqrsdWhatsAppConfig { TenantId = tenantId }; _db.PqrsdWhatsAppConfigs.Add(c); }
        c.PlantillaNombre = string.IsNullOrWhiteSpace(req.PlantillaNombre) ? null : req.PlantillaNombre.Trim();
        c.PlantillaIdioma = string.IsNullOrWhiteSpace(req.PlantillaIdioma) ? "es" : req.PlantillaIdioma.Trim();
        c.LineaId = req.LineaId;
        await _db.SaveChangesAsync(ct);
        return true;
    }

}
