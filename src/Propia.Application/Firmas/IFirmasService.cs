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
}
