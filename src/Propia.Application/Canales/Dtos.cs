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
    ViaCanal Via);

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
    DateTimeOffset CreatedAt);

/// <summary>Fila de la lista (rail) de canales del usuario.</summary>
public record CanalResumenDto(
    Guid Id,
    string Nombre,
    TipoCanal Tipo,
    string? Icono,
    PuenteCanal Puente,
    int Miembros,
    int NoLeidos,
    CanalMensajeDto? Ultimo);

public record CanalDetalleDto(
    Guid Id,
    string Nombre,
    TipoCanal Tipo,
    string? Icono,
    PuenteCanal Puente,
    IReadOnlyList<CanalFuenteDto> Fuentes,
    IReadOnlyList<CanalMiembroDto> Miembros,
    IReadOnlyList<CanalMensajeDto> Mensajes);

/// <summary>Persona del equipo interno que se puede invitar (usuario activo de la copropiedad, rol no residente).</summary>
public record CanalCandidatoDto(Guid PersonaId, string Nombre, string? Rol);

public record CrearCanalRequest(
    string Nombre,
    TipoCanal Tipo,
    IReadOnlyList<Guid>? MiembrosPersonaIds,
    PuenteCanal Puente = PuenteCanal.Ninguno,
    IReadOnlyList<CanalFuenteDto>? Fuentes = null);

public record EnviarMensajeCanalRequest(string Texto, string? Hilo = null);

/// <summary>Invitar al canal. Externo = residente/proveedor: la regla de privacidad lo valida el servidor.</summary>
public record InvitarCanalRequest(
    IReadOnlyList<Guid>? PersonaIds,
    ClaseMiembroCanal Clase = ClaseMiembroCanal.Interno);
