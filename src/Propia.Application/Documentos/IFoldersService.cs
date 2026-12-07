using Propia.Domain.Enums;

namespace Propia.Application.Documentos;

/// <summary>
/// Vista "Folders" (v2) del modulo 2.15 Documentos. Arbol de folders de profundidad arbitraria,
/// documentos con versiones inmutables y archivado (nunca borrado destructivo con archivo),
/// metadatos tipados por folder (heredados) y por documento. Tenant-scoped (RLS).
/// </summary>
public interface IFoldersService
{
    // ----- Folders -----
    /// <summary>Arbol completo. Siembra folders base si la copropiedad no tiene ninguno.</summary>
    Task<IReadOnlyList<FolderNodoDto>> ArbolAsync(CancellationToken ct);
    /// <summary>Folders raiz con totales recursivos (vista de tarjetas).</summary>
    Task<IReadOnlyList<FolderTarjetaDto>> TarjetasAsync(CancellationToken ct);
    Task<FolderDetalleDto?> GetFolderAsync(Guid id, CancellationToken ct);
    /// <summary>comoSolicitante=true: vista del solicitante (sin carpetas internas; null si el folder es interno).</summary>
    Task<FolderDetalleDto?> GetFolderAsync(Guid id, bool comoSolicitante, CancellationToken ct);
    /// <summary>Subarbol enraizado en raizId (explorador acotado a un expediente), podado para el solicitante si aplica.</summary>
    Task<IReadOnlyList<FolderNodoDto>> ArbolDesdeAsync(Guid raizId, bool comoSolicitante, CancellationToken ct);

    // ----- Expediente por origen (PQRSD; luego Tareas) -----
    /// <summary>
    /// Devuelve (creando si falta, idempotente) el expediente del registro: carpeta raiz del sistema (ej. "PQRSD"),
    /// carpeta del registro y sus subcarpetas segun la plantilla del sistema. No consume radicado RAD.
    /// </summary>
    Task<ExpedienteDto> AsegurarExpedienteAsync(string sistema, string origenTipo, Guid origenId, string nombre, string? codigo, CancellationToken ct);
    Task<ExpedienteDto?> ExpedientePorOrigenAsync(string origenTipo, Guid origenId, CancellationToken ct);
    /// <summary>Documento cuyo archivo ya esta en el storage (no se sube ni se copia). Devuelve el Id del documento.</summary>
    Task<Guid> RegistrarDocumentoExistenteAsync(Guid folderId, RegistrarDocumentoExistenteRequest req, CancellationToken ct);
    /// <summary>Permiso del solicitante sobre una carpeta (null = Escritura).</summary>
    Task<bool> ActualizarRolVistaAsync(Guid folderId, RolVistaFolder? rolVista, CancellationToken ct);

    // ----- Expedientes por modulo (Ola 2): carpeta raiz de cada modulo + plantilla de subcarpetas -----
    Task<IReadOnlyList<ExpedienteModuloDto>> ExpedientesPorModuloAsync(CancellationToken ct);
    /// <summary>Liga una carpeta raiz al modulo (desliga la anterior; los expedientes ya creados no se mueven).</summary>
    Task<bool> CambiarRaizModuloAsync(string sistema, Guid folderId, CancellationToken ct);
    Task<PlantillaSubcarpetaDto> CrearPlantillaSubcarpetaAsync(string sistema, CrearPlantillaSubcarpetaRequest req, CancellationToken ct);
    Task<bool> ActualizarPlantillaSubcarpetaAsync(Guid id, ActualizarPlantillaSubcarpetaRequest req, CancellationToken ct);
    Task<bool> EliminarPlantillaSubcarpetaAsync(Guid id, CancellationToken ct);
    Task ReordenarPlantillaAsync(string sistema, IReadOnlyList<Guid> ids, CancellationToken ct);
    Task<FolderNodoDto> CrearFolderAsync(CrearFolderRequest req, CancellationToken ct);
    /// <summary>Radicado que tomaria el proximo folder (RAD-AAAA-NNNN, consecutivo anual de la copropiedad).</summary>
    Task<RadicadoSiguienteDto> RadicadoSiguienteAsync(CancellationToken ct);
    Task<bool> ActualizarFolderAsync(Guid id, ActualizarFolderRequest req, CancellationToken ct);
    /// <summary>Elimina el folder solo si ni el ni sus subfolders tienen documentos con archivo.</summary>
    Task<bool> EliminarFolderAsync(Guid id, CancellationToken ct);
    /// <summary>ZIP con todos los documentos del folder y sus subfolders (jerarquia como carpetas).</summary>
    Task<FolderZipDto?> DescargarZipAsync(Guid id, CancellationToken ct);

    // ----- Documentos -----
    Task<FolderDocumentoDto?> GetDocumentoAsync(Guid documentoId, CancellationToken ct);
    /// <summary>Casilla esperada sin archivo.</summary>
    Task<FolderDocumentoDto> CrearDocumentoAsync(Guid folderId, CrearDocumentoRequest req, CancellationToken ct);
    /// <summary>Crea el documento y sube la version 1 con sus metadatos.</summary>
    Task<FolderDocumentoDto> CargarDocumentoAsync(Guid folderId, CargarDocumentoRequest req, CancellationToken ct);
    /// <summary>Reemplazar: version nueva; las anteriores se conservan.</summary>
    Task<FolderDocumentoDto?> CargarVersionAsync(Guid documentoId, CargarVersionRequest req, CancellationToken ct);
    Task<bool> ActualizarDocumentoAsync(Guid documentoId, ActualizarDocumentoRequest req, CancellationToken ct);
    /// <summary>Solo casillas sin ninguna version. Con archivo: usar Archivar.</summary>
    Task<bool> EliminarDocumentoAsync(Guid documentoId, CancellationToken ct);
    Task<bool> ArchivarDocumentoAsync(Guid documentoId, CancellationToken ct);
    Task<bool> RestaurarDocumentoAsync(Guid documentoId, CancellationToken ct);
    /// <summary>Copia con metadatos propios y valores; el archivo actual queda como version 1 de la copia.</summary>
    Task<FolderDocumentoDto?> DuplicarDocumentoAsync(Guid documentoId, CancellationToken ct);

    Task<DescargaDocumentoDto?> DescargarDocumentoAsync(Guid documentoId, CancellationToken ct);
    Task<IReadOnlyList<FolderVersionDto>> ListarVersionesAsync(Guid documentoId, CancellationToken ct);
    Task<DescargaDocumentoDto?> DescargarVersionAsync(Guid documentoId, Guid versionId, CancellationToken ct);
    Task<DocumentoPreviewDto?> PreviewDocumentoAsync(Guid documentoId, CancellationToken ct);
    Task<DocumentoPreviewDto?> PreviewVersionAsync(Guid documentoId, Guid versionId, CancellationToken ct);

    /// <summary>Guarda (merge) los valores de metadatos del documento.</summary>
    Task<bool> GuardarValoresAsync(Guid documentoId, GuardarValoresRequest req, CancellationToken ct);

    /// <summary>Lista plana de todos los folders (para selectores de otros modulos: contratos, polizas).</summary>
    Task<IReadOnlyList<FolderListaDto>> ListaAsync(CancellationToken ct);

    /// <summary>Archivo central: todos los documentos con archivo (activos y archivados) de los folders visibles.</summary>
    Task<IReadOnlyList<ArchivoCentralFilaDto>> ArchivoCentralAsync(CancellationToken ct);

    /// <summary>Vista de Documentos de la copropiedad activa (Carpetas | Plano), fijada por el Super Admin.</summary>
    Task<ModeloExpedienteDto> ModeloAsync(CancellationToken ct);

    /// <summary>
    /// Modo PLANO: el folder y TODOS sus descendientes visibles en una sola lista. Cada documento lleva el ACCESO
    /// (permiso del solicitante de su carpeta), su ubicacion y los permisos del usuario en esa carpeta; Destinos =
    /// carpetas donde se puede dejar un archivo nuevo. Mismas podas que GetFolderAsync (solicitante + Ola 3).
    /// </summary>
    Task<FolderDetalleDto?> GetFolderPlanoAsync(Guid id, bool comoSolicitante, CancellationToken ct);

    /// <summary>Modo PLANO: folder raiz "Documentos generales" donde cae lo que se sube desde el Archivo central (se crea si falta).</summary>
    Task<Guid> DestinoGeneralAsync(CancellationToken ct);

    // ----- Metadatos (definiciones) -----
    /// <summary>Esquema efectivo del documento: campos de su cadena de folders + propios.</summary>
    Task<IReadOnlyList<FolderCampoDto>> CamposEfectivosAsync(Guid documentoId, CancellationToken ct);
    /// <summary>Campos PROPIOS de un folder o de un documento (exactamente uno de los dos).</summary>
    Task<IReadOnlyList<FolderCampoDto>> ListarCamposAsync(Guid? folderId, Guid? documentoId, CancellationToken ct);
    Task<FolderCampoDto> CrearCampoAsync(CrearFolderCampoRequest req, CancellationToken ct);
    Task<bool> ActualizarCampoAsync(Guid campoId, ActualizarFolderCampoRequest req, CancellationToken ct);
    Task<bool> EliminarCampoAsync(Guid campoId, CancellationToken ct);
}
