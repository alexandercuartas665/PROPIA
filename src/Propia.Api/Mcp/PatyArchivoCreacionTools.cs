using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using Propia.Application.Common;
using Propia.Application.Directorio;
using Propia.Application.InfraestructuraIa;
using Propia.Application.Mantenimiento;
using Propia.Application.MiCopropiedad;
using Propia.Application.Pqrsd;
using Propia.Application.Programaciones;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;
using static Propia.Api.Mcp.McpEquipo;

namespace Propia.Api.Mcp;

/// <summary>
/// Creacion por lote desde un archivo de datos adjunto a Paty (Excel, CSV): unidades, terceros, PQRSD y mantenimientos. Las
/// filas las lee el servidor, no el modelo; una fila mala no frena a las demas y lo que ya existe no se duplica. Cada una
/// usa el alta y el permiso de su modulo.
/// </summary>
[McpServerToolType]
public sealed class PatyArchivoCreacionTools
{
    private const string DescHoja = "Nombre de la hoja. Si se omite, la primera.";
    private const string DescFiltros = "Condiciones para elegir filas (igual que en archivo_consultar).";
    private const string DescId = "archivoId que aparece en el archivo adjunto.";

    /// <summary>PQRSD y mantenimientos avisan (correo incluido) dentro de la misma peticion. Pasado este tiempo el lote se detiene
    /// en orden y dice cuantas filas faltan: al pedirlo otra vez sigue con esas. Va por debajo de lo que espera la conexion.</summary>
    public static TimeSpan TiempoLote { get; set; } = TimeSpan.FromSeconds(70);

    // =============================== unidades ===============================

    [McpServerTool(Name = "archivo_crear_unidades")]
    [Description("Crea una unidad privada (apartamento, local, parqueadero...) por cada fila de un archivo adjunto, hasta 500 de una vez. Usala siempre que las unidades vengan en un archivo; no las crees una por una. Las que ya existen no se duplican. Dry-run por defecto: dice cuantas crearia, ejemplos y filas con problemas.")]
    public static async Task<ResultadoCreacionMcp> CrearUnidades(
        IMiCopropiedadService svc, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description(DescId)] Guid archivoId,
        [Description("Columna con el numero o codigo de la unidad.")] string columnaNumero,
        CancellationToken ct,
        [Description(DescHoja)] string? hoja = null,
        [Description(DescFiltros)] List<PatyFiltro>? filtros = null,
        [Description("Columna con la torre o bloque, si va aparte: el codigo queda TORRE-NUMERO.")] string? columnaTorre = null,
        [Description("Columna con el tipo de unidad.")] string? columnaTipo = null,
        [Description("Tipo para todas las filas (ej. Apartamento) cuando el archivo no lo trae. Si no se sabe, preguntalo.")] string? tipo = null,
        [Description("Columna con el piso.")] string? columnaPiso = null,
        [Description("Columna con el coeficiente, de 0 a 100.")] string? columnaCoeficiente = null,
        [Description("Columna con el area en m2.")] string? columnaArea = null,
        [Description("Columna con las habitaciones.")] string? columnaHabitaciones = null,
        [Description("Columna con los banos.")] string? columnaBanos = null,
        [Description("Columna con la matricula inmobiliaria.")] string? columnaMatricula = null,
        [Description("Columna con la cuota mensual.")] string? columnaCuota = null,
        [Description("Columna que dice si paga administracion (si o no).")] string? columnaPagaAdministracion = null,
        [Description("Columna con observaciones.")] string? columnaObservaciones = null,
        [Description("Si true (por defecto) solo propone. Pasa false para crearlas.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.MiCopropiedad, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        Lote l;
        int num;
        int? torre, cTipo, piso, coef, area, hab, ban, mat, cuota, paga, obs;
        try
        {
            l = await Lote.AbrirAsync(db, http, archivoId, hoja, filtros, 500, "unidades", ct);
            num = l.Exigida(columnaNumero);
            (torre, cTipo, piso, coef, area, hab) = (l.Opcional(columnaTorre), l.Opcional(columnaTipo), l.Opcional(columnaPiso), l.Opcional(columnaCoeficiente), l.Opcional(columnaArea), l.Opcional(columnaHabitaciones));
            (ban, mat, cuota, paga, obs) = (l.Opcional(columnaBanos), l.Opcional(columnaMatricula), l.Opcional(columnaCuota), l.Opcional(columnaPagaAdministracion), l.Opcional(columnaObservaciones));
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, ex.Message); }
        if (cTipo is null && string.IsNullOrWhiteSpace(tipo)) return Fail(dryRun, "Falta el tipo de unidad: indica la columna o, si todas son iguales, el tipo. Preguntalo si el archivo no lo dice.");

        var propios = (await svc.ListTiposUnidadCustomAsync(ct)).Where(t => t.Activo).ToList();
        var suma = 0m;
        // Todo el lote va en una transaccion: la propuesta crea de verdad y se deshace, asi valida el mismo modulo (y ve los
        // repetidos dentro del archivo). El alta de una unidad no avisa a nadie.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var f in l.Filas)
        {
            var codigo = l.Celda(f, num);
            if (codigo is null) { l.Problema(f, null, "no tiene numero de unidad"); continue; }
            if (l.Celda(f, torre) is { } t && !codigo.StartsWith(t + "-", StringComparison.OrdinalIgnoreCase)) codigo = $"{t}-{codigo}";
            if (codigo.Length > 20) { l.Problema(f, codigo, "el codigo tiene mas de 20 caracteres"); continue; }
            var dicho = l.Celda(f, cTipo) ?? tipo;
            if (TipoDeUnidad(dicho, propios) is not { } tu)
            {
                l.Problema(f, codigo, string.IsNullOrWhiteSpace(dicho) ? "no dice el tipo de unidad" : $"no existe el tipo '{dicho}'");
                continue;
            }
            decimal? Num(int? c, string que, bool entero = false, decimal max = 1_000_000m)
            {
                if (l.Celda(f, c) is not { } s) return null;
                if ((entero || que == "cuota" ? PatyTablas.Numero(f[c!.Value]) : Medida(f[c!.Value])) is { } n && Math.Abs(n) < max && (!entero || n == Math.Truncate(n))) return n;
                l.Aviso(codigo, $"{que} '{s}' no es un numero valido, queda vacio");
                return null;
            }
            var coeficiente = 0m;
            if (l.Celda(f, coef) is { } ctxt)
            {
                if (Medida(f[coef!.Value]) is not { } c || c < 0 || c > 100) { l.Problema(f, codigo, $"el coeficiente '{ctxt}' no esta entre 0 y 100"); continue; }
                coeficiente = c;
            }
            bool? pagaAdm = null;
            if (l.Celda(f, paga) is { } ptxt)
            {
                pagaAdm = Norm(ptxt) switch { "si" or "s" or "x" or "1" or "true" or "verdadero" => true, "no" or "n" or "0" or "false" or "falso" => false, _ => null };
                if (pagaAdm is null) l.Aviso(codigo, $"no entendi si paga administracion ('{ptxt}'), queda en {(tu.Paga ? "si" : "no")}");
            }
            var matricula = l.Celda(f, mat);
            if (matricula?.Length > 50) { l.Problema(f, codigo, "la matricula tiene mas de 50 caracteres"); continue; }
            var ok = await l.GuardarAsync(db, f, codigo, () => svc.CrearUnidadAsync(new CrearUnidadRequest(codigo, tu.Tipo, (int?)Num(piso, "piso", true, 1000), coeficiente, Num(area, "area"),
                (int?)Num(hab, "habitaciones", true, 1000), (int?)Num(ban, "banos", true, 1000), null, null, l.Celda(f, obs), matricula, pagaAdm ?? tu.Paga,
                Num(cuota, "cuota", max: 1_000_000_000m), TipoCustomId: tu.PropioId), ct), ct);
            if (!ok) continue;
            suma += coeficiente;
            l.Hecha($"{codigo} ({tu.Nombre}{(coeficiente > 0 ? $", coeficiente {PatyTablas.Texto(coeficiente)}" : "")})");
        }
        if (!dryRun && l.Total > 0)
        {
            await svc.RegistrarBitacoraAsync("Unidad", $"{l.Total} unidades creadas desde un archivo con Paty.", ct);
            await tx.CommitAsync(ct);
        }
        return l.Respuesta(dryRun, "unidades", "unidades creadas", $"la suma de sus coeficientes es {PatyTablas.Texto(suma)}{(coef is null ? " porque el archivo no trae una columna de coeficiente" : "")}");
    }

    /// <summary>Coeficiente o area: con un solo separador es el decimal ("1.250" es 1,25, no mil doscientos).</summary>
    private static decimal? Medida(object? v)
    {
        if (v is string s && s.Count(c => c is '.' or ',') == 1 && decimal.TryParse(s.Replace("%", "").Replace("m2", "", StringComparison.OrdinalIgnoreCase).Replace(',', '.').Trim(),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return d;
        return PatyTablas.Numero(v);
    }

    private static readonly Dictionary<string, TipoUnidad> OtrosNombres = new()
    {
        ["apto"] = TipoUnidad.Apartamento,
        ["apartamentos"] = TipoUnidad.Apartamento,
        ["localcomercial"] = TipoUnidad.Local,
        ["garaje"] = TipoUnidad.Parqueadero,
        ["parqueo"] = TipoUnidad.Parqueadero,
        ["parqueaderos"] = TipoUnidad.Parqueadero,
        ["cuartoutil"] = TipoUnidad.UtilCuarto,
        ["util"] = TipoUnidad.UtilCuarto,
        ["parqueaderocondeposito"] = TipoUnidad.ParqueaderoDeposito,
        ["parqueaderoydeposito"] = TipoUnidad.ParqueaderoDeposito,
        ["cajero"] = TipoUnidad.Cajeros,
    };

    private static (TipoUnidad Tipo, Guid? PropioId, string Nombre, bool Paga)? TipoDeUnidad(string? dicho, IReadOnlyList<TipoUnidadCustomDto> propios)
    {
        var q = Norm(dicho);
        if (q.Length == 0) return null;
        // Un tipo propio de la copropiedad manda; se guarda como lo hace la pantalla (Apartamento + el tipo propio).
        if (propios.FirstOrDefault(p => Norm(p.Nombre) == q) is { } mio) return (TipoUnidad.Apartamento, mio.Id, mio.Nombre, mio.PagaAdministracionPorDefecto);
        if (OtrosNombres.TryGetValue(q, out var t)) return (t, null, dicho!.Trim(), true);
        foreach (var x in Enum.GetValues<TipoUnidad>()) if (Norm(x.ToString()) == q) return (x, null, dicho!.Trim(), true);
        return null;
    }

    // =============================== terceros ===============================

    [McpServerTool(Name = "archivo_crear_terceros")]
    [Description("Crea un tercero (proveedor, contratista: empresa o persona) en el Directorio por cada fila de un archivo adjunto, hasta 200 de una vez. El NIT o documento es obligatorio. Los que ya estan no se duplican ni se modifican. Dry-run por defecto: dice cuantos crearia, ejemplos y filas con problemas.")]
    public static async Task<ResultadoCreacionMcp> CrearTerceros(
        IDirectorioService dir, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description(DescId)] Guid archivoId,
        [Description("Columna con la razon social o el nombre.")] string columnaNombre,
        [Description("Columna con el NIT o el numero de documento.")] string columnaDocumento,
        CancellationToken ct,
        [Description(DescHoja)] string? hoja = null,
        [Description(DescFiltros)] List<PatyFiltro>? filtros = null,
        [Description("true = las filas son personas naturales; false = empresas. Si hay columna de tipo de documento, manda esa.")] bool personas = false,
        [Description("Columna con el tipo de documento (NIT, CC, CE, pasaporte).")] string? columnaTipoDocumento = null,
        [Description("Columna con los apellidos, si van aparte.")] string? columnaApellidos = null,
        [Description("Columna con el nombre comercial.")] string? columnaNombreComercial = null,
        [Description("Columna con el correo.")] string? columnaCorreo = null,
        [Description("Columna con el telefono.")] string? columnaTelefono = null,
        [Description("Columna con la direccion.")] string? columnaDireccion = null,
        [Description("Columna con el servicio, sector o actividad economica. Solo se guarda en las empresas.")] string? columnaServicio = null,
        [Description("Si true (por defecto) solo propone. Pasa false para crearlos.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.Directorio, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        Lote l;
        int nom, doc;
        int? tdoc, ape, com, mail, tel, dire, serv;
        try
        {
            l = await Lote.AbrirAsync(db, http, archivoId, hoja, filtros, 200, "terceros", ct);
            (nom, doc) = (l.Exigida(columnaNombre), l.Exigida(columnaDocumento));
            (tdoc, ape, com, mail) = (l.Opcional(columnaTipoDocumento), l.Opcional(columnaApellidos), l.Opcional(columnaNombreComercial), l.Opcional(columnaCorreo));
            (tel, dire, serv) = (l.Opcional(columnaTelefono), l.Opcional(columnaDireccion), l.Opcional(columnaServicio));
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, ex.Message); }

        var hoy = AsistenteConsultaTools.HoyColombia();
        // Igual que las unidades: el Directorio solo guarda, asi que la propuesta crea y se deshace.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var f in l.Filas)
        {
            var nombre = l.Celda(f, nom);
            var numero = l.Celda(f, doc);
            if (nombre is null) { l.Problema(f, null, "no tiene nombre"); continue; }
            if (numero is null) { l.Problema(f, nombre, "no tiene NIT ni documento"); continue; }
            TipoDocumento? td = null;
            if (l.Celda(f, tdoc) is { } dicho && (td = TipoDoc(dicho)) is null) { l.Problema(f, nombre, $"no reconoci el tipo de documento '{dicho}'"); continue; }
            var persona = td is null ? personas : td != TipoDocumento.NIT;
            var (correo, telefono) = (l.Celda(f, mail), l.Celda(f, tel));

            if (await l.GuardarAsync(db, f, nombre, async () =>
                {
                    if (persona)
                    {
                        var tipoP = td ?? TipoDocumento.CC;
                        var n = new string(numero.Where(c => char.IsAsciiLetterOrDigit(c)).ToArray()).ToUpperInvariant();
                        if (n.Length is < 4 or > 20 || (tipoP is TipoDocumento.CC && !n.All(char.IsDigit))) throw new InvalidOperationException($"el documento '{numero}' no es valido");
                        if (await dir.BuscarPersonaPorDocumentoAsync(new BuscarPorDocumentoRequest(tipoP, n), ct) is { } ya) { await VincularAsync(EntidadDirectorio.Persona, ya.Id); return true; }
                        var (nombres, apellidos) = l.Celda(f, ape) is { } a ? (nombre, a) : Partir(nombre);
                        await dir.CrearPersonaAsync(new CrearPersonaRequest(tipoP, n, nombres, apellidos, correo, telefono, null, null), ct);
                        return true;
                    }
                    var nit = NitConGuion(dir, numero);
                    if (await dir.BuscarEmpresaPorNitAsync(nit, ct) is { } existe) { await VincularAsync(EntidadDirectorio.Empresa, existe.Id); return true; }
                    var sector = l.Celda(f, serv);
                    await dir.CrearEmpresaAsync(new CrearEmpresaRequest(nit, null, nombre, l.Celda(f, com), correo, telefono, l.Celda(f, dire), null, sector?.Length > 100 ? sector[..100] : sector, null, null), ct);
                    return true;
                }, ct)) l.Hecha($"{nombre} ({(persona ? (td ?? TipoDocumento.CC).ToString() : "NIT")} {numero})");

            // La identidad es una sola en toda la plataforma: se enlaza a esta copropiedad sin tocar sus datos.
            async Task VincularAsync(EntidadDirectorio tipo, Guid id)
            {
                if (await db.DirectorioVinculos.AsNoTracking().AnyAsync(v => v.EntidadTipo == tipo && v.EntidadId == id && v.Estado == EstadoVinculo.Activo, ct))
                    throw new InvalidOperationException("ya esta en Terceros o se repite en el archivo");
                await dir.CrearVinculoAsync(new CrearVinculoRequest(tipo, id, hoy, null), ct);
                l.Aviso(nombre, "ya estaba registrado en PROPIA: se agrega a esta copropiedad con los datos que ya tiene");
            }
        }
        if (!dryRun && l.Total > 0) await tx.CommitAsync(ct);
        return l.Respuesta(dryRun, "terceros", "terceros creados", null);
    }

    private static TipoDocumento? TipoDoc(string s) => Norm(s) switch
    {
        "nit" => TipoDocumento.NIT,
        "cc" or "cedula" or "ceduladeciudadania" => TipoDocumento.CC,
        "ce" or "ceduladeextranjeria" => TipoDocumento.CE,
        "pa" or "pasaporte" => TipoDocumento.PA,
        "ti" or "tarjetadeidentidad" => TipoDocumento.TI,
        _ => null,
    };

    /// <summary>"9000000011" con el digito pegado (empresas: 9 digitos que empiezan por 8 o 9) queda "900000001-1".</summary>
    private static string NitConGuion(IDirectorioService dir, string s)
    {
        var d = new string(s.Where(char.IsAsciiDigit).ToArray());
        return !s.Contains('-') && d.Length == 10 && d[0] is '8' or '9' && dir.CalcularDigitoVerificacionNit(d[..9]) == d[9..] ? $"{d[..9]}-{d[9..]}" : s;
    }

    private static (string Nombres, string Apellidos) Partir(string completo)
    {
        var p = completo.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 2) throw new InvalidOperationException("falta el apellido");
        var k = p.Length >= 4 ? 2 : 1;
        return (string.Join(' ', p[..k]), string.Join(' ', p[k..]));
    }

    // =============================== PQRSD ===============================

    [McpServerTool(Name = "archivo_crear_pqrsd")]
    [Description("Radica una PQRSD por cada fila de un archivo adjunto, hasta 50 de una vez, a nombre de un propietario o residente. Cada fila necesita la descripcion y la unidad o el nombre del solicitante. Las que ya estan abiertas con la misma persona y el mismo texto no se repiten. Dry-run por defecto: dice cuantas radicaria y que filas tienen problemas.")]
    public static async Task<ResultadoCreacionMcp> CrearPqrsd(
        IPqrsdService pqrsd, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description(DescId)] Guid archivoId,
        [Description("Columna con la descripcion del caso.")] string columnaDescripcion,
        CancellationToken ct,
        [Description(DescHoja)] string? hoja = null,
        [Description(DescFiltros)] List<PatyFiltro>? filtros = null,
        [Description("Columna con el tipo (peticion, queja, reclamo...).")] string? columnaTipo = null,
        [Description("Tipo para todas las filas cuando el archivo no lo trae.")] string? tipo = null,
        [Description("Columna con la unidad.")] string? columnaUnidad = null,
        [Description("Columna con el nombre del solicitante.")] string? columnaSolicitante = null,
        [Description("Columna con la categoria.")] string? columnaCategoria = null,
        [Description("Columna con el medio por el que llego.")] string? columnaMedio = null,
        [Description("Si true (por defecto) solo propone. Pasa false para radicarlas.")] bool dryRun = true)
    {
        if (await PqrsdEquipoTools.FaltaPqrsdAsync(db, tenant, roles, http, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        Lote l;
        int des;
        int? tip, uni, sol, cat, med;
        try
        {
            l = await Lote.AbrirAsync(db, http, archivoId, hoja, filtros, 50, "PQRSD", ct);
            des = l.Exigida(columnaDescripcion);
            (tip, uni, sol, cat, med) = (l.Opcional(columnaTipo), l.Opcional(columnaUnidad), l.Opcional(columnaSolicitante), l.Opcional(columnaCategoria), l.Opcional(columnaMedio));
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, ex.Message); }
        if (tip is null && string.IsNullOrWhiteSpace(tipo)) return Fail(dryRun, "Falta el tipo de PQRSD: indica la columna o el tipo de todas. Preguntalo si el archivo no lo dice.");
        if (uni is null && sol is null) return Fail(dryRun, "Falta la columna de la unidad o la del solicitante.");

        static string Clave(string? persona, string? texto) => Norm(persona) + "|" + Norm(texto);
        var vistas = (await db.PqrsdExpedientes.AsNoTracking().Where(p => p.Estado != EstadoPqrsd.Cerrada)
                .Select(p => new { p.Descripcion, Persona = p.RadicadorPersona!.Nombres + " " + p.RadicadorPersona.Apellidos }).ToListAsync(ct))
            .Select(p => Clave(p.Persona, p.Descripcion)).ToHashSet();
        foreach (var f in l.Filas)
        {
            if (l.SinTiempo(dryRun)) continue;
            db.ChangeTracker.Clear();
            var texto = l.Celda(f, des);
            var quien = $"{l.Celda(f, uni) ?? l.Celda(f, sol) ?? "sin unidad"}: {Corto(texto ?? "sin descripcion")}";
            MedioRecepcionPqrsd? medio = null;
            if (l.Celda(f, med) is { } m && (medio = Medio(m)) is null) l.Aviso(quien, $"no reconoci el medio '{m}', queda sin medio");
            Task<ResultadoCreacionMcp> Radicar(bool propone) => PqrsdEquipoTools.Radicar(pqrsd, db, tenant, roles, http, l.Celda(f, tip) ?? tipo ?? "", texto ?? "", ct,
                l.Celda(f, uni), l.Celda(f, sol), l.Celda(f, cat), medio, false, propone);
            var r = await Radicar(true);
            if (!r.Exito) { l.Problema(f, quien, r.Mensaje); continue; }
            var p = (PropuestaPqrsd)r.Recurso!;
            if (!vistas.Add(Clave(p.Solicitante, p.Descripcion))) { l.Problema(f, quien, $"{p.Solicitante} ya tiene ese mismo caso abierto o se repite en el archivo"); continue; }
            if (!dryRun)
            {
                r = await Radicar(false);
                if (!r.Exito) { l.Problema(f, quien, r.Mensaje); continue; }
            }
            l.Hecha(dryRun ? $"{p.Tipo} de {p.Solicitante}, unidad {p.Unidad ?? "sin unidad"}: {Corto(p.Descripcion)}" : $"{Corto(r.Mensaje, 60)} {p.Solicitante}");
        }
        return l.Respuesta(dryRun, "PQRSD", "PQRSD radicadas", "al confirmar, el sistema le avisa el radicado a cada solicitante por sus canales y a los administradores");
    }

    private static MedioRecepcionPqrsd? Medio(string s) => Norm(s) switch
    {
        "telefonico" or "telefono" or "llamada" or "celular" => MedioRecepcionPqrsd.Telefonico,
        "presencial" or "personal" or "oficina" => MedioRecepcionPqrsd.Presencial,
        "correo" or "correoelectronico" or "email" or "mail" => MedioRecepcionPqrsd.CorreoElectronico,
        "fisico" or "carta" or "escrito" => MedioRecepcionPqrsd.Fisico,
        "whatsapp" => MedioRecepcionPqrsd.WhatsApp,
        "portalweb" or "portal" or "web" => MedioRecepcionPqrsd.PortalWeb,
        "otro" => MedioRecepcionPqrsd.Otro,
        _ => null,
    };

    // =============================== mantenimientos ===============================

    [McpServerTool(Name = "archivo_crear_mantenimientos")]
    [Description("Programa un mantenimiento por cada fila de un archivo adjunto, hasta 100 de una vez, para equipos o zonas comunes que ya existen. Si hay columna de frecuencia (mensual, cada 3 meses, anual...), esas filas quedan como programacion que se repite; las demas, una sola vez. Los que ya estan programados no se repiten. Dry-run por defecto: dice cuantos programaria y que filas tienen problemas.")]
    public static async Task<ResultadoCreacionMcp> CrearMantenimientos(
        IMantenimientoService mantenimiento, IProgramacionTareasService programaciones, PropiaDbContext db, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http,
        [Description(DescId)] Guid archivoId,
        [Description("Columna con el equipo o la zona comun.")] string columnaActivo,
        [Description("Columna con el trabajo a realizar.")] string columnaTitulo,
        [Description("Columna con la fecha (la primera, si se repite).")] string columnaFecha,
        CancellationToken ct,
        [Description(DescHoja)] string? hoja = null,
        [Description(DescFiltros)] List<PatyFiltro>? filtros = null,
        [Description("Columna con la frecuencia o cada cuanto se repite.")] string? columnaFrecuencia = null,
        [Description("Columna con el tipo (preventivo o correctivo).")] string? columnaTipo = null,
        [Description("Columna con la prioridad.")] string? columnaPrioridad = null,
        [Description("Columna con el detalle.")] string? columnaDescripcion = null,
        [Description("Columna con el responsable interno.")] string? columnaResponsable = null,
        [Description("Columna con el proveedor.")] string? columnaProveedor = null,
        [Description("Si true (por defecto) solo propone. Pasa false para programarlos.")] bool dryRun = true)
    {
        if (await FaltaAsync(tenant, roles, http, ModuloCodigo.Mantenimiento, AccionPermiso.Crear, ct) is { } falta) return Fail(dryRun, falta);
        Lote l;
        int act, tit, fec;
        int? fre, tip, pri, des, res, pro;
        try
        {
            l = await Lote.AbrirAsync(db, http, archivoId, hoja, filtros, 100, "mantenimientos", ct);
            (act, tit, fec) = (l.Exigida(columnaActivo), l.Exigida(columnaTitulo), l.Exigida(columnaFecha));
            (fre, tip, pri, des, res, pro) = (l.Opcional(columnaFrecuencia), l.Opcional(columnaTipo), l.Opcional(columnaPrioridad), l.Opcional(columnaDescripcion), l.Opcional(columnaResponsable), l.Opcional(columnaProveedor));
        }
        catch (InvalidOperationException ex) { return Fail(dryRun, ex.Message); }

        // Las programaciones que se repiten las gestiona solo el Administrador, igual que en la pantalla.
        var sinRepetir = await PermisoMcp.FaltaAdminAsync(http, roles, ct) is not null;
        var hoy = AsistenteConsultaTools.HoyColombia();
        static string Clave(Guid activo, string? titulo, DateOnly? dia) => $"{activo}|{Norm(titulo)}|{dia:yyyyMMdd}";
        var unicas = (await db.MantenimientoIntervenciones.AsNoTracking().Where(i => i.FechaProgramada >= hoy).Select(i => new { i.ActivoId, i.Titulo, i.FechaProgramada }).ToListAsync(ct))
            .Select(i => Clave(i.ActivoId, i.Titulo, i.FechaProgramada)).ToHashSet();
        var repetidas = (await db.ProgramacionTareas.AsNoTracking().Where(p => p.Activa && p.EntidadOrigenId != null).Select(p => new { Id = p.EntidadOrigenId!.Value, p.Titulo }).ToListAsync(ct))
            .Select(p => Clave(p.Id, p.Titulo, null)).ToHashSet();
        Guid.TryParse(http.HttpContext?.User.FindFirst("user_id")?.Value, out var usuario);
        var (unaVez, seRepiten) = (0, 0);

        foreach (var f in l.Filas)
        {
            if (l.SinTiempo(dryRun)) continue;
            db.ChangeTracker.Clear();
            var (activo, titulo) = (l.Celda(f, act), l.Celda(f, tit));
            var quien = $"{titulo ?? "sin titulo"} ({activo ?? "sin equipo"})";
            if (activo is null) { l.Problema(f, quien, "no dice el equipo o la zona"); continue; }
            if (PatyTablas.Fecha(l.Celda(f, fec)) is not { } dia) { l.Problema(f, quien, l.Celda(f, fec) is { } mala ? $"la fecha '{mala}' no es valida" : "no tiene fecha"); continue; }
            if (Frecuencia(l.Celda(f, fre)) is not { } cada) { l.Problema(f, quien, $"no entendi la frecuencia '{l.Celda(f, fre)}' (sirven: diaria, semanal, quincenal, mensual, bimestral, trimestral, semestral y anual)"); continue; }
            TipoIntervencionMantenimiento? tipo = Norm(l.Celda(f, tip)) switch { "" or "preventivo" => TipoIntervencionMantenimiento.Preventivo, "correctivo" => TipoIntervencionMantenimiento.Correctivo, _ => null };
            if (tipo is null) { l.Problema(f, quien, $"no reconoci el tipo '{l.Celda(f, tip)}' (preventivo o correctivo)"); continue; }
            PrioridadIntervencion? prioridad = Norm(l.Celda(f, pri)) switch { "" or "normal" or "media" => PrioridadIntervencion.Normal, "urgente" => PrioridadIntervencion.Urgente, "alta" => PrioridadIntervencion.Alta, "baja" => PrioridadIntervencion.Baja, _ => null };
            if (prioridad is null) { l.Problema(f, quien, $"no reconoci la prioridad '{l.Celda(f, pri)}'"); continue; }
            var repite = cada != PeriodicidadProgramacion.Unica;
            if (repite && sinRepetir) { l.Problema(f, quien, "los mantenimientos que se repiten solo los programa el Administrador"); continue; }

            // La propuesta de un mantenimiento suelto valida titulo, fecha, equipo y personas; sirve para los dos casos.
            Task<ResultadoCreacionMcp> Crear(bool propone) => MantenimientoSegurosEquipoTools.CrearMantenimiento(mantenimiento, db, tenant, roles, http, activo, titulo ?? "", dia.ToString("yyyy-MM-dd"), ct,
                tipo.Value, prioridad.Value, l.Celda(f, des), l.Celda(f, res), l.Celda(f, pro), propone);
            var r = await Crear(true);
            if (!r.Exito) { l.Problema(f, quien, r.Mensaje); continue; }
            var a = (await MantenimientoSegurosEquipoTools.ActivosAsync(db, activo, ct))[0];
            if (!(repite ? repetidas.Add(Clave(a.Id, titulo, null)) : unicas.Add(Clave(a.Id, titulo, dia)))) { l.Problema(f, quien, "ya esta programado o se repite en el archivo"); continue; }
            if (repite && tipo == TipoIntervencionMantenimiento.Correctivo) l.Aviso(quien, "una programacion que se repite no guarda el tipo 'correctivo'");
            if (!dryRun && !repite)
            {
                r = await Crear(false);
                if (!r.Exito) { l.Problema(f, quien, r.Mensaje); continue; }
            }
            else if (!dryRun)
            {
                var (resp, respNombre, _) = l.Celda(f, res) is { } rn ? await PersonaAsync(db, http, rn, ct) : default;
                var (prov, provNombre, _) = l.Celda(f, pro) is { } pn ? await PersonaAsync(db, http, pn, ct) : default;
                if (!await l.GuardarAsync(db, f, quien, () => programaciones.CrearAsync(new CrearProgramacionRequest(titulo!, l.Celda(f, des), (PrioridadTarea)(int)prioridad.Value, null, cada, dia, null,
                    resp is { } rid ? new[] { new ResponsableProgramacionDto(rid, respNombre!) } : null, a.EsZona ? "zona" : "equipo", a.Id, a.Nombre, ProveedorId: prov, ProveedorNombre: provNombre), usuario, ct), ct)) continue;
            }
            if (repite) seRepiten++; else unaVez++;
            l.Hecha($"{titulo} - {a.Nombre}, {(repite ? $"{cada.ToString().ToLowerInvariant()} desde el {dia:yyyy-MM-dd}" : $"una vez, el {dia:yyyy-MM-dd}")}");
        }
        var partes = new List<string> { $"{unaVez} son de una sola vez y {seRepiten} se repiten" };
        if (unaVez > 0) partes.Add("los de una vez crean ya su tarea en el tablero General y el sistema avisa dentro de la app");
        if (seRepiten > 0) partes.Add("los que se repiten crean su tarea sola cuando llega cada fecha");
        return l.Respuesta(dryRun, "mantenimientos", "mantenimientos programados", string.Join("; ", partes));
    }

    /// <summary>"cada 3 meses", "Trimestral", "una vez"... Vacio = una sola vez. Null = no se entendio.</summary>
    public static PeriodicidadProgramacion? Frecuencia(string? s) => Norm(s) switch
    {
        "" or "unavez" or "unica" or "unavezsolamente" or "no" or "nosepite" or "noserepite" or "nunca" or "puntual" => PeriodicidadProgramacion.Unica,
        "diaria" or "diario" or "cadadia" or "todoslosdias" => PeriodicidadProgramacion.Diaria,
        "semanal" or "cadasemana" or "cada7dias" or "cada8dias" => PeriodicidadProgramacion.Semanal,
        "quincenal" or "cadaquincena" or "cada15dias" => PeriodicidadProgramacion.Quincenal,
        "mensual" or "cadames" or "cada30dias" or "todoslosmeses" => PeriodicidadProgramacion.Mensual,
        "bimestral" or "bimensual" or "cada2meses" or "cadadosmeses" => PeriodicidadProgramacion.Bimestral,
        "trimestral" or "cada3meses" or "cadatresmeses" => PeriodicidadProgramacion.Trimestral,
        "semestral" or "cada6meses" or "cadaseismeses" => PeriodicidadProgramacion.Semestral,
        "anual" or "cadaano" or "cada12meses" or "unavezalano" => PeriodicidadProgramacion.Anual,
        _ => null,
    };

    private static string Corto(string s, int max = 70) => s.Length <= max ? s : s[..max].TrimEnd() + "...";

    // =============================== el lote ===============================

    /// <summary>Filas elegidas del archivo y lo que paso con cada una.</summary>
    private sealed class Lote
    {
        private readonly PatyTabla _tabla;
        private readonly Dictionary<object?[], int> _numero = new(ReferenceEqualityComparer.Instance as IEqualityComparer<object?[]>);
        private readonly System.Diagnostics.Stopwatch _reloj = System.Diagnostics.Stopwatch.StartNew();
        private int _pendientes;
        private readonly List<string> _hechas = new(), _problemas = new(), _avisos = new();

        private Lote(PatyTabla tabla, List<object?[]> filas)
        {
            (_tabla, Filas) = (tabla, filas);
            for (var i = 0; i < tabla.Filas.Count; i++) _numero[tabla.Filas[i]] = i + 1;
        }

        public List<object?[]> Filas { get; }
        public int Total => _hechas.Count;

        public static async Task<Lote> AbrirAsync(PropiaDbContext db, IHttpContextAccessor http, Guid archivoId, string? hoja, List<PatyFiltro>? filtros, int max, string que, CancellationToken ct)
        {
            var t = await PatyArchivoTools.TablaAsync(db, http, archivoId, hoja, ct);
            var filas = PatyTablas.Filtrar(t, filtros);
            if (filas.Count == 0) throw new InvalidOperationException("Ninguna fila cumple esas condiciones.");
            if (filas.Count > max) throw new InvalidOperationException($"Son {filas.Count} filas y el maximo es {max} {que} por vez. Filtra el archivo o hazlo por partes.");
            return new Lote(t, filas);
        }

        public int Exigida(string nombre) => PatyTablas.ColumnaExigida(_tabla, nombre);
        public int? Opcional(string? nombre) => string.IsNullOrWhiteSpace(nombre) ? null : Exigida(nombre);
        public string? Celda(object?[] fila, int? columna) => columna is { } c && PatyTablas.Texto(fila[c]).Trim() is { Length: > 0 } s ? s : null;

        /// <summary>true = esta fila se deja para la proxima. Siempre avanza al menos una.</summary>
        public bool SinTiempo(bool dryRun)
        {
            if (dryRun || _hechas.Count == 0 || _reloj.Elapsed < TiempoLote) return false;
            _pendientes++;
            return true;
        }

        public void Hecha(string texto) => _hechas.Add(texto);
        public void Aviso(string quien, string texto) => _avisos.Add($"{quien}: {texto}");
        public void Problema(object?[] fila, string? quien, string motivo) => _problemas.Add($"fila {_numero[fila]}{(quien is null ? "" : $" ({quien})")}: {motivo}");

        /// <summary>Guarda una fila. Si el modulo la rechaza queda como problema y el lote sigue (EF deshace solo esa fila).</summary>
        public async Task<bool> GuardarAsync<T>(PropiaDbContext db, object?[] fila, string quien, Func<Task<T>> guardar, CancellationToken ct)
        {
            var avisos = _avisos.Count;
            try { await guardar(); return true; }
            catch (InvalidOperationException ex) { Problema(fila, quien, ex.Message); }
            catch (DbUpdateException) { Problema(fila, quien, "no se pudo guardar: algun texto o valor es demasiado largo"); }
            finally { db.ChangeTracker.Clear(); }
            _avisos.RemoveRange(avisos, _avisos.Count - avisos);   // los avisos de una fila que no se creo sobran
            return false;
        }

        public ResultadoCreacionMcp Respuesta(bool dryRun, string plural, string hecho, string? decir)
        {
            if (_hechas.Count == 0) return Fail(dryRun, $"Ninguna fila sirve. {string.Join("; ", _problemas.Take(8))}{(_problemas.Count > 8 ? $"; y {_problemas.Count - 8} mas" : "")}");
            var resumen = new { total = _hechas.Count, ejemplos = _hechas.Take(8), conProblemas = _problemas.Count, problemas = _problemas.Take(10), conAvisos = _avisos.Count, avisos = _avisos.Take(10) };
            var fuera = _problemas.Count > 0 ? $" {_problemas.Count} fila(s) no se {(dryRun ? "crearian" : "crearon")}." : "";
            return new ResultadoCreacionMcp(dryRun, true, dryRun
                ? $"Propuesta (aun sin crear): {_hechas.Count} {plural}.{fuera} DILE al usuario antes del boton cuantos son, algunos ejemplos, las filas con problemas y los avisos{(decir is null ? "" : $"; y que {decir}")}. Vuelve a llamar con dryRun=false y los MISMOS datos para crearlos."
                : $"{_hechas.Count} {hecho}.{fuera} Dile al usuario cuantos quedaron y que filas no.{(_pendientes == 0 ? "" : $" Faltaron {_pendientes} filas por tiempo: DILE que te lo pida otra vez con este mismo archivo para seguir; lo ya creado no se repite.")}", resumen);
        }
    }
}

/// <summary>Lo que se radicaria, tal como lo ve el modelo en la propuesta.</summary>
internal sealed record PropuestaPqrsd(string Tipo, string Categoria, string Solicitante, string? Unidad, string? Medio, bool IdentidadReservada, string Descripcion);
