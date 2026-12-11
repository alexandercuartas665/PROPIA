using Propia.Application.Pqrsd;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Reglas de texto de PQRSD: cartas con espacios sin llenar, adjuntos de la propia copropiedad y nombres de archivo.</summary>
public class PqrsdReglasTests
{
    [Theory]
    [InlineData("<p>Cordial saludo. [Escriba aquí la respuesta]</p>", true)]
    [InlineData("<p>Señor(a) {solicitante.nombre}</p>", true)]
    [InlineData("<ul><li>[Detalle 1]</li></ul>", true)]
    [InlineData("<p>Su caso quedó resuelto el 3 de enero.</p>", false)]
    [InlineData("<p>Ver acta [1] y anexo [A].</p>", false)]
    [InlineData(null, false)]
    public void Detecta_el_espacio_sin_llenar(string? html, bool hay)
        => Assert.Equal(hay, PqrsdReglas.EspacioSinLlenar(html) is not null);

    [Fact]
    public void Adjunto_solo_de_la_propia_copropiedad()
    {
        var t = Guid.NewGuid();
        foreach (var ok in new[] { $"tenants/{t:N}/pqrsd/a.pdf", $"/uploads/tenants/{t:N}/pqrsd/a.pdf", $"https://app.ejemplo.com/uploads/tenants/{t}/a.pdf", "/pendiente/a.pdf" })
            Assert.True(PqrsdReglas.EsAdjuntoPropio(ok, t), ok);
        foreach (var no in new[] { $"tenants/{Guid.NewGuid():N}/a.pdf", $"tenants/{t:N}/../x/a.pdf", $"tenants/{t:N}/%2e%2e/x/a.pdf", $"TENANTS/{Guid.NewGuid():N}/a.pdf",
            $"tenants/{t:N}/tenants/{Guid.NewGuid():N}/a.pdf", "directorio/persona/1/cedula.pdf", "javascript:alert(1)", "data:text/html,x", "//malo.com/a.pdf", "", "a.pdf" })
            Assert.False(PqrsdReglas.EsAdjuntoPropio(no, t), no);
        Assert.False(PqrsdReglas.EsAdjuntoPropio($"tenants/{t:N}/a.pdf", null));
    }

    [Fact]
    public void Nombre_de_archivo_sin_rutas_y_con_extension()
    {
        Assert.Equal("a.pdf", PqrsdReglas.NombreArchivoSeguro("C:\\x\\a.pdf"));
        var largo = PqrsdReglas.NombreArchivoSeguro(new string('x', 400) + ".pdf");
        Assert.True(largo.Length <= 200);
        Assert.EndsWith(".pdf", largo);
    }
}
