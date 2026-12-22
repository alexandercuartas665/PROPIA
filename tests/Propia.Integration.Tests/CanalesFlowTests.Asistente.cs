using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Propia.Application.Canales;
using Propia.Application.InfraestructuraIa;
using Propia.Application.MiCopropiedad;
using Propia.Application.Notificaciones;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Canales;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Asistente @Paty (antes @Propia, que sigue aceptado) en Canales: la pregunta y la respuesta son solo del equipo (no salen a externos), las
/// herramientas de consulta corren en el request, proponer NO crea nada (tarjeta pendiente; una sola propuesta por
/// respuesta), confirmar ejecuta una vez y deja hito, descartar no ejecuta, solo integrantes internos, aislamiento por
/// copropiedad, y las @menciones avisan solo a integrantes internos. La IA va guionizada (llamadas a herramientas fijas).
/// </summary>
public partial class CanalesFlowTests
{
    [Fact]
    public async Task Propia_consulta_y_propone_unidad_que_se_crea_solo_al_confirmar()
    {
        var t = await SeedTenantAsync("[CNX] propia unidad");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rolAdm);
            var beto = await SeedUsuarioAsync(t, "Beto", rolAdm);
            var canal = await BuildService(t, ana).CrearAsync(new CrearCanalRequest("Administracion", TipoCanal.Tema, new[] { beto }), Ct);

            var pregunta = (await BuildService(t, ana).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("@Paty crea el apartamento T4-101 del piso 1"), Ct))!;
            var (mico, micoCtl) = Falso<IMiCopropiedadService>.Crear();
            micoCtl.Metodos["ListUnidadesAsync"] = _ => Task.FromResult<IReadOnlyList<UnidadDto>>(new[] { Unidad("T1-101") });
            micoCtl.Metodos["CrearUnidadAsync"] = a => Task.FromResult(Unidad(((CrearUnidadRequest)a![0]!).Numero));
            var ia = new IaGuion("Te dejo la propuesta.",
                ("unidades_buscar", """{"texto":"T4"}"""),
                ("proponer_unidad", """{"numero":"t1-101","tipo":"apto"}"""),
                ("proponer_unidad", """{"numero":"t4-101","tipo":"apto","piso":1,"coeficiente":0.35}"""),
                ("proponer_unidad", """{"numero":"t4-102","tipo":"apto"}"""));

            var r = (await BuildPropia(t, ana, ia, mico, Falso<IPqrsdService>.Crear().Proxy).PreguntarAsync(canal.Id, pregunta.Id, Ct))!;

            Assert.Contains("\"totalUnidades\":1", ia.Resultados[0]);
            Assert.Contains("Ya existe la unidad T1-101", ia.Resultados[1]);
            Assert.StartsWith("PROPUESTA LISTA", ia.Resultados[2]);
            Assert.StartsWith("Ya hay una propuesta", ia.Resultados[3]);
            Assert.Contains("Pregunta de Ana Test: @Paty crea el apartamento", ia.UltimoContexto);
            Assert.Contains("Canal: Administracion (tema)", ia.UltimoContexto);

            Assert.Equal(TipoMensajeCanal.Asistente, r.Tipo);
            Assert.Equal("Paty", r.AutorNombre);
            var p = r.Propuesta!;
            Assert.Equal("unidad", p.Tipo);
            Assert.Equal("pendiente", p.Estado);
            Assert.Contains(p.Datos, d => d.Etiqueta == "N\u00famero" && d.Valor == "T4-101");
            Assert.DoesNotContain(micoCtl.Llamadas, l => l.Metodo == "CrearUnidadAsync");

            // La pregunta y la respuesta no salen a los externos.
            await using (var db = AppDb(t))
            {
                Assert.False(await db.CanalMensajes.Where(m => m.Id == pregunta.Id).Select(m => m.VisibleExternos).SingleAsync());
                Assert.False(await db.CanalMensajes.Where(m => m.Id == r.Id).Select(m => m.VisibleExternos).SingleAsync());
            }
            // Un mensaje normal del equipo si sale.
            var normal = (await BuildService(t, ana).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("Reunion el viernes"), Ct))!;
            await using (var db = AppDb(t))
                Assert.True(await db.CanalMensajes.Where(m => m.Id == normal.Id).Select(m => m.VisibleExternos).SingleAsync());

            // Beto confirma: se crea UNA vez, queda el resultado y el hito.
            var conf = (await BuildPropia(t, beto, ia, mico, Falso<IPqrsdService>.Crear().Proxy).ConfirmarAsync(canal.Id, r.Id, Ct))!;
            Assert.Equal("confirmada", conf.Propuesta!.Estado);
            Assert.Equal("T4-101", conf.Propuesta.ResultadoCodigo);
            Assert.Equal("Beto Test", conf.Propuesta.ResueltaPor);
            var creada = (CrearUnidadRequest)Assert.Single(micoCtl.Llamadas, l => l.Metodo == "CrearUnidadAsync").Args![0]!;
            Assert.Equal(TipoUnidad.Apartamento, creada.Tipo);
            Assert.Equal(1, creada.Piso);
            Assert.Equal(0.35m, creada.CoeficientePropiedad);
            var todos = (await BuildService(t, ana).MensajesDesdeAsync(canal.Id, null, Ct))!;
            Assert.Contains(todos, m => m.Tipo == TipoMensajeCanal.Hito && m.Texto == "Beto Test confirm\u00f3 la propuesta de Propia: unidad T4-101 creada");

            var otra = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                BuildPropia(t, ana, ia, mico, Falso<IPqrsdService>.Crear().Proxy).ConfirmarAsync(canal.Id, r.Id, Ct));
            Assert.Contains("ya la confirm\u00f3 Beto Test", otra.Message);
            Assert.Single(micoCtl.Llamadas, l => l.Metodo == "CrearUnidadAsync");
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Propia_tareas_abiertas_no_cuenta_eliminadas_cerradas_ni_completadas()
    {
        var t = await SeedTenantAsync("[CNX] propia tareas abiertas");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rolAdm);
            var canal = await BuildService(t, ana).CrearAsync(new CrearCanalRequest("Administracion", TipoCanal.Tema, Array.Empty<Guid>()), Ct);
            await using (var db = AppDb(t))
            {
                var e = new TareaEstado { Nombre = "Pendiente", Orden = 1 };
                db.TareasEstados.Add(e);
                var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
                db.Tareas.AddRange(
                    new Tarea { NumeroTarea = "T-AB-0001", Titulo = "Abierta", EstadoId = e.Id, FechaVencimiento = hoy.AddDays(3) },
                    new Tarea { NumeroTarea = "T-AB-0002", Titulo = "Eliminada", EstadoId = e.Id, FechaVencimiento = hoy.AddDays(-9), Eliminada = true },
                    new Tarea { NumeroTarea = "T-AB-0003", Titulo = "Cerrada", EstadoId = e.Id, FechaVencimiento = hoy.AddDays(-8), Cerrada = true },
                    new Tarea { NumeroTarea = "T-AB-0004", Titulo = "Completada", EstadoId = e.Id, FechaVencimiento = hoy.AddDays(-7), FechaCompletada = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
            }

            var pregunta = (await BuildService(t, ana).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("@Propia cuantas tareas abiertas hay?"), Ct))!;
            var ia = new IaGuion("Hay una.", ("tareas_abiertas", "{}"));
            await BuildPropia(t, ana, ia, Falso<IMiCopropiedadService>.Crear().Proxy, Falso<IPqrsdService>.Crear().Proxy).PreguntarAsync(canal.Id, pregunta.Id, Ct);

            Assert.Contains("\"totalAbiertas\":1", ia.Resultados[0]);
            Assert.Contains("T-AB-0001", ia.Resultados[0]);
            Assert.DoesNotContain("T-AB-0002", ia.Resultados[0]);
            Assert.DoesNotContain("T-AB-0003", ia.Resultados[0]);
            Assert.DoesNotContain("T-AB-0004", ia.Resultados[0]);
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Propia_propone_pqrsd_descartar_no_radica_y_confirmar_radica_con_lo_resuelto()
    {
        var t = await SeedTenantAsync("[CNX] propia pqrsd");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rolAdm);
            var canal = await BuildService(t, ana).CrearAsync(new CrearCanalRequest("Seguridad", TipoCanal.Tema, null), Ct);

            var unidad = Unidad("T1-101");
            var (mico, micoCtl) = Falso<IMiCopropiedadService>.Crear();
            micoCtl.Metodos["ListUnidadesAsync"] = _ => Task.FromResult<IReadOnlyList<UnidadDto>>(new[] { unidad, Unidad("T2-201") });
            var tipoQueja = new PqrsdTipoDto(Guid.NewGuid(), "Queja", 15, 5, default, TipoPqrsd.Queja, true, true, 2);
            var catSeg = new PqrsdCategoriaDto(Guid.NewGuid(), "Seguridad", false, true, 2);
            var (pqrsd, pqCtl) = Falso<IPqrsdService>.Crear();
            pqCtl.Metodos["ListarTiposAsync"] = _ => Task.FromResult<IReadOnlyList<PqrsdTipoDto>>(new[] { tipoQueja });
            pqCtl.Metodos["ListarCategoriasAsync"] = _ => Task.FromResult<IReadOnlyList<PqrsdCategoriaDto>>(
                new[] { new PqrsdCategoriaDto(Guid.NewGuid(), "General", true, true, 1), catSeg });
            var expId = Guid.NewGuid();
            pqCtl.Metodos["RadicarAsync"] = _ => Task.FromResult(
                ((PqrsdExpedienteDetalleDto)RuntimeHelpers.GetUninitializedObject(typeof(PqrsdExpedienteDetalleDto))) with { Id = expId, NumeroRadicado = "PQRSD-2099-0001" });

            const string valida = """{"tipo":"queja","descripcion":"El citofono de la torre 1 no funciona desde el lunes.","categoria":"seguridad","unidad":"t1-101"}""";
            var ia = new IaGuion("Revisa la propuesta.",
                ("proponer_pqrsd", """{"tipo":"queja","descripcion":"corto"}"""),
                ("proponer_pqrsd", """{"tipo":"felicitacion","descripcion":"Una descripcion suficientemente larga."}"""),
                ("proponer_pqrsd", valida));
            var q1 = (await BuildService(t, ana).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("@Propia radica una queja por el citofono"), Ct))!;
            var r1 = (await BuildPropia(t, ana, ia, mico, pqrsd).PreguntarAsync(canal.Id, q1.Id, Ct))!;
            Assert.Contains("al menos 20", ia.Resultados[0]);
            Assert.Contains("No reconoci el tipo 'felicitacion'", ia.Resultados[1]);
            Assert.Equal("pqrsd", r1.Propuesta!.Tipo);
            Assert.Contains(r1.Propuesta.Datos, d => d.Etiqueta == "Unidad" && d.Valor == "T1-101");
            Assert.Contains(r1.Propuesta.Datos, d => d.Etiqueta == "Categor\u00eda" && d.Valor == "Seguridad");

            var desc = (await BuildPropia(t, ana, ia, mico, pqrsd).DescartarAsync(canal.Id, r1.Id, Ct))!;
            Assert.Equal("descartada", desc.Propuesta!.Estado);
            Assert.DoesNotContain(pqCtl.Llamadas, l => l.Metodo == "RadicarAsync");
            await Assert.ThrowsAsync<InvalidOperationException>(() => BuildPropia(t, ana, ia, mico, pqrsd).ConfirmarAsync(canal.Id, r1.Id, Ct));

            var ia2 = new IaGuion("Listo para confirmar.", ("proponer_pqrsd", valida));
            var q2 = (await BuildService(t, ana).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("@Propia de nuevo, radicala"), Ct))!;
            var r2 = (await BuildPropia(t, ana, ia2, mico, pqrsd).PreguntarAsync(canal.Id, q2.Id, Ct))!;
            var conf = (await BuildPropia(t, ana, ia2, mico, pqrsd).ConfirmarAsync(canal.Id, r2.Id, Ct))!;
            Assert.Equal("PQRSD-2099-0001", conf.Propuesta!.ResultadoCodigo);
            Assert.Equal($"/pqrs?abrir={expId}", conf.Propuesta.ResultadoUrl);
            var req = (RadicarPqrsdRequest)Assert.Single(pqCtl.Llamadas, l => l.Metodo == "RadicarAsync").Args![0]!;
            Assert.Equal(tipoQueja.Id, req.TipoId);
            Assert.Equal(TipoPqrsd.Queja, req.Tipo);
            Assert.Equal(catSeg.Id, req.CategoriaId);
            Assert.Equal(unidad.Id, req.UnidadPrivadaId);
            Assert.Equal(MedioRecepcionPqrsd.Otro, req.MedioRecepcion);
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Propia_solo_para_integrantes_internos_y_aislada_por_copropiedad()
    {
        var a = await SeedTenantAsync("[CNX] propia A");
        var b = await SeedTenantAsync("[CNX] propia B");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(a, "Ana", rolAdm);
            var ciro = await SeedUsuarioAsync(a, "Ciro", rolAdm);
            var bruno = await SeedUsuarioAsync(b, "Bruno", rolAdm);
            var canal = await BuildService(a, ana).CrearAsync(new CrearCanalRequest("Solo Ana", TipoCanal.Tema, null), Ct);
            var mico = Falso<IMiCopropiedadService>.Crear().Proxy;
            var pq = Falso<IPqrsdService>.Crear().Proxy;
            var ia = new IaGuion("Hola.", ("proponer_tarea", """{"titulo":"Revisar citofono"}"""));

            var sinMencion = (await BuildService(a, ana).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("Hola equipo"), Ct))!;
            await Assert.ThrowsAsync<InvalidOperationException>(() => BuildPropia(a, ana, ia, mico, pq).PreguntarAsync(canal.Id, sinMencion.Id, Ct));

            var q = (await BuildService(a, ana).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("@propia crea una tarea"), Ct))!;
            Assert.Null(await BuildPropia(a, ciro, ia, mico, pq).PreguntarAsync(canal.Id, q.Id, Ct));
            Assert.Null(await BuildPropia(b, bruno, ia, mico, pq).PreguntarAsync(canal.Id, q.Id, Ct));

            var r = (await BuildPropia(a, ana, ia, mico, pq).PreguntarAsync(canal.Id, q.Id, Ct))!;
            Assert.Equal("tarea", r.Propuesta!.Tipo);
            Assert.Contains(r.Propuesta.Datos, d => d.Etiqueta == "Responsable" && d.Valor == "Sin asignar");
            Assert.Null(await BuildPropia(a, ciro, ia, mico, pq).ConfirmarAsync(canal.Id, r.Id, Ct));
            Assert.Null(await BuildPropia(b, bruno, ia, mico, pq).DescartarAsync(canal.Id, r.Id, Ct));
            Assert.Null(await BuildPropia(b, bruno, ia, mico, pq).TipoPropuestaAsync(canal.Id, r.Id, Ct));
            Assert.Equal("tarea", await BuildPropia(a, ana, ia, mico, pq).TipoPropuestaAsync(canal.Id, r.Id, Ct));
            await using var dbB = AppDb(b);
            Assert.False(await dbB.CanalMensajes.AnyAsync(m => m.Id == r.Id));
        }
        finally { await CleanupTenantAsync(a); await CleanupTenantAsync(b); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Menciones_avisan_solo_a_integrantes_internos()
    {
        var t = await SeedTenantAsync("[CNX] menciones");
        try
        {
            var rolAdm = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rolAdm);
            var beto = await SeedUsuarioAsync(t, "Beto", rolAdm);
            var ciro = await SeedUsuarioAsync(t, "Ciro", rolAdm);
            var canal = await BuildService(t, ana).CrearAsync(new CrearCanalRequest("Comite", TipoCanal.Tema, new[] { beto }), Ct);

            var avisos = new AvisosFalsos();
            var svc = new CanalesService(AppDb(t), Http(t, ana), null, null, avisos);
            await svc.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("@Beto Test y @Ciro Test revisen", null, new[] { beto, ciro, ana }), Ct);

            var aviso = Assert.Single(avisos.Enviados);
            Assert.Equal(beto, aviso.PersonaId);
            Assert.Equal("Ana Test te mencion\u00f3 en el canal \u00abComite\u00bb", aviso.Asunto);
            Assert.Equal(ModuloCodigo.Canales, aviso.Modulo);
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    // ----- Apoyo -----

    private CanalAsistenteService BuildPropia(Guid tenantId, Guid personaId, IAiInferenceService ia, IMiCopropiedadService mico, IPqrsdService pqrsd)
    {
        var tenant = new Propia.Infrastructure.Persistence.TenantContext();
        tenant.SetTenant(tenantId);
        var canales = BuildService(tenantId, personaId);
        return new CanalAsistenteService(AppDb(tenantId), Http(tenantId, personaId), tenant, canales,
            BuildAcciones(tenantId, personaId, canales, ia), new AgentesPropia(), ia, mico, pqrsd, NullLogger<CanalAsistenteService>.Instance);
    }

    private static HttpContextAccessor Http(Guid tenantId, Guid personaId) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim("user_id", Guid.NewGuid().ToString()),
                new Claim("persona_id", personaId.ToString()),
                new Claim("tenant_id", tenantId.ToString()),
            }, "test")),
        },
    };

    private static UnidadDto Unidad(string numero) => new(Guid.NewGuid(), numero, TipoUnidad.Apartamento, 1, 0.5m, 60m, null, null, null, null, null);

    private sealed class AgentesPropia : IAgentesSistema
    {
        public static readonly Guid AgenteId = Guid.NewGuid();
        public Task<AgenteSistema?> AsegurarAsync(string clave, CancellationToken ct = default)
            => Task.FromResult<AgenteSistema?>(clave == PlantillaAgente.ClaveAsistenteCanal ? new AgenteSistema(AgenteId, true) : null);
    }

    /// <summary>IA guionizada: ejecuta las herramientas en orden (como lo haria el LLM) y devuelve el texto fijo.</summary>
    private sealed class IaGuion : IAiInferenceService
    {
        private readonly (string Tool, string Args)[] _llamadas;
        private readonly string _texto;
        public List<string> Resultados { get; } = new();
        public string UltimoContexto { get; private set; } = "";
        public IaGuion(string texto, params (string Tool, string Args)[] llamadas) { _texto = texto; _llamadas = llamadas; }

        public Task<AiChatResult> TestChatAsync(Guid agentId, IReadOnlyList<AiChatTurn> turns, string? systemPromptOverride = null,
            string? bearerToken = null, string? contactPhone = null, Guid? conversationId = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<string?> DescribeInboundMediaAsync(Guid agentId, string mimeType, string base64, string instruction, CancellationToken ct = default)
            => Task.FromResult<string?>(null);

        public async Task<AiChatResult> ChatConHerramientasAsync(Guid agentId, IReadOnlyList<AiChatTurn> turns, IReadOnlyList<AiToolSpec> herramientas,
            Func<AiToolCall, CancellationToken, Task<string>> ejecutar, CancellationToken ct = default)
        {
            UltimoContexto = turns[^1].Text;
            foreach (var (tool, args) in _llamadas)
                Resultados.Add(await ejecutar(new AiToolCall(Guid.NewGuid().ToString(), tool, args), ct));
            return new AiChatResult(true, _texto, null);
        }
    }

    private sealed class AvisosFalsos : INotificacionDispatcher
    {
        public List<(Guid PersonaId, string Asunto, string Modulo)> Enviados { get; } = new();
        public Task<ResultadoEnvioNotificacion> EnviarAsync(EnviarNotificacionRequest req, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResultadoEnvioNotificacion>> EnviarLoteAsync(IEnumerable<EnviarNotificacionRequest> requests, CancellationToken ct) => throw new NotSupportedException();
        public Task EnviarEventoUsuarioAsync(Guid personaId, string asunto, string cuerpo, string moduloOrigen, Guid? entidadOrigenId,
            Guid? tenantId = null, PrioridadNotificacion prioridad = PrioridadNotificacion.Normal, CancellationToken ct = default)
        {
            Enviados.Add((personaId, asunto, moduloOrigen));
            return Task.CompletedTask;
        }
    }
}

/// <summary>Doble de prueba para interfaces grandes: solo responde los metodos configurados y anota cada llamada.</summary>
public class Falso<T> : DispatchProxy where T : class
{
    public Dictionary<string, Func<object?[]?, object?>> Metodos { get; } = new();
    public List<(string Metodo, object?[]? Args)> Llamadas { get; } = new();

    public static (T Proxy, Falso<T> Ctl) Crear()
    {
        var p = Create<T, Falso<T>>();
        return (p, (Falso<T>)(object)p);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        Llamadas.Add((targetMethod!.Name, args));
        return Metodos.TryGetValue(targetMethod.Name, out var f) ? f(args) : throw new NotSupportedException(targetMethod.Name);
    }
}
