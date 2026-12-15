/* Historias del simulador de Contratos. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/contratos/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "El contrato de vigilancia de 2027 llega en PDF", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "La asamblea aprobó una nueva empresa de vigilancia desde enero. Marcela sube el contrato firmado en PDF y la IA llena casi todo.",
  ficha: "Seguridad Andina Prueba S.A.S. · VIG-2027-002 · $108.000.000",
  pasos: [
  { cap: "s01-tabla", actor: "Administración", titulo: "La pantalla", texto: "Marcela abre Gestión Operativa → Contratos. Cada fila es un contrato; «Vigencia» dice si está vigente, por vencer o vencido.", a: [["look", 2], ["look", 6], ["look", 8], ["click", 1]], cu: "cu-01" },
  { cap: "h1-01", actor: "Administración", titulo: "La ventana del contrato", texto: "Arriba se sueltan los PDF; con «Leer con IA automáticamente» la IA los lee al subirlos. Las plantillas rápidas llenan tipo y categoría de los contratos más comunes.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-01" },
  { cap: "h1-02", actor: "Sistema", titulo: "La IA lo lee", texto: "El PDF queda en la lista mientras la IA lo lee.", a: [["look", 1]], cu: "cu-01" },
  { cap: "h1-03", actor: "Sistema", titulo: "17 campos llenos", texto: "La IA trajo el contratista, su NIT, teléfono, correo, representante, número, valor total, 12 cuotas de $9.000.000, fechas y la cláusula de renovación. Todo coincidió con el PDF.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-01" },
  { cap: "h1-04", actor: "Administración", titulo: "Tipo y categoría", texto: "La IA no eligió el tipo de servicio ni la categoría. Marcela baja en la ventana y pone «Seguridad» en los dos.", a: [["pick", 1], ["pick", 2]], cu: "cu-01" },
  { cap: "h1-05", actor: "Administración", titulo: "Forma de pago", texto: "Elige «Transferencia» y marca «Se paga mensualmente»: el pago mensual sale de dividir el valor entre las cuotas.", a: [["pick", 1], ["check", 2]], cu: "cu-01" },
  { cap: "h1-07", actor: "Administración", titulo: "Aviso y crear", texto: "Deja el aviso 30 días antes del vencimiento y pulsa «Crear contrato» arriba a la derecha.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-01" },
  { cap: "h1-06", actor: "Sistema", titulo: "Contrato creado", texto: "Sale «Contrato creado.» y la fila queda resaltada. El PDF queda en el expediente del contrato.", a: [["look", 1], ["look", 2]], cu: "cu-01" }
  ] },
{ id: "h2", titulo: "Dos PDF, uno repetido", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela sube juntos el contrato de la planta eléctrica y, sin darse cuenta, otra vez el de vigilancia.",
  ficha: "PE-2027-008 y VIG-2027-002 (repetido)",
  pasos: [
  { cap: "h2-01", actor: "Sistema", titulo: "Uno por uno", texto: "Con dos PDF queda a la izquierda la lista con su estado. Marcela revisa lo que la IA llenó en el de la planta.", a: [["look", 1], ["look", 3]], cu: "cu-02" },
  { cap: "h2-01b", actor: "Administración", titulo: "Tipo de servicio y guardar", texto: "Más abajo, la IA no eligió el tipo de servicio: Marcela pone «Energía» y pulsa guardar.", a: [["pick", 4], ["click", 5]], cu: "cu-02" },
  { cap: "h2-02", actor: "Administración", titulo: "El segundo", texto: "El primero quedó «Listo». Con el segundo, el botón dice «Guardar y finalizar».", a: [["look", 2], ["click", 4]], cu: "cu-02" },
  { cap: "h2-03", actor: "Sistema", titulo: "Número repetido", texto: "El contrato VIG-2027-002 ya existe: PROPIA no lo guarda y el PDF queda en «Error». «Descartar» lo saca de la lista.", a: [["look", 1], ["click", 3]], cu: "cu-04" },
  { cap: "h2-04", actor: "Sistema", titulo: "La ventana no se cierra", texto: "Tras descartar, la ventana sigue abierta con los datos del contrato que ya se guardó y el botón «Crear contrato». Lo correcto es cerrarla.", a: [["look", 1], ["look", 3], ["click", 4]], cu: "cu-02" },
  { cap: "h2-05", actor: "Sistema", titulo: "Falta en la tabla", texto: "La planta eléctrica sí quedó guardada, pero la tabla no la muestra hasta recargar la página.", a: [["look", 1], ["look", 2]], cu: "cu-02" },
  { cap: "h2-06", actor: "Sistema", titulo: "Después de recargar", texto: "Con la página recargada aparece el contrato de la planta.", a: [["look", 1]], cu: "cu-02" }
  ] },
{ id: "h3", titulo: "Un contrato rápido en la tabla", perfil: "Administración", res: "PASA",
  resumen: "El lavado de tanques de enero se contrata con la empresa de aseo. Marcela lo crea en la fila de alta, eligiendo la empresa del Directorio.",
  ficha: "Aseo Total SAS · AT-2027-LT · $2.400.000",
  pasos: [
  { cap: "h3-01", actor: "Sistema", titulo: "Falta el contratista", texto: "Escribió solo el número y pulsó Enter. En la tabla el contratista se elige del Directorio y es obligatorio.", a: [["look", 1], ["fill", 2]], cu: "cu-03" },
  { cap: "h3-02", actor: "Administración", titulo: "Quién y qué", texto: "Tipo de contrato, contratista del Directorio, número, categoría y a qué equipo se asocia, columna por columna.", a: [["pick", 1], ["pick", 2], ["fill", 3], ["pick", 4], ["pick", 5]], cu: "cu-03" },
  { cap: "h3-02b", actor: "Administración", titulo: "Fechas y valor", texto: "Corre la tabla a la derecha: inicio, fin y valor. La vigencia la calcula PROPIA. Enter, Tab o clic fuera guardan; Esc cancela.", a: [["fill", 1], ["fill", 2], ["look", 3], ["fill", 4], ["pick", 5]], cu: "cu-03" },
  { cap: "h3-03", actor: "Sistema", titulo: "Contrato creado", texto: "La fila queda resaltada, asociada a la motobomba. El tipo de servicio quedó «Otros» porque no se eligió.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-03" }
  ] },
{ id: "h4", titulo: "Prorrogar un contrato vencido", perfil: "Administración", res: "PASA",
  resumen: "El contrato de fumigación venció el 30 de noviembre pero el servicio siguió. Marcela lo prorroga un año desde la tabla y lo pasa a «Activo».",
  ficha: "Control Plagas MB · CP-559",
  pasos: [
  { cap: "h4-01", actor: "Sistema", titulo: "Vencido", texto: "La columna «Vigencia» lo marca «Vencido».", a: [["look", 1], ["look", 2]], cu: "cu-05" },
  { cap: "h4-02", actor: "Administración", titulo: "Nueva fecha de fin", texto: "Clic en la celda de finalización: se vuelve un calendario. Pone 30 de noviembre de 2027 y sale de la celda.", a: [["fill", 1]], cu: "cu-05" },
  { cap: "h4-03", actor: "Sistema", titulo: "Vigente otra vez", texto: "El contrato vuelve a «Vigente» y Marcela cambia el estado del flujo a «Activo» en la misma fila.", a: [["look", 1]], cu: "cu-05" }
  ] },
{ id: "h5", titulo: "La vigilancia vieja no se renueva", perfil: "Administración", res: "PASA",
  resumen: "Como desde enero vigila otra empresa, Marcela deja una nota en el contrato actual y lo marca «Cancelado» para que no siga avisando.",
  ficha: "Vigilancia Andina S.A. · VA-2026-014",
  pasos: [
  { cap: "h5-01", actor: "Sistema", titulo: "La ficha", texto: "La ficha tiene «Contrato», «Documentos» e «Historial». A la derecha, la actividad del equipo. Arriba, «Canal» abre una conversación del caso.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 7], ["look", 8]], cu: "cu-06" },
  { cap: "h5-02", actor: "Administración", titulo: "La nota", texto: "En la actividad, Marcela escribe que la asamblea cambió de empresa y la envía.", a: [["fill", 1], ["click", 2]], cu: "cu-07" },
  { cap: "h5-02b", actor: "Administración", titulo: "Vigencia y motivo", texto: "Más abajo, en «Vigencia» elige «Cancelado», anota el motivo en observaciones y guarda con el botón de arriba.", a: [["pick", 1], ["fill", 2], ["click", 3]], cu: "cu-07" },
  { cap: "h5-03", actor: "Sistema", titulo: "Cancelado", texto: "Sale «Contrato guardado.» y la vigencia queda «Cancelado»: ya no avisa ni aparece en los vencimientos del Inicio.", a: [["look", 1], ["look", 2]], cu: "cu-07" },
  { cap: "h5-04", actor: "Sistema", titulo: "El historial", texto: "«Historial» guarda cada cambio con fecha y hora. Ojo: muestra «->» y deja ver que PROPIA quitó los puntos del NIT sin avisar.", a: [["click", 1], ["look", 2]], cu: "cu-06" }
  ] },
{ id: "h6", titulo: "El expediente del contrato", perfil: "Administración", res: "PASA",
  resumen: "Marcela busca el PDF firmado del contrato de vigilancia de 2027.",
  ficha: "VIG-2027-002",
  pasos: [
  { cap: "h6-01", actor: "Sistema", titulo: "Documentos", texto: "La pestaña «Documentos» muestra el expediente del contrato en el módulo Documentos.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-08" },
  { cap: "h6-02", actor: "Sistema", titulo: "El PDF del contrato", texto: "El PDF con el que se creó el contrato está ahí. «Cargar documento» agrega otros: otrosíes, pólizas de cumplimiento, actas.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-08" }
  ] },
{ id: "h7", titulo: "Programar la renovación de los ascensores", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "El mantenimiento de ascensores vence el 31 de enero. Marcela programa una tarea para empezar la renovación a tiempo.",
  ficha: "Ascensores Schindler · SCH-77812",
  pasos: [
  { cap: "h7-01", actor: "Administración", titulo: "Programar tarea", texto: "En la ficha, «Programar tarea» usa la fecha de fin y los días de aviso. Ojo: la ficha se cierra sin guardar lo que se estaba cambiando.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-09" },
  { cap: "h7-02", actor: "Administración", titulo: "La tarea", texto: "Sale lista: título, detalle, tablero, prioridad, frecuencia y fecha (31 días antes del fin). Se puede hacer recurrente. Al pulsar «Programar» sale «Tarea programada para el vencimiento del contrato.».", a: [["fill", 1], ["fill", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-09" }
  ] },
{ id: "h8", titulo: "Revisar los contratos del año", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Para el informe al consejo, Marcela busca, filtra, agrupa por estado y ordena por fecha de fin.",
  ficha: "13 contratos",
  pasos: [
  { cap: "h8-01", actor: "Administración", titulo: "Buscar", texto: "El buscador mira contratista, NIT, número y tipo. Ojo: hay que escribir con tildes («jardineria» no encuentra «Jardinería»).", a: [["fill", 1], ["look", 2]], cu: "cu-10" },
  { cap: "h8-02", actor: "Administración", titulo: "Filtrar por vigencia", texto: "Vigencia es Por vencer, O Vigencia es Cancelado: queda la vigilancia vieja.", a: [["click", 1], ["pick", 2], ["pick", 3], ["pick", 4], ["pick", 5]], cu: "cu-10" },
  { cap: "h8-03", actor: "Sistema", titulo: "Agrupar por estado", texto: "Los grupos siguen el orden del flujo: En trámite, Pendiente aprobación asamblea, Activo, Terminado.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-11" },
  { cap: "h8-04", actor: "Sistema", titulo: "Los totales", texto: "Cada grupo suma el valor y el pago mensual. Las sumas son correctas, pero la del valor sale sin formato de pesos («20400000»).", a: [["look", 1], ["look", 2]], cu: "cu-11" },
  { cap: "h8-05", actor: "Administración", titulo: "Ordenar por fecha de fin", texto: "En «Ordenar», Finalización. El contrato sin fecha de fin (indefinido) sale de primero.", a: [["click", 1], ["pick", 2], ["look", 3], ["look", 4]], cu: "cu-12" }
  ] },
{ id: "h9", titulo: "La asamblea aprobó los portones", perfil: "Administración", res: "PASA",
  resumen: "En la vista de tarjetas, Marcela arrastra el contrato de los portones de «Pendiente aprobación asamblea» a «Activo».",
  ficha: "Portones Automáticos del Valle · PAV-2026-3",
  pasos: [
  { cap: "h9-01", actor: "Administración", titulo: "El tablero de estados", texto: "«Tarjetas» muestra una columna por estado. Marcela arrastra la tarjeta de los portones.", a: [["click", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-13" },
  { cap: "h9-02", actor: "Sistema", titulo: "Ya está activo", texto: "La tarjeta queda en «Activo» y el cambio se guarda solo.", a: [["look", 1], ["look", 2]], cu: "cu-13" }
  ] },
{ id: "h10", titulo: "Calificar a los proveedores", perfil: "Administración", res: "FALLA",
  resumen: "Marcela quiere calificar a cada proveedor como Buena, Regular o Mala, con colores. Crea el campo, pero no lo puede llenar.",
  ficha: "Campo propio «Evaluación del proveedor»",
  pasos: [
  { cap: "h10-01", actor: "Administración", titulo: "Un campo de lista", texto: "En «Campos», crea «Evaluación del proveedor» de tipo Lista con tres opciones y un color para cada una.", a: [["click", 1], ["fill", 2], ["look", 3], ["fill", 4], ["look", 5], ["click", 6]], cu: "cu-14" },
  { cap: "h10-02", actor: "Sistema", titulo: "La lista sale dañada", texto: "En la tabla, la lista ofrece una sola opción con texto técnico en vez de Buena, Regular y Mala. No se puede elegir nada útil.", a: [["look", 1], ["look", 2]], cu: "cu-14" },
  { cap: "h10-03", actor: "Sistema", titulo: "Igual en la ficha", texto: "En la ficha del contrato pasa lo mismo.", a: [["look", 2]], cu: "cu-14" }
  ] },
{ id: "h11", titulo: "Descargar a Excel", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela descarga la tabla para el contador.",
  ficha: "19 columnas, 13 contratos",
  pasos: [
  { cap: "h11-01", actor: "Administración", titulo: "Descargar", texto: "El botón de descarga baja la tabla tal como se ve, en Excel o CSV. Salieron las 19 columnas y los 13 contratos, pero las fechas quedan como texto.", a: [["click", 1], ["click", 2]], cu: "cu-15" }
  ] },
{ id: "h12", titulo: "Eliminar contratos", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela borra el lavado de tanques (se canceló) con el clic derecho, y luego dos contratos de prueba de una vez.",
  ficha: "AT-2027-LT, PE-2027-008, VIG-2027-002",
  pasos: [
  { cap: "h12-01", actor: "Administración", titulo: "Clic derecho", texto: "El clic derecho ofrece «Abrir ficha», «Copiar enlace del registro» y «Eliminar».", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-16" },
  { cap: "h12-03", actor: "Sistema", titulo: "Confirmar", texto: "Pide confirmar con el contratista y el número.", a: [["look", 1], ["click", 2]], cu: "cu-16" },
  { cap: "h12-04", actor: "Sistema", titulo: "La fila sigue ahí", texto: "El contrato sí se borró, pero la fila sigue en la tabla y no sale mensaje hasta recargar. Se repitió con otro contrato y pasó igual.", a: [["look", 1]], cu: "cu-16" },
  { cap: "h12-05", actor: "Administración", titulo: "Eliminar varios", texto: "Marca las casillas y pulsa «Eliminar (2)».", a: [["click", 1], ["click", 2], ["look", 3], ["click", 4]], cu: "cu-16" },
  { cap: "h12-06", actor: "Sistema", titulo: "Confirmar varios", texto: "Al confirmar sale «2 contratos eliminados.» y las filas desaparecen.", a: [["look", 1], ["click", 2]], cu: "cu-16" }
  ] },
{ id: "h13", titulo: "Vencimientos en el Inicio y en Reportes", perfil: "Sistema", res: "PASA EN PARTE",
  resumen: "Lo que vence aparece en el Inicio y en el reporte «Contratos próximos a vencer».",
  ficha: "Ascensores Schindler vence en 49 días",
  pasos: [
  { cap: "h13-01", actor: "Sistema", titulo: "En el Inicio", texto: "La tarjeta «Contratos y pólizas por vencer» muestra lo vencido y lo que vence en 60 días. La vigilancia cancelada ya no sale.", a: [["look", 1], ["look", 2]], cu: "cu-17" },
  { cap: "h13-02", actor: "Administración", titulo: "El reporte", texto: "En Reportes, «Contratos próximos a vencer» → «Generar».", a: [["look", 1], ["click", 2]], cu: "cu-18" },
  { cap: "h13-03", actor: "Sistema", titulo: "Lo que dice", texto: "Con la copropiedad elegida: ningún contrato en aviso (correcto). Pero cuenta la vigilancia cancelada como activa: suma $18.500.000 al mes en Seguridad.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-18" }
  ] }
];
