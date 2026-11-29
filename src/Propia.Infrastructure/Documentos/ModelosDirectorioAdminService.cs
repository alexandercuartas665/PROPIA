using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Documentos;

/// <summary>Ver <see cref="IModelosDirectorioAdmin"/>. Tablas globales (sin RLS); el gate es la policy SuperAdmin.</summary>
public sealed class ModelosDirectorioAdminService : IModelosDirectorioAdmin
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ILogger<ModelosDirectorioAdminService> _log;

    public ModelosDirectorioAdminService(PropiaDbContext db, ITenantContext tenant, ILogger<ModelosDirectorioAdminService> log)
    {
        _db = db; _tenant = tenant; _log = log;
    }

    // ===================== Modelos =====================

    public async Task<IReadOnlyList<ModeloDirectorioResumenDto>> ListarAsync(CancellationToken ct)
    {
        await ModeloDirectorioSemilla.AsegurarAsync(_db, ct);
        return await _db.ModelosDirectorio.AsNoTracking().OrderByDescending(m => m.EsPorDefecto).ThenBy(m => m.Nombre)
            .Select(m => new ModeloDirectorioResumenDto(m.Id, m.Nombre, m.Descripcion, m.EsPorDefecto, m.Version, m.Activo, m.Carpetas.Count))
            .ToListAsync(ct);
    }

    public async Task<ModeloDirectorioDto?> ObtenerAsync(Guid id, CancellationToken ct)
    {
        var m = await _db.ModelosDirectorio.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return null;
        var carpetas = await _db.ModeloDirectorioCarpetas.AsNoTracking().Where(c => c.ModeloId == id)
            .Include(c => c.Campos).Include(c => c.Documentos)
            .OrderBy(c => c.Orden).ThenBy(c => c.Nombre).ToListAsync(ct);
        return new ModeloDirectorioDto(m.Id, m.Nombre, m.Descripcion, m.EsPorDefecto, m.Version, m.Activo, carpetas.Select(MapCarpeta).ToList());
    }

    public async Task<ModeloDirectorioDto> CrearAsync(GuardarModeloRequest req, CancellationToken ct)
    {
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre del modelo es obligatorio.");
        if (await _db.ModelosDirectorio.AnyAsync(m => m.Nombre == nombre, ct)) throw new InvalidOperationException("Ya existe un modelo con ese nombre.");

        ModeloDirectorio nuevo;
        if (req.CopiarDeId is { } src)
        {
            var origen = await ObtenerAsync(src, ct) ?? throw new InvalidOperationException("El modelo a copiar no existe.");
            nuevo = ModeloDirectorioSemilla.Construir(nombre, req.Descripcion ?? origen.Descripcion, ADefinicion(origen.Carpetas, null));
        }
        else nuevo = new ModeloDirectorio { Nombre = nombre, Descripcion = Limpio(req.Descripcion) };
        nuevo.Activo = req.Activo ?? true;
        _db.ModelosDirectorio.Add(nuevo);
        await _db.SaveChangesAsync(ct);
        return (await ObtenerAsync(nuevo.Id, ct))!;
    }

    public async Task<bool> ActualizarAsync(Guid id, GuardarModeloRequest req, CancellationToken ct)
    {
        var m = await _db.ModelosDirectorio.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return false;
        if (req.Nombre is not null)
        {
            var n = req.Nombre.Trim();
            if (n.Length == 0) throw new InvalidOperationException("El nombre del modelo es obligatorio.");
            if (n != m.Nombre && await _db.ModelosDirectorio.AnyAsync(x => x.Nombre == n && x.Id != id, ct))
                throw new InvalidOperationException("Ya existe un modelo con ese nombre.");
            m.Nombre = n;
        }
        if (req.Descripcion is not null) m.Descripcion = Limpio(req.Descripcion);
        if (req.Activo is { } a)
        {
            if (!a && m.EsPorDefecto) throw new InvalidOperationException("El modelo por defecto no se puede desactivar.");
            m.Activo = a;
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> MarcarPorDefectoAsync(Guid id, CancellationToken ct)
    {
        var todos = await _db.ModelosDirectorio.ToListAsync(ct);
        var m = todos.FirstOrDefault(x => x.Id == id);
        if (m is null) return false;
        foreach (var x in todos) x.EsPorDefecto = x.Id == id;
        m.Activo = true;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarAsync(Guid id, CancellationToken ct)
    {
        var m = await _db.ModelosDirectorio.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return false;
        if (m.EsPorDefecto) throw new InvalidOperationException("No se puede eliminar el modelo por defecto. Marca otro como predeterminado primero.");
        _db.ModelosDirectorio.Remove(m);   // cascada: carpetas, metadatos y documentos del modelo
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ===================== Carpetas =====================

    public async Task<ModeloCarpetaDto> CrearCarpetaAsync(Guid modeloId, CrearModeloCarpetaRequest req, CancellationToken ct)
    {
        var m = await _db.ModelosDirectorio.FirstOrDefaultAsync(x => x.Id == modeloId, ct) ?? throw new InvalidOperationException("El modelo no existe.");
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre de la carpeta es obligatorio.");
        if (req.ParentId is { } pid && !await _db.ModeloDirectorioCarpetas.AnyAsync(c => c.Id == pid && c.ModeloId == modeloId, ct))
            throw new InvalidOperationException("La carpeta padre no existe en este modelo.");
        var orden = (await _db.ModeloDirectorioCarpetas.Where(c => c.ModeloId == modeloId && c.ParentId == req.ParentId).Select(c => (int?)c.Orden).MaxAsync(ct) ?? -1) + 1;
        var c = new ModeloDirectorioCarpeta { ModeloId = modeloId, ParentId = req.ParentId, Nombre = nombre, Orden = orden };
        _db.ModeloDirectorioCarpetas.Add(c);
        m.Version++;
        await _db.SaveChangesAsync(ct);
        return MapCarpeta(c);
    }

    public async Task<bool> ActualizarCarpetaAsync(Guid carpetaId, ActualizarModeloCarpetaRequest req, CancellationToken ct)
    {
        var c = await _db.ModeloDirectorioCarpetas.FirstOrDefaultAsync(x => x.Id == carpetaId, ct);
        if (c is null) return false;
        if (req.Nombre is not null)
        {
            var n = req.Nombre.Trim();
            if (n.Length == 0) throw new InvalidOperationException("El nombre de la carpeta es obligatorio.");
            c.Nombre = n;
        }
        if (req.Descripcion is not null) c.Descripcion = Limpio(req.Descripcion);
        if (req.LimpiarSistema) c.Sistema = null;
        else if (req.Sistema is not null)
        {
            if (c.ParentId is not null) throw new InvalidOperationException("Solo una carpeta ra\u00edz se puede ligar a un m\u00f3dulo.");
            if (ExpedienteReglas.Sistemas.All(s => s.Clave != req.Sistema)) throw new InvalidOperationException("M\u00f3dulo desconocido.");
            if (await _db.ModeloDirectorioCarpetas.AnyAsync(x => x.ModeloId == c.ModeloId && x.Id != c.Id && x.Sistema == req.Sistema, ct))
                throw new InvalidOperationException("Ese m\u00f3dulo ya est\u00e1 ligado a otra carpeta del modelo.");
            c.Sistema = req.Sistema;
        }
        if (req.EsPlantillaRegistro is { } ep)
        {
            if (ep)
            {
                var padre = c.ParentId is { } p ? await _db.ModeloDirectorioCarpetas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p, ct) : null;
                if (padre?.Sistema is null) throw new InvalidOperationException("Solo una subcarpeta directa de una carpeta ligada a un m\u00f3dulo puede ser plantilla del expediente.");
                c.RolVista ??= RolVistaFolder.Escritura;
            }
            else c.RolVista = null;
            c.EsPlantillaRegistro = ep;
        }
        if (req.LimpiarRolVista) c.RolVista = null;
        else if (req.RolVista is { } rv) c.RolVista = rv;
        await SubirVersionAsync(c.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCarpetaAsync(Guid carpetaId, CancellationToken ct)
    {
        var c = await _db.ModeloDirectorioCarpetas.FirstOrDefaultAsync(x => x.Id == carpetaId, ct);
        if (c is null) return false;
        var todas = await _db.ModeloDirectorioCarpetas.Where(x => x.ModeloId == c.ModeloId).ToListAsync(ct);
        var borrar = new List<ModeloDirectorioCarpeta>();
        void Juntar(ModeloDirectorioCarpeta x) { borrar.Add(x); foreach (var h in todas.Where(h => h.ParentId == x.Id)) Juntar(h); }
        Juntar(c);
        _db.ModeloDirectorioCarpetas.RemoveRange(borrar);   // metadatos y documentos caen en cascada
        await SubirVersionAsync(c.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> MoverCarpetaAsync(Guid carpetaId, int dir, CancellationToken ct)
    {
        var c = await _db.ModeloDirectorioCarpetas.FirstOrDefaultAsync(x => x.Id == carpetaId, ct);
        if (c is null) return false;
        var hermanas = await _db.ModeloDirectorioCarpetas.Where(x => x.ModeloId == c.ModeloId && x.ParentId == c.ParentId)
            .OrderBy(x => x.Orden).ThenBy(x => x.Nombre).ToListAsync(ct);
        var i = hermanas.FindIndex(x => x.Id == carpetaId);
        var j = i + Math.Sign(dir);
        if (i < 0 || j < 0 || j >= hermanas.Count) return true;
        (hermanas[i], hermanas[j]) = (hermanas[j], hermanas[i]);
        for (var k = 0; k < hermanas.Count; k++) hermanas[k].Orden = k;
        await SubirVersionAsync(c.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ===================== Metadatos y documentos esperados =====================

    public async Task<ModeloCampoDto> CrearCampoAsync(Guid carpetaId, GuardarModeloCampoRequest req, CancellationToken ct)
    {
        var c = await _db.ModeloDirectorioCarpetas.FirstOrDefaultAsync(x => x.Id == carpetaId, ct) ?? throw new InvalidOperationException("La carpeta no existe.");
        var label = ValidarCampo(req);
        var orden = (await _db.ModeloDirectorioCampos.Where(x => x.CarpetaId == carpetaId).Select(x => (int?)x.Orden).MaxAsync(ct) ?? -1) + 1;
        var k = new ModeloDirectorioCampo { CarpetaId = carpetaId, Label = label, Tipo = req.Tipo, Opciones = Limpio(req.Opciones), Descripcion = Limpio(req.Descripcion), Obligatorio = req.Obligatorio, Orden = orden };
        _db.ModeloDirectorioCampos.Add(k);
        await SubirVersionAsync(c.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return MapCampo(k);
    }

    public async Task<bool> ActualizarCampoAsync(Guid campoId, GuardarModeloCampoRequest req, CancellationToken ct)
    {
        var k = await _db.ModeloDirectorioCampos.Include(x => x.Carpeta).FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (k is null) return false;
        k.Label = ValidarCampo(req);
        k.Tipo = req.Tipo; k.Opciones = Limpio(req.Opciones); k.Descripcion = Limpio(req.Descripcion); k.Obligatorio = req.Obligatorio;
        await SubirVersionAsync(k.Carpeta!.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCampoAsync(Guid campoId, CancellationToken ct)
    {
        var k = await _db.ModeloDirectorioCampos.Include(x => x.Carpeta).FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (k is null) return false;
        _db.ModeloDirectorioCampos.Remove(k);
        await SubirVersionAsync(k.Carpeta!.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ModeloDocumentoDto> CrearDocumentoAsync(Guid carpetaId, GuardarModeloDocumentoRequest req, CancellationToken ct)
    {
        var c = await _db.ModeloDirectorioCarpetas.FirstOrDefaultAsync(x => x.Id == carpetaId, ct) ?? throw new InvalidOperationException("La carpeta no existe.");
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre del documento es obligatorio.");
        var orden = (await _db.ModeloDirectorioDocumentos.Where(x => x.CarpetaId == carpetaId).Select(x => (int?)x.Orden).MaxAsync(ct) ?? -1) + 1;
        var d = new ModeloDirectorioDocumento { CarpetaId = carpetaId, Nombre = nombre, Obligatorio = req.Obligatorio, Orden = orden };
        _db.ModeloDirectorioDocumentos.Add(d);
        await SubirVersionAsync(c.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return new ModeloDocumentoDto(d.Id, d.Nombre, d.Obligatorio, d.Orden);
    }

    public async Task<bool> ActualizarDocumentoAsync(Guid documentoId, GuardarModeloDocumentoRequest req, CancellationToken ct)
    {
        var d = await _db.ModeloDirectorioDocumentos.Include(x => x.Carpeta).FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return false;
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre del documento es obligatorio.");
        d.Nombre = nombre; d.Obligatorio = req.Obligatorio;
        await SubirVersionAsync(d.Carpeta!.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarDocumentoAsync(Guid documentoId, CancellationToken ct)
    {
        var d = await _db.ModeloDirectorioDocumentos.Include(x => x.Carpeta).FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return false;
        _db.ModeloDirectorioDocumentos.Remove(d);
        await SubirVersionAsync(d.Carpeta!.ModeloId, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ===================== "Actualizar copropiedades" =====================

    public async Task<ModeloPropagacionDto?> ActualizarCopropiedadesAsync(Guid modeloId, bool simular, Guid actorId, string actorEmail, string? ip, CancellationToken ct)
    {
        var m = await _db.ModelosDirectorio.AsNoTracking().FirstOrDefaultAsync(x => x.Id == modeloId, ct);
        if (m is null) return null;
        // Copropiedades vigentes (las canceladas/eliminadas no se tocan). Tenants es global (sin RLS).
        var tenants = await _db.Tenants.AsNoTracking()
            .Where(t => t.Estado != EstadoCopropiedad.CanceladoArchivado && t.Estado != EstadoCopropiedad.Eliminado)
            .OrderBy(t => t.Nombre).Select(t => new { t.Id, t.Nombre }).ToListAsync(ct);

        var filas = new List<ModeloPropagacionFilaDto>();
        var previo = _tenant.CurrentTenantId;
        try
        {
            foreach (var t in tenants)
            {
                // Regla multi-tenant: fijar el tenant y reabrir la conexion para que el interceptor aplique app.tenant_id.
                _tenant.SetTenant(t.Id);
                await _db.Database.CloseConnectionAsync();
                try
                {
                    await using var tx = await _db.Database.BeginTransactionAsync(ct);
                    var r = await new ModeloDirectorioAplicador(_db).AplicarAsync(t.Id, modeloId, ct);
                    if (simular) await tx.RollbackAsync(ct); else await tx.CommitAsync(ct);
                    filas.Add(new ModeloPropagacionFilaDto(t.Id, t.Nombre, r, null));
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "No se pudo aplicar el modelo {ModeloId} a la copropiedad {TenantId}", modeloId, t.Id);
                    filas.Add(new ModeloPropagacionFilaDto(t.Id, t.Nombre, new ModeloAplicacionDto(0, 0, 0, 0, 0), ex.Message));
                }
                finally { _db.ChangeTracker.Clear(); }
            }
        }
        finally
        {
            if (previo is Guid p) _tenant.SetTenant(p); else _tenant.Clear();
            await _db.Database.CloseConnectionAsync();
        }

        var res = new ModeloPropagacionDto(m.Id, m.Nombre, m.Version, simular, filas);
        if (!simular)
        {
            _db.SuperAdminLogs.Add(new SuperAdminLog
            {
                ActorId = actorId,
                ActorEmail = actorEmail,
                Accion = "MODELO_DIRECTORIO_PROPAGATE",
                EntidadAfectada = $"ModeloDirectorio:{m.Id} v{m.Version} (copropiedades {filas.Count}, con cambios {res.ConCambios}, errores {res.Errores})",
                Ip = ip,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await _db.SaveChangesAsync(ct);
        }
        return res;
    }

    // ===================== Internos =====================

    private async Task SubirVersionAsync(Guid modeloId, CancellationToken ct)
    {
        var m = await _db.ModelosDirectorio.FirstOrDefaultAsync(x => x.Id == modeloId, ct);
        if (m is not null) m.Version++;
    }

    private static string ValidarCampo(GuardarModeloCampoRequest req)
    {
        var label = (req.Label ?? "").Trim();
        if (label.Length == 0) throw new InvalidOperationException("El nombre del metadato es obligatorio.");
        if (req.Tipo == TipoCampoTablero.Seleccion && string.IsNullOrWhiteSpace(req.Opciones))
            throw new InvalidOperationException("Un metadato de selecci\u00f3n necesita al menos una opci\u00f3n (una por l\u00ednea).");
        return label;
    }

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static ModeloCampoDto MapCampo(ModeloDirectorioCampo k) => new(k.Id, k.Label, k.Tipo, k.Opciones, k.Descripcion, k.Obligatorio, k.Orden);

    private static ModeloCarpetaDto MapCarpeta(ModeloDirectorioCarpeta c) => new(
        c.Id, c.ParentId, c.Nombre, c.Descripcion, c.Orden, c.Sistema, c.EsPlantillaRegistro, c.RolVista,
        c.Campos.OrderBy(k => k.Orden).Select(MapCampo).ToList(),
        c.Documentos.OrderBy(d => d.Orden).Select(d => new ModeloDocumentoDto(d.Id, d.Nombre, d.Obligatorio, d.Orden)).ToList());

    /// <summary>Convierte las carpetas de un modelo (DTO plano) en definicion en datos, para duplicarlo.</summary>
    private static IReadOnlyList<ModeloCarpetaDef> ADefinicion(IReadOnlyList<ModeloCarpetaDto> todas, Guid? parentId)
        => todas.Where(c => c.ParentId == parentId).OrderBy(c => c.Orden).Select(c => new ModeloCarpetaDef(
            c.Nombre, c.Sistema, c.EsPlantillaRegistro, c.RolVista, c.Descripcion,
            c.Campos.Select(k => new ModeloCampoDef(k.Label, k.Tipo, k.Descripcion, k.Opciones, k.Obligatorio)).ToList(),
            c.Documentos.Select(d => new ModeloDocumentoDef(d.Nombre, d.Obligatorio)).ToList(),
            ADefinicion(todas, c.Id))).ToList();
}
