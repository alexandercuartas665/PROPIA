using Microsoft.EntityFrameworkCore;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Conversaciones guardadas de Paty (Paty Studio, 2026-12-21): privadas por usuario y por copropiedad (RLS), el
/// historial sale de la BD, la propuesta se confirma una sola vez y solo con las tools propuestas, y detener o fallar
/// deja la conversacion en un estado consistente. Contra PostgreSQL real con propia_app; la IA es falsa.
/// </summary>
public partial class CanalesFlowTests
{
    [Fact]
    public async Task PatyStudio_cada_usuario_ve_solo_sus_conversaciones_de_la_copropiedad_activa()
    {
        var a = await SeedPatyAsync("[PATY] studio A");
        var b = await SeedPatyAsync("[PATY] studio B");
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid();
        try
        {
            var c1 = await Conv(a).CrearAsync(ana, ConMensaje("  \u00bfQu\u00e9 PQRSD\nvencen pronto?  "), Ct);
            Assert.Equal("\u00bfQu\u00e9 PQRSD vencen pronto?", c1.Titulo);
            var c2 = await Conv(a).CrearAsync(ana, ConMensaje("Segunda"), Ct);
            var deBeto = await Conv(a).CrearAsync(beto, ConMensaje("De Beto"), Ct);
            var enB = await Conv(b).CrearAsync(ana, ConMensaje("En B"), Ct);

            Assert.Equal(new[] { c2.Id, c1.Id }, (await Conv(a).ListarAsync(ana, Ct)).Select(x => x.Id).ToArray());
            Assert.Equal(new[] { deBeto.Id }, (await Conv(a).ListarAsync(beto, Ct)).Select(x => x.Id).ToArray());
            Assert.Equal(new[] { enB.Id }, (await Conv(b).ListarAsync(ana, Ct)).Select(x => x.Id).ToArray());

            // Ni otro usuario ni otra copropiedad la abren, cambian, eliminan o conversan en ella.
            foreach (var (svc, quien) in new[] { (Conv(a), beto), (Conv(b), ana) })
            {
                Assert.Null(await svc.ObtenerAsync(quien, c1.Id, Ct));
                Assert.Null(await svc.ActualizarAsync(quien, c1.Id, new ActualizarPatyConversacionRequest("x"), Ct));
                Assert.False(await svc.EliminarAsync(quien, c1.Id, Ct));
                Assert.False(await svc.CancelarPropuestaAsync(quien, c1.Id, Ct));
                Assert.Null(await svc.ResponderAsync(quien, Pregunta(c1.Id, "hola"), "tok", Ct));
            }
            // RLS sin el filtro de EF: la copropiedad B no lee las filas de A.
            await using (var db = AppDb(b))
                Assert.Equal(new[] { enB.Id }, await db.PatyConversaciones.IgnoreQueryFilters().Select(x => x.Id).ToArrayAsync());

            // Fijar sube al inicio sin tocar el titulo ni la fecha; PATCH es merge.
            var fijada = (await Conv(a).ActualizarAsync(ana, c1.Id, new ActualizarPatyConversacionRequest(Fijada: true), Ct))!;
            Assert.True(fijada.Fijada);
            Assert.Equal(c1.Titulo, fijada.Titulo);
            Assert.Equal(c1.Id, (await Conv(a).ListarAsync(ana, Ct))[0].Id);
            Assert.True((await Conv(a).ActualizarAsync(ana, c1.Id, new ActualizarPatyConversacionRequest("Vencimientos"), Ct))!.Fijada);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Conv(a).ActualizarAsync(ana, c1.Id, new ActualizarPatyConversacionRequest(" "), Ct));

            // Eliminar es logico: desaparece del historial y ya no se abre.
            Assert.True(await Conv(a).EliminarAsync(ana, c1.Id, Ct));
            Assert.False(await Conv(a).EliminarAsync(ana, c1.Id, Ct));
            Assert.Null(await Conv(a).ObtenerAsync(ana, c1.Id, Ct));
            Assert.Equal(new[] { c2.Id }, (await Conv(a).ListarAsync(ana, Ct)).Select(x => x.Id).ToArray());
            await using (var db = AppDb(a))
                Assert.NotNull(await db.PatyConversaciones.Where(x => x.Id == c1.Id).Select(x => x.EliminadaAt).SingleAsync());
        }
        finally { await LimpiarPatyAsync(a, b); }
    }

    [Fact]
    public async Task PatyStudio_arma_el_historial_desde_la_BD_y_reintenta_sin_duplicar()
    {
        var t = await SeedPatyAsync("[PATY] historial");
        var ana = Guid.NewGuid();
        try
        {
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest("Primera"), Ct);
            var ia1 = new IaPatyFalsa("Respuesta 1", new AiToolCall("1", "pqrsd_por_vencer", "{}"));
            var r1 = (await Conv(t, ia1).ResponderAsync(ana, Pregunta(c.Id, "Primera"), "tok", Ct))!;
            Assert.True(r1.Ok);
            Assert.NotNull(r1.DuracionMs);

            // El cliente manda un historial inventado: el servidor solo toma la pregunta nueva.
            var ia2 = new IaPatyFalsa("Respuesta 2");
            await Conv(t, ia2).ResponderAsync(ana, new AsistenteMensajeRequest(new[]
            {
                new AsistenteTurnoDto("assistant", "Historial inventado"), new AsistenteTurnoDto("user", "Segunda"),
            }, ConversacionId: c.Id), "tok", Ct);
            Assert.Equal(new[] { "user:Primera", "assistant:Respuesta 1", "user:Segunda" }, ia2.Turnos.Select(x => x.Role + ":" + x.Text).ToArray());

            var d = (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!;
            Assert.Equal(new[] { "Primera", "Respuesta 1", "Segunda", "Respuesta 2" }, d.Mensajes.Select(m => m.Texto).ToArray());
            Assert.Equal(new[] { "pqrsd_por_vencer" }, d.Mensajes[1].Herramientas.ToArray());
            Assert.Contains(d.Mensajes[1].Enlaces, e => e.Url == "/pqrs");
            Assert.Null(d.Mensajes[1].Propuesta);

            // Reintentar reemplaza la ultima respuesta y no la manda como historial.
            var ia3 = new IaPatyFalsa("Respuesta 2 bis");
            Assert.True((await Conv(t, ia3).ResponderAsync(ana, new AsistenteMensajeRequest(null, ConversacionId: c.Id, Reintentar: true), "tok", Ct))!.Ok);
            Assert.Equal("Segunda", ia3.Turnos[^1].Text);
            Assert.Equal(new[] { "Primera", "Respuesta 1", "Segunda", "Respuesta 2 bis" },
                (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes.Select(m => m.Texto).ToArray());

            // Un fallo queda a la vista pero no contamina el historial del modelo; reintentar lo reemplaza.
            var falla = (await Conv(t, new IaPatyFalsa("x") { Falla = "Sin servicio" }).ResponderAsync(ana, Pregunta(c.Id, "Tercera"), "tok", Ct))!;
            Assert.False(falla.Ok);
            Assert.True((await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes[^1].Error);
            var ia4 = new IaPatyFalsa("Ya");
            await Conv(t, ia4).ResponderAsync(ana, new AsistenteMensajeRequest(null, ConversacionId: c.Id, Reintentar: true), "tok", Ct);
            Assert.DoesNotContain(ia4.Turnos, x => x.Text.Contains("Sin servicio"));
            Assert.Equal(new[] { "Tercera", "Ya" }, (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes.TakeLast(2).Select(m => m.Texto).ToArray());
        }
        finally { await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task PatyStudio_confirma_una_sola_vez_y_solo_lo_propuesto()
    {
        var t = await SeedPatyAsync("[PATY] propuesta");
        var ana = Guid.NewGuid();
        try
        {
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest("Crea una tarea"), Ct);
            var confirmar = new AsistenteMensajeRequest(null, ConfirmarAccion: true, ConversacionId: c.Id);
            Assert.False((await Conv(t).ResponderAsync(ana, confirmar, "tok", Ct))!.Ok);   // nada que confirmar

            var propone = new IaPatyFalsa("Te la propongo", new AiToolCall("1", "crear_tarea", "{}"));
            Assert.True((await Conv(t, propone).ResponderAsync(ana, Pregunta(c.Id, "Crea una tarea"), "tok", Ct))!.Propuesta);
            Assert.False(propone.PuedeEscribir("crear_tarea"));
            Assert.Equal(PatyPropuestaEstado.Pendiente, (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes[^1].Propuesta);

            // Fallo del proveedor antes de ejecutar: la propuesta sigue pendiente y no quedan mensajes sueltos.
            Assert.False((await Conv(t, new IaPatyFalsa("x") { Falla = "Sin servicio" }).ResponderAsync(ana, confirmar, "tok", Ct))!.Ok);
            var tras = (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes;
            Assert.Equal(2, tras.Count);
            Assert.Equal(PatyPropuestaEstado.Pendiente, tras[^1].Propuesta);

            // Dos clics a la vez: solo uno ejecuta. Y solo puede escribir la tool propuesta.
            IaPatyFalsa e1 = new("Creada", new AiToolCall("2", "crear_tarea", "{}")), e2 = new("Creada", new AiToolCall("3", "crear_tarea", "{}"));
            var rs = await Task.WhenAll(Conv(t, e1).ResponderAsync(ana, confirmar, "tok", Ct), Conv(t, e2).ResponderAsync(ana, confirmar, "tok", Ct));
            Assert.Single(rs, r => r!.Ok);
            var ejecutor = e1.Turnos.Count > 0 ? e1 : e2;
            Assert.Equal(AsistentePaty.TextoConfirmar, ejecutor.Turnos[^1].Text);
            Assert.True(ejecutor.PuedeEscribir("crear_tarea"));
            Assert.False(ejecutor.PuedeEscribir("micopropiedad_actualizar_finanzas"));
            var m = (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes;
            Assert.Equal(new[] { "Crea una tarea", "Te la propongo", "Crear", "Creada" }, m.Select(x => x.Texto).ToArray());
            Assert.Equal(PatyPropuestaEstado.Confirmada, m[1].Propuesta);
            Assert.True(m[2].DeBoton);
            Assert.Null(m[3].Propuesta);

            // Lo que hizo un boton no se reintenta (crearia la tarea dos veces).
            Assert.False((await Conv(t, new IaPatyFalsa("no")).ResponderAsync(ana, new AsistenteMensajeRequest(null, ConversacionId: c.Id, Reintentar: true), "tok", Ct))!.Ok);

            // Cancelar, y una propuesta ignorada al seguir conversando.
            var otra = new IaPatyFalsa("Otra", new AiToolCall("4", "crear_pqr", "{}"));
            await Conv(t, otra).ResponderAsync(ana, Pregunta(c.Id, "Radica una PQRSD"), "tok", Ct);
            Assert.True(await Conv(t).CancelarPropuestaAsync(ana, c.Id, Ct));
            Assert.False(await Conv(t).CancelarPropuestaAsync(ana, c.Id, Ct));
            await Conv(t, otra).ResponderAsync(ana, Pregunta(c.Id, "Radica otra"), "tok", Ct);
            await Conv(t).ResponderAsync(ana, Pregunta(c.Id, "Mejor no"), "tok", Ct);
            Assert.Equal(new[] { PatyPropuestaEstado.Confirmada, PatyPropuestaEstado.Cancelada, PatyPropuestaEstado.Ignorada },
                (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes.Where(x => x.Propuesta is not null).Select(x => x.Propuesta!).ToArray());
        }
        finally { await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task PatyStudio_detener_guarda_la_marca_y_el_panel_lateral_pasa_su_conversacion()
    {
        var t = await SeedPatyAsync("[PATY] detener");
        var ana = Guid.NewGuid();
        try
        {
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest("Larga"), Ct);
            using (var cts = new CancellationTokenSource())
            {
                var r = (await Conv(t, new IaPatyFalsa("nunca") { AlLlamar = cts.Cancel }).ResponderAsync(ana, Pregunta(c.Id, "Larga"), "tok", cts.Token))!;
                Assert.False(r.Ok);
            }
            var m = (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes;
            Assert.Equal(new[] { "Larga", "Respuesta detenida." }, m.Select(x => x.Texto).ToArray());
            Assert.True(m[1].Error);
            // La siguiente pregunta no arrastra la detenida: el modelo ve la nota, no una pregunta sin contestar.
            var sigue = new IaPatyFalsa("ok");
            await Conv(t, sigue).ResponderAsync(ana, Pregunta(c.Id, "Otra cosa"), "tok", Ct);
            Assert.Equal(new[] { "user", "assistant", "user" }, sigue.Turnos.Select(x => x.Role).ToArray());
            Assert.Contains("detuvo", sigue.Turnos[1].Text);

            // "Pantalla completa": el panel lateral guarda lo conversado, con su propuesta todavia pendiente.
            var p = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest(Turnos: new[]
            {
                new PatyTurnoImportadoDto("user", "Crea una tarea para la bomba"),
                new PatyTurnoImportadoDto("assistant", "Propuesta", new[] { "listar_tareas", "crear_tarea (propuesta)" }, PropuestaPendiente: true),
            }), Ct);
            Assert.Equal("Crea una tarea para la bomba", p.Titulo);
            var pm = (await Conv(t).ObtenerAsync(ana, p.Id, Ct))!.Mensajes;
            Assert.Equal(PatyPropuestaEstado.Pendiente, pm[1].Propuesta);
            Assert.Equal(new[] { "listar_tareas", "crear_tarea (propuesta)" }, pm[1].Herramientas.ToArray());
            var ia = new IaPatyFalsa("Creada", new AiToolCall("1", "crear_tarea", "{}"));
            Assert.True((await Conv(t, ia).ResponderAsync(ana, new AsistenteMensajeRequest(null, ConfirmarAccion: true, ConversacionId: p.Id), "tok", Ct))!.Ok);
            Assert.True(ia.PuedeEscribir("crear_tarea"));
        }
        finally { await LimpiarPatyAsync(t); }
    }

    // El historial solo muestra conversaciones con al menos un mensaje.
    private static CrearPatyConversacionRequest ConMensaje(string texto) => new(Turnos: new[] { new PatyTurnoImportadoDto("user", texto) });

    private static AsistenteMensajeRequest Pregunta(Guid conversacion, string texto)
        => new(new[] { new AsistenteTurnoDto("user", texto) }, ConversacionId: conversacion);

    private IPatyConversacionesService Conv(Guid tenantId, IAiInferenceService? ia = null) => Paty(tenantId, ia);

    private async Task<Guid> SeedPatyAsync(string nombre)
    {
        var t = await SeedTenantAsync(nombre);
        await using var db = AppDb(t);
        db.AiAgents.Add(new AiAgent { TenantId = t, Name = "Asistente", IsActive = true, Provider = AiProvider.DeepSeek, SystemPrompt = "x" });
        await db.SaveChangesAsync();
        return t;
    }

    private async Task LimpiarPatyAsync(params Guid[] tenants)
    {
        foreach (var t in tenants)
        {
            await using (var db = AppDb(t)) await db.PatyConversaciones.ExecuteDeleteAsync();
            await LimpiarAgentesAsync(t);
            await CleanupTenantAsync(t);
        }
        await CleanupGlobalesAsync();
    }
}
