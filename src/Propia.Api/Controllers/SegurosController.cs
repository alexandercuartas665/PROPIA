using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Domain.Enums;
using Propia.Application.Seguros;
using Propia.Infrastructure.Storage;

namespace Propia.Api.Controllers;

/// <summary>Modulo Seguros (Ola 4): polizas, campos dinamicos y reclamaciones.</summary>
[ApiController]
[Route("api/seguros")]

[Authorize]  // S-06: GET abiertos al tenant; escrituras gateadas a Administrador (ver metodos)
public class SegurosController : ControllerBase
{
    private readonly ISegurosService _svc;
    private readonly IBlobStorage _storage;
    public SegurosController(ISegurosService svc, IBlobStorage storage) { _svc = svc; _storage = storage; }

    // ---- Polizas ----
    [HttpGet("polizas")] public async Task<IActionResult> List(CancellationToken ct) => Ok(await _svc.ListPolizasAsync(ct));

    [HttpGet("polizas/{id:guid}")]
    public async Task<IActionResult> Obtener(Guid id, CancellationToken ct)
        => await _svc.ObtenerPolizaAsync(id, ct) is { } p ? Ok(p) : NotFound();

    [HttpPost("polizas")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> Crear([FromBody] CrearPolizaRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearPolizaAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("polizas/{id:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> Actualizar(Guid id, [FromBody] ActualizarPolizaRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarPolizaAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("polizas/{id:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
        => await _svc.EliminarPolizaAsync(id, ct) ? NoContent() : NotFound();

    /// <summary>Descarga gateada del PDF ORIGEN de la poliza (base64, para propiaUI.downloadBase64).</summary>
    [HttpGet("polizas/{id:guid}/pdf-origen")]
    public async Task<IActionResult> DescargarPdfOrigen(Guid id, CancellationToken ct)
    {
        var d = await _svc.DescargarPdfOrigenAsync(id, ct);
        return d is null
            ? NotFound()
            : Ok(new { nombreArchivo = d.NombreArchivo, tipoMime = d.ContentType, contenidoBase64 = Convert.ToBase64String(d.Contenido) });
    }

    // ---- Campos personalizados (EAV) ----
    [HttpGet("campos")] public async Task<IActionResult> ListCampos(CancellationToken ct) => Ok(await _svc.ListCamposAsync(ct));

    [HttpPost("campos")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> CrearCampo([FromBody] CrearPolizaCampoRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearCampoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("campos/{campoId:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> ActualizarCampo(Guid campoId, [FromBody] ActualizarPolizaCampoRequest req, CancellationToken ct)
        => await _svc.ActualizarCampoAsync(campoId, req, ct) ? NoContent() : NotFound();

    [HttpDelete("campos/{campoId:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> EliminarCampo(Guid campoId, CancellationToken ct)
        => await _svc.EliminarCampoAsync(campoId, ct) ? NoContent() : NotFound();

    [HttpPut("polizas/{id:guid}/campo-valor/{campoId:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> GuardarCampoValor(Guid id, Guid campoId, [FromBody] GuardarPolizaCampoValorRequest req, CancellationToken ct)
        => await _svc.GuardarCampoValorAsync(id, campoId, req, ct) ? NoContent() : NotFound();

    // ---- Selector de Campos (Fase 1): rutas estandar {prefijo}-campos como las demas entidades, ADITIVAS
    // (las rutas /campos de arriba siguen vivas para no romper la UI actual). Adaptadores finos: delegan en
    // los mismos servicios, sin logica nueva. prefijo = "polizas". ----
    [HttpGet("polizas-campos")]
    public async Task<IActionResult> ListPolizaCamposStd(CancellationToken ct) => Ok(await _svc.ListCamposAsync(ct));

    [HttpPost("polizas-campos")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> CrearPolizaCampoStd([FromBody] CrearPolizaCampoRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearCampoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("polizas-campos/{definicionId:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> ActualizarPolizaCampoStd(Guid definicionId, [FromBody] ActualizarPolizaCampoRequest req, CancellationToken ct)
        => await _svc.ActualizarCampoAsync(definicionId, req, ct) ? NoContent() : NotFound();

    [HttpDelete("polizas-campos/{definicionId:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> EliminarPolizaCampoStd(Guid definicionId, CancellationToken ct)
        => await _svc.EliminarCampoAsync(definicionId, ct) ? NoContent() : NotFound();

    [HttpGet("polizas-campos-valores")]
    public async Task<IActionResult> ListTodosCamposValoresPoliza(CancellationToken ct) => Ok(await _svc.ListTodosCamposValoresPolizaAsync(ct));

    [HttpGet("polizas/{id:guid}/campos-din")]
    public async Task<IActionResult> ListCamposDinPoliza(Guid id, CancellationToken ct) => Ok(await _svc.ListCamposDinPolizaAsync(id, ct));

    [HttpPut("polizas/{id:guid}/campos/{definicionId:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> SetPolizaCampoValorStd(Guid id, Guid definicionId, [FromBody] GuardarPolizaCampoValorRequest req, CancellationToken ct)
        => await _svc.GuardarCampoValorAsync(id, definicionId, req, ct) ? NoContent() : NotFound();

    // ---- Reclamaciones (Ola 5) ----
    [HttpGet("polizas/{id:guid}/reclamaciones")]
    public async Task<IActionResult> ListReclamaciones(Guid id, CancellationToken ct) => Ok(await _svc.ListReclamacionesAsync(id, ct));

    [HttpPost("polizas/{id:guid}/reclamaciones")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> CrearReclamacion(Guid id, [FromBody] CrearReclamacionRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearReclamacionAsync(id, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("reclamaciones/{reclamacionId:guid}/cerrar")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> CerrarReclamacion(Guid reclamacionId, [FromBody] CerrarReclamacionRequest req, CancellationToken ct)
    {
        // K-09: sin este catch la validacion del monto reconocido saldria como 500 en vez de 400
        // (el resto de escrituras de polizas si lo mapeaban).
        try { return await _svc.CerrarReclamacionAsync(reclamacionId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---- Hilo de actividad (chat) de reclamaciones, por-poliza (MVP) ----
    [HttpGet("polizas/{id:guid}/comentarios")]
    public async Task<IActionResult> ListComentarios(Guid id, CancellationToken ct) => Ok(await _svc.ListComentariosAsync(id, ct));

    [HttpPost("polizas/{id:guid}/comentarios")]
    [RequiereRol("Administrador")]  // consistente con las escrituras de reclamaciones; RBAC de comentarios a revisar con Alex
    public async Task<IActionResult> AgregarComentario(Guid id, [FromBody] AgregarComentarioPolizaRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.AgregarComentarioAsync(id, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ---- Documentos/adjuntos de una poliza (caratula, certificados, anexos). Espejo de equipos/documentos. ----
    [HttpGet("polizas/{id:guid}/documentos")]
    public async Task<IActionResult> ListDocumentos(Guid id, CancellationToken ct) => Ok(await _svc.ListDocumentosAsync(id, ct));

    [HttpPost("polizas/{id:guid}/documentos")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible (consistente con el resto del modulo)
    [RequestSizeLimit(11_000_000)]
    public async Task<IActionResult> SubirDocumento(Guid id, IFormFile file,
        [FromServices] Propia.Application.Documentos.IPolizaExpedienteDocumentos expedientes, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 10_000_000) return BadRequest(new { error = "Maximo 10 MB." });
        var ext = System.IO.Path.GetExtension(file.FileName);
        var key = $"tenants/{tenantId:N}/polizas/{id:N}/docs/{Guid.NewGuid():N}{ext}";
        await using var stream = file.OpenReadStream();
        var url = Absolutizar(await _storage.UploadAsync(key, stream, file.ContentType, ct));
        var dto = await _svc.AgregarDocumentoAsync(id, file.FileName, url, ct);
        if (dto is null) return BadRequest(new { error = "No se pudo registrar el documento." });
        // El documento tambien queda en el expediente de la poliza (best-effort: ya quedo guardado).
        try { await expedientes.SincronizarAsync(id, ct); } catch { }
        return Ok(dto);
    }

    /// <summary>Expediente PROPIO de la poliza en Documentos (lo crea si falta y refleja sus documentos). Ola 4.</summary>
    [HttpGet("polizas/{id:guid}/expediente-documentos")]
    public async Task<IActionResult> ExpedienteDocumentos(Guid id, [FromServices] Propia.Application.Documentos.IPolizaExpedienteDocumentos expedientes, CancellationToken ct)
        => await expedientes.AsegurarAsync(id, ct) is { } e ? Ok(e) : NotFound();

    [HttpDelete("polizas/documentos/{docId:guid}")]
    [RequiereRol("Administrador")]  // S-06: escritura sensible
    public async Task<IActionResult> EliminarDocumento(Guid docId, CancellationToken ct)
        => await _svc.EliminarDocumentoAsync(docId, ct) ? NoContent() : NotFound();

    private Guid? GetTenantId() => Guid.TryParse(User.FindFirstValue("tenant_id"), out var g) ? g : null;
    private string Absolutizar(string url) => url;
}
