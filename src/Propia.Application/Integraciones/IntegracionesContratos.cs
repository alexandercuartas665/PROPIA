using System.Text.Json;
using System.Text.RegularExpressions;
using Propia.Domain.Enums;

namespace Propia.Application.Integraciones;

public static class IntegracionEstado
{
    public const string Borrador = "Borrador";
    public const string Probada = "Probada";
    public const string PendienteAprobacion = "PendienteAprobacion";
    public const string Activa = "Activa";
    public const string Pausada = "Pausada";
}

public static class IntegracionAuth
{
    public const string Ninguna = "Ninguna";
    public const string Bearer = "Bearer";
    public const string ApiKey = "ApiKey";
    public const string Basic = "Basic";
    /// <summary>Solo salida: firma HMAC-SHA256 del cuerpo.</summary>
    public const string Hmac = "Hmac";
}

/// <summary>Campo de PROPIA que participa en el mapeo. PorDefecto = como suele llamarse en el otro sistema.</summary>
public sealed record IntegracionCampo(string Nombre, string Etiqueta, bool Obligatorio, string PorDefecto);

/// <summary>Lo que una integracion sabe hacer. El codigo define cada caso: ni el modelo ni el usuario inventan otros.</summary>
public sealed record IntegracionCaso(string Clave, string Titulo, bool Entrada, string Modulo, string PermisoModulo, AccionPermiso PermisoAccion, string Icono,
    string Efecto, string Disparador, IReadOnlyList<string> Auth, IReadOnlyList<IntegracionCampo> Campos);

/// <summary>Borrador que propuso el modelo.</summary>
public sealed record IntegracionBloque(string Caso, string Nombre, string Sistema, string? Url, string? Metodo, string? Auth, string? Cabecera, string? Ruta,
    IReadOnlyDictionary<string, string> Mapeo, int? FrecuenciaMinutos = null, bool EsVersion = false);

public static partial class IntegracionesCatalogo
{
    public const string PagosBanco = "pagos_banco";
    public const string PqrsdRadicada = "pqrsd_radicada";
    public const int MinFrecuencia = 60;
    public const int MaxFrecuencia = 7 * 24 * 60;

    public static readonly IReadOnlyList<IntegracionCaso> Casos = new[]
    {
        new IntegracionCaso(PagosBanco, "Pagos del banco \u2192 Cartera", true, "Cartera", ModuloCodigo.Cartera, AccionPermiso.Editar, "fi-rr-bank",
            "Trae los pagos y los cruza con la unidad por la referencia. Quedan \u00abpor confirmar\u00bb en Cartera: ning\u00fan saldo cambia hasta que alguien los confirme.",
            "Programada", new[] { IntegracionAuth.Bearer, IntegracionAuth.ApiKey, IntegracionAuth.Basic, IntegracionAuth.Ninguna },
            new[]
            {
                new IntegracionCampo("referencia", "Referencia de pago", true, "referencia"), new IntegracionCampo("valor", "Valor", true, "valor"),
                new IntegracionCampo("fecha", "Fecha del pago", true, "fecha"), new IntegracionCampo("id", "Identificador del movimiento", false, "id"),
                new IntegracionCampo("descripcion", "Descripci\u00f3n", false, "descripcion"),
            }),
        new IntegracionCaso(PqrsdRadicada, "PQRSD radicada \u2192 otro sistema", false, "PQRSD", ModuloCodigo.Pqrs, AccionPermiso.Editar, "fi-rr-plug-connection",
            "Avisa al otro sistema cada PQRSD nueva. Nunca env\u00eda nombre, documento, contacto ni el texto del residente; si pidi\u00f3 reserva de identidad, tampoco la unidad.",
            "Al radicar una PQRSD (en 2 minutos o menos)", new[] { IntegracionAuth.Hmac, IntegracionAuth.Bearer, IntegracionAuth.ApiKey, IntegracionAuth.Ninguna },
            new[]
            {
                new IntegracionCampo("radicado", "N\u00famero de radicado", true, "radicado"), new IntegracionCampo("tipo", "Tipo", false, "tipo"),
                new IntegracionCampo("estado", "Estado", false, "estado"), new IntegracionCampo("unidad", "Unidad", false, "unidad"),
                new IntegracionCampo("radicada", "Fecha de radicaci\u00f3n", false, "radicada"), new IntegracionCampo("vence", "Fecha l\u00edmite", false, "vence"),
            }),
    };

    public static IntegracionCaso? Caso(string? clave) => Casos.FirstOrDefault(c => c.Clave.Equals(clave?.Trim(), StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"\[INTEGRACION\b([^\]]*)\](.*?)\[/INTEGRACION\s*\]", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Bloque();
    [GeneratedRegex("(\\w+)\\s*=\\s*[\"\u201c\u201d]([^\"\u201c\u201d]*)[\"\u201c\u201d]")]
    private static partial Regex Atributo();

    /// <summary>[INTEGRACION caso="..." nombre="..." sistema="..." url="..." metodo="..." auth="..." ruta="..."]{mapeo}[/INTEGRACION].
    /// invalido = el caso no existe.</summary>
    public static IntegracionBloque? Extraer(ref string texto, out bool invalido)
    {
        invalido = false;
        var m = Bloque().Match(texto);
        if (!m.Success) return null;
        texto = (texto[..m.Index].TrimEnd() + "\n\n" + texto[(m.Index + m.Length)..].TrimStart()).Trim();
        var a = Atributo().Matches(m.Groups[1].Value).GroupBy(x => x.Groups[1].Value.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Groups[2].Value.Trim());
        if (Caso(a.GetValueOrDefault("caso")) is not { } caso) { invalido = true; return null; }
        var mapeo = new Dictionary<string, string>();
        try
        {
            using var d = JsonDocument.Parse(string.IsNullOrWhiteSpace(m.Groups[2].Value) ? "{}" : m.Groups[2].Value);
            if (d.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in d.RootElement.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) mapeo[p.Name] = p.Value.GetString()!;
        }
        catch (JsonException) { }
        string? V(string k) => a.GetValueOrDefault(k) is { Length: > 0 } v ? v : null;
        return new IntegracionBloque(caso.Clave, V("nombre") ?? caso.Titulo, V("sistema") ?? "Otro sistema", V("url"), V("metodo"), V("auth"), V("cabecera"), V("ruta"), mapeo,
            int.TryParse(V("cada"), out var cada) ? cada : null, string.Equals(V("accion"), "version", StringComparison.OrdinalIgnoreCase));
    }
}

// ------------------------------------------------------------------ DTOs

public sealed record IntegracionTarjetaDto(Guid Id, string Nombre, string Icono, string Estado);

/// <summary>Resultado de la prueba en seco. Cada fila termina con su resultado (Ok + mensaje).</summary>
public sealed record IntegracionPruebaFila(IReadOnlyList<string> Celdas, bool Ok, string Resultado);
public sealed record IntegracionPruebaDto(bool Ok, string Mensaje, IReadOnlyList<string> Columnas, IReadOnlyList<IntegracionPruebaFila> Filas, int Registros, int Correctos, int Ms, DateTimeOffset Fecha);

public sealed record IntegracionEjecucionDto(DateTimeOffset Fecha, bool EsPrueba, string Estado, int Registros, int Correctos, string? Detalle, int Ms, int Intentos);

/// <summary>TieneSecreto dice si hay credencial guardada; la credencial nunca viaja. DominioAutorizado = se puede llamar a esa URL.</summary>
public sealed record IntegracionDto(Guid Id, string Caso, string Nombre, string Sistema, bool Entrada, string Modulo, string Icono, string Efecto, string Disparador,
    string Metodo, string Url, string? Dominio, bool DominioAutorizado, string AuthTipo, string? AuthCabecera, bool TieneSecreto, IReadOnlyList<string> AuthPosibles,
    IReadOnlyList<IntegracionCampo> Campos, IReadOnlyDictionary<string, string> Mapeo, string? RutaDatos, int FrecuenciaMinutos,
    string Estado, string? MotivoEstado, IntegracionPruebaDto? Prueba, DateTimeOffset? UltimaEjecucionAt, DateTimeOffset? ProximaAt, Guid? ConversacionId,
    bool PuedeAprobar, bool PuedeEditar, IReadOnlyList<IntegracionEjecucionDto> Ejecuciones);

/// <summary>PUT es MERGE. Cambiar algo de la conexion devuelve la integracion a Borrador. Secreto solo se recibe, nunca se devuelve.</summary>
public sealed record GuardarIntegracionRequest(string? Nombre = null, string? Sistema = null, string? Metodo = null, string? Url = null, string? AuthTipo = null,
    string? AuthCabecera = null, string? Secreto = null, IReadOnlyDictionary<string, string>? Mapeo = null, string? RutaDatos = null, int? FrecuenciaMinutos = null);

public sealed record MotivoIntegracionRequest(string? Motivo);

public sealed record PagoPorConfirmarDto(Guid Id, string Origen, DateOnly Fecha, string Referencia, string? Descripcion, decimal Valor, Guid? UnidadId, string? Unidad, decimal? DeudaUnidad);
public sealed record ConfirmarPagoRequest(Guid? UnidadId);
public sealed record ConfirmarPagoResultadoDto(string Unidad, decimal Aplicado, decimal Excedente, decimal SaldoCapital);

/// <summary>Quien actua: su permiso ya lo resolvio el controlador.</summary>
public sealed record IntegracionActor(Guid UsuarioId, bool EsAdministrador, IReadOnlySet<string> CasosPermitidos);

public interface IIntegracionesService
{
    Task<IReadOnlyList<IntegracionDto>> ListarAsync(IntegracionActor actor, CancellationToken ct = default);
    Task<IntegracionDto?> ObtenerAsync(IntegracionActor actor, Guid id, CancellationToken ct = default);
    /// <summary>Borrador que propuso Paty. Con EsVersion ajusta el abierto (si sigue siendo un borrador del usuario); si no, crea otro.</summary>
    Task<IntegracionTarjetaDto> GuardarBorradorAsync(Guid usuarioId, Guid? conversacionId, IntegracionBloque bloque, Guid? abierto = null, CancellationToken ct = default);
    Task<IReadOnlyList<IntegracionTarjetaDto>> TarjetasAsync(Guid conversacionId, CancellationToken ct = default);
    /// <summary>La integracion abierta en el panel, como texto para el modelo: nunca incluye la credencial.</summary>
    Task<string?> TextoAbiertaAsync(Guid usuarioId, Guid id, CancellationToken ct = default);
    Task<IntegracionDto?> GuardarAsync(IntegracionActor actor, Guid id, GuardarIntegracionRequest req, CancellationToken ct = default);
    /// <summary>Prueba EN SECO: la entrada trae y cruza sin guardar nada en PROPIA; la salida manda un ejemplo inventado.</summary>
    Task<IntegracionDto?> ProbarAsync(IntegracionActor actor, Guid id, CancellationToken ct = default);
    Task<IntegracionDto?> SolicitarActivacionAsync(IntegracionActor actor, Guid id, CancellationToken ct = default);
    Task<IntegracionDto?> AprobarAsync(IntegracionActor actor, Guid id, CancellationToken ct = default);
    Task<IntegracionDto?> RechazarAsync(IntegracionActor actor, Guid id, string? motivo, CancellationToken ct = default);
    Task<IntegracionDto?> PausarAsync(IntegracionActor actor, Guid id, string? motivo, CancellationToken ct = default);
    Task<bool> EliminarAsync(IntegracionActor actor, Guid id, CancellationToken ct = default);
    Task<bool> AutorizarDominioAsync(IntegracionActor actor, string? dominio, CancellationToken ct = default);

    /// <summary>Job: encola y envia los avisos pendientes y corre las consultas que ya tocan, en la copropiedad activa.</summary>
    Task<(int Enviados, int Recibidos, int Errores)> ProcesarPendientesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<PagoPorConfirmarDto>> PagosPorConfirmarAsync(CancellationToken ct = default);
    Task<ConfirmarPagoResultadoDto?> ConfirmarPagoAsync(Guid usuarioId, Guid pagoId, Guid? unidadId, CancellationToken ct = default);
    Task<bool> DescartarPagoAsync(Guid usuarioId, Guid pagoId, string? motivo, CancellationToken ct = default);
}
