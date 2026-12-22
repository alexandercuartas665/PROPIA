using System.Text.RegularExpressions;

namespace Propia.Application.InfraestructuraIa;

/// <summary>El detalle tecnico del proveedor de IA no es para el usuario: se cambia por una frase clara (el original va al log).</summary>
public static partial class ErroresIa
{
    [GeneratedRegex(@"\bHTTP (\d{3})\b")]
    private static partial Regex Codigo();

    /// <summary>null si el error ya es legible (cupo del plan, sin agente...).</summary>
    public static string? Amable(string? error, string nombre)
    {
        if (error is null || !(error.StartsWith("El proveedor", StringComparison.Ordinal) || error.StartsWith("No se pudo contactar", StringComparison.Ordinal))) return null;
        return Codigo().Match(error).Groups[1].Value switch
        {
            "401" or "403" => $"{nombre} no puede responder: la clave del servicio de IA no es v\u00e1lida. Av\u00edsale a PROPIA.",
            "429" => "El servicio de IA est\u00e1 saturado o sin cupo. Intenta de nuevo en unos minutos.",
            _ => $"{nombre} tuvo un problema con el servicio de IA. Intenta de nuevo; si sigue, av\u00edsale a PROPIA.",
        };
    }
}
