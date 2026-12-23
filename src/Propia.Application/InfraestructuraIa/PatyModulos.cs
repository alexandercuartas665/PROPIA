namespace Propia.Application.InfraestructuraIa;

/// <summary>Modulo al que pertenece una conversacion del panel de Paty: el primer tramo de la ruta, con sus sinonimos unidos
/// ("pqrs" y "pqrsd" son el mismo). Null = general (se creo en /paty).</summary>
public static class PatyModulos
{
    public const int MaxLargo = 60;

    private static readonly Dictionary<string, (string Clave, string Nombre)> Conocidos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tareas"] = ("tareas", "Tareas"),
        ["tableros"] = ("tareas", "Tareas"),
        ["pqrs"] = ("pqrsd", "PQRSD"),
        ["pqrsd"] = ("pqrsd", "PQRSD"),
        ["mi-copropiedad"] = ("mi-copropiedad", "Mi Copropiedad"),
        ["dashboard-copropiedad"] = ("inicio", "Inicio"),
        ["dashboard"] = ("inicio", "Inicio"),
        ["dashboard-ph"] = ("inicio", "Inicio"),
        ["distribucion"] = ("unidades", "Unidades"),
        ["zonas-comunes"] = ("zonas-comunes", "Zonas comunes"),
        ["equipos-activos"] = ("equipos-activos", "Equipos y activos"),
        ["vehiculos"] = ("vehiculos", "Veh\u00edculos"),
        ["inicio"] = ("inicio", "Inicio"),
        ["servicios"] = ("servicios", "Servicios p\u00fablicos"),
        ["contratos"] = ("contratos", "Contratos"),
        ["seguros"] = ("seguros", "Seguros"),
        ["siniestros"] = ("siniestros", "Siniestros"),
        ["mantenimiento"] = ("mantenimiento", "Mantenimiento"),
        ["reservas"] = ("reservas", "Reservas"),
        ["asambleas"] = ("asambleas", "Asambleas"),
        ["comunicaciones"] = ("comunicaciones", "Comunicaciones"),
        ["documentos"] = ("documentos", "Documentos"),
        ["porteria"] = ("porteria", "Porter\u00eda"),
        ["cartera"] = ("cartera", "Cartera"),
        ["presupuesto"] = ("presupuesto", "Presupuesto"),
        ["calendario"] = ("calendario", "Calendario"),
        ["canales"] = ("canales", "Canales"),
        ["firmas"] = ("firmas", "Firmas"),
        ["usuarios"] = ("usuarios", "Usuarios"),
        ["directorio"] = ("directorio", "Directorio"),
        ["residentes"] = ("residentes", "Residentes"),
        ["reportes"] = ("reportes", "Reportes"),
    };

    /// <summary>Clave con la que se guarda. Acepta la ruta completa o solo el primer tramo. Null = sin modulo.</summary>
    public static string? Clave(string? moduloORuta)
    {
        var s = (moduloORuta ?? "").Trim().Trim('/').Split('/', '?', '#')[0].ToLowerInvariant();
        s = new string(s.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').ToArray());
        if (s.Length == 0 || s == "paty") return null;
        return Conocidos.TryGetValue(s, out var m) ? m.Clave : s.Length > MaxLargo ? s[..MaxLargo] : s;
    }

    /// <summary>Nombre para mostrar. Null = conversacion general.</summary>
    public static string? Nombre(string? clave)
        => string.IsNullOrEmpty(clave) ? null
            : Conocidos.Values.FirstOrDefault(m => m.Clave == clave).Nombre ?? char.ToUpperInvariant(clave[0]) + clave[1..].Replace('-', ' ');
}
