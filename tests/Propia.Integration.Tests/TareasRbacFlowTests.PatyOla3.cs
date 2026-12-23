using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Api.Mcp;
using Propia.Application.Catalogos;
using Propia.Application.Cierre;
using Propia.Application.Common;
using Propia.Application.Mantenimiento;
using Propia.Application.Seguros;
using Propia.Application.Siniestros;
using Propia.Application.Tareas;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>Ola 3 de Paty: editar, cerrar y reabrir tareas; programar un mantenimiento; crear una poliza y registrar un
/// siniestro. Cada una con el permiso de su pantalla, sin guardar nada en propuesta y sin ver otra copropiedad.</summary>
public partial class TareasRbacFlowTests
{
    [Fact]
    public async Task Paty_edita_tareas_y_crea_mantenimiento_poliza_y_siniestro_con_permiso_y_sin_guardar_en_propuesta()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var tenant = new Tenant { Nombre = "CP Paty Ola 3", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        var otro = new Tenant { Nombre = "CP Paty vecina", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var (_, adm) = await CrearUsuarioAsync(um, db, "Olga", "Tres");
        var (_, vig) = await CrearUsuarioAsync(um, db, "Vicente", "Turno");
        var (_, ajena) = await CrearUsuarioAsync(um, db, "Ajena", "Vecina");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, adm.Id, "Administrador");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, vig.Id, "Vigilante");
        await InsertUsuarioTenantConRLSAsync(db, otro.Id, ajena.Id, "Administrador");

        async Task<T> En<T>(Guid tenantId, Claim quien, Func<IServiceProvider, IHttpContextAccessor, Task<T>> f)
        {
            await using var s = _factory.Services.CreateAsyncScope();
            s.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId);
            return await f(s.ServiceProvider, new HttpFijo { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { quien }, "prueba")) } });
        }
        static Claim P(Guid id) => new("persona_id", id.ToString());
        var whatsapp = new Claim("sub", AgentDispatcher.DispatcherServiceUserId.ToString());
        Task<T> Adm<T>(Func<IServiceProvider, IHttpContextAccessor, Task<T>> f) => En(tenant.Id, P(adm.Id), f);
        Task<T> Db<T>(Func<PropiaDbContext, Task<T>> f) => Adm((p, _) => f(p.GetRequiredService<PropiaDbContext>()));
        static T G<T>(IServiceProvider p) where T : notnull => p.GetRequiredService<T>();
        var hoy = AsistenteConsultaTools.HoyColombia();
        var manana = hoy.AddDays(1).ToString("yyyy-MM-dd");

        // ----- Tareas -----
        var t = await Adm((p, _) => G<ITareasService>(p).CrearTareaAsync(new CrearTareaRequest("Revisar bomba s\u00f3tano", "Hace ruido.", PrioridadTarea.Alta, null, null, null, hoy.AddDays(5), null, null, null), CancellationToken.None));
        await Db(async d => { d.TareaColaboradores.Add(new TareaColaborador { TenantId = tenant.Id, TareaId = t.Id, PersonaId = vig.Id }); return await d.SaveChangesAsync(); });
        Task<ResultadoCreacionMcp> Editar(Claim quien, bool dryRun, string? tarea = null, string? titulo = null, string? vence = null, string? prioridad = null, string? resp = null, int? avance = null, Guid? cop = null)
            => En(cop ?? tenant.Id, quien, (p, h) => TareasEquipoTools.Actualizar(G<ITareasService>(p), G<PropiaDbContext>(p), G<ITenantContext>(p), G<IRolesService>(p), h, tarea ?? t.NumeroTarea, CancellationToken.None,
                titulo: titulo, vencimiento: vence, prioridad: prioridad, responsable: resp, progreso: avance, dryRun: dryRun));
        Task<TareaDetalleDto> Ver() => Adm(async (p, _) => (await G<ITareasService>(p).GetTareaAsync(t.Id, CancellationToken.None))!);

        Assert.Contains("no tiene permiso", (await Editar(P(vig.Id), false, titulo: "Otro")).Mensaje);
        Assert.Contains("solo la hace el equipo", (await Editar(whatsapp, false, titulo: "Otro")).Mensaje);
        Assert.Contains("No encontre ninguna tarea", (await Editar(P(ajena.Id), false, titulo: "Otro", cop: otro.Id)).Mensaje);
        Assert.Contains("No encontre a 'Ajena Vecina'", (await Editar(P(adm.Id), true, resp: "Ajena Vecina")).Mensaje);
        Assert.Contains("No entendi la fecha", (await Editar(P(adm.Id), true, vence: "el viernes")).Mensaje);
        Assert.Contains("No reconoci la prioridad", (await Editar(P(adm.Id), true, prioridad: "extrema")).Mensaje);
        Assert.Contains("No hay nada que cambiar", (await Editar(P(adm.Id), true, prioridad: "alta")).Mensaje);
        var prop = await Editar(P(adm.Id), true, tarea: "bomba sotano", vence: "quitar", resp: "yo", avance: 40);
        Assert.True(prop.Exito, prop.Mensaje);
        Assert.Contains("le avisa a Olga Tres", prop.Mensaje);
        var sinCambio = await Ver();
        Assert.Equal((hoy.AddDays(5), (Guid?)null, 0), (sinCambio.FechaVencimiento!.Value, sinCambio.AsignadoPersonaId, sinCambio.Progreso));

        var hecha = await Editar(P(adm.Id), false, tarea: "bomba sotano", vence: "quitar", prioridad: "media", resp: "yo", avance: 40);
        Assert.True(hecha.Exito, hecha.Mensaje);
        var v = await Ver();
        Assert.Equal((null, adm.Id, 40, PrioridadTarea.Normal), (v.FechaVencimiento, v.AsignadoPersonaId!.Value, v.Progreso, v.Prioridad));
        Assert.Equal(("Revisar bomba s\u00f3tano", "Hace ruido."), (v.Titulo, v.Descripcion));   // lo no pedido se conserva
        Assert.Single(v.Colaboradores);

        Task<ResultadoCreacionMcp> Mover(Claim quien, string estado, string? motivo, bool dryRun) => En(tenant.Id, quien, (p, h) => TareasEquipoTools.CambiarEstado(G<ITareasService>(p), G<IMotivosCierreService>(p), G<PropiaDbContext>(p),
            G<ITenantContext>(p), G<IRolesService>(p), h, t.NumeroTarea, estado, CancellationToken.None, motivo, dryRun));
        Assert.Contains("no tiene permiso", (await Mover(P(vig.Id), "Completada", "Resuelta satisfactoriamente", false)).Mensaje);
        var etapa = await Mover(P(adm.Id), "volando", null, true);
        Assert.Contains("Etapas finales", etapa.Mensaje);
        Assert.Contains("falta el motivo de cierre", (await Mover(P(adm.Id), "Completada", null, false)).Mensaje);
        Assert.True((await Mover(P(adm.Id), "Completada", "resuelta", true)).Exito);
        Assert.False((await Ver()).Estado.EsTerminal);
        var cerrada = await Mover(P(adm.Id), "Completada", "resuelta", false);
        Assert.True(cerrada.Exito, cerrada.Mensaje);
        v = await Ver();
        Assert.True(v.Estado.EsTerminal);
        Assert.Equal(100, v.Progreso);
        Assert.Contains("esta cerrada", (await Editar(P(adm.Id), true, titulo: "Otro")).Mensaje);
        Assert.Contains("vuelve a 0%", (await Mover(P(adm.Id), "pendiente", null, true)).Mensaje);
        var reabierta = await Mover(P(adm.Id), "pendiente", null, false);
        Assert.True(reabierta.Exito, reabierta.Mensaje);
        v = await Ver();
        Assert.Equal((false, null), (v.Estado.EsTerminal, v.FechaCompletada));

        // ----- Mantenimiento: dos ascensores iguales se distinguen por su ubicacion -----
        await Db(async d =>
        {
            d.EquiposActivos.AddRange(new EquipoActivo { TenantId = tenant.Id, Nombre = "Ascensor", Ubicacion = "Torre 1" }, new EquipoActivo { TenantId = tenant.Id, Nombre = "Ascensor", Ubicacion = "Torre 2" });
            d.ZonasComunes.Add(new ZonaComun { TenantId = tenant.Id, Nombre = "Sal\u00f3n social" });
            return await d.SaveChangesAsync();
        });
        Task<ResultadoCreacionMcp> Mant(Claim quien, string activo, string fecha, bool dryRun, string? resp = null) => En(tenant.Id, quien, (p, h) => MantenimientoSegurosEquipoTools.CrearMantenimiento(G<IMantenimientoService>(p), G<PropiaDbContext>(p),
            G<ITenantContext>(p), G<IRolesService>(p), h, activo, "Revisi\u00f3n general", fecha, CancellationToken.None, responsable: resp, dryRun: dryRun));
        Assert.Contains("no tiene permiso", (await Mant(P(vig.Id), "salon social", manana, false)).Mensaje);
        Assert.Contains("solo la hace el equipo", (await Mant(whatsapp, "salon social", manana, false)).Mensaje);
        Assert.Contains("Hay varios", (await Mant(P(adm.Id), "ascensor", manana, true)).Mensaje);
        Assert.Contains("No encontre un equipo", (await Mant(P(adm.Id), "helipuerto", manana, true)).Mensaje);
        Assert.Contains("ya paso", (await Mant(P(adm.Id), "salon social", hoy.AddDays(-1).ToString("yyyy-MM-dd"), true)).Mensaje);
        Assert.Contains("DILE al usuario", (await Mant(P(adm.Id), "ascensor torre 2", manana, true)).Mensaje);
        Assert.Equal(0, await Db(d => d.MantenimientoIntervenciones.CountAsync()));
        var mant = await Mant(P(adm.Id), "ascensor torre 2", manana, false, "yo");
        Assert.True(mant.Exito, mant.Mensaje);
        var inter = await Db(d => d.MantenimientoIntervenciones.AsNoTracking().SingleAsync());
        Assert.Equal((hoy.AddDays(1), adm.Id), (inter.FechaProgramada!.Value, inter.ResponsableInternoId!.Value));
        Assert.Equal("Torre 2", await Db(d => d.EquiposActivos.Where(e => e.Id == inter.ActivoId).Select(e => e.Ubicacion).SingleAsync()));
        Assert.NotNull(inter.TareaId);

        // ----- Poliza: en Seguros, validada por el modulo -----
        Task<ResultadoCreacionMcp> Pol(Claim quien, string numero, string? fin, bool dryRun) => En(tenant.Id, quien, (p, h) => MantenimientoSegurosEquipoTools.CrearPoliza(G<ISegurosService>(p), G<PropiaDbContext>(p),
            G<ITenantContext>(p), G<IRolesService>(p), h, "Seguros La Prueba", "2026-01-01", CancellationToken.None, fin: fin, numero: numero, prima: 1500000m, dryRun: dryRun));
        Assert.Contains("no tiene permiso", (await Pol(P(vig.Id), "PZ-1", "2026-12-31", false)).Mensaje);
        Assert.Contains("no puede ser anterior", (await Pol(P(adm.Id), "PZ-1", "2025-12-31", true)).Mensaje);
        Assert.Contains("demasiado largo", (await Pol(P(adm.Id), new string('9', 90), "2026-12-31", true)).Mensaje);
        Assert.Contains("no puede avisar el vencimiento", (await Pol(P(adm.Id), "PZ-1", null, true)).Mensaje);
        Assert.Equal(0, await Db(d => d.Polizas.CountAsync()));
        var pol = await Pol(P(adm.Id), "PZ-1", "2026-12-31", false);
        Assert.True(pol.Exito, pol.Mensaje);
        Assert.Contains("Ya existe una p\u00f3liza", (await Pol(P(adm.Id), "PZ-1", "2026-12-31", true)).Mensaje);

        // ----- Siniestro: enlazado a su poliza y solo si estaba vigente -----
        Task<ResultadoCreacionMcp> Sin(Claim quien, string fecha, string? poliza, bool dryRun) => En(tenant.Id, quien, (p, h) => MantenimientoSegurosEquipoTools.RegistrarSiniestro(G<ISiniestrosService>(p), G<IOpcionesEfectivas>(p), G<PropiaDbContext>(p),
            G<ITenantContext>(p), G<IRolesService>(p), h, "Vidrio roto", fecha, CancellationToken.None, afectado: "salon social", poliza: poliza, montoEstimado: 800000m, dryRun: dryRun));
        Assert.Contains("no tiene permiso", (await Sin(P(vig.Id), "2026-06-10", "PZ-1", false)).Mensaje);
        Assert.Contains("fuera de la vigencia", (await Sin(P(adm.Id), "2025-06-10", "pz1", true)).Mensaje);
        Assert.Contains("No encontre la poliza", (await Sin(P(adm.Id), "2026-06-10", "ZZZ", true)).Mensaje);
        Assert.Contains("Vigentes ese dia: PZ-1", (await Sin(P(adm.Id), "2026-06-10", null, true)).Mensaje);
        Assert.Equal(0, await Db(d => d.Siniestros.CountAsync()));
        var sin = await Sin(P(adm.Id), "2026-06-10", "la prueba", false);
        Assert.True(sin.Exito, sin.Mensaje);
        var s = await Db(d => d.Siniestros.AsNoTracking().SingleAsync());
        Assert.Equal((await Db(d => d.Polizas.Select(x => x.Id).SingleAsync()), ElementoSiniestro.Zona, 800000m), (s.PolizaId!.Value, s.ElementoTipo, s.MontoEstimado!.Value));

        // Limpieza (contenedor de pruebas).
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using (var ctx = new PropiaDbContext(opts, new TenantContext()))
        {
            await ctx.Database.ExecuteSqlAsync($"ALTER TABLE mantenimiento_bitacora DISABLE TRIGGER ALL");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM mantenimiento_bitacora WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"ALTER TABLE mantenimiento_bitacora ENABLE TRIGGER ALL");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM mantenimiento_intervenciones WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM siniestros WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM siniestro_estados WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM polizas WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM equipos_activos WHERE tenant_id = {tenant.Id}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM zonas_comunes WHERE tenant_id = {tenant.Id}");
        }
        await CleanAsync(otro.Id, new[] { ajena.Id });
        await CleanAsync(tenant.Id, new[] { adm.Id, vig.Id });
    }
}
