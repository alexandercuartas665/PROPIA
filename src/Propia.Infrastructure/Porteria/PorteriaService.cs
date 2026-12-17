using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Porteria;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Porteria;

/// <summary>
/// Modulo 2.12 Porteria - implementacion MVP (spec v1.0).
/// Ver IPorteriaService para alcance y diferidos.
/// </summary>
public class PorteriaService : IPorteriaService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IHttpContextAccessor _http;
    private readonly Propia.Application.Notificaciones.INotificacionDispatcher _noti;
    private readonly Propia.Application.Tareas.ITareasService _tareas;
    private readonly Propia.Application.Mantenimiento.IMantenimientoService _mantenimiento;

    public PorteriaService(
        PropiaDbContext db,
        ITenantContext tenantContext,
        IHttpContextAccessor http,
        Propia.Application.Notificaciones.INotificacionDispatcher noti,
        Propia.Application.Tareas.ITareasService tareas,
        Propia.Application.Mantenimiento.IMantenimientoService mantenimiento)
    {
        _db = db;
        _tenantContext = tenantContext;
        _http = http;
        _noti = noti;
        _tareas = tareas;
        _mantenimiento = mantenimiento;
    }

    // ===========================================================================
    // Destinatarios (PROPUESTAS 9.2): administracion siempre; el residente si afecta una unidad;
    // vigilancia (inmediato) si es de seguridad.
    // ===========================================================================

    /// <summary>Personas vinculadas activas a la unidad (propietario, arrendatario, residente...).</summary>
    private async Task<List<Guid>> PersonasDeUnidadAsync(Guid unidadId, CancellationToken ct)
        => await _db.UnidadPersonas.AsNoTracking()
            .Where(x => x.UnidadId == unidadId && x.Activo && x.PersonaId != null)
            .Select(x => x.PersonaId!.Value).Distinct().Take(10).ToListAsync(ct);

    /// <summary>Aviso al residente: en el app siempre y, ademas, por el canal configurado para paquetes (WhatsApp/correo).</summary>
    private async Task<int> NotificarResidentesUnidadAsync(Guid unidadId, Guid? entidadOrigen, string asunto, string cuerpo,
        Domain.Enums.PrioridadNotificacion prioridad, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId;
        if (tenantId is null) return 0;
        var personas = await PersonasDeUnidadAsync(unidadId, ct);
        if (personas.Count == 0) return 0;
        var cfg = await GetOrCreateConfigAsync(ct);
        var canales = new List<Domain.Enums.CanalNotificacion> { Domain.Enums.CanalNotificacion.InApp };
        if (cfg.CanalNotificacionPaquetes == CanalNotificacionPaquete.Whatsapp) canales.Add(Domain.Enums.CanalNotificacion.WhatsApp);
        else if (cfg.CanalNotificacionPaquetes == CanalNotificacionPaquete.Email) canales.Add(Domain.Enums.CanalNotificacion.Email);
        await _noti.EnviarLoteAsync(personas.SelectMany(pid => canales.Select(canal =>
            new Propia.Application.Notificaciones.EnviarNotificacionRequest(
                Canal: canal, Cuerpo: cuerpo, TenantId: tenantId, PersonaDestinatariaId: pid,
                Asunto: asunto, Prioridad: prioridad, ModuloOrigenCodigo: "2.12", EntidadOrigenId: entidadOrigen))), ct);
        return personas.Count;
    }

    /// <summary>Vigilancia: el guarda de cada turno activo y los usuarios con cargo de porteria/vigilancia/seguridad.</summary>
    private async Task NotificarVigilanciaAsync(Guid? entidadOrigen, string asunto, string cuerpo, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId;
        if (tenantId is null) return;
        var guardas = await _db.TurnosPorteria.AsNoTracking().Where(t => t.Estado == EstadoTurnoPorteria.Activo)
            .Select(t => t.GuardaPersonaId).ToListAsync(ct);
        var conCargo = await _db.UsuarioTenantCargos.AsNoTracking()
            .Where(c => c.Cargo.ToLower().Contains("porter") || c.Cargo.ToLower().Contains("vigil")
                || c.Cargo.ToLower().Contains("guarda") || c.Cargo.ToLower().Contains("seguridad"))
            .Join(_db.UsuariosTenant.AsNoTracking().Where(u => u.Estado == Domain.Enums.EstadoUsuarioTenant.Activo),
                c => c.UsuarioTenantId, u => u.Id, (c, u) => u.PersonaId)
            .ToListAsync(ct);
        var personas = guardas.Concat(conCargo).Distinct().Take(30).ToList();
        if (personas.Count == 0) return;
        await _noti.EnviarLoteAsync(personas.Select(pid => new Propia.Application.Notificaciones.EnviarNotificacionRequest(
            Canal: Domain.Enums.CanalNotificacion.InApp, Cuerpo: cuerpo, TenantId: tenantId, PersonaDestinatariaId: pid,
            Asunto: asunto, Prioridad: Domain.Enums.PrioridadNotificacion.Critica, ModuloOrigenCodigo: "2.12", EntidadOrigenId: entidadOrigen)), ct);
    }

    private static CorrespondenciaDto MapCorrespondencia(Correspondencia c, string unidad, PorteriaConfiguracion cfg, DateTimeOffset ahora)
        => new(c.Id, c.TurnoId, c.UnidadPrivadaId, unidad,
            c.Tipo, c.Remitente, c.Descripcion, c.Estado, CalcularSemaforo(c, ahora, cfg),
            c.RecibidoAt, c.NotificadoAt, c.EntregadoAt, c.EntregadoA, c.DevueltoAt, c.MotivoDevolucion,
            c.GuardaRecibePersonaId, c.GuardaEntregaPersonaId, c.EntregadoDoc, c.Recordatorios, c.UltimoRecordatorioAt);

    private async Task NotificarAdminsAsync(
        string codigoModulo, Guid? entidadOrigen, string asunto, string cuerpo,
        Domain.Enums.PrioridadNotificacion prioridad, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId;
        if (tenantId is null) return;
        var personaIds = await _db.UsuariosTenant.AsNoTracking()
            .Where(u => u.TenantId == tenantId && u.Estado == Domain.Enums.EstadoUsuarioTenant.Activo)
            .Select(u => u.PersonaId).Distinct().Take(20).ToListAsync(ct);
        if (personaIds.Count == 0) return;
        await _noti.EnviarLoteAsync(personaIds.Select(pid =>
            new Propia.Application.Notificaciones.EnviarNotificacionRequest(
                Canal: Domain.Enums.CanalNotificacion.InApp,
                Cuerpo: cuerpo, TenantId: tenantId, PersonaDestinatariaId: pid,
                Asunto: asunto, Prioridad: prioridad,
                ModuloOrigenCodigo: codigoModulo, EntidadOrigenId: entidadOrigen)), ct);
    }

    private Guid GetUsuarioActualId()
    {
        var sub = _http.HttpContext?.User?.FindFirstValue("user_id");
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }

    private Guid GetPersonaActualId()
    {
        var p = _http.HttpContext?.User?.FindFirstValue("persona_id");
        return Guid.TryParse(p, out var id) ? id : Guid.Empty;
    }

    private Guid RequireTenantId() =>
        _tenantContext.CurrentTenantId
            ?? throw new InvalidOperationException("No hay copropiedad activa.");

    private async Task<PorteriaConfiguracion> GetOrCreateConfigAsync(CancellationToken ct)
    {
        var cfg = await _db.PorteriaConfiguraciones.FirstOrDefaultAsync(ct);
        if (cfg is null)
        {
            cfg = new PorteriaConfiguracion { TenantId = RequireTenantId() };
            _db.PorteriaConfiguraciones.Add(cfg);
            await _db.SaveChangesAsync(ct);
        }
        return cfg;
    }

    // ===========================================================================
    // Turno
    // ===========================================================================

    public async Task<TurnoDto?> GetTurnoActivoAsync(Guid guardaPersonaId, string puntoAcceso, CancellationToken ct)
    {
        var t = await _db.TurnosPorteria.AsNoTracking()
            .FirstOrDefaultAsync(x => x.GuardaPersonaId == guardaPersonaId
                                      && x.PuntoAcceso == puntoAcceso
                                      && x.Estado == EstadoTurnoPorteria.Activo, ct);
        return t is null ? null : await MapTurnoAsync(t, ct);
    }

    public async Task<TurnoDto> AbrirTurnoAsync(AbrirTurnoRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.PuntoAcceso))
            throw new InvalidOperationException("PuntoAcceso obligatorio.");
        var tenantId = RequireTenantId();
        // RN-01: no puede haber otro turno activo para este guarda+punto
        var existe = await _db.TurnosPorteria.AnyAsync(t =>
            t.GuardaPersonaId == req.GuardaPersonaId
            && t.PuntoAcceso == req.PuntoAcceso
            && t.Estado == EstadoTurnoPorteria.Activo, ct);
        if (existe)
            throw new InvalidOperationException("RN-01: ya existe un turno activo para este guarda y punto de acceso.");

        var existePersona = await _db.Personas.AnyAsync(p => p.Id == req.GuardaPersonaId, ct);
        if (!existePersona) throw new InvalidOperationException("Guarda no encontrado en el Directorio.");

        var t = new TurnoPorteria
        {
            TenantId = tenantId,
            GuardaPersonaId = req.GuardaPersonaId,
            PuntoAcceso = req.PuntoAcceso.Trim(),
            Estado = EstadoTurnoPorteria.Activo,
            FechaApertura = DateTimeOffset.UtcNow
        };
        _db.TurnosPorteria.Add(t);
        await _db.SaveChangesAsync(ct);
        return await MapTurnoAsync(t, ct);
    }

    public async Task<TurnoDto> CerrarTurnoAsync(Guid turnoId, CerrarTurnoRequest req, CancellationToken ct)
    {
        var t = await _db.TurnosPorteria.FirstOrDefaultAsync(x => x.Id == turnoId, ct)
            ?? throw new InvalidOperationException("Turno no encontrado.");
        if (t.Estado == EstadoTurnoPorteria.Cerrado)
            throw new InvalidOperationException("El turno ya esta cerrado.");
        t.Estado = EstadoTurnoPorteria.Cerrado;
        t.FechaCierre = DateTimeOffset.UtcNow;
        t.NotaCierre = req.NotaCierre?.Trim();
        t.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return await MapTurnoAsync(t, ct);
    }

    public async Task<ResumenTurnoDto> GetResumenTurnoAsync(Guid turnoId, CancellationToken ct)
    {
        var ingresos = await _db.RegistrosVisita.AsNoTracking()
            .CountAsync(r => r.TurnoId == turnoId && r.TipoEvento == TipoEventoAccesoPorteria.Ingreso, ct);
        var egresos = await _db.RegistrosVisita.AsNoTracking()
            .CountAsync(r => r.TurnoId == turnoId && r.TipoEvento == TipoEventoAccesoPorteria.Egreso, ct);
        var personasDentro = Math.Max(0, ingresos - egresos);
        var vehIn = await _db.RegistrosVehiculo.AsNoTracking()
            .CountAsync(r => r.TurnoId == turnoId && r.TipoEvento == TipoEventoAccesoPorteria.Ingreso, ct);
        var vehOut = await _db.RegistrosVehiculo.AsNoTracking()
            .CountAsync(r => r.TurnoId == turnoId && r.TipoEvento == TipoEventoAccesoPorteria.Egreso, ct);
        var vehDentro = Math.Max(0, vehIn - vehOut);
        var paqRecibidos = await _db.Correspondencias.AsNoTracking().CountAsync(c => c.TurnoId == turnoId, ct);
        var paqEntregados = await _db.Correspondencias.AsNoTracking()
            .CountAsync(c => c.TurnoId == turnoId && c.Estado == EstadoCorrespondencia.Entregado, ct);
        var paqPend = await _db.Correspondencias.AsNoTracking()
            .CountAsync(c => c.Estado == EstadoCorrespondencia.Recibido || c.Estado == EstadoCorrespondencia.Notificado, ct);
        var novedades = await _db.NovedadesTurno.AsNoTracking().CountAsync(n => n.TurnoId == turnoId, ct);
        return new ResumenTurnoDto(ingresos, egresos, personasDentro, vehDentro,
            paqRecibidos, paqEntregados, paqPend, novedades);
    }

    public async Task<IReadOnlyList<TurnoDto>> ListarTurnosAsync(DateOnly? desde, DateOnly? hasta, CancellationToken ct)
    {
        var q = _db.TurnosPorteria.AsNoTracking().AsQueryable();
        if (desde is { } d)
        {
            var dt = new DateTimeOffset(DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc));
            q = q.Where(t => t.FechaApertura >= dt);
        }
        if (hasta is { } h)
        {
            var dt = new DateTimeOffset(DateTime.SpecifyKind(h.ToDateTime(TimeOnly.MaxValue), DateTimeKind.Utc));
            q = q.Where(t => t.FechaApertura <= dt);
        }
        var list = await q.OrderByDescending(t => t.FechaApertura).Take(100).ToListAsync(ct);
        var result = new List<TurnoDto>(list.Count);
        foreach (var t in list) result.Add(await MapTurnoAsync(t, ct));
        return result;
    }

    private async Task<TurnoDto> MapTurnoAsync(TurnoPorteria t, CancellationToken ct)
    {
        var guarda = await _db.Personas.AsNoTracking()
            .Where(p => p.Id == t.GuardaPersonaId)
            .Select(p => p.Nombres + " " + p.Apellidos)
            .FirstOrDefaultAsync(ct) ?? "(guarda)";
        var ingresos = await _db.RegistrosVisita.AsNoTracking()
            .CountAsync(r => r.TurnoId == t.Id && r.TipoEvento == TipoEventoAccesoPorteria.Ingreso, ct);
        var egresos = await _db.RegistrosVisita.AsNoTracking()
            .CountAsync(r => r.TurnoId == t.Id && r.TipoEvento == TipoEventoAccesoPorteria.Egreso, ct);
        var paquetes = await _db.Correspondencias.AsNoTracking().CountAsync(c => c.TurnoId == t.Id, ct);
        var novedades = await _db.NovedadesTurno.AsNoTracking().CountAsync(n => n.TurnoId == t.Id, ct);
        return new TurnoDto(t.Id, t.GuardaPersonaId, guarda, t.PuntoAcceso, t.Estado,
            t.FechaApertura, t.FechaCierre, t.NotaCierre, ingresos, egresos, paquetes, novedades);
    }

    // ===========================================================================
    // Visitantes frecuentes
    // ===========================================================================

    public async Task<IReadOnlyList<VisitanteFrecuenteDto>> BuscarVisitantesFrecuentesAsync(string? query, CancellationToken ct)
    {
        var q = _db.VisitantesFrecuentes.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var t = query.Trim().ToLower();
            q = q.Where(v => v.Nombre.ToLower().Contains(t) || (v.Documento != null && v.Documento.Contains(t)));
        }
        return await q.OrderByDescending(v => v.UltimoIngresoAt ?? v.CreatedAt).Take(25)
            .Select(v => new VisitanteFrecuenteDto(v.Id, v.Nombre, v.Documento, v.TipoDocumento, v.UltimoIngresoAt, v.TotalVisitas))
            .ToListAsync(ct);
    }

    // ===========================================================================
    // Autorizaciones previas
    // ===========================================================================

    public async Task<IReadOnlyList<AutorizacionPreviaDto>> ListarAutorizacionesAsync(
        EstadoAutorizacion? estado, Guid? unidadId, CancellationToken ct)
    {
        var q = _db.AutorizacionesPrevia.AsNoTracking().AsQueryable();
        if (estado is { } e) q = q.Where(a => a.Estado == e);
        if (unidadId is { } u) q = q.Where(a => a.UnidadPrivadaId == u);
        var list = await q.OrderByDescending(a => a.CreatedAt).Take(200)
            .Select(a => new
            {
                a.Id,
                a.UnidadPrivadaId,
                UnidadNumero = _db.UnidadesPrivadas.Where(up => up.Id == a.UnidadPrivadaId).Select(up => up.Numero).FirstOrDefault() ?? "",
                a.Origen,
                a.NombreVisitante,
                a.DocumentoVisitante,
                a.TipoVisitante,
                a.TipoVisitanteClave,
                a.VigenciaInicio,
                a.VigenciaFin,
                a.NotaPortero,
                a.Estado,
                a.UsosMaximos,
                a.UsosRealizados,
                Codigo = _db.CodigosIngreso.Where(c => c.AutorizacionId == a.Id).Select(c => c.CodigoNumerico).FirstOrDefault(),
                a.CreatedAt
            })
            .ToListAsync(ct);
        return list.Select(r => new AutorizacionPreviaDto(
            r.Id, r.UnidadPrivadaId, r.UnidadNumero, r.Origen, r.NombreVisitante, r.DocumentoVisitante,
            r.TipoVisitante, r.VigenciaInicio, r.VigenciaFin, r.NotaPortero, r.Estado,
            r.UsosMaximos, r.UsosRealizados, r.Codigo, r.CreatedAt, r.TipoVisitanteClave)).ToList();
    }

    public async Task<AutorizacionPreviaDto?> GetAutorizacionAsync(Guid id, CancellationToken ct)
    {
        var all = await ListarAutorizacionesAsync(null, null, ct);
        return all.FirstOrDefault(a => a.Id == id);
    }

    public async Task<AutorizacionPreviaDto> CrearAutorizacionAsync(CrearAutorizacionRequest req, CancellationToken ct)
    {
        if (req.VigenciaFin <= req.VigenciaInicio)
            throw new InvalidOperationException("RN-04: VigenciaFin debe ser posterior a VigenciaInicio.");
        if (req.VigenciaFin <= DateTimeOffset.UtcNow)
            throw new InvalidOperationException("VigenciaFin debe ser futura.");
        if (req.UsosMaximos < 1)
            throw new InvalidOperationException("UsosMaximos debe ser >= 1.");
        var tenantId = RequireTenantId();
        var existeUnidad = await _db.UnidadesPrivadas.AnyAsync(u => u.Id == req.UnidadPrivadaId, ct);
        if (!existeUnidad) throw new InvalidOperationException("Unidad no encontrada.");

        var a = new AutorizacionPrevia
        {
            TenantId = tenantId,
            UnidadPrivadaId = req.UnidadPrivadaId,
            CreadoPorPersonaId = GetPersonaActualId(),
            Origen = req.Origen,
            NombreVisitante = req.NombreVisitante.Trim(),
            DocumentoVisitante = req.DocumentoVisitante?.Trim(),
            TipoVisitante = req.TipoVisitante,
            TipoVisitanteClave = req.TipoVisitanteClave,   // Ola 4c
            VigenciaInicio = req.VigenciaInicio,
            VigenciaFin = req.VigenciaFin,
            NotaPortero = req.NotaPortero?.Trim(),
            UsosMaximos = req.UsosMaximos,
            Estado = EstadoAutorizacion.Activo
        };
        _db.AutorizacionesPrevia.Add(a);
        await _db.SaveChangesAsync(ct);

        // Generar codigo numerico unico por tenant
        var codigo = await GenerarCodigoUnicoAsync(tenantId, ct);
        var qrPayload = JsonSerializer.Serialize(new
        {
            autorizacionId = a.Id,
            tenantId = tenantId,
            generadoAt = DateTimeOffset.UtcNow,
            nonce = Guid.NewGuid().ToString("N").Substring(0, 16)
        });
        var c = new CodigoIngreso
        {
            TenantId = tenantId,
            AutorizacionId = a.Id,
            CodigoNumerico = codigo,
            QrPayload = qrPayload,
            Estado = EstadoAutorizacion.Activo
        };
        _db.CodigosIngreso.Add(c);
        await _db.SaveChangesAsync(ct);

        return (await GetAutorizacionAsync(a.Id, ct))!;
    }

    private async Task<string> GenerarCodigoUnicoAsync(Guid tenantId, CancellationToken ct)
    {
        // S-14: codigo de ingreso con RNG criptografico (no System.Random, predecible). La busqueda
        // de unicidad va acotada por tenant_id (RLS ya filtra, pero se explicita para claridad).
        for (int i = 0; i < 30; i++)
        {
            var c = System.Security.Cryptography.RandomNumberGenerator.GetInt32(10_000_000, 100_000_000).ToString();
            var ya = await _db.CodigosIngreso.AnyAsync(x => x.TenantId == tenantId && x.CodigoNumerico == c, ct);
            if (!ya) return c;
        }
        throw new InvalidOperationException("No se pudo generar codigo unico.");
    }

    public async Task<bool> RevocarAutorizacionAsync(Guid id, CancellationToken ct)
    {
        var a = await _db.AutorizacionesPrevia.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return false;
        a.Estado = EstadoAutorizacion.Revocado;
        a.UpdatedAt = DateTimeOffset.UtcNow;
        var codigos = await _db.CodigosIngreso.Where(c => c.AutorizacionId == id).ToListAsync(ct);
        foreach (var c in codigos)
        {
            c.Estado = EstadoAutorizacion.Revocado;
            c.UpdatedAt = DateTimeOffset.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<CodigoValidadoDto> ValidarCodigoAsync(ValidarCodigoRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Codigo))
            return new CodigoValidadoDto(false, "Codigo vacio", null);
        var c = await _db.CodigosIngreso.AsNoTracking()
            .FirstOrDefaultAsync(x => x.CodigoNumerico == req.Codigo.Trim(), ct);
        if (c is null) return new CodigoValidadoDto(false, "Codigo no encontrado", null);
        if (c.Estado == EstadoAutorizacion.Usado) return new CodigoValidadoDto(false, "Codigo ya usado", null);
        if (c.Estado == EstadoAutorizacion.Expirado) return new CodigoValidadoDto(false, "Codigo expirado", null);
        if (c.Estado == EstadoAutorizacion.Revocado) return new CodigoValidadoDto(false, "Codigo revocado", null);

        var a = await _db.AutorizacionesPrevia.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.AutorizacionId, ct);
        if (a is null) return new CodigoValidadoDto(false, "Autorizacion no encontrada", null);
        if (a.Estado != EstadoAutorizacion.Activo) return new CodigoValidadoDto(false, "Autorizacion " + a.Estado, null);
        if (DateTimeOffset.UtcNow < a.VigenciaInicio) return new CodigoValidadoDto(false, "Fuera del horario - aun no inicia", null);
        if (DateTimeOffset.UtcNow > a.VigenciaFin) return new CodigoValidadoDto(false, "Fuera del horario - expirado", null);
        if (a.UsosRealizados >= a.UsosMaximos) return new CodigoValidadoDto(false, "Cupo de usos agotado", null);

        var dto = await GetAutorizacionAsync(a.Id, ct);
        return new CodigoValidadoDto(true, null, dto);
    }

    // ===========================================================================
    // Registro visitas
    // ===========================================================================

    public async Task<RegistroVisitaDto> RegistrarVisitaAsync(Guid turnoId, RegistrarVisitaRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("Nombre obligatorio.");
        var tenantId = RequireTenantId();
        var turno = await _db.TurnosPorteria.FirstOrDefaultAsync(t => t.Id == turnoId, ct)
            ?? throw new InvalidOperationException("Turno no encontrado.");
        if (turno.Estado != EstadoTurnoPorteria.Activo)
            throw new InvalidOperationException("El turno no esta activo.");

        var cfg = await GetOrCreateConfigAsync(ct);
        if (cfg.DestinoVisitanteObligatorio && req.DestinoTipo is null)
            throw new InvalidOperationException("RN-07: el destino del visitante es obligatorio.");
        if (req.AutorizacionId is null && !req.AvisoTratamientoConfirmado)
            throw new InvalidOperationException("RN-09: debe confirmar que se informo el aviso de tratamiento de datos.");

        // Si vino con autorizacion, consume cupo + marca codigo si aplica
        AutorizacionPrevia? a = null;
        if (req.AutorizacionId is { } authId)
        {
            a = await _db.AutorizacionesPrevia.FirstOrDefaultAsync(x => x.Id == authId, ct);
            if (a is null) throw new InvalidOperationException("Autorizacion no encontrada.");
            if (a.Estado != EstadoAutorizacion.Activo) throw new InvalidOperationException("Autorizacion no esta Activa.");
            if (a.UsosRealizados >= a.UsosMaximos) throw new InvalidOperationException("Autorizacion sin cupo de usos.");
            a.UsosRealizados++;
            if (a.UsosRealizados >= a.UsosMaximos)
            {
                a.Estado = EstadoAutorizacion.Usado;
                var cods = await _db.CodigosIngreso.Where(c => c.AutorizacionId == authId).ToListAsync(ct);
                foreach (var c in cods)
                {
                    c.Estado = EstadoAutorizacion.Usado;
                    c.UsadoAt = DateTimeOffset.UtcNow;
                }
            }
        }

        // Campos personalizados: serializa a JSON solo los campos validos del tenant.
        string? camposJson = null;
        if (req.CamposValores is { Count: > 0 })
        {
            var validos = (await _db.PorteriaCampos.Where(c => c.TenantId == tenantId).Select(c => c.Id).ToListAsync(ct)).ToHashSet();
            var dict = new Dictionary<string, string?>();
            foreach (var v in req.CamposValores)
            {
                if (!validos.Contains(v.CampoId)) continue;
                var val = string.IsNullOrWhiteSpace(v.Valor) ? null : v.Valor.Trim();
                if (val is not null) dict[v.CampoId.ToString()] = val;
            }
            if (dict.Count > 0) camposJson = JsonSerializer.Serialize(dict);
        }

        var r = new RegistroVisita
        {
            TenantId = tenantId,
            TurnoId = turnoId,
            TipoEvento = req.TipoEvento,
            TipoVisitante = req.TipoVisitante,
            TipoVisitanteClave = req.TipoVisitanteClave,   // Ola 4c: clave estable (base "e:" o propia "c:")
            VisitanteFrecuenteId = req.VisitanteFrecuenteId,
            Nombre = req.Nombre.Trim(),
            Documento = req.Documento?.Trim(),
            TipoDocumento = req.TipoDocumento,
            DestinoTipo = req.DestinoTipo,
            DestinoId = req.DestinoId,
            AutorizacionId = req.AutorizacionId,
            Observacion = req.Observacion?.Trim(),
            Timestamp = DateTimeOffset.UtcNow,
            GuardaPersonaId = turno.GuardaPersonaId,
            AvisoTratamientoConfirmado = req.AvisoTratamientoConfirmado,
            CamposValoresJson = camposJson
        };
        _db.RegistrosVisita.Add(r);

        // Actualizar visitante frecuente
        if (req.VisitanteFrecuenteId is { } vfId)
        {
            var vf = await _db.VisitantesFrecuentes.FirstOrDefaultAsync(v => v.Id == vfId, ct);
            if (vf is not null && req.TipoEvento == TipoEventoAccesoPorteria.Ingreso)
            {
                vf.UltimoIngresoAt = DateTimeOffset.UtcNow;
                vf.TotalVisitas++;
                if (req.AvisoTratamientoConfirmado && !vf.AvisoTratamientoAceptado)
                {
                    vf.AvisoTratamientoAceptado = true;
                    vf.AvisoAceptadoAt = DateTimeOffset.UtcNow;
                }
                vf.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }
        else if (req.TipoEvento == TipoEventoAccesoPorteria.Ingreso
                 && !string.IsNullOrWhiteSpace(req.Documento)
                 && req.AvisoTratamientoConfirmado)
        {
            // Crear visitante frecuente nuevo si confirma aviso y trae documento
            var ya = await _db.VisitantesFrecuentes.FirstOrDefaultAsync(v => v.Documento == req.Documento, ct);
            if (ya is null)
            {
                _db.VisitantesFrecuentes.Add(new VisitanteFrecuente
                {
                    TenantId = tenantId,
                    Nombre = req.Nombre.Trim(),
                    Documento = req.Documento.Trim(),
                    TipoDocumento = req.TipoDocumento,
                    AvisoTratamientoAceptado = true,
                    AvisoAceptadoAt = DateTimeOffset.UtcNow,
                    UltimoIngresoAt = DateTimeOffset.UtcNow,
                    TotalVisitas = 1,
                    PurgaProgramadaAt = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(cfg.RetencionDatosVisitantesDias))
                });
            }
        }

        await _db.SaveChangesAsync(ct);
        return await MapVisitaAsync(r, ct);
    }

    private async Task<RegistroVisitaDto> MapVisitaAsync(RegistroVisita r, CancellationToken ct)
    {
        string? destinoNombre = null;
        if (r.DestinoTipo == DestinoVisita.UnidadPrivada && r.DestinoId.HasValue)
            destinoNombre = await _db.UnidadesPrivadas.Where(u => u.Id == r.DestinoId).Select(u => u.Numero).FirstOrDefaultAsync(ct);
        else if (r.DestinoTipo == DestinoVisita.ZonaComun && r.DestinoId.HasValue)
            destinoNombre = await _db.ZonasComunes.Where(z => z.Id == r.DestinoId).Select(z => z.Nombre).FirstOrDefaultAsync(ct);
        return new RegistroVisitaDto(r.Id, r.TurnoId, r.TipoEvento, r.TipoVisitante, r.Nombre, r.Documento,
            r.DestinoTipo, r.DestinoId, destinoNombre, r.AutorizacionId, r.Observacion, r.Timestamp, r.GuardaPersonaId,
            ParseCamposValores(r.CamposValoresJson), r.TipoVisitanteClave);
    }

    private static IReadOnlyList<PorteriaCampoValorDto>? ParseCamposValores(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string?>>(json);
            if (dict is null || dict.Count == 0) return null;
            var list = new List<PorteriaCampoValorDto>();
            foreach (var kv in dict)
                if (Guid.TryParse(kv.Key, out var id)) list.Add(new PorteriaCampoValorDto(id, kv.Value));
            return list;
        }
        catch { return null; }
    }

    // ----- Campos personalizados (estilo CUBOT.travels) -----
    private static int ClampCol(int c) => c < 1 ? 1 : (c > 2 ? 2 : c);

    public async Task<IReadOnlyList<PorteriaCampoDto>> ListarCamposAsync(CancellationToken ct)
        => await _db.PorteriaCampos.AsNoTracking().OrderBy(c => c.Orden)
            .Select(c => new PorteriaCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.MostrarEnFiltro, c.Columna, c.Descripcion))
            .ToListAsync(ct);

    public async Task<PorteriaCampoDto> CrearCampoAsync(GuardarPorteriaCampoRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Label) || req.Label.Trim().Length < 2)
            throw new InvalidOperationException("Etiqueta minimo 2 caracteres.");
        var tenantId = RequireTenantId();
        var lab = req.Label.Trim();
        if (await _db.PorteriaCampos.AnyAsync(c => c.Label == lab, ct))
            throw new InvalidOperationException("Ya existe un campo con esa etiqueta.");
        var orden = (await _db.PorteriaCampos.Select(c => (int?)c.Orden).MaxAsync(ct) ?? 0) + 1;
        var c2 = new PorteriaCampo
        {
            TenantId = tenantId,
            Label = lab,
            Orden = orden,
            Tipo = req.Tipo,
            Opciones = string.IsNullOrWhiteSpace(req.Opciones) ? null : req.Opciones.Trim(),
            MostrarEnFiltro = req.MostrarEnFiltro,
            Columna = ClampCol(req.Columna),
            Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim()
        };
        _db.PorteriaCampos.Add(c2);
        await _db.SaveChangesAsync(ct);
        return new PorteriaCampoDto(c2.Id, c2.Label, c2.Orden, c2.Tipo, c2.Opciones, c2.MostrarEnFiltro, c2.Columna, c2.Descripcion);
    }

    public async Task<bool> ActualizarCampoAsync(Guid campoId, GuardarPorteriaCampoRequest req, CancellationToken ct)
    {
        var c = await _db.PorteriaCampos.FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (c is null) return false;
        if (string.IsNullOrWhiteSpace(req.Label) || req.Label.Trim().Length < 2)
            throw new InvalidOperationException("Etiqueta minimo 2 caracteres.");
        var lab = req.Label.Trim();
        if (await _db.PorteriaCampos.AnyAsync(x => x.Label == lab && x.Id != campoId, ct))
            throw new InvalidOperationException("Ya existe un campo con esa etiqueta.");
        c.Label = lab; c.Tipo = req.Tipo;
        c.Opciones = string.IsNullOrWhiteSpace(req.Opciones) ? null : req.Opciones.Trim();
        c.MostrarEnFiltro = req.MostrarEnFiltro; c.Columna = ClampCol(req.Columna);
        c.Descripcion = string.IsNullOrWhiteSpace(req.Descripcion) ? null : req.Descripcion.Trim();
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCampoAsync(Guid campoId, CancellationToken ct)
    {
        var c = await _db.PorteriaCampos.FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (c is null) return false;
        _db.PorteriaCampos.Remove(c);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<RegistroVisitaDto>> ListarVisitasAsync(Guid? turnoId, DateOnly? fecha, CancellationToken ct)
    {
        var q = _db.RegistrosVisita.AsNoTracking().AsQueryable();
        if (turnoId is { } t) q = q.Where(r => r.TurnoId == t);
        if (fecha is { } f)
        {
            var (ini, fin) = PorteriaFechas.RangoDia(f);   // dia calendario de Colombia (G-01), [ini, fin)
            q = q.Where(r => r.Timestamp >= ini && r.Timestamp < fin);
        }
        var list = await q.OrderByDescending(r => r.Timestamp).Take(200).ToListAsync(ct);
        var result = new List<RegistroVisitaDto>(list.Count);
        foreach (var r in list) result.Add(await MapVisitaAsync(r, ct));
        return result;
    }

    /// <summary>Eventos de visita de las ultimas <see cref="PorteriaFechas.HorasAdentro"/> horas (base de "Adentro ahora").</summary>
    public async Task<IReadOnlyList<RegistroVisitaDto>> ListarVisitasRecientesAsync(CancellationToken ct)
    {
        var list = await VisitasRecientesAsync(ct);
        var result = new List<RegistroVisitaDto>(list.Count);
        foreach (var r in list.OrderByDescending(r => r.Timestamp)) result.Add(await MapVisitaAsync(r, ct));
        return result;
    }

    private async Task<List<RegistroVisita>> VisitasRecientesAsync(CancellationToken ct)
    {
        var desde = DateTimeOffset.UtcNow.AddHours(-PorteriaFechas.HorasAdentro);
        return await _db.RegistrosVisita.AsNoTracking().Where(r => r.Timestamp >= desde)
            .OrderByDescending(r => r.Timestamp).Take(500).ToListAsync(ct);
    }

    // ===========================================================================
    // Vehiculos
    // ===========================================================================

    public async Task<IReadOnlyList<VehiculoAutorizadoDto>> ListarVehiculosAutorizadosAsync(Guid? unidadId, CancellationToken ct)
    {
        var q = _db.VehiculosAutorizados.AsNoTracking().Where(v => v.Activo);
        if (unidadId is { } u) q = q.Where(v => v.UnidadPrivadaId == u);
        var list = await q
            .Select(v => new
            {
                v.Id,
                v.UnidadPrivadaId,
                UnidadNumero = _db.UnidadesPrivadas.Where(up => up.Id == v.UnidadPrivadaId).Select(up => up.Numero).FirstOrDefault() ?? "",
                v.Placa,
                v.Tipo,
                v.Marca,
                v.Modelo,
                v.Color,
                v.ParqueaderoAsignado,
                v.Activo
            })
            .OrderBy(v => v.UnidadNumero).ThenBy(v => v.Placa)
            .ToListAsync(ct);
        return list.Select(v => new VehiculoAutorizadoDto(v.Id, v.UnidadPrivadaId, v.UnidadNumero,
            v.Placa, v.Tipo, v.Marca, v.Modelo, v.Color, v.ParqueaderoAsignado, v.Activo)).ToList();
    }

    public async Task<VehiculoAutorizadoDto> CrearVehiculoAutorizadoAsync(CrearVehiculoRequest req, CancellationToken ct)
    {
        var placa = MiCopropiedad.VehiculosSync.Validar(req.Placa);
        var tenantId = RequireTenantId();
        var existeUnidad = await _db.UnidadesPrivadas.AnyAsync(u => u.Id == req.UnidadPrivadaId, ct);
        if (!existeUnidad) throw new InvalidOperationException("Unidad no encontrada.");
        // La misma placa en la placa habilitada de ESTA unidad es su espejo, no un duplicado.
        var espejo = await MiCopropiedad.VehiculosSync.PlacaDeAsync(_db, req.UnidadPrivadaId, placa, ct);
        await MiCopropiedad.VehiculosSync.ExigirLibreAsync(_db, placa, espejo?.Id, null, ct);

        var v = new VehiculoAutorizado
        {
            TenantId = tenantId,
            UnidadPrivadaId = req.UnidadPrivadaId,
            Placa = placa,
            Tipo = req.Tipo,
            Marca = req.Marca?.Trim(),
            Modelo = req.Modelo?.Trim(),
            Color = req.Color?.Trim(),
            ParqueaderoAsignado = req.ParqueaderoAsignado?.Trim(),
            Activo = true
        };
        _db.VehiculosAutorizados.Add(v);
        // Espejo en la unidad (pestana Vehiculos de Residentes y ficha de la unidad).
        if (espejo is null) MiCopropiedad.VehiculosSync.AgregarPlaca(_db, tenantId, v.UnidadPrivadaId, placa, req.Tipo);
        await _db.SaveChangesAsync(ct);
        var unidad = await _db.UnidadesPrivadas.AsNoTracking()
            .Where(u => u.Id == v.UnidadPrivadaId).Select(u => u.Numero).FirstOrDefaultAsync(ct) ?? "";
        return new VehiculoAutorizadoDto(v.Id, v.UnidadPrivadaId, unidad, v.Placa, v.Tipo,
            v.Marca, v.Modelo, v.Color, v.ParqueaderoAsignado, v.Activo);
    }

    public async Task<bool> ActualizarVehiculoAutorizadoAsync(Guid id, ActualizarVehiculoRequest req, CancellationToken ct)
    {
        var v = await _db.VehiculosAutorizados.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return false;
        var placa = MiCopropiedad.VehiculosSync.Validar(req.Placa);
        var espejo = await MiCopropiedad.VehiculosSync.PlacaDeAsync(_db, v.UnidadPrivadaId, v.Placa, ct);
        if (placa != v.Placa)
        {
            await MiCopropiedad.VehiculosSync.ExigirLibreAsync(_db, placa, espejo?.Id, id, ct);
            v.Placa = placa;
        }
        v.Tipo = req.Tipo;
        if (espejo is not null) { espejo.Placa = v.Placa; espejo.TipoVehiculo = v.Tipo; }
        else if (v.Activo) MiCopropiedad.VehiculosSync.AgregarPlaca(_db, v.TenantId, v.UnidadPrivadaId, v.Placa, v.Tipo);
        v.Marca = req.Marca?.Trim();
        v.Modelo = req.Modelo?.Trim();
        v.Color = req.Color?.Trim();
        v.ParqueaderoAsignado = req.ParqueaderoAsignado?.Trim();
        v.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DesactivarVehiculoAsync(Guid id, CancellationToken ct)
    {
        var v = await _db.VehiculosAutorizados.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (v is null) return false;
        v.Activo = false;
        v.UpdatedAt = DateTimeOffset.UtcNow;
        // Espejo: la placa deja de estar habilitada en la unidad.
        if (await MiCopropiedad.VehiculosSync.PlacaDeAsync(_db, v.UnidadPrivadaId, v.Placa, ct) is { } espejo)
            _db.UnidadPlacas.Remove(espejo);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private static string NormalizarPlaca(string placa)
    {
        if (string.IsNullOrWhiteSpace(placa)) return string.Empty;
        var clean = new string(placa.Where(c => char.IsLetterOrDigit(c)).ToArray()).ToUpperInvariant();
        return clean.Length > 10 ? clean.Substring(0, 10) : clean;
    }

    public async Task<RegistroVehiculoDto> RegistrarVehiculoAsync(Guid turnoId, RegistrarVehiculoRequest req, CancellationToken ct)
    {
        var tenantId = RequireTenantId();
        var turno = await _db.TurnosPorteria.FirstOrDefaultAsync(t => t.Id == turnoId, ct)
            ?? throw new InvalidOperationException("Turno no encontrado.");
        if (turno.Estado != EstadoTurnoPorteria.Activo)
            throw new InvalidOperationException("El turno no esta activo.");

        var placa = NormalizarPlaca(req.Placa);
        if (string.IsNullOrEmpty(placa)) throw new InvalidOperationException("Placa obligatoria.");

        var auto = await _db.VehiculosAutorizados.AsNoTracking()
            .FirstOrDefaultAsync(v => v.Placa == placa && v.Activo, ct);

        var r = new RegistroVehiculo
        {
            TenantId = tenantId,
            TurnoId = turnoId,
            TipoEvento = req.TipoEvento,
            Placa = placa,
            VehiculoAutorizadoId = auto?.Id,
            UnidadPrivadaId = auto?.UnidadPrivadaId,
            EsVisita = auto is null,
            Conductor = req.Conductor?.Trim(),
            Observacion = req.Observacion?.Trim(),
            OrigenRegistro = OrigenRegistroVehiculo.Manual,
            Timestamp = DateTimeOffset.UtcNow,
            GuardaPersonaId = turno.GuardaPersonaId
        };
        _db.RegistrosVehiculo.Add(r);
        await _db.SaveChangesAsync(ct);
        return await MapVehiculoAsync(r, ct);
    }

    private async Task<RegistroVehiculoDto> MapVehiculoAsync(RegistroVehiculo r, CancellationToken ct)
    {
        string? unidadNombre = null;
        if (r.UnidadPrivadaId.HasValue)
            unidadNombre = await _db.UnidadesPrivadas.Where(u => u.Id == r.UnidadPrivadaId).Select(u => u.Numero).FirstOrDefaultAsync(ct);
        return new RegistroVehiculoDto(r.Id, r.TurnoId, r.TipoEvento, r.Placa, r.VehiculoAutorizadoId,
            r.UnidadPrivadaId, unidadNombre, r.EsVisita, r.Conductor, r.OrigenRegistro, r.Timestamp);
    }

    public async Task<IReadOnlyList<RegistroVehiculoDto>> ListarRegistrosVehiculoAsync(Guid? turnoId, DateOnly? fecha, CancellationToken ct)
    {
        var q = _db.RegistrosVehiculo.AsNoTracking().AsQueryable();
        if (turnoId is { } t) q = q.Where(r => r.TurnoId == t);
        if (fecha is { } f)
        {
            var (ini, fin) = PorteriaFechas.RangoDia(f);   // dia calendario de Colombia (G-01), [ini, fin)
            q = q.Where(r => r.Timestamp >= ini && r.Timestamp < fin);
        }
        var list = await q.OrderByDescending(r => r.Timestamp).Take(200).ToListAsync(ct);
        var result = new List<RegistroVehiculoDto>(list.Count);
        foreach (var r in list) result.Add(await MapVehiculoAsync(r, ct));
        return result;
    }

    // ===========================================================================
    // Correspondencia
    // ===========================================================================

    public async Task<IReadOnlyList<CorrespondenciaDto>> ListarCorrespondenciaAsync(EstadoCorrespondencia? estado, Guid? unidadId, CancellationToken ct)
    {
        var cfg = await GetOrCreateConfigAsync(ct);
        var q = _db.Correspondencias.AsNoTracking().AsQueryable();
        if (estado is { } e) q = q.Where(c => c.Estado == e);
        if (unidadId is { } u) q = q.Where(c => c.UnidadPrivadaId == u);
        var list = await q.OrderByDescending(c => c.RecibidoAt).Take(200).ToListAsync(ct);
        var ahora = DateTimeOffset.UtcNow;
        var result = new List<CorrespondenciaDto>(list.Count);
        foreach (var c in list)
        {
            var unidad = await _db.UnidadesPrivadas.AsNoTracking().Where(up => up.Id == c.UnidadPrivadaId).Select(up => up.Numero).FirstOrDefaultAsync(ct) ?? "";
            result.Add(MapCorrespondencia(c, unidad, cfg, ahora));
        }
        return result;
    }

    private static SemaforoPaquete CalcularSemaforo(Correspondencia c, DateTimeOffset ahora, PorteriaConfiguracion cfg)
    {
        if (c.Estado != EstadoCorrespondencia.Recibido && c.Estado != EstadoCorrespondencia.Notificado)
            return SemaforoPaquete.Verde;
        var minutos = (ahora - c.RecibidoAt).TotalMinutes;
        if (minutos >= cfg.UmbralPaqueteRojoMin) return SemaforoPaquete.Rojo;
        if (minutos >= cfg.UmbralPaqueteAmarilloMin) return SemaforoPaquete.Amarillo;
        return SemaforoPaquete.Verde;
    }

    public async Task<CorrespondenciaDto> RegistrarCorrespondenciaAsync(Guid turnoId, RegistrarCorrespondenciaRequest req, CancellationToken ct)
    {
        var tenantId = RequireTenantId();
        var turno = await _db.TurnosPorteria.FirstOrDefaultAsync(t => t.Id == turnoId, ct)
            ?? throw new InvalidOperationException("Turno no encontrado.");
        if (turno.Estado != EstadoTurnoPorteria.Activo)
            throw new InvalidOperationException("El turno no esta activo.");
        var existeUnidad = await _db.UnidadesPrivadas.AnyAsync(u => u.Id == req.UnidadPrivadaId, ct);
        if (!existeUnidad) throw new InvalidOperationException("Unidad no encontrada.");

        var c = new Correspondencia
        {
            TenantId = tenantId,
            TurnoId = turnoId,
            UnidadPrivadaId = req.UnidadPrivadaId,
            Tipo = req.Tipo,
            Remitente = req.Remitente?.Trim(),
            Descripcion = req.Descripcion?.Trim(),
            Estado = EstadoCorrespondencia.Notificado, // MVP: T.2 esta pendiente, marcamos Notificado
            RecibidoAt = DateTimeOffset.UtcNow,
            NotificadoAt = DateTimeOffset.UtcNow,
            GuardaRecibePersonaId = turno.GuardaPersonaId
        };
        _db.Correspondencias.Add(c);
        await _db.SaveChangesAsync(ct);
        var cfg = await GetOrCreateConfigAsync(ct);
        var unidad = await _db.UnidadesPrivadas.AsNoTracking().Where(up => up.Id == c.UnidadPrivadaId).Select(up => up.Numero).FirstOrDefaultAsync(ct) ?? "";

        await NotificarAdminsAsync("2.12", c.Id,
            $"Correspondencia recibida - Unidad {unidad}",
            $"Llego correspondencia para la unidad {unidad}. Tipo: {c.Tipo}. Remitente: {c.Remitente ?? "-"}.",
            Domain.Enums.PrioridadNotificacion.Normal, ct);
        // El residente de la unidad es quien tiene que saberlo (antes solo se avisaba a la administracion).
        await NotificarResidentesUnidadAsync(c.UnidadPrivadaId, c.Id,
            $"Tienes {TipoCorrespondenciaTexto(c.Tipo)} en portería",
            $"Llegó {TipoCorrespondenciaTexto(c.Tipo)} para la unidad {unidad}{(string.IsNullOrWhiteSpace(c.Remitente) ? "" : $" de {c.Remitente}")}. Puedes recogerlo en portería.",
            Domain.Enums.PrioridadNotificacion.Normal, ct);

        return MapCorrespondencia(c, unidad, cfg, DateTimeOffset.UtcNow);
    }

    private static string TipoCorrespondenciaTexto(TipoCorrespondencia t) => t switch
    {
        TipoCorrespondencia.Paquete => "un paquete",
        TipoCorrespondencia.Encomienda => "una encomienda",
        TipoCorrespondencia.Carta => "una carta",
        TipoCorrespondencia.Documento => "un documento",
        _ => "correspondencia"
    };

    public async Task<CorrespondenciaDto?> RenotificarCorrespondenciaAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.Correspondencias.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return null;
        if (c.Estado is not (EstadoCorrespondencia.Recibido or EstadoCorrespondencia.Notificado))
            throw new InvalidOperationException("El paquete ya fue entregado o devuelto.");
        var unidad = await _db.UnidadesPrivadas.AsNoTracking().Where(u => u.Id == c.UnidadPrivadaId).Select(u => u.Numero).FirstOrDefaultAsync(ct) ?? "";
        var ahora = DateTimeOffset.UtcNow;
        c.Estado = EstadoCorrespondencia.Notificado;
        c.NotificadoAt = ahora;
        c.Recordatorios += 1;
        c.UltimoRecordatorioAt = ahora;
        c.UpdatedAt = ahora;
        await _db.SaveChangesAsync(ct);
        var horas = (int)(ahora - c.RecibidoAt).TotalHours;
        await NotificarResidentesUnidadAsync(c.UnidadPrivadaId, c.Id,
            $"Recordatorio: {TipoCorrespondenciaTexto(c.Tipo)} en portería",
            $"Recuerda que tienes {TipoCorrespondenciaTexto(c.Tipo)} en portería para la unidad {unidad}{(horas >= 1 ? $" desde hace {horas} h" : "")}. Puedes recogerlo cuando quieras.",
            Domain.Enums.PrioridadNotificacion.Normal, ct);
        return MapCorrespondencia(c, unidad, await GetOrCreateConfigAsync(ct), ahora);
    }

    public async Task<bool> EntregarCorrespondenciaAsync(Guid id, EntregarCorrespondenciaRequest req, CancellationToken ct)
    {
        var c = await _db.Correspondencias.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        if (c.Estado == EstadoCorrespondencia.Entregado) return true;
        if (c.Estado == EstadoCorrespondencia.Devuelto)
            throw new InvalidOperationException("Correspondencia ya devuelta - no puede entregarse.");
        // Constancia de la entrega: quien retira es obligatorio; el documento es opcional.
        if (string.IsNullOrWhiteSpace(req.EntregadoA))
            throw new InvalidOperationException("Indica quién retira el paquete.");
        c.Estado = EstadoCorrespondencia.Entregado;
        c.EntregadoAt = DateTimeOffset.UtcNow;
        c.EntregadoA = Recortar(req.EntregadoA.Trim(), 200);
        c.EntregadoDoc = string.IsNullOrWhiteSpace(req.EntregadoDoc) ? null : Recortar(req.EntregadoDoc.Trim(), 60);
        c.GuardaEntregaPersonaId = GetPersonaActualId();
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DevolverCorrespondenciaAsync(Guid id, DevolverCorrespondenciaRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.MotivoDevolucion))
            throw new InvalidOperationException("Motivo de devolucion obligatorio.");
        var c = await _db.Correspondencias.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        if (c.Estado == EstadoCorrespondencia.Entregado)
            throw new InvalidOperationException("Correspondencia ya entregada - no puede devolverse.");
        c.Estado = EstadoCorrespondencia.Devuelto;
        c.DevueltoAt = DateTimeOffset.UtcNow;
        c.MotivoDevolucion = req.MotivoDevolucion.Trim();
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        var unidad = await _db.UnidadesPrivadas.AsNoTracking().Where(u => u.Id == c.UnidadPrivadaId).Select(u => u.Numero).FirstOrDefaultAsync(ct) ?? "";
        await NotificarResidentesUnidadAsync(c.UnidadPrivadaId, c.Id,
            $"Se devolvió {TipoCorrespondenciaTexto(c.Tipo)} de tu unidad",
            $"Portería devolvió {TipoCorrespondenciaTexto(c.Tipo)} de la unidad {unidad}{(string.IsNullOrWhiteSpace(c.Remitente) ? "" : $" ({c.Remitente})")}. Motivo: {c.MotivoDevolucion}.",
            Domain.Enums.PrioridadNotificacion.Normal, ct);
        return true;
    }

    private static string Recortar(string t, int max) => t.Length <= max ? t : t[..max];

    // ===========================================================================
    // Novedades
    // ===========================================================================

    public Task<NovedadDto> AlertaSeguridadAsync(Guid turnoId, AlertaSeguridadRequest req, CancellationToken ct)
        => CrearNovedadAsync(turnoId, new CrearNovedadRequest(req.Descripcion, req.GeneraTarea, TipoNovedadPorteria.Seguridad, req.DestinoTipo, req.DestinoId), ct);

    public async Task<NovedadDto> CrearNovedadAsync(Guid turnoId, CrearNovedadRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Descripcion))
            throw new InvalidOperationException("Descripcion obligatoria.");
        var tenantId = RequireTenantId();
        var turno = await _db.TurnosPorteria.FirstOrDefaultAsync(t => t.Id == turnoId, ct)
            ?? throw new InvalidOperationException("Turno no encontrado.");
        var cfg = await GetOrCreateConfigAsync(ct);
        var n = new NovedadTurno
        {
            TenantId = tenantId,
            TurnoId = turnoId,
            GuardaPersonaId = turno.GuardaPersonaId,
            Tipo = req.Tipo,
            Descripcion = req.Descripcion.Trim(),
            DestinoTipo = req.DestinoTipo,
            DestinoId = req.DestinoTipo is null ? null : req.DestinoId,
            GeneraTarea = req.GeneraTarea && cfg.GeneraTareaDesdeNovedad,
            TareaId = null  // RN-14 - integracion 2.10 diferida
        };
        var nombre = await ResolverDestinoNovedadAsync(n.DestinoTipo, n.DestinoId, ct);
        if (n.DestinoTipo is not null && nombre is null)
            throw new InvalidOperationException("El destino de la novedad no existe en esta copropiedad.");
        _db.NovedadesTurno.Add(n);
        await _db.SaveChangesAsync(ct);

        // Tarea (RN-14): dano/mantenimiento sobre un equipo o zona -> intervencion correctiva en Mantenimiento
        // (que a su vez crea su tarea); cualquier otra novedad con tarea -> tarea de seguimiento en Tareas.
        string? tareaGenerada = null;
        if (n.GeneraTarea)
        {
            var titulo = $"{TipoNovedadTexto(n.Tipo)}{(nombre is null ? "" : $" - {nombre}")}";
            var detalle = $"Reportado en portería: {n.Descripcion}";
            if (n.Tipo is TipoNovedadPorteria.Dano or TipoNovedadPorteria.Mantenimiento
                && n.DestinoTipo is DestinoNovedad.Equipo or DestinoNovedad.ZonaComun && n.DestinoId is Guid activo)
            {
                var iv = await _mantenimiento.CrearIntervencionAsync(new Propia.Application.Mantenimiento.CrearIntervencionRequest(
                    TipoIntervencionMantenimiento.Correctivo,
                    n.DestinoTipo == DestinoNovedad.Equipo ? TipoActivoMantenimiento.Equipo : TipoActivoMantenimiento.ZonaComun,
                    // Mantenimiento antepone el activo al titulo de su tarea: aqui va solo el tipo y el resumen.
                    activo, null, OrigenIntervencion.Porteria, n.Id, Recortar($"{TipoNovedadTexto(n.Tipo)}: {n.Descripcion}", 120), detalle,
                    n.Tipo == TipoNovedadPorteria.Dano ? PrioridadIntervencion.Alta : PrioridadIntervencion.Normal,
                    null, null, null, false), ct);
                n.IntervencionId = iv.Id;
                n.TareaId = await _db.Tareas.AsNoTracking()
                    .Where(t => t.ModuloOrigenCodigo == OrigenModulo.Mantenimiento && t.ModuloOrigenEntidadId == iv.Id)
                    .Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
                tareaGenerada = $"Mantenimiento {iv.Codigo}";
            }
            else
            {
                var t = await _tareas.CrearTareaAsync(new Propia.Application.Tareas.CrearTareaRequest(
                    Recortar($"[Portería] {titulo}", 180), detalle,
                    n.Tipo is TipoNovedadPorteria.Seguridad or TipoNovedadPorteria.Dano ? PrioridadTarea.Alta : PrioridadTarea.Normal,
                    null, null, null, null, null, null,
                    ModuloOrigenCodigo: OrigenModulo.Porteria, ModuloOrigenEntidadId: n.Id), ct);
                n.TareaId = t.Id;
                tareaGenerada = $"Tareas {t.NumeroTarea}";
            }
            n.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        var esSeguridad = n.Tipo == TipoNovedadPorteria.Seguridad;
        var avisados = new List<string> { "administración" };
        await NotificarAdminsAsync("2.12", n.Id,
            esSeguridad ? "ALERTA DE SEGURIDAD en portería" : $"Novedad de portería ({TipoNovedadTexto(n.Tipo)})",
            $"El guarda reportó {(esSeguridad ? "una alerta de seguridad" : $"una novedad ({TipoNovedadTexto(n.Tipo)})")}{(nombre is null ? "" : $" en {nombre}")}: {n.Descripcion}"
                + (tareaGenerada is null ? "" : $" Se generó: {tareaGenerada}."),
            esSeguridad ? Domain.Enums.PrioridadNotificacion.Critica
                : n.GeneraTarea || n.Tipo == TipoNovedadPorteria.Dano ? Domain.Enums.PrioridadNotificacion.Alta : Domain.Enums.PrioridadNotificacion.Normal,
            ct);
        if (esSeguridad)
        {
            await NotificarVigilanciaAsync(n.Id, "ALERTA DE SEGURIDAD en portería",
                $"Alerta de seguridad reportada por portería{(nombre is null ? "" : $" en {nombre}")}: {n.Descripcion}", ct);
            avisados.Add("vigilancia");
        }
        if (n.DestinoTipo == DestinoNovedad.UnidadPrivada && n.DestinoId is Guid unidadId
            && await NotificarResidentesUnidadAsync(unidadId, n.Id,
                esSeguridad ? "Alerta de seguridad en tu unidad" : $"Novedad de portería sobre tu unidad",
                $"Portería registró {(esSeguridad ? "una alerta de seguridad" : $"una novedad ({TipoNovedadTexto(n.Tipo)})")} sobre la unidad {nombre}: {n.Descripcion}",
                esSeguridad ? Domain.Enums.PrioridadNotificacion.Critica : Domain.Enums.PrioridadNotificacion.Normal, ct) > 0)
            avisados.Add($"el residente de la Unidad {nombre}");

        return new NovedadDto(n.Id, n.TurnoId, n.GuardaPersonaId, n.Tipo, n.Descripcion, n.DestinoTipo, n.DestinoId, nombre,
            n.GeneraTarea, n.TareaId, n.CreatedAt, n.IntervencionId, avisados, tareaGenerada);
    }

    private static string TipoNovedadTexto(TipoNovedadPorteria t) => t switch
    {
        TipoNovedadPorteria.Dano => "Daño",
        TipoNovedadPorteria.Reclamo => "Reclamo",
        TipoNovedadPorteria.Seguridad => "Seguridad",
        TipoNovedadPorteria.Mantenimiento => "Mantenimiento",
        _ => "General"
    };

    private async Task<string?> ResolverDestinoNovedadAsync(DestinoNovedad? tipo, Guid? id, CancellationToken ct)
    {
        if (tipo is null || id is null) return null;
        return tipo switch
        {
            DestinoNovedad.UnidadPrivada => await _db.UnidadesPrivadas.Where(u => u.Id == id).Select(u => u.Numero).FirstOrDefaultAsync(ct),
            DestinoNovedad.ZonaComun => await _db.ZonasComunes.Where(z => z.Id == id).Select(z => z.Nombre).FirstOrDefaultAsync(ct),
            DestinoNovedad.Equipo => await _db.EquiposActivos.Where(e => e.Id == id).Select(e => e.Nombre).FirstOrDefaultAsync(ct),
            _ => null
        };
    }

    public async Task<IReadOnlyList<NovedadDto>> ListarNovedadesAsync(Guid? turnoId, DateOnly? fecha, CancellationToken ct)
    {
        var q = _db.NovedadesTurno.AsNoTracking().AsQueryable();
        if (turnoId is { } t) q = q.Where(n => n.TurnoId == t);
        if (fecha is { } f)
        {
            var (ini, fin) = PorteriaFechas.RangoDia(f);   // dia calendario de Colombia (G-01), [ini, fin)
            q = q.Where(n => n.CreatedAt >= ini && n.CreatedAt < fin);
        }
        var rows = await q.OrderByDescending(n => n.CreatedAt).Take(100).ToListAsync(ct);

        var uIds = rows.Where(n => n.DestinoTipo == DestinoNovedad.UnidadPrivada && n.DestinoId != null).Select(n => n.DestinoId!.Value).Distinct().ToList();
        var zIds = rows.Where(n => n.DestinoTipo == DestinoNovedad.ZonaComun && n.DestinoId != null).Select(n => n.DestinoId!.Value).Distinct().ToList();
        var eIds = rows.Where(n => n.DestinoTipo == DestinoNovedad.Equipo && n.DestinoId != null).Select(n => n.DestinoId!.Value).Distinct().ToList();
        var uMap = uIds.Count == 0 ? new Dictionary<Guid, string>() : await _db.UnidadesPrivadas.Where(u => uIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Numero, ct);
        var zMap = zIds.Count == 0 ? new Dictionary<Guid, string>() : await _db.ZonasComunes.Where(z => zIds.Contains(z.Id)).ToDictionaryAsync(z => z.Id, z => z.Nombre, ct);
        var eMap = eIds.Count == 0 ? new Dictionary<Guid, string>() : await _db.EquiposActivos.Where(e => eIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Nombre, ct);

        string? NombreDe(NovedadTurno n) => n.DestinoTipo switch
        {
            DestinoNovedad.UnidadPrivada => n.DestinoId is { } id && uMap.TryGetValue(id, out var v) ? v : null,
            DestinoNovedad.ZonaComun => n.DestinoId is { } id && zMap.TryGetValue(id, out var v) ? v : null,
            DestinoNovedad.Equipo => n.DestinoId is { } id && eMap.TryGetValue(id, out var v) ? v : null,
            _ => null
        };

        return rows.Select(n => new NovedadDto(n.Id, n.TurnoId, n.GuardaPersonaId, n.Tipo, n.Descripcion, n.DestinoTipo, n.DestinoId, NombreDe(n), n.GeneraTarea, n.TareaId, n.CreatedAt, n.IntervencionId)).ToList();
    }

    // ===========================================================================
    // Panel monitoreo + Configuracion
    // ===========================================================================

    public async Task<PanelMonitoreoDto> GetPanelMonitoreoAsync(CancellationToken ct)
    {
        // G-01: "hoy" = dia calendario de Colombia (antes UTC: de 19:00 a 23:59 ya era manana).
        var (iniHoy, finHoy) = PorteriaFechas.RangoDia(PorteriaFechas.HoyColombia());

        var turnoAct = await _db.TurnosPorteria.AsNoTracking()
            .Where(t => t.Estado == EstadoTurnoPorteria.Activo)
            .OrderByDescending(t => t.FechaApertura)
            .FirstOrDefaultAsync(ct);
        TurnoDto? turnoDto = turnoAct is null ? null : await MapTurnoAsync(turnoAct, ct);

        var ingresosHoy = await _db.RegistrosVisita.AsNoTracking()
            .CountAsync(r => r.Timestamp >= iniHoy && r.Timestamp < finHoy && r.TipoEvento == TipoEventoAccesoPorteria.Ingreso, ct);
        var egresosHoy = await _db.RegistrosVisita.AsNoTracking()
            .CountAsync(r => r.Timestamp >= iniHoy && r.Timestamp < finHoy && r.TipoEvento == TipoEventoAccesoPorteria.Egreso, ct);
        var vehInHoy = await _db.RegistrosVehiculo.AsNoTracking()
            .CountAsync(r => r.Timestamp >= iniHoy && r.Timestamp < finHoy && r.TipoEvento == TipoEventoAccesoPorteria.Ingreso, ct);
        var vehOutHoy = await _db.RegistrosVehiculo.AsNoTracking()
            .CountAsync(r => r.Timestamp >= iniHoy && r.Timestamp < finHoy && r.TipoEvento == TipoEventoAccesoPorteria.Egreso, ct);
        var paqRecHoy = await _db.Correspondencias.AsNoTracking()
            .CountAsync(c => c.RecibidoAt >= iniHoy && c.RecibidoAt < finHoy, ct);
        var paqEntHoy = await _db.Correspondencias.AsNoTracking()
            .CountAsync(c => c.EntregadoAt >= iniHoy && c.EntregadoAt < finHoy, ct);
        var paqPend = await _db.Correspondencias.AsNoTracking()
            .CountAsync(c => c.Estado == EstadoCorrespondencia.Recibido || c.Estado == EstadoCorrespondencia.Notificado, ct);
        var novedHoy = await _db.NovedadesTurno.AsNoTracking()
            .CountAsync(n => n.CreatedAt >= iniHoy && n.CreatedAt < finHoy, ct);

        // "Adentro ahora" = mismo calculo que las tarjetas: ingresos sin salida de las ultimas 24 h (no se pierden a
        // medianoche). Antes era ingresosHoy - egresosHoy del dia UTC.
        var adentro = PorteriaFechas.Adentro(await VisitasRecientesAsync(ct),
            v => PorteriaFechas.ClaveVisitante(v.Nombre, v.Documento),
            v => v.TipoEvento == TipoEventoAccesoPorteria.Ingreso, v => v.Timestamp).Count;
        var resumen = new ResumenTurnoDto(ingresosHoy, egresosHoy,
            adentro, Math.Max(0, vehInHoy - vehOutHoy),
            paqRecHoy, paqEntHoy, paqPend, novedHoy);

        var paqPendList = await ListarCorrespondenciaAsync(EstadoCorrespondencia.Notificado, null, ct);
        var paqRecList = await ListarCorrespondenciaAsync(EstadoCorrespondencia.Recibido, null, ct);
        var pendientes = paqPendList.Concat(paqRecList).OrderByDescending(p => p.RecibidoAt).Take(10).ToList();

        var ultimas = new List<EventoRecienteDto>();
        var visitas = await _db.RegistrosVisita.AsNoTracking()
            .Where(r => r.Timestamp >= iniHoy && r.Timestamp < finHoy)
            .OrderByDescending(r => r.Timestamp).Take(5).ToListAsync(ct);
        foreach (var v in visitas)
            ultimas.Add(new EventoRecienteDto("VISITA", $"{v.Nombre} - {v.TipoEvento}", v.Timestamp));
        var vehs = await _db.RegistrosVehiculo.AsNoTracking()
            .Where(r => r.Timestamp >= iniHoy && r.Timestamp < finHoy)
            .OrderByDescending(r => r.Timestamp).Take(5).ToListAsync(ct);
        foreach (var v in vehs)
            ultimas.Add(new EventoRecienteDto("VEHICULO", $"{v.Placa} - {v.TipoEvento}", v.Timestamp));

        return new PanelMonitoreoDto(turnoDto, resumen, pendientes,
            ultimas.OrderByDescending(e => e.At).Take(10).ToList());
    }

    public async Task<ConfiguracionDto> GetConfiguracionAsync(CancellationToken ct)
    {
        var cfg = await GetOrCreateConfigAsync(ct);
        return new ConfiguracionDto(cfg.DestinoVisitanteObligatorio, cfg.CanalNotificacionPaquetes,
            cfg.UmbralPaqueteAmarilloMin, cfg.UmbralPaqueteRojoMin, cfg.AutoregistroQrActivo,
            cfg.GeneraTareaDesdeNovedad, cfg.RetencionDatosVisitantesDias);
    }

    public async Task<ConfiguracionDto> ActualizarConfiguracionAsync(ActualizarConfiguracionRequest req, CancellationToken ct)
    {
        if (req.RetencionDatosVisitantesDias < 365)
            throw new InvalidOperationException("RN-08: retencion minima de datos de visitantes es 365 dias.");
        if (req.UmbralPaqueteAmarilloMin >= req.UmbralPaqueteRojoMin)
            throw new InvalidOperationException("Umbral amarillo debe ser menor al rojo.");
        var cfg = await GetOrCreateConfigAsync(ct);
        cfg.DestinoVisitanteObligatorio = req.DestinoVisitanteObligatorio;
        cfg.CanalNotificacionPaquetes = req.CanalNotificacionPaquetes;
        cfg.UmbralPaqueteAmarilloMin = req.UmbralPaqueteAmarilloMin;
        cfg.UmbralPaqueteRojoMin = req.UmbralPaqueteRojoMin;
        cfg.AutoregistroQrActivo = req.AutoregistroQrActivo;
        cfg.GeneraTareaDesdeNovedad = req.GeneraTareaDesdeNovedad;
        cfg.RetencionDatosVisitantesDias = req.RetencionDatosVisitantesDias;
        cfg.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new ConfiguracionDto(cfg.DestinoVisitanteObligatorio, cfg.CanalNotificacionPaquetes,
            cfg.UmbralPaqueteAmarilloMin, cfg.UmbralPaqueteRojoMin, cfg.AutoregistroQrActivo,
            cfg.GeneraTareaDesdeNovedad, cfg.RetencionDatosVisitantesDias);
    }
}
