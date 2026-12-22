using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.SuperAdmin;

/// <summary>
/// Siembra el agente del sistema "Paty" (asistente de canal, modulo Canales): responde cuando lo mencionan con
/// @Paty y propone acciones que el equipo confirma. Sus herramientas son LOCALES (las define el servicio del canal),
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

        var existente = await db.AiAgentTemplates.FirstOrDefaultAsync(t => t.Clave == PlantillaAgente.ClaveAsistenteCanal);
        if (existente is not null)
        {
            // Cambio de nombre Propia -> Paty (2026-12-21): solo si el Super Admin NO edito el prompt sembrado.
            // Sube la version para que "Actualizar copropiedades" lleve el prompt nuevo a los agentes.
            if (Normal(existente.SystemPrompt) == Normal(AsistenteCanalAgente.SystemPromptV1Propia))
            {
                existente.SystemPrompt = AsistenteCanalAgente.SystemPrompt;
                if (existente.Name == AsistenteCanalAgente.NombreAnterior) existente.Name = AsistenteCanalAgente.Nombre;
                existente.Description = Descripcion;
                existente.Version += 1;
                existente.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
                logger.LogWarning("[SEED] AsistenteCanalSeeder: plantilla renombrada a {Nombre} (v{Version}).", existente.Name, existente.Version);
            }
            return;
        }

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
            Description = Descripcion,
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

    private const string Descripcion = "Asistente de los canales: responde cuando lo mencionan con @Paty (resumen de datos, contratos por vencer, PQRSD, unidades y tareas) y propone crear una unidad, un PQRSD o una tarea; nada se crea hasta que alguien del equipo pulsa Confirmar.";

    private static string Normal(string? s) => (s ?? "").Replace("\r\n", "\n").Trim();
}
