using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Propia.Application.Common;
using Propia.Application.Comunicaciones;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Comunicaciones;
using Propia.Infrastructure.Jobs;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>Envio real de comunicados: programados, reintentos, sin duplicar, WhatsApp con autorizacion y archivos.</summary>
public partial class ComunicacionesFlowTests
{
    private static readonly TimeSpan Pasada = TimeSpan.FromSeconds(30);
    private static readonly CancellationToken Ct = CancellationToken.None;

    /// <summary>Correo saliente falso: anota lo enviado y falla con quien se le diga.</summary>
    private sealed class Correo : IEmailSender
    {
        public List<(string Para, string Asunto, string Html)> Enviados { get; } = new();
        public Func<string, bool> Falla { get; set; } = _ => false;
        public Task<EmailSendResult> SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            if (Falla(toEmail)) return Task.FromResult(new EmailSendResult(false, "buz\u00f3n lleno"));
            Enviados.Add((toEmail, subject, htmlBody));
            return Task.FromResult(new EmailSendResult(true, null));
        }
    }
    private readonly Correo _correo = new();
    private readonly FirmasFlowTests.StorageMemoria _storage = new();
    private readonly (IWhatsAppConnectorService Proxy, Falso<IWhatsAppConnectorService> Ctl) _wa = Falso<IWhatsAppConnectorService>.Crear();
    private static readonly IConfiguration Config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["App:PublicBaseUrl"] = "https://propia.test/" }).Build();

    private ComunicacionesService Servicio(PropiaDbContext db, ITenantContext ctx, IHostEnvironment? env = null)
        => new(db, ctx, _services.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(), _services.GetRequiredService<Propia.Application.Notificaciones.INotificacionDispatcher>(),
            _correo, _wa.Proxy, _storage, Config, env);

    private async Task<Guid> BorradorAsync(IComunicacionesService svc, string asunto = "Corte de agua")
    {
        var c = await svc.CrearBorradorAsync(new CrearBorradorRequest(null, TipoComunicadoBase.AvisoOperativo, asunto, "<p>Ma\u00f1ana no habr\u00e1 agua.</p><p>Gracias &amp; disculpas.</p>", null, false), Ct);
        await svc.AgregarSegmentoAsync(c.Id, new AgregarSegmentoRequest(TipoSegmento.Broadcast, "{}"), Ct);
        return c.Id;
    }

    private async Task SqlAsync(FormattableString sql)
    {
        await using var ctx = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext());
        await ctx.Database.ExecuteSqlAsync(sql);
    }

    [Fact]
    public async Task Un_programado_sale_a_su_hora_con_enlace_personal_y_uno_muy_atrasado_vuelve_a_borrador()
    {
        var t = await SeedTenantAsync("Com Hora");
        await SeedPersonaConApplicationUser(t);
        await SeedPersonaVinculadaAsync(t, "Ana", "Garcia", autoriza: false, whatsapp: null);
        await SeedPersonaVinculadaAsync(t, "Beto", "Lopez", autoriza: false, whatsapp: null);
        var (svc, db, _) = Build(t);
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7 aviso");
        var id = await BorradorAsync(svc);
        await svc.AdjuntarArchivoAsync(id, "aviso agua.pdf", pdf, Ct);
        var viejo = await BorradorAsync(svc, "Aviso viejo");
        foreach (var x in new[] { id, viejo }) await svc.EnviarAsync(x, new EnviarRequest(DateTimeOffset.UtcNow.AddHours(1)), Ct);

        // Antes de la hora no sale nada.
        Assert.Equal(new EnvioPendientesDto(0, 0, 0, 0, 0), await svc.ProcesarPendientesAsync(Pasada, Ct));
        Assert.Empty(_correo.Enviados);

        await SqlAsync($"UPDATE comunicados SET fecha_programada = now() - interval '1 minute' WHERE id = {id}");
        await SqlAsync($"UPDATE comunicados SET fecha_programada = now() - interval '3 days' WHERE id = {viejo}");
        Assert.Equal(new EnvioPendientesDto(1, 1, 2, 0, 1), await svc.ProcesarPendientesAsync(Pasada, Ct));

        var tokens = await db.ComunicadoDestinatarios.AsNoTracking().Where(d => d.ComunicadoId == id).Select(d => d.Token).ToListAsync();
        Assert.Equal(2, tokens.Distinct().Count());
        Assert.All(tokens, k => Assert.Single(_correo.Enviados, e => e.Html.Contains($"https://propia.test/c/{k}")));
        var ana = _correo.Enviados.Single(e => e.Para.StartsWith("ana.", StringComparison.Ordinal));
        Assert.Equal("Com Hora: Corte de agua", ana.Asunto);
        Assert.Contains("Hola Ana", ana.Html);
        Assert.Contains("aviso agua.pdf", ana.Html);
        Assert.Contains("habr&#225; agua. Gracias &amp; disculpas.", ana.Html);   // las etiquetas separan palabras

        var det = (await svc.GetComunicadoAsync(id, Ct))!;
        Assert.Equal((EstadoComunicado.Enviado, 2, 2, 0), (det.Estado, det.TotalDestinatarios!.Value, det.TotalEntregados!.Value, det.TotalFallidos!.Value));
        Assert.Equal((2, 0, 0), (det.Envio!.Correos, det.Envio.Whatsapps, det.Envio.Pendientes));
        var atras = (await svc.GetComunicadoAsync(viejo, Ct))!;
        Assert.Equal((EstadoComunicado.Borrador, (DateTimeOffset?)null), (atras.Estado, atras.FechaProgramada));
        var avisos = ((FakeNotificacionDispatcher)_services.GetRequiredService<Propia.Application.Notificaciones.INotificacionDispatcher>()).Enviadas;
        Assert.Contains(avisos, a => a.UsuarioDestinatarioId == _userId && a.Cuerpo.Contains("Aviso viejo") && a.Cuerpo.Contains("borrador"));
        Assert.Contains(avisos, a => a.UsuarioDestinatarioId == _userId && a.Cuerpo.Contains("2 de 2 personas"));

        // Otra pasada no repite nada, y el residente ve el archivo desde su enlace.
        Assert.Equal(new EnvioPendientesDto(0, 0, 0, 0, 0), await svc.ProcesarPendientesAsync(Pasada, Ct));
        Assert.Equal(2, _correo.Enviados.Count);
        var vista = (await svc.AbrirVistaPublicaAsync(tokens[0], DispositivoAcuse.Mobile, Ct))!;
        var va = Assert.Single(vista.Adjuntos);
        Assert.Equal(("aviso agua.pdf", $"/api/comunicaciones/c/{tokens[0]}/adjuntos/{va.Id}"), (va.NombreArchivo, va.UrlStorage));
        // El archivo lo entrega la app con el enlace personal; con otro enlace, o el de otro comunicado, no.
        Assert.Equal(pdf, (await svc.DescargarAdjuntoPublicoAsync(tokens[0], va.Id, Ct))!.Contenido);
        Assert.Null(await svc.DescargarAdjuntoPublicoAsync(Guid.NewGuid(), va.Id, Ct));
        Assert.Null(await svc.DescargarAdjuntoPublicoAsync(tokens[0], Guid.NewGuid(), Ct));
        Assert.Equal(pdf, (await svc.DescargarAdjuntoAsync(id, va.Id, Ct))!.Contenido);
        Assert.Null(await svc.DescargarAdjuntoAsync(viejo, va.Id, Ct));
        await CleanTenant(t);
    }

    [Fact]
    public async Task Un_correo_que_falla_se_reintenta_con_espera_y_al_final_queda_con_su_motivo()
    {
        var t = await SeedTenantAsync("Com Falla");
        await SeedPersonaConApplicationUser(t);
        await SeedPersonaVinculadaAsync(t, "Ana", "Garcia", autoriza: false, whatsapp: null);
        await SeedPersonaVinculadaAsync(t, "Beto", "Lopez", autoriza: false, whatsapp: null);
        var (svc, db, _) = Build(t);
        var id = await BorradorAsync(svc);
        _correo.Falla = p => p.StartsWith("beto.", StringComparison.Ordinal);
        await svc.EnviarAsync(id, new EnviarRequest(null), Ct);
        Assert.Equal(EstadoComunicado.Enviando, (await svc.GetComunicadoAsync(id, Ct))!.Estado);   // nunca dentro de la peticion
        Assert.Empty(_correo.Enviados);

        Assert.Equal((1, 1, 0), Resumen(await svc.ProcesarPendientesAsync(Pasada, Ct)));
        Assert.Equal((0, 0, 0), Resumen(await svc.ProcesarPendientesAsync(Pasada, Ct)));   // aun no toca reintentar
        for (var i = 0; i < 2; i++)
        {
            await SqlAsync($"UPDATE comunicado_destinatarios SET updated_at = now() - interval '11 minutes' WHERE comunicado_id = {id}");
            Assert.Equal((0, 1, i), Resumen(await svc.ProcesarPendientesAsync(Pasada, Ct)));
        }
        var det = (await svc.GetComunicadoAsync(id, Ct))!;
        Assert.Equal((EstadoComunicado.Enviado, 1, 1), (det.Estado, det.TotalEntregados!.Value, det.TotalFallidos!.Value));
        var sin = Assert.Single(det.Envio!.SinEntregar);
        Assert.Equal("Beto Lopez", sin.NombreCompleto);
        Assert.Contains("no lo acept", sin.Motivo);
        Assert.DoesNotContain("buz\u00f3n lleno", sin.Motivo);   // el detalle del servidor queda en el log
        Assert.Single(_correo.Enviados);

        // Reintentar solo al que no le llego no molesta a Ana.
        Assert.Equal(1, await svc.ReenviarAPendientesAsync(id, Ct, soloSinEntregar: true));
        Assert.Equal((0, 1, 0), Resumen(await svc.ProcesarPendientesAsync(Pasada, Ct)));
        Assert.Single(_correo.Enviados);
        await SqlAsync($"UPDATE comunicado_destinatarios SET intentos = 2, updated_at = now() - interval '11 minutes' WHERE comunicado_id = {id} AND correo = 1");
        Assert.Equal((0, 1, 1), Resumen(await svc.ProcesarPendientesAsync(Pasada, Ct)));

        // Reenviar: a los dos (nadie lo ha abierto), y ahora si le llega a Beto. Ana no cuenta como fallida si esta vez falla.
        _correo.Falla = p => p.StartsWith("ana.", StringComparison.Ordinal);
        Assert.Equal(2, await svc.ReenviarAPendientesAsync(id, Ct));
        Assert.Equal((1, 1, 0), Resumen(await svc.ProcesarPendientesAsync(Pasada, Ct)));
        Assert.Contains(_correo.Enviados, e => e.Para.StartsWith("beto.", StringComparison.Ordinal));
        await SqlAsync($"UPDATE comunicado_destinatarios SET intentos = 2, updated_at = now() - interval '11 minutes' WHERE comunicado_id = {id} AND intentos = 1 AND correo = 1");
        await svc.ProcesarPendientesAsync(Pasada, Ct);
        det = (await svc.GetComunicadoAsync(id, Ct))!;
        Assert.Equal((EstadoComunicado.Enviado, 2, 0), (det.Estado, det.TotalEntregados!.Value, det.TotalFallidos!.Value));

        // Uno que quedo tomado porque el proceso murio no se repite: queda fallido y el comunicado termina.
        await svc.ReenviarAPendientesAsync(id, Ct);
        await SqlAsync($"UPDATE comunicado_destinatarios SET correo = 2, fecha_entrega = NULL, estado_entrega = 1, updated_at = now() - interval '20 minutes' WHERE comunicado_id = {id}");
        var antes = _correo.Enviados.Count;
        Assert.Equal((0, 0, 1), Resumen(await svc.ProcesarPendientesAsync(Pasada, Ct)));
        Assert.Equal(antes, _correo.Enviados.Count);
        Assert.Contains("interrumpi", (await svc.GetComunicadoAsync(id, Ct))!.Envio!.SinEntregar[0].Motivo);
        await CleanTenant(t);

        static (int, int, int) Resumen(EnvioPendientesDto r) => (r.Enviados, r.Fallidos, r.Completados);
    }

    [Fact]
    public async Task Por_WhatsApp_solo_sale_con_plantilla_aprobada_numero_y_autorizacion()
    {
        var t = await SeedTenantAsync("Com WA");
        await SeedPersonaConApplicationUser(t);
        await SeedPersonaVinculadaAsync(t, "Ana", "Garcia", autoriza: true, whatsapp: "300 111 1111");
        await SeedPersonaVinculadaAsync(t, "Beto", "Lopez", autoriza: false, whatsapp: "+573002222222");
        await SeedPersonaVinculadaAsync(t, "Carla", "Mora", autoriza: true, whatsapp: null);
        await SqlAsync($"UPDATE personas SET email = NULL WHERE nombres = 'Carla' AND id IN (SELECT entidad_id FROM directorio_vinculos WHERE tenant_id = {t})");
        var (svc, db, _) = Build(t);
        var id = await BorradorAsync(svc);
        var p = await svc.PreviewDestinatariosAsync(id, Ct);
        Assert.Equal((2, 2, 0, 1), (p.Total, p.PorCorreo, p.PorWhatsapp, p.SinCanal));
        Assert.Contains("no tiene una l", p.AvisoWhatsapp);

        var linea = new WhatsAppLine { InstanceName = "com_test", Status = WhatsAppLineStatus.Connected, Provider = WhatsAppProvider.YCloud };
        db.WhatsAppLines.Add(linea);
        await db.SaveChangesAsync();
        Assert.Contains("propia_comunicado", (await svc.PreviewDestinatariosAsync(id, Ct)).AvisoWhatsapp);
        db.PlantillasWhatsApp.Add(new PlantillaWhatsApp { Name = PlantillaComunicado.Nombre, Language = "es", Cuerpo = "{{1}} {{2}} {{3}} {{4}}", WhatsAppLineId = linea.Id, Estado = PlantillaWaEstado.Approved, Activa = true });
        await db.SaveChangesAsync();
        p = await svc.PreviewDestinatariosAsync(id, Ct);
        Assert.Equal((2, 2, 1, 1, (string?)null), (p.Total, p.PorCorreo, p.PorWhatsapp, p.SinCanal, p.AvisoWhatsapp));

        _wa.Ctl.Metodos["SendTemplateAsync"] = _ => Task.FromResult(new LineSendResult(true, null));
        await svc.EnviarAsync(id, new EnviarRequest(null), Ct);
        await svc.ProcesarPendientesAsync(Pasada, Ct);
        var args = Assert.Single(_wa.Ctl.Llamadas, l => l.Metodo == "SendTemplateAsync").Args!;
        Assert.Equal((linea.Id, "573001111111", PlantillaComunicado.Nombre), ((Guid)args[0]!, (string)args[1]!, (string)args[2]!));
        var vars = (IReadOnlyList<string>)args[4]!;
        Assert.Equal(new[] { "Ana", "Com WA", "Corte de agua" }, vars.Take(3));
        Assert.StartsWith("https://propia.test/c/", vars[3]);
        var det = (await svc.GetComunicadoAsync(id, Ct))!;
        Assert.Equal((2, 1, 2), (det.Envio!.Correos, det.Envio.Whatsapps, det.TotalEntregados!.Value));

        await SqlAsync($"DELETE FROM plantillas_whatsapp WHERE tenant_id = {t}");
        await SqlAsync($"DELETE FROM whats_app_lines WHERE tenant_id = {t}");
        await CleanTenant(t);
    }

    [Fact]
    public async Task El_job_envia_en_cada_copropiedad_solo_lo_suyo_y_en_desarrollo_no_sale_nada()
    {
        var (a, b) = (await SeedTenantAsync("Com Job A"), await SeedTenantAsync("Com Job B"));
        await SeedPersonaConApplicationUser(a);
        await SeedPersonaVinculadaAsync(a, "Ana", "Garcia", autoriza: false, whatsapp: null);
        await SeedPersonaVinculadaAsync(b, "Berta", "Ruiz", autoriza: false, whatsapp: null);
        var (svcA, _, _) = Build(a);
        await svcA.EnviarAsync(await BorradorAsync(svcA), new EnviarRequest(null), Ct);
        var (svcB, _, _) = Build(b);
        await svcB.EnviarAsync(await BorradorAsync(svcB), new EnviarRequest(null), Ct);

        async Task CorrerAsync(IHostEnvironment? env)
        {
            using var scope = _services.CreateScope();
            var ctx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
            var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
            await new EnvioComunicadosJob(db, ctx, Servicio(db, ctx, env), NullLogger<EnvioComunicadosJob>.Instance).EjecutarAsync(Ct);
        }
        await CorrerAsync(null);
        Assert.Equal(new[] { ("ana", "Com Job A: Corte de agua"), ("berta", "Com Job B: Corte de agua") }, _correo.Enviados.Select(e => (e.Para.Split('.')[0], e.Asunto)).OrderBy(x => x.Item1));

        // En desarrollo el correo es real y las copias traen residentes reales: el flujo termina sin enviar.
        var (svc2, _, _) = Build(a);
        var id = await BorradorAsync(svc2, "Prueba de desarrollo");
        await svc2.EnviarAsync(id, new EnviarRequest(null), Ct);
        await CorrerAsync(new Desarrollo());
        Assert.Equal(2, _correo.Enviados.Count);
        Assert.Equal(EstadoComunicado.Enviado, (await Build(a).svc.GetComunicadoAsync(id, Ct))!.Estado);
        await CleanTenant(b);
        await CleanTenant(a);
    }

    private sealed class Desarrollo : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "t";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public async Task Los_adjuntos_se_validan_por_contenido_y_no_se_tocan_despues_de_enviar()
    {
        var t = await SeedTenantAsync("Com Adj");
        await SeedPersonaConApplicationUser(t);
        await SeedPersonaVinculadaAsync(t, "Ana", "Garcia", autoriza: false, whatsapp: null);
        var (svc, _, _) = Build(t);
        var id = await BorradorAsync(svc);
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7 x");
        async Task<string> Error(byte[] c, string n = "a.pdf") => (await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AdjuntarArchivoAsync(id, n, c, Ct))).Message;
        Assert.Contains("PDF, JPG o PNG", await Error(Encoding.ASCII.GetBytes("<script>alert(1)</script>")));   // el nombre no enga\u00f1a
        Assert.Contains("10 MB", await Error(pdf.Concat(new byte[ArchivoComunicado.MaxBytes]).ToArray()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AgregarAdjuntoAsync(id, new CrearAdjuntoRequest("x.pdf", "application/pdf", 10, "javascript:alert(1)"), Ct));
        for (var i = 0; i < 5; i++) await svc.AdjuntarArchivoAsync(id, $@"C:\docs\f{i}.pdf", pdf, Ct);
        Assert.Contains("5 adjuntos", await Error(pdf));
        var adj = (await svc.GetComunicadoAsync(id, Ct))!.Adjuntos;
        Assert.Equal(new[] { "f0.pdf", "f1.pdf", "f2.pdf", "f3.pdf", "f4.pdf" }, adj.Select(a => a.NombreArchivo));
        Assert.True(await svc.RemoverAdjuntoAsync(id, adj[4].Id, Ct));

        // Sin destinatarios con correo ni WhatsApp no se puede programar.
        var solo = await svc.CrearBorradorAsync(new CrearBorradorRequest(null, TipoComunicadoBase.Circular, "Solo en mora", "<p>Texto de prueba del aviso.</p>", null, false), Ct);
        await svc.AgregarSegmentoAsync(solo.Id, new AgregarSegmentoRequest(TipoSegmento.EstadoCuenta, "{\"estado\":\"en_mora\"}"), Ct);
        Assert.Contains("Ninguno de los destinatarios", (await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EnviarAsync(solo.Id, new EnviarRequest(DateTimeOffset.UtcNow.AddDays(1)), Ct))).Message);

        await svc.EnviarAsync(id, new EnviarRequest(null), Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AdjuntarArchivoAsync(id, "tarde.pdf", pdf, Ct));
        await svc.ProcesarPendientesAsync(Pasada, Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AdjuntarArchivoAsync(id, "tarde.pdf", pdf, Ct));
        await CleanTenant(t);
    }
}
