using Propia.Domain.Enums;

namespace Propia.Application.InfraestructuraIa;

/// <summary>Gestion de lineas WhatsApp de la copropiedad activa (tenant-scoped, RLS).</summary>
public interface IWhatsAppLineService
{
    Task<IReadOnlyList<WhatsAppLineDto>> ListAsync(CancellationToken ct = default);

    /// <summary>Crea una linea. Lanza InvalidOperationException si se excede LimiteLineasWhatsapp del plan.</summary>
    Task<WhatsAppLineDto?> CreateAsync(CreateWhatsAppLineRequest request, CancellationToken ct = default);

    Task<WhatsAppLineDto?> ChangeStatusAsync(Guid lineId, WhatsAppLineStatus status, CancellationToken ct = default);

    /// <summary>Asigna (o desasigna con null) la linea a un UsuarioTenant de la copropiedad.</summary>
    Task<WhatsAppLineDto?> AssignAsync(Guid lineId, Guid? usuarioTenantId, CancellationToken ct = default);

    /// <summary>Guarda (cifrado) o quita el secreto del webhook de entrada de una linea YCloud.</summary>
    Task<WhatsAppLineDto?> SetYCloudWebhookSecretAsync(Guid lineId, string? secreto, CancellationToken ct = default);
}

/// <summary>
/// Conecta las lineas WhatsApp de la copropiedad con el servidor Evolution MAESTRO de la
/// plataforma (configurado en SuperAdmin). Crea instancias, entrega QR, refresca estado y desconecta.
/// </summary>
public interface IWhatsAppConnectorService
{
    /// <summary>true si el servidor maestro Evolution esta configurado (base url + api key).</summary>
    Task<bool> MasterReadyAsync(CancellationToken ct = default);

    /// <summary>Crea/recupera la instancia de la linea en Evolution y devuelve el QR.</summary>
    Task<LineConnectResult> ConnectLineAsync(Guid lineId, CancellationToken ct = default);

    /// <summary>Consulta el estado real en Evolution y actualiza la linea. Null si no existe.</summary>
    Task<WhatsAppLineDto?> RefreshAsync(Guid lineId, CancellationToken ct = default);

    /// <summary>Cierra sesion y elimina la instancia; deja la linea desconectada.</summary>
    Task<bool> DisconnectAsync(Guid lineId, CancellationToken ct = default);

    /// <summary>
    /// Elimina la linea por completo: borra la instancia en Evolution (best-effort) y la fila local.
    /// Los vinculos agente-linea se borran en cascada; las conversaciones quedan sin linea. Portado de CUBOT.travels.
    /// </summary>
    Task<bool> DeleteLineAsync(Guid lineId, CancellationToken ct = default);

    /// <summary>Envia un mensaje de prueba desde la linea a un numero (con codigo de pais).</summary>
    Task<LineSendResult> SendTestAsync(Guid lineId, string phone, string text, CancellationToken ct = default);

    /// <summary>
    /// Envia un mensaje de IMAGEN (por URL publica) con caption desde la linea (router Evolution/Cloud).
    /// Usado por el saludo del agente (logo de la copropiedad + menu como caption).
    /// </summary>
    Task<LineSendResult> SendMediaAsync(Guid lineId, string phone, string imageUrl, string? caption, CancellationToken ct = default);

    /// <summary>
    /// Envia una plantilla aprobada de Meta (canal Cloud) con sus variables de cuerpo. En lineas Evolution
    /// (no-Cloud), que no estan atadas a plantillas de Meta, envia <paramref name="fallbackText"/> como texto.
    /// </summary>
    Task<LineSendResult> SendTemplateAsync(Guid lineId, string phone, string templateName, string languageCode,
        IReadOnlyList<string> bodyParams, string fallbackText, CancellationToken ct = default);

    /// <summary>
    /// Envia un ADJUNTO binario (imagen/video/audio/pdf) por URL publica desde la linea, con el tipo
    /// correcto segun el recurso (router Evolution/Cloud/YCloud). Lo usa el agente al entregar recursos
    /// [[enviar: X]] en el chat real.
    /// </summary>
    Task<LineSendResult> SendAttachmentAsync(Guid lineId, string phone, AgentResourceType kind, string mediaUrl,
        string? caption, string? fileName, CancellationToken ct = default);

    /// <summary>Envia una UBICACION (lat/long) desde la linea (router Evolution/Cloud/YCloud).</summary>
    Task<LineSendResult> SendLocationAsync(Guid lineId, string phone, double latitude, double longitude,
        string? name, string? address, CancellationToken ct = default);

    /// <summary>
    /// Reacciona (emoji) a un mensaje ENTRANTE del contacto. <paramref name="externalMessageId"/> es el id
    /// de WhatsApp del mensaje; un emoji vacio quita la reaccion. Router Evolution/Cloud/YCloud.
    /// </summary>
    Task<LineSendResult> SendReactionAsync(Guid lineId, string phone, string externalMessageId, string emoji,
        CancellationToken ct = default);

    /// <summary>
    /// Baja el contenido de una IMAGEN entrante (que envio el contacto) como base64 + mime, para que el
    /// agente la "vea". <paramref name="externalMessageId"/> es el id de WhatsApp del mensaje. Solo Evolution
    /// por ahora (Cloud/YCloud devuelven null). Null si no se pudo bajar. Portado de ECOREX.
    /// </summary>
    Task<(string MimeType, string Base64)?> FetchInboundImageAsync(Guid lineId, string externalMessageId,
        CancellationToken ct = default);

    /// <summary>
    /// Baja el contenido de CUALQUIER media entrante (imagen/audio/pdf) como base64 + mime (crudo, puede
    /// venir null). Solo Evolution por ahora (Cloud/YCloud devuelven null). Null si no se pudo bajar.
    /// </summary>
    Task<(string? MimeType, string Base64)?> FetchInboundMediaAsync(Guid lineId, string externalMessageId,
        CancellationToken ct = default);
}

/// <summary>Gestion de agentes de IA de la copropiedad: proveedor, prompt, encendido, recursos y prompts enrutados.</summary>
public interface IAiAgentService
{
    Task<IReadOnlyList<AiAgentDto>> ListAsync(CancellationToken ct = default);
    Task<AiAgentDetailDto?> GetAsync(Guid id, CancellationToken ct = default);

    Task<AiAgentDto?> CreateAsync(CreateAiAgentRequest request, CancellationToken ct = default);
    Task<AiAgentDto?> UpdateAsync(Guid id, UpdateAiAgentRequest request, CancellationToken ct = default);
    Task<AiAgentDto?> SetActiveAsync(Guid id, bool active, CancellationToken ct = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);

    Task<AiAgentResourceDto?> AddResourceAsync(CreateAgentResourceRequest request, CancellationToken ct = default);
    Task<AiAgentResourceDto?> UpdateResourceAsync(Guid id, UpdateAgentResourceRequest request, CancellationToken ct = default);
    Task<bool> DeleteResourceAsync(Guid id, CancellationToken ct = default);

    Task<AiAgentPromptDto?> AddPromptAsync(CreateAgentPromptRequest request, CancellationToken ct = default);
    Task<AiAgentPromptDto?> UpdatePromptAsync(Guid id, UpdateAgentPromptRequest request, CancellationToken ct = default);
    Task<bool> DeletePromptAsync(Guid id, CancellationToken ct = default);

    // ----- Tools MCP habilitadas por agente (Capa MCP) -----
    /// <summary>Tools MCP que el agente tiene habilitadas (la seleccion persistida).</summary>
    Task<IReadOnlyList<AgentMcpToolSelection>> GetMcpToolsAsync(Guid agentId, CancellationToken ct = default);

    /// <summary>Reemplaza por completo la seleccion de tools MCP del agente. Devuelve false si el agente no existe.</summary>
    Task<bool> SetMcpToolsAsync(Guid agentId, IReadOnlyList<AgentMcpToolSelection> tools, CancellationToken ct = default);

    // ----- Duplicado + versionado de prompts (portado de CUBOT.travels) -----
    /// <summary>Duplica un agente: copia toda la config (prompts, recursos, MCP tools, PromptHistory) menos
    /// los datos vivos (no se duplican vinculos a lineas). El nuevo agente queda apagado.</summary>
    Task<AiAgentDto?> DuplicateAsync(Guid sourceId, CancellationToken ct = default);

    /// <summary>Lista las ultimas 5 versiones del prompt + enrutados del agente (red de seguridad).</summary>
    Task<IReadOnlyList<AiAgentPromptVersionDto>> GetPromptHistoryAsync(Guid agentId, CancellationToken ct = default);

    /// <summary>Restaura una version anterior del prompt (reemplaza SystemPrompt + AiAgentPrompts).</summary>
    Task<AiAgentDetailDto?> RestorePromptVersionAsync(Guid agentId, int versionIndex, CancellationToken ct = default);
}

/// <summary>Vinculos agente IA &lt;-&gt; lineas WhatsApp ("lineas atendidas"). Portado de CUBOT.travels.</summary>
public interface IAiAgentLineBindingService
{
    /// <summary>Una fila por cada linea de la copropiedad, marcando cual atiende este agente.</summary>
    Task<IReadOnlyList<AgentLineBindingRowDto>> ListForAgentAsync(Guid agentId, CancellationToken ct = default);

    /// <summary>Vincula/desvincula una linea al agente. Una linea solo la atiende un agente a la vez.</summary>
    Task<bool> SetAsync(Guid agentId, SetAgentLineBindingRequest request, CancellationToken ct = default);
}

/// <summary>Datos cache del agente: definicion de campos + valores percibidos por sesion. Portado de CUBOT.travels.</summary>
public interface IAiAgentCacheService
{
    Task<IReadOnlyList<AiAgentCacheFieldDto>> ListFieldsAsync(Guid agentId, CancellationToken ct = default);
    Task<AiAgentCacheFieldDto?> CreateFieldAsync(Guid agentId, CreateAgentCacheFieldRequest request, CancellationToken ct = default);
    Task<AiAgentCacheFieldDto?> UpdateFieldAsync(Guid fieldId, UpdateAgentCacheFieldRequest request, CancellationToken ct = default);
    Task<bool> DeleteFieldAsync(Guid fieldId, CancellationToken ct = default);

    /// <summary>Marca todos los campos del agente como actualizables o sticky de una vez. Devuelve cuantos cambiaron.</summary>
    Task<int> BulkSetFieldsUpdatableAsync(Guid agentId, bool isUpdatable, CancellationToken ct = default);

    /// <summary>Valores percibidos en una sesion (una fila por campo definido, valor null si no capturado).</summary>
    Task<IReadOnlyList<AiAgentCacheValueDto>> GetValuesAsync(Guid agentId, Guid sessionId, CancellationToken ct = default);
    Task<AiAgentCacheValueDto?> SetValueAsync(SetAgentCacheValueRequest request, CancellationToken ct = default);
    Task<int> ClearValuesAsync(Guid agentId, Guid sessionId, CancellationToken ct = default);
}

/// <summary>Inferencia de IA (probar un agente). Resuelve credenciales del proveedor desde la config global de SuperAdmin.</summary>
public interface IAiInferenceService
{
    /// <summary>
    /// Prueba un agente. Si el agente tiene tools MCP habilitadas y se pasa bearerToken (el JWT
    /// del usuario), corre el loop de function-calling ejecutando las tools con ese token (hereda
    /// tenant + permisos). Sin tools o sin token: completado simple de un turno.
    /// </summary>
    Task<AiChatResult> TestChatAsync(Guid agentId, IReadOnlyList<AiChatTurn> turns, string? systemPromptOverride = null, string? bearerToken = null, string? contactPhone = null, Guid? conversationId = null, CancellationToken ct = default);

    /// <summary>
    /// Corre un agente con herramientas LOCALES (no MCP): el que llama define las herramientas y las ejecuta en
    /// proceso con el tenant y el usuario del request (lo usa el asistente @Propia de Canales). Usa el prompt,
    /// proveedor y modelo del agente, su cuota y la bitacora de consumo, igual que TestChatAsync.
    /// </summary>
    Task<AiChatResult> ChatConHerramientasAsync(Guid agentId, IReadOnlyList<AiChatTurn> turns, IReadOnlyList<AiToolSpec> herramientas,
        Func<AiToolCall, CancellationToken, Task<string>> ejecutar, CancellationToken ct = default)
        => Task.FromResult(new AiChatResult(false, null, "Este motor no soporta herramientas locales."));

    /// <summary>
    /// Pre-procesa un MEDIA entrante (audio/pdf) del residente con el proveedor del agente: devuelve
    /// texto plano (transcripcion de la nota de voz o extraccion del documento) para inyectarlo como
    /// texto en el turno antes de la inferencia principal. base64 crudo + mime + instruccion en espanol.
    /// Null si no se pudo (proveedor no soportado, cuota, error). Portado de ECOREX (ingesta multimodal).
    /// </summary>
    Task<string?> DescribeInboundMediaAsync(Guid agentId, string mimeType, string base64, string instruction, CancellationToken ct = default);
}

/// <summary>
/// Reactivacion/seguimiento: envia mensajes automaticos a conversaciones inactivas segun una secuencia
/// de pasos configurada por agente. La corrida la dispara un job en background (por tenant). Portado de ECOREX.
/// </summary>
public interface IAgentReactivacionService
{
    /// <summary>Lee la config de reactivacion del agente (vacia si no tiene).</summary>
    Task<AgentReactivacionConfig> GetConfigAsync(Guid agentId, CancellationToken ct = default);

    /// <summary>Guarda la config de reactivacion del agente (config vacia -> limpia el campo).</summary>
    Task<bool> SaveConfigAsync(Guid agentId, AgentReactivacionConfig config, CancellationToken ct = default);

    /// <summary>
    /// Corre la reactivacion para el TENANT ACTUAL (debe estar fijado en el contexto): barre los agentes
    /// con reactivacion, sus lineas conectadas y las conversaciones activas, y envia el paso que corresponda.
    /// Devuelve cuantos mensajes se enviaron. La invoca el job en background por cada tenant.
    /// </summary>
    Task<int> RunTenantAsync(CancellationToken ct = default);
}

/// <summary>
/// Ola H - enrutamiento de las tareas que el agente crea con crear_tarea: whitelist de tableros + lista de
/// asignados para el reparto round-robin. Portado de ECOREX. La ROTACION en si la hace la tool crear_tarea.
/// </summary>
public interface IAgentEnrutamientoService
{
    /// <summary>Lee la config de enrutamiento del agente (tableros permitidos + asignados con nombre). Null si no existe el agente.</summary>
    Task<AgentEnrutamientoDto?> GetConfigAsync(Guid agentId, CancellationToken ct = default);

    /// <summary>Guarda la config. Listas vacias limpian los campos. Si cambia la lista/orden de asignados, reinicia el cursor a 0. Devuelve false si no existe el agente.</summary>
    Task<bool> SaveConfigAsync(Guid agentId, AgentEnrutamientoSaveRequest req, CancellationToken ct = default);
}

/// <summary>Registro y reporte de consumo de IA de la copropiedad + control de cuota del plan.</summary>
public interface IAiUsageService
{
    Task RecordAsync(Guid? agentId, AiProvider provider, string model, int inputTokens, int outputTokens, string source, bool success, CancellationToken ct = default);
    Task<AiUsageSummaryDto> GetSummaryAsync(CancellationToken ct = default);
    Task<AiQuotaDto> GetQuotaAsync(CancellationToken ct = default);
}

// ---------- Clientes HTTP externos (impl en Infrastructure) ----------

/// <summary>Cliente HTTP del servidor Evolution API (WhatsApp). La API key va en el header "apikey".</summary>
public interface IEvolutionApiClient
{
    Task<EvolutionPingResult> CheckAsync(string baseUrl, string apiKey, CancellationToken ct = default);
    Task<EvolutionInstanceResult> CreateInstanceAsync(string baseUrl, string apiKey, string instanceName, CancellationToken ct = default);
    Task<EvolutionInstanceResult> ConnectAsync(string baseUrl, string apiKey, string instanceName, CancellationToken ct = default);
    Task<EvolutionInstanceResult> GetStateAsync(string baseUrl, string apiKey, string instanceName, CancellationToken ct = default);
    Task<bool> DeleteInstanceAsync(string baseUrl, string apiKey, string instanceName, CancellationToken ct = default);
    Task<EvolutionSendResult> SendTextAsync(string baseUrl, string apiKey, string instanceName, string phone, string text, CancellationToken ct = default);
    Task<EvolutionSendResult> SendMediaAsync(string baseUrl, string apiKey, string instanceName, string phone, string mediaUrl, string? caption, CancellationToken ct = default);
    /// <summary>Envia un adjunto por URL con tipo explicito (image/video/audio/document). fileName da titulo al documento.</summary>
    Task<EvolutionSendResult> SendMediaTypedAsync(string baseUrl, string apiKey, string instanceName, string phone, string mediatype, string mediaUrl, string? caption, string? fileName, CancellationToken ct = default);
    /// <summary>Envia una ubicacion (lat/long) por la instancia.</summary>
    Task<EvolutionSendResult> SendLocationAsync(string baseUrl, string apiKey, string instanceName, string phone, double latitude, double longitude, string? name, string? address, CancellationToken ct = default);
    /// <summary>Reacciona a un mensaje con un emoji. remoteJid+id identifican el mensaje entrante (fromMe=false).</summary>
    Task<EvolutionSendResult> SendReactionAsync(string baseUrl, string apiKey, string instanceName, string remoteJid, string messageId, string emoji, CancellationToken ct = default);
    /// <summary>Baja el base64 (+mime) de un media entrante por la clave del mensaje (POST /chat/getBase64FromMediaMessage).</summary>
    Task<EvolutionMediaResult> GetBase64FromMediaMessageAsync(string baseUrl, string apiKey, string instanceName, string messageKeyId, CancellationToken ct = default);
    Task<EvolutionSendResult> SetWebhookAsync(string baseUrl, string apiKey, string instanceName, string webhookUrl, string token, CancellationToken ct = default);
}

/// <summary>
/// Cliente HTTP de WhatsApp Cloud API (Meta Graph v21). Las credenciales (phone number id +
/// access token) se entregan por llamada; el cliente no conoce la entidad ni el ISecretProtector.
/// Portado de CUBOT.travels.
/// </summary>
public interface IWhatsAppCloudClient
{
    Task<WhatsAppCloudCheckResult> CheckAsync(WhatsAppCloudCredentials credentials, CancellationToken ct = default);
    Task<WhatsAppCloudSendResult> SendTextAsync(WhatsAppCloudCredentials credentials, string toPhone, string text, CancellationToken ct = default);
    Task<WhatsAppCloudSendResult> SendMediaAsync(WhatsAppCloudCredentials credentials, string toPhone, WhatsAppCloudMediaKind kind, string mediaUrl, string? caption, string? fileName, CancellationToken ct = default);
    /// <summary>Envia una plantilla (template) aprobada de Meta. bodyParams son los valores {{1}},{{2}}... del cuerpo.</summary>
    Task<WhatsAppCloudSendResult> SendTemplateAsync(WhatsAppCloudCredentials credentials, string toPhone, string templateName, string languageCode, IReadOnlyList<string> bodyParams, CancellationToken ct = default);
    Task<WhatsAppCloudSendResult> SendLocationAsync(WhatsAppCloudCredentials credentials, string toPhone, double latitude, double longitude, string? name, string? address, CancellationToken ct = default);
    /// <summary>Reacciona a un mensaje (type=reaction). messageId es el wamid del entrante; emoji vacio quita la reaccion.</summary>
    Task<WhatsAppCloudSendResult> SendReactionAsync(WhatsAppCloudCredentials credentials, string toPhone, string messageId, string emoji, CancellationToken ct = default);
}

/// <summary>
/// Cliente HTTP del BSP oficial YCloud (REST api.ycloud.com/v2). Las credenciales (API key +
/// numero remitente) se entregan por llamada; el cliente NO conoce la entidad ni el ISecretProtector.
/// La API key va en el header "X-API-Key". Espeja a IWhatsAppCloudClient (Meta).
/// </summary>
public interface IYCloudApiClient
{
    /// <summary>Valida la API key y que el numero remitente exista en la cuenta YCloud.</summary>
    Task<YCloudCheckResult> CheckAsync(YCloudCredentials credentials, CancellationToken ct = default);
    Task<YCloudSendResult> SendTextAsync(YCloudCredentials credentials, string toPhone, string text, CancellationToken ct = default);
    Task<YCloudSendResult> SendMediaAsync(YCloudCredentials credentials, string toPhone, WhatsAppCloudMediaKind kind, string mediaUrl, string? caption, string? fileName, CancellationToken ct = default);
    /// <summary>Envia una plantilla aprobada. bodyParams son los valores {{1}},{{2}}... del cuerpo.</summary>
    Task<YCloudSendResult> SendTemplateAsync(YCloudCredentials credentials, string toPhone, string templateName, string languageCode, IReadOnlyList<string> bodyParams, CancellationToken ct = default);
    Task<YCloudSendResult> SendLocationAsync(YCloudCredentials credentials, string toPhone, double latitude, double longitude, string? name, string? address, CancellationToken ct = default);
    /// <summary>Reacciona a un mensaje (type=reaction). messageId es el wamid del entrante; emoji vacio quita la reaccion.</summary>
    Task<YCloudSendResult> SendReactionAsync(YCloudCredentials credentials, string toPhone, string messageId, string emoji, CancellationToken ct = default);

    /// <summary>
    /// Lista las plantillas HSM (templates) de la cuenta YCloud de estas credenciales, para IMPORTARLAS. Resuelve
    /// la WABA internamente desde los phoneNumbers de la cuenta (PROPIA no la guarda en la linea). Pagina el listado
    /// completo y devuelve cada plantilla con su contenido (cuerpo, header, pie, variables de ejemplo y botones).
    /// </summary>
    Task<YCloudTemplateListResult> ListTemplatesAsync(YCloudCredentials credentials, CancellationToken ct = default);
}

/// <summary>Cliente HTTP de inferencia para los proveedores de IA (Claude, Gemini, OpenAI, DeepSeek).</summary>
public interface IAiProviderClient
{
    Task<AiChatResult> CompleteAsync(AiProvider provider, string apiKey, string? baseUrl, string model,
        string systemPrompt, IReadOnlyList<AiChatTurn> turns, CancellationToken ct = default);

    /// <summary>
    /// Una ronda de completado CON tools (function-calling). Devuelve texto final o la lista de
    /// tools que el modelo quiere ejecutar. El orquestador (AiInferenceService) las ejecuta y
    /// vuelve a llamar con los resultados en el historial. Soporta OpenAI/DeepSeek/Gemini
    /// (formato OpenAI) y Claude (formato nativo).
    /// </summary>
    Task<AiCompletion> CompleteWithToolsAsync(AiProvider provider, string apiKey, string? baseUrl, string model,
        string systemPrompt, IReadOnlyList<AiToolMessage> messages, IReadOnlyList<AiToolSpec> tools, CancellationToken ct = default);

    /// <summary>
    /// Extrae datos estructurados de un DOCUMENTO (PDF/imagen) mandandolo NATIVO al modelo, con un
    /// JSON schema de salida (el modelo debe responder JSON que cumpla el schema). Hoy soporta Gemini
    /// (inline_data + response_schema). Devuelve el JSON en Text, o Ok=false con el error. La API key
    /// llega descifrada; el documento no se persiste ni se loggea aqui.
    /// </summary>
    Task<AiChatResult> ExtractFromDocumentAsync(AiProvider provider, string apiKey, string? baseUrl, string model,
        string instruction, byte[] documentBytes, string mimeType, string jsonSchema, CancellationToken ct = default);

    /// <summary>
    /// Describe/transcribe un MEDIA (audio, pdf, imagen) mandandolo NATIVO al modelo y devolviendo TEXTO
    /// plano segun la instruccion (sin JSON schema). Lo usa la ingesta multimodal para transcribir notas
    /// de voz y extraer texto de PDF entrantes. Hoy soporta Gemini (inline_data). Otros proveedores:
    /// Ok=false "no soportado". La API key llega descifrada; el media no se persiste ni se loggea aqui.
    /// </summary>
    Task<AiChatResult> DescribeMediaAsync(AiProvider provider, string apiKey, string? baseUrl, string model,
        string instruction, byte[] mediaBytes, string mimeType, CancellationToken ct = default);
}
