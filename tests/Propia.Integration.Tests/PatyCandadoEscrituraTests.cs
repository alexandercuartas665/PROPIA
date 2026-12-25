using System.Reflection;
using ModelContextProtocol.Server;
using Propia.Api.Mcp;
using Propia.Application.InfraestructuraIa;
using Xunit;

namespace Propia.Integration.Tests;

/// <summary>
/// Candado de Paty: ninguna tool MCP que escribe se ejecuta sin que el usuario pulse el boton de la propuesta.
/// Recorre por reflexion TODAS las tools del servidor, asi una tool nueva sin cubrir rompe la prueba. Sin BD.
/// </summary>
public class PatyCandadoEscrituraTests
{
    private static readonly (string Nombre, ParameterInfo? DryRun)[] Tools = typeof(TareasAgenteTools).Assembly.GetTypes()
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
        .Select(m => (Metodo: m, Attr: m.GetCustomAttribute<McpServerToolAttribute>()))
        .Where(x => x.Attr is not null)
        .Select(x => (x.Attr!.Name!, x.Metodo.GetParameters().FirstOrDefault(p => p.Name == "dryRun")))
        .ToArray();

    [Fact]
    public void Toda_tool_con_dryRun_se_reconoce_como_escritura_y_viceversa()
    {
        Assert.True(Tools.Length > 40);
        Assert.Empty(Tools.Where(t => t.DryRun is not null && !AsistentePaty.EsEscritura(t.Nombre)).Select(t => t.Nombre));
        // Una tool que escribe y no tiene dryRun no se podria frenar: tiene que declararlo, y en true por defecto.
        Assert.Empty(Tools.Where(t => AsistentePaty.EsEscritura(t.Nombre) && !Equals(t.DryRun?.DefaultValue, true)).Select(t => t.Nombre));
    }

    [Fact]
    public void Toda_tool_que_escribe_o_consulta_servicios_valida_el_permiso_de_quien_pregunta()
    {
        // crear_pqr no: radica a nombre del telefono real de la conversacion, no del rol.
        var sinPermiso = typeof(TareasAgenteTools).Assembly.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is { } a && (AsistentePaty.EsEscritura(a.Name) || a.Name!.StartsWith("servicios", StringComparison.Ordinal)) && a.Name != "crear_pqr"
                && !m.GetParameters().Any(p => p.ParameterType == typeof(Propia.Application.UsuariosAccesos.IRolesService)))
            .Select(m => m.Name);
        Assert.Empty(sinPermiso);
    }

    [Theory]
    [InlineData("""{"dryRun":true,"exito":false,"mensaje":"No encontre el tablero"}""", true)]
    [InlineData("""{"dryRun":true,"exito":true,"mensaje":"ok"}""", false)]
    [InlineData("[]", false)]
    [InlineData("{roto", false)]
    [InlineData("", false)]
    public void Reconoce_el_resultado_fallido_de_una_tool(string resultado, bool fallo) => Assert.Equal(fallo, AsistentePaty.ResultadoFallido(resultado));

    [Theory]
    [InlineData("Para crearla, pulsa el bot\u00f3n \"Crear\" que aparece debajo de la propuesta.", true)]
    [InlineData("Si est\u00e1s de acuerdo, pulsa \u00abConfirmar\u00bb.", true)]
    [InlineData("Hay 3 tareas; la \u00faltima es \"Crear acta\".", false)]
    [InlineData("Si quiere, pulse el bot\u00f3n Crear y dejo una tarea.", true)]
    [InlineData("Dime la fecha y te dejo la propuesta lista para que pulses \"Crear\".", false)]
    public void Reconoce_la_invitacion_al_boton(string texto, bool invita) => Assert.Equal(invita, AsistentePaty.InvitaAlBoton(texto));

    [Fact]
    public void Sin_propuesta_se_quita_la_invitacion_al_boton_y_se_conserva_lo_demas()
    {
        var t = AsistentePaty.SinInvitacionAlBoton("No tengo herramienta para registrar siniestros.\n\nSi quiere, pulse el bot\u00f3n Crear y dejo una tarea urgente.");
        Assert.StartsWith("No tengo herramienta para registrar siniestros.\n\nSi quiere, dejo una tarea urgente.", t);
        t = AsistentePaty.SinInvitacionAlBoton("T\u00edtulo: Aseo.\nPara crearla, pulsa el bot\u00f3n \"Crear\" que aparece debajo.");
        Assert.StartsWith("T\u00edtulo: Aseo.", t);
        Assert.DoesNotContain("pulsa", t);
        Assert.Equal("Hola.", AsistentePaty.SinInvitacionAlBoton("Hola."));
    }

    [Theory]
    [InlineData("micopropiedad_actualizar_finanzas")]
    [InlineData("micopropiedad_cambiar_estado_zona")]
    [InlineData("micopropiedad_set_coeficiente_unidad")]
    [InlineData("serviciospublicos_registrar_consumo")]
    [InlineData("crear_tarea")]
    public void Sin_el_boton_toda_escritura_va_en_dry_run(string tool)
    {
        var pedido = new Dictionary<string, object?> { ["valor"] = 1, ["dryRun"] = false, ["DryRun"] = false };
        using (AsistentePaty.FijarSoloPropuestas())
        {
            var args = AsistentePaty.ForzarPropuesta(tool, pedido, tieneDryRun: false);
            Assert.Equal(true, args["dryRun"]);
            Assert.Equal(2, args.Count);
            // Una tool con un nombre que no delata la escritura tambien queda frenada por su esquema.
            Assert.Equal(true, AsistentePaty.ForzarPropuesta("algo_nuevo", pedido, tieneDryRun: true)["dryRun"]);
            Assert.Same(pedido, AsistentePaty.ForzarPropuesta("listar_tareas", pedido, tieneDryRun: false));
        }
        // Con el boton pulsado se respeta lo que pide el modelo.
        Assert.Same(pedido, AsistentePaty.ForzarPropuesta(tool, pedido, tieneDryRun: true));
    }

    [Fact]
    public void Toda_tool_tiene_su_descripcion_en_espanol()
        => Assert.Empty(Tools.Where(t => !PatyHerramientas.TieneTexto(t.Nombre)).Select(t => t.Nombre));

    [Fact]
    public void Las_herramientas_propias_de_Paty_existen_en_el_servidor()
    {
        Assert.Empty(PatyHerramientas.Propias.Except(Tools.Select(t => t.Nombre)));
        Assert.All(PatyHerramientas.Propias, t => Assert.True(McpConnectionCatalog.ToolBelongsTo(McpConnectionCatalog.Find(McpConnectionCatalog.Copropiedades)!, t)));
        // Las que escriben validan el permiso de quien pregunta (Toda_tool_que_escribe...).
        Assert.Equal(new[] { "crear_tarea", "tarea_actualizar", "tarea_cambiar_estado", "pqrsd_radicar", "pqrsd_asignar", "pqrsd_cambiar_estado", "pqrsd_guardar_borrador",
            "mantenimiento_crear", "poliza_crear", "siniestro_crear", "comunicado_crear", "archivo_crear_tareas", "archivo_crear_unidades", "archivo_crear_terceros", "archivo_crear_pqrsd", "archivo_crear_mantenimientos" }, PatyHerramientas.Propias.Where(AsistentePaty.EsEscritura).ToArray());
        Assert.Empty(PatyHerramientas.Propias.Intersect(PatyHerramientas.SoloWhatsapp));
    }

    [Fact]
    public void En_modo_Preguntar_no_se_expone_ninguna_tool_que_escribe()
    {
        using (AsistentePaty.FijarFiltro(soloLectura: true, apagadas: new[] { "LISTAR_TAREAS" }))
        {
            Assert.Empty(Tools.Where(t => t.DryRun is not null && AsistentePaty.ToolExpuesta(t.Nombre, false)).Select(t => t.Nombre));
            Assert.Equal(new[] { "listar_tareas" }, Tools.Where(t => t.DryRun is null && !AsistentePaty.ToolExpuesta(t.Nombre, false)).Select(t => t.Nombre).ToArray());
        }
        Assert.All(Tools, t => Assert.True(AsistentePaty.ToolExpuesta(t.Nombre, t.DryRun is not null)));
    }

    [Fact]
    public void El_boton_dice_Crear_solo_si_la_propuesta_solo_crea()
    {
        Assert.Equal("Crear", AsistentePaty.BotonConfirmar(new[] { "listar_tareas", "crear_tarea (propuesta)" }));
        Assert.Equal("Confirmar", AsistentePaty.BotonConfirmar(new[] { "micopropiedad_cambiar_estado_zona (propuesta)" }));
        Assert.Equal("Confirmar", AsistentePaty.BotonConfirmar(new[] { "crear_tarea (propuesta)", "servicios_agregar_alerta (propuesta)" }));
        // El texto nombra el boton que se ve.
        Assert.Equal("Crear acta: pulsa el bot\u00f3n \"Confirmar\" de abajo.", AsistentePaty.ConBoton("Crear acta: pulsa el bot\u00f3n \"Crear\" de abajo.", "Confirmar"));
        Assert.Equal("Pulsa Crear.", AsistentePaty.ConBoton("Pulsa Crear.", "Crear"));
    }
}
