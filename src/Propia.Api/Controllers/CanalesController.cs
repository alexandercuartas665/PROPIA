using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.Canales;
using Propia.Domain.Enums;

namespace Propia.Api.Controllers;

/// <summary>
/// Modulo Canales (2026-12-05). Leer y escribir en un canal depende de ser MIEMBRO (el servicio devuelve null
/// y aqui sale 404, para no revelar canales ajenos). Crear e invitar se gatean ademas con el permiso CANALES
/// (Admin hace bypass). Las validaciones del servicio (InvalidOperationException) salen como 400.
/// </summary>
[ApiController]
[Authorize]
[Route("api/canales")]
public class CanalesController : ControllerBase
{
    private readonly ICanalesService _svc;
    public CanalesController(ICanalesService svc) => _svc = svc;

    [HttpGet]
    public async Task<IActionResult> Listar(CancellationToken ct) => Ok(await _svc.ListarAsync(ct));

    [HttpGet("candidatos")]
    public async Task<IActionResult> Candidatos(CancellationToken ct) => Ok(await _svc.CandidatosAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Obtener(Guid id, CancellationToken ct)
        => await _svc.ObtenerAsync(id, ct) is { } c ? Ok(c) : NotFound();

    /// <summary>Refresco incremental: mensajes posteriores a <paramref name="desde"/> (ISO 8601).</summary>
    [HttpGet("{id:guid}/mensajes")]
    public async Task<IActionResult> Mensajes(Guid id, [FromQuery] DateTimeOffset? desde, CancellationToken ct)
        => await _svc.MensajesDesdeAsync(id, desde, ct) is { } l ? Ok(l) : NotFound();

    [HttpPost]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Crear)]
    public Task<IActionResult> Crear([FromBody] CrearCanalRequest req, CancellationToken ct)
        => Validar(async () => { var c = await _svc.CrearAsync(req, ct); return Created($"/api/canales/{c.Id}", c); });

    [HttpPost("{id:guid}/mensajes")]
    public Task<IActionResult> Enviar(Guid id, [FromBody] EnviarMensajeCanalRequest req, CancellationToken ct)
        => Validar(async () => await _svc.EnviarAsync(id, req, ct) is { } m ? Ok(m) : NotFound());

    [HttpPost("{id:guid}/leido")]
    public async Task<IActionResult> MarcarLeido(Guid id, CancellationToken ct)
        => await _svc.MarcarLeidoAsync(id, ct) ? NoContent() : NotFound();

    [HttpPost("{id:guid}/miembros")]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Editar)]
    public Task<IActionResult> Invitar(Guid id, [FromBody] InvitarCanalRequest req, CancellationToken ct)
        => Validar(async () => await _svc.InvitarAsync(id, req, ct) is { } l ? Ok(l) : NotFound());

    private async Task<IActionResult> Validar(Func<Task<IActionResult>> accion)
    {
        try { return await accion(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
