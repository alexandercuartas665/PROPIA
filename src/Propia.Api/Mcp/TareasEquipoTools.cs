using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Application.Cierre;
using Propia.Application.Common;
using Propia.Application.Tareas;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using static Propia.Api.Mcp.McpEquipo;

namespace Propia.Api.Mcp;

/// <summary>
/// Editar una tarea que ya existe y moverla de etapa, cerrarla o reabrirla (Paty). Mismo permiso que la pantalla
/// (Tareas/Editar) y mismos servicios, asi que quedan el historial y el aviso al responsable nuevo. No elimina.
/// En dry-run no se toca la base: el servicio confirma su propia transaccion y avisa a gente.
/// </summary>
[McpServerToolType]
public sealed class TareasEquipoTools
{
    [McpServerTool(Name = "tarea_actualizar")]
    [Description("Cambia los datos de una tarea que ya existe: titulo, descripcion, fechas, prioridad, responsable o avance. Envia SOLO lo que el usuario pidio cambiar; lo demas se conserva. Para moverla de etapa, cerrarla o reabrirla usa tarea_cambiar_estado. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> Actualizar(
        ITareasService tareas, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Numero de la tarea (ej. T-2026-0001) o palabras de su titulo.")] string tarea,
        CancellationToken ct,
        [Description("Titulo nuevo.")] string? titulo = null,
        [Description("Descripcion nueva completa: reemplaza la que hay. Para agregarle algo, consultala antes con estado_tarea.")] string? descripcion = null,
        [Description("Fecha de vencimiento en yyyy-MM-dd, o 'quitar' para dejarla sin fecha.")] string? vencimiento = null,
        [Description("Fecha de inicio en yyyy-MM-dd, o 'quitar'.")] string? inicio = null,
        [Description("Prioridad nueva (Urgente, Alta, Normal, Baja o la del tablero).")] string? prioridad = null,
        [Description("Nombre del responsable nuevo, 'yo' para el usuario que pregunta o 'nadie' para dejarla sin responsable.")] string? responsable = null,
        [Description("Avance de 0 a 100.")] int? progreso = null,
        [Description("Si true (por defecto) solo propone. Pasa false para guardar.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.Tareas, AccionPermiso.Editar, ct) is { } falta) return Fail(dryRun, falta);
        var (t, error) = await TareaAsync(tareas, db, tarea, ct);
        if (t is null) return Fail(dryRun, error!);
        if (t.Estado.EsTerminal) return Fail(dryRun, $"{t.NumeroTarea} esta cerrada ({t.Estado.Nombre}). Para cambiarla primero hay que reabrirla con tarea_cambiar_estado.");

        var cambios = new List<string>();
        var req = new ActualizarTareaRequest(t.Titulo, t.Descripcion, t.Prioridad, t.AsignadoPersonaId, t.FechaInicio, t.FechaVencimiento,
            Color: t.Color, EsProyecto: t.EsProyecto, Valor: t.Valor, HoraInicio: t.HoraInicio, HoraFin: t.HoraFin, OrigenTipo: t.OrigenTipo,
            OrigenReferencia: t.OrigenReferencia, SolicitantePersonaId: t.SolicitantePersonaId, PrioridadId: t.PrioridadId);

        if (!string.IsNullOrWhiteSpace(titulo) && titulo.Trim() != t.Titulo)
        {
            if (titulo.Trim().Length is < 3 or > 200) return Fail(dryRun, "El titulo debe tener entre 3 y 200 caracteres.");
            req = req with { Titulo = titulo.Trim() };
            cambios.Add($"titulo '{t.Titulo}' -> '{req.Titulo}'");
        }
        if (!string.IsNullOrWhiteSpace(descripcion) && descripcion.Trim() != t.Descripcion)
        {
            if (descripcion.Trim().Length > 4000) return Fail(dryRun, "La descripcion no puede superar 4000 caracteres.");
            req = req with { Descripcion = descripcion.Trim() };
            cambios.Add(string.IsNullOrWhiteSpace(t.Descripcion) ? "descripcion nueva" : "descripcion nueva, que reemplaza la actual");
        }
        if (Fecha(inicio, t.FechaInicio, out var ini) is { } malIni) return Fail(dryRun, malIni);
        if (Fecha(vencimiento, t.FechaVencimiento, out var fin) is { } malFin) return Fail(dryRun, malFin);
        if (ini is { } i && fin is { } f && f < i) return Fail(dryRun, $"La fecha de vencimiento ({f:yyyy-MM-dd}) no puede ser anterior a la de inicio ({i:yyyy-MM-dd}).");
        if (ini != t.FechaInicio) cambios.Add($"inicio {Txt(t.FechaInicio)} -> {Txt(ini)}");
        if (fin != t.FechaVencimiento) cambios.Add($"vencimiento {Txt(t.FechaVencimiento)} -> {Txt(fin)}");
        req = req with { FechaInicio = ini, FechaVencimiento = fin };

        if (!string.IsNullOrWhiteSpace(prioridad))
        {
            var opciones = (await tareas.ListarPrioridadesAsync(t.TableroId, ct)).Where(p => p.Activo).ToList();
            if (Uno(opciones, p => p.Nombre, Norm(prioridad) == "media" && Uno(opciones, p => p.Nombre, "media") is null ? "normal" : prioridad) is not { } p)
                return Fail(dryRun, $"No reconoci la prioridad '{prioridad}'. Opciones: {string.Join(", ", opciones.Select(x => x.Nombre).Distinct())}.");
            if (p.Id != t.PrioridadId) { req = req with { PrioridadId = p.Id }; cambios.Add($"prioridad {t.PrioridadNombre ?? t.Prioridad.ToString()} -> {p.Nombre}"); }
        }

        string? avisa = null;
        if (!string.IsNullOrWhiteSpace(responsable))
        {
            var (pid, nombre, err) = Norm(responsable) is "nadie" or "ninguno" or "sinasignar" or "sinresponsable" or "quitar" ? (null, null, null) : await PersonaAsync(db, http, responsable, ct);
            if (err is not null) return Fail(dryRun, err);
            if (pid != t.AsignadoPersonaId)
            {
                req = req with { AsignadoPersonaId = pid };
                cambios.Add($"responsable {t.AsignadoNombre ?? "sin asignar"} -> {nombre ?? "sin asignar"}");
                if (pid is not null) avisa = $"al confirmar, el sistema le avisa a {nombre} que le asignaron la tarea.";
            }
        }
        var otros = cambios.Count > 0;
        if (progreso is { } pr && pr != t.Progreso)
        {
            if (pr is < 0 or > 100) return Fail(dryRun, "El avance va de 0 a 100.");
            if (t.Subtareas.Count > 0) return Fail(dryRun, $"El avance de {t.NumeroTarea} se calcula con sus {t.Subtareas.Count} subtareas: cambia el de cada una.");
            cambios.Add($"avance {t.Progreso}% -> {pr}%");
        }
        if (cambios.Count == 0) return Fail(dryRun, $"No hay nada que cambiar: {t.NumeroTarea} ya esta asi, o no se indico que cambiar.");

        var resumen = $"{t.NumeroTarea} '{t.Titulo}': {string.Join("; ", cambios)}.";
        if (dryRun) return Propuesta($"Propuesta (aun sin guardar): {resumen}", avisa, new { numero = t.NumeroTarea, cambios, descripcion = req.Descripcion == t.Descripcion ? null : req.Descripcion });
        try
        {
            if (otros && !await tareas.ActualizarTareaAsync(t.Id, req, ct)) return Fail(dryRun, "La tarea ya no existe.");
            if (progreso is { } avance && avance != t.Progreso) await tareas.ActualizarProgresoAsync(t.Id, avance, ct);
            return Hecho($"Tarea actualizada. {resumen}", new { numero = t.NumeroTarea, cambios });
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, $"No se pudo guardar: {ex.Message}"); }
    }

    [McpServerTool(Name = "tarea_cambiar_estado")]
    [Description("Mueve una tarea a otra etapa (columna) de su tablero, la cierra o la reabre. Cerrar = moverla a una etapa final (por ejemplo Completada o Cancelada) y exige un motivo de cierre: si el usuario no lo dijo, la herramienta lista los motivos para preguntarle cual. Reabrir = moverla a una etapa abierta. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> CambiarEstado(
        ITareasService tareas, IMotivosCierreService motivos, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Numero de la tarea (ej. T-2026-0001) o palabras de su titulo.")] string tarea,
        [Description("Nombre de la etapa a la que pasa.")] string estado,
        CancellationToken ct,
        [Description("Motivo de cierre, solo si la etapa es final. No lo inventes: es el que diga el usuario.")] string? motivo = null,
        [Description("Si true (por defecto) solo propone. Pasa false para cambiarla.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.Tareas, AccionPermiso.Editar, ct) is { } falta) return Fail(dryRun, falta);
        var (t, error) = await TareaAsync(tareas, db, tarea, ct);
        if (t is null) return Fail(dryRun, error!);

        var etapas = (await tareas.ListarEstadosAsync(ct, t.TableroId)).Where(e => e.Activo).ToList();
        if (Uno(etapas, e => e.Nombre, estado) is not { } destino)
            return Fail(dryRun, $"No reconoci la etapa '{estado}'. {t.NumeroTarea} esta en {t.Estado.Nombre}. Etapas abiertas: {Nombres(etapas, false)}. Etapas finales (cierran la tarea): {Nombres(etapas, true)}.");
        if (destino.Id == t.Estado.Id) return Fail(dryRun, $"{t.NumeroTarea} ya esta en {destino.Nombre}.");

        MotivoCierreDto? cierre = null;
        var avisos = new List<string>();
        if (destino.EsTerminal)
        {
            var lista = await motivos.ListarAsync(ModuloCierre.Tareas, false, ct);
            cierre = Uno(lista, m => m.Nombre, motivo);
            if (cierre is null)
                return Fail(dryRun, $"{(string.IsNullOrWhiteSpace(motivo) ? "Para cerrar la tarea falta el motivo de cierre" : $"No reconoci el motivo '{motivo}'")}. Preguntale al usuario cual es: {string.Join(", ", lista.Select(m => m.Nombre))}.");
            avisos.Add("la tarea sale del tablero y queda en Cerrados.");
            var abiertas = t.Subtareas.Count(s => !s.EstadoEsTerminal);
            if (abiertas > 0) avisos.Add($"tiene {abiertas} subtareas abiertas que NO se cierran con ella.");
            if (!string.IsNullOrEmpty(t.ModuloOrigenCodigo)) avisos.Add($"viene de {OrigenModulo.Etiqueta(t.ModuloOrigenCodigo)}: cerrar la tarea no cierra ese registro.");
        }
        else if (t.Estado.EsTerminal) avisos.Add("al reabrirla vuelve al tablero y se borran el motivo y la fecha de cierre" + (t.FechaCompletada is null ? "." : t.Subtareas.Count > 0 ? "; el avance se recalcula con sus subtareas." : "; el avance vuelve a 0%."));

        var resumen = $"{t.NumeroTarea} '{t.Titulo}', de {t.Estado.Nombre} a {destino.Nombre}{(cierre is null ? "" : $", motivo: {cierre.Nombre}")}.";
        if (dryRun) return Propuesta($"Propuesta (aun sin guardar): {resumen}", avisos.Count == 0 ? null : string.Join(" ", avisos), new { numero = t.NumeroTarea, antes = t.Estado.Nombre, estado = destino.Nombre, motivo = cierre?.Nombre });
        try
        {
            return await tareas.CambiarEstadoAsync(t.Id, new CambiarEstadoRequest(destino.Id, null, cierre?.Id), ct)
                ? Hecho($"{(destino.EsTerminal ? "Tarea cerrada" : t.Estado.EsTerminal ? "Tarea reabierta" : "Tarea movida")}: {resumen}{(avisos.Count == 0 ? "" : $" Nota: {string.Join(" ", avisos)}")}", new { numero = t.NumeroTarea, estado = destino.Nombre })
                : Fail(dryRun, "La tarea ya no existe.");
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, $"No se pudo cambiar: {ex.Message}"); }
    }

    // ---------- helpers ----------

    /// <summary>La tarea por numero o por palabras del titulo. Si varias coinciden, gana la unica abierta; si no, se listan.</summary>
    private static async Task<(TareaDetalleDto? Tarea, string? Error)> TareaAsync(ITareasService tareas, PropiaDbContext db, string? dicho, CancellationToken ct)
    {
        var q = Norm(dicho);
        if (q.Length == 0) return (null, "Falta decir cual tarea: su numero o su titulo.");
        var todas = await db.Tareas.AsNoTracking().Where(x => !x.Eliminada).Select(x => new { x.Id, x.NumeroTarea, x.Titulo, x.Cerrada }).ToListAsync(ct);
        var l = todas.Where(x => Norm(x.NumeroTarea) == q).ToList();
        if (l.Count == 0) l = todas.Where(x => Norm(x.Titulo) == q).ToList();
        if (l.Count == 0) l = todas.Where(x => Coincide(x.Titulo, dicho) || (q.Length > 3 && Norm(x.Titulo).Contains(q))).ToList();
        if (l.Count > 1 && l.Count(x => !x.Cerrada) == 1) l = l.Where(x => !x.Cerrada).ToList();
        if (l.Count > 1) return (null, $"Hay {l.Count} tareas que coinciden con '{dicho}': {string.Join("; ", l.OrderBy(x => x.Cerrada).ThenByDescending(x => x.NumeroTarea).Take(8).Select(x => $"{x.NumeroTarea} {x.Titulo}{(x.Cerrada ? " (cerrada)" : "")}"))}. Pregunta cual es.");
        var det = l.Count == 0 ? null : await tareas.GetTareaAsync(l[0].Id, ct);
        return det is null ? (null, $"No encontre ninguna tarea que corresponda a '{dicho}'.") : (det, null);
    }

    private static string? Fecha(string? dicho, DateOnly? actual, out DateOnly? fecha)
    {
        fecha = actual;
        if (string.IsNullOrWhiteSpace(dicho)) return null;
        if (Norm(dicho) is "quitar" or "ninguna" or "sinfecha") { fecha = null; return null; }
        if (!TryFecha(dicho, out var f)) return FechaMal(dicho);
        fecha = f;
        return null;
    }

    private static string Txt(DateOnly? f) => f?.ToString("yyyy-MM-dd") ?? "sin fecha";
    private static string Nombres(IEnumerable<EstadoTareaDto> l, bool finales) => string.Join(", ", l.Where(e => e.EsTerminal == finales).Select(e => e.Nombre));
}
