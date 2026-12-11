using System.Net;
using System.Net.Http.Json;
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
/// Los 5 errores graves que encontro el manual de PQRSD (2026-12-11):
/// - Editar una respuesta guardada que ya tiene destinatarios.
/// - La denuncia con identidad reservada no muestra el apartamento (ni guardar otro dato lo borra).
/// - El link del solicitante muestra los documentos "Ve y sube" y "Solo lee" del expediente; nunca los internos, los
///   archivados ni los anexos de una respuesta sin enviar.
/// - El dia de radicacion es el de Colombia, no el de UTC.
/// - Solo se asigna un caso a quien puede abrir el modulo.
/// </summary>
public partial class PqrsdArreglosHttpTests
{
    [Fact]
    public async Task Cinco_graves_respuesta_reserva_link_dia_colombia_y_responsable()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();

        var tenant = new Tenant { Nombre = "CP Graves PQRSD", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var (admEmail, adm) = await CrearUsuarioAsync(um, db, "Admin", "Graves");
        var (_, operario) = await CrearUsuarioAsync(um, db, "Operario", "Sin acceso");
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{adm.Id}', 'Administrador', 1, now());
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{operario.Id}', 'Personal Operativo', 1, now());");

        try
        {
            var admin = await LoginAsync(admEmail, tenant.Id);
            var anon = _factory.CreateClient();
            var cat = (await admin.GetFromJsonAsync<List<JsonElement>>("/api/pqrsd/categorias"))![0].GetProperty("id").GetGuid();

            async Task<Guid> RadicarAsync(RadicarPqrsdRequest req)
            {
                var r = await admin.PostAsJsonAsync("/api/pqrsd", req);
                Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
                return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            }
            Task<JsonElement> DetalleAsync(Guid id) => admin.GetFromJsonAsync<JsonElement>($"/api/pqrsd/{id}");

            var pqr = await RadicarAsync(new RadicarPqrsdRequest(TipoPqrsd.Peticion, cat,
                "Solicitud de prueba para los errores graves del modulo.", false, null, FechaRecibido: new DateOnly(2026, 11, 30)));

            // ---- 1) Editar una respuesta que YA tiene destinatarios (antes fallaba siempre).
            var rc = await admin.PostAsJsonAsync($"/api/pqrsd/{pqr}/respuestas", new CrearRespuestaBorradorRequest("Asunto 1", "<p>Primer texto</p>",
                new[] { new DestinatarioRespuestaDto(null, "Uno", "uno@test.co"), new DestinatarioRespuestaDto(null, "Dos", "dos@test.co") }));
            Assert.True(rc.IsSuccessStatusCode, await rc.Content.ReadAsStringAsync());
            var rid = (await rc.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            for (var i = 2; i <= 3; i++)
            {
                var re = await admin.PutAsJsonAsync($"/api/pqrsd/{pqr}/respuestas/{rid}", new CrearRespuestaBorradorRequest($"Asunto {i}", $"<p>Texto {i}</p>",
                    new[] { new DestinatarioRespuestaDto(null, "Uno", $"uno{i}@test.co"), new DestinatarioRespuestaDto(null, "Tres", "tres@test.co") }));
                Assert.True(re.IsSuccessStatusCode, await re.Content.ReadAsStringAsync());
            }
            Assert.Equal(2L, await ContarAsync($"SELECT count(*) FROM pqrsd_respuesta_destinatarios WHERE respuesta_id = '{rid}'"));
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_respuesta_destinatarios WHERE respuesta_id = '{rid}' AND email = 'uno3@test.co'"));
            Assert.Equal(0L, await ContarAsync($"SELECT count(*) FROM pqrsd_respuesta_destinatarios WHERE respuesta_id = '{rid}' AND email = 'dos@test.co'"));

            // ---- 2) Denuncia reservada: el apartamento no sale en ningun lado y no se pierde al guardar otro dato.
            var unidad = new UnidadPrivada { TenantId = tenant.Id, Numero = "B-777" };
            await using (var own = Owner()) { own.UnidadesPrivadas.Add(unidad); await own.SaveChangesAsync(); }
            var den = await RadicarAsync(new RadicarPqrsdRequest(TipoPqrsd.Denuncia, cat,
                "Denuncia de prueba con la identidad reservada del que denuncia.", true, null, UnidadPrivadaId: unidad.Id));
            var abierta = await RadicarAsync(new RadicarPqrsdRequest(TipoPqrsd.Denuncia, cat,
                "Denuncia de prueba sin reserva para comparar el resultado.", false, null, UnidadPrivadaId: unidad.Id));
            var dDen = await DetalleAsync(den);
            Assert.DoesNotContain("B-777", dDen.GetRawText());
            Assert.DoesNotContain(unidad.Id.ToString(), dDen.GetRawText());
            var dAb = await DetalleAsync(abierta);
            Assert.Equal("B-777", dAb.GetProperty("unidadNumero").GetString());
            var items = (await admin.GetFromJsonAsync<JsonElement>("/api/pqrsd/bandeja")).GetProperty("items").EnumerateArray().ToList();
            var iDen = items.Single(i => i.GetProperty("id").GetGuid() == den);
            Assert.DoesNotContain("B-777", iDen.GetRawText());
            Assert.DoesNotContain(unidad.Id.ToString(), iDen.GetRawText());
            Assert.Equal("B-777", items.Single(i => i.GetProperty("id").GetGuid() == abierta).GetProperty("unidadNumero").GetString());
            // La ficha de la unidad tampoco la delata: aparece la denuncia abierta y no la reservada.
            var hist = await (await admin.GetAsync($"/api/historial/{(int)TipoEntidadHistorial.Unidad}/{unidad.Id}")).Content.ReadAsStringAsync();
            Assert.Contains(abierta.ToString(), hist);
            Assert.DoesNotContain(den.ToString(), hist);
            // Guardar otro dato (el cliente manda la unidad vacia porque no la ve) no la borra.
            var pu = await admin.PutAsJsonAsync($"/api/pqrsd/{den}/actualizar", new ActualizarExpedienteRequest(null, null, null, null, null, 40));
            Assert.True(pu.IsSuccessStatusCode, await pu.Content.ReadAsStringAsync());
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE id = '{den}' AND unidad_privada_id = '{unidad.Id}' AND progreso = 40"));
            // En un caso normal, en cambio, quitar la unidad si la quita.
            await admin.PutAsJsonAsync($"/api/pqrsd/{abierta}/actualizar", new ActualizarExpedienteRequest(null, null, null, null));
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE id = '{abierta}' AND unidad_privada_id IS NULL"));

            // ---- 3) Link del solicitante: documentos compartidos del expediente.
            var exp = await admin.GetFromJsonAsync<JsonElement>($"/api/pqrsd/{pqr}/expediente-documentos");
            Guid Sub(RolVistaFolder r) => exp.GetProperty("subcarpetas").EnumerateArray().First(s => s.GetProperty("rolVista").GetInt32() == (int)r).GetProperty("id").GetGuid();
            var carpetaLee = Sub(RolVistaFolder.Lectura);
            string K(string n) => $"tenants/{tenant.Id:N}/pqrsd/{pqr:N}/{n}";
            await using (var own = Owner())
            {
                // Carpeta normal (sin permiso propio) dentro de "Solo lee": hereda. Y una sin permiso dentro de la interna: oculta.
                var hijaLee = new Folder { TenantId = tenant.Id, ParentId = carpetaLee, Nombre = "Hija" };
                var hijaInterna = new Folder { TenantId = tenant.Id, ParentId = Sub(RolVistaFolder.Interna), Nombre = "Hija interna" };
                var abiertaEnInterna = new Folder { TenantId = tenant.Id, ParentId = hijaInterna.Id, Nombre = "Lee dentro de interna", RolVista = RolVistaFolder.Lectura };
                own.Folders.AddRange(hijaLee, hijaInterna, abiertaEnInterna);
                void Doc(Guid carpeta, string archivo, bool archivado = false) => own.FolderDocumentos.Add(new FolderDocumento
                {
                    TenantId = tenant.Id,
                    FolderId = carpeta,
                    Nombre = archivo,
                    ArchivoNombre = archivo,
                    ArchivoUrl = K(archivo),
                    ArchivoMime = "application/pdf",
                    ArchivoTamano = 10,
                    NumeroVersiones = 1,
                    Archivado = archivado
                });
                Doc(Sub(RolVistaFolder.Escritura), "vesube.pdf");
                Doc(carpetaLee, "sololee.pdf");
                Doc(hijaLee.Id, "hereda.pdf");
                Doc(carpetaLee, "archivado.pdf", archivado: true);
                Doc(carpetaLee, "documento-oficial-1.pdf");   // la carta: ya se lee en el link
                Doc(Sub(RolVistaFolder.Interna), "interno.pdf");
                Doc(hijaInterna.Id, "interno-hija.pdf");
                Doc(abiertaEnInterna.Id, "interno-nieta.pdf");
                Doc(exp.GetProperty("folderId").GetGuid(), "sin-definir.pdf");
                // Anexo de la respuesta (rid), que todavia NO se ha enviado: vive en "Respuestas y oficios".
                Doc(carpetaLee, "anexo-borrador.pdf");
                own.PqrsdAdjuntos.Add(new PqrsdAdjunto { TenantId = tenant.Id, ExpedienteId = pqr, RespuestaId = rid, NombreArchivo = "anexo-borrador.pdf", TipoMime = "application/pdf", TamanioBytes = 10, UrlStorage = "/uploads/" + K("anexo-borrador.pdf") + "?v=1" });
                // Adjunto ya compartido que tambien esta en el expediente: sale UNA vez.
                Doc(carpetaLee, "compartido.pdf");
                own.PqrsdAdjuntos.Add(new PqrsdAdjunto { TenantId = tenant.Id, ExpedienteId = pqr, Compartido = true, NombreArchivo = "compartido.pdf", TipoMime = "application/pdf", TamanioBytes = 10, UrlStorage = "/uploads/" + K("compartido.pdf") + "?v=1" });
                await own.SaveChangesAsync();
            }
            var token = (await (await admin.PostAsync($"/api/pqrsd/{pqr}/compartir", null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetGuid();
            async Task<List<string>> LinkAsync() => (await anon.GetFromJsonAsync<JsonElement>($"/api/publico/pqrsd/{tenant.Id}/seguimiento/{token}"))
                .GetProperty("adjuntos").EnumerateArray().Select(a => a.GetProperty("nombreArchivo").GetString()!).OrderBy(x => x, StringComparer.Ordinal).ToList();
            Assert.Equal(new[] { "compartido.pdf", "hereda.pdf", "sololee.pdf", "vesube.pdf" }, await LinkAsync());
            // Al enviar la respuesta, su anexo si lo ve.
            await SqlOwnerAsync($"UPDATE pqrsd_respuestas SET enviada = true, enviada_at = now() WHERE id = '{rid}'");
            Assert.Contains("anexo-borrador.pdf", await LinkAsync());

            // ---- 4) Dia de Colombia: radicado el 1/12 a las 8 p.m. (ya es 2/12 en UTC) -> el plazo cuenta desde el 1/12.
            await SqlOwnerAsync($"UPDATE pqrsd_expedientes SET created_at = '2026-12-02T01:00:00Z' WHERE id = '{pqr}'");
            var pf = await admin.PutAsJsonAsync($"/api/pqrsd/{pqr}/actualizar", new ActualizarExpedienteRequest(null, null, null, null, null, null, ActualizarRecepcion: true));
            Assert.True(pf.IsSuccessStatusCode, await pf.Content.ReadAsStringAsync());
            Assert.Equal("2026-12-23", (await DetalleAsync(pqr)).GetProperty("fechaVencimiento").GetString());

            // ---- 5) Responsable: la lista marca a quien no puede abrir PQRSD y el servidor no deja asignarlo.
            var resp = (await admin.GetFromJsonAsync<List<PqrsdResponsableDto>>("/api/pqrsd/responsables"))!;
            Assert.True(resp.Single(x => x.PersonaId == adm.Id).TieneAcceso);
            Assert.False(resp.Single(x => x.PersonaId == operario.Id).TieneAcceso);
            var pa = await admin.PutAsJsonAsync($"/api/pqrsd/{pqr}/actualizar", new ActualizarExpedienteRequest(null, null, null, null, operario.Id));
            Assert.Equal(HttpStatusCode.BadRequest, pa.StatusCode);
            Assert.Contains("no tiene acceso", await pa.Content.ReadAsStringAsync());
            Assert.Equal(0L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE id = '{pqr}' AND asignado_persona_id IS NOT NULL"));
            var pb = await admin.PutAsJsonAsync($"/api/pqrsd/{pqr}/actualizar", new ActualizarExpedienteRequest(null, null, null, null, adm.Id));
            Assert.True(pb.IsSuccessStatusCode, await pb.Content.ReadAsStringAsync());
        }
        finally
        {
            await CleanAsync(new[] { tenant.Id }, new[] { adm.Id, operario.Id });
        }
    }

    private PropiaDbContext Owner() => new(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext());
}
