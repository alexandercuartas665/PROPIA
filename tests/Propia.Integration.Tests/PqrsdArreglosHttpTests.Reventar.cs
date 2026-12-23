using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Propia.Api.Mcp;
using Propia.Application.Cierre;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Application.Common;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// "Reventar" el modulo (2026-12-11): lo que nadie habia probado. Cerrar arrastrando, reabrir de verdad, numeros de
/// radicado repetidos, fechas futuras, personas de otra copropiedad, catalogos que no se pueden vaciar, el agente de
/// WhatsApp y la automatizacion de PQRSD sin atender.
/// </summary>
public partial class PqrsdArreglosHttpTests
{
    private const string TextoCaso = "Caso de prueba para reventar el modulo completo.";

    private async Task<(Tenant t, Persona p, HttpClient http, Guid cat)> CopropiedadAsync(IServiceProvider sp, string nombre)
    {
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var db = sp.GetRequiredService<PropiaDbContext>();
        var tenant = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.ConAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var (email, p) = await CrearUsuarioAsync(um, db, "Admin", "Reventar");
        await SqlTenantAsync(db, tenant.Id, $@"
            INSERT INTO usuarios_tenant (id, tenant_id, persona_id, rol, estado, created_at) VALUES ('{Guid.NewGuid()}', '{tenant.Id}', '{p.Id}', 'Administrador', 1, now());");
        var http = await LoginAsync(email, tenant.Id);
        var cat = (await http.GetFromJsonAsync<List<JsonElement>>("/api/pqrsd/categorias"))![0].GetProperty("id").GetGuid();
        return (tenant, p, http, cat);
    }

    private static async Task<JsonElement> RadicarOkAsync(HttpClient http, TipoPqrsd tipo, Guid cat)
    {
        var r = await http.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(tipo, cat, TextoCaso, false, null));
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task RechazadoAsync(Task<HttpResponseMessage> llamada, string dice)
    {
        var r = await llamada;
        var cuerpo = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.BadRequest, $"{(int)r.StatusCode}: {cuerpo}");
        var error = JsonDocument.Parse(cuerpo).RootElement.GetProperty("error").GetString();
        Assert.Contains(dice, error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Reventar_cerrar_arrastrando_reabrir_tipo_y_radicado_repetido()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var (t, p, http, cat) = await CopropiedadAsync(scope.ServiceProvider, "CP Reventar A");
        try
        {
            var caso = (await RadicarOkAsync(http, TipoPqrsd.Queja, cat)).GetProperty("id").GetGuid();
            Task<JsonElement> DetalleAsync() => http.GetFromJsonAsync<JsonElement>($"/api/pqrsd/{caso}");
            var columnas = await http.GetFromJsonAsync<List<PqrsdEstadoDto>>("/api/pqrsd/estados") ?? new();
            var final = columnas.First(c => c.EsTerminal || c.SemanticaLegal == EstadoPqrsd.Cerrada);
            var abierta = columnas.First(c => c.SemanticaLegal == EstadoPqrsd.EnGestion);

            // 1) Arrastrar a una columna final no cierra: falta motivo y respuesta.
            await RechazadoAsync(http.PutAsJsonAsync($"/api/pqrsd/{caso}/mover", new MoverExpedienteEstadoRequest(final.Id)), "Cerrar caso");
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE id = '{caso}' AND fecha_cierre IS NULL AND estado = {(int)EstadoPqrsd.Recibida}"));

            // 2) Cerrar bien y reabrir: vuelve a trabajarse, sin restos del cierre, y queda en el historial.
            async Task CerrarAsync()
            {
                var motivo = (await http.GetFromJsonAsync<List<MotivoCierreDto>>("/api/cierre/motivos?modulo=pqrsd"))!.First(m => m.Clasificacion != ClasificacionCierre.ViaInternaAgotada);
                var r = await http.PutAsJsonAsync($"/api/pqrsd/{caso}/cerrar", new CerrarDefinitivoRequest("Respuesta definitiva del caso.", motivo.Id));
                Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
            }
            await CerrarAsync();
            await RechazadoAsync(http.PutAsJsonAsync($"/api/pqrsd/{caso}/actualizar", new ActualizarExpedienteRequest(null, null, null, null, null, TipoId: (await http.GetFromJsonAsync<List<PqrsdTipoDto>>("/api/pqrsd/tipos"))!.First(q => q.Legal == TipoPqrsd.Reclamo).Id)), "cerrado");
            var re = await http.PutAsync($"/api/pqrsd/{caso}/archivar?archivar=false", null);
            Assert.True(re.IsSuccessStatusCode, await re.Content.ReadAsStringAsync());
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes x JOIN pqrsd_estados e ON e.id = x.estado_id WHERE x.id = '{caso}' AND NOT x.archivado AND x.fecha_cierre IS NULL AND x.motivo_cierre_id IS NULL AND x.estado = {(int)EstadoPqrsd.EnGestion} AND e.semantica_legal = {(int)EstadoPqrsd.EnGestion}"));
            Assert.Contains("reabierto", (await DetalleAsync()).GetProperty("historial").GetRawText());
            // Reabierto se puede volver a cerrar, y arrastrandolo a una columna abierta tambien se reabre.
            await CerrarAsync();
            var mv = await http.PutAsJsonAsync($"/api/pqrsd/{caso}/mover", new MoverExpedienteEstadoRequest(abierta.Id));
            Assert.True(mv.IsSuccessStatusCode, await mv.Content.ReadAsStringAsync());
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE id = '{caso}' AND NOT archivado AND fecha_cierre IS NULL AND estado_id = '{abierta.Id}'"));

            // 3) Corregir el tipo recalcula el plazo y queda dicho.
            var reclamo = (await http.GetFromJsonAsync<List<PqrsdTipoDto>>("/api/pqrsd/tipos"))!.First(q => q.Legal == TipoPqrsd.Reclamo);
            await http.PutAsJsonAsync($"/api/pqrsd/tipos/{reclamo.Id}", new GuardarTipoPqrsdRequest(reclamo.Nombre, 40, 5, reclamo.NivelUrgencia, reclamo.Legal, reclamo.Color));
            var vence = (await DetalleAsync()).GetProperty("fechaVencimiento").GetString();
            var up = await http.PutAsJsonAsync($"/api/pqrsd/{caso}/actualizar", new ActualizarExpedienteRequest(null, null, null, null, null, TipoId: reclamo.Id));
            Assert.True(up.IsSuccessStatusCode, await up.Content.ReadAsStringAsync());
            var d = await DetalleAsync();
            Assert.Equal((int)TipoPqrsd.Reclamo, d.GetProperty("tipo").GetInt32());
            Assert.True(string.CompareOrdinal(d.GetProperty("fechaVencimiento").GetString(), vence) > 0);
            Assert.Contains("Tipo:", d.GetProperty("historial").GetRawText());

            // 4) Fecha de recibido futura: no.
            var manana = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
            await RechazadoAsync(http.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(TipoPqrsd.Queja, cat, TextoCaso, false, null, FechaRecibido: manana)), "futura");

            // 5) Bajar el "proximo numero" a uno usado ya no bloquea la radicacion.
            var cfg = (await http.GetFromJsonAsync<PqrsdConsecutivoConfigDto>("/api/pqrsd/config/consecutivos"))!;
            var pc = await http.PutAsJsonAsync("/api/pqrsd/config/consecutivos", cfg with { ExpedienteProximo = 1, ExpedientePrefijo = "PREFIJO-DEMASIADO-LARGO", ExpedientePadding = 10 });
            Assert.True(pc.IsSuccessStatusCode, await pc.Content.ReadAsStringAsync());
            var n1 = (await RadicarOkAsync(http, TipoPqrsd.Queja, cat)).GetProperty("numeroRadicado").GetString();
            pc = await http.PutAsJsonAsync("/api/pqrsd/config/consecutivos", (await http.GetFromJsonAsync<PqrsdConsecutivoConfigDto>("/api/pqrsd/config/consecutivos"))! with { ExpedienteProximo = 1 });
            Assert.True(pc.IsSuccessStatusCode);
            var n2 = (await RadicarOkAsync(http, TipoPqrsd.Queja, cat)).GetProperty("numeroRadicado").GetString();
            Assert.NotEqual(n1, n2);
            Assert.True(n2!.Length <= 30);

            // 6) Cuatro radicaciones al mismo tiempo: cuatro numeros distintos.
            var juntos = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RadicarOkAsync(http, TipoPqrsd.Queja, cat)));
            Assert.Equal(4, juntos.Select(j => j.GetProperty("numeroRadicado").GetString()).Distinct().Count());
        }
        finally { await CleanAsync(new[] { t.Id }, new[] { p.Id }); }
    }

    [Fact]
    public async Task Reventar_catalogos_que_no_se_pueden_vaciar_y_textos_largos()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var (t, p, http, cat) = await CopropiedadAsync(scope.ServiceProvider, "CP Reventar B");
        try
        {
            // Etapa base: no se borra, y lo dice en cristiano.
            var columnas = await http.GetFromJsonAsync<List<PqrsdEstadoDto>>("/api/pqrsd/estados") ?? new();
            await RechazadoAsync(http.DeleteAsync($"/api/pqrsd/estados/{columnas.First(c => c.SemanticaLegal == EstadoPqrsd.Recibida).Id}"), "etapa base");

            // Categorias: repetida no; y siempre queda al menos una activa.
            var cats = await http.GetFromJsonAsync<List<PqrsdCategoriaDto>>("/api/pqrsd/categorias") ?? new();
            await RechazadoAsync(http.PutAsJsonAsync($"/api/pqrsd/categorias/{cats[0].Id}", new ActualizarCategoriaRequest(cats[1].Nombre, true, 0, null)), "Ya existe");
            foreach (var c in cats.Skip(1))
                await http.PutAsJsonAsync($"/api/pqrsd/categorias/{c.Id}", new ActualizarCategoriaRequest(c.Nombre, false, c.Orden, c.Color));
            await RechazadoAsync(http.PutAsJsonAsync($"/api/pqrsd/categorias/{cats[0].Id}", new ActualizarCategoriaRequest(cats[0].Nombre, false, 0, null)), "al menos una");

            // Motivos: siempre queda uno; y el que ya se uso se desactiva en vez de reventar.
            await http.GetStringAsync("/api/cierre/motivos?modulo=pqrsd");   // siembra los de fabrica
            var motivo = await (await http.PostAsJsonAsync("/api/cierre/motivos?modulo=pqrsd", new GuardarMotivoCierreRequest("Radicada por error", ClasificacionCierre.CierreCorrecto))).Content.ReadFromJsonAsync<MotivoCierreDto>();
            await RechazadoAsync(http.PostAsJsonAsync("/api/cierre/motivos?modulo=pqrsd", new GuardarMotivoCierreRequest("Radicada por error", ClasificacionCierre.CierreCorrecto)), "Ya existe");
            await RechazadoAsync(http.PostAsJsonAsync("/api/cierre/motivos?modulo=pqrsd", new GuardarMotivoCierreRequest(new string('x', 200), ClasificacionCierre.CierreCorrecto)), "largo");
            var caso = (await RadicarOkAsync(http, TipoPqrsd.Queja, cats[0].Id)).GetProperty("id").GetGuid();
            Assert.True((await http.PutAsJsonAsync($"/api/pqrsd/{caso}/cerrar", new CerrarDefinitivoRequest("Se cierra porque se radico por error.", motivo!.Id))).IsSuccessStatusCode);
            Assert.True((await http.DeleteAsync($"/api/cierre/motivos/{motivo.Id}")).IsSuccessStatusCode);
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM motivos_cierre WHERE id = '{motivo.Id}' AND NOT activo"));

            // Plazos absurdos se acotan.
            var tipo = (await http.GetFromJsonAsync<List<PqrsdTipoDto>>("/api/pqrsd/tipos"))![0];
            await http.PutAsJsonAsync($"/api/pqrsd/tipos/{tipo.Id}", new GuardarTipoPqrsdRequest(tipo.Nombre, 999999, 5, tipo.NivelUrgencia, tipo.Legal, tipo.Color));
            Assert.Equal(365, (await http.GetFromJsonAsync<List<PqrsdTipoDto>>("/api/pqrsd/tipos"))!.First(x => x.Id == tipo.Id).DiasHabiles);

            // Un texto que no cabe: 400 con explicacion, nunca error 500.
            var largo = await http.PutAsJsonAsync($"/api/pqrsd/tipos/{tipo.Id}", new GuardarTipoPqrsdRequest(new string('y', 400), 10, 5, tipo.NivelUrgencia, tipo.Legal, tipo.Color));
            Assert.Equal(HttpStatusCode.BadRequest, largo.StatusCode);
            var rta = await http.PutAsJsonAsync($"/api/pqrsd/{caso}/archivar", new { });
            Assert.NotEqual(HttpStatusCode.InternalServerError, rta.StatusCode);
            var otro = (await RadicarOkAsync(http, TipoPqrsd.Queja, cats[0].Id)).GetProperty("id").GetGuid();
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/api/pqrsd/{otro}/cerrar", new CerrarDefinitivoRequest(new string('z', 9000)))).StatusCode);
        }
        finally { await CleanAsync(new[] { t.Id }, new[] { p.Id }); }
    }

    [Fact]
    public async Task Reventar_dos_copropiedades_agente_de_whatsapp_y_automatizacion()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var (t1, p1, http1, cat1) = await CopropiedadAsync(sp, "CP Reventar C1");
        var (t2, p2, http2, cat2) = await CopropiedadAsync(sp, "CP Reventar C2");
        var vecino = new Persona { TipoDocumento = TipoDocumento.CC, Documento = $"V{Guid.NewGuid():N}"[..18], Nombres = "Vecina", Apellidos = "Deotra", Telefono = "3009998877" };
        try
        {
            var db = sp.GetRequiredService<PropiaDbContext>();
            db.Personas.Add(vecino);
            await db.SaveChangesAsync();
            var ajeno = (await RadicarOkAsync(http2, TipoPqrsd.Queja, cat2)).GetProperty("id").GetGuid();

            // ---- Aislamiento: desde la copropiedad 1 no se ve ni se toca nada de la 2.
            Assert.Equal(HttpStatusCode.NotFound, (await http1.GetAsync($"/api/pqrsd/{ajeno}")).StatusCode);
            Assert.DoesNotContain(ajeno.ToString(), await http1.GetStringAsync("/api/pqrsd/bandeja"));
            foreach (var (verbo, ruta, cuerpo) in new (string, string, object)[]
            {
                ("PUT", "actualizar", new ActualizarExpedienteRequest(null, null, null, null, p1.Id)), ("PUT", "cerrar", new CerrarDefinitivoRequest("Intento desde otra copropiedad.")),
                ("PUT", "responder", new { texto = "Intento desde otra copropiedad." }), ("PUT", "prorroga", new AmpliarPlazoRequest(5, "Intento ajeno al conjunto")),
                ("POST", "actividad", new ReportarActividadPqrsdRequest("Hola desde afuera")), ("POST", "generar-tarea", new { }), ("POST", "compartir", new { })
            })
            {
                var r = verbo == "PUT" ? await http1.PutAsJsonAsync($"/api/pqrsd/{ajeno}/{ruta}", cuerpo) : await http1.PostAsJsonAsync($"/api/pqrsd/{ajeno}/{ruta}", cuerpo);
                Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"{ruta}: {(int)r.StatusCode}");
            }
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE id = '{ajeno}' AND estado = {(int)EstadoPqrsd.Recibida} AND tarea_id IS NULL AND asignado_persona_id IS NULL"));
            // Una persona de otra copropiedad no sirve de solicitante.
            await RechazadoAsync(http1.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(TipoPqrsd.Queja, cat1, TextoCaso, false, null, RadicadorPersonaId: p2.Id)), "no pertenece");
            await RechazadoAsync(http1.PostAsJsonAsync("/api/pqrsd", new RadicarPqrsdRequest(TipoPqrsd.Queja, cat1, TextoCaso, false, null, UnidadPrivadaId: Guid.NewGuid())), "unidad");

            // ---- Agente de WhatsApp: propone sin guardar nada, y despues radica de verdad.
            await using var s2 = _factory.Services.CreateAsyncScope();
            var tc = s2.ServiceProvider.GetRequiredService<ITenantContext>();
            tc.SetTenant(t1.Id);
            var db2 = s2.ServiceProvider.GetRequiredService<PropiaDbContext>();
            var unidad = new UnidadPrivada { TenantId = t1.Id, Numero = "T1-101" };
            db2.UnidadesPrivadas.Add(unidad);
            db2.UnidadPersonas.Add(new UnidadPersona { TenantId = t1.Id, UnidadId = unidad.Id, PersonaId = vecino.Id, Rol = RolUnidadPersona.Residente, Activo = true });
            await db2.SaveChangesAsync();
            var pqrsd = s2.ServiceProvider.GetRequiredService<IPqrsdService>();
            var call = s2.ServiceProvider.GetRequiredService<IAgentCallContext>();
            call.Set("+57 300 999 8877", null);
            var antes = await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE tenant_id = '{t1.Id}'");
            var prop = await PqrsdAgenteTools.CrearPqr(pqrsd, db2, tc, call, "Queja", "Hay mucho ruido en el piso de arriba todas las noches.", default, dryRun: true);
            Assert.True(prop.Exito, prop.Mensaje);
            Assert.Equal(antes, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE tenant_id = '{t1.Id}'"));
            var real = await PqrsdAgenteTools.CrearPqr(pqrsd, db2, tc, call, "Queja", "Hay mucho ruido en el piso de arriba todas las noches.", default, dryRun: false);
            Assert.True(real.Exito, real.Mensaje);
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE tenant_id = '{t1.Id}' AND radicador_persona_id = '{vecino.Id}' AND unidad_privada_id = '{unidad.Id}'"));
            // Y el agente puede consultar su estado.
            Assert.True((await PqrsdAgenteTools.EstadoPqr(pqrsd, db2, tc, call, s2.ServiceProvider.GetRequiredService<Propia.Application.UsuariosAccesos.IRolesService>(), HttpDe("sub", Propia.Infrastructure.InfraestructuraIa.AgentDispatcher.DispatcherServiceUserId), default)).ToString()!.Contains("PQRSD", StringComparison.OrdinalIgnoreCase));

            // Desde la app, una persona sin rol en la copropiedad no lo ve.
            var numero = await db2.PqrsdExpedientes.Where(x => x.RadicadorPersonaId == vecino.Id).Select(x => x.NumeroRadicado).FirstAsync();
            var ajena = await PqrsdAgenteTools.EstadoPqr(pqrsd, db2, tc, s2.ServiceProvider.GetRequiredService<IAgentCallContext>(), s2.ServiceProvider.GetRequiredService<Propia.Application.UsuariosAccesos.IRolesService>(), HttpDe("persona_id", Guid.NewGuid()), default, numero);
            Assert.False(ajena.Encontrado);
            Assert.Contains("no tiene permiso", ajena.Mensaje);

            // ---- Automatizacion "PQRSD sin atender": una tarea por caso, una sola vez.
            db2.AutomationRules.Add(new AutomationRule { TenantId = t1.Id, Name = "Sin atender", Trigger = AutomationTrigger.PqrsSinRespuesta, Action = AutomationAction.CrearTarea, ThresholdMinutes = 60, IsActive = true });
            await db2.SaveChangesAsync();
            await SqlOwnerAsync($"UPDATE pqrsd_expedientes SET created_at = now() - interval '3 hours' WHERE tenant_id = '{t1.Id}'");
            var auto = s2.ServiceProvider.GetRequiredService<IAutomationService>();
            await auto.RunNowAsync();
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM pqrsd_expedientes WHERE tenant_id = '{t1.Id}' AND tarea_id IS NOT NULL"));
            await auto.RunNowAsync();
            Assert.Equal(1L, await ContarAsync($"SELECT count(*) FROM tareas WHERE tenant_id = '{t1.Id}'"));
        }
        finally { await CleanAsync(new[] { t1.Id, t2.Id }, new[] { p1.Id, p2.Id, vecino.Id }); }
    }

    private static Microsoft.AspNetCore.Http.IHttpContextAccessor HttpDe(string claim, Guid valor) => new Microsoft.AspNetCore.Http.HttpContextAccessor
    {
        HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[] { new System.Security.Claims.Claim(claim, valor.ToString()) }, "prueba"))
        }
    };
}
