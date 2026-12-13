using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Asambleas;
using Propia.Application.Auth;
using Propia.Application.Documentos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Ola 5 de Expedientes (2026-12-11): enlace publico de un expediente. Quien lo abre sin usuario ve solo las carpetas del
/// solicitante (solo lee / ve y sube) y sube en las de "ve y sube"; vencido, anulado o con otra copropiedad = 404; otra
/// copropiedad no ve ni gestiona los enlaces. Se usa una asamblea: su plantilla trae carpetas de los tres permisos.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class ExpedienteEnlacesHttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public ExpedienteEnlacesHttpTests(PostgresFixture fx) => _fx = fx;

    public async Task InitializeAsync()
    {
        _factory = new Factory(_fx.OwnerConnectionString);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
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
    public async Task Enlace_publico_muestra_lo_del_solicitante_recibe_archivos_y_se_anula()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var tenant = new Tenant { Nombre = "CP Enlace Expediente", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = "CP Enlace Expediente Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Enlace");
        var (otroEmail, otroAdm) = await CrearUsuarioAsync(um, db, "Admin", "OtroEnlace");
        foreach (var (t, p) in new[] { (tenant.Id, adm.Id), (otro.Id, otroAdm.Id) })
            await SqlTenantAsync(db, t, $@"INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{t}', '{p}', 'Administrador', 1, now());");
        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);
            var r = await admin.PostAsJsonAsync("/api/asambleas", new CrearSesionRequest(TipoSesion.AsambleaOrdinaria, ModalidadSesion.Presencial,
                "Asamblea con enlace", new DateTimeOffset(2027, 3, 20, 3, 0, 0, TimeSpan.Zero), "Salon", null, new[] { new CrearPuntoRequest(1, "Orden del dia", null, false, TipoMayoria.Simple, 50m, ModalidadVoto.Publico, null) }));
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
            var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await SubirAsync(admin, $"/api/asambleas/{id}/documentos/archivo", "informe.txt", "2");
            var exp = await Expediente(admin, $"/api/asambleas/{id}/expediente-documentos");
            Guid Sub(string n) => exp.Subcarpetas.Single(x => x.Nombre == n).Id;

            // Panel "Compartir": carpetas del solicitante (Asistencia es interna) y sin enlaces todavia.
            var panel = await admin.GetFromJsonAsync<ExpedienteCompartirDto>($"/api/folders/{exp.FolderId}/enlaces");
            Assert.Equal(tenant.Id, panel!.TenantId);
            Assert.DoesNotContain(panel.Carpetas, c => c.Id == Sub(ExpedienteReglas.AsambleaAsistencia));
            Assert.True(panel.Carpetas.Single(c => c.Id == Sub(ExpedienteReglas.AsambleaPoderes)).PuedeSubir);
            Assert.False(panel.Carpetas.Single(c => c.Id == Sub(ExpedienteReglas.AsambleaConvocatoria)).PuedeSubir);
            Assert.Empty(panel.Enlaces);
            // Una subcarpeta no es el expediente de un registro: no se comparte.
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/folders/{Sub(ExpedienteReglas.AsambleaPoderes)}/enlaces")).StatusCode);

            var cr = await admin.PostAsJsonAsync($"/api/folders/{exp.FolderId}/enlaces", new CrearExpedienteEnlaceRequest());
            Assert.True(cr.IsSuccessStatusCode, await cr.Content.ReadAsStringAsync());
            var enlace = (await cr.Content.ReadFromJsonAsync<ExpedienteEnlaceDto>())!;
            Assert.True(enlace.Activo);
            Assert.InRange(enlace.VenceAt!.Value, DateTimeOffset.UtcNow.AddDays(29.9), DateTimeOffset.UtcNow.AddDays(30.1));
            Assert.True(enlace.Token.Length >= 30);

            // Sin sesion: ve lo del solicitante, no lo interno.
            var anonimo = _factory.CreateClient();
            var url = $"/api/publico/expedientes/{tenant.Id}/{enlace.Token}";
            var pub = await anonimo.GetFromJsonAsync<ExpedientePublicoDto>(url);
            Assert.Equal("CP Enlace Expediente", pub!.CopropiedadNombre);
            Assert.DoesNotContain(pub.Carpetas, c => c.Id == Sub(ExpedienteReglas.AsambleaAsistencia));
            Assert.Equal("informe.txt", Assert.Single(pub.Carpetas.Single(c => c.Id == Sub(ExpedienteReglas.AsambleaConvocatoria)).Archivos).Nombre);

            // Sube en "ve y sube"; en "solo lee" no.
            var subido = await SubirPdfAsync(anonimo, $"{url}/carpetas/{Sub(ExpedienteReglas.AsambleaPoderes)}/documentos", "poder-firmado.pdf");
            Assert.Equal(HttpStatusCode.OK, subido.StatusCode);
            var tras = (await subido.Content.ReadFromJsonAsync<ExpedientePublicoDto>())!;
            Assert.Equal("poder-firmado.pdf", Assert.Single(tras.Carpetas.Single(c => c.Id == Sub(ExpedienteReglas.AsambleaPoderes)).Archivos).Nombre);
            Assert.Equal(HttpStatusCode.BadRequest, (await SubirPdfAsync(anonimo, $"{url}/carpetas/{Sub(ExpedienteReglas.AsambleaConvocatoria)}/documentos", "x.pdf")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await SubirPdfAsync(anonimo, $"{url}/carpetas/{Sub(ExpedienteReglas.AsambleaAsistencia)}/documentos", "x.pdf")).StatusCode);
            // El equipo lo ve en el expediente.
            Assert.Contains(await DocsDe(admin, Sub(ExpedienteReglas.AsambleaPoderes)), d => d.ArchivoNombre == "poder-firmado.pdf");
            panel = await admin.GetFromJsonAsync<ExpedienteCompartirDto>($"/api/folders/{exp.FolderId}/enlaces");
            var uso = Assert.Single(panel!.Enlaces);
            Assert.True(uso.Accesos >= 1);
            Assert.Equal(1, uso.ArchivosRecibidos);

            // Descargas: salen por la app (no por la URL del storage) y validan el enlace en cada pedido.
            var poder = tras.Carpetas.Single(c => c.Id == Sub(ExpedienteReglas.AsambleaPoderes)).Archivos.Single();
            Assert.StartsWith($"/api/publico/expedientes/{tenant.Id}/", poder.Url);
            Assert.DoesNotContain("/uploads/", poder.Url);
            var bajado = await anonimo.GetAsync(poder.Url);
            Assert.Equal(HttpStatusCode.OK, bajado.StatusCode);
            Assert.Equal("application/pdf", bajado.Content.Headers.ContentType?.MediaType);
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString(await bajado.Content.ReadAsByteArrayAsync()));
            Assert.Contains("no-store", bajado.Headers.CacheControl?.ToString() ?? "");
            // Un texto no se abre en el navegador: se descarga.
            var informe = pub.Carpetas.Single(c => c.Id == Sub(ExpedienteReglas.AsambleaConvocatoria)).Archivos.Single();
            var txt = await anonimo.GetAsync(informe.Url);
            Assert.Equal(HttpStatusCode.OK, txt.StatusCode);
            Assert.Equal("application/octet-stream", txt.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment", txt.Content.Headers.ContentDisposition?.DispositionType);
            // Un documento de una carpeta interna, uno inventado o con otra copropiedad: 404.
            var interno = Guid.NewGuid();
            await SqlTenantAsync(db, tenant.Id, $@"INSERT INTO folder_documentos (id, folder_id, nombre, orden, obligatorio, archivado, archivo_url, archivo_nombre, archivo_mime, archivo_tamano, numero_versiones, created_at, tenant_id)
                SELECT '{interno}', '{Sub(ExpedienteReglas.AsambleaAsistencia)}', 'interno', 0, false, false, archivo_url, 'interno.pdf', archivo_mime, archivo_tamano, 1, now(), tenant_id FROM folder_documentos WHERE id = '{poder.Id}';");
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync($"{url}/archivos/{interno}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync($"{url}/archivos/{Guid.NewGuid()}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync($"/api/publico/expedientes/{otro.Id}/{enlace.Token}/archivos/{poder.Id}")).StatusCode);

            // Con otra copropiedad en la direccion, o un token inventado: 404.
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync($"/api/publico/expedientes/{otro.Id}/{enlace.Token}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync($"/api/publico/expedientes/{tenant.Id}/inventado123")).StatusCode);

            // Otra copropiedad no ve ni toca los enlaces.
            var ajeno = await LoginAsync(otroEmail, otro.Id);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/api/folders/{exp.FolderId}/enlaces")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.DeleteAsync($"/api/folders/enlaces/{enlace.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.PutAsJsonAsync($"/api/folders/enlaces/{enlace.Id}", new ActualizarExpedienteEnlaceRequest(SinVencimiento: true))).StatusCode);

            // Vencimiento: una fecha pasada no se acepta; sin vencimiento si.
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/folders/enlaces/{enlace.Id}", new ActualizarExpedienteEnlaceRequest(DateTimeOffset.UtcNow.AddDays(-1)))).StatusCode);
            var sv = await admin.PutAsJsonAsync($"/api/folders/enlaces/{enlace.Id}", new ActualizarExpedienteEnlaceRequest(SinVencimiento: true));
            Assert.Null((await sv.Content.ReadFromJsonAsync<ExpedienteEnlaceDto>())!.VenceAt);

            // Anulado: deja de abrir.
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/folders/enlaces/{enlace.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync(url)).StatusCode);
            // ...y sus archivos tambien dejan de bajar.
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync(poder.Url)).StatusCode);

            // Vencido: deja de abrir.
            var otroEnlace = (await (await admin.PostAsJsonAsync($"/api/folders/{exp.FolderId}/enlaces", new CrearExpedienteEnlaceRequest())).Content.ReadFromJsonAsync<ExpedienteEnlaceDto>())!;
            Assert.Equal(HttpStatusCode.OK, (await anonimo.GetAsync($"/api/publico/expedientes/{tenant.Id}/{otroEnlace.Token}")).StatusCode);
            await SqlTenantAsync(db, tenant.Id, $"UPDATE expediente_enlaces SET vence_at = now() - interval '1 minute' WHERE id = '{otroEnlace.Id}';");
            Assert.Equal(HttpStatusCode.NotFound, (await anonimo.GetAsync($"/api/publico/expedientes/{tenant.Id}/{otroEnlace.Token}")).StatusCode);
        }
        finally { await CleanAsync(new[] { tenant.Id, otro.Id }, new[] { adm.Id, otroAdm.Id }, Guid.Empty); }
    }

    private static async Task<HttpResponseMessage> SubirPdfAsync(HttpClient c, string url, string nombre)
    {
        var content = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4\n% prueba\n%%EOF\n"));
        bytes.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Add(bytes, "file", nombre);
        return await c.PostAsync(url, content);
    }

    private static async Task SubirAsync(HttpClient c, string url, string nombre, string? tipo = null)
    {
        var content = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(Encoding.UTF8.GetBytes("contenido de prueba " + nombre));
        bytes.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        content.Add(bytes, "file", nombre);
        if (tipo is not null) content.Add(new StringContent(tipo), "tipo");
        var r = await c.PostAsync(url, content);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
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
        var email = $"enlace-{Guid.NewGuid():N}@propia.com.co";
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
