using System.Net;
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
using Propia.Infrastructure.Pqrsd;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Olas 1 a 4 de "que falta por probar" (2026-12-11): el residente ve solo lo suyo, archivos de otra copropiedad, carta
/// con espacios sin llenar, borradores que no se filtran al link publico, alertas de plazo que se apagan e historial de la unidad.
/// </summary>
public partial class PqrsdArreglosHttpTests
{
    [Fact]
    public async Task Olas_residente_ve_solo_lo_suyo()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var (t, p, admin, cat) = await CopropiedadAsync(sp, "CP Olas Residente");
        var db = sp.GetRequiredService<PropiaDbContext>();
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var (resEmail, res) = await CrearUsuarioAsync(um, db, "Rosa", "Residente");
        var rol = await db.RolesCopropiedad.IgnoreQueryFilters().Where(r => r.TenantId == null && r.Nombre == "Portal Residente").Select(r => r.Id).FirstAsync();
        await SqlTenantAsync(db, t.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, rol_id, estado, created_at) VALUES ('{Guid.NewGuid()}', '{t.Id}', '{res.Id}', 'Portal Residente', '{rol}', 1, now());
            INSERT INTO rol_permisos_tenant (id, tenant_id, rol_id, modulo_codigo, accion, habilitado, nivel_dato, created_at)
              SELECT gen_random_uuid(), '{t.Id}', '{rol}', 'PQRS', a, true, 2, now() FROM unnest(ARRAY[1,2]) a;");
        try
        {
            var ajeno = (await RadicarOkAsync(admin, TipoPqrsd.Queja, cat)).GetProperty("id").GetGuid();
            var http = await LoginAsync(resEmail, t.Id);

            // Radica: queda a su nombre aunque diga otra persona.
            var r = await http.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(TipoPqrsd.Queja, cat, TextoCaso, false, null, RadicadorPersonaId: p.Id));
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
            var suyo = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE id = '{suyo}' AND radicador_persona_id = '{res.Id}'"));

            var bandeja = await http.GetStringAsync("/api/pqrsd/bandeja");
            Assert.Contains(suyo.ToString(), bandeja);
            Assert.DoesNotContain(ajeno.ToString(), bandeja);

            // Lo interno del caso no le llega.
            var ok = await admin.PostAsJsonAsync($"/api/pqrsd/{suyo}/actividad", new ReportarActividadPqrsdRequest("Nota interna del equipo"));
            Assert.True(ok.IsSuccessStatusCode, await ok.Content.ReadAsStringAsync());
            var ficha = await http.GetAsync($"/api/pqrsd/{suyo}");
            Assert.Equal(HttpStatusCode.OK, ficha.StatusCode);
            Assert.DoesNotContain("Nota interna", await ficha.Content.ReadAsStringAsync());
            Assert.Contains("Nota interna", await admin.GetStringAsync($"/api/pqrsd/{suyo}"));

            foreach (var ruta in new[] { $"{ajeno}", $"{ajeno}/campos", $"{ajeno}/respuestas", $"{ajeno}/contexto", $"{ajeno}/expediente-documentos", $"{suyo}/respuestas", $"{suyo}/contexto", "responsables" })
                Assert.True((await http.GetAsync($"/api/pqrsd/{ruta}")).StatusCode == HttpStatusCode.Forbidden, ruta);
            foreach (var (ruta, cuerpo) in new (string, object)[]
            {
                ($"{suyo}/respuestas", new CrearRespuestaBorradorRequest("Hola", "<p>A nombre de la administracion</p>")),
                ($"{ajeno}/compartir", new { }), ($"{ajeno}/comite", new EscalarAComiteRequest(null, ModalidadComite.Virtual, null, new[] { p.Id })), ($"{ajeno}/generar-tarea", new { }), ("descripciones", new[] { ajeno })
            })
                Assert.True((await http.PostAsJsonAsync($"/api/pqrsd/{ruta}", cuerpo)).StatusCode == HttpStatusCode.Forbidden, ruta);
            Assert.Equal(HttpStatusCode.Forbidden, (await SubirAsync(http, ajeno, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await SubirAsync(http, suyo, null)).StatusCode);
            // "Mis solicitudes": ve el seguimiento de lo suyo y no puede radicar por una unidad que no es suya.
            Assert.True((await http.GetFromJsonAsync<JsonElement>("/api/mis-permisos")).GetProperty("esResidente").GetBoolean());
            Assert.False((await admin.GetFromJsonAsync<JsonElement>("/api/mis-permisos")).GetProperty("esResidente").GetBoolean());
            Assert.Contains(suyo.ToString(), await http.GetStringAsync("/api/pqrsd/mis-pqrsd"));
            Assert.DoesNotContain("Nota interna", await http.GetStringAsync($"/api/pqrsd/{suyo}/mi-seguimiento"));
            Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"/api/pqrsd/{ajeno}/mi-seguimiento")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/pqrsd/{suyo}/mi-seguimiento")).StatusCode);
            Assert.Equal("[]", await http.GetStringAsync("/api/pqrsd/mis-unidades"));
            await RechazadoAsync(http.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(TipoPqrsd.Queja, cat, TextoCaso, false, null, UnidadPrivadaId: Guid.NewGuid())), "unidad tuya");
            // Fuera de PQRSD y de su cuenta no ve nada: ni el directorio, ni contratos, ni porteria.
            foreach (var ruta in new[] { "/api/directorio/personas", "/api/mi-copropiedad/contratos", "/api/porteria/vehiculos", "/api/correos-recibidos", "/api/seguros/polizas", "/api/dashboard" })
            {
                var neg = await http.GetAsync(ruta);
                Assert.True(neg.StatusCode == HttpStatusCode.Forbidden, ruta);
                Assert.Contains("residente", await neg.Content.ReadAsStringAsync());
            }
            foreach (var ruta in new[] { "/api/notificaciones", "/api/mi-perfil/notificaciones", "/api/preferencias/ui-theme" })
                Assert.True((await http.GetAsync(ruta)).StatusCode == HttpStatusCode.OK, ruta);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/directorio/personas")).StatusCode);
            // Los catalogos para radicar si los ve, y al administrador no le cambia nada.
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/pqrsd/tipos")).StatusCode);
            Assert.Equal(await sp.GetRequiredService<Propia.Application.Common.ICalendarioHabilService>().SumarDiasHabilesAsync(Propia.Application.Porteria.PorteriaFechas.HoyColombia(), 15, CancellationToken.None),
                await http.GetFromJsonAsync<DateOnly>("/api/pqrsd/vencimiento?dias=15"));
            Assert.Contains(suyo.ToString(), await admin.GetStringAsync("/api/pqrsd/bandeja"));
        }
        finally { await CleanAsync(new[] { t.Id }, new[] { p.Id, res.Id }); }
    }

    [Fact]
    public async Task Olas_reportes_de_pqrsd_legibles()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var (t, p, http, cat) = await CopropiedadAsync(sp, "CP Olas Informes");
        try
        {
            var vencido = (await RadicarOkAsync(http, TipoPqrsd.Queja, cat)).GetProperty("id").GetGuid();
            await RadicarOkAsync(http, TipoPqrsd.Felicitacion, cat);
            var db = sp.GetRequiredService<PropiaDbContext>();
            await SqlTenantAsync(db, t.Id, $"UPDATE pqrsd_expedientes SET fecha_vencimiento = current_date - 5 WHERE id = '{vencido}'");

            var catalogo = await http.GetFromJsonAsync<JsonElement>("/api/reportes/catalogo");
            var hoy = Propia.Application.Porteria.PorteriaFechas.HoyColombia();
            var vistos = 0;
            foreach (var rep in catalogo.EnumerateArray().Where(x => x.GetProperty("clave").GetString()!.StartsWith("pqrsd.")))
            {
                var r = await http.PostAsJsonAsync("/api/reportes/generar", new { catalogoId = rep.GetProperty("id").GetGuid(), periodoInicio = hoy.AddDays(-7), periodoFin = hoy });
                Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
                var d = await r.Content.ReadFromJsonAsync<JsonElement>();
                var informe = Propia.Application.Reportes.InformeDto.Leer(d.GetProperty("resultadoJson").GetString());
                Assert.NotNull(informe);
                if (rep.GetProperty("clave").GetString() == "pqrsd.resumen")
                {
                    Assert.Equal("2", informe!.Cifras[0].Valor);
                    Assert.Equal("1 con el plazo vencido", informe.Cifras[1].Nota);
                    Assert.Single(informe.Tablas[1].Filas);
                    var excel = await http.GetAsync($"/api/reportes/{d.GetProperty("id").GetGuid()}/excel");
                    Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
                    using var wb = new ClosedXML.Excel.XLWorkbook(await excel.Content.ReadAsStreamAsync());
                    Assert.Equal(2, wb.Worksheet(1).Cell(5, 2).GetValue<int>());
                }
                vistos++;
            }
            Assert.Equal(4, vistos);
        }
        finally { await CleanAsync(new[] { t.Id }, new[] { p.Id }); }
    }

    [Fact]
    public async Task Olas_archivo_ajeno_carta_sin_llenar_borrador_alertas_e_historial()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var (t, p, http, cat) = await CopropiedadAsync(sp, "CP Olas B");
        var db = sp.GetRequiredService<PropiaDbContext>();
        var unidad = Guid.NewGuid();
        try
        {
            var caso = (await RadicarOkAsync(http, TipoPqrsd.Queja, cat)).GetProperty("id").GetGuid();

            // ---- 1) Un adjunto no puede apuntar a un archivo de otra copropiedad.
            foreach (var url in new[] { $"tenants/{Guid.NewGuid():N}/pqrsd/x.pdf", $"/uploads/tenants/{t.Id:N}/../otro/x.pdf", "directorio/persona/x/cedula.pdf", "javascript:alert(1)" })
            {
                await RechazadoAsync(http.PostAsJsonAsync($"/api/pqrsd/{caso}/adjuntos", new { nombreArchivo = "a.pdf", tipoMime = "application/pdf", tamanioBytes = 1, urlStorage = url }), "archivo");
                await RechazadoAsync(http.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(TipoPqrsd.Queja, cat, TextoCaso, false, new[] { new AdjuntoInicialDto("a.pdf", "application/pdf", 1, url) })), "archivo");
            }

            // ---- 2) Comite: el enlace de la reunion solo puede ser una direccion web.
            var denuncia = (await RadicarOkAsync(http, TipoPqrsd.Denuncia, cat)).GetProperty("id").GetGuid();
            await RechazadoAsync(http.PostAsJsonAsync($"/api/pqrsd/{denuncia}/comite",
                new EscalarAComiteRequest(DateTimeOffset.UtcNow.AddDays(5), ModalidadComite.Virtual, "javascript:alert(1)", new[] { p.Id })), "enlace");

            // ---- 3) Carta con un espacio sin llenar: no sale (y no se envia ningun correo).
            var rr = await http.PostAsJsonAsync($"/api/pqrsd/{caso}/respuestas", new CrearRespuestaBorradorRequest("Respuesta", "<p>Cordial saludo. [Escriba aquí la respuesta]</p>",
                new[] { new DestinatarioRespuestaDto(null, "Prueba", "nadie@ejemplo.test") }));
            Assert.True(rr.IsSuccessStatusCode, await rr.Content.ReadAsStringAsync());
            var respuesta = (await rr.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await RechazadoAsync(http.PostAsJsonAsync($"/api/pqrsd/{caso}/respuestas/{respuesta}/enviar", new { }), "sin llenar");

            // ---- 4) El archivo de una respuesta en borrador no aparece en el link del solicitante; el otro compartido si.
            var sub = await SubirAsync(http, caso, respuesta, "borrador.pdf");
            Assert.True(sub.IsSuccessStatusCode, await sub.Content.ReadAsStringAsync());
            var borrador = (await sub.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            var pub = (await (await SubirAsync(http, caso, null, "publico.pdf")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            foreach (var a in new[] { borrador, pub })
                await SqlOwnerAsync($"UPDATE pqrsd_adjuntos SET compartido = true WHERE id = '{a}'");
            var link = await http.PostAsJsonAsync($"/api/pqrsd/{caso}/compartir", new { });
            Assert.True(link.IsSuccessStatusCode, await link.Content.ReadAsStringAsync());
            var token = System.Text.RegularExpressions.Regex.Matches(await link.Content.ReadAsStringAsync(), "[0-9a-f]{8}-[0-9a-f-]{27}").Select(m => Guid.Parse(m.Value)).First(g => g != t.Id && g != caso);
            var seg = await _factory.CreateClient().GetStringAsync($"/api/publico/pqrsd/{t.Id}/seguimiento/{token}");
            Assert.Contains("publico.pdf", seg);
            Assert.DoesNotContain("borrador.pdf", seg);

            // ---- 5) Alerta de plazo del inicio: se apaga cuando el caso ya se respondio.
            await SqlOwnerAsync($@"INSERT INTO alertas_copropiedad (id, tenant_id, tipo, severidad, titulo, descripcion, modulo_origen_codigo, entidad_id, activa, created_at)
                VALUES ('{Guid.NewGuid()}', '{t.Id}', {(int)TipoAlertaDashboard.PqrsdSinAtender}, {(int)SeveridadAlerta.Advertencia}, 'PQRSD por vencer: prueba', 'x', '2.9', '{caso}', true, now());");
            Assert.Contains("PQRSD por vencer: prueba", await http.GetStringAsync("/api/dashboard"));
            await SqlOwnerAsync($"UPDATE pqrsd_expedientes SET estado = {(int)EstadoPqrsd.Respondida} WHERE id = '{caso}'");
            Assert.DoesNotContain("PQRSD por vencer: prueba", await http.GetStringAsync("/api/dashboard"));
            await using (var s2 = _factory.Services.CreateAsyncScope())
                await s2.ServiceProvider.GetRequiredService<PqrsdMantenimientoService>().AlertarPlazosAsync(CancellationToken.None);
            Assert.Equal(0L, await ContarAsync($"SELECT count(*) FROM alertas_copropiedad WHERE entidad_id = '{caso}' AND activa"));

            // ---- 6) El historial de la unidad tambien muestra los casos cerrados.
            await using (var s3 = _factory.Services.CreateAsyncScope())
            {
                s3.ServiceProvider.GetRequiredService<Propia.Application.Common.ITenantContext>().SetTenant(t.Id);
                var db3 = s3.ServiceProvider.GetRequiredService<PropiaDbContext>();
                db3.UnidadesPrivadas.Add(new UnidadPrivada { Id = unidad, TenantId = t.Id, Numero = "T9-901" });
                await db3.SaveChangesAsync();
            }
            await SqlOwnerAsync($"UPDATE pqrsd_expedientes SET estado = {(int)EstadoPqrsd.Cerrada}, archivado = true, unidad_privada_id = '{unidad}' WHERE id = '{caso}'");
            Assert.Contains(caso.ToString(), await http.GetStringAsync($"/api/historial/{(int)TipoEntidadHistorial.Unidad}/{unidad}"));
        }
        finally { await CleanAsync(new[] { t.Id }, new[] { p.Id }); }
    }

    private static async Task<HttpResponseMessage> SubirAsync(HttpClient http, Guid caso, Guid? respuesta, string nombre = "nota.pdf")
    {
        using var form = new MultipartFormDataContent();
        var archivo = new ByteArrayContent(Encoding.UTF8.GetBytes("%PDF-1.4 prueba %%EOF"));
        archivo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        form.Add(archivo, "file", nombre);
        if (respuesta is Guid r) form.Add(new StringContent(r.ToString()), "respuestaId");
        return await http.PostAsync($"/api/pqrsd/{caso}/adjuntos/upload", form);
    }
}
