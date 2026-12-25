using System.Globalization;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using Propia.Application.ServiciosPublicos;
using Propia.Domain.Enums;
using Propia.Web.Components.Pages.Capa2.Spx;
using Propia.Web.Components.Shared.IaIngesta;
using Propia.Web.Components.Shared.Modals;

namespace Propia.Web.Components.Pages.Capa2;

/// <summary>Un recibo subido: su lectura con IA (IaLectura), lo que se leyo y la validacion del servidor.</summary>
public sealed class ReciboEnCola
{
    public Guid Id { get; } = Guid.NewGuid();
    public string FileName { get; init; } = "";
    public byte[] Bytes { get; init; } = Array.Empty<byte>();
    public string Mime { get; init; } = "application/pdf";
    public string Ext { get; init; } = "PDF";
    public string? Thumb { get; set; }
    public IaLectura Ia { get; } = new();
    public ReciboLeidoRequest? Req { get; set; }
    public EvaluacionReciboDto? Eval { get; set; }
    public TipoServicioPublico? TipoDetectado { get; set; }
    /// <summary>La tarjeta de revision ya mostro su entrada animada (re-renders no la repiten).</summary>
    public bool AnimVista { get; set; }
    public bool Ocupado { get; set; }
    /// <summary>La IA leyo el recibo pero el documento no quedo guardado en el storage (se avisa antes de confirmar).</summary>
    public bool SinDocumento { get; set; }
    /// <summary>Factura combinada: servicio de esta tarjeta ("Aseo · 2 de 3"); null en un recibo de un solo servicio.</summary>
    public string? Parte { get; set; }
    /// <summary>Subido desde "Crear servicios con IA" (Configuracion): si el servicio no existe, un solo clic lo crea y registra el mes.</summary>
    public bool ModoCrear { get; set; }
    /// <summary>Resultado en "Crear servicios con IA" (pestana Configuracion): que se hizo con este recibo.</summary>
    public string? Resultado { get; set; }
    public bool ResultadoOk { get; set; }
}

/// <summary>Pestana Recibos y consumo (replica: renderRecibos()).</summary>
public partial class ServiciosPublicosPagina
{
    private readonly List<ReciboEnCola> _cola = new();
    private bool _procesando, _elegirArchivo, _recWired, _vivo = true;
    private ElementReference _recRef;
    private Guid? _selId;
    private CuentaServicioDetalleDto? _detalle;

    private static readonly string[] PasosRecibo = { "Subiendo el archivo", "Leyendo el recibo", "Encontrando los datos del recibo", "Validando contra tus servicios" };
    private sealed record EjemploDef(string Clave, string Icono, string Label);
    private static readonly EjemploDef[] Ejemplos =
    {
        new("alto", "fi-rr-bolt", "Energía (sobre el tope)"),
        new("ok", "fi-rr-raindrops", "Acueducto (en rango)"),
        new("ajeno", "fi-rr-ban", "Recibo de otra copropiedad"),
    };

    /// <summary>Recibos ya leidos que esperan revision (contador de la pestana y KPI "Por revisar").</summary>
    private int PorRevisar => _cola.Count(q => q.Ia.Estado is IaEstado.Listo or IaEstado.Error);
    private CuentaServicioDto? SelCuenta => _selId is { } id ? _cuentas.FirstOrDefault(c => c.Id == id) : null;

    private async Task IrRecibosAsync(Guid? cuentaId)
    {
        _tab = "recibos";
        if (cuentaId is { } id) _selId = id;
        if (SelCuenta is null)
            _selId = _cuentas.OrderBy(c => c.Alias, StringComparer.Create(Es, true)).FirstOrDefault()?.Id;
        if (_selId is { } s && _detalle?.Cuenta.Id != s) await CargarDetalleAsync(s);
    }

    private async Task SeleccionarAsync(Guid id) { _selId = id; await CargarDetalleAsync(id); }

    private async Task CargarDetalleAsync(Guid id)
    {
        try { _detalle = await Auth().GetFromJsonAsync<CuentaServicioDetalleDto>($"/api/servicios-publicos/cuentas/{id}"); }
        catch { _detalle = null; }
    }

    // Velo para soltar en TODA la pestana y "Cargar recibo con IA" (clic derecho) abre el selector de archivos.
    private async Task DespuesDeRenderRecibosAsync()
    {
        if (_tab != "recibos") { _recWired = false; return; }
        if (!_recWired)
        {
            _recWired = true;
            try { await Js.InvokeVoidAsync("propiaIai.wireDrop", _recRef, "Recibos de servicios públicos (PDF o foto), uno o varios"); } catch { }
        }
        if (_elegirArchivo)
        {
            _elegirArchivo = false;
            try { await Js.InvokeVoidAsync("propiaIai.elegir", _recRef); } catch { }
        }
    }

    // ===== Carga: cada archivo entra a la cola "En cola" y se lee uno a uno con el Agente Documental =====
    private async Task OnRecibosSeleccionados(InputFileChangeEventArgs e)
    {
        var nuevos = new List<ReciboEnCola>();
        foreach (var f in e.GetMultipleFiles(20))
        {
            try
            {
                byte[] bytes;
                await using (var s = f.OpenReadStream(20 * 1024 * 1024))
                {
                    using var ms = new MemoryStream();
                    await s.CopyToAsync(ms);
                    bytes = ms.ToArray();
                }
                nuevos.Add(Nuevo(f.Name, bytes, f.ContentType));
            }
            catch { Mensaje($"No se pudo leer {f.Name} (máximo 20 MB).", true); }
        }
        // "Crear servicios con IA" (Configuracion): esta tanda crea los servicios que falten.
        if (_modoCrear) { foreach (var n in nuevos) n.ModoCrear = true; _modoCrear = false; }
        Encolar(nuevos);
    }

    private static ReciboEnCola Nuevo(string nombre, byte[] bytes, string? contentType)
    {
        var ext = Path.GetExtension(nombre).TrimStart('.').ToLowerInvariant();
        var mime = !string.IsNullOrWhiteSpace(contentType) ? contentType : ext switch
        {
            "pdf" => "application/pdf",
            "jpg" or "jpeg" => "image/jpeg",
            "png" => "image/png",
            "webp" => "image/webp",
            "heic" => "image/heic",
            "heif" => "image/heif",
            _ => "application/octet-stream"
        };
        var etiqueta = mime.Contains("pdf") ? "PDF" : ext is "jpeg" ? "JPG" : (ext.Length > 0 ? ext.ToUpperInvariant() : "ARCHIVO");
        return new ReciboEnCola { FileName = nombre, Bytes = bytes, Mime = mime, Ext = etiqueta };
    }

    private void Encolar(List<ReciboEnCola> nuevos)
    {
        if (nuevos.Count == 0) return;
        foreach (var q in nuevos) { _cola.Insert(0, q); q.Ia.EnCola(); }   // como la replica (unshift): el ultimo arriba
        StateHasChanged();
        _ = GenerarThumbsAsync(nuevos);
        _ = ProcesarColaAsync();
    }

    private async Task GenerarThumbsAsync(List<ReciboEnCola> lista)
    {
        foreach (var q in lista)
        {
            try
            {
                var b64 = Convert.ToBase64String(q.Bytes);
                if (q.Mime.Contains("pdf", StringComparison.OrdinalIgnoreCase))
                    q.Thumb = await Js.InvokeAsync<string?>("propiaPdfThumb.render", b64, q.Mime, 120);
                else if (IaIngestaLector.EsImagenSoportada(q.Mime) && await Js.InvokeAsync<string?>("propiaPdfThumb.redimensionarImagen", b64, q.Mime, 240) is { Length: > 0 } mini)
                    q.Thumb = "data:image/jpeg;base64," + mini;
            }
            catch { q.Thumb = null; }
            if (_vivo) await InvokeAsync(StateHasChanged);
        }
    }

    private async Task ProcesarColaAsync()
    {
        if (_procesando) return;
        _procesando = true;
        try
        {
            while (_vivo && _cola.LastOrDefault(q => q.Ia.Estado == IaEstado.Cola) is { } q)
            {
                await LeerAsync(q, _cola);
                if (_vivo) await InvokeAsync(StateHasChanged);
            }
        }
        finally { _procesando = false; }
    }

    private async Task LeerAsync(ReciboEnCola q, List<ReciboEnCola> lista)
    {
        List<IaCampo> leidos = new();
        var res = await IaIngestaLector.LeerAsync(q.Ia, q.Bytes, q.Mime, q.FileName, "recibo_servicio", Js, Auth, AuthLong,
            campos => { leidos = campos.ToList(); return campos.Select(c => c.Nombre).Distinct().ToList(); },
            EtiquetaRecibo, "Formato no soportado: sube PDF, JPG o PNG",
            guardarPdfOrigen: true, aceptarImagenes: true,
            validar: async campos =>
            {
                // Paso "Validando contra tus servicios": la regla vive en el servidor (referencia ACTIVA, duplicado, topes).
                q.Req = ArmarRecibo(campos, q.FileName);
                q.TipoDetectado = ReglasServicioPublico.TipoDesdeTexto(q.Req.TipoServicio);
                q.Eval = await EvaluarAsync(q.Req);
            });
        if (res is null) return;   // fallo: la tarjeta roja de IaPanel ya lo dice
        if (leidos.Count == 0) { q.Ia.Fallo("La IA no encontró los datos de un recibo en este archivo."); return; }
        if (q.Eval is null) { q.Ia.Fallo("No se pudo validar el recibo contra tus servicios. Intenta de nuevo."); return; }
        q.Req = q.Req! with { ArchivoKey = res.PdfOrigenKey };
        q.SinDocumento = string.IsNullOrEmpty(res.PdfOrigenKey);

        // Factura combinada (EMCALI: energia, acueducto y aseo con un contrato): una tarjeta por servicio, todas con el
        // mismo documento; cada una se valida contra el servicio de SU tipo y se confirma por separado.
        var partes = PartesFacturaCombinada(leidos, q.Req);
        if (partes.Count >= 2)
        {
            var pos = lista.IndexOf(q);
            for (var i = 0; i < partes.Count; i++)
            {
                var item = i == 0 ? q : new ReciboEnCola { FileName = q.FileName, Bytes = q.Bytes, Mime = q.Mime, Ext = q.Ext };
                if (i > 0) { item.Thumb = q.Thumb; item.SinDocumento = q.SinDocumento; item.ModoCrear = q.ModoCrear; item.Ia.YaLeido(); lista.Insert(pos + i, item); }
                item.Req = partes[i];
                item.Parte = $"{TiposServicioPublico.De(ReglasServicioPublico.TipoDesdeTexto(partes[i].TipoServicio) ?? TipoServicioPublico.EnergiaElectrica).Nombre} · {i + 1} de {partes.Count}";
                item.TipoDetectado = ReglasServicioPublico.TipoDesdeTexto(partes[i].TipoServicio);
                item.Eval = await EvaluarAsync(partes[i]);
                if (item.Eval is null) item.Ia.Fallo("No se pudo validar este servicio de la factura. Intenta de nuevo.");
            }
            StateHasChanged();
            return;
        }
        if (q.Eval.CuentaId is { } cid && _cuentas.FirstOrDefault(c => c.Id == cid) is { } c) q.TipoDetectado = c.Tipo;
    }

    /// <summary>
    /// Servicios de una factura combinada (clave "servicios" del perfil, ya normalizada en el servidor): cada uno hereda
    /// del recibo completo la referencia, el prestador, las fechas y el documento, y trae SU tipo, consumo, lecturas,
    /// valor y desglose. Menos de 2 -> lista vacia (recibo de un solo servicio).
    /// </summary>
    private static List<ReciboLeidoRequest> PartesFacturaCombinada(IReadOnlyList<IaCampo> campos, ReciboLeidoRequest baseRecibo)
    {
        var outp = new List<ReciboLeidoRequest>();
        if (campos.FirstOrDefault(c => c.Nombre == "servicios")?.Valor is not { Length: > 0 } json) return outp;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            foreach (var x in doc.RootElement.EnumerateArray())
            {
                string? S(string k) => x.TryGetProperty(k, out var e) && e.ValueKind == System.Text.Json.JsonValueKind.String ? e.GetString() : null;
                decimal? D(string k) => x.TryGetProperty(k, out var e) && e.ValueKind == System.Text.Json.JsonValueKind.Number ? e.GetDecimal() : null;
                var tipo = S("tipo"); var valor = D("valor");
                if (string.IsNullOrWhiteSpace(tipo) || valor is null) continue;
                List<ConceptoReciboDto>? conceptos = null;
                if (x.TryGetProperty("conceptos", out var ce) && ce.ValueKind == System.Text.Json.JsonValueKind.Array)
                    conceptos = ce.EnumerateArray()
                        .Select(k => new ConceptoReciboDto(k.TryGetProperty("concepto", out var n) ? n.GetString() ?? "" : "", k.TryGetProperty("valor", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDecimal() : 0))
                        .Where(k => k.Concepto.Length > 0).ToList();
                outp.Add(baseRecibo with
                {
                    TipoServicio = tipo,
                    Consumo = D("consumo"),
                    UnidadMedida = S("unidad"),
                    LecturaAnterior = D("lectura_anterior"),
                    LecturaActual = D("lectura_actual"),
                    ValorPeriodo = valor,
                    SaldoAnterior = null,
                    ValorTotal = valor,
                    Conceptos = conceptos is { Count: > 0 } ? conceptos : new List<ConceptoReciboDto> { new("Valor del servicio", valor.Value) }
                });
            }
        }
        catch { outp.Clear(); }
        return outp.Count >= 2 ? outp : new List<ReciboLeidoRequest>();
    }

    private async Task<EvaluacionReciboDto?> EvaluarAsync(ReciboLeidoRequest req)
    {
        try
        {
            var r = await Auth().PostAsJsonAsync("/api/servicios-publicos/recibos/evaluar", req);
            return r.IsSuccessStatusCode ? await r.Content.ReadFromJsonAsync<EvaluacionReciboDto>() : null;
        }
        catch { return null; }
    }

    // Campos del perfil recibo_servicio (ya normalizados en el servidor) -> recibo leido.
    private static ReciboLeidoRequest ArmarRecibo(IReadOnlyList<IaCampo> campos, string archivo)
    {
        string? S(string k) => campos.FirstOrDefault(c => c.Nombre == k)?.Valor is { Length: > 0 } v ? v.Trim() : null;
        decimal? D(string k) => decimal.TryParse(S(k), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null;
        DateOnly? F(string k) => DateOnly.TryParseExact(S(k), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        List<ConceptoReciboDto>? conceptos = null;
        if (S("conceptos") is { } json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                conceptos = doc.RootElement.EnumerateArray()
                    .Select(x => new ConceptoReciboDto(x.GetProperty("concepto").GetString() ?? "", x.GetProperty("valor").GetDecimal()))
                    .Where(x => x.Concepto.Length > 0).ToList();
            }
            catch { conceptos = null; }
        }
        return new ReciboLeidoRequest(S("referencia_contrato"), S("prestador"), S("nit_prestador"), S("titular"),
            S("direccion_suministro"), S("tipo_servicio"), F("periodo_desde"), F("periodo_hasta"), F("fecha_expedicion"),
            F("fecha_limite_pago"), D("lectura_anterior"), D("lectura_actual"), D("consumo"), S("unidad_medida"),
            D("valor_periodo"), D("saldo_anterior"), D("valor_total"), conceptos, null, archivo);
    }

    // Etiqueta de cada clave del perfil (chips "datos encontrados" de la transicion).
    private static string? EtiquetaRecibo(string clave) => clave switch
    {
        "referencia_contrato" => "Referencia",
        "prestador" => "Prestador",
        "nit_prestador" => "NIT",
        "titular" => "Titular",
        "direccion_suministro" => "Dirección",
        "tipo_servicio" => "Servicio",
        "periodo_desde" or "periodo_hasta" => "Periodo",
        "fecha_expedicion" => "Expedición",
        "fecha_limite_pago" => "Fecha límite",
        "lectura_anterior" or "lectura_actual" => "Lecturas",
        "consumo" => "Consumo",
        "valor_periodo" => "Valor del periodo",
        "saldo_anterior" => "Saldo anterior",
        "valor_total" => "Total a pagar",
        "conceptos" => "Desglose",
        "servicios" => "Servicios de la factura",
        _ => null
    };

    private void Descartar(ReciboEnCola q) { _cola.Remove(q); StateHasChanged(); }

    // Despues de agregar un servicio o registrar un recibo, las demas tarjetas se revalidan (replica: validar()
    // corre en cada render): un recibo "ajeno" con la misma referencia pasa a ser de la copropiedad, etc.
    private async Task ReevaluarColaAsync()
    {
        foreach (var q in _cola.Where(x => x.Req is not null && x.Ia.Estado == IaEstado.Listo).ToList())
            if (await EvaluarAsync(q.Req!) is { } ev) q.Eval = ev;
    }

    // ===== "Crear servicios con IA" EN LA PESTANA CONFIGURACION (pedido de Alex 2026-11-13): se suben las facturas ahi
    // mismo, la IA las lee y cada servicio se crea en la tabla de Configuracion (resaltado) y su recibo queda como el
    // primer mes del historial, sin pasar a la pestana Recibos. Una factura combinada crea un servicio por tipo. =====
    private readonly List<ReciboEnCola> _colaCrear = new();
    private bool _procesandoCrear;

    private async Task OnFacturasCrearAsync(InputFileChangeEventArgs e)
    {
        var nuevos = new List<ReciboEnCola>();
        foreach (var f in e.GetMultipleFiles(20))
        {
            try
            {
                byte[] bytes;   // bufferizar al seleccionar (el InputFile puede desmontarse)
                await using (var s = f.OpenReadStream(20 * 1024 * 1024))
                {
                    using var ms = new MemoryStream();
                    await s.CopyToAsync(ms);
                    bytes = ms.ToArray();
                }
                var q = Nuevo(f.Name, bytes, f.ContentType);
                q.Ia.EnCola();
                nuevos.Add(q);
            }
            catch { Mensaje($"No se pudo leer {f.Name} (máximo 20 MB).", true); }
        }
        if (nuevos.Count == 0) return;
        _colaCrear.AddRange(nuevos);
        StateHasChanged();
        _ = ProcesarCrearAsync();
    }

    private async Task ProcesarCrearAsync()
    {
        if (_procesandoCrear) return;
        _procesandoCrear = true;
        try
        {
            while (_vivo && _colaCrear.FirstOrDefault(q => q.Ia.Estado == IaEstado.Cola) is { } q)
            {
                await LeerAsync(q, _colaCrear);   // las partes de una factura combinada quedan en _colaCrear
                if (_vivo) await InvokeAsync(StateHasChanged);
                foreach (var p in _colaCrear.Where(x => x.Resultado is null && x.Ia.Estado is IaEstado.Listo or IaEstado.Error).ToList())
                {
                    await CrearServicioDeReciboAsync(p);
                    if (_vivo) await InvokeAsync(StateHasChanged);
                }
            }
        }
        finally { _procesandoCrear = false; }
        await CargarAsync();
        if (_vivo) await InvokeAsync(StateHasChanged);
    }

    /// <summary>Un recibo leido: si su servicio no existe lo crea (tipo, prestador, referencia, unidad y dia de pago del
    /// recibo); si ya existe lo usa. Luego registra el mes (sin reemplazar uno ya registrado).</summary>
    private async Task CrearServicioDeReciboAsync(ReciboEnCola q)
    {
        void Fin(string texto, bool ok) { q.Resultado = texto; q.ResultadoOk = ok; }
        if (q.Ia.Estado == IaEstado.Error || q.Req is null || q.Eval is null) { Fin(q.Ia.Msg ?? "La IA no pudo leer este archivo.", false); return; }
        var periodo = q.Eval.PeriodoLabel ?? "el periodo del recibo";
        try
        {
            var ev = q.Eval;
            var creado = false;
            if (ev.CuentaId is null)
            {
                if (string.IsNullOrWhiteSpace(q.Req.Referencia)) { Fin("La IA no encontró la referencia del contrato: crea este servicio a mano.", false); return; }
                var r = await Auth().PostAsJsonAsync("/api/servicios-publicos/recibos/agregar-servicio", q.Req);
                if (!r.IsSuccessStatusCode) { Fin(await SpxFormato.ErrorDeAsync(r, "No se pudo crear el servicio."), false); return; }
                ev = await r.Content.ReadFromJsonAsync<EvaluacionReciboDto>() ?? ev;
                if (ev.CuentaId is null) { Fin("El servicio se creó, pero el recibo no quedó asociado.", false); return; }
                creado = true;
                _recien.Add(ev.CuentaId.Value);
            }
            var alias = ev.CuentaAlias ?? "el servicio";
            if (ev.Duplicado) { Fin($"{(creado ? "Servicio creado" : "Ya existía")}: {alias}. El recibo de {periodo} ya estaba registrado (no se reemplazó).", true); return; }
            var rc = await Auth().PostAsJsonAsync("/api/servicios-publicos/recibos/confirmar", q.Req with { CuentaId = ev.CuentaId });
            if (!rc.IsSuccessStatusCode) { Fin($"{(creado ? "Servicio creado" : "Ya existía")}: {alias}, pero no se pudo registrar {periodo}: " + await SpxFormato.ErrorDeAsync(rc, "error"), false); return; }
            Fin($"{(creado ? "Servicio creado" : "Ya existía")}: {alias} · recibo de {periodo} registrado.", true);
        }
        catch (Exception ex) { Fin(ex.Message, false); }
    }

    private void LimpiarCrear() { _colaCrear.RemoveAll(q => q.Resultado is not null); StateHasChanged(); }

    // ===== "Crear servicios con IA" (ola D): desde Configuracion se suben facturas y cada servicio nuevo se crea y
    // registra ese mes en un solo paso (tipo, prestador, referencia y unidad salen del recibo). =====
    private bool _modoCrear;

    private async Task CrearConIaAsync()
    {
        _modoCrear = true;
        await IrRecibosAsync(null);
        _elegirArchivo = true;
        StateHasChanged();
    }

    /// <summary>Tarjetas de "Crear servicios con IA" cuyo servicio aun no existe (ajeno o falta ese tipo en el contrato).</summary>
    private IEnumerable<ReciboEnCola> PorCrear => _cola.Where(q => q.ModoCrear && q.Ia.Estado == IaEstado.Listo && q.Req is not null
        && q.Eval is { CuentaId: null } && !q.Ocupado);

    private async Task CrearYRegistrarAsync(ReciboEnCola q)
    {
        if (q.Req is null) return;
        if (string.IsNullOrWhiteSpace(q.Req.Referencia)) { Mensaje("El recibo no trae la referencia del contrato: no se puede crear el servicio.", true); return; }
        q.Ocupado = true;
        try
        {
            var r = await Auth().PostAsJsonAsync("/api/servicios-publicos/recibos/agregar-servicio", q.Req);
            if (!r.IsSuccessStatusCode) { Mensaje(await SpxFormato.ErrorDeAsync(r, "No se pudo crear el servicio."), true); return; }
            q.Eval = await r.Content.ReadFromJsonAsync<EvaluacionReciboDto>() ?? q.Eval;
            await CargarAsync();
            if (q.Eval?.CuentaId is null) { Mensaje("El servicio se creó, pero el recibo no quedó asociado: revísalo.", true); return; }
        }
        catch (Exception ex) { Mensaje(ex.Message, true); return; }
        finally { q.Ocupado = false; }
        await ConfirmarAsync(q);   // registra el mes con su documento y desglose, y quita la tarjeta
    }

    private bool _creandoTodos;
    private async Task CrearYRegistrarTodosAsync()
    {
        if (_creandoTodos) return;
        _creandoTodos = true;
        try
        {
            // Uno a uno: cada alta reevalua la cola (otra parte de la misma factura puede quedar ya con servicio).
            while (PorCrear.FirstOrDefault() is { } q)
            {
                var antes = _cola.Count;
                await CrearYRegistrarAsync(q);
                if (_cola.Count == antes && _cola.Contains(q)) break;   // fallo: no insistir en bucle
                StateHasChanged();
            }
        }
        finally { _creandoTodos = false; }
    }

    private async Task ConfirmarAsync(ReciboEnCola q)
    {
        if (q.Req is null || q.Eval?.CuentaId is not { } cid) return;
        q.Ocupado = true;
        try
        {
            var r = await Auth().PostAsJsonAsync("/api/servicios-publicos/recibos/confirmar", q.Req with { CuentaId = cid });
            if (!r.IsSuccessStatusCode) { Mensaje(await SpxFormato.ErrorDeAsync(r, "No se pudo registrar el recibo."), true); return; }
            var ev = q.Eval;
            _cola.Remove(q);
            _selId = cid;
            var per = ev.PeriodoLabel ?? "";
            Mensaje(ev.Rango switch
            {
                RangoRecibo.Alto => $"Alerta: {ev.CuentaAlias} ({per}) quedó sobre el tope.",
                RangoRecibo.Bajo => $"Alerta: {ev.CuentaAlias} ({per}) quedó bajo el mínimo.",
                _ => $"Recibo de {ev.CuentaAlias} ({per}) registrado."
            }, ev.Rango is RangoRecibo.Alto or RangoRecibo.Bajo);
            await CargarAsync();
            await CargarDetalleAsync(cid);
            await ReevaluarColaAsync();
        }
        catch (Exception ex) { Mensaje(ex.Message, true); }
        finally { q.Ocupado = false; }
    }

    private async Task AgregarComoServicioAsync(ReciboEnCola q)
    {
        if (q.Req is null) return;
        q.Ocupado = true;
        try
        {
            var r = await Auth().PostAsJsonAsync("/api/servicios-publicos/recibos/agregar-servicio", q.Req);
            if (!r.IsSuccessStatusCode) { Mensaje(await SpxFormato.ErrorDeAsync(r, "No se pudo agregar el servicio."), true); return; }
            q.Eval = await r.Content.ReadFromJsonAsync<EvaluacionReciboDto>() ?? q.Eval;
            Mensaje($"Servicio agregado con la referencia {q.Req.Referencia}. Define sus topes en Configuración.", false);
            await CargarAsync();
            await ReevaluarColaAsync();
        }
        catch (Exception ex) { Mensaje(ex.Message, true); }
        finally { q.Ocupado = false; }
    }

    // ===== "Prueba con uno de ejemplo": el servidor arma el recibo con los servicios reales y la IA lo lee =====
    private async Task EjemploAsync(string clase)
    {
        try
        {
            var r = await Auth().GetAsync($"/api/servicios-publicos/recibos/ejemplo/{clase}");
            if (!r.IsSuccessStatusCode) { Mensaje(await SpxFormato.ErrorDeAsync(r, "No se pudo generar el recibo de ejemplo."), true); return; }
            var bytes = await r.Content.ReadAsByteArrayAsync();
            var nombre = r.Content.Headers.ContentDisposition?.FileNameStar ?? r.Content.Headers.ContentDisposition?.FileName?.Trim('"') ?? "Recibo_ejemplo.pdf";
            Encolar(new List<ReciboEnCola> { Nuevo(nombre, bytes, "application/pdf") });
        }
        catch (Exception ex) { Mensaje(ex.Message, true); }
    }

    // ===== Desglose de un registro del historial =====
    private async Task VerDesgloseAsync(CuentaServicioDto c, RegistroConsumoDto r)
    {
        // El modal devuelve true cuando el usuario pide "Eliminar este recibo".
        var eliminar = await Modals.OpenAsync<DesgloseReciboModal, bool>(new ModalParameters().Set("Cuenta", c).Set("R", r).Set("Descargar", (Func<Task>)(() => DescargarReciboAsync(r))), new ModalOptions { Width = "560px" });
        if (eliminar) PedirEliminarRecibo(c, r);
    }

    // ===== Recibo original: lo entrega la app con la sesion (el enlace directo al storage no abria en produccion) =====
    private Guid? _docBajando;
    private async Task DescargarReciboAsync(RegistroConsumoDto r)
    {
        if (_docBajando is not null) return;
        _docBajando = r.Id;
        StateHasChanged();
        try
        {
            var resp = await AuthLong().GetAsync($"/api/servicios-publicos/registros/{r.Id}/documento");
            if (!resp.IsSuccessStatusCode) { Mensaje(await SpxFormato.ErrorDeAsync(resp, "No se pudo descargar el documento."), true); return; }
            var cd = resp.Content.Headers.ContentDisposition;
            await Js.InvokeVoidAsync("propiaUI.downloadBase64", cd?.FileNameStar ?? cd?.FileName?.Trim('"') ?? r.ArchivoNombre ?? "recibo.pdf",
                resp.Content.Headers.ContentType?.MediaType ?? "application/octet-stream", Convert.ToBase64String(await resp.Content.ReadAsByteArrayAsync()));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Mensaje("No se pudo descargar el documento. Intenta de nuevo.", true); }
        finally { _docBajando = null; StateHasChanged(); }
    }

    // ===== Desglose en linea en el historial (flecha de cada mes) =====
    private readonly HashSet<Guid> _recExp = new();
    private void AlternarDesglose(Guid id) { if (!_recExp.Remove(id)) _recExp.Add(id); }

    // ===== Eliminar UN recibo (un mes) cargado mal, sin tocar el servicio =====
    private sealed record ReciboAEliminar(CuentaServicioDto Cuenta, RegistroConsumoDto R);
    private ReciboAEliminar? _recEliminar;

    private void PedirEliminarRecibo(CuentaServicioDto c, RegistroConsumoDto r) { _recEliminar = new(c, r); StateHasChanged(); }

    private async Task EliminarReciboAsync()
    {
        if (_recEliminar is not { } re) return;
        _delBusy = true;
        try
        {
            var r = await Auth().DeleteAsync($"/api/servicios-publicos/registros/{re.R.Id}");
            if (!r.IsSuccessStatusCode) { Mensaje(await SpxFormato.ErrorDeAsync(r, "No se pudo eliminar el recibo."), true); return; }
            Mensaje($"Recibo de {re.R.PeriodoLabel} eliminado.", false);
            _recEliminar = null;
            await CargarAsync();
            await CargarDetalleAsync(re.Cuenta.Id);
        }
        catch (Exception ex) { Mensaje(ex.Message, true); }
        finally { _delBusy = false; }
    }

    // ===== Registrar a mano (cuando la IA no pudo leer un recibo) =====
    private sealed class FormManual
    {
        public int Anio { get; set; } = DateTime.Today.Year;
        public int Mes { get; set; } = DateTime.Today.Month;
        public decimal Consumo { get; set; }
        public decimal Valor { get; set; }
        public EstadoRegistroConsumo Estado { get; set; } = EstadoRegistroConsumo.Confirmado;
        public string? Nota { get; set; }
    }
    private FormManual _fm = new();
    private bool _manualAbierto, _reclAbierto, _busy;
    private string? _modalErr;
    private static readonly string[] MesesNombre = { "Enero", "Febrero", "Marzo", "Abril", "Mayo", "Junio", "Julio", "Agosto", "Septiembre", "Octubre", "Noviembre", "Diciembre" };
    private static string MesNombre(int m) => m is >= 1 and <= 12 ? MesesNombre[m - 1] : m.ToString(CultureInfo.InvariantCulture);
    private void AbrirManual() { _fm = new(); _modalErr = null; _manualAbierto = true; }
    private async Task GuardarManualAsync()
    {
        if (SelCuenta is not { } c) return;
        _busy = true; _modalErr = null;
        try
        {
            var r = await Auth().PostAsJsonAsync($"/api/servicios-publicos/cuentas/{c.Id}/registros",
                new CrearRegistroConsumoRequest(_fm.Anio, _fm.Mes, _fm.Consumo, _fm.Valor, _fm.Estado, _fm.Nota));
            if (!r.IsSuccessStatusCode) { _modalErr = await SpxFormato.ErrorDeAsync(r, "No se pudo registrar el consumo."); return; }
            RegistroConsumoDto? reg = null;
            try { reg = await r.Content.ReadFromJsonAsync<RegistroConsumoDto>(); } catch { }
            _manualAbierto = false;
            // Confirmacion (antes no decia nada y quedaba el aviso anterior en pantalla).
            var per = ReglasServicioPublico.PeriodoLabel(_fm.Anio, _fm.Mes);
            Mensaje(reg?.Rango switch
            {
                RangoRecibo.Alto => $"Alerta: {c.Alias} ({per}) quedó sobre el tope.",
                RangoRecibo.Bajo => $"Alerta: {c.Alias} ({per}) quedó bajo el mínimo.",
                _ => $"Recibo de {c.Alias} ({per}) registrado a mano."
            }, reg?.Rango is RangoRecibo.Alto or RangoRecibo.Bajo);
            await CargarAsync();
            await CargarDetalleAsync(c.Id);
        }
        catch (Exception ex) { _modalErr = ex.Message; }
        finally { _busy = false; }
    }

    // ===== Reclamaciones ante el prestador (el modal actual) =====
    private sealed class FormReclamacion { public string? Motivo { get; set; } public string? Radicado { get; set; } public string? Descripcion { get; set; } }
    private FormReclamacion _frc = new();
    private void AbrirReclamacion() { _frc = new(); _modalErr = null; _reclAbierto = true; }
    private async Task GuardarReclamacionAsync()
    {
        if (SelCuenta is not { } c) return;
        _busy = true; _modalErr = null;
        try
        {
            var r = await Auth().PostAsJsonAsync($"/api/servicios-publicos/cuentas/{c.Id}/reclamaciones",
                new CrearReclamacionRequest(_frc.Motivo ?? "", _frc.Radicado, _frc.Descripcion));
            if (!r.IsSuccessStatusCode) { _modalErr = await SpxFormato.ErrorDeAsync(r, "No se pudo radicar la reclamación."); return; }
            _reclAbierto = false;
            Mensaje("Reclamación radicada.", false);
            await CargarDetalleAsync(c.Id);
        }
        catch (Exception ex) { _modalErr = ex.Message; }
        finally { _busy = false; }
    }
    private static string EstadoRecl(EstadoReclamacionServicio e) => e switch
    {
        EstadoReclamacionServicio.EnTramite => "En trámite",
        EstadoReclamacionServicio.Resuelta => "Resuelta",
        EstadoReclamacionServicio.Rechazada => "Rechazada",
        EstadoReclamacionServicio.Cerrada => "Cerrada",
        _ => "Radicada"
    };
    private static string ClaseRecl(EstadoReclamacionServicio e) => e switch
    {
        EstadoReclamacionServicio.Resuelta => "ok",
        EstadoReclamacionServicio.Rechazada => "danger",
        EstadoReclamacionServicio.Cerrada => "muted",
        _ => "warn"
    };
    private async Task CambiarEstadoReclAsync(ReclamacionServicioDto rc, string? v)
    {
        if (!Enum.TryParse<EstadoReclamacionServicio>(v, out var est) || est == rc.Estado || SelCuenta is not { } c) return;
        _busy = true;
        try
        {
            var r = await Auth().PutAsJsonAsync($"/api/servicios-publicos/reclamaciones/{rc.Id}/estado", new CambiarEstadoReclamacionRequest(est));
            if (r.IsSuccessStatusCode) Mensaje("La reclamación quedó en " + EstadoRecl(est) + ".", false);
            else Mensaje(await SpxFormato.ErrorDeAsync(r, "No se pudo cambiar el estado."), true);
            await CargarDetalleAsync(c.Id);
        }
        catch (Exception ex) { Mensaje(ex.Message, true); }
        finally { _busy = false; }
    }
    // KPI del gasto: de UN solo mes (el mas reciente con recibos) y dice cual; el anio solo si no es el actual.
    private string GastoLabel() => _resumen is { GastoMes: { } m, GastoAnio: { } a }
        ? "Gasto de " + MesNombre(m).ToLower(Es) + (a == DateTime.UtcNow.AddHours(-5).Year ? "" : " de " + a)
        : "Gasto del mes";
    private static string FechaRecl(DateOnly d) => ReglasServicioPublico.FechaCorta(d);
}
