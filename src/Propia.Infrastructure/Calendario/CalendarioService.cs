using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Calendario;
using Propia.Application.Common;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Calendario;

/// <summary>
/// Modulo 1.2 Calendario Multi-Copropiedad (spec v1.0 MVP).
///
/// MVP scope:
///  - Agregador cross-modulo SIN consultar tablas operativas directamente (RN-01 spec 2.16).
///    En MVP es queries directas a Domain entities porque la capa de servicios indicadores
///    de cada modulo no se construyo formal; se reemplaza por queries scoped a OrganizacionId.
///  - Eventos internos CRUD scoped por organizacion.
///  - Config personal por (UsuarioId, OrganizacionId).
///  - Feed iCal con token (sin auth de sesion).
///
/// Diferido a Fase 2: notificaciones T.2, sincronizacion OAuth Google/Outlook,
/// acciones rapidas que crean tareas en 2.10.
/// </summary>
public class CalendarioService : ICalendarioService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IHttpContextAccessor _http;
    private readonly Propia.Application.Notificaciones.INotificacionDispatcher _noti;

    public CalendarioService(
        PropiaDbContext db,
        ITenantContext tenantContext,
        IHttpContextAccessor http,
        Propia.Application.Notificaciones.INotificacionDispatcher noti)
    {
        _db = db;
        _tenantContext = tenantContext;
        _http = http;
        _noti = noti;
    }

    private Guid GetUsuarioActualId()
    {
        var sub = _http.HttpContext?.User?.FindFirstValue("user_id");
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }

    /// <summary>Obtiene la organizacion del usuario actual via su tenant activo.</summary>
    private async Task<Guid> GetOrganizacionIdActualAsync(CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId
            ?? throw new InvalidOperationException("No hay copropiedad activa para resolver organizacion.");
        var orgId = await _db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId).Select(t => t.OrganizacionId).FirstOrDefaultAsync(ct);
        if (orgId is null)
            throw new InvalidOperationException("La copropiedad activa no esta vinculada a una organizacion.");
        return orgId.Value;
    }

    /// <summary>Paleta de las siglas de copropiedad (mismo orden que la maqueta /calendario).</summary>
    private static readonly string[] ColoresCopropiedad = { "#5B6CFF", "#C2410C", "#0E7490", "#9D174D", "#4D7C0F", "#7C3AED" };

    /// <summary>Copropiedad accesible: id, nombre y si el vinculo del usuario esta archivado.</summary>
    private sealed record TenantAcceso(Guid Id, string Nombre);

    /// <summary>
    /// Copropiedades que el usuario puede ver: vinculo activo en usuarios_tenant (funcion SECURITY DEFINER
    /// get_tenants_for_persona, la RLS de usuarios_tenant solo deja ver el tenant activo), no archivado (salvo la
    /// activa, que siempre se ve), y copropiedad Activa. El cliente nunca decide que tenants ve: lo que pida se intersecta con esta lista.
    /// </summary>
    private async Task<List<TenantAcceso>> TenantsAccesiblesAsync(Guid userId, CancellationToken ct)
    {
        var personaId = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);
        if (personaId is not Guid pid) return new List<TenantAcceso>();

        var ids = new List<Guid>();
        var conn = _db.Database.GetDbConnection();
        var abiertaAqui = conn.State != System.Data.ConnectionState.Open;
        if (abiertaAqui) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT tenant_id, archivado FROM get_tenants_for_persona(@p_persona_id)";
            var p = cmd.CreateParameter();
            p.ParameterName = "@p_persona_id";
            p.Value = pid;
            cmd.Parameters.Add(p);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var archivado = !reader.IsDBNull(1) && reader.GetBoolean(1);
                var id = reader.GetGuid(0);
                // Archivar solo la saca del selector: la copropiedad activa siempre se puede ver.
                if (!archivado || id == _tenantContext.CurrentTenantId) ids.Add(id);
            }
        }
        finally
        {
            if (abiertaAqui) await conn.CloseAsync();
        }
        if (ids.Count == 0) return new List<TenantAcceso>();

        return (await _db.Tenants.AsNoTracking()
                .Where(t => ids.Contains(t.Id) && t.Estado == EstadoCopropiedad.Activa)
                .Select(t => new { t.Id, t.Nombre })
                .ToListAsync(ct))
            .OrderBy(t => t.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new TenantAcceso(t.Id, t.Nombre))
            .ToList();
    }

    /// <summary>Fija la copropiedad para las consultas siguientes (filtro EF + RLS de la nueva conexion).</summary>
    private async Task UsarTenantAsync(Guid? tenantId)
    {
        if (tenantId is Guid g) _tenantContext.SetTenant(g);
        else _tenantContext.Clear();
        await _db.Database.CloseConnectionAsync();
    }

    /// <summary>Sigla de 2 letras: sin "Edificio"/"Conjunto" ni conectores (Altos del Bosque -> AB).</summary>
    internal static string SiglaCopropiedad(string nombre)
    {
        var corto = System.Text.RegularExpressions.Regex.Replace(nombre ?? string.Empty, @"^(Edificio|Conjunto)\s+", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var conectores = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "del", "de", "la", "el", "los", "las", "y" };
        // Solo letras de cada palabra ("[ATLAS] Copropiedad de pruebas" -> "AP"; "Copropiedad" no aporta).
        conectores.Add("copropiedad");
        var letras = corto.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length > 0 && !conectores.Contains(w))
            .Select(w => char.ToUpperInvariant(w[0]));
        var sigla = string.Concat(letras);
        return sigla.Length > 2 ? sigla[..2] : (sigla.Length == 0 ? "?" : sigla);
    }

    public async Task<IReadOnlyList<CopropiedadCalendarioDto>> ListarCopropiedadesAsync(CancellationToken ct)
    {
        var lista = await TenantsAccesiblesAsync(GetUsuarioActualId(), ct);
        var activa = _tenantContext.CurrentTenantId;
        var ids = lista.Select(t => t.Id).ToList();
        var ciudades = await _db.Tenants.AsNoTracking()
            .Where(t => ids.Contains(t.Id)).Select(t => new { t.Id, t.Ciudad })
            .ToDictionaryAsync(t => t.Id, t => t.Ciudad, ct);
        return lista.Select((t, i) => new CopropiedadCalendarioDto(
            t.Id, t.Nombre, SiglaCopropiedad(t.Nombre), ColoresCopropiedad[i % ColoresCopropiedad.Length],
            ciudades.TryGetValue(t.Id, out var c) ? c : null, t.Id == activa)).ToList();
    }

    // ===========================================================================
    // Agregador de eventos
    // ===========================================================================

    public async Task<IReadOnlyList<EventoCalendarioDto>> ListarEventosAsync(FiltroCalendarioDto filtro, CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        return await AgregarAsync(GetUsuarioActualId(), orgId, filtro, ct);
    }

    /// <summary>
    /// Junta los eventos de cada copropiedad pedida (intersectada con las accesibles). Cada copropiedad se lee
    /// con SU tenant fijado (SetTenant + nueva conexion): con propia_app la RLS solo devuelve filas del tenant
    /// de la conexion, asi que un IgnoreQueryFilters sobre varias devolveria solo la activa, en silencio.
    /// Restaura el tenant original al salir.
    /// </summary>
    private async Task<List<EventoCalendarioDto>> AgregarAsync(Guid userId, Guid orgId, FiltroCalendarioDto filtro, CancellationToken ct)
    {
        var accesibles = await TenantsAccesiblesAsync(userId, ct);
        var original = _tenantContext.CurrentTenantId;
        // null = todas las accesibles (vista de organizacion /org/calendario); lista = solo esas (y accesibles).
        var tenants = filtro.Copropiedades is null
            ? accesibles
            : accesibles.Where(t => filtro.Copropiedades.Contains(t.Id)).ToList();
        var eventos = new List<EventoCalendarioDto>();
        if (tenants.Count == 0) return eventos;

        var colores = accesibles.Select((t, i) => (t.Id, Color: ColoresCopropiedad[i % ColoresCopropiedad.Length]))
            .ToDictionary(x => x.Id, x => x.Color);
        var personaId = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);
        var hoy = Propia.Application.Porteria.PorteriaFechas.HoyColombia();
        bool wantCat(CategoriaEvento cat) => filtro.Categorias is null || filtro.Categorias.Contains(cat);

        try
        {
            foreach (var t in tenants)
            {
                await UsarTenantAsync(t.Id);
                await ProducirAsync(t, colores[t.Id], personaId, filtro, hoy, wantCat, eventos, ct);
            }
        }
        finally
        {
            await UsarTenantAsync(original);
        }

        // Eventos internos: viven a nivel de organizacion (sin RLS de tenant).
        if (wantCat(CategoriaEvento.Interno))
        {
            var desde = Bogota(filtro.Desde, TimeOnly.MinValue).ToUniversalTime();
            var hasta = Bogota(filtro.Hasta, TimeOnly.MaxValue).ToUniversalTime();
            var ids = tenants.Select(x => x.Id).ToList();
            var nombres = tenants.ToDictionary(x => x.Id, x => x.Nombre);
            var internos = await _db.CalendarioEventos.AsNoTracking()
                .Where(e => e.OrganizacionId == orgId && e.FechaInicio <= hasta && (e.FechaFin ?? e.FechaInicio) >= desde)
                .Where(e => e.TenantId == null || ids.Contains(e.TenantId.Value))
                .Where(e => !filtro.SoloMios || e.CreadoPorUsuarioId == userId)
                // Los recordatorios personales solo los ve quien los creo; los del equipo y los bloqueos, todos.
                .Where(e => e.Tipo != TipoEventoInterno.RecordatorioPersonal || e.CreadoPorUsuarioId == userId)
                .ToListAsync(ct);
            foreach (var e in internos)
            {
                var tid = e.TenantId;
                eventos.Add(new EventoCalendarioDto(
                    $"interno:{e.Id}", CategoriaEvento.Interno, e.Titulo, e.Descripcion,
                    tid, tid is Guid g1 && nombres.TryGetValue(g1, out var n4) ? n4 : null,
                    tid is Guid g2 && colores.TryGetValue(g2, out var c4) ? c4 : null,
                    e.FechaInicio, e.FechaFin, e.EsDiaCompleto, e.ZonaHoraria,
                    null, true,
                    PuedeMover: true, TipoInterno: e.Tipo, RecordatorioMinutos: e.RecordatorioMinutos));
            }
        }

        return eventos.OrderBy(e => e.FechaInicio).ThenBy(e => e.Titulo).ToList();
    }

    private static DateTimeOffset Utc(DateOnly d, TimeOnly h)
        => new(DateTime.SpecifyKind(d.ToDateTime(h), DateTimeKind.Utc));

    /// <summary>Fecha local de Colombia (UTC-5) como DateTimeOffset, para eventos de dia o con hora.</summary>
    private static DateTimeOffset Bogota(DateOnly d, TimeOnly h)
        => new(d.ToDateTime(h), TimeSpan.FromHours(-5));

    private static string NombrePersona(Persona? p)
        => p is null ? string.Empty : $"{p.Nombres} {p.Apellidos}".Trim();

    /// <summary>Productores de UNA copropiedad (el tenant ya esta fijado: filtro EF + RLS).</summary>
    private async Task ProducirAsync(TenantAcceso t, string color, Guid? personaId, FiltroCalendarioDto f, DateOnly hoy,
        Func<CategoriaEvento, bool> wantCat, List<EventoCalendarioDto> eventos, CancellationToken ct)
    {
        const string Tz = "America/Bogota";
        var desde = f.Desde;
        var hasta = f.Hasta;
        var soloMios = f.SoloMios;

        // Asambleas y reuniones (2.8): las citadas, en curso o cerradas; los borradores y las canceladas no.
        if (wantCat(CategoriaEvento.Asamblea) && !soloMios)
        {
            // Npgsql solo acepta offset 0 en parametros timestamptz: se pasa el rango de Colombia en UTC.
            var dIni = Bogota(desde, TimeOnly.MinValue).ToUniversalTime();
            var dFin = Bogota(hasta, TimeOnly.MaxValue).ToUniversalTime();
            var sesiones = await _db.Sesiones.AsNoTracking()
                .Where(s => s.FechaSesion >= dIni && s.FechaSesion <= dFin
                            && s.Estado != EstadoSesion.Borrador && s.Estado != EstadoSesion.Cancelada)
                .Select(s => new { s.Id, s.Titulo, s.FechaSesion, s.LugarFisico, s.Estado, s.Modalidad })
                .ToListAsync(ct);
            foreach (var s in sesiones)
            {
                var lugar = !string.IsNullOrWhiteSpace(s.LugarFisico) ? s.LugarFisico
                    : (s.Modalidad == ModalidadSesion.Virtual ? "Sala virtual" : null);
                eventos.Add(new EventoCalendarioDto(
                    $"asamblea:{s.Id}", CategoriaEvento.Asamblea, s.Titulo, null,
                    t.Id, t.Nombre, color, s.FechaSesion, s.FechaSesion.AddHours(2), false, Tz,
                    $"/asambleas/{s.Id}", false,
                    Lugar: lugar, Estado: EstadoSesionTexto(s.Estado)));
            }
        }

        // Tareas (2.10): fecha de vencimiento; las eliminadas no.
        if (wantCat(CategoriaEvento.Tarea))
        {
            var tareas = await _db.Tareas.AsNoTracking()
                .Where(x => !x.Eliminada && x.FechaVencimiento != null
                            && x.FechaVencimiento >= desde && x.FechaVencimiento <= hasta)
                .Where(x => !soloMios || (personaId != null && x.AsignadoPersonaId == personaId))
                .Select(x => new
                {
                    x.Id,
                    x.NumeroTarea,
                    x.Titulo,
                    x.FechaVencimiento,
                    x.HoraInicio,
                    x.HoraFin,
                    x.FechaCompletada,
                    Estado = _db.TareasEstados.Where(e => e.Id == x.EstadoId).Select(e => e.Nombre).FirstOrDefault(),
                    x.AsignadoPersona
                })
                .ToListAsync(ct);
            foreach (var x in tareas)
            {
                var fecha = x.FechaVencimiento!.Value;
                var conHora = x.HoraInicio is not null;
                var ini = conHora ? Bogota(fecha, x.HoraInicio!.Value) : Bogota(fecha, TimeOnly.MinValue);
                DateTimeOffset? fin = conHora && x.HoraFin is { } hf && hf > x.HoraInicio!.Value ? Bogota(fecha, hf) : null;
                var vencido = x.FechaCompletada == null && fecha < hoy;
                eventos.Add(new EventoCalendarioDto(
                    $"tarea:{x.Id}", CategoriaEvento.Tarea, x.Titulo, null,
                    t.Id, t.Nombre, color, ini, fin, !conHora, Tz,
                    $"/tareas?abrir={x.Id}", false,
                    Responsable: NombrePersona(x.AsignadoPersona),
                    Estado: vencido ? "Vencida" : x.Estado, Codigo: x.NumeroTarea,
                    PuedeMover: true, EsVencido: vencido));
            }
        }

        // Mantenimientos (2.11): intervenciones con fecha programada; las canceladas no.
        if (wantCat(CategoriaEvento.Mantenimiento))
        {
            var mants = await _db.MantenimientoIntervenciones.AsNoTracking()
                .Where(m => m.FechaProgramada != null && m.FechaProgramada >= desde && m.FechaProgramada <= hasta
                            && m.Estado != EstadoIntervencion.Cancelada)
                .Where(m => !soloMios || (personaId != null && m.ResponsableInternoId == personaId))
                .Select(m => new { m.Id, m.Codigo, m.Titulo, m.FechaProgramada, m.Estado, m.ResponsableInterno })
                .ToListAsync(ct);
            foreach (var m in mants)
            {
                var fecha = m.FechaProgramada!.Value;
                var abierta = m.Estado == EstadoIntervencion.Programada || m.Estado == EstadoIntervencion.EnEjecucion;
                var vencido = abierta && fecha < hoy;
                eventos.Add(new EventoCalendarioDto(
                    $"mantenimiento:{m.Id}", CategoriaEvento.Mantenimiento, m.Titulo, null,
                    t.Id, t.Nombre, color, Bogota(fecha, TimeOnly.MinValue), null, true, Tz,
                    $"/mantenimiento?abrir={m.Id}", false,
                    Responsable: NombrePersona(m.ResponsableInterno),
                    Estado: vencido ? "Vencida" : EstadoIntervencionTexto(m.Estado), Codigo: m.Codigo,
                    PuedeMover: m.Estado == EstadoIntervencion.Programada, EsVencido: vencido));
            }
        }

        // Reservas de zonas comunes (2.13): las vigentes (confirmadas, por aprobar o por pagar) y completadas.
        if (wantCat(CategoriaEvento.Reserva) && !soloMios)
        {
            var reservas = await _db.Reservas.AsNoTracking()
                .Where(r => r.Fecha >= desde && r.Fecha <= hasta
                            && (r.Estado == EstadoReserva.Confirmada || r.Estado == EstadoReserva.PendienteAprobacion
                                || r.Estado == EstadoReserva.PendientePago || r.Estado == EstadoReserva.Completada))
                .Select(r => new
                {
                    r.Id,
                    r.Fecha,
                    r.HoraInicio,
                    r.HoraFin,
                    r.Estado,
                    Zona = r.ZonaComun != null ? r.ZonaComun.Nombre : "Zona com\u00fan",
                    Unidad = r.UnidadPrivada != null ? r.UnidadPrivada.Numero : null,
                    r.Persona
                })
                .ToListAsync(ct);
            foreach (var r in reservas)
            {
                var titulo = r.Unidad is null ? r.Zona : $"{r.Zona} \u2014 {r.Unidad}";
                eventos.Add(new EventoCalendarioDto(
                    $"reserva:{r.Id}", CategoriaEvento.Reserva, titulo, null,
                    t.Id, t.Nombre, color, Bogota(r.Fecha, r.HoraInicio), Bogota(r.Fecha, r.HoraFin), false, Tz,
                    "/reservas", false,
                    Lugar: r.Zona, Responsable: NombrePersona(r.Persona), Estado: EstadoReservaTexto(r.Estado)));
            }
        }

        // Cierres de zonas (2.13): bloqueos que se cruzan con el rango.
        if (wantCat(CategoriaEvento.BloqueoZona) && !soloMios)
        {
            var bloqueos = await _db.ZonaBloqueos.AsNoTracking()
                .Where(b => b.FechaInicio <= hasta && b.FechaFin >= desde)
                .Select(b => new
                {
                    b.Id,
                    b.FechaInicio,
                    b.FechaFin,
                    b.HoraInicio,
                    b.HoraFin,
                    b.Etiqueta,
                    b.MotivoPersonalizado,
                    Zona = b.ZonaComun != null ? b.ZonaComun.Nombre : "Zona com\u00fan"
                })
                .ToListAsync(ct);
            foreach (var b in bloqueos)
            {
                var motivo = !string.IsNullOrWhiteSpace(b.MotivoPersonalizado) ? b.MotivoPersonalizado : EtiquetaBloqueoTexto(b.Etiqueta);
                var conHora = b.HoraInicio is not null && b.HoraFin is not null && b.FechaInicio == b.FechaFin;
                eventos.Add(new EventoCalendarioDto(
                    $"bloqueo:{b.Id}", CategoriaEvento.BloqueoZona, $"{b.Zona} cerrada", motivo,
                    t.Id, t.Nombre, color,
                    conHora ? Bogota(b.FechaInicio, b.HoraInicio!.Value) : Bogota(b.FechaInicio, TimeOnly.MinValue),
                    conHora ? Bogota(b.FechaFin, b.HoraFin!.Value) : (b.FechaFin > b.FechaInicio ? Bogota(b.FechaFin, TimeOnly.MinValue) : null),
                    !conHora, Tz, "/reservas", false,
                    Lugar: b.Zona, Estado: motivo));
            }
        }

        // PQRSD (2.9): vence el termino legal de respuesta; solo las abiertas.
        if (wantCat(CategoriaEvento.Pqrsd))
        {
            var pqrsd = await _db.PqrsdExpedientes.AsNoTracking()
                .Where(p => (p.Estado == EstadoPqrsd.Recibida || p.Estado == EstadoPqrsd.EnGestion) && !p.Archivado
                            && p.FechaVencimiento >= desde && p.FechaVencimiento <= hasta)
                .Where(p => !soloMios || (personaId != null && p.AsignadoPersonaId == personaId))
                .Select(p => new { p.Id, p.NumeroRadicado, p.FechaVencimiento, p.Tipo, p.Estado, Asunto = p.Descripcion.Length > 160 ? p.Descripcion.Substring(0, 160) + "..." : p.Descripcion, p.AsignadoPersonaId })
                .ToListAsync(ct);
            var asignadosIds = pqrsd.Where(p => p.AsignadoPersonaId != null).Select(p => p.AsignadoPersonaId!.Value).Distinct().ToList();
            var asignados = asignadosIds.Count == 0 ? new Dictionary<Guid, string>()
                : await _db.Personas.AsNoTracking().Where(p => asignadosIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id, p => (p.Nombres + " " + p.Apellidos).Trim(), ct);
            foreach (var p in pqrsd)
            {
                var vencido = p.FechaVencimiento < hoy;
                eventos.Add(new EventoCalendarioDto(
                    $"pqrsd:{p.Id}", CategoriaEvento.Pqrsd,
                    $"Vence {Pqrsd.PqrsdService.TipoNombreBase(p.Tipo)} {p.NumeroRadicado}", p.Asunto,
                    t.Id, t.Nombre, color, Bogota(p.FechaVencimiento, TimeOnly.MinValue), null, true, Tz,
                    $"/pqrs?abrir={p.Id}", false,
                    Responsable: p.AsignadoPersonaId is Guid a && asignados.TryGetValue(a, out var na) ? na : null,
                    Estado: vencido ? "Vencida" : (p.Estado == EstadoPqrsd.EnGestion ? "En gesti\u00f3n" : "Recibida"),
                    Codigo: p.NumeroRadicado, EsVencido: vencido));
            }
        }

        // Contratos por vencer (fin de vigencia); los cancelados no.
        if (wantCat(CategoriaEvento.VencimientoContrato) && !soloMios)
        {
            var contratos = await _db.ContratosServicio.AsNoTracking()
                .Where(c => c.FechaFin != null && c.FechaFin >= desde && c.FechaFin <= hasta && c.Estado != EstadoContrato.Cancelado)
                .Select(c => new { c.Id, c.Proveedor, c.NumeroContrato, c.FechaFin, c.Estado })
                .ToListAsync(ct);
            foreach (var c in contratos)
            {
                var fecha = c.FechaFin!.Value;
                var vencido = fecha < hoy;
                eventos.Add(new EventoCalendarioDto(
                    $"contrato:{c.Id}", CategoriaEvento.VencimientoContrato,
                    (vencido ? "Venci\u00f3 contrato " : "Vence contrato ") + c.Proveedor, null,
                    t.Id, t.Nombre, color, Bogota(fecha, TimeOnly.MinValue), null, true, Tz,
                    $"/contratos?abrir={c.Id}", false,
                    Estado: vencido ? "Vencido" : (fecha.DayNumber - hoy.DayNumber <= 30 ? "Por vencer" : "Vigente"),
                    Codigo: c.NumeroContrato, EsVencido: vencido));
            }
        }

        // Polizas por vencer (Seguros): fin de vigencia.
        if (wantCat(CategoriaEvento.VencimientoPoliza) && !soloMios)
        {
            var polizas = await _db.Polizas.AsNoTracking()
                .Where(p => p.FechaFin != null && p.FechaFin >= desde && p.FechaFin <= hasta)
                .Select(p => new { p.Id, p.NumeroPoliza, p.Aseguradora, p.FechaFin })
                .ToListAsync(ct);
            foreach (var p in polizas)
            {
                var fecha = p.FechaFin!.Value;
                var vencido = fecha < hoy;
                eventos.Add(new EventoCalendarioDto(
                    $"poliza:{p.Id}", CategoriaEvento.VencimientoPoliza,
                    (vencido ? "Venci\u00f3 p\u00f3liza " : "Vence p\u00f3liza ") + p.Aseguradora, null,
                    t.Id, t.Nombre, color, Bogota(fecha, TimeOnly.MinValue), null, true, Tz,
                    $"/seguros?abrir={p.Id}", false,
                    Estado: vencido ? "Vencida" : (fecha.DayNumber - hoy.DayNumber <= 30 ? "Por vencer" : "Vigente"),
                    Codigo: p.NumeroPoliza, EsVencido: vencido));
            }
        }
    }

    private static string EstadoSesionTexto(EstadoSesion e) => e switch
    {
        EstadoSesion.Citada => "Convocada",
        EstadoSesion.EnCurso => "En curso",
        EstadoSesion.Cerrada => "Realizada",
        EstadoSesion.QuorumFallido => "Sin qu\u00f3rum",
        _ => e.ToString()
    };

    private static string EstadoIntervencionTexto(EstadoIntervencion e) => e switch
    {
        EstadoIntervencion.Programada => "Programado",
        EstadoIntervencion.EnEjecucion => "En ejecuci\u00f3n",
        EstadoIntervencion.EnRevision => "En revisi\u00f3n",
        EstadoIntervencion.Completada => "Ejecutado",
        _ => e.ToString()
    };

    private static string EstadoReservaTexto(EstadoReserva e) => e switch
    {
        EstadoReserva.Confirmada => "Aprobada",
        EstadoReserva.PendienteAprobacion => "Por aprobar",
        EstadoReserva.PendientePago => "Pendiente de pago",
        EstadoReserva.Completada => "Completada",
        _ => e.ToString()
    };

    private static string EtiquetaBloqueoTexto(EtiquetaBloqueo e) => e switch
    {
        EtiquetaBloqueo.Mantenimiento => "Mantenimiento",
        EtiquetaBloqueo.EventoCopropiedad => "Evento de la copropiedad",
        EtiquetaBloqueo.Cerrado => "Cerrada",
        _ => "Fuera de servicio"
    };

    /// <summary>
    /// Vencimientos criticos de todas las copropiedades accesibles: PQRSD abiertas que vencen en 7 dias o ya
    /// vencieron, tareas vencidas sin completar, y contratos/polizas que vencen en 15 dias o ya vencieron.
    /// Sale del mismo agregador (una consulta por copropiedad con su tenant fijado).
    /// </summary>
    public async Task<IReadOnlyList<CriticoDto>> ListarCriticosAsync(CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var userId = GetUsuarioActualId();
        var accesibles = await TenantsAccesiblesAsync(userId, ct);
        if (accesibles.Count == 0) return Array.Empty<CriticoDto>();
        var hoy = Propia.Application.Porteria.PorteriaFechas.HoyColombia();
        var filtro = new FiltroCalendarioDto(hoy.AddDays(-90), hoy.AddDays(15), accesibles.Select(t => t.Id).ToList(),
            new[] { CategoriaEvento.Pqrsd, CategoriaEvento.Tarea, CategoriaEvento.VencimientoContrato, CategoriaEvento.VencimientoPoliza });
        var eventos = await AgregarAsync(userId, orgId, filtro, ct);

        var criticos = new List<CriticoDto>();
        foreach (var e in eventos)
        {
            var fecha = DateOnly.FromDateTime(e.FechaInicio.DateTime);
            var dias = fecha.DayNumber - hoy.DayNumber;
            var entra = e.Categoria switch
            {
                CategoriaEvento.Pqrsd => dias <= 7,
                CategoriaEvento.Tarea => e.EsVencido,
                _ => e.EsVencido || dias >= 0
            };
            if (!entra) continue;
            var sev = dias <= 0 ? SeveridadCritico.Rojo : (dias <= 2 ? SeveridadCritico.Naranja : SeveridadCritico.Amarillo);
            var desc = e.Categoria switch
            {
                CategoriaEvento.Pqrsd => "Plazo legal Ley 1755 de 2015",
                CategoriaEvento.Tarea => "Sin completar",
                CategoriaEvento.VencimientoPoliza => "Fin de vigencia de la p\u00f3liza",
                _ => "Fin de vigencia del contrato"
            };
            criticos.Add(new CriticoDto(e.Id, sev, e.Titulo, desc, e.TenantId, e.CopropiedadNombre,
                Utc(fecha, TimeOnly.MinValue), dias, e.UrlModuloOrigen));
        }
        return criticos.OrderBy(c => c.Vencimiento).ToList();
    }

    // ===========================================================================
    // Eventos internos
    // ===========================================================================

    public async Task<IReadOnlyList<EventoInternoDto>> ListarEventosInternosAsync(DateOnly? desde, DateOnly? hasta, CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var q = _db.CalendarioEventos.AsNoTracking().Where(e => e.OrganizacionId == orgId);
        if (desde is { } d)
        {
            var dt = new DateTimeOffset(DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc));
            q = q.Where(e => e.FechaInicio >= dt);
        }
        if (hasta is { } h)
        {
            var dt = new DateTimeOffset(DateTime.SpecifyKind(h.ToDateTime(TimeOnly.MaxValue), DateTimeKind.Utc));
            q = q.Where(e => e.FechaInicio <= dt);
        }
        var list = await q.OrderBy(e => e.FechaInicio).Take(200).ToListAsync(ct);
        return await MapEventosAsync(list, ct);
    }

    public async Task<EventoInternoDto?> GetEventoInternoAsync(Guid id, CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var e = await _db.CalendarioEventos.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.OrganizacionId == orgId, ct);
        if (e is null) return null;
        var dtos = await MapEventosAsync(new[] { e }, ct);
        return dtos[0];
    }

    private async Task<List<EventoInternoDto>> MapEventosAsync(IEnumerable<CalendarioEvento> eventos, CancellationToken ct)
    {
        var tenantIds = eventos.Where(e => e.TenantId.HasValue).Select(e => e.TenantId!.Value).Distinct().ToList();
        var nombres = await _db.Tenants.AsNoTracking()
            .Where(t => tenantIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Nombre, ct);
        return eventos.Select(e => new EventoInternoDto(
            e.Id, e.OrganizacionId, e.TenantId,
            e.TenantId.HasValue && nombres.TryGetValue(e.TenantId.Value, out var n) ? n : null,
            e.Titulo, e.Descripcion, e.Tipo,
            e.FechaInicio, e.FechaFin, e.EsDiaCompleto, e.RecordatorioMinutos,
            e.CreadoPorUsuarioId, e.CreatedAt)).ToList();
    }

    public async Task<EventoInternoDto> CrearEventoInternoAsync(CrearEventoInternoRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Titulo)) throw new InvalidOperationException("Titulo obligatorio.");
        if (req.FechaFin.HasValue && req.FechaFin < req.FechaInicio)
            throw new InvalidOperationException("FechaFin debe ser >= FechaInicio.");
        var orgId = await GetOrganizacionIdActualAsync(ct);
        if (req.TenantId is { } tid)
        {
            var pertenece = await _db.Tenants.AnyAsync(t => t.Id == tid && t.OrganizacionId == orgId, ct);
            if (!pertenece) throw new InvalidOperationException("La copropiedad indicada no pertenece a tu organizacion.");
        }
        var e = new CalendarioEvento
        {
            OrganizacionId = orgId,
            TenantId = req.TenantId,
            Titulo = req.Titulo.Trim(),
            Descripcion = req.Descripcion?.Trim(),
            Tipo = req.Tipo,
            FechaInicio = req.FechaInicio.ToUniversalTime(),
            FechaFin = req.FechaFin?.ToUniversalTime(),
            EsDiaCompleto = req.EsDiaCompleto,
            RecordatorioMinutos = req.RecordatorioMinutos,
            CreadoPorUsuarioId = GetUsuarioActualId()
        };
        _db.CalendarioEventos.Add(e);
        await _db.SaveChangesAsync(ct);

        // T.2: confirmacion InApp al creador. Recordatorios delay-based quedan para Fase 2
        // (necesitan cron que escanee CalendarioEvento.FechaInicio - RecordatorioMinutos).
        await _noti.EnviarAsync(new Propia.Application.Notificaciones.EnviarNotificacionRequest(
            Canal: Domain.Enums.CanalNotificacion.InApp,
            Cuerpo: $"Tu evento '{e.Titulo}' quedo agendado para {e.FechaInicio.ToLocalTime():yyyy-MM-dd HH:mm}.",
            TenantId: e.TenantId,
            UsuarioDestinatarioId: e.CreadoPorUsuarioId,
            Asunto: "Evento agendado",
            Prioridad: Domain.Enums.PrioridadNotificacion.Baja,
            ModuloOrigenCodigo: "1.2",
            EntidadOrigenId: e.Id), ct);

        return (await GetEventoInternoAsync(e.Id, ct))!;
    }

    public async Task<bool> ActualizarEventoInternoAsync(Guid id, ActualizarEventoInternoRequest req, CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var e = await _db.CalendarioEventos.FirstOrDefaultAsync(x => x.Id == id && x.OrganizacionId == orgId, ct);
        if (e is null) return false;
        e.Titulo = req.Titulo.Trim();
        e.Descripcion = req.Descripcion?.Trim();
        e.Tipo = req.Tipo;
        e.FechaInicio = req.FechaInicio.ToUniversalTime();
        e.FechaFin = req.FechaFin?.ToUniversalTime();
        e.EsDiaCompleto = req.EsDiaCompleto;
        e.RecordatorioMinutos = req.RecordatorioMinutos;
        e.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarEventoInternoAsync(Guid id, CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var e = await _db.CalendarioEventos.FirstOrDefaultAsync(x => x.Id == id && x.OrganizacionId == orgId, ct);
        if (e is null) return false;
        _db.CalendarioEventos.Remove(e);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ===========================================================================
    // Configuracion del usuario
    // ===========================================================================

    public async Task<CalendarioConfigDto> GetConfigAsync(CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var userId = GetUsuarioActualId();
        var cfg = await GetOrCreateConfigAsync(userId, orgId, ct);
        return ToDto(cfg);
    }

    private async Task<CalendarioConfigUsuario> GetOrCreateConfigAsync(Guid userId, Guid orgId, CancellationToken ct)
    {
        var cfg = await _db.CalendarioConfigUsuarios
            .FirstOrDefaultAsync(c => c.UsuarioId == userId && c.OrganizacionId == orgId, ct);
        if (cfg is null)
        {
            cfg = new CalendarioConfigUsuario { UsuarioId = userId, OrganizacionId = orgId };
            _db.CalendarioConfigUsuarios.Add(cfg);
            await _db.SaveChangesAsync(ct);
        }
        return cfg;
    }

    private static CalendarioConfigDto ToDto(CalendarioConfigUsuario c)
    {
        IReadOnlyList<Guid>? cops = null;
        IReadOnlyList<CategoriaEvento>? tipos = null;
        if (!string.IsNullOrWhiteSpace(c.FiltroCopropiedadesJson))
            try { cops = JsonSerializer.Deserialize<List<Guid>>(c.FiltroCopropiedadesJson); } catch { }
        if (!string.IsNullOrWhiteSpace(c.FiltroTiposJson))
            try { tipos = JsonSerializer.Deserialize<List<CategoriaEvento>>(c.FiltroTiposJson); } catch { }
        return new CalendarioConfigDto(c.VistaDefault, c.UltimaVista, cops, tipos, c.IcalToken,
            c.AnticipacionAsamblea, c.AnticipacionTarea, c.AnticipacionMantenimiento, c.AnticipacionPqrsd);
    }

    public async Task<CalendarioConfigDto> ActualizarConfigAsync(ActualizarConfigCalendarioRequest req, CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var userId = GetUsuarioActualId();
        var cfg = await GetOrCreateConfigAsync(userId, orgId, ct);
        cfg.VistaDefault = req.VistaDefault;
        cfg.UltimaVista = req.UltimaVista ?? req.VistaDefault;
        cfg.FiltroCopropiedadesJson = req.FiltroCopropiedades is null ? null : JsonSerializer.Serialize(req.FiltroCopropiedades);
        cfg.FiltroTiposJson = req.FiltroTipos is null ? null : JsonSerializer.Serialize(req.FiltroTipos);
        cfg.AnticipacionAsamblea = req.AnticipacionAsamblea;
        cfg.AnticipacionTarea = req.AnticipacionTarea;
        cfg.AnticipacionMantenimiento = req.AnticipacionMantenimiento;
        cfg.AnticipacionPqrsd = req.AnticipacionPqrsd;
        cfg.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToDto(cfg);
    }

    public async Task<Guid> GenerarOReGenerarIcalTokenAsync(CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var userId = GetUsuarioActualId();
        var cfg = await GetOrCreateConfigAsync(userId, orgId, ct);
        cfg.IcalToken = Guid.NewGuid();
        cfg.IcalTokenGeneradoAt = DateTimeOffset.UtcNow;
        cfg.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return cfg.IcalToken.Value;
    }

    public async Task<bool> RevocarIcalTokenAsync(CancellationToken ct)
    {
        var orgId = await GetOrganizacionIdActualAsync(ct);
        var userId = GetUsuarioActualId();
        var cfg = await _db.CalendarioConfigUsuarios
            .FirstOrDefaultAsync(c => c.UsuarioId == userId && c.OrganizacionId == orgId, ct);
        if (cfg is null) return false;
        cfg.IcalToken = null;
        cfg.IcalTokenGeneradoAt = null;
        cfg.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<string?> GenerarIcsAsync(Guid token, CancellationToken ct)
    {
        var cfg = await _db.CalendarioConfigUsuarios.AsNoTracking()
            .FirstOrDefaultAsync(c => c.IcalToken == token, ct);
        if (cfg is null) return null;

        // Construir feed RFC 5545 minimo
        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCALENDAR");
        sb.AppendLine("VERSION:2.0");
        sb.AppendLine("PRODID:-//PROPIA//Calendario Multi-Copropiedad//ES");
        sb.AppendLine("CALSCALE:GREGORIAN");

        // Mismo agregador que la pantalla, con los filtros guardados del usuario (copropiedades y conceptos).
        // La peticion es anonima (el token reemplaza la sesion): el agregador fija el tenant de cada copropiedad.
        var accesibles = await TenantsAccesiblesAsync(cfg.UsuarioId, ct);
        IReadOnlyList<Guid>? copsCfg = null;
        IReadOnlyList<CategoriaEvento>? tiposCfg = null;
        if (!string.IsNullOrWhiteSpace(cfg.FiltroCopropiedadesJson))
            try { copsCfg = JsonSerializer.Deserialize<List<Guid>>(cfg.FiltroCopropiedadesJson); } catch { }
        if (!string.IsNullOrWhiteSpace(cfg.FiltroTiposJson))
            try { tiposCfg = JsonSerializer.Deserialize<List<CategoriaEvento>>(cfg.FiltroTiposJson); } catch { }
        var cops = copsCfg is { Count: > 0 } ? copsCfg : accesibles.Select(t => t.Id).ToList();
        var hoy = Propia.Application.Porteria.PorteriaFechas.HoyColombia();
        var eventos = await AgregarAsync(cfg.UsuarioId, cfg.OrganizacionId,
            new FiltroCalendarioDto(hoy.AddDays(-30), hoy.AddDays(180), cops, tiposCfg is { Count: > 0 } ? tiposCfg : null), ct);
        var multi = cops.Count > 1;
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'");
        foreach (var e in eventos)
        {
            sb.AppendLine("BEGIN:VEVENT");
            sb.AppendLine($"UID:{e.Id.Replace(':', '-')}@propia.local");
            sb.AppendLine($"DTSTAMP:{stamp}");
            if (e.EsDiaCompleto)
            {
                var ini = DateOnly.FromDateTime(e.FechaInicio.DateTime);
                var fin = e.FechaFin is { } ff ? DateOnly.FromDateTime(ff.DateTime) : ini;
                sb.AppendLine($"DTSTART;VALUE=DATE:{ini:yyyyMMdd}");
                sb.AppendLine($"DTEND;VALUE=DATE:{fin.AddDays(1):yyyyMMdd}");
            }
            else
            {
                sb.AppendLine($"DTSTART:{e.FechaInicio.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
                var fin = e.FechaFin ?? e.FechaInicio.AddHours(1);
                sb.AppendLine($"DTEND:{fin.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
            }
            var cop = multi && !string.IsNullOrWhiteSpace(e.CopropiedadNombre) ? $" - {e.CopropiedadNombre}" : "";
            sb.AppendLine($"SUMMARY:{EscapeIcs(e.Titulo + cop)}");
            if (!string.IsNullOrWhiteSpace(e.Lugar))
                sb.AppendLine($"LOCATION:{EscapeIcs(e.Lugar)}");
            if (!string.IsNullOrWhiteSpace(e.Descripcion))
                sb.AppendLine($"DESCRIPTION:{EscapeIcs(e.Descripcion)}");
            sb.AppendLine("END:VEVENT");
        }

        sb.AppendLine("END:VCALENDAR");
        // RFC 5545 pide CRLF; AppendLine usa el salto del sistema (LF en Linux/Railway).
        return sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    private static string EscapeIcs(string s) => s.Replace("\r", "").Replace(",", "\\,").Replace(";", "\\;").Replace("\n", "\\n");

    // ===========================================================================
    // Resumen
    // ===========================================================================

    public async Task<ResumenCalendarioDto> GetResumenAsync(CancellationToken ct)
    {
        var accesibles = await TenantsAccesiblesAsync(GetUsuarioActualId(), ct);
        var hoy = Propia.Application.Porteria.PorteriaFechas.HoyColombia();
        var en30 = hoy.AddDays(30);

        var filtro = new FiltroCalendarioDto(hoy, en30, accesibles.Select(t => t.Id).ToList(), null);
        var todos = await ListarEventosAsync(filtro, ct);
        var criticos = await ListarCriticosAsync(ct);
        return new ResumenCalendarioDto(
            todos.Count,
            criticos.Count,
            todos.Count(e => e.Categoria == CategoriaEvento.Asamblea),
            todos.Count(e => e.Categoria == CategoriaEvento.Mantenimiento),
            todos.Count(e => e.Categoria == CategoriaEvento.Tarea),
            todos.Count(e => e.Categoria == CategoriaEvento.Interno));
    }
}
