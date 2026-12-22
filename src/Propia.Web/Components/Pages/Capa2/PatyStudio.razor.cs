using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.JSInterop;
using Propia.Application.Documentos;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Integraciones;
using Propia.Web.Components.Shared.Modals;
using Propia.Web.Components.Shared.Paty;
using Propia.Web.Services;

namespace Propia.Web.Components.Pages.Capa2;

public partial class PatyStudio
{
    private const string Api = "/api/ia/asistente";

    /// <summary>Solo da la ruta: la conversacion abierta se lee de la URL (cambia sin navegar, ver FijarUrlAsync).</summary>
    [Parameter] public Guid? ConversacionId { get; set; }

    private sealed record Habilidad(string Icono, string Titulo, string Detalle, string Pregunta);

    private static readonly Habilidad[] Habilidades =
    {
        new("fi-rr-time-past", "Resumen del d\u00eda", "Lo pendiente y lo urgente", "\u00bfQu\u00e9 tengo pendiente hoy?"),
        new("fi-rr-megaphone", "Redactar comunicado", "Para residentes, listo para publicar", "Redacta un comunicado sobre el corte de agua del s\u00e1bado"),
        new("fi-rr-document", "Informe al consejo", "Resumen mensual de la gesti\u00f3n", "Prepara el informe mensual para el consejo"),
        new("fi-rr-chart-histogram", "Crear un widget", "Datos del sistema, fijable en el Inicio", "Hazme un widget de PQRSD por estado"),
        new("fi-rr-plug-connection", "Conectar otro sistema", "Banco o PQRSD, con aprobaci\u00f3n", "Quiero conectar PROPIA con otro sistema"),
        new("fi-rr-list-check", "Crear una tarea", "La propone, t\u00fa la confirmas", "Crea una tarea para revisar la bomba de agua"),
    };

    private static readonly string[] SugerenciasBase = { "\u00bfQu\u00e9 tengo pendiente hoy?", "\u00bfQu\u00e9 PQRSD vencen pronto?", "Crear una tarea" };

    private static readonly string[] SugerenciasDocumento = { "Hazlo m\u00e1s corto", "Hazlo m\u00e1s formal", "Hazlo m\u00e1s cercano" };

    private static readonly string[] SugerenciasIntegracion = { "\u00bfQu\u00e9 datos se env\u00edan?", "\u00bfQu\u00e9 me falta para activarla?" };

    private static readonly string[] SugerenciasWidget = { "Mu\u00e9stralo como tabla", "Mu\u00e9stralo como cifra", "Hazme un widget de tareas por responsable" };

    private string? _jwt;
    private bool _listo, _cargando, _side = true, _sideMovil, _scrollPend, _disposed, _creando;
    private List<PatyConversacionDto> _lista = new();
    private Guid? _actual;
    private string? _titulo;
    private List<PatyMensajeDto> _mensajes = new();
    private IReadOnlyList<string> _sugerencias = SugerenciasBase;
    // Respuestas en curso por conversacion: se puede abrir otra mientras Paty termina (la respuesta se guarda igual).
    private readonly Dictionary<Guid, CancellationTokenSource> _enCurso = new();
    private readonly Dictionary<Guid, List<PatyPasoDto>> _pasos = new();
    private PatyCompositor? _compositor;
    private string _modo = PatyModo.Actuar;
    private HashSet<string> _apagadas = new(StringComparer.OrdinalIgnoreCase);
    private List<PatyAdjuntoDto> _adjuntos = new();
    private string? _leyendo;
    private const string PanelContexto = "ctx", PanelDocumento = "doc";
    private string? _panel;
    private bool _picker, _docCargando, _descargando, _accionando;
    private PatyDocumentoDto? _doc;
    // Un artefacto abierto a la vez: documento (_doc), widget (_widget) o integracion (_integracion).
    private IntegracionDto? _integracion;
    private List<IntegracionDto>? _galInteg;
    private PatyWidgetDto? _widget;
    private PatyWidgetDatosDto? _widgetDatos;
    private int _widgetVersion;
    // Galeria (todas las conversaciones).
    private bool _galeria;
    private List<PatyWidgetDto>? _galWidgets;
    private List<PatyDocumentoResumenDto>? _galDocs;
    private Dictionary<Guid, PatyWidgetDatosDto> _galDatos = new();

    private enum Clase { Documento, Widget, Integracion }
    private sealed record Artefacto(Guid Id, string Titulo, Clase Clase);
    /// <summary>Documentos, widgets e integraciones de la conversacion, del mas reciente al mas antiguo.</summary>
    private IReadOnlyList<Artefacto> Artefactos => _mensajes
        .SelectMany(m => new[] { m.Documento is { } d ? new Artefacto(d.Id, d.Titulo, Clase.Documento) : null, m.Widget is { } w ? new Artefacto(w.Id, w.Titulo, Clase.Widget) : null,
            m.Integracion is { } i ? new Artefacto(i.Id, i.Nombre, Clase.Integracion) : null })
        .OfType<Artefacto>().Reverse().DistinctBy(a => a.Id).ToList();
    private IReadOnlyList<(Guid Id, string Titulo)> ParaElegir => Artefactos.Select(a => (a.Id, a.Titulo)).ToList();
    private PatyContextoDto? _contexto;
    private List<ArchivoCentralFilaDto>? _expedientes;
    private string? _toast;
    private CancellationTokenSource? _toastCts;

    private IReadOnlyList<PatyPasoDto> PasosActuales => _actual is Guid id && _pasos.TryGetValue(id, out var l) ? l : Array.Empty<PatyPasoDto>();
    private bool Ocupado => _creando || (_actual is Guid id && _enCurso.ContainsKey(id));
    private bool Vacio => !_galeria && !_cargando && !Ocupado && _mensajes.Count == 0;

    private string Saludo
    {
        get
        {
            var h = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).Hour;
            var s = h < 12 ? "Buenos d\u00edas" : h < 19 ? "Buenas tardes" : "Buenas noches";
            return string.IsNullOrWhiteSpace(Paty.Config?.UsuarioNombre) ? s : $"{s}, {Paty.Config!.UsuarioNombre}";
        }
    }

    protected override void OnInitialized()
    {
        Paty.Cambio += OnCambio;
        Nav.LocationChanged += OnLocationChanged;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try
            {
                _jwt = await Js.InvokeAsync<string?>("sessionStorage.getItem", "propia_jwt");
                if (string.IsNullOrWhiteSpace(_jwt))
                {
                    Nav.NavigateTo("/login?returnUrl=" + Uri.EscapeDataString(new Uri(Nav.Uri).PathAndQuery), true);
                    return;
                }
                if (Paty.Config is null)
                {
                    var resp = await SendAsync(h => h.GetAsync(Api));
                    if (resp is { IsSuccessStatusCode: true }) Paty.FijarConfig(await resp.Content.ReadFromJsonAsync<AsistenteConfigDto>());
                }
                if (Paty.Disponible) await CargarListaAsync();
                _listo = true;
                StateHasChanged();
                if (Paty.Disponible)
                {
                    await AplicarUrlAsync(Nav.Uri);
                    if (_galWidgets is null) { await CargarGaleriaAsync(); StateHasChanged(); }   // solo para el contador
                }
            }
            catch (JSDisconnectedException) { }
            return;
        }
        if (_scrollPend)
        {
            _scrollPend = false;
            try { await Js.InvokeVoidAsync("propiaUI.scrollBottom", ".pst-scroll"); } catch { }
        }
    }

    // =============================== URL ===============================

    // La pagina escucha la navegacion porque el router es estatico: ir de /paty/{id} a /paty (menu) reusa el componente.
    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        if (_listo && Paty.Disponible) _ = InvokeAsync(() => AplicarUrlAsync(e.Location));
    }

    /// <summary>/paty = conversacion nueva; /paty/{id} = abrirla; /paty?q=texto = nueva con esa pregunta.</summary>
    private async Task AplicarUrlAsync(string uri)
    {
        var u = new Uri(uri);
        var seg = u.AbsolutePath.Trim('/').Split('/');
        if (_disposed || !seg[0].Equals("paty", StringComparison.OrdinalIgnoreCase)) return;
        if (seg.Length > 1 && Guid.TryParse(seg[1], out var id))
        {
            if (id != _actual) await AbrirAsync(id);
            return;
        }
        await NuevaAsync();
        if (QueryHelpers.ParseQuery(u.Query).TryGetValue("q", out var q) && !string.IsNullOrWhiteSpace(q))
            await EnviarAsync(q.ToString());
    }

    /// <summary>Cambia la URL sin navegar (recargar abre la misma conversacion; ?q= no se reenvia con F5).</summary>
    private async Task FijarUrlAsync()
    {
        try { await Js.InvokeVoidAsync("propiaUI.urlSilenciosa", _actual is Guid id ? $"/paty/{id}" : "/paty"); } catch { }
    }

    // =============================== historial ===============================

    private async Task CargarListaAsync()
    {
        var resp = await SendAsync(h => h.GetAsync(Api + "/conversaciones"));
        if (resp is { IsSuccessStatusCode: true }) _lista = await resp.Content.ReadFromJsonAsync<List<PatyConversacionDto>>() ?? new();
    }

    private async Task NuevaAsync()
    {
        (_actual, _titulo, _mensajes, _sideMovil, _cargando, _sugerencias) = (null, null, new(), false, false, SugerenciasBase);
        _galeria = false;
        (_adjuntos, _modo, _apagadas) = (new(), PatyModo.Actuar, new(StringComparer.OrdinalIgnoreCase));
        SoltarDocumento();
        StateHasChanged();
        await FijarUrlAsync();
        await EnfocarAsync();
    }

    private async Task AbrirAsync(Guid id)
    {
        (_sideMovil, _galeria) = (false, false);
        if (id == _actual) return;
        (_actual, _titulo, _mensajes, _cargando, _sugerencias) = (id, _lista.FirstOrDefault(c => c.Id == id)?.Titulo, new(), true, SugerenciasBase);
        _adjuntos = new();
        SoltarDocumento();
        StateHasChanged();
        await RecargarAsync(id, true);
        await FijarUrlAsync();
        await EnfocarAsync();
    }

    private void SoltarDocumento()
    {
        (_doc, _widget, _widgetDatos, _integracion) = (null, null, null, null);
        if (_panel == PanelDocumento) _panel = null;
    }

    /// <summary>Trae la conversacion guardada (fuente de verdad) si sigue siendo la que esta en pantalla.</summary>
    private async Task RecargarAsync(Guid id, bool avisar = false)
    {
        var resp = await SendAsync(h => h.GetAsync($"{Api}/conversaciones/{id}"));
        if (_actual != id) return;
        _cargando = false;
        if (resp is { IsSuccessStatusCode: true } && await resp.Content.ReadFromJsonAsync<PatyConversacionDetalleDto>() is { } d)
        {
            _titulo = d.Titulo;
            _mensajes = d.Mensajes.ToList();
            _adjuntos = d.Adjuntos.ToList();
            // Al abrir rige lo guardado; durante la conversacion manda lo que el usuario tiene en pantalla.
            if (avisar) (_modo, _apagadas) = (d.Modo, new(d.ToolsApagadas, StringComparer.OrdinalIgnoreCase));
            _scrollPend = true;
        }
        else if (avisar)
        {
            Toast(resp?.StatusCode == HttpStatusCode.NotFound ? "Esa conversaci\u00f3n no existe o fue eliminada." : "No se pudo abrir la conversaci\u00f3n. Intenta de nuevo.");
            (_actual, _titulo, _mensajes) = (null, null, new());
        }
        StateHasChanged();
    }

    private async Task FijarAsync(PatyConversacionDto c)
    {
        var resp = await SendAsync(h => h.PatchAsJsonAsync($"{Api}/conversaciones/{c.Id}", new ActualizarPatyConversacionRequest(Fijada: !c.Fijada)));
        if (resp is { IsSuccessStatusCode: true }) await CargarListaAsync();
        else Toast("No se pudo cambiar la conversaci\u00f3n. Intenta de nuevo.");
    }

    private async Task EliminarAsync(PatyConversacionDto c)
    {
        if (!await Modals.ConfirmAsync($"Se elimina \u00ab{c.Titulo}\u00bb de tu historial. No se puede deshacer.", titulo: "Eliminar conversaci\u00f3n", confirmar: "Eliminar")) return;
        if (_enCurso.TryGetValue(c.Id, out var cts)) cts.Cancel();
        var resp = await SendAsync(h => h.DeleteAsync($"{Api}/conversaciones/{c.Id}"));
        if (resp is not ({ IsSuccessStatusCode: true } or { StatusCode: HttpStatusCode.NotFound })) { Toast("No se pudo eliminar la conversaci\u00f3n. Intenta de nuevo."); return; }
        if (Paty.ConversacionId == c.Id) Paty.NuevaConversacion();
        await CargarListaAsync();
        if (_actual == c.Id) await NuevaAsync();
        Toast("Conversaci\u00f3n eliminada.");
    }

    private async Task AlternarHistorialAsync()
    {
        var ancho = 1280;
        try { ancho = await Js.InvokeAsync<int>("propiaUI.anchoVentana"); } catch { }
        if (ancho < 900) { _sideMovil = !_sideMovil; return; }
        // Con el panel abierto y poco espacio, el CSS esconde el historial: pedirlo cierra el panel.
        var visible = _side;
        if (_side && _panel is not null) try { visible = await Js.InvokeAsync<int>("propiaUI.anchoDe", ".pst-side") > 0; } catch { }
        if (_side && !visible) _panel = null; else _side = !_side;
    }

    // =============================== conversar ===============================

    private async Task EnviarAsync(string texto)
    {
        texto = (texto ?? "").Trim();
        if (texto.Length == 0) return;
        if (Ocupado || _cargando) { _compositor?.Restaurar(texto); return; }
        if (_actual is null)
        {
            _creando = true;
            _mensajes = new() { Local(true, texto) };
            _scrollPend = true;
            StateHasChanged();
            PatyConversacionDto? c = null;
            try
            {
                var resp = await SendAsync(h => h.PostAsJsonAsync(Api + "/conversaciones", new CrearPatyConversacionRequest(texto, Modo: _modo, ToolsApagadas: _apagadas.ToList())));
                if (resp is { IsSuccessStatusCode: true }) c = await resp.Content.ReadFromJsonAsync<PatyConversacionDto>();
            }
            finally { _creando = false; }
            if (c is null)
            {
                _mensajes = new();
                _compositor?.Restaurar(texto);
                Toast("No se pudo enviar la pregunta. Intenta de nuevo.");
                return;
            }
            _lista.Insert(0, c);
            // Mientras se creaba, el usuario pudo abrir otra o pulsar "Nueva": la pregunta sigue en la suya.
            if (_actual is null && _mensajes.Count == 1 && _mensajes[0].Texto == texto)
            {
                (_actual, _titulo) = (c.Id, c.Titulo);
                await FijarUrlAsync();
            }
            await PedirAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", texto) }, ConversacionId: c.Id));
            return;
        }
        CerrarPropuesta(PatyPropuestaEstado.Ignorada);
        _mensajes.Add(Local(true, texto));
        await PedirAsync(new AsistenteMensajeRequest(new[] { new AsistenteTurnoDto("user", texto) }, ConversacionId: _actual));
    }

    private Task ReintentarAsync()
    {
        if (Ocupado || _mensajes.Count == 0) return Task.CompletedTask;
        if (!_mensajes[^1].Yo) _mensajes.RemoveAt(_mensajes.Count - 1);
        return PedirAsync(new AsistenteMensajeRequest(null, ConversacionId: _actual, Reintentar: true));
    }

    private Task ConfirmarAsync()
    {
        if (Ocupado || _mensajes.Count == 0) return Task.CompletedTask;
        var boton = AsistentePaty.BotonConfirmar(_mensajes[^1].Herramientas);
        CerrarPropuesta(PatyPropuestaEstado.Confirmada);
        _mensajes.Add(Local(true, boton) with { DeBoton = true });
        return PedirAsync(new AsistenteMensajeRequest(null, ConfirmarAccion: true, ConversacionId: _actual));
    }

    private async Task CancelarAsync()
    {
        if (Ocupado || _actual is not Guid id) return;
        await SendAsync(h => h.PostAsync($"{Api}/conversaciones/{id}/cancelar-propuesta", null));
        await RecargarAsync(id);
    }

    private async Task PedirAsync(AsistenteMensajeRequest req)
    {
        if (req.ConversacionId is not Guid id) return;
        using var cts = new CancellationTokenSource();
        _enCurso[id] = cts;
        _pasos[id] = new();
        req = req with
        {
            Modo = _modo,
            ToolsApagadas = _apagadas.ToList(),
            // Lo abierto en el panel; con el panel cerrado, lo ultimo que se creo.
            DocumentoId = _doc?.Id ?? UltimoDe(Clase.Documento),
            WidgetId = _widget?.Id ?? UltimoDe(Clase.Widget),
            IntegracionId = _integracion?.Id ?? UltimoDe(Clase.Integracion)
        };
        _scrollPend = true;
        StateHasChanged();
        AsistenteRespuestaDto? r = null;
        try
        {
            r = await PedirEnVivoAsync(id, req, cts.Token);
        }
        catch (Exception) { /* detenida, o la respuesta llego incompleta: abajo se decide que mostrar */ }
        finally { _enCurso.Remove(id); _pasos.Remove(id); }
        if (_disposed) return;

        if (cts.IsCancellationRequested)
        {
            // El servidor guarda la marca al notar el corte; aqui se muestra de una vez.
            if (_actual == id) _mensajes.Add(Local(false, "Respuesta detenida.") with { Error = true });
        }
        else
        {
            if (r is null || (!r.Ok && req.ConfirmarAccion)) Toast(r?.Error ?? $"{Paty.Nombre} no pudo responder. Intenta de nuevo.");
            if (_actual == id)
            {
                await RecargarAsync(id);
                if (r is { Ok: true, Sugerencias.Count: > 0 }) _sugerencias = r.Sugerencias;
                if (r?.Documento is { } doc)
                {
                    _sugerencias = SugerenciasDocumento;
                    await AbrirDocumentoAsync(doc.Id, null);
                }
                else if (r?.Widget is { } wid)
                {
                    _sugerencias = SugerenciasWidget;
                    _widget = null;   // la version cambio: se relee
                    await AbrirWidgetAsync(wid.Id, null);
                }
                else if (r?.Integracion is { } ig)
                {
                    _sugerencias = SugerenciasIntegracion;
                    await AbrirIntegracionAsync(ig.Id);
                }
                if (r?.Documento is not null || r?.Widget is not null || r?.Integracion is not null) await CargarGaleriaAsync();
            }
        }
        _scrollPend = true;
        await CargarListaAsync();
        StateHasChanged();
    }

    /// <summary>POST mensajes/stream: pinta cada herramienta cuando empieza y termina, y devuelve la respuesta final.</summary>
    private async Task<AsistenteRespuestaDto?> PedirEnVivoAsync(Guid id, AsistenteMensajeRequest req, CancellationToken ct)
    {
        using var resp = await SendAsync(h => h.SendAsync(new HttpRequestMessage(HttpMethod.Post, Api + "/mensajes/stream") { Content = JsonContent.Create(req) },
            HttpCompletionOption.ResponseHeadersRead, ct), ct);
        if (resp is not { IsSuccessStatusCode: true }) return null;
        using var lector = new StreamReader(await resp.Content.ReadAsStreamAsync(ct));
        string? evento = null;
        while (await lector.ReadLineAsync(ct) is { } linea)
        {
            if (linea.StartsWith("event: ", StringComparison.Ordinal)) evento = linea[7..];
            else if (linea.StartsWith("data: ", StringComparison.Ordinal))
            {
                if (evento != "paso") return evento == "respuesta" ? JsonSerializer.Deserialize<AsistenteRespuestaDto>(linea.AsSpan(6), JsonWeb) : null;
                if (JsonSerializer.Deserialize<PatyPasoDto>(linea.AsSpan(6), JsonWeb) is { } p) Paso(id, p);
            }
        }
        return null;
    }

    private static readonly JsonSerializerOptions JsonWeb = new(JsonSerializerDefaults.Web);

    private void Paso(Guid id, PatyPasoDto p)
    {
        if (!_pasos.TryGetValue(id, out var l)) return;
        var i = p.Ms is null ? -1 : l.FindIndex(x => x.Tool == p.Tool && x.Ms is null);
        if (i >= 0) l[i] = p; else l.Add(p);
        if (_actual == id && !_disposed) { _scrollPend = true; StateHasChanged(); }
    }

    // =============================== modo, tools, memoria ===============================

    private void CambiarModo(string modo)
    {
        if (_modo == modo) return;
        _modo = modo;
        Toast(modo == PatyModo.Actuar ? $"Modo Actuar: {Paty.Nombre} puede proponer acciones y t\u00fa las confirmas."
            : $"Modo Preguntar: {Paty.Nombre} solo consulta, no crea ni cambia nada.");
    }

    private void CambiarTool((string Tool, bool Encendida) t)
    {
        if (t.Encendida) _apagadas.Remove(t.Tool); else _apagadas.Add(t.Tool);
    }

    private Task EncenderYReintentarAsync(string tool)
    {
        _apagadas.Remove(tool);
        return ReintentarAsync();
    }

    private async Task AlternarPanelAsync(string cual)
    {
        if (_panel == cual) _panel = null; else await VerPanelAsync(cual);
    }

    private async Task VerPanelAsync(string cual)
    {
        _panel = cual;
        if (cual == PanelContexto) await CargarContextoAsync();
        else if (_doc is null && _widget is null && _integracion is null && Artefactos.Count > 0) await AbrirArtefactoAsync(Artefactos[0].Id);
    }

    private Task AbrirArtefactoAsync(Guid id)
        => Artefactos.FirstOrDefault(a => a.Id == id)?.Clase switch
        {
            Clase.Widget => AbrirWidgetAsync(id, null),
            Clase.Integracion => AbrirIntegracionAsync(id),
            _ => AbrirDocumentoAsync(id, null),
        };

    private Guid? UltimoDe(Clase clase)
        => _doc is null && _widget is null && _integracion is null && Artefactos.FirstOrDefault() is { } a && a.Clase == clase ? a.Id : null;

    // =============================== integraciones ===============================

    private const string ApiInteg = "/api/integraciones";

    private async Task AbrirIntegracionAsync(Guid id)
    {
        _panel = PanelDocumento;
        var conv = _actual;
        var resp = await SendAsync(h => h.GetAsync($"{ApiInteg}/{id}"));
        if (_actual != conv) return;
        if (resp is not { IsSuccessStatusCode: true } || await resp.Content.ReadFromJsonAsync<IntegracionDto>() is not { } i)
        {
            Toast(await ErrorAsync(resp, "No se pudo abrir la integraci\u00f3n. Intenta de nuevo."));
            if (_doc is null && _widget is null && _integracion is null) _panel = null;
            StateHasChanged();
            return;
        }
        (_doc, _widget, _widgetDatos, _integracion) = (null, null, null, i);
        StateHasChanged();
    }

    /// <summary>Llama al API de integraciones y deja en pantalla lo que devuelve. false = fallo (ya se aviso).</summary>
    private async Task<bool> IntegracionAsync(Func<HttpClient, Task<HttpResponseMessage>> llamada, string? listo = null)
    {
        if (_accionando) return false;
        _accionando = true;
        StateHasChanged();
        try
        {
            var resp = await SendAsync(llamada);
            if (resp is not { IsSuccessStatusCode: true } || await resp.Content.ReadFromJsonAsync<IntegracionDto>() is not { } i)
            {
                Toast(await ErrorAsync(resp, "No se pudo completar. Intenta de nuevo."));
                return false;
            }
            if (_integracion?.Id == i.Id) _integracion = i;
            for (var n = 0; n < _mensajes.Count; n++)
                if (_mensajes[n].Integracion?.Id == i.Id) _mensajes[n] = _mensajes[n] with { Integracion = new IntegracionTarjetaDto(i.Id, i.Nombre, i.Icono, i.Estado) };
            if (listo is not null) Toast(listo);
            return true;
        }
        finally { _accionando = false; StateHasChanged(); }
    }

    private Task<bool> GuardarIntegracionAsync(GuardarIntegracionRequest req)
        => _integracion is { } i ? IntegracionAsync(h => h.PutAsJsonAsync($"{ApiInteg}/{i.Id}", req), "Guardado.") : Task.FromResult(false);

    private async Task AccionIntegracionAsync((string Accion, string? Motivo) a)
    {
        if (_integracion is not { } i) return;
        var (pregunta, titulo, boton, listo) = a.Accion switch
        {
            "autorizar-dominio" => ($"PROPIA podr\u00e1 llamar a {i.Dominio} desde esta copropiedad. Autor\u00edzalo solo si conoces ese sistema.", "Autorizar dominio", "Autorizar", "Dominio autorizado."),
            "aprobar" => ($"\u00ab{i.Nombre}\u00bb empieza a funcionar de una vez. {i.Efecto}", i.Estado == IntegracionEstado.Pausada ? "Reactivar integraci\u00f3n" : "Activar integraci\u00f3n", "Activar", "Integraci\u00f3n activa."),
            "pausar" => ($"\u00ab{i.Nombre}\u00bb deja de {(i.Entrada ? "traer pagos" : "enviar avisos")} hasta que un Administrador la reactive.", "Pausar integraci\u00f3n", "Pausar", "Integraci\u00f3n en pausa."),
            "eliminar" => ($"Se elimina \u00ab{i.Nombre}\u00bb con su credencial y su historial de ejecuciones. No se puede deshacer.", "Eliminar integraci\u00f3n", "Eliminar", "Integraci\u00f3n eliminada."),
            "solicitar-activacion" => (null, "", "", "Solicitud enviada. Un Administrador debe aprobarla."),
            "rechazar" => (null, "", "", "Integraci\u00f3n rechazada: volvi\u00f3 a borrador."),
            _ => ((string?)null, "", "", (string?)null),
        };
        if (pregunta is not null && !await Modals.ConfirmAsync(pregunta, titulo: titulo, confirmar: boton, peligro: a.Accion == "eliminar")) return;
        if (a.Accion == "eliminar")
        {
            var resp = await SendAsync(h => h.DeleteAsync($"{ApiInteg}/{i.Id}"));
            if (resp is not { IsSuccessStatusCode: true }) { Toast(await ErrorAsync(resp, "No se pudo eliminar. Intenta de nuevo.")); return; }
            SoltarDocumento();
            if (_actual is Guid c) await RecargarAsync(c);
            Toast(listo!);
        }
        else if (!await IntegracionAsync(h => a.Accion is "rechazar" or "pausar"
            ? h.PostAsJsonAsync($"{ApiInteg}/{i.Id}/{a.Accion}", new MotivoIntegracionRequest(a.Motivo)) : h.PostAsync($"{ApiInteg}/{i.Id}/{a.Accion}", null), listo)) return;
        await CargarGaleriaAsync();
        StateHasChanged();
    }

    private async Task AbrirDesdeGaleriaAsync(IntegracionDto i)
    {
        // El Administrador tambien ve las que creo otra persona: esas se abren sin hilo.
        if (i.ConversacionId is Guid c && _lista.Any(x => x.Id == c)) await AbrirAsync(c); else await NuevaAsync();
        await AbrirIntegracionAsync(i.Id);
    }

    // =============================== widgets ===============================

    private async Task AbrirWidgetAsync(Guid id, int? version)
    {
        _panel = PanelDocumento;
        var conv = _actual;
        if (_widget?.Id != id)
        {
            var resp = await SendAsync(h => h.GetAsync($"{Api}/widgets/{id}"));
            if (_actual != conv) return;
            if (resp is not { IsSuccessStatusCode: true } || await resp.Content.ReadFromJsonAsync<PatyWidgetDto>() is not { } w)
            {
                Toast(await ErrorAsync(resp, "No se pudo abrir el widget. Intenta de nuevo."));
                return;
            }
            _widget = w;
        }
        (_doc, _integracion) = (null, null);
        _widgetVersion = version ?? _widget.Version;
        await CargarDatosWidgetAsync(false);
    }

    private async Task CargarDatosWidgetAsync(bool refrescar)
    {
        if (_widget is not { } w) return;
        var v = _widgetVersion;
        _widgetDatos = null;
        StateHasChanged();
        var d = await DatosDeAsync(w.Id, v, refrescar);
        if (_widget?.Id != w.Id || _widgetVersion != v) return;
        _widgetDatos = d;
        StateHasChanged();
    }

    private async Task<PatyWidgetDatosDto> DatosDeAsync(Guid id, int? version, bool refrescar)
    {
        var resp = await SendAsync(h => h.GetAsync($"{Api}/widgets/{id}/datos?refrescar={(refrescar ? "true" : "false")}" + (version is int n ? $"&version={n}" : "")));
        return (resp is { IsSuccessStatusCode: true } ? await resp.Content.ReadFromJsonAsync<PatyWidgetDatosDto>() : null)
            ?? new PatyWidgetDatosDto(false, "No se pudieron consultar los datos. Intenta de nuevo.", null, DateTimeOffset.UtcNow);
    }

    private async Task<bool> ActualizarWidgetAsync(ActualizarPatyWidgetRequest req)
    {
        if (_widget is not { } w || _accionando) return false;
        _accionando = true;
        try
        {
            var resp = await SendAsync(h => h.PutAsJsonAsync($"{Api}/widgets/{w.Id}", req));
            if (resp is { IsSuccessStatusCode: true } && await resp.Content.ReadFromJsonAsync<PatyWidgetDto>() is { } nuevo) { _widget = nuevo; return true; }
            Toast(await ErrorAsync(resp, "No se pudo cambiar el widget. Intenta de nuevo."));
            return false;
        }
        finally { _accionando = false; }
    }

    private async Task CambiarVistaAsync(string vista)
    {
        if (_widget is not { } w || w.Config.Vista == vista || !await ActualizarWidgetAsync(new ActualizarPatyWidgetRequest(Vista: vista))) return;
        _widgetVersion = _widget!.Version;   // misma consulta, otra forma: los datos en pantalla siguen sirviendo
    }

    private async Task FijarWidgetAsync(bool fijar)
    {
        if (await ActualizarWidgetAsync(new ActualizarPatyWidgetRequest(Fijado: fijar)))
            Toast(fijar ? $"Fijado en el Inicio y en Mi Copropiedad, en la tarjeta de {Paty.Nombre}." : "Quitado del Inicio.");
    }

    // =============================== galeria ===============================

    private async Task VerGaleriaAsync()
    {
        (_galeria, _sideMovil, _panel) = (true, false, null);
        StateHasChanged();
        await CargarGaleriaAsync();
        StateHasChanged();
        foreach (var w in _galWidgets ?? new())
        {
            if (!_galeria || _disposed) return;
            if (_galDatos.ContainsKey(w.Id)) continue;
            _galDatos[w.Id] = await DatosDeAsync(w.Id, null, false);
            StateHasChanged();
        }
    }

    private async Task CargarGaleriaAsync()
    {
        var ws = await SendAsync(h => h.GetAsync(Api + "/widgets"));
        if (ws is { IsSuccessStatusCode: true }) _galWidgets = await ws.Content.ReadFromJsonAsync<List<PatyWidgetDto>>();
        var ds = await SendAsync(h => h.GetAsync(Api + "/documentos"));
        if (ds is { IsSuccessStatusCode: true }) _galDocs = await ds.Content.ReadFromJsonAsync<List<PatyDocumentoResumenDto>>();
        var ins = await SendAsync(h => h.GetAsync(ApiInteg));
        if (ins is { IsSuccessStatusCode: true }) _galInteg = await ins.Content.ReadFromJsonAsync<List<IntegracionDto>>();
        (_galWidgets, _galDocs, _galInteg, _galDatos) = (_galWidgets ?? new(), _galDocs ?? new(), _galInteg ?? new(), new());
    }

    private async Task NuevoArtefactoAsync(string pregunta)
    {
        await NuevaAsync();
        await EnviarAsync(pregunta);
    }

    private async Task AbrirDesdeGaleriaAsync(PatyWidgetDto w)
    {
        // Un widget fijado cuya conversacion se elimino se abre igual, sin hilo.
        if (w.ConversacionId is Guid c && _lista.Any(x => x.Id == c)) await AbrirAsync(c); else await NuevaAsync();
        await AbrirWidgetAsync(w.Id, null);
    }

    private async Task AbrirDesdeGaleriaAsync(PatyDocumentoResumenDto d)
    {
        await AbrirAsync(d.ConversacionId);
        await AbrirDocumentoAsync(d.Id, null);
    }

    // =============================== documentos ===============================

    /// <summary>Abre el documento en el panel. version null = la ultima.</summary>
    private async Task AbrirDocumentoAsync(Guid id, int? version)
    {
        _panel = PanelDocumento;
        if (_doc?.Id != id) _doc = null;
        (_widget, _widgetDatos, _integracion) = (null, null, null);
        _docCargando = true;
        StateHasChanged();
        var conv = _actual;
        var resp = await SendAsync(h => h.GetAsync($"{Api}/documentos/{id}" + (version is int v ? $"?version={v}" : "")));
        _docCargando = false;
        if (_actual != conv) return;
        if (resp is { IsSuccessStatusCode: true }) _doc = await resp.Content.ReadFromJsonAsync<PatyDocumentoDto>();
        else Toast(await ErrorAsync(resp, "No se pudo abrir el documento. Intenta de nuevo."));
        StateHasChanged();
    }

    private async Task<bool> GuardarDocumentoAsync(string html)
    {
        if (_doc is not { } d) return false;
        var resp = await SendAsync(h => h.PostAsJsonAsync($"{Api}/documentos/{d.Id}/versiones", new GuardarPatyDocumentoRequest(html)));
        if (resp is not { IsSuccessStatusCode: true } || await resp.Content.ReadFromJsonAsync<PatyDocumentoDto>() is not { } nuevo)
        {
            Toast(await ErrorAsync(resp, "No se pudo guardar. Tus cambios siguen en pantalla; intenta de nuevo."));
            return false;
        }
        if (nuevo.Version != d.Version) Toast($"Guardado como versi\u00f3n {nuevo.Version}.");
        _doc = nuevo;
        StateHasChanged();
        return true;
    }

    private async Task CopiarDocumentoAsync()
    {
        var ok = false;
        try { ok = await Js.InvokeAsync<bool>("propiaUI.copiarDe", ".pst-doc"); } catch { }
        Toast(ok ? "Copiado." : "No se pudo copiar.");
    }

    private async Task DescargarDocumentoAsync()
    {
        if (_doc is not { } d || _descargando) return;
        _descargando = true;
        StateHasChanged();
        try
        {
            var resp = await SendAsync(h => h.GetAsync($"{Api}/documentos/{d.Id}/pdf?version={d.Version}"));
            if (resp is not { IsSuccessStatusCode: true }) { Toast(await ErrorAsync(resp, "No se pudo generar el PDF. Intenta de nuevo.")); return; }
            var nombre = resp.Content.Headers.ContentDisposition?.FileNameStar ?? resp.Content.Headers.ContentDisposition?.FileName?.Trim('"') ?? "documento.pdf";
            await Js.InvokeVoidAsync("propiaUI.downloadBase64", nombre, "application/pdf", Convert.ToBase64String(await resp.Content.ReadAsByteArrayAsync()));
        }
        finally { _descargando = false; StateHasChanged(); }
    }

    /// <summary>Accion final del documento: siempre con confirmacion y sin enviar nada.</summary>
    private async Task AccionDocumentoAsync()
    {
        if (_doc is not { } d || _accionando) return;
        var (ruta, texto, boton) = d.Tipo switch
        {
            PatyDocumentoTipo.Comunicado => ("comunicado", $"Se crea \u00ab{d.Titulo}\u00bb como borrador en Comunicaciones. No se env\u00eda: t\u00fa eliges los destinatarios y lo publicas all\u00e1.", "Crear borrador"),
            PatyDocumentoTipo.CartaCobro => ("expedientes", "Se guarda un PDF por cada carta en el expediente de su unidad (carpeta interna). No se env\u00eda a nadie.", "Guardar cartas"),
            _ => ("expedientes", $"Se guarda \u00ab{d.Titulo}\u00bb en PDF, con el membrete, en Expedientes > Documentos generales.", "Guardar PDF"),
        };
        var faltan = d.Html.Split("[por confirmar", StringSplitOptions.None).Length - 1;
        if (faltan > 0) texto = $"OJO: el documento tiene {(faltan == 1 ? "1 dato" : $"{faltan} datos")} por confirmar. {texto}";
        if (!await Modals.ConfirmAsync(texto, titulo: PatyDocumentoPanel.TextoAccion(d.Tipo), confirmar: boton, peligro: false)) return;
        _accionando = true;
        StateHasChanged();
        try
        {
            var resp = await SendAsync(h => h.PostAsync($"{Api}/documentos/{d.Id}/versiones/{d.Version}/{ruta}", null));
            if (resp is not { IsSuccessStatusCode: true } || await resp.Content.ReadFromJsonAsync<PatyAccionResultadoDto>() is not { } r)
            {
                Toast(await ErrorAsync(resp, "No se pudo completar. Intenta de nuevo."));
                return;
            }
            Toast(r.Omitidos.Count == 0 ? r.Texto + "." : $"{r.Texto}. Sin guardar: {string.Join("; ", r.Omitidos)}.");
            await AbrirDocumentoAsync(d.Id, d.Version);
        }
        finally { _accionando = false; StateHasChanged(); }
    }

    private async Task CargarContextoAsync()
    {
        var resp = await SendAsync(h => h.GetAsync(Api + "/contexto"));
        if (resp is { IsSuccessStatusCode: true }) _contexto = await resp.Content.ReadFromJsonAsync<PatyContextoDto>();
        else Toast("No se pudo cargar el contexto. Intenta de nuevo.");
        StateHasChanged();
    }

    private async Task RecordarAsync(string texto)
    {
        var resp = await SendAsync(h => h.PostAsJsonAsync(Api + "/memoria", new AgregarPatyMemoriaRequest(texto)));
        if (resp is { IsSuccessStatusCode: true }) { await CargarContextoAsync(); Toast($"{Paty.Nombre} lo tendr\u00e1 en cuenta desde la pr\u00f3xima respuesta."); }
        else Toast(await ErrorAsync(resp, "No se pudo guardar. Intenta de nuevo."));
    }

    private async Task OlvidarAsync(Guid id)
    {
        await SendAsync(h => h.DeleteAsync($"{Api}/memoria/{id}"));
        await CargarContextoAsync();
    }

    // =============================== adjuntos ===============================

    /// <summary>La conversacion donde se adjunta; si aun no hay, se crea (no aparece en el historial hasta preguntar).</summary>
    private async Task<Guid?> AsegurarConversacionAsync()
    {
        if (_actual is Guid id) return id;
        var resp = await SendAsync(h => h.PostAsJsonAsync(Api + "/conversaciones", new CrearPatyConversacionRequest(Modo: _modo, ToolsApagadas: _apagadas.ToList())));
        if (resp is not { IsSuccessStatusCode: true } || await resp.Content.ReadFromJsonAsync<PatyConversacionDto>() is not { } c) return null;
        _actual = c.Id;
        await FijarUrlAsync();
        return c.Id;
    }

    private async Task ArchivoAsync(InputFileChangeEventArgs e)
    {
        var f = e.File;
        if (f.Size > PatyContexto.MaxBytesAdjunto) { Toast("El archivo pesa m\u00e1s de 25 MB."); return; }
        _leyendo = f.Name;
        StateHasChanged();
        try
        {
            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                await using var s = f.OpenReadStream(PatyContexto.MaxBytesAdjunto);
                await s.CopyToAsync(ms);
                bytes = ms.ToArray();
            }
            var mime = string.IsNullOrWhiteSpace(f.ContentType) ? "application/octet-stream" : f.ContentType;
            // PDF: el texto lo lee el navegador (pdf.js), sin gastar IA. Si casi no trae texto (escaneado), lo lee el servidor.
            string? texto = null;
            var pobre = false;
            if (f.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || mime.Contains("pdf", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var info = await Js.InvokeAsync<TextoPdf?>("propiaPdfThumb.extraerTextoInfo", Convert.ToBase64String(bytes), "application/pdf", 150, PatyContexto.MaxTextoAdjunto);
                    texto = string.IsNullOrWhiteSpace(info?.Texto) ? null : info!.Texto;
                    pobre = texto is not null && texto.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 40 * Math.Max(1, info!.Paginas);
                }
                catch (JSException) { }
            }
            if (await AsegurarConversacionAsync() is not Guid id) { Toast("No se pudo adjuntar. Intenta de nuevo."); return; }
            var resp = await SubirAsync(id, f.Name, mime, bytes, pobre ? null : texto);
            if (pobre && resp is not { IsSuccessStatusCode: true }) resp = await SubirAsync(id, f.Name, mime, bytes, texto);
            await AdjuntadoAsync(id, resp);
        }
        catch (IOException) { Toast("No se pudo leer el archivo. Intenta de nuevo."); }
        finally { _leyendo = null; StateHasChanged(); }
    }

    private sealed record TextoPdf(string? Texto, int Paginas);

    private Task<HttpResponseMessage?> SubirAsync(Guid id, string nombre, string mime, byte[] bytes, string? texto)
        => SendAsync(h =>
        {
            var form = new MultipartFormDataContent();
            var archivo = new ByteArrayContent(bytes);
            archivo.Headers.TryAddWithoutValidation("Content-Type", mime);
            form.Add(archivo, "file", nombre);
            if (texto is not null) form.Add(new StringContent(texto), "texto");
            return h.PostAsync($"{Api}/conversaciones/{id}/adjuntos", form);
        });

    private async Task AdjuntadoAsync(Guid id, HttpResponseMessage? resp)
    {
        if (resp is { IsSuccessStatusCode: true } && await resp.Content.ReadFromJsonAsync<PatyAdjuntoDto>() is { } a)
        {
            if (_actual == id && _adjuntos.All(x => x.Id != a.Id)) _adjuntos.Add(a);
            await EnfocarAsync();
        }
        else Toast(await ErrorAsync(resp, "No se pudo adjuntar. Intenta de nuevo."));
    }

    private async Task AbrirExpedientesAsync()
    {
        (_picker, _expedientes) = (true, null);
        StateHasChanged();
        var resp = await SendAsync(h => h.GetAsync("/api/folders/archivo-central"));
        _expedientes = resp is { IsSuccessStatusCode: true } ? await resp.Content.ReadFromJsonAsync<List<ArchivoCentralFilaDto>>() ?? new() : new();
        StateHasChanged();
        try { await Js.InvokeVoidAsync("propiaUI.focusBySelector", ".pst-pick-in"); } catch { }
    }

    private async Task AdjuntarExpedienteAsync(ArchivoCentralFilaDto d)
    {
        (_picker, _leyendo) = (false, d.Nombre);
        StateHasChanged();
        try
        {
            if (await AsegurarConversacionAsync() is not Guid id) { Toast("No se pudo adjuntar. Intenta de nuevo."); return; }
            await AdjuntadoAsync(id, await SendAsync(h => h.PostAsJsonAsync($"{Api}/conversaciones/{id}/adjuntos/expediente", new AdjuntarPatyExpedienteRequest(d.Id))));
        }
        finally { _leyendo = null; StateHasChanged(); }
    }

    private async Task QuitarAdjuntoAsync(PatyAdjuntoDto a)
    {
        if (_actual is not Guid id) return;
        var resp = await SendAsync(h => h.DeleteAsync($"{Api}/conversaciones/{id}/adjuntos/{a.Id}"));
        if (resp is { IsSuccessStatusCode: true } or { StatusCode: HttpStatusCode.NotFound }) _adjuntos.RemoveAll(x => x.Id == a.Id);
        else Toast("No se pudo quitar. Intenta de nuevo.");
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage? resp, string porDefecto)
    {
        try
        {
            if (resp is not null && JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.TryGetProperty("error", out var e) && e.GetString() is { Length: > 0 } t) return t;
        }
        catch (JsonException) { }
        return porDefecto;
    }

    private void Detener()
    {
        if (_actual is Guid id && _enCurso.TryGetValue(id, out var cts)) cts.Cancel();
    }

    private void CerrarPropuesta(string estado)
    {
        if (_mensajes.Count > 0 && _mensajes[^1].Propuesta == PatyPropuestaEstado.Pendiente) _mensajes[^1] = _mensajes[^1] with { Propuesta = estado };
    }

    private static PatyMensajeDto Local(bool yo, string texto)
        => new(Guid.NewGuid(), yo, texto, Array.Empty<string>(), null, Array.Empty<AsistenteEnlaceDto>(), null, false, false);

    private async Task CopiarAsync(string texto)
    {
        var ok = false;
        try { ok = await Js.InvokeAsync<bool>("propiaUI.copiarTexto", texto); } catch { }
        Toast(ok ? "Copiado." : "No se pudo copiar.");
    }

    private async Task CambiarAgenteAsync(AsistenteAgenteDto a)
    {
        var resp = await SendAsync(h => h.PutAsJsonAsync(Api, new ActualizarAsistenteRequest(a.Id)));
        if (resp is not { IsSuccessStatusCode: true } || await resp.Content.ReadFromJsonAsync<AsistenteConfigDto>() is not { } cfg)
        {
            Toast("No se pudo cambiar el agente. Intenta de nuevo.");
            return;
        }
        Paty.FijarConfig(cfg);
        if (_panel == PanelContexto) await CargarContextoAsync();
        Toast($"{Paty.Nombre} ahora funciona con \u00ab{a.Nombre}\u00bb.");
    }

    // =============================== utilidades ===============================

    private async Task EnfocarAsync()
    {
        try { await Js.InvokeVoidAsync("propiaUI.focusBySelector", ".pst-in"); } catch { }
    }

    private void OnCambio() => _ = InvokeAsync(StateHasChanged);

    private void Toast(string texto)
    {
        _toastCts?.Cancel();
        var cts = _toastCts = new CancellationTokenSource();
        _toast = texto;
        StateHasChanged();
        _ = Task.Delay(3600, cts.Token).ContinueWith(t =>
        {
            if (t.IsCanceled || _disposed) return;
            _toast = null;
            _ = InvokeAsync(StateHasChanged);
        }, TaskScheduler.Default);
    }

    /// <summary>Llamada al API con el JWT; ante un 401 intenta el refresh una vez y reintenta. Null = no se pudo.</summary>
    private async Task<HttpResponseMessage?> SendAsync(Func<HttpClient, Task<HttpResponseMessage>> call, CancellationToken ct = default)
    {
        try
        {
            var resp = await call(Auth());
            if (resp.StatusCode != HttpStatusCode.Unauthorized) return resp;
            var nuevo = await SessionHelper.HandleUnauthorizedAsync(Js, Nav);
            if (string.IsNullOrEmpty(nuevo)) return null;
            _jwt = nuevo;
            return await call(Auth());
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    private HttpClient Auth()
    {
        var http = HttpFactory.CreateClient("PropiaApi");
        if (!string.IsNullOrEmpty(_jwt)) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _jwt);
        http.Timeout = TimeSpan.FromSeconds(150);
        return http;
    }

    // Una respuesta en curso no se cancela al salir de la pagina: queda guardada en la conversacion.
    public void Dispose()
    {
        _disposed = true;
        Paty.Cambio -= OnCambio;
        Nav.LocationChanged -= OnLocationChanged;
        _toastCts?.Cancel();
    }
}
