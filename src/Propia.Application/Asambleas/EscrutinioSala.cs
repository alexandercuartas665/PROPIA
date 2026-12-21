using System.Text.Json;
using Propia.Domain.Enums;

namespace Propia.Application.Asambleas;

/// <summary>Total de una opcion (plancha, candidato o Si/No/Abstencion) en el escrutinio de papeletas del salon.</summary>
public sealed record EscrutinioOpcionDto(string Opcion, int Papeletas, decimal Coeficiente);

/// <summary>
/// Escrutinio del salon en voto secreto: Unidades = las presentes que depositaron papeleta (cuentan como votantes);
/// Totales = por opcion, cuantas papeletas y cuanto coeficiente sumo la comision escrutadora.
/// </summary>
public sealed record EscrutinioSalaRequest(IReadOnlyList<Guid> Unidades, IReadOnlyList<EscrutinioOpcionDto> Totales);

/// <summary>
/// Voto secreto en el salon (Ley 675: el secreto lo da la papeleta). El administrador NO marca la opcion de cada unidad:
/// marca quienes depositaron papeleta y digita los totales por opcion que cuenta la comision escrutadora. Propia
/// valida que cuadre (papeletas = unidades marcadas; coeficiente = suma de sus coeficientes) y suma esos totales a los
/// votos por celular. La unidad queda registrada como votante (un voto por unidad) con la marca OpcionesVotoBase.Papeleta,
/// sin la opcion: el sistema nunca sabe que voto cada unidad del salon.
/// </summary>
public static class EscrutinioSala
{
    /// <summary>Diferencia maxima aceptada entre el coeficiente digitado y el real (redondeo de la comision).</summary>
    public const decimal ToleranciaCoeficiente = 0.001m;

    public const int MaxOpciones = 20;

    /// <summary>Error en espanol (C# con escapes) o null si cuadra.</summary>
    public static string? Validar(int unidadesMarcadas, decimal coeficienteMarcadas,
        IReadOnlyList<EscrutinioOpcionDto>? totales, IReadOnlyCollection<string> opcionesValidas)
    {
        if (unidadesMarcadas <= 0) return "Marca las unidades que depositaron papeleta.";
        if (totales is null || totales.Count == 0) return "Digita los totales del escrutinio por opci\u00f3n.";
        if (totales.Count > MaxOpciones) return "Demasiadas opciones en el escrutinio.";
        foreach (var t in totales)
        {
            if (string.IsNullOrWhiteSpace(t.Opcion) || !opcionesValidas.Contains(t.Opcion))
                return $"Opci\u00f3n inv\u00e1lida en el escrutinio: {t.Opcion}.";
            if (t.Papeletas < 0 || t.Coeficiente < 0) return "Los totales no pueden ser negativos.";
            if (t.Papeletas == 0 && t.Coeficiente > 0) return $"{t.Opcion}: hay coeficiente sin papeletas.";
            if (t.Papeletas > 0 && t.Coeficiente <= 0) return $"{t.Opcion}: faltan los coeficientes de sus papeletas.";
        }
        if (totales.GroupBy(t => t.Opcion).Any(g => g.Count() > 1)) return "Una opci\u00f3n aparece dos veces en el escrutinio.";

        var papeletas = totales.Sum(t => t.Papeletas);
        if (papeletas != unidadesMarcadas)
            return $"No cuadra: marcaste {unidadesMarcadas} unidades y el escrutinio suma {papeletas} papeletas.";
        var coef = totales.Sum(t => t.Coeficiente);
        if (Math.Abs(coef - coeficienteMarcadas) > ToleranciaCoeficiente)
            return $"No cuadra: las unidades marcadas suman {coeficienteMarcadas:0.000000} de coeficiente y el escrutinio {coef:0.000000}.";
        return null;
    }

    /// <summary>
    /// Conteo por opcion: votos individuales (celular, enlace, voto asistido en publico) + totales del escrutinio.
    /// Los votos con la marca de papeleta no suman a ninguna opcion: su peso llega por el escrutinio.
    /// </summary>
    public static List<EscrutinioOpcionDto> Conteo(IEnumerable<(string Opcion, decimal Coeficiente)> votos,
        IReadOnlyList<EscrutinioOpcionDto>? escrutinio)
    {
        var acc = new Dictionary<string, (int Votos, decimal Coef)>(StringComparer.Ordinal);
        var orden = new List<string>();
        void Sumar(string op, int n, decimal c)
        {
            if (!acc.TryGetValue(op, out var x)) { x = (0, 0m); orden.Add(op); }
            acc[op] = (x.Votos + n, x.Coef + c);
        }
        foreach (var v in votos)
            if (v.Opcion != OpcionesVotoBase.Papeleta) Sumar(v.Opcion, 1, v.Coeficiente);
        foreach (var e in escrutinio ?? Array.Empty<EscrutinioOpcionDto>())
            if (e.Papeletas > 0) Sumar(e.Opcion, e.Papeletas, e.Coeficiente);
        return orden.Select(o => new EscrutinioOpcionDto(o, acc[o].Votos, acc[o].Coef)).ToList();
    }

    public static string? Serializar(IReadOnlyList<EscrutinioOpcionDto>? totales)
        => totales is null || totales.Count == 0 ? null
           : JsonSerializer.Serialize(totales.Select(t => new EscrutinioOpcionDto(t.Opcion.Trim(), t.Papeletas, t.Coeficiente)).ToList());

    public static IReadOnlyList<EscrutinioOpcionDto>? Leer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<List<EscrutinioOpcionDto>>(json); }
        catch (JsonException) { return null; }
    }
}
