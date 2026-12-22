using System.ComponentModel;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Application.Cartera;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Mcp;

/// <summary>
/// Indicadores de SOLO LECTURA con respuesta normalizada (IndicadorResultado): alimentan los widgets de Paty y tambien
/// sirven para contestar en el chat. Cada uno exige el permiso Ver de su modulo a quien pregunta (o a quien mira el widget).
/// Una tool nueva aqui debe estar en PatyWidgets.Catalogo (lo vigila PatyWidgetsTests).
/// </summary>
[McpServerToolType]
public sealed class AsistenteIndicadoresTools
{
    private static readonly CultureInfo Co = CultureInfo.GetCultureInfo("es-CO");
    private const string SinTenant = "No hay copropiedad activa en el contexto.";

    private static IndicadorResultado SinPermiso(string modulo) => IndicadorResultado.Error($"Tu rol no tiene permiso para ver {modulo}. P\u00eddelo al administrador.");

    [McpServerTool(Name = "recaudo_por_mes")]
    [Description("Indicador: pagos de cuotas CONFIRMADOS por mes, en pesos, de los ultimos N meses (incluye el mes en curso). Usala para 'como va el recaudo' o un widget de recaudo.")]
    public static async Task<IndicadorResultado> RecaudoPorMes(PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Cuantos meses (1 a 24). Por defecto 6.")] int meses = 6, CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return IndicadorResultado.Error(SinTenant);
        if (!await AsistenteCarteraTools.PuedeAsync(http, roles, ModuloCodigo.Presupuesto, AccionPermiso.Ver, ct)) return SinPermiso("el recaudo");
        meses = Math.Clamp(meses, 1, 24);
        var hoy = AsistenteConsultaTools.HoyColombia();
        var inicio = new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(1 - meses);
        var desde = new DateTimeOffset(inicio.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(-5)).ToUniversalTime();
        var pagos = await db.PagosCuotas.AsNoTracking().Where(p => p.Estado == EstadoPago.Confirmado && p.FechaPago != null && p.FechaPago >= desde)
            .Select(p => new { p.FechaPago, p.Monto }).ToListAsync(ct);
        var porMes = pagos.GroupBy(p => { var f = p.FechaPago!.Value.ToOffset(TimeSpan.FromHours(-5)); return (f.Year, f.Month); }).ToDictionary(g => g.Key, g => g.Sum(p => p.Monto));
        var serie = Enumerable.Range(0, meses).Select(i => inicio.AddMonths(i))
            .Select(m => new IndicadorPunto(Mes(m, meses > 6), porMes.GetValueOrDefault((m.Year, m.Month)))).ToList();
        return new IndicadorResultado(true, $"Recaudo de {meses} mes(es).", "moneda", "Mes", "Recaudo", serie,
            new IndicadorKpi(serie[^1].Valor, "recaudado este mes"), "Pagos confirmados; el mes actual va en curso");
    }

    private static string Mes(DateOnly m, bool conAnio)
    {
        var t = m.ToString("MMM", Co).TrimEnd('.');
        return char.ToUpper(t[0], Co) + t[1..] + (conAnio ? " " + m.ToString("yy", Co) : "");
    }

    [McpServerTool(Name = "pqrsd_por_estado")]
    [Description("Indicador: cuantas PQRSD hay en cada estado. Las abiertas (Recibida, En gestion) se cuentan TODAS, sin importar la fecha; las respondidas y cerradas, solo las radicadas en los ultimos N dias.")]
    public static async Task<IndicadorResultado> PqrsdPorEstado(PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Rango para las respondidas y cerradas: radicadas en los ultimos N dias (1 a 730). Por defecto 90.")] int dias = 90, CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return IndicadorResultado.Error(SinTenant);
        if (!await AsistenteCarteraTools.PuedeAsync(http, roles, ModuloCodigo.Pqrs, AccionPermiso.Ver, ct)) return SinPermiso("las PQRSD");
        dias = Math.Clamp(dias, 1, 730);
        var desde = DateTimeOffset.UtcNow.AddDays(-dias);
        var n = await db.PqrsdExpedientes.AsNoTracking().Where(p => p.Estado == EstadoPqrsd.Recibida || p.Estado == EstadoPqrsd.EnGestion || p.CreatedAt >= desde).GroupBy(p => p.Estado).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N, ct);
        var nombres = new (EstadoPqrsd E, string T)[]
        {
            (EstadoPqrsd.Recibida, "Recibida"), (EstadoPqrsd.EnGestion, "En gesti\u00f3n"), (EstadoPqrsd.Respondida, "Respondida"),
            (EstadoPqrsd.Cerrada, "Cerrada"), (EstadoPqrsd.ViaInternaAgotada, "V\u00eda interna agotada"),
        };
        var serie = nombres.Where(x => x.E != EstadoPqrsd.ViaInternaAgotada || n.ContainsKey(x.E)).Select(x => new IndicadorPunto(x.T, n.GetValueOrDefault(x.E))).ToList();
        var abiertas = n.GetValueOrDefault(EstadoPqrsd.Recibida) + n.GetValueOrDefault(EstadoPqrsd.EnGestion);
        return new IndicadorResultado(true, $"{abiertas} PQRSD sin responder. Respondidas y cerradas: solo las radicadas en los \u00faltimos {dias} d\u00edas.", "numero", "Estado", "PQRSD", serie,
            new IndicadorKpi(abiertas, "sin responder"), $"Abiertas: todas. Respondidas y cerradas: \u00faltimos {dias} d\u00edas");
    }

    [McpServerTool(Name = "tareas_por_responsable")]
    [Description("Indicador: cuantas tareas ABIERTAS tiene cada responsable (y cuantas sin asignar), de mayor a menor, y cuantas estan vencidas en total.")]
    public static async Task<IndicadorResultado> TareasPorResponsable(PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http, CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return IndicadorResultado.Error(SinTenant);
        if (!await AsistenteCarteraTools.PuedeAsync(http, roles, ModuloCodigo.Tareas, AccionPermiso.Ver, ct)) return SinPermiso("las tareas");
        var hoy = AsistenteConsultaTools.HoyColombia();
        // Mismo criterio de "abierta" que listar_tareas.
        var filas = await db.Tareas.AsNoTracking().Where(t => !t.Eliminada && !t.Cerrada && (t.Estado == null || !t.Estado.EsTerminal))
            .Select(t => new { t.AsignadoPersonaId, Nombre = t.AsignadoPersona == null ? null : (t.AsignadoPersona.Nombres + " " + t.AsignadoPersona.Apellidos).Trim(), t.FechaVencimiento }).ToListAsync(ct);
        var grupos = filas.GroupBy(f => f.AsignadoPersonaId).Select(g => new IndicadorPunto(g.Key is null ? "Sin asignar" : g.First().Nombre ?? "Sin nombre", g.Count()))
            .OrderByDescending(p => p.Valor).ThenBy(p => p.Etiqueta, StringComparer.Create(Co, true)).ToList();
        if (grupos.Count > 12) grupos = grupos.Take(11).Append(new IndicadorPunto($"Otros ({grupos.Count - 11})", grupos.Skip(11).Sum(p => p.Valor))).ToList();
        var vencidas = filas.Count(f => f.FechaVencimiento is { } v && v < hoy);
        return new IndicadorResultado(true, $"{filas.Count} tareas abiertas, {vencidas} vencidas.", "numero", "Responsable", "Tareas", grupos,
            new IndicadorKpi(filas.Count, "tareas abiertas"), vencidas == 0 ? "Ninguna vencida" : $"{vencidas} vencida(s)");
    }

    [McpServerTool(Name = "mora_por_rango")]
    [Description("Indicador: saldo de cartera en mora por rango de dias (0-30, 31-60, 61-90, mas de 90) y el total. Para el detalle por unidad usa cartera_en_mora.")]
    public static async Task<IndicadorResultado> MoraPorRango(ICarteraService cartera, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http, CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return IndicadorResultado.Error(SinTenant);
        if (!await AsistenteCarteraTools.PuedeAsync(http, roles, ModuloCodigo.Cartera, AccionPermiso.Ver, ct)) return SinPermiso("la Cartera");
        var u = (await cartera.GetTableroAsync(ct)).UnidadesEnMora;
        decimal Suma(int desde, int hasta) => u.Where(x => x.DiasMora >= desde && x.DiasMora <= hasta).Sum(x => x.SaldoTotal);
        var serie = new[]
        {
            new IndicadorPunto("0 a 30 d\u00edas", Suma(int.MinValue, 30)), new IndicadorPunto("31 a 60 d\u00edas", Suma(31, 60)),
            new IndicadorPunto("61 a 90 d\u00edas", Suma(61, 90)), new IndicadorPunto("M\u00e1s de 90 d\u00edas", Suma(91, int.MaxValue)),
        };
        return new IndicadorResultado(true, $"{u.Count} unidad(es) en mora.", "moneda", "Mora", "Saldo", serie,
            new IndicadorKpi(serie.Sum(s => s.Valor), u.Count == 1 ? "1 unidad en mora" : $"{u.Count} unidades en mora"), "Capital m\u00e1s intereses");
    }

    [McpServerTool(Name = "vencimientos_por_plazo")]
    [Description("Indicador: cuantos contratos y polizas vencen en 30, de 31 a 60 y de 61 a 90 dias, y cuantos ya vencieron. Incluye solo lo que el rol de quien pregunta puede ver.")]
    public static async Task<IndicadorResultado> VencimientosPorPlazo(PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http, CancellationToken ct = default)
    {
        if (tenant.CurrentTenantId is null) return IndicadorResultado.Error(SinTenant);
        var verContratos = await AsistenteCarteraTools.PuedeAsync(http, roles, ModuloCodigo.MiCopropiedad, AccionPermiso.Ver, ct);
        var verPolizas = await AsistenteCarteraTools.PuedeAsync(http, roles, ModuloCodigo.Seguros, AccionPermiso.Ver, ct);
        if (!verContratos && !verPolizas) return SinPermiso("los contratos ni las p\u00f3lizas");
        var hoy = AsistenteConsultaTools.HoyColombia();
        var limite = hoy.AddDays(90);
        var fechas = new List<DateOnly>();
        if (verContratos)
            fechas.AddRange(await db.ContratosServicio.AsNoTracking().Where(c => c.FechaFin != null && c.FechaFin <= limite && c.Estado != EstadoContrato.Cancelado).Select(c => c.FechaFin!.Value).ToListAsync(ct));
        if (verPolizas) fechas.AddRange(await db.Polizas.AsNoTracking().Where(p => p.FechaFin != null && p.FechaFin <= limite).Select(p => p.FechaFin!.Value).ToListAsync(ct));
        int Entre(int a, int b) => fechas.Count(f => f.DayNumber - hoy.DayNumber >= a && f.DayNumber - hoy.DayNumber <= b);
        var serie = new[]
        {
            new IndicadorPunto("Ya vencidos", fechas.Count(f => f < hoy)), new IndicadorPunto("En 30 d\u00edas", Entre(0, 30)),
            new IndicadorPunto("De 31 a 60", Entre(31, 60)), new IndicadorPunto("De 61 a 90", Entre(61, 90)),
        };
        return new IndicadorResultado(true, $"{Entre(0, 90)} vencen en los pr\u00f3ximos 90 d\u00edas.", "numero", "Plazo", "Vencen", serie,
            new IndicadorKpi(Entre(0, 30), "vencen en 30 d\u00edas o menos"), verContratos && verPolizas ? "Contratos y p\u00f3lizas" : verContratos ? "Solo contratos (tu rol no ve Seguros)" : "Solo p\u00f3lizas (tu rol no ve Contratos)");
    }
}
