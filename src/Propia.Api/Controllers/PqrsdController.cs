using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Microsoft.EntityFrameworkCore;
using Propia.Application.MiCopropiedad;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;

namespace Propia.Api.Controllers;

/// <summary>Endpoints del modulo 2.9 PQRSD y Convivencia (spec v1.0).</summary>
[ApiController]
[Propia.Api.Authorization.ReglaComoErrorClaro]
[Propia.Api.Authorization.UnCasoALaVez]
[Propia.Api.Authorization.ResidenteSoloSusCasos]
[Route("api/pqrsd")]

[Authorize]
public class PqrsdController : ControllerBase
{
    private readonly IPqrsdService _svc;
    private readonly PropiaDbContext _db;
    private readonly IBlobStorage _storage;
    private readonly IPqrsdRespuestaPdfService _respuestaPdf;
    private readonly Propia.Application.Documents.IHtmlToPdfService _htmlToPdf;
    private readonly Propia.Application.Common.IGmailSender _gmail;
    private readonly Propia.Application.InfraestructuraIa.IWhatsAppConnectorService _whatsapp;
    private readonly Propia.Application.Integraciones.IBuzonEnvioService _buzonEnvio;
    public PqrsdController(IPqrsdService svc, PropiaDbContext db, IBlobStorage storage, IPqrsdRespuestaPdfService respuestaPdf,
        Propia.Application.Documents.IHtmlToPdfService htmlToPdf, Propia.Application.Common.IGmailSender gmail,
        Propia.Application.InfraestructuraIa.IWhatsAppConnectorService whatsapp,
        Propia.Application.Integraciones.IBuzonEnvioService buzonEnvio, IPqrsdExpedienteDocumentos expedienteDocs)
    { _svc = svc; _db = db; _storage = storage; _respuestaPdf = respuestaPdf; _htmlToPdf = htmlToPdf; _gmail = gmail; _whatsapp = whatsapp; _buzonEnvio = buzonEnvio; _expedienteDocs = expedienteDocs; }

    private readonly IPqrsdExpedienteDocumentos _expedienteDocs;

    /// <summary>
    /// Refleja los adjuntos nuevos del PQR en su expediente de Documentos (mismo archivo, idempotente). Best-effort:
    /// un fallo aqui no tumba la operacion; el expediente se pone al dia la proxima vez que se abra.
    /// </summary>
    private async Task ReflejarEnExpedienteAsync(Guid pqrsdId, CancellationToken ct)
    {
        try { await _expedienteDocs.SincronizarAsync(pqrsdId, ct); } catch { }
    }

    private const string ArchivoAjeno = "El archivo no es v\u00e1lido. S\u00fabelo de nuevo.";

    private Guid? GetTenantId()
    {
        var raw = User.FindFirstValue("tenant_id");
        return Guid.TryParse(raw, out var g) ? g : null;
    }

    // --- Catalogo ---
    [HttpGet("categorias")]
    public async Task<IActionResult> ListarCategorias(CancellationToken ct) => Ok(await _svc.ListarCategoriasAsync(ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("categorias")]
    public async Task<IActionResult> CrearCategoria([FromBody] CrearCategoriaRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearCategoriaAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("categorias/{id:guid}")]
    public async Task<IActionResult> ActualizarCategoria(Guid id, [FromBody] ActualizarCategoriaRequest req, CancellationToken ct)
        => await _svc.ActualizarCategoriaAsync(id, req, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Eliminar)]
    [HttpDelete("categorias/{id:guid}")]
    public async Task<IActionResult> EliminarCategoria(Guid id, CancellationToken ct)
        => await _svc.EliminarCategoriaAsync(id, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("categorias/restablecer")]
    public async Task<IActionResult> RestablecerCategorias(CancellationToken ct)
        => Ok(new { restablecidas = await _svc.RestablecerCategoriasBaseAsync(ct) });

    [HttpGet("plazos")]
    public async Task<IActionResult> ListarPlazos(CancellationToken ct) => Ok(await _svc.ListarPlazosAsync(ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("plazos/{tipo}")]
    public async Task<IActionResult> ActualizarPlazo(TipoPqrsd tipo, [FromBody] ActualizarPlazoRequest req, CancellationToken ct)
        => await _svc.ActualizarPlazoAsync(tipo, req, ct) ? NoContent() : NotFound();

    /// <summary>Fecha en que venceria un caso radicado hoy con ese plazo en dias habiles (salta festivos).</summary>
    [HttpGet("vencimiento")]
    public async Task<IActionResult> Vencimiento([FromQuery] int dias, [FromServices] Propia.Application.Common.ICalendarioHabilService calendario, CancellationToken ct)
        => Ok(await calendario.SumarDiasHabilesAsync(Propia.Application.Porteria.PorteriaFechas.HoyColombia(), Math.Clamp(dias, 1, 365), ct));

    // --- Tipos configurables (catalogo editable por copropiedad) ---
    [HttpGet("tipos")]
    public async Task<IActionResult> ListarTipos([FromQuery] bool incluirInactivos, CancellationToken ct)
        => Ok(await _svc.ListarTiposAsync(incluirInactivos, ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("tipos")]
    public async Task<IActionResult> CrearTipo([FromBody] GuardarTipoPqrsdRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearTipoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("tipos/{id:guid}")]
    public async Task<IActionResult> ActualizarTipo(Guid id, [FromBody] GuardarTipoPqrsdRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarTipoAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Eliminar)]
    [HttpDelete("tipos/{id:guid}")]
    public async Task<IActionResult> EliminarTipo(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarTipoAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Bandeja + ficha ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("bandeja")]
    public async Task<IActionResult> Bandeja(
        [FromQuery] EstadoPqrsd? estado, [FromQuery] TipoPqrsd? tipo,
        [FromQuery] Guid? categoriaId, [FromQuery] string? q,
        [FromQuery] bool archivados, CancellationToken ct)
        => Ok(await _svc.GetBandejaAsync(estado, tipo, categoriaId, q, archivados, ct,
            HttpContext.Items[ResidenteSoloSusCasosFilter.SoloDe] as Guid?));

    /// <summary>Texto COMPLETO del asunto de los radicados pedidos (la bandeja lo trae resumido a 100). Lo usa la
    /// descarga de la vista tabla. Es lectura: POST solo para no poner cientos de ids en la URL. Tenant por
    /// query filter + RLS; ids ajenos simplemente no vuelven.</summary>
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpPost("descripciones")]
    public async Task<IActionResult> Descripciones([FromBody] List<Guid> ids, CancellationToken ct)
    {
        if (ids is null || ids.Count == 0) return Ok(new Dictionary<Guid, string>());
        var lote = ids.Distinct().Take(10000).ToList();
        var res = await _db.PqrsdExpedientes.AsNoTracking().Where(x => lote.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Descripcion, ct);
        return Ok(res);
    }

    // --- Tablero: columnas (estados) configurables ---
    [HttpGet("estados")]
    public async Task<IActionResult> ListarEstados(CancellationToken ct) => Ok(await _svc.ListarEstadosAsync(ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("estados")]
    public async Task<IActionResult> CrearEstado([FromBody] CrearEstadoPqrsdRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearEstadoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("estados/{id:guid}")]
    public async Task<IActionResult> ActualizarEstado(Guid id, [FromBody] ActualizarEstadoPqrsdRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarEstadoAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Eliminar)]
    [HttpDelete("estados/{id:guid}")]
    public async Task<IActionResult> EliminarEstado(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarEstadoAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("estados/{id:guid}/orden")]
    public async Task<IActionResult> ReordenarEstado(Guid id, [FromQuery] string direccion, CancellationToken ct)
        => await _svc.ReordenarEstadoAsync(id, direccion, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/mover")]
    public async Task<IActionResult> MoverAEstado(Guid id, [FromBody] MoverExpedienteEstadoRequest req, CancellationToken ct)
    {
        try { return await _svc.MoverAEstadoAsync(id, req.EstadoId, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Tablero: campos dinamicos ---
    [HttpGet("campos")]
    public async Task<IActionResult> ListarCampos(CancellationToken ct) => Ok(await _svc.ListarCamposAsync(ct));

    [HttpGet("campos-archivados")]
    public async Task<IActionResult> ListarCamposArchivados(CancellationToken ct) => Ok(await _svc.ListarCamposArchivadosAsync(ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("campos")]
    public async Task<IActionResult> CrearCampo([FromBody] GuardarCampoPqrsdRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearCampoAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("campos/{id:guid}")]
    public async Task<IActionResult> ActualizarCampo(Guid id, [FromBody] GuardarCampoPqrsdRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarCampoAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Eliminar)]
    [HttpDelete("campos/{id:guid}")]
    public async Task<IActionResult> EliminarCampo(Guid id, CancellationToken ct)
        => await _svc.EliminarCampoAsync(id, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("campos/{id:guid}/archivar")]
    public async Task<IActionResult> ArchivarCampo(Guid id, [FromQuery] bool archivar, CancellationToken ct)
    {
        try { return await _svc.SetCampoActivoAsync(id, !archivar, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("campos/{id:guid}/orden")]
    public async Task<IActionResult> ReordenarCampo(Guid id, [FromQuery] string direccion, CancellationToken ct)
        => await _svc.ReordenarCampoAsync(id, direccion, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("campos/{id:guid}/publico")]
    public async Task<IActionResult> SetCampoPublico(Guid id, [FromQuery] bool mostrar, CancellationToken ct)
        => await _svc.SetCampoPublicoAsync(id, mostrar, ct) ? NoContent() : NotFound();

    // --- Endpoints ESTANDAR del selector de campos (prefijo 'pqrsd') ---
    // Preparacion Fase 1 del Selector de Campos: el gestor compartido espera la forma {prefijo}-campos /
    // {prefijo}-campos-valores / {id}/campos (patron de MiCopropiedadController). PQRSD ya tiene sus campos
    // propios en 'campos/*' con otra forma; estos son ADAPTADORES FINOS que delegan en los MISMOS servicios,
    // sin logica nueva. Los 'campos/*' de arriba siguen vivos hasta que la adopcion los retire (sera solo
    // borrar rutas). Los valores por expediente se leen del propio expediente; aqui se exponen en la forma
    // estandar para el render de valores del gestor.
    [HttpGet("pqrsd-campos")]
    public async Task<IActionResult> ListarCamposStd(CancellationToken ct) => Ok(await _svc.ListarCamposAsync(ct));

    [HttpGet("pqrsd-campos-archivados")]
    public async Task<IActionResult> ListarCamposArchivadosStd(CancellationToken ct) => Ok(await _svc.ListarCamposArchivadosAsync(ct));

    // El gestor compartido (ConfigCamposEntidad) envia la forma estandar Crear/ActualizarCampoDefinicionRequest
    // (label, tipo, opciones), NO GuardarCampoPqrsdRequest. El PUT es MERGE: solo label/tipo/opciones.
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("pqrsd-campos")]
    public async Task<IActionResult> CrearCampoStd([FromBody] CrearCampoDefinicionRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearCampoDefAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("pqrsd-campos/{id:guid}")]
    public async Task<IActionResult> ActualizarCampoStd(Guid id, [FromBody] ActualizarCampoDefinicionRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarCampoDefAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Eliminar)]
    [HttpDelete("pqrsd-campos/{id:guid}")]
    public async Task<IActionResult> EliminarCampoStd(Guid id, CancellationToken ct)
        => await _svc.EliminarCampoAsync(id, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("pqrsd-campos/{id:guid}/archivar")]
    public async Task<IActionResult> ArchivarCampoStd(Guid id, [FromQuery] bool archivar, CancellationToken ct)
    {
        try { return await _svc.SetCampoActivoAsync(id, !archivar, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("pqrsd-campos/{id:guid}/orden")]
    public async Task<IActionResult> ReordenarCampoStd(Guid id, [FromQuery] string direccion, CancellationToken ct)
        => await _svc.ReordenarCampoAsync(id, direccion, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("pqrsd-campos/{id:guid}/publico")]
    public async Task<IActionResult> SetCampoPublicoStd(Guid id, [FromQuery] bool mostrar, CancellationToken ct)
        => await _svc.SetCampoPublicoAsync(id, mostrar, ct) ? NoContent() : NotFound();

    // Valores de los campos propios de UN expediente (forma estandar {id}/campos). Delega en el detalle del
    // expediente, que ya los trae; devuelve solo la lista de valores.
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("{id:guid}/campos")]
    public async Task<IActionResult> ListarCamposValoresExpediente(Guid id, CancellationToken ct)
    {
        var det = await _svc.GetExpedienteAsync(id, ct);
        if (det is null) return NotFound();
        return Ok(det.Campos ?? new List<PqrsdCampoValorDto>());
    }

    // --- Config del formulario publico (campos opcionales visibles) ---
    [HttpGet("formulario-config")]
    public async Task<IActionResult> GetFormularioConfig(CancellationToken ct) => Ok(await _svc.GetFormularioPublicoConfigAsync(ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("formulario-config")]
    public async Task<IActionResult> GuardarFormularioConfig([FromBody] PqrsdFormularioPublicoConfigDto req, CancellationToken ct)
    {
        try { return await _svc.GuardarFormularioPublicoConfigAsync(req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Config: envio de respuestas por WhatsApp (plantilla aprobada + linea) ---
    [HttpGet("config/whatsapp")]
    public async Task<IActionResult> GetWhatsAppCfg(CancellationToken ct) => Ok(await _svc.GetWhatsAppConfigAsync(ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("config/whatsapp")]
    public async Task<IActionResult> GuardarWhatsAppCfg([FromBody] PqrsdWhatsAppConfigDto req, CancellationToken ct)
    {
        try { return await _svc.GuardarWhatsAppConfigAsync(req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // Lineas WhatsApp conectadas de la copropiedad (para elegir desde donde enviar).
    [HttpGet("config/whatsapp/lineas")]
    public async Task<IActionResult> GetWhatsAppLineas(CancellationToken ct)
        => Ok(await _db.WhatsAppLines.AsNoTracking()
            .OrderBy(l => l.InstanceName)
            .Select(l => new { id = l.Id, nombre = l.InstanceName, telefono = l.PhoneNumber, conectada = l.Status == Propia.Domain.Enums.WhatsAppLineStatus.Connected })
            .ToListAsync(ct));

    // --- Config: consecutivos de radicado (expediente y respuesta) ---
    [HttpGet("config/consecutivos")]
    public async Task<IActionResult> GetConsecutivos(CancellationToken ct) => Ok(await _svc.GetConsecutivoConfigAsync(ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("config/consecutivos")]
    public async Task<IActionResult> GuardarConsecutivos([FromBody] PqrsdConsecutivoConfigDto req, CancellationToken ct)
    {
        try { return await _svc.GuardarConsecutivoConfigAsync(req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetExpediente(Guid id, CancellationToken ct)
    {
        var dto = await _svc.GetExpedienteAsync(id, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    /// <summary>
    /// Expediente del PQR en el modulo de Documentos (carpeta del PQR + subcarpetas de la plantilla con su permiso
    /// para el solicitante). Lo crea la primera vez que se pide (idempotente). Mismo permiso que el detalle.
    /// </summary>
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("{id:guid}/expediente-documentos")]
    public async Task<IActionResult> ExpedienteDocumentos(Guid id, CancellationToken ct)
    {
        var dto = await _expedienteDocs.AsegurarAsync(id, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // --- Config: tablero destino de las tareas creadas desde PQRSD ---
    [HttpGet("config/tablero-tareas")]
    public async Task<IActionResult> ObtenerTableroTareas(CancellationToken ct)
        => Ok(new { tableroId = await _svc.ObtenerTableroTareasConfigAsync(ct) });

    // Id del tablero PQRSD garantizado (crea el default si hace falta). Lo usa el componente TableroTareas
    // embebido en el modal para cargar las tareas del expediente.
    [HttpGet("tablero-tareas-id")]
    public async Task<IActionResult> ObtenerTableroPqrsdId(CancellationToken ct)
        => Ok(new { tableroId = await _svc.ObtenerTableroPqrsdIdAsync(ct) });
    public record GuardarTableroTareasRequest(Guid? TableroId);
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("config/tablero-tareas")]
    public async Task<IActionResult> GuardarTableroTareas([FromBody] GuardarTableroTareasRequest req, CancellationToken ct)
    {
        try { await _svc.GuardarTableroTareasConfigAsync(req.TableroId, ct); return NoContent(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Radicacion ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost]
    public async Task<IActionResult> Radicar([FromBody] RadicarPqrsdRequest req, CancellationToken ct)
    {
        try
        {
            await _svc.ValidarSolicitanteAsync(req.RadicadorPersonaId, ct);   // personas es global
            if (req.Adjuntos?.Any(a => a is not null && !PqrsdReglas.EsAdjuntoPropio(a.UrlStorage, GetTenantId())) == true)
                return BadRequest(new { error = ArchivoAjeno });
            var dto = await _svc.RadicarAsync(req, ct);
            if (req.Adjuntos is { Count: > 0 }) await ReflejarEnExpedienteAsync(dto.Id, ct);
            return Created("", dto);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Vista del residente ---
    [HttpGet("mis-pqrsd")]
    public async Task<IActionResult> MisPqrsd(CancellationToken ct) => Ok(await _svc.ListarMisPqrsdAsync(ct));

    // --- El caso como lo ve quien lo radico (lo mismo que su enlace de seguimiento), entrando con su usuario ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("{id:guid}/mi-seguimiento")]
    public async Task<IActionResult> MiSeguimiento(Guid id, CancellationToken ct)
    {
        if (GetTenantId() is not { } tenantId || await TokenSiEsMioAsync(id, ct) is not { } token) return NotFound();
        var dto = await _svc.GetSeguimientoPublicoAsync(tenantId, token, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/mi-seguimiento/documentos")]
    [RequestSizeLimit(27_000_000)]
    public async Task<IActionResult> SubirMiDocumento(Guid id, IFormFile file, CancellationToken ct)
    {
        if (GetTenantId() is not { } tenantId || await TokenSiEsMioAsync(id, ct) is not { } token) return NotFound();
        if (await Propia.Api.Security.AdjuntoPqrsdValidation.ValidarAsync(file, ct) is { } err) return BadRequest(new { error = err });
        try
        {
            await using var stream = file.OpenReadStream();
            if (await _svc.SubirDesdeSeguimientoAsync(tenantId, token, PqrsdReglas.NombreArchivoSeguro(file.FileName),
                string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType, file.Length, stream, ct) is null) return NotFound();
            await ReflejarEnExpedienteAsync(id, ct);
            return Ok(await _svc.GetSeguimientoPublicoAsync(tenantId, token, ct));
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    private async Task<Guid?> TokenSiEsMioAsync(Guid id, CancellationToken ct)
        => Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId)
            && await _db.PqrsdExpedientes.AsNoTracking().AnyAsync(e => e.Id == id && e.RadicadorPersonaId == personaId, ct)
            ? await _svc.ObtenerOCrearShareTokenAsync(id, ct) : null;

    [HttpGet("mis-unidades")]
    public async Task<IActionResult> MisUnidades(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId)) return Ok(Array.Empty<PqrsdMiUnidadDto>());
        var unidades = await _db.UnidadPersonas.AsNoTracking()
            .Where(u => u.PersonaId == personaId && u.Activo && u.Unidad != null)
            .Select(u => new { u.UnidadId, u.Unidad!.Numero })
            .Distinct().ToListAsync(ct);
        return Ok(unidades.Select(u => new PqrsdMiUnidadDto(u.UnidadId, u.Numero)).OrderBy(u => u.Nombre).ToList());
    }

    // --- Ciclo de gestion ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/tomar")]
    public async Task<IActionResult> Tomar(Guid id, [FromBody] TomarExpedienteRequest req, CancellationToken ct)
        => await _svc.TomarExpedienteAsync(id, req, ct) ? NoContent() : NotFound();

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/responder")]
    public async Task<IActionResult> Responder(Guid id, [FromBody] ResponderExpedienteRequest req, CancellationToken ct)
    {
        try
        {
            var ok = await _svc.ResponderAsync(id, req, ct);
            if (!ok) return NotFound();
            // Genera el PDF de la respuesta y lo adjunta (compartido por defecto: es la respuesta oficial).
            await GenerarAdjuntoRespuestaPdfAsync(id, req.Texto, ct);
            return NoContent();
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // Genera el PDF de la respuesta, lo sube al blob y crea el PqrsdAdjunto marcado como compartido.
    // No aborta la respuesta si el PDF falla (best-effort): la respuesta legal ya quedo guardada.
    private async Task GenerarAdjuntoRespuestaPdfAsync(Guid id, string texto, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return;
        try
        {
            var pdf = await _respuestaPdf.GenerarRespuestaPdfAsync(id, texto, ct);
            if (pdf is null) return;

            var key = $"tenants/{tenantId:N}/pqrsd/{id:N}/{Guid.NewGuid():N}.pdf";
            await using var stream = new System.IO.MemoryStream(pdf.Value.Pdf);
            var url = await _storage.UploadAsync(key, stream, "application/pdf", ct);

            var uid = Guid.TryParse(User.FindFirstValue("user_id"), out var u) ? u : Guid.Empty;
            _db.PqrsdAdjuntos.Add(new PqrsdAdjunto
            {
                ExpedienteId = id,
                NombreArchivo = pdf.Value.FileName,
                TipoMime = "application/pdf",
                TamanioBytes = pdf.Value.Pdf.LongLength,
                UrlStorage = url,
                SubidoPorUsuarioId = uid,
                Texto = "Respuesta oficial (PDF generado autom\u00e1ticamente)",
                Compartido = true
            });
            await _db.SaveChangesAsync(ct);
            await ReflejarEnExpedienteAsync(id, ct);
        }
        catch { /* best-effort: el PDF es un complemento, no debe tumbar la respuesta */ }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/inconformidad")]
    public async Task<IActionResult> Inconformidad(Guid id, [FromBody] ManifestarInconformidadRequest req, CancellationToken ct)
    {
        try { return await _svc.ManifestarInconformidadAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Aprobar)]
    [HttpPut("{id:guid}/cerrar")]
    public async Task<IActionResult> Cerrar(Guid id, [FromBody] CerrarDefinitivoRequest req, CancellationToken ct)
    {
        try { return await _svc.CerrarDefinitivoAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Tutela ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/tutela")]
    public async Task<IActionResult> ActivarTutela(Guid id, [FromBody] ActivarTutelaRequest req, CancellationToken ct)
    {
        try { return await _svc.ActivarTutelaAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Prorroga (ampliacion de plazo con motivo, queda en la traza) ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/prorroga")]
    public async Task<IActionResult> Prorrogar(Guid id, [FromBody] AmpliarPlazoRequest req, CancellationToken ct)
    {
        try { return await _svc.AmpliarPlazoAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Archivar / actualizar expediente ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/archivar")]
    public async Task<IActionResult> Archivar(Guid id, [FromQuery] bool archivar, CancellationToken ct)
    {
        try { return await _svc.ArchivarExpedienteAsync(id, archivar, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>A quien se le puede asignar un caso (usuarios activos, con la marca de si su rol abre PQRSD).</summary>
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("responsables")]
    public async Task<IActionResult> Responsables(CancellationToken ct) => Ok(await _svc.ListarResponsablesAsync(ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/actualizar")]
    public async Task<IActionResult> Actualizar(Guid id, [FromBody] ActualizarExpedienteRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarExpedienteAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/actividad")]
    public async Task<IActionResult> ReportarActividad(Guid id, [FromBody] ReportarActividadPqrsdRequest req, CancellationToken ct)
    {
        try { var dto = await _svc.ReportarActividadAsync(id, req, ct); return dto is null ? NotFound() : Created("", dto); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/generar-tarea")]
    public async Task<IActionResult> GenerarTarea(Guid id, CancellationToken ct)
    {
        try { var tid = await _svc.GenerarTareaAsync(id, ct); return tid is null ? NotFound() : Ok(new { tareaId = tid }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Comite ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/comite")]
    public async Task<IActionResult> EscalarAComite(Guid id, [FromBody] EscalarAComiteRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.EscalarAComiteAsync(id, req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("comite/{sesionId:guid}/registrar")]
    public async Task<IActionResult> RegistrarSesionComite(Guid sesionId, [FromBody] RegistrarSesionComiteRequest req, CancellationToken ct)
    {
        try { return await _svc.RegistrarSesionComiteAsync(sesionId, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // --- Contexto humano del expediente: unidad asignada + propietario/residente/etc con contacto ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("{id:guid}/contexto")]
    public async Task<IActionResult> GetContexto(Guid id, CancellationToken ct)
    {
        var exp = await _db.PqrsdExpedientes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (exp is null) return NotFound();

        // G-10: este contexto se deriva ENTERO del radicador (su unidad y las personas de esa unidad), asi que
        // revelarlo de-anonimizaria una denuncia con identidad reservada. Cuando hay reserva se devuelve contexto
        // VACIO, para TODOS (misma regla de presentacion que GetExpedienteAsync, que oculta nombre/id del
        // radicador sin excepcion de rol: PqrsdService.BandejaYRadicacion.cs). El Admin/gestor sigue gestionando
        // el caso por los endpoints de contenido (detalle, respuestas, adjuntos), que no dependen de la identidad.
        if (exp.IdentidadReservada)
            return Ok(new PqrsdContextoDto(
                new PqrsdContextoUnidadDto(null, null, null, null, null),
                new List<PqrsdContextoPersonaDto>()));

        // Buscar UnidadPersona donde PersonaId = RadicadorPersonaId. Tomo la primera asociacion como "unidad del expediente".
        var unidadPersona = await (from up in _db.UnidadPersonas.AsNoTracking()
                                   join u in _db.UnidadesPrivadas.AsNoTracking() on up.UnidadId equals u.Id
                                   where up.PersonaId == exp.RadicadorPersonaId
                                   select new { up.UnidadId, u.Numero, u.Piso, u.Tipo, u.CoeficientePropiedad })
                                  .FirstOrDefaultAsync(ct);

        PqrsdContextoUnidadDto unidadDto;
        IReadOnlyList<PqrsdContextoPersonaDto> personasDto = new List<PqrsdContextoPersonaDto>();

        if (unidadPersona is not null)
        {
            unidadDto = new PqrsdContextoUnidadDto(
                unidadPersona.UnidadId, unidadPersona.Numero,
                unidadPersona.Piso, unidadPersona.Tipo.ToString(), unidadPersona.CoeficientePropiedad);

            // Todas las personas de esa unidad con sus datos
            personasDto = await (from up in _db.UnidadPersonas.AsNoTracking()
                                 join p in _db.Personas.AsNoTracking() on up.PersonaId equals p.Id
                                 where up.UnidadId == unidadPersona.UnidadId
                                 select new PqrsdContextoPersonaDto(
                                     p.Id,
                                     (p.Nombres + " " + p.Apellidos).Trim(),
                                     p.Documento, p.Email, p.Telefono,
                                     up.Rol.ToString(),
                                     p.Id == exp.RadicadorPersonaId))
                                .ToListAsync(ct);
        }
        else
        {
            unidadDto = new PqrsdContextoUnidadDto(null, null, null, null, null);
            // Aun sin unidad asociada, devolver al menos el radicador
            var rad = await _db.Personas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == exp.RadicadorPersonaId, ct);
            if (rad is not null)
            {
                personasDto = new List<PqrsdContextoPersonaDto>
                {
                    new(rad.Id, (rad.Nombres + " " + rad.Apellidos).Trim(),
                        rad.Documento, rad.Email, rad.Telefono, "Radicador", true)
                };
            }
        }

        return Ok(new PqrsdContextoDto(unidadDto, personasDto));
    }

    // --- Agregar adjunto despues de la radicacion (admin adjunta evidencias/documentos) ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/adjuntos")]
    public async Task<IActionResult> AgregarAdjunto(Guid id, [FromBody] AgregarAdjuntoPqrsdRequest req, CancellationToken ct)
    {
        var exp = await _db.PqrsdExpedientes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (exp is null) return NotFound();
        if (string.IsNullOrWhiteSpace(req.NombreArchivo)) return BadRequest(new { error = "Falta el nombre del archivo." });
        if (!PqrsdReglas.EsAdjuntoPropio(req.UrlStorage, GetTenantId())) return BadRequest(new { error = ArchivoAjeno });
        var uid2 = Guid.TryParse(User.FindFirstValue("user_id"), out var u2) ? u2 : Guid.Empty;
        var adj = new PqrsdAdjunto
        {
            ExpedienteId = id,
            NombreArchivo = PqrsdReglas.NombreArchivoSeguro(req.NombreArchivo),
            TipoMime = req.TipoMime,
            TamanioBytes = req.TamanioBytes,
            UrlStorage = req.UrlStorage,
            SubidoPorUsuarioId = uid2
        };
        _db.PqrsdAdjuntos.Add(adj);
        await _db.SaveChangesAsync(ct);
        await ReflejarEnExpedienteAsync(id, ct);
        var nombre2 = await _svc.NombreUsuarioAsync(uid2, ct);
        return Created("", new PqrsdAdjuntoDto(adj.Id, adj.NombreArchivo, adj.TipoMime, adj.TamanioBytes, adj.UrlStorage, adj.CreatedAt,
            nombre2, uid2 == Guid.Empty ? null : uid2, adj.Texto));
    }

    // --- Subir el binario de un adjunto (documentos e imagenes) y registrarlo ---
    // Acepta un caption opcional 'texto' para el chat de actividad (burbuja con imagen/archivo + texto).
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/adjuntos/upload")]
    [RequestSizeLimit(27_000_000)]
    public async Task<IActionResult> SubirAdjuntoBinario(Guid id, IFormFile file, [FromForm] string? texto, [FromForm] Guid? respuestaId, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "no_active_tenant" });
        var exp = await _db.PqrsdExpedientes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (exp is null) return NotFound();

        // G-05 / spec 14 + S-09: formato (lista blanca) + 25 MB por archivo + firma real (magic bytes).
        var errAdj = await Propia.Api.Security.AdjuntoPqrsdValidation.ValidarAsync(file, ct);
        if (errAdj is not null) return BadRequest(new { error = errAdj });
        // spec 14: maximo 5 adjuntos propios del expediente (los de una respuesta oficial no cuentan).
        if (respuestaId is null)
        {
            var actuales = await _db.PqrsdAdjuntos.CountAsync(a => a.ExpedienteId == id && a.RespuestaId == null
                && a.Texto != PqrsdReglas.EnviadoDesdeLink, ct);   // lo que manda el solicitante no gasta el cupo del equipo
            if (actuales >= Propia.Api.Security.AdjuntoPqrsdValidation.MaxPorExpediente)
                return BadRequest(new { error = "El m\u00e1ximo es de 5 archivos por caso. Borra alguno para poder subir otro." });
        }

        var ext = System.IO.Path.GetExtension(file.FileName);
        var key = $"tenants/{tenantId:N}/pqrsd/{id:N}/{Guid.NewGuid():N}{ext}";
        await using var stream = file.OpenReadStream();
        // URL relativa al mismo origen (convencion host unificado: nunca absolutizar).
        var url = await _storage.UploadAsync(key, stream, file.ContentType ?? "application/octet-stream", ct);

        var uid = Guid.TryParse(User.FindFirstValue("user_id"), out var u) ? u : Guid.Empty;
        var adj = new PqrsdAdjunto
        {
            ExpedienteId = id,
            NombreArchivo = PqrsdReglas.NombreArchivoSeguro(file.FileName),
            TipoMime = file.ContentType ?? "application/octet-stream",
            TamanioBytes = file.Length,
            UrlStorage = url,
            SubidoPorUsuarioId = uid,
            Texto = string.IsNullOrWhiteSpace(texto) ? null : texto.Trim(),
            RespuestaId = respuestaId
        };
        _db.PqrsdAdjuntos.Add(adj);
        await _db.SaveChangesAsync(ct);
        await ReflejarEnExpedienteAsync(id, ct);
        await _svc.NotificarMencionComentarioAsync(id, texto, ct);

        var nombre = await _svc.NombreUsuarioAsync(uid, ct);
        return Created("", new PqrsdAdjuntoDto(adj.Id, adj.NombreArchivo, adj.TipoMime, adj.TamanioBytes, adj.UrlStorage, adj.CreatedAt,
            nombre, uid == Guid.Empty ? null : uid, adj.Texto));
    }

    // --- Eliminar un adjunto ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Eliminar)]
    [HttpDelete("{id:guid}/adjuntos/{adjuntoId:guid}")]
    public async Task<IActionResult> EliminarAdjunto(Guid id, Guid adjuntoId, CancellationToken ct)
    {
        var adj = await _db.PqrsdAdjuntos.FirstOrDefaultAsync(a => a.Id == adjuntoId && a.ExpedienteId == id, ct);
        if (adj is null) return NotFound();
        _db.PqrsdAdjuntos.Remove(adj);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    // --- Marcar/desmarcar un adjunto como compartido en el link publico de seguimiento ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/adjuntos/{adjuntoId:guid}/compartir")]
    public async Task<IActionResult> CompartirAdjunto(Guid id, Guid adjuntoId, [FromBody] CompartirAdjuntoRequest req, CancellationToken ct)
        => await _svc.SetAdjuntoCompartidoAsync(id, adjuntoId, req.Compartido, ct) ? NoContent() : NotFound();

    // --- Obtener/crear el token del link publico de seguimiento del expediente ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/compartir")]
    public async Task<IActionResult> CompartirSeguimiento(Guid id, CancellationToken ct)
    {
        var token = await _svc.ObtenerOCrearShareTokenAsync(id, ct);
        return token is null ? NotFound() : Ok(new PqrsdShareLinkDto(token.Value));
    }

    // --- Enviar el link de seguimiento por correo al solicitante (sale por el buzon de PQRSD o por Gmail) ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/compartir/enviar")]
    public async Task<IActionResult> EnviarSeguimiento(Guid id, [FromBody] EnviarSeguimientoRequest req, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return Unauthorized();
        var x = await (from e in _db.PqrsdExpedientes.AsNoTracking()
                       join p in _db.Personas.AsNoTracking() on e.RadicadorPersonaId equals p.Id
                       where e.Id == id
                       select new { e.NumeroRadicado, e.IdentidadReservada, p.Email }).FirstOrDefaultAsync(ct);
        if (x is null) return NotFound();
        if (string.IsNullOrWhiteSpace(x.Email))
            return BadRequest(new { error = "El solicitante no tiene correo registrado. Copia el enlace y m\u00e1ndaselo por otro medio." });
        var token = await _svc.ObtenerOCrearShareTokenAsync(id, ct);
        if (token is null) return NotFound();
        var baseUrl = (req?.BaseUrl ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
            return BadRequest(new { error = "Direcci\u00f3n inv\u00e1lida." });
        var link = System.Net.WebUtility.HtmlEncode($"{baseUrl}/pqr-seguimiento/{tenantId}/{token}");
        var asunto = $"Seguimiento de su solicitud {x.NumeroRadicado}";
        var cuerpo = "<html><body style=\"font-family:Arial,Helvetica,sans-serif;font-size:14px;color:#1B2A3A;line-height:1.6\">"
            + $"<p>Puede ver c\u00f3mo va su solicitud <strong>{x.NumeroRadicado}</strong> y leer la respuesta aqu\u00ed:</p>"
            + $"<p><a href=\"{link}\">{link}</a></p></body></html>";
        var para = new List<string> { x.Email! };
        var sinAdjuntos = Array.Empty<Propia.Application.Common.CorreoAdjunto>();
        var porBuzon = await _buzonEnvio.EnviarRespuestaPqrsdAsync(null, para, asunto, cuerpo, sinAdjuntos, ct);
        var (ok, error) = porBuzon.HayBuzon ? (porBuzon.Ok, porBuzon.Error) : await EnviarPorGmailSinAdjuntoAsync(tenantId.Value, para, asunto, cuerpo, ct);
        // Con identidad reservada no se le muestra al equipo a que correo salio.
        return ok ? Ok(new { para = x.IdentidadReservada ? null : x.Email })
            : BadRequest(new { error = error ?? "No se pudo enviar el correo." });
    }

    private async Task<(bool Ok, string? Error)> EnviarPorGmailSinAdjuntoAsync(Guid tenantId, List<string> para, string asunto, string cuerpo, CancellationToken ct)
    {
        var r = await _gmail.SendAsync(tenantId, para, asunto, cuerpo, Array.Empty<Propia.Application.Common.CorreoAdjunto>(), ct);
        return (r.Success, r.Error);
    }

    // --- Regenerar el link publico: el anterior deja de funcionar (antes "Regenerar" devolvia el mismo) ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPost("{id:guid}/compartir/regenerar")]
    public async Task<IActionResult> RegenerarSeguimiento(Guid id, CancellationToken ct)
    {
        var token = await _svc.RegenerarShareTokenAsync(id, ct);
        return token is null ? NotFound() : Ok(new PqrsdShareLinkDto(token.Value));
    }

    // --- Respuestas tipo correo (borradores con editor enriquecido) ---
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("{id:guid}/respuestas")]
    public async Task<IActionResult> ListarRespuestas(Guid id, CancellationToken ct)
        => Ok(await _svc.ListarRespuestasAsync(id, ct));

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/respuestas")]
    public async Task<IActionResult> CrearRespuesta(Guid id, [FromBody] CrearRespuestaBorradorRequest req, CancellationToken ct)
    {
        var dto = await _svc.CrearRespuestaBorradorAsync(id, req, ct);
        return dto is null ? NotFound() : Created("", dto);
    }

    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/respuestas/{respuestaId:guid}")]
    public async Task<IActionResult> ActualizarRespuesta(Guid id, Guid respuestaId, [FromBody] CrearRespuestaBorradorRequest req, CancellationToken ct)
    {
        var dto = await _svc.ActualizarRespuestaBorradorAsync(id, respuestaId, req, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // Archiva/desarchiva una respuesta.
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Editar)]
    [HttpPut("{id:guid}/respuestas/{respuestaId:guid}/archivar")]
    public async Task<IActionResult> ArchivarRespuesta(Guid id, Guid respuestaId, [FromBody] ArchivarRespuestaRequest req, CancellationToken ct)
        => await _svc.ArchivarRespuestaAsync(id, respuestaId, req.Archivar, ct) ? NoContent() : NotFound();

    // Historial de versiones del documento de una respuesta.
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("{id:guid}/respuestas/{respuestaId:guid}/versiones")]
    public async Task<IActionResult> ListarVersionesRespuesta(Guid id, Guid respuestaId, CancellationToken ct)
        => Ok(await _svc.ListarVersionesRespuestaAsync(id, respuestaId, ct));

    // Vista previa del documento oficial (membrete + cuerpo) como HTML. El mismo HTML se renderiza luego a PDF.
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/respuestas/documento-preview")]
    public async Task<IActionResult> PreviewDocumento(Guid id, [FromBody] CrearRespuestaBorradorRequest req, CancellationToken ct)
    {
        var html = await _svc.ComponerDocumentoRespuestaAsync(id, req.CuerpoHtml ?? "", ct);
        return html is null ? NotFound() : Ok(new { html });
    }

    // Genera el PDF oficial (membrete + cuerpo) de una respuesta con Chromium y lo adjunta (compartido).
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/respuestas/{respuestaId:guid}/pdf")]
    public async Task<IActionResult> GenerarPdfRespuesta(Guid id, Guid respuestaId, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return Unauthorized();

        var r = await _db.PqrsdRespuestas.FirstOrDefaultAsync(x => x.Id == respuestaId && x.ExpedienteId == id, ct);
        if (r is null) return NotFound();

        var html = await _svc.ComponerDocumentoRespuestaAsync(id, r.CuerpoHtml, ct);
        if (html is null) return NotFound();

        byte[] pdf;
        try { pdf = await _htmlToPdf.RenderAsync(html, ct); }
        catch (Exception) { return StatusCode(500, new { error = "No se pudo generar el PDF." }); }

        var key = $"tenants/{tenantId:N}/pqrsd/{id:N}/{Guid.NewGuid():N}.pdf";
        await using var stream = new System.IO.MemoryStream(pdf);
        var url = await _storage.UploadAsync(key, stream, "application/pdf", ct);

        var uid = Guid.TryParse(User.FindFirstValue("user_id"), out var u) ? u : Guid.Empty;
        var nombre = $"documento-oficial-{(string.IsNullOrWhiteSpace(r.NumeroRadicado) ? respuestaId.ToString("N") : r.NumeroRadicado)}.pdf";
        _db.PqrsdAdjuntos.Add(new PqrsdAdjunto
        {
            ExpedienteId = id,
            RespuestaId = respuestaId,
            NombreArchivo = nombre,
            TipoMime = "application/pdf",
            TamanioBytes = pdf.LongLength,
            UrlStorage = url,
            SubidoPorUsuarioId = uid,
            Texto = TextoPdfOficial,
            Compartido = true
        });
        await _db.SaveChangesAsync(ct);
        await ReflejarEnExpedienteAsync(id, ct);
        return Ok(new { url, nombre });
    }

    /// <param name="BuzonId">Modulo Buzones: buzon desde el que sale el correo (de los que PQRSD tiene para responder);
    /// null = el predeterminado. Si PQRSD no tiene buzones, sale por la conexion Gmail como antes.</param>
    public record EnviarRespuestaRequest(string? SeguimientoBaseUrl, Guid? BuzonId = null);

    private const string TextoPdfOficial = "Documento oficial (PDF con membrete)";
    private const string TextoPdfEnviado = "Respuesta enviada por correo (PDF)";
    // Los proveedores de correo rechazan mensajes de mas de 25 MB; el adjunto crece ~33% al codificarse.
    private const long MaxPesoCorreo = 18L * 1024 * 1024;

    private async Task<(bool Success, string? Error)> EnviarPorGmailAsync(Guid tenantId, List<string> emails, string asunto,
        string cuerpo, IReadOnlyList<Propia.Application.Common.CorreoAdjunto> adjuntos, CancellationToken ct)
    {
        var r = await _gmail.SendAsync(tenantId, emails, asunto, cuerpo, adjuntos, ct);
        return (r.Success, r.Error);
    }

    // Envia la respuesta a sus destinatarios segun el CANAL de cada uno:
    //  - Correo: compone el documento, genera el PDF (Chromium), lo adjunta al correo (Gmail) y al expediente.
    //  - WhatsApp: envia la plantilla aprobada de Meta con el LINK de seguimiento como variable (o texto en Evolution).
    // Marca la respuesta como Enviada si al menos un canal tuvo exito.
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Crear)]
    [HttpPost("{id:guid}/respuestas/{respuestaId:guid}/enviar")]
    public async Task<IActionResult> EnviarRespuesta(Guid id, Guid respuestaId, [FromBody] EnviarRespuestaRequest? req, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return Unauthorized();

        var r = await _db.PqrsdRespuestas.Include(x => x.Destinatarios)
            .FirstOrDefaultAsync(x => x.Id == respuestaId && x.ExpedienteId == id, ct);
        if (r is null) return NotFound();

        var emails = r.Destinatarios.Where(d => d.EnviarCorreo && !string.IsNullOrWhiteSpace(d.Email))
            .Select(d => d.Email).Distinct().ToList();
        var wapp = r.Destinatarios.Where(d => d.EnviarWhatsApp && !string.IsNullOrWhiteSpace(d.Telefono)).ToList();
        if (emails.Count == 0 && wapp.Count == 0)
            return BadRequest(new { error = "Agrega al menos un destinatario (correo o WhatsApp)." });

        // Una plantilla sin terminar no le puede llegar al solicitante.
        var hueco = PqrsdReglas.EspacioSinLlenar(r.CuerpoHtml);
        if (hueco is not null)
            return BadRequest(new { error = $"La carta todav\u00eda tiene un espacio sin llenar: {hueco}. Ed\u00edtala antes de enviarla." });

        var exp = await _db.PqrsdExpedientes.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);
        var radicado = exp?.NumeroRadicado ?? "";
        // Archivos que el equipo le puso a ESTA respuesta (los PDF generados se vuelven a armar abajo).
        var propios = await _db.PqrsdAdjuntos.Where(a => a.ExpedienteId == id && a.RespuestaId == respuestaId
            && a.Texto != TextoPdfOficial && a.Texto != TextoPdfEnviado).ToListAsync(ct);
        var uid = Guid.TryParse(User.FindFirstValue("user_id"), out var u) ? u : Guid.Empty;

        var errores = new List<string>();
        int enviadosCorreo = 0, enviadosWa = 0;

        // ----- Canal correo (Gmail + PDF) -----
        if (emails.Count > 0)
        {
            var html = await _svc.ComponerDocumentoRespuestaAsync(id, r.CuerpoHtml, ct);
            if (html is null) return NotFound();
            byte[] pdf;
            try { pdf = await _htmlToPdf.RenderAsync(html, ct); }
            catch (Exception) { return StatusCode(500, new { error = "No se pudo generar el PDF." }); }

            var asunto = string.IsNullOrWhiteSpace(r.Asunto) ? $"Respuesta a su PQRSD {radicado}".Trim() : r.Asunto!;
            var cuerpo = "<html><body style=\"font-family:Arial,Helvetica,sans-serif;font-size:14px;color:#1B2A3A;line-height:1.6\">"
                         + r.CuerpoHtml
                         + "<hr style=\"border:0;border-top:1px solid #E4E9EF;margin:18px 0\">"
                         + "<p style=\"font-size:12px;color:#63748A\">Se adjunta el documento oficial en PDF.</p>"
                         + "</body></html>";
            var adjPdf = new Propia.Application.Common.CorreoAdjunto($"respuesta-{radicado}.pdf", "application/pdf", pdf);

            var adjuntos = new List<Propia.Application.Common.CorreoAdjunto> { adjPdf };
            var peso = pdf.LongLength;
            foreach (var a in propios)
            {
                var llave = Propia.Infrastructure.Pqrsd.PqrsdExpedienteDocumentosService.KeyDeUrl(a.UrlStorage);
                byte[]? bytes = null;
                if (llave is not null && peso + a.TamanioBytes <= MaxPesoCorreo)
                    try { bytes = await _storage.DownloadAsync(llave, ct); } catch { bytes = null; }
                if (bytes is null)
                {
                    errores.Add($"Correo: {a.NombreArchivo} no cupo en el correo; el solicitante lo ve en su enlace de seguimiento.");
                    continue;
                }
                peso += bytes.LongLength;
                adjuntos.Add(new Propia.Application.Common.CorreoAdjunto(a.NombreArchivo,
                    string.IsNullOrWhiteSpace(a.TipoMime) ? "application/octet-stream" : a.TipoMime, bytes));
            }

            // Modulo Buzones: si PQRSD eligio buzones para responder, sale por el buzon (SMTP de esa cuenta); si no, Gmail.
            var porBuzon = await _buzonEnvio.EnviarRespuestaPqrsdAsync(req?.BuzonId, emails, asunto, cuerpo, adjuntos, ct);
            var envio = porBuzon.HayBuzon
                ? (Success: porBuzon.Ok, Error: porBuzon.Error)
                : await EnviarPorGmailAsync(tenantId.Value, emails, asunto, cuerpo, adjuntos, ct);
            if (envio.Success)
            {
                enviadosCorreo = emails.Count;
                var key = $"tenants/{tenantId:N}/pqrsd/{id:N}/{Guid.NewGuid():N}.pdf";
                await using var stream = new System.IO.MemoryStream(pdf);
                var url = await _storage.UploadAsync(key, stream, "application/pdf", ct);
                _db.PqrsdAdjuntos.Add(new PqrsdAdjunto
                {
                    ExpedienteId = id,
                    RespuestaId = respuestaId,
                    NombreArchivo = $"respuesta-{radicado}.pdf",
                    TipoMime = "application/pdf",
                    TamanioBytes = pdf.LongLength,
                    UrlStorage = url,
                    SubidoPorUsuarioId = uid,
                    Texto = TextoPdfEnviado,
                    Compartido = true
                });
            }
            else errores.Add("Correo: " + (envio.Error ?? "no se pudo enviar."));
        }

        // ----- Canal WhatsApp (plantilla aprobada con el link de seguimiento) -----
        // Todo el bloque es tolerante a fallos: un problema de WhatsApp NO debe tumbar el envio por correo.
        if (wapp.Count > 0)
        {
            try
            {
                var waCfg = await _svc.GetWhatsAppConfigAsync(ct);
                var lineId = waCfg.LineaId ?? await _db.WhatsAppLines.AsNoTracking()
                    .Where(l => l.Status == Propia.Domain.Enums.WhatsAppLineStatus.Connected)
                    .Select(l => (Guid?)l.Id).FirstOrDefaultAsync(ct);
                if (lineId is null)
                    errores.Add("WhatsApp: no hay una l\u00ednea de WhatsApp conectada. Con\u00e9ctala en Canales o el\u00edgela en Configurar PQRSD > WhatsApp.");
                else
                {
                    // Link publico de seguimiento (la Web pasa su base URL; fallback a la del request).
                    var token = await _svc.ObtenerOCrearShareTokenAsync(id, ct);
                    var baseUrl = (req?.SeguimientoBaseUrl ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');
                    var link = token is null ? baseUrl : $"{baseUrl}/pqr-seguimiento/{tenantId}/{token}";
                    var fallback = $"Respuesta a su PQRSD {radicado}. Consulte el detalle aqu\u00ed: {link}";

                    foreach (var d in wapp)
                    {
                        try
                        {
                            var res = await _whatsapp.SendTemplateAsync(lineId.Value, d.Telefono!, waCfg.PlantillaNombre ?? "",
                                waCfg.PlantillaIdioma, new[] { link }, fallback, ct);
                            if (res.Ok) enviadosWa++;
                            else errores.Add($"WhatsApp ({d.Telefono}): {res.Error ?? "no se pudo enviar."}");
                        }
                        catch (Exception ex) { errores.Add($"WhatsApp ({d.Telefono}): {ex.Message}"); }
                    }
                }
            }
            catch (Exception ex) { errores.Add("WhatsApp: " + ex.Message); }
        }

        if (enviadosCorreo == 0 && enviadosWa == 0)
            return BadRequest(new { error = string.Join(" | ", errores.DefaultIfEmpty("No se pudo enviar la respuesta.")) });

        // Lo que acompana la carta ya es del solicitante: se ve tambien en su enlace de seguimiento.
        foreach (var a in propios) a.Compartido = true;

        // G-07: enviar la respuesta oficial pasa el expediente a Respondida (o lo cierra si ya hubo
        // inconformidad), fija RespuestaAdminAt y registra historial. Sin esto el expediente se quedaba
        // En gestion: la ventana de inconformidad nunca arrancaba y el cierre nocturno no veia el caso.
        // H-2: el envio (correo/WhatsApp) ya ocurrio arriba y no se puede deshacer; estas dos escrituras
        // en BD -marcar Enviada y la transicion a Respondida- van en UNA transaccion: o las dos, o ninguna.
        // Si la transicion fallara, revertimos ambas (no dejamos "Enviada + En gestion") y avisamos que el
        // correo si salio pero el estado no cambio, para que no se reenvie a ciegas.
        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            r.Enviada = true;
            r.EnviadaAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await _svc.MarcarRespondidaAsync(id, r.CuerpoHtml, ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            return StatusCode(500, new
            {
                error = "La respuesta s\u00ed se envi\u00f3 a los destinatarios, pero no se pudo actualizar el estado del " +
                        "expediente. No la reenv\u00edes: el estado qued\u00f3 sin cambiar; avisa a soporte para completarlo.",
                detalle = ex.Message,
                enviadosCorreo,
                enviadosWhatsapp = enviadosWa
            });
        }

        if (enviadosCorreo > 0) await ReflejarEnExpedienteAsync(id, ct);
        return Ok(new { enviadosCorreo, enviadosWhatsapp = enviadosWa, errores });
    }

    // --- Plantillas de respuesta: el catalogo vive en /api/plantillas?categoria=pqrsd (PlantillasController) ---
    // Devuelve el cuerpo de la plantilla con los tokens ya reemplazados por los datos del expediente.
    [RequierePermiso(ModuloCodigo.Pqrs, AccionPermiso.Ver)]
    [HttpGet("{id:guid}/plantillas/{plantillaId:guid}/resuelta")]
    public async Task<IActionResult> ResolverPlantilla(Guid id, Guid plantillaId, CancellationToken ct)
    {
        var html = await _svc.ResolverPlantillaAsync(id, plantillaId, ct);
        return html is null ? NotFound() : Ok(new { html });
    }
}

/// <summary>Body para alternar el flag de adjunto compartido.</summary>
public record CompartirAdjuntoRequest(bool Compartido);
