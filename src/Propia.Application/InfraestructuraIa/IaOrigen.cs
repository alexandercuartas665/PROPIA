namespace Propia.Application.InfraestructuraIa;

/// <summary>
/// Origen ambiental de una llamada a la IA ("en que estaba trabajando el agente"). El servicio que llama a
/// IAiInferenceService fija la clave con <c>using var _ = IaOrigen.Fijar(IaOrigen.CorreoEntrante);</c> y la
/// inferencia la guarda en ai_usage_logs.source (max 30). Sin clave fijada queda "test" (origen desconocido:
/// filas anteriores a esta marca o llamadas sin marcar; la etiqueta es null). La columna "Agentes PROPIA" de Canales traduce la clave a una frase con <see cref="Etiqueta"/>.
/// AsyncLocal: fluye por los await de la llamada y se restaura al salir del using.
/// </summary>
public static class IaOrigen
{
    /// <summary>Origen desconocido (valor por defecto historico de la columna source).</summary>
    public const string SinMarcar = "test";
    /// <summary>Chat de prueba del agente en /ia/agentes (POST /api/ia/agentes/{id}/probar).</summary>
    public const string Prueba = "chat-prueba";
    public const string WhatsApp = "whatsapp";
    public const string Media = "media";
    public const string Cache = "cache";
    public const string CorreoEntrante = "correo-entrante";
    public const string CorreoPqrsd = "correo-pqrsd";
    public const string ResumenCanal = "canal-resumen";
    public const string AsistenteCanal = "canal-asistente";
    /// <summary>Asistente Paty (panel lateral de la app, POST /api/ia/asistente/mensajes).</summary>
    public const string AsistentePaty = "asistente-paty";
    public const string ActaAsamblea = "acta-asamblea";
    public const string Informe = "informe";
    public const string Corrector = "corrector";
    public const string AsistenteCampos = "asistente-campos";
    public const string OcrAnalizar = "ocr-analizar";
    public const string OcrPrefijo = "ocr-";

    private static readonly AsyncLocal<string?> _actual = new();

    /// <summary>Clave fijada en el flujo actual (null si nadie la fijo).</summary>
    public static string? Actual => _actual.Value;

    /// <summary>Fija la clave para las llamadas a la IA dentro del using; al salir restaura la anterior.</summary>
    public static IDisposable Fijar(string clave)
    {
        var previa = _actual.Value;
        _actual.Value = clave.Length > 30 ? clave[..30] : clave;
        return new Restaurar(previa);
    }

    /// <summary>Clave de lectura de documento por perfil (contrato, poliza, recibo_servicio, tercero...).</summary>
    public static string Ocr(string? perfil) => OcrPrefijo + (string.IsNullOrWhiteSpace(perfil) ? "documento" : perfil.Trim().ToLowerInvariant());

    /// <summary>Frase en espanol para la columna de agentes ("Leyendo un correo entrante"); null si el origen es desconocido.</summary>
    public static string? Etiqueta(string? clave) => clave switch
    {
        null or "" or SinMarcar => null,
        Prueba => "Respondiendo en el chat de prueba",
        WhatsApp => "Atendiendo una conversaci\u00f3n de WhatsApp",
        Media => "Leyendo un audio o documento recibido",
        Cache => "Anotando datos de la conversaci\u00f3n",
        CorreoEntrante => "Leyendo un correo entrante",
        CorreoPqrsd => "Radicando una PQRSD que lleg\u00f3 por correo",
        ResumenCanal => "Resumiendo un canal",
        AsistenteCanal => "Respondiendo en un canal",
        AsistentePaty => "Conversando con un usuario en el panel de Paty",
        ActaAsamblea => "Redactando el acta de una asamblea",
        Informe => "Redactando un informe",
        Corrector => "Mejorando la redacci\u00f3n de un texto",
        AsistenteCampos => "Ayudando a configurar campos",
        OcrAnalizar => "Analizando un documento",
        "ocr-contrato" => "Leyendo un contrato",
        "ocr-poliza" => "Leyendo una p\u00f3liza",
        "ocr-recibo_servicio" => "Leyendo un recibo de servicio p\u00fablico",
        "ocr-tercero" => "Leyendo los datos de un tercero",
        _ when clave.StartsWith(OcrPrefijo, StringComparison.Ordinal) => "Leyendo un documento",
        "chat" => "Atendiendo una conversaci\u00f3n",
        _ => null,
    };

    private sealed class Restaurar : IDisposable
    {
        private readonly string? _previa;
        private bool _hecho;
        public Restaurar(string? previa) => _previa = previa;
        public void Dispose()
        {
            if (_hecho) return;
            _hecho = true;
            _actual.Value = _previa;
        }
    }
}
