using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Common;
using Propia.Application.Comunicaciones;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Jobs;

/// <summary>
/// Comunicados (2.14): cada 2 minutos arranca los programados cuya hora llego y manda los correos y WhatsApp pendientes.
/// Itera las copropiedades con SetTenant + CloseConnection (RLS). El scheduler corre los jobs en fila, asi que el tiempo
/// por pasada es corto: un comunicado grande sigue en la siguiente.
/// </summary>
public class EnvioComunicadosJob : IBackgroundJob
{
    public string Nombre => "EnvioComunicados";
    public int FrecuenciaMinutos => 2;

    private static readonly TimeSpan PorCopropiedad = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan PorPasada = TimeSpan.FromSeconds(90);

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IComunicacionesService _comunicaciones;
    private readonly ILogger<EnvioComunicadosJob> _log;

    public EnvioComunicadosJob(PropiaDbContext db, ITenantContext tenant, IComunicacionesService comunicaciones, ILogger<EnvioComunicadosJob> log)
    {
        _db = db; _tenant = tenant; _comunicaciones = comunicaciones; _log = log;
    }

    public async Task<object?> EjecutarAsync(CancellationToken ct)
    {
        // En orden distinto cada vez: si una copropiedad agota la pasada, las demas no esperan siempre detras de ella.
        var tenantIds = await _db.Tenants.AsNoTracking().Select(t => t.Id).ToArrayAsync(ct);
        Random.Shared.Shuffle(tenantIds);
        var hasta = DateTimeOffset.UtcNow + PorPasada;
        int iniciados = 0, devueltos = 0, enviados = 0, fallidos = 0, completados = 0, errores = 0;
        foreach (var tid in tenantIds)
        {
            if (DateTimeOffset.UtcNow >= hasta) break;
            try
            {
                _tenant.SetTenant(tid);
                await _db.Database.CloseConnectionAsync(); // el interceptor aplica app.tenant_id al reabrir
                var r = await _comunicaciones.ProcesarPendientesAsync(PorCopropiedad, ct);
                iniciados += r.Iniciados; devueltos += r.Devueltos; enviados += r.Enviados; fallidos += r.Fallidos; completados += r.Completados;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errores++;
                _log.LogError(ex, "[Comunicados] El envio fallo en la copropiedad {TenantId}", tid);
            }
            finally { _db.ChangeTracker.Clear(); }
        }
        return new { iniciados, devueltos, enviados, fallidos, completados, errores };
    }
}
