namespace Propia.Application.Documentos;

/// <summary>
/// Puente modulo -> Documentos para registros con expediente PROPIO (Contrato, Poliza; Ola 4): la pestana Documentos
/// del registro muestra su expediente en el modulo de Documentos. Los archivos que el modulo ya tenia en su tabla de
/// adjuntos se REFLEJAN apuntando al mismo archivo (no se copia el blob) en la primera subcarpeta del expediente.
/// </summary>
public interface IRegistroExpedienteDocumentos
{
    /// <summary>Expediente del registro (lo crea si falta) con sus adjuntos ya reflejados. Null si el registro no existe.</summary>
    Task<ExpedienteDto?> AsegurarAsync(Guid id, CancellationToken ct);

    /// <summary>Refleja en el expediente los adjuntos que aun no esten (idempotente por llave del archivo).</summary>
    Task<int> SincronizarAsync(Guid id, CancellationToken ct);
}

/// <summary>Expediente de un contrato (raiz "Contratos").</summary>
public interface IContratoExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de una poliza (raiz "Seguros").</summary>
public interface IPolizaExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de un equipo/activo (raiz "Equipos"). Modo Plano Ola 1 (2026-12-10).</summary>
public interface IEquipoExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de una zona comun (raiz "Zonas comunes"). Modo Plano Ola 1 (2026-12-10).</summary>
public interface IZonaExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de un siniestro (raiz "Siniestros"). Modo Plano Ola 1 (2026-12-10).</summary>
public interface ISiniestroExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de una unidad (raiz "Unidades"). Modo Plano Ola 2 (2026-12-10).</summary>
public interface IUnidadExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de un residente (raiz "Residentes"); id = persona.</summary>
public interface IResidenteExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de un tercero (raiz "Terceros"); id = persona o empresa.</summary>
public interface ITerceroExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de un usuario (raiz "Usuarios"); id = persona.</summary>
public interface IUsuarioExpedienteDocumentos : IRegistroExpedienteDocumentos { }

/// <summary>Expediente de una asamblea o sesion (raiz "Asambleas"). Modo Plano (2026-12-10).</summary>
public interface IAsambleaExpedienteDocumentos : IRegistroExpedienteDocumentos { }
