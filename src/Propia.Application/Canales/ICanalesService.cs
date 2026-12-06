namespace Propia.Application.Canales;

/// <summary>
/// Modulo Canales (2026-12-05). Solo los miembros ven y escriben en un canal (la membresia la da la persona
/// del usuario, claim persona_id). Crear e invitar se gatean ademas con el permiso CANALES en el controller.
/// Las validaciones de negocio salen como InvalidOperationException (400) y la falta de membresia como
/// UnauthorizedAccessException (403).
/// </summary>
public interface ICanalesService
{
    /// <summary>Canales donde el usuario actual es miembro (no archivados), con no-leidos y ultimo mensaje.</summary>
    Task<IReadOnlyList<CanalResumenDto>> ListarAsync(CancellationToken ct);

    /// <summary>Canal con miembros y mensajes. Null si no existe o el usuario no es miembro.</summary>
    Task<CanalDetalleDto?> ObtenerAsync(Guid canalId, CancellationToken ct);

    /// <summary>Mensajes posteriores a <paramref name="desde"/> (refresco incremental de la conversacion).</summary>
    Task<IReadOnlyList<CanalMensajeDto>?> MensajesDesdeAsync(Guid canalId, DateTimeOffset? desde, CancellationToken ct);

    Task<CanalDetalleDto> CrearAsync(CrearCanalRequest req, CancellationToken ct);

    Task<CanalMensajeDto?> EnviarAsync(Guid canalId, EnviarMensajeCanalRequest req, CancellationToken ct);

    /// <summary>Marca el canal como leido para el usuario actual.</summary>
    Task<bool> MarcarLeidoAsync(Guid canalId, CancellationToken ct);

    /// <summary>Agrega miembros. Externos solo en canales acotados a sus propios registros (regla fija).</summary>
    Task<IReadOnlyList<CanalMiembroDto>?> InvitarAsync(Guid canalId, InvitarCanalRequest req, CancellationToken ct);

    /// <summary>Equipo interno invitable: usuarios activos de la copropiedad con rol administrativo u operativo.</summary>
    Task<IReadOnlyList<CanalCandidatoDto>> CandidatosAsync(CancellationToken ct);
}
