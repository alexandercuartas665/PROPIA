using System.Net;
using Microsoft.AspNetCore.SignalR;

namespace Propia.Web.Services;

/// <summary>
/// Direccion del navegador de la persona dentro de su sesion de Blazor. En el circuito no hay HttpContext de la
/// peticion (IHttpContextAccessor viene vacio), pero cada mensaje del navegador llega por la conexion en vivo
/// (SignalR), que si conoce la direccion: este filtro la deja a mano mientras se atiende ese mensaje, y el trabajo
/// que dispara (eventos, carga de la pagina, llamadas a la API) la hereda.
/// </summary>
public sealed class ClienteIpCircuito : IHubFilter
{
    private static readonly AsyncLocal<IPAddress?> ActualLocal = new();
    private static readonly AsyncLocal<string?> AgenteLocal = new();

    /// <summary>Direccion del navegador que origino el trabajo en curso, o null si no se sabe.</summary>
    public static IPAddress? Actual => ActualLocal.Value;

    /// <summary>Navegador (User-Agent) que origino el trabajo en curso, o null si no se sabe (evidencia de Firmas).</summary>
    public static string? Agente => AgenteLocal.Value;

    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext ctx, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        Fijar(ctx.Context.GetHttpContext());
        return await next(ctx);
    }

    public Task OnConnectedAsync(HubLifetimeContext ctx, Func<HubLifetimeContext, Task> next)
    {
        Fijar(ctx.Context.GetHttpContext());
        return next(ctx);
    }

    private static void Fijar(HttpContext? http)
    {
        ActualLocal.Value = http?.Connection.RemoteIpAddress;
        var ua = http?.Request.Headers.UserAgent.ToString();
        AgenteLocal.Value = string.IsNullOrWhiteSpace(ua) ? null : ua;
    }
}
