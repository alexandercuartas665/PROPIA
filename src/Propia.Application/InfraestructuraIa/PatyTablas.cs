using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Propia.Application.InfraestructuraIa;

/// <summary>Una hoja de Excel o un CSV adjunto a Paty. Celdas: decimal, bool, string (fechas como yyyy-MM-dd) o null.</summary>
public sealed record PatyTabla(string Nombre, IReadOnlyList<string> Columnas, IReadOnlyList<object?[]> Filas, bool Recortada = false);

/// <summary>
/// Datos tabulares de los archivos que se le dan a Paty. Las filas NO van al modelo (gastaria miles de tokens y sumaria mal):
/// al modelo le llega la forma del archivo y una muestra, y las cuentas las hace archivo_consultar sobre TODAS las filas.
/// </summary>
public static class PatyTablas
{
    public const int MaxFilas = 20_000;
    public const int MaxColumnas = 60;
    public const int MaxHojas = 10;
    public const int MaxCelda = 1_000;
    public const int MaxJson = 12_000_000;
    private const int FilasMuestra = 8;

    // =============================== guardar y leer ===============================

    public static string AJson(IReadOnlyList<PatyTabla> tablas) => JsonSerializer.Serialize(tablas);

    public static IReadOnlyList<PatyTabla> DeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<PatyTabla>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.EnumerateArray().Select(t => new PatyTabla(t.GetProperty("Nombre").GetString() ?? "",
                t.GetProperty("Columnas").EnumerateArray().Select(c => c.GetString() ?? "").ToList(),
                t.GetProperty("Filas").EnumerateArray().Select(f => f.EnumerateArray().Select(Celda).ToArray()).ToList(),
                t.TryGetProperty("Recortada", out var r) && r.GetBoolean())).ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return Array.Empty<PatyTabla>(); }

        static object? Celda(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Number => e.TryGetDecimal(out var d) ? d : (decimal)Math.Clamp(e.GetDouble(), -1e27, 1e27),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => e.GetString(),
            _ => null,
        };
    }

    // =============================== armar desde filas crudas ===============================

    /// <summary>La primera fila con dos o mas celdas llenas es el encabezado (arriba suele ir un titulo). Null = no es una tabla.</summary>
    public static PatyTabla? Armar(string nombre, IReadOnlyList<object?[]> crudas)
    {
        static bool Llena(object? c) => c is not null && c.ToString()!.Trim().Length > 0;
        var h = -1;
        for (var i = 0; i < Math.Min(crudas.Count, 30) && h < 0; i++) if (crudas[i].Count(Llena) >= 2) h = i;
        if (h < 0)
        {
            // Una sola columna (una lista): sirve si hay encabezado y algo debajo.
            h = 0;
            while (h < crudas.Count && !crudas[h].Any(Llena)) h++;
            if (h >= crudas.Count - 1) return null;
        }
        var ancho = Math.Min(MaxColumnas, crudas.Skip(h).Take(200).Max(f => { var n = f.Length; while (n > 0 && !Llena(f[n - 1])) n--; return n; }));
        if (ancho == 0) return null;
        var columnas = new List<string>();
        for (var c = 0; c < ancho; c++)
        {
            var t = c < crudas[h].Length && Llena(crudas[h][c]) ? string.Join(' ', crudas[h][c]!.ToString()!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : $"Columna {c + 1}";
            if (t.Length > 80) t = t[..80];
            var unico = t;
            for (var k = 2; columnas.Contains(unico, StringComparer.OrdinalIgnoreCase); k++) unico = $"{t} ({k})";
            columnas.Add(unico);
        }
        var filas = crudas.Skip(h + 1).Where(f => f.Take(ancho).Any(Llena)).Take(MaxFilas + 1)
            .Select(f => Enumerable.Range(0, ancho).Select(c => c < f.Length ? Limpia(f[c]) : null).ToArray()).ToList();
        if (filas.Count == 0) return null;
        return new PatyTabla(nombre, columnas, filas.Take(MaxFilas).ToList(), filas.Count > MaxFilas);

        static object? Limpia(object? v)
        {
            if (v is not string s) return v;
            s = s.Replace("\0", "").Trim();
            return s.Length == 0 ? null : s.Length > MaxCelda ? s[..MaxCelda] : s;
        }
    }

    /// <summary>CSV, TSV o TXT con separador constante. Null = es texto corrido, no una tabla. estricto = es un .txt: todas las
    /// lineas deben tener los mismos cortes, y la coma sola no basta (cualquier parrafo las tiene).</summary>
    public static PatyTabla? DeTexto(string nombre, string texto, bool estricto = false)
    {
        var lineas = texto.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).Take(20).ToList();
        if (lineas.Count < 2) return null;
        // El separador que mas veces aparece en todas las primeras lineas (fuera de comillas).
        var sep = new[] { ';', '\t', '|', ',' }.Select(s => (S: s, Min: lineas.Min(l => Cortes(l, s)), Iguales: lineas.Count(l => Cortes(l, s) == Cortes(lineas[0], s))))
            .Where(x => x.Min >= (estricto && x.S == ',' ? 2 : 1) && x.Iguales >= lineas.Count * (estricto ? 1 : 0.7)).OrderByDescending(x => x.Min).Select(x => (char?)x.S).FirstOrDefault();
        return sep is not char c ? null : Armar(nombre, LeerCsv(texto, c));

        static int Cortes(string l, char s) { var n = 0; var q = false; foreach (var ch in l) { if (ch == '"') q = !q; else if (ch == s && !q) n++; } return n; }
    }

    private static List<object?[]> LeerCsv(string texto, char sep)
    {
        var filas = new List<object?[]>();
        var fila = new List<object?>();
        var celda = new StringBuilder();
        var comillas = false;
        for (var i = 0; i < texto.Length && filas.Count <= MaxFilas + 40; i++)
        {
            var ch = texto[i];
            if (comillas)
            {
                if (ch != '"') celda.Append(ch);
                else if (i + 1 < texto.Length && texto[i + 1] == '"') { celda.Append('"'); i++; }
                else comillas = false;
            }
            else if (ch == '"' && celda.ToString().Trim().Length == 0) { celda.Clear(); comillas = true; }
            else if (ch == sep) { fila.Add(celda.ToString()); celda.Clear(); }
            else if (ch == '\n') { fila.Add(celda.ToString()); celda.Clear(); filas.Add(fila.ToArray()); fila.Clear(); }
            else if (ch != '\r') celda.Append(ch);
        }
        if (celda.Length > 0 || fila.Count > 0) { fila.Add(celda.ToString()); filas.Add(fila.ToArray()); }
        return filas;
    }

    // =============================== valores ===============================

    /// <summary>Numero de una celda. Entiende $1.250.000, 1.250.000,50 y 1,250,000.50; "1.250" en texto es mil doscientos cincuenta.</summary>
    public static decimal? Numero(object? v)
    {
        if (v is decimal d) return d;
        if (v is not string s) return null;
        s = s.Replace("$", "").Replace("COP", "", StringComparison.OrdinalIgnoreCase).Replace("%", "").Replace("\u00a0", "").Replace(" ", "");
        var negativo = s.StartsWith('(') && s.EndsWith(')');
        s = s.Trim('(', ')');
        if (s.Length == 0 || s.Any(c => !char.IsAsciiDigit(c) && c is not ('.' or ',' or '-' or '+'))) return null;
        var (p, c2) = (s.LastIndexOf('.'), s.LastIndexOf(','));
        if (p >= 0 && c2 >= 0) s = p > c2 ? s.Replace(",", "") : s.Replace(".", "").Replace(',', '.');
        else if (p >= 0 || c2 >= 0)
        {
            var sep = p >= 0 ? '.' : ',';
            var grupos = s.TrimStart('-', '+').Split(sep);
            var miles = grupos.Skip(1).All(g => g.Length == 3) && grupos[0].Length is >= 1 and <= 3 && grupos[0] != "0";
            s = miles ? s.Replace(sep.ToString(), "") : s.Replace(sep, '.');
        }
        return decimal.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? negativo ? -n : n : null;
    }

    private static readonly string[] FormatosFecha = { "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "yyyy/MM/dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm" };
    public static DateOnly? Fecha(object? v)
        => v is string s && DateTime.TryParseExact(s.Trim(), FormatosFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? DateOnly.FromDateTime(f) : null;

    public static string Texto(object? v) => v switch { null => "", decimal d => d.ToString("0.############", CultureInfo.InvariantCulture), bool b => b ? "Si" : "No", _ => v.ToString()! };

    /// <summary>Texto comparable: sin tildes, mayusculas ni espacios de sobra.</summary>
    public static string Norm(string? s)
        => string.Join(' ', new string((s ?? "").Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
            .ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Posicion de la columna por su nombre (sin tildes; acepta una parte si es la unica). Null = no hay o es ambigua.</summary>
    public static int? Columna(PatyTabla t, string? nombre)
    {
        var q = Norm(nombre);
        if (q.Length == 0) return null;
        var n = t.Columnas.Select(Norm).ToList();
        var exacta = n.IndexOf(q);
        if (exacta >= 0) return exacta;
        var parte = Enumerable.Range(0, n.Count).Where(i => n[i].Contains(q)).ToList();
        return parte.Count == 1 ? parte[0] : null;
    }

    // =============================== consultar ===============================

    /// <summary>Filas que cumplen TODOS los filtros. Lanza InvalidOperationException con el motivo si un filtro no se entiende.</summary>
    public static List<object?[]> Filtrar(PatyTabla t, IEnumerable<PatyFiltro>? filtros)
    {
        var filas = t.Filas.ToList();
        foreach (var f in filtros ?? Array.Empty<PatyFiltro>())
        {
            var c = ColumnaExigida(t, f.Columna);
            var op = Norm(f.Operador);
            var texto = Norm(f.Valor);
            if (op is "vacio" or "no vacio") { filas = filas.Where(x => (Texto(x[c]).Trim().Length == 0) == (op == "vacio")).ToList(); continue; }
            var cmp = op switch { "igual" or "=" or "es" => 0, "distinto" or "!=" or "no es" => 1, "contiene" => 2, "no contiene" => 3, "mayor" or ">" => 4, "mayor o igual" or ">=" => 5, "menor" or "<" => 6, "menor o igual" or "<=" => 7, _ => -1 };
            if (cmp < 0) throw new InvalidOperationException($"No conozco el operador '{f.Operador}'. Usa: igual, distinto, contiene, no contiene, mayor, mayor o igual, menor, menor o igual, vacio, no vacio.");
            if (cmp is 2 or 3) { filas = filas.Where(x => Norm(Texto(x[c])).Contains(texto) == (cmp == 2)).ToList(); continue; }
            var (num, fecha) = (Numero(f.Valor), Fecha(f.Valor));
            if (cmp >= 4 && num is null && fecha is null) throw new InvalidOperationException($"Para comparar '{f.Columna}' hace falta un numero o una fecha, no '{f.Valor}'.");
            filas = filas.Where(x =>
            {
                int? r = fecha is { } fe && Fecha(x[c]) is { } xf ? xf.CompareTo(fe) : fecha is null && num is { } n && Numero(x[c]) is { } xn ? xn.CompareTo(n) : null;
                return cmp switch
                {
                    0 => r is { } i ? i == 0 : Norm(Texto(x[c])) == texto,
                    1 => r is { } i ? i != 0 : Norm(Texto(x[c])) != texto,
                    4 => r > 0, 5 => r >= 0, 6 => r < 0, _ => r <= 0,
                };
            }).ToList();
        }
        return filas;
    }

    /// <summary>Ordena por numero, fecha o texto segun lo que sea la mayoria de la columna. Una celda suelta que no encaja
    /// ("por definir" entre valores) o vacia va siempre al final, en los dos sentidos: no cambia el orden de las demas.</summary>
    public static IEnumerable<object?[]> Ordenar(IReadOnlyList<object?[]> filas, int columna, bool descendente)
    {
        var llenas = filas.Count(f => Texto(f[columna]).Trim().Length > 0);
        if (filas.Count(f => Numero(f[columna]) is not null) * 2 > llenas) return Por(f => Numero(f[columna]));
        if (filas.Count(f => Fecha(f[columna]) is not null) * 2 > llenas) return Por(f => Fecha(f[columna]));
        var conTexto = filas.Where(f => Texto(f[columna]).Trim().Length > 0);
        var orden = descendente ? conTexto.OrderByDescending(f => Norm(Texto(f[columna])), StringComparer.Ordinal) : conTexto.OrderBy(f => Norm(Texto(f[columna])), StringComparer.Ordinal);
        return orden.Concat(filas.Where(f => Texto(f[columna]).Trim().Length == 0));

        IEnumerable<object?[]> Por<T>(Func<object?[], T?> valor) where T : struct
        {
            var con = filas.Where(f => valor(f) is not null);
            return (descendente ? con.OrderByDescending(valor) : con.OrderBy(valor)).Concat(filas.Where(f => valor(f) is null));
        }
    }

    public static int ColumnaExigida(PatyTabla t, string? nombre)
        => Columna(t, nombre) ?? throw new InvalidOperationException($"No hay una sola columna '{nombre}'. Columnas: {string.Join(", ", t.Columnas)}.");

    // =============================== lo que ve el modelo ===============================

    /// <summary>La forma del archivo y una muestra, con la instruccion de usar las tools para todo lo demas.</summary>
    public static string Resumen(Guid id, IReadOnlyList<PatyTabla> tablas)
    {
        var sb = new StringBuilder("ARCHIVO DE DATOS. archivoId=").Append(id).Append(". Aqui solo ves la forma y una muestra: para contar, sumar, filtrar, buscar u ordenar usa SIEMPRE archivo_consultar; nunca calcules con la muestra. Para crear registros con sus filas usa la herramienta archivo_crear_* que corresponda, con un solo llamado para todo el archivo; nunca las de una en una. Si no hay archivo_crear_* para eso (zonas, equipos, contratos), propon como maximo 10 filas, con un llamado por fila, y di cuantas propusiste de verdad: el boton solo crea lo que propusiste. Para mas, dile que use la carga por plantilla de ese modulo.\n");
        foreach (var t in tablas)
        {
            sb.Append("Hoja \"").Append(t.Nombre).Append("\": ").Append(t.Filas.Count).Append(" filas").Append(t.Recortada ? " (el archivo tiene mas; solo se leyeron estas)" : "").Append(". Columnas: ");
            sb.Append(string.Join("; ", t.Columnas.Select((c, i) => $"{c} ({Tipo(t, i)})"))).Append('\n');
            foreach (var f in t.Filas.Take(FilasMuestra))
                sb.Append("  ").Append(string.Join(" | ", f.Select(v => { var s = Texto(v).Replace('\n', ' '); return s.Length > 60 ? s[..60] + "..." : s; }))).Append('\n');
        }
        return sb.ToString();
    }

    private static string Tipo(PatyTabla t, int c)
    {
        var v = t.Filas.Take(200).Select(f => f[c]).Where(x => x is not null).ToList();
        return v.Count == 0 ? "vacia" : v.All(x => Fecha(x) is not null) ? "fecha" : v.All(x => Numero(x) is not null) ? "numero" : "texto";
    }
}

/// <summary>Condicion sobre una columna. Operador: igual, distinto, contiene, no contiene, mayor, mayor o igual, menor, menor o igual, vacio, no vacio.</summary>
public sealed record PatyFiltro(string Columna, string Operador, string? Valor = null);
