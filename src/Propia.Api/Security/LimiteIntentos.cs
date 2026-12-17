using System.Net;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Propia.Api.Security;

/// <summary>
/// S-03: politica "auth" (login, token, MFA, OTP, invitacion, PQRSD publico): pocos intentos por minuto POR PERSONA.
/// Las pantallas de la Web (Blazor Server) no llaman a la API desde el navegador sino desde el servidor, asi que la API
/// ve la direccion del propio servidor: antes todas las personas compartian el mismo cupo (15 por minuto para toda la
/// plataforma). Ahora la Web manda en cada llamada interna la direccion del navegador (ClienteIpHandler) y el cupo se
/// cuenta por esa direccion. La API solo cree ese dato si la llamada es interna de verdad: trae la clave de este proceso
/// (Web y API en el mismo proceso) o llega por loopback sin pasar por un proxy (dos procesos en la misma maquina).
/// Una llamada interna sin direccion no se limita (es lo que pasaba antes en el host unificado, sin limitador).
/// </summary>
public static class LimiteIntentos
{
    public const string Politica = "auth";
    public const string HeaderIp = "X-Propia-Cliente-Ip";
    public const string HeaderClave = "X-Propia-Interno";
    public const string HeaderAgente = "X-Propia-Cliente-Agente";

    /// <summary>Clave al azar de este proceso: solo la conoce el codigo que corre aqui mismo.</summary>
    public static readonly string ClaveProceso = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public static IServiceCollection AddLimiteIntentos(this IServiceCollection services, IConfiguration config)
    {
        // Limite configurable (alto en pruebas de integracion para no interferir): RateLimit:AuthPermitPerMinute.
        var permitidos = int.TryParse(config["RateLimit:AuthPermitPerMinute"], out var lim) ? lim : 15;
        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Politica, ctx =>
            {
                var particion = Particion(ctx);
                return particion is null
                    ? RateLimitPartition.GetNoLimiter("interna")
                    : RateLimitPartition.GetFixedWindowLimiter(particion, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitidos,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
        });
    }

    /// <summary>A quien se le cuenta el intento: la persona (su direccion) o null si es una llamada interna sin direccion.</summary>
    public static string? Particion(HttpContext ctx)
    {
        if (!EsInterna(ctx)) return "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "desconocida");
        return IPAddress.TryParse(ctx.Request.Headers[HeaderIp].ToString(), out var ip) ? "cliente:" + ip : null;
    }

    /// <summary>
    /// Direccion y navegador de la PERSONA (no del servidor Web que llama a la API): se confia en las cabeceras
    /// del Web solo si la llamada es interna; si no, los de la conexion. Lo usa Firmas como evidencia.
    /// </summary>
    public static (string? Ip, string? Agente) Cliente(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        string? ua = ctx.Request.Headers.UserAgent.ToString();
        if (EsInterna(ctx))
        {
            if (IPAddress.TryParse(ctx.Request.Headers[HeaderIp].ToString(), out var c)) ip = c;
            var h = ctx.Request.Headers[HeaderAgente].ToString();
            if (!string.IsNullOrWhiteSpace(h)) ua = h;
        }
        if (ip is { IsIPv4MappedToIPv6: true }) ip = ip.MapToIPv4();
        return (ip?.ToString(), string.IsNullOrWhiteSpace(ua) ? null : ua);
    }

    private static bool EsInterna(HttpContext ctx)
    {
        var clave = ctx.Request.Headers[HeaderClave].ToString();
        if (clave.Length > 0 && CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(clave), System.Text.Encoding.ASCII.GetBytes(ClaveProceso)))
            return true;
        var remota = ctx.Connection.RemoteIpAddress;
        return remota is not null && IPAddress.IsLoopback(remota)
            && !ctx.Request.Headers.ContainsKey("X-Forwarded-For") && !ctx.Request.Headers.ContainsKey("X-Original-For");
    }
}
