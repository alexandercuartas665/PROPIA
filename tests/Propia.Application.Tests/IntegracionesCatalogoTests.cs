using Propia.Application.InfraestructuraIa;
using Propia.Application.Integraciones;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Bloque [INTEGRACION ...] y credenciales escritas en el chat.</summary>
public class IntegracionesCatalogoTests
{
    [Fact]
    public void Saca_el_borrador_y_deja_el_mensaje()
    {
        var texto = "Listo.\n[INTEGRACION caso=\"pagos_banco\" nombre=\"Pagos\" sistema=\"Banco X\" url=\"\" cada=\"360\" accion=\"version\"]{\"valor\":\"monto\",\"fecha\":5}[/INTEGRACION]\nRev\u00edsalo.";
        var b = IntegracionesCatalogo.Extraer(ref texto, out var invalido)!;
        Assert.False(invalido);
        Assert.Equal(("pagos_banco", "Banco X", null, 360, true), (b.Caso, b.Sistema, b.Url, b.FrecuenciaMinutos, b.EsVersion));
        Assert.Equal("monto", Assert.Single(b.Mapeo).Value);
        Assert.Equal("Listo.\n\nRev\u00edsalo.", texto);
    }

    [Theory]
    [InlineData("[INTEGRACION caso=\"google_sheets\"]{}[/INTEGRACION]")]
    [InlineData("[INTEGRACION]no es json[/INTEGRACION]")]
    public void Un_caso_que_no_existe_no_crea_nada(string texto)
    {
        Assert.Null(IntegracionesCatalogo.Extraer(ref texto, out var invalido));
        Assert.True(invalido);
        Assert.Equal("", texto);
    }

    [Theory]
    [InlineData("la clave es Abc12345", "la clave es [credencial oculta]")]
    [InlineData("mi contrase\u00f1a: ejemplo-77-x", "mi contrase\u00f1a: [credencial oculta]")]
    [InlineData("api key = zz9988776655", "api key = [credencial oculta]")]
    [InlineData("usa Bearer abcdefghijkl123456", "usa [credencial oculta]")]
    [InlineData("La clave es importante para el consejo", "La clave es importante para el consejo")]
    [InlineData("Radicado PQR-2026-0012 del apto T1-505", "Radicado PQR-2026-0012 del apto T1-505")]
    public void Tapa_lo_que_parece_una_credencial(string texto, string esperado)
        => Assert.Equal(esperado, PatyConversaciones.OcultarCredenciales(texto));
}
