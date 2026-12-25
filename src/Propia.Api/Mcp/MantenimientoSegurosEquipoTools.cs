using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Application.Catalogos;
using Propia.Application.Common;
using Propia.Application.Mantenimiento;
using Propia.Application.Seguros;
using Propia.Application.Siniestros;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Siniestros;
using static Propia.Api.Mcp.McpEquipo;

namespace Propia.Api.Mcp;

/// <summary>
/// Mantenimiento, Seguros y Siniestros para el equipo (Paty): programar un mantenimiento, crear una poliza en SU modulo y
/// registrar un siniestro enlazado a su poliza. Mismo permiso que cada pantalla. No editan ni eliminan.
/// </summary>
[McpServerToolType]
public sealed class MantenimientoSegurosEquipoTools
{
    [McpServerTool(Name = "mantenimiento_crear")]
    [Description("Programa UN mantenimiento (intervencion) para un equipo o una zona comun que ya existe en la copropiedad. Crea tambien su tarea en el tablero General. Si vienen en un archivo adjunto, usa archivo_crear_mantenimientos. Los mantenimientos que se repiten (cada mes, cada ano) y los que ya se hicieron se registran en el modulo Mantenimiento. No inventes la fecha: si no la dijeron, preguntala. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> CrearMantenimiento(
        IMantenimientoService mantenimiento, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Nombre del equipo o de la zona comun. Si hay varios iguales, agrega su ubicacion.")] string activo,
        [Description("Titulo corto del trabajo (3 a 150 caracteres).")] string titulo,
        [Description("Fecha programada en yyyy-MM-dd, de hoy en adelante.")] string fecha,
        CancellationToken ct,
        [Description("Preventivo (rutina) o Correctivo (algo se dano). Por defecto Preventivo.")] TipoIntervencionMantenimiento tipo = TipoIntervencionMantenimiento.Preventivo,
        [Description("Prioridad: Urgente, Alta, Normal o Baja. Por defecto Normal.")] PrioridadIntervencion prioridad = PrioridadIntervencion.Normal,
        [Description("Detalle del trabajo (opcional).")] string? descripcion = null,
        [Description("Responsable interno (opcional): su nombre, o 'yo' para el usuario que pregunta.")] string? responsable = null,
        [Description("Proveedor o contratista (opcional): el nombre de la persona en el Directorio.")] string? proveedor = null,
        [Description("Si true (por defecto) solo propone. Pasa false para programarlo.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.Mantenimiento, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        var tit = (titulo ?? "").Trim();
        if (tit.Length is < 3 or > 150) return Fail(dryRun, "El titulo debe tener entre 3 y 150 caracteres.");
        if (!TryFecha(fecha ?? "", out var dia)) return Fail(dryRun, FechaMal(fecha ?? ""));
        if (dia < AsistenteConsultaTools.HoyColombia()) return Fail(dryRun, $"La fecha {dia:yyyy-MM-dd} ya paso. Un mantenimiento ya hecho se registra en el modulo Mantenimiento.");

        var lista = await ActivosAsync(db, activo, ct);
        if (lista.Count != 1) return Fail(dryRun, lista.Count == 0
            ? $"No encontre un equipo ni una zona comun que corresponda a '{activo}'. Buscalo con micopropiedad_listar_equipos o micopropiedad_listar_zonas."
            : $"Hay varios que coinciden con '{activo}': {string.Join("; ", lista.Take(8).Select(a => a.Texto))}. Pregunta cual es.");
        var a = lista[0];

        Guid? respId = null, provId = null; string? respNom = null, provNom = null, err;
        if (!string.IsNullOrWhiteSpace(responsable)) { (respId, respNom, err) = await PersonaAsync(db, http, responsable, ct); if (err is not null) return Fail(dryRun, err); }
        if (!string.IsNullOrWhiteSpace(proveedor)) { (provId, provNom, err) = await PersonaAsync(db, http, proveedor, ct); if (err is not null) return Fail(dryRun, err); }

        var resumen = $"mantenimiento {tipo.ToString().ToLowerInvariant()} '{tit}' para {a.Texto}, el {dia:yyyy-MM-dd}, prioridad {prioridad}, responsable {respNom ?? "sin asignar"}{(provNom is null ? "" : $", proveedor {provNom}")}.";
        if (dryRun)
            return Propuesta($"Propuesta (aun sin guardar): {resumen}", "al confirmar se crea tambien su tarea en el tablero General y el sistema avisa dentro de la app a los usuarios de la copropiedad.",
                new { activo = a.Texto, titulo = tit, fecha = dia.ToString("yyyy-MM-dd"), tipo = tipo.ToString(), prioridad = prioridad.ToString(), responsable = respNom, proveedor = provNom, descripcion = descripcion?.Trim() });
        try
        {
            var i = await mantenimiento.CrearIntervencionAsync(new CrearIntervencionRequest(tipo, a.EsZona ? TipoActivoMantenimiento.ZonaComun : TipoActivoMantenimiento.Equipo, a.Id, null,
                OrigenIntervencion.Manual, null, tit, string.IsNullOrWhiteSpace(descripcion) ? null : descripcion.Trim(), prioridad, provId, respId, dia, false), ct);
            return Hecho($"Mantenimiento programado: {i.Codigo}, {resumen} Su tarea es {i.TareaNumero}.", new { codigo = i.Codigo, tarea = i.TareaNumero, fecha = dia.ToString("yyyy-MM-dd") });
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, $"No se pudo programar: {ex.Message}"); }
    }

    [McpServerTool(Name = "poliza_crear")]
    [Description("Crea una poliza de seguro en el modulo Seguros. Exige la aseguradora y la fecha de inicio de la vigencia. No inventes numero, valores ni fechas: lo que el usuario no dijo se deja vacio. Valores en pesos, sin puntos ni simbolos. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> CrearPoliza(
        ISegurosService seguros, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Nombre de la aseguradora.")] string aseguradora,
        [Description("Inicio de la vigencia en yyyy-MM-dd.")] string inicio,
        CancellationToken ct,
        [Description("Fin de la vigencia en yyyy-MM-dd.")] string? fin = null,
        [Description("Numero de la poliza.")] string? numero = null,
        [Description("Que cubre (ej. areas comunes, responsabilidad civil).")] string? cobertura = null,
        [Description("Valor asegurado.")] decimal? valorAsegurado = null,
        [Description("Prima (sin contar otros cobros).")] decimal? prima = null,
        [Description("Valor total que se paga por la poliza.")] decimal? valorPoliza = null,
        [Description("Deducible en texto (ej. '10% del valor de la perdida').")] string? deducible = null,
        [Description("Corredor o intermediario.")] string? corredor = null,
        [Description("NIT de la aseguradora.")] string? nitAseguradora = null,
        [Description("Tomador.")] string? tomador = null,
        [Description("Asegurado.")] string? asegurado = null,
        [Description("Observaciones.")] string? observaciones = null,
        [Description("Si true (por defecto) solo propone. Pasa false para crearla.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.Seguros, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        if (!TryFecha(inicio ?? "", out var desde)) return Fail(dryRun, FechaMal(inicio ?? ""));
        if (!FechaOpcional(fin, out var hasta)) return Fail(dryRun, FechaMal(fin!));
        var req = new CrearPolizaRequest(aseguradora ?? "", NumeroPoliza: numero, Corredor: corredor, FechaInicio: desde, FechaFin: hasta, ValorPoliza: valorPoliza, Cobertura: cobertura,
            Observaciones: observaciones, NitAseguradora: nitAseguradora, Tomador: tomador, Asegurado: asegurado, ValorAsegurado: valorAsegurado, Prima: prima, Deducible: deducible);
        return await GuardarAsync(db, dryRun, () => seguros.CrearPolizaAsync(req, ct), p =>
        {
            var txt = $"poliza {p.NumeroPoliza ?? "sin numero"} de {p.Aseguradora}, vigente desde {p.FechaInicio:yyyy-MM-dd} {(p.FechaFin is { } f ? $"hasta {f:yyyy-MM-dd}" : "sin fecha de fin")}.";
            object r = new { numero = p.NumeroPoliza, aseguradora = p.Aseguradora, inicio = p.FechaInicio?.ToString("yyyy-MM-dd"), fin = p.FechaFin?.ToString("yyyy-MM-dd"), p.Cobertura, p.ValorAsegurado, p.Prima, p.ValorPoliza, p.Deducible, p.Corredor, p.NitAseguradora, p.Tomador, p.Asegurado, p.Observaciones };
            return dryRun ? Propuesta($"Propuesta (aun sin guardar): {txt}", p.FechaFin is null ? "sin fecha de fin PROPIA no puede avisar el vencimiento." : null, r) : Hecho($"Poliza creada en Seguros: {txt} Los datos que falten y su PDF se agregan en ese modulo.", r);
        }, ct);
    }

    [McpServerTool(Name = "siniestro_crear")]
    [Description("Registra un siniestro (dano, robo, incendio, inundacion...) en el modulo Siniestros y, si se indica, lo enlaza a la poliza que lo cubre. La fecha es la del dia en que ocurrio, no la de hoy. No inventes montos. Valores en pesos, sin puntos ni simbolos. Dry-run por defecto.")]
    public static async Task<ResultadoCreacionMcp> RegistrarSiniestro(
        ISiniestrosService siniestros, IOpcionesEfectivas opciones, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description("Titulo corto de lo que paso (maximo 200 caracteres).")] string titulo,
        [Description("Dia en que ocurrio, en yyyy-MM-dd.")] string fecha,
        CancellationToken ct,
        [Description("Relato de lo que paso, con lo que dijo el usuario.")] string? descripcion = null,
        [Description("Tipo de siniestro en texto. Se resuelve contra la lista de la copropiedad.")] string? tipo = null,
        [Description("Que se afecto: el nombre de un equipo o zona comun, una unidad (ej. 'A1-101') u otra cosa en texto libre.")] string? afectado = null,
        [Description("Poliza que lo cubre: su numero o el nombre de la aseguradora.")] string? poliza = null,
        [Description("Dia en que se reporto a la aseguradora, en yyyy-MM-dd.")] string? fechaReporte = null,
        [Description("Numero de reclamacion que dio la aseguradora.")] string? numeroReclamacion = null,
        [Description("Responsable de hacerle seguimiento: su nombre, o 'yo' para el usuario que pregunta.")] string? responsable = null,
        [Description("Valor estimado de los danos.")] decimal? montoEstimado = null,
        [Description("Valor reclamado a la aseguradora.")] decimal? montoReclamado = null,
        [Description("Deducible en pesos.")] decimal? deducible = null,
        [Description("Si true (por defecto) solo propone. Pasa false para registrarlo.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.Siniestros, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        if ((titulo ?? "").Trim().Length is < 3 or > 200) return Fail(dryRun, "El titulo debe tener entre 3 y 200 caracteres.");
        if (!TryFecha(fecha ?? "", out var dia)) return Fail(dryRun, FechaMal(fecha ?? ""));
        if (!FechaOpcional(fechaReporte, out var reporte)) return Fail(dryRun, FechaMal(fechaReporte!));

        OpcionEfectivaDto? tipoOp = null;
        if (!string.IsNullOrWhiteSpace(tipo))
        {
            var tipos = await opciones.OpcionesAsync(SiniestrosService.ListaTipo, false, ct);
            tipoOp = Uno(tipos, o => o.Label, tipo);
            if (tipoOp is null) return Fail(dryRun, $"No reconoci el tipo '{tipo}'. Opciones: {string.Join(", ", tipos.Select(o => o.Label))}.");
        }

        var (elemento, elementoId, otro) = (ElementoSiniestro.Ninguno, (Guid?)null, (string?)null);
        if (!string.IsNullOrWhiteSpace(afectado))
        {
            var lista = await ActivosAsync(db, afectado, ct);
            if (lista.Count > 1) return Fail(dryRun, $"Hay varios que coinciden con '{afectado}': {string.Join("; ", lista.Take(8).Select(x => x.Texto))}. Pregunta cual es.");
            if (lista.Count == 1) (elemento, elementoId) = (lista[0].EsZona ? ElementoSiniestro.Zona : ElementoSiniestro.Equipo, lista[0].Id);
            else if (AgentContactoHelper.ResolverUnidad(await AgentContactoHelper.CargarUnidadesAsync(db, ct), afectado) is { } u) (elemento, elementoId) = (ElementoSiniestro.Unidad, u.Id);
            else (elemento, otro) = (ElementoSiniestro.Otro, afectado.Trim());
        }

        var polizas = await db.Polizas.AsNoTracking().Select(p => new { p.Id, Numero = p.NumeroPoliza ?? "sin numero", p.Aseguradora, p.FechaInicio, p.FechaFin }).ToListAsync(ct);
        var vigentes = polizas.Where(p => (p.FechaInicio is not { } i || i <= dia) && (p.FechaFin is not { } f || f >= dia)).ToList();
        Guid? polizaId = null;
        if (!string.IsNullOrWhiteSpace(poliza))
        {
            var l = polizas.Where(p => Norm(p.Numero) == Norm(poliza)).ToList();
            if (l.Count == 0) l = polizas.Where(p => Coincide($"{p.Aseguradora} {p.Numero}", poliza)).ToList();
            if (l.Count > 1 && l.Intersect(vigentes).Count() == 1) l = l.Intersect(vigentes).ToList();
            if (l.Count != 1) return Fail(dryRun, l.Count == 0 ? $"No encontre la poliza '{poliza}'. En Seguros estan: {string.Join("; ", polizas.Take(8).Select(p => $"{p.Numero} de {p.Aseguradora}"))}."
                : $"Hay varias polizas que coinciden con '{poliza}': {string.Join("; ", l.Take(8).Select(p => $"{p.Numero} de {p.Aseguradora}, hasta {p.FechaFin:yyyy-MM-dd}"))}. Pregunta cual es.");
            polizaId = l[0].Id;
        }

        Guid? respId = null; string? err;
        if (!string.IsNullOrWhiteSpace(responsable)) { (respId, _, err) = await PersonaAsync(db, http, responsable, ct); if (err is not null) return Fail(dryRun, err); }

        var req = new CrearSiniestroRequest(titulo ?? "", dia, descripcion, tipoOp?.Clave, reporte, elemento, elementoId, otro, polizaId, numeroReclamacion, respId, montoEstimado, montoReclamado, deducible);
        return await GuardarAsync(db, dryRun, () => siniestros.CrearAsync(req, ct), s =>
        {
            var conPoliza = s.PolizaId is null ? "sin poliza enlazada" : $"poliza {s.PolizaNumero ?? "sin numero"} de {s.Aseguradora}";
            var txt = $"'{s.Titulo}', ocurrido el {s.FechaOcurrencia:yyyy-MM-dd}, {conPoliza}{(s.ElementoTipo == ElementoSiniestro.Ninguno ? "" : $", afecta {s.ElementoNombre ?? s.ElementoOtro}")}, estado {s.EstadoNombre}.";
            object r = new { titulo = s.Titulo, tipo = s.TipoLabel, fecha = s.FechaOcurrencia.ToString("yyyy-MM-dd"), poliza = conPoliza, afectado = s.ElementoNombre ?? s.ElementoOtro, responsable = s.ResponsableNombre, s.MontoEstimado, s.MontoReclamado, s.Deducible, s.NumeroReclamacion, s.Descripcion };
            if (!dryRun) return Hecho($"Siniestro registrado: {s.Numero}, {txt} Los datos que falten se completan en el modulo Siniestros.", r);
            return Propuesta($"Propuesta (aun sin guardar): {txt}", s.PolizaId is not null ? null
                : vigentes.Count == 0 ? "no hay ninguna poliza vigente en esa fecha." : $"queda sin poliza. Vigentes ese dia: {string.Join("; ", vigentes.Take(5).Select(p => $"{p.Numero} de {p.Aseguradora}"))}. Si alguna lo cubre, que diga cual.", r);
        }, ct);
    }

    // ---------- helpers ----------

    internal sealed record Activo(Guid Id, bool EsZona, string Nombre, string? Ubicacion)
    {
        public string Texto => $"{Nombre} ({(EsZona ? "zona comun" : "equipo")}{(string.IsNullOrWhiteSpace(Ubicacion) ? "" : $", {Ubicacion}")})";
    }

    /// <summary>Equipos y zonas con ese nombre; con la ubicacion se distinguen los que se llaman igual.</summary>
    internal static async Task<List<Activo>> ActivosAsync(PropiaDbContext db, string? dicho, CancellationToken ct)
    {
        var q = Norm(dicho);
        if (q.Length == 0) return new();
        var todos = (await db.EquiposActivos.AsNoTracking().Select(e => new { e.Id, e.Nombre, e.Ubicacion }).ToListAsync(ct)).Select(e => new Activo(e.Id, false, e.Nombre, e.Ubicacion))
            .Concat((await db.ZonasComunes.AsNoTracking().Select(z => new { z.Id, z.Nombre }).ToListAsync(ct)).Select(z => new Activo(z.Id, true, z.Nombre, null))).ToList();
        var exactos = todos.Where(a => Norm(a.Nombre) == q || Norm(a.Texto) == q).ToList();
        return exactos.Count > 0 ? exactos : todos.Where(a => Coincide($"{a.Nombre} {a.Ubicacion}", dicho)).ToList();
    }

    private static bool FechaOpcional(string? s, out DateOnly? f)
    {
        f = null;
        if (string.IsNullOrWhiteSpace(s)) return true;
        if (!TryFecha(s, out var x)) return false;
        f = x;
        return true;
    }

    /// <summary>Estos servicios solo guardan (ni avisan ni abren transaccion): la propuesta guarda de verdad y se deshace, asi
    /// la valida el mismo modulo y no una copia de sus reglas.</summary>
    private static async Task<ResultadoCreacionMcp> GuardarAsync<T>(PropiaDbContext db, bool dryRun, Func<Task<T>> crear, Func<T, ResultadoCreacionMcp> respuesta, CancellationToken ct)
    {
        await using var tx = dryRun ? await db.Database.BeginTransactionAsync(ct) : null;   // al salir sin commit, se deshace
        try { return respuesta(await crear()); }
        catch (InvalidOperationException ex) { return Fail(dryRun, ex.Message); }
        catch (DbUpdateException) { return Fail(dryRun, "No se pudo guardar: algun texto o valor es demasiado largo."); }
    }
}
