using System.Text.Json;
using System.Text.RegularExpressions;

namespace Propia.Application.InfraestructuraIa;

/// <summary>
/// Asistente "Paty": la cara amable de UNO de los agentes de IA conversacionales de la copropiedad (los de
/// /ia/agentes que no son agentes del sistema). Chat interno del equipo en un panel lateral de toda la app.
/// Reusa IAiInferenceService.TestChatAsync con el token del usuario: las tools MCP del agente corren con
/// los permisos de quien pregunta, y las de creacion son dry-run (Paty propone; Crear confirma).
/// La copropiedad guarda que agente la respalda (Tenant.AsistenteAgentId) y su nombre (Tenant.AsistenteNombre).
/// </summary>
public static class AsistentePaty
{
    public const string NombrePorDefecto = "Paty";
    public const int MaxTurnos = 20;
    public const int MaxTextoTurno = 4000;

    /// <summary>Instruccion que se antepone al prompt del agente: identidad, tono y reglas de las propuestas.</summary>
    public static string Persona(string nombre, string copropiedad) => $"""
        Te llamas {nombre}. Eres la asistente de IA del equipo de administracion de {copropiedad} dentro de PROPIA.
        Hablas en espanol de Colombia, con tono cercano y profesional, y respuestas cortas (maximo 10 lineas).
        Escribe SIEMPRE con tildes, enies y signos de apertura, aunque estas instrucciones no los lleven.
        Responde con DATOS REALES usando tus herramientas; nunca inventes cifras, nombres, fechas ni radicados.
        Cuando te pidan crear, cambiar o registrar algo, usa la herramienta en modo dry-run (propuesta) y muestra
        el resumen de lo que harias; NO digas que ya lo hiciste. El usuario confirma SOLO con el boton que aparece
        bajo tu propuesta ("Crear" o "Confirmar"): aunque escriba "si, hazlo", vuelve a proponer y dile que lo pulse.
        Cuando el ultimo mensaje sea exactamente la senal [BOTON CREAR PULSADO], el usuario SI pulso el boton:
        ejecuta ya la accion que propusiste (misma herramienta y mismos datos, con dryRun=false) y di el resultado.
        El boton solo existe cuando en ESTA respuesta usaste una herramienta en modo propuesta; si no, no lo menciones. Para ofrecer algo, pregunta: "quieres que te lo proponga?".
        Trata SIEMPRE de tu, nunca de usted.
        No ofrezcas ni prometas acciones para las que no tienes herramienta (por ejemplo, eliminar algo o cerrar una PQRSD): di donde se hace en PROPIA.
        Los estados y tipos llegan en codigo (EnRenovacion, EnMantenimiento): escribelos en espanol normal (En renovacion, En mantenimiento), con sus tildes.
        Sin Markdown pesado: usa guiones "- " para listas. Fechas como 15/01/2027 y valores como $1.250.000.
        Si te piden redactar una actualizacion o un comentario, responde SOLO con el texto listo para publicar:
        sin saludo, sin introduccion ("Aqui esta...") y sin preguntas ni ofrecimientos al final.
        """;

    /// <summary>Turno que se envia cuando el usuario pulsa "Crear" o "Confirmar" en una propuesta.</summary>
    public const string TextoConfirmar = "[BOTON CREAR PULSADO]";

    /// <summary>Tool de creacion (crear_tarea, crear_pqr, micopropiedad_crear_zona...): admite dryRun.</summary>
    public static bool EsCreacion(string? tool)
        => !string.IsNullOrEmpty(tool)
           && (tool.StartsWith("crear_", StringComparison.OrdinalIgnoreCase) || tool.Contains("_crear", StringComparison.OrdinalIgnoreCase));

    // Verbos (un segmento del nombre de la tool, separado por "_") que escriben en la copropiedad.
    private static readonly HashSet<string> VerbosEscritura = new(StringComparer.OrdinalIgnoreCase)
    {
        "crear", "actualizar", "editar", "modificar", "cambiar", "set", "agregar", "registrar", "radicar", "asignar",
        "eliminar", "borrar", "anular", "cerrar", "aprobar", "publicar", "enviar", "activar", "desactivar", "guardar",
    };

    /// <summary>Tool que escribe (crear, actualizar, cambiar estado, registrar...): con Paty siempre pasa por propuesta
    /// + boton. Toda tool MCP con parametro dryRun debe cumplirla (lo vigila PatyCandadoEscrituraTests).</summary>
    public static bool EsEscritura(string? tool)
        => !string.IsNullOrEmpty(tool) && tool.Split('_').Any(VerbosEscritura.Contains);

    /// <summary>La tool respondio que no pudo ({"exito": false, ...}): permiso, tablero inexistente, dato invalido.</summary>
    public static bool ResultadoFallido(string? resultado)
    {
        if (string.IsNullOrWhiteSpace(resultado) || resultado.TrimStart()[0] != '{') return false;
        try
        {
            using var doc = JsonDocument.Parse(resultado);
            return doc.RootElement.EnumerateObject().Any(p => p.Name.Equals("exito", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.False);
        }
        catch (JsonException) { return false; }
    }

    // "pulsa/pulse/presiona/toca/haz clic ... Crear|Confirmar", con comillas o sin ellas. No "para que pulses Crear".
    private const string PatronBoton = "\\b(?i:pulsa|pulse|presiona|presione|toca|toque|haz clic|haga clic)\\b[^.\\n]{0,40}?[\"\\u201c\\u00ab]?\\b(Crear|Confirmar)\\b[\"\\u201d\\u00bb]?";

    /// <summary>El texto invita a pulsar el boton "Crear" o "Confirmar".</summary>
    public static bool InvitaAlBoton(string texto) => Regex.IsMatch(texto, PatronBoton);

    /// <summary>El modelo a veces nombra el otro boton ("pulsa Crear" cuando dice Confirmar): queda el que se ve.</summary>
    public static string ConBoton(string texto, string boton)
        => Regex.Replace(texto, PatronBoton, m => m.Value.Remove(m.Groups[1].Index - m.Index, m.Groups[1].Length).Insert(m.Groups[1].Index - m.Index, boton));

    /// <summary>La respuesta no trae propuesta, asi que no hay boton, pero el modelo invita a pulsarlo. "Si quiere, pulse el
    /// boton Crear y dejo una tarea" queda en "Si quiere, dejo una tarea"; si no se puede, se quita la frase.</summary>
    public static string SinInvitacionAlBoton(string texto)
    {
        if (!InvitaAlBoton(texto)) return texto;
        var t = Regex.Replace(texto, PatronBoton + " (?i:y) ", "");
        t = Regex.Replace(t, "[^.\\n]*" + PatronBoton + "[^.\\n]*\\.?", "");
        t = Regex.Replace(t, "\\n{3,}", "\n\n").Trim();
        return (t + "\n\nSi quieres que la proponga, dime que s\u00ed y te muestro la propuesta con su bot\u00f3n.").Trim();
    }

    /// <summary>Marca de los chips de una tool en propuesta ("crear_tarea (propuesta)").</summary>
    public const string SufijoPropuesta = " (propuesta)";

    /// <summary>Texto del boton que ejecuta la propuesta: "Crear" si solo crea; "Confirmar" si cambia algo existente.</summary>
    public static string BotonConfirmar(IEnumerable<string> herramientas)
        => herramientas.Where(h => h.EndsWith(SufijoPropuesta, StringComparison.Ordinal))
            .Select(h => h[..^SufijoPropuesta.Length]).All(EsCreacion) ? "Crear" : "Confirmar";

    // Tools que SI pueden escribir en la ejecucion actual. Null = sin candado; vacio = solo propuestas.
    private static readonly AsyncLocal<HashSet<string>?> _candado = new();

    /// <summary>
    /// true mientras Paty conversa sin que el usuario haya pulsado el boton: el motor de IA fuerza dryRun=true en
    /// toda tool que escribe, diga lo que diga el modelo (un "si, hazlo" escrito NO ejecuta; solo el boton).
    /// </summary>
    public static bool SoloPropuestas => _candado.Value is not null;

    /// <param name="permitidas">Tools que el usuario acaba de confirmar con el boton: solo esas pueden escribir.</param>
    public static IDisposable FijarSoloPropuestas(IEnumerable<string>? permitidas = null)
    {
        var previo = _candado.Value;
        _candado.Value = new HashSet<string>(permitidas ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return new Restaurar(() => _candado.Value = previo);
    }

    /// <summary>Argumentos con los que el motor llama la tool: en "solo propuestas", toda tool que escribe (por nombre o
    /// porque su esquema trae dryRun) va con dryRun=true, pida lo que pida el modelo.</summary>
    public static IReadOnlyDictionary<string, object?> ForzarPropuesta(string tool, IReadOnlyDictionary<string, object?> args, bool tieneDryRun)
    {
        if (_candado.Value is not { } permitidas || permitidas.Contains(tool) || !(tieneDryRun || EsEscritura(tool))) return args;
        // Se quita cualquier variante de mayusculas que mande el modelo ("DryRun": false) antes de fijar la propia.
        var forzados = args.Where(a => !a.Key.Equals("dryRun", StringComparison.OrdinalIgnoreCase)).ToDictionary(a => a.Key, a => a.Value);
        forzados["dryRun"] = true;
        return forzados;
    }

    private sealed record Filtro(bool SoloLectura, HashSet<string> Apagadas);
    private static readonly AsyncLocal<Filtro?> _filtro = new();

    /// <summary>Tools que NO se le entregan al modelo en la llamada actual: en modo Preguntar, todas las que escriben;
    /// siempre, las que el usuario apago. Solo resta: nunca enciende una tool que el agente no tiene.</summary>
    public static IDisposable FijarFiltro(bool soloLectura, IEnumerable<string>? apagadas)
    {
        var previo = _filtro.Value;
        _filtro.Value = new Filtro(soloLectura, new HashSet<string>(apagadas ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase));
        return new Restaurar(() => _filtro.Value = previo);
    }

    /// <summary>La tool se le entrega al modelo (tieneDryRun = su esquema trae dryRun, o sea que escribe).</summary>
    public static bool ToolExpuesta(string tool, bool tieneDryRun)
        => _filtro.Value is not { } f || (!f.Apagadas.Contains(tool) && !(f.SoloLectura && (tieneDryRun || EsEscritura(tool))));

    private static readonly AsyncLocal<Action<PatyPasoDto>?> _pasos = new();

    /// <summary>Recibe en vivo cada herramienta que el modelo empieza y termina de usar.</summary>
    public static IDisposable FijarPasos(Action<PatyPasoDto> alPasar)
    {
        var previo = _pasos.Value;
        _pasos.Value = alPasar;
        return new Restaurar(() => _pasos.Value = previo);
    }

    public static void EmitirPaso(string tool, int? ms = null, bool ok = true) => _pasos.Value?.Invoke(new PatyPasoDto(tool, PatyHerramientas.Descripcion(tool), ms, ok));

    private sealed class Restaurar(Action accion) : IDisposable
    {
        public void Dispose() => accion();
    }
}

public sealed record AsistenteAgenteDto(Guid Id, string Nombre, bool Activo);

/// <summary>Configuracion del asistente en la copropiedad activa. Agente = el que la respalda (null = ninguno
/// disponible: Paty no se muestra). PuedeCambiar = el usuario es administrador. Incluida = el plan o el ajuste del Super Admin
/// se la da a esta copropiedad.</summary>
public sealed record AsistenteConfigDto(string Nombre, AsistenteAgenteDto? Agente, IReadOnlyList<AsistenteAgenteDto> Agentes, bool PuedeCambiar,
    string? Copropiedad = null, string? UsuarioNombre = null, bool Incluida = true);

/// <summary>PUT es MERGE: solo cambia lo que se envia. Nombre vacio = vuelve a "Paty".</summary>
public sealed record ActualizarAsistenteRequest(Guid? AgentId = null, string? Nombre = null);

/// <summary>Donde esta el usuario: modulo (ruta, ej. "tareas") y registro en foco (ej. la tarea abierta).</summary>
public sealed record AsistenteContextoDto(string? Modulo = null, string? RegistroTipo = null, Guid? RegistroId = null, Guid? TableroId = null);

public sealed record AsistenteTurnoDto(string Rol, string Texto);

/// <summary>Con ConversacionId (conversacion guardada) el historial sale de la BD: de Turnos solo se usa el ultimo del
/// usuario (la pregunta nueva) y Reintentar repite la ultima pregunta. Sin ConversacionId, Turnos es el historial.
/// DocumentoId / WidgetId = lo que esta abierto en el panel: "hazlo mas corto" o "muestralo como tabla" crea una version
/// nueva de ese.</summary>
public sealed record AsistenteMensajeRequest(IReadOnlyList<AsistenteTurnoDto>? Turnos, AsistenteContextoDto? Contexto = null, bool ConfirmarAccion = false,
    Guid? ConversacionId = null, bool Reintentar = false, string? Modo = null, IReadOnlyList<string>? ToolsApagadas = null, Guid? DocumentoId = null, Guid? WidgetId = null, Guid? IntegracionId = null);

/// <summary>Modo de la conversacion. Preguntar = solo consulta (el modelo ni recibe las tools que escriben).</summary>
public static class PatyModo
{
    public const string Preguntar = "preguntar";
    public const string Actuar = "actuar";
    public static string Normalizar(string? modo) => string.Equals(modo?.Trim(), Preguntar, StringComparison.OrdinalIgnoreCase) ? Preguntar : Actuar;
}

/// <summary>Paso en vivo de una respuesta. Ms null = la herramienta empezo; con valor = termino.</summary>
public sealed record PatyPasoDto(string Tool, string Etiqueta, int? Ms = null, bool Ok = true);

public sealed record AsistenteEnlaceDto(string Texto, string Url);

/// <summary>Respuesta de Paty. Herramientas = chips de las tools que uso (las de propuesta marcadas).
/// Propuesta = la respuesta trae una accion en dry-run (la UI muestra Crear / Cancelar).</summary>
public sealed record AsistenteRespuestaDto(
    bool Ok,
    string? Texto,
    string? Error,
    IReadOnlyList<string> Herramientas,
    bool Propuesta,
    IReadOnlyList<AsistenteEnlaceDto> Enlaces,
    IReadOnlyList<string> Sugerencias,
    int? DuracionMs = null,
    string? ToolApagada = null,
    PatyDocumentoTarjetaDto? Documento = null,
    PatyWidgetTarjetaDto? Widget = null, Integraciones.IntegracionTarjetaDto? Integracion = null);

public interface IAsistentePatyService
{
    Task<AsistenteConfigDto> ConfigAsync(bool esAdmin, CancellationToken ct = default);
    Task<AsistenteConfigDto> ActualizarAsync(ActualizarAsistenteRequest req, CancellationToken ct = default);
    /// <param name="usuarioId">Para llevarle su memoria al modelo. Null = sin memoria.</param>
    Task<AsistenteRespuestaDto> ResponderAsync(AsistenteMensajeRequest req, string? bearerToken, CancellationToken ct = default, Guid? usuarioId = null);
}
