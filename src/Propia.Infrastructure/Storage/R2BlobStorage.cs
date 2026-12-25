using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Propia.Infrastructure.Storage;

/// <summary>
/// Implementacion de IBlobStorage contra Cloudflare R2 via AWSSDK.S3.
/// R2 expone API S3-compatible en https://{accountId}.r2.cloudflarestorage.com.
/// </summary>
public sealed class R2BlobStorage : IBlobStorage, IDisposable
{
    private readonly R2Options _options;
    private readonly IAmazonS3 _client;
    private readonly ILogger<R2BlobStorage> _logger;

    public R2BlobStorage(IOptions<R2Options> options, ILogger<R2BlobStorage> logger)
    {
        _options = options.Value;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_options.AccountId)
            || string.IsNullOrWhiteSpace(_options.AccessKeyId)
            || string.IsNullOrWhiteSpace(_options.SecretAccessKey)
            || string.IsNullOrWhiteSpace(_options.BucketName))
        {
            throw new InvalidOperationException(
                "Storage:R2 mal configurado. Faltan AccountId/AccessKeyId/SecretAccessKey/BucketName.");
        }

        var s3Config = new AmazonS3Config
        {
            ServiceURL = _options.Endpoint,
            ForcePathStyle = true,  // R2 prefiere path-style
            // R2 ignora la region pero el SDK la exige; cualquier valor sirve.
            AuthenticationRegion = "auto"
        };

        _client = new AmazonS3Client(_options.AccessKeyId, _options.SecretAccessKey, s3Config);
    }

    public async Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct)
    {
        var request = new PutObjectRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            InputStream = content,
            ContentType = contentType,
            DisablePayloadSigning = true  // R2 no soporta chunked signing
        };

        await _client.PutObjectAsync(request, ct);
        _logger.LogInformation("Blob subido a R2: bucket={Bucket} key={Key}", _options.BucketName, key);
        return GetPublicUrl(key);
    }

    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        try
        {
            await _client.DeleteObjectAsync(new DeleteObjectRequest
            {
                BucketName = _options.BucketName,
                Key = key
            }, ct);
            _logger.LogInformation("Blob borrado de R2: bucket={Bucket} key={Key}", _options.BucketName, key);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // No-op si no existe.
        }
    }

    public async Task<byte[]?> DownloadAsync(string key, CancellationToken ct)
    {
        try
        {
            using var response = await _client.GetObjectAsync(_options.BucketName, key, ct);
            using var ms = new MemoryStream();
            await response.ResponseStream.CopyToAsync(ms, ct);
            return ms.ToArray();
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public string GetPublicUrl(string key)
    {
        if (!string.IsNullOrWhiteSpace(_options.PublicUrl))
        {
            var baseUrl = _options.PublicUrl.TrimEnd('/');
            return $"{baseUrl}/{key}";
        }

        // Fallback: URL directa del endpoint R2 (requiere acceso publico configurado en el bucket).
        return $"{_options.Endpoint}/{_options.BucketName}/{key}";
    }

    public string? KeyDe(string? storedValueOrKey)
    {
        var val = storedValueOrKey?.Trim();
        if (string.IsNullOrEmpty(val) || val.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        if (Uri.TryCreate(val, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && !EsBlobPropio(uri!)) return null;
        var key = uri is { IsAbsoluteUri: true, Scheme: "http" or "https" } ? KeyDeUrl(uri) : val.TrimStart('/').Split('?')[0];
        // Lo guardado con el almacenamiento local quedo como /uploads/{key}.
        var i = ("/" + key).IndexOf("/uploads/", StringComparison.OrdinalIgnoreCase);
        if (i >= 0) key = key[(i + "uploads/".Length)..];
        return key.Length == 0 || key.Contains("..", StringComparison.Ordinal) ? null : key;
    }

    private string KeyDeUrl(Uri uri)
    {
        var key = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
        // Forma fallback {endpoint}/{bucket}/{key}: quitar el bucket del path.
        var bucketPrefix = _options.BucketName + "/";
        return key.StartsWith(bucketPrefix, StringComparison.OrdinalIgnoreCase) ? key[bucketPrefix.Length..] : key;
    }

    public string? ResolveUrl(string? storedValueOrKey)
    {
        if (string.IsNullOrWhiteSpace(storedValueOrKey)) return null;
        var val = storedValueOrKey.Trim();
        // data URIs o rutas relativas (ej. LocalBlobStorage): dejar igual.
        if (val.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || val.StartsWith("/")) return val;

        var key = val;
        if (val.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || val.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(val, UriKind.Absolute, out var uri)) return val;

            // Solo se re-hostea lo que es NUESTRO (el bucket, su dominio publico, o una ruta
            // /uploads/ del almacenamiento local). Una imagen EXTERNA se devuelve tal cual: antes
            // se le extraia el path y se colgaba del endpoint de R2, con lo que daba 404.
            if (!EsBlobPropio(uri)) return val;

            key = KeyDeUrl(uri);
        }
        return GetPublicUrl(key);
    }

    /// <summary>
    /// Si la URL absoluta apunta a un blob de esta plataforma: el dominio publico de R2, el endpoint
    /// del bucket, o una ruta /uploads/ heredada del almacenamiento local. Cualquier otro host es una
    /// imagen externa y NO debe re-hostearse.
    /// </summary>
    private bool EsBlobPropio(Uri uri)
    {
        if (uri.AbsolutePath.Contains("/uploads/", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var baseUrl in new[] { _options.PublicUrl, _options.Endpoint })
        {
            if (string.IsNullOrWhiteSpace(baseUrl)) continue;
            if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var b)
                && string.Equals(b.Host, uri.Host, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public void Dispose() => _client.Dispose();
}
