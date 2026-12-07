using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Columna "Agentes PROPIA" de Canales (GET /api/ia/agentes/actividad -> AgentesActividadService):
///  - Estado real: trabajando (uso de IA hace menos de 3 min), en espera (encendido sin uso reciente), apagado.
///  - Tarea = frase del origen guardado en ai_usage_logs.source (IaOrigen) y conteo de ejecuciones de hoy.
///  - Detalle = ultimo paso de la bitacora (agentes de WhatsApp).
///  - Orden: trabajando, espera (mas reciente primero), apagado.
///  - Aislamiento: con propia_app (RLS) una copropiedad no ve los agentes ni el uso de otra.
///  - IaOrigen: la clave fluye por los await y se restaura al salir del using.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class AgentesActividadFlowTests
{
    private readonly PostgresFixture _fx;
    public AgentesActividadFlowTests(PostgresFixture fx) => _fx = fx;

    [Fact]
    public async Task Estado_tarea_detalle_orden_y_aislamiento_por_copropiedad()
    {
        var tA = await SeedTenantAsync("[AGACT] A");
        var tB = await SeedTenantAsync("[AGACT] B");
        try
        {
            var ahora = DateTimeOffset.UtcNow;
            await using (var o = Owner())
            {
                var correo = Agente(tA, "[AGACT] Coordinador", true, 1);
                var documental = Agente(tA, "[AGACT] Documental", true, 2);
                var whatsapp = Agente(tA, "[AGACT] Porteria", true, 3);
                var apagado = Agente(tA, "[AGACT] Apagado", false, 4);
                var otro = Agente(tB, "[AGACT] De la otra", true, 1);
                o.AiAgents.AddRange(correo, documental, whatsapp, apagado, otro);
                o.AiUsageLogs.AddRange(
                    Uso(tA, correo.Id, IaOrigen.CorreoEntrante),
                    Uso(tA, documental.Id, IaOrigen.Ocr("recibo_servicio")),
                    Uso(tA, whatsapp.Id, IaOrigen.WhatsApp),
                    Uso(tB, otro.Id, IaOrigen.CorreoEntrante));
                o.AiAgentRunLogs.Add(new AiAgentRunLog
                {
                    TenantId = tA, AgentId = whatsapp.Id, ConversationId = Guid.NewGuid(), Kind = AiAgentRunLogKind.Inbound,
                    OccurredAt = ahora.AddMinutes(-1), Title = "Mensaje recibido", Content = "Hola, llego un domicilio para el 502",
                });
                await o.SaveChangesAsync();

                // CreatedAt lo fija el SaveChanges: se mueve a mano. Documental: hace 2 h (en espera); WhatsApp: hace 1 min.
                await o.Database.ExecuteSqlAsync($"UPDATE ai_usage_logs SET created_at = {ahora.AddHours(-2)} WHERE agent_id = {documental.Id}");
                await o.Database.ExecuteSqlAsync($"UPDATE ai_usage_logs SET created_at = {ahora.AddMinutes(-1)} WHERE agent_id = {whatsapp.Id}");
            }

            var lista = await ListarComoAsync(tA);

            Assert.DoesNotContain(lista, a => a.Nombre == "[AGACT] De la otra");
            Assert.Equal(new[] { "trabajando", "trabajando", "espera", "apagado" }, lista.Select(a => a.Estado).ToArray());
            Assert.Equal("[AGACT] Apagado", lista[^1].Nombre);

            var c = lista.Single(a => a.Nombre == "[AGACT] Coordinador");
            Assert.Equal(("trabajando", "Leyendo un correo entrante", 1), (c.Estado, c.Tarea, c.EjecucionesHoy));
            Assert.Null(c.Detalle);

            var d = lista.Single(a => a.Nombre == "[AGACT] Documental");
            Assert.Equal("espera", d.Estado);
            Assert.Equal("Leyendo un recibo de servicio p\u00fablico", d.Tarea);

            var w = lista.Single(a => a.Nombre == "[AGACT] Porteria");
            Assert.Equal("trabajando", w.Estado);
            Assert.Equal("Atendiendo una conversaci\u00f3n de WhatsApp", w.Tarea);
            Assert.Equal("Mensaje recibido: Hola, llego un domicilio para el 502", w.Detalle);

            var off = lista.Single(a => a.Nombre == "[AGACT] Apagado");
            Assert.Null(off.UltimaActividad);

            // La otra copropiedad solo ve su agente.
            var listaB = await ListarComoAsync(tB);
            Assert.Equal("[AGACT] De la otra", Assert.Single(listaB).Nombre);
        }
        finally
        {
            await CleanAsync(tA);
            await CleanAsync(tB);
        }
    }

    [Fact]
    public async Task IaOrigen_fluye_por_los_await_y_se_restaura()
    {
        Assert.Null(IaOrigen.Actual);
        using (IaOrigen.Fijar(IaOrigen.CorreoEntrante))
        {
            await Task.Yield();
            Assert.Equal(IaOrigen.CorreoEntrante, await Task.Run(() => IaOrigen.Actual));
            using (IaOrigen.Fijar(IaOrigen.Ocr("Poliza")))
                Assert.Equal("ocr-poliza", IaOrigen.Actual);
            Assert.Equal(IaOrigen.CorreoEntrante, IaOrigen.Actual);
        }
        Assert.Null(IaOrigen.Actual);
        using (IaOrigen.Fijar(new string('x', 40)))
            Assert.Equal(30, IaOrigen.Actual!.Length);
        Assert.Equal("Leyendo un documento", IaOrigen.Etiqueta("ocr-otro"));
        Assert.Equal("Respondiendo en el chat de prueba", IaOrigen.Etiqueta(IaOrigen.Prueba));
        Assert.Null(IaOrigen.Etiqueta(IaOrigen.SinMarcar)); // filas viejas sin origen: sin tarea inventada
    }

    // =======================================================================
    private static AiAgent Agente(Guid tenant, string nombre, bool activo, int orden)
        => new() { TenantId = tenant, Name = nombre, Role = "Rol de prueba", Provider = AiProvider.DeepSeek, IsActive = activo, SortOrder = orden };

    private static AiUsageLog Uso(Guid tenant, Guid agente, string origen)
        => new() { TenantId = tenant, AgentId = agente, Provider = AiProvider.DeepSeek, Model = "modelo-prueba", Source = origen, Success = true };

    /// <summary>Lista con el usuario de runtime (propia_app, RLS) y el tenant fijado, como en un request.</summary>
    private async Task<IReadOnlyList<AgenteActividadDto>> ListarComoAsync(Guid tenantId)
    {
        var ctx = new TenantContext();
        ctx.SetTenant(tenantId);
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(ctx)).Options;
        await using var db = new PropiaDbContext(opts, ctx);
        return await new AgentesActividadService(db, ctx).ListarAsync();
    }

    private PropiaDbContext Owner()
        => new(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext());

    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        await using var ctx = Owner();
        var t = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    private async Task CleanAsync(Guid tenantId)
    {
        await using var ctx = Owner();
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM ai_agent_run_logs WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM ai_usage_logs WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM ai_agents WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }
}
