using Propia.Domain.Common;
using Propia.Domain.Enums;

namespace Propia.Domain.Entities;

// Modulo Canales (2026-12-05). Salas de conversacion de la copropiedad: por tema, por caso (anclado a un
// registro) o inteligentes (fuente = consulta a un modulo, con hilo por registro). Calca la maqueta
// replica/js/mod-canales.js (PROPUESTAS.md seccion 10). RLS FORCE en la migracion AddCanales.

/// <summary>Un canal = miembros + fuentes + puente.</summary>
public class Canal : TenantEntity
{
    public string Nombre { get; set; } = string.Empty;
    public TipoCanal Tipo { get; set; } = TipoCanal.Tema;

    /// <summary>Icono Flaticon (fi-rr-*) que se muestra en la lista y la cabecera.</summary>
    public string? Icono { get; set; }

    /// <summary>
    /// JSON (jsonb) con las fuentes del canal: [{ modulo, reglas:[{campo, op, valor}], etiqueta }]. Mismo
    /// lenguaje de reglas que FiltroDinamico (las bandejas); el servidor las resuelve por modulo. Vacio en Tema.
    /// </summary>
    public string? Fuentes { get; set; }

    public PuenteCanal Puente { get; set; } = PuenteCanal.Ninguno;
    public bool Archivado { get; set; }

    /// <summary>
    /// Canal de Caso (Fase 2): modulo del registro ancla ("pqrsd", "tarea", "equipo", "contrato"). Copia
    /// indexada de la fuente mas estrecha para que los servicios publiquen HITOS sin leer el jsonb.
    /// </summary>
    public string? AnclaModulo { get; set; }

    /// <summary>Id del registro ancla del canal de Caso (varios canales pueden anclar al mismo registro).</summary>
    public Guid? AnclaRegistroId { get; set; }

    /// <summary>Fase 3: ultimo RESUMEN diario publicado por el job (solo se publica si hubo actividad desde entonces).</summary>
    public DateTimeOffset? UltimoResumenAt { get; set; }

    /// <summary>Fecha del ultimo mensaje (ordena la lista y permite no-leidos sin recorrer mensajes).</summary>
    public DateTimeOffset? UltimoMensajeAt { get; set; }

    public List<CanalMiembro> Miembros { get; set; } = new();
}

/// <summary>Miembro de un canal. Interno = persona con usuario en la copropiedad; externos en la Fase 4.</summary>
public class CanalMiembro : TenantEntity
{
    public Guid CanalId { get; set; }
    public Canal? Canal { get; set; }

    public ClaseMiembroCanal Clase { get; set; } = ClaseMiembroCanal.Interno;

    /// <summary>Persona del miembro (internos y residentes). personas es global: se valida contra el tenant.</summary>
    public Guid? PersonaId { get; set; }

    /// <summary>Proveedor (Tercero) cuando la clase es Proveedor.</summary>
    public Guid? TerceroId { get; set; }

    /// <summary>Nombre visible (foto al momento de invitar; la lista no depende de joins globales).</summary>
    public string Nombre { get; set; } = string.Empty;

    /// <summary>Etiqueta del rol o de la relacion ("Administrador", "Residente T1-301", "Proveedor").</summary>
    public string? Rol { get; set; }

    public ViaCanal Via { get; set; } = ViaCanal.App;

    /// <summary>Para externos: referencia del registro propio al que queda acotado (regla de privacidad).</summary>
    public string? RegistroScope { get; set; }

    /// <summary>Hasta cuando leyo el miembro (los mensajes posteriores de otros cuentan como no leidos).</summary>
    public DateTimeOffset? UltimaLecturaAt { get; set; }

    /// <summary>Fase 4: externo = "persona" (PersonaId) o "empresa" (TerceroId = Empresa.Id del Directorio).</summary>
    public string? EntidadTipo { get; set; }

    /// <summary>Fase 4: telefono del externo (solo digitos) para el puente de WhatsApp.</summary>
    public string? Telefono { get; set; }

    /// <summary>Fase 4: ultimo mensaje que el externo escribio por WhatsApp (ventana de 24 h para texto libre).</summary>
    public DateTimeOffset? UltimoEntranteAt { get; set; }
    /// <summary>2026-12-15: el integrante silencio el canal (la lista no le muestra el conteo de no leidos).</summary>
    public bool Silenciado { get; set; }
}

/// <summary>Mensaje de un canal: escrito por un miembro, o hito/resumen del sistema.</summary>
public class CanalMensaje : TenantEntity
{
    public const string HiloGeneral = "general";

    public Guid CanalId { get; set; }
    public Canal? Canal { get; set; }

    /// <summary>"general" o la referencia del registro (canal inteligente: un hilo por registro).</summary>
    public string Hilo { get; set; } = HiloGeneral;

    public TipoMensajeCanal Tipo { get; set; } = TipoMensajeCanal.Normal;

    public Guid? AutorPersonaId { get; set; }
    public Guid? AutorUsuarioId { get; set; }
    public string? AutorNombre { get; set; }
    public ClaseMiembroCanal? AutorClase { get; set; }
    public ViaCanal Via { get; set; } = ViaCanal.App;

    /// <summary>Texto del mensaje. En un Resumen, una linea por punto.</summary>
    public string Texto { get; set; } = string.Empty;

    /// <summary>Icono del hito (fi-rr-*).</summary>
    public string? Icono { get; set; }

    /// <summary>Fase 4: miembro autor (los externos de empresa no tienen persona).</summary>
    public Guid? AutorMiembroId { get; set; }

    /// <summary>
    /// Fase 4: lo ven los externos (WhatsApp / enlace): mensajes del equipo, cambios de ESTADO del registro y sus propios
    /// mensajes. Los demas hitos internos (tareas, expediente...) y lo que escriben otros externos no les llega.
    /// </summary>
    public bool VisibleExternos { get; set; }

    /// <summary>Fase 4: id del mensaje de WhatsApp que lo origino (idempotencia del puente de entrada).</summary>
    public string? ExternalId { get; set; }

    /// <summary>Fase 4: salida a los externos por WhatsApp: null (no aplica), pendiente, enviado, fallido.</summary>
    public string? EstadoEnvio { get; set; }

    /// <summary>Fase 4: motivo del fallo de la salida (sin ventana y sin plantilla, linea caida...).</summary>
    public string? EnvioError { get; set; }

    /// <summary>
    /// Asistente Propia: accion propuesta (crear unidad, PQRSD o tarea) en JSON. Nada se crea hasta que un integrante
    /// pulsa Confirmar; al confirmar se guarda aqui el resultado (codigo y enlace del registro creado).
    /// </summary>
    public string? PropuestaJson { get; set; }

    /// <summary>Estado de la propuesta: pendiente, confirmada o descartada (null = el mensaje no trae propuesta).</summary>
    public string? PropuestaEstado { get; set; }

    public int EnvioIntentos { get; set; }
}

/// <summary>
/// Fase 3: hasta cuando leyo un miembro un HILO de un canal Inteligente (hilo = id del registro). El hilo "general"
/// se sigue leyendo con CanalMiembro.UltimaLecturaAt. Da el punto de no leido de cada registro de la lista.
/// </summary>
public class CanalLecturaHilo : TenantEntity
{
    public Guid CanalId { get; set; }
    public Guid MiembroId { get; set; }
    public CanalMiembro? Miembro { get; set; }
    public string Hilo { get; set; } = string.Empty;
    public DateTimeOffset UltimaLecturaAt { get; set; }
}
