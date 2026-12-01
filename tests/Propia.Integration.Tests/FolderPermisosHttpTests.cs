using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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
/// Expedientes Ola 3 por HTTP: permisos del equipo interno por carpeta.
/// - Sin regla manda la matriz de Documentos (Consejero con solo Ver no sube: 403 permiso_insuficiente).
/// - Regla por ROL en el folder padre se HEREDA (Subir -> sube en la subcarpeta, pero no edita: 403 permiso_folder).
/// - Sin acceso oculta la carpeta (arbol, detalle 404, ZIP del padre sin sus archivos).
/// - La excepcion por USUARIO gana sobre la del rol (y solo para ese usuario).
/// - Administrar solo con nivel Administrar; el Administrador siempre puede; persona de otra copropiedad = 400;
///   otra copropiedad no ve las reglas (404).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class FolderPermisosHttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public FolderPermisosHttpTests(PostgresFixture fx) => _fx = fx;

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
    public async Task Reglas_por_rol_y_usuario_se_heredan_ocultan_y_gatean_la_api()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Permisos Folder", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = "CP Permisos Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();

        var consejero = await db.RolesCopropiedad.IgnoreQueryFilters()
            .Where(r => r.TenantId == null && r.Nombre == "Consejero").Select(r => r.Id).SingleAsync();

        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Folders");
        var (c1Email, c1) = await CrearUsuarioAsync(um, db, "Ana", "Consejera");
        var (c2Email, c2) = await CrearUsuarioAsync(um, db, "Beto", "Consejero");
        var (otroEmail, otroAdm) = await CrearUsuarioAsync(um, db, "Admin", "Otro");
        var (_, ajena) = await CrearUsuarioAsync(um, db, "Persona", "Ajena");

        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{c1.Id}', 'Consejero', '{consejero}', 1, now());
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{c2.Id}', 'Consejero', '{consejero}', 1, now());
            INSERT INTO rol_permisos_tenant (id, tenant_id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at) VALUES
              ('{Guid.NewGuid()}', '{tenant.Id}', '{consejero}', '{ModuloCodigo.Documentos}', 1, true, 2, now()),
              ('{Guid.NewGuid()}', '{tenant.Id}', '{consejero}', '{ModuloCodigo.Documentos}', 2, false, 2, now()),
              ('{Guid.NewGuid()}', '{tenant.Id}', '{consejero}', '{ModuloCodigo.Documentos}', 3, false, 2, now()),
              ('{Guid.NewGuid()}', '{tenant.Id}', '{consejero}', '{ModuloCodigo.Documentos}', 4, false, 2, now());");
        await SqlTenantAsync(db, otro.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{otro.Id}', '{otroAdm.Id}', 'Administrador', 1, now());");

        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);
            var ana = await LoginAsync(c1Email, tenant.Id);
            var beto = await LoginAsync(c2Email, tenant.Id);

            // Estructura: A / (B, C); un documento en B y otro en C.
            var a = await CrearFolderAsync(admin, "Ola3 A", null);
            var b = await CrearFolderAsync(admin, "Ola3 B", a);
            var c = await CrearFolderAsync(admin, "Ola3 C", a);
            Assert.Equal(HttpStatusCode.OK, (await Subir(admin, b, "b.txt")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Subir(admin, c, "c.txt")).StatusCode);

            // 1) Sin reglas: la matriz (Consejero solo Ver) -> ve todo, no sube.
            Assert.True(Contiene(await Arbol(ana), c));
            var r403 = await Subir(ana, b, "x.txt");
            Assert.Equal(HttpStatusCode.Forbidden, r403.StatusCode);
            Assert.Equal("permiso_insuficiente", (await r403.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["reason"]);
            Assert.False((await Detalle(ana, b))!.MiAcceso!.Subir);

            // 2) Regla por rol en A (Ver y subir): se hereda a B.
            Assert.Equal(HttpStatusCode.NoContent, (await GuardarAsync(admin, a, new FolderPermisoReglaRequest(consejero, null, NivelAccesoFolder.Subir))).StatusCode);
            var subida = await Subir(ana, b, "ana.txt");
            Assert.Equal(HttpStatusCode.OK, subida.StatusCode);
            var docAna = (await subida.Content.ReadFromJsonAsync<FolderDocumentoDto>())!;
            var acc = (await Detalle(ana, b))!.MiAcceso!;
            Assert.True(acc.Subir);
            Assert.False(acc.Editar);
            var editar = await ana.PutAsJsonAsync($"/api/folders/documentos/{docAna.Id}", new ActualizarDocumentoRequest(Nombre: "renombrado"));
            Assert.Equal(HttpStatusCode.Forbidden, editar.StatusCode);
            Assert.Equal("permiso_folder", (await editar.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["reason"]);
            // Administrar (ver/cambiar permisos) exige nivel Administrar.
            Assert.Equal(HttpStatusCode.Forbidden, (await ana.GetAsync($"/api/folders/{b}/permisos")).StatusCode);
            Assert.True((await Arbol(ana)).Count > 0);

            // 3) Sin acceso en C para el rol: no aparece, 404 y el ZIP de A no trae su archivo.
            Assert.Equal(HttpStatusCode.NoContent, (await GuardarAsync(admin, c, new FolderPermisoReglaRequest(consejero, null, NivelAccesoFolder.SinAcceso))).StatusCode);
            Assert.False(Contiene(await Arbol(ana), c));
            Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/folders/{c}")).StatusCode);
            var docC = (await Detalle(admin, c))!.Documentos.Single();
            Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/folders/documentos/{docC.Id}/descargar")).StatusCode);
            var zipAna = await ana.GetAsync($"/api/folders/{a}/zip");
            var zipAdm = await admin.GetAsync($"/api/folders/{a}/zip");
            Assert.Equal(int.Parse(zipAdm.Headers.GetValues("X-Archivos").Single()) - 1, int.Parse(zipAna.Headers.GetValues("X-Archivos").Single()));
            Assert.True(Contiene(await Arbol(admin), c)); // el Administrador siempre ve todo
            // Archivo central: el indice de todos los archivos se poda igual (Ana no ve el archivo de C; el admin si).
            var acAna = await ArchivoCentral(ana);
            Assert.DoesNotContain(acAna, f => f.Id == docC.Id);
            Assert.Contains(acAna, f => f.Id == docAna.Id);
            var filaC = Assert.Single(await ArchivoCentral(admin), f => f.Id == docC.Id);
            Assert.Equal("Ola3 A / Ola3 C", filaC.Ruta);
            Assert.Equal(c, filaC.FolderId);
            Assert.False(string.IsNullOrEmpty(filaC.Radicado));
            Assert.False(filaC.Archivado);

            // 4) Excepcion por usuario: Ana ve C (gana sobre el rol); Beto (mismo rol) no.
            Assert.Equal(HttpStatusCode.NoContent, (await GuardarAsync(admin, c,
                new FolderPermisoReglaRequest(consejero, null, NivelAccesoFolder.SinAcceso),
                new FolderPermisoReglaRequest(null, c1.Id, NivelAccesoFolder.Ver))).StatusCode);
            Assert.True(Contiene(await Arbol(ana), c));
            Assert.False(Contiene(await Arbol(beto), c));
            Assert.Equal(HttpStatusCode.NotFound, (await beto.GetAsync($"/api/folders/{c}")).StatusCode);

            // La vista de reglas: propias de C + heredada de A.
            var permisos = await admin.GetFromJsonAsync<FolderPermisosDto>($"/api/folders/{c}/permisos");
            Assert.Equal(2, permisos!.Propias.Count);
            var her = Assert.Single(permisos.Heredadas);
            Assert.Equal(a, her.FolderId);
            Assert.Equal(NivelAccesoFolder.Subir, her.Nivel);
            Assert.Contains(permisos.Usuarios, u => u.Id == c1.Id);
            Assert.DoesNotContain(permisos.Roles, r => r.Nombre == "Administrador");

            // 5) Validaciones: persona que no es usuario de la copropiedad, duplicados, rol y persona a la vez.
            Assert.Equal(HttpStatusCode.BadRequest, (await GuardarAsync(admin, c, new FolderPermisoReglaRequest(null, ajena.Id, NivelAccesoFolder.Ver))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await GuardarAsync(admin, c,
                new FolderPermisoReglaRequest(consejero, null, NivelAccesoFolder.Ver),
                new FolderPermisoReglaRequest(consejero, null, NivelAccesoFolder.Editar))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await GuardarAsync(admin, c, new FolderPermisoReglaRequest(consejero, c1.Id, NivelAccesoFolder.Ver))).StatusCode);

            // 6) Otra copropiedad: el folder (y sus reglas) no existen para ella.
            var ajeno = await LoginAsync(otroEmail, otro.Id);
            Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetAsync($"/api/folders/{c}/permisos")).StatusCode);
            Assert.DoesNotContain(await ArchivoCentral(ajeno), f => f.FolderId == c || f.FolderId == b);
            Assert.Equal(HttpStatusCode.NotFound, (await GuardarAsync(ajeno, c, new FolderPermisoReglaRequest(consejero, null, NivelAccesoFolder.Administrar))).StatusCode);

            // 7) Quitar todas las reglas: vuelve la matriz (Ana no sube; ve C).
            Assert.Equal(HttpStatusCode.NoContent, (await GuardarAsync(admin, a)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await GuardarAsync(admin, c)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Subir(ana, b, "y.txt")).StatusCode);
            Assert.True(Contiene(await Arbol(beto), c));
        }
        finally
        {
            await CleanAsync(new[] { tenant.Id, otro.Id }, new[] { adm.Id, c1.Id, c2.Id, otroAdm.Id, ajena.Id });
        }
    }

    // ---------------------------------------------------------------- helpers

    private static Task<HttpResponseMessage> GuardarAsync(HttpClient c, Guid folderId, params FolderPermisoReglaRequest[] reglas)
        => c.PutAsJsonAsync($"/api/folders/{folderId}/permisos", new GuardarFolderPermisosRequest(reglas));

    private static async Task<Guid> CrearFolderAsync(HttpClient c, string nombre, Guid? padre)
    {
        var r = await c.PostAsJsonAsync("/api/folders", new CrearFolderRequest(nombre, padre));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<FolderNodoDto>())!.Id;
    }

    private static Task<HttpResponseMessage> Subir(HttpClient c, Guid folderId, string nombre)
    {
        var contenido = Convert.ToBase64String(Encoding.UTF8.GetBytes("contenido " + nombre));
        return c.PostAsJsonAsync($"/api/folders/{folderId}/documentos/cargar",
            new CargarDocumentoRequest(nombre, "text/plain", 20, contenido));
    }

    private static async Task<List<ArchivoCentralFilaDto>> ArchivoCentral(HttpClient c)
        => (await c.GetFromJsonAsync<List<ArchivoCentralFilaDto>>("/api/folders/archivo-central"))!;

    private static async Task<List<FolderNodoDto>> Arbol(HttpClient c)
        => (await c.GetFromJsonAsync<List<FolderNodoDto>>("/api/folders/arbol"))!;

    private static async Task<FolderDetalleDto?> Detalle(HttpClient c, Guid id)
        => await c.GetFromJsonAsync<FolderDetalleDto>($"/api/folders/{id}");

    private static bool Contiene(IEnumerable<FolderNodoDto> nodos, Guid id)
        => nodos.Any(n => n.Id == id || Contiene(n.Hijos, id));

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
        var email = $"folderperm-{Guid.NewGuid():N}@propia.com.co";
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

    // Limpieza con conexion OWNER (bypasea RLS).
    private async Task CleanAsync(Guid[] tenantIds, Guid[] personaIds)
    {
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        foreach (var t in tenantIds)
        {
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_permisos WHERE tenant_id = {t}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_documento_campo_valores WHERE tenant_id = {t}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_campo_definiciones WHERE tenant_id = {t}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_documento_versiones WHERE tenant_id = {t}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_documentos WHERE tenant_id = {t}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_plantilla_subcarpetas WHERE tenant_id = {t}");
            for (var i = 0; i < 10; i++)
                await ctx.Database.ExecuteSqlAsync($"DELETE FROM folders f WHERE f.tenant_id = {t} AND NOT EXISTS (SELECT 1 FROM folders h WHERE h.parent_id = f.id)");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM rol_permisos_tenant WHERE tenant_id = {t}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM usuarios_tenant WHERE tenant_id = {t}");
        }
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM asp_net_users WHERE persona_id = ANY({personaIds})");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = ANY({personaIds})");
        foreach (var t in tenantIds)
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {t}");
    }
}
