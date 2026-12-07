namespace Propia.Domain.Enums;

/// <summary>
/// Como ve la copropiedad sus documentos (Documentos + expedientes de PQRSD, Tareas, Contratos y Polizas). Lo fija
/// el Super Admin por copropiedad; no es preferencia del usuario.
/// Carpetas = arbol navegable (comportamiento de siempre). Plano = sin arbol ni directorios: /documentos queda en el
/// Archivo central y cada expediente es UNA lista con columna ACCESO (derivada del permiso del solicitante de la
/// subcarpeta donde esta el archivo; las subcarpetas siguen existiendo, por eso el cambio de modo no mueve datos).
/// </summary>
public enum ModeloExpediente
{
    Carpetas = 0,
    Plano = 1
}
