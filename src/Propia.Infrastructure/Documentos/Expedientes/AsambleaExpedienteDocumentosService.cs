using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Documentos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;

namespace Propia.Infrastructure.Documentos.Expedientes;

/// <summary>
/// Ver <see cref="IAsambleaExpedienteDocumentos"/>. Refleja sesion_documentos y los poderes con archivo, cada uno en su
/// subcarpeta (convocatoria, acta firmada, poderes). Las grabaciones NO se reflejan: son videos que guarda el proveedor
/// de la sala en su propio almacenamiento; la ficha las enlaza aparte.
/// </summary>
public sealed class AsambleaExpedienteDocumentosService : RegistroExpedienteDocumentosBase, IAsambleaExpedienteDocumentos
{
    public AsambleaExpedienteDocumentosService(PropiaDbContext db, IFoldersService folders, IBlobStorage storage) : base(db, folders, storage) { }

    protected override string Sistema => ExpedienteReglas.SistemaAsamblea;
    protected override string OrigenTipo => ExpedienteReglas.OrigenAsamblea;

    protected override async Task<(string Nombre, string? Codigo, string Etiqueta)?> DatosAsync(Guid id, CancellationToken ct)
    {
        var s = await Db.Sesiones.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Titulo, x.FechaSesion }).FirstOrDefaultAsync(ct);
        if (s is null) return null;
        // La fecha al inicio ordena las asambleas y distingue las que repiten titulo (hora de Colombia).
        var fecha = s.FechaSesion.ToOffset(TimeSpan.FromHours(-5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (nombre, _) = NombreYCodigo(fecha, s.Titulo, "Asamblea");
        return (nombre, null, "de la asamblea " + nombre);
    }

    protected override async Task<List<ArchivoAReflejar>> AdjuntosAsync(Guid id, CancellationToken ct)
    {
        var docs = await Db.SesionDocumentos.AsNoTracking().Where(d => d.SesionId == id && d.Tipo != TipoDocumentoSesion.Grabacion)
            .Select(d => new { d.UrlStorage, d.Nombre, d.TipoArchivo, d.TamanioBytes, d.SubidoPorUsuarioId, d.CreatedAt, d.Tipo }).ToListAsync(ct);
        var lista = docs.Select(d => new ArchivoAReflejar(d.UrlStorage, d.Nombre, d.TipoArchivo, d.TamanioBytes,
            d.SubidoPorUsuarioId == Guid.Empty ? null : d.SubidoPorUsuarioId, d.CreatedAt)
        {
            Carpeta = d.Tipo switch
            {
                TipoDocumentoSesion.Acta => ExpedienteReglas.AsambleaActa,
                TipoDocumentoSesion.Poder => ExpedienteReglas.AsambleaPoderes,
                _ => ExpedienteReglas.AsambleaConvocatoria   // convocatoria, informes y soportes que la acompanan
            }
        }).ToList();

        var poderes = await Db.SesionPoderes.AsNoTracking().Where(p => p.SesionId == id && p.DocumentoUrl != null)
            .Select(p => new { p.DocumentoUrl, p.CreatedAt, p.CreatedBy }).ToListAsync(ct);
        lista.AddRange(poderes.Select(p => new ArchivoAReflejar(p.DocumentoUrl, null, null, null, p.CreatedBy, p.CreatedAt) { Carpeta = ExpedienteReglas.AsambleaPoderes }));
        return lista;
    }
}
