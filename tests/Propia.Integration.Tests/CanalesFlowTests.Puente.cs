using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Propia.Application.Canales;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Canales;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modulo Canales, Fase 4: puente a externos. Regla de privacidad (solo el proveedor del contrato del canal, acotado a ese
/// registro; nunca en un Tema), salida por WhatsApp (texto libre en Evolution o dentro de 24 h; plantilla fuera de ella;
/// fallido con motivo sin plantilla), entrada de WhatsApp enrutada al canal antes de la bandeja (idempotente; un telefono
/// que no es miembro sigue a Conversaciones), cambios de estado a los externos (y no los hitos internos) y el enlace
/// personal (solo lo visible para externos de su canal). Sin WhatsApp real: conector falso.
/// </summary>
public partial class CanalesFlowTests
{
    [Fact]
    public async Task Puente_externo_acotado_salida_entrada_estados_y_enlace()
    {
        var t = await SeedTenantAsync("[CNX] puente");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            var pedro = await SeedPersonaAsync("Pedro", "300 123 4567");
            var otro = await SeedPersonaAsync("Intruso", "3109998888");
            Guid contratoId, lineaId;
            await using (var db = AppDb(t))
            {
                var c = new ContratoServicio { Proveedor = "Ascensores Andinos", NumeroContrato = "CT-9", ProveedorPersonaId = pedro, Estado = EstadoContrato.Vigente };
                var l = new WhatsAppLine { InstanceName = "cnx_test", Status = WhatsAppLineStatus.Connected, Provider = WhatsAppProvider.Evolution };
                db.ContratosServicio.Add(c);
                db.WhatsAppLines.Add(l);
                await db.SaveChangesAsync();
                (contratoId, lineaId) = (c.Id, l.Id);
            }

            var (wa, enviados) = WaFalso.Par();
            var svc = BuildServicePuente(t, ana, wa);
            var caso = await svc.CrearAsync(new CrearCanalRequest("Contrato ascensores", TipoCanal.Caso, null,
                AnclaModulo: CanalModuloAncla.Contrato, AnclaRegistroId: contratoId), Ct);

            // Privacidad: solo el proveedor del contrato; un extrano o un Tema, no.
            var cand = Assert.Single((await svc.CandidatosExternosAsync(caso.Id, Ct))!);
            Assert.Equal(pedro, cand.EntidadId);
            Assert.Equal(ClaseMiembroCanal.Proveedor, cand.Clase);
            Assert.Equal("573001234567", cand.Telefono);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.InvitarExternoAsync(caso.Id,
                new InvitarExternoRequest(CanalesService.EntidadPersona, otro, contratoId, ViaCanal.WhatsApp), Ct));
            var tema = await svc.CrearAsync(new CrearCanalRequest("General", TipoCanal.Tema, null), Ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.InvitarExternoAsync(tema.Id,
                new InvitarExternoRequest(CanalesService.EntidadPersona, pedro, contratoId, ViaCanal.WhatsApp), Ct));

            var inv = (await svc.InvitarExternoAsync(caso.Id, new InvitarExternoRequest(CanalesService.EntidadPersona, pedro, contratoId, ViaCanal.WhatsApp), Ct))!;
            Assert.Equal(ViaCanal.WhatsApp, inv.Miembro.Via);
            Assert.Null(inv.Enlace);
            Assert.Equal(PuenteCanal.WhatsApp, (await svc.ObtenerAsync(caso.Id, Ct))!.Puente);

            // Salida: lo que escribe el equipo sale por la linea (Evolution: texto libre siempre).
            var hola = (await svc.EnviarAsync(caso.Id, new EnviarMensajeCanalRequest("Hola Pedro, agendamos el jueves?"), Ct))!;
            Assert.Equal("enviado", hola.EstadoEnvio);
            var env = Assert.Single(enviados);
            Assert.Equal(("texto", lineaId, "573001234567"), (env.Tipo, env.Linea, env.Telefono));
            Assert.Contains("Ana Test: Hola Pedro, agendamos el jueves?", env.Texto);

            // Entrada: el WhatsApp de Pedro cae en el canal (no en Conversaciones); idempotente.
            var ingest = BuildIngest(t, wa);
            var req = new IngestMessageRequest("wamid-1", "+57 300 123 4567", "Pedro", "Si, el jueves 9 a.m.");
            Assert.Equal(ChatIngestResult.Accepted, await ingest.IngestTrustedAsync(t, req, Ct));
            Assert.Equal(ChatIngestResult.Accepted, await BuildIngest(t, wa).IngestTrustedAsync(t, req, Ct));
            var msgs = (await svc.MensajesHiloAsync(caso.Id, null, null, Ct))!;
            var entrante = Assert.Single(msgs, m => m.Via == ViaCanal.WhatsApp);
            Assert.Equal(("Si, el jueves 9 a.m.", ClaseMiembroCanal.Proveedor), (entrante.Texto, entrante.AutorClase!.Value));
            await using (var db = AppDb(t))
                Assert.Equal(0, await db.Conversations.CountAsync());
            // Un telefono que no es miembro sigue a la bandeja de Conversaciones.
            Assert.Equal(ChatIngestResult.Accepted, await BuildIngest(t, wa).IngestTrustedAsync(t,
                new IngestMessageRequest("wamid-2", "3109998888", "Intruso", "Hola"), Ct));
            await using (var db = AppDb(t))
                Assert.Equal(1, await db.Conversations.CountAsync());

            // Cambio de ESTADO del registro: le llega al externo (lo envia el puente); un hito interno no.
            await using (var db = AppDb(t))
            {
                (await db.ContratosServicio.FirstAsync(c => c.Id == contratoId)).Estado = EstadoContrato.EnRenovacion;
                await db.SaveChangesAsync();
            }
            Assert.Equal(1, await new CanalPuenteService(AppDb(t), wa, NullLogger<CanalPuenteService>.Instance).EnviarPendientesAsync(null, Ct));
            Assert.Contains(enviados, e => e.Texto.Contains("Estado del contrato: Vigente \u2192 En renovaci\u00f3n"));

            // Linea con ventana de 24 h (YCloud) y sin entrante reciente: sin plantilla = fallido con el motivo.
            await using (var db = AppDb(t))
            {
                (await db.WhatsAppLines.FirstAsync(l => l.Id == lineaId)).Provider = WhatsAppProvider.YCloud;
                (await db.CanalMiembros.FirstAsync(m => m.PersonaId == pedro)).UltimoEntranteAt = DateTimeOffset.UtcNow.AddDays(-2);
                await db.Messages.ExecuteDeleteAsync();
                await db.SaveChangesAsync();
            }
            var fuera = (await BuildServicePuente(t, ana, wa).EnviarAsync(caso.Id, new EnviarMensajeCanalRequest("Confirmas?"), Ct))!;
            Assert.Equal("fallido", fuera.EstadoEnvio);
            Assert.Contains("propia_canal_mensaje", fuera.EnvioError);
            // Con la plantilla aprobada sale como plantilla.
            await using (var db = AppDb(t))
            {
                db.PlantillasWhatsApp.Add(new PlantillaWhatsApp
                {
                    Name = CanalPuenteService.PlantillaMensaje,
                    Language = "es",
                    Cuerpo = "{{1}} {{2}} {{3}}",
                    WhatsAppLineId = lineaId,
                    Estado = PlantillaWaEstado.Approved,
                    Activa = true
                });
                await db.SaveChangesAsync();
            }
            var conPlantilla = (await BuildServicePuente(t, ana, wa).EnviarAsync(caso.Id, new EnviarMensajeCanalRequest("Confirmas la visita?"), Ct))!;
            Assert.Equal("enviado", conPlantilla.EstadoEnvio);
            Assert.Equal("plantilla", enviados[^1].Tipo);

            // Enlace personal: solo lo visible para externos (equipo, estados y lo suyo); token ajeno o de otra copropiedad, no.
            var enlace = (await svc.EnlaceExternoAsync(caso.Id, inv.Miembro.Id, Ct))!;
            var token = enlace.Split('/').Last();
            var pub = BuildPublico(t);
            var vista = (await pub.ObtenerAsync(t, token, Ct))!;
            Assert.Equal("Contrato ascensores", vista.Canal);
            Assert.Contains(vista.Mensajes, m => m.Texto == "Hola Pedro, agendamos el jueves?");
            Assert.Contains(vista.Mensajes, m => m.EsMio && m.Texto == "Si, el jueves 9 a.m.");
            Assert.Contains(vista.Mensajes, m => m.Tipo == TipoMensajeCanal.Hito && m.Texto.StartsWith("Estado del contrato"));
            Assert.DoesNotContain(vista.Mensajes, m => m.Texto.StartsWith("Canal de caso anclado") || m.Texto.Contains("se uni\u00f3 al canal"));
            Assert.Null(await pub.ObtenerAsync(Guid.NewGuid(), token, Ct));
            Assert.Null(await pub.ObtenerAsync(t, token + "x", Ct));
            var desdeEnlace = (await BuildPublico(t).EnviarAsync(t, token, new EnviarMensajePublicoRequest("Listo, confirmado."), Ct))!;
            Assert.True(desdeEnlace.EsMio);
            Assert.Contains((await svc.MensajesHiloAsync(caso.Id, null, null, Ct))!, m => m.Via == ViaCanal.Enlace && m.Texto == "Listo, confirmado.");

            // Quitar del canal: el enlace deja de abrir, su WhatsApp vuelve a la bandeja y no se puede quitar a un interno.
            var anaMiembro = (await svc.ObtenerAsync(caso.Id, Ct))!.Miembros.First(m => m.Clase == ClaseMiembroCanal.Interno);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.QuitarExternoAsync(caso.Id, anaMiembro.Id, Ct));
            Assert.True(await svc.QuitarExternoAsync(caso.Id, inv.Miembro.Id, Ct));
            Assert.Null(await BuildPublico(t).ObtenerAsync(t, token, Ct));
            Assert.Equal(PuenteCanal.Ninguno, (await svc.ObtenerAsync(caso.Id, Ct))!.Puente);
            Assert.Equal(ChatIngestResult.Accepted, await BuildIngest(t, wa).IngestTrustedAsync(t,
                new IngestMessageRequest("wamid-3", "3001234567", "Pedro", "Hola?"), Ct));
            await using (var db = AppDb(t))
                Assert.Equal(2, await db.Conversations.CountAsync());
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    // ----------------------------- apoyo Fase 4 -----------------------------

    private static readonly IDataProtectionProvider Proteccion = new EphemeralDataProtectionProvider();

    private ICanalesService BuildServicePuente(Guid tenantId, Guid personaId, IWhatsAppConnectorService wa)
    {
        var http = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[]
            {
                new System.Security.Claims.Claim("user_id", Guid.NewGuid().ToString()),
                new System.Security.Claims.Claim("persona_id", personaId.ToString()),
            }, "test")),
            }
        };
        var db = AppDb(tenantId);
        return new CanalesService(db, http, new CanalPuenteService(db, wa, NullLogger<CanalPuenteService>.Instance), new CanalEnlaceService(Proteccion));
    }

    private IChatIngestService BuildIngest(Guid tenantId, IWhatsAppConnectorService wa)
    {
        var tenantCtx = new TenantContext();
        tenantCtx.SetTenant(tenantId);
        var db = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx)).Options, tenantCtx);
        var listaNegra = DispatchProxy.Create<IListaNegraService, ProxyFalso>();
        return new ChatIngestService(db, tenantCtx, listaNegra, null, null, new CanalPuenteService(db, wa, NullLogger<CanalPuenteService>.Instance));
    }

    private ICanalPublicoService BuildPublico(Guid tenantId)
    {
        var tenantCtx = new TenantContext();
        var db = new PropiaDbContext(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx)).Options, tenantCtx);
        return new CanalPublicoService(db, tenantCtx, new CanalEnlaceService(Proteccion));
    }

    private async Task<Guid> SeedPersonaAsync(string nombre, string telefono)
    {
        await using var ctx = OwnerDb();
        var p = new Persona { TipoDocumento = TipoDocumento.CC, Documento = "C" + Guid.NewGuid().ToString("N")[..10], Nombres = nombre, Apellidos = "Externo", Telefono = telefono };
        ctx.Personas.Add(p);
        await ctx.SaveChangesAsync();
        _personas.Add(p.Id);
        return p.Id;
    }

    /// <summary>Proxy que devuelve valores por defecto (false / null / lista vacia) para las interfaces que no se prueban.</summary>
    public class ProxyFalso : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            var rt = m!.ReturnType;
            if (rt == typeof(Task)) return Task.CompletedTask;
            if (rt.IsGenericType && rt.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var arg = rt.GetGenericArguments()[0];
                var valor = arg.IsValueType ? Activator.CreateInstance(arg) : null;
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(arg).Invoke(null, new[] { valor });
            }
            return rt.IsValueType ? Activator.CreateInstance(rt) : null;
        }
    }

    /// <summary>Conector de WhatsApp falso: registra los envios de texto y plantilla y responde Ok.</summary>
    public class WaFalso : DispatchProxy
    {
        public List<(string Tipo, Guid Linea, string Telefono, string Texto)> Enviados { get; } = new();

        public static (IWhatsAppConnectorService Svc, List<(string Tipo, Guid Linea, string Telefono, string Texto)> Lista) Par()
        {
            var p = DispatchProxy.Create<IWhatsAppConnectorService, WaFalso>();
            return (p, ((WaFalso)(object)p).Enviados);
        }

        protected override object? Invoke(MethodInfo? m, object?[]? a)
        {
            switch (m!.Name)
            {
                case nameof(IWhatsAppConnectorService.SendTestAsync):
                    Enviados.Add(("texto", (Guid)a![0]!, (string)a[1]!, (string)a[2]!));
                    return Task.FromResult(new LineSendResult(true, null, "x"));
                case nameof(IWhatsAppConnectorService.SendTemplateAsync):
                    Enviados.Add(("plantilla", (Guid)a![0]!, (string)a[1]!, (string)a[5]!));
                    return Task.FromResult(new LineSendResult(true, null, "x"));
                default:
                    throw new NotSupportedException(m.Name);
            }
        }
    }
}
