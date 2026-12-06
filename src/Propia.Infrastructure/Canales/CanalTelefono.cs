namespace Propia.Infrastructure.Canales;

/// <summary>Telefonos del puente de WhatsApp de Canales: solo digitos, con indicativo de Colombia si llega de 10 digitos.</summary>
public static class CanalTelefono
{
    public static string? Normalizar(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var d = new string(valor.Where(char.IsDigit).ToArray());
        if (d.Length == 10 && d[0] == '3') d = "57" + d;   // celular colombiano sin indicativo
        return d.Length is >= 7 and <= 20 ? d : null;
    }

    /// <summary>Ultimos 10 digitos: comparacion tolerante a indicativo (igual que AgentContactoHelper.PhoneTail).</summary>
    public static string Cola(string telefono)
    {
        var d = new string(telefono.Where(char.IsDigit).ToArray());
        return d.Length <= 10 ? d : d[^10..];
    }
}
