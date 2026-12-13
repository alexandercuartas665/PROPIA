using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.Integraciones;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;

namespace Propia.Api.Controllers;

/// <summary>
/// Lector de buzon: bandeja "Correos recibidos" y buzones IMAP de la copropiedad (uno o varios). La bandeja y cada correo
/// solo para el Administrador; la lista de buzones abierta al tenant sin los ultimos correos (la contrasena nunca sale); escrituras gateadas por permiso de Comunicaciones. Los temas del coordinador son la
/// lista por copropiedad "correo.tema" (api/campos/opciones).
/// </summary>
[ApiController]
[Route("api/correos-recibidos")]
[Authorize]
public class CorreosRecibidosController : ControllerBase
{
    private readonly ICorreoEntranteService _svc;
    private readonly ICorreoPqrsdService _pqrsd;
    private readonly IRolesService _roles;
    public CorreosRecibidosController(ICorreoEntranteService svc, ICorreoPqrsdService pqrsd, IRolesService roles) { _svc = svc; _pqrsd = pqrsd; _roles = roles; }

    // Ola A (2026-12-12, decision de Alex): los correos que recibe la copropiedad (quejas, datos personales) solo los lee
    // el Administrador. Antes cualquier rol del tenant (consejero, vigilante) leia la bandeja y cada correo.
    [RequiereRol("Administrador")]
    [HttpGet]
    public async Task<IActionResult> Listar(CancellationToken ct) => Ok(await _svc.ListarAsync(ct));

    [RequiereRol("Administrador")]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Obtener(Guid id, CancellationToken ct)
        => await _svc.ObtenerAsync(id, ct) is { } d ? Ok(d) : NotFound();

    // ---------------------------------------------------------------- buzones

    // PQRSD tambien lista los buzones (desde cual responde): sigue abierto, pero sin los ultimos correos de cada buzon
    // (asunto y tema) para quien no es Administrador.
    [HttpGet("buzones")]
    public async Task<IActionResult> Buzones(CancellationToken ct)
    {
        var buzones = await _svc.ListarBuzonesAsync(ct);
        if (await EsAdministradorAsync(ct)) return Ok(buzones);
        return Ok(buzones.Select(b => b with { Recientes = Array.Empty<CorreoRecienteDto>() }).ToList());
    }

    private async Task<bool> EsAdministradorAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId)) return false;
        var rol = await _roles.GetRolActorAsync(personaId, ct, RequiereRolFilter.RolActivo(User));
        return string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase);
    }

    [RequierePermiso(ModuloCodigo.Comunicaciones, AccionPermiso.Editar)]
    [HttpPost("buzones")]
    public async Task<IActionResult> CrearBuzon([FromBody] GuardarBuzonRequest req, CancellationToken ct)
    {
        var (b, error) = await _svc.CrearBuzonAsync(req, ct);
        return b is not null ? Ok(b) : BadRequest(new { error });
    }

    [RequierePermiso(ModuloCodigo.Comunicaciones, AccionPermiso.Editar)]
    [HttpPut("buzones/{id:guid}")]
    public async Task<IActionResult> GuardarBuzon(Guid id, [FromBody] GuardarBuzonRequest req, CancellationToken ct)
    {
        var (b, error) = await _svc.GuardarBuzonAsync(id, req, ct);
        if (b is not null) return Ok(b);
        return error is null ? NotFound() : BadRequest(new { error });
    }

    /// <summary>Opciones de PQRSD (modulo Buzones): buzones desde los que se envian las respuestas y el predeterminado.
    /// Gateado por PQRSD (lo decide quien configura PQRSD), no por Comunicaciones.</summary>
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("buzones/pqrsd")]
    public async Task<IActionResult> GuardarBuzonesPqrsd([FromBody] BuzonesPqrsdRequest req, CancellationToken ct)
    {
        var error = await _svc.GuardarBuzonesPqrsdAsync(req, ct);
        return error is null ? NoContent() : BadRequest(new { error });
    }

    [RequierePermiso(ModuloCodigo.Comunicaciones, AccionPermiso.Editar)]
    [HttpDelete("buzones/{id:guid}")]
    public async Task<IActionResult> EliminarBuzon(Guid id, CancellationToken ct)
        => await _svc.EliminarBuzonAsync(id, ct) ? NoContent() : NotFound();

    /// <summary>Prueba la conexion IMAP con lo escrito en el formulario (lo que falte se toma del buzon guardado).</summary>
    [RequierePermiso(ModuloCodigo.Comunicaciones, AccionPermiso.Editar)]
    [HttpPost("buzones/probar")]
    public async Task<IActionResult> Probar([FromBody] ProbarBuzonRequest req, CancellationToken ct)
    {
        var (ok, error) = await _svc.ProbarConexionAsync(req, ct);
        return ok ? Ok(new { ok = true }) : BadRequest(new { error });
    }

    /// <summary>"Revisar ahora": lee y clasifica los correos nuevos sin esperar al job (todos los buzones activos o uno).</summary>
    [RequierePermiso(ModuloCodigo.Comunicaciones, AccionPermiso.Editar)]
    [HttpPost("revisar")]
    public async Task<IActionResult> Revisar([FromQuery] Guid? buzonId, CancellationToken ct) => Ok(await _svc.RevisarAsync(buzonId, ct));

    // ---------------------------------------------------------------- correo

    [RequierePermiso(ModuloCodigo.Comunicaciones, AccionPermiso.Editar)]
    [HttpPost("{id:guid}/reclasificar")]
    public async Task<IActionResult> Reclasificar(Guid id, CancellationToken ct)
        => await _svc.ReclasificarAsync(id, ct) is { } d ? Ok(d) : NotFound();

    public sealed record DescartarRequest(bool Descartar);

    [RequierePermiso(ModuloCodigo.Comunicaciones, AccionPermiso.Editar)]
    [HttpPost("{id:guid}/descartar")]
    public async Task<IActionResult> Descartar(Guid id, [FromBody] DescartarRequest req, CancellationToken ct)
        => await _svc.DescartarAsync(id, req.Descartar, ct) is { } d ? Ok(d) : NotFound();

    /// <summary>PQRSD por correo: radica (o confirma) la PQRSD del correo con lo que elija la persona; lo no enviado sale
    /// de la propuesta del Radicador de PQRSD. Mismo permiso que radicar en el modulo PQRSD.</summary>
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/radicar-pqrsd")]
    public async Task<IActionResult> RadicarPqrsd(Guid id, [FromBody] RadicarCorreoPqrsdRequest req, CancellationToken ct)
    {
        var r = await _pqrsd.RadicarAsync(id, req, ct);
        return r.Ok ? Ok(r) : BadRequest(new { error = r.Error });
    }
}
