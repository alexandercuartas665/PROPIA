using Propia.Application.Documentos;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Ola 5 de Expedientes: que carpetas ve el enlace publico y cuando sirve.</summary>
public class ExpedienteEnlaceReglasTests
{
    private static readonly Guid Raiz = Guid.NewGuid();

    [Fact]
    public void Ve_solo_lectura_y_escritura_hereda_y_una_interna_corta_la_rama()
    {
        Guid soportes = Guid.NewGuid(), respuestas = Guid.NewGuid(), internos = Guid.NewGuid(), bajoInternos = Guid.NewGuid(),
            bajoRespuestas = Guid.NewGuid(), sinPermiso = Guid.NewGuid();
        var folders = new List<(Guid, Guid?, string, int, RolVistaFolder?)>
        {
            (respuestas, Raiz, "Respuestas", 2, RolVistaFolder.Lectura),
            (soportes, Raiz, "Soportes", 1, RolVistaFolder.Escritura),
            (internos, Raiz, "Internos", 3, RolVistaFolder.Interna),
            (bajoInternos, internos, "Notas", 1, RolVistaFolder.Escritura),   // dentro de una interna: oculta
            (bajoRespuestas, respuestas, "Oficios", 1, null),                 // sin permiso propio: hereda Lectura
            (sinPermiso, Raiz, "Varios", 4, null)                              // raiz sin permiso: no muestra archivos
        };

        var res = ExpedienteEnlaceReglas.CarpetasVisibles(Raiz, null, folders);

        Assert.Equal(new[] { "Soportes", "Respuestas", "Respuestas / Oficios" }, res.Select(x => x.Ruta));
        Assert.True(res.Single(x => x.Id == soportes).PuedeSubir);
        Assert.False(res.Single(x => x.Id == respuestas).PuedeSubir);
        Assert.False(res.Single(x => x.Id == bajoRespuestas).PuedeSubir);
        Assert.DoesNotContain(res, x => x.Id == bajoInternos || x.Id == internos || x.Id == sinPermiso);
    }

    [Fact]
    public void Raiz_interna_no_comparte_nada()
    {
        var folders = new List<(Guid, Guid?, string, int, RolVistaFolder?)> { (Guid.NewGuid(), Raiz, "Soportes", 1, RolVistaFolder.Escritura) };
        Assert.Empty(ExpedienteEnlaceReglas.CarpetasVisibles(Raiz, RolVistaFolder.Interna, folders));
    }

    [Fact]
    public void Vence_a_los_30_dias_salvo_que_se_pida_otra_fecha_o_ninguna()
    {
        var ahora = new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal(ahora.AddDays(30), ExpedienteEnlaceReglas.VencimientoInicial(new CrearExpedienteEnlaceRequest(), ahora));
        Assert.Null(ExpedienteEnlaceReglas.VencimientoInicial(new CrearExpedienteEnlaceRequest(SinVencimiento: true), ahora));
        Assert.Equal(ahora.AddDays(7), ExpedienteEnlaceReglas.VencimientoInicial(new CrearExpedienteEnlaceRequest(ahora.AddDays(7)), ahora));
        Assert.Throws<InvalidOperationException>(() => ExpedienteEnlaceReglas.VencimientoInicial(new CrearExpedienteEnlaceRequest(ahora.AddDays(-1)), ahora));
    }

    [Fact]
    public void Sirve_mientras_no_venza_ni_se_anule()
    {
        var ahora = DateTimeOffset.UtcNow;
        Assert.True(ExpedienteEnlaceReglas.EstaActivo(ahora.AddDays(1), null, ahora));
        Assert.True(ExpedienteEnlaceReglas.EstaActivo(null, null, ahora));
        Assert.False(ExpedienteEnlaceReglas.EstaActivo(ahora.AddMinutes(-1), null, ahora));
        Assert.False(ExpedienteEnlaceReglas.EstaActivo(null, ahora.AddMinutes(-5), ahora));
    }
}
