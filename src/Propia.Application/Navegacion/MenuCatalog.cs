namespace Propia.Application.Navegacion;

/// <summary>
/// Menu BASE del Web cliente (fuente de verdad en codigo). Espeja el NavMenu.razor original: 8 secciones
/// del rail de iconos + sus items. El orden/nombre/ubicacion se puede sobrescribir por la capa global de
/// overrides (ver MenuOverride + IMenuConfigService); esta clase solo define el arbol por defecto y la
/// funcion pura Resolve(base + overrides) que consumen tanto el render (NavMenu) como el editor.
///
/// Al agregar un modulo nuevo: agrega aqui su MenuItemDef con un Key estable; aparecera automaticamente
/// en el menu (y sera reordenable/renombrable desde el editor). El Key NUNCA debe cambiar (es la llave
/// de los overrides guardados).
/// </summary>
public static class MenuCatalog
{
    public static readonly IReadOnlyList<MenuSectionDef> Sections = new[]
    {
        new MenuSectionDef("tabInicio", "Inicio", "fi-rr-house-blank",
            "Tablero de arranque con los indicadores de la copropiedad y los accesos r\u00e1pidos del d\u00eda.", 1),
        new MenuSectionDef("tabMiPH", "Mi copropiedad", "fi-rr-building",
            "La ficha viva de la PH: identidad, distribuci\u00f3n de unidades, directorio y usuarios con sus roles.", 2),
        new MenuSectionDef("tabFinanzas", "Finanzas", "fi-rr-usd-circle",
            "Presupuesto y cuotas, cartera y estado de cuenta, servicios y contratos, y numeraci\u00f3n de documentos.", 3),
        new MenuSectionDef("tabGobierno", "Gobierno y convivencia", "fi-rr-podium-star",
            "Asambleas y \u00f3rganos de la copropiedad: consejo, comit\u00e9s, convocatorias y decisiones.", 4),
        new MenuSectionDef("tabOperacion", "Operaci\u00f3n", "fi-rr-list-check",
            "El d\u00eda a d\u00eda: tareas y proyectos, mantenimiento de activos, porter\u00eda y accesos, y reservas de zonas comunes.", 5),
        new MenuSectionDef("tabComunicacion", "Comunicaci\u00f3n y documentos", "fi-rr-megaphone",
            "Comunicados, documentos, reportes e indicadores, y el stack de WhatsApp con los agentes de IA.", 6),
        new MenuSectionDef("tabOrg", "Organizaci\u00f3n (Capa 1)", "fi-rr-network",
            "Vista de todas tus copropiedades: panel consolidado, calendario multi-PH, equipo de trabajo y reportes cruzados.", 7, SeparatorBefore: true),
        new MenuSectionDef("tabCuenta", "Mi cuenta", "fi-rr-user",
            "Tu perfil, la sesi\u00f3n activa y las preferencias personales de la plataforma.", 8),
    };

    public static readonly IReadOnlyList<MenuItemDef> Items = new[]
    {
        // Inicio
        new MenuItemDef("mi-dashboard", "tabInicio", "Dashboard", "/dashboard-ph", "fi-rr-dashboard", 1),
        // Paty Studio (2026-12-21): pagina dedicada a la asistente de IA. Sin permiso propio (la usa todo el equipo; las tools
        // corren con los permisos de cada quien). Si la copropiedad no tiene agente activo, PatyAsistente oculta la entrada.
        new MenuItemDef("ini-paty", "tabInicio", "Paty", "/paty", "fi-rr-sparkles", 2),
        // Modulo Canales (2026-12-05): salas de conversacion por tema, caso o consulta. La migracion AddCanales lo
        // ubica junto a Dashboard si el Super Admin movio Dashboard de seccion.
        new MenuItemDef("ini-canales", "tabInicio", "Canales", "/canales", "fi-rr-comments", 3),
        // Calendario global de la copropiedad (2026-12-19): agenda de todos los modulos + eventos propios. Sin
        // permiso propio (junta lecturas de modulos cuyos GET estan abiertos al tenant): lo ve todo el equipo.
        new MenuItemDef("ini-calendario", "tabInicio", "Calendario", "/calendario", "fi-rr-calendar", 4),

        // Mi copropiedad
        // Hub que reune en pestañas todos los modulos de configuracion de la PH. Los accesos sueltos
        // de abajo (Unidades, Residentes, ...) siguen existiendo: conviven con el hub.
        new MenuItemDef("mi-config-hub", "tabMiPH", "Configuraci\u00f3n Copropiedad", "/configuracion-copropiedad", "fi-rr-settings", 1),
        // Catalogo central de plantillas de documentos. Donde exista la seccion "Configuracion" del Super Admin,
        // la migracion AddPlantillasDocumento lo ubica ahi, despues de "Copropiedad" (override en menu_overrides).
        new MenuItemDef("cfg-plantillas", "tabMiPH", "Plantillas de documentos", "/configuracion/plantillas", "fi-rr-document", 1),
        // Modulo Buzones de correo (2026-11-22): las cuentas de correo de la copropiedad. Gestion de correos (lectura) y
        // PQRSD (respuestas) eligen en sus opciones cuales usan. La migracion AddModuloBuzones lo ubica en la
        // seccion "Configuracion" del Super Admin, junto a Plantillas de documentos.
        new MenuItemDef("cfg-buzones", "tabMiPH", "Buzones de correo", "/buzones", "fi-rr-envelopes", 1),
        new MenuItemDef("mi-copropiedad", "tabMiPH", "Mi copropiedad", "/mi-copropiedad", "fi-rr-building", 2),
        new MenuItemDef("mi-distribucion", "tabMiPH", "Unidades Privadas", "/distribucion", "fi-rr-apps", 3),
        new MenuItemDef("mi-residentes", "tabMiPH", "Residentes", "/residentes-hub", "fi-rr-users", 4),
        // Vehiculos y Mascotas: hermanos de Residentes. Antes solo se llegaba a ellos abriendo la
        // ficha de cada unidad y su configuracion de campos vivia en el panel de Unidades Privadas.
        new MenuItemDef("mi-vehiculos", "tabMiPH", "Veh\u00edculos", "/vehiculos", "fi-rr-car", 5),
        new MenuItemDef("mi-mascotas", "tabMiPH", "Mascotas", "/mascotas", "fi-rr-paw", 6),
        // Union de Zonas Comunes + Equipos y Activos en una sola pagina con dos tabs (/espacios).
        // Las rutas /zonas-comunes y /equipos-activos siguen existiendo (sus wrappers) pero salen del menu.
        new MenuItemDef("mi-espacios", "tabMiPH", "Equipos y Zonas Comunes", "/espacios", "fi-rr-trees", 7),
        new MenuItemDef("mi-directorio", "tabMiPH", "Directorio", "/directorio", "fi-rr-address-book", 8),
        new MenuItemDef("mi-usuarios", "tabMiPH", "Usuarios", "/usuarios", "fi-rr-users-alt", 9),
        new MenuItemDef("mi-roles", "tabMiPH", "Roles", "/roles", "fi-rr-shield", 10),

        // Finanzas
        new MenuItemDef("fin-presupuesto", "tabFinanzas", "Presupuesto y cuotas", "/presupuesto", "fi-rr-money-bill-wave", 1),
        new MenuItemDef("fin-cartera", "tabFinanzas", "Cartera y estado de cuenta", "/cartera", "fi-rr-credit-card", 2),
        new MenuItemDef("fin-servicios", "tabFinanzas", "Servicios", "/servicios", "fi-rr-briefcase", 3),
        new MenuItemDef("fin-contratos", "tabFinanzas", "Contratos", "/contratos", "fi-rr-file-signature", 4),
        new MenuItemDef("fin-seguros", "tabFinanzas", "Seguros", "/seguros", "fi-rr-shield", 5),
        new MenuItemDef("fin-siniestros", "tabFinanzas", "Siniestros", "/siniestros", "fi-rr-house-crack", 6),
        new MenuItemDef("fin-numeracion", "tabFinanzas", "Numeraci\u00f3n de documentos", "/finanzas/numeracion", "fi-rr-hashtag", 7),

        // Gobierno y convivencia
        new MenuItemDef("gob-asambleas", "tabGobierno", "Asambleas y \u00f3rganos", "/asambleas", "fi-rr-podium-star", 1),
        new MenuItemDef("gob-pqrs", "tabGobierno", "PQRSD", "/pqrs", "fi-rr-comments-question", 2),

        // Operacion
        new MenuItemDef("op-tareas", "tabOperacion", "Tareas", "/tareas", "fi-rr-list-check", 1),
        new MenuItemDef("op-tableros", "tabOperacion", "Tableros", "/tableros", "fi-rr-layout-fluid", 2),
        new MenuItemDef("op-mantenimiento", "tabOperacion", "Mantenimiento y activos", "/mantenimiento", "fi-rr-screwdriver", 3),
        new MenuItemDef("op-porteria", "tabOperacion", "Porter\u00eda y accesos", "/porteria", "fi-rr-shield-check", 4),
        new MenuItemDef("op-reservas", "tabOperacion", "Reservas zonas comunes", "/reservas", "fi-rr-calendar-check", 5),

        // Comunicacion y documentos
        new MenuItemDef("com-comunicaciones", "tabComunicacion", "Comunicaciones", "/comunicaciones", "fi-rr-megaphone", 1),
        new MenuItemDef("com-documentos", "tabComunicacion", "Documentos", "/documentos", "fi-rr-folder-open", 2),
        new MenuItemDef("com-firmas", "tabComunicacion", "Firmas", "/firmas", "fi-rr-signature", 2),
        new MenuItemDef("com-reportes", "tabComunicacion", "Reportes e indicadores", "/reportes", "fi-rr-chart-line-up", 3),
        new MenuItemDef("com-informes", "tabComunicacion", "Informes de gesti\u00f3n", "/informes", "fi-rr-document", 4),
        // (rotulo "Infraestructura & IA" retirado a peticion del usuario; los items quedan)
        new MenuItemDef("ia-lineas", "tabComunicacion", "L\u00edneas WhatsApp", "/ia/lineas", "fi-rr-comment-alt", 5),
        new MenuItemDef("ia-agentes", "tabComunicacion", "Agentes de IA", "/ia/agentes", "fi-rr-robot", 6),
        new MenuItemDef("ia-conversaciones", "tabComunicacion", "Conversaciones", "/ia/conversaciones", "fi-rr-comments", 7),
        new MenuItemDef("ia-bitacora", "tabComunicacion", "Bit\u00e1cora del agente", "/ia/bitacora", "fi-rr-time-past", 8),
        new MenuItemDef("ia-automatizaciones", "tabComunicacion", "Automatizaciones", "/ia/automatizaciones", "fi-rr-bolt", 9),
        new MenuItemDef("ia-lista-negra", "tabComunicacion", "Lista negra", "/ia/lista-negra", "fi-rr-ban", 10),
        new MenuItemDef("ia-plantillas", "tabComunicacion", "Plantillas de WhatsApp", "/ia/plantillas", "fi-rr-template", 11),
        new MenuItemDef("com-correos", "tabComunicacion", "Correos recibidos", "/correos", "fi-rr-envelope", 12),

        // Organizacion (Capa 1)
        new MenuItemDef("org-panel", "tabOrg", "Panel consolidado", "/org/panel-consolidado", "fi-rr-dashboard", 1),
        new MenuItemDef("org-calendario", "tabOrg", "Calendario multi-PH", "/org/calendario", "fi-rr-calendar", 2),
        new MenuItemDef("org-equipo", "tabOrg", "Equipo de trabajo", "/org/equipo", "fi-rr-users-medical", 3),
        new MenuItemDef("org-reportes", "tabOrg", "Reportes cruzados", "/org/reportes-cruzados", "fi-rr-chart-pie", 4),
        new MenuItemDef("org-transferencia", "tabOrg", "Transferencia custodia", "/org/transferencia-custodia", "fi-rr-arrows-repeat", 5),
        // (rotulo "Operador A&D (Capa 0)" retirado; se conserva el divisor antes del item)
        new MenuItemDef("op0-info", "tabOrg", "Acerca del operador", "/operador/info", "fi-rr-shield", 6, DividerBefore: true),

        // Mi cuenta
        new MenuItemDef("cta-perfil", "tabCuenta", "Perfil", "/cuenta/perfil", "fi-rr-user", 1),
        new MenuItemDef("cta-login", "tabCuenta", "Iniciar sesi\u00f3n", "/login", "fi-rr-sign-in-alt", 2),
    };

    /// <summary>Aplica los overrides globales sobre el arbol base y devuelve el menu resuelto (para render + editor).</summary>
    public static ResolvedMenu Resolve(IEnumerable<MenuOverrideData> overrides)
    {
        var all = overrides.ToList();
        var ov = new Dictionary<string, MenuOverrideData>(StringComparer.Ordinal);
        foreach (var o in all) { ov[o.NodeKey] = o; }

        // Secciones: base (con override de nombre/orden) + custom (nodos nuevos del Super Admin).
        var baseSections = Sections.Select(s =>
        {
            ov.TryGetValue(s.Key, out var o);
            var label = string.IsNullOrWhiteSpace(o?.Label) ? s.Label : o!.Label!;
            var order = o?.SortOrder ?? s.Order;
            // El icono de los nodos base tambien es editable (override); vacio = icono base.
            var icon = string.IsNullOrWhiteSpace(o?.Icon) ? s.Icon : o!.Icon!;
            return new SectionShape(s.Key, label, icon, s.TooltipDesc, order, s.SeparatorBefore, false, o?.Hidden ?? false);
        });
        var customSections = all
            .Where(o => o.IsCustom && string.Equals(o.NodeType, "section", StringComparison.OrdinalIgnoreCase))
            .Select(o => new SectionShape(
                o.NodeKey,
                string.IsNullOrWhiteSpace(o.Label) ? "Secci\u00f3n" : o.Label!,
                string.IsNullOrWhiteSpace(o.Icon) ? "fi-rr-apps" : o.Icon!,
                string.Empty, o.SortOrder ?? 999, false, true, o.Hidden));

        var sections = baseSections.Concat(customSections)
            .OrderBy(x => x.Order).ThenBy(x => x.Label, StringComparer.Ordinal)
            .ToList();
        var sectionKeys = sections.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);

        // Items: base + custom. ParentKey de un item puede apuntar a una SECCION (mover de ubicacion)
        // o a OTRO ITEM (anidarlo como sub-item = 3er nivel del menu). Se soporta UN nivel de hijos.
        var itemKeys = Items.Select(i => i.Key)
            .Concat(all.Where(o => o.IsCustom && string.Equals(o.NodeType, "item", StringComparison.OrdinalIgnoreCase)).Select(o => o.NodeKey))
            .ToHashSet(StringComparer.Ordinal);

        // Cada item resuelto junto con su item padre (null = item de primer nivel bajo una seccion).
        var shaped = new List<(ResolvedMenuItem Item, string? ParentItemKey)>();

        foreach (var i in Items)
        {
            ov.TryGetValue(i.Key, out var o);
            var pk = o?.ParentKey;
            string? parentItem = null;
            var section = i.SectionKey;
            if (!string.IsNullOrWhiteSpace(pk) && !string.Equals(pk, i.Key, StringComparison.Ordinal))
            {
                if (itemKeys.Contains(pk!)) parentItem = pk;        // anidado bajo otro item
                else if (sectionKeys.Contains(pk!)) section = pk!;  // movido a otra seccion
            }
            var label = string.IsNullOrWhiteSpace(o?.Label) ? i.Label : o!.Label!;
            var order = o?.SortOrder ?? i.Order;
            var icon = string.IsNullOrWhiteSpace(o?.Icon) ? i.Icon : o!.Icon!;
            shaped.Add((new ResolvedMenuItem(i.Key, section, label, i.Href, icon, order, i.Subheading, i.DividerBefore, false, o?.Hidden ?? false), parentItem));
        }
        foreach (var o in all.Where(x => x.IsCustom && string.Equals(x.NodeType, "item", StringComparison.OrdinalIgnoreCase)))
        {
            var pk = o.ParentKey;
            string? parentItem = null;
            var section = sections.Count > 0 ? sections[0].Key : string.Empty;
            if (!string.IsNullOrWhiteSpace(pk) && !string.Equals(pk, o.NodeKey, StringComparison.Ordinal))
            {
                if (itemKeys.Contains(pk!)) parentItem = pk;
                else if (sectionKeys.Contains(pk!)) section = pk!;
            }
            var it = new ResolvedMenuItem(
                o.NodeKey, section,
                string.IsNullOrWhiteSpace(o.Label) ? "Item" : o.Label!,
                string.IsNullOrWhiteSpace(o.Href) ? "/proximamente" : o.Href!,
                string.IsNullOrWhiteSpace(o.Icon) ? "fi-rr-clock-three" : o.Icon!,
                o.SortOrder ?? 999, null, false, true, o.Hidden);
            shaped.Add((it, parentItem));
        }

        // Hijos agrupados por item padre (un solo nivel).
        var childrenByParent = shaped
            .Where(x => x.ParentItemKey is not null)
            .GroupBy(x => x.ParentItemKey!, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ResolvedMenuItem>)g.Select(x => x.Item)
                    .OrderBy(i => i.Order).ThenBy(i => i.Label, StringComparer.Ordinal).ToList(),
                StringComparer.Ordinal);

        // Items de primer nivel (padre = seccion), con sus hijos adjuntos.
        var items = shaped
            .Where(x => x.ParentItemKey is null)
            .Select(x => childrenByParent.TryGetValue(x.Item.Key, out var ch) ? x.Item with { Children = ch } : x.Item)
            .ToList();

        var resolved = new List<ResolvedMenuSection>(sections.Count);
        foreach (var s in sections)
        {
            var secItems = items
                .Where(i => string.Equals(i.SectionKey, s.Key, StringComparison.Ordinal))
                .OrderBy(i => i.Order).ThenBy(i => i.Label, StringComparer.Ordinal)
                .ToList();
            resolved.Add(new ResolvedMenuSection(s.Key, s.Label, s.Icon, s.TooltipDesc, s.Order,
                s.SeparatorBefore, secItems, BuildGroups(secItems), s.IsCustom, s.Hidden));
        }
        return new ResolvedMenu(resolved);
    }

    private sealed record SectionShape(string Key, string Label, string Icon, string TooltipDesc, int Order, bool SeparatorBefore, bool IsCustom, bool Hidden = false);

    /// <summary>Agrupa los items de una seccion por subheading (corridas consecutivas). El primer grupo
    /// sin heading (null) se pinta bajo el titulo de la seccion.</summary>
    private static IReadOnlyList<ResolvedMenuItemGroup> BuildGroups(IReadOnlyList<ResolvedMenuItem> items)
    {
        var acc = new List<(string? Heading, bool Divider, List<ResolvedMenuItem> Items)>();
        foreach (var it in items)
        {
            if (acc.Count > 0 && string.Equals(acc[^1].Heading, it.Subheading, StringComparison.Ordinal))
            {
                acc[^1].Items.Add(it);
            }
            else
            {
                acc.Add((it.Subheading, it.DividerBefore, new List<ResolvedMenuItem> { it }));
            }
        }
        return acc.Select(g => new ResolvedMenuItemGroup(g.Heading, g.Divider, g.Items)).ToList();
    }
}
