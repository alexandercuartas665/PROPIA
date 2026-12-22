using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Canales;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Application.MiCopropiedad;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Asistente "Propia" en los canales: un integrante interno lo llama con @Propia y el agente del sistema
/// (PlantillaAgente.ClaveAsistenteCanal) responde con herramientas LOCALES que corren en este request (tenant y
/// usuario actuales): consultas de datos reales y PROPUESTAS de crear unidad, PQRSD o tarea. La propuesta queda en el
/// mensaje (PropuestaJson, estado pendiente) y solo se ejecuta cuando un integrante la confirma; el permiso del modulo
/// de destino lo exige el controller. La respuesta es solo del equipo (VisibleExternos = false).
/// </summary>
public sealed class CanalAsistenteService : ICanalAsistenteService
{
    private const int MaxLista = 15;
    private const int MaxCaracteresConversacion = 12000;
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly PropiaDbContext _db;
    private readonly IHttpContextAccessor _http;
    private readonly ITenantContext _tenant;
    private readonly ICanalesService _canales;
    private readonly ICanalAccionesService _acciones;
    private readonly IAgentesSistema _agentes;
    private readonly IAiInferenceService _ia;
    private readonly IMiCopropiedadService _mico;
    private readonly IPqrsdService _pqrsd;
    private readonly ILogger<CanalAsistenteService> _logger;
    private readonly IPatyAccesoService? _paty;

    public CanalAsistenteService(PropiaDbContext db, IHttpContextAccessor http, ITenantContext tenant, ICanalesService canales,
        ICanalAccionesService acciones, IAgentesSistema agentes, IAiInferenceService ia, IMiCopropiedadService mico,
        IPqrsdService pqrsd, ILogger<CanalAsistenteService> logger, IPatyAccesoService? paty = null)
    {
        _db = db; _http = http; _tenant = tenant; _canales = canales; _acciones = acciones; _agentes = agentes; _ia = ia;
        _mico = mico; _pqrsd = pqrsd; _logger = logger; _paty = paty;
    }

    // =============================== Preguntar ===============================

    public async Task<CanalMensajeDto?> PreguntarAsync(Guid canalId, Guid mensajeId, CancellationToken ct)
    {
        var c = await _canales.ObtenerAsync(canalId, ct);
        if (c is null) return null;
        if (c.Archivado) throw new InvalidOperationException("El canal est\u00e1 archivado.");
        var pregunta = await _db.CanalMensajes.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mensajeId && m.CanalId == canalId, ct)
            ?? throw new InvalidOperationException("No encontr\u00e9 el mensaje para Propia.");
        if (pregunta.Tipo != TipoMensajeCanal.Normal || pregunta.AutorClase != ClaseMiembroCanal.Interno || !AsistenteCanalAgente.EsMencion(pregunta.Texto))
            throw new InvalidOperationException("Ese mensaje no le habla a @Propia.");
        if (_paty is not null && await _paty.MotivoBloqueoAsync(ct) is { } bloqueo) throw new InvalidOperationException(bloqueo);

        var agente = await _agentes.AsegurarAsync(PlantillaAgente.ClaveAsistenteCanal, ct)
            ?? throw new InvalidOperationException("No hay un agente \u00abPropia\u00bb disponible. P\u00eddelo al Super Admin (Plantillas de agentes IA).");
        if (!agente.Activo)
            throw new InvalidOperationException("El agente \u00abPropia\u00bb est\u00e1 inactivo en esta copropiedad (IA > Agentes).");

        var contexto = await ContextoAsync(c, pregunta, ct);
        var sesion = new Sesion(c, pregunta.Hilo);
        AiChatResult res;
        try
        {
            using var origenIa = IaOrigen.Fijar(IaOrigen.AsistenteCanal);
            res = await _ia.ChatConHerramientasAsync(agente.Id, new[] { new AiChatTurn("user", contexto) }, Herramientas,
                (call, token) => EjecutarAsync(sesion, call, token), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not InvalidOperationException)
        {
            _logger.LogError(ex, "[Canales] Error del asistente en el canal {CanalId}", canalId);
            throw new InvalidOperationException("Propia no pudo responder. Intenta de nuevo.");
        }
        if (!res.Ok && ErroresIa.Amable(res.Error, "Paty") is { } amable)
        {
            _logger.LogWarning("[Canales] Fallo del proveedor de IA en el canal {CanalId}: {Error}", canalId, res.Error);
            throw new InvalidOperationException(amable);
        }
        if (!res.Ok) throw new InvalidOperationException(res.Error ?? "Propia no est\u00e1 disponible en este momento.");

        var texto = (res.Text ?? "").Replace("**", "").Trim();
        if (texto.Length == 0)
            texto = sesion.Propuesta is not null ? "Te dejo la propuesta para que la revises y la confirmes." : "No tengo una respuesta para eso.";

        var msg = new CanalMensaje
        {
            CanalId = canalId,
            Hilo = pregunta.Hilo,
            Tipo = TipoMensajeCanal.Asistente,
            AutorNombre = AsistenteCanalAgente.Nombre,
            Via = ViaCanal.App,
            Texto = Corto(texto, 3900),
            Icono = "fi-rr-sparkles",
            VisibleExternos = false,
            PropuestaJson = sesion.Propuesta?.Serializar(),
            PropuestaEstado = sesion.Propuesta is null ? null : CanalPropuesta.Pendiente,
        };
        _db.CanalMensajes.Add(msg);
        await _db.SaveChangesAsync(ct);
        await AlinearUltimoAsync(canalId, msg.CreatedAt, ct);
        return CanalesService.MapMensaje(msg);
    }

    /// <summary>Lo que el agente lee: el canal, su registro, los integrantes, la conversacion reciente y la pregunta.</summary>
    private async Task<string> ContextoAsync(CanalDetalleDto c, CanalMensaje pregunta, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var hoy = DateTimeOffset.UtcNow.ToOffset(Colombia);
        sb.Append("Hoy es ").Append(hoy.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)).Append(".\n");
        sb.Append("Canal: ").Append(c.Nombre).Append(" (").Append(c.Tipo switch { TipoCanal.Caso => "caso", TipoCanal.Consulta => "inteligente", _ => "tema" }).Append(")\n");
        var ancla = c.Ancla;
        if (pregunta.Hilo != CanalMensaje.HiloGeneral && Guid.TryParse(pregunta.Hilo, out var rid))
        {
            var regs = await _canales.RegistrosCanalAsync(c.Id, ct) ?? Array.Empty<CanalRegistroHiloDto>();
            if (regs.FirstOrDefault(r => r.Id == rid) is { } r && c.Modulo is { } mod)
                ancla = new CanalAnclaDto(mod, rid, $"{r.Codigo} \u00b7 {r.Titulo}", CanalModuloAncla.Ruta(mod, rid));
        }
        if (ancla is { } an)
        {
            var reg = (await _canales.RegistrosAsync(an.Modulo, null, an.RegistroId, ct)).FirstOrDefault();
            sb.Append("Registro del caso: ").Append(CanalModuloAncla.Etiqueta(an.Modulo)).Append(' ').Append(an.Etiqueta);
            if (!string.IsNullOrWhiteSpace(reg?.Sub)) sb.Append(" | estado: ").Append(reg.Sub);
            sb.Append('\n');
        }
        var internos = c.Miembros.Where(m => m.Clase == ClaseMiembroCanal.Interno).Select(m => m.Nombre);
        sb.Append("Equipo del canal: ").Append(string.Join(", ", internos)).Append('\n');
        var externos = c.Miembros.Where(m => m.Clase != ClaseMiembroCanal.Interno).Select(m => $"{m.Nombre} ({(m.Clase == ClaseMiembroCanal.Proveedor ? "proveedor" : "residente")})").ToList();
        if (externos.Count > 0) sb.Append("Externos del canal: ").Append(string.Join(", ", externos)).Append('\n');

        var previos = await _db.CanalMensajes.AsNoTracking()
            .Where(m => m.CanalId == c.Id && m.Hilo == pregunta.Hilo && m.CreatedAt < pregunta.CreatedAt && m.Tipo != TipoMensajeCanal.Resumen)
            .OrderByDescending(m => m.CreatedAt).Take(AsistenteCanalAgente.MaxMensajesContexto).ToListAsync(ct);
        previos.Reverse();
        if (previos.Count > 0)
        {
            var conv = new StringBuilder();
            foreach (var m in previos)
            {
                conv.Append('[').Append(m.CreatedAt.ToOffset(Colombia).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)).Append("] ")
                    .Append(m.Tipo == TipoMensajeCanal.Hito ? "HITO" : (m.AutorNombre ?? "Integrante"))
                    .Append(": ").Append(m.Texto.Replace('\n', ' ')).Append('\n');
            }
            var t = conv.ToString();
            if (t.Length > MaxCaracteresConversacion) t = "(...)\n" + t[^MaxCaracteresConversacion..];
            sb.Append("\nConversacion reciente (mas antigua primero):\n").Append(t);
        }
        sb.Append("\nPregunta de ").Append(pregunta.AutorNombre ?? "un integrante").Append(": ").Append(pregunta.Texto);
        return sb.ToString();
    }

    // =============================== Herramientas ===============================

    private sealed class Sesion
    {
        public Sesion(CanalDetalleDto canal, string hilo) { Canal = canal; Hilo = hilo; }
        public CanalDetalleDto Canal { get; }
        public string Hilo { get; }
        public CanalPropuesta? Propuesta { get; set; }
    }

    private static AiToolSpec Spec(string nombre, string descripcion, string schema) => new(nombre, descripcion, schema);
    private const string SinParametros = """{"type":"object","properties":{}}""";

    internal static readonly IReadOnlyList<AiToolSpec> Herramientas = new[]
    {
        Spec("resumen_copropiedad", "Resumen de la copropiedad: nombre, cantidad de unidades, zonas comunes, equipos, contratos, consejo y completitud de la ficha.", SinParametros),
        Spec("contratos", "Contratos de servicios con estado, fecha de fin, dias para vencer y valor. Con soloPorVencer=true devuelve solo los que estan por vencer o ya vencidos.",
            """{"type":"object","properties":{"soloPorVencer":{"type":"boolean","description":"true = solo los por vencer o vencidos"}}}"""),
        Spec("pqrsd_resumen", "Resumen de la bandeja de PQRSD: totales por estado, por vencer y vencidos, y los casos abiertos mas urgentes.", SinParametros),
        Spec("pqrsd_detalle", "Detalle de un PQRSD por su radicado (ej. PQRSD-2026-0011): tipo, categoria, estado, unidad, responsable, plazo, descripcion y respuesta.",
            """{"type":"object","properties":{"radicado":{"type":"string","description":"Numero de radicado"}},"required":["radicado"]}"""),
        Spec("pqrsd_catalogo", "Tipos y categorias de PQRSD validos en esta copropiedad.", SinParametros),
        Spec("unidades_buscar", "Busca unidades privadas por numero o codigo (ej. T4-101). Devuelve las coincidencias y el total de unidades.",
            """{"type":"object","properties":{"texto":{"type":"string","description":"Numero o parte del codigo; vacio = las primeras"}}}"""),
        Spec("tareas_abiertas", "Tareas abiertas (no completadas): total y las mas urgentes con responsable y fecha de vencimiento.", SinParametros),
        Spec("proponer_unidad", "PROPONE crear una unidad privada. No la crea: el usuario la confirma con un boton.",
            """{"type":"object","properties":{"numero":{"type":"string","description":"Codigo de la unidad, ej. T4-101"},"tipo":{"type":"string","description":"Apartamento, Casa, Local, Oficina, Bodega, Parqueadero, Deposito o UtilCuarto"},"piso":{"type":"integer"},"coeficiente":{"type":"number","description":"Coeficiente de copropiedad en porcentaje (0 a 100)"},"areaM2":{"type":"number"}},"required":["numero","tipo"]}"""),
        Spec("proponer_pqrsd", "PROPONE radicar un PQRSD. No lo radica: el usuario lo confirma con un boton.",
            """{"type":"object","properties":{"tipo":{"type":"string","description":"Tipo segun pqrsd_catalogo (Peticion, Queja, Reclamo, ...)"},"descripcion":{"type":"string","description":"Narrativa del caso, minimo 20 caracteres"},"categoria":{"type":"string"},"unidad":{"type":"string","description":"Numero de la unidad relacionada"}},"required":["tipo","descripcion"]}"""),
        Spec("proponer_tarea", "PROPONE crear una tarea ligada a este canal (y a su registro si es un caso). No la crea: el usuario la confirma con un boton.",
            """{"type":"object","properties":{"titulo":{"type":"string"},"descripcion":{"type":"string"},"asignado":{"type":"string","description":"Nombre de un integrante del equipo del canal"},"fechaVencimiento":{"type":"string","description":"AAAA-MM-DD"}},"required":["titulo"]}"""),
    };

    private async Task<string> EjecutarAsync(Sesion s, AiToolCall call, CancellationToken ct)
    {
        JsonElement a;
        try { a = JsonDocument.Parse(string.IsNullOrWhiteSpace(call.ArgumentsJson) ? "{}" : call.ArgumentsJson).RootElement; }
        catch (JsonException) { return "Argumentos invalidos (JSON)."; }

        return call.Name switch
        {
            "resumen_copropiedad" => await ResumenCopropiedadAsync(ct),
            "contratos" => await ContratosAsync(Bool(a, "soloPorVencer"), ct),
            "pqrsd_resumen" => await PqrsdResumenAsync(ct),
            "pqrsd_detalle" => await PqrsdDetalleAsync(Str(a, "radicado"), ct),
            "pqrsd_catalogo" => await PqrsdCatalogoAsync(ct),
            "unidades_buscar" => await UnidadesAsync(Str(a, "texto"), ct),
            "tareas_abiertas" => await TareasAbiertasAsync(ct),
            "proponer_unidad" => await ProponerUnidadAsync(s, a, ct),
            "proponer_pqrsd" => await ProponerPqrsdAsync(s, a, ct),
            "proponer_tarea" => ProponerTarea(s, a),
            _ => $"La herramienta '{call.Name}' no existe.",
        };
    }

    private async Task<string> ResumenCopropiedadAsync(CancellationToken ct)
    {
        if (_tenant.CurrentTenantId is not Guid tid) return "Sin copropiedad activa.";
        var r = await _mico.GetResumenAsync(tid, ct);
        if (r is null) return "No encontre la copropiedad.";
        return Ser(new
        {
            nombre = r.Identidad.Nombre,
            unidades = r.CantidadUnidades,
            coeficientesTotalPct = r.CoeficientesTotalPct,
            zonasComunes = r.CantidadZonasComunes,
            equipos = r.CantidadEquipos,
            contratos = r.CantidadContratos,
            miembrosConsejo = r.CantidadMiembrosConsejo,
            completitudFichaPct = r.CompletitudPct,
        });
    }

    private async Task<string> ContratosAsync(bool soloPorVencer, CancellationToken ct)
    {
        var todos = await _mico.ListContratosAsync(ct);
        var lista = (soloPorVencer ? todos.Where(x => x.AlertaVencimiento) : todos)
            .OrderBy(x => x.DiasParaVencer ?? int.MaxValue).Take(25)
            .Select(x => new
            {
                numero = x.NumeroContrato,
                proveedor = x.Proveedor,
                servicio = x.TipoServicioTexto ?? x.Tipo.ToString(),
                estado = x.Estado.ToString(),
                fechaFin = x.FechaFin?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                diasParaVencer = x.DiasParaVencer,
                valorMensual = x.ValorMensual,
                renovacionAutomatica = x.RenovacionAutomatica,
            }).ToList();
        return Ser(new { total = todos.Count, mostrados = lista.Count, contratos = lista });
    }

    private async Task<string> PqrsdResumenAsync(CancellationToken ct)
    {
        var b = await _pqrsd.GetBandejaAsync(null, null, null, null, false, ct);
        var abiertos = b.Items.Where(i => i.Estado is EstadoPqrsd.Recibida or EstadoPqrsd.EnGestion)
            .OrderBy(i => i.DiasHastaVencimiento).Take(MaxLista)
            .Select(i => new
            {
                radicado = i.NumeroRadicado,
                tipo = i.TipoNombre ?? i.Tipo.ToString(),
                categoria = i.CategoriaNombre,
                estado = i.Estado.ToString(),
                unidad = i.UnidadNumero,
                responsable = i.AsignadoNombre,
                vence = i.FechaVencimiento.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                diasHastaVencimiento = i.DiasHastaVencimiento,
                resumen = Corto(i.DescripcionResumen, 140),
            }).ToList();
        var k = b.Kpis;
        return Ser(new { k.Total, k.Recibidas, k.EnGestion, k.Respondidas, k.Cerradas, k.PorVencer, k.Vencidas, abiertosMasUrgentes = abiertos });
    }

    private async Task<string> PqrsdDetalleAsync(string? radicado, CancellationToken ct)
    {
        var rad = (radicado ?? "").Trim();
        if (rad.Length == 0) return "Indica el radicado.";
        var id = await _db.PqrsdExpedientes.AsNoTracking()
            .Where(x => x.NumeroRadicado.ToLower() == rad.ToLower())
            .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (id is null) return $"No existe el PQRSD {rad} en esta copropiedad.";
        var d = await _pqrsd.GetExpedienteAsync(id.Value, ct);
        if (d is null) return $"No existe el PQRSD {rad} en esta copropiedad.";
        // Tareas ligadas: las creadas con el PQRSD como origen (desde su ficha o su canal) y la tarea directa.
        var tareas = await _db.Tareas.AsNoTracking()
            .Where(t => !t.Eliminada && ((t.ModuloOrigenCodigo == OrigenModulo.Pqrsd && t.ModuloOrigenEntidadId == d.Id) || t.Id == d.TareaId))
            .OrderBy(t => t.CreatedAt).Take(10)
            .Select(t => new
            {
                numero = t.NumeroTarea,
                titulo = t.Titulo,
                estado = t.Estado != null ? t.Estado.Nombre : null,
                completada = t.FechaCompletada != null,
                responsable = t.AsignadoPersona != null ? (t.AsignadoPersona.Nombres + " " + t.AsignadoPersona.Apellidos).Trim() : null,
                vence = t.FechaVencimiento,
            }).ToListAsync(ct);
        return Ser(new
        {
            radicado = d.NumeroRadicado,
            tipo = d.TipoNombre ?? d.Tipo.ToString(),
            categoria = d.CategoriaNombre,
            estado = d.Estado.ToString(),
            unidad = d.UnidadNumero,
            radicador = d.IdentidadReservada ? "(identidad reservada)" : d.RadicadorNombre,
            responsable = d.AsignadoNombre,
            radicadoEl = d.CreatedAt.ToOffset(Colombia).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            vence = d.FechaVencimiento.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            diasHastaVencimiento = d.DiasHastaVencimiento,
            semaforo = d.Semaforo.ToString(),
            descripcion = Corto(d.Descripcion, 600),
            respuesta = d.RespuestaAdmin is { } ra ? Corto(ra, 400) : null,
            tareasLigadas = tareas.Select(t => new { t.numero, t.titulo, t.estado, t.completada, t.responsable, vence = t.vence?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) }),
            ultimosCambios = d.Historial.OrderByDescending(h => h.CreatedAt).Take(3)
                .Select(h => $"{h.CreatedAt.ToOffset(Colombia):dd/MM} {h.EstadoAnterior}->{h.EstadoNuevo}").ToList(),
        });
    }

    private async Task<string> PqrsdCatalogoAsync(CancellationToken ct)
    {
        var tipos = (await _pqrsd.ListarTiposAsync(false, ct)).Where(t => t.Activo).OrderBy(t => t.Orden).Select(t => t.Nombre).ToList();
        var cats = (await _pqrsd.ListarCategoriasAsync(ct)).Where(x => x.Activa).OrderBy(x => x.Orden)
            .Select(x => x.EsPredeterminada ? x.Nombre + " (predeterminada)" : x.Nombre).ToList();
        return Ser(new { tipos, categorias = cats });
    }

    private async Task<string> UnidadesAsync(string? texto, CancellationToken ct)
    {
        var todas = await _mico.ListUnidadesAsync(ct);
        var q = (texto ?? "").Trim();
        var lista = (q.Length == 0 ? todas : todas.Where(u => u.Numero.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(u => u.Numero).Take(MaxLista)
            .Select(u => new { numero = u.Numero, tipo = u.Tipo.ToString(), piso = u.Piso, coeficiente = u.CoeficientePropiedad, areaM2 = u.AreaM2, estado = u.Estado })
            .ToList();
        return Ser(new { totalUnidades = todas.Count, coincidencias = lista });
    }

    /// <summary>Numeros como se leen en Colombia (coma decimal) en las tarjetas de propuesta.</summary>
    private static readonly CultureInfo EsCo = CultureInfo.GetCultureInfo("es-CO");

    private async Task<string> TareasAbiertasAsync(CancellationToken ct)
    {
        // Abiertas = ni eliminadas (papelera), ni cerradas, ni completadas: lo mismo que ve el tablero.
        var q = _db.Tareas.AsNoTracking().Where(t => !t.Eliminada && !t.Cerrada && t.FechaCompletada == null);
        var total = await q.CountAsync(ct);
        var lista = await q.OrderBy(t => t.FechaVencimiento == null).ThenBy(t => t.FechaVencimiento).ThenByDescending(t => t.CreatedAt)
            .Take(MaxLista)
            .Select(t => new
            {
                numero = t.NumeroTarea,
                titulo = t.Titulo,
                estado = t.Estado != null ? t.Estado.Nombre : null,
                responsable = t.AsignadoPersona != null ? (t.AsignadoPersona.Nombres + " " + t.AsignadoPersona.Apellidos).Trim() : null,
                vence = t.FechaVencimiento,
            }).ToListAsync(ct);
        return Ser(new
        {
            totalAbiertas = total,
            masUrgentes = lista.Select(t => new { t.numero, t.titulo, t.estado, t.responsable, vence = t.vence?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) }),
        });
    }

    // ----- Propuestas -----

    private const string YaHayPropuesta = "Ya hay una propuesta en esta respuesta: no hagas otra. Pide al usuario que la confirme primero.";
    private const string PropuestaLista = "PROPUESTA LISTA (NO creada todavia): el sistema muestra una tarjeta con el boton Confirmar. Dile en una o dos frases que la revise y la confirme. No digas que ya se creo.";

    private async Task<string> ProponerUnidadAsync(Sesion s, JsonElement a, CancellationToken ct)
    {
        if (s.Propuesta is not null) return YaHayPropuesta;
        var numero = (Str(a, "numero") ?? "").Trim().ToUpperInvariant();
        if (numero.Length == 0) return "Falta el numero de la unidad. Preguntalo.";
        if (numero.Length > 50) return "El numero de la unidad es demasiado largo.";
        if (!TryTipoUnidad(Str(a, "tipo"), out var tipo))
            return "Tipo de unidad no valido. Usa: Apartamento, Casa, Local, Oficina, Bodega, Parqueadero, Deposito o UtilCuarto.";
        var todas = await _mico.ListUnidadesAsync(ct);
        if (todas.Any(u => string.Equals(u.Numero, numero, StringComparison.OrdinalIgnoreCase)))
            return $"Ya existe la unidad {numero}. No la propongas de nuevo.";
        var piso = Int(a, "piso");
        var coef = Dec(a, "coeficiente") ?? 0m;
        if (coef < 0 || coef > 100) return "El coeficiente debe estar entre 0 y 100.";
        var area = Dec(a, "areaM2");

        var datos = new List<CanalPropuestaDatoDto> { new("N\u00famero", numero), new("Tipo", TipoUnidadTexto(tipo)) };
        if (piso is not null) datos.Add(new("Piso", piso.Value.ToString(CultureInfo.InvariantCulture)));
        datos.Add(new("Coeficiente", coef.ToString("0.#####", EsCo) + " %"));
        if (area is not null) datos.Add(new("\u00c1rea", area.Value.ToString("0.##", EsCo) + " m\u00b2"));
        s.Propuesta = new CanalPropuesta
        {
            Tipo = CanalPropuesta.Unidad,
            Titulo = $"Crear la unidad {numero}",
            Datos = datos,
            Args = new()
            {
                ["numero"] = numero,
                ["tipo"] = ((int)tipo).ToString(CultureInfo.InvariantCulture),
                ["piso"] = piso?.ToString(CultureInfo.InvariantCulture),
                ["coeficiente"] = coef.ToString(CultureInfo.InvariantCulture),
                ["area"] = area?.ToString(CultureInfo.InvariantCulture),
            },
        };
        return PropuestaLista;
    }

    private async Task<string> ProponerPqrsdAsync(Sesion s, JsonElement a, CancellationToken ct)
    {
        if (s.Propuesta is not null) return YaHayPropuesta;
        var desc = (Str(a, "descripcion") ?? "").Trim();
        if (desc.Length < 20) return "La descripcion debe tener al menos 20 caracteres. Pide mas detalle.";
        var tipos = (await _pqrsd.ListarTiposAsync(false, ct)).Where(t => t.Activo).ToList();
        var tipoTxt = Str(a, "tipo");
        var tipo = Buscar(tipos, t => t.Nombre, tipoTxt) ?? tipos.FirstOrDefault(t => Norm(t.Legal.ToString()) == Norm(tipoTxt));
        if (tipo is null) return $"No reconoci el tipo '{tipoTxt}'. Tipos validos: {string.Join(", ", tipos.Select(t => t.Nombre))}.";

        var cats = (await _pqrsd.ListarCategoriasAsync(ct)).Where(x => x.Activa).ToList();
        var catTxt = Str(a, "categoria");
        var cat = string.IsNullOrWhiteSpace(catTxt) ? null : Buscar(cats, x => x.Nombre, catTxt);
        if (!string.IsNullOrWhiteSpace(catTxt) && cat is null)
            return $"No reconoci la categoria '{catTxt}'. Categorias validas: {string.Join(", ", cats.Select(x => x.Nombre))}.";
        cat ??= cats.FirstOrDefault(x => x.EsPredeterminada) ?? cats.OrderBy(x => x.Orden).FirstOrDefault();
        if (cat is null) return "La copropiedad no tiene categorias de PQRSD activas.";

        Guid? unidadId = null; string? unidadNum = null;
        var uniTxt = (Str(a, "unidad") ?? "").Trim();
        if (uniTxt.Length > 0)
        {
            var todas = await _mico.ListUnidadesAsync(ct);
            var u = todas.FirstOrDefault(x => string.Equals(x.Numero, uniTxt, StringComparison.OrdinalIgnoreCase));
            if (u is null)
            {
                var parecidas = todas.Where(x => x.Numero.Contains(uniTxt, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                if (parecidas.Count != 1) return $"No encontre una unica unidad '{uniTxt}'. Usa unidades_buscar o pregunta el numero exacto.";
                u = parecidas[0];
            }
            unidadId = u.Id; unidadNum = u.Numero;
        }

        var datos = new List<CanalPropuestaDatoDto> { new("Tipo", tipo.Nombre), new("Categor\u00eda", cat.Nombre) };
        if (unidadNum is not null) datos.Add(new("Unidad", unidadNum));
        datos.Add(new("Descripci\u00f3n", Corto(desc, 600)));
        s.Propuesta = new CanalPropuesta
        {
            Tipo = CanalPropuesta.Pqrsd,
            Titulo = $"Radicar un PQRSD ({tipo.Nombre})",
            Datos = datos,
            Args = new()
            {
                ["tipoId"] = tipo.Id.ToString(),
                ["legal"] = ((int)tipo.Legal).ToString(CultureInfo.InvariantCulture),
                ["categoriaId"] = cat.Id.ToString(),
                ["unidadId"] = unidadId?.ToString(),
                ["descripcion"] = Corto(desc, 3900),
            },
        };
        return PropuestaLista;
    }

    private static string ProponerTarea(Sesion s, JsonElement a)
    {
        if (s.Propuesta is not null) return YaHayPropuesta;
        var titulo = (Str(a, "titulo") ?? "").Trim();
        if (titulo.Length < 3) return "Falta el titulo de la tarea.";
        if (titulo.Length > 200) titulo = titulo[..200];
        var desc = (Str(a, "descripcion") ?? "").Trim();

        CanalMiembroDto? asignado = null;
        var asigTxt = (Str(a, "asignado") ?? "").Trim();
        if (asigTxt.Length > 0)
        {
            var internos = s.Canal.Miembros.Where(m => m.Clase == ClaseMiembroCanal.Interno && m.PersonaId is not null).ToList();
            var cand = internos.Where(m => Norm(m.Nombre).Contains(Norm(asigTxt))).ToList();
            if (cand.Count != 1)
                return $"El responsable debe ser un integrante del equipo del canal ({string.Join(", ", internos.Select(m => m.Nombre))}). '{asigTxt}' no es uno solo de ellos.";
            asignado = cand[0];
        }

        DateOnly? vence = null;
        var fTxt = Str(a, "fechaVencimiento");
        if (!string.IsNullOrWhiteSpace(fTxt))
        {
            if (!DateOnly.TryParseExact(fTxt.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
                return "La fecha de vencimiento debe ir como AAAA-MM-DD.";
            vence = f;
        }

        var datos = new List<CanalPropuestaDatoDto> { new("T\u00edtulo", titulo) };
        if (desc.Length > 0) datos.Add(new("Detalle", Corto(desc, 400)));
        datos.Add(new("Responsable", asignado?.Nombre ?? "Sin asignar"));
        if (vence is not null) datos.Add(new("Vence", vence.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)));
        if (s.Canal.Ancla is { } an && s.Hilo == CanalMensaje.HiloGeneral) datos.Add(new("Ligada a", an.Etiqueta));
        s.Propuesta = new CanalPropuesta
        {
            Tipo = CanalPropuesta.Tarea,
            Titulo = "Crear una tarea",
            Datos = datos,
            Args = new()
            {
                ["titulo"] = titulo,
                ["descripcion"] = desc.Length > 0 ? Corto(desc, 3000) : null,
                ["asignado"] = asignado?.PersonaId?.ToString(),
                ["vence"] = vence?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            },
        };
        return PropuestaLista;
    }

    // =============================== Confirmar / descartar ===============================

    public async Task<string?> TipoPropuestaAsync(Guid canalId, Guid mensajeId, CancellationToken ct)
    {
        if (await _canales.ObtenerAsync(canalId, ct) is null) return null;
        var m = await _db.CanalMensajes.AsNoTracking().Where(x => x.Id == mensajeId && x.CanalId == canalId)
            .Select(x => new { x.PropuestaJson, x.PropuestaEstado }).FirstOrDefaultAsync(ct);
        return m?.PropuestaEstado is null ? null : CanalPropuesta.Leer(m.PropuestaJson)?.Tipo;
    }

    public async Task<CanalMensajeDto?> ConfirmarAsync(Guid canalId, Guid mensajeId, CancellationToken ct)
    {
        var (c, msg, p) = await PendienteAsync(canalId, mensajeId, ct);
        if (c is null || msg is null || p is null) return null;
        var quien = MiNombre(c);

        string codigo; string? url; string? hito = null;
        switch (p.Tipo)
        {
            case CanalPropuesta.Unidad:
                {
                    var tipo = (TipoUnidad)int.Parse(p.Arg("tipo") ?? "1", CultureInfo.InvariantCulture);
                    var u = await _mico.CrearUnidadAsync(new CrearUnidadRequest(
                        p.Arg("numero") ?? "", tipo, IntArg(p.Arg("piso")),
                        decimal.Parse(p.Arg("coeficiente") ?? "0", CultureInfo.InvariantCulture), DecArg(p.Arg("area")),
                        null, null, null, null, "Creada desde el canal con Propia."), ct);
                    codigo = u.Numero; url = "/distribucion";
                    hito = $"{quien} confirm\u00f3 la propuesta de Propia: unidad {u.Numero} creada";
                    break;
                }
            case CanalPropuesta.Pqrsd:
                {
                    var d = await _pqrsd.RadicarAsync(new RadicarPqrsdRequest(
                        (TipoPqrsd)int.Parse(p.Arg("legal") ?? "1", CultureInfo.InvariantCulture),
                        Guid.Parse(p.Arg("categoriaId")!),
                        p.Arg("descripcion") ?? "",
                        false, null,
                        UnidadPrivadaId: GuidArg(p.Arg("unidadId")),
                        TipoId: GuidArg(p.Arg("tipoId")),
                        MedioRecepcion: MedioRecepcionPqrsd.Otro), ct);
                    codigo = d.NumeroRadicado; url = CanalModuloAncla.Ruta(CanalModuloAncla.Pqrsd, d.Id);
                    hito = $"{quien} confirm\u00f3 la propuesta de Propia: {d.NumeroRadicado} radicado";
                    break;
                }
            case CanalPropuesta.Tarea:
                {
                    var vence = p.Arg("vence") is { } v ? DateOnly.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture) : (DateOnly?)null;
                    var r = await _acciones.CrearTareaAsync(canalId, new CanalCrearTareaRequest(p.Arg("titulo") ?? "", p.Arg("descripcion"), GuidArg(p.Arg("asignado")), vence), ct, msg.Hilo)
                        ?? throw new InvalidOperationException("No se pudo crear la tarea en este canal.");
                    codigo = r.Codigo ?? ""; url = r.Url;
                    break;
                }
            default:
                throw new InvalidOperationException("Propuesta no reconocida.");
        }

        // Releer: la accion de tarea guarda su hito con otro contexto de seguimiento.
        var fila = await _db.CanalMensajes.FirstAsync(x => x.Id == mensajeId, ct);
        p.ResultadoCodigo = codigo; p.ResultadoUrl = url; p.ResueltaPor = quien;
        fila.PropuestaJson = p.Serializar();
        fila.PropuestaEstado = CanalPropuesta.Confirmada;
        await _db.SaveChangesAsync(ct);
        if (hito is not null) await HitoAsync(canalId, fila.Hilo, hito, p.Tipo == CanalPropuesta.Unidad ? "fi-rr-home" : "fi-rr-headset", ct);
        return CanalesService.MapMensaje(fila);
    }

    public async Task<CanalMensajeDto?> DescartarAsync(Guid canalId, Guid mensajeId, CancellationToken ct)
    {
        var (c, msg, p) = await PendienteAsync(canalId, mensajeId, ct);
        if (c is null || msg is null || p is null) return null;
        p.ResueltaPor = MiNombre(c);
        msg.PropuestaJson = p.Serializar();
        msg.PropuestaEstado = CanalPropuesta.Descartada;
        await _db.SaveChangesAsync(ct);
        return CanalesService.MapMensaje(msg);
    }

    private async Task<(CanalDetalleDto? Canal, CanalMensaje? Mensaje, CanalPropuesta? Propuesta)> PendienteAsync(Guid canalId, Guid mensajeId, CancellationToken ct)
    {
        var c = await _canales.ObtenerAsync(canalId, ct);
        if (c is null) return (null, null, null);
        if (!c.Miembros.Any(m => m.PersonaId == MiPersonaId() && m.Clase == ClaseMiembroCanal.Interno))
            return (null, null, null);
        if (c.Archivado) throw new InvalidOperationException("El canal est\u00e1 archivado.");
        var msg = await _db.CanalMensajes.FirstOrDefaultAsync(x => x.Id == mensajeId && x.CanalId == canalId, ct);
        if (msg is null) return (c, null, null);
        var p = CanalPropuesta.Leer(msg.PropuestaJson) ?? throw new InvalidOperationException("Ese mensaje no trae una propuesta.");
        if (msg.PropuestaEstado != CanalPropuesta.Pendiente)
            throw new InvalidOperationException(msg.PropuestaEstado == CanalPropuesta.Confirmada
                ? $"Esta propuesta ya la confirm\u00f3 {p.ResueltaPor}."
                : $"Esta propuesta ya la descart\u00f3 {p.ResueltaPor}.");
        return (c, msg, p);
    }

    // =============================== Apoyo ===============================

    private Guid? MiPersonaId()
        => Guid.TryParse(_http.HttpContext?.User?.FindFirst("persona_id")?.Value, out var g) ? g : null;

    private string MiNombre(CanalDetalleDto c)
        => c.Miembros.FirstOrDefault(m => m.PersonaId == MiPersonaId())?.Nombre ?? "Un integrante";

    private async Task HitoAsync(Guid canalId, string hilo, string texto, string icono, CancellationToken ct)
    {
        var h = new CanalMensaje { CanalId = canalId, Hilo = hilo, Tipo = TipoMensajeCanal.Hito, Texto = Corto(texto, 3900), Icono = icono, Via = ViaCanal.App };
        _db.CanalMensajes.Add(h);
        await _db.SaveChangesAsync(ct);
        await AlinearUltimoAsync(canalId, h.CreatedAt, ct);
    }

    private async Task AlinearUltimoAsync(Guid canalId, DateTimeOffset cuando, CancellationToken ct)
    {
        var canal = await _db.Canales.FirstOrDefaultAsync(x => x.Id == canalId, ct);
        if (canal is null) return;
        canal.UltimoMensajeAt = cuando;
        await _db.SaveChangesAsync(ct);
    }

    private static string Ser(object o) => JsonSerializer.Serialize(o, Json);

    private static string? Str(JsonElement a, string k)
        => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(k, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static bool Bool(JsonElement a, string k)
        => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(k, out var v)
            && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b) && b));

    private static int? Int(JsonElement a, string k)
        => Str(a, k) is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static decimal? Dec(JsonElement a, string k)
        => Str(a, k) is { } s && decimal.TryParse(s.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static int? IntArg(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    private static decimal? DecArg(string? s) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null;
    private static Guid? GuidArg(string? s) => Guid.TryParse(s, out var g) ? g : null;

    /// <summary>Minusculas sin tildes ni espacios extremos, para emparejar nombres dichos por el usuario.</summary>
    internal static string Norm(string? s)
    {
        var d = (s ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString();
    }

    private static T? Buscar<T>(IEnumerable<T> items, Func<T, string> nombre, string? texto) where T : class
    {
        var n = Norm(texto);
        if (n.Length == 0) return null;
        var lista = items.ToList();
        return lista.FirstOrDefault(i => Norm(nombre(i)) == n)
            ?? (lista.Where(i => Norm(nombre(i)).StartsWith(n, StringComparison.Ordinal)).ToList() is { Count: 1 } uno ? uno[0] : null);
    }

    private static bool TryTipoUnidad(string? texto, out TipoUnidad tipo)
    {
        var n = Norm(texto).Replace(" ", "");
        tipo = n switch
        {
            "apto" or "apartamento" => TipoUnidad.Apartamento,
            "casa" => TipoUnidad.Casa,
            "local" => TipoUnidad.Local,
            "oficina" => TipoUnidad.Oficina,
            "bodega" => TipoUnidad.Bodega,
            "parqueadero" or "garaje" => TipoUnidad.Parqueadero,
            "deposito" => TipoUnidad.Deposito,
            "utilcuarto" or "cuartoutil" => TipoUnidad.UtilCuarto,
            _ => 0,
        };
        return tipo != 0;
    }

    private static string TipoUnidadTexto(TipoUnidad t) => t switch
    {
        TipoUnidad.Deposito => "Dep\u00f3sito",
        TipoUnidad.UtilCuarto => "Cuarto \u00fatil",
        _ => t.ToString(),
    };

    private static string Corto(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length <= max ? t : t[..(max - 1)] + "\u2026";
    }
}
