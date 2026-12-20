using System.Net;
using System.Net.Http.Json;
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
/// Escalada de privilegios en Usuarios y Roles (2026-12-20). Antes, con solo Ver en USUARIOS_ACCESOS se podia
/// invitar, cambiar roles y editar la matriz de permisos. Ahora:
/// - Ver solo consulta: invitar exige Crear, cambiar roles exige Editar.
/// - Roles y matriz de permisos (crear/editar/eliminar/activar rol, PUT permisos): solo Administrador.
/// - Dar o quitar el rol Administrador (o tocar a un Administrador): solo Administrador, aunque se tenga Editar.
/// - El Administrador pasa todo (control positivo).
/// Patron de TareasRbacFlowTests / ExportarPermisoFlowTests (API completo + Postgres efimero via HTTP).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class UsuariosRbacFlowTests : IAsyncLifetime
{
    private readonly PostgresFixture _fx;
    private AuthFlowTests.ApiFactory _factory = null!;

    public UsuariosRbacFlowTests(PostgresFixture fx) => _fx = fx;

    public Task InitializeAsync()
    {
        _factory = new AuthFlowTests.ApiFactory(_fx.OwnerConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Ver_solo_consulta_roles_y_matriz_solo_Admin_y_el_rol_Administrador_solo_lo_da_un_Admin()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        // Guarda: la API de la prueba debe estar en el contenedor, nunca en la base de desarrollo.
        Assert.Equal(new Npgsql.NpgsqlConnectionStringBuilder(_fx.OwnerConnectionString).Port,
            new Npgsql.NpgsqlConnectionStringBuilder(db.Database.GetConnectionString()).Port);

        var tenant = new Tenant { Nombre = "CP RBAC Usuarios", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        var consejeroRolId = await RolGlobalAsync(db, "Consejero");
        var adminRolId = await RolGlobalAsync(db, "Administrador");

        // ----- Consejero con SOLO Ver en Usuarios y Accesos (override de la copropiedad) -----
        var (consEmail, consPersona) = await CrearUsuarioAsync(userManager, db, "Con", "Sejero");
        var consUtId = Guid.NewGuid();
        await EjecutarConTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at)
            VALUES ('{consUtId}', '{tenant.Id}', '{consPersona.Id}', 'Consejero', '{consejeroRolId}', 1, now());");
        await HabilitarAsync(db, tenant.Id, consejeroRolId, AccionPermiso.Ver);
        var cons = await LoginYSwitchAsync(consEmail, tenant.Id);

        // Ver si deja consultar.
        Assert.Equal(HttpStatusCode.OK, (await cons.GetAsync("/api/usuarios")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cons.GetAsync("/api/roles")).StatusCode);

        // Invitar -> 403 por Crear.
        var invitar = await cons.PostAsJsonAsync("/api/usuarios/invitaciones",
            new CrearInvitacionRequest(consPersona.Id, consejeroRolId, CanalEnvioInvitacion.Email));
        await AssertDenegadoAsync(invitar, "permiso_insuficiente", AccionPermiso.Crear);

        // Cambiarse a si mismo los roles -> 403 por Editar.
        var roles1 = await cons.PutAsJsonAsync($"/api/usuarios/{consUtId}/roles",
            new ActualizarRolesUsuarioRequest(new[] { adminRolId }));
        await AssertDenegadoAsync(roles1, "permiso_insuficiente", AccionPermiso.Editar);

        // Editar la matriz de permisos (darse Editar) -> 403: solo Administrador.
        var matriz1 = await cons.PutAsJsonAsync($"/api/roles/{consejeroRolId}/permisos",
            new ActualizarPermisoRequest(ModuloCodigo.UsuariosAccesos, AccionPermiso.Editar, true, NivelDato.Copropiedad));
        await AssertDenegadoAsync(matriz1, "rol_insuficiente", null);

        // Crear un rol -> 403: solo Administrador.
        var crearRol = await cons.PostAsJsonAsync("/api/roles", new { nombre = "Rol RBAC", descripcion = "x" });
        await AssertDenegadoAsync(crearRol, "rol_insuficiente", null);

        // ----- Con Editar: cambia cargos, pero NO puede darse el rol Administrador ni tocar la matriz -----
        await HabilitarAsync(db, tenant.Id, consejeroRolId, AccionPermiso.Editar);

        var cargos = await cons.PutAsJsonAsync($"/api/usuarios/{consUtId}/cargos",
            new ActualizarCargosUsuarioRequest(new[] { "Revisor" }));
        Assert.Equal(HttpStatusCode.NoContent, cargos.StatusCode);

        var roles2 = await cons.PutAsJsonAsync($"/api/usuarios/{consUtId}/roles",
            new ActualizarRolesUsuarioRequest(new[] { consejeroRolId, adminRolId }));
        await AssertDenegadoAsync(roles2, "solo_admin_rol_admin", AccionPermiso.Editar);

        var rol2 = await cons.PutAsJsonAsync($"/api/usuarios/{consUtId}/rol", new CambiarRolUsuarioRequest(adminRolId));
        await AssertDenegadoAsync(rol2, "solo_admin_rol_admin", AccionPermiso.Editar);

        var matriz2 = await cons.PutAsJsonAsync($"/api/roles/{consejeroRolId}/permisos",
            new ActualizarPermisoRequest(ModuloCodigo.UsuariosAccesos, AccionPermiso.Eliminar, true, NivelDato.Copropiedad));
        await AssertDenegadoAsync(matriz2, "rol_insuficiente", null);

        // El Consejero sigue siendo Consejero (nada se escribio).
        var rolTrasIntento = await db.UsuariosTenant.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == consUtId).Select(u => u.Rol).SingleAsync();
        Assert.Equal("Consejero", rolTrasIntento);

        // ----- Administrador: control positivo (bypass) -----
        var (admEmail, admPersona) = await CrearUsuarioAsync(userManager, db, "Admin", "Usuarios");
        await EjecutarConTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at)
            VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{admPersona.Id}', 'Administrador', '{adminRolId}', 1, now());");
        var adm = await LoginYSwitchAsync(admEmail, tenant.Id);

        var matrizAdm = await adm.PutAsJsonAsync($"/api/roles/{consejeroRolId}/permisos",
            new ActualizarPermisoRequest(ModuloCodigo.UsuariosAccesos, AccionPermiso.Eliminar, true, NivelDato.Copropiedad));
        Assert.Equal(HttpStatusCode.NoContent, matrizAdm.StatusCode);

        var rolesAdm = await adm.PutAsJsonAsync($"/api/usuarios/{consUtId}/roles",
            new ActualizarRolesUsuarioRequest(new[] { consejeroRolId, adminRolId }));
        Assert.Equal(HttpStatusCode.NoContent, rolesAdm.StatusCode);

        // Invitar: el Admin pasa la autorizacion (puede fallar por regla de negocio, nunca 403).
        var invitarAdm = await adm.PostAsJsonAsync("/api/usuarios/invitaciones",
            new CrearInvitacionRequest(admPersona.Id, consejeroRolId, CanalEnvioInvitacion.Email));
        Assert.NotEqual(HttpStatusCode.Forbidden, invitarAdm.StatusCode);

        await CleanAsync(tenant.Id, new[] { consPersona.Id, admPersona.Id });
    }

    private static async Task AssertDenegadoAsync(HttpResponseMessage resp, string reason, AccionPermiso? accion)
    {
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        var cuerpo = await resp.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.NotNull(cuerpo);
        Assert.Equal("forbidden", cuerpo!["codigo"]);
        Assert.Equal(reason, cuerpo["reason"]);
        if (accion is { } a) Assert.Equal(a.ToString(), cuerpo["accion"]);
    }

    private static Task<Guid> RolGlobalAsync(PropiaDbContext db, string nombre)
        => db.RolesCopropiedad.IgnoreQueryFilters()
            .Where(r => r.TenantId == null && r.Nombre == nombre).Select(r => r.Id).SingleAsync();

    // Override de la copropiedad: habilita (USUARIOS_ACCESOS, accion) para el rol global.
    private static Task HabilitarAsync(PropiaDbContext db, Guid tenantId, Guid rolId, AccionPermiso accion)
        => EjecutarConTenantAsync(db, tenantId, $@"
            INSERT INTO rol_permisos_tenant (id, tenant_id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
            VALUES ('{Guid.NewGuid()}', '{tenantId}', '{rolId}', '{ModuloCodigo.UsuariosAccesos}', {(int)accion}, true, {(int)NivelDato.Copropiedad}, now());");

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

        var email = $"rbac-usuarios-{Guid.NewGuid():N}@propia.com.co";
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

    // Limpieza con conexion OWNER (bypasea RLS): todas las tablas con tenant_id (auditoria, roles del usuario,
    // cargos, overrides de permisos, invitaciones...). Mismo patron que SegurosRbacFlowTests.
    private async Task CleanAsync(Guid tenantId, Guid[] personaIds)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        // tenantId es un Guid generado por la prueba (no entrada de usuario); un bloque DO no admite parametros.
#pragma warning disable EF1002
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
#pragma warning restore EF1002
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM asp_net_users WHERE persona_id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }
}
