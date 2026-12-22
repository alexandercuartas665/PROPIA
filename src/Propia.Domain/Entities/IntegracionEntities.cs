using Propia.Domain.Common;

namespace Propia.Domain.Entities;

/// <summary>
/// Conexion de la copropiedad con otro sistema (Paty Studio, Ola 5). Nace en Borrador, se prueba en seco, se solicita y
/// SOLO un Administrador la activa. Cambiar cualquier dato de la conexion la devuelve a Borrador.
/// </summary>
public class Integracion : TenantEntity
{
    /// <summary>IntegracionCaso: pagos_banco (entrada) | pqrsd_radicada (salida).</summary>
    public string Caso { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Sistema { get; set; } = string.Empty;
    public string Metodo { get; set; } = "GET";
    public string Url { get; set; } = string.Empty;
    /// <summary>IntegracionAuth: Ninguna | Bearer | ApiKey | Basic | Hmac.</summary>
    public string AuthTipo { get; set; } = "Ninguna";
    /// <summary>Nombre de la cabecera cuando AuthTipo = ApiKey.</summary>
    public string? AuthCabecera { get; set; }
    /// <summary>Credencial cifrada (ISecretProtector). Nunca sale en un DTO, un log ni un prompt.</summary>
    public string? SecretoCifrado { get; set; }
    /// <summary>JSON: campo de PROPIA -> campo del otro sistema (ruta con puntos en las de entrada).</summary>
    public string MapeoJson { get; set; } = "{}";
    /// <summary>Entrada: ruta de la lista dentro de la respuesta ("data.movimientos"). Vacio = la respuesta es la lista.</summary>
    public string? RutaDatos { get; set; }
    public int FrecuenciaMinutos { get; set; } = 1440;

    /// <summary>IntegracionEstado: Borrador | Probada | PendienteAprobacion | Activa | Pausada.</summary>
    public string Estado { get; set; } = "Borrador";
    public Guid CreadaPorUsuarioId { get; set; }
    public Guid? ConversacionId { get; set; }
    public DateTimeOffset? ProbadaAt { get; set; }
    /// <summary>JSON: resultado de la ultima prueba en seco (columnas y hasta 10 filas).</summary>
    public string? PruebaJson { get; set; }
    public DateTimeOffset? SolicitadaAt { get; set; }
    public Guid? SolicitadaPorUsuarioId { get; set; }
    public DateTimeOffset? AprobadaAt { get; set; }
    public Guid? AprobadaPorUsuarioId { get; set; }
    /// <summary>Desde cuando esta activa: la salida solo avisa lo que pase despues.</summary>
    public DateTimeOffset? ActivadaAt { get; set; }
    public DateTimeOffset? UltimaEjecucionAt { get; set; }
    public DateTimeOffset? ProximaAt { get; set; }
    public int FallosSeguidos { get; set; }
    /// <summary>Por que se rechazo o se pauso.</summary>
    public string? MotivoEstado { get; set; }
}

/// <summary>Bitacora de cada prueba, consulta o envio. En la salida es ademas la cola: una fila por registro avisado, con
/// sus reintentos.</summary>
public class IntegracionEjecucion : TenantEntity
{
    public Guid IntegracionId { get; set; }
    public Integracion? Integracion { get; set; }
    public bool EsPrueba { get; set; }
    /// <summary>Pendiente | Ok | Error.</summary>
    public string Estado { get; set; } = "Pendiente";
    public int Registros { get; set; }
    public int Correctos { get; set; }
    /// <summary>Que paso, sin credenciales ni datos personales.</summary>
    public string? Detalle { get; set; }
    public int DuracionMs { get; set; }
    /// <summary>Salida: el registro avisado (ej. la PQRSD).</summary>
    public Guid? EntidadId { get; set; }
    public int Intentos { get; set; }
    public DateTimeOffset? ProximoIntentoAt { get; set; }
}

/// <summary>Dominio al que las integraciones de la copropiedad pueden llamar. Solo un Administrador lo autoriza.</summary>
public class IntegracionDominio : TenantEntity
{
    public string Dominio { get; set; } = string.Empty;
    public Guid AutorizadoPorUsuarioId { get; set; }
}

/// <summary>
/// Pago que trajo una integracion y que AUN NO mueve el saldo de nadie: alguien con Cartera > Editar lo confirma (se registra
/// el pago y baja la deuda) o lo descarta.
/// </summary>
public class PagoPorConfirmar : TenantEntity
{
    public Guid IntegracionId { get; set; }
    public Integracion? Integracion { get; set; }
    /// <summary>Identifica el movimiento en el otro sistema: la misma consulta repetida no lo duplica.</summary>
    public string ClaveExterna { get; set; } = string.Empty;
    public DateOnly Fecha { get; set; }
    public string Referencia { get; set; } = string.Empty;
    public string? Descripcion { get; set; }
    public decimal Valor { get; set; }
    /// <summary>Unidad que coincide con la referencia. Null = sin identificar (la elige quien confirma).</summary>
    public Guid? UnidadPrivadaId { get; set; }
    public UnidadPrivada? UnidadPrivada { get; set; }
    /// <summary>Pendiente | Confirmado | Descartado.</summary>
    public string Estado { get; set; } = "Pendiente";
    public string? Motivo { get; set; }
    public Guid? ResueltoPorUsuarioId { get; set; }
    public DateTimeOffset? ResueltoAt { get; set; }
}
