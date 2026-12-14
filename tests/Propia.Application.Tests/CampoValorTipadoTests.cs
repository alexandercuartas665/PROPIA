using Propia.Application.MiCopropiedad;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>
/// Reglas del valor de un campo propio por tipo (manual de Unidades, seccion H): la carga por Excel lleva
/// cada celda al formato guardado o la rechaza con un mensaje; la celda/ficha solo rechaza lo que no es del tipo.
/// </summary>
public class CampoValorTipadoTests
{
    private const string OpcionesUso = "[{\"K\":\"Vivienda\",\"Oculta\":false},{\"K\":\"Oficina\",\"Oculta\":false},{\"K\":\"Local comercial\",\"Oculta\":true}]";

    [Theory]
    [InlineData(TipoCampoTablero.Fecha, "2021-06-01", "2021-06-01")]
    [InlineData(TipoCampoTablero.Fecha, "1/06/2021 12:00:00 a. m.", "2021-06-01")]   // texto es-CO de una celda de fecha
    [InlineData(TipoCampoTablero.Fecha, "15/03/2020", "2020-03-15")]
    [InlineData(TipoCampoTablero.FechaHora, "20/11/2026 10:30", "2026-11-20T10:30")]
    [InlineData(TipoCampoTablero.FechaHora, "2026-12-01 09:00", "2026-12-01T09:00")]
    [InlineData(TipoCampoTablero.Numero, "2", "2")]
    [InlineData(TipoCampoTablero.Moneda, "2.500.000", "2500000")]
    [InlineData(TipoCampoTablero.Moneda, "$ 1.234,5", "1234.5")]
    [InlineData(TipoCampoTablero.Porcentaje, "5%", "5")]
    [InlineData(TipoCampoTablero.ModuloContributivo, "1,23456", "1.23456")]
    [InlineData(TipoCampoTablero.Booleano, "S\u00ed", "Si")]
    [InlineData(TipoCampoTablero.Booleano, "no", "No")]
    [InlineData(TipoCampoTablero.Booleano, "true", "Si")]
    [InlineData(TipoCampoTablero.Seleccion, "oficina", "Oficina")]
    [InlineData(TipoCampoTablero.Seleccion, "Local Comercial", "Local comercial")]   // oculta pero valida (puede estar en uso)
    [InlineData(TipoCampoTablero.Email, "facturas@ejemplo.co", "facturas@ejemplo.co")]
    [InlineData(TipoCampoTablero.Telefono, "+57 300 123 4567", "+57 300 123 4567")]
    [InlineData(TipoCampoTablero.Url, "www.ejemplo.co/plano.pdf", "https://www.ejemplo.co/plano.pdf")]
    [InlineData(TipoCampoTablero.Texto, "  GAS-1  ", "GAS-1")]
    public void NormalizarCarga_valores_validos(TipoCampoTablero tipo, string entrada, string esperado)
    {
        var r = CampoValorTipado.NormalizarCarga(tipo, entrada, OpcionesUso);
        Assert.Null(r.Error);
        Assert.Equal(esperado, r.Valor);
    }

    [Theory]
    [InlineData(TipoCampoTablero.Numero, "dos")]
    [InlineData(TipoCampoTablero.Porcentaje, "cinco")]
    [InlineData(TipoCampoTablero.Fecha, "ayer")]
    [InlineData(TipoCampoTablero.FechaHora, "pronto")]
    [InlineData(TipoCampoTablero.Booleano, "Tal vez")]
    [InlineData(TipoCampoTablero.Seleccion, "Bodega")]
    [InlineData(TipoCampoTablero.Email, "esto no es un correo")]
    [InlineData(TipoCampoTablero.Telefono, "abc")]
    [InlineData(TipoCampoTablero.Telefono, "123")]
    [InlineData(TipoCampoTablero.Url, "no es un enlace")]
    public void NormalizarCarga_rechaza_lo_que_no_es_del_tipo(TipoCampoTablero tipo, string entrada)
    {
        var r = CampoValorTipado.NormalizarCarga(tipo, entrada, OpcionesUso);
        Assert.NotNull(r.Error);
        Assert.Null(r.Valor);
        Assert.Contains(entrada, r.Error);
    }

    [Fact]
    public void Celda_vacia_no_es_error()
    {
        var r = CampoValorTipado.NormalizarCarga(TipoCampoTablero.Numero, "   ", null);
        Assert.True(r.Ok);
        Assert.Null(r.Valor);
        Assert.Null(CampoValorTipado.ErrorValor(TipoCampoTablero.Email, ""));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("Si")]
    [InlineData("No")]
    public void ErrorValor_acepta_las_dos_convenciones_de_SiNo(string v)
        => Assert.Null(CampoValorTipado.ErrorValor(TipoCampoTablero.Booleano, v));

    [Fact]
    public void Lista_legada_una_opcion_por_linea()
        => Assert.Equal(new[] { "A", "B" }, CampoValorTipado.OpcionesLista("A\nB\n"));
}
