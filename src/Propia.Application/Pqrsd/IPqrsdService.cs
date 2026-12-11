using Propia.Application.MiCopropiedad;
using Propia.Domain.Enums;

namespace Propia.Application.Pqrsd;

/// <summary>Modulo 2.9 PQRSD y Convivencia - spec v1.0 MVP.</summary>
public interface IPqrsdService
{
    // Tablero configurable: columnas (estados) editables
    Task<IReadOnlyList<PqrsdEstadoDto>> ListarEstadosAsync(CancellationToken ct);
    Task<PqrsdEstadoDto> CrearEstadoAsync(CrearEstadoPqrsdRequest req, CancellationToken ct);
    Task<bool> ActualizarEstadoAsync(Guid id, ActualizarEstadoPqrsdRequest req, CancellationToken ct);
    Task<bool> EliminarEstadoAsync(Guid id, CancellationToken ct);
    Task<bool> ReordenarEstadoAsync(Guid id, string direccion, CancellationToken ct);
    Task<bool> MoverAEstadoAsync(Guid expedienteId, Guid estadoId, CancellationToken ct);

    // Tablero configurable: campos dinamicos (port de Tareas)
    Task<IReadOnlyList<PqrsdCampoDto>> ListarCamposAsync(CancellationToken ct);
    Task<IReadOnlyList<PqrsdCampoDto>> ListarCamposArchivadosAsync(CancellationToken ct);
    Task<PqrsdCampoDto> CrearCampoAsync(GuardarCampoPqrsdRequest req, CancellationToken ct);
    Task<bool> ActualizarCampoAsync(Guid id, GuardarCampoPqrsdRequest req, CancellationToken ct);
    // Adaptadores del Selector de Campos estandar (forma {prefijo}-campos): el gestor compartido
    // (ConfigCamposEntidad) envia Crear/ActualizarCampoDefinicionRequest (label, tipo, opciones). El
    // ActualizarCampoDef es MERGE: solo toca label/tipo/opciones y conserva el resto de la definicion.
    Task<PqrsdCampoDto> CrearCampoDefAsync(CrearCampoDefinicionRequest req, CancellationToken ct);
    Task<bool> ActualizarCampoDefAsync(Guid id, ActualizarCampoDefinicionRequest req, CancellationToken ct);
    Task<bool> EliminarCampoAsync(Guid id, CancellationToken ct);
    Task<bool> SetCampoActivoAsync(Guid id, bool activo, CancellationToken ct);
    Task<bool> ReordenarCampoAsync(Guid id, string direccion, CancellationToken ct);

    // Expediente: archivar, asignar unidad/persona, campos dinamicos
    Task<bool> ArchivarExpedienteAsync(Guid id, bool archivar, CancellationToken ct);
    /// <summary>Usuarios activos a los que se les puede asignar un caso; TieneAcceso = su rol ve el modulo PQRSD.</summary>
    Task<IReadOnlyList<PqrsdResponsableDto>> ListarResponsablesAsync(CancellationToken ct);

    Task<bool> ActualizarExpedienteAsync(Guid id, ActualizarExpedienteRequest req, CancellationToken ct);

    /// <summary>Agrega un reporte de actividad (comentario libre) al expediente. Devuelve el comentario creado o null si el expediente no existe.</summary>
    Task<PqrsdComentarioDto?> ReportarActividadAsync(Guid id, ReportarActividadPqrsdRequest req, CancellationToken ct);

    /// <summary>Notifica las @menciones escritas en un comentario/caption de adjunto (canal InApp).</summary>
    Task NotificarMencionComentarioAsync(Guid expedienteId, string? texto, CancellationToken ct);

    /// <summary>Crea una tarea interna (2.10) a partir del PQR y la vincula. Idempotente (devuelve la existente).</summary>
    Task<Guid?> GenerarTareaAsync(Guid id, CancellationToken ct);

    // Categorias y plazos
    Task<IReadOnlyList<PqrsdCategoriaDto>> ListarCategoriasAsync(CancellationToken ct);
    Task<PqrsdCategoriaDto> CrearCategoriaAsync(CrearCategoriaRequest req, CancellationToken ct);
    Task<bool> ActualizarCategoriaAsync(Guid id, ActualizarCategoriaRequest req, CancellationToken ct);
    Task<bool> EliminarCategoriaAsync(Guid id, CancellationToken ct);
    Task<int> RestablecerCategoriasBaseAsync(CancellationToken ct);

    Task<IReadOnlyList<PqrsdPlazoDto>> ListarPlazosAsync(CancellationToken ct);
    Task<bool> ActualizarPlazoAsync(TipoPqrsd tipo, ActualizarPlazoRequest req, CancellationToken ct);

    // Tipos configurables (catalogo editable por copropiedad)
    Task<IReadOnlyList<PqrsdTipoDto>> ListarTiposAsync(bool incluirInactivos, CancellationToken ct);
    Task<PqrsdTipoDto> CrearTipoAsync(GuardarTipoPqrsdRequest req, CancellationToken ct);
    Task<bool> ActualizarTipoAsync(Guid id, GuardarTipoPqrsdRequest req, CancellationToken ct);
    Task<bool> EliminarTipoAsync(Guid id, CancellationToken ct);

    // Bandeja + ficha
    Task<PqrsdBandejaDto> GetBandejaAsync(EstadoPqrsd? estado, TipoPqrsd? tipo, Guid? categoriaId, string? query, bool incluirArchivados, CancellationToken ct, Guid? soloRadicadorId = null);
    Task<PqrsdExpedienteDetalleDto?> GetExpedienteAsync(Guid id, CancellationToken ct);

    // Radicacion (residente o admin)
    Task<PqrsdExpedienteDetalleDto> RadicarAsync(RadicarPqrsdRequest req, CancellationToken ct);
    /// <summary>Lanza si la persona no es de la copropiedad actual (personas es global).</summary>
    Task ValidarSolicitanteAsync(Guid? personaId, CancellationToken ct);

    /// <summary>Confirmacion de radicado al radicador por sus canales (la misma que manda RadicarAsync). Para cuando se
    /// radico con OmitirConfirmacionRadicador y el acuse por el buzon no salio. False si el expediente no existe.</summary>
    Task<bool> EnviarConfirmacionRadicadoAsync(Guid expedienteId, CancellationToken ct);

    // Formulario publico (sin login): branding + catalogos, y radicacion externa
    /// <summary>Config del formulario publico (nombre + logo de la copropiedad + tipos/categorias activos). Null si el tenant no existe o no esta activo.</summary>
    Task<PqrsdPublicoConfigDto?> GetConfigPublicoAsync(Guid tenantId, CancellationToken ct);
    /// <summary>Radica un PQRSD desde el formulario publico. Resuelve/crea la persona por documento y matchea la unidad por numero exacto.</summary>
    Task<RadicarPublicoResultDto> RadicarPublicoAsync(Guid tenantId, RadicarPublicoRequest req, string? ipOrigen, CancellationToken ct);

    /// <summary>Config editable (admin) del formulario publico: que campos opcionales se muestran.</summary>
    Task<PqrsdFormularioPublicoConfigDto> GetFormularioPublicoConfigAsync(CancellationToken ct);
    /// <summary>Guarda (upsert) la config del formulario publico para la copropiedad activa.</summary>
    Task<bool> GuardarFormularioPublicoConfigAsync(PqrsdFormularioPublicoConfigDto req, CancellationToken ct);

    /// <summary>Config de consecutivos de radicado (expediente y respuesta). Crea la fila con valores por defecto si no existe.</summary>
    Task<PqrsdConsecutivoConfigDto> GetConsecutivoConfigAsync(CancellationToken ct);
    /// <summary>Guarda (upsert) la config de consecutivos para la copropiedad activa.</summary>
    Task<bool> GuardarConsecutivoConfigAsync(PqrsdConsecutivoConfigDto req, CancellationToken ct);

    /// <summary>Config del envio de respuestas por WhatsApp (plantilla aprobada + linea).</summary>
    Task<PqrsdWhatsAppConfigDto> GetWhatsAppConfigAsync(CancellationToken ct);
    /// <summary>Guarda (upsert) la config de WhatsApp para la copropiedad activa.</summary>
    Task<bool> GuardarWhatsAppConfigAsync(PqrsdWhatsAppConfigDto req, CancellationToken ct);
    /// <summary>Marca/desmarca un campo dinamico para que se pida en el formulario publico.</summary>
    Task<bool> SetCampoPublicoAsync(Guid campoId, bool mostrar, CancellationToken ct);

    // Vista del residente
    Task<IReadOnlyList<PqrsdBandejaItemDto>> ListarMisPqrsdAsync(CancellationToken ct);

    // Ciclo de gestion
    Task<bool> TomarExpedienteAsync(Guid id, TomarExpedienteRequest req, CancellationToken ct);
    Task<bool> ResponderAsync(Guid id, ResponderExpedienteRequest req, CancellationToken ct);
    // G-07: al ENVIAR la respuesta oficial (correo/WhatsApp) el expediente debe pasar a Respondida (o
    // cerrarse si ya hubo inconformidad), fijar RespuestaAdminAt e historial. Reusa la transicion de
    // ResponderAsync pero NO reenvia al radicador: el envio ya lo hizo el endpoint. Idempotente: reenviar
    // una respuesta ya registrada no vuelve a transicionar.
    Task<bool> MarcarRespondidaAsync(Guid id, string texto, CancellationToken ct);
    Task<bool> ManifestarInconformidadAsync(Guid id, ManifestarInconformidadRequest req, CancellationToken ct);
    Task<bool> CerrarDefinitivoAsync(Guid id, CerrarDefinitivoRequest req, CancellationToken ct);

    // Seguimiento publico (link compartible con el radicador)
    /// <summary>Marca/desmarca un adjunto como compartido en el link publico de seguimiento. False si no existe.</summary>
    Task<bool> SetAdjuntoCompartidoAsync(Guid expedienteId, Guid adjuntoId, bool compartido, CancellationToken ct);
    /// <summary>Devuelve (creando si hace falta) el token del link publico de seguimiento del expediente. Null si no existe.</summary>
    Task<Guid?> ObtenerOCrearShareTokenAsync(Guid expedienteId, CancellationToken ct);
    /// <summary>Reemplaza el token del link publico de seguimiento: el link anterior deja de funcionar.</summary>
    Task<Guid?> RegenerarShareTokenAsync(Guid expedienteId, CancellationToken ct);
    /// <summary>Vista publica del seguimiento resuelta por (tenant, token). Null si no matchea. Solo adjuntos compartidos.</summary>
    Task<PqrsdSeguimientoPublicoDto?> GetSeguimientoPublicoAsync(Guid tenantId, Guid token, CancellationToken ct);

    /// <summary>Documento que el solicitante envia desde su link. Valida que el caso siga abierto y el tope de archivos.
    /// Null = el link no existe; devuelve el id del expediente.</summary>
    Task<Guid?> SubirDesdeSeguimientoAsync(Guid tenantId, Guid token, string nombreArchivo, string tipoMime, long tamanio, Stream contenido, CancellationToken ct);

    /// <summary>Nombre y apellido de un usuario (null si no se puede resolver).</summary>
    Task<string?> NombreUsuarioAsync(Guid usuarioId, CancellationToken ct);

    // Respuestas tipo correo (borradores con editor enriquecido)
    /// <summary>Lista las respuestas (borradores) del expediente, mas recientes primero, con sus adjuntos.</summary>
    Task<IReadOnlyList<PqrsdRespuestaDto>> ListarRespuestasAsync(Guid expedienteId, CancellationToken ct);
    /// <summary>Crea una respuesta borrador (guarda con trazabilidad autor/fecha). Null si el expediente no existe.</summary>
    Task<PqrsdRespuestaDto?> CrearRespuestaBorradorAsync(Guid expedienteId, CrearRespuestaBorradorRequest req, CancellationToken ct);
    Task<PqrsdRespuestaDto?> ActualizarRespuestaBorradorAsync(Guid expedienteId, Guid respuestaId, CrearRespuestaBorradorRequest req, CancellationToken ct);
    /// <summary>Archiva/desarchiva una respuesta (sale de las tarjetas activas hacia la tabla de archivados).</summary>
    Task<bool> ArchivarRespuestaAsync(Guid expedienteId, Guid respuestaId, bool archivar, CancellationToken ct);
    /// <summary>Historial de versiones del documento de una respuesta (mas reciente primero).</summary>
    Task<IReadOnlyList<PqrsdRespuestaVersionDto>> ListarVersionesRespuestaAsync(Guid expedienteId, Guid respuestaId, CancellationToken ct);
    /// <summary>Compone el HTML del documento oficial (membrete + cuerpo) para vista previa o PDF. Null si no existe expediente/tenant.</summary>
    Task<string?> ComponerDocumentoRespuestaAsync(Guid expedienteId, string cuerpoHtml, CancellationToken ct);

    // Plantillas de respuesta: el catalogo vive en IPlantillasDocumentoService (categoria "pqrsd").
    /// <summary>Devuelve el cuerpo de la plantilla con los tokens reemplazados por los datos reales del expediente.</summary>
    Task<string?> ResolverPlantillaAsync(Guid expedienteId, Guid plantillaId, CancellationToken ct);

    // Tutela
    Task<bool> ActivarTutelaAsync(Guid id, ActivarTutelaRequest req, CancellationToken ct);

    /// <summary>Prorroga: amplia el plazo en N dias habiles, pide motivo y lo deja en la traza (historial).</summary>
    Task<bool> AmpliarPlazoAsync(Guid id, AmpliarPlazoRequest req, CancellationToken ct);

    // Comite de Convivencia (solo Denuncia)
    Task<PqrsdComiteSesionDto> EscalarAComiteAsync(Guid expedienteId, EscalarAComiteRequest req, CancellationToken ct);
    Task<bool> RegistrarSesionComiteAsync(Guid sesionId, RegistrarSesionComiteRequest req, CancellationToken ct);

    /// <summary>Tablero del modulo Tareas donde caen las tareas creadas desde un PQR (null = "PQRSD" por defecto).</summary>
    Task<Guid?> ObtenerTableroTareasConfigAsync(CancellationToken ct);
    /// <summary>Id del tablero de Tareas que usa PQRSD (garantizado; crea el default si no existe).</summary>
    Task<Guid> ObtenerTableroPqrsdIdAsync(CancellationToken ct);
    Task GuardarTableroTareasConfigAsync(Guid? tableroId, CancellationToken ct);
}
