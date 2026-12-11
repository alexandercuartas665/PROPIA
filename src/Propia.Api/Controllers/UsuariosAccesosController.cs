using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;

namespace Propia.Api.Controllers;

/// <summary>
/// Endpoints del modulo 2.5 Usuarios, Roles y Accesos (spec v1.0).
/// Gestion de bandeja, invitaciones (incluye endpoint publico de aceptar) y roles+permisos.
/// </summary>
[ApiController]
[Route("api/usuarios")]
[Authorize]
[RequierePermiso(ModuloCodigo.UsuariosAccesos, AccionPermiso.Ver)]  // P0: requiere permiso en la matriz de roles (Admin siempre pasa)
public class UsuariosAccesosController : ControllerBase
{
    private readonly IUsuariosService _svc;
    private readonly Propia.Application.MiCopropiedad.IPlantillasService _plantillas;

    public UsuariosAccesosController(IUsuariosService svc, Propia.Application.MiCopropiedad.IPlantillasService plantillas)
    {
        _svc = svc;
        _plantillas = plantillas;
    }

    // -------- Carga masiva por plantilla (usuarios en Pendiente, sin invitacion) --------
    private const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet("plantilla")]
    public async Task<IActionResult> DescargarPlantilla(CancellationToken ct)
        => File(await _plantillas.GenerarPlantillaUsuariosAsync(ct), XlsxMime, "plantilla-usuarios-propia.xlsx");

    [RequierePermiso(ModuloCodigo.UsuariosAccesos, AccionPermiso.Crear)]
    [HttpPost("importar")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> Importar([FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "archivo_vacio" });
        try { await using var s = file.OpenReadStream(); return Ok(await _plantillas.ImportarUsuariosAsync(s, ct)); }
        catch (Propia.Infrastructure.MiCopropiedad.ExcelEntradaException ex) { return BadRequest(new { error = "archivo_invalido", detalle = ex.Message }); }
        catch (Exception) { return BadRequest(new { error = "archivo_invalido", detalle = "No se pudo procesar el archivo. Verifica el formato y las columnas." }); }
    }

    // -------- Bandeja --------
    [HttpGet]
    public async Task<IActionResult> ListarUsuarios([FromQuery] EstadoUsuarioTenant? estado, [FromQuery] string? q, CancellationToken ct)
        => Ok(await _svc.ListarUsuariosAsync(estado, q, ct));

    /// <summary>Expediente del usuario en Documentos (lo crea si falta y refleja los adjuntos de la persona). Modo Plano Ola 2.</summary>
    [HttpGet("por-persona/{personaId:guid}/expediente-documentos")]
    public async Task<IActionResult> ExpedienteDocumentos(Guid personaId,
        [FromServices] Propia.Application.Documentos.IUsuarioExpedienteDocumentos expedientes, CancellationToken ct)
        => await expedientes.AsegurarAsync(personaId, ct) is { } e ? Ok(e) : NotFound();

    // -------- Etiquetas de usuario (2.5) --------
    [HttpGet("etiquetas")]
    public async Task<IActionResult> ListarEtiquetas(CancellationToken ct)
        => Ok(await _svc.ListarEtiquetasAsync(ct));

    [HttpPost("etiquetas")]
    public async Task<IActionResult> CrearEtiqueta([FromBody] CrearEtiquetaUsuarioRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearEtiquetaAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("etiquetas/{etiquetaId:guid}")]
    public async Task<IActionResult> ActualizarEtiqueta(Guid etiquetaId, [FromBody] ActualizarEtiquetaUsuarioRequest req, CancellationToken ct)
        => await _svc.ActualizarEtiquetaAsync(etiquetaId, req, ct) ? NoContent() : NotFound();

    [HttpDelete("etiquetas/{etiquetaId:guid}")]
    public async Task<IActionResult> EliminarEtiqueta(Guid etiquetaId, CancellationToken ct)
        => await _svc.EliminarEtiquetaAsync(etiquetaId, ct) ? NoContent() : NotFound();

    [HttpPost("{usuarioTenantId:guid}/etiquetas/{etiquetaId:guid}")]
    public async Task<IActionResult> AsignarEtiqueta(Guid usuarioTenantId, Guid etiquetaId, CancellationToken ct)
        => await _svc.AsignarEtiquetaAsync(usuarioTenantId, etiquetaId, ct) ? NoContent() : NotFound();

    [HttpDelete("{usuarioTenantId:guid}/etiquetas/{etiquetaId:guid}")]
    public async Task<IActionResult> QuitarEtiqueta(Guid usuarioTenantId, Guid etiquetaId, CancellationToken ct)
        => await _svc.QuitarEtiquetaAsync(usuarioTenantId, etiquetaId, ct) ? NoContent() : NotFound();

    // Foto de perfil del usuario (2.5.C): sube y persiste Persona.FotoUrl.
    [HttpPost("{usuarioTenantId:guid}/foto")]
    [RequestSizeLimit(5_500_000)]
    public async Task<IActionResult> SubirFoto(Guid usuarioTenantId, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(new { error = "Archivo vacio." });
        if (file.Length > 5_000_000) return BadRequest(new { error = "Maximo 5 MB." });
        var ext = file.ContentType switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => null
        };
        if (ext is null) return BadRequest(new { error = "Formato no soportado. Usa JPG, PNG o WEBP." });

        await using var stream = file.OpenReadStream();
        var url = await _svc.SubirFotoAsync(usuarioTenantId, stream, file.ContentType, ext, ct);
        return url is null ? NotFound() : Ok(new { url });
    }

    // Registrar al usuario (tercero) en el Directorio del tenant (2.5.E).
    [HttpPost("{usuarioTenantId:guid}/directorio")]
    public async Task<IActionResult> RegistrarEnDirectorio(Guid usuarioTenantId, CancellationToken ct)
    {
        var res = await _svc.RegistrarEnDirectorioAsync(usuarioTenantId, ct);
        return res is null ? NotFound() : Ok(res);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetUsuario(Guid id, CancellationToken ct)
    {
        var dto = await _svc.GetUsuarioDetalleAsync(id, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // -------- Invitaciones --------
    // Acceso de una persona (usuarioTenantId + roles) o 204 si no es usuario. Para la ficha de Residente,
    // que gestiona el rol de acceso de usuarios "solo directorio" ocultos en la bandeja de Usuarios.
    [HttpGet("por-persona/{personaId:guid}")]
    public async Task<IActionResult> PorPersona(Guid personaId, CancellationToken ct)
    {
        var dto = await _svc.GetPorPersonaAsync(personaId, ct);
        return dto is null ? NoContent() : Ok(dto);
    }

    [HttpGet("invitaciones")]
    public async Task<IActionResult> ListarPendientes(CancellationToken ct)
        => Ok(await _svc.ListarPendientesAsync(ct));

    [HttpPost("invitaciones")]
    public async Task<IActionResult> Invitar([FromBody] CrearInvitacionRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.InvitarAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("invitaciones/{id:guid}/reenviar")]
    public async Task<IActionResult> Reenviar(Guid id, CancellationToken ct)
        => await _svc.ReenviarInvitacionAsync(id, ct) ? NoContent() : NotFound();

    [HttpDelete("invitaciones/{id:guid}")]
    public async Task<IActionResult> Cancelar(Guid id, CancellationToken ct)
        => await _svc.CancelarInvitacionAsync(id, ct) ? NoContent() : NotFound();

    // -------- Cambio de rol / revocar --------
    [HttpPut("{id:guid}/rol")]
    public async Task<IActionResult> CambiarRol(Guid id, [FromBody] CambiarRolUsuarioRequest req, CancellationToken ct)
    {
        try { return await _svc.CambiarRolAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // -------- Multi-rol / Cargo (2.5 v2.0): reemplazan el conjunto completo --------
    [HttpPut("{id:guid}/roles")]
    public async Task<IActionResult> ActualizarRoles(Guid id, [FromBody] ActualizarRolesUsuarioRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarRolesAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("{id:guid}/cargos")]
    public async Task<IActionResult> ActualizarCargos(Guid id, [FromBody] ActualizarCargosUsuarioRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarCargosAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // 2.5 v2.0 modal "Editar usuario": editar el celular (Persona.Telefono) resolviendo la Persona desde el usuario.
    [HttpPut("{id:guid}/telefono")]
    public async Task<IActionResult> ActualizarTelefono(Guid id, [FromBody] ActualizarTelefonoUsuarioRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarTelefonoPersonaAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    // 2.5 v2.0: alta -> crea el UsuarioTenant en Pendiente con todos sus roles/cargos.
    [HttpPost("alta")]
    public async Task<IActionResult> CrearEnAlta([FromBody] CrearUsuarioAltaRequest req, CancellationToken ct)
    {
        try { return Ok(new { id = await _svc.CrearUsuarioEnAltaAsync(req, ct) }); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("{id:guid}/revocar")]
    public async Task<IActionResult> Revocar(Guid id, [FromBody] RevocarAccesoRequest req, CancellationToken ct)
    {
        try { return await _svc.RevocarAccesoAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    /// <summary>
    /// Restablece la clave de un usuario de la copropiedad: clave temporal (debe cambiarla al
    /// ingresar) o, si el usuario tambien esta en otra copropiedad / es de A&D, enlace a su correo.
    /// </summary>
    [RequierePermiso(ModuloCodigo.UsuariosAccesos, AccionPermiso.Editar)]
    [HttpPost("{id:guid}/restablecer-clave")]
    public async Task<IActionResult> RestablecerClave(Guid id, [FromBody] Propia.Application.Auth.RestablecerClaveUsuarioRequest req,
        [FromServices] IRolesService roles, [FromServices] AuditoriaAccesoContexto auditoria, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirst("persona_id")?.Value, out var actorPersonaId)) return Forbid();
        var rol = await roles.GetRolActorAsync(actorPersonaId, ct, RequiereRolFilter.RolActivo(User));
        var actorEsAdmin = string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase);
        if (Guid.TryParse(User.FindFirst("user_id")?.Value, out var actorUserId)) auditoria.ActorUsuarioId = actorUserId;
        auditoria.Ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        try
        {
            var r = await _svc.RestablecerClaveAsync(id, req ?? new(null), actorPersonaId, actorEsAdmin, req?.BaseUrl, ct);
            return r is null ? NotFound() : Ok(r);
        }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPost("{id:guid}/reactivar")]
    public async Task<IActionResult> Reactivar(Guid id, CancellationToken ct)
        => await _svc.ReactivarUsuarioAsync(id, ct) ? NoContent() : NotFound();

    // -------- Auditoria --------
    [HttpGet("auditoria")]
    public async Task<IActionResult> Auditoria([FromQuery] int limit = 50, CancellationToken ct = default)
        => Ok(await _svc.ListarAuditoriaAsync(limit, ct));
}

/// <summary>Endpoints publicos para aceptar invitacion (sin auth, usan token).</summary>
[ApiController]
[Route("api/invitaciones")]
[AllowAnonymous]
public class InvitacionesPublicasController : ControllerBase
{
    private readonly IUsuariosService _svc;

    public InvitacionesPublicasController(IUsuariosService svc) => _svc = svc;

    [HttpGet("{token}")]
    public async Task<IActionResult> Consultar(string token, CancellationToken ct)
    {
        var dto = await _svc.ConsultarInvitacionAsync(token, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [HttpPost("aceptar")]
    public async Task<IActionResult> Aceptar([FromBody] AceptarInvitacionRequest req, CancellationToken ct)
    {
        try { return Ok(await _svc.AceptarInvitacionAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}

/// <summary>
/// Permisos del usuario ACTUAL en la copropiedad activa. La UI lo usa para no ofrecer lo que el usuario no
/// puede hacer (p.ej. el boton Descargar de las tablas exige Exportar). Mismo criterio que
/// RequierePermisoFilter (rol activo por sesion + bypass del Administrador). Sin RequierePermiso a proposito:
/// preguntar "que puedo hacer yo" no expone datos de nadie mas.
/// </summary>
[ApiController]
[Route("api/mis-permisos")]
[Authorize]
public class MisPermisosController : ControllerBase
{
    private readonly IRolesService _roles;
    private readonly Propia.Infrastructure.Persistence.PropiaDbContext _db;

    public MisPermisosController(IRolesService roles, Propia.Infrastructure.Persistence.PropiaDbContext db) { _roles = roles; _db = db; }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId))
            return Ok(new MisPermisosDto(false, Array.Empty<PermisoMatrizDto>()));
        var rolActivo = RequiereRolFilter.RolActivo(User);
        var rol = await _roles.GetRolActorAsync(personaId, ct, rolActivo);
        var esAdmin = string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase);
        var permisos = esAdmin ? Array.Empty<PermisoMatrizDto>() : await _roles.GetPermisosEfectivosAsync(personaId, ct, rolActivo);
        var esResidente = !esAdmin && await RolResidente.EsAsync(_db, _roles, User, personaId, ct);
        return Ok(new MisPermisosDto(esAdmin, permisos, esResidente));
    }
}

/// <summary>Configuracion de roles y matriz de permisos.</summary>
[ApiController]
[Route("api/roles")]
[Authorize]
[RequierePermiso(ModuloCodigo.UsuariosAccesos, AccionPermiso.Ver)]  // P0: matriz de roles (Admin siempre pasa)
public class RolesController : ControllerBase
{
    private readonly IRolesService _svc;

    public RolesController(IRolesService svc) => _svc = svc;

    [HttpGet]
    public async Task<IActionResult> Listar(CancellationToken ct)
        => Ok(await _svc.ListarRolesAsync(ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Detalle(Guid id, CancellationToken ct)
    {
        var dto = await _svc.GetRolDetalleAsync(id, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    [HttpPost]
    public async Task<IActionResult> Crear([FromBody] CrearRolRequest req, CancellationToken ct)
    {
        try { return Created("", await _svc.CrearRolAsync(req, ct)); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Actualizar(Guid id, [FromBody] ActualizarRolRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarRolAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
    {
        try { return await _svc.EliminarRolAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("{id:guid}/activar")]
    public async Task<IActionResult> ActivarExtendido(Guid id, CancellationToken ct)
    {
        try { return await _svc.ActivarRolExtendidoAsync(id, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }

    [HttpPut("{id:guid}/permisos")]
    public async Task<IActionResult> ActualizarPermiso(Guid id, [FromBody] ActualizarPermisoRequest req, CancellationToken ct)
    {
        try { return await _svc.ActualizarPermisoAsync(id, req, ct) ? NoContent() : NotFound(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
