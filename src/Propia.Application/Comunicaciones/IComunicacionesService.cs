using Propia.Domain.Enums;

namespace Propia.Application.Comunicaciones;

/// <summary>
/// Modulo 2.14 Comunicaciones - servicio de aplicacion (spec v1.0 MVP).
/// Gestiona comunicados a residentes: redaccion, segmentacion, envio
/// (correo y WhatsApp), acuse de recibo silencioso.
/// </summary>
public interface IComunicacionesService
{
    // ----- Plantillas -----
    Task<IReadOnlyList<PlantillaDto>> ListarPlantillasAsync(bool? soloGlobales, CancellationToken ct);
    Task<PlantillaDto?> GetPlantillaAsync(Guid id, CancellationToken ct);
    Task<PlantillaDto> CrearPlantillaTenantAsync(CrearPlantillaRequest req, CancellationToken ct);
    Task<bool> ActualizarPlantillaTenantAsync(Guid id, ActualizarPlantillaRequest req, CancellationToken ct);
    /// <summary>Soft delete (RN-11) - desactiva. Rechaza si tiene comunicados activos.</summary>
    Task<bool> DesactivarPlantillaTenantAsync(Guid id, CancellationToken ct);

    // ----- Comunicado: ciclo de vida -----
    Task<IReadOnlyList<ComunicadoListaDto>> ListarComunicadosAsync(
        EstadoComunicado? estado,
        TipoComunicadoBase? tipo,
        string? query,
        CancellationToken ct);

    Task<ComunicadoDetalleDto?> GetComunicadoAsync(Guid id, CancellationToken ct);

    Task<ComunicadoDetalleDto> CrearBorradorAsync(CrearBorradorRequest req, CancellationToken ct);
    Task<bool> ActualizarBorradorAsync(Guid id, ActualizarBorradorRequest req, CancellationToken ct);

    // ----- Segmentos -----
    Task<SegmentoDto> AgregarSegmentoAsync(Guid comunicadoId, AgregarSegmentoRequest req, CancellationToken ct);
    Task<bool> RemoverSegmentoAsync(Guid comunicadoId, Guid segmentoId, CancellationToken ct);
    Task<SegmentoOpcionesDto> GetSegmentoOpcionesAsync(CancellationToken ct);

    /// <summary>Calcula destinatarios sin enviar - permite ver conteo antes de confirmar.</summary>
    Task<PreviewDestinatariosDto> PreviewDestinatariosAsync(Guid comunicadoId, CancellationToken ct);

    /// <summary>Igual, para unos filtros que aun no se han guardado en ningun comunicado.</summary>
    Task<PreviewDestinatariosDto> AlcanceAsync(IReadOnlyList<AgregarSegmentoRequest> segmentos, CancellationToken ct);

    // ----- Adjuntos -----
    Task<AdjuntoDto> AgregarAdjuntoAsync(Guid comunicadoId, CrearAdjuntoRequest req, CancellationToken ct);
    /// <summary>Sube el archivo (PDF, JPG o PNG de hasta 10 MB) y lo adjunta.</summary>
    Task<AdjuntoDto> AdjuntarArchivoAsync(Guid comunicadoId, string nombre, byte[] contenido, CancellationToken ct);
    Task<bool> RemoverAdjuntoAsync(Guid comunicadoId, Guid adjuntoId, CancellationToken ct);
    /// <summary>Contenido de un adjunto, para el equipo de la copropiedad activa. Null si no existe.</summary>
    Task<ArchivoAdjuntoDto?> DescargarAdjuntoAsync(Guid comunicadoId, Guid adjuntoId, CancellationToken ct);
    /// <summary>Igual, para quien abre el comunicado con su enlace personal (sin sesion).</summary>
    Task<ArchivoAdjuntoDto?> DescargarAdjuntoPublicoAsync(Guid token, Guid adjuntoId, CancellationToken ct);

    // ----- Envio -----
    /// <summary>
    /// Confirma envio. Con FechaProgramada queda en Programado y sale a esa hora; sin ella pasa a Enviando. En los dos
    /// casos los correos y WhatsApp los manda EnvioComunicadosJob (RN-10: nunca dentro de la peticion).
    /// </summary>
    Task<bool> EnviarAsync(Guid id, EnviarRequest req, CancellationToken ct);

    /// <summary>
    /// Una pasada del proceso de envio en la copropiedad activa: arranca los programados cuya hora llego y manda los
    /// destinatarios pendientes hasta agotar el tiempo dado. La llama EnvioComunicadosJob.
    /// </summary>
    Task<EnvioPendientesDto> ProcesarPendientesAsync(TimeSpan tiempo, CancellationToken ct);

    /// <summary>Solo aplica a Borrador o Programado.</summary>
    Task<bool> CancelarAsync(Guid id, CancelarRequest req, CancellationToken ct);

    /// <summary>
    /// Reenvio a pendientes (RN-07) - vuelve a enviar a los destinatarios que aun no
    /// abrieron el comunicado o, con soloSinEntregar, solo a los que no les llego. NO crea un nuevo comunicado.
    /// </summary>
    Task<int> ReenviarAPendientesAsync(Guid id, CancellationToken ct, bool soloSinEntregar = false);

    // ----- Acuses -----
    Task<AcuseListaDto> ListarAcusesAsync(Guid comunicadoId, CancellationToken ct);

    /// <summary>
    /// Endpoint publico: registra el acuse y devuelve el contenido del comunicado.
    /// Sin auth - se invoca cuando el residente abre el enlace de WhatsApp.
    /// </summary>
    Task<VistaPublicaComunicadoDto?> AbrirVistaPublicaAsync(Guid token, DispositivoAcuse dispositivo, CancellationToken ct);

    // ----- Resumen para bandeja/KPIs -----
    Task<ResumenComunicacionesDto> GetResumenAsync(CancellationToken ct);
}
