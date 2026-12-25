using Propia.Application.Comunicaciones;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>El correo de un comunicado lleva el cuerpo en texto: los enlaces no se pueden perder ni partir.</summary>
public class TextoComunicadoTests
{
    [Theory]
    [InlineData("<p>Hola</p><p>vecinos</p>", "Hola vecinos")]
    [InlineData("<p>Mira <a href=\"https://x.test/a?b=1&amp;c=2\">este enlace</a>.</p>", "Mira este enlace (https://x.test/a?b=1&c=2).")]
    [InlineData("<p>Ver <a class='z' href='https://x.test'>https://x.test</a>, gracias</p>", "Ver https://x.test, gracias")]
    [InlineData("<p>El <b>Acta No. 1</b>, firmada</p>", "El Acta No. 1, firmada")]
    [InlineData("<a href=\"mailto:a@x.test\">Escribe</a><br>ya", "Escribe ya")]
    [InlineData(null, "")]
    public void Plano_conserva_la_direccion(string? html, string esperado) => Assert.Equal(esperado, TextoComunicado.Plano(html));

    [Fact]
    public void Recortar_no_parte_una_direccion()
    {
        Assert.Equal("Mira el enlace...", TextoComunicado.Recortar("Mira el enlace (https://x.test/largo) y firma", 25));
        Assert.Equal("Mira el en...", TextoComunicado.Recortar("Mira el enlace (https://x.test/largo)", 10));
        Assert.Equal("corto", TextoComunicado.Recortar("corto", 10));
    }

    [Fact]
    public void AHtml_escapa_y_deja_los_enlaces_abribles()
    {
        Assert.Equal("&lt;b&gt; ver (<a href=\"https://x.test/?a=1&amp;b=2\">https://x.test/?a=1&amp;b=2</a>).<br>Fin",
            TextoComunicado.AHtml("<b> ver (https://x.test/?a=1&b=2).\nFin"));
        Assert.Equal("<a href=\"https://x.test\">https://x.test</a>.", TextoComunicado.AHtml("https://x.test."));
        Assert.DoesNotContain("href", TextoComunicado.AHtml("javascript:alert(1)"));
    }
}
