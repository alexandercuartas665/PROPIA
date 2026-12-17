using Propia.Domain.Enums;

namespace Propia.Application.Firmas;

// Modulo Firmas (2026-12-16). Contratos del API api/firmas. Ver IFirmasService.

/// <summary>Fila de la bandeja (Solicitudes y Por firmar). Los campos "Mi*" son del usuario que consulta.</summary>
public record FirmaResumenDto(
    Guid Id, string Codigo, string Titulo, string TipoDocumento, EstadoSolicitudFirma Estado,
    ModalidadFirma Modalidad, MetodoFirma Metodo, int Firmados, int Total,
    string CreadoPorNombre, DateTimeOffset CreadoAt, DateTimeOffset? EnviadoAt, DateTimeOffset? VenceAt,
    string? RelacionadoModulo, Guid? RelacionadoId, string? RelacionadoEtiqueta, string Firmantes,
    bool SoyFirmante, EstadoFirmante? MiEstado, bool MeToca, string? EsperaA, bool SoyAutor);

public record FirmanteDto(
    Guid Id, int Orden, string Nombre, string? Email, bool Externo, bool SoyYo, string Rol, MetodoFirma Metodo,
    EstadoFirmante Estado, DateTimeOffset? VistoAt, DateTimeOffset? FirmadoAt, string? Ip, string? Motivo,
    ModoFirma? FirmaModo, bool Toca, string? EsperaA);

public record EventoFirmaDto(TipoEventoFirma Tipo, string Quien, string Detalle, DateTimeOffset At, string? Ip);

/// <summary>Ficha del sobre. PuedeGestionar = autor o permiso FIRMAS (enviar, recordar, cancelar, agregar firmante).</summary>
public record FirmaDetalleDto(
    FirmaResumenDto Resumen, string? Mensaje, string DocumentoNombre, long DocumentoBytes, string DocumentoHash,
    string? FirmadoHash, DateTimeOffset? SelladoAt, DateTimeOffset? CanceladoAt, string? MotivoCancelacion,
    IReadOnlyList<FirmanteDto> Firmantes, IReadOnlyList<EventoFirmaDto> Eventos, bool PuedeGestionar);

/// <summary>Firmante al crear o agregar. Interno: PersonaId (usuario del equipo). Externo (Ola 2): Nombre + Email.</summary>
public record NuevoFirmanteRequest(Guid? PersonaId, string? Nombre, string? Email, string Rol, MetodoFirma? Metodo = null);

public record CrearSolicitudFirmaRequest(
    string Titulo, string TipoDocumento, ModalidadFirma Modalidad, MetodoFirma Metodo, int? VenceDias, string? Mensaje,
    string DocumentoNombre, string DocumentoBase64, IReadOnlyList<NuevoFirmanteRequest> Firmantes, bool Enviar = true,
    string? RelacionadoModulo = null, Guid? RelacionadoId = null, string? RelacionadoEtiqueta = null,
    Guid? DocumentoArchivoId = null);

/// <summary>Ola 3: estado de firma de un documento de Documentos/Expedientes (insignia "Te toca firmar / En firma n/t / Firmado").</summary>
public record FirmaDocumentoEstadoDto(Guid DocumentoId, Guid SolicitudId, string Codigo, EstadoSolicitudFirma Estado,
    int Firmados, int Total, bool MeToca);

/// <summary>Ola 3: PDF del expediente de un registro (contrato) que se puede enviar a firmar.</summary>
public record FirmaPdfOrigenDto(Guid DocumentoId, string Nombre, string ArchivoNombre, long Tamano, string Carpeta);

/// <summary>Firmar: modo + imagen PNG (data URI o base64) de la firma; Texto si fue escrita; Codigo si el metodo es OTP.</summary>
public record FirmarDocumentoRequest(ModoFirma Modo, string? ImagenBase64, string? Texto, string? Codigo, bool Leido);

public record RechazarFirmaRequest(string Motivo);

public record CancelarFirmaRequest(string? Motivo);

/// <summary>Codigo OTP enviado. En Development no se manda correo: el codigo vuelve en CodigoDev (como el acta).</summary>
public record CodigoOtpFirmaDto(string CorreoEnmascarado, DateTimeOffset Expira, string? CodigoDev);

public record FirmaConfiguracionDto(
    bool PermiteSimple, bool PermiteOtp, bool RecordatoriosAutomaticos, int DiasRecordatorio, int DiasVencimiento,
    ModalidadFirma ModalidadPorDefecto, MetodoFirma MetodoPorDefecto);

/// <summary>Persona del equipo que puede firmar (selector de Nueva solicitud).</summary>
public record FirmaCandidatoDto(Guid PersonaId, string Nombre, string? Email, string? Rol, bool SoyYo);

/// <summary>PDF para el visor (data URI) o la descarga.</summary>
public record DocumentoFirmaDto(string Nombre, string DataUri);

/// <summary>Firma guardada en Mi Perfil (URL ya resuelta) para el modo "Firma guardada".</summary>
public record MiFirmaGuardadaDto(string? Url);

/// <summary>Pagina publica de firma (Ola 2): la ficha reducida al firmante del enlace (sin correos ni IPs de los demas,
/// sin trazabilidad) + el nombre de la copropiedad para la cabecera.</summary>
public record FirmaPublicaDto(string Copropiedad, FirmaDetalleDto Detalle);

/// <summary>Enlace de firma de un externo (ruta relativa: la Web le pone su origen).</summary>
public record EnlaceFirmaDto(string Ruta);

/// <summary>Catalogos de la maqueta (mod-firmas-data.js): tipos de documento y roles de firmante.</summary>
public static class FirmasCatalogo
{
    public static readonly string[] TiposDocumento =
    {
        "Acta de asamblea", "Acta de consejo", "Contrato", "Reglamento", "Paz y salvo",
        "Autorizaci\u00f3n", "Convocatoria", "Poder", "Comunicado oficial", "Otro",
    };

    public static readonly string[] Roles =
    {
        "Presidente", "Secretario", "Administrador", "Revisor fiscal", "Representante legal",
        "Consejero", "Proveedor", "Propietario", "Testigo",
    };

    public static string EstadoLabel(EstadoSolicitudFirma e) => e switch
    {
        EstadoSolicitudFirma.Borrador => "Borrador",
        EstadoSolicitudFirma.Pendiente => "Pendiente de firma",
        EstadoSolicitudFirma.EnProceso => "En proceso",
        EstadoSolicitudFirma.Firmada => "Firmado",
        EstadoSolicitudFirma.Rechazada => "Rechazado",
        EstadoSolicitudFirma.Vencida => "Vencido",
        EstadoSolicitudFirma.Cancelada => "Cancelado",
        _ => e.ToString(),
    };

    public static string FirmanteLabel(EstadoFirmante e) => e switch
    {
        EstadoFirmante.Pendiente => "Pendiente",
        EstadoFirmante.Visto => "Visto",
        EstadoFirmante.Firmado => "Firmado",
        EstadoFirmante.Rechazado => "Rechazado",
        _ => e.ToString(),
    };

    public static string MetodoLabel(MetodoFirma m) => m switch
    {
        MetodoFirma.Simple => "Electr\u00f3nica simple",
        MetodoFirma.Otp => "OTP (c\u00f3digo)",
        MetodoFirma.Certificada => "Certificada",
        _ => m.ToString(),
    };

    public static string MetodoDescripcion(MetodoFirma m) => m switch
    {
        MetodoFirma.Simple => "Clic de aceptaci\u00f3n + registro de auditor\u00eda (IP, fecha, dispositivo).",
        MetodoFirma.Otp => "C\u00f3digo de un solo uso enviado al correo antes de firmar.",
        MetodoFirma.Certificada => "Firma con certificado digital y sello de tiempo. Pr\u00f3ximamente.",
        _ => "",
    };

    public static string ModalidadLabel(ModalidadFirma m) => m == ModalidadFirma.Secuencial ? "Secuencial" : "Paralelo";
}
