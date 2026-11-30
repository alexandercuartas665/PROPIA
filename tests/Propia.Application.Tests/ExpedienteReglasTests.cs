using Propia.Application.Documentos;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Permisos del solicitante por carpeta de expediente (PQRSD) y poda del arbol.</summary>
public class ExpedienteReglasTests
{
    [Theory]
    [InlineData(RolVistaFolder.Escritura, true, true)]
    [InlineData(RolVistaFolder.Lectura, true, false)]
    [InlineData(RolVistaFolder.Interna, false, false)]
    public void Solicitante_ve_y_sube_segun_permiso(RolVistaFolder rol, bool ve, bool sube)
    {
        Assert.Equal(ve, ExpedienteReglas.PuedeVer(rol, true));
        Assert.Equal(sube, ExpedienteReglas.PuedeSubir(rol, true));
    }

    [Theory]
    [InlineData(RolVistaFolder.Escritura)]
    [InlineData(RolVistaFolder.Lectura)]
    [InlineData(RolVistaFolder.Interna)]
    [InlineData(null)]
    public void Staff_ve_y_sube_en_todo(RolVistaFolder? rol)
    {
        Assert.True(ExpedienteReglas.PuedeVer(rol, false));
        Assert.True(ExpedienteReglas.PuedeSubir(rol, false));
    }

    [Fact]
    public void Raiz_del_expediente_sin_permiso_propio_se_ve_pero_no_recibe_cargas_del_solicitante()
    {
        Assert.True(ExpedienteReglas.PuedeVer(null, true));
        Assert.False(ExpedienteReglas.PuedeSubir(null, true));
    }

    [Fact]
    public void Poda_quita_internas_y_su_contenido_solo_para_el_solicitante()
    {
        static FolderNodoDto N(string n, RolVistaFolder? r, params FolderNodoDto[] h)
            => new(Guid.NewGuid(), null, n, null, null, 0, 0, 0, h.Length, Array.Empty<FolderCampoDto>(), h, RolVista: r);
        var arbol = new[]
        {
            N("Expediente", null,
                N("Soportes", RolVistaFolder.Escritura),
                N("Respuestas", RolVistaFolder.Lectura),
                N("Anexos internos", RolVistaFolder.Interna, N("Cotizaciones", null)))
        };
        var sol = ExpedienteReglas.PodarPorRol(arbol, true);
        Assert.Equal(new[] { "Soportes", "Respuestas" }, sol[0].Hijos.Select(h => h.Nombre));
        Assert.Equal(2, sol[0].Subfolders);
        Assert.Same(arbol, ExpedienteReglas.PodarPorRol(arbol, false));
        Assert.Equal(3, arbol[0].Hijos.Count);
    }

    [Fact]
    public void Plantilla_pqrsd_trae_las_tres_carpetas_con_su_permiso()
    {
        var t = ExpedienteReglas.PlantillaBase(ExpedienteReglas.SistemaPqrsd);
        Assert.Equal(new[] { RolVistaFolder.Escritura, RolVistaFolder.Lectura, RolVistaFolder.Interna }, t.Select(x => x.RolVista));
        Assert.Empty(ExpedienteReglas.PlantillaBase("otro"));
    }

    [Fact]
    public void Permiso_efectivo_es_el_propio_o_el_del_ancestro_mas_cercano()
    {
        Assert.Null(ExpedienteReglas.Efectiva(new RolVistaFolder?[] { null, null }));
        Assert.Equal(RolVistaFolder.Escritura, ExpedienteReglas.Efectiva(new RolVistaFolder?[] { null, RolVistaFolder.Escritura, null }));
        Assert.Equal(RolVistaFolder.Lectura, ExpedienteReglas.Efectiva(new RolVistaFolder?[] { RolVistaFolder.Interna, RolVistaFolder.Escritura, RolVistaFolder.Lectura }));
        Assert.True(ExpedienteReglas.SistemasConExpediente.Contains(ExpedienteReglas.SistemaPqrsd));
        Assert.True(ExpedienteReglas.EsSistema(ExpedienteReglas.SistemaZona));
        Assert.False(ExpedienteReglas.EsSistema("otro"));
    }
}
