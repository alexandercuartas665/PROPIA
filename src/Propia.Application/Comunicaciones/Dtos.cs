using Propia.Domain.Enums;

namespace Propia.Application.Comunicaciones;

// ===========================================================================
// Plantillas
// ===========================================================================

public record PlantillaDto(
    Guid Id,
    bool EsGlobal,
    string Nombre,
    TipoComunicadoBase TipoComunicado,
    string AsuntoModelo,
    string CuerpoModelo,
    bool AcusePorDefecto,
    bool Activa);

public record CrearPlantillaRequest(
    string Nombre,
    TipoComunicadoBase TipoComunicado,
    string AsuntoModelo,
    string CuerpoModelo,
    bool AcusePorDefecto);

public record ActualizarPlantillaRequest(
    string Nombre,
    TipoComunicadoBase TipoComunicado,
    string AsuntoModelo,
    string CuerpoModelo,
    bool AcusePorDefecto);

// ===========================================================================
// Comunicado - bandeja y ficha
// ===========================================================================

public record ComunicadoListaDto(
    Guid Id,
    string Asunto,
    TipoComunicadoBase TipoComunicado,
    EstadoComunicado Estado,
    string SegmentoResumen,
    DateTimeOffset CreadoAt,
    DateTimeOffset? FechaProgramada,
    DateTimeOffset? FechaEnvio,
    bool RequiereAcuse,
    int? TotalDestinatarios,
    int? TotalAbiertos,
    decimal? TasaApertura);

public record ComunicadoDetalleDto(
    Guid Id,
    Guid? PlantillaId,
    TipoComunicadoBase TipoComunicado,
    string Asunto,
    string CuerpoHtml,
    string CuerpoTextoPlano,
    bool RequiereAcuse,
    EstadoComunicado Estado,
    DateTimeOffset? FechaProgramada,
    DateTimeOffset? FechaEnvio,
    DateTimeOffset? FechaCompletado,
    int? TotalDestinatarios,
    int? TotalEntregados,
    int? TotalFallidos,
    DateTimeOffset CreadoAt,
    Guid CreadoPorUsuarioId,
    IReadOnlyList<SegmentoDto> Segmentos,
    IReadOnlyList<AdjuntoDto> Adjuntos,
    EnvioCanalesComunicadoDto? Envio = null);

/// <summary>Como va el envio, por canal. SinEntregar = personas a las que no les llego por ninguno, con el motivo.</summary>
public record EnvioCanalesComunicadoDto(int Correos, int Whatsapps, int Pendientes, IReadOnlyList<ComunicadoSinEntregarDto> SinEntregar);

public record ComunicadoSinEntregarDto(string NombreCompleto, string? Motivo);

public record CrearBorradorRequest(
    Guid? PlantillaId,
    TipoComunicadoBase TipoComunicado,
    string Asunto,
    string CuerpoHtml,
    string? CuerpoTextoPlano,
    bool RequiereAcuse);

public record ActualizarBorradorRequest(
    TipoComunicadoBase TipoComunicado,
    string Asunto,
    string CuerpoHtml,
    string? CuerpoTextoPlano,
    bool RequiereAcuse);

// ===========================================================================
// Segmentacion
// ===========================================================================

public record SegmentoDto(Guid Id, TipoSegmento Tipo, string ValorJson);

public record AgregarSegmentoRequest(TipoSegmento Tipo, string ValorJson);

/// <summary>Valores elegibles para armar los segmentos (unidades, torres, pisos, etiquetas del Directorio).</summary>
public record SegmentoOpcionesDto(
    IReadOnlyList<SegmentoUnidadOpcionDto> Unidades,
    IReadOnlyList<string> Torres,
    IReadOnlyList<int> Pisos,
    IReadOnlyList<string> Etiquetas);

public record SegmentoUnidadOpcionDto(Guid Id, string Numero);

/// <summary>A quien le llega: Total = personas con al menos un canal. AvisoWhatsapp = por que no sale por WhatsApp, si no se puede.</summary>
public record PreviewDestinatariosDto(
    int Total,
    int TotalSinWhatsapp,
    int TotalSinAutorizacion,
    IReadOnlyList<PreviewPersonaDto> Muestra,
    int PorCorreo = 0,
    int PorWhatsapp = 0,
    int SinCanal = 0,
    string? AvisoWhatsapp = null);

public record PreviewPersonaDto(Guid PersonaId, string NombreCompleto, string? UnidadNumero, bool TieneWhatsapp, bool AutorizaDatos, bool TieneCorreo = false);

// ===========================================================================
// Adjuntos
// ===========================================================================

public record AdjuntoDto(Guid Id, string NombreArchivo, string TipoMime, long TamanoBytes, string UrlStorage);

public record ArchivoAdjuntoDto(string Nombre, string Mime, byte[] Contenido);

public record CrearAdjuntoRequest(string NombreArchivo, string TipoMime, long TamanoBytes, string UrlStorage);

// ===========================================================================
// Envio / programacion / cancelacion
// ===========================================================================

public record EnviarRequest(DateTimeOffset? FechaProgramada);

public record CancelarRequest(string? Motivo);

/// <summary>Resultado de una pasada del proceso de envio en la copropiedad activa.</summary>
public record EnvioPendientesDto(int Iniciados, int Devueltos, int Enviados, int Fallidos, int Completados);

/// <summary>Plantilla de WhatsApp de NOMBRE FIJO que lleva el comunicado: la copropiedad la crea y Meta la aprueba.
/// Variables: {{1}} nombre, {{2}} copropiedad, {{3}} asunto, {{4}} enlace.</summary>
public static class PlantillaComunicado
{
    public const string Nombre = "propia_comunicado";
}

// ===========================================================================
// Acuses
// ===========================================================================

public record AcuseListaDto(
    int Total,
    int Confirmados,
    int Pendientes,
    decimal TasaApertura,
    IReadOnlyList<AcuseDestinatarioDto> Confirmadas,
    IReadOnlyList<AcuseDestinatarioDto> NoAbiertos);

public record AcuseDestinatarioDto(
    Guid PersonaId,
    string NombreCompleto,
    string? UnidadNumero,
    DateTimeOffset? AbiertoAt,
    DispositivoAcuse? Dispositivo);

/// <summary>Vista publica que se sirve en GET /c/{token} sin auth.</summary>
public record VistaPublicaComunicadoDto(
    string Asunto,
    TipoComunicadoBase TipoComunicado,
    string CuerpoHtml,
    DateTimeOffset FechaEnvio,
    string CopropiedadNombre,
    IReadOnlyList<AdjuntoDto> Adjuntos);

// ===========================================================================
// Resumen
// ===========================================================================

public record ResumenComunicacionesDto(
    int Borradores,
    int Programados,
    int EnviadosMes,
    decimal? TasaAperturaPromedioMes);
