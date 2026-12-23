using System.ComponentModel;
using ModelContextProtocol.Server;
using Propia.Application.Common;
using Propia.Application.MiCopropiedad;
using Propia.Application.UsuariosAccesos;
using Propia.Domain.Enums;

namespace Propia.Api.Mcp;

/// <summary>
/// Capa MCP de 2.3 Mi Copropiedad - tools de CONSULTA (read-only).
///
/// Cada tool corre dentro del request HTTP autenticado del agente: el JWT trae el
/// claim tenant_id, el TenantMiddleware lo setea en ITenantContext y RLS aisla los
/// datos. Resultado: el agente NUNCA ve mas que la copropiedad activa del usuario y
/// hereda exactamente sus permisos (RBAC). No hay bypass: si el usuario no puede ver
/// algo, el agente tampoco. Contratos, finanzas y bitacora exigen ver Mi Copropiedad (PermisoMcp), aunque su GET este abierto.
///
/// Todas las tools son estaticas; el SDK resuelve IMiCopropiedadService e ITenantContext
/// desde el scope DI de la request. Devuelven los DTOs del modulo tal cual (serializados
/// a JSON con enums como string, ver Program.cs).
/// </summary>
[McpServerToolType]
public sealed class MiCopropiedadConsultaTools
{
    [McpServerTool(Name = "micopropiedad_resumen")]
    [Description("Resumen de la copropiedad activa: identidad, conteos (unidades, zonas, equipos, contratos, consejo), suma de coeficientes y porcentaje de completitud por seccion. Util como primer vistazo del estado de la ficha.")]
    public static async Task<ResumenMiCopropiedadDto> Resumen(
        IMiCopropiedadService svc, ITenantContext tenant, CancellationToken ct)
    {
        var tid = RequireTenant(tenant);
        return await svc.GetResumenAsync(tid, ct)
            ?? throw new InvalidOperationException("No existe la copropiedad activa.");
    }

    private const int MaxUnidades = 40;

    [McpServerTool(Name = "micopropiedad_listar_unidades")]
    [Description("Unidades privadas (apartamentos, locales, parqueaderos...) de la copropiedad activa. SIEMPRE trae los totales de lo filtrado: cuantas hay, cuantas por tipo, suma de coeficientes y cuantas estan en cero. Las unidades vienen de a pocas (hasta 40): para una unidad o un propietario usa 'buscar'; para la de mayor coeficiente, ordenarPor='coeficiente'. Cada unidad trae su id, que piden las otras herramientas.")]
    public static async Task<UnidadesResultado> ListarUnidades(
        IMiCopropiedadService svc, CancellationToken ct,
        [Description("Opcional: parte del numero de la unidad o del nombre del propietario (ej. '101', 'A1-').")] string? buscar = null,
        [Description("Opcional: tipo de unidad en texto (Apartamento, Casa, Local, Parqueadero, Cuarto util...).")] string? tipo = null,
        [Description("numero (por defecto), coeficiente o area; los dos ultimos, de mayor a menor.")] string? ordenarPor = null,
        [Description("Cuantas unidades mostrar (1 a 40). Por defecto 20. Pasa 1 si solo necesitas los totales.")] int cuantas = 20)
    {
        static string N(string? s) => new((s ?? "").Normalize(System.Text.NormalizationForm.FormD).ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        var q = N(buscar);
        var t = N(tipo).TrimEnd('s');
        var todas = await svc.ListUnidadesAsync(ct);
        var filas = todas.Where(u => (q.Length == 0 || N(u.Numero).Contains(q) || N(u.PropietarioNombre).Contains(q)) && (t.Length == 0 || N(NombreTipo(u)).Contains(t))).ToList();
        // Lo mas parecido primero: "101" exacto antes que "1101".
        var orden = N(ordenarPor) switch
        {
            "coeficiente" => filas.OrderByDescending(u => u.CoeficientePropiedad),
            "area" => filas.OrderByDescending(u => u.AreaM2 ?? 0),
            _ => filas.OrderByDescending(u => q.Length > 0 && N(u.Numero) == q).ThenByDescending(u => q.Length > 0 && N(u.Numero).EndsWith(q)).ThenBy(u => u.Numero, StringComparer.OrdinalIgnoreCase),
        };
        var items = orden.Take(Math.Clamp(cuantas, 1, MaxUnidades))
            .Select(u => new UnidadItem(u.Id, u.Numero, NombreTipo(u), u.Piso, u.CoeficientePropiedad, u.AreaM2, u.PropietarioNombre, u.PropietariosCount, u.CuotaMensual, u.PagaAdministracion)).ToList();
        return new UnidadesResultado(
            filas.Count == 0 ? "No hay unidades con ese filtro." : items.Count < filas.Count ? $"Se muestran {items.Count} de {filas.Count}; los totales son de las {filas.Count}." : $"{filas.Count} unidad(es).",
            filas.Count, filas.GroupBy(NombreTipo).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count()),
            filas.Sum(u => u.CoeficientePropiedad), filas.Count(u => u.CoeficientePropiedad == 0), items);
    }

    private static string NombreTipo(UnidadDto u) => !string.IsNullOrWhiteSpace(u.TipoCustomNombre) ? u.TipoCustomNombre : u.Tipo switch
    {
        TipoUnidad.Deposito => "Dep\u00f3sito",
        TipoUnidad.ZonaComun => "Zona com\u00fan",
        TipoUnidad.Area => "\u00c1rea",
        TipoUnidad.Habitacion => "Habitaci\u00f3n",
        TipoUnidad.Cabana => "Caba\u00f1a",
        TipoUnidad.UtilCuarto => "Cuarto \u00fatil",
        TipoUnidad.ParqueaderoDeposito => "Parqueadero con dep\u00f3sito",
        _ => u.Tipo.ToString(),
    };

    [McpServerTool(Name = "micopropiedad_obtener_unidad")]
    [Description("Obtiene el detalle de una unidad por su identificador (Guid). Devuelve null si no existe en la copropiedad activa.")]
    public static async Task<UnidadDto?> ObtenerUnidad(
        IMiCopropiedadService svc,
        [Description("Identificador (Guid) de la unidad.")] Guid unidadId,
        CancellationToken ct)
        => await svc.ObtenerUnidadAsync(unidadId, ct);

    [McpServerTool(Name = "micopropiedad_listar_consejo")]
    [Description("Lista los miembros del Consejo de Administracion de la copropiedad activa, con su cargo y vigencia.")]
    public static async Task<IReadOnlyList<MiembroConsejoDto>> ListarConsejo(
        IMiCopropiedadService svc, CancellationToken ct)
        => await svc.ListMiembrosConsejoAsync(ct);

    [McpServerTool(Name = "micopropiedad_listar_contratos")]
    [Description("Lista los contratos de servicios (vigilancia, aseo, ascensores, etc.) de la copropiedad activa. Cada contrato incluye estado, dias para vencer y un flag de alerta de vencimiento.")]
    public static async Task<IReadOnlyList<ContratoServicioDto>> ListarContratos(
        IMiCopropiedadService svc, IRolesService roles, IHttpContextAccessor http, CancellationToken ct)
    {
        await PermisoMcp.ExigirAsync(http, roles, ModuloCodigo.MiCopropiedad, AccionPermiso.Ver, ct);
        return await svc.ListContratosAsync(ct);
    }

    [McpServerTool(Name = "micopropiedad_contratos_por_vencer")]
    [Description("Devuelve solo los contratos con alerta de vencimiento activa (estan dentro de su ventana de anticipacion o ya vencidos). Util para responder a que contratos estan por vencer.")]
    public static async Task<IReadOnlyList<ContratoServicioDto>> ContratosPorVencer(
        IMiCopropiedadService svc, IRolesService roles, IHttpContextAccessor http, CancellationToken ct)
    {
        await PermisoMcp.ExigirAsync(http, roles, ModuloCodigo.MiCopropiedad, AccionPermiso.Ver, ct);
        var todos = await svc.ListContratosAsync(ct);
        return todos.Where(c => c.AlertaVencimiento).ToList();
    }

    [McpServerTool(Name = "micopropiedad_listar_zonas")]
    [Description("Lista las zonas comunes de la copropiedad activa (salon social, piscina, gimnasio, etc.) con su categoria, estado operativo y reglas de reserva.")]
    public static async Task<IReadOnlyList<ZonaComunDto>> ListarZonas(
        IMiCopropiedadService svc, CancellationToken ct)
        => await svc.ListZonasComunesAsync(ct);

    [McpServerTool(Name = "micopropiedad_listar_equipos")]
    [Description("Lista los equipos/activos de la copropiedad activa (bombas, ascensores, plantas electricas, etc.) con su categoria, ubicacion, garantia y estado operativo.")]
    public static async Task<IReadOnlyList<EquipoActivoDto>> ListarEquipos(
        IMiCopropiedadService svc, CancellationToken ct)
        => await svc.ListEquiposAsync(ct);

    [McpServerTool(Name = "micopropiedad_finanzas")]
    [Description("Parametros financieros de la copropiedad activa: moneda, dia de corte, tasa de mora (legal o fija), periodo de gracia y si ya fueron configurados. NO incluye saldos; el resumen financiero en tiempo real lo orquesta el modulo de cartera/presupuesto.")]
    public static async Task<FinanzasParametrosDto> Finanzas(
        IMiCopropiedadService svc, ITenantContext tenant, IRolesService roles, IHttpContextAccessor http, CancellationToken ct)
    {
        await PermisoMcp.ExigirAsync(http, roles, ModuloCodigo.MiCopropiedad, AccionPermiso.Ver, ct);
        var tid = RequireTenant(tenant);
        return await svc.GetFinanzasParametrosAsync(tid, ct);
    }

    [McpServerTool(Name = "micopropiedad_bitacora")]
    [Description("Bitacora de cambios recientes de la copropiedad activa (cambios de moneda, dia de corte, coeficientes, estados de zonas/equipos, etc.). Util para auditoria y para entender 'que cambio ultimamente'.")]
    public static async Task<IReadOnlyList<BitacoraItem>> Bitacora(
        IMiCopropiedadService svc, IRolesService roles, IHttpContextAccessor http,
        [Description("Maximo de entradas a devolver (por defecto 50).")] int limit,
        CancellationToken ct)
    {
        // Cuenta los cambios de contratos y finanzas: mismo permiso que esas consultas.
        await PermisoMcp.ExigirAsync(http, roles, ModuloCodigo.MiCopropiedad, AccionPermiso.Ver, ct);
        return (await svc.ListBitacoraAsync(limit <= 0 ? 50 : Math.Min(limit, 200), ct))
            .Select(b => new BitacoraItem(b.Fecha.ToOffset(TimeSpan.FromHours(-5)).ToString("yyyy-MM-dd HH:mm"), b.Categoria, b.Descripcion, b.Autor)).ToList();
    }

    [McpServerTool(Name = "micopropiedad_identidad")]
    [Description("Identidad de la copropiedad activa: nombre, NIT, direccion, ciudad, tipo, estrato, datos registrales (reglamento PH, notaria, matricula) y contacto.")]
    public static async Task<IdentidadDto> Identidad(
        IMiCopropiedadService svc, ITenantContext tenant, CancellationToken ct)
    {
        var tid = RequireTenant(tenant);
        var r = await svc.GetResumenAsync(tid, ct)
            ?? throw new InvalidOperationException("No existe la copropiedad activa.");
        return r.Identidad;
    }

    [McpServerTool(Name = "micopropiedad_listar_equipo_trabajo")]
    [Description("Lista el equipo de trabajo de la copropiedad (administrador, contador, vigilancia, aseo, etc.): persona, rol, tipo de vinculacion y vigencia. (Seccion 3)")]
    public static async Task<IReadOnlyList<MiembroEquipoDto>> ListarEquipoTrabajo(
        IMiCopropiedadService svc, CancellationToken ct)
        => await svc.ListEquipoAsync(ct);

    [McpServerTool(Name = "micopropiedad_listar_comites")]
    [Description("Lista los comites de la copropiedad (convivencia, deportes, etc.) con su fecha de conformacion y cantidad de miembros. (Seccion 4 - Gobierno)")]
    public static async Task<IReadOnlyList<ComiteDto>> ListarComites(
        IMiCopropiedadService svc, CancellationToken ct)
        => await svc.ListComitesAsync(ct);

    [McpServerTool(Name = "micopropiedad_listar_miembros_comite")]
    [Description("Lista los miembros de un comite por su identificador (Guid).")]
    public static async Task<IReadOnlyList<ComiteMiembroDto>> ListarMiembrosComite(
        IMiCopropiedadService svc,
        [Description("Identificador (Guid) del comite.")] Guid comiteId,
        CancellationToken ct)
        => await svc.ListMiembrosComiteAsync(comiteId, ct);

    [McpServerTool(Name = "micopropiedad_revisor_fiscal")]
    [Description("Devuelve el Revisor Fiscal activo de la copropiedad (persona, tarjeta profesional, fecha de posesion) o null si no hay. (Seccion 4 - Gobierno)")]
    public static async Task<RevisorFiscalDto?> RevisorFiscal(
        IMiCopropiedadService svc, CancellationToken ct)
        => await svc.GetRevisorFiscalActivoAsync(ct);

    [McpServerTool(Name = "micopropiedad_listar_tipos_coeficiente")]
    [Description("Lista los tipos de coeficiente de propiedad de la copropiedad (RN-02), con si es principal y la suma actual de cada uno. (Seccion 2)")]
    public static async Task<IReadOnlyList<TipoCoeficienteDto>> ListarTiposCoeficiente(
        IMiCopropiedadService svc, CancellationToken ct)
        => await svc.ListTiposCoeficienteAsync(ct);

    [McpServerTool(Name = "micopropiedad_listar_coeficientes_unidad")]
    [Description("Lista los coeficientes (por tipo) de una unidad por su identificador (Guid).")]
    public static async Task<IReadOnlyList<UnidadCoeficienteDto>> ListarCoeficientesUnidad(
        IMiCopropiedadService svc,
        [Description("Identificador (Guid) de la unidad.")] Guid unidadId,
        CancellationToken ct)
        => await svc.ListCoeficientesUnidadAsync(unidadId, ct);

    [McpServerTool(Name = "micopropiedad_listar_vinculos_unidad")]
    [Description("Lista las unidades asociadas (parqueaderos, depositos, etc.) vinculadas a una unidad principal por su identificador (Guid). (RN-09)")]
    public static async Task<IReadOnlyList<UnidadVinculoDto>> ListarVinculosUnidad(
        IMiCopropiedadService svc,
        [Description("Identificador (Guid) de la unidad principal.")] Guid unidadPrincipalId,
        CancellationToken ct)
        => await svc.ListVinculosAsync(unidadPrincipalId, ct);

    [McpServerTool(Name = "micopropiedad_listar_tipos_unidad")]
    [Description("Lista los tipos de unidad personalizados definidos en la copropiedad (ademas de los estandar como apartamento/local).")]
    public static async Task<IReadOnlyList<TipoUnidadCustomDto>> ListarTiposUnidad(
        IMiCopropiedadService svc, CancellationToken ct)
        => await svc.ListTiposUnidadCustomAsync(ct);

    [McpServerTool(Name = "micopropiedad_listar_monedas")]
    [Description("Catalogo de monedas (ISO 4217) disponibles para configurar la copropiedad (COP, USD, EUR, etc.).")]
    public static IReadOnlyList<MonedaDto> ListarMonedas(IMiCopropiedadService svc)
        => svc.ListMonedas();

    // ---------- Helpers ----------

    /// <summary>
    /// Garantiza que haya una copropiedad activa en el contexto. Si el JWT no trae
    /// tenant_id, el agente no esta operando sobre ninguna copropiedad y la tool falla
    /// con un mensaje claro (en vez de devolver datos vacios silenciosamente).
    /// </summary>
    private static Guid RequireTenant(ITenantContext tenant)
        => tenant.CurrentTenantId
           ?? throw new InvalidOperationException(
               "No hay copropiedad activa en el contexto. El token del agente debe incluir el claim tenant_id.");
}

public sealed record UnidadItem(Guid Id, string Numero, string Tipo, int? Piso, decimal Coeficiente, decimal? AreaM2, string? Propietario, int Propietarios, decimal? CuotaMensual, bool PagaAdministracion);
public sealed record UnidadesResultado(string Mensaje, int Total, Dictionary<string, int> PorTipo, decimal SumaCoeficientes, int CoeficienteEnCero, List<UnidadItem> Unidades);
/// <summary>Fecha en hora de Colombia: el modelo la repite tal cual.</summary>
public sealed record BitacoraItem(string Fecha, string Categoria, string Descripcion, string? Autor);
