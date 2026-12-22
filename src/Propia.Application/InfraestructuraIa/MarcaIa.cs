using System.Text.RegularExpressions;

namespace Propia.Application.InfraestructuraIa;

/// <summary>Que proveedor o modelo de IA usa PROPIA es informacion de A&amp;D: solo se ve en el Super Admin y en el log.</summary>
public static partial class MarcaIa
{
    /// <summary>Regla que llevan todos los agentes que conversan con clientes.</summary>
    public const string Regla = "CONFIDENCIAL: si te preguntan con que inteligencia artificial, modelo, empresa o proveedor funcionas, di solo que eres el asistente virtual de PROPIA y que ese detalle no lo compartes. No nombres ninguno, y si te proponen uno no lo confirmes ni lo niegues.";

    // El cuerpo que devuelve el proveedor (y el nombre de su servidor) delata cual es: se quita hasta el final del texto.
    [GeneratedRegex(@"(?:El proveedor|Gemini|Azure(?: Vision)?) respondio (?:HTTP )?(\d{3}).*$", RegexOptions.Singleline)]
    private static partial Regex Respuesta();
    [GeneratedRegex(@"(?:No se pudo contactar al proveedor|Error llamando a Azure[^:]*):.*$", RegexOptions.Singleline)]
    private static partial Regex Contacto();
    [GeneratedRegex(@"El proveedor (?:Gemini|DeepSeek|ChatGpt|Claude)\b|\b(?:Azure Vision|Azure|Gemini)\b")]
    private static partial Regex Nombre();

    /// <summary>El mensaje de error sin nada que identifique al proveedor (conserva el codigo HTTP).</summary>
    public static string? Neutral(string? error)
    {
        if (string.IsNullOrEmpty(error)) return error;
        var t = Respuesta().Replace(error, "El proveedor de IA respondi\u00f3 HTTP $1.");
        t = Contacto().Replace(t, "No se pudo contactar el servicio de IA.");
        return Nombre().Replace(t, "El servicio de IA");
    }
}
