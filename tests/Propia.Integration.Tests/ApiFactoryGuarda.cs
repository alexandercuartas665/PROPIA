using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Propia.Infrastructure.Persistence;

namespace Propia.Integration.Tests;

/// <summary>
/// Guarda comun para toda WebApplicationFactory de las pruebas: la API levantada debe usar la base del
/// contenedor Testcontainers que se le paso, nunca la de appsettings.Development (propia_dev en 5433).
/// Si la cadena no entra a tiempo (p. ej. alguien vuelve a ponerla solo con ConfigureAppConfiguration),
/// las pruebas crean y borran datos en la base de desarrollo real. Esto lo hace fallar de inmediato.
/// </summary>
public static class ApiFactoryGuarda
{
    public static IHost VerificarBaseDelContenedor(IHost host, string connEsperada)
    {
        string? connReal;
        using (var scope = host.Services.CreateScope())
        {
            connReal = scope.ServiceProvider.GetRequiredService<PropiaDbContext>().Database.GetConnectionString();
        }

        var esperada = new NpgsqlConnectionStringBuilder(connEsperada);
        var real = new NpgsqlConnectionStringBuilder(connReal);
        if (!string.Equals(esperada.Host, real.Host, StringComparison.OrdinalIgnoreCase)
            || esperada.Port != real.Port
            || !string.Equals(esperada.Database, real.Database, StringComparison.Ordinal))
        {
            host.Dispose();
            throw new InvalidOperationException(
                $"La API de pruebas NO apunta al contenedor: esperado {esperada.Host}:{esperada.Port}/{esperada.Database}, " +
                $"real {real.Host}:{real.Port}/{real.Database}. Revisar UseSetting(\"ConnectionStrings:Propia\") en la fabrica.");
        }
        return host;
    }
}
