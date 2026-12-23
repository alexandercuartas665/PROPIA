using AngleSharp.Html.Parser;
using Ganss.Xss;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Comunicaciones;
using Propia.Application.Documentos;
using Propia.Application.Documents;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.InfraestructuraIa;

/// <summary>
/// Documentos que Paty redacta (Paty Studio, Ola 3): versiones, edicion a mano, PDF con membrete y la accion final. La
/// accion nunca envia nada: crea un borrador de comunicado o guarda PDF en Expedientes, y se ejecuta una vez por version.
/// </summary>
public sealed class PatyDocumentosService : IPatyDocumentosService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IMembreteDocumentBuilder _hoja;
    private readonly IHtmlToPdfService _pdf;
    private readonly IComunicacionesService _comunicaciones;
    private readonly IFoldersService _folders;

    public PatyDocumentosService(PropiaDbContext db, ITenantContext tenant, IMembreteDocumentBuilder hoja, IHtmlToPdfService pdf,
        IComunicacionesService comunicaciones, IFoldersService folders)
    {
        _db = db;
        _tenant = tenant;
        _hoja = hoja;
        _pdf = pdf;
        _comunicaciones = comunicaciones;
        _folders = folders;
    }

    // =============================== saneo ===============================

    private static readonly HtmlSanitizer Saneador = CrearSaneador();

    /// <summary>Lista blanca corta: estructura de un documento, sin scripts, estilos, imagenes, enlaces ni clases. Lo que no
    /// esta permitido se quita conservando su texto (salvo script/style, que se van con todo).</summary>
    private static HtmlSanitizer CrearSaneador()
    {
        var s = new HtmlSanitizer { KeepChildNodes = true };
        s.AllowedTags.Clear();
        foreach (var t in new[] { "h1", "h2", "h3", "h4", "p", "br", "hr", "b", "strong", "i", "em", "u", "ul", "ol", "li", "table", "thead", "tbody", "tfoot", "tr", "th", "td", "blockquote", "section", "div" })
            s.AllowedTags.Add(t);
        s.AllowedAttributes.Clear();
        foreach (var a in new[] { "colspan", "rowspan", "data-unidad" }) s.AllowedAttributes.Add(a);
        s.AllowedCssProperties.Clear();
        s.AllowedSchemes.Clear();
        s.RemovingTag += (_, e) => { if (e.Tag.LocalName is "script" or "style" or "iframe" or "object" or "embed" or "noscript" or "template" or "svg" or "math") e.Tag.InnerHtml = ""; };
        return s;
    }

    public static string Sanear(string? html)
    {
        var h = (html ?? "").Replace("\0", "");
        if (h.Length > PatyDocumentos.MaxHtml) throw new InvalidOperationException("El documento es demasiado largo.");
        return Saneador.Sanitize(h).Trim();
    }

    public static string TextoPlano(string html) => (new HtmlParser().ParseDocument(html).Body?.TextContent ?? "").Trim();

    // =============================== documento y versiones ===============================

    private IQueryable<PatyDocumento> Mios(Guid usuarioId)
        => _db.PatyDocumentos.Where(d => d.Conversacion!.UsuarioId == usuarioId && d.Conversacion.EliminadaAt == null);

    public async Task<bool> EliminarAsync(Guid usuarioId, Guid documentoId, CancellationToken ct = default)
        => await Mios(usuarioId).Where(d => d.Id == documentoId).ExecuteDeleteAsync(ct) > 0;   // las versiones se van en cascada

    public async Task<IReadOnlyList<PatyDocumentoResumenDto>> ListarAsync(Guid usuarioId, CancellationToken ct = default)
    {
        var docs = await Mios(usuarioId).AsNoTracking().Select(d => new { d.Id, d.ConversacionId, Conversacion = d.Conversacion!.Titulo, d.Tipo, d.Titulo })
            .ToListAsync(ct);
        var ids = docs.Select(d => d.Id).ToList();
        var ultimas = (await _db.PatyDocumentoVersiones.AsNoTracking().Where(v => ids.Contains(v.DocumentoId))
                .GroupBy(v => v.DocumentoId).Select(g => g.OrderByDescending(v => v.N).First()).ToListAsync(ct)).ToDictionary(v => v.DocumentoId);
        return docs.Where(d => ultimas.ContainsKey(d.Id)).Select(d =>
        {
            var v = ultimas[d.Id];
            var texto = string.Join(' ', TextoPlano(v.Html).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return new PatyDocumentoResumenDto(d.Id, d.ConversacionId, d.Conversacion, d.Tipo, d.Titulo, v.N, texto.Length > 220 ? texto[..220] + "\u2026" : texto, v.CreatedAt);
        }).OrderByDescending(d => d.Fecha).Take(200).ToList();
    }

    public async Task<PatyDocumentoDto?> ObtenerAsync(Guid usuarioId, Guid documentoId, int? version = null, CancellationToken ct = default)
    {
        var d = await Mios(usuarioId).AsNoTracking().FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return null;
        var versiones = await _db.PatyDocumentoVersiones.AsNoTracking().Where(v => v.DocumentoId == documentoId).OrderBy(v => v.N)
            .Select(v => new PatyDocumentoVersionDto(v.N, v.Nota, v.AutorEsUsuario, v.CreatedAt)).ToListAsync(ct);
        var n = version ?? (versiones.Count == 0 ? 0 : versiones[^1].N);
        var html = await _db.PatyDocumentoVersiones.AsNoTracking().Where(v => v.DocumentoId == documentoId && v.N == n).Select(v => v.Html).FirstOrDefaultAsync(ct);
        return html is null ? null : new PatyDocumentoDto(d.Id, d.ConversacionId, d.Tipo, d.Titulo, n, html, versiones, d.AccionVersion, d.AccionTexto, d.AccionUrl);
    }

    public async Task<PatyDocumentoDto?> GuardarVersionAsync(Guid usuarioId, Guid documentoId, string? html, CancellationToken ct = default)
    {
        var actual = await ObtenerAsync(usuarioId, documentoId, null, ct);
        if (actual is null) return null;
        var limpio = Sanear(html);
        if (TextoPlano(limpio).Length == 0) throw new InvalidOperationException("El documento no puede quedar vac\u00edo.");
        if (limpio == actual.Html) return actual;
        _db.PatyDocumentoVersiones.Add(new PatyDocumentoVersion { DocumentoId = documentoId, N = actual.Version + 1, Html = limpio, Nota = "Editado por ti", AutorEsUsuario = true });
        try { await _db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new InvalidOperationException("El documento cambi\u00f3 mientras lo editabas. \u00c1brelo de nuevo."); }
        return await ObtenerAsync(usuarioId, documentoId, null, ct);
    }

    // =============================== PDF ===============================

    public async Task<(byte[] Pdf, string Nombre)?> PdfAsync(Guid usuarioId, Guid documentoId, int? version = null, CancellationToken ct = default)
        => await ObtenerAsync(usuarioId, documentoId, version, ct) is { } d ? (await RenderAsync(d.Tipo, d.Html, "Versi\u00f3n", d.Version.ToString(), ct), Archivo(d.Titulo) + ".pdf") : null;

    private async Task<byte[]> RenderAsync(string tipo, string html, string dato, string valor, CancellationToken ct)
    {
        var t = await _db.Tenants.AsNoTracking().FirstAsync(x => x.Id == _tenant.CurrentTenantId, ct);
        var (enc, pie) = await new Plantillas.MembretesService(_db, _tenant).ParaDocumentoAsync(null, null, ct);
        // Los datos faltantes que marco el modelo ([por confirmar: ...]) salen tal cual: el usuario los ve antes de usarlo.
        var hoja = _hoja.Construir(t, new MembreteDocContenido(Nombre(tipo), dato, valor, DateTimeOffset.UtcNow, Sanear(html)), enc, pie);
        return await _pdf.RenderAsync(hoja, ct);
    }

    private static string Nombre(string tipo) => tipo switch
    {
        PatyDocumentoTipo.Comunicado => "Comunicado",
        PatyDocumentoTipo.CartaCobro => "Carta de cobro",
        PatyDocumentoTipo.Informe => "Informe",
        _ => "Documento",
    };

    private static string Archivo(string titulo)
    {
        var s = string.Join(' ', string.Concat(titulo.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' ? c : ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.');
        return s.Length == 0 ? "documento" : s.Length > 100 ? s[..100].TrimEnd() : s;
    }

    // =============================== accion final ===============================

    public Task<PatyAccionResultadoDto?> CrearComunicadoAsync(Guid usuarioId, Guid documentoId, int version, CancellationToken ct = default)
        => EjecutarAsync(usuarioId, documentoId, version, d => d.Tipo == PatyDocumentoTipo.Comunicado, async d =>
        {
            var asunto = d.Titulo.Length < 5 ? "Comunicado " + d.Titulo : d.Titulo;
            await _comunicaciones.CrearBorradorAsync(new CrearBorradorRequest(null, TipoComunicadoBase.Circular, asunto, d.Html, null, false), ct);
            return new PatyAccionResultadoDto("Borrador creado en Comunicaciones", "/comunicaciones", Array.Empty<string>());
        }, ct);

    public Task<PatyAccionResultadoDto?> GuardarEnExpedientesAsync(Guid usuarioId, Guid documentoId, int version, CancellationToken ct = default)
        => EjecutarAsync(usuarioId, documentoId, version, d => d.Tipo != PatyDocumentoTipo.Comunicado, async d =>
        {
            if (d.Tipo == PatyDocumentoTipo.CartaCobro) return await GuardarCartasAsync(d, ct);
            await CargarAsync(await _folders.DestinoGeneralAsync(ct), d.Titulo, await RenderAsync(d.Tipo, d.Html, "Versi\u00f3n", d.Version.ToString(), ct), ct);
            return new PatyAccionResultadoDto("PDF guardado en Expedientes, carpeta Documentos generales", "/documentos", Array.Empty<string>());
        }, ct);

    private async Task<PatyAccionResultadoDto> GuardarCartasAsync(PatyDocumentoDto d, CancellationToken ct)
    {
        var cartas = Cartas(d.Html);
        if (cartas.Count == 0) throw new InvalidOperationException("No encuentro cartas separadas por unidad en el documento. P\u00eddele a la asistente una carta por unidad.");
        if (cartas.Count > PatyDocumentos.MaxCartas) throw new InvalidOperationException($"Son {cartas.Count} cartas; el m\u00e1ximo por documento es {PatyDocumentos.MaxCartas}. Div\u00eddelas en varios documentos.");
        var numeros = cartas.Select(c => c.Unidad).ToList();
        var unidades = (await _db.UnidadesPrivadas.AsNoTracking().Where(u => numeros.Contains(u.Numero)).Select(u => new { u.Id, u.Numero }).ToListAsync(ct))
            .GroupBy(u => u.Numero).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
        var omitidas = new List<string>();
        var n = 0;
        foreach (var (unidad, html) in cartas)
        {
            // Una unidad que no existe (o repetida en la copropiedad) no se adivina: se informa.
            if (!unidades.TryGetValue(unidad, out var ids) || ids.Count != 1) { omitidas.Add($"{unidad}: {(ids is null ? "la unidad no existe" : "hay varias unidades con ese n\u00famero")}"); continue; }
            var exp = await _folders.ExpedientePorOrigenAsync(ExpedienteReglas.OrigenUnidad, ids[0], ct)
                ?? await _folders.AsegurarExpedienteAsync(ExpedienteReglas.SistemaUnidad, ExpedienteReglas.OrigenUnidad, ids[0], "Unidad " + unidad, unidad.Length > 40 ? unidad[..40] : unidad, ct);
            var carpeta = exp.Subcarpetas.FirstOrDefault(s => s.RolVista == RolVistaFolder.Interna)?.Id ?? exp.FolderId;
            await CargarAsync(carpeta, $"Carta de cobro {unidad} {DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)):yyyy-MM-dd}", await RenderAsync(d.Tipo, html, "Unidad", unidad, ct), ct);
            n++;
        }
        if (n == 0) throw new InvalidOperationException("Ninguna carta se pudo guardar. " + string.Join("; ", omitidas) + ".");
        return new PatyAccionResultadoDto(n == 1 ? "1 carta guardada en el expediente de su unidad" : $"{n} cartas guardadas, cada una en el expediente de su unidad", "/documentos", omitidas);
    }

    /// <summary>Una carta por seccion con data-unidad (primera por unidad).</summary>
    public static IReadOnlyList<(string Unidad, string Html)> Cartas(string html)
        => new HtmlParser().ParseDocument(html).QuerySelectorAll("[data-unidad]")
            .Select(e => (Unidad: (e.GetAttribute("data-unidad") ?? "").Trim(), Html: e.InnerHtml))
            .Where(x => x.Unidad.Length > 0 && !string.IsNullOrWhiteSpace(x.Html)).DistinctBy(x => x.Unidad, StringComparer.OrdinalIgnoreCase).ToList();

    private async Task CargarAsync(Guid carpeta, string nombre, byte[] pdf, CancellationToken ct)
    {
        var archivo = Archivo(nombre);
        await _folders.CargarDocumentoAsync(carpeta, new CargarDocumentoRequest(archivo + ".pdf", "application/pdf", pdf.LongLength, Convert.ToBase64String(pdf), archivo,
            NotasCambio: "Redactado con la asistente de IA"), ct);
    }

    /// <summary>Marca la version como ejecutada ANTES de actuar (dos clics no crean dos borradores) y la libera si falla.</summary>
    private async Task<PatyAccionResultadoDto?> EjecutarAsync(Guid usuarioId, Guid documentoId, int version, Func<PatyDocumentoDto, bool> aplica,
        Func<PatyDocumentoDto, Task<PatyAccionResultadoDto>> accion, CancellationToken ct)
    {
        var d = await ObtenerAsync(usuarioId, documentoId, version, ct);
        if (d is null) return null;
        if (!aplica(d)) throw new InvalidOperationException("Esa acci\u00f3n no corresponde a este tipo de documento.");
        var fila = _db.PatyDocumentos.Where(x => x.Id == documentoId);
        if (await fila.Where(x => x.AccionVersion == null || x.AccionVersion != version)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.AccionVersion, version).SetProperty(x => x.AccionTexto, (string?)null).SetProperty(x => x.AccionUrl, (string?)null), ct) == 0)
            throw new InvalidOperationException("Esta versi\u00f3n ya se guard\u00f3. Si la cambias, podr\u00e1s guardarla de nuevo.");
        try
        {
            var r = await accion(d);
            await fila.ExecuteUpdateAsync(u => u.SetProperty(x => x.AccionTexto, r.Texto).SetProperty(x => x.AccionUrl, r.Url), CancellationToken.None);
            return r;
        }
        catch
        {
            await fila.ExecuteUpdateAsync(u => u.SetProperty(x => x.AccionVersion, d.AccionVersion).SetProperty(x => x.AccionTexto, d.AccionTexto).SetProperty(x => x.AccionUrl, d.AccionUrl), CancellationToken.None);
            throw;
        }
    }
}
