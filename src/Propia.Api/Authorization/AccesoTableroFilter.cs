using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Propia.Application.Tareas;

namespace Propia.Api.Authorization;

/// <summary>
/// Seguridad de tableros en el API de Tareas (ver IAccesoTableros). Se aplica a todo TareasController:
///  - Rutas "tableros/{id}/..."  -> el tablero debe ser visible.
///  - Rutas "{id}/..." (una tarea) -> la tarea debe ser visible (tablero visible, o responsable/colaborador).
///  - Bodies: CrearTareaRequest (tablero destino y tarea padre) y los lotes Bulk* (todas las tareas).
/// Lo no visible responde 404 (no se revela que existe). Las LISTAS se filtran en el propio controlador.
/// </summary>
public sealed class AccesoTableroFilter : IAsyncActionFilter
{
    private const string Base = "api/tareas/";
    private readonly IAccesoTableros _acceso;

    public AccesoTableroFilter(IAccesoTableros acceso) => _acceso = acceso;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var ct = context.HttpContext.RequestAborted;
        if (await _acceso.EsTotalAsync(ct)) { await next(); return; }

        var tpl = context.ActionDescriptor.AttributeRouteInfo?.Template ?? "";
        var rel = tpl.StartsWith(Base, StringComparison.OrdinalIgnoreCase) ? tpl[Base.Length..] : "";
        var id = context.ActionArguments.TryGetValue("id", out var v) && v is Guid g ? g : (Guid?)null;

        if (id is Guid gid)
        {
            if (rel.StartsWith("tableros/{id", StringComparison.OrdinalIgnoreCase) && !await _acceso.PuedeVerTableroAsync(gid, ct))
            { context.Result = new NotFoundResult(); return; }
            if (rel.StartsWith("{id", StringComparison.OrdinalIgnoreCase) && !await _acceso.PuedeVerTareaAsync(gid, ct))
            { context.Result = new NotFoundResult(); return; }
        }

        foreach (var arg in context.ActionArguments.Values)
        {
            var ok = arg switch
            {
                CrearTareaRequest c => (c.TableroId is not Guid tb || await _acceso.PuedeVerTableroAsync(tb, ct))
                                       && (c.PadreId is not Guid pd || await _acceso.PuedeVerTareaAsync(pd, ct)),
                BulkCambiarEstadoRequest b => await TodasAsync(b.TareaIds, ct),
                BulkCambiarPrioridadRequest b => await TodasAsync(b.TareaIds, ct),
                BulkAsignarPersonaRequest b => await TodasAsync(b.TareaIds, ct),
                _ => true,
            };
            if (!ok) { context.Result = new NotFoundResult(); return; }
        }

        await next();
    }

    private async Task<bool> TodasAsync(IReadOnlyList<Guid>? ids, CancellationToken ct)
    {
        if (ids is null || ids.Count == 0) return true;
        var vis = await _acceso.TareasVisiblesAsync(ids, ct);
        return ids.All(vis.Contains);
    }
}
