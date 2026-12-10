using System.IO.Compression;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;

namespace Propia.Infrastructure.Documentos;

/// <summary>
/// Vista "Folders" (v2) del modulo 2.15. Arbol de folders + documentos versionados + metadatos
/// tipados (folder heredable + documento). Tenant-scoped (RLS). Archivos en IBlobStorage bajo
/// tenants/{tenant}/folders/{folder}/docs/{doc}/v{N}/{nombre}.
/// Regla de oro: un documento con archivo NUNCA se elimina; se archiva (restaurable).
/// </summary>
public class FoldersService : IFoldersService
{
    public const long TamanoMaximoBytes = 20L * 1024 * 1024;

    /// <summary>Extensiones admitidas (PDF, imagen, Office, texto). Sin ejecutables ni scripts.</summary>
    private static readonly HashSet<string> ExtensionesPermitidas = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",
        ".doc", ".docx", ".xls", ".xlsx", ".xlsm", ".ppt", ".pptx", ".odt", ".ods",
        ".txt", ".csv", ".tsv", ".md", ".rtf", ".json", ".xml"
    };

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IBlobStorage _storage;
    private readonly IHttpContextAccessor _http;
    private readonly IAccesoFolders? _acceso;

    /// <summary>Acceso del equipo interno (Ola 3). Sin evaluador (pruebas / procesos internos) = todo visible.</summary>
    private Task<AccesoFoldersContexto> AccesoAsync(CancellationToken ct)
        => _acceso is null ? Task.FromResult(AccesoFoldersContexto.Total()) : _acceso.ContextoAsync(ct);

    public FoldersService(PropiaDbContext db, ITenantContext tenant, IBlobStorage storage, IHttpContextAccessor http, IAccesoFolders? acceso = null)
    {
        _db = db;
        _tenant = tenant;
        _storage = storage;
        _http = http;
        _acceso = acceso;
    }

    private Guid RequireTenant() => _tenant.CurrentTenantId ?? throw new InvalidOperationException("No hay copropiedad activa.");

    private Guid? UsuarioActual()
    {
        var sub = _http.HttpContext?.User?.FindFirstValue("user_id");
        return Guid.TryParse(sub, out var id) ? id : null;
    }

    // =====================================================================
    // Folders
    // =====================================================================

    public async Task<IReadOnlyList<FolderNodoDto>> ArbolAsync(CancellationToken ct)
    {
        var tenantId = RequireTenant();
        if (!await _db.Folders.AnyAsync(ct)) await SeedBaseAsync(tenantId, ct);

        var folders = await _db.Folders.AsNoTracking().OrderBy(f => f.Orden).ThenBy(f => f.Nombre).ToListAsync(ct);
        var campos = await _db.FolderCampoDefiniciones.AsNoTracking().Where(c => c.FolderId != null).OrderBy(c => c.Orden).ToListAsync(ct);
        var conteos = await _db.FolderDocumentos.AsNoTracking()
            .GroupBy(d => d.FolderId)
            .Select(g => new { g.Key, Activos = g.Count(d => !d.Archivado), Archivados = g.Count(d => d.Archivado) })
            .ToDictionaryAsync(x => x.Key, ct);

        var camposPorFolder = campos.GroupBy(c => c.FolderId!.Value).ToDictionary(g => g.Key, g => g.Select(c => MapCampo(c)).ToList());
        var hijosPor = folders.GroupBy(f => f.ParentId).ToDictionary(g => g.Key ?? Guid.Empty, g => g.ToList());
        var conReglas = (await _db.FolderPermisos.AsNoTracking().Select(x => x.FolderId).Distinct().ToListAsync(ct)).ToHashSet();

        FolderNodoDto Nodo(Folder f)
        {
            var hijos = hijosPor.TryGetValue(f.Id, out var h) ? h.Select(Nodo).ToList() : new List<FolderNodoDto>();
            conteos.TryGetValue(f.Id, out var c);
            return new FolderNodoDto(f.Id, f.ParentId, f.Nombre, f.Codigo, f.Descripcion, f.Orden,
                c?.Activos ?? 0, c?.Archivados ?? 0, hijos.Count,
                camposPorFolder.TryGetValue(f.Id, out var cp) ? cp : new List<FolderCampoDto>(), hijos, f.Radicado,
                f.Sistema, f.EsExpedienteRaiz, f.RolVista, conReglas.Contains(f.Id));
        }

        var arbol = (hijosPor.TryGetValue(Guid.Empty, out var raices) ? raices : new List<Folder>()).Select(Nodo).ToList();
        // Ola 3: el usuario solo ve las carpetas a las que tiene acceso (Sin acceso oculta todo lo que contiene).
        return (await AccesoAsync(ct)).Podar(arbol);
    }

    public async Task<IReadOnlyList<FolderNodoDto>> ArbolDesdeAsync(Guid raizId, bool comoSolicitante, CancellationToken ct)
    {
        var arbol = await ArbolAsync(ct);
        static FolderNodoDto? Buscar(IEnumerable<FolderNodoDto> l, Guid id)
        {
            foreach (var n in l) { if (n.Id == id) return n; var h = Buscar(n.Hijos, id); if (h is not null) return h; }
            return null;
        }
        var raiz = Buscar(arbol, raizId);
        if (raiz is null) return Array.Empty<FolderNodoDto>();
        return ExpedienteReglas.PodarPorRol(new[] { raiz }, comoSolicitante);
    }

    public async Task<IReadOnlyList<FolderTarjetaDto>> TarjetasAsync(CancellationToken ct)
    {
        var arbol = await ArbolAsync(ct);
        var docs = await _db.FolderDocumentos.AsNoTracking()
            .Select(d => new { d.FolderId, d.Archivado, d.Obligatorio, Cargado = d.ArchivoUrl != null, d.UpdatedAt, d.CreatedAt })
            .ToListAsync(ct);
        var docsPorFolder = docs.GroupBy(d => d.FolderId).ToDictionary(g => g.Key, g => g.ToList());

        var tarjetas = new List<FolderTarjetaDto>();
        foreach (var raiz in arbol)
        {
            int subfolders = 0, total = 0, cargados = 0, pendObl = 0;
            DateTimeOffset? ultima = null;
            void Visitar(FolderNodoDto n, bool esRaiz)
            {
                if (!esRaiz) subfolders++;
                if (docsPorFolder.TryGetValue(n.Id, out var ds))
                {
                    foreach (var d in ds.Where(d => !d.Archivado))
                    {
                        total++;
                        if (d.Cargado)
                        {
                            cargados++;
                            var fecha = d.UpdatedAt ?? d.CreatedAt;
                            if (ultima is null || fecha > ultima) ultima = fecha;
                        }
                        else if (d.Obligatorio) pendObl++;
                    }
                }
                foreach (var h in n.Hijos) Visitar(h, false);
            }
            Visitar(raiz, true);
            tarjetas.Add(new FolderTarjetaDto(raiz.Id, raiz.Nombre, raiz.Codigo, raiz.Descripcion, subfolders, total, cargados, pendObl, ultima, raiz.Radicado,
                raiz.EsExpedienteRaiz ? null : raiz.Sistema, raiz.RolVista, raiz.TieneReglasInternas));
        }
        return tarjetas;
    }

    public Task<FolderDetalleDto?> GetFolderAsync(Guid id, CancellationToken ct) => GetFolderAsync(id, false, ct);

    public async Task<FolderDetalleDto?> GetFolderAsync(Guid id, bool comoSolicitante, CancellationToken ct)
    {
        var f = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (f is null) return null;
        var acceso = await AccesoAsync(ct);
        if (!acceso.PuedeVer(id)) return null;

        var cadena = await CadenaAsync(f, ct); // raiz .. f
        // Permiso efectivo del solicitante: el propio o el del ancestro mas cercano que lo fije. Una carpeta interna
        // (o dentro de una interna) no existe para el.
        var efectiva = ExpedienteReglas.Efectiva(cadena.Select(x => x.RolVista));
        if (cadena.Any(x => !ExpedienteReglas.PuedeVer(x.RolVista, comoSolicitante))) return null;
        var ruta = cadena.Select(x => new FolderRutaDto(x.Id, x.Nombre)).ToList();
        var expRaiz = cadena.LastOrDefault(x => x.EsExpedienteRaiz);
        var subfolders = (await _db.Folders.AsNoTracking().Where(x => x.ParentId == id).OrderBy(x => x.Orden).ThenBy(x => x.Nombre)
                .Select(x => new { x.Id, x.Nombre, x.RolVista }).ToListAsync(ct))
            .Where(x => ExpedienteReglas.PuedeVer(x.RolVista, comoSolicitante) && acceso.PuedeVer(x.Id))
            .Select(x => new FolderRutaDto(x.Id, x.Nombre)).ToList();

        var idsCadena = cadena.Select(x => x.Id).ToList();
        var defsCadena = await _db.FolderCampoDefiniciones.AsNoTracking()
            .Where(c => c.FolderId != null && idsCadena.Contains(c.FolderId.Value)).OrderBy(c => c.Orden).ToListAsync(ct);
        var nombres = cadena.ToDictionary(x => x.Id, x => x.Nombre);
        var propios = defsCadena.Where(c => c.FolderId == id).Select(c => MapCampo(c)).ToList();
        var heredados = idsCadena.Where(x => x != id)
            .SelectMany(fid => defsCadena.Where(c => c.FolderId == fid).Select(c => MapCampo(c, nombres[fid])))
            .ToList();

        var docs = await _db.FolderDocumentos.AsNoTracking().Where(d => d.FolderId == id).OrderBy(d => d.Orden).ThenBy(d => d.Nombre).ToListAsync(ct);
        var docIds = docs.Select(d => d.Id).ToList();
        var defsDocs = await _db.FolderCampoDefiniciones.AsNoTracking().Where(c => c.DocumentoId != null && docIds.Contains(c.DocumentoId.Value)).OrderBy(c => c.Orden).ToListAsync(ct);
        var valores = await _db.FolderDocumentoCampoValores.AsNoTracking().Where(v => docIds.Contains(v.DocumentoId)).ToListAsync(ct);
        var versiones = await _db.FolderDocumentoVersiones.AsNoTracking().Where(v => docIds.Contains(v.DocumentoId))
            .Select(v => new { v.DocumentoId, v.Numero, v.CreatedAt, v.SubidoPorUsuarioId, v.SubidoPorNombre }).ToListAsync(ct);
        var ultimas = versiones.GroupBy(v => v.DocumentoId).ToDictionary(g => g.Key, g => g.Max(v => v.CreatedAt));
        // Propietario (estilo Drive) = quien subio la version ACTUAL: usuario resuelto a su nombre o el nombre externo.
        var actuales = versiones.GroupBy(v => v.DocumentoId).ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.Numero).First());
        // Creado por = quien subio la PRIMERA version.
        var primeras = versiones.GroupBy(v => v.DocumentoId).ToDictionary(g => g.Key, g => g.OrderBy(v => v.Numero).First());
        var nombresUsuarios = await NombresUsuariosAsync(actuales.Values.Concat(primeras.Values)
            .Where(v => v.SubidoPorUsuarioId != null).Select(v => v.SubidoPorUsuarioId!.Value).Distinct(), ct);
        string? Propietario(Guid docId)
        {
            if (!actuales.TryGetValue(docId, out var v)) return null;
            if (v.SubidoPorUsuarioId is { } uid && nombresUsuarios.TryGetValue(uid, out var n)) return n;
            return v.SubidoPorNombre;
        }
        string? Creador(Guid docId)
        {
            if (!primeras.TryGetValue(docId, out var v)) return null;
            if (v.SubidoPorUsuarioId is { } uid && nombresUsuarios.TryGetValue(uid, out var n)) return n;
            return v.SubidoPorNombre;
        }

        var esquemaBase = defsCadena.Concat(defsDocs).ToDictionary(c => c.Id);
        var docsDto = docs.Select(d => MapDocumento(d,
            defsDocs.Where(c => c.DocumentoId == d.Id).Select(c => MapCampo(c)).ToList(),
            valores.Where(v => v.DocumentoId == d.Id).ToList(), esquemaBase,
            ultimas.TryGetValue(d.Id, out var u) ? u : null) with
        { SubidoPorNombre = Propietario(d.Id), CreadoPorNombre = Creador(d.Id) }).ToList();

        return new FolderDetalleDto(f.Id, f.ParentId, f.Nombre, f.Codigo, f.Descripcion, ruta, subfolders, propios, heredados,
            docsDto.Where(d => !d.Archivado).ToList(), docsDto.Where(d => d.Archivado).ToList(), f.Radicado,
            f.RolVista, expRaiz is not null, expRaiz?.Id, efectiva, acceso.Acceso(id));
    }

    // =====================================================================
    // Modo PLANO (Super Admin: Tenant.ModeloExpediente)
    // =====================================================================

    public const string NombreDestinoGeneral = "Documentos generales";

    public async Task<ModeloExpedienteDto> ModeloAsync(CancellationToken ct)
    {
        var tenantId = RequireTenant();
        var m = await _db.Tenants.AsNoTracking().Where(t => t.Id == tenantId).Select(t => t.ModeloExpediente).FirstOrDefaultAsync(ct);
        return new ModeloExpedienteDto(m);
    }

    public async Task<FolderDetalleDto?> GetFolderPlanoAsync(Guid id, bool comoSolicitante, CancellationToken ct)
    {
        // Reusa el detalle de cada carpeta (mismas podas, metadatos y propietario) y lo junta en una sola lista. Los
        // expedientes tienen pocas subcarpetas; el recorrido es por niveles y salta lo que el usuario no ve.
        var raiz = await GetFolderAsync(id, comoSolicitante, ct);
        if (raiz is null) return null;
        var baseIds = raiz.CamposHeredados.Concat(raiz.CamposPropios).Select(c => c.Id).ToHashSet();
        var activos = new List<FolderDocumentoDto>();
        var archivados = new List<FolderDocumentoDto>();
        var destinos = new List<FolderDestinoPlanoDto>();

        void Agregar(FolderDetalleDto det, string ubicacion, bool esRaiz)
        {
            // Metadatos de las carpetas intermedias (bajo el folder pedido): van con el documento para que su esquema
            // efectivo siga completo aunque la lista no tenga "carpeta seleccionada".
            var extra = esRaiz ? new List<FolderCampoDto>()
                : det.CamposHeredados.Concat(det.CamposPropios).Where(c => !baseIds.Contains(c.Id)).ToList();
            FolderDocumentoDto Map(FolderDocumentoDto d) => d with
            {
                CamposPropios = extra.Count == 0 ? d.CamposPropios : extra.Concat(d.CamposPropios).ToList(),
                Acceso = det.RolVistaEfectiva,
                Ubicacion = ubicacion,
                MiAccesoCarpeta = det.MiAcceso
            };
            activos.AddRange(det.Documentos.Select(Map));
            archivados.AddRange(det.Archivados.Select(Map));
            // La carpeta-contenedor del expediente no recibe archivos (se cargan en sus subcarpetas, por ACCESO).
            var esContenedor = esRaiz && det.EnExpediente && det.ExpedienteRaizId == det.Id && det.Subfolders.Count > 0;
            if (!esContenedor)
                destinos.Add(new FolderDestinoPlanoDto(det.Id, ubicacion, det.RolVistaEfectiva,
                    (det.MiAcceso?.Subir ?? true) && (!det.EnExpediente || ExpedienteReglas.PuedeSubir(det.RolVistaEfectiva, comoSolicitante))));
        }

        Agregar(raiz, raiz.Nombre, true);
        var cola = new Queue<(Guid Id, string Ubicacion)>(raiz.Subfolders.Select(s => (s.Id, s.Nombre)));
        var vistos = new HashSet<Guid> { raiz.Id };
        while (cola.TryDequeue(out var x))
        {
            if (!vistos.Add(x.Id)) continue;
            var det = await GetFolderAsync(x.Id, comoSolicitante, ct);
            if (det is null) continue;
            Agregar(det, x.Ubicacion, false);
            foreach (var s in det.Subfolders) cola.Enqueue((s.Id, x.Ubicacion + " / " + s.Nombre));
        }

        // Orden de la maqueta: Ve y sube -> Solo lee -> Interna, y luego por nombre.
        static int Peso(RolVistaFolder? r) => r switch { RolVistaFolder.Escritura => 0, RolVistaFolder.Lectura => 1, RolVistaFolder.Interna => 2, _ => 3 };
        List<FolderDocumentoDto> Ordenar(List<FolderDocumentoDto> l) => l.OrderBy(d => Peso(d.Acceso)).ThenBy(d => d.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
        return raiz with { Documentos = Ordenar(activos), Archivados = Ordenar(archivados), Destinos = destinos };
    }

    public async Task<Guid> DestinoGeneralAsync(CancellationToken ct)
    {
        RequireTenant();
        var id = await _db.Folders.AsNoTracking()
            .Where(f => f.ParentId == null && f.Sistema == null && !f.EsExpedienteRaiz && f.Nombre == NombreDestinoGeneral)
            .OrderBy(f => f.CreatedAt).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
        if (id is { } existente) return existente;
        var nuevo = await CrearFolderAsync(new CrearFolderRequest(NombreDestinoGeneral, null, "Documentos subidos desde el Archivo central."), ct);
        return nuevo.Id;
    }

    // =====================================================================
    // Expediente por origen (PQRSD; luego Tareas)
    // =====================================================================

    public async Task<ExpedienteDto> AsegurarExpedienteAsync(string sistema, string origenTipo, Guid origenId, string nombre, string? codigo, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        var existente = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.OrigenTipo == origenTipo && x.OrigenId == origenId, ct);
        if (existente is not null) return await ResumenExpedienteAsync(existente, ct);

        // Una copropiedad sin folders recibe primero su estructura base (si no, el expediente "taparia" la siembra).
        if (!await _db.Folders.AnyAsync(ct)) await SeedBaseAsync(tenantId, ct);

        var raiz = await _db.Folders.FirstOrDefaultAsync(x => x.Sistema == sistema && x.ParentId == null && !x.EsExpedienteRaiz, ct);
        if (raiz is null)
        {
            var (rn, rc) = ExpedienteReglas.RaizDe(sistema);
            raiz = new Folder
            {
                TenantId = tenantId,
                Nombre = rn,
                Codigo = rc,
                Sistema = sistema,
                Orden = (await _db.Folders.Where(x => x.ParentId == null).Select(x => (int?)x.Orden).MaxAsync(ct) ?? -1) + 1,
                Descripcion = "Expedientes creados por el sistema, uno por registro."
            };
            _db.Folders.Add(raiz);
        }

        var nom = (nombre ?? "").Trim();
        if (nom.Length == 0) nom = codigo ?? "Expediente";
        if (nom.Length > 200) nom = nom[..200];
        var exp = new Folder
        {
            TenantId = tenantId,
            ParentId = raiz.Id,
            Nombre = nom,
            Codigo = codigo is { Length: > 40 } ? codigo[..40] : codigo,
            Sistema = sistema,
            EsExpedienteRaiz = true,
            OrigenTipo = origenTipo,
            OrigenId = origenId,
            Orden = (await _db.Folders.Where(x => x.ParentId == raiz.Id).Select(x => (int?)x.Orden).MaxAsync(ct) ?? -1) + 1
        };
        _db.Folders.Add(exp);
        var o = 0;
        foreach (var t in await PlantillaAsync(sistema, ct))
            _db.Folders.Add(new Folder { TenantId = tenantId, ParentId = exp.Id, Nombre = t.Nombre, Sistema = sistema, RolVista = t.RolVista, Orden = o++ });

        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // Dos aperturas simultaneas del mismo registro: el indice unico (tenant, origen) rechaza la segunda.
            _db.ChangeTracker.Clear();
            var ganador = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.OrigenTipo == origenTipo && x.OrigenId == origenId, ct);
            if (ganador is null) throw;
            return await ResumenExpedienteAsync(ganador, ct);
        }
        return await ResumenExpedienteAsync(exp, ct);
    }

    public async Task<ExpedienteDto?> ExpedientePorOrigenAsync(string origenTipo, Guid origenId, CancellationToken ct)
    {
        var f = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.OrigenTipo == origenTipo && x.OrigenId == origenId, ct);
        return f is null ? null : await ResumenExpedienteAsync(f, ct);
    }

    public async Task<Guid> RegistrarDocumentoExistenteAsync(Guid folderId, RegistrarDocumentoExistenteRequest req, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        if (!await _db.Folders.AnyAsync(f => f.Id == folderId, ct)) throw new InvalidOperationException("El folder no existe.");
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) nombre = "Documento";
        if (nombre.Length > 200) nombre = nombre[..200];
        var archivo = req.ArchivoNombre.Length > 255 ? req.ArchivoNombre[..255] : req.ArchivoNombre;
        var d = new FolderDocumento
        {
            TenantId = tenantId,
            FolderId = folderId,
            Nombre = nombre,
            Orden = await SiguienteOrdenDocAsync(folderId, ct),
            ArchivoUrl = req.ArchivoKey,
            ArchivoNombre = archivo,
            ArchivoMime = req.ArchivoMime,
            ArchivoTamano = req.ArchivoTamano,
            NumeroVersiones = 1,
            SubidoPorUsuarioId = req.SubidoPorUsuarioId
        };
        _db.FolderDocumentos.Add(d);
        var v = new FolderDocumentoVersion
        {
            TenantId = tenantId,
            DocumentoId = d.Id,
            Numero = 1,
            ArchivoUrl = req.ArchivoKey,
            ArchivoNombre = archivo,
            ArchivoMime = req.ArchivoMime,
            ArchivoTamano = req.ArchivoTamano,
            NotasCambio = req.Notas,
            SubidoPorUsuarioId = req.SubidoPorUsuarioId,
            SubidoPorNombre = req.SubidoPorNombre is { Length: > 200 } sn ? sn[..200] : req.SubidoPorNombre
        };
        _db.FolderDocumentoVersiones.Add(v);
        await _db.SaveChangesAsync(ct);
        // La auditoria fija CreatedAt = ahora al insertar: se restituye la fecha original de la carga.
        if (req.Fecha is { } fecha)
        {
            await _db.FolderDocumentoVersiones.Where(x => x.Id == v.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, fecha), ct);
            await _db.FolderDocumentos.Where(x => x.Id == d.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, fecha), ct);
        }
        return d.Id;
    }

    public async Task<bool> ActualizarRolVistaAsync(Guid folderId, RolVistaFolder? rolVista, CancellationToken ct)
    {
        var f = await _db.Folders.FirstOrDefaultAsync(x => x.Id == folderId, ct);
        if (f is null) return false;
        f.RolVista = rolVista;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // =====================================================================
    // Expedientes por modulo (Ola 2): raiz de cada modulo + plantilla editable
    // =====================================================================

    public async Task<IReadOnlyList<ExpedienteModuloDto>> ExpedientesPorModuloAsync(CancellationToken ct)
    {
        var tenantId = RequireTenant();
        if (!await _db.Folders.AnyAsync(ct)) await SeedBaseAsync(tenantId, ct);
        var raices = await _db.Folders.AsNoTracking().Where(x => x.ParentId == null && !x.EsExpedienteRaiz && x.Sistema != null)
            .Select(x => new { x.Id, x.Nombre, x.Sistema }).ToListAsync(ct);
        var conteos = await _db.Folders.AsNoTracking().Where(x => x.EsExpedienteRaiz && x.Sistema != null)
            .GroupBy(x => x.Sistema!).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);

        var res = new List<ExpedienteModuloDto>();
        foreach (var s in ExpedienteReglas.Sistemas)
        {
            var raiz = raices.FirstOrDefault(r => r.Sistema == s.Clave);
            var plantilla = await PlantillaAsync(s.Clave, ct);
            res.Add(new ExpedienteModuloDto(s.Clave, s.Nombre, raiz?.Id, raiz?.Nombre, conteos.GetValueOrDefault(s.Clave),
                ExpedienteReglas.SistemasConExpediente.Contains(s.Clave),
                plantilla.Select(p => new PlantillaSubcarpetaDto(p.Id, p.Nombre, p.RolVista, p.Orden)).ToList()));
        }
        // PlantillaAsync siembra (perezosa) la de los modulos que aun no la tenian.
        if (_db.ChangeTracker.HasChanges()) await _db.SaveChangesAsync(ct);
        return res;
    }

    public async Task<bool> CambiarRaizModuloAsync(string sistema, Guid folderId, CancellationToken ct)
    {
        if (!ExpedienteReglas.EsSistema(sistema)) throw new InvalidOperationException("M\u00f3dulo desconocido.");
        var f = await _db.Folders.FirstOrDefaultAsync(x => x.Id == folderId, ct);
        if (f is null) return false;
        if (f.ParentId is not null || f.EsExpedienteRaiz)
            throw new InvalidOperationException("Solo un folder ra\u00edz (de primer nivel) puede recibir los expedientes de un m\u00f3dulo.");
        if (f.Sistema is not null && f.Sistema != sistema)
            throw new InvalidOperationException($"\u201c{f.Nombre}\u201d ya recibe los expedientes de {ExpedienteReglas.NombreSistema(f.Sistema)}.");
        if (f.Sistema == sistema) return true;

        // La raiz anterior queda como un folder normal con los expedientes que ya tenia (se siguen abriendo desde el
        // registro: se ubican por origen, no por ruta). Los expedientes nuevos nacen en la raiz nueva.
        var anteriores = await _db.Folders.Where(x => x.ParentId == null && !x.EsExpedienteRaiz && x.Sistema == sistema).ToListAsync(ct);
        foreach (var a in anteriores) a.Sistema = null;
        f.Sistema = sistema;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<PlantillaSubcarpetaDto> CrearPlantillaSubcarpetaAsync(string sistema, CrearPlantillaSubcarpetaRequest req, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        if (!ExpedienteReglas.EsSistema(sistema)) throw new InvalidOperationException("M\u00f3dulo desconocido.");
        var nombre = NombrePlantilla(req.Nombre);
        var filas = await PlantillaAsync(sistema, ct);
        if (filas.Any(p => ModeloDirectorioAplicador.Norm(p.Nombre) == ModeloDirectorioAplicador.Norm(nombre)))
            throw new InvalidOperationException($"Ya hay una subcarpeta \u201c{nombre}\u201d en la plantilla.");
        var fila = new FolderPlantillaSubcarpeta
        {
            TenantId = tenantId,
            Sistema = sistema,
            Nombre = nombre,
            RolVista = req.RolVista,
            Orden = (filas.Select(p => (int?)p.Orden).Max() ?? -1) + 1
        };
        _db.FolderPlantillaSubcarpetas.Add(fila);
        await _db.SaveChangesAsync(ct);
        return new PlantillaSubcarpetaDto(fila.Id, fila.Nombre, fila.RolVista, fila.Orden);
    }

    public async Task<bool> ActualizarPlantillaSubcarpetaAsync(Guid id, ActualizarPlantillaSubcarpetaRequest req, CancellationToken ct)
    {
        var fila = await _db.FolderPlantillaSubcarpetas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (fila is null) return false;
        if (req.Nombre is not null)
        {
            var nombre = NombrePlantilla(req.Nombre);
            var otras = await _db.FolderPlantillaSubcarpetas.AsNoTracking().Where(x => x.Sistema == fila.Sistema && x.Id != id).Select(x => x.Nombre).ToListAsync(ct);
            if (otras.Any(n => ModeloDirectorioAplicador.Norm(n) == ModeloDirectorioAplicador.Norm(nombre)))
                throw new InvalidOperationException($"Ya hay una subcarpeta \u201c{nombre}\u201d en la plantilla.");
            fila.Nombre = nombre;
        }
        if (req.RolVista is { } r) fila.RolVista = r;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarPlantillaSubcarpetaAsync(Guid id, CancellationToken ct)
    {
        var fila = await _db.FolderPlantillaSubcarpetas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (fila is null) return false;
        // Una plantilla vacia se volveria a sembrar sola desde el modelo: se exige al menos una subcarpeta.
        if (!await _db.FolderPlantillaSubcarpetas.AnyAsync(x => x.Sistema == fila.Sistema && x.Id != id, ct))
            throw new InvalidOperationException("La plantilla necesita al menos una subcarpeta: agrega otra antes de quitar esta.");
        _db.FolderPlantillaSubcarpetas.Remove(fila);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task ReordenarPlantillaAsync(string sistema, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var filas = await _db.FolderPlantillaSubcarpetas.Where(x => x.Sistema == sistema).ToListAsync(ct);
        var o = 0;
        foreach (var id in ids) if (filas.FirstOrDefault(x => x.Id == id) is { } f) f.Orden = o++;
        foreach (var f in filas.Where(x => !ids.Contains(x.Id)).OrderBy(x => x.Orden)) f.Orden = o++;
        await _db.SaveChangesAsync(ct);
    }

    private static string NombrePlantilla(string? nombre)
    {
        var n = (nombre ?? "").Trim();
        if (n.Length == 0) throw new InvalidOperationException("El nombre de la subcarpeta es obligatorio.");
        return n.Length > 200 ? n[..200] : n;
    }

    /// <summary>Plantilla de subcarpetas del sistema para la copropiedad; se siembra (perezosa) desde la de fabrica.</summary>
    private async Task<List<FolderPlantillaSubcarpeta>> PlantillaAsync(string sistema, CancellationToken ct)
    {
        var filas = await _db.FolderPlantillaSubcarpetas.Where(x => x.Sistema == sistema).OrderBy(x => x.Orden).ToListAsync(ct);
        if (filas.Count > 0) return filas;
        var tenantId = RequireTenant();
        var o = 0;
        // La plantilla sale del modelo de directorio por defecto (Super Admin); si no la trae, la de fabrica.
        var delModelo = await ModeloDirectorioAplicador.PlantillaPorDefectoAsync(_db, sistema, ct);
        var fuente = delModelo.Count > 0 ? delModelo : ExpedienteReglas.PlantillaBase(sistema).ToList();
        foreach (var (n, r) in fuente)
        {
            var fila = new FolderPlantillaSubcarpeta { TenantId = tenantId, Sistema = sistema, Nombre = n, RolVista = r, Orden = o++ };
            _db.FolderPlantillaSubcarpetas.Add(fila);
            filas.Add(fila);
        }
        return filas;
    }

    private async Task<ExpedienteDto> ResumenExpedienteAsync(Folder exp, CancellationToken ct)
    {
        var hijos = await _db.Folders.AsNoTracking().Where(x => x.ParentId == exp.Id).OrderBy(x => x.Orden).ThenBy(x => x.Nombre).ToListAsync(ct);
        // Conteo recursivo por subcarpeta (por si el gestor crea carpetas dentro de una subcarpeta).
        var todos = await _db.Folders.AsNoTracking().Select(x => new { x.Id, x.ParentId }).ToListAsync(ct);
        var hijosPor = todos.Where(x => x.ParentId != null).GroupBy(x => x.ParentId!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
        var docs = await _db.FolderDocumentos.AsNoTracking().Where(d => !d.Archivado)
            .Select(d => new { d.FolderId, Cargado = d.ArchivoUrl != null }).ToListAsync(ct);
        var docsPor = docs.GroupBy(d => d.FolderId).ToDictionary(g => g.Key, g => g.ToList());
        var subs = new List<ExpedienteSubcarpetaDto>();
        foreach (var h in hijos)
        {
            int total = 0, carg = 0;
            var cola = new Queue<Guid>(); cola.Enqueue(h.Id);
            var vistos = new HashSet<Guid>();
            while (cola.Count > 0)
            {
                var cur = cola.Dequeue();
                if (!vistos.Add(cur)) continue;
                if (docsPor.TryGetValue(cur, out var ds)) { total += ds.Count; carg += ds.Count(d => d.Cargado); }
                if (hijosPor.TryGetValue(cur, out var hs)) foreach (var x in hs) cola.Enqueue(x);
            }
            subs.Add(new ExpedienteSubcarpetaDto(h.Id, h.Nombre, h.RolVista ?? RolVistaFolder.Escritura, total, carg));
        }
        var enRaiz = docsPor.TryGetValue(exp.Id, out var dr) ? dr : null;
        return new ExpedienteDto(exp.Id, exp.Nombre, exp.Codigo, exp.Sistema, exp.OrigenTipo, exp.OrigenId, subs,
            enRaiz?.Count ?? 0, enRaiz?.Count(d => d.Cargado) ?? 0);
    }

    /// <summary>Nombre visible de usuarios (persona vinculada o, si no, su email).</summary>
    private async Task<Dictionary<Guid, string>> NombresUsuariosAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        var res = new Dictionary<Guid, string>();
        if (ids.Count == 0) return res;
        var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.PersonaId, u.Email }).ToListAsync(ct);
        var pids = users.Where(u => u.PersonaId != null).Select(u => u.PersonaId!.Value).Distinct().ToList();
        var personas = pids.Count == 0 ? new Dictionary<Guid, string>()
            : await _db.Personas.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => (p.Nombres + " " + p.Apellidos).Trim(), ct);
        foreach (var u in users)
        {
            var n = u.PersonaId is { } pid && personas.TryGetValue(pid, out var pn) && !string.IsNullOrWhiteSpace(pn) ? pn : u.Email;
            if (!string.IsNullOrWhiteSpace(n)) res[u.Id] = n!;
        }
        return res;
    }

    public async Task<FolderNodoDto> CrearFolderAsync(CrearFolderRequest req, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre del folder es obligatorio.");
        if (req.ParentId.HasValue && !await _db.Folders.AnyAsync(f => f.Id == req.ParentId.Value, ct))
            throw new InvalidOperationException("El folder padre no existe.");

        var orden = (await _db.Folders.Where(f => f.ParentId == req.ParentId).Select(f => (int?)f.Orden).MaxAsync(ct) ?? -1) + 1;
        var f = new Folder
        {
            TenantId = tenantId,
            ParentId = req.ParentId,
            Nombre = nombre,
            Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim(),
            Orden = orden,
            Codigo = req.ParentId is null ? null : await GenerarCodigoAsync(nombre, req.ParentId.Value, ct)
        };
        _db.Folders.Add(f);
        // Radicado: consecutivo anual. Dos altas simultaneas pueden tomar el mismo numero: el indice unico
        // (tenant, radicado) rechaza la segunda y se reintenta con el siguiente.
        for (var intento = 0; ; intento++)
        {
            f.Radicado = await SiguienteRadicadoAsync(ct);
            try { await _db.SaveChangesAsync(ct); break; }
            catch (DbUpdateException) when (intento < 4) { }
        }
        return new FolderNodoDto(f.Id, f.ParentId, f.Nombre, f.Codigo, f.Descripcion, f.Orden, 0, 0, 0, Array.Empty<FolderCampoDto>(), Array.Empty<FolderNodoDto>(), f.Radicado);
    }

    public async Task<RadicadoSiguienteDto> RadicadoSiguienteAsync(CancellationToken ct)
    {
        RequireTenant();
        return new RadicadoSiguienteDto(await SiguienteRadicadoAsync(ct));
    }

    /// <summary>Anio del radicado: hora de Colombia (UTC-5, sin horario de verano).</summary>
    private static int AnioRadicado() => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).Year;

    private static string FormatoRadicado(int anio, int n) => $"RAD-{anio}-{n:D4}";

    /// <summary>Siguiente radicado del anio en curso para la copropiedad activa (RLS + filtro de tenant).</summary>
    private async Task<string> SiguienteRadicadoAsync(CancellationToken ct)
    {
        var anio = AnioRadicado();
        var pref = $"RAD-{anio}-";
        var usados = await _db.Folders.AsNoTracking().Where(x => x.Radicado != null && x.Radicado.StartsWith(pref))
            .Select(x => x.Radicado!).ToListAsync(ct);
        var max = usados.Select(r => int.TryParse(r.AsSpan(pref.Length), out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return FormatoRadicado(anio, max + 1);
    }

    public async Task<bool> ActualizarFolderAsync(Guid id, ActualizarFolderRequest req, CancellationToken ct)
    {
        var f = await _db.Folders.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (f is null) return false;

        if (req.Nombre is not null)
        {
            var n = req.Nombre.Trim();
            if (n.Length == 0) throw new InvalidOperationException("El nombre del folder es obligatorio.");
            f.Nombre = n;
        }
        if (req.Descripcion is not null) f.Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim();
        if (req.Orden.HasValue) f.Orden = req.Orden.Value;

        if (req.MoverARaiz) f.ParentId = null;
        else if (req.ParentId.HasValue && req.ParentId.Value != f.ParentId)
        {
            if (req.ParentId.Value == id) throw new InvalidOperationException("Un folder no puede ser su propio padre.");
            var destino = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.ParentId.Value, ct)
                ?? throw new InvalidOperationException("El folder destino no existe.");
            var cadenaDestino = await CadenaAsync(destino, ct);
            if (cadenaDestino.Any(x => x.Id == id)) throw new InvalidOperationException("No se puede mover un folder dentro de uno de sus subfolders.");
            f.ParentId = destino.Id;
            f.Orden = (await _db.Folders.Where(x => x.ParentId == destino.Id).Select(x => (int?)x.Orden).MaxAsync(ct) ?? -1) + 1;
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarFolderAsync(Guid id, CancellationToken ct)
    {
        var f = await _db.Folders.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (f is null) return false;
        var ids = await DescendientesAsync(id, ct); // incluye id
        if (await _db.FolderDocumentos.AnyAsync(d => ids.Contains(d.FolderId) && d.NumeroVersiones > 0, ct))
            throw new InvalidOperationException("El folder tiene documentos con archivo. Muévelos o archívalos antes de eliminarlo.");

        // Solo casillas vacias: se pueden borrar (nunca hubo archivo).
        var casillas = await _db.FolderDocumentos.Where(d => ids.Contains(d.FolderId)).ToListAsync(ct);
        _db.FolderDocumentos.RemoveRange(casillas);
        // Borrar de hojas a raiz para respetar la FK padre (Restrict).
        var folders = await _db.Folders.Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        var porNivel = new List<Folder>();
        var restantes = folders.ToList();
        while (restantes.Count > 0)
        {
            var hojas = restantes.Where(x => !restantes.Any(y => y.ParentId == x.Id)).ToList();
            porNivel.AddRange(hojas);
            restantes = restantes.Except(hojas).ToList();
        }
        await _db.SaveChangesAsync(ct);
        foreach (var x in porNivel) { _db.Folders.Remove(x); await _db.SaveChangesAsync(ct); }
        return true;
    }

    public async Task<FolderZipDto?> DescargarZipAsync(Guid id, CancellationToken ct)
    {
        var raiz = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (raiz is null) return null;
        var acceso = await AccesoAsync(ct);
        if (!acceso.PuedeVer(id)) return null;
        // Ola 3: solo las subcarpetas que el usuario puede ver.
        var ids = (await DescendientesAsync(id, ct)).Where(acceso.PuedeVer).ToList();
        var folders = await _db.Folders.AsNoTracking().Where(f => ids.Contains(f.Id)).ToListAsync(ct);
        var porId = folders.ToDictionary(f => f.Id);
        var docs = await _db.FolderDocumentos.AsNoTracking().Where(d => ids.Contains(d.FolderId) && d.ArchivoUrl != null).OrderBy(d => d.Orden).ToListAsync(ct);

        string RutaDe(Guid folderId)
        {
            var partes = new List<string>();
            var cur = porId.GetValueOrDefault(folderId);
            while (cur is not null && cur.Id != id) { partes.Insert(0, Sanitize(cur.Nombre)); cur = cur.ParentId.HasValue ? porId.GetValueOrDefault(cur.ParentId.Value) : null; }
            partes.Insert(0, Sanitize(raiz.Nombre));
            return string.Join("/", partes);
        }

        using var ms = new MemoryStream();
        var n = 0;
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var d in docs)
            {
                var bytes = await _storage.DownloadAsync(d.ArchivoUrl!, ct);
                if (bytes is null) continue;
                var carpeta = RutaDe(d.FolderId) + (d.Archivado ? "/Archivados" : "");
                var nombreArchivo = Sanitize(d.ArchivoNombre ?? d.Nombre);
                var entrada = $"{carpeta}/{nombreArchivo}";
                var k = 1;
                while (!usados.Add(entrada))
                {
                    var baseNombre = Path.GetFileNameWithoutExtension(nombreArchivo);
                    var ext = Path.GetExtension(nombreArchivo);
                    entrada = $"{carpeta}/{baseNombre} ({++k}){ext}";
                }
                var e = zip.CreateEntry(entrada, CompressionLevel.Optimal);
                using var s = e.Open();
                await s.WriteAsync(bytes, ct);
                n++;
            }
        }
        return new FolderZipDto(Sanitize(raiz.Nombre) + ".zip", ms.ToArray(), n);
    }

    // =====================================================================
    // Documentos
    // =====================================================================

    public async Task<FolderDocumentoDto?> GetDocumentoAsync(Guid documentoId, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        return d is null ? null : await MapDocumentoAsync(d, ct);
    }

    public async Task<FolderDocumentoDto> CrearDocumentoAsync(Guid folderId, CrearDocumentoRequest req, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        if (!await _db.Folders.AnyAsync(f => f.Id == folderId, ct)) throw new InvalidOperationException("El folder no existe.");
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("El nombre del documento es obligatorio.");
        var d = new FolderDocumento
        {
            TenantId = tenantId,
            FolderId = folderId,
            Nombre = nombre,
            Obligatorio = req.Obligatorio,
            Orden = await SiguienteOrdenDocAsync(folderId, ct)
        };
        _db.FolderDocumentos.Add(d);
        await _db.SaveChangesAsync(ct);
        return await MapDocumentoAsync(d, ct);
    }

    public async Task<FolderDocumentoDto> CargarDocumentoAsync(Guid folderId, CargarDocumentoRequest req, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        if (!await _db.Folders.AnyAsync(f => f.Id == folderId, ct)) throw new InvalidOperationException("El folder no existe.");
        var contenido = ValidarArchivo(req.NombreArchivo, req.ContenidoBase64, req.TamanoBytes);
        var nombre = string.IsNullOrWhiteSpace(req.Nombre) ? Path.GetFileNameWithoutExtension(req.NombreArchivo.Trim()) : req.Nombre.Trim();
        if (nombre.Length == 0) nombre = "Documento";

        // Validar los obligatorios ANTES de crear nada (el documento nuevo solo hereda los campos del folder):
        // asi una carga rechazada no deja una casilla huerfana en el folder.
        await ValidarObligatoriosDeFolderAsync(folderId, req.Valores, ct);

        var d = new FolderDocumento
        {
            TenantId = tenantId,
            FolderId = folderId,
            Nombre = nombre,
            Obligatorio = req.Obligatorio,
            Orden = await SiguienteOrdenDocAsync(folderId, ct)
        };
        _db.FolderDocumentos.Add(d);
        await _db.SaveChangesAsync(ct);

        await SubirVersionAsync(d, contenido, req.NombreArchivo.Trim(), req.TipoMime, req.NotasCambio, ct);
        await AplicarValoresAsync(d, req.Valores, validarObligatorios: true, ct);
        await _db.SaveChangesAsync(ct);
        return await MapDocumentoAsync(d, ct);
    }

    public async Task<FolderDocumentoDto?> CargarVersionAsync(Guid documentoId, CargarVersionRequest req, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return null;
        var contenido = ValidarArchivo(req.NombreArchivo, req.ContenidoBase64, req.TamanoBytes);
        await SubirVersionAsync(d, contenido, req.NombreArchivo.Trim(), req.TipoMime, req.NotasCambio, ct);
        await AplicarValoresAsync(d, req.Valores, validarObligatorios: req.Valores is { Count: > 0 }, ct);
        await _db.SaveChangesAsync(ct);
        return await MapDocumentoAsync(d, ct);
    }

    public async Task<bool> ActualizarDocumentoAsync(Guid documentoId, ActualizarDocumentoRequest req, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return false;
        if (req.Nombre is not null)
        {
            var n = req.Nombre.Trim();
            if (n.Length == 0) throw new InvalidOperationException("El nombre del documento es obligatorio.");
            d.Nombre = n;
        }
        if (req.Obligatorio.HasValue) d.Obligatorio = req.Obligatorio.Value;
        if (req.FolderId.HasValue && req.FolderId.Value != d.FolderId)
        {
            if (!await _db.Folders.AnyAsync(f => f.Id == req.FolderId.Value, ct)) throw new InvalidOperationException("El folder destino no existe.");
            d.FolderId = req.FolderId.Value;
            d.Orden = await SiguienteOrdenDocAsync(d.FolderId, ct);
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarDocumentoAsync(Guid documentoId, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return false;
        if (d.NumeroVersiones > 0 || d.ArchivoUrl is not null)
            throw new InvalidOperationException("El documento tiene archivo: no se elimina, se archiva.");
        _db.FolderDocumentos.Remove(d);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ArchivarDocumentoAsync(Guid documentoId, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return false;
        if (!d.Archivado) { d.Archivado = true; d.ArchivadoAt = DateTimeOffset.UtcNow; await _db.SaveChangesAsync(ct); }
        return true;
    }

    public async Task<bool> RestaurarDocumentoAsync(Guid documentoId, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return false;
        if (d.Archivado) { d.Archivado = false; d.ArchivadoAt = null; await _db.SaveChangesAsync(ct); }
        return true;
    }

    public async Task<FolderDocumentoDto?> DuplicarDocumentoAsync(Guid documentoId, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        var src = await _db.FolderDocumentos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (src is null) return null;

        var copia = new FolderDocumento
        {
            TenantId = tenantId,
            FolderId = src.FolderId,
            Nombre = src.Nombre + " (copia)",
            Obligatorio = false,
            Orden = await SiguienteOrdenDocAsync(src.FolderId, ct)
        };
        _db.FolderDocumentos.Add(copia);
        await _db.SaveChangesAsync(ct);

        // Metadatos propios: se copian las definiciones (nuevo Id) y los valores se remapean.
        var defsProp = await _db.FolderCampoDefiniciones.AsNoTracking().Where(c => c.DocumentoId == src.Id).OrderBy(c => c.Orden).ToListAsync(ct);
        var mapa = new Dictionary<Guid, Guid>();
        foreach (var c in defsProp)
        {
            var nc = new FolderCampoDefinicion
            {
                TenantId = tenantId,
                DocumentoId = copia.Id,
                Label = c.Label,
                Tipo = c.Tipo,
                Opciones = c.Opciones,
                Descripcion = c.Descripcion,
                Obligatorio = c.Obligatorio,
                Orden = c.Orden,
                Decimales = c.Decimales
            };
            _db.FolderCampoDefiniciones.Add(nc);
            mapa[c.Id] = nc.Id;
        }
        var valores = await _db.FolderDocumentoCampoValores.AsNoTracking().Where(v => v.DocumentoId == src.Id).ToListAsync(ct);
        foreach (var v in valores)
        {
            var defId = mapa.TryGetValue(v.DefinicionId, out var nuevo) ? nuevo : v.DefinicionId; // heredados conservan Id
            _db.FolderDocumentoCampoValores.Add(new FolderDocumentoCampoValor { TenantId = tenantId, DocumentoId = copia.Id, DefinicionId = defId, Valor = v.Valor });
        }

        // Archivo actual -> version 1 de la copia (copia fisica del blob).
        if (!string.IsNullOrEmpty(src.ArchivoUrl))
        {
            var bytes = await _storage.DownloadAsync(src.ArchivoUrl, ct);
            if (bytes is not null)
                await SubirVersionAsync(copia, bytes, src.ArchivoNombre ?? copia.Nombre, src.ArchivoMime ?? "application/octet-stream", "Duplicado de " + src.Nombre, ct);
        }
        await _db.SaveChangesAsync(ct);
        return await MapDocumentoAsync(copia, ct);
    }

    public async Task<DescargaDocumentoDto?> DescargarDocumentoAsync(Guid documentoId, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null || string.IsNullOrEmpty(d.ArchivoUrl)) return null;
        var bytes = await _storage.DownloadAsync(d.ArchivoUrl, ct);
        if (bytes is null) return null;
        return new DescargaDocumentoDto(d.ArchivoNombre ?? "documento", d.ArchivoMime ?? "application/octet-stream", bytes.LongLength, Convert.ToBase64String(bytes));
    }

    public async Task<IReadOnlyList<FolderVersionDto>> ListarVersionesAsync(Guid documentoId, CancellationToken ct)
        => await _db.FolderDocumentoVersiones.AsNoTracking()
            .Where(v => v.DocumentoId == documentoId)
            .OrderByDescending(v => v.Numero)
            .Select(v => new FolderVersionDto(v.Id, v.Numero, v.ArchivoNombre, v.ArchivoMime, v.ArchivoTamano, v.NotasCambio, v.CreatedAt, v.SubidoPorUsuarioId))
            .ToListAsync(ct);

    public async Task<DescargaDocumentoDto?> DescargarVersionAsync(Guid documentoId, Guid versionId, CancellationToken ct)
    {
        var v = await _db.FolderDocumentoVersiones.AsNoTracking().FirstOrDefaultAsync(x => x.Id == versionId && x.DocumentoId == documentoId, ct);
        if (v is null) return null;
        var bytes = await _storage.DownloadAsync(v.ArchivoUrl, ct);
        if (bytes is null) return null;
        return new DescargaDocumentoDto(v.ArchivoNombre, v.ArchivoMime, bytes.LongLength, Convert.ToBase64String(bytes));
    }

    public async Task<DocumentoPreviewDto?> PreviewDocumentoAsync(Guid documentoId, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null || string.IsNullOrEmpty(d.ArchivoUrl)) return null;
        var bytes = await _storage.DownloadAsync(d.ArchivoUrl, ct);
        return bytes is null ? null : DocumentoPreviewBuilder.Build(bytes, d.ArchivoNombre ?? "documento", d.ArchivoMime ?? "application/octet-stream");
    }

    public async Task<DocumentoPreviewDto?> PreviewVersionAsync(Guid documentoId, Guid versionId, CancellationToken ct)
    {
        var v = await _db.FolderDocumentoVersiones.AsNoTracking().FirstOrDefaultAsync(x => x.Id == versionId && x.DocumentoId == documentoId, ct);
        if (v is null) return null;
        var bytes = await _storage.DownloadAsync(v.ArchivoUrl, ct);
        return bytes is null ? null : DocumentoPreviewBuilder.Build(bytes, v.ArchivoNombre, v.ArchivoMime);
    }

    public async Task<bool> GuardarValoresAsync(Guid documentoId, GuardarValoresRequest req, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return false;
        await AplicarValoresAsync(d, req.Valores, req.ValidarObligatorios, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // =====================================================================
    // Metadatos (definiciones)
    // =====================================================================

    public async Task<IReadOnlyList<FolderCampoDto>> CamposEfectivosAsync(Guid documentoId, CancellationToken ct)
    {
        var d = await _db.FolderDocumentos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return Array.Empty<FolderCampoDto>();
        return await EsquemaEfectivoAsync(d, ct);
    }

    public async Task<IReadOnlyList<FolderListaDto>> ListaAsync(CancellationToken ct)
    {
        var arbol = await ArbolAsync(ct);
        var res = new List<FolderListaDto>();
        void Visitar(FolderNodoDto n, string ruta, int nivel)
        {
            var r = string.IsNullOrEmpty(ruta) ? n.Nombre : ruta + " / " + n.Nombre;
            res.Add(new FolderListaDto(n.Id, n.Nombre, n.Codigo, n.ParentId, r, nivel));
            foreach (var h in n.Hijos) Visitar(h, r, nivel + 1);
        }
        foreach (var raiz in arbol) Visitar(raiz, "", 0);
        return res;
    }

    public async Task<IReadOnlyList<ArchivoCentralFilaDto>> ArchivoCentralAsync(CancellationToken ct)
    {
        // El arbol ya viene podado por las reglas de acceso del usuario (Ola 3): lo que no ve no aparece.
        var arbol = await ArbolAsync(ct);
        var info = new Dictionary<Guid, (string Ruta, string Carpeta, string? Exp, string? Rad, string? Sis)>();
        void Visitar(FolderNodoDto n, string ruta, string? exp, string? rad, string? sis)
        {
            var r = string.IsNullOrEmpty(ruta) ? n.Nombre : ruta + " / " + n.Nombre;
            var e = n.EsExpedienteRaiz || exp is null ? n.Nombre : exp;
            var ra = string.IsNullOrEmpty(n.Radicado) ? rad : n.Radicado;
            var si = string.IsNullOrEmpty(n.Sistema) ? sis : n.Sistema;
            info[n.Id] = (r, n.Nombre, e, ra, si);
            foreach (var h in n.Hijos) Visitar(h, r, e, ra, si);
        }
        foreach (var raiz in arbol) Visitar(raiz, "", null, null, null);
        if (info.Count == 0) return Array.Empty<ArchivoCentralFilaDto>();

        var docs = (await _db.FolderDocumentos.AsNoTracking().Where(d => d.ArchivoUrl != null)
                .Select(d => new { d.Id, d.FolderId, d.Nombre, d.ArchivoNombre, d.ArchivoMime, d.ArchivoTamano, d.NumeroVersiones, d.Archivado, d.CreatedAt, d.UpdatedAt })
                .ToListAsync(ct))
            .Where(d => info.ContainsKey(d.FolderId)).ToList();
        if (docs.Count == 0) return Array.Empty<ArchivoCentralFilaDto>();

        // Version actual de cada documento: quien la subio (propietario estilo Drive) y cuando.
        var versiones = await _db.FolderDocumentoVersiones.AsNoTracking()
            .Select(v => new { v.DocumentoId, v.Numero, v.CreatedAt, v.SubidoPorUsuarioId, v.SubidoPorNombre }).ToListAsync(ct);
        var actuales = versiones.GroupBy(v => v.DocumentoId).ToDictionary(g => g.Key, g => g.OrderByDescending(v => v.Numero).First());
        var primeras = versiones.GroupBy(v => v.DocumentoId).ToDictionary(g => g.Key, g => g.OrderBy(v => v.Numero).First());
        var nombresUsuarios = await NombresUsuariosAsync(docs.Where(d => actuales.ContainsKey(d.Id))
            .SelectMany(d => new[] { actuales[d.Id], primeras[d.Id] }).Where(v => v.SubidoPorUsuarioId != null).Select(v => v.SubidoPorUsuarioId!.Value).Distinct(), ct);

        return docs.Select(d =>
        {
            var i = info[d.FolderId];
            actuales.TryGetValue(d.Id, out var v);
            var propietario = v?.SubidoPorUsuarioId is { } uid && nombresUsuarios.TryGetValue(uid, out var nu) ? nu : v?.SubidoPorNombre;
            primeras.TryGetValue(d.Id, out var p1);
            var creador = p1?.SubidoPorUsuarioId is { } uid1 && nombresUsuarios.TryGetValue(uid1, out var nc) ? nc : p1?.SubidoPorNombre;
            return new ArchivoCentralFilaDto(d.Id, d.FolderId, d.Nombre, d.ArchivoNombre, d.ArchivoMime, d.ArchivoTamano,
                d.NumeroVersiones, d.Archivado, i.Ruta, i.Carpeta, i.Exp, i.Rad,
                i.Sis is null ? null : ExpedienteReglas.NombreSistema(i.Sis), propietario,
                v?.CreatedAt ?? d.UpdatedAt ?? d.CreatedAt, creador);
        }).OrderByDescending(x => x.Fecha).ToList();
    }

    public async Task<IReadOnlyList<FolderCampoDto>> ListarCamposAsync(Guid? folderId, Guid? documentoId, CancellationToken ct)
    {
        if (folderId.HasValue == documentoId.HasValue) return Array.Empty<FolderCampoDto>();
        return await _db.FolderCampoDefiniciones.AsNoTracking()
            .Where(c => c.FolderId == folderId && c.DocumentoId == documentoId)
            .OrderBy(c => c.Orden).ThenBy(c => c.Label)
            .Select(c => new FolderCampoDto(c.Id, c.FolderId, c.DocumentoId, c.Label, c.Tipo, c.Opciones, c.Descripcion, c.Obligatorio, c.Orden, c.Decimales, null))
            .ToListAsync(ct);
    }

    public async Task<FolderCampoDto> CrearCampoAsync(CrearFolderCampoRequest req, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        if (req.FolderId.HasValue == req.DocumentoId.HasValue)
            throw new InvalidOperationException("Indica el folder o el documento del metadato (solo uno).");
        var label = (req.Label ?? "").Trim();
        if (label.Length == 0) throw new InvalidOperationException("El nombre del metadato es obligatorio.");
        if (req.FolderId.HasValue && !await _db.Folders.AnyAsync(f => f.Id == req.FolderId.Value, ct)) throw new InvalidOperationException("El folder no existe.");
        if (req.DocumentoId.HasValue && !await _db.FolderDocumentos.AnyAsync(f => f.Id == req.DocumentoId.Value, ct)) throw new InvalidOperationException("El documento no existe.");
        ValidarTipo(req.Tipo, req.Opciones);

        var orden = (await _db.FolderCampoDefiniciones
            .Where(c => c.FolderId == req.FolderId && c.DocumentoId == req.DocumentoId)
            .Select(c => (int?)c.Orden).MaxAsync(ct) ?? -1) + 1;
        var c = new FolderCampoDefinicion
        {
            TenantId = tenantId,
            FolderId = req.FolderId,
            DocumentoId = req.DocumentoId,
            Label = label,
            Tipo = req.Tipo,
            Opciones = req.Tipo == TipoCampoTablero.Formula
                ? await PrepararOpcionesFormulaFolderAsync(req.Opciones, req.FolderId, req.DocumentoId, null, ct)
                : NormalizarOpciones(req.Opciones),
            Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim(),
            Obligatorio = req.Obligatorio,
            Orden = orden,
            Decimales = req.Decimales
        };
        _db.FolderCampoDefiniciones.Add(c);
        await _db.SaveChangesAsync(ct);
        return MapCampo(c);
    }

    public async Task<bool> ActualizarCampoAsync(Guid campoId, ActualizarFolderCampoRequest req, CancellationToken ct)
    {
        var c = await _db.FolderCampoDefiniciones.FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (c is null) return false;
        if (req.Label is not null)
        {
            var l = req.Label.Trim();
            if (l.Length == 0) throw new InvalidOperationException("El nombre del metadato es obligatorio.");
            c.Label = l;
        }
        if (req.Tipo.HasValue) c.Tipo = req.Tipo.Value;
        if (c.Tipo == TipoCampoTablero.Formula)
        {
            // Solo re-parsea si viene una formula nueva; vacio = conservar la actual (edits de alias/orden/etc.).
            if (!string.IsNullOrWhiteSpace(req.Opciones))
                c.Opciones = await PrepararOpcionesFormulaFolderAsync(req.Opciones, c.FolderId, c.DocumentoId, c.Id, ct);
        }
        else if (req.Opciones is not null) c.Opciones = NormalizarOpciones(req.Opciones);
        ValidarTipo(c.Tipo, c.Opciones);
        if (req.Descripcion is not null) c.Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim();
        if (req.Obligatorio.HasValue) c.Obligatorio = req.Obligatorio.Value;
        if (req.Orden.HasValue) c.Orden = req.Orden.Value;
        if (req.Decimales.HasValue) c.Decimales = req.Decimales.Value;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCampoAsync(Guid campoId, CancellationToken ct)
    {
        var c = await _db.FolderCampoDefiniciones.FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (c is null) return false;
        _db.FolderCampoDefiniciones.Remove(c); // valores caen por cascade
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // =====================================================================
    // Internos
    // =====================================================================

    /// <summary>Cadena de folders desde la raiz hasta f (inclusive).</summary>
    private async Task<List<Folder>> CadenaAsync(Folder f, CancellationToken ct)
    {
        var cadena = new List<Folder> { f };
        var cur = f;
        var visitados = new HashSet<Guid> { f.Id };
        while (cur.ParentId.HasValue)
        {
            var p = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == cur.ParentId.Value, ct);
            if (p is null || !visitados.Add(p.Id)) break;
            cadena.Insert(0, p);
            cur = p;
        }
        return cadena;
    }

    /// <summary>Ids del folder y de todos sus descendientes.</summary>
    private async Task<List<Guid>> DescendientesAsync(Guid id, CancellationToken ct)
    {
        var todos = await _db.Folders.AsNoTracking().Select(f => new { f.Id, f.ParentId }).ToListAsync(ct);
        var hijos = todos.GroupBy(f => f.ParentId).ToDictionary(g => g.Key ?? Guid.Empty, g => g.Select(x => x.Id).ToList());
        var result = new List<Guid>();
        var cola = new Queue<Guid>();
        cola.Enqueue(id);
        while (cola.Count > 0)
        {
            var cur = cola.Dequeue();
            if (result.Contains(cur)) continue;
            result.Add(cur);
            if (hijos.TryGetValue(cur, out var hs)) foreach (var h in hs) cola.Enqueue(h);
        }
        return result;
    }

    /// <summary>Esquema efectivo de un documento: campos de la cadena de folders (raiz primero) + propios.</summary>
    private async Task<List<FolderCampoDto>> EsquemaEfectivoAsync(FolderDocumento d, CancellationToken ct)
    {
        var f = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == d.FolderId, ct);
        var cadena = f is null ? new List<Folder>() : await CadenaAsync(f, ct);
        var ids = cadena.Select(x => x.Id).ToList();
        var defs = await _db.FolderCampoDefiniciones.AsNoTracking()
            .Where(c => (c.FolderId != null && ids.Contains(c.FolderId.Value)) || c.DocumentoId == d.Id)
            .OrderBy(c => c.Orden).ToListAsync(ct);
        var nombres = cadena.ToDictionary(x => x.Id, x => x.Nombre);
        var res = new List<FolderCampoDto>();
        foreach (var fid in ids)
            res.AddRange(defs.Where(c => c.FolderId == fid).Select(c => MapCampo(c, nombres[fid])));
        res.AddRange(defs.Where(c => c.DocumentoId == d.Id).Select(c => MapCampo(c)));
        return res;
    }

    private async Task AplicarValoresAsync(FolderDocumento d, IReadOnlyList<CampoValorRequest>? valores, bool validarObligatorios, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        var esquema = await EsquemaEfectivoAsync(d, ct);
        var porId = esquema.ToDictionary(c => c.Id);
        var actuales = await _db.FolderDocumentoCampoValores.Where(v => v.DocumentoId == d.Id).ToListAsync(ct);

        foreach (var v in valores ?? Array.Empty<CampoValorRequest>())
        {
            if (!porId.TryGetValue(v.DefinicionId, out var def))
                throw new InvalidOperationException("Uno de los metadatos enviados no pertenece al esquema del documento.");
            var valor = NormalizarValor(def, v.Valor);
            var fila = actuales.FirstOrDefault(a => a.DefinicionId == v.DefinicionId);
            if (fila is null)
            {
                if (valor is null) continue;
                fila = new FolderDocumentoCampoValor { TenantId = tenantId, DocumentoId = d.Id, DefinicionId = v.DefinicionId };
                _db.FolderDocumentoCampoValores.Add(fila);
                actuales.Add(fila);
            }
            fila.Valor = valor;
        }

        if (validarObligatorios)
        {
            var faltan = esquema.Where(c => c.Obligatorio)
                .Where(c => string.IsNullOrWhiteSpace(actuales.FirstOrDefault(a => a.DefinicionId == c.Id)?.Valor))
                .Select(c => c.Label).ToList();
            if (faltan.Count > 0)
                throw new InvalidOperationException("Faltan metadatos obligatorios: " + string.Join(", ", faltan) + ".");
        }
    }

    /// <summary>
    /// Valida los metadatos OBLIGATORIOS que un documento nuevo heredaria del folder (su cadena de folders),
    /// contra los valores entrantes, SIN crear nada. Lanza si falta alguno. Evita casillas huerfanas cuando
    /// la carga se rechaza por obligatorios.
    /// </summary>
    private async Task ValidarObligatoriosDeFolderAsync(Guid folderId, IReadOnlyList<CampoValorRequest>? valores, CancellationToken ct)
    {
        var f = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == folderId, ct);
        if (f is null) return;
        var cadena = await CadenaAsync(f, ct);
        var ids = cadena.Select(x => x.Id).ToList();
        var obligatorios = await _db.FolderCampoDefiniciones.AsNoTracking()
            .Where(c => c.FolderId != null && ids.Contains(c.FolderId.Value) && c.Obligatorio)
            .ToListAsync(ct);
        if (obligatorios.Count == 0) return;
        var conValor = (valores ?? Array.Empty<CampoValorRequest>())
            .Where(v => !string.IsNullOrWhiteSpace(v.Valor)).Select(v => v.DefinicionId).ToHashSet();
        var faltan = obligatorios.Where(c => !conValor.Contains(c.Id)).Select(c => c.Label).ToList();
        if (faltan.Count > 0)
            throw new InvalidOperationException("Faltan metadatos obligatorios: " + string.Join(", ", faltan) + ".");
    }

    private static string? NormalizarValor(FolderCampoDto def, string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var v = valor.Trim();
        switch (def.Tipo)
        {
            case TipoCampoTablero.Numero:
            case TipoCampoTablero.Moneda:
            case TipoCampoTablero.Porcentaje:
            case TipoCampoTablero.ModuloContributivo:
                if (!decimal.TryParse(NormalizarNumero(v), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var num))
                    throw new InvalidOperationException($"El metadato \"{def.Label}\" debe ser numérico.");
                return num.ToString(System.Globalization.CultureInfo.InvariantCulture);
            case TipoCampoTablero.Fecha:
                if (!DateOnly.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var fecha) && !DateTime.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
                    throw new InvalidOperationException($"El metadato \"{def.Label}\" debe ser una fecha (AAAA-MM-DD).");
                return v.Length >= 10 ? v[..10] : fecha.ToString("yyyy-MM-dd");
            case TipoCampoTablero.Booleano:
                return v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1" || v.Equals("si", StringComparison.OrdinalIgnoreCase) || v.Equals("sí", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
            case TipoCampoTablero.Seleccion:
                if (!string.IsNullOrWhiteSpace(def.Opciones))
                {
                    var ops = def.Opciones.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var elegidas = v.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var invalidas = elegidas.Where(e => !ops.Contains(e, StringComparer.OrdinalIgnoreCase)).ToList();
                    if (invalidas.Count > 0) throw new InvalidOperationException($"El metadato \"{def.Label}\" no admite: {string.Join(", ", invalidas)}.");
                }
                return v;
            default:
                return v;
        }
    }

    /// <summary>
    /// Acepta formato colombiano y neutro: "1.500.000,50" -> "1500000.50"; "1.500.000" -> "1500000";
    /// "1500000.5" -> "1500000.5". Si hay coma, la coma es el decimal y los puntos son miles.
    /// </summary>
    private static string NormalizarNumero(string v)
    {
        v = v.Replace(" ", "").Replace("$", "").Replace("%", "");
        if (v.Contains(',')) return v.Replace(".", "").Replace(',', '.');
        var puntos = v.Count(c => c == '.');
        return puntos > 1 ? v.Replace(".", "") : v;
    }

    private static void ValidarTipo(TipoCampoTablero tipo, string? opciones)
    {
        if (tipo is TipoCampoTablero.Separador or TipoCampoTablero.Total or TipoCampoTablero.ModuloContributivo)
            throw new InvalidOperationException("Ese tipo de campo no aplica a metadatos de documentos.");
        if (tipo == TipoCampoTablero.Seleccion && string.IsNullOrWhiteSpace(opciones))
            throw new InvalidOperationException("Un metadato de selección necesita al menos una opción.");
    }

    // Opciones de un metadato Formula: valida la formula contra los metadatos del MISMO ambito (folder o
    // documento) que sean Numero/Moneda/Fecha (las fuentes cd: que ofrece el editor) y la guarda serializada.
    // Reusa el motor compartido CampoFormulaConfig (Application). No hay fuentes de SISTEMA en Folders: los
    // metadatos intrinsecos del documento (tamano/versiones) no se exponen como campos de formula.
    private async Task<string?> PrepararOpcionesFormulaFolderAsync(string? opciones, Guid? folderId, Guid? documentoId, Guid? excluirId, CancellationToken ct)
    {
        var cfg = CampoFormulaConfig.Parse(opciones)
            ?? throw new InvalidOperationException("La formula necesita una operacion y al menos un campo fuente.");
        var defs = (await _db.FolderCampoDefiniciones.AsNoTracking()
            .Where(c => c.FolderId == folderId && c.DocumentoId == documentoId && (excluirId == null || c.Id != excluirId))
            .Select(c => new { c.Id, c.Tipo }).ToListAsync(ct))
            .ToDictionary(c => c.Id, c => c.Tipo);
        var err = CampoFormulaConfig.Validar(cfg, clave =>
            clave.StartsWith("cd:", StringComparison.Ordinal) && Guid.TryParse(clave[3..], out var g) && defs.TryGetValue(g, out var t)
                ? t : (TipoCampoTablero?)null);
        if (err is not null) throw new InvalidOperationException(err);
        return cfg.Serializar();
    }

    private static string? NormalizarOpciones(string? opciones)
    {
        if (string.IsNullOrWhiteSpace(opciones)) return null;
        var lineas = opciones.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
        return lineas.Count == 0 ? null : string.Join("\n", lineas);
    }

    private static byte[] ValidarArchivo(string nombreArchivo, string contenidoBase64, long tamanoDeclarado)
    {
        if (string.IsNullOrWhiteSpace(nombreArchivo)) throw new InvalidOperationException("Falta el nombre del archivo.");
        if (string.IsNullOrWhiteSpace(contenidoBase64)) throw new InvalidOperationException("Falta el archivo.");
        var ext = Path.GetExtension(nombreArchivo.Trim());
        if (string.IsNullOrEmpty(ext) || !ExtensionesPermitidas.Contains(ext))
            throw new InvalidOperationException("Tipo de archivo no permitido. Usa PDF, imagen, Office o texto.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(contenidoBase64); }
        catch (FormatException) { throw new InvalidOperationException("Contenido del archivo inválido."); }
        if (bytes.Length == 0) throw new InvalidOperationException("El archivo está vacío.");
        if (bytes.LongLength > TamanoMaximoBytes || tamanoDeclarado > TamanoMaximoBytes)
            throw new InvalidOperationException("El archivo supera el máximo de 20 MB.");
        return bytes;
    }

    private async Task SubirVersionAsync(FolderDocumento d, byte[] contenido, string nombreArchivo, string? mime, string? notas, CancellationToken ct)
    {
        var tenantId = RequireTenant();
        mime = string.IsNullOrWhiteSpace(mime) ? "application/octet-stream" : mime.Trim();
        var numero = d.NumeroVersiones + 1;
        var key = $"tenants/{tenantId}/folders/{d.FolderId}/docs/{d.Id}/v{numero}/{Sanitize(nombreArchivo)}";
        using (var ms = new MemoryStream(contenido)) { await _storage.UploadAsync(key, ms, mime, ct); }

        _db.FolderDocumentoVersiones.Add(new FolderDocumentoVersion
        {
            TenantId = tenantId,
            DocumentoId = d.Id,
            Numero = numero,
            ArchivoUrl = key,
            ArchivoNombre = nombreArchivo,
            ArchivoMime = mime,
            ArchivoTamano = contenido.LongLength,
            HashSha256 = Convert.ToHexString(SHA256.HashData(contenido)).ToLowerInvariant(),
            NotasCambio = string.IsNullOrWhiteSpace(notas) ? null : notas.Trim(),
            SubidoPorUsuarioId = UsuarioActual()
        });
        d.ArchivoUrl = key;
        d.ArchivoNombre = nombreArchivo;
        d.ArchivoMime = mime;
        d.ArchivoTamano = contenido.LongLength;
        d.NumeroVersiones = numero;
        d.SubidoPorUsuarioId = UsuarioActual();
    }

    private async Task<int> SiguienteOrdenDocAsync(Guid folderId, CancellationToken ct)
        => (await _db.FolderDocumentos.Where(x => x.FolderId == folderId).Select(x => (int?)x.Orden).MaxAsync(ct) ?? -1) + 1;

    private async Task<string> GenerarCodigoAsync(string nombre, Guid parentId, CancellationToken ct)
    {
        var padre = await _db.Folders.AsNoTracking().FirstOrDefaultAsync(f => f.Id == parentId, ct);
        var raiz = padre is null ? nombre : (await CadenaAsync(padre, ct)).First().Nombre;
        var pref = Prefijo(raiz);
        var n = await _db.Folders.CountAsync(f => f.Codigo != null && f.Codigo.StartsWith(pref + "-"), ct) + 1;
        return $"{pref}-{n:D3}";
    }

    private static string Prefijo(string nombre)
    {
        var letras = new string(nombre.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant();
        letras = letras.Normalize(System.Text.NormalizationForm.FormD);
        letras = new string(letras.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        return string.IsNullOrEmpty(letras) ? "FLD" : letras.PadRight(3, 'X');
    }

    private static string Sanitize(string fileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var s = new string(fileName.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrEmpty(s) ? "archivo" : s;
    }

    private static FolderCampoDto MapCampo(FolderCampoDefinicion c, string? heredadoDe = null)
        => new(c.Id, c.FolderId, c.DocumentoId, c.Label, c.Tipo, c.Opciones, c.Descripcion, c.Obligatorio, c.Orden, c.Decimales, heredadoDe);

    private static FolderDocumentoDto MapDocumento(FolderDocumento d, List<FolderCampoDto> propios, List<FolderDocumentoCampoValor> valores,
        Dictionary<Guid, FolderCampoDefinicion> esquema, DateTimeOffset? ultimaVersion)
    {
        var vals = valores
            .Where(v => esquema.ContainsKey(v.DefinicionId))
            .Select(v => new FolderCampoValorDto(v.DefinicionId, esquema[v.DefinicionId].Label, esquema[v.DefinicionId].Tipo, v.Valor))
            .ToList();
        // Campos Formula: valor CALCULADO (read-only) desde los otros metadatos del documento (cd: Numero/
        // Moneda/Fecha). Se agrega a .Valores para que la UI lo muestre como un valor mas. ParseFuente convierte
        // fecha->DayNumber igual que en las otras superficies.
        var formulas = esquema.Values.Where(e => e.Tipo == TipoCampoTablero.Formula).ToList();
        if (formulas.Count > 0)
        {
            var porDef = valores.Where(v => esquema.ContainsKey(v.DefinicionId))
                .ToDictionary(v => v.DefinicionId, v => v.Valor);
            foreach (var def in formulas)
            {
                var txt = CampoFormulaConfig.ComputarTexto(def.Opciones, clave =>
                    clave.StartsWith("cd:", StringComparison.Ordinal) && Guid.TryParse(clave[3..], out var g) && porDef.TryGetValue(g, out var vv)
                        ? CampoFormulaConfig.ParseFuente(vv) : (decimal?)null);
                if (txt is not null) vals.Add(new FolderCampoValorDto(def.Id, def.Label, def.Tipo, txt));
            }
        }
        return new FolderDocumentoDto(d.Id, d.FolderId, d.Nombre, d.Obligatorio, d.Archivado, d.ArchivoUrl != null,
            d.ArchivoNombre, d.ArchivoMime, d.ArchivoTamano, d.NumeroVersiones, ultimaVersion, propios, vals);
    }

    private async Task<FolderDocumentoDto> MapDocumentoAsync(FolderDocumento d, CancellationToken ct)
    {
        var esquema = await EsquemaEfectivoAsync(d, ct);
        var defs = await _db.FolderCampoDefiniciones.AsNoTracking().Where(c => esquema.Select(e => e.Id).Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var propios = esquema.Where(e => e.DocumentoId == d.Id).ToList();
        var valores = await _db.FolderDocumentoCampoValores.AsNoTracking().Where(v => v.DocumentoId == d.Id).ToListAsync(ct);
        var ultima = await _db.FolderDocumentoVersiones.AsNoTracking().Where(v => v.DocumentoId == d.Id).Select(v => (DateTimeOffset?)v.CreatedAt).MaxAsync(ct);
        var actual = await _db.FolderDocumentoVersiones.AsNoTracking().Where(v => v.DocumentoId == d.Id).OrderByDescending(v => v.Numero)
            .Select(v => new { v.SubidoPorUsuarioId, v.SubidoPorNombre }).FirstOrDefaultAsync(ct);
        string? propietario = actual?.SubidoPorNombre;
        if (actual?.SubidoPorUsuarioId is { } uid && (await NombresUsuariosAsync(new[] { uid }, ct)).TryGetValue(uid, out var n)) propietario = n;
        return MapDocumento(d, propios, valores, defs, ultima) with { SubidoPorNombre = propietario };
    }

    /// <summary>
    /// Estructura con la que nace la copropiedad: el modelo de directorio POR DEFECTO del Super Admin (carpetas,
    /// metadatos, documentos esperados y plantillas de expediente). Si A&D aun no tiene modelos, se siembra "General".
    /// </summary>
    private async Task SeedBaseAsync(Guid tenantId, CancellationToken ct)
        => await new ModeloDirectorioAplicador(_db).AplicarAsync(tenantId, null, ct);
}
