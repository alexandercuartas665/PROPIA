using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Tareas;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.MiCopropiedad;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Tareas;

// Particion de TareasService por area (clase parcial: comparte _db/_tenantContext/_http/_noti
// y GetUsuarioActualId del archivo principal). Mismo comportamiento.
public partial class TareasService
{
    // CRUD y logica de tareas (creacion, edicion, movimiento, cierre, asignaciones).
    // ===================== Tareas =====================

    public async Task<IReadOnlyList<TareaListaDto>> ListarTareasAsync(
        Guid? estadoId, PrioridadTarea? prioridad, Guid? asignadoPersonaId, Guid? padreId, bool? soloRaiz, string? query,
        CancellationToken ct, Guid? tableroId = null, bool verCerradas = false,
        string? origenCodigo = null, Guid? origenEntidadId = null)
    {
        await AsegurarEstadosBaseAsync(ct);
        // Las tareas CERRADAS desaparecen del tablero activo; solo se ven en la pestana "Cerrados".
        IQueryable<Tarea> q = _db.Tareas.AsNoTracking().Where(t => !t.Eliminada && t.Cerrada == verCerradas);
        if (tableroId.HasValue) q = q.Where(t => t.TableroId == tableroId.Value);
        // Filtro por vinculo de modulo (ej. solo las tareas de un PQRSD concreto).
        if (!string.IsNullOrWhiteSpace(origenCodigo)) q = q.Where(t => t.ModuloOrigenCodigo == origenCodigo);
        if (origenEntidadId.HasValue) q = q.Where(t => t.ModuloOrigenEntidadId == origenEntidadId.Value);
        if (estadoId.HasValue) q = q.Where(t => t.EstadoId == estadoId.Value);
        // Fase 3: el filtro por enum se resuelve contra el BaseValor de la opcion (solo matchea las de fabrica).
        if (prioridad.HasValue) q = q.Where(t => t.PrioridadOpcion != null && t.PrioridadOpcion.BaseValor == (int)prioridad.Value);
        if (asignadoPersonaId.HasValue) q = q.Where(t => t.AsignadoPersonaId == asignadoPersonaId.Value);
        if (padreId.HasValue) q = q.Where(t => t.PadreId == padreId.Value);
        if (soloRaiz == true) q = q.Where(t => t.PadreId == null);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var qn = query.Trim().ToLower();
            q = q.Where(t => t.Titulo.ToLower().Contains(qn) || t.NumeroTarea.ToLower().Contains(qn));
        }

        var rows = await (
            from t in q
            join e in _db.TareasEstados on t.EstadoId equals e.Id
            join p in _db.Personas on t.AsignadoPersonaId equals p.Id into pj
            from p in pj.DefaultIfEmpty()
            join pr in _db.TareasPrioridades on t.PrioridadId equals pr.Id into prj
            from pr in prj.DefaultIfEmpty()
            orderby (pr != null ? pr.Orden : 999), t.FechaVencimiento, t.CreatedAt descending
            select new
            {
                t.Id,
                t.TableroId,
                t.NumeroTarea,
                t.Titulo,
                PrioridadBaseValor = pr == null ? (int?)null : pr.BaseValor,
                t.PrioridadId,
                PrioridadNombre = pr == null ? null : pr.Nombre,
                PrioridadColor = pr == null ? null : pr.Color,
                PrioridadOrden = pr == null ? (int?)null : pr.Orden,
                t.EstadoId,
                EstadoNombre = e.Nombre,
                EstadoColor = e.Color,
                EstadoEsTerminal = e.EsTerminal,
                t.AsignadoPersonaId,
                AsigNombre = p == null ? null : ((p.Nombres ?? "") + " " + (p.Apellidos ?? "")).Trim(),
                t.FechaVencimiento,
                t.FechaInicio,
                t.PadreId,
                t.Progreso,
                t.Color,
                t.EsProyecto,
                t.Valor,
                t.Descripcion,
                t.OrigenTipo,
                t.OrigenReferencia,
                t.ModuloOrigenCodigo,
                t.ModuloOrigenEntidadId,
                t.EstadoDesde,
                t.MotivoCancelacion,
                t.CerradaAt
            }
        ).ToListAsync(ct);

        var ids = rows.Select(r => r.Id).ToList();
        var subs = await _db.Tareas.AsNoTracking().Where(t => !t.Eliminada && t.PadreId != null && ids.Contains(t.PadreId!.Value))
            .GroupBy(t => t.PadreId!.Value).Select(g => new { g.Key, Cant = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Cant, ct);
        var coms = await _db.TareaComentarios.AsNoTracking().Where(c => ids.Contains(c.TareaId))
            .GroupBy(c => c.TareaId).Select(g => new { g.Key, Cant = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Cant, ct);
        var etiquetas = await (
            from a in _db.TareaEtiquetaAsignaciones.AsNoTracking().Where(x => ids.Contains(x.TareaId))
            join e in _db.TareaEtiquetas.AsNoTracking() on a.EtiquetaId equals e.Id
            select new { a.TareaId, Dto = new EtiquetaTareaDto(e.Id, e.Nombre, e.Color, e.Activo, 0, e.TableroId) }
        ).ToListAsync(ct);
        var etiquetasMap = etiquetas.GroupBy(x => x.TareaId).ToDictionary(g => g.Key, g => (IReadOnlyList<EtiquetaTareaDto>)g.Select(x => x.Dto).ToList());

        var camposVals = await _db.TareaCampoValores.AsNoTracking().Where(v => ids.Contains(v.TareaId))
            .Select(v => new { v.TareaId, v.TableroCampoId, v.Valor }).ToListAsync(ct);
        var camposMap = camposVals.GroupBy(x => x.TareaId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<TareaCampoValorDto>)g.Select(x => new TareaCampoValorDto(x.TableroCampoId, x.Valor)).ToList());
        // Campos Formula por tablero (se calculan por tarea: cd: de sus valores + sistema progreso/vence/valor).
        var tableroIdsLista = rows.Where(r => r.TableroId.HasValue).Select(r => r.TableroId!.Value).Distinct().ToList();
        var formulasPorTablero = (await _db.TableroCampos.AsNoTracking()
            .Where(c => c.Activo && c.Tipo == TipoCampoTablero.Formula && tableroIdsLista.Contains(c.TableroId))
            .Select(c => new { c.TableroId, c.Id, c.Opciones }).ToListAsync(ct))
            .GroupBy(c => c.TableroId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<(Guid Id, string? Opciones)>)g.Select(x => (x.Id, x.Opciones)).ToList());
        IReadOnlyList<(Guid Id, string? Opciones)> sinFormulas = Array.Empty<(Guid, string?)>();

        // Responsables (asignado principal + colaboradores) para la vista tabla editable.
        var colabs = await (
            from c in _db.TareaColaboradores.AsNoTracking().Where(c => ids.Contains(c.TareaId))
            join p in _db.Personas.AsNoTracking() on c.PersonaId equals p.Id
            select new { c.TareaId, c.PersonaId, Nombre = ((p.Nombres ?? "") + " " + (p.Apellidos ?? "")).Trim() }
        ).ToListAsync(ct);
        var colabsMap = colabs.GroupBy(x => x.TareaId).ToDictionary(g => g.Key, g => g.ToList());

        // De que caso viene cada tarea emitida por PQRSD (el numero de radicado).
        var casosIds = rows.Where(r => r.ModuloOrigenCodigo == OrigenModulo.Pqrsd && r.ModuloOrigenEntidadId.HasValue)
            .Select(r => r.ModuloOrigenEntidadId!.Value).Distinct().ToList();
        var casos = casosIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.PqrsdExpedientes.AsNoTracking().Where(x => casosIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.NumeroRadicado, ct);

        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        return rows.Select(r =>
        {
            var resp = new List<ResponsableMiniDto>();
            if (r.AsignadoPersonaId is Guid ap) resp.Add(new ResponsableMiniDto(ap, r.AsigNombre ?? "", null));
            if (colabsMap.TryGetValue(r.Id, out var cs)) resp.AddRange(cs.Select(c => new ResponsableMiniDto(c.PersonaId, c.Nombre, null)));
            return new TareaListaDto(
                r.Id, r.NumeroTarea, r.Titulo, EnumDeBaseValor(r.PrioridadBaseValor), r.EstadoId, r.EstadoNombre, r.EstadoColor, r.EstadoEsTerminal,
                r.AsignadoPersonaId, r.AsigNombre,
                r.FechaVencimiento,
                !r.EstadoEsTerminal && r.FechaVencimiento.HasValue && r.FechaVencimiento.Value < hoy,
                r.PadreId,
                subs.GetValueOrDefault(r.Id, 0),
                coms.GetValueOrDefault(r.Id, 0),
                etiquetasMap.GetValueOrDefault(r.Id, new List<EtiquetaTareaDto>()),
                r.Progreso, r.Color, r.EsProyecto, r.Valor, r.FechaInicio,
                ConFormulasTarea(camposMap.GetValueOrDefault(r.Id), r.Progreso, r.FechaVencimiento, r.Valor, r.TableroId is Guid _tid && formulasPorTablero.TryGetValue(_tid, out var _fl) ? _fl : sinFormulas),
                resp, r.Descripcion, r.OrigenTipo, r.OrigenReferencia, r.EstadoDesde,
                r.MotivoCancelacion, r.CerradaAt,
                ModuloOrigenCodigo: r.ModuloOrigenCodigo,
                PrioridadId: r.PrioridadId,
                PrioridadNombre: r.PrioridadNombre,
                PrioridadColor: r.PrioridadColor,
                PrioridadOrden: r.PrioridadOrden,
                ModuloOrigenTexto: r.ModuloOrigenCodigo == OrigenModulo.Pqrsd && r.ModuloOrigenEntidadId is { } casoId ? casos.GetValueOrDefault(casoId) : null);
        }).ToList();
    }

    public async Task<TareaDetalleDto?> GetTareaAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.Tareas.AsNoTracking()
            .Include(x => x.Estado)
            .Include(x => x.PrioridadOpcion)
            .Include(x => x.AsignadoPersona)
            .Include(x => x.SolicitantePersona)
            .Include(x => x.Padre)
            .Include(x => x.CopiaDe)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return null;

        var etiquetasIds = await _db.TareaEtiquetaAsignaciones.AsNoTracking()
            .Where(a => a.TareaId == id).Select(a => a.EtiquetaId).ToListAsync(ct);
        var etiquetas = await _db.TareaEtiquetas.AsNoTracking()
            .Where(e => etiquetasIds.Contains(e.Id))
            .Select(e => new EtiquetaTareaDto(e.Id, e.Nombre, e.Color, e.Activo, 0, e.TableroId))
            .ToListAsync(ct);

        var subtareas = await ListarTareasAsync(null, null, null, id, null, null, ct);

        var comentariosRaw = await _db.TareaComentarios.AsNoTracking()
            .Where(c => c.TareaId == id)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new { c.Id, c.AutorUsuarioId, c.Texto, c.CreatedAt })
            .ToListAsync(ct);

        // Resolver nombre del autor (best-effort) via usuario -> persona.
        var autorIds = comentariosRaw.Select(c => c.AutorUsuarioId).Distinct().ToList();
        var usuariosAutor = await _db.Users.AsNoTracking()
            .Where(u => autorIds.Contains(u.Id))
            .Select(u => new { u.Id, u.PersonaId })
            .ToListAsync(ct);
        var personaAutorIds = usuariosAutor.Where(u => u.PersonaId.HasValue)
            .Select(u => u.PersonaId!.Value).Distinct().ToList();
        var personasAutor = await _db.Personas.AsNoTracking()
            .Where(p => personaAutorIds.Contains(p.Id))
            .Select(p => new { p.Id, Nombre = (((p.Nombres ?? "") + " " + (p.Apellidos ?? "")).Trim()) })
            .ToDictionaryAsync(p => p.Id, p => p.Nombre, ct);

        string? ResolverAutorComentario(Guid uid)
        {
            var u = usuariosAutor.FirstOrDefault(x => x.Id == uid);
            if (u?.PersonaId is Guid pid && personasAutor.TryGetValue(pid, out var n) && !string.IsNullOrWhiteSpace(n))
                return n;
            return null;
        }

        var comentarios = comentariosRaw
            .Select(c => new TareaComentarioDto(c.Id, c.AutorUsuarioId, c.Texto, c.CreatedAt, ResolverAutorComentario(c.AutorUsuarioId)))
            .ToList();

        var historial = await _db.TareaHistorial.AsNoTracking()
            .Where(h => h.TareaId == id)
            .OrderByDescending(h => h.OcurridoAt)
            .Take(50)
            .Select(h => new TareaHistorialDto(h.TipoEvento, h.Descripcion, h.RealizadoPorUsuarioId, h.OcurridoAt))
            .ToListAsync(ct);

        var colabs = await (
            from c in _db.TareaColaboradores.AsNoTracking().Where(c => c.TareaId == id)
            join p in _db.Personas.AsNoTracking() on c.PersonaId equals p.Id
            select new TareaColaboradorDto(c.Id, p.Id, ((p.Nombres ?? "") + " " + (p.Apellidos ?? "")).Trim())
        ).ToListAsync(ct);

        var adjuntosRaw = await _db.TareaAdjuntos.AsNoTracking()
            .Where(a => a.TareaId == id)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new { a.Id, a.Nombre, a.Url, a.CreatedBy, a.CreatedAt, a.Texto })
            .ToListAsync(ct);
        // Resolver "subido por" (best-effort) via usuario -> persona, igual que los comentarios.
        var adjUserIds = adjuntosRaw.Where(a => a.CreatedBy.HasValue).Select(a => a.CreatedBy!.Value).Distinct().ToList();
        var adjUsuarios = await _db.Users.AsNoTracking()
            .Where(u => adjUserIds.Contains(u.Id))
            .Select(u => new { u.Id, u.PersonaId })
            .ToListAsync(ct);
        var adjPersonaIds = adjUsuarios.Where(u => u.PersonaId.HasValue).Select(u => u.PersonaId!.Value).Distinct().ToList();
        var adjPersonas = await _db.Personas.AsNoTracking()
            .Where(p => adjPersonaIds.Contains(p.Id))
            .Select(p => new { p.Id, Nombre = (((p.Nombres ?? "") + " " + (p.Apellidos ?? "")).Trim()) })
            .ToDictionaryAsync(p => p.Id, p => p.Nombre, ct);
        string? ResolverSubidoPor(Guid? uid)
        {
            if (uid is not Guid u) return null;
            var usr = adjUsuarios.FirstOrDefault(x => x.Id == u);
            if (usr?.PersonaId is Guid pid && adjPersonas.TryGetValue(pid, out var n) && !string.IsNullOrWhiteSpace(n)) return n;
            return null;
        }
        var adjuntos = adjuntosRaw
            .Select(a => new TareaAdjuntoDto(a.Id, a.Nombre, a.Url, ResolverSubidoPor(a.CreatedBy), a.CreatedAt, a.CreatedBy, a.Texto))
            .ToList();

        var checklist = await _db.TareaSubtareas.AsNoTracking()
            .Where(s => s.TareaId == id)
            .OrderBy(s => s.Orden)
            .Select(s => new SubtareaCheckDto(s.Id, s.Titulo, s.Hecho, s.Orden))
            .ToListAsync(ct);

        var camposValoresBase = await _db.TareaCampoValores.AsNoTracking()
            .Where(v => v.TareaId == id)
            .Select(v => new TareaCampoValorDto(v.TableroCampoId, v.Valor))
            .ToListAsync(ct);
        var formulaDefsTarea = (await _db.TableroCampos.AsNoTracking()
            .Where(c => c.Activo && c.Tipo == TipoCampoTablero.Formula && c.TableroId == t.TableroId)
            .Select(c => new { c.Id, c.Opciones }).ToListAsync(ct)).Select(d => (d.Id, d.Opciones)).ToList();
        var camposValores = ConFormulasTarea(camposValoresBase, t.Progreso, t.FechaVencimiento, t.Valor, formulaDefsTarea);

        // Traza: copias hechas a partir de esta tarea (copias independientes, no subtareas).
        // Fase 3: se materializa a anonimo (con la opcion de prioridad unida) y se mapea en memoria para
        // derivar el enum legacy y poblar nombre/color/orden de la opcion (antes iban null).
        var copiasRows = await (
            from c in _db.Tareas.AsNoTracking().Where(c => c.CopiaDeTareaId == id && !c.Eliminada)
            join e in _db.TareasEstados on c.EstadoId equals e.Id
            join pr in _db.TareasPrioridades on c.PrioridadId equals pr.Id into prj
            from pr in prj.DefaultIfEmpty()
            orderby c.CreatedAt
            select new
            {
                c.Id,
                c.NumeroTarea,
                c.Titulo,
                PrioridadBaseValor = pr == null ? (int?)null : pr.BaseValor,
                c.EstadoId,
                EstadoNombre = e.Nombre,
                EstadoColor = e.Color,
                EstadoEsTerminal = e.EsTerminal,
                c.AsignadoPersonaId,
                c.FechaVencimiento,
                c.PadreId,
                c.Progreso,
                c.Color,
                c.EsProyecto,
                c.Valor,
                c.FechaInicio,
                c.OrigenTipo,
                c.OrigenReferencia,
                c.EstadoDesde,
                c.MotivoCancelacion,
                c.CerradaAt,
                c.ModuloOrigenCodigo,
                c.PrioridadId,
                PrioridadNombre = pr == null ? null : pr.Nombre,
                PrioridadColor = pr == null ? null : pr.Color,
                PrioridadOrden = pr == null ? (int?)null : pr.Orden
            }
        ).ToListAsync(ct);
        var copias = copiasRows.Select(c => new TareaListaDto(
                c.Id, c.NumeroTarea, c.Titulo, EnumDeBaseValor(c.PrioridadBaseValor), c.EstadoId, c.EstadoNombre, c.EstadoColor, c.EstadoEsTerminal,
                c.AsignadoPersonaId, null, c.FechaVencimiento, false, c.PadreId, 0, 0,
                new List<EtiquetaTareaDto>(), c.Progreso, c.Color, c.EsProyecto, c.Valor, c.FechaInicio,
                null, null, null, c.OrigenTipo, c.OrigenReferencia, c.EstadoDesde, c.MotivoCancelacion, c.CerradaAt,
                null, null, c.ModuloOrigenCodigo, c.PrioridadId, c.PrioridadNombre, c.PrioridadColor, c.PrioridadOrden))
            .ToList();

        var asigNombre = t.AsignadoPersona is null ? null
            : ((t.AsignadoPersona.Nombres ?? "") + " " + (t.AsignadoPersona.Apellidos ?? "")).Trim();
        var solNombre = t.SolicitantePersona is null ? null
            : ((t.SolicitantePersona.Nombres ?? "") + " " + (t.SolicitantePersona.Apellidos ?? "")).Trim();
        var estadoDto = new EstadoTareaDto(t.Estado!.Id, t.Estado.Nombre, t.Estado.Color, t.Estado.Orden, t.Estado.EsTerminal, t.Estado.EsBase, t.Estado.Activo);

        var caso = t.ModuloOrigenCodigo == OrigenModulo.Pqrsd && t.ModuloOrigenEntidadId is { } casoId
            ? await _db.PqrsdExpedientes.AsNoTracking().Where(x => x.Id == casoId).Select(x => x.NumeroRadicado).FirstOrDefaultAsync(ct)
            : null;

        return new TareaDetalleDto(
            t.Id, t.NumeroTarea, t.Titulo, t.Descripcion, EnumDeOpcion(t.PrioridadOpcion),
            estadoDto, t.AsignadoPersonaId, asigNombre,
            t.FechaInicio, t.FechaVencimiento, t.FechaCompletada,
            t.PadreId, t.Padre?.Titulo, t.Origen, t.ModuloOrigenCodigo, t.ModuloOrigenEntidadId,
            t.CreatedAt, t.CreadoPorUsuarioId,
            etiquetas, subtareas, comentarios, historial, colabs,
            t.Color, t.EsProyecto, t.Valor, t.Progreso, t.HoraInicio, t.HoraFin,
            t.OrigenTipo, t.OrigenReferencia, t.TableroId, adjuntos, checklist, camposValores,
            t.CopiaDeTareaId, t.CopiaDe?.NumeroTarea, t.CopiaDe?.Titulo, copias,
            t.SolicitantePersonaId, string.IsNullOrWhiteSpace(solNombre) ? null : solNombre,
            t.PrioridadId, t.PrioridadOpcion?.Nombre, t.PrioridadOpcion?.Color, t.PrioridadOpcion?.Orden, caso);
    }

    // T-10 (RN-01): namespace (classid) fijo del advisory lock del consecutivo de Tareas, para que
    // pg_advisory_xact_lock por (tenant, anio) no colisione con otros advisory locks del sistema.
    private const int LockClassNumeroTarea = 21000010;

    private async Task<string> GenerarNumeroAsync(CancellationToken ct)
    {
        var year = DateTime.UtcNow.Year;
        var prefijo = $"T-{year}-";
        // T-10 (RN-01): sin serializar, dos creaciones concurrentes leen el mismo max y calculan el mismo
        // max+1; la segunda choca con el UNIQUE (tenant_id, numero_tarea) y revienta con 500. Un lock
        // transaccional por (tenant, anio) serializa leer-el-max e insertar dentro de la MISMA transaccion
        // (se libera solo al COMMIT/ROLLBACK). Usa las dos partes int de pg_advisory_xact_lock(int, int):
        // classid fijo del modulo + objid = hashtext(tenant actual + anio). EXIGE que el llamador tenga una
        // transaccion abierta (crear/duplicar/copiar la abren); sin ella el lock se liberaria de inmediato.
        await _db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock({0}, hashtext(COALESCE(current_setting('app.tenant_id', true), '') || ':' || {1}))",
            new object[] { LockClassNumeroTarea, year.ToString() }, ct);
        var ultimos = await _db.Tareas.AsNoTracking()
            .Where(t => t.NumeroTarea.StartsWith(prefijo))
            .Select(t => t.NumeroTarea)
            .ToListAsync(ct);
        int max = 0;
        foreach (var n in ultimos)
        {
            if (int.TryParse(n.Substring(prefijo.Length), out var s) && s > max) max = s;
        }
        return $"{prefijo}{(max + 1):D4}";
    }

    // T-06 (spec 2.10 seccion 21): validaciones basicas del titulo. Empty -> obligatorio; 3..200 caracteres
    // (la columna es HasMaxLength(200): un titulo mas largo reventaba en 500). Se usa en todos los caminos.
    private static void ValidarTitulo(string? titulo)
    {
        if (string.IsNullOrWhiteSpace(titulo)) throw new InvalidOperationException("Titulo obligatorio.");
        var t = titulo.Trim();
        if (t.Length < 3) throw new InvalidOperationException("El titulo debe tener al menos 3 caracteres.");
        if (t.Length > 200) throw new InvalidOperationException("El titulo no puede superar 200 caracteres.");
    }

    // T-06: validaciones de una tarea. Se aplican en crear, actualizar, inline y copiar; el job de
    // programaciones (archivo de YUNQUE) las hereda al llamar CrearTareaAsync. Antes solo se validaba
    // que el titulo no fuera vacio: un titulo largo, una descripcion > 4000, una fecha de vencimiento
    // anterior a la de inicio o una prioridad fuera de rango terminaban en DbUpdateException -> 500.
    private static void ValidarTarea(string? titulo, string? descripcion, DateOnly? fechaInicio,
        DateOnly? fechaVencimiento, PrioridadTarea prioridad)
    {
        ValidarTitulo(titulo);
        if (descripcion is { Length: > 4000 })
            throw new InvalidOperationException("La descripcion no puede superar 4000 caracteres.");
        if (fechaInicio is { } fi && fechaVencimiento is { } fv && fv < fi)
            throw new InvalidOperationException("La fecha de vencimiento no puede ser anterior a la de inicio.");
        if (!Enum.IsDefined(typeof(PrioridadTarea), prioridad))
            throw new InvalidOperationException("Prioridad invalida.");
    }

    // Fase 3: la prioridad vive en la opcion del tablero. Para los contratos que aun exponen el enum
    // (TareaListaDto/TareaDetalleDto.Prioridad, MCP, tests) se deriva un enum "equivalente" desde el
    // BaseValor de la opcion: las 4 de fabrica mapean a su enum; una prioridad personalizada cae a Normal.
    private static PrioridadTarea EnumDeBaseValor(int? baseValor)
        => baseValor is int bv && Enum.IsDefined(typeof(PrioridadTarea), bv) ? (PrioridadTarea)bv : PrioridadTarea.Normal;
    private static PrioridadTarea EnumDeOpcion(TareaPrioridad? op) => EnumDeBaseValor(op?.BaseValor);

    public async Task<TareaDetalleDto> CrearTareaAsync(CrearTareaRequest req, CancellationToken ct)
    {
        ValidarTarea(req.Titulo, req.Descripcion, req.FechaInicio, req.FechaVencimiento, req.Prioridad);
        // T-02: la persona debe ser de esta copropiedad. Se valida ANTES de crear nada.
        await ValidarPersonaDelTenantAsync(req.AsignadoPersonaId, "asignado", ct);
        await ValidarPersonaDelTenantAsync(req.SolicitantePersonaId, "solicitante", ct);
        // H-1 (T-02): el modal de tarjeta manda los responsables por ResponsablePersonaIds (con
        // AsignadoPersonaId=null). El primero queda de asignado y el resto de colaboradores, asi que
        // TODOS deben ser de la copropiedad. Se validan ANTES de tocar nada.
        if (req.ResponsablePersonaIds is not null)
            foreach (var pid in req.ResponsablePersonaIds)
                await ValidarPersonaDelTenantAsync(pid, "responsables", ct);
        await AsegurarEstadosBaseAsync(ct);

        // Tablero destino: el de la tarea padre si se hereda, el indicado, o el "General".
        Guid? tableroId = req.TableroId;
        if (req.PadreId.HasValue)
        {
            var padre = await _db.Tareas.AsNoTracking().Where(t => t.Id == req.PadreId.Value)
                .Select(t => new { t.TableroId }).FirstOrDefaultAsync(ct);
            if (padre is null) throw new InvalidOperationException("Tarea padre no encontrada.");
            tableroId ??= padre.TableroId;
        }
        tableroId ??= await AsegurarTableroGeneralAsync(ct);

        Guid estadoId;
        if (req.EstadoId.HasValue)
        {
            estadoId = req.EstadoId.Value;
            if (!await _db.TareasEstados.AnyAsync(e => e.Id == estadoId, ct))
                throw new InvalidOperationException("Estado invalido.");
            await RechazarEstadoTerminalAlCrearAsync(estadoId, ct);
        }
        else
        {
            // Primera columna ABIERTA del tablero, o la base Pendiente como respaldo.
            estadoId = await PrimerEstadoNoTerminalAsync(tableroId, ct);
        }

        // Responsables: el primero es el asignado principal; el resto son colaboradores.
        var responsables = req.ResponsablePersonaIds?.Where(x => x != Guid.Empty).Distinct().ToList();
        var asignado = responsables is { Count: > 0 } ? responsables[0] : req.AsignadoPersonaId;

        // Solicitante: por defecto el usuario que crea (su persona del directorio); editable con el selector.
        var uidActual = GetUsuarioActualId();
        var solicitante = req.SolicitantePersonaId;
        if (solicitante is null && uidActual != Guid.Empty)
            solicitante = await _db.Users.AsNoTracking().Where(u => u.Id == uidActual).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);

        // H-1 (T-02): la tarea y todo lo suyo (etiquetas, colaboradores, checklist, campos, historial)
        // van en UNA transaccion. Antes eran saves sueltos: si fallaba un colaborador, la tarea quedaba
        // igual insertada. La notificacion al asignado se manda DESPUES del commit.
        // T-10: la transaccion tambien envuelve GenerarNumeroAsync (toma el advisory lock del consecutivo),
        // asi generar el numero e insertar la tarea quedan serializados por (tenant, anio).
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var numero = await GenerarNumeroAsync(ct);
        // Fase 2/3: resuelve la opcion de prioridad del tablero (PrioridadId explicito, o el enum -> base).
        var (prioOpId, _) = await ResolverPrioridadAsync(tableroId, req.PrioridadId, req.Prioridad, ct);
        var t = new Tarea
        {
            NumeroTarea = numero,
            TableroId = tableroId,
            Titulo = req.Titulo.Trim(),
            Descripcion = req.Descripcion?.Trim(),
            PrioridadId = prioOpId,
            EstadoId = estadoId,
            AsignadoPersonaId = asignado,
            SolicitantePersonaId = solicitante,
            FechaInicio = req.FechaInicio,
            FechaVencimiento = req.FechaVencimiento,
            PadreId = req.PadreId,
            // Si el request trae vinculo de modulo (ej. creada desde un PQRSD), nace como ModuloExterno.
            Origen = string.IsNullOrWhiteSpace(req.ModuloOrigenCodigo) ? OrigenTarea.Manual : OrigenTarea.ModuloExterno,
            Color = req.Color,
            EsProyecto = req.EsProyecto,
            Valor = req.Valor,
            HoraInicio = req.HoraInicio,
            HoraFin = req.HoraFin,
            OrigenTipo = string.IsNullOrWhiteSpace(req.OrigenTipo) ? null : req.OrigenTipo,
            OrigenReferencia = string.IsNullOrWhiteSpace(req.OrigenReferencia) ? null : req.OrigenReferencia,
            OrigenEntidadId = req.OrigenEntidadId,
            ModuloOrigenCodigo = string.IsNullOrWhiteSpace(req.ModuloOrigenCodigo) ? null : req.ModuloOrigenCodigo,
            ModuloOrigenEntidadId = req.ModuloOrigenEntidadId,
            CreadoPorUsuarioId = GetUsuarioActualId()
        };
        _db.Tareas.Add(t);
        await _db.SaveChangesAsync(ct);

        if (req.EtiquetaIds is { Count: > 0 })
        {
            foreach (var eid in req.EtiquetaIds.Distinct())
            {
                if (await _db.TareaEtiquetas.AnyAsync(e => e.Id == eid, ct))
                    _db.TareaEtiquetaAsignaciones.Add(new TareaEtiquetaAsignacion { TareaId = t.Id, EtiquetaId = eid });
            }
            await _db.SaveChangesAsync(ct);
        }

        if (responsables is { Count: > 1 })
        {
            foreach (var pid in responsables.Skip(1))
                _db.TareaColaboradores.Add(new TareaColaborador { TareaId = t.Id, PersonaId = pid });
            await _db.SaveChangesAsync(ct);
        }

        await ReemplazarChecklistAsync(t.Id, req.Checklist, ct);
        await ReemplazarCamposValoresAsync(t.Id, req.CamposValores, ct);

        await RegistrarHistorial(t.Id, TipoEventoTarea.Creada, $"Tarea creada con prioridad {req.Prioridad}", null, new { titulo = t.Titulo, prioridad = req.Prioridad.ToString() }, ct);
        await _db.SaveChangesAsync(ct);

        // Si es subtarea, el padre ahora se vuelve derivado: recalcular su progreso.
        if (req.PadreId.HasValue) await RecomputarProgresoAncestrosAsync(req.PadreId, ct);

        await tx.CommitAsync(ct);

        // Notificar al responsable asignado (todos sus canales configurados). Va tras el commit.
        if (asignado is { } asigNuevo)
            await _noti.EnviarEventoUsuarioAsync(asigNuevo, $"Tarea asignada: {t.NumeroTarea}",
                $"Te asignaron la tarea {t.NumeroTarea} - {t.Titulo}", "2.10", t.Id,
                _tenantContext.CurrentTenantId, PrioridadNotificacion.Normal, ct);

        return (await GetTareaAsync(t.Id, ct))!;
    }

    public async Task<bool> ActualizarTareaAsync(Guid id, ActualizarTareaRequest req, CancellationToken ct)
    {
        var t = await _db.Tareas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return false;
        // T-06: mismas validaciones que al crear.
        ValidarTarea(req.Titulo, req.Descripcion, req.FechaInicio, req.FechaVencimiento, req.Prioridad);
        // T-02 / T-1: solo re-validar pertenencia al Directorio cuando el responsable CAMBIA. Un PUT (MERGE)
        // que reenvia el mismo asignado/solicitante que ya tiene la tarea no debe re-rechazarlo: al crear, el
        // solicitante por defecto (la persona del usuario que crea; p.ej. un admin que no esta vinculado en
        // el Directorio) se fija sin exigir ese vinculo, asi que re-validarlo en cada edicion impedia editar
        // la tarea (bug T-1 de la auditoria). Al cambiarlo a una persona distinta si se exige el vinculo.
        if (req.AsignadoPersonaId != t.AsignadoPersonaId)
            await ValidarPersonaDelTenantAsync(req.AsignadoPersonaId, "asignado", ct);
        if (req.SolicitantePersonaId != t.SolicitantePersonaId)
            await ValidarPersonaDelTenantAsync(req.SolicitantePersonaId, "solicitante", ct);

        // T-03: el estado se resuelve y valida ANTES de tocar nada. Este PUT no cierra tareas:
        // cerrar exige motivo y va por PUT /api/tareas/{id}/estado, que es el camino que ya usa la
        // UI. Antes se llamaba a CambiarEstadoAsync con motivo null y DESPUES de haber guardado, asi
        // que mover a un estado terminal reventaba con la edicion ya escrita a medias.
        TareaEstado? nuevoEstado = null;
        if (req.EstadoId is { } eid && eid != Guid.Empty && eid != t.EstadoId)
        {
            nuevoEstado = await _db.TareasEstados.FirstOrDefaultAsync(e => e.Id == eid, ct)
                ?? throw new InvalidOperationException("Estado destino invalido.");
            if (nuevoEstado.EsTerminal)
                throw new InvalidOperationException(
                    "Para cerrar una tarea usa el cambio de estado, que pide el motivo de cierre.");
        }

        // T-03: la existencia del solicitante tambien se comprueba aqui (antes se validaba mas
        // abajo, cuando ya se habian escrito los demas campos).
        if (req.SolicitantePersonaId is { } spidChk && spidChk != t.SolicitantePersonaId
            && !await _db.Personas.AsNoTracking().AnyAsync(p => p.Id == spidChk, ct))
            throw new InvalidOperationException("La persona solicitante no existe.");

        var prevAsig = t.AsignadoPersonaId;
        var prevFv = t.FechaVencimiento;
        var prevPrioId = t.PrioridadId;
        var prevProyecto = t.EsProyecto;

        // Responsables: el primero es el asignado principal; el resto son colaboradores.
        var responsables = req.ResponsablePersonaIds?.Where(x => x != Guid.Empty).Distinct().ToList();
        var asignado = responsables is not null
            ? (responsables.Count > 0 ? responsables[0] : (Guid?)null)
            : req.AsignadoPersonaId;

        // H-1 (T-02): el modal manda responsables por ResponsablePersonaIds; el primero queda de
        // asignado y el resto de colaboradores. Se validan TODOS antes del primer save.
        if (responsables is not null)
            foreach (var pid in responsables)
                await ValidarPersonaDelTenantAsync(pid, "responsables", ct);

        t.Titulo = req.Titulo.Trim();
        t.Descripcion = req.Descripcion?.Trim();
        // Fase 2/3: resuelve la opcion de prioridad del tablero (PrioridadId explicito, o el enum -> base).
        var (prioOpIdU, _) = await ResolverPrioridadAsync(t.TableroId, req.PrioridadId, req.Prioridad, ct);
        t.PrioridadId = prioOpIdU;
        t.AsignadoPersonaId = asignado;
        t.FechaInicio = req.FechaInicio;
        t.FechaVencimiento = req.FechaVencimiento;
        t.Color = req.Color;
        t.EsProyecto = req.EsProyecto;
        t.Valor = req.Valor;
        if (req.Progreso.HasValue) t.Progreso = Math.Clamp(req.Progreso.Value, 0, 100);
        t.HoraInicio = req.HoraInicio;
        t.HoraFin = req.HoraFin;
        t.OrigenTipo = string.IsNullOrWhiteSpace(req.OrigenTipo) ? null : req.OrigenTipo;
        t.OrigenReferencia = string.IsNullOrWhiteSpace(req.OrigenReferencia) ? null : req.OrigenReferencia;
        // OrigenEntidadId: solo se sobreescribe si el request lo trae (null en edicion = conservar).
        if (req.OrigenEntidadId.HasValue) t.OrigenEntidadId = req.OrigenEntidadId;
        // Solicitante (opcional): solo se cambia si viene en el request y es distinto (validado arriba).
        if (req.SolicitantePersonaId is { } spid && spid != t.SolicitantePersonaId)
            t.SolicitantePersonaId = spid;
        t.UpdatedAt = DateTimeOffset.UtcNow;

        if (prevPrioId != prioOpIdU)
        {
            await RegistrarHistorial(t.Id, TipoEventoTarea.PrioridadCambiada, "Prioridad cambiada",
                new { prev = prevPrioId }, new { nuevo = prioOpIdU }, ct);
        }
        if (prevAsig != asignado)
        {
            await RegistrarHistorial(t.Id, TipoEventoTarea.AsignacionCambiada,
                asignado is null ? "Responsable removido" : "Responsable cambiado",
                new { prev = prevAsig }, new { nuevo = asignado }, ct);
        }
        if (prevFv != req.FechaVencimiento)
        {
            await RegistrarHistorial(t.Id, TipoEventoTarea.FechaCambiada, "Fecha de vencimiento actualizada",
                new { prev = prevFv?.ToString("yyyy-MM-dd") }, new { nuevo = req.FechaVencimiento?.ToString("yyyy-MM-dd") }, ct);
        }
        if (!prevProyecto && req.EsProyecto)
        {
            await RegistrarHistorial(t.Id, TipoEventoTarea.Actualizada, "Marcada como proyecto", null, null, ct);
        }
        // T-03: de aqui al commit todo es UNA sola unidad. Antes eran cuatro SaveChanges sueltos,
        // asi que un fallo a mitad (estado invalido, checklist mala) dejaba la tarea con unos campos
        // nuevos y otros viejos. Ahora o se guarda todo o no se guarda nada.
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Estado: mismas reglas que CambiarEstado, porque es la misma funcion.
        if (nuevoEstado is not null)
            await AplicarCambioEstadoAsync(t, nuevoEstado, null, null, null, ct);

        await _db.SaveChangesAsync(ct);

        // Colaboradores (reemplazo total) cuando se envian responsables.
        if (responsables is not null)
        {
            await _db.TareaColaboradores.Where(c => c.TareaId == id).ExecuteDeleteAsync(ct);
            foreach (var pid in responsables.Skip(1))
                _db.TareaColaboradores.Add(new TareaColaborador { TareaId = id, PersonaId = pid });
            await _db.SaveChangesAsync(ct);
        }

        // Checklist (reemplazo total) cuando se envia.
        if (req.Checklist is not null)
            await ReemplazarChecklistAsync(id, req.Checklist, ct);

        // Valores de campos personalizados (upsert) cuando se envian.
        if (req.CamposValores is not null)
            await ReemplazarCamposValoresAsync(id, req.CamposValores, ct);

        // El progreso del padre se deriva del de sus hijas; solo hace falta si el estado cambio.
        if (nuevoEstado is not null)
            await RecomputarProgresoAncestrosAsync(t.PadreId, ct);

        await tx.CommitAsync(ct);

        // Notificar al nuevo responsable si cambio la asignacion (todos sus canales). Va DESPUES del
        // commit a proposito: antes se enviaba en medio de la escritura, asi que se podia avisar de
        // una asignacion que luego no quedaba guardada.
        if (prevAsig != asignado && asignado is { } nuevoAsig)
            await _noti.EnviarEventoUsuarioAsync(nuevoAsig, $"Tarea asignada: {t.NumeroTarea}",
                $"Te asignaron la tarea {t.NumeroTarea} - {t.Titulo}", "2.10", t.Id,
                _tenantContext.CurrentTenantId, PrioridadNotificacion.Normal, ct);

        return true;
    }

    public async Task<bool> ActualizarCampoInlineAsync(Guid id, InlineUpdateTareaRequest req, CancellationToken ct)
    {
        var t = await _db.Tareas.FirstOrDefaultAsync(x => x.Id == id && !x.Eliminada, ct);
        if (t is null) return false;
        switch ((req.Campo ?? "").Trim().ToLowerInvariant())
        {
            case "titulo":
                ValidarTitulo(req.Texto);   // T-06: 3..200
                t.Titulo = req.Texto!.Trim();
                break;
            case "descripcion":
                if (req.Texto is { Length: > 4000 }) throw new InvalidOperationException("La descripcion no puede superar 4000 caracteres.");
                t.Descripcion = string.IsNullOrWhiteSpace(req.Texto) ? null : req.Texto.Trim();
                break;
            case "valor":
                t.Valor = req.Numero;
                break;
            case "prioridad":
                // Fase 2: el valor es el Id de la OPCION de prioridad del tablero (Guid). Compat: tambien acepta el enum.
                Guid? opId = req.Guids is { Count: > 0 } ? req.Guids[0] : (Guid.TryParse(req.Texto, out var gop) ? gop : (Guid?)null);
                if (opId is Guid pOpId)
                {
                    var op = await _db.TareasPrioridades.FirstOrDefaultAsync(x => x.Id == pOpId, ct);
                    if (op is null || (t.TableroId is Guid tb && op.TableroId != tb)) throw new InvalidOperationException("Prioridad invalida.");
                    t.PrioridadId = op.Id;
                }
                else if (req.Numero is decimal pn && Enum.IsDefined(typeof(PrioridadTarea), (int)pn))
                {
                    var (rid, _) = await ResolverPrioridadAsync(t.TableroId, null, (PrioridadTarea)(int)pn, ct);
                    t.PrioridadId = rid;
                }
                else if (Enum.TryParse<PrioridadTarea>(req.Texto, true, out var pp))
                {
                    var (rid, _) = await ResolverPrioridadAsync(t.TableroId, null, pp, ct);
                    t.PrioridadId = rid;
                }
                else throw new InvalidOperationException("Prioridad invalida.");
                break;
            case "fechavencimiento":
                t.FechaVencimiento = req.Fecha;
                if (t.FechaInicio is { } fiv && t.FechaVencimiento is { } fvv && fvv < fiv)
                    throw new InvalidOperationException("La fecha de vencimiento no puede ser anterior a la de inicio.");
                break;
            case "fechainicio":
                t.FechaInicio = req.Fecha;
                if (t.FechaInicio is { } fii && t.FechaVencimiento is { } fvi && fvi < fii)
                    throw new InvalidOperationException("La fecha de inicio no puede ser posterior a la de vencimiento.");
                break;
            case "asignados":
                var ids = (req.Guids ?? new List<Guid>()).Where(g => g != Guid.Empty).Distinct().ToList();
                // T-02: el primero queda de asignado y el resto de colaboradores, asi que se
                // validan TODOS contra la copropiedad antes de tocar la tarea.
                foreach (var pid in ids)
                    await ValidarPersonaDelTenantAsync(pid, "asignados", ct);
                t.AsignadoPersonaId = ids.Count > 0 ? ids[0] : (Guid?)null;
                await _db.TareaColaboradores.Where(c => c.TareaId == id).ExecuteDeleteAsync(ct);
                foreach (var extra in ids.Skip(1))
                    _db.TareaColaboradores.Add(new TareaColaborador { TareaId = id, PersonaId = extra });
                break;
            case "origen":
                t.OrigenTipo = string.IsNullOrWhiteSpace(req.Texto) ? null : req.Texto.Trim();
                t.OrigenReferencia = t.OrigenTipo is null || string.IsNullOrWhiteSpace(req.TextoAux) ? null : req.TextoAux.Trim();
                break;
            default:
                throw new InvalidOperationException($"Campo '{req.Campo}' no editable inline.");
        }
        t.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> SetCampoValorAsync(Guid tareaId, Guid campoId, string? valor, CancellationToken ct)
    {
        var t = await _db.Tareas.Where(x => x.Id == tareaId && !x.Eliminada).Select(x => new { x.TableroId }).FirstOrDefaultAsync(ct);
        if (t is null) return false;
        var campo = await _db.TableroCampos.Where(c => c.Id == campoId && c.TableroId == t.TableroId).Select(c => new { c.Tipo }).FirstOrDefaultAsync(ct);
        if (campo is null) throw new InvalidOperationException("El campo no pertenece al tablero de la tarea.");
        var val = string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
        // 2026-11-26: tarea_campo_valores no tiene indice unico (tarea, campo); dos guardados simultaneos podian dejar
        // filas repetidas y la lectura de la lista fallaba (500). Se conserva la mas reciente y se borran las demas.
        var filas = await _db.TareaCampoValores.Where(v => v.TareaId == tareaId && v.TableroCampoId == campoId)
            .OrderByDescending(v => v.UpdatedAt ?? v.CreatedAt).ToListAsync(ct);
        var ex = filas.FirstOrDefault();
        if (filas.Count > 1) _db.TareaCampoValores.RemoveRange(filas.Skip(1));
        if (campo.Tipo == TipoCampoTablero.Directorio && val is not null && val != ex?.Valor)
            await CamposAvanzados.ValidarValorAsync(_db, campo.Tipo, val, ct);   // tercero del directorio de ESTE tenant
        if (ex is null)
        {
            if (val is not null)
                _db.TareaCampoValores.Add(new TareaCampoValor { TareaId = tareaId, TableroCampoId = campoId, Valor = val });
        }
        else { ex.Valor = val; ex.UpdatedAt = DateTimeOffset.UtcNow; }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<TareaListaDto?> DuplicarTareaAsync(Guid id, CancellationToken ct)
    {
        var src = await _db.Tareas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.Eliminada, ct);
        if (src is null) return null;
        // T-10: numero e insert dentro de una transaccion para que GenerarNumeroAsync serialice el
        // consecutivo con su advisory lock (se libera al commit).
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var numero = await GenerarNumeroAsync(ct);
        // T-03b: duplicar una tarea CERRADA heredaba su estado terminal tal cual, con Cerrada = false:
        // nacia una copia "hecha" que nadie cerro nunca. La copia es trabajo nuevo, asi que arranca en
        // la primera columna abierta.
        var estadoCopia = await _db.TareasEstados.AnyAsync(e => e.Id == src.EstadoId && e.EsTerminal, ct)
            ? await PrimerEstadoNoTerminalAsync(src.TableroId, ct)
            : src.EstadoId;
        var nueva = new Tarea
        {
            NumeroTarea = numero,
            TableroId = src.TableroId,
            Titulo = (src.Titulo + " (copia)").Trim(),
            Descripcion = src.Descripcion,
            PrioridadId = src.PrioridadId,
            EstadoId = estadoCopia,
            AsignadoPersonaId = src.AsignadoPersonaId,
            FechaInicio = src.FechaInicio,
            FechaVencimiento = src.FechaVencimiento,
            PadreId = src.PadreId,
            Origen = OrigenTarea.Manual,
            Color = src.Color,
            EsProyecto = src.EsProyecto,
            Valor = src.Valor,
            HoraInicio = src.HoraInicio,
            HoraFin = src.HoraFin,
            Progreso = 0,
            CreadoPorUsuarioId = GetUsuarioActualId()
        };
        _db.Tareas.Add(nueva);
        await _db.SaveChangesAsync(ct);

        // Copiar colaboradores + campos personalizados + etiquetas (NO subtareas hijas ni checklist).
        var colabs = await _db.TareaColaboradores.AsNoTracking().Where(c => c.TareaId == id).ToListAsync(ct);
        foreach (var c in colabs) _db.TareaColaboradores.Add(new TareaColaborador { TareaId = nueva.Id, PersonaId = c.PersonaId });
        var campos = await _db.TareaCampoValores.AsNoTracking().Where(v => v.TareaId == id).ToListAsync(ct);
        foreach (var v in campos) _db.TareaCampoValores.Add(new TareaCampoValor { TareaId = nueva.Id, TableroCampoId = v.TableroCampoId, Valor = v.Valor });
        var etis = await _db.TareaEtiquetaAsignaciones.AsNoTracking().Where(e => e.TareaId == id).ToListAsync(ct);
        foreach (var e in etis) _db.TareaEtiquetaAsignaciones.Add(new TareaEtiquetaAsignacion { TareaId = nueva.Id, EtiquetaId = e.EtiquetaId });
        if (colabs.Count > 0 || campos.Count > 0 || etis.Count > 0) await _db.SaveChangesAsync(ct);

        await RegistrarHistorial(nueva.Id, TipoEventoTarea.Creada, $"Tarea duplicada de {src.NumeroTarea}", null, new { origen = src.NumeroTarea }, ct);
        await _db.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        var lista = await ListarTareasAsync(null, null, null, null, null, null, ct, nueva.TableroId);
        return lista.FirstOrDefault(x => x.Id == nueva.Id);
    }

    public async Task<IReadOnlyList<TareaListaDto>> CopiarTareaAsync(Guid id, CopiarTareaRequest req, CancellationToken ct)
    {
        var src = await _db.Tareas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.Eliminada, ct);
        if (src is null) return new List<TareaListaDto>();

        var cantidad = Math.Clamp(req.Cantidad <= 0 ? 1 : req.Cantidad, 1, 20);
        var estadoId = req.EstadoId ?? src.EstadoId;
        if (req.EstadoId is Guid es && es != src.EstadoId && !await _db.TareasEstados.AnyAsync(e => e.Id == es, ct))
            estadoId = src.EstadoId;
        // T-03b: si el usuario ELIGE un estado terminal para las copias se rechaza (crear algo ya cerrado
        // no es un caso del producto). Si solo lo HEREDA de una tarea cerrada, la copia arranca abierta.
        if (req.EstadoId is Guid elegido && elegido == estadoId)
            await RechazarEstadoTerminalAlCrearAsync(elegido, ct);
        if (await _db.TareasEstados.AnyAsync(e => e.Id == estadoId && e.EsTerminal, ct))
            estadoId = await PrimerEstadoNoTerminalAsync(src.TableroId, ct);
        var baseTitulo = string.IsNullOrWhiteSpace(req.Titulo) ? (src.Titulo + " (copia)").Trim() : req.Titulo.Trim();
        // T-06: minimo 3 caracteres (el maximo se resuelve truncando a 200 mas abajo, comportamiento existente).
        if (baseTitulo.Length < 3) throw new InvalidOperationException("El titulo debe tener al menos 3 caracteres.");

        // Datos a conservar (leidos una sola vez).
        List<Guid> colabIds = new();
        List<TareaCampoValorDto> campoVals = new();
        List<Guid> etiquetaIds = new();
        if (req.ConservarResponsables) colabIds = await _db.TareaColaboradores.AsNoTracking().Where(c => c.TareaId == id).Select(c => c.PersonaId).ToListAsync(ct);
        if (req.ConservarCampos) campoVals = await _db.TareaCampoValores.AsNoTracking().Where(v => v.TareaId == id).Select(v => new TareaCampoValorDto(v.TableroCampoId, v.Valor)).ToListAsync(ct);
        if (req.ConservarEtiquetas) etiquetaIds = await _db.TareaEtiquetaAsignaciones.AsNoTracking().Where(e => e.TareaId == id).Select(e => e.EtiquetaId).ToListAsync(ct);

        var nuevasIds = new List<Guid>();
        // T-10: todas las copias en UNA transaccion; el advisory lock que toma GenerarNumeroAsync se
        // mantiene por todo el bucle (es reentrante) y se libera al commit, serializando el consecutivo.
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        for (int i = 0; i < cantidad; i++)
        {
            var numero = await GenerarNumeroAsync(ct);
            var titulo = cantidad > 1 ? $"{baseTitulo} ({i + 1})" : baseTitulo;
            if (titulo.Length > 200) titulo = titulo[..200];
            var nueva = new Tarea
            {
                NumeroTarea = numero,
                TableroId = src.TableroId,
                Titulo = titulo,
                Descripcion = src.Descripcion,
                PrioridadId = src.PrioridadId,
                EstadoId = estadoId,
                AsignadoPersonaId = req.ConservarResponsables ? src.AsignadoPersonaId : null,
                FechaInicio = src.FechaInicio,
                FechaVencimiento = src.FechaVencimiento,
                PadreId = null,                 // una copia NUNCA es subtarea
                CopiaDeTareaId = src.Id,         // traza: enlace a la original
                Origen = OrigenTarea.Manual,
                Color = src.Color,
                EsProyecto = src.EsProyecto,
                Valor = src.Valor,
                HoraInicio = src.HoraInicio,
                HoraFin = src.HoraFin,
                OrigenTipo = req.ConservarRelacion ? src.OrigenTipo : null,
                OrigenReferencia = req.ConservarRelacion ? src.OrigenReferencia : null,
                Progreso = 0,
                CreadoPorUsuarioId = GetUsuarioActualId()
            };
            _db.Tareas.Add(nueva);
            await _db.SaveChangesAsync(ct);

            foreach (var pid in colabIds) _db.TareaColaboradores.Add(new TareaColaborador { TareaId = nueva.Id, PersonaId = pid });
            foreach (var v in campoVals) _db.TareaCampoValores.Add(new TareaCampoValor { TareaId = nueva.Id, TableroCampoId = v.CampoId, Valor = v.Valor });
            foreach (var eid in etiquetaIds) _db.TareaEtiquetaAsignaciones.Add(new TareaEtiquetaAsignacion { TareaId = nueva.Id, EtiquetaId = eid });
            if (colabIds.Count > 0 || campoVals.Count > 0 || etiquetaIds.Count > 0) await _db.SaveChangesAsync(ct);

            await RegistrarHistorial(nueva.Id, TipoEventoTarea.Creada, $"Copia de {src.NumeroTarea}", null, new { origen = src.NumeroTarea }, ct);
            await _db.SaveChangesAsync(ct);
            nuevasIds.Add(nueva.Id);
        }

        await tx.CommitAsync(ct);

        var lista = await ListarTareasAsync(null, null, null, null, null, null, ct, src.TableroId);
        return lista.Where(x => nuevasIds.Contains(x.Id)).ToList();
    }

    /// <summary>Reemplaza la checklist (tareas relacionadas) de una tarjeta.</summary>
    private async Task ReemplazarChecklistAsync(Guid tareaId, IReadOnlyList<SubtareaCheckItem>? items, CancellationToken ct)
    {
        if (items is null) return;
        await _db.TareaSubtareas.Where(s => s.TareaId == tareaId).ExecuteDeleteAsync(ct);
        var orden = 0;
        foreach (var it in items.Where(x => !string.IsNullOrWhiteSpace(x.Titulo)))
            _db.TareaSubtareas.Add(new TareaSubtarea { TareaId = tareaId, Titulo = it.Titulo.Trim(), Hecho = it.Hecho, Orden = orden++ });
        await _db.SaveChangesAsync(ct);
    }

    public async Task<bool> EliminarTareaAsync(Guid id, CancellationToken ct)
    {
        var t = await _db.Tareas.FirstOrDefaultAsync(x => x.Id == id && !x.Eliminada, ct);
        if (t is null) return false;
        t.Eliminada = true;
        t.UpdatedAt = DateTimeOffset.UtcNow;
        // Soft-delete en cascada de TODA la descendencia (hijas, nietas, ...). Antes bajaba un solo nivel y las
        // nietas quedaban activas colgando de una hija eliminada: invisibles en el tablero pero vivas.
        var visitadas = new HashSet<Guid> { id };
        var nivel = new List<Guid> { id };
        while (nivel.Count > 0)
        {
            var padres = nivel;
            var hijos = await _db.Tareas.Where(x => x.PadreId != null && padres.Contains(x.PadreId.Value) && !x.Eliminada).ToListAsync(ct);
            nivel = new List<Guid>();
            foreach (var h in hijos)
            {
                if (!visitadas.Add(h.Id)) continue;   // defensa ante un ciclo de PadreId
                h.Eliminada = true;
                h.UpdatedAt = DateTimeOffset.UtcNow;
                nivel.Add(h.Id);
            }
        }
        await RegistrarHistorial(id, TipoEventoTarea.Eliminada, "Tarjeta eliminada", null, null, ct);
        await _db.SaveChangesAsync(ct);
        await RecomputarProgresoAncestrosAsync(t.PadreId, ct);
        return true;
    }

    public async Task<TareaAdjuntoDto?> AgregarAdjuntoAsync(Guid tareaId, string nombre, string url, string? texto, CancellationToken ct)
    {
        var tarea = await _db.Tareas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tareaId && !x.Eliminada, ct);
        if (tarea is null) return null;
        var uid = GetUsuarioActualId();
        var cap = string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
        var a = new TareaAdjunto { TareaId = tareaId, Nombre = nombre, Url = url, Texto = cap, CreatedBy = uid };
        _db.TareaAdjuntos.Add(a);
        await RegistrarHistorial(tareaId, TipoEventoTarea.AdjuntoAgregado, $"Adjunto agregado: {nombre}", null, null, ct);
        await _db.SaveChangesAsync(ct);
        // El caption puede traer menciones @persona; notificar igual que un comentario.
        if (cap is not null) await NotificarMencionesAsync(tarea, cap, ct);
        // Nombre de quien subio (best-effort) para etiquetar el archivo en el chat/lista.
        var personaId = await _db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);
        string? subidoPor = personaId is Guid pid
            ? await _db.Personas.AsNoTracking().Where(p => p.Id == pid)
                .Select(p => (((p.Nombres ?? "") + " " + (p.Apellidos ?? "")).Trim())).FirstOrDefaultAsync(ct)
            : null;
        return new TareaAdjuntoDto(a.Id, a.Nombre, a.Url, string.IsNullOrWhiteSpace(subidoPor) ? null : subidoPor, a.CreatedAt, uid, a.Texto);
    }

    public async Task<bool> EliminarAdjuntoAsync(Guid tareaId, Guid adjuntoId, CancellationToken ct)
    {
        var n = await _db.TareaAdjuntos.Where(a => a.Id == adjuntoId && a.TareaId == tareaId).ExecuteDeleteAsync(ct);
        return n > 0;
    }

    public async Task<bool> CambiarEstadoAsync(Guid id, CambiarEstadoRequest req, CancellationToken ct)
    {
        var t = await _db.Tareas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return false;
        var nuevo = await _db.TareasEstados.FirstOrDefaultAsync(e => e.Id == req.EstadoId, ct);
        if (nuevo is null) throw new InvalidOperationException("Estado destino invalido.");
        if (t.EstadoId == nuevo.Id) return true;

        var motivo = await ResolverMotivoCierreAsync(nuevo, req.MotivoCierreId, ct);
        await AplicarCambioEstadoAsync(t, nuevo, motivo, null, null, ct);
        await _db.SaveChangesAsync(ct);
        await RecomputarProgresoAncestrosAsync(t.PadreId, ct);
        return true;
    }

    /// <summary>T-03b: una tarea no puede NACER cerrada. Ningun camino de creacion marca Cerrada,
    /// CerradaAt ni MotivoCierreId, asi que dejar pasar un estado terminal deja la tarea en una columna
    /// terminal con Cerrada = false: se ve en el tablero activo como si estuviera hecha y NO aparece en
    /// la pestana "Cerrados". Cerrar es un acto aparte y con motivo.</summary>
    private async Task RechazarEstadoTerminalAlCrearAsync(Guid estadoId, CancellationToken ct)
    {
        if (await _db.TareasEstados.AnyAsync(e => e.Id == estadoId && e.EsTerminal, ct))
            throw new InvalidOperationException(
                "No se puede crear una tarea ya cerrada. Creala y despues cierrala con su motivo de cierre.");
    }

    /// <summary>Primera columna NO terminal del tablero (respaldo: la base Pendiente). Se usa al duplicar
    /// o copiar una tarea cerrada: la copia es trabajo nuevo, asi que empieza abierta.</summary>
    private async Task<Guid> PrimerEstadoNoTerminalAsync(Guid? tableroId, CancellationToken ct)
    {
        var id = await _db.TareasEstados.Where(e => e.TableroId == tableroId && !e.EsTerminal)
            .OrderBy(e => e.Orden).Select(e => e.Id).FirstOrDefaultAsync(ct);
        if (id == Guid.Empty)
            id = await _db.TareasEstados.Where(e => e.Nombre == EstadoTareaBase.Pendiente)
                .Select(e => e.Id).FirstAsync(ct);
        return id;
    }

    /// <summary>T-03/T-04: valida el motivo de cierre UNA sola vez. Devuelve null cuando el estado no
    /// es terminal (no hay cierre que motivar) y lanza cuando es terminal y el motivo falta o no
    /// sirve. Se llama ANTES de tocar ninguna tarea, para que un lote no quede a medias.</summary>
    private async Task<MotivoCierre?> ResolverMotivoCierreAsync(
        TareaEstado nuevo, Guid? motivoCierreId, CancellationToken ct)
    {
        if (!nuevo.EsTerminal) return null;
        if (motivoCierreId is not Guid mcid)
            throw new InvalidOperationException("Debes elegir un motivo de cierre.");
        return await _db.MotivosCierre.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == mcid && m.Modulo == "tareas", ct)
            ?? throw new InvalidOperationException("Motivo de cierre invalido.");
    }

    /// <summary>T-03/T-04: UNICO sitio donde viven las reglas de cambio de estado (cierre, reapertura,
    /// fecha de completada, progreso e historial). NO guarda: quien llama decide la transaccion.
    /// Lo usan CambiarEstadoAsync, ActualizarTareaAsync y BulkCambiarEstadoAsync, para que los tres
    /// caminos dejen la tarea EXACTAMENTE igual.</summary>
    private async Task AplicarCambioEstadoAsync(
        Tarea t, TareaEstado nuevo, MotivoCierre? motivo, string? prefijoHistorial, string? nota,
        CancellationToken ct)
    {
        var anterior = await _db.TareasEstados.AsNoTracking().FirstOrDefaultAsync(e => e.Id == t.EstadoId, ct);

        // Cierre: al mover a un estado TERMINAL la tarea se CIERRA (se archiva y desaparece del
        // tablero activo, queda en la pestana "Cerrados"). El motivo ya viene validado.
        if (nuevo.EsTerminal)
        {
            t.Cerrada = true;
            t.CerradaAt = DateTimeOffset.UtcNow;
            t.MotivoCierreId = motivo!.Id;
            t.MotivoCancelacion = motivo.Nombre;   // compat: la ficha muestra el motivo
        }
        else if (t.Cerrada)
        {
            // Reabrir: vuelve de un estado terminal a uno activo -> reaparece en el tablero. Se
            // limpia TODO el rastro del cierre: una tarea abierta no puede quedar con fecha de
            // completada ni con el motivo del cierre anterior colgado en la ficha.
            t.Cerrada = false;
            t.CerradaAt = null;
            t.MotivoCierreId = null;
            t.MotivoCancelacion = null;
            // El 100 % lo puso el cierre como Completada: al volver a trabajo abierto ya no aplica. Con subtareas
            // se recalcula desde ellas (misma regla que el padre); sin subtareas vuelve a 0.
            if (t.FechaCompletada is not null) t.Progreso = await ProgresoDesdeSubtareasAsync(t.Id, ct) ?? 0;
            t.FechaCompletada = null;
        }

        t.EstadoId = nuevo.Id;
        t.EstadoDesde = DateTimeOffset.UtcNow;   // reinicia el reloj "tiempo en este estado".
        // Solo "Completada" da el trabajo por terminado: una tarea Cancelada NO lleva fecha de
        // completada (antes el lote se la ponia a cualquier estado terminal, Cancelada incluida).
        if (nuevo.EsTerminal && nuevo.Nombre == EstadoTareaBase.Completada)
        {
            t.FechaCompletada = DateTimeOffset.UtcNow;
            t.Progreso = 100;   // cerrar una tarea la deja al 100% (alimenta el progreso del padre).
        }
        t.UpdatedAt = DateTimeOffset.UtcNow;

        await RegistrarHistorial(t.Id,
            nuevo.Nombre == EstadoTareaBase.Cancelada ? TipoEventoTarea.Cancelada : TipoEventoTarea.EstadoCambiado,
            nuevo.EsTerminal
                ? $"{prefijoHistorial}Cerrada ({nuevo.Nombre}) - motivo: {motivo!.Nombre}"
                : $"{prefijoHistorial}Estado cambiado de {anterior?.Nombre ?? "?"} a {nuevo.Nombre}",
            new { prev = anterior?.Nombre },
            new { nuevo = nuevo.Nombre, motivo = motivo?.Nombre, nota },
            ct);
    }

}
