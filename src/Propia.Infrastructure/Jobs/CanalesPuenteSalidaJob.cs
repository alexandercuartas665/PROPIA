using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Canales;
using Propia.Application.Common;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Jobs;

/// <summary>
/// Modulo Canales, Fase 4: salida pendiente por WhatsApp (cambios de estado publicados por el SaveChanges y reintentos de
/// mensajes del equipo). Cada 2 minutos; itera las copropiedades con SetTenant + CloseConnection (RLS).
/// </summary>
public class CanalesPuenteSalidaJob : IBackgroundJob
{
    public string Nombre => "CanalesPuenteSalida";
    public int FrecuenciaMinutos => 2;

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICanalPuenteService _puente;
    private readonly ILogger<CanalesPuenteSalidaJob> _log;

    public CanalesPuenteSalidaJob(PropiaDbContext db, ITenantContext tenant, ICanalPuenteService puente, ILogger<CanalesPuenteSalidaJob> log)
    {
        _db = db; _tenant = tenant; _puente = puente; _log = log;
    }

    public async Task<object?> EjecutarAsync(CancellationToken ct)
    {
        var tenantIds = await _db.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);
        int enviados = 0, errores = 0;
        foreach (var tid in tenantIds)
        {
            try
            {
                _tenant.SetTenant(tid);
                await _db.Database.CloseConnectionAsync();
                enviados += await _puente.EnviarPendientesAsync(null, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errores++;
                _db.ChangeTracker.Clear();
                _log.LogError(ex, "[Canales] Salida por WhatsApp fallo en la copropiedad {TenantId}", tid);
            }
        }
        return new { enviados, errores };
    }
}
