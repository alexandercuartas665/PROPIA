using Propia.Domain.Enums;

namespace Propia.Application.Tareas;

public record EstadoTareaDto(Guid Id, string Nombre, string? Color, int Orden, bool EsTerminal, bool EsBase, bool Activo);

// Fase 2: prioridad configurable por tablero (lista editable). Color = acento del pill.
// BaseValor: enum PrioridadTarea de origen de una prioridad de fabrica (null en las personalizadas). La UI
// lo usa para elegir el default de creacion (la opcion equivalente a Normal) sin depender del nombre.
public record PrioridadTareaDto(Guid Id, string Nombre, string? Color, int Orden, bool EsBase, bool Activo, int? BaseValor = null);
public record CrearPrioridadRequest(string Nombre, string? Color, int Orden, Guid? TableroId = null);
public record ActualizarPrioridadRequest(string Nombre, string? Color, int Orden, bool Activo);

/// <summary>Resultado de invitar al tablero un usuario del sistema por correo exacto.</summary>
public record AgregarPorCorreoResultado(bool Ok, string? Error, string? Nombre, bool YaEstaba);
public record EtiquetaTareaDto(Guid Id, string Nombre, string? Color, bool Activo, int CantidadTareas, Guid? TableroId = null);

public record TareaListaDto(
    Guid Id,
    string NumeroTarea,
    string Titulo,
    PrioridadTarea Prioridad,
    Guid EstadoId,
    string EstadoNombre,
    string? EstadoColor,
    bool EstadoEsTerminal,
    Guid? AsignadoPersonaId,
    string? AsignadoNombre,
    DateOnly? FechaVencimiento,
    bool Vencida,
    Guid? PadreId,
    int CantidadSubtareas,
    int CantidadComentarios,
    IReadOnlyList<EtiquetaTareaDto> Etiquetas,
    int Progreso = 0,
    string? Color = null,
    bool EsProyecto = false,
    decimal? Valor = null,
    DateOnly? FechaInicio = null,
    IReadOnlyList<TareaCampoValorDto>? CamposValores = null,
    IReadOnlyList<ResponsableMiniDto>? Responsables = null,
    string? Descripcion = null,
    string? OrigenTipo = null,
    string? OrigenReferencia = null,
    DateTimeOffset? EstadoDesde = null,
    // ----- Cierre (para la bandeja "Cerrados") -----
    string? MotivoCierre = null,
    DateTimeOffset? CerradaAt = null,
    // ----- Tablero compartido: copropiedad duena de la tarea (solo el board virtual los llena) -----
    Guid? TenantId = null,
    string? TenantNombre = null,
    // ----- Origen: modulo que emitio la tarea (PQRSD/Contratos/Seguros/Mantenimiento) o null = Propia.
    // Inmutable; alimenta la columna "Origen" del tablero General. -----
    string? ModuloOrigenCodigo = null,
    // ----- Fase 2: prioridad configurable del tablero (la opcion elegida). Prioridad (enum) se conserva
    // como respaldo; la UI usa estos campos para el pill/orden/filtro/agrupacion. -----
    Guid? PrioridadId = null,
    string? PrioridadNombre = null,
    string? PrioridadColor = null,
    int? PrioridadOrden = null,
    // Registro del modulo que emitio la tarea (PQRSD: el numero del caso, ej. "PQRSD-2026-0144"). Solo lectura.
    string? ModuloOrigenTexto = null);

// Responsable de una tarea (asignado principal + colaboradores) con foto para la vista tabla.
public record ResponsableMiniDto(Guid PersonaId, string Nombre, string? FotoUrl);

// Edicion inline de UN campo de la tarea (vista tabla tipo Excel). Campo indica cual.
// TextoAux se usa para campos con dos valores (ej. "origen": Texto=tipo, TextoAux=referencia).
public record InlineUpdateTareaRequest(string Campo, string? Texto, decimal? Numero, DateOnly? Fecha, IReadOnlyList<Guid>? Guids, string? TextoAux = null);

// Set del valor de UN campo personalizado (TableroCampo) de la tarea.
public record SetCampoValorRequest(string? Valor);

public record TareaDetalleDto(
    Guid Id,
    string NumeroTarea,
    string Titulo,
    string? Descripcion,
    PrioridadTarea Prioridad,
    EstadoTareaDto Estado,
    Guid? AsignadoPersonaId,
    string? AsignadoNombre,
    DateOnly? FechaInicio,
    DateOnly? FechaVencimiento,
    DateTimeOffset? FechaCompletada,
    Guid? PadreId,
    string? PadreTitulo,
    OrigenTarea Origen,
    string? ModuloOrigenCodigo,
    Guid? ModuloOrigenEntidadId,
    DateTimeOffset CreatedAt,
    Guid? CreadoPorUsuarioId,
    IReadOnlyList<EtiquetaTareaDto> Etiquetas,
    IReadOnlyList<TareaListaDto> Subtareas,
    IReadOnlyList<TareaComentarioDto> Comentarios,
    IReadOnlyList<TareaHistorialDto> Historial,
    IReadOnlyList<TareaColaboradorDto> Colaboradores,
    // ----- Campos de la tarjeta rica (2.10) -----
    string? Color = null,
    bool EsProyecto = false,
    decimal? Valor = null,
    int Progreso = 0,
    TimeOnly? HoraInicio = null,
    TimeOnly? HoraFin = null,
    string? OrigenTipo = null,
    string? OrigenReferencia = null,
    Guid? TableroId = null,
    IReadOnlyList<TareaAdjuntoDto>? Adjuntos = null,
    IReadOnlyList<SubtareaCheckDto>? Checklist = null,
    IReadOnlyList<TareaCampoValorDto>? CamposValores = null,
    // ----- Traza de copias (copia independiente, NO subtarea) -----
    Guid? CopiadaDeTareaId = null,
    string? CopiadaDeNumero = null,
    string? CopiadaDeTitulo = null,
    IReadOnlyList<TareaListaDto>? Copias = null,
    Guid? SolicitantePersonaId = null,
    string? SolicitanteNombre = null,
    // Fase 2: prioridad configurable del tablero (la opcion elegida).
    Guid? PrioridadId = null,
    string? PrioridadNombre = null,
    string? PrioridadColor = null,
    int? PrioridadOrden = null,
    string? ModuloOrigenTexto = null);

/// <summary>Opciones para copiar una tarea (mini-modal). La copia es independiente, no subtarea.</summary>
public record CopiarTareaRequest(
    string? Titulo = null,
    Guid? EstadoId = null,
    int Cantidad = 1,
    bool ConservarResponsables = true,
    bool ConservarEtiquetas = true,
    bool ConservarRelacion = true,
    bool ConservarCampos = true);

public record TareaComentarioDto(Guid Id, Guid AutorUsuarioId, string Texto, DateTimeOffset CreatedAt, string? AutorNombre = null);
public record TareaHistorialDto(TipoEventoTarea TipoEvento, string Descripcion, Guid RealizadoPorUsuarioId, DateTimeOffset OcurridoAt);
public record TareaColaboradorDto(Guid Id, Guid PersonaId, string Nombre);

// ----- Adjuntos y checklist de la tarjeta -----
public record TareaAdjuntoDto(Guid Id, string Nombre, string Url, string? SubidoPorNombre = null, DateTimeOffset? SubidoAt = null, Guid? SubidoPorUsuarioId = null, string? Texto = null);
public record SubtareaCheckDto(Guid Id, string Titulo, bool Hecho, int Orden);
public record SubtareaCheckItem(string Titulo, bool Hecho);

public record CrearTareaRequest(
    string Titulo,
    string? Descripcion,
    PrioridadTarea Prioridad,
    Guid? EstadoId,
    Guid? AsignadoPersonaId,
    DateOnly? FechaInicio,
    DateOnly? FechaVencimiento,
    Guid? PadreId,
    IReadOnlyList<Guid>? EtiquetaIds,
    Guid? TableroId = null,
    string? Color = null,
    bool EsProyecto = false,
    decimal? Valor = null,
    TimeOnly? HoraInicio = null,
    TimeOnly? HoraFin = null,
    string? OrigenTipo = null,
    string? OrigenReferencia = null,
    IReadOnlyList<Guid>? ResponsablePersonaIds = null,
    IReadOnlyList<SubtareaCheckItem>? Checklist = null,
    IReadOnlyList<TareaCampoValorDto>? CamposValores = null,
    Guid? SolicitantePersonaId = null,
    Guid? OrigenEntidadId = null,
    // Vinculo de modulo (ej. tarea creada DESDE un PQRSD): cuando vienen, la tarea nace vinculada
    // (Origen = ModuloExterno) y se lista con el filtro por origen del board.
    string? ModuloOrigenCodigo = null,
    Guid? ModuloOrigenEntidadId = null,
    // Fase 2: opcion de prioridad del tablero. Si viene, manda sobre el enum Prioridad; si no, se resuelve
    // el enum a la prioridad base del tablero destino.
    Guid? PrioridadId = null);

public record ActualizarTareaRequest(
    string Titulo,
    string? Descripcion,
    PrioridadTarea Prioridad,
    Guid? AsignadoPersonaId,
    DateOnly? FechaInicio,
    DateOnly? FechaVencimiento,
    Guid? EstadoId = null,
    string? Color = null,
    bool EsProyecto = false,
    decimal? Valor = null,
    int? Progreso = null,
    TimeOnly? HoraInicio = null,
    TimeOnly? HoraFin = null,
    string? OrigenTipo = null,
    string? OrigenReferencia = null,
    IReadOnlyList<Guid>? ResponsablePersonaIds = null,
    IReadOnlyList<SubtareaCheckItem>? Checklist = null,
    IReadOnlyList<TareaCampoValorDto>? CamposValores = null,
    Guid? SolicitantePersonaId = null,
    Guid? OrigenEntidadId = null,
    // Fase 2: opcion de prioridad del tablero (si viene, manda sobre el enum).
    Guid? PrioridadId = null);

public record CambiarEstadoRequest(Guid EstadoId, string? MotivoCancelacion, Guid? MotivoCierreId = null);

/// <summary>Lo que el usuario actual puede hacer en el modulo Tareas. La UI lo consulta para no
/// ofrecer acciones que el backend va a rechazar con 403 (configurar el tablero exige Aprobar).</summary>
public record PermisosTareasDto(bool Ver, bool Crear, bool Editar, bool Eliminar, bool Aprobar);
public record CrearComentarioRequest(string Texto);
public record AsignarEtiquetaRequest(Guid EtiquetaId);
public record AgregarColaboradorRequest(Guid PersonaId);

public record CrearEstadoRequest(string Nombre, string? Color, int Orden, Guid? TableroId = null);
public record ActualizarEstadoRequest(string Nombre, string? Color, int Orden, bool Activo);
public record SetEstadoTerminalRequest(bool EsTerminal);

public record CrearEtiquetaRequest(string Nombre, string? Color, Guid? TableroId = null);
public record ActualizarEtiquetaRequest(string Nombre, string? Color, bool Activo);

public record ResumenTareasDto(
    int Total,
    int Pendientes,
    int EnProgreso,
    int Vencidas,
    int CompletadasUltimoMes,
    IReadOnlyList<(string Estado, int Cantidad)> PorEstado,
    IReadOnlyList<(string Prioridad, int Cantidad)> PorPrioridad,
    // KPIs del tablero (prototipo v2): tareas activas (no terminales), que vencen hoy,
    // total completadas y porcentaje de avance global.
    int Activas = 0,
    int VencenHoy = 0,
    int Completadas = 0,
    int AvancePct = 0);

// ===========================================================================
// Dependencias entre tareas (Fase 2)
// ===========================================================================

public record TareaDependenciaDto(
    Guid Id,
    Guid TareaId,
    Guid DependeDeTareaId,
    string DependeDeTareaNumero,
    string DependeDeTareaTitulo,
    string DependeDeTareaEstadoNombre,
    bool DependeDeTareaEsTerminal,
    TipoDependenciaTarea Tipo,
    DateTimeOffset CreadoAt);

public record AgregarDependenciaRequest(
    Guid DependeDeTareaId,
    TipoDependenciaTarea Tipo = TipoDependenciaTarea.Bloqueante);

// ===========================================================================
// Bulk actions (Fase 2)
// ===========================================================================

public record BulkCambiarEstadoRequest(
    IReadOnlyList<Guid> TareaIds,
    Guid NuevoEstadoId,
    string? Nota = null,
    // T-04: cerrar en lote pide motivo igual que cerrar de a una. Va al final para no romper a
    // quien ya construya el request por posicion.
    Guid? MotivoCierreId = null);

public record BulkCambiarPrioridadRequest(
    IReadOnlyList<Guid> TareaIds,
    PrioridadTarea Prioridad,
    // Fase 3: opcion de prioridad del tablero. Si viene, manda sobre el enum; si no, se resuelve el enum
    // a la opcion base del tablero de cada tarea.
    Guid? PrioridadId = null);

public record BulkAsignarPersonaRequest(
    IReadOnlyList<Guid> TareaIds,
    Guid? AsignadoPersonaId);

public record BulkResultDto(
    int Solicitados,
    int Aplicados,
    int Omitidos,
    IReadOnlyList<string> Errores);

// ----- Tableros de trabajo (2.10) -----
public record TableroUsuarioDto(Guid PersonaId, string Nombre, string Iniciales);
public record TableroCampoDto(
    Guid Id, string Label, int Orden,
    TipoCampoTablero Tipo = TipoCampoTablero.Texto,
    string? Opciones = null,
    bool MostrarEnFiltro = false,
    int Columna = 1,
    string? Descripcion = null,
    bool Requerido = false,
    string? ValorPorDefecto = null,
    bool PermiteVarios = false,
    string? CamposSuma = null,
    bool Activo = true);

/// <summary>Valor de un campo personalizado para una tarjeta (campoId -> valor).</summary>
public record TareaCampoValorDto(Guid CampoId, string? Valor);
public record TableroDto(
    Guid Id, string Nombre, string? Descripcion, string Color, int Orden,
    int NCards, IReadOnlyList<TableroUsuarioDto> Usuarios,
    IReadOnlyList<TableroCampoDto>? Campos = null,
    bool EsGeneral = false);
public record GuardarTableroRequest(
    string Nombre, string? Descripcion, string Color, IReadOnlyList<Guid> UsuarioPersonaIds);
public record GuardarCampoRequest(
    string Label,
    TipoCampoTablero Tipo = TipoCampoTablero.Texto,
    string? Opciones = null,
    bool MostrarEnFiltro = false,
    int Columna = 1,
    string? Descripcion = null,
    bool Requerido = false,
    string? ValorPorDefecto = null,
    bool PermiteVarios = false,
    string? CamposSuma = null);

// Adopcion Selector de Campos (opcion A, hibrido). Un dueno por atributo, ambos con MERGE:
// - El gestor compartido edita SOLO la presentacion (Label/Tipo/Opciones/Orden) via PUT tableros/{id}/campos/{campoId}.
//   Mismos nombres de campo que ActualizarCampoDefinicionRequest del componente (bind por JSON).
// - El editor retenido del tablero edita SOLO los flags avanzados via PUT tableros/{id}/campos/{campoId}/avanzado.
// Ninguno pisa lo del otro (ActualizarCampoAsync no toca flags; ActualizarCampoAvanzadoAsync no toca presentacion).
// Descripcion: la manda el modal compartido CrearCampoModal al editar. MERGE: null = no se toca (el editor
// retenido no la envia por aqui; la guarda por /avanzado).
public record ActualizarCampoDefRequest(string Label, TipoCampoTablero Tipo, string? Opciones, int Orden, string? Descripcion = null);
public record ActualizarCampoAvanzadoRequest(
    bool MostrarEnFiltro, int Columna, string? Descripcion,
    bool Requerido, string? ValorPorDefecto, bool PermiteVarios, string? CamposSuma);

/// <summary>Vista completa de un tablero: el tablero + sus columnas/estados + sus tarjetas.</summary>
public record TableroBoardDto(
    TableroDto Tablero,
    IReadOnlyList<EstadoTareaDto> Estados,
    IReadOnlyList<TareaListaDto> Tareas,
    IReadOnlyList<PrioridadTareaDto> Prioridades);

public record ActualizarProgresoRequest(int Progreso);
