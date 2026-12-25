namespace Propia.Application.Comunicaciones;

/// <summary>Archivos que puede llevar un comunicado (spec 2.14 seccion 16): PDF, JPG o PNG, hasta 5 de 10 MB.</summary>
public static class ArchivoComunicado
{
    public const long MaxBytes = 10_000_000;
    public const int Maximo = 5;

    /// <summary>Tipo segun los primeros bytes; null si no es de los permitidos.</summary>
    public static (string Mime, string Extension)? Tipo(ReadOnlySpan<byte> contenido)
    {
        if (contenido.StartsWith("%PDF-"u8)) return ("application/pdf", ".pdf");
        if (contenido.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })) return ("image/jpeg", ".jpg");
        if (contenido.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 })) return ("image/png", ".png");
        return null;
    }
}
