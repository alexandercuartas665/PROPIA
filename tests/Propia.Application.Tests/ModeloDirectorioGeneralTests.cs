using Propia.Application.Documentos;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Modelo de directorio "General" con el que nace cada copropiedad.</summary>
public class ModeloDirectorioGeneralTests
{
    [Fact]
    public void General_trae_las_7_raices_de_modulo_mas_financieros_y_legal()
    {
        var d = ModeloDirectorioGeneral.Definicion();
        Assert.Equal(9, d.Count);
        var conModulo = d.Where(c => c.Sistema != null).Select(c => c.Sistema!).ToList();
        // Estos no nacen con el modelo: su raiz se crea sola con el primer expediente.
        Assert.Equal(ExpedienteReglas.Sistemas.Select(s => s.Clave).Except(new[] { ExpedienteReglas.SistemaSiniestro, ExpedienteReglas.SistemaUnidad,
            ExpedienteReglas.SistemaResidente, ExpedienteReglas.SistemaTercero, ExpedienteReglas.SistemaUsuario }), conModulo);
        Assert.Equal(conModulo.Count, conModulo.Distinct().Count());
        Assert.Contains(d, c => c.Nombre == "Financieros" && c.Sistema == null);
    }

    [Fact]
    public void Plantilla_por_registro_solo_cuelga_de_raices_de_modulo_y_trae_permiso()
    {
        foreach (var r in ModeloDirectorioGeneral.Definicion())
        {
            var hijas = r.Hijas ?? Array.Empty<ModeloCarpetaDef>();
            if (r.Sistema is null) Assert.DoesNotContain(hijas, h => h.Plantilla);
            else Assert.Contains(hijas, h => h.Plantilla);
            Assert.All(hijas.Where(h => h.Plantilla), h => Assert.NotNull(h.Rol));
        }
        var pqrsd = ModeloDirectorioGeneral.Definicion().Single(c => c.Sistema == ExpedienteReglas.SistemaPqrsd);
        Assert.Equal(ExpedienteReglas.PlantillaBase(ExpedienteReglas.SistemaPqrsd).Select(p => (p.Nombre, (RolVistaFolder?)p.RolVista)),
            pqrsd.Hijas!.Select(h => (h.Nombre, h.Rol)));
    }
}
