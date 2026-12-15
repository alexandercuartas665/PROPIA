using System.Text.Json;
using Propia.Application.Canales;
using Propia.Domain.Entities;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Propuesta del asistente Propia guardada en CanalMensaje.PropuestaJson: lo que se muestra (titulo + datos) y los
/// argumentos ya resueltos para ejecutarla al confirmar (ids de tipo, categoria, unidad, persona...). Al confirmar se
/// agrega el resultado (codigo y ruta del registro creado) y quien la resolvio.
/// </summary>
internal sealed class CanalPropuesta
{
    public const string Unidad = "unidad";
    public const string Pqrsd = "pqrsd";
    public const string Tarea = "tarea";
    public const string Pendiente = "pendiente";
    public const string Confirmada = "confirmada";
    public const string Descartada = "descartada";

    public string Tipo { get; set; } = "";
    public string Titulo { get; set; } = "";
    public List<CanalPropuestaDatoDto> Datos { get; set; } = new();
    public Dictionary<string, string?> Args { get; set; } = new();
    public string? ResultadoCodigo { get; set; }
    public string? ResultadoUrl { get; set; }
    public string? ResueltaPor { get; set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Serializar() => JsonSerializer.Serialize(this, Json);

    public static CanalPropuesta? Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<CanalPropuesta>(json, Json); }
        catch (JsonException) { return null; }
    }

    public string? Arg(string clave) => Args.TryGetValue(clave, out var v) ? v : null;

    /// <summary>Lo que ve el cliente (sin los argumentos internos).</summary>
    public static CanalPropuestaDto? Dto(CanalMensaje m)
        => m.PropuestaEstado is { } estado && Leer(m.PropuestaJson) is { } p
            ? new CanalPropuestaDto(p.Tipo, p.Titulo, p.Datos, estado, p.ResultadoCodigo, p.ResultadoUrl, p.ResueltaPor)
            : null;
}
