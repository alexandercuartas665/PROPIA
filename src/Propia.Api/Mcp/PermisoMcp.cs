using System.Security.Claims;
using ModelContextProtocol;
using Propia.Api.Authorization;
using Propia.Api.Middleware;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;

namespace Propia.Api.Mcp;

/// <summary>
/// Permiso de quien pregunta, para las tools MCP: el mismo que exige la pantalla equivalente. Sin esto, un rol que no
/// puede crear una unidad en Mi Copropiedad si podria pidiendosela a Paty. El agente de WhatsApp corre como principal
/// de servicio, sin rol: sus tools las elige el administrador al configurarlo.
/// </summary>
public static class PermisoMcp
{
    /// <summary>Null = puede. Si no, el mensaje para el usuario. Equivale a [RequierePermiso(modulo, accion)].</summary>
    public static async Task<string?> FaltaAsync(IHttpContextAccessor http, IRolesService roles, string modulo, AccionPermiso accion, CancellationToken ct)
        => AgentCallContextMiddleware.EsPrincipalDispatcher(http.HttpContext?.User) || await AsistenteCarteraTools.PuedeAsync(http, roles, modulo, accion, ct)
            ? null
            : $"Tu rol no tiene permiso para {(accion == AccionPermiso.Crear ? "crear" : "editar")} en este m\u00f3dulo. P\u00eddelo al administrador.";

    /// <summary>Igual, para lo que la pantalla reserva al Administrador ([RequiereRol("Administrador")]).</summary>
    public static async Task<string?> FaltaAdminAsync(IHttpContextAccessor http, IRolesService roles, CancellationToken ct)
    {
        var user = http.HttpContext?.User;
        if (AgentCallContextMiddleware.EsPrincipalDispatcher(user)) return null;
        if (user is not null && Guid.TryParse(user.FindFirstValue("persona_id"), out var personaId)
            && string.Equals(await roles.GetRolActorAsync(personaId, ct, RequiereRolFilter.RolActivo(user)), "Administrador", StringComparison.OrdinalIgnoreCase)) return null;
        return "Los servicios de la copropiedad solo los ve y gestiona el Administrador.";
    }

    /// <summary>Para las consultas, que devuelven datos y no un resultado con mensaje: el motivo le llega al modelo como error de la tool.</summary>
    public static async Task ExigirAdminAsync(IHttpContextAccessor http, IRolesService roles, CancellationToken ct)
    {
        if (await FaltaAdminAsync(http, roles, ct) is { } falta) throw new McpException(falta);
    }
}
