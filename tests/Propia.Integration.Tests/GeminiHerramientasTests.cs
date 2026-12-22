using System.Net;
using System.Text;
using System.Text.Json;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>Gemini 3+ firma sus llamadas a herramientas y responde 400 si la firma no vuelve. El servidor falso exige lo mismo.</summary>
public class GeminiHerramientasTests
{
    private const string Firma = "firma-de-prueba";

    [Theory]
    [InlineData(AiProvider.Gemini, true)]
    [InlineData(AiProvider.DeepSeek, false)]
    public async Task Devuelve_la_llamada_con_su_firma_solo_a_Gemini(AiProvider proveedor, bool conFirma)
    {
        var cuerpos = new List<JsonElement>();
        var cliente = new AiProviderClient(new HttpClient(new Servidor(async req =>
        {
            var c = JsonSerializer.Deserialize<JsonElement>(await req.Content!.ReadAsStringAsync());
            cuerpos.Add(c);
            // Primera vuelta: dos herramientas en paralelo; solo la primera viene firmada (asi lo documenta Google).
            if (cuerpos.Count == 1)
                return (200, """{"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[{"id":"a","type":"function","index":0,"function":{"name":"uno","arguments":"{}"},"extra_content":{"google":{"thought_signature":"firma-de-prueba"}}},{"id":"b","type":"function","index":1,"function":{"name":"dos","arguments":"{\"x\":1}"}}]}}],"usage":{"prompt_tokens":5,"completion_tokens":2}}""");
            return c.GetRawText().Contains(Firma) == conFirma ? (200, """{"choices":[{"message":{"role":"assistant","content":"Listo"}}]}""") : (400, "missing a thought_signature");
        })));
        AiToolSpec[] tools = { new("uno", null, "{}"), new("dos", null, "{}") };
        var hilo = new List<AiToolMessage> { new("user", "hola") };
        var r = await cliente.CompleteWithToolsAsync(proveedor, "clave-de-prueba", "https://ia.ejemplo.test", "m", "p", hilo, tools);
        Assert.Equal(new[] { ("a", "uno", "{}"), ("b", "dos", "{\"x\":1}") }, r.ToolCalls.Select(t => (t.Id, t.Name, t.ArgumentsJson)).ToArray());

        hilo.Add(new AiToolMessage("assistant", r.Text, r.ToolCalls));
        hilo.AddRange(r.ToolCalls.Select(t => new AiToolMessage("tool", "{}", null, t.Id, t.Name)));
        r = await cliente.CompleteWithToolsAsync(proveedor, "clave-de-prueba", "https://ia.ejemplo.test", "m", "p", hilo, tools);
        Assert.True(r.Ok, r.Error);
        // Orden exigido: llamada 1, llamada 2, respuesta 1, respuesta 2.
        var msgs = cuerpos[1].GetProperty("messages").EnumerateArray().Skip(2).ToList();
        Assert.Equal(new[] { "assistant", "tool", "tool" }, msgs.Select(m => m.GetProperty("role").GetString()).ToArray());
        Assert.Equal(new[] { "a", "b" }, msgs[0].GetProperty("tool_calls").EnumerateArray().Select(t => t.GetProperty("id").GetString()).ToArray());
    }

    [Theory]
    [InlineData("El proveedor respondio HTTP 400. [{ \"error\"", "tuvo un problema con el servicio de IA")]
    [InlineData("El proveedor respondio HTTP 401. x", "clave del servicio de IA no es v\u00e1lida")]
    [InlineData("El proveedor respondio HTTP 429. x", "saturado o sin cupo")]
    [InlineData("No se pudo contactar al proveedor: x", "tuvo un problema")]
    public void El_usuario_no_ve_el_detalle_tecnico(string error, string esperado)
    {
        var t = ErroresIa.Amable(error, "Paty")!;
        Assert.Contains(esperado, t);
        Assert.DoesNotContain("HTTP", t);
    }

    [Theory]
    [InlineData("El proveedor respondio HTTP 400. {\"error\":{\"message\":\"deepseek-chat\"}}\nx", "El proveedor de IA respondi\u00f3 HTTP 400.")]
    [InlineData("Gemini respondio HTTP 429. {}", "El proveedor de IA respondi\u00f3 HTTP 429.")]
    [InlineData("El proveedor respondio 200 sin contenido (finish_reason=x). {\"model\":\"gemini\"}", "El proveedor de IA respondi\u00f3 HTTP 200.")]
    [InlineData("No se pudo contactar al proveedor: Host desconocido. (api.deepseek.com:443)", "No se pudo contactar el servicio de IA.")]
    [InlineData("Azure Vision respondio 401: {}", "El proveedor de IA respondi\u00f3 HTTP 401.")]
    [InlineData("Gemini no devolvio contenido (documento ilegible).", "El servicio de IA no devolvio contenido (documento ilegible).")]
    [InlineData("No pude consultar la IA en este momento: Gemini respondio HTTP 500. {}", "No pude consultar la IA en este momento: El proveedor de IA respondi\u00f3 HTTP 500.")]
    [InlineData("Alcanzaste el limite de llamadas de IA de tu plan", "Alcanzaste el limite de llamadas de IA de tu plan")]
    public void El_cliente_no_ve_que_proveedor_de_IA_se_usa(string error, string esperado)
    {
        Assert.Equal(esperado, MarcaIa.Neutral(error));
        Assert.Null(ErroresIa.Amable("Alcanzaste", "Paty"));
        if (error.Contains("HTTP 429")) Assert.Contains("saturado", ErroresIa.Amable(MarcaIa.Neutral(error), "Paty"));
    }

    [Fact]
    public void Lo_que_ya_es_claro_no_se_toca() => Assert.Null(ErroresIa.Amable("Alcanzaste el limite de llamadas de IA de tu plan", "Paty"));

    private sealed class Servidor(Func<HttpRequestMessage, Task<(int, string)>> responder) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var (codigo, cuerpo) = await responder(request);
            return new HttpResponseMessage((HttpStatusCode)codigo) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
        }
    }
}
