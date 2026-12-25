using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Propia.Application.Documentos;
using Propia.Application.Firmas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Firmas;

// Ola 3 (2026-12-16): Firmas <-> Documentos/Expedientes.
// - Al sellarse, el PDF firmado se guarda en Documentos: como VERSION NUEVA del documento de origen (si el sobre nacio
//   de un documento), en el expediente del contrato (si se relaciono con un contrato) o en "Documentos generales".
//   Queda enlazado por SolicitudFirma.DocumentoArchivoId (de ahi sale la insignia "Firmado" en Documentos).
// - Si guardarlo falla, el sobre sigue Firmado (el PDF vive en Firmas) y queda la nota en la trazabilidad.
public partial class FirmasService
{
    private readonly IFoldersService? _folders;
    private readonly IContratoExpedienteDocumentos? _expContrato;
    private readonly IServiceProvider? _servicios;

    /// <summary>Ola 4: si el sobre es de un modulo con handler (hoy "acta"), le avisa que quedo sellado y devuelve true
    /// (ese modulo guarda el PDF donde corresponde). Los handlers se resuelven al momento (evita el ciclo de DI con
    /// servicios que a su vez usan IFirmasService). Un fallo queda en la trazabilidad; el sobre sigue Firmado.</summary>
    private async Task<bool> AvisarModuloAsync(SolicitudFirma s, CancellationToken ct)
    {
        if (_servicios is null || s.RelacionadoId is not Guid rid || string.IsNullOrEmpty(s.RelacionadoModulo)) return false;
        var h = _servicios.GetServices<IFirmaSelladaHandler>().FirstOrDefault(x => x.Modulo == s.RelacionadoModulo);
        if (h is null) return false;
        var info = new FirmaSelladaInfo(s.Id, s.Codigo, rid, s.FirmadoKey, s.FirmadoHash, s.SelladoAt ?? DateTimeOffset.UtcNow,
            s.Firmantes.OrderBy(f => f.Orden).Select(f => new FirmanteSelladoInfo(f.Orden, f.Rol, f.PersonaId, f.Nombre, f.Externo,
                f.Metodo, f.FirmadoAt, f.Ip)).ToList());
        try
        {
            await h.AlSellarAsync(info, ct);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Firmas: el modulo {Modulo} no proceso el sobre sellado {Codigo}", s.RelacionadoModulo, s.Codigo);
            foreach (var e in _db.ChangeTracker.Entries().Where(e => e.Entity is not (SolicitudFirma or FirmanteSolicitud or EventoFirma)).ToList())
                e.State = e.State == Microsoft.EntityFrameworkCore.EntityState.Added ? Microsoft.EntityFrameworkCore.EntityState.Detached : Microsoft.EntityFrameworkCore.EntityState.Unchanged;
            Evento(s, TipoEventoFirma.Sellado, "Sistema", "El documento qued\u00f3 firmado, pero no se pudo actualizar el registro relacionado: revisa el m\u00f3dulo de origen.", null);
            await _db.SaveChangesAsync(ct);
        }
        return true;
    }

    private async Task ArchivarFirmadoAsync(SolicitudFirma s, CancellationToken ct)
    {
        if (_folders is null || string.IsNullOrEmpty(s.FirmadoKey)) return;
        string detalle;
        try
        {
            var bytes = await _storage.DownloadAsync(s.FirmadoKey, ct) ?? throw new InvalidOperationException("No se encontr\u00f3 el PDF firmado.");
            var b64 = Convert.ToBase64String(bytes);
            var archivo = NombreArchivoSeguro($"{s.Codigo} {s.Titulo} (firmado).pdf");
            var notas = $"Versi\u00f3n firmada desde Firmas ({s.Codigo}).";

            if (s.DocumentoArchivoId is Guid docId && await _db.FolderDocumentos.AnyAsync(d => d.Id == docId, ct))
            {
                await _folders.CargarVersionAsync(docId, new CargarVersionRequest(archivo, "application/pdf", bytes.LongLength, b64, null, notas), ct);
                detalle = "El PDF firmado qued\u00f3 como versi\u00f3n nueva del documento en Documentos.";
            }
            else
            {
                Guid carpeta;
                if (s.RelacionadoModulo == "contrato" && s.RelacionadoId is Guid cid && _expContrato is not null
                    && await _expContrato.AsegurarAsync(cid, ct) is { } exp)
                {
                    carpeta = exp.Subcarpetas.FirstOrDefault(x => x.Nombre.Contains("firmad", StringComparison.OrdinalIgnoreCase))?.Id
                        ?? exp.Subcarpetas.FirstOrDefault()?.Id ?? exp.FolderId;
                    detalle = "El PDF firmado qued\u00f3 en el expediente del contrato.";
                }
                else
                {
                    carpeta = await _folders.DestinoGeneralAsync(ct);
                    detalle = "El PDF firmado qued\u00f3 en Documentos generales.";
                }
                var dto = await _folders.CargarDocumentoAsync(carpeta, new CargarDocumentoRequest(archivo, "application/pdf", bytes.LongLength, b64,
                    Nombre: $"{s.Titulo} (firmado)", NotasCambio: notas), ct);
                s.DocumentoArchivoId = dto.Id;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Firmas: no se pudo guardar el PDF firmado del sobre {Sobre} en Documentos", s.Id);
            foreach (var e in _db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged && e.Entity is not SolicitudFirma && e.Entity is not EventoFirma).ToList())
                e.State = e.State == EntityState.Added ? EntityState.Detached : EntityState.Unchanged;
            detalle = "No se pudo guardar el PDF firmado en Documentos; se descarga desde Firmas.";
        }
        Evento(s, TipoEventoFirma.Sellado, "Sistema", detalle);
        await _db.SaveChangesAsync(ct);
    }

    private static string NombreArchivoSeguro(string nombre)
    {
        var limpio = new string(nombre.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray()).Trim();
        return limpio.Length > 180 ? limpio[..176].TrimEnd() + ".pdf" : limpio;
    }

    public async Task<IReadOnlyList<FirmaDocumentoEstadoDto>> EstadoDocumentosAsync(IReadOnlyList<Guid> documentoIds, Guid personaId, CancellationToken ct)
    {
        var ids = (documentoIds ?? Array.Empty<Guid>()).Distinct().Take(500).ToList();
        if (ids.Count == 0) return Array.Empty<FirmaDocumentoEstadoDto>();
        var sobres = await _db.SolicitudesFirma.AsNoTracking().Include(x => x.Firmantes)
            .Where(x => x.DocumentoArchivoId != null && ids.Contains(x.DocumentoArchivoId.Value)
                && x.Estado != EstadoSolicitudFirma.Borrador && x.Estado != EstadoSolicitudFirma.Cancelada)
            .ToListAsync(ct);
        var porDoc = sobres.GroupBy(x => x.DocumentoArchivoId!.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedAt).First());
        await AgregarActasFirmadasAsync(porDoc, ids, ct);
        return porDoc
            .Select(kv =>
            {
                var r = Resumen(kv.Value, personaId);
                return new FirmaDocumentoEstadoDto(kv.Key, kv.Value.Id, kv.Value.Codigo, r.Estado, r.Firmados, r.Total, r.MeToca);
            })
            .ToList();
    }

    // El acta firmada llega a Documentos por el expediente de la asamblea (copia de sesion_documentos), no por el sobre:
    // no lleva DocumentoArchivoId y salia sin el distintivo "Firmado". Se une por el archivo: documento -> sesion -> acta -> sobre.
    private async Task AgregarActasFirmadasAsync(Dictionary<Guid, SolicitudFirma> porDoc, List<Guid> ids, CancellationToken ct)
    {
        var faltan = ids.Where(i => !porDoc.ContainsKey(i)).ToList();
        if (faltan.Count == 0) return;
        var docs = await _db.FolderDocumentos.AsNoTracking()
            .Where(d => faltan.Contains(d.Id) && d.ArchivoUrl != null && d.ArchivoUrl.Contains("/asambleas/"))
            .Select(d => new { d.Id, d.ArchivoUrl }).ToListAsync(ct);
        if (docs.Count == 0) return;
        var actas = await (from sd in _db.SesionDocumentos.AsNoTracking()
                           join a in _db.Actas.AsNoTracking() on sd.SesionId equals a.SesionId
                           where sd.Tipo == TipoDocumentoSesion.Acta
                           select new { sd.UrlStorage, ActaId = a.Id }).ToListAsync(ct);
        var actaPorArchivo = actas.Where(a => _storage.KeyDe(a.UrlStorage) is not null)
            .GroupBy(a => _storage.KeyDe(a.UrlStorage)!).ToDictionary(g => g.Key, g => g.First().ActaId);
        var actaIds = actaPorArchivo.Values.Distinct().ToList();
        if (actaIds.Count == 0) return;
        var firmados = await _db.SolicitudesFirma.AsNoTracking().Include(x => x.Firmantes)
            .Where(x => x.RelacionadoModulo == Propia.Infrastructure.Asambleas.AsambleaActaService.ModuloFirma && x.RelacionadoId != null && actaIds.Contains(x.RelacionadoId.Value)
                && x.Estado == EstadoSolicitudFirma.Firmada).ToListAsync(ct);
        foreach (var d in docs)
            if (_storage.KeyDe(d.ArchivoUrl) is { } k && actaPorArchivo.TryGetValue(k, out var actaId)
                && firmados.Where(f => f.RelacionadoId == actaId).MaxBy(f => f.SelladoAt) is { } s)
                porDoc[d.Id] = s;
    }

    public async Task<IReadOnlyList<FirmaPdfOrigenDto>> PdfsDeContratoAsync(Guid contratoId, CancellationToken ct)
    {
        var raiz = await _db.Folders.AsNoTracking()
            .Where(f => f.EsExpedienteRaiz && f.OrigenTipo == ExpedienteReglas.OrigenContrato && f.OrigenId == contratoId)
            .Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
        if (raiz is not Guid rid) return Array.Empty<FirmaPdfOrigenDto>();

        // Arbol del expediente (pocas carpetas por registro): BFS sobre ParentId.
        var carpetas = new Dictionary<Guid, string> { [rid] = "" };
        var frontera = new List<Guid> { rid };
        while (frontera.Count > 0)
        {
            var hijos = await _db.Folders.AsNoTracking().Where(f => f.ParentId != null && frontera.Contains(f.ParentId.Value))
                .Select(f => new { f.Id, f.Nombre }).ToListAsync(ct);
            frontera = hijos.Where(h => !carpetas.ContainsKey(h.Id)).Select(h => h.Id).ToList();
            foreach (var h in hijos) carpetas[h.Id] = h.Nombre;
        }
        var cids = carpetas.Keys.ToList();
        var docs = await _db.FolderDocumentos.AsNoTracking()
            .Where(d => cids.Contains(d.FolderId) && !d.Archivado && d.ArchivoUrl != null
                && (d.ArchivoMime == "application/pdf" || d.ArchivoNombre!.ToLower().EndsWith(".pdf")))
            .OrderBy(d => d.Nombre)
            .Select(d => new { d.Id, d.Nombre, d.ArchivoNombre, d.ArchivoTamano, d.FolderId })
            .ToListAsync(ct);
        return docs.Select(d => new FirmaPdfOrigenDto(d.Id, d.Nombre, d.ArchivoNombre ?? d.Nombre, d.ArchivoTamano, carpetas[d.FolderId])).ToList();
    }
}
