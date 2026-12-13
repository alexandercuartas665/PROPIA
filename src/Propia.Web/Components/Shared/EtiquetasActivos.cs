using Propia.Domain.Enums;

namespace Propia.Web.Components.Shared;

/// <summary>
/// Etiquetas en espanol (con tildes) de los enums de equipos y zonas comunes para las fichas y formularios.
/// El valor guardado sigue siendo el enum; esto solo evita mostrar el nombre interno ("EnMantenimiento",
/// "Climatizacion"). Las tablas usan el catalogo de listas (que puede renombrarse por copropiedad).
/// </summary>
public static class EtiquetasActivos
{
    public static string Categoria(CategoriaEquipo c) => c switch
    {
        CategoriaEquipo.Climatizacion => "Climatizaci\u00f3n",
        CategoriaEquipo.Recreacion => "Recreaci\u00f3n",
        _ => c.ToString()
    };

    public static string Categoria(CategoriaZonaComun c) => c switch
    {
        CategoriaZonaComun.Circulacion => "Circulaci\u00f3n",
        _ => c.ToString()
    };

    public static string Estado(EstadoZonaComunMantenimiento e) => e switch
    {
        EstadoZonaComunMantenimiento.EnMantenimiento => "En mantenimiento",
        _ => e.ToString()
    };

    public static string Estado(EstadoEquipoActivo e) => e switch
    {
        EstadoEquipoActivo.EnMantenimiento => "En mantenimiento",
        EstadoEquipoActivo.FueraDeServicio => "Fuera de servicio",
        _ => e.ToString()
    };
}
