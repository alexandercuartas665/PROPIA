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
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Expediente de Documentos en la pestana Documentos de Contratos y Polizas (Ola 4):
/// - GET /api/mi-copropiedad/contratos/{id}/expediente-documentos y /api/seguros/polizas/{id}/expediente-documentos
///   crean el expediente propio (codigo = numero del contrato/poliza, subcarpetas del modelo) y reflejan los adjuntos
///   viejos (contrato_adjuntos / poliza_documentos) en la PRIMERA subcarpeta, una sola vez y apuntando al mismo archivo.
/// - Subir un adjunto por el endpoint viejo lo deja tambien en el expediente.
/// - Otra copropiedad no ve el registro (404).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class ContratoPolizaExpedienteDocumentosHttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public ContratoPolizaExpedienteDocumentosHttpTests(PostgresFixture fx) => _fx = fx;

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
    public async Task Contrato_y_poliza_tienen_expediente_propio_con_sus_adjuntos_reflejados()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Expediente Contratos", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = "CP Expediente Contratos Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Contratos");
        var (otroEmail, otroAdm) = await CrearUsuarioAsync(um, db, "Admin", "Otro");
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());");
        await SqlTenantAsync(db, otro.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{otro.Id}', '{otroAdm.Id}', 'Administrador', 1, now());");

        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);

            // ---- Contrato: el adjunto subido por el endpoint viejo queda en la primera subcarpeta del expediente.
            var rc = await admin.PostAsJsonAsync("/api/mi-copropiedad/contratos", new
            {
                tipo = TipoServicio.Aseo, proveedor = "Aseo Total SAS", fechaInicio = "2026-01-01", numeroContrato = "CT-2026-077"
            });
            Assert.True(rc.IsSuccessStatusCode, await rc.Content.ReadAsStringAsync());
            var contratoId = (await rc.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            var up = await admin.PostAsJsonAsync($"/api/servicios/contratos/{contratoId}/adjuntos", new
            {
                nombreArchivo = "contrato-firmado.pdf", tipoMime = "application/pdf",
                contenidoBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("%PDF-1.4 contrato de prueba"))
            });
            Assert.True(up.IsSuccessStatusCode, await up.Content.ReadAsStringAsync());

            var expC = await Expediente(admin, $"/api/mi-copropiedad/contratos/{contratoId}/expediente-documentos");
            Assert.Equal(ExpedienteReglas.SistemaContrato, expC.Sistema);
            Assert.Equal(ExpedienteReglas.OrigenContrato, expC.OrigenTipo);
            Assert.Equal(contratoId, expC.OrigenId);
            Assert.Equal("CT-2026-077", expC.Codigo);
            Assert.Contains("Aseo Total SAS", expC.Nombre);
            Assert.NotEmpty(expC.Subcarpetas);
            Assert.Equal(1, expC.Subcarpetas[0].Cargados);
            Assert.Equal(1, expC.Subcarpetas.Sum(s => s.Cargados));
            var docC = Assert.Single(await DocsDe(admin, expC.Subcarpetas[0].Id));
            Assert.Equal("contrato-firmado.pdf", docC.ArchivoNombre);
            Assert.Equal("application/pdf", docC.ArchivoMime);
            Assert.True(docC.ArchivoTamano > 0);
            // Idempotente: pedirlo otra vez no duplica.
            Assert.Equal(1, (await Expediente(admin, $"/api/mi-copropiedad/contratos/{contratoId}/expediente-documentos")).Subcarpetas.Sum(s => s.Cargados));

            // ---- Poliza: documento subido por el endpoint viejo -> primera subcarpeta del expediente de la poliza.
            var rp = await admin.PostAsJsonAsync("/api/seguros/polizas", new { aseguradora = "Seguros del Valle", numeroPoliza = "PZ-555", fechaInicio = "2026-01-01", fechaFin = "2026-12-31" });
            Assert.True(rp.IsSuccessStatusCode, await rp.Content.ReadAsStringAsync());
            var polizaId = (await rp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            var content = new MultipartFormDataContent();
            var bytes = new ByteArrayContent(Encoding.UTF8.GetBytes("caratula de la poliza"));
            bytes.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            content.Add(bytes, "file", "caratula.txt");
            var upP = await admin.PostAsync($"/api/seguros/polizas/{polizaId}/documentos", content);
            Assert.True(upP.IsSuccessStatusCode, await upP.Content.ReadAsStringAsync());

            var expP = await Expediente(admin, $"/api/seguros/polizas/{polizaId}/expediente-documentos");
            Assert.Equal(ExpedienteReglas.SistemaPoliza, expP.Sistema);
            Assert.Equal(ExpedienteReglas.OrigenPoliza, expP.OrigenTipo);
            Assert.Equal("PZ-555", expP.Codigo);
            Assert.NotEqual(expC.FolderId, expP.FolderId);
            var docP = Assert.Single(await DocsDe(admin, expP.Subcarpetas[0].Id));
            Assert.Equal("caratula.txt", docP.ArchivoNombre);
            Assert.Equal("text/plain", docP.ArchivoMime);
            Assert.True(docP.ArchivoTamano > 0);
            Assert.Equal(1, (await Expediente(admin, $"/api/seguros/polizas/{polizaId}/expediente-documentos")).Subcarpetas.Sum(s => s.Cargados));

            // ---- Otra copropiedad: ni el contrato ni la poliza existen para ella.
            var ajeno = await LoginAsync(otroEmail, otro.Id);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/api/mi-copropiedad/contratos/{contratoId}/expediente-documentos")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/api/seguros/polizas/{polizaId}/expediente-documentos")).StatusCode);
        }
        finally
        {
            await CleanAsync(new[] { tenant.Id, otro.Id }, new[] { adm.Id, otroAdm.Id });
        }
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
        var email = $"ctrexp-{Guid.NewGuid():N}@propia.com.co";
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
