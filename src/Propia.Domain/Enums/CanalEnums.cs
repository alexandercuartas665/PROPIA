namespace Propia.Domain.Enums;

// Modulo Canales (2026-12-05). Spec: maqueta replica/PROPUESTAS.md seccion 10 ("Canales + Chat interno").
// Un canal = MIEMBROS + FUENTES + PUENTE.

/// <summary>Tipo de canal. Tema = libre (sin anclaje); Caso = anclado a 1 registro; Consulta = fuente es una
/// consulta a un modulo (canal "inteligente": lista de registros + hilo por registro).</summary>
public enum TipoCanal
{
    Tema = 1,
    Caso = 2,
    Consulta = 3
}

/// <summary>Clase de miembro. Los externos (Proveedor, Residente) solo entran a canales cuyas fuentes son
/// sus propios registros (regla de privacidad fija, validada en el servidor al invitar).</summary>
public enum ClaseMiembroCanal
{
    Interno = 1,
    Proveedor = 2,
    Residente = 3
}

/// <summary>Por donde participa un miembro (o por donde llego un mensaje).</summary>
public enum ViaCanal
{
    App = 1,
    WhatsApp = 2,
    Enlace = 3
}

/// <summary>Puente para externos: ninguno, WhatsApp (Lineas/webhook/Plantillas) o enlace acotado.</summary>
public enum PuenteCanal
{
    Ninguno = 0,
    WhatsApp = 1,
    Enlace = 2
}

/// <summary>Tipo de mensaje. Los eventos del sistema son solo HITOS y RESUMEN periodico (nunca avalancha).</summary>
public enum TipoMensajeCanal
{
    Normal = 1,
    Hito = 2,
    Resumen = 3,
    /// <summary>Respuesta del asistente Propia (se le llama con @Propia). Solo la ve el equipo interno.</summary>
    Asistente = 4
}
