using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Propia.Api.Controllers;
using Propia.Application.Pqrsd;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Authorization;

/// <summary>
/// PQRSD para quien entra con un rol de residente (categoria PortalResidente): solo lo suyo. La matriz le da Ver y Crear
/// para que pueda radicar y seguir sus casos, pero ese mismo permiso abria los casos de todos los vecinos y hasta
/// contestarlos a nombre de la administracion. Con este filtro ve, radica y adjunta en sus propios casos; el resto es 403.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ResidenteSoloSusCasosAttribute : TypeFilterAttribute
{
    public ResidenteSoloSusCasosAttribute() : base(typeof(ResidenteSoloSusCasosFilter)) { }
}

public sealed class ResidenteSoloSusCasosFilter : IAsyncActionFilter
{
    /// <summary>Clave en HttpContext.Items: persona a la que se limita la bandeja (null = sin limite).</summary>
    public const string SoloDe = "pqrsd_solo_de";

    // Sobre un caso propio: ver la ficha, sus campos y adjuntar.
    private static readonly HashSet<string> EnSuCaso = new(StringComparer.Ordinal)
    {
        nameof(PqrsdController.GetExpediente), nameof(PqrsdController.ListarCamposValoresExpediente),
        nameof(PqrsdController.SubirAdjuntoBinario)
    };

    // Consultas que no son catalogo y muestran gente o casos del conjunto.
    private static readonly HashSet<string> ConsultasInternas = new(StringComparer.Ordinal)
    {
        nameof(PqrsdController.Responsables)
    };

    private readonly PropiaDbContext _db;
    private readonly IRolesService _roles;

    public ResidenteSoloSusCasosFilter(PropiaDbContext db, IRolesService roles)
    {
        _db = db;
        _roles = roles;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var ct = http.RequestAborted;
        if (!Guid.TryParse(http.User.FindFirstValue("persona_id"), out var personaId) || !await EsResidenteAsync(http.User, personaId, ct))
        {
            await next();
            return;
        }

        http.Items[SoloDe] = personaId;
        var accion = ((ControllerActionDescriptor)context.ActionDescriptor).ActionName;

        if (EnSuCaso.Contains(accion))
        {
            var suyo = Guid.TryParse(context.RouteData.Values["id"]?.ToString(), out var id)
                && await _db.PqrsdExpedientes.AsNoTracking().AnyAsync(e => e.Id == id && e.RadicadorPersonaId == personaId, ct);
            if (!suyo) { context.Result = PermisoDenegado.Respuesta("pqrsd_ajena"); return; }
            var hecho = await next();
            if (hecho.Result is ObjectResult { Value: PqrsdExpedienteDetalleDto d } r) r.Value = ParaResidente(d, http.User);
            return;
        }

        if (accion == nameof(PqrsdController.Radicar))
        {
            // Radica a su nombre, aunque el cuerpo traiga a otra persona.
            if (context.ActionArguments.TryGetValue("req", out var v) && v is RadicarPqrsdRequest req)
                context.ActionArguments["req"] = req with { RadicadorPersonaId = null };
            var hecho = await next();
            if (hecho.Result is ObjectResult { Value: PqrsdExpedienteDetalleDto d } r) r.Value = ParaResidente(d, http.User);
            return;
        }

        // Bandeja (ya limitada), mis casos y los catalogos para radicar (tipos, categorias, campos, formulario).
        var esConsulta = HttpMethods.IsGet(http.Request.Method) && !context.RouteData.Values.ContainsKey("id");
        if (esConsulta && !ConsultasInternas.Contains(accion)) { await next(); return; }

        context.Result = PermisoDenegado.Respuesta("pqrsd_ajena");
    }

    private async Task<bool> EsResidenteAsync(ClaimsPrincipal user, Guid personaId, CancellationToken ct)
    {
        var rolActivo = RequiereRolFilter.RolActivo(user);
        if (await _roles.GetRolActivoIdAsync(personaId, ct, rolActivo) is Guid rolId)
            return await _db.RolesCopropiedad.AsNoTracking().AnyAsync(r => r.Id == rolId && r.Categoria == CategoriaRol.PortalResidente, ct);
        var nombre = await _roles.GetRolActorAsync(personaId, ct, rolActivo);
        return nombre is not null
            && await _db.RolesCopropiedad.AsNoTracking().AnyAsync(r => r.Nombre == nombre && r.Categoria == CategoriaRol.PortalResidente, ct);
    }

    // Lo mismo que veria por su link de seguimiento: sin comentarios del equipo, notas internas, comite ni archivos no compartidos.
    private static PqrsdExpedienteDetalleDto ParaResidente(PqrsdExpedienteDetalleDto d, ClaimsPrincipal user)
    {
        Guid? uid = Guid.TryParse(user.FindFirstValue("user_id"), out var u) ? u : null;
        return d with
        {
            Comentarios = new List<PqrsdComentarioDto>(),
            Comite = null,
            TareaId = null,
            Historial = d.Historial.Select(h => h with { Nota = null, ActorNombre = null, ActorUsuarioId = null }).ToList(),
            Adjuntos = d.Adjuntos.Where(a => a.Compartido || (uid is not null && a.SubidoPorUsuarioId == uid)).ToList()
        };
    }
}
