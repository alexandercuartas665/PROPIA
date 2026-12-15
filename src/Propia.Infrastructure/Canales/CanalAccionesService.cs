using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Canales;
using Propia.Application.Documentos;
using Propia.Application.Documents;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Pqrsd;
using Propia.Application.Programaciones;
using Propia.Application.Tareas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales, Fase 2: "de chat a accion". Cada accion reusa el servicio del modulo de destino (Tareas,
/// Programaciones, Documentos, IA) y deja su HITO en el canal: las tareas y programaciones nacidas del registro ancla
/// los publica el SaveChanges (PropiaDbContext.CanalHitos, en todos los canales anclados a ese registro); el
/// expediente y el resumen se publican aqui. La membresia se valida con ICanalesService.ObtenerAsync (null = no es
/// miembro). El permiso del modulo de destino lo exige el controller (RequierePermiso).
/// </summary>
public class CanalAccionesService : ICanalAccionesService
{
    private const int MaxMensajesDocumento = 2000;
    private const int MaxMensajesResumen = 300;
    private const int MaxCaracteresResumen = 24000;
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);

    private readonly PropiaDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly ICanalesService _canales;
    private readonly ITareasService _tareas;
    private readonly IProgramacionTareasService _programaciones;
    private readonly IPqrsdExpedienteDocumentos _expPqrsd;
    private readonly ITareaExpedienteDocumentos _expTarea;
    private readonly IContratoExpedienteDocumentos _expContrato;
    private readonly IFoldersService _folders;
    private readonly IHtmlToPdfService _pdf;
    private readonly IAgentesSistema _agentes;
    private readonly IAiInferenceService _ia;
    private readonly ILogger<CanalAccionesService> _logger;

    public CanalAccionesService(PropiaDbContext db, IHttpContextAccessor http, ICanalesService canales, ITareasService tareas,
        IProgramacionTareasService programaciones, IPqrsdExpedienteDocumentos expPqrsd, ITareaExpedienteDocumentos expTarea,
        IContratoExpedienteDocumentos expContrato, IFoldersService folders, IHtmlToPdfService pdf, IAgentesSistema agentes,
        IAiInferenceService ia, ILogger<CanalAccionesService> logger)
    {
        _db = db; _http = http; _canales = canales; _tareas = tareas; _programaciones = programaciones;
        _expPqrsd = expPqrsd; _expTarea = expTarea; _expContrato = expContrato; _folders = folders; _pdf = pdf;
        _agentes = agentes; _ia = ia; _logger = logger;
    }

    // =============================== Crear tarea ===============================

    /// <summary>
    /// Canal + registro sobre el que actua (ancla del Caso, o en un Inteligente el registro del hilo abierto) + hilo.
    /// </summary>
    private sealed record Ctx(CanalDetalleDto Canal, CanalAnclaDto? Ancla, string Hilo);

    private async Task<Ctx?> ContextoAsync(Guid canalId, string? hilo, CancellationToken ct)
    {
        var c = await _canales.ObtenerAsync(canalId, ct);
        if (c is null) return null;
        if (c.Archivado) throw new InvalidOperationException("El canal est\u00e1 archivado: rest\u00e1uralo para usar las acciones.");
        var h = string.IsNullOrWhiteSpace(hilo) ? CanalMensaje.HiloGeneral : hilo.Trim();
        if (h == CanalMensaje.HiloGeneral) return new Ctx(c, c.Ancla, h);
        if (c.Tipo != TipoCanal.Consulta || !Guid.TryParse(h, out var rid))
            throw new InvalidOperationException("Referencia de hilo no v\u00e1lida.");
        var regs = await _canales.RegistrosCanalAsync(canalId, ct) ?? Array.Empty<CanalRegistroHiloDto>();
        var r = regs.FirstOrDefault(x => x.Id == rid)
            ?? throw new InvalidOperationException("Ese registro ya no est\u00e1 en la consulta de este canal.");
        var modulo = await _db.Canales.AsNoTracking().Where(x => x.Id == canalId).Select(x => x.AnclaModulo).FirstOrDefaultAsync(ct) ?? "";
        return new Ctx(c, new CanalAnclaDto(modulo, rid, $"{r.Codigo} \u00b7 {r.Titulo}", CanalModuloAncla.Ruta(modulo, rid)), rid.ToString());
    }

    public async Task<CanalAccionResultDto?> CrearTareaAsync(Guid canalId, CanalCrearTareaRequest req, CancellationToken ct, string? hilo = null)
    {
        var x = await ContextoAsync(canalId, hilo, ct);
        if (x is null) return null;
        var c = x.Canal;
        var titulo = (req.Titulo ?? "").Trim();
        if (titulo.Length == 0) throw new InvalidOperationException("Ponle un t\u00edtulo a la tarea.");
        if (titulo.Length > 200) throw new InvalidOperationException("El t\u00edtulo de la tarea admite hasta 200 caracteres.");
        if (req.AsignadoPersonaId is Guid asig && !c.Miembros.Any(m => m.PersonaId == asig))
            throw new InvalidOperationException("El responsable debe ser un integrante del canal.");

        var desc = (req.Descripcion ?? "").Trim();
        desc = (desc.Length > 0 ? desc + "\n\n" : "") + $"Creada desde el canal \u00ab{c.Nombre}\u00bb.";

        // La tarea queda ligada al registro ancla, igual que cuando se crea desde ese modulo.
        string? moduloOrigen = null, origenTipo = null, origenRef = null;
        Guid? moduloOrigenId = null, origenId = null, padreId = null;
        var ancla = x.Ancla;
        switch (ancla?.Modulo)
        {
            case CanalModuloAncla.Pqrsd:
                moduloOrigen = OrigenModulo.Pqrsd; moduloOrigenId = ancla.RegistroId; origenRef = Codigo(ancla); break;
            case CanalModuloAncla.Contrato:
                moduloOrigen = OrigenModulo.Contrato; moduloOrigenId = ancla.RegistroId; origenRef = Codigo(ancla); break;
            case CanalModuloAncla.Equipo:
                origenTipo = "equipo"; origenId = ancla.RegistroId; origenRef = Titulo(ancla); break;
            case CanalModuloAncla.Tarea:
                padreId = ancla.RegistroId; break;   // subtarea del registro ancla
        }

        var t = await _tareas.CrearTareaAsync(new CrearTareaRequest(
            Titulo: titulo,
            Descripcion: desc,
            Prioridad: PrioridadTarea.Normal,
            EstadoId: null,
            AsignadoPersonaId: req.AsignadoPersonaId,
            FechaInicio: null,
            FechaVencimiento: req.FechaVencimiento,
            PadreId: padreId,
            EtiquetaIds: null,
            OrigenTipo: origenTipo,
            OrigenReferencia: origenRef,
            OrigenEntidadId: origenId,
            ModuloOrigenCodigo: moduloOrigen,
            ModuloOrigenEntidadId: moduloOrigenId), ct);

        // Tema o Inteligente: el hito va a este canal (al hilo abierto). En un Caso lo publica el SaveChanges.
        if (c.Tipo != TipoCanal.Caso)
            await HitoAsync(canalId, $"Tarea {t.NumeroTarea} creada: {Corto(t.Titulo, 120)}", "fi-rr-list-check", ct, x.Hilo);

        return new CanalAccionResultDto($"Tarea {t.NumeroTarea} creada", t.NumeroTarea, $"/tareas?abrir={t.Id}");
    }

    // =============================== Programar mantenimiento ===============================

    public async Task<CanalAccionResultDto?> ProgramarMantenimientoAsync(Guid canalId, CanalProgramarMantenimientoRequest req, CancellationToken ct, string? hilo = null)
    {
        var x = await ContextoAsync(canalId, hilo, ct);
        if (x is null) return null;
        var c = x.Canal;
        if (x.Ancla?.Modulo != CanalModuloAncla.Equipo)
            throw new InvalidOperationException("Programar mantenimiento aplica a un equipo: abre el canal de caso del equipo o su hilo en un canal inteligente.");
        var titulo = (req.Titulo ?? "").Trim();
        if (titulo.Length == 0) throw new InvalidOperationException("Ponle un t\u00edtulo al mantenimiento.");
        if (titulo.Length > 200) throw new InvalidOperationException("El t\u00edtulo admite hasta 200 caracteres.");
        if (!Enum.IsDefined(req.Periodicidad)) throw new InvalidOperationException("Periodicidad no v\u00e1lida.");
        var hoy = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(Colombia).DateTime);
        if (req.FechaProximaEjecucion < hoy) throw new InvalidOperationException("La fecha de la pr\u00f3xima ejecuci\u00f3n no puede estar en el pasado.");
        var usuarioId = UsuarioId() ?? throw new InvalidOperationException("No se identific\u00f3 tu usuario.");

        var desc = (req.Descripcion ?? "").Trim();
        var p = await _programaciones.CrearAsync(new CrearProgramacionRequest(
            titulo, desc.Length == 0 ? $"Programado desde el canal \u00ab{c.Nombre}\u00bb." : desc,
            PrioridadTarea.Normal, null, req.Periodicidad, req.FechaProximaEjecucion, null, null,
            "equipo", x.Ancla.RegistroId, Titulo(x.Ancla)), usuarioId, ct);

        return new CanalAccionResultDto($"Mantenimiento programado: {p.Titulo}", null, "/mantenimiento");
    }

    // =============================== Guardar en el expediente ===============================

    public async Task<CanalAccionResultDto?> GuardarEnExpedienteAsync(Guid canalId, CancellationToken ct, string? hilo = null)
    {
        var x = await ContextoAsync(canalId, hilo, ct);
        if (x is null) return null;
        var c = x.Canal;
        var a = x.Ancla
            ?? throw new InvalidOperationException("Solo un registro tiene expediente: abre un canal de caso o el hilo de un registro.");

        var exp = a.Modulo switch
        {
            CanalModuloAncla.Pqrsd => await _expPqrsd.AsegurarAsync(a.RegistroId, ct),
            CanalModuloAncla.Tarea => await _expTarea.AsegurarAsync(a.RegistroId, ct),
            CanalModuloAncla.Contrato => await _expContrato.AsegurarAsync(a.RegistroId, ct),
            CanalModuloAncla.Equipo => await _folders.ExpedientePorOrigenAsync(ExpedienteReglas.OrigenEquipo, a.RegistroId, ct)
                ?? await _folders.AsegurarExpedienteAsync(ExpedienteReglas.SistemaEquipo, ExpedienteReglas.OrigenEquipo, a.RegistroId,
                    Titulo(a), Codigo(a) is { } cod && cod != "Equipo" ? cod : null, ct),
            _ => null,
        } ?? throw new InvalidOperationException("El registro ya no existe en esta copropiedad.");

        var mensajes = await _db.CanalMensajes.AsNoTracking().Where(m => m.CanalId == canalId && m.Hilo == x.Hilo)
            .OrderBy(m => m.CreatedAt).Take(MaxMensajesDocumento).ToListAsync(ct);
        var tenantId = await _db.Canales.AsNoTracking().Where(x => x.Id == canalId).Select(x => x.TenantId).FirstOrDefaultAsync(ct);
        var copropiedad = await _db.Tenants.AsNoTracking().Where(x => x.Id == tenantId).Select(x => x.Nombre).FirstOrDefaultAsync(ct);
        var ahora = DateTimeOffset.UtcNow.ToOffset(Colombia);
        var html = HtmlConversacion(c with { Ancla = a }, mensajes, copropiedad, ahora);
        var bytes = await _pdf.RenderAsync(html, ct);

        // La charla del equipo es interna: nunca en una carpeta que el solicitante o un externo alcance a ver.
        var carpeta = exp.Subcarpetas.FirstOrDefault(s => s.RolVista == RolVistaFolder.Interna)?.Id ?? exp.FolderId;
        var archivo = $"Canal {Slug(c.Nombre)} {ahora:yyyy-MM-dd HHmm}.pdf";
        await _folders.CargarDocumentoAsync(carpeta, new CargarDocumentoRequest(
            archivo, "application/pdf", bytes.LongLength, Convert.ToBase64String(bytes),
            Nombre: $"Conversaci\u00f3n del canal \u00ab{Corto(c.Nombre, 120)}\u00bb ({ahora:dd/MM/yyyy HH:mm})",
            NotasCambio: $"Guardado desde Canales ({mensajes.Count} mensajes)."), ct);

        var donde = string.IsNullOrWhiteSpace(exp.Codigo) ? exp.Nombre : exp.Codigo;
        await HitoAsync(canalId, $"Conversaci\u00f3n guardada en el expediente {donde} (PDF)", "fi-rr-folder-open", ct, x.Hilo);
        return new CanalAccionResultDto($"Conversaci\u00f3n guardada en el expediente {donde}", donde, null);
    }

    // =============================== Resumen con IA ===============================

    public async Task<CanalMensajeDto?> ResumenIaAsync(Guid canalId, CancellationToken ct, string? hilo = null)
    {
        var x = await ContextoAsync(canalId, hilo, ct);
        if (x is null) return null;
        var c = x.Canal;

        var delHilo = await _canales.MensajesHiloAsync(canalId, x.Hilo, null, ct) ?? Array.Empty<CanalMensajeDto>();
        var mensajes = delHilo.Where(m => m.Tipo != TipoMensajeCanal.Resumen).TakeLast(MaxMensajesResumen).ToList();
        if (!mensajes.Any(m => m.Tipo == TipoMensajeCanal.Normal))
            throw new InvalidOperationException("Todav\u00eda no hay conversaci\u00f3n para resumir en este canal.");

        var agente = await _agentes.AsegurarAsync(PlantillaAgente.ClaveResumenCanal, ct)
            ?? throw new InvalidOperationException("No hay un agente \u00abResumen de canal\u00bb disponible. P\u00eddelo al Super Admin (Plantillas de agentes IA).");
        if (!agente.Activo)
            throw new InvalidOperationException("El agente \u00abResumen de canal\u00bb est\u00e1 inactivo en esta copropiedad (IA > Agentes).");

        var sb = new StringBuilder();
        sb.Append("Canal: ").Append(c.Nombre).Append(" (").Append(c.Tipo switch { TipoCanal.Caso => "caso", TipoCanal.Consulta => "inteligente", _ => "tema" }).Append(")\n");
        if (x.Ancla is { } an)
        {
            var reg = (await _canales.RegistrosAsync(an.Modulo, null, an.RegistroId, ct)).FirstOrDefault();
            sb.Append(c.Tipo == TipoCanal.Consulta ? "Hilo del registro: " : "Registro del caso: ").Append(CanalModuloAncla.Etiqueta(an.Modulo)).Append(' ').Append(an.Etiqueta);
            if (!string.IsNullOrWhiteSpace(reg?.Sub)) sb.Append(" | estado: ").Append(reg.Sub);
            sb.Append('\n');
        }
        sb.Append("Integrantes: ").Append(string.Join(", ", c.Miembros.Select(m => string.IsNullOrWhiteSpace(m.Rol) ? m.Nombre : $"{m.Nombre} ({m.Rol})"))).Append("\n\n");
        sb.Append("Conversacion (mas antigua primero):\n");
        var cuerpo = new StringBuilder();
        foreach (var m in mensajes)
        {
            var hora = m.CreatedAt.ToOffset(Colombia).ToString("dd/MM HH:mm");
            cuerpo.Append('[').Append(hora).Append("] ")
                .Append(m.Tipo == TipoMensajeCanal.Hito ? "HITO" : (m.AutorNombre ?? "Integrante"))
                .Append(": ").Append(m.Texto.Replace('\n', ' ')).Append('\n');
        }
        var texto = cuerpo.ToString();
        if (texto.Length > MaxCaracteresResumen) texto = "(...)\n" + texto[^MaxCaracteresResumen..];
        sb.Append(texto);

        AiChatResult res;
        try
        {
            using var origenIa = IaOrigen.Fijar(IaOrigen.ResumenCanal);
            res = await _ia.TestChatAsync(agente.Id, new[] { new AiChatTurn("user", sb.ToString()) }, ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "[Canales] Error pidiendo el resumen del canal {CanalId}", canalId);
            throw new InvalidOperationException("No se pudo generar el resumen. Intenta de nuevo.");
        }
        if (!res.Ok) throw new InvalidOperationException(res.Error ?? "El agente de resumen no est\u00e1 disponible.");

        var puntos = Puntos(res.Text);
        if (puntos.Count == 0) throw new InvalidOperationException("El agente no devolvi\u00f3 un resumen.");

        var msg = new CanalMensaje
        {
            CanalId = canalId,
            Hilo = x.Hilo,
            Tipo = TipoMensajeCanal.Resumen,
            Texto = Corto(string.Join("\n", puntos), 3900),
            Icono = "fi-rr-bolt",
            Via = ViaCanal.App,
        };
        _db.CanalMensajes.Add(msg);
        await _db.SaveChangesAsync(ct);
        await AlinearUltimoAsync(canalId, msg.CreatedAt, ct);
        return new CanalMensajeDto(msg.Id, msg.Hilo, msg.Tipo, null, null, null, msg.Via, msg.Texto, msg.Icono, msg.CreatedAt);
    }

    /// <summary>Puntos del resumen: lineas con vineta (o, si no trae vinetas, las lineas no vacias).</summary>
    public static List<string> Puntos(string? texto)
    {
        var lineas = (texto ?? "").Replace("\r", "").Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("```", StringComparison.Ordinal)).ToList();
        static bool EsVineta(string l) => l.StartsWith("- ") || l.StartsWith("* ") || l.StartsWith("\u2022");
        var conVineta = lineas.Where(EsVineta).ToList();
        var fuente = conVineta.Count > 0 ? conVineta : lineas;
        return fuente
            .Select(l => EsVineta(l) ? l.TrimStart('-', '*', '\u2022').Trim() : l)
            .Select(l => l.Replace("**", ""))
            .Where(l => l.Length > 0)
            .Take(ResumenCanalAgente.MaxPuntos)
            .Select(l => Corto(l, 400))
            .ToList();
    }

    // =============================== Apoyo ===============================

    private async Task HitoAsync(Guid canalId, string texto, string icono, CancellationToken ct, string? hilo = null)
    {
        var h = new CanalMensaje
        {
            CanalId = canalId,
            Hilo = string.IsNullOrWhiteSpace(hilo) ? CanalMensaje.HiloGeneral : hilo,
            Tipo = TipoMensajeCanal.Hito,
            Texto = Corto(texto, 3900),
            Icono = icono,
            Via = ViaCanal.App,
        };
        _db.CanalMensajes.Add(h);
        await _db.SaveChangesAsync(ct);
        await AlinearUltimoAsync(canalId, h.CreatedAt, ct);
    }

    private async Task AlinearUltimoAsync(Guid canalId, DateTimeOffset cuando, CancellationToken ct)
    {
        var canal = await _db.Canales.FirstOrDefaultAsync(x => x.Id == canalId, ct);
        if (canal is null) return;
        canal.UltimoMensajeAt = cuando;
        await _db.SaveChangesAsync(ct);
    }

    private Guid? UsuarioId()
        => Guid.TryParse(_http.HttpContext?.User?.FindFirst("user_id")?.Value, out var g) ? g : null;

    /// <summary>Codigo del registro (antes del separador " \u00b7 " de la etiqueta).</summary>
    private static string Codigo(CanalAnclaDto a)
    {
        var i = a.Etiqueta.IndexOf(" \u00b7 ", StringComparison.Ordinal);
        return i > 0 ? a.Etiqueta[..i] : a.Etiqueta;
    }

    /// <summary>Titulo del registro (despues del separador " \u00b7 ").</summary>
    private static string Titulo(CanalAnclaDto a)
    {
        var i = a.Etiqueta.IndexOf(" \u00b7 ", StringComparison.Ordinal);
        return i > 0 ? a.Etiqueta[(i + 3)..] : a.Etiqueta;
    }

    private static string Corto(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "\u2026";
    }

    private static string Slug(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.Trim())
            sb.Append(char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-' ? ch : ' ');
        var t = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return t.Length > 60 ? t[..60].TrimEnd() : t;
    }

    /// <summary>HTML A4 de la conversacion (cabecera con el registro, integrantes y mensajes por dia).</summary>
    private static string HtmlConversacion(CanalDetalleDto c, IReadOnlyList<CanalMensaje> mensajes, string? copropiedad, DateTimeOffset ahora)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\"><style>")
          .Append("@page{size:A4;margin:18mm 16mm}body{font-family:Arial,Helvetica,sans-serif;font-size:10.5pt;color:#1f2937}")
          .Append("h1{font-size:15pt;margin:0 0 2px}.sub{color:#6b7280;font-size:9pt;margin-bottom:12px}")
          .Append(".meta{border:1px solid #e5e7eb;border-radius:6px;padding:8px 10px;margin-bottom:14px;font-size:9.5pt}")
          .Append(".meta b{display:inline-block;min-width:92px;color:#374151}")
          .Append(".dia{margin:14px 0 6px;font-weight:bold;color:#4b5563;border-bottom:1px solid #e5e7eb;padding-bottom:2px}")
          .Append(".m{margin:0 0 7px;page-break-inside:avoid}.m .h{font-size:8.5pt;color:#6b7280}.m .t{white-space:pre-wrap}")
          .Append(".hito{color:#6b7280;font-style:italic;font-size:9.5pt;margin:0 0 7px}")
          .Append(".res{background:#f5f3ff;border:1px solid #ddd6fe;border-radius:6px;padding:6px 10px;margin:0 0 8px;font-size:9.5pt}")
          .Append("</style></head><body>");
        sb.Append("<h1>").Append(E(c.Nombre)).Append("</h1>");
        sb.Append("<div class=\"sub\">").Append(E(copropiedad)).Append(" \u00b7 Conversaci\u00f3n del canal generada el ")
          .Append(ahora.ToString("dd/MM/yyyy HH:mm")).Append("</div>");
        sb.Append("<div class=\"meta\">");
        if (c.Ancla is not null)
            sb.Append("<div><b>Registro</b> ").Append(E(CanalModuloAncla.Etiqueta(c.Ancla.Modulo))).Append(' ').Append(E(c.Ancla.Etiqueta)).Append("</div>");
        sb.Append("<div><b>Integrantes</b> ").Append(E(string.Join(", ", c.Miembros.Select(m => string.IsNullOrWhiteSpace(m.Rol) ? m.Nombre : $"{m.Nombre} ({m.Rol})")))).Append("</div>");
        sb.Append("<div><b>Mensajes</b> ").Append(mensajes.Count).Append("</div></div>");

        string? diaActual = null;
        foreach (var m in mensajes)
        {
            var local = m.CreatedAt.ToOffset(Colombia);
            var dia = local.ToString("dd/MM/yyyy");
            if (dia != diaActual) { sb.Append("<div class=\"dia\">").Append(dia).Append("</div>"); diaActual = dia; }
            var hora = local.ToString("HH:mm");
            if (m.Tipo == TipoMensajeCanal.Hito)
                sb.Append("<div class=\"hito\">").Append(hora).Append(" \u00b7 ").Append(E(m.Texto)).Append("</div>");
            else if (m.Tipo == TipoMensajeCanal.Resumen)
            {
                sb.Append("<div class=\"res\"><b>Resumen del canal \u00b7 ").Append(hora).Append("</b><ul>");
                foreach (var l in m.Texto.Split('\n', StringSplitOptions.RemoveEmptyEntries)) sb.Append("<li>").Append(E(l)).Append("</li>");
                sb.Append("</ul></div>");
            }
            else
                sb.Append("<div class=\"m\"><div class=\"h\"><b>").Append(E(m.AutorNombre ?? "Integrante")).Append("</b> \u00b7 ").Append(hora)
                  .Append("</div><div class=\"t\">").Append(E(m.Texto)).Append("</div></div>");
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }
}
