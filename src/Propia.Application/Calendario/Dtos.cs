using Propia.Domain.Enums;

namespace Propia.Application.Calendario;

// ===========================================================================
// Eventos agregados del calendario (de Capa 2 modulos productores + internos)
// ===========================================================================

/// <summary>Evento unificado que aparece en el calendario - viene de cualquier modulo productor o de eventos internos.</summary>
public record EventoCalendarioDto(
    string Id,                       // "interno:{guid}" o "asamblea:{guid}" etc.
    CategoriaEvento Categoria,
    string Titulo,
    string? Descripcion,
    Guid? TenantId,
    string? CopropiedadNombre,
    string? CopropiedadColor,
    DateTimeOffset FechaInicio,
    DateTimeOffset? FechaFin,
    bool EsDiaCompleto,
    string ZonaHoraria,
    /// <summary>URL al modulo origen para navegar (ej. /asambleas/{id}).</summary>
    string? UrlModuloOrigen,
    /// <summary>True si es evento interno (icono lapiz + borde punteado).</summary>
    bool EsInterno,
    // ---- Detalle para el calendario de la copropiedad (/calendario). Opcionales: /org/calendario no los usa.
    string? Lugar = null,
    string? Responsable = null,
    string? Estado = null,
    /// <summary>Codigo del registro en su modulo (TAR-0112, PQR-2026-0044, numero de contrato o poliza).</summary>
    string? Codigo = null,
    /// <summary>True solo para Tarea, Mantenimiento e Interno: se pueden reprogramar arrastrando.</summary>
    bool PuedeMover = false,
    /// <summary>Fecha pasada y el registro sigue abierto (tarea sin completar, PQRSD sin responder...).</summary>
    bool EsVencido = false,
    TipoEventoInterno? TipoInterno = null,
    int? RecordatorioMinutos = null);

/// <summary>Copropiedad que el usuario puede ver en el calendario (acceso activo, no archivada).</summary>
public record CopropiedadCalendarioDto(Guid TenantId, string Nombre, string Sigla, string Color, string? Ciudad, bool Activa);

public record CriticoDto(
    string Id,
    SeveridadCritico Severidad,
    string Titulo,
    string Descripcion,
    Guid? TenantId,
    string? CopropiedadNombre,
    DateTimeOffset Vencimiento,
    int DiasRestantes,
    string? UrlModuloOrigen);

// ===========================================================================
// Eventos internos (CRUD)
// ===========================================================================

public record EventoInternoDto(
    Guid Id,
    Guid OrganizacionId,
    Guid? TenantId,
    string? CopropiedadNombre,
    string Titulo,
    string? Descripcion,
    TipoEventoInterno Tipo,
    DateTimeOffset FechaInicio,
    DateTimeOffset? FechaFin,
    bool EsDiaCompleto,
    int? RecordatorioMinutos,
    Guid CreadoPorUsuarioId,
    DateTimeOffset CreadoAt);

public record CrearEventoInternoRequest(
    Guid? TenantId,
    string Titulo,
    string? Descripcion,
    TipoEventoInterno Tipo,
    DateTimeOffset FechaInicio,
    DateTimeOffset? FechaFin,
    bool EsDiaCompleto,
    int? RecordatorioMinutos);

public record ActualizarEventoInternoRequest(
    string Titulo,
    string? Descripcion,
    TipoEventoInterno Tipo,
    DateTimeOffset FechaInicio,
    DateTimeOffset? FechaFin,
    bool EsDiaCompleto,
    int? RecordatorioMinutos);

// ===========================================================================
// Filtros y configuracion del usuario
// ===========================================================================

public record FiltroCalendarioDto(
    DateOnly Desde,
    DateOnly Hasta,
    IReadOnlyList<Guid>? Copropiedades,
    IReadOnlyList<CategoriaEvento>? Categorias,
    /// <summary>Solo lo asignado al usuario: tareas, mantenimientos y PQRSD donde es responsable + sus eventos.</summary>
    bool SoloMios = false);

public record CalendarioConfigDto(
    VistaCalendario VistaDefault,
    VistaCalendario UltimaVista,
    IReadOnlyList<Guid>? FiltroCopropiedades,
    IReadOnlyList<CategoriaEvento>? FiltroTipos,
    Guid? IcalToken,
    int AnticipacionAsamblea,
    int AnticipacionTarea,
    int AnticipacionMantenimiento,
    int AnticipacionPqrsd);

public record ActualizarConfigCalendarioRequest(
    VistaCalendario VistaDefault,
    IReadOnlyList<Guid>? FiltroCopropiedades,
    IReadOnlyList<CategoriaEvento>? FiltroTipos,
    int AnticipacionAsamblea,
    int AnticipacionTarea,
    int AnticipacionMantenimiento,
    int AnticipacionPqrsd,
    /// <summary>Ultima vista usada (null = no cambiarla).</summary>
    VistaCalendario? UltimaVista = null);

// ===========================================================================
// Resumen
// ===========================================================================

public record ResumenCalendarioDto(
    int TotalEventosProximos30Dias,
    int Criticos,
    int Asambleas,
    int Mantenimientos,
    int TareasVencen,
    int EventosInternos);
