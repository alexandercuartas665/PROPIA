using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales, Fase 3: motor de la FUENTE de un canal Inteligente. Reglas {campo, op, valor} (mismo lenguaje que
/// FiltroDinamico) sobre un catalogo cerrado de campos por modulo (CanalFuenteCampos). Semantica: varias reglas "="
/// del mismo campo se unen con O (valor en la lista); "!=" excluye; campos distintos se unen con Y. Se evalua igual en
/// SQL (listar registros) y en memoria (hitos del SaveChanges), para que un hito caiga justo en los canales cuyo filtro
/// cumple el registro.
/// </summary>
public static class CanalFiltro
{
    public sealed class Grupo
    {
        public HashSet<string> En { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> No { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool Pasa(string? valor)
        {
            var v = valor ?? "";
            if (En.Count > 0 && !En.Contains(v)) return false;
            return !No.Contains(v);
        }
    }

    public static Dictionary<string, Grupo> Agrupar(IEnumerable<CanalReglaDto>? reglas)
    {
        var d = new Dictionary<string, Grupo>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in reglas ?? Array.Empty<CanalReglaDto>())
        {
            if (string.IsNullOrWhiteSpace(r.Campo)) continue;
            if (!d.TryGetValue(r.Campo, out var g)) d[r.Campo] = g = new Grupo();
            (r.Op == CanalFuenteCampos.OpDistinto ? g.No : g.En).Add((r.Valor ?? "").Trim());
        }
        return d;
    }

    private static List<Guid> Guids(IEnumerable<string> s) => s.Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
    private static List<int> Ints(IEnumerable<string> s) => s.Select(x => int.TryParse(x, out var i) ? i : int.MinValue).Where(i => i != int.MinValue).ToList();
    private static List<string> Textos(IEnumerable<string> s) => s.Select(x => x.ToLower()).ToList();

    // =============================== SQL ===============================

    public static IQueryable<PqrsdExpediente> Aplicar(IQueryable<PqrsdExpediente> q, Dictionary<string, Grupo> f)
    {
        if (f.TryGetValue("categoria", out var c))
        {
            if (c.En.Count > 0) { var l = Guids(c.En); q = q.Where(x => l.Contains(x.CategoriaId)); }
            if (c.No.Count > 0) { var l = Guids(c.No); q = q.Where(x => !l.Contains(x.CategoriaId)); }
        }
        if (f.TryGetValue("tipo", out var t))
        {
            if (t.En.Count > 0) { var l = Ints(t.En).Select(i => (TipoPqrsd)i).ToList(); q = q.Where(x => l.Contains(x.Tipo)); }
            if (t.No.Count > 0) { var l = Ints(t.No).Select(i => (TipoPqrsd)i).ToList(); q = q.Where(x => !l.Contains(x.Tipo)); }
        }
        if (f.TryGetValue("estado", out var e))
        {
            if (e.En.Count > 0) { var l = Ints(e.En).Select(i => (EstadoPqrsd)i).ToList(); q = q.Where(x => l.Contains(x.Estado)); }
            if (e.No.Count > 0) { var l = Ints(e.No).Select(i => (EstadoPqrsd)i).ToList(); q = q.Where(x => !l.Contains(x.Estado)); }
        }
        return q;
    }

    public static IQueryable<Tarea> Aplicar(IQueryable<Tarea> q, Dictionary<string, Grupo> f, PropiaDbContext db)
    {
        if (f.TryGetValue("tablero", out var tb))
        {
            if (tb.En.Count > 0) { var l = Guids(tb.En); q = q.Where(x => x.TableroId != null && l.Contains(x.TableroId.Value)); }
            if (tb.No.Count > 0) { var l = Guids(tb.No); q = q.Where(x => x.TableroId == null || !l.Contains(x.TableroId.Value)); }
        }
        if (f.TryGetValue("etiqueta", out var et))
        {
            if (et.En.Count > 0) { var l = Guids(et.En); q = q.Where(x => db.TareaEtiquetaAsignaciones.Any(a => a.TareaId == x.Id && l.Contains(a.EtiquetaId))); }
            if (et.No.Count > 0) { var l = Guids(et.No); q = q.Where(x => !db.TareaEtiquetaAsignaciones.Any(a => a.TareaId == x.Id && l.Contains(a.EtiquetaId))); }
        }
        if (f.TryGetValue("estado", out var e))
        {
            if (e.En.Count > 0) { var l = Guids(e.En); q = q.Where(x => l.Contains(x.EstadoId)); }
            if (e.No.Count > 0) { var l = Guids(e.No); q = q.Where(x => !l.Contains(x.EstadoId)); }
        }
        if (f.TryGetValue("responsable", out var r))
        {
            if (r.En.Count > 0) { var l = Guids(r.En); q = q.Where(x => x.AsignadoPersonaId != null && l.Contains(x.AsignadoPersonaId.Value)); }
            if (r.No.Count > 0) { var l = Guids(r.No); q = q.Where(x => x.AsignadoPersonaId == null || !l.Contains(x.AsignadoPersonaId.Value)); }
        }
        return q;
    }

    public static IQueryable<EquipoActivo> Aplicar(IQueryable<EquipoActivo> q, Dictionary<string, Grupo> f)
    {
        if (f.TryGetValue("categoria", out var c))
        {
            if (c.En.Count > 0) { var l = Ints(c.En).Select(i => (CategoriaEquipo)i).ToList(); q = q.Where(x => l.Contains(x.Categoria)); }
            if (c.No.Count > 0) { var l = Ints(c.No).Select(i => (CategoriaEquipo)i).ToList(); q = q.Where(x => !l.Contains(x.Categoria)); }
        }
        if (f.TryGetValue("estado", out var e))
        {
            if (e.En.Count > 0) { var l = Ints(e.En).Select(i => (EstadoEquipoActivo)i).ToList(); q = q.Where(x => l.Contains(x.Estado)); }
            if (e.No.Count > 0) { var l = Ints(e.No).Select(i => (EstadoEquipoActivo)i).ToList(); q = q.Where(x => !l.Contains(x.Estado)); }
        }
        if (f.TryGetValue("ubicacion", out var u))
        {
            if (u.En.Count > 0) { var l = Textos(u.En); q = q.Where(x => x.Ubicacion != null && l.Contains(x.Ubicacion.ToLower())); }
            if (u.No.Count > 0) { var l = Textos(u.No); q = q.Where(x => x.Ubicacion == null || !l.Contains(x.Ubicacion.ToLower())); }
        }
        return q;
    }

    public static IQueryable<ContratoServicio> Aplicar(IQueryable<ContratoServicio> q, Dictionary<string, Grupo> f)
    {
        if (f.TryGetValue("estado", out var e))
        {
            if (e.En.Count > 0) { var l = Ints(e.En).Select(i => (EstadoContrato)i).ToList(); q = q.Where(x => l.Contains(x.Estado)); }
            if (e.No.Count > 0) { var l = Ints(e.No).Select(i => (EstadoContrato)i).ToList(); q = q.Where(x => !l.Contains(x.Estado)); }
        }
        if (f.TryGetValue("etapa", out var et))
        {
            if (et.En.Count > 0) { var l = Guids(et.En); q = q.Where(x => x.EtapaId != null && l.Contains(x.EtapaId.Value)); }
            if (et.No.Count > 0) { var l = Guids(et.No); q = q.Where(x => x.EtapaId == null || !l.Contains(x.EtapaId.Value)); }
        }
        if (f.TryGetValue("tiposervicio", out var ts))
        {
            if (ts.En.Count > 0) { var l = Textos(ts.En); q = q.Where(x => x.TipoServicioTexto != null && l.Contains(x.TipoServicioTexto.ToLower())); }
            if (ts.No.Count > 0) { var l = Textos(ts.No); q = q.Where(x => x.TipoServicioTexto == null || !l.Contains(x.TipoServicioTexto.ToLower())); }
        }
        return q;
    }

    // =============================== En memoria (hitos) ===============================

    private static bool Pasa(Dictionary<string, Grupo> f, string campo, string? valor)
        => !f.TryGetValue(campo, out var g) || g.Pasa(valor);

    public static bool Cumple(PqrsdExpediente x, Dictionary<string, Grupo> f)
        => Pasa(f, "categoria", x.CategoriaId.ToString()) && Pasa(f, "tipo", ((int)x.Tipo).ToString())
           && Pasa(f, "estado", ((int)x.Estado).ToString());

    /// <summary>Etiquetas = ids de etiquetas de la tarea (solo se consultan si la fuente filtra por etiqueta).</summary>
    public static bool Cumple(Tarea x, Dictionary<string, Grupo> f, IReadOnlyCollection<Guid>? etiquetas)
    {
        if (!Pasa(f, "tablero", x.TableroId?.ToString()) || !Pasa(f, "estado", x.EstadoId.ToString())
            || !Pasa(f, "responsable", x.AsignadoPersonaId?.ToString())) return false;
        if (!f.TryGetValue("etiqueta", out var g)) return true;
        var ids = (etiquetas ?? Array.Empty<Guid>()).Select(i => i.ToString()).ToList();
        if (g.En.Count > 0 && !ids.Any(g.En.Contains)) return false;
        return !ids.Any(g.No.Contains);
    }

    public static bool Cumple(EquipoActivo x, Dictionary<string, Grupo> f)
        => Pasa(f, "categoria", ((int)x.Categoria).ToString()) && Pasa(f, "estado", ((int)x.Estado).ToString())
           && Pasa(f, "ubicacion", x.Ubicacion?.Trim());

    public static bool Cumple(ContratoServicio x, Dictionary<string, Grupo> f)
        => Pasa(f, "estado", ((int)x.Estado).ToString()) && Pasa(f, "etapa", x.EtapaId?.ToString())
           && Pasa(f, "tiposervicio", x.TipoServicioTexto?.Trim());

    public static bool UsaEtiqueta(Dictionary<string, Grupo> f) => f.ContainsKey("etiqueta");
}
