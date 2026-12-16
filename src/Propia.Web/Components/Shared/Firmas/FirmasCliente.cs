using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Propia.Web.Services;

namespace Propia.Web.Components.Shared.Firmas;

/// <summary>
/// Cliente del API de Firmas para la pagina y sus modales: pone el JWT, renueva la sesion ante un 401 (patron
/// SessionHelper, reintenta una vez) y convierte los errores en el mensaje del API. Devuelve (ok, dato, error).
/// </summary>
public sealed class FirmasCliente
{
    private readonly IHttpClientFactory _factory;
    private readonly IJSRuntime _js;
    private readonly NavigationManager _nav;
    public string? Jwt { get; private set; }

    public FirmasCliente(IHttpClientFactory factory, IJSRuntime js, NavigationManager nav, string? jwt)
    {
        _factory = factory; _js = js; _nav = nav; Jwt = jwt;
    }

    private HttpClient Http()
    {
        var h = _factory.CreateClient("PropiaApi");
        if (!string.IsNullOrEmpty(Jwt)) h.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Jwt);
        return h;
    }

    private async Task<HttpResponseMessage?> EnviarAsync(Func<HttpClient, Task<HttpResponseMessage>> enviar)
    {
        var resp = await enviar(Http());
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            var nuevo = await SessionHelper.HandleUnauthorizedAsync(_js, _nav);
            if (string.IsNullOrEmpty(nuevo)) return null;
            Jwt = nuevo;
            resp = await enviar(Http());
        }
        return resp;
    }

    public async Task<(bool Ok, T? Dato, string? Error)> GetAsync<T>(string url)
    {
        try
        {
            var r = await EnviarAsync(h => h.GetAsync(url));
            if (r is null) return (false, default, "Tu sesi\u00f3n expir\u00f3.");
            if (!r.IsSuccessStatusCode) return (false, default, await HttpRespuestas.MensajeErrorAsync(r));
            return (true, await r.Content.ReadFromJsonAsync<T>(), null);
        }
        catch (Exception ex) { return (false, default, "No se pudo conectar: " + ex.Message); }
    }

    public async Task<(bool Ok, T? Dato, string? Error)> PostAsync<T>(string url, object? cuerpo)
    {
        try
        {
            var r = await EnviarAsync(h => h.PostAsJsonAsync(url, cuerpo));
            if (r is null) return (false, default, "Tu sesi\u00f3n expir\u00f3.");
            if (!r.IsSuccessStatusCode) return (false, default, await HttpRespuestas.MensajeErrorAsync(r));
            if (r.StatusCode == System.Net.HttpStatusCode.NoContent || r.Content.Headers.ContentLength == 0) return (true, default, null);
            return (true, await r.Content.ReadFromJsonAsync<T>(), null);
        }
        catch (Exception ex) { return (false, default, "No se pudo conectar: " + ex.Message); }
    }

    public async Task<(bool Ok, string? Error)> EnviarSinDatoAsync(HttpMethod metodo, string url, object? cuerpo = null)
    {
        try
        {
            var r = await EnviarAsync(h =>
            {
                var msg = new HttpRequestMessage(metodo, url);
                if (cuerpo is not null) msg.Content = JsonContent.Create(cuerpo);
                return h.SendAsync(msg);
            });
            if (r is null) return (false, "Tu sesi\u00f3n expir\u00f3.");
            return r.IsSuccessStatusCode ? (true, null) : (false, await HttpRespuestas.MensajeErrorAsync(r));
        }
        catch (Exception ex) { return (false, "No se pudo conectar: " + ex.Message); }
    }

    public async Task<(bool Ok, T? Dato, string? Error)> PutAsync<T>(string url, object cuerpo)
    {
        try
        {
            var r = await EnviarAsync(h => h.PutAsJsonAsync(url, cuerpo));
            if (r is null) return (false, default, "Tu sesi\u00f3n expir\u00f3.");
            if (!r.IsSuccessStatusCode) return (false, default, await HttpRespuestas.MensajeErrorAsync(r));
            return (true, await r.Content.ReadFromJsonAsync<T>(), null);
        }
        catch (Exception ex) { return (false, default, "No se pudo conectar: " + ex.Message); }
    }
}
