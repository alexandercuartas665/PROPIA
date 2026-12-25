using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Propia.Domain.Enums;

namespace Propia.Application.Comunicaciones;

/// <summary>
/// Destinatarios de un comunicado como los dice una persona ("propietarios en mora", "torre 1", "unidad 2-0201") convertidos
/// en capas de segmentacion. Lo que no se entiende es un error: enviar a mas gente de la pedida es peor que preguntar.
/// </summary>
public static partial class SegmentoDicho
{
    public static (IReadOnlyList<AgregarSegmentoRequest> Segmentos, string? Error) Leer(IEnumerable<string>? dichos, SegmentoOpcionesDto opciones)
    {
        var res = new List<AgregarSegmentoRequest>();
        var lista = (dichos ?? Array.Empty<string>()).Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
        if (lista.Count == 0) return (res, "Falta saber a quien va dirigido: todos, propietarios, residentes, arrendatarios, una torre, un piso, una unidad o quienes estan en mora.");
        foreach (var dicho in lista)
        {
            var (segs, error) = Uno(dicho, opciones);
            if (error is not null) return (Array.Empty<AgregarSegmentoRequest>(), error);
            foreach (var s in segs)
                if (!res.Any(x => x.Tipo == s.Tipo && x.ValorJson == s.ValorJson)) res.Add(s);
        }
        // "Todos" junto a un filtro es ambiguo: el filtro mas general borraria al otro en silencio.
        if (res.Count > 1 && res.Any(s => s.Tipo == TipoSegmento.Broadcast))
            return (Array.Empty<AgregarSegmentoRequest>(), "Los destinatarios mezclan toda la comunidad con un grupo. Pregunta cual de los dos es.");
        return (res, null);
    }

    private static (List<AgregarSegmentoRequest> Segmentos, string? Error) Uno(string dicho, SegmentoOpcionesDto o)
    {
        var segs = new List<AgregarSegmentoRequest>();
        string? error = null;
        var t = Norm(dicho);
        void Agregar(TipoSegmento tipo, object valor) => segs.Add(new AgregarSegmentoRequest(tipo, JsonSerializer.Serialize(valor)));
        void Quitar(Regex re, Action<Match> con)
        {
            t = re.Replace(t, m => { con(m); return " "; });
        }

        Quitar(Etiqueta(), m =>
        {
            var e = o.Etiquetas.FirstOrDefault(x => Norm(x) == m.Groups[1].Value.Trim());
            if (e is null) error ??= $"No existe la etiqueta '{m.Groups[1].Value.Trim()}' en el Directorio.";
            else Agregar(TipoSegmento.Etiqueta, new { etiqueta = e });
        });
        Quitar(Unidad(), m =>
        {
            var n = m.Groups[1].Value;
            var u = o.Unidades.Where(x => Norm(x.Numero) == n).ToList();
            if (u.Count == 0) u = o.Unidades.Where(x => Norm(x.Numero).EndsWith("-" + n, StringComparison.Ordinal)).ToList();
            if (u.Count == 1) Agregar(TipoSegmento.Unidad, new { unidadId = u[0].Id, numero = u[0].Numero });
            else error ??= u.Count == 0 ? $"No existe la unidad '{n}'." : $"Hay varias unidades '{n}': {string.Join(", ", u.Take(6).Select(x => x.Numero))}. Pregunta cual es.";
        });
        Quitar(Torre(), m =>
        {
            var n = m.Groups[1].Value;
            if (o.Torres.FirstOrDefault(x => Norm(x) == n) is { } torre) Agregar(TipoSegmento.GrupoUnidad, new { torre });
            else error ??= $"No existe la torre '{n}'." + (o.Torres.Count > 0 ? $" Hay: {string.Join(", ", o.Torres.Take(20))}." : "");
        });
        Quitar(Piso(), m =>
        {
            if (int.TryParse(m.Groups[1].Value, out var p) && o.Pisos.Contains(p)) Agregar(TipoSegmento.GrupoUnidad, new { piso = p });
            else error ??= $"Ninguna unidad esta en el piso {m.Groups[1].Value}.";
        });
        Quitar(ConAcuerdo(), _ => Agregar(TipoSegmento.EstadoCuenta, new { estado = SegmentoComunicado.ConAcuerdo }));
        Quitar(EnMora(), _ => Agregar(TipoSegmento.EstadoCuenta, new { estado = SegmentoComunicado.EnMora }));
        Quitar(AlDia(), _ => Agregar(TipoSegmento.EstadoCuenta, new { estado = SegmentoComunicado.AlDia }));
        Quitar(Propietarios(), _ => Agregar(TipoSegmento.TipoPersona, new { tipoPersona = (int)TipoPersonaSegmento.Propietarios }));
        Quitar(Arrendatarios(), _ => Agregar(TipoSegmento.TipoPersona, new { tipoPersona = (int)TipoPersonaSegmento.Arrendatarios }));
        Quitar(Residentes(), _ => Agregar(TipoSegmento.TipoPersona, new { tipoPersona = (int)TipoPersonaSegmento.Residentes }));
        if (error is not null) return (segs, error);

        var todos = Todos().IsMatch(t);
        var sobra = Relleno().Replace(Todos().Replace(t, " "), " ").Trim();
        if (sobra.Length > 0) return (segs, $"No entendi '{sobra}' en los destinatarios '{dicho.Trim()}'. Usa: todos, propietarios, residentes, arrendatarios, torre X, piso N, unidad X, en mora, al dia, con acuerdo o etiqueta X (cada uno por separado).");
        if (segs.Count == 0)
        {
            if (!todos) return (segs, $"No entendi los destinatarios '{dicho.Trim()}'.");
            segs.Add(new AgregarSegmentoRequest(TipoSegmento.Broadcast, "{}"));
        }
        return (segs, null);
    }

    /// <summary>Minusculas, sin tildes ni signos; deja letras, numeros y guiones separados por un espacio.</summary>
    private static string Norm(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD).ToLowerInvariant())
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.IsAsciiLetterOrDigit(c) || c == '-' ? c : ' ');
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    [GeneratedRegex(@"\betiqueta (.+)$")] private static partial Regex Etiqueta();
    [GeneratedRegex(@"\b(?:unidad|apartamento|apto|casa|local) ([a-z0-9][a-z0-9-]*\d[a-z0-9-]*|\d+)")] private static partial Regex Unidad();
    [GeneratedRegex(@"\b(?:torre|bloque|interior) ([a-z0-9]+)")] private static partial Regex Torre();
    [GeneratedRegex(@"\bpiso (\d+)")] private static partial Regex Piso();
    [GeneratedRegex(@"\b(?:con )?acuerdo(?:s)?(?: de pago)?(?: vigente)?\b")] private static partial Regex ConAcuerdo();
    [GeneratedRegex(@"\b(?:en mora|moros[oa]s?|en-mora)\b")] private static partial Regex EnMora();
    [GeneratedRegex(@"\bal dia\b")] private static partial Regex AlDia();
    [GeneratedRegex(@"\bpropietari[oa]s?\b")] private static partial Regex Propietarios();
    [GeneratedRegex(@"\b(?:arrendatari[oa]s?|inquilin[oa]s?)\b")] private static partial Regex Arrendatarios();
    [GeneratedRegex(@"\b(?:residentes?|habitantes?)\b")] private static partial Regex Residentes();
    [GeneratedRegex(@"\b(?:tod[oa]s?|comunidad|conjunto|copropiedad|edificio)\b")] private static partial Regex Todos();
    [GeneratedRegex(@"\b(?:de|del|la|las|el|los|lo|en|con|y|e|a|al|que|estan|esten|solo|solamente|unicamente|quienes|personas?|unidades|apartamentos)\b")] private static partial Regex Relleno();
}
