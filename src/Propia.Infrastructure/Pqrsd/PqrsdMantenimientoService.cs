using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Common;
using Propia.Application.Notificaciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Pqrsd;

/// <summary>
/// Tareas de mantenimiento periodicas del modulo 2.9 PQRSD.
/// Invocado por un BackgroundService (en produccion) o manualmente desde tests.
///
/// Capacidad:
///  - AlertarPlazosAsync (G-01): alertas de plazo legal (80% / vencido). AVISA, no cierra.
///
/// NOTA: el cierre automatico tras la ventana de inconformidad se ELIMINO (decision de Alex 2026-09-13): un
/// PQRSD nunca se cierra solo; el cierre es siempre manual. El job de cierre nocturno se elimino por completo
/// (SOLICITUD_FARO_01).
/// </summary>
public class PqrsdMantenimientoService
{
    private readonly PropiaDbContext _db;
    private readonly ICalendarioHabilService _calendario;
    private readonly INotificacionDispatcher _noti;
    private readonly ITenantContext _tenant;
    private readonly ILogger<PqrsdMantenimientoService> _log;

    public PqrsdMantenimientoService(
        PropiaDbContext db,
        ICalendarioHabilService calendario,
        INotificacionDispatcher noti,
        ITenantContext tenant,
        ILogger<PqrsdMantenimientoService> log)
    {
        _db = db;
        _calendario = calendario;
        _noti = noti;
        _tenant = tenant;
        _log = log;
    }


    /// <summary>
    /// Festivos en el plazo legal (2026-12-01). Antes el vencimiento se calculaba solo sin sabados ni domingos.
    /// Para cada expediente abierto (de todos los tenants) se recalcula con la misma regla del recalculo por fecha
    /// de recibido: base (fecha de recibido o radicacion) + dias del tipo + prorroga. Solo se corrige si el
    /// vencimiento actual coincide EXACTO con el calculo viejo (sin festivos) y el nuevo es distinto: asi es
    /// idempotente, no toca los ya calculados con festivos y deja quieto lo que se cambio a mano o con otros dias.
    /// Deja traza en el historial y reinicia la marca de alerta para que el job reevalue el umbral.
    /// </summary>
    public async Task<int> RecalcularPlazosConFestivosAsync(CancellationToken ct)
    {
        var tenantIds = await _db.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);
        int cambiados = 0;
        try
        {
            foreach (var tid in tenantIds)
            {
                try
                {
                    _tenant.SetTenant(tid);
                    await _db.Database.CloseConnectionAsync();

                    var abiertos = await _db.PqrsdExpedientes
                        .Where(e => !e.Archivado && e.Estado != EstadoPqrsd.Cerrada && e.Estado != EstadoPqrsd.ViaInternaAgotada)
                        .ToListAsync(ct);
                    if (abiertos.Count == 0) continue;
                    var diasTipo = await _db.PqrsdTipos.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.DiasHabiles, ct);
                    var diasLegal = await _db.PqrsdConfiguracionPlazos.AsNoTracking().ToDictionaryAsync(p => p.Tipo, p => p.DiasHabiles, ct);
                    var cambiosTenant = 0;
                    foreach (var e in abiertos)
                    {
                        var dias = e.TipoId is Guid t && diasTipo.TryGetValue(t, out var dt) && dt > 0 ? dt
                            : diasLegal.TryGetValue(e.Tipo, out var dl) ? dl : 0;
                        if (dias <= 0) continue;
                        var baseFecha = e.FechaRecibido ?? Propia.Application.Porteria.PorteriaFechas.DiaColombia(e.CreatedAt);
                        var total = dias + e.ProrrogaDias;
                        var viejo = SumarSinFestivos(baseFecha, total);
                        if (e.FechaVencimiento != viejo) continue;
                        var nuevo = await _calendario.SumarDiasHabilesAsync(baseFecha, total, ct);
                        if (nuevo == viejo) continue;
                        e.FechaVencimiento = nuevo;
                        e.AlertaPlazoNotificada = null;
                        e.UpdatedAt = DateTimeOffset.UtcNow;
                        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
                        {
                            ExpedienteId = e.Id,
                            EstadoAnterior = e.Estado,
                            EstadoNuevo = e.Estado,
                            Origen = OrigenCambioEstado.Sistema,
                            Nota = $"Plazo recalculado con festivos: vence {nuevo:dd/MM/yyyy} (antes {viejo:dd/MM/yyyy})."
                        });
                        cambiosTenant++;
                    }
                    if (cambiosTenant > 0) await _db.SaveChangesAsync(ct);
                    cambiados += cambiosTenant;
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Recalculo de plazos con festivos fallo para el tenant {Tenant}", tid);
                    _db.ChangeTracker.Clear();
                }
            }
        }
        finally
        {
            _tenant.Clear();
            await _db.Database.CloseConnectionAsync();
        }
        if (cambiados > 0) _log.LogInformation("PQRSD: {N} vencimientos recalculados con festivos", cambiados);
        return cambiados;
    }

    /// <summary>Calculo viejo del plazo (solo sin sabados ni domingos), para reconocer los vencimientos a corregir.</summary>
    private static DateOnly SumarSinFestivos(DateOnly desde, int dias)
    {
        var d = desde;
        var anadidos = 0;
        while (anadidos < dias)
        {
            d = d.AddDays(1);
            if (d.DayOfWeek != DayOfWeek.Saturday && d.DayOfWeek != DayOfWeek.Sunday) anadidos++;
        }
        return d;
    }

    /// <summary>
    /// Apaga las alertas de plazo del inicio que ya no aplican: el caso se respondio, cerro, archivo o borro, o su
    /// vencimiento se corrio. Antes quedaban encendidas para siempre y dejaban la copropiedad en rojo.
    /// </summary>
    private async Task ResolverAlertasViejasAsync(DateOnly hoy, CancellationToken ct)
    {
        var encendidas = await _db.AlertasCopropiedad
            .Where(a => a.Activa && a.ModuloOrigenCodigo == "2.9" && a.Tipo == TipoAlertaDashboard.PqrsdSinAtender)
            .ToListAsync(ct);
        if (encendidas.Count == 0) return;
        var ids = encendidas.Where(a => a.EntidadId != null).Select(a => a.EntidadId!.Value).Distinct().ToList();
        var abiertos = await _db.PqrsdExpedientes.AsNoTracking()
            .Where(e => ids.Contains(e.Id) && !e.Archivado && (e.Estado == EstadoPqrsd.Recibida || e.Estado == EstadoPqrsd.EnGestion))
            .ToDictionaryAsync(e => e.Id, e => e.FechaVencimiento, ct);
        var cambio = false;
        foreach (var a in encendidas)
        {
            var sigue = a.EntidadId is Guid id && abiertos.TryGetValue(id, out var vence)
                && (a.Severidad != SeveridadAlerta.Critica || hoy > vence);
            if (sigue) continue;
            a.Activa = false;
            a.ResueltaAt = DateTimeOffset.UtcNow;
            cambio = true;
        }
        if (cambio) await _db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// G-01 (spec 2.9, secciones 11 y 15): alertas automaticas de plazo. Recorre los expedientes activos
    /// (no terminales, no archivados, sin tutela) de todos los tenants; al cruzar el 80% del plazo legal en
    /// dias habiles avisa (Advertencia) y al vencer avisa (Critica). Idempotente por expediente+umbral via
    /// `AlertaPlazoNotificada`. Notifica por TODOS los canales (email/WhatsApp/InApp) al responsable si esta
    /// asignado, si no a los administradores del tenant; crea una alerta de dashboard y deja traza en el
    /// historial del expediente.
    /// </summary>
    public async Task<int> AlertarPlazosAsync(CancellationToken ct)
    {
        // Antes de alertar, corrige los vencimientos calculados sin festivos (una sola vez por expediente).
        await RecalcularPlazosConFestivosAsync(ct);
        var hoy = Propia.Application.Porteria.PorteriaFechas.HoyColombia();
        // Sin contexto de request: se itera tenant por tenant (tabla global) y se hace SetTenant para que
        // RLS + el query filter dejen ver los expedientes de cada copropiedad (mismo patron que ContratosVencimientoJob).
        var tenantIds = await _db.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);
        int alertas = 0;

        try
        {
            foreach (var tid in tenantIds)
            {
                try
                {
                    _tenant.SetTenant(tid);
                    await _db.Database.CloseConnectionAsync(); // el interceptor aplica app.tenant_id al reabrir

                    var activos = await _db.PqrsdExpedientes
                        .Where(e => !e.Archivado && !e.TutelaActiva
                                    && (e.Estado == EstadoPqrsd.Recibida || e.Estado == EstadoPqrsd.EnGestion))   // respondida = plazo cumplido
                        .ToListAsync(ct);
                    await ResolverAlertasViejasAsync(hoy, ct);
                    if (activos.Count == 0) continue;

                    List<Guid>? admins = null;
                    bool cambios = false;
                    var eventos = new List<(Guid persona, string asunto, string cuerpo, Guid exp, PrioridadNotificacion prio)>();

                    foreach (var e in activos)
                    {
                        int? umbral = null;
                        if (hoy > e.FechaVencimiento) umbral = 100;
                        else
                        {
                            var desde = e.FechaRecibido ?? Propia.Application.Porteria.PorteriaFechas.DiaColombia(e.CreatedAt);
                            var total = await _calendario.ContarDiasHabilesAsync(desde, e.FechaVencimiento, ct);
                            var consumidos = await _calendario.ContarDiasHabilesAsync(desde, hoy, ct);
                            var pct = total <= 0 ? 1.0 : (double)consumidos / total;
                            if (pct >= 0.8) umbral = 80;
                        }

                        if (umbral is null)
                        {
                            if (e.AlertaPlazoNotificada != null) { e.AlertaPlazoNotificada = null; cambios = true; }
                            continue;
                        }

                        var ya = e.AlertaPlazoNotificada;
                        var debe = ya is null || (umbral == 100 && ya != 100);  // escala de 80 a 100 avisa de nuevo
                        if (!debe) continue;

                        var critica = umbral == 100;
                        var titulo = critica ? $"PQRSD vencida: {e.NumeroRadicado}" : $"PQRSD por vencer: {e.NumeroRadicado}";
                        var cuerpo = critica
                            ? $"El plazo legal de la PQRSD {e.NumeroRadicado} se venci\u00f3 el {PqrsdService.FechaTexto(e.FechaVencimiento)}. Resp\u00f3ndela cuanto antes."
                            : $"La PQRSD {e.NumeroRadicado} ya gast\u00f3 el 80% de su plazo. Vence el {PqrsdService.FechaTexto(e.FechaVencimiento)}.";

                        // La nueva reemplaza a la anterior del mismo caso (no dejar "por vencer" y "vencida" a la vez).
                        foreach (var vieja in await _db.AlertasCopropiedad
                            .Where(a => a.Activa && a.EntidadId == e.Id && a.Tipo == TipoAlertaDashboard.PqrsdSinAtender).ToListAsync(ct))
                        { vieja.Activa = false; vieja.ResueltaAt = DateTimeOffset.UtcNow; }

                        _db.AlertasCopropiedad.Add(new AlertaCopropiedad
                        {
                            Tipo = TipoAlertaDashboard.PqrsdSinAtender,
                            Severidad = critica ? SeveridadAlerta.Critica : SeveridadAlerta.Advertencia,
                            Titulo = titulo,
                            Descripcion = cuerpo,
                            UrlAccion = $"/pqrs?abrir={e.Id}",
                            ModuloOrigenCodigo = "2.9",
                            EntidadId = e.Id,
                            Activa = true
                        });

                        // Responsable si esta asignado; si no, administradores del tenant (se cargan una sola vez).
                        var destinos = new List<Guid>();
                        if (e.AsignadoPersonaId is Guid asg && asg != Guid.Empty) destinos.Add(asg);
                        else
                        {
                            admins ??= await _db.UsuariosTenant.AsNoTracking()
                                .Where(u => u.Estado == EstadoUsuarioTenant.Activo && u.Rol == "Administrador")
                                .Select(u => u.PersonaId).Distinct().ToListAsync(ct);
                            destinos.AddRange(admins);
                        }
                        var prio = critica ? PrioridadNotificacion.Critica : PrioridadNotificacion.Alta;
                        foreach (var pid in destinos.Distinct()) eventos.Add((pid, titulo, cuerpo, e.Id, prio));

                        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
                        {
                            ExpedienteId = e.Id,
                            EstadoAnterior = null,
                            EstadoNuevo = e.Estado,
                            ActorUsuarioId = Guid.Empty,
                            Origen = OrigenCambioEstado.Sistema,
                            Nota = critica ? "Alerta: el plazo legal se venci\u00f3" : "Alerta: ya pas\u00f3 el 80% del plazo"
                        });

                        e.AlertaPlazoNotificada = umbral;
                        alertas++; cambios = true;
                    }

                    if (cambios) await _db.SaveChangesAsync(ct);
                    foreach (var ev in eventos)
                    {
                        try { await _noti.EnviarEventoUsuarioAsync(ev.persona, ev.asunto, ev.cuerpo, "2.9", ev.exp, tid, ev.prio, ct); }
                        catch (Exception ex) { _log.LogWarning(ex, "Alerta de plazo PQRSD: notificacion fallida para persona {Persona}", ev.persona); }
                    }
                }
                catch (Exception ex)
                {
                    _db.ChangeTracker.Clear();   // N-2: no arrastrar entidades marcadas al siguiente tenant
                    _log.LogWarning(ex, "Alerta de plazo PQRSD: fallo en tenant {Tenant}", tid);
                }
            }
        }
        finally
        {
            // N-1: reset del tenant + cierre de conexion para no contaminar el siguiente job del mismo tick.
            _tenant.Clear();
            await _db.Database.CloseConnectionAsync();
        }

        if (alertas > 0) _log.LogInformation("PQRSD alertas de plazo: {Alertas} emitida(s)", alertas);
        return alertas;
    }
}
