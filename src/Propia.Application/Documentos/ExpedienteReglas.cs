using Propia.Domain.Enums;

namespace Propia.Application.Documentos;

/// <summary>
/// Reglas puras del expediente por origen (PQRSD; luego Tareas): plantilla de subcarpetas por defecto y permisos
/// del SOLICITANTE por carpeta. El staff (gestor/admin) ve y sube en todo; las reglas solo restringen la vista del
/// solicitante (previsualizacion "Ver como" en el explorador y el link publico de seguimiento).
/// </summary>
public static class ExpedienteReglas
{
    public const string SistemaPqrsd = "pqrsd";
    public const string OrigenPqrsd = "Pqrsd";
    public const string SistemaContrato = "contrato";
    public const string OrigenContrato = "Contrato";
    public const string SistemaPoliza = "poliza";
    public const string OrigenPoliza = "Poliza";
    public const string SistemaTarea = "tarea";
    public const string OrigenTarea = "Tarea";
    public const string SistemaEquipo = "equipo";
    /// <summary>Mismo origen que ya usa Canales al guardar una conversacion en el expediente del equipo.</summary>
    public const string OrigenEquipo = "Equipo";
    public const string SistemaZona = "zona";
    public const string OrigenZona = "Zona";
    public const string SistemaSiniestro = "siniestro";
    public const string OrigenSiniestro = "Siniestro";
    public const string SistemaAsamblea = "asamblea";
    public const string OrigenAsamblea = "Asamblea";
    // Subcarpetas del expediente de asamblea que el sistema busca por nombre (plantilla del modelo General).
    public const string AsambleaConvocatoria = "Convocatoria";
    public const string AsambleaActa = "Acta firmada";
    public const string AsambleaAsistencia = "Listado de asistencia";
    public const string AsambleaPoderes = "Poderes";
    public const string SistemaUnidad = "unidad";
    public const string OrigenUnidad = "Unidad";
    // Residentes, Terceros y Usuarios llevan CADA UNO su expediente aunque sea la misma persona (Alex 2026-12-10):
    // el origen distingue el modulo y el id es el de la persona o empresa.
    public const string SistemaResidente = "residente";
    public const string OrigenResidente = "Residente";
    public const string SistemaTercero = "tercero";
    public const string OrigenTercero = "Tercero";
    public const string SistemaUsuario = "usuario";
    public const string OrigenUsuario = "Usuario";

    /// <summary>Modulos a los que se puede ligar una carpeta raiz (modelos de directorio del Super Admin).</summary>
    public static readonly IReadOnlyList<SistemaExpedienteDto> Sistemas = new[]
    {
        new SistemaExpedienteDto(SistemaPqrsd, "PQRSD"),
        new SistemaExpedienteDto(SistemaContrato, "Contratos"),
        new SistemaExpedienteDto(SistemaPoliza, "Seguros"),
        new SistemaExpedienteDto(SistemaTarea, "Tareas"),
        new SistemaExpedienteDto(SistemaEquipo, "Equipos"),
        new SistemaExpedienteDto(SistemaZona, "Zonas comunes"),
        new SistemaExpedienteDto(SistemaSiniestro, "Siniestros"),
        new SistemaExpedienteDto(SistemaAsamblea, "Asambleas"),
        new SistemaExpedienteDto(SistemaUnidad, "Unidades"),
        new SistemaExpedienteDto(SistemaResidente, "Residentes"),
        new SistemaExpedienteDto(SistemaTercero, "Terceros"),
        new SistemaExpedienteDto(SistemaUsuario, "Usuarios")
    };

    /// <summary>Modulos que HOY crean un expediente por registro (todos desde 2026-12-10).</summary>
    public static readonly IReadOnlySet<string> SistemasConExpediente = new HashSet<string> { SistemaPqrsd, SistemaTarea, SistemaContrato, SistemaPoliza, SistemaEquipo, SistemaZona, SistemaSiniestro,
        SistemaAsamblea, SistemaUnidad, SistemaResidente, SistemaTercero, SistemaUsuario };

    /// <summary>
    /// Expedientes con datos personales (cedulas, escrituras, contratos): solo los ve el equipo de la copropiedad. Las
    /// cuentas externas (Portal Residente, Terceros) no, salvo excepcion por usuario en los permisos de la carpeta.
    /// </summary>
    public static readonly IReadOnlySet<string> SistemasSoloEquipo = new HashSet<string> { SistemaUnidad, SistemaResidente, SistemaTercero, SistemaUsuario };

    public static bool EsSistema(string? clave) => Sistemas.Any(x => x.Clave == clave);

    /// <summary>
    /// Permiso EFECTIVO del solicitante: el propio de la carpeta o, si no tiene, el del ancestro mas cercano que lo
    /// fije (cadena ordenada de la raiz a la carpeta). Null = nadie lo fija: el solicitante navega pero no sube.
    /// </summary>
    public static RolVistaFolder? Efectiva(IEnumerable<RolVistaFolder?> cadenaRaizAHoja)
        => cadenaRaizAHoja.LastOrDefault(r => r is not null);

    public static string NombreSistema(string? clave) => Sistemas.FirstOrDefault(x => x.Clave == clave)?.Nombre ?? clave ?? "";

    /// <summary>Nombre y codigo de la carpeta raiz que agrupa los expedientes de un sistema.</summary>
    public static (string Nombre, string Codigo) RaizDe(string sistema) => sistema switch
    {
        SistemaPqrsd => ("PQRSD", "PQRSD"),
        _ => (NombreSistema(sistema), sistema.ToUpperInvariant())
    };

    /// <summary>Plantilla de fabrica de las subcarpetas del expediente de un sistema (se copia a la copropiedad).</summary>
    public static IReadOnlyList<(string Nombre, RolVistaFolder RolVista)> PlantillaBase(string sistema) => sistema switch
    {
        SistemaPqrsd => new[]
        {
            ("Soportes del solicitante", RolVistaFolder.Escritura),
            ("Respuestas y oficios", RolVistaFolder.Lectura),
            ("Anexos internos", RolVistaFolder.Interna)
        },
        // Modulos que no estan en el modelo de directorio General: una subcarpeta Interna, para que el archivo nazca con
        // su acceso (en el modo plano el acceso sale de la subcarpeta; en la raiz quedaria "Sin definir").
        SistemaAsamblea => new[] { (AsambleaConvocatoria, RolVistaFolder.Lectura), (AsambleaActa, RolVistaFolder.Lectura), (AsambleaAsistencia, RolVistaFolder.Interna), (AsambleaPoderes, RolVistaFolder.Escritura) },
        SistemaSiniestro => new[] { ("Soportes del siniestro", RolVistaFolder.Interna) },
        SistemaUnidad => new[] { ("Documentos de la unidad", RolVistaFolder.Interna) },
        SistemaResidente => new[] { ("Documentos del residente", RolVistaFolder.Interna) },
        SistemaTercero => new[] { ("Documentos del tercero", RolVistaFolder.Interna) },
        SistemaUsuario => new[] { ("Documentos del usuario", RolVistaFolder.Interna) },
        _ => Array.Empty<(string, RolVistaFolder)>()
    };

    /// <summary>El solicitante ve todo salvo las carpetas internas. El staff ve todo.</summary>
    public static bool PuedeVer(RolVistaFolder? rol, bool comoSolicitante) => !comoSolicitante || rol != RolVistaFolder.Interna;

    /// <summary>
    /// El solicitante solo sube en carpetas marcadas Escritura de forma EXPLICITA (la carpeta raiz del expediente
    /// queda sin permiso propio: navega pero no sube ahi). El staff sube en todo.
    /// </summary>
    public static bool PuedeSubir(RolVistaFolder? rol, bool comoSolicitante) => !comoSolicitante || rol == RolVistaFolder.Escritura;

    /// <summary>Poda el arbol para la vista del solicitante (quita las carpetas internas y su contenido).</summary>
    public static IReadOnlyList<FolderNodoDto> PodarPorRol(IReadOnlyList<FolderNodoDto> nodos, bool comoSolicitante)
    {
        if (!comoSolicitante) return nodos;
        // Una carpeta interna se quita con todo su contenido: sus hijas "heredan" lo oculto.
        return nodos.Where(n => PuedeVer(n.RolVista, true))
            .Select(n => n with { Hijos = PodarPorRol(n.Hijos, true), Subfolders = n.Hijos.Count(h => PuedeVer(h.RolVista, true)) })
            .ToList();
    }

    /// <summary>Texto del permiso para el solicitante (panel del expediente en el PQR).</summary>
    public static string Etiqueta(RolVistaFolder rol) => rol switch
    {
        RolVistaFolder.Escritura => "El solicitante ve y sube",
        RolVistaFolder.Lectura => "El solicitante solo lee",
        _ => "Interna \u00b7 oculta al solicitante"
    };
}
