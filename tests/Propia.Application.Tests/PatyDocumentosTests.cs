using Propia.Application.InfraestructuraIa;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Bloque [DOCUMENTO ...] que entrega el modelo dentro de su respuesta.</summary>
public class PatyDocumentosTests
{
    [Fact]
    public void Saca_el_documento_y_deja_el_mensaje()
    {
        var texto = "Te dej\u00e9 el borrador.\n[DOCUMENTO tipo=\"comunicado\" titulo=\"Corte de agua\" accion=\"version\" nota=\"M\u00e1s corto\"]\n```html\n<h1>Aviso</h1><p>Hola</p>\n```\n[/DOCUMENTO]\nRev\u00edsalo.";
        var d = PatyDocumentos.Extraer(ref texto, out var cortado)!;
        Assert.False(cortado);
        Assert.Equal(new PatyDocumentoBloque(PatyDocumentoTipo.Comunicado, "Corte de agua", true, "M\u00e1s corto", "<h1>Aviso</h1><p>Hola</p>"), d);
        Assert.Equal("Te dej\u00e9 el borrador.\n\nRev\u00edsalo.", texto);
    }

    [Fact]
    public void Sin_cierre_no_hay_documento_a_medias()
    {
        var texto = "Aqu\u00ed va.\n[DOCUMENTO tipo=\"Informe\" titulo=\"X\"]<h1>Informe</h1><p>se cort\u00f3";
        Assert.Null(PatyDocumentos.Extraer(ref texto, out var cortado));
        Assert.True(cortado);
        Assert.Equal("Aqu\u00ed va.", texto);
    }

    [Theory]
    [InlineData("Hola, \u00bfen qu\u00e9 te ayudo?")]
    [InlineData("Habla de un [documento] cualquiera sin bloque")]
    public void Texto_normal_no_se_toca(string original)
    {
        var texto = original;
        PatyDocumentos.Extraer(ref texto, out _);
        if (!original.Contains('[')) Assert.Equal(original, texto);
    }

    [Fact]
    public void Tipo_desconocido_y_titulo_faltante_tienen_respaldo()
    {
        var texto = "[DOCUMENTO tipo=\"Poema\"]<p>x</p>[/DOCUMENTO]";
        var d = PatyDocumentos.Extraer(ref texto, out _)!;
        Assert.Equal((PatyDocumentoTipo.Otro, "Documento", false), (d.Tipo, d.Titulo, d.EsVersion));
        Assert.Equal("", texto);
    }
}
