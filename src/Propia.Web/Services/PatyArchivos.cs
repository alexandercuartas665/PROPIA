using System.Text.Json;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using Propia.Application.Comunicaciones;
using Propia.Application.InfraestructuraIa;

namespace Propia.Web.Services;

/// <summary>Adjuntar un archivo a una conversacion de Paty: lo mismo desde el panel lateral y desde /paty.</summary>
public static class PatyArchivos
{
    public const string Acepta = ".xlsx,.xlsm,.csv,.tsv,.txt,.pdf,.docx,.md,.png,.jpg,.jpeg,.webp";

    /// <summary>Bufferiza a bytes al seleccionar: el InputFile puede desmontarse antes de terminar de subir.</summary>
    public static async Task<byte[]> LeerAsync(IBrowserFile f)
    {
        using var ms = new MemoryStream();
        await using var s = f.OpenReadStream(PatyContexto.MaxBytesAdjunto);
        await s.CopyToAsync(ms);
        return ms.ToArray();
    }

    /// <summary>PDF: el texto lo lee el navegador (pdf.js), sin gastar IA; si casi no trae texto (escaneado), lo lee el servidor.</summary>
    public static async Task<HttpResponseMessage?> SubirAsync(IJSRuntime js, Func<Func<HttpClient, Task<HttpResponseMessage>>, Task<HttpResponseMessage?>> enviar,
        Guid conversacionId, string nombre, string? tipo, byte[] bytes)
    {
        var mime = string.IsNullOrWhiteSpace(tipo) ? "application/octet-stream" : tipo;
        string? texto = null;
        var pobre = false;
        if (nombre.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || mime.Contains("pdf", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var info = await js.InvokeAsync<TextoPdf?>("propiaPdfThumb.extraerTextoInfo", Convert.ToBase64String(bytes), "application/pdf", 150, PatyContexto.MaxTextoAdjunto);
                texto = string.IsNullOrWhiteSpace(info?.Texto) ? null : info!.Texto;
                pobre = texto is not null && texto.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 40 * Math.Max(1, info!.Paginas);
            }
            catch (JSException) { }
        }
        var resp = await EnviarAsync(pobre ? null : texto);
        if (resp is { IsSuccessStatusCode: true }) return resp;
        if (pobre) return await EnviarAsync(texto);
        if (resp?.StatusCode != System.Net.HttpStatusCode.BadRequest) return resp;
        // No se le pudo leer texto (un afiche escaneado): se adjunta igual, para poder enviarlo en un comunicado.
        return ArchivoComunicado.Tipo(bytes) is not null && await EnviarAsync(null, true) is { IsSuccessStatusCode: true } sin ? sin : resp;

        Task<HttpResponseMessage?> EnviarAsync(string? conTexto, bool sinTexto = false) => enviar(h =>
        {
            var form = new MultipartFormDataContent();
            var archivo = new ByteArrayContent(bytes);
            archivo.Headers.TryAddWithoutValidation("Content-Type", mime);
            form.Add(archivo, "file", nombre);
            if (conTexto is not null) form.Add(new StringContent(conTexto), "texto");
            if (sinTexto) form.Add(new StringContent("true"), "sinTexto");
            return h.PostAsync($"/api/ia/asistente/conversaciones/{conversacionId}/adjuntos", form);
        });
    }

    /// <summary>El motivo que dio el servidor ({"error": "..."}) o el texto por defecto.</summary>
    public static async Task<string> ErrorAsync(HttpResponseMessage? resp, string porDefecto)
    {
        try
        {
            if (resp is not null && JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.TryGetProperty("error", out var e) && e.GetString() is { Length: > 0 } t) return t;
        }
        catch (JsonException) { }
        return porDefecto;
    }

    /// <summary>"cartera.xlsx, 120 filas" para la ficha del adjunto.</summary>
    public static string Detalle(PatyAdjuntoDto a) => a.Filas is int n ? $"{n:N0} {(n == 1 ? "fila" : "filas")}" : "";
    public static string Icono(PatyAdjuntoDto a) => a.Filas is not null ? "fi-rr-table" : a.DeExpediente ? "fi-rr-folder" : "fi-rr-document";

    private sealed record TextoPdf(string? Texto, int Paginas);
}
