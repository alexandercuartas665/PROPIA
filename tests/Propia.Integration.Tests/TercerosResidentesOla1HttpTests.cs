using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Auth;
using Propia.Application.MiCopropiedad;
using Propia.Application.Porteria;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Ola 1 de los hallazgos de los manuales de Terceros y Residentes (2026-12-17), sobre el API completo:
/// - R16: no se vincula a una unidad una persona de OTRA copropiedad (se veian su correo y telefono).
/// - R11/R12: placas de la unidad y vehiculos de Porteria en espejo; placa unica y con formato valido.
/// - T12: la carga de Terceros por Excel no borra datos con celdas vacias y reporta las filas saltadas.
/// - T5/T18: la lista de Terceros trae todo (sin tope de 200) y muestra Inactivo a quien se quito.
/// - R13: la carga del hub de Residentes en modo Agregar no borra lo que ya habia; el conteo previo cuadra.
/// Ola 2: R14 (TIPO ID de la carga), T9 (correo y telefono con formato) y R15 (campo Numero no acepta texto).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class TercerosResidentesOla1HttpTests : IAsyncLifetime
{
    private const string Clave = "Password1234!";
    private readonly PostgresFixture _fx;
    private Factory _factory = null!;

    public TercerosResidentesOla1HttpTests(PostgresFixture fx) => _fx = fx;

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
    public async Task R16_no_se_vincula_a_una_unidad_una_persona_de_otra_copropiedad()
    {
        var (admin, tenant, otro, db) = await PrepararAsync("R16");
        var unidad = await CrearUnidadAsync(admin, "1-0101");

        // Persona que solo esta en el directorio de OTRA copropiedad.
        var ajena = await CrearPersonaAsync(db, "Ajena", "Otra Copro");
        await VincularAsync(db, otro, ajena.Id);
        var r = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{unidad}/personas",
            new AgregarPersonaUnidadRequest("", "", "", null, null, RolUnidadPersona.Residente, PersonaId: ajena.Id));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("no pertenece", await r.Content.ReadAsStringAsync());
        Assert.False(await db.UnidadPersonas.IgnoreQueryFilters().AnyAsync(up => up.PersonaId == ajena.Id));

        // La persona del directorio de ESTA copropiedad si se vincula.
        var propia = await CrearPersonaAsync(db, "Propia", "Esta Copro");
        await VincularAsync(db, tenant, propia.Id);
        var ok = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{unidad}/personas",
            new AgregarPersonaUnidadRequest("", "", "", null, null, RolUnidadPersona.Residente, PersonaId: propia.Id));
        Assert.True(ok.IsSuccessStatusCode, await ok.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task R11_R12_placas_y_vehiculos_de_porteria_van_en_espejo_y_sin_repetir()
    {
        var (admin, tenant, _, db) = await PrepararAsync("R11");
        var u1 = await CrearUnidadAsync(admin, "1-0101");
        var u2 = await CrearUnidadAsync(admin, "1-0102");

        // Placa en la unidad -> vehiculo activo en Porteria (normalizada).
        var r = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{u1}/placas", new CrearUnidadPlacaRequest("abc-123", TipoVehiculo.Automovil));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var placaId = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var veh = await Vehiculos(db, tenant);
        var v = Assert.Single(veh);
        Assert.Equal(("ABC123", u1, true), (v.Placa, v.UnidadPrivadaId, v.Activo));

        // R12: misma placa en otra unidad, o con simbolos, se rechaza.
        var dup = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{u2}/placas", new CrearUnidadPlacaRequest("ABC 123", TipoVehiculo.Automovil));
        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);
        Assert.Contains("1-0101", await dup.Content.ReadAsStringAsync());
        var raro = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{u2}/placas", new CrearUnidadPlacaRequest("@@ 12 ??-*", TipoVehiculo.Moto));
        Assert.Equal(HttpStatusCode.BadRequest, raro.StatusCode);

        // Cambiar la placa en la unidad cambia el vehiculo de Porteria.
        var put = await admin.PutAsJsonAsync($"/api/mi-copropiedad/unidades-placas/{placaId}", new ActualizarUnidadPlacaRequest("XYZ987", TipoVehiculo.Moto));
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        v = Assert.Single(await Vehiculos(db, tenant));
        Assert.Equal(("XYZ987", TipoVehiculo.Moto), (v.Placa, v.Tipo));

        // Quitar la placa desactiva (no borra) el vehiculo de Porteria.
        var del = await admin.DeleteAsync($"/api/mi-copropiedad/unidades-placas/{placaId}");
        Assert.True(del.IsSuccessStatusCode);
        Assert.False(Assert.Single(await Vehiculos(db, tenant)).Activo);

        // Vehiculo creado en Porteria -> aparece como placa de la unidad.
        var pv = await admin.PostAsJsonAsync("/api/porteria/vehiculos", new CrearVehiculoRequest(u2, "JKL456", TipoVehiculo.Automovil, null, null, null, null));
        Assert.True(pv.IsSuccessStatusCode, await pv.Content.ReadAsStringAsync());
        var placas = await admin.GetFromJsonAsync<List<JsonElement>>($"/api/mi-copropiedad/unidades/{u2}/placas");
        Assert.Equal("JKL456", Assert.Single(placas!).GetProperty("placa").GetString());
    }

    [Fact]
    public async Task T12_carga_de_terceros_no_borra_con_celdas_vacias_y_reporta_filas_saltadas()
    {
        var (admin, tenant, _, db) = await PrepararAsync("T12");
        var doc = Random.Shared.Next(10_000_000, 99_999_999).ToString();
        var p = await CrearPersonaAsync(db, "Camilo", "Giraldo", doc, email: "camilo@ejemplo.test", telefono: "3001112233");
        await VincularAsync(db, tenant, p.Id);

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Personas");
        string[] h = { "Tipo documento *", "Documento *", "Nombres *", "Apellidos *", "Email", "Telefono", "Genero" };
        for (var i = 0; i < h.Length; i++) ws.Cell(1, i + 1).Value = h[i];
        string[][] filas =
        {
            new[] { "CC", doc, "Camilo", "Giraldo", "", "", "" },                 // existente, celdas vacias
            new[] { "XX", "55500011", "Tipo", "Malo", "", "", "" },               // tipo invalido
            new[] { "CC", "", "Sin", "Documento", "", "", "" },                   // falta documento
            new[] { "CC", "55500012", "Sin", "", "", "", "" },                    // falta apellidos
        };
        for (var r = 0; r < filas.Length; r++)
            for (var c = 0; c < filas[r].Length; c++)
                if (filas[r][c].Length > 0) ws.Cell(r + 2, c + 1).Value = filas[r][c];
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(ms.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "terceros.xlsx");

        var resp = await admin.PostAsync("/api/directorio/importar", content);
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
        var res = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, res.GetProperty("actualizados").GetInt32());
        Assert.Equal(0, res.GetProperty("creados").GetInt32());
        Assert.Equal(3, res.GetProperty("filasConError").GetInt32());
        var filasErr = res.GetProperty("errores").EnumerateArray().Select(e => e.GetProperty("fila").GetInt32()).ToList();
        Assert.Equal(new[] { 3, 4, 5 }, filasErr);

        await using var fresh = Owner();
        var leida = await fresh.Personas.IgnoreQueryFilters().SingleAsync(x => x.Id == p.Id);
        Assert.Equal("camilo@ejemplo.test", leida.Email);
        Assert.Equal("3001112233", leida.Telefono);
        Assert.False(await fresh.Personas.IgnoreQueryFilters().AnyAsync(x => x.Documento == "55500011"));
    }

    [Fact]
    public async Task T5_T18_lista_completa_y_quien_se_quita_queda_inactivo()
    {
        var (admin, tenant, _, db) = await PrepararAsync("T5");
        // 205 personas en el directorio: antes la lista se cortaba en 200 sin avisar.
        var ids = new List<Guid>();
        for (var i = 0; i < 205; i++)
        {
            var p = new Persona { TipoDocumento = TipoDocumento.CC, Documento = $"T5{Guid.NewGuid():N}"[..14], Nombres = $"N{i:000}", Apellidos = "Lista" };
            db.Personas.Add(p);
            ids.Add(p.Id);
        }
        await db.SaveChangesAsync();
        await SqlTenantAsync(db, tenant, string.Join("\n", ids.Select(id =>
            $"INSERT INTO directorio_vinculos (id, tenant_id, entidad_tipo, entidad_id, fecha_desde, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant}', 1, '{id}', current_date, 1, now());")));

        var lista = await admin.GetFromJsonAsync<List<JsonElement>>("/api/directorio/personas");
        Assert.True(lista!.Count >= 205, $"lista {lista.Count}");

        // Quitar del directorio (inactivar el vinculo) -> la fila sigue, pero con estado Inactivo.
        var fila = lista.First(x => x.GetProperty("id").GetGuid() == ids[0]);
        var vid = fila.GetProperty("vinculoId").GetGuid();
        Assert.True((await admin.PutAsync($"/api/directorio/vinculos/{vid}/inactivar", null)).IsSuccessStatusCode);
        var despues = await admin.GetFromJsonAsync<List<JsonElement>>("/api/directorio/personas");
        var est = despues!.First(x => x.GetProperty("id").GetGuid() == ids[0]).GetProperty("estado");
        Assert.True(est.ValueKind == JsonValueKind.Number ? est.GetInt32() == (int)EstadoDirectorio.Inactivo : est.GetString() == "Inactivo", est.ToString());
        var otra = despues!.First(x => x.GetProperty("id").GetGuid() == ids[1]).GetProperty("estado");
        Assert.True(otra.ValueKind == JsonValueKind.Number ? otra.GetInt32() == (int)EstadoDirectorio.Activo : otra.GetString() == "Activo", otra.ToString());
    }

    [Fact]
    public async Task R13_carga_de_residentes_en_modo_agregar_no_borra_lo_que_habia()
    {
        var (admin, tenant, _, db) = await PrepararAsync("R13");
        var unidad = await CrearUnidadAsync(admin, "1-0101");
        var previa = await CrearPersonaAsync(db, "Previa", "Residente");
        await VincularAsync(db, tenant, previa.Id);
        var r = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{unidad}/personas",
            new AgregarPersonaUnidadRequest("", "", "", null, null, RolUnidadPersona.Residente, PersonaId: previa.Id));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

        var xlsx = PlantillaResidentes(("1-0101", "Residente", "Ana Valeria Mesa Ruiz", Random.Shared.Next(10_000_000, 99_999_999).ToString()));

        // Conteo previo: 1 fila en el archivo, 1 residente actual.
        var conteo = await admin.PostAsync("/api/mi-copropiedad/distribucion/importar-carga/conteo", Archivo(xlsx));
        Assert.True(conteo.IsSuccessStatusCode, await conteo.Content.ReadAsStringAsync());
        var c = await conteo.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, c.GetProperty("personasArchivo").GetInt32());
        Assert.Equal(1, c.GetProperty("personasActuales").GetInt32());

        var carga = await admin.PostAsync("/api/mi-copropiedad/distribucion/importar-carga?reemplazar=false", Archivo(xlsx));
        Assert.True(carga.IsSuccessStatusCode, await carga.Content.ReadAsStringAsync());
        Assert.Equal(1, (await carga.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("personas").GetInt32());

        await using var fresh = Owner();
        var vinculos = await fresh.UnidadPersonas.IgnoreQueryFilters().Where(up => up.UnidadId == unidad).ToListAsync();
        Assert.Equal(2, vinculos.Count);
        Assert.Contains(vinculos, up => up.PersonaId == previa.Id);
        // T16/R3: el nombre de 4 palabras se parte con los 2 ultimos como apellidos.
        var nuevaId = vinculos.Single(up => up.PersonaId != previa.Id).PersonaId;
        var nueva = await fresh.Personas.IgnoreQueryFilters().SingleAsync(p => p.Id == nuevaId);
        Assert.Equal(("Ana Valeria", "Mesa Ruiz"), (nueva.Nombres, nueva.Apellidos));
    }

    [Fact]
    public async Task R14_la_carga_de_residentes_respeta_el_tipo_de_documento()
    {
        var (admin, _, _, _) = await PrepararAsync("R14");
        await CrearUnidadAsync(admin, "1-0101");
        string Doc() => Random.Shared.Next(10_000_000, 99_999_999).ToString();
        var (dCe, dPa, dMal) = (Doc(), Doc(), Doc());
        var xlsx = PlantillaResidentesTipo(
            ("1-0101", "CE", "Carlos Extranjero", dCe), ("1-0101", "Pasaporte", "Paula Pasaporte", dPa), ("1-0101", "XYZ", "Tito Raro", dMal));
        var carga = await admin.PostAsync("/api/mi-copropiedad/distribucion/importar-carga?reemplazar=false", Archivo(xlsx));
        var body = await carga.Content.ReadAsStringAsync();
        Assert.True(carga.IsSuccessStatusCode, body);
        Assert.Contains("XYZ", body);   // aviso por el tipo desconocido

        await using var fresh = Owner();
        var tipos = await fresh.Personas.IgnoreQueryFilters().Where(p => p.Documento == dCe || p.Documento == dPa || p.Documento == dMal)
            .ToDictionaryAsync(p => p.Documento, p => p.TipoDocumento);
        Assert.Equal(TipoDocumento.CE, tipos[dCe]);
        Assert.Equal(TipoDocumento.PA, tipos[dPa]);
        Assert.Equal(TipoDocumento.CC, tipos[dMal]);
    }

    [Fact]
    public async Task T9_correo_y_telefono_con_formato_en_el_directorio()
    {
        var (admin, tenant, _, db) = await PrepararAsync("T9");
        string Doc() => Random.Shared.Next(10_000_000, 99_999_999).ToString();
        Propia.Application.Directorio.CrearPersonaRequest Req(string? email, string? tel)
            => new(TipoDocumento.CC, Doc(), "Prueba", "Formato", email, tel, null, null);

        var malCorreo = await admin.PostAsJsonAsync("/api/directorio/personas", Req("sin-arroba", null));
        Assert.Equal(HttpStatusCode.BadRequest, malCorreo.StatusCode);
        Assert.Contains("correo", await malCorreo.Content.ReadAsStringAsync());
        var malTel = await admin.PostAsJsonAsync("/api/directorio/personas", Req(null, "12"));
        Assert.Equal(HttpStatusCode.BadRequest, malTel.StatusCode);
        var ok = await admin.PostAsJsonAsync("/api/directorio/personas", Req("prueba.formato@ejemplo.test", "604 444 5566 ext 12"));
        Assert.True(ok.IsSuccessStatusCode, await ok.Content.ReadAsStringAsync());

        var nit = Random.Shared.Next(800_000_000, 899_999_999).ToString();
        var empMal = await admin.PostAsJsonAsync("/api/directorio/empresas",
            new Propia.Application.Directorio.CrearEmpresaRequest(nit, null, "Cerrajeria Prueba", null, "sin-arroba", "12", null, null, null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, empMal.StatusCode);

        // Un dato viejo mal escrito no bloquea editar otra cosa (solo se valida lo que cambia).
        var vieja = await CrearPersonaAsync(db, "Dato", "Viejo", email: "viejo-sin-arroba", telefono: "12");
        await VincularAsync(db, tenant, vieja.Id);
        var edit = await admin.PutAsJsonAsync($"/api/directorio/personas/{vieja.Id}",
            new Propia.Application.Directorio.ActualizarPersonaRequest("Dato", "Viejo Editado", "viejo-sin-arroba", "12", null, null, null));
        Assert.True(edit.IsSuccessStatusCode, await edit.Content.ReadAsStringAsync());
        var editMal = await admin.PutAsJsonAsync($"/api/directorio/personas/{vieja.Id}",
            new Propia.Application.Directorio.ActualizarPersonaRequest("Dato", "Viejo Editado", "viejo-sin-arroba", "34", null, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, editMal.StatusCode);
    }

    [Fact]
    public async Task R15_campo_numero_de_residente_no_acepta_texto_en_la_celda()
    {
        var (admin, tenant, _, db) = await PrepararAsync("R15");
        var unidad = await CrearUnidadAsync(admin, "1-0101");
        var per = await CrearPersonaAsync(db, "Rita", "Seguro");
        await VincularAsync(db, tenant, per.Id);
        var up = await admin.PostAsJsonAsync($"/api/mi-copropiedad/unidades/{unidad}/personas",
            new AgregarPersonaUnidadRequest("", "", "", null, null, RolUnidadPersona.Residente, PersonaId: per.Id));
        Assert.True(up.IsSuccessStatusCode, await up.Content.ReadAsStringAsync());
        var upId = (await up.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var def = await admin.PostAsJsonAsync("/api/mi-copropiedad/personas-campos",
            new CrearCampoDefinicionRequest("SEGURO", TipoCampoTablero.Numero));
        Assert.True(def.IsSuccessStatusCode, await def.Content.ReadAsStringAsync());
        var defId = (await def.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var texto = await admin.PutAsJsonAsync($"/api/mi-copropiedad/personas-campos-valores/{upId}/{defId}", new SetCampoValorRequest("Sura hogar 456"));
        Assert.Equal(HttpStatusCode.BadRequest, texto.StatusCode);
        Assert.Contains("no es un n", await texto.Content.ReadAsStringAsync());
        var numero = await admin.PutAsJsonAsync($"/api/mi-copropiedad/personas-campos-valores/{upId}/{defId}", new SetCampoValorRequest("456"));
        Assert.True(numero.IsSuccessStatusCode, await numero.Content.ReadAsStringAsync());
    }

    // ---------------------------------------------------------------- helpers

    private async Task<(HttpClient admin, Guid tenant, Guid otro, PropiaDbContext db)> PrepararAsync(string sufijo)
    {
        var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();
        var tenant = new Tenant { Nombre = $"CP Ola1 {sufijo}", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        var otro = new Tenant { Nombre = $"CP Ola1 {sufijo} Otro", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.AddRange(tenant, otro);
        await db.SaveChangesAsync();
        var persona = await CrearPersonaAsync(db, "Admin", sufijo);
        var email = $"ola1-{Guid.NewGuid():N}@ejemplo.test";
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

    private async Task<List<VehiculoAutorizado>> Vehiculos(PropiaDbContext _, Guid tenant)
    {
        await using var fresh = Owner();
        return await fresh.VehiculosAutorizados.IgnoreQueryFilters().Where(v => v.TenantId == tenant).ToListAsync();
    }

    // Plantilla del hub de Residentes: fila 1 banner, fila 2 encabezados, fila 3 ayuda, datos desde la 4.
    private static byte[] PlantillaResidentes(params (string Unidad, string Tipo, string Nombre, string Doc)[] filas)
        => PlantillaCore(filas.Select(f => (f.Unidad, f.Tipo, "CC", f.Nombre, f.Doc)).ToArray());

    // Filas con TIPO ID propio (rol Residente).
    private static byte[] PlantillaResidentesTipo(params (string Unidad, string TipoId, string Nombre, string Doc)[] filas)
        => PlantillaCore(filas.Select(f => (f.Unidad, "Residente", f.TipoId, f.Nombre, f.Doc)).ToArray());

    private static byte[] PlantillaCore((string Unidad, string Tipo, string TipoId, string Nombre, string Doc)[] filas)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("PERSONAS");
        ws.Cell(1, 1).Value = "PERSONAS";
        string[] h = { "UNIDAD PRIVADA", "TIPO RESIDENTE", "TIPO ID", "NOMBRE", "IDENTIFICACION", "EMAIL", "TELEFONO" };
        for (var i = 0; i < h.Length; i++) ws.Cell(2, i + 1).Value = h[i];
        ws.Cell(3, 1).Value = "ayuda";
        var r = 4;
        foreach (var f in filas)
        {
            ws.Cell(r, 1).Value = f.Unidad; ws.Cell(r, 2).Value = f.Tipo; ws.Cell(r, 3).Value = f.TipoId;
            ws.Cell(r, 4).Value = f.Nombre; ws.Cell(r, 5).Value = f.Doc;
            r++;
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static MultipartFormDataContent Archivo(byte[] xlsx)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(xlsx);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "carga.xlsx");
        return content;
    }

    private PropiaDbContext Owner()
        => new(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext());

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
