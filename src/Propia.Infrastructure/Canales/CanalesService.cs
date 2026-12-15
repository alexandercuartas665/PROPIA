using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Notificaciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales (2026-12-05). Fase 1: canal de Tema interno de punta a punta. El aislamiento por tenant lo
/// aplica el HasQueryFilter global (y RLS FORCE en la BD). Dentro del tenant, un canal solo lo ve quien es
/// miembro: la llave es la persona del usuario (claim persona_id; personas es global, por eso los candidatos
/// se validan contra usuarios_tenant de la copropiedad actual).
/// </summary>
public partial class CanalesService : ICanalesService
{
    private const int MaxMensajes = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly PropiaDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly ICanalPuenteService? _puente;
    private readonly ICanalEnlaceService? _enlace;

    public CanalesService(PropiaDbContext db, IHttpContextAccessor http, ICanalPuenteService? puente = null, ICanalEnlaceService? enlace = null,
        INotificacionDispatcher? notificaciones = null)
    {
        _db = db; _http = http; _puente = puente; _enlace = enlace; _notificaciones = notificaciones;
    }

    private readonly INotificacionDispatcher? _notificaciones;

    // =============================== Actor ===============================

    private sealed record Actor(Guid? UsuarioId, Guid? PersonaId, string Nombre);

    private Actor? _actor;

    private async Task<Actor> ActorAsync(CancellationToken ct)
    {
        if (_actor is not null) return _actor;
        var u = _http.HttpContext?.User;
        Guid? uid = Guid.TryParse(u?.FindFirst("user_id")?.Value, out var g) ? g : null;
        Guid? pid = Guid.TryParse(u?.FindFirst("persona_id")?.Value, out var p) ? p : null;
        if (pid is null && uid is not null)
            pid = await _db.Users.AsNoTracking().Where(x => x.Id == uid).Select(x => x.PersonaId).FirstOrDefaultAsync(ct);

        string? nombre = null;
        if (pid is not null)
        {
            var per = await _db.Personas.AsNoTracking().Where(x => x.Id == pid)
                .Select(x => new { x.Nombres, x.Apellidos }).FirstOrDefaultAsync(ct);
            if (per is not null) nombre = $"{per.Nombres} {per.Apellidos}".Trim();
        }
        nombre ??= u?.FindFirst("name")?.Value ?? u?.FindFirst(ClaimTypes.Name)?.Value
            ?? u?.FindFirst("email")?.Value ?? u?.FindFirst(ClaimTypes.Email)?.Value ?? "Usuario";
        _actor = new Actor(uid, pid, nombre);
        return _actor;
    }

    /// <summary>Miembro del usuario actual en el canal (null = no es miembro o no existe).</summary>
    private async Task<CanalMiembro?> MiMembresiaAsync(Guid canalId, CancellationToken ct)
    {
        var a = await ActorAsync(ct);
        if (a.PersonaId is null) return null;
        return await _db.CanalMiembros.FirstOrDefaultAsync(m => m.CanalId == canalId && m.PersonaId == a.PersonaId, ct);
    }

    // =============================== Lectura ===============================

    public async Task<IReadOnlyList<CanalResumenDto>> ListarAsync(CancellationToken ct)
    {
        var a = await ActorAsync(ct);
        if (a.PersonaId is null) return Array.Empty<CanalResumenDto>();

        var mias = await _db.CanalMiembros.AsNoTracking()
            .Where(m => m.PersonaId == a.PersonaId && m.Canal != null)
            .Select(m => new { m.Id, m.CanalId, m.UltimaLecturaAt, m.CreatedAt, m.Silenciado })
            .ToListAsync(ct);
        if (mias.Count == 0) return Array.Empty<CanalResumenDto>();
        var ids = mias.Select(m => m.CanalId).ToList();

        var canales = await _db.Canales.AsNoTracking().Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Nombre, c.Tipo, c.Icono, c.Puente, c.UltimoMensajeAt, c.CreatedAt, c.Archivado, Miembros = c.Miembros.Count })
            .ToListAsync(ct);

        var ultimos = await _db.CanalMensajes.AsNoTracking().Where(m => ids.Contains(m.CanalId))
            .GroupBy(m => m.CanalId)
            .Select(gr => gr.OrderByDescending(m => m.CreatedAt).First())
            .ToListAsync(ct);
        var ultimoPor = ultimos.ToDictionary(m => m.CanalId);

        // No leidos: mensajes de otros posteriores a la ultima lectura del usuario (los hitos cuentan). Hilo general con
        // la lectura del miembro; los hilos por registro (Inteligente) con su lectura propia (o desde que entro al canal).
        var miembroPor = mias.ToDictionary(m => m.CanalId);
        var misIds = mias.Select(m => m.Id).ToList();
        var lecturasHilo = (await _db.CanalLecturasHilo.AsNoTracking().Where(l => misIds.Contains(l.MiembroId))
                .Select(l => new { l.CanalId, l.Hilo, l.UltimaLecturaAt }).ToListAsync(ct))
            .ToDictionary(l => (l.CanalId, l.Hilo), l => l.UltimaLecturaAt);
        var candidatos = await _db.CanalMensajes.AsNoTracking()
            .Where(m => ids.Contains(m.CanalId) && (m.AutorPersonaId == null || m.AutorPersonaId != a.PersonaId))
            .Select(m => new { m.CanalId, m.Hilo, m.CreatedAt })
            .ToListAsync(ct);
        var noLeidos = candidatos
            .Where(m =>
            {
                var mi = miembroPor[m.CanalId];
                DateTimeOffset? l = m.Hilo == CanalMensaje.HiloGeneral ? mi.UltimaLecturaAt
                    : lecturasHilo.TryGetValue((m.CanalId, m.Hilo), out var lh) ? lh : mi.CreatedAt;
                return l is null || m.CreatedAt > l;
            })
            .GroupBy(m => m.CanalId).ToDictionary(gr => gr.Key, gr => gr.Count());

        return canales
            .OrderByDescending(c => c.UltimoMensajeAt ?? c.CreatedAt)
            .Select(c => new CanalResumenDto(c.Id, c.Nombre, c.Tipo, c.Icono, c.Puente, c.Miembros,
                noLeidos.GetValueOrDefault(c.Id),
                ultimoPor.TryGetValue(c.Id, out var u) ? Map(u) : null,
                c.Archivado, miembroPor[c.Id].Silenciado))
            .ToList();
    }

    public async Task<CanalDetalleDto?> ObtenerAsync(Guid canalId, CancellationToken ct)
    {
        if (await MiMembresiaAsync(canalId, ct) is not { } yo) return null;
        var c = await _db.Canales.AsNoTracking().Include(x => x.Miembros).FirstOrDefaultAsync(x => x.Id == canalId, ct);
        if (c is null) return null;
        // En un Inteligente los hilos por registro se piden aparte (MensajesHiloAsync); aqui va la conversacion general.
        var mensajes = await _db.CanalMensajes.AsNoTracking().Where(m => m.CanalId == canalId && m.Hilo == CanalMensaje.HiloGeneral)
            .OrderByDescending(m => m.CreatedAt).Take(MaxMensajes).ToListAsync(ct);
        mensajes.Reverse();
        return MapDetalle(c, mensajes) with { Silenciado = yo.Silenciado };
    }

    public async Task<IReadOnlyList<CanalMensajeDto>?> MensajesDesdeAsync(Guid canalId, DateTimeOffset? desde, CancellationToken ct)
    {
        return await MensajesHiloAsync(canalId, CanalMensaje.HiloGeneral, desde, ct);
    }

    public async Task<IReadOnlyList<CanalCandidatoDto>> CandidatosAsync(CancellationToken ct)
    {
        var lista = await _db.UsuariosTenant.AsNoTracking()
            .Where(u => u.Estado == EstadoUsuarioTenant.Activo && !u.Archivado
                && (u.RolNavigation == null
                    || u.RolNavigation.Categoria == CategoriaRol.Administrativo
                    || u.RolNavigation.Categoria == CategoriaRol.PersonalOperativo))
            .Select(u => new
            {
                u.PersonaId,
                Nombre = u.Persona != null ? (u.Persona.Nombres + " " + u.Persona.Apellidos) : "",
                Rol = u.RolNavigation != null ? u.RolNavigation.Nombre : u.Rol,
            })
            .ToListAsync(ct);
        return lista
            .Where(x => !string.IsNullOrWhiteSpace(x.Nombre))
            .GroupBy(x => x.PersonaId).Select(gr => gr.First())
            .OrderBy(x => x.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => new CanalCandidatoDto(x.PersonaId, x.Nombre.Trim(), x.Rol))
            .ToList();
    }

    // =============================== Registros ancla (Fase 2) ===============================

    public async Task<IReadOnlyList<CanalRegistroDto>> RegistrosAsync(string modulo, string? q, Guid? id, CancellationToken ct)
    {
        const int Max = 30;
        var texto = (q ?? "").Trim();
        if (texto.Length > 80) texto = texto[..80];
        var like = "%" + texto.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        switch (modulo)
        {
            case CanalModuloAncla.Pqrsd:
                {
                    var qq = _db.PqrsdExpedientes.AsNoTracking();
                    if (id is Guid g) qq = qq.Where(x => x.Id == g);
                    else
                    {
                        qq = qq.Where(x => !x.Archivado);
                        if (texto.Length > 0) qq = qq.Where(x => EF.Functions.ILike(x.NumeroRadicado, like) || EF.Functions.ILike(x.Descripcion, like));
                    }
                    var l = await qq.OrderByDescending(x => x.CreatedAt).Take(Max)
                        .Select(x => new { x.Id, x.NumeroRadicado, x.Descripcion, x.Estado }).ToListAsync(ct);
                    return l.Select(x => new CanalRegistroDto(modulo, x.Id, x.NumeroRadicado, Corto(x.Descripcion, 70),
                        PropiaDbContext.EtqPqrsd(x.Estado))).ToList();
                }
            case CanalModuloAncla.Tarea:
                {
                    var qq = _db.Tareas.AsNoTracking().Where(x => !x.Eliminada);
                    if (id is Guid g) qq = qq.Where(x => x.Id == g);
                    else
                    {
                        qq = qq.Where(x => !x.Cerrada);
                        if (texto.Length > 0) qq = qq.Where(x => EF.Functions.ILike(x.NumeroTarea, like) || EF.Functions.ILike(x.Titulo, like));
                    }
                    var l = await qq.OrderByDescending(x => x.CreatedAt).Take(Max)
                        .Select(x => new { x.Id, x.NumeroTarea, x.Titulo, Estado = x.Estado != null ? x.Estado.Nombre : null }).ToListAsync(ct);
                    return l.Select(x => new CanalRegistroDto(modulo, x.Id, x.NumeroTarea, Corto(x.Titulo, 70), x.Estado)).ToList();
                }
            case CanalModuloAncla.Equipo:
                {
                    var qq = _db.EquiposActivos.AsNoTracking();
                    if (id is Guid g) qq = qq.Where(x => x.Id == g);
                    else if (texto.Length > 0)
                        qq = qq.Where(x => EF.Functions.ILike(x.Nombre, like) || (x.CodigoBarra != null && EF.Functions.ILike(x.CodigoBarra, like))
                            || (x.NumeroSerie != null && EF.Functions.ILike(x.NumeroSerie, like)) || (x.Ubicacion != null && EF.Functions.ILike(x.Ubicacion, like)));
                    var l = await qq.OrderBy(x => x.Nombre).Take(Max)
                        .Select(x => new { x.Id, x.Nombre, x.CodigoBarra, x.NumeroSerie, x.Ubicacion, x.Estado }).ToListAsync(ct);
                    return l.Select(x => new CanalRegistroDto(modulo, x.Id,
                        !string.IsNullOrWhiteSpace(x.CodigoBarra) ? x.CodigoBarra.Trim() : !string.IsNullOrWhiteSpace(x.NumeroSerie) ? x.NumeroSerie.Trim() : "Equipo", Corto(x.Nombre, 70),
                        string.Join(" \u00b7 ", new[] { x.Ubicacion, PropiaDbContext.EtqEquipo(x.Estado) }.Where(v => !string.IsNullOrWhiteSpace(v))))).ToList();
                }
            case CanalModuloAncla.Contrato:
                {
                    var qq = _db.ContratosServicio.AsNoTracking();
                    if (id is Guid g) qq = qq.Where(x => x.Id == g);
                    else if (texto.Length > 0)
                        qq = qq.Where(x => EF.Functions.ILike(x.Proveedor, like) || (x.NumeroContrato != null && EF.Functions.ILike(x.NumeroContrato, like))
                            || (x.TipoServicioTexto != null && EF.Functions.ILike(x.TipoServicioTexto, like)));
                    var l = await qq.OrderByDescending(x => x.CreatedAt).Take(Max)
                        .Select(x => new { x.Id, x.NumeroContrato, x.Proveedor, x.TipoServicioTexto, x.Estado }).ToListAsync(ct);
                    return l.Select(x => new CanalRegistroDto(modulo, x.Id,
                        string.IsNullOrWhiteSpace(x.NumeroContrato) ? "Contrato" : x.NumeroContrato.Trim(),
                        Corto(string.IsNullOrWhiteSpace(x.TipoServicioTexto) ? x.Proveedor : $"{x.Proveedor} ({x.TipoServicioTexto})", 70),
                        PropiaDbContext.EtqContrato(x.Estado))).ToList();
                }
            default:
                throw new InvalidOperationException("M\u00f3dulo no v\u00e1lido para un canal de caso.");
        }
    }

    public async Task<IReadOnlyList<CanalResumenDto>> PorRegistroAsync(string modulo, Guid registroId, CancellationToken ct)
    {
        var ids = await _db.Canales.AsNoTracking()
            .Where(c => c.AnclaModulo == modulo && c.AnclaRegistroId == registroId && !c.Archivado)
            .Select(c => c.Id).ToListAsync(ct);
        if (ids.Count == 0) return Array.Empty<CanalResumenDto>();
        return (await ListarAsync(ct)).Where(c => ids.Contains(c.Id)).ToList();
    }

    private static string Corto(string? s, int max)
    {
        var t = string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "\u2026";
    }

    // =============================== Escritura ===============================

    public async Task<CanalDetalleDto> CrearAsync(CrearCanalRequest req, CancellationToken ct)
    {
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("Ponle un nombre al canal.");
        if (nombre.Length > 160) throw new InvalidOperationException("El nombre del canal admite hasta 160 caracteres.");
        if (!Enum.IsDefined(req.Tipo)) throw new InvalidOperationException("Tipo de canal no v\u00e1lido.");
        // Regla de privacidad: el puente a externos exige un canal acotado (Caso o Inteligente).
        if (req.Puente != PuenteCanal.Ninguno && req.Tipo == TipoCanal.Tema)
            throw new InvalidOperationException("El puente a externos requiere un canal de Caso o Inteligente (regla de privacidad).");
        if (req.Puente != PuenteCanal.Ninguno)
            throw new InvalidOperationException("El puente se activa al invitar a un residente o proveedor por WhatsApp (Invitar > Externo).");

        // Caso: el registro ancla se valida en el servidor (existe en esta copropiedad) y de el sale la fuente.
        CanalRegistroDto? ancla = null;
        if (req.Tipo == TipoCanal.Caso)
        {
            if (!CanalModuloAncla.Valido(req.AnclaModulo) || req.AnclaRegistroId is not Guid rid || rid == Guid.Empty)
                throw new InvalidOperationException("Elige el registro al que se ancla el caso.");
            ancla = (await RegistrosAsync(req.AnclaModulo!, null, rid, ct)).FirstOrDefault()
                ?? throw new InvalidOperationException("El registro elegido no existe en esta copropiedad.");
        }

        // Inteligente (Fase 3): la fuente es una consulta al modulo; se valida contra el catalogo de la copropiedad.
        CanalFuenteDto? consulta = null;
        string? moduloConsulta = null;
        if (req.Tipo == TipoCanal.Consulta)
        {
            var f0 = req.Fuentes?.FirstOrDefault();
            moduloConsulta = req.AnclaModulo ?? f0?.Modulo;
            consulta = await ValidarFuenteAsync(moduloConsulta, f0?.Reglas, ct);
        }

        var a = await ActorAsync(ct);
        if (a.PersonaId is null) throw new InvalidOperationException("Tu usuario no tiene una persona asociada en el directorio; no puede ser miembro de canales.");

        var candidatos = (await CandidatosAsync(ct)).ToDictionary(x => x.PersonaId);
        var canal = new Canal
        {
            Nombre = nombre,
            Tipo = req.Tipo,
            Icono = ancla is null ? IconoPorTipo(req.Tipo) : CanalModuloAncla.Icono(ancla.Modulo),
            Puente = req.Puente,
            Fuentes = ancla is not null ? JsonSerializer.Serialize(new[] { FuenteDe(ancla) }, Json)
                : consulta is not null ? JsonSerializer.Serialize(new[] { consulta }, Json) : null,
            AnclaModulo = ancla?.Modulo ?? moduloConsulta,
            AnclaRegistroId = ancla?.Id,
            UltimoMensajeAt = DateTimeOffset.UtcNow,
        };
        _db.Canales.Add(canal);

        // Rol propio desde su vinculo con la copropiedad (aunque no figure entre los candidatos, p.ej. archivado).
        var rolPropio = candidatos.TryGetValue(a.PersonaId.Value, out var yo) ? yo.Rol
            : await _db.UsuariosTenant.AsNoTracking().Where(u => u.PersonaId == a.PersonaId)
                .Select(u => u.RolNavigation != null ? u.RolNavigation.Nombre : u.Rol).FirstOrDefaultAsync(ct);
        var creador = new CanalMiembro
        {
            CanalId = canal.Id,
            Clase = ClaseMiembroCanal.Interno,
            PersonaId = a.PersonaId,
            Nombre = a.Nombre,
            Rol = rolPropio,
            Via = ViaCanal.App,
        };
        _db.CanalMiembros.Add(creador);
        foreach (var pid in (req.MiembrosPersonaIds ?? Array.Empty<Guid>()).Distinct())
        {
            if (pid == a.PersonaId) continue;
            if (!candidatos.TryGetValue(pid, out var cand))
                throw new InvalidOperationException("Uno de los integrantes no pertenece al equipo de esta copropiedad.");
            _db.CanalMiembros.Add(new CanalMiembro
            {
                CanalId = canal.Id,
                Clase = ClaseMiembroCanal.Interno,
                PersonaId = pid,
                Nombre = cand.Nombre,
                Rol = cand.Rol,
                Via = ViaCanal.App,
            });
        }
        var hito = Hito(canal.Id, ancla is not null
            ? $"Canal de caso anclado a {CanalModuloAncla.Etiqueta(ancla.Modulo)} {EtiquetaDe(ancla)}"
            : consulta is not null
                ? $"Canal inteligente: trae autom\u00e1ticamente los registros de {consulta.Modulo} con {consulta.Etiqueta}"
                : "Canal creado", canal.Icono);
        _db.CanalMensajes.Add(hito);
        await _db.SaveChangesAsync(ct);
        // El creador ya vio el hito de alta: su lectura queda en la fecha real del hito (la pone SaveChanges).
        creador.UltimaLecturaAt = hito.CreatedAt;
        canal.UltimoMensajeAt = hito.CreatedAt;
        await _db.SaveChangesAsync(ct);

        return (await ObtenerAsync(canal.Id, ct))!;
    }

    public async Task<CanalMensajeDto?> EnviarAsync(Guid canalId, EnviarMensajeCanalRequest req, CancellationToken ct)
    {
        var texto = (req.Texto ?? "").Trim();
        if (texto.Length == 0) throw new InvalidOperationException("El mensaje no puede estar vac\u00edo.");
        if (texto.Length > 4000) throw new InvalidOperationException("El mensaje admite hasta 4000 caracteres.");

        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null) return null;
        var canal = await _db.Canales.FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return null;
        if (canal.Archivado) throw new InvalidOperationException("El canal est\u00e1 archivado.");

        var hilo = await HiloValidoAsync(canal, req.Hilo, ct);

        var a = await ActorAsync(ct);
        var m = new CanalMensaje
        {
            CanalId = canalId,
            Hilo = hilo,
            Tipo = TipoMensajeCanal.Normal,
            AutorPersonaId = a.PersonaId,
            AutorUsuarioId = a.UsuarioId,
            AutorNombre = yo.Nombre,
            AutorClase = yo.Clase,
            AutorMiembroId = yo.Id,
            Via = ViaCanal.App,
            Texto = texto,
            // Una pregunta a @Propia es del equipo: no sale a los externos (ni por WhatsApp ni por el enlace).
            VisibleExternos = !(yo.Clase == ClaseMiembroCanal.Interno && AsistenteCanalAgente.EsMencion(texto)),
        };
        // Fase 4: lo que escribe el equipo sale por WhatsApp a los externos del hilo.
        if (m.VisibleExternos && yo.Clase == ClaseMiembroCanal.Interno && await HayExternosWhatsAppAsync(_db, canal, hilo, ct))
            m.EstadoEnvio = "pendiente";
        _db.CanalMensajes.Add(m);
        await _db.SaveChangesAsync(ct);
        // Fechas alineadas con la del mensaje (la pone SaveChanges): orden del rail y "leido hasta aqui".
        canal.UltimoMensajeAt = m.CreatedAt;
        await MarcarLecturaAsync(yo, hilo, m.CreatedAt, ct);
        await _db.SaveChangesAsync(ct);
        if (m.EstadoEnvio == "pendiente" && _puente is not null)
        {
            // La salida no rompe el envio: si falla queda pendiente/fallido y el job la reintenta.
            try { await _puente.EnviarPendientesAsync(canalId, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
            var est = await _db.CanalMensajes.AsNoTracking().Where(x => x.Id == m.Id).Select(x => new { x.EstadoEnvio, x.EnvioError }).FirstAsync(ct);
            m.EstadoEnvio = est.EstadoEnvio; m.EnvioError = est.EnvioError;
        }
        if (yo.Clase == ClaseMiembroCanal.Interno && req.Menciones is { Count: > 0 })
            await AvisarMencionesAsync(canal, yo, req.Menciones, texto, ct);
        return Map(m);
    }

    /// <summary>
    /// @menciones: aviso a cada integrante INTERNO mencionado (en la app y por sus contactos de Mi Perfil). Solo cuenta
    /// quien es integrante del canal y no es el autor; el aviso no rompe el envio si falla.
    /// </summary>
    private async Task AvisarMencionesAsync(Canal canal, CanalMiembro autor, IReadOnlyList<Guid> menciones, string texto, CancellationToken ct)
    {
        if (_notificaciones is null) return;
        var ids = menciones.Where(x => x != Guid.Empty && x != autor.PersonaId).Distinct().Take(20).ToList();
        if (ids.Count == 0) return;
        var destino = await _db.CanalMiembros.AsNoTracking()
            .Where(x => x.CanalId == canal.Id && x.Clase == ClaseMiembroCanal.Interno && x.PersonaId != null && ids.Contains(x.PersonaId.Value))
            .Select(x => x.PersonaId!.Value).Distinct().ToListAsync(ct);
        var cuerpo = texto.Length > 300 ? texto[..300] + "..." : texto;
        foreach (var pid in destino)
        {
            try
            {
                await _notificaciones.EnviarEventoUsuarioAsync(pid, $"{autor.Nombre} te mencion\u00f3 en el canal \u00ab{canal.Nombre}\u00bb",
                    cuerpo, ModuloCodigo.Canales, canal.Id, canal.TenantId, ct: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
    }

    public async Task<bool> MarcarLeidoAsync(Guid canalId, CancellationToken ct)
    {
        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null) return false;
        yo.UltimaLecturaAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<CanalMiembroDto>?> InvitarAsync(Guid canalId, InvitarCanalRequest req, CancellationToken ct)
    {
        if (await MiMembresiaAsync(canalId, ct) is null) return null;
        var canal = await _db.Canales.Include(c => c.Miembros).FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return null;
        if (canal.Archivado) throw new InvalidOperationException("El canal est\u00e1 archivado.");

        var ids = (req.PersonaIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (ids.Count == 0) throw new InvalidOperationException("Elige a qui\u00e9n invitar.");

        if (req.Clase != ClaseMiembroCanal.Interno)
        {
            // Regla de privacidad FIJA: un externo solo entra a canales cuyas fuentes son sus propios registros.
            if (canal.Tipo == TipoCanal.Tema)
                throw new InvalidOperationException("Regla de privacidad: no puedes invitar externos a un canal de tipo Tema, porque no est\u00e1 acotado a registros suyos. Crea un canal de Caso o Inteligente con una fuente de sus propios registros.");
            throw new InvalidOperationException("Para invitar residentes o proveedores usa la pesta\u00f1a Externo: quedan acotados a su propio registro.");
        }

        var candidatos = (await CandidatosAsync(ct)).ToDictionary(x => x.PersonaId);
        var ya = canal.Miembros.Where(m => m.PersonaId != null).Select(m => m.PersonaId!.Value).ToHashSet();
        foreach (var pid in ids)
        {
            if (ya.Contains(pid)) continue;
            if (!candidatos.TryGetValue(pid, out var cand))
                throw new InvalidOperationException("Uno de los invitados no pertenece al equipo de esta copropiedad.");
            // Hijo con Id ya asignado: se agrega por su DbSet (si no, EF lo toma como existente: UPDATE de 0 filas).
            _db.CanalMiembros.Add(new CanalMiembro
            {
                CanalId = canal.Id,
                Clase = ClaseMiembroCanal.Interno,
                PersonaId = pid,
                Nombre = cand.Nombre,
                Rol = cand.Rol,
                Via = ViaCanal.App,
            });
        }
        await _db.SaveChangesAsync(ct);

        return await _db.CanalMiembros.AsNoTracking().Where(m => m.CanalId == canalId)
            .OrderBy(m => m.CreatedAt).Select(m => MapMiembro(m)).ToListAsync(ct);
    }

    // =============================== Mapeo ===============================

    private static string IconoPorTipo(TipoCanal t) => t switch
    {
        TipoCanal.Caso => "fi-rr-anchor",
        TipoCanal.Consulta => "fi-rr-filter",
        _ => "fi-rr-comments",
    };

    private static CanalMensaje Hito(Guid canalId, string texto, string? icono) => new()
    {
        CanalId = canalId,
        Tipo = TipoMensajeCanal.Hito,
        Texto = texto,
        Icono = icono ?? "fi-rr-bell",
        Via = ViaCanal.App,
    };

    private static CanalMensajeDto Map(CanalMensaje m) => new(
        m.Id, m.Hilo, m.Tipo, m.AutorPersonaId, m.AutorNombre, m.AutorClase, m.Via, m.Texto, m.Icono, m.CreatedAt,
        m.EstadoEnvio, m.EnvioError, CanalPropuesta.Dto(m));

    /// <summary>Para los otros servicios del modulo (asistente): el mismo mapeo del canal.</summary>
    internal static CanalMensajeDto MapMensaje(CanalMensaje m) => Map(m);

    private static CanalMiembroDto MapMiembro(CanalMiembro m) => new(m.Id, m.Clase, m.PersonaId, m.Nombre, m.Rol, m.Via, m.RegistroScope);

    private static CanalDetalleDto MapDetalle(Canal c, IEnumerable<CanalMensaje> mensajes)
    {
        var fuentes = LeerFuentes(c.Fuentes);
        CanalAnclaDto? ancla = c.AnclaModulo is { } am && c.AnclaRegistroId is { } ar
            ? new CanalAnclaDto(am, ar, fuentes.FirstOrDefault()?.Etiqueta ?? CanalModuloAncla.Etiqueta(am), CanalModuloAncla.Ruta(am, ar))
            : null;
        return new(c.Id, c.Nombre, c.Tipo, c.Icono, c.Puente, fuentes,
            c.Miembros.OrderBy(m => m.CreatedAt).Select(MapMiembro).ToList(),
            mensajes.Select(Map).ToList(), ancla, c.AnclaModulo, c.Archivado);
    }

    private static string EtiquetaDe(CanalRegistroDto r)
        => string.IsNullOrWhiteSpace(r.Titulo) ? r.Codigo : $"{r.Codigo} \u00b7 {r.Titulo}";

    /// <summary>Fuente mas estrecha: el registro por id (mismo lenguaje de reglas que FiltroDinamico).</summary>
    private static CanalFuenteDto FuenteDe(CanalRegistroDto r) => new(
        CanalModuloAncla.Etiqueta(r.Modulo), new[] { new CanalReglaDto("id", "=", r.Id.ToString()) }, EtiquetaDe(r));

    private static IReadOnlyList<CanalFuenteDto> LeerFuentes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<CanalFuenteDto>();
        try { return JsonSerializer.Deserialize<List<CanalFuenteDto>>(json, Json) ?? new(); }
        catch (JsonException) { return Array.Empty<CanalFuenteDto>(); }
    }
}
