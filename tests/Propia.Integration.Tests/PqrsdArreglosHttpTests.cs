using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Auth;
using Propia.Application.Pqrsd;
using Propia.Application.Tareas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Arreglos de PQRSD (2026-12-01):
/// - Tipos base: "Desactivar" los deja inactivos (antes 400 sin aviso) y PUT Activo=true los reactiva.
/// - Formulario publico: guarda el medio Portal web y permite reservar la identidad solo en denuncias.
/// - Pestana Tareas del PQR: usa el tablero General y pasa ahi las tareas que quedaron en el tablero viejo "PQRSD"
///   (con la columna del mismo nombre); lo creado a mano en ese tablero se queda.
/// - Comite de Convivencia: solo miembros de la copropiedad; sin acuerdo deja la denuncia en Via interna agotada.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class PqrsdArreglosHttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public PqrsdArreglosHttpTests(PostgresFixture fx) => _fx = fx;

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
    public async Task Tipos_base_medio_publico_reserva_tablero_general_y_comite()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Arreglos PQRSD", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Arreglos");
        var ajena = new Persona { TipoDocumento = TipoDocumento.CC, Documento = $"X{Guid.NewGuid():N}".Substring(0, 18), Nombres = "Ajena", Apellidos = "Sin vinculo" };
        db.Personas.Add(ajena);
        await db.SaveChangesAsync();
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());");
        var publicos = new List<Guid>();

        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);
            var anon = _factory.CreateClient();

            // ---- 1) Tipos base: Desactivar -> inactivo (fuera del formulario publico); Activar -> vuelve.
            var tipos = (await admin.GetFromJsonAsync<List<PqrsdTipoDto>>("/api/pqrsd/tipos?incluirInactivos=true"))!;
            var felic = tipos.Single(t => t.EsBase && t.Legal == TipoPqrsd.Felicitacion);
            var del = await admin.DeleteAsync($"/api/pqrsd/tipos/{felic.Id}");
            Assert.True(del.IsSuccessStatusCode, await del.Content.ReadAsStringAsync());
            tipos = (await admin.GetFromJsonAsync<List<PqrsdTipoDto>>("/api/pqrsd/tipos?incluirInactivos=true"))!;
            Assert.False(tipos.Single(t => t.Id == felic.Id).Activo);
            var cfg = (await anon.GetFromJsonAsync<PqrsdPublicoConfigDto>($"/api/publico/pqrsd/{tenant.Id}/config"))!;
            Assert.DoesNotContain(cfg.Tipos, t => t.Id == felic.Id);
            var put = await admin.PutAsJsonAsync($"/api/pqrsd/tipos/{felic.Id}",
                new GuardarTipoPqrsdRequest(felic.Nombre, felic.DiasHabiles, felic.DiasInconformidad, felic.NivelUrgencia, felic.Legal, felic.Color, Activo: true));
            Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
            tipos = (await admin.GetFromJsonAsync<List<PqrsdTipoDto>>("/api/pqrsd/tipos?incluirInactivos=true"))!;
            Assert.True(tipos.Single(t => t.Id == felic.Id).Activo);
            // Un PUT sin Activo (MERGE) no lo toca.
            await admin.PutAsJsonAsync($"/api/pqrsd/tipos/{felic.Id}",
                new GuardarTipoPqrsdRequest(felic.Nombre, 6, felic.DiasInconformidad, felic.NivelUrgencia, felic.Legal, felic.Color));
            Assert.True((await admin.GetFromJsonAsync<List<PqrsdTipoDto>>("/api/pqrsd/tipos?incluirInactivos=true"))!.Single(t => t.Id == felic.Id).Activo);

            // ---- 2) Formulario publico: medio Portal web; reserva solo en denuncias.
            cfg = (await anon.GetFromJsonAsync<PqrsdPublicoConfigDto>($"/api/publico/pqrsd/{tenant.Id}/config"))!;
            var denuncia = cfg.Tipos.Single(t => t.Nombre == "Denuncia");
            var peticion = cfg.Tipos.Single(t => t.Nombre is "Petici\u00f3n" or "Peticion");
            Assert.True(denuncia.PermiteReserva);
            Assert.False(peticion.PermiteReserva);
            var cat = cfg.Categorias[0].Id;
            var nDen = await RadicarPublicoAsync(anon, tenant.Id, denuncia.Id, cat, reserva: true);
            var nPet = await RadicarPublicoAsync(anon, tenant.Id, peticion.Id, cat, reserva: true);
            var (medioDen, resDen) = await LeerExpedienteAsync(nDen);
            var (medioPet, resPet) = await LeerExpedienteAsync(nPet);
            Assert.Equal((int)MedioRecepcionPqrsd.PortalWeb, medioDen);
            Assert.Equal((int)MedioRecepcionPqrsd.PortalWeb, medioPet);
            Assert.True(resDen);
            Assert.False(resPet);   // la reserva se ignora fuera de denuncias

            // ---- 3) Tablero de tareas: el General; las tareas del tablero viejo "PQRSD" pasan ahi.
            var rb = await admin.PostAsJsonAsync("/api/tareas/tableros", new GuardarTableroRequest("PQRSD", "Tareas generadas desde PQRSD", "#7C5CFA", new List<Guid>()));
            Assert.True(rb.IsSuccessStatusCode, await rb.Content.ReadAsStringAsync());
            var viejoId = (await rb.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            var pqrId = Guid.NewGuid();
            var tPqr = await CrearTareaAsync(admin, new CrearTareaRequest("Visita tecnica", null, PrioridadTarea.Normal, null, null, null, null, null, null,
                TableroId: viejoId, ModuloOrigenCodigo: "PQRSD", ModuloOrigenEntidadId: pqrId));
            var tSub = await CrearTareaAsync(admin, new CrearTareaRequest("Comprar sellante", null, PrioridadTarea.Normal, null, null, null, null, tPqr, null,
                TableroId: viejoId));
            var tManual = await CrearTareaAsync(admin, new CrearTareaRequest("Tarea manual del tablero", null, PrioridadTarea.Normal, null, null, null, null, null, null,
                TableroId: viejoId));
            var tb = await admin.GetFromJsonAsync<JsonElement>("/api/pqrsd/tablero-tareas-id");
            var generalId = tb.GetProperty("tableroId").GetGuid();
            Assert.NotEqual(viejoId, generalId);
            var (tbPqr, colPqr, colPqrTablero) = await LeerTareaAsync(tPqr);
            var (tbSub, _, colSubTablero) = await LeerTareaAsync(tSub);
            var (tbMan, _, _) = await LeerTareaAsync(tManual);
            Assert.Equal(generalId, tbPqr);
            Assert.Equal(generalId, colPqrTablero);      // la columna tambien es del General
            Assert.Equal("Pendiente", colPqr);
            Assert.Equal(generalId, tbSub);
            Assert.Equal(generalId, colSubTablero);
            Assert.Equal(viejoId, tbMan);                 // lo manual se queda
            // Idempotente.
            Assert.Equal(generalId, (await admin.GetFromJsonAsync<JsonElement>("/api/pqrsd/tablero-tareas-id")).GetProperty("tableroId").GetGuid());

            // ---- 4) Comite: miembros solo de la copropiedad; sin acuerdo -> via interna agotada.
            var catDto = (await admin.GetFromJsonAsync<List<JsonElement>>("/api/pqrsd/categorias"))![0].GetProperty("id").GetGuid();
            var rr = await admin.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(TipoPqrsd.Denuncia, catDto,
                "Ruido y amenazas del vecino del 802 desde hace dos semanas.", false, null));
            Assert.True(rr.IsSuccessStatusCode, await rr.Content.ReadAsStringAsync());
            var denId = (await rr.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            var malo = await admin.PostAsJsonAsync($"/api/pqrsd/{denId}/comite",
                new EscalarAComiteRequest(null, ModalidadComite.Virtual, null, new List<Guid> { ajena.Id }));
            Assert.Equal(HttpStatusCode.BadRequest, malo.StatusCode);
            var ok = await admin.PostAsJsonAsync($"/api/pqrsd/{denId}/comite",
                new EscalarAComiteRequest(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.FromHours(-5)), ModalidadComite.Virtual, null, new List<Guid> { adm.Id }));
            Assert.True(ok.IsSuccessStatusCode, await ok.Content.ReadAsStringAsync());
            var sesionId = (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            var reg = await admin.PutAsJsonAsync($"/api/pqrsd/comite/{sesionId}/registrar",
                new RegistrarSesionComiteRequest(new DateTimeOffset(2026, 12, 3, 9, 30, 0, TimeSpan.FromHours(-5)), "No hubo acuerdo entre las partes.", ResultadoComite.SinAcuerdo));
            Assert.True(reg.IsSuccessStatusCode, await reg.Content.ReadAsStringAsync());
            var det = await admin.GetFromJsonAsync<JsonElement>($"/api/pqrsd/{denId}");
            Assert.Equal(EstadoPqrsd.ViaInternaAgotada.ToString(), det.GetProperty("estado").ToString() switch
            {
                var s when int.TryParse(s, out var n) => ((EstadoPqrsd)n).ToString(),
                var s => s
            });
        }
        finally
        {
            await CleanAsync(new[] { tenant.Id }, new[] { adm.Id, ajena.Id });
            await LimpiarPersonasPublicasAsync();
        }
    }

    // ---------------------------------------------------------------- helpers

    private readonly List<string> _docsPublicos = new();

    private async Task<string> RadicarPublicoAsync(HttpClient anon, Guid tenantId, Guid tipoId, Guid catId, bool reserva)
    {
        var doc = $"9{Random.Shared.NextInt64(100000000, 999999999)}";
        _docsPublicos.Add(doc);
        var r = await anon.PostAsJsonAsync($"/api/publico/pqrsd/{tenantId}/radicar", new RadicarPublicoRequest(
            tipoId, catId, "999", null, TipoDocumento.CC, doc, "Residente", "Prueba", null, null,
            "Descripcion de prueba del formulario publico con mas de veinte caracteres.", true,
            IdentidadReservada: reserva));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<RadicarPublicoResultDto>())!.NumeroRadicado;
    }

    private async Task<(int? medio, bool reservada)> LeerExpedienteAsync(string numero)
    {
        await using var conn = new Npgsql.NpgsqlConnection(_fx.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand("SELECT medio_recepcion, identidad_reservada FROM pqrsd_expedientes WHERE numero_radicado = @n", conn);
        cmd.Parameters.AddWithValue("n", numero);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (rd.IsDBNull(0) ? null : rd.GetInt32(0), rd.GetBoolean(1));
    }

    private async Task<(Guid? tablero, string estado, Guid? tableroDelEstado)> LeerTareaAsync(Guid tareaId)
    {
        await using var conn = new Npgsql.NpgsqlConnection(_fx.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(
            "SELECT t.tablero_id, e.nombre, e.tablero_id FROM tareas t JOIN tarea_estados e ON e.id = t.estado_id WHERE t.id = @id", conn);
        cmd.Parameters.AddWithValue("id", tareaId);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (rd.IsDBNull(0) ? null : rd.GetGuid(0), rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetGuid(2));
    }

    private static async Task<Guid> CrearTareaAsync(HttpClient c, CrearTareaRequest req)
    {
        var r = await c.PostAsJsonAsync("/api/tareas", req);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task LimpiarPersonasPublicasAsync()
    {
        if (_docsPublicos.Count == 0) return;
        var opts = new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options;
        await using var ctx = new PropiaDbContext(opts, new TenantContext());
        var docs = _docsPublicos.ToArray();
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE documento = ANY({docs})");
    }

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
        var email = $"pqfix-{Guid.NewGuid():N}@propia.com.co";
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
