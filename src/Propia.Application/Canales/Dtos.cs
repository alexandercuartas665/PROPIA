using Propia.Domain.Enums;

namespace Propia.Application.Canales;

// Modulo Canales (2026-12-05). Calca la maqueta replica/js/mod-canales.js (PROPUESTAS.md seccion 10).

/// <summary>Regla de una fuente: mismo lenguaje que FiltroDinamico (campo, operador, valor).</summary>
public record CanalReglaDto(string Campo, string Op, string Valor);

/// <summary>Fuente de un canal = consulta a un modulo. Etiqueta = texto que se muestra ("categoria = Mantenimiento").</summary>
public record CanalFuenteDto(string Modulo, IReadOnlyList<CanalReglaDto> Reglas, string? Etiqueta);

public record CanalMiembroDto(
    Guid Id,
    ClaseMiembroCanal Clase,
    Guid? PersonaId,
    string Nombre,
    string? Rol,
    ViaCanal Via,
    string? RegistroScope = null);

public record CanalMensajeDto(
    Guid Id,
    string Hilo,
    TipoMensajeCanal Tipo,
    Guid? AutorPersonaId,
    string? AutorNombre,
    ClaseMiembroCanal? AutorClase,
    ViaCanal Via,
    string Texto,
    string? Icono,
    DateTimeOffset CreatedAt,
    string? EstadoEnvio = null,
    string? EnvioError = null,
    CanalPropuestaDto? Propuesta = null);

/// <summary>
/// Asistente Propia: accion propuesta en un mensaje (tipo unidad / pqrsd / tarea). Estado pendiente, confirmada o
/// descartada; al confirmar trae el codigo y la ruta del registro creado y quien la resolvio.
/// </summary>
public record CanalPropuestaDto(
    string Tipo,
    string Titulo,
    IReadOnlyList<CanalPropuestaDatoDto> Datos,
    string Estado,
    string? ResultadoCodigo = null,
    string? ResultadoUrl = null,
    string? ResueltaPor = null);

public record CanalPropuestaDatoDto(string Etiqueta, string Valor);

/// <summary>Llamar a Propia por el mensaje que la menciono (ya enviado al canal).</summary>
public record PreguntarPropiaRequest(Guid MensajeId);

/// <summary>Fila de la lista (rail) de canales del usuario.</summary>
public record CanalResumenDto(
    Guid Id,
    string Nombre,
    TipoCanal Tipo,
    string? Icono,
    PuenteCanal Puente,
    int Miembros,
    int NoLeidos,
    CanalMensajeDto? Ultimo,
    bool Archivado = false,
    bool Silenciado = false);

public record CanalDetalleDto(
    Guid Id,
    string Nombre,
    TipoCanal Tipo,
    string? Icono,
    PuenteCanal Puente,
    IReadOnlyList<CanalFuenteDto> Fuentes,
    IReadOnlyList<CanalMiembroDto> Miembros,
    IReadOnlyList<CanalMensajeDto> Mensajes,
    CanalAnclaDto? Ancla = null,
    string? Modulo = null,
    bool Archivado = false,
    bool Silenciado = false);

/// <summary>Registro ancla de un canal de Caso. Ruta = pagina del modulo donde se abre el registro.</summary>
public record CanalAnclaDto(string Modulo, Guid RegistroId, string Etiqueta, string? Ruta);

/// <summary>Registro elegible como ancla de un canal de Caso (buscador del modal Nuevo canal).</summary>
public record CanalRegistroDto(string Modulo, Guid Id, string Codigo, string Titulo, string? Sub);

/// <summary>Modulos que pueden ser ancla de un canal de Caso (Fase 2) y su etiqueta visible.</summary>
public static class CanalModuloAncla
{
    public const string Pqrsd = "pqrsd";
    public const string Tarea = "tarea";
    public const string Equipo = "equipo";
    public const string Contrato = "contrato";

    public static readonly IReadOnlyList<string> Todos = new[] { Pqrsd, Tarea, Equipo, Contrato };

    public static bool Valido(string? m) => m is not null && Todos.Contains(m);

    public static string Etiqueta(string? m) => m switch
    {
        Pqrsd => "PQRSD",
        Tarea => "Tareas",
        Equipo => "Equipos",
        Contrato => "Contratos",
        _ => m ?? "",
    };

    public static string Icono(string? m) => m switch
    {
        Pqrsd => "fi-rr-comment-question",
        Tarea => "fi-rr-list-check",
        Equipo => "fi-rr-screwdriver",
        Contrato => "fi-rr-file-signature",
        _ => "fi-rr-anchor",
    };

    /// <summary>Pagina donde se abre el registro (deep-link ?abrir= donde el modulo lo soporta).</summary>
    public static string? Ruta(string? m, Guid id) => m switch
    {
        Pqrsd => $"/pqrs?abrir={id}",
        Tarea => $"/tareas?abrir={id}",
        Equipo => $"/equipos-activos?abrir={id}",
        Contrato => $"/contratos?abrir={id}",
        _ => null,
    };
}

/// <summary>Persona del equipo interno que se puede invitar (usuario activo de la copropiedad, rol no residente).</summary>
public record CanalCandidatoDto(Guid PersonaId, string Nombre, string? Rol);

/// <summary>Crear canal. En un Caso, AnclaModulo + AnclaRegistroId eligen el registro (el servidor arma la fuente).</summary>
public record CrearCanalRequest(
    string Nombre,
    TipoCanal Tipo,
    IReadOnlyList<Guid>? MiembrosPersonaIds,
    PuenteCanal Puente = PuenteCanal.Ninguno,
    IReadOnlyList<CanalFuenteDto>? Fuentes = null,
    string? AnclaModulo = null,
    Guid? AnclaRegistroId = null);

/// <summary>
/// Menu "Mas opciones" (2026-12-15). MERGE: lo que llega null no cambia. Reglas = filtros nuevos del canal
/// Inteligente (mismo modulo); un Caso no cambia de registro.
/// </summary>
public record EditarCanalRequest(string? Nombre = null, string? Icono = null, IReadOnlyList<CanalReglaDto>? Reglas = null);

/// <summary>Iconos que se pueden elegir al renombrar un canal (el servidor rechaza otros).</summary>
public static class CanalIconos
{
    public static readonly IReadOnlyList<string> Permitidos = new[]
    {
        "fi-rr-comments", "fi-rr-anchor", "fi-rr-filter", "fi-rr-comment-question", "fi-rr-list-check",
        "fi-rr-screwdriver", "fi-rr-file-signature", "fi-rr-tools", "fi-rr-users", "fi-rr-shield-check",
        "fi-rr-building", "fi-rr-megaphone", "fi-rr-home", "fi-rr-leaf", "fi-rr-broom", "fi-rr-water",
        "fi-rr-bulb", "fi-rr-car", "fi-rr-key", "fi-rr-calendar-clock",
    };
}

public record EnviarMensajeCanalRequest(string Texto, string? Hilo = null, IReadOnlyList<Guid>? Menciones = null);

/// <summary>Invitar al canal. Externo = residente/proveedor: la regla de privacidad lo valida el servidor.</summary>
public record InvitarCanalRequest(
    IReadOnlyList<Guid>? PersonaIds,
    ClaseMiembroCanal Clase = ClaseMiembroCanal.Interno);

// ============================ De chat a accion (Fase 2) ============================

/// <summary>Crear una tarea desde el canal: queda ligada al registro ancla (o suelta en un canal de Tema).</summary>
public record CanalCrearTareaRequest(string Titulo, string? Descripcion, Guid? AsignadoPersonaId, DateOnly? FechaVencimiento);

/// <summary>Programar mantenimiento del equipo ancla del canal.</summary>
public record CanalProgramarMantenimientoRequest(
    string Titulo,
    PeriodicidadProgramacion Periodicidad,
    DateOnly FechaProximaEjecucion,
    string? Descripcion);

/// <summary>Resultado de una accion: texto para el aviso, codigo del registro creado y enlace si aplica.</summary>
public record CanalAccionResultDto(string Mensaje, string? Codigo, string? Url);
