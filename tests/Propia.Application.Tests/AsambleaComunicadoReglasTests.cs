using Propia.Application.Asambleas;
using Propia.Application.Comunicaciones;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>
/// Ola C de Asambleas (2026-12-21): plazo de citacion de la Ley 675 art. 39 y valores de los segmentos de
/// Comunicaciones (el comunicado del acta va solo a propietarios).
/// </summary>
public class AsambleaComunicadoReglasTests
{
    [Theory]
    [InlineData(TipoSesion.AsambleaOrdinaria, 5, 15)]
    [InlineData(TipoSesion.AsambleaOrdinaria, 0, 15)]
    [InlineData(TipoSesion.AsambleaOrdinaria, 20, 20)]
    [InlineData(TipoSesion.AsambleaExtraordinaria, 5, 5)]
    [InlineData(TipoSesion.AsambleaExtraordinaria, 0, 0)]
    [InlineData(TipoSesion.AsambleaExtraordinaria, -3, 0)]
    public void Ordinaria_nunca_baja_de_15_dias_y_las_demas_usan_el_configurado(TipoSesion tipo, int configurado, int esperado)
        => Assert.Equal(esperado, PlazoCitacion.Efectivo(tipo, configurado));

    [Theory]
    [InlineData("1-0101", "1")]
    [InlineData("TORRE A-302", "TORRE A")]
    [InlineData("101", null)]
    [InlineData("-5", null)]
    [InlineData("", null)]
    public void La_torre_es_lo_que_va_antes_del_primer_guion(string numero, string? torre)
        => Assert.Equal(torre, SegmentoComunicado.TorreDe(numero));

    [Theory]
    [InlineData(TipoSegmento.TipoPersona, "{\"tipoPersona\":1}", "Propietarios")]
    [InlineData(TipoSegmento.TipoPersona, "{\"tipoPersona\":2}", "Residentes")]
    [InlineData(TipoSegmento.Unidad, "{\"unidadId\":\"6d93d9fa-d69c-4b23-bcc9-51e1139c408f\",\"numero\":\"1-0101\"}", "Unidad 1-0101")]
    [InlineData(TipoSegmento.GrupoUnidad, "{\"torre\":\"2\"}", "Torre 2")]
    [InlineData(TipoSegmento.GrupoUnidad, "{\"piso\":3}", "Piso 3")]
    [InlineData(TipoSegmento.EstadoCuenta, "{\"estado\":\"en_mora\"}", "En mora")]
    [InlineData(TipoSegmento.Etiqueta, "{\"etiqueta\":\"Consejo\"}", "Etiqueta: Consejo")]
    [InlineData(TipoSegmento.Etiqueta, "{\"etiquetaId\":\"Consejo\"}", "Etiqueta: Consejo")]
    [InlineData(TipoSegmento.Broadcast, "{}", "Toda la comunidad")]
    public void El_texto_del_segmento_muestra_su_valor(TipoSegmento tipo, string json, string texto)
        => Assert.Equal(texto, SegmentoComunicado.Texto(tipo, json));

    [Theory]
    [InlineData(TipoSegmento.TipoPersona, "{}")]
    [InlineData(TipoSegmento.TipoPersona, "{\"tipoPersona\":9}")]
    [InlineData(TipoSegmento.Unidad, "{\"unidadId\":\"no-es-guid\"}")]
    [InlineData(TipoSegmento.GrupoUnidad, "{}")]
    [InlineData(TipoSegmento.EstadoCuenta, "{\"estado\":\"moroso\"}")]
    [InlineData(TipoSegmento.Etiqueta, "{\"etiqueta\":\"  \"}")]
    [InlineData(TipoSegmento.TipoPersona, "no es json")]
    public void Un_segmento_sin_valor_valido_no_se_acepta(TipoSegmento tipo, string json)
        => Assert.NotNull(SegmentoComunicado.Validar(tipo, json));

    [Fact]
    public void Broadcast_y_valores_validos_se_aceptan()
    {
        Assert.Null(SegmentoComunicado.Validar(TipoSegmento.Broadcast, "{}"));
        Assert.Null(SegmentoComunicado.Validar(TipoSegmento.TipoPersona, "{\"tipoPersona\":1}"));
        Assert.Null(SegmentoComunicado.Validar(TipoSegmento.EstadoCuenta, "{\"estado\":\"con_acuerdo\"}"));
    }
}
