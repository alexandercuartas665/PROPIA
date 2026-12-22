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
}
