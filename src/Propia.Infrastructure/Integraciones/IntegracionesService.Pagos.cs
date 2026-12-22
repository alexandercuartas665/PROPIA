using Microsoft.EntityFrameworkCore;
using Propia.Application.Integraciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Integraciones;

/// <summary>Pagos que trajo una integracion: solo al confirmarlos se registra el pago y baja la deuda.</summary>
public sealed partial class IntegracionesService
{
    private const int ClaveBloqueoPagos = 20261222;

    public async Task<IReadOnlyList<PagoPorConfirmarDto>> PagosPorConfirmarAsync(CancellationToken ct = default)
        => await _db.PagosPorConfirmar.AsNoTracking().Where(p => p.Estado == "Pendiente").OrderBy(p => p.Fecha).ThenBy(p => p.CreatedAt).Take(300)
            .Select(p => new PagoPorConfirmarDto(p.Id, p.Integracion!.Nombre, p.Fecha, p.Referencia, p.Descripcion, p.Valor, p.UnidadPrivadaId, p.UnidadPrivada!.Numero,
                _db.CarteraUnidades.Where(c => c.UnidadPrivadaId == p.UnidadPrivadaId).Select(c => (decimal?)c.SaldoCapital).FirstOrDefault()))
            .ToListAsync(ct);

    public async Task<ConfirmarPagoResultadoDto?> ConfirmarPagoAsync(Guid usuarioId, Guid pagoId, Guid? unidadId, CancellationToken ct = default)
    {
        var previo = await _db.PagosPorConfirmar.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pagoId, ct);
        if (previo is null) return null;
        var destino = unidadId ?? previo.UnidadPrivadaId ?? throw new InvalidOperationException("Elige la unidad a la que corresponde el pago.");
        var unidad = await _db.UnidadesPrivadas.AsNoTracking().FirstOrDefaultAsync(u => u.Id == destino, ct) ?? throw new InvalidOperationException("Esa unidad no existe en esta copropiedad.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        // Dos pagos de la misma unidad se aplican uno detras del otro; el mismo pago, una sola vez.
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0}, hashtext({1}))", new object[] { ClaveBloqueoPagos, destino.ToString() }, ct);
        var ahora = DateTimeOffset.UtcNow;
        var tomado = await _db.PagosPorConfirmar.Where(p => p.Id == pagoId && p.Estado == "Pendiente")
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Estado, "Confirmado").SetProperty(p => p.UnidadPrivadaId, destino)
                .SetProperty(p => p.ResueltoPorUsuarioId, usuarioId).SetProperty(p => p.ResueltoAt, ahora), ct);
        if (tomado == 0) throw new InvalidOperationException("Ese pago ya fue confirmado o descartado.");

        await _cartera.SincronizarDesdePresupuestoAsync(ct);   // que las cuotas liquidadas hoy tambien cuenten
        var deudas = await _db.DeudaDetalles.Where(d => d.UnidadPrivadaId == destino && d.CapitalPendiente > 0 && d.Estado != EstadoDeudaDetalle.Pagado && d.Estado != EstadoDeudaDetalle.Condonado)
            .OrderBy(d => d.Periodo).ToListAsync(ct);
        var resto = previo.Valor;
        PagoCuota Pago(decimal monto, Guid? liquidacion, string notas) => new()
        {
            UnidadPrivadaId = destino, LiquidacionUnidadId = liquidacion, Tipo = liquidacion is null ? TipoPago.Abono : TipoPago.CuotaOrdinaria, Canal = CanalPago.ManualConsignacion,
            Monto = monto, ReferenciaExterna = previo.Referencia, FechaPago = new DateTimeOffset(previo.Fecha.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            Estado = EstadoPago.Confirmado, RegistradoPor = usuarioId, Notas = notas,
        };
        foreach (var d in deudas)
        {
            if (resto <= 0) break;
            var aplicar = Math.Min(d.CapitalPendiente, resto);
            resto -= aplicar;
            d.CapitalPendiente -= aplicar;
            d.Estado = d.CapitalPendiente <= 0 ? EstadoDeudaDetalle.Pagado : EstadoDeudaDetalle.Parcial;
            d.UpdatedAt = ahora;
            if (d.CapitalPendiente <= 0)
            {
                var lu = await _db.LiquidacionUnidades.FirstAsync(l => l.Id == d.LiquidacionUnidadId, ct);
                lu.EstadoPago = EstadoPagoLiquidacion.Pagado;
            }
            _db.PagosCuotas.Add(Pago(aplicar, d.LiquidacionUnidadId, "Tra\u00eddo por una integraci\u00f3n y confirmado en Cartera."));
        }
        if (resto > 0) _db.PagosCuotas.Add(Pago(resto, null, "Excedente sin aplicar: el pago fue mayor que la deuda."));
        _db.CarteraHistorial.Add(new CarteraHistorial
        {
            UnidadPrivadaId = destino, TipoEvento = TipoEventoCartera.PagoRegistrado, RealizadoPorUsuarioId = usuarioId, OcurridoAt = ahora,
            Descripcion = $"Pago de {previo.Valor.ToString("N0", Cop)} con referencia {previo.Referencia} del {previo.Fecha:yyyy-MM-dd}." + (resto > 0 ? $" Excedente sin aplicar: {resto.ToString("N0", Cop)}." : ""),
        });
        await _db.SaveChangesAsync(ct);
        await _cartera.SincronizarDesdePresupuestoAsync(ct);   // recalcula el saldo de la unidad
        await tx.CommitAsync(ct);

        var saldo = await _db.CarteraUnidades.AsNoTracking().Where(c => c.UnidadPrivadaId == destino).Select(c => (decimal?)c.SaldoCapital).FirstOrDefaultAsync(ct) ?? 0;
        return new ConfirmarPagoResultadoDto(unidad.Numero, previo.Valor - resto, resto, saldo);
    }

    public async Task<bool> DescartarPagoAsync(Guid usuarioId, Guid pagoId, string? motivo, CancellationToken ct = default)
    {
        var m = Texto(motivo ?? "", 250, "el motivo");
        var ahora = DateTimeOffset.UtcNow;
        return await _db.PagosPorConfirmar.Where(p => p.Id == pagoId && p.Estado == "Pendiente")
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Estado, "Descartado").SetProperty(p => p.Motivo, m)
                .SetProperty(p => p.ResueltoPorUsuarioId, usuarioId).SetProperty(p => p.ResueltoAt, ahora), ct) > 0;
    }
}
