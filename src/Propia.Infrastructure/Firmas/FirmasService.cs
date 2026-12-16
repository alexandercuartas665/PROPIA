using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Application.Firmas;
using Propia.Application.Notificaciones;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;

namespace Propia.Infrastructure.Firmas;

/// <summary>Sobres de firma electronica (modulo Firmas, 2026-12-16). Ver IFirmasService.</summary>
public partial class FirmasService : IFirmasService
{
    private const int MinutosCodigo = 10, IntentosCodigo = 5, MaxFirmantes = 20;
    private const long MaxBytesPdf = 20L * 1024 * 1024;

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IBlobStorage _storage;
    private readonly IEmailSender _email;
    private readonly INotificacionDispatcher _notificaciones;
    private readonly IHttpContextAccessor _http;
    private readonly IHostEnvironment _env;
    private readonly ILogger<FirmasService> _log;
    private readonly ITimeLimitedDataProtector _enlaces;
    private readonly IConfiguration? _config;

    public FirmasService(PropiaDbContext db, ITenantContext tenant, IBlobStorage storage, IEmailSender email,
        INotificacionDispatcher notificaciones, IHttpContextAccessor http, IHostEnvironment env, ILogger<FirmasService> log,
        IDataProtectionProvider proteccion, IConfiguration? config = null,
        IFoldersService? folders = null, IContratoExpedienteDocumentos? expContrato = null, IServiceProvider? servicios = null)
    {
        _db = db; _tenant = tenant; _storage = storage; _email = email; _notificaciones = notificaciones;
        _http = http; _env = env; _log = log; _config = config;
        _folders = folders; _expContrato = expContrato; _servicios = servicios;
        _enlaces = proteccion.CreateProtector("Propia.Firmas.EnlaceFirmante.v1").ToTimeLimitedDataProtector();
    }

    private Guid TenantId => _tenant.CurrentTenantId ?? throw new InvalidOperationException("Copropiedad no seleccionada.");
    private string? Ip() => _http.HttpContext?.Items[FirmasContexto.ItemIp] as string
        ?? _http.HttpContext?.Connection.RemoteIpAddress?.ToString();
    private string? UserAgent()
    {
        var ua = _http.HttpContext?.Items[FirmasContexto.ItemAgente] as string ?? _http.HttpContext?.Request.Headers["User-Agent"].ToString();
        return string.IsNullOrWhiteSpace(ua) ? null : ua.Length > 400 ? ua[..400] : ua;
    }

    // ===================== Reglas puras (portadas de mod-firmas-data.js) =====================

    /// <summary>Turno de un firmante: en paralelo siempre; en secuencial, cuando los de orden menor ya firmaron.</summary>
    public static (bool Toca, string? EsperaA) Turno(SolicitudFirma s, FirmanteSolicitud f)
    {
        if (s.Estado is not (EstadoSolicitudFirma.Pendiente or EstadoSolicitudFirma.EnProceso)) return (false, null);
        if (f.Estado is EstadoFirmante.Firmado or EstadoFirmante.Rechazado) return (false, null);
        if (s.Modalidad == ModalidadFirma.Paralelo) return (true, null);
        var antes = s.Firmantes.Where(x => x.Orden < f.Orden && x.Estado != EstadoFirmante.Firmado).OrderBy(x => x.Orden).FirstOrDefault();
        return antes is null ? (true, null) : (false, antes.Nombre);
    }

    /// <summary>Recalcula el estado desde los firmantes (no toca Borrador, Cancelada ni Vencida).</summary>
    public static void Recalcular(SolicitudFirma s)
    {
        if (s.Estado is EstadoSolicitudFirma.Borrador or EstadoSolicitudFirma.Cancelada or EstadoSolicitudFirma.Vencida) return;
        if (s.Firmantes.Any(f => f.Estado == EstadoFirmante.Rechazado)) s.Estado = EstadoSolicitudFirma.Rechazada;
        else if (s.Firmantes.Count > 0 && s.Firmantes.All(f => f.Estado == EstadoFirmante.Firmado)) s.Estado = EstadoSolicitudFirma.Firmada;
        else if (s.Firmantes.Any(f => f.Estado == EstadoFirmante.Firmado)) s.Estado = EstadoSolicitudFirma.EnProceso;
        else s.Estado = EstadoSolicitudFirma.Pendiente;
    }

    private static MetodoFirma MetodoMasFuerte(IEnumerable<FirmanteSolicitud> fs)
        => fs.Select(f => f.Metodo).DefaultIfEmpty(MetodoFirma.Simple).Max();

    private static bool Activa(SolicitudFirma s) => s.Estado is EstadoSolicitudFirma.Pendiente or EstadoSolicitudFirma.EnProceso;

    private long _sec;
    private void Evento(SolicitudFirma s, TipoEventoFirma tipo, string quien, string detalle, string? ip = null)
    {
        var e = new EventoFirma
        {
            TenantId = s.TenantId,
            SolicitudId = s.Id,
            Tipo = tipo,
            Quien = Corto(quien, 200),
            Detalle = Corto(detalle, 1000),
            Ip = ip,
            Secuencia = DateTimeOffset.UtcNow.UtcTicks + (++_sec),
        };
        _db.EventosFirma.Add(e);
        if (!s.Eventos.Contains(e)) s.Eventos.Add(e); // EF ya lo engancha si el sobre esta rastreado
    }

    private static string Corto(string? t, int max) { t = (t ?? "").Trim(); return t.Length > max ? t[..max] : t; }

    // ===================== Consultas =====================

    private IQueryable<SolicitudFirma> Visibles(Guid personaId, bool verTodo)
        => _db.SolicitudesFirma.Where(s => verTodo
            || s.CreadoPorPersonaId == personaId
            || (s.EnviadoAt != null && s.Firmantes.Any(f => f.PersonaId == personaId)));

    public async Task<IReadOnlyList<FirmaResumenDto>> ListarAsync(Guid personaId, bool verTodo, CancellationToken ct)
    {
        var lista = await Visibles(personaId, verTodo).Include(s => s.Firmantes)
            .OrderByDescending(s => s.CreatedAt).ToListAsync(ct);
        if (await VencerAsync(lista, ct)) await _db.SaveChangesAsync(ct);
        return lista.Select(s => Resumen(s, personaId)).ToList();
    }

    public async Task<int> CuentaPorFirmarAsync(Guid personaId, CancellationToken ct)
    {
        var lista = await _db.SolicitudesFirma.Include(s => s.Firmantes)
            .Where(s => s.EnviadoAt != null
                && (s.Estado == EstadoSolicitudFirma.Pendiente || s.Estado == EstadoSolicitudFirma.EnProceso)
                && s.Firmantes.Any(f => f.PersonaId == personaId))
            .ToListAsync(ct);
        if (await VencerAsync(lista, ct)) await _db.SaveChangesAsync(ct);
        return lista.Count(s => s.Firmantes.Any(f => f.PersonaId == personaId && Turno(s, f).Toca));
    }

    public async Task<FirmaDetalleDto?> DetalleAsync(Guid id, Guid personaId, bool verTodo, bool gestionar, CancellationToken ct)
    {
        var s = await CargarAsync(Visibles(personaId, verTodo), id, ct);
        if (s is null) return null;
        if (await VencerAsync(new[] { s }, ct)) await _db.SaveChangesAsync(ct);
        return Detalle(s, personaId, gestionar);
    }

    private async Task<SolicitudFirma?> CargarAsync(IQueryable<SolicitudFirma> q, Guid id, CancellationToken ct)
    {
        var s = await q.Include(x => x.Firmantes).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return null;
        s.Eventos = await _db.EventosFirma.Where(e => e.SolicitudId == id).OrderBy(e => e.Secuencia).ToListAsync(ct);
        s.Firmantes = s.Firmantes.OrderBy(f => f.Orden).ToList();
        return s;
    }

    public async Task<DocumentoFirmaDto?> DocumentoAsync(Guid id, bool firmado, Guid personaId, bool verTodo, CancellationToken ct)
    {
        var s = await Visibles(personaId, verTodo).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return null;
        var key = firmado ? s.FirmadoKey : s.DocumentoKey;
        if (string.IsNullOrEmpty(key)) return null;
        var bytes = await _storage.DownloadAsync(key, ct);
        if (bytes is null) return null;
        var nombre = firmado ? $"{s.Codigo} {s.Titulo} (firmado).pdf" : s.DocumentoNombre;
        return new DocumentoFirmaDto(nombre, "data:application/pdf;base64," + Convert.ToBase64String(bytes));
    }

    /// <summary>Vence los sobres activos cuya fecha limite ya paso (evento Vencido). Devuelve si cambio algo.</summary>
    private Task<bool> VencerAsync(IEnumerable<SolicitudFirma> lista, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var cambio = false;
        foreach (var s in lista.Where(s => Activa(s) && s.VenceAt is { } v && v < ahora))
        {
            s.Estado = EstadoSolicitudFirma.Vencida;
            s.UpdatedAt = ahora;
            Evento(s, TipoEventoFirma.Vencido, "Sistema", "La solicitud venci\u00f3 sin todas las firmas.");
            cambio = true;
        }
        return Task.FromResult(cambio);
    }

    private static FirmaResumenDto Resumen(SolicitudFirma s, Guid personaId)
    {
        var fs = s.Firmantes.OrderBy(f => f.Orden).ToList();
        var yo = fs.FirstOrDefault(f => f.PersonaId == personaId && f.Estado is not (EstadoFirmante.Firmado or EstadoFirmante.Rechazado))
              ?? fs.FirstOrDefault(f => f.PersonaId == personaId);
        var turno = yo is null ? (false, (string?)null) : Turno(s, yo);
        return new FirmaResumenDto(
            s.Id, s.Codigo, s.Titulo, s.TipoDocumento, s.Estado, s.Modalidad, s.Metodo,
            fs.Count(f => f.Estado == EstadoFirmante.Firmado), fs.Count,
            s.CreadoPorNombre, s.CreatedAt, s.EnviadoAt, s.VenceAt,
            s.RelacionadoModulo, s.RelacionadoId, s.RelacionadoEtiqueta,
            string.Join(", ", fs.Select(f => f.Nombre)),
            yo is not null, yo?.Estado, turno.Item1, turno.Item2, s.CreadoPorPersonaId == personaId);
    }

    private static FirmaDetalleDto Detalle(SolicitudFirma s, Guid personaId, bool gestionar)
    {
        var fs = s.Firmantes.OrderBy(f => f.Orden).Select(f =>
        {
            var t = Turno(s, f);
            return new FirmanteDto(f.Id, f.Orden, f.Nombre, f.Email, f.Externo, f.PersonaId == personaId, f.Rol, f.Metodo,
                f.Estado, f.VistoAt, f.FirmadoAt, f.Ip, f.Motivo, f.FirmaModo, t.Toca, t.EsperaA);
        }).ToList();
        var ev = s.Eventos.OrderBy(e => e.Secuencia).Select(e => new EventoFirmaDto(e.Tipo, e.Quien, e.Detalle, e.CreatedAt, e.Ip)).ToList();
        return new FirmaDetalleDto(Resumen(s, personaId), s.Mensaje, s.DocumentoNombre, s.DocumentoBytes, s.DocumentoHash,
            s.FirmadoHash, s.SelladoAt, s.CanceladoAt, s.MotivoCancelacion, fs, ev,
            gestionar || s.CreadoPorPersonaId == personaId);
    }

    // ===================== Crear y gestionar (lado solicitante) =====================

    public async Task<FirmaDetalleDto> CrearAsync(CrearSolicitudFirmaRequest req, Guid personaId, CancellationToken ct)
    {
        var titulo = Corto(req.Titulo, 200);
        if (titulo.Length == 0) throw new InvalidOperationException("Escribe el t\u00edtulo del documento.");
        var tipo = Corto(req.TipoDocumento, 80);
        if (tipo.Length == 0) tipo = "Otro";
        var cfg = await ConfigEntidadAsync(ct);
        ValidarMetodo(req.Metodo, cfg);
        var firmantesReq = req.Firmantes ?? Array.Empty<NuevoFirmanteRequest>();
        if (firmantesReq.Count == 0) throw new InvalidOperationException("Agrega al menos un firmante.");
        if (firmantesReq.Count > MaxFirmantes) throw new InvalidOperationException($"M\u00e1ximo {MaxFirmantes} firmantes por solicitud.");

        // Ola 3: desde un documento de Documentos/Expedientes (el controlador ya valido el acceso a ese documento).
        byte[] pdf;
        var nombreDoc = req.DocumentoNombre;
        Guid? docOrigen = null;
        if (req.DocumentoArchivoId is Guid docId && string.IsNullOrWhiteSpace(req.DocumentoBase64))
        {
            if (_folders is null) throw new InvalidOperationException("No se pudo leer el documento.");
            var d = await _folders.DescargarDocumentoAsync(docId, ct) ?? throw new InvalidOperationException("No se encontr\u00f3 el documento.");
            pdf = LeerPdf(d.ContenidoBase64);
            if (string.IsNullOrWhiteSpace(nombreDoc)) nombreDoc = d.NombreArchivo;
            docOrigen = docId;
        }
        else pdf = LeerPdf(req.DocumentoBase64);
        var nombreArchivo = Corto(string.IsNullOrWhiteSpace(nombreDoc) ? titulo + ".pdf" : Path.GetFileName(nombreDoc), 260);
        var autor = await _db.Personas.AsNoTracking().Where(p => p.Id == personaId)
            .Select(p => (p.Nombres + " " + p.Apellidos).Trim()).FirstOrDefaultAsync(ct) ?? "";

        var tid = TenantId;
        var s = new SolicitudFirma
        {
            TenantId = tid,
            Codigo = await SiguienteCodigoAsync(ct),
            Titulo = titulo,
            TipoDocumento = tipo,
            Modalidad = req.Modalidad,
            Estado = EstadoSolicitudFirma.Borrador,
            CreadoPorPersonaId = personaId,
            CreadoPorNombre = string.IsNullOrWhiteSpace(autor) ? "Usuario" : autor,
            Mensaje = string.IsNullOrWhiteSpace(req.Mensaje) ? null : Corto(req.Mensaje, 2000),
            DocumentoNombre = nombreArchivo,
            DocumentoBytes = pdf.LongLength,
            DocumentoHash = Convert.ToHexString(SHA256.HashData(pdf)).ToLowerInvariant(),
            RelacionadoModulo = string.IsNullOrWhiteSpace(req.RelacionadoModulo) ? null : Corto(req.RelacionadoModulo, 30).ToLowerInvariant(),
            RelacionadoId = req.RelacionadoId,
            RelacionadoEtiqueta = string.IsNullOrWhiteSpace(req.RelacionadoEtiqueta) ? null : Corto(req.RelacionadoEtiqueta, 200),
            DocumentoArchivoId = docOrigen,
        };
        var dias = Math.Clamp(req.VenceDias ?? cfg.DiasVencimiento, 1, 90);
        s.VenceAt = FinDelDia(DateTimeOffset.UtcNow.AddDays(dias));

        var orden = 0;
        foreach (var fr in firmantesReq)
        {
            var f = await ConstruirFirmanteAsync(s, fr, req.Metodo, ++orden, ct);
            s.Firmantes.Add(f);
        }
        s.Metodo = MetodoMasFuerte(s.Firmantes);

        s.DocumentoKey = $"tenants/{tid:N}/firmas/{s.Id:N}/original.pdf";
        using (var ms = new MemoryStream(pdf)) await _storage.UploadAsync(s.DocumentoKey, ms, "application/pdf", ct);

        _db.SolicitudesFirma.Add(s);
        foreach (var f in s.Firmantes) _db.FirmantesSolicitud.Add(f);
        Evento(s, TipoEventoFirma.Creado, s.CreadoPorNombre, "Se cre\u00f3 la solicitud de firma.", Ip());
        var avisar = new List<FirmanteSolicitud>();
        if (req.Enviar) avisar = Enviar(s);
        await _db.SaveChangesAsync(ct);
        await AvisarTurnoAsync(s, avisar, ct);
        return Detalle(s, personaId, true);
    }

    /// <summary>Pasa un borrador a Pendiente: fija Enviado, corre el vencimiento y devuelve a quienes les toca.</summary>
    private List<FirmanteSolicitud> Enviar(SolicitudFirma s)
    {
        var ahora = DateTimeOffset.UtcNow;
        var plazo = (s.VenceAt ?? ahora.AddDays(15)) - (s.CreatedAt == default ? ahora : s.CreatedAt);
        if (plazo < TimeSpan.FromDays(1)) plazo = TimeSpan.FromDays(1);
        s.EnviadoAt = ahora;
        s.VenceAt = FinDelDia(ahora + plazo);
        s.Estado = EstadoSolicitudFirma.Pendiente;
        Recalcular(s);
        Evento(s, TipoEventoFirma.Enviado, s.CreadoPorNombre,
            $"Enviado a {s.Firmantes.Count} firmante(s), orden {(s.Modalidad == ModalidadFirma.Secuencial ? "secuencial" : "paralelo")}.", Ip());
        return s.Firmantes.Where(f => Turno(s, f).Toca).ToList();
    }

    /// <summary>Fin del dia en Colombia (UTC-5) de la fecha dada.</summary>
    private static DateTimeOffset FinDelDia(DateTimeOffset t)
    {
        var co = t.ToOffset(TimeSpan.FromHours(-5));
        return new DateTimeOffset(co.Year, co.Month, co.Day, 23, 59, 59, TimeSpan.FromHours(-5)).ToUniversalTime();
    }

    private async Task<FirmanteSolicitud> ConstruirFirmanteAsync(SolicitudFirma s, NuevoFirmanteRequest fr, MetodoFirma metodoSobre, int orden, CancellationToken ct)
    {
        var metodo = fr.Metodo ?? metodoSobre;
        if (metodo == MetodoFirma.Certificada) throw new InvalidOperationException("La firma certificada estar\u00e1 disponible pr\u00f3ximamente.");
        var rol = Corto(fr.Rol, 80);
        if (rol.Length == 0) rol = "Firmante";
        if (fr.PersonaId is not Guid pid) return ConstruirExterno(s, fr, metodo, rol, orden);
        if (s.Firmantes.Any(x => x.PersonaId == pid))
            throw new InvalidOperationException("Una persona est\u00e1 dos veces en la lista de firmantes.");
        // personas es global: el firmante interno debe ser usuario activo de ESTA copropiedad.
        var u = await _db.UsuariosTenant.AsNoTracking()
            .Where(x => x.PersonaId == pid && x.Estado == EstadoUsuarioTenant.Activo)
            .Select(x => new { x.PersonaId, Nombre = x.Persona != null ? (x.Persona.Nombres + " " + x.Persona.Apellidos).Trim() : "", Email = x.Persona != null ? x.Persona.Email : null })
            .FirstOrDefaultAsync(ct) ?? throw new InvalidOperationException("Un firmante no es usuario activo de la copropiedad.");
        if (metodo == MetodoFirma.Otp && string.IsNullOrWhiteSpace(u.Email))
            throw new InvalidOperationException($"{u.Nombre} no tiene correo para recibir el c\u00f3digo: usa firma simple o registra su correo.");
        return new FirmanteSolicitud
        {
            TenantId = s.TenantId,
            SolicitudId = s.Id,
            Orden = orden,
            PersonaId = pid,
            Nombre = string.IsNullOrWhiteSpace(u.Nombre) ? "Firmante" : u.Nombre,
            Email = u.Email,
            Externo = false,
            Rol = rol,
            Metodo = metodo,
            Estado = EstadoFirmante.Pendiente,
        };
    }

    /// <summary>Firmante externo (Ola 2): nombre + correo, sin usuario. Firma por el enlace publico que le llega al correo;
    /// TokenHash guarda el "sello" del enlace (cambiarlo invalida los enlaces emitidos).</summary>
    private static FirmanteSolicitud ConstruirExterno(SolicitudFirma s, NuevoFirmanteRequest fr, MetodoFirma metodo, string rol, int orden)
    {
        var nombre = Corto(fr.Nombre, 160);
        var email = Corto(fr.Email, 200).ToLowerInvariant();
        if (nombre.Length == 0) throw new InvalidOperationException("Escribe el nombre del firmante externo.");
        if (!EmailValido(email)) throw new InvalidOperationException($"El correo de {nombre} no es v\u00e1lido: el enlace de firma le llega por correo.");
        if (s.Firmantes.Any(x => x.Externo && string.Equals(x.Email, email, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Un correo est\u00e1 dos veces en la lista de firmantes.");
        return new FirmanteSolicitud
        {
            TenantId = s.TenantId,
            SolicitudId = s.Id,
            Orden = orden,
            PersonaId = null,
            Nombre = nombre,
            Email = email,
            Externo = true,
            Rol = rol,
            Metodo = metodo,
            Estado = EstadoFirmante.Pendiente,
            TokenHash = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
        };
    }

    private static bool EmailValido(string e)
    {
        if (e.Length < 5 || e.Contains(' ')) return false;
        var at = e.IndexOf('@');
        return at > 0 && at == e.LastIndexOf('@') && e.IndexOf('.', at) > at + 1 && !e.EndsWith('.');
    }

    private static void ValidarMetodo(MetodoFirma m, FirmaConfiguracion cfg)
    {
        if (m == MetodoFirma.Certificada) throw new InvalidOperationException("La firma certificada estar\u00e1 disponible pr\u00f3ximamente.");
        if (m == MetodoFirma.Simple && !cfg.PermiteSimple) throw new InvalidOperationException("La copropiedad no permite la firma simple (Configuraci\u00f3n de firmas).");
        if (m == MetodoFirma.Otp && !cfg.PermiteOtp) throw new InvalidOperationException("La copropiedad no permite la firma con c\u00f3digo (Configuraci\u00f3n de firmas).");
    }

    private static byte[] LeerPdf(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) throw new InvalidOperationException("Adjunta el documento PDF a firmar.");
        var coma = base64.IndexOf(',');
        if (base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && coma > 0) base64 = base64[(coma + 1)..];
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64.Trim()); }
        catch (FormatException) { throw new InvalidOperationException("El archivo no se pudo leer."); }
        if (bytes.Length == 0) throw new InvalidOperationException("El archivo est\u00e1 vac\u00edo.");
        if (bytes.LongLength > MaxBytesPdf) throw new InvalidOperationException("El PDF supera los 20 MB.");
        if (bytes.Length < 5 || Encoding.ASCII.GetString(bytes, 0, 5) != "%PDF-") throw new InvalidOperationException("El documento debe ser un PDF.");
        return bytes;
    }

    private async Task<string> SiguienteCodigoAsync(CancellationToken ct)
    {
        var prefijo = $"FIR-{DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5)).Year}-";
        var codigos = await _db.SolicitudesFirma.Where(s => s.Codigo.StartsWith(prefijo)).Select(s => s.Codigo).ToListAsync(ct);
        var n = codigos.Select(c => int.TryParse(c[prefijo.Length..], out var k) ? k : 0).DefaultIfEmpty(0).Max() + 1;
        return $"{prefijo}{n:0000}";
    }

    private async Task<SolicitudFirma> GestionableAsync(Guid id, Guid personaId, bool gestionar, CancellationToken ct)
    {
        var s = await CargarAsync(_db.SolicitudesFirma, id, ct) ?? throw new KeyNotFoundException();
        if (!gestionar && s.CreadoPorPersonaId != personaId)
            throw new UnauthorizedAccessException("Solo quien cre\u00f3 la solicitud o quien tenga el permiso de Firmas puede gestionarla.");
        await VencerAsync(new[] { s }, ct);
        return s;
    }

    private async Task<string> NombreAsync(Guid personaId, CancellationToken ct)
        => await _db.Personas.AsNoTracking().Where(p => p.Id == personaId)
               .Select(p => (p.Nombres + " " + p.Apellidos).Trim()).FirstOrDefaultAsync(ct) ?? "Usuario";

    public async Task<bool> EnviarAsync(Guid id, Guid personaId, bool gestionar, CancellationToken ct)
    {
        SolicitudFirma s;
        try { s = await GestionableAsync(id, personaId, gestionar, ct); } catch (KeyNotFoundException) { return false; }
        if (s.Estado != EstadoSolicitudFirma.Borrador) throw new InvalidOperationException("Solo se env\u00eda una solicitud en borrador.");
        var avisar = Enviar(s);
        await _db.SaveChangesAsync(ct);
        await AvisarTurnoAsync(s, avisar, ct);
        return true;
    }

    public async Task<bool> CancelarAsync(Guid id, string? motivo, Guid personaId, bool gestionar, CancellationToken ct)
    {
        SolicitudFirma s;
        try { s = await GestionableAsync(id, personaId, gestionar, ct); } catch (KeyNotFoundException) { return false; }
        if (s.Estado is not (EstadoSolicitudFirma.Borrador or EstadoSolicitudFirma.Pendiente or EstadoSolicitudFirma.EnProceso))
            throw new InvalidOperationException("Esta solicitud ya est\u00e1 cerrada: no se puede cancelar.");
        var quien = await NombreAsync(personaId, ct);
        s.Estado = EstadoSolicitudFirma.Cancelada;
        s.CanceladoAt = DateTimeOffset.UtcNow;
        s.MotivoCancelacion = string.IsNullOrWhiteSpace(motivo) ? null : Corto(motivo, 500);
        s.UpdatedAt = s.CanceladoAt;
        Evento(s, TipoEventoFirma.Cancelado, quien, "Cancel\u00f3 la solicitud" + (s.MotivoCancelacion is null ? "." : ": " + s.MotivoCancelacion), Ip());
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> EliminarAsync(Guid id, Guid personaId, bool gestionar, CancellationToken ct)
    {
        SolicitudFirma s;
        try { s = await GestionableAsync(id, personaId, gestionar, ct); } catch (KeyNotFoundException) { return false; }
        if (s.Estado is not (EstadoSolicitudFirma.Borrador or EstadoSolicitudFirma.Cancelada or EstadoSolicitudFirma.Rechazada))
            throw new InvalidOperationException("Solo se eliminan solicitudes en borrador, canceladas o rechazadas; las dem\u00e1s se conservan por trazabilidad.");
        var keys = new List<string> { s.DocumentoKey };
        keys.AddRange(s.Firmantes.Where(f => f.FirmaKey != null).Select(f => f.FirmaKey!));
        _db.SolicitudesFirma.Remove(s);
        await _db.SaveChangesAsync(ct);
        foreach (var k in keys)
        {
            try { await _storage.DeleteAsync(k, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Firmas: no se pudo borrar {Key}", k); }
        }
        return true;
    }

    public async Task<int> RecordarAsync(Guid id, Guid personaId, bool gestionar, CancellationToken ct)
    {
        SolicitudFirma s;
        try { s = await GestionableAsync(id, personaId, gestionar, ct); } catch (KeyNotFoundException) { return 0; }
        if (!Activa(s)) throw new InvalidOperationException("La solicitud no est\u00e1 esperando firmas.");
        var pendientes = s.Firmantes.Where(f => Turno(s, f).Toca).ToList();
        if (pendientes.Count == 0) return 0;
        var quien = await NombreAsync(personaId, ct);
        Evento(s, TipoEventoFirma.Recordatorio, quien, "Record\u00f3 a: " + string.Join(", ", pendientes.Select(f => f.Nombre)) + ".", Ip());
        await _db.SaveChangesAsync(ct);
        await AvisarTurnoAsync(s, pendientes, ct, recordatorio: true);
        return pendientes.Count;
    }

    public async Task<bool> AgregarFirmanteAsync(Guid id, NuevoFirmanteRequest req, Guid personaId, bool gestionar, CancellationToken ct)
    {
        SolicitudFirma s;
        try { s = await GestionableAsync(id, personaId, gestionar, ct); } catch (KeyNotFoundException) { return false; }
        if (s.Estado is not (EstadoSolicitudFirma.Borrador or EstadoSolicitudFirma.Pendiente or EstadoSolicitudFirma.EnProceso))
            throw new InvalidOperationException("Esta solicitud ya est\u00e1 cerrada: no se pueden agregar firmantes.");
        // El acta de asamblea la firman solo el presidente y el secretario (Ley 675 art. 47).
        if (s.RelacionadoModulo == Asambleas.AsambleaActaService.ModuloFirma)
            throw new InvalidOperationException("El acta la firman solo el presidente y el secretario: no se pueden agregar firmantes.");
        if (s.Firmantes.Count >= MaxFirmantes) throw new InvalidOperationException($"M\u00e1ximo {MaxFirmantes} firmantes por solicitud.");
        var cfg = await ConfigEntidadAsync(ct);
        var metodo = req.Metodo ?? s.Metodo;
        ValidarMetodo(metodo, cfg);
        var f = await ConstruirFirmanteAsync(s, req with { Metodo = metodo }, metodo, s.Firmantes.Select(x => x.Orden).DefaultIfEmpty(0).Max() + 1, ct);
        s.Firmantes.Add(f);
        _db.FirmantesSolicitud.Add(f);
        s.Metodo = MetodoMasFuerte(s.Firmantes);
        Recalcular(s);
        var quien = await NombreAsync(personaId, ct);
        Evento(s, TipoEventoFirma.FirmanteAgregado, quien, $"Agreg\u00f3 a {f.Nombre} ({f.Rol}) como firmante {f.Orden}.", Ip());
        await _db.SaveChangesAsync(ct);
        if (Turno(s, f).Toca) await AvisarTurnoAsync(s, new() { f }, ct);
        return true;
    }

    // ===================== Lado del firmante =====================

    private async Task<(SolicitudFirma S, FirmanteSolicitud F)> MiFirmaAsync(Guid id, Guid personaId, CancellationToken ct)
    {
        var s = await CargarAsync(_db.SolicitudesFirma.Where(x => x.EnviadoAt != null), id, ct)
            ?? throw new KeyNotFoundException();
        var f = s.Firmantes.FirstOrDefault(x => x.PersonaId == personaId && x.Estado is not (EstadoFirmante.Firmado or EstadoFirmante.Rechazado))
             ?? s.Firmantes.FirstOrDefault(x => x.PersonaId == personaId)
             ?? throw new UnauthorizedAccessException("No eres firmante de este documento.");
        await VencerAsync(new[] { s }, ct);
        return (s, f);
    }

    public async Task<bool> MarcarVistoAsync(Guid id, Guid personaId, CancellationToken ct)
    {
        (SolicitudFirma s, FirmanteSolicitud f) x;
        try { x = await MiFirmaAsync(id, personaId, ct); } catch (KeyNotFoundException) { return false; }
        if (MarcarVisto(x.s, x.f)) await _db.SaveChangesAsync(ct);
        return true;
    }

    private bool MarcarVisto(SolicitudFirma s, FirmanteSolicitud f)
    {
        if (!Activa(s) || f.Estado != EstadoFirmante.Pendiente) return false;
        f.Estado = EstadoFirmante.Visto;
        f.VistoAt = DateTimeOffset.UtcNow;
        Evento(s, TipoEventoFirma.Visto, f.Nombre, "Abri\u00f3 el documento.", Ip());
        return true;
    }

    public async Task<CodigoOtpFirmaDto> SolicitarCodigoAsync(Guid id, Guid personaId, CancellationToken ct)
    {
        var (s, f) = await MiFirmaAsync(id, personaId, ct);
        return await EnviarCodigoAsync(s, f, ct);
    }

    private async Task<CodigoOtpFirmaDto> EnviarCodigoAsync(SolicitudFirma s, FirmanteSolicitud f, CancellationToken ct)
    {
        ValidarTurno(s, f);
        if (f.Metodo != MetodoFirma.Otp) throw new InvalidOperationException("Este firmante no firma con c\u00f3digo.");
        if (string.IsNullOrWhiteSpace(f.Email)) throw new InvalidOperationException("El firmante no tiene correo para recibir el c\u00f3digo.");
        var ahora = DateTimeOffset.UtcNow;
        if (f.OtpExpira is { } exp && exp - TimeSpan.FromMinutes(MinutosCodigo) > ahora.AddSeconds(-30))
            throw new InvalidOperationException("Ya enviamos un c\u00f3digo hace un momento. Espera unos segundos para pedir otro.");

        var codigo = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        f.OtpHash = HashCodigo(s.Id, f.Id, codigo);
        f.OtpExpira = ahora.AddMinutes(MinutosCodigo);
        f.OtpIntentos = 0;
        MarcarVisto(s, f);
        Evento(s, TipoEventoFirma.CodigoEnviado, "Sistema", $"Se envi\u00f3 el c\u00f3digo de firma a {Enmascarar(f.Email!)}.");
        await _db.SaveChangesAsync(ct);

        // En Development no se envia correo (el SMTP de dev es real): el codigo vuelve en la respuesta, como el acta.
        if (_env.IsDevelopment()) return new CodigoOtpFirmaDto(Enmascarar(f.Email!), f.OtpExpira.Value, codigo);

        var r = await _email.SendAsync(f.Email!, $"C\u00f3digo para firmar: {s.Titulo}",
            $"<p>Hola {WebUtility.HtmlEncode(f.Nombre)},</p><p>Tu c\u00f3digo para firmar el documento <b>{WebUtility.HtmlEncode(s.Titulo)}</b> " +
            $"({WebUtility.HtmlEncode(s.Codigo)}) es:</p><p style=\"font-size:24px;font-weight:700;letter-spacing:4px\">{codigo}</p>" +
            $"<p>Vence en {MinutosCodigo} minutos. Si no esperabas esta solicitud, ignora este correo.</p>", ct);
        if (!r.Success)
        {
            f.OtpHash = null; f.OtpExpira = null;
            await _db.SaveChangesAsync(ct);
            throw new InvalidOperationException("No se pudo enviar el c\u00f3digo por correo: " + (r.Error ?? "error del servidor de correo"));
        }
        return new CodigoOtpFirmaDto(Enmascarar(f.Email!), f.OtpExpira.Value, null);
    }

    private static void ValidarTurno(SolicitudFirma s, FirmanteSolicitud f)
    {
        if (s.Estado == EstadoSolicitudFirma.Vencida) throw new InvalidOperationException("La solicitud venci\u00f3: ya no se puede firmar.");
        if (!Activa(s)) throw new InvalidOperationException("Este documento ya no est\u00e1 disponible para firma.");
        if (f.Estado == EstadoFirmante.Firmado) throw new InvalidOperationException("Ya firmaste este documento.");
        if (f.Estado == EstadoFirmante.Rechazado) throw new InvalidOperationException("Ya rechazaste este documento.");
        var t = Turno(s, f);
        if (!t.Toca) throw new InvalidOperationException($"A\u00fan no es tu turno: ahora firma {t.EsperaA}.");
    }

    public async Task<FirmaDetalleDto> FirmarAsync(Guid id, FirmarDocumentoRequest req, Guid personaId, CancellationToken ct)
    {
        var (s, f) = await MiFirmaAsync(id, personaId, ct);
        await FirmarComoAsync(s, f, req, ct);
        return Detalle(s, personaId, false);
    }

    /// <summary>Nucleo de la firma (app y, en la Ola 2, enlace publico): valida, guarda la imagen, recalcula y sella.</summary>
    private async Task FirmarComoAsync(SolicitudFirma s, FirmanteSolicitud f, FirmarDocumentoRequest req, CancellationToken ct)
    {
        ValidarTurno(s, f);
        if (!req.Leido) throw new InvalidOperationException("Confirma que le\u00edste el documento y est\u00e1s de acuerdo.");
        if (f.Metodo == MetodoFirma.Otp) await ValidarCodigoAsync(s, f, req.Codigo, ct);

        byte[] png;
        if (req.Modo == ModoFirma.Guardada)
        {
            png = await FirmaGuardadaBytesAsync(f.PersonaId, ct)
                  ?? throw new InvalidOperationException("No tienes una firma guardada en Mi Perfil: dib\u00fajala o escr\u00edbela.");
        }
        else
        {
            png = LeerImagen(req.ImagenBase64);
            if (req.Modo == ModoFirma.Escrita && string.IsNullOrWhiteSpace(req.Texto))
                throw new InvalidOperationException("Escribe tu nombre para firmar.");
        }

        // A quien le tocaba ANTES de esta firma (para avisar solo a los que entran en turno por ella).
        var antes = s.Firmantes.Where(x => x.Id != f.Id && Turno(s, x).Toca).Select(x => x.Id).ToHashSet();
        var ahora = DateTimeOffset.UtcNow;
        f.FirmaKey = $"tenants/{s.TenantId:N}/firmas/{s.Id:N}/firma-{f.Orden}-{f.Id:N}.png";
        using (var ms = new MemoryStream(png)) await _storage.UploadAsync(f.FirmaKey, ms, "image/png", ct);
        f.FirmaModo = req.Modo;
        f.FirmaTexto = req.Modo == ModoFirma.Escrita ? Corto(req.Texto, 200) : null;
        f.Estado = EstadoFirmante.Firmado;
        f.VistoAt ??= ahora;
        f.FirmadoAt = ahora;
        f.Ip = Ip();
        f.UserAgent = UserAgent();
        f.Motivo = null;
        f.OtpHash = null; f.OtpExpira = null; f.OtpIntentos = 0;
        s.UpdatedAt = ahora;
        Evento(s, TipoEventoFirma.Firmado, f.Nombre,
            $"Firm\u00f3 ({FirmasCatalogo.MetodoLabel(f.Metodo)}, {ModoTexto(req.Modo)})" + (f.Ip is null ? "." : $" desde {f.Ip}."), f.Ip);
        Recalcular(s);

        if (s.Estado == EstadoSolicitudFirma.Firmada) await SellarAsync(s, ct);
        await _db.SaveChangesAsync(ct);
        if (s.Estado == EstadoSolicitudFirma.Firmada && !await AvisarModuloAsync(s, ct)) await ArchivarFirmadoAsync(s, ct);

        if (s.Estado == EstadoSolicitudFirma.Firmada) await AvisarAutorAsync(s, OrigenFin, $"Documento firmado: {s.Titulo}",
            $"Todos los firmantes firmaron {s.Codigo} \u00ab{s.Titulo}\u00bb. El PDF firmado con sus evidencias est\u00e1 en Firmas.", ct);
        else
        {
            // Secuencial: a quien le toca ahora y antes no (el siguiente en la fila).
            var nuevos = s.Firmantes.Where(x => Turno(s, x).Toca && !antes.Contains(x.Id)).ToList();
            await AvisarTurnoAsync(s, nuevos, ct);
        }
    }

    private static string ModoTexto(ModoFirma m) => m switch
    {
        ModoFirma.Dibujada => "firma dibujada",
        ModoFirma.Escrita => "firma escrita",
        _ => "firma guardada",
    };

    // Async: el SaveChanges sincrono no pasa por la auditoria (CreatedAt) ni por la guarda de tenant.
    private async Task ValidarCodigoAsync(SolicitudFirma s, FirmanteSolicitud f, string? codigo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(codigo)) throw new InvalidOperationException("Escribe el c\u00f3digo que te enviamos al correo.");
        if (f.OtpHash is null || f.OtpExpira is null || f.OtpExpira < DateTimeOffset.UtcNow)
            throw new InvalidOperationException("El c\u00f3digo venci\u00f3 o no existe: pide uno nuevo.");
        if (f.OtpIntentos >= IntentosCodigo)
            throw new InvalidOperationException("Demasiados intentos: pide un c\u00f3digo nuevo.");
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(f.OtpHash),
            Encoding.UTF8.GetBytes(HashCodigo(s.Id, f.Id, codigo.Trim())));
        if (!ok)
        {
            f.OtpIntentos++;
            Evento(s, TipoEventoFirma.CodigoIncorrecto, f.Nombre, $"C\u00f3digo incorrecto (intento {f.OtpIntentos} de {IntentosCodigo}).");
            await _db.SaveChangesAsync(ct);
            throw new InvalidOperationException("C\u00f3digo incorrecto.");
        }
    }

    private static string HashCodigo(Guid sobre, Guid firmante, string codigo)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{sobre:N}|{firmante:N}|{codigo}"))).ToLowerInvariant();

    private static string Enmascarar(string email)
    {
        var at = email.IndexOf('@');
        return at <= 1 ? "***" + email[Math.Max(0, at)..] : email[0] + new string('*', Math.Min(6, at - 1)) + email[at..];
    }

    private static byte[] LeerImagen(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) throw new InvalidOperationException("Dibuja o escribe tu firma.");
        var coma = base64.IndexOf(',');
        if (base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && coma > 0) base64 = base64[(coma + 1)..];
        byte[] b;
        try { b = Convert.FromBase64String(base64.Trim()); }
        catch (FormatException) { throw new InvalidOperationException("La imagen de la firma no se pudo leer."); }
        if (b.Length < 8 || b[0] != 0x89 || b[1] != 0x50 || b[2] != 0x4E || b[3] != 0x47) throw new InvalidOperationException("La firma debe ser una imagen PNG.");
        if (b.Length > 2 * 1024 * 1024) throw new InvalidOperationException("La imagen de la firma es demasiado grande.");
        return b;
    }

    /// <summary>Bytes de la firma de Mi Perfil (Persona.FirmaUrl guarda la URL publica; la key es "personas/...").</summary>
    private async Task<byte[]?> FirmaGuardadaBytesAsync(Guid? personaId, CancellationToken ct)
    {
        if (personaId is not Guid pid) return null;
        var url = await _db.Personas.AsNoTracking().Where(p => p.Id == pid).Select(p => p.FirmaUrl).FirstOrDefaultAsync(ct);
        var key = KeyDeUrl(url);
        if (key is null) return null;
        var bytes = await _storage.DownloadAsync(key, ct);
        if (bytes is null || bytes.Length < 8) return null;
        // La hoja de evidencias acepta PNG y JPG; el storage del sobre siempre guarda lo que llego.
        return bytes;
    }

    private static string? KeyDeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var i = url.IndexOf("personas/", StringComparison.Ordinal);
        if (i < 0) return null;
        var k = url[i..];
        var q = k.IndexOf('?');
        return q >= 0 ? k[..q] : k;
    }

    public async Task<MiFirmaGuardadaDto> MiFirmaGuardadaAsync(Guid personaId, CancellationToken ct)
    {
        var url = await _db.Personas.AsNoTracking().Where(p => p.Id == personaId).Select(p => p.FirmaUrl).FirstOrDefaultAsync(ct);
        return new MiFirmaGuardadaDto(_storage.ResolveUrl(url));
    }

    public async Task<FirmaDetalleDto> RechazarAsync(Guid id, string motivo, Guid personaId, CancellationToken ct)
    {
        var (s, f) = await MiFirmaAsync(id, personaId, ct);
        await RechazarComoAsync(s, f, motivo, ct);
        return Detalle(s, personaId, false);
    }

    private async Task RechazarComoAsync(SolicitudFirma s, FirmanteSolicitud f, string? motivo, CancellationToken ct)
    {
        if (!Activa(s)) throw new InvalidOperationException("Este documento ya no est\u00e1 disponible para firma.");
        if (f.Estado is EstadoFirmante.Firmado or EstadoFirmante.Rechazado) throw new InvalidOperationException("Ya respondiste esta solicitud.");
        var m = Corto(motivo, 1000);
        if (m.Length == 0) throw new InvalidOperationException("Escribe el motivo del rechazo.");
        var ahora = DateTimeOffset.UtcNow;
        f.Estado = EstadoFirmante.Rechazado;
        f.VistoAt ??= ahora;
        f.FirmadoAt = ahora;
        f.Motivo = m;
        f.Ip = Ip();
        f.UserAgent = UserAgent();
        f.OtpHash = null; f.OtpExpira = null;
        s.UpdatedAt = ahora;
        Evento(s, TipoEventoFirma.Rechazado, f.Nombre, "Rechaz\u00f3: " + m, f.Ip);
        Recalcular(s);
        await _db.SaveChangesAsync(ct);
        await AvisarAutorAsync(s, OrigenRechazo, $"Firma rechazada: {s.Titulo}", $"{f.Nombre} rechaz\u00f3 firmar {s.Codigo} \u00ab{s.Titulo}\u00bb. Motivo: {m}", ct);
    }

    // ===================== Avisos =====================

    // Codigo de origen de cada aviso. El despachador no repite un aviso con el mismo (elemento, modulo, canal,
    // destino): cada tipo lleva su sufijo (patron 2.9.* / 2.17.*) y cada recordatorio su minuto, para que el
    // recordatorio y el cierre lleguen aunque la persona ya tuviera el aviso de turno. La campana enlaza por prefijo.
    private const string OrigenTurno = ModuloCodigo.Firmas, OrigenFin = ModuloCodigo.Firmas + ".FIN", OrigenRechazo = ModuloCodigo.Firmas + ".RECHAZO";
    private static string OrigenRecordatorio() => ModuloCodigo.Firmas + ".REC" + DateTime.UtcNow.ToString("yyMMddHHmm", CultureInfo.InvariantCulture);

    /// <summary>Avisa a quienes les toca firmar: internos por campana + correo; externos con el enlace por correo (Ola 2).</summary>
    private async Task AvisarTurnoAsync(SolicitudFirma s, List<FirmanteSolicitud> firmantes, CancellationToken ct, bool recordatorio = false)
    {
        var cambio = false;
        var origen = recordatorio ? OrigenRecordatorio() : OrigenTurno;
        foreach (var f in firmantes.Where(f => f.PersonaId is not null && !f.Externo))
        {
            try
            {
                var asunto = (recordatorio ? "Recordatorio: " : "") + $"Debes firmar: {s.Titulo}";
                var cuerpo = $"{s.CreadoPorNombre} te pidi\u00f3 firmar {s.Codigo} \u00ab{s.Titulo}\u00bb como {f.Rol}."
                    + (s.VenceAt is { } v ? $" Vence el {v.ToOffset(TimeSpan.FromHours(-5)):dd/MM/yyyy}." : "")
                    + " Entra a Propia > Firmas > Por firmar.";
                await _notificaciones.EnviarEventoUsuarioAsync(f.PersonaId!.Value, asunto, cuerpo, origen, s.Id, s.TenantId, ct: ct);
                f.UltimoAvisoAt = DateTimeOffset.UtcNow;
                cambio = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Firmas: no se pudo avisar a {Firmante}", f.Id); }
        }
        foreach (var f in firmantes.Where(f => f.Externo))
        {
            if (await EnviarEnlaceCorreoAsync(s, f, recordatorio, ct)) cambio = true;
        }
        if (cambio) await _db.SaveChangesAsync(ct);
    }

    private async Task AvisarAutorAsync(SolicitudFirma s, string origen, string asunto, string cuerpo, CancellationToken ct)
    {
        if (s.CreadoPorPersonaId is not Guid autor) return;
        try { await _notificaciones.EnviarEventoUsuarioAsync(autor, asunto, cuerpo, origen, s.Id, s.TenantId, ct: ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Firmas: no se pudo avisar al autor de {Sobre}", s.Id); }
    }

    // ===================== Configuracion y candidatos =====================

    private async Task<FirmaConfiguracion> ConfigEntidadAsync(CancellationToken ct)
        => await _db.FirmaConfiguraciones.AsNoTracking().FirstOrDefaultAsync(ct) ?? new FirmaConfiguracion();

    private static FirmaConfiguracionDto Map(FirmaConfiguracion c)
        => new(c.PermiteSimple, c.PermiteOtp, c.RecordatoriosAutomaticos, c.DiasRecordatorio, c.DiasVencimiento, c.ModalidadPorDefecto, c.MetodoPorDefecto);

    public async Task<FirmaConfiguracionDto> ConfiguracionAsync(CancellationToken ct) => Map(await ConfigEntidadAsync(ct));

    public async Task<FirmaConfiguracionDto> GuardarConfiguracionAsync(FirmaConfiguracionDto req, CancellationToken ct)
    {
        if (!req.PermiteSimple && !req.PermiteOtp) throw new InvalidOperationException("Deja al menos un m\u00e9todo de firma permitido.");
        if (req.MetodoPorDefecto == MetodoFirma.Certificada) throw new InvalidOperationException("La firma certificada estar\u00e1 disponible pr\u00f3ximamente.");
        if ((req.MetodoPorDefecto == MetodoFirma.Simple && !req.PermiteSimple) || (req.MetodoPorDefecto == MetodoFirma.Otp && !req.PermiteOtp))
            throw new InvalidOperationException("El m\u00e9todo por defecto debe estar entre los permitidos.");
        var c = await _db.FirmaConfiguraciones.FirstOrDefaultAsync(ct);
        if (c is null) { c = new FirmaConfiguracion { TenantId = TenantId }; _db.FirmaConfiguraciones.Add(c); }
        c.PermiteSimple = req.PermiteSimple;
        c.PermiteOtp = req.PermiteOtp;
        c.RecordatoriosAutomaticos = req.RecordatoriosAutomaticos;
        c.DiasRecordatorio = Math.Clamp(req.DiasRecordatorio, 1, 30);
        c.DiasVencimiento = Math.Clamp(req.DiasVencimiento, 1, 90);
        c.ModalidadPorDefecto = req.ModalidadPorDefecto;
        c.MetodoPorDefecto = req.MetodoPorDefecto;
        await _db.SaveChangesAsync(ct);
        return Map(c);
    }

    public async Task<IReadOnlyList<FirmaCandidatoDto>> CandidatosAsync(Guid personaId, CancellationToken ct)
    {
        // Equipo de la copropiedad (sin residentes ni terceros: ellos firman por enlace externo).
        var lista = await _db.UsuariosTenant.AsNoTracking()
            .Where(u => u.Estado == EstadoUsuarioTenant.Activo
                && (u.RolNavigation == null
                    || u.RolNavigation.Categoria == CategoriaRol.Administrativo
                    || u.RolNavigation.Categoria == CategoriaRol.PersonalOperativo))
            .Select(u => new
            {
                u.PersonaId,
                Nombre = u.Persona != null ? (u.Persona.Nombres + " " + u.Persona.Apellidos) : "",
                Email = u.Persona != null ? u.Persona.Email : null,
                Rol = u.RolNavigation != null ? u.RolNavigation.Nombre : u.Rol,
            })
            .ToListAsync(ct);
        return lista.GroupBy(x => x.PersonaId).Select(g => g.First())
            .Select(x => new FirmaCandidatoDto(x.PersonaId, x.Nombre.Trim(), x.Email, x.Rol, x.PersonaId == personaId))
            .OrderByDescending(x => x.SoyYo).ThenBy(x => x.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
