using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Propia.Api.Authorization;

/// <summary>
/// Una regla de negocio incumplida (InvalidOperationException lanzada por codigo de PROPIA) responde 400 con su mensaje,
/// aunque el endpoint no la capture. Las de librerias (EF, HttpClient...) siguen siendo error 500.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ReglaComoErrorClaroAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not InvalidOperationException ex) return;
        if (ex.Source is null || !ex.Source.StartsWith("Propia.", StringComparison.Ordinal)) return;
        context.Result = new BadRequestObjectResult(new { error = ex.Message });
        context.ExceptionHandled = true;
    }
}
