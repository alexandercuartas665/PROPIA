using Propia.Domain.Enums;

namespace Propia.Application.UsuariosAccesos;

// ====================== Roles + Permisos ======================

public record RolDto(
    Guid Id, Guid? TenantId, string Nombre, string? Descripcion,
    TipoRol Tipo, CategoriaRol Categoria, bool EsEliminable, bool Activo,
    int CantidadUsuariosActivos,
    string? FacetasSemilla = null, bool SoloDirectorio = false,
    // Auditoria UX M-13/U-02 (2026-11-25): permisos habilitados de un rol PERSONALIZADO (null en roles globales).
    // Las fichas no ofrecen para asignar un rol personalizado con 0 permisos (rol vacio = acceso sin nada).
    int? PermisosHabilitados = null);

public record RolDetalleDto(
    Guid Id, Guid? TenantId, string Nombre, string? Descripcion,
    TipoRol Tipo, CategoriaRol Categoria, bool EsEliminable, bool Activo,
    int CantidadUsuariosActivos,
    IReadOnlyList<PermisoMatrizDto> Permisos,
    string? FacetasSemilla = null, bool SoloDirectorio = false);

public record PermisoMatrizDto(
    string ModuloCodigo, AccionPermiso Accion, bool Habilitado, NivelDato NivelDato);

/// <summary>Lo que puede hacer el usuario actual en la copropiedad activa (GET /api/mis-permisos).
/// EsAdministrador = bypass: puede todo aunque Permisos no lo liste. EsResidente = entra con un rol de residente
/// (categoria PortalResidente): ve sus cosas, no las pantallas de la administracion.</summary>
public record MisPermisosDto(bool EsAdministrador, IReadOnlyList<PermisoMatrizDto> Permisos, bool EsResidente = false)
{
    public bool Puede(string modulo, AccionPermiso accion)
        => EsAdministrador || Permisos.Any(p => p.ModuloCodigo == modulo && p.Accion == accion && p.Habilitado);
}

public record CrearRolRequest(
    string Nombre, string? Descripcion, CategoriaRol Categoria, Guid? CopiarDeRolId);

public record ActualizarRolRequest(
    string Nombre, string? Descripcion, CategoriaRol Categoria, bool Activo,
    string? FacetasSemilla = null, bool SoloDirectorio = false);

public record ActualizarPermisoRequest(
    string ModuloCodigo, AccionPermiso Accion, bool Habilitado, NivelDato NivelDato);

// ====================== Usuarios (vista 2.5) ======================

public record UsuarioListaDto(
    Guid UsuarioTenantId,
    Guid PersonaId, string NombreCompleto, TipoDocumento TipoDocumento, string Documento,
    string? Email, string? Telefono,
    Guid? RolId, string RolNombre,
    EstadoUsuarioTenant Estado,
    DateTimeOffset? UltimoAcceso,
    DateTimeOffset? FechaInvitacion,
    bool TieneCuentaPropia,   // si Persona tiene ApplicationUser asociado
    string? FotoUrl,          // avatar de la Persona (resuelto a URL publica actual)
    bool EnDirectorio,        // si la Persona ya tiene vinculo activo en el Directorio del tenant (2.5.E)
    IReadOnlyList<EtiquetaUsuarioDto> Etiquetas,
    IReadOnlyList<string> GruposGobierno,  // "Consejo", "Comite: X", "Revisor fiscal", "Equipo: Rol"
                                           // 2.5 v2.0 multi-rol/cargo: TODOS los roles asignados (chips) y los cargos (descriptivos).
    IReadOnlyList<RolChipDto> Roles,
    IReadOnlyList<string> Cargos,
    DateTimeOffset? FechaVinculacion,  // activacion, o invitacion si aun pendiente
                                       // 2.5 v2.0 modal "Editar usuario" (datos del sistema): consentimiento de tratamiento de datos de la
                                       // Persona (Directorio 2.4). Solo lectura. Aditivos: default para no romper otras construcciones.
    bool AceptoTratamientoDatos = false,
    DateTimeOffset? FechaAceptacionDatos = null);

/// <summary>Rol como chip (id + nombre) para pintar la selección múltiple en la tabla de Usuarios.</summary>
public record RolChipDto(Guid Id, string Nombre);

/// <summary>Acceso de una persona en el tenant actual: si ya es usuario (y con que roles), para la ficha de
/// Residente. La bandeja de Usuarios oculta los usuarios "solo directorio", por eso se resuelve por persona.</summary>
public record UsuarioPorPersonaDto(Guid UsuarioTenantId, EstadoUsuarioTenant Estado, IReadOnlyList<Guid> RolIds);

public record RegistroDirectorioDto(bool YaEstaba, bool PerfilIncompleto);

public record UsuarioDetalleDto(
    Guid UsuarioTenantId,
    Guid PersonaId, string NombreCompleto, string Documento,
    string? Email, string? Telefono,
    Guid? RolId, string RolNombre,
    EstadoUsuarioTenant Estado,
    DateTimeOffset? UltimoAcceso,
    DateTimeOffset? FechaInvitacion,
    DateTimeOffset? FechaActivacion,
    DateTimeOffset? FechaRevocacion,
    string? MotivoRevocacion,
    bool TieneCuentaPropia,
    IReadOnlyList<UsuarioSesionDto> SesionesActivas,
    IReadOnlyList<AuthMetodoDto> MetodosAutenticacion);

public record UsuarioSesionDto(
    Guid Id, string? Dispositivo, string? IpOrigen,
    TipoAuthMetodo CanalAuth, DateTimeOffset UltimoUsoAt, DateTimeOffset ExpiraAt);

public record AuthMetodoDto(TipoAuthMetodo Tipo, bool Activo);

public record CambiarRolUsuarioRequest(Guid RolId);

// 2.5 v2.0 multi-rol/cargo: reemplazan el conjunto completo de roles/cargos de un usuario.
public record ActualizarRolesUsuarioRequest(IReadOnlyList<Guid> RolIds);
public record ActualizarCargosUsuarioRequest(IReadOnlyList<string> Cargos);
// 2.5 v2.0 modal "Editar usuario": el celular (WhatsApp) es el unico dato de identidad editable aqui.
// Vive en Persona.Telefono (Directorio); este request lo actualiza resolviendo la Persona desde el UsuarioTenant.
public record ActualizarTelefonoUsuarioRequest(string? Telefono);

// 2.5 v2.0 alta: crea el UsuarioTenant en "Invitacion pendiente" con TODOS sus roles/cargos (la persona
// ya existe en el Directorio; la invitacion/envio la dispara el flujo de invitacion aparte).
public record CrearUsuarioAltaRequest(Guid PersonaId, IReadOnlyList<Guid> RolIds, IReadOnlyList<string> Cargos);

public record RevocarAccesoRequest(string? Motivo);

// ====================== Etiquetas de usuario (2.5) ======================

public record EtiquetaUsuarioDto(Guid Id, string Nombre, string? Color, bool Activo);

public record CrearEtiquetaUsuarioRequest(string Nombre, string? Color);

public record ActualizarEtiquetaUsuarioRequest(string Nombre, string? Color, bool Activo);

// ====================== Invitaciones ======================

public record InvitacionDto(
    Guid Id, Guid PersonaId, string PersonaNombre, string PersonaDocumento,
    Guid RolId, string RolNombre,
    // S-02b: Token/LinkAceptacion pueden venir null cuando el destinatario es miembro de otro tenant
    // (no se expone el link al invitador; el token viaja solo al destinatario por correo/WhatsApp).
    string? Token, EstadoInvitacion Estado,
    DateTimeOffset ExpiraAt, CanalEnvioInvitacion CanalEnvio,
    string? LinkAceptacion,
    // Resultado del envio al destinatario (correo / WhatsApp) en el alta o reenvio; null en listados.
    EnvioCanalesDto? Envio = null);

public record CrearInvitacionRequest(
    Guid PersonaId, Guid RolId, CanalEnvioInvitacion Canal);

// Invitar a un externo (por email) a colaborar en un tablero de Tareas.
// Si la persona no existe en el Directorio se crea al vuelo con documento placeholder.
public record InvitarExternoTableroRequest(
    string Email, string Nombre, Guid RolId, Guid TableroId);

// Datos para vista publica de aceptar invitacion (sin auth)
public record InvitacionPublicaDto(
    string CopropiedadNombre,
    string PersonaNombre,
    string PersonaEmail,
    string RolNombre,
    bool EstaPendiente,
    bool ExpiroToken);

public record AceptarInvitacionRequest(
    string Token, string Password, string ConfirmPassword);

public record AceptarInvitacionResponse(
    bool Aceptada, string Email, string? AccessToken,
    Guid TenantId, string CopropiedadNombre, string Mensaje);

// ====================== Auditoria ======================

public record AuditoriaEntradaDto(
    Guid Id, DateTimeOffset CreatedAt,
    TipoEventoAuditoria TipoEvento,
    Guid? ActorUsuarioId, string? ActorNombre,
    Guid? EntidadAfectadaId,
    string? IpOrigen, string? Dispositivo,
    string? Detalle);
