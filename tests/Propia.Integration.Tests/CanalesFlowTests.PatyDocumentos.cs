using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Api.Mcp;
using Propia.Application.Cartera;
using Propia.Application.Common;
using Propia.Application.Comunicaciones;
using Propia.Application.Documentos;
using Propia.Application.Documents;
using Propia.Application.InfraestructuraIa;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.InfraestructuraIa;
using Propia.Infrastructure.Persistence;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Paty Studio, Ola 3: documentos con versiones, saneo del HTML, edicion a mano, accion final (una vez por version, solo
/// borradores o archivos) y aislamiento por usuario y copropiedad. Contra PostgreSQL real; Comunicaciones, Expedientes y
/// el PDF son falsos que anotan lo que se les pidio.
/// </summary>
public partial class CanalesFlowTests
{
    private const string Agua = "Listo.\n[DOCUMENTO tipo=\"Comunicado\" titulo=\"Corte de agua\" accion=\"nuevo\"]<h1>Corte</h1><p>S\u00e1bado</p>[/DOCUMENTO]";

    [Theory]
    [InlineData("<p onclick=\"x()\" style=\"color:red\" class=\"a\">Hola</p>", "<p>Hola</p>")]
    [InlineData("<p>a</p><script>alert(1)</script><style>p{}</style><iframe src=\"//x\">y</iframe>", "<p>a</p>")]
    [InlineData("<a href=\"javascript:alert(1)\">clic</a><img src=x onerror=alert(1)>", "clic")]
    [InlineData("<section data-unidad=\"1-0101\" data-x=\"1\" id=\"z\"><p>Carta</p></section>", "<section data-unidad=\"1-0101\"><p>Carta</p></section>")]
    [InlineData("<svg><script>alert(1)</script></svg><p>b</p>", "<p>b</p>")]
    public void PatyDocumentos_el_html_se_sanea_con_lista_blanca(string sucio, string limpio)
        => Assert.Equal(limpio, PatyDocumentosService.Sanear(sucio));

    [Fact]
    public async Task PatyDocumentos_versiones_por_chat_y_a_mano_y_la_accion_solo_crea_un_borrador_una_vez()
    {
        var t = await SeedPatyAsync("[PATY] documentos");
        var otro = await SeedPatyAsync("[PATY] documentos B");
        Guid ana = Guid.NewGuid(), beto = Guid.NewGuid();
        try
        {
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest("Redacta un comunicado"), Ct);
            var r = (await Conv(t, new IaPatyFalsa(Agua)).ResponderAsync(ana, Pregunta(c.Id, "Redacta un comunicado"), "tok", Ct))!;
            Assert.Equal("Listo.", r.Texto);
            var id = r.Documento!.Id;
            Assert.Equal((PatyDocumentoTipo.Comunicado, "Corte de agua", 1, 1), (r.Documento.Tipo, r.Documento.Titulo, r.Documento.Version, r.Documento.Versiones));

            // "Hazlo mas corto" con el documento abierto: el modelo lo recibe y sale la version 2 del MISMO documento.
            var ia2 = new IaPatyFalsa("Ajustado.\n[DOCUMENTO tipo=\"Comunicado\" titulo=\"Corte de agua\" accion=\"version\" nota=\"M\u00e1s corto\"]<p>Sin agua el s\u00e1bado</p>[/DOCUMENTO]");
            r = (await Conv(t, ia2).ResponderAsync(ana, Pregunta(c.Id, "Hazlo m\u00e1s corto") with { DocumentoId = id }, "tok", Ct))!;
            Assert.Equal((id, 2), (r.Documento!.Id, r.Documento.Version));
            Assert.Contains("<h1>Corte</h1><p>S\u00e1bado</p>", ia2.Prompt);
            Assert.Contains("Entregaste el documento", ia2.Turnos[1].Text);

            var svc = Docs(t, out var com, out _);
            var d = (await svc.ObtenerAsync(ana, id, null, Ct))!;
            Assert.Equal(("<p>Sin agua el s\u00e1bado</p>", 2, "M\u00e1s corto"), (d.Html, d.Version, d.Versiones[1].Nota));
            Assert.Equal("<h1>Corte</h1><p>S\u00e1bado</p>", (await svc.ObtenerAsync(ana, id, 1, Ct))!.Html);

            // A mano: version nueva saneada; sin cambios no crea otra; vacio no se acepta.
            d = (await svc.GuardarVersionAsync(ana, id, "<p>Sin agua el s\u00e1bado 9</p><script>x</script>", Ct))!;
            Assert.Equal(("<p>Sin agua el s\u00e1bado 9</p>", 3, "Editado por ti", true), (d.Html, d.Version, d.Versiones[2].Nota, d.Versiones[2].DeUsuario));
            Assert.Equal(3, (await svc.GuardarVersionAsync(ana, id, d.Html, Ct))!.Version);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.GuardarVersionAsync(ana, id, "<p> </p>", Ct));

            // Otro usuario y otra copropiedad: no existe.
            foreach (var (s, quien) in new[] { (svc, beto), (Docs(otro, out _, out _), ana) })
            {
                Assert.Null(await s.ObtenerAsync(quien, id, null, Ct));
                Assert.Null(await s.GuardarVersionAsync(quien, id, "<p>x</p>", Ct));
                Assert.Null(await s.PdfAsync(quien, id, null, Ct));
                Assert.Null(await s.CrearComunicadoAsync(quien, id, 1, Ct));
            }

            // Accion final: dos clics a la vez crean UN borrador; la misma version no se repite; una nueva si se puede.
            var dobles = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
            {
                try { return (await Docs(t, com).CrearComunicadoAsync(ana, id, 3, Ct))?.Texto; } catch (InvalidOperationException) { return null; }
            }));
            Assert.Single(dobles, x => x is not null);
            var pedido = (CrearBorradorRequest)Assert.Single(com.Llamadas).Args![0]!;
            Assert.Equal("CrearBorradorAsync", com.Llamadas[0].Metodo);   // solo borrador: nunca EnviarAsync
            Assert.Equal(("Corte de agua", "<p>Sin agua el s\u00e1bado 9</p>"), (pedido.Asunto, pedido.CuerpoHtml));
            Assert.Equal((3, "/comunicaciones"), ((await svc.ObtenerAsync(ana, id, null, Ct))!.AccionVersion!.Value, (await svc.ObtenerAsync(ana, id, null, Ct))!.AccionUrl));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.GuardarEnExpedientesAsync(ana, id, 2, Ct));   // no corresponde al tipo

            // Si la accion falla, la version queda libre para intentarlo de nuevo.
            com.Metodos["CrearBorradorAsync"] = _ => throw new InvalidOperationException("Asunto requerido");
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CrearComunicadoAsync(ana, id, 2, Ct));
            Assert.Equal(3, (await svc.ObtenerAsync(ana, id, null, Ct))!.AccionVersion);

            // Reintentar descarta el documento que creo la respuesta anterior, sin tocar los demas.
            r = (await Conv(t, new IaPatyFalsa(Agua)).ResponderAsync(ana, Pregunta(c.Id, "Otro comunicado"), "tok", Ct))!;
            var segundo = r.Documento!.Id;
            Assert.NotEqual(id, segundo);
            await Conv(t, new IaPatyFalsa("Mejor no.")).ResponderAsync(ana, new AsistenteMensajeRequest(null, ConversacionId: c.Id, Reintentar: true), "tok", Ct);
            Assert.Null(await svc.ObtenerAsync(ana, segundo, null, Ct));
            var hilo = (await Conv(t).ObtenerAsync(ana, c.Id, Ct))!.Mensajes;
            Assert.Equal(new int?[] { 1, 2 }, hilo.Where(m => m.Documento is not null).Select(m => (int?)m.Documento!.Version).ToArray());
            Assert.All(hilo.Where(m => m.Documento is not null), m => Assert.Equal(3, m.Documento!.Versiones));

            // Al eliminar la conversacion, sus documentos dejan de verse.
            await Conv(t).EliminarAsync(ana, c.Id, Ct);
            Assert.Null(await svc.ObtenerAsync(ana, id, null, Ct));
        }
        finally { await LimpiarPatyAsync(t, otro); }
    }

    [Fact]
    public async Task PatyDocumentos_cartas_de_cobro_van_al_expediente_de_cada_unidad_y_no_adivina_las_que_no_existen()
    {
        var t = await SeedPatyAsync("[PATY] cartas");
        var ana = Guid.NewGuid();
        try
        {
            Guid u1, u2;
            await using (var db = AppDb(t))
            {
                var a = new UnidadPrivada { TenantId = t, Numero = "1-0101" };
                var b = new UnidadPrivada { TenantId = t, Numero = "1-0102" };
                db.UnidadesPrivadas.AddRange(a, b);
                await db.SaveChangesAsync();
                (u1, u2) = (a.Id, b.Id);
            }
            var c = await Conv(t).CrearAsync(ana, new CrearPatyConversacionRequest("Cartas"), Ct);
            const string Cartas = "Hice 3 cartas.[DOCUMENTO tipo=\"CartaCobro\" titulo=\"Cartas\"]<section data-unidad=\"1-0101\"><p>Debe 100</p></section>"
                + "<section data-unidad=\"9-9999\"><p>Debe 200</p></section><section data-unidad=\"1-0102\"><p>Debe 300</p></section>[/DOCUMENTO]";
            var id = (await Conv(t, new IaPatyFalsa(Cartas)).ResponderAsync(ana, Pregunta(c.Id, "Cartas"), "tok", Ct))!.Documento!.Id;

            var svc = Docs(t, out var com, out var fol);
            var r = (await svc.GuardarEnExpedientesAsync(ana, id, 1, Ct))!;
            Assert.StartsWith("2 cartas", r.Texto);
            Assert.Equal("9-9999: la unidad no existe", Assert.Single(r.Omitidos));
            var expedientes = fol.Llamadas.Where(l => l.Metodo == "AsegurarExpedienteAsync").Select(l => (Guid)l.Args![2]!).ToArray();
            Assert.Equal(new[] { u1, u2 }, expedientes);
            var cargas = fol.Llamadas.Where(l => l.Metodo == "CargarDocumentoAsync").ToList();
            Assert.Equal(2, cargas.Count);
            // Cada PDF lleva SOLO la carta de su unidad y queda en la carpeta interna de su expediente.
            var pdf1 = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(((CargarDocumentoRequest)cargas[0].Args![1]!).ContenidoBase64));
            Assert.Contains("Debe 100", pdf1);
            Assert.DoesNotContain("Debe 300", pdf1);
            Assert.Equal(u1, (Guid)cargas[0].Args![0]!);
            Assert.Empty(com.Llamadas);
        }
        finally
        {
            await using (var db = AppDb(t)) await db.UnidadesPrivadas.ExecuteDeleteAsync();
            await LimpiarPatyAsync(t);
        }
    }

    [Fact]
    public async Task Cartera_en_mora_exige_permiso_de_quien_pregunta_y_filtra_por_dias()
    {
        var t = await SeedPatyAsync("[PATY] mora");
        try
        {
            var tc = new TenantContext();
            tc.SetTenant(t);
            var (cartera, cc) = Falso<ICarteraService>.Crear();
            CarteraUnidadListaDto U(string n, decimal cap, int dias) => new(Guid.NewGuid(), n, null, cap, 10, cap + 10, dias, null, null, null, false);
            cc.Metodos["GetTableroAsync"] = _ => Task.FromResult(new CarteraTableroDto(new CarteraKpisDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), new[] { U("A", 500, 120), U("B", 300, 45), U("C", 100, 95) }));
            var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("persona_id", Guid.NewGuid().ToString()) }, "t")) } };
            async Task<CarteraEnMoraResultado> Pide(string rol, bool ver, int dias)
            {
                var (roles, rc) = Falso<IRolesService>.Crear();
                rc.Metodos["GetRolActorAsync"] = _ => Task.FromResult<string?>(rol);
                rc.Metodos["GetPermisosEfectivosAsync"] = _ => Task.FromResult<IReadOnlyList<PermisoMatrizDto>>(
                    ver ? new[] { new PermisoMatrizDto(ModuloCodigo.Cartera, AccionPermiso.Ver, true, default) } : Array.Empty<PermisoMatrizDto>());
                await using var db = AppDb(t);
                return await AsistenteCarteraTools.CarteraEnMora(cartera, db, tc, roles, http, dias, Ct);
            }
            var sin = await Pide("Auxiliar", ver: false, 0);
            Assert.False(sin.Exito);
            Assert.Empty(sin.Unidades);
            Assert.Equal(0, sin.SaldoTotal);
            Assert.Equal(3, (await Pide("Auxiliar", ver: true, 0)).TotalUnidades);
            var mas90 = await Pide("Administrador", ver: false, 90);
            Assert.Equal(new[] { "A", "C" }, mas90.Unidades.Select(u => u.Unidad).ToArray());
            Assert.Equal(620, mas90.SaldoTotal);
            Assert.Equal("Mas de 90 dias", Assert.Single(mas90.PorRango).Rango);
        }
        finally { await LimpiarPatyAsync(t); }
    }

    // =============================== falsos ===============================

    private PatyDocumentosService Docs(Guid tenant, out Falso<IComunicacionesService> com, out Falso<IFoldersService> fol)
    {
        (_, com) = Falso<IComunicacionesService>.Crear();
        com.Metodos["CrearBorradorAsync"] = _ => Task.FromResult<ComunicadoDetalleDto>(null!);
        return Docs(tenant, com, out fol);
    }

    private PatyDocumentosService Docs(Guid tenant, Falso<IComunicacionesService> com) => Docs(tenant, com, out _);

    private PatyDocumentosService Docs(Guid tenant, Falso<IComunicacionesService> com, out Falso<IFoldersService> fol)
    {
        var tc = new TenantContext();
        tc.SetTenant(tenant);
        var (hoja, h) = Falso<IMembreteDocumentBuilder>.Crear();
        h.Metodos["Construir"] = a => ((MembreteDocContenido)a![1]!).CuerpoHtml;
        var (pdf, p) = Falso<IHtmlToPdfService>.Crear();
        p.Metodos["RenderAsync"] = a => Task.FromResult(System.Text.Encoding.UTF8.GetBytes((string)a![0]!));
        (var folders, fol) = Falso<IFoldersService>.Crear();
        fol.Metodos["ExpedientePorOrigenAsync"] = _ => Task.FromResult<ExpedienteDto?>(null);
        // El folder raiz del expediente falso usa el id de la unidad, para saber a donde fue cada carta.
        fol.Metodos["AsegurarExpedienteAsync"] = a => Task.FromResult(new ExpedienteDto((Guid)a![2]!, "x", null, null, null, null, Array.Empty<ExpedienteSubcarpetaDto>()));
        fol.Metodos["CargarDocumentoAsync"] = _ => Task.FromResult<FolderDocumentoDto>(null!);
        return new PatyDocumentosService(AppDb(tenant), tc, hoja, pdf, (IComunicacionesService)(object)com, folders);
    }
}
