using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Directorio;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;

namespace Propia.Infrastructure.Directorio;

public partial class DirectorioService : IDirectorioService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenantContext;
    private readonly IBlobStorage _blob;
    private readonly IHttpContextAccessor? _http;
    // Pesos DIAN para el digito de verificacion, desde el digito de la DERECHA (3) hacia la izquierda.
    // Antes estaban al reves (el ultimo digito recibia 41): Bancolombia 890903938 daba 3 en vez de 8.
    private static readonly int[] PesosNit = { 3, 7, 13, 17, 19, 23, 29, 37, 41, 43, 47, 53, 59, 67, 71 };

    // http es opcional: la app lo inyecta via DI (para resolver el autor de los comentarios); en pruebas que
    // construyen el servicio a mano queda null y GetUsuarioActualId devuelve Guid.Empty (no usan comentarios).
    public DirectorioService(PropiaDbContext db, ITenantContext tenantContext, IBlobStorage blob, IHttpContextAccessor? http = null)
    {
        _db = db;
        _tenantContext = tenantContext;
        _blob = blob;
        _http = http;
    }

    private Guid GetUsuarioActualId()
    {
        var sub = _http?.HttpContext?.User?.FindFirstValue("user_id");
        return Guid.TryParse(sub, out var id) ? id : Guid.Empty;
    }

    // ============================ Comentarios de persona ============================

    public async Task<IReadOnlyList<PersonaComentarioDto>> ListarComentariosPersonaAsync(Guid personaId, CancellationToken ct)
    {
        var raw = await _db.PersonaComentarios.AsNoTracking()
            .Where(c => c.PersonaId == personaId)
            .OrderBy(c => c.CreatedAt)
            .Select(c => new { c.Id, c.AutorUsuarioId, c.Texto, c.CreatedAt })
            .ToListAsync(ct);
        if (raw.Count == 0) return System.Array.Empty<PersonaComentarioDto>();

        var autorIds = raw.Select(c => c.AutorUsuarioId).Distinct().ToList();
        // Resolver nombre del autor: ApplicationUser -> Persona -> Nombres + Apellidos.
        var autorPersona = await _db.Users.AsNoTracking()
            .Where(u => autorIds.Contains(u.Id) && u.PersonaId != null)
            .Select(u => new { u.Id, u.PersonaId })
            .ToListAsync(ct);
        var personaIds = autorPersona.Where(a => a.PersonaId != null).Select(a => a.PersonaId!.Value).Distinct().ToList();
        var nombres = await _db.Personas.AsNoTracking()
            .Where(p => personaIds.Contains(p.Id))
            .Select(p => new { p.Id, Nombre = ((p.Nombres ?? "") + " " + (p.Apellidos ?? "")).Trim() })
            .ToListAsync(ct);

        string? Resolver(Guid autorId)
        {
            var pid = autorPersona.FirstOrDefault(a => a.Id == autorId)?.PersonaId;
            if (pid is null) return null;
            var n = nombres.FirstOrDefault(x => x.Id == pid.Value)?.Nombre;
            return string.IsNullOrWhiteSpace(n) ? null : n;
        }

        return raw.Select(c => new PersonaComentarioDto(c.Id, c.AutorUsuarioId, Resolver(c.AutorUsuarioId), c.Texto, c.CreatedAt)).ToList();
    }

    public async Task<PersonaComentarioDto> AgregarComentarioPersonaAsync(Guid personaId, CrearPersonaComentarioRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Texto)) throw new InvalidOperationException("El comentario no puede estar vacio.");
        var autorId = GetUsuarioActualId();
        var c = new PersonaComentario { PersonaId = personaId, AutorUsuarioId = autorId, Texto = req.Texto.Trim() };
        _db.PersonaComentarios.Add(c);
        await _db.SaveChangesAsync(ct);

        var pid = await _db.Users.AsNoTracking().Where(u => u.Id == autorId).Select(u => u.PersonaId).FirstOrDefaultAsync(ct);
        string? autorNombre = pid is Guid p
            ? await _db.Personas.AsNoTracking().Where(x => x.Id == p)
                .Select(x => (((x.Nombres ?? "") + " " + (x.Apellidos ?? "")).Trim())).FirstOrDefaultAsync(ct)
            : null;
        return new PersonaComentarioDto(c.Id, c.AutorUsuarioId, string.IsNullOrWhiteSpace(autorNombre) ? null : autorNombre, c.Texto, c.CreatedAt);
    }

    // ============================ Persona ============================

    public async Task<PersonaDetalleDto?> BuscarPersonaPorDocumentoAsync(BuscarPorDocumentoRequest req, CancellationToken ct)
    {
        var doc = (req.Documento ?? "").Trim();
        if (string.IsNullOrEmpty(doc)) return null;
        var p = await _db.Personas
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.TipoDocumento == req.TipoDocumento && x.Documento == doc, ct);
        return p is null ? null : ToPersonaDetalle(p);
    }

    public async Task<PersonaDetalleDto?> ObtenerPersonaAsync(Guid id, CancellationToken ct)
    {
        var p = await _db.Personas.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return null;
        if (!await TieneVinculoEnTenantAsync(EntidadDirectorio.Persona, id, ct)) return null;  // S-08b
        return ToPersonaDetalle(p);
    }

    public async Task<PersonaDetalleDto> CrearPersonaAsync(CrearPersonaRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Documento)) throw new InvalidOperationException("Documento obligatorio.");
        if (string.IsNullOrWhiteSpace(req.Nombres) || string.IsNullOrWhiteSpace(req.Apellidos))
            throw new InvalidOperationException("Nombres y apellidos obligatorios.");
        var doc = req.Documento.Trim();
        ContactoValidacion.Validar(req.Email, req.Telefono);   // T9

        var existente = await _db.Personas.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TipoDocumento == req.TipoDocumento && p.Documento == doc, ct);
        if (existente is not null)
            throw new InvalidOperationException("Esta persona ya existe en la plataforma. Vinc\u00falala en lugar de crearla.");

        var p = new Persona
        {
            TipoDocumento = req.TipoDocumento,
            Documento = doc,
            Nombres = req.Nombres.Trim(),
            Apellidos = req.Apellidos.Trim(),
            Email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim(),
            Telefono = req.Telefono,
            FechaNacimiento = req.FechaNacimiento,
            Genero = req.Genero,
            PerfilIncompleto = string.IsNullOrEmpty(req.Email) || req.FechaNacimiento is null,
            CanalAceptacion = CanalAceptacionDatos.Manual,
            EstadoDirectorio = EstadoDirectorio.Activo
        };
        _db.Personas.Add(p);
        await _db.SaveChangesAsync(ct);
        // Toda persona creada queda vinculada a la copropiedad activa. Antes dependia de que
        // el llamador hiciera un POST /vinculos aparte, y varios no lo hacian (alta de
        // terceros en Servicios, ficha de unidad), dejando gente fuera de los selectores.
        await VinculoDirectorio.AsegurarPersonaAsync(_db, _tenantContext, p.Id, ct);
        if (req.Contactos is { Count: > 0 })
            await PersistirContactosAsync(EntidadDirectorio.Persona, p.Id, req.Contactos, reemplazar: false, ct);
        return ToPersonaDetalle(p);
    }

    public async Task<PersonaDetalleDto?> ActualizarPersonaAsync(Guid id, ActualizarPersonaRequest req, CancellationToken ct)
    {
        var p = await _db.Personas.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return null;
        // S-08b: solo se puede editar una persona con vinculo ACTIVO en el tenant actual (el importador
        // asegura el vinculo antes de actualizar, ver ImportacionService).
        if (!await TieneVinculoEnTenantAsync(EntidadDirectorio.Persona, id, ct)) return null;
        if (string.IsNullOrWhiteSpace(req.Nombres) || string.IsNullOrWhiteSpace(req.Apellidos))
            throw new InvalidOperationException("Nombres y apellidos obligatorios.");
        // T9: se valida solo lo que cambia (un dato viejo mal escrito no bloquea editar otra cosa).
        ContactoValidacion.Validar(
            string.Equals(req.Email?.Trim(), p.Email, StringComparison.OrdinalIgnoreCase) ? null : req.Email,
            string.Equals(req.Telefono?.Trim(), p.Telefono?.Trim(), StringComparison.Ordinal) ? null : req.Telefono);
        p.Nombres = req.Nombres.Trim();
        p.Apellidos = req.Apellidos.Trim();
        // S-02 / S-02b: el email de una persona es su identidad. No se permite cambiarlo si (a) ya tiene
        // cuenta de login, o (b) es miembro (vinculo) de OTRO tenant distinto al actual, aunque no tenga
        // cuenta: un atacante podria redirigir su email -> invitarla -> crear SU cuenta y heredar los roles
        // de esa persona en el otro tenant. Solo se edita el email de personas sin cuenta y sin vinculo ajeno.
        var tieneCuenta = await _db.Users.AnyAsync(u => u.PersonaId == p.Id, ct);
        var currentTenant = _tenantContext.CurrentTenantId;
        var miembroDeOtroTenant = await _db.DirectorioVinculos.IgnoreQueryFilters()
            .AnyAsync(v => v.EntidadTipo == EntidadDirectorio.Persona && v.EntidadId == p.Id
                        && v.TenantId != currentTenant, ct);
        if (!tieneCuenta && !miembroDeOtroTenant)
            p.Email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim();
        p.Telefono = req.Telefono;
        p.FotoUrl = req.FotoUrl;
        p.FechaNacimiento = req.FechaNacimiento;
        p.Genero = req.Genero;
        p.PerfilIncompleto = string.IsNullOrEmpty(p.Email);
        await _db.SaveChangesAsync(ct);
        return ToPersonaDetalle(p);
    }

    public async Task<string?> SubirFotoPersonaAsync(Guid personaId, Stream contenido, string contentType, string ext, CancellationToken ct)
    {
        // Persona es global (sin tenant): se ubica ignorando el filtro de tenant.
        var p = await _db.Personas.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == personaId, ct);
        if (p is null) return null;
        if (!await TieneVinculoEnTenantAsync(EntidadDirectorio.Persona, personaId, ct)) return null;  // S-08b
        var key = $"directorio/persona/{personaId:N}/foto/{Guid.NewGuid():N}{ext}";
        // UploadAsync devuelve una ruta "/uploads/...?v=..." estable (ResolveUrl la deja igual).
        var url = await _blob.UploadAsync(key, contenido, string.IsNullOrWhiteSpace(contentType) ? "image/jpeg" : contentType, ct);
        p.FotoUrl = url;
        await _db.SaveChangesAsync(ct);
        return _blob.ResolveUrl(url);
    }

    // T24: logo de la empresa desde su ficha (antes decia "se gestiona desde el Directorio" y no subia nada).
    public async Task<string?> SubirLogoEmpresaAsync(Guid empresaId, Stream contenido, string contentType, string ext, CancellationToken ct)
    {
        // Empresa es global (sin tenant): se ubica ignorando el filtro y se exige el vinculo con la copropiedad.
        var e = await _db.Empresas.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == empresaId, ct);
        if (e is null) return null;
        if (!await TieneVinculoEnTenantAsync(EntidadDirectorio.Empresa, empresaId, ct)) return null;
        var key = $"directorio/empresa/{empresaId:N}/logo/{Guid.NewGuid():N}{ext}";
        var url = await _blob.UploadAsync(key, contenido, string.IsNullOrWhiteSpace(contentType) ? "image/png" : contentType, ct);
        e.LogoUrl = url;
        await _db.SaveChangesAsync(ct);
        return _blob.ResolveUrl(url);
    }

    // Entidades del tenant (filtro + RLS en vinculos y etiquetas) con una etiqueta que contiene el texto (ya en minusculas).
    private async Task<List<Guid>> IdsPorEtiquetaAsync(EntidadDirectorio tipo, string q, CancellationToken ct)
        => await (from de in _db.DirectorioEtiquetas
                  join v in _db.DirectorioVinculos on de.VinculoId equals v.Id
                  where v.EntidadTipo == tipo && de.Valor.ToLower().Contains(q)
                  select v.EntidadId).Distinct().ToListAsync(ct);

    public async Task<IReadOnlyList<PersonaResumenDto>> ListarPersonasDelTenantAsync(string? query, CancellationToken ct, bool ocultarUsuarios = false)
    {
        // Personas con al menos un vinculo en el tenant activo
        var tenantId = _tenantContext.CurrentTenantId
            ?? throw new InvalidOperationException("No hay tenant activo.");
        var q = (query ?? "").Trim().ToLowerInvariant();

        var personasIds = await _db.DirectorioVinculos
            .Where(v => v.EntidadTipo == EntidadDirectorio.Persona)
            .Select(v => v.EntidadId)
            .Distinct()
            .ToListAsync(ct);

        if (ocultarUsuarios && personasIds.Count > 0)
        {
            // Usuarios del sistema (usuario o invitacion en esta copropiedad; filtro de tenant + RLS) que no tienen
            // unidad activa: se crean en el directorio para los selectores, pero no se listan en Terceros.
            var usuarios = await _db.UsuariosTenant.Where(u => personasIds.Contains(u.PersonaId)).Select(u => u.PersonaId)
                .Union(_db.UsuarioInvitaciones.Where(i => personasIds.Contains(i.PersonaId)).Select(i => i.PersonaId))
                .ToListAsync(ct);
            if (usuarios.Count > 0)
            {
                var conUnidad = await _db.UnidadPersonas
                    .Where(up => up.Activo && up.PersonaId != null && usuarios.Contains(up.PersonaId!.Value))
                    .Select(up => up.PersonaId!.Value).Distinct().ToListAsync(ct);
                // Un usuario que ademas es tercero de la copropiedad (tiene etiqueta en el directorio:
                // proveedor, contratista, apoderado...) se sigue listando aunque no tenga unidad.
                var conEtiqueta = await (from de in _db.DirectorioEtiquetas
                                         join v in _db.DirectorioVinculos on de.VinculoId equals v.Id
                                         where v.EntidadTipo == EntidadDirectorio.Persona && usuarios.Contains(v.EntidadId)
                                         select v.EntidadId).Distinct().ToListAsync(ct);
                var ocultos = usuarios.Except(conUnidad).Except(conEtiqueta).ToHashSet();
                personasIds = personasIds.Where(id => !ocultos.Contains(id)).ToList();
            }
        }

        var personasQuery = _db.Personas.IgnoreQueryFilters()
            .Where(p => personasIds.Contains(p.Id));
        if (!string.IsNullOrEmpty(q))
        {
            // T4: tambien por etiqueta ("Apoderado", "Proveedor") y por nombre completo ("Ricardo Ochoa").
            var porEtiqueta = await IdsPorEtiquetaAsync(EntidadDirectorio.Persona, q, ct);
            personasQuery = personasQuery.Where(p =>
                p.Nombres.ToLower().Contains(q) ||
                p.Apellidos.ToLower().Contains(q) ||
                (p.Nombres + " " + p.Apellidos).ToLower().Contains(q) ||
                p.Documento.Contains(q) ||
                (p.Email != null && p.Email.ToLower().Contains(q)) ||
                porEtiqueta.Contains(p.Id));
        }

        // Sin texto de busqueda se trae la lista COMPLETA de la copropiedad (antes se cortaba en 200 en
        // silencio); con texto, se limita a los 200 primeros (selectores y buscadores).
        var ordenadas = personasQuery.OrderBy(p => p.Apellidos).ThenBy(p => p.Nombres)
            .Select(p => new { p.Id, p.TipoDocumento, p.Documento, p.Nombres, p.Apellidos, p.Email, p.Telefono, p.FotoUrl, p.PerfilIncompleto, p.EstadoDirectorio });
        var rows = await (string.IsNullOrEmpty(q) ? ordenadas : ordenadas.Take(200)).ToListAsync(ct);
        var chips = await CargarChipsPorEntidadAsync(EntidadDirectorio.Persona, rows.Select(r => r.Id).ToList(), ct);
        var vinculoPorEntidad = await VinculoRepresentativoPorEntidadAsync(EntidadDirectorio.Persona, rows.Select(r => r.Id).ToList(), ct);
        var activosP = await EntidadesConVinculoActivoAsync(EntidadDirectorio.Persona, rows.Select(r => r.Id).ToList(), ct);
        return rows.Select(p => new PersonaResumenDto(
            p.Id, p.TipoDocumento, p.Documento, p.Nombres, p.Apellidos, p.Email, p.Telefono,
            _blob.ResolveUrl(p.FotoUrl), p.PerfilIncompleto, activosP.Contains(p.Id) ? p.EstadoDirectorio : EstadoDirectorio.Inactivo,
            vinculoPorEntidad.GetValueOrDefault(p.Id),
            p.Id,   // T21: los campos propios cuelgan de la persona/empresa (directorio_campos_valores)
            chips.GetValueOrDefault(p.Id))).ToList();
    }

    /// <summary>Vinculo representativo (activo principal) por entidad para la copropiedad ACTUAL: el
    /// activo mas reciente por FechaDesde; si ninguno esta activo, el mas reciente. Alimenta VinculoId
    /// del resumen (lo que se inactiva al "quitar del directorio"). Filtrado al tenant por RLS.</summary>
    /// <summary>Entidades con al menos un vinculo ACTIVO en la copropiedad actual. La columna Estado de
    /// la lista muestra "Inactivo" a quien se quito del directorio de ESTA copropiedad (su estado global
    /// puede seguir activo por otras copropiedades).</summary>
    private async Task<HashSet<Guid>> EntidadesConVinculoActivoAsync(EntidadDirectorio tipo, List<Guid> entidadIds, CancellationToken ct)
    {
        if (entidadIds.Count == 0) return new();
        var ids = await _db.DirectorioVinculos
            .Where(v => v.EntidadTipo == tipo && v.Estado == EstadoVinculo.Activo && entidadIds.Contains(v.EntidadId))
            .Select(v => v.EntidadId).Distinct().ToListAsync(ct);
        return ids.ToHashSet();
    }

    private async Task<Dictionary<Guid, Guid>> VinculoRepresentativoPorEntidadAsync(
        EntidadDirectorio tipo, List<Guid> entidadIds, CancellationToken ct)
    {
        if (entidadIds.Count == 0) return new();
        var rows = await _db.DirectorioVinculos
            .Where(v => v.EntidadTipo == tipo && entidadIds.Contains(v.EntidadId))
            .Select(v => new { v.Id, v.EntidadId, v.Estado, v.FechaDesde })
            .ToListAsync(ct);
        return rows.GroupBy(v => v.EntidadId).ToDictionary(
            g => g.Key,
            g => g.OrderByDescending(v => v.Estado == EstadoVinculo.Activo)
                  .ThenByDescending(v => v.FechaDesde)
                  .First().Id);
    }

    /// <summary>Etiquetas asignadas (chips de texto neutro) por entidad, para pintarlas en el listado y filtrar.</summary>
    private async Task<Dictionary<Guid, List<EtiquetaChipDto>>> CargarChipsPorEntidadAsync(
        EntidadDirectorio tipo, List<Guid> entidadIds, CancellationToken ct)
    {
        if (entidadIds.Count == 0) return new();
        var rows = await (from de in _db.DirectorioEtiquetas
                          join v in _db.DirectorioVinculos on de.VinculoId equals v.Id
                          where v.EntidadTipo == tipo && entidadIds.Contains(v.EntidadId)
                          select new { v.EntidadId, de.Valor })
                         .ToListAsync(ct);
        return rows.GroupBy(r => r.EntidadId).ToDictionary(
            g => g.Key,
            g => g.Select(x => x.Valor)
                  .Where(v => !string.IsNullOrWhiteSpace(v))
                  .GroupBy(Normalizar).Select(gg => gg.First())   // dedupe case/acento-insensible
                  .OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase)
                  .Select(v => new EtiquetaChipDto(v)).ToList());
    }

    /// <summary>Normaliza un valor de etiqueta para comparar/deduplicar sin acentos ni mayusculas.</summary>
    private static string Normalizar(string s)
    {
        var t = (s ?? "").Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(t.Length);
        foreach (var ch in t)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    // S-08: la Persona/Empresa es global (sin RLS), pero solo debe verse su ficha completa (PII: documento,
    // email, telefono, nacimiento) desde un tenant que tenga un vinculo ACTIVO con ella. DirectorioVinculos
    // es TenantEntity (HasQueryFilter), asi que esta consulta ya queda acotada al tenant actual.
    private async Task<bool> TieneVinculoEnTenantAsync(EntidadDirectorio tipo, Guid entidadId, CancellationToken ct)
    {
        if (await _db.DirectorioVinculos.AnyAsync(v => v.EntidadTipo == tipo && v.EntidadId == entidadId, ct))
            return true;
        // Un residente vinculado a una unidad del tenant (unidad_personas, TenantEntity -> ya acotado al tenant)
        // tambien es un vinculo legitimo con la persona. Hay residentes (carga masiva / seed) con el link de
        // unidad pero SIN fila en directorio_vinculos; sin esto su ficha daria 404 (S-08) aunque aparecen en la
        // lista de Residentes. Solo aplica a Persona (una unidad se vincula a persona o empresa).
        if (tipo == EntidadDirectorio.Persona
            && await _db.UnidadPersonas.AnyAsync(up => up.PersonaId == entidadId, ct))
            return true;
        return false;
    }

    public async Task<Persona360Dto?> GetPersona360Async(Guid personaId, CancellationToken ct)
    {
        var p = await _db.Personas.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == personaId, ct);
        if (p is null) return null;
        if (!await TieneVinculoEnTenantAsync(EntidadDirectorio.Persona, personaId, ct)) return null;  // S-08

        var vinculos = await GetVinculosAsync(EntidadDirectorio.Persona, personaId, ct);
        var contactos = await GetContactosAsync(EntidadDirectorio.Persona, personaId, ct);

        return new Persona360Dto(ToPersonaDetalle(p), vinculos, contactos);
    }

    // ============================ Empresa ============================

    // NIT normalizado (sin puntos/espacios/prefijos) y SIN el digito de verificacion ("900456789-1" -> "900456789").
    private static string NitSinDv(string? nit)
    {
        var n = Application.Documentos.NormalizadorDocumental.Nit(nit) ?? "";
        var guion = n.IndexOf('-');
        return guion >= 0 ? n[..guion] : n;
    }

    public async Task<EmpresaDetalleDto?> BuscarEmpresaPorNitAsync(string nit, CancellationToken ct)
    {
        // Mismo normalizador que el Agente Documental: sin puntos/espacios; el DV ("-1") no es parte de Nit.
        var nitN = NitSinDv(nit);
        if (string.IsNullOrEmpty(nitN)) return null;
        var e = await _db.Empresas.IgnoreQueryFilters()
            .Include(x => x.RepresentanteLegal)
            .FirstOrDefaultAsync(x => x.Nit == nitN, ct);
        return e is null ? null : ToEmpresaDetalle(e);
    }

    public async Task<EmpresaDetalleDto?> ObtenerEmpresaAsync(Guid id, CancellationToken ct)
    {
        var e = await _db.Empresas.IgnoreQueryFilters()
            .Include(x => x.RepresentanteLegal)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return null;
        if (!await TieneVinculoEnTenantAsync(EntidadDirectorio.Empresa, id, ct)) return null;  // S-08b
        return ToEmpresaDetalle(e);
    }

    public async Task<EmpresaDetalleDto> CrearEmpresaAsync(CrearEmpresaRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Nit)) throw new InvalidOperationException("NIT obligatorio.");
        if (string.IsNullOrWhiteSpace(req.RazonSocial) || req.RazonSocial.Trim().Length < 3)
            throw new InvalidOperationException("Razon social minimo 3 caracteres.");
        // "900.456.789-1" -> Nit "900456789" + DV "1" (si el DV no vino aparte). Mismo normalizador que la IA.
        var nitNorm = Application.Documentos.NormalizadorDocumental.Nit(req.Nit) ?? "";
        var nitN = NitSinDv(nitNorm);
        if (nitN.Length == 0 || !nitN.All(char.IsDigit)) throw new InvalidOperationException("NIT debe contener solo digitos.");
        ContactoValidacion.Validar(req.Email, req.Telefono);   // T9

        var existente = await _db.Empresas.IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.Nit == nitN, ct);
        if (existente is not null)
            throw new InvalidOperationException("Esta empresa ya existe en la plataforma. Vinc\u00falala en lugar de crearla.");

        var dv = string.IsNullOrWhiteSpace(req.DigitoVerificacion) && nitNorm.Contains('-') ? nitNorm[(nitNorm.IndexOf('-') + 1)..] : req.DigitoVerificacion;
        if (string.IsNullOrEmpty(dv))
            dv = CalcularDigitoVerificacionNit(nitN);
        else if (dv != CalcularDigitoVerificacionNit(nitN))
            throw new InvalidOperationException($"DV inv\u00e1lido. El DV correcto para {nitN} es {CalcularDigitoVerificacionNit(nitN)}.");

        var e = new Empresa
        {
            Nit = nitN,
            DigitoVerificacion = dv,
            RazonSocial = req.RazonSocial.Trim(),
            NombreComercial = req.NombreComercial,
            Email = req.Email,
            Telefono = req.Telefono,
            Direccion = req.Direccion,
            TipoEmpresa = req.TipoEmpresa,
            SectorEconomico = req.SectorEconomico,
            RegimenTributario = req.RegimenTributario,
            SitioWeb = req.SitioWeb,
            PerfilIncompleto = string.IsNullOrEmpty(req.Email),
            EstadoDirectorio = EstadoDirectorio.Activo
        };
        _db.Empresas.Add(e);
        await _db.SaveChangesAsync(ct);
        // Igual que las personas: la empresa creada queda vinculada a la copropiedad activa para
        // aparecer en los selectores, y se persisten sus contactos ricos si vinieron.
        await VinculoDirectorio.AsegurarEmpresaAsync(_db, _tenantContext, e.Id, ct);
        if (req.Contactos is { Count: > 0 })
            await PersistirContactosAsync(EntidadDirectorio.Empresa, e.Id, req.Contactos, reemplazar: false, ct);
        return ToEmpresaDetalle(e);
    }

    public async Task<EmpresaDetalleDto?> ActualizarEmpresaAsync(Guid id, ActualizarEmpresaRequest req, CancellationToken ct)
    {
        var e = await _db.Empresas.IgnoreQueryFilters()
            .Include(x => x.RepresentanteLegal)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return null;
        if (!await TieneVinculoEnTenantAsync(EntidadDirectorio.Empresa, id, ct)) return null;  // S-08b
        if (string.IsNullOrWhiteSpace(req.RazonSocial) || req.RazonSocial.Trim().Length < 3)
            throw new InvalidOperationException("Razon social minimo 3 caracteres.");
        ContactoValidacion.Validar(   // T9: solo lo que cambia
            string.Equals(req.Email?.Trim(), e.Email?.Trim(), StringComparison.OrdinalIgnoreCase) ? null : req.Email,
            string.Equals(req.Telefono?.Trim(), e.Telefono?.Trim(), StringComparison.Ordinal) ? null : req.Telefono);

        e.RazonSocial = req.RazonSocial.Trim();
        e.NombreComercial = req.NombreComercial;
        e.Email = req.Email;
        e.Telefono = req.Telefono;
        e.Direccion = req.Direccion;
        e.TipoEmpresa = req.TipoEmpresa;
        e.SectorEconomico = req.SectorEconomico;
        e.RegimenTributario = req.RegimenTributario;
        e.SitioWeb = req.SitioWeb;
        e.LogoUrl = req.LogoUrl;
        e.RepresentanteLegalPersonaId = req.RepresentanteLegalPersonaId;
        e.PerfilIncompleto = string.IsNullOrEmpty(e.Email);
        await _db.SaveChangesAsync(ct);

        if (req.RepresentanteLegalPersonaId.HasValue)
            e.RepresentanteLegal = await _db.Personas.IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.Id == req.RepresentanteLegalPersonaId.Value, ct);
        return ToEmpresaDetalle(e);
    }

    public async Task<IReadOnlyList<EmpresaResumenDto>> ListarEmpresasDelTenantAsync(string? query, CancellationToken ct)
    {
        var tenantId = _tenantContext.CurrentTenantId
            ?? throw new InvalidOperationException("No hay tenant activo.");
        var q = (query ?? "").Trim().ToLowerInvariant();

        var empresasIds = await _db.DirectorioVinculos
            .Where(v => v.EntidadTipo == EntidadDirectorio.Empresa)
            .Select(v => v.EntidadId)
            .Distinct()
            .ToListAsync(ct);

        var empresasQuery = _db.Empresas.IgnoreQueryFilters()
            .Where(e => empresasIds.Contains(e.Id));
        if (!string.IsNullOrEmpty(q))
        {
            // El NIT se busca por sus digitos: "900.456" encuentra "900456789" (solo si lo buscado es un numero).
            var qNit = q.All(c => char.IsDigit(c) || c is '.' or '-' or ',' or ' ') ? NitSinDv(q) : q;
            if (qNit.Length == 0) qNit = q;
            var porEtiqueta = await IdsPorEtiquetaAsync(EntidadDirectorio.Empresa, q, ct);   // T4
            empresasQuery = empresasQuery.Where(e =>
                e.RazonSocial.ToLower().Contains(q) ||
                e.Nit.Contains(qNit) ||
                (e.NombreComercial != null && e.NombreComercial.ToLower().Contains(q)) ||
                (e.Email != null && e.Email.ToLower().Contains(q)) ||
                porEtiqueta.Contains(e.Id));
        }

        // Igual que personas: sin busqueda, la lista completa; con busqueda, los 200 primeros.
        var ordenadasE = empresasQuery.OrderBy(e => e.RazonSocial)
            .Select(e => new { e.Id, e.Nit, e.DigitoVerificacion, e.RazonSocial, e.NombreComercial, e.Email, e.Telefono, e.LogoUrl, e.PerfilIncompleto, e.EstadoDirectorio });
        var rows = await (string.IsNullOrEmpty(q) ? ordenadasE : ordenadasE.Take(200)).ToListAsync(ct);
        var chips = await CargarChipsPorEntidadAsync(EntidadDirectorio.Empresa, rows.Select(r => r.Id).ToList(), ct);
        var vinculoPorEntidad = await VinculoRepresentativoPorEntidadAsync(EntidadDirectorio.Empresa, rows.Select(r => r.Id).ToList(), ct);
        var activosE = await EntidadesConVinculoActivoAsync(EntidadDirectorio.Empresa, rows.Select(r => r.Id).ToList(), ct);
        return rows.Select(e => new EmpresaResumenDto(
            e.Id, e.Nit, e.DigitoVerificacion, e.RazonSocial, e.NombreComercial, e.Email, e.Telefono,
            _blob.ResolveUrl(e.LogoUrl), e.PerfilIncompleto, activosE.Contains(e.Id) ? e.EstadoDirectorio : EstadoDirectorio.Inactivo,
            vinculoPorEntidad.GetValueOrDefault(e.Id),
            e.Id,   // T21: los campos propios cuelgan de la persona/empresa (directorio_campos_valores)
            chips.GetValueOrDefault(e.Id))).ToList();
    }

    public async Task<Empresa360Dto?> GetEmpresa360Async(Guid empresaId, CancellationToken ct)
    {
        var e = await _db.Empresas.IgnoreQueryFilters()
            .Include(x => x.RepresentanteLegal)
            .FirstOrDefaultAsync(x => x.Id == empresaId, ct);
        if (e is null) return null;
        if (!await TieneVinculoEnTenantAsync(EntidadDirectorio.Empresa, empresaId, ct)) return null;  // S-08

        var vinculos = await GetVinculosAsync(EntidadDirectorio.Empresa, empresaId, ct);
        var contactos = await GetContactosAsync(EntidadDirectorio.Empresa, empresaId, ct);

        var equipo = await _db.PersonaEmpresas
            .Include(pe => pe.Persona)
            .Where(pe => pe.EmpresaId == empresaId)
            .Select(pe => new EquipoEmpresaDto(
                pe.Id, pe.PersonaId,
                pe.Persona!.Nombres + " " + pe.Persona.Apellidos,
                pe.Persona.Documento,
                pe.Cargo, pe.EsRepresentanteLegal, pe.EsContactoPrincipal, pe.Estado))
            .ToListAsync(ct);

        return new Empresa360Dto(ToEmpresaDetalle(e), vinculos, contactos, equipo);
    }

    // ============================ Vinculos ============================

    public async Task<VinculoDto> CrearVinculoAsync(CrearVinculoRequest req, CancellationToken ct)
    {
        var existeEntidad = req.EntidadTipo == EntidadDirectorio.Persona
            ? await _db.Personas.IgnoreQueryFilters().AnyAsync(p => p.Id == req.EntidadId, ct)
            : await _db.Empresas.IgnoreQueryFilters().AnyAsync(e => e.Id == req.EntidadId, ct);
        if (!existeEntidad) throw new InvalidOperationException("La entidad referenciada no existe.");

        // Idempotente: si ya esta vinculada se devuelve el vinculo existente en vez de fallar.
        // Ahora que el alta de persona crea el vinculo sola, el flujo de la UI (crear +
        // vincular) llegaria aqui con el vinculo ya hecho; y pedir vincular a alguien que ya
        // esta no es un error que valga la pena mostrarle al usuario.
        var vinculoExistente = await _db.DirectorioVinculos.FirstOrDefaultAsync(v =>
            v.EntidadTipo == req.EntidadTipo && v.EntidadId == req.EntidadId && v.Estado == EstadoVinculo.Activo, ct);
        if (vinculoExistente is not null)
        {
            // El vinculo ya existe (ej. el alta de persona lo creo). Aun asi aseguramos las
            // etiquetas solicitadas: pedir "vincular con X" debe dejar X aplicada, no ignorarla.
            await AgregarEtiquetasAsync(vinculoExistente.Id, req.Etiquetas, ct);
            return await GetVinculoConEtiquetasAsync(vinculoExistente.Id, ct);
        }

        var v = new DirectorioVinculo
        {
            EntidadTipo = req.EntidadTipo,
            EntidadId = req.EntidadId,
            FechaDesde = req.FechaDesde,
            Estado = EstadoVinculo.Activo
        };
        _db.DirectorioVinculos.Add(v);
        await _db.SaveChangesAsync(ct);

        await AgregarEtiquetasAsync(v.Id, req.Etiquetas, ct);

        return await GetVinculoConEtiquetasAsync(v.Id, ct);
    }

    /// <summary>Agrega al vinculo las etiquetas de texto que falten (dedupe case/acento-insensible). Solo agrega.</summary>
    private async Task AgregarEtiquetasAsync(Guid vinculoId, IReadOnlyList<string>? valores, CancellationToken ct)
    {
        if (valores is null || valores.Count == 0) return;
        var actuales = (await _db.DirectorioEtiquetas
                .Where(e => e.VinculoId == vinculoId)
                .Select(e => e.Valor).ToListAsync(ct))
            .Select(Normalizar).ToHashSet();
        var agregadas = 0;
        foreach (var raw in valores)
        {
            var val = (raw ?? "").Trim();
            if (val.Length == 0) continue;
            var norm = Normalizar(val);
            if (!actuales.Add(norm)) continue;
            _db.DirectorioEtiquetas.Add(new DirectorioEtiqueta { VinculoId = vinculoId, Valor = val });
            agregadas++;
        }
        if (agregadas > 0) await _db.SaveChangesAsync(ct);
    }

    public async Task<bool> InactivarVinculoAsync(Guid vinculoId, string? motivo, CancellationToken ct)
    {
        var v = await _db.DirectorioVinculos.FirstOrDefaultAsync(x => x.Id == vinculoId, ct);
        if (v is null) return false;
        v.Estado = EstadoVinculo.Inactivo;
        v.FechaHasta = DateOnly.FromDateTime(DateTime.UtcNow);
        v.MotivoInactivacion = motivo;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<VinculoDto> AsignarEtiquetaAsync(AsignarEtiquetaRequest req, CancellationToken ct)
    {
        var v = await _db.DirectorioVinculos.FirstOrDefaultAsync(x => x.Id == req.VinculoId, ct)
            ?? throw new InvalidOperationException("Vinculo no encontrado.");
        var val = (req.Valor ?? "").Trim();
        if (val.Length == 0) throw new InvalidOperationException("Etiqueta vacia.");
        var norm = Normalizar(val);
        var existentes = await _db.DirectorioEtiquetas
            .Where(de => de.VinculoId == req.VinculoId)
            .Select(de => de.Valor).ToListAsync(ct);
        if (existentes.Any(e => Normalizar(e) == norm))
            throw new InvalidOperationException("Ya esta asignada esa etiqueta.");

        _db.DirectorioEtiquetas.Add(new DirectorioEtiqueta { VinculoId = req.VinculoId, Valor = val });
        await _db.SaveChangesAsync(ct);
        return await GetVinculoConEtiquetasAsync(req.VinculoId, ct);
    }

    public async Task<bool> QuitarEtiquetaAsync(Guid asignacionId, CancellationToken ct)
    {
        var de = await _db.DirectorioEtiquetas.FirstOrDefaultAsync(x => x.Id == asignacionId, ct);
        if (de is null) return false;
        _db.DirectorioEtiquetas.Remove(de);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Mapa rol de unidad -> NOMBRE de la etiqueta base del Directorio. Se casa por nombre
    /// (no por codigo) porque el codigo puede variar entre semillas; el nombre es la llave de dedupe.</summary>
    private static readonly IReadOnlyDictionary<RolUnidadPersona, string> RolEtiquetaNombre =
        new Dictionary<RolUnidadPersona, string>
        {
            [RolUnidadPersona.Propietario] = "Propietario",
            [RolUnidadPersona.Residente] = "Residente",
            [RolUnidadPersona.Familiar] = "Familiar",
            [RolUnidadPersona.Arrendatario] = "Arrendatario",
            [RolUnidadPersona.Apoderado] = "Apoderado",
        };

    /// <summary>
    /// Idempotente: asegura que la persona/empresa vinculada a la copropiedad quede con la etiqueta
    /// base que corresponde a su rol en la unidad (Propietario -> "Propietario", etc.). Solo AGREGA la
    /// etiqueta del rol si falta; nunca quita otras. Respeta AplicaA (no pone una etiqueta de solo-persona
    /// a una empresa, ni viceversa). Pensado para llamarse al vincular una persona a una unidad
    /// (best-effort: quien la invoca la envuelve en try/catch para no romper el alta).
    /// </summary>
    public async Task AsegurarEtiquetaPorRolAsync(EntidadDirectorio tipo, Guid entidadId, RolUnidadPersona rol, CancellationToken ct)
    {
        if (entidadId == Guid.Empty) return;
        if (!RolEtiquetaNombre.TryGetValue(rol, out var nombre)) return;

        // Vinculo persona/empresa <-> copropiedad actual: es la fila que alimenta el Directorio.
        var vinculo = await _db.DirectorioVinculos.FirstOrDefaultAsync(v =>
            v.EntidadTipo == tipo && v.EntidadId == entidadId && v.Estado == EstadoVinculo.Activo, ct);
        if (vinculo is null) return;

        // Etiqueta de texto = nombre del rol. Solo AGREGA si falta (dedupe case/acento-insensible).
        await AgregarEtiquetasAsync(vinculo.Id, new[] { nombre }, ct);
    }

    // ============================ Contactos ============================

    public async Task<ContactoDto> AgregarContactoAsync(AgregarContactoRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Valor)) throw new InvalidOperationException("Valor de contacto obligatorio.");
        var c = new DirectorioContacto
        {
            EntidadTipo = req.EntidadTipo,
            EntidadId = req.EntidadId,
            Tipo = req.Tipo,
            SubtipoLabel = req.SubtipoLabel,
            Valor = req.Valor.Trim(),
            Ciudad = req.Ciudad,
            Departamento = req.Departamento,
            EsPrincipal = req.EsPrincipal,
            Visibilidad = req.Visibilidad,
            Activo = true
        };
        _db.DirectorioContactos.Add(c);
        await _db.SaveChangesAsync(ct);
        return new ContactoDto(c.Id, c.EntidadTipo, c.EntidadId, c.Tipo, c.SubtipoLabel,
            c.Valor, c.Ciudad, c.Departamento, c.EsPrincipal, c.Visibilidad, c.Activo);
    }

    public async Task<bool> EliminarContactoAsync(Guid contactoId, CancellationToken ct)
    {
        var c = await _db.DirectorioContactos.FirstOrDefaultAsync(x => x.Id == contactoId, ct);
        if (c is null) return false;
        _db.DirectorioContactos.Remove(c);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ============================ Helpers ============================

    /// <summary>
    /// Calcula el digito de verificacion DIAN para un NIT colombiano.
    /// Algoritmo DIAN: suma ponderada de los digitos (de derecha a izquierda) por pesos { 3, 7, 13, 17, 19, 23, 29, 37, 41, ... } modulo 11.
    /// </summary>
    public string CalcularDigitoVerificacionNit(string nit)
    {
        var n = (nit ?? "").Trim().Replace(".", "").Replace("-", "");
        if (string.IsNullOrEmpty(n) || !n.All(char.IsDigit))
            throw new InvalidOperationException("NIT invalido.");
        if (n.Length > PesosNit.Length) throw new InvalidOperationException("NIT invalido.");
        var suma = 0;
        for (int i = 0; i < n.Length; i++)
        {
            var digito = n[n.Length - 1 - i] - '0';   // de derecha a izquierda
            suma += digito * PesosNit[i];
        }
        var resto = suma % 11;
        var dv = resto > 1 ? 11 - resto : resto;
        return dv.ToString();
    }

    private PersonaDetalleDto ToPersonaDetalle(Persona p) =>
        new(p.Id, p.TipoDocumento, p.Documento, p.Nombres, p.Apellidos,
            p.Email, p.Telefono, _blob.ResolveUrl(p.FotoUrl), p.FechaNacimiento, p.Genero,
            p.AceptoTratamientoDatos, p.FechaAceptacionDatos,
            p.PerfilIncompleto, p.EstadoDirectorio);

    private EmpresaDetalleDto ToEmpresaDetalle(Empresa e) =>
        new(e.Id, e.Nit, e.DigitoVerificacion, e.RazonSocial, e.NombreComercial,
            e.Email, e.Telefono, e.Direccion,
            e.TipoEmpresa, e.SectorEconomico, e.RegimenTributario,
            e.SitioWeb, _blob.ResolveUrl(e.LogoUrl),
            e.RepresentanteLegalPersonaId,
            e.RepresentanteLegal is null ? null : $"{e.RepresentanteLegal.Nombres} {e.RepresentanteLegal.Apellidos}",
            e.PerfilIncompleto, e.EstadoDirectorio);

    private async Task<IReadOnlyList<VinculoDto>> GetVinculosAsync(EntidadDirectorio tipo, Guid entidadId, CancellationToken ct)
    {
        var vinculos = await _db.DirectorioVinculos
            .Where(v => v.EntidadTipo == tipo && v.EntidadId == entidadId)
            .OrderByDescending(v => v.Estado == EstadoVinculo.Activo).ThenByDescending(v => v.FechaDesde)
            .ToListAsync(ct);
        var result = new List<VinculoDto>();
        foreach (var v in vinculos)
            result.Add(await GetVinculoConEtiquetasAsync(v.Id, ct));
        return result;
    }

    private async Task<VinculoDto> GetVinculoConEtiquetasAsync(Guid vinculoId, CancellationToken ct)
    {
        var v = await _db.DirectorioVinculos.FirstAsync(x => x.Id == vinculoId, ct);
        var etiquetas = await _db.DirectorioEtiquetas
            .Where(de => de.VinculoId == vinculoId)
            .OrderBy(de => de.Valor)
            .Select(de => new EtiquetaAsignadaDto(de.Id, de.Valor))
            .ToListAsync(ct);

        string nombre = "(desconocido)";
        string? doc = null;
        if (v.EntidadTipo == EntidadDirectorio.Persona)
        {
            var p = await _db.Personas.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == v.EntidadId, ct);
            if (p is not null) { nombre = $"{p.Nombres} {p.Apellidos}"; doc = p.Documento; }
        }
        else
        {
            var e = await _db.Empresas.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == v.EntidadId, ct);
            if (e is not null) { nombre = e.RazonSocial; doc = e.Nit; }
        }

        return new VinculoDto(v.Id, v.EntidadTipo, v.EntidadId, nombre, doc,
            v.FechaDesde, v.FechaHasta, v.Estado, etiquetas);
    }

    private async Task<IReadOnlyList<ContactoDto>> GetContactosAsync(EntidadDirectorio tipo, Guid entidadId, CancellationToken ct)
    {
        return await _db.DirectorioContactos
            .Where(c => c.EntidadTipo == tipo && c.EntidadId == entidadId && c.Activo)
            .OrderByDescending(c => c.EsPrincipal).ThenBy(c => c.Tipo)
            .Select(c => new ContactoDto(c.Id, c.EntidadTipo, c.EntidadId, c.Tipo, c.SubtipoLabel,
                c.Valor, c.Ciudad, c.Departamento, c.EsPrincipal, c.Visibilidad, c.Activo))
            .ToListAsync(ct);
    }

    // ============================ Selector de personas ============================
    // El autocompletado busca en las copropiedades de la ORGANIZACION del usuario, no en
    // toda la plataforma. Persona es global (sin tenant_id ni RLS), asi que el acotamiento
    // tiene que ser explicito aqui: se parte de los vinculos de esos tenants y solo despues
    // se cruza contra Personas. Nunca al reves.

    public async Task<IReadOnlyList<PersonaCandidatoDto>> BuscarCandidatosAsync(string query, CancellationToken ct)
    {
        var q = (query ?? "").Trim();
        // Minimo 3 caracteres: evita que alguien enumere el directorio letra por letra.
        if (q.Length < 3) return Array.Empty<PersonaCandidatoDto>();

        var tenantActual = _tenantContext.CurrentTenantId;
        if (tenantActual is null) return Array.Empty<PersonaCandidatoDto>();

        // Se consulta por la funcion SECURITY DEFINER y no por EF: directorio_vinculos esta
        // bajo RLS y el rol de la app no puede saltarla, asi que desde EF una busqueda
        // cross-copropiedad siempre saldria vacia. El tenant sale del contexto del servidor,
        // NUNCA de la peticion: es lo unico que acota el alcance de la funcion.
        var filas = new List<(Guid PersonaId, string Nombres, string Apellidos, int TipoDoc, string Documento, Guid TenantId, string TenantNombre)>();

        var conn = _db.Database.GetDbConnection();
        var abiertaAqui = conn.State != System.Data.ConnectionState.Open;
        if (abiertaAqui) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT persona_id, nombres, apellidos, tipo_documento, documento, tenant_id, tenant_nombre " +
                "FROM buscar_personas_organizacion(@p_tenant_id, @p_query)";

            var pTenant = cmd.CreateParameter();
            pTenant.ParameterName = "@p_tenant_id";
            pTenant.Value = tenantActual.Value;
            cmd.Parameters.Add(pTenant);

            var pQuery = cmd.CreateParameter();
            pQuery.ParameterName = "@p_query";
            pQuery.Value = q;
            cmd.Parameters.Add(pQuery);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                filas.Add((
                    reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                    reader.GetInt32(3), reader.GetString(4),
                    reader.GetGuid(5), reader.GetString(6)));
            }
        }
        finally
        {
            if (abiertaAqui) await conn.CloseAsync();
        }

        // Una persona puede venir repetida (una fila por copropiedad donde esta vinculada).
        var personas = filas
            .GroupBy(f => f.PersonaId)
            .Select(g =>
            {
                var f = g.First();
                var tenants = g.Select(x => x.TenantId).Distinct().ToList();
                return new PersonaCandidatoDto(
                    f.PersonaId,
                    $"{f.Nombres} {f.Apellidos}".Trim(),
                    (TipoDocumento)f.TipoDoc,
                    Enmascarar(f.Documento),
                    tenants.Contains(tenantActual.Value),
                    g.Where(x => x.TenantId != tenantActual.Value)
                     .Select(x => x.TenantNombre).Distinct().ToList(),
                    EntidadDirectorio.Persona);
            });

        // Mismo autocompletado, tambien sobre empresas (dueno/tercero juridico). Se mezclan en
        // una sola lista; el candidato lleva EntidadTipo para que el selector sepa que eligio.
        var empresas = await BuscarEmpresasCandidatasAsync(q, tenantActual.Value, ct);

        return personas.Concat(empresas)
            .OrderByDescending(c => c.EnEstaCopropiedad)   // lo de casa primero
            .ThenBy(c => c.NombreCompleto)
            .Take(20)
            .ToList();
    }

    /// <summary>
    /// Empresas de la organizacion que coinciden con la busqueda. Mismo molde SECURITY DEFINER que
    /// personas: directorio_vinculos esta bajo RLS y desde EF una busqueda cross-copropiedad saldria
    /// vacia. El resultado se moldea como PersonaCandidatoDto con EntidadTipo = Empresa.
    /// </summary>
    private async Task<List<PersonaCandidatoDto>> BuscarEmpresasCandidatasAsync(string q, Guid tenantActual, CancellationToken ct)
    {
        var filas = new List<(Guid EmpresaId, string RazonSocial, string Nit, Guid TenantId, string TenantNombre)>();

        var conn = _db.Database.GetDbConnection();
        var abiertaAqui = conn.State != System.Data.ConnectionState.Open;
        if (abiertaAqui) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                "SELECT empresa_id, razon_social, nit, tenant_id, tenant_nombre " +
                "FROM buscar_empresas_organizacion(@p_tenant_id, @p_query)";

            var pTenant = cmd.CreateParameter();
            pTenant.ParameterName = "@p_tenant_id";
            pTenant.Value = tenantActual;
            cmd.Parameters.Add(pTenant);

            var pQuery = cmd.CreateParameter();
            pQuery.ParameterName = "@p_query";
            pQuery.Value = q;
            cmd.Parameters.Add(pQuery);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                filas.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                           reader.GetGuid(3), reader.GetString(4)));
            }
        }
        finally
        {
            if (abiertaAqui) await conn.CloseAsync();
        }

        return filas
            .GroupBy(f => f.EmpresaId)
            .Select(g =>
            {
                var f = g.First();
                var tenants = g.Select(x => x.TenantId).Distinct().ToList();
                return new PersonaCandidatoDto(
                    f.EmpresaId,
                    f.RazonSocial,
                    TipoDocumento.NIT,
                    Enmascarar(f.Nit),
                    tenants.Contains(tenantActual),
                    g.Where(x => x.TenantId != tenantActual).Select(x => x.TenantNombre).Distinct().ToList(),
                    EntidadDirectorio.Empresa);
            })
            .ToList();
    }

    public async Task<bool> VincularCandidatoEmpresaAsync(Guid empresaId, CancellationToken ct)
    {
        var tenantActual = _tenantContext.CurrentTenantId;
        if (tenantActual is null) return false;

        var empresa = await _db.Empresas.AsNoTracking().IgnoreQueryFilters()
            .Where(e => e.Id == empresaId).Select(e => new { e.RazonSocial }).FirstOrDefaultAsync(ct);
        if (empresa is null) throw new InvalidOperationException("Esa empresa no existe.");

        // Solo se traen empresas que ya esten en la organizacion (mismo criterio que personas).
        var candidatas = await BuscarEmpresasCandidatasAsync(empresa.RazonSocial, tenantActual.Value, ct);
        if (!candidatas.Any(c => c.PersonaId == empresaId))
            throw new InvalidOperationException("Esa empresa no pertenece a tu organizacion.");

        await VinculoDirectorio.AsegurarEmpresaAsync(_db, _tenantContext, empresaId, ct);
        return true;
    }

    // ============================ Contactos rapidos (globales) ============================

    public async Task<IReadOnlyList<ContactoRapidoDto>> ObtenerContactosRapidosAsync(EntidadDirectorio tipo, Guid entidadId, CancellationToken ct)
    {
        // S-08b: los contactos (email/telefono/direccion) son PII global; solo se exponen si la entidad
        // tiene vinculo ACTIVO en el tenant actual.
        if (!await TieneVinculoEnTenantAsync(tipo, entidadId, ct)) return Array.Empty<ContactoRapidoDto>();
        // DirectorioContacto es global (sin RLS ni filtro por tenant): se lee por (tipo, id).
        return await _db.DirectorioContactos.AsNoTracking()
            .Where(c => c.EntidadTipo == tipo && c.EntidadId == entidadId && c.Activo &&
                        (c.Tipo == TipoContacto.Email || c.Tipo == TipoContacto.Telefono || c.Tipo == TipoContacto.Direccion))
            .OrderBy(c => c.Tipo).ThenByDescending(c => c.EsPrincipal)
            .Select(c => new ContactoRapidoDto(c.Tipo, c.Valor, c.SubtipoLabel, c.Ciudad, c.EsPrincipal))
            .ToListAsync(ct);
    }

    public async Task ReemplazarContactosAsync(ReemplazarContactosRequest req, CancellationToken ct)
    {
        var existe = req.EntidadTipo == EntidadDirectorio.Persona
            ? await _db.Personas.IgnoreQueryFilters().AnyAsync(p => p.Id == req.EntidadId, ct)
            : await _db.Empresas.IgnoreQueryFilters().AnyAsync(e => e.Id == req.EntidadId, ct);
        if (!existe) throw new InvalidOperationException("La entidad de contacto no existe.");

        await PersistirContactosAsync(req.EntidadTipo, req.EntidadId, req.Contactos, reemplazar: true, ct);
    }

    /// <summary>
    /// Escribe la lista de contactos ricos (email/telefono/direccion) y sincroniza el
    /// Email/Telefono/Direccion "principal" denormalizado de la persona/empresa. Con reemplazar=true
    /// borra primero los del mismo tipo (edicion en bloque desde la ficha); con false solo agrega.
    /// </summary>
    private async Task PersistirContactosAsync(
        EntidadDirectorio tipo, Guid entidadId, IReadOnlyList<ContactoRapidoDto> contactos, bool reemplazar, CancellationToken ct)
    {
        var tiposGestionados = new[] { TipoContacto.Email, TipoContacto.Telefono, TipoContacto.Direccion };

        if (reemplazar)
        {
            var previos = await _db.DirectorioContactos
                .Where(c => c.EntidadTipo == tipo && c.EntidadId == entidadId && tiposGestionados.Contains(c.Tipo))
                .ToListAsync(ct);
            _db.DirectorioContactos.RemoveRange(previos);
        }

        var limpios = (contactos ?? Array.Empty<ContactoRapidoDto>())
            .Where(c => tiposGestionados.Contains(c.Tipo) && !string.IsNullOrWhiteSpace(c.Valor))
            .ToList();

        foreach (var c in limpios)
        {
            _db.DirectorioContactos.Add(new DirectorioContacto
            {
                EntidadTipo = tipo,
                EntidadId = entidadId,
                Tipo = c.Tipo,
                SubtipoLabel = string.IsNullOrWhiteSpace(c.Etiqueta) ? null : c.Etiqueta.Trim(),
                Valor = c.Valor.Trim(),
                Ciudad = string.IsNullOrWhiteSpace(c.Ciudad) ? null : c.Ciudad.Trim(),
                EsPrincipal = c.Principal,
                Visibilidad = VisibilidadContacto.Plataforma,   // global: visible donde aparezca la entidad
                Activo = true
            });
        }

        // Principal por tipo: el marcado, o el primero como respaldo.
        string? PrincipalDe(TipoContacto t) =>
            limpios.FirstOrDefault(x => x.Tipo == t && x.Principal)?.Valor
            ?? limpios.FirstOrDefault(x => x.Tipo == t)?.Valor;

        if (tipo == EntidadDirectorio.Persona)
        {
            var p = await _db.Personas.FirstOrDefaultAsync(x => x.Id == entidadId, ct);
            if (p is not null)
            {
                var email = PrincipalDe(TipoContacto.Email)?.Trim();
                if (!string.IsNullOrEmpty(email) && !string.Equals(email, p.Email, StringComparison.OrdinalIgnoreCase))
                {
                    if (await _db.Personas.AnyAsync(x => x.Id != p.Id && x.Email == email, ct))
                        throw new InvalidOperationException("El correo principal ya esta en uso por otra persona.");
                    p.Email = email;
                }
                var tel = PrincipalDe(TipoContacto.Telefono)?.Trim();
                if (!string.IsNullOrEmpty(tel)) p.Telefono = tel;
            }
        }
        else
        {
            var e = await _db.Empresas.FirstOrDefaultAsync(x => x.Id == entidadId, ct);
            if (e is not null)
            {
                var email = PrincipalDe(TipoContacto.Email)?.Trim();
                if (!string.IsNullOrEmpty(email)) e.Email = email;
                var tel = PrincipalDe(TipoContacto.Telefono)?.Trim();
                if (!string.IsNullOrEmpty(tel)) e.Telefono = tel;
                var dir = PrincipalDe(TipoContacto.Direccion)?.Trim();
                if (!string.IsNullOrEmpty(dir)) e.Direccion = dir;
            }
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task<bool> VincularCandidatoAsync(Guid personaId, CancellationToken ct)
    {
        var tenantActual = _tenantContext.CurrentTenantId;
        if (tenantActual is null) return false;

        // Solo se puede traer gente que ya este en la organizacion. Se comprueba con la misma
        // funcion acotada: sin esto, el endpoint permitiria vincular cualquier persona de la
        // plataforma con solo conocer su id.
        var persona = await _db.Personas.AsNoTracking().IgnoreQueryFilters()
            .Where(p => p.Id == personaId)
            .Select(p => new { p.Documento })
            .FirstOrDefaultAsync(ct);
        if (persona is null) throw new InvalidOperationException("Esa persona no existe.");

        var candidatos = await BuscarCandidatosAsync(persona.Documento, ct);
        if (!candidatos.Any(c => c.PersonaId == personaId))
            throw new InvalidOperationException("Esa persona no pertenece a tu organizacion.");

        await VinculoDirectorio.AsegurarPersonaAsync(_db, _tenantContext, personaId, ct);
        return true;
    }

    /// <summary>
    /// Copropiedades activas de la organizacion duena del tenant dado. Si la copropiedad no
    /// tiene organizacion, el alcance se reduce a ella misma (nunca se amplia).
    /// </summary>
    private async Task<List<Guid>> TenantsDeLaOrganizacionAsync(Guid tenantId, CancellationToken ct)
    {
        var orgId = await _db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId).Select(t => t.OrganizacionId).FirstOrDefaultAsync(ct);
        if (orgId is null) return new List<Guid> { tenantId };

        return await _db.Tenants.AsNoTracking()
            .Where(t => t.OrganizacionId == orgId && t.Estado == EstadoCopropiedad.Activa)
            .Select(t => t.Id).ToListAsync(ct);
    }

    /// <summary>Deja visibles solo los ultimos 4 digitos: basta para desambiguar homonimos.</summary>
    private static string Enmascarar(string? documento)
    {
        var d = (documento ?? "").Trim();
        if (d.Length <= 4) return d;
        return new string('*', Math.Min(4, d.Length - 4)) + d[^4..];
    }

    // ============================ Adjuntos (documentos de la identidad) ============================
    // GLOBAL como los contactos: el documento viaja con la persona/empresa entre copropiedades.

    public async Task<IReadOnlyList<DirectorioAdjuntoDto>> ListarAdjuntosAsync(EntidadDirectorio tipo, Guid entidadId, CancellationToken ct)
        => await _db.DirectorioAdjuntos.AsNoTracking()
            .Where(a => a.EntidadTipo == tipo && a.EntidadId == entidadId)
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new DirectorioAdjuntoDto(a.Id, a.Nombre, a.Url, a.ContentType, a.TamanoBytes, a.CreatedAt))
            .ToListAsync(ct);

    public async Task<DirectorioAdjuntoDto> AgregarAdjuntoAsync(EntidadDirectorio tipo, Guid entidadId, string nombreArchivo, string? contentType, long tamanoBytes, Stream contenido, CancellationToken ct)
    {
        var ext = Path.GetExtension(nombreArchivo);
        var key = $"directorio/{tipo.ToString().ToLowerInvariant()}/{entidadId:N}/docs/{Guid.NewGuid():N}{ext}";
        var url = await _blob.UploadAsync(key, contenido, string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType!, ct);

        var adj = new DirectorioAdjunto
        {
            Id = Guid.NewGuid(),
            EntidadTipo = tipo,
            EntidadId = entidadId,
            Nombre = nombreArchivo.Trim(),
            Url = url,
            ContentType = contentType,
            TamanoBytes = tamanoBytes,
            CreatedAt = DateTimeOffset.UtcNow
        };
        _db.DirectorioAdjuntos.Add(adj);
        await _db.SaveChangesAsync(ct);
        return new DirectorioAdjuntoDto(adj.Id, adj.Nombre, adj.Url, adj.ContentType, adj.TamanoBytes, adj.CreatedAt);
    }

    public async Task<bool> EliminarAdjuntoAsync(Guid adjuntoId, CancellationToken ct)
    {
        var adj = await _db.DirectorioAdjuntos.FirstOrDefaultAsync(a => a.Id == adjuntoId, ct);
        if (adj is null) return false;
        _db.DirectorioAdjuntos.Remove(adj);
        await _db.SaveChangesAsync(ct);
        return true;
    }
}
