using Propia.Domain.Enums;

namespace Propia.Application.Documentos;

/// <summary>
/// Acceso del usuario ACTUAL a las carpetas (Ola 3). Se arma una vez por request con: si es Administrador (bypass),
/// la matriz de Documentos de su rol activo, el mapa hijo->padre de los folders y sus reglas (rol activo + usuario).
/// </summary>
public sealed class AccesoFoldersContexto
{
    private static readonly IReadOnlyDictionary<Guid, NivelAccesoFolder> Vacio = new Dictionary<Guid, NivelAccesoFolder>();

    private readonly Func<AccionPermiso, bool> _matriz;
    private readonly IReadOnlyDictionary<Guid, Guid?> _padres;
    private readonly IReadOnlyDictionary<Guid, NivelAccesoFolder> _usuario;
    private readonly IReadOnlyDictionary<Guid, NivelAccesoFolder> _rol;
    private readonly Dictionary<Guid, NivelAccesoFolder?> _cache = new();

    public AccesoFoldersContexto(
        bool esAdministrador,
        Func<AccionPermiso, bool> matriz,
        IReadOnlyDictionary<Guid, Guid?> padres,
        IReadOnlyDictionary<Guid, NivelAccesoFolder> reglasUsuario,
        IReadOnlyDictionary<Guid, NivelAccesoFolder> reglasRol)
    {
        EsAdministrador = esAdministrador;
        _matriz = matriz;
        _padres = padres;
        _usuario = reglasUsuario;
        _rol = reglasRol;
    }

    /// <summary>Contexto sin reglas que todo lo permite (procesos internos / Administrador).</summary>
    public static AccesoFoldersContexto Total() => new(true, _ => true, new Dictionary<Guid, Guid?>(), Vacio, Vacio);

    public bool EsAdministrador { get; }

    /// <summary>Hay alguna regla que afecte a este usuario (si no, todo se decide con la matriz como antes).</summary>
    public bool HayReglas => _usuario.Count + _rol.Count > 0;

    /// <summary>Cadena raiz -> hoja del folder (corta ciclos defensivamente).</summary>
    public IReadOnlyList<Guid> Cadena(Guid folderId)
    {
        var cadena = new List<Guid>();
        var vistos = new HashSet<Guid>();
        Guid? cur = folderId;
        while (cur is { } c && vistos.Add(c))
        {
            cadena.Add(c);
            cur = _padres.TryGetValue(c, out var p) ? p : null;
        }
        cadena.Reverse();
        return cadena;
    }

    /// <summary>Nivel por reglas (null = sin regla en la cadena: decide la matriz).</summary>
    public NivelAccesoFolder? Nivel(Guid folderId)
    {
        if (!HayReglas) return null;
        if (_cache.TryGetValue(folderId, out var n)) return n;
        n = FolderAccesoReglas.NivelEfectivo(Cadena(folderId), _usuario, _rol);
        _cache[folderId] = n;
        return n;
    }

    /// <summary>folderId null = accion en el primer nivel (crear folder raiz): solo matriz.</summary>
    public bool Puede(Guid? folderId, AccionFolder accion)
    {
        if (EsAdministrador) return true;
        var nivel = folderId is { } id ? Nivel(id) : null;
        return FolderAccesoReglas.Puede(nivel, accion, _matriz);
    }

    public bool PuedeVer(Guid folderId) => Puede(folderId, AccionFolder.Ver);

    public AccesoFolderDto Acceso(Guid folderId) => new(
        Puede(folderId, AccionFolder.Ver), Puede(folderId, AccionFolder.Subir), Puede(folderId, AccionFolder.Editar),
        Puede(folderId, AccionFolder.Eliminar), Puede(folderId, AccionFolder.Administrar));

    /// <summary>Quita del arbol las carpetas que el usuario no puede ver (con todo lo que contienen).</summary>
    public IReadOnlyList<FolderNodoDto> Podar(IReadOnlyList<FolderNodoDto> nodos)
    {
        if (EsAdministrador || !HayReglas) return nodos;
        return nodos.Where(n => PuedeVer(n.Id)).Select(n => n with { Hijos = Podar(n.Hijos) }).ToList();
    }
}

/// <summary>Evaluador de acceso por carpeta del usuario autenticado + gestion de las reglas (Ola 3).</summary>
public interface IAccesoFolders
{
    /// <summary>Contexto del usuario del request (memorizado por request).</summary>
    Task<AccesoFoldersContexto> ContextoAsync(CancellationToken ct);

    Task<Guid?> FolderDeDocumentoAsync(Guid documentoId, CancellationToken ct);

    /// <summary>Folder dueno de un campo de metadatos (el del folder o el del documento dueno).</summary>
    Task<Guid?> FolderDeCampoAsync(Guid campoId, CancellationToken ct);

    Task<FolderPermisosDto?> PermisosAsync(Guid folderId, CancellationToken ct);

    /// <summary>Reemplaza las reglas propias del folder. InvalidOperation si una regla es invalida.</summary>
    Task<bool> GuardarPermisosAsync(Guid folderId, GuardarFolderPermisosRequest req, CancellationToken ct);
}
