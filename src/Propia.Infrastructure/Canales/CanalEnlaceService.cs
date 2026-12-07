using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Propia.Application.Canales;

namespace Propia.Infrastructure.Canales;

/// <summary>
/// Modulo Canales, Fase 4: enlace personal de un externo a su canal (mismo esquema que el enlace de Asambleas): token
/// firmado con DataProtection (las llaves viven en la BD), con vencimiento de 30 dias, que lleva copropiedad, canal y
/// miembro. Sin tabla: revocar = sacar al miembro del canal.
/// </summary>
public sealed class CanalEnlaceService : ICanalEnlaceService
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromDays(30);
    private readonly ITimeLimitedDataProtector _protector;

    public CanalEnlaceService(IDataProtectionProvider provider)
        => _protector = provider.CreateProtector("Propia.Canales.EnlaceExterno.v1").ToTimeLimitedDataProtector();

    public string Emitir(Guid tenantId, Guid canalId, Guid miembroId)
        => _protector.Protect($"{tenantId:N}|{canalId:N}|{miembroId:N}", DateTimeOffset.UtcNow + Vigencia);

    public (Guid TenantId, Guid CanalId, Guid MiembroId)? Validar(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        try
        {
            var p = _protector.Unprotect(token).Split('|');
            if (p.Length == 3 && Guid.TryParseExact(p[0], "N", out var t) && Guid.TryParseExact(p[1], "N", out var c)
                && Guid.TryParseExact(p[2], "N", out var m)) return (t, c, m);
        }
        catch (CryptographicException) { }
        catch (FormatException) { }
        return null;
    }
}
