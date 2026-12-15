using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Propia.Api.Authorization;
using System.Security.Claims;
using Propia.Application.Canales;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;

namespace Propia.Api.Controllers;

/// <summary>
/// Modulo Canales (2026-12-05). Leer y escribir en un canal depende de ser MIEMBRO (el servicio devuelve null
/// y aqui sale 404, para no revelar canales ajenos). Crear e invitar se gatean ademas con el permiso CANALES
/// (Admin hace bypass). Las validaciones del servicio (InvalidOperationException) salen como 400.
/// </summary>
[ApiController]
[Authorize]
[Route("api/canales")]
public class CanalesController : ControllerBase
{
    private readonly ICanalesService _svc;
    private readonly ICanalAccionesService _acc;
    private readonly ICanalAsistenteService _propia;
    private readonly IRolesService _roles;
    public CanalesController(ICanalesService svc, ICanalAccionesService acc, ICanalAsistenteService propia, IRolesService roles)
    {
        _svc = svc; _acc = acc; _propia = propia; _roles = roles;
    }

    [HttpGet]
    public async Task<IActionResult> Listar(CancellationToken ct) => Ok(await _svc.ListarAsync(ct));

    [HttpGet("candidatos")]
    public async Task<IActionResult> Candidatos(CancellationToken ct) => Ok(await _svc.CandidatosAsync(ct));

    /// <summary>Registros de un modulo elegibles como ancla de un canal de Caso (buscador del modal Nuevo canal).</summary>
    [HttpGet("registros")]
    public Task<IActionResult> Registros([FromQuery] string modulo, [FromQuery] string? q, [FromQuery] Guid? id, CancellationToken ct)
        => Validar(async () => Ok(await _svc.RegistrosAsync(modulo, q, id, ct)));

    /// <summary>Canales de Caso del registro donde el usuario es miembro (boton "Abrir canal" de las fichas).</summary>
    [HttpGet("registros/{modulo}/{registroId:guid}/canales")]
    public async Task<IActionResult> PorRegistro(string modulo, Guid registroId, CancellationToken ct)
        => Ok(await _svc.PorRegistroAsync(modulo, registroId, ct));

    /// <summary>Fase 3: campos filtrables del modulo con sus opciones (constructor de la fuente del canal Inteligente).</summary>
    [HttpGet("fuentes/{modulo}/campos")]
    public Task<IActionResult> CamposFuente(string modulo, CancellationToken ct)
        => Validar(async () => Ok(await _svc.CamposFuenteAsync(modulo, ct)));

    /// <summary>Fase 3: registros que hoy cumplen la fuente del canal Inteligente, con no leidos por hilo.</summary>
    [HttpGet("{id:guid}/registros")]
    public async Task<IActionResult> RegistrosCanal(Guid id, CancellationToken ct)
        => await _svc.RegistrosCanalAsync(id, ct) is { } l ? Ok(l) : NotFound();

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Obtener(Guid id, CancellationToken ct)
        => await _svc.ObtenerAsync(id, ct) is { } c ? Ok(c) : NotFound();

    /// <summary>Refresco incremental: mensajes de un hilo (general por defecto) posteriores a <paramref name="desde"/> (ISO 8601).</summary>
    [HttpGet("{id:guid}/mensajes")]
    public async Task<IActionResult> Mensajes(Guid id, [FromQuery] DateTimeOffset? desde, [FromQuery] string? hilo, CancellationToken ct)
        => await _svc.MensajesHiloAsync(id, hilo, desde, ct) is { } l ? Ok(l) : NotFound();

    [HttpPost]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Crear)]
    public Task<IActionResult> Crear([FromBody] CrearCanalRequest req, CancellationToken ct)
        => Validar(async () => { var c = await _svc.CrearAsync(req, ct); return Created($"/api/canales/{c.Id}", c); });

    [HttpPost("{id:guid}/mensajes")]
    public Task<IActionResult> Enviar(Guid id, [FromBody] EnviarMensajeCanalRequest req, CancellationToken ct)
        => Validar(async () => await _svc.EnviarAsync(id, req, ct) is { } m ? Ok(m) : NotFound());

    [HttpPost("{id:guid}/leido")]
    public async Task<IActionResult> MarcarLeido(Guid id, [FromQuery] string? hilo, CancellationToken ct)
        => await _svc.MarcarLeidoHiloAsync(id, hilo, ct) ? NoContent() : NotFound();

    [HttpPost("{id:guid}/miembros")]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Editar)]
    public Task<IActionResult> Invitar(Guid id, [FromBody] InvitarCanalRequest req, CancellationToken ct)
        => Validar(async () => await _svc.InvitarAsync(id, req, ct) is { } l ? Ok(l) : NotFound());

    // ===================== Mas opciones (2026-12-15) =====================

    /// <summary>Renombrar / icono / filtros del Inteligente (MERGE: lo que no llega no cambia).</summary>
    [HttpPut("{id:guid}")]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Editar)]
    public Task<IActionResult> Editar(Guid id, [FromBody] EditarCanalRequest req, CancellationToken ct)
        => Validar(async () => await _svc.EditarAsync(id, req, ct) is { } c ? Ok(c) : NotFound());

    [HttpPost("{id:guid}/archivar")]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Editar)]
    public async Task<IActionResult> Archivar(Guid id, CancellationToken ct)
        => await _svc.ArchivarAsync(id, true, ct) ? NoContent() : NotFound();

    [HttpPost("{id:guid}/restaurar")]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Editar)]
    public async Task<IActionResult> Restaurar(Guid id, CancellationToken ct)
        => await _svc.ArchivarAsync(id, false, ct) ? NoContent() : NotFound();

    /// <summary>Silenciar es de cada integrante: no pide permiso, solo ser miembro.</summary>
    [HttpPost("{id:guid}/silenciar")]
    public async Task<IActionResult> Silenciar(Guid id, [FromQuery] bool activo, CancellationToken ct)
        => await _svc.SilenciarAsync(id, activo, ct) ? NoContent() : NotFound();

    [HttpPost("{id:guid}/salir")]
    public Task<IActionResult> Salir(Guid id, CancellationToken ct)
        => Validar(async () => await _svc.SalirAsync(id, ct) ? NoContent() : NotFound());

    // ===================== Externos (Fase 4) =====================

    /// <summary>Residentes y proveedores invitables (regla de privacidad: ligados a un registro de la fuente).</summary>
    [HttpGet("{id:guid}/externos")]
    public async Task<IActionResult> CandidatosExternos(Guid id, CancellationToken ct)
        => await _svc.CandidatosExternosAsync(id, ct) is { } l ? Ok(l) : NotFound();

    [HttpPost("{id:guid}/externos")]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Editar)]
    public Task<IActionResult> InvitarExterno(Guid id, [FromBody] InvitarExternoRequest req, CancellationToken ct)
        => Validar(async () => await _svc.InvitarExternoAsync(id, req, ct) is { } r ? Ok(r) : NotFound());

    /// <summary>Enlace personal nuevo (30 dias) de un miembro externo.</summary>
    [HttpPost("{id:guid}/miembros/{miembroId:guid}/enlace")]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Editar)]
    public async Task<IActionResult> EnlaceExterno(Guid id, Guid miembroId, CancellationToken ct)
        => await _svc.EnlaceExternoAsync(id, miembroId, ct) is { } e ? Ok(new { enlace = e }) : NotFound();

    /// <summary>Saca a un residente o proveedor del canal (corta su WhatsApp y su enlace).</summary>
    [HttpDelete("{id:guid}/miembros/{miembroId:guid}")]
    [RequierePermiso(ModuloCodigo.Canales, AccionPermiso.Editar)]
    public Task<IActionResult> QuitarExterno(Guid id, Guid miembroId, CancellationToken ct)
        => Validar(async () => await _svc.QuitarExternoAsync(id, miembroId, ct) ? NoContent() : NotFound());

    // ===================== De chat a accion (Fase 2) =====================

    [HttpPost("{id:guid}/acciones/tarea")]
    [RequierePermiso(ModuloCodigo.Tareas, AccionPermiso.Crear)]
    public Task<IActionResult> CrearTarea(Guid id, [FromBody] CanalCrearTareaRequest req, [FromQuery] string? hilo, CancellationToken ct)
        => Validar(async () => await _acc.CrearTareaAsync(id, req, ct, hilo) is { } r ? Ok(r) : NotFound());

    [HttpPost("{id:guid}/acciones/mantenimiento")]
    [RequierePermiso(ModuloCodigo.Mantenimiento, AccionPermiso.Crear)]
    public Task<IActionResult> ProgramarMantenimiento(Guid id, [FromBody] CanalProgramarMantenimientoRequest req, [FromQuery] string? hilo, CancellationToken ct)
        => Validar(async () => await _acc.ProgramarMantenimientoAsync(id, req, ct, hilo) is { } r ? Ok(r) : NotFound());

    [HttpPost("{id:guid}/acciones/expediente")]
    [RequierePermiso(ModuloCodigo.Documentos, AccionPermiso.Crear)]
    public Task<IActionResult> GuardarEnExpediente(Guid id, [FromQuery] string? hilo, CancellationToken ct)
        => Validar(async () => await _acc.GuardarEnExpedienteAsync(id, ct, hilo) is { } r ? Ok(r) : NotFound());

    [HttpPost("{id:guid}/acciones/resumen")]
    public Task<IActionResult> Resumen(Guid id, [FromQuery] string? hilo, CancellationToken ct)
        => Validar(async () => await _acc.ResumenIaAsync(id, ct, hilo) is { } m ? Ok(m) : NotFound());

    // ===================== Asistente @Propia =====================

    /// <summary>Propia responde al mensaje que la menciono. Abierto a los integrantes del canal (las consultas son de
    /// solo lectura; lo que crea queda como propuesta y se gatea al confirmar).</summary>
    [HttpPost("{id:guid}/propia")]
    public Task<IActionResult> Preguntar(Guid id, [FromBody] PreguntarPropiaRequest req, CancellationToken ct)
        => Validar(async () => await _propia.PreguntarAsync(id, req.MensajeId, ct) is { } m ? Ok(m) : NotFound());

    /// <summary>Confirmar una propuesta de Propia: exige el permiso Crear del modulo de destino (unidad, PQRSD, tarea).</summary>
    [HttpPost("{id:guid}/mensajes/{mensajeId:guid}/confirmar")]
    public Task<IActionResult> ConfirmarPropuesta(Guid id, Guid mensajeId, CancellationToken ct)
        => Validar(async () =>
        {
            var tipo = await _propia.TipoPropuestaAsync(id, mensajeId, ct);
            if (tipo is null) return NotFound();
            var modulo = tipo switch { "unidad" => ModuloCodigo.MiCopropiedad, "pqrsd" => ModuloCodigo.Pqrs, _ => ModuloCodigo.Tareas };
            if (await PermisoDenegadoAsync(modulo, AccionPermiso.Crear, ct) is { } denegado) return denegado;
            return await _propia.ConfirmarAsync(id, mensajeId, ct) is { } m ? Ok(m) : NotFound();
        });

    [HttpPost("{id:guid}/mensajes/{mensajeId:guid}/descartar")]
    public Task<IActionResult> DescartarPropuesta(Guid id, Guid mensajeId, CancellationToken ct)
        => Validar(async () => await _propia.DescartarAsync(id, mensajeId, ct) is { } m ? Ok(m) : NotFound());

    /// <summary>La misma regla de RequierePermiso, para cuando el modulo depende del dato (tipo de la propuesta).</summary>
    private async Task<IActionResult?> PermisoDenegadoAsync(string modulo, AccionPermiso accion, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("persona_id"), out var personaId))
            return PermisoDenegado.Respuesta("sin_persona", modulo, accion);
        var rolActivo = RequiereRolFilter.RolActivo(User);
        var rol = await _roles.GetRolActorAsync(personaId, ct, rolActivo);
        if (string.Equals(rol, "Administrador", StringComparison.OrdinalIgnoreCase)) return null;
        var permisos = await _roles.GetPermisosEfectivosAsync(personaId, ct, rolActivo);
        return permisos.Any(p => p.ModuloCodigo == modulo && p.Accion == accion && p.Habilitado)
            ? null
            : PermisoDenegado.Respuesta("permiso_insuficiente", modulo, accion);
    }

    private async Task<IActionResult> Validar(Func<Task<IActionResult>> accion)
    {
        try { return await accion(); }
        catch (InvalidOperationException ex) { return BadRequest(new { error = ex.Message }); }
    }
}
