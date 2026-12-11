using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Los errores medianos que encontro el manual de PQRSD (2026-12-11):
/// - Archivar no deja pasar casos abiertos.
/// - El historial guarda quien cambio el responsable (y ensena el nombre).
/// - El comite mueve el caso de Recibida a En gestion.
/// - El solicitante sube documentos desde su link, solo con el caso abierto.
/// - La bandeja trae el responsable y el tipo; la tarea dice de que caso viene.
/// </summary>
public partial class PqrsdArreglosHttpTests
{
    [Fact]
    public async Task Medianos_archivar_historial_comite_subida_bandeja_y_tarea()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Medianos PQRSD", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Medianos");
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());");

        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);
            var anon = _factory.CreateClient();
            var cat = (await admin.GetFromJsonAsync<List<JsonElement>>("/api/pqrsd/categorias"))![0].GetProperty("id").GetGuid();

            async Task<Guid> RadicarAsync(TipoPqrsd tipo)
            {
                var r = await admin.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(tipo, cat, "Caso de prueba para los errores medianos del modulo.", false, null));
                Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
                return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            }
            Task<JsonElement> DetalleAsync(Guid id) => admin.GetFromJsonAsync<JsonElement>($"/api/pqrsd/{id}");

            // ---- 1) Archivar un caso abierto: no, y el caso sigue en la bandeja.
            var pqr = await RadicarAsync(TipoPqrsd.Peticion);
            var ar = await admin.PutAsync($"/api/pqrsd/{pqr}/archivar?archivar=true", null);
            Assert.Equal(HttpStatusCode.BadRequest, ar.StatusCode);
            Assert.Contains("sigue abierto", await ar.Content.ReadAsStringAsync());
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE id = '{pqr}' AND NOT archivado"));

            // ---- 2) Responsable: queda en el historial con el nombre de quien lo hizo, y sale en la bandeja.
            var pu = await admin.PutAsJsonAsync($"/api/pqrsd/{pqr}/actualizar", new ActualizarExpedienteRequest(null, null, null, null, adm.Id));
            Assert.True(pu.IsSuccessStatusCode, await pu.Content.ReadAsStringAsync());
            var hist = (await DetalleAsync(pqr)).GetProperty("historial").EnumerateArray().ToList();
            var cambio = hist.Single(h => (h.GetProperty("nota").GetString() ?? "").Contains("esponsable"));
            Assert.Contains("Medianos", cambio.GetProperty("nota").GetString());
            Assert.Contains("Medianos", cambio.GetProperty("actorNombre").GetString());
            var item = (await admin.GetFromJsonAsync<JsonElement>("/api/pqrsd/bandeja")).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == pqr);
            Assert.Equal(adm.Id, item.GetProperty("asignadoPersonaId").GetGuid());
            Assert.Contains("Medianos", item.GetProperty("asignadoNombre").GetString());
            // Guardar sin cambios no llena el historial.
            await admin.PutAsJsonAsync($"/api/pqrsd/{pqr}/actualizar", new ActualizarExpedienteRequest(null, null, null, null, adm.Id));
            Assert.Equal(hist.Count, (await DetalleAsync(pqr)).GetProperty("historial").GetArrayLength());

            // ---- 3) El comite pone el caso en gestion.
            var den = await RadicarAsync(TipoPqrsd.Denuncia);
            var co = await admin.PostAsJsonAsync($"/api/pqrsd/{den}/comite", new EscalarAComiteRequest(null, ModalidadComite.Presencial, null, new List<Guid> { adm.Id }));
            Assert.True(co.IsSuccessStatusCode, await co.Content.ReadAsStringAsync());
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes x JOIN pqrsd_estados e ON e.id = x.estado_id WHERE x.id = '{den}' AND x.estado = {(int)EstadoPqrsd.EnGestion} AND e.semantica_legal = {(int)EstadoPqrsd.EnGestion}"));

            // ---- 4) Documento del solicitante por su link.
            var token = (await (await admin.PostAsync($"/api/pqrsd/{pqr}/compartir", null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetGuid();
            var url = $"/api/publico/pqrsd/{tenant.Id}/seguimiento/{token}";
            async Task<HttpResponseMessage> SubirAsync(string ruta, string nombre, string mime)
            {
                using var form = new MultipartFormDataContent();
                var parte = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 prueba"));
                parte.Headers.ContentType = new MediaTypeHeaderValue(mime);
                form.Add(parte, "file", nombre);
                return await anon.PostAsync(ruta + "/documentos", form);
            }
            Assert.True((await anon.GetFromJsonAsync<JsonElement>(url)).GetProperty("puedeSubir").GetBoolean());
            var su = await SubirAsync(url, "cotizacion.pdf", "application/pdf");
            Assert.True(su.IsSuccessStatusCode, await su.Content.ReadAsStringAsync());
            Assert.Contains("cotizacion.pdf", await su.Content.ReadAsStringAsync());
            // El equipo lo ve en el expediente, y queda dicho en el historial.
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_adjuntos WHERE expediente_id = '{pqr}' AND nombre_archivo = 'cotizacion.pdf'"));
            Assert.Contains("cotizacion.pdf", (await DetalleAsync(pqr)).GetProperty("historial").GetRawText());
            // Ni formatos raros, ni enlaces inventados.
            Assert.Equal(HttpStatusCode.BadRequest, (await SubirAsync(url, "virus.exe", "application/octet-stream")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await SubirAsync($"/api/publico/pqrsd/{tenant.Id}/seguimiento/{Guid.NewGuid()}", "a.pdf", "application/pdf")).StatusCode);
            // Con el caso cerrado ya no recibe.
            await SqlOwnerAsync($"UPDATE pqrsd_expedientes SET estado = {(int)EstadoPqrsd.Cerrada} WHERE id = '{pqr}'");
            Assert.False((await anon.GetFromJsonAsync<JsonElement>(url)).GetProperty("puedeSubir").GetBoolean());
            Assert.Equal(HttpStatusCode.BadRequest, (await SubirAsync(url, "tarde.pdf", "application/pdf")).StatusCode);
            // Y ahora si se puede archivar.
            ar = await admin.PutAsync($"/api/pqrsd/{pqr}/archivar?archivar=true", null);
            Assert.True(ar.IsSuccessStatusCode, await ar.Content.ReadAsStringAsync());

            // ---- 5) La tarea del caso dice el numero de radicado.
            var radicado = (await DetalleAsync(den)).GetProperty("numeroRadicado").GetString();
            var tablero = (await admin.GetFromJsonAsync<JsonElement>("/api/pqrsd/tablero-tareas-id")).GetProperty("tableroId").GetGuid();
            var ct = await admin.PostAsJsonAsync("/api/tareas", new { titulo = "Tarea del caso", prioridad = (int)PrioridadTarea.Normal, tableroId = tablero, moduloOrigenCodigo = "PQRSD", moduloOrigenEntidadId = den });
            Assert.True(ct.IsSuccessStatusCode, await ct.Content.ReadAsStringAsync());
            var tid = (await ct.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            Assert.Equal(radicado, (await admin.GetFromJsonAsync<JsonElement>($"/api/tareas/{tid}")).GetProperty("moduloOrigenTexto").GetString());
        }
        finally
        {
            await CleanAsync(new[] { tenant.Id }, new[] { adm.Id });
            var raiz = sp.GetRequiredService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>().WebRootPath;
            var dir = raiz is null ? "" : Path.Combine(raiz, "uploads", "tenants", tenant.Id.ToString("N"));
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
