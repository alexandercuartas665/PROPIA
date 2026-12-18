using Propia.Domain.Enums;

namespace Propia.Application.Directorio;

// ----- Etiqueta (chip de texto neutro para tarjetas + filtro en el listado) -----
// La etiqueta es ahora un VALOR de texto de la lista de catalogo global directorio.etiqueta
// (+ custom por copropiedad). Sin grupo/icono/color: chip neutro uniforme.
public record EtiquetaChipDto(string Valor);

// ----- Persona -----
public record PersonaResumenDto(
    Guid Id, TipoDocumento TipoDocumento, string Documento,
    string Nombres, string Apellidos, string? Email, string? Telefono,
    string? FotoUrl, bool PerfilIncompleto, EstadoDirectorio Estado,
    // Vinculo representativo (activo principal) de la persona con la copropiedad ACTUAL. Es lo que
    // se inactiva para "quitar del directorio" (no hay borrado de la persona global). Default vacio
    // cuando el DTO se arma fuera del contexto de vinculos (ej. sugeridos del tablero).
    Guid VinculoId = default,
    // "Registro" de los campos propios del Directorio (directorio_campos_valores): desde T21 es el Id de la
    // propia persona, tenga o no unidad (catalogo propio de Terceros, separado del de Residentes).
    Guid? RegistroCamposId = default,
    IReadOnlyList<EtiquetaChipDto>? Etiquetas = null);

public record PersonaDetalleDto(
    Guid Id, TipoDocumento TipoDocumento, string Documento,
    string Nombres, string Apellidos, string? Email, string? Telefono,
    string? FotoUrl, DateOnly? FechaNacimiento, GeneroPersona? Genero,
    bool AceptoTratamientoDatos, DateTimeOffset? FechaAceptacionDatos,
    bool PerfilIncompleto, EstadoDirectorio Estado);

public record BuscarPorDocumentoRequest(TipoDocumento TipoDocumento, string Documento);

public record CrearPersonaRequest(
    TipoDocumento TipoDocumento, string Documento,
    string Nombres, string Apellidos,
    string? Email, string? Telefono,
    DateOnly? FechaNacimiento, GeneroPersona? Genero,
    // Contactos ricos (correos/telefonos/direcciones) capturados en el alta. Opcional: si viene,
    // se persisten a directorio_contactos y el principal sincroniza Email/Telefono de la persona.
    IReadOnlyList<ContactoRapidoDto>? Contactos = null);

public record ActualizarPersonaRequest(
    string Nombres, string Apellidos,
    string? Email, string? Telefono,
    string? FotoUrl, DateOnly? FechaNacimiento, GeneroPersona? Genero);

// ----- Empresa -----
public record EmpresaResumenDto(
    Guid Id, string Nit, string? DigitoVerificacion,
    string RazonSocial, string? NombreComercial,
    string? Email, string? Telefono, string? LogoUrl,
    bool PerfilIncompleto, EstadoDirectorio Estado,
    // Vinculo representativo (activo principal) de la empresa con la copropiedad ACTUAL. Es lo que
    // se inactiva para "quitar del directorio" (no hay borrado de la empresa global).
    Guid VinculoId = default,
    // "Registro" de los campos propios del Directorio (directorio_campos_valores): desde T21 es el Id de la
    // propia empresa, sea o no miembro de una unidad.
    Guid? RegistroCamposId = default,
    IReadOnlyList<EtiquetaChipDto>? Etiquetas = null);

public record EmpresaDetalleDto(
    Guid Id, string Nit, string? DigitoVerificacion,
    string RazonSocial, string? NombreComercial,
    string? Email, string? Telefono, string? Direccion,
    string? TipoEmpresa, string? SectorEconomico, string? RegimenTributario,
    string? SitioWeb, string? LogoUrl,
    Guid? RepresentanteLegalPersonaId, string? RepresentanteLegalNombre,
    bool PerfilIncompleto, EstadoDirectorio Estado);

public record CrearEmpresaRequest(
    string Nit, string? DigitoVerificacion,
    string RazonSocial, string? NombreComercial,
    string? Email, string? Telefono, string? Direccion,
    string? TipoEmpresa, string? SectorEconomico, string? RegimenTributario,
    string? SitioWeb,
    // Contactos ricos capturados en el alta (mismo trato que en persona).
    IReadOnlyList<ContactoRapidoDto>? Contactos = null);

public record ActualizarEmpresaRequest(
    string RazonSocial, string? NombreComercial,
    string? Email, string? Telefono, string? Direccion,
    string? TipoEmpresa, string? SectorEconomico, string? RegimenTributario,
    string? SitioWeb, string? LogoUrl, Guid? RepresentanteLegalPersonaId);

// ----- Vinculo -----
public record VinculoDto(
    Guid Id, EntidadDirectorio EntidadTipo, Guid EntidadId,
    string EntidadNombre, string? EntidadDocumentoONit,
    DateOnly FechaDesde, DateOnly? FechaHasta,
    EstadoVinculo Estado, IReadOnlyList<EtiquetaAsignadaDto> Etiquetas);

public record EtiquetaAsignadaDto(Guid Id, string Valor);

public record CrearVinculoRequest(
    EntidadDirectorio EntidadTipo, Guid EntidadId,
    DateOnly FechaDesde, IReadOnlyList<string>? Etiquetas);

public record AsignarEtiquetaRequest(Guid VinculoId, string Valor);

// ----- Contactos -----
public record ContactoDto(
    Guid Id, EntidadDirectorio EntidadTipo, Guid EntidadId,
    TipoContacto Tipo, string? SubtipoLabel, string Valor,
    string? Ciudad, string? Departamento,
    bool EsPrincipal, VisibilidadContacto Visibilidad, bool Activo);

public record AgregarContactoRequest(
    EntidadDirectorio EntidadTipo, Guid EntidadId,
    TipoContacto Tipo, string? SubtipoLabel, string Valor,
    string? Ciudad, string? Departamento,
    bool EsPrincipal, VisibilidadContacto Visibilidad);

// ----- Vista 360 -----
public record Persona360Dto(
    PersonaDetalleDto Persona,
    IReadOnlyList<VinculoDto> VinculosEnCopropiedad,
    IReadOnlyList<ContactoDto> Contactos);

public record Empresa360Dto(
    EmpresaDetalleDto Empresa,
    IReadOnlyList<VinculoDto> VinculosEnCopropiedad,
    IReadOnlyList<ContactoDto> Contactos,
    IReadOnlyList<EquipoEmpresaDto> Equipo);

public record EquipoEmpresaDto(
    Guid Id, Guid PersonaId, string PersonaNombre, string PersonaDocumento,
    string? Cargo, bool EsRepresentanteLegal, bool EsContactoPrincipal, EstadoDirectorio Estado);

// ---------- Adjuntos (documentos de la identidad: RUT, camara de comercio, certificados) ----------
public record DirectorioAdjuntoDto(
    Guid Id, string Nombre, string Url, string? ContentType, long TamanoBytes, DateTimeOffset CreatedAt);

// ---------- Comentarios de persona (ficha de Residente/Directorio) ----------
public record PersonaComentarioDto(
    Guid Id, Guid AutorUsuarioId, string? AutorNombre, string Texto, DateTimeOffset CreatedAt);

public record CrearPersonaComentarioRequest(string Texto);

// ---------- T1/T2: pestanas Vinculos e Historial de la ficha del tercero ----------
/// <summary>Con que esta relacionado el tercero en la copropiedad (unidad, empresa, contrato, poliza, equipo).
/// Url = enlace directo a su ficha en el modulo que corresponda.</summary>
public record TerceroVinculoItemDto(string Tipo, string Titulo, string? Detalle, string? Url, bool Activo);

/// <summary>Evento del historial del tercero (mas reciente primero).</summary>
public record TerceroHistorialItemDto(DateTimeOffset Fecha, string Categoria, string Descripcion);

public record TerceroRelacionesDto(IReadOnlyList<TerceroVinculoItemDto> Vinculos, IReadOnlyList<TerceroHistorialItemDto> Historial);
