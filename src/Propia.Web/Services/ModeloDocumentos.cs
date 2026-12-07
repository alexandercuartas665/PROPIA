using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.JSInterop;
using Propia.Application.Documentos;

namespace Propia.Web.Services;

/// <summary>
/// Vista de Documentos de la copropiedad activa (GET /api/folders/modelo): Carpetas o Plano, fijada por el Super
/// Admin. Cacheada por circuito; se recarga si cambia el JWT (cambio de copropiedad) o pasado un minuto, para que el
/// cambio del Super Admin se note sin cerrar sesion. Ante error: Carpetas (el comportamiento de siempre).
/// </summary>
public sealed class ModeloDocumentos
{
    private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(1);

    private readonly IHttpClientFactory _http;
    private readonly IJSRuntime _js;
    private string? _jwt;
    private DateTimeOffset _cargado;
    private Task<bool?>? _carga;

    public ModeloDocumentos(IHttpClientFactory http, IJSRuntime js)
    {
        _http = http;
        _js = js;
    }

    /// <summary>true = la copropiedad usa el modelo PLANO. jwt opcional: si no viene se lee del navegador.</summary>
    public async Task<bool> EsPlanoAsync(string? jwt = null)
    {
        if (string.IsNullOrWhiteSpace(jwt))
        {
            try { jwt = await _js.InvokeAsync<string?>("propiaAuth.get", "propia_jwt"); }
            catch { return false; }
        }
        if (string.IsNullOrWhiteSpace(jwt)) return false;
        if (_carga is null || jwt != _jwt || DateTimeOffset.UtcNow - _cargado > Vigencia)
        {
            _jwt = jwt;
            _cargado = DateTimeOffset.UtcNow;
            _carga = CargarAsync(jwt);
        }
        var r = await _carga;
        if (r is null) _carga = null; // no cachear el error
        return r ?? false;
    }

    private async Task<bool?> CargarAsync(string jwt)
    {
        try
        {
            var c = _http.CreateClient("PropiaApi");
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            var m = await c.GetFromJsonAsync<ModeloExpedienteDto>("/api/folders/modelo");
            return m?.Plano;
        }
        catch { return null; }
    }
}
