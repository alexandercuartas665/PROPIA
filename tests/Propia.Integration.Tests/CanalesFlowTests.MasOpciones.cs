using Propia.Application.Canales;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Menu "Mas opciones" del canal (2026-12-15): renombrar e icono (MERGE), editar filtros del Inteligente, archivar /
/// restaurar (solo lectura, sigue en la lista con la marca), silenciar (por integrante) y salir del canal.
/// </summary>
public partial class CanalesFlowTests
{
    [Fact]
    public async Task MasOpciones_renombrar_icono_y_filtros_del_inteligente()
    {
        var t = await SeedTenantAsync("[CNX] mas opciones editar");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            var ciro = await SeedUsuarioAsync(t, "Ciro", rol);
            var (ascensorId, bombaId) = await SeedEquiposCategoriaAsync(t);
            var svc = BuildService(t, ana);

            // Tema: renombrar deja hito; solo icono no toca el nombre (MERGE).
            var tema = await svc.CrearAsync(new CrearCanalRequest("Porteria", TipoCanal.Tema, null), Ct);
            var r1 = (await svc.EditarAsync(tema.Id, new EditarCanalRequest(Nombre: "  Porter\u00eda y vigilancia "), Ct))!;
            Assert.Equal("Porter\u00eda y vigilancia", r1.Nombre);
            Assert.Equal("fi-rr-comments", r1.Icono);
            Assert.Contains(r1.Mensajes, m => m.Tipo == TipoMensajeCanal.Hito && m.Texto == "Ana Test cambi\u00f3 el nombre del canal: \u00abPorteria\u00bb \u2192 \u00abPorter\u00eda y vigilancia\u00bb");
            var r2 = (await svc.EditarAsync(tema.Id, new EditarCanalRequest(Icono: "fi-rr-shield-check"), Ct))!;
            Assert.Equal("Porter\u00eda y vigilancia", r2.Nombre);
            Assert.Equal("fi-rr-shield-check", r2.Icono);
            Assert.Equal(r1.Mensajes.Count, r2.Mensajes.Count);     // el icono no deja hito
            // Quien edita ya vio su hito.
            Assert.Equal(0, Assert.Single(await svc.ListarAsync(Ct), c => c.Id == tema.Id).NoLeidos);

            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EditarAsync(tema.Id, new EditarCanalRequest(Nombre: "   "), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EditarAsync(tema.Id, new EditarCanalRequest(Icono: "fi-rr-skull"), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EditarAsync(tema.Id,
                new EditarCanalRequest(Reglas: new[] { new CanalReglaDto("categoria", "=", "3") }), Ct));
            // Un no integrante no edita (404 en el API).
            Assert.Null(await BuildService(t, ciro).EditarAsync(tema.Id, new EditarCanalRequest(Nombre: "Mio"), Ct));

            // Inteligente: cambiar el filtro cambia la lista de registros.
            var consulta = await svc.CrearAsync(new CrearCanalRequest("Ascensores", TipoCanal.Consulta, null,
                Fuentes: new[] { new CanalFuenteDto(CanalModuloAncla.Equipo, new[] { new CanalReglaDto("categoria", "=", "3") }, null) }), Ct);
            Assert.Equal(ascensorId, Assert.Single((await svc.RegistrosCanalAsync(consulta.Id, Ct))!).Id);
            var bombeo = (await svc.CamposFuenteAsync(CanalModuloAncla.Equipo, Ct)).Single(c => c.Campo == "categoria")
                .Opciones.Single(o => o.Etiqueta == "Bombeo").Valor;
            var r3 = (await svc.EditarAsync(consulta.Id, new EditarCanalRequest(Reglas: new[] { new CanalReglaDto("categoria", "=", bombeo) }), Ct))!;
            Assert.Equal("categor\u00eda = Bombeo", Assert.Single(r3.Fuentes).Etiqueta);
            Assert.Contains(r3.Mensajes, m => m.Texto == "Ana Test cambi\u00f3 los filtros: ahora trae los registros de Equipos con categor\u00eda = Bombeo");
            Assert.Equal(bombaId, Assert.Single((await svc.RegistrosCanalAsync(consulta.Id, Ct))!).Id);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EditarAsync(consulta.Id,
                new EditarCanalRequest(Reglas: new[] { new CanalReglaDto("categoria", "=", "999") }), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EditarAsync(consulta.Id,
                new EditarCanalRequest(Reglas: Array.Empty<CanalReglaDto>()), Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task MasOpciones_archivar_es_solo_lectura_y_restaurar_lo_reabre()
    {
        var t = await SeedTenantAsync("[CNX] mas opciones archivar");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            var beto = await SeedUsuarioAsync(t, "Beto", rol);
            var ciro = await SeedUsuarioAsync(t, "Ciro", rol);
            var svc = BuildService(t, ana);
            var canal = await svc.CrearAsync(new CrearCanalRequest("Obras", TipoCanal.Tema, new[] { beto }), Ct);

            Assert.True(await svc.ArchivarAsync(canal.Id, true, Ct));
            Assert.True(await svc.ArchivarAsync(canal.Id, true, Ct));   // idempotente, sin segundo hito
            // Sigue en la lista, marcado; el detalle se puede leer.
            var fila = Assert.Single(await BuildService(t, beto).ListarAsync(Ct));
            Assert.True(fila.Archivado);
            Assert.StartsWith("Ana Test archiv\u00f3 el canal", fila.Ultimo!.Texto);
            var det = (await svc.ObtenerAsync(canal.Id, Ct))!;
            Assert.True(det.Archivado);
            Assert.Single(det.Mensajes, m => m.Texto.StartsWith("Ana Test archiv\u00f3"));
            // Solo lectura: no se escribe, no se invita, no se edita.
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("hola"), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.InvitarAsync(canal.Id, new InvitarCanalRequest(new[] { ciro }), Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.EditarAsync(canal.Id, new EditarCanalRequest(Nombre: "Otro"), Ct));
            // Un no integrante no archiva ni restaura.
            Assert.False(await BuildService(t, ciro).ArchivarAsync(canal.Id, false, Ct));

            Assert.True(await BuildService(t, beto).ArchivarAsync(canal.Id, false, Ct));
            var reabierto = (await svc.ObtenerAsync(canal.Id, Ct))!;
            Assert.False(reabierto.Archivado);
            Assert.Equal("Beto Test restaur\u00f3 el canal", reabierto.Mensajes[^1].Texto);
            // Servicio nuevo = request nuevo (el anterior tiene el canal archivado en su DbContext).
            Assert.NotNull(await BuildService(t, ana).EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("De vuelta"), Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }

    [Fact]
    public async Task MasOpciones_silenciar_por_integrante_y_salir_del_canal()
    {
        var t = await SeedTenantAsync("[CNX] mas opciones silenciar");
        try
        {
            var rol = await SeedRolAsync(CategoriaRol.Administrativo);
            var ana = await SeedUsuarioAsync(t, "Ana", rol);
            var beto = await SeedUsuarioAsync(t, "Beto", rol);
            var svcAna = BuildService(t, ana);
            var canal = await svcAna.CrearAsync(new CrearCanalRequest("Cartera", TipoCanal.Tema, new[] { beto }), Ct);

            Assert.True(await BuildService(t, beto).SilenciarAsync(canal.Id, true, Ct));
            await svcAna.EnviarAsync(canal.Id, new EnviarMensajeCanalRequest("Reporte listo"), Ct);
            var deBeto = Assert.Single(await BuildService(t, beto).ListarAsync(Ct));
            Assert.True(deBeto.Silenciado);
            Assert.Equal(2, deBeto.NoLeidos);                      // el conteo existe; la pantalla no lo muestra
            Assert.True((await BuildService(t, beto).ObtenerAsync(canal.Id, Ct))!.Silenciado);
            Assert.False(Assert.Single(await svcAna.ListarAsync(Ct)).Silenciado);   // es de cada integrante
            Assert.True(await BuildService(t, beto).SilenciarAsync(canal.Id, false, Ct));
            Assert.False(Assert.Single(await BuildService(t, beto).ListarAsync(Ct)).Silenciado);

            // Salir: Beto deja el canal; queda el hito y ya no lo ve.
            Assert.True(await BuildService(t, beto).SalirAsync(canal.Id, Ct));
            Assert.Empty(await BuildService(t, beto).ListarAsync(Ct));
            Assert.Null(await BuildService(t, beto).ObtenerAsync(canal.Id, Ct));
            var det = (await svcAna.ObtenerAsync(canal.Id, Ct))!;
            Assert.Single(det.Miembros);
            Assert.Equal("Beto Test sali\u00f3 del canal", det.Mensajes[^1].Texto);
            // Ana es la unica del equipo: no puede salir (debe archivar).
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svcAna.SalirAsync(canal.Id, Ct));
            Assert.Contains("arch\u00edvalo", ex.Message);
            Assert.False(await BuildService(t, beto).SalirAsync(canal.Id, Ct));
        }
        finally { await CleanupTenantAsync(t); await CleanupGlobalesAsync(); }
    }
}
