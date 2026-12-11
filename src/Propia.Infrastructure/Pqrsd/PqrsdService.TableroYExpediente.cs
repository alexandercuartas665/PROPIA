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
        if (await _db.PqrsdEstados.AnyAsync(e => e.Nombre.ToLower() == nom.ToLower(), ct))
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
        if (await _db.PqrsdEstados.AnyAsync(x => x.Id != id && x.Nombre.ToLower() == nom.ToLower(), ct))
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
        // Las etapas base sostienen el plazo legal: sin ellas los casos se quedarian en la columna equivocada.
        if (e.SemanticaLegal is not null)
            throw new InvalidOperationException($"\u00ab{e.Nombre}\u00bb es una etapa base y no se puede borrar. Puedes cambiarle el nombre o desactivarla.");
        var enUso = await _db.PqrsdExpedientes.Where(x => x.EstadoId == id).Select(x => x.Archivado).ToListAsync(ct);
        if (enUso.Count > 0)
            throw new InvalidOperationException(enUso.All(a => a)
                ? "Hay casos cerrados que terminaron en esta columna, por eso no se puede borrar. Puedes desactivarla."
                : "Hay casos en esta columna. P\u00e1salos a otra columna antes de borrarla.");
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
        var terminado = await EstaTerminadoAsync(x, ct);
        // Cerrar pide motivo y respuesta: no se llega a una columna final arrastrando la tarjeta.
        if (!terminado && (col.EsTerminal || col.SemanticaLegal is EstadoPqrsd.Cerrada or EstadoPqrsd.ViaInternaAgotada))
            throw new InvalidOperationException("Para cerrar el caso usa \u00abCerrar caso\u00bb: ah\u00ed se elige el motivo y se escribe la respuesta.");
        if (terminado && !col.EsTerminal)
        {
            await ReabrirAsync(x, col, ct);
            return true;
        }
        x.EstadoId = col.Id;
        bool huboCambioLegal = false;
        // Si la columna arrastrada tiene semantica legal, sincronizar el enum legal (plazos/semaforo).
        if (col.SemanticaLegal is { } sem && sem != x.Estado)
        {
            var anterior = x.Estado;
            x.Estado = sem;
            _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
            {
                ExpedienteId = x.Id,
                EstadoAnterior = anterior,
                EstadoNuevo = sem,
                ActorUsuarioId = GetUsuarioActualId(),
                Origen = OrigenCambioEstado.Manual,
                Nota = $"Pas\u00f3 a \u00ab{col.Nombre}\u00bb"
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
                    $"Tu PQRSD {x.NumeroRadicado} cambi\u00f3 de estado",
                    $"Tu solicitud {x.NumeroRadicado} pas\u00f3 a \u00ab{col.Nombre}\u00bb.",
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
            ?? throw new InvalidOperationException("La f\u00f3rmula necesita una operaci\u00f3n y al menos un campo fuente.");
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
        if (await _db.PqrsdCampos.AnyAsync(c => c.Activo && c.Label.ToLower() == label.ToLower(), ct))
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
        if (await _db.PqrsdCampos.AnyAsync(x => x.Id != id && x.Activo && x.Label.ToLower() == label.ToLower(), ct))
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
        if (await _db.PqrsdCampos.AnyAsync(x => x.Id != id && x.Activo && x.Label.ToLower() == label.ToLower(), ct))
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
        if (activo && await _db.PqrsdCampos.AnyAsync(x => x.Id != id && x.Activo && x.Label.ToLower() == c.Label.ToLower(), ct))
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
        // Archivar saca el caso del tablero: solo si ya termino. Un caso abierto se cierra con su motivo.
        if (archivar && !await EstaTerminadoAsync(x, ct))
            throw new InvalidOperationException($"El caso {x.NumeroRadicado} sigue abierto. Ci\u00e9rralo con su motivo antes de archivarlo.");
        // Sacar de Cerrados un caso terminado es REABRIRLO: antes volvia a la lista activa pero seguia "Cerrada".
        if (!archivar && await EstaTerminadoAsync(x, ct)) { await ReabrirAsync(x, null, ct); return true; }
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

    // Terminado = estado legal cerrado, o una columna propia marcada como final sin significado legal.
    private async Task<bool> EstaTerminadoAsync(PqrsdExpediente x, CancellationToken ct)
        => x.Estado is EstadoPqrsd.Cerrada or EstadoPqrsd.ViaInternaAgotada
           || (x.EstadoId is { } col && await _db.PqrsdEstados.AnyAsync(e => e.Id == col && e.EsTerminal, ct));

    /// <summary>Reabre un caso terminado: vuelve a la lista activa en la columna dada (o En gestion), se le quita el
    /// cierre y queda en el historial. La respuesta que ya se dio no se borra.</summary>
    private async Task ReabrirAsync(PqrsdExpediente x, PqrsdEstado? destino, CancellationToken ct)
    {
        var anterior = x.Estado;
        x.Estado = destino?.SemanticaLegal ?? EstadoPqrsd.EnGestion;
        if (destino is not null) x.EstadoId = destino.Id;
        else await SincronizarColumnaLegalAsync(x, x.Estado, ct);
        x.FechaCierre = null;
        x.CerradoPorUsuarioId = null;
        x.MotivoCierreId = null;
        x.Archivado = false;
        x.ArchivadoAt = null;
        x.ArchivadoPorUsuarioId = null;
        x.AlertaPlazoNotificada = null;
        x.UpdatedAt = DateTimeOffset.UtcNow;
        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = x.Id,
            EstadoAnterior = anterior,
            EstadoNuevo = x.Estado,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = "Caso reabierto"
        });
        await _db.SaveChangesAsync(ct);
        if (x.RadicadorPersonaId == Guid.Empty) return;
        try
        {
            await _noti.EnviarEventoUsuarioAsync(x.RadicadorPersonaId,
                $"Tu PQRSD {x.NumeroRadicado} se reabri\u00f3",
                $"La administraci\u00f3n volvi\u00f3 a abrir tu solicitud {x.NumeroRadicado}. Te avisaremos cuando tengas respuesta.",
                "2.9", x.Id, _tenantContext.CurrentTenantId, Domain.Enums.PrioridadNotificacion.Normal, ct);
        }
        catch { /* el aviso no bloquea la reapertura */ }
    }

    // Reportar actividad: agrega un comentario libre al expediente (chat estilo Tareas).
    // Devuelve el comentario creado para que la UI lo agregue sin recargar, y notifica @menciones.
    public async Task<PqrsdComentarioDto?> ReportarActividadAsync(Guid id, ReportarActividadPqrsdRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Texto)) throw new InvalidOperationException("El texto de la actividad es obligatorio.");
        var exp = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (exp is null) return null;
        var uid = ActorActual().UsuarioId;
        var nombre = await ResolverNombreActorAsync(ct);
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
                $"Te mencionaron en {exp.NumeroRadicado}",
                $"Te mencionaron en el caso {exp.NumeroRadicado}: {resumen}",
                "2.9", exp.Id, tenantId, Domain.Enums.PrioridadNotificacion.Normal, ct);
    }

    // Genera una tarea interna (modulo 2.10) a partir del PQR y la vincula (TareaId). Idempotente.
    public async Task<Guid?> GenerarTareaAsync(Guid id, CancellationToken ct)
    {
        var x = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (x is null) return null;
        // Si la tarea se borro, el caso puede generar otra (antes devolvia un id muerto).
        if (x.TareaId is { } yaExiste && await _db.Tareas.AsNoTracking().AnyAsync(t => t.Id == yaExiste, ct)) return yaExiste;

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

        if (req.UnidadPrivadaId is { } uniId && uniId != x.UnidadPrivadaId
            && !await _db.UnidadesPrivadas.AsNoTracking().AnyAsync(u => u.Id == uniId, ct))
            throw new InvalidOperationException("La unidad elegida no existe en esta copropiedad.");

        var antes = (x.UnidadPrivadaId, x.AsignadoPersonaId, x.RadicadorPersonaId, x.Descripcion, x.MedioRecepcion, x.FechaRecibido);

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

        if (req.RadicadorPersonaId is { } radPid && radPid != Guid.Empty && radPid != x.RadicadorPersonaId)
        {
            await ValidarSolicitanteAsync(radPid, ct);
            x.RadicadorPersonaId = radPid;
        }

        if (!string.IsNullOrWhiteSpace(req.Descripcion))
        {
            var desc = req.Descripcion.Trim();
            if (desc.Length > 2000) throw new InvalidOperationException("La descripci\u00f3n no puede pasar de 2000 caracteres.");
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
                ValidarFechaRecibido(req.FechaRecibido);
                if (await EstaTerminadoAsync(x, ct))
                    throw new InvalidOperationException("El caso est\u00e1 cerrado. Re\u00e1brelo para cambiar la fecha de recibido.");
                x.FechaRecibido = req.FechaRecibido;
                // Recalcular el plazo legal desde la nueva fecha de recibido (o desde la radicacion si se limpia).
                await RecalcularPlazoAsync(x, ct);
            }
        }

        // Corregir el tipo o la categoria de un caso mal radicado.
        if (req.TipoId is { } tipoNuevo && tipoNuevo != x.TipoId)
        {
            var t = await _db.PqrsdTipos.AsNoTracking().FirstOrDefaultAsync(q => q.Id == tipoNuevo && q.Activo, ct)
                ?? throw new InvalidOperationException("El tipo seleccionado no existe o est\u00e1 desactivado.");
            if (await EstaTerminadoAsync(x, ct))
                throw new InvalidOperationException("El caso est\u00e1 cerrado. Re\u00e1brelo para cambiarle el tipo.");
            if (x.IdentidadReservada && t.Legal != TipoPqrsd.Denuncia)
                throw new InvalidOperationException("Este caso tiene la identidad reservada: solo puede ser una denuncia.");
            var deTipo = x.TipoId is { } tv ? await _db.PqrsdTipos.AsNoTracking().Where(q => q.Id == tv).Select(q => q.Nombre).FirstOrDefaultAsync(ct) : null;
            x.TipoId = t.Id;
            x.Tipo = t.Legal;
            await RecalcularPlazoAsync(x, ct);
            AnotarHistorial(x, $"Tipo: {deTipo ?? "-"} \u2192 {t.Nombre}. Vence el {x.FechaVencimiento:dd/MM/yyyy}");
        }
        if (req.CategoriaId is { } catNueva && catNueva != x.CategoriaId)
        {
            var c = await _db.PqrsdCategorias.AsNoTracking().FirstOrDefaultAsync(q => q.Id == catNueva && q.Activa, ct)
                ?? throw new InvalidOperationException("La categor\u00eda seleccionada no existe o est\u00e1 desactivada.");
            var deCat = await _db.PqrsdCategorias.AsNoTracking().Where(q => q.Id == x.CategoriaId).Select(q => q.Nombre).FirstOrDefaultAsync(ct);
            x.CategoriaId = c.Id;
            AnotarHistorial(x, $"Categor\u00eda: {deCat ?? "-"} \u2192 {c.Nombre}");
        }

        // Upsert de campos dinamicos.
        if (req.Campos is not null)
        {
            var existentes = await _db.PqrsdCampoValores.Where(v => v.ExpedienteId == id).ToListAsync(ct);
            var camposActivos = await _db.PqrsdCampos.AsNoTracking().Where(c => c.Activo).Select(c => c.Id).ToHashSetAsync(ct);
            foreach (var cv in req.Campos.Where(c => c is not null))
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

        await AnotarCambiosAsync(x, antes, ct);
        x.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        // Notificar al nuevo responsable del expediente (todos sus canales configurados).
        if (asignadoNuevo is { } respPid)
            await _noti.EnviarEventoUsuarioAsync(respPid, $"Caso asignado: {x.NumeroRadicado}",
                $"Te asignaron como responsable del caso {x.NumeroRadicado}. Vence el {FechaTexto(x.FechaVencimiento)}.", "2.9", x.Id,
                _tenantContext.CurrentTenantId, Domain.Enums.PrioridadNotificacion.Normal, ct);

        return true;
    }

    // Plazo = dia de recibido (o de radicado) + dias habiles del tipo + prorrogas ya dadas.
    private async Task RecalcularPlazoAsync(PqrsdExpediente x, CancellationToken ct)
    {
        int dias = 0;
        if (x.TipoId is { } tid)
            dias = await _db.PqrsdTipos.AsNoTracking().Where(t => t.Id == tid).Select(t => t.DiasHabiles).FirstOrDefaultAsync(ct);
        if (dias == 0)
            dias = (await _db.PqrsdConfiguracionPlazos.AsNoTracking().FirstOrDefaultAsync(p => p.Tipo == x.Tipo, ct))?.DiasHabiles ?? 15;
        x.FechaVencimiento = await _calendario.SumarDiasHabilesAsync(InicioPlazo(x), dias + x.ProrrogaDias, ct);
    }

    // Historial: quien cambio el responsable, la unidad, el solicitante, la descripcion o los datos de recepcion.
    // Con identidad reservada no se escribe ningun nombre ni unidad (delatarian a quien denuncia).
    private async Task AnotarCambiosAsync(PqrsdExpediente x,
        (Guid? Unidad, Guid? Asignado, Guid Radicador, string Descripcion, MedioRecepcionPqrsd? Medio, DateOnly? Recibido) antes,
        CancellationToken ct)
    {
        var notas = new List<string>();
        async Task<string> Persona(Guid? id) => id is not { } g || g == Guid.Empty ? "sin asignar"
            : (await _db.Personas.AsNoTracking().Where(p => p.Id == g).Select(p => (p.Nombres + " " + p.Apellidos).Trim()).FirstOrDefaultAsync(ct)) ?? "-";
        async Task<string> Unidad(Guid? id) => id is not { } g ? "sin unidad"
            : (await _db.UnidadesPrivadas.AsNoTracking().Where(u => u.Id == g).Select(u => u.Numero).FirstOrDefaultAsync(ct)) ?? "-";

        if (antes.Asignado != x.AsignadoPersonaId)
            notas.Add($"Responsable: {await Persona(antes.Asignado)} \u2192 {await Persona(x.AsignadoPersonaId)}");
        if (antes.Unidad != x.UnidadPrivadaId)
            notas.Add(x.IdentidadReservada ? "Unidad: cambio reservado" : $"Unidad: {await Unidad(antes.Unidad)} \u2192 {await Unidad(x.UnidadPrivadaId)}");
        if (antes.Radicador != x.RadicadorPersonaId)
            notas.Add(x.IdentidadReservada ? "Solicitante: cambio reservado" : $"Solicitante: {await Persona(antes.Radicador)} \u2192 {await Persona(x.RadicadorPersonaId)}");
        if (antes.Descripcion != x.Descripcion) notas.Add("Se edit\u00f3 la descripci\u00f3n");
        if (antes.Medio != x.MedioRecepcion) notas.Add("Se cambi\u00f3 el medio de recibido");
        if (antes.Recibido != x.FechaRecibido)
            notas.Add($"Fecha de recibido: {(x.FechaRecibido is { } fr ? fr.ToString("dd/MM/yyyy") : "sin fecha")}. Vence el {x.FechaVencimiento:dd/MM/yyyy}");
        foreach (var n in notas) AnotarHistorial(x, n);
    }

    // Anotacion sin cambio de estado (misma etapa antes y despues).
    private void AnotarHistorial(PqrsdExpediente x, string nota)
        => _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = x.Id,
            EstadoAnterior = x.Estado,
            EstadoNuevo = x.Estado,
            ActorUsuarioId = GetUsuarioActualId(),
            Origen = OrigenCambioEstado.Manual,
            Nota = nota.Length > 500 ? nota[..500] : nota
        });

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
