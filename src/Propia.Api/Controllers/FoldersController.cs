using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.Documentos;
using Propia.Domain.Enums;

namespace Propia.Api.Controllers;

/// <summary>
/// Modulo 2.15 Documentos - vista "Folders" (v2). Arbol de folders, documentos versionados,
/// archivado restaurable, metadatos tipados (folder heredable + documento) y ZIP recursivo.
/// Requiere JWT del tenant. GET abiertos al tenant; escrituras gateadas por permiso.
/// </summary>
[ApiController]
[Route("api/folders")]
[Authorize]
public class FoldersController : ControllerBase
{
    private readonly IFoldersService _svc;
    private readonly IFolderChatService _chat;
    private readonly IAccesoFolders _acceso;

    public FoldersController(IFoldersService svc, IFolderChatService chat, IAccesoFolders acceso)
    {
        _svc = svc;
        _chat = chat;
        _acceso = acceso;
    }

    // ----- Chat con los documentos (Ola 3) -----
    [AccesoFolder(AccionFolder.Ver)]
    [HttpGet("{id:guid}/chat")]
    public async Task<IActionResult> Chat(Guid id, CancellationToken ct)
    {
        var dto = await _chat.ListarAsync(id, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Ver)]
    [HttpPost("{id:guid}/chat")]
    public async Task<IActionResult> ChatEnviar(Guid id, [FromBody] EnviarFolderChatRequest req, CancellationToken ct)
    {
        try
        {
            var dto = await _chat.EnviarAsync(id, req, ct);
            return dto is null ? NotFound() : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Ver)]
    [HttpDelete("{id:guid}/chat")]
    public async Task<IActionResult> ChatLimpiar(Guid id, CancellationToken ct)
        => await _chat.LimpiarAsync(id, ct) ? NoContent() : NotFound();

    /// <summary>Extrae (o reutiliza) el texto del archivo actual del documento para la IA. forzar=true re-extrae.</summary>
    [AccesoFolder(AccionFolder.Editar, "documentoId", OrigenFolder.Documento)]
    [HttpPost("documentos/{documentoId:guid}/indexar")]
    public async Task<IActionResult> Indexar(Guid documentoId, [FromQuery] bool forzar, CancellationToken ct)
    {
        var dto = await _chat.IndexarDocumentoAsync(documentoId, forzar, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // ----- Folders -----
    /// <summary>
    /// Arbol completo, o el subarbol de raizId (explorador acotado a un expediente). comoRol=solicitante lo devuelve
    /// podado para el solicitante (sin carpetas internas): lo reusa el link publico de seguimiento.
    /// </summary>
    [HttpGet("arbol")]
    public async Task<IActionResult> Arbol([FromQuery] Guid? raizId, [FromQuery] string? comoRol, CancellationToken ct)
    {
        var sol = EsSolicitante(comoRol);
        if (raizId is { } r) return Ok(await _svc.ArbolDesdeAsync(r, sol, ct));
        var arbol = await _svc.ArbolAsync(ct);
        return Ok(ExpedienteReglas.PodarPorRol(arbol, sol));
    }

    private static bool EsSolicitante(string? comoRol) => string.Equals(comoRol, "solicitante", StringComparison.OrdinalIgnoreCase);

    /// <summary>Permiso del solicitante sobre una carpeta (Escritura / Lectura / Interna; null = sin permiso propio, hereda del padre).</summary>
    [AccesoFolder(AccionFolder.Administrar)]
    [HttpPut("{id:guid}/rol-vista")]
    public async Task<IActionResult> RolVista(Guid id, [FromBody] ActualizarRolVistaRequest req, CancellationToken ct)
        => await _svc.ActualizarRolVistaAsync(id, req.RolVista, ct) ? NoContent() : NotFound();

    // ----- Permisos del equipo interno por carpeta (Ola 3): por rol + excepcion por usuario, heredados -----
    [AccesoFolder(AccionFolder.Administrar)]
    [HttpGet("{id:guid}/permisos")]
    public async Task<IActionResult> Permisos(Guid id, CancellationToken ct)
    {
        var dto = await _acceso.PermisosAsync(id, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Administrar)]
    [HttpPut("{id:guid}/permisos")]
    public async Task<IActionResult> GuardarPermisos(Guid id, [FromBody] GuardarFolderPermisosRequest req, CancellationToken ct)
    {
        try { return await _acceso.GuardarPermisosAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // ----- Expedientes por modulo (Ola 2): carpeta raiz de cada modulo + plantilla de subcarpetas -----
    [HttpGet("expedientes-modulos")]
    public async Task<IActionResult> ExpedientesModulos(CancellationToken ct) => Ok(await _svc.ExpedientesPorModuloAsync(ct));

    [RequierePermiso(ModuloCodigo.Documentos, AccionPermiso.Editar)]
    [HttpPut("expedientes-modulos/{sistema}/raiz")]
    public async Task<IActionResult> CambiarRaizModulo(string sistema, [FromBody] CambiarRaizModuloRequest req, CancellationToken ct)
    {
        try { return await _svc.CambiarRaizModuloAsync(sistema, req.FolderId, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Documentos, AccionPermiso.Editar)]
    [HttpPost("expedientes-modulos/{sistema}/plantilla")]
    public async Task<IActionResult> CrearPlantillaSubcarpeta(string sistema, [FromBody] CrearPlantillaSubcarpetaRequest req, CancellationToken ct)
    {
        try { return Ok(await _svc.CrearPlantillaSubcarpetaAsync(sistema, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Documentos, AccionPermiso.Editar)]
    [HttpPut("expedientes-modulos/{sistema}/plantilla/orden")]
    public async Task<IActionResult> OrdenPlantilla(string sistema, [FromBody] OrdenPlantillaRequest req, CancellationToken ct)
    {
        await _svc.ReordenarPlantillaAsync(sistema, req.Ids, ct);
        return NoContent();
    }

    [RequierePermiso(ModuloCodigo.Documentos, AccionPermiso.Editar)]
    [HttpPut("plantilla/{id:guid}")]
    public async Task<IActionResult> ActualizarPlantillaSubcarpeta(Guid id, [FromBody] ActualizarPlantillaSubcarpetaRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarPlantillaSubcarpetaAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Documentos, AccionPermiso.Editar)]
    [HttpDelete("plantilla/{id:guid}")]
    public async Task<IActionResult> EliminarPlantillaSubcarpeta(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarPlantillaSubcarpetaAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>Archivo central: todos los documentos con archivo de los folders que el usuario puede ver.</summary>
    [HttpGet("archivo-central")]
    public async Task<IActionResult> ArchivoCentral(CancellationToken ct) => Ok(await _svc.ArchivoCentralAsync(ct));

    [HttpGet("tarjetas")]
    public async Task<IActionResult> Tarjetas(CancellationToken ct) => Ok(await _svc.TarjetasAsync(ct));

    /// <summary>Vista de Documentos de la copropiedad (Carpetas | Plano), fijada por el Super Admin.</summary>
    [HttpGet("modelo")]
    public async Task<IActionResult> Modelo(CancellationToken ct) => Ok(await _svc.ModeloAsync(ct));

    /// <summary>Modo plano: el folder y sus descendientes visibles en una sola lista (con ACCESO por documento).</summary>
    [HttpGet("{id:guid}/plano")]
    public async Task<IActionResult> GetFolderPlano(Guid id, [FromQuery] string? comoRol, CancellationToken ct)
    {
        var dto = await _svc.GetFolderPlanoAsync(id, EsSolicitante(comoRol), ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    /// <summary>Modo plano: carpeta "Documentos generales" donde cae lo que se sube desde el Archivo central.</summary>
    [RequierePermiso(ModuloCodigo.Documentos, AccionPermiso.Crear)]
    [HttpPost("destino-general")]
    public async Task<IActionResult> DestinoGeneral(CancellationToken ct)
    {
        try { return Ok(new { id = await _svc.DestinoGeneralAsync(ct) }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>Radicado que se asignara al proximo folder (se muestra antes de crear; lo genera el sistema).</summary>
    [HttpGet("radicado-siguiente")]
    public async Task<IActionResult> RadicadoSiguiente(CancellationToken ct) => Ok(await _svc.RadicadoSiguienteAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetFolder(Guid id, [FromQuery] string? comoRol, CancellationToken ct)
    {
        var dto = await _svc.GetFolderAsync(id, EsSolicitante(comoRol), ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [HttpPost]
    public async Task<IActionResult> CrearFolder([FromBody] CrearFolderRequest req, CancellationToken ct)
    {
        // Folder raiz: matriz (Crear). Subfolder: permiso Subir en el padre (reglas o matriz).
        if (await AccesoFolderFilter.Evaluar(_acceso, req.ParentId, AccionFolder.Subir, ct) is { } denegado) return denegado;
        try { return Ok(await _svc.CrearFolderAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Editar)]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> ActualizarFolder(Guid id, [FromBody] ActualizarFolderRequest req, CancellationToken ct)
    {
        // Mover: tambien exige poder agregar contenido en el destino (raiz = matriz Crear).
        if ((req.ParentId is not null || req.MoverARaiz)
            && await AccesoFolderFilter.Evaluar(_acceso, req.MoverARaiz ? null : req.ParentId, AccionFolder.Subir, ct) is { } denegado) return denegado;
        try { return await _svc.ActualizarFolderAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Eliminar)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> EliminarFolder(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarFolderAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    /// <summary>ZIP con todos los documentos del folder y sus subfolders (jerarquia como carpetas).</summary>
    [HttpGet("{id:guid}/zip")]
    public async Task<IActionResult> Zip(Guid id, CancellationToken ct)
    {
        var zip = await _svc.DescargarZipAsync(id, ct);
        if (zip is null) return NotFound();
        Response.Headers["X-Archivos"] = zip.Archivos.ToString();
        return File(zip.Contenido, "application/zip", zip.NombreArchivo);
    }

    // ----- Documentos -----
    [AccesoFolder(AccionFolder.Ver, "documentoId", OrigenFolder.Documento)]
    [HttpGet("documentos/{documentoId:guid}")]
    public async Task<IActionResult> GetDocumento(Guid documentoId, CancellationToken ct)
    {
        var dto = await _svc.GetDocumentoAsync(documentoId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Subir)]
    [HttpPost("{id:guid}/documentos")]
    public async Task<IActionResult> CrearDocumento(Guid id, [FromBody] CrearDocumentoRequest req, CancellationToken ct)
    {
        try { return Ok(await _svc.CrearDocumentoAsync(id, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Subir)]
    [HttpPost("{id:guid}/documentos/cargar")]
    public async Task<IActionResult> CargarDocumento(Guid id, [FromBody] CargarDocumentoRequest req, CancellationToken ct)
    {
        try { return Ok(await _svc.CargarDocumentoAsync(id, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Subir, "documentoId", OrigenFolder.Documento)]
    [HttpPost("documentos/{documentoId:guid}/versiones")]
    public async Task<IActionResult> CargarVersion(Guid documentoId, [FromBody] CargarVersionRequest req, CancellationToken ct)
    {
        try
        {
            var dto = await _svc.CargarVersionAsync(documentoId, req, ct);
            return dto is null ? NotFound() : Ok(dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Editar, "documentoId", OrigenFolder.Documento)]
    [HttpPut("documentos/{documentoId:guid}")]
    public async Task<IActionResult> ActualizarDocumento(Guid documentoId, [FromBody] ActualizarDocumentoRequest req, CancellationToken ct)
    {
        // Mover a otro folder: tambien exige poder subir en el destino.
        if (req.FolderId is { } destino && await AccesoFolderFilter.Evaluar(_acceso, destino, AccionFolder.Subir, ct) is { } denegado) return denegado;
        try { return await _svc.ActualizarDocumentoAsync(documentoId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Eliminar, "documentoId", OrigenFolder.Documento)]
    [HttpDelete("documentos/{documentoId:guid}")]
    public async Task<IActionResult> EliminarDocumento(Guid documentoId, CancellationToken ct)
    {
        try { return await _svc.EliminarDocumentoAsync(documentoId, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Editar, "documentoId", OrigenFolder.Documento)]
    [HttpPost("documentos/{documentoId:guid}/archivar")]
    public async Task<IActionResult> Archivar(Guid documentoId, CancellationToken ct)
        => await _svc.ArchivarDocumentoAsync(documentoId, ct) ? NoContent() : NotFound();

    [AccesoFolder(AccionFolder.Editar, "documentoId", OrigenFolder.Documento)]
    [HttpPost("documentos/{documentoId:guid}/restaurar")]
    public async Task<IActionResult> Restaurar(Guid documentoId, CancellationToken ct)
        => await _svc.RestaurarDocumentoAsync(documentoId, ct) ? NoContent() : NotFound();

    [AccesoFolder(AccionFolder.Subir, "documentoId", OrigenFolder.Documento)]
    [HttpPost("documentos/{documentoId:guid}/duplicar")]
    public async Task<IActionResult> Duplicar(Guid documentoId, CancellationToken ct)
    {
        var dto = await _svc.DuplicarDocumentoAsync(documentoId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Ver, "documentoId", OrigenFolder.Documento)]
    [HttpGet("documentos/{documentoId:guid}/descargar")]
    public async Task<IActionResult> Descargar(Guid documentoId, CancellationToken ct)
    {
        var dto = await _svc.DescargarDocumentoAsync(documentoId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Ver, "documentoId", OrigenFolder.Documento)]
    [HttpGet("documentos/{documentoId:guid}/versiones")]
    public async Task<IActionResult> Versiones(Guid documentoId, CancellationToken ct)
        => Ok(await _svc.ListarVersionesAsync(documentoId, ct));

    [AccesoFolder(AccionFolder.Ver, "documentoId", OrigenFolder.Documento)]
    [HttpGet("documentos/{documentoId:guid}/versiones/{versionId:guid}/descargar")]
    public async Task<IActionResult> DescargarVersion(Guid documentoId, Guid versionId, CancellationToken ct)
    {
        var dto = await _svc.DescargarVersionAsync(documentoId, versionId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Ver, "documentoId", OrigenFolder.Documento)]
    [HttpGet("documentos/{documentoId:guid}/preview")]
    public async Task<IActionResult> Preview(Guid documentoId, CancellationToken ct)
    {
        var dto = await _svc.PreviewDocumentoAsync(documentoId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Ver, "documentoId", OrigenFolder.Documento)]
    [HttpGet("documentos/{documentoId:guid}/versiones/{versionId:guid}/preview")]
    public async Task<IActionResult> PreviewVersion(Guid documentoId, Guid versionId, CancellationToken ct)
    {
        var dto = await _svc.PreviewVersionAsync(documentoId, versionId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [AccesoFolder(AccionFolder.Editar, "documentoId", OrigenFolder.Documento)]
    [HttpPut("documentos/{documentoId:guid}/valores")]
    public async Task<IActionResult> GuardarValores(Guid documentoId, [FromBody] GuardarValoresRequest req, CancellationToken ct)
    {
        try { return await _svc.GuardarValoresAsync(documentoId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>Lista plana (selectores de Contratos y Polizas).</summary>
    [HttpGet("lista")]
    public async Task<IActionResult> Lista(CancellationToken ct) => Ok(await _svc.ListaAsync(ct));

    // ----- Metadatos -----
    [AccesoFolder(AccionFolder.Ver, "documentoId", OrigenFolder.Documento)]
    [HttpGet("documentos/{documentoId:guid}/campos")]
    public async Task<IActionResult> CamposEfectivos(Guid documentoId, CancellationToken ct)
        => Ok(await _svc.CamposEfectivosAsync(documentoId, ct));

    // Catalogo de campos PROPIOS de un folder o documento con el contrato del catalogo transversal
    // (GET lista / POST crear / PUT editar / DELETE), para reusar CrearCampoModal tal cual.
    // dueno = "folder" | "documento".
    [HttpGet("campos-catalogo/{dueno}/{id:guid}")]
    public async Task<IActionResult> CatalogoListar(string dueno, Guid id, CancellationToken ct)
    {
        var (f, d) = Dueno(dueno, id);
        if (f is null && d is null) return NotFound();
        if (await DenegarDuenoAsync(f, d, AccionFolder.Ver, ct) is { } denegado) return denegado;
        return Ok(await _svc.ListarCamposAsync(f, d, ct));
    }

    [HttpPost("campos-catalogo/{dueno}/{id:guid}")]
    public async Task<IActionResult> CatalogoCrear(string dueno, Guid id, [FromBody] Propia.Application.MiCopropiedad.CrearCampoDefinicionRequest req, CancellationToken ct)
    {
        var (f, d) = Dueno(dueno, id);
        if (f is null && d is null) return NotFound();
        if (await DenegarDuenoAsync(f, d, AccionFolder.Subir, ct) is { } denegado) return denegado;
        try { return Ok(await _svc.CrearCampoAsync(new CrearFolderCampoRequest(f, d, req.Label, req.Tipo, req.Opciones, req.Descripcion), ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Editar, "campoId", OrigenFolder.Campo)]
    [HttpPut("campos-catalogo/{dueno}/{id:guid}/{campoId:guid}")]
    public async Task<IActionResult> CatalogoEditar(string dueno, Guid id, Guid campoId, [FromBody] Propia.Application.MiCopropiedad.ActualizarCampoDefinicionRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarCampoAsync(campoId, new ActualizarFolderCampoRequest(req.Label, req.Tipo, req.Opciones ?? "", req.Descripcion ?? "", null, req.Orden), ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Eliminar, "campoId", OrigenFolder.Campo)]
    [HttpDelete("campos-catalogo/{dueno}/{id:guid}/{campoId:guid}")]
    public async Task<IActionResult> CatalogoEliminar(string dueno, Guid id, Guid campoId, CancellationToken ct)
        => await _svc.EliminarCampoAsync(campoId, ct) ? NoContent() : NotFound();

    private static (Guid? folderId, Guid? documentoId) Dueno(string dueno, Guid id) => dueno?.ToLowerInvariant() switch
    {
        "folder" => (id, null),
        "documento" => (null, id),
        _ => (null, null)
    };

    /// <summary>Autoriza sobre el folder dueno (el folder o el del documento). null = autorizado o dueno inexistente.</summary>
    private async Task<IActionResult?> DenegarDuenoAsync(Guid? folderId, Guid? documentoId, AccionFolder accion, CancellationToken ct)
    {
        var fid = folderId ?? (documentoId is { } d ? await _acceso.FolderDeDocumentoAsync(d, ct) : null);
        return fid is null ? null : await AccesoFolderFilter.Evaluar(_acceso, fid, accion, ct);
    }

    [HttpPost("campos")]
    public async Task<IActionResult> CrearCampo([FromBody] CrearFolderCampoRequest req, CancellationToken ct)
    {
        if (await DenegarDuenoAsync(req.FolderId, req.DocumentoId, AccionFolder.Subir, ct) is { } denegado) return denegado;
        try { return Ok(await _svc.CrearCampoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Editar, "campoId", OrigenFolder.Campo)]
    [HttpPut("campos/{campoId:guid}")]
    public async Task<IActionResult> ActualizarCampo(Guid campoId, [FromBody] ActualizarFolderCampoRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarCampoAsync(campoId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [AccesoFolder(AccionFolder.Eliminar, "campoId", OrigenFolder.Campo)]
    [HttpDelete("campos/{campoId:guid}")]
    public async Task<IActionResult> EliminarCampo(Guid campoId, CancellationToken ct)
        => await _svc.EliminarCampoAsync(campoId, ct) ? NoContent() : NotFound();
}
