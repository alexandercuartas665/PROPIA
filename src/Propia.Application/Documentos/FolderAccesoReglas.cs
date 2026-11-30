using Propia.Domain.Enums;

namespace Propia.Application.Documentos;

/// <summary>
/// Reglas puras de acceso del EQUIPO INTERNO a las carpetas (Ola 3 de Expedientes).
/// Resolucion para una carpeta (cadena raiz -> hoja):
///  1. la excepcion del USUARIO mas cercana hacia arriba;
///  2. si no hay, la regla del ROL activo mas cercana hacia arriba;
///  3. si no hay ninguna, null = se decide con la matriz de permisos de Documentos (comportamiento previo).
/// SinAcceso en cualquier carpeta de la cadena oculta todo lo que contiene (como la carpeta Interna del solicitante).
/// El Administrador no pasa por aqui (bypass en el evaluador).
/// </summary>
public static class FolderAccesoReglas
{
    /// <summary>Nivel efectivo de la HOJA de la cadena (raiz primero). null = sin regla: decide la matriz.</summary>
    public static NivelAccesoFolder? NivelEfectivo(
        IReadOnlyList<Guid> cadenaRaizAHoja,
        IReadOnlyDictionary<Guid, NivelAccesoFolder> reglasUsuario,
        IReadOnlyDictionary<Guid, NivelAccesoFolder> reglasRol)
    {
        NivelAccesoFolder? usuario = null, rol = null;
        foreach (var id in cadenaRaizAHoja)
        {
            if (reglasUsuario.TryGetValue(id, out var u)) usuario = u;
            if (reglasRol.TryGetValue(id, out var r)) rol = r;
            if ((usuario ?? rol) == NivelAccesoFolder.SinAcceso) return NivelAccesoFolder.SinAcceso;
        }
        return usuario ?? rol;
    }

    /// <summary>Nivel minimo que exige cada accion cuando HAY regla en la cadena.</summary>
    public static NivelAccesoFolder NivelRequerido(AccionFolder accion) => accion switch
    {
        AccionFolder.Ver => NivelAccesoFolder.Ver,
        AccionFolder.Subir => NivelAccesoFolder.Subir,
        AccionFolder.Editar => NivelAccesoFolder.Editar,
        _ => NivelAccesoFolder.Administrar
    };

    /// <summary>
    /// Permiso de la matriz que decide la accion cuando NO hay regla (mismo gate que tenian los endpoints antes de
    /// la Ola 3). null = abierto al tenant (los GET de Documentos no exigen permiso).
    /// </summary>
    public static AccionPermiso? AccionMatriz(AccionFolder accion) => accion switch
    {
        AccionFolder.Ver => null,
        AccionFolder.Subir => AccionPermiso.Crear,
        AccionFolder.Editar => AccionPermiso.Editar,
        AccionFolder.Eliminar => AccionPermiso.Eliminar,
        _ => AccionPermiso.Editar   // Administrar (permisos, rol-vista) era Editar
    };

    public static bool Puede(NivelAccesoFolder? nivel, AccionFolder accion, Func<AccionPermiso, bool> matriz)
    {
        if (nivel is { } n) return n >= NivelRequerido(accion);
        return AccionMatriz(accion) is not { } a || matriz(a);
    }

    public static string Etiqueta(NivelAccesoFolder n) => n switch
    {
        NivelAccesoFolder.SinAcceso => "Sin acceso",
        NivelAccesoFolder.Ver => "Ver",
        NivelAccesoFolder.Subir => "Ver y subir",
        NivelAccesoFolder.Editar => "Editar",
        _ => "Administrar"
    };
}
