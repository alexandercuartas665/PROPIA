using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Auth;
using Propia.Application.Documentos;
using Propia.Application.MiCopropiedad;
using Propia.Application.Siniestros;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modo Plano Ola 1 (2026-12-10): Equipos, Zonas comunes y Siniestros tienen expediente PROPIO en Documentos, como
/// PQRSD, Tareas, Contratos y Seguros.
/// - GET .../expediente-documentos crea el expediente (sistema + origen del modulo) y refleja los documentos viejos
///   (equipo_documentos / zona_documentos / siniestro_documentos) una sola vez, apuntando al mismo archivo.
/// - Subir por el endpoint viejo deja el archivo tambien en el expediente (sin duplicar al pedirlo otra vez).
/// - Otra copropiedad no ve el registro (404).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class ExpedientePlanoOla1HttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public ExpedientePlanoOla1HttpTests(PostgresFixture fx) => _fx = fx;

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
    public async Task Equipo_zona_y_siniestro_tienen_expediente_propio_con_sus_documentos_reflejados()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Expediente Plano", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = "CP Expediente Plano Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Plano");
        var (otroEmail, otroAdm) = await CrearUsuarioAsync(um, db, "Admin", "Otro");
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());");
        await SqlTenantAsync(db, otro.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{otro.Id}', '{otroAdm.Id}', 'Administrador', 1, now());");

        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);

            // ---- Equipo
            var re = await admin.PostAsJsonAsync("/api/mi-copropiedad/equipos",
                new CrearEquipoActivoRequest("Bomba de agua", default, default, 1, false));
            Assert.True(re.IsSuccessStatusCode, await re.Content.ReadAsStringAsync());
            var equipoId = (await re.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await SubirAsync(admin, $"/api/mi-copropiedad/equipos/{equipoId}/documentos", "manual-bomba.txt");
            var expE = await VerificarAsync(admin, $"/api/mi-copropiedad/equipos/{equipoId}/expediente-documentos",
                ExpedienteReglas.SistemaEquipo, ExpedienteReglas.OrigenEquipo, equipoId, "manual-bomba.txt");
            Assert.Contains("Bomba de agua", expE.Nombre);

            // ---- Zona comun
            var rz = await admin.PostAsJsonAsync("/api/mi-copropiedad/zonas",
                new CrearZonaComunRequest("Piscina", default, null, false, null, null, null, null));
            Assert.True(rz.IsSuccessStatusCode, await rz.Content.ReadAsStringAsync());
            var zonaId = (await rz.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await SubirAsync(admin, $"/api/mi-copropiedad/zonas/{zonaId}/documentos", "reglamento-piscina.txt");
            var expZ = await VerificarAsync(admin, $"/api/mi-copropiedad/zonas/{zonaId}/expediente-documentos",
                ExpedienteReglas.SistemaZona, ExpedienteReglas.OrigenZona, zonaId, "reglamento-piscina.txt");
            Assert.Contains("Piscina", expZ.Nombre);

            // ---- Siniestro
            var rs = await admin.PostAsJsonAsync("/api/siniestros",
                new CrearSiniestroRequest("Filtracion en sotano", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1))));
            Assert.True(rs.IsSuccessStatusCode, await rs.Content.ReadAsStringAsync());
            var sj = await rs.Content.ReadFromJsonAsync<JsonElement>();
            var siniestroId = sj.GetProperty("id").GetGuid();
            await SubirAsync(admin, $"/api/siniestros/{siniestroId}/documentos", "fotos-filtracion.txt");
            var expS = await VerificarAsync(admin, $"/api/siniestros/{siniestroId}/expediente-documentos",
                ExpedienteReglas.SistemaSiniestro, ExpedienteReglas.OrigenSiniestro, siniestroId, "fotos-filtracion.txt");
            Assert.Equal(sj.GetProperty("numero").GetString(), expS.Codigo);

            // Tres expedientes distintos.
            Assert.Equal(3, new[] { expE.FolderId, expZ.FolderId, expS.FolderId }.Distinct().Count());

            // ---- Otra copropiedad: ninguno de los registros existe para ella.
            var ajeno = await LoginAsync(otroEmail, otro.Id);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/api/mi-copropiedad/equipos/{equipoId}/expediente-documentos")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/api/mi-copropiedad/zonas/{zonaId}/expediente-documentos")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/api/siniestros/{siniestroId}/expediente-documentos")).StatusCode);
        }
        finally
        {
            await CleanAsync(new[] { tenant.Id, otro.Id }, new[] { adm.Id, otroAdm.Id });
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
        var email = $"plano1-{Guid.NewGuid():N}@propia.com.co";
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
    private async Task CleanAsync(Guid[] tenantIds, Guid[] personaIds)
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
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = ANY({personaIds})");
        foreach (var t in tenantIds)
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {t}");
    }
}
