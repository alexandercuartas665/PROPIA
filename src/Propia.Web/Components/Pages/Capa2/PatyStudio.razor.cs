using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.JSInterop;
using Propia.Application.InfraestructuraIa;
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

    // Las de la maqueta "Crear un widget" y "Conectar otro sistema" entran con sus olas; mientras, dos consultas reales.
    private static readonly Habilidad[] Habilidades =
    {
        new("fi-rr-time-past", "Resumen del d\u00eda", "Lo pendiente y lo urgente", "\u00bfQu\u00e9 tengo pendiente hoy?"),
        new("fi-rr-megaphone", "Redactar comunicado", "Para residentes, listo para copiar", "Redacta un comunicado sobre el corte de agua del s\u00e1bado"),
        new("fi-rr-document", "Informe al consejo", "Resumen mensual de la gesti\u00f3n", "Prepara el informe mensual para el consejo"),
        new("fi-rr-comment-alt", "PQRSD por vencer", "Plazos que se acercan", "\u00bfQu\u00e9 PQRSD vencen pronto?"),
        new("fi-rr-file-signature", "Contratos y p\u00f3lizas", "Vencimientos pr\u00f3ximos", "\u00bfQu\u00e9 contratos o p\u00f3lizas vencen pronto?"),
        new("fi-rr-list-check", "Crear una tarea", "La propone, t\u00fa la confirmas", "Crea una tarea para revisar la bomba de agua"),
    };

    private static readonly string[] SugerenciasBase = { "\u00bfQu\u00e9 tengo pendiente hoy?", "\u00bfQu\u00e9 PQRSD vencen pronto?", "Crear una tarea" };

    private string? _jwt;
    private bool _listo, _cargando, _side = true, _sideMovil, _scrollPend, _disposed, _creando;
    private List<PatyConversacionDto> _lista = new();
    private Guid? _actual;
    private string? _titulo;
    private List<PatyMensajeDto> _mensajes = new();
    private IReadOnlyList<string> _sugerencias = SugerenciasBase;
    // Respuestas en curso por conversacion: se puede abrir otra mientras Paty termina (la respuesta se guarda igual).
    private readonly Dictionary<Guid, CancellationTokenSource> _enCurso = new();
    private PatyCompositor? _compositor;
    private string? _toast;
    private CancellationTokenSource? _toastCts;

    private bool Ocupado => _creando || (_actual is Guid id && _enCurso.ContainsKey(id));
    private bool Vacio => !_cargando && _actual is null && _mensajes.Count == 0;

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
                if (Paty.Disponible) await AplicarUrlAsync(Nav.Uri);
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
        StateHasChanged();
        await FijarUrlAsync();
        await EnfocarAsync();
    }

    private async Task AbrirAsync(Guid id)
    {
        _sideMovil = false;
        if (id == _actual) return;
        (_actual, _titulo, _mensajes, _cargando, _sugerencias) = (id, _lista.FirstOrDefault(c => c.Id == id)?.Titulo, new(), true, SugerenciasBase);
        StateHasChanged();
        await RecargarAsync(id, true);
        await FijarUrlAsync();
        await EnfocarAsync();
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
        if (ancho < 900) _sideMovil = !_sideMovil; else _side = !_side;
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
                var resp = await SendAsync(h => h.PostAsJsonAsync(Api + "/conversaciones", new CrearPatyConversacionRequest(texto)));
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
        _scrollPend = true;
        StateHasChanged();
        AsistenteRespuestaDto? r = null;
        try
        {
            var resp = await SendAsync(h => h.PostAsJsonAsync(Api + "/mensajes", req, cts.Token), cts.Token);
            if (resp is { IsSuccessStatusCode: true }) r = await resp.Content.ReadFromJsonAsync<AsistenteRespuestaDto>(cts.Token);
        }
        catch (Exception) { /* detenida, o la respuesta llego incompleta: abajo se decide que mostrar */ }
        finally { _enCurso.Remove(id); }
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
            }
        }
        _scrollPend = true;
        await CargarListaAsync();
        StateHasChanged();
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
