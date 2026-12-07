using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Propia.Application.Canales;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Jobs;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Modulo Canales, Fase 3: canal Inteligente (fuente = consulta al modulo con reglas validadas contra el catalogo de la
/// copropiedad; registros resueltos en vivo y aislados por copropiedad; hilo por registro con su propia lectura; hitos al
/// hilo del registro cuando cumple el filtro antes o despues del cambio) y el resumen diario sin IA.
/// </summary>
public partial class CanalesFlowTests
{
    [Fact]
    public async Task Inteligente_equipos_por_categoria_con_hilos_no_leidos_e_hitos()
    {
        var t = await SeedTenantAsync("[CNX] inteligente");
        var otro = await SeedTenantAsync("[CNX] inteligente ajeno");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            var beto = await SeedUsuarioAsync(t, "Beto", rol);
            var (ascensorId, bombaId) = await SeedEquiposCategoriaAsync(t);
            await SeedEquiposCategoriaAsync(otro);

            var svc = BuildService(t, ana);
            var campos = await svc.CamposFuenteAsync(CanalModuloAncla.Equipo, Ct);
            var cat = Assert.Single(campos, c => c.Campo == "categoria");
            Assert.Contains(cat.Opciones, o => o.Valor == "3" && o.Etiqueta == "Ascensores");

            CrearCanalRequest Req(params CanalReglaDto[] reglas) => new("Ascensores", TipoCanal.Consulta, new[] { beto },
                Fuentes: new[] { new CanalFuenteDto(CanalModuloAncla.Equipo, reglas, null) });
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req(), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req(new CanalReglaDto("marca", "=", "x")), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req(new CanalReglaDto("categoria", "=", "99")), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearAsync(Req(new CanalReglaDto("categoria", "~", "3")), Ct));

            var canal = await svc.CrearAsync(Req(new CanalReglaDto("categoria", "=", "3")), Ct);
            Assert.Equal(TipoCanal.Consulta, canal.Tipo);
            Assert.Equal("fi-rr-filter", canal.Icono);
            var fuente = Assert.Single(canal.Fuentes);
            Assert.Equal("Equipos", fuente.Modulo);
            Assert.Equal("categor\u00eda = Ascensores", fuente.Etiqueta);
            Assert.StartsWith("Canal inteligente: trae autom\u00e1ticamente los registros de Equipos", Assert.Single(canal.Mensajes).Texto);

            // Registros en vivo: solo los de la categoria y de esta copropiedad.
            var regs = (await svc.RegistrosCanalAsync(canal.Id, Ct))!;
            var asc = Assert.Single(regs);
            Assert.Equal(ascensorId, asc.Id);
            Assert.Equal("ok", asc.Grupo);

            // Hilo por registro: solo registros de la consulta.
            var hiloAsc = ascensorId.ToString();
            await svc.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("Revisar ruido al frenar.", hiloAsc), Ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("x", bombaId.ToString()), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("x", "TAR-0107"), Ct));
            Assert.Single((await svc.MensajesHiloAsync(canal.Id, hiloAsc, null, Ct))!);
            Assert.DoesNotContain((await svc.ObtenerAsync(canal.Id, Ct))!.Mensajes, m => m.Hilo != CanalMensaje.HiloGeneral);

            // No leidos de Beto: hito de alta (general) + el mensaje del hilo; leer el hilo baja solo ese.
            var svcBeto = BuildService(t, beto);
            Assert.Equal(2, Assert.Single(await svcBeto.ListarAsync(Ct)).NoLeidos);
            Assert.Equal(1, Assert.Single((await svcBeto.RegistrosCanalAsync(canal.Id, Ct))!).NoLeidos);
            Assert.True(await svcBeto.MarcarLeidoHiloAsync(canal.Id, hiloAsc, Ct));
            Assert.Equal(0, Assert.Single((await svcBeto.RegistrosCanalAsync(canal.Id, Ct))!).NoLeidos);
            Assert.Equal(1, Assert.Single(await svcBeto.ListarAsync(Ct)).NoLeidos);

            // Hitos: el estado del ascensor cae en su hilo; la bomba (fuera de la consulta) no publica nada.
            await using (var db = AppDb(t))
            {
                (await db.EquiposActivos.FirstAsync(e => e.Id == ascensorId)).Estado = EstadoEquipoActivo.EnMantenimiento;
                (await db.EquiposActivos.FirstAsync(e => e.Id == bombaId)).Estado = EstadoEquipoActivo.FueraDeServicio;
                await db.SaveChangesAsync();
            }
            var hilo = (await svc.MensajesHiloAsync(canal.Id, hiloAsc, null, Ct))!;
            Assert.Contains(hilo, m => m.Tipo == TipoMensajeCanal.Hito && m.Texto == "Estado del equipo: Operativo \u2192 En mantenimiento");
            await using (var db = AppDb(t))
                Assert.DoesNotContain(await db.CanalMensajes.Select(m => m.Texto).ToListAsync(), x => x.Contains("Fuera de servicio"));
            Assert.Equal("curso", Assert.Single((await svc.RegistrosCanalAsync(canal.Id, Ct))!).Grupo);

            // Un equipo nuevo de la categoria entra solo a la lista.
            await using (var db = AppDb(t))
            {
                db.EquiposActivos.Add(new EquipoActivo { Nombre = "Ascensor torre 2", Categoria = CategoriaEquipo.Ascensores, Estado = EstadoEquipoActivo.Operativo });
                await db.SaveChangesAsync();
            }
            Assert.Equal(2, (await svc.RegistrosCanalAsync(canal.Id, Ct))!.Count);

            // Sale de la consulta (cambia de categoria) en el mismo cambio que su estado: el hito igual llega al hilo.
            await using (var db = AppDb(t))
            {
                var e = await db.EquiposActivos.FirstAsync(x => x.Id == ascensorId);
                e.Categoria = CategoriaEquipo.Bombeo;
                e.Estado = EstadoEquipoActivo.Operativo;
                await db.SaveChangesAsync();
            }
            Assert.Contains((await svc.MensajesHiloAsync(canal.Id, hiloAsc, null, Ct))!, m => m.Texto == "Estado del equipo: En mantenimiento \u2192 Operativo");
            Assert.DoesNotContain((await svc.RegistrosCanalAsync(canal.Id, Ct))!, r => r.Id == ascensorId);
        }
        finally
        {
            await CleanupTenantAsync(t);
            await CleanupTenantAsync(otro);
            await CleanupGlobalesAsync();
        }
    }

    [Fact]
    public async Task Resumen_diario_sin_ia_solo_con_actividad_y_una_vez_por_dia()
    {
        var t = await SeedTenantAsync("[CNX] resumen diario");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            await SeedEquiposCategoriaAsync(t);
            var svc = BuildService(t, ana);

            var tema = await svc.CrearAsync(new CrearCanalRequest("Comite", TipoCanal.Tema, null), Ct);
            await svc.EnviarAsync(tema.Id, new EnviarMensajeCanalRequest("Comite el viernes."), Ct);
            var consulta = await svc.CrearAsync(new CrearCanalRequest("Ascensores", TipoCanal.Consulta, null,
                Fuentes: new[] { new CanalFuenteDto(CanalModuloAncla.Equipo, new[] { new CanalReglaDto("categoria", "=", "3") }, null) }), Ct);

            var ahora = DateTimeOffset.UtcNow;
            Assert.Equal(2, await ((ICanalesResumenService)BuildService(t, ana)).PublicarResumenesAsync(ahora, Ct));

            var resTema = (await svc.MensajesHiloAsync(tema.Id, null, null, Ct))!.Last();
            Assert.Equal(TipoMensajeCanal.Resumen, resTema.Tipo);
            Assert.Equal("1 mensaje de 1 integrante \u00b7 1 hito desde el \u00faltimo resumen.", resTema.Texto);
            var resConsulta = (await svc.MensajesHiloAsync(consulta.Id, null, null, Ct))!.Last();
            Assert.Equal(TipoMensajeCanal.Resumen, resConsulta.Tipo);
            Assert.StartsWith("1 registro en la consulta \u00b7 0 abiertos, 0 en curso, 1 cerrados.", resConsulta.Texto);

            // El mismo dia no se repite; al dia siguiente sin actividad tampoco; con actividad nueva, si.
            Assert.Equal(0, await ((ICanalesResumenService)BuildService(t, ana)).PublicarResumenesAsync(ahora, Ct));
            Assert.Equal(0, await ((ICanalesResumenService)BuildService(t, ana)).PublicarResumenesAsync(ahora.AddDays(1), Ct));
            await svc.EnviarAsync(tema.Id, new EnviarMensajeCanalRequest("Llevo el acta."), Ct);
            Assert.Equal(1, await ((ICanalesResumenService)BuildService(t, ana)).PublicarResumenesAsync(ahora.AddDays(1), Ct));

            // El job no publica antes de las 7:00 (hora de Colombia).
            var job = new CanalesResumenDiarioJob(null!, null!, null!, NullLogger<CanalesResumenDiarioJob>.Instance);
            var r = await job.EjecutarAsync(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero), Ct);
            Assert.Contains("omitido", System.Text.Json.JsonSerializer.Serialize(r));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    private async Task<(Guid Ascensor, Guid Bomba)> SeedEquiposCategoriaAsync(Guid tenantId)
    {
        await using var db = AppDb(tenantId);
        var a = new EquipoActivo { Nombre = "Ascensor torre 1", Categoria = CategoriaEquipo.Ascensores, CodigoBarra = "ASC-01", Estado = EstadoEquipoActivo.Operativo };
        var b = new EquipoActivo { Nombre = "Bomba de agua", Categoria = CategoriaEquipo.Bombeo, CodigoBarra = "BOM-02", Estado = EstadoEquipoActivo.Operativo };
        db.EquiposActivos.AddRange(a, b);
        await db.SaveChangesAsync();
        return (a.Id, b.Id);
    }
}
