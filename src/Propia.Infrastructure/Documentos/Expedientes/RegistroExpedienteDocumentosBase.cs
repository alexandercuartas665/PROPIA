using Microsoft.EntityFrameworkCore;
using Propia.Application.Documentos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Pqrsd;
using Propia.Infrastructure.Storage;
using Propia.Infrastructure.Tareas;

namespace Propia.Infrastructure.Documentos.Expedientes;

/// <summary>
/// Archivo de la tabla vieja de adjuntos de un modulo, listo para reflejarse en el expediente. Carpeta = nombre de la
/// subcarpeta a la que va (null = la primera de la plantilla).
/// </summary>
public sealed record ArchivoAReflejar(string? Url, string? Nombre, string? Mime, long? Tamano, Guid? SubidoPor, DateTimeOffset Fecha)
{
    public string? Carpeta { get; init; }   // propiedad y no parametro: los modulos lo construyen dentro de consultas EF
}

/// <summary>
/// Molde de <see cref="IRegistroExpedienteDocumentos"/> (Contrato, Poliza): expediente propio por registro bajo la raiz
/// del sistema, subcarpetas de la plantilla del modelo de directorio, y espejo de los adjuntos viejos en la PRIMERA
/// subcarpeta (decision de Alex 2026-12-01). La llave del blob es la clave de idempotencia (activo o archivado, en
/// cualquier subcarpeta): mover o archivar un documento en el explorador no lo vuelve a crear.
/// </summary>
public abstract class RegistroExpedienteDocumentosBase : IRegistroExpedienteDocumentos
{
    protected readonly PropiaDbContext Db;
    private readonly IFoldersService _folders;
    private readonly IBlobStorage _storage;

    protected RegistroExpedienteDocumentosBase(PropiaDbContext db, IFoldersService folders, IBlobStorage storage)
    { Db = db; _folders = folders; _storage = storage; }

    protected abstract string Sistema { get; }
    protected abstract string OrigenTipo { get; }

    /// <summary>Nombre y codigo del expediente del registro; null si el registro no existe en la copropiedad.</summary>
    protected abstract Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct);

    /// <summary>Adjuntos que el registro tiene en la tabla vieja del modulo.</summary>
    protected abstract Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct);

    public async Task<ExpedienteDto?> AsegurarAsync(Guid id, CancellationToken ct)
    {
        var r = await AsegurarSinSincronizarAsync(id, ct);
        if (r is null) return null;
        var n = await ReflejarAsync(id, r.Value.Exp, r.Value.Etiqueta, ct);
        if (n == 0) return r.Value.Exp;
        return await _folders.ExpedientePorOrigenAsync(OrigenTipo, id, ct) ?? r.Value.Exp;
    }

    public async Task<int> SincronizarAsync(Guid id, CancellationToken ct)
    {
        var r = await AsegurarSinSincronizarAsync(id, ct);
        return r is null ? 0 : await ReflejarAsync(id, r.Value.Exp, r.Value.Etiqueta, ct);
    }

    private async Task<(ExpedienteDto Exp, string Etiqueta)?> AsegurarSinSincronizarAsync(Guid id, CancellationToken ct)
    {
        // Filtro de tenant + RLS: un registro de otra copropiedad no se encuentra.
        var datos = await DatosAsync(id, ct);
        if (datos is null) return null;
        var (nombre, codigo, etiqueta) = datos.Value;
        var exp = await _folders.ExpedientePorOrigenAsync(OrigenTipo, id, ct)
                  ?? await _folders.AsegurarExpedienteAsync(Sistema, OrigenTipo, id, nombre, codigo, ct);
        return (exp, etiqueta);
    }

    private async Task<int> ReflejarAsync(Guid id, ExpedienteDto exp, string etiqueta, CancellationToken ct)
    {
        var adjuntos = await AdjuntosAsync(id, ct);
        if (adjuntos.Count == 0) return 0;

        // Llaves de blob ya presentes en el expediente (cualquier subcarpeta, activos o archivados, cualquier version).
        var todos = await Db.Folders.AsNoTracking().Select(f => new { f.Id, f.ParentId }).ToListAsync(ct);
        var hijos = todos.Where(f => f.ParentId != null).GroupBy(f => f.ParentId!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
        var ids = new HashSet<Guid>();
        var cola = new Queue<Guid>(); cola.Enqueue(exp.FolderId);
        while (cola.Count > 0) { var c = cola.Dequeue(); if (!ids.Add(c)) continue; if (hijos.TryGetValue(c, out var hs)) foreach (var h in hs) cola.Enqueue(h); }
        var llaves = (await Db.FolderDocumentoVersiones.AsNoTracking()
                .Where(v => Db.FolderDocumentos.Any(d => d.Id == v.DocumentoId && ids.Contains(d.FolderId)))
                .Select(v => v.ArchivoUrl).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var pendientes = adjuntos.OrderBy(a => a.Fecha).Select(a => (a, key: PqrsdExpedienteDocumentosService.KeyDeUrl(a.Url)))
            .Where(x => x.key is not null).ToList();
        // La subcarpeta pedida; si la copropiedad la quito de su plantilla, una Interna (no exponer de mas).
        Guid CarpetaDe(string? pedida)
        {
            if (pedida is null) return exp.Subcarpetas.FirstOrDefault()?.Id ?? exp.FolderId;
            var sub = exp.Subcarpetas.FirstOrDefault(x => string.Equals(x.Nombre, pedida, StringComparison.OrdinalIgnoreCase))
                      ?? exp.Subcarpetas.FirstOrDefault(x => x.RolVista == RolVistaFolder.Interna)
                      ?? exp.Subcarpetas.FirstOrDefault();
            return sub?.Id ?? exp.FolderId;
        }
        var n = 0;
        foreach (var (a, key) in pendientes)
        {
            if (!llaves.Add(key!)) continue;   // ya estaba (o repetido en la misma tabla)
            var archivo = string.IsNullOrWhiteSpace(a.Nombre) ? Path.GetFileName(key!) : a.Nombre.Trim();
            var nombreDoc = Path.GetFileNameWithoutExtension(archivo);
            if (string.IsNullOrWhiteSpace(nombreDoc)) nombreDoc = archivo;
            var tam = a.Tamano ?? 0;
            if (tam <= 0) { try { tam = (await _storage.DownloadAsync(key!, ct))?.LongLength ?? 0; } catch { } }
            var mime = string.IsNullOrWhiteSpace(a.Mime) || a.Mime == "application/octet-stream"
                ? TareaExpedienteDocumentosService.MimeDe(archivo) : a.Mime!;
            await _folders.RegistrarDocumentoExistenteAsync(CarpetaDe(a.Carpeta), new RegistrarDocumentoExistenteRequest(
                nombreDoc, key!, archivo, mime, tam, a.SubidoPor, null, a.Fecha, "Adjunto " + etiqueta), ct);
            n++;
        }
        return n;
    }

    /// <summary>"{numero} - {nombre}" (o lo que haya); codigo = numero recortado a 40.</summary>
    protected static (string Nombre, string? Codigo) NombreYCodigo(string? numero, string? nombre, string porDefecto)
    {
        var num = string.IsNullOrWhiteSpace(numero) ? null : numero.Trim();
        var nom = string.IsNullOrWhiteSpace(nombre) ? null : nombre.Trim();
        var completo = num is null ? (nom ?? porDefecto) : (nom is null ? num : num + " · " + nom);
        return (completo, num is { Length: > 40 } ? num[..40] : num);
    }
}

/// <summary>Ver <see cref="IContratoExpedienteDocumentos"/>. Refleja contrato_adjuntos.</summary>
public sealed class ContratoExpedienteDocumentosService : RegistroExpedienteDocumentosBase, IContratoExpedienteDocumentos
{
    public ContratoExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaContrato;
    protected override string OrigenTipo => ExpedienteReglas.OrigenContrato;

    protected override async Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct)
    {
        var c = await Db.ContratosServicio.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.NumeroContrato, x.Proveedor }).FirstOrDefaultAsync(ct);
        if (c is null) return null;
        var (nombre, codigo) = NombreYCodigo(c.NumeroContrato, c.Proveedor, "Contrato");
        return (nombre, codigo, "del contrato " + (codigo ?? nombre));
    }

    protected override async Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct)
        => await Db.ContratoAdjuntos.AsNoTracking().Where(a => a.ContratoId == id)
            .Select(a => new ArchivoAReflejar(a.UrlStorage, a.NombreArchivo, a.TipoMime, a.TamanoBytes, a.SubidoPorUsuarioId ?? a.CreatedBy, a.CreatedAt))
            .ToListAsync(ct);
}

/// <summary>Ver <see cref="IPolizaExpedienteDocumentos"/>. Refleja poliza_documentos.</summary>
public sealed class PolizaExpedienteDocumentosService : RegistroExpedienteDocumentosBase, IPolizaExpedienteDocumentos
{
    public PolizaExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaPoliza;
    protected override string OrigenTipo => ExpedienteReglas.OrigenPoliza;

    protected override async Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct)
    {
        var p = await Db.Polizas.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.NumeroPoliza, x.Aseguradora }).FirstOrDefaultAsync(ct);
        if (p is null) return null;
        var (nombre, codigo) = NombreYCodigo(p.NumeroPoliza, p.Aseguradora, "Póliza");
        return (nombre, codigo, "de la póliza " + (codigo ?? nombre));
    }

    // Solo poliza_documentos (lo que mostraba la pestana): el PDF origen que leyo la IA ya se adjunta como documento al
    // crear la poliza con otra llave, reflejarlo tambien lo duplicaria.
    protected override async Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct)
        => await Db.PolizaDocumentos.AsNoTracking().Where(d => d.PolizaId == id)
            .Select(d => new ArchivoAReflejar(d.Url, d.Nombre, null, null, d.CreatedBy, d.CreatedAt)).ToListAsync(ct);
}

/// <summary>Ver <see cref="IEquipoExpedienteDocumentos"/>. Refleja equipo_documentos (incluye los de sus facturas).</summary>
public sealed class EquipoExpedienteDocumentosService : RegistroExpedienteDocumentosBase, IEquipoExpedienteDocumentos
{
    public EquipoExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaEquipo;
    protected override string OrigenTipo => ExpedienteReglas.OrigenEquipo;

    protected override async Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct)
    {
        var e = await Db.EquiposActivos.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.CodigoBarra, x.Nombre }).FirstOrDefaultAsync(ct);
        if (e is null) return null;
        var (nombre, codigo) = NombreYCodigo(e.CodigoBarra, e.Nombre, "Equipo");
        return (nombre, codigo, "del equipo " + (e.Nombre ?? nombre));
    }

    protected override async Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct)
        => await Db.EquipoDocumentos.AsNoTracking().Where(d => d.EquipoActivoId == id)
            .Select(d => new ArchivoAReflejar(d.Url, d.Nombre, null, null, d.CreatedBy, d.CreatedAt)).ToListAsync(ct);
}

/// <summary>Ver <see cref="IZonaExpedienteDocumentos"/>. Refleja zona_documentos (incluye los de sus facturas).</summary>
public sealed class ZonaExpedienteDocumentosService : RegistroExpedienteDocumentosBase, IZonaExpedienteDocumentos
{
    public ZonaExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaZona;
    protected override string OrigenTipo => ExpedienteReglas.OrigenZona;

    protected override async Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct)
    {
        var z = await Db.ZonasComunes.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Nombre }).FirstOrDefaultAsync(ct);
        if (z is null) return null;
        var (nombre, codigo) = NombreYCodigo(null, z.Nombre, "Zona com\u00fan");
        return (nombre, codigo, "de la zona " + nombre);
    }

    protected override async Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct)
        => await Db.ZonaDocumentos.AsNoTracking().Where(d => d.ZonaComunId == id)
            .Select(d => new ArchivoAReflejar(d.Url, d.Nombre, null, null, d.CreatedBy, d.CreatedAt)).ToListAsync(ct);
}

/// <summary>Ver <see cref="ISiniestroExpedienteDocumentos"/>. Refleja siniestro_documentos.</summary>
public sealed class SiniestroExpedienteDocumentosService : RegistroExpedienteDocumentosBase, ISiniestroExpedienteDocumentos
{
    public SiniestroExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaSiniestro;
    protected override string OrigenTipo => ExpedienteReglas.OrigenSiniestro;

    protected override async Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct)
    {
        var s = await Db.Siniestros.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Numero, x.Titulo }).FirstOrDefaultAsync(ct);
        if (s is null) return null;
        var (nombre, codigo) = NombreYCodigo(s.Numero, s.Titulo, "Siniestro");
        return (nombre, codigo, "del siniestro " + (codigo ?? nombre));
    }

    protected override async Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct)
        => await Db.SiniestroDocumentos.AsNoTracking().Where(d => d.SiniestroId == id)
            .Select(d => new ArchivoAReflejar(d.Url, d.Nombre, null, null, d.CreatedBy, d.CreatedAt)).ToListAsync(ct);
}
