using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Common;
using Propia.Application.Integraciones;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Jobs;

/// <summary>
/// Integraciones activas: manda los avisos de PQRSD nuevas (con reintentos) y corre las consultas de pagos que ya tocan.
/// Corre sin request: itera las copropiedades con SetTenant + CloseConnectionAsync para que RLS devuelva sus filas.
/// </summary>
public class IntegracionesJob : IBackgroundJob
{
    public string Nombre => "Integraciones";
    public int FrecuenciaMinutos => 2;

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IIntegracionesService _integraciones;
    private readonly ILogger<IntegracionesJob> _log;

    public IntegracionesJob(PropiaDbContext db, ITenantContext tenant, IIntegracionesService integraciones, ILogger<IntegracionesJob> log)
    {
        _db = db; _tenant = tenant; _integraciones = integraciones; _log = log;
    }

    public async Task<object?> EjecutarAsync(CancellationToken ct)
    {
        var tenantIds = await _db.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);
        int enviados = 0, recibidos = 0, errores = 0;
        foreach (var tid in tenantIds)
        {
            try
            {
                _tenant.SetTenant(tid);
                await _db.Database.CloseConnectionAsync(); // el interceptor aplica app.tenant_id al reabrir
                var r = await _integraciones.ProcesarPendientesAsync(ct);
                enviados += r.Enviados; recibidos += r.Recibidos; errores += r.Errores;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errores++;
                _log.LogError(ex, "Integraciones: fallo en la copropiedad {Tenant}", tid);
            }
            finally { _db.ChangeTracker.Clear(); }
        }
        return new { enviados, recibidos, errores };
    }
}
