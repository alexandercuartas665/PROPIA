using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Propia.Application.Asambleas;
using Propia.Application.Common;
using Propia.Application.Comunicaciones;
using Propia.Application.Documents;
using Propia.Application.Firmas;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Enums;
using Propia.Infrastructure.Asambleas;
using Propia.Infrastructure.Documents;
using Propia.Infrastructure.Firmas;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Ola 3 del hand-off de Asambleas: acta legible. Borrador base con numero AAAA-NNN al cerrar, redaccion por IA (saneada,
/// sin bloque de firmas de la IA), edicion a mano, firma en el modulo Firmas (Ola 4: sobre secuencial presidente ->
/// secretario, aqui los dos externos por enlace) con inmutabilidad, y publicacion del PDF sellado (Documentos +
/// comunicado en borrador). IA, PDF, storage, correo y Comunicaciones son dobles de prueba.
/// </summary>
public partial class AsambleaFlowTests
{
    private sealed class IaFalsa : IAiInferenceService
    {
        public AiChatResult Respuesta { get; set; } = new(true, "<p>x</p>", null);
        public List<string> Prompts { get; } = new();
        public Task<AiChatResult> TestChatAsync(Guid agentId, IReadOnlyList<AiChatTurn> turns, string? systemPromptOverride = null, string? bearerToken = null,
            string? contactPhone = null, Guid? conversationId = null, CancellationToken ct = default)
        { Prompts.Add(turns[0].Text); return Task.FromResult(Respuesta); }
        public Task<string?> DescribeInboundMediaAsync(Guid agentId, string mimeType, string base64, string instruction, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
    }
    private sealed class AgentesFalsos : IAgentesSistema
    {
        public bool Activo { get; set; } = true;
        public Task<AgenteSistema?> AsegurarAsync(string clave, CancellationToken ct = default)
            => Task.FromResult<AgenteSistema?>(new AgenteSistema(Guid.NewGuid(), Activo));
    }
    private sealed class CorreoActa : IEmailSender
    {
        public List<(string To, string Html)> Enviados { get; } = new();
        public Task<EmailSendResult> SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        { Enviados.Add((toEmail, htmlBody)); return Task.FromResult(new EmailSendResult(true, null)); }
    }
    private sealed class PdfFalso : IHtmlToPdfService
    {
        public Task<byte[]> RenderAsync(string html, CancellationToken ct) => Task.FromResult(Encoding.UTF8.GetBytes("%PDF-1.4 acta"));
    }
    private sealed class StorageFalso : IBlobStorage
    {
        public Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct) => Task.FromResult("/uploads/" + key);
        public Task DeleteAsync(string key, CancellationToken ct) => Task.CompletedTask;
        public string GetPublicUrl(string key) => "/uploads/" + key;
        public string? ResolveUrl(string? storedValueOrKey) => storedValueOrKey;
        public Task<byte[]?> DownloadAsync(string key, CancellationToken ct) => Task.FromResult<byte[]?>(null);
    }
    /// <summary>Comunicaciones falso (DispatchProxy): registra las llamadas; CrearBorrador devuelve un Id.</summary>
    public class ComunicacionesFalsas : DispatchProxy
    {
        public List<string> Llamadas { get; } = new();
        public Guid IdCreado { get; } = Guid.NewGuid();
        public CrearBorradorRequest? Borrador { get; private set; }
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            Llamadas.Add(m!.Name);
            Borrador = args?.OfType<CrearBorradorRequest>().FirstOrDefault() ?? Borrador;
            if (m.ReturnType == typeof(Task)) return Task.CompletedTask;
            var t = m.ReturnType.GetGenericArguments()[0];
            object? valor = null;
            if (t == typeof(ComunicadoDetalleDto))
            {
                valor = RuntimeHelpers.GetUninitializedObject(t);
                t.GetField("<Id>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(valor, IdCreado);
            }
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(t).Invoke(null, new[] { valor });
        }
    }

    private sealed class AccesoHttpFijo : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }

    private sealed class PdfReal : IHtmlToPdfService
    {
        public Task<byte[]> RenderAsync(string html, CancellationToken ct) => Task.FromResult(FirmasFlowTests.PdfDePrueba());
    }

    // Firmas para el acta (Ola 4): mismo storage y mismo protector en todos los servicios (el enlace del externo se
    // valida con el protector que lo emitio). El handler del acta se resuelve al sellar, como en DI.
    private readonly Microsoft.AspNetCore.DataProtection.IDataProtectionProvider _proteccionActa = new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();
    private FirmasService BuildFirmasActa(Guid? tenantId, IBlobStorage storage, Func<IFirmaSelladaHandler?> handler)
    {
        var tenantCtx = new TenantContext();
        if (tenantId is Guid t) tenantCtx.SetTenant(t);
        // HttpContextAccessor guarda el contexto en un AsyncLocal compartido: usar uno propio para no pisar el usuario
        // de prueba del resto de la clase.
        var ctxHttp = new DefaultHttpContext();
        ctxHttp.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.0.0.9");
        var http = new AccesoHttpFijo { HttpContext = ctxHttp };
        var db = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx)).Options, tenantCtx);
        var sc = new ServiceCollection();
        sc.AddSingleton<IFirmaSelladaHandler>(_ => handler()!);
        return new FirmasService(db, tenantCtx, storage, new FirmasFlowTests.CorreoFalso(), new FirmasFlowTests.AvisosFalsos(), http,
            new FirmasFlowTests.EntornoDev(), new FirmasFlowTests.LogFalso(), _proteccionActa, servicios: sc.BuildServiceProvider());
    }

    private (IAsambleaActaService Acta, IaFalsa Ia, AgentesFalsos Agentes, CorreoActa Correo, ComunicacionesFalsas Com) BuildActa(Guid tenantId,
        IHtmlToPdfService? pdf = null, IBlobStorage? storage = null, IFirmasService? firmas = null)
    {
        var scope = _services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        ctx.SetTenant(tenantId);
        var db = scope.ServiceProvider.GetRequiredService<PropiaDbContext>();
        var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var ia = new IaFalsa(); var agentes = new AgentesFalsos(); var correo = new CorreoActa();
        var com = DispatchProxy.Create<IComunicacionesService, ComunicacionesFalsas>();
        var acta = new AsambleaActaService(db, ctx, http, agentes, ia, correo, new MemoryCache(new MemoryCacheOptions()),
            new HostingEnvironment { EnvironmentName = "Production" }, new MembreteDocumentBuilder(), pdf ?? new PdfFalso(), storage ?? new StorageFalso(),
            com, scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>(), NullLogger<AsambleaActaService>.Instance, firmas);
        return (acta, ia, agentes, correo, (ComunicacionesFalsas)(object)com);
    }

    /// <summary>Sesion cerrada con quorum: presidente = propietario de la unidad 1 (con correo), secretario = la administracion.</summary>
    private async Task<(IAsambleaService Svc, Guid SesionId, Guid ActaId, string EmailPresidente)> SesionCerradaConActaAsync(Guid tenantId)
    {
        var u = await SeedUnidadesAsync(tenantId, 2, coeficientes: new[] { 0.5m, 0.5m });
        var presidente = await SeedPersonaEnUnidadAsync(tenantId, u[0], RolUnidadPersona.Propietario);
        await SeedPersonaEnUnidadAsync(tenantId, u[1], RolUnidadPersona.Propietario);
        var (svc, sid) = await SesionEnCursoAsync(tenantId, TipoSesion.AsambleaOrdinaria, PuntoReq(1, "Presupuesto"), PuntoReq(2, "Varios", vota: false));
        foreach (var x in u) await svc.CheckInParticipanteAsync(sid, new CheckInParticipanteRequest(x, true), Ct);
        await svc.InstalarAsync(sid, new InstalarSesionRequest(u[0], null), Ct);
        var p = (await svc.GetSesionAsync(sid, Ct))!.Puntos[0];
        var v = await svc.AbrirVotacionAsync(sid, new AbrirVotacionRequest(p.Id), Ct);
        await svc.VotarBloqueAsync(v.Id, new VotarBloqueRequest(u.Select(x => new VotoBloqueItem(x, "Si")).ToList()), Ct);
        await svc.CerrarVotacionAsync(v.Id, new CerrarVotacionRequest(), Ct);
        await svc.CerrarSesionAsync(sid, new CerrarSesionRequest(), Ct);
        var actaId = (await svc.GetSesionAsync(sid, Ct))!.Acta!.Id;
        await using var o = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext());
        var email = await o.Personas.AsNoTracking().Where(x => x.Id == presidente).Select(x => x.Email!).SingleAsync();
        return (svc, sid, actaId, email);
    }

    [Fact]
    public async Task Acta_por_ia_edicion_doble_firma_inmutable_y_publicacion()
    {
        var tenantId = await SeedTenantAsync("Asam Acta IA");
        await SeedPersonaConApplicationUser(tenantId);
        var (svc, sid, actaId, emailPres) = await SesionCerradaConActaAsync(tenantId);
        var storage = new FirmasFlowTests.StorageMemoria();
        IAsambleaActaService? actaRef = null;
        var firmas = BuildFirmasActa(tenantId, storage, () => actaRef as IFirmaSelladaHandler);
        var (acta, ia, _, _, com) = BuildActa(tenantId, new PdfReal(), storage, firmas);
        actaRef = acta;

        // Al cerrar: numero AAAA-NNN y borrador base con los datos del sistema + firmas en blanco.
        Assert.Equal(actaId, await acta.PrepararAsync(sid, Ct));
        var d = (await svc.GetSesionAsync(sid, Ct))!.Acta!;
        Assert.Matches(@"^\d{4}-001$", d.Numero!);
        Assert.Contains("ACTA No. " + d.Numero, d.BorradorHtml);
        Assert.Contains("APROBADO", d.BorradorHtml);
        Assert.Contains("asm-acta-firmas", d.BorradorHtml);
        Assert.Equal(EstadoRedaccionActa.Redactando, d.EstadoRedaccion);
        Assert.NotNull(d.PlazoPublicacion);

        // Redaccion por IA: se sanea, se descarta un bloque de firmas inventado y el sistema pone el suyo.
        ia.Respuesta = new AiChatResult(true, "```html\n<div class=\"asm-acta-enc\"><div class=\"asm-acta-num\">ACTA No. X</div></div><h4>Desarrollo</h4>"
            + "<p>La asamblea aprobó el presupuesto con el voto de todas las unidades presentes.</p><script>alert(1)</script>"
            + "<div class=\"asm-acta-firmas\">firmas falsas</div>\n```", null);
        await acta.RedactarAsync(actaId, Ct);
        d = (await svc.GetSesionAsync(sid, Ct))!.Acta!;
        Assert.Equal(EstadoRedaccionActa.Lista, d.EstadoRedaccion);
        Assert.True(d.RedactadaPorIa);
        Assert.Contains("aprobó el presupuesto", d.BorradorHtml);
        Assert.DoesNotContain("<script", d.BorradorHtml);
        Assert.DoesNotContain("firmas falsas", d.BorradorHtml);
        Assert.Contains("Presidente de la asamblea", d.BorradorHtml);
        Assert.Contains("\"UnidadesPresentes\": 2", ia.Prompts.Single());
        Assert.Contains("Verificación del quórum", ia.Prompts.Single());   // plantilla "Acta de asamblea" creada en la copropiedad

        // Edicion a mano (antes de firmar).
        Assert.True(await acta.GuardarBorradorAsync(actaId, new GuardarBorradorActaRequest("<h4>Desarrollo</h4><p>Texto corregido a mano por la administración del conjunto.</p>"), Ct));
        d = (await svc.GetSesionAsync(sid, Ct))!.Acta!;
        Assert.True(d.Editada);
        Assert.Contains("corregido a mano", d.BorradorHtml);

        // Ola 4: el acta se envia a firma en el modulo Firmas. Sin sobre no se publica.
        await Assert.ThrowsAsync<InvalidOperationException>(() => acta.PublicarAsync(actaId, Ct));
        var solId = await acta.EnviarAFirmaAsync(actaId, Ct);
        d = (await svc.GetSesionAsync(sid, Ct))!.Acta!;
        Assert.Equal(EstadoActa.Borrador, d.Estado);
        Assert.Equal(solId, d.SobreFirma!.SolicitudId);
        Assert.Equal(EstadoSolicitudFirma.Pendiente, d.SobreFirma.Estado);
        Assert.Equal((0, 2), (d.SobreFirma.Firmados, d.SobreFirma.Total));

        // En firma el texto ya no cambia, no se reenvia ni se publica.
        await Assert.ThrowsAsync<InvalidOperationException>(() => acta.GuardarBorradorAsync(actaId, new GuardarBorradorActaRequest("<p>Intento de cambio con el acta en firma, no debe quedar.</p>"), Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => acta.RegenerarAsync(actaId, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => acta.EnviarAFirmaAsync(actaId, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => acta.PublicarAsync(actaId, Ct));

        // Sobre: secuencial, presidente (propietario sin usuario) y luego secretario (la administracion, sin usuario
        // en esta copropiedad): los dos externos con el correo del Directorio.
        var autorId = _personaId;
        var ficha = await firmas.DetalleAsync(solId, autorId, true, true, Ct);
        Assert.Equal("Acta de asamblea", ficha!.Resumen.TipoDocumento);
        Assert.Equal(ModalidadFirma.Secuencial, ficha.Resumen.Modalidad);
        Assert.Equal(new[] { "Presidente", "Secretario" }, ficha.Firmantes.OrderBy(f => f.Orden).Select(f => f.Rol));
        Assert.All(ficha.Firmantes, f => Assert.True(f.Externo));
        Assert.Equal(emailPres.ToLowerInvariant(), ficha.Firmantes.Single(f => f.Rol == "Presidente").Email);
        // Solo firman presidente y secretario: no se agregan firmantes al sobre del acta.
        await Assert.ThrowsAsync<InvalidOperationException>(() => firmas.AgregarFirmanteAsync(solId,
            new NuevoFirmanteRequest(null, "Otro Firmante", "otro@example.test", "Revisor"), autorId, true, Ct));

        async Task FirmarExternoAsync(string rol)
        {
            var f = (await firmas.DetalleAsync(solId, autorId, true, true, Ct))!.Firmantes.Single(x => x.Rol == rol);
            var ruta = await firmas.EnlaceFirmanteAsync(solId, f.Id, autorId, true, Ct);
            var token = ruta![($"/publico/firma/{tenantId}/").Length..];
            var pub = BuildFirmasActa(null, storage, () => actaRef as IFirmaSelladaHandler);
            var cod = await pub.PublicoCodigoAsync(tenantId, token, Ct);
            Assert.NotNull(await BuildFirmasActa(null, storage, () => actaRef as IFirmaSelladaHandler)
                .PublicoFirmarAsync(tenantId, token, FirmasFlowTests.Firma() with { Codigo = cod!.CodigoDev }, Ct));
        }
        await FirmarExternoAsync("Presidente");
        d = (await svc.GetSesionAsync(sid, Ct))!.Acta!;
        Assert.Equal(EstadoActa.Borrador, d.Estado);
        Assert.Equal((1, 2), (d.SobreFirma!.Firmados, d.SobreFirma.Total));

        // Con la segunda firma el sobre se sella y el acta queda Firmada e inmutable, con el hash del PDF sellado.
        await FirmarExternoAsync("Secretario");
        d = (await svc.GetSesionAsync(sid, Ct))!.Acta!;
        Assert.Equal(EstadoActa.Firmada, d.Estado);
        Assert.Equal(EstadoSolicitudFirma.Firmada, d.SobreFirma!.Estado);
        Assert.Equal(MetodoFirmaActa.Codigo, d.FirmaPresidente!.Metodo);
        Assert.Equal(MetodoFirmaActa.Codigo, d.FirmaSecretario!.Metodo);
        Assert.Equal(2, Regex.Matches(d.BorradorHtml!, "Firmado digitalmente").Count);
        var sellado = await BuildFirmasActa(tenantId, storage, () => actaRef as IFirmaSelladaHandler).DetalleAsync(solId, autorId, true, true, Ct);
        Assert.NotNull(sellado!.FirmadoHash);
        Assert.Equal(sellado.FirmadoHash, d.HashDocumento);
        await Assert.ThrowsAsync<InvalidOperationException>(() => acta.EnviarAFirmaAsync(actaId, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => acta.GuardarBorradorAsync(actaId, new GuardarBorradorActaRequest("<p>Intento de cambio despues de firmada, no debe quedar.</p>"), Ct));

        // Publicar: PDF en Documentos (tipo Acta) + comunicado en borrador.
        var pub = await acta.PublicarAsync(actaId, Ct);
        Assert.Null(pub.Aviso);
        Assert.Equal(com.IdCreado, pub.ComunicadoId);
        Assert.Contains("CrearBorradorAsync", com.Llamadas);
        Assert.DoesNotContain("EnviarAsync", com.Llamadas);
        // El comunicado cita la fecha REAL (la de apertura, igual que el acta), no la programada.
        var hoy = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).ToString("d 'de' MMMM 'de' yyyy", new System.Globalization.CultureInfo("es-CO"));
        Assert.Contains(hoy, com.Borrador!.CuerpoHtml);
        // El acta se abre desde el adjunto (por la app): el texto no lleva la direccion del almacenamiento.
        Assert.DoesNotContain("href", com.Borrador.CuerpoHtml);
        var fin = (await svc.GetSesionAsync(sid, Ct))!;
        Assert.NotNull(fin.Acta!.PublicadaEn);
        // Se publica el PDF sellado (con la hoja de evidencias), no uno regenerado.
        var publicado = await storage.DownloadAsync(pub.DocumentoUrl["/uploads/".Length..], Ct);
        Assert.Equal(sellado.FirmadoHash, Convert.ToHexString(SHA256.HashData(publicado!)).ToLowerInvariant());
        Assert.Contains(fin.Documentos, x => x.Tipo == TipoDocumentoSesion.Acta && x.UrlStorage == pub.DocumentoUrl);
        await Assert.ThrowsAsync<InvalidOperationException>(() => acta.PublicarAsync(actaId, Ct));

        // La copia del acta en Documentos (expediente de la asamblea) lleva el distintivo "Firmado" del sobre.
        var copia = new Propia.Domain.Entities.FolderDocumento { TenantId = tenantId, Nombre = "Acta firmada", ArchivoUrl = pub.DocumentoUrl["/uploads/".Length..], ArchivoNombre = "acta.pdf" };
        var otra = new Propia.Domain.Entities.FolderDocumento { TenantId = tenantId, Nombre = "Convocatoria", ArchivoUrl = "tenants/x/asambleas/y/convocatoria.pdf", ArchivoNombre = "c.pdf" };
        await using (var o = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext()))
        {
            var carpeta = new Propia.Domain.Entities.Folder { TenantId = tenantId, Nombre = "Asamblea" };
            o.Folders.Add(carpeta);
            copia.FolderId = otra.FolderId = carpeta.Id;
            o.FolderDocumentos.AddRange(copia, otra);
            await o.SaveChangesAsync();
        }
        var est = Assert.Single(await firmas.EstadoDocumentosAsync(new[] { copia.Id, otra.Id }, autorId, Ct));
        Assert.Equal((copia.Id, solId, EstadoSolicitudFirma.Firmada), (est.DocumentoId, est.SolicitudId, est.Estado));

        await LimpiarActaAsync(tenantId);
    }

    [Fact]
    public async Task Acta_sin_ia_disponible_queda_con_el_borrador_base_y_el_error()
    {
        var tenantId = await SeedTenantAsync("Asam Acta Sin IA");
        await SeedPersonaConApplicationUser(tenantId);
        var (svc, sid, actaId, _) = await SesionCerradaConActaAsync(tenantId);
        var (acta, ia, agentes, _, _) = BuildActa(tenantId);
        await acta.PrepararAsync(sid, Ct);
        var baseHtml = (await svc.GetSesionAsync(sid, Ct))!.Acta!.BorradorHtml;
        // Citar no envia mensajes: el acta cita la fecha de la convocatoria sin afirmar que se envio.
        Assert.Contains("previa convocatoria del ", baseHtml);
        // Punto 1 votado (la frase contradecia su propio resultado) y punto 2 sin tratar: en ninguno sale.
        Assert.DoesNotContain("sin intervenciones registradas", baseHtml);
        Assert.DoesNotContain("convocatoria enviada", baseHtml);
        // Votacion de mayoria simple: el porcentaje es sobre los coeficientes presentes; el presidente lleva su unidad.
        Assert.Contains("de los coeficientes presentes", baseHtml);
        Assert.Matches(@"como presidente <b>[^<]+</b> \([^)]+\) y como secretario", baseHtml!);

        ia.Respuesta = new AiChatResult(false, null, "Cuota agotada");
        await acta.RedactarAsync(actaId, Ct);
        var d = (await svc.GetSesionAsync(sid, Ct))!.Acta!;
        Assert.Equal(EstadoRedaccionActa.Error, d.EstadoRedaccion);
        Assert.Equal("Cuota agotada", d.ErrorRedaccion);
        Assert.Equal(baseHtml, d.BorradorHtml);
        Assert.False(d.RedactadaPorIa);

        agentes.Activo = false;
        Assert.True(await acta.RegenerarAsync(actaId, Ct));
        await acta.RedactarAsync(actaId, Ct);
        d = (await svc.GetSesionAsync(sid, Ct))!.Acta!;
        Assert.Equal(EstadoRedaccionActa.Error, d.EstadoRedaccion);
        Assert.Contains("Redactor de actas", d.ErrorRedaccion);

        await LimpiarActaAsync(tenantId);
    }

    [Fact]
    public async Task Acta_nombra_las_unidades_principales_del_presidente_y_no_su_parqueadero()
    {
        var tenantId = await SeedTenantAsync("Asam Acta Unidad Presidente");
        await SeedPersonaConApplicationUser(tenantId);
        var u = await SeedUnidadesAsync(tenantId, 4, coeficientes: new[] { 0.1m, 0.3m, 0.3m, 0.3m });
        await using (var o = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext()))
        {
            await o.Database.ExecuteSqlAsync($"UPDATE unidades_privadas SET numero = 'P-100', tipo = {(int)TipoUnidad.Parqueadero} WHERE id = {u[0]} AND tenant_id = {tenantId}");
            await o.Database.ExecuteSqlAsync($"UPDATE unidades_privadas SET numero = '2-0305' WHERE id = {u[1]} AND tenant_id = {tenantId}");
            await o.Database.ExecuteSqlAsync($"UPDATE unidades_privadas SET numero = '1-0101' WHERE id = {u[2]} AND tenant_id = {tenantId}");
        }
        // El presidente es dueno del parqueadero y de dos apartamentos; la unidad 4 es de otra persona.
        var presidente = await SeedPersonaEnUnidadAsync(tenantId, u[0], RolUnidadPersona.Propietario);
        await using (var o = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext()))
        {
            o.UnidadPersonas.Add(new Propia.Domain.Entities.UnidadPersona { TenantId = tenantId, UnidadId = u[1], PersonaId = presidente, Rol = RolUnidadPersona.Propietario, Activo = true });
            o.UnidadPersonas.Add(new Propia.Domain.Entities.UnidadPersona { TenantId = tenantId, UnidadId = u[2], PersonaId = presidente, Rol = RolUnidadPersona.Propietario, Activo = true });
            await o.SaveChangesAsync();
        }
        await SeedPersonaEnUnidadAsync(tenantId, u[3], RolUnidadPersona.Propietario);

        var (svc, sid) = await SesionEnCursoAsync(tenantId, TipoSesion.AsambleaOrdinaria, PuntoReq(1, "Varios", vota: false));
        foreach (var x in u) await svc.CheckInParticipanteAsync(sid, new CheckInParticipanteRequest(x, true), Ct);
        // Se designa eligiendo el parqueadero (lo que paso en el manual): el acta igual debe nombrar los apartamentos.
        await svc.InstalarAsync(sid, new InstalarSesionRequest(u[0], null), Ct);
        await svc.CerrarSesionAsync(sid, new CerrarSesionRequest(), Ct);
        var (acta, _, _, _, _) = BuildActa(tenantId);
        await acta.PrepararAsync(sid, Ct);
        var html = (await svc.GetSesionAsync(sid, Ct))!.Acta!.BorradorHtml!;
        Assert.Matches(@"como presidente <b>[^<]+</b> \(1-0101, 2-0305\) y como secretario", html);

        await LimpiarActaAsync(tenantId);
    }

    private async Task LimpiarActaAsync(Guid tenantId)
    {
        await using (var ctx = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext()))
        {
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM plantillas_documento WHERE tenant_id = {tenantId}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM eventos_firma WHERE tenant_id = {tenantId}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM firmantes_solicitud WHERE tenant_id = {tenantId}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM solicitudes_firma WHERE tenant_id = {tenantId}");
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM firma_configuracion WHERE tenant_id = {tenantId}");
        }
        await LimpiarPersonasAsync(tenantId);
        await CleanTenant(tenantId);
    }
}
