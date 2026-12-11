using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Domain.Enums;
using Propia.Application.Cierre;

namespace Propia.Api.Controllers;

/// <summary>Catalogo configurable de motivos de cierre por copropiedad, separado por modulo (tareas/pqrsd).</summary>
[ApiController]
[Propia.Api.Authorization.ReglaComoErrorClaro]
[Route("api/cierre/motivos")]

// Leer los motivos lo necesita cualquiera que pueda cerrar un caso o una tarea; gestionarlos, solo el administrador.
[Authorize]
public class MotivosCierreController : ControllerBase
{
    private readonly IMotivosCierreService _svc;
    public MotivosCierreController(IMotivosCierreService svc) => _svc = svc;

    [HttpGet]
    public async Task<IActionResult> Listar([FromQuery] string modulo, [FromQuery] bool incluirInactivos = false, CancellationToken ct = default)
        => Ok(await _svc.ListarAsync(modulo ?? "", incluirInactivos, ct));

    [HttpPost]
    [RequiereRol("Administrador")]  // S-06: gestion sensible, admin
    public async Task<IActionResult> Crear([FromQuery] string modulo, [FromBody] GuardarMotivoCierreRequest req, CancellationToken ct)
    {
        try { return Ok(await _svc.CrearAsync(modulo ?? "", req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    [RequiereRol("Administrador")]
    public async Task<IActionResult> Actualizar(Guid id, [FromBody] GuardarMotivoCierreRequest req, CancellationToken ct)
    {
        try
        {
            var r = await _svc.ActualizarAsync(id, req, ct);
            return r is null ? NotFound() : Ok(r);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    [RequiereRol("Administrador")]
    public async Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
