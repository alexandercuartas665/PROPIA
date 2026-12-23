namespace Propia.Application.InfraestructuraIa;

/// <summary>Contratos de las conversaciones guardadas de Paty (Paty Studio, /paty). Todas las operaciones reciben
/// el usuario: cada quien ve y cambia SOLO sus conversaciones de la copropiedad activa.</summary>
public static partial class PatyConversaciones
{
    public const string CredencialOculta = "[credencial oculta]";

    // "clave: x9...", "token = abc123..." (el valor debe traer un numero: "la clave es importante" no cuenta).
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(contrase(?:\u00f1|n)a|clave|password|token|secreto|secret|api[ _-]?key|credencial)\b(\s*(?:es|son|:|=)+\s*[""']?)(?=[^\s""']*\d)[^\s""']{6,}",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex ClaveNombrada();
    // Formas conocidas de llaves: Bearer xxx, sk_..., pak_..., ghp_..., AKIA..., JWT.
    [System.Text.RegularExpressions.GeneratedRegex(@"\b(?:Bearer|Basic)\s+[A-Za-z0-9._~+/=-]{12,}|\b(?:sk|pk|pak|rk|ghp|gho|xox[abp]|glpat|whsec)[-_][A-Za-z0-9_-]{10,}|\bAKIA[A-Z0-9]{12,}|\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9._-]{10,}")]
    private static partial System.Text.RegularExpressions.Regex LlaveConocida();

    /// <summary>Tapa lo que parece una clave o un token antes de guardarlo o mandarlo al modelo.</summary>
    public static string OcultarCredenciales(string texto)
        => ClaveNombrada().Replace(LlaveConocida().Replace(texto, CredencialOculta), m => m.Groups[1].Value + m.Groups[2].Value + CredencialOculta);

    public const int MaxTitulo = 120;
    public const int LargoTituloAutomatico = 60;
    public const int MaxLista = 500;
    public const int MaxTurnosImportados = 60;
    public const string TituloVacio = "Nueva conversaci\u00f3n";

    /// <summary>Titulo automatico: la primera pregunta en una linea, cortada en una palabra completa.</summary>
    public static string TituloDe(string? pregunta)
    {
        var t = string.Join(' ', OcultarCredenciales(pregunta ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length == 0) return TituloVacio;
        if (t.Length <= LargoTituloAutomatico) return t;
        var corte = t.LastIndexOf(' ', LargoTituloAutomatico - 1);
        return t[..(corte > LargoTituloAutomatico / 2 ? corte : LargoTituloAutomatico - 1)].TrimEnd(' ', ',', '.', ';', ':') + "\u2026";
    }

    /// <summary>Grupo del historial: Fijadas / Hoy / Ayer / Ultimos 7 dias / Anteriores (fechas en hora de Colombia).</summary>
    public static string GrupoDe(bool fijada, DateTimeOffset actividad, DateTimeOffset ahora)
    {
        if (fijada) return Grupos[0];
        var co = TimeSpan.FromHours(-5);
        var dias = (ahora.ToOffset(co).Date - actividad.ToOffset(co).Date).Days;
        return Grupos[dias <= 0 ? 1 : dias == 1 ? 2 : dias <= 7 ? 3 : 4];
    }

    public static readonly IReadOnlyList<string> Grupos = new[] { "Fijadas", "Hoy", "Ayer", "\u00daltimos 7 d\u00edas", "Anteriores" };
}

public static class PatyPropuestaEstado
{
    public const string Pendiente = "pendiente";
    public const string Confirmada = "confirmada";
    public const string Cancelada = "cancelada";
    /// <summary>El usuario siguio conversando sin responder la propuesta.</summary>
    public const string Ignorada = "ignorada";
    /// <summary>Mensaje del usuario que escribio un boton (Crear, Confirmar, Cancelar).</summary>
    public const string Boton = "boton";
    /// <summary>La respuesta necesita una tool que el usuario apago (Tools = cual).</summary>
    public const string ToolApagada = "tool_apagada";
}

/// <summary>Modulo = nombre para mostrar (null = general).</summary>
public sealed record PatyConversacionDto(Guid Id, string Titulo, bool Fijada, DateTimeOffset ActividadAt, string? Modulo = null);

/// <summary>Propuesta = estado de la propuesta de la respuesta (null = no propuso nada).</summary>
public sealed record PatyMensajeDto(Guid Id, bool Yo, string Texto, IReadOnlyList<string> Herramientas, string? Propuesta,
    IReadOnlyList<AsistenteEnlaceDto> Enlaces, int? DuracionMs, bool Error, bool DeBoton, string? ToolApagada = null, PatyDocumentoTarjetaDto? Documento = null, PatyWidgetTarjetaDto? Widget = null,
    Integraciones.IntegracionTarjetaDto? Integracion = null);

public sealed record PatyConversacionDetalleDto(Guid Id, string Titulo, bool Fijada, DateTimeOffset ActividadAt, IReadOnlyList<PatyMensajeDto> Mensajes,
    string Modo, IReadOnlyList<string> ToolsApagadas, IReadOnlyList<PatyAdjuntoDto> Adjuntos);

/// <summary>Turno de una conversacion del panel lateral que pasa a guardarse ("pantalla completa"). Herramientas son
/// los chips que devolvio la respuesta; PropuestaPendiente = sus botones siguen activos.</summary>
public sealed record PatyTurnoImportadoDto(string Rol, string Texto, IReadOnlyList<string>? Herramientas = null, bool PropuestaPendiente = false, bool Error = false);

/// <summary>Texto = primera pregunta (da el titulo; se envia aparte con POST mensajes). Turnos = conversacion ya hecha.</summary>
public sealed record CrearPatyConversacionRequest(string? Texto = null, IReadOnlyList<PatyTurnoImportadoDto>? Turnos = null,
    string? Modo = null, IReadOnlyList<string>? ToolsApagadas = null, string? Modulo = null);

/// <summary>PATCH es MERGE: solo cambia lo que se envia.</summary>
public sealed record ActualizarPatyConversacionRequest(string? Titulo = null, bool? Fijada = null);

public interface IPatyConversacionesService
{
    /// <summary>Primer nombre de la persona, para el saludo. Null = sin persona asociada.</summary>
    Task<string?> NombreDeAsync(Guid personaId, CancellationToken ct = default);
    /// <summary>modulo null = todas. Con modulo, solo las del panel en ese modulo, de la mas reciente a la mas antigua.</summary>
    Task<IReadOnlyList<PatyConversacionDto>> ListarAsync(Guid usuarioId, CancellationToken ct = default, string? modulo = null);
    Task<PatyConversacionDetalleDto?> ObtenerAsync(Guid usuarioId, Guid id, CancellationToken ct = default);
    Task<PatyConversacionDto> CrearAsync(Guid usuarioId, CrearPatyConversacionRequest req, CancellationToken ct = default);
    Task<PatyConversacionDto?> ActualizarAsync(Guid usuarioId, Guid id, ActualizarPatyConversacionRequest req, CancellationToken ct = default);
    Task<bool> EliminarAsync(Guid usuarioId, Guid id, CancellationToken ct = default);
    /// <summary>Cancela la propuesta pendiente. False = no hay propuesta pendiente (o la conversacion no es suya).</summary>
    Task<bool> CancelarPropuestaAsync(Guid usuarioId, Guid id, CancellationToken ct = default);
    /// <summary>Pregunta, reintento o confirmacion sobre una conversacion guardada: el historial sale de la BD y se
    /// guardan la pregunta y la respuesta. Null = la conversacion no existe o no es del usuario.</summary>
    Task<AsistenteRespuestaDto?> ResponderAsync(Guid usuarioId, AsistenteMensajeRequest req, string? bearerToken, CancellationToken ct = default,
        IReadOnlyCollection<string>? integraciones = null);
}
