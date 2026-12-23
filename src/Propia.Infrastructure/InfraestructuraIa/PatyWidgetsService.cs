using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Domain.Entities;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.InfraestructuraIa;

/// <summary>
/// Widgets de datos de Paty (Ola 4). Se guarda la CONSULTA (tool + parametros + vista), nunca los datos: al pintar se
/// llama la tool con el token de quien mira, asi que manda su rol en la copropiedad activa. Cache de 5 minutos por usuario.
/// </summary>
public sealed class PatyWidgetsService : IPatyWidgetsService
{
    private static readonly TimeSpan Cache = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IMcpGateway _mcp;
    private readonly IMemoryCache _cache;

    public PatyWidgetsService(PropiaDbContext db, ITenantContext tenant, IMcpGateway mcp, IMemoryCache cache)
    {
        _db = db;
        _tenant = tenant;
        _mcp = mcp;
        _cache = cache;
    }

    private IQueryable<PatyWidget> Mios(Guid usuarioId) => _db.PatyWidgets.Where(w => w.UsuarioId == usuarioId);

    public async Task<bool> EliminarAsync(Guid usuarioId, Guid id, CancellationToken ct = default)
        => await Mios(usuarioId).Where(w => w.Id == id).ExecuteDeleteAsync(ct) > 0;

    public async Task<IReadOnlyList<PatyWidgetDto>> ListarAsync(Guid usuarioId, bool soloFijados, CancellationToken ct = default)
    {
        // Los fijados viven por si mismos; los demas, mientras exista la conversacion donde se crearon.
        var filas = await Mios(usuarioId).AsNoTracking()
            .Where(w => w.Fijado || (!soloFijados && w.Conversacion != null && w.Conversacion.EliminadaAt == null))
            .OrderByDescending(w => w.CreatedAt).Take(200).ToListAsync(ct);
        return (soloFijados ? filas.OrderBy(w => w.Orden).ThenBy(w => w.CreatedAt).AsEnumerable() : filas).Select(ADto).OfType<PatyWidgetDto>().ToList();
    }

    public async Task<PatyWidgetDto?> ObtenerAsync(Guid usuarioId, Guid id, CancellationToken ct = default)
        => await Mios(usuarioId).AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) is { } w ? ADto(w) : null;

    public async Task<PatyWidgetDto?> ActualizarAsync(Guid usuarioId, Guid id, ActualizarPatyWidgetRequest req, CancellationToken ct = default)
    {
        var w = await Mios(usuarioId).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (w is null || ADto(w) is not { } actual) return null;
        if (req.Vista is not null)
        {
            var vista = actual.Vistas.FirstOrDefault(v => v.Equals(req.Vista, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Este widget no se puede ver de esa forma.");
            if (vista != actual.Config.Vista) AgregarVersion(w, w.Titulo, "Como " + Nombre(vista), actual.Config with { Vista = vista });
        }
        if (req.Fijado is bool f && f != w.Fijado)
        {
            if (f && await Mios(usuarioId).CountAsync(x => x.Fijado, ct) >= PatyWidgets.MaxFijados)
                throw new InvalidOperationException($"Ya tienes {PatyWidgets.MaxFijados} widgets en el Inicio. Quita alguno para fijar otro.");
            w.Fijado = f;
            if (f) w.Orden = (await Mios(usuarioId).Where(x => x.Fijado).MaxAsync(x => (int?)x.Orden, ct) ?? 0) + 1;
        }
        if (req.Orden is int o) w.Orden = o;
        await _db.SaveChangesAsync(ct);
        return ADto(w);
    }

    public async Task<PatyWidgetDatosDto?> DatosAsync(Guid usuarioId, Guid id, int? version, string bearerToken, bool refrescar, CancellationToken ct = default)
    {
        if (await ObtenerAsync(usuarioId, id, ct) is not { } w) return null;
        var cfg = version is int n ? w.Versiones.FirstOrDefault(v => v.N == n)?.Config : w.Config;
        // Se revalida contra el catalogo aunque venga de la BD: nunca se llama otra tool que no sea un indicador.
        if (cfg is null || PatyWidgets.Validar(cfg.Tool, cfg.Vista, cfg.Parametros) is not { } ok) return Falla("Este widget ya no est\u00e1 disponible.");
        // La clave lleva el token (quien mira y con que rol activo): cambiar de rol no muestra lo que vio el anterior.
        var clave = $"paty-widget:{_tenant.CurrentTenantId}:{usuarioId}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(bearerToken)))[..16]}:{ok.Tool}:{string.Join(',', ok.Parametros.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"))}";
        if (!refrescar && _cache.TryGetValue(clave, out PatyWidgetDatosDto? guardado) && guardado is not null) return guardado;
        PatyWidgetDatosDto r;
        try
        {
            var texto = await _mcp.CallToolAsync(PatyWidgets.Conexion, ok.Tool, ok.Parametros.ToDictionary(p => p.Key, p => (object?)p.Value), bearerToken, ct: ct);
            var datos = JsonSerializer.Deserialize<IndicadorResultado>(texto, Json);
            r = datos is null ? Falla("No se pudieron leer los datos.") : datos.Exito ? new PatyWidgetDatosDto(true, null, datos, DateTimeOffset.UtcNow) : Falla(datos.Mensaje);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return Falla("No se pudieron consultar los datos. Intenta de nuevo."); }
        if (r.Ok) _cache.Set(clave, r, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Cache, Size = 1 });
        return r;
    }

    private static PatyWidgetDatosDto Falla(string error) => new(false, error, null, DateTimeOffset.UtcNow);

    // =============================== versiones ===============================

    public static string Nombre(string vista) => vista switch { PatyWidgetVista.Tabla => "tabla", PatyWidgetVista.Cifra => "cifra", _ => "barras" };

    /// <summary>La version nueva pasa a ser la actual (se guardan las ultimas MaxVersiones).</summary>
    public static int AgregarVersion(PatyWidget w, string titulo, string nota, PatyWidgetConfig cfg)
    {
        var l = Versiones(w).ToList();
        var n = l.Count == 0 ? 1 : l[^1].N + 1;
        l.Add(new PatyWidgetVersionDto(n, titulo, nota, cfg));
        w.VersionesJson = JsonSerializer.Serialize(l.TakeLast(PatyWidgets.MaxVersiones), Json);
        (w.Titulo, w.Tool, w.Vista, w.Version) = (titulo, cfg.Tool, cfg.Vista, n);
        w.ParametrosJson = JsonSerializer.Serialize(cfg.Parametros, Json);
        return n;
    }

    public static IReadOnlyList<PatyWidgetVersionDto> Versiones(PatyWidget w)
    {
        if (string.IsNullOrEmpty(w.VersionesJson)) return Array.Empty<PatyWidgetVersionDto>();
        try { return JsonSerializer.Deserialize<List<PatyWidgetVersionDto>>(w.VersionesJson, Json) ?? new(); } catch (JsonException) { return Array.Empty<PatyWidgetVersionDto>(); }
    }

    private static PatyWidgetDto? ADto(PatyWidget w)
    {
        var v = Versiones(w);
        if (v.Count == 0 || PatyWidgets.Indicador(w.Tool) is not { } i) return null;
        return new PatyWidgetDto(w.Id, w.ConversacionId, w.Titulo, i.Icono, w.Fijado, w.Orden, w.Version, v[^1].Config, i.Vistas, v);
    }
}
