using Propia.Application.InfraestructuraIa;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Bloque [WIDGET ...]: solo indicadores del catalogo, con parametros acotados y vistas que apliquen.</summary>
public class PatyWidgetsTests
{
    [Fact]
    public void Saca_el_widget_y_deja_el_mensaje()
    {
        var texto = "Listo.\n[WIDGET tool=\"recaudo_por_mes\" vista=\"tabla\" titulo=\"Recaudo del a\u00f1o\" accion=\"version\" nota=\"12 meses\"]{\"meses\":12}[/WIDGET]\nF\u00edjalo si quieres.";
        var w = PatyWidgets.Extraer(ref texto, out var invalido)!;
        Assert.False(invalido);
        Assert.Equal(("Recaudo del a\u00f1o", true, "12 meses"), (w.Titulo, w.EsVersion, w.Nota));
        Assert.Equal(("recaudo_por_mes", PatyWidgetVista.Tabla, 12), (w.Config.Tool, w.Config.Vista, w.Config.Parametros["meses"]));
        Assert.Equal("Listo.\n\nF\u00edjalo si quieres.", texto);
    }

    [Theory]
    [InlineData("crear_tarea")]
    [InlineData("micopropiedad_actualizar_finanzas")]
    [InlineData("listar_tareas")]        // lectura, pero sin serie normalizada
    [InlineData("")]
    public void Una_tool_fuera_del_catalogo_no_puede_ser_widget(string tool)
    {
        var texto = $"x [WIDGET tool=\"{tool}\" vista=\"Tabla\"]{{}}[/WIDGET]";
        Assert.Null(PatyWidgets.Extraer(ref texto, out var invalido));
        Assert.True(invalido);
        Assert.Equal("x", texto);
        Assert.Null(PatyWidgets.Validar(tool, PatyWidgetVista.Tabla, null));
    }

    [Fact]
    public void Parametros_y_vista_se_ajustan_a_lo_permitido()
    {
        var c = PatyWidgets.Validar("pqrsd_por_estado", "Pastel", new Dictionary<string, int> { ["dias"] = 99999, ["tenant_id"] = 1 })!;
        Assert.Equal(PatyWidgetVista.BarrasH, c.Vista);
        Assert.Equal(new[] { new KeyValuePair<string, int>("dias", 730) }, c.Parametros.ToArray());
        var texto = "[WIDGET tool=\"recaudo_por_mes\"]no es json[/WIDGET]";
        Assert.Equal(6, PatyWidgets.Extraer(ref texto, out _)!.Config.Parametros["meses"]);
    }

    [Fact]
    public void El_catalogo_es_de_solo_lectura_y_tiene_descripcion()
        => Assert.All(PatyWidgets.Catalogo, i =>
        {
            Assert.False(AsistentePaty.EsEscritura(i.Tool));
            Assert.True(PatyHerramientas.TieneTexto(i.Tool));
            Assert.NotEmpty(i.Vistas);
        });
}
