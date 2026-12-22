using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Application.InfraestructuraIa;
using Propia.Application.MiCopropiedad;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>Paty por plan y por copropiedad (Super Admin), tope mensual de tokens y reporte de consumo. PostgreSQL real.</summary>
public partial class CanalesFlowTests
{
    [Fact]
    public async Task PatyAcceso_manda_la_copropiedad_luego_su_plan_luego_el_de_la_organizacion()
    {
        var t = await SeedPatyAsync("[PACC] reglas");
        Guid org, sin, con;
        await using (var o = OwnerDb())
        {
            var g = new Organizacion { Nombre = "[PACC] org", Nit = "9" + Random.Shared.Next(100000000, 999999999) };
            Plan p1 = new() { Nombre = "[PACC] sin", FeeBase = 1, IncluyePaty = false }, p2 = new() { Nombre = "[PACC] con", FeeBase = 1 };
            o.AddRange(g, p1, p2);
            await o.SaveChangesAsync();
            await o.Tenants.Where(x => x.Id == t).ExecuteUpdateAsync(s => s.SetProperty(x => x.OrganizacionId, g.Id));
            (org, sin, con) = (g.Id, p1.Id, p2.Id);
        }
        async Task Suscribir(Guid? copropiedad, Guid? organizacion, Guid plan, EstadoSuscripcion estado = EstadoSuscripcion.Activa)
        {
            await using var o = OwnerDb();
            o.Suscripciones.Add(new Suscripcion { CopropiedadId = copropiedad, OrganizacionId = organizacion, PlanId = plan, Estado = estado, FechaInicio = new(2026, 12, 1), FechaAniversario = 1, FechaProximoCobro = new(2027, 1, 1) });
            await o.SaveChangesAsync();
        }
        async Task Ajustar(AccesoPaty a) { await using var o = OwnerDb(); await o.Tenants.Where(x => x.Id == t).ExecuteUpdateAsync(s => s.SetProperty(x => x.AccesoPaty, a)); }
        Task<bool> Incluida() => Control(t).IncluidaAsync(Ct);
        try
        {
            Assert.True(await Incluida());                                             // sin plan: la conserva
            await Suscribir(null, org, sin);
            Assert.False(await Incluida());                                            // plan de la organizacion
            await Suscribir(t, null, con, EstadoSuscripcion.Cancelada);
            Assert.False(await Incluida());                                            // una suscripcion cancelada no cuenta
            await Suscribir(t, null, con);
            Assert.True(await Incluida());                                             // la propia gana a la de la organizacion
            await Ajustar(AccesoPaty.Apagada);
            Assert.False(await Incluida());

            // Apagada: ni configuracion, ni respuesta, ni @Paty en Canales. La IA no llega a llamarse.
            var ia = new IaPatyFalsa("no deberia salir");
            var paty = new AsistentePatyService(AppDb(t), Ctx(t), ia, control: Control(t));
            var cfg = await paty.ConfigAsync(true, Ct);
            Assert.Equal((false, null, 0), (cfg.Incluida, cfg.Agente, cfg.Agentes.Count));
            var r = await paty.ResponderAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", "hola") }), "tok", Ct);
            Assert.Equal((false, PatyAcceso.NoIncluida), (r.Ok, r.Error));
            Assert.Equal("", ia.Prompt ?? "");

            await Ajustar(AccesoPaty.Encendida);
            Assert.True((await paty.ConfigAsync(true, Ct)).Incluida);
            Assert.True((await paty.ResponderAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", "hola") }), "tok", Ct)).Ok);
        }
        finally { await LimpiarAccesoAsync(t, org, sin, con); }
    }

    [Fact]
    public async Task PatyAcceso_el_tope_cuenta_solo_a_Paty_en_el_mes_y_por_copropiedad()
    {
        Guid t = await SeedPatyAsync("[PACC] tope"), vecino = await SeedPatyAsync("[PACC] tope B");
        Guid plan;
        await using (var o = OwnerDb())
        {
            var p = new Plan { Nombre = "[PACC] tope", FeeBase = 1, LimiteTokensPatyMensual = 1000 };
            o.Planes.Add(p);
            foreach (var id in new[] { t, vecino })
                o.Suscripciones.Add(new Suscripcion { CopropiedadId = id, Plan = p, Estado = EstadoSuscripcion.Activa, FechaInicio = new(2026, 12, 1), FechaAniversario = 1, FechaProximoCobro = new(2027, 1, 1) });
            await o.SaveChangesAsync();
            plan = p.Id;
        }
        async Task Gastar(Guid quien, string origen, int ent, int sal, DateTimeOffset? cuando = null)
        {
            await using var db = AppDb(quien);
            var l = new AiUsageLog { TenantId = quien, Provider = AiProvider.DeepSeek, Model = "m", InputTokens = ent, OutputTokens = sal, TotalTokens = ent + sal, EstimatedCostUsd = 0.5m, Source = origen, Success = true };
            db.AiUsageLogs.Add(l);
            await db.SaveChangesAsync();
            if (cuando is { } c) await db.AiUsageLogs.Where(x => x.Id == l.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, c));
        }
        try
        {
            var hoy = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5));
            var (desde, _) = PatyAcceso.Mes(hoy.Year, hoy.Month);
            await Gastar(t, IaOrigen.AsistentePaty, 500, 100);
            await Gastar(t, IaOrigen.AsistenteCanal, 300, 99);
            await Gastar(t, IaOrigen.CorreoEntrante, 90000, 0);                          // otra IA: no cuenta
            await Gastar(t, IaOrigen.AsistentePaty, 90000, 0, desde.AddMinutes(-1));     // mes anterior en hora de Colombia
            await Gastar(vecino, IaOrigen.AsistentePaty, 7, 3);
            Assert.Null(await Control(t).MotivoBloqueoAsync(Ct));                       // 999 de 1000
            await Gastar(t, IaOrigen.AsistentePaty, 1, 0);
            Assert.Contains("lleg\u00f3 al tope", await Control(t).MotivoBloqueoAsync(Ct));
            Assert.Null(await Control(vecino).MotivoBloqueoAsync(Ct));                  // el tope es de cada copropiedad

            // Agotado: la pregunta queda en el historial con el aviso y no se llama a la IA.
            var ana = Guid.NewGuid();
            var ia = new IaPatyFalsa("no deberia salir");
            IPatyConversacionesService conv = new AsistentePatyService(AppDb(t), Ctx(t), ia, control: Control(t));
            var c = await conv.CrearAsync(ana, new CrearPatyConversacionRequest("hola"), Ct);
            var r = (await conv.ResponderAsync(ana, Pregunta(c.Id, "hola"), "tok", Ct))!;
            Assert.False(r.Ok);
            Assert.Contains("lleg\u00f3 al tope", (await conv.ObtenerAsync(ana, c.Id, Ct))!.Mensajes[^1].Texto);
            Assert.Equal("", ia.Prompt ?? "");

            // @Paty en Canales tampoco responde, y lo dice.
            var persona = await SeedUsuarioAsync(t, "Ana", await SeedRolAsync(CategoriaRol.Administrativo));
            var canales = BuildService(t, persona);
            var canal = await canales.CrearAsync(new CrearCanalRequest("Tope", TipoCanal.Tema, null), Ct);
            var m = (await canales.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("@Paty hola", null), Ct))!;
            var propia = new Propia.Infrastructure.Canales.CanalAsistenteService(AppDb(t), Http(t, persona), Ctx(t), canales, null!, new AgentesPropia(), new IaGuion("no"),
                Falso<IMiCopropiedadService>.Crear().Proxy, Falso<IPqrsdService>.Crear().Proxy, Microsoft.Extensions.Logging.Abstractions.NullLogger<Propia.Infrastructure.Canales.CanalAsistenteService>.Instance, Control(t));
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => propia.PreguntarAsync(canal.Id, m.Id, Ct));
            Assert.Contains("lleg\u00f3 al tope", ex.Message);

            // Reporte del Super Admin: sin copropiedad activa, cada fila con lo suyo; al salir no queda ninguna fijada.
            var tc = new TenantContext();
            await using var db = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.AppConnectionString).AddInterceptors(new TenantConnectionInterceptor(tc)).Options, tc);
            var svc = new PatyAccesoService(db, tc);
            var rep = await svc.ConsumoAsync(hoy.Year, hoy.Month, Ct);
            Assert.Null(tc.CurrentTenantId);
            var f = rep.Filas.Single(x => x.TenantId == t);
            Assert.Equal((2, 601L, 1, 399L, 801L, 199L, 1000L), (f.ConsultasPagina, f.TokensPagina, f.ConsultasCanales, f.TokensCanales, f.TokensEntrada, f.TokensSalida, f.Tope));
            Assert.Equal((1000L, 1.5m, "[PACC] tope", true), (f.Tokens, f.CostoUsd, f.Plan, f.Incluida));
            Assert.Equal(10, rep.Filas.Single(x => x.TenantId == vecino).Tokens);
            using var wb = new XLWorkbook(new MemoryStream(await svc.ConsumoExcelAsync(hoy.Year, hoy.Month, Ct)));
            var ws = wb.Worksheet(1);
            Assert.Equal((14, rep.Filas.Count + 1), (ws.LastColumnUsed()!.ColumnNumber(), ws.LastRowUsed()!.RowNumber()));
            Assert.Equal(1000, ws.RowsUsed().Single(x => x.Cell(1).GetString() == "[PACC] tope").Cell(10).GetDouble());
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ConsumoAsync(2026, 13, Ct));
        }
        finally { await LimpiarAccesoAsync(t, null, plan); await LimpiarAccesoAsync(vecino, null); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task PatyAcceso_los_tokens_gastados_se_anotan_aunque_se_detenga_la_respuesta()
    {
        var t = await SeedPatyAsync("[PACC] detener");
        try
        {
            using var cts = new CancellationTokenSource();
            var motor = new Motor(this, t, ("listar_tareas", "{}"), ("pqrsd_por_vencer", "{}")) { AlEjecutar = cts.Cancel };
            Guid agente;
            await using (var db = AppDb(t))
            {
                agente = (await db.AiAgents.SingleAsync()).Id;
                foreach (var tool in new[] { "listar_tareas", "pqrsd_por_vencer" })
                    db.AiAgentMcpTools.Add(new AiAgentMcpTool { AgentId = agente, ConnectionCode = "copropiedades", ToolName = tool });
                await db.SaveChangesAsync();
            }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => motor.Ia.TestChatAsync(agente, new[] { new AiChatTurn("user", "hola") }, "p", "tok", ct: cts.Token));
            Assert.Equal((1, 1, false), Assert.Single(motor.Anotados));
        }
        finally { await LimpiarProveedorAsync(); await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task PatyAcceso_Paty_siempre_usa_DeepSeek_y_el_agente_conserva_su_proveedor()
    {
        var t = await SeedPatyAsync("[PACC] proveedor");
        var prestado = false;
        try
        {
            var motor = new Motor(this, t);
            await using (var o = OwnerDb())
                if (!await o.AiProviderConfigs.AnyAsync(x => x.Provider == AiProvider.Gemini))
                {
                    o.AiProviderConfigs.Add(new AiProviderConfig { Provider = AiProvider.Gemini, IsEnabled = true, ApiKeyEncrypted = "gemini-prueba", Model = "g" });
                    await o.SaveChangesAsync();
                    prestado = true;
                }
            Guid agente;
            await using (var db = AppDb(t))
            {
                var a = await db.AiAgents.SingleAsync();
                (a.Provider, a.Model, agente) = (AiProvider.Gemini, "gemini-x", a.Id);
                db.AiAgentMcpTools.Add(new AiAgentMcpTool { AgentId = a.Id, ConnectionCode = "copropiedades", ToolName = "listar_tareas" });
                await db.SaveChangesAsync();
            }
            var paty = new AsistentePatyService(AppDb(t), Ctx(t), motor.Ia, control: Control(t));
            Assert.True((await paty.ResponderAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", "hola") }), "tok", Ct)).Ok);
            AiToolSpec[] tools = { new("x", null, "{}") };
            using (IaOrigen.Fijar(IaOrigen.AsistenteCanal))
                await motor.Ia.ChatConHerramientasAsync(agente, new[] { new AiChatTurn("user", "hola") }, tools, (_, _) => Task.FromResult("{}"), Ct);
            Assert.All(motor.Usados, u => Assert.Equal(AiProvider.DeepSeek, u.Proveedor));
            Assert.DoesNotContain(motor.Usados, u => u.Modelo == "gemini-x");

            // El mismo agente fuera de Paty (WhatsApp) sigue con lo suyo.
            using (IaOrigen.Fijar(IaOrigen.WhatsApp))
                await motor.Ia.ChatConHerramientasAsync(agente, new[] { new AiChatTurn("user", "hola") }, tools, (_, _) => Task.FromResult("{}"), Ct);
            Assert.Equal((3, (AiProvider.Gemini, "gemini-x")), (motor.Usados.Count, motor.Usados[^1]));
            await using (var db = AppDb(t)) Assert.Equal(AiProvider.Gemini, (await db.AiAgents.AsNoTracking().SingleAsync()).Provider);
        }
        finally
        {
            if (prestado) await using (var o = OwnerDb()) await o.AiProviderConfigs.Where(x => x.Provider == AiProvider.Gemini && x.ApiKeyEncrypted == "gemini-prueba").ExecuteDeleteAsync();
            await LimpiarProveedorAsync();
            await LimpiarPatyAsync(t);
        }
    }

    [Fact]
    public async Task La_copropiedad_edita_sus_agentes_sin_ver_ni_cambiar_el_proveedor_de_IA()
    {
        var t = await SeedPatyAsync("[PACC] marca");
        try
        {
            Guid agente;
            await using (var db = AppDb(t))
            {
                var a = await db.AiAgents.SingleAsync();
                (a.Provider, a.Model, agente) = (AiProvider.Gemini, "gemini-x", a.Id);
                await db.SaveChangesAsync();
            }
            var api = new IaControllerPrueba(new AiAgentService(AppDb(t), Ctx(t)));
            // Aunque el cliente mande otro proveedor, el agente conserva el suyo y la respuesta no lo dice.
            var dto = await api.Editar(agente, new UpdateAiAgentRequest("Nuevo nombre", null, AiProvider.Claude, "otro", "p"));
            Assert.Equal(("Nuevo nombre", null, null), (dto.Name, dto.Provider, dto.Model));
            await using (var db = AppDb(t))
            {
                var a = await db.AiAgents.AsNoTracking().SingleAsync();
                Assert.Equal(("Nuevo nombre", AiProvider.Gemini, "gemini-x"), (a.Name, a.Provider, a.Model));
            }
            Assert.All(await api.Listar(), a => Assert.Null(a.Provider));
            var nuevo = await api.Crear(new CreateAiAgentRequest("Otro", null, null, null, "p"));
            Assert.Null(nuevo.Provider);
            // La regla de no decirlo va en el prompt de todos los agentes.
            var motor = new Motor(this, t);
            await Paty(t, motor.Ia).ResponderAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", "\u00bfEres DeepSeek?") }), "tok", Ct);
            Assert.Contains(MarcaIa.Regla, motor.Prompt);
        }
        finally { await LimpiarProveedorAsync(); await LimpiarPatyAsync(t); }
    }

    // El controlador real; solo usa el servicio de agentes.
    private sealed class IaControllerPrueba(IAiAgentService agentes)
    {
        private readonly Propia.Api.Controllers.IaController _c = new(null!, null!, agentes, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        private static T De<T>(Microsoft.AspNetCore.Mvc.IActionResult r) => (T)((Microsoft.AspNetCore.Mvc.ObjectResult)r).Value!;
        public async Task<List<AiAgentDto>> Listar() => De<IEnumerable<AiAgentDto>>(await _c.ListAgentes(Ct)).ToList();
        public async Task<AiAgentDto> Editar(Guid id, UpdateAiAgentRequest r) => De<AiAgentDto>(await _c.ActualizarAgente(id, r, Ct));
        public async Task<AiAgentDto> Crear(CreateAiAgentRequest r) => De<AiAgentDto>(await _c.CrearAgente(r, Ct));
    }

    // =============================== ayudas ===============================

    private static TenantContext Ctx(Guid t) { var tc = new TenantContext(); tc.SetTenant(t); return tc; }

    private PatyAccesoService Control(Guid t) => new(AppDb(t), Ctx(t));

    private async Task LimpiarAccesoAsync(Guid t, Guid? org, params Guid[] planes)
    {
        await using (var db = AppDb(t)) await db.AiUsageLogs.ExecuteDeleteAsync();
        await using (var o = OwnerDb())
        {
            await o.Suscripciones.Where(s => s.CopropiedadId == t || (org != null && s.OrganizacionId == org)).ExecuteDeleteAsync();
            await o.Tenants.Where(x => x.Id == t).ExecuteUpdateAsync(s => s.SetProperty(x => x.OrganizacionId, (Guid?)null));
            if (org is not null) await o.Organizaciones.Where(x => x.Id == org).ExecuteDeleteAsync();
            await o.Planes.Where(p => planes.Contains(p.Id) && !o.Suscripciones.Any(s => s.PlanId == p.Id)).ExecuteDeleteAsync();
        }
        await LimpiarPatyAsync(t);
    }
}
