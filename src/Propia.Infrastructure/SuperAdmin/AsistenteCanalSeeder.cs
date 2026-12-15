using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.SuperAdmin;

/// <summary>
/// Siembra el agente del sistema "Propia" (asistente de canal, modulo Canales): responde cuando lo mencionan con
/// @Propia y propone acciones que el equipo confirma. Sus herramientas son LOCALES (las define el servicio del canal),
/// por eso la plantilla no lleva tools MCP. SEMILLA idempotente: solo crea la plantilla global si no existe, con su
/// clave; no pisa su prompt (el Super Admin manda). El agente se crea en cada copropiedad al primer uso.
/// </summary>
public static class AsistenteCanalSeeder
{
    public static async Task EnsureAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<PropiaDbContext>>();

        if (await db.AiAgentTemplates.AnyAsync(t => t.Clave == PlantillaAgente.ClaveAsistenteCanal)) return;

        // El proveedor habilitado con la llave guardada mas recientemente (la mas probable de estar vigente).
        var provider = await db.AiProviderConfigs.AsNoTracking()
            .Where(c => c.IsEnabled)
            .OrderByDescending(c => c.UpdatedAt ?? c.CreatedAt)
            .Select(c => (AiProvider?)c.Provider)
            .FirstOrDefaultAsync() ?? AiProvider.Claude;

        db.AiAgentTemplates.Add(new AiAgentTemplate
        {
            Id = Guid.NewGuid(),
            Name = AsistenteCanalAgente.Nombre,
            Role = AsistenteCanalAgente.RoleTag,
            Description = "Asistente de los canales: responde cuando lo mencionan con @Propia (resumen de datos, contratos por vencer, PQRSD, unidades y tareas) y propone crear una unidad, un PQRSD o una tarea; nada se crea hasta que alguien del equipo pulsa Confirmar.",
            Provider = provider,
            Model = null,
            SystemPrompt = AsistenteCanalAgente.SystemPrompt,
            Clave = PlantillaAgente.ClaveAsistenteCanal,
            IsActive = true,
            IncludeInOnboarding = false,
            SortOrder = 81,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        logger.LogWarning("[SEED] AsistenteCanalSeeder: plantilla global creada (provider {Provider}).", provider);
    }
}
