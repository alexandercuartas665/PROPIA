using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.InfraestructuraIa;

/// <summary>
/// Asistente Paty (ver AsistentePaty). Resuelve el agente que la respalda en la copropiedad activa, arma el
/// contexto de donde esta el usuario (modulo + registro en foco) y llama a la IA con el token del usuario
/// (las tools MCP heredan sus permisos). No guarda historial: la conversacion vive en el circuito del usuario.
/// </summary>
public sealed class AsistentePatyService : IAsistentePatyService
{
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IAiInferenceService _ia;

    public AsistentePatyService(PropiaDbContext db, ITenantContext tenant, IAiInferenceService ia)
    {
        _db = db;
        _tenant = tenant;
        _ia = ia;
    }

    // =============================== configuracion ===============================

    public async Task<AsistenteConfigDto> ConfigAsync(bool esAdmin, CancellationToken ct = default)
    {
        if (_tenant.CurrentTenantId is not Guid tid)
            return new AsistenteConfigDto(AsistentePaty.NombrePorDefecto, null, Array.Empty<AsistenteAgenteDto>(), false);
        var t = await _db.Tenants.AsNoTracking().Where(x => x.Id == tid)
            .Select(x => new { x.AsistenteAgentId, x.AsistenteNombre }).FirstOrDefaultAsync(ct);
        var agentes = await CandidatosAsync(ct);
        var elegido = Elegir(agentes, t?.AsistenteAgentId);
        var nombre = string.IsNullOrWhiteSpace(t?.AsistenteNombre) ? AsistentePaty.NombrePorDefecto : t!.AsistenteNombre!.Trim();
        return new AsistenteConfigDto(nombre, elegido, agentes, esAdmin);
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
            .Select(a => new { a.Id, a.Name, a.Provider, a.IsActive })
            .ToListAsync(ct);
        return filas.Select(a => new AsistenteAgenteDto(a.Id, a.Name, a.Provider.ToString(), a.IsActive)).ToList();
    }

    /// <summary>El configurado si existe y esta activo; si no, el primero activo. Null = Paty no esta disponible.</summary>
    private static AsistenteAgenteDto? Elegir(IReadOnlyList<AsistenteAgenteDto> agentes, Guid? configurado)
        => agentes.FirstOrDefault(a => a.Id == configurado && a.Activo) ?? agentes.FirstOrDefault(a => a.Activo);

    // =============================== conversacion ===============================

    public async Task<AsistenteRespuestaDto> ResponderAsync(AsistenteMensajeRequest req, string? bearerToken, CancellationToken ct = default)
    {
        var cfg = await ConfigAsync(false, ct);
        var ctx = req.Contexto ?? new AsistenteContextoDto();
        if (cfg.Agente is null)
            return Falla("No hay un agente de IA activo para el asistente. Enciende uno en IA > Agentes.", ctx);

        var turnos = (req.Turnos ?? Array.Empty<AsistenteTurnoDto>())
            .Where(x => !string.IsNullOrWhiteSpace(x.Texto))
            .TakeLast(AsistentePaty.MaxTurnos)
            .Select(x => new AiChatTurn(x.Rol == "assistant" ? "assistant" : "user",
                x.Texto.Length > AsistentePaty.MaxTextoTurno ? x.Texto[..AsistentePaty.MaxTextoTurno] : x.Texto))
            .ToList();
        if (req.ConfirmarAccion) turnos.Add(new AiChatTurn("user", AsistentePaty.TextoConfirmar));
        if (turnos.Count == 0 || turnos[^1].Role != "user")
            return Falla("Escribe tu pregunta.", ctx);

        var copropiedad = await _db.Tenants.AsNoTracking().Where(x => x.Id == _tenant.CurrentTenantId)
            .Select(x => x.Nombre).FirstOrDefaultAsync(ct) ?? "la copropiedad";
        var prompt = new StringBuilder(AsistentePaty.Persona(cfg.Nombre, copropiedad));
        var donde = await ContextoAsync(ctx, ct);
        if (donde.Length > 0) prompt.Append("\n\nDONDE ESTA EL USUARIO AHORA:\n").Append(donde);
        var agentePrompt = await _db.AiAgents.AsNoTracking().Where(a => a.Id == cfg.Agente.Id)
            .Select(a => a.SystemPrompt).FirstOrDefaultAsync(ct);
        if (!string.IsNullOrWhiteSpace(agentePrompt)) prompt.Append("\n\nINSTRUCCIONES DEL AGENTE:\n").Append(agentePrompt);

        AiChatResult res;
        // Sin el boton (ConfirmarAccion) toda tool que escribe corre en dry-run: solo se propone.
        using (IaOrigen.Fijar(IaOrigen.AsistentePaty))
        using (req.ConfirmarAccion ? null : AsistentePaty.FijarSoloPropuestas())
            res = await _ia.TestChatAsync(cfg.Agente.Id, turnos, prompt.ToString(), bearerToken, ct: ct);

        if (!res.Ok) return Falla(res.Error ?? $"{cfg.Nombre} no pudo responder. Intenta de nuevo.", ctx);

        var llamadas = res.Llamadas ?? Array.Empty<AiToolCall>();
        var propuesta = !req.ConfirmarAccion && llamadas.Any(c => AsistentePaty.EsEscritura(c.Name));
        var chips = llamadas.Select(c => propuesta && AsistentePaty.EsEscritura(c.Name) ? c.Name + AsistentePaty.SufijoPropuesta : c.Name).Distinct().ToList();
        var texto = (res.Text ?? "").Replace("**", "").Trim();
        if (texto.Length == 0) texto = "No tengo una respuesta para eso.";
        return new AsistenteRespuestaDto(true, texto, null, chips, propuesta, Enlaces(llamadas, ctx), Sugerencias(ctx, propuesta));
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
    private static IReadOnlyList<AsistenteEnlaceDto> Enlaces(IReadOnlyList<AiToolCall> llamadas, AsistenteContextoDto ctx)
    {
        var res = new List<AsistenteEnlaceDto>();
        void Add(string texto, string url) { if (!res.Any(e => e.Url == url)) res.Add(new AsistenteEnlaceDto(texto, url)); }
        foreach (var n in llamadas.Select(c => c.Name.ToLowerInvariant()))
        {
            if (n.Contains("tarea") && ctx.Modulo != "tareas") Add("Ir a Tareas", "/tareas");
            else if (n.Contains("pqr")) Add("Ir a PQRSD", "/pqrs");
            else if (n.Contains("contrato")) Add("Ir a Contratos", "/contratos");
            else if (n.Contains("poliza") || n.Contains("seguro")) Add("Ir a Seguros", "/seguros");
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
