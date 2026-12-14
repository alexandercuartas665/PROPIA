using Propia.Domain.Enums;
using Propia.Application.MiCopropiedad;   // reusa el contrato de config de columnas (Unidad*CampoConfig*)

namespace Propia.Application.Tareas;

/// <summary>Servicio del modulo 2.10 Tareas y Proyectos (spec v1.0 - MVP).</summary>
public interface ITareasService
{
    // Estados (catalogo de la copropiedad)
    /// <summary>Estados de tarea. Con tableroId, solo los de ese tablero (cada tablero tiene su copia de
    /// Pendiente/En progreso/...; sin filtro salen repetidos).</summary>
    Task<IReadOnlyList<EstadoTareaDto>> ListarEstadosAsync(CancellationToken ct, Guid? tableroId = null);
    Task<EstadoTareaDto> CrearEstadoAsync(CrearEstadoRequest req, CancellationToken ct);
    Task<bool> ActualizarEstadoAsync(Guid id, ActualizarEstadoRequest req, CancellationToken ct);
    Task<bool> SetEstadoTerminalAsync(Guid id, bool esTerminal, CancellationToken ct);
    Task<bool> EliminarEstadoAsync(Guid id, CancellationToken ct);

    // Tableros: asegura (get-or-create) el tablero GENERAL de la copropiedad, ya sembrado con estados y
    // prioridades de fabrica. Lo usan los modulos que generan tareas (Mantenimiento) para no crear tareas
    // sin tablero ni poder resolver su prioridad.
    Task<Guid> AsegurarTableroGeneralAsync(CancellationToken ct);

    // Prioridades (Fase 2: lista configurable por tablero)
    Task<IReadOnlyList<PrioridadTareaDto>> ListarPrioridadesAsync(Guid? tableroId, CancellationToken ct);
    Task<PrioridadTareaDto> CrearPrioridadAsync(CrearPrioridadRequest req, CancellationToken ct);
    Task<bool> ActualizarPrioridadAsync(Guid id, ActualizarPrioridadRequest req, CancellationToken ct);
    Task<bool> EliminarPrioridadAsync(Guid id, CancellationToken ct);

    // Etiquetas
    Task<IReadOnlyList<EtiquetaTareaDto>> ListarEtiquetasAsync(Guid? tableroId, CancellationToken ct);
    Task<EtiquetaTareaDto> CrearEtiquetaAsync(CrearEtiquetaRequest req, CancellationToken ct);
    Task<bool> ActualizarEtiquetaAsync(Guid id, ActualizarEtiquetaRequest req, CancellationToken ct);
    Task<bool> EliminarEtiquetaAsync(Guid id, CancellationToken ct);

    // Tareas
    Task<IReadOnlyList<TareaListaDto>> ListarTareasAsync(Guid? estadoId, PrioridadTarea? prioridad, Guid? asignadoPersonaId, Guid? padreId, bool? soloRaiz, string? query, CancellationToken ct, Guid? tableroId = null, bool verCerradas = false, string? origenCodigo = null, Guid? origenEntidadId = null);
    Task<TareaDetalleDto?> GetTareaAsync(Guid id, CancellationToken ct);
    Task<TareaDetalleDto> CrearTareaAsync(CrearTareaRequest req, CancellationToken ct);
    Task<bool> ActualizarTareaAsync(Guid id, ActualizarTareaRequest req, CancellationToken ct);
    /// <summary>Edicion inline de un solo campo (vista tabla tipo Excel), preservando el resto.</summary>
    Task<bool> ActualizarCampoInlineAsync(Guid id, InlineUpdateTareaRequest req, CancellationToken ct);
    /// <summary>Set del valor de un campo personalizado (TableroCampo) de la tarea.</summary>
    Task<bool> SetCampoValorAsync(Guid tareaId, Guid campoId, string? valor, CancellationToken ct);
    /// <summary>Duplica la tarea como una NUEVA (mismos datos + "(copia)"), sin subtareas hijas.</summary>
    Task<TareaListaDto?> DuplicarTareaAsync(Guid id, CancellationToken ct);
    /// <summary>Copia una tarea N veces con opciones (titulo, etapa, que conservar). Cada copia
    /// es INDEPENDIENTE y queda enlazada al original via CopiaDeTareaId (traza). Devuelve las copias.</summary>
    Task<IReadOnlyList<TareaListaDto>> CopiarTareaAsync(Guid id, CopiarTareaRequest req, CancellationToken ct);
    Task<bool> CambiarEstadoAsync(Guid id, CambiarEstadoRequest req, CancellationToken ct);
    /// <summary>Soft-delete de una tarjeta y sus tareas hijas.</summary>
    Task<bool> EliminarTareaAsync(Guid id, CancellationToken ct);

    // Adjuntos de la tarjeta
    Task<TareaAdjuntoDto?> AgregarAdjuntoAsync(Guid tareaId, string nombre, string url, string? texto, CancellationToken ct);
    Task<bool> EliminarAdjuntoAsync(Guid tareaId, Guid adjuntoId, CancellationToken ct);

    // Comentarios + Etiquetas + Colaboradores
    Task<TareaComentarioDto> AgregarComentarioAsync(Guid tareaId, CrearComentarioRequest req, CancellationToken ct);
    Task<bool> AsignarEtiquetaAsync(Guid tareaId, AsignarEtiquetaRequest req, CancellationToken ct);
    Task<bool> RemoverEtiquetaAsync(Guid tareaId, Guid etiquetaId, CancellationToken ct);
    Task<TareaColaboradorDto> AgregarColaboradorAsync(Guid tareaId, AgregarColaboradorRequest req, CancellationToken ct);
    Task<bool> RemoverColaboradorAsync(Guid tareaId, Guid colaboradorId, CancellationToken ct);

    // Dependencias (Fase 2)
    Task<TareaDependenciaDto> AgregarDependenciaAsync(Guid tareaId, AgregarDependenciaRequest req, CancellationToken ct);
    Task<bool> RemoverDependenciaAsync(Guid tareaId, Guid dependenciaId, CancellationToken ct);
    Task<IReadOnlyList<TareaDependenciaDto>> ListarDependenciasAsync(Guid tareaId, CancellationToken ct);

    // Bulk actions (Fase 2): aplicar en lote a N tareas
    Task<BulkResultDto> BulkCambiarEstadoAsync(BulkCambiarEstadoRequest req, CancellationToken ct);
    Task<BulkResultDto> BulkCambiarPrioridadAsync(BulkCambiarPrioridadRequest req, CancellationToken ct);
    Task<BulkResultDto> BulkAsignarPersonaAsync(BulkAsignarPersonaRequest req, CancellationToken ct);

    // Indicadores
    Task<ResumenTareasDto> GetResumenAsync(CancellationToken ct);

    // Tableros de trabajo (2.10)
    Task<IReadOnlyList<TableroDto>> ListarTablerosAsync(CancellationToken ct);
    Task<TableroDto?> GetTableroAsync(Guid id, CancellationToken ct);
    Task<TableroDto> CrearTableroAsync(GuardarTableroRequest req, CancellationToken ct);
    Task<bool> ActualizarTableroAsync(Guid id, GuardarTableroRequest req, CancellationToken ct);
    Task<bool> EliminarTableroAsync(Guid id, CancellationToken ct);
    Task<bool> AgregarUsuarioTableroAsync(Guid tableroId, Guid personaId, CancellationToken ct);
    Task<bool> QuitarUsuarioTableroAsync(Guid tableroId, Guid personaId, CancellationToken ct);

    /// <summary>Agrega al tablero un USUARIO DEL SISTEMA (cuenta con login) buscado por su correo
    /// EXACTO, aunque sea de otra copropiedad/cliente (Persona/usuarios son globales). El tablero le
    /// queda compartido de inmediato (aparece en get_tableros_invitado en su tenant). No expone el
    /// directorio de otros clientes: hay que conocer el correo exacto.</summary>
    Task<AgregarPorCorreoResultado> AgregarUsuarioTableroPorCorreoAsync(Guid tableroId, string email, CancellationToken ct);

    /// <summary>Vista completa de un tablero (tablero + estados + tarjetas).</summary>
    Task<TableroBoardDto?> GetTableroBoardAsync(Guid tableroId, CancellationToken ct, bool verCerradas = false,
        string? origenCodigo = null, Guid? origenEntidadId = null);
    Task<bool> ActualizarProgresoAsync(Guid tareaId, int progreso, CancellationToken ct);

    // Campos personalizados del tablero (tipados)
    Task<TableroCampoDto> AgregarCampoAsync(Guid tableroId, GuardarCampoRequest req, CancellationToken ct);
    /// <summary>Adopcion Selector de Campos (hibrido): MERGE de la presentacion (Label/Tipo/Opciones/Orden)
    /// que edita el gestor compartido. NO toca los flags avanzados (Requerido/ValorPorDefecto/etc.).</summary>
    Task<bool> ActualizarCampoAsync(Guid tableroId, Guid campoId, ActualizarCampoDefRequest req, CancellationToken ct);
    /// <summary>MERGE de los flags avanzados (Requerido/ValorPorDefecto/PermiteVarios/MostrarEnFiltro/Columna/
    /// Descripcion/CamposSuma) que edita el editor retenido del tablero. NO toca Label/Tipo/Opciones/Orden.</summary>
    Task<bool> ActualizarCampoAvanzadoAsync(Guid tableroId, Guid campoId, ActualizarCampoAvanzadoRequest req, CancellationToken ct);
    Task<bool> EliminarCampoAsync(Guid tableroId, Guid campoId, CancellationToken ct);
    Task<bool> ReordenarCampoAsync(Guid tableroId, Guid campoId, int direccion, CancellationToken ct);
    /// <summary>Archiva (activo=false) o restaura (activo=true) un campo sin borrar sus valores.</summary>
    Task<bool> SetCampoActivoAsync(Guid tableroId, Guid campoId, bool activo, CancellationToken ct);
    /// <summary>Campos archivados de un tablero (para restaurar).</summary>
    Task<IReadOnlyList<TableroCampoDto>> ListarCamposArchivadosAsync(Guid tableroId, CancellationToken ct);
    /// <summary>Definiciones de campos PROPIOS ACTIVOS de un tablero, en orden canonico (para el gestor
    /// de campos compartido, que hace GET a la ruta base para listarlas).</summary>
    Task<IReadOnlyList<TableroCampoDto>> ListarCamposActivosAsync(Guid tableroId, CancellationToken ct);

    // ---- Config de presentacion de COLUMNAS del tablero (alias/oculto/orden/tipo/formato) ----
    // Per-tenant + per-tablero (compartida por la copropiedad). Reusa el contrato de DTOs de
    // unidad_campos_config; el gestor de campos compartido las consume via RutaConfig. La clave
    // 'entidad' del DTO se ignora: el scope es el tableroId de la ruta.
    /// <summary>Config de columnas guardada para un tablero (vacia = todo por defecto).</summary>
    Task<IReadOnlyList<UnidadCampoConfigDto>> ListarColumnasConfigAsync(Guid tableroId, CancellationToken ct);
    /// <summary>Upsert de la config de UNA columna del tablero (la UI manda la fila completa).</summary>
    Task<UnidadCampoConfigDto> GuardarColumnaConfigAsync(Guid tableroId, GuardarUnidadCampoConfigRequest req, CancellationToken ct);
    /// <summary>Upsert de VARIAS columnas en una transaccion (reordenamiento: fila completa por columna).</summary>
    Task<IReadOnlyList<UnidadCampoConfigDto>> GuardarColumnasConfigLoteAsync(Guid tableroId, List<GuardarUnidadCampoConfigRequest> filas, CancellationToken ct);
}
