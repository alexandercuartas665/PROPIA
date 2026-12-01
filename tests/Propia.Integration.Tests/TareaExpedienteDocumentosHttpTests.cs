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
/// Expediente de Documentos en la pestana Documentos de Tareas (GET /api/tareas/{id}/expediente-documentos):
/// - Tarea raiz: expediente propio en la raiz "Tareas" (codigo = numero de la tarea, plantilla del modelo) y los
///   adjuntos de la tarea se reflejan una sola vez (idempotente) apuntando al mismo archivo.
/// - Subtarea: usa el expediente de su tarea padre; sus adjuntos tambien se reflejan ahi.
/// - Tarea nacida en un PQR: usa el expediente del PQR y sus adjuntos van a la carpeta interna.
/// - Otra copropiedad no ve la tarea (404).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class TareaExpedienteDocumentosHttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public TareaExpedienteDocumentosHttpTests(PostgresFixture fx) => _fx = fx;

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
    public async Task Tarea_subtarea_y_tarea_de_pqr_usan_el_expediente_correcto_y_reflejan_adjuntos()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Expediente Tareas", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = "CP Expediente Tareas Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Tareas");
        var (otroEmail, otroAdm) = await CrearUsuarioAsync(um, db, "Admin", "Otro");
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());");
        await SqlTenantAsync(db, otro.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{otro.Id}', '{otroAdm.Id}', 'Administrador', 1, now());");

        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);

            // 1) Tarea raiz con un adjunto -> expediente propio con el adjunto reflejado en la carpeta de Escritura.
            var (raizId, raizNum) = await CrearTareaAsync(admin, new { titulo = "Cambio de luminarias", prioridad = 1 });
            Assert.Equal(HttpStatusCode.OK, (await SubirAdjunto(admin, raizId, "foto-antes.txt")).StatusCode);
            var exp = await Expediente(admin, raizId);
            Assert.Equal(ExpedienteReglas.SistemaTarea, exp.Sistema);
            Assert.Equal(ExpedienteReglas.OrigenTarea, exp.OrigenTipo);
            Assert.Equal(raizId, exp.OrigenId);
            Assert.Equal(raizNum, exp.Codigo);
            Assert.Contains(raizNum, exp.Nombre);
            Assert.NotEmpty(exp.Subcarpetas);
            Assert.Equal(1, exp.Subcarpetas.Sum(s => s.Cargados));
            var evid = exp.Subcarpetas.FirstOrDefault(s => s.RolVista == RolVistaFolder.Escritura) ?? exp.Subcarpetas[0];
            Assert.Equal(1, evid.Cargados);
            var docs = await DocsDe(admin, evid.Id);
            Assert.Contains(docs, d => d.ArchivoNombre == "foto-antes.txt" && d.ArchivoMime == "text/plain" && d.ArchivoTamano > 0);
            // Idempotente: pedirlo otra vez no duplica.
            Assert.Equal(1, (await Expediente(admin, raizId)).Subcarpetas.Sum(s => s.Cargados));

            // 2) Subtarea: mismo expediente que el padre; su adjunto se suma ahi.
            var (subId, _) = await CrearTareaAsync(admin, new { titulo = "Comprar bombillos", prioridad = 1, padreId = raizId });
            Assert.Equal(HttpStatusCode.OK, (await SubirAdjunto(admin, subId, "factura.txt")).StatusCode);
            var expSub = await Expediente(admin, subId);
            Assert.Equal(exp.FolderId, expSub.FolderId);
            Assert.Equal(2, expSub.Subcarpetas.Sum(s => s.Cargados));
            Assert.Null(await ExpedientePorOrigen(db, tenant.Id, subId));   // la subtarea no tiene expediente propio

            // 3) Tarea nacida en un PQR: expediente del PQR; el adjunto va a la carpeta interna.
            var cats = await admin.GetFromJsonAsync<List<JsonElement>>("/api/pqrsd/categorias");
            var catId = cats![0].GetProperty("id").GetGuid();
            var rad = await admin.PostAsJsonAsync("/api/pqrsd", new
            {
                tipo = TipoPqrsd.Peticion, categoriaId = catId, identidadReservada = false,
                descripcion = "Solicito el cambio de la luminaria del pasillo del piso 2, lleva una semana apagada."
            });
            Assert.True(rad.IsSuccessStatusCode, await rad.Content.ReadAsStringAsync());
            var pqr = await rad.Content.ReadFromJsonAsync<JsonElement>();
            var pqrId = pqr.GetProperty("id").GetGuid();
            var (tpId, _) = await CrearTareaAsync(admin, new { titulo = "Atender PQR", prioridad = 1, moduloOrigenCodigo = "PQRSD", moduloOrigenEntidadId = pqrId });
            Assert.Equal(HttpStatusCode.OK, (await SubirAdjunto(admin, tpId, "visita.txt")).StatusCode);
            var expPqr = await Expediente(admin, tpId);
            Assert.Equal(ExpedienteReglas.SistemaPqrsd, expPqr.Sistema);
            Assert.Equal(pqrId, expPqr.OrigenId);
            var interna = expPqr.Subcarpetas.Single(s => s.RolVista == RolVistaFolder.Interna);
            Assert.Contains(await DocsDe(admin, interna.Id), d => d.ArchivoNombre == "visita.txt");
            Assert.Null(await ExpedientePorOrigen(db, tenant.Id, tpId));    // no crea uno propio
            var directo = await admin.GetFromJsonAsync<ExpedienteDto>($"/api/pqrsd/{pqrId}/expediente-documentos");
            Assert.Equal(expPqr.FolderId, directo!.FolderId);

            // 4) Otra copropiedad: la tarea no existe para ella.
            var ajeno = await LoginAsync(otroEmail, otro.Id);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/api/tareas/{raizId}/expediente-documentos")).StatusCode);
        }
        finally
        {
            await CleanAsync(new[] { tenant.Id, otro.Id }, new[] { adm.Id, otroAdm.Id });
        }
    }

    // ---------------------------------------------------------------- helpers

    private static async Task<(Guid id, string numero)> CrearTareaAsync(HttpClient c, object req)
    {
        var r = await c.PostAsJsonAsync("/api/tareas", req);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        return (j.GetProperty("id").GetGuid(), j.GetProperty("numeroTarea").GetString()!);
    }

    private static Task<HttpResponseMessage> SubirAdjunto(HttpClient c, Guid tareaId, string nombre)
    {
        var content = new MultipartFormDataContent();
        var bytes = new ByteArrayContent(Encoding.UTF8.GetBytes("contenido de " + nombre));
        bytes.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        content.Add(bytes, "file", nombre);
        return c.PostAsync($"/api/tareas/{tareaId}/adjuntos", content);
    }

    private static async Task<ExpedienteDto> Expediente(HttpClient c, Guid tareaId)
    {
        var r = await c.GetAsync($"/api/tareas/{tareaId}/expediente-documentos");
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<ExpedienteDto>())!;
    }

    private static async Task<List<FolderDocumentoDto>> DocsDe(HttpClient c, Guid folderId)
        => (await c.GetFromJsonAsync<FolderDetalleDto>($"/api/folders/{folderId}"))!.Documentos.ToList();

    private static async Task<Guid?> ExpedientePorOrigen(PropiaDbContext db, Guid tenantId, Guid origenId)
        => await db.Folders.IgnoreQueryFilters().Where(f => f.TenantId == tenantId && f.OrigenId == origenId).Select(f => (Guid?)f.Id).FirstOrDefaultAsync();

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
        var email = $"tareaexp-{Guid.NewGuid():N}@propia.com.co";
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
