using System.Security.Claims;
using Propia.Application.UsuariosAccesos;

namespace Propia.Api.Authorization;

/// <summary>
/// Si el usuario del request entra como Administrador de la copropiedad activa (rol ACTIVO por sesion, mismo
/// criterio que el bypass de RequierePermisoFilter). Lo usan las acciones de Usuarios que solo un Administrador
/// puede hacer aunque el rol tenga el permiso (dar o quitar el rol Administrador).
/// </summary>
public static class ActorAdministrador
{
    public static async Task<bool> EsAsync(IRolesService roles, ClaimsPrincipal user, CancellationToken ct)
    {
        if (!Guid.TryParse(user.FindFirstValue("persona_id"), out var personaId)) return false;
        var rol = await roles.GetRolActorAsync(personaId, ct, RequiereRolFilter.RolActivo(user));
        return string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase);
    }
}
