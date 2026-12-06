using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.SuperAdmin;

/// <summary>
/// Siembra el agente del sistema "Resumen de canal" (modulo Canales): resume la conversacion de un canal en pocos puntos
/// cuando un miembro lo pide. Sin tools MCP (un turno). SEMILLA idempotente: solo crea la plantilla global si no existe,
/// con su clave; no pisa su prompt (el Super Admin manda). El agente se crea en cada copropiedad al primer uso.
/// </summary>
public static class ResumenCanalSeeder
{
    public static async Task EnsureAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<PropiaDbContext>>();

        if (await db.AiAgentTemplates.AnyAsync(t => t.Clave == PlantillaAgente.ClaveResumenCanal)) return;

        // El proveedor habilitado con la llave guardada mas recientemente (la mas probable de estar vigente).
        var provider = await db.AiProviderConfigs.AsNoTracking()
            .Where(c => c.IsEnabled)
            .OrderByDescending(c => c.UpdatedAt ?? c.CreatedAt)
            .Select(c => (AiProvider?)c.Provider)
            .FirstOrDefaultAsync() ?? AiProvider.Claude;

        db.AiAgentTemplates.Add(new AiAgentTemplate
        {
            Id = Guid.NewGuid(),
            Name = ResumenCanalAgente.Nombre,
            Role = ResumenCanalAgente.RoleTag,
            Description = "Resume la conversaci\u00f3n de un canal (mensajes, hitos y registro del caso) en pocos puntos: estado, pendientes, responsables y pr\u00f3ximo hito. Se pide desde el men\u00fa + del canal.",
            Provider = provider,
            Model = null,
            SystemPrompt = ResumenCanalAgente.SystemPrompt,
            Clave = PlantillaAgente.ClaveResumenCanal,
            IsActive = true,
            IncludeInOnboarding = false,
            SortOrder = 80,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        logger.LogWarning("[SEED] ResumenCanalSeeder: plantilla global creada (provider {Provider}).", provider);
    }
}
