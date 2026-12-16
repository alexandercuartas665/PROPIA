namespace Propia.Application.Firmas;

/// <summary>
/// Modulo Firmas (2026-12-16): sobres de firma electronica. Reglas del servidor (nunca del cliente):
/// - Turno: en paralelo le toca a todo firmante pendiente; en secuencial, solo cuando los de orden menor firmaron.
/// - Estado del sobre: un rechazo lo deja Rechazado; todos firmaron = Firmado (evento Sellado + PDF final con hoja de
///   evidencias); alguno firmo = En proceso; ninguno = Pendiente. Vencido y Cancelado son terminales de gestion.
/// - Ver: quien tiene FIRMAS Ver ve todas las solicitudes; los demas solo las que crearon o donde son firmantes.
/// - Gestionar (enviar, recordar, cancelar, agregar firmante, eliminar borrador): el autor o FIRMAS Editar/Eliminar.
/// - Firmar o rechazar: solo el propio firmante, en su turno. El PDF original no cambia (hash SHA-256 fijo).
/// </summary>
/// <summary>
/// Claves de HttpContext.Items donde la API deja la direccion y el navegador de la PERSONA que firma (la Web llama a
/// la API desde el servidor: la conexion directa seria la del servidor Web). Evidencia del sello.
/// </summary>
public static class FirmasContexto
{
    public const string ItemIp = "propia.firmas.ip";
    public const string ItemAgente = "propia.firmas.agente";
}

public interface IFirmasService
{
    Task<IReadOnlyList<FirmaResumenDto>> ListarAsync(Guid personaId, bool verTodo, CancellationToken ct);
    Task<int> CuentaPorFirmarAsync(Guid personaId, CancellationToken ct);
    Task<FirmaDetalleDto?> DetalleAsync(Guid id, Guid personaId, bool verTodo, bool gestionar, CancellationToken ct);
    Task<DocumentoFirmaDto?> DocumentoAsync(Guid id, bool firmado, Guid personaId, bool verTodo, CancellationToken ct);

    Task<FirmaDetalleDto> CrearAsync(CrearSolicitudFirmaRequest req, Guid personaId, CancellationToken ct);
    Task<bool> EnviarAsync(Guid id, Guid personaId, bool gestionar, CancellationToken ct);
    Task<bool> CancelarAsync(Guid id, string? motivo, Guid personaId, bool gestionar, CancellationToken ct);
    Task<bool> EliminarAsync(Guid id, Guid personaId, bool gestionar, CancellationToken ct);
    Task<int> RecordarAsync(Guid id, Guid personaId, bool gestionar, CancellationToken ct);
    Task<bool> AgregarFirmanteAsync(Guid id, NuevoFirmanteRequest req, Guid personaId, bool gestionar, CancellationToken ct);

    Task<bool> MarcarVistoAsync(Guid id, Guid personaId, CancellationToken ct);
    Task<CodigoOtpFirmaDto> SolicitarCodigoAsync(Guid id, Guid personaId, CancellationToken ct);
    Task<FirmaDetalleDto> FirmarAsync(Guid id, FirmarDocumentoRequest req, Guid personaId, CancellationToken ct);
    Task<FirmaDetalleDto> RechazarAsync(Guid id, string motivo, Guid personaId, CancellationToken ct);
    Task<MiFirmaGuardadaDto> MiFirmaGuardadaAsync(Guid personaId, CancellationToken ct);

    Task<FirmaConfiguracionDto> ConfiguracionAsync(CancellationToken ct);
    Task<FirmaConfiguracionDto> GuardarConfiguracionAsync(FirmaConfiguracionDto req, CancellationToken ct);
    Task<IReadOnlyList<FirmaCandidatoDto>> CandidatosAsync(Guid personaId, CancellationToken ct);

    // ---- Ola 2: firmantes externos por enlace (sin sesion) ----
    /// <summary>Ruta relativa del enlace de firma de un firmante externo (/publico/firma/{tenant}/{token}); null si no aplica.</summary>
    Task<string?> EnlaceFirmanteAsync(Guid id, Guid firmanteId, Guid personaId, bool gestionar, CancellationToken ct);
    /// <summary>Vuelve a enviar el enlace por correo a un firmante externo a quien le toca (lado solicitante).</summary>
    Task<bool> ReenviarEnlaceAsync(Guid id, Guid firmanteId, Guid personaId, bool gestionar, CancellationToken ct);
    Task<FirmaPublicaDto?> PublicoAsync(Guid tenantId, string token, CancellationToken ct);
    Task<bool> PublicoVistoAsync(Guid tenantId, string token, CancellationToken ct);
    Task<DocumentoFirmaDto?> PublicoDocumentoAsync(Guid tenantId, string token, CancellationToken ct);
    Task<CodigoOtpFirmaDto?> PublicoCodigoAsync(Guid tenantId, string token, CancellationToken ct);
    Task<FirmaPublicaDto?> PublicoFirmarAsync(Guid tenantId, string token, FirmarDocumentoRequest req, CancellationToken ct);
    Task<FirmaPublicaDto?> PublicoRechazarAsync(Guid tenantId, string token, string motivo, CancellationToken ct);

    /// <summary>Job (por copropiedad, con el tenant ya fijado): vence los sobres atrasados (aviso al autor) y manda los
    /// recordatorios automaticos segun la configuracion. Devuelve (vencidos, recordatorios).</summary>
    Task<(int Vencidos, int Recordatorios)> ProcesarPendientesAsync(CancellationToken ct);

    // ===== Ola 3: Documentos/Expedientes y Contratos =====
    /// <summary>Ultima solicitud (no cancelada ni borrador) de cada documento de Documentos/Expedientes.</summary>
    Task<IReadOnlyList<FirmaDocumentoEstadoDto>> EstadoDocumentosAsync(IReadOnlyList<Guid> documentoIds, Guid personaId, CancellationToken ct);
    /// <summary>PDFs cargados en el expediente del contrato (para "Enviar a firma" desde la ficha).</summary>
    Task<IReadOnlyList<FirmaPdfOrigenDto>> PdfsDeContratoAsync(Guid contratoId, CancellationToken ct);
}
