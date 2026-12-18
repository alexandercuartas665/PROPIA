using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.Directorio;
using Propia.Application.MiCopropiedad;
using Propia.Application.Porteria;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.Directorio;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.MiCopropiedad;

/// <summary>
/// Importa la plantilla multi-hoja y carga en VARIAS copropiedades del cliente. Reusa
/// IMiCopropiedadService / IPorteriaService (validacion, RLS, bitacora). Cambia el contexto de
/// tenant por copropiedad para que cada escritura caiga en la copropiedad correcta.
/// </summary>
public sealed class UnidadesCargaImportService : IUnidadesCargaImportService
{
    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IHttpContextAccessor _http;
    private readonly IMiCopropiedadService _mi;
    private readonly IPorteriaService _porteria;
    private readonly IDirectorioService _dir;

    public UnidadesCargaImportService(PropiaDbContext db, ITenantContext tenant, IHttpContextAccessor http,
        IMiCopropiedadService mi, IPorteriaService porteria, IDirectorioService dir)
    {
        _db = db;
        _tenant = tenant;
        _http = http;
        _mi = mi;
        _porteria = porteria;
        _dir = dir;
    }

    public async Task<ConteoCargaDto> ContarAsync(Stream contenidoXlsx, CancellationToken ct)
    {
        using var wb = ExcelEntrada.Abrir(contenidoXlsx);
        var per = LeerHoja(wb, "PERSONAS").Count;
        var mas = LeerHoja(wb, "MASCOTAS").Count;
        var veh = LeerHoja(wb, "VEHICULOS").Count;
        // Copropiedad activa: el filtro de tenant (y RLS) ya acota cada conteo.
        var perAct = await _db.UnidadPersonas.CountAsync(ct);
        var masAct = await _db.UnidadMascotas.CountAsync(ct);
        var vehAct = await _db.VehiculosAutorizados.CountAsync(v => v.Activo, ct);
        return new ConteoCargaDto(per, mas, veh, perAct, masAct, vehAct);
    }

    public async Task<ResultadoCargaUnidades> ImportarAsync(Stream contenidoXlsx, CancellationToken ct, bool forzarTenantActual = false, bool reemplazarDependientes = false)
    {
        var errores = new List<CargaUnidadesError>();
        using var wb = ExcelEntrada.Abrir(contenidoXlsx);   // .xlsx o .xls

        var copros = await CopropiedadesDelClienteAsync(ct);   // nombreLower -> tenantId
        var tenantOriginal = _tenant.CurrentTenantId;

        var unidades = LeerHoja(wb, "UNIDADES PRIVADAS");
        var personas = LeerHoja(wb, "PERSONAS");
        var vehiculos = LeerHoja(wb, "VEHICULOS");
        var mascotas = LeerHoja(wb, "MASCOTAS");
        var zonas = LeerHoja(wb, "ZONAS COMUNES");
        var equipos = LeerHoja(wb, "EQUIPOS");
        // Terceros se procesan aparte (no por grupo de copropiedad): un tercero puede ir a "Todas las
        // copropiedades" o a una sola, y su columna COPROPIEDAD NO debe crear grupos en el loop.
        var terceros = LeerHoja(wb, "TERCEROS");

        // Columnas de campos dinamicos ([Label]) de cada hoja: se calculan UNA vez (los encabezados
        // son los mismos para todas las filas) y solo si existen se consultan los catalogos.
        // TERCEROS queda fuera: su catalogo (TerceroCamposDefiniciones) es de las EMPLEADAS de una
        // unidad, y esta hoja carga terceros del DIRECTORIO (empresa/persona global + vinculo), que
        // no crean el registro de empleada al que colgarle el valor.
        var dinUni = LabelsDinamicos(unidades);
        var dinPer = LabelsDinamicos(personas);
        var dinVeh = LabelsDinamicos(vehiculos);
        var dinMas = LabelsDinamicos(mascotas);
        var dinZon = LabelsDinamicos(zonas);
        var dinEqu = LabelsDinamicos(equipos);
        // Avisos ya emitidos ("hoja|label"): una columna [X] desconocida se reporta UNA vez por hoja,
        // no una por fila (hay cargas de 200+ filas) ni una por copropiedad.
        var avisados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var nombresCopro = unidades.Concat(personas).Concat(vehiculos).Concat(mascotas).Concat(zonas).Concat(equipos)
            .Select(r => Val(r.Row, "COPROPIEDAD"))
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        int nCopro = 0, nUni = 0, nUniAct = 0, nAnexo = 0, nPer = 0, nVeh = 0, nMas = 0, nZon = 0, nEqu = 0, nTer = 0;

        // Grupos a procesar. Modo normal: un grupo por cada nombre de COPROPIEDAD de la plantilla
        // (resuelto contra las copropiedades del cliente). Modo onboarding (forzarTenantActual):
        // un solo grupo con el tenant activo, tomando TODAS las filas sin mirar la columna COPROPIEDAD.
        // SoloVacias: grupo del tenant activo que recoge las filas SIN COPROPIEDAD (archivos de una sola
        // copropiedad, o plantillas antiguas sin esa columna) para que se carguen en la copropiedad activa.
        var grupos = new List<(string Nombre, Guid Tid, bool Todas, bool SoloVacias)>();
        if (forzarTenantActual && _tenant.CurrentTenantId is { } actual)
        {
            grupos.Add(("", actual, true, false));
        }
        else
        {
            foreach (var nombre in nombresCopro)
            {
                if (!copros.TryGetValue(nombre.ToLowerInvariant(), out var tid))
                {
                    errores.Add(new("GENERAL", 0, $"Copropiedad '{nombre}' no existe o no la administras."));
                    continue;
                }
                grupos.Add((nombre, tid, false, false));
            }
            // Filas sin COPROPIEDAD -> a la copropiedad ACTIVA (si hay una y no es ya un grupo).
            var hayVacias = unidades.Concat(personas).Concat(vehiculos).Concat(mascotas).Concat(zonas).Concat(equipos)
                .Any(r => string.IsNullOrWhiteSpace(Val(r.Row, "COPROPIEDAD")));
            if (hayVacias && _tenant.CurrentTenantId is { } act2 && grupos.All(g => g.Tid != act2))
                grupos.Add(("(copropiedad activa)", act2, false, true));
        }

        foreach (var (nombre, tid, todas, soloVacias) in grupos)
        {
            await SetTenantSqlAsync(tid, ct);   // fija tenant en EF y en la sesion SQL (RLS)
            nCopro++;
            // Predicado de pertenencia de una fila a este grupo (por nombre, todas, o solo vacias).
            bool Coincide(Dictionary<string, string> row) => todas
                || (soloVacias ? string.IsNullOrWhiteSpace(Val(row, "COPROPIEDAD")) : Eq(Val(row, "COPROPIEDAD"), nombre));

            // Catalogos de campos dinamicos de ESTA copropiedad (las definiciones son por tenant, y
            // el tenant ya quedo fijado arriba). Solo se consultan si la hoja trae columnas [Label].
            var defsUni = dinUni.Count == 0 ? SinCampos : Catalogo(await _mi.ListCamposDefinicionAsync(ct), d => d.Id, d => d.Label, d => d.Tipo, d => d.Opciones);
            var defsPer = dinPer.Count == 0 ? SinCampos : Catalogo(await _mi.ListCamposDefPersonaAsync(ct), d => d.Id, d => d.Label, d => d.Tipo, d => d.Opciones);
            var defsVeh = dinVeh.Count == 0 ? SinCampos : Catalogo(await _mi.ListCamposDefVehiculoAsync(ct), d => d.Id, d => d.Label, d => d.Tipo, d => d.Opciones);
            var defsMas = dinMas.Count == 0 ? SinCampos : Catalogo(await _mi.ListCamposDefMascotaAsync(ct), d => d.Id, d => d.Label, d => d.Tipo, d => d.Opciones);
            var defsZon = dinZon.Count == 0 ? SinCampos : Catalogo(await _mi.ListCamposDefZonaAsync(ct), d => d.Id, d => d.Label, d => d.Tipo, d => d.Opciones);
            var defsEqu = dinEqu.Count == 0 ? SinCampos : Catalogo(await _mi.ListCamposDefEquipoAsync(ct), d => d.Id, d => d.Label, d => d.Tipo, d => d.Opciones);

            // Importador ALIAS-AWARE: mapa {encabezado-alias del tenant -> encabezado canonico} por hoja.
            // Si la copropiedad renombro un campo, el usuario puede haber escrito el encabezado con SU nombre;
            // se traduce a la clave canonica que el resto del importador espera. Guarda de colision incluida
            // (un alias que choca con el canonico de otro campo NO se mapea: gana el canonico). Se cargan por
            // grupo porque los alias son por tenant (ya fijado arriba).
            var aliasPer = await MapaAliasAsync("personas", ClavesCanonicasPersona, ct);
            var aliasVeh = await MapaAliasAsync("vehiculos", ClavesCanonicasVehiculo, ct);
            var aliasMas = await MapaAliasAsync("mascotas", ClavesCanonicasMascota, ct);

            // Tipos de unidad PROPIOS de ESTA copropiedad (nombre -> id), para resolver la columna TIPO.
            // Son por tenant, igual que los campos dinamicos, y el tenant ya quedo fijado arriba.
            var tiposPropios = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            foreach (var tp in await _db.TiposUnidadCustom.AsNoTracking()
                         .Select(t => new { t.Id, t.Nombre }).ToListAsync(ct))
                tiposPropios.TryAdd((tp.Nombre ?? "").Trim(), tp.Id);

            var numeroToId = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            var idxCodigo = await BuildUnidadIndexAsync(ct);   // unidades existentes por Numero y por codigo TORRE-NUMERO
            var anexosPend = new List<(int Fila, string Principal, string Asociada)>();

            // ---- Unidades ----
            // Los ANEXOS (AGRUPACION=3) se procesan al final: asi su principal, si viene en este mismo
            // archivo, ya existe cuando les toca, y un anexo sin donde colgarse se rechaza ANTES de
            // crearlo. OrderBy es estable: dentro de cada bloque se conserva el orden del archivo.
            var filasUnidades = unidades.Where(r => Coincide(r.Row))
                .OrderBy(r => EsAnexo(r.Row) ? 1 : 0).ToList();
            foreach (var (row, fila) in filasUnidades)
            {
                try
                {
                    _db.ChangeTracker.Clear();   // evita que el tracker crezca (DetectChanges O(n^2))
                    var numero = Val(row, "UNIDAD PRIVADA").Trim();
                    if (numero.Length == 0) { errores.Add(new("UNIDADES PRIVADAS", fila, "Falta UNIDAD PRIVADA")); continue; }
                    // Anexo: la PRINCIPAL es obligatoria y tiene que resolver (creada en esta carga o ya
                    // existente). Sin eso la fila NO se carga y se reporta. Antes, sin PRINCIPAL la unidad
                    // entraba como individual en silencio, y con una principal inexistente quedaba creada
                    // y suelta (el error solo salia en la pasada de vinculos).
                    var principal = Val(row, "PRINCIPAL").Trim();
                    var esAnexo = EsAnexo(row);
                    if (esAnexo)
                    {
                        if (principal.Length == 0)
                        {
                            errores.Add(new("UNIDADES PRIVADAS", fila,
                                $"Anexo '{numero}' sin PRINCIPAL: no se cargo. Indica el codigo de su unidad principal."));
                            continue;
                        }
                        if (Eq(principal, numero))
                        {
                            errores.Add(new("UNIDADES PRIVADAS", fila, $"Anexo '{numero}': no puede ser su propia principal. No se cargo."));
                            continue;
                        }
                        if (ResolverUnidad(principal, numeroToId, idxCodigo) == Guid.Empty)
                        {
                            errores.Add(new("UNIDADES PRIVADAS", fila,
                                $"Anexo '{numero}': la principal '{principal}' no existe en el archivo ni en la copropiedad. No se cargo."));
                            continue;
                        }
                    }
                    // TIPO puede ser del sistema (por nombre de enum o por su etiqueta, "Cuarto util")
                    // o PROPIO de la copropiedad. null = la columna no vino o vino vacia -> no se toca
                    // el tipo que ya tiene la unidad. Un texto que no resuelve es un ERROR de la fila:
                    // antes caia en Apartamento sin avisar, y quedaba mal clasificada para siempre.
                    var tipoTexto = Val(row, "TIPO").Trim();
                    (TipoUnidad Tipo, Guid? Custom)? tipoRes = null;
                    if (tipoTexto.Length > 0)
                    {
                        if (TiposUnidadCatalogo.TryResolver(tipoTexto, out var tSis))
                            tipoRes = (tSis, null);
                        else if (tiposPropios.TryGetValue(tipoTexto, out var propioId))
                            tipoRes = (TipoUnidad.Apartamento, propioId);   // el propio se guarda en TipoCustomId
                        else
                        {
                            errores.Add(new("UNIDADES PRIVADAS", fila,
                                $"TIPO '{tipoTexto}' no existe en esta copropiedad (ni del sistema ni propio). "
                                + "Revisa la lista desplegable de la columna TIPO."));
                            continue;
                        }
                    }
                    // COEFICIENTE vacio: al actualizar se conserva el que tenia (como los demas campos);
                    // al crear queda en 0 y se avisa en el resultado (no se rechaza la fila).
                    var coefTxt = Val(row, "COEFICIENTE");
                    var coefVacio = string.IsNullOrWhiteSpace(coefTxt);
                    var coef = ParseDecimal(coefTxt);
                    var matricula = NullIfEmpty(Val(row, "MATRICULA"));
                    var refPago = NullIfEmpty(Val(row, "REF PAGO"));
                    // Modulos contributivos: la plantilla solo trae las columnas de los campos
                    // activos de la copropiedad, asi que una columna ausente se lee como celda
                    // vacia -> null (y en la actualizacion no pisa el valor existente).
                    var mod1 = ParseDecimalNull(Val(row, "MODULO CONTRIBUTIVO 1"));
                    var mod2 = ParseDecimalNull(Val(row, "MODULO CONTRIBUTIVO 2"));
                    var mod3 = ParseDecimalNull(Val(row, "MODULO CONTRIBUTIVO 3"));
                    var mod4 = ParseDecimalNull(Val(row, "MODULO CONTRIBUTIVO 4"));
                    var mod5 = ParseDecimalNull(Val(row, "MODULO CONTRIBUTIVO 5"));
                    // Resto de campos de sistema que la copropiedad puede activar. Se leen por el
                    // encabezado del catalogo unico (UnidadCamposSistema), asi que cualquier campo que
                    // la plantilla emita por estar visible se puede importar. Todos son opcionales:
                    // null = la columna no vino o vino vacia -> no pisa lo que ya tiene la unidad.
                    var estado = NullIfEmpty(Val(row, "ESTADO"));
                    var area = ParseDecimalNull(Val(row, "AREA"));
                    var piso = ParseIntNull(Val(row, "PISO"));
                    var habitaciones = ParseIntNull(Val(row, "HABITACIONES"));
                    var banos = ParseIntNull(Val(row, "BANOS"));
                    var parqueaderos = ParseIntNull(Val(row, "PARQUEADEROS"));
                    var pagaAdmin = ParseSiNoNull(Val(row, "PAGA ADMIN"));
                    var cuota = ParseDecimalNull(Val(row, "CUOTA MENSUAL"));
                    var observaciones = NullIfEmpty(Val(row, "OBSERVACIONES"));

                    // Modo MODULO (recarga desde Unidades Privadas): si la unidad ya existe (por su
                    // numero exacto), se ACTUALIZA en vez de crear. Solo se pisa lo que la plantilla
                    // trae con valor; una columna ausente o vacia conserva el dato actual (la torre
                    // no se toca nunca: no hay columna para ella).
                    // Modo ONBOARDING (todas): siempre crea (la copropiedad es nueva).
                    var existente = todas
                        ? null
                        : await _db.UnidadesPrivadas.FirstOrDefaultAsync(x => x.Numero == numero, ct);
                    if (existente is not null)
                    {
                        var upd = new ActualizarUnidadRequest(
                            existente.Numero, tipoRes?.Tipo ?? existente.Tipo, piso ?? existente.Piso,
                            coefVacio ? existente.CoeficientePropiedad : coef, area ?? existente.AreaM2,
                            habitaciones ?? existente.Habitaciones, banos ?? existente.Banos,
                            parqueaderos ?? existente.Parqueaderos,
                            estado ?? existente.Estado, observaciones ?? existente.Observaciones,
                            matricula ?? existente.MatriculaInmobiliaria, pagaAdmin ?? existente.PagaAdministracion,
                            cuota ?? existente.CuotaMensual, refPago ?? existente.ReferenciaPago,
                            // Si la fila trae TIPO manda ese (y limpia el propio cuando eligio uno del
                            // sistema); si no trae, se conserva el que tenia. Antes no se enviaba nunca,
                            // asi que cada recarga borraba el tipo propio de la unidad.
                            TipoCustomId: tipoRes is { } tr ? tr.Custom : existente.TipoCustomId,
                            ModuloContributivo1: mod1 ?? existente.ModuloContributivo1,
                            ModuloContributivo2: mod2 ?? existente.ModuloContributivo2,
                            ModuloContributivo3: mod3 ?? existente.ModuloContributivo3,
                            ModuloContributivo4: mod4 ?? existente.ModuloContributivo4,
                            ModuloContributivo5: mod5 ?? existente.ModuloContributivo5);
                        await _mi.ActualizarUnidadAsync(existente.Id, upd, ct);
                        numeroToId[numero] = existente.Id;
                        nUniAct++;
                    }
                    else
                    {
                        var req = new CrearUnidadRequest(
                            numero, tipoRes?.Tipo ?? TipoUnidad.Apartamento, piso,
                            coef, area, habitaciones, banos, parqueaderos,
                            estado, observaciones,
                            matricula, pagaAdmin ?? true, cuota, refPago,
                            TipoCustomId: tipoRes?.Custom,
                            ModuloContributivo1: mod1, ModuloContributivo2: mod2,
                            ModuloContributivo3: mod3, ModuloContributivo4: mod4,
                            ModuloContributivo5: mod5);
                        var creada = await _mi.CrearUnidadAsync(req, ct);
                        numeroToId[numero] = creada.Id;
                        nUni++;
                        if (coefVacio)
                            errores.Add(new("UNIDADES PRIVADAS", fila,
                                $"Aviso: la unidad '{numero}' no tra\u00eda COEFICIENTE y qued\u00f3 con 0 %. Corr\u00edgelo en la tabla de Unidades."));
                    }

                    // Campos dinamicos [Label] de la unidad: mismo camino al crear y al actualizar
                    // (numeroToId ya tiene el id en ambos casos).
                    var unidadId = numeroToId[numero];
                    await EscribirDinamicosAsync("UNIDADES PRIVADAS", row, fila, defsUni,
                        (d, v) => _mi.SetCampoValorUnidadAsync(unidadId, d, new SetCampoValorRequest(v), ct),
                        errores, avisados);

                    if (esAnexo) anexosPend.Add((fila, principal, numero));
                }
                catch (Exception ex) { errores.Add(new("UNIDADES PRIVADAS", fila, Fallo(ex))); }
            }

            // ---- Anexos (2a pasada: ya existen ambas unidades) ----
            // IDEMPOTENTE: en una recarga los vinculos de la carga anterior siguen existiendo (las
            // unidades hacen upsert, no se borran). Si la asociada ya esta vinculada al MISMO principal
            // se omite sin error; si cambio el principal y el usuario pidio "eliminar y cargar de nuevo"
            // se re-apunta; si no, se reporta el conflicto real.
            foreach (var (fila, principal, asociada) in anexosPend)
            {
                try
                {
                    _db.ChangeTracker.Clear();
                    var pid = numeroToId.GetValueOrDefault(principal);
                    if (pid == Guid.Empty) idxCodigo.TryGetValue(principal, out pid);
                    var aid = numeroToId.GetValueOrDefault(asociada);
                    if (aid == Guid.Empty) idxCodigo.TryGetValue(asociada, out aid);
                    if (pid == Guid.Empty || aid == Guid.Empty)
                    {
                        errores.Add(new("UNIDADES PRIVADAS", fila, $"Anexo: no se encontro la principal '{principal}'.")); continue;
                    }
                    var existente = await _db.UnidadVinculos.FirstOrDefaultAsync(v => v.UnidadAsociadaId == aid, ct);
                    if (existente is not null)
                    {
                        if (existente.UnidadPrincipalId == pid) { nAnexo++; continue; }   // ya correcto: no re-crea
                        if (reemplazarDependientes)
                        {
                            _db.UnidadVinculos.Remove(existente);
                            await _db.SaveChangesAsync(ct);
                            _db.ChangeTracker.Clear();
                        }
                        else
                        {
                            errores.Add(new("UNIDADES PRIVADAS", fila, $"La unidad {asociada} ya esta asociada a otra unidad.")); continue;
                        }
                    }
                    // El anexo trae su propio coeficiente en la plantilla y ese coeficiente debe sumar en
                    // la cuota consolidada de su principal (RN-09): el vinculo nace con "incluye en
                    // facturacion", igual que al crearlo desde la ficha. Antes nacia en false y el
                    // coeficiente del anexo quedaba por fuera de la cuota.
                    await _mi.CrearVinculoAsync(pid, new CrearVinculoUnidadRequest(aid, true), ct);
                    nAnexo++;
                }
                catch (Exception ex) { errores.Add(new("UNIDADES PRIVADAS", fila, Fallo(ex))); }
            }

            // ---- Personas (reemplazo si aplica) ----
            var personasGrp = Traducir(personas.Where(r => Coincide(r.Row)), aliasPer);
            if (await ReemplazarSiAplicaAsync("PERSONAS", personasGrp.Count > 0, reemplazarDependientes,
                    c => _db.UnidadPersonas.ExecuteDeleteAsync(c), errores, ct))
            foreach (var (row, fila) in personasGrp)
            {
                try
                {
                    _db.ChangeTracker.Clear();
                    var uid = ResolverUnidad(Val(row, "UNIDAD PRIVADA"), numeroToId, idxCodigo);
                    if (uid == Guid.Empty) { errores.Add(new("PERSONAS", fila, $"Unidad '{Val(row, "UNIDAD PRIVADA")}' no encontrada")); continue; }
                    var doc = Val(row, "IDENTIFICACION").Trim();
                    if (doc.Length == 0) { errores.Add(new("PERSONAS", fila, "Falta IDENTIFICACION")); continue; }
                    var (nombres, apellidos) = SplitNombre(Val(row, "NOMBRE"));
                    // R14: TIPO ID se respeta al crear la persona (antes quedaba siempre CC).
                    var tipoIdTxt = Val(row, "TIPO ID").Trim();
                    TipoDocumento? tipoDocPer = tipoIdTxt.Length == 0 ? null : ParseTipoDocumentoONull(tipoIdTxt);
                    if (tipoIdTxt.Length > 0 && tipoDocPer is null)
                        errores.Add(new("PERSONAS", fila, $"Aviso: TIPO ID '{tipoIdTxt}' no es v\u00e1lido; se tom\u00f3 CC."));
                    var req = new AgregarPersonaUnidadRequest(
                        doc, nombres, apellidos, NullIfEmpty(Val(row, "EMAIL")), NullIfEmpty(Val(row, "TELEFONO")),
                        ParseEnum(Val(row, "TIPO RESIDENTE"), RolUnidadPersona.Propietario),
                        TipoDocumento: tipoDocPer);
                    // El id de la persona-unidad es la clave de sus campos dinamicos: antes se
                    // descartaba el DTO devuelto.
                    var creadaPer = await _mi.AgregarPersonaUnidadAsync(uid, req, ct);
                    nPer++;
                    // SEXO -> Persona.Genero y FECHA NACIMIENTO -> Persona.FechaNacimiento. La Persona es
                    // GLOBAL (compartida entre copropiedades): se escribe como MERGE, celda VACIA NO pisa el
                    // dato que otra copropiedad pudo haber puesto (guarda pedida en la revision).
                    var gen = ParseGenero(Val(row, "SEXO"));
                    var fnac = ParseFechaNac(Val(row, "FECHA NACIMIENTO"));
                    if ((gen is not null || fnac is not null) && creadaPer.PersonaId != Guid.Empty)
                    {
                        var persona = await _db.Personas.FirstOrDefaultAsync(p => p.Id == creadaPer.PersonaId, ct);
                        if (persona is not null)
                        {
                            if (gen is not null) persona.Genero = gen;
                            if (fnac is not null) persona.FechaNacimiento = fnac;
                            await _db.SaveChangesAsync(ct);
                            _db.ChangeTracker.Clear();
                        }
                    }
                    await EscribirDinamicosAsync("PERSONAS", row, fila, defsPer,
                        (d, v) => _mi.SetCampoValorPersonaDefAsync(creadaPer.Id, d, new SetCampoValorRequest(v), ct),
                        errores, avisados);
                }
                catch (InvalidOperationException ex) when (!reemplazarDependientes && ex.Message.StartsWith("Esta persona ya es", StringComparison.Ordinal))
                {
                    // Modo agregar: la persona ya estaba con ese rol en la unidad; no es un error.
                    errores.Add(new("PERSONAS", fila, "Aviso: " + ex.Message + " Se dejo como estaba."));
                }
                catch (Exception ex) { errores.Add(new("PERSONAS", fila, Fallo(ex))); }
            }

            // ---- Vehiculos (reemplazo si aplica) ----
            // Los vehiculos NO se borran (su historial de porteria en registros_vehiculo es append-only,
            // RN-10, y un DELETE dispararia un UPDATE prohibido por el FK SET NULL). Se DESACTIVAN los
            // activos (soft-delete): eso preserva la auditoria y libera la placa para los nuevos.
            // En la recarga (reemplazar) se DESACTIVAN los vehiculos de porteria (soft-delete, RN-10) y
            // ADEMAS se limpian las placas habilitadas de la unidad (unidad_placas), que es lo que muestra
            // el modal de consulta de la unidad; asi la recarga las repone sin duplicar.
            var vehiculosGrp = Traducir(vehiculos.Where(r => Coincide(r.Row)), aliasVeh);
            if (await ReemplazarSiAplicaAsync("VEHICULOS", vehiculosGrp.Count > 0, reemplazarDependientes,
                    async c =>
                    {
                        var n = await _db.VehiculosAutorizados.Where(v => v.Activo)
                            .ExecuteUpdateAsync(s => s.SetProperty(v => v.Activo, false), c);
                        await _db.UnidadPlacas.ExecuteDeleteAsync(c);
                        return n;
                    }, errores, ct))
            {
                // Espejo de las placas ya existentes para no duplicar (no hay unique en unidad+placa).
                // Guarda tambien el Id: es la clave de los campos dinamicos de vehiculo, y en una
                // recarga sin reemplazo la placa ya existe (no se vuelve a insertar) pero sus campos
                // dinamicos SI deben actualizarse.
                var placasVistas = new Dictionary<string, Guid>();
                foreach (var p in await _db.UnidadPlacas.AsNoTracking()
                             .Select(p => new { p.Id, p.UnidadId, p.Placa }).ToListAsync(ct))
                    placasVistas.TryAdd(p.UnidadId + "|" + p.Placa, p.Id);
                foreach (var (row, fila) in vehiculosGrp)
                {
                    try
                    {
                        _db.ChangeTracker.Clear();
                        var uid = ResolverUnidad(Val(row, "UNIDAD PRIVADA"), numeroToId, idxCodigo);
                        if (uid == Guid.Empty) { errores.Add(new("VEHICULOS", fila, $"Unidad '{Val(row, "UNIDAD PRIVADA")}' no encontrada")); continue; }
                        var placa = Val(row, "PLACA").Trim();
                        if (placa.Length == 0) { errores.Add(new("VEHICULOS", fila, "Falta PLACA")); continue; }
                        var tipoVeh = ParseEnum(Val(row, "TIPO DE VEHICULO"), TipoVehiculo.Automovil);
                        await _porteria.CrearVehiculoAutorizadoAsync(new CrearVehiculoRequest(
                            uid, placa, tipoVeh,
                            NullIfEmpty(Val(row, "MARCA")), NullIfEmpty(Val(row, "MODELO")), NullIfEmpty(Val(row, "COLOR")), null), ct);
                        nVeh++;
                        // Placa habilitada de la unidad (lo que lee la ficha/modal de la unidad). Igual que
                        // agregar a mano en el modal: placa en mayusculas, max 15, mismo enum de tipo.
                        var placaUp = placa.ToUpperInvariant();
                        if (placaUp.Length > 15) placaUp = placaUp[..15];
                        var clavePlaca = uid + "|" + placaUp;
                        if (!placasVistas.TryGetValue(clavePlaca, out var placaId))
                        {
                            // Porteria ya creo la placa habilitada como espejo (VehiculosSync); se toma su Id.
                            var espejo = await VehiculosSync.PlacaDeAsync(_db, uid, VehiculosSync.Normalizar(placa), ct);
                            if (espejo is null)
                            {
                                espejo = new UnidadPlaca { UnidadId = uid, Placa = VehiculosSync.Normalizar(placa), TipoVehiculo = tipoVeh };
                                _db.UnidadPlacas.Add(espejo);
                                await _db.SaveChangesAsync(ct);
                            }
                            placaId = espejo.Id;
                            placasVistas[clavePlaca] = placaId;
                        }
                        // Campos dinamicos del vehiculo: cuelgan de la placa habilitada (unidad_placas).
                        await EscribirDinamicosAsync("VEHICULOS", row, fila, defsVeh,
                            (d, v) => _mi.SetCampoValorVehiculoDefAsync(placaId, d, new SetCampoValorRequest(v), ct),
                            errores, avisados);
                    }
                    catch (Exception ex) { errores.Add(new("VEHICULOS", fila, Fallo(ex))); }
                }
            }

            // ---- Mascotas (reemplazo si aplica) ----
            var mascotasGrp = Traducir(mascotas.Where(r => Coincide(r.Row)), aliasMas);
            if (await ReemplazarSiAplicaAsync("MASCOTAS", mascotasGrp.Count > 0, reemplazarDependientes,
                    c => _db.UnidadMascotas.ExecuteDeleteAsync(c), errores, ct))
            foreach (var (row, fila) in mascotasGrp)
            {
                try
                {
                    _db.ChangeTracker.Clear();
                    var uid = ResolverUnidad(Val(row, "UNIDAD PRIVADA"), numeroToId, idxCodigo);
                    if (uid == Guid.Empty) { errores.Add(new("MASCOTAS", fila, $"Unidad '{Val(row, "UNIDAD PRIVADA")}' no encontrada")); continue; }
                    var nom = NullIfEmpty(Val(row, "NOMBRE")) ?? "Mascota";
                    // Modo agregar: misma mascota (unidad + nombre) ya registrada -> no se duplica.
                    if (!reemplazarDependientes && await _db.UnidadMascotas.AnyAsync(m => m.UnidadId == uid && m.Nombre.ToLower() == nom.ToLower(), ct))
                    {
                        errores.Add(new("MASCOTAS", fila, $"Aviso: {nom} ya estaba registrada en {Val(row, "UNIDAD PRIVADA")}. Se dejo como estaba."));
                        continue;
                    }
                    // Antes se descartaba el DTO devuelto; su Id es la clave de los campos dinamicos.
                    var (tipoMas, tipoMasCustom) = ResolverTipoMascota(Val(row, "TIPO MASCOTA"));
                    var creadaMas = await _mi.AgregarMascotaUnidadAsync(uid, new CrearUnidadMascotaRequest(
                        nom, tipoMas, NullIfEmpty(Val(row, "RAZA")), tipoMasCustom), ct);
                    nMas++;
                    if (creadaMas is not null)
                        await EscribirDinamicosAsync("MASCOTAS", row, fila, defsMas,
                            (d, v) => _mi.SetCampoValorMascotaDefAsync(creadaMas.Id, d, new SetCampoValorRequest(v), ct),
                            errores, avisados);
                }
                catch (Exception ex) { errores.Add(new("MASCOTAS", fila, Fallo(ex))); }
            }

            // ---- Zonas comunes (reemplazo si aplica) ----
            var zonasGrp = zonas.Where(r => Coincide(r.Row)).ToList();
            if (await ReemplazarSiAplicaAsync("ZONAS COMUNES", zonasGrp.Count > 0, reemplazarDependientes,
                    c => _db.ZonasComunes.ExecuteDeleteAsync(c), errores, ct))
            foreach (var (row, fila) in zonasGrp)
            {
                try
                {
                    _db.ChangeTracker.Clear();
                    var nom = Val(row, "NOMBRE").Trim();
                    if (nom.Length == 0) { errores.Add(new("ZONAS COMUNES", fila, "Falta NOMBRE")); continue; }
                    var req = new CrearZonaComunRequest(
                        nom, ParseEnum(Val(row, "CATEGORIA"), CategoriaZonaComun.Otros),
                        NullIfEmpty(Val(row, "DESCRIPCION")), ParseSiNo(Val(row, "RESERVABLE")),
                        ParseDecimalNull(Val(row, "TARIFA RESERVA")), ParseIntNull(Val(row, "AFORO")),
                        null, NullIfEmpty(Val(row, "REGLAS DE USO")));
                    var creada = await _mi.CrearZonaComunAsync(req, ct);
                    var est = ParseEnum(Val(row, "ESTADO"), EstadoZonaComunMantenimiento.Activa);
                    if (est != EstadoZonaComunMantenimiento.Activa)
                        await _mi.CambiarEstadoZonaAsync(creada.Id, new CambiarEstadoZonaRequest(est), ct);
                    await EscribirDinamicosAsync("ZONAS COMUNES", row, fila, defsZon,
                        (d, v) => _mi.SetCampoValorZonaDefAsync(creada.Id, d, new SetCampoValorRequest(v), ct),
                        errores, avisados);
                    nZon++;
                }
                catch (Exception ex) { errores.Add(new("ZONAS COMUNES", fila, Fallo(ex))); }
            }

            // ---- Equipos y activos (reemplazo si aplica) ----
            var equiposGrp = equipos.Where(r => Coincide(r.Row)).ToList();
            if (await ReemplazarSiAplicaAsync("EQUIPOS", equiposGrp.Count > 0, reemplazarDependientes,
                    c => _db.EquiposActivos.ExecuteDeleteAsync(c), errores, ct))
            foreach (var (row, fila) in equiposGrp)
            {
                try
                {
                    _db.ChangeTracker.Clear();
                    var nom = Val(row, "NOMBRE").Trim();
                    if (nom.Length == 0) { errores.Add(new("EQUIPOS", fila, "Falta NOMBRE")); continue; }
                    var cat = ParseEnum(Val(row, "CATEGORIA"), CategoriaEquipo.Otros);
                    var tipo = ParseEnum(Val(row, "TIPO"), TipoElemento.Equipo);
                    var cant = Math.Max(1, ParseIntNull(Val(row, "CANTIDAD")) ?? 1);
                    var reservable = ParseSiNo(Val(row, "RESERVABLE"));
                    var creado = await _mi.CrearEquipoAsync(new CrearEquipoActivoRequest(nom, cat, tipo, cant, reservable), ct);

                    // Ficha completa (solo si viene algun dato adicional).
                    var modelo = NullIfEmpty(Val(row, "MODELO"));
                    var serie = NullIfEmpty(Val(row, "NUMERO DE SERIE"));
                    var ubic = NullIfEmpty(Val(row, "UBICACION"));
                    var obs = NullIfEmpty(Val(row, "OBSERVACIONES"));
                    var vida = ParseIntNull(Val(row, "VIDA UTIL"));
                    var valor = ParseDecimalNull(Val(row, "VALOR ADQUISICION"));
                    var prov = NullIfEmpty(Val(row, "PROVEEDOR"));
                    var fact = NullIfEmpty(Val(row, "NUMERO FACTURA"));
                    if (modelo != null || serie != null || ubic != null || obs != null || vida != null || valor != null || prov != null || fact != null)
                        await _mi.ActualizarEquipoAsync(creado.Id, new ActualizarEquipoActivoRequest(
                            nom, cat, tipo, cant, reservable, modelo, serie, null, null, ubic, obs, vida, null, valor, prov, fact), ct);

                    var est = ParseEnum(Val(row, "ESTADO"), EstadoEquipoActivo.Operativo);
                    if (est != EstadoEquipoActivo.Operativo)
                        await _mi.CambiarEstadoEquipoAsync(creado.Id, new CambiarEstadoEquipoRequest(est), ct);
                    await EscribirDinamicosAsync("EQUIPOS", row, fila, defsEqu,
                        (d, v) => _mi.SetCampoValorEquipoDefAsync(creado.Id, d, new SetCampoValorRequest(v), ct),
                        errores, avisados);
                    nEqu++;
                }
                catch (Exception ex) { errores.Add(new("EQUIPOS", fila, Fallo(ex))); }
            }
        }

        // ---- Terceros (Directorio) ----
        // Un tercero NO se relaciona con una unidad; solo con la copropiedad. La Persona/Empresa es
        // GLOBAL (dedup por documento/NIT) y se ASEGURA un vinculo en cada copropiedad destino
        // ("Todas las copropiedades" -> todas las del cliente). Las EMPRESAS se cargan por LOTES (NIT
        // es la unica restriccion unica, no hay email unico), evitando miles de round-trips. Las
        // PERSONAS van por fila porque su email es UNICO y un lote fallaria entero con un duplicado.
        {
            // 1) Parsear filas validas.
            var filasTer = new List<(int Fila, List<Guid> Destinos, bool EsEmpresa, string Doc, TipoDocumento TipoDoc, string Nombre, string? Email, string? Tel)>();
            foreach (var (row, fila) in terceros)
            {
                var cop = Val(row, "COPROPIEDAD").Trim();
                List<Guid> destinos;
                if (forzarTenantActual && _tenant.CurrentTenantId is { } a1) destinos = new() { a1 };
                else if (cop.Length == 0 && _tenant.CurrentTenantId is { } a2) destinos = new() { a2 };
                else if (cop.Length == 0) { errores.Add(new("TERCEROS", fila, "Falta COPROPIEDAD")); continue; }
                else if (Eq(cop, UnidadesPlantillaService.TodasLasCopropiedades)) destinos = copros.Values.Distinct().ToList();
                else if (copros.TryGetValue(cop.ToLowerInvariant(), out var tidc)) destinos = new() { tidc };
                else { errores.Add(new("TERCEROS", fila, $"Copropiedad '{cop}' no existe o no la administras.")); continue; }
                if (destinos.Count == 0) { errores.Add(new("TERCEROS", fila, "No hay copropiedades destino.")); continue; }
                var doc = Val(row, "IDENTIFICACION").Trim();
                if (doc.Length == 0) { errores.Add(new("TERCEROS", fila, "Falta IDENTIFICACION")); continue; }
                var tipoId = Val(row, "TIPO ID").Trim();
                filasTer.Add((fila, destinos, string.Equals(tipoId, "NIT", StringComparison.OrdinalIgnoreCase),
                    doc, ParseTipoDocumento(tipoId), Val(row, "NOMBRE").Trim(),
                    NullIfEmpty(Val(row, "EMAIL")), NullIfEmpty(Val(row, "TELEFONO"))));
            }

            // 2) EMPRESAS por LOTES (dedup por NIT).
            var empRows = filasTer.Where(f => f.EsEmpresa).ToList();
            if (empRows.Count > 0)
            {
                try
                {
                    static string NitDe(string d) => d.Replace(".", "").Replace("-", "").Trim();
                    var nits = empRows.Select(f => NitDe(f.Doc)).Where(n => n.Length > 0).Distinct().ToList();
                    var empPorNit = await _db.Empresas.IgnoreQueryFilters()
                        .Where(e => nits.Contains(e.Nit)).Select(e => new { e.Nit, e.Id })
                        .ToDictionaryAsync(x => x.Nit, x => x.Id, StringComparer.OrdinalIgnoreCase, ct);
                    var nuevasEmp = new List<Empresa>();
                    foreach (var f in empRows)
                    {
                        var nit = NitDe(f.Doc);
                        if (nit.Length == 0 || empPorNit.ContainsKey(nit)) continue;
                        var e = new Empresa
                        {
                            Nit = nit,
                            RazonSocial = string.IsNullOrWhiteSpace(f.Nombre) ? nit : f.Nombre,
                            Email = f.Email, Telefono = f.Tel,
                            EstadoDirectorio = EstadoDirectorio.Activo,
                            PerfilIncompleto = string.IsNullOrEmpty(f.Email)
                        };
                        empPorNit[nit] = e.Id; nuevasEmp.Add(e);
                    }
                    if (nuevasEmp.Count > 0) { _db.Empresas.AddRange(nuevasEmp); await _db.SaveChangesAsync(ct); }

                    // Vinculos por copropiedad destino, en lote.
                    var empPorTenant = new Dictionary<Guid, HashSet<Guid>>();
                    foreach (var f in empRows)
                    {
                        var nit = NitDe(f.Doc);
                        if (!empPorNit.TryGetValue(nit, out var id)) continue;
                        foreach (var tid in f.Destinos)
                        {
                            if (!empPorTenant.TryGetValue(tid, out var set)) { set = new(); empPorTenant[tid] = set; }
                            set.Add(id);
                        }
                    }
                    foreach (var (tid, ids) in empPorTenant)
                    {
                        await SetTenantSqlAsync(tid, ct);
                        var idList = ids.ToList();
                        var yaVinc = (await _db.DirectorioVinculos
                            .Where(v => v.EntidadTipo == EntidadDirectorio.Empresa && v.Estado == EstadoVinculo.Activo && idList.Contains(v.EntidadId))
                            .Select(v => v.EntidadId).ToListAsync(ct)).ToHashSet();
                        var nuevosV = ids.Where(id => !yaVinc.Contains(id)).Select(id => new DirectorioVinculo
                        {
                            EntidadTipo = EntidadDirectorio.Empresa, EntidadId = id,
                            FechaDesde = DateOnly.FromDateTime(DateTime.UtcNow), Estado = EstadoVinculo.Activo
                        }).ToList();
                        if (nuevosV.Count > 0) { _db.DirectorioVinculos.AddRange(nuevosV); await _db.SaveChangesAsync(ct); }
                    }
                    nTer += empRows.Count;
                }
                catch (Exception ex) { errores.Add(new("TERCEROS", 0, "Empresas: " + Fallo(ex))); }
            }

            // 3) PERSONAS (tercero natural) por fila — su email es unico.
            foreach (var f in filasTer.Where(f => !f.EsEmpresa))
            {
                try
                {
                    await SetTenantSqlAsync(f.Destinos[0], ct);
                    var (nombres, apellidos) = SplitNombre(f.Nombre);
                    if (apellidos.Length == 0) apellidos = "-";
                    var per = await _dir.BuscarPersonaPorDocumentoAsync(new BuscarPorDocumentoRequest(f.TipoDoc, f.Doc), ct);
                    var perId = per?.Id ?? (await _dir.CrearPersonaAsync(new CrearPersonaRequest(
                        f.TipoDoc, f.Doc, string.IsNullOrWhiteSpace(nombres) ? f.Doc : nombres, apellidos, f.Email, f.Tel, null, null), ct)).Id;
                    foreach (var tid in f.Destinos)
                    {
                        await SetTenantSqlAsync(tid, ct);
                        await VinculoDirectorio.AsegurarPersonaAsync(_db, _tenant, perId, ct);
                    }
                    nTer++;
                }
                catch (Exception ex) { errores.Add(new("TERCEROS", f.Fila, Fallo(ex))); }
            }
        }

        // Restaura el contexto de tenant original de la sesion.
        if (tenantOriginal is { } to) await SetTenantSqlAsync(to, ct);
        return new ResultadoCargaUnidades(nCopro, nUni, nAnexo, nPer, nVeh, nMas, nZon, nEqu, errores, nUniAct, nTer);
    }

    // Ultimo tenant fijado en la sesion SQL. Evita repetir el set_config (un round-trip) cuando ya
    // estamos en ese tenant: en archivos de una sola copropiedad esto ahorra miles de round-trips.
    private Guid? _ultimoTenantSql;

    // Fija el tenant en EF (ITenantContext, para HasQueryFilter + TenantId al guardar) y en la
    // sesion SQL (app.tenant_id, para que RLS acepte los INSERT del tenant destino).
    private async Task SetTenantSqlAsync(Guid tenantId, CancellationToken ct)
    {
        _tenant.SetTenant(tenantId);
        var conn = _db.Database.GetDbConnection();
        var abierta = conn.State == System.Data.ConnectionState.Open;
        // Salta el set_config solo si seguimos en el MISMO tenant Y la conexion sigue viva (el
        // set_config es a nivel de sesion: si la conexion se cerro, app.tenant_id se perdio).
        if (abierta && _ultimoTenantSql == tenantId) return;
        if (!abierta) await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT set_config('app.tenant_id', @t, false)";
        var p = cmd.CreateParameter(); p.ParameterName = "@t"; p.Value = tenantId.ToString(); cmd.Parameters.Add(p);
        await cmd.ExecuteNonQueryAsync(ct);
        _ultimoTenantSql = tenantId;
    }

    // ===================== Helpers =====================
    // Reemplazo de una categoria dependiente (personas/vehiculos/mascotas/zonas/equipos): si el archivo
    // trae filas de esa hoja para la copropiedad y el usuario confirmo el reemplazo, borra primero las
    // existentes del tenant (RLS + filtro EF ya acotan) y luego se recargan. Si el borrado falla (p.ej.
    // una zona comun con reservas: FK RESTRICT), reporta el motivo y OMITE la carga de esa hoja para no
    // duplicar ni dejar la copropiedad a medias. Las UNIDADES nunca pasan por aqui (se hace upsert).
    private async Task<bool> ReemplazarSiAplicaAsync(string hoja, bool hayFilas, bool reemplazar,
        Func<CancellationToken, Task<int>> borrar, List<CargaUnidadesError> errores, CancellationToken ct)
    {
        if (!reemplazar || !hayFilas) return true;
        try { await borrar(ct); return true; }
        catch (Exception ex)
        {
            errores.Add(new(hoja, 0, "No se pudo reemplazar (se omitio la carga de esta hoja): " + Fallo(ex)));
            return false;
        }
    }

    // Fila de UNIDADES PRIVADAS marcada como anexo (AGRUPACION = 3). Se tolera "3 - Anexo" y similares.
    private static bool EsAnexo(Dictionary<string, string> row) => Val(row, "AGRUPACION").Trim().StartsWith("3");

    // Resuelve una referencia de unidad de la plantilla (columna UNIDAD PRIVADA). La plantilla pide el
    // "Codigo de la unidad" (TORRE-NUMERO, ej. B-101), pero las unidades guardan Numero suelto ("101") con
    // su torre aparte. Por eso el indice mapea AMBAS claves: el Numero crudo y el codigo TORRE-NUMERO.
    // Prioridad: 1) unidades creadas en esta misma carga (numeroToId), 2) indice de existentes.
    private static Guid ResolverUnidad(string numero, Dictionary<string, Guid> numeroToId, Dictionary<string, Guid> idxCodigo)
    {
        numero = numero.Trim();
        if (numero.Length == 0) return Guid.Empty;
        if (numeroToId.TryGetValue(numero, out var id)) return id;
        if (idxCodigo.TryGetValue(numero, out var id2)) return id2;
        return Guid.Empty;
    }

    // Indice de las unidades YA existentes del tenant activo (RLS ya acota). El codigo de la unidad ES
    // su Numero (texto libre), asi que el indice mapea el Numero crudo a su id.
    private async Task<Dictionary<string, Guid>> BuildUnidadIndexAsync(CancellationToken ct)
    {
        var idx = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var unis = await _db.UnidadesPrivadas.AsNoTracking()
            .Select(u => new { u.Id, u.Numero })
            .ToListAsync(ct);
        foreach (var u in unis)
        {
            var n = (u.Numero ?? "").Trim();
            if (n.Length > 0) idx[n] = u.Id;
        }
        return idx;
    }

    // ===================== Campos dinamicos ([Label]) =====================
    // La plantilla emite una columna por cada campo dinamico del catalogo de la copropiedad, con el
    // encabezado ENTRE CORCHETES ("[N de medidor]"). LeerHoja normaliza los encabezados a MAYUSCULAS,
    // asi que esa columna llega como clave "[N DE MEDIDOR]": el label interior se resuelve contra el
    // catalogo con Trim e ignorando mayusculas/minusculas.

    // Catalogo vacio (la hoja no trae ninguna columna entre corchetes): evita consultar definiciones.
    private static readonly Dictionary<string, DefCampo> SinCampos = new(StringComparer.OrdinalIgnoreCase);

    // Definicion de un campo propio para la carga: su id y lo que hace falta para validar el valor.
    private readonly record struct DefCampo(Guid Id, string Label, TipoCampoTablero Tipo, string? Opciones);

    // Devuelve el label interior de un encabezado entre corchetes ("[N DE MEDIDOR]" -> "N DE MEDIDOR")
    // o null si el encabezado no es una columna de campo dinamico.
    private static string? LabelEntreCorchetes(string header)
    {
        var h = (header ?? "").Trim();
        if (h.Length < 3 || h[0] != '[' || h[^1] != ']') return null;
        var label = h[1..^1].Trim();
        return label.Length == 0 ? null : label;
    }

    // Labels dinamicos presentes en una hoja. Los encabezados son los MISMOS para todas sus filas
    // (LeerHoja construye cada diccionario desde el mismo mapa), asi que basta inspeccionar una.
    private static List<string> LabelsDinamicos(List<(Dictionary<string, string> Row, int Fila)> filas)
    {
        var res = new List<string>();
        if (filas.Count == 0) return res;
        foreach (var clave in filas[0].Row.Keys)
        {
            var lbl = LabelEntreCorchetes(clave);
            if (lbl is not null) res.Add(lbl);
        }
        return res;
    }

    // Catalogo de definiciones de la copropiedad ACTIVA como label -> definicion (case-insensitive).
    // TryAdd para tolerar labels duplicados por mayusculas/minusculas (gana el de menor Orden).
    private static Dictionary<string, DefCampo> Catalogo<T>(IReadOnlyList<T> defs, Func<T, Guid> id, Func<T, string> label,
        Func<T, TipoCampoTablero> tipo, Func<T, string?> opciones)
    {
        var map = new Dictionary<string, DefCampo>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in defs)
        {
            var lbl = (label(d) ?? "").Trim();
            map.TryAdd(lbl, new DefCampo(id(d), lbl, tipo(d), opciones(d)));
        }
        return map;
    }

    // Guarda los campos dinamicos de UNA fila. Recorre solo las claves entre corchetes, resuelve el
    // label contra el catalogo de la entidad y delega en el SetCampoValor... correspondiente (upsert
    // por (definicion, registro), asi que recargar la misma plantilla deja el mismo resultado).
    // Celda VACIA: no se escribe nada (una recarga conserva el valor anterior, igual que hacen
    // MATRICULA/REF PAGO en unidades). Columna [X] sin campo configurado en la copropiedad: se
    // reporta como AVISO una sola vez por hoja+columna (nunca por fila) y el resto de la fila SI se
    // carga; asi el dato deja de descartarse en silencio.
    // Cada valor se valida y se lleva al formato del tipo (CampoValorTipado): una fecha de Excel queda
    // "2021-06-01", "Si"/"No" canonicos, la opcion de la lista con su texto exacto. Un valor invalido es un
    // error de ESA celda: no se guarda, se reporta con su fila y el resto de la fila SI se carga. Usuario y
    // Directorio aceptan nombre, correo o documento (se resuelven al id). La Formula es calculada: se ignora.
    private async Task EscribirDinamicosAsync(
        string hoja, Dictionary<string, string> row, int fila, Dictionary<string, DefCampo> defs,
        Func<Guid, string, Task> set, List<CargaUnidadesError> errores, HashSet<string> avisados)
    {
        foreach (var (clave, valor) in row)
        {
            var label = LabelEntreCorchetes(clave);
            if (label is null) continue;
            if (!defs.TryGetValue(label, out var def))
            {
                if (avisados.Add(hoja + "|" + label))
                    errores.Add(new(hoja, 0, $"Aviso: la columna '[{label}]' no corresponde a ningun campo " +
                        "configurado de esta hoja en la copropiedad, asi que ese dato se ignoro. " +
                        "El resto de los datos de las filas SI se cargo."));
                continue;
            }
            if (string.IsNullOrWhiteSpace(valor) || def.Tipo == TipoCampoTablero.Formula) continue;
            string? guardar, error;
            if (def.Tipo is TipoCampoTablero.Usuario or TipoCampoTablero.Directorio)
                (guardar, error) = await CamposAvanzados.ResolverRelacionAsync(_db, def.Tipo, valor, CancellationToken.None);
            else
            {
                var r = CampoValorTipado.NormalizarCarga(def.Tipo, valor, def.Opciones);
                (guardar, error) = (r.Valor, r.Error);
            }
            if (error is null && guardar is not null)
            {
                try { await set(def.Id, guardar); }
                catch (Exception ex) { error = Fallo(ex); }
            }
            if (error is not null)
                errores.Add(new(hoja, fila, $"[{def.Label}]: {error} Ese dato no se guard\u00f3; el resto de la fila s\u00ed se carg\u00f3."));
        }
    }

    // ===================== Importador alias-aware =====================
    // clave del catalogo -> encabezado CANONICO de la plantilla, por entidad. Fuente unica: los catalogos
    // <Entidad>CamposSistema (los mismos que generan la plantilla), asi generacion e importacion no discrepan.
    private static readonly Dictionary<string, string> ClavesCanonicasPersona =
        PersonaCamposSistema.Todos.ToDictionary(c => c.Clave, c => c.Encabezado, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> ClavesCanonicasVehiculo =
        VehiculoCamposSistema.Todos.ToDictionary(c => c.Clave, c => c.EncabezadoPlantilla, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> ClavesCanonicasMascota =
        MascotaCamposSistema.Todos.ToDictionary(c => c.Clave, c => c.EncabezadoPlantilla, StringComparer.OrdinalIgnoreCase);

    // Mapa {encabezado-alias del tenant (MAYUS) -> encabezado canonico (MAYUS)} para una entidad. Lee los
    // alias de unidad_campos_config del tenant activo. Guarda (a): un alias que coincide con el encabezado
    // CANONICO de otro campo NO se mapea (gana el canonico); un alias repartido entre dos campos (ambiguo)
    // tampoco se mapea.
    private async Task<Dictionary<string, string>> MapaAliasAsync(string entidad,
        IReadOnlyDictionary<string, string> claveToCanonical, CancellationToken ct)
    {
        var canonicos = new HashSet<string>(claveToCanonical.Values.Select(v => v.Trim().ToUpperInvariant()),
            StringComparer.OrdinalIgnoreCase);
        var filas = await _db.UnidadCamposConfig.AsNoTracking()
            .Where(c => c.Entidad == entidad && c.Alias != null)
            .Select(c => new { c.CampoClave, c.Alias }).ToListAsync(ct);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ambiguos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in filas)
        {
            if (!claveToCanonical.TryGetValue((f.CampoClave ?? "").Trim(), out var canonical)) continue;
            var alias = (f.Alias ?? "").Trim().ToUpperInvariant();
            if (alias.Length == 0) continue;
            var canonUp = canonical.Trim().ToUpperInvariant();
            if (alias == canonUp) continue;             // el alias ES su propio canonico: nada que traducir
            if (canonicos.Contains(alias)) continue;    // choca con el canonico de OTRO campo -> gana el canonico
            if (!map.TryAdd(alias, canonUp)) ambiguos.Add(alias);   // mismo alias en dos campos -> ambiguo
        }
        foreach (var a in ambiguos) map.Remove(a);
        return map;
    }

    // Agrega a cada fila la clave CANONICA tomada de su columna-alias, SOLO si la fila no trae ya la
    // canonica (asi, si el archivo tiene ambas, gana la canonica). El resto del importador sigue leyendo
    // por encabezado canonico con Val(), sin cambios.
    private static List<(Dictionary<string, string> Row, int Fila)> Traducir(
        IEnumerable<(Dictionary<string, string> Row, int Fila)> filas, Dictionary<string, string> aliasToCanonical)
    {
        if (aliasToCanonical.Count == 0) return filas.ToList();
        var res = new List<(Dictionary<string, string>, int)>();
        foreach (var (row, fila) in filas)
        {
            var copia = new Dictionary<string, string>(row, StringComparer.OrdinalIgnoreCase);
            foreach (var (alias, canonical) in aliasToCanonical)
                if (!copia.ContainsKey(canonical) && copia.TryGetValue(alias, out var v))
                    copia[canonical] = v;
            res.Add((copia, fila));
        }
        return res;
    }

    // SEXO de la plantilla (M/F o el nombre del enum) -> GeneroPersona. null = vacio o no reconocido
    // (no se toca el genero de la persona global).
    private static GeneroPersona? ParseGenero(string s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) return null;
        switch (s.ToUpperInvariant())
        {
            case "M": case "MASCULINO": return GeneroPersona.Masculino;
            case "F": case "FEMENINO": return GeneroPersona.Femenino;
        }
        foreach (var n in Enum.GetNames<GeneroPersona>())
            if (string.Equals(n, s, StringComparison.OrdinalIgnoreCase)) return Enum.Parse<GeneroPersona>(n);
        return null;
    }

    // FECHA NACIMIENTO (AAAA-MM-DD, tolerante) -> DateOnly. null = vacio o ilegible (no pisa el dato global).
    private static DateOnly? ParseFechaNac(string s)
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) return null;
        if (DateOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return DateOnly.FromDateTime(dt);
        return null;
    }

    private static List<(Dictionary<string, string> Row, int Fila)> LeerHoja(XLWorkbook wb, string nombre)
    {
        var res = new List<(Dictionary<string, string>, int)>();
        if (!wb.TryGetWorksheet(nombre, out var ws))
        {
            // Fallback insensible a acentos en el NOMBRE de la hoja (p.ej. "VEHICULOS" con tilde en
            // plantillas nuevas vs sin tilde en archivos viejos).
            ws = wb.Worksheets.FirstOrDefault(w => Norm(w.Name) == Norm(nombre));
            if (ws is null) return res;
        }
        var headers = new Dictionary<int, string>();
        foreach (var cell in ws.Row(2).CellsUsed())   // fila 1 = banner, fila 2 = encabezados
            headers[cell.Address.ColumnNumber] = cell.GetString().Trim().ToUpperInvariant();
        var last = ws.LastRowUsed()?.RowNumber() ?? 0;
        for (var r = 4; r <= last; r++)   // fila 3 = ayuda, datos desde la 4
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var any = false;
            foreach (var (col, h) in headers)
            {
                // Las celdas NUMERICAS se emiten en cultura invariante ("1234.5"): GetString() usa la
                // cultura del servidor y en es-CO devolvia "1.234,5", que ParseDecimal no entendia
                // (el punto de miles sobrevivia al cambio de coma por punto). Texto y fechas siguen igual.
                // Las celdas de FECHA salen en ISO ("2021-06-01", o "2021-06-01 09:30" si traen hora):
                // GetString() las formateaba con la cultura del servidor ("1/06/2021 12:00:00 a. m.") y ese
                // texto llegaba tal cual a la base, donde la tabla ya no lo reconocia como fecha.
                var celda = ws.Cell(r, col);
                var v = celda.DataType switch
                {
                    XLDataType.Number => celda.GetDouble().ToString("0.############", CultureInfo.InvariantCulture),
                    XLDataType.DateTime => celda.GetDateTime() is var dt && dt.TimeOfDay == TimeSpan.Zero
                        ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    _ => celda.GetString().Trim(),
                };
                dict[h] = v;
                if (v.Length > 0) any = true;
            }
            if (!any) continue;
            // Ignora la fila de ejemplo de la plantilla. El sentinel "EJEMPLO (borrar fila)" puede venir
            // en distintas columnas segun la hoja (UNIDAD PRIVADA / NOMBRE / PLACA en plantillas nuevas,
            // COPROPIEDAD en plantillas viejas): se detecta en CUALQUIER celda para servir a ambos formatos.
            if (dict.Values.Any(v => v.TrimStart().StartsWith("EJEMPLO", StringComparison.OrdinalIgnoreCase)))
                continue;
            res.Add((dict, r));
        }
        return res;
    }

    private static string Val(Dictionary<string, string> row, string header)
    {
        if (row.TryGetValue(header, out var v)) return v;
        // Fallback insensible a acentos: ahora la plantilla puede traer encabezados con tilde
        // ("TELEFONO" paso a "TELEFONO" con acento) y un archivo viejo escrito sin tilde debe seguir
        // resolviendo. Solo se activa si el match exacto (ya insensible a mayus) fallo, asi que nunca
        // cambia una coincidencia existente. Las columnas dinamicas [Label] no pasan por aca con clave
        // canonica ASCII, asi que su emparejamiento no se ve afectado.
        var nh = Norm(header);
        foreach (var kv in row)
            if (Norm(kv.Key) == nh) return kv.Value;
        return "";
    }

    /// <summary>Normaliza un encabezado a MAYUSCULAS sin acentos, para comparar de forma tolerante.</summary>
    private static string Norm(string? s)
    {
        var t = (s ?? "").Trim().ToUpperInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(t.Length);
        foreach (var ch in t)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static bool Eq(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static decimal ParseDecimal(string s)
    {
        s = (s ?? "").Trim().Replace(",", ".");
        return decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;
    }

    private static decimal? ParseDecimalNull(string s)
    {
        s = (s ?? "").Trim().Replace(",", ".");
        return decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : (decimal?)null;
    }

    private static int? ParseIntNull(string s)
    {
        s = (s ?? "").Trim();
        return int.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var n) ? n : (int?)null;
    }

    // "Si"/"No" (o Si/1/true) -> bool. Reservable en zonas/equipos.
    private static bool ParseSiNo(string s)
    {
        s = (s ?? "").Trim().ToLowerInvariant();
        return s is "si" or "sí" or "1" or "true" or "x" or "verdadero";
    }

    // Igual, pero celda VACIA -> null: la columna no vino o el usuario la dejo en blanco, asi que
    // no se pisa el valor que ya tiene la unidad (PAGA ADMIN nace en true al crear).
    private static bool? ParseSiNoNull(string s)
        => string.IsNullOrWhiteSpace(s) ? null : ParseSiNo(s);

    private static (string Nombres, string Apellidos) SplitNombre(string nombre)
    {
        nombre = (nombre ?? "").Trim();
        if (nombre.Length == 0) return ("Sin nombre", "");
        // Dos apellidos al final (convencion colombiana): "Ana Valeria Mesa Ruiz" -> "Ana Valeria" / "Mesa Ruiz".
        return NombrePersona.Partir(nombre);
    }

    // Como ParseTipoDocumento pero null si el texto no es un tipo conocido ("Otro" = CC).
    private static TipoDocumento? ParseTipoDocumentoONull(string s) => (s ?? "").Trim().ToUpperInvariant() switch
    {
        "CC" or "OTRO" => TipoDocumento.CC,
        "CE" => TipoDocumento.CE,
        "PASAPORTE" or "PA" => TipoDocumento.PA,
        "TI" => TipoDocumento.TI,
        "NIT" => TipoDocumento.NIT,
        _ => null
    };

    // Mapea el TIPO ID de la plantilla de terceros (CC/CE/Pasaporte/NIT/Otro) al enum TipoDocumento.
    private static TipoDocumento ParseTipoDocumento(string s) => (s ?? "").Trim().ToUpperInvariant() switch
    {
        "CC" => TipoDocumento.CC,
        "CE" => TipoDocumento.CE,
        "PASAPORTE" or "PA" => TipoDocumento.PA,
        "TI" => TipoDocumento.TI,
        "NIT" => TipoDocumento.NIT,
        _ => TipoDocumento.CC   // "Otro" y desconocidos -> CC por defecto
    };

    private static TEnum ParseEnum<TEnum>(string s, TEnum fallback) where TEnum : struct, Enum
    {
        s = (s ?? "").Trim();
        if (s.Length == 0) return fallback;
        foreach (var name in Enum.GetNames<TEnum>())
            if (string.Equals(name, s, StringComparison.OrdinalIgnoreCase)) return Enum.Parse<TEnum>(name);
        return fallback;
    }

    // Resuelve la celda TIPO MASCOTA: vacio => Perro; una semilla del enum (por nombre) => ese enum;
    // cualquier otra etiqueta => tipo PROPIO de la copropiedad (enum Otro + TipoCustom con la etiqueta),
    // asi un tipo agregado por la copropiedad viaja en la plantilla en vez de colapsar silenciosamente.
    private static (TipoMascota Tipo, string? Custom) ResolverTipoMascota(string? texto)
    {
        var s = (texto ?? "").Trim();
        if (s.Length == 0) return (TipoMascota.Perro, null);
        foreach (var name in Enum.GetNames<TipoMascota>())
            if (string.Equals(name, s, StringComparison.OrdinalIgnoreCase)) return (Enum.Parse<TipoMascota>(name), null);
        return (TipoMascota.Otro, s);
    }

    // Registra el fallo de una fila: descarta la entidad fallida del ChangeTracker para NO contaminar
    // las filas siguientes de la misma copropiedad (un SaveChanges fallido deja la entidad "pegada"),
    // y devuelve un motivo legible.
    private string Fallo(Exception ex)
    {
        try { _db.ChangeTracker.Clear(); } catch { /* best-effort */ }
        return Msg(ex);
    }

    // Traduce la excepcion a un motivo legible (recorre inner exceptions por errores de BD comunes).
    private static string Msg(Exception ex)
    {
        if (ex is InvalidOperationException) return ex.Message;
        for (var e = ex; e is not null; e = e.InnerException)
        {
            var m = e.Message ?? string.Empty;
            if (m.Contains("IX_personas_email")) return "Ya existe otra persona con ese EMAIL (debe ser unico).";
            if (m.Contains("IX_personas_documento") || m.Contains("_documento")) return "Ya existe otra persona con ese DOCUMENTO.";
            if (m.Contains("vehiculos") && m.Contains("placa")) return "Ya existe un vehiculo con esa PLACA.";
            if (m.Contains("duplicate key")) return "Registro duplicado (ya existe).";
            if (m.Contains("foreign key") || m.Contains("violates foreign key")) return "Referencia invalida (un dato relacionado no existe).";
        }
        return "No se pudo procesar: " + (ex.InnerException?.Message ?? ex.Message);
    }

    private async Task<Dictionary<string, Guid>> CopropiedadesDelClienteAsync(CancellationToken ct)
    {
        var personaId = Guid.TryParse(_http.HttpContext?.User?.FindFirst("persona_id")?.Value, out var pid) ? pid : (Guid?)null;
        var ids = new List<Guid>();
        if (personaId is not null)
        {
            var conn = _db.Database.GetDbConnection();
            var abierta = conn.State != System.Data.ConnectionState.Open;
            if (abierta) await conn.OpenAsync(ct);
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT tenant_id FROM get_tenants_for_persona(@p)";
                var p = cmd.CreateParameter(); p.ParameterName = "@p"; p.Value = personaId.Value; cmd.Parameters.Add(p);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct)) ids.Add(reader.GetGuid(0));
            }
            finally { if (abierta) await conn.CloseAsync(); }
        }
        if (ids.Count == 0 && _tenant.CurrentTenantId is { } curr) ids.Add(curr);

        var lista = await _db.Tenants.IgnoreQueryFilters().AsNoTracking()
            .Where(t => ids.Contains(t.Id)).Select(t => new { t.Id, t.Nombre }).ToListAsync(ct);
        var map = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in lista) map[t.Nombre.Trim().ToLowerInvariant()] = t.Id;
        return map;
    }
}
