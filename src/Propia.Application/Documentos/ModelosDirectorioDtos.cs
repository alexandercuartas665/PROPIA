using Propia.Domain.Enums;

namespace Propia.Application.Documentos;

// ===========================================================================
// Modelos de directorio (Super Admin). Ver ModeloDirectorioEntities.cs.
// ===========================================================================

public record ModeloDirectorioResumenDto(Guid Id, string Nombre, string? Descripcion, bool EsPorDefecto, int Version, bool Activo, int Carpetas);

public record ModeloCampoDto(Guid Id, string Label, TipoCampoTablero Tipo, string? Opciones, string? Descripcion, bool Obligatorio, int Orden);

public record ModeloDocumentoDto(Guid Id, string Nombre, bool Obligatorio, int Orden);

/// <summary>Carpeta del modelo (lista plana; el arbol se arma por ParentId).</summary>
public record ModeloCarpetaDto(
    Guid Id, Guid? ParentId, string Nombre, string? Descripcion, int Orden,
    string? Sistema, bool EsPlantillaRegistro, RolVistaFolder? RolVista,
    IReadOnlyList<ModeloCampoDto> Campos, IReadOnlyList<ModeloDocumentoDto> Documentos);

public record ModeloDirectorioDto(
    Guid Id, string Nombre, string? Descripcion, bool EsPorDefecto, int Version, bool Activo,
    IReadOnlyList<ModeloCarpetaDto> Carpetas);

/// <summary>Crear (CopiarDeId = duplicar otro modelo) o editar (MERGE) un modelo.</summary>
public record GuardarModeloRequest(string? Nombre, string? Descripcion = null, bool? Activo = null, Guid? CopiarDeId = null);

public record CrearModeloCarpetaRequest(string Nombre, Guid? ParentId = null);

/// <summary>MERGE: solo aplica lo enviado. LimpiarSistema / LimpiarRolVista para dejarlos en null.</summary>
public record ActualizarModeloCarpetaRequest(
    string? Nombre = null, string? Descripcion = null, string? Sistema = null, bool LimpiarSistema = false,
    bool? EsPlantillaRegistro = null, RolVistaFolder? RolVista = null, bool LimpiarRolVista = false);

public record GuardarModeloCampoRequest(string Label, TipoCampoTablero Tipo, string? Opciones = null, string? Descripcion = null, bool Obligatorio = false);

public record GuardarModeloDocumentoRequest(string Nombre, bool Obligatorio = false);

/// <summary>Lo que agrego (o agregaria, en la vista previa) aplicar un modelo a una copropiedad.</summary>
public record ModeloAplicacionDto(int CarpetasCreadas, int CarpetasAdoptadas, int CamposAgregados, int DocumentosAgregados, int PlantillasAgregadas)
{
    public bool HayCambios => CarpetasCreadas + CarpetasAdoptadas + CamposAgregados + DocumentosAgregados + PlantillasAgregadas > 0;
}

public record ModeloPropagacionFilaDto(Guid TenantId, string Copropiedad, ModeloAplicacionDto Cambios, string? Error);

public record ModeloPropagacionDto(Guid ModeloId, string Modelo, int Version, bool Simulado, IReadOnlyList<ModeloPropagacionFilaDto> Filas)
{
    public int ConCambios => Filas.Count(f => f.Cambios.HayCambios);
    public int Errores => Filas.Count(f => f.Error is not null);
}

/// <summary>Modulos a los que se puede ligar una carpeta raiz del modelo (clave estable + nombre visible).</summary>
public record SistemaExpedienteDto(string Clave, string Nombre);
