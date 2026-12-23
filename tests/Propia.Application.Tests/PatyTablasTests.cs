using Propia.Application.InfraestructuraIa;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Archivos de datos que se le dan a Paty: deteccion de la tabla, numeros en formato colombiano, filtros y modulos.</summary>
public class PatyTablasTests
{
    private const string Csv = "Reporte de cartera;;;\n\nUnidad;Propietario;Saldo;Vence\nA-101;P\u00e9rez, Ana;$1.250.000;15/01/2027\nA-102;\"Ruiz; Beto\";350.000,50;2026-12-01\nB-201;;0;\n";

    [Fact]
    public void Lee_un_csv_con_titulo_arriba_comillas_y_celdas_vacias()
    {
        var t = PatyTablas.DeTexto("cartera", Csv)!;
        Assert.Equal(new[] { "Unidad", "Propietario", "Saldo", "Vence" }, t.Columnas);
        Assert.Equal(3, t.Filas.Count);
        Assert.Equal("Ruiz; Beto", t.Filas[1][1]);
        Assert.Null(t.Filas[2][1]);
        // Ida y vuelta por el JSON que se guarda.
        var otra = Assert.Single(PatyTablas.DeJson(PatyTablas.AJson(new[] { t, })));
        Assert.Equal(t.Filas[0], otra.Filas[0]);
        Assert.Empty(PatyTablas.DeJson("{roto"));
    }

    [Fact]
    public void Un_texto_corrido_no_es_una_tabla()
    {
        Assert.Null(PatyTablas.DeTexto("nota", "Buenas tardes, vecinos\nMa\u00f1ana, no hay agua\nGracias, la administraci\u00f3n", estricto: true));
        Assert.Null(PatyTablas.DeTexto("nota", "Una sola linea"));
        Assert.NotNull(PatyTablas.DeTexto("lista", "Tarea\tFecha\nPintar\t2027-01-01\nLavar\t2027-01-02", estricto: true));
    }

    [Theory]
    [InlineData("$1.250.000", "1250000")]
    [InlineData("1.250.000,50", "1250000.50")]
    [InlineData("1,250,000.50", "1250000.50")]
    [InlineData("1.250", "1250")]
    [InlineData("12,5", "12.5")]
    [InlineData("0.441", "0.441")]
    [InlineData("(3.000)", "-3000")]
    [InlineData("- 40 %", "-40")]
    [InlineData("A-101", null)]
    [InlineData("", null)]
    public void Entiende_los_numeros_como_se_escriben_en_Colombia(string texto, string? esperado)
        => Assert.Equal(esperado is null ? null : decimal.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture), PatyTablas.Numero(texto));

    [Fact]
    public void Filtra_por_texto_numero_y_fecha_sin_tildes_y_explica_lo_que_no_entiende()
    {
        var t = PatyTablas.DeTexto("cartera", Csv)!;
        string[] F(params PatyFiltro[] f) => PatyTablas.Filtrar(t, f).Select(x => (string)x[0]!).ToArray();
        Assert.Equal(new[] { "A-101" }, F(new PatyFiltro("propietario", "contiene", "perez")));
        Assert.Equal(new[] { "A-101", "A-102" }, F(new PatyFiltro("Saldo", "mayor", "100000")));
        Assert.Equal(new[] { "A-102" }, F(new PatyFiltro("Vence", "menor", "2027-01-01")));
        Assert.Equal(new[] { "B-201" }, F(new PatyFiltro("Vence", "vacio")));
        Assert.Equal(new[] { "A-102" }, F(new PatyFiltro("Unidad", "contiene", "A-"), new PatyFiltro("Saldo", "menor o igual", "400.000")));
        Assert.Contains("Columnas: Unidad", Assert.Throws<InvalidOperationException>(() => F(new PatyFiltro("Correo", "igual", "x"))).Message);
        Assert.Contains("operador", Assert.Throws<InvalidOperationException>(() => F(new PatyFiltro("Saldo", "parecido", "x"))).Message);
        Assert.Contains("un numero o una fecha", Assert.Throws<InvalidOperationException>(() => F(new PatyFiltro("Saldo", "mayor", "mucho"))).Message);
    }

    [Theory]
    [InlineData("900;por definir;10.000;;95", false, "95,900,10.000,por definir,")]
    [InlineData("900;por definir;10.000;;95", true, "10.000,900,95,por definir,")]
    [InlineData("15/01/2027;pronto;2026-12-01", true, "15/01/2027,2026-12-01,pronto")]
    [InlineData("b;\u00c1;c", false, "\u00c1,b,c")]
    public void Ordena_por_el_tipo_de_la_columna_y_deja_lo_que_no_encaja_al_final(string celdas, bool desc, string esperado)
    {
        var filas = celdas.Split(';').Select(c => new object?[] { c.Length == 0 ? null : c }).ToList();
        Assert.Equal(esperado, string.Join(',', PatyTablas.Ordenar(filas, 0, desc).Select(f => f[0])));
    }

    [Fact]
    public void El_modelo_recibe_la_forma_y_una_muestra_no_todas_las_filas()
    {
        var filas = Enumerable.Range(1, 500).Select(i => new object?[] { $"Fila {i}", (decimal)i }).Prepend(new object?[] { "Nombre", "Valor" }).ToList();
        var t = PatyTablas.Armar("Hoja1", filas)!;
        var r = PatyTablas.Resumen(Guid.Empty, new[] { t });
        Assert.Contains("500 filas", r);
        Assert.Contains("Valor (numero)", r);
        Assert.Contains("Fila 8", r);
        Assert.DoesNotContain("Fila 9 ", r);
        Assert.True(r.Length < 2_000);
    }

    [Theory]
    [InlineData("/tareas", "tareas", "Tareas")]
    [InlineData("/tableros/abc?x=1", "tareas", "Tareas")]
    [InlineData("pqrs", "pqrsd", "PQRSD")]
    [InlineData("/pqrsd/0b1c", "pqrsd", "PQRSD")]
    [InlineData("/modulo-nuevo", "modulo-nuevo", "Modulo nuevo")]
    [InlineData("/paty/123", null, null)]
    [InlineData("/", null, null)]
    public void Cada_ruta_tiene_su_modulo_y_los_sinonimos_son_el_mismo(string ruta, string? clave, string? nombre)
    {
        Assert.Equal(clave, PatyModulos.Clave(ruta));
        Assert.Equal(nombre, PatyModulos.Nombre(PatyModulos.Clave(ruta)));
    }
}
