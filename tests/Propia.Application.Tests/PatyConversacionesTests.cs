using Propia.Application.InfraestructuraIa;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Reglas puras del historial de Paty Studio: titulo automatico y grupos por fecha en hora de Colombia.</summary>
public class PatyConversacionesTests
{
    [Theory]
    [InlineData(null, "Nueva conversaci\u00f3n")]
    [InlineData("   \n ", "Nueva conversaci\u00f3n")]
    [InlineData(" \u00bfQu\u00e9   tengo\npendiente? ", "\u00bfQu\u00e9 tengo pendiente?")]
    public void Titulo_en_una_linea(string? texto, string esperado) => Assert.Equal(esperado, PatyConversaciones.TituloDe(texto));

    [Fact]
    public void Titulo_largo_se_corta_en_palabra_completa()
    {
        var t = PatyConversaciones.TituloDe("Redacta un comunicado sobre el corte de agua del pr\u00f3ximo s\u00e1bado, por favor");
        Assert.Equal("Redacta un comunicado sobre el corte de agua del pr\u00f3ximo\u2026", t);
        Assert.True(PatyConversaciones.TituloDe(new string('x', 500)).Length <= PatyConversaciones.LargoTituloAutomatico);
    }

    [Fact]
    public void Grupos_por_dia_calendario_de_Colombia()
    {
        // 21 dic 2026, 8:00 p. m. en Colombia = 22 dic 1:00 UTC.
        var ahora = new DateTimeOffset(2026, 12, 22, 1, 0, 0, TimeSpan.Zero);
        string G(double horas, bool fijada = false) => PatyConversaciones.GrupoDe(fijada, ahora.AddHours(-horas), ahora);
        Assert.Equal("Hoy", G(1));
        Assert.Equal("Hoy", G(19));        // 1:00 a. m. del mismo dia en Colombia
        Assert.Equal("Ayer", G(21));       // 11:00 p. m. del dia anterior
        Assert.Equal("\u00daltimos 7 d\u00edas", G(24 * 7));
        Assert.Equal("Anteriores", G(24 * 8));
        Assert.Equal("Fijadas", G(24 * 30, fijada: true));
    }
}
