using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Common;
using Propia.Application.Firmas;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Jobs;

/// <summary>
/// Firmas, Ola 2: cada hora vence los sobres cuya fecha limite paso (aviso al autor) y manda los recordatorios
/// automaticos (Configuracion de firmas: activos + cada N dias) a quienes les toca firmar. Corre sin request: itera
/// las copropiedades con SetTenant + CloseConnectionAsync para que RLS devuelva sus filas.
/// </summary>
public class FirmasPendientesJob : IBackgroundJob
{
    public string Nombre => "FirmasPendientes";
    public int FrecuenciaMinutos => 60;

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IFirmasService _firmas;
    private readonly ILogger<FirmasPendientesJob> _log;

    public FirmasPendientesJob(PropiaDbContext db, ITenantContext tenant, IFirmasService firmas, ILogger<FirmasPendientesJob> log)
    {
        _db = db; _tenant = tenant; _firmas = firmas; _log = log;
    }

    public async Task<object?> EjecutarAsync(CancellationToken ct)
    {
        var tenantIds = await _db.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);
        int vencidos = 0, recordatorios = 0, errores = 0;
        foreach (var tid in tenantIds)
        {
            try
            {
                _tenant.SetTenant(tid);
                await _db.Database.CloseConnectionAsync(); // el interceptor aplica app.tenant_id al reabrir
                var (v, r) = await _firmas.ProcesarPendientesAsync(ct);
                vencidos += v; recordatorios += r;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errores++;
                _log.LogError(ex, "FirmasPendientes: fallo en la copropiedad {Tenant}", tid);
            }
            finally { _db.ChangeTracker.Clear(); }
        }
        return new { vencidos, recordatorios, errores };
    }
}
