namespace Propia.Application.Reportes;

/// <summary>
/// Un reporte listo para leer: cifras grandes arriba y tablas debajo. Es el mismo contenido para la pantalla, el PDF
/// y el Excel. Los textos ya van escritos para el usuario.
/// </summary>
public record InformeDto(
    string Titulo,
    string Resumen,
    IReadOnlyList<InformeCifraDto> Cifras,
    IReadOnlyList<InformeTablaDto> Tablas)
{
    /// <summary>Marca del JSON guardado: asi la pantalla distingue un informe legible de los reportes sin formato.</summary>
    public string Formato { get; init; } = FormatoInforme;
    public const string FormatoInforme = "informe";

    private static readonly System.Text.Json.JsonSerializerOptions Opts = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>El informe guardado en un reporte, o null si ese reporte no tiene este formato.</summary>
    public static InformeDto? Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("formato", out var f) || f.GetString() != FormatoInforme) return null;
            return System.Text.Json.JsonSerializer.Deserialize<InformeDto>(json, Opts);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }
}

public record InformeCifraDto(string Etiqueta, string Valor, string? Nota = null);

/// <summary>Numericas: posiciones (desde 0) de las columnas que van alineadas a la derecha.</summary>
public record InformeTablaDto(
    string Titulo,
    IReadOnlyList<string> Columnas,
    IReadOnlyList<int> Numericas,
    IReadOnlyList<IReadOnlyList<string>> Filas,
    string SiVacia);

/// <summary>Descarga de un reporte con formato de informe. null = no existe o ese reporte no tiene este formato.</summary>
public interface IInformeExportador
{
    Task<(byte[] Contenido, string Nombre)?> PdfAsync(Guid reporteId, CancellationToken ct);
    Task<(byte[] Contenido, string Nombre)?> ExcelAsync(Guid reporteId, CancellationToken ct);
}
