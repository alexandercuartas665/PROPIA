using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Auth;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Ola 4 de los hallazgos de los manuales de Terceros y Residentes (2026-12-18), sobre el API completo:
/// - T24: la ficha de la empresa sube su logo (antes no habia endpoint); aislado por copropiedad.
/// - R5: agregar un residente ya no le crea un usuario por debajo, aunque el rol semilla cubra la faceta.
/// - R6: quitar a una persona de la unidad deja rastro en la bitacora de la unidad.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class TercerosResidentesOla4HttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public TercerosResidentesOla4HttpTests(PostgresFixture fx) => _fx = fx;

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

    // PNG 1x1 valido (firma real; el API valida el binario, no solo el Content-Type).
    private static readonly byte[] Png1x1 = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static MultipartFormDataContent Archivo(byte[] bytes, string contentType, string nombre)
    {
        var content = new MultipartFormDataContent();
        var sc = new ByteArrayContent(bytes);
        sc.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(sc, "file", nombre);
        return content;
    }

    [Fact]
    public async Task T24_la_ficha_de_la_empresa_sube_su_logo_y_no_desde_otra_copropiedad()
    {
        var (admin, tenant, otro, db) = await PrepararAsync("T24");
        var empresa = new Empresa { Nit = $"9{Random.Shared.Next(10000000, 99999999)}", RazonSocial = "Empresa T24 SAS" };
        var ajena = new Empresa { Nit = $"8{Random.Shared.Next(10000000, 99999999)}", RazonSocial = "Ajena T24 SAS" };
        db.Empresas.AddRange(empresa, ajena);
        await db.SaveChangesAsync();
        await VincularEmpresaAsync(db, tenant, empresa.Id);
        await VincularEmpresaAsync(db, otro, ajena.Id);

        var r = await admin.PostAsync($"/api/directorio/empresas/{empresa.Id}/logo", Archivo(Png1x1, "image/png", "logo.png"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var url = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("url").GetString();
        Assert.False(string.IsNullOrWhiteSpace(url));
        db.ChangeTracker.Clear();
        var guardada = await db.Empresas.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Id == empresa.Id);
        Assert.False(string.IsNullOrWhiteSpace(guardada.LogoUrl));

        // Un archivo que no es imagen se rechaza.
        var txt = await admin.PostAsync($"/api/directorio/empresas/{empresa.Id}/logo", Archivo("hola"u8.ToArray(), "image/png", "falso.png"));
        Assert.Equal(HttpStatusCode.BadRequest, txt.StatusCode);

        // Empresa de otra copropiedad: no existe para este admin y no se toca.
        var ra = await admin.PostAsync($"/api/directorio/empresas/{ajena.Id}/logo", Archivo(Png1x1, "image/png", "logo.png"));
        Assert.Equal(HttpStatusCode.NotFound, ra.StatusCode);
        var ajenaDb = await db.Empresas.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Id == ajena.Id);
        Assert.Null(ajenaDb.LogoUrl);
    }

    [Fact]
    public async Task R5_agregar_un_residente_no_crea_usuario_aunque_haya_rol_semilla()
    {
        var (admin, tenant, _, db) = await PrepararAsync("R5");
        // Rol semilla "Portal Residente" para Propietario y Residente (como el sandbox donde aparecio el hallazgo).
        await SqlTenantAsync(db, tenant,
            $"INSERT INTO roles_semilla_tenant (id, tenant_id, rol_id, facetas_semilla, solo_directorio, created_at) VALUES ('{Guid.NewGuid()}', '{tenant}', 'a0000000-0000-0000-0000-000000000006', '1,2', false, now());");
        var unidad = await CrearUnidadAsync(admin, "R5-101");
        var p = await CrearPersonaAsync(db, "Rosa", "Residente R5", email: $"r5-{Guid.NewGuid():N}@ejemplo.test");
        await VincularAsync(db, tenant, p.Id);

        var ra = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{unidad}/personas",
            new AgregarPersonaUnidadRequest("", "", "", null, null, RolUnidadPersona.Residente, PersonaId: p.Id));
        Assert.True(ra.IsSuccessStatusCode, await ra.Content.ReadAsStringAsync());

        Assert.True(await db.UnidadPersonas.IgnoreQueryFilters().AnyAsync(x => x.PersonaId == p.Id && x.TenantId == tenant));
        Assert.False(await db.UsuariosTenant.IgnoreQueryFilters().AnyAsync(u => u.PersonaId == p.Id && u.TenantId == tenant));
    }

    [Fact]
    public async Task R6_quitar_de_la_unidad_deja_rastro_en_la_bitacora()
    {
        var (admin, tenant, _, db) = await PrepararAsync("R6");
        var unidad = await CrearUnidadAsync(admin, "R6-202");
        var p = await CrearPersonaAsync(db, "Valeria", "Quitada R6");
        await VincularAsync(db, tenant, p.Id);
        var ra = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{unidad}/personas",
            new AgregarPersonaUnidadRequest("", "", "", null, null, RolUnidadPersona.Arrendatario, PersonaId: p.Id));
        Assert.True(ra.IsSuccessStatusCode, await ra.Content.ReadAsStringAsync());
        var upId = (await ra.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var rd = await admin.DeleteAsync($"/api/mi-copropiedad/unidades-personas/{upId}");
        Assert.True(rd.IsSuccessStatusCode, await rd.Content.ReadAsStringAsync());

        Assert.False(await db.UnidadPersonas.IgnoreQueryFilters().AnyAsync(x => x.Id == upId));
        var rastro = await db.BitacoraMiCopropiedad.IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.TenantId == tenant && b.EntidadId == unidad).Select(b => b.Descripcion).ToListAsync();
        Assert.Contains(rastro, d => d == "Arrendatario 'Valeria Quitada R6' quitado de la unidad 'R6-202'.");
    }

    private static Task VincularEmpresaAsync(PropiaDbContext db, Guid tenant, Guid empresaId)
        => SqlTenantAsync(db, tenant,
            $"INSERT INTO directorio_vinculos (id, tenant_id, entidad_tipo, entidad_id, fecha_desde, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant}', 2, '{empresaId}', current_date, 1, now());");

    /// <summary>Admin para una copropiedad ya creada (para probar el aislamiento desde el otro lado).</summary>
    private async Task<(HttpClient admin, Guid tenant, Guid otro, PropiaDbContext db)> PrepararConTenantAsync(Guid tenantId, string sufijo)
    {
        var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();
        var persona = await CrearPersonaAsync(db, "Admin", sufijo);
        var email = $"ola4-{Guid.NewGuid():N}@ejemplo.test";
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, PersonaId = persona.Id, EmailConfirmed = true };
        var created = await um.CreateAsync(user, Clave);
        Assert.True(created.Succeeded, string.Join(",", created.Errors.Select(e => e.Description)));
        await SqlTenantAsync(db, tenantId,
            $"INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenantId}', '{persona.Id}', 'Administrador', 1, now());");
        return (await LoginAsync(email, tenantId), tenantId, Guid.Empty, db);
    }

    private async Task<(HttpClient admin, Guid tenant, Guid otro, PropiaDbContext db)> PrepararAsync(string sufijo)
    {
        var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();
        var tenant = new Tenant { Nombre = $"CP Ola4 {sufijo}", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = $"CP Ola4 {sufijo} Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var persona = await CrearPersonaAsync(db, "Admin", sufijo);
        var email = $"ola4-{Guid.NewGuid():N}@ejemplo.test";
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, Email = email, PersonaId = persona.Id, EmailConfirmed = true };
        var created = await um.CreateAsync(user, Clave);
        Assert.True(created.Succeeded, string.Join(",", created.Errors.Select(e => e.Description)));
        await SqlTenantAsync(db, tenant.Id,
            $"INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{persona.Id}', 'Administrador', 1, now());");
        return (await LoginAsync(email, tenant.Id), tenant.Id, otro.Id, db);
    }

    private static async Task<Persona> CrearPersonaAsync(PropiaDbContext db, string nombres, string apellidos, string? doc = null, string? email = null, string? telefono = null)
    {
        var p = new Persona
        {
            TipoDocumento = TipoDocumento.CC,
            Documento = doc ?? $"D{Guid.NewGuid():N}"[..14],
            Nombres = nombres,
            Apellidos = apellidos,
            Email = email,
            Telefono = telefono
        };
        db.Personas.Add(p);
        await db.SaveChangesAsync();
        return p;
    }

    private static Task VincularAsync(PropiaDbContext db, Guid tenant, Guid personaId)
        => SqlTenantAsync(db, tenant,
            $"INSERT INTO directorio_vinculos (id, tenant_id, entidad_tipo, entidad_id, fecha_desde, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant}', 1, '{personaId}', current_date, 1, now());");

    private static async Task<Guid> CrearUnidadAsync(HttpClient admin, string numero)
    {
        var ru = await admin.PostAsJsonAsync("/api/mi-copropiedad/unidades",
            new CrearUnidadRequest(numero, TipoUnidad.Apartamento, 1, 1m, 50m, null, null, null, null, null));
        Assert.True(ru.IsSuccessStatusCode, await ru.Content.ReadAsStringAsync());
        return (await ru.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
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
}
