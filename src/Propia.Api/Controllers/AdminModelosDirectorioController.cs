using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Application.Documentos;

namespace Propia.Api.Controllers;

/// <summary>
/// Consola A&D: modelos de directorio (estructura de Expedientes con la que nace cada copropiedad). Tablas globales
/// sin RLS: el gate es la policy SuperAdmin. "actualizar-copropiedades" agrega a las copropiedades lo que les falte.
/// </summary>
[ApiController]
[Route("api/admin/modelos-directorio")]
[Authorize(Policy = AdminController.SuperAdminPolicy)]
public sealed class AdminModelosDirectorioController : ControllerBase
{
    private readonly IModelosDirectorioAdmin _svc;
    public AdminModelosDirectorioController(IModelosDirectorioAdmin svc) => _svc = svc;

    [HttpGet]
    public async Task<IActionResult> Listar(CancellationToken ct) => Ok(await _svc.ListarAsync(ct));

    /// <summary>Modulos a los que se puede ligar una carpeta raiz.</summary>
    [HttpGet("sistemas")]
    public IActionResult Sistemas() => Ok(ExpedienteReglas.Sistemas);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Obtener(Guid id, CancellationToken ct)
    {
        var dto = await _svc.ObtenerAsync(id, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [HttpPost]
    public Task<IActionResult> Crear([FromBody] GuardarModeloRequest req, CancellationToken ct) => Run(async () => Ok(await _svc.CrearAsync(req, ct)));

    [HttpPut("{id:guid}")]
    public Task<IActionResult> Actualizar(Guid id, [FromBody] GuardarModeloRequest req, CancellationToken ct)
        => Run(async () => await _svc.ActualizarAsync(id, req, ct) ? NoContent() : NotFound());

    [HttpPost("{id:guid}/por-defecto")]
    public Task<IActionResult> PorDefecto(Guid id, CancellationToken ct)
        => Run(async () => await _svc.MarcarPorDefectoAsync(id, ct) ? NoContent() : NotFound());

    [HttpDelete("{id:guid}")]
    public Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
        => Run(async () => await _svc.EliminarAsync(id, ct) ? NoContent() : NotFound());

    // ----- Carpetas -----
    [HttpPost("{id:guid}/carpetas")]
    public Task<IActionResult> CrearCarpeta(Guid id, [FromBody] CrearModeloCarpetaRequest req, CancellationToken ct)
        => Run(async () => Ok(await _svc.CrearCarpetaAsync(id, req, ct)));

    [HttpPut("carpetas/{carpetaId:guid}")]
    public Task<IActionResult> ActualizarCarpeta(Guid carpetaId, [FromBody] ActualizarModeloCarpetaRequest req, CancellationToken ct)
        => Run(async () => await _svc.ActualizarCarpetaAsync(carpetaId, req, ct) ? NoContent() : NotFound());

    [HttpDelete("carpetas/{carpetaId:guid}")]
    public Task<IActionResult> EliminarCarpeta(Guid carpetaId, CancellationToken ct)
        => Run(async () => await _svc.EliminarCarpetaAsync(carpetaId, ct) ? NoContent() : NotFound());

    [HttpPost("carpetas/{carpetaId:guid}/mover")]
    public Task<IActionResult> MoverCarpeta(Guid carpetaId, [FromQuery] int dir, CancellationToken ct)
        => Run(async () => await _svc.MoverCarpetaAsync(carpetaId, dir, ct) ? NoContent() : NotFound());

    // ----- Metadatos -----
    [HttpPost("carpetas/{carpetaId:guid}/campos")]
    public Task<IActionResult> CrearCampo(Guid carpetaId, [FromBody] GuardarModeloCampoRequest req, CancellationToken ct)
        => Run(async () => Ok(await _svc.CrearCampoAsync(carpetaId, req, ct)));

    [HttpPut("campos/{campoId:guid}")]
    public Task<IActionResult> ActualizarCampo(Guid campoId, [FromBody] GuardarModeloCampoRequest req, CancellationToken ct)
        => Run(async () => await _svc.ActualizarCampoAsync(campoId, req, ct) ? NoContent() : NotFound());

    [HttpDelete("campos/{campoId:guid}")]
    public Task<IActionResult> EliminarCampo(Guid campoId, CancellationToken ct)
        => Run(async () => await _svc.EliminarCampoAsync(campoId, ct) ? NoContent() : NotFound());

    // ----- Documentos esperados -----
    [HttpPost("carpetas/{carpetaId:guid}/documentos")]
    public Task<IActionResult> CrearDocumento(Guid carpetaId, [FromBody] GuardarModeloDocumentoRequest req, CancellationToken ct)
        => Run(async () => Ok(await _svc.CrearDocumentoAsync(carpetaId, req, ct)));

    [HttpPut("documentos/{documentoId:guid}")]
    public Task<IActionResult> ActualizarDocumento(Guid documentoId, [FromBody] GuardarModeloDocumentoRequest req, CancellationToken ct)
        => Run(async () => await _svc.ActualizarDocumentoAsync(documentoId, req, ct) ? NoContent() : NotFound());

    [HttpDelete("documentos/{documentoId:guid}")]
    public Task<IActionResult> EliminarDocumento(Guid documentoId, CancellationToken ct)
        => Run(async () => await _svc.EliminarDocumentoAsync(documentoId, ct) ? NoContent() : NotFound());

    // ----- "Actualizar copropiedades" -----
    /// <summary>simular=true: vista previa (calcula lo que se agregaria en cada copropiedad y lo revierte).</summary>
    [HttpPost("{id:guid}/actualizar-copropiedades")]
    public Task<IActionResult> ActualizarCopropiedades(Guid id, [FromQuery] bool simular, CancellationToken ct)
        => Run(async () =>
        {
            var (actorId, email) = Actor();
            var dto = await _svc.ActualizarCopropiedadesAsync(id, simular, actorId, email, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
            return dto is null ? NotFound() : Ok(dto);
        });

    private async Task<IActionResult> Run(Func<Task<IActionResult>> f)
    {
        try { return await f(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    private (Guid Id, string Email) Actor()
    {
        var id = Guid.TryParse(User.FindFirstValue("user_id"), out var g) ? g : Guid.Empty;
        var email = User.FindFirstValue(ClaimTypes.Email) ?? User.FindFirstValue("email") ?? "unknown";
        return (id, email);
    }
}
