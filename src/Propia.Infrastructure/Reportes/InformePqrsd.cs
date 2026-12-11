using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Porteria;
using Propia.Application.Reportes;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Pqrsd;

namespace Propia.Infrastructure.Reportes;

/// <summary>
/// Los reportes de PQRSD en formato legible. No llevan nombres de solicitantes ni unidades: se comparten con el consejo
/// y hay casos con identidad reservada.
/// </summary>
public sealed class InformePqrsd
{
    private static readonly CultureInfo Co = new("es-CO");
    private readonly PropiaDbContext _db;
    private readonly ICalendarioHabilService _calendario;

    public InformePqrsd(PropiaDbContext db, ICalendarioHabilService calendario)
    {
        _db = db;
        _calendario = calendario;
    }

    private sealed record Caso(string Radicado, string Tipo, int Plazo, string Categoria, EstadoPqrsd Estado, bool Archivado,
        DateOnly Desde, DateOnly Vence, DateOnly? Respondido, bool EsFelicitacion, string Texto, string? Responsable);

    public async Task<InformeDto> ConstruirAsync(string clave, DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var casos = await CasosAsync(desde, hasta, ct);
        return clave switch
        {
            "pqrsd.tiempos_respuesta" => Tiempos(casos, await _calendario.FestivosAsync(ct)),
            "pqrsd.por_categoria" => PorCategoria(casos),
            "pqrsd.felicitaciones" => Felicitaciones(casos),
            _ => Resumen(casos, await _calendario.FestivosAsync(ct))
        };
    }

    private async Task<List<Caso>> CasosAsync(DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var colombia = TimeSpan.FromHours(-5);
        var ini = new DateTimeOffset(desde.ToDateTime(TimeOnly.MinValue), colombia).ToUniversalTime();
        var fin = new DateTimeOffset(hasta.AddDays(1).ToDateTime(TimeOnly.MinValue), colombia).ToUniversalTime();
        var filas = await _db.PqrsdExpedientes.AsNoTracking()
            .Where(x => x.CreatedAt >= ini && x.CreatedAt < fin)
            .OrderBy(x => x.CreatedAt)
            .Select(x => new
            {
                x.NumeroRadicado,
                x.Tipo,
                TipoNombre = x.TipoConfig != null ? x.TipoConfig.Nombre : null,
                Plazo = x.TipoConfig != null ? x.TipoConfig.DiasHabiles : 0,
                Categoria = x.Categoria!.Nombre,
                x.Estado,
                x.Archivado,
                x.CreatedAt,
                x.FechaRecibido,
                x.FechaVencimiento,
                x.RespuestaAdminAt,
                x.FechaCierre,
                x.Descripcion,
                x.AsignadoPersonaId
            }).ToListAsync(ct);

        var ids = filas.Where(x => x.AsignadoPersonaId != null).Select(x => x.AsignadoPersonaId!.Value).Distinct().ToList();
        var nombres = await _db.Personas.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, Nombre = p.Nombres + " " + p.Apellidos }).ToDictionaryAsync(p => p.Id, p => p.Nombre.Trim(), ct);

        return filas.Select(x => new Caso(x.NumeroRadicado, x.TipoNombre ?? PqrsdService.TipoNombreBase(x.Tipo), x.Plazo, x.Categoria,
            x.Estado, x.Archivado, x.FechaRecibido ?? PorteriaFechas.DiaColombia(x.CreatedAt), x.FechaVencimiento,
            x.RespuestaAdminAt is { } r ? PorteriaFechas.DiaColombia(r) : null, x.Tipo == TipoPqrsd.Felicitacion, x.Descripcion,
            x.AsignadoPersonaId is { } a ? nombres.GetValueOrDefault(a) : null)).ToList();
    }

    private static bool Cerrado(Caso c) => c.Estado is EstadoPqrsd.Cerrada or EstadoPqrsd.ViaInternaAgotada;
    private static bool SinResponder(Caso c) => !c.Archivado && c.Estado is EstadoPqrsd.Recibida or EstadoPqrsd.EnGestion;
    private static bool Vencido(Caso c, DateOnly hoy) => SinResponder(c) && c.Vence < hoy;
    private static string N(int n) => n.ToString("N0", Co);
    private static string Fecha(DateOnly d) => d.ToString("d MMM yyyy", Co);
    private static string Casos(int n) => n == 1 ? "1 caso" : $"{N(n)} casos";
    private static string Dias(double d) => Math.Round(d, 1).ToString("0.#", Co);
    private static string TextoDias(double d) => d < 1 ? "Menos de 1 d\u00eda" : d < 1.05 ? "1 d\u00eda" : $"{Dias(d)} d\u00edas";
    private static string Pct(int parte, int total) => total == 0 ? "-" : $"{Math.Round(100.0 * parte / total):0}%";

    private static InformeDto Resumen(List<Caso> casos, IReadOnlySet<DateOnly> festivos)
    {
        var hoy = PorteriaFechas.HoyColombia();
        var vencidos = casos.Where(c => Vencido(c, hoy)).OrderBy(c => c.Vence).ToList();
        var sin = casos.Count(SinResponder);
        var medidos = casos.Where(c => c.Respondido is not null).ToList();
        var frase = casos.Count == 0 ? "No se radicaron casos en este per\u00edodo."
            : $"Se radicaron {Casos(casos.Count)}. " + (vencidos.Count == 0 ? "Ninguno est\u00e1 vencido sin responder."
                : vencidos.Count == 1 ? "Hay 1 vencido sin responder." : $"Hay {N(vencidos.Count)} vencidos sin responder.");
        return new InformeDto("Resumen de PQRSD", frase,
            new List<InformeCifraDto>
            {
                new("Recibidas", N(casos.Count)),
                new("Sin responder", N(sin), vencidos.Count > 0 ? $"{N(vencidos.Count)} con el plazo vencido" : null),
                new("Respondidas", N(casos.Count(c => c.Estado == EstadoPqrsd.Respondida)), "esperan cierre"),
                new("Cerradas", N(casos.Count(Cerrado))),
                new("Tiempo de respuesta", medidos.Count == 0 ? "-" : TextoDias(medidos.Average(c => Habiles(c, festivos))), "d\u00edas h\u00e1biles, en promedio")
            },
            new List<InformeTablaDto>
            {
                new("Por tipo", new[] { "Tipo", "Recibidas", "Sin responder", "Vencidas", "Respondidas", "Cerradas" }, new[] { 1, 2, 3, 4, 5 },
                    Grupos(casos, c => c.Tipo).Select(g => Fila(g.Key, N(g.Count()), N(g.Count(SinResponder)), N(g.Count(c => Vencido(c, hoy))),
                        N(g.Count(c => c.Estado == EstadoPqrsd.Respondida)), N(g.Count(Cerrado)))).ToList(),
                    "Sin casos en este per\u00edodo."),
                new("Vencidas sin responder", new[] { "Radicado", "Tipo", "Categor\u00eda", "Recibida", "Venci\u00f3", "Responsable" }, Array.Empty<int>(),
                    vencidos.Select(c => Fila(c.Radicado, c.Tipo, c.Categoria, Fecha(c.Desde), Fecha(c.Vence), c.Responsable ?? "Sin asignar")).ToList(),
                    "Ning\u00fan caso est\u00e1 vencido.")
            });
    }

    private static InformeDto Tiempos(List<Caso> casos, IReadOnlySet<DateOnly> festivos)
    {
        var resp = casos.Where(c => c.Respondido is not null).ToList();
        var aTiempo = resp.Count(ATiempo);
        var frase = resp.Count == 0 ? "A\u00fan no hay casos respondidos en este per\u00edodo."
            : $"De {Casos(resp.Count)} con respuesta, {N(aTiempo)} se {(aTiempo == 1 ? "respondi\u00f3" : "respondieron")} a tiempo.";
        return new InformeDto("Tiempos de respuesta", frase,
            new List<InformeCifraDto>
            {
                new("Respondidas", N(resp.Count)),
                new("A tiempo", Pct(aTiempo, resp.Count)),
                new("Promedio", resp.Count == 0 ? "-" : TextoDias(resp.Average(c => Habiles(c, festivos))), "d\u00edas h\u00e1biles"),
                new("La m\u00e1s demorada", resp.Count == 0 ? "-" : TextoDias(resp.Max(c => Habiles(c, festivos))), "d\u00edas h\u00e1biles")
            },
            new List<InformeTablaDto>
            {
                new("Por tipo", new[] { "Tipo", "Respondidas", "Promedio (d\u00edas h\u00e1biles)", "Plazo (d\u00edas h\u00e1biles)", "A tiempo", "Tarde" }, new[] { 1, 2, 3, 4, 5 },
                    Grupos(resp, c => c.Tipo).Select(g => Fila(g.Key, N(g.Count()), Dias(g.Average(c => Habiles(c, festivos))),
                        g.Max(c => c.Plazo) is > 0 and var p ? N(p) : "-", N(g.Count(ATiempo)), N(g.Count(c => !ATiempo(c))))).ToList(),
                    "A\u00fan no hay casos respondidos."),
                new("Respondidas tarde", new[] { "Radicado", "Tipo", "Venc\u00eda", "Se respondi\u00f3", "Responsable" }, Array.Empty<int>(),
                    resp.Where(c => !ATiempo(c)).Select(c => Fila(c.Radicado, c.Tipo, Fecha(c.Vence), Fecha(c.Respondido!.Value), c.Responsable ?? "Sin asignar")).ToList(),
                    "Ninguna se respondi\u00f3 tarde.")
            });
    }

    private static InformeDto PorCategoria(List<Caso> casos)
    {
        var cat = Grupos(casos, c => c.Categoria).ToList();
        var frase = cat.Count == 0 ? "No se radicaron casos en este per\u00edodo."
            : $"Lo que m\u00e1s llega es \u00ab{cat[0].Key}\u00bb: {N(cat[0].Count())} de {Casos(casos.Count)}.";
        return new InformeDto("PQRSD por categor\u00eda", frase,
            new List<InformeCifraDto> { new("Recibidas", N(casos.Count)), new("Categor\u00edas con casos", N(cat.Count)) },
            new List<InformeTablaDto>
            {
                new("Por categor\u00eda", new[] { "Categor\u00eda", "Casos", "Porcentaje", "Sin responder" }, new[] { 1, 2, 3 },
                    cat.Select(g => Fila(g.Key, N(g.Count()), Pct(g.Count(), casos.Count), N(g.Count(SinResponder)))).ToList(), "Sin casos en este per\u00edodo."),
                new("Por tipo", new[] { "Tipo", "Casos", "Porcentaje", "Sin responder" }, new[] { 1, 2, 3 },
                    Grupos(casos, c => c.Tipo).Select(g => Fila(g.Key, N(g.Count()), Pct(g.Count(), casos.Count), N(g.Count(SinResponder)))).ToList(), "Sin casos en este per\u00edodo.")
            });
    }

    private static InformeDto Felicitaciones(List<Caso> casos)
    {
        var f = casos.Where(c => c.EsFelicitacion).ToList();
        return new InformeDto("Felicitaciones recibidas",
            f.Count == 0 ? "No llegaron felicitaciones en este per\u00edodo." : f.Count == 1 ? "Lleg\u00f3 1 felicitaci\u00f3n." : $"Llegaron {N(f.Count)} felicitaciones.",
            new List<InformeCifraDto> { new("Felicitaciones", N(f.Count)), new("Del total de casos", Pct(f.Count, casos.Count)) },
            new List<InformeTablaDto>
            {
                new("Lo que dijeron", new[] { "Radicado", "Fecha", "Categor\u00eda", "Mensaje" }, Array.Empty<int>(),
                    f.Select(c => Fila(c.Radicado, Fecha(c.Desde), c.Categoria, c.Texto.Length > 220 ? c.Texto[..220].TrimEnd() + "..." : c.Texto)).ToList(),
                    "Sin felicitaciones en este per\u00edodo.")
            });
    }

    private static IEnumerable<IGrouping<string, Caso>> Grupos(IEnumerable<Caso> casos, Func<Caso, string> por)
        => casos.GroupBy(por).OrderByDescending(g => g.Count()).ThenBy(g => g.Key);
    private static bool ATiempo(Caso c) => c.Respondido <= c.Vence;
    private static int Habiles(Caso c, IReadOnlySet<DateOnly> festivos) => Math.Max(0, PqrsdService.ContarDiasHabilesEntre(c.Desde, c.Respondido!.Value, festivos));
    private static IReadOnlyList<string> Fila(params string[] celdas) => celdas;
}
