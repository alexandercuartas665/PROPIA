using Propia.Domain.Enums;

namespace Propia.Application.Pqrsd;

// ===================== Categorias y plazos =====================

public record PqrsdCategoriaDto(Guid Id, string Nombre, bool EsPredeterminada, bool Activa, int Orden, string? Color = null);
public record CrearCategoriaRequest(string Nombre, int Orden);
public record ActualizarCategoriaRequest(string Nombre, bool Activa, int Orden, string? Color = null);

public record PqrsdPlazoDto(TipoPqrsd Tipo, int DiasHabiles, int DiasInconformidad, NivelUrgenciaPqrsd NivelUrgencia);
public record ActualizarPlazoRequest(int DiasHabiles, int DiasInconformidad, NivelUrgenciaPqrsd NivelUrgencia);

// ===================== Expediente =====================

public record PqrsdAdjuntoDto(Guid Id, string NombreArchivo, string TipoMime, long TamanioBytes, string UrlStorage, DateTimeOffset CreatedAt,
    string? SubidoPorNombre = null, Guid? SubidoPorUsuarioId = null, string? Texto = null, bool Compartido = false);

public record PqrsdHistorialDto(
    EstadoPqrsd? EstadoAnterior,
    EstadoPqrsd EstadoNuevo,
    Guid? ActorUsuarioId,
    OrigenCambioEstado Origen,
    string? Nota,
    DateTimeOffset CreatedAt,
    /// <summary>Quien hizo el cambio (null = el sistema o el solicitante desde su link).</summary>
    string? ActorNombre = null);

public record PqrsdBandejaItemDto(
    Guid Id,
    string NumeroRadicado,
    TipoPqrsd Tipo,
    string CategoriaNombre,
    string DescripcionResumen,
    EstadoPqrsd Estado,
    SemaforoPqrsd Semaforo,
    /// <summary>Si el expediente tiene reserva de identidad, este es null para el admin.</summary>
    string? RadicadorNombre,
    string? UnidadNumero,
    bool IdentidadReservada,
    bool TutelaActiva,
    DateOnly FechaVencimiento,
    int DiasHastaVencimiento,
    NivelUrgenciaPqrsd NivelUrgencia,
    bool TieneComiteActivo,
    DateTimeOffset CreatedAt,
    /// <summary>Columna del tablero configurable donde se ubica el expediente.</summary>
    Guid? EstadoId = null,
    bool Archivado = false,
    Guid? UnidadPrivadaId = null,
    Guid? RadicadorPersonaId = null,
    IReadOnlyList<PqrsdCampoValorDto>? Campos = null,
    /// <summary>Nombre del tipo configurable elegido (fallback al label del enum).</summary>
    string? TipoNombre = null,
    /// <summary>Responsable del caso (null = sin asignar).</summary>
    Guid? AsignadoPersonaId = null,
    string? AsignadoNombre = null,
    Guid? TipoId = null);

/// <summary>Candidato a responsable de un caso. Sin acceso al modulo PQRSD no se le puede asignar.</summary>
public record PqrsdResponsableDto(Guid PersonaId, string NombreCompleto, string RolNombre, bool TieneAcceso);

public record PqrsdKpisDto(
    int Total, int Recibidas, int EnGestion, int Respondidas, int Cerradas,
    int PorVencer, int Vencidas, int ConTutela, int ConComite);

/// <summary>Una unidad de la persona que entra (para que el residente elija por cual radica).</summary>
public record PqrsdMiUnidadDto(Guid Id, string Nombre);

public record PqrsdBandejaDto(PqrsdKpisDto Kpis, IReadOnlyList<PqrsdBandejaItemDto> Items);

public record PqrsdComiteSesionDto(
    Guid Id,
    DateTimeOffset? FechaSesion,
    ModalidadComite Modalidad,
    string? EnlaceReunion,
    ResultadoComite? Resultado,
    string? BorradorActa,
    string? ActaFinal,
    Guid ActivadaPorUsuarioId,
    DateTimeOffset CreatedAt,
    IReadOnlyList<PqrsdComiteMiembroDto> Miembros);

public record PqrsdComiteMiembroDto(Guid Id, Guid PersonaId, string Nombre);

public record PqrsdExpedienteDetalleDto(
    Guid Id,
    string NumeroRadicado,
    TipoPqrsd Tipo,
    Guid CategoriaId,
    string CategoriaNombre,
    string Descripcion,
    EstadoPqrsd Estado,
    SemaforoPqrsd Semaforo,
    /// <summary>Null si IdentidadReservada y el solicitante es el Admin sin override.</summary>
    string? RadicadorNombre,
    Guid? RadicadorPersonaId,
    string? UnidadNumero,
    bool IdentidadReservada,
    bool TutelaActiva,
    DateTimeOffset? TutelaActivadaAt,
    DateOnly FechaVencimiento,
    int DiasHastaVencimiento,
    NivelUrgenciaPqrsd NivelUrgencia,
    string? RespuestaAdmin,
    DateTimeOffset? RespuestaAdminAt,
    string? InconformidadTexto,
    DateTimeOffset? InconformidadAt,
    string? RespuestaDefinitiva,
    DateTimeOffset? RespuestaDefinitivaAt,
    DateTimeOffset? FechaCierre,
    Guid? TareaId,
    DateTimeOffset CreatedAt,
    IReadOnlyList<PqrsdAdjuntoDto> Adjuntos,
    IReadOnlyList<PqrsdHistorialDto> Historial,
    PqrsdComiteSesionDto? Comite,
    Guid? EstadoId = null,
    Guid? UnidadPrivadaId = null,
    bool Archivado = false,
    IReadOnlyList<PqrsdCampoValorDto>? Campos = null,
    Guid? TipoId = null,
    string? TipoNombre = null,
    Guid? AsignadoPersonaId = null,
    string? AsignadoNombre = null,
    int Progreso = 0,
    IReadOnlyList<PqrsdComentarioDto>? Comentarios = null,
    /// <summary>Dias habiles de prorroga acumulados (ya sumados a FechaVencimiento).</summary>
    int ProrrogaDias = 0,
    /// <summary>Correo del radicador (tercero) para responderle. Null si reserva de identidad o sin correo.</summary>
    string? RadicadorCorreo = null,
    string? RadicadorTelefono = null,
    // ----- Datos de recepcion (bitacora legal) -----
    MedioRecepcionPqrsd? MedioRecepcion = null,
    string? Seccional = null,
    string? Administrador = null,
    DateOnly? FechaRecibido = null);

public record PqrsdComentarioDto(Guid Id, string Texto, string? AutorNombre, DateTimeOffset CreatedAt, Guid? AutorUsuarioId = null);

// ===================== Tablero configurable (columnas + campos dinamicos) =====================

/// <summary>Columna/estado configurable del tablero PQRS. Port de Tareas.</summary>
public record PqrsdEstadoDto(
    Guid Id, string Nombre, string? Color, int Orden,
    bool EsTerminal, bool EsBase, bool Activo, EstadoPqrsd? SemanticaLegal);

public record CrearEstadoPqrsdRequest(string Nombre, string? Color);
public record ActualizarEstadoPqrsdRequest(string Nombre, string? Color, int Orden, bool Activo = true);
public record MoverExpedienteEstadoRequest(Guid EstadoId);

/// <summary>Campo personalizado del tablero PQRS. Port de TableroCampo.</summary>
public record PqrsdCampoDto(
    Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones,
    bool MostrarEnFiltro, int Columna, string? Descripcion, bool Requerido,
    string? ValorPorDefecto, bool PermiteVarios, string? CamposSuma, bool Activo,
    bool MostrarEnPublico = false);

public record GuardarCampoPqrsdRequest(
    string Label, TipoCampoTablero Tipo, string? Opciones, bool MostrarEnFiltro,
    int Columna, string? Descripcion, bool Requerido, string? ValorPorDefecto,
    bool PermiteVarios, string? CamposSuma);

public record PqrsdCampoValorDto(Guid CampoId, string? Valor);

/// <summary>Payload para archivar/restaurar un expediente (clic tipo checkbox).</summary>
public record ArchivarExpedienteRequest(bool Archivar);

// ===================== Tipos configurables =====================

/// <summary>Tipo de PQRS configurable por copropiedad (catalogo editable).</summary>
public record PqrsdTipoDto(
    Guid Id, string Nombre, int DiasHabiles, int DiasInconformidad,
    NivelUrgenciaPqrsd NivelUrgencia, TipoPqrsd Legal, bool EsBase, bool Activo, int Orden, string? Color = null);

/// <summary>Activo: null = no cambia (PUT es MERGE); true reactiva un tipo desactivado.</summary>
public record GuardarTipoPqrsdRequest(
    string Nombre, int DiasHabiles, int DiasInconformidad, NivelUrgenciaPqrsd NivelUrgencia, TipoPqrsd Legal,
    string? Color = null, bool? Activo = null);

// ===================== Formulario publico (radicacion externa, sin login) =====================

/// <summary>Config publica del formulario de radicacion: solo branding + catalogos, sin datos sensibles.</summary>
public record PqrsdPublicoConfigDto(
    string CopropiedadNombre,
    string? LogoUrl,
    IReadOnlyList<PqrsdTipoPublicoDto> Tipos,
    IReadOnlyList<PqrsdCategoriaPublicaDto> Categorias,
    bool MostrarTorre = true,
    bool MostrarCorreo = true,
    bool MostrarTelefono = true,
    string? EncabezadoTexto = null,
    string? PieTexto = null,
    IReadOnlyList<PqrsdCampoPublicoDto>? Campos = null,
    IReadOnlyList<string>? OrdenCamposFijos = null);

/// <summary>Campo dinamico que se pide en el formulario publico (subconjunto de PqrsdCampo, sin datos internos).</summary>
public record PqrsdCampoPublicoDto(Guid Id, string Label, TipoCampoTablero Tipo, string? Opciones, bool Requerido, string? Descripcion);

/// <summary>Config editable (admin) del formulario publico: campos opcionales + textos de encabezado/pie.</summary>
public record PqrsdFormularioPublicoConfigDto(
    bool MostrarTorre, bool MostrarCorreo, bool MostrarTelefono,
    string? EncabezadoTexto = null, string? PieTexto = null,
    /// <summary>Orden del formulario: claves de campos fijos y "c:&lt;guid&gt;" de campos propios intercalados.</summary>
    IReadOnlyList<string>? OrdenCamposFijos = null,
    /// <summary>Campos fijos ocultos guardados en el JSON (apellidos, tipoDoc).</summary>
    IReadOnlyList<string>? CamposOcultos = null);

/// <summary>PermiteReserva: el tipo tiene conducta legal de Denuncia (RN-02: reserva de identidad).</summary>
public record PqrsdTipoPublicoDto(Guid Id, string Nombre, int DiasHabiles, bool PermiteReserva = false);
public record PqrsdCategoriaPublicaDto(Guid Id, string Nombre);

/// <summary>
/// Radicacion desde el formulario publico (sin login). El radicador se resuelve/crea por documento;
/// la unidad se escribe EXACTA (no hay busqueda que exponga el directorio). RN seguridad: solo registra.
/// </summary>
public record RadicarPublicoRequest(
    Guid TipoId,
    Guid CategoriaId,
    string UnidadTexto,
    string? TorreTexto,
    TipoDocumento TipoDocumento,
    string Documento,
    string Nombres,
    string Apellidos,
    string? Email,
    string? Telefono,
    string Descripcion,
    bool AceptaTratamiento,
    /// <summary>Honeypot anti-bot: los humanos nunca lo llenan (va oculto). Si trae valor, se descarta.</summary>
    string? Website = null,
    /// <summary>Valores de los campos dinamicos que se muestran en el formulario publico (campoId -> valor).</summary>
    IReadOnlyDictionary<Guid, string?>? CamposDinamicos = null,
    /// <summary>Reserva de identidad del denunciante (solo tipos con conducta Denuncia; en otros se ignora).</summary>
    bool IdentidadReservada = false);

public record RadicarPublicoResultDto(string NumeroRadicado);

// ===================== Seguimiento publico (link compartido con el radicador) =====================

/// <summary>Adjunto compartido tal como lo ve el radicador en el link publico de seguimiento.</summary>
public record PqrsdSeguimientoAdjuntoDto(Guid Id, string NombreArchivo, string TipoMime, long TamanioBytes, string Url, DateTimeOffset CreatedAt);

/// <summary>Respuesta enviada al radicador, visible en el link publico (con su radicado propio).</summary>
public record PqrsdSeguimientoRespuestaDto(string? NumeroRadicado, string? Asunto, string CuerpoHtml, DateTimeOffset EnviadaAt);

/// <summary>
/// Vista publica del seguimiento de un expediente para el radicador (sin login), resuelta por token.
/// Solo expone datos que el radicador ya conoce + la(s) respuesta(s) + los adjuntos marcados como compartidos.
/// </summary>
public record PqrsdSeguimientoPublicoDto(
    string CopropiedadNombre,
    string? LogoUrl,
    string NumeroRadicado,
    string TipoNombre,
    string CategoriaNombre,
    string EstadoNombre,
    DateTimeOffset RadicadoAt,
    string? RespuestaAdmin,
    DateTimeOffset? RespuestaAdminAt,
    IReadOnlyList<PqrsdSeguimientoAdjuntoDto> Adjuntos,
    string? Descripcion = null,
    IReadOnlyList<PqrsdSeguimientoRespuestaDto>? Respuestas = null,
    /// <summary>Fecha limite para responder. Null si ya se respondio o se cerro.</summary>
    DateOnly? FechaLimite = null,
    /// <summary>El solicitante puede enviar documentos desde su link (caso abierto).</summary>
    bool PuedeSubir = false);

/// <summary>Enviar por correo el link de seguimiento al solicitante.</summary>
public record EnviarSeguimientoRequest(string? BaseUrl);

/// <summary>Resultado de generar/obtener el link publico de seguimiento (token por-expediente).</summary>
public record PqrsdShareLinkDto(Guid Token);

// ===================== Respuestas tipo correo (borradores con editor enriquecido) =====================

/// <summary>Respuesta (borrador) a un expediente: cuerpo HTML + autor/fecha + sus adjuntos.</summary>
public record PqrsdRespuestaDto(
    Guid Id,
    string? Asunto,
    string CuerpoHtml,
    string? AutorNombre,
    DateTimeOffset CreatedAt,
    bool Enviada,
    DateTimeOffset? EnviadaAt,
    IReadOnlyList<PqrsdAdjuntoDto> Adjuntos,
    bool Archivada = false,
    DateTimeOffset? ArchivadaAt = null,
    int Versiones = 1,
    IReadOnlyList<DestinatarioRespuestaDto>? Destinatarios = null,
    string? NumeroRadicado = null);

/// <summary>Destinatario (tarjeta de contacto) de una respuesta: tercero del directorio (PersonaId) o
/// contacto suelto. Un mismo contacto puede enviarse por AMBOS canales: EnviarCorreo usa Email,
/// EnviarWhatsApp usa Telefono.</summary>
public record DestinatarioRespuestaDto(Guid? PersonaId, string? Nombre, string Email,
    string? Telefono = null, bool EnviarCorreo = true, bool EnviarWhatsApp = false);

/// <summary>Configuracion de consecutivos de radicado (expediente y respuesta) por copropiedad.</summary>
public record PqrsdConsecutivoConfigDto(
    string ExpedientePrefijo, bool ExpedienteIncluirAnio, int ExpedientePadding,
    bool ExpedienteReinicioAnual, int ExpedienteProximo,
    string RespuestaPrefijo, bool RespuestaIncluirAnio, int RespuestaPadding,
    bool RespuestaReinicioAnual, int RespuestaProximo);

/// <summary>Config del envio de respuestas por WhatsApp (plantilla aprobada de Meta + linea).</summary>
public record PqrsdWhatsAppConfigDto(string? PlantillaNombre, string PlantillaIdioma, Guid? LineaId);

/// <summary>Una version historica del documento de respuesta.</summary>
public record PqrsdRespuestaVersionDto(
    int Numero,
    string? Asunto,
    string CuerpoHtml,
    string? AutorNombre,
    DateTimeOffset CreatedAt);

/// <summary>Crea una respuesta borrador (aun sin enviar) con el contenido del editor.</summary>
public record CrearRespuestaBorradorRequest(string? Asunto, string CuerpoHtml,
    IReadOnlyList<DestinatarioRespuestaDto>? Destinatarios = null);

/// <summary>Archiva (true) o desarchiva (false) una respuesta.</summary>
public record ArchivarRespuestaRequest(bool Archivar);

// ===================== Requests =====================

public record RadicarPqrsdRequest(
    TipoPqrsd Tipo,
    Guid CategoriaId,
    string Descripcion,
    bool IdentidadReservada,
    IReadOnlyList<AdjuntoInicialDto>? Adjuntos,
    /// <summary>Unidad privada con la que se relaciona el PQR (opcional).</summary>
    Guid? UnidadPrivadaId = null,
    /// <summary>Persona del directorio como radicador (admin radicando en nombre de otro). Null = usuario actual.</summary>
    Guid? RadicadorPersonaId = null,
    IReadOnlyList<PqrsdCampoValorDto>? Campos = null,
    /// <summary>Tipo configurable elegido. Si viene, define el nombre + plazo (y su Legal fija el enum Tipo).</summary>
    Guid? TipoId = null,
    // ----- Datos de recepcion (bitacora legal), todos opcionales -----
    MedioRecepcionPqrsd? MedioRecepcion = null,
    string? Seccional = null,
    string? Administrador = null,
    /// <summary>Fecha real de recibido; si viene, el plazo legal se calcula desde aqui.</summary>
    DateOnly? FechaRecibido = null,
    /// <summary>PQRSD por correo (Ola P2): el acuse lo envia el buzon de la copropiedad en el hilo del correo, asi que
    /// la plataforma no manda su confirmacion (si el buzon falla se pide aparte con EnviarConfirmacionRadicadoAsync).</summary>
    bool OmitirConfirmacionRadicador = false);

/// <summary>Actualiza datos editables del expediente desde el modal de detalle (unidad, radicador, campos dinamicos).</summary>
public record ActualizarExpedienteRequest(
    Guid? UnidadPrivadaId,
    Guid? RadicadorPersonaId,
    string? Descripcion,
    IReadOnlyList<PqrsdCampoValorDto>? Campos,
    Guid? AsignadoPersonaId = null,
    int? Progreso = null,
    // ----- Datos de recepcion (bitacora legal). Editables desde el modal de gestion. -----
    // Se usa un flag por campo para poder distinguir "no tocar" de "limpiar".
    bool ActualizarRecepcion = false,
    MedioRecepcionPqrsd? MedioRecepcion = null,
    string? Seccional = null,
    string? Administrador = null,
    DateOnly? FechaRecibido = null,
    // Corregir un caso mal radicado (null = no tocar). Cambiar el tipo recalcula el plazo.
    Guid? TipoId = null,
    Guid? CategoriaId = null);

public record ReportarActividadPqrsdRequest(string Texto);

public record AdjuntoInicialDto(string NombreArchivo, string TipoMime, long TamanioBytes, string UrlStorage);

public record TomarExpedienteRequest(string? Nota);

public record ResponderExpedienteRequest(string Texto, bool Correo = false, bool Celular = false);

public record ManifestarInconformidadRequest(string Texto);

public record CerrarDefinitivoRequest(string RespuestaDefinitiva, Guid? MotivoCierreId = null);

/// <summary>Contexto humano del expediente: personas asociadas a la unidad del radicador.</summary>
public record PqrsdContextoPersonaDto(
    Guid PersonaId, string Nombre, string Documento,
    string? Email, string? Telefono, string Rol, bool EsRadicador);

public record PqrsdContextoUnidadDto(
    Guid? UnidadId, string? UnidadNumero, int? Piso,
    string? Tipo, decimal? CoeficientePropiedad);

public record PqrsdContextoDto(
    PqrsdContextoUnidadDto Unidad,
    IReadOnlyList<PqrsdContextoPersonaDto> Personas);

public record AsignarUnidadPqrsdRequest(Guid? UnidadId);

public record AgregarAdjuntoPqrsdRequest(
    string NombreArchivo, string TipoMime, long TamanioBytes, string UrlStorage);

public record ActivarTutelaRequest(string Justificacion);

/// <summary>Prorroga (ampliacion de plazo, Ley 1755): dias habiles a sumar + motivo obligatorio (queda en la traza).</summary>
public record AmpliarPlazoRequest(int Dias, string Motivo);

public record EscalarAComiteRequest(
    DateTimeOffset? FechaPropuestaSesion,
    ModalidadComite Modalidad,
    string? EnlaceReunion,
    IReadOnlyList<Guid> PersonaIds);

public record RegistrarSesionComiteRequest(
    DateTimeOffset FechaSesion,
    string? Acta,
    ResultadoComite Resultado);
