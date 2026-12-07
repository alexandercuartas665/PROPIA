using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Propia.Domain.Common;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Persistence;

// Modulo Canales, Fase 2 (2026-12-06): HITOS del dominio en los canales de Caso.
// No hay eventos de dominio en el proyecto: los hitos se detectan aqui, en el SaveChanges, mirando el
// ChangeTracker de los registros que pueden ser ancla de un canal de Caso (Application.Canales.CanalModuloAncla).
// Asi cubren todos los caminos (tablero, ficha, masivos, tools MCP, jobs) sin tocar cada servicio. Solo
// HITOS (estado, asignacion, intervenciones, tareas/programaciones nacidas del registro), nunca una
// avalancha de cambios de campos. Si no hay canal anclado al registro no se hace nada (1 consulta indexada).
// Los mensajes se guardan en la MISMA transaccion del cambio que los origina.
public partial class PropiaDbContext
{
    /// <summary>Hito pendiente. Modulo = modulo del registro (para los canales Inteligentes); null = solo canales de Caso.</summary>
    private sealed record HitoPendiente(Guid RegistroId, Func<Task<string?>> Texto, string Icono, string? Modulo = null, bool Estado = false);

    private async Task PublicarHitosCanalAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (_tenantContext.CurrentTenantId is null) return;

        // Un solo DetectChanges y una sola pasada por el ChangeTracker (Entries<T>() detecta en cada llamada).
        var auto = ChangeTracker.AutoDetectChangesEnabled;
        List<EntityEntry> entries;
        ChangeTracker.DetectChanges();
        ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            entries = ChangeTracker.Entries()
                .Where(e => (e.State == EntityState.Added || e.State == EntityState.Modified)
                    && e.Entity is PqrsdExpediente or Tarea or EquipoActivo or MantenimientoIntervencion or ProgramacionTarea or ContratoServicio)
                .ToList();
        }
        finally { ChangeTracker.AutoDetectChangesEnabled = auto; }
        if (entries.Count == 0) return;

        var pend = new List<HitoPendiente>();

        foreach (var e in entries)
        {
            if (e.State != EntityState.Modified || e.Entity is not PqrsdExpediente x) continue;
            if (Cambio(e, nameof(PqrsdExpediente.Estado), out var a, out var b))
                pend.Add(new(x.Id, () => Task.FromResult<string?>(
                    $"Estado del PQRSD: {EtqPqrsd((EstadoPqrsd)a!)} \u2192 {EtqPqrsd((EstadoPqrsd)b!)}"), "fi-rr-refresh", "pqrsd", Estado: true));
            else if (Cambio(e, nameof(PqrsdExpediente.EstadoId), out _, out var col) && col is Guid colId)
                pend.Add(new(x.Id, async () =>
                {
                    var n = await PqrsdEstados.AsNoTracking().Where(s => s.Id == colId).Select(s => s.Nombre).FirstOrDefaultAsync(ct);
                    return n is null ? null : $"PQRSD movido a la columna \u00ab{n}\u00bb";
                }, "fi-rr-refresh", "pqrsd", Estado: true));
            if (Cambio(e, nameof(PqrsdExpediente.AsignadoPersonaId), out _, out var asig))
                pend.Add(new(x.Id, () => TextoAsignacion("Responsable del PQRSD: ", "El PQRSD qued\u00f3 sin responsable", asig as Guid?, ct), "fi-rr-user-add", "pqrsd"));
            if (Cambio(e, nameof(PqrsdExpediente.Archivado), out _, out var arch) && arch is true)
                pend.Add(new(x.Id, () => Task.FromResult<string?>("PQRSD archivado"), "fi-rr-box", "pqrsd"));
        }

        foreach (var e in entries)
        {
            if (e.Entity is not Tarea t) continue;
            if (e.State == EntityState.Added)
            {
                // Tarea nacida de un registro (PQRSD, equipo, contrato, otra tarea): hito en el canal del registro.
                var origen = t.ModuloOrigenEntidadId ?? t.OrigenEntidadId;
                if (origen is Guid oid)
                    pend.Add(new(oid, () => Task.FromResult<string?>($"Tarea {t.NumeroTarea} creada: {Recortar(t.Titulo, 120)}"), "fi-rr-list-check"));
                // La tarea nueva entra a los canales Inteligentes de Tareas cuyo filtro cumple (hito en su propio hilo).
                pend.Add(new(t.Id, () => Task.FromResult<string?>($"Tarea {t.NumeroTarea} creada: {Recortar(t.Titulo, 120)}"), "fi-rr-list-check", "tarea"));
                if (t.PadreId is Guid padre)
                    pend.Add(new(padre, () => Task.FromResult<string?>($"Subtarea {t.NumeroTarea} creada: {Recortar(t.Titulo, 120)}"), "fi-rr-list-check", "tarea"));
                continue;
            }
            if (e.State != EntityState.Modified) continue;
            if (Cambio(e, nameof(Tarea.EstadoId), out var a, out var b) && a is Guid ea && b is Guid eb)
                pend.Add(new(t.Id, async () =>
                {
                    var nombres = await TareasEstados.AsNoTracking().Where(s => s.Id == ea || s.Id == eb)
                        .Select(s => new { s.Id, s.Nombre }).ToListAsync(ct);
                    var na = nombres.FirstOrDefault(s => s.Id == ea)?.Nombre;
                    var nb = nombres.FirstOrDefault(s => s.Id == eb)?.Nombre;
                    return nb is null ? null : na is null ? $"Estado de la tarea: {nb}" : $"Estado de la tarea: {na} \u2192 {nb}";
                }, "fi-rr-refresh", "tarea", Estado: true));
            if (Cambio(e, nameof(Tarea.AsignadoPersonaId), out _, out var asig))
                pend.Add(new(t.Id, () => TextoAsignacion("Tarea asignada a ", "La tarea qued\u00f3 sin responsable", asig as Guid?, ct), "fi-rr-user-add", "tarea"));
        }

        foreach (var e in entries)
        {
            if (e.Entity is EquipoActivo eq && e.State == EntityState.Modified && Cambio(e, nameof(EquipoActivo.Estado), out var a, out var b))
                pend.Add(new(eq.Id, () => Task.FromResult<string?>(
                    $"Estado del equipo: {EtqEquipo((EstadoEquipoActivo)a!)} \u2192 {EtqEquipo((EstadoEquipoActivo)b!)}"), "fi-rr-screwdriver", "equipo", Estado: true));
        }

        foreach (var e in entries)
        {
            if (e.Entity is not MantenimientoIntervencion i) continue;
            if (i.ActivoTipo != TipoActivoMantenimiento.Equipo) continue;
            if (e.State == EntityState.Added)
                pend.Add(new(i.ActivoId, () => Task.FromResult<string?>(
                    $"Intervenci\u00f3n {EtqIntervencion(i.Estado).ToLowerInvariant()}: {Recortar(i.Titulo, 120)}"), "fi-rr-tools", "equipo"));
            else if (e.State == EntityState.Modified && Cambio(e, nameof(MantenimientoIntervencion.Estado), out _, out var b))
                pend.Add(new(i.ActivoId, () => Task.FromResult<string?>(
                    $"Intervenci\u00f3n \u00ab{Recortar(i.Titulo, 100)}\u00bb: {EtqIntervencion((EstadoIntervencion)b!)}"), "fi-rr-tools", "equipo"));
        }

        foreach (var e in entries)
        {
            if (e.Entity is not ProgramacionTarea p) continue;
            if (e.State == EntityState.Added && p.EntidadOrigenId is Guid oid)
                pend.Add(new(oid, () => Task.FromResult<string?>(
                    $"Mantenimiento programado: {Recortar(p.Titulo, 120)} (desde {p.FechaProximaEjecucion:dd/MM/yyyy})"), "fi-rr-calendar-clock", p.ModuloOrigenCodigo == "equipo" ? "equipo" : null));
        }

        foreach (var e in entries)
        {
            if (e.State != EntityState.Modified || e.Entity is not ContratoServicio c) continue;
            if (Cambio(e, nameof(ContratoServicio.Estado), out var a, out var b))
                pend.Add(new(c.Id, () => Task.FromResult<string?>(
                    $"Estado del contrato: {EtqContrato((EstadoContrato)a!)} \u2192 {EtqContrato((EstadoContrato)b!)}"), "fi-rr-refresh", "contrato", Estado: true));
            if (Cambio(e, nameof(ContratoServicio.EtapaId), out _, out var et) && et is Guid etId)
                pend.Add(new(c.Id, async () =>
                {
                    var n = await ContratoEtapas.AsNoTracking().Where(s => s.Id == etId).Select(s => s.Nombre).FirstOrDefaultAsync(ct);
                    return n is null ? null : $"Contrato movido a la etapa \u00ab{n}\u00bb";
                }, "fi-rr-refresh", "contrato", Estado: true));
        }

        if (pend.Count == 0) return;

        // Canales de Caso anclados a los registros + canales Inteligentes de los modulos tocados.
        var ids = pend.Select(p => p.RegistroId).Distinct().ToList();
        var modulos = pend.Where(p => p.Modulo != null).Select(p => p.Modulo!).Distinct().ToList();
        var canales = await Canales
            .Where(c => !c.Archivado && (
                (c.Tipo == TipoCanal.Caso && c.AnclaRegistroId != null && ids.Contains(c.AnclaRegistroId.Value))
                || (c.Tipo == TipoCanal.Consulta && c.AnclaModulo != null && modulos.Contains(c.AnclaModulo))))
            .ToListAsync(ct);
        if (canales.Count == 0) return;

        var cumpleCache = new Dictionary<(Guid Canal, Guid Registro), bool>();
        foreach (var p in pend)
        {
            var destino = new List<(Canal Canal, string Hilo)>();
            foreach (var c in canales)
            {
                if (c.Tipo == TipoCanal.Caso && c.AnclaRegistroId == p.RegistroId) destino.Add((c, CanalMensaje.HiloGeneral));
                else if (c.Tipo == TipoCanal.Consulta && p.Modulo != null && c.AnclaModulo == p.Modulo)
                {
                    if (!cumpleCache.TryGetValue((c.Id, p.RegistroId), out var cumple))
                        cumpleCache[(c.Id, p.RegistroId)] = cumple = await CumpleFuenteAsync(c, p.Modulo, p.RegistroId, entries, ct);
                    if (cumple) destino.Add((c, p.RegistroId.ToString()));
                }
            }
            if (destino.Count == 0) continue;
            var texto = await p.Texto();
            if (string.IsNullOrWhiteSpace(texto)) continue;
            foreach (var (c, hilo) in destino)
            {
                var msg = new CanalMensaje
                {
                    TenantId = c.TenantId,
                    CanalId = c.Id,
                    Hilo = hilo,
                    Tipo = TipoMensajeCanal.Hito,
                    Texto = Recortar(texto, 3900),
                    Icono = p.Icono,
                    Via = ViaCanal.App,
                    // Fase 4 (decision de Alex): los cambios de ESTADO del registro tambien les llegan a los externos.
                    VisibleExternos = p.Estado,
                };
                if (p.Estado && await Propia.Infrastructure.Canales.CanalesService.HayExternosWhatsAppAsync(this, c, hilo, ct))
                    msg.EstadoEnvio = "pendiente";
                CanalMensajes.Add(msg);
                c.UltimoMensajeAt = now;
            }
        }
    }

    /// <summary>
    /// El registro cumple la fuente del canal Inteligente ANTES o DESPUES del cambio (asi el hito de cierre llega al
    /// hilo aunque el registro salga de la lista). Si no esta en el ChangeTracker se lee de la BD.
    /// </summary>
    private async Task<bool> CumpleFuenteAsync(Canal canal, string modulo, Guid id, List<EntityEntry> entries, CancellationToken ct)
    {
        List<Application.Canales.CanalFuenteDto>? fuentes = null;
        try { fuentes = System.Text.Json.JsonSerializer.Deserialize<List<Application.Canales.CanalFuenteDto>>(canal.Fuentes ?? "[]", CanalJson); }
        catch (System.Text.Json.JsonException) { }
        var f = Propia.Infrastructure.Canales.CanalFiltro.Agrupar(fuentes?.FirstOrDefault()?.Reglas);
        if (f.Count == 0) return false;

        var entry = entries.FirstOrDefault(e => e.Entity is BaseEntity b && b.Id == id && ModuloDe(e.Entity) == modulo);
        var versiones = new List<object>();
        if (entry is not null)
        {
            versiones.Add(entry.Entity);
            if (entry.State == EntityState.Modified) versiones.Add(entry.OriginalValues.ToObject());
        }
        else
        {
            object? leido = modulo switch
            {
                Application.Canales.CanalModuloAncla.Pqrsd => await PqrsdExpedientes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct),
                Application.Canales.CanalModuloAncla.Tarea => await Tareas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct),
                Application.Canales.CanalModuloAncla.Equipo => await EquiposActivos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct),
                Application.Canales.CanalModuloAncla.Contrato => await ContratosServicio.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct),
                _ => null,
            };
            if (leido is not null) versiones.Add(leido);
        }

        IReadOnlyCollection<Guid>? etiquetas = null;
        if (modulo == Application.Canales.CanalModuloAncla.Tarea && Propia.Infrastructure.Canales.CanalFiltro.UsaEtiqueta(f))
            etiquetas = await TareaEtiquetaAsignaciones.AsNoTracking().Where(a => a.TareaId == id).Select(a => a.EtiquetaId).ToListAsync(ct);

        return versiones.Any(v => v switch
        {
            PqrsdExpediente x => Propia.Infrastructure.Canales.CanalFiltro.Cumple(x, f),
            Tarea x => !x.Eliminada && Propia.Infrastructure.Canales.CanalFiltro.Cumple(x, f, etiquetas),
            EquipoActivo x => Propia.Infrastructure.Canales.CanalFiltro.Cumple(x, f),
            ContratoServicio x => Propia.Infrastructure.Canales.CanalFiltro.Cumple(x, f),
            _ => false,
        });
    }

    private static readonly System.Text.Json.JsonSerializerOptions CanalJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    private static string? ModuloDe(object entidad) => entidad switch
    {
        PqrsdExpediente => Application.Canales.CanalModuloAncla.Pqrsd,
        Tarea => Application.Canales.CanalModuloAncla.Tarea,
        EquipoActivo => Application.Canales.CanalModuloAncla.Equipo,
        ContratoServicio => Application.Canales.CanalModuloAncla.Contrato,
        _ => null,
    };

    private static bool Cambio(EntityEntry e, string prop, out object? anterior, out object? nuevo)
    {
        var p = e.Property(prop);
        anterior = p.OriginalValue;
        nuevo = p.CurrentValue;
        return p.IsModified && !Equals(anterior, nuevo);
    }

    private async Task<string?> TextoAsignacion(string prefijo, string sinResponsable, Guid? personaId, CancellationToken ct)
    {
        if (personaId is null || personaId == Guid.Empty) return sinResponsable;
        var p = await Personas.AsNoTracking().Where(x => x.Id == personaId)
            .Select(x => new { x.Nombres, x.Apellidos }).FirstOrDefaultAsync(ct);
        return p is null ? null : prefijo + $"{p.Nombres} {p.Apellidos}".Trim();
    }

    private static string Recortar(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length <= max ? t : t[..(max - 1)] + "\u2026";
    }

    internal static string EtqPqrsd(EstadoPqrsd e) => e switch
    {
        EstadoPqrsd.Recibida => "Recibida",
        EstadoPqrsd.EnGestion => "En gesti\u00f3n",
        EstadoPqrsd.Respondida => "Respondida",
        EstadoPqrsd.Cerrada => "Cerrada",
        EstadoPqrsd.ViaInternaAgotada => "V\u00eda interna agotada",
        _ => e.ToString(),
    };

    internal static string EtqEquipo(EstadoEquipoActivo e) => e switch
    {
        EstadoEquipoActivo.Operativo => "Operativo",
        EstadoEquipoActivo.EnMantenimiento => "En mantenimiento",
        EstadoEquipoActivo.FueraDeServicio => "Fuera de servicio",
        _ => e.ToString(),
    };

    internal static string EtqIntervencion(EstadoIntervencion e) => e switch
    {
        EstadoIntervencion.Programada => "Programada",
        EstadoIntervencion.EnEjecucion => "En ejecuci\u00f3n",
        EstadoIntervencion.EnRevision => "En revisi\u00f3n",
        EstadoIntervencion.Completada => "Completada",
        EstadoIntervencion.Cancelada => "Cancelada",
        _ => e.ToString(),
    };

    internal static string EtqContrato(EstadoContrato e) => e switch
    {
        EstadoContrato.Vigente => "Vigente",
        EstadoContrato.EnRenovacion => "En renovaci\u00f3n",
        EstadoContrato.Vencido => "Vencido",
        EstadoContrato.Cancelado => "Cancelado",
        _ => e.ToString(),
    };
}
