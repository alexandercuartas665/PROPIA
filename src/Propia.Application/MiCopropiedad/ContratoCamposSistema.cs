using Propia.Domain.Enums;

namespace Propia.Application.MiCopropiedad;

/// <summary>
/// Un campo de SISTEMA (fijo) del contrato de servicio. Forma CANONICA de los catalogos de campos del
/// sistema del Selector de Campos (fijada por VIGIA 2026-09-13; la Fase 0 alinea el de Unidades a esta
/// misma). El gestor de campos compartido consume esta unica forma para todas las entidades.
/// </summary>
/// <param name="Clave">Clave de configuracion (entidad 'contrato').</param>
/// <param name="Label">Nombre de fabrica en la tabla de contratos (antes del alias del tenant).</param>
/// <param name="Tipo">Tipo del campo. EsLista se deriva de Tipo == Seleccion.</param>
/// <param name="VisiblePorDefecto">Si se muestra cuando la copropiedad no tiene configuracion propia.</param>
/// <param name="Fija">Estructural: no se puede ocultar (ej. el contratista).</param>
/// <param name="SiempreEnPlantilla">Solo aplica a modulos con carga por Excel; contratos no tiene.</param>
/// <param name="Encabezado">Encabezado de plantilla Excel (null: contratos no tiene plantilla).</param>
/// <param name="Ayuda">Fila de ayuda de la plantilla (null: contratos no tiene plantilla).</param>
/// <param name="OpcionesEditables">Solo para Tipo == Seleccion: true = opciones/semilla/color
/// configurables por copropiedad; false = lista fija del sistema (enum), solo lectura. En contratos
/// las Seleccion salen de enums del dominio, por eso todas van en false.</param>
public sealed record ContratoCampoSistema(
    string Clave,
    string Label,
    TipoCampoTablero Tipo,
    bool VisiblePorDefecto,
    bool Fija = false,
    bool SiempreEnPlantilla = false,
    string? Encabezado = null,
    string? Ayuda = null,
    bool OpcionesEditables = false);

/// <summary>
/// Catalogo de los campos de SISTEMA del contrato de servicio, para el Selector de Campos (Fase 1). El
/// ORDEN es el orden por defecto de las columnas de la tabla de /contratos; VisiblePorDefecto = las
/// columnas que hoy se ven sin configurar.
///
/// Nota para Fase 0/Alex: los campos de Tipo Seleccion aqui (tipo de contrato, categoria, estado, tipo de
/// servicio) salen de ENUMS del dominio, no de listas de opciones editables como en Unidades. Las semillas
/// de abajo son solo las etiquetas de esos enums; decidir en Fase 0 si el gestor las trata como lista fija
/// o editable.
/// </summary>
public static class ContratoCamposSistema
{
    /// <summary>Etiquetas del enum EstadoContrato (campo "estado").</summary>
    public static readonly string[] EstadosSemilla = { "Vigente", "En renovaci\u00f3n", "Vencido", "Cancelado" };

    /// <summary>Etiquetas del enum TipoContrato (campo "tipocontrato").</summary>
    public static readonly string[] TiposContratoSemilla =
        { "Prestaci\u00f3n de servicios", "Obra", "Mantenimiento", "Compra y venta", "Arrendamiento", "Seguro", "Licenciamiento" };

    /// <summary>Etiquetas del enum CategoriaContrato (campo "categoria").</summary>
    public static readonly string[] CategoriasSemilla =
        { "Administraci\u00f3n", "Contabilidad", "Asesor\u00eda", "Aseo", "Seguridad", "Mantenimiento", "Jardiner\u00eda", "Servicios p\u00fablicos", "Seguros" };

    /// <summary>Semilla de fabrica de "Forma de pago" (metodo). Lista editable por copropiedad; las de
    /// fabrica viven en el catalogo global 'contrato.formapago'.</summary>
    public static readonly string[] FormasPagoSemilla =
        { "Efectivo", "Transferencia", "PSE", "Cheque", "Tarjeta", "D\u00e9bito autom\u00e1tico", "Otro" };

    /// <summary>Semilla de fabrica de "Tipo de servicio" (paridad con el enum TipoServicio). Lista editable
    /// por copropiedad; las de fabrica viven en el catalogo global 'contrato.tiposervicio'.</summary>
    public static readonly string[] TiposServicioSemilla =
        { "Aseo", "Seguridad", "Mantenimiento", "Jardiner\u00eda", "Mantenimiento piscina", "Ascensores",
          "Plagas", "Seguro PH", "Internet / WiFi", "Energ\u00eda", "Agua", "Gas", "Otros" };

    // Las CLAVES son las que usa la tabla de /contratos (Servicios.razor, switch de columnas), en MINUSCULA:
    // el endpoint compartido unidades-config normaliza la clave con ToLowerInvariant() al guardar, asi que una
    // clave camelCase no round-tripearia y la config (orden/visibilidad/alias) no se encontraria. Config
    // compartida (unidades-config, entidad 'contrato') + render por clave del switch = un unico vocabulario
    // (adopcion Fase 1, decision VIGIA 2026-09-14). El ORDEN y VisiblePorDefecto espejan las columnas actuales.
    // No hay 'vencimiento' ni 'nitProveedor' aparte: el semaforo va en 'estado' (label "Vencimiento") y no hay
    // columna NIT. 'etapa' es el estado del flujo del kanban (label "Estado"), visible por defecto.
    public static readonly IReadOnlyList<ContratoCampoSistema> Todos = new[]
    {
        new ContratoCampoSistema("tercero", "Contratista", TipoCampoTablero.Texto, VisiblePorDefecto: true, Fija: true),
        new ContratoCampoSistema("tipocontrato", "Tipo de contrato", TipoCampoTablero.Seleccion, VisiblePorDefecto: true),
        new ContratoCampoSistema("numero", "N.\u00ba contrato", TipoCampoTablero.Texto, VisiblePorDefecto: true),
        new ContratoCampoSistema("categoria", "Categor\u00eda", TipoCampoTablero.Seleccion, VisiblePorDefecto: true),
        new ContratoCampoSistema("asociado", "Asociado a", TipoCampoTablero.Texto, VisiblePorDefecto: true),
        new ContratoCampoSistema("inicio", "Inicio", TipoCampoTablero.Fecha, VisiblePorDefecto: true),
        new ContratoCampoSistema("fin", "Finalizaci\u00f3n", TipoCampoTablero.Fecha, VisiblePorDefecto: true),
        // 'estado' muestra la vigencia (Vigente / Vence en N dias / Vencido / En renovacion / Cancelado; antes "Vencimiento"); lista de sistema
        // (EstadosSemilla) de solo lectura, derivada por fecha para el semaforo.
        new ContratoCampoSistema("estado", "Vigencia", TipoCampoTablero.Seleccion, VisiblePorDefecto: true),
        new ContratoCampoSistema("valortotal", "Valor", TipoCampoTablero.Moneda, VisiblePorDefecto: true),
        // Forma de pago = metodo (lista editable, catalogo contrato.formapago). Antes era el N de cuotas.
        new ContratoCampoSistema("formapago", "Forma de pago", TipoCampoTablero.Seleccion, VisiblePorDefecto: true, OpcionesEditables: true),
        new ContratoCampoSistema("pagomensual", "Pago mensual", TipoCampoTablero.Booleano, VisiblePorDefecto: true),
        new ContratoCampoSistema("obs", "Observaciones", TipoCampoTablero.AreaTexto, VisiblePorDefecto: true),
        // No visibles por defecto (legacy / avanzadas):
        // N de cuotas (lo que antes mostraba "Forma de pago"); numero editable.
        new ContratoCampoSistema("cuotas", "N.\u00ba de cuotas", TipoCampoTablero.Numero, VisiblePorDefecto: false),
        // Tipo de servicio = lista editable (catalogo contrato.tiposervicio).
        new ContratoCampoSistema("tipo", "Tipo de servicio", TipoCampoTablero.Seleccion, VisiblePorDefecto: false, OpcionesEditables: true),
        new ContratoCampoSistema("valor", "$/mes", TipoCampoTablero.Moneda, VisiblePorDefecto: false),
        // Estado del flujo del kanban (En tramite/Activo/...). Label "Estado" (= kanban y modal Configurar);
        // visible por defecto. Editable por copropiedad en "Configurar" (etapas).
        new ContratoCampoSistema("etapa", "Estado", TipoCampoTablero.Texto, VisiblePorDefecto: true),
        new ContratoCampoSistema("contacto", "Contacto", TipoCampoTablero.Texto, VisiblePorDefecto: false),
        new ContratoCampoSistema("renov", "Renov.", TipoCampoTablero.Booleano, VisiblePorDefecto: false),
        new ContratoCampoSistema("dias", "D\u00edas alerta", TipoCampoTablero.Numero, VisiblePorDefecto: false),
    };

    /// <summary>Claves visibles cuando la copropiedad no tiene configuracion propia.</summary>
    public static IEnumerable<string> ClavesVisiblesPorDefecto
        => Todos.Where(c => c.VisiblePorDefecto).Select(c => c.Clave);

    /// <summary>Enum TipoServicio que corresponde a una etiqueta de "Tipo de servicio" (las semillas van en el
    /// orden del enum). Opciones propias de la copropiedad -> Otros. Mantiene coherente el enum (que usan
    /// filtros, Servicios y reportes) con el texto que se ve en la tabla.</summary>
    public static Propia.Domain.Enums.TipoServicio TipoServicioDesdeTexto(string? texto)
    {
        var t = Normalizar(texto);
        if (t.Length == 0) return Propia.Domain.Enums.TipoServicio.Otros;
        for (int i = 0; i < TiposServicioSemilla.Length; i++)
            if (Normalizar(TiposServicioSemilla[i]) == t) return (Propia.Domain.Enums.TipoServicio)(i + 1);
        return Propia.Domain.Enums.TipoServicio.Otros;
    }

    private static string Normalizar(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(d.Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch)
            != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    public static ContratoCampoSistema? Por(string clave)
        => Todos.FirstOrDefault(c => string.Equals(c.Clave, clave, StringComparison.OrdinalIgnoreCase));
}
