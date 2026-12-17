using Propia.Domain.Common;
using Propia.Domain.Enums;

namespace Propia.Domain.Entities;

// Modulo Firmas (2026-12-16). Sobre de firma = documento PDF + firmantes (internos o externos) + orden
// (secuencial/paralelo) + metodo (simple/OTP). El estado se recalcula en el servidor desde los firmantes; los
// eventos son append-only y al cerrarse se genera el PDF sellado (original + hoja de evidencias). RLS FORCE en la
// migracion AddFirmas. Maqueta: replica/firmas.html + js/mod-firmas-data.js.

/// <summary>Solicitud de firma (el "sobre").</summary>
public class SolicitudFirma : TenantEntity
{
    /// <summary>Consecutivo por copropiedad y anio: FIR-2026-0001.</summary>
    public string Codigo { get; set; } = string.Empty;
    public string Titulo { get; set; } = string.Empty;

    /// <summary>Tipo de documento (catalogo de la maqueta: Acta de asamblea, Contrato, Paz y salvo...).</summary>
    public string TipoDocumento { get; set; } = string.Empty;

    public EstadoSolicitudFirma Estado { get; set; } = EstadoSolicitudFirma.Borrador;
    public ModalidadFirma Modalidad { get; set; } = ModalidadFirma.Secuencial;

    /// <summary>Metodo "mas fuerte" entre los firmantes (se muestra en la bandeja).</summary>
    public MetodoFirma Metodo { get; set; } = MetodoFirma.Otp;

    public Guid? CreadoPorPersonaId { get; set; }
    public string CreadoPorNombre { get; set; } = string.Empty;
    public DateTimeOffset? EnviadoAt { get; set; }
    public DateTimeOffset? VenceAt { get; set; }
    public string? Mensaje { get; set; }

    /// <summary>Documento original (PDF) en el storage; se sirve por API, nunca por URL publica.</summary>
    public string DocumentoNombre { get; set; } = string.Empty;
    public string DocumentoKey { get; set; } = string.Empty;
    public long DocumentoBytes { get; set; }

    /// <summary>SHA-256 del PDF original: no cambia mientras el sobre exista (regla de inmutabilidad).</summary>
    public string DocumentoHash { get; set; } = string.Empty;

    /// <summary>PDF final sellado (original + hoja de evidencias) y su SHA-256. Solo cuando queda Firmada.</summary>
    public string? FirmadoKey { get; set; }
    public string? FirmadoHash { get; set; }
    public DateTimeOffset? SelladoAt { get; set; }

    public DateTimeOffset? CanceladoAt { get; set; }
    public string? MotivoCancelacion { get; set; }

    /// <summary>Origen del sobre (acta, contrato, PQRSD...). Modulo en minusculas + id + etiqueta legible.</summary>
    public string? RelacionadoModulo { get; set; }
    public Guid? RelacionadoId { get; set; }
    public string? RelacionadoEtiqueta { get; set; }

    /// <summary>Documento del archivo central donde quedo el PDF firmado (Ola 3).</summary>
    public Guid? DocumentoArchivoId { get; set; }

    public List<FirmanteSolicitud> Firmantes { get; set; } = new();
    public List<EventoFirma> Eventos { get; set; } = new();
}

/// <summary>Firmante de un sobre. Interno = persona con usuario en la copropiedad; externo = nombre + correo.</summary>
public class FirmanteSolicitud : TenantEntity
{
    public Guid SolicitudId { get; set; }
    public SolicitudFirma? Solicitud { get; set; }

    /// <summary>1..N. En secuencial define el turno.</summary>
    public int Orden { get; set; }

    /// <summary>Persona del firmante interno (personas es global: se valida contra el tenant al crear).</summary>
    public Guid? PersonaId { get; set; }

    public string Nombre { get; set; } = string.Empty;
    public string? Email { get; set; }
    public bool Externo { get; set; }
    public string Rol { get; set; } = string.Empty;
    public MetodoFirma Metodo { get; set; } = MetodoFirma.Otp;
    public EstadoFirmante Estado { get; set; } = EstadoFirmante.Pendiente;

    public DateTimeOffset? VistoAt { get; set; }
    public DateTimeOffset? FirmadoAt { get; set; }
    public string? Ip { get; set; }
    public string? UserAgent { get; set; }
    public string? Motivo { get; set; }

    /// <summary>Firma: modo + imagen PNG en el storage (dibujada, escrita o la de Mi Perfil) + texto si fue escrita.</summary>
    public ModoFirma? FirmaModo { get; set; }
    public string? FirmaKey { get; set; }
    public string? FirmaTexto { get; set; }

    /// <summary>Codigo OTP pendiente (hash, nunca el codigo), vencimiento e intentos fallidos.</summary>
    public string? OtpHash { get; set; }
    public DateTimeOffset? OtpExpira { get; set; }
    public int OtpIntentos { get; set; }

    /// <summary>Enlace publico del firmante externo (Ola 2): hash del token y vencimiento.</summary>
    public string? TokenHash { get; set; }
    public DateTimeOffset? TokenExpira { get; set; }

    /// <summary>Ultimo aviso enviado a este firmante (le toco o recordatorio).</summary>
    public DateTimeOffset? UltimoAvisoAt { get; set; }
}

/// <summary>Trazabilidad del sobre. APPEND-ONLY: es la base del sello de evidencias.</summary>
public class EventoFirma : TenantEntity
{
    public Guid SolicitudId { get; set; }
    public SolicitudFirma? Solicitud { get; set; }
    public TipoEventoFirma Tipo { get; set; }
    public string Quien { get; set; } = string.Empty;
    public string Detalle { get; set; } = string.Empty;
    public string? Ip { get; set; }

    /// <summary>Orden estable dentro del sobre (varios eventos de un mismo guardado comparten CreatedAt).</summary>
    public long Secuencia { get; set; }
}

/// <summary>Configuracion de firmas de la copropiedad (una fila por tenant; sin fila = valores por defecto).</summary>
public class FirmaConfiguracion : TenantEntity
{
    public bool PermiteSimple { get; set; } = true;
    public bool PermiteOtp { get; set; } = true;
    public bool RecordatoriosAutomaticos { get; set; } = true;
    public int DiasRecordatorio { get; set; } = 2;
    public int DiasVencimiento { get; set; } = 15;
    public ModalidadFirma ModalidadPorDefecto { get; set; } = ModalidadFirma.Secuencial;
    public MetodoFirma MetodoPorDefecto { get; set; } = MetodoFirma.Otp;
}
