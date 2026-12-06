using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Canales;
using Propia.Application.Common;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Jobs;

/// <summary>
/// Modulo Canales, Fase 3: RESUMEN DIARIO sin IA de los canales con actividad. Corre cada hora; desde las 7:00 (hora de
/// Colombia) publica una vez al dia por canal (Canal.UltimoResumenAt). Sin contexto de request: itera las copropiedades
/// con SetTenant + CloseConnection para respetar RLS y el query filter.
/// </summary>
public class CanalesResumenDiarioJob : IBackgroundJob
{
    public const int HoraLocal = 7;
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);

    public string Nombre => "CanalesResumenDiario";
    public int FrecuenciaMinutos => 60;

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICanalesResumenService _resumen;
    private readonly ILogger<CanalesResumenDiarioJob> _log;

    public CanalesResumenDiarioJob(PropiaDbContext db, ITenantContext tenant, ICanalesResumenService resumen, ILogger<CanalesResumenDiarioJob> log)
    {
        _db = db; _tenant = tenant; _resumen = resumen; _log = log;
    }

    public Task<object?> EjecutarAsync(CancellationToken ct) => EjecutarAsync(DateTimeOffset.UtcNow, ct);

    public async Task<object?> EjecutarAsync(DateTimeOffset ahora, CancellationToken ct)
    {
        if (ahora.ToOffset(Colombia).Hour < HoraLocal) return new { omitido = "antes de las 7:00" };
        var tenantIds = await _db.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);
        int publicados = 0, errores = 0;
        foreach (var tid in tenantIds)
        {
            try
            {
                _tenant.SetTenant(tid);
                await _db.Database.CloseConnectionAsync(); // el interceptor aplica app.tenant_id al reabrir
                publicados += await _resumen.PublicarResumenesAsync(ahora, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errores++;
                _db.ChangeTracker.Clear();
                _log.LogError(ex, "[Canales] Resumen diario fallo en la copropiedad {TenantId}", tid);
            }
        }
        return new { publicados, errores };
    }
}
