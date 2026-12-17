using System.Globalization;
using Propia.Domain.Enums;

namespace Propia.Web.Components.Shared.Firmas;

/// <summary>Helpers de presentacion del modulo Firmas (chips de estado, vencimiento, iniciales, fechas).</summary>
public static class FirmasUi
{
    private static readonly TimeSpan Co = TimeSpan.FromHours(-5);
    private static readonly CultureInfo Es = new("es-CO");

    public static string EstadoCss(EstadoSolicitudFirma e) => e switch
    {
        EstadoSolicitudFirma.Borrador => "frm-st--borrador",
        EstadoSolicitudFirma.Pendiente => "frm-st--pendiente",
        EstadoSolicitudFirma.EnProceso => "frm-st--proceso",
        EstadoSolicitudFirma.Firmada => "frm-st--firmado",
        EstadoSolicitudFirma.Rechazada => "frm-st--rechazado",
        EstadoSolicitudFirma.Vencida => "frm-st--vencido",
        _ => "frm-st--cancelado",
    };

    /// <summary>Color (token) de la barra de avance segun el estado.</summary>
    public static string EstadoTono(EstadoSolicitudFirma e) => e switch
    {
        EstadoSolicitudFirma.Borrador => "var(--propia-text-muted)",
        EstadoSolicitudFirma.Pendiente => "var(--propia-info-strong)",
        EstadoSolicitudFirma.EnProceso => "var(--propia-warn)",
        EstadoSolicitudFirma.Firmada => "var(--propia-ok)",
        EstadoSolicitudFirma.Rechazada => "var(--propia-danger)",
        EstadoSolicitudFirma.Vencida => "var(--propia-text-strong)",
        _ => "var(--propia-text-faint)",
    };

    public static string FirmanteCss(EstadoFirmante e) => e switch
    {
        EstadoFirmante.Visto => "frm-st--visto",
        EstadoFirmante.Firmado => "frm-st--firmado",
        EstadoFirmante.Rechazado => "frm-st--rechazado",
        _ => "frm-st--cancelado",
    };

    public static string FirmanteIcono(EstadoFirmante e) => e switch
    {
        EstadoFirmante.Visto => "fi-rr-eye",
        EstadoFirmante.Firmado => "fi-rr-badge-check",
        EstadoFirmante.Rechazado => "fi-rr-cross-circle",
        _ => "fi-rr-clock",
    };

    public static string EventoCss(TipoEventoFirma t) => t switch
    {
        TipoEventoFirma.Enviado or TipoEventoFirma.Recordatorio or TipoEventoFirma.CodigoEnviado => "frm-tl--enviado",
        TipoEventoFirma.Firmado => "frm-tl--firmado",
        TipoEventoFirma.Sellado => "frm-tl--sellado",
        TipoEventoFirma.Rechazado or TipoEventoFirma.CodigoIncorrecto => "frm-tl--rechazado",
        TipoEventoFirma.Cancelado => "frm-tl--cancelado",
        TipoEventoFirma.Vencido => "frm-tl--vencido",
        _ => "",
    };

    public static string EventoIcono(TipoEventoFirma t) => t switch
    {
        TipoEventoFirma.Creado => "fi-rr-plus-small",
        TipoEventoFirma.Enviado => "fi-rr-paper-plane",
        TipoEventoFirma.Visto => "fi-rr-eye",
        TipoEventoFirma.Firmado => "fi-rr-badge-check",
        TipoEventoFirma.Rechazado => "fi-rr-cross-circle",
        TipoEventoFirma.Sellado => "fi-rr-stamp",
        TipoEventoFirma.Cancelado => "fi-rr-ban",
        TipoEventoFirma.Recordatorio => "fi-rr-bell",
        TipoEventoFirma.Vencido => "fi-rr-hourglass-end",
        TipoEventoFirma.CodigoEnviado => "fi-rr-envelope",
        TipoEventoFirma.FirmanteAgregado => "fi-rr-user-add",
        TipoEventoFirma.CodigoIncorrecto => "fi-rr-shield-exclamation",
        _ => "fi-rr-circle",
    };

    public static string Iniciales(string? nombre)
    {
        var p = (nombre ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 0) return "?";
        return (p.Length == 1 ? p[0][..1] : p[0][..1] + p[1][..1]).ToUpperInvariant();
    }

    public static string Fecha(DateTimeOffset? t) => t is { } v ? v.ToOffset(Co).ToString("dd/MM/yyyy", Es) : "\u2014";
    public static string FechaHora(DateTimeOffset? t) => t is { } v ? v.ToOffset(Co).ToString("dd/MM/yyyy h:mm tt", Es) : "\u2014";

    /// <summary>Dias hasta el vencimiento (calendario Colombia). Negativo = vencido.</summary>
    public static int? DiasParaVencer(DateTimeOffset? vence)
    {
        if (vence is not { } v) return null;
        var hoy = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(Co).DateTime);
        var dia = DateOnly.FromDateTime(v.ToOffset(Co).DateTime);
        return dia.DayNumber - hoy.DayNumber;
    }

    /// <summary>Chip de vencimiento de la bandeja Por firmar: (clase, texto).</summary>
    public static (string Css, string Texto) Vence(DateTimeOffset? vence)
    {
        var d = DiasParaVencer(vence);
        if (d is null) return ("", "\u2014");
        if (d < 0) return ("frm-due--r", "Vencido");
        if (d == 0) return ("frm-due--a", "Hoy");
        return (d <= 3 ? "frm-due--a" : "frm-due--v", $"{d} d");
    }

    /// <summary>Etiqueta corta del modulo relacionado (se completa en la Ola 3 con Contratos/Asambleas).</summary>
    public static string Relacionado(string? modulo, string? etiqueta)
        => string.IsNullOrWhiteSpace(etiqueta) ? "\u2014" : etiqueta!;
}
