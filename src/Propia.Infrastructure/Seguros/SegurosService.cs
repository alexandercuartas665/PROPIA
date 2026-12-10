using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Propia.Application.MiCopropiedad;
using Propia.Application.Seguros;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.MiCopropiedad;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Seguros;

/// <summary>Modulo Seguros (Ola 4): polizas dedicadas, campos dinamicos y reclamaciones.
/// El aislamiento por tenant lo aplica el HasQueryFilter global del DbContext.</summary>
public class SegurosService : ISegurosService
{
    private readonly PropiaDbContext _db;
    private readonly Storage.IBlobStorage _blob;
    private readonly IHttpContextAccessor _http;
    public SegurosService(PropiaDbContext db, Storage.IBlobStorage blob, IHttpContextAccessor http) { _db = db; _blob = blob; _http = http; }

    // Autor actual desde los claims del JWT (mismo patron que PqrsdService.ActorActual).
    private (Guid? UsuarioId, string? Nombre) ActorActual()
    {
        var u = _http.HttpContext?.User;
        Guid? uid = Guid.TryParse(u?.FindFirst("user_id")?.Value, out var g) ? g : null;
        var nombre = u?.FindFirst("name")?.Value
            ?? u?.FindFirst(ClaimTypes.Name)?.Value
            ?? u?.FindFirst("email")?.Value
            ?? u?.FindFirst(ClaimTypes.Email)?.Value;
        return (uid, nombre);
    }

    // ----------------------------- Polizas -----------------------------
    public async Task<IReadOnlyList<PolizaDto>> ListPolizasAsync(CancellationToken ct)
    {
        var polizas = await _db.Polizas.AsNoTracking().OrderByDescending(p => p.FechaFin).ToListAsync(ct);
        var ids = polizas.Select(p => p.Id).ToList();
        var valores = await _db.PolizaCampoValores.AsNoTracking().Where(v => ids.Contains(v.PolizaId)).ToListAsync(ct);
        var recl = await _db.PolizaReclamaciones.AsNoTracking().Where(r => ids.Contains(r.PolizaId))
            .GroupBy(r => r.PolizaId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var reclCount = recl.ToDictionary(x => x.Key, x => x.N);
        var porPoliza = valores.GroupBy(v => v.PolizaId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<PolizaCampoValorDto>)g.Select(v => new PolizaCampoValorDto(v.PolizaCampoId, v.Valor)).ToList());
        // Campos Formula: se calculan por poliza (cd: + sistema fechainicio/fechafin/valorpoliza/formapagocuotas)
        // y se agregan a CamposValores (de ahi los lee la tabla).
        var formulaDefsPoliza = await _db.PolizaCampos.AsNoTracking().Where(d => d.Activo && d.Tipo == TipoCampoTablero.Formula)
            .Select(d => new { d.Id, d.Opciones }).ToListAsync(ct);
        if (formulaDefsPoliza.Count > 0)
        {
            porPoliza = polizas.ToDictionary(p => p.Id, p =>
            {
                var lista = porPoliza.TryGetValue(p.Id, out var bv) ? bv.ToList() : new List<PolizaCampoValorDto>();
                var cd = (IReadOnlyDictionary<Guid, string?>)lista.ToDictionary(v => v.CampoId, v => v.Valor);
                var sistema = (IReadOnlyDictionary<string, decimal?>)new Dictionary<string, decimal?>(StringComparer.Ordinal)
                {
                    ["fechainicio"] = p.FechaInicio?.DayNumber,
                    ["fechafin"] = p.FechaFin?.DayNumber,
                    ["valorpoliza"] = p.ValorPoliza,
                    ["valorasegurado"] = p.ValorAsegurado,
                    ["prima"] = p.Prima,
                    ["formapagocuotas"] = p.FormaPagoCuotas,
                    ["reclamaciones"] = reclCount.GetValueOrDefault(p.Id),
                };
                foreach (var fd in formulaDefsPoliza)
                {
                    var txt = ComputarFormulaPoliza(fd.Opciones, cd, sistema);
                    if (txt is not null) lista.Add(new PolizaCampoValorDto(fd.Id, txt));
                }
                return (IReadOnlyList<PolizaCampoValorDto>)lista;
            });
        }
        return polizas.Select(p => ToDto(p, porPoliza.GetValueOrDefault(p.Id), reclCount.GetValueOrDefault(p.Id))).ToList();
    }

    public async Task<PolizaDto?> ObtenerPolizaAsync(Guid id, CancellationToken ct)
    {
        var p = await _db.Polizas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return null;
        var valores = await _db.PolizaCampoValores.AsNoTracking().Where(v => v.PolizaId == id)
            .Select(v => new PolizaCampoValorDto(v.PolizaCampoId, v.Valor)).ToListAsync(ct);
        var n = await _db.PolizaReclamaciones.CountAsync(r => r.PolizaId == id, ct);
        return ToDto(p, valores, n);
    }

    public async Task<PolizaDto> CrearPolizaAsync(CrearPolizaRequest req, CancellationToken ct)
    {
        await ValidarPolizaAsync(req.Aseguradora, req.FechaInicio, req.FechaFin, req.ValorPoliza,
            req.ValorAsegurado, req.Prima, req.FormaPagoCuotas, req.PagoMensual, req.NumeroPoliza, null, ct);
        var p = new Poliza
        {
            NumeroPoliza = Limpio(req.NumeroPoliza),
            Aseguradora = req.Aseguradora.Trim(),
            AseguradoraPersonaId = req.AseguradoraPersonaId,
            AseguradoraEmpresaId = req.AseguradoraEmpresaId,
            Corredor = Limpio(req.Corredor),
            CorredorPersonaId = req.CorredorPersonaId,
            CorredorEmpresaId = req.CorredorEmpresaId,
            FechaInicio = req.FechaInicio,
            FechaFin = req.FechaFin,
            ValorPoliza = req.ValorPoliza,
            FormaPagoCuotas = req.FormaPagoCuotas,
            PagoMensual = req.PagoMensual,
            Cobertura = Limpio(req.Cobertura),
            IncluyeZonasUnidades = req.IncluyeZonasUnidades,
            ValoresAgregados = Limpio(req.ValoresAgregados),
            Observaciones = Limpio(req.Observaciones),
            ExpedienteId = req.ExpedienteId,
            PdfOrigenKey = Limpio(req.PdfOrigenKey),
            // NIT sin puntos ni espacios (a mano o desde el Agente Documental): "900.456.789-1" -> "900456789-1".
            NitAseguradora = Application.Documentos.NormalizadorDocumental.Nit(req.NitAseguradora),
            Tomador = Limpio(req.Tomador),
            Asegurado = Limpio(req.Asegurado),
            ValorAsegurado = req.ValorAsegurado,
            Prima = req.Prima,
            Deducible = Limpio(req.Deducible)
        };
        _db.Polizas.Add(p);
        await _db.SaveChangesAsync(ct);
        return ToDto(p);
    }

    public async Task<bool> ActualizarPolizaAsync(Guid id, ActualizarPolizaRequest req, CancellationToken ct)
    {
        var p = await _db.Polizas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return false;

        // N-02: snapshot de la vigencia antes del MERGE, para reiniciar la alerta SOLO si cambia (K-08).
        var fechaInicioAntes = p.FechaInicio;
        var fechaFinAntes = p.FechaFin;

        // N-02: el PUT es un MERGE (mismo criterio que contratos): un campo en null = "no enviado" y se
        // conserva. Se valida el ESTADO RESULTANTE (lo que llega o, si no, lo que ya estaba).
        var aseguradoraRes = string.IsNullOrWhiteSpace(req.Aseguradora) ? p.Aseguradora : req.Aseguradora.Trim();
        var numeroRes = req.NumeroPoliza is null ? p.NumeroPoliza : Limpio(req.NumeroPoliza);
        // Ola B (2026-12-08): los opcionales sin texto (fechas, montos, cuotas, vinculos del Directorio) solo se
        // borran si el cliente los NOMBRA en Limpiar; antes vaciar la fecha fin o el valor no borraba nada.
        var limpiar = new HashSet<string>(req.Limpiar ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        bool L(string k) => limpiar.Contains(k);
        await ValidarPolizaAsync(
            aseguradoraRes,
            req.FechaInicio ?? p.FechaInicio,
            L(PolizaCamposLimpiables.FechaFin) ? null : req.FechaFin ?? p.FechaFin,
            L(PolizaCamposLimpiables.ValorPoliza) ? null : req.ValorPoliza ?? p.ValorPoliza,
            L(PolizaCamposLimpiables.ValorAsegurado) ? null : req.ValorAsegurado ?? p.ValorAsegurado,
            L(PolizaCamposLimpiables.Prima) ? null : req.Prima ?? p.Prima,
            L(PolizaCamposLimpiables.FormaPagoCuotas) ? null : req.FormaPagoCuotas ?? p.FormaPagoCuotas,
            req.PagoMensual ?? p.PagoMensual,
            numeroRes, p.Id, ct);

        // MERGE campo a campo: solo se toca lo que vino (null = no enviado). Los textos se vacian con "".
        p.Aseguradora = aseguradoraRes;
        if (req.NumeroPoliza is not null) p.NumeroPoliza = Limpio(req.NumeroPoliza);
        if (req.AseguradoraPersonaId.HasValue) p.AseguradoraPersonaId = req.AseguradoraPersonaId;
        if (req.AseguradoraEmpresaId.HasValue) p.AseguradoraEmpresaId = req.AseguradoraEmpresaId;
        if (req.Corredor is not null) p.Corredor = Limpio(req.Corredor);
        if (req.CorredorPersonaId.HasValue) p.CorredorPersonaId = req.CorredorPersonaId;
        if (req.CorredorEmpresaId.HasValue) p.CorredorEmpresaId = req.CorredorEmpresaId;
        if (req.FechaInicio.HasValue) p.FechaInicio = req.FechaInicio;
        if (req.FechaFin.HasValue) p.FechaFin = req.FechaFin;
        if (req.ValorPoliza.HasValue) p.ValorPoliza = req.ValorPoliza;
        if (req.FormaPagoCuotas.HasValue) p.FormaPagoCuotas = req.FormaPagoCuotas;
        if (req.PagoMensual.HasValue) p.PagoMensual = req.PagoMensual.Value;
        if (req.Cobertura is not null) p.Cobertura = Limpio(req.Cobertura);
        if (req.IncluyeZonasUnidades.HasValue) p.IncluyeZonasUnidades = req.IncluyeZonasUnidades.Value;
        if (req.ValoresAgregados is not null) p.ValoresAgregados = Limpio(req.ValoresAgregados);
        if (req.Observaciones is not null) p.Observaciones = Limpio(req.Observaciones);
        if (req.LimpiarExpediente) p.ExpedienteId = null;
        else if (req.ExpedienteId.HasValue) p.ExpedienteId = req.ExpedienteId;
        if (!string.IsNullOrWhiteSpace(req.PdfOrigenKey)) p.PdfOrigenKey = req.PdfOrigenKey;
        if (req.NitAseguradora is not null) p.NitAseguradora = Application.Documentos.NormalizadorDocumental.Nit(req.NitAseguradora);
        if (req.Tomador is not null) p.Tomador = Limpio(req.Tomador);
        if (req.Asegurado is not null) p.Asegurado = Limpio(req.Asegurado);
        if (req.ValorAsegurado.HasValue) p.ValorAsegurado = req.ValorAsegurado;
        if (req.Prima.HasValue) p.Prima = req.Prima;
        if (req.Deducible is not null) p.Deducible = Limpio(req.Deducible);
        if (L(PolizaCamposLimpiables.FechaFin)) p.FechaFin = null;
        if (L(PolizaCamposLimpiables.ValorPoliza)) p.ValorPoliza = null;
        if (L(PolizaCamposLimpiables.ValorAsegurado)) p.ValorAsegurado = null;
        if (L(PolizaCamposLimpiables.Prima)) p.Prima = null;
        if (L(PolizaCamposLimpiables.FormaPagoCuotas)) p.FormaPagoCuotas = null;
        if (L(PolizaCamposLimpiables.Aseguradora)) { p.AseguradoraPersonaId = null; p.AseguradoraEmpresaId = null; }
        if (L(PolizaCamposLimpiables.Corredor)) { p.CorredorPersonaId = null; p.CorredorEmpresaId = null; }

        // N-02: reinicia el control de alerta SOLO si cambio la vigencia (antes lo hacia en cada PUT).
        if (p.FechaInicio != fechaInicioAntes || p.FechaFin != fechaFinAntes)
            p.AlertaVencimientoPctNotificado = null;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarPolizaAsync(Guid id, CancellationToken ct)
    {
        var p = await _db.Polizas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return false;
        var valores = await _db.PolizaCampoValores.Where(v => v.PolizaId == id).ToListAsync(ct);
        if (valores.Count > 0) _db.PolizaCampoValores.RemoveRange(valores);
        // Ola B (decision de Alex 2026-12-08): el expediente de la poliza (carpetas y documentos) se CONSERVA en
        // Documentos, marcado en el nombre para que no parezca de una poliza vigente.
        var exp = await _db.Folders.FirstOrDefaultAsync(f => f.OrigenTipo == Application.Documentos.ExpedienteReglas.OrigenPoliza
            && f.OrigenId == id && f.ParentId != null, ct);
        exp ??= await _db.Folders.FirstOrDefaultAsync(f => f.OrigenTipo == Application.Documentos.ExpedienteReglas.OrigenPoliza && f.OrigenId == id, ct);
        if (exp is not null && !exp.Nombre.EndsWith(MarcaPolizaEliminada, StringComparison.Ordinal))
        {
            var nombre = exp.Nombre + MarcaPolizaEliminada;
            exp.Nombre = nombre.Length <= 200 ? nombre : nombre[..200];
        }
        _db.Polizas.Remove(p);   // reclamaciones caen por cascade
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Sufijo del expediente de una poliza eliminada (el expediente se conserva en Documentos).</summary>
    public const string MarcaPolizaEliminada = " (p\u00f3liza eliminada)";

    public async Task<PdfOrigenDescarga?> DescargarPdfOrigenAsync(Guid polizaId, CancellationToken ct)
    {
        var p = await _db.Polizas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == polizaId, ct);
        if (p is null || string.IsNullOrWhiteSpace(p.PdfOrigenKey)) return null;
        var bytes = await _blob.DownloadAsync(p.PdfOrigenKey, ct);
        if (bytes is null) return null;
        var nombre = $"poliza-{(string.IsNullOrWhiteSpace(p.NumeroPoliza) ? p.Id.ToString("N")[..8] : p.NumeroPoliza)}-origen.pdf";
        return new PdfOrigenDescarga(bytes, "application/pdf", nombre);
    }

    // ----------------------------- K-09: validacion de poliza -----------------------------

    /// <summary>
    /// K-09: reglas de negocio de una poliza, compartidas por crear y actualizar. Antes la unica
    /// validacion era "la aseguradora es obligatoria", asi que el API aceptaba y guardaba polizas
    /// imposibles: vigencia al reves, valor asegurado negativo, cero cuotas, numero repetido.
    ///
    /// K-07: la fecha de inicio pasa a ser OBLIGATORIA. Sin ella el semaforo por porcentaje no se
    /// puede calcular y cada consumidor se inventaba un valor distinto (ver SemaforoPoliza).
    ///
    /// Lanza InvalidOperationException con el mensaje en espanol; el controller lo mapea a 400.
    /// </summary>
    private async Task ValidarPolizaAsync(
        string? aseguradora, DateOnly? fechaInicio, DateOnly? fechaFin,
        decimal? valorPoliza, decimal? valorAsegurado, decimal? prima, int? formaPagoCuotas, bool pagoMensual,
        string? numeroPoliza, Guid? polizaIdActual, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(aseguradora))
            throw new InvalidOperationException("La aseguradora es obligatoria.");

        if (fechaInicio is not { } ini)
            throw new InvalidOperationException("La fecha de inicio de la vigencia es obligatoria.");

        if (fechaFin is { } fin && fin < ini)
            throw new InvalidOperationException(
                $"La fecha de fin de la vigencia ({fin:dd/MM/yyyy}) no puede ser anterior a la de inicio ({ini:dd/MM/yyyy}).");

        // Ola B: cada monto con su propio mensaje (antes el valor de la poliza decia "valor asegurado" y el valor
        // asegurado y la prima no se validaban).
        if (valorPoliza is { } vp && vp < 0)
            throw new InvalidOperationException("El valor de la p\u00f3liza no puede ser negativo.");
        if (valorAsegurado is { } va && va < 0)
            throw new InvalidOperationException("El valor asegurado no puede ser negativo.");
        if (prima is { } pr && pr < 0)
            throw new InvalidOperationException("La prima no puede ser negativa.");

        // Si no se paga mes a mes, la prima se reparte en cuotas: al menos una.
        if (!pagoMensual && formaPagoCuotas is { } cuotas && cuotas < 1)
            throw new InvalidOperationException("El n\u00famero de cuotas debe ser al menos 1.");

        // Unico por copropiedad (el HasQueryFilter ya acota al tenant actual), no global: dos
        // copropiedades distintas pueden tener el mismo numero de poliza.
        if (!string.IsNullOrWhiteSpace(numeroPoliza))
        {
            var numero = numeroPoliza.Trim();
            var repetido = await _db.Polizas.AnyAsync(
                x => x.NumeroPoliza == numero && (polizaIdActual == null || x.Id != polizaIdActual), ct);
            if (repetido)
                throw new InvalidOperationException($"Ya existe una p\u00f3liza con el n\u00famero '{numero}' en esta copropiedad.");
        }
    }

    /// <summary>
    /// K-07: unica definicion del semaforo de una poliza. Habia una por consumidor y no coincidian:
    /// esta pagina pasaba (FechaInicio ?? hoy) -> siempre verde, mientras el job de vencimiento, el
    /// dashboard y los indicadores pasaban (FechaInicio ?? FechaFin) -> total de 0 dias -> rojo
    /// critico. La misma poliza salia verde en /seguros y roja en el panel de la copropiedad.
    ///
    /// Desde K-09 la fecha de inicio es obligatoria, asi que una poliza sin inicio solo puede venir
    /// de datos anteriores: para esas se asume la vigencia anual tipica de una poliza
    /// (inicio = fin - 1 anio), que deja los umbrales 20%/10% en 73 y 36 dias antes del vencimiento
    /// en vez de dar un verde o un rojo falsos.
    /// </summary>
    public static SemaforoContrato SemaforoPoliza(DateOnly? inicio, DateOnly? fin, DateOnly hoy)
    {
        if (fin is not { } f) return SemaforoContrato.Ninguno;
        return MiCopropiedadService.CalcularSemaforoContrato(inicio ?? f.AddYears(-1), f, hoy);
    }

    private static PolizaDto ToDto(Poliza p, IReadOnlyList<PolizaCampoValorDto>? valores = null, int reclCount = 0)
    {
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        int? dias = p.FechaFin.HasValue ? p.FechaFin.Value.DayNumber - hoy.DayNumber : null;
        var sem = SemaforoPoliza(p.FechaInicio, p.FechaFin, hoy);
        return new PolizaDto(p.Id, p.NumeroPoliza,
            p.Aseguradora, p.AseguradoraPersonaId, p.AseguradoraEmpresaId,
            p.Corredor, p.CorredorPersonaId, p.CorredorEmpresaId,
            p.FechaInicio, p.FechaFin, p.ValorPoliza, p.FormaPagoCuotas, p.PagoMensual,
            p.Cobertura, p.IncluyeZonasUnidades, p.ValoresAgregados, p.Observaciones,
            p.ExpedienteId, dias, sem, reclCount, valores, !string.IsNullOrEmpty(p.PdfOrigenKey),
            p.NitAseguradora, p.Tomador, p.Asegurado, p.ValorAsegurado, p.Prima, p.Deducible);
    }

    // ----------------------------- Campos EAV -----------------------------
    // Fuentes de SISTEMA para las Formulas de polizas (fechas -> DayNumber). 'reclamaciones' es un conteo
    // derivado (no columna): se omite como fuente.
    private static readonly IReadOnlyDictionary<string, TipoCampoTablero> FuentesSistemaPoliza =
        new Dictionary<string, TipoCampoTablero>(StringComparer.Ordinal)
        {
            ["fechainicio"] = TipoCampoTablero.Fecha,
            ["fechafin"] = TipoCampoTablero.Fecha,
            ["valorpoliza"] = TipoCampoTablero.Moneda,
            ["valorasegurado"] = TipoCampoTablero.Moneda,
            ["prima"] = TipoCampoTablero.Moneda,
            ["formapagocuotas"] = TipoCampoTablero.Numero,
            ["reclamaciones"] = TipoCampoTablero.Numero,   // conteo derivado (se resuelve con reclCount)
        };

    // Formula (JSON validado contra campos propios cd: + sistema) o, para el resto, el texto limpio.
    // SegurosService no es partial de MiCopropiedadService -> usa el motor compartido CampoFormulaConfig directo.
    private async Task<string?> PrepararOpcionesPolizaAsync(TipoCampoTablero tipo, string? opciones, Guid? excluirId, CancellationToken ct)
    {
        if (tipo != TipoCampoTablero.Formula) return Limpio(opciones);
        var cfg = CampoFormulaConfig.Parse(opciones)
            ?? throw new InvalidOperationException("La formula necesita una operacion y al menos un campo fuente.");
        var defs = (await _db.PolizaCampos.AsNoTracking().Where(c => c.Activo && (excluirId == null || c.Id != excluirId))
            .Select(c => new { c.Id, c.Tipo }).ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Tipo);
        var err = CampoFormulaConfig.Validar(cfg, clave =>
        {
            if (clave.StartsWith("cd:", StringComparison.Ordinal))
                return Guid.TryParse(clave[3..], out var g) && defs.TryGetValue(g, out var t) ? t : (TipoCampoTablero?)null;
            return FuentesSistemaPoliza.TryGetValue(clave, out var ts) ? ts : (TipoCampoTablero?)null;
        });
        if (err is not null) throw new InvalidOperationException(err);
        return cfg.Serializar();
    }

    private static string? ComputarFormulaPoliza(string? opciones, IReadOnlyDictionary<Guid, string?> cd, IReadOnlyDictionary<string, decimal?> sistema)
        => CampoFormulaConfig.ComputarTexto(opciones, clave =>
        {
            if (clave.StartsWith("cd:", StringComparison.Ordinal))
                return Guid.TryParse(clave[3..], out var g) && cd.TryGetValue(g, out var v) ? CampoFormulaConfig.ParseFuente(v) : (decimal?)null;
            return sistema.TryGetValue(clave, out var sv) ? sv : (decimal?)null;
        });

    public async Task<IReadOnlyList<PolizaCampoDto>> ListCamposAsync(CancellationToken ct)
        => await _db.PolizaCampos.AsNoTracking().Where(c => c.Activo).OrderBy(c => c.Orden)
            .Select(c => new PolizaCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.Descripcion, c.Activo))
            .ToListAsync(ct);

    public async Task<PolizaCampoDto> CrearCampoAsync(CrearPolizaCampoRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Label)) throw new InvalidOperationException("El nombre del campo es obligatorio.");
        var orden = (await _db.PolizaCampos.MaxAsync(c => (int?)c.Orden, ct) ?? 0) + 1;
        var c = new PolizaCampo { Label = req.Label.Trim(), Tipo = req.Tipo, Opciones = await PrepararOpcionesPolizaAsync(req.Tipo, req.Opciones, null, ct), Descripcion = Limpio(req.Descripcion), Orden = orden };
        _db.PolizaCampos.Add(c);
        await _db.SaveChangesAsync(ct);
        return new PolizaCampoDto(c.Id, c.Label, c.Orden, c.Tipo, c.Opciones, c.Descripcion, c.Activo);
    }

    public async Task<bool> ActualizarCampoAsync(Guid campoId, ActualizarPolizaCampoRequest req, CancellationToken ct)
    {
        var c = await _db.PolizaCampos.FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (c is null) return false;
        // MERGE (PUT es MERGE, CLAUDE.md): el gestor propio manda la forma completa; el componente compartido
        // solo manda Label/Tipo/Opciones/Orden. Descripcion y Activo en null = "no enviado" -> se conservan
        // (asi el edit del componente no borra la descripcion ni oculta el campo con Activo=false).
        if (!string.IsNullOrWhiteSpace(req.Label)) c.Label = req.Label.Trim();
        c.Tipo = req.Tipo;
        c.Opciones = await PrepararOpcionesPolizaAsync(req.Tipo, req.Opciones, campoId, ct);
        c.Orden = req.Orden;
        if (req.Descripcion is not null) c.Descripcion = Limpio(req.Descripcion);
        if (req.Activo is not null) c.Activo = req.Activo.Value;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarCampoAsync(Guid campoId, CancellationToken ct)
    {
        var c = await _db.PolizaCampos.FirstOrDefaultAsync(x => x.Id == campoId, ct);
        if (c is null) return false;
        // Borrado REAL (2026-12-03): el aviso de doble confirmacion promete borrar el campo y todos sus valores;
        // antes solo se ocultaba (Activo=false). Mismo criterio que Contratos, Tareas y PQRSD.
        await _db.PolizaCampoValores.Where(v => v.PolizaCampoId == campoId).ExecuteDeleteAsync(ct);
        _db.PolizaCampos.Remove(c);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> GuardarCampoValorAsync(Guid polizaId, Guid campoId, GuardarPolizaCampoValorRequest req, CancellationToken ct)
    {
        if (!await _db.Polizas.AnyAsync(p => p.Id == polizaId, ct)) return false;
        // K-11: antes no se validaba el campo (se creaba un valor colgando de un campoId inexistente o
        // inactivo) y se guardaba "" en vez de borrar. Mismo patron que los campos de contrato.
        if (!await _db.PolizaCampos.AnyAsync(c => c.Id == campoId && c.Activo, ct)) return false;
        var val = string.IsNullOrWhiteSpace(req.Valor) ? null : req.Valor.Trim();
        var v = await _db.PolizaCampoValores.FirstOrDefaultAsync(x => x.PolizaId == polizaId && x.PolizaCampoId == campoId, ct);
        if (v is null)
        {
            if (val is null) return true;   // nada que guardar
            _db.PolizaCampoValores.Add(new PolizaCampoValor { PolizaId = polizaId, PolizaCampoId = campoId, Valor = val });
        }
        else if (val is null)
        {
            _db.PolizaCampoValores.Remove(v);
        }
        else
        {
            v.Valor = val;
        }
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // Selector de Campos (Fase 1): valores en la forma estandar (espejo de ListTodosCamposValoresEquipoAsync
    // / ListCamposDinEquipoAsync). Proyecciones finas; la logica de campos no se duplica.
    public async Task<IReadOnlyList<PolizaCampoValorFlatDto>> ListTodosCamposValoresPolizaAsync(CancellationToken ct)
    {
        var valores = await _db.PolizaCampoValores.AsNoTracking().Where(v => v.Valor != null && v.Valor != "")
            .Select(v => new { v.PolizaId, v.PolizaCampoId, v.Valor }).ToListAsync(ct);
        var res = valores.Select(v => new PolizaCampoValorFlatDto(v.PolizaId, v.PolizaCampoId, v.Valor)).ToList();
        var defs = await _db.PolizaCampos.AsNoTracking().Where(c => c.Activo).Select(d => new { d.Id, d.Tipo, d.Opciones }).ToListAsync(ct);
        if (defs.Any(d => d.Tipo == TipoCampoTablero.Formula))
        {
            var formulaDefs = defs.Where(d => d.Tipo == TipoCampoTablero.Formula).ToList();
            var polizas = await _db.Polizas.AsNoTracking().Select(p => new { p.Id, p.FechaInicio, p.FechaFin, p.ValorPoliza, p.ValorAsegurado, p.Prima, p.FormaPagoCuotas }).ToListAsync(ct);
            var porReg = valores.GroupBy(v => v.PolizaId).ToDictionary(g => g.Key, g => (IReadOnlyDictionary<Guid, string?>)g.ToDictionary(x => x.PolizaCampoId, x => x.Valor));
            IReadOnlyDictionary<Guid, string?> vacio = new Dictionary<Guid, string?>();
            foreach (var p in polizas)
            {
                var cd = porReg.TryGetValue(p.Id, out var d0) ? d0 : vacio;
                var sistema = (IReadOnlyDictionary<string, decimal?>)new Dictionary<string, decimal?>(StringComparer.Ordinal)
                {
                    ["fechainicio"] = p.FechaInicio?.DayNumber,
                    ["fechafin"] = p.FechaFin?.DayNumber,
                    ["valorpoliza"] = p.ValorPoliza,
                    ["valorasegurado"] = p.ValorAsegurado,
                    ["prima"] = p.Prima,
                    ["formapagocuotas"] = p.FormaPagoCuotas,
                };
                foreach (var fd in formulaDefs)
                {
                    var txt = ComputarFormulaPoliza(fd.Opciones, cd, sistema);
                    if (txt is not null) res.Add(new PolizaCampoValorFlatDto(p.Id, fd.Id, txt));
                }
            }
        }
        return res;
    }

    public async Task<IReadOnlyList<PolizaCampoDinDto>> ListCamposDinPolizaAsync(Guid polizaId, CancellationToken ct)
    {
        var defs = await _db.PolizaCampos.AsNoTracking().Where(c => c.Activo).OrderBy(d => d.Orden).ThenBy(d => d.Label).ToListAsync(ct);
        var vals = await _db.PolizaCampoValores.AsNoTracking().Where(v => v.PolizaId == polizaId).ToListAsync(ct);
        var dict = (IReadOnlyDictionary<Guid, string?>)vals.GroupBy(v => v.PolizaCampoId).ToDictionary(g => g.Key, g => g.First().Valor);
        IReadOnlyDictionary<string, decimal?> sistema = new Dictionary<string, decimal?>();
        if (defs.Any(d => d.Tipo == TipoCampoTablero.Formula))
        {
            var p = await _db.Polizas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == polizaId, ct);
            if (p is not null) sistema = new Dictionary<string, decimal?>(StringComparer.Ordinal)
            {
                ["fechainicio"] = p.FechaInicio?.DayNumber,
                ["fechafin"] = p.FechaFin?.DayNumber,
                ["valorpoliza"] = p.ValorPoliza,
                ["valorasegurado"] = p.ValorAsegurado,
                ["prima"] = p.Prima,
                ["formapagocuotas"] = p.FormaPagoCuotas,
            };
        }
        return defs.Select(d => new PolizaCampoDinDto(d.Id, d.Label, d.Orden,
            d.Tipo == TipoCampoTablero.Formula ? ComputarFormulaPoliza(d.Opciones, dict, sistema) : vals.FirstOrDefault(v => v.PolizaCampoId == d.Id)?.Valor,
            d.Tipo, d.Opciones)).ToList();
    }

    // ----------------------------- Reclamaciones (Ola 5) -----------------------------
    public async Task<IReadOnlyList<ReclamacionDto>> ListReclamacionesAsync(Guid polizaId, CancellationToken ct)
        => await _db.PolizaReclamaciones.AsNoTracking().Where(r => r.PolizaId == polizaId)
            .OrderByDescending(r => r.Fecha)
            .Select(r => new ReclamacionDto(r.Id, r.Fecha, r.MontoReclamado, r.Descripcion, r.Estado, r.MontoReconocido, r.FechaCierre, r.ExpedienteId))
            .ToListAsync(ct);

    public async Task<ReclamacionDto> CrearReclamacionAsync(Guid polizaId, CrearReclamacionRequest req, CancellationToken ct)
    {
        var poliza = await _db.Polizas.AsNoTracking().FirstOrDefaultAsync(p => p.Id == polizaId, ct);
        if (poliza is null)
            throw new InvalidOperationException("Poliza no encontrada.");
        if (string.IsNullOrWhiteSpace(req.Descripcion))
            throw new InvalidOperationException("Indica que se va a reclamar.");

        // K-09: no se puede reclamar cero (ni un monto negativo), y el siniestro tiene que haber
        // ocurrido dentro de la vigencia: fuera de ella la aseguradora no responde.
        if (req.MontoReclamado <= 0)
            throw new InvalidOperationException("El monto reclamado debe ser mayor que cero.");

        if (poliza.FechaInicio is { } vIni && req.Fecha < vIni)
            throw new InvalidOperationException(
                $"La fecha de la reclamaci\u00f3n ({req.Fecha:dd/MM/yyyy}) es anterior al inicio de la vigencia ({vIni:dd/MM/yyyy}).");

        if (poliza.FechaFin is { } vFin && req.Fecha > vFin)
            throw new InvalidOperationException(
                $"La fecha de la reclamaci\u00f3n ({req.Fecha:dd/MM/yyyy}) es posterior al fin de la vigencia ({vFin:dd/MM/yyyy}).");
        var r = new PolizaReclamacion
        {
            PolizaId = polizaId,
            Fecha = req.Fecha,
            MontoReclamado = req.MontoReclamado,
            Descripcion = req.Descripcion.Trim(),
            Estado = EstadoReclamacion.Vigente,
            ExpedienteId = req.ExpedienteId
        };
        _db.PolizaReclamaciones.Add(r);
        await _db.SaveChangesAsync(ct);
        return new ReclamacionDto(r.Id, r.Fecha, r.MontoReclamado, r.Descripcion, r.Estado, r.MontoReconocido, r.FechaCierre, r.ExpedienteId);
    }

    public async Task<bool> CerrarReclamacionAsync(Guid reclamacionId, CerrarReclamacionRequest req, CancellationToken ct)
    {
        var r = await _db.PolizaReclamaciones.FirstOrDefaultAsync(x => x.Id == reclamacionId, ct);
        if (r is null) return false;
        // K-09: se admitia cerrar reconociendo un monto negativo.
        if (req.MontoReconocido < 0)
            throw new InvalidOperationException("El monto reconocido no puede ser negativo.");
        r.Estado = EstadoReclamacion.Cerrada;
        r.MontoReconocido = req.MontoReconocido;
        r.FechaCierre = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // --------------- Hilo de actividad (chat) de reclamaciones, por-poliza (MVP) ---------------
    // Coexiste con el CRUD de siniestros de arriba: solo agrega/lee comentarios, no toca reclamaciones.
    public async Task<IReadOnlyList<PolizaComentarioDto>> ListComentariosAsync(Guid polizaId, CancellationToken ct)
    {
        if (!await _db.Polizas.AnyAsync(p => p.Id == polizaId, ct)) return Array.Empty<PolizaComentarioDto>();
        return await _db.PolizaReclamacionComentarios.AsNoTracking()
            .Where(c => c.PolizaId == polizaId)
            .OrderBy(c => c.CreatedAt)
            .Select(c => new PolizaComentarioDto(c.Id, c.Texto, c.AutorNombre, c.CreatedAt, c.AutorUsuarioId))
            .ToListAsync(ct);
    }

    public async Task<PolizaComentarioDto> AgregarComentarioAsync(Guid polizaId, AgregarComentarioPolizaRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Texto))
            throw new InvalidOperationException("El comentario no puede estar vacio.");
        if (!await _db.Polizas.AnyAsync(p => p.Id == polizaId, ct))
            throw new InvalidOperationException("Poliza no encontrada.");
        var (uid, nombre) = ActorActual();
        var c = new PolizaReclamacionComentario
        {
            PolizaId = polizaId,
            Texto = req.Texto.Trim(),
            AutorUsuarioId = uid,
            AutorNombre = nombre
        };
        _db.PolizaReclamacionComentarios.Add(c);
        await _db.SaveChangesAsync(ct);
        return new PolizaComentarioDto(c.Id, c.Texto, c.AutorNombre, c.CreatedAt, c.AutorUsuarioId);
    }

    // --------------- Documentos/adjuntos de una poliza (espejo de EquipoDocumento) ---------------
    public async Task<IReadOnlyList<PolizaDocumentoDto>> ListDocumentosAsync(Guid polizaId, CancellationToken ct)
    {
        if (!await _db.Polizas.AnyAsync(p => p.Id == polizaId, ct)) return Array.Empty<PolizaDocumentoDto>();
        return await _db.PolizaDocumentos.AsNoTracking()
            .Where(d => d.PolizaId == polizaId)
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new PolizaDocumentoDto(d.Id, d.Nombre, d.Url))
            .ToListAsync(ct);
    }

    public async Task<PolizaDocumentoDto?> AgregarDocumentoAsync(Guid polizaId, string nombre, string url, CancellationToken ct)
    {
        if (!await _db.Polizas.AnyAsync(p => p.Id == polizaId, ct)) return null;
        var d = new PolizaDocumento { PolizaId = polizaId, Nombre = nombre, Url = url };
        _db.PolizaDocumentos.Add(d);
        await _db.SaveChangesAsync(ct);
        return new PolizaDocumentoDto(d.Id, d.Nombre, d.Url);
    }

    public async Task<bool> EliminarDocumentoAsync(Guid docId, CancellationToken ct)
    {
        var d = await _db.PolizaDocumentos.FirstOrDefaultAsync(x => x.Id == docId, ct);
        if (d is null) return false;
        _db.PolizaDocumentos.Remove(d);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
