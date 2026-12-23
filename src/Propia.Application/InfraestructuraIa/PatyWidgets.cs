using System.Text.Json;
using System.Text.RegularExpressions;

namespace Propia.Application.InfraestructuraIa;

// ------------------------------------------------------------------ respuesta normalizada de una tool de indicador

public sealed record IndicadorPunto(string Etiqueta, decimal Valor);
public sealed record IndicadorKpi(decimal Valor, string Texto);

/// <summary>Lo que devuelve toda tool de indicador: una sola serie + una cifra opcional. Formato: numero | moneda | dias.</summary>
public sealed record IndicadorResultado(bool Exito, string Mensaje, string Formato, string ColumnaEtiqueta, string ColumnaValor,
    IReadOnlyList<IndicadorPunto> Serie, IndicadorKpi? Kpi = null, string? Nota = null)
{
    public static IndicadorResultado Error(string mensaje) => new(false, mensaje, "numero", "", "", Array.Empty<IndicadorPunto>());
}

// ------------------------------------------------------------------ catalogo

public static class PatyWidgetVista
{
    public const string Barras = "Barras";
    public const string BarrasH = "BarrasH";
    public const string Tabla = "Tabla";
    public const string Cifra = "Cifra";
}

/// <summary>Parametro entero de un indicador, con sus limites (el modelo o el usuario no pueden salirse).</summary>
public sealed record PatyIndicadorParametro(string Nombre, int Min, int Max, int PorDefecto);

/// <summary>Tool que puede alimentar un widget y las formas en que tiene sentido verla (la primera es la de fabrica).</summary>
public sealed record PatyIndicador(string Tool, string Titulo, string Icono, IReadOnlyList<string> Vistas, IReadOnlyList<PatyIndicadorParametro> Parametros);

/// <summary>Consulta guardada de un widget. Nunca lleva datos.</summary>
public sealed record PatyWidgetConfig(string Tool, string Vista, IReadOnlyDictionary<string, int> Parametros);

/// <summary>Lo que el modelo entrego como widget dentro de su respuesta.</summary>
public sealed record PatyWidgetBloque(string Titulo, bool EsVersion, string? Nota, PatyWidgetConfig Config);

/// <summary>
/// Widgets de datos (Paty Studio, Ola 4). Solo existen sobre las tools de este catalogo, todas de LECTURA y con
/// respuesta normalizada: un widget no puede apuntar a otra tool ni traer HTML del modelo.
/// Protocolo: [WIDGET tool="..." vista="..." titulo="..." accion="nuevo|version" nota="..."]{"dias":90}[/WIDGET].
/// </summary>
public static partial class PatyWidgets
{
    public const string Conexion = "copropiedades";
    public const int MaxFijados = 12;
    public const int MaxVersiones = 50;

    private static readonly string[] SinTiempo = { PatyWidgetVista.BarrasH, PatyWidgetVista.Tabla, PatyWidgetVista.Cifra };

    public static readonly IReadOnlyList<PatyIndicador> Catalogo = new[]
    {
        new PatyIndicador("recaudo_por_mes", "Recaudo por mes", "fi-rr-chart-histogram",
            new[] { PatyWidgetVista.Barras, PatyWidgetVista.Tabla, PatyWidgetVista.Cifra }, new[] { new PatyIndicadorParametro("meses", 1, 24, 6) }),
        new PatyIndicador("pqrsd_por_estado", "PQRSD por estado", "fi-rr-comment-alt", SinTiempo, new[] { new PatyIndicadorParametro("dias", 1, 730, 90) }),
        new PatyIndicador("tareas_por_responsable", "Tareas abiertas por responsable", "fi-rr-list-check", SinTiempo, Array.Empty<PatyIndicadorParametro>()),
        new PatyIndicador("mora_por_rango", "Cartera en mora por rango de d\u00edas", "fi-rr-credit-card", SinTiempo, Array.Empty<PatyIndicadorParametro>()),
        new PatyIndicador("vencimientos_por_plazo", "Contratos y p\u00f3lizas por vencer", "fi-rr-calendar", SinTiempo, Array.Empty<PatyIndicadorParametro>()),
    };

    public static PatyIndicador? Indicador(string? tool) => Catalogo.FirstOrDefault(i => i.Tool.Equals(tool?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Configuracion valida o null (tool fuera del catalogo). Una vista que no aplica cae a la de fabrica; los
    /// parametros desconocidos se ignoran y los demas se ajustan a su rango.</summary>
    public static PatyWidgetConfig? Validar(string? tool, string? vista, IReadOnlyDictionary<string, int>? parametros)
    {
        if (Indicador(tool) is not { } i) return null;
        var v = i.Vistas.FirstOrDefault(x => x.Equals(vista?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? i.Vistas[0];
        var p = i.Parametros.ToDictionary(x => x.Nombre, x => Math.Clamp(parametros?.GetValueOrDefault(x.Nombre, x.PorDefecto) ?? x.PorDefecto, x.Min, x.Max));
        return new PatyWidgetConfig(i.Tool, v, p);
    }

    [GeneratedRegex(@"\[WIDGET\b([^\]]*)\](.*?)\[/WIDGET\s*\]", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Bloque();
    [GeneratedRegex("(\\w+)\\s*=\\s*[\"\u201c\u201d]([^\"\u201c\u201d]*)[\"\u201c\u201d]")]
    private static partial Regex Atributo();

    /// <summary>Saca el widget del texto. Null = no hay, o apunta a una tool que no es un indicador (invalido = true).</summary>
    public static PatyWidgetBloque? Extraer(ref string texto, out bool invalido)
    {
        invalido = false;
        var m = Bloque().Match(texto);
        if (!m.Success) return null;
        texto = (texto[..m.Index].TrimEnd() + "\n\n" + texto[(m.Index + m.Length)..].TrimStart()).Trim();
        var a = Atributo().Matches(m.Groups[1].Value).GroupBy(x => x.Groups[1].Value.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Groups[2].Value.Trim());
        if (Validar(a.GetValueOrDefault("tool"), a.GetValueOrDefault("vista"), LeerParametros(m.Groups[2].Value)) is not { } cfg) { invalido = true; return null; }
        var titulo = a.GetValueOrDefault("titulo") is { Length: > 0 } t ? t : Indicador(cfg.Tool)!.Titulo;
        var nota = a.GetValueOrDefault("nota");
        return new PatyWidgetBloque(Cortar(titulo, PatyDocumentos.MaxTitulo), string.Equals(a.GetValueOrDefault("accion"), "version", StringComparison.OrdinalIgnoreCase),
            string.IsNullOrWhiteSpace(nota) ? null : Cortar(nota, PatyDocumentos.MaxNota), cfg);
    }

    private static string Cortar(string s, int max) => s.Length <= max ? s : s[..max];

    private static Dictionary<string, int>? LeerParametros(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            if (d.RootElement.ValueKind != JsonValueKind.Object) return null;
            var res = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in d.RootElement.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out var n)) res[p.Name] = n;
            return res;
        }
        catch (JsonException) { return null; }
    }
}

// ------------------------------------------------------------------ contratos

public sealed record PatyWidgetTarjetaDto(Guid Id, string Titulo, string Icono, int Version, int Versiones);
public sealed record PatyWidgetVersionDto(int N, string Titulo, string Nota, PatyWidgetConfig Config);

public sealed record PatyWidgetDto(Guid Id, Guid? ConversacionId, string Titulo, string Icono, bool Fijado, int Orden, int Version,
    PatyWidgetConfig Config, IReadOnlyList<string> Vistas, IReadOnlyList<PatyWidgetVersionDto> Versiones);

/// <summary>Datos de AHORA de un widget, con los permisos de quien lo mira. Ok = false: Error dice por que no se ven.</summary>
public sealed record PatyWidgetDatosDto(bool Ok, string? Error, IndicadorResultado? Datos, DateTimeOffset ActualizadoAt);

/// <summary>PUT es MERGE: solo cambia lo que se envia. Vista crea una version nueva.</summary>
public sealed record ActualizarPatyWidgetRequest(bool? Fijado = null, int? Orden = null, string? Vista = null);

public interface IPatyWidgetsService
{
    Task<IReadOnlyList<PatyWidgetDto>> ListarAsync(Guid usuarioId, bool soloFijados, CancellationToken ct = default);
    Task<PatyWidgetDto?> ObtenerAsync(Guid usuarioId, Guid id, CancellationToken ct = default);
    Task<PatyWidgetDto?> ActualizarAsync(Guid usuarioId, Guid id, ActualizarPatyWidgetRequest req, CancellationToken ct = default);
    /// <summary>Elimina el widget; si estaba en el Inicio, sale de ahi.</summary>
    Task<bool> EliminarAsync(Guid usuarioId, Guid id, CancellationToken ct = default);
    /// <summary>Ejecuta la consulta con el token de quien mira. version null = la ultima. Null = el widget no es del usuario.</summary>
    Task<PatyWidgetDatosDto?> DatosAsync(Guid usuarioId, Guid id, int? version, string bearerToken, bool refrescar, CancellationToken ct = default);
}
