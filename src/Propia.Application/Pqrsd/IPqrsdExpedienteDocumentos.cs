using Propia.Application.Documentos;

namespace Propia.Application.Pqrsd;

/// <summary>
/// Puente PQRSD -> Documentos: cada PQR tiene su EXPEDIENTE en el modulo de Documentos (carpeta del PQR dentro de la
/// raiz "PQRSD", con las subcarpetas de la plantilla y permiso por carpeta para el solicitante). Este PQR ve solo su
/// expediente.
/// </summary>
public interface IPqrsdExpedienteDocumentos
{
    /// <summary>Expediente del PQR (lo crea si falta). Null si el PQR no existe en la copropiedad activa.</summary>
    Task<ExpedienteDto?> AsegurarAsync(Guid pqrsdId, CancellationToken ct);

    /// <summary>
    /// Refleja en el expediente los adjuntos del PQR que aun no esten (mismo archivo, sin copiar). Idempotente.
    /// Se llama tras crear un adjunto (radicacion, carga, PDF de respuesta) y al abrir el expediente.
    /// </summary>
    Task<int> SincronizarAsync(Guid pqrsdId, CancellationToken ct);
}
