using Microsoft.AspNetCore.Mvc.Filters;

namespace Propia.Api.Authorization;

/// <summary>
/// Las escrituras sobre un MISMO registro ({id:guid} de la ruta) entran de a una. Sin esto, un doble clic o dos personas
/// a la vez repetian la accion (seis tareas del mismo caso, seis avisos de cierre): la segunda ahora ve lo que hizo la primera.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class UnCasoALaVezAttribute : Attribute, IAsyncResourceFilter
{
    // Franjas fijas: no crece con el numero de casos. Dos casos distintos casi nunca comparten franja.
    private static readonly SemaphoreSlim[] Franjas = Enumerable.Range(0, 256).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var metodo = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(metodo) || !Guid.TryParse(context.RouteData.Values["id"]?.ToString(), out var id))
        {
            await next();
            return;
        }
        var franja = Franjas[(id.GetHashCode() & 0x7fffffff) % Franjas.Length];
        await franja.WaitAsync(context.HttpContext.RequestAborted);
        try { await next(); }
        finally { franja.Release(); }
    }
}
