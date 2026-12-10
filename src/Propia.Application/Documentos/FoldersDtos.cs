using Propia.Domain.Enums;

namespace Propia.Application.Documentos;

// ===========================================================================
// Vista "Folders" (v2) del modulo 2.15. DTOs.
// ===========================================================================

/// <summary>Metadato (definicion) de un folder o documento.</summary>
public record FolderCampoDto(
    Guid Id, Guid? FolderId, Guid? DocumentoId, string Label, TipoCampoTablero Tipo,
    string? Opciones, string? Descripcion, bool Obligatorio, int Orden, int? Decimales,
    /// <summary>Nombre del folder del que se hereda (null = propio del documento o del folder consultado).</summary>
    string? HeredadoDe = null);

public record FolderCampoValorDto(Guid DefinicionId, string Label, TipoCampoTablero Tipo, string? Valor);

public record FolderNodoDto(
    Guid Id, Guid? ParentId, string Nombre, string? Codigo, string? Descripcion, int Orden,
    int Documentos, int Archivados, int Subfolders,
    IReadOnlyList<FolderCampoDto> Campos,
    IReadOnlyList<FolderNodoDto> Hijos,
    string? Radicado = null,
    /// <summary>Expediente por origen: modulo del que nace, si es la carpeta del registro y permiso del solicitante.</summary>
    string? Sistema = null, bool EsExpedienteRaiz = false, RolVistaFolder? RolVista = null,
    /// <summary>Ola 3: la carpeta tiene reglas propias de acceso del equipo interno (rol o usuario).</summary>
    bool TieneReglasInternas = false);

/// <summary>Tarjeta de la vista Folders (folders raiz con totales recursivos).</summary>
public record FolderTarjetaDto(
    Guid Id, string Nombre, string? Codigo, string? Descripcion,
    int Subfolders, int Total, int Cargados, int PendientesObligatorios, DateTimeOffset? UltimaCarga,
    string? Radicado = null,
    /// <summary>Modulo cuyos expedientes nacen en esta carpeta raiz (null = ninguno) y permiso propio del solicitante.</summary>
    string? Sistema = null, RolVistaFolder? RolVista = null, bool TieneReglasInternas = false);

public record FolderRutaDto(Guid Id, string Nombre);

/// <summary>Fila de la lista plana de folders. Ruta = "Raiz / Sub / Folder".</summary>
public record FolderListaDto(Guid Id, string Nombre, string? Codigo, Guid? ParentId, string Ruta, int Nivel);

public record FolderDocumentoDto(
    Guid Id, Guid FolderId, string Nombre, bool Obligatorio, bool Archivado, bool Cargado,
    string? ArchivoNombre, string? ArchivoMime, long ArchivoTamano, int NumeroVersiones,
    DateTimeOffset? UltimaVersionAt,
    IReadOnlyList<FolderCampoDto> CamposPropios,
    IReadOnlyList<FolderCampoValorDto> Valores,
    /// <summary>Quien subio la version actual (usuario resuelto a su nombre, o el nombre externo guardado).</summary>
    string? SubidoPorNombre = null,
    /// <summary>Modo PLANO: permiso efectivo del solicitante de la carpeta donde esta (columna ACCESO), su ubicacion
    /// relativa al expediente y lo que el usuario actual puede hacer en esa carpeta. Null en el modo carpetas.</summary>
    RolVistaFolder? Acceso = null, string? Ubicacion = null, AccesoFolderDto? MiAccesoCarpeta = null,
    /// <summary>Quien CREO el documento (subio la version 1). Columna "Creado por" del explorador.</summary>
    string? CreadoPorNombre = null);

public record FolderDetalleDto(
    Guid Id, Guid? ParentId, string Nombre, string? Codigo, string? Descripcion,
    IReadOnlyList<FolderRutaDto> Ruta,
    IReadOnlyList<FolderRutaDto> Subfolders,
    IReadOnlyList<FolderCampoDto> CamposPropios,
    IReadOnlyList<FolderCampoDto> CamposHeredados,
    IReadOnlyList<FolderDocumentoDto> Documentos,
    IReadOnlyList<FolderDocumentoDto> Archivados,
    string? Radicado = null,
    /// <summary>Permiso del solicitante sobre este folder y si esta dentro de un expediente por origen (su cadena
    /// incluye una carpeta EsExpedienteRaiz). ExpedienteRaizId = esa carpeta.</summary>
    RolVistaFolder? RolVista = null, bool EnExpediente = false, Guid? ExpedienteRaizId = null,
    /// <summary>Permiso efectivo del solicitante: el propio o el heredado del ancestro mas cercano que lo fije.</summary>
    RolVistaFolder? RolVistaEfectiva = null,
    /// <summary>Ola 3: lo que el usuario ACTUAL puede hacer en este folder (reglas del equipo interno o matriz).</summary>
    AccesoFolderDto? MiAcceso = null,
    /// <summary>Modo PLANO: carpetas (este folder y sus descendientes visibles) donde se puede dejar un archivo nuevo,
    /// con su ACCESO. Null en el modo carpetas.</summary>
    IReadOnlyList<FolderDestinoPlanoDto>? Destinos = null);

/// <summary>Carpeta destino de una carga en el modo PLANO: se elige por su ACCESO (no se navega el arbol).</summary>
public record FolderDestinoPlanoDto(Guid Id, string Nombre, RolVistaFolder? Acceso, bool PuedeSubir);

/// <summary>Vista de Documentos de la copropiedad activa (la fija el Super Admin).</summary>
public record ModeloExpedienteDto(ModeloExpediente Modelo)
{
    public bool Plano => Modelo == ModeloExpediente.Plano;
}

/// <summary>
/// Fila del "Archivo central": un documento CON archivo de cualquier folder/expediente que el usuario puede ver.
/// Ruta = "Raiz / Sub / Folder"; Expediente = carpeta del registro (EsExpedienteRaiz) o el folder raiz;
/// Radicado = el mas cercano de la cadena; Modulo = sistema del ancestro que lo fija (null = folder libre).
/// </summary>
public record ArchivoCentralFilaDto(
    Guid Id, Guid FolderId, string Nombre, string? ArchivoNombre, string? ArchivoMime, long ArchivoTamano,
    int NumeroVersiones, bool Archivado, string Ruta, string Carpeta, string? Expediente, string? Radicado,
    string? Modulo, string? SubidoPorNombre, DateTimeOffset Fecha,
    /// <summary>Quien CREO el documento (subio la version 1). Columna "Creado por".</summary>
    string? CreadoPorNombre = null);

/// <summary>Radicado que se asignara al proximo folder (vista previa del modal "Nuevo folder").</summary>
public record RadicadoSiguienteDto(string Radicado);

public record FolderVersionDto(
    Guid Id, int Numero, string ArchivoNombre, string ArchivoMime, long ArchivoTamano,
    string? NotasCambio, DateTimeOffset CreadoAt, Guid? SubidoPorUsuarioId);

/// <summary>
/// Vista previa renderizable. Kind: "image"/"pdf" -> DataUri; "text" -> Texto; "html" -> Html; "none" -> solo descarga.
/// </summary>
public record DocumentoPreviewDto(
    string Kind, string Nombre, string Mime,
    string? DataUri = null, string? Html = null, string? Texto = null);

public record FolderZipDto(string NombreArchivo, byte[] Contenido, int Archivos);

// ----- Requests -----
public record CrearFolderRequest(string Nombre, Guid? ParentId = null, string? Descripcion = null);

/// <summary>MERGE: solo se aplican los campos enviados. MoverARaiz=true deja ParentId en null.</summary>
public record ActualizarFolderRequest(
    string? Nombre = null, Guid? ParentId = null, bool MoverARaiz = false,
    string? Descripcion = null, int? Orden = null);

public record CrearDocumentoRequest(string Nombre, bool Obligatorio = false);

public record CampoValorRequest(Guid DefinicionId, string? Valor);

/// <summary>Crea el documento y sube su primera version. Nombre null = nombre del archivo sin extension.</summary>
public record CargarDocumentoRequest(
    string NombreArchivo, string TipoMime, long TamanoBytes, string ContenidoBase64,
    string? Nombre = null, bool Obligatorio = false,
    IReadOnlyList<CampoValorRequest>? Valores = null, string? NotasCambio = null);

/// <summary>Sube una version nueva (o la primera, si el documento era una casilla vacia).</summary>
public record CargarVersionRequest(
    string NombreArchivo, string TipoMime, long TamanoBytes, string ContenidoBase64,
    IReadOnlyList<CampoValorRequest>? Valores = null, string? NotasCambio = null);

/// <summary>MERGE. FolderId mueve el documento a otro folder.</summary>
public record ActualizarDocumentoRequest(string? Nombre = null, bool? Obligatorio = null, Guid? FolderId = null);

/// <summary>MERGE de valores. ValidarObligatorios: falla si algun obligatorio del esquema efectivo queda vacio.</summary>
public record GuardarValoresRequest(IReadOnlyList<CampoValorRequest> Valores, bool ValidarObligatorios = true);

/// <summary>Exactamente uno de FolderId / DocumentoId.</summary>
public record CrearFolderCampoRequest(
    Guid? FolderId, Guid? DocumentoId, string Label, TipoCampoTablero Tipo = TipoCampoTablero.Texto,
    string? Opciones = null, string? Descripcion = null, bool Obligatorio = false, int? Decimales = null);

/// <summary>MERGE.</summary>
public record ActualizarFolderCampoRequest(
    string? Label = null, TipoCampoTablero? Tipo = null, string? Opciones = null, string? Descripcion = null,
    bool? Obligatorio = null, int? Orden = null, int? Decimales = null);

// ----- Expediente por origen (PQRSD) -----

/// <summary>Subcarpeta de un expediente con su permiso para el solicitante y el conteo de documentos activos.</summary>
public record ExpedienteSubcarpetaDto(Guid Id, string Nombre, RolVistaFolder RolVista, int Documentos, int Cargados);

/// <summary>Expediente de un registro (ej. un PQR): su carpeta raiz y el resumen de subcarpetas. Los contadores *Raiz son
/// los documentos puestos directo en la carpeta del expediente (unico lugar cuando el modulo no tiene plantilla).</summary>
public record ExpedienteDto(
    Guid FolderId, string Nombre, string? Codigo, string? Sistema, string? OrigenTipo, Guid? OrigenId,
    IReadOnlyList<ExpedienteSubcarpetaDto> Subcarpetas, int DocumentosRaiz = 0, int CargadosRaiz = 0)
{
    /// <summary>Archivos cargados en todo el expediente (raiz + subcarpetas).</summary>
    public int TotalCargados => CargadosRaiz + Subcarpetas.Sum(x => x.Cargados);
    /// <summary>Documentos (cargados o esperados) en todo el expediente.</summary>
    public int TotalDocumentos => DocumentosRaiz + Subcarpetas.Sum(x => x.Documentos);
}

/// <summary>
/// Registra en un folder un documento cuyo archivo YA existe en el storage (ej. un adjunto de PQR): no se sube ni se
/// copia el blob. Fecha = fecha original de la carga (se conserva en la version 1).
/// </summary>
public record RegistrarDocumentoExistenteRequest(
    string Nombre, string ArchivoKey, string ArchivoNombre, string ArchivoMime, long ArchivoTamano,
    Guid? SubidoPorUsuarioId, string? SubidoPorNombre, DateTimeOffset? Fecha, string? Notas);

/// <summary>Cambia el permiso del solicitante sobre una carpeta (null = sin permiso propio: hereda del padre).</summary>
public record ActualizarRolVistaRequest(RolVistaFolder? RolVista);

// ----- Expedientes por modulo (configuracion de la copropiedad) -----

/// <summary>Subcarpeta de la plantilla del expediente por registro de un modulo.</summary>
public record PlantillaSubcarpetaDto(Guid Id, string Nombre, RolVistaFolder RolVista, int Orden);

/// <summary>
/// Configuracion del expediente por registro de un modulo en la copropiedad: carpeta raiz donde nacen los expedientes
/// (null = se crea sola con el primer registro), cuantos hay y la plantilla de subcarpetas.
/// CreaExpedientes = el modulo ya crea expedientes (hoy solo PQRSD; los demas en la Ola 4).
/// </summary>
public record ExpedienteModuloDto(
    string Sistema, string Nombre, Guid? RaizId, string? RaizNombre, int Expedientes, bool CreaExpedientes,
    IReadOnlyList<PlantillaSubcarpetaDto> Plantilla);

public record CambiarRaizModuloRequest(Guid FolderId);

public record CrearPlantillaSubcarpetaRequest(string Nombre, RolVistaFolder RolVista = RolVistaFolder.Escritura);

/// <summary>MERGE.</summary>
public record ActualizarPlantillaSubcarpetaRequest(string? Nombre = null, RolVistaFolder? RolVista = null);

public record OrdenPlantillaRequest(IReadOnlyList<Guid> Ids);

// ----- Ola 3: permisos del equipo interno por carpeta -----

/// <summary>Lo que el usuario actual puede hacer en un folder.</summary>
public record AccesoFolderDto(bool Ver, bool Subir, bool Editar, bool Eliminar, bool Administrar);

/// <summary>Regla propia del folder: de un rol (RolId) o de un usuario (PersonaId).</summary>
public record FolderPermisoReglaDto(Guid? RolId, Guid? PersonaId, string Nombre, NivelAccesoFolder Nivel);

/// <summary>Regla que el folder hereda de un ancestro (solo lectura en la UI).</summary>
public record FolderPermisoHeredadoDto(Guid FolderId, string FolderNombre, Guid? RolId, Guid? PersonaId, string Nombre, NivelAccesoFolder Nivel);

public record OpcionPermisoDto(Guid Id, string Nombre);

public record FolderPermisosDto(
    Guid FolderId,
    IReadOnlyList<FolderPermisoReglaDto> Propias,
    IReadOnlyList<FolderPermisoHeredadoDto> Heredadas,
    IReadOnlyList<OpcionPermisoDto> Roles,
    IReadOnlyList<OpcionPermisoDto> Usuarios);

public record FolderPermisoReglaRequest(Guid? RolId, Guid? PersonaId, NivelAccesoFolder Nivel);

/// <summary>Reemplaza el conjunto de reglas propias del folder (lista vacia = hereda todo).</summary>
public record GuardarFolderPermisosRequest(IReadOnlyList<FolderPermisoReglaRequest> Reglas);
