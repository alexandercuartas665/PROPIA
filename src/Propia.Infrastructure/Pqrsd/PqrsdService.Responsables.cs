using Microsoft.EntityFrameworkCore;
using Propia.Application.Pqrsd;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Pqrsd;

// Particion de PqrsdService: a quien se le puede asignar un caso (E26). Solo a quien puede abrir PQRSD: antes se
// listaban todos los usuarios y se le podia asignar a alguien que despues recibia "no tienes permiso".
public partial class PqrsdService
{
    public async Task<IReadOnlyList<PqrsdResponsableDto>> ListarResponsablesAsync(CancellationToken ct)
    {
        var usuarios = await (
            from u in _db.UsuariosTenant.AsNoTracking()
            join p in _db.Personas.AsNoTracking() on u.PersonaId equals p.Id
            where u.Estado == EstadoUsuarioTenant.Activo
            select new { u.PersonaId, p.Nombres, p.Apellidos, u.Rol, u.RolId }).ToListAsync(ct);
        var rolIds = usuarios.Where(u => u.RolId != null).Select(u => u.RolId!.Value).Distinct().ToList();
        var nombresRol = await _db.RolesCopropiedad.AsNoTracking().Where(r => rolIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Nombre, ct);

        var conAcceso = await PersonasConAccesoAsync(usuarios.Select(u => u.PersonaId).ToList(), ct);
        return usuarios
            .GroupBy(u => u.PersonaId).Select(g => g.First())
            .Select(u => new PqrsdResponsableDto(u.PersonaId, $"{u.Nombres} {u.Apellidos}".Trim(),
                u.RolId is Guid rid && nombresRol.TryGetValue(rid, out var n) ? n : u.Rol ?? "", conAcceso.Contains(u.PersonaId)))
            .OrderByDescending(x => x.TieneAcceso).ThenBy(x => x.NombreCompleto, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private async Task ExigirAccesoPqrsdAsync(Guid personaId, CancellationToken ct)
    {
        // Sin el servicio de roles (pruebas que arman el servicio a mano) no hay con que validar; la API siempre lo trae.
        if (_roles is null) return;
        if (!(await PersonasConAccesoAsync(new[] { personaId }, ct)).Contains(personaId))
            throw new InvalidOperationException("No se puede asignar: esa persona no tiene acceso al m\u00f3dulo PQRSD. Dale el permiso en Usuarios y Accesos o elige a otra.");
    }

    /// <summary>De estas personas, las que son usuario ACTIVO de la copropiedad y tienen algun rol que ve PQRSD.</summary>
    private async Task<HashSet<Guid>> PersonasConAccesoAsync(IReadOnlyCollection<Guid> personas, CancellationToken ct)
    {
        var res = new HashSet<Guid>();
        if (_roles is null) return res;
        var vinculos = await _db.UsuariosTenant.AsNoTracking()
            .Where(u => personas.Contains(u.PersonaId) && u.Estado == EstadoUsuarioTenant.Activo)
            .Select(u => new { u.Id, u.PersonaId, u.RolId }).ToListAsync(ct);
        var ids = vinculos.Select(v => v.Id).ToList();
        var extras = await _db.UsuarioTenantRoles.AsNoTracking().Where(x => ids.Contains(x.UsuarioTenantId))
            .Select(x => new { x.UsuarioTenantId, x.RolId }).ToListAsync(ct);

        // El permiso depende del ROL: se resuelve una vez por rol, no una por usuario.
        var porRol = new Dictionary<Guid, bool>();
        foreach (var v in vinculos)
        {
            var roles = extras.Where(x => x.UsuarioTenantId == v.Id).Select(x => (Guid?)x.RolId).Append(v.RolId).Distinct();
            foreach (var rol in roles)
            {
                bool ve;
                if (rol is Guid rid && porRol.TryGetValue(rid, out var previo)) ve = previo;
                else
                {
                    ve = string.Equals(await _roles.GetRolActorAsync(v.PersonaId, ct, rol), "Administrador", StringComparison.OrdinalIgnoreCase)
                        || (await _roles.GetPermisosEfectivosAsync(v.PersonaId, ct, rol)).Any(p =>
                            p.ModuloCodigo == ModuloCodigo.Pqrs && p.Accion == AccionPermiso.Ver && p.Habilitado);
                    if (rol is Guid r2) porRol[r2] = ve;
                }
                if (ve) { res.Add(v.PersonaId); break; }
            }
        }
        return res;
    }
}
