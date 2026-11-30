using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Propia.Application.Documentos;
using Propia.Domain.Enums;

namespace Propia.Api.Authorization;

/// <summary>De donde sale el folder a autorizar: el id de la ruta es de un folder, un documento o un campo.</summary>
public enum OrigenFolder
{
    Folder = 1,
    Documento = 2,
    Campo = 3
}

/// <summary>
/// Ola 3 de Expedientes: autoriza una accion sobre UNA carpeta con las reglas del equipo interno (rol activo +
/// excepcion por usuario, heredadas) y, si la carpeta no tiene regla en su cadena, con la matriz de Documentos
/// (mismo gate que el [RequierePermiso] que reemplaza). El Administrador siempre pasa. Ver denegado = 404 (la carpeta
/// no existe para el usuario); el resto = 403 con mensaje claro.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class AccesoFolderAttribute : TypeFilterAttribute
{
    public AccesoFolderAttribute(AccionFolder accion, string parametro = "id", OrigenFolder origen = OrigenFolder.Folder)
        : base(typeof(AccesoFolderFilter))
    {
        Arguments = new object[] { accion, parametro, origen };
    }
}

public sealed class AccesoFolderFilter : IAsyncAuthorizationFilter
{
    private readonly AccionFolder _accion;
    private readonly string _parametro;
    private readonly OrigenFolder _origen;
    private readonly IAccesoFolders _acceso;

    public AccesoFolderFilter(AccionFolder accion, string parametro, OrigenFolder origen, IAccesoFolders acceso)
    {
        _accion = accion;
        _parametro = parametro;
        _origen = origen;
        _acceso = acceso;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var ct = context.HttpContext.RequestAborted;
        if (!Guid.TryParse(context.RouteData.Values[_parametro]?.ToString(), out var id)) return;

        Guid? folderId = _origen switch
        {
            OrigenFolder.Documento => await _acceso.FolderDeDocumentoAsync(id, ct),
            OrigenFolder.Campo => await _acceso.FolderDeCampoAsync(id, ct),
            _ => id
        };
        // Si no existe, la accion responde 404 como siempre.
        if (folderId is null) return;

        var resultado = await Evaluar(_acceso, folderId.Value, _accion, ct);
        if (resultado is not null) context.Result = resultado;
    }

    /// <summary>null = autorizado; si no, la respuesta (404 para Ver, 403 con mensaje para el resto).</summary>
    public static async Task<IActionResult?> Evaluar(IAccesoFolders acceso, Guid? folderId, AccionFolder accion, CancellationToken ct)
    {
        var ctx = await acceso.ContextoAsync(ct);
        if (ctx.Puede(folderId, accion)) return null;
        if (accion == AccionFolder.Ver) return new NotFoundResult();
        var accionMatriz = FolderAccesoReglas.AccionMatriz(accion) ?? AccionPermiso.Ver;
        var porRegla = folderId is { } f && ctx.Nivel(f) is not null;
        return porRegla
            ? PermisoDenegado.Respuesta("permiso_folder", ModuloCodigo.Documentos, accionMatriz)
            : PermisoDenegado.Respuesta("permiso_insuficiente", ModuloCodigo.Documentos, accionMatriz);
    }
}
