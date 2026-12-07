using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.InfraestructuraIa;

/// <summary>
/// Columna "Agentes PROPIA" de Canales: agentes del tenant activo con su actividad REAL. Fuentes (solo lectura):
/// ai_usage_logs (toda llamada a la IA deja fila con agente, hora y origen -IaOrigen-) y ai_agent_run_logs
/// (pasos de los agentes de WhatsApp). Tenant por query filter + RLS; sin tenant -> lista vacia.
/// </summary>
public sealed class AgentesActividadService : IAgentesActividadService
{
    /// <summary>Ventana en la que un agente con actividad se considera "trabajando".</summary>
    public static readonly TimeSpan VentanaTrabajando = TimeSpan.FromMinutes(3);

    private static readonly TimeSpan Co = TimeSpan.FromHours(-5);

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;

    public AgentesActividadService(PropiaDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<IReadOnlyList<AgenteActividadDto>> ListarAsync(CancellationToken ct = default)
    {
        if (_tenant.CurrentTenantId is not Guid) return Array.Empty<AgenteActividadDto>();

        var agentes = await _db.AiAgents.AsNoTracking()
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
            .Select(a => new { a.Id, a.Name, a.Role, a.Provider, a.Model, a.IsActive })
            .ToListAsync(ct);
        if (agentes.Count == 0) return Array.Empty<AgenteActividadDto>();

        var ahora = DateTimeOffset.UtcNow;
        var desde = ahora.AddDays(-30); // la columna mira el ultimo mes (indice tenant_id + created_at)
        var hoyCo = ahora.ToOffset(Co);
        var inicioHoy = new DateTimeOffset(hoyCo.Year, hoyCo.Month, hoyCo.Day, 0, 0, 0, Co).ToUniversalTime();

        // Ultimo uso por agente (hora + origen) y ejecuciones de hoy (dia de Colombia).
        var ultimos = await _db.AiUsageLogs.AsNoTracking()
            .Where(u => u.AgentId != null && u.CreatedAt >= desde)
            .GroupBy(u => u.AgentId!.Value)
            .Select(g => g.OrderByDescending(u => u.CreatedAt).Select(u => new { Agente = u.AgentId!.Value, u.CreatedAt, u.Source }).First())
            .ToListAsync(ct);
        var hoy = await _db.AiUsageLogs.AsNoTracking()
            .Where(u => u.AgentId != null && u.CreatedAt >= inicioHoy)
            .GroupBy(u => u.AgentId!.Value)
            .Select(g => new { Agente = g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Agente, x => x.N, ct);

        // Ultimo paso de bitacora por agente (WhatsApp): titulo + contenido recortado.
        var pasos = await _db.AiAgentRunLogs.AsNoTracking()
            .Where(l => l.OccurredAt >= desde)
            .GroupBy(l => l.AgentId)
            .Select(g => g.OrderByDescending(l => l.OccurredAt).Select(l => new { Agente = l.AgentId, l.OccurredAt, l.Title, l.Content }).First())
            .ToListAsync(ct);

        var res = new List<AgenteActividadDto>(agentes.Count);
        foreach (var a in agentes)
        {
            var u = ultimos.FirstOrDefault(x => x.Agente == a.Id);
            var p = pasos.FirstOrDefault(x => x.Agente == a.Id);

            // La actividad mas reciente manda: bitacora (paso concreto) o uso (origen).
            DateTimeOffset? ultima = u?.CreatedAt;
            string? tarea = u is null ? null : IaOrigen.Etiqueta(u.Source);
            string? detalle = null;
            if (p is not null && (ultima is null || p.OccurredAt >= ultima.Value.AddSeconds(-30)))
            {
                if (ultima is null || p.OccurredAt > ultima) ultima = p.OccurredAt;
                tarea = IaOrigen.Etiqueta(IaOrigen.WhatsApp);
                detalle = Recortar(string.IsNullOrWhiteSpace(p.Content) ? p.Title : p.Title + ": " + p.Content, 160);
            }

            var estado = !a.IsActive ? "apagado"
                : ultima is { } t && ahora - t <= VentanaTrabajando ? "trabajando"
                : "espera";

            res.Add(new AgenteActividadDto(a.Id, a.Name, a.Role, a.Provider, a.Model, estado, ultima, tarea, detalle,
                hoy.TryGetValue(a.Id, out var n) ? n : 0));
        }

        // Primero los que trabajan, luego en espera (mas reciente primero) y al final los apagados.
        return res
            .OrderBy(x => x.Estado == "trabajando" ? 0 : x.Estado == "espera" ? 1 : 2)
            .ThenByDescending(x => x.UltimaActividad ?? DateTimeOffset.MinValue)
            .ToList();
    }

    private static string Recortar(string s, int max)
    {
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "\u2026";
    }
}
