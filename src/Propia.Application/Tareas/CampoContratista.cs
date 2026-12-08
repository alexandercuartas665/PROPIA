namespace Propia.Application.Tareas;

/// <summary>
/// Campo "Contratista" de los tableros (plan del cliente 2026-11-16, ola 2a): campo propio tipo Directorio que
/// se siembra en todo tablero (los existentes por la migracion AddCampoContratistaTableros, los nuevos al crearlos).
/// Mantenimiento lo llena con el proveedor de la intervencion. El usuario lo puede renombrar, archivar o borrar;
/// se reconoce por etiqueta + tipo Directorio (si lo renombran, Mantenimiento deja de llenarlo).
/// </summary>
public static class CampoContratista
{
    public const string Label = "Contratista";
    public const string Descripcion = "Proveedor o contratista que ejecuta el trabajo. Mantenimiento lo llena con el proveedor.";
}
