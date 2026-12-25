using System.Security.Claims;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.InfraestructuraIa;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;

namespace Propia.Api.Controllers;

/// <summary>
/// Asistente Paty (panel lateral de la app). Conversar y ver la configuracion: cualquier integrante del equipo
/// de la copropiedad activa (las tools MCP corren con SUS permisos via su token). Cambiar el agente o el nombre:
/// solo el Administrador, igual que la gestion de agentes de IA (IaController).
/// </summary>
[ApiController]
[Route("api/ia/asistente")]
[Authorize]
[RequierePaty]
public class AsistenteController : ControllerBase
{
    private readonly IAsistentePatyService _paty;
    private readonly IPatyConversacionesService _conversaciones;
    private readonly IPatyContextoService _contexto;
    private readonly IPatyDocumentosService _documentos;
    private readonly IPatyWidgetsService _widgets;
    private readonly IRolesService _roles;

    public AsistenteController(IAsistentePatyService paty, IPatyConversacionesService conversaciones, IPatyContextoService contexto, IPatyDocumentosService documentos,
        IPatyWidgetsService widgets, IRolesService roles)
    {
        _widgets = widgets;
        _documentos = documentos;
        _contexto = contexto;
        _paty = paty;
        _conversaciones = conversaciones;
        _roles = roles;
    }

    [HttpGet]
    [SinRequerirPaty]   // la app pregunta aqui si debe mostrarla
    public async Task<ActionResult<AsistenteConfigDto>> Config(CancellationToken ct)
        => Ok(await ConNombreAsync(await _paty.ConfigAsync(await EsAdminAsync(ct), ct), ct));

    [HttpPut]
    [RequiereRol("Administrador")]
    public async Task<ActionResult<AsistenteConfigDto>> Actualizar([FromBody] ActualizarAsistenteRequest req, CancellationToken ct)
    {
        try { return Ok(await ConNombreAsync(await _paty.ActualizarAsync(req, ct), ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("mensajes")]
    public async Task<ActionResult<AsistenteRespuestaDto>> Mensaje([FromBody] AsistenteMensajeRequest req, CancellationToken ct)
    {
        if (req.ConversacionId is null) return Ok(await _paty.ResponderAsync(req, BearerToken(), ct, UsuarioId()));
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _conversaciones.ResponderAsync(u, req, BearerToken(), ct, (await IntegracionesController.PermisosAsync(User, _roles, ct)).Casos) is { } r ? Ok(r) : NotFound(new { error = NoExiste });
    }

    /// <summary>Igual que POST mensajes sobre una conversacion guardada, pero contando los pasos en vivo (SSE):
    /// "event: paso" por cada herramienta que empieza y termina, y al final "event: respuesta" (o "event: no_existe").
    /// Si el cliente corta la conexion, la respuesta se detiene.</summary>
    [HttpPost("mensajes/stream")]
    public async Task MensajeEnVivo([FromBody] AsistenteMensajeRequest req, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) { Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";   // proxies: no acumular los eventos
        await Response.StartAsync(ct);
        var casos = (await IntegracionesController.PermisosAsync(User, _roles, ct)).Casos;
        var pasos = Channel.CreateUnbounded<PatyPasoDto>(new UnboundedChannelOptions { SingleReader = true });

        async Task<AsistenteRespuestaDto?> TrabajarAsync()
        {
            using (AsistentePaty.FijarPasos(p => pasos.Writer.TryWrite(p)))
                try { return await _conversaciones.ResponderAsync(u, req, BearerToken(), ct, casos); }
                finally { pasos.Writer.TryComplete(); }
        }

        var trabajo = TrabajarAsync();
        try
        {
            await foreach (var p in pasos.Reader.ReadAllAsync(ct)) await EventoAsync("paso", p, ct);
            var r = await trabajo;
            await EventoAsync(r is null ? "no_existe" : "respuesta", r, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // El usuario detuvo o cerro la pagina: se espera a que el servicio guarde la marca de "detenida".
            try { await trabajo; } catch (OperationCanceledException) { }
        }
    }

    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);

    private async Task EventoAsync(string evento, object? datos, CancellationToken ct)
    {
        await Response.WriteAsync($"event: {evento}\ndata: {JsonSerializer.Serialize(datos, JsonWeb)}\n\n", ct);
        await Response.Body.FlushAsync(ct);
    }

    // =============================== documentos ===============================
    // Ver, editar y descargar: el dueno de la conversacion. La accion final exige el permiso del modulo donde escribe.

    private const string SinDocumento = "Ese documento no existe o fue eliminado.";

    [HttpGet("documentos")]
    public async Task<ActionResult<IReadOnlyList<PatyDocumentoResumenDto>>> Documentos(CancellationToken ct)
        => UsuarioId() is Guid u ? Ok(await _documentos.ListarAsync(u, ct)) : Unauthorized();

    [HttpGet("documentos/{id:guid}")]
    public async Task<ActionResult<PatyDocumentoDto>> Documento(Guid id, [FromQuery] int? version, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _documentos.ObtenerAsync(u, id, version, ct) is { } d ? Ok(d) : NotFound(new { error = SinDocumento });
    }

    [HttpPost("documentos/{id:guid}/versiones")]
    public Task<IActionResult> GuardarVersion(Guid id, [FromBody] GuardarPatyDocumentoRequest req, CancellationToken ct)
        => DocumentoAsync(u => _documentos.GuardarVersionAsync(u, id, req.Html, ct));

    [HttpDelete("documentos/{id:guid}")]
    public async Task<IActionResult> EliminarDocumento(Guid id, CancellationToken ct)
        => UsuarioId() is not Guid u ? Unauthorized() : await _documentos.EliminarAsync(u, id, ct) ? NoContent() : NotFound(new { error = SinDocumento });

    [HttpGet("documentos/{id:guid}/pdf")]
    public async Task<IActionResult> DocumentoPdf(Guid id, [FromQuery] int? version, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _documentos.PdfAsync(u, id, version, ct) is { } r ? File(r.Pdf, "application/pdf", r.Nombre) : NotFound(new { error = SinDocumento });
    }

    [RequierePermiso(ModuloCodigo.Comunicaciones, AccionPermiso.Crear)]
    [HttpPost("documentos/{id:guid}/versiones/{version:int}/comunicado")]
    public Task<IActionResult> DocumentoAComunicado(Guid id, int version, CancellationToken ct)
        => DocumentoAsync(u => _documentos.CrearComunicadoAsync(u, id, version, ct));

    [RequierePermiso(ModuloCodigo.Documentos, AccionPermiso.Crear)]
    [HttpPost("documentos/{id:guid}/versiones/{version:int}/expedientes")]
    public Task<IActionResult> DocumentoAExpedientes(Guid id, int version, CancellationToken ct)
        => DocumentoAsync(u => _documentos.GuardarEnExpedientesAsync(u, id, version, ct));

    private async Task<IActionResult> DocumentoAsync<T>(Func<Guid, Task<T?>> hacer) where T : class
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        try { return await hacer(u) is { } r ? Ok(r) : NotFound(new { error = SinDocumento }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // =============================== widgets ===============================
    // Cada quien ve los suyos, y los datos se consultan con SU token: el rol de quien mira decide que sale.

    private const string SinWidget = "Ese widget no existe o fue eliminado.";

    [HttpGet("widgets")]
    public async Task<ActionResult<IReadOnlyList<PatyWidgetDto>>> Widgets([FromQuery] bool fijados, CancellationToken ct)
        => UsuarioId() is Guid u ? Ok(await _widgets.ListarAsync(u, fijados, ct)) : Unauthorized();

    [HttpGet("widgets/{id:guid}")]
    public async Task<ActionResult<PatyWidgetDto>> Widget(Guid id, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _widgets.ObtenerAsync(u, id, ct) is { } w ? Ok(w) : NotFound(new { error = SinWidget });
    }

    [HttpDelete("widgets/{id:guid}")]
    public async Task<IActionResult> EliminarWidget(Guid id, CancellationToken ct)
        => UsuarioId() is not Guid u ? Unauthorized() : await _widgets.EliminarAsync(u, id, ct) ? NoContent() : NotFound(new { error = SinWidget });

    [HttpGet("widgets/{id:guid}/datos")]
    public async Task<ActionResult<PatyWidgetDatosDto>> WidgetDatos(Guid id, [FromQuery] int? version, [FromQuery] bool refrescar, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u || BearerToken() is not { } token) return Unauthorized();
        return await _widgets.DatosAsync(u, id, version, token, refrescar, ct) is { } d ? Ok(d) : NotFound(new { error = SinWidget });
    }

    /// <summary>MERGE: fijar o quitar del Inicio, orden, o cambiar la vista (crea una version).</summary>
    [HttpPut("widgets/{id:guid}")]
    public async Task<ActionResult<PatyWidgetDto>> ActualizarWidget(Guid id, [FromBody] ActualizarPatyWidgetRequest req, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        try { return await _widgets.ActualizarAsync(u, id, req, ct) is { } w ? Ok(w) : NotFound(new { error = SinWidget }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // =============================== contexto: tools, memoria y adjuntos ===============================

    [HttpGet("contexto")]
    public async Task<ActionResult<PatyContextoDto>> Contexto(CancellationToken ct)
        => UsuarioId() is Guid u ? Ok(await _contexto.ContextoAsync(u, ct)) : Unauthorized();

    [HttpPost("memoria")]
    public async Task<ActionResult<PatyMemoriaDto>> Recordar([FromBody] AgregarPatyMemoriaRequest req, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        try { return Ok(await _contexto.RecordarAsync(u, req.Texto, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("memoria/{id:guid}")]
    public async Task<IActionResult> Olvidar(Guid id, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _contexto.OlvidarAsync(u, id, ct) ? NoContent() : NotFound();
    }

    [HttpPost("conversaciones/{id:guid}/adjuntos")]
    [RequestSizeLimit(PatyContexto.MaxBytesAdjunto + 4 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = PatyContexto.MaxBytesAdjunto + 4 * 1024 * 1024, ValueLengthLimit = 4 * 1024 * 1024)]
    public async Task<ActionResult<PatyAdjuntoDto>> Adjuntar(Guid id, [FromForm] IFormFile? file, [FromForm] string? texto, CancellationToken ct, [FromForm] bool sinTexto = false)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        if (file is null || file.Length == 0) return BadRequest(new { error = "Elige un archivo." });
        if (file.Length > PatyContexto.MaxBytesAdjunto) return BadRequest(new { error = "El archivo pesa m\u00e1s de 25 MB." });
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        try
        {
            return await _contexto.AdjuntarAsync(u, id, file.FileName, file.ContentType ?? "", ms.ToArray(), texto, ct, sinTexto) is { } a
                ? Ok(a) : NotFound(new { error = NoExiste });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("conversaciones/{id:guid}/adjuntos/expediente")]
    public async Task<ActionResult<PatyAdjuntoDto>> AdjuntarExpediente(Guid id, [FromBody] AdjuntarPatyExpedienteRequest req, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        try { return await _contexto.AdjuntarExpedienteAsync(u, id, req.DocumentoId, ct) is { } a ? Ok(a) : NotFound(new { error = NoExiste }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("conversaciones/{id:guid}/adjuntos/{adjuntoId:guid}")]
    public async Task<IActionResult> QuitarAdjunto(Guid id, Guid adjuntoId, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _contexto.QuitarAdjuntoAsync(u, id, adjuntoId, ct) ? NoContent() : NotFound();
    }

    // =============================== conversaciones guardadas (Paty Studio) ===============================
    // Privadas: cada usuario ve y cambia solo las suyas, en la copropiedad activa. Una ajena responde 404.

    private const string NoExiste = "Esa conversaci\u00f3n no existe o fue eliminada.";

    /// <summary>?modulo=tareas = solo las del panel en ese modulo.</summary>
    [HttpGet("conversaciones")]
    public async Task<ActionResult<IReadOnlyList<PatyConversacionDto>>> Conversaciones(CancellationToken ct, [FromQuery] string? modulo = null)
        => UsuarioId() is Guid u ? Ok(await _conversaciones.ListarAsync(u, ct, modulo)) : Unauthorized();

    [HttpGet("conversaciones/{id:guid}")]
    public async Task<ActionResult<PatyConversacionDetalleDto>> Conversacion(Guid id, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _conversaciones.ObtenerAsync(u, id, ct) is { } c ? Ok(c) : NotFound(new { error = NoExiste });
    }

    [HttpPost("conversaciones")]
    public async Task<ActionResult<PatyConversacionDto>> CrearConversacion([FromBody] CrearPatyConversacionRequest req, CancellationToken ct)
        => UsuarioId() is Guid u ? Ok(await _conversaciones.CrearAsync(u, req, ct)) : Unauthorized();

    [HttpPatch("conversaciones/{id:guid}")]
    public async Task<ActionResult<PatyConversacionDto>> ActualizarConversacion(Guid id, [FromBody] ActualizarPatyConversacionRequest req, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        try { return await _conversaciones.ActualizarAsync(u, id, req, ct) is { } c ? Ok(c) : NotFound(new { error = NoExiste }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("conversaciones/{id:guid}")]
    public async Task<IActionResult> EliminarConversacion(Guid id, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _conversaciones.EliminarAsync(u, id, ct) ? NoContent() : NotFound(new { error = NoExiste });
    }

    [HttpPost("conversaciones/{id:guid}/cancelar-propuesta")]
    public async Task<IActionResult> CancelarPropuesta(Guid id, CancellationToken ct)
    {
        if (UsuarioId() is not Guid u) return Unauthorized();
        return await _conversaciones.CancelarPropuestaAsync(u, id, ct) ? NoContent() : Conflict(new { error = "Esa propuesta ya no est\u00e1 pendiente." });
    }

    private async Task<AsistenteConfigDto> ConNombreAsync(AsistenteConfigDto cfg, CancellationToken ct)
        => Guid.TryParse(User.FindFirstValue("persona_id"), out var p) ? cfg with { UsuarioNombre = await _conversaciones.NombreDeAsync(p, ct) } : cfg;

    private Guid? UsuarioId() => Guid.TryParse(User.FindFirstValue("user_id"), out var id) ? id : null;

    private async Task<bool> EsAdminAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId)) return false;
        var rol = await _roles.GetRolActorAsync(personaId, ct, RequiereRolFilter.RolActivo(User));
        return string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase);
    }

    private string? BearerToken()
    {
        var raw = Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        return raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? raw[prefix.Length..].Trim() : null;
    }
}
