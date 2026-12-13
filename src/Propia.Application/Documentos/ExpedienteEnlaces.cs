using Propia.Domain.Enums;

namespace Propia.Application.Documentos;

// =====================================================================
// Ola 5 de Expedientes: enlace publico de un expediente. Quien tiene el enlace entra sin usuario y ve solo las
// carpetas que el solicitante puede ver (Lectura / Escritura, heredado; una Interna corta la rama). Sube solo en las de
// Escritura. PQRSD conserva su propio enlace de seguimiento (no usa este).
// =====================================================================

/// <summary>Enlace del expediente para el equipo (panel "Compartir").</summary>
public record ExpedienteEnlaceDto(
    Guid Id, string Token, DateTimeOffset CreadoAt, DateTimeOffset? VenceAt, bool Activo,
    int Accesos, DateTimeOffset? UltimoAccesoAt, int ArchivosRecibidos);

/// <summary>Carpeta del expediente que vera quien abra el enlace.</summary>
public record ExpedienteCarpetaCompartidaDto(Guid Id, string Ruta, bool PuedeSubir);

/// <summary>Panel "Compartir expediente": que se comparte y los enlaces que hay.</summary>
public record ExpedienteCompartirDto(
    Guid TenantId, Guid FolderId, IReadOnlyList<ExpedienteCarpetaCompartidaDto> Carpetas, IReadOnlyList<ExpedienteEnlaceDto> Enlaces);

/// <summary>Crear un enlace. VenceAt null = a los 30 dias; SinVencimiento = dura hasta que lo anulen.</summary>
public record CrearExpedienteEnlaceRequest(DateTimeOffset? VenceAt = null, bool SinVencimiento = false);

/// <summary>Cambiar el vencimiento (MERGE: solo lo que se envia).</summary>
public record ActualizarExpedienteEnlaceRequest(DateTimeOffset? VenceAt = null, bool? SinVencimiento = null);

// ----- Lo que ve quien abre el enlace -----

/// <summary>Url = descarga por la app que valida el enlace en cada pedido (nunca la URL directa del storage).</summary>
public record ExpedientePublicoArchivoDto(Guid Id, string Nombre, string Mime, long Tamano, DateTimeOffset Fecha, string Url);

public record ExpedientePublicoCarpetaDto(Guid Id, string Ruta, bool PuedeSubir, IReadOnlyList<ExpedientePublicoArchivoDto> Archivos);

public record ExpedientePublicoDto(
    string CopropiedadNombre, string? LogoUrl, string Titulo, string? Codigo, string Modulo, DateTimeOffset? VenceAt,
    IReadOnlyList<ExpedientePublicoCarpetaDto> Carpetas);

/// <summary>Reglas puras del enlace publico.</summary>
public static class ExpedienteEnlaceReglas
{
    public const int DiasPorDefecto = 30;
    /// <summary>Archivos que se pueden recibir por un mismo enlace.</summary>
    public const int MaxArchivosPorEnlace = 30;
    public const string SubidoPor = "Enviado desde el enlace";

    public static bool EstaActivo(DateTimeOffset? venceAt, DateTimeOffset? anuladoAt, DateTimeOffset ahora)
        => anuladoAt is null && (venceAt is null || venceAt > ahora);

    /// <summary>Vencimiento al crear: el pedido (si es futuro), ninguno, o a los 30 dias.</summary>
    public static DateTimeOffset? VencimientoInicial(CrearExpedienteEnlaceRequest req, DateTimeOffset ahora)
    {
        if (req.SinVencimiento) return null;
        if (req.VenceAt is { } v)
        {
            if (v <= ahora) throw new InvalidOperationException("La fecha de vencimiento ya pas\u00f3.");
            return v;
        }
        return ahora.AddDays(DiasPorDefecto);
    }

    /// <summary>
    /// Carpetas del expediente que ve el enlace, en orden de arbol. Se baja desde la raiz heredando el permiso del
    /// solicitante (una carpeta sin permiso propio toma el del padre); una Interna corta la rama. Se listan solo las que
    /// quedan en Lectura o Escritura (la raiz o una carpeta sin permiso efectivo no muestran sus archivos). Se sube solo
    /// donde el permiso efectivo es Escritura.
    /// </summary>
    public static IReadOnlyList<(Guid Id, string Ruta, bool PuedeSubir)> CarpetasVisibles(
        Guid raizId, RolVistaFolder? rolRaiz, IReadOnlyList<(Guid Id, Guid? ParentId, string Nombre, int Orden, RolVistaFolder? RolVista)> folders)
    {
        var res = new List<(Guid, string, bool)>();
        var hijos = folders.Where(f => f.ParentId is not null).ToLookup(f => f.ParentId!.Value);
        void Bajar(Guid id, RolVistaFolder? efectivo, string ruta)
        {
            if (efectivo is RolVistaFolder.Escritura or RolVistaFolder.Lectura && ruta.Length > 0)
                res.Add((id, ruta, efectivo == RolVistaFolder.Escritura));
            foreach (var h in hijos[id].OrderBy(h => h.Orden).ThenBy(h => h.Nombre, StringComparer.OrdinalIgnoreCase))
            {
                var rol = h.RolVista ?? efectivo;
                if (rol == RolVistaFolder.Interna) continue;
                Bajar(h.Id, rol, ruta.Length == 0 ? h.Nombre : $"{ruta} / {h.Nombre}");
            }
        }
        if (rolRaiz == RolVistaFolder.Interna) return res;
        Bajar(raizId, rolRaiz, "");
        return res;
    }
}

public interface IExpedienteEnlacesService
{
    /// <summary>Null si la carpeta no es el expediente de un registro (o es de PQRSD, que tiene su propio enlace).</summary>
    Task<ExpedienteCompartirDto?> CompartirAsync(Guid folderId, CancellationToken ct);
    Task<ExpedienteEnlaceDto?> CrearAsync(Guid folderId, CrearExpedienteEnlaceRequest req, CancellationToken ct);
    /// <summary>Carpeta del expediente del enlace (para autorizar), o null si no existe en la copropiedad.</summary>
    Task<Guid?> FolderDeEnlaceAsync(Guid enlaceId, CancellationToken ct);
    Task<ExpedienteEnlaceDto?> ActualizarAsync(Guid enlaceId, ActualizarExpedienteEnlaceRequest req, CancellationToken ct);
    Task<bool> AnularAsync(Guid enlaceId, CancellationToken ct);

    // ----- Publico (sin sesion) -----
    Task<ExpedientePublicoDto?> ObtenerPublicoAsync(Guid tenantId, string token, CancellationToken ct);
    /// <summary>Null si el enlace no sirve. InvalidOperation con mensaje claro si la carpeta no recibe archivos.</summary>
    Task<ExpedientePublicoDto?> SubirPublicoAsync(Guid tenantId, string token, Guid carpetaId, string nombreArchivo,
        string mime, long tamano, Stream contenido, CancellationToken ct);
    /// <summary>
    /// Contenido de un archivo del enlace: null si el enlace no sirve (vencido / anulado / otra copropiedad) o si el
    /// documento no esta en una carpeta que el enlace deja ver. Asi anular corta tambien las descargas.
    /// </summary>
    Task<ExpedientePublicoDescargaDto?> DescargarPublicoAsync(Guid tenantId, string token, Guid documentoId, CancellationToken ct);
}

/// <summary>Archivo que se entrega por el enlace publico (sale por la app, no por la URL del storage).</summary>
public record ExpedientePublicoDescargaDto(byte[] Contenido, string Mime, string Nombre);
