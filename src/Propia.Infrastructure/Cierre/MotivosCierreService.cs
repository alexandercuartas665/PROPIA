using Microsoft.EntityFrameworkCore;
using Propia.Application.Cierre;
using Propia.Application.Common;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Cierre;

/// <summary>
/// CRUD + siembra perezosa de motivos de cierre por modulo. Tenant-scoped (RLS).
/// </summary>
public class MotivosCierreService : IMotivosCierreService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;

    public MotivosCierreService(PropiaDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    // Defaults por modulo: cubren las 3 clasificaciones (correcta / via interna agotada / perdida).
    private static readonly Dictionary<string, (string Nombre, ClasificacionCierre Clas)[]> Base = new()
    {
        [ModuloCierre.Pqrsd] = new[]
        {
            ("Resuelto y respondido", ClasificacionCierre.CierreCorrecto),
            ("Acuerdo con el solicitante", ClasificacionCierre.CierreCorrecto),
            ("V\u00eda interna agotada", ClasificacionCierre.ViaInternaAgotada),
            ("Desistido / sin respuesta del solicitante", ClasificacionCierre.Perdida),
        },
        [ModuloCierre.Tareas] = new[]
        {
            ("Resuelta satisfactoriamente", ClasificacionCierre.CierreCorrecto),
            ("Completada con observaciones", ClasificacionCierre.CierreCorrecto),
            ("V\u00eda interna agotada", ClasificacionCierre.ViaInternaAgotada),
            ("Descartada / no aplica", ClasificacionCierre.Perdida),
        },
    };

    private static string Norm(string modulo) =>
        string.Equals(modulo, ModuloCierre.Pqrsd, StringComparison.OrdinalIgnoreCase) ? ModuloCierre.Pqrsd : ModuloCierre.Tareas;

    private async Task AsegurarBaseAsync(string modulo, CancellationToken ct)
    {
        if (_tenant.CurrentTenantId is not Guid tid) return;
        if (await _db.MotivosCierre.AnyAsync(m => m.Modulo == modulo, ct))
        {
            // Motivo base sembrado antes sin tilde. Idempotente: tras el cambio es un UPDATE de 0 filas.
            await _db.MotivosCierre.Where(m => m.EsBase && m.Nombre == "Via interna agotada")
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Nombre, "V\u00eda interna agotada"), ct);
            return;
        }
        if (!Base.TryGetValue(modulo, out var defs)) return;
        var orden = 0;
        foreach (var (nombre, clas) in defs)
        {
            _db.MotivosCierre.Add(new MotivoCierre
            {
                TenantId = tid,
                Modulo = modulo,
                Nombre = nombre,
                Clasificacion = clas,
                EsBase = true,
                Activo = true,
                Orden = orden++
            });
        }
        try { await _db.SaveChangesAsync(ct); } catch { _db.ChangeTracker.Clear(); }  // carrera concurrente -> ignorar
    }

    public async Task<IReadOnlyList<MotivoCierreDto>> ListarAsync(string modulo, bool incluirInactivos, CancellationToken ct = default)
    {
        modulo = Norm(modulo);
        await AsegurarBaseAsync(modulo, ct);
        var q = _db.MotivosCierre.AsNoTracking().Where(m => m.Modulo == modulo);
        if (!incluirInactivos) q = q.Where(m => m.Activo);
        return await q.OrderBy(m => m.Orden).ThenBy(m => m.Nombre)
            .Select(m => new MotivoCierreDto(m.Id, m.Modulo, m.Nombre, m.Clasificacion, m.EsBase, m.Activo, m.Orden))
            .ToListAsync(ct);
    }

    public async Task<MotivoCierreDto> CrearAsync(string modulo, GuardarMotivoCierreRequest req, CancellationToken ct = default)
    {
        if (_tenant.CurrentTenantId is not Guid tid) throw new InvalidOperationException("No hay copropiedad activa.");
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("El nombre del motivo es obligatorio.");
        modulo = Norm(modulo);
        var maxOrden = await _db.MotivosCierre.Where(m => m.Modulo == modulo).Select(m => (int?)m.Orden).MaxAsync(ct) ?? -1;
        var m = new MotivoCierre
        {
            TenantId = tid,
            Modulo = modulo,
            Nombre = await NombreValidoAsync(req.Nombre, modulo, null, ct),
            Clasificacion = req.Clasificacion,
            EsBase = false,
            Activo = req.Activo ?? true,
            Orden = req.Orden ?? (maxOrden + 1)
        };
        _db.MotivosCierre.Add(m);
        await _db.SaveChangesAsync(ct);
        return new MotivoCierreDto(m.Id, m.Modulo, m.Nombre, m.Clasificacion, m.EsBase, m.Activo, m.Orden);
    }

    public async Task<MotivoCierreDto?> ActualizarAsync(Guid id, GuardarMotivoCierreRequest req, CancellationToken ct = default)
    {
        var m = await _db.MotivosCierre.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return null;
        if (!string.IsNullOrWhiteSpace(req.Nombre)) m.Nombre = await NombreValidoAsync(req.Nombre, m.Modulo, m.Id, ct);
        if (m.Activo && req.Activo == false) await ExigirOtroActivoAsync(m, ct);
        m.Clasificacion = req.Clasificacion;
        if (req.Orden is int o) m.Orden = o;
        if (req.Activo is bool a) m.Activo = a;
        await _db.SaveChangesAsync(ct);
        return new MotivoCierreDto(m.Id, m.Modulo, m.Nombre, m.Clasificacion, m.EsBase, m.Activo, m.Orden);
    }

    public async Task<bool> EliminarAsync(Guid id, CancellationToken ct = default)
    {
        var m = await _db.MotivosCierre.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return false;
        if (m.Activo) await ExigirOtroActivoAsync(m, ct);
        // Los base y los que ya usa algun cierre no se borran (se desactivan): el caso cerrado conserva su motivo.
        var enUso = await _db.PqrsdExpedientes.AnyAsync(x => x.MotivoCierreId == id, ct)
            || await _db.Tareas.IgnoreQueryFilters().AnyAsync(t => t.TenantId == m.TenantId && t.MotivoCierreId == id, ct);
        if (m.EsBase || enUso) { m.Activo = false; }
        else _db.MotivosCierre.Remove(m);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<string> NombreValidoAsync(string nombre, string modulo, Guid? excepto, CancellationToken ct)
    {
        var n = nombre.Trim();
        if (n.Length > 120) throw new InvalidOperationException("El nombre del motivo es muy largo (m\u00e1ximo 120 letras).");
        if (await _db.MotivosCierre.AnyAsync(m => m.Modulo == modulo && m.Nombre.ToLower() == n.ToLower() && m.Id != excepto, ct))
            throw new InvalidOperationException("Ya existe un motivo con ese nombre.");
        return n;
    }

    // Sin motivos activos no se podria cerrar nada.
    private async Task ExigirOtroActivoAsync(MotivoCierre m, CancellationToken ct)
    {
        if (!await _db.MotivosCierre.AnyAsync(x => x.Modulo == m.Modulo && x.Id != m.Id && x.Activo, ct))
            throw new InvalidOperationException("Debe quedar al menos un motivo activo para poder cerrar.");
    }
}
