using Propia.Domain.Common;

namespace Propia.Domain.Entities;

/// <summary>
/// Conversacion guardada con la asistente Paty (Paty Studio, /paty). Es PRIVADA del usuario: solo la ve quien la
/// creo, dentro de la copropiedad donde la creo. Eliminar es logico (EliminadaAt).
/// </summary>
public class PatyConversacion : TenantEntity
{
    public Guid UsuarioId { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public bool Fijada { get; set; }
    /// <summary>Ultimo mensaje. Ordena el historial (fijar o renombrar no la mueven, por eso no se usa UpdatedAt).</summary>
    public DateTimeOffset ActividadAt { get; set; }
    public DateTimeOffset? EliminadaAt { get; set; }
    /// <summary>"preguntar" (solo consulta) | "actuar". Null = actuar.</summary>
    public string? Modo { get; set; }
    /// <summary>JSON: tools del agente que el usuario apago en esta conversacion.</summary>
    public string? ToolsApagadasJson { get; set; }
    /// <summary>Modulo donde se abrio el panel (PatyModulos.Clave). Null = general: se creo en /paty.</summary>
    public string? Modulo { get; set; }

    public ICollection<PatyMensaje> Mensajes { get; set; } = new List<PatyMensaje>();
}

/// <summary>Mensaje de una conversacion con Paty (del usuario o de la asistente).</summary>
public class PatyMensaje : TenantEntity
{
    public Guid ConversacionId { get; set; }
    public PatyConversacion? Conversacion { get; set; }

    /// <summary>Posicion en la conversacion (la pregunta y la respuesta pueden compartir CreatedAt).</summary>
    public int Orden { get; set; }
    /// <summary>"user" | "assistant" (los roles del modelo).</summary>
    public string Rol { get; set; } = "user";
    public string Contenido { get; set; } = string.Empty;
    /// <summary>JSON: nombres de las tools MCP que uso la respuesta.</summary>
    public string? HerramientasJson { get; set; }
    /// <summary>JSON: tools propuestas en dry-run y su estado (pendiente / confirmada / cancelada / ignorada).
    /// En un mensaje del usuario, estado "boton" = lo escribio un boton (Crear, Confirmar, Cancelar).</summary>
    public string? PropuestaJson { get; set; }
    public int? DuracionMs { get; set; }
    /// <summary>La respuesta fallo o se detuvo: se muestra, pero no se le envia al modelo como historial.</summary>
    public bool EsError { get; set; }
    /// <summary>Documento (y version) que creo esta respuesta.</summary>
    public Guid? DocumentoId { get; set; }
    public int? DocumentoVersion { get; set; }
    /// <summary>Widget (y version) que creo esta respuesta.</summary>
    public Guid? WidgetId { get; set; }
    public int? WidgetVersion { get; set; }
    /// <summary>Borrador de integracion que armo esta respuesta.</summary>
    public Guid? IntegracionId { get; set; }
}

/// <summary>Algo que Paty recuerda de un usuario entre conversaciones (lo agrega y lo olvida el propio usuario).</summary>
public class PatyMemoria : TenantEntity
{
    public Guid UsuarioId { get; set; }
    public string Texto { get; set; } = string.Empty;
}

/// <summary>Documento que el usuario le dio a leer a Paty en una conversacion. De un archivo subido se guarda SOLO el
/// texto extraido, no el archivo; de uno de Expedientes, solo la referencia (se lee con los permisos de cada momento).</summary>
public class PatyAdjunto : TenantEntity
{
    public Guid ConversacionId { get; set; }
    public PatyConversacion? Conversacion { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public Guid? FolderDocumentoId { get; set; }
    public string? Texto { get; set; }
    public int Caracteres { get; set; }
    /// <summary>JSON de PatyTabla: las filas de un Excel o CSV. Lo leen las tools archivo_*; al modelo solo va Texto (la forma y una muestra).</summary>
    public string? DatosJson { get; set; }
    /// <summary>Filas de datos (null = no es una tabla).</summary>
    public int? Filas { get; set; }
    /// <summary>Key del archivo original (PDF, JPG o PNG), para adjuntarlo tal cual a un comunicado. Null = solo se guardo el texto.</summary>
    public string? ArchivoKey { get; set; }
    public string? ArchivoMime { get; set; }
    public long? ArchivoBytes { get; set; }
}

/// <summary>Documento que Paty redacto en una conversacion (comunicado, cartas de cobro, informe...).</summary>
public class PatyDocumento : TenantEntity
{
    public Guid ConversacionId { get; set; }
    public PatyConversacion? Conversacion { get; set; }
    /// <summary>PatyDocumentoTipo: Comunicado | CartaCobro | Informe | Otro.</summary>
    public string Tipo { get; set; } = "Otro";
    public string Titulo { get; set; } = string.Empty;
    /// <summary>Version con la que ya se ejecuto la accion final (borrador de comunicado, PDF en Expedientes).</summary>
    public int? AccionVersion { get; set; }
    public string? AccionTexto { get; set; }
    public string? AccionUrl { get; set; }
}

/// <summary>Version de un documento de Paty. El HTML ya esta saneado (PatyDocumentosService.Sanear).</summary>
public class PatyDocumentoVersion : TenantEntity
{
    public Guid DocumentoId { get; set; }
    public PatyDocumento? Documento { get; set; }
    public int N { get; set; }
    public string Html { get; set; } = string.Empty;
    public string Nota { get; set; } = string.Empty;
    public bool AutorEsUsuario { get; set; }
}

/// <summary>Widget de datos que Paty armo para un usuario: una CONSULTA guardada (tool de lectura + parametros + vista), nunca
/// los datos. Fijado = sale en la tarjeta de Paty del Inicio, y sigue ahi aunque se elimine la conversacion.</summary>
public class PatyWidget : TenantEntity
{
    public Guid UsuarioId { get; set; }
    public Guid? ConversacionId { get; set; }
    public PatyConversacion? Conversacion { get; set; }
    public string Titulo { get; set; } = string.Empty;
    /// <summary>Tool, parametros y vista de la version actual (las anteriores estan en VersionesJson).</summary>
    public string Tool { get; set; } = string.Empty;
    public string ParametrosJson { get; set; } = "{}";
    public string Vista { get; set; } = string.Empty;
    public int Version { get; set; }
    public string VersionesJson { get; set; } = "[]";
    public bool Fijado { get; set; }
    public int Orden { get; set; }
}
