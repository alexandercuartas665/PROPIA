using Propia.Application.Directorio;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>T16/R3: el nombre escrito en una sola casilla se parte con los 2 ultimos como apellidos y,
/// si la persona ya tenia nombres/apellidos, se respeta su division.</summary>
public class NombrePersonaTests
{
    [Theory]
    [InlineData("Ana", "Ana", "")]
    [InlineData("Ana Mesa", "Ana", "Mesa")]
    [InlineData("Ana Mesa Ruiz", "Ana", "Mesa Ruiz")]
    [InlineData("Ana Valeria Mesa Ruiz", "Ana Valeria", "Mesa Ruiz")]
    [InlineData("  Ana   Valeria  Mesa  Ruiz ", "Ana Valeria", "Mesa Ruiz")]
    [InlineData("", "", "")]
    public void Sin_division_previa_toma_los_dos_ultimos_como_apellidos(string completo, string nombres, string apellidos)
        => Assert.Equal((nombres, apellidos), NombrePersona.Partir(completo));

    [Fact]
    public void Sin_cambios_respeta_la_division_actual()
        => Assert.Equal(("Maria", "De La Cruz Perez"), NombrePersona.Partir("Maria De La Cruz Perez", "Maria", "De La Cruz Perez"));

    [Fact]
    public void Solo_cambian_los_apellidos()
        => Assert.Equal(("Maria", "Gomez"), NombrePersona.Partir("Maria Gomez", "Maria", "De La Cruz Perez"));

    [Fact]
    public void Segundo_nombre_agregado_va_a_nombres()
        => Assert.Equal(("Camilo Andres", "Betancur Escobar"), NombrePersona.Partir("Camilo Andres Betancur Escobar", "Camilo", "Betancur Escobar"));

    [Fact]
    public void Solo_cambian_los_nombres()
        => Assert.Equal(("Ana Maria", "De La Cruz Perez"), NombrePersona.Partir("Ana Maria De La Cruz Perez", "Maria", "De La Cruz Perez"));
}
