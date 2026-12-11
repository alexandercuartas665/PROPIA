using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Documentos;
using Propia.Application.Pqrsd;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.Pqrsd;

// Particion de PqrsdService por area (clase parcial: comparte _db/_tenantContext/_http/_noti/_tareas/_membrete
// y los helpers transversales del archivo principal). Mismo comportamiento.
public partial class PqrsdService
{
    // Formulario publico sin login y seguimiento publico (link compartible).
    // ===================== Formulario publico (sin login) =====================

    /// <summary>Fija el tenant en el contexto y reabre la conexion para que el interceptor aplique app.tenant_id (patron de escrituras publicas).</summary>
    private async Task ActivarTenantPublicoAsync(Guid tenantId)
    {
        _tenantContext.SetTenant(tenantId);
        await _db.Database.CloseConnectionAsync();
    }

    public async Task<PqrsdPublicoConfigDto?> GetConfigPublicoAsync(Guid tenantId, CancellationToken ct)
    {
        // Tenants es entidad global: se puede leer el branding sin tenant en sesion.
        var tenant = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || tenant.Estado != EstadoCopropiedad.Activa) return null;

        await ActivarTenantPublicoAsync(tenantId);
        await AsegurarCatalogoBaseAsync(ct);   // siembra tipos/categorias si el modulo nunca se abrio en esta copropiedad

        var tipos = await _db.PqrsdTipos.AsNoTracking()
            .Where(t => t.Activo)
            .OrderBy(t => t.Orden).ThenBy(t => t.Nombre)
            .Select(t => new PqrsdTipoPublicoDto(t.Id, t.Nombre, t.DiasHabiles, t.Legal == TipoPqrsd.Denuncia))
            .ToListAsync(ct);

        var cats = await _db.PqrsdCategorias.AsNoTracking()
            .Where(c => c.Activa)
            .OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
            .Select(c => new PqrsdCategoriaPublicaDto(c.Id, c.Nombre))
            .ToListAsync(ct);

        // Toggles de campos opcionales del formulario + textos de encabezado/pie (default: todo visible).
        var fcfg = await _db.PqrsdFormularioPublicoConfigs.AsNoTracking().FirstOrDefaultAsync(ct);

        // Campos dinamicos marcados para pedirse en el formulario publico (en su orden).
        var camposPub = await _db.PqrsdCampos.AsNoTracking()
            .Where(c => c.Activo && c.MostrarEnPublico
                && c.Tipo != TipoCampoTablero.Formula && c.Tipo != TipoCampoTablero.Total && c.Tipo != TipoCampoTablero.Separador
                && c.Tipo != TipoCampoTablero.Usuario && c.Tipo != TipoCampoTablero.Directorio)
            .OrderBy(c => c.Orden).ThenBy(c => c.Label)
            .Select(c => new PqrsdCampoPublicoDto(c.Id, c.Label, c.Tipo, c.Opciones, c.Requerido, c.Descripcion))
            .ToListAsync(ct);

        // Orden del formulario: fijos + campos propios ("c:<guid>") intercalados; sin los fijos ocultos
        // (apellidos/tipoDoc; torre/correo/telefono van por sus Mostrar*). Los campos propios publicos que no
        // esten en el orden los pinta la pagina al final.
        var (ordenForm, ocultosForm) = ParseFormularioPublicoJson(fcfg?.OrdenCamposFijosJson);
        var ordenPublico = ordenForm.Where(k => !ocultosForm.Contains(k)).ToList();

        // LogoUrl se guarda RELATIVA al mismo origen (convencion host unificado): la pagina publica la usa tal cual.
        return new PqrsdPublicoConfigDto(tenant.Nombre, tenant.LogoUrl, tipos, cats,
            fcfg?.MostrarTorre ?? true, fcfg?.MostrarCorreo ?? true, fcfg?.MostrarTelefono ?? true,
            fcfg?.EncabezadoTexto, fcfg?.PieTexto, camposPub,
            ordenPublico);
    }

    // ===================== Seguimiento publico (link compartible con el radicador) =====================

    public async Task<bool> SetAdjuntoCompartidoAsync(Guid expedienteId, Guid adjuntoId, bool compartido, CancellationToken ct)
    {
        var adj = await _db.PqrsdAdjuntos
            .FirstOrDefaultAsync(a => a.Id == adjuntoId && a.ExpedienteId == expedienteId, ct);
        if (adj is null) return false;
        adj.Compartido = compartido;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<Guid?> RegenerarShareTokenAsync(Guid expedienteId, CancellationToken ct)
    {
        var exp = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == expedienteId, ct);
        if (exp is null) return null;
        exp.ShareToken = Guid.NewGuid();
        exp.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return exp.ShareToken;
    }

    public async Task<Guid?> ObtenerOCrearShareTokenAsync(Guid expedienteId, CancellationToken ct)
    {
        var exp = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.Id == expedienteId, ct);
        if (exp is null) return null;
        if (exp.ShareToken is null)
        {
            exp.ShareToken = Guid.NewGuid();
            await _db.SaveChangesAsync(ct);
        }
        return exp.ShareToken;
    }

    public async Task<PqrsdSeguimientoPublicoDto?> GetSeguimientoPublicoAsync(Guid tenantId, Guid token, CancellationToken ct)
    {
        // Tenants es entidad global: se lee el branding sin tenant en sesion.
        var tenant = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || tenant.Estado != EstadoCopropiedad.Activa) return null;

        await ActivarTenantPublicoAsync(tenantId);

        var exp = await _db.PqrsdExpedientes.AsNoTracking()
            .Include(e => e.Categoria)
            .Include(e => e.TipoConfig)
            .Include(e => e.EstadoColumna)
            .Include(e => e.Adjuntos)
            .FirstOrDefaultAsync(e => e.ShareToken == token, ct);
        if (exp is null) return null;

        var tipoNombre = exp.TipoConfig?.Nombre ?? exp.Tipo.ToString();
        var estadoNombre = exp.EstadoColumna?.Nombre ?? exp.Estado.ToString();

        // Lo de una respuesta en borrador (incluido su PDF oficial) no se publica hasta que se envia.
        var sinEnviar = (await _db.PqrsdRespuestas.AsNoTracking()
            .Where(r => r.ExpedienteId == exp.Id && !r.Enviada).Select(r => r.Id).ToListAsync(ct)).ToHashSet();
        var adjuntos = exp.Adjuntos
            .Where(a => a.Compartido && !(a.RespuestaId is Guid rid && sinEnviar.Contains(rid)))
            .OrderBy(a => a.CreatedAt)
            .Select(a => new PqrsdSeguimientoAdjuntoDto(a.Id, a.NombreArchivo, a.TipoMime, a.TamanioBytes, a.UrlStorage, a.CreatedAt))
            .ToList();
        adjuntos.AddRange(await DocumentosCompartidosAsync(exp, ct));

        // Respuestas enviadas al radicador (las "correo" ya enviadas), con su radicado propio.
        // El cuerpo se saneo al guardarse (S-19), asi que es seguro mostrarlo en el link publico.
        var respuestas = await _db.PqrsdRespuestas.AsNoTracking()
            .Where(r => r.ExpedienteId == exp.Id && r.Enviada && !r.Archivada)
            .OrderBy(r => r.EnviadaAt)
            .Select(r => new PqrsdSeguimientoRespuestaDto(r.NumeroRadicado, r.Asunto, r.CuerpoHtml, r.EnviadaAt ?? r.CreatedAt))
            .ToListAsync(ct);

        return new PqrsdSeguimientoPublicoDto(
            tenant.Nombre, tenant.LogoUrl,
            exp.NumeroRadicado, tipoNombre, exp.Categoria?.Nombre ?? "-", estadoNombre,
            exp.CreatedAt, exp.RespuestaAdmin, exp.RespuestaAdminAt, adjuntos,
            exp.Descripcion, respuestas,
            exp.Estado is EstadoPqrsd.Recibida or EstadoPqrsd.EnGestion ? exp.FechaVencimiento : null,
            SigueAbierto(exp));
    }

    // Documentos que el solicitante puede enviar desde su link a lo largo del caso.
    private const int MaxArchivosDelSolicitante = 10;

    private static bool SigueAbierto(PqrsdExpediente e)
        => !e.Archivado && e.Estado is not (EstadoPqrsd.Cerrada or EstadoPqrsd.ViaInternaAgotada);

    public async Task<Guid?> SubirDesdeSeguimientoAsync(Guid tenantId, Guid token, string nombreArchivo, string tipoMime,
        long tamanio, Stream contenido, CancellationToken ct)
    {
        var tenant = await _db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || tenant.Estado != EstadoCopropiedad.Activa || _storage is null) return null;
        await ActivarTenantPublicoAsync(tenantId);

        var exp = await _db.PqrsdExpedientes.FirstOrDefaultAsync(e => e.ShareToken == token, ct);
        if (exp is null) return null;
        if (!SigueAbierto(exp)) throw new InvalidOperationException("Tu solicitud ya est\u00e1 cerrada: no se pueden enviar m\u00e1s documentos.");
        var yaEnviados = await _db.PqrsdAdjuntos.CountAsync(a => a.ExpedienteId == exp.Id && a.Texto == PqrsdReglas.EnviadoDesdeLink, ct);
        if (yaEnviados >= MaxArchivosDelSolicitante)
            throw new InvalidOperationException($"Ya enviaste {MaxArchivosDelSolicitante} documentos. Si necesitas mandar m\u00e1s, escr\u00edbele a la administraci\u00f3n.");

        var nombre = Path.GetFileName((nombreArchivo ?? "").Replace('\\', '/')).Trim();
        if (nombre.Length == 0) nombre = "documento";
        if (nombre.Length > 200) nombre = nombre[^200..];
        var key = $"tenants/{tenantId:N}/pqrsd/{exp.Id:N}/{Guid.NewGuid():N}{Path.GetExtension(nombre).ToLowerInvariant()}";
        var url = await _storage.UploadAsync(key, contenido, tipoMime, ct);
        _db.PqrsdAdjuntos.Add(new PqrsdAdjunto
        {
            ExpedienteId = exp.Id,
            NombreArchivo = nombre,
            TipoMime = tipoMime,
            TamanioBytes = tamanio,
            UrlStorage = url,
            SubidoPorUsuarioId = Guid.Empty,
            Texto = PqrsdReglas.EnviadoDesdeLink,
            Compartido = true
        });
        _db.PqrsdHistorialEstados.Add(new PqrsdHistorialEstado
        {
            ExpedienteId = exp.Id,
            EstadoAnterior = exp.Estado,
            EstadoNuevo = exp.Estado,
            ActorUsuarioId = null,
            Origen = OrigenCambioEstado.Sistema,
            Nota = $"El solicitante envi\u00f3 un documento desde su enlace: {nombre}"
        });
        exp.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        // Sin entidad de origen: el despachador descarta un segundo aviso del mismo caso.
        await NotificarAdminsTenantAsync("2.9", null, $"Documento nuevo en {exp.NumeroRadicado}",
            $"El solicitante envi\u00f3 {nombre} desde su enlace de seguimiento.", Domain.Enums.PrioridadNotificacion.Normal, ct);
        return exp.Id;
    }

    /// <summary>
    /// Documentos del expediente (modulo Documentos) que el solicitante puede ver en su link: los de las carpetas
    /// "Ve y sube" y "Solo lee". Nunca los de una carpeta interna (o dentro de una), los archivados, los que ya van como
    /// adjunto compartido, ni los anexos de una respuesta que aun no se ha enviado.
    /// </summary>
    private async Task<List<PqrsdSeguimientoAdjuntoDto>> DocumentosCompartidosAsync(PqrsdExpediente exp, CancellationToken ct)
    {
        var res = new List<PqrsdSeguimientoAdjuntoDto>();
        if (_storage is null) return res;
        var raizId = await _db.Folders.AsNoTracking()
            .Where(f => f.OrigenTipo == ExpedienteReglas.OrigenPqrsd && f.OrigenId == exp.Id)
            .Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
        if (raizId is null) return res;

        // Carpetas visibles: se baja desde la raiz del expediente heredando el permiso; una interna corta la rama.
        var visibles = new List<Guid>();
        var nivel = new List<(Guid Id, RolVistaFolder? Rol)> { (raizId.Value, null) };
        while (nivel.Count > 0)
        {
            visibles.AddRange(nivel.Where(n => n.Rol is RolVistaFolder.Escritura or RolVistaFolder.Lectura).Select(n => n.Id));
            var padres = nivel.ToDictionary(n => n.Id, n => n.Rol);
            var idsPadre = padres.Keys.ToList();
            var hijos = await _db.Folders.AsNoTracking()
                .Where(f => f.ParentId != null && idsPadre.Contains(f.ParentId.Value))
                .Select(f => new { f.Id, Padre = f.ParentId!.Value, f.RolVista }).ToListAsync(ct);
            nivel = hijos.Select(h => (h.Id, Rol: h.RolVista ?? padres[h.Padre]))
                .Where(h => ExpedienteReglas.PuedeVer(h.Rol, true)).ToList();
        }
        if (visibles.Count == 0) return res;

        var docs = await _db.FolderDocumentos.AsNoTracking()
            .Where(d => visibles.Contains(d.FolderId) && !d.Archivado && d.ArchivoUrl != null)
            .OrderBy(d => d.CreatedAt)
            .Select(d => new { d.Id, d.Nombre, d.ArchivoUrl, d.ArchivoNombre, d.ArchivoMime, d.ArchivoTamano, d.CreatedAt })
            .ToListAsync(ct);

        var enviadas = (await _db.PqrsdRespuestas.AsNoTracking()
            .Where(r => r.ExpedienteId == exp.Id && r.Enviada && !r.Archivada).Select(r => r.Id).ToListAsync(ct)).ToHashSet();
        var omitir = exp.Adjuntos
            .Where(a => a.Compartido || (a.RespuestaId is Guid rid && !enviadas.Contains(rid)))
            .Select(a => PqrsdExpedienteDocumentosService.KeyDeUrl(a.UrlStorage))
            .Where(k => k is not null).ToHashSet(StringComparer.Ordinal);

        foreach (var d in docs)
        {
            if (omitir.Contains(d.ArchivoUrl)) continue;
            // La charla interna del canal (las guardadas antes del arreglo quedaron en "Soportes del solicitante").
            if (d.Nombre.StartsWith("Conversaci\u00f3n del canal \u00ab", StringComparison.Ordinal)) continue;
            // La carta oficial de respuesta ya se lee en el link (texto + PDF de la respuesta): no se repite.
            if ((d.ArchivoNombre ?? "").StartsWith("documento-oficial", StringComparison.OrdinalIgnoreCase)) continue;
            res.Add(new PqrsdSeguimientoAdjuntoDto(d.Id, d.ArchivoNombre ?? d.Nombre,
                d.ArchivoMime ?? "application/octet-stream", d.ArchivoTamano, _storage.GetPublicUrl(d.ArchivoUrl!), d.CreatedAt));
        }
        return res;
    }

}
