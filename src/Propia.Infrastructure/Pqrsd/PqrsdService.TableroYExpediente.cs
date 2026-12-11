using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.MiCopropiedad;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Pqrsd;

// Particion de PqrsdService por area (clase parcial: comparte _db/_tenantContext/_http/_noti/_tareas/_membrete
// y los helpers transversales del archivo principal). Mismo comportamiento.
public partial class PqrsdService
{
    // Tablero: columnas (estados) y campos dinamicos; archivar/actualizar expediente; tareas enlazadas al PQR.
    // ===================== Tablero: columnas (estados) configurables =====================

    private static PqrsdEstadoDto MapEstado(PqrsdEstado e) => new(
        e.Id, e.Nombre, e.Color, e.Orden, e.EsTerminal, e.EsBase, e.Activo, e.SemanticaLegal);

    public async Task<IReadOnlyList<PqrsdEstadoDto>> ListarEstadosAsync(CancellationToken ct)
    {
        await AsegurarTableroBaseAsync(ct);
        return await _db.PqrsdEstados.AsNoTracking()
            .OrderBy(e => e.Orden).ThenBy(e => e.Nombre)
            .Select(e => new PqrsdEstadoDto(e.Id, e.Nombre, e.Color, e.Orden, e.EsTerminal, e.EsBase, e.Activo, e.SemanticaLegal))
            .ToListAsync(ct);
    }

    public async Task<PqrsdEstadoDto> CrearEstadoAsync(CrearEstadoPqrsdRequest req, CancellationToken ct)
    {
        await AsegurarTableroBaseAsync(ct);
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("Nombre obligatorio.");
        var nom = req.Nombre.Trim();
        if (await _db.PqrsdEstados.AnyAsync(e => e.Nombre == nom, ct))
            throw new InvalidOperationException("Ya existe una columna con este nombre.");
        var maxOrden = await _db.PqrsdEstados.AnyAsync(ct) ? await _db.PqrsdEstados.MaxAsync(e => e.Orden, ct) : 0;
        var estado = new PqrsdEstado
        {
            Nombre = nom,
            Color = string.IsNullOrWhiteSpace(req.Color) ? "#6D4FE3" : req.Color!.Trim(),
            Orden = maxOrden + 1,
            EsTerminal = false,
            EsBase = false,
            Activo = true,
            SemanticaLegal = null
        };
        _db.PqrsdEstados.Add(estado);
        await _db.SaveChangesAsync(ct);
        return MapEstado(estado);
    }

    public async Task<bool> ActualizarEstadoAsync(Guid id, ActualizarEstadoPqrsdRequest req, CancellationToken ct)
    {
        var e = await _db.PqrsdEstados.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return false;
        if (string.IsNullOrWhiteSpace(req.Nombre)) throw new InvalidOperationException("Nombre obligatorio.");
        var nom = req.Nombre.Trim();
        if (await _db.PqrsdEstados.AnyAsync(x => x.Id != id && x.Nombre == nom, ct))
            throw new InvalidOperationException("Ya existe una columna con este nombre.");
        e.Nombre = nom;
        if (!string.IsNullOrWhiteSpace(req.Color)) e.Color = req.Color!.Trim();
        e.Orden = req.Orden;
        e.Activo = req.Activo;   // inactivar = ocultar de altas + atenuar en kanban (no borra; util para columnas legales)
        if (e.EsBase) e.OverrideVisual = true;   // la copropiedad personalizo la columna base: A&D ya no la pisa.
        e.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarEstadoAsync(Guid id, CancellationToken ct)
    {
        var e = await _db.PqrsdEstados.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return false;
        var total = await _db.PqrsdEstados.CountAsync(ct);
        if (total <= 1) throw new InvalidOperationException("El tablero debe tener al menos una columna.");
        var enUso = await _db.PqrsdExpedientes.AnyAsync(x => x.EstadoId == id, ct);
        if (enUso) throw new InvalidOperationException("Hay PQR en esta columna. Muevelos a otra columna antes de eliminarla.");
        _db.PqrsdEstados.Remove(e);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ReordenarEstadoAsync(Guid id, string direccion, CancellationToken ct)
    {
        var lista = await _db.PqrsdEstados.OrderBy(e => e.Orden).ThenBy(e => e.Nombre).ToListAsync(ct);
        var idx = lista.FindIndex(e => e.Id == id);
        if (idx < 0) return false;
        var dir = (direccion ?? "").ToLowerInvariant();
        var j = dir is "arriba" or "up" or "-1" ? idx - 1 : idx + 1;
        if (j < 0 || j >= lista.Count) return true;
        (lista[idx].Orden, lista[j].Orden) = (lista[j].Orden, lista[idx].Orden);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> MoverAEstadoAsync(Guid expedienteId, Guid estadoId, CancellationToken ct)
    {
        await AsegurarTableroBaseAsync(ct);
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == expedienteId, ct);
        if (x is null) return false;
        var col = await _db.PqrsdEstados.FirstOrDefaultAsync(e => e.Id == estadoId, ct)
            ?? throw new InvalidOperationException("Columna no encontrada.");
        x.EstadoId = col.Id;
        bool huboCambioLegal = false;
        // Si la columna arrastrada tiene semantica legal, sincronizar el enum legal (plazos/semaforo).
        if (col.SemanticaLegal is { } sem && sem != x.Estado)
        {
            var anterior = x.Estado;
            x.Estado = sem;
            if (sem == EstadoPqrsd.Cerrada || sem == EstadoPqrsd.ViaInternaAgotada)
            {
                x.FechaCierre ??= DateTimeOffset.UtcNow;
                x.CerradoPorUsuarioId ??= GetUsuarioActualId();
            }
            _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
            {
                ExpedienteId = x.Id,
                EstadoAnterior = anterior,
                EstadoNuevo = sem,
                ActorUsuarioId = GetUsuarioActualId(),
                Origen = OrigenCambioEstado.Manual,
                Nota = $"Movido a columna '{col.Nombre}'"
            });
            huboCambioLegal = true;
        }
        x.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        // G-02: avisar al radicador cuando su PQRSD cambia de estado legal.
        if (huboCambioLegal && x.RadicadorPersonaId != Guid.Empty)
        {
            try
            {
                await _noti.EnviarEventoUsuarioAsync(x.RadicadorPersonaId,
                    $"Tu PQRSD {x.NumeroRadicado} cambio de estado",
                    $"Tu solicitud {x.NumeroRadicado} paso a la etapa '{col.Nombre}'.",
                    "2.9", x.Id, _tenantContext.CurrentTenantId, Domain.Enums.PrioridadNotificacion.Normal, ct);
            }
            catch { /* no bloquear el cambio de estado */ }
        }
        return true;
    }

    // ===================== Tablero: campos dinamicos =====================

    private static PqrsdCampoDto MapCampo(PqrsdCampo c) => new(
        c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.MostrarEnFiltro, c.Columna,
        c.Descripcion, c.Requerido, c.ValorPorDefecto, c.PermiteVarios, c.CamposSuma, c.Activo);

    // ---- Formula: fuentes de sistema (solo 'vence' = fecha de vencimiento) + validacion + computo ----
    // PqrsdService no es partial de MiCopropiedadService -> usa el motor compartido CampoFormulaConfig directo.
    private static readonly IReadOnlyDictionary<string, TipoCampoTablero> FuentesSistemaPqrsd =
        new Dictionary<string, TipoCampoTablero>(StringComparer.Ordinal) { ["vence"] = TipoCampoTablero.Fecha };

    private async Task<string?> PrepararOpcionesPqrsdAsync(TipoCampoTablero tipo, string? opciones, Guid? excluirId, CancellationToken ct)
    {
        if (tipo != TipoCampoTablero.Formula) return opciones;
        var cfg = CampoFormulaConfig.Parse(opciones)
            ?? throw new InvalidOperationException("La formula necesita una operacion y al menos un campo fuente.");
        var defs = (await _db.PqrsdCampos.AsNoTracking().Where(c => c.Activo && (excluirId == null || c.Id != excluirId))
            .Select(c => new { c.Id, c.Tipo }).ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Tipo);
        var err = CampoFormulaConfig.Validar(cfg, clave =>
        {
            if (clave.StartsWith("cd:", StringComparison.Ordinal))
                return Guid.TryParse(clave[3..], out var g) && defs.TryGetValue(g, out var t) ? t : (TipoCampoTablero?)null;
            return FuentesSistemaPqrsd.TryGetValue(clave, out var ts) ? ts : (TipoCampoTablero?)null;
        });
        if (err is not null) throw new InvalidOperationException(err);
        return cfg.Serializar();
    }

    private static string? ComputarFormulaPqrsd(string? opciones, IReadOnlyDictionary<Guid, string?> cd, DateOnly fechaVence)
        => CampoFormulaConfig.ComputarTexto(opciones, clave =>
        {
            if (clave.StartsWith("cd:", StringComparison.Ordinal))
                return Guid.TryParse(clave[3..], out var g) && cd.TryGetValue(g, out var v) ? CampoFormulaConfig.ParseFuente(v) : (decimal?)null;
            return clave == "vence" ? fechaVence.DayNumber : (decimal?)null;
        });

    // Agrega al listado de valores (cd:) de UN expediente los valores CALCULADOS de los campos Formula.
    private static IReadOnlyList<PqrsdCampoValorDto> ConFormulasPqrsd(
        IReadOnlyList<PqrsdCampoValorDto> valores, DateOnly fechaVence,
        IReadOnlyList<(Guid Id, string? Opciones)> formulaDefs)
    {
        if (formulaDefs.Count == 0) return valores;
        var cd = (IReadOnlyDictionary<Guid, string?>)valores.ToDictionary(v => v.CampoId, v => v.Valor);
        var res = valores.ToList();
        foreach (var fd in formulaDefs)
        {
            var txt = ComputarFormulaPqrsd(fd.Opciones, cd, fechaVence);
            if (txt is not null) res.Add(new PqrsdCampoValorDto(fd.Id, txt));
        }
        return res;
    }

    public async Task<IReadOnlyList<PqrsdCampoDto>> ListarCamposAsync(CancellationToken ct)
    {
        return await _db.PqrsdCampos.AsNoTracking().Where(c => c.Activo)
            .OrderBy(c => c.Orden).ThenBy(c => c.Label)
            .Select(c => new PqrsdCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.MostrarEnFiltro, c.Columna,
                c.Descripcion, c.Requerido, c.ValorPorDefecto, c.PermiteVarios, c.CamposSuma, c.Activo, c.MostrarEnPublico))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PqrsdCampoDto>> ListarCamposArchivadosAsync(CancellationToken ct)
    {
        return await _db.PqrsdCampos.AsNoTracking().Where(c => !c.Activo)
            .OrderBy(c => c.Orden).ThenBy(c => c.Label)
            .Select(c => new PqrsdCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.MostrarEnFiltro, c.Columna,
                c.Descripcion, c.Requerido, c.ValorPorDefecto, c.PermiteVarios, c.CamposSuma, c.Activo, c.MostrarEnPublico))
            .ToListAsync(ct);
    }

    public async Task<PqrsdCampoDto> CrearCampoAsync(GuardarCampoPqrsdRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Label)) throw new InvalidOperationException("La etiqueta del campo es obligatoria.");
        var label = req.Label.Trim();
        if (await _db.PqrsdCampos.AnyAsync(c => c.Activo && c.Label == label, ct))
            throw new InvalidOperationException("Ya existe un campo activo con esta etiqueta.");
        var maxOrden = await _db.PqrsdCampos.AnyAsync(ct) ? await _db.PqrsdCampos.MaxAsync(c => c.Orden, ct) : 0;
        var c = new PqrsdCampo
        {
            Label = label,
            Orden = maxOrden + 1,
            Tipo = req.Tipo,
            Opciones = await PrepararOpcionesPqrsdAsync(req.Tipo, req.Opciones, null, ct),
            MostrarEnFiltro = req.MostrarEnFiltro,
            Columna = Math.Clamp(req.Columna, 1, 3),
            Descripcion = req.Descripcion,
            Requerido = req.Requerido,
            ValorPorDefecto = req.ValorPorDefecto,
            PermiteVarios = req.PermiteVarios,
            CamposSuma = req.CamposSuma,
            Activo = true
        };
        _db.PqrsdCampos.Add(c);
        await _db.SaveChangesAsync(ct);
        return MapCampo(c);
    }

    public async Task<bool> ActualizarCampoAsync(Guid id, GuardarCampoPqrsdRequest req, CancellationToken ct)
    {
        var c = await _db.PqrsdCampos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        if (string.IsNullOrWhiteSpace(req.Label)) throw new InvalidOperationException("La etiqueta del campo es obligatoria.");
        var label = req.Label.Trim();
        if (await _db.PqrsdCampos.AnyAsync(x => x.Id != id && x.Activo && x.Label == label, ct))
            throw new InvalidOperationException("Ya existe un campo activo con esta etiqueta.");
        c.Label = label;
        c.Tipo = req.Tipo;
        c.Opciones = await PrepararOpcionesPqrsdAsync(req.Tipo, req.Opciones, id, ct);
        c.MostrarEnFiltro = req.MostrarEnFiltro;
        c.Columna = Math.Clamp(req.Columna, 1, 3);
        c.Descripcion = req.Descripcion;
        c.Requerido = req.Requerido;
        c.ValorPorDefecto = req.ValorPorDefecto;
        c.PermiteVarios = req.PermiteVarios;
        c.CamposSuma = req.CamposSuma;
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ===== Adaptadores del Selector de Campos estandar (ConfigCamposEntidad) =====
    // El gestor compartido crea/edita con Crear/ActualizarCampoDefinicionRequest (label, tipo, opciones):
    // no conoce los campos propios de PQRSD (MostrarEnFiltro, Columna, Descripcion, ...). Por eso:
    //  - Crear: valores por defecto sanos (los mismos que tomaria una alta minima).
    //  - Actualizar: MERGE. Solo label/tipo/opciones; el resto de la definicion se conserva intacto.
    public Task<PqrsdCampoDto> CrearCampoDefAsync(Propia.Application.MiCopropiedad.CrearCampoDefinicionRequest req, CancellationToken ct)
        => CrearCampoAsync(
            new GuardarCampoPqrsdRequest(req.Label, req.Tipo, req.Opciones, MostrarEnFiltro: false, Columna: 1,
                Descripcion: null, Requerido: false, ValorPorDefecto: null, PermiteVarios: false, CamposSuma: null),
            ct);

    public async Task<bool> ActualizarCampoDefAsync(Guid id, Propia.Application.MiCopropiedad.ActualizarCampoDefinicionRequest req, CancellationToken ct)
    {
        var c = await _db.PqrsdCampos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        if (string.IsNullOrWhiteSpace(req.Label)) throw new InvalidOperationException("La etiqueta del campo es obligatoria.");
        var label = req.Label.Trim();
        if (await _db.PqrsdCampos.AnyAsync(x => x.Id != id && x.Activo && x.Label == label, ct))
            throw new InvalidOperationException("Ya existe un campo activo con esta etiqueta.");
        c.Label = label;
        c.Tipo = req.Tipo;
        c.Opciones = await PrepararOpcionesPqrsdAsync(req.Tipo, req.Opciones, id, ct);
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCampoAsync(Guid id, CancellationToken ct)
    {
        var c = await _db.PqrsdCampos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        await _db.PqrsdCampoValores.Where(v => v.PqrsdCampoId == id).ExecuteDeleteAsync(ct);
        _db.PqrsdCampos.Remove(c);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> SetCampoActivoAsync(Guid id, bool activo, CancellationToken ct)
    {
        var c = await _db.PqrsdCampos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        if (activo && await _db.PqrsdCampos.AnyAsync(x => x.Id != id && x.Activo && x.Label == c.Label, ct))
            throw new InvalidOperationException("Ya existe un campo activo con esta etiqueta. Renombra antes de restaurar.");
        c.Activo = activo;
        c.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ReordenarCampoAsync(Guid id, string direccion, CancellationToken ct)
    {
        var lista = await _db.PqrsdCampos.Where(c => c.Activo).OrderBy(c => c.Orden).ThenBy(c => c.Label).ToListAsync(ct);
        var idx = lista.FindIndex(c => c.Id == id);
        if (idx < 0) return false;
        var dir = (direccion ?? "").ToLowerInvariant();
        var j = dir is "arriba" or "up" or "-1" ? idx - 1 : idx + 1;
        if (j < 0 || j >= lista.Count) return true;
        (lista[idx].Orden, lista[j].Orden) = (lista[j].Orden, lista[idx].Orden);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ===================== Expediente: archivar + actualizar =====================

    public async Task<bool> ArchivarExpedienteAsync(Guid id, bool archivar, CancellationToken ct)
    {
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;
        x.Archivado = archivar;
        x.ArchivadoAt = archivar ? DateTimeOffset.UtcNow : null;
        x.ArchivadoPorUsuarioId = archivar ? GetUsuarioActualId() : null;
        x.UpdatedAt = DateTimeOffset.UtcNow;
        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = id,
            EstadoAnterior = x.Estado,
            EstadoNuevo = x.Estado,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = archivar ? "Expediente archivado" : "Expediente restaurado desde archivados"
        });
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // Reportar actividad: agrega un comentario libre al expediente (chat estilo Tareas).
    // Devuelve el comentario creado para que la UI lo agregue sin recargar, y notifica @menciones.
    public async Task<PqrsdComentarioDto?> ReportarActividadAsync(Guid id, ReportarActividadPqrsdRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Texto)) throw new InvalidOperationException("El texto de la actividad es obligatorio.");
        var exp = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (exp is null) return null;
        var (uid, nombre) = ActorActual();
        var c = new PqrsdComentario
        {
            PqrsdExpedienteId = id,
            Texto = req.Texto.Trim(),
            AutorUsuarioId = uid,
            AutorNombre = nombre
        };
        _db.PqrsdComentarios.Add(c);
        await _db.SaveChangesAsync(ct);
        await NotificarMencionesAsync(exp, c.Texto, ct);
        return new PqrsdComentarioDto(c.Id, c.Texto, c.AutorNombre, c.CreatedAt, c.AutorUsuarioId);
    }

    // Notifica @menciones escritas en un comentario/caption (canal InApp). Port del feed de Tareas.
    public async Task NotificarMencionComentarioAsync(Guid expedienteId, string? texto, CancellationToken ct)
    {
        var exp = await _db.PqrsdExpedientes.AsNoTracking().FirstOrDefaultAsync(e => e.Id == expedienteId, ct);
        if (exp is not null) await NotificarMencionesAsync(exp, texto, ct);
    }

    // Detecta tokens @nombre.apellido y avisa a las personas del directorio que coincidan.
    private async Task NotificarMencionesAsync(PqrsdExpediente exp, string? texto, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(texto)) return;
        var tenantId = _tenantContext.CurrentTenantId;
        if (tenantId is null) return;
        // Letras con tilde y enie incluidas (\p{L}): "@jorge.pérez" debe resolver igual que "@jorge.perez".
        var matches = System.Text.RegularExpressions.Regex.Matches(texto, @"@([\p{L}\p{N}._-]{2,60})");
        if (matches.Count == 0) return;
        var tokens = matches.Select(m => m.Groups[1].Value.TrimEnd('.').ToLowerInvariant()).Distinct().ToHashSet();

        // Solo usuarios de ESTA copropiedad (personas es global: sin este filtro una mencion podia avisar a una
        // persona homonima de otro conjunto). UsuariosTenant es TenantEntity (filtro + RLS del tenant actual).
        var idsTenant = await _db.UsuariosTenant.AsNoTracking().Select(u => u.PersonaId).Distinct().ToListAsync(ct);
        var personas = await _db.Personas.AsNoTracking()
            .Where(p => idsTenant.Contains(p.Id))
            .Select(p => new { p.Id, Nombre = (p.Nombres + " " + p.Apellidos).Trim() })
            .ToListAsync(ct);
        var destinatarios = personas
            .Where(p => tokens.Contains(p.Nombre.ToLowerInvariant().Replace(" ", ".")))
            .Select(p => p.Id).Distinct().Take(20).ToList();
        if (destinatarios.Count == 0) return;

        var resumen = texto.Length > 120 ? texto[..120] + "..." : texto;
        foreach (var pid in destinatarios)
            await _noti.EnviarEventoUsuarioAsync(pid,
                $"Mencion en PQR {exp.NumeroRadicado}",
                $"Te mencionaron en el PQR {exp.NumeroRadicado}: {resumen}",
                "2.9", exp.Id, tenantId, Domain.Enums.PrioridadNotificacion.Normal, ct);
    }

    // Genera una tarea interna (modulo 2.10) a partir del PQR y la vincula (TareaId). Idempotente.
    public async Task<Guid?> GenerarTareaAsync(Guid id, CancellationToken ct)
    {
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return null;
        if (x.TareaId is { } yaExiste) return yaExiste;

        var resumen = x.Descripcion.Length > 60 ? x.Descripcion[..60] + "..." : x.Descripcion;
        var tarea = await _tareas.CrearTareaAsync(new Propia.Application.Tareas.CrearTareaRequest(
            Titulo: $"PQR {x.NumeroRadicado}: {resumen}",
            Descripcion: x.Descripcion,
            Prioridad: PrioridadTarea.Alta,
            EstadoId: null,
            AsignadoPersonaId: x.AsignadoPersonaId,
            FechaInicio: null,
            FechaVencimiento: x.FechaVencimiento,
            PadreId: null,
            EtiquetaIds: null,
            // Cae en el tablero GENERAL (default) marcada con Origen = PQRSD (inmutable): asi el modulo
            // Tareas la muestra con su origen. Ya no se selecciona tablero desde PQRSD.
            ModuloOrigenCodigo: OrigenModulo.Pqrsd,
            ModuloOrigenEntidadId: x.Id,
            OrigenReferencia: x.NumeroRadicado), ct);

        x.TareaId = tarea.Id;
        x.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return tarea.Id;
    }

    public async Task<bool> ActualizarExpedienteAsync(Guid id, ActualizarExpedienteRequest req, CancellationToken ct)
    {
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return false;

        // Con identidad reservada el detalle no muestra la unidad, asi que el cliente manda null sin querer borrarla.
        if (!x.IdentidadReservada || req.UnidadPrivadaId is not null) x.UnidadPrivadaId = req.UnidadPrivadaId;

        // Persona asignada (Guid.Empty = quitar; null = no tocar; otro = asignar validando)
        var prevAsignado = x.AsignadoPersonaId;
        Guid? asignadoNuevo = null;
        if (req.AsignadoPersonaId is { } aPid)
        {
            if (aPid == Guid.Empty) x.AsignadoPersonaId = null;
            else if (await _db.Personas.AsNoTracking().AnyAsync(p => p.Id == aPid, ct))
            {
                if (aPid != prevAsignado) await ExigirAccesoPqrsdAsync(aPid, ct);
                x.AsignadoPersonaId = aPid;
                if (aPid != prevAsignado) asignadoNuevo = aPid;
            }
            else throw new InvalidOperationException("La persona asignada no existe.");
        }
        if (req.Progreso is { } prog) x.Progreso = Math.Clamp(prog, 0, 100);

        if (req.RadicadorPersonaId is { } radPid && radPid != x.RadicadorPersonaId)
        {
            if (!await _db.Personas.AsNoTracking().AnyAsync(p => p.Id == radPid, ct))
                throw new InvalidOperationException("La persona seleccionada no existe.");
            x.RadicadorPersonaId = radPid;
        }

        if (!string.IsNullOrWhiteSpace(req.Descripcion))
        {
            var desc = req.Descripcion.Trim();
            if (desc.Length > 2000) throw new InvalidOperationException("Descripcion maxima 2000 caracteres.");
            x.Descripcion = desc;
        }

        // Datos de recepcion (bitacora legal). Solo si el modal lo pide explicitamente.
        if (req.ActualizarRecepcion)
        {
            x.MedioRecepcion = req.MedioRecepcion;
            x.Seccional = string.IsNullOrWhiteSpace(req.Seccional) ? null : req.Seccional.Trim();
            x.Administrador = string.IsNullOrWhiteSpace(req.Administrador) ? null : req.Administrador.Trim();
            if (req.FechaRecibido != x.FechaRecibido)
            {
                x.FechaRecibido = req.FechaRecibido;
                // Recalcular el plazo legal desde la nueva fecha de recibido (o desde la radicacion si se limpia).
                int diasHabiles = 0;
                if (x.TipoId is { } tid)
                    diasHabiles = await _db.PqrsdTipos.AsNoTracking().Where(t => t.Id == tid).Select(t => t.DiasHabiles).FirstOrDefaultAsync(ct);
                if (diasHabiles == 0)
                    diasHabiles = (await _db.PqrsdConfiguracionPlazos.AsNoTracking().FirstOrDefaultAsync(p => p.Tipo == x.Tipo, ct))?.DiasHabiles ?? 15;
                var baseDate = req.FechaRecibido ?? DiaColombia(x.CreatedAt);
                x.FechaVencimiento = await _calendario.SumarDiasHabilesAsync(baseDate, diasHabiles + x.ProrrogaDias, ct);
            }
        }

        // Upsert de campos dinamicos.
        if (req.Campos is not null)
        {
            var existentes = await _db.PqrsdCampoValores.Where(v => v.ExpedienteId == id).ToListAsync(ct);
            var camposActivos = await _db.PqrsdCampos.AsNoTracking().Where(c => c.Activo).Select(c => c.Id).ToHashSetAsync(ct);
            foreach (var cv in req.Campos)
            {
                if (!camposActivos.Contains(cv.CampoId)) continue;
                var actual = existentes.FirstOrDefault(v => v.PqrsdCampoId == cv.CampoId);
                if (string.IsNullOrWhiteSpace(cv.Valor))
                {
                    if (actual is not null) _db.PqrsdCampoValores.Remove(actual);
                }
                else if (actual is null)
                {
                    _db.PqrsdCampoValores.Add(new PqrsdCampoValor { ExpedienteId = id, PqrsdCampoId = cv.CampoId, Valor = cv.Valor });
                }
                else
                {
                    actual.Valor = cv.Valor;
                    actual.UpdatedAt = DateTimeOffset.UtcNow;
                }
            }
        }

        x.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        // Notificar al nuevo responsable del expediente (todos sus canales configurados).
        if (asignadoNuevo is { } respPid)
            await _noti.EnviarEventoUsuarioAsync(respPid, $"PQR asignado: {x.NumeroRadicado}",
                $"Te asignaron como responsable del PQR {x.NumeroRadicado}", "2.9", x.Id,
                _tenantContext.CurrentTenantId, Domain.Enums.PrioridadNotificacion.Normal, ct);

        return true;
    }

    // ===================== Tareas enlazadas al PQR =====================
    // Decision (a42b3d6b): las tareas creadas desde un PQR viven en el tablero GENERAL del modulo Tareas,
    // marcadas con Origen = PQRSD. Antes la pestana Tareas del PQR usaba un tablero propio "PQRSD": sus
    // tareas se pasan al General la primera vez que se pide el tablero (idempotente, por copropiedad).
    private const string TableroPqrsdLegacyNombre = "PQRSD";

    private async Task<Guid> AsegurarTableroPqrsdAsync(CancellationToken ct)
    {
        // Copropiedad que nunca abrio Tareas: su unico tablero puede ser el viejo "PQRSD" y AsegurarTableroGeneral
        // lo marcaria como General. En ese caso se crea un General real (con sus columnas) y se marca.
        if (!await _db.Tableros.AnyAsync(t => t.EsGeneral, ct))
        {
            var primero = await _db.Tableros.AsNoTracking().OrderBy(t => t.Orden).Select(t => t.Nombre).FirstOrDefaultAsync(ct);
            if (primero == TableroPqrsdLegacyNombre)
            {
                var nuevo = await _tareas.CrearTableroAsync(new Propia.Application.Tareas.GuardarTableroRequest(
                    "General", "Tablero principal de tareas.", "#6D4FE3", new List<Guid>()), ct);
                await _db.Tableros.Where(t => t.Id == nuevo.Id).ExecuteUpdateAsync(x => x.SetProperty(t => t.EsGeneral, true), ct);
            }
        }
        var general = await _tareas.AsegurarTableroGeneralAsync(ct);
        await MoverTareasDelTableroPqrsdAsync(general, ct);
        return general;
    }

    /// <summary>
    /// Pasa al tablero General las tareas de PQRSD (y sus subtareas) que quedaron en el tablero viejo "PQRSD".
    /// Cada tarea toma la columna del General con el mismo nombre; si no existe, una de la misma clase
    /// (terminal o no) en el menor orden. Devuelve cuantas tareas movio.
    /// </summary>
    public async Task<int> MoverTareasDelTableroPqrsdAsync(Guid generalId, CancellationToken ct)
    {
        var viejo = await _db.Tableros.AsNoTracking()
            .Where(t => t.Nombre == TableroPqrsdLegacyNombre && t.Id != generalId && !t.EsGeneral)
            .Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        if (viejo is not Guid viejoId) return 0;

        var tareas = await _db.Tareas.Where(t => t.TableroId == viejoId).ToListAsync(ct);
        if (tareas.Count == 0) return 0;
        // Solo las de origen PQRSD y sus descendientes; lo que alguien haya creado a mano en ese tablero se queda.
        var mover = tareas.Where(t => t.ModuloOrigenCodigo == OrigenModulo.Pqrsd).Select(t => t.Id).ToHashSet();
        bool agrego;
        do
        {
            agrego = false;
            foreach (var t in tareas)
                if (t.PadreId is Guid pid && mover.Contains(pid) && mover.Add(t.Id)) agrego = true;
        } while (agrego);
        if (mover.Count == 0) return 0;

        var estadosViejos = await _db.TareasEstados.AsNoTracking().Where(e => e.TableroId == viejoId).ToDictionaryAsync(e => e.Id, ct);
        var estadosGeneral = await _db.TareasEstados.AsNoTracking().Where(e => e.TableroId == generalId)
            .OrderBy(e => e.Orden).ToListAsync(ct);
        if (estadosGeneral.Count == 0) return 0;

        Guid Mapear(Guid estadoId)
        {
            if (!estadosViejos.TryGetValue(estadoId, out var ev)) return estadosGeneral.First(e => !e.EsTerminal).Id;
            var mismo = estadosGeneral.FirstOrDefault(e => string.Equals(e.Nombre.Trim(), ev.Nombre.Trim(), StringComparison.OrdinalIgnoreCase));
            return (mismo ?? estadosGeneral.FirstOrDefault(e => e.EsTerminal == ev.EsTerminal) ?? estadosGeneral[0]).Id;
        }

        foreach (var t in tareas.Where(t => mover.Contains(t.Id)))
        {
            t.TableroId = generalId;
            t.EstadoId = Mapear(t.EstadoId);
        }
        await _db.SaveChangesAsync(ct);
        return mover.Count;
    }

    public async Task<Guid?> ObtenerTableroTareasConfigAsync(CancellationToken ct)
        => (await _db.PqrsdTareasConfigs.AsNoTracking().FirstOrDefaultAsync(ct))?.TableroId;

    // Id del tablero de Tareas que usa PQRSD (garantizado: crea el default si no existe). Lo consume el
    // componente TableroTareas embebido en el modal del PQRSD.
    public Task<Guid> ObtenerTableroPqrsdIdAsync(CancellationToken ct) => AsegurarTableroPqrsdAsync(ct);

    public async Task GuardarTableroTareasConfigAsync(Guid? tableroId, CancellationToken ct)
    {
        if (tableroId is Guid tid && !await _db.Tableros.AnyAsync(t => t.Id == tid, ct))
            throw new InvalidOperationException("El tablero elegido no existe.");
        var cfg = await _db.PqrsdTareasConfigs.FirstOrDefaultAsync(ct);
        if (cfg is null) { cfg = new PqrsdTareasConfig { TableroId = tableroId }; _db.PqrsdTareasConfigs.Add(cfg); }
        else cfg.TableroId = tableroId;
        await _db.SaveChangesAsync(ct);
    }
}
