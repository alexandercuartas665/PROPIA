using System.Globalization;
using Propia.Application.Canales;
using Propia.Domain.Enums;

namespace Propia.Web.Components.Shared;

/// <summary>
/// Modulo Canales: helpers de presentacion compartidos por la pagina /canales y sus modales. Espejo de las
/// funciones ini/hue/avStyle/hm/diaLbl/tipoLbl/previewTexto de la maqueta replica/js/mod-canales.js.
/// </summary>
public static class CanalesUi
{
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");

    /// <summary>Logo de WhatsApp (relleno = currentColor; el color lo pone el CSS con tokens).</summary>
    public static string SvgWhatsApp(string? estilo = null, string? clase = null) =>
        "<svg" + (clase is null ? "" : $" class=\"{clase}\"") + (estilo is null ? "" : $" style=\"{estilo}\"")
        + " viewBox=\"0 0 24 24\" fill=\"currentColor\" aria-hidden=\"true\"><path d=\"M12.04 2C6.58 2 2.13 6.45 2.13 11.91c0 1.75.46 3.45 1.32 4.95L2 22l5.25-1.38c1.45.79 3.08 1.21 4.79 1.21h.01c5.46 0 9.91-4.45 9.91-9.91 0-2.65-1.03-5.14-2.9-7.01A9.82 9.82 0 0 0 12.04 2zm0 1.8c2.17 0 4.2.85 5.74 2.38a8.08 8.08 0 0 1 2.38 5.73c0 4.48-3.65 8.12-8.13 8.12-1.52 0-3-.41-4.3-1.19l-.31-.18-3.12.82.83-3.04-.2-.31a8.07 8.07 0 0 1-1.25-4.32c0-4.48 3.65-8.12 8.13-8.12zm-2.54 4.3c-.15 0-.4.06-.61.28-.21.22-.8.78-.8 1.9 0 1.12.82 2.21.93 2.36.12.15 1.6 2.56 3.96 3.49 1.96.77 2.36.62 2.79.58.43-.04 1.37-.56 1.56-1.1.19-.54.19-1 .14-1.1-.06-.09-.21-.15-.43-.26-.22-.11-1.37-.68-1.58-.75-.21-.08-.37-.11-.52.11-.15.22-.59.75-.73.9-.13.15-.27.17-.49.06-.22-.11-.95-.35-1.8-1.11-.67-.6-1.12-1.33-1.25-1.55-.13-.22-.01-.34.1-.45.1-.1.22-.26.33-.39.11-.13.14-.22.22-.37.07-.15.04-.28-.02-.39-.06-.11-.5-1.26-.71-1.72-.17-.4-.35-.4-.5-.41h-.43z\"/></svg>";

    /// <summary>Minusculas sin tildes, para filtrar el autocompletado de @menciones.</summary>
    public static string Norm(string? s)
    {
        var d = (s ?? "").ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString();
    }

    public static string Iniciales(string? nombre)
    {
        var p = (nombre ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var s = (p.Length > 0 ? p[0][..1] : "") + (p.Length > 1 ? p[1][..1] : "");
        return s.Length == 0 ? "?" : s.ToUpperInvariant();
    }

    private static int Hue(string? s)
    {
        var h = 0;
        foreach (var c in s ?? "") h = (h * 31 + c) % 360;
        return h;
    }

    /// <summary>Fondo del avatar: proveedor naranja, residente verde, internos por hash del nombre.</summary>
    public static string AvatarStyle(string? nombre, ClaseMiembroCanal? clase) => clase switch
    {
        ClaseMiembroCanal.Proveedor => "background:hsl(28,70%,50%)",
        ClaseMiembroCanal.Residente => "background:hsl(150,46%,42%)",
        _ => $"background:hsl({Hue(nombre)},52%,52%)",
    };

    public static DateTimeOffset Local(DateTimeOffset d) => d.ToOffset(Colombia);

    public static string Hora(DateTimeOffset d) => Local(d).ToString("HH:mm", Es);

    /// <summary>"Hoy", "Ayer" o la fecha corta ("3 dic.").</summary>
    public static string Dia(DateTimeOffset d)
    {
        var dia = Local(d).Date;
        var hoy = Local(DateTimeOffset.UtcNow).Date;
        if (dia == hoy) return "Hoy";
        if (dia == hoy.AddDays(-1)) return "Ayer";
        return dia.Year == hoy.Year ? dia.ToString("d MMM", Es) : dia.ToString("d MMM yyyy", Es);
    }

    public static string TipoLabel(TipoCanal t) => t switch
    {
        TipoCanal.Caso => "Caso",
        TipoCanal.Consulta => "Inteligente",
        _ => "Tema",
    };

    public static string TipoClase(TipoCanal t) => t switch
    {
        TipoCanal.Caso => "caso",
        TipoCanal.Consulta => "consulta",
        _ => "tema",
    };

    /// <summary>Texto de la fila del rail: hito tal cual, resumen generico, externos con su nombre adelante.</summary>
    public static string Preview(CanalMensajeDto? m)
    {
        if (m is null) return "Sin mensajes";
        if (m.Tipo == TipoMensajeCanal.Hito) return m.Texto;
        if (m.Tipo == TipoMensajeCanal.Resumen) return "Resumen del canal";
        return (m.AutorClase is null or ClaseMiembroCanal.Interno ? "" : m.AutorNombre + ": ") + m.Texto;
    }
}

/// <summary>Resultado del modal Invitar: equipo interno (varios) o un externo (Fase 4).</summary>
public sealed record CanalInvitarResultado(Propia.Application.Canales.InvitarCanalRequest? Internos, Propia.Application.Canales.InvitarExternoRequest? Externo);
