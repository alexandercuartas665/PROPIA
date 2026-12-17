using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Propia.Api.Security;
using Propia.Api.Authorization;
using Propia.Application.Firmas;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;

namespace Propia.Api.Controllers;

/// <summary>
/// Modulo Firmas (2026-12-16): sobres de firma electronica. FIRMAS Ver = entrar al modulo (menu). Ver y gestionar
/// TODAS las solicitudes (enviar, recordar, cancelar, agregar firmante) = FIRMAS Editar; sin el, cada quien ve solo
/// las que creo o donde firma. Crear = FIRMAS Crear. Eliminar borradores = autor o FIRMAS Eliminar. Firmar y rechazar dependen
/// solo de ser el firmante en su turno. Errores de validacion = 400; sobres ajenos = 404.
/// </summary>
[ApiController]
[Authorize]
[Route("api/firmas")]
public class FirmasController : ControllerBase, IActionFilter
{
    private readonly IFirmasService _svc;
    private readonly IRolesService _roles;
    public FirmasController(IFirmasService svc, IRolesService roles) { _svc = svc; _roles = roles; }

    /// <summary>Evidencia: direccion y navegador de la persona (cabeceras internas de la Web, ver LimiteIntentos.Cliente).</summary>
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
    public Task<IActionResult> Listar(CancellationToken ct)
        => ConPersona(async p => Ok(await _svc.ListarAsync(p, await TieneAsync(AccionPermiso.Editar, ct), ct)));

    /// <summary>Cuantos documentos le toca firmar AHORA al usuario (insignia del menu y de la pestana).</summary>
    [HttpGet("por-firmar/cuenta")]
    public Task<IActionResult> CuentaPorFirmar(CancellationToken ct)
        => ConPersona(async p => Ok(new { total = await _svc.CuentaPorFirmarAsync(p, ct) }));

    [HttpGet("candidatos")]
    public Task<IActionResult> Candidatos(CancellationToken ct) => ConPersona(async p => Ok(await _svc.CandidatosAsync(p, ct)));

    [HttpGet("configuracion")]
    public async Task<IActionResult> Configuracion(CancellationToken ct) => Ok(await _svc.ConfiguracionAsync(ct));

    [HttpPut("configuracion")]
    [RequierePermiso(ModuloCodigo.Firmas, AccionPermiso.Editar)]
    public Task<IActionResult> GuardarConfiguracion([FromBody] FirmaConfiguracionDto req, CancellationToken ct)
        => Validar(async () => Ok(await _svc.GuardarConfiguracionAsync(req, ct)));

    [HttpGet("mi-firma")]
    public Task<IActionResult> MiFirma(CancellationToken ct) => ConPersona(async p => Ok(await _svc.MiFirmaGuardadaAsync(p, ct)));

    [HttpGet("{id:guid}")]
    public Task<IActionResult> Detalle(Guid id, CancellationToken ct) => ConPersona(async p =>
    {
        var gestion = await TieneAsync(AccionPermiso.Editar, ct);
        var d = await _svc.DetalleAsync(id, p, gestion, gestion, ct);
        return d is null ? NotFound() : Ok(d);
    });

    /// <summary>PDF original (firmado=false) o sellado (firmado=true) como data URI para el visor y la descarga.</summary>
    [HttpGet("{id:guid}/documento")]
    public Task<IActionResult> Documento(Guid id, [FromQuery] bool firmado, CancellationToken ct) => ConPersona(async p =>
    {
        var d = await _svc.DocumentoAsync(id, firmado, p, await TieneAsync(AccionPermiso.Editar, ct), ct);
        return d is null ? NotFound() : Ok(d);
    });

    [HttpPost]
    [RequierePermiso(ModuloCodigo.Firmas, AccionPermiso.Crear)]
    [RequestSizeLimit(30_000_000)]
    public Task<IActionResult> Crear([FromBody] CrearSolicitudFirmaRequest req, CancellationToken ct)
        => ConPersona(p => Validar(async () => Ok(await _svc.CrearAsync(req with { DocumentoArchivoId = null }, p, ct))));

    /// <summary>Ola 3: "Enviar a firma" desde un PDF de Documentos/Expedientes (o del expediente de un contrato). El
    /// filtro de acceso valida que el usuario pueda VER ese documento; el PDF lo lee el servidor (no viaja en el body).</summary>
    [HttpPost("desde-documento/{documentoId:guid}")]
    [RequierePermiso(ModuloCodigo.Firmas, AccionPermiso.Crear)]
    [AccesoFolder(AccionFolder.Ver, "documentoId", OrigenFolder.Documento)]
    public Task<IActionResult> CrearDesdeDocumento(Guid documentoId, [FromBody] CrearSolicitudFirmaRequest req, CancellationToken ct)
        => ConPersona(p => Validar(async () => Ok(await _svc.CrearAsync(req with { DocumentoArchivoId = documentoId, DocumentoBase64 = "" }, p, ct))));

    /// <summary>Ola 3: estado de firma de varios documentos (insignias en Documentos/Expedientes).</summary>
    [HttpPost("estado-documentos")]
    public Task<IActionResult> EstadoDocumentos([FromBody] List<Guid>? ids, CancellationToken ct)
        => ConPersona(async p => Ok(await _svc.EstadoDocumentosAsync(ids ?? new(), p, ct)));

    /// <summary>Ola 3: PDFs del expediente de un contrato, para elegir cual enviar a firma.</summary>
    [HttpGet("pdfs-contrato/{contratoId:guid}")]
    public async Task<IActionResult> PdfsContrato(Guid contratoId, CancellationToken ct) => Ok(await _svc.PdfsDeContratoAsync(contratoId, ct));

    [HttpPost("{id:guid}/enviar")]
    public Task<IActionResult> Enviar(Guid id, CancellationToken ct)
        => Gestion(AccionPermiso.Editar, (p, g) => _svc.EnviarAsync(id, p, g, ct), ct);

    [HttpPost("{id:guid}/cancelar")]
    public Task<IActionResult> Cancelar(Guid id, [FromBody] CancelarFirmaRequest? req, CancellationToken ct)
        => Gestion(AccionPermiso.Editar, (p, g) => _svc.CancelarAsync(id, req?.Motivo, p, g, ct), ct);

    [HttpDelete("{id:guid}")]
    public Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
        => Gestion(AccionPermiso.Eliminar, (p, g) => _svc.EliminarAsync(id, p, g, ct), ct);

    [HttpPost("{id:guid}/recordar")]
    public Task<IActionResult> Recordar(Guid id, CancellationToken ct) => ConPersona(p => Validar(async () =>
    {
        try { return Ok(new { avisados = await _svc.RecordarAsync(id, p, await TieneAsync(AccionPermiso.Editar, ct), ct) }); }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { error = ex.Message }); }
    }));

    [HttpPost("{id:guid}/firmantes")]
    public Task<IActionResult> AgregarFirmante(Guid id, [FromBody] NuevoFirmanteRequest req, CancellationToken ct)
        => Gestion(AccionPermiso.Editar, (p, g) => _svc.AgregarFirmanteAsync(id, req, p, g, ct), ct);

    // ----- Firmantes externos (Ola 2): enlace personal y reenvio por correo -----

    [HttpGet("{id:guid}/firmantes/{firmanteId:guid}/enlace")]
    public Task<IActionResult> Enlace(Guid id, Guid firmanteId, CancellationToken ct) => ConPersona(async p =>
    {
        try
        {
            var ruta = await _svc.EnlaceFirmanteAsync(id, firmanteId, p, await TieneAsync(AccionPermiso.Editar, ct), ct);
            return ruta is null ? NotFound() : Ok(new EnlaceFirmaDto(ruta));
        }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    });

    [HttpPost("{id:guid}/firmantes/{firmanteId:guid}/reenviar")]
    public Task<IActionResult> Reenviar(Guid id, Guid firmanteId, CancellationToken ct)
        => Gestion(AccionPermiso.Editar, async (p, g) =>
        {
            try { return await _svc.ReenviarEnlaceAsync(id, firmanteId, p, g, ct); }
            catch (KeyNotFoundException) { return false; }
        }, ct);

    // ----- Lado del firmante (sin permiso del modulo: basta ser el firmante) -----

    [HttpPost("{id:guid}/visto")]
    public Task<IActionResult> Visto(Guid id, CancellationToken ct)
        => ConPersona(async p => await _svc.MarcarVistoAsync(id, p, ct) ? NoContent() : NotFound());

    [HttpPost("{id:guid}/codigo")]
    public Task<IActionResult> Codigo(Guid id, CancellationToken ct) => Firmante(p => _svc.SolicitarCodigoAsync(id, p, ct));

    [HttpPost("{id:guid}/firmar")]
    [RequestSizeLimit(5_000_000)]
    public Task<IActionResult> Firmar(Guid id, [FromBody] FirmarDocumentoRequest req, CancellationToken ct)
        => Firmante(p => _svc.FirmarAsync(id, req, p, ct));

    [HttpPost("{id:guid}/rechazar")]
    public Task<IActionResult> Rechazar(Guid id, [FromBody] RechazarFirmaRequest req, CancellationToken ct)
        => Firmante(p => _svc.RechazarAsync(id, req?.Motivo ?? "", p, ct));

    // ----- Helpers -----

    private async Task<IActionResult> Firmante<T>(Func<Guid, Task<T>> accion) => await ConPersona(async p =>
    {
        try { return Ok(await accion(p)); }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (UnauthorizedAccessException ex) { return StatusCode(403, new { error = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    });

    private async Task<IActionResult> Gestion(AccionPermiso accion, Func<Guid, bool, Task<bool>> f, CancellationToken ct)
        => await ConPersona(async p =>
        {
            try { return await f(p, await TieneAsync(accion, ct)) ? NoContent() : NotFound(); }
            catch (UnauthorizedAccessException ex) { return StatusCode(403, new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
        });

    private async Task<IActionResult> ConPersona(Func<Guid, Task<IActionResult>> accion)
    {
        if (!Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId))
            return PermisoDenegado.Respuesta("sin_persona", ModuloCodigo.Firmas, AccionPermiso.Ver);
        return await accion(personaId);
    }

    /// <summary>Permiso efectivo del usuario en FIRMAS (el Administrador siempre lo tiene).</summary>
    private async Task<bool> TieneAsync(AccionPermiso accion, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId)) return false;
        var rolActivo = RequiereRolFilter.RolActivo(User);
        var rol = await _roles.GetRolActorAsync(personaId, ct, rolActivo);
        if (string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase)) return true;
        var permisos = await _roles.GetPermisosEfectivosAsync(personaId, ct, rolActivo);
        return permisos.Any(p => p.ModuloCodigo == ModuloCodigo.Firmas && p.Accion == accion && p.Habilitado);
    }

    private async Task<IActionResult> Validar(Func<Task<IActionResult>> accion)
    {
        try { return await accion(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
