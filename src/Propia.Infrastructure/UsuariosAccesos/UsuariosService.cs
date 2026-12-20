using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Propia.Application.Auth;
using Propia.Application.Common;
using Propia.Infrastructure.Auth;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.UsuariosAccesos;

/// <summary>
/// Servicio del modulo 2.5 - bandeja de usuarios, invitaciones, cambio de rol, revocacion.
/// Spec v1.0. Auditoria se registra automaticamente al final de cada operacion.
/// </summary>
public class UsuariosService : IUsuariosService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ITokenService _tokenService;
    private readonly JwtSettings _jwt;
    private readonly Storage.IBlobStorage _blob;
    private readonly IEmailSender _emailSender;
    private readonly Microsoft.Extensions.Configuration.IConfiguration _config;
    private readonly AuditoriaAccesoContexto? _auditoria;
    private readonly IAuthService? _auth;
    private readonly INotificadorAcceso? _notificador;

    public UsuariosService(
        PropiaDbContext db,
        ITenantContext tenantContext,
        UserManager<ApplicationUser> userManager,
        ITokenService tokenService,
        IOptions<JwtSettings> jwt,
        Storage.IBlobStorage blob,
        IEmailSender emailSender,
        Microsoft.Extensions.Configuration.IConfiguration config,
        AuditoriaAccesoContexto? auditoria = null,
        IAuthService? auth = null,
        INotificadorAcceso? notificador = null)
    {
        _auth = auth;
        _notificador = notificador;
        _db = db;
        _tenantContext = tenantContext;
        _userManager = userManager;
        _tokenService = tokenService;
        _jwt = jwt.Value;
        _blob = blob;
        _emailSender = emailSender;
        _config = config;
        _auditoria = auditoria;
    }

    // ===================== Bandeja =====================

    public async Task<IReadOnlyList<UsuarioListaDto>> ListarUsuariosAsync(EstadoUsuarioTenant? estado, string? query, CancellationToken ct)
    {
        var q = _db.UsuariosTenant
            .AsNoTracking()
            .Include(u => u.Persona)
            .Include(u => u.RolNavigation)
            .AsQueryable();

        // Ocultar usuarios cuyo rol esta marcado "solo directorio" en esta copropiedad (override
        // RolSemillaTenant): propietarios/residentes sembrados se gestionan desde el Directorio.
        q = q.Where(u => u.RolId == null
                         || !_db.RolesSemillaTenant.Any(rs => rs.RolId == u.RolId && rs.SoloDirectorio));

        if (estado.HasValue) q = q.Where(u => u.Estado == estado.Value);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var qq = query.Trim().ToLower();
            q = q.Where(u =>
                u.Persona!.Nombres.ToLower().Contains(qq) ||
                u.Persona.Apellidos.ToLower().Contains(qq) ||
                u.Persona.Documento.Contains(qq) ||
                (u.Persona.Email != null && u.Persona.Email.ToLower().Contains(qq)));
        }

        var lista = await q
            .OrderBy(u => u.Persona!.Apellidos).ThenBy(u => u.Persona!.Nombres)
            .ToListAsync(ct);

        // Para cada uno verifico si tiene ApplicationUser (cuenta real para login). Fuente principal: el
        // vinculo por PersonaId (S-02, una persona = una cuenta; es lo que usan restablecer clave y el
        // detalle). El correo es respaldo insensible a mayusculas: antes se buscaba SOLO por correo exacto y
        // las personas sin correo en el Directorio (o con otra capitalizacion) salian "sin cuenta" y la
        // ficha ocultaba "Restablecer contrasena".
        var pidsLista = lista.Select(u => u.PersonaId).Distinct().ToList();
        var personasConCuenta = (await _db.Users
            .Where(au => au.PersonaId != null && pidsLista.Contains(au.PersonaId.Value))
            .Select(au => au.PersonaId!.Value)
            .ToListAsync(ct)).ToHashSet();
        var emails = lista.Where(u => u.Persona?.Email is not null).Select(u => u.Persona!.Email!.ToLower()).Distinct().ToList();
        var emailsConCuenta = await _db.Users
            .Where(au => au.Email != null && emails.Contains(au.Email.ToLower()))
            .Select(au => au.Email!)
            .ToListAsync(ct);
        var setCuentas = new HashSet<string>(emailsConCuenta, StringComparer.OrdinalIgnoreCase);

        // Etiquetas asignadas por usuario (2.5)
        var utIds = lista.Select(u => u.Id).ToList();
        var etiquetasPorUsuario = (await _db.UsuarioTenantEtiquetas.AsNoTracking()
                .Where(ute => utIds.Contains(ute.UsuarioTenantId))
                .Join(_db.EtiquetasUsuario, ute => ute.EtiquetaId, e => e.Id,
                      (ute, e) => new { ute.UsuarioTenantId, e })
                .ToListAsync(ct))
            .GroupBy(x => x.UsuarioTenantId)
            .ToDictionary(g => g.Key,
                g => (IReadOnlyList<EtiquetaUsuarioDto>)g.Select(x => new EtiquetaUsuarioDto(x.e.Id, x.e.Nombre, x.e.Color, x.e.Activo)).ToList());

        // 2.5 v2.0 multi-rol: TODOS los roles asignados por usuario (join a roles_copropiedad para el nombre).
        var rolesPorUsuario = (await _db.UsuarioTenantRoles.AsNoTracking()
                .Where(utr => utIds.Contains(utr.UsuarioTenantId))
                .Join(_db.RolesCopropiedad, utr => utr.RolId, r => r.Id,
                      (utr, r) => new { utr.UsuarioTenantId, r.Id, r.Nombre })
                .ToListAsync(ct))
            .GroupBy(x => x.UsuarioTenantId)
            .ToDictionary(g => g.Key,
                g => (IReadOnlyList<RolChipDto>)g.Select(x => new RolChipDto(x.Id, x.Nombre)).ToList());

        // 2.5 v2.0 Cargos (descriptivos) por usuario.
        var cargosPorUsuario = (await _db.UsuarioTenantCargos.AsNoTracking()
                .Where(utc => utIds.Contains(utc.UsuarioTenantId))
                .Select(utc => new { utc.UsuarioTenantId, utc.Cargo })
                .ToListAsync(ct))
            .GroupBy(x => x.UsuarioTenantId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Cargo).ToList());

        // Grupos de gobierno / equipo por persona (2.5.1) -> tags en la lista de usuarios
        var personaIds = lista.Select(u => u.PersonaId).Distinct().ToList();
        var gConsejo = await _db.MiembrosConsejo.AsNoTracking()
            .Where(m => personaIds.Contains(m.PersonaId) && m.Activo).Select(m => m.PersonaId).ToListAsync(ct);
        var gComites = await _db.ComiteMiembros.AsNoTracking()
            .Where(cm => personaIds.Contains(cm.PersonaId) && cm.Activo)
            .Join(_db.Comites, cm => cm.ComiteId, c => c.Id, (cm, c) => new { cm.PersonaId, c.Nombre }).ToListAsync(ct);
        var gRevisor = await _db.RevisoresFiscales.AsNoTracking()
            .Where(r => personaIds.Contains(r.PersonaId) && r.Activo).Select(r => r.PersonaId).ToListAsync(ct);
        var gEquipo = await _db.MiembrosEquipo.AsNoTracking()
            .Where(e => personaIds.Contains(e.PersonaId) && e.Activo)
            .Select(e => new { e.PersonaId, e.Rol, e.RolPersonalizado }).ToListAsync(ct);

        // Personas ya registradas en el Directorio del tenant (2.5.E)
        var enDirectorio = (await _db.DirectorioVinculos.AsNoTracking()
            .Where(v => v.EntidadTipo == Domain.Enums.EntidadDirectorio.Persona
                        && v.Estado == Domain.Enums.EstadoVinculo.Activo
                        && personaIds.Contains(v.EntidadId))
            .Select(v => v.EntidadId).ToListAsync(ct)).ToHashSet();

        IReadOnlyList<string> GruposDe(Guid pid)
        {
            var g = new List<string>();
            if (gConsejo.Contains(pid)) g.Add("Consejo");
            foreach (var cm in gComites.Where(c => c.PersonaId == pid)) g.Add("Comite: " + cm.Nombre);
            if (gRevisor.Contains(pid)) g.Add("Revisor fiscal");
            var eq = gEquipo.FirstOrDefault(e => e.PersonaId == pid);
            if (eq is not null) g.Add("Equipo: " + (string.IsNullOrWhiteSpace(eq.RolPersonalizado) ? eq.Rol.ToString() : eq.RolPersonalizado));
            return g;
        }

        return lista.Select(u => new UsuarioListaDto(
            u.Id, u.PersonaId,
            $"{u.Persona!.Nombres} {u.Persona.Apellidos}",
            u.Persona.TipoDocumento,
            u.Persona.Documento,
            u.Persona.Email, u.Persona.Telefono,
            u.RolId, u.RolNavigation?.Nombre ?? u.Rol,
            u.Estado, u.UltimoAcceso, u.FechaInvitacion,
            personasConCuenta.Contains(u.PersonaId)
                || (u.Persona.Email is not null && setCuentas.Contains(u.Persona.Email)),
            _blob.ResolveUrl(u.Persona.FotoUrl),
            enDirectorio.Contains(u.PersonaId),
            etiquetasPorUsuario.TryGetValue(u.Id, out var ets) ? ets : new List<EtiquetaUsuarioDto>(),
            GruposDe(u.PersonaId),
            rolesPorUsuario.TryGetValue(u.Id, out var rls) ? rls : new List<RolChipDto>(),
            cargosPorUsuario.TryGetValue(u.Id, out var cgs) ? cgs : new List<string>(),
            u.FechaActivacion ?? u.FechaInvitacion,
            u.Persona.AceptoTratamientoDatos,
            u.Persona.FechaAceptacionDatos
        )).ToList();
    }

    // ===================== Etiquetas de usuario (2.5) =====================

    public async Task<IReadOnlyList<EtiquetaUsuarioDto>> ListarEtiquetasAsync(CancellationToken ct)
        => await _db.EtiquetasUsuario.AsNoTracking()
            .OrderBy(e => e.Nombre)
            .Select(e => new EtiquetaUsuarioDto(e.Id, e.Nombre, e.Color, e.Activo))
            .ToListAsync(ct);

    public async Task<EtiquetaUsuarioDto> CrearEtiquetaAsync(CrearEtiquetaUsuarioRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre))
            throw new InvalidOperationException("El nombre de la etiqueta es obligatorio.");
        var e = new EtiquetaUsuario
        {
            Nombre = req.Nombre.Trim(),
            Color = string.IsNullOrWhiteSpace(req.Color) ? null : req.Color.Trim(),
            Activo = true
        };
        _db.EtiquetasUsuario.Add(e);
        await _db.SaveChangesAsync(ct);
        return new EtiquetaUsuarioDto(e.Id, e.Nombre, e.Color, e.Activo);
    }

    public async Task<bool> ActualizarEtiquetaAsync(Guid etiquetaId, ActualizarEtiquetaUsuarioRequest req, CancellationToken ct)
    {
        var e = await _db.EtiquetasUsuario.FirstOrDefaultAsync(x => x.Id == etiquetaId, ct);
        if (e is null) return false;
        e.Nombre = req.Nombre.Trim();
        e.Color = string.IsNullOrWhiteSpace(req.Color) ? null : req.Color.Trim();
        e.Activo = req.Activo;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarEtiquetaAsync(Guid etiquetaId, CancellationToken ct)
    {
        var e = await _db.EtiquetasUsuario.FirstOrDefaultAsync(x => x.Id == etiquetaId, ct);
        if (e is null) return false;
        var asigs = await _db.UsuarioTenantEtiquetas.Where(a => a.EtiquetaId == etiquetaId).ToListAsync(ct);
        _db.UsuarioTenantEtiquetas.RemoveRange(asigs);
        _db.EtiquetasUsuario.Remove(e);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> AsignarEtiquetaAsync(Guid usuarioTenantId, Guid etiquetaId, CancellationToken ct)
    {
        if (await _db.UsuarioTenantEtiquetas.AnyAsync(a => a.UsuarioTenantId == usuarioTenantId && a.EtiquetaId == etiquetaId, ct))
            return true; // idempotente
        var utOk = await _db.UsuariosTenant.AnyAsync(u => u.Id == usuarioTenantId, ct);
        var etOk = await _db.EtiquetasUsuario.AnyAsync(e => e.Id == etiquetaId, ct);
        if (!utOk || !etOk) return false;
        _db.UsuarioTenantEtiquetas.Add(new UsuarioTenantEtiqueta { UsuarioTenantId = usuarioTenantId, EtiquetaId = etiquetaId });
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> QuitarEtiquetaAsync(Guid usuarioTenantId, Guid etiquetaId, CancellationToken ct)
    {
        var a = await _db.UsuarioTenantEtiquetas.FirstOrDefaultAsync(x => x.UsuarioTenantId == usuarioTenantId && x.EtiquetaId == etiquetaId, ct);
        if (a is null) return false;
        _db.UsuarioTenantEtiquetas.Remove(a);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<string?> SubirFotoAsync(Guid usuarioTenantId, System.IO.Stream content, string contentType, string ext, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant.Include(u => u.Persona)
            .FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut?.Persona is null) return null;

        var key = $"tenants/{_tenantContext.CurrentTenantId}/personas/{ut.PersonaId}/avatar{ext}";
        var url = await _blob.UploadAsync(key, content, contentType, ct);
        ut.Persona.FotoUrl = url;
        await _db.SaveChangesAsync(ct);
        return _blob.ResolveUrl(url);
    }

    public async Task<RegistroDirectorioDto?> RegistrarEnDirectorioAsync(Guid usuarioTenantId, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant.Include(u => u.Persona)
            .FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut?.Persona is null) return null;

        var yaEstaba = await _db.DirectorioVinculos.AnyAsync(v =>
            v.EntidadTipo == Domain.Enums.EntidadDirectorio.Persona
            && v.EntidadId == ut.PersonaId
            && v.Estado == Domain.Enums.EstadoVinculo.Activo, ct);

        if (!yaEstaba)
        {
            _db.DirectorioVinculos.Add(new DirectorioVinculo
            {
                EntidadTipo = Domain.Enums.EntidadDirectorio.Persona,
                EntidadId = ut.PersonaId,
                FechaDesde = DateOnly.FromDateTime(DateTime.Today),
                Estado = Domain.Enums.EstadoVinculo.Activo
            });
            await _db.SaveChangesAsync(ct);
        }
        return new RegistroDirectorioDto(yaEstaba, ut.Persona.PerfilIncompleto);
    }

    public async Task<UsuarioDetalleDto?> GetUsuarioDetalleAsync(Guid usuarioTenantId, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant
            .AsNoTracking()
            .Include(u => u.Persona)
            .Include(u => u.RolNavigation)
            .FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return null;

        var appUser = ut.Persona?.Email is not null
            ? await _userManager.FindByEmailAsync(ut.Persona.Email)
            : null;

        var sesiones = appUser is null ? new List<UsuarioSesionDto>() :
            await _db.UsuarioSesiones
                .AsNoTracking()
                .Where(s => s.UsuarioId == appUser.Id && s.Activa)
                .OrderByDescending(s => s.UltimoUsoAt)
                .Select(s => new UsuarioSesionDto(s.Id, s.Dispositivo, s.IpOrigen, s.CanalAuth, s.UltimoUsoAt, s.ExpiraAt))
                .ToListAsync(ct);

        var metodos = appUser is null ? new List<AuthMetodoDto>() :
            await _db.UsuarioAuthMetodos
                .AsNoTracking()
                .Where(m => m.UsuarioId == appUser.Id)
                .Select(m => new AuthMetodoDto(m.Tipo, m.Activo))
                .ToListAsync(ct);

        // Si existe cuenta pero no se han registrado metodos, asumimos EmailPassword
        if (appUser is not null && metodos.Count == 0)
            metodos = new List<AuthMetodoDto> { new(TipoAuthMetodo.EmailPassword, true) };

        return new UsuarioDetalleDto(
            ut.Id, ut.PersonaId,
            $"{ut.Persona!.Nombres} {ut.Persona.Apellidos}",
            ut.Persona.Documento,
            ut.Persona.Email, ut.Persona.Telefono,
            ut.RolId, ut.RolNavigation?.Nombre ?? ut.Rol,
            ut.Estado, ut.UltimoAcceso, ut.FechaInvitacion,
            ut.FechaActivacion, ut.FechaRevocacion, ut.MotivoRevocacion,
            appUser is not null,
            sesiones, metodos);
    }

    // ===================== Invitaciones =====================

    public async Task<InvitacionDto> InvitarAsync(CrearInvitacionRequest req, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId
            ?? throw new InvalidOperationException("Sin tenant activo.");

        var persona = await _db.Personas.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == req.PersonaId, ct)
            ?? throw new InvalidOperationException("Persona no existe en el Directorio. Crea primero su identidad (RN-02).");

        // S-02b: solo se puede invitar a una persona con vinculo ACTIVO en el tenant actual (DirectorioVinculos
        // tiene HasQueryFilter -> ya acotado al tenant). Cierra el vector de invitar por Guid a cualquier
        // persona de otra copropiedad para heredar sus roles.
        var vinculadaAlTenant = await _db.DirectorioVinculos
            .AnyAsync(v => v.EntidadTipo == EntidadDirectorio.Persona && v.EntidadId == req.PersonaId, ct);
        if (!vinculadaAlTenant)
            throw new InvalidOperationException("Solo puedes invitar a personas del directorio de esta copropiedad. Vincula primero a la persona.");

        var rol = await _db.RolesCopropiedad.FirstOrDefaultAsync(r => r.Id == req.RolId, ct)
            ?? throw new InvalidOperationException("Rol no encontrado.");

        // S-02b: si ademas es miembro de OTRO tenant, no se expone el token/link al invitador.
        var esMiembroDeOtroTenant = await _db.DirectorioVinculos.IgnoreQueryFilters()
            .AnyAsync(v => v.EntidadTipo == EntidadDirectorio.Persona && v.EntidadId == req.PersonaId
                        && v.TenantId != tenantId, ct);

        // Cancelo invitaciones pendientes previas para esta persona
        var pendientes = await _db.UsuarioInvitaciones
            .Where(i => i.PersonaId == req.PersonaId && i.Estado == EstadoInvitacion.Pendiente)
            .ToListAsync(ct);
        foreach (var p in pendientes)
        {
            p.Estado = EstadoInvitacion.Cancelada;
            p.CanceladaAt = DateTimeOffset.UtcNow;
        }

        var token = GenerarTokenSeguro();
        var inv = new UsuarioInvitacion
        {
            PersonaId = req.PersonaId,
            RolId = req.RolId,
            Token = token,
            Estado = EstadoInvitacion.Pendiente,
            ExpiraAt = DateTimeOffset.UtcNow.AddHours(72),  // RN-11: 72h vigencia
            CanalEnvio = req.Canal
        };
        _db.UsuarioInvitaciones.Add(inv);
        await _db.SaveChangesAsync(ct);

        // El link le llega al DESTINATARIO por su canal (aunque no se exponga al invitador, S-02b).
        var envio = await EnviarInvitacionAsync(inv, persona, rol, tenantId, ct);
        await RegistrarAuditoriaAsync(TipoEventoAuditoria.InvitacionEnviada, tenantId, inv.Id,
            $"{persona.Email} ({DetalleEnvio(envio)})", ct);

        return ArmarInvitacionDto(inv, persona, rol, exponerToken: !esMiembroDeOtroTenant) with { Envio = envio };
    }

    private static string DetalleEnvio(EnvioCanalesDto e) => $"correo {e.Correo}, whatsapp {e.Whatsapp}";

    /// <summary>Envia la invitacion por su canal (best-effort). La invitacion ya quedo creada pase lo que pase.</summary>
    private async Task<EnvioCanalesDto> EnviarInvitacionAsync(UsuarioInvitacion inv, Persona persona, Rol rol, Guid tenantId, CancellationToken ct)
    {
        if (_notificador is null) return EnvioCanalesDto.SinNotificador;
        var copropiedad = (await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct))?.Nombre ?? "la copropiedad";
        var msg = new InvitacionMensaje(
            $"{persona.Nombres} {persona.Apellidos}".Trim(), persona.Email, persona.Telefono, copropiedad, rol.Nombre,
            ConstruirLinkAbsoluto($"/invitacion/{inv.Token}"));
        return await _notificador.EnviarInvitacionAsync(msg, inv.CanalEnvio, ct);
    }

    /// <summary>S-02b: si la persona es miembro de OTRO tenant, el token/link no se expone al invitador.</summary>
    private Task<bool> EsMiembroDeOtroTenantAsync(Guid personaId, Guid tenantId, CancellationToken ct)
        => _db.DirectorioVinculos.IgnoreQueryFilters()
            .AnyAsync(v => v.EntidadTipo == EntidadDirectorio.Persona && v.EntidadId == personaId && v.TenantId != tenantId, ct);

    public async Task<InvitacionDto> InvitarExternoTableroAsync(InvitarExternoTableroRequest req, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId
            ?? throw new InvalidOperationException("Sin tenant activo.");

        var email = (req.Email ?? "").Trim();
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw new InvalidOperationException("Email invalido.");
        var nombre = (req.Nombre ?? "").Trim();
        if (string.IsNullOrWhiteSpace(nombre))
            throw new InvalidOperationException("Nombre requerido.");

        var tablero = await _db.Tableros.FirstOrDefaultAsync(t => t.Id == req.TableroId, ct)
            ?? throw new InvalidOperationException("Tablero no encontrado.");
        var rol = await _db.RolesCopropiedad.FirstOrDefaultAsync(r => r.Id == req.RolId, ct)
            ?? throw new InvalidOperationException("Rol no encontrado.");

        // Persona es GLOBAL: la buscamos por email (unico). Si no existe, la creamos al vuelo
        // con un documento placeholder unico (perfil incompleto: el externo lo completa luego).
        var persona = await _db.Personas.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Email == email, ct);
        if (persona is null)
        {
            var (nombres, apellidos) = PartirNombre(nombre);
            persona = new Persona
            {
                TipoDocumento = TipoDocumento.CC,
                Documento = GenerarDocumentoPlaceholder(),
                Nombres = nombres,
                Apellidos = apellidos,
                Email = email,
                PerfilIncompleto = true,
                CanalAceptacion = CanalAceptacionDatos.Manual,
                EstadoDirectorio = EstadoDirectorio.Activo
            };
            _db.Personas.Add(persona);
            await _db.SaveChangesAsync(ct);
        }

        // Aseguramos vinculo con la copropiedad para que aparezca en el Directorio/buscador.
        var yaVinculada = await _db.DirectorioVinculos.AnyAsync(v =>
            v.EntidadTipo == EntidadDirectorio.Persona && v.EntidadId == persona.Id, ct);
        if (!yaVinculada)
        {
            _db.DirectorioVinculos.Add(new DirectorioVinculo
            {
                EntidadTipo = EntidadDirectorio.Persona,
                EntidadId = persona.Id,
                FechaDesde = DateOnly.FromDateTime(DateTime.UtcNow),
                Estado = EstadoVinculo.Activo
            });
        }

        // Cancelamos invitaciones pendientes previas de esta persona a este mismo tablero.
        var previas = await _db.UsuarioInvitaciones
            .Where(i => i.PersonaId == persona.Id && i.TableroId == req.TableroId
                        && i.Estado == EstadoInvitacion.Pendiente)
            .ToListAsync(ct);
        foreach (var pi in previas) { pi.Estado = EstadoInvitacion.Cancelada; pi.CanceladaAt = DateTimeOffset.UtcNow; }

        var token = GenerarTokenSeguro();
        var inv = new UsuarioInvitacion
        {
            PersonaId = persona.Id,
            RolId = req.RolId,
            Token = token,
            Estado = EstadoInvitacion.Pendiente,
            ExpiraAt = DateTimeOffset.UtcNow.AddHours(72),  // RN-11: 72h vigencia
            CanalEnvio = CanalEnvioInvitacion.Email,
            TableroId = req.TableroId
        };
        _db.UsuarioInvitaciones.Add(inv);
        await _db.SaveChangesAsync(ct);

        await RegistrarAuditoriaAsync(TipoEventoAuditoria.InvitacionEnviada, tenantId, inv.Id, email, ct);

        // Enviamos el correo. Si el envio falla, NO revienta la invitacion: el link se puede copiar.
        var copropiedad = (await _db.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, ct))?.Nombre ?? "la copropiedad";
        var linkAbsoluto = ConstruirLinkAbsoluto($"/invitacion/{token}");
        await EnviarCorreoInvitacionTableroAsync(email, nombre, copropiedad, tablero.Nombre, linkAbsoluto, ct);

        return ArmarInvitacionDto(inv, persona, rol);
    }

    private static (string Nombres, string Apellidos) PartirNombre(string full)
    {
        var parts = full.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return (full, "");
        if (parts.Length == 1) return (parts[0], "");
        return (parts[0], string.Join(' ', parts[1..]));
    }

    private static string GenerarDocumentoPlaceholder()
        => "EXT" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();  // 15 chars, unico

    private string ConstruirLinkAbsoluto(string relative)
    {
        var baseUrl = (_config["App:PublicBaseUrl"] ?? "").Trim().TrimEnd('/');
        return string.IsNullOrWhiteSpace(baseUrl) ? relative : baseUrl + relative;
    }

    private async Task EnviarCorreoInvitacionTableroAsync(
        string email, string nombre, string copropiedad, string tablero, string link, CancellationToken ct)
    {
        var subject = $"Invitacion para colaborar en el tablero \"{tablero}\"";
        var html = $@"<div style=""font-family:Segoe UI,Arial,sans-serif;max-width:520px;margin:0 auto;color:#1f2937"">
  <h2 style=""color:#111827"">Hola {System.Net.WebUtility.HtmlEncode(nombre)},</h2>
  <p>Te invitaron a colaborar en el tablero <strong>{System.Net.WebUtility.HtmlEncode(tablero)}</strong> de <strong>{System.Net.WebUtility.HtmlEncode(copropiedad)}</strong> en PROPIA.</p>
  <p>Haz clic en el boton para crear tu cuenta y entrar al tablero. El enlace vence en 72 horas.</p>
  <p style=""margin:28px 0"">
    <a href=""{link}"" style=""background:#2563eb;color:#fff;padding:12px 22px;border-radius:8px;text-decoration:none;font-weight:600"">Aceptar invitacion</a>
  </p>
  <p style=""font-size:12px;color:#6b7280"">Si el bot&oacute;n no funciona, copia y pega este enlace en tu navegador:<br>{link}</p>
</div>";
        try { await _emailSender.SendAsync(email, subject, html, ct); }
        catch { /* el correo es best-effort: la invitacion queda creada y el link se puede copiar */ }
    }

    public async Task<bool> ReenviarInvitacionAsync(Guid invitacionId, CancellationToken ct)
        => await ReenviarInvitacionConEnvioAsync(invitacionId, ct) is not null;

    public async Task<InvitacionDto?> ReenviarInvitacionConEnvioAsync(Guid invitacionId, CancellationToken ct)
    {
        var inv = await _db.UsuarioInvitaciones.FirstOrDefaultAsync(i => i.Id == invitacionId, ct);
        if (inv is null) return null;
        if (inv.Estado != EstadoInvitacion.Pendiente && inv.Estado != EstadoInvitacion.Expirada) return null;

        // Regenero el token y la vigencia (RN-11: el admin puede regenerar)
        inv.Token = GenerarTokenSeguro();
        inv.ExpiraAt = DateTimeOffset.UtcNow.AddHours(72);
        inv.Estado = EstadoInvitacion.Pendiente;
        await _db.SaveChangesAsync(ct);

        var persona = await _db.Personas.IgnoreQueryFilters().AsNoTracking().FirstAsync(p => p.Id == inv.PersonaId, ct);
        var rol = await _db.RolesCopropiedad.AsNoTracking().FirstAsync(r => r.Id == inv.RolId, ct);
        var envio = await EnviarInvitacionAsync(inv, persona, rol, inv.TenantId, ct);
        await RegistrarAuditoriaAsync(TipoEventoAuditoria.InvitacionEnviada, _tenantContext.CurrentTenantId, inv.Id,
            $"reenvio ({DetalleEnvio(envio)})", ct);
        var exponer = !await EsMiembroDeOtroTenantAsync(inv.PersonaId, inv.TenantId, ct);
        return ArmarInvitacionDto(inv, persona, rol, exponerToken: exponer) with { Envio = envio };
    }

    public async Task<bool> CancelarInvitacionAsync(Guid invitacionId, CancellationToken ct)
    {
        var inv = await _db.UsuarioInvitaciones.FirstOrDefaultAsync(i => i.Id == invitacionId, ct);
        if (inv is null) return false;
        inv.Estado = EstadoInvitacion.Cancelada;
        inv.CanceladaAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        await RegistrarAuditoriaAsync(TipoEventoAuditoria.InvitacionCancelada, _tenantContext.CurrentTenantId, invitacionId, null, ct);
        return true;
    }

    public async Task<IReadOnlyList<InvitacionDto>> ListarPendientesAsync(CancellationToken ct)
    {
        var lista = await _db.UsuarioInvitaciones
            .AsNoTracking()
            .Include(i => i.Persona)
            .Include(i => i.Rol)
            .Where(i => i.Estado == EstadoInvitacion.Pendiente)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync(ct);
        return lista.Select(i => ArmarInvitacionDto(i, i.Persona!, i.Rol!)).ToList();
    }

    public async Task<InvitacionPublicaDto?> ConsultarInvitacionAsync(string token, CancellationToken ct)
    {
        // Endpoint publico sin tenant en JWT. RLS bloquea SELECT cuando current_tenant_id() es NULL.
        // Usamos la funcion SECURITY DEFINER get_invitacion_publica(token) que ejecuta como owner.
        var conn = _db.Database.GetDbConnection();
        var opened = conn.State != System.Data.ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT * FROM get_invitacion_publica(@t)";
            var p = cmd.CreateParameter(); p.ParameterName = "t"; p.Value = token; cmd.Parameters.Add(p);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return null;

            var estado = (EstadoInvitacion)reader.GetInt32(reader.GetOrdinal("estado"));
            var expiraAt = reader.GetFieldValue<DateTimeOffset>(reader.GetOrdinal("expira_at"));
            var nombres = reader.GetString(reader.GetOrdinal("persona_nombres"));
            var apellidos = reader.GetString(reader.GetOrdinal("persona_apellidos"));
            var email = reader.IsDBNull(reader.GetOrdinal("persona_email")) ? "" : reader.GetString(reader.GetOrdinal("persona_email"));
            var rolNombre = reader.GetString(reader.GetOrdinal("rol_nombre"));
            var copNombre = reader.GetString(reader.GetOrdinal("copropiedad_nombre"));

            return new InvitacionPublicaDto(
                copNombre,
                $"{nombres} {apellidos}",
                email,
                rolNombre,
                estado == EstadoInvitacion.Pendiente,
                expiraAt < DateTimeOffset.UtcNow);
        }
        finally { /* no cerramos: reusable */ }
    }

    public async Task<AceptarInvitacionResponse> AceptarInvitacionAsync(AceptarInvitacionRequest req, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.Token)) throw new InvalidOperationException("Token requerido.");
        if (req.Password != req.ConfirmPassword) throw new InvalidOperationException("Las contrasenas no coinciden.");
        if ((req.Password ?? "").Length < 10) throw new InvalidOperationException("La contrasena debe tener al menos 10 caracteres.");

        // Endpoint publico: leemos la invitacion via SECURITY DEFINER y luego activamos el tenant
        // para hacer todas las escrituras RLS-compliant en la misma conexion.
        Guid invId, tenantIdInv, personaId, rolId;
        EstadoInvitacion estadoInv;
        DateTimeOffset expiraAt, invCreatedAt;

        var conn = _db.Database.GetDbConnection();
        var opened = conn.State != System.Data.ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, tenant_id, persona_id, rol_id, estado, expira_at, created_at FROM get_invitacion_publica(@t)";
            var p = cmd.CreateParameter(); p.ParameterName = "t"; p.Value = req.Token; cmd.Parameters.Add(p);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            if (!await rd.ReadAsync(ct))
                throw new InvalidOperationException("Invitacion no encontrada o ya utilizada.");
            invId = rd.GetGuid(0);
            tenantIdInv = rd.GetGuid(1);
            personaId = rd.GetGuid(2);
            rolId = rd.GetGuid(3);
            estadoInv = (EstadoInvitacion)rd.GetInt32(4);
            expiraAt = rd.GetFieldValue<DateTimeOffset>(5);
            invCreatedAt = rd.GetFieldValue<DateTimeOffset>(6);
        }

        if (estadoInv != EstadoInvitacion.Pendiente)
            throw new InvalidOperationException($"Invitacion en estado {estadoInv}, no se puede aceptar.");
        if (expiraAt < DateTimeOffset.UtcNow)
            throw new InvalidOperationException("Invitacion expirada. Pide al administrador que regenere el link.");

        // Activamos tenant en la sesion para que RLS WITH CHECK permita los UPDATE/INSERT
        await using (var cmdSet = conn.CreateCommand())
        {
            cmdSet.CommandText = "SELECT set_config('app.tenant_id', @tid, false)";
            var p = cmdSet.CreateParameter(); p.ParameterName = "tid"; p.Value = tenantIdInv.ToString(); cmdSet.Parameters.Add(p);
            await cmdSet.ExecuteNonQueryAsync(ct);
        }
        _tenantContext.SetTenant(tenantIdInv);

        // Releemos los entities ahora con tenant activo
        var inv = await _db.UsuarioInvitaciones.FirstAsync(i => i.Id == invId, ct);
        inv.Persona = await _db.Personas.IgnoreQueryFilters().FirstAsync(p => p.Id == personaId, ct);
        inv.Rol = await _db.RolesCopropiedad.FirstAsync(r => r.Id == rolId, ct);

        var email = inv.Persona!.Email
            ?? throw new InvalidOperationException("La persona no tiene email registrado. Pide al admin que lo agregue.");

        // S-02: una persona tiene UNA sola cuenta. Si ya existe una cuenta ligada a esta persona (bajo
        // cualquier correo), NO se crea otra: evita que una invitacion -aun si el correo de la persona fue
        // alterado desde el directorio- genere una segunda cuenta que herede sus tenants/roles via
        // get_tenants_for_persona (secuestro de identidad hacia otro tenant).
        var cuentaPersona = await _db.Users.FirstOrDefaultAsync(u => u.PersonaId == personaId, ct);
        if (cuentaPersona is not null && !string.Equals(cuentaPersona.Email, email, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Esta persona ya tiene una cuenta registrada. Inicia sesion con esa cuenta para aceptar la invitacion.");

        // Crea ApplicationUser si no existe (idempotente)
        var appUser = await _userManager.FindByEmailAsync(email);
        if (appUser is null)
        {
            appUser = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                PersonaId = inv.Persona.Id
            };
            var result = await _userManager.CreateAsync(appUser, req.Password);
            if (!result.Succeeded)
                throw new InvalidOperationException("No se pudo crear la cuenta: " + string.Join("; ", result.Errors.Select(e => e.Description)));
        }
        else if (appUser.PersonaId is null)
        {
            appUser.PersonaId = inv.Persona.Id;
            await _userManager.UpdateAsync(appUser);
        }

        // Crea o reactiva UsuarioTenant
        var ut = await _db.UsuariosTenant.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TenantId == inv.TenantId && u.PersonaId == inv.PersonaId, ct);
        if (ut is null)
        {
            ut = new UsuarioTenant
            {
                TenantId = inv.TenantId,
                PersonaId = inv.PersonaId,
                RolId = inv.RolId,
                Rol = inv.Rol!.Nombre,
                Estado = EstadoUsuarioTenant.Activo,
                FechaActivacion = DateTimeOffset.UtcNow,
                FechaInvitacion = inv.CreatedAt
            };
            _db.UsuariosTenant.Add(ut);
        }
        else
        {
            ut.RolId = inv.RolId;
            ut.Rol = inv.Rol!.Nombre;
            ut.Estado = EstadoUsuarioTenant.Activo;
            ut.FechaActivacion = DateTimeOffset.UtcNow;
            ut.MotivoRevocacion = null;
            ut.FechaRevocacion = null;
        }

        // Si la invitacion apunta a un tablero (externo invitado a colaborar), lo agregamos como miembro.
        if (inv.TableroId is Guid tableroId)
        {
            var yaMiembro = await _db.TableroUsuarios
                .AnyAsync(tu => tu.TableroId == tableroId && tu.PersonaId == inv.PersonaId, ct);
            if (!yaMiembro)
            {
                _db.TableroUsuarios.Add(new TableroUsuario
                {
                    TenantId = inv.TenantId,
                    TableroId = tableroId,
                    PersonaId = inv.PersonaId
                });
            }
        }

        inv.Estado = EstadoInvitacion.Aceptada;
        inv.AceptadaAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await ActivarColaboradorOrgPendienteAsync(inv.PersonaId, appUser.Id, ct);

        // Genera JWT para login inmediato
        var (token, _) = _tokenService.IssueAccessToken(appUser, inv.TenantId);
        var tenantNombre = (await _db.Tenants.FirstOrDefaultAsync(t => t.Id == inv.TenantId, ct))?.Nombre ?? "";

        await RegistrarAuditoriaAsync(TipoEventoAuditoria.InvitacionAceptada, inv.TenantId, inv.Id, email, ct);
        await RegistrarAuditoriaAsync(TipoEventoAuditoria.AccesoOtorgado, inv.TenantId, ut.Id, email, ct);

        return new AceptarInvitacionResponse(true, email, token,
            inv.TenantId, tenantNombre,
            $"Bienvenido a {tenantNombre}. Tu acceso esta activo.");
    }

    // ===================== Cambio de rol / revocar =====================

    public async Task<bool> CambiarRolAsync(Guid usuarioTenantId, CambiarRolUsuarioRequest req, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return false;
        var rol = await _db.RolesCopropiedad.FirstOrDefaultAsync(r => r.Id == req.RolId, ct)
            ?? throw new InvalidOperationException("Rol no encontrado.");

        // RN-validacion: no quitar Administrador al ultimo activo
        if (ut.Rol == "Administrador" && rol.Nombre != "Administrador")
        {
            var adminsActivos = await _db.UsuariosTenant
                .CountAsync(u => u.Rol == "Administrador" && u.Estado == EstadoUsuarioTenant.Activo, ct);
            if (adminsActivos <= 1)
                throw new InvalidOperationException("No puedes quitar el rol Administrador al ultimo activo de la copropiedad.");
        }

        ut.RolId = rol.Id;
        ut.Rol = rol.Nombre;
        // Mantener el join multi-rol consistente con el cambio de rol principal (2.5 v2.0).
        var existRol1 = await _db.UsuarioTenantRoles.Where(x => x.UsuarioTenantId == ut.Id).ToListAsync(ct);
        _db.UsuarioTenantRoles.RemoveRange(existRol1);
        _db.UsuarioTenantRoles.Add(new UsuarioTenantRol { TenantId = ut.TenantId, UsuarioTenantId = ut.Id, RolId = rol.Id });
        await _db.SaveChangesAsync(ct);
        await RegistrarAuditoriaAsync(TipoEventoAuditoria.RolCambiado, ut.TenantId, ut.Id, rol.Nombre, ct);
        return true;
    }

    // ===================== Multi-rol / Cargo (2.5 v2.0) =====================

    /// <summary>Reemplaza el conjunto COMPLETO de roles de un usuario (chips). Sincroniza el rol principal
    /// (UsuarioTenant.RolId/Rol = el primero). Default spec: si queda vacio -> "Portal Residente".
    /// Guard: no deja la copropiedad sin Administrador activo.</summary>
    public async Task<UsuarioPorPersonaDto?> GetPorPersonaAsync(Guid personaId, CancellationToken ct)
    {
        // El filtro de tenant (HasQueryFilter) acota al tenant actual; incluye usuarios "solo directorio"
        // (residentes con acceso), que la bandeja de Usuarios oculta.
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.PersonaId == personaId, ct);
        if (ut is null) return null;
        var rolIds = await _db.UsuarioTenantRoles.Where(x => x.UsuarioTenantId == ut.Id)
            .Select(x => x.RolId).ToListAsync(ct);
        return new UsuarioPorPersonaDto(ut.Id, ut.Estado, rolIds);
    }

    public async Task<bool> ActualizarRolesAsync(Guid usuarioTenantId, ActualizarRolesUsuarioRequest req, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return false;

        var idsPedidos = (req.RolIds ?? Array.Empty<Guid>()).Distinct().ToList();
        var rolesValidos = await _db.RolesCopropiedad.Where(r => idsPedidos.Contains(r.Id)).ToListAsync(ct);
        // Orden estable: respetar el orden en que llegaron los ids.
        rolesValidos = idsPedidos.Select(id => rolesValidos.FirstOrDefault(r => r.Id == id)).Where(r => r is not null).Select(r => r!).ToList();

        if (rolesValidos.Count == 0)
        {
            var portal = await _db.RolesCopropiedad.FirstOrDefaultAsync(r => r.Nombre == "Portal Residente", ct);
            if (portal is not null) rolesValidos.Add(portal);
            if (rolesValidos.Count == 0) throw new InvalidOperationException("Debe quedar al menos un rol.");
        }

        // RN: no quitar el ultimo Administrador activo de la copropiedad.
        var nuevoEsAdmin = rolesValidos.Any(r => r.Nombre == "Administrador");
        if (!nuevoEsAdmin && ut.Estado == EstadoUsuarioTenant.Activo)
        {
            var rolesActuales = await _db.UsuarioTenantRoles.Where(x => x.UsuarioTenantId == ut.Id)
                .Join(_db.RolesCopropiedad, x => x.RolId, r => r.Id, (x, r) => r.Nombre).ToListAsync(ct);
            var eraAdmin = ut.Rol == "Administrador" || rolesActuales.Contains("Administrador");
            if (eraAdmin)
            {
                var otrosAdmins = await _db.UsuarioTenantRoles.Where(x => x.UsuarioTenantId != ut.Id)
                    .Join(_db.RolesCopropiedad.Where(r => r.Nombre == "Administrador"), x => x.RolId, r => r.Id, (x, r) => x.UsuarioTenantId)
                    .Join(_db.UsuariosTenant.Where(u => u.Estado == EstadoUsuarioTenant.Activo), uid => uid, u => u.Id, (uid, u) => u.Id)
                    .Distinct().CountAsync(ct);
                if (otrosAdmins == 0)
                    throw new InvalidOperationException("No puedes quitar el rol Administrador al ultimo activo de la copropiedad.");
            }
        }

        var existentes = await _db.UsuarioTenantRoles.Where(x => x.UsuarioTenantId == ut.Id).ToListAsync(ct);
        _db.UsuarioTenantRoles.RemoveRange(existentes);
        foreach (var r in rolesValidos)
            _db.UsuarioTenantRoles.Add(new UsuarioTenantRol { TenantId = ut.TenantId, UsuarioTenantId = ut.Id, RolId = r.Id });

        var principal = rolesValidos[0];
        ut.RolId = principal.Id;
        ut.Rol = principal.Nombre;

        await _db.SaveChangesAsync(ct);
        await RegistrarAuditoriaAsync(TipoEventoAuditoria.RolCambiado, ut.TenantId, ut.Id, string.Join(", ", rolesValidos.Select(r => r.Nombre)), ct);
        return true;
    }

    /// <summary>2.5 v2.0: crea (o reactiva) el UsuarioTenant en estado Pendiente con TODOS sus roles/cargos.
    /// La persona ya existe en el Directorio; la invitacion/envio la crea el flujo de invitacion aparte.
    /// Devuelve el id del UsuarioTenant.</summary>
    public async Task<Guid> CrearUsuarioEnAltaAsync(CrearUsuarioAltaRequest req, CancellationToken ct)
    {
        var rolIds = (req.RolIds ?? Array.Empty<Guid>()).Distinct().ToList();
        var roles = await _db.RolesCopropiedad.Where(r => rolIds.Contains(r.Id)).ToListAsync(ct);
        roles = rolIds.Select(id => roles.FirstOrDefault(r => r.Id == id)).Where(r => r is not null).Select(r => r!).ToList();
        if (roles.Count == 0)
        {
            var portal = await _db.RolesCopropiedad.FirstOrDefaultAsync(r => r.Nombre == "Portal Residente", ct);
            if (portal is not null) roles.Add(portal);
            if (roles.Count == 0) throw new InvalidOperationException("No hay rol por defecto (Portal Residente).");
        }
        var principal = roles[0];

        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.PersonaId == req.PersonaId, ct);
        if (ut is not null && ut.Estado == EstadoUsuarioTenant.Activo)
            throw new InvalidOperationException("Esta persona ya tiene acceso activo en la copropiedad.");
        if (ut is null)
        {
            ut = new UsuarioTenant
            {
                PersonaId = req.PersonaId,
                RolId = principal.Id,
                Rol = principal.Nombre,
                Estado = EstadoUsuarioTenant.Pendiente,
                FechaInvitacion = DateTimeOffset.UtcNow
            };
            _db.UsuariosTenant.Add(ut);
        }
        else
        {
            ut.RolId = principal.Id; ut.Rol = principal.Nombre;
            ut.Estado = EstadoUsuarioTenant.Pendiente; ut.FechaInvitacion = DateTimeOffset.UtcNow;
            ut.MotivoRevocacion = null; ut.FechaRevocacion = null;
        }
        await _db.SaveChangesAsync(ct);   // el interceptor asigna tenant_id

        var existRoles = await _db.UsuarioTenantRoles.Where(x => x.UsuarioTenantId == ut.Id).ToListAsync(ct);
        _db.UsuarioTenantRoles.RemoveRange(existRoles);
        foreach (var r in roles)
            _db.UsuarioTenantRoles.Add(new UsuarioTenantRol { TenantId = ut.TenantId, UsuarioTenantId = ut.Id, RolId = r.Id });

        var cargos = (req.Cargos ?? Array.Empty<string>()).Select(c => (c ?? string.Empty).Trim())
            .Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var existCargos = await _db.UsuarioTenantCargos.Where(x => x.UsuarioTenantId == ut.Id).ToListAsync(ct);
        _db.UsuarioTenantCargos.RemoveRange(existCargos);
        foreach (var c in cargos)
            _db.UsuarioTenantCargos.Add(new UsuarioTenantCargo { TenantId = ut.TenantId, UsuarioTenantId = ut.Id, Cargo = c });

        await _db.SaveChangesAsync(ct);
        return ut.Id;
    }

    /// <summary>Reemplaza el conjunto de Cargos (descriptivos, no dan permisos) de un usuario. Vacio es valido.</summary>
    public async Task<bool> ActualizarCargosAsync(Guid usuarioTenantId, ActualizarCargosUsuarioRequest req, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return false;

        var cargos = (req.Cargos ?? Array.Empty<string>())
            .Select(c => (c ?? string.Empty).Trim())
            .Where(c => c.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var existentes = await _db.UsuarioTenantCargos.Where(x => x.UsuarioTenantId == ut.Id).ToListAsync(ct);
        _db.UsuarioTenantCargos.RemoveRange(existentes);
        foreach (var c in cargos)
            _db.UsuarioTenantCargos.Add(new UsuarioTenantCargo { TenantId = ut.TenantId, UsuarioTenantId = ut.Id, Cargo = c });

        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Actualiza el celular (Persona.Telefono) resolviendo la Persona desde el UsuarioTenant. El resto
    /// de la identidad (nombre, documento, correo) sigue siendo de solo lectura aqui (se edita en el Directorio).</summary>
    public async Task<bool> ActualizarTelefonoPersonaAsync(Guid usuarioTenantId, ActualizarTelefonoUsuarioRequest req, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return false;
        // personas es global: el UsuarioTenant (tenant-scoped) garantiza que esta Persona es de esta copropiedad.
        var persona = await _db.Personas.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == ut.PersonaId, ct);
        if (persona is null) return false;
        var tel = (req.Telefono ?? string.Empty).Trim();
        persona.Telefono = tel.Length == 0 ? null : tel;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RevocarAccesoAsync(Guid usuarioTenantId, RevocarAccesoRequest req, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return false;

        if (ut.Rol == "Administrador")
        {
            var adminsActivos = await _db.UsuariosTenant
                .CountAsync(u => u.Rol == "Administrador" && u.Estado == EstadoUsuarioTenant.Activo && u.Id != usuarioTenantId, ct);
            if (adminsActivos == 0)
                throw new InvalidOperationException("No puedes revocar el acceso al ultimo Administrador activo.");
        }

        ut.Estado = EstadoUsuarioTenant.Inactivo;
        ut.FechaRevocacion = DateTimeOffset.UtcNow;
        ut.MotivoRevocacion = req.Motivo;
        await _db.SaveChangesAsync(ct);

        // RN-08: revocacion en tiempo real - cerrar sesiones del usuario en este tenant
        var persona = await _db.Personas.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == ut.PersonaId, ct);
        if (persona?.Email is not null)
        {
            var appUser = await _userManager.FindByEmailAsync(persona.Email);
            if (appUser is not null)
            {
                var sesiones = await _db.UsuarioSesiones
                    .Where(s => s.UsuarioId == appUser.Id && s.TenantId == ut.TenantId && s.Activa)
                    .ToListAsync(ct);
                foreach (var s in sesiones) s.Activa = false;
                await _db.SaveChangesAsync(ct);
            }
        }

        await RegistrarAuditoriaAsync(TipoEventoAuditoria.AccesoRevocado, ut.TenantId, ut.Id, req.Motivo, ct);
        return true;
    }

    public async Task<bool> ReactivarUsuarioAsync(Guid usuarioTenantId, CancellationToken ct)
    {
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return false;
        ut.Estado = EstadoUsuarioTenant.Activo;
        ut.MotivoRevocacion = null;
        ut.FechaRevocacion = null;
        await _db.SaveChangesAsync(ct);
        await RegistrarAuditoriaAsync(TipoEventoAuditoria.AccesoOtorgado, ut.TenantId, ut.Id, "reactivacion", ct);
        return true;
    }

    public async Task<bool> InvolucraRolAdministradorAsync(Guid? usuarioTenantId, Guid? personaId, IEnumerable<Guid>? rolIds, CancellationToken ct)
    {
        var ids = (rolIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (ids.Count > 0 && await _db.RolesCopropiedad.AnyAsync(r => ids.Contains(r.Id) && r.Nombre == "Administrador", ct))
            return true;

        UsuarioTenant? ut = null;
        if (usuarioTenantId is { } utId)
            ut = await _db.UsuariosTenant.AsNoTracking().FirstOrDefaultAsync(u => u.Id == utId, ct);
        else if (personaId is { } pId)
            ut = await _db.UsuariosTenant.AsNoTracking().FirstOrDefaultAsync(u => u.PersonaId == pId, ct);
        if (ut is null) return false;
        if (ut.Rol == "Administrador") return true;
        return await _db.UsuarioTenantRoles.Where(x => x.UsuarioTenantId == ut.Id)
            .Join(_db.RolesCopropiedad.Where(r => r.Nombre == "Administrador"), x => x.RolId, r => r.Id, (x, r) => x.Id)
            .AnyAsync(ct);
    }

    // ===================== Restablecer clave (admin de la copropiedad) =====================

    public async Task<RestablecerClaveUsuarioResponse?> RestablecerClaveAsync(
        Guid usuarioTenantId, RestablecerClaveUsuarioRequest req, Guid actorPersonaId, bool actorEsAdmin,
        string? baseUrl, CancellationToken ct)
    {
        // Tenant-scoped (RLS + query filter): un usuario de otra copropiedad no se ve -> null (404).
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return null;

        if (ut.PersonaId == actorPersonaId)
            throw new InvalidOperationException("Para cambiar tu propia contraseña usa Mi perfil.");
        if (ut.Estado != EstadoUsuarioTenant.Activo)
            throw new InvalidOperationException("Solo se puede restablecer la contraseña de un usuario activo.");

        // S-02: una persona = una cuenta. Sin cuenta todavia (no acepto la invitacion) no hay clave que restablecer.
        var user = await _db.Users.FirstOrDefaultAsync(u => u.PersonaId == ut.PersonaId, ct)
            ?? throw new InvalidOperationException("Este usuario aún no ha creado su cuenta. Reenvíale la invitación.");

        // Un no-Administrador con permiso de editar Usuarios no puede tomar la cuenta de un Administrador.
        var esAdminObjetivo = string.Equals(ut.Rol, "Administrador", StringComparison.OrdinalIgnoreCase)
            || await _db.UsuarioTenantRoles.Where(r => r.UsuarioTenantId == ut.Id)
                .Join(_db.RolesCopropiedad, r => r.RolId, rol => rol.Id, (r, rol) => rol.Nombre)
                .AnyAsync(n => n == "Administrador", ct);
        if (esAdminObjetivo && !actorEsAdmin)
            throw new InvalidOperationException("Solo un Administrador puede restablecer la contraseña de otro Administrador.");

        // La cuenta es global: si tambien entra a otra copropiedad (o es de A&D), una clave temporal
        // conocida por ESTE admin le abriria esas otras. Solo se permite el enlace a su propio correo.
        var otrasCopropiedades = await ContarOtrasCopropiedadesAsync(ut.PersonaId, ut.TenantId, ct);
        var email = (user.Email ?? "").Trim();
        var esAyD = email.Length > 0 && await _db.SuperAdminUsuarios.AnyAsync(s => s.Email.ToLower() == email.ToLower(), ct);
        if (otrasCopropiedades > 0 || esAyD)
        {
            var motivo = esAyD ? "también tiene cuenta en la consola A&D" : "también accede a otra copropiedad";
            var enviado = _auth is not null && email.Length > 0 && await _auth.EnviarEnlaceRestablecerAsync(user, baseUrl, ct);
            if (!enviado)
                throw new InvalidOperationException(
                    $"Este usuario {motivo}: por seguridad solo puede recibir un enlace en su correo, y no se pudo enviar. Revisa que su correo esté bien.");
            await RegistrarAuditoriaAsync(TipoEventoAuditoria.ClaveRestablecida, ut.TenantId, ut.Id,
                $"enlace de restablecimiento enviado al correo ({motivo})", ct);
            return new RestablecerClaveUsuarioResponse("enlace", null, ClaveTemporal.EnmascararCorreo(email), motivo);
        }

        var clave = string.IsNullOrWhiteSpace(req.ClaveTemporal) ? ClaveTemporal.Generar() : req.ClaveTemporal.Trim();
        if (ClaveTemporal.ValidarPolitica(clave) is { } err) throw new InvalidOperationException(err);

        // ResetPassword cambia el SecurityStamp: los JWT viejos del usuario ya no pueden refrescarse.
        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var res = await _userManager.ResetPasswordAsync(user, token, clave);
        if (!res.Succeeded)
            throw new InvalidOperationException("No se pudo fijar la contraseña: " + string.Join("; ", res.Errors.Select(e => e.Description)));

        if (!(await _userManager.GetClaimsAsync(user)).Any(c => c.Type == ClaveTemporal.ClaimTipo))
            await _userManager.AddClaimAsync(user, new System.Security.Claims.Claim(ClaveTemporal.ClaimTipo, "1"));
        // Si estaba bloqueado por intentos fallidos, la clave nueva debe servir de inmediato.
        await _userManager.SetLockoutEndDateAsync(user, null);
        await _userManager.ResetAccessFailedCountAsync(user);

        var sesiones = await _db.UsuarioSesiones.Where(s => s.UsuarioId == user.Id && s.Activa).ToListAsync(ct);
        foreach (var s in sesiones) s.Activa = false;
        if (sesiones.Count > 0) await _db.SaveChangesAsync(ct);

        await RegistrarAuditoriaAsync(TipoEventoAuditoria.ClaveRestablecida, ut.TenantId, ut.Id,
            "contraseña temporal fijada por el administrador (debe cambiarla al ingresar)", ct);
        return new RestablecerClaveUsuarioResponse("temporal", clave, null, null);
    }

    // ===================== Acceso con clave temporal (API Super Admin) =====================

    public async Task ValidarEntregaAccesoAsync(string? email, string? telefono, CanalEnvioInvitacion canal, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new InvalidOperationException("La persona no tiene correo y el correo es su usuario para ingresar. Agrégalo antes de darle acceso.");
        if (_notificador is null)
            throw new InvalidOperationException("El envío de accesos no está configurado en este servidor.");
        var c = await _notificador.CanalesAccesoAsync(email, telefono, canal, ct);
        if (!c.Alguno)
            throw new InvalidOperationException("No hay ningún canal para entregar el acceso. "
                + string.Join(" ", new[] { c.MotivoCorreo, c.MotivoWhatsapp }.Where(m => m is not null)));
    }

    public async Task<AccesoEntregadoDto?> ActivarConClaveTemporalAsync(Guid usuarioTenantId, CanalEnvioInvitacion canal, CancellationToken ct)
    {
        // Tenant-scoped (RLS + query filter): un usuario de otra copropiedad no se ve -> null (404).
        var ut = await _db.UsuariosTenant.FirstOrDefaultAsync(u => u.Id == usuarioTenantId, ct);
        if (ut is null) return null;
        if (ut.Estado == EstadoUsuarioTenant.Inactivo)
            throw new InvalidOperationException("El usuario está revocado en esta copropiedad. Reactívalo antes de darle acceso.");

        var persona = await _db.Personas.IgnoreQueryFilters().FirstAsync(p => p.Id == ut.PersonaId, ct);
        var email = persona.Email?.Trim();
        // Antes de crear cuentas o cambiar claves: correo de login y al menos un canal entregable.
        await ValidarEntregaAccesoAsync(email, persona.Telefono, canal, ct);
        var copropiedad = (await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == ut.TenantId, ct))?.Nombre ?? "la copropiedad";

        var user = await _db.Users.FirstOrDefaultAsync(u => u.PersonaId == ut.PersonaId, ct);
        if (user is null)
        {
            // S-02: una persona = una cuenta, y el correo no puede ser ya de la cuenta de OTRA persona.
            if (await _userManager.FindByEmailAsync(email!) is not null)
                throw new InvalidOperationException("Ya existe una cuenta con ese correo que no es de esta persona. Corrige el correo de la persona.");

            var clave = ClaveTemporal.Generar();
            user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, PersonaId = persona.Id };
            var creado = await _userManager.CreateAsync(user, clave);
            if (!creado.Succeeded)
                throw new InvalidOperationException("No se pudo crear la cuenta: " + string.Join("; ", creado.Errors.Select(e => e.Description)));
            await _userManager.AddClaimAsync(user, new System.Security.Claims.Claim(ClaveTemporal.ClaimTipo, "1"));

            await ActivarUsuarioTenantAsync(ut, ct);
            await RegistrarAuditoriaAsync(TipoEventoAuditoria.AccesoOtorgado, ut.TenantId, ut.Id,
                "cuenta creada con contraseña temporal (debe cambiarla al ingresar)", ct);
            return await EntregarClaveTemporalAsync(ut, persona, email!, clave, canal, copropiedad, cuentaCreada: true, ct);
        }

        // Ya tiene cuenta: si estaba pendiente en esta copropiedad, su cuenta ya le da acceso.
        if (ut.Estado == EstadoUsuarioTenant.Pendiente)
        {
            await ActivarUsuarioTenantAsync(ut, ct);
            await RegistrarAuditoriaAsync(TipoEventoAuditoria.AccesoOtorgado, ut.TenantId, ut.Id,
                "acceso activado con su cuenta existente", ct);
        }

        // Misma regla que el admin de la copropiedad: otra copropiedad o A&D -> solo enlace a su correo.
        var r = (await RestablecerClaveAsync(ut.Id, new RestablecerClaveUsuarioRequest(null), Guid.Empty, actorEsAdmin: true, baseUrl: null, ct))!;
        if (r.Modo == "enlace")
            return new AccesoEntregadoDto("enlace", new[] { "correo" }, r.CorreoEnmascarado, Array.Empty<string>(), r.Motivo, CuentaCreada: false);
        return await EntregarClaveTemporalAsync(ut, persona, user.Email ?? email!, r.ClaveTemporal!, canal, copropiedad, cuentaCreada: false, ct);
    }

    /// <summary>Usuario Activo y sus invitaciones pendientes en esta copropiedad marcadas como aceptadas.</summary>
    private async Task ActivarUsuarioTenantAsync(UsuarioTenant ut, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        ut.Estado = EstadoUsuarioTenant.Activo;
        ut.FechaActivacion = ahora;
        ut.FechaRevocacion = null;
        ut.MotivoRevocacion = null;
        var pendientes = await _db.UsuarioInvitaciones
            .Where(i => i.PersonaId == ut.PersonaId && i.Estado == EstadoInvitacion.Pendiente)
            .ToListAsync(ct);
        foreach (var i in pendientes) { i.Estado = EstadoInvitacion.Aceptada; i.AceptadaAt = ahora; }
        await _db.SaveChangesAsync(ct);
        await ActivarColaboradorOrgPendienteAsync(ut.PersonaId, _auditoria?.ActorUsuarioId ?? Guid.Empty, ct);
    }

    /// <summary>
    /// Si la persona es colaboradora de una organizacion (Capa 1) en estado Pendiente, al quedar con cuenta
    /// y acceso pasa a Activo (con su evento en el historial). Las tablas org_* son globales (sin RLS).
    /// </summary>
    private async Task ActivarColaboradorOrgPendienteAsync(Guid personaId, Guid realizadoPor, CancellationToken ct)
    {
        var tieneCuenta = await _db.Users.AnyAsync(u => u.PersonaId == personaId, ct);
        if (!tieneCuenta) return;
        var pendientes = await _db.OrgColaboradores
            .Where(c => c.PersonaId == personaId && c.Estado == EstadoColaborador.Pendiente)
            .ToListAsync(ct);
        if (pendientes.Count == 0) return;
        foreach (var c in pendientes)
        {
            c.Estado = EstadoColaborador.Activo;
            _db.OrgColaboradorHistorial.Add(new OrgColaboradorHistorial
            {
                ColaboradorId = c.Id,
                TipoEvento = TipoEventoEquipo.EstadoCambiado,
                Descripcion = "Cuenta activada: el colaborador pasa de Pendiente a Activo.",
                ValorAnterior = "{\"estado\":\"Pendiente\"}",
                ValorNuevo = "{\"estado\":\"Activo\"}",
                RealizadoPor = realizadoPor,
                OcurridoAt = DateTimeOffset.UtcNow
            });
        }
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Entrega la clave por los canales pedidos. La respuesta nunca la incluye.</summary>
    private async Task<AccesoEntregadoDto> EntregarClaveTemporalAsync(UsuarioTenant ut, Persona persona, string usuarioLogin,
        string clave, CanalEnvioInvitacion canal, string copropiedad, bool cuentaCreada, CancellationToken ct)
    {
        var msg = new AccesoTemporalMensaje($"{persona.Nombres} {persona.Apellidos}".Trim(), usuarioLogin, persona.Telefono,
            copropiedad, clave, ConstruirLinkAbsoluto("/login"));
        var envio = await _notificador!.EnviarAccesoTemporalAsync(msg, canal, ct);

        var entregado = new List<string>();
        var fallidos = new List<string>();
        if (envio.Correo == EstadoEnvioCanal.Enviado) entregado.Add("correo");
        else if (envio.Correo == EstadoEnvioCanal.Fallo) fallidos.Add($"correo: {envio.DetalleCorreo}");
        if (envio.Whatsapp == EstadoEnvioCanal.Enviado) entregado.Add("whatsapp");
        else if (envio.Whatsapp == EstadoEnvioCanal.Fallo) fallidos.Add($"whatsapp: {envio.DetalleWhatsapp}");

        var destino = entregado.Contains("correo") || entregado.Count == 0
            ? ClaveTemporal.EnmascararCorreo(usuarioLogin)
            : EnmascararTelefono(persona.Telefono);
        await RegistrarAuditoriaAsync(TipoEventoAuditoria.ClaveRestablecida, ut.TenantId, ut.Id,
            entregado.Count > 0
                ? $"contraseña temporal entregada por {string.Join(" y ", entregado)} (debe cambiarla al ingresar)"
                : $"contraseña temporal NO entregada ({string.Join("; ", fallidos)})", ct);
        return new AccesoEntregadoDto("temporal", entregado, destino, fallidos,
            entregado.Count == 0 ? "No se pudo entregar la contraseña temporal. Vuelve a intentarlo: se generará otra." : null,
            cuentaCreada);
    }

    private static string? EnmascararTelefono(string? tel)
    {
        var d = new string((tel ?? "").Where(char.IsDigit).ToArray());
        return d.Length < 4 ? null : "***" + d[^4..];
    }

    /// <summary>Copropiedades ACTIVAS de la persona distintas de la actual (SECURITY DEFINER, ve todas).</summary>
    private async Task<int> ContarOtrasCopropiedadesAsync(Guid personaId, Guid tenantActual, CancellationToken ct)
    {
        var conn = _db.Database.GetDbConnection();
        var abrir = conn.State != System.Data.ConnectionState.Open;
        if (abrir) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM get_tenants_for_persona(@p) WHERE tenant_id <> @t";
            var p = cmd.CreateParameter(); p.ParameterName = "p"; p.Value = personaId; cmd.Parameters.Add(p);
            var t = cmd.CreateParameter(); t.ParameterName = "t"; t.Value = tenantActual; cmd.Parameters.Add(t);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        }
        finally { if (abrir) await conn.CloseAsync(); }
    }

    // ===================== Auditoria =====================

    public async Task<IReadOnlyList<AuditoriaEntradaDto>> ListarAuditoriaAsync(int limit, CancellationToken ct)
    {
        limit = limit <= 0 ? 50 : Math.Min(limit, 500);
        var lista = await _db.AccesoAuditorias
            .AsNoTracking()
            .OrderByDescending(a => a.CreatedAt)
            .Take(limit)
            .ToListAsync(ct);

        var actorIds = lista.Where(a => a.ActorUsuarioId.HasValue).Select(a => a.ActorUsuarioId!.Value).Distinct().ToList();
        var actores = await _db.Users
            .Where(u => actorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Email ?? u.UserName ?? "(sin email)", ct);

        return lista.Select(a => new AuditoriaEntradaDto(
            a.Id, a.CreatedAt, a.TipoEvento,
            a.ActorUsuarioId,
            a.ActorUsuarioId.HasValue && actores.TryGetValue(a.ActorUsuarioId.Value, out var nom) ? nom : null,
            a.EntidadAfectadaId, a.IpOrigen, a.Dispositivo, a.Detalle
        )).ToList();
    }

    // ===================== Helpers =====================

    private InvitacionDto ArmarInvitacionDto(UsuarioInvitacion inv, Persona p, Rol r, bool exponerToken = true)
        => new(inv.Id, inv.PersonaId, $"{p.Nombres} {p.Apellidos}", p.Documento,
            inv.RolId, r.Nombre,
            exponerToken ? inv.Token : null, inv.Estado, inv.ExpiraAt, inv.CanalEnvio,
            exponerToken ? $"/invitacion/{inv.Token}" : null);

    private static string GenerarTokenSeguro()
    {
        var bytes = RandomNumberGenerator.GetBytes(48);
        return Convert.ToHexString(bytes).ToLowerInvariant();  // 96 chars hex
    }

    private async Task RegistrarAuditoriaAsync(
        TipoEventoAuditoria tipo, Guid? tenantId, Guid? entidadAfectada, string? detalle, CancellationToken ct)
    {
        _db.AccesoAuditorias.Add(new AccesoAuditoria
        {
            TenantId = tenantId,
            TipoEvento = tipo,
            EntidadAfectadaId = entidadAfectada,
            // API de Super Admin: actor + canal Api + marca "via API" (ver AuditoriaAccesoContexto).
            ActorUsuarioId = _auditoria?.ActorUsuarioId,
            Detalle = string.IsNullOrEmpty(_auditoria?.Marca) ? detalle : $"{_auditoria!.Marca} {detalle}".TrimEnd(),
            IpOrigen = _auditoria?.Ip,
            Canal = _auditoria?.Canal ?? CanalAcceso.Web
        });
        await _db.SaveChangesAsync(ct);
    }
}
