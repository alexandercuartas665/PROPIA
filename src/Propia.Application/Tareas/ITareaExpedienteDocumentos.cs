using Propia.Application.Documentos;

namespace Propia.Application.Tareas;

/// <summary>
/// Puente Tareas -> Documentos: la pestana Documentos de una tarea muestra su EXPEDIENTE en el modulo de Documentos.
/// Reglas (decision de Alex 2026-12-01): una subtarea usa el expediente de su tarea raiz; una tarea nacida dentro de
/// un PQR usa el expediente de ese PQR (sus archivos van a la carpeta interna); el resto tiene su propio expediente
/// dentro de la raiz "Tareas". Los adjuntos de la tarea (tarea_adjuntos) se REFLEJAN apuntando al mismo archivo.
/// </summary>
public interface ITareaExpedienteDocumentos
{
    /// <summary>Expediente de la tarea (lo crea si falta) con sus adjuntos ya reflejados. Null si la tarea no existe.</summary>
    Task<ExpedienteDto?> AsegurarAsync(Guid tareaId, CancellationToken ct);

    /// <summary>Refleja en el expediente los adjuntos que aun no esten (idempotente por llave del archivo).</summary>
    Task<int> SincronizarAsync(Guid tareaId, CancellationToken ct);
}
