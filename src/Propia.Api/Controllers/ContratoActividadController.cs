using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Domain.Enums;
using Propia.Application.Servicios;

namespace Propia.Api.Controllers;

/// <summary>
/// Adjuntos y chat (Actividad) de un CONTRATO. Antes vivian en ServiciosController, que exige el rol
/// Administrador para todo: un usuario con permiso de Contratos (modulo MiCopropiedad) veia la ficha pero el
/// chat y los adjuntos fallaban en silencio. Mismas rutas; GET abiertos al tenant, escrituras por permiso.
/// </summary>
[ApiController]
[Route("api/servicios/contratos")]
[Authorize]
public class ContratoActividadController : ControllerBase
{
    private readonly IServiciosService _svc;
    public ContratoActividadController(IServiciosService svc) => _svc = svc;

    private Guid? UsuarioId() => Guid.TryParse(User.FindFirstValue("user_id"), out var g) ? g : null;

    // ----- Adjuntos de contrato (la carga de contratos) -----

    [HttpGet("{contratoId:guid}/adjuntos")]
    public async Task<IActionResult> ListarAdjuntosContrato(Guid contratoId, CancellationToken ct)
        => Ok(await _svc.ListarAdjuntosContratoAsync(contratoId, ct));

    [HttpPost("{contratoId:guid}/adjuntos")]
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    public async Task<IActionResult> SubirAdjuntoContrato(Guid contratoId, [FromBody] SubirAdjuntoRequest req,
        [FromServices] Propia.Application.Documentos.IContratoExpedienteDocumentos expedientes, CancellationToken ct)
    {
        try
        {
            var dto = await _svc.SubirAdjuntoContratoAsync(contratoId, req, UsuarioId(), ct);
            // El adjunto tambien queda en el expediente del contrato (best-effort: el adjunto ya quedo guardado).
            try { await expedientes.SincronizarAsync(contratoId, ct); } catch { }
            return Created("", dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("adjuntos/{adjuntoId:guid}")]
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    public async Task<IActionResult> EliminarAdjuntoContrato(Guid adjuntoId, CancellationToken ct)
        => await _svc.EliminarAdjuntoContratoAsync(adjuntoId, ct) ? NoContent() : NotFound();

    // ----- Hilo de actividad (chat) por-contrato (espejo del de polizas) -----

    [HttpGet("{contratoId:guid}/comentarios")]
    public async Task<IActionResult> ListarComentariosContrato(Guid contratoId, CancellationToken ct)
        => Ok(await _svc.ListarComentariosContratoAsync(contratoId, ct));

    [HttpPost("{contratoId:guid}/comentarios")]
    [RequierePermiso(ModuloCodigo.MiCopropiedad, AccionPermiso.Editar)]
    public async Task<IActionResult> AgregarComentarioContrato(Guid contratoId, [FromBody] AgregarComentarioContratoRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.AgregarComentarioContratoAsync(contratoId, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
