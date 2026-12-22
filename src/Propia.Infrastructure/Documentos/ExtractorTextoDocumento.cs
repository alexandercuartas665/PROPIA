using System.Text;
using Propia.Application.Ocr;

namespace Propia.Infrastructure.Documentos;

/// <summary>
/// Texto de un archivo para darselo a la IA: texto plano, Word y Excel se leen en local; PDF e imagenes con el
/// extractor de IA configurado en Super Admin. Lo usan el chat de Expedientes y los adjuntos de Paty.
/// </summary>
public sealed class ExtractorTextoDocumento
{
    private readonly IAiDocumentExtractor _extractor;

    public ExtractorTextoDocumento(IAiDocumentExtractor extractor) => _extractor = extractor;

    /// <summary>Texto del archivo, de donde salio (texto | office | ia | ninguna) y el motivo si no se pudo leer.</summary>
    public async Task<(string? texto, string fuente, string? error)> ExtraerAsync(byte[] bytes, string nombre, string mime, CancellationToken ct)
    {
        var ext = (Path.GetExtension(nombre) ?? "").TrimStart('.').ToLowerInvariant();
        if (ext is "txt" or "csv" or "tsv" or "md" or "json" or "xml" or "log" or "rtf" || mime.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
            return (DecodificarTexto(bytes), "texto", null);
        if (ext == "docx")
        {
            try { return (WordATexto(bytes), "office", null); } catch (Exception ex) { return (null, "office", "Word ilegible: " + ex.Message); }
        }
        if (ext is "xlsx" or "xlsm")
        {
            try { return (ExcelATexto(bytes), "office", null); } catch (Exception ex) { return (null, "office", "Excel ilegible: " + ex.Message); }
        }
        var esPdf = ext == "pdf" || mime.Contains("pdf", StringComparison.OrdinalIgnoreCase);
        var esImg = mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || ext is "png" or "jpg" or "jpeg" or "webp" or "gif" or "bmp";
        if (esPdf || esImg)
        {
            if (!await _extractor.DisponibleAsync(ct)) return (null, "ia", "El motor de extracción con IA no está configurado (Super Admin).");
            var campos = new[] { new CampoObjetivo("texto_completo", "Transcripción literal y completa de todo el texto legible del documento, en orden de lectura, sin resumir.", "texto") };
            var r = await _extractor.ExtraerAsync(bytes, string.IsNullOrWhiteSpace(mime) ? (esPdf ? "application/pdf" : "image/png") : mime, nombre, campos, "folders", ct);
            if (!r.Ok) return (null, "ia", r.Error);
            var t = r.Campo("texto_completo") ?? r.TextoCompleto;
            return (t, "ia", string.IsNullOrWhiteSpace(t) ? "La IA no devolvió texto." : null);
        }
        return (null, "ninguna", "Tipo de archivo sin extracción de texto.");
    }

    private static string DecodificarTexto(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) bytes = bytes[3..];
        try { return new UTF8Encoding(false, true).GetString(bytes); } catch { return Encoding.Latin1.GetString(bytes); }
    }

    private static string WordATexto(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        using var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(ms, false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body is null) return "";
        var sb = new StringBuilder();
        foreach (var p in body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>())
        {
            var t = string.Concat(p.Descendants<DocumentFormat.OpenXml.Wordprocessing.Text>().Select(x => x.Text));
            if (!string.IsNullOrWhiteSpace(t)) sb.AppendLine(t);
        }
        return sb.ToString();
    }

    private static string ExcelATexto(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        using var wb = new ClosedXML.Excel.XLWorkbook(ms);
        var sb = new StringBuilder();
        foreach (var ws in wb.Worksheets)
        {
            sb.AppendLine($"[Hoja {ws.Name}]");
            var range = ws.RangeUsed(); if (range is null) continue;
            var rows = Math.Min(range.RowCount(), 400);
            for (var i = 1; i <= rows; i++)
            {
                var celdas = range.Row(i).Cells().Select(c => c.GetFormattedString()).Where(s => !string.IsNullOrWhiteSpace(s));
                var linea = string.Join(" | ", celdas);
                if (linea.Length > 0) sb.AppendLine(linea);
            }
        }
        return sb.ToString();
    }

    public static string Normalizar(string s)
    {
        var t = s.Replace("\r\n", "\n").Replace('\r', '\n');
        while (t.Contains("\n\n\n")) t = t.Replace("\n\n\n", "\n\n");
        return t.Length > 200_000 ? t[..200_000] : t;
    }
}
