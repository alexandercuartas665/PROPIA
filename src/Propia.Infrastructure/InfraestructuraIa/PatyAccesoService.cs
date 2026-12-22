using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.InfraestructuraIa;

/// <summary>Quien tiene a Paty (plan + ajuste de la copropiedad), su tope mensual de tokens y el reporte de consumo.</summary>
public sealed class PatyAccesoService : IPatyAccesoService
{
    /// <summary>Lo que dice el plan vigente sobre Paty.</summary>
    internal sealed record PlanPaty(string Nombre, bool Incluye, long? Tope);

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;

    public PatyAccesoService(PropiaDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    /// <summary>Plan vigente por copropiedad: su suscripcion mas reciente o, si no tiene, la de su organizacion. Sin entrada = sin plan.</summary>
    internal static async Task<Dictionary<Guid, PlanPaty>> PlanesAsync(PropiaDbContext db, IReadOnlyCollection<(Guid Id, Guid? OrganizacionId)> tenants, CancellationToken ct)
    {
        var ids = tenants.Select(t => t.Id).ToList();
        var orgs = tenants.Where(t => t.OrganizacionId != null).Select(t => t.OrganizacionId!.Value).Distinct().ToList();
        var subs = await db.Suscripciones.AsNoTracking()
            .Where(s => s.Estado != EstadoSuscripcion.Cancelada && s.Estado != EstadoSuscripcion.Archivada
                && ((s.CopropiedadId != null && ids.Contains(s.CopropiedadId.Value)) || (s.OrganizacionId != null && orgs.Contains(s.OrganizacionId.Value))))
            .OrderByDescending(s => s.FechaInicio).ThenByDescending(s => s.CreatedAt)
            .Select(s => new { s.CopropiedadId, s.OrganizacionId, s.Plan!.Nombre, s.Plan.IncluyePaty, s.Plan.LimiteTokensPatyMensual }).ToListAsync(ct);
        var r = new Dictionary<Guid, PlanPaty>();
        foreach (var t in tenants)
            if ((subs.FirstOrDefault(s => s.CopropiedadId == t.Id) ?? subs.FirstOrDefault(s => t.OrganizacionId != null && s.OrganizacionId == t.OrganizacionId)) is { } s)
                r[t.Id] = new PlanPaty(s.Nombre, s.IncluyePaty, s.LimiteTokensPatyMensual);
        return r;
    }

    private async Task<(bool Incluida, long? Tope)> EstadoAsync(CancellationToken ct)
    {
        if (_tenant.CurrentTenantId is not Guid id) return (false, null);
        var t = await _db.Tenants.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.OrganizacionId, x.AccesoPaty }).FirstOrDefaultAsync(ct);
        if (t is null) return (false, null);
        var plan = (await PlanesAsync(_db, new[] { (id, t.OrganizacionId) }, ct)).GetValueOrDefault(id);
        return (PatyAcceso.Incluida(t.AccesoPaty, plan?.Incluye), plan?.Tope);
    }

    public async Task<bool> IncluidaAsync(CancellationToken ct = default) => (await EstadoAsync(ct)).Incluida;

    public async Task<string?> MotivoBloqueoAsync(CancellationToken ct = default)
    {
        var (incluida, tope) = await EstadoAsync(ct);
        if (!incluida) return PatyAcceso.NoIncluida;
        if (tope is not long max) return null;
        var hoy = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5));
        var (desde, hasta) = PatyAcceso.Mes(hoy.Year, hoy.Month);
        var usados = await _db.AiUsageLogs.AsNoTracking().Where(l => PatyAcceso.Origenes.Contains(l.Source) && l.CreatedAt >= desde && l.CreatedAt < hasta)
            .SumAsync(l => (long)l.InputTokens + l.OutputTokens, ct);
        return usados >= max ? PatyAcceso.TopeAgotado(max, hasta) : null;
    }

    // =============================== Super Admin ===============================

    public async Task<PatyConsumoDto> ConsumoAsync(int anio, int mes, CancellationToken ct = default)
    {
        if (anio is < 2020 or > 2100 || mes is < 1 or > 12) throw new InvalidOperationException("El mes no es v\u00e1lido.");
        var (desde, hasta) = PatyAcceso.Mes(anio, mes);
        var tenants = await _db.Tenants.AsNoTracking().OrderBy(t => t.Nombre).Select(t => new { t.Id, t.Nombre, t.OrganizacionId, t.AccesoPaty }).ToListAsync(ct);
        var planes = await PlanesAsync(_db, tenants.Select(t => (t.Id, t.OrganizacionId)).ToList(), ct);

        // ai_usage_logs tiene RLS: se recorre cada copropiedad fijando su tenant, y al final se deja el que habia.
        var filas = new List<PatyConsumoFilaDto>();
        var previo = _tenant.CurrentTenantId;
        try
        {
            foreach (var t in tenants)
            {
                _tenant.SetTenant(t.Id);
                await _db.Database.CloseConnectionAsync();
                var uso = await _db.AiUsageLogs.AsNoTracking()
                    .Where(l => l.TenantId == t.Id && PatyAcceso.Origenes.Contains(l.Source) && l.CreatedAt >= desde && l.CreatedAt < hasta)
                    .GroupBy(l => l.Source)
                    .Select(g => new { Origen = g.Key, N = g.Count(), Ent = g.Sum(x => (long)x.InputTokens), Sal = g.Sum(x => (long)x.OutputTokens), Usd = g.Sum(x => x.EstimatedCostUsd), Ultimo = g.Max(x => x.CreatedAt) })
                    .ToListAsync(ct);
                var pag = uso.FirstOrDefault(u => u.Origen == IaOrigen.AsistentePaty);
                var can = uso.FirstOrDefault(u => u.Origen == IaOrigen.AsistenteCanal);
                var plan = planes.GetValueOrDefault(t.Id);
                filas.Add(new PatyConsumoFilaDto(t.Id, t.Nombre, plan?.Nombre, t.AccesoPaty, PatyAcceso.Incluida(t.AccesoPaty, plan?.Incluye), plan?.Tope,
                    pag?.N ?? 0, (pag?.Ent ?? 0) + (pag?.Sal ?? 0), can?.N ?? 0, (can?.Ent ?? 0) + (can?.Sal ?? 0),
                    uso.Sum(u => u.Ent), uso.Sum(u => u.Sal), uso.Sum(u => u.Usd), uso.Count == 0 ? null : uso.Max(u => u.Ultimo)));
            }
        }
        finally
        {
            if (previo is Guid p) _tenant.SetTenant(p); else _tenant.Clear();
            await _db.Database.CloseConnectionAsync();
        }
        return new PatyConsumoDto(anio, mes, filas.OrderByDescending(f => f.Tokens).ThenBy(f => f.Copropiedad).ToList());
    }

    public async Task<byte[]> ConsumoExcelAsync(int anio, int mes, CancellationToken ct = default)
    {
        var d = await ConsumoAsync(anio, mes, ct);
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet($"Paty {anio}-{mes:00}");
        string[] cols = { "Copropiedad", "Plan", "Paty", "Consultas p\u00e1gina y panel", "Tokens p\u00e1gina y panel", "Consultas Canales", "Tokens Canales", "Tokens entrada", "Tokens salida", "Tokens total",
            "Tope mensual", "% del tope", "Costo estimado USD", "\u00daltimo uso" };
        for (var c = 0; c < cols.Length; c++) ws.Cell(1, c + 1).Value = cols[c];
        ws.Row(1).Style.Font.Bold = true;
        var n = 2;
        foreach (var f in d.Filas)
        {
            ws.Cell(n, 1).SetValue(f.Copropiedad);
            ws.Cell(n, 2).SetValue(f.Plan ?? "Sin plan");
            ws.Cell(n, 3).SetValue(f.Incluida ? "Encendida" : "Apagada");
            ws.Cell(n, 4).Value = f.ConsultasPagina;
            ws.Cell(n, 5).Value = f.TokensPagina;
            ws.Cell(n, 6).Value = f.ConsultasCanales;
            ws.Cell(n, 7).Value = f.TokensCanales;
            ws.Cell(n, 8).Value = f.TokensEntrada;
            ws.Cell(n, 9).Value = f.TokensSalida;
            ws.Cell(n, 10).Value = f.Tokens;
            if (f.Tope is long t)
            {
                ws.Cell(n, 11).Value = t;
                ws.Cell(n, 12).Value = Math.Round((double)f.Tokens / t, 4);
            }
            ws.Cell(n, 13).Value = f.CostoUsd;
            if (f.UltimoUso is DateTimeOffset u) ws.Cell(n, 14).Value = u.ToOffset(TimeSpan.FromHours(-5)).DateTime;
            n++;
        }
        ws.Columns(4, 11).Style.NumberFormat.Format = "#,##0";
        ws.Column(12).Style.NumberFormat.Format = "0%";
        ws.Column(13).Style.NumberFormat.Format = "0.0000";
        ws.Column(14).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
