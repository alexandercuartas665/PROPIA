using Microsoft.EntityFrameworkCore;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Asistente Paty (panel lateral, 2026-12-21): solo la respaldan agentes de conversacion de la copropiedad (los
/// del sistema, con clave de plantilla, no), se elige el configurado si esta activo o el primero activo, el
/// cambio valida (apagado / ajeno / de otra copropiedad) y el nombre (max 40), y la conversacion marca como
/// propuesta una tool de creacion en dry-run, con origen asistente-paty. Contra PostgreSQL real con propia_app.
/// </summary>
public partial class CanalesFlowTests
{
    [Fact]
    public async Task Paty_solo_agentes_de_conversacion_y_cambio_validado()
    {
        var a = await SeedTenantAsync("[PATY] A");
        var b = await SeedTenantAsync("[PATY] B");
        var clave = "paty-prueba-" + Guid.NewGuid().ToString("N")[..8];
        Guid tplId;
        await using (var ctx = OwnerDb())
        {
            var tpl = new AiAgentTemplate { Name = "[PATY] sistema", Clave = clave, SystemPrompt = "x" };
            ctx.AiAgentTemplates.Add(tpl);
            await ctx.SaveChangesAsync();
            tplId = tpl.Id;
        }
        try
        {
            Guid sistema, apagado, activo, ajeno;
            await using (var db = AppDb(a))
            {
                var s = new AiAgent { TenantId = a, Name = "Documental", TemplateId = tplId, IsActive = true, SortOrder = 0, Provider = AiProvider.DeepSeek };
                var off = new AiAgent { TenantId = a, Name = "Copiloto", IsActive = false, SortOrder = 1, Provider = AiProvider.Gemini };
                var on = new AiAgent { TenantId = a, Name = "Asistente A", IsActive = true, SortOrder = 2, Provider = AiProvider.DeepSeek };
                db.AiAgents.AddRange(s, off, on);
                await db.SaveChangesAsync();
                (sistema, apagado, activo) = (s.Id, off.Id, on.Id);
            }
            await using (var db = AppDb(b))
            {
                var otro = new AiAgent { TenantId = b, Name = "Asistente B", IsActive = true, Provider = AiProvider.DeepSeek };
                db.AiAgents.Add(otro);
                await db.SaveChangesAsync();
                ajeno = otro.Id;
            }

            var cfg = await Paty(a).ConfigAsync(esAdmin: true, Ct);
            Assert.Equal("Paty", cfg.Nombre);
            Assert.Equal(activo, cfg.Agente?.Id);
            Assert.Equal(new[] { apagado, activo }, cfg.Agentes.Select(x => x.Id).ToArray());
            Assert.True(cfg.PuedeCambiar);
            Assert.False((await Paty(a).ConfigAsync(esAdmin: false, Ct)).PuedeCambiar);

            // Apagado, del sistema o de otra copropiedad: no se puede elegir.
            var e1 = await Assert.ThrowsAsync<InvalidOperationException>(() => Paty(a).ActualizarAsync(new ActualizarAsistenteRequest(apagado), Ct));
            Assert.Contains("apagado", e1.Message);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Paty(a).ActualizarAsync(new ActualizarAsistenteRequest(sistema), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Paty(a).ActualizarAsync(new ActualizarAsistenteRequest(ajeno), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Paty(a).ActualizarAsync(new ActualizarAsistenteRequest(Nombre: new string('x', 41)), Ct));

            // Nombre propio; vacio vuelve a "Paty".
            var cambiado = await Paty(a).ActualizarAsync(new ActualizarAsistenteRequest(activo, "  Lupe "), Ct);
            Assert.Equal("Lupe", cambiado.Nombre);
            Assert.Equal(activo, cambiado.Agente?.Id);
            Assert.Equal("Paty", (await Paty(a).ActualizarAsync(new ActualizarAsistenteRequest(Nombre: " "), Ct)).Nombre);

            // El configurado se apaga -> cae al primero activo; sin activos, Paty no esta disponible.
            await using (var db = AppDb(a))
            {
                await db.AiAgents.Where(x => x.Id == apagado).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, true));
                await db.AiAgents.Where(x => x.Id == activo).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false));
            }
            Assert.Equal(apagado, (await Paty(a).ConfigAsync(true, Ct)).Agente?.Id);
            await using (var db = AppDb(a))
                await db.AiAgents.Where(x => x.Id == apagado).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false));
            Assert.Null((await Paty(a).ConfigAsync(true, Ct)).Agente);

            // La copropiedad B no ve los agentes de A.
            Assert.Equal(new[] { ajeno }, (await Paty(b).ConfigAsync(true, Ct)).Agentes.Select(x => x.Id).ToArray());
        }
        finally
        {
            await LimpiarAgentesAsync(a);
            await LimpiarAgentesAsync(b);
            await using (var ctx = OwnerDb())
                await ctx.Database.ExecuteSqlAsync($"DELETE FROM ai_agent_templates WHERE id = {tplId}");
            await CleanupTenantAsync(a);
            await CleanupTenantAsync(b);
            await CleanupGlobalesAsync();
        }
    }

    [Fact]
    public async Task Paty_conversa_con_origen_propio_y_marca_propuestas_en_dry_run()
    {
        var t = await SeedTenantAsync("[PATY] conversa");
        try
        {
            await using (var db = AppDb(t))
            {
                db.AiAgents.Add(new AiAgent { TenantId = t, Name = "Asistente", IsActive = true, Provider = AiProvider.DeepSeek, SystemPrompt = "Instruccion del agente X1" });
                await db.SaveChangesAsync();
            }
            var ia = new IaPatyFalsa("Te propongo la tarea.", new AiToolCall("1", "tareas_listar", "{}"), new AiToolCall("2", "crear_tarea", "{\"titulo\":\"Revisar bomba\"}"));
            var turnos = new[] { new AsistenteTurnoDto("user", "Crea una tarea para revisar la bomba") };

            var r = await Paty(t, ia).ResponderAsync(new AsistenteMensajeRequest(turnos, new AsistenteContextoDto("dashboard-copropiedad", null, null, null)), "tok", Ct);
            Assert.True(r.Ok);
            Assert.True(r.Propuesta);
            Assert.Equal(new[] { "tareas_listar", "crear_tarea (propuesta)" }, r.Herramientas.ToArray());
            Assert.Equal(IaOrigen.AsistentePaty, ia.Origen);
            Assert.True(ia.SoloPropuestas);
            Assert.Equal("tok", ia.Token);
            Assert.Contains("[PATY] conversa", ia.Prompt);
            Assert.Contains("Instruccion del agente X1", ia.Prompt);
            Assert.Contains(r.Enlaces, e => e.Url == "/tareas");
            // Ya en Tareas no ofrece "Ir a Tareas".
            var enTareas = await Paty(t, ia).ResponderAsync(new AsistenteMensajeRequest(turnos, new AsistenteContextoDto("tareas", null, null, null)), "tok", Ct);
            Assert.DoesNotContain(enTareas.Enlaces, e => e.Url == "/tareas");

            // Confirmar: el servidor agrega la instruccion de ejecutar y ya no es propuesta.
            var hist = turnos.Append(new AsistenteTurnoDto("assistant", "Te propongo la tarea.")).ToList();
            var c = await Paty(t, ia).ResponderAsync(new AsistenteMensajeRequest(hist, null, ConfirmarAccion: true), "tok", Ct);
            Assert.True(c.Ok);
            Assert.False(c.Propuesta);
            Assert.Equal(AsistentePaty.TextoConfirmar, ia.Turnos[^1].Text);

            Assert.False(ia.SoloPropuestas);

            // Sin el boton Crear, el motor corre en "solo propuestas" (fuerza dryRun=true en tools de creacion)
            // aunque el usuario escriba "si, creala" y el modelo pida dryRun=false.
            var iaTexto = new IaPatyFalsa("Creada.", new AiToolCall("3", "crear_tarea", "{\"dryRun\":false}"));
            var porTexto = await Paty(t, iaTexto).ResponderAsync(new AsistenteMensajeRequest(
                new[] { new AsistenteTurnoDto("user", "si, creala ya") }), "tok", Ct);
            Assert.True(iaTexto.SoloPropuestas);
            Assert.True(porTexto.Propuesta);
            Assert.False(AsistentePaty.SoloPropuestas);

            // La propuesta fallo (ej. tablero inexistente): no hay nada que confirmar, sin boton. Si un segundo intento paso, si.
            var falla = new AiToolCall("4", "crear_tarea", "{}", Fallo: true);
            var fallida = await Paty(t, new IaPatyFalsa("Ese tablero no existe.", falla)).ResponderAsync(new AsistenteMensajeRequest(turnos), "tok", Ct);
            Assert.False(fallida.Propuesta);
            Assert.Equal(new[] { "crear_tarea" }, fallida.Herramientas.ToArray());
            Assert.True((await Paty(t, new IaPatyFalsa("Te la propongo.", falla, new AiToolCall("5", "crear_tarea", "{}"))).ResponderAsync(new AsistenteMensajeRequest(turnos), "tok", Ct)).Propuesta);

            // En modo Preguntar no existe el boton: si el modelo imita una propuesta, se cambia por la explicacion.
            var imita = new IaPatyFalsa("Te propongo la tarea. Pulsa el bot\u00f3n \"Crear\".");
            Assert.Contains("Cambia a Actuar", (await Paty(t, imita).ResponderAsync(new AsistenteMensajeRequest(turnos, Modo: PatyModo.Preguntar), "tok", Ct)).Texto);
            Assert.DoesNotContain("Pulsa el bot", (await Paty(t, imita).ResponderAsync(new AsistenteMensajeRequest(turnos), "tok", Ct)).Texto);
            Assert.True(AsistentePaty.EsCreacion("micopropiedad_crear_zona"));
            Assert.True(AsistentePaty.EsCreacion("crear_tarea"));
            Assert.False(AsistentePaty.EsCreacion("tareas_listar"));
        }
        finally
        {
            await LimpiarAgentesAsync(t);
            await CleanupTenantAsync(t);
            await CleanupGlobalesAsync();
        }
    }

    private AsistentePatyService Paty(Guid tenantId, IAiInferenceService? ia = null) => PatyCon(tenantId, ia, null);

    private async Task LimpiarAgentesAsync(Guid tenantId)
    {
        await using var ctx = OwnerDb();
        await ctx.Database.OpenConnectionAsync();
        var tid = tenantId.ToString();
        await ctx.Database.ExecuteSqlAsync($"SELECT set_config('app.tenant_id', {tid}, false)");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM ai_agents WHERE tenant_id = {tenantId}");
    }

    private sealed class IaPatyFalsa : IAiInferenceService
    {
        private readonly string _texto;
        private readonly AiToolCall[] _llamadas;
        public string? Origen { get; private set; }
        public bool SoloPropuestas { get; private set; }
        public string? Token { get; private set; }
        public string Prompt { get; private set; } = "";
        public IReadOnlyList<AiChatTurn> Turnos { get; private set; } = Array.Empty<AiChatTurn>();
        /// <summary>El proveedor falla con este error.</summary>
        public string? Falla { get; init; }
        /// <summary>Corre al llamar a la IA (ej. detener la respuesta).</summary>
        public Action? AlLlamar { get; init; }
        private Func<string, bool> _puede = _ => true;
        /// <summary>La tool habria corrido con dryRun=false durante la llamada.</summary>
        public bool PuedeEscribir(string tool) => _puede(tool);
        public IaPatyFalsa(string texto, params AiToolCall[] llamadas) { _texto = texto; _llamadas = llamadas; }

        public Task<AiChatResult> TestChatAsync(Guid agentId, IReadOnlyList<AiChatTurn> turns, string? systemPromptOverride = null,
            string? bearerToken = null, string? contactPhone = null, Guid? conversationId = null, CancellationToken ct = default)
        {
            Origen = IaOrigen.Actual;
            SoloPropuestas = AsistentePaty.SoloPropuestas;
            Token = bearerToken;
            Prompt = systemPromptOverride ?? "";
            Turnos = turns;
            var libres = new[] { "crear_tarea", "crear_pqr", "micopropiedad_actualizar_finanzas" }
                .Where(x => false.Equals(AsistentePaty.ForzarPropuesta(x, new Dictionary<string, object?> { ["dryRun"] = false }, true)["dryRun"])).ToHashSet();
            _puede = libres.Contains;
            AlLlamar?.Invoke();
            ct.ThrowIfCancellationRequested();
            if (Falla is not null) return Task.FromResult(new AiChatResult(false, null, Falla));
            return Task.FromResult(new AiChatResult(true, "**" + _texto + "**", null, Llamadas: _llamadas));
        }

        public Task<string?> DescribeInboundMediaAsync(Guid agentId, string mimeType, string base64, string instruction, CancellationToken ct = default)
            => Task.FromResult<string?>(null);

        public Task<AiChatResult> ChatConHerramientasAsync(Guid agentId, IReadOnlyList<AiChatTurn> turns, IReadOnlyList<AiToolSpec> herramientas,
            Func<AiToolCall, CancellationToken, Task<string>> ejecutar, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
