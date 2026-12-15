namespace Propia.Application.Canales;

/// <summary>
/// Modulo Canales (2026-12-05). Solo los miembros ven y escriben en un canal (la membresia la da la persona
/// del usuario, claim persona_id). Crear e invitar se gatean ademas con el permiso CANALES en el controller.
/// Las validaciones de negocio salen como InvalidOperationException (400) y la falta de membresia como
/// UnauthorizedAccessException (403).
/// </summary>
public interface ICanalesService
{
    /// <summary>Canales donde el usuario actual es miembro (no archivados), con no-leidos y ultimo mensaje.</summary>
    Task<IReadOnlyList<CanalResumenDto>> ListarAsync(CancellationToken ct);

    /// <summary>Canal con miembros y mensajes. Null si no existe o el usuario no es miembro.</summary>
    Task<CanalDetalleDto?> ObtenerAsync(Guid canalId, CancellationToken ct);

    /// <summary>Mensajes posteriores a <paramref name="desde"/> (refresco incremental de la conversacion).</summary>
    Task<IReadOnlyList<CanalMensajeDto>?> MensajesDesdeAsync(Guid canalId, DateTimeOffset? desde, CancellationToken ct);

    Task<CanalDetalleDto> CrearAsync(CrearCanalRequest req, CancellationToken ct);

    Task<CanalMensajeDto?> EnviarAsync(Guid canalId, EnviarMensajeCanalRequest req, CancellationToken ct);

    /// <summary>Marca el canal como leido para el usuario actual.</summary>
    Task<bool> MarcarLeidoAsync(Guid canalId, CancellationToken ct);

    /// <summary>Menu "Mas opciones": nombre, icono y filtros del Inteligente (MERGE). Null = no es integrante.</summary>
    Task<CanalDetalleDto?> EditarAsync(Guid canalId, EditarCanalRequest req, CancellationToken ct);

    /// <summary>Archiva (solo lectura, sin hitos ni externos) o restaura el canal. False = no es integrante.</summary>
    Task<bool> ArchivarAsync(Guid canalId, bool archivar, CancellationToken ct);

    /// <summary>El canal deja (o vuelve) a contarle no leidos al usuario actual.</summary>
    Task<bool> SilenciarAsync(Guid canalId, bool silenciar, CancellationToken ct);

    /// <summary>El usuario actual deja el canal (no si es el unico integrante del equipo).</summary>
    Task<bool> SalirAsync(Guid canalId, CancellationToken ct);

    /// <summary>Agrega miembros. Externos solo en canales acotados a sus propios registros (regla fija).</summary>
    Task<IReadOnlyList<CanalMiembroDto>?> InvitarAsync(Guid canalId, InvitarCanalRequest req, CancellationToken ct);

    /// <summary>Equipo interno invitable: usuarios activos de la copropiedad con rol administrativo u operativo.</summary>
    Task<IReadOnlyList<CanalCandidatoDto>> CandidatosAsync(CancellationToken ct);

    /// <summary>Registros de un modulo elegibles como ancla de un canal de Caso (busqueda por codigo o texto).</summary>
    Task<IReadOnlyList<CanalRegistroDto>> RegistrosAsync(string modulo, string? q, Guid? id, CancellationToken ct);

    /// <summary>Canales de Caso anclados a un registro donde el usuario actual es miembro (boton "Abrir canal").</summary>
    Task<IReadOnlyList<CanalResumenDto>> PorRegistroAsync(string modulo, Guid registroId, CancellationToken ct);

    // ------------------------- Fase 3: canal Inteligente -------------------------

    /// <summary>Campos filtrables del modulo con sus opciones de la copropiedad (constructor de la fuente).</summary>
    Task<IReadOnlyList<CanalCampoFuenteDto>> CamposFuenteAsync(string modulo, CancellationToken ct);

    /// <summary>Registros que hoy cumplen la fuente del canal Inteligente, con no-leidos por hilo. Null = no es miembro.</summary>
    Task<IReadOnlyList<CanalRegistroHiloDto>?> RegistrosCanalAsync(Guid canalId, CancellationToken ct);

    /// <summary>Mensajes de un hilo (general o id de registro) posteriores a desde. Null = no es miembro.</summary>
    Task<IReadOnlyList<CanalMensajeDto>?> MensajesHiloAsync(Guid canalId, string? hilo, DateTimeOffset? desde, CancellationToken ct);

    /// <summary>Marca leido un hilo (general = todo el canal en Tema/Caso). False = no es miembro.</summary>
    Task<bool> MarcarLeidoHiloAsync(Guid canalId, string? hilo, CancellationToken ct);

    // ------------------------- Fase 4: externos -------------------------

    /// <summary>Externos invitables (regla de privacidad: ligados a un registro de la fuente). Null = no es miembro.</summary>
    Task<IReadOnlyList<CanalCandidatoExternoDto>?> CandidatosExternosAsync(Guid canalId, CancellationToken ct);

    /// <summary>Invita un externo acotado a su registro (WhatsApp o enlace). Null = no es miembro.</summary>
    Task<CanalInvitacionExternaDto?> InvitarExternoAsync(Guid canalId, InvitarExternoRequest req, CancellationToken ct);

    /// <summary>Enlace personal (nuevo, 30 dias) de un miembro externo. Null = no es miembro o no es externo.</summary>
    Task<string?> EnlaceExternoAsync(Guid canalId, Guid miembroId, CancellationToken ct);

    /// <summary>Saca a un externo del canal (corta su WhatsApp y su enlace). False = no es miembro o no existe.</summary>
    Task<bool> QuitarExternoAsync(Guid canalId, Guid miembroId, CancellationToken ct);
}

/// <summary>
/// "De chat a accion" (Fase 2): desde un canal donde el usuario es miembro, crear una tarea, programar el
/// mantenimiento del equipo ancla, guardar la conversacion en el expediente del registro (PDF) y pedir el resumen
/// a la IA. Cada accion deja su HITO en el canal. Null = el canal no existe o el usuario no es miembro.
/// </summary>
/// <remarks>Fase 3: en un canal Inteligente, <c>hilo</c> = id del registro: la accion se hace sobre ese registro.</remarks>
public interface ICanalAccionesService
{
    Task<CanalAccionResultDto?> CrearTareaAsync(Guid canalId, CanalCrearTareaRequest req, CancellationToken ct, string? hilo = null);
    Task<CanalAccionResultDto?> ProgramarMantenimientoAsync(Guid canalId, CanalProgramarMantenimientoRequest req, CancellationToken ct, string? hilo = null);
    Task<CanalAccionResultDto?> GuardarEnExpedienteAsync(Guid canalId, CancellationToken ct, string? hilo = null);
    Task<CanalMensajeDto?> ResumenIaAsync(Guid canalId, CancellationToken ct, string? hilo = null);
}

/// <summary>
/// Asistente Propia en el canal: responde al mensaje que lo menciono (@Propia) y resuelve sus propuestas. La
/// membresia se valida igual que en el canal (null = no es miembro); el permiso del modulo de destino de una propuesta
/// lo exige el controller al confirmar (TipoPropuestaAsync dice cual).
/// </summary>
public interface ICanalAsistenteService
{
    Task<CanalMensajeDto?> PreguntarAsync(Guid canalId, Guid mensajeId, CancellationToken ct);
    /// <summary>Tipo de la propuesta pendiente del mensaje (unidad / pqrsd / tarea) o null si no hay.</summary>
    Task<string?> TipoPropuestaAsync(Guid canalId, Guid mensajeId, CancellationToken ct);
    Task<CanalMensajeDto?> ConfirmarAsync(Guid canalId, Guid mensajeId, CancellationToken ct);
    Task<CanalMensajeDto?> DescartarAsync(Guid canalId, Guid mensajeId, CancellationToken ct);
}

/// <summary>Fase 3: resumen DIARIO sin IA de los canales con actividad (lo corre el job CanalesResumenDiario).</summary>
public interface ICanalesResumenService
{
    /// <summary>Publica el resumen del dia en los canales de la copropiedad actual con actividad desde el ultimo. Devuelve cuantos.</summary>
    Task<int> PublicarResumenesAsync(DateTimeOffset ahora, CancellationToken ct);
}
