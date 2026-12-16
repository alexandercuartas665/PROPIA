using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Propia.Application.Firmas;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Enums;
using Propia.Web.Components.Shared;
using Propia.Web.Components.Shared.Firmas;
using Propia.Web.Components.Shared.Modals;

namespace Propia.Web.Components.Pages.Capa2;

/// <summary>
/// Pagina /firmas: logica de la vista tabla canonica (molde Correos recibidos) con un catalogo de columnas por
/// pestana. Columnas (orden, visibilidad, ancho) por copropiedad en unidades-config (entidades 'firma_porfirmar'
/// y 'firma'); agrupacion y orden de filas por navegador (localStorage, una clave por pestana).
/// </summary>
public partial class Firmas
{
    private const string TabPorFirmar = "por-firmar", TabSolicitudes = "solicitudes";

    private string? _jwt, _msg, _msgClass = "alert-info", _query, _colQ = "", _copropiedadNombre;
    private bool _authChecked, _puedeCrear, _showCampos, _modalAbierto;
    private List<FirmaResumenDto>? _items;
    private string _tab = TabSolicitudes;
    private int _pagina = 1, _porPagina = 25;
    private FiltroDinamico? _fd;
    private TablaColMenu? _colMenu;
    private List<TablaOrdenarMenu.Sort> _sorts = new();
    private List<string> _grupos = new();
    private DotNetObjectReference<Firmas>? _self;

    private FirmasCliente Api => new(HttpFactory, Js, Nav, _jwt);

    // ===== Datos por pestana =====
    private static bool Activa(EstadoSolicitudFirma e) => e is EstadoSolicitudFirma.Pendiente or EstadoSolicitudFirma.EnProceso;

    /// <summary>Lo que el usuario aun debe firmar (le toque ya o espere a otro firmante).</summary>
    private List<FirmaResumenDto> MisSobres => (_items ?? new())
        .Where(f => f.SoyFirmante && Activa(f.Estado) && f.MiEstado is not (EstadoFirmante.Firmado or EstadoFirmante.Rechazado))
        .ToList();

    private int CuentaPorFirmar => MisSobres.Count(f => f.MeToca);
    private List<FirmaResumenDto> Fuente => _tab == TabPorFirmar ? MisSobres : (_items ?? new());
    private int Kpi(EstadoSolicitudFirma e) => _items?.Count(f => f.Estado == e) ?? 0;

    // ===== Catalogo de columnas =====
    private sealed record ColDef(string Key, string Label, bool Hideable);
    private static readonly ColDef[] CatPorFirmar =
    {
        new("titulo", "Documento", false),
        new("tipo", "Tipo", true),
        new("creadoPor", "Qui\u00e9n lo pide", true),
        new("vence", "Vence", true),
        new("relacionado", "Relacionado con", true),
        new("accion", "Acci\u00f3n", false),
    };
    private static readonly ColDef[] CatSolicitudes =
    {
        new("titulo", "Documento", false),
        new("tipo", "Tipo", true),
        new("estado", "Estado", true),
        new("firmas", "Firmas", true),
        new("modalidad", "Orden", true),
        new("metodo", "M\u00e9todo", true),
        new("creadoPor", "Creado por", true),
        new("vence", "Vence", true),
        new("relacionado", "Relacionado con", true),
    };
    private ColDef[] Catalogo => _tab == TabPorFirmar ? CatPorFirmar : CatSolicitudes;
    private string EntCfg => _tab == TabPorFirmar ? "firma_porfirmar" : "firma";
    private string VistaKey => "propia_firmas_filas_" + _tab;

    private List<string> _colOrder = CatSolicitudes.Select(c => c.Key).ToList();
    private readonly HashSet<string> _colHidden = new();
    private readonly Dictionary<string, int> _colW = new(StringComparer.Ordinal);
    private IEnumerable<string> ColsVisibles => _colOrder.Where(k => !_colHidden.Contains(k) && Catalogo.Any(c => c.Key == k));
    private string ColLabel(string k) => Catalogo.FirstOrDefault(c => c.Key == k)?.Label ?? k;

    private List<FiltroDinamico.CampoDef> CamposFiltro
    {
        get
        {
            var l = new List<FiltroDinamico.CampoDef>
            {
                new() { Key = "titulo", Label = "Documento", Kind = "texto" },
                new() { Key = "tipo", Label = "Tipo", Kind = "sel", Opciones = FirmasCatalogo.TiposDocumento.Select(t => (t, t)).ToList() },
                new() { Key = "creadoPor", Label = _tab == TabPorFirmar ? "Qui\u00e9n lo pide" : "Creado por", Kind = "texto" },
                new() { Key = "vence", Label = "Vence", Kind = "fecha" },
                new() { Key = "relacionado", Label = "Relacionado con", Kind = "texto" },
            };
            if (_tab == TabSolicitudes)
            {
                l.Add(new() { Key = "estado", Label = "Estado", Kind = "sel", Opciones = Enum.GetValues<EstadoSolicitudFirma>().Select(e => (e.ToString(), FirmasCatalogo.EstadoLabel(e))).ToList() });
                l.Add(new() { Key = "modalidad", Label = "Orden", Kind = "sel", Opciones = Enum.GetValues<ModalidadFirma>().Select(e => (e.ToString(), FirmasCatalogo.ModalidadLabel(e))).ToList() });
                l.Add(new() { Key = "metodo", Label = "M\u00e9todo", Kind = "sel", Opciones = new[] { MetodoFirma.Simple, MetodoFirma.Otp }.Select(e => (e.ToString(), FirmasCatalogo.MetodoLabel(e))).ToList() });
                l.Add(new() { Key = "firmantes", Label = "Firmante", Kind = "texto" });
            }
            return l;
        }
    }

    private static string? ValorCrudo(FirmaResumenDto f, string key) => key switch
    {
        "titulo" => $"{f.Titulo} {f.Codigo}",
        "tipo" => f.TipoDocumento,
        "creadoPor" => f.CreadoPorNombre,
        "vence" => f.VenceAt?.ToOffset(TimeSpan.FromHours(-5)).ToString("yyyy-MM-dd"),
        "relacionado" => f.RelacionadoEtiqueta,
        "estado" => f.Estado.ToString(),
        "modalidad" => f.Modalidad.ToString(),
        "metodo" => f.Metodo.ToString(),
        "firmantes" => f.Firmantes,
        _ => null,
    };

    private List<FirmaResumenDto> Filtrados
    {
        get
        {
            var q = (_query ?? "").Trim();
            var src = Fuente.Where(f => q.Length == 0
                || f.Titulo.Contains(q, StringComparison.OrdinalIgnoreCase)
                || f.Codigo.Contains(q, StringComparison.OrdinalIgnoreCase)
                || f.TipoDocumento.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (f.CreadoPorNombre ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                || (f.RelacionadoEtiqueta ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
                || (_tab == TabSolicitudes && (f.Firmantes ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)));
            if (_fd is not null) src = src.Where(f => _fd.Pasa(key => ValorCrudo(f, key)));
            return Ordenar(src).ToList();
        }
    }
    private IEnumerable<FirmaResumenDto> Pagina => Filtrados.Skip((_pagina - 1) * _porPagina).Take(_porPagina);

    private IEnumerable<FirmaResumenDto> Ordenar(IEnumerable<FirmaResumenDto> src)
    {
        if (_sorts.Count == 0) return src;
        IOrderedEnumerable<FirmaResumenDto>? o = null;
        foreach (var srt in _sorts)
        {
            Func<FirmaResumenDto, IComparable> sel = f => ValorOrden(f, srt.Key);
            o = o is null ? (srt.Dir >= 0 ? src.OrderBy(sel) : src.OrderByDescending(sel))
                          : (srt.Dir >= 0 ? o.ThenBy(sel) : o.ThenByDescending(sel));
        }
        return o!;
    }
    private IComparable ValorOrden(FirmaResumenDto f, string k) => k switch
    {
        "vence" => f.VenceAt ?? DateTimeOffset.MaxValue,
        "firmas" => f.Total == 0 ? 0d : (double)f.Firmados / f.Total,
        "estado" => (int)f.Estado,
        "accion" => f.MeToca ? 0 : 1,
        _ => TextoCelda(f, k),
    };

    private List<TablaOrdenarMenu.Col> ColsOrdenables() => ColsVisibles.Select(k => new TablaOrdenarMenu.Col(k, ColLabel(k))).ToList();
    private void OrdenarPorClic(string k)
    {
        var dir = _sorts.Count == 1 && _sorts[0].Key == k ? -_sorts[0].Dir : 1;
        _sorts = new() { new TablaOrdenarMenu.Sort { Key = k, Dir = dir } };
        _pagina = 1;
        GuardarVista();
    }
    private RenderFragment SortInd(string k) => b =>
    {
        var srt = _sorts.FirstOrDefault(x => x.Key == k);
        if (srt is null) return;
        b.OpenElement(0, "span");
        b.AddAttribute(1, "class", "tbl-th-arrow");
        b.AddMarkupContent(2, srt.Dir >= 0 ? "&#9650;" : "&#9660;");
        b.CloseElement();
    };

    private List<TablaAgruparMenu.Col> ColsAgrupables() => ColsVisibles.Where(k => k is not ("titulo" or "accion")).Select(k => new TablaAgruparMenu.Col(k, ColLabel(k))).ToList();
    private List<string> Niveles => _grupos.Where(k => ColsVisibles.Contains(k)).ToList();
    private Task OnGruposChanged()
    {
        _pagina = 1;
        GuardarVista();
        StateHasChanged();
        return Task.CompletedTask;
    }
    private IReadOnlyList<NodoGrupo<FirmaResumenDto>> ArbolGrupos(List<string> niveles)
        => TablaAgrupador.Agrupar(Filtrados, niveles, ValorGrupoDe, "(Sin dato)");
    private IEnumerable<ValorGrupo> ValorGrupoDe(FirmaResumenDto f, string k)
    {
        if (k == "estado") { yield return new ValorGrupo(f.Estado.ToString(), FirmasCatalogo.EstadoLabel(f.Estado), Orden: (int)f.Estado); yield break; }
        if (k == "vence" && f.VenceAt is { } v)
        {
            var d = DateOnly.FromDateTime(v.ToOffset(TimeSpan.FromHours(-5)).DateTime);
            yield return new ValorGrupo(d.ToString("yyyy-MM-dd"), d.ToString("dd/MM/yyyy"), Orden: d.DayNumber);
            yield break;
        }
        var t = TextoCelda(f, k);
        yield return string.IsNullOrWhiteSpace(t) || t == "\u2014" ? new ValorGrupo("", "(Sin dato)") : new ValorGrupo(t, t);
    }

    /// <summary>Texto visible de una celda (ordenar, agrupar y descargar usan el mismo texto que se ve).</summary>
    private string TextoCelda(FirmaResumenDto f, string k) => k switch
    {
        "titulo" => f.Titulo,
        "tipo" => f.TipoDocumento,
        "creadoPor" => f.CreadoPorNombre ?? "",
        "vence" => _tab == TabPorFirmar ? FirmasUi.Vence(f.VenceAt).Texto : FirmasUi.Fecha(f.VenceAt),
        "relacionado" => FirmasUi.Relacionado(f.RelacionadoModulo, f.RelacionadoEtiqueta),
        "estado" => FirmasCatalogo.EstadoLabel(f.Estado),
        "firmas" => $"{f.Firmados}/{f.Total}",
        "modalidad" => FirmasCatalogo.ModalidadLabel(f.Modalidad),
        "metodo" => FirmasCatalogo.MetodoLabel(f.Metodo),
        "accion" => f.MeToca ? "Firmar" : $"Espera tu turno \u00b7 ahora firma {f.EsperaA}",
        _ => "",
    };

    private RenderFragment ChevCol(string clave) => b =>
    {
        b.OpenElement(0, "button");
        b.AddAttribute(1, "type", "button");
        b.AddAttribute(2, "class", "tbl-th-edit");
        b.AddAttribute(3, "title", "Opciones de columna");
        b.AddEventStopPropagationAttribute(4, "onmousedown", true);
        b.AddEventStopPropagationAttribute(5, "onclick", true);
        b.AddAttribute(6, "onclick", EventCallback.Factory.Create<MouseEventArgs>(this, e => _colMenu?.Abrir(new TablaColMenu.Ctx(clave, ColLabel(clave), false), e.ClientX, e.ClientY)));
        b.AddMarkupContent(7, "<svg width=\"11\" height=\"11\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\"><path d=\"M6 9l6 6 6-6\" /></svg>");
        b.CloseElement();
    };

    private async Task OnColAccion((TablaColMenu.Accion Accion, TablaColMenu.Ctx Col) a)
    {
        var (accion, col) = a;
        switch (accion)
        {
            case TablaColMenu.Accion.OrdenarAsc: _sorts = new() { new TablaOrdenarMenu.Sort { Key = col.Key, Dir = 1 } }; _pagina = 1; GuardarVista(); break;
            case TablaColMenu.Accion.OrdenarDesc: _sorts = new() { new TablaOrdenarMenu.Sort { Key = col.Key, Dir = -1 } }; _pagina = 1; GuardarVista(); break;
            case TablaColMenu.Accion.Filtrar:
                if (_fd is not null && CamposFiltro.Any(c => c.Key == col.Key)) await _fd.AgregarReglaCampo(col.Key);
                else Aviso("Filtrar por este campo a\u00fan no est\u00e1 disponible; usa el bot\u00f3n Filtros.", false);
                break;
            case TablaColMenu.Accion.Agrupar:
                if (col.Key is "titulo" or "accion") Aviso("Esta columna no se puede agrupar.", false);
                else { _grupos = new() { col.Key }; await OnGruposChanged(); }
                break;
            case TablaColMenu.Accion.Ocultar:
                if (Catalogo.FirstOrDefault(c => c.Key == col.Key)?.Hideable != true) Aviso("Esta columna es fija y no se puede ocultar.", false);
                else await SetColVisible(col.Key, false);
                break;
            default: Aviso("Las solicitudes de firma no tienen campos propios: esta opci\u00f3n no aplica aqu\u00ed.", false); break;
        }
        StateHasChanged();
    }

    private ExportVista VistaExport()
    {
        var cols = ColsVisibles.ToList();
        var columnas = cols.Select(k => new ExportColumna(ColLabel(k))).ToList();
        ExportFila Fila(FirmaResumenDto f, IReadOnlyList<string>? ruta)
            => new(cols.Select(k => { var t = k == "titulo" ? $"{f.Titulo} ({f.Codigo})" : TextoCelda(f, k); return (object?)(string.IsNullOrWhiteSpace(t) || t == "\u2014" ? null : t); }).ToList(), Ruta: ruta);
        var filas = new List<ExportFila>();
        var niveles = Niveles;
        if (niveles.Count == 0) filas.AddRange(Filtrados.Select(f => Fila(f, null)));
        else
        {
            void Recorrer(IReadOnlyList<NodoGrupo<FirmaResumenDto>> nodos, List<string> ruta)
            {
                foreach (var n in nodos)
                {
                    filas.Add(ExportFila.DeGrupo(n.Titulo, n.Nivel, n.Conteo));
                    var r = new List<string>(ruta) { n.Titulo };
                    if (n.EsHoja) filas.AddRange(n.Filas.Select(f => Fila(f, r)));
                    else Recorrer(n.Subgrupos, r);
                }
            }
            Recorrer(ArbolGrupos(niveles), new());
        }
        var criterios = new List<string> { "Pesta\u00f1a: " + (_tab == TabPorFirmar ? "Por firmar" : "Solicitudes") };
        if (!string.IsNullOrWhiteSpace(_query)) criterios.Add($"B\u00fasqueda: \"{_query.Trim()}\"");
        if (_fd?.Resumen() is { Length: > 0 } fr) criterios.Add("Filtros: " + fr);
        if (_sorts.Count > 0) criterios.Add("Orden: " + string.Join(", ", _sorts.Select(x => $"{ColLabel(x.Key)} {(x.Dir >= 0 ? "ascendente" : "descendente")}")));
        if (niveles.Count > 0) criterios.Add("Agrupado por: " + string.Join(" > ", niveles.Select(ColLabel)));
        criterios.Add($"{Filtrados.Count} solicitudes");
        return new ExportVista("Firmas de documentos", _copropiedadNombre, columnas, filas, criterios, niveles.Select(ColLabel).ToList());
    }

    // ===== Columnas por copropiedad (unidades-config) =====
    private Dictionary<string, UnidadCampoConfigDto> _cfg = new(StringComparer.Ordinal);
    private UnidadCampoConfigDto? CfgDe(string k) => _cfg.TryGetValue(k, out var c) ? c : null;
    private GuardarUnidadCampoConfigRequest FilaConfig(string clave)
    {
        var c = CfgDe(clave);
        return new GuardarUnidadCampoConfigRequest(clave, c?.Alias, c?.Opciones, c?.Tipo, c?.Formato, Oculto: c?.Oculto ?? _colHidden.Contains(clave), Orden: c?.Orden, Entidad: EntCfg, Descripcion: c?.Descripcion);
    }
    private async Task GuardarCfg(GuardarUnidadCampoConfigRequest req)
    {
        var (ok, _, err) = await Api.PutAsync<System.Text.Json.JsonElement>("/api/mi-copropiedad/unidades-config", req);
        if (!ok) Aviso(err ?? "No se pudo guardar la configuraci\u00f3n de columnas.", false);
    }
    private async Task MoverCol(int idx, int delta)
    {
        var j = idx + delta;
        if (j < 0 || j >= _colOrder.Count) return;
        (_colOrder[idx], _colOrder[j]) = (_colOrder[j], _colOrder[idx]);
        await GuardarOrdenAsync(_colOrder);
    }
    private async Task SetColVisible(string key, bool visible)
    {
        if (Catalogo.FirstOrDefault(c => c.Key == key)?.Hideable != true) return;
        if (visible) _colHidden.Remove(key); else _colHidden.Add(key);
        await GuardarCfg(FilaConfig(key) with { Oculto = !visible });
        await CargarConfigAsync();
    }
    private async Task MostrarTodo()
    { foreach (var c in Catalogo.Where(c => c.Hideable)) await GuardarCfg(FilaConfig(c.Key) with { Oculto = false }); await CargarConfigAsync(); }
    private async Task OcultarTodo()
    { foreach (var c in Catalogo.Where(c => c.Hideable)) await GuardarCfg(FilaConfig(c.Key) with { Oculto = true }); await CargarConfigAsync(); }
    private async Task RestablecerCol()
    {
        foreach (var c in Catalogo) await GuardarCfg(FilaConfig(c.Key) with { Oculto = false, Orden = null, Formato = ConAncho(CfgDe(c.Key)?.Formato, null) });
        await CargarConfigAsync();
    }
    private async Task GuardarOrdenAsync(List<string> orden)
    {
        for (int i = 0; i < orden.Count; i++) await GuardarCfg(FilaConfig(orden[i]) with { Orden = i });
        await CargarConfigAsync();
    }
    private async Task CargarConfigAsync()
    {
        var (ok, lista, _) = await Api.GetAsync<List<UnidadCampoConfigDto>>($"/api/mi-copropiedad/unidades-config?entidad={EntCfg}");
        _cfg = (ok ? lista ?? new() : new()).ToDictionary(c => c.CampoClave, StringComparer.Ordinal);
        _colOrder = Catalogo.Select((c, i) => (c.Key, ord: CfgDe(c.Key)?.Orden ?? (1000 + i))).OrderBy(x => x.ord).Select(x => x.Key).ToList();
        _colHidden.Clear();
        foreach (var c in Catalogo.Where(c => c.Hideable)) if (CfgDe(c.Key)?.Oculto == true) _colHidden.Add(c.Key);
        _colW.Clear();
        foreach (var kv in _cfg) { var w = AnchoDeFormato(kv.Value.Formato); if (w is > 0) _colW[kv.Key] = w.Value; }
    }
    private static int? AnchoDeFormato(string? json)
    { try { var o = System.Text.Json.Nodes.JsonNode.Parse(json ?? "") as System.Text.Json.Nodes.JsonObject; return o?["w"]?.GetValue<int>(); } catch { return null; } }
    private static string? ConAncho(string? json, int? w)
    {
        System.Text.Json.Nodes.JsonObject o;
        try { o = string.IsNullOrWhiteSpace(json) ? new() : (System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject ?? new()); }
        catch { o = new(); }
        if (w is null) o.Remove("w"); else o["w"] = w.Value;
        return o.Count == 0 ? null : o.ToJsonString();
    }
    private string ColStyle(string k) => $"width:{(_colW.TryGetValue(k, out var w) ? w : AnchoDefault(k))}px";
    private static int AnchoDefault(string k) => k switch
    {
        "titulo" => 320,
        "tipo" => 160,
        "creadoPor" => 190,
        "vence" => 120,
        "relacionado" => 210,
        "accion" => 210,
        "estado" => 160,
        "firmas" => 140,
        "modalidad" => 120,
        "metodo" => 170,
        _ => 140,
    };

    // ===== Reordenar (drag) + redimensionar columnas =====
    private async Task IniciarReorder(MouseEventArgs e, string k)
    { _self ??= DotNetObjectReference.Create(this); try { await Js.InvokeVoidAsync("propiaTablaColReorder.start", _self, k, e.ClientX, e.ClientY); } catch { } }
    [JSInvokable]
    public async Task OnColReorder(string src, string dest)
    {
        if (src == dest) return;
        var keys = ColsVisibles.ToList();
        var from = keys.IndexOf(src); var to = keys.IndexOf(dest);
        if (from < 0 || to < 0) return;
        keys.RemoveAt(from); keys.Insert(to, src);
        await GuardarOrdenAsync(keys.Concat(_colOrder.Where(k => !keys.Contains(k))).ToList());
        StateHasChanged();
    }
    private async Task IniciarResize(MouseEventArgs e, string k)
    { _self ??= DotNetObjectReference.Create(this); try { await Js.InvokeVoidAsync("propiaTablaResize.start", _self, k, e.ClientX); } catch { } }
    [JSInvokable]
    public async Task OnColResize(string clave, int width)
    {
        int? w = width <= 0 ? null : Math.Max(70, width);
        if (w is null) _colW.Remove(clave); else _colW[clave] = w.Value;
        await GuardarCfg(FilaConfig(clave) with { Formato = ConAncho(CfgDe(clave)?.Formato, w) });
        await CargarConfigAsync();
        StateHasChanged();
    }
    public void Dispose() { _self?.Dispose(); }

    // ===== Vista por navegador (agrupacion y orden de filas, por pestana) =====
    private sealed record VistaGuardada(List<string>? Grupos, List<TablaOrdenarMenu.Sort>? Sorts);
    private void GuardarVista()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new VistaGuardada(_grupos, _sorts));
        _ = GuardarLocalAsync(VistaKey, json);
    }
    private async Task GuardarLocalAsync(string key, string json)
    { try { await Js.InvokeVoidAsync("localStorage.setItem", key, json); } catch { } }
    private async Task CargarVistaAsync()
    {
        // Por defecto: en Por firmar, lo que me toca primero; en Solicitudes, el orden del API (recientes primero).
        _grupos = new();
        _sorts = _tab == TabPorFirmar ? new() { new TablaOrdenarMenu.Sort { Key = "accion", Dir = 1 } } : new();
        try
        {
            var json = await Js.InvokeAsync<string?>("localStorage.getItem", VistaKey);
            if (string.IsNullOrWhiteSpace(json)) return;
            var v = System.Text.Json.JsonSerializer.Deserialize<VistaGuardada>(json);
            if (v is null) return;
            if (v.Grupos is not null) _grupos = v.Grupos.Where(k => Catalogo.Any(c => c.Key == k)).ToList();
            if (v.Sorts is not null) _sorts = v.Sorts.Where(s => Catalogo.Any(c => c.Key == s.Key)).ToList();
        }
        catch { }
    }

    // ===== Ciclo de vida =====
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        try { _jwt = await Js.InvokeAsync<string?>("sessionStorage.getItem", "propia_jwt"); } catch { }
        _authChecked = true;
        if (!string.IsNullOrWhiteSpace(_jwt))
        {
            try { _copropiedadNombre = await Js.InvokeAsync<string?>("localStorage.getItem", "propia_copropiedad_nombre"); } catch { }
            _puedeCrear = await Permisos.PuedeAsync(ModuloCodigo.Firmas, AccionPermiso.Crear);
            await CargarAsync();
            var q = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(Nav.Uri).Query);
            var tab = q.TryGetValue("tab", out var t) ? t.ToString() : null;
            _tab = tab is TabPorFirmar or TabSolicitudes ? tab : (CuentaPorFirmar > 0 ? TabPorFirmar : TabSolicitudes);
            await CargarVistaAsync();
            await CargarConfigAsync();
            StateHasChanged();
            if (q.TryGetValue("firmar", out var fv) && Guid.TryParse(fv, out var fid)) await AbrirFirmaAsync(fid, desdeRuta: true);
            else if (q.TryGetValue("id", out var iv) && Guid.TryParse(iv, out var iid)) await AbrirFichaAsync(iid, desdeRuta: true);
        }
        StateHasChanged();
    }

    private async Task CargarAsync()
    {
        var (ok, lista, err) = await Api.GetAsync<List<FirmaResumenDto>>("/api/firmas");
        if (!ok) { Aviso(err ?? "No se pudieron cargar las solicitudes de firma.", false); _items ??= new(); return; }
        _items = lista ?? new();
    }

    private async Task CambiarTabAsync(string tab)
    {
        if (_tab == tab) return;
        _tab = tab;
        _pagina = 1;
        _showCampos = false;
        await CargarVistaAsync();
        await CargarConfigAsync();
    }

    // Los avisos de exito se borran solos a los 6 s; los de error quedan hasta la siguiente accion.
    private int _avisoN;
    private void Aviso(string m, bool ok)
    {
        _msg = m; _msgClass = ok ? "alert-success" : "alert-danger";
        var n = ++_avisoN;
        if (ok) _ = BorrarAvisoLuegoAsync(n);
    }
    private async Task BorrarAvisoLuegoAsync(int n)
    {
        await Task.Delay(6000);
        if (n != _avisoN) return;
        _msg = null;
        try { await InvokeAsync(StateHasChanged); } catch (ObjectDisposedException) { }
    }

    // ===== Modales =====
    private async Task AbrirFichaAsync(Guid id, string? tab = null, bool desdeRuta = false)
    {
        if (_modalAbierto) return;
        _modalAbierto = true;
        try
        {
            var lista = Filtrados.Select(f => f.Id).ToList();
            if (!lista.Contains(id)) lista = (_items ?? new()).Select(f => f.Id).ToList();
            var p = new ModalParameters().Set("Jwt", _jwt).Set("SolicitudId", id).Set("Lista", lista).Set("Tab", tab);
            var opts = new ModalOptions { Width = "1056px", Height = "86vh", CssClass = "is-fixedh frm-modal" };
            var cambio = await Modals.OpenAsync<FirmaFichaModal, bool>(p, opts);
            if (cambio) await CargarAsync();
        }
        finally
        {
            _modalAbierto = false;
            if (desdeRuta) Nav.NavigateTo("/firmas", replace: true);
            StateHasChanged();
        }
    }

    private async Task AbrirFirmaAsync(Guid id, bool desdeRuta = false)
    {
        if (_modalAbierto) return;
        _modalAbierto = true;
        try
        {
            var p = new ModalParameters().Set("Jwt", _jwt).Set("SolicitudId", id);
            var opts = new ModalOptions { Width = "1056px", Height = "86vh", CssClass = "is-fixedh frm-modal" };
            var res = await Modals.OpenAsync<FirmarDocumentoModal, string>(p, opts);
            if (res is not null) await CargarAsync();
            if (res == "firmado")
            {
                var f = _items?.FirstOrDefault(x => x.Id == id);
                Aviso(f?.Estado == EstadoSolicitudFirma.Firmada ? "Firmaste. El documento qued\u00f3 completamente firmado y sellado." : "Firmaste el documento.", true);
            }
            else if (res == "rechazado") Aviso("Rechazaste la firma del documento.", true);
        }
        finally
        {
            _modalAbierto = false;
            if (desdeRuta) Nav.NavigateTo("/firmas", replace: true);
            StateHasChanged();
        }
    }

    private async Task AbrirNuevaAsync()
    {
        if (_modalAbierto) return;
        _modalAbierto = true;
        Guid? id;
        try
        {
            var p = new ModalParameters().Set("Jwt", _jwt);
            id = await Modals.OpenAsync<FirmaNuevaModal, Guid?>(p, new ModalOptions { Width = "640px" });
        }
        finally { _modalAbierto = false; }
        if (id is not Guid nuevo) return;
        await CargarAsync();
        Aviso("Solicitud creada y enviada a firmar.", true);
        StateHasChanged();
        await AbrirFichaAsync(nuevo);
    }

    private async Task AbrirConfigAsync()
    {
        if (_modalAbierto) return;
        _modalAbierto = true;
        try
        {
            var ok = await Modals.OpenAsync<FirmaConfigModal, bool>(new ModalParameters().Set("Jwt", _jwt), new ModalOptions { Width = "560px" });
            if (ok) Aviso("Configuraci\u00f3n de firmas guardada.", true);
        }
        finally { _modalAbierto = false; StateHasChanged(); }
    }
}
