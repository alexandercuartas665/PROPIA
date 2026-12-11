using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using Propia.Api.Authorization;
using Propia.Application.UsuariosAccesos;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Middleware;

/// <summary>
/// Quien entra con un rol de residente (categoria PortalResidente) solo usa PQRSD (decision de Alex, 2026-12-11).
/// La matriz de roles le daba Ver en otros modulos y los GET son abiertos al tenant: podia leer el directorio, los
/// contratos, la porteria, los correos y las polizas. Aqui se corta todo /api, /hubs y /mcp salvo PQRSD (que ademas
/// filtra lo suyo con ResidenteSoloSusCasos) y lo propio de la cuenta. Va despues de TenantMiddleware.
/// </summary>
public sealed class ResidenteSoloPqrsdMiddleware
{
    public const string Error = "Esta secci\u00f3n no est\u00e1 disponible con tu usuario de residente.";

    // Lo que un residente si puede usar: PQRSD y su propia cuenta (permisos, perfil, preferencias y avisos).
    private static readonly string[] Permitidas =
    {
        "/api/pqrsd", "/api/mis-permisos", "/api/mi-perfil", "/api/preferencias", "/api/notificaciones"
    };

    private readonly RequestDelegate _next;

    public ResidenteSoloPqrsdMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext ctx, PropiaDbContext db, IRolesService roles, IMemoryCache cache)
    {
        var ruta = ctx.Request.Path;
        if (ctx.User.Identity?.IsAuthenticated == true
            && (ruta.StartsWithSegments("/api") || ruta.StartsWithSegments("/hubs") || ruta.StartsWithSegments("/mcp"))
            && !Permitidas.Any(p => ruta.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase))
            && Guid.TryParse(ctx.User.FindFirstValue("persona_id"), out var personaId)
            && await EsResidenteAsync(ctx, db, roles, cache, personaId))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { error = Error });
            return;
        }
        await _next(ctx);
    }

    // Un minuto en memoria por persona, copropiedad y rol activo: no se consulta la base en cada llamada.
    private static async Task<bool> EsResidenteAsync(HttpContext ctx, PropiaDbContext db, IRolesService roles, IMemoryCache cache, Guid personaId)
    {
        var clave = $"residente:{ctx.User.FindFirstValue("tenant_id")}:{personaId}:{RequiereRolFilter.RolActivo(ctx.User)}";
        if (cache.TryGetValue(clave, out bool es)) return es;
        es = await RolResidente.EsAsync(db, roles, ctx.User, personaId, ctx.RequestAborted);
        cache.Set(clave, es, TimeSpan.FromMinutes(1));
        return es;
    }
}
