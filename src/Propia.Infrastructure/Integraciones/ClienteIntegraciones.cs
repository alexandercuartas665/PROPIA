using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Propia.Application.Common;
using Propia.Application.Integraciones;
using Propia.Domain.Entities;

namespace Propia.Infrastructure.Integraciones;

public sealed record RespuestaExterna(bool Ok, int Codigo, string Cuerpo, string? Error, int Ms);

/// <summary>
/// Unico punto por donde las integraciones llaman a otro sistema. Solo https, sin redirecciones, con tope de tiempo y de
/// tamano, y conectando SOLO a direcciones publicas: la IP se revisa al abrir la conexion (no antes), asi un DNS que cambia
/// de respuesta no permite llegar a la red interna ni a los metadatos de la nube. Los errores nunca traen la URL completa,
/// cabeceras ni la credencial.
/// </summary>
public sealed class ClienteIntegraciones
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(15);

    private readonly ISecretProtector _secreto;
    private readonly HttpClient _http;
    /// <summary>Solo desarrollo (y pruebas): permite http y localhost para el sistema de mentira.</summary>
    public bool PermitirRedLocal { get; }

    public ClienteIntegraciones(ISecretProtector secreto, IHostEnvironment env, IConfiguration config)
        : this(secreto, env.IsDevelopment() && config.GetValue<bool>("Integraciones:PermitirRedLocal")) { }

    public ClienteIntegraciones(ISecretProtector secreto, bool permitirRedLocal)
    {
        _secreto = secreto;
        PermitirRedLocal = permitirRedLocal;
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectCallback = ConectarAsync,
        }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private async ValueTask<Stream> ConectarAsync(SocketsHttpConnectionContext c, CancellationToken ct)
    {
        // Se intentan todas las direcciones permitidas, IPv4 primero: hay servidores sin salida IPv6.
        var ips = (await Dns.GetHostAddressesAsync(c.DnsEndPoint.Host, ct)).Where(i => PermitirRedLocal || EsPublica(i)).OrderBy(i => i.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToList();
        if (ips.Count == 0) throw new HttpRequestException("direccion_no_permitida");
        for (var n = 0; ; n++)
        {
            var socket = new Socket(ips[n].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await socket.ConnectAsync(new IPEndPoint(ips[n], c.DnsEndPoint.Port), ct); return new NetworkStream(socket, ownsSocket: true); }
            catch (SocketException) when (n < ips.Count - 1) { socket.Dispose(); }
            catch { socket.Dispose(); throw; }
        }
    }

    /// <summary>Falsa para loopback, redes privadas, enlace local (metadatos de la nube), CGNAT, multicast y reservadas.</summary>
    public static bool EsPublica(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return !(b[0] is 0 or 10 or 127 || b[0] >= 224 || (b[0] == 100 && b[1] is >= 64 and <= 127) || (b[0] == 169 && b[1] == 254)
                || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
                || (b[0] == 198 && b[1] is 18 or 19));
        // IPv6: solo unicast global (2000::/3), sin 6to4 ni Teredo (podrian envolver una IPv4 privada) ni NAT64.
        return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 0x02) && !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0 && b[3] == 0);
    }

    private static readonly string[] ClavesSecretas = { "token", "key", "apikey", "api_key", "secret", "password", "clave", "pwd", "access_token", "auth" };

    /// <summary>Url valida o el motivo por el que no. No admite credenciales dentro de la URL (irian a logs ajenos).</summary>
    public string? ValidarUrl(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url)) return "Falta la direcci\u00f3n (URL) del otro sistema.";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Host.Length == 0) return "La direcci\u00f3n no es v\u00e1lida.";
        if (u.Scheme != Uri.UriSchemeHttps && !(PermitirRedLocal && u.Scheme == Uri.UriSchemeHttp)) return "La direcci\u00f3n debe empezar por https://.";
        if (u.UserInfo.Length > 0 || u.Query.TrimStart('?').Split('&').Select(p => p.Split('=')[0].ToLowerInvariant()).Any(ClavesSecretas.Contains))
            return "No pongas usuarios, claves ni tokens en la direcci\u00f3n: la credencial va en su propio campo.";
        if (IPAddress.TryParse(u.Host.Trim('[', ']'), out var ip) && !PermitirRedLocal && !EsPublica(ip)) return "Esa direcci\u00f3n es de una red interna y no se puede usar.";
        uri = u;
        return null;
    }

    private static readonly HashSet<string> CabecerasProhibidas = new(StringComparer.OrdinalIgnoreCase)
        { "host", "content-length", "transfer-encoding", "connection", "cookie", "content-type", "x-propia-firma", "x-propia-fecha", "x-propia-entrega" };

    public static bool CabeceraValida(string? c)
        => c is { Length: > 0 and <= 60 } && c.All(x => char.IsAsciiLetterOrDigit(x) || x == '-') && !CabecerasProhibidas.Contains(c);

    public async Task<RespuestaExterna> LlamarAsync(Integracion i, string? cuerpo, string entrega, CancellationToken ct)
    {
        var reloj = Stopwatch.StartNew();
        RespuestaExterna Falla(string error, int codigo = 0) => new(false, codigo, "", error, (int)reloj.ElapsedMilliseconds);
        var hoy = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5));
        var url = i.Url.Replace("{desde}", hoy.AddDays(-7).ToString("yyyy-MM-dd")).Replace("{hasta}", hoy.ToString("yyyy-MM-dd"));
        if (ValidarUrl(url, out var uri) is { } mal) return Falla(mal);

        using var req = new HttpRequestMessage(new HttpMethod(i.Metodo), uri);
        req.Headers.UserAgent.ParseAdd("PROPIA-Integraciones/1.0");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (cuerpo is not null) req.Content = new StringContent(cuerpo, Encoding.UTF8, "application/json");
        if (entrega.Length > 0) req.Headers.TryAddWithoutValidation("X-Propia-Entrega", entrega);
        if (i.AuthTipo != IntegracionAuth.Ninguna)
        {
            string secreto;
            if (string.IsNullOrEmpty(i.SecretoCifrado)) return Falla("Falta guardar la credencial.");
            try { secreto = _secreto.Unprotect(i.SecretoCifrado); } catch { return Falla("La credencial guardada ya no se puede leer. Escr\u00edbela de nuevo."); }
            switch (i.AuthTipo)
            {
                case IntegracionAuth.Bearer: req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + secreto); break;
                case IntegracionAuth.Basic: req.Headers.TryAddWithoutValidation("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(secreto))); break;
                case IntegracionAuth.ApiKey when CabeceraValida(i.AuthCabecera): req.Headers.TryAddWithoutValidation(i.AuthCabecera!, secreto); break;
                case IntegracionAuth.Hmac:
                    var fecha = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                    req.Headers.TryAddWithoutValidation("X-Propia-Fecha", fecha);
                    req.Headers.TryAddWithoutValidation("X-Propia-Firma", "sha256=" + Firmar(secreto, fecha, cuerpo ?? ""));
                    break;
                default: return Falla("La forma de autenticaci\u00f3n no est\u00e1 completa.");
            }
        }

        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(Limite);
        try
        {
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limite.Token);
            var codigo = (int)resp.StatusCode;
            if (codigo is >= 300 and < 400) return Falla("El otro sistema redirige a otra direcci\u00f3n; usa la direcci\u00f3n final.", codigo);
            if (!resp.IsSuccessStatusCode)
                return Falla(codigo is 401 or 403 ? $"El otro sistema rechaz\u00f3 la credencial (c\u00f3digo {codigo})." : $"El otro sistema respondi\u00f3 con el c\u00f3digo {codigo}.", codigo);
            using var ms = new MemoryStream();
            await using var s = await resp.Content.ReadAsStreamAsync(limite.Token);
            var buf = new byte[16 * 1024];
            int n;
            while ((n = await s.ReadAsync(buf, limite.Token)) > 0)
            {
                if (ms.Length + n > MaxBytes) return Falla("La respuesta es demasiado grande (m\u00e1ximo 2 MB). Pide un rango de fechas m\u00e1s corto.", codigo);
                ms.Write(buf, 0, n);
            }
            return new RespuestaExterna(true, codigo, Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length), null, (int)reloj.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Falla("El otro sistema no respondi\u00f3 en 15 segundos."); }
        catch (HttpRequestException ex)
        {
            return Falla(ex.Message == "direccion_no_permitida" || ex.InnerException?.Message == "direccion_no_permitida"
                ? "Esa direcci\u00f3n apunta a una red interna y no se puede usar." : "No se pudo conectar con el otro sistema.");
        }
        catch (IOException) { return Falla("Se cort\u00f3 la conexi\u00f3n con el otro sistema."); }
    }

    /// <summary>HMAC-SHA256 en hexadecimal de "fecha.cuerpo" con el secreto compartido.</summary>
    public static string Firmar(string secreto, string fecha, string cuerpo)
        => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), Encoding.UTF8.GetBytes(fecha + "." + cuerpo))).ToLowerInvariant();
}
