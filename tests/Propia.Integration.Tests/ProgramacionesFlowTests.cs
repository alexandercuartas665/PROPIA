using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Common;
using Propia.Application.Programaciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Programaciones;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Tests del servicio de Programaciones de tareas (cronograma de 2.11).
/// Cubre el MERGE del costo estimado en el PUT (Punto 1, correccion de ENTREGA_04):
/// editar sin enviar costo conserva el actual; enviarlo lo cambia.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class ProgramacionesFlowTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private IServiceProvider _services = null!;

    public ProgramacionesFlowTests(PostgresFixture fx) => _fx = fx;

    public Task InitializeAsync()
    {
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddSingleton<ITenantContext, TenantContext>();
        sc.AddScoped<TenantConnectionInterceptor>();
        sc.AddDbContext<PropiaDbContext>((sp, opts) =>
            opts.UseNpgsql(_fx.AppConnectionString).AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>()));
        _services = sc.BuildServiceProvider();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Actualizar_sin_costo_conserva_el_actual_con_costo_lo_cambia()
    {
        var tenantId = await SeedTenantAsync("Prog Costo");
        var (svc, _, scope) = Build(tenantId);
        using var _ = scope;
        var uid = Guid.NewGuid();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);

        var creada = await svc.CrearAsync(new CrearProgramacionRequest(
            "Rev mensual", null, PrioridadTarea.Normal, null, PeriodicidadProgramacion.Mensual,
            hoy.AddDays(1), null, null, CostoEstimado: 100000m), uid, CancellationToken.None);
        Assert.Equal(100000m, creada.CostoEstimado);

        // Editar SIN enviar costo (como hace la ficha de equipo/zona): se conserva (PUT = MERGE).
        await svc.ActualizarAsync(creada.Id, new ActualizarProgramacionRequest(
            "Rev mensual (editada)", null, PrioridadTarea.Alta, null, PeriodicidadProgramacion.Mensual,
            hoy.AddDays(2), null, true, null), CancellationToken.None);
        var tras1 = await svc.GetAsync(creada.Id, CancellationToken.None);
        Assert.Equal(100000m, tras1!.CostoEstimado);

        // Editar CON costo: se cambia.
        await svc.ActualizarAsync(creada.Id, new ActualizarProgramacionRequest(
            "Rev mensual (editada)", null, PrioridadTarea.Alta, null, PeriodicidadProgramacion.Mensual,
            hoy.AddDays(2), null, true, null, CostoEstimado: 250000m), CancellationToken.None);
        var tras2 = await svc.GetAsync(creada.Id, CancellationToken.None);
        Assert.Equal(250000m, tras2!.CostoEstimado);

        await CleanTenant(tenantId);
    }

    [Fact]
    public async Task Actualizar_conserva_tipo_cron_zona_proveedor_cuando_el_request_no_los_trae()
    {
        var tenantId = await SeedTenantAsync("Prog M-10");
        var (svc, _, scope) = Build(tenantId);
        using var _ = scope;
        var uid = Guid.NewGuid();
        var provId = Guid.NewGuid();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);

        // Regla CRON con zona y proveedor.
        var creada = await svc.CrearAsync(new CrearProgramacionRequest(
            "Aseo lunes", null, PrioridadTarea.Normal, null, PeriodicidadProgramacion.Unica,
            hoy.AddDays(1), null, null,
            Tipo: TipoProgramacion.Cron, CronExpresion: "0 8 * * 1", ZonaHoraria: "America/Bogota",
            ProveedorId: provId, ProveedorNombre: "Aseo Total SAS"), uid, CancellationToken.None);
        Assert.Equal(TipoProgramacion.Cron, creada.Tipo);
        Assert.Equal("0 8 * * 1", creada.CronExpresion);
        Assert.Equal("Aseo Total SAS", creada.ProveedorNombre);

        // Ruta SERVICIO: PUT que NO reenvia cron/zona/proveedor (Tipo se mantiene Cron): se conservan.
        await svc.ActualizarAsync(creada.Id, new ActualizarProgramacionRequest(
            "Aseo lunes (editado)", null, PrioridadTarea.Alta, null, PeriodicidadProgramacion.Unica,
            hoy.AddDays(1), null, true, null,
            Tipo: TipoProgramacion.Cron), CancellationToken.None);
        var tras1 = await svc.GetAsync(creada.Id, CancellationToken.None);
        Assert.Equal(TipoProgramacion.Cron, tras1!.Tipo);
        Assert.Equal("0 8 * * 1", tras1.CronExpresion);
        Assert.Equal("America/Bogota", tras1.ZonaHoraria);
        Assert.Equal(provId, tras1.ProveedorId);
        Assert.Equal("Aseo Total SAS", tras1.ProveedorNombre);

        // Ruta MODAL: PUT que SI reenvia una cron nueva -> cambia.
        await svc.ActualizarAsync(creada.Id, new ActualizarProgramacionRequest(
            "Aseo lunes (editado)", null, PrioridadTarea.Alta, null, PeriodicidadProgramacion.Unica,
            hoy.AddDays(1), null, true, null,
            Tipo: TipoProgramacion.Cron, CronExpresion: "0 9 * * 2", ZonaHoraria: "America/Bogota",
            ProveedorNombre: "Aseo Total SAS"), CancellationToken.None);
        var tras2 = await svc.GetAsync(creada.Id, CancellationToken.None);
        Assert.Equal("0 9 * * 2", tras2!.CronExpresion);

        await CleanTenant(tenantId);
    }

    [Fact]
    public async Task Actualizar_con_responsables_los_guarda_y_los_reemplaza()
    {
        // Manual de Mantenimiento 2026-12-13: editar una programacion y marcar un responsable daba
        // DbUpdateConcurrencyException (el hijo nuevo con Id asignado entraba como UPDATE de 0 filas).
        var tenantId = await SeedTenantAsync("Prog Responsables");
        var (svc, _, scope) = Build(tenantId);
        using var _ = scope;
        var uid = Guid.NewGuid();
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var ana = Guid.NewGuid();
        var luis = Guid.NewGuid();

        var creada = await svc.CrearAsync(new CrearProgramacionRequest(
            "Ascensor mensual", null, PrioridadTarea.Normal, null, PeriodicidadProgramacion.Mensual,
            hoy.AddDays(2), null, null), uid, CancellationToken.None);
        Assert.Empty(creada.Responsables);

        // Sin responsables -> con uno, mas detalle y anticipacion.
        await svc.ActualizarAsync(creada.Id, new ActualizarProgramacionRequest(
            "Ascensor mensual", "Frenos, cables y puertas", PrioridadTarea.Normal, null, PeriodicidadProgramacion.Mensual,
            hoy.AddDays(2), null, true, new[] { new ResponsableProgramacionDto(ana, "Ana") }, HorizonteDias: 30),
            CancellationToken.None);
        var tras1 = await svc.GetAsync(creada.Id, CancellationToken.None);
        Assert.Equal("Frenos, cables y puertas", tras1!.Descripcion);
        Assert.Equal(30, tras1.HorizonteDias);
        Assert.Equal(ana, Assert.Single(tras1.Responsables).PersonaId);

        // Reemplazar: se conserva Ana y entra Luis; luego se quitan todos.
        await svc.ActualizarAsync(creada.Id, new ActualizarProgramacionRequest(
            "Ascensor mensual", "Frenos, cables y puertas", PrioridadTarea.Normal, null, PeriodicidadProgramacion.Mensual,
            hoy.AddDays(2), null, true,
            new[] { new ResponsableProgramacionDto(ana, "Ana"), new ResponsableProgramacionDto(luis, "Luis") }, HorizonteDias: 30),
            CancellationToken.None);
        var tras2 = await svc.GetAsync(creada.Id, CancellationToken.None);
        Assert.Equal(new[] { ana, luis }.OrderBy(x => x), tras2!.Responsables.Select(r => r.PersonaId).OrderBy(x => x));

        await svc.ActualizarAsync(creada.Id, new ActualizarProgramacionRequest(
            "Ascensor mensual", "Frenos, cables y puertas", PrioridadTarea.Normal, null, PeriodicidadProgramacion.Mensual,
            hoy.AddDays(2), null, true, Array.Empty<ResponsableProgramacionDto>(), HorizonteDias: 30),
            CancellationToken.None);
        var tras3 = await svc.GetAsync(creada.Id, CancellationToken.None);
        Assert.Empty(tras3!.Responsables);

        await CleanTenant(tenantId);
    }

    [Fact]
    public async Task Listar_trae_las_visitas_abiertas_ya_creadas()
    {
        // El calendario de Mantenimiento solo proyectaba desde la proxima ejecucion: la visita que el job ya
        // habia creado (pendiente) desaparecia y no se podia registrar su ejecucion.
        var tenantId = await SeedTenantAsync("Prog Visitas");
        var (svc, db, scope) = Build(tenantId);
        using var _ = scope;
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var estado = new TareaEstado { Nombre = "Pendiente", Orden = 0 };
        db.TareasEstados.Add(estado);
        var creada = await svc.CrearAsync(new CrearProgramacionRequest(
            "Ascensor mensual", null, PrioridadTarea.Normal, null, PeriodicidadProgramacion.Mensual,
            hoy.AddDays(30), null, null), Guid.NewGuid(), CancellationToken.None);
        db.Tareas.AddRange(
            new Tarea { NumeroTarea = "T-2099-0101", Titulo = "Abierta", EstadoId = estado.Id, FechaVencimiento = hoy.AddDays(-1), ProgramacionTareaId = creada.Id },
            new Tarea { NumeroTarea = "T-2099-0102", Titulo = "Cerrada", EstadoId = estado.Id, FechaVencimiento = hoy.AddDays(-31), ProgramacionTareaId = creada.Id, Cerrada = true },
            new Tarea { NumeroTarea = "T-2099-0103", Titulo = "Eliminada", EstadoId = estado.Id, FechaVencimiento = hoy.AddDays(-61), ProgramacionTareaId = creada.Id, Eliminada = true });
        await db.SaveChangesAsync();

        var lista = await svc.ListarAsync(null, null, CancellationToken.None);
        Assert.Equal(new[] { hoy.AddDays(-1) }, Assert.Single(lista).VisitasAbiertas);

        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using (var ctx = new PropiaDbContext(opts, new TenantContext()))
        {
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM tareas WHERE tenant_id = {tenantId}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_estados WHERE tenant_id = {tenantId}");
        }
        await CleanTenant(tenantId);
    }

    private (IProgramacionTareasService svc, PropiaDbContext db, IServiceScope scope) Build(Guid tenantId)
    {
        var scope = _services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        ctx.SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        return (new ProgramacionTareasService(db), db, scope);
    }

    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        var t = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    private async Task CleanTenant(Guid tenantId)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM programacion_tarea_responsables WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM programacion_tareas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }
}
