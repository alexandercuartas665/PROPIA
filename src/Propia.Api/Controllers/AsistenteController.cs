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
    private readonly IRolesService _roles;

    public AsistenteController(IAsistentePatyService paty, IRolesService roles)
    {
        _paty = paty;
        _roles = roles;
    }

    [HttpGet]
    public async Task<ActionResult<AsistenteConfigDto>> Config(CancellationToken ct)
        => Ok(await _paty.ConfigAsync(await EsAdminAsync(ct), ct));

    [HttpPut]
    [RequiereRol("Administrador")]
    public async Task<ActionResult<AsistenteConfigDto>> Actualizar([FromBody] ActualizarAsistenteRequest req, CancellationToken ct)
    {
        try { return Ok(await _paty.ActualizarAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("mensajes")]
    public async Task<ActionResult<AsistenteRespuestaDto>> Mensaje([FromBody] AsistenteMensajeRequest req, CancellationToken ct)
        => Ok(await _paty.ResponderAsync(req, BearerToken(), ct));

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
