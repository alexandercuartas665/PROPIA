using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Common;
using Propia.Application.Directorio;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Controllers;

/// <summary>
/// Registro PUBLICO de terceros (link que comparte la copropiedad): el proveedor sube su RUT, Camara de Comercio o
/// certificacion bancaria sin iniciar sesion; la IA los lee y el tercero queda CREADO directo (decision de Alex) con
/// sus documentos. Mismo patron que el PQRSD publico: la copropiedad va en el link, debe estar activa, y hay limite
/// de envios por IP. No expone datos del Directorio: solo devuelve el nombre del tercero creado.
/// </summary>
[ApiController]
[Route("api/publico/terceros")]
[AllowAnonymous]
public class PublicTercerosController : ControllerBase
{
    /// <summary>Lecturas con IA por IP y copropiedad cada hora (cada documento = una lectura). No se usa el limitador
    /// "auth" (15/min): un proveedor que sube varios documentos a la vez lo excederia.</summary>
    public const int MaxDocumentosPorHora = 20;

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ITercerosIaService _terceros;
    private readonly IMemoryCache _cache;
    private readonly ILogger<PublicTercerosController> _log;
    private readonly ITimeLimitedDataProtector _clave;

    /// <summary>Vigencia de la clave que entrega el registro para anotar los contactos del tercero.</summary>
    public static readonly TimeSpan VigenciaClave = TimeSpan.FromHours(2);

    public PublicTercerosController(PropiaDbContext db, ITenantContext tenant, ITercerosIaService terceros, IMemoryCache cache,
        ILogger<PublicTercerosController> log, IDataProtectionProvider dp)
    {
        _db = db; _tenant = tenant; _terceros = terceros; _cache = cache; _log = log;
        _clave = dp.CreateProtector("Propia.TercerosRegistroPublico.Contactos").ToTimeLimitedDataProtector();
    }

    /// <summary>Nombre y logo de la copropiedad para el encabezado del formulario (404 si no existe o no esta activa).</summary>
    [HttpGet("{tenantId:guid}/config")]
    public async Task<IActionResult> Config(Guid tenantId, CancellationToken ct)
    {
        var t = await _db.Tenants.AsNoTracking().Where(x => x.Id == tenantId && x.Estado == EstadoCopropiedad.Activa)
            .Select(x => new { x.Nombre, x.LogoUrl }).FirstOrDefaultAsync(ct);
        return t is null ? NotFound(new { error = "Copropiedad no disponible." }) : Ok(new { nombre = t.Nombre, logoUrl = t.LogoUrl });
    }

    /// <summary>Lee un documento con el Agente Documental de la copropiedad (perfil tercero). No guarda el archivo.</summary>
    [HttpPost("{tenantId:guid}/leer")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> Leer(Guid tenantId, [FromBody] OcrController.ExtraerAgenteRequest req, CancellationToken ct)
    {
        if (await ValidarAsync(tenantId, contar: true, ct) is { } error) return error;
        var ocr = ActivatorUtilities.CreateInstance<OcrController>(HttpContext.RequestServices);
        ocr.ControllerContext = ControllerContext;
        var res = await ocr.ExtraerAgenteParaCopropiedadAsync(req with { Perfil = "tercero", PdfBase64 = null }, tenantId, ct);
        // Lo que leyo la IA queda anotado en el servidor (por copropiedad e IP, 2 horas): el registro solo
        // acepta datos que salieron de una lectura real, no datos inventados por quien llama al API.
        if (res is OkObjectResult { Value: { } valor }) AnotarLeidos(tenantId, valor);
        return res;
    }

    /// <summary>Vigencia de lo leido por la IA para poder registrarlo.</summary>
    public static readonly TimeSpan VigenciaLectura = TimeSpan.FromHours(2);

    private string ClaveLeidos(Guid tenantId) => ClaveLecturas(tenantId, ClienteIp());

    /// <summary>Clave de cache de lo leido por la IA (publica para las pruebas).</summary>
    public static string ClaveLecturas(Guid tenantId, string ip) => $"terpub-leidos:{tenantId:N}:{ip}";

    private void AnotarLeidos(Guid tenantId, object valor)
    {
        try
        {
            var json = System.Text.Json.JsonSerializer.SerializeToElement(valor, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            if (!json.TryGetProperty("campos", out var campos) || campos.ValueKind != System.Text.Json.JsonValueKind.Array) return;
            var set = _cache.GetOrCreate(ClaveLeidos(tenantId), e =>
            {
                e.AbsoluteExpirationRelativeToNow = VigenciaLectura;
                return new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
            })!;
            foreach (var c in campos.EnumerateArray())
                if (c.TryGetProperty("valor", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
                    && v.GetString() is { Length: > 0 } t)
                    set.TryAdd(t.Trim(), 0);
        }
        catch { /* sin lectura anotada el registro se rechaza; no rompe la lectura */ }
    }

    /// <summary>Null si todos los datos enviados salieron de una lectura de la IA de esta copropiedad desde esta IP.</summary>
    private string? DatosNoLeidos(Guid tenantId, TerceroLeidoRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Nit) && string.IsNullOrWhiteSpace(req.NumeroIdentificacion))
            return "No encontramos el NIT ni el n\u00famero de documento. Sube un documento legible.";
        if (!_cache.TryGetValue(ClaveLeidos(tenantId), out System.Collections.Concurrent.ConcurrentDictionary<string, byte>? set) || set is null)
            return "Primero sube el documento para leerlo.";
        var valores = typeof(TerceroLeidoRequest).GetProperties()
            .Where(pi => pi.PropertyType == typeof(string))
            .Select(pi => (pi.GetValue(req) as string)?.Trim())
            .Where(v => !string.IsNullOrEmpty(v));
        return valores.All(v => set.ContainsKey(v!)) ? null
            : "Los datos no coinciden con lo le\u00eddo en el documento. Vuelve a subirlo.";
    }

    /// <summary>Crea (o completa) el tercero con lo leido y le asocia el documento.</summary>
    [HttpPost("{tenantId:guid}/registrar")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<IActionResult> Registrar(Guid tenantId, [FromForm] IFormFile? file, [FromForm] string? datos, [FromForm] string? website,
        [FromForm] bool acepta, CancellationToken ct)
    {
        // Honeypot: un bot que llena el campo oculto se descarta sin pistas.
        if (!string.IsNullOrWhiteSpace(website)) return BadRequest(new { error = "No se pudo procesar la solicitud." });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Falta el archivo." });
        // T10: sin la autorizacion de tratamiento de datos no se registra (y con ella queda evidencia).
        if (!acepta) return BadRequest(new { error = "Debes autorizar el tratamiento de tus datos para registrarte." });
        var ct0 = (file.ContentType ?? "").ToLowerInvariant();
        if (!ct0.Contains("pdf") && !ct0.StartsWith("image/")) return BadRequest(new { error = "Sube el documento en PDF o como foto (JPG o PNG)." });
        if (await ValidarAsync(tenantId, contar: false, ct) is { } error) return error;

        TerceroLeidoRequest? req;
        try { req = System.Text.Json.JsonSerializer.Deserialize<TerceroLeidoRequest>(datos ?? "{}", new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)); }
        catch { return BadRequest(new { error = "Los datos leidos no son validos." }); }
        req ??= new TerceroLeidoRequest();
        if (DatosNoLeidos(tenantId, req) is { } motivo) return BadRequest(new { error = motivo });
        // Limite de registros por IP y copropiedad (aparte del de lecturas).
        if (await ValidarAsync(tenantId, contar: true, ct, prefijo: "terpub-reg") is { } limite) return limite;
        try
        {
            await using var s = file.OpenReadStream();
            var r = await _terceros.CrearDesdeDocumentoAsync(req, file.FileName, file.ContentType, file.Length, s, ct,
                new ConsentimientoDatos(ClienteIp()));
            // clave: firmada y con vencimiento; solo quien registro el tercero puede anotarle contactos (no expone el id).
            // grupo: agrupa en el resumen los documentos que cayeron en el mismo tercero.
            var clave = _clave.Protect($"{tenantId:N}|{(int)r.Tipo}|{r.Id:N}", VigenciaClave);
            return Ok(new
            {
                nombre = r.Nombre,
                creado = r.Creado,
                documento = r.DocumentoAsociado,
                representante = r.RepresentanteLegal,
                esEmpresa = r.Tipo == EntidadDirectorio.Empresa,
                grupo = Grupo(tenantId, r.Id),
                clave
            });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Pagina publica: el proveedor no ve detalles tecnicos; el detalle queda en el log para la administracion.
            _log.LogError(ex, "Registro publico de tercero fallo (copropiedad {TenantId}, archivo {Archivo})", tenantId, file.FileName);
            return StatusCode(500, new { error = "No pudimos registrar este documento. Intenta de nuevo o envíalo a la administración." });
        }
    }

    /// <summary>Contactos que anota el proveedor al terminar el registro (personas de la empresa y correos de facturacion).</summary>
    [HttpPost("{tenantId:guid}/contactos")]
    public async Task<IActionResult> Contactos(Guid tenantId, [FromBody] ContactosRegistroRequest req, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.Website)) return BadRequest(new { error = "No se pudo procesar la solicitud." });
        if (LeerClave(req.Clave, tenantId) is not { } ent)
            return BadRequest(new { error = "El registro venció. Vuelve a subir un documento para anotar los contactos." });
        if (await ValidarAsync(tenantId, contar: false, ct) is { } error) return error;
        try
        {
            var n = await _terceros.AgregarContactosAsync(ent.Tipo, ent.Id, req.Contactos ?? new(), req.CorreosFacturacion ?? new(), ct);
            return Ok(new { guardados = n });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(ex, "Contactos del registro publico de tercero fallaron (copropiedad {TenantId})", tenantId);
            return StatusCode(500, new { error = "No pudimos guardar los contactos. Intenta de nuevo." });
        }
    }

    public sealed record ContactosRegistroRequest(string? Clave, List<ContactoTerceroRequest>? Contactos, List<string>? CorreosFacturacion,
        string? Website = null);

    private (EntidadDirectorio Tipo, Guid Id)? LeerClave(string? clave, Guid tenantId)
    {
        if (string.IsNullOrWhiteSpace(clave)) return null;
        try
        {
            var p = _clave.Unprotect(clave).Split('|');
            if (p.Length != 3 || !Guid.TryParse(p[0], out var t) || t != tenantId || !int.TryParse(p[1], out var tipo)
                || !Enum.IsDefined(typeof(EntidadDirectorio), tipo) || !Guid.TryParse(p[2], out var id)) return null;
            return ((EntidadDirectorio)tipo, id);
        }
        catch (CryptographicException) { return null; }   // alterada o vencida
    }

    private static string Grupo(Guid tenantId, Guid id)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{tenantId:N}{id:N}")))[..16].ToLowerInvariant();

    // Copropiedad activa + limite por IP; fija la copropiedad del link en el request (RLS) como el PQRSD publico.
    private async Task<IActionResult?> ValidarAsync(Guid tenantId, bool contar, CancellationToken ct, string prefijo = "terpub")
    {
        var activa = await _db.Tenants.AsNoTracking().AnyAsync(x => x.Id == tenantId && x.Estado == EstadoCopropiedad.Activa, ct);
        if (!activa) return NotFound(new { error = "Copropiedad no disponible." });
        var key = $"{prefijo}:{tenantId:N}:{ClienteIp()}";
        var usados = _cache.GetOrCreate(key, e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1); return 0; });
        if (usados >= MaxDocumentosPorHora)
            return StatusCode(429, new { error = "Has enviado muchos documentos en poco tiempo. Intenta de nuevo en una hora." });
        if (contar) _cache.Set(key, usados + 1, TimeSpan.FromHours(1));
        _tenant.SetTenant(tenantId);
        await _db.Database.CloseConnectionAsync();   // el interceptor aplica app.tenant_id al reabrir
        return null;
    }

    private string ClienteIp()
    {
        var fwd = Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrWhiteSpace(fwd)) return fwd.Split(',')[0].Trim();
        return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
    }
}
