using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Propia.Application.Calendario;
using Propia.Domain.Enums;
using Propia.Shared.Auth;
using Propia.Web.Components.Shared.Firmas;

namespace Propia.Web.Components.Pages.Capa2;

/// <summary>
/// Calendario global de la copropiedad (/calendario, hand-off 2026-12-19, maqueta replica/js/mod-calendario.js).
/// Junta en una agenda lo que tiene fecha en los modulos (api/calendario/eventos/buscar) + los eventos propios.
/// Filtros: copropiedades del usuario (una o varias) y conceptos (categorias), con el MISMO desplegable; se
/// guardan en api/calendario/config. Vistas Mes / Semana / Dia / Agenda. Arrastrar reprograma tareas,
/// mantenimientos y eventos propios en su modulo dueno (los vencimientos no se mueven).
/// </summary>
public partial class Calendario
{
    // ---------------------------------------------------------------- conceptos (orden del desplegable)
    private sealed record Concepto(CategoriaEvento Cat, string Etiqueta, string Detalle, string Icono, string? Modulo);

    private static readonly Concepto[] Conceptos =
    {
        new(CategoriaEvento.Tarea, "Tareas", "Fecha de vencimiento", "fi-rr-list-check", "Tareas"),
        new(CategoriaEvento.Mantenimiento, "Mantenimientos", "Programaci\u00f3n de mantenimientos", "fi-rr-screwdriver", "Mantenimientos"),
        new(CategoriaEvento.Asamblea, "Asambleas y reuniones", "Asambleas, consejo y comit\u00e9s", "fi-rr-podium-star", "Asambleas"),
        new(CategoriaEvento.Reserva, "Reservas de zonas", "Reservas de zonas comunes", "fi-rr-calendar-check", "Reservas"),
        new(CategoriaEvento.BloqueoZona, "Cierres de zonas", "Zonas fuera de servicio", "fi-rr-lock", "Reservas"),
        new(CategoriaEvento.Pqrsd, "PQRSD por vencer", "T\u00e9rmino legal de respuesta", "fi-rr-comments-question", "PQRSD"),
        new(CategoriaEvento.VencimientoContrato, "Contratos por vencer", "Fin de vigencia del contrato", "fi-rr-file-signature", "Contratos"),
        new(CategoriaEvento.VencimientoPoliza, "P\u00f3lizas por vencer", "Fin de vigencia de la p\u00f3liza", "fi-rr-shield", "Seguros"),
        new(CategoriaEvento.Interno, "Mis eventos", "Recordatorios y bloqueos propios", "fi-rr-user", null),
    };

    private static Concepto ConceptoDe(CategoriaEvento c) => Conceptos.FirstOrDefault(x => x.Cat == c) ?? Conceptos[^1];

    private static readonly (TipoEventoInterno Tipo, string Texto)[] TiposInternos =
    {
        (TipoEventoInterno.RecordatorioPersonal, "Recordatorio personal"),
        (TipoEventoInterno.RecordatorioEquipo, "Recordatorio del equipo"),
        (TipoEventoInterno.Bloqueo, "Bloqueo de agenda"),
    };

    private static readonly string[] Dow = { "Lun", "Mar", "Mi\u00e9", "Jue", "Vie", "S\u00e1b", "Dom" };
    private static readonly string[] DowLargo = { "domingo", "lunes", "martes", "mi\u00e9rcoles", "jueves", "viernes", "s\u00e1bado" };
    private static readonly string[] Meses = { "enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre" };
    private static readonly string[] Mes3 = { "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic" };
    private const int HI = 6, HF = 22, PX = 44;   // Semana/Dia: 6:00 a 22:00, 44 px por hora
    private static readonly TimeSpan Col = TimeSpan.FromHours(-5);

    /// <summary>Evento ya en hora de Colombia, listo para pintar.</summary>
    private sealed class Ev
    {
        public required EventoCalendarioDto Dto { get; init; }
        public DateTime Ini { get; init; }
        public DateTime? Fin { get; init; }
        public bool TodoDia => Dto.EsDiaCompleto;
        public DateTime FinDe => Fin ?? Ini;
        public int Carril { get; set; }
    }

    // ---------------------------------------------------------------- estado
    private string? _jwt;
    private bool _authChecked, _cargando, _guardando;
    private string _vista = "mes";
    private DateTime _hoy = DateTime.Today;
    private DateTime _ref = DateTime.Today;
    private DateTime _mini = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private List<CopropiedadCalendarioDto> _copropiedades = new();
    private List<Guid> _cops = new();
    private readonly HashSet<CategoriaEvento> _off = new();
    private bool _soloMios;
    private string _q = string.Empty;
    private string? _menu;            // desplegable abierto: "cop" | "cat"
    private List<Ev> _eventos = new();
    private List<Ev> _vencimientos = new();
    private (DateTime Desde, DateTime Hasta) _rangoCargado;
    private CalendarioConfigDto? _config;
    private string? _error;
    private string? _toast;
    private int _toastN;
    private bool _scrollSemana;

    // detalle (tarjeta flotante anclada al clic)
    private Ev? _sel;
    private double _popX, _popY;

    // modales
    private string? _modal;           // "evento" | "ical" | "dia"
    private DateTime _modalDia;
    private Ev? _editando;
    private string _fTitulo = "", _fFecha = "", _fHIni = "09:00", _fHFin = "10:00", _fDesc = "", _fErr = "";
    private Guid _fCop;
    private TipoEventoInterno _fTipo = TipoEventoInterno.RecordatorioPersonal;
    private bool _fDia;
    private int _fAviso = 60;
    private Guid? _icalToken;

    // arrastrar
    private Ev? _arr;
    private string? _over;

    private FirmasCliente Api => new(HttpFactory, Js, Nav, _jwt);
    private Guid? Activa => _copropiedades.FirstOrDefault(c => c.Activa)?.TenantId;
    private bool Multi => _cops.Count > 1;

    // ---------------------------------------------------------------- ciclo de vida
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try { _jwt = await Js.InvokeAsync<string?>("sessionStorage.getItem", "propia_jwt"); } catch { }
            _authChecked = true;
            if (!string.IsNullOrWhiteSpace(_jwt)) await IniciarAsync();
            StateHasChanged();
            return;
        }
        if (_scrollSemana)
        {
            _scrollSemana = false;
            try { await Js.InvokeVoidAsync("propiaUI.scrollTopPx", ".cgl-tg-scroll", (7 - HI) * PX); } catch { }
        }
    }

    private async Task IniciarAsync()
    {
        _cargando = true;
        var (okC, cops, errC) = await Api.GetAsync<List<CopropiedadCalendarioDto>>("/api/calendario/copropiedades");
        if (!okC) { _error = errC ?? "No se pudieron cargar las copropiedades."; _cargando = false; return; }
        _copropiedades = cops ?? new();
        var (okCfg, cfg, _) = await Api.GetAsync<CalendarioConfigDto>("/api/calendario/config");
        _config = okCfg ? cfg : null;

        // Copropiedades guardadas (solo las que sigue viendo); si no hay, la activa.
        var accesibles = _copropiedades.Select(c => c.TenantId).ToHashSet();
        _cops = (_config?.FiltroCopropiedades ?? Array.Empty<Guid>()).Where(accesibles.Contains).Distinct().ToList();
        if (_cops.Count == 0 && Activa is Guid a) _cops.Add(a);
        if (_cops.Count == 0 && _copropiedades.Count > 0) _cops.Add(_copropiedades[0].TenantId);
        if (_config?.FiltroTipos is { Count: > 0 } tipos)
            foreach (var c in Conceptos.Where(c => !tipos.Contains(c.Cat))) _off.Add(c.Cat);

        int ancho = 1280;
        try { ancho = await Js.InvokeAsync<int>("propiaUI.anchoVentana"); } catch { }
        _vista = ancho < 700 ? "agenda" : VistaTexto(_config?.UltimaVista ?? VistaCalendario.Mes);
        _scrollSemana = _vista is "semana" or "dia";
        await CargarAsync(forzar: true);
        _cargando = false;
    }

    private static string VistaTexto(VistaCalendario v) => v switch
    {
        VistaCalendario.Agenda => "agenda",
        VistaCalendario.Semana => "semana",
        VistaCalendario.Dia => "dia",
        _ => "mes"
    };

    private static VistaCalendario VistaEnum(string v) => v switch
    {
        "agenda" => VistaCalendario.Agenda,
        "semana" => VistaCalendario.Semana,
        "dia" => VistaCalendario.Dia,
        _ => VistaCalendario.Mes
    };

    // ---------------------------------------------------------------- carga
    /// <summary>Trae los eventos del rango visible (de las copropiedades elegidas) y los proximos vencimientos.</summary>
    private async Task CargarAsync(bool forzar = false)
    {
        var (d, h) = Rango();
        if (!forzar && _rangoCargado.Desde <= d && _rangoCargado.Hasta >= h) return;
        // Se trae un poco de margen (mes completo + semanas vecinas) para que navegar no recargue a cada clic.
        var desde = d.AddDays(-7);
        var hasta = h.AddDays(7);
        var filtro = new FiltroCalendarioDto(DateOnly.FromDateTime(desde), DateOnly.FromDateTime(hasta), _cops, null, _soloMios);
        var (ok, lista, err) = await Api.PostAsync<List<EventoCalendarioDto>>("/api/calendario/eventos/buscar", filtro);
        if (!ok) { _error = err ?? "No se pudo cargar el calendario."; return; }
        _error = null;
        _eventos = (lista ?? new()).Select(Vm).ToList();
        _rangoCargado = (desde, hasta);

        // Proximos vencimientos: vencidos (hasta 90 dias atras) + lo que vence en los proximos 15 dias.
        var fv = new FiltroCalendarioDto(DateOnly.FromDateTime(_hoy.AddDays(-90)), DateOnly.FromDateTime(_hoy.AddDays(15)), _cops,
            new[] { CategoriaEvento.Pqrsd, CategoriaEvento.Tarea, CategoriaEvento.VencimientoContrato, CategoriaEvento.VencimientoPoliza }, _soloMios);
        var (okV, venc, _) = await Api.PostAsync<List<EventoCalendarioDto>>("/api/calendario/eventos/buscar", fv);
        _vencimientos = okV
            ? (venc ?? new()).Select(Vm).Where(e => e.TodoDia && e.Ini < _hoy.AddDays(15) && (e.Dto.EsVencido || e.Ini >= _hoy))
                .OrderBy(e => e.Ini).ToList()
            : new();
    }

    private static Ev Vm(EventoCalendarioDto d) => new()
    {
        Dto = d,
        Ini = d.FechaInicio.ToOffset(Col).DateTime,
        Fin = d.FechaFin?.ToOffset(Col).DateTime
    };

    private async Task GuardarConfigAsync()
    {
        if (_config is null) return;
        var tipos = _off.Count == 0 ? null : Conceptos.Where(c => !_off.Contains(c.Cat)).Select(c => c.Cat).ToList();
        var req = new ActualizarConfigCalendarioRequest(_config.VistaDefault, _cops, tipos,
            _config.AnticipacionAsamblea, _config.AnticipacionTarea, _config.AnticipacionMantenimiento, _config.AnticipacionPqrsd,
            VistaEnum(_vista));
        var (ok, _) = await Api.EnviarSinDatoAsync(HttpMethod.Put, "/api/calendario/config", req);
        if (ok) _config = _config with { UltimaVista = VistaEnum(_vista), FiltroCopropiedades = _cops.ToList(), FiltroTipos = tipos };
    }

    // ---------------------------------------------------------------- fechas
    private static DateTime Lunes(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));
    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string Hm(DateTime d) => d.ToString("HH:mm");
    private static string Key(DateTime d) => d.ToString("yyyy-MM-dd");
    private static string FLarga(DateTime d) => $"{Cap(DowLargo[(int)d.DayOfWeek])} {d.Day} de {Meses[d.Month - 1]} de {d.Year}";
    private int DiasA(DateTime d) => (int)Math.Round((d.Date - _hoy).TotalDays);

    private (DateTime Desde, DateTime Hasta) Rango()
    {
        var r = _ref;
        switch (_vista)
        {
            case "mes":
                var p = new DateTime(r.Year, r.Month, 1);
                var u = p.AddMonths(1).AddDays(-1);
                return (Lunes(p), Lunes(u).AddDays(7));
            case "semana": var l = Lunes(r); return (l, l.AddDays(7));
            case "dia": return (r.Date, r.Date.AddDays(1));
            default: return (r.Date, r.Date.AddDays(30));
        }
    }

    private string TituloPeriodo()
    {
        var r = _ref;
        if (_vista == "mes") return $"{Cap(Meses[r.Month - 1])} {r.Year}";
        if (_vista == "semana")
        {
            var l = Lunes(r); var f = l.AddDays(6);
            return $"{l.Day}{(l.Month != f.Month ? " " + Mes3[l.Month - 1] : "")} \u2013 {f.Day} {Mes3[f.Month - 1]} {f.Year}";
        }
        if (_vista == "dia") return FLarga(r);
        return $"Pr\u00f3ximos 30 d\u00edas desde el {r.Day} {Mes3[r.Month - 1]}";
    }

    private static string HoraTxt(Ev e) => e.TodoDia ? "Todo el d\u00eda" : Hm(e.Ini) + (e.Fin is { } f ? " \u2013 " + Hm(f) : "");

    // ---------------------------------------------------------------- filtros
    private bool Visible(Ev e)
    {
        if (e.Dto.TenantId is Guid t && !_cops.Contains(t)) return false;
        if (_off.Contains(e.Dto.Categoria)) return false;
        if (_q.Length > 0)
        {
            var txt = $"{e.Dto.Titulo} {e.Dto.Lugar} {e.Dto.Responsable} {e.Dto.Codigo}";
            if (!txt.Contains(_q, StringComparison.CurrentCultureIgnoreCase)) return false;
        }
        return true;
    }

    private List<Ev> EnDia(DateTime d) => _eventos
        .Where(e => Visible(e) && e.Ini.Date <= d.Date && e.FinDe.Date >= d.Date)
        .OrderByDescending(e => e.TodoDia).ThenBy(e => e.Ini).ThenBy(e => e.Dto.Titulo)
        .ToList();

    private bool EnRango(Ev e, (DateTime Desde, DateTime Hasta) rg) => e.Ini.Date < rg.Hasta && e.FinDe.Date >= rg.Desde;

    private int ConteoConcepto(CategoriaEvento c)
    {
        var rg = Rango();
        return _eventos.Count(e => e.Dto.Categoria == c && (e.Dto.TenantId is not Guid t || _cops.Contains(t)) && EnRango(e, rg));
    }

    private int? ConteoCopropiedad(Guid id)
    {
        if (!_cops.Contains(id)) return null;   // solo se cargan las elegidas
        var rg = Rango();
        return _eventos.Count(e => e.Dto.TenantId == id && EnRango(e, rg));
    }

    private CopropiedadCalendarioDto? CopDe(Guid? id) => id is Guid g ? _copropiedades.FirstOrDefault(c => c.TenantId == g) : null;
    private static string CopCorto(string nombre)
        => System.Text.RegularExpressions.Regex.Replace(nombre, @"^(Edificio|Conjunto)\s+", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private string EtiquetaCops()
    {
        var sel = _copropiedades.Where(c => _cops.Contains(c.TenantId)).ToList();
        if (sel.Count == _copropiedades.Count && sel.Count > 1) return "Todas las copropiedades";
        return sel.Count == 1 ? CopCorto(sel[0].Nombre) : $"{sel.Count} copropiedades";
    }

    private string EtiquetaConceptos()
    {
        var on = Conceptos.Where(c => !_off.Contains(c.Cat)).ToList();
        var lbl = on.Count == Conceptos.Length ? "Todos los conceptos" : on.Count == 1 ? on[0].Etiqueta : $"{on.Count} conceptos";
        return lbl + (_soloMios ? " \u00b7 m\u00edos" : "");
    }

    private void AbrirMenu(string k) { _menu = _menu == k ? null : k; }
    private void CerrarMenu() { _menu = null; }

    private async Task ToggleCopAsync(Guid id, bool marcar)
    {
        if (marcar) { if (!_cops.Contains(id)) _cops.Add(id); }
        else if (_cops.Count > 1) _cops.Remove(id);
        else { Toast("Deja al menos una copropiedad seleccionada."); return; }
        await FiltroCambioAsync(recargar: true);
    }

    private async Task TodasCopsAsync(bool marcar)
    {
        _cops = marcar ? _copropiedades.Select(c => c.TenantId).ToList() : (Activa is Guid a ? new List<Guid> { a } : _cops.Take(1).ToList());
        await FiltroCambioAsync(recargar: true);
    }

    private async Task SoloCopAsync(Guid id) { _cops = new List<Guid> { id }; await FiltroCambioAsync(recargar: true); }

    private async Task SoloActivaAsync()
    {
        if (Activa is Guid a) _cops = new List<Guid> { a };
        _menu = null;
        await FiltroCambioAsync(recargar: true);
    }

    private async Task ToggleConceptoAsync(CategoriaEvento c, bool marcar)
    {
        if (!marcar && Conceptos.Count(x => !_off.Contains(x.Cat)) <= 1) { Toast("Deja al menos un concepto seleccionado."); return; }
        if (marcar) _off.Remove(c); else _off.Add(c);
        await FiltroCambioAsync(recargar: false);
    }

    private async Task TodosConceptosAsync(bool marcar)
    {
        _off.Clear();
        if (!marcar) foreach (var c in Conceptos.Skip(1)) _off.Add(c.Cat);
        await FiltroCambioAsync(recargar: false);
    }

    private async Task SoloConceptoAsync(CategoriaEvento c)
    {
        _off.Clear();
        foreach (var x in Conceptos.Where(x => x.Cat != c)) _off.Add(x.Cat);
        await FiltroCambioAsync(recargar: false);
    }

    private async Task SoloMiosAsync(bool v) { _soloMios = v; await FiltroCambioAsync(recargar: true); }

    private async Task FiltroCambioAsync(bool recargar)
    {
        CerrarPop();
        if (recargar) await CargarAsync(forzar: true);
        await GuardarConfigAsync();
    }

    // ---------------------------------------------------------------- navegacion
    private async Task CambiarVistaAsync(string v)
    {
        _vista = v;
        CerrarPop();
        _scrollSemana = v is "semana" or "dia";
        await CargarAsync();
        await GuardarConfigAsync();
    }

    private async Task MoverAsync(int n)
    {
        var r = _ref;
        _ref = _vista switch
        {
            "mes" => new DateTime(r.Year, r.Month, 1).AddMonths(n),
            "semana" => r.AddDays(7 * n),
            "dia" => r.AddDays(n),
            _ => r.AddDays(30 * n)
        };
        _mini = new DateTime(_ref.Year, _ref.Month, 1);
        CerrarPop();
        await CargarAsync();
    }

    private async Task HoyAsync()
    {
        _ref = _hoy;
        _mini = new DateTime(_hoy.Year, _hoy.Month, 1);
        _scrollSemana = _vista is "semana" or "dia";
        CerrarPop();
        await CargarAsync();
    }

    private async Task IrAsync(DateTime d, string? vista = null, bool desdeMini = false)
    {
        _ref = d.Date;
        if (vista is not null) _vista = vista;
        if (!desdeMini) _mini = new DateTime(_ref.Year, _ref.Month, 1);
        _scrollSemana = _vista is "semana" or "dia";
        CerrarPop();
        await CargarAsync();
        if (vista is not null) await GuardarConfigAsync();
    }

    private void MiniMover(int n) => _mini = _mini.AddMonths(n);

    // ---------------------------------------------------------------- detalle
    private void AbrirPop(Ev e, MouseEventArgs m)
    {
        if (_sel == e) { CerrarPop(); return; }
        _menu = null;
        _sel = e;
        _popX = m.ClientX;
        _popY = m.ClientY;
    }

    private void CerrarPop() => _sel = null;

    private string PopEstilo()
    {
        var x = (int)_popX + 14;
        var y = (int)_popY - 20;
        return $"left:clamp(10px, {x}px, calc(100vw - 340px)); top:clamp(10px, {y}px, calc(100vh - 380px));";
    }

    private async Task VencimientoClicAsync(Ev e, MouseEventArgs m)
    {
        // Desde "Proximos vencimientos": ir a su fecha si no esta en el periodo y prender su concepto.
        if (_vista != "agenda" && !EnRango(e, Rango())) { _ref = e.Ini.Date; _mini = new DateTime(_ref.Year, _ref.Month, 1); }
        if (_off.Remove(e.Dto.Categoria)) await GuardarConfigAsync();
        await CargarAsync();
        var enVista = _eventos.FirstOrDefault(x => x.Dto.Id == e.Dto.Id) ?? e;
        _sel = null;
        AbrirPop(enVista, m);
    }

    private string TextoAbrirEn(Ev e)
    {
        var mod = ConceptoDe(e.Dto.Categoria).Modulo ?? "su m\u00f3dulo";
        if (e.Dto.TenantId is Guid t && t != Activa) return $"Abrir en {mod} ({CopCorto(CopDe(t)?.Nombre ?? "otra copropiedad")})";
        return $"Abrir en {mod}";
    }

    /// <summary>"Abrir en ...": si el evento es de otra copropiedad, primero se cambia a ella (switch-tenant).</summary>
    private async Task AbrirEnModuloAsync(Ev e)
    {
        var url = e.Dto.UrlModuloOrigen;
        if (string.IsNullOrWhiteSpace(url)) return;
        if (e.Dto.TenantId is not Guid t || t == Activa) { Nav.NavigateTo(url); return; }
        var cop = CopDe(t);
        var (ok, dto, err) = await Api.PostAsync<LoginResponseDto>("/connect/switch-tenant", new SwitchTenantRequestDto(t));
        if (!ok || dto is null) { Toast(err ?? "No se pudo cambiar de copropiedad."); return; }
        await Js.InvokeVoidAsync("propiaUI.guardarSesionEIr", dto.AccessToken, t.ToString(), cop?.Nombre ?? "", url, 0);
    }

    // ---------------------------------------------------------------- eventos propios
    private void AbrirNuevo(DateTime? fecha = null, int? hora = null)
    {
        CerrarPop();
        _menu = null;
        _editando = null;
        var f = fecha ?? (_vista == "mes" ? (_ref.Month == _hoy.Month && _ref.Year == _hoy.Year ? _hoy : _ref) : _ref);
        var h0 = hora ?? 9;
        _fTitulo = ""; _fDesc = ""; _fErr = "";
        _fFecha = Key(f);
        _fDia = false;
        _fHIni = $"{h0:00}:00";
        _fHFin = $"{Math.Min(23, h0 + 1):00}:00";
        _fTipo = TipoEventoInterno.RecordatorioPersonal;
        _fAviso = 60;
        _fCop = Activa is Guid a && _cops.Contains(a) ? a : (_cops.FirstOrDefault() is var c && c != Guid.Empty ? c : Activa ?? Guid.Empty);
        _modal = "evento";
    }

    private void AbrirEditar(Ev e)
    {
        CerrarPop();
        _editando = e;
        _fTitulo = e.Dto.Titulo; _fDesc = e.Dto.Descripcion ?? ""; _fErr = "";
        _fFecha = Key(e.Ini);
        _fDia = e.TodoDia;
        _fHIni = e.TodoDia ? "09:00" : Hm(e.Ini);
        _fHFin = e.Fin is { } f && !e.TodoDia ? Hm(f) : $"{Math.Min(23, e.Ini.Hour + 1):00}:00";
        _fTipo = e.Dto.TipoInterno ?? TipoEventoInterno.RecordatorioPersonal;
        _fAviso = e.Dto.RecordatorioMinutos ?? 0;
        _fCop = e.Dto.TenantId ?? Activa ?? Guid.Empty;
        _modal = "evento";
    }

    private async Task GuardarEventoAsync()
    {
        var titulo = _fTitulo.Trim();
        if (titulo.Length == 0 || !DateOnly.TryParse(_fFecha, out var fecha)) { _fErr = "El t\u00edtulo y la fecha son obligatorios."; return; }
        DateTimeOffset ini, fin;
        DateTimeOffset? finOpt = null;
        if (_fDia)
        {
            ini = new DateTimeOffset(fecha.ToDateTime(TimeOnly.MinValue), Col);
        }
        else
        {
            if (!TimeOnly.TryParse(_fHIni, out var hi)) hi = new TimeOnly(9, 0);
            ini = new DateTimeOffset(fecha.ToDateTime(hi), Col);
            if (TimeOnly.TryParse(_fHFin, out var hf))
            {
                fin = new DateTimeOffset(fecha.ToDateTime(hf), Col);
                if (fin <= ini) { _fErr = "La hora final debe ser posterior a la inicial."; return; }
                finOpt = fin;
            }
        }
        int? aviso = _fAviso > 0 ? _fAviso : null;
        var desc = string.IsNullOrWhiteSpace(_fDesc) ? null : _fDesc.Trim();
        _guardando = true;
        try
        {
            if (_editando is null)
            {
                var req = new CrearEventoInternoRequest(_fCop == Guid.Empty ? null : _fCop, titulo, desc, _fTipo, ini, finOpt, _fDia, aviso);
                var (ok, _, err) = await Api.PostAsync<EventoInternoDto>("/api/calendario/eventos-internos", req);
                if (!ok) { _fErr = err ?? "No se pudo crear el evento."; return; }
                if (_fCop != Guid.Empty && !_cops.Contains(_fCop)) _cops.Add(_fCop);   // que se vea donde se creo
            }
            else
            {
                var id = Guid.Parse(_editando.Dto.Id["interno:".Length..]);
                var req = new ActualizarEventoInternoRequest(titulo, desc, _fTipo, ini, finOpt, _fDia, aviso);
                var (ok, err) = await Api.EnviarSinDatoAsync(HttpMethod.Put, $"/api/calendario/eventos-internos/{id}", req);
                if (!ok) { _fErr = err ?? "No se pudo guardar el evento."; return; }
            }
            var editado = _editando is not null;
            _off.Remove(CategoriaEvento.Interno);
            _modal = null;
            _ref = fecha.ToDateTime(TimeOnly.MinValue);
            _mini = new DateTime(_ref.Year, _ref.Month, 1);
            await CargarAsync(forzar: true);
            await GuardarConfigAsync();
            Toast(editado ? "Evento actualizado." : "Evento creado.");
        }
        finally { _guardando = false; }
    }

    private Ev? _porEliminar;
    private void PedirEliminar(Ev e) { CerrarPop(); _porEliminar = e; }

    private async Task EliminarAsync()
    {
        if (_porEliminar is null) return;
        var id = Guid.Parse(_porEliminar.Dto.Id["interno:".Length..]);
        var (ok, err) = await Api.EnviarSinDatoAsync(HttpMethod.Delete, $"/api/calendario/eventos-internos/{id}");
        _porEliminar = null;
        if (!ok) { Toast(err ?? "No se pudo eliminar el evento."); return; }
        await CargarAsync(forzar: true);
        Toast("Evento eliminado.");
    }

    // ---------------------------------------------------------------- lista del dia ("+N mas")
    private void AbrirDia(DateTime d) { CerrarPop(); _modalDia = d; _modal = "dia"; }

    private void DiaEventoClic(Ev e, MouseEventArgs m) { _modal = null; AbrirPop(e, m); }

    // ---------------------------------------------------------------- iCal
    private async Task AbrirIcalAsync()
    {
        CerrarPop();
        var (ok, cfg, _) = await Api.GetAsync<CalendarioConfigDto>("/api/calendario/config");
        if (ok && cfg is not null) { _config = cfg; _icalToken = cfg.IcalToken; }
        _modal = "ical";
    }

    private string IcalUrl => _icalToken is Guid t ? $"{ApiBase}/api/calendario/ical/{t}.ics" : "";
    private string ApiBase => Config["PropiaApi:BaseUrl"]?.TrimEnd('/') ?? Nav.BaseUri.TrimEnd('/');

    private async Task GenerarIcalAsync()
    {
        var (ok, r, err) = await Api.PostAsync<System.Text.Json.JsonElement>("/api/calendario/ical/token", null);
        if (!ok) { Toast(err ?? "No se pudo generar el enlace."); return; }
        if (r.ValueKind == System.Text.Json.JsonValueKind.Object && r.TryGetProperty("token", out var tk) && tk.TryGetGuid(out var g)) _icalToken = g;
    }

    private async Task RevocarIcalAsync()
    {
        var (ok, err) = await Api.EnviarSinDatoAsync(HttpMethod.Delete, "/api/calendario/ical/token");
        if (!ok) { Toast(err ?? "No se pudo revocar el enlace."); return; }
        _icalToken = null;
    }

    private async Task CopiarIcalAsync()
    {
        var ok = false;
        try { ok = await Js.InvokeAsync<bool>("propiaUI.copiarTexto", IcalUrl); } catch { }
        Toast(ok ? "Enlace copiado." : "No se pudo copiar: selecci\u00f3nalo y c\u00f3pialo a mano.");
    }

    // ---------------------------------------------------------------- arrastrar para reprogramar
    private bool Arrastrable(Ev e)
        => e.Dto.PuedeMover && (e.Dto.Categoria == CategoriaEvento.Interno || e.Dto.TenantId == Activa);

    private void DragStart(Ev e) { _arr = e; CerrarPop(); }
    private void DragEnd() { _arr = null; _over = null; }
    private void DragEnter(string k) { if (_arr is not null) _over = k; }

    /// <summary>Soltar en un dia (Mes / Todo el dia) o en una franja de media hora (Semana / Dia).</summary>
    private async Task SoltarAsync(DateTime dia, double? hora)
    {
        var e = _arr;
        _arr = null; _over = null;
        if (e is null) return;
        if (!Arrastrable(e))
        {
            Toast(e.Dto.TenantId != Activa ? "Para moverlo, c\u00e1mbiate a su copropiedad." : "Este evento se cambia en su m\u00f3dulo.");
            return;
        }
        var cat = e.Dto.Categoria;
        string? err = null;
        DateTime nueva;
        if (cat == CategoriaEvento.Interno)
        {
            var dur = e.Fin is { } f ? f - e.Ini : TimeSpan.Zero;
            var todoDia = e.TodoDia;
            if (hora is double hh)
            {
                nueva = dia.Date.AddHours(Math.Floor(hh)).AddMinutes(hh % 1 * 60);
                if (todoDia) { todoDia = false; dur = TimeSpan.FromHours(1); }
            }
            else nueva = todoDia ? dia.Date : dia.Date.Add(e.Ini.TimeOfDay);
            var id = Guid.Parse(e.Dto.Id["interno:".Length..]);
            DateTimeOffset? fin = dur > TimeSpan.Zero ? new DateTimeOffset(nueva + dur, Col) : null;
            var req = new ActualizarEventoInternoRequest(e.Dto.Titulo, e.Dto.Descripcion, e.Dto.TipoInterno ?? TipoEventoInterno.RecordatorioPersonal,
                new DateTimeOffset(nueva, Col), fin, todoDia, e.Dto.RecordatorioMinutos);
            (_, err) = await Api.EnviarSinDatoAsync(HttpMethod.Put, $"/api/calendario/eventos-internos/{id}", req);
            if (err is null) Toast($"\u00ab{e.Dto.Titulo}\u00bb pas\u00f3 al {nueva.Day} {Mes3[nueva.Month - 1]}{(todoDia ? "" : " a las " + Hm(nueva))}.");
        }
        else
        {
            // Tareas y mantenimientos tienen solo fecha: se cambia el dia (la hora de la franja no aplica).
            nueva = dia.Date;
            var regId = Guid.Parse(e.Dto.Id[(e.Dto.Id.IndexOf(':') + 1)..]);
            if (cat == CategoriaEvento.Tarea)
            {
                (_, err) = await Api.EnviarSinDatoAsync(HttpMethod.Patch, $"/api/tareas/{regId}/inline",
                    new { Campo = "fechavencimiento", Fecha = DateOnly.FromDateTime(nueva) });
            }
            else if (cat == CategoriaEvento.Mantenimiento)
            {
                var (okG, det, errG) = await Api.GetAsync<Propia.Application.Mantenimiento.IntervencionDetalleDto>($"/api/mantenimiento/intervenciones/{regId}");
                if (!okG || det is null) err = errG ?? "No se encontr\u00f3 el mantenimiento.";
                else
                {
                    var req = new Propia.Application.Mantenimiento.ActualizarIntervencionRequest(det.Titulo, det.Descripcion, det.Prioridad,
                        det.ProveedorId, det.ResponsableInternoId, DateOnly.FromDateTime(nueva), false);
                    (_, err) = await Api.EnviarSinDatoAsync(HttpMethod.Put, $"/api/mantenimiento/intervenciones/{regId}", req);
                }
            }
            if (err is null) Toast($"\u00ab{e.Dto.Titulo}\u00bb pas\u00f3 al {nueva.Day} {Mes3[nueva.Month - 1]}.");
        }
        if (err is not null) Toast(err);
        await CargarAsync(forzar: true);
    }

    // ---------------------------------------------------------------- semana / dia: carriles
    private static void AsignarCarriles(List<Ev> lista, out int carriles)
    {
        var fines = new List<DateTime>();
        foreach (var e in lista)
        {
            var c = 0;
            while (c < fines.Count && fines[c] > e.Ini) c++;
            var fin = e.FinDe > e.Ini ? e.FinDe : e.Ini.AddMinutes(30);
            if (c == fines.Count) fines.Add(fin); else fines[c] = fin;
            e.Carril = c;
        }
        carriles = Math.Max(1, fines.Count);
    }

    private static string EstiloBloque(Ev e, int carriles)
    {
        var ini = Math.Max(HI, e.Ini.Hour + e.Ini.Minute / 60.0);
        var fin = e.Fin is { } f && f.Date == e.Ini.Date ? f.Hour + f.Minute / 60.0 : ini + .5;
        fin = Math.Min(HF, Math.Max(fin, ini + .5));
        var top = (ini - HI) * PX;
        var alto = Math.Max(22, (fin - ini) * PX - 2);
        var w = 100.0 / carriles;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return string.Format(inv, "top:{0:0.#}px;height:{1:0.#}px;left:calc({2:0.###}% + 2px);width:calc({3:0.###}% - 4px)", top, alto, e.Carril * w, w);
    }

    private static bool EsCorto(Ev e)
    {
        var ini = e.Ini.Hour + e.Ini.Minute / 60.0;
        var fin = e.Fin is { } f && f.Date == e.Ini.Date ? f.Hour + f.Minute / 60.0 : ini + .5;
        return (fin - ini) * PX < 40;
    }

    private static string Inv(double v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- aviso
    private void Toast(string m)
    {
        _toast = m;
        var n = ++_toastN;
        _ = OcultarToastAsync(n);
    }

    private async Task OcultarToastAsync(int n)
    {
        await Task.Delay(3500);
        if (n != _toastN) return;
        _toast = null;
        await InvokeAsync(StateHasChanged);
    }
}
