namespace Propia.Application.Directorio;

/// <summary>
/// Validacion de formato de correo y telefono para el Directorio (spec 2.4 seccion 9, hallazgo T9).
/// Vacio es valido (son opcionales). Lanza InvalidOperationException con un mensaje para la persona.
/// </summary>
public static class ContactoValidacion
{
    public static bool EmailValido(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return true;
        var e = email.Trim();
        if (e.Length < 5 || e.Length > 254 || e.Contains(' ')) return false;
        var at = e.IndexOf('@');
        return at > 0 && at == e.LastIndexOf('@') && e.IndexOf('.', at) > at + 1 && !e.EndsWith('.');
    }

    /// <summary>7 a 15 digitos; se permiten espacios, guiones, puntos, parentesis, un + inicial y una extension final.</summary>
    public static bool TelefonoValido(string? telefono)
    {
        if (string.IsNullOrWhiteSpace(telefono)) return true;
        var t = System.Text.RegularExpressions.Regex.Replace(telefono.Trim(), @"\s*(ext\.?|x)\s*[0-9]{1,6}$", "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);   // "604 444 5566 ext 12"
        if (t.StartsWith('+')) t = t[1..];
        if (t.Any(c => !(char.IsDigit(c) || c is ' ' or '-' or '.' or '(' or ')'))) return false;
        var digitos = t.Count(char.IsDigit);
        return digitos is >= 7 and <= 15;
    }

    /// <summary>El valor limpio si es valido; null si viene vacio o mal escrito (para datos leidos por la IA).</summary>
    public static string? EmailONull(string? email) => !string.IsNullOrWhiteSpace(email) && EmailValido(email) ? email.Trim() : null;
    public static string? TelefonoONull(string? tel) => !string.IsNullOrWhiteSpace(tel) && TelefonoValido(tel) ? tel.Trim() : null;

    public static void Validar(string? email, string? telefono)
    {
        if (!EmailValido(email))
            throw new InvalidOperationException($"El correo '{email!.Trim()}' no es v\u00e1lido (ejemplo: nombre@dominio.com).");
        if (!TelefonoValido(telefono))
            throw new InvalidOperationException($"El tel\u00e9fono '{telefono!.Trim()}' no es v\u00e1lido: escribe de 7 a 15 d\u00edgitos.");
    }
}
