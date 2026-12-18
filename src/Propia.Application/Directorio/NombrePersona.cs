namespace Propia.Application.Directorio;

/// <summary>
/// Parte un nombre completo escrito en una sola casilla en nombres y apellidos. Convencion
/// colombiana: dos apellidos al final. Antes se partia en el primer espacio y "Ana Valeria Mesa Ruiz"
/// quedaba "Ana" / "Valeria Mesa Ruiz".
/// </summary>
public static class NombrePersona
{
    /// <summary>
    /// Parte <paramref name="completo"/>. Si se conocen los nombres/apellidos actuales y el texto no
    /// cambio (o solo cambio una de las dos partes), se respeta la division que ya tenia la persona.
    /// </summary>
    public static (string Nombres, string Apellidos) Partir(string? completo, string? nombresActual = null, string? apellidosActual = null)
    {
        var limpio = string.Join(' ', (completo ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var n0 = string.Join(' ', (nombresActual ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var a0 = string.Join(' ', (apellidosActual ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (n0.Length > 0 || a0.Length > 0)
        {
            if (string.Equals(limpio, (n0 + " " + a0).Trim(), StringComparison.Ordinal)) return (n0, a0);
            // Los apellidos siguen al final: cambiaron los nombres (p. ej. se agrego un segundo nombre).
            if (a0.Length > 0 && limpio.EndsWith(" " + a0, StringComparison.Ordinal)) return (limpio[..^(a0.Length + 1)], a0);
            // Los nombres siguen al inicio: cambiaron los apellidos.
            if (n0.Length > 0 && limpio.StartsWith(n0 + " ", StringComparison.Ordinal)) return (n0, limpio[(n0.Length + 1)..]);
        }
        var p = limpio.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return p.Length switch
        {
            0 => ("", ""),
            1 => (p[0], ""),
            2 => (p[0], p[1]),
            3 => (p[0], p[1] + " " + p[2]),
            _ => (string.Join(' ', p[..^2]), p[^2] + " " + p[^1]),
        };
    }
}
