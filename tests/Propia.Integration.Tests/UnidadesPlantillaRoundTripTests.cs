using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Propia.Application.MiCopropiedad;
using Propia.Domain.Entities;
using Propia.Domain.Enums;
using Propia.Infrastructure.MiCopropiedad;
using Propia.Infrastructure.Persistence;
using Propia.Infrastructure.Storage;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Contrato de la carga masiva de unidades: un campo de sistema que la copropiedad tenga VISIBLE
/// tiene que salir como columna en la plantilla Y poder importarse.
///
/// Existe porque se rompio: la lista de columnas de UnidadesPlantillaService estaba duplicada a mano
/// y se quedo corta frente a la tabla de unidades. AREA, ESTADO, PISO, HABITACIONES, BANOS,
/// PARQUEADEROS, PAGA ADMIN, CUOTA MENSUAL y OBSERVACIONES se podian activar en Configurar pero no
/// salian en la plantilla, asi que no habia forma de cargarlos.
///
/// El test recorre UnidadCamposSistema.Todos COMPLETO, no una lista propia: si manana se agrega un
/// campo de sistema al catalogo y no se emite o no se lee, este test falla.
/// </summary>
[Collection(nameof(PostgresCollection))]
public class UnidadesPlantillaRoundTripTests
{
    private readonly PostgresFixture _fx;

    public UnidadesPlantillaRoundTripTests(PostgresFixture fx) => _fx = fx;

    // Valor de prueba por campo, indexado por el ENCABEZADO de la plantilla.
    private static readonly Dictionary<string, string> Valores = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UNIDAD PRIVADA"] = "T1-901",
        ["TIPO"] = "Apartamento",
        ["ESTADO"] = "Arrendada",
        ["AGRUPACION"] = "1",
        ["COEFICIENTE"] = "1.25",
        ["MODULO CONTRIBUTIVO 1"] = "1.1",
        ["MODULO CONTRIBUTIVO 2"] = "2.2",
        ["MODULO CONTRIBUTIVO 3"] = "3.3",
        ["MODULO CONTRIBUTIVO 4"] = "4.4",
        ["MODULO CONTRIBUTIVO 5"] = "5.5",
        ["AREA"] = "77.5",
        ["PISO"] = "9",
        ["HABITACIONES"] = "3",
        ["BANOS"] = "2",
        ["PARQUEADEROS"] = "1",
        ["MATRICULA"] = "MAT-901",
        ["REF PAGO"] = "REF-901",
        ["PAGA ADMIN"] = "No",
        ["CUOTA MENSUAL"] = "350000",
        ["OBSERVACIONES"] = "Observacion de prueba",
    };

    [Fact]
    public async Task Todo_campo_de_sistema_visible_sale_en_la_plantilla_y_se_importa()
    {
        var tenantId = await SeedTenantAsync("CP Plantilla RoundTrip");
        try
        {
            // 1. El usuario activa TODOS los campos en Unidades > Configurar.
            await MarcarVisiblesAsync(tenantId, UnidadCamposSistema.Todos.Select(c => c.Clave));

            // 2. Se genera la plantilla de esa copropiedad.
            var ws = await GenerarHojaUnidadesAsync(tenantId);
            var encabezados = Encabezados(ws);

            // 3. Cada campo del catalogo tiene su columna. Sin esto el dato no se puede ni escribir.
            foreach (var campo in UnidadCamposSistema.Todos)
            {
                // Comparacion insensible a acentos: los encabezados de la plantilla llevan tilde y aqui se
                // contrastan con el catalogo (tambien acentuado) y con las llaves ASCII de 'Valores'.
                Assert.True(encabezados.Contains(NormH(campo.Encabezado)),
                    $"El campo '{campo.Clave}' esta visible pero la plantilla no emite su columna "
                    + $"'{campo.Encabezado}'. Columnas emitidas: {string.Join(", ", encabezados)}");
                Assert.True(Valores.Keys.Any(k => NormH(k) == NormH(campo.Encabezado)),
                    $"Campo de sistema nuevo '{campo.Clave}': agregale un valor de prueba a este test.");
            }

            // 4. Se llena una fila con un valor por campo y se importa.
            var wb = ws.Workbook;
            LlenarFila(ws, 5, "CP Plantilla RoundTrip", Valores);
            var res = await ImportarAsync(tenantId, wb);
            Assert.Empty(res.Errores);
            Assert.Equal(1, res.Unidades);

            // 5. Cada valor llego a la unidad. Se lee de la BD, no del DTO de respuesta.
            var u = await GetUnidadAsync(tenantId, "T1-901");
            Assert.Equal(TipoUnidad.Apartamento, u.Tipo);
            Assert.Equal("Arrendada", u.Estado);
            Assert.Equal(1.25m, u.CoeficientePropiedad);
            Assert.Equal(1.1m, u.ModuloContributivo1);
            Assert.Equal(2.2m, u.ModuloContributivo2);
            Assert.Equal(3.3m, u.ModuloContributivo3);
            Assert.Equal(4.4m, u.ModuloContributivo4);
            Assert.Equal(5.5m, u.ModuloContributivo5);
            Assert.Equal(77.5m, u.AreaM2);
            Assert.Equal(9, u.Piso);
            Assert.Equal(3, u.Habitaciones);
            Assert.Equal(2, u.Banos);
            Assert.Equal(1, u.Parqueaderos);
            Assert.Equal("MAT-901", u.MatriculaInmobiliaria);
            Assert.Equal("REF-901", u.ReferenciaPago);
            Assert.False(u.PagaAdministracion, "PAGA ADMIN = No debe guardarse como false");
            Assert.Equal(350000m, u.CuotaMensual);
            Assert.Equal("Observacion de prueba", u.Observaciones);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Recargar_sin_una_columna_o_con_la_celda_vacia_no_borra_lo_que_ya_tenia()
    {
        var tenantId = await SeedTenantAsync("CP Plantilla Recarga");
        try
        {
            await MarcarVisiblesAsync(tenantId, UnidadCamposSistema.Todos.Select(c => c.Clave));
            var ws1 = await GenerarHojaUnidadesAsync(tenantId);
            LlenarFila(ws1, 5, "CP Plantilla Recarga", Valores);
            var alta = await ImportarAsync(tenantId, ws1.Workbook);
            Assert.Empty(alta.Errores);

            // Segunda carga de la MISMA unidad: AREA ya no viene como columna (el usuario la oculto)
            // y PISO viene en blanco. Ninguna de las dos debe borrar el dato cargado antes.
            var ws2 = await GenerarHojaUnidadesAsync(tenantId);
            LlenarFila(ws2, 5, "CP Plantilla Recarga", Valores);
            ws2.Cell(5, ColumnaDe(ws2, "COEFICIENTE")).Value = "2.50";   // esto SI cambia
            ws2.Cell(5, ColumnaDe(ws2, "PISO")).Value = "";              // vacia -> conserva
            ws2.Column(ColumnaDe(ws2, "AREA")).Delete();                 // ausente -> conserva
            var recarga = await ImportarAsync(tenantId, ws2.Workbook);
            Assert.Empty(recarga.Errores);
            Assert.Equal(1, recarga.UnidadesActualizadas);

            var u = await GetUnidadAsync(tenantId, "T1-901");
            Assert.Equal(2.50m, u.CoeficientePropiedad);   // lo que si venia, se actualiza
            Assert.Equal(77.5m, u.AreaM2);                 // columna ausente: intacta
            Assert.Equal(9, u.Piso);                       // celda vacia: intacta
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Tipo_propio_de_la_copropiedad_se_ofrece_se_importa_y_sobrevive_a_la_recarga()
    {
        var tenantId = await SeedTenantAsync("CP Tipos Propios");
        try
        {
            var tipoId = await SeedTipoPropioAsync(tenantId, "Duplex");

            // 1. El desplegable de TIPO lo ofrece (antes solo volcaba el enum del sistema).
            var ws = await GenerarHojaUnidadesAsync(tenantId);
            Assert.Contains("Duplex", OpcionesDe(ws, "TIPO"));

            // 2. Se importa como tipo PROPIO, no como Apartamento.
            LlenarFila(ws, 5, "CP Tipos Propios", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "T1-770",
                ["TIPO"] = "Duplex",
                ["COEFICIENTE"] = "1.00",
            });
            var alta = await ImportarAsync(tenantId, ws.Workbook);
            Assert.Empty(alta.Errores);
            var u = await GetUnidadAsync(tenantId, "T1-770");
            Assert.Equal(tipoId, u.TipoCustomId);

            // 3. El usuario oculta TIPO y vuelve a cargar: la plantilla ya no trae la columna y el
            //    tipo propio NO se pierde. Antes el importador nunca enviaba TipoCustomId, asi que
            //    cada recarga lo borraba y la unidad quedaba como Apartamento.
            await OcultarCampoAsync(tenantId, "tipo");
            var ws2 = await GenerarHojaUnidadesAsync(tenantId);
            Assert.DoesNotContain("TIPO", Encabezados(ws2));
            LlenarFila(ws2, 5, "CP Tipos Propios", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "T1-770",
                ["COEFICIENTE"] = "2.00",
            });
            var recarga = await ImportarAsync(tenantId, ws2.Workbook);
            Assert.Empty(recarga.Errores);
            var u2 = await GetUnidadAsync(tenantId, "T1-770");
            Assert.Equal(tipoId, u2.TipoCustomId);
            Assert.Equal(2.00m, u2.CoeficientePropiedad);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Tipo_del_sistema_se_acepta_por_su_etiqueta_y_limpia_el_tipo_propio()
    {
        var tenantId = await SeedTenantAsync("CP Tipos Etiqueta");
        try
        {
            var tipoId = await SeedTipoPropioAsync(tenantId, "Duplex");
            var ws = await GenerarHojaUnidadesAsync(tenantId);
            LlenarFila(ws, 5, "CP Tipos Etiqueta", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "T1-771",
                ["TIPO"] = "Duplex",
                ["COEFICIENTE"] = "1.00",
            });
            Assert.Empty((await ImportarAsync(tenantId, ws.Workbook)).Errores);
            Assert.Equal(tipoId, (await GetUnidadAsync(tenantId, "T1-771")).TipoCustomId);

            // "Cuarto util" es la ETIQUETA de UtilCuarto: la app la muestra asi y la plantilla la
            // ofrece asi, de modo que el importador tiene que aceptarla (antes -> Apartamento mudo).
            var ws2 = await GenerarHojaUnidadesAsync(tenantId);
            LlenarFila(ws2, 5, "CP Tipos Etiqueta", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "T1-771",
                ["TIPO"] = "Cuarto util",
                ["COEFICIENTE"] = "1.00",
            });
            Assert.Empty((await ImportarAsync(tenantId, ws2.Workbook)).Errores);

            var u = await GetUnidadAsync(tenantId, "T1-771");
            Assert.Equal(TipoUnidad.UtilCuarto, u.Tipo);
            Assert.Null(u.TipoCustomId);   // al elegir uno del sistema se limpia el propio
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Tipo_desconocido_se_reporta_como_error_y_no_entra_como_Apartamento()
    {
        var tenantId = await SeedTenantAsync("CP Tipos Desconocido");
        try
        {
            var ws = await GenerarHojaUnidadesAsync(tenantId);
            LlenarFila(ws, 5, "CP Tipos Desconocido", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "T1-772",
                ["TIPO"] = "Penthouse inventado",
                ["COEFICIENTE"] = "1.00",
            });
            var res = await ImportarAsync(tenantId, ws.Workbook);

            Assert.Single(res.Errores);
            Assert.Contains("Penthouse inventado", res.Errores[0].Motivo);
            Assert.Equal(0, res.Unidades);
            await using var ctx = OwnerCtx();
            Assert.False(await ctx.UnidadesPrivadas.IgnoreQueryFilters()
                .AnyAsync(x => x.TenantId == tenantId && x.Numero == "T1-772"),
                "una unidad con TIPO desconocido no debe entrar clasificada como Apartamento");
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Una_lista_larga_o_con_comas_conserva_el_desplegable_en_la_hoja_oculta()
    {
        var tenantId = await SeedTenantAsync("CP Listas Largas");
        try
        {
            // 40 tipos propios de nombre largo: la lista pasa de sobra los 255 caracteres que admite
            // una lista "inline". Antes, al pasarse, la columna se quedaba SIN desplegable y el
            // usuario tenia que adivinar los valores validos.
            var esperados = new List<string>();
            for (var i = 1; i <= 40; i++)
            {
                var nombre = $"Tipo propio numero {i:00} de nombre largo";
                await SeedTipoPropioAsync(tenantId, nombre);
                esperados.Add(nombre);
            }
            // Y uno con COMA, que una lista inline tampoco admite (la coma separa opciones).
            await SeedTipoPropioAsync(tenantId, "Duplex, esquinero");
            esperados.Add("Duplex, esquinero");

            var ws = await GenerarHojaUnidadesAsync(tenantId);
            var opciones = OpcionesDe(ws, "TIPO");
            Assert.True(string.Join(",", opciones).Length > 255,
                "el caso de prueba deberia superar el limite de una lista inline");
            foreach (var e in esperados) Assert.Contains(e, opciones);
            Assert.Contains("Cuarto útil", opciones);   // los del sistema siguen ahi (ahora con tilde)

            // La hoja de listas existe, esta OCULTA y no estorba al usuario.
            var listas = ws.Workbook.Worksheet("PROPIA_LISTAS");
            Assert.NotEqual(XLWorksheetVisibility.Visible, listas.Visibility);
            Assert.Equal(ws.Workbook.Worksheets.Count, listas.Position);

            // Y el valor con coma se importa bien (es un solo tipo, no dos opciones).
            LlenarFila(ws, 5, "CP Listas Largas", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "T1-880",
                ["TIPO"] = "Duplex, esquinero",
                ["COEFICIENTE"] = "1.00",
            });
            Assert.Empty((await ImportarAsync(tenantId, ws.Workbook)).Errores);
            Assert.NotNull((await GetUnidadAsync(tenantId, "T1-880")).TipoCustomId);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Coeficiente_vacio_crea_en_cero_con_aviso_y_al_actualizar_conserva_el_existente()
    {
        var tenantId = await SeedTenantAsync("CP Coef Vacio");
        try
        {
            // 1. Unidad nueva sin COEFICIENTE: entra con 0 % y el resultado trae un aviso (no un error).
            var ws = await GenerarHojaUnidadesAsync(tenantId);
            LlenarFila(ws, 5, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "C-501",
                ["TIPO"] = "Apartamento",
                ["COEFICIENTE"] = "",
            });
            LlenarFila(ws, 6, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "C-502",
                ["TIPO"] = "Apartamento",
                ["COEFICIENTE"] = "1.5",
            });
            var res = await ImportarAsync(tenantId, ws.Workbook);
            var aviso = Assert.Single(res.Errores);
            Assert.Equal(5, aviso.Fila);
            Assert.StartsWith("Aviso:", aviso.Motivo);
            Assert.Contains("C-501", aviso.Motivo);
            Assert.Equal(0m, (await GetUnidadAsync(tenantId, "C-501")).CoeficientePropiedad);
            Assert.Equal(2, res.Unidades);

            // 2. Recarga de C-502 sin COEFICIENTE: se conserva el 1.5 que tenia (antes quedaba en 0).
            var ws2 = await GenerarHojaUnidadesAsync(tenantId);
            LlenarFila(ws2, 5, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "C-502",
                ["COEFICIENTE"] = "",
            });
            var res2 = await ImportarAsync(tenantId, ws2.Workbook);
            Assert.Empty(res2.Errores);
            Assert.Equal(1, res2.UnidadesActualizadas);
            Assert.Equal(1.5m, (await GetUnidadAsync(tenantId, "C-502")).CoeficientePropiedad);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Desvincular_una_anexa_queda_en_la_bitacora_de_la_principal()
    {
        var tenantId = await SeedTenantAsync("CP Bitacora Anexa");
        try
        {
            var (db, tenantCtx) = BuildDb(tenantId);
            var blob = new NoopBlobStorage();
            var dir = new Propia.Infrastructure.Directorio.DirectorioService(db, tenantCtx, blob);
            var mi = new MiCopropiedadService(db, tenantCtx, blob, new StubSeedUsuarioRolService(), dir);
            var ct = CancellationToken.None;
            var apto = await mi.CrearUnidadAsync(new CrearUnidadRequest("B-101", TipoUnidad.Apartamento, 1, 1m, null, null, null, null, null, null), ct);
            var pq = await mi.CrearUnidadAsync(new CrearUnidadRequest("PQ-B1", TipoUnidad.Parqueadero, null, 0.1m, null, null, null, null, null, null), ct);
            var v = await mi.CrearVinculoAsync(apto.Id, new CrearVinculoUnidadRequest(pq.Id, false), ct);

            Assert.True(await mi.EliminarVinculoAsync(v.Id, ct));

            await using var owner = OwnerCtx();
            var notas = await owner.BitacoraMiCopropiedad.IgnoreQueryFilters().AsNoTracking()
                .Where(b => b.TenantId == tenantId && b.EntidadId == apto.Id)
                .Select(b => b.Descripcion).ToListAsync();
            Assert.Contains(notas, n => n.Contains("'PQ-B1' vinculado a unidad 'B-101'"));
            Assert.Contains(notas, n => n.Contains("'PQ-B1' desvinculado de unidad 'B-101'"));
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    // ===================== helpers =====================

    // Formula de la lista desplegable de una columna: un nombre definido ("=LISTA_TIPO_UNIDAD")
    // que apunta a la hoja oculta de listas.
    [Fact]
    public async Task Anexo_sin_principal_o_con_principal_inexistente_no_se_carga_y_el_valido_vincula_con_facturacion()
    {
        var tenantId = await SeedTenantAsync("CP Plantilla Anexos");
        try
        {
            var ws = await GenerarHojaUnidadesAsync(tenantId);
            // La plantilla NO lleva columna COPROPIEDAD: cada archivo carga en la copropiedad activa.
            Assert.DoesNotContain("COPROPIEDAD", Encabezados(ws));
            // El anexo valido va ANTES que su principal a proposito: el importador debe procesar los
            // anexos al final para que la principal del mismo archivo ya exista.
            LlenarFila(ws, 5, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "A-P-1",
                ["TIPO"] = "Parqueadero",
                ["AGRUPACION"] = "3",
                ["PRINCIPAL"] = "A-101",
                ["COEFICIENTE"] = "0.1",
            });
            LlenarFila(ws, 6, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "A-101",
                ["TIPO"] = "Apartamento",
                ["COEFICIENTE"] = "1.5",
            });
            // Anexo SIN principal: no debe subir (antes entraba como individual en silencio).
            LlenarFila(ws, 7, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "G001",
                ["TIPO"] = "Parqueadero",
                ["AGRUPACION"] = "3",
                ["COEFICIENTE"] = "0",
            });
            // Anexo con principal INEXISTENTE: tampoco (antes quedaba creado y suelto).
            LlenarFila(ws, 8, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "D-9",
                ["TIPO"] = "Deposito",
                ["AGRUPACION"] = "3",
                ["PRINCIPAL"] = "NOEXISTE",
                ["COEFICIENTE"] = "0.05",
            });

            var res = await ImportarAsync(tenantId, ws.Workbook);

            Assert.Equal(2, res.Errores.Count);
            Assert.Contains(res.Errores, e => e.Fila == 7 && e.Motivo.Contains("G001") && e.Motivo.Contains("sin PRINCIPAL"));
            Assert.Contains(res.Errores, e => e.Fila == 8 && e.Motivo.Contains("NOEXISTE"));
            Assert.Equal(2, res.Unidades);
            Assert.Equal(1, res.Anexos);

            await using var ctx = OwnerCtx();
            var numeros = await ctx.UnidadesPrivadas.IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.TenantId == tenantId).Select(u => u.Numero).ToListAsync();
            Assert.Equal(new[] { "A-101", "A-P-1" }, numeros.OrderBy(n => n).ToArray());

            var principal = await GetUnidadAsync(tenantId, "A-101");
            var anexo = await GetUnidadAsync(tenantId, "A-P-1");
            var vinculo = await ctx.UnidadVinculos.IgnoreQueryFilters().AsNoTracking()
                .SingleAsync(v => v.TenantId == tenantId);
            Assert.Equal(principal.Id, vinculo.UnidadPrincipalId);
            Assert.Equal(anexo.Id, vinculo.UnidadAsociadaId);
            Assert.True(vinculo.IncluyeEnFacturacion, "el coeficiente propio del anexo debe sumar en la cuota de su principal");
            Assert.Equal(0.1m, anexo.CoeficientePropiedad);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Coeficiente_y_modulos_contributivos_conservan_cinco_decimales()
    {
        var tenantId = await SeedTenantAsync("CP Plantilla Decimales");
        try
        {
            await MarcarVisiblesAsync(tenantId, new[] { "modcontrib1", "modcontrib2" });
            var ws = await GenerarHojaUnidadesAsync(tenantId);
            LlenarFila(ws, 5, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "T1-905",
                ["TIPO"] = "Apartamento",
                ["COEFICIENTE"] = "0.42093",
                ["MODULO CONTRIBUTIVO 1"] = "0.12345",
                ["MODULO CONTRIBUTIVO 2"] = "12.91605",
            });
            var res = await ImportarAsync(tenantId, ws.Workbook);
            Assert.Empty(res.Errores);

            // Se lee de la BD: con numeric(7,4) el quinto decimal se perdia en silencio.
            var u = await GetUnidadAsync(tenantId, "T1-905");
            Assert.Equal(0.42093m, u.CoeficientePropiedad);
            Assert.Equal(0.12345m, u.ModuloContributivo1);
            Assert.Equal(12.91605m, u.ModuloContributivo2);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Plantilla_guardada_como_xls_97_2003_se_importa_igual_que_xlsx()
    {
        // Plantilla REAL (388 unidades, 10 zonas, 10 equipos) guardada desde Excel como "Libro de
        // Excel 97-2003". ClosedXML no lee ese formato: ExcelEntrada lo convierte en memoria.
        var ruta = Path.Combine(AppContext.BaseDirectory, "Recursos", "plantilla-carga.xls");
        Assert.True(File.Exists(ruta), "Falta el recurso de prueba " + ruta);

        // 1. Conversion: mismas hojas, encabezados en la fila 2, datos desde la 4 y hojas ocultas respetadas.
        using (var xls = File.OpenRead(ruta))
        using (var wb = ExcelEntrada.Abrir(xls))
        {
            var ws = wb.Worksheet("UNIDADES PRIVADAS");
            Assert.Equal("UNIDAD PRIVADA", ws.Cell(2, 1).GetString());
            Assert.Equal("102", ws.Cell(4, 1).GetString());
            Assert.Equal(0.42093, ws.Cell(4, 5).GetDouble(), 6);   // COEFICIENTE con 5 decimales (numerico)
            Assert.True(wb.Worksheets.Contains("ZONAS COMUNES"));
            Assert.True(wb.Worksheets.Contains("EQUIPOS"));
            Assert.Equal(XLWorksheetVisibility.Hidden, wb.Worksheet("PROPIA_LISTAS").Visibility);
        }

        // 2. Un archivo que no es Excel se rechaza con mensaje claro (no con el generico).
        var ex = Assert.Throws<ExcelEntradaException>(() => ExcelEntrada.Abrir(new MemoryStream(System.Text.Encoding.ASCII.GetBytes("a;b;c|1;2;3|"))));
        Assert.Contains(".xls", ex.Message);

        // 3. Importacion completa por el mismo camino del API.
        var tenantId = await SeedTenantAsync("CP Plantilla XLS");
        try
        {
            ResultadoCargaUnidades res;
            await using (var xls = File.OpenRead(ruta))
                res = await ImportarStreamAsync(tenantId, xls);

            Assert.Equal(388, res.Unidades);
            Assert.Equal(186, res.Anexos);
            Assert.Equal(10, res.Zonas);
            Assert.Equal(10, res.Equipos);
            var err = Assert.Single(res.Errores);
            Assert.Contains("G001", err.Motivo);   // anexo sin PRINCIPAL: rechazado, como en .xlsx

            var u = await GetUnidadAsync(tenantId, "102");
            Assert.Equal(0.42093m, u.CoeficientePropiedad);
            Assert.Equal(0.44m, u.ModuloContributivo1);
            var anexo = await GetUnidadAsync(tenantId, "D088 G083");
            Assert.Equal(TipoUnidad.ParqueaderoDeposito, anexo.Tipo);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task La_plantilla_emite_las_columnas_en_el_orden_configurado_de_cada_tabla()
    {
        // El usuario reordena columnas en la tabla (Configurar / arrastre) y pega datos "a ojo" en la
        // plantilla: cada hoja debe salir en ESE orden, con la columna identificadora fija de primera.
        var tenantId = await SeedTenantAsync("CP Plantilla Orden");
        try
        {
            // Unidades: coeficiente de primera, un campo propio en medio y tipo despues.
            var medidorId = await SeedCampoPropioUnidadAsync(tenantId, "N de medidor");
            await ConfigurarOrdenAsync(tenantId, "unidad", ("coef", 1), ("cd:" + medidorId, 2), ("tipo", 3), ("num", 9));
            await ConfigurarOrdenAsync(tenantId, "zona", ("estado", 1), ("categoria", 5));
            await ConfigurarOrdenAsync(tenantId, "equipo", ("ubicacion", 1), ("nombre", 7));
            await ConfigurarOrdenAsync(tenantId, "personas", ("email", 1), ("documento", 2));
            await ConfigurarOrdenAsync(tenantId, "vehiculos", ("tipovehiculo", 1), ("placa", 2));
            await ConfigurarOrdenAsync(tenantId, "mascotas", ("raza", 1));

            using var cfg = await GenerarPlantillaAsync(tenantId, PlantillaCargaScope.Config);
            var uni = EncabezadosOrdenados(cfg.Worksheet("UNIDADES PRIVADAS"));
            // UNIDAD PRIVADA fija de primera aunque le pongan orden 9; PRINCIPAL pegada a AGRUPACION.
            Assert.Equal(new[] { "UNIDAD PRIVADA", "COEFICIENTE", "[N DE MEDIDOR]", "TIPO", "AGRUPACION", "PRINCIPAL" }, uni.Take(6).ToArray());
            var zon = EncabezadosOrdenados(cfg.Worksheet("ZONAS COMUNES"));
            Assert.Equal(new[] { "NOMBRE", "ESTADO", "CATEGORIA", "RESERVABLE", "AFORO" }, zon.Take(5).ToArray());
            var equ = EncabezadosOrdenados(cfg.Worksheet("EQUIPOS"));
            Assert.Equal(new[] { "NOMBRE", "UBICACION", "CATEGORIA", "TIPO" }, equ.Take(4).ToArray());

            using var res = await GenerarPlantillaAsync(tenantId, PlantillaCargaScope.Residentes);
            var per = EncabezadosOrdenados(res.Worksheet("PERSONAS"));
            Assert.Equal("UNIDAD PRIVADA", per[0]);
            Assert.Equal("EMAIL", per[1]);
            Assert.Equal("IDENTIFICACION", per[2]);   // la tabla lo llama "documento"
            Assert.True(per.IndexOf("TIPO RESIDENTE") > per.IndexOf("IDENTIFICACION"), "TIPO RESIDENTE sin orden va despues");
            var veh = EncabezadosOrdenados(res.Worksheet("VEHICULOS"));
            Assert.Equal(new[] { "UNIDAD PRIVADA", "TIPO DE VEHICULO", "PLACA" }, veh.Take(3).ToArray());
            var mas = EncabezadosOrdenados(res.Worksheet("MASCOTAS"));
            Assert.Equal(new[] { "UNIDAD PRIVADA", "RAZA", "NOMBRE" }, mas.Take(3).ToArray());

            // El importador lee por ENCABEZADO: la hoja reordenada carga igual (coef en la 2a columna).
            var ws = cfg.Worksheet("UNIDADES PRIVADAS");
            LlenarFila(ws, 5, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "ORD-1",
                ["COEFICIENTE"] = "2.5",
                ["TIPO"] = "Local",
                ["[N de medidor]"] = "M-77",
            });
            var r = await ImportarAsync(tenantId, cfg);
            Assert.Empty(r.Errores);
            var u = await GetUnidadAsync(tenantId, "ORD-1");
            Assert.Equal(2.5m, u.CoeficientePropiedad);
            Assert.Equal(TipoUnidad.Local, u.Tipo);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Campos_propios_se_validan_por_tipo_y_un_valor_malo_no_frena_el_resto_de_la_fila()
    {
        var tenantId = await SeedTenantAsync("CP Tipos de Campo");
        try
        {
            await SeedCampoPropioUnidadAsync(tenantId, "Escritura", TipoCampoTablero.Fecha);
            await SeedCampoPropioUnidadAsync(tenantId, "Mascotas", TipoCampoTablero.Numero);
            await SeedCampoPropioUnidadAsync(tenantId, "Uso", TipoCampoTablero.Seleccion,
                "[{\"K\":\"Vivienda\",\"Oculta\":false},{\"K\":\"Oficina\",\"Oculta\":false}]");
            await SeedCampoPropioUnidadAsync(tenantId, "Deposito", TipoCampoTablero.Booleano);
            await SeedCampoPropioUnidadAsync(tenantId, "Correo", TipoCampoTablero.Email);
            await SeedCampoPropioUnidadAsync(tenantId, "Calculado", TipoCampoTablero.Formula);

            var ws = await GenerarHojaUnidadesAsync(tenantId);
            // La plantilla dice el formato de cada tipo y trae desplegable en Lista y Si/No.
            Assert.Contains("Fecha", ws.Cell(3, ColumnaDe(ws, "[Escritura]")).GetString());
            Assert.Equal(new[] { "Vivienda", "Oficina" }, OpcionesDe(ws, "[Uso]"));
            Assert.Equal(new[] { "Si", "No" }, OpcionesDe(ws, "[Deposito]"));

            // Fila 5: valores malos en Numero, Lista y Si/No; la fecha es una celda de FECHA de Excel.
            LlenarFila(ws, 5, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "TC-101", ["TIPO"] = "Apartamento", ["COEFICIENTE"] = "1",
                ["[Mascotas]"] = "dos", ["[Uso]"] = "Bodega", ["[Deposito]"] = "Tal vez",
                ["[Correo]"] = "facturas@ejemplo.co", ["[Calculado]"] = "999",
            });
            ws.Cell(5, ColumnaDe(ws, "[Escritura]")).Value = new DateTime(2021, 6, 1);
            // Fila 6: todo bien, escrito como lo escribiria una persona.
            LlenarFila(ws, 6, "", new(StringComparer.OrdinalIgnoreCase)
            {
                ["UNIDAD PRIVADA"] = "TC-102", ["TIPO"] = "Apartamento", ["COEFICIENTE"] = "1",
                ["[Escritura]"] = "15/03/2020", ["[Mascotas]"] = "2", ["[Uso]"] = "oficina", ["[Deposito]"] = "S\u00ed",
            });

            var res = await ImportarAsync(tenantId, ws.Workbook);
            Assert.Equal(2, res.Unidades);
            var errores = res.Errores.Where(e => e.Fila == 5).Select(e => e.Motivo).ToList();
            Assert.Equal(3, errores.Count);
            Assert.Contains(errores, m => m.Contains("[Mascotas]") && m.Contains("dos"));
            Assert.Contains(errores, m => m.Contains("[Uso]") && m.Contains("Bodega"));
            Assert.Contains(errores, m => m.Contains("[Deposito]") && m.Contains("Tal vez"));
            Assert.DoesNotContain(res.Errores, e => e.Fila == 6);

            var v1 = await ValoresPropiosAsync(tenantId, "TC-101");
            Assert.Equal("2021-06-01", v1["Escritura"]);              // antes: "1/06/2021 12:00:00 a. m."
            Assert.Equal("facturas@ejemplo.co", v1["Correo"]);         // se guardo aunque la fila traia errores
            Assert.False(v1.ContainsKey("Mascotas"));
            Assert.False(v1.ContainsKey("Uso"));
            Assert.False(v1.ContainsKey("Calculado"));                 // la formula se ignora sin error

            var v2 = await ValoresPropiosAsync(tenantId, "TC-102");
            Assert.Equal("2020-03-15", v2["Escritura"]);
            Assert.Equal("2", v2["Mascotas"]);
            Assert.Equal("Oficina", v2["Uso"]);
            Assert.Equal("Si", v2["Deposito"]);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    [Fact]
    public async Task Hoja_de_zonas_tambien_valida_sus_campos_propios_por_tipo()
    {
        var tenantId = await SeedTenantAsync("CP Tipos Zonas");
        try
        {
            await using (var ctx = OwnerCtx())
            {
                ctx.ZonaCamposDefiniciones.Add(new ZonaCampoDefinicion { TenantId = tenantId, Label = "Aforo extra", Orden = 1, Tipo = TipoCampoTablero.Numero });
                ctx.ZonaCamposDefiniciones.Add(new ZonaCampoDefinicion { TenantId = tenantId, Label = "Apertura", Orden = 2, Tipo = TipoCampoTablero.Fecha });
                await ctx.SaveChangesAsync();
            }
            var wb = await GenerarPlantillaAsync(tenantId, PlantillaCargaScope.Todas);
            var ws = wb.Worksheet("ZONAS COMUNES");
            LlenarFila(ws, 5, "", new(StringComparer.OrdinalIgnoreCase) { ["NOMBRE"] = "Piscina", ["[Aforo extra]"] = "abc" });
            ws.Cell(5, ColumnaDe(ws, "[Apertura]")).Value = new DateTime(2022, 1, 15);

            var res = await ImportarAsync(tenantId, wb);
            var err = Assert.Single(res.Errores);
            Assert.Equal("ZONAS COMUNES", err.Hoja);
            Assert.Contains("[Aforo extra]", err.Motivo);

            await using var c2 = OwnerCtx();
            var vals = await c2.ZonaCamposValores.IgnoreQueryFilters().Where(v => v.TenantId == tenantId)
                .Select(v => new { v.Definicion!.Label, v.Valor }).ToListAsync();
            var ap = Assert.Single(vals);
            Assert.Equal("Apertura", ap.Label);
            Assert.Equal("2022-01-15", ap.Valor);
        }
        finally { await CleanupTenantAsync(tenantId); }
    }

    private async Task<Dictionary<string, string?>> ValoresPropiosAsync(Guid tenantId, string numero)
    {
        await using var ctx = OwnerCtx();
        var uid = await ctx.UnidadesPrivadas.IgnoreQueryFilters()
            .Where(u => u.TenantId == tenantId && u.Numero == numero).Select(u => u.Id).SingleAsync();
        return await ctx.UnidadCamposValores.IgnoreQueryFilters()
            .Where(v => v.TenantId == tenantId && v.UnidadId == uid)
            .Select(v => new { v.Definicion!.Label, v.Valor })
            .ToDictionaryAsync(v => v.Label, v => v.Valor);
    }

    private static string ListaDeValidacion(IXLWorksheet ws, string encabezado)
    {
        var col = ColumnaDe(ws, encabezado);
        foreach (var dv in ws.DataValidations)
            foreach (var r in dv.Ranges)
                if (r.RangeAddress.FirstAddress.ColumnNumber == col)
                    return dv.Value ?? "";
        return "";
    }

    /// <summary>Valores que ofrece el desplegable de una columna, resolviendo el nombre definido.</summary>
    private static List<string> OpcionesDe(IXLWorksheet ws, string encabezado)
    {
        var formula = ListaDeValidacion(ws, encabezado);
        if (string.IsNullOrWhiteSpace(formula)) return new List<string>();
        var nombre = formula.TrimStart('=').Trim();
        var rango = ws.Workbook.DefinedNames.FirstOrDefault(n =>
            string.Equals(n.Name, nombre, StringComparison.OrdinalIgnoreCase));
        Assert.True(rango is not null, $"La validacion de '{encabezado}' apunta a '{nombre}', que no existe.");
        return rango!.Ranges.Cells()
            .Select(c => c.GetString().Trim())
            .Where(v => v.Length > 0)
            .ToList();
    }

    // Oculta un campo en la config de la copropiedad (lo que hace el panel de Configurar).
    private async Task OcultarCampoAsync(Guid tenantId, string clave)
    {
        await using var ctx = OwnerCtx();
        var fila = await ctx.UnidadCamposConfig.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Entidad == "unidad" && c.CampoClave == clave);
        if (fila is null)
        {
            ctx.UnidadCamposConfig.Add(new UnidadCampoConfig
            {
                TenantId = tenantId,
                Entidad = "unidad",
                CampoClave = clave,
                Oculto = true
            });
        }
        else { fila.Oculto = true; }
        await ctx.SaveChangesAsync();
    }

    private async Task<Guid> SeedTipoPropioAsync(Guid tenantId, string nombre)
    {
        await using var ctx = OwnerCtx();
        var t = new TipoUnidadCustom { TenantId = tenantId, Nombre = nombre, Activo = true };
        ctx.TiposUnidadCustom.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    private async Task<XLWorkbook> GenerarPlantillaAsync(Guid tenantId, PlantillaCargaScope scope)
    {
        var (db, tenantCtx) = BuildDb(tenantId);
        var svc = new UnidadesPlantillaService(db, tenantCtx, new HttpContextAccessor());
        var (bytes, _) = await svc.GenerarPlantillaCargaAsync(scope, CancellationToken.None);
        return new XLWorkbook(new MemoryStream(bytes));
    }

    // Encabezados de la fila 2 en su orden, normalizados (MAYUS sin acentos).
    private static List<string> EncabezadosOrdenados(IXLWorksheet ws)
        => ws.Row(2).CellsUsed().OrderBy(c => c.Address.ColumnNumber).Select(c => NormH(c.GetString())).ToList();

    // Guarda el orden de columnas como lo hace la tabla del modulo (unidad_campos_config, por entidad).
    private async Task ConfigurarOrdenAsync(Guid tenantId, string entidad, params (string Clave, int Orden)[] cols)
    {
        await using var ctx = OwnerCtx();
        foreach (var (clave, orden) in cols)
            ctx.UnidadCamposConfig.Add(new UnidadCampoConfig { TenantId = tenantId, Entidad = entidad, CampoClave = clave, Oculto = false, Orden = orden });
        await ctx.SaveChangesAsync();
    }

    private async Task<Guid> SeedCampoPropioUnidadAsync(Guid tenantId, string label,
        TipoCampoTablero tipo = TipoCampoTablero.Texto, string? opciones = null)
    {
        await using var ctx = OwnerCtx();
        var d = new UnidadCampoDefinicion { TenantId = tenantId, Label = label, Orden = 1, Tipo = tipo, Opciones = opciones };
        ctx.UnidadCamposDefiniciones.Add(d);
        await ctx.SaveChangesAsync();
        return d.Id;
    }

    private async Task<IXLWorksheet> GenerarHojaUnidadesAsync(Guid tenantId)
    {
        var (db, tenantCtx) = BuildDb(tenantId);
        var svc = new UnidadesPlantillaService(db, tenantCtx, new HttpContextAccessor());
        var (bytes, _) = await svc.GenerarPlantillaCargaAsync(Propia.Application.MiCopropiedad.PlantillaCargaScope.Todas, CancellationToken.None);
        // El workbook se queda abierto a proposito: el test escribe sobre el y lo vuelve a guardar.
        var wb = new XLWorkbook(new MemoryStream(bytes));
        return wb.Worksheet("UNIDADES PRIVADAS");
    }

    private async Task<ResultadoCargaUnidades> ImportarAsync(Guid tenantId, XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return await ImportarStreamAsync(tenantId, ms);
    }

    // Importa el contenido tal cual lo subiria el usuario (.xlsx o .xls): es el mismo camino del API.
    private async Task<ResultadoCargaUnidades> ImportarStreamAsync(Guid tenantId, Stream ms)
    {
        var (db, tenantCtx) = BuildDb(tenantId);
        var http = new HttpContextAccessor();
        var blob = new NoopBlobStorage();
        var dir = new Propia.Infrastructure.Directorio.DirectorioService(db, tenantCtx, blob);
        var mi = new MiCopropiedadService(db, tenantCtx, blob, new StubSeedUsuarioRolService(), dir);
        var porteria = new Propia.Infrastructure.Porteria.PorteriaService(db, tenantCtx, http, new FakeNotificacionDispatcher(), new Propia.Infrastructure.Tareas.TareasService(db, tenantCtx, http, new FakeNotificacionDispatcher()), new Propia.Infrastructure.Mantenimiento.MantenimientoService(db, tenantCtx, http, new FakeNotificacionDispatcher(), new Propia.Infrastructure.Tareas.TareasService(db, tenantCtx, http, new FakeNotificacionDispatcher())));
        var svc = new UnidadesCargaImportService(db, tenantCtx, http, mi, porteria, dir);
        return await svc.ImportarAsync(ms, CancellationToken.None);
    }

    private static HashSet<string> Encabezados(IXLWorksheet ws)
    {
        var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in ws.Row(2).CellsUsed()) res.Add(NormH(c.GetString()));
        return res;
    }

    private static int ColumnaDe(IXLWorksheet ws, string encabezado)
    {
        foreach (var c in ws.Row(2).CellsUsed())
            if (NormH(c.GetString()) == NormH(encabezado))
                return c.Address.ColumnNumber;
        throw new Xunit.Sdk.XunitException($"La plantilla no tiene la columna '{encabezado}'.");
    }

    // La plantilla ya no lleva columna COPROPIEDAD (cada archivo carga en la copropiedad activa): el
    // parametro 'copropiedad' se conserva por compatibilidad con las llamadas, pero ya no se escribe.
    private static void LlenarFila(IXLWorksheet ws, int fila, string copropiedad, Dictionary<string, string> valores)
    {
        _ = copropiedad;
        // Los encabezados de la plantilla pueden llevar tilde; las claves de 'valores' se dan en ASCII.
        // Se empareja por nombre normalizado (MAYUS sin acentos), igual que el importador real.
        var porNorm = valores.ToDictionary(kv => NormH(kv.Key), kv => kv.Value);
        foreach (var c in ws.Row(2).CellsUsed())
        {
            var h = c.GetString().Trim();
            if (valores.TryGetValue(h, out var v) || porNorm.TryGetValue(NormH(h), out v))
                ws.Cell(fila, c.Address.ColumnNumber).Value = v;
        }
    }

    private static string NormH(string s)
    {
        var t = (s ?? "").Trim().ToUpperInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(t.Length);
        foreach (var ch in t)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        return sb.ToString();
    }

    // Deja los campos indicados VISIBLES en unidad_campos_config, como haria el panel de Configurar.
    private async Task MarcarVisiblesAsync(Guid tenantId, IEnumerable<string> claves)
    {
        await using var ctx = OwnerCtx();
        foreach (var clave in claves)
        {
            ctx.UnidadCamposConfig.Add(new UnidadCampoConfig
            {
                TenantId = tenantId,
                Entidad = "unidad",
                CampoClave = clave,
                Oculto = false
            });
        }
        await ctx.SaveChangesAsync();
    }

    private async Task<UnidadPrivada> GetUnidadAsync(Guid tenantId, string numero)
    {
        await using var ctx = OwnerCtx();
        return await ctx.UnidadesPrivadas.IgnoreQueryFilters().AsNoTracking()
            .FirstAsync(u => u.TenantId == tenantId && u.Numero == numero);
    }

    private (PropiaDbContext db, TenantContext ctx) BuildDb(Guid tenantId)
    {
        var tenantCtx = new TenantContext();
        tenantCtx.SetTenant(tenantId);
        var options = new DbContextOptionsBuilder<PropiaDbContext>()
            .UseNpgsql(_fx.AppConnectionString)
            .AddInterceptors(new TenantConnectionInterceptor(tenantCtx))
            .Options;
        return (new PropiaDbContext(options, tenantCtx), tenantCtx);
    }

    private PropiaDbContext OwnerCtx()
        => new(new DbContextOptionsBuilder<PropiaDbContext>().UseNpgsql(_fx.OwnerConnectionString).Options,
               new TenantContext());

    private async Task<Guid> SeedTenantAsync(string nombre)
    {
        await using var ctx = OwnerCtx();
        var t = new Tenant
        {
            Nombre = nombre,
            Estado = EstadoCopropiedad.Activa,
            EstadoCustodia = EstadoCustodia.SinAdmin
        };
        ctx.Tenants.Add(t);
        await ctx.SaveChangesAsync();
        return t.Id;
    }

    private async Task CleanupTenantAsync(Guid tenantId)
    {
        await using var ctx = OwnerCtx();
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM unidad_campos_config WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM unidad_coeficientes WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tipos_coeficiente WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM zona_franjas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM zona_config_reserva WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM zona_bloqueos WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM zonas_comunes WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM equipos_activos WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM unidad_vinculos WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM unidad_campos_valores WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM unidades_privadas WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM unidad_campos_definiciones WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tipos_unidad_custom WHERE tenant_id = {tenantId}");
        await ctx.Database.ExecuteSqlAsync($"DELETE FROM tenants WHERE id = {tenantId}");
    }

    private sealed class NoopBlobStorage : IBlobStorage
    {
        public Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken ct)
            => Task.FromResult($"/mem/{key}");
        public Task DeleteAsync(string key, CancellationToken ct) => Task.CompletedTask;
        public string GetPublicUrl(string key) => $"/mem/{key}";
        public string? ResolveUrl(string? storedValueOrKey) => storedValueOrKey;
        public Task<byte[]?> DownloadAsync(string key, CancellationToken ct) => Task.FromResult<byte[]?>(null);
    }
}
