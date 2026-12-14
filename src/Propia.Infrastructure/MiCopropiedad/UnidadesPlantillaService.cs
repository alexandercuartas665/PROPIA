using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.Common;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Enums;
using Propia.Infrastructure.Persistence;

namespace Propia.Infrastructure.MiCopropiedad;

/// <summary>
/// Genera la plantilla Excel de carga masiva de unidades privadas (y personas/vehiculos/mascotas/
/// terceros). Trae los IDs de las copropiedades del cliente y catalogos como datos de referencia,
/// y aplica listas desplegables (validacion de datos) para forzar valores validos del sistema.
/// </summary>
public sealed class UnidadesPlantillaService : IUnidadesPlantillaService
{
    private const int DataStart = 4;      // fila 1 = banner, fila 2 = encabezado, fila 3 = ayuda, datos desde la 4
    private const int MaxRows = 1000;     // hasta donde se aplican los dropdowns

    /// <summary>Valor especial que aceptaban las plantillas VIEJAS en la columna COPROPIEDAD de TERCEROS
    /// (el tercero quedaba visible en TODAS las copropiedades del cliente). La plantilla nueva ya no emite
    /// la columna COPROPIEDAD (cada archivo carga en la copropiedad activa), pero el importador conserva el
    /// reconocimiento de este valor para seguir procesando archivos viejos.</summary>
    public const string TodasLasCopropiedades = "Todas las copropiedades";

    // Paleta PROPIA (para que la plantilla se vea como salida del sistema).
    private static readonly XLColor Brand = XLColor.FromHtml("#6D4FE3");
    private static readonly XLColor Ink = XLColor.FromHtml("#1B2A3A");
    private static readonly XLColor Soft = XLColor.FromHtml("#F1ECFD");
    private static readonly XLColor BrandText = XLColor.FromHtml("#4B2BB0");

    private readonly PropiaDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IHttpContextAccessor _http;

    public UnidadesPlantillaService(PropiaDbContext db, ITenantContext tenant, IHttpContextAccessor http)
    {
        _db = db;
        _tenant = tenant;
        _http = http;
    }

    public async Task<(byte[] Contenido, string NombreArchivo)> GenerarPlantillaCargaAsync(PlantillaCargaScope scope, CancellationToken ct)
    {
        // Que hojas de datos incluye el libro segun el hub. Un archivo por hub (no un unico libro con todo).
        bool incUnidades = scope is PlantillaCargaScope.Todas or PlantillaCargaScope.Config;
        bool incZonas = scope is PlantillaCargaScope.Todas or PlantillaCargaScope.Config;
        bool incEquipos = scope is PlantillaCargaScope.Todas or PlantillaCargaScope.Config;
        bool incPersonas = scope is PlantillaCargaScope.Todas or PlantillaCargaScope.Residentes;
        bool incVehiculos = scope is PlantillaCargaScope.Todas or PlantillaCargaScope.Residentes;
        bool incMascotas = scope is PlantillaCargaScope.Todas or PlantillaCargaScope.Residentes;
        bool incTerceros = scope is PlantillaCargaScope.Todas;
        // Codigos de las unidades YA cargadas de la copropiedad activa (TORRE-NUMERO o Numero suelto):
        // alimentan el desplegable de UNIDAD PRIVADA de Residentes (personas/vehiculos/mascotas) para
        // que el usuario elija la unidad de una lista en vez de teclear el codigo. Vacio en onboarding
        // (aun no hay unidades) -> la columna queda libre y se referencia por texto contra la hoja UNIDADES.
        var unidadesCodigos = await UnidadesCodigosAsync(ct);
        // Catalogos de campos dinamicos (definiciones POR COPROPIEDAD) de cada entidad: se emiten
        // como columnas [Label] al final de su hoja y el importador los lee y guarda.
        // TERCEROS no lleva columnas dinamicas a proposito: su catalogo (TerceroCamposDefiniciones)
        // es de las EMPLEADAS de una unidad, y esta hoja carga terceros del DIRECTORIO
        // (empresa/persona global + vinculo), que no crean un registro de empleada al que colgarle
        // el valor. Emitir columnas que nadie puede guardar solo repetiria el descarte silencioso.
        // Visibilidad por copropiedad de los campos de la unidad: la hoja UNIDADES PRIVADAS solo
        // emite las columnas ACTIVAS (los campos ocultos en la tabla de unidades no se piden).
        var cfgUnidad = await ConfigCamposUnidadAsync(ct);
        var defsUnidad = await _db.UnidadCamposDefiniciones.AsNoTracking()
            .OrderBy(c => c.Orden).ThenBy(c => c.Label).Select(c => new { c.Id, c.Label, c.Tipo, c.Opciones }).ToListAsync(ct);
        // Los campos dinamicos guardan su visibilidad con la clave "cd:{id}" de la definicion.
        var camposUnidad = defsUnidad.Where(d => cfgUnidad.Visible("cd:" + d.Id)).Select(d => new CampoDin(d.Id, d.Label, d.Tipo, d.Opciones)).ToList();
        // Tipos de unidad PROPIOS de la copropiedad: van en el desplegable de TIPO junto a los del sistema.
        var tiposPropios = (await _db.TiposUnidadCustom.AsNoTracking()
                .OrderBy(t => t.Nombre).Select(t => new { t.Id, t.Nombre }).ToListAsync(ct))
            .Select(t => (t.Id, t.Nombre)).ToList();
        // PERSONAS/VEHICULOS/MASCOTAS: config-driven como UNIDADES. La config (alias/oculto por copropiedad)
        // vive en unidad_campos_config discriminada por entidad. Los campos propios se filtran por su
        // visibilidad "cd:{id}" (los ocultos en el panel no salen en la plantilla).
        var cfgPersona = await ConfigCamposAsync("personas", ct);
        var cfgVehiculo = await ConfigCamposAsync("vehiculos", ct);
        var cfgMascota = await ConfigCamposAsync("mascotas", ct);
        var defsPersona = await _db.PersonaCamposDefiniciones.AsNoTracking()
            .OrderBy(c => c.Orden).ThenBy(c => c.Label).Select(c => new { c.Id, c.Label, c.Tipo, c.Opciones }).ToListAsync(ct);
        var camposPersona = defsPersona.Where(d => cfgPersona.VisibleConDefault("cd:" + d.Id, true)).Select(d => new CampoDin(d.Id, d.Label, d.Tipo, d.Opciones)).ToList();
        var defsVehiculo = await _db.VehiculoCamposDefiniciones.AsNoTracking()
            .OrderBy(c => c.Orden).ThenBy(c => c.Label).Select(c => new { c.Id, c.Label, c.Tipo, c.Opciones }).ToListAsync(ct);
        var camposVehiculo = defsVehiculo.Where(d => cfgVehiculo.VisibleConDefault("cd:" + d.Id, true)).Select(d => new CampoDin(d.Id, d.Label, d.Tipo, d.Opciones)).ToList();
        var defsMascota = await _db.MascotaCamposDefiniciones.AsNoTracking()
            .OrderBy(c => c.Orden).ThenBy(c => c.Label).Select(c => new { c.Id, c.Label, c.Tipo, c.Opciones }).ToListAsync(ct);
        var camposMascota = defsMascota.Where(d => cfgMascota.VisibleConDefault("cd:" + d.Id, true)).Select(d => new CampoDin(d.Id, d.Label, d.Tipo, d.Opciones)).ToList();
        // ZONAS/EQUIPOS: sus tablas tambien guardan orden (y alias/oculto) en unidad_campos_config con
        // entidad 'zona' / 'equipo'; la plantilla lo usa para emitir las columnas en el mismo orden.
        var cfgZona = await ConfigCamposAsync("zona", ct);
        var cfgEquipo = await ConfigCamposAsync("equipo", ct);
        var camposZona = (await _db.ZonaCamposDefiniciones.AsNoTracking()
            .OrderBy(c => c.Orden).ThenBy(c => c.Label).Select(c => new { c.Id, c.Label, c.Tipo, c.Opciones }).ToListAsync(ct))
            .Select(d => new CampoDin(d.Id, d.Label, d.Tipo, d.Opciones)).ToList();
        var camposEquipo = (await _db.EquipoCamposDefiniciones.AsNoTracking()
            .OrderBy(c => c.Orden).ThenBy(c => c.Label).Select(c => new { c.Id, c.Label, c.Tipo, c.Opciones }).ToListAsync(ct))
            .Select(d => new CampoDin(d.Id, d.Label, d.Tipo, d.Opciones)).ToList();

        using var wb = new XLWorkbook();

        // Todas las listas de los desplegables viven en una hoja OCULTA y se referencian por nombre
        // definido: asi no hay tope de longitud ni problema con valores que traigan comas.
        var listas = new HojaListas(wb);
        // Desplegable de UNIDAD PRIVADA para Residentes: los codigos de las unidades ya cargadas.
        var unidadesList = listas.Definir("UNIDADES", unidadesCodigos);

        // ---- Hojas de datos (solo las del alcance pedido; el importador procesa las hojas presentes) ----
        // Ya no se pide COPROPIEDAD: cada archivo carga en UNA sola copropiedad (la activa). El importador
        // enruta las filas sin COPROPIEDAD a la copropiedad activa (upsert), asi que la columna sobra.
        if (incUnidades) HojaUnidades(wb, listas, camposUnidad, cfgUnidad, tiposPropios);
        if (incPersonas) HojaPersonas(wb, listas, unidadesList, camposPersona, cfgPersona);
        if (incVehiculos) HojaVehiculos(wb, listas, unidadesList, camposVehiculo, cfgVehiculo);
        if (incMascotas) HojaMascotas(wb, listas, unidadesList, camposMascota, cfgMascota);
        if (incTerceros) HojaTerceros(wb, listas);
        if (incZonas) HojaZonasComunes(wb, listas, camposZona, cfgZona);
        if (incEquipos) HojaEquipos(wb, listas, camposEquipo, cfgEquipo);
        listas.Cerrar();

        var (titulo, archivo) = scope switch
        {
            PlantillaCargaScope.Config => ("Plantilla de carga - Configuracion copropiedad", "Plantilla carga configuracion copropiedad.xlsx"),
            PlantillaCargaScope.Residentes => ("Plantilla de carga - Residentes", "Plantilla carga residentes.xlsx"),
            _ => ("Plantilla de carga - Unidades privadas", "Plantilla carga unidades privadas.xlsx"),
        };
        wb.Properties.Author = "PROPIA";
        wb.Properties.Company = "A&D GROUP S.A.S";
        wb.Properties.Title = titulo;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return (ms.ToArray(), archivo);
    }

    /// <summary>
    /// Hoja OCULTA con las listas de los desplegables. Cada lista ocupa una columna y se expone
    /// como NOMBRE DEFINIDO, que es lo que referencia la validacion de datos.
    ///
    /// Reemplaza a las listas "inline" (la formula "a,b,c" dentro de la propia validacion), que
    /// tienen dos limites de Excel: no admiten valores con coma y el texto completo no puede pasar
    /// de 255 caracteres. Al superarlos, la columna se quedaba SIN desplegable y el usuario tenia
    /// que adivinar los valores validos. Con la hoja de referencia no hay tope practico.
    ///
    /// Se referencia por nombre definido y no por "HOJA!$A$1:$A$9" porque la referencia directa a
    /// otra hoja en una validacion de datos no funciona en Excel 2007; el nombre si.
    /// </summary>
    private sealed class HojaListas
    {
        private const string NombreHoja = "PROPIA_LISTAS";

        private readonly XLWorkbook _wb;
        private readonly IXLWorksheet _ws;
        private readonly Dictionary<string, string?> _definidas = new(StringComparer.OrdinalIgnoreCase);
        private int _col;

        public HojaListas(XLWorkbook wb)
        {
            _wb = wb;
            _ws = wb.AddWorksheet(NombreHoja);
        }

        /// <summary>
        /// Escribe una lista en la hoja y devuelve la formula para la validacion ("=LISTA_TIPO").
        /// Null si la lista queda vacia: esa columna se deja libre en vez de poner un desplegable
        /// sin opciones, que bloquearia la captura.
        /// </summary>
        public string? Definir(string clave, IEnumerable<string> valores)
        {
            // Una misma clave se pide desde varias hojas (SI_NO, TIPO_ID): se escribe UNA vez y todas
            // apuntan al mismo nombre. Definirla dos veces reventaria por nombre duplicado.
            if (_definidas.TryGetValue(clave, out var ya)) return ya;

            var vals = valores.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();
            if (vals.Count == 0)
            {
                _definidas[clave] = null;
                return null;
            }

            _col++;
            _ws.Cell(1, _col).Value = clave;                 // encabezado, solo para poder leer la hoja
            _ws.Cell(1, _col).Style.Font.Bold = true;
            for (var i = 0; i < vals.Count; i++) _ws.Cell(i + 2, _col).Value = vals[i];

            var nombre = "LISTA_" + Sanear(clave);
            _wb.DefinedNames.Add(nombre, _ws.Range(2, _col, vals.Count + 1, _col));
            var formula = "=" + nombre;
            _definidas[clave] = formula;
            return formula;
        }

        /// <summary>Manda la hoja al final y la oculta. Se llama cuando ya se definieron todas.</summary>
        public void Cerrar()
        {
            _ws.Columns().AdjustToContents();
            _ws.Position = _wb.Worksheets.Count;
            _ws.Hide();
        }

        // Un nombre definido de Excel solo admite letras, digitos y guion bajo, y no puede empezar
        // por digito. Las claves las damos nosotras, pero se sanean igual por si entra un alias.
        private static string Sanear(string clave)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in clave.ToUpperInvariant())
                sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            var s = sb.ToString();
            return s.Length > 0 && char.IsDigit(s[0]) ? "L" + s : s;
        }
    }

    // ===================== Hojas de datos =====================
    // La hoja de unidades solo trae las columnas de los campos ACTIVOS de la copropiedad. Cada
    // columna declara su clave en unidad_campos_config (entidad 'unidad'); Clave = null marca las
    // columnas ESTRUCTURALES, que nunca se filtran: UNIDAD PRIVADA es obligatoria para el importador
    // y PRINCIPAL es la que vincula un anexo con su unidad principal. Sin ellas la plantilla quedaria
    // inservible, asi que no dependen de la configuracion.
    private static void HojaUnidades(XLWorkbook wb, HojaListas listas,
        List<CampoDin> camposUnidad, ConfigCamposUnidad cfg, List<(Guid Id, string Nombre)> tiposPropios)
    {
        // Las columnas salen del catalogo UNICO de campos de sistema (UnidadCamposSistema), el mismo
        // que alimenta la tabla de unidades. Antes esta lista estaba duplicada aqui y se quedo corta:
        // area, estado, piso, habitaciones, banos, parqueaderos, paga admin, cuota y observaciones se
        // podian activar en la copropiedad pero NO salian en la plantilla ni se podian importar.
        var cand = new List<ColP>();
        foreach (var campo in UnidadCamposSistema.Todos)
        {
            if (campo.SiempreEnPlantilla || cfg.Visible(campo.Clave))
                cand.Add(new(campo.Clave, campo.Encabezado, AyudaDe(campo, cfg)));
            // PRINCIPAL va pegada a AGRUPACION y es estructural: es la que vincula un anexo con su
            // unidad principal, asi que se emite este oculta o no la agrupacion.
            if (campo.Clave == "agrupacion")
                cand.Add(new(ClavePrincipal, "PRINCIPAL", "Obligatorio si es Anexo (3): codigo de la unidad principal (del archivo o ya existente). Sin ella, el anexo no se carga"));
        }
        AgregarColumnasDinamicas(cand, camposUnidad);   // ya vienen filtrados por visibilidad
        var cols = OrdenarComoTabla(cand, cfg, "UNIDAD PRIVADA");

        var ws = Encabezado(wb, "UNIDADES PRIVADAS", cols);
        DropdownsDinamicos(ws, cols, camposUnidad, listas);
        // Dropdowns y ejemplo POR ENCABEZADO (no por posicion): al filtrar columnas los indices se
        // mueven, y una columna ausente simplemente no recibe nada.
        // TIPO: los tipos que ofrece ESTA copropiedad (del sistema que no oculto + los propios), con
        // la misma etiqueta que muestra la app. Antes se volcaba el enum crudo: los tipos propios no
        // aparecian y, si el usuario los escribia a mano, se guardaban como Apartamento en silencio.
        Dropdown(ws, Indice(cols, "TIPO"), listas.Definir("TIPO_UNIDAD", cfg.OpcionesTipo(tiposPropios)));
        Dropdown(ws, Indice(cols, "AGRUPACION"), listas.Definir("AGRUPACION", new[] { "1", "2", "3" }));
        // ESTADO: las opciones que tenga configuradas la copropiedad (las ocultas no se ofrecen).
        Dropdown(ws, Indice(cols, "ESTADO"), listas.Definir("ESTADO_UNIDAD", cfg.OpcionesEstado()));
        Dropdown(ws, Indice(cols, "PAGA ADMIN"), listas.Definir("SI_NO", SiNo));
        // La fila de ejemplo marca UNIDAD PRIVADA con el sentinel "EJEMPLO (borrar fila)": el
        // importador ignora toda fila que lo lleve (ver LeerHoja). El formato real del codigo lo
        // explica la ayuda de la columna.
        Ejemplo(ws, cols,
            ("UNIDAD PRIVADA", EjemploMarca),
            ("TIPO", "Apartamento"), ("AGRUPACION", "2"), ("COEFICIENTE", "1.25"));
        Ajustar(ws, cols.Count);
    }

    // Ayuda de la columna. Si la copropiedad renombro el campo, se dice en la misma linea: el
    // ENCABEZADO se mantiene canonico (es el contrato con el importador y hace que un archivo sirva
    // para varias copropiedades), pero el usuario necesita reconocer su campo por el nombre que le puso.
    private static string AyudaDe(UnidadCampoSistema campo, ConfigCamposUnidad cfg)
        => AyudaConAlias(campo.Encabezado, campo.Ayuda, cfg.Alias(campo.Clave));

    // Ayuda de una columna con el renombre del tenant en la misma linea (el ENCABEZADO se mantiene
    // canonico; el alias solo se muestra en la ayuda). Contrato comun a las 4 hojas config-driven.
    private static string AyudaConAlias(string encabezado, string ayudaBase, string? alias)
        => string.IsNullOrWhiteSpace(alias) || string.Equals(alias, encabezado, StringComparison.OrdinalIgnoreCase)
            ? ayudaBase
            : $"{ayudaBase}{(ayudaBase.Length > 0 ? " " : "")}(en esta copropiedad: {alias})";

    // PERSONAS: config-driven como UNIDADES. Columnas del catalogo unico (PersonaCamposSistema), con el
    // encabezado CANONICO en la fila 2 y el alias del tenant en la ayuda. PROFESION y ROLL EXCLUIDOS a
    // proposito (Persona no tiene columna Profesion; el rol/RBAC no se setea por carga de Excel = seguridad).
    // UNIDAD PRIVADA es estructural (el importador la necesita) y trae un desplegable con las unidades ya
    // cargadas de la copropiedad; no depende de config.
    private static void HojaPersonas(XLWorkbook wb, HojaListas listas, string? unidadesRange,
        List<CampoDin> camposPersona, ConfigCamposUnidad cfg)
    {
        var cand = new List<ColP>
        {
            new("unidad", "UNIDAD PRIVADA", "Elige la unidad de la lista (o escribe su codigo si aun no existe)"),
        };
        foreach (var campo in PersonaCamposSistema.Todos)
            if (campo.SiempreEnPlantilla || cfg.VisibleConDefault(campo.Clave, campo.VisiblePorDefecto))
                cand.Add(new(ClaveTablaPersona(campo.Clave), campo.Encabezado, AyudaConAlias(campo.Encabezado, campo.Ayuda, cfg.Alias(campo.Clave))));
        AgregarColumnasDinamicas(cand, camposPersona);
        var cols = OrdenarComoTabla(cand, cfg, "UNIDAD PRIVADA");

        var ws = Encabezado(wb, "PERSONAS", cols);
        DropdownsDinamicos(ws, cols, camposPersona, listas);
        Dropdown(ws, Indice(cols, "UNIDAD PRIVADA"), unidadesRange);
        Dropdown(ws, Indice(cols, "TIPO RESIDENTE"), listas.Definir("TIPO_RESIDENTE", PersonaCamposSistema.TiposResidenteSemilla));
        Dropdown(ws, Indice(cols, "TIPO ID"), listas.Definir("TIPO_ID", TiposId));
        Dropdown(ws, Indice(cols, "SEXO"), listas.Definir("SEXO", new[] { "M", "F" }));
        Ejemplo(ws, cols,
            ("TIPO RESIDENTE", "Propietario"),
            ("TIPO ID", "CC"), ("NOMBRE", EjemploMarca), ("IDENTIFICACION", "123456789"),
            ("EMAIL", "juan@correo.com"), ("TELEFONO", "3001234567"), ("SEXO", "M"), ("FECHA NACIMIENTO", "1985-04-12"));
        Ajustar(ws, cols.Count);
    }

    private static void HojaVehiculos(XLWorkbook wb, HojaListas listas, string? unidadesRange,
        List<CampoDin> camposVehiculo, ConfigCamposUnidad cfg)
    {
        var cand = new List<ColP>
        {
            new("unidad", "UNIDAD PRIVADA", "Elige la unidad de la lista (o escribe su codigo si aun no existe)"),
        };
        foreach (var campo in VehiculoCamposSistema.Todos)
            if (campo.SiempreEnPlantilla || cfg.VisibleConDefault(campo.Clave, campo.VisiblePorDefecto))
                cand.Add(new(campo.Clave, campo.EncabezadoPlantilla, AyudaConAlias(campo.EncabezadoPlantilla, campo.Ayuda, cfg.Alias(campo.Clave))));
        AgregarColumnasDinamicas(cand, camposVehiculo);
        var cols = OrdenarComoTabla(cand, cfg, "UNIDAD PRIVADA");

        var ws = Encabezado(wb, "VEHICULOS", cols);
        DropdownsDinamicos(ws, cols, camposVehiculo, listas);
        Dropdown(ws, Indice(cols, "UNIDAD PRIVADA"), unidadesRange);
        Dropdown(ws, Indice(cols, "TIPO DE VEHICULO"), listas.Definir("TIPO_VEHICULO", EnumNombres<Domain.Enums.TipoVehiculo>()));
        Ejemplo(ws, cols,
            ("PLACA", EjemploMarca),
            ("TIPO DE VEHICULO", "Automovil"), ("MARCA", "Mazda"), ("MODELO", "2022"), ("COLOR", "Gris"));
        Ajustar(ws, cols.Count);
    }

    private static void HojaMascotas(XLWorkbook wb, HojaListas listas, string? unidadesRange,
        List<CampoDin> camposMascota, ConfigCamposUnidad cfg)
    {
        var cand = new List<ColP>
        {
            new("unidad", "UNIDAD PRIVADA", "Elige la unidad de la lista (o escribe su codigo si aun no existe)"),
        };
        foreach (var campo in MascotaCamposSistema.Todos)
            if (campo.SiempreEnPlantilla || cfg.VisibleConDefault(campo.Clave, campo.VisiblePorDefecto))
                cand.Add(new(campo.Clave, campo.EncabezadoPlantilla, AyudaConAlias(campo.EncabezadoPlantilla, campo.Ayuda, cfg.Alias(campo.Clave))));
        AgregarColumnasDinamicas(cand, camposMascota);
        var cols = OrdenarComoTabla(cand, cfg, "UNIDAD PRIVADA");

        var ws = Encabezado(wb, "MASCOTAS", cols);
        DropdownsDinamicos(ws, cols, camposMascota, listas);
        Dropdown(ws, Indice(cols, "UNIDAD PRIVADA"), unidadesRange);
        Dropdown(ws, Indice(cols, "TIPO MASCOTA"), listas.Definir("TIPO_MASCOTA",
            cfg.OpcionesMascotaTipo(EnumNombres<Domain.Enums.TipoMascota>())));
        Ejemplo(ws, cols,
            ("NOMBRE", EjemploMarca),
            ("TIPO MASCOTA", "Perro"), ("RAZA", "Labrador"));
        Ajustar(ws, cols.Count);
    }

    // Un tercero NO se relaciona con una unidad; solo con la copropiedad activa (se crea global + un
    // vinculo en la copropiedad). Por eso no hay columnas ALCANCE ni UNIDAD PRIVADA.
    private static void HojaTerceros(XLWorkbook wb, HojaListas listas)
    {
        var cols = new List<(string H, string Ayuda)>
        {
            ("TIPO ID", "Elige de la lista"),
            ("NOMBRE", "Nombre completo / razon social"),
            ("IDENTIFICACION", "Documento/NIT"),
            ("EMAIL", ""), ("TELEFONO", ""),
        };
        var ws = Encabezado(wb, "TERCEROS", cols);
        Dropdown(ws, Indice(cols, "TIPO ID"), listas.Definir("TIPO_ID", TiposId));
        // NOMBRE lleva el sentinel "EJEMPLO (borrar fila)": el importador ignora la fila que lo trae.
        Ejemplo(ws, cols,
            ("TIPO ID", "CC"), ("NOMBRE", EjemploMarca), ("IDENTIFICACION", "987654321"),
            ("EMAIL", "maria@correo.com"), ("TELEFONO", "3009876543"));
        Ajustar(ws, cols.Count);
    }

    // ===================== Hojas nuevas: Zonas comunes y Equipos =====================
    private static void HojaZonasComunes(XLWorkbook wb, HojaListas listas, List<CampoDin> camposZona, ConfigCamposUnidad cfg)
    {
        // Las claves son las de ZonaCamposSistema (las mismas con las que la tabla de zonas guarda
        // alias/oculto/orden en unidad_campos_config, entidad 'zona').
        var cand = new List<ColP>
        {
            new("nombre", "NOMBRE", "Nombre de la zona (obligatorio)"),
            new("categoria", "CATEGORIA", "Elige de la lista"),
            new("reservable", "RESERVABLE", "Si / No"),
            new("aforo", "AFORO", "Capacidad en personas (numero)"),
            new("estado", "ESTADO", "Elige de la lista"),
            new("descripcion", "DESCRIPCION", ""),
            new("tarifa", "TARIFA RESERVA", "Valor de la reserva (numero)"),
            new("reglas", "REGLAS DE USO", ""),
        };
        AgregarColumnasDinamicas(cand, camposZona);
        var cols = OrdenarComoTabla(cand, cfg, "NOMBRE");

        var ws = Encabezado(wb, "ZONAS COMUNES", cols);
        DropdownsDinamicos(ws, cols, camposZona, listas);
        Dropdown(ws, Indice(cols, "CATEGORIA"), listas.Definir("CATEGORIA_ZONA", EnumNombres<CategoriaZonaComun>()));
        Dropdown(ws, Indice(cols, "RESERVABLE"), listas.Definir("SI_NO", SiNo));
        Dropdown(ws, Indice(cols, "ESTADO"), listas.Definir("ESTADO_ZONA", EnumNombres<EstadoZonaComunMantenimiento>()));
        // NOMBRE lleva el sentinel "EJEMPLO (borrar fila)": el importador ignora la fila que lo trae.
        Ejemplo(ws, cols,
            ("NOMBRE", EjemploMarca), ("CATEGORIA", "Social"), ("RESERVABLE", "Si"), ("AFORO", "80"),
            ("ESTADO", "Activa"), ("DESCRIPCION", "Salon para eventos"), ("TARIFA RESERVA", "50000"),
            ("REGLAS DE USO", "Reservar con 3 dias"));
        Ajustar(ws, cols.Count);
    }

    private static void HojaEquipos(XLWorkbook wb, HojaListas listas, List<CampoDin> camposEquipo, ConfigCamposUnidad cfg)
    {
        // Las claves son las de EquipoCamposSistema (las mismas con las que la tabla de equipos guarda
        // alias/oculto/orden en unidad_campos_config, entidad 'equipo').
        var cand = new List<ColP>
        {
            new("nombre", "NOMBRE", "Nombre del equipo/activo (obligatorio)"),
            new("categoria", "CATEGORIA", "Elige de la lista"),
            new("tipo", "TIPO", "Equipo / Activo"),
            new("cantidad", "CANTIDAD", "Numero (>=1)"),
            new("reservable", "RESERVABLE", "Si / No"),
            new("modelo", "MODELO", ""),
            new("serie", "NUMERO DE SERIE", ""),
            new("ubicacion", "UBICACION", ""),
            new("estado", "ESTADO", "Elige de la lista"),
            new("observaciones", "OBSERVACIONES", ""),
            new("vidautil", "VIDA UTIL", "Anios (numero)"),
            new("valoradq", "VALOR ADQUISICION", "Numero"),
            new("proveedor", "PROVEEDOR", ""),
            new("numfactura", "NUMERO FACTURA", ""),
        };
        AgregarColumnasDinamicas(cand, camposEquipo);
        var cols = OrdenarComoTabla(cand, cfg, "NOMBRE");

        var ws = Encabezado(wb, "EQUIPOS", cols);
        DropdownsDinamicos(ws, cols, camposEquipo, listas);
        Dropdown(ws, Indice(cols, "CATEGORIA"), listas.Definir("CATEGORIA_EQUIPO", EnumNombres<CategoriaEquipo>()));
        Dropdown(ws, Indice(cols, "TIPO"), listas.Definir("TIPO_ELEMENTO", EnumNombres<TipoElemento>()));
        Dropdown(ws, Indice(cols, "RESERVABLE"), listas.Definir("SI_NO", SiNo));
        Dropdown(ws, Indice(cols, "ESTADO"), listas.Definir("ESTADO_EQUIPO", EnumNombres<EstadoEquipoActivo>()));
        // NOMBRE lleva el sentinel "EJEMPLO (borrar fila)": el importador ignora la fila que lo trae.
        Ejemplo(ws, cols,
            ("NOMBRE", EjemploMarca), ("CATEGORIA", "Bombeo"), ("TIPO", "Equipo"), ("CANTIDAD", "1"),
            ("RESERVABLE", "No"), ("MODELO", "BX-200"), ("NUMERO DE SERIE", "SER-123"),
            ("UBICACION", "Cuarto de bombas"), ("ESTADO", "Operativo"), ("OBSERVACIONES", "Revision mensual"),
            ("VIDA UTIL", "10"), ("VALOR ADQUISICION", "5000000"), ("PROVEEDOR", "HidroServicios"),
            ("NUMERO FACTURA", "FAC-001"));
        Ajustar(ws, cols.Count);
    }

    // ===================== Helpers de formato =====================

    // Agrega AL FINAL de la hoja una columna por cada campo dinamico del catalogo de la
    // copropiedad, con el encabezado entre corchetes ("[N de medidor]"). Los corchetes son el
    // contrato con el importador: UnidadesCargaImportService reconoce ese encabezado, resuelve el
    // label contra el catalogo de la entidad y guarda el valor. Van al final para no mover los
    // indices de columna de los dropdowns ni de la fila de ejemplo (Ejemplo escribe solo el prefijo
    // de valores que recibe, asi que las columnas dinamicas quedan sin muestra).
    private static void AgregarColumnasDinamicas(List<ColP> cols, List<CampoDin> campos)
    {
        // La clave "cd:{id}" es la misma con la que la tabla guarda el orden/visibilidad del campo propio.
        // La ayuda dice el formato que espera el importador segun el tipo (fecha, numero, Si/No...).
        foreach (var c in campos) cols.Add(new("cd:" + c.Id, $"[{c.Label}]", CampoValorTipado.AyudaPlantilla(c.Tipo)));
    }

    // Desplegable en las columnas de campos propios Lista (sus opciones) y Si/No. El resto queda libre:
    // el importador valida el formato y reporta la celda que no cumple.
    private static void DropdownsDinamicos(IXLWorksheet ws, List<(string H, string Ayuda)> cols, List<CampoDin> campos, HojaListas listas)
    {
        foreach (var c in campos)
        {
            var col = Indice(cols, $"[{c.Label}]");
            if (c.Tipo == TipoCampoTablero.Booleano) Dropdown(ws, col, listas.Definir("SI_NO", SiNo));
            else if (c.Tipo == TipoCampoTablero.Seleccion)
                Dropdown(ws, col, listas.Definir("CD_" + c.Id.ToString("N").ToUpperInvariant(), CampoValorTipado.OpcionesLista(c.Opciones)));
        }
    }

    // Campo propio de una hoja: lo que la plantilla necesita para la columna, su ayuda y su desplegable.
    private readonly record struct CampoDin(Guid Id, string Label, TipoCampoTablero Tipo, string? Opciones);

    // ===================== Orden de columnas = orden de la tabla =====================
    // Una columna candidata de una hoja: la CLAVE con la que la tabla del modulo guarda su orden en
    // unidad_campos_config ("coef", "nombre", "cd:{id}"...), el encabezado y la ayuda.
    private readonly record struct ColP(string Clave, string H, string Ayuda);
    private const string ClavePrincipal = "__principal";

    // Ordena las columnas de una hoja IGUAL que la tabla de ese modulo: manda el 'orden' guardado por
    // campo (Configurar / arrastre de columnas); los campos sin orden van despues conservando el orden
    // del catalogo (OrderBy es estable), que es exactamente la regla de los paneles. Asi la plantilla
    // descargada trae las columnas en la misma posicion que ve el usuario y puede pegar datos "a ojo"
    // sin que caigan bajo otro titulo. El importador lee por encabezado, asi que cualquier orden carga.
    // 'primera' (UNIDAD PRIVADA / NOMBRE) queda siempre de primera, como su columna fija en la tabla;
    // PRINCIPAL se pega a AGRUPACION porque solo tiene sentido a su lado.
    private static List<(string H, string Ayuda)> OrdenarComoTabla(List<ColP> cand, ConfigCamposUnidad cfg, string primera)
    {
        var ordenadas = cand.Select((c, i) => (c, ord: cfg.Orden(c.Clave) ?? 1000 + i))
            .OrderBy(x => x.ord).Select(x => x.c).ToList();
        var ip = ordenadas.FindIndex(c => c.H == primera);
        if (ip > 0) { var f = ordenadas[ip]; ordenadas.RemoveAt(ip); ordenadas.Insert(0, f); }
        var ipr = ordenadas.FindIndex(c => c.Clave == ClavePrincipal);
        if (ipr >= 0)
        {
            var pr = ordenadas[ipr];
            ordenadas.RemoveAt(ipr);
            var ia = ordenadas.FindIndex(c => c.Clave == "agrupacion");
            ordenadas.Insert(ia >= 0 ? ia + 1 : ipr, pr);
        }
        return ordenadas.Select(c => (c.H, c.Ayuda)).ToList();
    }

    // La tabla de Residentes guarda el orden con sus propias claves para dos campos del catalogo de
    // persona: IDENTIFICACION es la columna "documento" y TIPO RESIDENTE es "rol".
    private static string ClaveTablaPersona(string clave) => clave switch
    {
        "identificacion" => "documento",
        "tiporesidente" => "rol",
        _ => clave
    };

    private static IXLWorksheet Encabezado(XLWorkbook wb, string nombre, List<(string H, string Ayuda)> cols)
    {
        var ws = wb.AddWorksheet(nombre);
        var n = cols.Count;

        // Fila 1: banner de marca PROPIA.
        var banner = ws.Range(1, 1, 1, n).Merge();
        banner.Value = $"PROPIA   |   Carga masiva   |   {nombre}";
        banner.Style.Fill.BackgroundColor = Brand;
        banner.Style.Font.FontColor = XLColor.White;
        banner.Style.Font.Bold = true;
        banner.Style.Font.FontSize = 13;
        banner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        banner.Style.Alignment.Indent = 1;
        ws.Row(1).Height = 26;

        // Fila 2: encabezados. Fila 3: ayuda.
        for (var i = 0; i < n; i++)
        {
            var c = ws.Cell(2, i + 1);
            c.Value = cols[i].H;
            c.Style.Font.Bold = true;
            c.Style.Fill.BackgroundColor = Ink;
            c.Style.Font.FontColor = XLColor.White;
            c.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            c.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            c.Style.Border.BottomBorderColor = Brand;

            var a = ws.Cell(3, i + 1);
            a.Value = cols[i].Ayuda;
            a.Style.Font.FontColor = BrandText;
            a.Style.Font.Italic = true;
            a.Style.Font.FontSize = 9;
            a.Style.Fill.BackgroundColor = Soft;
            // Ajuste de texto + alineacion arriba: la ayuda multilinea cabe en una fila de altura
            // FIJA (igual que el archivo guia) en vez de estirar la fila a un tamano enorme.
            a.Style.Alignment.WrapText = true;
            a.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        }
        ws.Row(2).Height = 20;
        ws.Row(3).Height = 97.2;   // altura fija de la fila de informacion (guia: ht=97.2)
        ws.SheetView.FreezeRows(3);
        return ws;
    }

    private static void Dropdown(IXLWorksheet ws, int col, string? listFormula)
        => AplicarLista(ws, col, listFormula);

    // Listas cortas que se repiten entre hojas. Se definen una vez en la hoja de listas y todas las
    // columnas apuntan al mismo nombre.
    private static readonly string[] SiNo = { "Si", "No" };
    private static readonly string[] TiposId = { "CC", "CE", "Pasaporte", "NIT", "Otro" };

    // Numero de columna (1-based) de un encabezado; 0 si la columna no se emitio (campo oculto).
    private static int Indice(List<(string H, string Ayuda)> cols, string encabezado)
        => cols.FindIndex(c => string.Equals(c.H, encabezado, StringComparison.OrdinalIgnoreCase)) + 1;

    private static void AplicarLista(IXLWorksheet ws, int col, string? listFormula)
    {
        if (col <= 0) return;                            // columna filtrada -> no hay nada que validar
        if (string.IsNullOrEmpty(listFormula)) return;   // sin lista -> columna libre (sin dropdown)
        var dv = ws.Range(DataStart, col, MaxRows, col).CreateDataValidation();
        dv.List(listFormula, true);
        dv.IgnoreBlanks = true;
        // Rechaza valores fuera de la lista y muestra ayuda al seleccionar la celda.
        dv.ErrorStyle = XLErrorStyle.Stop;
        dv.ShowErrorMessage = true;
        dv.ErrorTitle = "Valor no valido";
        dv.ErrorMessage = "Elige un valor de la lista desplegable.";
        dv.ShowInputMessage = true;
        dv.InputTitle = "Lista";
        dv.InputMessage = "Haz clic en la flecha y elige de la lista.";
    }

    private static void Ajustar(IXLWorksheet ws, int nCols)
    {
        for (var i = 1; i <= nCols; i++) ws.Column(i).Width = 18;
    }

    // Sentinel de la fila de ejemplo: el importador ignora toda fila que lo lleve en cualquier celda
    // (ver LeerHoja). Se escribe en una columna de texto libre de cada hoja (UNIDAD PRIVADA / NOMBRE /
    // PLACA). Asi la fila 4 sirve de guia y no se carga.
    public const string EjemploMarca = "EJEMPLO (borrar fila)";

    // Escribe la fila de ejemplo (fila 4) direccionando POR ENCABEZADO: la usan las hojas cuyas columnas se
    // filtran por visibilidad, donde la posicion de cada columna no es fija. Un valor de un
    // encabezado que no se emitio simplemente se descarta (no desplaza al resto).
    private static void Ejemplo(IXLWorksheet ws, List<(string H, string Ayuda)> cols,
        params (string H, string V)[] valores)
    {
        var muted = XLColor.FromHtml("#9AA7B4");
        foreach (var (h, v) in valores)
        {
            if (string.IsNullOrEmpty(v)) continue;
            var col = Indice(cols, h);
            if (col <= 0) continue;
            EjemploCelda(ws, col, v, muted);
        }
    }

    private static void EjemploCelda(IXLWorksheet ws, int col, string valor, XLColor muted)
    {
        var c = ws.Cell(DataStart, col);
        c.Value = valor;
        c.Style.Font.Italic = true;
        c.Style.Font.FontColor = muted;
    }

    // Nombres de un enum, para las listas desplegables (coinciden con lo que parsea el importador).
    private static IEnumerable<string> EnumNombres<TEnum>() where TEnum : struct, Enum
        => Enum.GetNames<TEnum>();

    // ===================== Visibilidad de campos de la unidad =====================

    // Campos FIJOS de la unidad visibles cuando la copropiedad no tiene fila en unidad_campos_config.
    // Sale del catalogo unico (los 5 modulos contributivos, area, piso, etc. nacen OCULTOS), asi que
    // este servicio y la tabla de unidades no pueden discrepar sobre que se ve por defecto.
    private static readonly HashSet<string> CamposUnidadVisiblesPorDefecto =
        new(UnidadCamposSistema.ClavesVisiblesPorDefecto, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Configuracion de los campos de la unidad para ESTA copropiedad (unidad_campos_config,
    /// entidad 'unidad'): que se ve, como lo renombro el usuario y que opciones tiene una lista.
    /// Un campo SIN fila de config usa su default del catalogo.
    /// </summary>
    private sealed class ConfigCamposUnidad
    {
        private readonly Dictionary<string, (bool Oculto, string? Alias, string? Opciones, int? Orden)> _filas;
        public ConfigCamposUnidad(Dictionary<string, (bool, string?, string?, int?)> filas) => _filas = filas;
        /// <summary>Posicion guardada de la columna en la tabla (Configurar / arrastre); null si nadie la movio.</summary>
        public int? Orden(string clave) => _filas.TryGetValue(clave, out var f) ? f.Orden : null;

        public bool Visible(string clave)
        {
            if (_filas.TryGetValue(clave, out var f)) return !f.Oculto;
            // Sin config: los campos personalizados ("cd:{id}") entran visibles (igual que en la
            // tabla de unidades) y de los fijos solo los que nacen visibles.
            return clave.StartsWith("cd:", StringComparison.OrdinalIgnoreCase)
                || CamposUnidadVisiblesPorDefecto.Contains(clave);
        }

        public string? Alias(string clave)
            => _filas.TryGetValue(clave, out var f) ? f.Alias : null;

        /// <summary>Visibilidad generica para entidades cuyos defaults NO son los de la unidad
        /// (personas/vehiculos/mascotas): sin fila de config, los campos propios ("cd:{id}") entran
        /// visibles y los de sistema segun su default del catalogo.</summary>
        public bool VisibleConDefault(string clave, bool defaultVisible)
        {
            if (_filas.TryGetValue(clave, out var f)) return !f.Oculto;
            return clave.StartsWith("cd:", StringComparison.OrdinalIgnoreCase) || defaultVisible;
        }

        /// <summary>Opciones VISIBLES del campo ESTADO, en su orden; si no hay config, las de fabrica.</summary>
        public IEnumerable<string> OpcionesEstado()
        {
            var raw = _filas.TryGetValue("estado", out var f) ? f.Opciones : null;
            var guardadas = LeerOpciones(raw);
            return guardadas.Count == 0 ? UnidadCamposSistema.EstadosSemilla : guardadas;
        }

        /// <summary>Opciones del campo TIPO MASCOTA para esta copropiedad: las que personalizo (semillas +
        /// propias agregadas por la copropiedad, guardadas como etiquetas) o, si no personalizo, las de
        /// fabrica (el enum). Es lo que ofrece el desplegable de la plantilla; el importador resuelve una
        /// etiqueta que no es semilla como tipo propio.</summary>
        public IEnumerable<string> OpcionesMascotaTipo(IEnumerable<string> fabrica)
        {
            var raw = _filas.TryGetValue("tipo", out var f) ? f.Opciones : null;
            var guardadas = LeerOpciones(raw);
            return guardadas.Count == 0 ? fabrica : guardadas;
        }

        /// <summary>
        /// Opciones del campo TIPO para esta copropiedad: los tipos del sistema que no haya ocultado
        /// mas sus tipos PROPIOS. Se emiten con la ETIQUETA que ve el usuario en la app (no el nombre
        /// crudo del enum), que es lo que el importador sabe resolver.
        /// La configuracion guarda las ocultas con clave "e:{Enum}" (del sistema) y "c:{guid}" (propio).
        /// </summary>
        public IEnumerable<string> OpcionesTipo(IEnumerable<(Guid Id, string Nombre)> propios)
        {
            var raw = _filas.TryGetValue("tipo", out var f) ? f.Opciones : null;
            var ocultas = OpcionesOcultas(raw);
            foreach (var (tipo, etiqueta) in TiposUnidadCatalogo.Todos)
                if (!ocultas.Contains("e:" + tipo)) yield return etiqueta;
            foreach (var (id, nombre) in propios)
                if (!ocultas.Contains("c:" + id) && !string.IsNullOrWhiteSpace(nombre)) yield return nombre.Trim();
        }

        // Claves de opciones marcadas como OCULTAS (para las listas cuyo universo no vive en la
        // config, como TIPO: ahi lo guardado solo dice que se oculto y en que orden).
        private static HashSet<string> OpcionesOcultas(string? raw)
        {
            var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(raw) || !raw.TrimStart().StartsWith('[')) return res;
            try
            {
                var ops = System.Text.Json.JsonSerializer.Deserialize<List<OpcionListaJson>>(raw);
                foreach (var o in ops ?? new()) if (o.Oculta && !string.IsNullOrWhiteSpace(o.K)) res.Add(o.K.Trim());
            }
            catch { /* config corrupta: no se oculta nada */ }
            return res;
        }

        // Mismo formato que escribe el panel de Configurar: JSON [{"K":"...","Oculta":false}].
        // Tolera el formato legado (una opcion por linea) para las copropiedades configuradas antes.
        private static List<string> LeerOpciones(string? raw)
        {
            var res = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return res;
            var t = raw.TrimStart();
            if (t.StartsWith('['))
            {
                try
                {
                    var ops = System.Text.Json.JsonSerializer.Deserialize<List<OpcionListaJson>>(raw);
                    foreach (var o in ops ?? new()) if (!o.Oculta && !string.IsNullOrWhiteSpace(o.K)) res.Add(o.K.Trim());
                }
                catch { /* config corrupta: se cae a las opciones de fabrica */ }
                return res;
            }
            foreach (var l in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                res.Add(l);
            return res;
        }

        private sealed record OpcionListaJson(string K, bool Oculta = false);
    }

    private Task<ConfigCamposUnidad> ConfigCamposUnidadAsync(CancellationToken ct)
        => ConfigCamposAsync("unidad", ct);

    // Config de campos de una entidad cualquiera (unidad_campos_config es generica por (Entidad, CampoClave)):
    // alias/oculto/opciones por copropiedad. La usan tanto la hoja UNIDADES como PERSONAS/VEHICULOS/MASCOTAS.
    private async Task<ConfigCamposUnidad> ConfigCamposAsync(string entidad, CancellationToken ct)
    {
        var filas = await _db.UnidadCamposConfig.AsNoTracking()
            .Where(c => c.Entidad == entidad)
            .Select(c => new { c.CampoClave, c.Oculto, c.Alias, c.Opciones, c.Orden })
            .ToListAsync(ct);
        var map = new Dictionary<string, (bool, string?, string?, int?)>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in filas) map[(f.CampoClave ?? "").Trim()] = (f.Oculto, f.Alias, f.Opciones, f.Orden);
        return new ConfigCamposUnidad(map);
    }

    // ===================== Referencia: unidades ya cargadas (para el desplegable) =====================
    // Codigos de las unidades de la copropiedad ACTIVA (RLS ya acota por app.tenant_id). El codigo de la
    // unidad ES su Numero (texto libre), que es lo que el importador resuelve en ResolverUnidad.
    private async Task<List<string>> UnidadesCodigosAsync(CancellationToken ct)
    {
        var unis = await _db.UnidadesPrivadas.AsNoTracking()
            .Select(u => u.Numero)
            .ToListAsync(ct);
        var codigos = new List<string>();
        foreach (var numero in unis)
        {
            var n = (numero ?? "").Trim();
            if (n.Length == 0) continue;
            codigos.Add(n);
        }
        return codigos.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
