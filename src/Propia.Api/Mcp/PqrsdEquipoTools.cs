using System.ComponentModel;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Application.Common;
using Propia.Application.Pqrsd;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Api.Mcp;

/// <summary>
/// PQRSD para el EQUIPO de la copropiedad (Paty): radicar a nombre de un residente, asignar, cambiar de estado y dejar una
/// respuesta en borrador. Cada una pide el permiso de su pantalla y nunca corre por WhatsApp (ahi esta crear_pqr, que
/// radica a nombre del telefono real). Enviar la respuesta y cerrar el caso NO estan: los hace una persona en PQRSD.
/// En dry-run no se toca la base: estas acciones avisan a gente y RadicarAsync confirma su propia transaccion.
/// </summary>
[McpServerToolType]
public sealed class PqrsdEquipoTools
{
    [McpServerTool(Name = "pqrsd_radicar")]
    [Description("Radica una PQRSD a nombre de un propietario o residente (el equipo la recibio por telefono, en persona, etc.). Indica la unidad, el nombre del solicitante o ambos; si en la unidad hay varias personas, la herramienta las lista para preguntar cual es. No inventes el solicitante ni la descripcion. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> Radicar(
        IPqrsdService pqrsd, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Tipo en texto: Peticion, Queja, Reclamo, Sugerencia, Denuncia... Se resuelve contra el catalogo de la copropiedad.")] string tipo,
        [Description("Descripcion del caso con lo que dijo el usuario (20 a 2000 caracteres).")] string descripcion,
        CancellationToken ct,
        [Description("Unidad en texto libre (ej. 'A1-101').")] string? unidad = null,
        [Description("Nombre de quien hace la solicitud.")] string? solicitante = null,
        [Description("Categoria en texto (opcional). Si se omite se usa la predeterminada.")] string? categoria = null,
        [Description("Como llego: Telefonico, Presencial, CorreoElectronico, Fisico, WhatsApp, PortalWeb u Otro (opcional).")] MedioRecepcionPqrsd? medio = null,
        [Description("true = guardar la identidad del denunciante. Solo sirve para el tipo Denuncia.")] bool identidadReservada = false,
        [Description("Si true (por defecto) solo propone. Pasa false para radicar.")] bool dryRun = true)
    {
        if (await FaltaAsync(db, tenant, roles, http, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);

        var desc = (descripcion ?? "").Trim();
        if (desc.Length is < 20 or > 2000) return Fail(dryRun, "La descripcion debe tener entre 20 y 2000 caracteres. Pide mas detalle del caso.");

        var tipos = await pqrsd.ListarTiposAsync(false, ct);
        if (Uno(tipos, t => t.Nombre, tipo) is not { } tipoDto) return Fail(dryRun, $"No reconoci el tipo '{tipo}'. Disponibles: {string.Join(", ", tipos.Select(t => t.Nombre))}.");
        if (identidadReservada && tipoDto.Legal != TipoPqrsd.Denuncia) return Fail(dryRun, "La identidad solo se puede reservar en las denuncias.");

        var categorias = (await pqrsd.ListarCategoriasAsync(ct)).Where(c => c.Activa).ToList();
        var cat = string.IsNullOrWhiteSpace(categoria) ? categorias.FirstOrDefault(c => c.EsPredeterminada) ?? categorias.FirstOrDefault() : Uno(categorias, c => c.Nombre, categoria);
        if (cat is null) return Fail(dryRun, $"No reconoci la categoria '{categoria}'. Disponibles: {string.Join(", ", categorias.Select(c => c.Nombre))}.");

        // Solicitante: siempre alguien vinculado a una unidad de ESTA copropiedad (personas es global).
        AgentContactoHelper.UnidadResuelta? uni = null;
        if (!string.IsNullOrWhiteSpace(unidad))
        {
            uni = AgentContactoHelper.ResolverUnidad(await AgentContactoHelper.CargarUnidadesAsync(db, ct), unidad);
            if (uni is null) return Fail(dryRun, $"No encontre una unidad que corresponda solo a '{unidad}'. Buscala con micopropiedad_listar_unidades y pregunta cual es.");
        }
        if (uni is null && string.IsNullOrWhiteSpace(solicitante)) return Fail(dryRun, "Falta la unidad o el nombre de quien hace la solicitud. Preguntalo.");

        var vinculos = await (
            from v in db.UnidadPersonas.AsNoTracking()
            join p in db.Personas.AsNoTracking() on v.PersonaId equals p.Id
            join u in db.UnidadesPrivadas.AsNoTracking() on v.UnidadId equals u.Id
            where v.Activo && (uni == null || v.UnidadId == uni.Id)
            select new { p.Id, Nombre = (p.Nombres + " " + p.Apellidos).Trim(), v.Rol, v.UnidadId, u.Numero }).ToListAsync(ct);
        var candidatos = vinculos.Where(v => string.IsNullOrWhiteSpace(solicitante) || Coincide(v.Nombre, solicitante)).ToList();
        var gente = candidatos.GroupBy(v => v.Id).ToList();
        if (gente.Count == 0)
            return Fail(dryRun, string.IsNullOrWhiteSpace(solicitante)
                ? $"La unidad {uni!.Label} no tiene propietarios ni residentes registrados. Hay que vincular a la persona en Mi Copropiedad > Unidades antes de radicar a su nombre."
                : $"No encontre a '{solicitante}' entre los propietarios y residentes{(uni is null ? "" : $" de la unidad {uni.Label}")}. Confirma el nombre o la unidad.");
        if (gente.Count > 1)
            return Fail(dryRun, $"Hay {gente.Count} personas posibles: {string.Join("; ", gente.Take(6).Select(g => $"{g.First().Nombre} ({g.First().Rol}, unidad {g.First().Numero})"))}. Pregunta a nombre de quien se radica.");
        var persona = gente[0].First();
        // Sin unidad dicha, se toma la suya solo si tiene una.
        var unidades = gente[0].Select(v => (v.UnidadId, v.Numero)).Distinct().ToList();
        Guid? unidadId = uni?.Id ?? (unidades.Count == 1 ? unidades[0].UnidadId : null);
        var unidadTxt = uni?.Label ?? (unidades.Count == 1 ? unidades[0].Numero : null);

        if (dryRun)
            return Propuesta($"Propuesta (aun sin radicar): {tipoDto.Nombre}, categoria {cat.Nombre}, a nombre de {persona.Nombre}, unidad {unidadTxt ?? "sin unidad"}, plazo {tipoDto.DiasHabiles} dias habiles.",
                "al confirmar, el sistema le avisa el radicado al solicitante por sus canales y a los administradores.",
                new { tipo = tipoDto.Nombre, categoria = cat.Nombre, solicitante = persona.Nombre, unidad = unidadTxt, medio = medio?.ToString(), identidadReservada, descripcion = desc });
        try
        {
            await pqrsd.ValidarSolicitanteAsync(persona.Id, ct);
            var det = await pqrsd.RadicarAsync(new RadicarPqrsdRequest(tipoDto.Legal, cat.Id, desc, identidadReservada, null, unidadId, persona.Id, null, tipoDto.Id, medio), ct);
            return Hecho($"PQRSD radicada: {det.NumeroRadicado}, vence el {det.FechaVencimiento:yyyy-MM-dd} ({det.DiasHastaVencimiento} dias habiles). El sistema le avisa al solicitante.",
                new { radicado = det.NumeroRadicado, vence = det.FechaVencimiento.ToString("yyyy-MM-dd") });
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, $"No se pudo radicar: {ex.Message}"); }
    }

    [McpServerTool(Name = "pqrsd_asignar")]
    [Description("Asigna o cambia el responsable de una PQRSD. Solo sirven usuarios de la copropiedad con acceso al modulo PQRSD. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> Asignar(
        IPqrsdService pqrsd, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Numero de radicado.")] string radicado,
        [Description("Nombre del responsable, o 'yo' para el usuario que pregunta.")] string responsable,
        CancellationToken ct,
        [Description("Si true (por defecto) solo propone. Pasa false para asignar.")] bool dryRun = true)
    {
        if (await FaltaAsync(db, tenant, roles, http, AccionPermiso.Editar, ct) is { } falta) return Fail(dryRun, falta);
        var (caso, error) = await CasoAbiertoAsync(pqrsd, db, radicado, ct);
        if (caso is null) return Fail(dryRun, error!);

        var posibles = (await pqrsd.ListarResponsablesAsync(ct)).Where(r => r.TieneAcceso).ToList();
        var yo = Norm(responsable) is "yo" or "mi" or "ami" && Guid.TryParse(http.HttpContext?.User.FindFirst("persona_id")?.Value, out var mio) ? mio : (Guid?)null;
        var elegidos = yo is { } y ? posibles.Where(r => r.PersonaId == y).ToList() : posibles.Where(r => Coincide(r.NombreCompleto, responsable)).ToList();
        if (elegidos.Count != 1)
            return Fail(dryRun, $"{(elegidos.Count == 0 ? $"No encontre a '{responsable}' entre quienes pueden atender PQRSD" : $"'{responsable}' corresponde a varias personas")}. Opciones: {string.Join(", ", (elegidos.Count > 1 ? elegidos : posibles).Take(10).Select(r => r.NombreCompleto))}.");
        var r = elegidos[0];
        if (caso.AsignadoPersonaId == r.PersonaId) return Fail(dryRun, $"{r.NombreCompleto} ya es responsable de {caso.NumeroRadicado}.");

        if (dryRun)
            return Propuesta($"Propuesta (aun sin guardar): {caso.NumeroRadicado}, responsable {caso.AsignadoNombre ?? "sin asignar"} -> {r.NombreCompleto}.", $"al confirmar, el sistema le avisa a {r.NombreCompleto}.",
                new { radicado = caso.NumeroRadicado, antes = caso.AsignadoNombre, responsable = r.NombreCompleto });
        try
        {
            // UnidadPrivadaId va siempre: null la borraria (con identidad reservada llega null y el servicio no la toca).
            await pqrsd.ActualizarExpedienteAsync(caso.Id, new ActualizarExpedienteRequest(caso.UnidadPrivadaId, null, null, null, r.PersonaId), ct);
            return Hecho($"{caso.NumeroRadicado} quedo a cargo de {r.NombreCompleto}.", new { radicado = caso.NumeroRadicado, responsable = r.NombreCompleto });
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, ex.Message); }
    }

    [McpServerTool(Name = "pqrsd_cambiar_estado")]
    [Description("Mueve una PQRSD abierta a otro estado del tablero (por ejemplo, En gestion). NO sirve para marcarla respondida, cerrarla ni reabrirla: eso lo hace una persona en el modulo PQRSD, con su respuesta. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> CambiarEstado(
        IPqrsdService pqrsd, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Numero de radicado.")] string radicado,
        [Description("Nombre del estado al que pasa.")] string estado,
        CancellationToken ct,
        [Description("Si true (por defecto) solo propone. Pasa false para cambiarlo.")] bool dryRun = true)
    {
        if (await FaltaAsync(db, tenant, roles, http, AccionPermiso.Editar, ct) is { } falta) return Fail(dryRun, falta);
        var (caso, error) = await CasoAbiertoAsync(pqrsd, db, radicado, ct);
        if (caso is null) return Fail(dryRun, error!);

        var todos = (await pqrsd.ListarEstadosAsync(ct)).Where(e => e.Activo).ToList();
        var libres = todos.Where(e => !e.EsTerminal && e.SemanticaLegal is null or EstadoPqrsd.Recibida or EstadoPqrsd.EnGestion).ToList();
        if (Uno(libres, e => e.Nombre, estado) is not { } destino)
            return Fail(dryRun, Uno(todos, e => e.Nombre, estado) is { } vetado
                ? $"Pasar a '{vetado.Nombre}' se hace en el modulo PQRSD: ahi se escribe la respuesta y se elige el motivo."
                : $"No reconoci el estado '{estado}'. Puedo pasarla a: {string.Join(", ", libres.Select(e => e.Nombre))}.");
        if (caso.EstadoId == destino.Id) return Fail(dryRun, $"{caso.NumeroRadicado} ya esta en {destino.Nombre}.");
        var antes = todos.FirstOrDefault(e => e.Id == caso.EstadoId)?.Nombre ?? caso.Estado.ToString();
        var avisa = destino.SemanticaLegal is { } sem && sem != caso.Estado;

        if (dryRun)
            return Propuesta($"Propuesta (aun sin guardar): {caso.NumeroRadicado}, de {antes} a {destino.Nombre}.", avisa ? "al confirmar, el sistema le avisa el cambio al solicitante." : null,
                new { radicado = caso.NumeroRadicado, antes, estado = destino.Nombre });
        try
        {
            await pqrsd.MoverAEstadoAsync(caso.Id, destino.Id, ct);
            return Hecho($"{caso.NumeroRadicado} paso de {antes} a {destino.Nombre}.{(avisa ? " El sistema le avisa al solicitante." : "")}", new { radicado = caso.NumeroRadicado, estado = destino.Nombre });
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, ex.Message); }
    }

    [McpServerTool(Name = "pqrsd_guardar_borrador")]
    [Description("Deja una respuesta EN BORRADOR en una PQRSD abierta, para que una persona la revise y la envie desde el modulo. NO la envia ni cambia el estado del caso. Consulta antes el caso con estado_pqr y escribe solo hechos que el usuario haya dado. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> GuardarBorrador(
        IPqrsdService pqrsd, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Numero de radicado.")] string radicado,
        [Description("Texto completo de la respuesta, en texto plano y con parrafos separados por una linea en blanco. Sin membrete, fecha ni numero de radicado: el documento ya los trae.")] string texto,
        CancellationToken ct,
        [Description("Asunto (opcional).")] string? asunto = null,
        [Description("Si true (por defecto) solo propone. Pasa false para guardar el borrador.")] bool dryRun = true)
    {
        if (await FaltaAsync(db, tenant, roles, http, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        var cuerpo = (texto ?? "").Trim();
        if (cuerpo.Length is < 20 or > 8000) return Fail(dryRun, "El texto de la respuesta debe tener entre 20 y 8000 caracteres.");
        var (caso, error) = await CasoAbiertoAsync(pqrsd, db, radicado, ct);
        if (caso is null) return Fail(dryRun, error!);
        var asu = string.IsNullOrWhiteSpace(asunto) ? $"Respuesta a su solicitud {caso.NumeroRadicado}" : asunto.Trim();
        if (asu.Length > 200) asu = asu[..200];

        if (dryRun)
            return Propuesta($"Propuesta (aun sin guardar): borrador de respuesta para {caso.NumeroRadicado}. Muestra al usuario el asunto y el texto completos.",
                "queda como borrador: nadie lo recibe hasta que una persona lo revise y lo envie en PQRSD.", new { radicado = caso.NumeroRadicado, asunto = asu, texto = cuerpo });
        var r = await pqrsd.CrearRespuestaBorradorAsync(caso.Id, new CrearRespuestaBorradorRequest(asu, AHtml(cuerpo)), ct);
        return r is null ? Fail(dryRun, "No se pudo guardar el borrador.")
            : Hecho($"Borrador guardado en {caso.NumeroRadicado}. Falta que una persona lo revise y lo envie en el modulo PQRSD, pestana Respuestas.", new { radicado = caso.NumeroRadicado, asunto = asu });
    }

    // ---------- helpers ----------

    private static async Task<string?> FaltaAsync(PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http, AccionPermiso accion, CancellationToken ct)
        => tenant.CurrentTenantId is null ? "No hay copropiedad activa en el contexto."
            : await PermisoMcp.EquipoPuedePqrsdAsync(http, roles, db, accion, ct) ? null
            : "Tu rol no tiene permiso para hacer esto en PQRSD. P\u00eddelo al administrador.";

    /// <summary>El caso por su radicado, solo si sigue abierto: uno cerrado se reabre en el modulo.</summary>
    private static async Task<(PqrsdExpedienteDetalleDto? Caso, string? Error)> CasoAbiertoAsync(IPqrsdService pqrsd, PropiaDbContext db, string? radicado, CancellationToken ct)
    {
        var clave = (radicado ?? "").Trim().ToLower();
        var x = await db.PqrsdExpedientes.AsNoTracking().Where(e => e.NumeroRadicado.ToLower() == clave).Select(e => new { e.Id, e.Archivado }).FirstOrDefaultAsync(ct);
        var det = x is null ? null : await pqrsd.GetExpedienteAsync(x.Id, ct);
        if (det is null) return (null, $"No encontre ninguna PQRSD con radicado '{radicado}'.");
        return det.Archivado || det.Estado is EstadoPqrsd.Cerrada or EstadoPqrsd.ViaInternaAgotada
            ? (null, $"{det.NumeroRadicado} esta {(det.Archivado ? "archivada" : "cerrada")}. Para volver a trabajarla hay que reabrirla en el modulo PQRSD.")
            : (det, null);
    }

    private static string Norm(string? s) => new((s ?? "").Normalize(NormalizationForm.FormD).ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
    private static string[] Palabras(string? s) => (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Norm).Where(p => p.Length > 0).ToArray();

    /// <summary>Todas las palabras dichas estan en el nombre: "Alex Suarez" es "Alex Alvis Suarez".</summary>
    private static bool Coincide(string nombre, string? dicho)
    {
        var q = Palabras(dicho);
        var n = Palabras(nombre);
        return q.Length > 0 && q.All(p => n.Any(x => x.StartsWith(p, StringComparison.Ordinal)));
    }

    /// <summary>El unico elemento con ese nombre (sin tildes ni mayusculas). Null si no hay o si es ambiguo.</summary>
    private static T? Uno<T>(IReadOnlyCollection<T> items, Func<T, string> nombre, string? dicho) where T : class
    {
        var q = Norm(dicho);
        if (q.Length == 0) return null;
        if (items.FirstOrDefault(x => Norm(nombre(x)) == q) is { } exacto) return exacto;
        var parecidos = items.Where(x => Norm(nombre(x)).Contains(q)).ToList();
        return parecidos.Count == 1 ? parecidos[0] : null;
    }

    private static string AHtml(string texto)
        => string.Concat(texto.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => $"<p>{WebUtility.HtmlEncode(p).Replace("\n", "<br>")}</p>"));

    private static ResultadoCreacionMcp Fail(bool dryRun, string mensaje) => new(dryRun, false, mensaje, null);
    private static ResultadoCreacionMcp Hecho(string mensaje, object recurso) => new(false, true, mensaje, recurso);
    private static ResultadoCreacionMcp Propuesta(string mensaje, string? aviso, object recurso)
        => new(true, true, mensaje + (aviso is null ? "" : $" DILE al usuario antes del boton: {aviso}") + " Vuelve a llamar con dryRun=false para confirmar.", recurso);
}
