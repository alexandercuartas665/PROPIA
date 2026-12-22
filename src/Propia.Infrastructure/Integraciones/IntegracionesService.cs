using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Propia.Application.Cartera;
using Propia.Application.Common;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Integraciones;
using Propia.Application.Notificaciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Integraciones;

/// <summary>
/// Integraciones con otros sistemas (Paty Studio, Ola 5). Ciclo: Borrador -> Probada (prueba en seco) -> PendienteAprobacion
/// -> Activa (solo un Administrador) / Pausada. Todo cambio de la conexion vuelve a Borrador. La ejecucion de verdad esta en
/// IntegracionesService.Ejecucion.cs y los pagos por confirmar en IntegracionesService.Pagos.cs.
/// </summary>
public sealed partial class IntegracionesService : IIntegracionesService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ISecretProtector _secreto;
    private readonly ClienteIntegraciones _cliente;
    private readonly ICarteraService _cartera;
    private readonly INotificacionDispatcher _noti;
    private readonly ILogger<IntegracionesService> _log;
    private readonly IPatyAccesoService? _paty;

    public IntegracionesService(PropiaDbContext db, ITenantContext tenant, ISecretProtector secreto, ClienteIntegraciones cliente,
        ICarteraService cartera, INotificacionDispatcher noti, ILogger<IntegracionesService> log, IPatyAccesoService? paty = null)
    {
        _db = db;
        _tenant = tenant;
        _secreto = secreto;
        _cliente = cliente;
        _cartera = cartera;
        _noti = noti;
        _log = log;
        _paty = paty;
    }

    // =============================== consulta ===============================

    /// <summary>Un Administrador ve todas; los demas, solo las que crearon. Siempre con permiso sobre el modulo del caso.</summary>
    private IQueryable<Integracion> Visibles(IntegracionActor a)
    {
        var casos = a.CasosPermitidos.ToList();
        return _db.Integraciones.Where(i => casos.Contains(i.Caso) && (a.EsAdministrador || i.CreadaPorUsuarioId == a.UsuarioId));
    }

    public async Task<IReadOnlyList<IntegracionDto>> ListarAsync(IntegracionActor actor, CancellationToken ct = default)
    {
        var filas = await Visibles(actor).AsNoTracking().OrderByDescending(i => i.CreatedAt).Take(100).ToListAsync(ct);
        var dominios = await DominiosAsync(ct);
        return filas.Select(i => ADto(i, actor, dominios, Array.Empty<IntegracionEjecucionDto>())).OfType<IntegracionDto>().ToList();
    }

    public async Task<IntegracionDto?> ObtenerAsync(IntegracionActor actor, Guid id, CancellationToken ct = default)
    {
        var i = await Visibles(actor).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return null;
        var ultimas = await _db.IntegracionEjecuciones.AsNoTracking().Where(e => e.IntegracionId == id).OrderByDescending(e => e.CreatedAt).Take(15)
            .Select(e => new IntegracionEjecucionDto(e.CreatedAt, e.EsPrueba, e.Estado, e.Registros, e.Correctos, e.Detalle, e.DuracionMs, e.Intentos)).ToListAsync(ct);
        return ADto(i, actor, await DominiosAsync(ct), ultimas);
    }

    private async Task<HashSet<string>> DominiosAsync(CancellationToken ct)
        => (await _db.IntegracionDominios.AsNoTracking().Select(d => d.Dominio).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private string? Dominio(string url) => _cliente.ValidarUrl(url, out var u) is null ? u!.IdnHost.ToLowerInvariant() : null;

    private IntegracionDto? ADto(Integracion i, IntegracionActor a, HashSet<string> dominios, IReadOnlyList<IntegracionEjecucionDto> ejecuciones)
    {
        if (IntegracionesCatalogo.Caso(i.Caso) is not { } c) return null;
        var dominio = Dominio(i.Url);
        IntegracionPruebaDto? prueba = null;
        if (i.PruebaJson is not null) try { prueba = JsonSerializer.Deserialize<IntegracionPruebaDto>(i.PruebaJson, Json); } catch (JsonException) { }
        return new IntegracionDto(i.Id, i.Caso, i.Nombre, i.Sistema, c.Entrada, c.Modulo, c.Icono, c.Efecto, c.Entrada ? Frecuencia(i.FrecuenciaMinutos) : c.Disparador,
            i.Metodo, i.Url, dominio, dominio is not null && dominios.Contains(dominio), i.AuthTipo, i.AuthCabecera, !string.IsNullOrEmpty(i.SecretoCifrado), c.Auth, c.Campos,
            Mapeo(i), i.RutaDatos, i.FrecuenciaMinutos, i.Estado, i.MotivoEstado, prueba, i.UltimaEjecucionAt, i.ProximaAt, i.ConversacionId,
            a.EsAdministrador, a.EsAdministrador || i.CreadaPorUsuarioId == a.UsuarioId, ejecuciones);
    }

    private static string Frecuencia(int min) => min % 1440 == 0 ? (min == 1440 ? "Una vez al d\u00eda" : $"Cada {min / 1440} d\u00edas") : min % 60 == 0 ? (min == 60 ? "Cada hora" : $"Cada {min / 60} horas") : $"Cada {min} minutos";

    private static Dictionary<string, string> Mapeo(Integracion i)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(i.MapeoJson, Json) ?? new(); } catch (JsonException) { return new(); }
    }

    // =============================== borrador ===============================

    public async Task<IntegracionTarjetaDto> GuardarBorradorAsync(Guid usuarioId, Guid? conversacionId, IntegracionBloque b, Guid? abierto = null, CancellationToken ct = default)
    {
        var caso = IntegracionesCatalogo.Caso(b.Caso) ?? throw new InvalidOperationException("Ese tipo de integraci\u00f3n no existe.");
        var i = b.EsVersion && abierto is Guid id
            ? await _db.Integraciones.FirstOrDefaultAsync(x => x.Id == id && x.CreadaPorUsuarioId == usuarioId && x.Caso == caso.Clave
                && (x.Estado == IntegracionEstado.Borrador || x.Estado == IntegracionEstado.Probada), ct) : null;
        var antes = i is null ? null : Dominio(i.Url);
        if (i is null)
        {
            i = new Integracion { Caso = caso.Clave, CreadaPorUsuarioId = usuarioId, ConversacionId = conversacionId, Metodo = caso.Entrada ? "GET" : "POST", AuthTipo = caso.Auth[0] };
            _db.Integraciones.Add(i);
        }
        (i.Nombre, i.Sistema) = (Cortar(b.Nombre, 120), Cortar(b.Sistema, 80));
        if (b.Metodo is not null && !caso.Entrada) i.Metodo = b.Metodo.Trim().ToUpperInvariant() is "PUT" ? "PUT" : "POST";
        // Una direccion que no pasa la validacion (http, red interna, con claves) no se guarda: el usuario la escribe.
        if (_cliente.ValidarUrl(b.Url, out _) is null && b.Url!.Trim().Length <= 500) i.Url = b.Url.Trim();
        if (caso.Auth.FirstOrDefault(x => x.Equals(b.Auth, StringComparison.OrdinalIgnoreCase)) is { } auth) i.AuthTipo = auth;
        if (ClienteIntegraciones.CabeceraValida(b.Cabecera)) i.AuthCabecera = b.Cabecera;
        if (caso.Entrada && b.Ruta is not null) i.RutaDatos = Cortar(b.Ruta, 200);
        if (caso.Entrada && b.FrecuenciaMinutos is int f) i.FrecuenciaMinutos = Math.Clamp(f, IntegracionesCatalogo.MinFrecuencia, IntegracionesCatalogo.MaxFrecuencia);
        // Salida: solo viaja lo que se pidio (lo no nombrado queda vacio = no se envia). Entrada: los nombres habituales de guia.
        var actual = Mapeo(i);
        i.MapeoJson = JsonSerializer.Serialize(caso.Campos.ToDictionary(c => c.Nombre, c =>
        {
            var v = b.Mapeo.GetValueOrDefault(c.Nombre, actual.GetValueOrDefault(c.Nombre, caso.Entrada || c.Obligatorio ? c.PorDefecto : "")).Trim();
            return Cortar(v.Length == 0 && c.Obligatorio ? c.PorDefecto : v, 100);
        }), Json);
        Reiniciar(i, antes);
        await _db.SaveChangesAsync(ct);
        return new IntegracionTarjetaDto(i.Id, i.Nombre, caso.Icono, i.Estado);
    }

    /// <summary>Vuelve a Borrador. Si cambio el dominio se borra la credencial: era de otro sistema y no debe viajar a este.</summary>
    private void Reiniciar(Integracion i, string? dominioAntes)
    {
        if (dominioAntes is not null && Dominio(i.Url) != dominioAntes) i.SecretoCifrado = null;
        (i.Estado, i.ProbadaAt, i.PruebaJson, i.MotivoEstado) = (IntegracionEstado.Borrador, null, null, null);
        (i.SolicitadaAt, i.AprobadaAt, i.ActivadaAt, i.ProximaAt) = (null, null, null, null);
    }

    public async Task<IReadOnlyList<IntegracionTarjetaDto>> TarjetasAsync(Guid conversacionId, CancellationToken ct = default)
        => (await _db.Integraciones.AsNoTracking().Where(i => i.ConversacionId == conversacionId).Select(i => new { i.Id, i.Nombre, i.Caso, i.Estado }).ToListAsync(ct))
            .Select(i => new IntegracionTarjetaDto(i.Id, i.Nombre, IntegracionesCatalogo.Caso(i.Caso)?.Icono ?? "fi-rr-plug-connection", i.Estado)).ToList();

    public async Task<string?> TextoAbiertaAsync(Guid usuarioId, Guid id, CancellationToken ct = default)
        => await _db.Integraciones.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CreadaPorUsuarioId == usuarioId, ct) is { } i
            ? $"caso=\"{i.Caso}\" nombre=\"{i.Nombre}\" sistema=\"{i.Sistema}\" url=\"{i.Url}\" metodo=\"{i.Metodo}\" auth=\"{i.AuthTipo}\" ruta=\"{i.RutaDatos}\" cada=\"{i.FrecuenciaMinutos}\" mapeo={i.MapeoJson} estado={i.Estado}" : null;

    private static string Cortar(string s, int max) => s.Length <= max ? s : s[..max];

    public async Task<IntegracionDto?> GuardarAsync(IntegracionActor actor, Guid id, GuardarIntegracionRequest req, CancellationToken ct = default)
    {
        var i = await Visibles(actor).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null || IntegracionesCatalogo.Caso(i.Caso) is not { } caso) return null;
        if (req.Nombre is not null) i.Nombre = Texto(req.Nombre, 120, "el nombre");
        var (antes, dominioAntes) = (Huella(i), Dominio(i.Url));
        if (req.Sistema is not null) i.Sistema = Texto(req.Sistema, 80, "el otro sistema");
        if (req.Url is not null)
        {
            if (_cliente.ValidarUrl(req.Url, out _) is { } mal) throw new InvalidOperationException(mal);
            if (req.Url.Trim().Length > 500) throw new InvalidOperationException("La direcci\u00f3n es demasiado larga.");
            i.Url = req.Url.Trim();
        }
        if (req.Metodo is not null && !caso.Entrada) i.Metodo = req.Metodo.Trim().ToUpperInvariant() is "PUT" ? "PUT" : "POST";
        if (req.AuthTipo is not null)
            i.AuthTipo = caso.Auth.FirstOrDefault(x => x.Equals(req.AuthTipo, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("Esa forma de autenticaci\u00f3n no aplica aqu\u00ed.");
        if (req.AuthCabecera is not null)
        {
            if (req.AuthCabecera.Trim().Length > 0 && !ClienteIntegraciones.CabeceraValida(req.AuthCabecera.Trim())) throw new InvalidOperationException("El nombre de la cabecera no es v\u00e1lido (ejemplo: X-Api-Key).");
            i.AuthCabecera = req.AuthCabecera.Trim() is { Length: > 0 } h ? h : null;
        }
        var cambioSecreto = !string.IsNullOrWhiteSpace(req.Secreto);
        if (cambioSecreto)
        {
            var s = req.Secreto!.Trim();
            if (s.Length > 2000 || s.Any(char.IsControl)) throw new InvalidOperationException("La credencial no tiene un formato v\u00e1lido.");
            i.SecretoCifrado = _secreto.Protect(s);
        }
        if (i.AuthTipo == IntegracionAuth.Ninguna) i.SecretoCifrado = null;
        if (req.Mapeo is not null)
        {
            var m = Mapeo(i);
            foreach (var c in caso.Campos)
                if (req.Mapeo.TryGetValue(c.Nombre, out var v)) m[c.Nombre] = Cortar((v ?? "").Trim(), 100);
            if (caso.Campos.FirstOrDefault(c => c.Obligatorio && string.IsNullOrWhiteSpace(m.GetValueOrDefault(c.Nombre))) is { } falta)
                throw new InvalidOperationException($"Falta indicar el campo \u00ab{falta.Etiqueta}\u00bb.");
            i.MapeoJson = JsonSerializer.Serialize(m, Json);
        }
        if (req.RutaDatos is not null && caso.Entrada) i.RutaDatos = req.RutaDatos.Trim() is { Length: > 0 } r ? Cortar(r, 200) : null;
        if (req.FrecuenciaMinutos is int f && caso.Entrada) i.FrecuenciaMinutos = Math.Clamp(f, IntegracionesCatalogo.MinFrecuencia, IntegracionesCatalogo.MaxFrecuencia);

        // Lo aprobado fue OTRA conexion: cualquier cambio obliga a probar y aprobar de nuevo.
        if (cambioSecreto || Huella(i) != antes)
            Reiniciar(i, cambioSecreto ? null : dominioAntes);
        await _db.SaveChangesAsync(ct);
        return await ObtenerAsync(actor, id, ct);
    }

    private static string Huella(Integracion i) => string.Join('\n', i.Metodo, i.Url, i.AuthTipo, i.AuthCabecera, i.MapeoJson, i.RutaDatos, i.FrecuenciaMinutos, i.SecretoCifrado is null);

    private static string Texto(string v, int max, string que)
        => v.Trim() is { Length: > 0 } t ? t.Length <= max ? t : throw new InvalidOperationException($"M\u00e1ximo {max} caracteres en {que}.") : throw new InvalidOperationException($"Escribe {que}.");

    public async Task<bool> EliminarAsync(IntegracionActor actor, Guid id, CancellationToken ct = default)
    {
        var i = await Visibles(actor).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return false;
        if (i.Estado == IntegracionEstado.Activa) throw new InvalidOperationException("Est\u00e1 activa. P\u00e1usala antes de eliminarla.");
        if (await _db.PagosPorConfirmar.AnyAsync(p => p.IntegracionId == id, ct))
            throw new InvalidOperationException("Ya trajo pagos y queda como soporte de esos registros. Puedes dejarla pausada.");
        _db.Integraciones.Remove(i);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> AutorizarDominioAsync(IntegracionActor actor, string? dominio, CancellationToken ct = default)
    {
        if (!actor.EsAdministrador) return false;
        var d = (dominio ?? "").Trim().ToLowerInvariant();
        if (_cliente.ValidarUrl("https://" + d, out var u) is not null || !u!.IdnHost.Equals(d, StringComparison.OrdinalIgnoreCase) || (!d.Contains('.') && !_cliente.PermitirRedLocal))
            throw new InvalidOperationException("Ese dominio no es v\u00e1lido.");
        if (!await _db.IntegracionDominios.AnyAsync(x => x.Dominio == d, ct))
        {
            _db.IntegracionDominios.Add(new IntegracionDominio { Dominio = d, AutorizadoPorUsuarioId = actor.UsuarioId });
            await _db.SaveChangesAsync(ct);
        }
        return true;
    }

    // =============================== aprobacion ===============================

    public async Task<IntegracionDto?> SolicitarActivacionAsync(IntegracionActor actor, Guid id, CancellationToken ct = default)
    {
        var i = await Visibles(actor).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return null;
        if (i.Estado != IntegracionEstado.Probada) throw new InvalidOperationException("Pru\u00e9bala primero: solo se puede solicitar despu\u00e9s de una prueba que cuadre.");
        (i.Estado, i.SolicitadaAt, i.SolicitadaPorUsuarioId, i.MotivoEstado) = (IntegracionEstado.PendienteAprobacion, DateTimeOffset.UtcNow, actor.UsuarioId, null);
        await _db.SaveChangesAsync(ct);
        await AvisarAdministradoresAsync(i, $"Integraci\u00f3n por aprobar: {i.Nombre}", $"\u00ab{i.Nombre}\u00bb conecta PROPIA con {i.Sistema}. Ya se prob\u00f3 en seco y espera tu aprobaci\u00f3n. Rev\u00edsala en Paty > Artefactos.", ct);
        return await ObtenerAsync(actor, id, ct);
    }

    public async Task<IntegracionDto?> AprobarAsync(IntegracionActor actor, Guid id, CancellationToken ct = default)
    {
        if (!actor.EsAdministrador) throw new InvalidOperationException("Solo un Administrador puede activar una integraci\u00f3n.");
        var i = await Visibles(actor).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return null;
        if (i.Estado is not (IntegracionEstado.PendienteAprobacion or IntegracionEstado.Pausada)) throw new InvalidOperationException("No est\u00e1 pendiente de aprobaci\u00f3n.");
        if (i.ProbadaAt is null) throw new InvalidOperationException("Pru\u00e9bala primero.");
        await ExigirDominioAsync(i, ct);
        var ahora = DateTimeOffset.UtcNow;
        (i.Estado, i.AprobadaAt, i.AprobadaPorUsuarioId, i.ActivadaAt, i.FallosSeguidos, i.MotivoEstado) = (IntegracionEstado.Activa, ahora, actor.UsuarioId, ahora, 0, null);
        i.ProximaAt = IntegracionesCatalogo.Caso(i.Caso)!.Entrada ? ahora : null;
        await _db.SaveChangesAsync(ct);
        return await ObtenerAsync(actor, id, ct);
    }

    public async Task<IntegracionDto?> RechazarAsync(IntegracionActor actor, Guid id, string? motivo, CancellationToken ct = default)
    {
        if (!actor.EsAdministrador) throw new InvalidOperationException("Solo un Administrador puede rechazarla.");
        var i = await Visibles(actor).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return null;
        if (i.Estado != IntegracionEstado.PendienteAprobacion) throw new InvalidOperationException("No est\u00e1 pendiente de aprobaci\u00f3n.");
        (i.Estado, i.MotivoEstado, i.ProbadaAt) = (IntegracionEstado.Borrador, "Rechazada: " + Texto(motivo ?? "", 250, "el motivo"), null);
        await _db.SaveChangesAsync(ct);
        return await ObtenerAsync(actor, id, ct);
    }

    public async Task<IntegracionDto?> PausarAsync(IntegracionActor actor, Guid id, string? motivo, CancellationToken ct = default)
    {
        if (!actor.EsAdministrador) throw new InvalidOperationException("Solo un Administrador puede pausarla.");
        var i = await Visibles(actor).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return null;
        if (i.Estado != IntegracionEstado.Activa) throw new InvalidOperationException("No est\u00e1 activa.");
        (i.Estado, i.ProximaAt, i.MotivoEstado) = (IntegracionEstado.Pausada, null, string.IsNullOrWhiteSpace(motivo) ? null : Cortar(motivo.Trim(), 250));
        await _db.SaveChangesAsync(ct);
        return await ObtenerAsync(actor, id, ct);
    }

    private async Task ExigirDominioAsync(Integracion i, CancellationToken ct)
    {
        if (_cliente.ValidarUrl(i.Url, out var u) is { } mal) throw new InvalidOperationException(mal);
        var d = u!.IdnHost.ToLowerInvariant();
        if (!(await DominiosAsync(ct)).Contains(d)) throw new InvalidOperationException($"El dominio {d} no est\u00e1 autorizado. Un Administrador debe autorizarlo primero.");
    }

    /// <summary>Aviso en la app a quienes tienen el rol Administrador en la copropiedad. Un fallo aqui no detiene nada.</summary>
    private async Task AvisarAdministradoresAsync(Integracion i, string asunto, string cuerpo, CancellationToken ct)
    {
        try
        {
            var personas = await _db.UsuariosTenant.AsNoTracking().Where(v => v.Estado == EstadoUsuarioTenant.Activo && (v.Rol == "Administrador"
                    || _db.UsuarioTenantRoles.Any(r => r.UsuarioTenantId == v.Id && _db.RolesCopropiedad.Any(x => x.Id == r.RolId && x.Nombre == "Administrador"))))
                .Select(v => v.PersonaId).Distinct().ToListAsync(ct);
            foreach (var p in personas) await _noti.EnviarEventoUsuarioAsync(p, asunto, cuerpo, "ia", i.Id, _tenant.CurrentTenantId, PrioridadNotificacion.Normal, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Integraciones: no se pudo avisar a los administradores ({Id}).", i.Id); }
    }
}
