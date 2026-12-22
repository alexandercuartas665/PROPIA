using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.InfraestructuraIa;
using Propia.Application.UsuariosAccesos;

namespace Propia.Api.Controllers;

/// <summary>
/// Asistente Paty (panel lateral de la app). Conversar y ver la configuracion: cualquier integrante del equipo
/// de la copropiedad activa (las tools MCP corren con SUS permisos via su token). Cambiar el agente o el nombre:
/// solo el Administrador, igual que la gestion de agentes de IA (IaController).
/// </summary>
[ApiController]
[Route("api/ia/asistente")]
[Authorize]
public class AsistenteController : ControllerBase
{
    private readonly IAsistentePatyService _paty;
    private readonly IPatyConversacionesService _conversaciones;
    private readonly IRolesService _roles;

    public AsistenteController(IAsistentePatyService paty, IPatyConversacionesService conversaciones, IRolesService roles)
    {
        _paty = paty;
        _conversaciones = conversaciones;
        _roles = roles;
    }

    [HttpGet]
    public async Task<ActionResult<AsistenteConfigDto>> Config(CancellationToken ct)
        => Ok(await ConNombreAsync(await _paty.ConfigAsync(await EsAdminAsync(ct), ct), ct));

    [HttpPut]
    [RequiereRol("Administrador")]
    public async Task<ActionResult<AsistenteConfigDto>> Actualizar([FromBody] ActualizarAsistenteRequest req, CancellationToken ct)
    {
        try { return Ok(await ConNombreAsync(await _paty.ActualizarAsync(req, ct), ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("mensajes")]
    public async Task<ActionResult<AsistenteRespuestaDto>> Mensaje([FromBody] AsistenteMensajeRequest req, CancellationToken ct)
    {
        if (req.ConversacionId is null) return Ok(await _paty.ResponderAsync(req, BearerToken(), ct));
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _conversaciones.ResponderAsync(u, req, BearerToken(), ct) is { } r ? Ok(r) : NotFound(new { error = NoExiste });
    }

    // =============================== conversaciones guardadas (Paty Studio) ===============================
    // Privadas: cada usuario ve y cambia solo las suyas, en la copropiedad activa. Una ajena responde 404.

    private const string NoExiste = "Esa conversaci\u00f3n no existe o fue eliminada.";

    [HttpGet("conversaciones")]
    public async Task<ActionResult<IReadOnlyList<PatyConversacionDto>>> Conversaciones(CancellationToken ct)
        => UsuarioId() is Guid u ? Ok(await _conversaciones.ListarAsync(u, ct)) : Unauthorized();

    [HttpGet("conversaciones/{id:guid}")]
    public async Task<ActionResult<PatyConversacionDetalleDto>> Conversacion(Guid id, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _conversaciones.ObtenerAsync(u, id, ct) is { } c ? Ok(c) : NotFound(new { error = NoExiste });
    }

    [HttpPost("conversaciones")]
    public async Task<ActionResult<PatyConversacionDto>> CrearConversacion([FromBody] CrearPatyConversacionRequest req, CancellationToken ct)
        => UsuarioId() is Guid u ? Ok(await _conversaciones.CrearAsync(u, req, ct)) : Unauthorized();

    [HttpPatch("conversaciones/{id:guid}")]
    public async Task<ActionResult<PatyConversacionDto>> ActualizarConversacion(Guid id, [FromBody] ActualizarPatyConversacionRequest req, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        try { return await _conversaciones.ActualizarAsync(u, id, req, ct) is { } c ? Ok(c) : NotFound(new { error = NoExiste }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("conversaciones/{id:guid}")]
    public async Task<IActionResult> EliminarConversacion(Guid id, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _conversaciones.EliminarAsync(u, id, ct) ? NoContent() : NotFound(new { error = NoExiste });
    }

    [HttpPost("conversaciones/{id:guid}/cancelar-propuesta")]
    public async Task<IActionResult> CancelarPropuesta(Guid id, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _conversaciones.CancelarPropuestaAsync(u, id, ct) ? NoContent() : Conflict(new { error = "Esa propuesta ya no est\u00e1 pendiente." });
    }

    private async Task<AsistenteConfigDto> ConNombreAsync(AsistenteConfigDto cfg, CancellationToken ct)
        => Guid.TryParse(User.FindFirstValue("persona_id"), out var p) ? cfg with { UsuarioNombre = await _conversaciones.NombreDeAsync(p, ct) } : cfg;

    private Guid? UsuarioId() => Guid.TryParse(User.FindFirstValue("user_id"), out var id) ? id : null;

    private async Task<bool> EsAdminAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId)) return false;
        var rol = await _roles.GetRolActorAsync(personaId, ct, RequiereRolFilter.RolActivo(User));
        return string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase);
    }

    private string? BearerToken()
    {
        var raw = Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        return raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? raw[prefix.Length..].Trim() : null;
    }
}
