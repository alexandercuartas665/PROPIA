using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Documentos;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Documentos;

/// <summary>
/// Ola 3 de Expedientes: acceso del equipo interno por carpeta. Arma el contexto del usuario del request (rol activo
/// por sesion + bypass del Administrador, mismo criterio que RequierePermisoFilter) y gestiona las reglas
/// (folder_permisos). Solo lee/escribe dentro del tenant activo (query filter + RLS).
/// </summary>
public sealed class AccesoFoldersService : IAccesoFolders
{
    private readonly PropiaDbContext _db;
    private readonly IRolesService _roles;
    private readonly IHttpContextAccessor _http;
    private AccesoFoldersContexto? _ctx;

    public AccesoFoldersService(PropiaDbContext db, IRolesService roles, IHttpContextAccessor http)
    {
        _db = db;
        _roles = roles;
        _http = http;
    }

    public async Task<AccesoFoldersContexto> ContextoAsync(CancellationToken ct)
    {
        if (_ctx is not null) return _ctx;
        var user = _http.HttpContext?.User;
        if (user is null || !Guid.TryParse(user.FindFirstValue("persona_id"), out var personaId))
        {
            // Sin persona (no deberia pasar en endpoints [Authorize]): sin reglas y sin matriz -> solo lectura abierta.
            return _ctx = new AccesoFoldersContexto(false, _ => false, new Dictionary<Guid, Guid?>(),
                new Dictionary<Guid, NivelAccesoFolder>(), new Dictionary<Guid, NivelAccesoFolder>());
        }

        Guid? rolPedido = Guid.TryParse(user.FindFirstValue("rol_id"), out var r) ? r : null;
        var rolNombre = await _roles.GetRolActorAsync(personaId, ct, rolPedido);
        if (string.Equals(rolNombre, "Administrador", StringComparison.OrdinalIgnoreCase))
            return _ctx = AccesoFoldersContexto.Total();

        var permisos = await _roles.GetPermisosEfectivosAsync(personaId, ct, rolPedido);
        var matriz = permisos
            .Where(p => p.ModuloCodigo == ModuloCodigo.Documentos && p.Habilitado)
            .Select(p => p.Accion).ToHashSet();

        var rolId = await _roles.GetRolActivoIdAsync(personaId, ct, rolPedido);
        var reglas = await _db.FolderPermisos.AsNoTracking()
            .Where(x => x.PersonaId == personaId || (rolId != null && x.RolId == rolId))
            .Select(x => new { x.FolderId, x.PersonaId, x.Nivel })
            .ToListAsync(ct);

        var usuario = reglas.Where(x => x.PersonaId != null).ToDictionary(x => x.FolderId, x => x.Nivel);
        var rol = reglas.Where(x => x.PersonaId == null).ToDictionary(x => x.FolderId, x => x.Nivel);

        // Expedientes de los modulos (todos, Alex 2026-12-10): las cuentas externas (residentes, terceros o sin rol
        // valido) no los ven; son del equipo de la copropiedad. Solo les quedan las carpetas comunes.
        var externo = rolId is null || !await _db.RolesCopropiedad.AsNoTracking().AnyAsync(x => x.Id == rolId
            && (x.Categoria == CategoriaRol.Administrativo || x.Categoria == CategoriaRol.PersonalOperativo), ct);
        if (externo)
        {
            var ocultos = await _db.Folders.AsNoTracking()
                .Where(f => f.Sistema != null || f.EsExpedienteRaiz).Select(f => f.Id).ToListAsync(ct);
            foreach (var id in ocultos) rol[id] = NivelAccesoFolder.SinAcceso;
        }

        var padres = usuario.Count + rol.Count == 0
            ? new Dictionary<Guid, Guid?>()
            : await _db.Folders.AsNoTracking().Select(f => new { f.Id, f.ParentId }).ToDictionaryAsync(f => f.Id, f => f.ParentId, ct);

        return _ctx = new AccesoFoldersContexto(false, matriz.Contains, padres, usuario, rol);
    }

    public Task<Guid?> FolderDeDocumentoAsync(Guid documentoId, CancellationToken ct)
        => _db.FolderDocumentos.AsNoTracking().Where(d => d.Id == documentoId).Select(d => (Guid?)d.FolderId).FirstOrDefaultAsync(ct);

    public async Task<Guid?> FolderDeCampoAsync(Guid campoId, CancellationToken ct)
    {
        var c = await _db.FolderCampoDefiniciones.AsNoTracking()
            .Where(x => x.Id == campoId).Select(x => new { x.FolderId, x.DocumentoId }).FirstOrDefaultAsync(ct);
        if (c is null) return null;
        if (c.FolderId is { } f) return f;
        return c.DocumentoId is { } d ? await FolderDeDocumentoAsync(d, ct) : null;
    }

    public async Task<FolderPermisosDto?> PermisosAsync(Guid folderId, CancellationToken ct)
    {
        var folders = await _db.Folders.AsNoTracking()
            .Select(f => new { f.Id, f.ParentId, f.Nombre }).ToDictionaryAsync(f => f.Id, ct);
        if (!folders.ContainsKey(folderId)) return null;

        // Cadena hoja -> raiz (sin la hoja) para las heredadas, de la mas cercana a la mas lejana.
        var ancestros = new List<Guid>();
        var vistos = new HashSet<Guid> { folderId };
        var cur = folders[folderId].ParentId;
        while (cur is { } c && folders.ContainsKey(c) && vistos.Add(c))
        {
            ancestros.Add(c);
            cur = folders[c].ParentId;
        }

        var ids = ancestros.Append(folderId).ToList();
        var reglas = await _db.FolderPermisos.AsNoTracking().Where(x => ids.Contains(x.FolderId)).ToListAsync(ct);

        // Equipo interno = roles Administrativo / Personal operativo (no residentes ni terceros). El Administrador no
        // se ofrece: siempre puede todo.
        var internos = (await _roles.ListarRolesAsync(ct))
            .Where(x => x.Activo && (x.Categoria == CategoriaRol.Administrativo || x.Categoria == CategoriaRol.PersonalOperativo))
            .ToList();
        var idsInternos = internos.Select(x => x.Id).ToList();
        var roles = internos
            .Where(x => !string.Equals(x.Nombre, "Administrador", StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Nombre)
            .Select(x => new OpcionPermisoDto(x.Id, x.Nombre)).ToList();
        var nombresRol = (await _db.RolesCopropiedad.AsNoTracking().Select(x => new { x.Id, x.Nombre }).ToListAsync(ct))
            .ToDictionary(x => x.Id, x => x.Nombre);

        // Usuarios activos con algun rol del equipo interno (principal o adicional).
        var usuarios = await (from ut in _db.UsuariosTenant.AsNoTracking()
                              join p in _db.Personas.AsNoTracking() on ut.PersonaId equals p.Id
                              where ut.Estado == EstadoUsuarioTenant.Activo
                                    && ((ut.RolId != null && idsInternos.Contains(ut.RolId.Value))
                                        || _db.UsuarioTenantRoles.Any(r => r.UsuarioTenantId == ut.Id && idsInternos.Contains(r.RolId)))
                              select new { p.Id, p.Nombres, p.Apellidos }).ToListAsync(ct);
        var opcionesUsuario = usuarios
            .GroupBy(u => u.Id).Select(g => g.First())
            .Select(u => new OpcionPermisoDto(u.Id, $"{u.Nombres} {u.Apellidos}".Trim()))
            .OrderBy(u => u.Nombre).ToList();
        var nombresPersona = opcionesUsuario.ToDictionary(u => u.Id, u => u.Nombre);
        // Personas con regla que ya no son usuarios activos: igual se nombran (para poder quitarlas).
        var faltan = reglas.Where(x => x.PersonaId is { } p && !nombresPersona.ContainsKey(p)).Select(x => x.PersonaId!.Value).Distinct().ToList();
        if (faltan.Count > 0)
        {
            var extra = await _db.Personas.AsNoTracking().Where(p => faltan.Contains(p.Id))
                .Select(p => new { p.Id, p.Nombres, p.Apellidos }).ToListAsync(ct);
            foreach (var e in extra) nombresPersona[e.Id] = $"{e.Nombres} {e.Apellidos}".Trim();
        }

        string Nombre(FolderPermiso x) => x.RolId is { } rid
            ? (nombresRol.TryGetValue(rid, out var rn) ? rn : "Rol")
            : (x.PersonaId is { } pid && nombresPersona.TryGetValue(pid, out var pn) ? pn : "Usuario");

        var propias = reglas.Where(x => x.FolderId == folderId)
            .OrderBy(x => x.PersonaId is null ? 0 : 1).ThenBy(Nombre)
            .Select(x => new FolderPermisoReglaDto(x.RolId, x.PersonaId, Nombre(x), x.Nivel)).ToList();
        var heredadas = ancestros
            .SelectMany(a => reglas.Where(x => x.FolderId == a)
                .OrderBy(x => x.PersonaId is null ? 0 : 1).ThenBy(Nombre)
                .Select(x => new FolderPermisoHeredadoDto(a, folders[a].Nombre, x.RolId, x.PersonaId, Nombre(x), x.Nivel)))
            .ToList();

        return new FolderPermisosDto(folderId, propias, heredadas, roles, opcionesUsuario);
    }

    public async Task<bool> GuardarPermisosAsync(Guid folderId, GuardarFolderPermisosRequest req, CancellationToken ct)
    {
        if (!await _db.Folders.AnyAsync(f => f.Id == folderId, ct)) return false;
        var reglas = req.Reglas ?? Array.Empty<FolderPermisoReglaRequest>();

        foreach (var x in reglas)
        {
            if ((x.RolId is null) == (x.PersonaId is null))
                throw new InvalidOperationException("Cada permiso debe ser de un rol o de un usuario.");
            if (!Enum.IsDefined(x.Nivel)) throw new InvalidOperationException("Nivel de acceso no v\u00e1lido.");
        }
        if (reglas.Where(x => x.RolId != null).GroupBy(x => x.RolId).Any(g => g.Count() > 1)
            || reglas.Where(x => x.PersonaId != null).GroupBy(x => x.PersonaId).Any(g => g.Count() > 1))
            throw new InvalidOperationException("Un rol o usuario aparece dos veces en los permisos del folder.");

        // Los roles deben existir en esta copropiedad (globales o propios); las personas deben ser usuarios del tenant
        // (personas es global: validar pertenencia).
        var rolIds = reglas.Where(x => x.RolId != null).Select(x => x.RolId!.Value).ToList();
        if (rolIds.Count > 0)
        {
            var validos = (await _roles.ListarRolesAsync(ct)).Select(x => x.Id).ToHashSet();
            if (rolIds.Any(id => !validos.Contains(id))) throw new InvalidOperationException("Rol no v\u00e1lido para esta copropiedad.");
        }
        var personaIds = reglas.Where(x => x.PersonaId != null).Select(x => x.PersonaId!.Value).ToList();
        if (personaIds.Count > 0)
        {
            var propios = await _db.UsuariosTenant.AsNoTracking()
                .Where(u => personaIds.Contains(u.PersonaId)).Select(u => u.PersonaId).Distinct().ToListAsync(ct);
            var yaConRegla = await _db.FolderPermisos.AsNoTracking()
                .Where(x => x.FolderId == folderId && x.PersonaId != null).Select(x => x.PersonaId!.Value).ToListAsync(ct);
            if (personaIds.Any(id => !propios.Contains(id) && !yaConRegla.Contains(id)))
                throw new InvalidOperationException("El usuario no pertenece a esta copropiedad.");
        }

        var actuales = await _db.FolderPermisos.Where(x => x.FolderId == folderId).ToListAsync(ct);
        _db.FolderPermisos.RemoveRange(actuales);
        foreach (var x in reglas)
            _db.FolderPermisos.Add(new FolderPermiso { FolderId = folderId, RolId = x.RolId, PersonaId = x.PersonaId, Nivel = x.Nivel });
        await _db.SaveChangesAsync(ct);
        _ctx = null;
        return true;
    }
}
