using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.Integraciones;
using Propia.Application.UsuariosAccesos;

namespace Propia.Api.Controllers;

/// <summary>
/// Integraciones con otros sistemas (Paty Studio). Cada quien ve las que creo, si su rol tiene permiso sobre el modulo que
/// toca (Cartera o PQRSD); el Administrador ve todas y es el unico que autoriza dominios, activa, rechaza y pausa.
/// La credencial solo entra (PUT): ninguna respuesta la devuelve.
/// </summary>
[ApiController]
[Route("api/integraciones")]
[Authorize]
[RequierePaty]
public class IntegracionesController : ControllerBase
{
    private readonly IIntegracionesService _svc;
    private readonly IRolesService _roles;

    public IntegracionesController(IIntegracionesService svc, IRolesService roles)
    {
        _svc = svc;
        _roles = roles;
    }

    /// <summary>Casos que el usuario puede usar segun su rol, y si es Administrador.</summary>
    public static async Task<(bool Admin, HashSet<string> Casos)> PermisosAsync(ClaimsPrincipal user, IRolesService roles, CancellationToken ct)
    {
        if (!Guid.TryParse(user.FindFirstValue("persona_id"), out var persona)) return (false, new());
        var activo = RequiereRolFilter.RolActivo(user);
        if (string.Equals(await roles.GetRolActorAsync(persona, ct, activo), "Administrador", StringComparison.OrdinalIgnoreCase))
            return (true, IntegracionesCatalogo.Casos.Select(c => c.Clave).ToHashSet());
        var permisos = await roles.GetPermisosEfectivosAsync(persona, ct, activo);
        return (false, IntegracionesCatalogo.Casos.Where(c => permisos.Any(p => p.ModuloCodigo == c.PermisoModulo && p.Accion == c.PermisoAccion && p.Habilitado)).Select(c => c.Clave).ToHashSet());
    }

    private async Task<IntegracionActor?> ActorAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("user_id"), out var u)) return null;
        var (admin, casos) = await PermisosAsync(User, _roles, ct);
        return new IntegracionActor(u, admin, casos);
    }

    private async Task<IActionResult> HacerAsync<T>(Func<IntegracionActor, Task<T?>> accion, CancellationToken ct) where T : class
    {
        if (await ActorAsync(ct) is not { } a) return Unauthorized();
        try { return await accion(a) is { } r ? Ok(r) : NotFound(new { error = "Esa integraci\u00f3n no existe o no tienes permiso para verla." }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpGet]
    public Task<IActionResult> Listar(CancellationToken ct) => HacerAsync(async a => await _svc.ListarAsync(a, ct), ct);

    [HttpGet("{id:guid}")]
    public Task<IActionResult> Obtener(Guid id, CancellationToken ct) => HacerAsync(a => _svc.ObtenerAsync(a, id, ct), ct);

    [HttpPut("{id:guid}")]
    public Task<IActionResult> Guardar(Guid id, [FromBody] GuardarIntegracionRequest req, CancellationToken ct) => HacerAsync(a => _svc.GuardarAsync(a, id, req, ct), ct);

    [HttpPost("{id:guid}/probar")]
    public Task<IActionResult> Probar(Guid id, CancellationToken ct) => HacerAsync(a => _svc.ProbarAsync(a, id, ct), ct);

    [HttpPost("{id:guid}/solicitar-activacion")]
    public Task<IActionResult> Solicitar(Guid id, CancellationToken ct) => HacerAsync(a => _svc.SolicitarActivacionAsync(a, id, ct), ct);

    [HttpPost("{id:guid}/aprobar")]
    [RequiereRol("Administrador")]
    public Task<IActionResult> Aprobar(Guid id, CancellationToken ct) => HacerAsync(a => _svc.AprobarAsync(a, id, ct), ct);

    [HttpPost("{id:guid}/rechazar")]
    [RequiereRol("Administrador")]
    public Task<IActionResult> Rechazar(Guid id, [FromBody] MotivoIntegracionRequest req, CancellationToken ct) => HacerAsync(a => _svc.RechazarAsync(a, id, req.Motivo, ct), ct);

    [HttpPost("{id:guid}/pausar")]
    [RequiereRol("Administrador")]
    public Task<IActionResult> Pausar(Guid id, [FromBody] MotivoIntegracionRequest req, CancellationToken ct) => HacerAsync(a => _svc.PausarAsync(a, id, req.Motivo, ct), ct);

    /// <summary>Autoriza el dominio de ESTA integracion para toda la copropiedad.</summary>
    [HttpPost("{id:guid}/autorizar-dominio")]
    [RequiereRol("Administrador")]
    public Task<IActionResult> AutorizarDominio(Guid id, CancellationToken ct) => HacerAsync(async a =>
    {
        if (await _svc.ObtenerAsync(a, id, ct) is not { } i) return null;
        await _svc.AutorizarDominioAsync(a, i.Dominio, ct);
        return await _svc.ObtenerAsync(a, id, ct);
    }, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
    {
        if (await ActorAsync(ct) is not { } a) return Unauthorized();
        try { return await _svc.EliminarAsync(a, id, ct) ? NoContent() : NotFound(new { error = "Esa integraci\u00f3n no existe." }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
