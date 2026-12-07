using Propia.Domain.Enums;

namespace Propia.Application.InfraestructuraIa;

/// <summary>
/// Actividad REAL de un agente de IA de la copropiedad para la columna "Agentes PROPIA" (Canales).
/// Estado: "trabajando" (uso de IA o paso de bitacora en los ultimos minutos), "espera" (encendido, sin
/// actividad reciente) o "apagado" (IsActive = false). Tarea = frase de <see cref="IaOrigen.Etiqueta"/> (null si
/// el origen es desconocido: filas anteriores a la marca de origen);
/// Detalle = ultimo paso de la bitacora (solo agentes de WhatsApp).
/// </summary>
public sealed record AgenteActividadDto(
    Guid Id,
    string Nombre,
    string? Rol,
    AiProvider Proveedor,
    string? Modelo,
    string Estado,
    DateTimeOffset? UltimaActividad,
    string? Tarea,
    string? Detalle,
    int EjecucionesHoy);

/// <summary>Lectura de la actividad de los agentes del tenant activo (query filter + RLS). Solo lectura.</summary>
public interface IAgentesActividadService
{
    Task<IReadOnlyList<AgenteActividadDto>> ListarAsync(CancellationToken ct = default);
}
