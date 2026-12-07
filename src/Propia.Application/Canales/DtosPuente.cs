using Propia.Application.InfraestructuraIa;
using Propia.Domain.Enums;

namespace Propia.Application.Canales;

// Modulo Canales, Fase 4 (2026-12-06): puente a residentes y proveedores (WhatsApp o enlace acotado).

/// <summary>
/// Externo que se puede invitar al canal. Regla de privacidad FIJA: solo personas o empresas ligadas a un registro de
/// la fuente del canal (radicador del PQRSD; proveedor del contrato o del equipo). RegistroId = registro que lo acota.
/// </summary>
public record CanalCandidatoExternoDto(
    string EntidadTipo,
    Guid EntidadId,
    string Nombre,
    string Rol,
    ClaseMiembroCanal Clase,
    string? Telefono,
    Guid RegistroId,
    string RegistroCodigo,
    bool YaEsMiembro);

/// <summary>Invitar un externo: entra acotado a su registro, por WhatsApp (si tiene telefono) o por enlace personal.</summary>
public record InvitarExternoRequest(string EntidadTipo, Guid EntidadId, Guid RegistroId, ViaCanal Via);

/// <summary>Resultado de invitar un externo. Enlace = URL personal (solo via Enlace).</summary>
public record CanalInvitacionExternaDto(CanalMiembroDto Miembro, string? Enlace);

/// <summary>Vista publica (enlace personal) de un canal: solo lo que el externo puede ver.</summary>
public record CanalPublicoDto(
    string Canal,
    string Copropiedad,
    string? Registro,
    string Miembro,
    IReadOnlyList<CanalMensajePublicoDto> Mensajes);

public record CanalMensajePublicoDto(Guid Id, TipoMensajeCanal Tipo, string? AutorNombre, bool EsMio, string Texto, DateTimeOffset CreatedAt);

public record EnviarMensajePublicoRequest(string Texto);

/// <summary>Puente de WhatsApp de Canales (entrada y salida).</summary>
public interface ICanalPuenteService
{
    /// <summary>
    /// Entrada: si el telefono es de un externo de un canal abierto, el mensaje se guarda en ese canal (no va a la bandeja
    /// de Conversaciones). True = se enruto (o ya estaba: idempotente por ExternalId).
    /// </summary>
    Task<bool> TryIngresarAsync(Guid tenantId, string telefono, IngestMessageRequest payload, Guid? lineId, CancellationToken ct);

    /// <summary>Salida: envia por WhatsApp los mensajes pendientes (de un canal, o de toda la copropiedad actual). Devuelve cuantos.</summary>
    Task<int> EnviarPendientesAsync(Guid? canalId, CancellationToken ct);
}

/// <summary>Enlace personal (firmado, 30 dias) de un externo a su canal.</summary>
public interface ICanalEnlaceService
{
    string Emitir(Guid tenantId, Guid canalId, Guid miembroId);
    (Guid TenantId, Guid CanalId, Guid MiembroId)? Validar(string? token);
}

/// <summary>Lado publico del enlace personal (sin sesion): ver y escribir en el canal acotado.</summary>
public interface ICanalPublicoService
{
    Task<CanalPublicoDto?> ObtenerAsync(Guid tenantId, string token, CancellationToken ct);
    Task<CanalMensajePublicoDto?> EnviarAsync(Guid tenantId, string token, EnviarMensajePublicoRequest req, CancellationToken ct);
}
