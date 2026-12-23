using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Integraciones;
using Propia.Domain.Entities;

namespace Propia.Infrastructure.InfraestructuraIa;

/// <summary>
/// Conversaciones guardadas de Paty (Paty Studio, /paty). Cada consulta filtra por usuario; la copropiedad la ponen
/// el filtro global y RLS. El historial que ve el modelo sale de la BD, no del cliente. Una propuesta se confirma UNA
/// vez (cambio de estado atomico) y al confirmarla solo pueden escribir las tools que propuso.
/// </summary>
public sealed partial class AsistentePatyService : IPatyConversacionesService
{
    private const string RolUsuario = "user";
    private const string RolPaty = "assistant";
    private const int MaxTextoImportado = 20000;
    private const string Detenida = "Respuesta detenida.";

    /// <summary>Llamadas = lo que se propuso, con sus datos exactos: al confirmar se ejecuta eso y no lo que el modelo recuerde.</summary>
    private sealed record PropuestaGuardada(string Estado, IReadOnlyList<string>? Tools = null, string? Llamadas = null);

    // =============================== historial ===============================

    public async Task<string?> NombreDeAsync(Guid personaId, CancellationToken ct = default)
        => (await _db.Personas.AsNoTracking().Where(x => x.Id == personaId).Select(x => x.Nombres).FirstOrDefaultAsync(ct))?
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();

    public async Task<IReadOnlyList<PatyConversacionDto>> ListarAsync(Guid usuarioId, CancellationToken ct = default, string? modulo = null)
    {
        // Sin mensajes = solo se adjunto un archivo y no se llego a preguntar: no ensucia el historial.
        var q = Mias(usuarioId).AsNoTracking().Where(x => x.Mensajes.Any());
        var clave = PatyModulos.Clave(modulo);
        q = modulo is null ? q.OrderByDescending(x => x.Fijada).ThenByDescending(x => x.ActividadAt)
            : q.Where(x => x.Modulo == clave).OrderByDescending(x => x.ActividadAt);
        return (await q.Take(PatyConversaciones.MaxLista).Select(x => new { x.Id, x.Titulo, x.Fijada, x.ActividadAt, x.Modulo }).ToListAsync(ct))
            .Select(x => new PatyConversacionDto(x.Id, x.Titulo, x.Fijada, x.ActividadAt, PatyModulos.Nombre(x.Modulo))).ToList();
    }

    public async Task<PatyConversacionDetalleDto?> ObtenerAsync(Guid usuarioId, Guid id, CancellationToken ct = default)
    {
        var c = await Mias(usuarioId).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return null;
        var msgs = await _db.PatyMensajes.AsNoTracking().Where(m => m.ConversacionId == id).OrderBy(m => m.Orden).ToListAsync(ct);
        var docs = await TarjetasAsync(id, ct);
        var widgets = await WidgetsAsync(id, ct);
        var integraciones = await IntegracionesAsync(id, ct);
        return new PatyConversacionDetalleDto(c.Id, c.Titulo, c.Fijada, c.ActividadAt, msgs.Select(m => ADto(m, docs, widgets, integraciones)).ToList(),
            PatyModo.Normalizar(c.Modo), LeerLista(c.ToolsApagadasJson), await AdjuntosAsync(id, ct));
    }

    public async Task<PatyConversacionDto> CrearAsync(Guid usuarioId, CrearPatyConversacionRequest req, CancellationToken ct = default)
    {
        var turnos = (req.Turnos ?? Array.Empty<PatyTurnoImportadoDto>())
            .Where(t => !string.IsNullOrWhiteSpace(t.Texto)).TakeLast(PatyConversaciones.MaxTurnosImportados).ToList();
        var ahora = DateTimeOffset.UtcNow;
        var c = new PatyConversacion
        {
            UsuarioId = usuarioId,
            ActividadAt = ahora,
            Modo = PatyModo.Normalizar(req.Modo),
            ToolsApagadasJson = Json(req.ToolsApagadas),
            Modulo = PatyModulos.Clave(req.Modulo),
            Titulo = PatyConversaciones.TituloDe(string.IsNullOrWhiteSpace(req.Texto) ? turnos.FirstOrDefault(t => t.Rol != RolPaty)?.Texto : req.Texto),
        };
        _db.PatyConversaciones.Add(c);
        for (var i = 0; i < turnos.Count; i++)
        {
            var t = turnos[i];
            var chips = t.Rol == RolPaty ? t.Herramientas ?? Array.Empty<string>() : Array.Empty<string>();
            var propuestas = chips.Where(h => h.EndsWith(AsistentePaty.SufijoPropuesta, StringComparison.Ordinal)).Select(SinSufijo).ToList();
            // Solo la ultima respuesta puede seguir esperando el boton.
            var estado = t.PropuestaPendiente && i == turnos.Count - 1 ? PatyPropuestaEstado.Pendiente : PatyPropuestaEstado.Ignorada;
            _db.PatyMensajes.Add(new PatyMensaje
            {
                ConversacionId = c.Id,
                Orden = i + 1,
                Rol = t.Rol == RolPaty ? RolPaty : RolUsuario,
                Contenido = PatyConversaciones.OcultarCredenciales(t.Texto.Length > MaxTextoImportado ? t.Texto[..MaxTextoImportado] : t.Texto),
                HerramientasJson = Json(chips.Select(SinSufijo).ToList()),
                PropuestaJson = propuestas.Count == 0 ? null : JsonSerializer.Serialize(new PropuestaGuardada(estado, propuestas)),
                EsError = t.Error && t.Rol == RolPaty,
            });
        }
        await _db.SaveChangesAsync(ct);
        return new PatyConversacionDto(c.Id, c.Titulo, c.Fijada, c.ActividadAt, PatyModulos.Nombre(c.Modulo));
    }

    public async Task<PatyConversacionDto?> ActualizarAsync(Guid usuarioId, Guid id, ActualizarPatyConversacionRequest req, CancellationToken ct = default)
    {
        var c = await Mias(usuarioId).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return null;
        if (req.Titulo is not null)
        {
            var t = req.Titulo.Trim();
            if (t.Length == 0) throw new InvalidOperationException("Escribe un t\u00edtulo para la conversaci\u00f3n.");
            if (t.Length > PatyConversaciones.MaxTitulo) throw new InvalidOperationException($"El t\u00edtulo admite m\u00e1ximo {PatyConversaciones.MaxTitulo} caracteres.");
            c.Titulo = t;
        }
        if (req.Fijada is bool f) c.Fijada = f;
        await _db.SaveChangesAsync(ct);
        return new PatyConversacionDto(c.Id, c.Titulo, c.Fijada, c.ActividadAt, PatyModulos.Nombre(c.Modulo));
    }

    public async Task<bool> EliminarAsync(Guid usuarioId, Guid id, CancellationToken ct = default)
    {
        var c = await Mias(usuarioId).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return false;
        c.EliminadaAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // =============================== conversar ===============================

    public async Task<bool> CancelarPropuestaAsync(Guid usuarioId, Guid id, CancellationToken ct = default)
    {
        var c = await Mias(usuarioId).FirstOrDefaultAsync(x => x.Id == id, ct);
        var ultimo = c is null ? null : await UltimosAsync(id, 1, ct) is { Count: 1 } l ? l[0] : null;
        if (ultimo is null || !await ResolverPropuestaAsync(ultimo, PatyPropuestaEstado.Cancelada, ct)) return false;
        Agregar(c!, ultimo.Orden + 1, RolUsuario, "Cancelar", propuesta: new PropuestaGuardada(PatyPropuestaEstado.Boton));
        Agregar(c!, ultimo.Orden + 2, RolPaty, "Listo, no hago ning\u00fan cambio. \u00bfTe ayudo con algo m\u00e1s?");
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<AsistenteRespuestaDto?> ResponderAsync(Guid usuarioId, AsistenteMensajeRequest req, string? bearerToken, CancellationToken ct = default,
        IReadOnlyCollection<string>? integraciones = null)
    {
        var ctx = req.Contexto ?? new AsistenteContextoDto();
        var c = req.ConversacionId is Guid cid ? await Mias(usuarioId).FirstOrDefaultAsync(x => x.Id == cid, ct) : null;
        if (c is null) return null;
        var cfg = await ConfigAsync(false, ct);
        if (cfg.Agente is null) return Falla(cfg.Incluida ? SinAgente : PatyAcceso.NoIncluida, ctx);

        var msgs = await UltimosAsync(c.Id, 3 * AsistentePaty.MaxTurnos, ct);
        var ultimo = msgs.Count > 0 ? msgs[^1] : null;
        PatyMensaje? propuesta = null, boton = null;
        IReadOnlyList<string>? permitidas = null;

        // El modo y las tools apagadas quedan en la conversacion: si el cliente no los manda, rigen los guardados.
        if (req.Modo is not null) c.Modo = PatyModo.Normalizar(req.Modo);
        if (req.ToolsApagadas is not null) c.ToolsApagadasJson = Json(req.ToolsApagadas.Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToList());
        var op = new Opciones(PatyModo.Normalizar(c.Modo), LeerLista(c.ToolsApagadasJson), usuarioId, await TextoAdjuntosAsync(c.Id, ct),
            ConTablas: await _db.PatyAdjuntos.AnyAsync(a => a.ConversacionId == c.Id && a.Filas != null, ct),
            Documentos: true, DocumentoAbierto: await TextoDocumentoAsync(c.Id, req.DocumentoId, ct),
            WidgetAbierto: await TextoWidgetAsync(usuarioId, req.WidgetId, ct), Integraciones: _integraciones is null ? null : integraciones,
            IntegracionAbierta: _integraciones is not null && req.IntegracionId is Guid iid ? await _integraciones.TextoAbiertaAsync(usuarioId, iid, ct) : null);
        if (req.ConfirmarAccion && op.Modo == PatyModo.Preguntar) return Falla(ConfirmarEnPreguntar, ctx);

        if (req.ConfirmarAccion)
        {
            var g = Leer(ultimo?.PropuestaJson);
            if (ultimo is null || g?.Tools is not { Count: > 0 } || !await ResolverPropuestaAsync(ultimo, PatyPropuestaEstado.Confirmada, ct))
                return Falla("Esa propuesta ya no est\u00e1 pendiente. P\u00eddela de nuevo si la necesitas.", ctx);
            (propuesta, permitidas) = (ultimo, g.Tools);
            op = op with { Confirmada = g.Llamadas };
            boton = Agregar(c, ultimo.Orden + 1, RolUsuario, AsistentePaty.BotonConfirmar(g.Tools.Select(t => t + AsistentePaty.SufijoPropuesta)),
                propuesta: new PropuestaGuardada(PatyPropuestaEstado.Boton));
        }
        else if (req.Reintentar)
        {
            // Repite la ultima pregunta escrita. Lo que hizo un boton (Crear / Confirmar) no se repite.
            var pregunta = ultimo?.Rol == RolPaty ? msgs.Count > 1 ? msgs[^2] : null : ultimo;
            if (pregunta is null || pregunta.Rol != RolUsuario || Leer(pregunta.PropuestaJson) is not null)
                return Falla("No hay una pregunta para reintentar.", ctx);
            if (ultimo!.Rol == RolPaty)
            {
                _db.PatyMensajes.Remove(ultimo);
                msgs.Remove(ultimo);
                await DescartarVersionAsync(ultimo, ct);
            }
        }
        else
        {
            var texto = (req.Turnos?.LastOrDefault(t => t.Rol != RolPaty)?.Texto ?? "").Trim();
            if (texto.Length == 0) return Falla("Escribe tu pregunta.", ctx);
            texto = PatyConversaciones.OcultarCredenciales(texto);   // ni al historial ni al modelo
            if (texto.Length > AsistentePaty.MaxTextoTurno) texto = texto[..AsistentePaty.MaxTextoTurno];
            // Una propuesta que el usuario ignora (sigue conversando) queda cerrada.
            if (ultimo is not null) await ResolverPropuestaAsync(ultimo, PatyPropuestaEstado.Ignorada, ct);
            if (msgs.Count == 0 && c.Titulo == PatyConversaciones.TituloVacio) c.Titulo = PatyConversaciones.TituloDe(texto);
            msgs.Add(Agregar(c, (ultimo?.Orden ?? 0) + 1, RolUsuario, texto));
        }
        await _db.SaveChangesAsync(ct);

        // Lo que fallo o se detuvo va como una nota: sin ella, el modelo contestaria tambien la pregunta anterior.
        var historial = msgs.Where(m => !ReferenceEquals(m, boton)).Select(m => new AsistenteTurnoDto(m.Rol, !m.EsError ? m.Contenido
            : m.Contenido.StartsWith(Detenida, StringComparison.Ordinal) ? "(El usuario detuvo esta respuesta: no la retomes salvo que la pida de nuevo.)"
            : "(No se pudo responder por un error.)")).ToList();
        if (msgs.Any(m => m.DocumentoId is not null))
        {
            // El documento no va en el historial (pesa y ya va el abierto): solo la constancia de que se entrego.
            var tarjetas = await TarjetasAsync(c.Id, ct);
            var conDoc = msgs.Where(m => !ReferenceEquals(m, boton)).ToList();
            for (var i = 0; i < conDoc.Count; i++)
                if (conDoc[i].DocumentoId is Guid did && tarjetas.TryGetValue(did, out var tj))
                    historial[i] = historial[i] with { Texto = historial[i].Texto + $"\n(Entregaste el documento \u00ab{tj.Titulo}\u00bb, versi\u00f3n {conDoc[i].DocumentoVersion}.)" };
        }
        var creados = new Artefactos();
        var reloj = Stopwatch.StartNew();
        AsistenteRespuestaDto r;
        IReadOnlyList<string> tools = Array.Empty<string>();
        try { (r, tools) = await ConversarAsync(cfg, ctx, historial, req.ConfirmarAccion, permitidas, op, bearerToken, ct, creados); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { r = Falla(Detenida, ctx); }
        var ms = (int)reloj.ElapsedMilliseconds;

        // De aqui en adelante se guarda aunque el usuario haya detenido la respuesta o cerrado la pagina.
        if (ct.IsCancellationRequested)
            r = Falla(req.ConfirmarAccion ? Detenida + " Revisa si el cambio alcanz\u00f3 a aplicarse." : Detenida, ctx);
        else if (!r.Ok && req.ConfirmarAccion && !tools.Any(AsistentePaty.EsEscritura))
        {
            // Fallo antes de ejecutar nada: la propuesta vuelve a quedar pendiente para poder pulsar el boton otra vez.
            var pendiente = JsonSerializer.Serialize(new PropuestaGuardada(PatyPropuestaEstado.Pendiente, permitidas, op.Confirmada));
            await _db.PatyMensajes.Where(m => m.Id == propuesta!.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(m => m.PropuestaJson, pendiente), CancellationToken.None);
            _db.PatyMensajes.Remove(boton!);
            await _db.SaveChangesAsync(CancellationToken.None);
            return r;
        }

        var orden = (boton ?? msgs[^1]).Orden + 1;
        var nuevas = r.Propuesta ? r.Herramientas.Where(h => h.EndsWith(AsistentePaty.SufijoPropuesta, StringComparison.Ordinal)).Select(SinSufijo).ToList() : null;
        var guardada = nuevas is not null ? new PropuestaGuardada(PatyPropuestaEstado.Pendiente, nuevas, creados.Llamadas)
            : r.ToolApagada is not null ? new PropuestaGuardada(PatyPropuestaEstado.ToolApagada, new[] { r.ToolApagada }) : null;
        var msg = Agregar(c, orden, RolPaty, r.Ok ? r.Texto! : r.Error!, tools, guardada, ms, !r.Ok);
        if (r.Ok && creados.Documento is not null) await GuardarDocumentoAsync(c.Id, creados.Documento, req.DocumentoId, msg);
        if (r.Ok && creados.Widget is not null) await GuardarWidgetAsync(usuarioId, c.Id, creados.Widget, req.WidgetId, msg);
        IntegracionTarjetaDto? integracion = null;
        if (r.Ok && creados.Integracion is not null && _integraciones is not null)
        {
            integracion = await _integraciones.GuardarBorradorAsync(usuarioId, c.Id, creados.Integracion, req.IntegracionId, CancellationToken.None);
            msg.IntegracionId = integracion.Id;
        }
        await _db.SaveChangesAsync(CancellationToken.None);
        return r with
        {
            DuracionMs = ms,
            Documento = msg.DocumentoId is Guid d ? (await TarjetasAsync(c.Id, CancellationToken.None)).GetValueOrDefault(d) : null,
            Integracion = integracion,
            Widget = msg.WidgetId is Guid w ? (await WidgetsAsync(c.Id, CancellationToken.None)).GetValueOrDefault(w) : null
        };
    }

    // =============================== documentos ===============================

    private async Task<Dictionary<Guid, PatyDocumentoTarjetaDto>> TarjetasAsync(Guid conversacionId, CancellationToken ct)
        => await _db.PatyDocumentos.AsNoTracking().Where(d => d.ConversacionId == conversacionId)
            .Select(d => new { d.Id, d.Tipo, d.Titulo, N = _db.PatyDocumentoVersiones.Where(v => v.DocumentoId == d.Id).Max(v => (int?)v.N) ?? 0 })
            .ToDictionaryAsync(d => d.Id, d => new PatyDocumentoTarjetaDto(d.Id, d.Tipo, d.Titulo, d.N, d.N), ct);

    /// <summary>El documento abierto en el panel (su ultima version) para que el modelo lo ajuste. Null = ninguno de esta conversacion.</summary>
    private async Task<string?> TextoDocumentoAsync(Guid conversacionId, Guid? documentoId, CancellationToken ct)
    {
        if (documentoId is not Guid id) return null;
        var d = await _db.PatyDocumentos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.ConversacionId == conversacionId, ct);
        if (d is null) return null;
        var v = await _db.PatyDocumentoVersiones.AsNoTracking().Where(x => x.DocumentoId == id).OrderByDescending(x => x.N).FirstOrDefaultAsync(ct);
        return v is null ? null : $"Tipo: {d.Tipo}. Titulo: {d.Titulo}. Version {v.N}{(v.AutorEsUsuario ? ", editada a mano por el usuario: respeta sus cambios" : "")}.\n{v.Html}";
    }

    /// <summary>Guarda lo redactado: version nueva del documento abierto si el modelo lo ajusto; si no, documento nuevo.</summary>
    private async Task GuardarDocumentoAsync(Guid conversacionId, PatyDocumentoBloque b, Guid? abierto, PatyMensaje msg)
    {
        string html;
        try { html = PatyDocumentosService.Sanear(b.Html); } catch (InvalidOperationException) { return; }
        if (PatyDocumentosService.TextoPlano(html).Length == 0) return;
        var d = b.EsVersion && abierto is Guid id ? await _db.PatyDocumentos.FirstOrDefaultAsync(x => x.Id == id && x.ConversacionId == conversacionId, CancellationToken.None) : null;
        var n = 1;
        if (d is null)
        {
            d = new PatyDocumento { ConversacionId = conversacionId, Tipo = b.Tipo, Titulo = b.Titulo };
            _db.PatyDocumentos.Add(d);
        }
        else
        {
            n = (await _db.PatyDocumentoVersiones.Where(v => v.DocumentoId == d.Id).MaxAsync(v => (int?)v.N, CancellationToken.None) ?? 0) + 1;
            d.Titulo = b.Titulo;
        }
        _db.PatyDocumentoVersiones.Add(new PatyDocumentoVersion { DocumentoId = d.Id, N = n, Html = html, Nota = n == 1 ? "Primera versi\u00f3n" : b.Nota ?? "Ajuste" });
        (msg.DocumentoId, msg.DocumentoVersion) = (d.Id, n);
    }

    /// <summary>Al reintentar, la version que creo la respuesta descartada se va con ella (si nadie edito encima ni se uso).</summary>
    private async Task DescartarVersionAsync(PatyMensaje m, CancellationToken ct)
    {
        // Un widget que nadie fijo ni cambio despues tambien se va con la respuesta descartada.
        if (m.WidgetId is Guid wid && m.WidgetVersion is 1)
            await _db.PatyWidgets.Where(w => w.Id == wid && w.Version == 1 && !w.Fijado).ExecuteDeleteAsync(ct);
        // Igual un borrador de integracion que nadie toco (sin direccion propia, credencial ni prueba).
        if (m.IntegracionId is Guid iid)
            await _db.Integraciones.Where(i => i.Id == iid && i.Estado == IntegracionEstado.Borrador && i.SecretoCifrado == null && i.UpdatedAt == null
                && !_db.IntegracionEjecuciones.Any(e => e.IntegracionId == i.Id)).ExecuteDeleteAsync(ct);
        if (m.DocumentoId is not Guid id || m.DocumentoVersion is not int n) return;
        if (await _db.PatyDocumentoVersiones.AnyAsync(v => v.DocumentoId == id && v.N > n, ct) || await _db.PatyDocumentos.AnyAsync(d => d.Id == id && d.AccionVersion == n, ct)) return;
        await _db.PatyDocumentoVersiones.Where(v => v.DocumentoId == id && v.N == n).ExecuteDeleteAsync(ct);
        if (n == 1) await _db.PatyDocumentos.Where(d => d.Id == id).ExecuteDeleteAsync(ct);
    }

    // =============================== widgets ===============================

    private async Task<Dictionary<Guid, PatyWidgetTarjetaDto>> WidgetsAsync(Guid conversacionId, CancellationToken ct)
        => (await _db.PatyWidgets.AsNoTracking().Where(w => w.ConversacionId == conversacionId).ToListAsync(ct))
            .ToDictionary(w => w.Id, w => new PatyWidgetTarjetaDto(w.Id, w.Titulo, PatyWidgets.Indicador(w.Tool)?.Icono ?? "fi-rr-chart-histogram", w.Version, w.Version));

    private async Task<string?> TextoWidgetAsync(Guid usuarioId, Guid? widgetId, CancellationToken ct)
        => widgetId is Guid id && await _db.PatyWidgets.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id && w.UsuarioId == usuarioId, ct) is { } w
            ? $"titulo=\"{w.Titulo}\" tool=\"{w.Tool}\" vista=\"{w.Vista}\" parametros={w.ParametrosJson}" : null;

    private async Task GuardarWidgetAsync(Guid usuarioId, Guid conversacionId, PatyWidgetBloque b, Guid? abierto, PatyMensaje msg)
    {
        var w = b.EsVersion && abierto is Guid id ? await _db.PatyWidgets.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == usuarioId, CancellationToken.None) : null;
        var nueva = w is null;
        if (w is null)
        {
            w = new PatyWidget { UsuarioId = usuarioId, ConversacionId = conversacionId };
            _db.PatyWidgets.Add(w);
        }
        msg.WidgetVersion = PatyWidgetsService.AgregarVersion(w, b.Titulo, nueva ? "Primera versi\u00f3n" : b.Nota ?? "Ajuste", b.Config);
        msg.WidgetId = w.Id;
    }

    private async Task<Dictionary<Guid, IntegracionTarjetaDto>> IntegracionesAsync(Guid conversacionId, CancellationToken ct)
        => _integraciones is null ? new() : (await _integraciones.TarjetasAsync(conversacionId, ct)).ToDictionary(i => i.Id);

    // =============================== utilidades ===============================

    private IQueryable<PatyConversacion> Mias(Guid usuarioId)
        => _db.PatyConversaciones.Where(x => x.UsuarioId == usuarioId && x.EliminadaAt == null);

    private async Task<List<PatyMensaje>> UltimosAsync(Guid conversacionId, int n, CancellationToken ct)
    {
        var l = await _db.PatyMensajes.AsNoTracking().Where(m => m.ConversacionId == conversacionId).OrderByDescending(m => m.Orden).Take(n).ToListAsync(ct);
        l.Reverse();
        return l;
    }

    /// <summary>Pasa una propuesta pendiente a otro estado. Atomico: con dos clics (o dos pestanas) solo gana uno.</summary>
    private async Task<bool> ResolverPropuestaAsync(PatyMensaje m, string estado, CancellationToken ct)
    {
        if (Leer(m.PropuestaJson) is not { Estado: PatyPropuestaEstado.Pendiente } g) return false;
        var antes = m.PropuestaJson;
        var despues = JsonSerializer.Serialize(g with { Estado = estado });
        return await _db.PatyMensajes.Where(x => x.Id == m.Id && x.PropuestaJson == antes)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.PropuestaJson, despues), ct) == 1;
    }

    private PatyMensaje Agregar(PatyConversacion c, int orden, string rol, string texto, IReadOnlyList<string>? tools = null,
        PropuestaGuardada? propuesta = null, int? ms = null, bool error = false)
    {
        var m = new PatyMensaje
        {
            ConversacionId = c.Id,
            Orden = orden,
            Rol = rol,
            Contenido = texto,
            HerramientasJson = Json(tools),
            PropuestaJson = propuesta is null ? null : JsonSerializer.Serialize(propuesta),
            DuracionMs = ms,
            EsError = error,
        };
        _db.PatyMensajes.Add(m);
        c.ActividadAt = DateTimeOffset.UtcNow;
        return m;
    }

    private static PatyMensajeDto ADto(PatyMensaje m, IReadOnlyDictionary<Guid, PatyDocumentoTarjetaDto> docs, IReadOnlyDictionary<Guid, PatyWidgetTarjetaDto> widgets,
        IReadOnlyDictionary<Guid, IntegracionTarjetaDto> integraciones)
    {
        var tools = LeerLista(m.HerramientasJson);
        var g = Leer(m.PropuestaJson);
        var falta = g?.Estado == PatyPropuestaEstado.ToolApagada ? g.Tools?.FirstOrDefault() : null;
        var chips = tools.Select(t => falta is null && g?.Tools?.Contains(t, StringComparer.OrdinalIgnoreCase) == true ? t + AsistentePaty.SufijoPropuesta : t).ToList();
        var deBoton = g?.Estado == PatyPropuestaEstado.Boton;
        return new PatyMensajeDto(m.Id, m.Rol == RolUsuario, m.Contenido, chips, deBoton || falta is not null ? null : g?.Estado,
            m.Rol == RolUsuario || m.EsError ? Array.Empty<AsistenteEnlaceDto>() : Enlaces(tools, null), m.DuracionMs, m.EsError, deBoton, falta,
            m.DocumentoId is Guid d && docs.TryGetValue(d, out var t) ? t with { Version = m.DocumentoVersion ?? t.Versiones } : null,
            m.WidgetId is Guid w && widgets.TryGetValue(w, out var tw) ? tw with { Version = m.WidgetVersion ?? tw.Versiones } : null,
            m.IntegracionId is Guid i ? integraciones.GetValueOrDefault(i) : null);
    }

    private static string SinSufijo(string chip)
        => chip.EndsWith(AsistentePaty.SufijoPropuesta, StringComparison.Ordinal) ? chip[..^AsistentePaty.SufijoPropuesta.Length] : chip;

    private static string? Json(IReadOnlyList<string>? lista) => lista is { Count: > 0 } ? JsonSerializer.Serialize(lista) : null;

    private static IReadOnlyList<string> LeerLista(string? json)
    {
        if (string.IsNullOrEmpty(json)) return Array.Empty<string>();
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? new(); } catch (JsonException) { return Array.Empty<string>(); }
    }

    private static PropuestaGuardada? Leer(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize<PropuestaGuardada>(json); } catch (JsonException) { return null; }
    }
}
