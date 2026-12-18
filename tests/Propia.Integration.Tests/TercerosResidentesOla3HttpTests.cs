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
/// Ola 3 de los hallazgos de los manuales de Terceros y Residentes (2026-12-17), sobre el API completo:
/// - T21: campos propios del Directorio con catalogo propio; el valor cuelga de la persona o la empresa,
///   tenga o no unidad. Aislado por copropiedad.
/// - T4: la busqueda del Directorio encuentra por etiqueta y por nombre completo.
/// - T1/T2: la ficha del tercero trae sus vinculos reales (unidades) y su historial; 404 desde otra copropiedad.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class TercerosResidentesOla3HttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public TercerosResidentesOla3HttpTests(PostgresFixture fx) => _fx = fx;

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
    public async Task T21_campos_propios_del_directorio_para_terceros_sin_unidad_y_empresas()
    {
        var (admin, tenant, otro, db) = await PrepararAsync("T21");

        // Contratista sin unidad y una empresa: solo estan en el directorio.
        var contratista = await CrearPersonaAsync(db, "Camilo", "Sin Unidad");
        await VincularAsync(db, tenant, contratista.Id);
        var empresa = new Empresa { Nit = $"9{Random.Shared.Next(10000000, 99999999)}", RazonSocial = "Empresa T21 SAS" };
        db.Empresas.Add(empresa);
        await db.SaveChangesAsync();
        await SqlTenantAsync(db, tenant,
            $"INSERT INTO directorio_vinculos (id, tenant_id, entidad_tipo, entidad_id, fecha_desde, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant}', 2, '{empresa.Id}', current_date, 1, now());");

        var rc = await admin.PostAsJsonAsync("/api/mi-copropiedad/directorio-campos",
            new CrearCampoDefinicionRequest("ARL vigente", TipoCampoTablero.Texto, null, null));
        Assert.Equal(HttpStatusCode.Created, rc.StatusCode);
        var def = (await rc.Content.ReadFromJsonAsync<DirectorioCampoDefinicionDto>())!;

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(
            $"/api/mi-copropiedad/directorio-campos-valores/{contratista.Id}/{def.Id}", new SetCampoValorRequest("Sura 2027"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(
            $"/api/mi-copropiedad/directorio-campos-valores/{empresa.Id}/{def.Id}", new SetCampoValorRequest("Positiva"))).StatusCode);

        var vals = await admin.GetFromJsonAsync<List<DirectorioCampoValorFlatDto>>("/api/mi-copropiedad/directorio-campos-valores");
        Assert.Contains(vals!, v => v.EntidadId == contratista.Id && v.DefinicionId == def.Id && v.Valor == "Sura 2027");
        Assert.Contains(vals!, v => v.EntidadId == empresa.Id && v.DefinicionId == def.Id && v.Valor == "Positiva");

        // La lista del Directorio entrega el registro de campos = la propia persona (antes null sin unidad).
        var personas = await admin.GetFromJsonAsync<List<JsonElement>>("/api/directorio/personas");
        var fila = personas!.Single(p => p.GetProperty("id").GetGuid() == contratista.Id);
        Assert.Equal(contratista.Id, fila.GetProperty("registroCamposId").GetGuid());

        // El catalogo es propio: Residentes no lo ve.
        var defsResidentes = await admin.GetFromJsonAsync<List<PersonaCampoDefinicionDto>>("/api/mi-copropiedad/personas-campos");
        Assert.DoesNotContain(defsResidentes!, d => d.Id == def.Id);

        // Persona de OTRA copropiedad: no se le guarda valor.
        var ajena = await CrearPersonaAsync(db, "Ajena", "T21");
        await VincularAsync(db, otro, ajena.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync(
            $"/api/mi-copropiedad/directorio-campos-valores/{ajena.Id}/{def.Id}", new SetCampoValorRequest("x"))).StatusCode);
        Assert.False(await db.DirectorioCamposValores.IgnoreQueryFilters().AnyAsync(v => v.EntidadId == ajena.Id));

        // Aislamiento: el admin de la otra copropiedad no ve el campo ni los valores.
        var (adminOtro, _, _, _) = await PrepararConTenantAsync(otro, "T21b");
        var defsOtro = await adminOtro.GetFromJsonAsync<List<DirectorioCampoDefinicionDto>>("/api/mi-copropiedad/directorio-campos");
        Assert.DoesNotContain(defsOtro!, d => d.Id == def.Id);
        var valsOtro = await adminOtro.GetFromJsonAsync<List<DirectorioCampoValorFlatDto>>("/api/mi-copropiedad/directorio-campos-valores");
        Assert.DoesNotContain(valsOtro!, v => v.DefinicionId == def.Id);

        // Eliminar la definicion borra sus valores (cascada).
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/mi-copropiedad/directorio-campos/{def.Id}")).StatusCode);
        Assert.False(await db.DirectorioCamposValores.IgnoreQueryFilters().AnyAsync(v => v.DefinicionId == def.Id));
    }

    [Fact]
    public async Task T4_la_busqueda_encuentra_por_etiqueta_y_por_nombre_completo()
    {
        var (admin, tenant, _, db) = await PrepararAsync("T4");
        var p = await CrearPersonaAsync(db, "Ricardo", "Ochoa Prueba");
        var vinculo = Guid.NewGuid();
        await SqlTenantAsync(db, tenant,
            $"INSERT INTO directorio_vinculos (id, tenant_id, entidad_tipo, entidad_id, fecha_desde, estado, created_at) VALUES ('{vinculo}', '{tenant}', 1, '{p.Id}', current_date, 1, now());" +
            $"INSERT INTO directorio_etiquetas (id, tenant_id, vinculo_id, valor, created_at) VALUES ('{Guid.NewGuid()}', '{tenant}', '{vinculo}', 'Apoderado', now());");
        var otra = await CrearPersonaAsync(db, "Otra", "Persona T4");
        await VincularAsync(db, tenant, otra.Id);

        var porEtiqueta = await admin.GetFromJsonAsync<List<JsonElement>>("/api/directorio/personas?q=apoderado");
        Assert.Contains(porEtiqueta!, x => x.GetProperty("id").GetGuid() == p.Id);
        Assert.DoesNotContain(porEtiqueta!, x => x.GetProperty("id").GetGuid() == otra.Id);

        var porNombre = await admin.GetFromJsonAsync<List<JsonElement>>("/api/directorio/personas?q=ricardo%20ochoa");
        Assert.Contains(porNombre!, x => x.GetProperty("id").GetGuid() == p.Id);
    }

    [Fact]
    public async Task T1_T2_la_ficha_trae_vinculos_e_historial_y_no_se_ve_desde_otra_copropiedad()
    {
        var (admin, tenant, otro, db) = await PrepararAsync("T1");
        var unidad = await CrearUnidadAsync(admin, "P-142");
        var p = await CrearPersonaAsync(db, "Rosa", "Vinculos T1");
        await VincularAsync(db, tenant, p.Id);
        var ra = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{unidad}/personas",
            new AgregarPersonaUnidadRequest("", "", "", null, null, RolUnidadPersona.Propietario, PersonaId: p.Id));
        Assert.True(ra.IsSuccessStatusCode, await ra.Content.ReadAsStringAsync());

        var rel = await admin.GetFromJsonAsync<JsonElement>($"/api/directorio/personas/{p.Id}/relaciones");
        var vinculos = rel.GetProperty("vinculos").EnumerateArray().ToList();
        Assert.Contains(vinculos, v => v.GetProperty("tipo").GetString() == "Unidad"
            && v.GetProperty("titulo").GetString() == "Unidad P-142"
            && v.GetProperty("url").GetString() == $"/distribucion?abrir={unidad}");
        var historial = rel.GetProperty("historial").EnumerateArray().ToList();
        Assert.Contains(historial, h => h.GetProperty("categoria").GetString() == "Unidad");
        Assert.Contains(historial, h => h.GetProperty("categoria").GetString() == "Directorio");

        // Desde otra copropiedad la persona no existe.
        var (adminOtro, _, _, _) = await PrepararConTenantAsync(otro, "T1b");
        Assert.Equal(HttpStatusCode.NotFound, (await adminOtro.GetAsync($"/api/directorio/personas/{p.Id}/relaciones")).StatusCode);
    }

    /// <summary>Admin para una copropiedad ya creada (para probar el aislamiento desde el otro lado).</summary>
    private async Task<(HttpClient admin, Guid tenant, Guid otro, PropiaDbContext db)> PrepararConTenantAsync(Guid tenantId, string sufijo)
    {
        var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();
        var persona = await CrearPersonaAsync(db, "Admin", sufijo);
        var email = $"ola3-{Guid.NewGuid():N}@ejemplo.test";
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
        var tenant = new Tenant { Nombre = $"CP Ola3 {sufijo}", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = $"CP Ola3 {sufijo} Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var persona = await CrearPersonaAsync(db, "Admin", sufijo);
        var email = $"ola3-{Guid.NewGuid():N}@ejemplo.test";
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
