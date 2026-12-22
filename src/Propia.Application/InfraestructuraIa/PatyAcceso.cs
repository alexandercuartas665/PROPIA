using Propia.Domain.Enums;

namespace Propia.Application.InfraestructuraIa;

/// <summary>Reglas de quien tiene a Paty y cuanto puede gastar. Las decide el Super Admin (Planes y Copropiedades).</summary>
public static class PatyAcceso
{
    public const string Codigo = "paty_no_incluida";
    public const string NoIncluida = "Paty no est\u00e1 incluida en esta copropiedad. Escr\u00edbele a PROPIA para activarla.";

    /// <summary>Lo que se cuenta como consumo de Paty: su pagina y panel, y las menciones @Paty en Canales.</summary>
    public static readonly string[] Origenes = { IaOrigen.AsistentePaty, IaOrigen.AsistenteCanal };

    /// <summary>Paty SIEMPRE usa este proveedor (decision de Alex, 2026-12-22), diga lo que diga el agente que la respalda:
    /// de el toma instrucciones y herramientas. El agente conserva su proveedor para lo demas (WhatsApp, fotos, audios).</summary>
    public const AiProvider Proveedor = AiProvider.DeepSeek;

    /// <summary>El ajuste de la copropiedad manda sobre el plan; sin plan vigente, incluida.</summary>
    public static bool Incluida(AccesoPaty acceso, bool? planIncluye) => acceso switch
    {
        AccesoPaty.Encendida => true,
        AccesoPaty.Apagada => false,
        _ => planIncluye ?? true,
    };

    /// <summary>Mes calendario en hora de Colombia: [desde, hasta).</summary>
    public static (DateTimeOffset Desde, DateTimeOffset Hasta) Mes(int anio, int mes)
    {
        var d = new DateTimeOffset(anio, mes, 1, 0, 0, 0, TimeSpan.FromHours(-5));
        return (d.ToUniversalTime(), d.AddMonths(1).ToUniversalTime());
    }

    public static string TopeAgotado(long tope, DateTimeOffset vuelve)
        => $"Paty lleg\u00f3 al tope de este mes ({tope.ToString("N0", Co)} tokens). Vuelve a responder el {vuelve.ToOffset(TimeSpan.FromHours(-5)).ToString("d 'de' MMMM", Co)}. Si necesitan m\u00e1s, escr\u00edbanle a PROPIA.";

    private static readonly System.Globalization.CultureInfo Co = System.Globalization.CultureInfo.GetCultureInfo("es-CO");
}

/// <summary>Consumo de Paty de una copropiedad en un mes. Plan null = sin suscripcion vigente. Tope null = sin tope.</summary>
public sealed record PatyConsumoFilaDto(Guid TenantId, string Copropiedad, string? Plan, AccesoPaty Acceso, bool Incluida, long? Tope,
    int ConsultasPagina, long TokensPagina, int ConsultasCanales, long TokensCanales, long TokensEntrada, long TokensSalida, decimal CostoUsd, DateTimeOffset? UltimoUso)
{
    public int Consultas => ConsultasPagina + ConsultasCanales;
    public long Tokens => TokensEntrada + TokensSalida;
}

public sealed record PatyConsumoDto(int Anio, int Mes, IReadOnlyList<PatyConsumoFilaDto> Filas);

public interface IPatyAccesoService
{
    /// <summary>La copropiedad activa tiene a Paty.</summary>
    Task<bool> IncluidaAsync(CancellationToken ct = default);
    /// <summary>Por que Paty no puede responder ahora en la copropiedad activa (no incluida o tope del mes). Null = puede.</summary>
    Task<string?> MotivoBloqueoAsync(CancellationToken ct = default);

    /// <summary>Super Admin: consumo del mes de todas las copropiedades.</summary>
    Task<PatyConsumoDto> ConsumoAsync(int anio, int mes, CancellationToken ct = default);
    Task<byte[]> ConsumoExcelAsync(int anio, int mes, CancellationToken ct = default);
}
