using Propia.Domain.Enums;

namespace Propia.Application.Documentos;

/// <summary>Metadato de una carpeta en la definicion de un modelo (datos puros).</summary>
public sealed record ModeloCampoDef(string Label, TipoCampoTablero Tipo, string? Descripcion = null, string? Opciones = null, bool Obligatorio = false);

/// <summary>Documento esperado (casilla) de una carpeta en la definicion de un modelo.</summary>
public sealed record ModeloDocumentoDef(string Nombre, bool Obligatorio = false);

/// <summary>Carpeta en la definicion de un modelo: raiz ligada a un modulo (Sistema), general, o subcarpeta de la
/// plantilla del expediente por registro (Plantilla=true, con el permiso del solicitante).</summary>
public sealed record ModeloCarpetaDef(
    string Nombre,
    string? Sistema = null,
    bool Plantilla = false,
    RolVistaFolder? Rol = null,
    string? Descripcion = null,
    IReadOnlyList<ModeloCampoDef>? Campos = null,
    IReadOnlyList<ModeloDocumentoDef>? Documentos = null,
    IReadOnlyList<ModeloCarpetaDef>? Hijas = null);

/// <summary>
/// Modelo "General" (Alex 2026-11-28): el que A&D siembra la primera vez y con el que nace cada copropiedad.
/// Raices ligadas a modulo: PQRSD, Contratos, Seguros, Tareas, Equipos, Zonas comunes, Asambleas; mas las generales
/// Financieros y Legal y constitucion (de la estructura base anterior; "Actas y gobierno" se reparte en Asambleas).
/// Los nombres de la estructura anterior se conservan para que las copropiedades que ya la tienen la ADOPTEN (sin
/// duplicar) al "Actualizar copropiedades".
/// </summary>
public static class ModeloDirectorioGeneral
{
    public const string Nombre = "General";

    public static readonly ModeloCampoDef FechaDocumento = new("Fecha del documento", TipoCampoTablero.Fecha, "Fecha que aparece en el encabezado o la firma del documento.");
    public static readonly ModeloCampoDef Responsable = new("Responsable", TipoCampoTablero.Texto, "Persona o entidad que firma o emite el documento.");
    public static readonly ModeloCampoDef VigenciaHasta = new("Vigencia hasta", TipoCampoTablero.Fecha, "Fecha hasta la que el documento tiene validez, si aplica.");

    private static ModeloCarpetaDef P(string nombre, RolVistaFolder rol) => new(nombre, Plantilla: true, Rol: rol);

    public static IReadOnlyList<ModeloCarpetaDef> Definicion() => new[]
    {
        new ModeloCarpetaDef("PQRSD", ExpedienteReglas.SistemaPqrsd,
            Descripcion: "Un expediente por cada PQRSD radicado.",
            Campos: new[] { FechaDocumento, Responsable },
            Hijas: new[]
            {
                P("Soportes del solicitante", RolVistaFolder.Escritura),
                P("Respuestas y oficios", RolVistaFolder.Lectura),
                P("Anexos internos", RolVistaFolder.Interna)
            }),
        new ModeloCarpetaDef("Contratos", ExpedienteReglas.SistemaContrato,
            Descripcion: "Un expediente por cada contrato.",
            Campos: new[] { FechaDocumento, VigenciaHasta, new ModeloCampoDef("Valor", TipoCampoTablero.Moneda, "Valor total del contrato o del documento, si aplica.") },
            Hijas: new[]
            {
                P("Contrato firmado", RolVistaFolder.Lectura),
                P("P\u00f3lizas y garant\u00edas", RolVistaFolder.Escritura),
                P("Actas de inicio, entrega y liquidaci\u00f3n", RolVistaFolder.Lectura),
                P("Facturas y pagos", RolVistaFolder.Escritura),
                new ModeloCarpetaDef("Contratos de servicios", Documentos: new[] { new ModeloDocumentoDef("Contrato firmado", true), new ModeloDocumentoDef("P\u00f3lizas", true), new ModeloDocumentoDef("C\u00e1mara de comercio"), new ModeloDocumentoDef("RUT") }),
                new ModeloCarpetaDef("Contratos laborales", Documentos: new[] { new ModeloDocumentoDef("Contrato laboral", true), new ModeloDocumentoDef("Afiliaci\u00f3n seguridad social", true), new ModeloDocumentoDef("Hoja de vida") })
            }),
        new ModeloCarpetaDef("Seguros", ExpedienteReglas.SistemaPoliza,
            Descripcion: "Un expediente por cada p\u00f3liza.",
            Campos: new[] { FechaDocumento, VigenciaHasta, new ModeloCampoDef("Aseguradora", TipoCampoTablero.Texto, "Compa\u00f1\u00eda de seguros que emite el documento.") },
            Hijas: new[]
            {
                P("P\u00f3liza y anexos", RolVistaFolder.Lectura),
                P("Pagos de prima", RolVistaFolder.Interna),
                P("Reclamaciones y siniestros", RolVistaFolder.Interna)
            }),
        new ModeloCarpetaDef("Tareas", ExpedienteReglas.SistemaTarea,
            Descripcion: "Un expediente por cada tarea.",
            Campos: new[] { FechaDocumento, Responsable },
            Hijas: new[] { P("Evidencias", RolVistaFolder.Escritura), P("Soportes", RolVistaFolder.Interna) }),
        new ModeloCarpetaDef("Equipos", ExpedienteReglas.SistemaEquipo,
            Descripcion: "Un expediente por cada equipo o activo.",
            Campos: new[] { FechaDocumento, new ModeloCampoDef("Proveedor", TipoCampoTablero.Texto, "Proveedor o fabricante relacionado con el documento.") },
            Hijas: new[]
            {
                P("Fichas t\u00e9cnicas y manuales", RolVistaFolder.Interna),
                P("Mantenimientos", RolVistaFolder.Interna),
                P("Garant\u00edas", RolVistaFolder.Interna)
            }),
        new ModeloCarpetaDef("Zonas comunes", ExpedienteReglas.SistemaZona,
            Descripcion: "Un expediente por cada zona com\u00fan.",
            Campos: new[] { FechaDocumento, Responsable },
            Hijas: new[]
            {
                P("Reglamento y condiciones de uso", RolVistaFolder.Lectura),
                P("Mantenimientos", RolVistaFolder.Interna),
                P("Planos y fotos", RolVistaFolder.Interna)
            }),
        new ModeloCarpetaDef("Asambleas", ExpedienteReglas.SistemaAsamblea,
            Descripcion: "Un expediente por cada asamblea.",
            Campos: new[] { FechaDocumento, new ModeloCampoDef("Tipo de asamblea", TipoCampoTablero.Seleccion, "Ordinaria o extraordinaria.", "Ordinaria\nExtraordinaria") },
            Hijas: new[]
            {
                P("Convocatoria", RolVistaFolder.Lectura),
                P("Acta firmada", RolVistaFolder.Lectura),
                P("Listado de asistencia", RolVistaFolder.Interna),
                P("Poderes", RolVistaFolder.Escritura),
                new ModeloCarpetaDef("Actas de Consejo", Documentos: new[] { new ModeloDocumentoDef("Citaci\u00f3n", true), new ModeloDocumentoDef("Acta de consejo", true), new ModeloDocumentoDef("Anexos") })
            }),
        new ModeloCarpetaDef("Financieros",
            Campos: new[] { FechaDocumento, Responsable, VigenciaHasta },
            Hijas: new[]
            {
                new ModeloCarpetaDef("Estados financieros", Documentos: new[] { new ModeloDocumentoDef("Balance general", true), new ModeloDocumentoDef("Estado de resultados", true), new ModeloDocumentoDef("Notas contables"), new ModeloDocumentoDef("Dictamen revisor") }),
                new ModeloCarpetaDef("Presupuestos", Documentos: new[] { new ModeloDocumentoDef("Proyecto de presupuesto", true), new ModeloDocumentoDef("Presupuesto aprobado", true), new ModeloDocumentoDef("Ejecuci\u00f3n") })
            }),
        new ModeloCarpetaDef("Legal y constituci\u00f3n",
            Campos: new[] { FechaDocumento, Responsable, VigenciaHasta },
            Hijas: new[]
            {
                new ModeloCarpetaDef("P\u00f3lizas y seguros", Documentos: new[] { new ModeloDocumentoDef("P\u00f3liza \u00e1reas comunes", true), new ModeloDocumentoDef("P\u00f3liza de manejo", true), new ModeloDocumentoDef("Certificado") }),
                new ModeloCarpetaDef("Constituci\u00f3n", Documentos: new[] { new ModeloDocumentoDef("Escritura", true), new ModeloDocumentoDef("Reglamento de PH", true), new ModeloDocumentoDef("Certificado de existencia") })
            })
    };
}
