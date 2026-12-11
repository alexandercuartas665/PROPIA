using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Pqrsd;

/// <summary>
/// Modulo 2.9 PQRSD y Convivencia (spec v1.0 - MVP).
/// Implementa radicacion, ciclo completo de estados, semaforo en dias habiles,
/// reserva de identidad, marca de Tutela y flujo del Comite de Convivencia.
/// </summary>
public partial class PqrsdService : IPqrsdService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IHttpContextAccessor _http;
    private readonly Propia.Application.Notificaciones.INotificacionDispatcher _noti;
    private readonly Propia.Application.Tareas.ITareasService _tareas;
    private readonly Propia.Application.Documents.IMembreteDocumentBuilder _membrete;
    // Dias habiles con festivos colombianos (Ley 1755): plazo legal, prorroga, dias restantes y semaforo.
    private readonly ICalendarioHabilService _calendario;
    // Archivos del expediente que ve el solicitante en su link (E15).
    private readonly Storage.IBlobStorage? _storage;
    // Quien puede abrir PQRSD: solo a esas personas se les asigna un caso (E26).
    private readonly Propia.Application.UsuariosAccesos.IRolesService? _roles;

    public PqrsdService(
        PropiaDbContext db,
        ITenantContext tenantContext,
        IHttpContextAccessor http,
        Propia.Application.Notificaciones.INotificacionDispatcher noti,
        Propia.Application.Tareas.ITareasService tareas,
        Propia.Application.Documents.IMembreteDocumentBuilder membrete,
        ICalendarioHabilService? calendario = null,
        Storage.IBlobStorage? storage = null,
        Propia.Application.UsuariosAccesos.IRolesService? roles = null)
    {
        _storage = storage;
        _roles = roles;
        _calendario = calendario ?? new Propia.Infrastructure.Common.CalendarioHabilService(db);
        _db = db;
        _tenantContext = tenantContext;
        _http = http;
        _noti = noti;
        _tareas = tareas;
        _membrete = membrete;
    }

    // El dia del PQRSD es el de COLOMBIA: en UTC, lo radicado desde las 7 p.m. contaba como el dia siguiente.
    private static DateOnly HoyColombia() => Propia.Application.Porteria.PorteriaFechas.HoyColombia();
    private static DateOnly DiaColombia(DateTimeOffset f) => Propia.Application.Porteria.PorteriaFechas.DiaColombia(f);
    // El plazo arranca el dia que se recibio (si se informo) o el dia que se radico.
    private static DateOnly InicioPlazo(PqrsdExpediente x) => x.FechaRecibido ?? DiaColombia(x.CreatedAt);

    private static readonly System.Globalization.CultureInfo EsCo = System.Globalization.CultureInfo.GetCultureInfo("es-CO");
    /// <summary>Fecha para leer: "11 de diciembre de 2026".</summary>
    internal static string FechaTexto(DateOnly f) => f.ToString("d 'de' MMMM 'de' yyyy", EsCo);

    // La fecha de recibido mueve el plazo legal: una fecha futura regalaba dias.
    private static void ValidarFechaRecibido(DateOnly? f)
    {
        if (f is not { } d) return;
        if (d > HoyColombia()) throw new InvalidOperationException("La fecha de recibido no puede ser futura.");
        if (d < HoyColombia().AddYears(-5)) throw new InvalidOperationException("Revisa la fecha de recibido: tiene m\u00e1s de 5 a\u00f1os.");
    }

    /// <summary>De esas personas, las que son de la copropiedad actual (personas es GLOBAL): usuario, unidad,
    /// directorio, o solicitante de otro caso.</summary>
    private async Task<HashSet<Guid>> PersonasDelTenantAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
        => (await _db.DirectorioVinculos.AsNoTracking()
                .Where(v => v.EntidadTipo == Domain.Enums.EntidadDirectorio.Persona && ids.Contains(v.EntidadId)).Select(v => v.EntidadId).ToListAsync(ct))
            .Concat(await _db.UnidadPersonas.AsNoTracking().Where(u => u.PersonaId != null && ids.Contains(u.PersonaId.Value)).Select(u => u.PersonaId!.Value).ToListAsync(ct))
            .Concat(await _db.UsuariosTenant.AsNoTracking().Where(u => ids.Contains(u.PersonaId)).Select(u => u.PersonaId).ToListAsync(ct))
            .Concat(await _db.PqrsdExpedientes.AsNoTracking().Where(x => ids.Contains(x.RadicadorPersonaId)).Select(x => x.RadicadorPersonaId).ToListAsync(ct))
            .ToHashSet();

    public async Task ValidarSolicitanteAsync(Guid? personaId, CancellationToken ct)
    {
        if (personaId is not { } pid || pid == Guid.Empty) return;
        if (pid == await GetPersonaActualIdAsync(ct)) return;
        if (!(await PersonasDelTenantAsync(new[] { pid }, ct)).Contains(pid))
            throw new InvalidOperationException("La persona elegida no pertenece a esta copropiedad.");
    }

    private static DateTimeOffset HoraColombia(DateTimeOffset f) => f.ToOffset(Propia.Application.Porteria.PorteriaFechas.OffsetColombia);

    private (Guid? UsuarioId, string? Nombre) ActorActual()
    {
        var u = _http.HttpContext?.User;
        Guid? uid = Guid.TryParse(u?.FindFirst("user_id")?.Value, out var g) ? g : null;
        var nombre = u?.FindFirst("name")?.Value
            ?? u?.FindFirst(ClaimTypes.Name)?.Value
            ?? u?.FindFirst("email")?.Value
            ?? u?.FindFirst(ClaimTypes.Email)?.Value
            ?? u?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Email)?.Value;
        return (uid, nombre);
    }

    public async Task<string?> NombreUsuarioAsync(Guid usuarioId, CancellationToken ct)
        => usuarioId == Guid.Empty ? null : (await ResolverNombresUsuariosAsync(new[] { usuarioId }, ct)).GetValueOrDefault(usuarioId);

    // Nombre legible del actor: resuelve por persona_id (Nombres + Apellidos); cae al email del token.
    private async Task<string?> ResolverNombreActorAsync(CancellationToken ct)
    {
        var u = _http.HttpContext?.User;
        if (Guid.TryParse(u?.FindFirst("persona_id")?.Value, out var pid))
        {
            var p = await _db.Personas.AsNoTracking()
                .Where(x => x.Id == pid)
                .Select(x => new { x.Nombres, x.Apellidos })
                .FirstOrDefaultAsync(ct);
            if (p is not null)
            {
                var nombre = $"{p.Nombres} {p.Apellidos}".Trim();
                if (!string.IsNullOrWhiteSpace(nombre)) return nombre;
            }
        }
        return ActorActual().Nombre;
    }

    private async Task NotificarAdminsTenantAsync(
        string codigoModulo, Guid? entidadOrigen, string asunto, string cuerpo,
        Domain.Enums.PrioridadNotificacion prioridad, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId;
        if (tenantId is null) return;
        // G-11 (privacidad): solo la ADMINISTRACION recibe estos avisos, no todos los usuarios del tenant
        // (antes iban tambien a residentes). Mismo filtro por rol que usa el job (PqrsdMantenimientoService).
        var personaIds = await _db.UsuariosTenant.AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.Estado == Domain.Enums.EstadoUsuarioTenant.Activo
                        && u.Rol == "Administrador")
            .Select(u => u.PersonaId).Distinct().Take(20).ToListAsync(ct);
        if (personaIds.Count == 0) return;
        var lote = personaIds.Select(pid =>
            new Propia.Application.Notificaciones.EnviarNotificacionRequest(
                Canal: Domain.Enums.CanalNotificacion.InApp,
                Cuerpo: cuerpo,
                TenantId: tenantId,
                PersonaDestinatariaId: pid,
                Asunto: asunto,
                Prioridad: prioridad,
                ModuloOrigenCodigo: codigoModulo,
                EntidadOrigenId: entidadOrigen));
        await _noti.EnviarLoteAsync(lote, ct);
    }

    private Guid GetUsuarioActualId()
    {
        var sub = _http.HttpContext?.User?.FindFirstValue("user_id");
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }

    private async Task<Guid?> GetPersonaActualIdAsync(CancellationToken ct)
    {
        var sub = _http.HttpContext?.User?.FindFirstValue("persona_id");
        if (Guid.TryParse(sub, out var id)) return id;
        var uid = GetUsuarioActualId();
        if (uid == Guid.Empty) return null;
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uid, ct);
        return u?.PersonaId;
    }

}
