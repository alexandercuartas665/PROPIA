using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;
using Propia.Api.Security;
using Propia.Application.Firmas;

namespace Propia.Api.Controllers;

/// <summary>
/// Firmas, Ola 2: pagina publica de firma para EXTERNOS (sin sesion). El token (firmado con DataProtection) fija
/// copropiedad, sobre y firmante; solo ve y responde lo suyo. Politica de limite "auth" (anonimo), como el enlace de
/// expedientes. IP y navegador del firmante: los reenvia la Web (cabeceras internas) para la hoja de evidencias.
/// </summary>
[ApiController]
[AllowAnonymous]
[EnableRateLimiting("auth")]
[Route("api/publico/firmas/{tenantId:guid}/{token}")]
public class PublicFirmasController : ControllerBase, IActionFilter
{
    private static readonly object NoValido = new { error = "Este enlace de firma no es v\u00e1lido o ya venci\u00f3." };
    private readonly IFirmasService _svc;

    public PublicFirmasController(IFirmasService svc) => _svc = svc;

    [NonAction]
    public void OnActionExecuting(ActionExecutingContext context)
    {
        var (ip, agente) = LimiteIntentos.Cliente(HttpContext);
        HttpContext.Items[FirmasContexto.ItemIp] = ip;
        HttpContext.Items[FirmasContexto.ItemAgente] = agente;
    }

    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    [HttpGet]
    public async Task<IActionResult> Obtener(Guid tenantId, string token, CancellationToken ct)
        => await _svc.PublicoAsync(tenantId, token, ct) is { } d ? Ok(d) : NotFound(NoValido);

    [HttpPost("visto")]
    public async Task<IActionResult> Visto(Guid tenantId, string token, CancellationToken ct)
        => await _svc.PublicoVistoAsync(tenantId, token, ct) ? NoContent() : NotFound(NoValido);

    [HttpGet("documento")]
    public async Task<IActionResult> Documento(Guid tenantId, string token, CancellationToken ct)
        => await _svc.PublicoDocumentoAsync(tenantId, token, ct) is { } d ? Ok(d) : NotFound(NoValido);

    [HttpPost("codigo")]
    public Task<IActionResult> Codigo(Guid tenantId, string token, CancellationToken ct)
        => Ejecutar(() => _svc.PublicoCodigoAsync(tenantId, token, ct));

    [HttpPost("firmar")]
    [RequestSizeLimit(5_000_000)]
    public Task<IActionResult> Firmar(Guid tenantId, string token, [FromBody] FirmarDocumentoRequest req, CancellationToken ct)
        => Ejecutar(() => _svc.PublicoFirmarAsync(tenantId, token, req, ct));

    [HttpPost("rechazar")]
    public Task<IActionResult> Rechazar(Guid tenantId, string token, [FromBody] RechazarFirmaRequest req, CancellationToken ct)
        => Ejecutar(() => _svc.PublicoRechazarAsync(tenantId, token, req?.Motivo ?? "", ct));

    private async Task<IActionResult> Ejecutar<T>(Func<Task<T?>> accion) where T : class
    {
        try { return await accion() is { } r ? Ok(r) : NotFound(NoValido); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
