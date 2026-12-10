using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Auth;
using Propia.Application.Directorio;
using Propia.Application.Documentos;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modo Plano Ola 2 (2026-12-10): Unidades, Residentes, Terceros y Usuarios tienen expediente PROPIO en Documentos.
/// - Cada modulo lleva el suyo aunque sea la misma persona (decision de Alex): residente y tercero = 2 expedientes, y en
///   los dos se refleja el adjunto de la persona.
/// - Persona y empresa son globales: sin vinculo con la copropiedad (o sin usuario, en Usuarios) es 404.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class ExpedientePlanoOla2HttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public ExpedientePlanoOla2HttpTests(PostgresFixture fx) => _fx = fx;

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
    public async Task Unidad_residente_tercero_y_usuario_tienen_cada_uno_su_expediente()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Expediente Plano 2", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = "CP Expediente Plano 2 Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "PlanoDos");
        var (otroEmail, otroAdm) = await CrearUsuarioAsync(um, db, "Admin", "Otro");
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());");
        var (resEmail, res) = await CrearUsuarioAsync(um, db, "Rosa", "Residente");
        var (conEmail, con) = await CrearUsuarioAsync(um, db, "Carlos", "Consejero");
        var roles = await db.RolesCopropiedad.IgnoreQueryFilters().Where(r => r.TenantId == null).Select(r => new { r.Id, r.Nombre }).ToListAsync();
        var rolResidente = roles.Single(r => r.Nombre == "Portal Residente").Id;
        var rolConsejero = roles.Single(r => r.Nombre == "Consejero").Id;
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{res.Id}', 'Portal Residente', '{rolResidente}', 1, now());
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{con.Id}', 'Consejero', '{rolConsejero}', 1, now());");
        await SqlTenantAsync(db, otro.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{otro.Id}', '{otroAdm.Id}', 'Administrador', 1, now());");

        Guid personaId = default, empresaId = default;
        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);

            // ---- Unidad
            var ru = await admin.PostAsJsonAsync("/api/mi-copropiedad/unidades",
                new CrearUnidadRequest("1-0101", TipoUnidad.Apartamento, 1, 1m, 50m, null, null, null, null, null));
            Assert.True(ru.IsSuccessStatusCode, await ru.Content.ReadAsStringAsync());
            var unidadId = (await ru.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await SubirAsync(admin, $"/api/mi-copropiedad/unidades/{unidadId}/documentos", "escritura.txt");
            var urlU = $"/api/mi-copropiedad/unidades/{unidadId}/expediente-documentos";
            var expU = await VerificarAsync(admin, urlU, ExpedienteReglas.SistemaUnidad, ExpedienteReglas.OrigenUnidad, unidadId, "escritura.txt");
            Assert.Contains("1-0101", expU.Nombre);

            // ---- Persona del Directorio: residente y tercero, DOS expedientes con el mismo adjunto
            var rp = await admin.PostAsJsonAsync("/api/directorio/personas", new CrearPersonaRequest(TipoDocumento.CC,
                $"P{Guid.NewGuid():N}"[..16], "Laura", "Perez", null, null, null, null));
            Assert.True(rp.IsSuccessStatusCode, await rp.Content.ReadAsStringAsync());
            personaId = (await rp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await admin.PostAsync($"/api/directorio/personas/{personaId}/vincular", null);
            await SubirAsync(admin, $"/api/directorio/adjuntos/Persona/{personaId}", "cedula.txt");
            var urlR = $"/api/directorio/residentes/{personaId}/expediente-documentos";
            var urlT = $"/api/directorio/terceros/{personaId}/expediente-documentos";
            var expR = await VerificarAsync(admin, urlR, ExpedienteReglas.SistemaResidente, ExpedienteReglas.OrigenResidente, personaId, "cedula.txt");
            var expT = await VerificarAsync(admin, urlT, ExpedienteReglas.SistemaTercero, ExpedienteReglas.OrigenTercero, personaId, "cedula.txt");
            Assert.Contains("Laura Perez", expR.Nombre);
            Assert.Null(expR.Codigo);   // el documento de identidad no se publica en el arbol

            // ---- Empresa: tercero
            var rm = await admin.PostAsJsonAsync("/api/directorio/empresas", new CrearEmpresaRequest(
                $"9{Random.Shared.Next(10000000, 99999999)}", null, "Aseo Total SAS", null, null, null, null, null, null, null, null));
            Assert.True(rm.IsSuccessStatusCode, await rm.Content.ReadAsStringAsync());
            empresaId = (await rm.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await admin.PostAsync($"/api/directorio/empresas/{empresaId}/vincular", null);
            await SubirAsync(admin, $"/api/directorio/adjuntos/Empresa/{empresaId}", "rut.txt");
            var expM = await VerificarAsync(admin, $"/api/directorio/terceros/{empresaId}/expediente-documentos",
                ExpedienteReglas.SistemaTercero, ExpedienteReglas.OrigenTercero, empresaId, "rut.txt");
            Assert.Contains("Aseo Total", expM.Nombre);

            // ---- Usuario de la copropiedad
            await SubirAsync(admin, $"/api/directorio/adjuntos/Persona/{adm.Id}", "contrato.txt");
            var urlS = $"/api/usuarios/por-persona/{adm.Id}/expediente-documentos";
            var expS = await VerificarAsync(admin, urlS, ExpedienteReglas.SistemaUsuario, ExpedienteReglas.OrigenUsuario, adm.Id, "contrato.txt");

            Assert.Equal(5, new[] { expU.FolderId, expR.FolderId, expT.FolderId, expM.FolderId, expS.FolderId }.Distinct().Count());

            // Cuenta EXTERNA (Portal Residente) de la misma copropiedad: los expedientes con datos personales son del
            // equipo. No los ve en el arbol ni puede abrir la carpeta o su archivo.
            var residente = await LoginAsync(resEmail, tenant.Id);
            Assert.Equal(HttpStatusCode.OK, (await residente.GetAsync("/api/folders/arbol")).StatusCode);
            var textos = string.Concat(await residente.GetStringAsync("/api/folders/arbol"),
                await residente.GetStringAsync("/api/folders/archivo-central"), await residente.GetStringAsync("/api/folders/lista"),
                await residente.GetStringAsync("/api/folders/tarjetas"));
            foreach (var exp in new[] { expU, expR, expT, expM, expS })
            {
                Assert.DoesNotContain(exp.FolderId.ToString(), textos);
                Assert.Equal(HttpStatusCode.NotFound, (await residente.GetAsync($"/api/folders/{exp.FolderId}")).StatusCode);
                var sub = exp.Subcarpetas.Single().Id;
                Assert.Equal(HttpStatusCode.NotFound, (await residente.GetAsync($"/api/folders/{sub}/plano")).StatusCode);
                var doc = (await DocsDe(admin, sub)).Single();
                Assert.Equal(HttpStatusCode.NotFound, (await residente.GetAsync($"/api/folders/documentos/{doc.Id}/descargar")).StatusCode);
            }
            Assert.DoesNotContain("cedula.txt", textos);
            Assert.Contains(expR.FolderId.ToString(), await admin.GetStringAsync("/api/folders/arbol"));
            // El equipo interno que no es Administrador (Consejero) si los ve.
            var consejero = await LoginAsync(conEmail, tenant.Id);
            Assert.Contains(expR.FolderId.ToString(), await consejero.GetStringAsync("/api/folders/arbol"));

            // Alguien del Directorio que NO es usuario no tiene expediente de usuario.
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/usuarios/por-persona/{personaId}/expediente-documentos")).StatusCode);

            // ---- Otra copropiedad: ninguno existe para ella (persona y empresa son globales: exige el vinculo).
            var ajeno = await LoginAsync(otroEmail, otro.Id);
            foreach (var url in new[] { urlU, urlR, urlT, urlS, $"/api/directorio/terceros/{empresaId}/expediente-documentos" })
                Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync(url)).StatusCode);
        }
        finally
        {
            await CleanAsync(new[] { tenant.Id, otro.Id }, new[] { adm.Id, otroAdm.Id, res.Id, con.Id, personaId }, empresaId);
        }
    }

    private static async Task SubirAsync(HttpClient c, string url, string nombre)
    {
        var content = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(Encoding.UTF8.GetBytes("contenido de prueba " + nombre));
        bytes.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        content.Add(bytes, "file", nombre);
        var r = await c.PostAsync(url, content);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    /// <summary>Expediente con su sistema/origen y el documento subido UNA vez (tambien al pedirlo de nuevo).</summary>
    private static async Task<ExpedienteDto> VerificarAsync(HttpClient c, string url, string sistema, string origen, Guid id, string archivo)
    {
        var exp = await Expediente(c, url);
        Assert.Equal(sistema, exp.Sistema);
        Assert.Equal(origen, exp.OrigenTipo);
        Assert.Equal(id, exp.OrigenId);
        // El contador de la tarjeta incluye la raiz (Siniestros no tiene subcarpetas).
        Assert.Equal(1, exp.TotalCargados);
        var carpeta = exp.Subcarpetas.FirstOrDefault()?.Id ?? exp.FolderId;
        // El archivo nace con acceso Interna (datos personales): la plantilla del modulo trae su subcarpeta.
        Assert.Equal(RolVistaFolder.Interna, Assert.Single(exp.Subcarpetas).RolVista);
        var doc = Assert.Single(await DocsDe(c, carpeta));
        Assert.Equal(archivo, doc.ArchivoNombre);
        Assert.True(doc.ArchivoTamano > 0);
        // Idempotente: pedirlo otra vez no duplica.
        await Expediente(c, url);
        Assert.Single(await DocsDe(c, carpeta));
        return exp;
    }

    // ---------------------------------------------------------------- helpers

    private static async Task<ExpedienteDto> Expediente(HttpClient c, string url)
    {
        var r = await c.GetAsync(url);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<ExpedienteDto>())!;
    }

    private static async Task<List<FolderDocumentoDto>> DocsDe(HttpClient c, Guid folderId)
        => (await c.GetFromJsonAsync<FolderDetalleDto>($"/api/folders/{folderId}"))!.Documentos.ToList();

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
        var email = $"plano2-{Guid.NewGuid():N}@propia.com.co";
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

    // Limpieza con conexion OWNER (bypasea RLS). Las tablas de PQRSD/Tareas se borran por tenant_id dinamicamente.
    private async Task CleanAsync(Guid[] tenantIds, Guid[] personaIds, Guid empresaId)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        foreach (var t in tenantIds)
        {
            await ctx.Database.ExecuteSqlRawAsync($@"
DO $$
DECLARE r record; i int;
BEGIN
  SET session_replication_role = replica;
  FOR r IN SELECT c.table_name FROM information_schema.columns c JOIN information_schema.tables tb
             ON tb.table_name = c.table_name AND tb.table_schema = c.table_schema
           WHERE c.table_schema = 'public' AND c.column_name = 'tenant_id' AND tb.table_type = 'BASE TABLE'
  LOOP
    EXECUTE format('DELETE FROM %I WHERE tenant_id = %L', r.table_name, '{t}');
  END LOOP;
  SET session_replication_role = DEFAULT;
END $$;");
        }
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM asp_net_users WHERE persona_id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM empresas WHERE id = {empresaId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = ANY({personaIds})");
        foreach (var t in tenantIds)
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {t}");
    }
}
