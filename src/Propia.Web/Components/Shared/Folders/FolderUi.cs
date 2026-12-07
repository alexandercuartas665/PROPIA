using Propia.Domain.Enums;

namespace Propia.Web.Components.Shared.Folders;

/// <summary>Helpers de presentacion compartidos por los componentes de Folders (Documentos v2).</summary>
public static class FolderUi
{
    /// <summary>Clase CSS de la CATEGORIA del tipo (Basicos / Fecha / Seleccion / Relacion / Otros); colores por tokens.</summary>
    public static string CatClase(TipoCampoTablero t) => t switch
    {
        TipoCampoTablero.Texto or TipoCampoTablero.AreaTexto or TipoCampoTablero.Numero or TipoCampoTablero.Moneda or TipoCampoTablero.Porcentaje or TipoCampoTablero.ModuloContributivo => "cat-basico",
        TipoCampoTablero.Fecha or TipoCampoTablero.FechaHora or TipoCampoTablero.Hora => "cat-fecha",
        TipoCampoTablero.Seleccion or TipoCampoTablero.Booleano => "cat-sel",
        TipoCampoTablero.Usuario or TipoCampoTablero.Directorio => "cat-rel",
        _ => "cat-otro"
    };

    public static string TipoCorto(TipoCampoTablero t) => t switch
    {
        TipoCampoTablero.Texto => "Texto",
        TipoCampoTablero.AreaTexto => "Texto largo",
        TipoCampoTablero.Numero => "Número",
        TipoCampoTablero.Moneda => "Moneda",
        TipoCampoTablero.Porcentaje => "Porcentaje",
        TipoCampoTablero.Fecha => "Fecha",
        TipoCampoTablero.FechaHora => "Fecha y hora",
        TipoCampoTablero.Hora => "Hora",
        TipoCampoTablero.Seleccion => "Selección",
        TipoCampoTablero.Booleano => "Sí / No",
        TipoCampoTablero.Telefono => "Teléfono",
        TipoCampoTablero.Email => "Email",
        TipoCampoTablero.Url => "URL",
        TipoCampoTablero.Usuario => "Usuario",
        TipoCampoTablero.Directorio => "Directorio",
        TipoCampoTablero.Formula => "Fórmula",
        _ => t.ToString()
    };

    public static string TipoIcon(TipoCampoTablero t) => t switch
    {
        TipoCampoTablero.Texto => "fi-rr-text",
        TipoCampoTablero.AreaTexto => "fi-rr-align-left",
        TipoCampoTablero.Numero => "fi-rr-calculator",
        TipoCampoTablero.Moneda => "fi-rr-usd-circle",
        TipoCampoTablero.Porcentaje => "fi-rr-percentage",
        TipoCampoTablero.Fecha => "fi-rr-calendar",
        TipoCampoTablero.FechaHora or TipoCampoTablero.Hora => "fi-rr-clock",
        TipoCampoTablero.Seleccion => "fi-rr-caret-circle-down",
        TipoCampoTablero.Booleano => "fi-rr-checkbox",
        TipoCampoTablero.Telefono => "fi-rr-phone-call",
        TipoCampoTablero.Email => "fi-rr-envelope",
        TipoCampoTablero.Url => "fi-rr-link-alt",
        TipoCampoTablero.Usuario => "fi-rr-user",
        TipoCampoTablero.Directorio => "fi-rr-address-book",
        TipoCampoTablero.Formula => "fi-rr-calculator-money",
        _ => "fi-rr-text"
    };

    /// <summary>Etiqueta y clase del badge de extension de una miniatura (PDF / DOC / XLS / IMG / otro).</summary>
    public static (string Label, string Clase) ExtBadge(string? nombreArchivo)
    {
        var ext = (System.IO.Path.GetExtension(nombreArchivo ?? "") ?? "").TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "pdf" => ("PDF", "ext-pdf"),
            "doc" or "docx" or "odt" or "rtf" => ("DOC", "ext-doc"),
            "xls" or "xlsx" or "xlsm" or "csv" or "tsv" or "ods" => ("XLS", "ext-xls"),
            "ppt" or "pptx" => ("PPT", "ext-doc"),
            "png" or "jpg" or "jpeg" or "gif" or "webp" or "bmp" => ("IMG", "ext-img"),
            "" => ("DOC", "ext-otro"),
            _ => (ext.ToUpperInvariant().Length > 4 ? ext.ToUpperInvariant()[..4] : ext.ToUpperInvariant(), "ext-otro")
        };
    }

    /// <summary>Nombre amable del tipo de archivo (estilo Drive): PDF, Word, Excel, PowerPoint, Imagen o la extension.</summary>
    public static string TipoNombre(string? nombreArchivo)
    {
        var ext = (System.IO.Path.GetExtension(nombreArchivo ?? "") ?? "").TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "" => "Documento",
            "pdf" => "PDF",
            "doc" or "docx" or "odt" or "rtf" => "Word",
            "xls" or "xlsx" or "xlsm" or "csv" or "tsv" or "ods" => "Excel",
            "ppt" or "pptx" => "PowerPoint",
            "png" or "jpg" or "jpeg" or "gif" or "webp" or "bmp" => "Imagen",
            _ => ext.ToUpperInvariant()
        };
    }

    /// <summary>Iniciales (1-2 letras) para el avatar del propietario.</summary>
    public static string Iniciales(string? nombre)
    {
        var p = (nombre ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (p.Length == 0) return "?";
        return (p[0][..1] + (p.Length > 1 ? p[^1][..1] : "")).ToUpperInvariant();
    }

    /// <summary>
    /// Presentacion del permiso del solicitante (mismos iconos/colores que el panel del expediente en el PQR):
    /// Escritura = ve y sube, Lectura = solo lee, Interna = oculta. Clase fperm--rw / --ro / --int.
    /// </summary>
    public static (string Texto, string Clase, string Icono) Permiso(RolVistaFolder r) => r switch
    {
        RolVistaFolder.Escritura => ("El solicitante ve y sube", "rw", "fi-rr-cloud-upload"),
        RolVistaFolder.Lectura => ("El solicitante solo lee", "ro", "fi-rr-lock"),
        _ => ("Interna · oculta al solicitante", "int", "fi-rr-eye-crossed")
    };

    /// <summary>
    /// Etiqueta corta de la columna/filtro ACCESO del modo PLANO (maqueta: Ve y sube / Solo lee / Interna). Clase
    /// acc--rw / --ro / --int / --none. Null = la carpeta no fija permiso al solicitante (sin definir).
    /// </summary>
    public static (string Texto, string Clase, string Icono) AccesoInfo(RolVistaFolder? r) => r switch
    {
        RolVistaFolder.Escritura => ("Ve y sube", "rw", "fi-rr-cloud-upload"),
        RolVistaFolder.Lectura => ("Solo lee", "ro", "fi-rr-lock"),
        RolVistaFolder.Interna => ("Interna", "int", "fi-rr-eye-crossed"),
        _ => ("Sin definir", "none", "fi-rr-minus-circle")
    };

    public static string AccesoClave(RolVistaFolder? r) => AccesoInfo(r).Clase;

    /// <summary>Permiso que una carpeta hereda de sus ancestros (el del mas cercano que lo fije; null = ninguno).</summary>
    public static RolVistaFolder? Heredado(IEnumerable<Propia.Application.Documentos.FolderNodoDto>? arbol, Guid id)
    {
        RolVistaFolder? res = null;
        bool Visitar(Propia.Application.Documentos.FolderNodoDto n, RolVistaFolder? her)
        {
            if (n.Id == id) { res = her; return true; }
            var ef = n.RolVista ?? her;
            foreach (var h in n.Hijos) if (Visitar(h, ef)) return true;
            return false;
        }
        foreach (var r in arbol ?? Enumerable.Empty<Propia.Application.Documentos.FolderNodoDto>()) if (Visitar(r, null)) break;
        return res;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "-";
        string[] units = { "B", "KB", "MB", "GB" };
        var i = 0; double size = bytes;
        while (size >= 1024 && i < units.Length - 1) { size /= 1024; i++; }
        return $"{size:0.#} {units[i]}";
    }
}
