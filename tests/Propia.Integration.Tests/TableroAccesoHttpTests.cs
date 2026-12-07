using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Auth;
using Propia.Application.Tareas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Plan del cliente 2b + 2a por HTTP (decisiones de Alex 2026-12-07):
/// - Un tablero de proyecto lo ven solo sus miembros y el Administrador (sin miembros: solo el Administrador).
/// - El General lo ve todo el equipo.
/// - Quien no es miembro pero es responsable de una tarea ve ESA tarea (no el tablero ni las demas).
/// - Lo no visible responde 404 por enlace directo (tablero, board, tarea, cambio de estado, lote, crear en el tablero).
/// - Quien crea un tablero queda como miembro; agregar a alguien le abre el tablero.
/// - Todo tablero nuevo (y el General) trae el campo "Contratista" tipo Directorio.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class TableroAccesoHttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public TableroAccesoHttpTests(PostgresFixture fx) => _fx = fx;

    public async Task InitializeAsync()
    {
        _factory = new Factory(_fx.OwnerConnectionString);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        // Guarda: la API debe estar en la base del contenedor, nunca en propia_dev.
        Assert.Equal(new Npgsql.NpgsqlConnectionStringBuilder(_fx.OwnerConnectionString).Port,
            new Npgsql.NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()).Port);
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private sealed class Factory : AuthFlowTests.ApiFactory
    {
        private readonly string _conn;
        public Factory(string conn) : base(conn) => _conn = conn;

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("ConnectionStrings:Propia", _conn);
            builder.UseSetting("Jobs:Enabled", "false");
        }
    }

    [Fact]
    public async Task Tableros_solo_para_miembros_General_abierto_y_responsable_ve_su_tarea()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Acceso Tableros", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var consejero = await db.RolesCopropiedad.IgnoreQueryFilters()
            .Where(r => r.TenantId == null && r.Nombre == "Consejero").Select(r => r.Id).SingleAsync();

        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Tableros");
        var (anaEmail, ana) = await CrearUsuarioAsync(um, db, "Ana", "Equipo");
        var (betoEmail, beto) = await CrearUsuarioAsync(um, db, "Beto", "Equipo");
        // Ana y Beto: Consejero con permisos de Tareas (Ver, Crear, Editar, Aprobar) para poder operar.
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{ana.Id}', 'Consejero', '{consejero}', 1, now());
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{beto.Id}', 'Consejero', '{consejero}', 1, now());
            INSERT INTO rol_permisos_tenant (id, tenant_id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at) VALUES
              ('{Guid.NewGuid()}', '{tenant.Id}', '{consejero}', '{ModuloCodigo.Tareas}', 1, true, 2, now()),
              ('{Guid.NewGuid()}', '{tenant.Id}', '{consejero}', '{ModuloCodigo.Tareas}', 2, true, 2, now()),
              ('{Guid.NewGuid()}', '{tenant.Id}', '{consejero}', '{ModuloCodigo.Tareas}', 3, true, 2, now()),
              ('{Guid.NewGuid()}', '{tenant.Id}', '{consejero}', '{ModuloCodigo.Tareas}', 5, true, 2, now());");

        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);
            var cAna = await LoginAsync(anaEmail, tenant.Id);
            var cBeto = await LoginAsync(betoEmail, tenant.Id);

            // General (lo crea el primer listado) + tablero "Obras" creado por el Administrador sin miembros.
            var general = (await Tableros(admin)).Single(t => t.EsGeneral);
            var obras = await CrearTableroAsync(admin, "Obras");
            Assert.Contains(obras.Usuarios, u => u.PersonaId == adm.Id);            // el creador queda como miembro
            Assert.Contains(obras.Campos!, c => c.Label == CampoContratista.Label && c.Tipo == TipoCampoTablero.Directorio);
            Assert.Contains(general.Campos!, c => c.Label == CampoContratista.Label && c.Tipo == TipoCampoTablero.Directorio);

            var t1 = await CrearTareaAsync(admin, "Obra 1", obras.Id, null);
            var t2 = await CrearTareaAsync(admin, "Obra 2 de Beto", obras.Id, beto.Id);
            var g1 = await CrearTareaAsync(admin, "General 1", general.Id, null);

            // Ana (no miembro): ve el General, no ve Obras ni sus tareas; todo por enlace directo da 404.
            Assert.DoesNotContain(await Tableros(cAna), t => t.Id == obras.Id);
            Assert.Contains(await Tableros(cAna), t => t.Id == general.Id);
            Assert.Equal(HttpStatusCode.NotFound, (await cAna.GetAsync($"/api/tareas/tableros/{obras.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cAna.GetAsync($"/api/tareas/tableros/{obras.Id}/board")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cAna.GetAsync($"/api/tareas/{t1}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await cAna.GetAsync($"/api/tareas/{g1}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await cAna.GetAsync($"/api/tareas/tableros/{general.Id}/board")).StatusCode);
            var listaAna = await Tareas(cAna);
            Assert.Contains(g1, listaAna);
            Assert.DoesNotContain(t1, listaAna);
            Assert.DoesNotContain(t2, listaAna);
            Assert.Equal(HttpStatusCode.NotFound, (await cAna.PostAsJsonAsync("/api/tareas/bulk/prioridad",
                new BulkCambiarPrioridadRequest(new[] { g1, t1 }, PrioridadTarea.Alta))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cAna.PostAsJsonAsync("/api/tareas",
                new CrearTareaRequest("Intrusa", null, PrioridadTarea.Normal, null, null, null, null, null, null, TableroId: obras.Id))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cAna.PutAsJsonAsync($"/api/tareas/{t1}/progreso", new ActualizarProgresoRequest(50))).StatusCode);

            // Beto (no miembro, responsable de t2): ve SOLO su tarea, no el tablero ni t1.
            Assert.DoesNotContain(await Tableros(cBeto), t => t.Id == obras.Id);
            Assert.Equal(HttpStatusCode.OK, (await cBeto.GetAsync($"/api/tareas/{t2}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cBeto.GetAsync($"/api/tareas/{t1}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await cBeto.GetAsync($"/api/tareas/tableros/{obras.Id}/board")).StatusCode);
            var listaBeto = await Tareas(cBeto);
            Assert.Contains(t2, listaBeto);
            Assert.DoesNotContain(t1, listaBeto);

            // El Administrador agrega a Ana: ahora ve Obras y sus tareas.
            Assert.True((await admin.PostAsync($"/api/tareas/tableros/{obras.Id}/usuarios/{ana.Id}", null)).IsSuccessStatusCode);
            var cAna2 = await LoginAsync(anaEmail, tenant.Id);
            Assert.Contains(await Tableros(cAna2), t => t.Id == obras.Id);
            Assert.Equal(HttpStatusCode.OK, (await cAna2.GetAsync($"/api/tareas/tableros/{obras.Id}/board")).StatusCode);
            Assert.Contains(t1, await Tareas(cAna2));

            // Ana crea su tablero: queda como miembro (lo ve) y Beto no lo ve.
            var deAna = await CrearTableroAsync(cAna2, "Proyecto de Ana");
            Assert.Contains(deAna.Usuarios, u => u.PersonaId == ana.Id);
            Assert.Contains(await Tableros(cAna2), t => t.Id == deAna.Id);
            Assert.DoesNotContain(await Tableros(cBeto), t => t.Id == deAna.Id);

            // El Administrador lo ve todo.
            var tAdm = await Tableros(admin);
            Assert.Contains(tAdm, t => t.Id == obras.Id);
            Assert.Contains(tAdm, t => t.Id == deAna.Id);
            Assert.Contains(t1, await Tareas(admin));
        }
        finally
        {
            await CleanAsync(tenant.Id, new[] { adm.Id, ana.Id, beto.Id });
        }
    }

    // =======================================================================
    private static async Task<List<TableroDto>> Tableros(HttpClient c)
        => (await c.GetFromJsonAsync<List<TableroDto>>("/api/tareas/tableros"))!;

    private static async Task<List<Guid>> Tareas(HttpClient c)
        => (await c.GetFromJsonAsync<List<TareaListaDto>>("/api/tareas?soloRaiz=false"))!.Select(t => t.Id).ToList();

    private static async Task<TableroDto> CrearTableroAsync(HttpClient c, string nombre)
    {
        var r = await c.PostAsJsonAsync("/api/tareas/tableros", new GuardarTableroRequest(nombre, null, "#6D4FE3", Array.Empty<Guid>()));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<TableroDto>())!;
    }

    private static async Task<Guid> CrearTareaAsync(HttpClient c, string titulo, Guid tableroId, Guid? asignado)
    {
        var r = await c.PostAsJsonAsync("/api/tareas",
            new CrearTareaRequest(titulo, null, PrioridadTarea.Normal, null, asignado, null, null, null, null, TableroId: tableroId));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<(string email, Persona persona)> CrearUsuarioAsync(UserManager<ApplicationUser> um, PropiaDbContext db, string nombres, string apellidos)
    {
        var persona = new Persona
        {
            TipoDocumento = TipoDocumento.CC,
            Documento = $"D{Guid.NewGuid():N}".Substring(0, 18),
            Nombres = nombres,
            Apellidos = apellidos
        };
        db.Personas.Add(persona);
        await db.SaveChangesAsync();
        var email = $"tablero-acceso-{Guid.NewGuid():N}@propia.com.co";
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, PersonaId = persona.Id, EmailConfirmed = true };
        var created = await um.CreateAsync(user, Clave);
        Assert.True(created.Succeeded, string.Join(",", created.Errors.Select(e => e.Description)));
        return (email, persona);
    }

    private async Task<HttpClient> LoginAsync(string email, Guid tenantId)
    {
        var client = _factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/connect/token", new LoginRequest(email, Clave));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        if (login.ActiveTenantId != tenantId)
        {
            var sw = await client.PostAsJsonAsync("/connect/switch-tenant", new SwitchTenantRequest(tenantId));
            Assert.Equal(HttpStatusCode.OK, sw.StatusCode);
            var switched = await sw.Content.ReadFromJsonAsync<LoginResponse>();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", switched!.AccessToken);
        }
        return client;
    }

    private static async Task SqlTenantAsync(PropiaDbContext db, Guid tenantId, string sql)
    {
        var conn = db.Database.GetDbConnection();
        var opened = conn.State != System.Data.ConnectionState.Open;
        if (opened) await conn.OpenAsync();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT set_config('app.tenant_id', '{tenantId}', false); {sql}";
            await cmd.ExecuteNonQueryAsync();
        }
        finally
        {
            if (opened) await conn.CloseAsync();
        }
    }

    // Limpieza con conexion OWNER (bypasea RLS). Borrar el tenant elimina en cascada tableros y sus hijos.
    private async Task CleanAsync(Guid tenantId, Guid[] personaIds)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        await ctx.Database.ExecuteSqlAsync($"ALTER TABLE tarea_historial DISABLE TRIGGER ALL");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_historial WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"ALTER TABLE tarea_historial ENABLE TRIGGER ALL");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_campo_valores WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_colaboradores WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tareas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_estados WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tarea_prioridades WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM rol_permisos_tenant WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM asp_net_users WHERE persona_id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM usuarios_tenant WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }
}
