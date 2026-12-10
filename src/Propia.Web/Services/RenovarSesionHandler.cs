using System.Net;
using System.Net.Http.Headers;

namespace Propia.Web.Services;

/// <summary>
/// Renueva la sesion vencida en UN solo punto: si la API responde 401, pide el JWT nuevo y reenvia la misma peticion.
/// Para componentes con muchas llamadas (TableroTareas tiene ~100) en vez de repetir el catch del 401 en cada una.
/// El contenido se bufferiza antes del primer envio: un archivo subido no se puede releer en el reintento.
/// </summary>
public sealed class RenovarSesionHandler : DelegatingHandler
{
    private readonly Func<string?, Task<string?>> _renovar;

    /// <param name="inner">Handler de IHttpMessageHandlerFactory (compartido): no se libera.</param>
    /// <param name="renovar">Recibe el JWT rechazado; devuelve el nuevo o null si no se pudo (ya redirigio a /login).</param>
    public RenovarSesionHandler(HttpMessageHandler inner, Func<string?, Task<string?>> renovar) : base(inner) => _renovar = renovar;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Content is not null) await request.Content.LoadIntoBufferAsync();
        var resp = await base.SendAsync(request, ct);
        if (resp.StatusCode != HttpStatusCode.Unauthorized) return resp;

        var nuevo = await _renovar(request.Headers.Authorization?.Parameter);
        if (string.IsNullOrEmpty(nuevo)) return resp;
        resp.Dispose();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", nuevo);
        return await base.SendAsync(request, ct);
    }
}
