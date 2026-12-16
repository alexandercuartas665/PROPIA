namespace Propia.Domain.Enums;

// Modulo Firmas (2026-12-16). Sobres de firma electronica: un documento + firmantes + orden + metodo, con
// trazabilidad append-only y PDF sellado con evidencias. Calca la maqueta replica/firmas.html
// (js/mod-firmas-data.js: estados, turnos y recalculo del sobre).

/// <summary>Estado del sobre. Pendiente/EnProceso/Firmada/Rechazada se RECALCULAN desde los firmantes;
/// Vencida y Cancelada son terminales de gestion.</summary>
public enum EstadoSolicitudFirma
{
    Borrador = 0,
    Pendiente = 1,
    EnProceso = 2,
    Firmada = 3,
    Rechazada = 4,
    Vencida = 5,
    Cancelada = 6
}

/// <summary>Orden de firma: secuencial (cada firmante espera a los anteriores) o paralelo (todos a la vez).</summary>
public enum ModalidadFirma
{
    Secuencial = 0,
    Paralelo = 1
}

/// <summary>Metodo por firmante. Certificada queda "Proximamente" (sin proveedor contratado, decision de Alex).</summary>
public enum MetodoFirma
{
    Simple = 0,
    Otp = 1,
    Certificada = 2
}

/// <summary>Estado de cada firmante. Visto = abrio el documento y aun no firma.</summary>
public enum EstadoFirmante
{
    Pendiente = 0,
    Visto = 1,
    Firmado = 2,
    Rechazado = 3
}

/// <summary>Como dejo su firma: trazo dibujado, nombre escrito con una fuente manuscrita o la firma de Mi Perfil.</summary>
public enum ModoFirma
{
    Dibujada = 0,
    Escrita = 1,
    Guardada = 2
}

/// <summary>Evento de la trazabilidad del sobre (append-only).</summary>
public enum TipoEventoFirma
{
    Creado = 0,
    Enviado = 1,
    Visto = 2,
    Firmado = 3,
    Rechazado = 4,
    Sellado = 5,
    Cancelado = 6,
    Recordatorio = 7,
    Vencido = 8,
    CodigoEnviado = 9,
    FirmanteAgregado = 10,
    CodigoIncorrecto = 11
}
