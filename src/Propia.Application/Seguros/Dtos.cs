using Propia.Domain.Enums;

namespace Propia.Application.Seguros;

// ----- Poliza -----
/// <summary>PDF origen de una poliza para descarga gateada (bytes + tipo + nombre sugerido).</summary>
public record PdfOrigenDescarga(byte[] Contenido, string ContentType, string NombreArchivo);

public record PolizaDto(
    Guid Id,
    string? NumeroPoliza,
    string Aseguradora, Guid? AseguradoraPersonaId, Guid? AseguradoraEmpresaId,
    string? Corredor, Guid? CorredorPersonaId, Guid? CorredorEmpresaId,
    DateOnly? FechaInicio, DateOnly? FechaFin,
    decimal? ValorPoliza, int? FormaPagoCuotas, bool PagoMensual,
    string? Cobertura, bool IncluyeZonasUnidades, string? ValoresAgregados, string? Observaciones,
    Guid? ExpedienteId,
    int? DiasParaVencer, SemaforoContrato Semaforo,
    int ReclamacionesCount = 0,
    IReadOnlyList<PolizaCampoValorDto>? CamposValores = null,
    bool TienePdfOrigen = false,
    string? NitAseguradora = null, string? Tomador = null, string? Asegurado = null,
    decimal? ValorAsegurado = null, decimal? Prima = null, string? Deducible = null);

public record CrearPolizaRequest(
    string Aseguradora,
    string? NumeroPoliza = null,
    Guid? AseguradoraPersonaId = null, Guid? AseguradoraEmpresaId = null,
    string? Corredor = null, Guid? CorredorPersonaId = null, Guid? CorredorEmpresaId = null,
    DateOnly? FechaInicio = null, DateOnly? FechaFin = null,
    decimal? ValorPoliza = null, int? FormaPagoCuotas = null, bool PagoMensual = false,
    string? Cobertura = null, bool IncluyeZonasUnidades = false,
    string? ValoresAgregados = null, string? Observaciones = null, Guid? ExpedienteId = null,
    string? PdfOrigenKey = null,
    string? NitAseguradora = null, string? Tomador = null, string? Asegurado = null,
    decimal? ValorAsegurado = null, decimal? Prima = null, string? Deducible = null);

/// <summary>Actualiza la poliza (MERGE: se aplica lo provisto). LimpiarExpediente desconecta el expediente.</summary>
/// <summary>Actualiza la poliza. N-02: es un MERGE (mismo criterio que contratos): un campo en null =
/// "no enviado" y se conserva; PagoMensual/IncluyeZonasUnidades pasan a nullable para poder distinguir
/// "no enviado" de false. Los campos de texto se vacian enviando "" explicito.</summary>
public record ActualizarPolizaRequest(
    string? Aseguradora = null,
    string? NumeroPoliza = null,
    Guid? AseguradoraPersonaId = null, Guid? AseguradoraEmpresaId = null,
    string? Corredor = null, Guid? CorredorPersonaId = null, Guid? CorredorEmpresaId = null,
    DateOnly? FechaInicio = null, DateOnly? FechaFin = null,
    decimal? ValorPoliza = null, int? FormaPagoCuotas = null, bool? PagoMensual = null,
    string? Cobertura = null, bool? IncluyeZonasUnidades = null,
    string? ValoresAgregados = null, string? Observaciones = null,
    Guid? ExpedienteId = null, bool LimpiarExpediente = false,
    string? PdfOrigenKey = null,
    string? NitAseguradora = null, string? Tomador = null, string? Asegurado = null,
    decimal? ValorAsegurado = null, decimal? Prima = null, string? Deducible = null,
    IReadOnlyList<string>? Limpiar = null);

/// <summary>Claves de <see cref="ActualizarPolizaRequest.Limpiar"/>: campos sin texto que el cliente vacio a proposito
/// (en el MERGE, null = "no enviado"; para borrar un opcional hay que nombrarlo).</summary>
public static class PolizaCamposLimpiables
{
    public const string FechaFin = "fecha_fin";
    public const string ValorPoliza = "valor_poliza";
    public const string ValorAsegurado = "valor_asegurado";
    public const string Prima = "prima";
    public const string FormaPagoCuotas = "forma_pago_cuotas";
    public const string Aseguradora = "aseguradora_directorio";
    public const string Corredor = "corredor_directorio";
}

// ----- Campos personalizados (EAV) de polizas -----
public record PolizaCampoDto(Guid Id, string Label, int Orden, TipoCampoTablero Tipo, string? Opciones, string? Descripcion, bool Activo);
public record PolizaCampoValorDto(Guid CampoId, string? Valor);
public record CrearPolizaCampoRequest(string Label, TipoCampoTablero Tipo, string? Opciones, string? Descripcion);
// PUT MERGE (adopcion del Selector de Campos): el componente compartido ConfigCamposEntidad edita con la
// forma estandar ActualizarCampoDefinicionRequest(Label, Tipo, Opciones, Orden) y NO envia Descripcion ni
// Activo. Por eso ambos son nullable = "no enviado": el servicio los conserva (no borra la descripcion ni
// oculta el campo). Label tambien nullable por robustez. El gestor propio manda la forma completa y sigue igual.
public record ActualizarPolizaCampoRequest(string? Label, TipoCampoTablero Tipo, string? Opciones, string? Descripcion, int Orden, bool? Activo);
public record GuardarPolizaCampoValorRequest(string? Valor);
// Selector de Campos (Fase 1): forma estandar de los valores (espejo de UnidadCampoValorFlatDto / EquipoCampoDinDto).
public record PolizaCampoValorFlatDto(Guid PolizaId, Guid DefinicionId, string? Valor);
public record PolizaCampoDinDto(Guid DefinicionId, string Label, int Orden, string? Valor, TipoCampoTablero Tipo, string? Opciones);

// ----- Reclamaciones (Ola 5) -----
public record ReclamacionDto(
    Guid Id, DateOnly Fecha, decimal MontoReclamado, string Descripcion,
    EstadoReclamacion Estado, decimal? MontoReconocido, DateTimeOffset? FechaCierre, Guid? ExpedienteId);
public record CrearReclamacionRequest(DateOnly Fecha, decimal MontoReclamado, string Descripcion, Guid? ExpedienteId = null);
public record CerrarReclamacionRequest(decimal MontoReconocido);

// ----- Documentos/adjuntos de una poliza (caratula, certificados, anexos). Espejo de EquipoDocumento. -----
public record PolizaDocumentoDto(Guid Id, string Nombre, string Url);

// ----- Hilo de actividad (chat) de reclamaciones, por-poliza (MVP). Coexiste con el CRUD de arriba. -----
public record PolizaComentarioDto(Guid Id, string Texto, string? AutorNombre, DateTimeOffset CreatedAt, Guid? AutorUsuarioId = null);
public record AgregarComentarioPolizaRequest(string Texto);
