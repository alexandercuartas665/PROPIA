using Propia.Domain.Enums;

namespace Propia.Application.UsuariosAccesos;

/// <summary>
/// Servicio del modulo 2.5 Usuarios, Roles y Accesos (spec v1.0).
///
/// Gestiona la bandeja de usuarios de la copropiedad activa (tabs Activos / Pendientes / Inactivos),
/// los flujos de invitacion + aceptacion, el cambio de rol, la revocacion y la consulta de
/// sesiones + metodos de autenticacion. Toda accion administrativa registra en acceso_auditorias.
/// </summary>
public interface IUsuariosService
{
    // --- Bandeja ---
    Task<IReadOnlyList<UsuarioListaDto>> ListarUsuariosAsync(EstadoUsuarioTenant? estado, string? query, CancellationToken ct);
    Task<UsuarioDetalleDto?> GetUsuarioDetalleAsync(Guid usuarioTenantId, CancellationToken ct);

    /// <summary>Acceso de una persona en el tenant actual (usuarioTenantId + roles) o null si no es usuario.
    /// Para la ficha de Residente, que necesita ver/editar roles de usuarios "solo directorio" ocultos en la bandeja.</summary>
    Task<UsuarioPorPersonaDto?> GetPorPersonaAsync(Guid personaId, CancellationToken ct);

    // --- Invitacion (envio + aceptacion publica) ---
    Task<InvitacionDto> InvitarAsync(CrearInvitacionRequest req, CancellationToken ct);
    // Invita a un externo (por email) a un tablero: crea la persona si no existe y envia correo.
    Task<InvitacionDto> InvitarExternoTableroAsync(InvitarExternoTableroRequest req, CancellationToken ct);
    Task<bool> ReenviarInvitacionAsync(Guid invitacionId, CancellationToken ct);
    /// <summary>Regenera el token (72 h) y la ENVIA por su canal. Null = no existe o no esta pendiente/expirada.</summary>
    Task<InvitacionDto?> ReenviarInvitacionConEnvioAsync(Guid invitacionId, CancellationToken ct);
    Task<bool> CancelarInvitacionAsync(Guid invitacionId, CancellationToken ct);

    /// <summary>
    /// Deja la cuenta del usuario lista para entrar con una clave temporal generada por el servidor y la
    /// ENTREGA a la persona (correo y/o WhatsApp). Sin cuenta: la crea y activa el usuario. Con cuenta:
    /// misma regla que <see cref="RestablecerClaveAsync"/> (otra copropiedad o A&amp;D -> solo enlace).
    /// Nunca devuelve la clave. Null = el usuario no es de esta copropiedad.
    /// </summary>
    Task<AccesoEntregadoDto?> ActivarConClaveTemporalAsync(Guid usuarioTenantId, CanalEnvioInvitacion canal, CancellationToken ct);

    /// <summary>Falla (InvalidOperationException) si no hay correo de login o ningun canal entregable para el acceso.</summary>
    Task ValidarEntregaAccesoAsync(string? email, string? telefono, CanalEnvioInvitacion canal, CancellationToken ct);
    Task<IReadOnlyList<InvitacionDto>> ListarPendientesAsync(CancellationToken ct);

    // Publico (sin tenant en JWT - usa token)
    Task<InvitacionPublicaDto?> ConsultarInvitacionAsync(string token, CancellationToken ct);
    Task<AceptarInvitacionResponse> AceptarInvitacionAsync(AceptarInvitacionRequest req, CancellationToken ct);

    // --- Gestion de acceso ---
    Task<bool> CambiarRolAsync(Guid usuarioTenantId, CambiarRolUsuarioRequest req, CancellationToken ct);
    // 2.5 v2.0 multi-rol/cargo: reemplazan el conjunto completo de roles/cargos del usuario.
    Task<bool> ActualizarRolesAsync(Guid usuarioTenantId, ActualizarRolesUsuarioRequest req, CancellationToken ct);
    Task<bool> ActualizarCargosAsync(Guid usuarioTenantId, ActualizarCargosUsuarioRequest req, CancellationToken ct);
    Task<bool> ActualizarTelefonoPersonaAsync(Guid usuarioTenantId, ActualizarTelefonoUsuarioRequest req, CancellationToken ct);
    // 2.5 v2.0 alta: crea el UsuarioTenant en Pendiente con todos sus roles/cargos. Devuelve su id.
    Task<Guid> CrearUsuarioEnAltaAsync(CrearUsuarioAltaRequest req, CancellationToken ct);
    Task<bool> RevocarAccesoAsync(Guid usuarioTenantId, RevocarAccesoRequest req, CancellationToken ct);
    Task<bool> ReactivarUsuarioAsync(Guid usuarioTenantId, CancellationToken ct);

    /// <summary>
    /// Escalada de privilegios (2026-12-20): true si la operacion toca el rol Administrador, es decir, si
    /// <paramref name="rolIds"/> incluye el rol Administrador o si el usuario destino (por
    /// <paramref name="usuarioTenantId"/> o por <paramref name="personaId"/>) ya es Administrador. Solo un
    /// Administrador puede dar o quitar ese rol, o cambiar el acceso de otro Administrador.
    /// </summary>
    Task<bool> InvolucraRolAdministradorAsync(Guid? usuarioTenantId, Guid? personaId, IEnumerable<Guid>? rolIds, CancellationToken ct);

    /// <summary>
    /// El admin de la copropiedad restablece la clave de un usuario activo con cuenta. Si el usuario
    /// tambien esta activo en otra copropiedad o es de la consola A&D, NO se pone clave temporal: se
    /// le envia el enlace al correo (modo "enlace"). Null = el usuario no es de esta copropiedad.
    /// </summary>
    Task<Propia.Application.Auth.RestablecerClaveUsuarioResponse?> RestablecerClaveAsync(
        Guid usuarioTenantId, Propia.Application.Auth.RestablecerClaveUsuarioRequest req,
        Guid actorPersonaId, bool actorEsAdmin, string? baseUrl, CancellationToken ct);

    // --- Auditoria ---
    Task<IReadOnlyList<AuditoriaEntradaDto>> ListarAuditoriaAsync(int limit, CancellationToken ct);

    // --- Etiquetas de usuario (2.5) ---
    Task<IReadOnlyList<EtiquetaUsuarioDto>> ListarEtiquetasAsync(CancellationToken ct);
    Task<EtiquetaUsuarioDto> CrearEtiquetaAsync(CrearEtiquetaUsuarioRequest req, CancellationToken ct);
    Task<bool> ActualizarEtiquetaAsync(Guid etiquetaId, ActualizarEtiquetaUsuarioRequest req, CancellationToken ct);
    Task<bool> EliminarEtiquetaAsync(Guid etiquetaId, CancellationToken ct);
    Task<bool> AsignarEtiquetaAsync(Guid usuarioTenantId, Guid etiquetaId, CancellationToken ct);
    Task<bool> QuitarEtiquetaAsync(Guid usuarioTenantId, Guid etiquetaId, CancellationToken ct);

    // Foto de perfil (2.5.C) -> actualiza Persona.FotoUrl; devuelve la URL publica resuelta o null si no existe el usuario.
    Task<string?> SubirFotoAsync(Guid usuarioTenantId, System.IO.Stream content, string contentType, string ext, CancellationToken ct);

    // Registrar en Directorio (2.5.E) -> crea el vinculo de la Persona con el tenant. null si no existe el usuario.
    Task<RegistroDirectorioDto?> RegistrarEnDirectorioAsync(Guid usuarioTenantId, CancellationToken ct);
}

/// <summary>Servicio de gestion de roles y permisos (configurable por copropiedad).</summary>
public interface IRolesService
{
    Task<IReadOnlyList<RolDto>> ListarRolesAsync(CancellationToken ct);
    Task<RolDetalleDto?> GetRolDetalleAsync(Guid rolId, CancellationToken ct);
    Task<RolDto> CrearRolAsync(CrearRolRequest req, CancellationToken ct);
    Task<bool> ActualizarRolAsync(Guid rolId, ActualizarRolRequest req, CancellationToken ct);
    Task<bool> EliminarRolAsync(Guid rolId, CancellationToken ct);
    Task<bool> ActualizarPermisoAsync(Guid rolId, ActualizarPermisoRequest req, CancellationToken ct);
    Task<bool> ActivarRolExtendidoAsync(Guid rolId, CancellationToken ct);

    /// <summary>
    /// Evaluacion de permisos efectivos para una persona/copropiedad. Usado por modulos para autorizar.
    /// 2.5 v2.0 multi-rol: si <paramref name="rolActivoId"/> viene (claim rol_id de la sesion) y le
    /// pertenece al usuario, los permisos se calculan contra ESE rol; si es null, cae al rol principal.
    /// </summary>
    Task<IReadOnlyList<PermisoMatrizDto>> GetPermisosEfectivosAsync(Guid personaId, CancellationToken ct, Guid? rolActivoId = null);

    /// <summary>
    /// Rol (string) del actor en la copropiedad ACTIVA (tenant del JWT). Devuelve null si no hay
    /// vinculo activo. 2.5 v2.0 multi-rol: con <paramref name="rolActivoId"/> valido devuelve el nombre
    /// de ESE rol (rol activo por sesion); si es null, cae al rol principal del vinculo.
    /// </summary>
    Task<string?> GetRolActorAsync(Guid personaId, CancellationToken ct, Guid? rolActivoId = null);

    /// <summary>Id del rol con el que se autoriza al actor (rol activo valido o el principal). null sin vinculo activo.</summary>
    Task<Guid?> GetRolActivoIdAsync(Guid personaId, CancellationToken ct, Guid? rolActivoId = null);

    /// <summary>
    /// Idempotente: crea los roles base (globales) con su matriz por defecto si no existen y
    /// linkea los usuarios de la copropiedad activa a su rol base por nombre. Habilita que el
    /// Administrador edite la matriz en Usuarios y Accesos > Roles y permisos y que el enforcement use permisos.
    /// </summary>
    Task EnsureRolesBaseAsync(CancellationToken ct);
}
