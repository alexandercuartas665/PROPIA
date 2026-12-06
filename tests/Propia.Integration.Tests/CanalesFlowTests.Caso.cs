using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Propia.Application.Canales;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Canales;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modulo Canales, Fase 2: canal de Caso anclado a un registro (buscador de registros por copropiedad, fuente armada
/// en el servidor), HITOS publicados en el SaveChanges (estado y asignacion de tarea, subtarea, estado del equipo,
/// intervencion; en todos los canales anclados, nunca en archivados ni por registros ajenos), canales por registro
/// solo del miembro, y el resumen IA guardado como tarjeta Resumen.
/// </summary>
public partial class CanalesFlowTests
{
    [Fact]
    public async Task Caso_anclado_a_equipo_recibe_hitos_del_registro()
    {
        var t = await SeedTenantAsync("[CNX] caso equipo");
        var otro = await SeedTenantAsync("[CNX] caso ajeno");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            var beto = await SeedUsuarioAsync(t, "Beto", rol);

            var (ascensorId, bombaId) = await SeedEquiposAsync(t);
            var ajenoId = (await SeedEquiposAsync(otro)).Ascensor;

            var svc = BuildService(t, ana);

            // Buscador: solo registros de esta copropiedad.
            var regs = await svc.RegistrosAsync(CanalModuloAncla.Equipo, "ascensor", null, Ct);
            var reg = Assert.Single(regs);
            Assert.Equal(ascensorId, reg.Id);
            Assert.Equal("ASC-01", reg.Codigo);
            Assert.Empty(await svc.RegistrosAsync(CanalModuloAncla.Equipo, null, ajenoId, Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RegistrosAsync("bodega", null, null, Ct));

            // Caso con un registro de otra copropiedad: no se crea.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(
                new CrearCanalRequest("Ajeno", TipoCanal.Caso, null, AnclaModulo: CanalModuloAncla.Equipo, AnclaRegistroId: ajenoId), Ct));
            // El puente de WhatsApp llega en la Fase 4.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(
                new CrearCanalRequest("Con puente", TipoCanal.Caso, null, PuenteCanal.WhatsApp, AnclaModulo: CanalModuloAncla.Equipo, AnclaRegistroId: ascensorId), Ct));

            var caso = await svc.CrearAsync(new CrearCanalRequest("Ascensor 1 - Preventivo", TipoCanal.Caso, new[] { beto },
                AnclaModulo: CanalModuloAncla.Equipo, AnclaRegistroId: ascensorId), Ct);
            Assert.Equal(TipoCanal.Caso, caso.Tipo);
            Assert.Equal("fi-rr-screwdriver", caso.Icono);
            Assert.NotNull(caso.Ancla);
            Assert.Equal(ascensorId, caso.Ancla!.RegistroId);
            Assert.Equal($"/equipos-activos?abrir={ascensorId}", caso.Ancla.Ruta);
            var fuente = Assert.Single(caso.Fuentes);
            Assert.Equal("Equipos", fuente.Modulo);
            Assert.Equal("ASC-01 \u00b7 Ascensor torre 1", fuente.Etiqueta);
            Assert.Equal(ascensorId.ToString(), Assert.Single(fuente.Reglas).Valor);
            Assert.StartsWith("Canal de caso anclado a Equipos ASC-01", Assert.Single(caso.Mensajes).Texto);

            // Varios canales pueden anclar al mismo registro (decision de Alex); uno archivado no recibe hitos.
            var segundo = await svc.CrearAsync(new CrearCanalRequest("Ascensor 1 - Proveedor", TipoCanal.Caso, null,
                AnclaModulo: CanalModuloAncla.Equipo, AnclaRegistroId: ascensorId), Ct);
            var archivado = await svc.CrearAsync(new CrearCanalRequest("Ascensor 1 - Viejo", TipoCanal.Caso, null,
                AnclaModulo: CanalModuloAncla.Equipo, AnclaRegistroId: ascensorId), Ct);
            await using (var db = AppDb(t))
            {
                (await db.Canales.FirstAsync(c => c.Id == archivado.Id)).Archivado = true;
                await db.SaveChangesAsync();
            }

            // Cambios del dominio: estado del equipo + intervencion creada. La bomba (sin canal) no publica nada.
            await using (var db = AppDb(t))
            {
                var asc = await db.EquiposActivos.FirstAsync(e => e.Id == ascensorId);
                asc.Estado = EstadoEquipoActivo.EnMantenimiento;
                (await db.EquiposActivos.FirstAsync(e => e.Id == bombaId)).Estado = EstadoEquipoActivo.FueraDeServicio;
                db.MantenimientoIntervenciones.Add(new MantenimientoIntervencion
                {
                    Codigo = "INT-T1",
                    Tipo = TipoIntervencionMantenimiento.Preventivo,
                    ActivoTipo = TipoActivoMantenimiento.Equipo,
                    ActivoId = ascensorId,
                    Titulo = "Revision de frenos",
                });
                await db.SaveChangesAsync();
            }

            foreach (var id in new[] { caso.Id, segundo.Id })
            {
                var hitos = (await svc.MensajesDesdeAsync(id, null, Ct))!.Where(m => m.Tipo == TipoMensajeCanal.Hito).Select(m => m.Texto).ToList();
                Assert.Contains("Estado del equipo: Operativo \u2192 En mantenimiento", hitos);
                Assert.Contains("Intervenci\u00f3n programada: Revision de frenos", hitos);
                Assert.Equal(3, hitos.Count);
            }
            await using (var db = AppDb(t))
            {
                Assert.Equal(1, await db.CanalMensajes.CountAsync(m => m.CanalId == archivado.Id));
                Assert.DoesNotContain(await db.CanalMensajes.Select(m => m.Texto).ToListAsync(), x => x.Contains("Fuera de servicio"));
            }

            // Beto (miembro del primero) tiene los hitos como no leidos.
            var deBeto = Assert.Single(await BuildService(t, beto).ListarAsync(Ct));
            Assert.Equal(3, deBeto.NoLeidos);

            // Canales del registro: solo donde el usuario es miembro.
            Assert.Equal(2, (await svc.PorRegistroAsync(CanalModuloAncla.Equipo, ascensorId, Ct)).Count);
            Assert.Equal(caso.Id, Assert.Single(await BuildService(t, beto).PorRegistroAsync(CanalModuloAncla.Equipo, ascensorId, Ct)).Id);
        }
        finally
        {
            await CleanupTenantAsync(t);
            await CleanupTenantAsync(otro);
            await CleanupGlobalesAsync();
        }
    }

    [Fact]
    public async Task Caso_anclado_a_tarea_publica_estado_asignacion_y_subtarea()
    {
        var t = await SeedTenantAsync("[CNX] caso tarea");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            var beto = await SeedUsuarioAsync(t, "Beto", rol);

            Guid pendiente, enCurso, tareaId;
            await using (var db = AppDb(t))
            {
                var e1 = new TareaEstado { Nombre = "Pendiente", Orden = 1 };
                var e2 = new TareaEstado { Nombre = "En curso", Orden = 2 };
                db.TareasEstados.AddRange(e1, e2);
                var tarea = new Tarea { NumeroTarea = "T-CNX-0001", Titulo = "Revisar bomba de agua torre 2", EstadoId = e1.Id };
                db.Tareas.Add(tarea);
                await db.SaveChangesAsync();
                (pendiente, enCurso, tareaId) = (e1.Id, e2.Id, tarea.Id);
            }

            var svc = BuildService(t, ana);
            var reg = Assert.Single(await svc.RegistrosAsync(CanalModuloAncla.Tarea, "bomba", null, Ct));
            Assert.Equal("T-CNX-0001", reg.Codigo);
            Assert.Equal("Pendiente", reg.Sub);

            var caso = await svc.CrearAsync(new CrearCanalRequest("Bomba T2", TipoCanal.Caso, null,
                AnclaModulo: CanalModuloAncla.Tarea, AnclaRegistroId: tareaId), Ct);
            Assert.Equal($"/tareas?abrir={tareaId}", caso.Ancla!.Ruta);

            await using (var db = AppDb(t))
            {
                var tarea = await db.Tareas.FirstAsync(x => x.Id == tareaId);
                tarea.EstadoId = enCurso;
                tarea.AsignadoPersonaId = beto;
                db.Tareas.Add(new Tarea { NumeroTarea = "T-CNX-0002", Titulo = "Cambiar presostato", EstadoId = pendiente, PadreId = tareaId });
                await db.SaveChangesAsync();
            }

            var hitos = (await svc.MensajesDesdeAsync(caso.Id, null, Ct))!.Where(m => m.Tipo == TipoMensajeCanal.Hito).Select(m => m.Texto).ToList();
            Assert.Contains("Estado de la tarea: Pendiente \u2192 En curso", hitos);
            Assert.Contains("Tarea asignada a Beto Test", hitos);
            Assert.Contains("Subtarea T-CNX-0002 creada: Cambiar presostato", hitos);

            // Un cambio que no es hito (titulo) no publica nada.
            await using (var db = AppDb(t))
            {
                (await db.Tareas.FirstAsync(x => x.Id == tareaId)).Titulo = "Revisar bomba (urgente)";
                await db.SaveChangesAsync();
            }
            Assert.Equal(hitos.Count, (await svc.MensajesDesdeAsync(caso.Id, null, Ct))!.Count(m => m.Tipo == TipoMensajeCanal.Hito));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task Resumen_ia_queda_como_tarjeta_del_canal()
    {
        var t = await SeedTenantAsync("[CNX] resumen");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            var svc = BuildService(t, ana);
            var canal = await svc.CrearAsync(new CrearCanalRequest("Comite", TipoCanal.Tema, null), Ct);

            var ia = new IaFalsa("Aqui va el resumen:\n- Comite el viernes 3 p.m.\n* Ana lleva **cartera**\n\n- Pendiente: acta");
            var acc = BuildAcciones(t, ana, svc, ia);

            // Sin conversacion (solo el hito de alta) no hay nada que resumir.
            await Assert.ThrowsAsync<InvalidOperationException>(() => acc.ResumenIaAsync(canal.Id, Ct));

            await svc.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("Comite el viernes 3 p.m."), Ct);
            var r = (await acc.ResumenIaAsync(canal.Id, Ct))!;
            Assert.Equal(TipoMensajeCanal.Resumen, r.Tipo);
            Assert.Equal("Comite el viernes 3 p.m.\nAna lleva cartera\nPendiente: acta", r.Texto);
            Assert.Contains("Comite el viernes 3 p.m.", ia.UltimoPrompt);
            Assert.Contains("HITO: Canal creado", ia.UltimoPrompt);

            var mensajes = (await svc.MensajesDesdeAsync(canal.Id, null, Ct))!;
            Assert.Equal(TipoMensajeCanal.Resumen, mensajes[^1].Tipo);

            // Un no miembro no puede pedirlo.
            var beto = await SeedUsuarioAsync(t, "Beto", rol);
            Assert.Null(await BuildAcciones(t, beto, BuildService(t, beto), ia).ResumenIaAsync(canal.Id, Ct));

            // El agente con error: el mensaje del proveedor sale como validacion.
            var conError = BuildAcciones(t, ana, svc, new IaFalsa(null, "Sin cuota de IA."));
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => conError.ResumenIaAsync(canal.Id, Ct));
            Assert.Equal("Sin cuota de IA.", ex.Message);
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    // ----------------------------- apoyo Fase 2 -----------------------------

    private ICanalAccionesService BuildAcciones(Guid tenantId, Guid personaId, ICanalesService canales, IAiInferenceService ia)
    {
        var http = new Microsoft.AspNetCore.Http.HttpContextAccessor
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[]
                {
                    new System.Security.Claims.Claim("persona_id", personaId.ToString()),
                }, "test")),
            },
        };
        // Solo el resumen se prueba aqui: tareas, programaciones, expedientes y PDF no se usan (se verifican en runtime).
        return new CanalAccionesService(AppDb(tenantId), http, canales, null!, null!, null!, null!, null!, null!, null!,
            new AgentesFalsos(), ia, NullLogger<CanalAccionesService>.Instance);
    }

    private async Task<(Guid Ascensor, Guid Bomba)> SeedEquiposAsync(Guid tenantId)
    {
        await using var db = AppDb(tenantId);
        var a = new EquipoActivo { Nombre = "Ascensor torre 1", CodigoBarra = "ASC-01", Ubicacion = "Torre 1", Estado = EstadoEquipoActivo.Operativo };
        var b = new EquipoActivo { Nombre = "Bomba de agua", CodigoBarra = "BOM-02", Estado = EstadoEquipoActivo.Operativo };
        db.EquiposActivos.AddRange(a, b);
        await db.SaveChangesAsync();
        return (a.Id, b.Id);
    }

    private sealed class AgentesFalsos : IAgentesSistema
    {
        public static readonly Guid AgenteId = Guid.NewGuid();
        public Task<AgenteSistema?> AsegurarAsync(string clave, CancellationToken ct = default)
            => Task.FromResult<AgenteSistema?>(clave == PlantillaAgente.ClaveResumenCanal ? new AgenteSistema(AgenteId, true) : null);
    }

    private sealed class IaFalsa : IAiInferenceService
    {
        private readonly string? _texto;
        private readonly string? _error;
        public string UltimoPrompt { get; private set; } = "";
        public IaFalsa(string? texto, string? error = null) { _texto = texto; _error = error; }

        public Task<AiChatResult> TestChatAsync(Guid agentId, IReadOnlyList<AiChatTurn> turns, string? systemPromptOverride = null,
            string? bearerToken = null, string? contactPhone = null, Guid? conversationId = null, CancellationToken ct = default)
        {
            UltimoPrompt = turns[^1].Text;
            return Task.FromResult(_error is null ? new AiChatResult(true, _texto, null) : new AiChatResult(false, null, _error));
        }

        public Task<string?> DescribeInboundMediaAsync(Guid agentId, string mimeType, string base64, string instruction, CancellationToken ct = default)
            => Task.FromResult<string?>(null);
    }
}
