using System.Text;
using ClosedXML.Excel;
using Propia.Application.InfraestructuraIa;

namespace Propia.Infrastructure.InfraestructuraIa;

/// <summary>Lee las tablas de un Excel, CSV o TXT. Vacio = el archivo no es una tabla (se trata como texto corrido).</summary>
public static class PatyLectorTablas
{
    public static bool PuedeSerTabla(string nombre) => Path.GetExtension(nombre).ToLowerInvariant() is ".xlsx" or ".xlsm" or ".csv" or ".tsv" or ".txt";

    public static IReadOnlyList<PatyTabla> Leer(string nombre, byte[] bytes)
    {
        if (Path.GetExtension(nombre).ToLowerInvariant() is not (".xlsx" or ".xlsm"))
            return PatyTablas.DeTexto(Path.GetFileNameWithoutExtension(nombre), Decodificar(bytes), estricto: Path.GetExtension(nombre).Equals(".txt", StringComparison.OrdinalIgnoreCase)) is { } t ? new[] { t } : Array.Empty<PatyTabla>();
        using var ms = new MemoryStream(bytes);
        using var wb = new XLWorkbook(ms);
        var tablas = new List<PatyTabla>();
        foreach (var ws in wb.Worksheets.Where(w => w.Visibility == XLWorksheetVisibility.Visible).Take(PatyTablas.MaxHojas))
        {
            if (ws.RangeUsed() is not { } r) continue;
            var (f1, c1) = (r.RangeAddress.FirstAddress.RowNumber, r.RangeAddress.FirstAddress.ColumnNumber);
            var filas = Math.Min(r.RowCount(), PatyTablas.MaxFilas + 40);
            var cols = Math.Min(r.ColumnCount(), PatyTablas.MaxColumnas);
            var crudas = new List<object?[]>(filas);
            for (var i = 0; i < filas; i++)
            {
                var fila = new object?[cols];
                for (var j = 0; j < cols; j++) fila[j] = Valor(ws.Cell(f1 + i, c1 + j));
                crudas.Add(fila);
            }
            if (PatyTablas.Armar(ws.Name, crudas) is { } t) tablas.Add(t);
        }
        return tablas;
    }

    private static object? Valor(IXLCell c)
    {
        // Con formula: el valor que Excel dejo guardado. Recalcular es lento y falla con funciones que ClosedXML no conoce.
        var v = c.HasFormula ? c.CachedValue : c.Value;
        if (v.IsBlank || v.IsError) return null;
        if (v.IsNumber)
        {
            var n = v.GetNumber();
            return double.IsFinite(n) && Math.Abs(n) < 1e27 ? Math.Round((decimal)n, 10) : null;
        }
        if (v.IsBoolean) return v.GetBoolean();
        if (v.IsDateTime) { var f = v.GetDateTime(); return f.TimeOfDay == TimeSpan.Zero ? f.ToString("yyyy-MM-dd") : f.ToString("yyyy-MM-dd HH:mm"); }
        if (v.IsTimeSpan) return v.GetTimeSpan().ToString(@"hh\:mm");
        return v.GetText();
    }

    /// <summary>UTF-8 si es valido; si no, Latin-1 (los CSV que guarda Excel en espanol suelen venir asi).</summary>
    public static string Decodificar(byte[] b)
    {
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(b).TrimStart((char)0xFEFF); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(b); }
    }
}
