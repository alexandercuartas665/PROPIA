using Propia.Domain.Enums;

namespace Propia.Application.Asambleas;

/// <summary>
/// Plazo de citacion (Ley 675 de 2001, art. 39): la asamblea ORDINARIA se convoca con una antelacion no inferior a
/// quince (15) dias calendario; la configuracion de la copropiedad puede subirlo, nunca bajarlo. Para la extraordinaria
/// (y consejo/comite) la ley no fija plazo: manda el reglamento, es decir, el plazo configurado.
/// Los dias son calendario: dias completos entre ahora y la fecha de la sesion.
/// </summary>
public static class PlazoCitacion
{
    public const int MinimoOrdinariaLey675 = 15;

    public static int Efectivo(TipoSesion tipo, int configurado)
        => tipo == TipoSesion.AsambleaOrdinaria ? Math.Max(MinimoOrdinariaLey675, configurado) : Math.Max(0, configurado);
}
