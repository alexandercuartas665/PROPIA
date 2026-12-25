using System.Net;
using System.Text.RegularExpressions;

namespace Propia.Application.Comunicaciones;

/// <summary>Resumen en texto de un comunicado (es lo que va escrito en el correo) y su paso a HTML con enlaces que se abren.</summary>
public static partial class TextoComunicado
{
    /// <summary>Quita el HTML sin perder los enlaces: "ver &lt;a href=X&gt;la norma&lt;/a&gt;" queda "ver la norma (X)".</summary>
    public static string Plano(string? html)
    {
        var s = Enlace().Replace(html ?? "", m =>
        {
            var url = WebUtility.HtmlDecode(m.Groups["url"].Value).Trim();
            var texto = m.Groups["texto"].Value;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return texto;
            var visible = WebUtility.HtmlDecode(Etiqueta().Replace(texto, "")).Trim();
            return visible.Length == 0 || visible == url ? WebUtility.HtmlEncode(url) : $"{texto} ({WebUtility.HtmlEncode(url)})";
        });
        // Negritas y similares van pegadas al texto; las demas etiquetas ("</p><p>") separan palabras.
        s = Etiqueta().Replace(EnLinea().Replace(s, ""), " ");
        return Espacios().Replace(WebUtility.HtmlDecode(s), " ").Trim();
    }

    /// <summary>Corta sin partir una direccion: media direccion lleva a una pagina que no existe.</summary>
    public static string Recortar(string texto, int max)
    {
        if (texto.Length <= max) return texto;
        var corte = Direccion().Matches(texto).FirstOrDefault(m => m.Index < max && m.Index + m.Length > max)?.Index ?? max;
        return texto[..corte].TrimEnd(' ', '(') + "...";
    }

    /// <summary>Texto a HTML para el correo: todo escapado, las direcciones http(s) como enlace.</summary>
    public static string AHtml(string texto)
    {
        var sb = new System.Text.StringBuilder();
        var i = 0;
        foreach (Match m in Direccion().Matches(texto))
        {
            // El punto o la coma que cierra la frase no es parte de la direccion.
            var url = m.Value.TrimEnd('.', ',', ';', ':', '!', '?');
            sb.Append(WebUtility.HtmlEncode(texto[i..m.Index]));
            var e = WebUtility.HtmlEncode(url);
            sb.Append($"<a href=\"{e}\">{e}</a>");
            i = m.Index + url.Length;
        }
        return sb.Append(WebUtility.HtmlEncode(texto[i..])).ToString().Replace("\n", "<br>");
    }

    [GeneratedRegex(@"<a\b[^>]*?\bhref\s*=\s*(?<c>[""'])(?<url>.*?)\k<c>[^>]*>(?<texto>.*?)</a\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Enlace();
    [GeneratedRegex(@"</?(a|b|strong|i|em|u|s|span|small|mark|font|sub|sup)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex EnLinea();
    [GeneratedRegex("<.*?>", RegexOptions.Singleline)] private static partial Regex Etiqueta();
    [GeneratedRegex(@"\s+")] private static partial Regex Espacios();
    [GeneratedRegex(@"https?://[^\s<>""()]+", RegexOptions.IgnoreCase)] private static partial Regex Direccion();
}
