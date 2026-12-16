using Propia.Api.Security;

namespace Propia.Web.Services;

/// <summary>
/// Pone en cada llamada de la Web a la API la direccion del navegador de la persona (y la clave interna del proceso),
/// para que el limite de intentos se cuente por persona y no para todo el servidor. Ver LimiteIntentos.
/// </summary>
public sealed class ClienteIpHandler : DelegatingHandler
{
    private readonly IHttpContextAccessor _http;

    public ClienteIpHandler(IHttpContextAccessor http) => _http = http;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Remove(LimiteIntentos.HeaderIp);
        request.Headers.Remove(LimiteIntentos.HeaderClave);
        request.Headers.Remove(LimiteIntentos.HeaderAgente);
        request.Headers.TryAddWithoutValidation(LimiteIntentos.HeaderClave, LimiteIntentos.ClaveProceso);
        // En la sesion de Blazor la direccion viene de la conexion en vivo; en una peticion normal, del HttpContext.
        var ip = ClienteIpCircuito.Actual ?? _http.HttpContext?.Connection.RemoteIpAddress;
        if (ip is not null) request.Headers.TryAddWithoutValidation(LimiteIntentos.HeaderIp, (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString());
        var ua = ClienteIpCircuito.Agente ?? _http.HttpContext?.Request.Headers.UserAgent.ToString();
        if (!string.IsNullOrWhiteSpace(ua)) request.Headers.TryAddWithoutValidation(LimiteIntentos.HeaderAgente, ua.Length > 400 ? ua[..400] : ua);
        return base.SendAsync(request, ct);
    }
}
