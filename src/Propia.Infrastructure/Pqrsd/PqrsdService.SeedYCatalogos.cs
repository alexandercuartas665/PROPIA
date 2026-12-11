using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Pqrsd;

// Particion de PqrsdService por area (clase parcial: comparte _db/_tenantContext/_http/_noti/_tareas/_membrete
// y los helpers transversales del archivo principal). Mismo comportamiento.
public partial class PqrsdService
{
    // Seed lazy de estados/categorias, calculo de plazo en dias habiles, categorias, plazos y tipos configurables.
    // ===================== Seed lazy =====================

    /// <summary>Columnas base del tablero PQRS: (Nombre, Color, Orden, EsTerminal, SemanticaLegal).</summary>
    private static readonly (string Nombre, string Color, int Orden, bool Terminal, EstadoPqrsd Semantica)[] EstadosBase = new[]
    {
        ("Recibida", "#94A3B8", 1, false, EstadoPqrsd.Recibida),
        ("En gestión", "#6D4FE3", 2, false, EstadoPqrsd.EnGestion),
        ("Respondida", "#0EA5E9", 3, false, EstadoPqrsd.Respondida),
        ("Cerrada", "#16A34A", 4, true, EstadoPqrsd.Cerrada),
        ("V\u00eda interna agotada", "#DC2626", 5, true, EstadoPqrsd.ViaInternaAgotada),
    };

    /// <summary>Siembra las 5 columnas legales y backfilea EstadoId de los expedientes existentes (una vez).</summary>
    private async Task AsegurarTableroBaseAsync(CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId
            ?? throw new InvalidOperationException("No hay copropiedad activa.");

        if (!await _db.PqrsdEstados.AnyAsync(ct))
        {
            foreach (var (nombre, color, orden, terminal, semantica) in EstadosBase)
            {
                _db.PqrsdEstados.Add(new PqrsdEstado
                {
                    TenantId = tenantId,
                    Nombre = nombre,
                    Color = color,
                    Orden = orden,
                    EsTerminal = terminal,
                    EsBase = true,
                    Activo = true,
                    SemanticaLegal = semantica
                });
            }
            await _db.SaveChangesAsync(ct);

            // Backfill EstadoId por semantica legal para expedientes ya existentes.
            var mapa = await _db.PqrsdEstados.Where(e => e.SemanticaLegal != null)
                .ToDictionaryAsync(e => e.SemanticaLegal!.Value, e => e.Id, ct);
            var pendientes = await _db.PqrsdExpedientes.Where(x => x.EstadoId == null).ToListAsync(ct);
            foreach (var x in pendientes)
                if (mapa.TryGetValue(x.Estado, out var eid)) x.EstadoId = eid;
            if (pendientes.Count > 0) await _db.SaveChangesAsync(ct);
        }

        // Propagacion A&D -> copropiedad (perezosa, idempotente): el NOMBRE y COLOR de las columnas base
        // los manda el catalogo global (pqrsd.estado), salvo override por copropiedad. La SEMANTICA legal y
        // TERMINAL NO se tocan (backbone del motor). El calculo legal sigue leyendo el enum Estado.
        var catEstado = await _db.CatalogoOpciones.AsNoTracking()
            .Where(x => x.Lista == "pqrsd.estado" && x.Activo)
            .Select(x => new { x.Clave, x.Label, x.Color })
            .ToListAsync(ct);
        if (catEstado.Count > 0)
        {
            var porSem = new Dictionary<string, (string Label, string? Color)>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in catEstado) porSem[c.Clave] = (c.Label, c.Color);

            var basesSinOverride = await _db.PqrsdEstados
                .Where(e => e.EsBase && !e.OverrideVisual && e.SemanticaLegal != null).ToListAsync(ct);
            var huboCambio = false;
            foreach (var eb in basesSinOverride)
                if (porSem.TryGetValue("e:" + eb.SemanticaLegal, out var cat))
                {
                    if (!string.IsNullOrWhiteSpace(cat.Label) && eb.Nombre != cat.Label) { eb.Nombre = cat.Label; huboCambio = true; }
                    if (!string.IsNullOrWhiteSpace(cat.Color) && eb.Color != cat.Color) { eb.Color = cat.Color; huboCambio = true; }
                }
            if (huboCambio) await _db.SaveChangesAsync(ct);
        }
    }

    private async Task AsegurarCatalogoBaseAsync(CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId
            ?? throw new InvalidOperationException("No hay copropiedad activa.");

        await AsegurarTableroBaseAsync(ct);

        var hayCats = await _db.PqrsdCategorias.AnyAsync(ct);
        if (!hayCats)
        {
            foreach (var (nombre, orden) in PqrsdCatalogo.CategoriasBase)
            {
                _db.PqrsdCategorias.Add(new PqrsdCategoria
                {
                    TenantId = tenantId,
                    Nombre = nombre,
                    EsPredeterminada = true,
                    Activa = true,
                    Orden = orden
                });
            }
        }

        var hayPlazos = await _db.PqrsdConfiguracionPlazos.AnyAsync(ct);
        if (!hayPlazos)
        {
            foreach (var (tipo, dias, diasInc, urgencia) in PqrsdCatalogo.PlazosBase)
            {
                _db.PqrsdConfiguracionPlazos.Add(new PqrsdConfiguracionPlazo
                {
                    TenantId = tenantId,
                    Tipo = tipo,
                    DiasHabiles = dias,
                    DiasInconformidad = diasInc,
                    NivelUrgencia = urgencia
                });
            }
        }

        if (!hayCats || !hayPlazos) await _db.SaveChangesAsync(ct);

        // Tipos configurables: siembra los 8 tipos legales como base (con Legal mapeado al enum) y
        // backfilea TipoId de los expedientes existentes. El usuario puede crear tipos propios encima.
        var hayTipos = await _db.PqrsdTipos.AnyAsync(ct);
        if (!hayTipos)
        {
            foreach (var (tipo, dias, diasInc, urgencia) in PqrsdCatalogo.PlazosBase)
            {
                _db.PqrsdTipos.Add(new PqrsdTipo
                {
                    TenantId = tenantId,
                    Nombre = TipoNombreBase(tipo),
                    DiasHabiles = dias,
                    DiasInconformidad = diasInc,
                    NivelUrgencia = urgencia,
                    Legal = tipo,
                    EsBase = true,
                    Activo = true,
                    Orden = (int)tipo
                });
            }
            await _db.SaveChangesAsync(ct);

            var mapaTipo = await _db.PqrsdTipos.Where(t => t.EsBase)
                .ToDictionaryAsync(t => t.Legal, t => t.Id, ct);
            var expSinTipo = await _db.PqrsdExpedientes.Where(x => x.TipoId == null).ToListAsync(ct);
            foreach (var x in expSinTipo)
                if (mapaTipo.TryGetValue(x.Tipo, out var tid)) x.TipoId = tid;
            if (expSinTipo.Count > 0) await _db.SaveChangesAsync(ct);
        }

        // Propagacion A&D -> copropiedad (perezosa, idempotente): el plazo base de cada tipo legal lo manda
        // el catalogo GLOBAL (pqrsd.tipo, Meta.plazoDias), SALVO que la copropiedad lo haya overrideado
        // (OverridePlazo=true). El calculo legal sigue leyendo pqrsd_tipos.DiasHabiles (motor intacto): aqui
        // solo se alinea ese valor con el catalogo para los tipos base no-overrideados.
        var catPqrsdTipo = await _db.CatalogoOpciones.AsNoTracking()
            .Where(x => x.Lista == "pqrsd.tipo" && x.Activo)
            .Select(x => new { x.Clave, x.Meta })
            .ToListAsync(ct);
        if (catPqrsdTipo.Count > 0)
        {
            var plazoGlobal = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in catPqrsdTipo)
                if (PlazoDiasDeMeta(c.Meta) is { } d) plazoGlobal[c.Clave] = d;

            var basesSinOverride = await _db.PqrsdTipos.Where(t => t.EsBase && !t.OverridePlazo).ToListAsync(ct);
            var huboCambio = false;
            foreach (var tb in basesSinOverride)
                if (plazoGlobal.TryGetValue("e:" + tb.Legal, out var dias) && tb.DiasHabiles != dias)
                {
                    tb.DiasHabiles = dias;
                    var mir = await _db.PqrsdConfiguracionPlazos.FirstOrDefaultAsync(p => p.Tipo == tb.Legal, ct);
                    if (mir is not null) mir.DiasHabiles = dias;
                    huboCambio = true;
                }
            if (huboCambio) await _db.SaveChangesAsync(ct);
        }

        // Backfill de tildes en los nombres BASE sembrados antes con ASCII (convencion nueva: el texto
        // de cara al usuario lleva acentos). Idempotente y tenant-scoped: tras el rename el WHERE deja de
        // matchear, asi que en llamadas siguientes es un UPDATE de 0 filas.
        await _db.PqrsdCategorias.Where(c => c.EsPredeterminada && c.Nombre == "Administracion")
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Nombre, "Administración"), ct);
        await _db.PqrsdCategorias.Where(c => c.EsPredeterminada && c.Nombre == "Consejo de Administracion")
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Nombre, "Consejo de Administración"), ct);
        await _db.PqrsdTipos.Where(t => t.EsBase && t.Nombre == "Peticion")
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Nombre, "Petición"), ct);
        await _db.PqrsdTipos.Where(t => t.EsBase && t.Nombre == "Felicitacion")
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Nombre, "Felicitación"), ct);
        // Estado base "En gestion" -> "En gestión" (se identifica por su semantica legal, no por el
        // nombre, asi que solo renombra la columna base que sigue con el nombre ASCII por defecto).
        await _db.PqrsdEstados.Where(e => e.EsBase && e.SemanticaLegal == EstadoPqrsd.EnGestion && e.Nombre == "En gestion")
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Nombre, "En gestión"), ct);
        await _db.PqrsdEstados.Where(e => e.EsBase && e.SemanticaLegal == EstadoPqrsd.ViaInternaAgotada && e.Nombre == "Via interna agotada")
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.Nombre, "V\u00eda interna agotada"), ct);
    }

    // Lee "plazoDias" del Meta JSON de una opcion del catalogo pqrsd.tipo (null si falta/invalido).
    private static int? PlazoDiasDeMeta(string? meta)
    {
        if (string.IsNullOrWhiteSpace(meta)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(meta);
            if (doc.RootElement.TryGetProperty("plazoDias", out var p) && p.TryGetInt32(out var d) && d > 0)
                return d;
        }
        catch { /* Meta corrupto: sin plazo global */ }
        return null;
    }

    internal static string TipoNombreBase(TipoPqrsd t) => t switch
    {
        TipoPqrsd.Peticion => "Petición",
        TipoPqrsd.SolicitudDocumentos => "Solicitud de documentos",
        TipoPqrsd.Consulta => "Consulta",
        TipoPqrsd.Queja => "Queja",
        TipoPqrsd.Reclamo => "Reclamo",
        TipoPqrsd.Sugerencia => "Sugerencia",
        TipoPqrsd.Denuncia => "Denuncia",
        TipoPqrsd.Felicitacion => "Felicitación",
        _ => t.ToString()
    };

    // ===================== Calculo de plazo en dias habiles =====================

    /// <summary>Dias habiles entre dos fechas: cuenta (desde, hasta], sin sabados, domingos ni festivos.
    /// Si hasta &lt; desde devuelve el conteo en negativo.</summary>
    internal static int ContarDiasHabilesEntre(DateOnly desde, DateOnly hasta, IReadOnlySet<DateOnly> festivos)
    {
        if (hasta < desde) return -ContarDiasHabilesEntre(hasta, desde, festivos);
        var count = 0;
        var d = desde;
        while (d < hasta)
        {
            d = d.AddDays(1);
            if (d.DayOfWeek != DayOfWeek.Saturday && d.DayOfWeek != DayOfWeek.Sunday && !festivos.Contains(d))
                count++;
        }
        return count;
    }

    private static SemaforoPqrsd CalcularSemaforo(EstadoPqrsd estado, bool tutelaActiva, DateOnly fechaCreacion, DateOnly fechaVencimiento, DateOnly hoy, IReadOnlySet<DateOnly> festivos)
    {
        if (tutelaActiva) return SemaforoPqrsd.TutelaActiva;
        if (estado == EstadoPqrsd.Cerrada || estado == EstadoPqrsd.ViaInternaAgotada) return SemaforoPqrsd.Verde;

        // Si ya vencio sin respuesta -> Negro
        if (hoy > fechaVencimiento) return SemaforoPqrsd.Negro;

        var totalHabiles = ContarDiasHabilesEntre(fechaCreacion, fechaVencimiento, festivos);
        var consumidos = ContarDiasHabilesEntre(fechaCreacion, hoy, festivos);
        var pct = totalHabiles == 0 ? 0 : (double)consumidos / totalHabiles;
        if (pct >= 0.8) return SemaforoPqrsd.Rojo;
        if (pct >= 0.5) return SemaforoPqrsd.Amarillo;
        return SemaforoPqrsd.Verde;
    }

    /// <summary>Mueve el expediente a la columna del tablero cuya semantica legal coincide con el nuevo estado.</summary>
    private async Task SincronizarColumnaLegalAsync(PqrsdExpediente x, EstadoPqrsd nuevoEstado, CancellationToken ct)
    {
        var col = await _db.PqrsdEstados.Where(e => e.SemanticaLegal == nuevoEstado)
            .Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        if (col.HasValue) x.EstadoId = col.Value;
    }

    // ===================== Categorias =====================

    public async Task<IReadOnlyList<PqrsdCategoriaDto>> ListarCategoriasAsync(CancellationToken ct)
    {
        await AsegurarCatalogoBaseAsync(ct);
        return await _db.PqrsdCategorias.AsNoTracking()
            .OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
            .Select(c => new PqrsdCategoriaDto(c.Id, c.Nombre, c.EsPredeterminada, c.Activa, c.Orden, c.Color))
            .ToListAsync(ct);
    }

    public async Task<PqrsdCategoriaDto> CrearCategoriaAsync(CrearCategoriaRequest req, CancellationToken ct)
    {
        await AsegurarCatalogoBaseAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("Nombre obligatorio.");
        var nom = req.Nombre.Trim();
        if (await _db.PqrsdCategorias.AnyAsync(c => c.Nombre.ToLower() == nom.ToLower(), ct))
            throw new InvalidOperationException("Ya existe una categor\u00eda con este nombre.");
        var c = new PqrsdCategoria { Nombre = nom, EsPredeterminada = false, Activa = true, Orden = req.Orden };
        _db.PqrsdCategorias.Add(c);
        await _db.SaveChangesAsync(ct);
        return new PqrsdCategoriaDto(c.Id, c.Nombre, false, true, c.Orden, c.Color);
    }

    public async Task<bool> ActualizarCategoriaAsync(Guid id, ActualizarCategoriaRequest req, CancellationToken ct)
    {
        var c = await _db.PqrsdCategorias.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("Escribe el nombre de la categor\u00eda.");
        var nomCat = req.Nombre.Trim();
        if (await _db.PqrsdCategorias.AnyAsync(q => q.Id != id && q.Nombre.ToLower() == nomCat.ToLower(), ct))
            throw new InvalidOperationException("Ya existe una categor\u00eda con este nombre.");
        if (c.Activa && !req.Activa) await ExigirOtraCategoriaActivaAsync(id, ct);
        c.Nombre = nomCat;
        c.Activa = req.Activa;
        c.Orden = req.Orden;
        c.Color = string.IsNullOrWhiteSpace(req.Color) ? null : req.Color;
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCategoriaAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.PqrsdCategorias.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        if (c.Activa) await ExigirOtraCategoriaActivaAsync(id, ct);
        // RN-12: eliminar no afecta expedientes existentes (la categoria queda en sus FKs aunque sea desactivada)
        // Como tenemos RESTRICT en el FK, mejor solo desactivar si tiene expedientes
        var enUso = await _db.PqrsdExpedientes.AnyAsync(e => e.CategoriaId == id, ct);
        if (enUso)
        {
            c.Activa = false;
            c.UpdatedAt = DateTimeOffset.UtcNow;
        }
        else
        {
            _db.PqrsdCategorias.Remove(c);
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // Sin categorias activas nadie podria radicar (ni por el formulario publico).
    private async Task ExigirOtraCategoriaActivaAsync(Guid id, CancellationToken ct)
    {
        if (!await _db.PqrsdCategorias.AnyAsync(q => q.Id != id && q.Activa, ct))
            throw new InvalidOperationException("Debe quedar al menos una categor\u00eda activa para poder radicar.");
    }
    private async Task ExigirOtroTipoActivoAsync(Guid id, CancellationToken ct)
    {
        if (!await _db.PqrsdTipos.AnyAsync(q => q.Id != id && q.Activo, ct))
            throw new InvalidOperationException("Debe quedar al menos un tipo activo para poder radicar.");
    }

    public async Task<int> RestablecerCategoriasBaseAsync(CancellationToken ct)
    {
        await AsegurarCatalogoBaseAsync(ct);
        int restablecidas = 0;
        foreach (var (nombre, orden) in PqrsdCatalogo.CategoriasBase)
        {
            var existe = await _db.PqrsdCategorias.FirstOrDefaultAsync(c => c.Nombre == nombre, ct);
            if (existe is null)
            {
                _db.PqrsdCategorias.Add(new PqrsdCategoria
                {
                    Nombre = nombre,
                    EsPredeterminada = true,
                    Activa = true,
                    Orden = orden
                });
                restablecidas++;
            }
            else if (!existe.Activa)
            {
                existe.Activa = true;
                existe.UpdatedAt = DateTimeOffset.UtcNow;
                restablecidas++;
            }
        }
        await _db.SaveChangesAsync(ct);
        return restablecidas;
    }

    // ===================== Plazos =====================

    public async Task<IReadOnlyList<PqrsdPlazoDto>> ListarPlazosAsync(CancellationToken ct)
    {
        await AsegurarCatalogoBaseAsync(ct);
        return await _db.PqrsdConfiguracionPlazos.AsNoTracking()
            .OrderBy(p => p.Tipo)
            .Select(p => new PqrsdPlazoDto(p.Tipo, p.DiasHabiles, p.DiasInconformidad, p.NivelUrgencia))
            .ToListAsync(ct);
    }

    public async Task<bool> ActualizarPlazoAsync(TipoPqrsd tipo, ActualizarPlazoRequest req, CancellationToken ct)
    {
        var p = await _db.PqrsdConfiguracionPlazos.FirstOrDefaultAsync(x => x.Tipo == tipo, ct);
        if (p is null) return false;
        req = req with { DiasHabiles = Math.Clamp(req.DiasHabiles, 1, MaxDiasPlazo), DiasInconformidad = Math.Clamp(req.DiasInconformidad, 0, MaxDiasPlazo) };
        p.DiasHabiles = req.DiasHabiles;
        p.DiasInconformidad = req.DiasInconformidad;
        p.NivelUrgencia = req.NivelUrgencia;
        p.UpdatedAt = DateTimeOffset.UtcNow;
        // Sincroniza el tipo base espejo (fuente de verdad de la UI nueva).
        var tb = await _db.PqrsdTipos.FirstOrDefaultAsync(t => t.EsBase && t.Legal == tipo, ct);
        if (tb is not null)
        {
            tb.DiasHabiles = req.DiasHabiles;
            tb.DiasInconformidad = req.DiasInconformidad;
            tb.NivelUrgencia = req.NivelUrgencia;
            tb.OverridePlazo = true;   // la copropiedad fijo su plazo: el catalogo A&D ya no lo pisa.
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ===================== Tipos configurables =====================

    private const int MaxDiasPlazo = 365;

    private static PqrsdTipoDto MapTipo(PqrsdTipo t) => new(
        t.Id, t.Nombre, t.DiasHabiles, t.DiasInconformidad, t.NivelUrgencia, t.Legal, t.EsBase, t.Activo, t.Orden, t.Color);

    public async Task<IReadOnlyList<PqrsdTipoDto>> ListarTiposAsync(bool incluirInactivos, CancellationToken ct)
    {
        await AsegurarCatalogoBaseAsync(ct);
        var q = _db.PqrsdTipos.AsNoTracking().AsQueryable();
        if (!incluirInactivos) q = q.Where(t => t.Activo);
        return await q.OrderBy(t => t.Orden).ThenBy(t => t.Nombre)
            .Select(t => new PqrsdTipoDto(t.Id, t.Nombre, t.DiasHabiles, t.DiasInconformidad, t.NivelUrgencia, t.Legal, t.EsBase, t.Activo, t.Orden, t.Color))
            .ToListAsync(ct);
    }

    public async Task<PqrsdTipoDto> CrearTipoAsync(GuardarTipoPqrsdRequest req, CancellationToken ct)
    {
        await AsegurarCatalogoBaseAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("El nombre del tipo es obligatorio.");
        var nom = req.Nombre.Trim();
        if (await _db.PqrsdTipos.AnyAsync(t => t.Nombre.ToLower() == nom.ToLower(), ct))
            throw new InvalidOperationException("Ya existe un tipo con este nombre.");
        var maxOrden = await _db.PqrsdTipos.AnyAsync(ct) ? await _db.PqrsdTipos.MaxAsync(t => t.Orden, ct) : 0;
        var t = new PqrsdTipo
        {
            Nombre = nom,
            DiasHabiles = Math.Clamp(req.DiasHabiles, 1, MaxDiasPlazo),
            DiasInconformidad = Math.Clamp(req.DiasInconformidad, 0, MaxDiasPlazo),
            NivelUrgencia = req.NivelUrgencia,
            Legal = req.Legal,
            EsBase = false,
            Activo = true,
            Orden = maxOrden + 1
        };
        _db.PqrsdTipos.Add(t);
        await _db.SaveChangesAsync(ct);
        return MapTipo(t);
    }

    public async Task<bool> ActualizarTipoAsync(Guid id, GuardarTipoPqrsdRequest req, CancellationToken ct)
    {
        var t = await _db.PqrsdTipos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return false;
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("El nombre del tipo es obligatorio.");
        var nom = req.Nombre.Trim();
        if (await _db.PqrsdTipos.AnyAsync(x => x.Id != id && x.Nombre.ToLower() == nom.ToLower(), ct))
            throw new InvalidOperationException("Ya existe un tipo con este nombre.");
        t.Nombre = nom;
        t.DiasHabiles = Math.Clamp(req.DiasHabiles, 1, MaxDiasPlazo);
        t.DiasInconformidad = Math.Clamp(req.DiasInconformidad, 0, MaxDiasPlazo);
        t.NivelUrgencia = req.NivelUrgencia;
        t.Color = string.IsNullOrWhiteSpace(req.Color) ? null : req.Color;
        // La conducta legal de los tipos base NO se cambia (protege reserva/comite); los custom si.
        if (!t.EsBase) t.Legal = req.Legal;
        if (req.Activo is bool activo)
        {
            if (t.Activo && !activo) await ExigirOtroTipoActivoAsync(id, ct);
            t.Activo = activo;
        }
        t.UpdatedAt = DateTimeOffset.UtcNow;
        // Mantener el plazo legacy en sync para los tipos base (misma fuente que el semaforo/urgencia).
        if (t.EsBase)
        {
            t.OverridePlazo = true;   // la copropiedad fijo su plazo: el catalogo A&D ya no lo pisa.
            var plazo = await _db.PqrsdConfiguracionPlazos.FirstOrDefaultAsync(p => p.Tipo == t.Legal, ct);
            if (plazo is not null)
            {
                plazo.DiasHabiles = t.DiasHabiles;
                plazo.DiasInconformidad = t.DiasInconformidad;
                plazo.NivelUrgencia = t.NivelUrgencia;
            }
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarTipoAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.PqrsdTipos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return false;
        var enUso = await _db.PqrsdExpedientes.AnyAsync(e => e.TipoId == id, ct);
        if (t.Activo) await ExigirOtroTipoActivoAsync(id, ct);
        // Los tipos base nunca se borran (conducta legal de la Ley 1755): "Desactivar" los saca de las listas de
        // radicacion; las PQRSD que ya los usan los conservan y se pueden reactivar.
        if (t.EsBase || enUso)
        {
            t.Activo = false; // conserva historia
            t.UpdatedAt = DateTimeOffset.UtcNow;
        }
        else
        {
            _db.PqrsdTipos.Remove(t);
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

}
