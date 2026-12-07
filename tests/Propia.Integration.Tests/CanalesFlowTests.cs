using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Canales;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modulo Canales (Fase 1, canal de Tema interno): crear con integrantes del equipo, conversar, no-leidos,
/// membresia (un no-miembro no ve ni escribe), regla de privacidad (externos bloqueados en Tema), candidatos
/// solo del equipo interno de la copropiedad, y aislamiento por copropiedad (HasQueryFilter + RLS FORCE contra
/// PostgreSQL real con propia_app).
/// </summary>
[Collection(nameof(PostgresCollection))]
public partial class CanalesFlowTests
{
    private readonly PostgresFixture _fx;
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly List<Guid> _personas = new();
    private readonly List<Guid> _roles = new();

    public CanalesFlowTests(PostgresFixture fx) => _fx = fx;

    [Fact]
    public async Task Tema_crear_conversar_y_no_leidos()
    {
        var t = await SeedTenantAsync("[CNX] flujo");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rolAdm);
            var beto = await SeedUsuarioAsync(t, "Beto", rolAdm);

            var svcAna = BuildService(t, ana);
            var canal = await svcAna.CrearAsync(new CrearCanalRequest("Administracion General", TipoCanal.Tema, new[] { beto }), Ct);

            Assert.Equal(TipoCanal.Tema, canal.Tipo);
            Assert.Equal("fi-rr-comments", canal.Icono);
            Assert.Equal(2, canal.Miembros.Count);
            Assert.All(canal.Miembros, m => Assert.Equal(ClaseMiembroCanal.Interno, m.Clase));
            var hito = Assert.Single(canal.Mensajes);
            Assert.Equal(TipoMensajeCanal.Hito, hito.Tipo);
            Assert.Equal("Canal creado", hito.Texto);
            // El creador no ve su propio hito de alta como no leido; el invitado si.
            Assert.Equal(0, Assert.Single(await svcAna.ListarAsync(Ct)).NoLeidos);
            Assert.Equal(1, Assert.Single(await BuildService(t, beto).ListarAsync(Ct)).NoLeidos);

            var m1 = (await svcAna.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("  Comite el viernes 3 p.m.  "), Ct))!;
            Assert.Equal("Comite el viernes 3 p.m.", m1.Texto);
            Assert.Equal("Ana Test", m1.AutorNombre);
            Assert.Equal(CanalMensaje.HiloGeneral, m1.Hilo);

            // Ana escribio: para ella no hay no-leidos. Beto tiene el hito + el mensaje.
            Assert.Equal(0, Assert.Single(await svcAna.ListarAsync(Ct)).NoLeidos);
            var svcBeto = BuildService(t, beto);
            var deBeto = Assert.Single(await svcBeto.ListarAsync(Ct));
            Assert.Equal(2, deBeto.NoLeidos);
            Assert.Equal("Comite el viernes 3 p.m.", deBeto.Ultimo!.Texto);

            Assert.True(await svcBeto.MarcarLeidoAsync(canal.Id, Ct));
            Assert.Equal(0, Assert.Single(await svcBeto.ListarAsync(Ct)).NoLeidos);

            await svcBeto.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("Llevo el avance de cartera."), Ct);
            Assert.Equal(1, Assert.Single(await BuildService(t, ana).ListarAsync(Ct)).NoLeidos);

            // Refresco incremental: solo lo posterior a la marca.
            var todos = (await svcAna.MensajesDesdeAsync(canal.Id, null, Ct))!;
            Assert.Equal(3, todos.Count);
            var nuevos = (await svcAna.MensajesDesdeAsync(canal.Id, todos[1].CreatedAt, Ct))!;
            Assert.Equal("Llevo el avance de cartera.", Assert.Single(nuevos).Texto);

            await Assert.ThrowsAsync<InvalidOperationException>(() => svcAna.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("   "), Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Membresia_no_miembro_no_ve_ni_escribe_e_invitar_lo_agrega()
    {
        var t = await SeedTenantAsync("[CNX] membresia");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rolAdm);
            var ciro = await SeedUsuarioAsync(t, "Ciro", rolAdm);

            var canal = await BuildService(t, ana).CrearAsync(new CrearCanalRequest("Solo Ana", TipoCanal.Tema, null), Ct);
            var svcCiro = BuildService(t, ciro);
            Assert.Empty(await svcCiro.ListarAsync(Ct));
            Assert.Null(await svcCiro.ObtenerAsync(canal.Id, Ct));
            Assert.Null(await svcCiro.MensajesDesdeAsync(canal.Id, null, Ct));
            Assert.Null(await svcCiro.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("hola"), Ct));
            Assert.False(await svcCiro.MarcarLeidoAsync(canal.Id, Ct));
            Assert.Null(await svcCiro.InvitarAsync(canal.Id, new InvitarCanalRequest(new[] { ciro }), Ct));

            var miembros = (await BuildService(t, ana).InvitarAsync(canal.Id, new InvitarCanalRequest(new[] { ciro, ciro }), Ct))!;
            Assert.Equal(2, miembros.Count);
            // Invitar de nuevo no duplica.
            Assert.Equal(2, (await BuildService(t, ana).InvitarAsync(canal.Id, new InvitarCanalRequest(new[] { ciro }), Ct))!.Count);
            Assert.NotNull(await BuildService(t, ciro).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("Ya estoy"), Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Regla_de_privacidad_y_candidatos_del_equipo_interno()
    {
        var t = await SeedTenantAsync("[CNX] privacidad");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            var rolOper = await SeedRolAsync(CategoriaRol.PersonalOperativo);
            var rolRes = await SeedRolAsync(CategoriaRol.PortalResidente);
            var ana = await SeedUsuarioAsync(t, "Ana", rolAdm);
            var oscar = await SeedUsuarioAsync(t, "Oscar", rolOper);
            var rita = await SeedUsuarioAsync(t, "Rita", rolRes);
            var svc = BuildService(t, ana);

            // Candidatos: equipo interno (administrativo + operativo), nunca residentes.
            var cands = (await svc.CandidatosAsync(Ct)).Select(c => c.PersonaId).ToList();
            Assert.Contains(ana, cands);
            Assert.Contains(oscar, cands);
            Assert.DoesNotContain(rita, cands);

            // Un residente no entra como integrante interno.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.CrearAsync(new CrearCanalRequest("Con residente", TipoCanal.Tema, new[] { rita }), Ct));

            // Puente a externos en un canal de Tema: bloqueado (regla de privacidad).
            var exPuente = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.CrearAsync(new CrearCanalRequest("Tema con puente", TipoCanal.Tema, null, PuenteCanal.WhatsApp), Ct));
            Assert.Contains("privacidad", exPuente.Message);

            // Invitar un externo a un Tema: bloqueado con la explicacion.
            var canal = await svc.CrearAsync(new CrearCanalRequest("General", TipoCanal.Tema, null), Ct);
            var exInv = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.InvitarAsync(canal.Id, new InvitarCanalRequest(new[] { rita }, ClaseMiembroCanal.Residente), Ct));
            Assert.Contains("Regla de privacidad", exInv.Message);

            // Caso sin registro ancla: no se crea. Inteligente: llega en la Fase 3.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.CrearAsync(new CrearCanalRequest("Caso", TipoCanal.Caso, null), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.CrearAsync(new CrearCanalRequest("Inteligente", TipoCanal.Consulta, null), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.CrearAsync(new CrearCanalRequest("  ", TipoCanal.Tema, null), Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Aislamiento_entre_copropiedades()
    {
        var a = await SeedTenantAsync("[CNX] A");
        var b = await SeedTenantAsync("[CNX] B");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            // La misma persona (personas es global) con usuario en las dos copropiedades.
            var ana = await SeedUsuarioAsync(a, "Ana", rolAdm);
            await SeedUsuarioTenantAsync(b, ana, rolAdm);
            var beto = await SeedUsuarioAsync(b, "Beto", rolAdm);

            var canalA = await BuildService(a, ana).CrearAsync(new CrearCanalRequest("Canal de A", TipoCanal.Tema, null), Ct);
            await BuildService(a, ana).EnviarAsync(canalA.Id, new EnviarMensajeCanalRequest("secreto de A"), Ct);

            // Desde B, Ana no ve el canal de A aunque es su miembro (otra copropiedad).
            var svcB = BuildService(b, ana);
            Assert.Empty(await svcB.ListarAsync(Ct));
            Assert.Null(await svcB.ObtenerAsync(canalA.Id, Ct));
            Assert.Null(await svcB.EnviarAsync(canalA.Id, new EnviarMensajeCanalRequest("x"), Ct));

            // Un integrante de otra copropiedad no se puede invitar.
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                BuildService(a, ana).InvitarAsync(canalA.Id, new InvitarCanalRequest(new[] { beto }), Ct));

            // RLS: con propia_app fijada en B, las tablas de canales no devuelven filas de A.
            await using var dbB = AppDb(b);
            Assert.Equal(0, await dbB.Canales.IgnoreQueryFilters().CountAsync(c => c.Id == canalA.Id));
            Assert.Equal(0, await dbB.CanalMensajes.IgnoreQueryFilters().CountAsync(m => m.CanalId == canalA.Id));
            Assert.Equal(0, await dbB.CanalMiembros.IgnoreQueryFilters().CountAsync(m => m.CanalId == canalA.Id));
        }
        finally
        {
            await CleanupTenantAsync(a);
            await CleanupTenantAsync(b);
            await CleanupGlobalesAsync();
        }
    }

    // ----------------------------- infraestructura -----------------------------

    private ICanalesService BuildService(Guid tenantId, Guid personaId)
    {
        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("user_id", Guid.NewGuid().ToString()),
                    new Claim("persona_id", personaId.ToString()),
                    new Claim("tenant_id", tenantId.ToString()),
                }, "test")),
            },
        };
        return new CanalesService(AppDb(tenantId), http);
    }

    private PropiaDbContext AppDb(Guid tenantId)
    {
        var tenantCtx = new TenantContext();
        tenantCtx.SetTenant(tenantId);
        var options = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx))
            .Options;
        return new PropiaDbContext(options, tenantCtx);
    }

    private PropiaDbContext OwnerDb()
        => new(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext());

    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        await using var ctx = OwnerDb();
        var t = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    /// <summary>Rol global personalizado (no contamina el catalogo base) con la categoria pedida.</summary>
    private async Task<Guid> SeedRolAsync(CategoriaRol categoria)
    {
        await using var ctx = OwnerDb();
        var r = new Rol
        {
            Nombre = $"[CNX] {categoria} {Guid.NewGuid().ToString("N")[..6]}",
            Tipo = TipoRol.Personalizado,
            Categoria = categoria,
            EsEliminable = true,
            Activo = true,
            TenantId = null,
        };
        ctx.RolesCopropiedad.Add(r);
        await ctx.SaveChangesAsync();
        _roles.Add(r.Id);
        return r.Id;
    }

    /// <summary>Persona global + usuario activo en la copropiedad con el rol dado. Devuelve el PersonaId.</summary>
    private async Task<Guid> SeedUsuarioAsync(Guid tenantId, string nombre, Guid rolId)
    {
        Guid personaId;
        await using (var ctx = OwnerDb())
        {
            var p = new Persona { TipoDocumento = TipoDocumento.CC, Documento = "C" + Guid.NewGuid().ToString("N")[..10], Nombres = nombre, Apellidos = "Test" };
            ctx.Personas.Add(p);
            await ctx.SaveChangesAsync();
            personaId = p.Id;
        }
        _personas.Add(personaId);
        await SeedUsuarioTenantAsync(tenantId, personaId, rolId);
        return personaId;
    }

    private async Task SeedUsuarioTenantAsync(Guid tenantId, Guid personaId, Guid rolId)
    {
        await using var ctx = OwnerDb();
        ctx.UsuariosTenant.Add(new UsuarioTenant { TenantId = tenantId, PersonaId = personaId, RolId = rolId, Rol = "Equipo", Estado = EstadoUsuarioTenant.Activo });
        await ctx.SaveChangesAsync();
    }

    private async Task CleanupTenantAsync(Guid tenantId)
    {
        await using var ctx = OwnerDb();
        // Las tablas tienen RLS FORCE: el owner fija el tenant antes de borrar.
        await ctx.Database.OpenConnectionAsync();
        var tid = tenantId.ToString();
        await ctx.Database.ExecuteSqlAsync($"SELECT set_config('app.tenant_id', {tid}, false)");
        // Parametrizado (sin interpolar en el SQL); el nombre de tabla sale de una lista fija.
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM messages WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM conversations WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM plantillas_whatsapp WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM canal_mensajes WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM canal_miembros WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM canales WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM mantenimiento_intervenciones WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM equipos_activos WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_historial WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"UPDATE tareas SET padre_id = NULL WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tareas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_estados WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM whats_app_lines WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM contratos_servicio WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM usuarios_tenant WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }

    /// <summary>Personas y roles globales sembrados por la prueba (despues de limpiar todas sus copropiedades).</summary>
    private async Task CleanupGlobalesAsync()
    {
        await using var ctx = OwnerDb();
        foreach (var pid in _personas)
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = {pid}");
        foreach (var rid in _roles)
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM roles_copropiedad WHERE id = {rid}");
        _personas.Clear();
        _roles.Clear();
    }
}
