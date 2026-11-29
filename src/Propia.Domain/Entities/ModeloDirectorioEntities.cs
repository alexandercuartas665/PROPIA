using Propia.Domain.Common;
using Propia.Domain.Enums;

namespace Propia.Domain.Entities;

// ===========================================================================
// Modelos de directorio (Super Admin / A&D). Plantilla GLOBAL de la estructura de Documentos (Expedientes) con la
// que nace cada copropiedad: arbol de carpetas, metadatos por carpeta, documentos esperados, carpeta raiz de cada
// modulo (PQRSD, Contratos, ...) y plantilla de subcarpetas del expediente por registro con el permiso del
// solicitante. Tablas globales (sin tenant_id, sin RLS): el gate es la policy SuperAdmin. La copropiedad recibe una
// COPIA (folders con ModeloCarpetaId) y queda independiente; "Actualizar copropiedades" solo agrega lo que falte.
// ===========================================================================

public class ModeloDirectorio : BaseEntity
{
    public string Nombre { get; set; } = null!;
    public string? Descripcion { get; set; }

    /// <summary>El modelo con el que nace una copropiedad nueva. Solo uno a la vez.</summary>
    public bool EsPorDefecto { get; set; }

    /// <summary>Sube con cada cambio de contenido (carpetas, metadatos, documentos).</summary>
    public int Version { get; set; } = 1;

    public bool Activo { get; set; } = true;

    public ICollection<ModeloDirectorioCarpeta> Carpetas { get; set; } = new List<ModeloDirectorioCarpeta>();
}

public class ModeloDirectorioCarpeta : BaseEntity
{
    public Guid ModeloId { get; set; }
    public ModeloDirectorio? Modelo { get; set; }

    public Guid? ParentId { get; set; }

    public string Nombre { get; set; } = null!;
    public string? Descripcion { get; set; }
    public int Orden { get; set; }

    /// <summary>Solo en carpetas raiz: modulo al que queda ligada ("pqrsd", "contrato", ...). Null = carpeta general.</summary>
    public string? Sistema { get; set; }

    /// <summary>
    /// Hija directa de una raiz de modulo que NO se crea en la copropiedad: es una subcarpeta de la plantilla del
    /// expediente por registro (ej. "Soportes del solicitante" se crea dentro de la carpeta de cada PQR).
    /// </summary>
    public bool EsPlantillaRegistro { get; set; }

    /// <summary>Permiso del solicitante (solo para subcarpetas de plantilla). Null = Escritura.</summary>
    public RolVistaFolder? RolVista { get; set; }

    public ICollection<ModeloDirectorioCampo> Campos { get; set; } = new List<ModeloDirectorioCampo>();
    public ICollection<ModeloDirectorioDocumento> Documentos { get; set; } = new List<ModeloDirectorioDocumento>();
}

/// <summary>Metadato de una carpeta del modelo (se copia como FolderCampoDefinicion de la carpeta).</summary>
public class ModeloDirectorioCampo : BaseEntity
{
    public Guid CarpetaId { get; set; }
    public ModeloDirectorioCarpeta? Carpeta { get; set; }

    public string Label { get; set; } = null!;
    public TipoCampoTablero Tipo { get; set; } = TipoCampoTablero.Texto;
    public string? Opciones { get; set; }
    public string? Descripcion { get; set; }
    public bool Obligatorio { get; set; }
    public int Orden { get; set; }
    public int? Decimales { get; set; }
}

/// <summary>Documento esperado (casilla sin archivo) de una carpeta del modelo.</summary>
public class ModeloDirectorioDocumento : BaseEntity
{
    public Guid CarpetaId { get; set; }
    public ModeloDirectorioCarpeta? Carpeta { get; set; }

    public string Nombre { get; set; } = null!;
    public bool Obligatorio { get; set; }
    public int Orden { get; set; }
}
