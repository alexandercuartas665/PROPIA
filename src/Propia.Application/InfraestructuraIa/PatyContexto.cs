namespace Propia.Application.InfraestructuraIa;

/// <summary>Contratos de la pestana Contexto de Paty Studio: que tools tiene, que recuerda del usuario, que
/// instrucciones le dio la copropiedad y que documentos le adjuntaron a la conversacion.</summary>
public static class PatyContexto
{
    public const int MaxMemorias = 50;
    public const int MaxTextoMemoria = 300;
    public const int MaxAdjuntos = 10;
    public const long MaxBytesAdjunto = 25L * 1024 * 1024;
    /// <summary>Texto que se guarda de cada adjunto y total que se le pasa al modelo en cada pregunta.</summary>
    public const int MaxTextoAdjunto = 200_000;
    public const int MaxTextoAdjuntosPrompt = 48_000;
}

public sealed record PatyToolDto(string Nombre, string Descripcion, bool Escribe);
public sealed record PatyMemoriaDto(Guid Id, string Texto);
public sealed record PatyAdjuntoDto(Guid Id, string Nombre, bool DeExpediente, int Caracteres, int? Filas = null);

public sealed record PatyContextoDto(string? Copropiedad, AsistenteAgenteDto? Agente, IReadOnlyList<PatyToolDto> Tools,
    IReadOnlyList<PatyMemoriaDto> Memoria, string? Instrucciones);

public sealed record AgregarPatyMemoriaRequest(string? Texto);
public sealed record PatyArchivoOriginal(string Nombre, byte[]? Contenido, string? Problema);

public sealed record AdjuntarPatyExpedienteRequest(Guid DocumentoId);

public interface IPatyContextoService
{
    Task<PatyContextoDto> ContextoAsync(Guid usuarioId, CancellationToken ct = default);
    Task<PatyMemoriaDto> RecordarAsync(Guid usuarioId, string? texto, CancellationToken ct = default);
    Task<bool> OlvidarAsync(Guid usuarioId, Guid memoriaId, CancellationToken ct = default);

    /// <summary>Adjunta un archivo a la conversacion. textoCliente = texto que el navegador ya leyo del PDF (pdf.js).
    /// Null = la conversacion no es del usuario. InvalidOperationException = no se pudo leer (con el motivo).</summary>
    Task<PatyAdjuntoDto?> AdjuntarAsync(Guid usuarioId, Guid conversacionId, string nombre, string mime, byte[] contenido, string? textoCliente, CancellationToken ct = default, bool sinTexto = false);
    /// <summary>Adjunta un documento de Expedientes que el usuario puede ver.</summary>
    Task<PatyAdjuntoDto?> AdjuntarExpedienteAsync(Guid usuarioId, Guid conversacionId, Guid documentoId, CancellationToken ct = default);
    Task<bool> QuitarAdjuntoAsync(Guid usuarioId, Guid conversacionId, Guid adjuntoId, CancellationToken ct = default);
    /// <summary>El archivo original de un adjunto de una conversacion del usuario (PDF, JPG o PNG), para usarlo en otro modulo.
    /// Null = no existe o no es suyo. Problema = por que no se puede usar.</summary>
    Task<PatyArchivoOriginal?> OriginalAsync(Guid usuarioId, Guid adjuntoId, bool conContenido, CancellationToken ct = default);
}
