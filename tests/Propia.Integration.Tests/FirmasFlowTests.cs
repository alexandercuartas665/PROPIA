using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Application.Firmas;
using Propia.Application.Notificaciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Documentos;
using Propia.Infrastructure.Firmas;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modulo Firmas (Ola 1, 2026-12-16): sobres de firma con firmantes internos. Turno secuencial y paralelo,
/// firma simple y con codigo (OTP), rechazo, sello (PDF original + hoja de evidencias), visibilidad (autor,
/// firmante, permiso de ver todo), reglas de gestion (eliminar solo borrador/cancelada) y aislamiento por
/// copropiedad (HasQueryFilter + RLS FORCE contra PostgreSQL real con propia_app).
/// </summary>
[Collection(nameof(PostgresCollection))]
public class FirmasFlowTests
{
    private readonly PostgresFixture _fx;
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly List<Guid> _personas = new();
    private readonly List<Guid> _roles = new();
    private readonly StorageMemoria _storage = new();
    private readonly AvisosFalsos _avisos = new();
    private readonly CorreoFalso _correo = new();
    private readonly LogFalso _log = new();
    private readonly Microsoft.AspNetCore.DataProtection.IDataProtectionProvider _proteccion = new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();

    // PNG 1x1 valido (la firma dibujada llega como PNG desde el navegador).
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    public FirmasFlowTests(PostgresFixture fx) => _fx = fx;

    [Fact]
    public async Task Secuencial_respeta_turno_y_sella_el_pdf_al_firmar_el_ultimo()
    {
        var t = await SeedTenantAsync("[FIR] secuencial");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol, "ana.firmas@correo.test");
            var beto = await SeedUsuarioAsync(t, "Beto", rol, "beto.firmas@correo.test");

            var svcAna = Build(t, ana);
            var d = await svcAna.CrearAsync(Req("Acta de consejo No. 10", ModalidadFirma.Secuencial, MetodoFirma.Simple, beto, ana), ana, Ct);
            var id = d.Resumen.Id;

            Assert.Equal(EstadoSolicitudFirma.Pendiente, d.Resumen.Estado);
            Assert.Matches(@"^FIR-\d{4}-0001$", d.Resumen.Codigo);
            Assert.Equal(64, d.DocumentoHash.Length);
            Assert.True(d.PuedeGestionar);
            // Secuencial: le toca a Beto (orden 1); Ana espera a Beto.
            Assert.True(d.Firmantes[0].Toca);
            Assert.False(d.Firmantes[1].Toca);
            Assert.Equal("Beto Test", d.Firmantes[1].EsperaA);
            Assert.Contains(_avisos.Enviados, a => a.PersonaId == beto && a.Modulo == ModuloCodigo.Firmas);
            Assert.DoesNotContain(_avisos.Enviados, a => a.PersonaId == ana);

            // Por firmar: Ana lo ve pero no le toca; Beto si.
            Assert.Equal(0, await svcAna.CuentaPorFirmarAsync(ana, Ct));
            Assert.Equal(1, await Build(t, beto).CuentaPorFirmarAsync(beto, Ct));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, ana).FirmarAsync(id, Firma(), ana, Ct));
            Assert.Contains("turno", ex.Message);

            Assert.True(await Build(t, beto).MarcarVistoAsync(id, beto, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, beto).FirmarAsync(id, Firma() with { Leido = false }, beto, Ct));
            var tras1 = await Build(t, beto).FirmarAsync(id, Firma(), beto, Ct);
            Assert.Equal(EstadoSolicitudFirma.EnProceso, tras1.Resumen.Estado);
            Assert.Equal(1, tras1.Resumen.Firmados);
            Assert.Contains(_avisos.Enviados, a => a.PersonaId == ana && a.Asunto.StartsWith("Debes firmar"));

            var fin = await Build(t, ana).FirmarAsync(id, Firma() with { Modo = ModoFirma.Escrita, Texto = "Ana Test" }, ana, Ct);
            Assert.Equal(EstadoSolicitudFirma.Firmada, fin.Resumen.Estado);
            Assert.True(_log.Errores.Count == 0, string.Join(" | ", _log.Errores));
            Assert.NotNull(fin.FirmadoHash);
            Assert.NotNull(fin.SelladoAt);
            Assert.NotEqual(fin.DocumentoHash, fin.FirmadoHash);
            Assert.Contains(fin.Eventos, e => e.Tipo == TipoEventoFirma.Sellado && e.Detalle.StartsWith("Documento sellado"));
            Assert.Equal(new[] { TipoEventoFirma.Creado, TipoEventoFirma.Enviado, TipoEventoFirma.Visto, TipoEventoFirma.Firmado, TipoEventoFirma.Firmado, TipoEventoFirma.Sellado },
                fin.Eventos.Select(e => e.Tipo).ToArray());

            // El PDF sellado = original (1 pagina) + hoja de evidencias.
            var firmado = await Build(t, ana).DocumentoAsync(id, true, ana, false, Ct);
            Assert.NotNull(firmado);
            var bytes = Convert.FromBase64String(firmado!.DataUri[(firmado.DataUri.IndexOf(',') + 1)..]);
            Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
            Assert.True(ContarPaginas(bytes) >= 2);
            Assert.Contains(_avisos.Enviados, a => a.PersonaId == ana && a.Asunto.StartsWith("Documento firmado") && a.Modulo == "FIRMAS.FIN");

            // Cerrado: no se cancela ni se elimina (trazabilidad).
            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, ana).CancelarAsync(id, null, ana, false, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, ana).EliminarAsync(id, ana, false, Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Paralelo_con_codigo_y_rechazo_cierran_el_sobre_como_rechazado()
    {
        var t = await SeedTenantAsync("[FIR] paralelo");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol, "ana.par@correo.test");
            var beto = await SeedUsuarioAsync(t, "Beto", rol, "beto.par@correo.test");
            var caro = await SeedUsuarioAsync(t, "Caro", rol, "caro.par@correo.test");

            var d = await Build(t, ana).CrearAsync(Req("Contrato de aseo", ModalidadFirma.Paralelo, MetodoFirma.Otp, beto, caro), ana, Ct);
            var id = d.Resumen.Id;
            Assert.All(d.Firmantes, f => Assert.True(f.Toca));
            Assert.Equal(MetodoFirma.Otp, d.Resumen.Metodo);

            // Sin codigo no firma; en Development el codigo vuelve en la respuesta (no se envia correo).
            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, beto).FirmarAsync(id, Firma(), beto, Ct));
            var otp = await Build(t, beto).SolicitarCodigoAsync(id, beto, Ct);
            Assert.NotNull(otp.CodigoDev);
            Assert.StartsWith("b", otp.CorreoEnmascarado);
            Assert.Empty(_correo.Enviados);
            var malo = otp.CodigoDev == "000000" ? "111111" : "000000";
            var exMal = await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, beto).FirmarAsync(id, Firma() with { Codigo = malo }, beto, Ct));
            Assert.Equal("C\u00f3digo incorrecto.", exMal.Message);
            var tras = await Build(t, beto).FirmarAsync(id, Firma() with { Codigo = otp.CodigoDev }, beto, Ct);
            Assert.Equal(EstadoSolicitudFirma.EnProceso, tras.Resumen.Estado);

            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, caro).RechazarAsync(id, "  ", caro, Ct));
            var rech = await Build(t, caro).RechazarAsync(id, "El valor no coincide con lo aprobado.", caro, Ct);
            Assert.Equal(EstadoSolicitudFirma.Rechazada, rech.Resumen.Estado);
            Assert.Null(rech.FirmadoHash);
            Assert.Contains(_avisos.Enviados, a => a.PersonaId == ana && a.Asunto.StartsWith("Firma rechazada"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, caro).RechazarAsync(id, "otra vez", caro, Ct));

            // El codigo equivocado queda en la trazabilidad.
            Assert.Contains(rech.Eventos, e => e.Tipo == TipoEventoFirma.CodigoIncorrecto && e.Detalle.Contains("intento 1 de 5")
                && e.At > DateTimeOffset.UtcNow.AddHours(-1));
            // Un sobre rechazado se puede eliminar (no ofrece otra salida).
            Assert.True(await Build(t, ana).EliminarAsync(id, ana, false, Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Visibilidad_gestion_y_validaciones()
    {
        var t = await SeedTenantAsync("[FIR] visibilidad");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var rolRes = await SeedRolAsync(CategoriaRol.PortalResidente);
            var ana = await SeedUsuarioAsync(t, "Ana", rol, "ana.vis@correo.test");
            var beto = await SeedUsuarioAsync(t, "Beto", rol, "beto.vis@correo.test");
            var dani = await SeedUsuarioAsync(t, "Dani", rol, null);
            var resi = await SeedUsuarioAsync(t, "Resi", rolRes, "resi.vis@correo.test");
            var svc = Build(t, ana);

            // Candidatos: solo el equipo (sin residentes); "yo" primero.
            var cands = await svc.CandidatosAsync(ana, Ct);
            Assert.Equal(ana, cands[0].PersonaId);
            Assert.DoesNotContain(cands, c => c.PersonaId == resi);

            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req("X", ModalidadFirma.Secuencial, MetodoFirma.Certificada, beto), ana, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req("X", ModalidadFirma.Secuencial, MetodoFirma.Simple, beto) with { DocumentoBase64 = Convert.ToBase64String("hola"u8.ToArray()) }, ana, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req("X", ModalidadFirma.Secuencial, MetodoFirma.Simple, beto, beto), ana, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req("X", ModalidadFirma.Secuencial, MetodoFirma.Simple, Guid.NewGuid()), ana, Ct));
            // OTP exige correo del firmante.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req("X", ModalidadFirma.Secuencial, MetodoFirma.Otp, dani), ana, Ct));

            var borrador = await svc.CrearAsync(Req("Paz y salvo", ModalidadFirma.Secuencial, MetodoFirma.Simple, beto) with { Enviar = false }, ana, Ct);
            Assert.Equal(EstadoSolicitudFirma.Borrador, borrador.Resumen.Estado);
            Assert.Matches(@"-0001$", borrador.Resumen.Codigo);
            // Un borrador no le llega al firmante.
            Assert.Empty(await Build(t, beto).ListarAsync(beto, false, Ct));
            Assert.Null(await Build(t, beto).DetalleAsync(borrador.Resumen.Id, beto, false, false, Ct));

            Assert.True(await svc.EnviarAsync(borrador.Resumen.Id, ana, false, Ct));
            Assert.Single(await Build(t, beto).ListarAsync(beto, false, Ct));
            // Dani no participa: sin permiso de ver todo no lo ve; con permiso si, y puede gestionarlo.
            Assert.Empty(await Build(t, dani).ListarAsync(dani, false, Ct));
            Assert.Single(await Build(t, dani).ListarAsync(dani, true, Ct));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Build(t, dani).CancelarAsync(borrador.Resumen.Id, "x", dani, false, Ct));
            // El firmante no gestiona el sobre de otro.
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Build(t, beto).RecordarAsync(borrador.Resumen.Id, beto, false, Ct));
            Assert.Equal(1, await svc.RecordarAsync(borrador.Resumen.Id, ana, false, Ct));
            Assert.Contains(_avisos.Enviados, a => a.PersonaId == beto && a.Asunto.StartsWith("Recordatorio: ") && a.Modulo.StartsWith("FIRMAS.REC"));

            // Agregar firmante a un sobre activo (secuencial: queda de ultimo).
            Assert.True(await svc.AgregarFirmanteAsync(borrador.Resumen.Id, new NuevoFirmanteRequest(dani, null, null, "Testigo"), ana, false, Ct));
            var det = (await svc.DetalleAsync(borrador.Resumen.Id, ana, false, false, Ct))!;
            Assert.Equal(2, det.Firmantes.Count);
            Assert.Equal("Testigo", det.Firmantes[1].Rol);

            // Eliminar: solo borrador o cancelada.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EliminarAsync(borrador.Resumen.Id, ana, false, Ct));
            Assert.True(await Build(t, dani).CancelarAsync(borrador.Resumen.Id, "Se reemplaza por otra versi\u00f3n", dani, true, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, beto).FirmarAsync(borrador.Resumen.Id, Firma(), beto, Ct));
            Assert.True(await Build(t, ana).EliminarAsync(borrador.Resumen.Id, ana, false, Ct));
            Assert.Empty(await svc.ListarAsync(ana, true, Ct));

            // Configuracion: al menos un metodo; el metodo por defecto debe estar permitido.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.GuardarConfiguracionAsync(new FirmaConfiguracionDto(false, false, true, 2, 15, ModalidadFirma.Secuencial, MetodoFirma.Otp), Ct));
            var cfg = await svc.GuardarConfiguracionAsync(new FirmaConfiguracionDto(true, false, false, 3, 20, ModalidadFirma.Paralelo, MetodoFirma.Simple), Ct);
            Assert.Equal(20, cfg.DiasVencimiento);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req("X", ModalidadFirma.Secuencial, MetodoFirma.Otp, beto), ana, Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Aislamiento_por_copropiedad()
    {
        var a = await SeedTenantAsync("[FIR] A");
        var b = await SeedTenantAsync("[FIR] B");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(a, "Ana", rol, "ana.iso@correo.test");
            await SeedUsuarioTenantAsync(b, ana, rol);
            var beto = await SeedUsuarioAsync(a, "Beto", rol, "beto.iso@correo.test");

            var d = await Build(a, ana).CrearAsync(Req("Reglamento", ModalidadFirma.Paralelo, MetodoFirma.Simple, beto), ana, Ct);

            var enB = Build(b, ana);
            Assert.Empty(await enB.ListarAsync(ana, true, Ct));
            Assert.Null(await enB.DetalleAsync(d.Resumen.Id, ana, true, true, Ct));
            Assert.Null(await enB.DocumentoAsync(d.Resumen.Id, false, ana, true, Ct));
            Assert.False(await enB.EliminarAsync(d.Resumen.Id, ana, true, Ct));
            // Beto no es usuario de B: no se puede poner como firmante alli.
            await Assert.ThrowsAsync<InvalidOperationException>(() => enB.CrearAsync(Req("X", ModalidadFirma.Paralelo, MetodoFirma.Simple, beto), ana, Ct));

            // RLS a nivel de BD con propia_app: en B no hay filas de A.
            await using var dbB = AppDb(b);
            Assert.Equal(0, await dbB.SolicitudesFirma.IgnoreQueryFilters().CountAsync());
            Assert.Equal(0, await dbB.FirmantesSolicitud.IgnoreQueryFilters().CountAsync());
            Assert.Equal(0, await dbB.EventosFirma.IgnoreQueryFilters().CountAsync());
            await using var dbA = AppDb(a);
            Assert.Equal(1, await dbA.SolicitudesFirma.IgnoreQueryFilters().CountAsync());
        }
        finally { await CleanupTenantAsync(a); await CleanupTenantAsync(b); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public void Turno_secuencial_y_recalculo_son_reglas_puras()
    {
        var s = new SolicitudFirma { Estado = EstadoSolicitudFirma.Pendiente, Modalidad = ModalidadFirma.Secuencial };
        var f1 = new FirmanteSolicitud { Orden = 1, Nombre = "Uno" };
        var f2 = new FirmanteSolicitud { Orden = 2, Nombre = "Dos" };
        s.Firmantes.AddRange(new[] { f1, f2 });
        Assert.True(FirmasService.Turno(s, f1).Toca);
        Assert.Equal((false, "Uno"), FirmasService.Turno(s, f2));
        f1.Estado = EstadoFirmante.Firmado;
        FirmasService.Recalcular(s);
        Assert.Equal(EstadoSolicitudFirma.EnProceso, s.Estado);
        Assert.True(FirmasService.Turno(s, f2).Toca);
        f2.Estado = EstadoFirmante.Firmado;
        FirmasService.Recalcular(s);
        Assert.Equal(EstadoSolicitudFirma.Firmada, s.Estado);
        Assert.False(FirmasService.Turno(s, f2).Toca);
        var c = new SolicitudFirma { Estado = EstadoSolicitudFirma.Cancelada };
        c.Firmantes.Add(new FirmanteSolicitud { Estado = EstadoFirmante.Firmado });
        FirmasService.Recalcular(c);
        Assert.Equal(EstadoSolicitudFirma.Cancelada, c.Estado);
    }

    [Fact]
    public async Task Externo_firma_por_enlace_publico_y_el_enlace_se_puede_revocar()
    {
        var t = await SeedTenantAsync("[FIR] externo");
        var otro = await SeedTenantAsync("[FIR] externo otro");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol, "ana.ext@correo.test");

            // Validaciones del externo: correo valido y no repetido.
            var malo = Req("Poder", ModalidadFirma.Paralelo, MetodoFirma.Simple, ana) with
            { Firmantes = new[] { new NuevoFirmanteRequest(null, "Luis Externo", "luis-sin-arroba", "Apoderado") } };
            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, ana).CrearAsync(malo, ana, Ct));
            var doble = Req("Poder", ModalidadFirma.Paralelo, MetodoFirma.Simple) with
            {
                Firmantes = new[]
                {
                    new NuevoFirmanteRequest(null, "Luis", "luis@correo.test", "Apoderado"),
                    new NuevoFirmanteRequest(null, "Luis 2", "LUIS@correo.test", "Testigo"),
                },
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => Build(t, ana).CrearAsync(doble, ana, Ct));

            // Secuencial: Ana (interna) y luego Luis (externo, con codigo).
            var req = Req("Contrato con proveedor", ModalidadFirma.Secuencial, MetodoFirma.Otp, ana) with
            {
                Firmantes = new[]
                {
                    new NuevoFirmanteRequest(ana, null, null, "Representante legal"),
                    new NuevoFirmanteRequest(null, "Luis Externo", "Luis.Externo@Correo.test", "Contratista"),
                },
            };
            var d = await Build(t, ana).CrearAsync(req, ana, Ct);
            var id = d.Resumen.Id;
            var luis = d.Firmantes.Single(f => f.Externo);
            Assert.Equal("luis.externo@correo.test", luis.Email);
            Assert.False(luis.Toca);

            // Antes de su turno el enlace ya existe y muestra la espera.
            var ruta = await Build(t, ana).EnlaceFirmanteAsync(id, luis.Id, ana, false, Ct);
            Assert.NotNull(ruta);
            Assert.StartsWith($"/publico/firma/{t}/", ruta);
            var token = ruta![($"/publico/firma/{t}/").Length..];

            // Token de otra copropiedad o alterado: no vale.
            Assert.Null(await BuildPublico().PublicoAsync(otro, token, Ct));
            Assert.Null(await BuildPublico().PublicoAsync(t, token + "x", Ct));

            var pub = await BuildPublico().PublicoAsync(t, token, Ct);
            Assert.NotNull(pub);
            Assert.Equal("[FIR] externo", pub!.Copropiedad);
            var yo = Assert.Single(pub.Detalle.Firmantes); // solo el firmante del enlace
            Assert.True(yo.SoyYo);
            Assert.False(yo.Toca);
            Assert.Equal("Ana Test", yo.EsperaA);
            Assert.Empty(pub.Detalle.Eventos);
            await Assert.ThrowsAsync<InvalidOperationException>(() => BuildPublico().PublicoCodigoAsync(t, token, Ct));

            // Ana firma: le toca a Luis. En Development no se manda correo (queda el evento).
            var otp = await Build(t, ana).SolicitarCodigoAsync(id, ana, Ct);
            await Build(t, ana).FirmarAsync(id, Firma() with { Codigo = otp.CodigoDev }, ana, Ct);
            Assert.Empty(_correo.Enviados);
            var ficha = await Build(t, ana).DetalleAsync(id, ana, false, false, Ct);
            Assert.Contains(ficha!.Eventos, e => e.Detalle.StartsWith("Enlace de firma listo para Luis Externo"));

            Assert.True(await BuildPublico().PublicoVistoAsync(t, token, Ct));
            var doc = await BuildPublico().PublicoDocumentoAsync(t, token, Ct);
            Assert.Equal("documento.pdf", doc!.Nombre);
            await Assert.ThrowsAsync<InvalidOperationException>(() => BuildPublico().PublicoFirmarAsync(t, token, Firma() with { Modo = ModoFirma.Guardada }, Ct));
            var cod = await BuildPublico().PublicoCodigoAsync(t, token, Ct);
            Assert.NotNull(cod!.CodigoDev);
            var fin = await BuildPublico().PublicoFirmarAsync(t, token, Firma() with { Codigo = cod.CodigoDev }, Ct);
            Assert.Equal(EstadoSolicitudFirma.Firmada, fin!.Detalle.Resumen.Estado);
            Assert.Equal(EstadoFirmante.Firmado, fin.Detalle.Firmantes[0].Estado);
            Assert.True(_log.Errores.Count == 0, string.Join(" | ", _log.Errores));
            Assert.Contains(_avisos.Enviados, a => a.PersonaId == ana && a.Modulo == "FIRMAS.FIN");

            // Ya sellado: el enlace baja el PDF firmado y no deja firmar otra vez.
            var firmado = await BuildPublico().PublicoDocumentoAsync(t, token, Ct);
            Assert.EndsWith("(firmado).pdf", firmado!.Nombre);
            await Assert.ThrowsAsync<InvalidOperationException>(() => BuildPublico().PublicoRechazarAsync(t, token, "no", Ct));
            var final = await Build(t, ana).DetalleAsync(id, ana, false, false, Ct);
            Assert.Equal("10.0.0.7", final!.Firmantes.Single(f => f.Externo).Ip);

            // Revocar = cambiar el sello del firmante: el enlace emitido deja de valer.
            await using (var db = OwnerDb())
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE firmantes_solicitud SET token_hash = 'otro' WHERE id = {luis.Id} AND tenant_id = {t}");
            Assert.Null(await BuildPublico().PublicoAsync(t, token, Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupTenantAsync(otro); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Job_vence_atrasados_y_manda_recordatorios_automaticos()
    {
        var t = await SeedTenantAsync("[FIR] job");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol, "ana.job@correo.test");
            var beto = await SeedUsuarioAsync(t, "Beto", rol, "beto.job@correo.test");
            var vence = (await Build(t, ana).CrearAsync(Req("Por vencer", ModalidadFirma.Paralelo, MetodoFirma.Simple, beto), ana, Ct)).Resumen.Id;
            var recordar = (await Build(t, ana).CrearAsync(Req("Por recordar", ModalidadFirma.Paralelo, MetodoFirma.Simple, beto), ana, Ct)).Resumen.Id;
            var reciente = (await Build(t, ana).CrearAsync(Req("Reciente", ModalidadFirma.Paralelo, MetodoFirma.Simple, beto), ana, Ct)).Resumen.Id;

            await using (var db = OwnerDb())
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE solicitudes_firma SET vence_at = now() - interval '1 day' WHERE id = {vence} AND tenant_id = {t}");
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE solicitudes_firma SET enviado_at = now() - interval '3 days' WHERE id = {recordar} AND tenant_id = {t}");
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE firmantes_solicitud SET ultimo_aviso_at = now() - interval '3 days' WHERE solicitud_id = {recordar} AND tenant_id = {t}");
            }
            _avisos.Enviados.Clear();

            var (vencidos, recordatorios) = await Build(t, ana).ProcesarPendientesAsync(Ct);
            Assert.Equal(1, vencidos);
            Assert.Equal(1, recordatorios); // "Reciente" tuvo aviso hoy: no se repite
            Assert.Contains(_avisos.Enviados, a => a.PersonaId == ana && a.Modulo == "FIRMAS.VENCIDO");
            Assert.Contains(_avisos.Enviados, a => a.PersonaId == beto && a.Modulo.StartsWith("FIRMAS.REC") && a.Asunto.StartsWith("Recordatorio"));
            var dv = await Build(t, ana).DetalleAsync(vence, ana, false, false, Ct);
            Assert.Equal(EstadoSolicitudFirma.Vencida, dv!.Resumen.Estado);
            var dr = await Build(t, ana).DetalleAsync(recordar, ana, false, false, Ct);
            Assert.Contains(dr!.Eventos, e => e.Tipo == TipoEventoFirma.Recordatorio && e.Detalle.StartsWith("Recordatorio autom"));

            // Segunda pasada: ya avisado, no repite recordatorio.
            var (_, otra) = await Build(t, ana).ProcesarPendientesAsync(Ct);
            Assert.Equal(0, otra);
            Assert.NotNull(reciente.ToString());
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Desde_documento_el_pdf_firmado_vuelve_como_version_y_sin_origen_va_a_documentos_generales()
    {
        var t = await SeedTenantAsync("[FIR] documentos");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol, "ana.docs@correo.test");

            // Documento PDF en un folder de Documentos.
            var fs = BuildFolders(t);
            var folder = await fs.CrearFolderAsync(new CrearFolderRequest("Contratos 2026"), Ct);
            var pdf = PdfDePrueba();
            var doc = await fs.CargarDocumentoAsync(folder.Id, new CargarDocumentoRequest("contrato-aseo.pdf", "application/pdf", pdf.LongLength,
                Convert.ToBase64String(pdf)), Ct);
            Assert.Equal(1, doc.NumeroVersiones);

            // Sin servicio de folders (o sin documento) el origen no aplica; desde el documento: el PDF lo lee el servidor.
            var req = Req("Contrato de aseo", ModalidadFirma.Secuencial, MetodoFirma.Simple, ana) with { DocumentoBase64 = "", DocumentoNombre = "", DocumentoArchivoId = doc.Id };
            var d = await Build(t, ana, conFolders: true).CrearAsync(req, ana, Ct);
            Assert.Equal("contrato-aseo.pdf", d.DocumentoNombre);
            var est = await Build(t, ana, conFolders: true).EstadoDocumentosAsync(new[] { doc.Id, Guid.NewGuid() }, ana, Ct);
            var e1 = Assert.Single(est);
            Assert.Equal(doc.Id, e1.DocumentoId);
            Assert.True(e1.MeToca);
            Assert.Equal(EstadoSolicitudFirma.Pendiente, e1.Estado);

            var fin = await Build(t, ana, conFolders: true).FirmarAsync(d.Resumen.Id, Firma(), ana, Ct);
            Assert.Equal(EstadoSolicitudFirma.Firmada, fin.Resumen.Estado);
            Assert.True(_log.Errores.Count == 0, string.Join(" | ", _log.Errores));
            Assert.Contains(fin.Eventos, e => e.Detalle.StartsWith("El PDF firmado qued\u00f3 como versi\u00f3n nueva"));
            var tras = await BuildFolders(t).GetDocumentoAsync(doc.Id, Ct);
            Assert.Equal(2, tras!.NumeroVersiones);
            Assert.EndsWith("(firmado).pdf", tras.ArchivoNombre);
            var est2 = Assert.Single(await Build(t, ana, conFolders: true).EstadoDocumentosAsync(new[] { doc.Id }, ana, Ct));
            Assert.Equal(EstadoSolicitudFirma.Firmada, est2.Estado);
            Assert.False(est2.MeToca);

            // PDF subido, sin documento ni registro de origen: va a "Documentos generales" y queda enlazado.
            var d2 = await Build(t, ana, conFolders: true).CrearAsync(Req("Paz y salvo", ModalidadFirma.Secuencial, MetodoFirma.Simple, ana), ana, Ct);
            var fin2 = await Build(t, ana, conFolders: true).FirmarAsync(d2.Resumen.Id, Firma(), ana, Ct);
            Assert.Contains(fin2.Eventos, e => e.Detalle == "El PDF firmado qued\u00f3 en Documentos generales.");
            await using var db = AppDb(t);
            var docArchivo = await db.SolicitudesFirma.Where(x => x.Id == d2.Resumen.Id).Select(x => x.DocumentoArchivoId).SingleAsync(Ct);
            Assert.NotNull(docArchivo);
            var carpeta = await db.FolderDocumentos.Where(x => x.Id == docArchivo).Select(x => x.Folder!.Nombre).SingleAsync(Ct);
            Assert.Equal("Documentos generales", carpeta);
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    // ===================== Helpers =====================

    private static CrearSolicitudFirmaRequest Req(string titulo, ModalidadFirma mod, MetodoFirma metodo, params Guid[] firmantes)
        => new(titulo, "Acta de consejo", mod, metodo, 10, "Por favor firma.", "documento.pdf", Convert.ToBase64String(PdfDePrueba()),
            firmantes.Select((p, i) => new NuevoFirmanteRequest(p, null, null, i == 0 ? "Presidente" : "Secretario")).ToList());

    internal static FirmarDocumentoRequest Firma() => new(ModoFirma.Dibujada, Png, null, null, true);

    internal static byte[] PdfDePrueba()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(c => c.Page(p => p.Content().Text("Documento de prueba para firmar."))).GeneratePdf();
    }

    private static int ContarPaginas(byte[] pdf)
    {
        var txt = System.Text.Encoding.Latin1.GetString(pdf);
        return System.Text.RegularExpressions.Regex.Matches(txt, @"/Type\s*/Page[^s]").Count;
    }

    private FirmasService Build(Guid tenantId, Guid personaId, bool conFolders = false)
    {
        var tenantCtx = new TenantContext();
        tenantCtx.SetTenant(tenantId);
        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("persona_id", personaId.ToString()),
                    new Claim("tenant_id", tenantId.ToString()),
                }, "test")),
            },
        };
        http.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.0.0.7");
        var db = AppDb(tenantId, tenantCtx);
        return new FirmasService(db, tenantCtx, _storage, _correo, _avisos, http, new EntornoDev(), _log, _proteccion,
            folders: conFolders ? new FoldersService(db, tenantCtx, _storage, http) : null);
    }

    private FoldersService BuildFolders(Guid tenantId)
    {
        var tenantCtx = new TenantContext();
        tenantCtx.SetTenant(tenantId);
        return new FoldersService(AppDb(tenantId, tenantCtx), tenantCtx, _storage, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
    }

    /// <summary>Servicio como lo usa la pagina publica: sin usuario y sin copropiedad fijada (la fija el token).</summary>
    private FirmasService BuildPublico()
    {
        var tenantCtx = new TenantContext();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("10.0.0.7");
        var options = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx))
            .Options;
        return new FirmasService(new PropiaDbContext(options, tenantCtx), tenantCtx, _storage, _correo, _avisos, http, new EntornoDev(), _log, _proteccion);
    }

    private PropiaDbContext AppDb(Guid tenantId, TenantContext? ctx = null)
    {
        var tenantCtx = ctx ?? new TenantContext();
        tenantCtx.SetTenant(tenantId);
        var options = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx))
            .Options;
        return new PropiaDbContext(options, tenantCtx);
    }

    private PropiaDbContext OwnerDb()
        => new(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options, new TenantContext());

    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        await using var ctx = OwnerDb();
        var t = new Tenant { Nombre = nombre, Estado = EstadoCopropiedad.Activa, EstadoCustodia = EstadoCustodia.SinAdmin };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    private async Task<Guid> SeedRolAsync(CategoriaRol categoria)
    {
        await using var ctx = OwnerDb();
        var r = new Rol
        {
            Nombre = $"[FIR] {categoria} {Guid.NewGuid().ToString("N")[..6]}",
            Tipo = TipoRol.Personalizado,
            Categoria = categoria,
            EsEliminable = true,
            Activo = true,
            TenantId = null,
        };
        ctx.RolesCopropiedad.Add(r);
        await ctx.SaveChangesAsync();
        _roles.Add(r.Id);
        return r.Id;
    }

    private async Task<Guid> SeedUsuarioAsync(Guid tenantId, string nombre, Guid rolId, string? email)
    {
        Guid personaId;
        await using (var ctx = OwnerDb())
        {
            var p = new Persona { TipoDocumento = TipoDocumento.CC, Documento = "F" + Guid.NewGuid().ToString("N")[..10], Nombres = nombre, Apellidos = "Test", Email = email };
            ctx.Personas.Add(p);
            await ctx.SaveChangesAsync();
            personaId = p.Id;
        }
        _personas.Add(personaId);
        await SeedUsuarioTenantAsync(tenantId, personaId, rolId);
        return personaId;
    }

    private async Task SeedUsuarioTenantAsync(Guid tenantId, Guid personaId, Guid rolId)
    {
        await using var ctx = OwnerDb();
        ctx.UsuariosTenant.Add(new UsuarioTenant { TenantId = tenantId, PersonaId = personaId, RolId = rolId, Rol = "Equipo", Estado = EstadoUsuarioTenant.Activo });
        await ctx.SaveChangesAsync();
    }

    private async Task CleanupTenantAsync(Guid tenantId)
    {
        await using var ctx = OwnerDb();
        await ctx.Database.OpenConnectionAsync();
        var tid = tenantId.ToString();
        await ctx.Database.ExecuteSqlAsync($"SELECT set_config('app.tenant_id', {tid}, false)");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_documento_versiones WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM folder_documentos WHERE tenant_id = {tenantId}");
        for (var i = 0; i < 4; i++)
            await ctx.Database.ExecuteSqlAsync($"DELETE FROM folders f WHERE f.tenant_id = {tenantId} AND NOT EXISTS (SELECT 1 FROM folders h WHERE h.parent_id = f.id)");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM eventos_firma WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM firmantes_solicitud WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM solicitudes_firma WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM firma_configuracion WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM usuarios_tenant WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }

    private async Task CleanupGlobalesAsync()
    {
        await using var ctx = OwnerDb();
        foreach (var pid in _personas) await ctx.Database.ExecuteSqlAsync($"DELETE FROM personas WHERE id = {pid}");
        foreach (var rid in _roles) await ctx.Database.ExecuteSqlAsync($"DELETE FROM roles_copropiedad WHERE id = {rid}");
        _personas.Clear();
        _roles.Clear();
    }

    internal sealed class StorageMemoria : IBlobStorage
    {
        private readonly Dictionary<string, byte[]> _d = new();
        public async Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct)
        { using var ms = new MemoryStream(); await content.CopyToAsync(ms, ct); _d[key] = ms.ToArray(); return "/uploads/" + key; }
        public Task DeleteAsync(string key, CancellationToken ct) { _d.Remove(key); return Task.CompletedTask; }
        public string GetPublicUrl(string key) => "/uploads/" + key;
        public string? ResolveUrl(string? storedValueOrKey) => storedValueOrKey;
        public Task<byte[]?> DownloadAsync(string key, CancellationToken ct) => Task.FromResult(_d.TryGetValue(key, out var b) ? b : null);
    }

    internal sealed class CorreoFalso : IEmailSender
    {
        public List<string> Enviados { get; } = new();
        public Task<EmailSendResult> SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        { Enviados.Add(toEmail); return Task.FromResult(new EmailSendResult(true, null)); }
    }

    internal sealed class AvisosFalsos : INotificacionDispatcher
    {
        public List<(Guid PersonaId, string Asunto, string Modulo)> Enviados { get; } = new();
        public Task<ResultadoEnvioNotificacion> EnviarAsync(EnviarNotificacionRequest req, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResultadoEnvioNotificacion>> EnviarLoteAsync(IEnumerable<EnviarNotificacionRequest> requests, CancellationToken ct) => throw new NotSupportedException();
        public Task EnviarEventoUsuarioAsync(Guid personaId, string asunto, string cuerpo, string moduloOrigen, Guid? entidadOrigenId,
            Guid? tenantId = null, PrioridadNotificacion prioridad = PrioridadNotificacion.Normal, CancellationToken ct = default)
        { Enviados.Add((personaId, asunto, moduloOrigen)); return Task.CompletedTask; }
    }

    internal sealed class LogFalso : Microsoft.Extensions.Logging.ILogger<FirmasService>
    {
        public List<string> Errores { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        { if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Error) Errores.Add(formatter(state, exception) + " :: " + exception); }
    }

    internal sealed class EntornoDev : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Propia.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
