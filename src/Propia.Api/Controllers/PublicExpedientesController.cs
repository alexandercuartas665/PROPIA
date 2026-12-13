using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Propia.Application.Documentos;

namespace Propia.Api.Controllers;

/// <summary>
/// Ola 5 de Expedientes: lo que ve quien abre el enlace publico de un expediente (sin usuario). Se resuelve por
/// (copropiedad, token aleatorio): un enlace vencido, anulado o de otra copropiedad responde 404.
/// </summary>
[ApiController]
[Propia.Api.Authorization.ReglaComoErrorClaro]
[Route("api/publico/expedientes")]
[AllowAnonymous]
[EnableRateLimiting("auth")]
public class PublicExpedientesController : ControllerBase
{
    private const string NoDisponible = "Este enlace no es v\u00e1lido, venci\u00f3 o fue anulado.";
    private readonly IExpedienteEnlacesService _svc;
    private readonly IMemoryCache _cache;

    public PublicExpedientesController(IExpedienteEnlacesService svc, IMemoryCache cache)
    {
        _svc = svc;
        _cache = cache;
    }

    [HttpGet("{tenantId:guid}/{token}")]
    public async Task<IActionResult> Ver(Guid tenantId, string token, CancellationToken ct)
    {
        var dto = await _svc.ObtenerPublicoAsync(tenantId, token, ct);
        return dto is null ? NotFound(new { error = NoDisponible }) : Ok(dto);
    }

    /// <summary>
    /// Archivo del enlace. Valida el enlace en CADA descarga (antes se entregaba la URL directa del storage y seguia
    /// abriendo despues de anular). PDF e imagenes se abren en el navegador; lo demas se descarga.
    /// Sin el cupo "auth" (15/min, pensado para adivinar claves): abrir varios archivos lo agotaba, y el token es de
    /// 32 caracteres al azar (no se puede adivinar probando).
    /// </summary>
    [HttpGet("{tenantId:guid}/{token}/archivos/{documentoId:guid}")]
    [DisableRateLimiting]
    public async Task<IActionResult> Descargar(Guid tenantId, string token, Guid documentoId, CancellationToken ct)
    {
        var f = await _svc.DescargarPublicoAsync(tenantId, token, documentoId, ct);
        if (f is null) return NotFound(new { error = NoDisponible });
        Response.Headers.CacheControl = "no-store";
        var mime = f.Mime.ToLowerInvariant();
        return SeAbreEnNavegador.Contains(mime) ? File(f.Contenido, mime) : File(f.Contenido, "application/octet-stream", f.Nombre);
    }

    /// <summary>Tipos que se muestran en el navegador. Nada que pueda ejecutar script (ni html ni svg).</summary>
    private static readonly HashSet<string> SeAbreEnNavegador = new(StringComparer.Ordinal)
    {
        "application/pdf", "image/png", "image/jpeg", "image/gif", "image/webp", "image/bmp",
    };

    [HttpPost("{tenantId:guid}/{token}/carpetas/{carpetaId:guid}/documentos")]
    [RequestSizeLimit(27_000_000)]
    public async Task<IActionResult> Subir(Guid tenantId, string token, Guid carpetaId, IFormFile file, CancellationToken ct)
    {
        // Anti-abuso: maximo 10 archivos por enlace cada 10 minutos.
        var key = $"expup:{tenantId:N}:{token}";
        var intentos = _cache.GetOrCreate(key, e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10); return 0; });
        if (intentos >= 10)
            return StatusCode(429, new { error = "Enviaste varios archivos en poco tiempo. Intenta de nuevo m\u00e1s tarde." });
        _cache.Set(key, intentos + 1, TimeSpan.FromMinutes(10));

        var err = await Propia.Api.Security.AdjuntoPqrsdValidation.ValidarAsync(file, ct);
        if (err is not null) return BadRequest(new { error = err });
        try
        {
            await using var stream = file.OpenReadStream();
            var dto = await _svc.SubirPublicoAsync(tenantId, token, carpetaId, file.FileName,
                string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.Length, stream, ct);
            return dto is null ? NotFound(new { error = NoDisponible }) : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
