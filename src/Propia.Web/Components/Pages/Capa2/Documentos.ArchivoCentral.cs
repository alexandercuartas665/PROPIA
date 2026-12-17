using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Propia.Application.Documentos;
using Propia.Domain.Enums;
using Propia.Web.Components.Shared;
using Propia.Web.Components.Shared.Folders;

namespace Propia.Web.Components.Pages.Capa2;

/// <summary>
/// Vista "Archivo central" (Alex 2026-11-30): indice de TODOS los archivos de la copropiedad en la vista tabla
/// CANONICA (Filtros / Buscar / Ordenar / Agrupar / Columnas / Descargar, render completo con scroll y encabezado
/// fijo). Fuente: los documentos con archivo de todos los folders/expedientes que el usuario puede ver
/// (/api/folders/archivo-central, ya podado por permisos de carpeta) + los del archivo central anterior
/// (/api/documentos), que se conservan de solo lectura con su ficha de siempre. Solo lectura: se sube dentro de un folder.
/// </summary>
public partial class Documentos
{
    private const string GruposAcKey = "propia_archivo_central_grupos", ColsAcKey = "propia_archivo_central_cols";

    /// <summary>Fila unificada. Fuente "folder" (FolderDocumento) o "anterior" (tabla documentos vieja).</summary>
    private sealed record FilaAc(
        Guid Id, bool EsFolder, Guid? FolderId, string Nombre, string? Archivo, string Tipo, long Tamano, int Versiones,
        bool Archivado, string Ruta, string? Expediente, string? Radicado, string Modulo, string? SubidoPor, DateTimeOffset Fecha);

    private List<FilaAc>? _ac;
    private bool _acCargando;

    private async Task CargarArchivoCentralAsync()
    {
        _acCargando = true;
        try
        {
            var http = Auth();
            var res = new List<FilaAc>();
            var folders = await http.GetFromJsonAsync<List<ArchivoCentralFilaDto>>("/api/folders/archivo-central") ?? new();
            res.AddRange(folders.Select(d => new FilaAc(d.Id, true, d.FolderId, d.Nombre, d.ArchivoNombre, FolderUi.TipoNombre(d.ArchivoNombre),
                d.ArchivoTamano, d.NumeroVersiones, d.Archivado, d.Ruta, d.Expediente, d.Radicado, d.Modulo ?? "Documentos", d.CreadoPorNombre ?? d.SubidoPorNombre, d.Fecha)));
            // Archivo central anterior (tabla documentos): se lee por paginas de 100 hasta el total.
            for (var page = 1; page <= 50; page++)
            {
                var pg = await http.GetFromJsonAsync<DocumentosPageDto>($"/api/documentos?page={page}&pageSize=100");
                if (pg is null) break;
                res.AddRange(pg.Items.Select(d => new FilaAc(d.Id, false, null, d.Titulo, d.NombreArchivoOriginal, FolderUi.TipoNombre(d.NombreArchivoOriginal),
                    d.TamanoBytes, d.NumeroVersiones, d.Estado == EstadoDocumento.Archivado, "Archivo central anterior / " + d.CategoriaNombre,
                    null, null, "Archivo central anterior", null, d.UpdatedAt ?? d.CreadoAt)));
                if (page * pg.PageSize >= pg.Total || pg.Items.Count == 0) break;
            }
            _ac = res.OrderByDescending(f => f.Fecha).ToList();
            await CargarFirmasAcAsync(http);
        }
        catch (Exception ex) { _ac ??= new(); Toast(ex.Message, true); }
        finally { _acCargando = false; }
    }

    // Firmas (Ola 3): estado de firma de los documentos de folders (badge en la columna DOCUMENTO).
    private Dictionary<Guid, Propia.Application.Firmas.FirmaDocumentoEstadoDto> _acFirmas = new();
    private async Task CargarFirmasAcAsync(HttpClient http)
    {
        try
        {
            var ids = (_ac ?? new()).Where(f => f.EsFolder).Select(f => f.Id).Distinct().ToList();
            if (ids.Count == 0) { _acFirmas = new(); return; }
            var r = await http.PostAsJsonAsync("/api/firmas/estado-documentos", ids);
            if (!r.IsSuccessStatusCode) return;
            var lista = await r.Content.ReadFromJsonAsync<List<Propia.Application.Firmas.FirmaDocumentoEstadoDto>>() ?? new();
            _acFirmas = lista.ToDictionary(x => x.DocumentoId);
        }
        catch { }
    }

    // ===== Columnas. DOCUMENTO es la fija. =====
    private static readonly (string Key, string Label, string Ancho)[] AcColsDef =
    {
        ("nombre", "DOCUMENTO", "300px"), ("tipo", "TIPO", "110px"), ("ruta", "CARPETA", "320px"),
        ("expediente", "EXPEDIENTE", "220px"), ("radicado", "RADICADO", "150px"), ("modulo", "M\u00d3DULO", "150px"),
        ("estado", "ESTADO", "120px"), ("versiones", "VERSIONES", "110px"), ("tamano", "TAMA\u00d1O", "110px"),
        ("subido", "CREADO POR", "200px"), ("fecha", "\u00daLTIMA MODIFICACI\u00d3N", "180px"),
    };
    private static readonly HashSet<string> AcNumericas = new() { "versiones", "tamano" };
    private static List<ColPref> AcColsIniciales() => AcColsDef.Select(c => new ColPref { Key = c.Key }).ToList();
    private List<ColPref> _acCols = AcColsIniciales();
    private static string AcLabel(string k) => AcColsDef.FirstOrDefault(c => c.Key == k).Label ?? k;
    private List<(string Key, string Label)> AcColsVis => _acCols.Where(c => c.Visible).Select(c => (c.Key, AcLabel(c.Key))).ToList();
    private int AcColSpan => AcColsVis.Count + 2;
    private string AcAncho(string k) => _acCols.FirstOrDefault(c => c.Key == k)?.W is { } w ? $"{w}px" : AcColsDef.FirstOrDefault(c => c.Key == k).Ancho ?? "160px";

    private bool _acShowColMenu;
    private string _acColQ = "";
    private async Task AcMoverCol(string k, int dir)
    {
        var i = _acCols.FindIndex(c => c.Key == k); var j = i + dir;
        if (i <= 0 || j <= 0 || j >= _acCols.Count) return;
        (_acCols[i], _acCols[j]) = (_acCols[j], _acCols[i]);
        await AcGuardarColsAsync();
    }
    private async Task AcToggleVisible(string k)
    {
        var c = _acCols.FirstOrDefault(x => x.Key == k);
        if (c is null || _acCols.IndexOf(c) == 0) return;
        c.Visible = !c.Visible;
        await AcGuardarColsAsync();
    }
    private async Task AcOcultarTodas() { for (var i = 0; i < _acCols.Count; i++) _acCols[i].Visible = i == 0; await AcGuardarColsAsync(); }
    private async Task AcMostrarTodas() { foreach (var c in _acCols) c.Visible = true; await AcGuardarColsAsync(); }
    private async Task AcRestablecer() { _acCols = AcColsIniciales(); await AcGuardarColsAsync(); }
    private Task AcGuardarColsAsync() => GuardarLocalAsync(ColsAcKey, System.Text.Json.JsonSerializer.Serialize(_acCols));

    // Arrastre de columnas y ancho: el JS llama OnColReorder/OnColResize del componente; se enruta por la vista activa.
    private bool EnArchivo => _view == "archivo";
    private async Task AcReorder(string src, string dest)
    {
        var from = _acCols.FindIndex(c => c.Key == src); var to = _acCols.FindIndex(c => c.Key == dest);
        if (from <= 0 || to <= 0) return;
        var c = _acCols[from]; _acCols.RemoveAt(from); _acCols.Insert(to, c);
        StateHasChanged();
        await AcGuardarColsAsync();
    }
    private async Task AcResize(string clave, int width)
    {
        var c = _acCols.FirstOrDefault(x => x.Key == clave); if (c is null) return;
        c.W = width <= 0 ? null : Math.Max(70, width);
        StateHasChanged();
        await AcGuardarColsAsync();
    }

    // ===== Valores por columna =====
    private static string AcEstado(FilaAc f) => f.Archivado ? "Archivado" : "Activo";
    private static string? AcValor(FilaAc f, string k) => k switch
    {
        "nombre" => f.Nombre,
        "tipo" => f.Tipo,
        "ruta" => f.Ruta,
        "expediente" => f.Expediente,
        "radicado" => f.Radicado,
        "modulo" => f.Modulo,
        "estado" => AcEstado(f),
        "versiones" => f.Versiones.ToString(Inv),
        "tamano" => f.Tamano.ToString(Inv),
        "subido" => f.SubidoPor,
        "fecha" => f.Fecha.LocalDateTime.ToString("yyyy-MM-dd", Inv),
        _ => ""
    };
    private static string AcTexto(FilaAc f, string k) => k switch
    {
        "tamano" => FolderUi.FormatBytes(f.Tamano),
        "versiones" => "v" + f.Versiones.ToString(Inv),
        "fecha" => f.Fecha.LocalDateTime.ToString("dd MMM yyyy", Es),
        _ => AcValor(f, k) is { Length: > 0 } s ? s : "-"
    };

    // ===== Buscar + Filtros =====
    private string _acQ = "";
    private FiltroDinamico? _acFd;
    private List<FiltroDinamico.CampoDef> AcCamposFiltro()
    {
        List<(string, string)> Opc(Func<FilaAc, string?> sel) => (_ac ?? new()).Select(sel).Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct().OrderBy(v => v).Select(v => (v!, v!)).ToList();
        return new()
        {
            new() { Key = "nombre", Label = "DOCUMENTO", Kind = "texto" },
            new() { Key = "tipo", Label = "TIPO", Kind = "sel", Opciones = Opc(f => f.Tipo) },
            new() { Key = "ruta", Label = "CARPETA", Kind = "texto" },
            new() { Key = "expediente", Label = "EXPEDIENTE", Kind = "texto" },
            new() { Key = "radicado", Label = "RADICADO", Kind = "texto" },
            new() { Key = "modulo", Label = "M\u00d3DULO", Kind = "sel", Opciones = Opc(f => f.Modulo) },
            new() { Key = "estado", Label = "ESTADO", Kind = "sel", Opciones = new() { ("Activo", "Activo"), ("Archivado", "Archivado") } },
            new() { Key = "versiones", Label = "VERSIONES", Kind = "num" },
            new() { Key = "tamano", Label = "TAMA\u00d1O (bytes)", Kind = "num" },
            new() { Key = "subido", Label = "CREADO POR", Kind = "texto" },
            new() { Key = "fecha", Label = "\u00daLTIMA MODIFICACI\u00d3N", Kind = "fecha" },
        };
    }
    // Busca por documento, archivo, carpeta, expediente y radicado.
    private List<FilaAc> AcFiltradas()
    {
        var q = _acQ.Trim();
        bool Hay(string? s) => (s ?? "").Contains(q, StringComparison.OrdinalIgnoreCase);
        return (_ac ?? new()).Where(f =>
            (q.Length == 0 || Hay(f.Nombre) || Hay(f.Archivo) || Hay(f.Ruta) || Hay(f.Expediente) || Hay(f.Radicado))
            && (_acFd?.Pasa(campo => AcValor(f, campo)) ?? true)).ToList();
    }
    private bool AcHayFiltro => _acQ.Trim().Length > 0 || (_acFd?.Hay ?? false);

    // ===== Ordenar (sin orden = mas reciente primero) =====
    private List<TablaOrdenarMenu.Sort> _acSorts = new();
    private List<TablaOrdenarMenu.Col> AcColsOrdenables() => AcColsVis.Select(c => new TablaOrdenarMenu.Col(c.Key, c.Label)).ToList();
    private void AcOrdenarPorClic(string k)
    {
        var dir = _acSorts.Count == 1 && _acSorts[0].Key == k ? -_acSorts[0].Dir : 1;
        _acSorts = new() { new TablaOrdenarMenu.Sort { Key = k, Dir = dir } };
    }
    private static IComparable AcOrden(FilaAc f, string k) => k switch
    {
        "versiones" => f.Versiones,
        "tamano" => f.Tamano,
        "fecha" => f.Fecha,
        _ => AcValor(f, k) ?? ""
    };
    private IEnumerable<FilaAc> AcOrdenadas()
    {
        var src = AcFiltradas();
        if (_acSorts.Count == 0) return src;
        IOrderedEnumerable<FilaAc>? o = null;
        foreach (var s in _acSorts)
        {
            Func<FilaAc, IComparable> sel = f => AcOrden(f, s.Key);
            o = o is null ? (s.Dir >= 0 ? src.OrderBy(sel) : src.OrderByDescending(sel))
                          : (s.Dir >= 0 ? o.ThenBy(sel) : o.ThenByDescending(sel));
        }
        return o!;
    }

    // ===== Agrupar =====
    private List<string> _acGrupos = new();
    private List<TablaAgruparMenu.Col> AcColsAgrupables() => AcColsVis.Select(c => new TablaAgruparMenu.Col(c.Key, c.Label)).ToList();
    private List<string> AcNiveles => _acGrupos.Where(k => AcColsVis.Any(c => c.Key == k)).ToList();
    private async Task OnAcGruposChanged() { await GuardarLocalAsync(GruposAcKey, System.Text.Json.JsonSerializer.Serialize(_acGrupos)); StateHasChanged(); }
    private IReadOnlyList<NodoGrupo<FilaAc>> AcArbolGrupos(List<string> niveles)
        => TablaAgrupador.Agrupar(AcOrdenadas(), niveles, AcValorGrupo, "(vacio)");
    private static IEnumerable<ValorGrupo> AcValorGrupo(FilaAc f, string k)
    {
        if (k == "fecha")
        {
            yield return new ValorGrupo(f.Fecha.LocalDateTime.ToString("yyyy-MM-dd", Inv), AcTexto(f, k), Orden: (int)(f.Fecha.ToUnixTimeSeconds() / 86400));
            yield break;
        }
        if (k == "versiones") { yield return new ValorGrupo(f.Versiones.ToString(Inv), AcTexto(f, k), Orden: f.Versiones); yield break; }
        if (k == "tamano") { yield return new ValorGrupo(f.Tamano.ToString(Inv), AcTexto(f, k), Orden: (int)Math.Min(int.MaxValue, f.Tamano / 1024)); yield break; }
        var v = AcValor(f, k);
        if (!string.IsNullOrWhiteSpace(v)) yield return new ValorGrupo(v!, v!);
    }

    // ===== Descargar la vista (columnas visibles en su orden, todas las filas filtradas) =====
    private ExportVista AcVistaExport()
    {
        var cols = AcColsVis;
        // Solo VERSIONES va como numero; el tamano se exporta legible (31,6 KB), igual que en la tabla.
        var columnas = cols.Select(c => new ExportColumna(c.Label, c.Key == "versiones", c.Key == "versiones" ? "#,##0" : null)).ToList();
        object? Celda(FilaAc f, string k) => k switch
        {
            "versiones" => f.Versiones,
            _ => AcTexto(f, k) is { Length: > 0 } s && s != "-" ? s : null
        };
        ExportFila Fila(FilaAc f, IReadOnlyList<string>? ruta) => new(cols.Select(col => Celda(f, col.Key)).ToList(), Ruta: ruta);
        var filas = new List<ExportFila>();
        var niveles = AcNiveles;
        if (niveles.Count == 0) filas.AddRange(AcOrdenadas().Select(f => Fila(f, null)));
        else
        {
            void Recorrer(IReadOnlyList<NodoGrupo<FilaAc>> nodos, List<string> ruta)
            {
                foreach (var n in nodos)
                {
                    filas.Add(ExportFila.DeGrupo(n.Titulo, n.Nivel, n.Conteo));
                    var r = new List<string>(ruta) { n.Titulo };
                    if (n.EsHoja) filas.AddRange(n.Filas.Select(f => Fila(f, r)));
                    else Recorrer(n.Subgrupos, r);
                }
            }
            Recorrer(AcArbolGrupos(niveles), new());
        }
        var criterios = new List<string>();
        if (!string.IsNullOrWhiteSpace(_acQ)) criterios.Add($"B\u00fasqueda: \"{_acQ.Trim()}\"");
        if (_acFd?.Resumen() is { Length: > 0 } fr) criterios.Add("Filtros: " + fr);
        if (_acSorts.Count > 0) criterios.Add("Orden: " + string.Join(", ", _acSorts.Select(s => $"{AcLabel(s.Key)} {(s.Dir >= 0 ? "ascendente" : "descendente")}")));
        if (niveles.Count > 0) criterios.Add("Agrupado por: " + string.Join(" > ", niveles.Select(AcLabel)));
        criterios.Add($"{AcFiltradas().Count} documentos");
        return new ExportVista("Archivo central", _copropiedadNombre, columnas, filas, criterios, niveles.Select(AcLabel).ToList());
    }

    // ===== Abrir / descargar =====
    private Guid? _explorarDocId;
    private async Task AbrirAc(FilaAc f)
    {
        if (f.EsFolder && f.FolderId is { } fid) { _explorarDocId = f.Id; _explorarId = fid; }
        else await AbrirFicha(f.Id);
    }
    private async Task DescargarAc(FilaAc f)
    {
        if (!f.EsFolder) { await Descargar(f.Id); return; }
        try
        {
            var dto = await Auth().GetFromJsonAsync<DescargaDocumentoDto>($"/api/folders/documentos/{f.Id}/descargar");
            if (dto is not null) await Js.InvokeVoidAsync("propiaUI.downloadBase64", dto.NombreArchivo, dto.TipoMime, dto.ContenidoBase64);
        }
        catch (Exception ex) { Toast(ex.Message, true); }
    }
    private void AbrirCtxAc(MouseEventArgs e, FilaAc f)
    {
        _ctxX = e.ClientX; _ctxY = e.ClientY;
        _ctxItems = new()
        {
            new("Abrir el documento", "fi-rr-expand", OnClick: async () => { await AbrirAc(f); StateHasChanged(); }),
            new("Descargar", "fi-rr-download", OnClick: async () => { await DescargarAc(f); StateHasChanged(); }),
        };
        if (f.EsFolder && f.FolderId is { } fid)
            _ctxItems.Add(new("Abrir la carpeta", "fi-rr-folder-open", OnClick: () => { _explorarDocId = null; _explorarId = fid; StateHasChanged(); return Task.CompletedTask; }));
        _ctxOpen = true;
    }
    private async Task OnExploradorCambio()
    {
        await CargarFoldersAsync();
        if (_ac is not null) await CargarArchivoCentralAsync();
    }

    // ===== Menu de columna (flecha del encabezado) =====
    private TablaColMenu? _acColMenu;
    private async Task OnAcColAccion((TablaColMenu.Accion Accion, TablaColMenu.Ctx Col) a)
    {
        var (accion, col) = a;
        switch (accion)
        {
            case TablaColMenu.Accion.OrdenarAsc: _acSorts = new() { new TablaOrdenarMenu.Sort { Key = col.Key, Dir = 1 } }; break;
            case TablaColMenu.Accion.OrdenarDesc: _acSorts = new() { new TablaOrdenarMenu.Sort { Key = col.Key, Dir = -1 } }; break;
            case TablaColMenu.Accion.Filtrar:
                if (_acFd is not null) await _acFd.AgregarReglaCampo(col.Key);
                break;
            case TablaColMenu.Accion.Agrupar: _acGrupos = new() { col.Key }; await OnAcGruposChanged(); break;
            case TablaColMenu.Accion.Ocultar:
                if (_acCols.FindIndex(c => c.Key == col.Key) == 0) Toast("Esta columna es fija y no se puede ocultar.", false);
                else await AcToggleVisible(col.Key);
                break;
            default: Toast("El archivo central es de solo lectura: los metadatos se editan en el documento, dentro de su carpeta.", false); break;
        }
        StateHasChanged();
    }

    private async Task CargarPreferenciasAcAsync()
    {
        try
        {
            var g = await Js.InvokeAsync<string?>("localStorage.getItem", GruposAcKey);
            if (!string.IsNullOrWhiteSpace(g)) _acGrupos = System.Text.Json.JsonSerializer.Deserialize<List<string>>(g) ?? new();
            var c = await Js.InvokeAsync<string?>("localStorage.getItem", ColsAcKey);
            if (!string.IsNullOrWhiteSpace(c) && System.Text.Json.JsonSerializer.Deserialize<List<ColPref>>(c) is { Count: > 0 } guard)
            {
                var conocidas = guard.Where(x => AcColsDef.Any(d => d.Key == x.Key)).GroupBy(x => x.Key).Select(x => x.First()).ToList();
                conocidas.AddRange(AcColsDef.Where(d => conocidas.All(x => x.Key != d.Key)).Select(d => new ColPref { Key = d.Key }));
                var fija = conocidas.First(x => x.Key == "nombre"); fija.Visible = true;
                conocidas.Remove(fija); conocidas.Insert(0, fija);
                _acCols = conocidas;
            }
        }
        catch { }
    }
}
