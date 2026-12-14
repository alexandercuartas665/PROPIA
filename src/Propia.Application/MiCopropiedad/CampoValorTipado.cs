using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Propia.Domain.Enums;

namespace Propia.Application.MiCopropiedad;

/// <summary>
/// Reglas COMPARTIDAS del valor de un campo propio segun su tipo (las 15 tablas de campos propios). Dos usos:
/// - <see cref="NormalizarCarga"/>: la carga por Excel recibe texto libre (o lo que ClosedXML leyo de la celda)
///   y lo lleva al formato con que la tabla lo guarda ("2021-06-01", "1234.5", "Si"), o devuelve el error.
/// - <see cref="ErrorValor"/>: la celda/ficha ya manda el formato de su editor; solo se rechaza lo que no es
///   del tipo (no se reescribe, porque cada superficie tiene su convencion, p.ej. Si/No vs true/false).
/// Usuario, Directorio y Formula no se tratan aqui: dependen de la base (ver CamposAvanzados).
/// </summary>
public static class CampoValorTipado
{
    public readonly record struct Resultado(string? Valor, string? Error)
    {
        public bool Ok => Error is null;
    }

    private static readonly Regex EmailRx = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
    private static readonly Regex TelefonoRx = new(@"^\+?[0-9\s().\-]+((ext\.?|x)\s*[0-9]+)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] FormatosFecha = { "yyyy-MM-dd", "d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "yyyy/MM/dd" };
    private static readonly string[] FormatosFechaHora =
    {
        "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss",
        "d/M/yyyy HH:mm", "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm", "d/M/yyyy HH:mm:ss",
    };

    /// <summary>Formato con que se guarda un campo Fecha y hora (es el valor de un input datetime-local).</summary>
    public const string FormatoFechaHora = "yyyy-MM-dd'T'HH:mm";

    /// <summary>Lleva el texto de una celda de Excel al formato guardado del tipo. Vacio = sin valor (no es error).</summary>
    public static Resultado NormalizarCarga(TipoCampoTablero tipo, string? valor, string? opciones)
    {
        var v = (valor ?? "").Trim();
        if (v.Length == 0) return new(null, null);
        switch (tipo)
        {
            case TipoCampoTablero.Numero:
            case TipoCampoTablero.Moneda:
            case TipoCampoTablero.Porcentaje:
            case TipoCampoTablero.ModuloContributivo:
                return TryNumero(v, out var d)
                    ? new(d.ToString("0.############", CultureInfo.InvariantCulture), null)
                    : new(null, $"\u00ab{v}\u00bb no es un n\u00famero.");
            case TipoCampoTablero.Fecha:
                return TryFecha(v, out var f)
                    ? new(f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null)
                    : new(null, $"\u00ab{v}\u00bb no es una fecha (usa AAAA-MM-DD o DD/MM/AAAA).");
            case TipoCampoTablero.FechaHora:
                return TryFechaHora(v, out var fh)
                    ? new(fh.ToString(FormatoFechaHora, CultureInfo.InvariantCulture), null)
                    : new(null, $"\u00ab{v}\u00bb no es una fecha y hora (usa AAAA-MM-DD HH:MM).");
            case TipoCampoTablero.Hora:
                return TryHora(v, out var h)
                    ? new(h.ToString("HH:mm", CultureInfo.InvariantCulture), null)
                    : new(null, $"\u00ab{v}\u00bb no es una hora (usa HH:MM).");
            case TipoCampoTablero.Booleano:
                return TrySiNo(v, out var b)
                    ? new(b ? "Si" : "No", null)
                    : new(null, $"\u00ab{v}\u00bb no es S\u00ed ni No.");
            case TipoCampoTablero.Seleccion:
            {
                var ops = OpcionesLista(opciones);
                var hit = ops.FirstOrDefault(o => Clave(o) == Clave(v));
                return hit is not null
                    ? new(hit, null)
                    : new(null, $"\u00ab{v}\u00bb no es una opci\u00f3n de la lista ({string.Join(", ", ops)}).");
            }
            case TipoCampoTablero.Email:
                return EmailRx.IsMatch(v) ? new(v, null) : new(null, $"\u00ab{v}\u00bb no es un correo v\u00e1lido.");
            case TipoCampoTablero.Telefono:
                return EsTelefono(v) ? new(v, null) : new(null, $"\u00ab{v}\u00bb no es un tel\u00e9fono v\u00e1lido.");
            case TipoCampoTablero.Url:
            {
                var u = NormalizarUrl(v);
                return u is not null ? new(u, null) : new(null, $"\u00ab{v}\u00bb no es un enlace v\u00e1lido.");
            }
            default:
                return new(v, null);
        }
    }

    /// <summary>
    /// Error de un valor que llega desde la celda o la ficha (null = valido). No reescribe el valor: cada
    /// superficie guarda en el formato de su editor. Booleano acepta las dos convenciones (Si/No y true/false).
    /// </summary>
    public static string? ErrorValor(TipoCampoTablero tipo, string? valor, string? opciones = null)
    {
        var v = (valor ?? "").Trim();
        if (v.Length == 0) return null;
        return tipo switch
        {
            TipoCampoTablero.Numero or TipoCampoTablero.Moneda or TipoCampoTablero.Porcentaje or TipoCampoTablero.ModuloContributivo
                => TryNumero(v, out _) ? null : $"\u00ab{v}\u00bb no es un n\u00famero.",
            TipoCampoTablero.Fecha => TryFecha(v, out _) ? null : $"\u00ab{v}\u00bb no es una fecha.",
            TipoCampoTablero.FechaHora => TryFechaHora(v, out _) ? null : $"\u00ab{v}\u00bb no es una fecha y hora.",
            TipoCampoTablero.Booleano => TrySiNo(v, out _) ? null : $"\u00ab{v}\u00bb no es S\u00ed ni No.",
            TipoCampoTablero.Email => EmailRx.IsMatch(v) ? null : $"\u00ab{v}\u00bb no es un correo v\u00e1lido.",
            TipoCampoTablero.Telefono => EsTelefono(v) ? null : $"\u00ab{v}\u00bb no es un tel\u00e9fono v\u00e1lido.",
            TipoCampoTablero.Url => NormalizarUrl(v) is not null ? null : $"\u00ab{v}\u00bb no es un enlace v\u00e1lido.",
            _ => null,
        };
    }

    /// <summary>Texto de ayuda de la columna [Campo] en la plantilla de carga.</summary>
    public static string AyudaPlantilla(TipoCampoTablero tipo) => tipo switch
    {
        TipoCampoTablero.Numero => "Campo propio. N\u00famero",
        TipoCampoTablero.Moneda => "Campo propio. Valor en pesos (n\u00famero)",
        TipoCampoTablero.Porcentaje => "Campo propio. Porcentaje (n\u00famero, sin %)",
        TipoCampoTablero.ModuloContributivo => "Campo propio. M\u00f3dulo contributivo (hasta 5 decimales)",
        TipoCampoTablero.Fecha => "Campo propio. Fecha AAAA-MM-DD o DD/MM/AAAA",
        TipoCampoTablero.FechaHora => "Campo propio. Fecha y hora AAAA-MM-DD HH:MM",
        TipoCampoTablero.Hora => "Campo propio. Hora HH:MM",
        TipoCampoTablero.Seleccion => "Campo propio. Elige de la lista",
        TipoCampoTablero.Booleano => "Campo propio. Si / No",
        TipoCampoTablero.Email => "Campo propio. Correo electr\u00f3nico",
        TipoCampoTablero.Telefono => "Campo propio. Tel\u00e9fono",
        TipoCampoTablero.Url => "Campo propio. Enlace (https://...)",
        TipoCampoTablero.Usuario => "Campo propio. Nombre completo o correo de un usuario de la copropiedad",
        TipoCampoTablero.Directorio => "Campo propio. Nombre, documento o NIT de un tercero del directorio",
        TipoCampoTablero.Formula => "Campo calculado: se ignora al cargar",
        _ => "Campo propio. Texto",
    };

    /// <summary>Opciones de un campo Lista (formato JSON [{"K":...}] o una por linea), incluidas las ocultas.</summary>
    public static List<string> OpcionesLista(string? opciones)
    {
        var res = new List<string>();
        if (string.IsNullOrWhiteSpace(opciones)) return res;
        var t = opciones.TrimStart();
        if (t.StartsWith('['))
        {
            try
            {
                using var doc = JsonDocument.Parse(opciones);
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    var k = e.ValueKind == JsonValueKind.String ? e.GetString()
                        : e.TryGetProperty("K", out var kp) ? kp.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(k)) res.Add(k.Trim());
                }
            }
            catch (JsonException) { /* opciones corruptas: lista vacia */ }
            return res;
        }
        foreach (var l in opciones.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            res.Add(l);
        return res;
    }

    /// <summary>Numero en cultura invariante o colombiana ("1234.5", "1.234,5", "2.500.000", "5%").</summary>
    public static bool TryNumero(string s, out decimal d)
    {
        d = 0;
        var v = s.Trim().Replace("$", "").Replace("%", "").Replace(" ", "").Replace("\u00a0", "");
        if (v.Length == 0) return false;
        var coma = v.LastIndexOf(','); var punto = v.LastIndexOf('.');
        if (coma >= 0 && punto >= 0)
            v = coma > punto ? v.Replace(".", "").Replace(',', '.') : v.Replace(",", "");
        else if (coma >= 0)
            v = v.Count(c => c == ',') > 1 ? v.Replace(",", "") : v.Replace(',', '.');
        else if (v.Count(c => c == '.') > 1)
            v = v.Replace(".", "");
        return decimal.TryParse(v, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d);
    }

    /// <summary>Fecha en AAAA-MM-DD, DD/MM/AAAA o con hora (como la deja una celda de fecha de Excel).</summary>
    public static bool TryFecha(string s, out DateOnly d)
    {
        var v = s.Trim();
        if (DateOnly.TryParseExact(v, FormatosFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return true;
        if (TryFechaHora(v, out var dt)) { d = DateOnly.FromDateTime(dt); return true; }
        return false;
    }

    /// <summary>Fecha y hora en AAAA-MM-DD[T ]HH:MM o DD/MM/AAAA HH:MM; tambien el texto de es-CO ("1/06/2021 12:00:00 a. m.").</summary>
    public static bool TryFechaHora(string s, out DateTime dt)
    {
        // es-CO separa "a." y "m." con espacios duros (U+00A0 / U+202F): se igualan a espacio normal.
        var v = s.Replace('\u00a0', ' ').Replace('\u202f', ' ').Trim();
        if (DateTime.TryParseExact(v, FormatosFechaHora, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) return true;
        // Texto de una fecha formateada por la cultura del servidor (es-CO usa "a. m." / "p. m.").
        var es = v.Replace("a. m.", "AM").Replace("p. m.", "PM").Replace("a.m.", "AM").Replace("p.m.", "PM");
        if (DateTime.TryParseExact(es, new[] { "d/M/yyyy h:mm:ss tt", "d/M/yyyy h:mm tt", "d/M/yyyy hh:mm:ss tt" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) return true;
        if (DateOnly.TryParseExact(v, FormatosFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var solo))
        { dt = solo.ToDateTime(TimeOnly.MinValue); return true; }
        return false;
    }

    public static bool TryHora(string s, out TimeOnly t)
        => TimeOnly.TryParseExact(s.Trim(), new[] { "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out t);

    /// <summary>Si/No en cualquiera de sus formas: Si, Si con tilde, S, true, 1, X / No, N, false, 0.</summary>
    public static bool TrySiNo(string s, out bool b)
    {
        switch (Clave(s))
        {
            case "si": case "s": case "true": case "1": case "x": case "yes": b = true; return true;
            case "no": case "n": case "false": case "0": b = false; return true;
            default: b = false; return false;
        }
    }

    private static bool EsTelefono(string v)
        => TelefonoRx.IsMatch(v) && v.Count(char.IsDigit) >= 7;

    /// <summary>Enlace absoluto http(s); "www.x.co" se completa con https://. null = no es un enlace.</summary>
    public static string? NormalizarUrl(string v)
    {
        var s = v.Trim();
        if (s.Contains(' ')) return null;
        if (!s.Contains("://", StringComparison.Ordinal) && s.Contains('.')) s = "https://" + s;
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && u.Host.Contains('.')
            ? s : null;
    }

    /// <summary>Clave de comparacion: minusculas, sin tildes ni espacios sobrantes.</summary>
    public static string Clave(string s)
    {
        var n = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(n.Length);
        foreach (var c in n)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return Regex.Replace(sb.ToString(), @"\s+", " ");
    }
}
