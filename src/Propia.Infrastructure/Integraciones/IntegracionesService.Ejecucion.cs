using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Documentos;
using Propia.Application.Integraciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Pqrsd;

namespace Propia.Infrastructure.Integraciones;

/// <summary>Prueba en seco y ejecucion de verdad (job IntegracionesJob).</summary>
public sealed partial class IntegracionesService
{
    private const int MaxFilas = 1000;
    private const int MaxIntentos = 5;
    private const int FallosParaPausar = 5;
    private static readonly int[] EsperaMinutos = { 2, 10, 60, 360 };

    /// <summary>Un movimiento ya leido. Problema = por que no se puede usar (null = legible).</summary>
    private sealed record Movimiento(string Clave, DateOnly Fecha, string Referencia, string? Descripcion, decimal Valor, string? Problema);

    // =============================== prueba en seco ===============================

    public async Task<IntegracionDto?> ProbarAsync(IntegracionActor actor, Guid id, CancellationToken ct = default)
    {
        var i = await Visibles(actor).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null || IntegracionesCatalogo.Caso(i.Caso) is not { } caso) return null;
        if (i.Estado is not (IntegracionEstado.Borrador or IntegracionEstado.Probada or IntegracionEstado.Pausada))
            throw new InvalidOperationException(i.Estado == IntegracionEstado.Activa ? "Est\u00e1 activa. P\u00e1usala para probarla." : "Est\u00e1 pendiente de aprobaci\u00f3n.");
        await ExigirDominioAsync(i, ct);

        var p = caso.Entrada ? await ProbarEntradaAsync(i, ct) : await ProbarSalidaAsync(i, ct);
        i.PruebaJson = JsonSerializer.Serialize(p, Json);
        if (i.Estado != IntegracionEstado.Pausada)
            (i.Estado, i.ProbadaAt) = (p.Ok ? IntegracionEstado.Probada : IntegracionEstado.Borrador, p.Ok ? p.Fecha : null);
        _db.IntegracionEjecuciones.Add(new IntegracionEjecucion
        {
            IntegracionId = i.Id, EsPrueba = true, Estado = p.Ok ? "Ok" : "Error", Registros = p.Registros, Correctos = p.Correctos,
            Detalle = Cortar(p.Mensaje, 500), DuracionMs = p.Ms, Intentos = 1,
        });
        await _db.SaveChangesAsync(ct);
        return await ObtenerAsync(actor, id, ct);
    }

    /// <summary>Trae y cruza, pero no guarda ningun pago. La muestra no incluye la descripcion (puede traer nombres).</summary>
    private async Task<IntegracionPruebaDto> ProbarEntradaAsync(Integracion i, CancellationToken ct)
    {
        string[] columnas = { "Fecha", "Referencia", "Valor", "Unidad" };
        var r = await _cliente.LlamarAsync(i, null, "", ct);
        if (!r.Ok) return Prueba(false, r.Error!, columnas, new(), 0, 0, r.Ms);
        var (movs, error) = Leer(i, r.Cuerpo);
        if (error is not null) return Prueba(false, error, columnas, new(), 0, 0, r.Ms);
        if (movs.Count == 0) return Prueba(false, "El otro sistema respondi\u00f3, pero sin pagos. Prueba con un rango de fechas que s\u00ed tenga.", columnas, new(), 0, 0, r.Ms);

        var unidades = await UnidadesPorReferenciaAsync(ct);
        var filas = movs.Select(m =>
        {
            var u = m.Problema is null ? unidades.GetValueOrDefault(Normal(m.Referencia)) : default;
            return new IntegracionPruebaFila(
                new[] { m.Fecha == default ? "-" : m.Fecha.ToString("yyyy-MM-dd"), Cortar(m.Referencia, 40), m.Valor == 0 ? "-" : m.Valor.ToString("N0", Cop), u.Numero ?? "-" },
                m.Problema is null && u.Numero is not null, m.Problema ?? (u.Numero is null ? "Ninguna unidad tiene esa referencia" : "Coincide"));
        }).ToList();
        var legibles = movs.Count(m => m.Problema is null);
        var bien = filas.Count(f => f.Ok);
        var msg = legibles == 0 ? "Ning\u00fan registro se pudo leer. Revisa los nombres de los campos."
            : $"{bien} de {movs.Count} pagos coinciden con una unidad. No se guard\u00f3 nada en PROPIA." + (bien < legibles ? " Los que no coinciden quedar\u00edan sin identificar para que elijas la unidad." : "");
        return Prueba(legibles > 0, msg, columnas, filas.Take(10).ToList(), movs.Count, bien, r.Ms);
    }

    /// <summary>Manda un ejemplo inventado: ni un dato de la copropiedad.</summary>
    private async Task<IntegracionPruebaDto> ProbarSalidaAsync(Integracion i, CancellationToken ct)
    {
        var hoy = Hoy();
        var datos = new Dictionary<string, string?>
        {
            ["radicado"] = "PRUEBA-0001", ["tipo"] = "Petici\u00f3n", ["estado"] = "Recibida", ["unidad"] = "000",
            ["radicada"] = hoy.ToString("yyyy-MM-dd"), ["vence"] = hoy.AddDays(15).ToString("yyyy-MM-dd"),
        };
        var r = await _cliente.LlamarAsync(i, Cuerpo(i, datos, true), Guid.NewGuid().ToString(), ct);
        var campos = IntegracionesCatalogo.Caso(i.Caso)!.Campos;
        var mapeo = Mapeo(i);
        var filas = campos.Where(c => !string.IsNullOrWhiteSpace(mapeo.GetValueOrDefault(c.Nombre)))
            .Select(c => new IntegracionPruebaFila(new[] { c.Etiqueta, mapeo[c.Nombre], datos[c.Nombre] ?? "" }, r.Ok, r.Ok ? "Enviado" : "No lleg\u00f3")).ToList();
        return Prueba(r.Ok, r.Ok ? $"El otro sistema recibi\u00f3 el ejemplo (c\u00f3digo {r.Codigo}). Los datos son inventados." : r.Error!, new[] { "Campo", "Nombre en el otro sistema", "Ejemplo" }, filas, 1, r.Ok ? 1 : 0, r.Ms);
    }

    private static IntegracionPruebaDto Prueba(bool ok, string msg, string[] columnas, List<IntegracionPruebaFila> filas, int registros, int correctos, int ms)
        => new(ok, msg, columnas, filas, registros, correctos, ms, DateTimeOffset.UtcNow);

    // =============================== lectura y cruce ===============================

    private static readonly System.Globalization.CultureInfo Cop = System.Globalization.CultureInfo.GetCultureInfo("es-CO");
    private static DateOnly Hoy() => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).DateTime);

    /// <summary>Referencia comparable: solo letras y numeros, sin ceros a la izquierda.</summary>
    private static string Normal(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant().TrimStart('0');

    /// <summary>Referencia -> unidad. Si dos unidades comparten la referencia no se adivina: queda sin identificar.</summary>
    private async Task<Dictionary<string, (Guid Id, string? Numero)>> UnidadesPorReferenciaAsync(CancellationToken ct)
        => (await _db.UnidadesPrivadas.AsNoTracking().Where(u => u.ReferenciaPago != null && u.ReferenciaPago != "").Select(u => new { u.Id, u.Numero, u.ReferenciaPago }).ToListAsync(ct))
            .GroupBy(u => Normal(u.ReferenciaPago)).Where(g => g.Key.Length > 0 && g.Count() == 1).ToDictionary(g => g.Key, g => (g.First().Id, (string?)g.First().Numero));

    private static (List<Movimiento> Movs, string? Error) Leer(Integracion i, string cuerpo)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(cuerpo); } catch (JsonException) { return (new(), "El otro sistema no respondi\u00f3 en formato JSON."); }
        using (doc)
        {
            var lista = Ruta(doc.RootElement, i.RutaDatos);
            if (lista is not { ValueKind: JsonValueKind.Array } arr)
            {
                var pistas = doc.RootElement.ValueKind == JsonValueKind.Object
                    ? doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object).Select(p => Cortar(p.Name, 40)).Take(5).ToList() : new();
                return (new(), "No encontr\u00e9 la lista de pagos en la respuesta. Indica en qu\u00e9 campo viene" + (pistas.Count > 0 ? $" (la respuesta trae: {string.Join(", ", pistas)})." : "."));
            }
            var m = Mapeo(i);
            var movs = new List<Movimiento>();
            var vistos = new Dictionary<string, int>();
            foreach (var e in arr.EnumerateArray().Take(MaxFilas))
            {
                var refe = Cortar(Valor(e, m.GetValueOrDefault("referencia"))?.Trim() ?? "", 100);
                var desc = Valor(e, m.GetValueOrDefault("descripcion"))?.Trim();
                var fecha = NormalizadorDocumental.Fecha(Valor(e, m.GetValueOrDefault("fecha")));
                var (valor, negativo) = Dinero(Ruta(e, m.GetValueOrDefault("valor")));
                if (negativo) continue;   // salidas de la cuenta: no son pagos de residentes
                var problema = valor is null or 0 ? "No se pudo leer el valor" : fecha is null ? "No se pudo leer la fecha" : fecha > Hoy().AddDays(1) ? "La fecha es futura" : Normal(refe).Length == 0 ? "No trae referencia" : null;
                var idExt = Valor(e, m.GetValueOrDefault("id"))?.Trim();
                string clave;
                if (!string.IsNullOrEmpty(idExt)) clave = idExt.Length <= 100 ? "id:" + idExt : "h:" + Huella256(idExt);
                else
                {
                    // Sin identificador propio: dos pagos iguales el mismo dia son dos pagos, no uno repetido.
                    var baseClave = $"{fecha:yyyy-MM-dd}|{refe}|{valor}|{desc}";
                    vistos[baseClave] = vistos.GetValueOrDefault(baseClave) + 1;
                    clave = "h:" + Huella256(baseClave + "|" + vistos[baseClave]);
                }
                movs.Add(new Movimiento(clave, fecha ?? default, refe, desc is { Length: > 0 } ? Cortar(desc, 300) : null, valor ?? 0, problema));
            }
            return (movs, null);
        }
    }

    private static string Huella256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    private static JsonElement? Ruta(JsonElement e, string? ruta)
    {
        if (string.IsNullOrWhiteSpace(ruta)) return e;
        foreach (var parte in ruta.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(parte, out var hijo)) return null;
            e = hijo;
        }
        return e;
    }

    private static string? Valor(JsonElement e, string? ruta)
        => string.IsNullOrWhiteSpace(ruta) ? null : Ruta(e, ruta) is { } v ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null } : null;

    private static (decimal? Valor, bool Negativo) Dinero(JsonElement? e)
    {
        if (e is { ValueKind: JsonValueKind.Number } n) return n.TryGetDecimal(out var d) ? (Math.Round(Math.Abs(d), 2), d < 0) : (null, false);
        if (e is not { ValueKind: JsonValueKind.String } t) return (null, false);
        var s = t.GetString()!.Trim();
        return (NormalizadorDocumental.Monto(s), s.StartsWith('-') || s.StartsWith("$-") || s.StartsWith("$ -") || (s.StartsWith('(') && s.EndsWith(')')));
    }

    // =============================== ejecucion ===============================

    public async Task<(int Enviados, int Recibidos, int Errores)> ProcesarPendientesAsync(CancellationToken ct = default)
    {
        int enviados = 0, recibidos = 0, errores = 0;
        var activas = await _db.Integraciones.AsNoTracking().Where(i => i.Estado == IntegracionEstado.Activa).Select(i => new { i.Id, i.Caso }).ToListAsync(ct);
        // Sin Paty nadie podria verlas ni pausarlas: quedan quietas hasta que vuelva.
        if (activas.Count > 0 && _paty is not null && !await _paty.IncluidaAsync(ct)) return (0, 0, 0);
        foreach (var a in activas)
        {
            try
            {
                if (IntegracionesCatalogo.Caso(a.Caso) is not { } caso) continue;
                if (caso.Entrada) { var (n, mal) = await RecibirAsync(a.Id, ct); recibidos += n; if (mal) errores++; }
                else { var (n, mal) = await EnviarAsync(a.Id, ct); enviados += n; if (mal) errores++; }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { errores++; _log.LogError(ex, "Integraciones: fallo la ejecucion de {Id}.", a.Id); }
            finally { _db.ChangeTracker.Clear(); }
        }
        return (enviados, recibidos, errores);
    }

    private async Task<(int, bool)> RecibirAsync(Guid id, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        // Turno atomico: con dos procesos corriendo jobs solo uno se lleva la consulta.
        var turno = await _db.Integraciones.Where(x => x.Id == id && x.Estado == IntegracionEstado.Activa && x.ProximaAt != null && x.ProximaAt <= ahora)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximaAt, x => ahora.AddMinutes(x.FrecuenciaMinutos)), ct);
        if (turno == 0) return (0, false);
        var i = await _db.Integraciones.FirstAsync(x => x.Id == id, ct);

        var error = await DominioPermitidoAsync(i, ct);
        var ms = 0;
        var movs = new List<Movimiento>();
        if (error is null)
        {
            var r = await _cliente.LlamarAsync(i, null, "", ct);
            ms = r.Ms;
            error = r.Error;
            if (r.Ok) (movs, error) = Leer(i, r.Cuerpo);
        }
        if (error is not null)
        {
            i.FallosSeguidos++;
            i.ProximaAt = ahora.AddMinutes(Math.Min(i.FrecuenciaMinutos, EsperaMinutos[Math.Min(i.FallosSeguidos, EsperaMinutos.Length) - 1]));
            await CerrarAsync(i, new IntegracionEjecucion { IntegracionId = id, Estado = "Error", Detalle = Cortar(error, 500), DuracionMs = ms, Intentos = i.FallosSeguidos }, ct);
            return (0, true);
        }

        var buenos = movs.Where(m => m.Problema is null).GroupBy(m => m.Clave).Select(g => g.First()).ToList();
        var claves = buenos.Select(m => m.Clave).ToList();
        var ya = (await _db.PagosPorConfirmar.AsNoTracking().Where(p => p.IntegracionId == id && claves.Contains(p.ClaveExterna)).Select(p => p.ClaveExterna).ToListAsync(ct)).ToHashSet();
        var unidades = await UnidadesPorReferenciaAsync(ct);
        var nuevos = buenos.Where(m => !ya.Contains(m.Clave)).Select(m => new PagoPorConfirmar
        {
            IntegracionId = id, ClaveExterna = m.Clave, Fecha = m.Fecha, Referencia = m.Referencia, Descripcion = m.Descripcion, Valor = m.Valor,
            UnidadPrivadaId = unidades.TryGetValue(Normal(m.Referencia), out var u) ? u.Id : null,
        }).ToList();
        _db.PagosPorConfirmar.AddRange(nuevos);
        var malos = movs.Count - movs.Count(m => m.Problema is null);
        (i.FallosSeguidos, i.UltimaEjecucionAt) = (0, ahora);
        await CerrarAsync(i, new IntegracionEjecucion
        {
            IntegracionId = id, Estado = "Ok", Registros = movs.Count, Correctos = nuevos.Count, DuracionMs = ms, Intentos = 1,
            Detalle = $"{nuevos.Count} pagos nuevos por confirmar, {buenos.Count - nuevos.Count} ya estaban" + (malos > 0 ? $", {malos} no se pudieron leer." : "."),
        }, ct);
        if (nuevos.Count > 0)
            await AvisarAdministradoresAsync(i, $"{nuevos.Count} pagos por confirmar", $"\u00ab{i.Nombre}\u00bb trajo {nuevos.Count} pagos nuevos. Conf\u00edrmalos en Cartera: los saldos no cambian hasta entonces.", ct);
        return (nuevos.Count, false);
    }

    private async Task<(int, bool)> EnviarAsync(Guid id, CancellationToken ct)
    {
        var i = await _db.Integraciones.FirstAsync(x => x.Id == id, ct);
        var ahora = DateTimeOffset.UtcNow;

        // 1. Encolar lo radicado desde que se activo. El indice unico evita dos avisos del mismo caso.
        var nuevas = await _db.PqrsdExpedientes.AsNoTracking()
            .Where(e => e.CreatedAt >= i.ActivadaAt && !_db.IntegracionEjecuciones.Any(x => x.IntegracionId == id && x.EntidadId == e.Id))
            .OrderBy(e => e.CreatedAt).Select(e => e.Id).Take(50).ToListAsync(ct);
        if (nuevas.Count > 0)
        {
            // Se guardan juntas (misma CreatedAt): el orden de radicacion queda en la hora del intento.
            var filas = nuevas.Select((e, n) => new IntegracionEjecucion { IntegracionId = id, EntidadId = e, Registros = 1, ProximoIntentoAt = ahora.AddMilliseconds(n - nuevas.Count) }).ToList();
            _db.IntegracionEjecuciones.AddRange(filas);
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { foreach (var f in filas) _db.Entry(f).State = EntityState.Detached; return (0, false); }   // otro proceso ya las encolo
            foreach (var f in filas) _db.Entry(f).State = EntityState.Detached;
        }

        // 2. Enviar. Al primer fallo se corta la ronda: si el otro sistema esta caido no se espera por cada caso.
        var pendientes = await _db.IntegracionEjecuciones.AsNoTracking()
            .Where(x => x.IntegracionId == id && !x.EsPrueba && x.Estado == "Pendiente" && x.ProximoIntentoAt <= ahora).OrderBy(x => x.CreatedAt).ThenBy(x => x.ProximoIntentoAt).Select(x => x.Id).Take(20).ToListAsync(ct);
        var bien = 0;
        foreach (var pid in pendientes)
        {
            var reserva = DateTimeOffset.UtcNow;
            if (await _db.IntegracionEjecuciones.Where(x => x.Id == pid && x.Estado == "Pendiente" && x.ProximoIntentoAt <= reserva)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProximoIntentoAt, reserva.AddMinutes(10)).SetProperty(x => x.Intentos, x => x.Intentos + 1), ct) == 0) continue;
            var fila = await _db.IntegracionEjecuciones.FirstAsync(x => x.Id == pid, ct);
            var e = await _db.PqrsdExpedientes.AsNoTracking().Include(x => x.TipoConfig).FirstOrDefaultAsync(x => x.Id == fila.EntidadId, ct);
            if (e is null) { (fila.Estado, fila.Detalle) = ("Error", "La PQRSD ya no existe."); await _db.SaveChangesAsync(ct); continue; }

            var error = await DominioPermitidoAsync(i, ct);
            var ms = 0;
            if (error is null)
            {
                var r = await _cliente.LlamarAsync(i, Cuerpo(i, await DatosPqrsdAsync(e, ct), false), fila.Id.ToString(), ct);
                (error, ms) = (r.Error, r.Ms);
            }
            fila.DuracionMs = ms;
            if (error is null)
            {
                (fila.Estado, fila.Correctos, fila.Detalle, fila.ProximoIntentoAt) = ("Ok", 1, $"Aviso de {e.NumeroRadicado} enviado.", null);
                (i.FallosSeguidos, i.UltimaEjecucionAt) = (0, DateTimeOffset.UtcNow);
                await _db.SaveChangesAsync(ct);
                bien++;
                continue;
            }
            fila.Detalle = Cortar($"{e.NumeroRadicado}: {error}", 500);
            if (fila.Intentos >= MaxIntentos) { (fila.Estado, fila.ProximoIntentoAt) = ("Error", null); i.FallosSeguidos++; }
            else fila.ProximoIntentoAt = DateTimeOffset.UtcNow.AddMinutes(EsperaMinutos[fila.Intentos - 1]);
            await CerrarAsync(i, null, ct);
            return (bien, true);
        }
        return (bien, false);
    }

    private async Task<string?> DominioPermitidoAsync(Integracion i, CancellationToken ct)
    {
        try { await ExigirDominioAsync(i, ct); return null; } catch (InvalidOperationException ex) { return ex.Message; }
    }

    /// <summary>Guarda la bitacora y, si ya fallo muchas veces seguidas, la pausa y avisa.</summary>
    private async Task CerrarAsync(Integracion i, IntegracionEjecucion? fila, CancellationToken ct)
    {
        if (fila is not null) _db.IntegracionEjecuciones.Add(fila);
        var pausar = i.FallosSeguidos >= FallosParaPausar && i.Estado == IntegracionEstado.Activa;
        if (pausar) (i.Estado, i.ProximaAt, i.MotivoEstado) = (IntegracionEstado.Pausada, null, $"Se paus\u00f3 sola despu\u00e9s de {i.FallosSeguidos} fallos seguidos.");
        await _db.SaveChangesAsync(ct);
        if (pausar) await AvisarAdministradoresAsync(i, $"Integraci\u00f3n en pausa: {i.Nombre}", $"\u00ab{i.Nombre}\u00bb fall\u00f3 {i.FallosSeguidos} veces seguidas y qued\u00f3 en pausa. Rev\u00edsala en Paty > Artefactos.", ct);
    }

    /// <summary>Lo unico que sale de una PQRSD: sin nombre, documento, contacto ni texto. Con reserva de identidad, sin unidad.</summary>
    private async Task<Dictionary<string, string?>> DatosPqrsdAsync(PqrsdExpediente e, CancellationToken ct)
    {
        var unidad = e.IdentidadReservada || e.UnidadPrivadaId is null ? null
            : await _db.UnidadesPrivadas.AsNoTracking().Where(u => u.Id == e.UnidadPrivadaId).Select(u => u.Numero).FirstOrDefaultAsync(ct);
        return new Dictionary<string, string?>
        {
            ["radicado"] = e.NumeroRadicado,
            ["tipo"] = e.TipoConfig?.Nombre ?? PqrsdService.TipoNombreBase(e.Tipo),
            ["estado"] = e.Estado switch { EstadoPqrsd.EnGestion => "En gesti\u00f3n", EstadoPqrsd.ViaInternaAgotada => "V\u00eda interna agotada", var x => x.ToString() },
            ["unidad"] = unidad,
            ["radicada"] = e.CreatedAt.ToOffset(TimeSpan.FromHours(-5)).ToString("yyyy-MM-dd"),
            ["vence"] = e.FechaVencimiento.ToString("yyyy-MM-dd"),
        };
    }

    private static string Cuerpo(Integracion i, Dictionary<string, string?> datos, bool prueba)
    {
        var mapeo = Mapeo(i);
        var campos = new Dictionary<string, string?>();
        foreach (var (k, v) in datos)
            if (mapeo.GetValueOrDefault(k) is { Length: > 0 } nombre) campos[nombre] = v;
        return JsonSerializer.Serialize(new { evento = "pqrsd.radicada", prueba, datos = campos }, Json);
    }
}
