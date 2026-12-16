using Propia.Domain.Enums;

namespace Propia.Application.Firmas;

/// <summary>
/// Ola 4 (2026-12-16): aviso a otro modulo cuando un sobre relacionado con el queda Firmado y sellado. Cada handler
/// declara el modulo que atiende (SolicitudFirma.RelacionadoModulo, en minusculas). Hoy: "acta" (Asambleas).
/// Si el handler atiende el sobre, Firmas NO guarda el PDF firmado en Documentos: lo hace el modulo duenio.
/// </summary>
public interface IFirmaSelladaHandler
{
    string Modulo { get; }
    Task AlSellarAsync(FirmaSelladaInfo info, CancellationToken ct);
}

public record FirmaSelladaInfo(Guid SolicitudId, string Codigo, Guid RelacionadoId, string? FirmadoKey, string? FirmadoHash,
    DateTimeOffset SelladoAt, IReadOnlyList<FirmanteSelladoInfo> Firmantes);

public record FirmanteSelladoInfo(int Orden, string Rol, Guid? PersonaId, string Nombre, bool Externo, MetodoFirma Metodo,
    DateTimeOffset? FirmadoAt, string? Ip);
