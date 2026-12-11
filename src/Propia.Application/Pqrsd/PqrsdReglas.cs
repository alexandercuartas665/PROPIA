namespace Propia.Application.Pqrsd;

/// <summary>Textos y reglas de PQRSD compartidos entre capas.</summary>
public static class PqrsdReglas
{
    /// <summary>
    /// La direccion de un adjunto que llega en el cuerpo de una peticion es de esta copropiedad. Sin esto se podia
    /// registrar como adjunto un archivo de OTRA copropiedad (o del directorio) y luego descargarlo o enviarlo por correo.
    /// </summary>
    public static bool EsAdjuntoPropio(string? url, Guid? tenantId)
    {
        if (string.IsNullOrWhiteSpace(url) || tenantId is not Guid tid) return false;
        string v;
        try { v = Uri.UnescapeDataString(Uri.UnescapeDataString(url.Trim())).Replace('\\', '/'); }
        catch (UriFormatException) { return false; }
        if (v.Contains("..", StringComparison.Ordinal) || v.Contains("directorio/", StringComparison.OrdinalIgnoreCase)) return false;
        var i = v.IndexOf("tenants/", StringComparison.OrdinalIgnoreCase);
        if (i >= 0)
        {
            var dueno = v[(i + "tenants/".Length)..].Split('/')[0];
            return v.IndexOf("tenants/", i + 1, StringComparison.OrdinalIgnoreCase) < 0 && Guid.TryParse(dueno, out var g) && g == tid;
        }
        if (v.StartsWith('/')) return !v.StartsWith("//", StringComparison.Ordinal);
        return Uri.TryCreate(v, UriKind.Absolute, out var abs) && (abs.Scheme == Uri.UriSchemeHttps || abs.Scheme == Uri.UriSchemeHttp);
    }

    /// <summary>Primer espacio de plantilla sin llenar ("[Escriba aqui la respuesta]" o "{solicitante.nombre}"), o null.</summary>
    public static string? EspacioSinLlenar(string? html)
    {
        if (string.IsNullOrEmpty(html)) return null;
        var texto = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", ""));
        var m = System.Text.RegularExpressions.Regex.Match(texto,
            @"\[(?:escrib|detalle|descrip|indique|complete|diligenci)[^\]]{0,80}\]|\{[a-z_]+\.[a-z_]+\}",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Value : null;
    }

    /// <summary>Marca (pie de foto) de los archivos que el solicitante envia desde su link de seguimiento.</summary>
    public const string EnviadoDesdeLink = "Enviado por el solicitante desde su enlace";

    /// <summary>Nombre de archivo sin rutas y que cabe en la base (255), conservando la extension.</summary>
    public static string NombreArchivoSeguro(string? nombre)
    {
        var n = (nombre ?? "").Replace('\\', '/');
        n = n[(n.LastIndexOf('/') + 1)..].Replace("\0", "").Trim();
        if (n.Length == 0) n = "archivo";
        if (n.Length <= 200) return n;
        var ext = System.IO.Path.GetExtension(n);
        return ext.Length > 10 ? n[..200] : n[..(200 - ext.Length)] + ext;
    }
}
