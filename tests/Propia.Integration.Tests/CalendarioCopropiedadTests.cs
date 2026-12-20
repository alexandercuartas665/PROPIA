using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Calendario;
using Propia.Application.Common;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Calendario;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Calendario global de la copropiedad (/calendario, 2026-12-19). Corre con propia_app (RLS activa):
///  - junta eventos de VARIAS copropiedades del usuario (cada una leida con su tenant fijado);
///  - nunca devuelve copropiedades a las que el usuario no tiene acceso, ni las archivadas;
///  - "Solo asignados a mi" filtra por responsable; el feed iCal usa el mismo agregador.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class CalendarioCopropiedadTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private IServiceProvider _services = null!;
    private Guid _userId;
    private Guid _personaId;

    public CalendarioCopropiedadTests(PostgresFixture fx) => _fx = fx;

    public Task InitializeAsync()
    {
        _userId = Guid.NewGuid();
        _personaId = Guid.NewGuid();
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddDataProtection();
        sc.AddSingleton<ITenantContext, TenantContext>();
        var ctx = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim("user_id", _userId.ToString()),
                new Claim("persona_id", _personaId.ToString())
            }, "test"))
        };
        sc.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = ctx });
        sc.AddScoped<TenantConnectionInterceptor>();
        sc.AddDbContext<PropiaDbContext>((sp, opts) =>
            opts.UseNpgsql(_fx.AppConnectionString)
                .AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>()));
        sc.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<PropiaDbContext>();
        sc.AddScoped<ICalendarioService, CalendarioService>();
        sc.AddSingleton<Propia.Application.Notificaciones.INotificacionDispatcher, FakeNotificacionDispatcher>();
        _services = sc.BuildServiceProvider();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));

    [Fact]
    public async Task Junta_varias_copropiedades_y_no_muestra_las_ajenas_ni_archivadas()
    {
        var sufijo = Guid.NewGuid().ToString("N")[..6];
        var orgId = await SeedOrgAsync("Org Cal " + sufijo);
        var t1 = await SeedTenantAsync(orgId, "Altos del Bosque " + sufijo);
        var t2 = await SeedTenantAsync(orgId, "Villa Verde " + sufijo);
        var ajena = await SeedTenantAsync(orgId, "Ajena " + sufijo);
        var archivada = await SeedTenantAsync(orgId, "Archivada " + sufijo);
        await SeedUsuarioAsync();
        await VincularAsync(t1, archivado: false);
        await VincularAsync(t2, archivado: false);
        await VincularAsync(archivada, archivado: true);
        await SeedPolizaAsync(t1, "Aseguradora Uno " + sufijo, Hoy.AddDays(5));
        await SeedPolizaAsync(t2, "Aseguradora Dos " + sufijo, Hoy.AddDays(6));
        await SeedPolizaAsync(ajena, "Aseguradora Ajena " + sufijo, Hoy.AddDays(7));
        await SeedPolizaAsync(archivada, "Aseguradora Archivada " + sufijo, Hoy.AddDays(8));

        using var scope = _services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenant.SetTenant(t1);
        var svc = scope.ServiceProvider.GetRequiredService<ICalendarioService>();

        var cops = await svc.ListarCopropiedadesAsync(CancellationToken.None);
        Assert.Equal(new[] { t1, t2 }.OrderBy(x => x), cops.Select(c => c.TenantId).OrderBy(x => x));
        Assert.True(cops.Single(c => c.TenantId == t1).Activa);
        Assert.Equal("AB", cops.Single(c => c.TenantId == t1).Sigla);

        // Pide las 4: solo vuelven las 2 accesibles, y la de t2 llega aunque la activa sea t1 (RLS por copropiedad).
        var filtro = new FiltroCalendarioDto(Hoy, Hoy.AddDays(30), new[] { t1, t2, ajena, archivada },
            new[] { CategoriaEvento.VencimientoPoliza });
        var eventos = await svc.ListarEventosAsync(filtro, CancellationToken.None);
        Assert.Contains(eventos, e => e.TenantId == t1 && e.Titulo.Contains("Aseguradora Uno"));
        Assert.Contains(eventos, e => e.TenantId == t2 && e.Titulo.Contains("Aseguradora Dos"));
        Assert.DoesNotContain(eventos, e => e.TenantId == ajena || e.TenantId == archivada);
        Assert.All(eventos, e => Assert.Equal(CategoriaEvento.VencimientoPoliza, e.Categoria));
        Assert.All(eventos, e => Assert.False(e.PuedeMover));

        // Pedir solo la ajena: nada. Y el tenant activo queda restaurado.
        var nada = await svc.ListarEventosAsync(new FiltroCalendarioDto(Hoy, Hoy.AddDays(30), new[] { ajena }, null), CancellationToken.None);
        Assert.Empty(nada);
        Assert.Equal(t1, tenant.CurrentTenantId);

        // Archivar solo la saca del selector: si es la copropiedad activa, se sigue viendo.
        tenant.SetTenant(archivada);
        var desdeArchivada = await svc.ListarCopropiedadesAsync(CancellationToken.None);
        Assert.Contains(desdeArchivada, c => c.TenantId == archivada && c.Activa);
        Assert.DoesNotContain(desdeArchivada, c => c.TenantId == ajena);
    }

    [Fact]
    public async Task Solo_mios_filtra_mantenimientos_por_responsable()
    {
        var sufijo = Guid.NewGuid().ToString("N")[..6];
        var orgId = await SeedOrgAsync("Org Mios " + sufijo);
        var t1 = await SeedTenantAsync(orgId, "Cop Mios " + sufijo);
        await SeedUsuarioAsync();
        await VincularAsync(t1, archivado: false);
        await SeedIntervencionAsync(t1, "Mio " + sufijo, _personaId, Hoy.AddDays(2));
        await SeedIntervencionAsync(t1, "De otro " + sufijo, null, Hoy.AddDays(3));

        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(t1);
        var svc = scope.ServiceProvider.GetRequiredService<ICalendarioService>();

        var todos = await svc.ListarEventosAsync(new FiltroCalendarioDto(Hoy, Hoy.AddDays(10), new[] { t1 },
            new[] { CategoriaEvento.Mantenimiento }), CancellationToken.None);
        Assert.Equal(2, todos.Count);
        Assert.All(todos, e => Assert.True(e.PuedeMover));

        var mios = await svc.ListarEventosAsync(new FiltroCalendarioDto(Hoy, Hoy.AddDays(10), new[] { t1 },
            new[] { CategoriaEvento.Mantenimiento }, SoloMios: true), CancellationToken.None);
        var unico = Assert.Single(mios);
        Assert.Contains("Mio", unico.Titulo);
        Assert.Equal("Calendario Tester", unico.Responsable);
    }

    [Fact]
    public async Task Feed_ical_trae_las_copropiedades_del_usuario_con_sus_filtros()
    {
        var sufijo = Guid.NewGuid().ToString("N")[..6];
        var orgId = await SeedOrgAsync("Org Ical " + sufijo);
        var t1 = await SeedTenantAsync(orgId, "Cop Ical Uno " + sufijo);
        var t2 = await SeedTenantAsync(orgId, "Cop Ical Dos " + sufijo);
        await SeedUsuarioAsync();
        await VincularAsync(t1, archivado: false);
        await VincularAsync(t2, archivado: false);
        await SeedPolizaAsync(t1, "Poliza Feed Uno " + sufijo, Hoy.AddDays(4));
        await SeedPolizaAsync(t2, "Poliza Feed Dos " + sufijo, Hoy.AddDays(9));

        Guid token;
        using (var scope = _services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(t1);
            var svc = scope.ServiceProvider.GetRequiredService<ICalendarioService>();
            var cfg = await svc.GetConfigAsync(CancellationToken.None);
            await svc.ActualizarConfigAsync(new ActualizarConfigCalendarioRequest(cfg.VistaDefault, new[] { t1, t2 },
                new[] { CategoriaEvento.VencimientoPoliza }, cfg.AnticipacionAsamblea, cfg.AnticipacionTarea,
                cfg.AnticipacionMantenimiento, cfg.AnticipacionPqrsd, VistaCalendario.Semana), CancellationToken.None);
            var cfg2 = await svc.GetConfigAsync(CancellationToken.None);
            Assert.Equal(VistaCalendario.Semana, cfg2.UltimaVista);
            token = await svc.GenerarOReGenerarIcalTokenAsync(CancellationToken.None);
        }

        // El feed es anonimo: sin tenant en el contexto.
        using (var scope = _services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<ICalendarioService>();
            var ics = await svc.GenerarIcsAsync(token, CancellationToken.None);
            Assert.NotNull(ics);
            Assert.Contains("Poliza Feed Uno", ics);
            Assert.Contains("Poliza Feed Dos", ics);
            Assert.Contains("DTSTART;VALUE=DATE:", ics);
            Assert.DoesNotContain(ics.Replace("\r\n", ""), c => c == '\n');
        }
    }

    [Fact]
    public async Task Asambleas_y_eventos_propios_con_hora_de_Colombia_no_revientan()
    {
        // Npgsql rechaza DateTimeOffset con offset != 0 en timestamptz: el rango y el guardado van en UTC.
        var sufijo = Guid.NewGuid().ToString("N")[..6];
        var orgId = await SeedOrgAsync("Org Hora " + sufijo);
        var t1 = await SeedTenantAsync(orgId, "Cop Hora " + sufijo);
        await SeedUsuarioAsync();
        await VincularAsync(t1, archivado: false);
        await using (var ctx = new PropiaDbContext(Owner(), new TenantContext()))
        {
            ctx.Sesiones.Add(new Sesion
            {
                TenantId = t1,
                Titulo = "Asamblea ordinaria " + sufijo,
                Tipo = TipoSesion.AsambleaOrdinaria,
                Modalidad = ModalidadSesion.Virtual,
                Estado = EstadoSesion.Citada,
                FechaSesion = new DateTimeOffset(Hoy.AddDays(3).ToDateTime(new TimeOnly(19, 0)), TimeSpan.FromHours(-5)).ToUniversalTime()
            });
            await ctx.SaveChangesAsync();
        }

        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(t1);
        var svc = scope.ServiceProvider.GetRequiredService<ICalendarioService>();
        var col = TimeSpan.FromHours(-5);
        var ini = new DateTimeOffset(Hoy.AddDays(4).ToDateTime(new TimeOnly(9, 30)), col);
        var creado = await svc.CrearEventoInternoAsync(new CrearEventoInternoRequest(t1, "Recorrido " + sufijo, null,
            TipoEventoInterno.RecordatorioEquipo, ini, ini.AddHours(1), false, 15), CancellationToken.None);

        var eventos = await svc.ListarEventosAsync(new FiltroCalendarioDto(Hoy, Hoy.AddDays(10), new[] { t1 },
            new[] { CategoriaEvento.Asamblea, CategoriaEvento.Interno }), CancellationToken.None);
        var asamblea = Assert.Single(eventos, e => e.Categoria == CategoriaEvento.Asamblea);
        Assert.Equal("Sala virtual", asamblea.Lugar);
        var propio = Assert.Single(eventos, e => e.Categoria == CategoriaEvento.Interno);
        Assert.Equal(ini, propio.FechaInicio);
        Assert.True(propio.PuedeMover);

        // Editar con hora de Colombia tambien guarda.
        var nueva = ini.AddDays(1);
        Assert.True(await svc.ActualizarEventoInternoAsync(creado.Id, new ActualizarEventoInternoRequest("Recorrido movido " + sufijo,
            null, TipoEventoInterno.RecordatorioEquipo, nueva, nueva.AddHours(1), false, 15), CancellationToken.None));
        var leido = await svc.GetEventoInternoAsync(creado.Id, CancellationToken.None);
        Assert.Equal(nueva, leido!.FechaInicio);
    }

    // ---------------------------------------------------------------- semillas (como owner, sin RLS)

    private DbContextOptions<PropiaDbContext> Owner() =>
        new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;

    private async Task<Guid> SeedOrgAsync(string nombre)
    {
        await using var ctx = new PropiaDbContext(Owner(), new TenantContext());
        var org = new Organizacion { Nombre = nombre, Tipo = TipoOrganizacion.Administradora, Nit = $"NIT{Guid.NewGuid():N}"[..12] };
        ctx.Organizaciones.Add(org);
        await ctx.SaveChangesAsync();
        return org.Id;
    }

    private async Task<Guid> SeedTenantAsync(Guid orgId, string nombre)
    {
        await using var ctx = new PropiaDbContext(Owner(), new TenantContext());
        var t = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin, OrganizacionId = orgId };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    private async Task SeedUsuarioAsync()
    {
        await using var ctx = new PropiaDbContext(Owner(), new TenantContext());
        if (await ctx.Personas.AnyAsync(p => p.Id == _personaId)) return;
        var email = $"cal.{Guid.NewGuid():N}@example.test";
        ctx.Personas.Add(new Persona
        {
            Id = _personaId,
            TipoDocumento = TipoDocumento.CC,
            Documento = $"C{Guid.NewGuid():N}"[..18],
            Nombres = "Calendario",
            Apellidos = "Tester",
            Email = email,
            PerfilIncompleto = false
        });
        ctx.Users.Add(new ApplicationUser
        {
            Id = _userId,
            UserName = email,
            Email = email,
            NormalizedUserName = email.ToUpperInvariant(),
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            PersonaId = _personaId,
            SecurityStamp = Guid.NewGuid().ToString()
        });
        await ctx.SaveChangesAsync();
    }

    private async Task VincularAsync(Guid tenantId, bool archivado)
    {
        await using var ctx = new PropiaDbContext(Owner(), new TenantContext());
        ctx.UsuariosTenant.Add(new UsuarioTenant
        {
            TenantId = tenantId,
            PersonaId = _personaId,
            Rol = "Administrador",
            Estado = EstadoUsuarioTenant.Activo,
            Archivado = archivado
        });
        await ctx.SaveChangesAsync();
    }

    private async Task SeedPolizaAsync(Guid tenantId, string aseguradora, DateOnly fin)
    {
        await using var ctx = new PropiaDbContext(Owner(), new TenantContext());
        ctx.Polizas.Add(new Poliza { TenantId = tenantId, Aseguradora = aseguradora, NumeroPoliza = "POL-" + Guid.NewGuid().ToString("N")[..5], FechaInicio = fin.AddYears(-1), FechaFin = fin });
        await ctx.SaveChangesAsync();
    }

    private async Task SeedIntervencionAsync(Guid tenantId, string titulo, Guid? responsable, DateOnly fecha)
    {
        await using var ctx = new PropiaDbContext(Owner(), new TenantContext());
        ctx.MantenimientoIntervenciones.Add(new MantenimientoIntervencion
        {
            TenantId = tenantId,
            Codigo = "MNT-" + Guid.NewGuid().ToString("N")[..4],
            Titulo = titulo,
            Tipo = TipoIntervencionMantenimiento.Preventivo,
            ActivoTipo = TipoActivoMantenimiento.Equipo,
            ActivoId = Guid.NewGuid(),
            ResponsableInternoId = responsable,
            FechaProgramada = fecha,
            Estado = EstadoIntervencion.Programada
        });
        await ctx.SaveChangesAsync();
    }
}
