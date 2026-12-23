using System.Security.Claims;
using System.Text;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Api.Mcp;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Paty (2026-12-22): archivos de datos en el chat, conversaciones por modulo, artefactos que se pueden eliminar y la
/// propuesta que se confirma con sus datos exactos. Contra PostgreSQL real con propia_app; la IA es falsa.
/// </summary>
public partial class CanalesFlowTests
{
    private sealed class HttpUsuario(Guid usuario) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("user_id", usuario.ToString()) }, "prueba")) };
    }

    private static byte[] ExcelDePrueba()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Pagos");
        ws.Cell(1, 1).Value = "Pagos de diciembre";
        foreach (var (c, i) in new[] { "Proveedor", "Valor", "Fecha" }.Select((c, i) => (c, i))) ws.Cell(3, i + 1).Value = c;
        for (var n = 1; n <= 600; n++)
        {
            ws.Cell(3 + n, 1).Value = n % 3 == 0 ? "Aseo Total" : "Vigilancia Ltda";
            ws.Cell(3 + n, 2).Value = n * 1000;
            ws.Cell(3 + n, 3).Value = new DateTime(2026, 12, 1).AddDays(n % 28);
        }
        ws.Cell(604, 1).Value = "Aseo Total";
        ws.Cell(604, 2).Value = "por definir";
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task Paty_calcula_sobre_todas_las_filas_del_archivo_y_solo_para_su_dueno()
    {
        var t = await SeedPatyAsync("[PATY] archivos");
        var otro = await SeedPatyAsync("[PATY] archivos B");
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid();
        try
        {
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest(Modulo: "/tareas"), Ct);
            // Sin archivo de datos las tools archivo_* no se le entregan al modelo.
            var sin = new Motor(this, t);
            await Conv(t, sin.Ia).ResponderAsync(ana, Pregunta(c.Id, "hola"), "tok", Ct);
            Assert.DoesNotContain("archivo_consultar", sin.Expuestas);

            var a = (await Paty(t).AdjuntarAsync(ana, c.Id, "pagos.xlsx", "application/octet-stream", ExcelDePrueba(), null, Ct))!;
            Assert.Equal(601, a.Filas);
            var con = new Motor(this, t);
            await Conv(t, con.Ia).ResponderAsync(ana, Pregunta(c.Id, "hola"), "tok", Ct);
            Assert.Contains("archivo_consultar", con.Expuestas);
            var ia = new IaPatyFalsa("ok");
            await Conv(t, ia).ResponderAsync(ana, Pregunta(c.Id, "\u00bfcu\u00e1nto suma?"), "tok", Ct);
            Assert.Contains($"archivoId={a.Id}", ia.Prompt);
            Assert.Contains("601 filas", ia.Prompt);
            Assert.DoesNotContain("600000", ia.Prompt);   // las filas no van al modelo

            await using var db = AppDb(t);
            async Task<ArchivoConsultaResultado> Consulta(Guid quien, List<PatyFiltro>? f = null, string? op = null, string? grupo = null, string? orden = null, int mostrar = 0)
                => await PatyArchivoTools.Consultar(db, new HttpUsuario(quien), a.Id, Ct, filtros: f, operacion: op, columnaValor: op is null ? null : "valor", agruparPor: grupo, ordenarPor: orden, descendente: true, mostrar: mostrar);
            var total = await Consulta(ana, op: "suma");
            Assert.True(total.Exito, total.Mensaje);
            Assert.Equal((601, 180_300_000m), (total.Total, total.Valor));
            Assert.Contains("1 fila(s)", total.Mensaje);   // "por definir" no es un numero: se avisa
            var grupos = (await Consulta(ana, op: "suma", grupo: "Proveedor")).Grupos!;
            Assert.Equal(new[] { ("Vigilancia Ltda", 400, (decimal?)120_000_000m), ("Aseo Total", 201, (decimal?)60_300_000m) }, grupos.Select(g => (g.Grupo, g.Filas, g.Valor)).ToArray());
            Assert.Equal("600000", (await Consulta(ana, orden: "Valor", mostrar: 1)).Filas![0]["Valor"]);
            Assert.Equal(3, (await Consulta(ana, new() { new("Valor", "mayor", "597.000"), new("Fecha", "mayor o igual", "2026-12-01") })).Total);
            Assert.Contains("Columnas:", (await Consulta(ana, new() { new("Correo", "igual", "x") })).Mensaje);

            // Ni otro usuario, ni otra copropiedad, ni una conversacion eliminada.
            Assert.False((await Consulta(beto)).Exito);
            await using (var dbB = AppDb(otro))
                Assert.False((await PatyArchivoTools.Consultar(dbB, new HttpUsuario(ana), a.Id, Ct)).Exito);
            Assert.True(await Conv(t).EliminarAsync(ana, c.Id, Ct));
            Assert.False((await Consulta(ana)).Exito);

            // CSV en Latin-1 (como lo guarda Excel en espanol) y un Excel danado.
            var c2 = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest(), Ct);
            Assert.Equal(1, (await Paty(t).AdjuntarAsync(ana, c2.Id, "lista.csv", "text/csv", Encoding.Latin1.GetBytes("Se\u00f1or;Valor\nMu\u00f1oz;5\n"), null, Ct))!.Filas);
            Assert.Contains("No pude abrir", (await Assert.ThrowsAsync<InvalidOperationException>(() => Paty(t).AdjuntarAsync(ana, c2.Id, "roto.xlsx", "", new byte[] { 1, 2, 3 }, null, Ct))).Message);
        }
        finally { await LimpiarPatyAsync(t, otro); }
    }

    [Fact]
    public async Task Paty_guarda_una_conversacion_por_modulo_y_usuario()
    {
        var t = await SeedPatyAsync("[PATY] modulos");
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid();
        try
        {
            async Task<Guid> Crear(Guid quien, string? modulo, string texto)
                => (await Conv(t).CrearAsync(quien, ConMensaje(texto) with { Modulo = modulo }, Ct)).Id;
            var tarea1 = await Crear(ana, "/tareas", "Uno");
            var pqr = await Crear(ana, "/pqrs", "Dos");
            var tarea2 = await Crear(ana, "tableros", "Tres");
            var general = await Crear(ana, null, "Cuatro");
            await Crear(beto, "/tareas", "De Beto");

            async Task<Guid[]> En(string? modulo) => (await Conv(t).ListarAsync(ana, Ct, modulo)).Select(x => x.Id).ToArray();
            Assert.Equal(new[] { tarea2, tarea1 }, await En("tareas"));
            Assert.Equal(new[] { pqr }, await En("/pqrsd/123"));
            Assert.Empty(await En("reservas"));
            Assert.Equal(4, (await En(null)).Length);
            // Una fijada no le gana a la mas reciente: el panel abre la ultima.
            await Conv(t).ActualizarAsync(ana, tarea1, new ActualizarPatyConversacionRequest(Fijada: true), Ct);
            Assert.Equal(tarea2, (await En("tareas"))[0]);
            var todas = await Conv(t).ListarAsync(ana, Ct);
            Assert.Equal("Tareas", todas.Single(x => x.Id == tarea2).Modulo);
            Assert.Null(todas.Single(x => x.Id == general).Modulo);
        }
        finally { await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task Paty_confirma_con_los_datos_exactos_que_propuso()
    {
        var t = await SeedPatyAsync("[PATY] exacta");
        var ana = Guid.NewGuid();
        try
        {
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest(), Ct);
            const string args = """{"titulo":"Revisar bomba","vencimiento":"2027-01-15","dryRun":true}""";
            await Conv(t, new IaPatyFalsa("Te la propongo", new AiToolCall("0", "crear_tarea", """{"titulo":"mala"}""", Fallo: true), new AiToolCall("1", "crear_tarea", args))).ResponderAsync(ana, Pregunta(c.Id, "crea la tarea"), "tok", Ct);
            var ia = new IaPatyFalsa("Creada", new AiToolCall("2", "crear_tarea", args));
            Assert.True((await Conv(t, ia).ResponderAsync(ana, new AsistenteMensajeRequest(null, ConfirmarAccion: true, ConversacionId: c.Id), "tok", Ct))!.Ok);
            Assert.Contains("crear_tarea " + args, ia.Prompt);
            Assert.DoesNotContain("\"mala\"", ia.Prompt);
            // En la siguiente pregunta ya no va.
            var luego = new IaPatyFalsa("ok");
            await Conv(t, luego).ResponderAsync(ana, Pregunta(c.Id, "gracias"), "tok", Ct);
            Assert.DoesNotContain(args, luego.Prompt);
        }
        finally { await LimpiarPatyAsync(t); }
    }

    [Fact]
    public async Task Paty_elimina_documentos_y_widgets_propios()
    {
        var t = await SeedPatyAsync("[PATY] eliminar");
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid();
        try
        {
            var c = await Conv(t).CrearAsync(ana, ConMensaje("Hola"), Ct);
            Guid doc, wid;
            await using (var db = AppDb(t))
            {
                var d = new PatyDocumento { ConversacionId = c.Id, Titulo = "Informe" };
                db.PatyDocumentos.Add(d);
                db.PatyDocumentoVersiones.Add(new PatyDocumentoVersion { DocumentoId = d.Id, N = 1, Html = "<p>x</p>", Nota = "v1" });
                var w = new PatyWidget { UsuarioId = ana, ConversacionId = c.Id, Titulo = "W", Tool = "pqrsd_por_estado", Vista = "BarrasH", Version = 1, Fijado = true };
                db.PatyWidgets.Add(w);
                await db.SaveChangesAsync();
                (doc, wid) = (d.Id, w.Id);
            }
            var docs = Docs(t, Falso<Propia.Application.Comunicaciones.IComunicacionesService>.Crear().Item2);
            var widgets = Widgets(t, out _);
            Assert.False(await docs.EliminarAsync(beto, doc, Ct));
            Assert.False(await widgets.EliminarAsync(beto, wid, Ct));
            Assert.True(await docs.EliminarAsync(ana, doc, Ct));
            Assert.True(await widgets.EliminarAsync(ana, wid, Ct));
            Assert.False(await docs.EliminarAsync(ana, doc, Ct));
            Assert.Empty(await widgets.ListarAsync(ana, soloFijados: true, Ct));
            await using (var db = AppDb(t)) Assert.Equal(0, await db.PatyDocumentoVersiones.CountAsync());
            Assert.NotNull(await Conv(t).ObtenerAsync(ana, c.Id, Ct));   // la conversacion sigue
        }
        finally { await LimpiarPatyAsync(t); }
    }
}
