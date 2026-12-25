using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Propia.Infrastructure.Storage;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>De lo guardado (key o URL, con el dominio que sea) a la key con la que la app descarga el archivo. Sin BD.</summary>
public class BlobKeyTests
{
    private static readonly IBlobStorage R2 = new R2BlobStorage(Options.Create(new R2Options
    { AccountId = "cta", AccessKeyId = "a", SecretAccessKey = "b", BucketName = "bucket", PublicUrl = "https://archivos.example.test" }), NullLogger<R2BlobStorage>.Instance);

    [Theory]
    [InlineData("tenants/x/a.pdf", "tenants/x/a.pdf")]
    [InlineData("https://archivos.example.test/tenants/x/a%20b.pdf", "tenants/x/a b.pdf")]
    [InlineData("https://cta.r2.cloudflarestorage.com/bucket/tenants/x/a.pdf", "tenants/x/a.pdf")]
    [InlineData("/uploads/tenants/x/a.pdf?v=12", "tenants/x/a.pdf")]
    [InlineData("https://viejo.example.test/uploads/tenants/x/a.pdf", "tenants/x/a.pdf")]
    [InlineData("https://otro.example.test/a.pdf", null)]
    [InlineData("tenants/x/../y/a.pdf", null)]
    [InlineData("data:image/png;base64,AA", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Key_en_R2(string? guardado, string? key) => Assert.Equal(key, R2.KeyDe(guardado));

    [Theory]
    [InlineData("tenants/x/a.pdf", "tenants/x/a.pdf")]
    [InlineData("/uploads/tenants/x/a.pdf?v=12", "tenants/x/a.pdf")]
    [InlineData("https://otro.example.test/a.pdf", null)]
    [InlineData("/etc/passwd", null)]
    [InlineData("/uploads/../secreto", null)]
    public void Key_en_el_almacenamiento_local(string guardado, string? key) => Assert.Equal(key, ((IBlobStorage)new FirmasFlowTests.StorageMemoria()).KeyDe(guardado));
}
