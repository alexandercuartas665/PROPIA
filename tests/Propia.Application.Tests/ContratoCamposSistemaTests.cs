using Propia.Application.MiCopropiedad;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>
/// Contratos (2026-12-03): el enum TipoServicio debe seguir al TEXTO del "Tipo de servicio" elegido. Antes el
/// formulario creaba todo con "Seguridad" aunque nadie lo eligiera, y filtros/reportes por tipo mentian.
/// </summary>
public class ContratoCamposSistemaTests
{
    [Theory]
    [InlineData("Aseo", TipoServicio.Aseo)]
    [InlineData("seguridad", TipoServicio.Seguridad)]
    [InlineData("Mantenimiento piscina", TipoServicio.PiscinaMantenimiento)]
    [InlineData("JARDINERIA", TipoServicio.Jardineria)]
    [InlineData("Internet / WiFi", TipoServicio.InternetWifi)]
    [InlineData("Gas", TipoServicio.Gas)]
    public void El_enum_sigue_a_la_etiqueta_sin_mayusculas(string texto, TipoServicio esperado)
        => Assert.Equal(esperado, ContratoCamposSistema.TipoServicioDesdeTexto(texto));

    [Fact]
    public void Ignora_tildes()
        => Assert.Equal(TipoServicio.Energia, ContratoCamposSistema.TipoServicioDesdeTexto("Energ\u00eda"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Fumigacion especial")]   // opcion propia de la copropiedad
    public void Vacio_u_opcion_propia_es_Otros(string? texto)
        => Assert.Equal(TipoServicio.Otros, ContratoCamposSistema.TipoServicioDesdeTexto(texto));
}
