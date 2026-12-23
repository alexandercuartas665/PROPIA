using System.Text.RegularExpressions;

namespace Propia.Application.InfraestructuraIa;

/// <summary>Tipos de documento que redacta Paty. El tipo decide la accion final (siempre un boton del usuario).</summary>
public static class PatyDocumentoTipo
{
    public const string Comunicado = "Comunicado";
    public const string CartaCobro = "CartaCobro";
    public const string Informe = "Informe";
    public const string Otro = "Otro";

    public static string Normalizar(string? tipo)
        => new[] { Comunicado, CartaCobro, Informe }.FirstOrDefault(t => t.Equals(tipo?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Otro;
}

/// <summary>Lo que el modelo entrego como documento dentro de su respuesta.</summary>
public sealed record PatyDocumentoBloque(string Tipo, string Titulo, bool EsVersion, string? Nota, string Html);

/// <summary>
/// Protocolo con el modelo: el documento viene en un bloque [DOCUMENTO tipo="..." titulo="..." accion="nuevo|version"
/// nota="..."] HTML [/DOCUMENTO]. Es texto (no una tool) para que funcione igual con todos los proveedores.
/// </summary>
public static partial class PatyDocumentos
{
    public const int MaxTitulo = 150;
    public const int MaxNota = 80;
    public const int MaxHtml = 200_000;
    public const int MaxCartas = 60;

    [GeneratedRegex(@"\[DOCUMENTO\b([^\]]*)\]", RegexOptions.IgnoreCase)]
    private static partial Regex Apertura();
    [GeneratedRegex(@"\[/DOCUMENTO\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex Cierre();
    [GeneratedRegex("(\\w+)\\s*=\\s*[\"\u201c\u201d]([^\"\u201c\u201d]*)[\"\u201c\u201d]")]
    private static partial Regex Atributo();
    [GeneratedRegex(@"^\s*```(?:html)?\s*|\s*```\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Cerca();

    /// <summary>Saca el documento del texto. cortado = el bloque abrio y no cerro (la respuesta se trunco): no se guarda a medias.</summary>
    public static PatyDocumentoBloque? Extraer(ref string texto, out bool cortado)
    {
        cortado = false;
        var a = Apertura().Match(texto);
        if (!a.Success) return null;
        var c = Cierre().Match(texto, a.Index + a.Length);
        if (!c.Success) { cortado = true; texto = texto[..a.Index].Trim(); return null; }
        var attrs = Atributo().Matches(a.Groups[1].Value).GroupBy(m => m.Groups[1].Value.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().Groups[2].Value.Trim());
        var html = Cerca().Replace(texto[(a.Index + a.Length)..c.Index], "").Trim();
        texto = (texto[..a.Index].TrimEnd() + "\n\n" + texto[(c.Index + c.Length)..].TrimStart()).Trim();
        if (html.Length == 0) return null;
        var titulo = attrs.GetValueOrDefault("titulo") is { Length: > 0 } t ? t : "Documento";
        var nota = attrs.GetValueOrDefault("nota");
        return new PatyDocumentoBloque(PatyDocumentoTipo.Normalizar(attrs.GetValueOrDefault("tipo")),
            titulo.Length > MaxTitulo ? titulo[..MaxTitulo] : titulo,
            string.Equals(attrs.GetValueOrDefault("accion"), "version", StringComparison.OrdinalIgnoreCase),
            string.IsNullOrWhiteSpace(nota) ? null : nota.Length > MaxNota ? nota[..MaxNota] : nota, html);
    }
}

/// <summary>Tarjeta del documento en el hilo: la version que creo ese mensaje y cuantas hay.</summary>
public sealed record PatyDocumentoTarjetaDto(Guid Id, string Tipo, string Titulo, int Version, int Versiones);
public sealed record PatyDocumentoVersionDto(int N, string Nota, bool DeUsuario, DateTimeOffset Fecha);

/// <summary>Documento abierto en el panel. AccionVersion = version con la que ya se ejecuto la accion final.</summary>
public sealed record PatyDocumentoDto(Guid Id, Guid ConversacionId, string Tipo, string Titulo, int Version, string Html,
    IReadOnlyList<PatyDocumentoVersionDto> Versiones, int? AccionVersion, string? AccionTexto, string? AccionUrl);

/// <summary>Documento en la galeria: su ultima version resumida.</summary>
public sealed record PatyDocumentoResumenDto(Guid Id, Guid ConversacionId, string Conversacion, string Tipo, string Titulo, int Version, string Extracto, DateTimeOffset Fecha);

public sealed record GuardarPatyDocumentoRequest(string? Html);

/// <summary>Resultado de la accion final: que se creo, donde verlo y que quedo por fuera (con el motivo).</summary>
public sealed record PatyAccionResultadoDto(string Texto, string Url, IReadOnlyList<string> Omitidos);

public interface IPatyDocumentosService
{
    /// <summary>Los documentos del usuario en la copropiedad activa, del mas reciente al mas antiguo.</summary>
    Task<IReadOnlyList<PatyDocumentoResumenDto>> ListarAsync(Guid usuarioId, CancellationToken ct = default);
    /// <summary>version null = la ultima. Null = no existe o no es del usuario.</summary>
    Task<PatyDocumentoDto?> ObtenerAsync(Guid usuarioId, Guid documentoId, int? version = null, CancellationToken ct = default);
    /// <summary>Guarda lo que el usuario edito a mano como una version nueva (si no cambio nada, devuelve la actual).</summary>
    Task<PatyDocumentoDto?> GuardarVersionAsync(Guid usuarioId, Guid documentoId, string? html, CancellationToken ct = default);
    Task<(byte[] Pdf, string Nombre)?> PdfAsync(Guid usuarioId, Guid documentoId, int? version = null, CancellationToken ct = default);

    /// <summary>Comunicado -> BORRADOR en Comunicaciones (no se envia). InvalidOperationException si no aplica o ya se hizo.</summary>
    Task<PatyAccionResultadoDto?> CrearComunicadoAsync(Guid usuarioId, Guid documentoId, int version, CancellationToken ct = default);
    /// <summary>Informe, otro -> un PDF en Expedientes. Cartas de cobro -> un PDF por unidad en el expediente de cada una.</summary>
    Task<PatyAccionResultadoDto?> GuardarEnExpedientesAsync(Guid usuarioId, Guid documentoId, int version, CancellationToken ct = default);
    /// <summary>Elimina el documento con sus versiones. Lo que ya se guardo en Expedientes o Comunicaciones no se toca.</summary>
    Task<bool> EliminarAsync(Guid usuarioId, Guid documentoId, CancellationToken ct = default);
}
