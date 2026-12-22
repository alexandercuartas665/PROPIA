using System.Text.Json;
using Propia.Domain.Enums;

namespace Propia.Application.Comunicaciones;

/// <summary>Valor de un segmento de comunicado, leido de su ValorJson.</summary>
public sealed record SegmentoValor(
    TipoPersonaSegmento? TipoPersona,
    Guid? UnidadId,
    string? Numero,
    string? Torre,
    int? Piso,
    string? EstadoCuenta,
    string? Etiqueta);

/// <summary>
/// Formato del ValorJson de cada capa de segmentacion (spec 2.14 seccion 6.1) y su texto para la bandeja.
///   TipoPersona  {"tipoPersona":1}                      1 Propietarios, 2 Residentes, 3 Arrendatarios, 4 Todos
///   Unidad       {"unidadId":"guid","numero":"1-0101"}
///   GrupoUnidad  {"torre":"1"} o {"piso":3}              torre = lo que va antes del primer guion del numero
///   EstadoCuenta {"estado":"al_dia"|"en_mora"|"con_acuerdo"}
///   Etiqueta     {"etiqueta":"Propietario"}             (legacy: "etiquetaId" como texto)
/// Capas de distinto tipo se cruzan (Y); varias del mismo tipo se suman (O).
/// </summary>
public static class SegmentoComunicado
{
    public const string AlDia = "al_dia";
    public const string EnMora = "en_mora";
    public const string ConAcuerdo = "con_acuerdo";

    public static SegmentoValor Leer(string? json)
    {
        TipoPersonaSegmento? tp = null; Guid? unidad = null; string? numero = null, torre = null, estado = null, etiqueta = null; int? piso = null;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return new SegmentoValor(null, null, null, null, null, null, null);
            if (r.TryGetProperty("tipoPersona", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n)
                && Enum.IsDefined(typeof(TipoPersonaSegmento), n))
                tp = (TipoPersonaSegmento)n;
            if (r.TryGetProperty("unidadId", out var u) && u.ValueKind == JsonValueKind.String && Guid.TryParse(u.GetString(), out var g)) unidad = g;
            numero = Texto(r, "numero");
            torre = Texto(r, "torre");
            if (r.TryGetProperty("piso", out var ps) && ps.ValueKind == JsonValueKind.Number && ps.TryGetInt32(out var pi)) piso = pi;
            estado = Texto(r, "estado");
            etiqueta = Texto(r, "etiqueta") ?? Texto(r, "etiquetaId");
        }
        catch (JsonException) { /* segmento mal formado: sin valor */ }
        return new SegmentoValor(tp, unidad, numero, torre, piso, estado, etiqueta);
    }

    private static string? Texto(JsonElement r, string prop)
        => r.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } s && s.Trim().Length > 0 ? s.Trim() : null;

    /// <summary>Torre (o bloque) de una unidad: lo que va antes del primer guion del codigo ("1-0101" -> "1").</summary>
    public static string? TorreDe(string? numero)
    {
        if (string.IsNullOrWhiteSpace(numero)) return null;
        var i = numero.IndexOf('-');
        return i > 0 ? numero[..i].Trim() : null;
    }

    /// <summary>Mensaje de error si al segmento le falta su valor; null si esta bien.</summary>
    public static string? Validar(TipoSegmento tipo, string? json)
    {
        var v = Leer(json);
        return tipo switch
        {
            TipoSegmento.TipoPersona when v.TipoPersona is null => "Elige el tipo de persona (propietarios, residentes o arrendatarios).",
            TipoSegmento.Unidad when v.UnidadId is null => "Elige la unidad.",
            TipoSegmento.GrupoUnidad when v.Torre is null && v.Piso is null => "Elige la torre o el piso.",
            TipoSegmento.EstadoCuenta when v.EstadoCuenta is not (AlDia or EnMora or ConAcuerdo) => "Elige el estado de cuenta (al d\u00eda, en mora o con acuerdo de pago).",
            TipoSegmento.Etiqueta when v.Etiqueta is null => "Elige la etiqueta del Directorio.",
            _ => null
        };
    }

    /// <summary>Texto corto del segmento para la bandeja y el detalle ("Propietarios", "Torre 1", "En mora").</summary>
    public static string Texto(TipoSegmento tipo, string? json)
    {
        var v = Leer(json);
        return tipo switch
        {
            TipoSegmento.Broadcast => "Toda la comunidad",
            TipoSegmento.TipoPersona => v.TipoPersona switch
            {
                TipoPersonaSegmento.Propietarios => "Propietarios",
                TipoPersonaSegmento.Residentes => "Residentes",
                TipoPersonaSegmento.Arrendatarios => "Arrendatarios",
                TipoPersonaSegmento.Todos => "Todas las personas",
                _ => "Tipo de persona"
            },
            TipoSegmento.Unidad => v.Numero is { } num ? "Unidad " + num : "Unidad",
            TipoSegmento.GrupoUnidad => v.Torre is { } t ? "Torre " + t : v.Piso is { } p ? "Piso " + p : "Grupo de unidades",
            TipoSegmento.EstadoCuenta => v.EstadoCuenta switch
            {
                AlDia => "Al d\u00eda",
                EnMora => "En mora",
                ConAcuerdo => "Con acuerdo de pago",
                _ => "Estado de cuenta"
            },
            TipoSegmento.Etiqueta => v.Etiqueta is { } e ? "Etiqueta: " + e : "Etiqueta",
            _ => tipo.ToString()
        };
    }
}
