using System.Globalization;
using System.Net;
using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Documents;
using Propia.Application.Reportes;
using Propia.Domain.Entities;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Reportes;

/// <summary>Un informe legible (InformeDto) convertido en PDF con el membrete de la copropiedad o en Excel.</summary>
public sealed class InformeExportador : IInformeExportador
{
    private static readonly CultureInfo Co = new("es-CO");
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IMembreteDocumentBuilder _hoja;
    private readonly IHtmlToPdfService _pdf;

    public InformeExportador(PropiaDbContext db, ITenantContext tenant, IMembreteDocumentBuilder hoja, IHtmlToPdfService pdf)
    {
        _db = db;
        _tenant = tenant;
        _hoja = hoja;
        _pdf = pdf;
    }

    public async Task<(byte[] Contenido, string Nombre)?> PdfAsync(Guid reporteId, CancellationToken ct)
    {
        if (await LeerAsync(reporteId, ct) is not var (informe, periodo, copropiedad)) return null;
        var (enc, pie) = await new Plantillas.MembretesService(_db, _tenant).ParaDocumentoAsync(null, null, ct);
        var html = _hoja.Construir(copropiedad, new MembreteDocContenido("Informe", "Per\u00edodo", periodo, DateTimeOffset.UtcNow, Cuerpo(informe)), enc, pie);
        return (await _pdf.RenderAsync(html, ct), $"{informe.Titulo}.pdf");
    }

    public async Task<(byte[] Contenido, string Nombre)?> ExcelAsync(Guid reporteId, CancellationToken ct)
    {
        if (await LeerAsync(reporteId, ct) is not var (informe, periodo, copropiedad)) return null;
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Informe");
        ws.Cell(1, 1).SetValue(informe.Titulo).Style.Font.SetBold().Font.SetFontSize(15);
        ws.Cell(2, 1).SetValue($"{copropiedad.Nombre} - {periodo}");
        ws.Cell(3, 1).SetValue(informe.Resumen);
        var f = 5;
        foreach (var c in informe.Cifras)
        {
            ws.Cell(f, 1).SetValue(c.Etiqueta).Style.Font.SetBold();
            Poner(ws.Cell(f, 2), c.Valor);
            if (c.Nota is not null) ws.Cell(f, 3).SetValue(c.Nota);
            f++;
        }
        foreach (var t in informe.Tablas)
        {
            f++;
            ws.Cell(f++, 1).SetValue(t.Titulo).Style.Font.SetBold().Font.SetFontSize(12);
            for (var i = 0; i < t.Columnas.Count; i++)
                ws.Cell(f, i + 1).SetValue(t.Columnas[i]).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F1ECFD")).Border.SetBottomBorder(XLBorderStyleValues.Thin);
            f++;
            if (t.Filas.Count == 0) ws.Cell(f++, 1).SetValue(t.SiVacia);
            foreach (var fila in t.Filas)
            {
                for (var i = 0; i < fila.Count; i++)
                    if (t.Numericas.Contains(i)) Poner(ws.Cell(f, i + 1), fila[i]); else ws.Cell(f, i + 1).SetValue(fila[i]);
                f++;
            }
        }
        ws.Columns().AdjustToContents(5, f, 12, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return (ms.ToArray(), $"{informe.Titulo}.xlsx");
    }

    // El numero va como numero para poder sumarlo en Excel.
    private static void Poner(IXLCell celda, string valor)
    {
        celda.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        if (decimal.TryParse(valor, NumberStyles.Number, Co, out var n)) celda.SetValue(n); else celda.SetValue(valor);
    }

    private async Task<(InformeDto Informe, string Periodo, Tenant Copropiedad)?> LeerAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.ReporteGenerados.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null || InformeDto.Leer(r.ResultadoJson) is not { } informe) return null;
        var t = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.TenantId, ct);
        return t is null ? null : (informe, $"{r.PeriodoInicio.ToString("d MMM yyyy", Co)} al {r.PeriodoFin.ToString("d MMM yyyy", Co)}", t);
    }

    private static string Cuerpo(InformeDto i)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.Append($"<h2 style=\"margin:0 0 4px\">{E(i.Titulo)}</h2><p style=\"margin:0 0 14px\">{E(i.Resumen)}</p>");
        sb.Append("<table style=\"width:100%;border-collapse:separate;border-spacing:6px 0;margin:0 -6px 16px\"><tr>");
        foreach (var c in i.Cifras)
            sb.Append("<td style=\"border:1px solid #ddd;border-radius:8px;padding:8px 10px;vertical-align:top\">")
              .Append($"<div style=\"font-size:9.5px;color:#555\">{E(c.Etiqueta)}</div><div style=\"font-size:17px;font-weight:700\">{E(c.Valor)}</div>")
              .Append(c.Nota is null ? "" : $"<div style=\"font-size:8.5px;color:#777\">{E(c.Nota)}</div>").Append("</td>");
        sb.Append("</tr></table>");
        foreach (var t in i.Tablas)
        {
            sb.Append($"<h3 style=\"margin:14px 0 6px;font-size:13px\">{E(t.Titulo)}</h3>");
            if (t.Filas.Count == 0) { sb.Append($"<p style=\"color:#777\">{E(t.SiVacia)}</p>"); continue; }
            sb.Append("<table style=\"width:100%;border-collapse:collapse;font-size:10.5px\"><thead><tr>");
            for (var c = 0; c < t.Columnas.Count; c++) sb.Append($"<th style=\"{Lado(t, c)};border-bottom:1.5px solid #999;padding:4px 6px\">{E(t.Columnas[c])}</th>");
            sb.Append("</tr></thead><tbody>");
            foreach (var fila in t.Filas)
            {
                sb.Append("<tr style=\"break-inside:avoid\">");
                for (var c = 0; c < fila.Count; c++) sb.Append($"<td style=\"{Lado(t, c)};border-bottom:1px solid #e3e3e3;padding:4px 6px;vertical-align:top\">{E(fila[c])}</td>");
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table>");
        }
        return sb.ToString();
    }

    private static string Lado(InformeTablaDto t, int c) => t.Numericas.Contains(c) ? "text-align:right" : "text-align:left";
}
