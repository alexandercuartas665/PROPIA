namespace Propia.Application.Tareas;

/// <summary>
/// Seguridad de tableros (plan del cliente 2026-11-16, ola 2b; decisiones de Alex 2026-12-07):
///  - El Administrador (rol activo) ve todo.
///  - El tablero GENERAL lo ve todo el equipo (es la bandeja de los modulos).
///  - Un tablero de proyecto lo ven SOLO sus miembros (TableroUsuario); sin miembros, solo el Administrador.
///  - Una tarea se ve si su tablero es visible, si no tiene tablero (legacy) o si la persona es su responsable
///    o colaborador (ve ESA tarea, no el tablero).
/// Sin usuario en el request (jobs, procesos internos) no hay filtro. Lo aplica el API de Tareas (filtro + listas);
/// los servicios internos (Mantenimiento, jobs, tablero compartido) no pasan por aqui.
/// </summary>
public interface IAccesoTableros
{
    /// <summary>True si el usuario actual ve todo (Administrador o sin usuario).</summary>
    Task<bool> EsTotalAsync(CancellationToken ct);

    Task<bool> PuedeVerTableroAsync(Guid tableroId, CancellationToken ct);

    Task<bool> PuedeVerTareaAsync(Guid tareaId, CancellationToken ct);

    /// <summary>Ids de tableros que el usuario puede ver (null = todos).</summary>
    Task<IReadOnlySet<Guid>?> TablerosVisiblesAsync(CancellationToken ct);

    /// <summary>De los ids dados, los de tareas que el usuario puede ver.</summary>
    Task<IReadOnlySet<Guid>> TareasVisiblesAsync(IReadOnlyCollection<Guid> tareaIds, CancellationToken ct);
}
