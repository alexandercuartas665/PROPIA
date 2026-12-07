using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Propia.Application.Canales;

namespace Propia.Api.Controllers;

/// <summary>
/// Modulo Canales, Fase 4: enlace personal de un residente o proveedor a su canal (sin sesion). El token (firmado, 30
/// dias) acota copropiedad, canal y miembro; la vista solo trae lo visible para externos de su hilo. Limite: 20 mensajes
/// cada 10 minutos por enlace (IMemoryCache, igual que el registro publico de terceros).
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/publico/canales/{tenantId:guid}/{token}")]
public class PublicCanalesController : ControllerBase
{
    private const int MaxMensajes = 20;
    private static readonly TimeSpan VentanaLimite = TimeSpan.FromMinutes(10);
    private readonly ICanalPublicoService _svc;
    private readonly IMemoryCache _cache;

    public PublicCanalesController(ICanalPublicoService svc, IMemoryCache cache) { _svc = svc; _cache = cache; }

    [HttpGet]
    public async Task<IActionResult> Obtener(Guid tenantId, string token, CancellationToken ct)
        => await _svc.ObtenerAsync(tenantId, token, ct) is { } c ? Ok(c) : NotFound(new { error = "El enlace no es v\u00e1lido o ya venci\u00f3." });

    [HttpPost("mensajes")]
    public async Task<IActionResult> Enviar(Guid tenantId, string token, [FromBody] EnviarMensajePublicoRequest req, CancellationToken ct)
    {
        var clave = "canal-pub:" + token;
        var n = _cache.Get<int?>(clave) ?? 0;
        if (n >= MaxMensajes) return StatusCode(429, new { error = "Enviaste muchos mensajes seguidos. Espera unos minutos." });
        try
        {
            var m = await _svc.EnviarAsync(tenantId, token, req, ct);
            if (m is null) return NotFound(new { error = "El enlace no es v\u00e1lido o ya venci\u00f3." });
            _cache.Set(clave, n + 1, VentanaLimite);
            return Ok(m);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
