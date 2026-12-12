using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Auth;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Seguros Ola C (2026-12-09): el modulo tiene permiso propio SEGUROS (antes las escrituras pedian el rol Administrador).
/// - La migracion SegurosPermisoPropio le da al rol base Administrador las 6 acciones de SEGUROS.
/// - Un Consejero sin permisos de Seguros recibe 403 (con el mensaje del modulo) al crear, comentar y eliminar.
/// - Con Editar habilitado por la copropiedad (override) puede editar y comentar, pero sigue sin Crear ni Eliminar.
/// - El Administrador pasa por bypass (crea y elimina).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class SegurosRbacFlowTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public SegurosRbacFlowTests(PostgresFixture fx) => _fx = fx;

    public Task InitializeAsync()
    {
        _factory = new Factory(_fx.OwnerConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>
    /// AuthFlowTests.ApiFactory fija la cadena con ConfigureAppConfiguration, que con minimal hosting llega tarde
    /// (la API queda en appsettings.Development = propia_dev). UseSetting entra antes: la API usa el contenedor.
    /// </summary>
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
    public async Task Escrituras_de_Seguros_exigen_el_permiso_SEGUROS_y_el_Administrador_pasa()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        // Guarda: la API de la prueba debe estar en el contenedor, nunca en la base de desarrollo.
        Assert.Equal(new Npgsql.NpgsqlConnectionStringBuilder(_fx.OwnerConnectionString).Port,
            new Npgsql.NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()).Port);

        // 0) Semilla de la migracion: el Administrador global tiene las 6 acciones de SEGUROS habilitadas.
        var adminRolId = await db.RolesCopropiedad.IgnoreQueryFilters()
            .Where(r => r.TenantId == null && r.Nombre == "Administrador").Select(r => r.Id).SingleAsync();
        var accionesAdmin = await db.Database.SqlQuery<int>(
            $"SELECT accion AS \"Value\" FROM rol_permisos WHERE rol_id = {adminRolId} AND modulo_codigo = 'SEGUROS' AND habilitado").ToListAsync();
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, accionesAdmin.OrderBy(x => x).ToArray());

        var tenant = new Tenant { Nombre = "CP RBAC Seguros", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        // ----- Administrador (bypass): crea la poliza de trabajo -----
        var (admEmail, admPersona) = await CrearUsuarioAsync(userManager, db, "Admin", "Seguros");
        await EjecutarConTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at)
            VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{admPersona.Id}', 'Administrador', 1, now());");
        var adm = await LoginYSwitchAsync(admEmail, tenant.Id);
        var rp = await adm.PostAsJsonAsync("/api/seguros/polizas", new { aseguradora = "Aseguradora RBAC", numeroPoliza = "RB-1", fechaInicio = "2026-01-01", fechaFin = "2026-12-31" });
        Assert.Equal(HttpStatusCode.Created, rp.StatusCode);
        var polizaId = (await rp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // ----- Consejero (rol global, sin SEGUROS en el catalogo) -----
        var consejeroRolId = await db.RolesCopropiedad.IgnoreQueryFilters()
            .Where(r => r.TenantId == null && r.Nombre == "Consejero").Select(r => r.Id).SingleAsync();
        var (consEmail, consPersona) = await CrearUsuarioAsync(userManager, db, "Con", "Sejero");
        await EjecutarConTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at)
            VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{consPersona.Id}', 'Consejero', '{consejeroRolId}', 1, now());");
        var cons = await LoginYSwitchAsync(consEmail, tenant.Id);

        var p1 = await cons.GetFromJsonAsync<MisPermisosDto>("/api/mis-permisos");
        Assert.False(p1!.Puede(ModuloCodigo.Seguros, AccionPermiso.Ver));
        Assert.False(p1.Puede(ModuloCodigo.Seguros, AccionPermiso.Editar));

        var crear1 = await cons.PostAsJsonAsync("/api/seguros/polizas", new { aseguradora = "No debe crearse" });
        Assert.Equal(HttpStatusCode.Forbidden, crear1.StatusCode);
        var cuerpo = await crear1.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal(ModuloCodigo.Seguros, cuerpo!["modulo"]);
        Assert.Equal("No tienes permiso para crear en Seguros. P\u00eddele a un Administrador que lo habilite en "
            + "Configuraci\u00f3n \u203a Roles y Permisos.", cuerpo["error"]);

        var coment1 = await cons.PostAsJsonAsync($"/api/seguros/polizas/{polizaId}/comentarios", new { texto = "hola" });
        Assert.Equal(HttpStatusCode.Forbidden, coment1.StatusCode);
        var editar1 = await cons.PutAsJsonAsync($"/api/seguros/polizas/{polizaId}", new { deducible = "10%" });
        Assert.Equal(HttpStatusCode.Forbidden, editar1.StatusCode);
        var borrar1 = await cons.DeleteAsync($"/api/seguros/polizas/{polizaId}");
        Assert.Equal(HttpStatusCode.Forbidden, borrar1.StatusCode);
        // Los GET siguen abiertos al tenant.
        Assert.Equal(HttpStatusCode.OK, (await cons.GetAsync("/api/seguros/polizas")).StatusCode);

        // ----- La copropiedad le habilita Ver + Editar de Seguros al Consejero (override por tenant) -----
        await EjecutarConTenantAsync(db, tenant.Id, $@"
            INSERT INTO rol_permisos_tenant (id, tenant_id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
            VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{consejeroRolId}', '{ModuloCodigo.Seguros}', 1, true, 2, now()),
                   ('{Guid.NewGuid()}', '{tenant.Id}', '{consejeroRolId}', '{ModuloCodigo.Seguros}', 3, true, 2, now());");

        var p2 = await cons.GetFromJsonAsync<MisPermisosDto>("/api/mis-permisos");
        Assert.True(p2!.Puede(ModuloCodigo.Seguros, AccionPermiso.Editar));
        Assert.False(p2.Puede(ModuloCodigo.Seguros, AccionPermiso.Crear));

        var coment2 = await cons.PostAsJsonAsync($"/api/seguros/polizas/{polizaId}/comentarios", new { texto = "Revisar la renovaci\u00f3n" });
        Assert.Equal(HttpStatusCode.Created, coment2.StatusCode);
        var editar2 = await cons.PutAsJsonAsync($"/api/seguros/polizas/{polizaId}", new { deducible = "10%" });
        Assert.Equal(HttpStatusCode.NoContent, editar2.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cons.PostAsJsonAsync("/api/seguros/polizas", new { aseguradora = "Tampoco" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cons.DeleteAsync($"/api/seguros/polizas/{polizaId}")).StatusCode);

        // ----- Administrador: elimina (bypass) -----
        Assert.Equal(HttpStatusCode.NoContent, (await adm.DeleteAsync($"/api/seguros/polizas/{polizaId}")).StatusCode);

        await CleanAsync(tenant.Id, new[] { consPersona.Id, admPersona.Id });
    }

    private static async Task<(string email, Persona persona)> CrearUsuarioAsync(
        UserManager<ApplicationUser> userManager, PropiaDbContext db, string nombres, string apellidos)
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

        var email = $"rbac-seguros-{Guid.NewGuid():N}@propia.com.co";
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, PersonaId = persona.Id, EmailConfirmed = true };
        var created = await userManager.CreateAsync(user, "Password1234!");
        Assert.True(created.Succeeded, string.Join(",", created.Errors.Select(e => e.Description)));
        return (email, persona);
    }

    private async Task<HttpClient> LoginYSwitchAsync(string email, Guid tenantId)
    {
        var client = _factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/connect/token", new LoginRequest(email, "Password1234!"));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login!.AccessToken);

        if (login.ActiveTenantId is null)
        {
            var sw = await client.PostAsJsonAsync("/connect/switch-tenant", new SwitchTenantRequest(tenantId));
            Assert.Equal(HttpStatusCode.OK, sw.StatusCode);
            var switched = await sw.Content.ReadFromJsonAsync<LoginResponse>();
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", switched!.AccessToken);
        }
        return client;
    }

    private static async Task EjecutarConTenantAsync(PropiaDbContext db, Guid tenantId, string sql)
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

    // Limpieza con conexion OWNER (bypasea RLS): todas las tablas con tenant_id (la poliza crea expediente, etc.).
    private async Task CleanAsync(Guid tenantId, Guid[] personaIds)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        await ctx.Database.ExecuteSqlRawAsync($@"
DO $$
DECLARE r record;
BEGIN
  SET session_replication_role = replica;
  FOR r IN SELECT c.table_name FROM information_schema.columns c JOIN information_schema.tables tb
             ON tb.table_name = c.table_name AND tb.table_schema = c.table_schema
           WHERE c.table_schema = 'public' AND c.column_name = 'tenant_id' AND tb.table_type = 'BASE TABLE'
  LOOP
    EXECUTE format('DELETE FROM %I WHERE tenant_id = %L', r.table_name, '{tenantId}');
  END LOOP;
  SET session_replication_role = DEFAULT;
END $$;");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM asp_net_users WHERE persona_id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }
}
