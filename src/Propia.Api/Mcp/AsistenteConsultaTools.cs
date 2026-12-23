using System.ComponentModel;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Application.Asambleas;
using Propia.Application.Common;
using Propia.Application.Pqrsd;
using Propia.Domain.Enums;
using Propia.Application.UsuariosAccesos;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Mcp;

/// <summary>
/// Consultas de SOLO LECTURA para el asistente Paty y los agentes de conversacion (2026-12-21):
/// - listar_tareas: tareas pendientes vencidas / de hoy / de la semana / abiertas, por responsable ("yo") o tablero.
/// - pqrsd_por_vencer: PQRSD sin responder vencidas o que vencen en N dias habiles.
/// - mantenimientos_proximos: programaciones, visitas abiertas, ordenes de trabajo y planes preventivos.
/// - polizas_por_vencer: polizas que vencen en N dias (o vencieron hace poco) y siniestros abiertos.
/// - reservas_proximas: reservas de zonas comunes de los proximos dias y las pendientes de aprobar.
/// - proxima_asamblea: la proxima asamblea (ordinaria o extraordinaria), citacion, quorum requerido y poderes.
///
/// El tenant/RLS lo fija el TenantMiddleware; todas las consultas pasan por el filtro de tenant del DbContext.
/// "Hoy" es la fecha de Colombia (UTC-5, sin horario de verano).
/// </summary>
[McpServerToolType]
public sealed class AsistenteConsultaTools
{
    private const int MaxItems = 30;

    /// <summary>Fecha de hoy en Colombia (UTC-5 fijo).</summary>
    public static DateOnly HoyColombia() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5));

    // ------------------------------------------------------------------ tareas

    [McpServerTool(Name = "listar_tareas")]
    [Description("Lista las tareas PENDIENTES (no cerradas, no eliminadas, fuera de columnas terminales). Filtro: 'vencidas' (fecha de vencimiento ya paso), 'hoy' (vencen hoy), 'semana' (vencen de hoy a 7 dias) o 'abiertas' (todas las pendientes). Opcional: responsable ('yo' = el usuario que pregunta, o parte del nombre de una persona; cuenta asignado y colaboradores) y tablero (parte del nombre). Devuelve el total y hasta 30 tareas ordenadas por fecha. Usala para 'que tengo pendiente?', 'que esta vencido?', 'que vence esta semana?'.")]
    public static async Task<ConsultaResultado<TareaPendienteItem>> ListarTareas(
        PropiaDbContext db, ITenantContext tenant, IHttpContextAccessor http,
        [Description("vencidas | hoy | semana | abiertas. Por defecto abiertas.")] string? filtro = null,
        [Description("Opcional: 'yo' para las del usuario que pregunta, o parte del nombre de la persona responsable.")] string? responsable = null,
        [Description("Opcional: parte del nombre del tablero.")] string? tablero = null,
        CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return ConsultaResultado<TareaPendienteItem>.Error("No hay copropiedad activa en el contexto.");
        var hoy = HoyColombia();
        var f = Normalizar(filtro);
        if (f.Length == 0) f = "abiertas";
        if (f is not ("vencidas" or "hoy" or "semana" or "abiertas"))
            return ConsultaResultado<TareaPendienteItem>.Error("Filtro no valido. Usa vencidas, hoy, semana o abiertas.");

        var q = db.Tareas.AsNoTracking().Where(t => !t.Eliminada && !t.Cerrada && (t.Estado == null || !t.Estado.EsTerminal));
        var filtros = new List<string>();

        // Responsable: asignado principal o colaborador.
        var resp = (responsable ?? "").Trim();
        if (resp.Length > 0)
        {
            List<Guid> personas;
            if (EsYo(resp))
            {
                var yo = await PersonaIdActualAsync(db, http, ct);
                if (yo is null) return ConsultaResultado<TareaPendienteItem>.Error("No pude identificar al usuario que pregunta.");
                personas = new List<Guid> { yo.Value };
                filtros.Add("del usuario que pregunta");
            }
            else
            {
                var r = resp.ToLower();
                personas = await db.Tareas.AsNoTracking().Where(t => t.AsignadoPersonaId != null && t.AsignadoPersona != null
                        && ((t.AsignadoPersona.Nombres ?? "") + " " + (t.AsignadoPersona.Apellidos ?? "")).ToLower().Contains(r))
                    .Select(t => t.AsignadoPersonaId!.Value).Distinct().ToListAsync(ct);
                var colab = await db.TareaColaboradores.AsNoTracking().Join(db.Personas, c => c.PersonaId, p => p.Id, (c, p) => new { c.PersonaId, p.Nombres, p.Apellidos })
                    .Where(x => ((x.Nombres ?? "") + " " + (x.Apellidos ?? "")).ToLower().Contains(r))
                    .Select(x => x.PersonaId).Distinct().ToListAsync(ct);
                personas = personas.Concat(colab).Distinct().ToList();
                if (personas.Count == 0) return ConsultaResultado<TareaPendienteItem>.Ok($"No encontre tareas con un responsable que se llame '{resp}'.", 0, new());
                filtros.Add($"de '{resp}'");
            }
            var conColab = db.TareaColaboradores.Where(c => personas.Contains(c.PersonaId)).Select(c => c.TareaId);
            q = q.Where(t => (t.AsignadoPersonaId != null && personas.Contains(t.AsignadoPersonaId.Value)) || conColab.Contains(t.Id));
        }

        // Tablero por nombre.
        var tab = (tablero ?? "").Trim();
        Dictionary<Guid, string> tableros = await db.Tableros.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Nombre, ct);
        if (tab.Length > 0)
        {
            var ids = tableros.Where(kv => kv.Value.Contains(tab, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
            if (ids.Count == 0) return ConsultaResultado<TareaPendienteItem>.Ok($"No hay un tablero que se llame '{tab}'.", 0, new());
            q = q.Where(t => t.TableroId != null && ids.Contains(t.TableroId.Value));
            filtros.Add($"del tablero '{tab}'");
        }

        var semana = hoy.AddDays(7);
        q = f switch
        {
            "vencidas" => q.Where(t => t.FechaVencimiento != null && t.FechaVencimiento < hoy),
            "hoy" => q.Where(t => t.FechaVencimiento == hoy),
            "semana" => q.Where(t => t.FechaVencimiento != null && t.FechaVencimiento >= hoy && t.FechaVencimiento <= semana),
            _ => q,
        };

        var total = await q.CountAsync(ct);
        var filas = await q.OrderBy(t => t.FechaVencimiento == null).ThenBy(t => t.FechaVencimiento)
            .ThenBy(t => t.PrioridadOpcion == null ? int.MaxValue : t.PrioridadOpcion.Orden).ThenBy(t => t.NumeroTarea)
            .Take(MaxItems)
            .Select(t => new
            {
                t.NumeroTarea,
                t.Titulo,
                t.TableroId,
                Estado = t.Estado != null ? t.Estado.Nombre : null,
                Prioridad = t.PrioridadOpcion != null ? t.PrioridadOpcion.Nombre : null,
                Responsable = t.AsignadoPersona != null ? ((t.AsignadoPersona.Nombres ?? "") + " " + (t.AsignadoPersona.Apellidos ?? "")) : null,
                t.FechaVencimiento,
            })
            .ToListAsync(ct);

        var items = filas.Select(t => new TareaPendienteItem(
            t.NumeroTarea, t.Titulo, t.TableroId is { } tid && tableros.TryGetValue(tid, out var tn) ? tn : null,
            t.Estado, t.Prioridad, string.IsNullOrWhiteSpace(t.Responsable) ? null : t.Responsable.Trim(),
            t.FechaVencimiento?.ToString("yyyy-MM-dd"), t.FechaVencimiento is { } fv ? fv.DayNumber - hoy.DayNumber : null)).ToList();

        var que = f switch
        {
            "vencidas" => "tareas vencidas",
            "hoy" => "tareas que vencen hoy",
            "semana" => "tareas que vencen en los proximos 7 dias",
            _ => "tareas pendientes",
        };
        var donde = filtros.Count > 0 ? " " + string.Join(" y ", filtros) : "";
        var msg = total == 0 ? $"No hay {que}{donde} (hoy es {hoy:yyyy-MM-dd})."
            : $"Hay {total} {que}{donde} (hoy es {hoy:yyyy-MM-dd})." + (total > MaxItems ? $" Muestro las primeras {MaxItems}." : "");
        return ConsultaResultado<TareaPendienteItem>.Ok(msg, total, items);
    }

    // ------------------------------------------------------------------ pqrsd

    [McpServerTool(Name = "pqrsd_por_vencer")]
    [Description("Lista las PQRSD SIN RESPONDER (recibidas o en gestion, no archivadas) que ya vencieron o vencen dentro de N dias HABILES (por defecto 5). Cada una trae radicado, tipo, resumen, estado, fecha limite, dias habiles que faltan (negativo = vencida), responsable y si tiene tutela. Usala para 'que PQRSD vencen pronto?'.")]
    public static async Task<ConsultaResultado<PqrsdPorVencerItem>> PqrsdPorVencer(
        IPqrsdService pqrsd, ITenantContext tenant, PropiaDbContext db, IRolesService roles, IHttpContextAccessor http,
        [Description("Dias habiles hacia adelante (1 a 60). Por defecto 5.")] int dias = 5,
        CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return ConsultaResultado<PqrsdPorVencerItem>.Error("No hay copropiedad activa en el contexto.");
        if (!await PermisoMcp.EquipoVePqrsdAsync(http, roles, db, ct))
            return ConsultaResultado<PqrsdPorVencerItem>.Error("Tu rol no tiene permiso para ver las PQRSD. P\u00eddelo al administrador.");
        dias = Math.Clamp(dias, 1, 60);
        var bandeja = await pqrsd.GetBandejaAsync(null, null, null, null, false, ct);
        var lista = bandeja.Items
            .Where(x => (x.Estado is EstadoPqrsd.Recibida or EstadoPqrsd.EnGestion) && x.DiasHastaVencimiento <= dias)
            .OrderBy(x => x.DiasHastaVencimiento).ThenBy(x => x.NumeroRadicado)
            .ToList();
        var vencidas = lista.Count(x => x.DiasHastaVencimiento < 0);
        var items = lista.Take(MaxItems).Select(x => new PqrsdPorVencerItem(
            x.NumeroRadicado, x.TipoNombre ?? x.Tipo.ToString(), x.CategoriaNombre, x.DescripcionResumen,
            x.Estado == EstadoPqrsd.Recibida ? "Recibida" : "En gesti\u00f3n",
            x.FechaVencimiento.ToString("yyyy-MM-dd"), x.DiasHastaVencimiento, x.AsignadoNombre, x.UnidadNumero, x.TutelaActiva)).ToList();
        var msg = lista.Count == 0
            ? $"No hay PQRSD sin responder vencidas ni que venzan en los proximos {dias} dias habiles."
            : $"Hay {lista.Count} PQRSD sin responder: {vencidas} vencidas y {lista.Count - vencidas} que vencen en {dias} dias habiles o menos."
              + (lista.Count > MaxItems ? $" Muestro las primeras {MaxItems}." : "");
        return ConsultaResultado<PqrsdPorVencerItem>.Ok(msg, lista.Count, items);
    }

    // ------------------------------------------------------------------ mantenimiento

    [McpServerTool(Name = "mantenimientos_proximos")]
    [Description("Lista el mantenimiento pendiente de los proximos N dias calendario (por defecto 15), incluidos los atrasados: programaciones activas (proxima ejecucion), visitas abiertas generadas por ellas, ordenes de trabajo abiertas y planes preventivos activos. Cada fila trae tipo, titulo, equipo o zona, fecha y dias que faltan (negativo = atrasado). Usala para 'que mantenimientos vienen?'.")]
    public static async Task<ConsultaResultado<MantenimientoProximoItem>> MantenimientosProximos(
        PropiaDbContext db, ITenantContext tenant,
        [Description("Dias calendario hacia adelante (1 a 120). Por defecto 15.")] int dias = 15,
        CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return ConsultaResultado<MantenimientoProximoItem>.Error("No hay copropiedad activa en el contexto.");
        dias = Math.Clamp(dias, 1, 120);
        var hoy = HoyColombia();
        var limite = hoy.AddDays(dias);

        var equipos = await db.EquiposActivos.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Nombre, ct);
        var zonas = await db.ZonasComunes.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Nombre, ct);
        string? Activo(string? modulo, Guid? id) => id is not { } g ? null
            : modulo == "equipo" ? equipos.GetValueOrDefault(g) : modulo == "zona" ? zonas.GetValueOrDefault(g) : null;
        string? ActivoMant(TipoActivoMantenimiento tipo, Guid id)
            => tipo == TipoActivoMantenimiento.Equipo ? equipos.GetValueOrDefault(id) : zonas.GetValueOrDefault(id);

        var filas = new List<MantenimientoProximoItem>();

        var programaciones = await db.ProgramacionTareas.AsNoTracking()
            .Where(p => p.Activa && p.FechaProximaEjecucion <= limite && (p.FechaFin == null || p.FechaFin >= p.FechaProximaEjecucion))
            .Select(p => new { p.Id, p.Titulo, p.ModuloOrigenCodigo, p.EntidadOrigenId, p.FechaProximaEjecucion, p.ProveedorNombre })
            .ToListAsync(ct);
        filas.AddRange(programaciones.Select(p => new MantenimientoProximoItem(
            "Programaci\u00f3n", p.Titulo, Activo(p.ModuloOrigenCodigo, p.EntidadOrigenId), p.FechaProximaEjecucion.ToString("yyyy-MM-dd"),
            p.FechaProximaEjecucion.DayNumber - hoy.DayNumber, "Pr\u00f3xima ejecuci\u00f3n", null, p.ProveedorNombre)));

        var progOrigen = await db.ProgramacionTareas.AsNoTracking()
            .Select(p => new { p.Id, p.ModuloOrigenCodigo, p.EntidadOrigenId }).ToDictionaryAsync(p => p.Id, ct);
        var visitas = await db.Tareas.AsNoTracking()
            .Where(t => t.ProgramacionTareaId != null && !t.Eliminada && !t.Cerrada && (t.Estado == null || !t.Estado.EsTerminal)
                && t.FechaVencimiento != null && t.FechaVencimiento <= limite)
            .Select(t => new { t.NumeroTarea, t.Titulo, t.ProgramacionTareaId, t.FechaVencimiento, Estado = t.Estado != null ? t.Estado.Nombre : null })
            .ToListAsync(ct);
        filas.AddRange(visitas.Select(v =>
        {
            var o = v.ProgramacionTareaId is { } pid && progOrigen.TryGetValue(pid, out var po) ? po : null;
            return new MantenimientoProximoItem("Visita", v.Titulo, Activo(o?.ModuloOrigenCodigo, o?.EntidadOrigenId),
                v.FechaVencimiento!.Value.ToString("yyyy-MM-dd"), v.FechaVencimiento.Value.DayNumber - hoy.DayNumber, v.Estado, v.NumeroTarea, null);
        }));

        var ordenes = await db.MantenimientoIntervenciones.AsNoTracking()
            .Where(i => i.Estado != EstadoIntervencion.Completada && i.Estado != EstadoIntervencion.Cancelada
                && i.FechaProgramada != null && i.FechaProgramada <= limite)
            .Select(i => new { i.Codigo, i.Titulo, i.ActivoTipo, i.ActivoId, i.FechaProgramada, i.Estado })
            .ToListAsync(ct);
        filas.AddRange(ordenes.Select(i => new MantenimientoProximoItem(
            "Orden de trabajo", i.Titulo, ActivoMant(i.ActivoTipo, i.ActivoId), i.FechaProgramada!.Value.ToString("yyyy-MM-dd"),
            i.FechaProgramada.Value.DayNumber - hoy.DayNumber, EstadoOrden(i.Estado), i.Codigo, null)));

        var planes = await db.MantenimientoPlanes.AsNoTracking()
            .Where(p => p.Activo && p.ProximaEjecucion <= limite)
            .Select(p => new { p.Nombre, p.ActivoTipo, p.ActivoId, p.ProximaEjecucion })
            .ToListAsync(ct);
        filas.AddRange(planes.Select(p => new MantenimientoProximoItem(
            "Plan preventivo", p.Nombre, ActivoMant(p.ActivoTipo, p.ActivoId), p.ProximaEjecucion.ToString("yyyy-MM-dd"),
            p.ProximaEjecucion.DayNumber - hoy.DayNumber, "Pr\u00f3xima ejecuci\u00f3n", null, null)));

        var orden = filas.OrderBy(x => x.Dias).ThenBy(x => x.Titulo).ToList();
        var atrasados = orden.Count(x => x.Dias < 0);
        var msg = orden.Count == 0
            ? $"No hay mantenimientos pendientes ni programados en los proximos {dias} dias."
            : $"Hay {orden.Count} mantenimientos en los proximos {dias} dias ({atrasados} atrasados)."
              + (orden.Count > MaxItems ? $" Muestro los primeros {MaxItems}." : "");
        return ConsultaResultado<MantenimientoProximoItem>.Ok(msg, orden.Count, orden.Take(MaxItems).ToList());
    }

    // ------------------------------------------------------------------ seguros

    [McpServerTool(Name = "polizas_por_vencer")]
    [Description("Lista las polizas de seguros que vencen en los proximos N dias (por defecto 60) o que vencieron en los ultimos 90 dias, y los siniestros que siguen abiertos. Pasa todas=true para la lista COMPLETA de polizas ('que polizas tenemos?'), sin importar cuando vencen o vencieron.")]
    public static async Task<PolizasPorVencerResultado> PolizasPorVencer(
        PropiaDbContext db, ITenantContext tenant,
        [Description("Dias calendario hacia adelante (1 a 365). Por defecto 60.")] int dias = 60,
        [Description("true = todas las polizas registradas, tambien las vencidas hace tiempo y las que no tienen fecha.")] bool todas = false,
        CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return new PolizasPorVencerResultado(false, "No hay copropiedad activa en el contexto.", new(), new());
        dias = Math.Clamp(dias, 1, 365);
        var hoy = HoyColombia();
        var limite = hoy.AddDays(dias);
        var desde = hoy.AddDays(-90);

        var polizas = await db.Polizas.AsNoTracking()
            .Where(p => todas || (p.FechaFin != null && p.FechaFin <= limite && p.FechaFin >= desde))
            .OrderBy(p => p.FechaFin)
            .Select(p => new { p.NumeroPoliza, p.Aseguradora, p.Cobertura, p.FechaFin, p.ValorAsegurado, p.ValorPoliza, p.Prima })
            .ToListAsync(ct);
        var itemsPol = polizas.Select(p => new PolizaPorVencerItem(
            p.NumeroPoliza, p.Aseguradora, p.Cobertura, p.FechaFin?.ToString("yyyy-MM-dd"),
            p.FechaFin?.DayNumber - hoy.DayNumber, p.ValorAsegurado, p.ValorPoliza, p.Prima)).ToList();

        var siniestros = await db.Siniestros.AsNoTracking()
            .Where(s => s.FechaCierre == null && (s.Estado == null || s.Estado.Clave == null || s.Estado.Clave != "cerrado"))
            .OrderBy(s => s.FechaOcurrencia)
            .Select(s => new
            {
                s.Numero,
                s.Titulo,
                s.FechaOcurrencia,
                Estado = s.Estado != null ? s.Estado.Nombre : null,
                Poliza = s.Poliza != null ? s.Poliza.NumeroPoliza : null,
                Aseguradora = s.Poliza != null ? s.Poliza.Aseguradora : null,
            })
            .Take(MaxItems).ToListAsync(ct);
        var itemsSin = siniestros.Select(s => new SiniestroAbiertoItem(
            s.Numero, s.Titulo, s.FechaOcurrencia.ToString("yyyy-MM-dd"), s.Estado, s.Poliza, s.Aseguradora)).ToList();

        var vencidas = itemsPol.Count(p => p.Dias < 0);
        var msg = todas ? $"{itemsPol.Count} polizas registradas, {vencidas} ya vencidas. Siniestros abiertos: {itemsSin.Count}." : $"Polizas: {itemsPol.Count - vencidas} vencen en los proximos {dias} dias y {vencidas} vencieron en los ultimos 90 dias. "
            + $"Siniestros abiertos: {itemsSin.Count}.";
        return new PolizasPorVencerResultado(true, msg, itemsPol.Take(MaxItems).ToList(), itemsSin);
    }

    // ------------------------------------------------------------------ reservas

    [McpServerTool(Name = "reservas_proximas")]
    [Description("Lista las reservas de zonas comunes de hoy a N dias (por defecto 7) que siguen vigentes (confirmadas o pendientes de aprobacion o de pago), y aparte todas las futuras pendientes de aprobar. Usala para 'que reservas hay esta semana?' o 'que reservas faltan por aprobar?'.")]
    public static async Task<ReservasProximasResultado> ReservasProximas(
        PropiaDbContext db, ITenantContext tenant,
        [Description("Dias calendario hacia adelante (0 = solo hoy, maximo 60). Por defecto 7.")] int dias = 7,
        CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return new ReservasProximasResultado(false, "No hay copropiedad activa en el contexto.", new(), new());
        dias = Math.Clamp(dias, 0, 60);
        var hoy = HoyColombia();
        var limite = hoy.AddDays(dias);
        var vigentes = new[] { EstadoReserva.Confirmada, EstadoReserva.PendienteAprobacion, EstadoReserva.PendientePago };

        var q = db.Reservas.AsNoTracking().Where(r => r.Fecha >= hoy && vigentes.Contains(r.Estado));
        var proximas = await Proyectar(q.Where(r => r.Fecha <= limite)).Take(MaxItems).ToListAsync(ct);
        var porAprobar = await Proyectar(q.Where(r => r.Estado == EstadoReserva.PendienteAprobacion)).Take(MaxItems).ToListAsync(ct);

        var msg = $"Hay {proximas.Count} reservas vigentes de hoy ({hoy:yyyy-MM-dd}) a {dias} dias y {porAprobar.Count} pendientes de aprobar.";
        return new ReservasProximasResultado(true, msg, proximas.Select(MapReserva).ToList(), porAprobar.Select(MapReserva).ToList());

        static IQueryable<ReservaFila> Proyectar(IQueryable<Propia.Domain.Entities.Reserva> q) => q
            .OrderBy(r => r.Fecha).ThenBy(r => r.HoraInicio)
            .Select(r => new ReservaFila(r.Codigo, r.ZonaComun != null ? r.ZonaComun.Nombre : null, r.Fecha, r.HoraInicio, r.HoraFin, r.Estado,
                r.Persona != null ? (r.Persona.Nombres ?? "") + " " + (r.Persona.Apellidos ?? "") : null,
                r.UnidadPrivada != null ? r.UnidadPrivada.Numero : null));
    }

    // ------------------------------------------------------------------ asambleas

    [McpServerTool(Name = "proxima_asamblea")]
    [Description("Devuelve la proxima asamblea de copropietarios (ordinaria o extraordinaria) que no se ha cerrado ni cancelado: fecha y hora, modalidad, lugar, estado, si ya se envio la citacion, quorum requerido, unidades convocadas y poderes aprobados o pendientes. Antes de iniciar no hay asistencia confirmada: el quorum se mide al registrar asistentes. Usala para 'cuando es la proxima asamblea?'.")]
    public static async Task<ProximaAsambleaResultado> ProximaAsamblea(
        PropiaDbContext db, ITenantContext tenant, IAsambleaService asambleas, CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return new ProximaAsambleaResultado(false, "No hay copropiedad activa en el contexto.", null, 0);
        var ahora = DateTimeOffset.UtcNow;
        var tipos = new[] { TipoSesion.AsambleaOrdinaria, TipoSesion.AsambleaExtraordinaria };
        var q = db.Sesiones.AsNoTracking().Where(s => tipos.Contains(s.Tipo)
            && (s.Estado == EstadoSesion.EnCurso || ((s.Estado == EstadoSesion.Borrador || s.Estado == EstadoSesion.Citada) && s.FechaSesion >= ahora.AddHours(-12))));
        var proximas = await q.OrderByDescending(s => s.Estado == EstadoSesion.EnCurso).ThenBy(s => s.FechaSesion)
            .Select(s => s.Id).ToListAsync(ct);
        if (proximas.Count == 0) return new ProximaAsambleaResultado(true, "No hay asambleas programadas.", null, 0);

        var s = await db.Sesiones.AsNoTracking().FirstAsync(x => x.Id == proximas[0], ct);
        var det = await asambleas.GetSesionAsync(s.Id, ct);
        var poderes = await db.SesionPoderes.AsNoTracking().Where(p => p.SesionId == s.Id)
            .GroupBy(p => p.Estado).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var local = s.FechaSesion.ToOffset(TimeSpan.FromHours(-5));
        var diasFalta = DateOnly.FromDateTime(local.DateTime).DayNumber - HoyColombia().DayNumber;
        var info = new ProximaAsambleaInfo(
            s.Titulo,
            s.Tipo == TipoSesion.AsambleaOrdinaria ? "Ordinaria" : "Extraordinaria",
            local.ToString("yyyy-MM-dd HH:mm"), diasFalta,
            s.Modalidad switch { ModalidadSesion.Virtual => "Virtual", ModalidadSesion.Mixta => "Mixta", _ => "Presencial" },
            s.LugarFisico,
            s.Estado switch { EstadoSesion.Borrador => "Borrador (sin citar)", EstadoSesion.Citada => "Citada", EstadoSesion.EnCurso => "En curso", _ => s.Estado.ToString() },
            s.FechaCitacionEnviada?.ToOffset(TimeSpan.FromHours(-5)).ToString("yyyy-MM-dd"),
            s.SegundaConvocatoria,
            det?.QuorumActual.PctRequerido ?? s.QuorumRequeridoPct,
            det?.QuorumActual.PctRepresentado,
            det?.QuorumActual.ParticipantesTotales ?? 0,
            det?.QuorumActual.ParticipantesPresentes ?? 0,
            poderes.Where(p => p.Key == EstadoPoder.Aprobado).Sum(p => p.N),
            poderes.Where(p => p.Key == EstadoPoder.Pendiente).Sum(p => p.N));
        var msg = $"La proxima asamblea es '{s.Titulo}' el {info.FechaHora} ({(diasFalta >= 0 ? $"en {diasFalta} dias" : "en curso")}), estado {info.Estado}."
            + (proximas.Count > 1 ? $" Hay {proximas.Count - 1} asambleas mas programadas despues." : "");
        return new ProximaAsambleaResultado(true, msg, info, proximas.Count - 1);
    }

    // ------------------------------------------------------------------ helpers

    private static string Normalizar(string? s) => new string((s ?? "").Trim().ToLowerInvariant()
        .Normalize(System.Text.NormalizationForm.FormD).Where(c => char.IsLetter(c) && c < 128).ToArray());

    private static bool EsYo(string s) => Normalizar(s) is "yo" or "mi" or "mias" or "mis" or "mio" or "mios" or "usuario" or "usuarioactual";

    private static string EstadoOrden(EstadoIntervencion e) => e switch
    {
        EstadoIntervencion.Programada => "Programada",
        EstadoIntervencion.EnEjecucion => "En ejecuci\u00f3n",
        EstadoIntervencion.EnRevision => "En revisi\u00f3n",
        _ => e.ToString(),
    };

    private static ReservaProximaItem MapReserva(ReservaFila r) => new(
        r.Codigo, r.Zona, r.Fecha.ToString("yyyy-MM-dd"), $"{r.HoraInicio:HH\\:mm}-{r.HoraFin:HH\\:mm}",
        r.Estado switch
        {
            EstadoReserva.Confirmada => "Confirmada",
            EstadoReserva.PendienteAprobacion => "Pendiente de aprobaci\u00f3n",
            EstadoReserva.PendientePago => "Pendiente de pago",
            _ => r.Estado.ToString(),
        },
        string.IsNullOrWhiteSpace(r.Solicitante) ? null : r.Solicitante.Trim(), r.Unidad);

    private static async Task<Guid?> PersonaIdActualAsync(PropiaDbContext db, IHttpContextAccessor http, CancellationToken ct)
    {
        var user = http.HttpContext?.User;
        if (Guid.TryParse(user?.FindFirstValue("persona_id"), out var pid)) return pid;
        var raw = user?.FindFirstValue("user_id") ?? user?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(raw, out var userId)) return null;
        return await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);
    }

    private sealed record ReservaFila(string Codigo, string? Zona, DateOnly Fecha, TimeOnly HoraInicio, TimeOnly HoraFin, EstadoReserva Estado, string? Solicitante, string? Unidad);
}

// ---------- DTOs de las consultas de Paty ----------

public sealed record ConsultaResultado<T>(bool Exito, string Mensaje, int Total, List<T> Items)
{
    public static ConsultaResultado<T> Ok(string mensaje, int total, List<T> items) => new(true, mensaje, total, items);
    public static ConsultaResultado<T> Error(string mensaje) => new(false, mensaje, 0, new());
}

public sealed record TareaPendienteItem(string Numero, string Titulo, string? Tablero, string? Estado, string? Prioridad,
    string? Responsable, string? Vence, int? DiasParaVencer);

public sealed record PqrsdPorVencerItem(string Radicado, string Tipo, string? Categoria, string? Resumen, string Estado,
    string Vence, int DiasHabilesParaVencer, string? Responsable, string? Unidad, bool TutelaActiva);

public sealed record MantenimientoProximoItem(string Tipo, string Titulo, string? EquipoOZona, string Fecha, int Dias,
    string? Estado, string? Referencia, string? Proveedor);

public sealed record PolizaPorVencerItem(string? Numero, string Aseguradora, string? Cobertura, string? Vence, int? Dias, decimal? ValorAsegurado, decimal? ValorPoliza, decimal? Prima);

public sealed record SiniestroAbiertoItem(string Numero, string Titulo, string FechaOcurrencia, string? Estado, string? Poliza, string? Aseguradora);

public sealed record PolizasPorVencerResultado(bool Exito, string Mensaje, List<PolizaPorVencerItem> Polizas, List<SiniestroAbiertoItem> SiniestrosAbiertos);

public sealed record ReservaProximaItem(string Codigo, string? Zona, string Fecha, string Horario, string Estado, string? Solicitante, string? Unidad);

public sealed record ReservasProximasResultado(bool Exito, string Mensaje, List<ReservaProximaItem> Proximas, List<ReservaProximaItem> PendientesDeAprobar);

public sealed record ProximaAsambleaInfo(string Titulo, string Tipo, string FechaHora, int DiasParaLaAsamblea, string Modalidad,
    string? Lugar, string Estado, string? CitacionEnviada, bool SegundaConvocatoria, decimal? QuorumRequeridoPct,
    decimal? QuorumRepresentadoPct, int UnidadesConvocadas, int UnidadesPresentes, int PoderesAprobados, int PoderesPendientes);

public sealed record ProximaAsambleaResultado(bool Exito, string Mensaje, ProximaAsambleaInfo? Asamblea, int OtrasProgramadas);
