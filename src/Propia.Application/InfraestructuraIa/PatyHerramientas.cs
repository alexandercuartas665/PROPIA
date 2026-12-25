namespace Propia.Application.InfraestructuraIa;

/// <summary>Descripcion para el usuario de las tools MCP que usa Paty (pasos de cada respuesta).</summary>
public static class PatyHerramientas
{
    private static readonly Dictionary<string, string> Textos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["listar_tareas"] = "Tareas por estado, responsable y vencimiento",
        ["estado_tarea"] = "Avance y responsable de una tarea",
        ["crear_tarea"] = "Crea tareas en un tablero",
        ["tarea_actualizar"] = "Cambia los datos de una tarea",
        ["tarea_cambiar_estado"] = "Mueve, cierra o reabre una tarea",
        ["mantenimiento_crear"] = "Programa un mantenimiento",
        ["poliza_crear"] = "Crea una p\u00f3liza en Seguros",
        ["siniestro_crear"] = "Registra un siniestro",
        ["comunicado_crear"] = "Crea un comunicado y lo programa",
        ["archivo_consultar"] = "Consulta y calcula sobre un archivo adjunto",
        ["archivo_crear_tareas"] = "Crea tareas desde un archivo adjunto",
        ["archivo_crear_unidades"] = "Crea unidades desde un archivo adjunto",
        ["archivo_crear_terceros"] = "Crea terceros desde un archivo adjunto",
        ["archivo_crear_pqrsd"] = "Radica PQRSD desde un archivo adjunto",
        ["archivo_crear_mantenimientos"] = "Programa mantenimientos desde un archivo adjunto",
        ["pqrsd_por_vencer"] = "PQRSD abiertas y sus plazos",
        ["estado_pqr"] = "Estado de una PQRSD",
        ["crear_pqr"] = "Radica una PQRSD por WhatsApp",
        ["pqrsd_radicar"] = "Radica una PQRSD a nombre de un residente",
        ["pqrsd_asignar"] = "Asigna el responsable de una PQRSD",
        ["pqrsd_cambiar_estado"] = "Cambia el estado de una PQRSD",
        ["pqrsd_guardar_borrador"] = "Deja en borrador la respuesta de una PQRSD",
        ["mantenimientos_proximos"] = "Mantenimientos programados",
        ["polizas_por_vencer"] = "P\u00f3lizas y su vigencia",
        ["recaudo_por_mes"] = "Recaudo confirmado de los \u00faltimos meses",
        ["pqrsd_por_estado"] = "Cu\u00e1ntas PQRSD hay en cada estado",
        ["tareas_por_responsable"] = "Tareas abiertas de cada responsable",
        ["mora_por_rango"] = "Saldo en mora por rango de d\u00edas",
        ["vencimientos_por_plazo"] = "Contratos y p\u00f3lizas por vencer a 30, 60 y 90 d\u00edas",
        ["cartera_en_mora"] = "Unidades en mora, saldos y d\u00edas",
        ["reservas_proximas"] = "Reservas de zonas comunes",
        ["proxima_asamblea"] = "Pr\u00f3xima asamblea citada",
        ["verificar_residencia"] = "Verifica si una persona reside en la copropiedad",
        ["micopropiedad_resumen"] = "Resumen de la copropiedad",
        ["micopropiedad_identidad"] = "Datos de identidad de la copropiedad",
        ["micopropiedad_finanzas"] = "Par\u00e1metros financieros",
        ["micopropiedad_bitacora"] = "\u00daltimos cambios registrados",
        ["micopropiedad_contratos_por_vencer"] = "Contratos pr\u00f3ximos a vencer",
        ["micopropiedad_revisor_fiscal"] = "Revisor fiscal",
        ["micopropiedad_set_coeficiente_unidad"] = "Cambia el coeficiente de una unidad",
        ["serviciospublicos_registrar_consumo"] = "Registra el consumo de un servicio p\u00fablico",
        ["micopropiedad_listar_contratos"] = "Contratos y su vigencia",
        ["micopropiedad_actualizar_contrato"] = "Cambia los datos de un contrato",
        ["micopropiedad_crear_contrato"] = "Crea un contrato",
        ["micopropiedad_actualizar_finanzas"] = "Cambia moneda, d\u00eda de corte y tasa de mora",
        ["micopropiedad_actualizar_identidad"] = "Cambia los datos de identidad de la copropiedad",
        ["micopropiedad_listar_unidades"] = "Unidades privadas",
        ["micopropiedad_obtener_unidad"] = "Detalle de una unidad",
        ["micopropiedad_crear_unidad"] = "Crea una unidad",
        ["micopropiedad_listar_vinculos_unidad"] = "Parqueaderos y dep\u00f3sitos asociados a una unidad",
        ["micopropiedad_listar_coeficientes_unidad"] = "Coeficientes de una unidad",
        ["micopropiedad_listar_tipos_coeficiente"] = "Tipos de coeficiente",
        ["micopropiedad_listar_tipos_unidad"] = "Tipos de unidad",
        ["micopropiedad_listar_monedas"] = "Monedas disponibles",
        ["micopropiedad_listar_zonas"] = "Zonas comunes y su estado",
        ["micopropiedad_crear_zona"] = "Crea una zona com\u00fan",
        ["micopropiedad_cambiar_estado_zona"] = "Cambia el estado de una zona com\u00fan",
        ["micopropiedad_listar_equipos"] = "Equipos y activos",
        ["micopropiedad_crear_equipo"] = "Crea un equipo o activo",
        ["micopropiedad_cambiar_estado_equipo"] = "Cambia el estado de un equipo",
        ["micopropiedad_listar_comites"] = "Comit\u00e9s de la copropiedad",
        ["micopropiedad_listar_miembros_comite"] = "Integrantes de un comit\u00e9",
        ["micopropiedad_listar_consejo"] = "Consejo de administraci\u00f3n",
        ["micopropiedad_listar_equipo_trabajo"] = "Equipo de trabajo",
        ["plataforma_estado_cuenta"] = "Estado de la cuenta en PROPIA",
        ["plataforma_verificar_nombre"] = "Verifica si un nombre est\u00e1 disponible",
        ["servicios_listar"] = "Servicios contratados",
        ["servicios_obtener"] = "Detalle de un servicio contratado",
        ["servicios_crear"] = "Crea un servicio contratado",
        ["servicios_agregar_alerta"] = "Agrega una alerta a un servicio",
        ["serviciospublicos_listar_cuentas"] = "Cuentas de servicios p\u00fablicos",
        ["serviciospublicos_obtener_cuenta"] = "Detalle de una cuenta de servicio p\u00fablico",
        ["serviciospublicos_crear_cuenta"] = "Crea una cuenta de servicio p\u00fablico",
        ["serviciospublicos_resumen"] = "Resumen de servicios p\u00fablicos",
        ["serviciospublicos_agregar_reclamacion"] = "Radica una reclamaci\u00f3n de servicio p\u00fablico",
    };

    /// <summary>Tools que Paty tiene SIEMPRE, sin importar que agente la respalde (los agentes viejos solo traen las de
    /// Mi Copropiedad y "Actualizar copropiedades" no los alcanza). Se suman a las del agente solo cuando conversa Paty: en
    /// WhatsApp el agente sigue con las suyas. PQRSD: el equipo radica con pqrsd_radicar, no con crear_pqr.</summary>
    public static readonly IReadOnlyList<string> Propias = new[]
    {
        "crear_tarea", "tarea_actualizar", "tarea_cambiar_estado", "listar_tareas", "estado_tarea", "tareas_por_responsable",
        "pqrsd_por_vencer", "pqrsd_por_estado", "estado_pqr",
        "pqrsd_radicar", "pqrsd_asignar", "pqrsd_cambiar_estado", "pqrsd_guardar_borrador",
        "mantenimiento_crear", "poliza_crear", "siniestro_crear", "comunicado_crear",
        "mantenimientos_proximos", "polizas_por_vencer", "vencimientos_por_plazo", "reservas_proximas", "proxima_asamblea",
        "cartera_en_mora", "mora_por_rango", "recaudo_por_mes",
        "micopropiedad_resumen", "micopropiedad_contratos_por_vencer",
        "archivo_consultar", "archivo_crear_tareas", "archivo_crear_unidades", "archivo_crear_terceros", "archivo_crear_pqrsd", "archivo_crear_mantenimientos",
    };

    /// <summary>Tools de los archivos adjuntos: solo se entregan cuando la conversacion tiene uno con filas.</summary>
    public static readonly IReadOnlyList<string> DeArchivo = new[] { "archivo_consultar", "archivo_crear_tareas", "archivo_crear_unidades", "archivo_crear_terceros", "archivo_crear_pqrsd", "archivo_crear_mantenimientos" };

    /// <summary>Tools que solo sirven con el telefono real de una conversacion de WhatsApp. Dentro de la app no hay telefono:
    /// a Paty no se le entregan aunque el agente las tenga (le hacian pedirle al administrador que escribiera por WhatsApp).</summary>
    public static readonly IReadOnlySet<string> SoloWhatsapp = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "crear_pqr", "verificar_residencia" };

    public static bool TieneTexto(string tool) => Textos.ContainsKey(tool);

    /// <summary>Texto propio o, para el resto, el nombre legible ("micopropiedad_listar_zonas" -> "Listar zonas").</summary>
    public static string Descripcion(string tool)
    {
        if (tool.EndsWith(AsistentePaty.SufijoPropuesta, StringComparison.Ordinal)) tool = tool[..^AsistentePaty.SufijoPropuesta.Length];
        if (Textos.TryGetValue(tool, out var t)) return t;
        var n = tool;
        foreach (var pre in new[] { "micopropiedad_", "serviciospublicos_", "servicios_", "plataforma_" })
            if (n.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) { n = n[pre.Length..]; break; }
        n = n.Replace('_', ' ').Trim();
        return n.Length == 0 ? tool : char.ToUpperInvariant(n[0]) + n[1..];
    }
}
