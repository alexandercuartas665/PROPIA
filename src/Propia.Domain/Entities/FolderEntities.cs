using Propia.Domain.Common;
using Propia.Domain.Enums;

namespace Propia.Domain.Entities;

// ===========================================================================
// Modulo 2.15 Documentos - vista "Folders" (evolucion v2 de Expedientes/TRD).
// Modelo comun para el usuario: FOLDERS (arbol de profundidad arbitraria) que contienen
// subfolders y DOCUMENTOS. Folder y documento son entidades con METADATOS tipados propios
// (patron <X>CampoDefinicion + <X>CampoValor; el documento hereda los campos de su cadena de
// folders). Los archivos viven en IBlobStorage con versiones inmutables. Un documento NUNCA se
// borra una vez tiene archivo: se ARCHIVA (restaurable).
// Reemplaza a SerieDocumental/SubserieDocumental/Expediente/* (migracion AddFoldersDocumentos
// copia los datos conservando los Ids, por eso ContratoExpediente/Poliza.ExpedienteId siguen
// apuntando al folder con el mismo Id).
// Independiente del "Archivo central" (DocumentoCategoria/Carpeta/Documento).
// ===========================================================================

/// <summary>Folder de documentos de la copropiedad. ParentId null = folder raiz.</summary>
public class Folder : TenantEntity
{
    public Guid? ParentId { get; set; }
    public Folder? Parent { get; set; }

    public string Nombre { get; set; } = null!;

    /// <summary>Codigo corto opcional (ej. ACT-001). Se conserva el de los expedientes migrados.</summary>
    public string? Codigo { get; set; }

    /// <summary>
    /// Radicado del expediente: consecutivo ANUAL por copropiedad RAD-AAAA-NNNN. Lo asigna el sistema al crear el
    /// folder (a cualquier nivel) y no se edita. Unico por copropiedad.
    /// </summary>
    public string? Radicado { get; set; }

    public string? Descripcion { get; set; }

    /// <summary>Orden entre hermanos.</summary>
    public int Orden { get; set; }

    // ----- Expediente por origen (PQRSD; luego Tareas). Null en los folders generales. -----

    /// <summary>Modulo del que nace el folder ("pqrsd", luego "tarea"). Null = folder general de la copropiedad.</summary>
    public string? Sistema { get; set; }

    /// <summary>Carpeta-contenedor del expediente de UN registro (ej. un PQR). Sus hijos salen de la plantilla del sistema.</summary>
    public bool EsExpedienteRaiz { get; set; }

    /// <summary>Tipo del registro dueno del expediente (ej. "Pqrsd"). Unico junto con OrigenId por copropiedad.</summary>
    public string? OrigenTipo { get; set; }

    /// <summary>Id del registro dueno del expediente (ej. el Id del PqrsdExpediente).</summary>
    public Guid? OrigenId { get; set; }

    /// <summary>Permiso del SOLICITANTE sobre esta carpeta (no afecta al staff). Null = Escritura.</summary>
    public RolVistaFolder? RolVista { get; set; }

    /// <summary>Carpeta del modelo de directorio (Super Admin) de la que salio. Null = creada por la copropiedad.
    /// "Actualizar copropiedades" la usa para no duplicar.</summary>
    public Guid? ModeloCarpetaId { get; set; }

    public ICollection<Folder> Hijos { get; set; } = new List<Folder>();
    public ICollection<FolderDocumento> Documentos { get; set; } = new List<FolderDocumento>();
    public ICollection<FolderCampoDefinicion> Campos { get; set; } = new List<FolderCampoDefinicion>();
}

/// <summary>
/// Documento dentro de un folder. Puede existir SIN archivo (casilla esperada / plantilla) y luego
/// cargarse. El archivo actual es la ultima version; el historial vive en <see cref="FolderDocumentoVersion"/>.
/// </summary>
public class FolderDocumento : TenantEntity
{
    public Guid FolderId { get; set; }
    public Folder? Folder { get; set; }

    public string Nombre { get; set; } = null!;
    public int Orden { get; set; }

    /// <summary>Si es obligatorio en el folder (bloquea "folder completo" mientras no se cargue).</summary>
    public bool Obligatorio { get; set; }

    /// <summary>Archivado = oculto de la lista activa, restaurable. Nunca se elimina si tiene archivo.</summary>
    public bool Archivado { get; set; }
    public DateTimeOffset? ArchivadoAt { get; set; }

    /// <summary>Key del blob de la version ACTUAL. Null = sin cargar.</summary>
    public string? ArchivoUrl { get; set; }
    public string? ArchivoNombre { get; set; }
    public string? ArchivoMime { get; set; }
    public long ArchivoTamano { get; set; }

    /// <summary>Numero de versiones cargadas (contador denormalizado). 0 = sin cargar.</summary>
    public int NumeroVersiones { get; set; }

    public Guid? SubidoPorUsuarioId { get; set; }

    public ICollection<FolderDocumentoVersion> Versiones { get; set; } = new List<FolderDocumentoVersion>();
    public ICollection<FolderCampoDefinicion> Campos { get; set; } = new List<FolderCampoDefinicion>();
    public ICollection<FolderDocumentoCampoValor> Valores { get; set; } = new List<FolderDocumentoCampoValor>();
}

/// <summary>Version inmutable del archivo de un documento (RN-13): reemplazar agrega, nunca borra.</summary>
public class FolderDocumentoVersion : TenantEntity
{
    public Guid DocumentoId { get; set; }
    public FolderDocumento? Documento { get; set; }

    public int Numero { get; set; }
    public string ArchivoUrl { get; set; } = null!;
    public string ArchivoNombre { get; set; } = null!;
    public string ArchivoMime { get; set; } = null!;
    public long ArchivoTamano { get; set; }
    public string? HashSha256 { get; set; }
    public string? NotasCambio { get; set; }
    public Guid? SubidoPorUsuarioId { get; set; }

    /// <summary>Nombre de quien subio la version cuando NO es un usuario de la app (ej. el solicitante de un PQR desde
    /// el formulario publico o un correo). Con usuario, el nombre se resuelve al listar.</summary>
    public string? SubidoPorNombre { get; set; }
}

/// <summary>
/// Definicion de un metadato (campo tipado) de un FOLDER o de un DOCUMENTO (exactamente uno de los
/// dos). Los campos del folder aplican a todos los documentos de ese folder y de sus subfolders.
/// La descripcion ademas de ayuda en UI sirve para que una IA ubique el dato dentro del documento.
/// </summary>
public class FolderCampoDefinicion : TenantEntity
{
    public Guid? FolderId { get; set; }
    public Folder? Folder { get; set; }

    public Guid? DocumentoId { get; set; }
    public FolderDocumento? Documento { get; set; }

    public string Label { get; set; } = null!;

    /// <summary>Reutiliza el enum transversal de campos dinamicos (homogeneo con Unidades/Tareas/PQRSD).</summary>
    public TipoCampoTablero Tipo { get; set; } = TipoCampoTablero.Texto;

    /// <summary>Opciones (una por linea) para Seleccion. Null para los demas tipos.</summary>
    public string? Opciones { get; set; }

    public string? Descripcion { get; set; }

    /// <summary>Obligatorio: bloquea el guardado de valores del documento si queda vacio.</summary>
    public bool Obligatorio { get; set; }

    public int Orden { get; set; }

    /// <summary>Decimales para Numero/Moneda/Porcentaje. Null = por defecto del tipo.</summary>
    public int? Decimales { get; set; }
}

/// <summary>Valor de un metadato para un documento concreto (EAV).</summary>
public class FolderDocumentoCampoValor : TenantEntity
{
    public Guid DocumentoId { get; set; }
    public FolderDocumento? Documento { get; set; }

    public Guid DefinicionId { get; set; }
    public FolderCampoDefinicion? Definicion { get; set; }

    public string? Valor { get; set; }
}

/// <summary>
/// Texto extraido del archivo ACTUAL de un documento (indexacion para el chat con IA). Una fila por
/// documento; se recalcula cuando cambia la version. Fuente: "texto" (archivo de texto), "office"
/// (Word/Excel leidos localmente), "ia" (PDF/imagen transcritos por el extractor de IA), "ninguna".
/// </summary>
public class FolderDocumentoTexto : TenantEntity
{
    public Guid DocumentoId { get; set; }
    public FolderDocumento? Documento { get; set; }

    /// <summary>Numero de version del archivo del que se extrajo el texto.</summary>
    public int NumeroVersion { get; set; }
    public string Fuente { get; set; } = "ninguna";
    public string? Texto { get; set; }
    public int Caracteres { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Mensaje del chat "Conversar con los documentos" (explorador de folders). La conversacion es por
/// copropiedad + folder RAIZ + usuario, y persiste entre aperturas del explorador.
/// </summary>
public class FolderChatMensaje : TenantEntity
{
    /// <summary>Folder raiz de la conversacion (el de la tarjeta con la que se abrio el explorador).</summary>
    public Guid FolderId { get; set; }
    public Folder? Folder { get; set; }

    public Guid UsuarioId { get; set; }

    /// <summary>"user" | "assistant".</summary>
    public string Rol { get; set; } = "user";
    public string Texto { get; set; } = null!;

    /// <summary>Folder que estaba seleccionado al preguntar (contexto), si aplica.</summary>
    public Guid? FolderContextoId { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public bool Error { get; set; }
}

/// <summary>
/// Plantilla de subcarpetas del expediente de un sistema (ej. "pqrsd"): al crear el expediente de un registro se
/// materializa una subcarpeta por fila. En datos (por copropiedad, sembrada perezosamente) para que luego se puedan
/// ajustar nombres y permisos sin tocar codigo.
/// </summary>
public class FolderPlantillaSubcarpeta : TenantEntity
{
    public string Sistema { get; set; } = null!;
    public string Nombre { get; set; } = null!;
    public RolVistaFolder RolVista { get; set; } = RolVistaFolder.Escritura;
    public int Orden { get; set; }
}

/// <summary>
/// Permiso del EQUIPO INTERNO sobre una carpeta (Ola 3): por ROL (RolId) o excepcion por USUARIO (PersonaId); exactamente
/// uno de los dos. Se hereda a las subcarpetas; la excepcion del usuario gana sobre la regla del rol.
/// </summary>
public class FolderPermiso : TenantEntity
{
    public Guid FolderId { get; set; }
    public Folder? Folder { get; set; }

    /// <summary>Rol de la copropiedad (global o personalizado). Null si la regla es de un usuario.</summary>
    public Guid? RolId { get; set; }

    /// <summary>Persona (usuario de la copropiedad). Null si la regla es de un rol.</summary>
    public Guid? PersonaId { get; set; }

    public NivelAccesoFolder Nivel { get; set; }
}

/// <summary>
/// Enlace publico de un expediente (Ola 5): quien lo tiene entra sin usuario y ve SOLO las carpetas que el solicitante
/// puede ver (Lectura / Escritura, heredado); sube en las de Escritura. Vence (por defecto a los 30 dias) y se puede anular.
/// El token es aleatorio (no un Guid) y se guarda para poder volver a copiar el enlace.
/// </summary>
public class ExpedienteEnlace : TenantEntity
{
    /// <summary>Carpeta del expediente del registro (la que tiene OrigenTipo + OrigenId).</summary>
    public Guid FolderId { get; set; }
    public Folder? Folder { get; set; }

    public string Token { get; set; } = null!;

    /// <summary>Null = sin vencimiento.</summary>
    public DateTimeOffset? VenceAt { get; set; }
    public DateTimeOffset? AnuladoAt { get; set; }

    public int Accesos { get; set; }
    public DateTimeOffset? UltimoAccesoAt { get; set; }
    public int ArchivosRecibidos { get; set; }
}
