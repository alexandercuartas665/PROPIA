using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.Documentos;
using Propia.Domain.Enums;

namespace Propia.Api.Controllers;

/// <summary>
/// Ola 5 de Expedientes: enlaces publicos de un expediente (panel "Compartir expediente" de la ficha del registro).
/// Ver el panel = poder ver la carpeta; crear, cambiar o anular un enlace = poder subir en ella (quien agrega documentos
/// al expediente puede invitar a alguien de afuera a hacerlo).
/// </summary>
[ApiController]
[Route("api/folders")]
[Authorize]
[ReglaComoErrorClaro]
public class ExpedienteEnlacesController : ControllerBase
{
    private readonly IExpedienteEnlacesService _svc;
    private readonly IAccesoFolders _acceso;

    public ExpedienteEnlacesController(IExpedienteEnlacesService svc, IAccesoFolders acceso)
    {
        _svc = svc;
        _acceso = acceso;
    }

    [AccesoFolder(AccionFolder.Ver)]
    [HttpGet("{id:guid}/enlaces")]
    public async Task<IActionResult> Compartir(Guid id, CancellationToken ct)
    {
        var dto = await _svc.CompartirAsync(id, ct);
        return dto is null ? NotFound(new { error = "Este expediente no se puede compartir." }) : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Subir)]
    [HttpPost("{id:guid}/enlaces")]
    public async Task<IActionResult> Crear(Guid id, [FromBody] CrearExpedienteEnlaceRequest? req, CancellationToken ct)
    {
        try
        {
            var dto = await _svc.CrearAsync(id, req ?? new CrearExpedienteEnlaceRequest(), ct);
            return dto is null ? NotFound(new { error = "Este expediente no se puede compartir." }) : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("enlaces/{enlaceId:guid}")]
    public async Task<IActionResult> Actualizar(Guid enlaceId, [FromBody] ActualizarExpedienteEnlaceRequest req, CancellationToken ct)
    {
        if (await AutorizarAsync(enlaceId, ct) is { } no) return no;
        try
        {
            var dto = await _svc.ActualizarAsync(enlaceId, req, ct);
            return dto is null ? NotFound() : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("enlaces/{enlaceId:guid}")]
    public async Task<IActionResult> Anular(Guid enlaceId, CancellationToken ct)
    {
        if (await AutorizarAsync(enlaceId, ct) is { } no) return no;
        return await _svc.AnularAsync(enlaceId, ct) ? NoContent() : NotFound();
    }

    /// <summary>El enlace se gestiona con el permiso de subir en su expediente.</summary>
    private async Task<IActionResult?> AutorizarAsync(Guid enlaceId, CancellationToken ct)
    {
        var folderId = await _svc.FolderDeEnlaceAsync(enlaceId, ct);
        if (folderId is null) return NotFound();
        var ver = await AccesoFolderFilter.Evaluar(_acceso, folderId, AccionFolder.Ver, ct);
        if (ver is not null) return ver;
        return await AccesoFolderFilter.Evaluar(_acceso, folderId, AccionFolder.Subir, ct);
    }
}
