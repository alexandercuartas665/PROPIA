using Propia.Application.Asambleas;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Voto secreto en el salon: validacion del escrutinio de papeletas y conteo con los votos por enlace.</summary>
public class EscrutinioSalaTests
{
    private static readonly string[] Planchas = { "Plancha 1", "Plancha 2" };
    private static EscrutinioOpcionDto T(string o, int n, decimal c) => new(o, n, c);

    [Fact]
    public void Cuadra_con_papeletas_y_coeficiente_iguales_a_las_unidades_marcadas()
        => Assert.Null(EscrutinioSala.Validar(3, 0.6m, new[] { T("Plancha 1", 2, 0.4m), T("Plancha 2", 1, 0.2m) }, Planchas));

    [Fact]
    public void Acepta_el_redondeo_de_la_comision_dentro_de_la_tolerancia()
        => Assert.Null(EscrutinioSala.Validar(2, 0.33333m, new[] { T("Plancha 1", 2, 0.333m) }, Planchas));

    [Theory]
    [InlineData(0, 0, "Marca las unidades")]
    [InlineData(3, 0.6, "papeletas")]
    public void Rechaza_sin_unidades_o_con_papeletas_que_no_cuadran(int unidades, double coef, string mensaje)
    {
        var error = EscrutinioSala.Validar(unidades, (decimal)coef, new[] { T("Plancha 1", 1, 0.2m), T("Plancha 2", 1, 0.2m) }, Planchas);
        Assert.Contains(mensaje, error);
    }

    [Fact]
    public void Rechaza_coeficiente_que_no_cuadra_opcion_invalida_repetida_o_incoherente()
    {
        Assert.Contains("coeficiente", EscrutinioSala.Validar(2, 0.4m, new[] { T("Plancha 1", 2, 0.5m) }, Planchas));
        Assert.Contains("inv\u00e1lida", EscrutinioSala.Validar(1, 0.2m, new[] { T("Si", 1, 0.2m) }, Planchas));
        Assert.Contains("dos veces", EscrutinioSala.Validar(2, 0.4m, new[] { T("Plancha 1", 1, 0.2m), T("Plancha 1", 1, 0.2m) }, Planchas));
        Assert.Contains("sin papeletas", EscrutinioSala.Validar(1, 0.2m, new[] { T("Plancha 1", 0, 0.2m), T("Plancha 2", 1, 0m) }, Planchas));
        Assert.Contains("negativos", EscrutinioSala.Validar(1, 0.2m, new[] { T("Plancha 1", -1, 0.2m) }, Planchas));
        Assert.Contains("totales", EscrutinioSala.Validar(1, 0.2m, Array.Empty<EscrutinioOpcionDto>(), Planchas));
    }

    [Fact]
    public void El_conteo_suma_enlace_y_escrutinio_y_la_papeleta_no_cuenta_como_opcion()
    {
        var votos = new[]
        {
            ("Plancha 2", 0.2m),
            (OpcionesVotoBase.Papeleta, 0.2m), (OpcionesVotoBase.Papeleta, 0.2m), (OpcionesVotoBase.Papeleta, 0.2m),
        };
        var conteo = EscrutinioSala.Conteo(votos, new[] { T("Plancha 1", 2, 0.4m), T("Plancha 2", 1, 0.2m) });
        Assert.Equal(new[] { ("Plancha 2", 2, 0.4m), ("Plancha 1", 2, 0.4m) }, conteo.Select(x => (x.Opcion, x.Papeletas, x.Coeficiente)).ToArray());
        Assert.DoesNotContain(conteo, x => x.Opcion == OpcionesVotoBase.Papeleta);
    }

    [Fact]
    public void Serializa_y_lee_el_escrutinio()
    {
        var json = EscrutinioSala.Serializar(new[] { T(" Plancha 1 ", 2, 0.4m) });
        var leido = Assert.Single(EscrutinioSala.Leer(json)!);
        Assert.Equal(("Plancha 1", 2, 0.4m), (leido.Opcion, leido.Papeletas, leido.Coeficiente));
        Assert.Null(EscrutinioSala.Leer(null));
        Assert.Null(EscrutinioSala.Leer("no es json"));
        Assert.Null(EscrutinioSala.Serializar(Array.Empty<EscrutinioOpcionDto>()));
    }
}
