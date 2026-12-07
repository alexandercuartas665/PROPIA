using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Application.Common;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales, Fase 4: lado publico del enlace personal (sin sesion). El token fija copropiedad, canal y miembro; el
/// externo solo ve su hilo (Inteligente: el de su registro) y solo lo visible para externos: mensajes del equipo, cambios
/// de estado y sus propios mensajes (nunca los de otros externos ni los hitos internos).
/// </summary>
public sealed class CanalPublicoService : ICanalPublicoService
{
    private const int MaxMensajes = 200;
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICanalEnlaceService _enlace;

    public CanalPublicoService(PropiaDbContext db, ITenantContext tenant, ICanalEnlaceService enlace)
    {
        _db = db; _tenant = tenant; _enlace = enlace;
    }

    private async Task<(Canal Canal, CanalMiembro Miembro, string Hilo)?> ResolverAsync(Guid tenantId, string token, CancellationToken ct)
    {
        var v = _enlace.Validar(token);
        if (v is null || v.Value.TenantId != tenantId) return null;
        _tenant.SetTenant(tenantId);
        await _db.Database.CloseConnectionAsync(); // el interceptor aplica app.tenant_id al reabrir
        var m = await _db.CanalMiembros.Include(x => x.Canal)
            .FirstOrDefaultAsync(x => x.Id == v.Value.MiembroId && x.CanalId == v.Value.CanalId && x.Clase != ClaseMiembroCanal.Interno, ct);
        if (m?.Canal is not { } c || c.Archivado) return null;
        var hilo = c.Tipo == TipoCanal.Consulta && !string.IsNullOrEmpty(m.RegistroScope) ? m.RegistroScope : CanalMensaje.HiloGeneral;
        return (c, m, hilo);
    }

    public async Task<CanalPublicoDto?> ObtenerAsync(Guid tenantId, string token, CancellationToken ct)
    {
        if (await ResolverAsync(tenantId, token, ct) is not { } r) return null;
        var (canal, yo, hilo) = r;
        var mensajes = await _db.CanalMensajes.AsNoTracking()
            .Where(x => x.CanalId == canal.Id && x.Hilo == hilo && x.VisibleExternos
                && (x.AutorClase == null || x.AutorClase == ClaseMiembroCanal.Interno || x.AutorMiembroId == yo.Id))
            .OrderByDescending(x => x.CreatedAt).Take(MaxMensajes).ToListAsync(ct);
        mensajes.Reverse();
        var copropiedad = await _db.Tenants.AsNoTracking().Where(t => t.Id == tenantId).Select(t => t.Nombre).FirstOrDefaultAsync(ct) ?? "";
        return new CanalPublicoDto(canal.Nombre, copropiedad, yo.Rol, yo.Nombre, mensajes.Select(x => Map(x, yo.Id)).ToList());
    }

    public async Task<CanalMensajePublicoDto?> EnviarAsync(Guid tenantId, string token, EnviarMensajePublicoRequest req, CancellationToken ct)
    {
        var texto = (req.Texto ?? "").Trim();
        if (texto.Length == 0) throw new InvalidOperationException("El mensaje no puede estar vac\u00edo.");
        if (texto.Length > 2000) throw new InvalidOperationException("El mensaje admite hasta 2000 caracteres.");
        if (await ResolverAsync(tenantId, token, ct) is not { } r) return null;
        var (canal, yo, hilo) = r;
        var m = new CanalMensaje
        {
            TenantId = canal.TenantId,
            CanalId = canal.Id,
            Hilo = hilo,
            Tipo = TipoMensajeCanal.Normal,
            AutorPersonaId = yo.PersonaId,
            AutorNombre = yo.Nombre,
            AutorClase = yo.Clase,
            AutorMiembroId = yo.Id,
            Via = ViaCanal.Enlace,
            Texto = texto,
            VisibleExternos = true,
        };
        _db.CanalMensajes.Add(m);
        await _db.SaveChangesAsync(ct);
        canal.UltimoMensajeAt = m.CreatedAt;
        yo.UltimaLecturaAt = m.CreatedAt;
        await _db.SaveChangesAsync(ct);
        return Map(m, yo.Id);
    }

    private static CanalMensajePublicoDto Map(CanalMensaje x, Guid yo)
        => new(x.Id, x.Tipo, x.AutorNombre, x.AutorMiembroId == yo, x.Texto, x.CreatedAt);
}
