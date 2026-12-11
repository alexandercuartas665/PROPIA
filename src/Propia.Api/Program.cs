using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Prometheus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Propia.Api.Controllers;
using Propia.Api.Middleware;
using Propia.Infrastructure;
using Propia.Infrastructure.Auth;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.SuperAdmin;
using Serilog;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);

// ---- Logging estructurado: stdout (Railway captura nativamente) + file rotativo ----
// Frente C observabilidad: el archivo rotativo da resilience offline (si el agregador
// externo cae, no perdemos logs). En piloto se rota diario + se mantienen 7 dias.
// En produccion se cambia o anade sink a Grafana Loki / Better Stack.
builder.Host.UseSerilog((ctx, lc) =>
{
    lc.ReadFrom.Configuration(ctx.Configuration)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Application", "Propia.Api")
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
            Path.Combine(logsDir, "propia-api-.log"),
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

// ---- Servicios ----
builder.Services.AddControllers();
builder.Services.AddOpenApi();

// S-03: rate limiting en endpoints anonimos sensibles (login, token, mfa, OTP, invitacion, PQRSD publico).
// Politica "auth" particionada por IP real (normalizada por UseForwardedHeaders). Complementa el lockout
// por cuenta: frena fuerza bruta distribuida y enumeracion. 429 al exceder.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Limite configurable (alto en pruebas de integracion para no interferir): RateLimit:AuthPermitPerMinute.
    var authPermit = int.TryParse(builder.Configuration["RateLimit:AuthPermitPerMinute"], out var lim) ? lim : 15;
    options.AddPolicy("auth", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(ip, _ =>
            new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });
});
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSignalR();
builder.Services.AddScoped<Propia.Application.InfraestructuraIa.IChatBroadcaster, Propia.Api.Hubs.ChatBroadcaster>();

// ---- Health checks enriquecidos (Frente C) ----
// Mas alla de /health (liveness simple), agregamos /health/ready con check real
// del DbContext via Microsoft.Extensions.Diagnostics.HealthChecks.
builder.Services.AddHealthChecks()
    .AddDbContextCheck<PropiaDbContext>("postgresql", tags: new[] { "ready" });

// Background jobs (BackgroundJobScheduler como IHostedService + Singleton tipado).
// Solo en la API porque Web/SuperAdmin no necesitan ejecutar jobs - los consumen
// via API. El Singleton tipado permite inyectarlo en controllers (admin manual
// trigger) y tests.
// El bucle automatico se puede apagar por config (Jobs:Enabled=false). Necesario cuando varias
// instancias apuntan a la misma BD (agentes en paralelo contra propia_dev): si todas corren los
// jobs se duplican cobros, cierres de PQRSD y alertas. Default true: prod y la API principal no
// cambian. El AddSingleton queda SIEMPRE: MonitoriaController lo inyecta para disparar un job a
// mano y los tests lo resuelven; lo que desaparece es solo el IHostedService.
builder.Services.AddSingleton<Propia.Infrastructure.Jobs.BackgroundJobScheduler>();
if (builder.Configuration.GetValue("Jobs:Enabled", true))
{
    builder.Services.AddHostedService(sp =>
        sp.GetRequiredService<Propia.Infrastructure.Jobs.BackgroundJobScheduler>());
}

// Cola de despacho del agente IA (auto-respuesta a entrantes). El Singleton lo registra
// AddInfrastructure; aqui lo arrancamos como IHostedService (el bucle que agrupa y despacha).
builder.Services.AddHostedService(sp =>
    sp.GetRequiredService<Propia.Infrastructure.InfraestructuraIa.AgentDispatchQueue>());

// ---- Forwarded Headers (proxy de Railway o cualquier reverse proxy) ----
// Necesario para que el HTTPS redirect y los esquemas de URL respeten el origen.
// S-12/S-03b: ForwardedHeaders SOLO se aplica cuando hay un proxy de confianza (por defecto fuera
// de Development). En Development/tests no se aplica: RemoteIpAddress es el peer TCP real y un
// X-Forwarded-For inyectado NO puede mover la particion del rate limiter (antes esto lo evadia).
var forwardedHeadersEnabled = builder.Configuration.GetValue<bool?>("ForwardedHeaders:Enabled") ?? !builder.Environment.IsDevelopment();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
    // Solo se honra el ULTIMO salto (el proxy del PaaS): sin esto un cliente falsifica su IP con
    // entradas a la izquierda de X-Forwarded-For. Configurable si hay mas de un proxy encadenado.
    options.ForwardLimit = builder.Configuration.GetValue<int?>("ForwardedHeaders:ForwardLimit") ?? 1;
    // Endurecimiento opcional para prod: rangos/proxies de confianza (CIDR). Si se configuran, el
    // XFF solo se honra cuando la conexion viene de ellos.
    foreach (var cidr in builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? Array.Empty<string>())
    {
        var partes = cidr.Split('/', 2);
        if (partes.Length == 2 && System.Net.IPAddress.TryParse(partes[0], out var ip) && int.TryParse(partes[1], out var prefix))
            options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(ip, prefix));
    }
    foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? Array.Empty<string>())
        if (System.Net.IPAddress.TryParse(proxy, out var ip)) options.KnownProxies.Add(ip);
});

// ---- CORS para el frontend Web (Blazor Web App) ----
// En Prod la API recibe Cors:AllowedOrigins=https://app.propia-ad.com (env var Railway).
// En Dev sin config explicita: fallback a localhost + dominio piloto.
// Nota: AllowAnyOrigin no es compatible con AllowCredentials en navegadores.
var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(o => o.AddDefaultPolicy(policy =>
{
    if (allowedOrigins.Length > 0)
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    }
    else
    {
        policy.WithOrigins(
                "https://localhost:7113", "http://localhost:5105",
                "https://app.propia.cubot.com.co")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    }
}));


// Autenticacion JWT - configurada via IOptions<JwtSettings> (resolucion lazy)
// para que coincida exactamente con lo que TokenService usa al firmar.
// Sin esto: en tests el JwtBearer lee la SigningKey en construccion del host,
// mientras TokenService la lee perezosamente despues de aplicada la config del test.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer()
    // Token de API de la Consola A&D (Bearer pak_...): solo lo usa la politica SuperAdmin.
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, Propia.Api.Authorization.SuperAdminApiTokenHandler>(
        Propia.Api.Authorization.SuperAdminApiTokenHandler.Scheme, null);

var isDevelopmentEnv = builder.Environment.IsDevelopment();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtSettings>>((bearer, jwtOpts) =>
    {
        var jwt = jwtOpts.Value;
        if (string.IsNullOrWhiteSpace(jwt.SigningKey) || jwt.SigningKey.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey ausente o muy corta (min 32 chars).");
        // S-15: fuera de Development NO se admite la clave de firma de dev (versionada). Fail-fast
        // para no arrancar prod con una clave publica que permitiria forjar JWT.
        if (!isDevelopmentEnv && jwt.SigningKey.Contains("DEV-ONLY", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Jwt:SigningKey es la clave de DEV. Configura una clave secreta por variable de entorno en este entorno.");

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

        // SignalR over WebSocket no permite headers: el token viaja en query string ?access_token=...
        bearer.Events = new Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                // Un token de API (pak_...) no es un JWT: lo resuelve el esquema SuperAdminApiToken.
                if (Propia.Api.Authorization.SuperAdminApiTokenHandler.TraeToken(ctx.Request)) { ctx.NoResult(); return Task.CompletedTask; }
                var accessToken = ctx.Request.Query["access_token"];
                var path = ctx.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                {
                    ctx.Token = accessToken;
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    // Policy "SuperAdmin": requiere claim is_super_admin=true emitido por SuperAdminAuthService.
    // Acepta el JWT de la consola o un token de API de Super Admin (Bearer pak_...).
    options.AddPolicy(AdminController.SuperAdminPolicy, policy =>
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme, Propia.Api.Authorization.SuperAdminApiTokenHandler.Scheme)
              .RequireAuthenticatedUser()
              .RequireClaim("is_super_admin", "true"));
});

// ---- Capa MCP de 2.3 Mi Copropiedad (tool-layer para agentes) ----
// Servidor MCP sobre HTTP montado en /mcp, detras del MISMO JWT + TenantMiddleware
// que el resto de la API. El agente presenta el token del usuario: hereda su tenant
// (RLS) y sus permisos (RBAC). No puede ver ni hacer mas que el usuario.
// Enums serializados como string para que el agente lea valores legibles (no numeros).
var mcpJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    // Reflection-based resolver: requerido para que el SDK pueda hacer MakeReadOnly().
    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver()
};
mcpJsonOptions.Converters.Add(new JsonStringEnumConverter());
builder.Services.AddMcpServer()
    .WithHttpTransport(o =>
    {
        // Stateless: cada POST se procesa en el scope DI del request HTTP (no en una
        // sesion persistente). CLAVE para multi-tenant: la tool resuelve ITenantContext,
        // IMiCopropiedadService y PropiaDbContext del MISMO scope donde el TenantMiddleware
        // ya seteo el tenant del JWT. Sin esto, las tools correrian en el scope de la sesion
        // (creada en initialize) y RLS bloquearia todo por falta de tenant.
        o.Stateless = true;
    })
    .WithTools<Propia.Api.Mcp.MiCopropiedadConsultaTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.MiCopropiedadCreacionTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.MiCopropiedadEdicionTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.ServiciosConsultaTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.ServiciosCreacionTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.VerificarResidenciaTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.PqrsdAgenteTools>(mcpJsonOptions)
    .WithTools<Propia.Api.Mcp.TareasAgenteTools>(mcpJsonOptions);

var app = builder.Build();

// ---- Pipeline ----

// ForwardedHeaders DEBE ir antes de cualquier middleware que use HttpContext.Request.Scheme.
// S-12/S-03b: solo si hay proxy de confianza (por defecto fuera de Development). Asi el rate
// limiter particiona por la IP real y no por un X-Forwarded-For falsificable.
if (forwardedHeadersEnabled)
    app.UseForwardedHeaders();

// S-09: X-Content-Type-Options: nosniff en TODAS las respuestas. Evita que el navegador infiera
// (sniff) un tipo distinto al declarado al servir binarios subidos por usuarios (defensa contra
// un archivo malicioso que se hace pasar por imagen). Se complementa con la validacion de magic
// bytes en las subidas.
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    await next();
});

// S-18 / D-1: cualquier excepcion NO controlada se loguea completa en el servidor, pero al cliente se le
// responde SIEMPRE JSON sin stack. Se registra en TODOS los entornos (incluido Development) y queda como
// middleware interno respecto al Developer Exception Page auto-agregado por el host: al capturar primero,
// evita que esa pagina vuelque el stack/esquema de BD. En prod el mensaje es generico; en Development se
// incluye el mensaje de la excepcion (util para depurar) pero nunca el stack.
app.UseExceptionHandler(errApp => errApp.Run(async ctx =>
{
    var ex = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    app.Logger.LogError(ex, "Excepcion no controlada en {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
    // Lo que el usuario puede arreglar se le dice: texto que no cabe, caracter raro o registro repetido.
    var pg = ex as Npgsql.PostgresException ?? ex?.InnerException as Npgsql.PostgresException;
    var claro = pg?.SqlState switch
    {
        "22001" => "Uno de los textos es demasiado largo. Ac\u00f3rtalo e intenta de nuevo.",
        "22021" => "El texto tiene un car\u00e1cter que no se puede guardar. Qu\u00edtalo e intenta de nuevo.",
        "23505" => "Ya existe un registro igual. Recarga la p\u00e1gina e intenta de nuevo.",
        _ => null
    };
    if (claro is not null)
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        await ctx.Response.WriteAsJsonAsync(new { error = claro });
        return;
    }
    ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
    ctx.Response.ContentType = "application/json";
    var msg = app.Environment.IsDevelopment() && ex is not null
        ? $"[dev] {ex.GetType().Name}: {ex.Message}"
        : "Ocurri\u00f3 un error procesando la solicitud.";
    await ctx.Response.WriteAsJsonAsync(new { error = msg });
}));

// Bootstrap del founder SuperAdmin para PRODUCCION (idempotente, desde env vars
// SuperAdmin__BootstrapEmail / SuperAdmin__BootstrapPassword). No-op si no estan configuradas.
// En Development el founder dev se crea abajo; en prod este es el unico camino de aprovisionamiento.
await SuperAdminSeeder.EnsureBootstrapFounderAsync(app.Services, app.Configuration);

// Catalogo global de listas (fuente de "fabrica" editable desde la consola A&D). Idempotente,
// corre SIEMPRE: inserta solo las semillas que falten; no pisa lo que A&D ya edito.
try { await Propia.Infrastructure.Catalogos.CatalogoListasSeeder.EnsureAsync(app.Services); }
catch (Exception ex) { app.Logger.LogWarning(ex, "CatalogoListasSeeder fallo (no bloquea el arranque)."); }

// Plantillas de los agentes del sistema (Agente Documental, Auxiliar Administrativo). Corre SIEMPRE:
// solo crea la plantilla si falta; no pisa lo que el Super Admin edito.
try { await AgenteDocumentalSeeder.EnsureAsync(app.Services); await AuxiliarAdministrativoSeeder.EnsureAsync(app.Services); await AgenteActaAsambleaSeeder.EnsureAsync(app.Services); await CorrectorTextoSeeder.EnsureAsync(app.Services); await CoordinadorCorreoSeeder.EnsureAsync(app.Services); await RadicadorPqrsdSeeder.EnsureAsync(app.Services); await ResumenCanalSeeder.EnsureAsync(app.Services); }
catch (Exception ex) { app.Logger.LogWarning(ex, "Semillas de agentes del sistema fallaron (no bloquea el arranque)."); }

// Seed dev del founder SuperAdmin (solo en Development)
if (app.Environment.IsDevelopment())
{
    await SuperAdminSeeder.EnsureDevFounderAsync(app.Services);
    await DemoSeeder.EnsureDemoDataAsync(app.Services);
    app.MapOpenApi();
    app.UseHttpsRedirection();  // Local dev usa cert self-signed en puerto HTTPS

    // Servir imagenes subidas via /uploads/* (solo Development, en Production R2 sirve directo).
    Directory.CreateDirectory(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "uploads"));
    app.UseStaticFiles();
}
else
{
    app.UseHsts();  // HSTS solo en !Development. NO usamos UseHttpsRedirection en Production:
                    // el proxy de Railway termina TLS afuera, el contenedor solo escucha HTTP.
}

// ---- Frente C observabilidad: Prometheus + Routing explicitos ----
// UseRouting va ANTES de Auth/Authorization. UseHttpMetrics se cuelga del routing
// para capturar nombre de ruta normalizada (en vez de URLs con UUIDs como series).
app.UseRouting();
app.UseHttpMetrics();

// S-03: el limitador va despues de UseRouting (necesita el endpoint) y antes de Auth.
app.UseRateLimiter();

// CORS antes de Authentication para preflight OPTIONS.
app.UseCors();

// IMPORTANTE: Authentication PRIMERO, despues Authorization, despues TenantMiddleware
// (necesita el claim ya validado), despues MapXxx.
app.UseAuthentication();
app.UseAuthorization();
// Clave temporal pendiente (claim pwd_chg): solo /connect/* hasta que el usuario la cambie.
app.UseMiddleware<Propia.Api.Middleware.ClaveTemporalMiddleware>();

// TenantMiddleware no debe correr en endpoints de health (no requieren DB ni JWT).
// UseWhen aplica el middleware solo cuando el path NO empieza por /health.
app.UseWhen(
    ctx => !ctx.Request.Path.StartsWithSegments("/health"),
    branch =>
    {
        branch.UseMiddleware<TenantMiddleware>();
        // Lee X-Contact-Phone / X-Conversation-Id (server-set por el McpGateway) para las tools MCP.
        branch.UseMiddleware<Propia.Api.Middleware.AgentCallContextMiddleware>();
    });

app.MapControllers();
app.MapHub<Propia.Api.Hubs.ChatHub>("/hubs/chat");

// Endpoint MCP en /mcp. RequireAuthorization fuerza JWT valido; el TenantMiddleware
// (ya en el pipeline) setea el tenant del claim antes de ejecutar cualquier tool.
app.MapMcp("/mcp").RequireAuthorization();

// Endpoint /metrics expone counters/histograms en formato Prometheus.
// En Railway: configurar scrape externo apuntando a /metrics (Grafana Cloud free tier OK).
// S-17: si se configura Metrics:ScrapeToken, /metrics exige ese token (header X-Metrics-Token o
// Authorization: Bearer <token>); comparacion en tiempo constante. Sin token configurado el
// endpoint queda abierto (comportamiento previo) - en produccion DEBE configurarse.
var metricsToken = app.Configuration["Metrics:ScrapeToken"];
if (!string.IsNullOrEmpty(metricsToken))
{
    var tokenBytes = Encoding.UTF8.GetBytes(metricsToken);
    app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/metrics"))
        {
            var provided = ctx.Request.Headers["X-Metrics-Token"].FirstOrDefault();
            if (string.IsNullOrEmpty(provided))
            {
                var auth = ctx.Request.Headers.Authorization.FirstOrDefault();
                if (auth is not null && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    provided = auth.Substring("Bearer ".Length);
            }
            var ok = !string.IsNullOrEmpty(provided) && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(provided), tokenBytes);
            if (!ok) { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
        }
        await next();
    });
}
app.MapMetrics("/metrics");

// ---- Health checks ----
var startedAt = DateTimeOffset.UtcNow;

// /health: liveness enriquecido con uptime + version
app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.1.0-pilot",
    uptimeSeconds = (int)(DateTimeOffset.UtcNow - startedAt).TotalSeconds,
    serverTime = DateTimeOffset.UtcNow
}));

// /health/ready: readiness con check real de DbContext via HealthChecks framework.
// Devuelve 200 con JSON detallado si OK, 503 si algun check falla.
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

// Marker para integration tests (WebApplicationFactory<Program>)
public partial class Program { }
