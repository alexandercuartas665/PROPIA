using Propia.Domain.Enums;

namespace Propia.Application.Directorio;

/// <summary>
/// Servicio del modulo 2.4 Directorio - registro maestro de personas y empresas
/// vinculadas a las copropiedades. Spec v1.0.
///
/// Las operaciones de busqueda y CRUD de Persona/Empresa son GLOBALES (sin tenant).
/// Las operaciones de Vinculo, Contacto, PersonaEmpresa son TENANT (RLS).
/// </summary>
public interface IDirectorioService
{
    // --- Busqueda y CRUD de Personas (global) ---
    Task<PersonaDetalleDto?> BuscarPersonaPorDocumentoAsync(BuscarPorDocumentoRequest req, CancellationToken ct);
    Task<PersonaDetalleDto?> ObtenerPersonaAsync(Guid id, CancellationToken ct);
    Task<PersonaDetalleDto> CrearPersonaAsync(CrearPersonaRequest req, CancellationToken ct);
    Task<PersonaDetalleDto?> ActualizarPersonaAsync(Guid id, ActualizarPersonaRequest req, CancellationToken ct);

    /// <summary>Sube la foto de la persona al blob y persiste Persona.FotoUrl. Devuelve la URL resuelta.</summary>
    Task<string?> SubirFotoPersonaAsync(Guid personaId, Stream contenido, string contentType, string ext, CancellationToken ct);
    /// <summary>Logo de la empresa (ficha del tercero). null si la empresa no existe o no esta en el Directorio de la copropiedad.</summary>
    Task<string?> SubirLogoEmpresaAsync(Guid empresaId, Stream contenido, string contentType, string ext, CancellationToken ct);

    // --- Busqueda y CRUD de Empresas (global) ---
    Task<EmpresaDetalleDto?> BuscarEmpresaPorNitAsync(string nit, CancellationToken ct);
    Task<EmpresaDetalleDto?> ObtenerEmpresaAsync(Guid id, CancellationToken ct);
    Task<EmpresaDetalleDto> CrearEmpresaAsync(CrearEmpresaRequest req, CancellationToken ct);
    Task<EmpresaDetalleDto?> ActualizarEmpresaAsync(Guid id, ActualizarEmpresaRequest req, CancellationToken ct);

    // --- Bandeja (filtrada al tenant via vinculos) ---
    /// <summary>Personas del directorio de la copropiedad. ocultarUsuarios = true (lista de Terceros): sin los
    /// usuarios del sistema (con usuario o invitacion en la copropiedad) que no tienen unidad activa; los
    /// selectores de persona no lo envian y los siguen viendo.</summary>
    Task<IReadOnlyList<PersonaResumenDto>> ListarPersonasDelTenantAsync(string? query, CancellationToken ct, bool ocultarUsuarios = false);
    Task<IReadOnlyList<EmpresaResumenDto>> ListarEmpresasDelTenantAsync(string? query, CancellationToken ct);

    // --- Selector de personas (autocompletado a nivel organizacion) ---

    /// <summary>
    /// Busca en TODAS las copropiedades de la organizacion del usuario, marcando cuales
    /// candidatos ya estan en la copropiedad activa. Nunca sale de la organizacion.
    /// </summary>
    Task<IReadOnlyList<PersonaCandidatoDto>> BuscarCandidatosAsync(string query, CancellationToken ct);

    /// <summary>
    /// Trae a la copropiedad activa una persona que ya existe en otra de la organizacion.
    /// No duplica la persona (es global): crea el vinculo que faltaba.
    /// </summary>
    Task<bool> VincularCandidatoAsync(Guid personaId, CancellationToken ct);

    /// <summary>Gemelo del anterior para empresas (dueno/tercero juridico).</summary>
    Task<bool> VincularCandidatoEmpresaAsync(Guid empresaId, CancellationToken ct);

    // --- Contactos rapidos (globales) para precargar/guardar desde las fichas ---

    /// <summary>Correos/telefonos/direcciones de una persona o empresa, para precargar un formulario.</summary>
    Task<IReadOnlyList<ContactoRapidoDto>> ObtenerContactosRapidosAsync(EntidadDirectorio tipo, Guid entidadId, CancellationToken ct);

    /// <summary>
    /// Reemplaza en bloque los contactos de una entidad y sincroniza su Email/Telefono/Direccion
    /// principal. Es lo que persiste lo que el usuario captura en la ficha de propietario/residente.
    /// </summary>
    Task ReemplazarContactosAsync(ReemplazarContactosRequest req, CancellationToken ct);

    // --- Vista 360 (incluye vinculos del tenant activo) ---
    Task<Persona360Dto?> GetPersona360Async(Guid personaId, CancellationToken ct);
    Task<Empresa360Dto?> GetEmpresa360Async(Guid empresaId, CancellationToken ct);
    /// <summary>T1/T2: vinculos (unidades, empresa, contratos, polizas, equipos) e historial del tercero. Null si no
    /// esta en el directorio de la copropiedad activa.</summary>
    Task<TerceroRelacionesDto?> GetRelacionesAsync(EntidadDirectorio tipo, Guid id, CancellationToken ct);

    // --- Vinculos con copropiedad ---
    Task<VinculoDto> CrearVinculoAsync(CrearVinculoRequest req, CancellationToken ct);
    Task<bool> InactivarVinculoAsync(Guid vinculoId, string? motivo, CancellationToken ct);
    /// <summary>Asigna una etiqueta (valor de texto) al vinculo. Idempotente por valor (case/acento-insensible).</summary>
    Task<VinculoDto> AsignarEtiquetaAsync(AsignarEtiquetaRequest req, CancellationToken ct);
    /// <summary>Quita una asignacion de etiqueta por su id de fila (directorio_etiqueta).</summary>
    Task<bool> QuitarEtiquetaAsync(Guid asignacionId, CancellationToken ct);
    /// <summary>Asegura (idempotente, solo agrega) la etiqueta de texto que corresponde al rol con que se vinculo la persona/empresa a una unidad. Best-effort.</summary>
    Task AsegurarEtiquetaPorRolAsync(EntidadDirectorio tipo, Guid entidadId, RolUnidadPersona rol, CancellationToken ct);

    // --- Contactos ---
    Task<ContactoDto> AgregarContactoAsync(AgregarContactoRequest req, CancellationToken ct);
    Task<bool> EliminarContactoAsync(Guid contactoId, CancellationToken ct);

    // --- Adjuntos (documentos de la identidad: RUT, camara de comercio, certificados) ---
    Task<IReadOnlyList<DirectorioAdjuntoDto>> ListarAdjuntosAsync(EntidadDirectorio tipo, Guid entidadId, CancellationToken ct);
    /// <summary>Sube el archivo al storage y registra el adjunto de la persona/empresa.</summary>
    Task<DirectorioAdjuntoDto> AgregarAdjuntoAsync(EntidadDirectorio tipo, Guid entidadId, string nombreArchivo, string? contentType, long tamanoBytes, Stream contenido, CancellationToken ct);

    // ----- Comentarios de persona (ficha de Residente/Directorio) -----
    Task<IReadOnlyList<PersonaComentarioDto>> ListarComentariosPersonaAsync(Guid personaId, CancellationToken ct);
    Task<PersonaComentarioDto> AgregarComentarioPersonaAsync(Guid personaId, CrearPersonaComentarioRequest req, CancellationToken ct);
    Task<bool> EliminarAdjuntoAsync(Guid adjuntoId, CancellationToken ct);

    // --- Helper de validacion NIT (digito DIAN) ---
    string CalcularDigitoVerificacionNit(string nit);
}
