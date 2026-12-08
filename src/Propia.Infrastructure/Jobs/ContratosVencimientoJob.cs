using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Common;
using Propia.Application.Notificaciones;
using Propia.Application.Tareas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.MiCopropiedad;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Seguros;

namespace Propia.Infrastructure.Jobs;

/// <summary>
/// Job de vencimiento de contratos. CONTRATOS (RN-15, decision de Alex 2026-12-03): avisa cuando faltan
/// los "Dias de anticipacion" del contrato (o menos) y otra vez al vencer; un contrato Cancelado o con el
/// aviso apagado (0 dias) solo avisa al vencer / nunca. Cada aviso sale una sola vez
/// (AlertaVencimientoPctNotificado: 1 = anticipado, 2 = vencido; 10/20 heredados = anticipado ya enviado);
/// al prorrogar o cambiar los dias se reinicia. POLIZAS: siguen por % de dias totales (20% amarillo, 10%
/// rojo). Corre sin contexto de request, por lo que itera los tenants (tabla global) y hace SetTenant
/// para respetar RLS/query filter.
///
/// Ademas, al entrar un contrato o poliza en "por vencer", emite UNA tarea de seguimiento al tablero
/// General (Origen = Contratos / Seguros; el modulo emisor fija el codigo y es inmutable). Es
/// idempotente: no crea otra si ya existe una tarea no eliminada para esa entidad y ese origen, asi
/// que el job (2 veces al dia) no genera duplicados.
/// </summary>
public class ContratosVencimientoJob : IBackgroundJob
{
    public string Nombre => "ContratosVencimiento";
    // Marcas de AlertaVencimientoPctNotificado para CONTRATOS (las polizas siguen con 20/10).
    public const int AvisoAnticipado = 1;
    public const int AvisoVencido = 2;
    public int FrecuenciaMinutos => 60 * 12; // 2 veces al dia

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ITareasService _tareas;
    private readonly ILogger<ContratosVencimientoJob> _log;
    private readonly INotificacionDispatcher _noti;
    // Codigo de modulo de las notificaciones de contratos (la campana lo enlaza a /contratos#contrato-{id}).
    public const string ModuloNotificacionContrato = "2.3.CTR";
    // Igual para polizas (la campana lo enlaza a /seguros#poliza-{id}).
    public const string ModuloNotificacionPoliza = "2.3.SEG";
    // Marca de AlertaVencimientoPctNotificado de una POLIZA ya avisada como vencida (20 y 10 = por vencer y critico).
    public const int PolizaAvisoVencida = 1;
    // Orden de los niveles de aviso de una poliza: nada < 20 (amarillo) < 10 (rojo) < vencida.
    private static int RangoAvisoPoliza(int? marca) => marca switch { null => 0, 20 => 1, 10 => 2, PolizaAvisoVencida => 3, _ => 0 };
    public ContratosVencimientoJob(PropiaDbContext db, ITenantContext tenant, ITareasService tareas, ILogger<ContratosVencimientoJob> log,
        INotificacionDispatcher noti)
    {
        _db = db;
        _tenant = tenant;
        _tareas = tareas;
        _log = log;
        _noti = noti;
    }

    public async Task<object?> EjecutarAsync(CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var tenantIds = await _db.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);

        int alertas = 0, tareas = 0, tenantsConTrabajo = 0, errores = 0;

        foreach (var tid in tenantIds)
        {
            try
            {
                _tenant.SetTenant(tid);
                await _db.Database.CloseConnectionAsync(); // el interceptor aplica app.tenant_id al reabrir

                // Tareas de seguimiento a emitir al tablero General tras guardar las alertas (una lista
                // por tenant): (codigo de origen inmutable, id de la entidad, titulo, descripcion, vence, critico).
                var emisiones = new List<(string origen, Guid entidadId, string titulo, string desc, DateOnly? vence, bool critico)>();
                // Avisos de contratos y polizas para la campana (T.2, RN-15): a los administradores, despues de guardar.
                var avisos = new List<(string modulo, Guid entidadId, string titulo, string cuerpo, bool critico)>();

                var contratos = await _db.ContratosServicio.Where(c => c.FechaFin != null).ToListAsync(ct);
                var polizas = await _db.Polizas.Where(p => p.FechaFin != null).ToListAsync(ct);
                if (contratos.Count == 0 && polizas.Count == 0) continue;

                bool cambios = false;
                foreach (var c in contratos)
                {
                    if (!MiCopropiedadService.ContratoEnAviso(c.Estado, c.FechaFin, c.DiasAnticipacionAlerta, hoy))
                    {
                        if (c.AlertaVencimientoPctNotificado != null) { c.AlertaVencimientoPctNotificado = null; cambios = true; }
                        continue;
                    }

                    var dias = c.FechaFin!.Value.DayNumber - hoy.DayNumber;
                    var nivel = dias < 0 ? AvisoVencido : AvisoAnticipado;
                    var ya = c.AlertaVencimientoPctNotificado;
                    var yaNivel = ya is null ? 0 : ya == AvisoVencido ? AvisoVencido : AvisoAnticipado;
                    if (yaNivel >= nivel) continue;
                    // Marca heredada (10/20, regla vieja por %) en un contrato que ya vencio antes de hoy: la regla
                    // vieja ya lo habia avisado en rojo. Se marca como vencido SIN alerta ni tarea, para que al
                    // desplegar no salga de golpe un "Contrato vencido" por cada contrato viejo.
                    if (ya is 10 or 20 && dias < -1)
                    {
                        c.AlertaVencimientoPctNotificado = AvisoVencido;
                        cambios = true;
                        continue;
                    }
                    var critico = dias <= 10;

                    _db.AlertasCopropiedad.Add(new AlertaCopropiedad
                    {
                        Tipo = TipoAlertaDashboard.ContratoPorVencer,
                        Severidad = critico ? SeveridadAlerta.Critica : SeveridadAlerta.Advertencia,
                        Titulo = dias < 0 ? "Contrato vencido" : $"Contrato por vencer ({dias} d\u00edas)",
                        Descripcion = dias < 0
                            ? $"El contrato con '{c.Proveedor}' est\u00e1 vencido."
                            : $"Faltan {dias} d\u00edas para finalizar el contrato con '{c.Proveedor}'.",
                        UrlAccion = $"/contratos#contrato-{c.Id}",
                        ModuloOrigenCodigo = "2.3",
                        EntidadId = c.Id,
                        Activa = true
                    });
                    c.AlertaVencimientoPctNotificado = nivel;
                    alertas++;
                    cambios = true;

                    // Tarea de seguimiento al General (Origen = Contratos). El dedupe posterior evita duplicados.
                    emisiones.Add((OrigenModulo.Contrato, c.Id,
                        dias < 0 ? $"Contrato vencido: {c.Proveedor}" : $"Contrato por vencer: {c.Proveedor}",
                        dias < 0
                            ? $"El contrato con '{c.Proveedor}' est\u00e1 vencido. Revisar renovaci\u00f3n o cierre."
                            : $"Faltan {dias} d\u00edas para finalizar el contrato con '{c.Proveedor}'. Gestionar renovaci\u00f3n.",
                        c.FechaFin, critico));
                    avisos.Add((ModuloNotificacionContrato, c.Id,
                        dias < 0 ? $"Contrato vencido: {c.Proveedor}" : $"Contrato por vencer: {c.Proveedor}",
                        dias < 0
                            ? $"El contrato con '{c.Proveedor}' venci\u00f3 el {c.FechaFin:dd MMM yyyy}. Revisa la renovaci\u00f3n o el cierre."
                            : $"Faltan {dias} d\u00edas para que termine el contrato con '{c.Proveedor}' ({c.FechaFin:dd MMM yyyy}).",
                        critico));
                }

                // ----- Polizas (Ola 4c): mismo semaforo y alertas de vencimiento -----
                // Niveles de aviso: 20 (amarillo), 10 (rojo, critico) y PolizaAvisoVencida (ya vencio). Cada
                // nivel avisa una sola vez (panel + campana; la tarea del General es una por poliza).
                foreach (var p in polizas)
                {
                    // K-07: el semaforo de una poliza lo define SegurosService y nadie mas. Aqui se
                    // pasaba (FechaInicio ?? FechaFin) -> total 0 dias -> rojo critico, mientras la
                    // pagina /seguros la pintaba verde.
                    var sem = SegurosService.SemaforoPoliza(p.FechaInicio, p.FechaFin, hoy);
                    if (sem is SemaforoContrato.Verde or SemaforoContrato.Ninguno)
                    {
                        if (p.AlertaVencimientoPctNotificado != null) { p.AlertaVencimientoPctNotificado = null; cambios = true; }
                        continue;
                    }
                    var dias = p.FechaFin!.Value.DayNumber - hoy.DayNumber;
                    var nivel = dias < 0 ? PolizaAvisoVencida : sem == SemaforoContrato.Rojo ? 10 : 20;
                    var ya = p.AlertaVencimientoPctNotificado;
                    if (RangoAvisoPoliza(ya) >= RangoAvisoPoliza(nivel)) continue;
                    // Poliza que vencio hace mas de un dia y ya tuvo su aviso por vencer (regla anterior, sin aviso
                    // de vencida): se marca vencida SIN alerta, para que al desplegar no salga de golpe un
                    // "Poliza vencida" por cada poliza vieja.
                    if (nivel == PolizaAvisoVencida && ya is 10 or 20 && dias < -1)
                    {
                        p.AlertaVencimientoPctNotificado = PolizaAvisoVencida;
                        cambios = true;
                        continue;
                    }
                    var critico = nivel != 20;
                    var nombre = string.IsNullOrWhiteSpace(p.NumeroPoliza) ? p.Aseguradora : $"{p.Aseguradora} ({p.NumeroPoliza})";
                    _db.AlertasCopropiedad.Add(new AlertaCopropiedad
                    {
                        Tipo = TipoAlertaDashboard.ContratoPorVencer,
                        Severidad = critico ? SeveridadAlerta.Critica : SeveridadAlerta.Advertencia,
                        Titulo = dias < 0 ? "P\u00f3liza vencida" : $"P\u00f3liza por vencer ({dias} d\u00edas)",
                        Descripcion = dias < 0
                            ? $"La p\u00f3liza de '{nombre}' est\u00e1 vencida."
                            : $"Faltan {dias} d\u00edas para el vencimiento de la p\u00f3liza de '{nombre}'.",
                        UrlAccion = $"/seguros#poliza-{p.Id}",
                        ModuloOrigenCodigo = "2.3",
                        EntidadId = p.Id,
                        Activa = true
                    });
                    p.AlertaVencimientoPctNotificado = nivel;
                    alertas++; cambios = true;

                    // Tarea de seguimiento al General (Origen = Seguros).
                    emisiones.Add((OrigenModulo.Seguro, p.Id,
                        dias < 0 ? $"P\u00f3liza vencida: {p.Aseguradora}" : $"P\u00f3liza por vencer: {p.Aseguradora}",
                        dias < 0
                            ? $"La p\u00f3liza de '{nombre}' est\u00e1 vencida. Revisar renovaci\u00f3n."
                            : $"Faltan {dias} d\u00edas para el vencimiento de la p\u00f3liza de '{nombre}'. Gestionar renovaci\u00f3n.",
                        p.FechaFin, critico));
                    // Campana a los administradores (decision de Alex 2026-12-08: igual que contratos).
                    avisos.Add((ModuloNotificacionPoliza, p.Id,
                        dias < 0 ? $"P\u00f3liza vencida: {p.Aseguradora}" : $"P\u00f3liza por vencer: {p.Aseguradora}",
                        dias < 0
                            ? $"La p\u00f3liza de '{nombre}' venci\u00f3 el {p.FechaFin:dd MMM yyyy}. Revisa la renovaci\u00f3n."
                            : $"Faltan {dias} d\u00edas para que venza la p\u00f3liza de '{nombre}' ({p.FechaFin:dd MMM yyyy}).",
                        critico));
                }

                if (cambios) { await _db.SaveChangesAsync(ct); tenantsConTrabajo++; }

                // Emision de tareas al tablero General (despues de guardar las alertas para no mezclar
                // el tracking de este ciclo con la transaccion propia de CrearTareaAsync). Idempotente:
                // solo si no hay ya una tarea no eliminada para esa entidad y ese origen.
                foreach (var e in emisiones)
                {
                    var existe = await _db.Tareas.AsNoTracking().AnyAsync(
                        t => t.ModuloOrigenCodigo == e.origen && t.ModuloOrigenEntidadId == e.entidadId && !t.Eliminada, ct);
                    if (existe) continue;

                    await _tareas.CrearTareaAsync(new CrearTareaRequest(
                        Titulo: e.titulo,
                        Descripcion: e.desc,
                        Prioridad: e.critico ? PrioridadTarea.Alta : PrioridadTarea.Normal,
                        EstadoId: null,
                        AsignadoPersonaId: null,
                        FechaInicio: null,
                        FechaVencimiento: e.vence,
                        PadreId: null,
                        EtiquetaIds: null,
                        ModuloOrigenCodigo: e.origen,
                        ModuloOrigenEntidadId: e.entidadId), ct);
                    tareas++;
                }

                // Campana (InApp) a los administradores activos de la copropiedad; solo InApp (decision de Alex
                // 2026-12-03: sin correo). El enlace "Ver" abre la ficha del contrato.
                if (avisos.Count > 0)
                {
                    var admins = await _db.UsuariosTenant.AsNoTracking()
                        .Where(u => u.Estado == EstadoUsuarioTenant.Activo && u.Rol == "Administrador")
                        .Select(u => u.PersonaId).Distinct().ToListAsync(ct);
                    foreach (var a in avisos)
                        foreach (var pid in admins.Where(x => x != Guid.Empty))
                        {
                            try
                            {
                                await _noti.EnviarAsync(new EnviarNotificacionRequest(
                                    Canal: CanalNotificacion.InApp, Cuerpo: a.cuerpo, TenantId: tid,
                                    PersonaDestinatariaId: pid, Asunto: a.titulo,
                                    Prioridad: a.critico ? PrioridadNotificacion.Alta : PrioridadNotificacion.Normal,
                                    ModuloOrigenCodigo: a.modulo, EntidadOrigenId: a.entidadId), ct);
                            }
                            catch (Exception ex) { _log.LogWarning(ex, "Aviso de contrato: notificacion fallida para persona {Persona}", pid); }
                        }
                }
            }
            catch (Exception ex)
            {
                // K-12: antes este catch se comia el error en silencio; un tenant que fallaba no dejaba
                // rastro. No se corta el resto de tenants, pero queda en el log.
                errores++;
                _log.LogError(ex, "ContratosVencimiento fallo en el tenant {TenantId}", tid);
            }
        }

        return new { alertas, tareas, tenantsConTrabajo, errores, tenants = tenantIds.Count };
    }
}
