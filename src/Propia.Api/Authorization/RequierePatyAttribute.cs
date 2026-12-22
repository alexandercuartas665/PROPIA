using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Propia.Application.InfraestructuraIa;

namespace Propia.Api.Authorization;

/// <summary>403 si la copropiedad activa no tiene a Paty (plan o ajuste del Super Admin). [SinRequerirPaty] exime una accion.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequierePatyAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
    {
        var http = ctx.HttpContext;
        if (ctx.ActionDescriptor.EndpointMetadata.OfType<SinRequerirPatyAttribute>().Any()
            || await http.RequestServices.GetRequiredService<IPatyAccesoService>().IncluidaAsync(http.RequestAborted))
        {
            await next();
            return;
        }
        ctx.Result = new ObjectResult(new { codigo = PatyAcceso.Codigo, error = PatyAcceso.NoIncluida }) { StatusCode = StatusCodes.Status403Forbidden };
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class SinRequerirPatyAttribute : Attribute { }
