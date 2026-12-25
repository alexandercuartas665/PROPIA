using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Integraciones;
using Propia.Application.Ocr;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;

namespace Propia.Infrastructure.InfraestructuraIa;

/// <summary>
/// Asistente Paty (ver AsistentePaty). Resuelve el agente que la respalda en la copropiedad activa, arma el
/// contexto de donde esta el usuario (modulo + registro en foco) y llama a la IA con el token del usuario
/// (las tools MCP heredan sus permisos). El panel lateral no guarda historial (vive en el circuito del usuario);
/// las conversaciones guardadas de Paty Studio estan en AsistentePatyService.Conversaciones.cs.
/// </summary>
public sealed partial class AsistentePatyService : IAsistentePatyService
{
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IAiInferenceService _ia;

    private readonly IAiDocumentExtractor? _extractor;
    private readonly IFolderChatService? _expedientes;
    private readonly IAccesoFolders? _acceso;
    private readonly IIntegracionesService? _integraciones;
    private readonly IPatyAccesoService? _control;
    private readonly ILogger<AsistentePatyService>? _log;
    private readonly IBlobStorage? _storage;

    public AsistentePatyService(PropiaDbContext db, ITenantContext tenant, IAiInferenceService ia, IAiDocumentExtractor? extractor = null,
        IFolderChatService? expedientes = null, IAccesoFolders? acceso = null, IIntegracionesService? integraciones = null,
        IPatyAccesoService? control = null, ILogger<AsistentePatyService>? log = null, IBlobStorage? storage = null)
    {
        _db = db;
        _tenant = tenant;
        _ia = ia;
        _extractor = extractor;
        _expedientes = expedientes;
        _acceso = acceso;
        _integraciones = integraciones;
        _control = control;
        _log = log;
        _storage = storage;
    }

    // =============================== configuracion ===============================

    public async Task<AsistenteConfigDto> ConfigAsync(bool esAdmin, CancellationToken ct = default)
    {
        if (_tenant.CurrentTenantId is not Guid tid)
            return new AsistenteConfigDto(AsistentePaty.NombrePorDefecto, null, Array.Empty<AsistenteAgenteDto>(), false);
        var t = await _db.Tenants.AsNoTracking().Where(x => x.Id == tid)
            .Select(x => new { x.AsistenteAgentId, x.AsistenteNombre, x.Nombre }).FirstOrDefaultAsync(ct);
        if (_control is not null && !await _control.IncluidaAsync(ct))
            return new AsistenteConfigDto(AsistentePaty.NombrePorDefecto, null, Array.Empty<AsistenteAgenteDto>(), false, t?.Nombre, Incluida: false);
        var agentes = await CandidatosAsync(ct);
        var elegido = Elegir(agentes, t?.AsistenteAgentId);
        var nombre = string.IsNullOrWhiteSpace(t?.AsistenteNombre) ? AsistentePaty.NombrePorDefecto : t!.AsistenteNombre!.Trim();
        return new AsistenteConfigDto(nombre, elegido, agentes, esAdmin, t?.Nombre);
    }

    public async Task<AsistenteConfigDto> ActualizarAsync(ActualizarAsistenteRequest req, CancellationToken ct = default)
    {
        if (_tenant.CurrentTenantId is not Guid tid) throw new InvalidOperationException("No hay copropiedad activa.");
        var t = await _db.Tenants.FirstOrDefaultAsync(x => x.Id == tid, ct)
            ?? throw new InvalidOperationException("No hay copropiedad activa.");
        if (req.AgentId is Guid aid)
        {
            var ag = (await CandidatosAsync(ct)).FirstOrDefault(a => a.Id == aid)
                ?? throw new InvalidOperationException("Ese agente no existe en esta copropiedad o no es un agente de conversaci\u00f3n.");
            if (!ag.Activo) throw new InvalidOperationException("Ese agente est\u00e1 apagado. Enci\u00e9ndelo en IA > Agentes para usarlo.");
            t.AsistenteAgentId = aid;
        }
        if (req.Nombre is not null)
        {
            var n = req.Nombre.Trim();
            if (n.Length > 40) throw new InvalidOperationException("El nombre del asistente admite m\u00e1ximo 40 caracteres.");
            t.AsistenteNombre = n.Length == 0 ? null : n;
        }
        await _db.SaveChangesAsync(ct);
        return await ConfigAsync(true, ct);
    }

    /// <summary>Agentes que pueden respaldar a Paty: los de conversacion de la copropiedad (sin plantilla o de una
    /// plantilla sin clave). Los agentes del sistema (Documental, Corrector, asistente de canal...) se excluyen.</summary>
    private async Task<List<AsistenteAgenteDto>> CandidatosAsync(CancellationToken ct)
    {
        var filas = await _db.AiAgents.AsNoTracking()
            .Where(a => a.TemplateId == null || a.Template!.Clave == null || a.Template.Clave == "")
            .OrderBy(a => a.SortOrder).ThenBy(a => a.CreatedAt)
            .Select(a => new { a.Id, a.Name, a.IsActive })
            .ToListAsync(ct);
        return filas.Select(a => new AsistenteAgenteDto(a.Id, a.Name, a.IsActive)).ToList();
    }

    /// <summary>El configurado si existe y esta activo; si no, el primero activo. Null = Paty no esta disponible.</summary>
    private static AsistenteAgenteDto? Elegir(IReadOnlyList<AsistenteAgenteDto> agentes, Guid? configurado)
        => agentes.FirstOrDefault(a => a.Id == configurado && a.Activo) ?? agentes.FirstOrDefault(a => a.Activo);

    // =============================== conversacion ===============================

    public async Task<AsistenteRespuestaDto> ResponderAsync(AsistenteMensajeRequest req, string? bearerToken, CancellationToken ct = default, Guid? usuarioId = null)
    {
        var cfg = await ConfigAsync(false, ct);
        var ctx = req.Contexto ?? new AsistenteContextoDto();
        if (cfg.Agente is null) return Falla(cfg.Incluida ? SinAgente : PatyAcceso.NoIncluida, ctx);
        // Sin el boton (ConfirmarAccion) toda tool que escribe corre en dry-run: solo se propone.
        var modo = PatyModo.Normalizar(req.Modo);
        if (req.ConfirmarAccion && modo == PatyModo.Preguntar) return Falla(ConfirmarEnPreguntar, ctx);
        return (await ConversarAsync(cfg, ctx, req.Turnos, req.ConfirmarAccion, null, new Opciones(modo, req.ToolsApagadas, usuarioId), bearerToken, ct)).Respuesta;
    }

    private const string SinAgente = "No hay un agente de IA activo para el asistente. Enciende uno en IA > Agentes.";

    private const string ConfirmarEnPreguntar = "Est\u00e1s en modo Preguntar: no creo ni cambio nada. Cambia a Actuar y pulsa el bot\u00f3n otra vez.";

    private const string PedirEnPreguntar = "Est\u00e1s en modo Preguntar, as\u00ed que no puedo crear ni cambiar nada. Cambia a Actuar, abajo junto al bot\u00f3n de enviar, y p\u00eddemelo de nuevo.";

    /// <summary>Lo que el usuario fijo para la conversacion.</summary>
    private sealed record Opciones(string Modo, IReadOnlyList<string>? ToolsApagadas, Guid? UsuarioId, string? Adjuntos = null, bool Documentos = false, string? DocumentoAbierto = null, string? WidgetAbierto = null, Guid? AgenteId = null,
        IReadOnlyCollection<string>? Integraciones = null, string? IntegracionAbierta = null, bool ConTablas = false, string? Confirmada = null);

    /// <summary>Lo que la respuesta creo ademas del texto.</summary>
    private sealed class Artefactos { public PatyDocumentoBloque? Documento; public PatyWidgetBloque? Widget; public IntegracionBloque? Integracion; public string? Llamadas; }

    /// <summary>Un turno con la IA. confirmar = el usuario pulso el boton de la propuesta; permitidas = las unicas tools
    /// que pueden escribir en ese caso (null = no se sabe cuales propuso: cualquiera del agente).</summary>
    private async Task<(AsistenteRespuestaDto Respuesta, IReadOnlyList<string> Tools)> ConversarAsync(AsistenteConfigDto cfg, AsistenteContextoDto ctx,
        IReadOnlyList<AsistenteTurnoDto>? historial, bool confirmar, IReadOnlyList<string>? permitidas, Opciones op, string? bearerToken, CancellationToken ct, Artefactos? creados = null)
    {
        var sinTools = Array.Empty<string>();
        var turnos = (historial ?? Array.Empty<AsistenteTurnoDto>())
            .Where(x => !string.IsNullOrWhiteSpace(x.Texto))
            .TakeLast(AsistentePaty.MaxTurnos)
            .Select(x => x.Rol == "assistant" ? x : x with { Texto = PatyConversaciones.OcultarCredenciales(x.Texto) })
            .Select(x => new AiChatTurn(x.Rol == "assistant" ? "assistant" : "user",
                x.Texto.Length > AsistentePaty.MaxTextoTurno ? x.Texto[..AsistentePaty.MaxTextoTurno] : x.Texto))
            .ToList();
        if (confirmar) turnos.Add(new AiChatTurn("user", AsistentePaty.TextoConfirmar));
        if (turnos.Count == 0 || turnos[^1].Role != "user")
            return (Falla("Escribe tu pregunta.", ctx), sinTools);
        if (_control is not null && await _control.MotivoBloqueoAsync(ct) is { } bloqueo) return (Falla(bloqueo, ctx), sinTools);

        var prompt = new StringBuilder(AsistentePaty.Persona(cfg.Nombre, cfg.Copropiedad ?? "la copropiedad"));
        var donde = await ContextoAsync(ctx, ct);
        if (donde.Length > 0) prompt.Append("\n\nDONDE ESTA EL USUARIO AHORA:\n").Append(donde);
        var agentePrompt = await _db.AiAgents.AsNoTracking().Where(a => a.Id == cfg.Agente!.Id)
            .Select(a => a.SystemPrompt).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(agentePrompt)) prompt.Append("\n\nINSTRUCCIONES DEL AGENTE:\n").Append(agentePrompt);
        var apagadas = await ApagadasAsync(cfg.Agente!.Id, op.ToolsApagadas, ct);
        prompt.Append(await ComplementosAsync(op with { AgenteId = cfg.Agente.Id }, apagadas, ct));

        if (confirmar && !string.IsNullOrWhiteSpace(op.Confirmada))
            prompt.Append("\n\nPROPUESTA QUE EL USUARIO ACABA DE CONFIRMAR CON EL BOTON. Haz exactamente estas llamadas, con estos mismos datos y dryRun=false, y luego di el resultado:\n").Append(op.Confirmada);

        AiChatResult res;
        using (IaOrigen.Fijar(IaOrigen.AsistentePaty))
        // Sin un archivo de datos adjunto, sus tools solo gastarian tokens.
        using (AsistentePaty.FijarFiltro(op.Modo == PatyModo.Preguntar, op.ConTablas ? apagadas : apagadas.Concat(PatyHerramientas.DeArchivo)))
        using (confirmar && permitidas is null ? null : AsistentePaty.FijarSoloPropuestas(confirmar ? permitidas : null))
            res = await _ia.TestChatAsync(cfg.Agente!.Id, turnos, prompt.ToString(), bearerToken, ct: ct);

        var tools = (res.Llamadas ?? Array.Empty<AiToolCall>()).Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!res.Ok && ErroresIa.Amable(res.Error, cfg.Nombre) is { } amable)
        {
            _log?.LogWarning("Paty: fallo del proveedor de IA (agente {Agente}, {Proveedor}): {Error}", cfg.Agente!.Id, PatyAcceso.Proveedor, res.Error);
            return (Falla(amable, ctx), tools);
        }
        if (!res.Ok) return (Falla(res.Error ?? $"{cfg.Nombre} no pudo responder. Intenta de nuevo.", ctx), tools);

        // Si todas las llamadas a una tool fallaron (sin permiso, tablero inexistente...) no hay nada que confirmar: sin boton.
        var fallidas = (res.Llamadas ?? Array.Empty<AiToolCall>()).GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.All(c => c.Fallo)).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Propone(string t) => AsistentePaty.EsEscritura(t) && !fallidas.Contains(t) && (!confirmar || permitidas?.Contains(t, StringComparer.OrdinalIgnoreCase) == false);
        var propuesta = tools.Any(Propone);
        if (creados is not null && propuesta) creados.Llamadas = LlamadasPropuestas(res.Llamadas, Propone);
        var chips = tools.Select(t => Propone(t) ? t + AsistentePaty.SufijoPropuesta : t).ToList();
        var texto = (res.Text ?? "").Trim();
        var cortado = false;
        var documento = op.Documentos ? PatyDocumentos.Extraer(ref texto, out cortado) : null;
        var invalido = false;
        var widget = op.Documentos ? PatyWidgets.Extraer(ref texto, out invalido) : null;
        // El widget solo puede apuntar a un indicador que el agente tiene y que el usuario no apago.
        if (widget is not null && !(await ToolsDelAgenteAsync(cfg.Agente!.Id, ct)).Except(apagadas, StringComparer.OrdinalIgnoreCase).Contains(widget.Config.Tool, StringComparer.OrdinalIgnoreCase))
            (widget, invalido) = (null, true);
        var sinCaso = false;
        var integracion = op.Documentos ? IntegracionesCatalogo.Extraer(ref texto, out sinCaso) : null;
        if (integracion is not null && op.Integraciones?.Contains(integracion.Caso) != true) (integracion, sinCaso) = (null, true);
        texto = texto.Replace("**", "").Replace("`", "").Trim();
        if (invalido) texto = (texto + "\n\nNo pude armar ese widget: a\u00fan no tengo un indicador para esos datos.").Trim();
        if (sinCaso) texto = (texto + "\n\nNo pude armar esa integraci\u00f3n: ese tipo de conexi\u00f3n no existe o no tienes permiso sobre ese m\u00f3dulo.").Trim();
        if (texto.Length == 0 && integracion is not null) texto = "Te dej\u00e9 el borrador de la integraci\u00f3n a la derecha. Completa la conexi\u00f3n y pru\u00e9bala.";
        if (texto.Length == 0 && widget is not null) texto = "Te dej\u00e9 el widget a la derecha.";
        if (cortado) texto = (texto + "\n\nEl documento qued\u00f3 muy largo y se cort\u00f3, as\u00ed que no lo guard\u00e9. P\u00eddemelo m\u00e1s corto o por partes.").Trim();
        if (texto.Length == 0 && documento is not null) texto = "Te dej\u00e9 el documento a la derecha. Rev\u00edsalo antes de usarlo.";
        if (creados is not null) (creados.Documento, creados.Widget, creados.Integracion) = (documento, widget, integracion);
        if (op.Modo == PatyModo.Preguntar && AsistentePaty.InvitaAlBoton(texto) && !texto.Contains("Actuar", StringComparison.Ordinal)) texto = PedirEnPreguntar;
        if (!propuesta && !confirmar && op.Modo != PatyModo.Preguntar) texto = AsistentePaty.SinInvitacionAlBoton(texto);
        if (propuesta) texto = AsistentePaty.ConBoton(texto, AsistentePaty.BotonConfirmar(chips));
        var falta = ToolQueFalta(ref texto, apagadas);
        if (texto.Length == 0) texto = falta is null ? "No tengo una respuesta para eso." : $"Para responder eso necesito \u00ab{PatyHerramientas.Descripcion(falta)}\u00bb, que est\u00e1 apagada en Contexto.";
        return (new AsistenteRespuestaDto(true, texto, null, chips, propuesta, Enlaces(tools, ctx.Modulo), Sugerencias(ctx, propuesta), ToolApagada: falta), tools);
    }

    /// <summary>Las llamadas que se propusieron, una por linea. Si el modelo corrigio una (la primera fallo), queda la que paso.
    /// Null = son demasiado largas: el modelo confirma con lo que hay en la conversacion.</summary>
    private static string? LlamadasPropuestas(IReadOnlyList<AiToolCall>? llamadas, Func<string, bool> propone)
    {
        var l = string.Join('\n', (llamadas ?? Array.Empty<AiToolCall>()).Where(c => !c.Fallo && propone(c.Name)).Select(c => $"{c.Name} {c.ArgumentsJson}").Distinct());
        return l.Length is 0 or > 12_000 ? null : l;
    }

    private static AsistenteRespuestaDto Falla(string error, AsistenteContextoDto ctx)
        => new(false, null, error, Array.Empty<string>(), false, Array.Empty<AsistenteEnlaceDto>(), Sugerencias(ctx, false));

    /// <summary>Texto con el modulo y el registro en foco (hoy: la tarea abierta en Tareas).</summary>
    private async Task<string> ContextoAsync(AsistenteContextoDto ctx, CancellationToken ct)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(ctx.Modulo)) sb.Append("- Modulo: ").Append(ctx.Modulo!.Trim()).Append('\n');
        if (ctx.TableroId is Guid tb)
        {
            var nom = await _db.Set<Domain.Entities.Tablero>().AsNoTracking().Where(x => x.Id == tb).Select(x => x.Nombre).FirstOrDefaultAsync(ct);
            if (nom is not null) sb.Append("- Tablero abierto: ").Append(nom).Append('\n');
        }
        if (string.Equals(ctx.RegistroTipo, "tarea", StringComparison.OrdinalIgnoreCase) && ctx.RegistroId is Guid id)
        {
            var t = await _db.Tareas.AsNoTracking().Where(x => x.Id == id && !x.Eliminada)
                .Select(x => new
                {
                    x.NumeroTarea,
                    x.Titulo,
                    x.Descripcion,
                    x.Progreso,
                    x.FechaVencimiento,
                    x.FechaCompletada,
                    x.Cerrada,
                    Estado = x.Estado != null ? x.Estado.Nombre : null,
                    Prioridad = x.PrioridadOpcion != null ? x.PrioridadOpcion.Nombre : null,
                    Responsable = x.AsignadoPersona != null ? (x.AsignadoPersona.Nombres + " " + x.AsignadoPersona.Apellidos).Trim() : null,
                    Sub = x.Subtareas.Where(s => !s.Eliminada).Select(s => new { s.Titulo, Hecha = s.FechaCompletada != null || s.Cerrada }).ToList(),
                    Coms = x.Comentarios.OrderByDescending(c => c.CreatedAt).Take(3).Select(c => c.Texto).ToList(),
                })
                .FirstOrDefaultAsync(ct);
            if (t is not null)
            {
                sb.Append("- Tarea en foco: ").Append(t.NumeroTarea).Append(" \"").Append(t.Titulo).Append("\"\n");
                sb.Append("  Etapa: ").Append(t.Estado ?? "-").Append(" | Prioridad: ").Append(t.Prioridad ?? "-")
                  .Append(" | Responsable: ").Append(t.Responsable ?? "sin asignar").Append(" | Progreso: ").Append(t.Progreso).Append("%\n");
                sb.Append("  Vence: ").Append(t.FechaVencimiento?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "sin fecha")
                  .Append(t.FechaCompletada is not null || t.Cerrada ? " | YA TERMINADA" : "").Append('\n');
                if (!string.IsNullOrWhiteSpace(t.Descripcion)) sb.Append("  Descripcion: ").Append(Corto(t.Descripcion!, 500)).Append('\n');
                if (t.Sub.Count > 0)
                    sb.Append("  Checklist (subtareas): ").Append(string.Join("; ", t.Sub.Select(s => (s.Hecha ? "[x] " : "[ ] ") + s.Titulo))).Append('\n');
                if (t.Coms.Count > 0)
                    sb.Append("  Ultimos comentarios: ").Append(string.Join(" | ", t.Coms.Select(c => Corto(c, 200)))).Append('\n');
                sb.Append("  Si el usuario dice \"esta tarea\", se refiere a esta. Si pide redactar una actualizacion, ")
                  .Append("escribe solo el texto del comentario listo para pegar.\n");
            }
        }
        return sb.ToString().TrimEnd();
    }

    private static string Corto(string s, int max) => s.Length <= max ? s : s[..max] + "...";

    /// <summary>Accesos directos a los modulos segun las tools que uso (la UI los muestra como enlaces).</summary>
    private static IReadOnlyList<AsistenteEnlaceDto> Enlaces(IEnumerable<string> tools, string? modulo)
    {
        var res = new List<AsistenteEnlaceDto>();
        void Add(string texto, string url) { if (!res.Any(e => e.Url == url)) res.Add(new AsistenteEnlaceDto(texto, url)); }
        foreach (var n in tools.Select(t => t.ToLowerInvariant()))
        {
            if (n.Contains("tarea") && modulo != "tareas") Add("Ir a Tareas", "/tareas");
            else if (n.Contains("pqr")) Add("Ir a PQRSD", "/pqrs");
            else if (n.Contains("crear_unidad")) Add("Ir a Unidades", "/distribucion");
            else if (n.Contains("tercero")) Add("Ir a Terceros", "/directorio");
            else if (n.Contains("contrato")) Add("Ir a Contratos", "/contratos");
            else if (n.Contains("siniestro")) Add("Ir a Siniestros", "/siniestros");
            else if (n.Contains("mantenimiento")) Add("Ir a Mantenimiento", "/mantenimiento");
            else if (n.Contains("poliza") || n.Contains("seguro")) Add("Ir a Seguros", "/seguros");
            else if (n.Contains("comunicado")) Add("Ir a Comunicaciones", "/comunicaciones");
            else if (n.Contains("servicios")) Add("Ir a Servicios", "/servicios");
        }
        return res.Take(3).ToList();
    }

    private static IReadOnlyList<string> Sugerencias(AsistenteContextoDto ctx, bool propuesta)
    {
        if (propuesta) return Array.Empty<string>();
        var enTareas = string.Equals(ctx.Modulo, "tareas", StringComparison.OrdinalIgnoreCase);
        if (enTareas && ctx.RegistroId is not null)
            return new[] { "Resume esta tarea", "\u00bfQu\u00e9 falta para cerrarla?", "Redacta una actualizaci\u00f3n" };
        if (enTareas)
            return new[] { "\u00bfQu\u00e9 tareas est\u00e1n vencidas?", "\u00bfQu\u00e9 vence esta semana?", "Crear una tarea" };
        return new[] { "\u00bfQu\u00e9 tengo pendiente hoy?", "\u00bfQu\u00e9 PQRSD vencen pronto?", "Crear una tarea" };
    }
}
