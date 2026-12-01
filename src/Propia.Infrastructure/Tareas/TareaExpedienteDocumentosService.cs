using Microsoft.EntityFrameworkCore;
using Propia.Application.Documentos;
using Propia.Application.Pqrsd;
using Propia.Application.Tareas;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Pqrsd;
using Propia.Infrastructure.Storage;

namespace Propia.Infrastructure.Tareas;

/// <summary>
/// Ver <see cref="ITareaExpedienteDocumentos"/>. Nombre del expediente propio: "{numero} - {titulo}" (codigo = numero).
/// Los adjuntos de la tarea raiz y de todas sus subtareas se reflejan como documentos que apuntan al MISMO archivo
/// (no se copia el blob); la llave del blob es la clave de idempotencia (activo o archivado, cualquier subcarpeta).
/// Destino: expediente propio -> primera subcarpeta con permiso de Escritura (Evidencias) o la primera; expediente del
/// PQR -> carpeta Interna (Anexos internos). tarea_adjuntos se conserva (lo lee el chat de actividad de la tarea).
/// </summary>
public class TareaExpedienteDocumentosService : ITareaExpedienteDocumentos
{
    public const string OrigenModuloPqrsd = "PQRSD";

    private readonly PropiaDbContext _db;
    private readonly IFoldersService _folders;
    private readonly IPqrsdExpedienteDocumentos _pqrsd;
    private readonly IBlobStorage _storage;

    public TareaExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IPqrsdExpedienteDocumentos pqrsd, IBlobStorage storage)
    { _db = db; _folders = folders; _pqrsd = pqrsd; _storage = storage; }

    public async Task<ExpedienteDto?> AsegurarAsync(Guid tareaId, CancellationToken ct)
    {
        var r = await AsegurarSinSincronizarAsync(tareaId, ct);
        if (r is null) return null;
        var (exp, raizId, esPqr) = r.Value;
        var n = await SincronizarAdjuntosAsync(raizId, exp, esPqr, ct);
        if (n == 0) return exp;
        return await _folders.ExpedientePorOrigenAsync(exp.OrigenTipo!, exp.OrigenId!.Value, ct) ?? exp;
    }

    public async Task<int> SincronizarAsync(Guid tareaId, CancellationToken ct)
    {
        var r = await AsegurarSinSincronizarAsync(tareaId, ct);
        return r is null ? 0 : await SincronizarAdjuntosAsync(r.Value.RaizId, r.Value.Exp, r.Value.EsPqr, ct);
    }

    /// <summary>Tarea raiz (sube por PadreId; filtro de tenant + RLS: una tarea de otra copropiedad no se encuentra).</summary>
    private async Task<(Guid Id, string Numero, string Titulo, string? OrigenCodigo, Guid? OrigenEntidadId)?> RaizAsync(Guid tareaId, CancellationToken ct)
    {
        var vistos = new HashSet<Guid>();
        Guid? cur = tareaId;
        while (cur is Guid id && vistos.Add(id))
        {
            var t = await _db.Tareas.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.Id, x.PadreId, x.NumeroTarea, x.Titulo, x.ModuloOrigenCodigo, x.ModuloOrigenEntidadId })
                .FirstOrDefaultAsync(ct);
            if (t is null) return null;
            if (t.PadreId is null) return (t.Id, t.NumeroTarea, t.Titulo, t.ModuloOrigenCodigo, t.ModuloOrigenEntidadId);
            cur = t.PadreId;
        }
        return null;   // ciclo en PadreId (no deberia pasar)
    }

    private async Task<(ExpedienteDto Exp, Guid RaizId, bool EsPqr)?> AsegurarSinSincronizarAsync(Guid tareaId, CancellationToken ct)
    {
        var raiz = await RaizAsync(tareaId, ct);
        if (raiz is null) return null;
        var (id, numero, titulo, origen, origenId) = raiz.Value;

        // Tarea nacida dentro de un PQR: su expediente es el del PQR (si el PQR ya no existe, cae al propio).
        if (string.Equals(origen, OrigenModuloPqrsd, StringComparison.OrdinalIgnoreCase) && origenId is Guid pqrId)
        {
            var expPqr = await _pqrsd.AsegurarAsync(pqrId, ct);
            if (expPqr is not null) return (expPqr, id, true);
        }

        var existente = await _folders.ExpedientePorOrigenAsync(ExpedienteReglas.OrigenTarea, id, ct);
        if (existente is not null) return (existente, id, false);
        var tit = string.IsNullOrWhiteSpace(titulo) ? "" : titulo.Trim();
        var nombre = string.IsNullOrWhiteSpace(numero) ? tit : (tit.Length == 0 ? numero : numero + " · " + tit);
        var exp = await _folders.AsegurarExpedienteAsync(ExpedienteReglas.SistemaTarea, ExpedienteReglas.OrigenTarea, id, nombre,
            string.IsNullOrWhiteSpace(numero) ? null : numero, ct);
        return (exp, id, false);
    }

    private async Task<int> SincronizarAdjuntosAsync(Guid raizId, ExpedienteDto exp, bool esPqr, CancellationToken ct)
    {
        // La tarea raiz y todas sus subtareas (cualquier profundidad).
        var todasT = await _db.Tareas.AsNoTracking().Where(t => t.PadreId != null).Select(t => new { t.Id, t.PadreId }).ToListAsync(ct);
        var hijasT = todasT.GroupBy(t => t.PadreId!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
        var tareas = new HashSet<Guid>();
        var colaT = new Queue<Guid>(); colaT.Enqueue(raizId);
        while (colaT.Count > 0) { var c = colaT.Dequeue(); if (!tareas.Add(c)) continue; if (hijasT.TryGetValue(c, out var hs)) foreach (var h in hs) colaT.Enqueue(h); }

        var adjuntos = await _db.TareaAdjuntos.AsNoTracking().Where(a => tareas.Contains(a.TareaId)).OrderBy(a => a.CreatedAt).ToListAsync(ct);
        if (adjuntos.Count == 0) return 0;

        // Llaves de blob ya presentes en el expediente (cualquier subcarpeta, activos o archivados, cualquier version).
        var todos = await _db.Folders.AsNoTracking().Select(f => new { f.Id, f.ParentId }).ToListAsync(ct);
        var hijos = todos.Where(f => f.ParentId != null).GroupBy(f => f.ParentId!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
        var ids = new HashSet<Guid>();
        var cola = new Queue<Guid>(); cola.Enqueue(exp.FolderId);
        while (cola.Count > 0) { var c = cola.Dequeue(); if (!ids.Add(c)) continue; if (hijos.TryGetValue(c, out var hs)) foreach (var h in hs) cola.Enqueue(h); }
        var llaves = (await _db.FolderDocumentoVersiones.AsNoTracking()
                .Where(v => _db.FolderDocumentos.Any(d => d.Id == v.DocumentoId && ids.Contains(d.FolderId)))
                .Select(v => v.ArchivoUrl).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);

        var pendientes = adjuntos.Select(a => (a, key: PqrsdExpedienteDocumentosService.KeyDeUrl(a.Url)))
            .Where(x => x.key is not null && !llaves.Contains(x.key!)).ToList();
        if (pendientes.Count == 0) return 0;

        var numeros = await _db.Tareas.AsNoTracking().Where(t => tareas.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.NumeroTarea, ct);
        var destino = esPqr
            ? exp.Subcarpetas.FirstOrDefault(s => s.RolVista == RolVistaFolder.Interna)?.Id
            : exp.Subcarpetas.FirstOrDefault(s => s.RolVista == RolVistaFolder.Escritura)?.Id;
        var carpeta = destino ?? exp.Subcarpetas.FirstOrDefault()?.Id ?? exp.FolderId;

        var n = 0;
        foreach (var (a, key) in pendientes)
        {
            var archivo = string.IsNullOrWhiteSpace(a.Nombre) ? Path.GetFileName(key!) : a.Nombre.Trim();
            var nombreDoc = Path.GetFileNameWithoutExtension(archivo);
            if (string.IsNullOrWhiteSpace(nombreDoc)) nombreDoc = archivo;
            long tam = 0;
            try { tam = (await _storage.DownloadAsync(key!, ct))?.LongLength ?? 0; } catch { }
            var num = numeros.TryGetValue(a.TareaId, out var nt) && !string.IsNullOrWhiteSpace(nt) ? nt : "la tarea";
            await _folders.RegistrarDocumentoExistenteAsync(carpeta, new RegistrarDocumentoExistenteRequest(
                nombreDoc, key!, archivo, MimeDe(archivo), tam, a.CreatedBy, null, a.CreatedAt, "Adjunto de la tarea " + num), ct);
            n++;
        }
        return n;
    }

    internal static string MimeDe(string archivo) => Path.GetExtension(archivo).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".txt" => "text/plain",
        ".csv" => "text/csv",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => "application/octet-stream"
    };
}
