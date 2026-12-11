using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Authorization;

/// <summary>Si el rol con el que esta entrando el usuario es de residente (categoria PortalResidente).</summary>
public static class RolResidente
{
    public static async Task<bool> EsAsync(PropiaDbContext db, IRolesService roles, ClaimsPrincipal user, Guid personaId, CancellationToken ct)
    {
        var rolActivo = RequiereRolFilter.RolActivo(user);
        if (await roles.GetRolActivoIdAsync(personaId, ct, rolActivo) is Guid rolId)
            return await db.RolesCopropiedad.AsNoTracking().AnyAsync(r => r.Id == rolId && r.Categoria == CategoriaRol.PortalResidente, ct);
        var nombre = await roles.GetRolActorAsync(personaId, ct, rolActivo);
        return nombre is not null
            && await db.RolesCopropiedad.AsNoTracking().AnyAsync(r => r.Nombre == nombre && r.Categoria == CategoriaRol.PortalResidente, ct);
    }
}
