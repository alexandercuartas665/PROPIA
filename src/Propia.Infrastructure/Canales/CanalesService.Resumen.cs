using Microsoft.EntityFrameworkCore;
using Propia.Application.Canales;
using Propia.Domain.Entities;
using Propia.Domain.Enums;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales, Fase 3: RESUMEN DIARIO sin IA (decision de Alex 2026-12-06). Una tarjeta "Resumen del canal" por dia
/// en cada canal con actividad desde el ultimo resumen, calculada con los datos: actividad del equipo, estado del
/// registro (Caso) o de la consulta (Inteligente: registros por grupo, vencidos, proximos a vencer, hilos activos).
/// El resumen redactado con IA sigue a pedido en el menu +. Lo corre el job CanalesResumenDiario por copropiedad.
/// </summary>
public partial class CanalesService : ICanalesResumenService
{
    public async Task<int> PublicarResumenesAsync(DateTimeOffset ahora, CancellationToken ct)
    {
        var hoy = ahora.ToOffset(ColombiaOffset).Date;
        var canales = await _db.Canales.Where(c => !c.Archivado).ToListAsync(ct);
        var n = 0;
        foreach (var c in canales)
        {
            if (c.UltimoResumenAt is { } ur && ur.ToOffset(ColombiaOffset).Date >= hoy) continue;
            var desde = c.UltimoResumenAt ?? DateTimeOffset.MinValue;
            var actividad = await _db.CanalMensajes.AsNoTracking()
                .Where(m => m.CanalId == c.Id && m.Tipo != TipoMensajeCanal.Resumen && m.CreatedAt > desde)
                .Select(m => new { m.Tipo, m.Hilo, m.AutorPersonaId, m.Texto, m.CreatedAt }).ToListAsync(ct);
            if (actividad.Count == 0) continue;

            var puntos = new List<string>();
            var mensajes = actividad.Where(m => m.Tipo == TipoMensajeCanal.Normal).ToList();
            var hitos = actividad.Where(m => m.Tipo == TipoMensajeCanal.Hito).ToList();
            var personas = mensajes.Select(m => m.AutorPersonaId).Distinct().Count();

            if (c.Tipo == TipoCanal.Caso && c.AnclaModulo is { } am && c.AnclaRegistroId is { } ar)
            {
                var reg = (await RegistrosAsync(am, null, ar, ct)).FirstOrDefault();
                if (reg is not null)
                    puntos.Add($"{CanalModuloAncla.Etiqueta(am)} {reg.Codigo}: {reg.Sub ?? "sin estado"}.");
            }
            else if (c.Tipo == TipoCanal.Consulta)
            {
                var regs = await RegistrosFuenteAsync(c, null, ct);
                int abiertos = regs.Count(r => r.Grupo == "abierto"), curso = regs.Count(r => r.Grupo == "curso"), ok = regs.Count(r => r.Grupo == "ok");
                puntos.Add($"{regs.Count} {(regs.Count == 1 ? "registro" : "registros")} en la consulta \u00b7 {abiertos} abiertos, {curso} en curso, {ok} cerrados.");
                var vencidos = regs.Where(r => r.DiasVence is < 0).ToList();
                if (vencidos.Count > 0)
                    puntos.Add($"Vencidos: {Lista(vencidos.Select(r => r.Codigo))}.");
                var proximos = regs.Where(r => r.DiasVence is >= 0 and <= 3).OrderBy(r => r.DiasVence).ToList();
                if (proximos.Count > 0)
                    puntos.Add($"Vencen en los pr\u00f3ximos 3 d\u00edas: {Lista(proximos.Select(r => r.Codigo))}.");
                var porId = regs.ToDictionary(r => r.Id.ToString());
                var activos = actividad.Where(m => m.Hilo != CanalMensaje.HiloGeneral).Select(m => m.Hilo).Distinct()
                    .Select(h => porId.TryGetValue(h, out var r) ? r.Codigo : null).Where(x => x != null).ToList();
                if (activos.Count > 0)
                    puntos.Add($"Hilos con actividad: {Lista(activos!)}.");
            }

            if (mensajes.Count > 0 || hitos.Count > 0)
                puntos.Add($"{mensajes.Count} {(mensajes.Count == 1 ? "mensaje" : "mensajes")} de {personas} {(personas == 1 ? "integrante" : "integrantes")} \u00b7 {hitos.Count} {(hitos.Count == 1 ? "hito" : "hitos")} desde el \u00faltimo resumen.");
            var ultimoHito = hitos.OrderByDescending(h => h.CreatedAt).FirstOrDefault();
            if (ultimoHito is not null && c.Tipo != TipoCanal.Tema)
                puntos.Add($"\u00daltimo hito: {Corto(ultimoHito.Texto, 160)}");

            var msg = new CanalMensaje
            {
                TenantId = c.TenantId,
                CanalId = c.Id,
                Tipo = TipoMensajeCanal.Resumen,
                Texto = Corto(string.Join("\n", puntos), 3900),
                Icono = "fi-rr-bolt",
                Via = ViaCanal.App,
            };
            _db.CanalMensajes.Add(msg);
            c.UltimoResumenAt = ahora;
            c.UltimoMensajeAt = ahora;
            n++;
        }
        if (n > 0) await _db.SaveChangesAsync(ct);
        return n;
    }

    private static string Lista(IEnumerable<string> codigos)
    {
        var l = codigos.ToList();
        return l.Count <= 4 ? string.Join(", ", l) : string.Join(", ", l.Take(4)) + $" y {l.Count - 4} m\u00e1s";
    }
}
