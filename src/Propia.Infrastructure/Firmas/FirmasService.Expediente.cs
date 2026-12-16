using Microsoft.EntityFrameworkCore;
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
        return sobres.GroupBy(x => x.DocumentoArchivoId!.Value)
            .Select(g => g.OrderByDescending(x => x.CreatedAt).First())
            .Select(s =>
            {
                var r = Resumen(s, personaId);
                return new FirmaDocumentoEstadoDto(s.DocumentoArchivoId!.Value, s.Id, s.Codigo, r.Estado, r.Firmados, r.Total, r.MeToca);
            })
            .ToList();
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
