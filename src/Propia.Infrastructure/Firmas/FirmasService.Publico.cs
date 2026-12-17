using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Propia.Application.Firmas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Firmas;

/// <summary>
/// Firmas, Ola 2: firmantes EXTERNOS por enlace (sin usuario) y el trabajo del job (vencimiento + recordatorios).
/// El enlace es un token firmado con DataProtection (llaves en la BD, mismo esquema que Canales y Asambleas) que lleva
/// copropiedad, sobre, firmante y el "sello" TokenHash del firmante; vence 30 dias despues de la fecha limite del sobre
/// (para poder bajar el PDF firmado). Revocar = cambiar el sello. La pagina publica solo ve al firmante del enlace.
/// </summary>
public partial class FirmasService
{
    private static readonly TimeSpan GraciaEnlace = TimeSpan.FromDays(30);
    private const string OrigenVencido = ModuloCodigo.Firmas + ".VENCIDO";

    private string EmitirToken(SolicitudFirma s, FirmanteSolicitud f)
    {
        var hasta = (s.VenceAt ?? DateTimeOffset.UtcNow.AddDays(15)) + GraciaEnlace;
        return _enlaces.Protect($"{s.TenantId:N}|{s.Id:N}|{f.Id:N}|{f.TokenHash}", hasta);
    }

    private string RutaEnlace(SolicitudFirma s, FirmanteSolicitud f) => $"/publico/firma/{s.TenantId}/{EmitirToken(s, f)}";

    /// <summary>Resuelve el enlace: fija la copropiedad (RLS) y carga el sobre y SU firmante externo. Null si no vale.</summary>
    private async Task<(SolicitudFirma S, FirmanteSolicitud F)?> ResolverEnlaceAsync(Guid tenantId, string? token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2000) return null;
        string[] p;
        try { p = _enlaces.Unprotect(token).Split('|'); }
        catch (CryptographicException) { return null; }
        catch (FormatException) { return null; }
        if (p.Length != 4 || !Guid.TryParseExact(p[0], "N", out var tid) || tid != tenantId
            || !Guid.TryParseExact(p[1], "N", out var sobreId) || !Guid.TryParseExact(p[2], "N", out var firmanteId)) return null;

        _tenant.SetTenant(tenantId);
        await _db.Database.CloseConnectionAsync(); // el interceptor aplica app.tenant_id al reabrir
        var s = await CargarAsync(_db.SolicitudesFirma.Where(x => x.EnviadoAt != null), sobreId, ct);
        var f = s?.Firmantes.FirstOrDefault(x => x.Id == firmanteId && x.Externo);
        if (s is null || f is null || string.IsNullOrEmpty(f.TokenHash) || f.TokenHash != p[3]) return null;
        await VencerAsync(new[] { s }, ct);
        return (s, f);
    }

    private async Task<FirmaPublicaDto> PublicaAsync(SolicitudFirma s, FirmanteSolicitud f, CancellationToken ct)
    {
        var copropiedad = await _db.Tenants.AsNoTracking().Where(t => t.Id == s.TenantId).Select(t => t.Nombre).FirstOrDefaultAsync(ct) ?? "";
        var t = Turno(s, f);
        var yo = new FirmanteDto(f.Id, f.Orden, f.Nombre, f.Email, true, true, f.Rol, f.Metodo, f.Estado, f.VistoAt, f.FirmadoAt,
            null, f.Motivo, f.FirmaModo, t.Toca, t.EsperaA);
        var resumen = Resumen(s, Guid.Empty) with { SoyFirmante = true, MiEstado = f.Estado, MeToca = t.Toca, EsperaA = t.EsperaA, SoyAutor = false };
        var d = new FirmaDetalleDto(resumen, s.Mensaje, s.DocumentoNombre, s.DocumentoBytes, s.DocumentoHash, s.FirmadoHash, s.SelladoAt,
            s.CanceladoAt, null, new[] { yo }, Array.Empty<EventoFirmaDto>(), false);
        return new FirmaPublicaDto(copropiedad, d);
    }

    public async Task<FirmaPublicaDto?> PublicoAsync(Guid tenantId, string token, CancellationToken ct)
    {
        if (await ResolverEnlaceAsync(tenantId, token, ct) is not { } r) return null;
        if (_db.ChangeTracker.HasChanges()) await _db.SaveChangesAsync(ct); // pudo vencer
        return await PublicaAsync(r.S, r.F, ct);
    }

    public async Task<bool> PublicoVistoAsync(Guid tenantId, string token, CancellationToken ct)
    {
        if (await ResolverEnlaceAsync(tenantId, token, ct) is not { } r) return false;
        MarcarVisto(r.S, r.F);
        if (_db.ChangeTracker.HasChanges()) await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>PDF del enlace: el original mientras se firma; el firmado (con evidencias) cuando el sobre se sello.</summary>
    public async Task<DocumentoFirmaDto?> PublicoDocumentoAsync(Guid tenantId, string token, CancellationToken ct)
    {
        if (await ResolverEnlaceAsync(tenantId, token, ct) is not { } r) return null;
        var s = r.S;
        var firmado = s.Estado == EstadoSolicitudFirma.Firmada && !string.IsNullOrEmpty(s.FirmadoKey);
        var bytes = await _storage.DownloadAsync(firmado ? s.FirmadoKey! : s.DocumentoKey, ct);
        if (bytes is null) return null;
        var nombre = firmado ? $"{s.Codigo} {s.Titulo} (firmado).pdf" : s.DocumentoNombre;
        return new DocumentoFirmaDto(nombre, "data:application/pdf;base64," + Convert.ToBase64String(bytes));
    }

    public async Task<CodigoOtpFirmaDto?> PublicoCodigoAsync(Guid tenantId, string token, CancellationToken ct)
    {
        if (await ResolverEnlaceAsync(tenantId, token, ct) is not { } r) return null;
        return await EnviarCodigoAsync(r.S, r.F, ct);
    }

    public async Task<FirmaPublicaDto?> PublicoFirmarAsync(Guid tenantId, string token, FirmarDocumentoRequest req, CancellationToken ct)
    {
        if (await ResolverEnlaceAsync(tenantId, token, ct) is not { } r) return null;
        if (req.Modo == ModoFirma.Guardada) throw new InvalidOperationException("Dibuja o escribe tu firma.");
        await FirmarComoAsync(r.S, r.F, req, ct);
        return await PublicaAsync(r.S, r.F, ct);
    }

    public async Task<FirmaPublicaDto?> PublicoRechazarAsync(Guid tenantId, string token, string motivo, CancellationToken ct)
    {
        if (await ResolverEnlaceAsync(tenantId, token, ct) is not { } r) return null;
        ValidarTurno(r.S, r.F);
        await RechazarComoAsync(r.S, r.F, motivo, ct);
        return await PublicaAsync(r.S, r.F, ct);
    }

    // ===================== Lado solicitante: enlace de un externo =====================

    private async Task<(SolicitudFirma S, FirmanteSolicitud F)?> ExternoGestionableAsync(Guid id, Guid firmanteId, Guid personaId, bool gestionar, CancellationToken ct)
    {
        SolicitudFirma s;
        try { s = await GestionableAsync(id, personaId, gestionar, ct); } catch (KeyNotFoundException) { return null; }
        var f = s.Firmantes.FirstOrDefault(x => x.Id == firmanteId) ?? throw new KeyNotFoundException();
        if (!f.Externo) throw new InvalidOperationException("Ese firmante es del equipo: firma desde Propia > Firmas.");
        if (s.EnviadoAt is null) throw new InvalidOperationException("Env\u00eda la solicitud para generar el enlace.");
        if (!Activa(s) || f.Estado is EstadoFirmante.Firmado or EstadoFirmante.Rechazado)
            throw new InvalidOperationException("Ese firmante ya no tiene nada pendiente en esta solicitud.");
        if (string.IsNullOrEmpty(f.TokenHash)) f.TokenHash = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        return (s, f);
    }

    public async Task<string?> EnlaceFirmanteAsync(Guid id, Guid firmanteId, Guid personaId, bool gestionar, CancellationToken ct)
    {
        if (await ExternoGestionableAsync(id, firmanteId, personaId, gestionar, ct) is not { } r) return null;
        if (_db.ChangeTracker.HasChanges()) await _db.SaveChangesAsync(ct);
        return RutaEnlace(r.S, r.F);
    }

    public async Task<bool> ReenviarEnlaceAsync(Guid id, Guid firmanteId, Guid personaId, bool gestionar, CancellationToken ct)
    {
        if (await ExternoGestionableAsync(id, firmanteId, personaId, gestionar, ct) is not { } r) return false;
        if (!Turno(r.S, r.F).Toca) throw new InvalidOperationException($"A {r.F.Nombre} a\u00fan no le toca firmar.");
        if (!await EnviarEnlaceCorreoAsync(r.S, r.F, recordatorio: true, ct)) throw new InvalidOperationException("No se pudo enviar el correo con el enlace.");
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Correo con el enlace de firma a un externo. En Development NO se envia (el SMTP de dev es real): queda el
    /// evento y el enlace se copia desde la ficha. Devuelve si cambio algo para guardar.</summary>
    private async Task<bool> EnviarEnlaceCorreoAsync(SolicitudFirma s, FirmanteSolicitud f, bool recordatorio, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(f.Email)) return false;
        try
        {
            if (_env.IsDevelopment())
            {
                f.UltimoAvisoAt = DateTimeOffset.UtcNow;
                Evento(s, recordatorio ? TipoEventoFirma.Recordatorio : TipoEventoFirma.Enviado, "Sistema",
                    $"Enlace de firma listo para {f.Nombre} (en desarrollo no se env\u00eda el correo).");
                return true;
            }
            var origen = (_config?["App:PublicBaseUrl"] ?? "").Trim().TrimEnd('/');
            if (!Uri.TryCreate(origen, UriKind.Absolute, out _))
            {
                _log.LogWarning("Firmas: falta App:PublicBaseUrl; no se envia el enlace a {Firmante}", f.Id);
                return false;
            }
            var link = origen + RutaEnlace(s, f);
            var asunto = (recordatorio ? "Recordatorio: " : "") + $"Te pidieron firmar: {s.Titulo}";
            var html = $"<p>Hola {WebUtility.HtmlEncode(f.Nombre)},</p>"
                + $"<p>{WebUtility.HtmlEncode(s.CreadoPorNombre)} te pidi\u00f3 firmar el documento <b>{WebUtility.HtmlEncode(s.Titulo)}</b> "
                + $"({WebUtility.HtmlEncode(s.Codigo)}) como {WebUtility.HtmlEncode(f.Rol)}.</p>"
                + (string.IsNullOrWhiteSpace(s.Mensaje) ? "" : $"<p><i>{WebUtility.HtmlEncode(s.Mensaje)}</i></p>")
                + $"<p><a href=\"{WebUtility.HtmlEncode(link)}\" style=\"display:inline-block;padding:10px 18px;border-radius:8px;background:#6D4FE3;color:#ffffff;text-decoration:none;font-weight:600\">Revisar y firmar</a></p>"
                + (s.VenceAt is { } v ? $"<p>Puedes firmar hasta el {v.ToOffset(TimeSpan.FromHours(-5)):dd/MM/yyyy}.</p>" : "")
                + "<p style=\"color:#7C98B6;font-size:12px\">Este enlace es personal: no lo reenv\u00edes. Si no esperabas esta solicitud, ignora este correo.</p>";
            var r = await _email.SendAsync(f.Email!, asunto, html, ct);
            if (!r.Success) { _log.LogWarning("Firmas: no se pudo enviar el enlace a {Firmante}: {Error}", f.Id, r.Error); return false; }
            f.UltimoAvisoAt = DateTimeOffset.UtcNow;
            Evento(s, recordatorio ? TipoEventoFirma.Recordatorio : TipoEventoFirma.Enviado, "Sistema",
                $"Se envi\u00f3 el enlace de firma a {Enmascarar(f.Email!)}.");
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Firmas: no se pudo enviar el enlace a {Firmante}", f.Id);
            return false;
        }
    }

    // ===================== Job: vencimiento y recordatorios automaticos =====================

    public async Task<(int Vencidos, int Recordatorios)> ProcesarPendientesAsync(CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var cfg = await ConfigEntidadAsync(ct);
        var activos = await _db.SolicitudesFirma.Include(s => s.Firmantes)
            .Where(s => s.EnviadoAt != null && (s.Estado == EstadoSolicitudFirma.Pendiente || s.Estado == EstadoSolicitudFirma.EnProceso))
            .ToListAsync(ct);

        // 1) Vencer los atrasados y avisar al autor (tambien los que vencieron al listar en las ultimas 48 h: el
        //    despachador no repite el aviso de un mismo sobre).
        var vencidos = activos.Where(s => s.VenceAt is { } v && v < ahora).ToList();
        if (await VencerAsync(vencidos, ct)) await _db.SaveChangesAsync(ct);
        var desde = ahora.AddHours(-48);
        var porAvisar = await _db.SolicitudesFirma.AsNoTracking()
            .Where(s => s.Estado == EstadoSolicitudFirma.Vencida && s.VenceAt != null && s.VenceAt >= desde)
            .ToListAsync(ct);
        foreach (var s in porAvisar)
            await AvisarAutorAsync(s, OrigenVencido, $"Firma vencida: {s.Titulo}",
                $"{s.Codigo} \u00ab{s.Titulo}\u00bb venci\u00f3 sin todas las firmas. Puedes crear una nueva solicitud desde Firmas.", ct);

        // 2) Recordatorios: a quien le toca y no recibio aviso en los ultimos N dias (configuracion de la copropiedad).
        var recordatorios = 0;
        if (cfg.RecordatoriosAutomaticos && cfg.DiasRecordatorio > 0)
        {
            var umbral = ahora.AddDays(-cfg.DiasRecordatorio);
            foreach (var s in activos.Where(Activa))
            {
                var toca = s.Firmantes.Where(f => Turno(s, f).Toca && (f.UltimoAvisoAt ?? s.EnviadoAt ?? ahora) <= umbral).ToList();
                if (toca.Count == 0) continue;
                Evento(s, TipoEventoFirma.Recordatorio, "Sistema", "Recordatorio autom\u00e1tico a: " + string.Join(", ", toca.Select(f => f.Nombre)) + ".");
                await _db.SaveChangesAsync(ct);
                await AvisarTurnoAsync(s, toca, ct, recordatorio: true);
                recordatorios += toca.Count;
            }
        }
        return (vencidos.Count, recordatorios);
    }
}
