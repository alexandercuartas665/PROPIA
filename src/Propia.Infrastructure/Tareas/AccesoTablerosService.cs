using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Tareas;
using Propia.Application.UsuariosAccesos;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Tareas;

/// <summary>
/// Seguridad de tableros (ver IAccesoTableros). Contexto por request (scoped): persona del JWT, rol activo por
/// sesion (claim rol_id) con bypass del Administrador -mismo criterio que RequierePermisoFilter- y los tableros
/// visibles (General + donde es miembro). Solo lee dentro del tenant activo (query filter + RLS).
/// </summary>
public sealed class AccesoTablerosService : IAccesoTableros
{
    private readonly PropiaDbContext _db;
    private readonly IRolesService _roles;
    private readonly IHttpContextAccessor _http;

    private bool _cargado;
    private Guid? _persona;               // null = sin filtro (Administrador o sin usuario)
    private HashSet<Guid>? _visibles;     // tableros visibles (null = todos)

    public AccesoTablerosService(PropiaDbContext db, IRolesService roles, IHttpContextAccessor http)
    {
        _db = db;
        _roles = roles;
        _http = http;
    }

    private async Task CargarAsync(CancellationToken ct)
    {
        if (_cargado) return;
        _cargado = true;
        var user = _http.HttpContext?.User;
        if (user is null || !Guid.TryParse(user.FindFirstValue("persona_id"), out var personaId)) return;

        Guid? rolPedido = Guid.TryParse(user.FindFirstValue("rol_id"), out var r) ? r : null;
        var rol = await _roles.GetRolActorAsync(personaId, ct, rolPedido);
        if (string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase)) return;

        _persona = personaId;
        var generales = await _db.Tableros.AsNoTracking().Where(t => t.EsGeneral).Select(t => t.Id).ToListAsync(ct);
        var miembro = await _db.TableroUsuarios.AsNoTracking().Where(u => u.PersonaId == personaId)
            .Select(u => u.TableroId).ToListAsync(ct);
        _visibles = generales.Concat(miembro).ToHashSet();
    }

    public async Task<bool> EsTotalAsync(CancellationToken ct)
    {
        await CargarAsync(ct);
        return _persona is null;
    }

    public async Task<IReadOnlySet<Guid>?> TablerosVisiblesAsync(CancellationToken ct)
    {
        await CargarAsync(ct);
        return _visibles;
    }

    public async Task<bool> PuedeVerTableroAsync(Guid tableroId, CancellationToken ct)
    {
        await CargarAsync(ct);
        return _visibles is null || _visibles.Contains(tableroId);
    }

    public async Task<bool> PuedeVerTareaAsync(Guid tareaId, CancellationToken ct)
        => (await TareasVisiblesAsync(new[] { tareaId }, ct)).Contains(tareaId);

    public async Task<IReadOnlySet<Guid>> TareasVisiblesAsync(IReadOnlyCollection<Guid> tareaIds, CancellationToken ct)
    {
        await CargarAsync(ct);
        if (tareaIds.Count == 0) return new HashSet<Guid>();
        // Sin filtro: se devuelven tal cual (un id inexistente lo resuelve luego el endpoint con su 404).
        if (_persona is not Guid p || _visibles is null) return tareaIds.ToHashSet();

        var visibles = _visibles.ToList();
        var ids = tareaIds.Distinct().ToList();
        var ok = await _db.Tareas.AsNoTracking()
            .Where(t => ids.Contains(t.Id))
            .Where(t => t.TableroId == null
                || visibles.Contains(t.TableroId.Value)
                || t.AsignadoPersonaId == p
                || _db.TareaColaboradores.Any(c => c.TareaId == t.Id && c.PersonaId == p))
            .Select(t => t.Id)
            .ToListAsync(ct);
        var res = ok.ToHashSet();
        // Ids que no existen (o de otra copropiedad): se dejan pasar para que el endpoint responda su propio 404.
        var existentes = await _db.Tareas.AsNoTracking().Where(t => ids.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct);
        foreach (var id in ids.Except(existentes)) res.Add(id);
        return res;
    }
}
