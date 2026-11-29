namespace Propia.Application.Documentos;

/// <summary>
/// Consola A&D: modelos de directorio con los que nacen las copropiedades. Cada cambio de contenido sube la version.
/// "Actualizar copropiedades" agrega a cada copropiedad vigente lo que le falte del modelo (no borra, no renombra,
/// no toca lo que la copropiedad creo o edito). La vista previa corre lo mismo en una transaccion que se revierte.
/// </summary>
public interface IModelosDirectorioAdmin
{
    Task<IReadOnlyList<ModeloDirectorioResumenDto>> ListarAsync(CancellationToken ct);
    Task<ModeloDirectorioDto?> ObtenerAsync(Guid id, CancellationToken ct);
    Task<ModeloDirectorioDto> CrearAsync(GuardarModeloRequest req, CancellationToken ct);
    Task<bool> ActualizarAsync(Guid id, GuardarModeloRequest req, CancellationToken ct);
    Task<bool> MarcarPorDefectoAsync(Guid id, CancellationToken ct);
    /// <summary>No se puede eliminar el modelo por defecto.</summary>
    Task<bool> EliminarAsync(Guid id, CancellationToken ct);

    Task<ModeloCarpetaDto> CrearCarpetaAsync(Guid modeloId, CrearModeloCarpetaRequest req, CancellationToken ct);
    Task<bool> ActualizarCarpetaAsync(Guid carpetaId, ActualizarModeloCarpetaRequest req, CancellationToken ct);
    /// <summary>Elimina la carpeta y sus hijas. No toca las copias ya creadas en las copropiedades.</summary>
    Task<bool> EliminarCarpetaAsync(Guid carpetaId, CancellationToken ct);
    /// <summary>dir = -1 (subir) o +1 (bajar) entre hermanas.</summary>
    Task<bool> MoverCarpetaAsync(Guid carpetaId, int dir, CancellationToken ct);

    Task<ModeloCampoDto> CrearCampoAsync(Guid carpetaId, GuardarModeloCampoRequest req, CancellationToken ct);
    Task<bool> ActualizarCampoAsync(Guid campoId, GuardarModeloCampoRequest req, CancellationToken ct);
    Task<bool> EliminarCampoAsync(Guid campoId, CancellationToken ct);

    Task<ModeloDocumentoDto> CrearDocumentoAsync(Guid carpetaId, GuardarModeloDocumentoRequest req, CancellationToken ct);
    Task<bool> ActualizarDocumentoAsync(Guid documentoId, GuardarModeloDocumentoRequest req, CancellationToken ct);
    Task<bool> EliminarDocumentoAsync(Guid documentoId, CancellationToken ct);

    /// <summary>Aplica el modelo a todas las copropiedades vigentes. simular=true: solo calcula (se revierte).</summary>
    Task<ModeloPropagacionDto?> ActualizarCopropiedadesAsync(Guid modeloId, bool simular, Guid actorId, string actorEmail, string? ip, CancellationToken ct);
}
