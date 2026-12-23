using Propia.Api.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Prometheus;
using Propia.Api.Controllers;
using Propia.Api.Middleware;
using Propia.Infrastructure;
using Propia.Infrastructure.Auth;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.SuperAdmin;
using Propia.Web.Components;
using Serilog;
using Serilog.Formatting.Compact;

// ============================================================================
// HOST UNIFICADO: la Web (Blazor Server + WASM) hostea TAMBIEN la API REST,
// SignalR, el servidor MCP, los jobs y /uploads. Un solo proceso, un solo
// servicio Railway, un solo origen -> las URLs /uploads/* caen en la misma app
// que las guardo (arregla las imagenes de raiz). Fusion de los dos Program.cs.
// ============================================================================

var builder = WebApplication.CreateBuilder(args);

// ---- Logging estructurado (Serilog): stdout + file rotativo ----
builder.Host.UseSerilog((ctx, lc) =>
{
    lc.ReadFrom.Configuration(ctx.Configuration)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Application", "Propia")
        .Enrich.WithProperty("Environment", ctx.HostingEnvironment.EnvironmentName)
        .WriteTo.Console(new CompactJsonFormatter());

    var logsDir = ctx.Configuration["Serilog:FileSink:Directory"] ?? "logs";
    try
    {
        if (!Path.IsPathRooted(logsDir))
            logsDir = Path.Combine(ctx.HostingEnvironment.ContentRootPath, logsDir);
        Directory.CreateDirectory(logsDir);
        lc.WriteTo.File(
            new CompactJsonFormatter(),
            Path.Combine(logsDir, "propia-.log"),
            rollingInterval: Serilog.RollingInterval.Day,
            retainedFileCountLimit: 7,
            fileSizeLimitBytes: 50 * 1024 * 1024,
            rollOnFileSizeLimit: true,
            shared: false);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[Serilog file sink] no se pudo configurar (se sigue con consola): {ex.Message}");
    }
});

// ==================== Servicios: UI (Blazor) ====================
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(o =>
    {
        // DetailedErrors: en dev siempre; en prod se puede ENCENDER temporalmente con la env var
        // Blazor__DetailedErrors=true para que una excepcion de render/handler del servidor llegue al
        // navegador (consola) en vez de tragarse en silencio. Apagar la env var para revertir.
        if (builder.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Blazor:DetailedErrors"))
            o.DetailedErrors = true;
        // Retener el circuito desconectado varios minutos: si el usuario deja la pestana quieta
        // o hay un microcorte de red, al volver se reengancha al MISMO circuito (conserva estado)
        // en vez de fallar y mostrar "Recargar pagina".
        // 15 min (antes 5): una pestana dejada quieta un rato vuelve al MISMO circuito sin recargar.
        o.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(15);
        o.DisconnectedCircuitMaxRetained = 200;
    })
    .AddHubOptions(o =>
    {
        // Tolerar pestanas en segundo plano (timers throttled por el navegador) sin cortar el
        // circuito tan rapido: es la causa mas comun del "Reconectando..." al dejar quieta la app.
        o.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
        o.KeepAliveInterval = TimeSpan.FromSeconds(15);
        o.HandshakeTimeout = TimeSpan.FromSeconds(30);
        o.MaximumReceiveMessageSize = 10 * 1024 * 1024;
        // Direccion del navegador para el limite de intentos por persona (ClienteIpHandler).
        Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter(o, new Propia.Web.Services.ClienteIpCircuito());
    })
    .AddInteractiveWebAssemblyComponents();

builder.Services.AddScoped<Propia.Web.Components.Shared.Modals.IModalService,
                          Propia.Web.Components.Shared.Modals.ModalService>();

// Permisos del usuario actual (cache por circuito) para ocultar en la UI lo que no puede hacer.
builder.Services.AddScoped<Propia.Web.Services.MisPermisos>();
// Asistente Paty: estado por circuito (conversacion, contexto de la pagina, panel abierto).
builder.Services.AddScoped<Propia.Web.Services.PatyEstado>();
// Vista de Documentos de la copropiedad (Carpetas | Plano, la fija el Super Admin), cache por circuito.
builder.Services.AddScoped<Propia.Web.Services.ModeloDocumentos>();

// Diagnostico (temporal) del circuito Blazor: loguea open/up/down/closed para cazar el caso
// "UI pensando pero server 200". Barato; se puede dejar o subir su categoria de log a Warning.
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler,
                          Propia.Web.Diagnostics.DiagnosticCircuitHandler>();

// HttpClient hacia la propia API. Ahora vive en el MISMO proceso; en dev apunta a
// la propia app (loopback), en prod a PropiaApi:BaseUrl (su propio origen interno).
// Direccion del navegador en cada llamada a la API: el limite de intentos se cuenta por persona (LimiteIntentos).
builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<Propia.Web.Services.ClienteIpHandler>();
builder.Services.AddLimiteIntentos(builder.Configuration);

builder.Services.AddHttpClient("PropiaApi", client =>
{
    var baseUrl = builder.Configuration["PropiaApi:BaseUrl"] ?? "https://localhost:7113";
    client.BaseAddress = new Uri(baseUrl);
    // 75s (> los 60s del cliente de IA) para que una respuesta lenta del proveedor llegue como
    // error legible del backend en vez de cortarse aqui con un TaskCanceledException generico.
    client.Timeout = TimeSpan.FromSeconds(75);
})
.ConfigurePrimaryHttpMessageHandler(sp =>
{
    var env = sp.GetRequiredService<IWebHostEnvironment>();
    var handler = new HttpClientHandler();
    if (env.IsDevelopment())
        handler.ServerCertificateCustomValidationCallback =
            HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
    return handler;
})
.AddHttpMessageHandler<Propia.Web.Services.ClienteIpHandler>();

// Cliente LARGO hacia la propia API: para la extraccion por VISION (DeepSeek lee las imagenes de un PDF
// escaneado) que puede tardar minutos. 5 min, igual que el cliente de IA del backend.
builder.Services.AddHttpClient("PropiaApiLong", client =>
{
    var baseUrl = builder.Configuration["PropiaApi:BaseUrl"] ?? "https://localhost:7113";
    client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromMinutes(5);
})
.ConfigurePrimaryHttpMessageHandler(sp =>
{
    var env = sp.GetRequiredService<IWebHostEnvironment>();
    var handler = new HttpClientHandler();
    if (env.IsDevelopment())
        handler.ServerCertificateCustomValidationCallback =
            HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
    return handler;
})
.AddHttpMessageHandler<Propia.Web.Services.ClienteIpHandler>();

// ==================== Servicios: API (controllers, infra, signalr, mcp, jobs) ====================
// AddApplicationPart: los controllers viven en el ensamblado Propia.Api (referenciado),
// no en el ensamblado de entrada, asi que hay que registrarlos explicitamente.
builder.Services.AddControllers()
    .AddApplicationPart(typeof(AdminController).Assembly);
builder.Services.AddOpenApi();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSignalR();
builder.Services.AddScoped<Propia.Application.InfraestructuraIa.IChatBroadcaster, Propia.Api.Hubs.ChatBroadcaster>();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<PropiaDbContext>("postgresql", tags: new[] { "ready" });

// Background jobs (scheduler como IHostedService + Singleton tipado).
// El bucle automatico se puede apagar por config (Jobs:Enabled=false), igual que en Propia.Api:
// la Web hostea los mismos jobs, asi que con varias instancias contra la misma BD tambien los
// duplicaria. Default true: prod y la Web principal no cambian. El AddSingleton queda SIEMPRE
// (los controllers de monitoria lo inyectan para disparar un job a mano).
builder.Services.AddSingleton<Propia.Infrastructure.Jobs.BackgroundJobScheduler>();
if (builder.Configuration.GetValue("Jobs:Enabled", true))
{
    builder.Services.AddHostedService(sp =>
        sp.GetRequiredService<Propia.Infrastructure.Jobs.BackgroundJobScheduler>());
}

// Cola de despacho del agente IA (auto-respuesta a entrantes). El Singleton lo registra
// AddInfrastructure; aqui lo arrancamos como IHostedService (el bucle que agrupa rafagas y despacha).
builder.Services.AddHostedService(sp =>
    sp.GetRequiredService<Propia.Infrastructure.InfraestructuraIa.AgentDispatchQueue>());

// Forwarded Headers (proxy de Railway / cualquier reverse proxy).
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

// CORS: con host unificado el navegador llama al MISMO origen (no hace falta), pero
// se mantiene para origenes configurados por si algun cliente externo consume la API.
var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(policy =>
{
    if (allowedOrigins.Length > 0)
    {
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    }
    else
    {
        policy.WithOrigins(
                "https://localhost:7113", "http://localhost:5105",
                "https://app.propia.cubot.com.co")
              .AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    }
}));

// Autenticacion JWT (para la API). No interfiere con Blazor: las peticiones de pagina
// no llevan Bearer, quedan anonimas y las paginas validan sesion client-side (SessionHelper).
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer()
    // Token de API de la Consola A&D (Bearer pak_...): solo lo usa la politica SuperAdmin.
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, Propia.Api.Authorization.SuperAdminApiTokenHandler>(
        Propia.Api.Authorization.SuperAdminApiTokenHandler.Scheme, null);

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtSettings>>((bearer, jwtOpts) =>
    {
        var jwt = jwtOpts.Value;
        if (string.IsNullOrWhiteSpace(jwt.SigningKey) || jwt.SigningKey.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey ausente o muy corta (min 32 chars).");

        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };

        // SignalR over WebSocket no permite headers: el token viaja en query string.
        bearer.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                // Un token de API (pak_...) no es un JWT: lo resuelve el esquema SuperAdminApiToken.
                if (Propia.Api.Authorization.SuperAdminApiTokenHandler.TraeToken(ctx.Request)) { ctx.NoResult(); return Task.CompletedTask; }
                var accessToken = ctx.Request.Query["access_token"];
                var path = ctx.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                    ctx.Token = accessToken;
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    // Acepta el JWT de la consola o un token de API de Super Admin (Bearer pak_...).
    options.AddPolicy(AdminController.SuperAdminPolicy, policy =>
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, Propia.Api.Authorization.SuperAdminApiTokenHandler.Scheme)
              .RequireAuthenticatedUser()
              .RequireClaim("is_super_admin", "true"));
});

// ---- Servidor MCP (tool-layer para agentes) montado en /mcp ----
var mcpJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
};
mcpJsonOptions.Converters.Add(new JsonStringEnumConverter());
builder.Services.AddMcpServer()
    .WithHttpTransport(o => { o.Stateless = true; })
    .WithTools<Propia.Api.Mcp.MiCopropiedadConsultaTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.MiCopropiedadCreacionTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.MiCopropiedadEdicionTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.ServiciosConsultaTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.ServiciosCreacionTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.VerificarResidenciaTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.PqrsdAgenteTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.PqrsdEquipoTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.TareasEquipoTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.MantenimientoSegurosEquipoTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.PatyArchivoTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.TareasAgenteTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.AsistenteConsultaTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.AsistenteCarteraTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.AsistenteIndicadoresTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.PlataformaBienvenidaTools>(mcpJsonOptions);

var app = builder.Build();

// ==================== Pipeline ====================
app.UseForwardedHeaders();

// S-09/S-19: cabeceras de seguridad en TODAS las respuestas.
// - nosniff: evita el MIME sniffing sobre binarios subidos por usuarios.
// - CSP: limita de donde se cargan scripts/estilos/fuentes/imagenes y bloquea el embebido en
//   iframes de terceros (clickjacking). Se permite 'unsafe-inline' en script/style porque Blazor
//   y la plantilla usan scripts/estilos inline, y los CDNs que la app carga de verdad (SignalR en
//   unpkg, TinyMCE en jsdelivr, fuentes de Google). Aun con eso, object-src 'none', base-uri 'self'
//   y frame-ancestors 'self' cierran vectores reales.
//   frame-src admite blob: para el visor de PDF del explorador de folders (blob creado por la propia
//   pagina desde el preview del API; un data: URI en iframe lo bloquea Chrome).
const string Csp =
    "default-src 'self'; " +
    "script-src 'self' 'unsafe-inline' 'wasm-unsafe-eval' https://unpkg.com https://cdn.jsdelivr.net; " +
    "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com https://cdn.jsdelivr.net; " +
    "font-src 'self' https://fonts.gstatic.com data:; " +
    "img-src 'self' data: blob: https:; " +
    "connect-src 'self' https: wss: ws:; " +
    "frame-src 'self' blob:; object-src 'none'; base-uri 'self'; frame-ancestors 'self'";
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "SAMEORIGIN";
    h["Referrer-Policy"] = "strict-origin-when-cross-origin";
    h["Content-Security-Policy"] = Csp;
    await next();
});

// Bootstrap del founder SuperAdmin (prod, idempotente desde env vars). No-op si no estan.
await SuperAdminSeeder.EnsureBootstrapFounderAsync(app.Services, app.Configuration);

// Catalogo global de listas (fuente de "fabrica" editable desde la consola A&D). Idempotente,
// corre SIEMPRE: inserta solo las semillas que falten; no pisa lo que A&D ya edito.
try { await Propia.Infrastructure.Catalogos.CatalogoListasSeeder.EnsureAsync(app.Services); }
catch (Exception ex) { app.Logger.LogWarning(ex, "CatalogoListasSeeder fallo (no bloquea el arranque)."); }

// Plantillas de los agentes del sistema (Agente Documental, Auxiliar Administrativo). Corre SIEMPRE:
// solo crea la plantilla si falta; no pisa lo que el Super Admin edito.
try { await AgenteDocumentalSeeder.EnsureAsync(app.Services); await AuxiliarAdministrativoSeeder.EnsureAsync(app.Services); await AgenteActaAsambleaSeeder.EnsureAsync(app.Services); await CorrectorTextoSeeder.EnsureAsync(app.Services); await CoordinadorCorreoSeeder.EnsureAsync(app.Services); await RadicadorPqrsdSeeder.EnsureAsync(app.Services); await ResumenCanalSeeder.EnsureAsync(app.Services); await AsistenteCanalSeeder.EnsureAsync(app.Services); }
catch (Exception ex) { app.Logger.LogWarning(ex, "Semillas de agentes del sistema fallaron (no bloquea el arranque)."); }

if (app.Environment.IsDevelopment())
{
    await SuperAdminSeeder.EnsureDevFounderAsync(app.Services);
    await DemoSeeder.EnsureDemoDataAsync(app.Services);
    app.UseWebAssemblyDebugging();
    app.MapOpenApi();
    app.UseHttpsRedirection();  // dev usa cert self-signed
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();  // TLS lo termina el proxy de Railway; el contenedor escucha HTTP.
}

// S-09: en produccion los archivos van por R2 (URLs propias del bucket), NO por /uploads de la app;
// se bloquea la ruta /uploads/* para no exponer un directorio local. En Development el storage es
// local (wwwroot/uploads) y si se sirve.
if (app.Environment.IsDevelopment())
{
    Directory.CreateDirectory(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "uploads"));
}
else
{
    app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/uploads")) { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return; }
        await next();
    });
}
app.UseStaticFiles(new StaticFileOptions
{
    // S-09: los adjuntos que NO sean visualizables de forma segura se descargan (Content-Disposition:
    // attachment) en vez de abrirse inline, para que un HTML/SVG malicioso subido como "archivo" no se
    // ejecute en el origen. Las imagenes y los PDF SI se sirven inline: ambos los renderiza el navegador
    // en un visor aislado (no ejecutan scripts en el origen), lo que habilita la previsualizacion en el
    // modal de PQRSD. Todo lo demas (HTML, SVG, docx, ...) sigue forzado a descarga.
    OnPrepareResponse = ctx =>
    {
        if (ctx.Context.Request.Path.StartsWithSegments("/uploads"))
        {
            var ct = ctx.Context.Response.ContentType ?? string.Empty;
            var inlineSeguro = ct.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                || ct.Equals("application/pdf", StringComparison.OrdinalIgnoreCase);
            if (!inlineSeguro)
                ctx.Context.Response.Headers["Content-Disposition"] = "attachment";
        }
    }
});

// Routing explicito antes de metricas/auth.
app.UseRouting();
// Limite de intentos (login, PQRSD publico...): va despues de UseRouting, como en la API.
app.UseRateLimiter();
app.UseHttpMetrics();  // Prometheus: nombre de ruta normalizada
app.UseCors();

app.UseAuthentication();
app.UseAuthorization();
// Clave temporal pendiente (claim pwd_chg): solo /connect/* hasta que el usuario la cambie.
app.UseMiddleware<Propia.Api.Middleware.ClaveTemporalMiddleware>();

// Antiforgery (requerido por Blazor). Va tras routing/auth y antes de los endpoints.
// No bloquea los controllers [ApiController] (no tienen metadata de antiforgery).
app.UseAntiforgery();

// TenantMiddleware: NO en health ni en la infraestructura de Blazor (_blazor / _framework).
app.UseWhen(
    ctx => !ctx.Request.Path.StartsWithSegments("/health")
        && !ctx.Request.Path.StartsWithSegments("/_blazor")
        && !ctx.Request.Path.StartsWithSegments("/_framework"),
    branch =>
    {
        branch.UseMiddleware<TenantMiddleware>();
        // Rol de residente: solo PQRSD y su cuenta (necesita el tenant ya fijado para leer su rol).
        branch.UseMiddleware<Propia.Api.Middleware.ResidenteSoloPqrsdMiddleware>();
        // Lee X-Contact-Phone / X-Conversation-Id (server-set por el McpGateway) para las tools MCP.
        branch.UseMiddleware<Propia.Api.Middleware.AgentCallContextMiddleware>();
    });

// ---- Endpoints: API ----
app.MapControllers();
app.MapHub<Propia.Api.Hubs.ChatHub>("/hubs/chat");
app.MapMcp("/mcp").RequireAuthorization();
app.MapMetrics("/metrics");

// ---- Endpoints: Blazor ----
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(Propia.Web.Client._Imports).Assembly);

// ---- Health checks ----
var startedAt = DateTimeOffset.UtcNow;
app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.1.0-pilot",
    uptimeSeconds = (int)(DateTimeOffset.UtcNow - startedAt).TotalSeconds,
    serverTime = DateTimeOffset.UtcNow
}));

app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            status = report.Status.ToString().ToLowerInvariant(),
            totalDurationMs = report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString().ToLowerInvariant(),
                durationMs = e.Value.Duration.TotalMilliseconds,
                description = e.Value.Description
            })
        });
        await context.Response.WriteAsync(json);
    }
});

app.Run();
