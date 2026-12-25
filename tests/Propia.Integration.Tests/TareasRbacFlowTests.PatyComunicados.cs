using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Propia.Api.Mcp;
using Propia.Application.Common;
using Propia.Application.Comunicaciones;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Notificaciones;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Comunicaciones;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>Paty carga un PDF adjunto como comunicado y lo programa: pregunta lo que falta, propone y solo guarda al confirmar.</summary>
public partial class TareasRbacFlowTests
{
    [Fact]
    public async Task Paty_carga_un_pdf_como_comunicado_y_lo_programa()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var tenant = new Tenant { Nombre = "CP Paty Comunicados", Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();
        var (_, adm) = await CrearUsuarioAsync(um, db, "Lina", "Avisos");
        var (_, vig) = await CrearUsuarioAsync(um, db, "Victor", "Porton");
        await db.Personas.Where(p => p.Id == adm.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Email, $"lina.{adm.Id:N}@example.test"));
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, adm.Id, "Administrador");
        await InsertUsuarioTenantConRLSAsync(db, tenant.Id, vig.Id, "Vigilante");
        Guid usuario = Guid.NewGuid(), ajeno = Guid.NewGuid();
        var storage = new FirmasFlowTests.StorageMemoria();
        var ct = CancellationToken.None;

        async Task<T> En<T>(Guid quien, Guid user, Func<IServiceProvider, IHttpContextAccessor, IComunicacionesService, IPatyContextoService, Task<T>> f)
        {
            await using var s = _factory.Services.CreateAsyncScope();
            var tc = s.ServiceProvider.GetRequiredService<ITenantContext>();
            tc.SetTenant(tenant.Id);
            var d = s.ServiceProvider.GetRequiredService<PropiaDbContext>();
            var http = new HttpFijo { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("persona_id", quien.ToString()), new Claim("user_id", user.ToString()) }, "test")) } };
            var svc = new ComunicacionesService(d, tc, http, s.ServiceProvider.GetRequiredService<INotificacionDispatcher>(), storage: storage,
                config: new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["App:PublicBaseUrl"] = "https://propia.test" }).Build());
            return await f(s.ServiceProvider, http, svc, new AsistentePatyService(d, tc, null!, storage: storage));
        }
        Task<T> Db<T>(Func<PropiaDbContext, Task<T>> f) => En(adm.Id, usuario, (p, _, _, _) => f(p.GetRequiredService<PropiaDbContext>()));

        // La administradora es la unica del directorio (con correo); su PDF queda adjunto a la conversacion, original incluido.
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7 circular del corte de agua");
        Task<Guid> Adjuntar(Guid user, byte[] c, string nombre, bool sinTexto = false) => En(adm.Id, user, async (p, _, _, paty) =>
        {
            var d = p.GetRequiredService<PropiaDbContext>();
            var conv = new PatyConversacion { TenantId = tenant.Id, UsuarioId = user, Titulo = "aviso", ActividadAt = DateTimeOffset.UtcNow };
            d.Add(conv);
            await d.SaveChangesAsync();
            return (await paty.AdjuntarAsync(user, conv.Id, nombre, "application/octet-stream", c, sinTexto ? null : "Corte de agua el lunes", ct, sinTexto))!.Id;
        });
        await Db(async d =>
        {
            d.DirectorioVinculos.Add(new DirectorioVinculo { TenantId = tenant.Id, EntidadTipo = EntidadDirectorio.Persona, EntidadId = adm.Id, FechaDesde = new DateOnly(2026, 1, 1), Estado = EstadoVinculo.Activo });
            return await d.SaveChangesAsync();
        });
        var archivo = await Adjuntar(usuario, pdf, "circular.pdf");
        var afiche = await Adjuntar(usuario, new byte[] { 0x89, 0x50, 0x4E, 0x47, 9 }, "afiche.png", sinTexto: true);
        var word = await Adjuntar(usuario, Encoding.ASCII.GetBytes("PK word"), "nota.docx");
        var deOtro = await Adjuntar(ajeno, pdf, "ajeno.pdf");

        const string texto = "El lunes no habr\u00e1 agua entre 8 y 12.\n\nGuarda agua con tiempo & cuida el consumo.";
        var manana = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).AddDays(1);
        var cuando = $"{manana:yyyy-MM-dd} 08:00";
        Task<ResultadoCreacionMcp> Crear(bool dryRun, string? envio, string[]? para, Guid? quien = null, params Guid[] adjuntos) => En(quien ?? adm.Id, usuario, (p, h, svc, paty) =>
            ComunicadosEquipoTools.Crear(svc, paty, p.GetRequiredService<PropiaDbContext>(), p.GetRequiredService<ITenantContext>(), p.GetRequiredService<IRolesService>(), h,
                "Corte de agua", texto, ct, para?.ToList(), envio, adjuntos.ToList(), "Aviso operativo", dryRun: dryRun));
        async Task Falla(string motivo, Task<ResultadoCreacionMcp> r) { var x = await r; Assert.False(x.Exito, x.Mensaje); Assert.Contains(motivo, x.Mensaje); }

        await Falla("no tiene permiso", Crear(false, cuando, new[] { "todos" }, vig.Id, archivo));
        await Falla("Falta saber cuando", Crear(true, null, new[] { "todos" }, null, archivo));
        await Falla("Falta saber a quien", Crear(true, cuando, null, null, archivo));
        await Falla("preguntala", Crear(true, $"{manana:yyyy-MM-dd}", new[] { "todos" }, null, archivo));
        await Falla("ya paso", Crear(true, "2026-01-05 08:00", new[] { "todos" }, null, archivo));
        await Falla("No existe la torre", Crear(true, cuando, new[] { "torre 7" }, null, archivo));
        await Falla("no le llegaria a nadie", Crear(true, cuando, new[] { "en mora" }, null, archivo));
        await Falla("no esta adjunto", Crear(true, cuando, new[] { "todos" }, null, deOtro));
        await Falla("nota.docx", Crear(true, cuando, new[] { "todos" }, null, word));

        // La propuesta trae todo lo que la persona tiene que revisar y no guarda nada.
        var prop = await Crear(true, cuando, new[] { "todos" }, null, archivo, afiche);
        Assert.True(prop.Exito, prop.Mensaje);
        foreach (var x in new[] { "Toda la comunidad", "1 personas (1 por correo, 0 por WhatsApp)", "a las 8:00", "por WhatsApp no sale" }) Assert.Contains(x, prop.Mensaje);
        Assert.Contains("circular.pdf", JsonSerializer.Serialize(prop.Recurso));
        Assert.Equal(0, await Db(d => d.Comunicados.CountAsync()));

        var ok = await Crear(false, cuando, new[] { "todos" }, null, archivo, afiche);
        Assert.True(ok.Exito, ok.Mensaje);
        var c = await Db(d => d.Comunicados.AsNoTracking().Include(x => x.Adjuntos).Include(x => x.Segmentos).SingleAsync());
        Assert.Equal((EstadoComunicado.Programado, TipoComunicadoBase.AvisoOperativo, usuario), (c.Estado, c.TipoComunicado, c.CreadoPorUsuarioId));
        Assert.Equal(new DateTimeOffset(manana.Year, manana.Month, manana.Day, 13, 0, 0, TimeSpan.Zero), c.FechaProgramada);   // 8:00 en Colombia
        Assert.Equal(TipoSegmento.Broadcast, Assert.Single(c.Segmentos).TipoSegmento);
        Assert.Contains("<p>Guarda agua con tiempo &amp; cuida el consumo.</p>", c.CuerpoHtml);
        Assert.Equal(new[] { "afiche.png", "circular.pdf" }, c.Adjuntos.Select(a => a.NombreArchivo).OrderBy(n => n));
        // Es una copia del original: quitar el archivo del chat no la rompe.
        var url = c.Adjuntos.Single(a => a.NombreArchivo == "circular.pdf").UrlStorage;
        await En(adm.Id, usuario, async (p, _, _, paty) => await paty.QuitarAdjuntoAsync(usuario, await p.GetRequiredService<PropiaDbContext>().PatyAdjuntos.Where(a => a.Id == archivo).Select(a => a.ConversacionId).SingleAsync(), archivo, ct));
        Assert.Equal(pdf, await storage.DownloadAsync(url["/uploads/".Length..], ct));
        await Falla("no esta adjunto", Crear(true, cuando, new[] { "todos" }, null, archivo));

        // Confirmar dos veces no lo duplica; en borrador no exige destinatarios ni fecha.
        await Falla("Ya creaste un comunicado", Crear(false, cuando, new[] { "todos" }, null, afiche));
        await Db(d => d.Comunicados.ExecuteUpdateAsync(s => s.SetProperty(x => x.Asunto, "Otro asunto")));
        Assert.Contains("borrador", (await Crear(false, "borrador", null, null, afiche)).Mensaje);
        Assert.Equal(1, await Db(d => d.Comunicados.CountAsync(x => x.Estado == EstadoComunicado.Borrador)));
    }
}
