using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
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
public class CanalesService : ICanalesService
{
    private const int MaxMensajes = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly PropiaDbContext _db;
    private readonly IHttpContextAccessor _http;

    public CanalesService(PropiaDbContext db, IHttpContextAccessor http) { _db = db; _http = http; }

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
            .Where(m => m.PersonaId == a.PersonaId && m.Canal != null && !m.Canal.Archivado)
            .Select(m => new { m.CanalId, m.UltimaLecturaAt })
            .ToListAsync(ct);
        if (mias.Count == 0) return Array.Empty<CanalResumenDto>();
        var ids = mias.Select(m => m.CanalId).ToList();

        var canales = await _db.Canales.AsNoTracking().Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Nombre, c.Tipo, c.Icono, c.Puente, c.UltimoMensajeAt, c.CreatedAt, Miembros = c.Miembros.Count })
            .ToListAsync(ct);

        var ultimos = await _db.CanalMensajes.AsNoTracking().Where(m => ids.Contains(m.CanalId))
            .GroupBy(m => m.CanalId)
            .Select(gr => gr.OrderByDescending(m => m.CreatedAt).First())
            .ToListAsync(ct);
        var ultimoPor = ultimos.ToDictionary(m => m.CanalId);

        // No leidos: mensajes de otros posteriores a la ultima lectura del usuario (los hitos cuentan).
        var lecturas = mias.ToDictionary(m => m.CanalId, m => m.UltimaLecturaAt);
        var candidatos = await _db.CanalMensajes.AsNoTracking()
            .Where(m => ids.Contains(m.CanalId) && (m.AutorPersonaId == null || m.AutorPersonaId != a.PersonaId))
            .Select(m => new { m.CanalId, m.CreatedAt })
            .ToListAsync(ct);
        var noLeidos = candidatos
            .Where(m => lecturas[m.CanalId] is not { } l || m.CreatedAt > l)
            .GroupBy(m => m.CanalId).ToDictionary(gr => gr.Key, gr => gr.Count());

        return canales
            .OrderByDescending(c => c.UltimoMensajeAt ?? c.CreatedAt)
            .Select(c => new CanalResumenDto(c.Id, c.Nombre, c.Tipo, c.Icono, c.Puente, c.Miembros,
                noLeidos.GetValueOrDefault(c.Id),
                ultimoPor.TryGetValue(c.Id, out var u) ? Map(u) : null))
            .ToList();
    }

    public async Task<CanalDetalleDto?> ObtenerAsync(Guid canalId, CancellationToken ct)
    {
        if (await MiMembresiaAsync(canalId, ct) is null) return null;
        var c = await _db.Canales.AsNoTracking().Include(x => x.Miembros).FirstOrDefaultAsync(x => x.Id == canalId, ct);
        if (c is null) return null;
        var mensajes = await _db.CanalMensajes.AsNoTracking().Where(m => m.CanalId == canalId)
            .OrderByDescending(m => m.CreatedAt).Take(MaxMensajes).ToListAsync(ct);
        mensajes.Reverse();
        return MapDetalle(c, mensajes);
    }

    public async Task<IReadOnlyList<CanalMensajeDto>?> MensajesDesdeAsync(Guid canalId, DateTimeOffset? desde, CancellationToken ct)
    {
        if (await MiMembresiaAsync(canalId, ct) is null) return null;
        var q = _db.CanalMensajes.AsNoTracking().Where(m => m.CanalId == canalId);
        if (desde is { } d) q = q.Where(m => m.CreatedAt > d);
        var lista = await q.OrderByDescending(m => m.CreatedAt).Take(MaxMensajes).ToListAsync(ct);
        lista.Reverse();
        return lista.Select(Map).ToList();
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

    // =============================== Escritura ===============================

    public async Task<CanalDetalleDto> CrearAsync(CrearCanalRequest req, CancellationToken ct)
    {
        var nombre = (req.Nombre ?? "").Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("Ponle un nombre al canal.");
        if (nombre.Length > 160) throw new InvalidOperationException("El nombre del canal admite hasta 160 caracteres.");
        if (!Enum.IsDefined(req.Tipo)) throw new InvalidOperationException("Tipo de canal no valido.");
        // Fase 1: solo Tema. Caso (Fase 2) e Inteligente (Fase 3) necesitan el motor de fuentes.
        if (req.Tipo != TipoCanal.Tema)
            throw new InvalidOperationException("Por ahora solo se pueden crear canales de Tema. Los de Caso e Inteligentes llegan en la siguiente fase.");
        // Regla de privacidad: el puente a externos exige un canal acotado (Caso o Inteligente).
        if (req.Puente != PuenteCanal.Ninguno && req.Tipo == TipoCanal.Tema)
            throw new InvalidOperationException("El puente a externos requiere un canal de Caso o Inteligente (regla de privacidad).");

        var a = await ActorAsync(ct);
        if (a.PersonaId is null) throw new InvalidOperationException("Tu usuario no tiene una persona asociada en el directorio; no puede ser miembro de canales.");

        var candidatos = (await CandidatosAsync(ct)).ToDictionary(x => x.PersonaId);
        var canal = new Canal
        {
            Nombre = nombre,
            Tipo = req.Tipo,
            Icono = IconoPorTipo(req.Tipo),
            Puente = req.Puente,
            Fuentes = req.Fuentes is { Count: > 0 } f ? JsonSerializer.Serialize(f, Json) : null,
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
        var hito = Hito(canal.Id, "Canal creado", canal.Icono);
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
        if (texto.Length == 0) throw new InvalidOperationException("El mensaje no puede estar vacio.");
        if (texto.Length > 4000) throw new InvalidOperationException("El mensaje admite hasta 4000 caracteres.");

        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null) return null;
        var canal = await _db.Canales.FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return null;
        if (canal.Archivado) throw new InvalidOperationException("El canal esta archivado.");

        var hilo = canal.Tipo == TipoCanal.Consulta && !string.IsNullOrWhiteSpace(req.Hilo) ? req.Hilo.Trim() : CanalMensaje.HiloGeneral;
        if (hilo.Length > 120) throw new InvalidOperationException("Referencia de hilo no valida.");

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
            Via = ViaCanal.App,
            Texto = texto,
        };
        _db.CanalMensajes.Add(m);
        await _db.SaveChangesAsync(ct);
        // Fechas alineadas con la del mensaje (la pone SaveChanges): orden del rail y "leido hasta aqui".
        canal.UltimoMensajeAt = m.CreatedAt;
        yo.UltimaLecturaAt = m.CreatedAt;
        await _db.SaveChangesAsync(ct);
        return Map(m);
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

        var ids = (req.PersonaIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (ids.Count == 0) throw new InvalidOperationException("Elige a quien invitar.");

        if (req.Clase != ClaseMiembroCanal.Interno)
        {
            // Regla de privacidad FIJA: un externo solo entra a canales cuyas fuentes son sus propios registros.
            if (canal.Tipo == TipoCanal.Tema)
                throw new InvalidOperationException("Regla de privacidad: no puedes invitar externos a un canal de tipo Tema, porque no esta acotado a registros suyos. Crea un canal de Caso o Inteligente con una fuente de sus propios registros.");
            throw new InvalidOperationException("Invitar residentes y proveedores llega con el puente de WhatsApp (Fase 4).");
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
        m.Id, m.Hilo, m.Tipo, m.AutorPersonaId, m.AutorNombre, m.AutorClase, m.Via, m.Texto, m.Icono, m.CreatedAt);

    private static CanalMiembroDto MapMiembro(CanalMiembro m) => new(m.Id, m.Clase, m.PersonaId, m.Nombre, m.Rol, m.Via);

    private static CanalDetalleDto MapDetalle(Canal c, IEnumerable<CanalMensaje> mensajes) => new(
        c.Id, c.Nombre, c.Tipo, c.Icono, c.Puente, LeerFuentes(c.Fuentes),
        c.Miembros.OrderBy(m => m.CreatedAt).Select(MapMiembro).ToList(),
        mensajes.Select(Map).ToList());

    private static IReadOnlyList<CanalFuenteDto> LeerFuentes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<CanalFuenteDto>();
        try { return JsonSerializer.Deserialize<List<CanalFuenteDto>>(json, Json) ?? new(); }
        catch (JsonException) { return Array.Empty<CanalFuenteDto>(); }
    }
}
