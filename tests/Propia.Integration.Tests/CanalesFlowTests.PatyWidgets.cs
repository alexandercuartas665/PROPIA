using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ModelContextProtocol.Server;
using Propia.Api.Mcp;
using Propia.Application.InfraestructuraIa;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Paty Studio, Ola 4: widgets de datos. Se guarda la consulta y no los datos, cada quien los ve con SU token y su rol, una
/// tool de escritura no puede ser widget, y los indicadores exigen el permiso Ver de su modulo. PostgreSQL real.
/// </summary>
public partial class CanalesFlowTests
{
    private const string WidgetPqrsd = "Listo.\n[WIDGET tool=\"pqrsd_por_estado\" vista=\"BarrasH\" titulo=\"PQRSD\" accion=\"nuevo\"]{\"dias\":90}[/WIDGET]";

    [Fact]
    public void PatyWidgets_el_catalogo_coincide_con_las_tools_de_indicadores()
    {
        var tools = typeof(AsistenteIndicadoresTools).GetMethods().Select(m => m.GetCustomAttributes(typeof(McpServerToolAttribute), false).OfType<McpServerToolAttribute>().FirstOrDefault()?.Name)
            .OfType<string>().Order().ToArray();
        Assert.Equal(PatyWidgets.Catalogo.Select(i => i.Tool).Order().ToArray(), tools);
    }

    [Fact]
    public async Task PatyWidgets_guarda_la_consulta_versiona_la_forma_y_la_fija_solo_su_dueno()
    {
        var t = await SeedPatyAsync("[PATY] widgets");
        var otro = await SeedPatyAsync("[PATY] widgets B");
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid();
        try
        {
            await using (var db = AppDb(t))
            {
                var agente = await db.AiAgents.SingleAsync();
                db.AiAgentMcpTools.Add(new AiAgentMcpTool { AgentId = agente.Id, ConnectionCode = "copropiedades", ToolName = "pqrsd_por_estado" });
                await db.SaveChangesAsync();
            }
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest("Widget"), Ct);
            var ia = new IaPatyFalsa(WidgetPqrsd);
            var r = (await Conv(t, ia).ResponderAsync(ana, Pregunta(c.Id, "Hazme un widget de PQRSD"), "tok", Ct))!;
            Assert.Equal("Listo.", r.Texto);
            var id = r.Widget!.Id;
            Assert.Contains("pqrsd_por_estado", ia.Prompt);
            Assert.Contains("recaudo_por_mes", ia.Prompt);   // el agente no lo tiene marcado, pero Paty trae los suyos

            // Algo que no es un indicador, o un indicador que el usuario apago, no se convierte en widget.
            r = (await Conv(t, new IaPatyFalsa("[WIDGET tool=\"listar_tareas\"]{}[/WIDGET]")).ResponderAsync(ana, Pregunta(c.Id, "Recaudo"), "tok", Ct))!;
            Assert.Null(r.Widget);
            Assert.Contains("No pude armar ese widget", r.Texto);
            r = (await Conv(t, new IaPatyFalsa(WidgetPqrsd)).ResponderAsync(ana, Pregunta(c.Id, "Otro") with { ToolsApagadas = new[] { "pqrsd_por_estado" } }, "tok", Ct))!;
            Assert.Null(r.Widget);

            // "Muestralo como tabla" con el widget abierto = version 2 del mismo; el boton de vista = version 3.
            var ia2 = new IaPatyFalsa("[WIDGET tool=\"pqrsd_por_estado\" vista=\"Tabla\" titulo=\"PQRSD\" accion=\"version\" nota=\"Como tabla\"]{\"dias\":30}[/WIDGET]");
            r = (await Conv(t, ia2).ResponderAsync(ana, Pregunta(c.Id, "Como tabla") with { WidgetId = id, ToolsApagadas = Array.Empty<string>() }, "tok", Ct))!;
            Assert.Equal((id, 2), (r.Widget!.Id, r.Widget.Version));
            Assert.Contains("WIDGET ABIERTO", ia2.Prompt);
            var svc = Widgets(t, out var mcp);
            var w = (await svc.ActualizarAsync(ana, id, new ActualizarPatyWidgetRequest(Vista: PatyWidgetVista.Cifra), Ct))!;
            Assert.Equal((3, PatyWidgetVista.Cifra, 30), (w.Version, w.Config.Vista, w.Config.Parametros["dias"]));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ActualizarAsync(ana, id, new ActualizarPatyWidgetRequest(Vista: PatyWidgetVista.Barras), Ct));
            await using (var db = AppDb(t))
            {
                var fila = await db.PatyWidgets.AsNoTracking().SingleAsync();
                Assert.DoesNotContain("valor", (fila.VersionesJson + fila.ParametrosJson).ToLowerInvariant());   // consulta, nunca datos
            }

            // Fijar: es de cada usuario y sobrevive a eliminar la conversacion. Nadie mas lo ve ni lo toca.
            Assert.True((await svc.ActualizarAsync(ana, id, new ActualizarPatyWidgetRequest(Fijado: true), Ct))!.Fijado);
            foreach (var (s, quien) in new[] { (svc, beto), (Widgets(otro, out _), ana) })
            {
                Assert.Empty(await s.ListarAsync(quien, false, Ct));
                Assert.Null(await s.ActualizarAsync(quien, id, new ActualizarPatyWidgetRequest(Fijado: false), Ct));
                Assert.Null(await s.DatosAsync(quien, id, null, "tok", false, Ct));
            }
            await Conv(t).EliminarAsync(ana, c.Id, Ct);
            Assert.Equal(id, Assert.Single(await svc.ListarAsync(ana, true, Ct)).Id);
            await svc.ActualizarAsync(ana, id, new ActualizarPatyWidgetRequest(Fijado: false), Ct);
            Assert.Empty(await svc.ListarAsync(ana, false, Ct));
        }
        finally { await LimpiarWidgetsAsync(t); await LimpiarPatyAsync(t, otro); }
    }

    [Fact]
    public async Task PatyWidgets_los_datos_se_consultan_con_el_token_de_quien_mira_y_no_se_mezclan()
    {
        var t = await SeedPatyAsync("[PATY] datos");
        var ana = Guid.NewGuid();
        try
        {
            Guid id, malo;
            await using (var db = AppDb(t))
            {
                var w = new PatyWidget { UsuarioId = ana, Fijado = true };
                PatyWidgetsService.AgregarVersion(w, "PQRSD", "Primera", PatyWidgets.Validar("pqrsd_por_estado", null, null)!);
                // Fila manipulada en la BD para apuntar a una tool que escribe: no se ejecuta.
                var x = new PatyWidget { UsuarioId = ana };
                PatyWidgetsService.AgregarVersion(x, "Malo", "x", new PatyWidgetConfig("crear_tarea", "Tabla", new Dictionary<string, int>()));
                x.Tool = "pqrsd_por_estado";
                db.PatyWidgets.AddRange(w, x);
                await db.SaveChangesAsync();
                (id, malo) = (w.Id, x.Id);
            }
            var cache = new MemoryCache(new MemoryCacheOptions());
            var svc = Widgets(t, out var mcp, cache);
            // El servidor MCP falso contesta segun el token, como hace el real con el rol de cada quien.
            mcp.Metodos["CallToolAsync"] = a => Task.FromResult(JsonSerializer.Serialize((string)a![3]! == "admin"
                ? new IndicadorResultado(true, "", "numero", "Estado", "PQRSD", new[] { new IndicadorPunto("Recibida", 7) })
                : IndicadorResultado.Error("Tu rol no tiene permiso para ver las PQRSD."), new JsonSerializerOptions(JsonSerializerDefaults.Web)));

            var admin = (await svc.DatosAsync(ana, id, null, "admin", false, Ct))!;
            Assert.Equal(7, Assert.Single(admin.Datos!.Serie).Valor);
            await svc.DatosAsync(ana, id, null, "admin", false, Ct);
            Assert.Single(mcp.Llamadas);                                              // cache de 5 minutos
            await svc.DatosAsync(ana, id, null, "admin", true, Ct);
            Assert.Equal(2, mcp.Llamadas.Count);                                      // Actualizar la salta
            var auxiliar = (await svc.DatosAsync(ana, id, null, "auxiliar", false, Ct))!;   // mismo usuario, otro rol activo
            Assert.False(auxiliar.Ok);
            Assert.Null(auxiliar.Datos);
            Assert.Contains("permiso", auxiliar.Error);

            var antes = mcp.Llamadas.Count;
            Assert.False((await svc.DatosAsync(ana, malo, null, "admin", false, Ct))!.Ok);
            Assert.Equal(antes, mcp.Llamadas.Count);
            Assert.All(mcp.Llamadas, l => Assert.Equal("pqrsd_por_estado", l.Args![1]));
        }
        finally { await LimpiarWidgetsAsync(t); await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task PatyWidgets_cada_indicador_exige_el_permiso_de_su_modulo()
    {
        var t = await SeedPatyAsync("[PATY] indicadores");
        try
        {
            var tc = new TenantContext();
            tc.SetTenant(t);
            var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("persona_id", Guid.NewGuid().ToString()) }, "t")) } };
            IRolesService Rol(params string[] modulos)
            {
                var (roles, rc) = Falso<IRolesService>.Crear();
                rc.Metodos["GetRolActorAsync"] = _ => Task.FromResult<string?>("Auxiliar");
                rc.Metodos["GetPermisosEfectivosAsync"] = _ => Task.FromResult<IReadOnlyList<PermisoMatrizDto>>(modulos.Select(m => new PermisoMatrizDto(m, AccionPermiso.Ver, true, default)).ToArray());
                return roles;
            }
            var hoy = AsistenteConsultaTools.HoyColombia();
            await using var db = AppDb(t);
            db.Polizas.Add(new Poliza { TenantId = t, NumeroPoliza = "P-1", Aseguradora = "Prueba", FechaFin = hoy.AddDays(10) });
            db.PagosCuotas.AddRange(
                new PagoCuota { TenantId = t, UnidadPrivada = new UnidadPrivada { TenantId = t, Numero = "1" }, Monto = 100, Estado = EstadoPago.Confirmado, FechaPago = DateTimeOffset.UtcNow.AddMinutes(-1) },
                new PagoCuota { TenantId = t, UnidadPrivada = new UnidadPrivada { TenantId = t, Numero = "2" }, Monto = 900, Estado = EstadoPago.Pendiente, FechaPago = DateTimeOffset.UtcNow.AddMinutes(-1) });
            await db.SaveChangesAsync();

            // Sin permiso: ni una cifra.
            foreach (var r in new[]
            {
                await AsistenteIndicadoresTools.RecaudoPorMes(db, tc, Rol(), http, 6, Ct), await AsistenteIndicadoresTools.PqrsdPorEstado(db, tc, Rol(), http, 90, Ct),
                await AsistenteIndicadoresTools.TareasPorResponsable(db, tc, Rol(), http, Ct), await AsistenteIndicadoresTools.VencimientosPorPlazo(db, tc, Rol(), http, Ct),
            }) { Assert.False(r.Exito); Assert.Empty(r.Serie); Assert.Null(r.Kpi); }

            // Solo pagos confirmados, mes a mes, terminando en el mes en curso.
            var recaudo = await AsistenteIndicadoresTools.RecaudoPorMes(db, tc, Rol(ModuloCodigo.Presupuesto), http, 3, Ct);
            Assert.Equal(3, recaudo.Serie.Count);
            Assert.Equal((100m, 100m), (recaudo.Serie.Sum(p => p.Valor), recaudo.Kpi!.Valor));

            // Contratos y polizas: cada rol ve solo su parte.
            Assert.Equal(1, (await AsistenteIndicadoresTools.VencimientosPorPlazo(db, tc, Rol(ModuloCodigo.Seguros), http, Ct)).Kpi!.Valor);
            var soloContratos = await AsistenteIndicadoresTools.VencimientosPorPlazo(db, tc, Rol(ModuloCodigo.MiCopropiedad), http, Ct);
            Assert.Equal(0, soloContratos.Kpi!.Valor);
            Assert.Contains("Solo contratos", soloContratos.Nota);
        }
        finally
        {
            await using (var db = AppDb(t))
            {
                await db.PagosCuotas.ExecuteDeleteAsync();
                await db.Polizas.ExecuteDeleteAsync();
                await db.UnidadesPrivadas.ExecuteDeleteAsync();
            }
            await LimpiarPatyAsync(t);
        }
    }

    private PatyWidgetsService Widgets(Guid tenant, out Falso<IMcpGateway> mcp, IMemoryCache? cache = null)
    {
        var tc = new TenantContext();
        tc.SetTenant(tenant);
        (var proxy, mcp) = Falso<IMcpGateway>.Crear();
        return new PatyWidgetsService(AppDb(tenant), tc, proxy, cache ?? new MemoryCache(new MemoryCacheOptions()));
    }

    private async Task LimpiarWidgetsAsync(Guid t)
    {
        await using var db = AppDb(t);
        await db.PatyWidgets.ExecuteDeleteAsync();
    }
}
