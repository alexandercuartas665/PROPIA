using Propia.Application.InfraestructuraIa;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>
/// El asistente de Canales se llama Paty desde 2026-12-21: responde a @Paty y sigue respondiendo a @Propia (su
/// nombre anterior), sin importar mayusculas. El prompt v1 queda guardado para que el seeder reconozca la
/// plantilla sin editar y la migre a Paty.
/// </summary>
public class AsistenteCanalMencionTests
{
    [Theory]
    [InlineData("@Paty cuantas tareas abiertas hay?", true)]
    [InlineData("hola @paty", true)]
    [InlineData("@Propia resume el canal", true)]
    [InlineData("@PROPIA", true)]
    [InlineData("Paty sin arroba no llama", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void EsMencion_acepta_Paty_y_Propia(string? texto, bool esperado)
        => Assert.Equal(esperado, AsistenteCanalAgente.EsMencion(texto));

    [Fact]
    public void Prompt_nuevo_es_Paty_y_el_v1_sigue_siendo_Propia()
    {
        Assert.Equal("Paty", AsistenteCanalAgente.Nombre);
        Assert.Contains("Eres Paty", AsistenteCanalAgente.SystemPrompt);
        Assert.Contains("@Paty", AsistenteCanalAgente.SystemPrompt);
        Assert.DoesNotContain("Eres Propia", AsistenteCanalAgente.SystemPrompt);
        Assert.Contains("Eres Propia", AsistenteCanalAgente.SystemPromptV1Propia);
    }
}
