namespace Propia.Infrastructure.Storage;

/// <summary>
/// Abstraccion para almacenamiento de blobs (adjuntos, imagenes, PDFs).
/// MVP: implementacion Cloudflare R2 (S3-compatible). Futuro: AWS S3 Bogota
/// cuando se valide costo y residencia obligatoria en Colombia.
/// </summary>
public interface IBlobStorage
{
    /// <summary>Sube el contenido al storage. Devuelve la URL publica.</summary>
    /// <param name="key">Path relativo dentro del bucket, ej. "tenants/abc/logo.jpg".</param>
    Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct);

    /// <summary>Borra el objeto si existe. No-op si no existe.</summary>
    Task DeleteAsync(string key, CancellationToken ct);

    /// <summary>URL publica para servir el objeto (incluye custom domain si esta configurado).</summary>
    string GetPublicUrl(string key);

    /// <summary>
    /// Normaliza un valor guardado (key relativa o URL completa, incluso con un dominio
    /// viejo) a una URL publica viva contra el PublicUrl/base ACTUAL. Devuelve null si el
    /// valor es vacio; deja igual data URIs y rutas relativas. Esto evita que un cambio de
    /// dominio (custom domain de R2) rompa las imagenes ya guardadas: al leer, la key se
    /// re-hostea en el dominio actual sin necesidad de migrar datos.
    /// </summary>
    string? ResolveUrl(string? storedValueOrKey);

    /// <summary>
    /// Descarga el contenido completo del blob (modulo 2.15 sirve PDFs por API).
    /// Devuelve null si la key no existe.
    /// </summary>
    Task<byte[]?> DownloadAsync(string key, CancellationToken ct);

    /// <summary>
    /// Key de un valor guardado (la key misma o la URL que devolvio UploadAsync), para descargarlo por la app en vez de
    /// enlazar el storage: el bucket puede no ser publico. Null si es un archivo externo.
    /// </summary>
    string? KeyDe(string? storedValueOrKey)
    {
        var val = storedValueOrKey?.Trim();
        if (string.IsNullOrEmpty(val) || val.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        var i = val.IndexOf("/uploads/", StringComparison.OrdinalIgnoreCase);
        if (i < 0 && (val.StartsWith('/') || val.Contains("://", StringComparison.Ordinal))) return null;
        var key = i < 0 ? val : Uri.UnescapeDataString(val[(i + "/uploads/".Length)..].Split('?')[0]);
        return key.Length == 0 || key.Contains("..", StringComparison.Ordinal) ? null : key;
    }
}
