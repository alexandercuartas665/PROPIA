using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Api.Mcp;
using Propia.Application.Asambleas;
using Propia.Application.Common;
using Propia.Application.UsuariosAccesos;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Consultas de solo lectura de Paty (2026-12-21): listar_tareas, pqrsd_por_vencer, mantenimientos_proximos,
/// polizas_por_vencer, reservas_proximas y proxima_asamblea. Filtros por fecha (hoy de Colombia), responsable
/// "yo" (asignado o colaborador), tablero, exclusion de cerrados/eliminados/terminales/cancelados, y aislamiento:
/// los datos de otra copropiedad nunca salen. La API corre con propia_app (RLS activo).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class PatyConsultaToolsTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private AuthFlowTests.ApiFactory _factory = null!;
    private readonly List<Guid> _tenants = new();
    private readonly List<Guid> _personas = new();

    public PatyConsultaToolsTests(PostgresFixture fx) => _fx = fx;

    public Task InitializeAsync()
    {
        _factory = new AuthFlowTests.ApiFactory(_fx.AppConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await using (var ctx = OwnerDb())
        {
            await ctx.Database.OpenConnectionAsync();
            await ctx.Database.ExecuteSqlRawAsync("SET session_replication_role = replica");
            var tablas = await ctx.Database.SqlQueryRaw<string>(
                "SELECT c.table_name AS \"Value\" FROM information_schema.columns c JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name WHERE c.table_schema = 'public' AND c.column_name = 'tenant_id' AND t.table_type = 'BASE TABLE'").ToListAsync();
            foreach (var tid in _tenants)
            {
                foreach (var t in tablas)
                    await ctx.Database.ExecuteSqlRawAsync("DELETE FROM \"" + t + "\" WHERE tenant_id = {0}", tid);
                await ctx.Database.ExecuteSqlRawAsync("DELETE FROM tenants WHERE id = {0}", tid);
            }
            foreach (var p in _personas)
                await ctx.Database.ExecuteSqlRawAsync("DELETE FROM personas WHERE id = {0}", p);
            await ctx.Database.ExecuteSqlRawAsync("SET session_replication_role = DEFAULT");
        }
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Consultas_de_Paty_filtran_bien_y_no_cruzan_copropiedades()
    {
        var hoy = AsistenteConsultaTools.HoyColombia();
        var a = await TenantAsync("[PATY-TOOLS] A");
        var b = await TenantAsync("[PATY-TOOLS] B");
        var yo = await PersonaAsync("Yolanda", "Admin");
        var rosa = await PersonaAsync("Rosa", "Portera");

        // ---------------- Siembra (owner, FK relajadas para ids de usuario creador).
        await using (var db = OwnerDb())
        {
            await db.Database.OpenConnectionAsync();
            await db.Database.ExecuteSqlRawAsync("SET session_replication_role = replica");
            foreach (var t in new[] { a, b })
            {
                var tab = new Tablero { TenantId = t, Nombre = "Obras" };
                var pend = new TareaEstado { TenantId = t, TableroId = tab.Id, Nombre = "Pendiente", Orden = 0 };
                var hecho = new TareaEstado { TenantId = t, TableroId = tab.Id, Nombre = "Hecho", Orden = 1, EsTerminal = true };
                db.Tableros.Add(tab);
                db.TareasEstados.AddRange(pend, hecho);
                var n = 0;
                Tarea T(string titulo, DateOnly? vence, Guid? asignado = null, bool cerrada = false, bool eliminada = false, bool terminal = false) => new()
                {
                    TenantId = t,
                    TableroId = tab.Id,
                    EstadoId = terminal ? hecho.Id : pend.Id,
                    NumeroTarea = $"T-{t.ToString()[..4]}-{++n:D3}",
                    Titulo = titulo,
                    FechaVencimiento = vence,
                    AsignadoPersonaId = asignado,
                    Cerrada = cerrada,
                    Eliminada = eliminada,
                };
                var mia = T("Vencida mia", hoy.AddDays(-3), yo);
                var deRosa = T("Hoy de Rosa", hoy, rosa);
                db.Tareas.AddRange(mia, deRosa, T("En cinco dias", hoy.AddDays(5)), T("En veinte dias", hoy.AddDays(20)), T("Sin fecha", null),
                    T("Vencida cerrada", hoy.AddDays(-1), yo, cerrada: true), T("Vencida terminada", hoy.AddDays(-1), yo, terminal: true),
                    T("Vencida eliminada", hoy.AddDays(-1), yo, eliminada: true));
                db.TareaColaboradores.Add(new TareaColaborador { TenantId = t, TareaId = deRosa.Id, PersonaId = yo });

                // PQRSD: vencida, vence manana, lejana y una cerrada vencida.
                var cat = new PqrsdCategoria { TenantId = t, Nombre = "General", Activa = true };
                db.PqrsdCategorias.Add(cat);
                PqrsdExpediente P(string rad, DateOnly vence, EstadoPqrsd estado) => new()
                {
                    TenantId = t,
                    NumeroRadicado = rad + t.ToString()[..4],
                    Tipo = TipoPqrsd.Peticion,
                    CategoriaId = cat.Id,
                    RadicadorPersonaId = rosa,
                    Descripcion = "Caso de prueba de Paty " + rad,
                    Estado = estado,
                    FechaVencimiento = vence,
                };
                db.PqrsdExpedientes.AddRange(P("PQ-VENC-", hoy.AddDays(-2), EstadoPqrsd.Recibida), P("PQ-MAN-", hoy.AddDays(1), EstadoPqrsd.EnGestion),
                    P("PQ-LEJ-", hoy.AddDays(45), EstadoPqrsd.Recibida), P("PQ-CER-", hoy.AddDays(-5), EstadoPqrsd.Cerrada));

                // Mantenimiento.
                var bomba = new EquipoActivo { TenantId = t, Nombre = "Bomba de agua" };
                var salon = new ZonaComun { TenantId = t, Nombre = "Sal\u00f3n social" };
                db.EquiposActivos.Add(bomba);
                db.ZonasComunes.Add(salon);
                db.ProgramacionTareas.AddRange(
                    new ProgramacionTarea { TenantId = t, Titulo = "Revisar bomba", Periodicidad = PeriodicidadProgramacion.Mensual, FechaProximaEjecucion = hoy.AddDays(3), ModuloOrigenCodigo = "equipo", EntidadOrigenId = bomba.Id },
                    new ProgramacionTarea { TenantId = t, Titulo = "Programacion apagada", Periodicidad = PeriodicidadProgramacion.Mensual, FechaProximaEjecucion = hoy.AddDays(2), Activa = false });
                db.MantenimientoIntervenciones.AddRange(
                    new MantenimientoIntervencion { TenantId = t, Codigo = "OT-1", Titulo = "Pintar salon", ActivoTipo = TipoActivoMantenimiento.ZonaComun, ActivoId = salon.Id, Estado = EstadoIntervencion.Programada, FechaProgramada = hoy.AddDays(-1) },
                    new MantenimientoIntervencion { TenantId = t, Codigo = "OT-2", Titulo = "Orden completada", ActivoTipo = TipoActivoMantenimiento.Equipo, ActivoId = bomba.Id, Estado = EstadoIntervencion.Completada, FechaProgramada = hoy });
                db.MantenimientoPlanes.Add(new MantenimientoPlan { TenantId = t, Nombre = "Plan lejano", ActivoTipo = TipoActivoMantenimiento.Equipo, ActivoId = bomba.Id, FechaInicio = hoy, ProximaEjecucion = hoy.AddDays(40) });

                // Seguros.
                db.Polizas.AddRange(
                    new Poliza { TenantId = t, NumeroPoliza = "POL-PRONTO", Aseguradora = "Aseguradora Prueba", FechaFin = hoy.AddDays(10) },
                    new Poliza { TenantId = t, NumeroPoliza = "POL-LEJOS", Aseguradora = "Aseguradora Prueba", FechaFin = hoy.AddDays(200) },
                    new Poliza { TenantId = t, NumeroPoliza = "POL-VIEJA", Aseguradora = "Aseguradora Prueba", FechaFin = hoy.AddDays(-200) });
                var tramite = new SiniestroEstado { TenantId = t, Nombre = "En tr\u00e1mite", Clave = "tramite" };
                var cerrado = new SiniestroEstado { TenantId = t, Nombre = "Cerrado", Clave = "cerrado" };
                db.SiniestroEstados.AddRange(tramite, cerrado);
                db.Siniestros.AddRange(
                    new Siniestro { TenantId = t, Numero = "SIN-ABIERTO", Titulo = "Filtracion", FechaOcurrencia = hoy.AddDays(-10), EstadoId = tramite.Id },
                    new Siniestro { TenantId = t, Numero = "SIN-CERRADO", Titulo = "Vidrio roto", FechaOcurrencia = hoy.AddDays(-30), EstadoId = cerrado.Id, FechaCierre = DateTimeOffset.UtcNow });

                // Reservas.
                var unidad = new UnidadPrivada { TenantId = t, Numero = "A-101" };
                db.UnidadesPrivadas.Add(unidad);
                Reserva R(string cod, int d, EstadoReserva e) => new()
                {
                    TenantId = t,
                    Codigo = cod,
                    ZonaComunId = salon.Id,
                    PersonaId = rosa,
                    UnidadPrivadaId = unidad.Id,
                    Fecha = hoy.AddDays(d),
                    HoraInicio = new TimeOnly(10, 0),
                    HoraFin = new TimeOnly(12, 0),
                    Estado = e,
                };
                db.Reservas.AddRange(R("RES-CERCA", 2, EstadoReserva.Confirmada), R("RES-PORAPROBAR", 20, EstadoReserva.PendienteAprobacion),
                    R("RES-CANCELADA", 1, EstadoReserva.CanceladaAdmin), R("RES-PASADA", -3, EstadoReserva.Confirmada));

                // Asambleas: la proxima es la ordinaria citada en 10 dias.
                db.Sesiones.AddRange(
                    new Sesion { TenantId = t, Tipo = TipoSesion.AsambleaOrdinaria, Titulo = "Asamblea ordinaria " + (t == a ? "A" : "B"), Estado = EstadoSesion.Citada, FechaSesion = DateTimeOffset.UtcNow.AddDays(10), QuorumRequeridoPct = 50m },
                    new Sesion { TenantId = t, Tipo = TipoSesion.AsambleaExtraordinaria, Titulo = "Extraordinaria despues", Estado = EstadoSesion.Borrador, FechaSesion = DateTimeOffset.UtcNow.AddDays(30) },
                    new Sesion { TenantId = t, Tipo = TipoSesion.AsambleaOrdinaria, Titulo = "Cancelada antes", Estado = EstadoSesion.Cancelada, FechaSesion = DateTimeOffset.UtcNow.AddDays(5) },
                    new Sesion { TenantId = t, Tipo = TipoSesion.Consejo, Titulo = "Consejo antes", Estado = EstadoSesion.Citada, FechaSesion = DateTimeOffset.UtcNow.AddDays(2) });
            }
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("SET session_replication_role = DEFAULT");
        }

        // ---------------- Consultas desde la copropiedad A.
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<ITenantContext>().SetTenant(a);
        var app = sp.GetRequiredService<PropiaDbContext>();
        var tc = sp.GetRequiredService<ITenantContext>();
        var http = Usuario(yo);
        var sufijoB = b.ToString()[..4];

        // Tareas.
        var vencidas = await AsistenteConsultaTools.ListarTareas(app, tc, http, "vencidas");
        Assert.True(vencidas.Exito, vencidas.Mensaje);
        Assert.Equal(new[] { "Vencida mia" }, vencidas.Items.Select(x => x.Titulo));
        Assert.Equal(-3, vencidas.Items[0].DiasParaVencer);
        Assert.Equal("Obras", vencidas.Items[0].Tablero);
        Assert.Equal(new[] { "Hoy de Rosa" }, (await AsistenteConsultaTools.ListarTareas(app, tc, http, "hoy")).Items.Select(x => x.Titulo));
        Assert.Equal(new[] { "Hoy de Rosa", "En cinco dias" }, (await AsistenteConsultaTools.ListarTareas(app, tc, http, "semana")).Items.Select(x => x.Titulo));
        var abiertas = await AsistenteConsultaTools.ListarTareas(app, tc, http);
        Assert.Equal(5, abiertas.Total);
        Assert.Equal("Sin fecha", abiertas.Items.Last().Titulo);
        Assert.Equal(new[] { "Vencida mia", "Hoy de Rosa" }, (await AsistenteConsultaTools.ListarTareas(app, tc, http, "abiertas", "yo")).Items.Select(x => x.Titulo));
        Assert.Equal(new[] { "Hoy de Rosa" }, (await AsistenteConsultaTools.ListarTareas(app, tc, http, null, "rosa")).Items.Select(x => x.Titulo));
        Assert.Equal(5, (await AsistenteConsultaTools.ListarTareas(app, tc, http, null, null, "obr")).Total);
        Assert.Equal(0, (await AsistenteConsultaTools.ListarTareas(app, tc, http, null, null, "Inexistente")).Total);
        Assert.False((await AsistenteConsultaTools.ListarTareas(app, tc, http, "manana")).Exito);
        Assert.False((await AsistenteConsultaTools.ListarTareas(app, tc, Usuario(null), null, "yo")).Exito);

        // PQRSD: vencida + manana; ni la lejana, ni la cerrada, ni las de B.
        var roles = sp.GetRequiredService<IRolesService>();
        http = Usuario(yo);   // el Usuario(null) de arriba comparte el AsyncLocal del accessor
        Assert.Contains("no tiene permiso", (await AsistenteConsultaTools.PqrsdPorVencer(sp.GetRequiredService<IPqrsdService>(), tc, app, roles, http)).Mensaje);
        await using (var db = OwnerDb())
            await db.Database.ExecuteSqlRawAsync("INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ({0}, {1}, {2}, 'Administrador', 1, now())", Guid.NewGuid(), a, yo);
        var pq = await AsistenteConsultaTools.PqrsdPorVencer(sp.GetRequiredService<IPqrsdService>(), tc, app, roles, http);
        Assert.True(pq.Exito, pq.Mensaje);
        Assert.Equal(2, pq.Total);
        Assert.StartsWith("PQ-VENC-", pq.Items[0].Radicado);
        Assert.True(pq.Items[0].DiasHabilesParaVencer < 0);
        Assert.StartsWith("PQ-MAN-", pq.Items[1].Radicado);
        Assert.DoesNotContain(pq.Items, x => x.Radicado.EndsWith(sufijoB));

        // Mantenimiento: OT atrasada + programacion de la bomba; el plan a 40 dias solo con ventana amplia.
        var mant = await AsistenteConsultaTools.MantenimientosProximos(app, tc);
        Assert.Equal(new[] { "Pintar salon", "Revisar bomba" }, mant.Items.Select(x => x.Titulo));
        Assert.Equal("Sal\u00f3n social", mant.Items[0].EquipoOZona);
        Assert.Equal(-1, mant.Items[0].Dias);
        Assert.Equal("Bomba de agua", mant.Items[1].EquipoOZona);
        Assert.Contains((await AsistenteConsultaTools.MantenimientosProximos(app, tc, 60)).Items, x => x.Titulo == "Plan lejano");

        // Seguros.
        var pol = await AsistenteConsultaTools.PolizasPorVencer(app, tc);
        Assert.Equal(new[] { "POL-PRONTO" }, pol.Polizas.Select(x => x.Numero));
        Assert.True((await AsistenteConsultaTools.PolizasPorVencer(app, tc, todas: true)).Polizas.Count > pol.Polizas.Count);
        Assert.Equal(new[] { "SIN-ABIERTO" }, pol.SiniestrosAbiertos.Select(x => x.Numero));

        // Reservas.
        var res = await AsistenteConsultaTools.ReservasProximas(app, tc);
        Assert.Equal(new[] { "RES-CERCA" }, res.Proximas.Select(x => x.Codigo));
        Assert.Equal(new[] { "RES-PORAPROBAR" }, res.PendientesDeAprobar.Select(x => x.Codigo));
        Assert.Equal("A-101", res.Proximas[0].Unidad);

        // Asamblea.
        var asm = await AsistenteConsultaTools.ProximaAsamblea(app, tc, sp.GetRequiredService<IAsambleaService>());
        Assert.True(asm.Exito, asm.Mensaje);
        Assert.Equal("Asamblea ordinaria A", asm.Asamblea?.Titulo);
        Assert.Equal("Citada", asm.Asamblea?.Estado);
        Assert.Equal(1, asm.OtrasProgramadas);
    }

    // ---------------------------------------------------------------- helpers

    private static IHttpContextAccessor Usuario(Guid? personaId) => new HttpContextAccessor
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(personaId is { } p ? new[] { new Claim("persona_id", p.ToString()) } : Array.Empty<Claim>(), "test")),
        },
    };

    private PropiaDbContext OwnerDb()
        => new(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext());

    private async Task<Guid> TenantAsync(string nombre)
    {
        await using var ctx = OwnerDb();
        var t = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        _tenants.Add(t.Id);
        return t.Id;
    }

    private async Task<Guid> PersonaAsync(string nombres, string apellidos)
    {
        await using var ctx = OwnerDb();
        var p = new Persona { TipoDocumento = TipoDocumento.CC, Documento = "PT" + Guid.NewGuid().ToString("N")[..10], Nombres = nombres, Apellidos = apellidos };
        ctx.Personas.Add(p);
        await ctx.SaveChangesAsync();
        _personas.Add(p.Id);
        return p.Id;
    }
}
