using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;

namespace Propia.Infrastructure.Documentos;

/// <summary>
/// Ola 5 de Expedientes: enlace publico de un expediente. El equipo lo crea desde la ficha del registro; quien lo abre
/// ve las carpetas del solicitante (Lectura / Escritura) y sube en las de Escritura. Lo publico fija el tenant del enlace
/// (SetTenant + CloseConnection) porque corre sin sesion.
/// </summary>
public sealed class ExpedienteEnlacesService : IExpedienteEnlacesService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IBlobStorage _storage;
    private readonly IFoldersService _folders;

    public ExpedienteEnlacesService(PropiaDbContext db, ITenantContext tenant, IBlobStorage storage, IFoldersService folders)
    {
        _db = db;
        _tenant = tenant;
        _storage = storage;
        _folders = folders;
    }

    // =====================================================================
    // Equipo (con sesion)
    // =====================================================================

    /// <summary>Carpeta del expediente de un registro que se puede compartir (PQRSD tiene su propio enlace).</summary>
    private Task<Folder?> ExpedienteAsync(Guid folderId, CancellationToken ct)
        => _db.Folders.FirstOrDefaultAsync(f => f.Id == folderId && f.OrigenTipo != null && f.OrigenId != null
            && f.Sistema != ExpedienteReglas.SistemaPqrsd, ct);

    public async Task<ExpedienteCompartirDto?> CompartirAsync(Guid folderId, CancellationToken ct)
    {
        var tenantId = _tenant.CurrentTenantId ?? throw new InvalidOperationException("Sin copropiedad activa.");
        var exp = await ExpedienteAsync(folderId, ct);
        if (exp is null) return null;
        var carpetas = (await CarpetasAsync(exp, ct))
            .Select(c => new ExpedienteCarpetaCompartidaDto(c.Id, c.Ruta, c.PuedeSubir)).ToList();
        var ahora = DateTimeOffset.UtcNow;
        var enlaces = (await _db.ExpedienteEnlaces.AsNoTracking().Where(e => e.FolderId == folderId)
                .OrderByDescending(e => e.CreatedAt).ToListAsync(ct))
            .Select(e => ADto(e, ahora)).ToList();
        return new ExpedienteCompartirDto(tenantId, folderId, carpetas, enlaces);
    }

    public async Task<ExpedienteEnlaceDto?> CrearAsync(Guid folderId, CrearExpedienteEnlaceRequest req, CancellationToken ct)
    {
        var tenantId = _tenant.CurrentTenantId ?? throw new InvalidOperationException("Sin copropiedad activa.");
        var exp = await ExpedienteAsync(folderId, ct);
        if (exp is null) return null;
        var ahora = DateTimeOffset.UtcNow;
        var e = new ExpedienteEnlace
        {
            TenantId = tenantId,
            FolderId = folderId,
            Token = NuevoToken(),
            VenceAt = ExpedienteEnlaceReglas.VencimientoInicial(req, ahora)
        };
        _db.ExpedienteEnlaces.Add(e);
        await _db.SaveChangesAsync(ct);
        return ADto(e, ahora);
    }

    public async Task<Guid?> FolderDeEnlaceAsync(Guid enlaceId, CancellationToken ct)
        => await _db.ExpedienteEnlaces.Where(e => e.Id == enlaceId).Select(e => (Guid?)e.FolderId).FirstOrDefaultAsync(ct);

    public async Task<ExpedienteEnlaceDto?> ActualizarAsync(Guid enlaceId, ActualizarExpedienteEnlaceRequest req, CancellationToken ct)
    {
        var e = await _db.ExpedienteEnlaces.FirstOrDefaultAsync(x => x.Id == enlaceId, ct);
        if (e is null) return null;
        var ahora = DateTimeOffset.UtcNow;
        if (e.AnuladoAt is not null) throw new InvalidOperationException("El enlace est\u00e1 anulado: crea uno nuevo.");
        if (req.SinVencimiento == true) e.VenceAt = null;
        else if (req.VenceAt is { } v)
        {
            if (v <= ahora) throw new InvalidOperationException("La fecha de vencimiento ya pas\u00f3.");
            e.VenceAt = v;
        }
        await _db.SaveChangesAsync(ct);
        return ADto(e, ahora);
    }

    public async Task<bool> AnularAsync(Guid enlaceId, CancellationToken ct)
    {
        var e = await _db.ExpedienteEnlaces.FirstOrDefaultAsync(x => x.Id == enlaceId, ct);
        if (e is null) return false;
        e.AnuladoAt ??= DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // =====================================================================
    // Publico (sin sesion)
    // =====================================================================

    /// <summary>Enlace activo del token en esa copropiedad (fija el tenant), con su expediente; null si no sirve.</summary>
    private async Task<(Tenant Tenant, ExpedienteEnlace Enlace, Folder Expediente)?> EnlaceActivoAsync(Guid tenantId, string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 64) return null;
        var tenant = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || tenant.Estado != EstadoCopropiedad.Activa) return null;
        _tenant.SetTenant(tenantId);
        await _db.Database.CloseConnectionAsync();

        var e = await _db.ExpedienteEnlaces.FirstOrDefaultAsync(x => x.Token == token && x.TenantId == tenantId, ct);
        if (e is null || !ExpedienteEnlaceReglas.EstaActivo(e.VenceAt, e.AnuladoAt, DateTimeOffset.UtcNow)) return null;
        var exp = await ExpedienteAsync(e.FolderId, ct);
        return exp is null ? null : (tenant, e, exp);
    }

    public async Task<ExpedientePublicoDto?> ObtenerPublicoAsync(Guid tenantId, string token, CancellationToken ct)
    {
        var r = await EnlaceActivoAsync(tenantId, token, ct);
        if (r is not { } x) return null;
        x.Enlace.Accesos++;
        x.Enlace.UltimoAccesoAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return await ArmarPublicoAsync(x.Tenant, x.Enlace, x.Expediente, ct);
    }

    public async Task<ExpedientePublicoDto?> SubirPublicoAsync(Guid tenantId, string token, Guid carpetaId, string nombreArchivo,
        string mime, long tamano, Stream contenido, CancellationToken ct)
    {
        var r = await EnlaceActivoAsync(tenantId, token, ct);
        if (r is not { } x) return null;
        var carpeta = (await CarpetasAsync(x.Expediente, ct)).FirstOrDefault(c => c.Id == carpetaId);
        if (carpeta.Id == Guid.Empty || !carpeta.PuedeSubir)
            throw new InvalidOperationException("En esta carpeta no se pueden enviar archivos.");
        if (x.Enlace.ArchivosRecibidos >= ExpedienteEnlaceReglas.MaxArchivosPorEnlace)
            throw new InvalidOperationException($"Este enlace ya recibi\u00f3 {ExpedienteEnlaceReglas.MaxArchivosPorEnlace} archivos. Si necesitas mandar m\u00e1s, p\u00eddele un enlace nuevo a la administraci\u00f3n.");

        var nombre = Path.GetFileName((nombreArchivo ?? "").Replace('\\', '/')).Trim();
        if (nombre.Length == 0) nombre = "documento";
        if (nombre.Length > 200) nombre = nombre[^200..];
        var key = $"tenants/{tenantId:N}/expedientes/{x.Expediente.Id:N}/{Guid.NewGuid():N}{Path.GetExtension(nombre).ToLowerInvariant()}";
        await _storage.UploadAsync(key, contenido, mime, ct);
        await _folders.RegistrarDocumentoExistenteAsync(carpetaId, new RegistrarDocumentoExistenteRequest(
            Path.GetFileNameWithoutExtension(nombre), key, nombre, mime, tamano, null, ExpedienteEnlaceReglas.SubidoPor, null,
            ExpedienteEnlaceReglas.SubidoPor), ct);
        x.Enlace.ArchivosRecibidos++;
        await _db.SaveChangesAsync(ct);
        return await ArmarPublicoAsync(x.Tenant, x.Enlace, x.Expediente, ct);
    }

    public async Task<ExpedientePublicoDescargaDto?> DescargarPublicoAsync(Guid tenantId, string token, Guid documentoId, CancellationToken ct)
    {
        var r = await EnlaceActivoAsync(tenantId, token, ct);
        if (r is not { } x) return null;
        var ids = (await CarpetasAsync(x.Expediente, ct)).Select(c => c.Id).ToList();
        var d = await _db.FolderDocumentos.AsNoTracking()
            .Where(f => f.Id == documentoId && ids.Contains(f.FolderId) && !f.Archivado && f.ArchivoUrl != null)
            .Select(f => new { f.Nombre, f.ArchivoUrl, f.ArchivoNombre, f.ArchivoMime })
            .FirstOrDefaultAsync(ct);
        if (d is null) return null;
        var bytes = await _storage.DownloadAsync(d.ArchivoUrl!, ct);
        return bytes is null ? null
            : new ExpedientePublicoDescargaDto(bytes, d.ArchivoMime ?? "application/octet-stream", d.ArchivoNombre ?? d.Nombre);
    }

    /// <summary>Descarga de un archivo por el enlace: pasa por la app para que anular / vencer el enlace la corte.</summary>
    private static string UrlDescarga(Guid tenantId, string token, Guid documentoId)
        => $"/api/publico/expedientes/{tenantId}/{Uri.EscapeDataString(token)}/archivos/{documentoId}";

    private async Task<ExpedientePublicoDto> ArmarPublicoAsync(Tenant tenant, ExpedienteEnlace e, Folder exp, CancellationToken ct)
    {
        var carpetas = await CarpetasAsync(exp, ct);
        var ids = carpetas.Select(c => c.Id).ToList();
        var docs = await _db.FolderDocumentos.AsNoTracking()
            .Where(d => ids.Contains(d.FolderId) && !d.Archivado && d.ArchivoUrl != null)
            .OrderBy(d => d.CreatedAt)
            .Select(d => new { d.Id, d.FolderId, d.Nombre, d.ArchivoUrl, d.ArchivoNombre, d.ArchivoMime, d.ArchivoTamano, d.CreatedAt })
            .ToListAsync(ct);
        var porCarpeta = docs.ToLookup(d => d.FolderId);
        var lista = carpetas.Select(c => new ExpedientePublicoCarpetaDto(c.Id, c.Ruta, c.PuedeSubir,
            porCarpeta[c.Id].Select(d => new ExpedientePublicoArchivoDto(d.Id, d.ArchivoNombre ?? d.Nombre,
                d.ArchivoMime ?? "application/octet-stream", d.ArchivoTamano, d.CreatedAt, UrlDescarga(tenant.Id, e.Token, d.Id))).ToList()))
            .ToList();
        return new ExpedientePublicoDto(tenant.Nombre, tenant.LogoUrl, exp.Nombre, exp.Codigo,
            ExpedienteReglas.NombreSistema(exp.Sistema), e.VenceAt, lista);
    }

    // =====================================================================
    // Comun
    // =====================================================================

    /// <summary>Carpetas del expediente que ve el enlace (baja por niveles desde la raiz del expediente).</summary>
    private async Task<IReadOnlyList<(Guid Id, string Ruta, bool PuedeSubir)>> CarpetasAsync(Folder exp, CancellationToken ct)
    {
        var todos = new List<(Guid Id, Guid? ParentId, string Nombre, int Orden, RolVistaFolder? RolVista)>();
        var nivel = new List<Guid> { exp.Id };
        for (var i = 0; i < 20 && nivel.Count > 0; i++)
        {
            var padres = nivel;
            var hijos = await _db.Folders.AsNoTracking()
                .Where(f => f.ParentId != null && padres.Contains(f.ParentId.Value))
                .Select(f => new { f.Id, f.ParentId, f.Nombre, f.Orden, f.RolVista }).ToListAsync(ct);
            todos.AddRange(hijos.Select(h => (h.Id, h.ParentId, h.Nombre, h.Orden, h.RolVista)));
            nivel = hijos.Select(h => h.Id).ToList();
        }
        return ExpedienteEnlaceReglas.CarpetasVisibles(exp.Id, exp.RolVista, todos);
    }

    private static ExpedienteEnlaceDto ADto(ExpedienteEnlace e, DateTimeOffset ahora) => new(
        e.Id, e.Token, e.CreatedAt, e.VenceAt, ExpedienteEnlaceReglas.EstaActivo(e.VenceAt, e.AnuladoAt, ahora),
        e.Accesos, e.UltimoAccesoAt, e.ArchivosRecibidos);

    private static string NuevoToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
