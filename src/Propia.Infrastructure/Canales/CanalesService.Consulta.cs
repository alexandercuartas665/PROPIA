using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales, Fase 3: canal Inteligente. La fuente es una consulta a un modulo (CanalFiltro) que se resuelve en
/// vivo: la lista de registros cambia sola cuando un registro empieza o deja de cumplir el filtro. Cada registro tiene
/// su HILO (CanalMensaje.Hilo = id del registro) con su propia lectura (canal_lecturas_hilo).
/// </summary>
public partial class CanalesService
{
    private static readonly TimeSpan ColombiaOffset = TimeSpan.FromHours(-5);

    // =============================== Catalogo de campos ===============================

    public async Task<IReadOnlyList<CanalCampoFuenteDto>> CamposFuenteAsync(string modulo, CancellationToken ct)
    {
        if (!CanalFuenteCampos.PorModulo.TryGetValue(modulo, out var campos))
            throw new InvalidOperationException("M\u00f3dulo no v\u00e1lido para un canal inteligente.");
        var r = new List<CanalCampoFuenteDto>();
        foreach (var (campo, etq) in campos)
            r.Add(new CanalCampoFuenteDto(campo, etq, await OpcionesAsync(modulo, campo, ct)));
        return r;
    }

    private async Task<IReadOnlyList<CanalOpcionDto>> OpcionesAsync(string modulo, string campo, CancellationToken ct)
    {
        switch (modulo, campo)
        {
            case (CanalModuloAncla.Pqrsd, "categoria"):
                return await _db.PqrsdCategorias.AsNoTracking().Where(c => c.Activa).OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
                    .Select(c => new CanalOpcionDto(c.Id.ToString(), c.Nombre)).ToListAsync(ct);
            case (CanalModuloAncla.Pqrsd, "tipo"):
                return Enum.GetValues<TipoPqrsd>().Select(t => new CanalOpcionDto(((int)t).ToString(), EtqTipoPqrsd(t))).ToList();
            case (CanalModuloAncla.Pqrsd, "estado"):
                return Enum.GetValues<EstadoPqrsd>().Select(t => new CanalOpcionDto(((int)t).ToString(), PropiaDbContext.EtqPqrsd(t))).ToList();
            case (CanalModuloAncla.Tarea, "tablero"):
                return await _db.Tableros.AsNoTracking().Where(t => t.Activo).OrderBy(t => t.Orden).ThenBy(t => t.Nombre)
                    .Select(t => new CanalOpcionDto(t.Id.ToString(), t.Nombre)).ToListAsync(ct);
            case (CanalModuloAncla.Tarea, "etiqueta"):
                return await _db.TareaEtiquetas.AsNoTracking().Where(t => t.Activo).OrderBy(t => t.Nombre)
                    .Select(t => new CanalOpcionDto(t.Id.ToString(), t.Nombre)).ToListAsync(ct);
            case (CanalModuloAncla.Tarea, "estado"):
                {
                    var tableros = await _db.Tableros.AsNoTracking().Select(t => new { t.Id, t.Nombre }).ToDictionaryAsync(t => t.Id, t => t.Nombre, ct);
                    var est = await _db.TareasEstados.AsNoTracking().Where(e => e.Activo).OrderBy(e => e.Orden)
                        .Select(e => new { e.Id, e.Nombre, e.TableroId }).ToListAsync(ct);
                    var varios = tableros.Count > 1;
                    return est.Select(e => new CanalOpcionDto(e.Id.ToString(),
                        varios && e.TableroId is Guid tb && tableros.TryGetValue(tb, out var tn) ? $"{e.Nombre} ({tn})" : e.Nombre)).ToList();
                }
            case (CanalModuloAncla.Tarea, "responsable"):
                return (await CandidatosAsync(ct)).Select(c => new CanalOpcionDto(c.PersonaId.ToString(), c.Nombre)).ToList();
            case (CanalModuloAncla.Equipo, "categoria"):
                return Enum.GetValues<CategoriaEquipo>().Select(t => new CanalOpcionDto(((int)t).ToString(), EtqCategoriaEquipo(t))).ToList();
            case (CanalModuloAncla.Equipo, "estado"):
                return Enum.GetValues<EstadoEquipoActivo>().Select(t => new CanalOpcionDto(((int)t).ToString(), PropiaDbContext.EtqEquipo(t))).ToList();
            case (CanalModuloAncla.Equipo, "ubicacion"):
                return (await _db.EquiposActivos.AsNoTracking().Where(e => e.Ubicacion != null && e.Ubicacion != "")
                        .Select(e => e.Ubicacion!).Distinct().ToListAsync(ct))
                    .Select(u => u.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(u => u, StringComparer.CurrentCultureIgnoreCase)
                    .Select(u => new CanalOpcionDto(u, u)).ToList();
            case (CanalModuloAncla.Contrato, "estado"):
                return Enum.GetValues<EstadoContrato>().Select(t => new CanalOpcionDto(((int)t).ToString(), PropiaDbContext.EtqContrato(t))).ToList();
            case (CanalModuloAncla.Contrato, "etapa"):
                return await _db.ContratoEtapas.AsNoTracking().Where(e => e.Activo).OrderBy(e => e.Orden)
                    .Select(e => new CanalOpcionDto(e.Id.ToString(), e.Nombre)).ToListAsync(ct);
            case (CanalModuloAncla.Contrato, "tiposervicio"):
                return (await _db.ContratosServicio.AsNoTracking().Where(c => c.TipoServicioTexto != null && c.TipoServicioTexto != "")
                        .Select(c => c.TipoServicioTexto!).Distinct().ToListAsync(ct))
                    .Select(u => u.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(u => u, StringComparer.CurrentCultureIgnoreCase)
                    .Select(u => new CanalOpcionDto(u, u)).ToList();
            default:
                return Array.Empty<CanalOpcionDto>();
        }
    }

    /// <summary>Valida las reglas contra el catalogo de la copropiedad y arma la fuente con su etiqueta legible.</summary>
    private async Task<CanalFuenteDto> ValidarFuenteAsync(string? modulo, IReadOnlyList<CanalReglaDto>? reglas, CancellationToken ct)
    {
        if (modulo is null || !CanalFuenteCampos.PorModulo.ContainsKey(modulo))
            throw new InvalidOperationException("Elige el m\u00f3dulo de la consulta del canal inteligente.");
        var lista = (reglas ?? Array.Empty<CanalReglaDto>()).Where(r => !string.IsNullOrWhiteSpace(r.Valor)).ToList();
        if (lista.Count == 0) throw new InvalidOperationException("Agrega al menos un filtro a la consulta (ej: categor\u00eda = Convivencia).");
        if (lista.Count > CanalFuenteCampos.MaxReglas) throw new InvalidOperationException($"La consulta admite hasta {CanalFuenteCampos.MaxReglas} filtros.");
        var campos = (await CamposFuenteAsync(modulo, ct)).ToDictionary(c => c.Campo);
        var limpias = new List<CanalReglaDto>();
        var partes = new List<string>();
        foreach (var r in lista)
        {
            if (!campos.TryGetValue(r.Campo ?? "", out var campo)) throw new InvalidOperationException("Uno de los filtros usa un campo no v\u00e1lido.");
            if (r.Op != CanalFuenteCampos.OpIgual && r.Op != CanalFuenteCampos.OpDistinto) throw new InvalidOperationException("Operador de filtro no v\u00e1lido.");
            var valor = r.Valor.Trim();
            var opcion = campo.Opciones.FirstOrDefault(o => string.Equals(o.Valor, valor, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"El valor del filtro \u00ab{campo.Etiqueta}\u00bb no existe en esta copropiedad.");
            limpias.Add(new CanalReglaDto(campo.Campo, r.Op, opcion.Valor));
            partes.Add($"{campo.Etiqueta.ToLowerInvariant()} {(r.Op == CanalFuenteCampos.OpIgual ? "=" : "\u2260")} {opcion.Etiqueta}");
        }
        return new CanalFuenteDto(CanalModuloAncla.Etiqueta(modulo), limpias, string.Join(", ", partes));
    }

    // =============================== Registros de la fuente ===============================

    /// <summary>DiasVence = dias para el vencimiento (negativo = vencido) de los abiertos con fecha; null si no aplica.</summary>
    private sealed record RegistroFuente(Guid Id, string Codigo, string Titulo, string? Sub, string Grupo, string EstadoLbl, DateTimeOffset CreatedAt, int? DiasVence = null);

    private static IReadOnlyList<CanalReglaDto> ReglasDe(Canal c)
        => LeerFuentes(c.Fuentes).FirstOrDefault()?.Reglas ?? Array.Empty<CanalReglaDto>();

    /// <summary>Registros que hoy cumplen la fuente (solo = limita a esos ids, para validar un hilo).</summary>
    private async Task<List<RegistroFuente>> RegistrosFuenteAsync(Canal canal, IReadOnlyCollection<Guid>? solo, CancellationToken ct)
    {
        var f = CanalFiltro.Agrupar(ReglasDe(canal));
        var hoy = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(ColombiaOffset).DateTime);
        var max = CanalFuenteCampos.MaxRegistros;
        switch (canal.AnclaModulo)
        {
            case CanalModuloAncla.Pqrsd:
                {
                    var q = CanalFiltro.Aplicar(_db.PqrsdExpedientes.AsNoTracking().Where(x => !x.Archivado), f);
                    if (solo is not null) q = q.Where(x => solo.Contains(x.Id));
                    var l = await q.OrderByDescending(x => x.CreatedAt).Take(max)
                        .Select(x => new { x.Id, x.NumeroRadicado, x.Descripcion, x.Estado, x.FechaVencimiento, x.CreatedAt }).ToListAsync(ct);
                    return l.Select(x =>
                    {
                        var grupo = x.Estado switch { EstadoPqrsd.Recibida => "abierto", EstadoPqrsd.EnGestion or EstadoPqrsd.Respondida => "curso", _ => "ok" };
                        var lbl = PropiaDbContext.EtqPqrsd(x.Estado);
                        var sub = grupo == "ok" ? lbl : Unir(lbl, Vence(x.FechaVencimiento, hoy));
                        return new RegistroFuente(x.Id, x.NumeroRadicado, Corto(x.Descripcion, 70), sub, grupo, lbl, x.CreatedAt,
                            grupo == "ok" ? null : x.FechaVencimiento.DayNumber - hoy.DayNumber);
                    }).ToList();
                }
            case CanalModuloAncla.Tarea:
                {
                    var q = CanalFiltro.Aplicar(_db.Tareas.AsNoTracking().Where(x => !x.Eliminada), f, _db);
                    if (solo is not null) q = q.Where(x => solo.Contains(x.Id));
                    var l = await q.OrderByDescending(x => x.CreatedAt).Take(max)
                        .Select(x => new
                        {
                            x.Id,
                            x.NumeroTarea,
                            x.Titulo,
                            x.Cerrada,
                            x.FechaVencimiento,
                            x.CreatedAt,
                            x.EstadoId,
                            Estado = x.Estado != null ? x.Estado.Nombre : null,
                            Terminal = x.Estado != null && x.Estado.EsTerminal,
                            Orden = x.Estado != null ? x.Estado.Orden : 0,
                            EstTablero = x.Estado != null ? x.Estado.TableroId : null
                        }).ToListAsync(ct);
                    // "Abierto" = el primer estado (menor orden) del tablero del estado.
                    var minimos = (await _db.TareasEstados.AsNoTracking().Where(e => e.Activo).Select(e => new { e.TableroId, e.Orden }).ToListAsync(ct))
                        .GroupBy(e => e.TableroId).ToDictionary(g => g.Key ?? Guid.Empty, g => g.Min(e => e.Orden));
                    return l.Select(x =>
                    {
                        var grupo = x.Cerrada || x.Terminal ? "ok"
                            : minimos.TryGetValue(x.EstTablero ?? Guid.Empty, out var mn) && x.Orden <= mn ? "abierto" : "curso";
                        var lbl = x.Estado ?? (x.Cerrada ? "Cerrada" : "Pendiente");
                        var sub = grupo == "ok" ? lbl : Unir(lbl, Vence(x.FechaVencimiento, hoy));
                        return new RegistroFuente(x.Id, x.NumeroTarea, Corto(x.Titulo, 70), sub, grupo, lbl, x.CreatedAt,
                            grupo == "ok" || x.FechaVencimiento is null ? null : x.FechaVencimiento.Value.DayNumber - hoy.DayNumber);
                    }).ToList();
                }
            case CanalModuloAncla.Equipo:
                {
                    var q = CanalFiltro.Aplicar(_db.EquiposActivos.AsNoTracking(), f);
                    if (solo is not null) q = q.Where(x => solo.Contains(x.Id));
                    var l = await q.OrderBy(x => x.Nombre).Take(max)
                        .Select(x => new { x.Id, x.Nombre, x.CodigoBarra, x.NumeroSerie, x.Ubicacion, x.Estado, x.CreatedAt }).ToListAsync(ct);
                    return l.Select(x => new RegistroFuente(x.Id,
                        !string.IsNullOrWhiteSpace(x.CodigoBarra) ? x.CodigoBarra.Trim() : !string.IsNullOrWhiteSpace(x.NumeroSerie) ? x.NumeroSerie.Trim() : "Equipo",
                        Corto(x.Nombre, 70), x.Ubicacion,
                        x.Estado switch { EstadoEquipoActivo.FueraDeServicio => "abierto", EstadoEquipoActivo.EnMantenimiento => "curso", _ => "ok" },
                        PropiaDbContext.EtqEquipo(x.Estado), x.CreatedAt)).ToList();
                }
            case CanalModuloAncla.Contrato:
                {
                    var q = CanalFiltro.Aplicar(_db.ContratosServicio.AsNoTracking(), f);
                    if (solo is not null) q = q.Where(x => solo.Contains(x.Id));
                    var l = await q.OrderByDescending(x => x.CreatedAt).Take(max)
                        .Select(x => new { x.Id, x.NumeroContrato, x.Proveedor, x.TipoServicioTexto, x.Estado, x.FechaFin, x.CreatedAt }).ToListAsync(ct);
                    return l.Select(x =>
                    {
                        var grupo = x.Estado switch { EstadoContrato.Vencido => "abierto", EstadoContrato.EnRenovacion => "curso", _ => "ok" };
                        var lbl = PropiaDbContext.EtqContrato(x.Estado);
                        var sub = x.Estado == EstadoContrato.Vigente ? Unir(lbl, Vence(x.FechaFin, hoy)) : lbl;
                        return new RegistroFuente(x.Id, string.IsNullOrWhiteSpace(x.NumeroContrato) ? "Contrato" : x.NumeroContrato.Trim(),
                            Corto(string.IsNullOrWhiteSpace(x.TipoServicioTexto) ? x.Proveedor : $"{x.Proveedor} ({x.TipoServicioTexto})", 70),
                            sub, grupo, lbl, x.CreatedAt,
                            x.Estado == EstadoContrato.Vigente && x.FechaFin is { } ff ? ff.DayNumber - hoy.DayNumber : null);
                    }).ToList();
                }
            default:
                return new List<RegistroFuente>();
        }
    }

    public async Task<IReadOnlyList<CanalRegistroHiloDto>?> RegistrosCanalAsync(Guid canalId, CancellationToken ct)
    {
        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null) return null;
        var canal = await _db.Canales.AsNoTracking().FirstOrDefaultAsync(c => c.Id == canalId, ct);
        if (canal is null) return null;
        if (canal.Tipo != TipoCanal.Consulta) return Array.Empty<CanalRegistroHiloDto>();

        var regs = await RegistrosFuenteAsync(canal, null, ct);
        var stats = await _db.CanalMensajes.AsNoTracking().Where(m => m.CanalId == canalId && m.Hilo != CanalMensaje.HiloGeneral)
            .GroupBy(m => m.Hilo).Select(g => new { Hilo = g.Key, N = g.Count(), Ultimo = g.Max(m => m.CreatedAt) }).ToListAsync(ct);
        var statPor = stats.ToDictionary(s => s.Hilo);
        var noLeidos = await NoLeidosPorHiloAsync(canalId, yo, ct);

        return regs
            .Select(r =>
            {
                var k = r.Id.ToString();
                statPor.TryGetValue(k, out var st);
                return new CanalRegistroHiloDto(r.Id, r.Codigo, r.Titulo, r.Sub, r.Grupo, r.EstadoLbl,
                    noLeidos.GetValueOrDefault(k), st?.N ?? 0, st?.Ultimo);
            })
            .OrderByDescending(r => r.UltimoMensajeAt ?? DateTimeOffset.MinValue)
            .ThenByDescending(r => regs.First(x => x.Id == r.Id).CreatedAt)
            .ToList();
    }

    /// <summary>No leidos por hilo (sin el general) del miembro: mensajes de otros posteriores a su lectura del hilo.</summary>
    private async Task<Dictionary<string, int>> NoLeidosPorHiloAsync(Guid canalId, CanalMiembro yo, CancellationToken ct)
    {
        var lect = await _db.CanalLecturasHilo.AsNoTracking().Where(l => l.MiembroId == yo.Id)
            .ToDictionaryAsync(l => l.Hilo, l => l.UltimaLecturaAt, ct);
        var cand = await _db.CanalMensajes.AsNoTracking()
            .Where(m => m.CanalId == canalId && m.Hilo != CanalMensaje.HiloGeneral && (m.AutorPersonaId == null || m.AutorPersonaId != yo.PersonaId))
            .Select(m => new { m.Hilo, m.CreatedAt }).ToListAsync(ct);
        return cand.Where(m => m.CreatedAt > (lect.TryGetValue(m.Hilo, out var l) ? l : yo.CreatedAt))
            .GroupBy(m => m.Hilo).ToDictionary(g => g.Key, g => g.Count());
    }

    /// <summary>Hilo valido del canal: "general", o (Inteligente) el id de un registro que hoy cumple la fuente.</summary>
    private async Task<string> HiloValidoAsync(Canal canal, string? hilo, CancellationToken ct)
    {
        var h = string.IsNullOrWhiteSpace(hilo) ? CanalMensaje.HiloGeneral : hilo.Trim();
        if (h == CanalMensaje.HiloGeneral) return h;
        if (canal.Tipo != TipoCanal.Consulta || !Guid.TryParse(h, out var rid))
            throw new InvalidOperationException("Referencia de hilo no v\u00e1lida.");
        if ((await RegistrosFuenteAsync(canal, new[] { rid }, ct)).Count == 0)
            throw new InvalidOperationException("Ese registro ya no est\u00e1 en la consulta de este canal.");
        return rid.ToString();
    }

    public async Task<IReadOnlyList<CanalMensajeDto>?> MensajesHiloAsync(Guid canalId, string? hilo, DateTimeOffset? desde, CancellationToken ct)
    {
        if (await MiMembresiaAsync(canalId, ct) is null) return null;
        var h = string.IsNullOrWhiteSpace(hilo) ? CanalMensaje.HiloGeneral : hilo.Trim();
        var q = _db.CanalMensajes.AsNoTracking().Where(m => m.CanalId == canalId && m.Hilo == h);
        if (desde is { } d) q = q.Where(m => m.CreatedAt > d);
        var lista = await q.OrderByDescending(m => m.CreatedAt).Take(MaxMensajes).ToListAsync(ct);
        lista.Reverse();
        return lista.Select(Map).ToList();
    }

    public async Task<bool> MarcarLeidoHiloAsync(Guid canalId, string? hilo, CancellationToken ct)
    {
        var yo = await MiMembresiaAsync(canalId, ct);
        if (yo is null) return false;
        var h = string.IsNullOrWhiteSpace(hilo) ? CanalMensaje.HiloGeneral : hilo.Trim();
        await MarcarLecturaAsync(yo, h, DateTimeOffset.UtcNow, ct);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Lectura del miembro en un hilo (el general va en el miembro; los demas en canal_lecturas_hilo). Sin guardar.</summary>
    private async Task MarcarLecturaAsync(CanalMiembro yo, string hilo, DateTimeOffset cuando, CancellationToken ct)
    {
        if (hilo == CanalMensaje.HiloGeneral) { yo.UltimaLecturaAt = cuando; return; }
        if (hilo.Length > 120) return;
        var l = await _db.CanalLecturasHilo.FirstOrDefaultAsync(x => x.MiembroId == yo.Id && x.Hilo == hilo, ct);
        if (l is null) _db.CanalLecturasHilo.Add(new CanalLecturaHilo { TenantId = yo.TenantId, CanalId = yo.CanalId, MiembroId = yo.Id, Hilo = hilo, UltimaLecturaAt = cuando });
        else l.UltimaLecturaAt = cuando;
    }

    // =============================== Apoyo ===============================

    private static string? Vence(DateOnly? fecha, DateOnly hoy)
    {
        if (fecha is not { } f) return null;
        var d = f.DayNumber - hoy.DayNumber;
        return d switch
        {
            < -1 => $"vencida hace {-d} d\u00edas",
            -1 => "vencida ayer",
            0 => "vence hoy",
            1 => "vence ma\u00f1ana",
            _ => $"vence en {d} d\u00edas",
        };
    }

    private static string Unir(string a, string? b) => string.IsNullOrWhiteSpace(b) ? a : $"{a} \u00b7 {b}";

    internal static string EtqTipoPqrsd(TipoPqrsd t) => t switch
    {
        TipoPqrsd.Peticion => "Petici\u00f3n",
        TipoPqrsd.SolicitudDocumentos => "Solicitud de documentos",
        TipoPqrsd.Consulta => "Consulta",
        TipoPqrsd.Queja => "Queja",
        TipoPqrsd.Reclamo => "Reclamo",
        TipoPqrsd.Sugerencia => "Sugerencia",
        TipoPqrsd.Denuncia => "Denuncia",
        TipoPqrsd.Felicitacion => "Felicitaci\u00f3n",
        _ => t.ToString(),
    };

    internal static string EtqCategoriaEquipo(CategoriaEquipo c) => c switch
    {
        CategoriaEquipo.Climatizacion => "Climatizaci\u00f3n",
        CategoriaEquipo.Recreacion => "Recreaci\u00f3n",
        _ => c.ToString(),
    };
}
