using Microsoft.EntityFrameworkCore;
using Propia.Application.Documentos;
using Propia.Application.Pqrsd;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Pqrsd;

/// <summary>
/// Ver <see cref="IPqrsdExpedienteDocumentos"/>. Nombre del expediente: "{radicado} - {tipo}".
/// Los adjuntos del PQR (tabla pqrsd_adjuntos: radicacion, correo, chat de actividad, PDF de respuestas) se REFLEJAN
/// en el expediente como documentos que apuntan al MISMO archivo (no se copia el blob). La llave del blob es la clave
/// de idempotencia: un adjunto ya presente en el expediente (activo o archivado, en cualquier subcarpeta) no se
/// vuelve a registrar. Clasificacion: respuesta oficial o compartido por el staff -> carpeta de Lectura ("Respuestas y
/// oficios", el solicitante la ve); subido por el solicitante (radicacion, formulario publico, correo) -> carpeta de
/// Escritura ("Soportes del solicitante"); el resto del staff -> carpeta Interna ("Anexos internos").
/// pqrsd_adjuntos se conserva (lo siguen leyendo el chat de actividad y el link publico hasta la Fase 3).
/// </summary>
public class PqrsdExpedienteDocumentosService : IPqrsdExpedienteDocumentos
{
    private readonly PropiaDbContext _db;
    private readonly IFoldersService _folders;

    public PqrsdExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders) { _db = db; _folders = folders; }

    public async Task<ExpedienteDto?> AsegurarAsync(Guid pqrsdId, CancellationToken ct)
    {
        var exp = await AsegurarSinSincronizarAsync(pqrsdId, ct);
        if (exp is null) return null;
        var n = await SincronizarAdjuntosAsync(pqrsdId, exp, ct);
        return n > 0 ? await _folders.ExpedientePorOrigenAsync(ExpedienteReglas.OrigenPqrsd, pqrsdId, ct) ?? exp : exp;
    }

    public async Task<int> SincronizarAsync(Guid pqrsdId, CancellationToken ct)
    {
        var exp = await AsegurarSinSincronizarAsync(pqrsdId, ct);
        return exp is null ? 0 : await SincronizarAdjuntosAsync(pqrsdId, exp, ct);
    }

    private async Task<ExpedienteDto?> AsegurarSinSincronizarAsync(Guid pqrsdId, CancellationToken ct)
    {
        // Filtro de tenant + RLS: un PQR de otra copropiedad no se encuentra.
        var pqr = await _db.PqrsdExpedientes.AsNoTracking()
            .Where(x => x.Id == pqrsdId)
            .Select(x => new { x.Id, x.NumeroRadicado, x.Tipo, x.TipoId })
            .FirstOrDefaultAsync(ct);
        if (pqr is null) return null;

        var existente = await _folders.ExpedientePorOrigenAsync(ExpedienteReglas.OrigenPqrsd, pqr.Id, ct);
        if (existente is not null) return existente;

        var tipo = pqr.TipoId.HasValue
            ? await _db.PqrsdTipos.AsNoTracking().Where(t => t.Id == pqr.TipoId).Select(t => t.Nombre).FirstOrDefaultAsync(ct)
            : null;
        tipo ??= PqrsdService.TipoNombreBase(pqr.Tipo);
        var nombre = string.IsNullOrWhiteSpace(tipo) ? pqr.NumeroRadicado : pqr.NumeroRadicado + " \u00b7 " + tipo;
        return await _folders.AsegurarExpedienteAsync(ExpedienteReglas.SistemaPqrsd, ExpedienteReglas.OrigenPqrsd, pqr.Id, nombre, pqr.NumeroRadicado, ct);
    }

    private async Task<int> SincronizarAdjuntosAsync(Guid pqrsdId, ExpedienteDto exp, CancellationToken ct)
    {
        var adjuntos = await _db.PqrsdAdjuntos.AsNoTracking().Where(a => a.ExpedienteId == pqrsdId).OrderBy(a => a.CreatedAt).ToListAsync(ct);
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

        var pendientes = adjuntos.Select(a => (a, key: KeyDeUrl(a.UrlStorage))).Where(x => x.key is not null && !llaves.Contains(x.key!)).ToList();
        if (pendientes.Count == 0) return 0;

        var pqr = await _db.PqrsdExpedientes.AsNoTracking().Where(x => x.Id == pqrsdId)
            .Select(x => new { x.NumeroRadicado, x.CreatedAt, x.RadicadorPersonaId, x.IdentidadReservada }).FirstAsync(ct);
        var radicador = pqr.IdentidadReservada ? null : await _db.Personas.AsNoTracking().Where(p => p.Id == pqr.RadicadorPersonaId)
            .Select(p => (p.Nombres + " " + p.Apellidos).Trim()).FirstOrDefaultAsync(ct);
        var usuariosRadicador = pqr.RadicadorPersonaId == Guid.Empty ? new HashSet<Guid>()
            : (await _db.Users.AsNoTracking().Where(u => u.PersonaId == pqr.RadicadorPersonaId).Select(u => u.Id).ToListAsync(ct)).ToHashSet();

        // Si la copropiedad no tiene carpeta interna, lo interno va a la raiz (que el solicitante no ve), nunca a otra carpeta.
        Guid Carpeta(RolVistaFolder r) => exp.Subcarpetas.FirstOrDefault(s => s.RolVista == r)?.Id
            ?? (r == RolVistaFolder.Interna ? exp.FolderId : exp.Subcarpetas.FirstOrDefault()?.Id ?? exp.FolderId);
        var n = 0;
        foreach (var (a, key) in pendientes)
        {
            var nombreArchivo = string.IsNullOrWhiteSpace(a.NombreArchivo) ? "archivo" : a.NombreArchivo.Trim();
            var esDocOficial = nombreArchivo.StartsWith("documento-oficial", StringComparison.OrdinalIgnoreCase);
            var esRespuestaAuto = a.RespuestaId == null && a.Compartido && (a.Texto ?? "").StartsWith("Respuesta oficial", StringComparison.OrdinalIgnoreCase);
            // Lo que manda el solicitante desde su link nunca pasa por documento oficial, se llame como se llame el archivo.
            var desdeLink = a.Texto == PqrsdReglas.EnviadoDesdeLink;
            if (desdeLink) esDocOficial = false;
            var oficial = !desdeLink && (a.RespuestaId != null || esDocOficial || esRespuestaAuto
                || (a.Compartido && nombreArchivo.StartsWith("respuesta-", StringComparison.OrdinalIgnoreCase)));
            // Del solicitante: sin usuario (formulario publico / correo), su propio usuario, o los iniciales de la radicacion.
            var delSolicitante = a.SubidoPorUsuarioId == Guid.Empty || usuariosRadicador.Contains(a.SubidoPorUsuarioId)
                || a.CreatedAt <= pqr.CreatedAt.AddMinutes(2);
            var destino = oficial ? Carpeta(RolVistaFolder.Lectura)
                : delSolicitante ? Carpeta(RolVistaFolder.Escritura)
                : a.Compartido ? Carpeta(RolVistaFolder.Lectura)   // el staff lo compartio con el solicitante: que lo siga viendo
                : Carpeta(RolVistaFolder.Interna);
            var nombreDoc = esDocOficial ? "Documento oficial de respuesta"
                : esRespuestaAuto ? "Respuesta oficial"
                : Path.GetFileNameWithoutExtension(nombreArchivo);
            if (string.IsNullOrWhiteSpace(nombreDoc)) nombreDoc = nombreArchivo;
            await _folders.RegistrarDocumentoExistenteAsync(destino, new RegistrarDocumentoExistenteRequest(
                nombreDoc, key!, nombreArchivo, string.IsNullOrWhiteSpace(a.TipoMime) ? "application/octet-stream" : a.TipoMime, a.TamanioBytes,
                a.SubidoPorUsuarioId == Guid.Empty ? null : a.SubidoPorUsuarioId,
                a.SubidoPorUsuarioId == Guid.Empty ? (radicador ?? "Solicitante") : null,
                a.CreatedAt, "Adjunto del PQR " + pqr.NumeroRadicado), ct);
            n++;
        }
        return n;
    }

    /// <summary>
    /// Llave del blob a partir de lo guardado en el adjunto (URL relativa "/uploads/{key}?v=" del almacenamiento local,
    /// o URL publica de R2 "{base}/{key}"). Todas las llaves de PROPIA empiezan por "tenants/". Null si no es un blob
    /// propio (ej. "/pendiente/..." o una URL externa).
    /// </summary>
    public static string? KeyDeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var v = url.Trim();
        if (Uri.TryCreate(v, UriKind.Absolute, out var abs) && (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps)) v = abs.AbsolutePath;
        var q = v.IndexOf('?');
        if (q >= 0) v = v[..q];
        v = Uri.UnescapeDataString(v);
        // Los adjuntos del Directorio (globales) no llevan "tenants/": directorio/persona/{id}/... o directorio/empresa/{id}/...
        foreach (var prefijo in new[] { "tenants/", "directorio/persona/", "directorio/empresa/" })
        {
            var i = v.IndexOf(prefijo, StringComparison.Ordinal);
            if (i >= 0) return v[i..];
        }
        return null;
    }
}
