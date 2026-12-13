/* Historias del simulador de Seguros. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/seguros/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "La póliza de áreas comunes llega en PDF", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "La aseguradora manda la nueva póliza todo riesgo de las zonas comunes. Marcela la sube en PDF, la IA llena la ficha y ella corrige lo que quedó mal antes de crearla.",
  ficha: "Todo riesgo daño material · TR-2027-1001 · Aseguradora Andina de Prueba",
  pasos: [
  { cap: "s01-tabla", actor: "Administración", titulo: "La pantalla", texto: "Marcela abre Gestión Operativa → Seguros. Cada fila es una póliza; la columna «Vencimiento» dice cuánto le queda.", a: [["look", 2], ["look", 5], ["click", 1]], cu: "cu-01" },
  { cap: "h1-01", actor: "Administración", titulo: "La ventana de la póliza nueva", texto: "Arriba se sueltan los PDF. Con «Leer con IA automáticamente» marcado, la IA lee la póliza apenas se sube. Abajo está el formulario.", a: [["click", 2], ["look", 3], ["look", 4]], cu: "cu-01" },
  { cap: "h1-02", actor: "Sistema", titulo: "La IA lee el PDF", texto: "El archivo queda en la lista mientras la IA lo lee. Tarda unos segundos.", a: [["look", 1]], cu: "cu-01" },
  { cap: "h1-03", actor: "Sistema", titulo: "El formulario lleno", texto: "La IA trajo la aseguradora, el corredor, el número, el NIT, el tomador, los valores y la vigencia. Los campos que llenó se resaltan.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-01" },
  { cap: "h1-04", actor: "Administración", titulo: "Revisar antes de crear", texto: "Ojo: la IA puso la prima ($18.600.000) como valor de la póliza. Marcela lo corrige a $2.400.000.000, anota una cuota y el deducible, y pulsa «Crear póliza».", a: [["fill", 1], ["fill", 2], ["fill", 3], ["click", 5]], cu: "cu-01" },
  { cap: "h1-05", actor: "Sistema", titulo: "Póliza creada", texto: "La ventana se cierra y la póliza aparece en la tabla con sus días de vigencia. El PDF queda guardado en su expediente.", a: [["look", 1]], cu: "cu-01" }
  ] },
{ id: "h2", titulo: "Varias pólizas de una vez", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela sube juntos los PDF de responsabilidad civil y de manejo. Los revisa uno por uno y los guarda.",
  ficha: "RC-2027-2002 y MG-2027-3003",
  pasos: [
  { cap: "h2-01", actor: "Sistema", titulo: "Uno por uno", texto: "Con dos o más PDF, a la izquierda queda la lista de documentos con su estado (Pendiente, Revisar, Listo). La IA dice cuántos campos llenó. También aquí puso la prima como valor de la póliza.", a: [["look", 1], ["look", 3], ["click", 5]], cu: "cu-02" },
  { cap: "h2-02", actor: "Administración", titulo: "El último", texto: "El primero quedó «Listo». Con el segundo, el botón cambia a «Guardar y finalizar».", a: [["look", 2], ["look", 3], ["click", 4]], cu: "cu-02" },
  { cap: "h2-03", actor: "Sistema", titulo: "Las dos creadas", texto: "Sale el mensaje «2 pólizas creadas.» y las dos quedan en la tabla.", a: [["look", 2], ["look", 3]], cu: "cu-02" }
  ] },
{ id: "h3", titulo: "Una póliza rápida en la tabla", perfil: "Administración", res: "PASA",
  resumen: "Para una póliza de cumplimiento sin PDF a la mano, Marcela usa la fila de alta. PROPIA la frena dos veces antes de guardar.",
  ficha: "Seguros del Estado · CUM-2026-0451",
  pasos: [
  { cap: "h3-01", actor: "Sistema", titulo: "Falta la aseguradora", texto: "Marcela escribió número y valor y pulsó Enter. La aseguradora es obligatoria y PROPIA no guarda.", a: [["look", 1], ["fill", 2]], cu: "cu-03" },
  { cap: "h3-02", actor: "Sistema", titulo: "Número repetido", texto: "Puso un número que ya existe (RCE-88123). No puede haber dos pólizas con el mismo número.", a: [["look", 1], ["fill", 2]], cu: "cu-04" },
  { cap: "h3-03", actor: "Administración", titulo: "La fila completa", texto: "Aseguradora, número nuevo, corredor, inicio (sale hoy), fin y valor. El vencimiento lo calcula PROPIA. Enter, Tab o clic fuera guardan; Esc cancela.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["fill", 5], ["look", 6]], cu: "cu-03" },
  { cap: "h3-04", actor: "Sistema", titulo: "Póliza creada", texto: "Sale «Póliza creada.» y la fila queda resaltada hasta que se recarga la página.", a: [["look", 1], ["look", 2]], cu: "cu-03" }
  ] },
{ id: "h4", titulo: "La ficha de la póliza", perfil: "Administración", res: "PASA",
  resumen: "Marcela abre la póliza de áreas comunes, que vence en un mes: deja una nota sobre la renovación y revisa su expediente.",
  ficha: "Seguros Bolívar · AR-2025-4471",
  pasos: [
  { cap: "h4-01", actor: "Sistema", titulo: "Tres pestañas y la actividad", texto: "La ficha tiene «Póliza» (los datos), «Documentos» (su expediente) y «Reclamaciones». A la derecha, la actividad: mensajes del equipo sobre esta póliza.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 7]], cu: "cu-05" },
  { cap: "h4-02", actor: "Administración", titulo: "Una nota para el equipo", texto: "Escribe que pidió cotizaciones de renovación y pulsa «Enviar». La nota queda con su nombre y la hora. Las respuestas rápidas escriben frases comunes.", a: [["look", 1], ["look", 2], ["fill", 3]], cu: "cu-06" },
  { cap: "h4-03", actor: "Sistema", titulo: "El expediente", texto: "En «Documentos» está la carpeta de la póliza en el módulo Documentos. «Abrir expediente» muestra los archivos; también se puede compartir con alguien de afuera.", a: [["click", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-07" }
  ] },
{ id: "h5", titulo: "Un vendaval daña la puerta del parqueadero", perfil: "Administración", res: "PASA",
  resumen: "Marcela registra la reclamación a la aseguradora por la puerta eléctrica. Semanas después la aseguradora reconoce parte del valor y ella la cierra.",
  ficha: "AR-2025-4471 · reclamación por $7.800.000",
  pasos: [
  { cap: "h5-01", actor: "Sistema", titulo: "Sin monto no se puede", texto: "En «Reclamaciones» escribió qué reclama pero dejó el monto en cero. PROPIA no la agrega.", a: [["look", 1], ["fill", 2]], cu: "cu-08" },
  { cap: "h5-02", actor: "Administración", titulo: "La reclamación", texto: "Fecha del daño, monto y qué se reclama. La fecha tiene que estar dentro de la vigencia de la póliza.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["click", 4]], cu: "cu-08" },
  { cap: "h5-03", actor: "Sistema", titulo: "Queda vigente", texto: "La reclamación queda en la lista como «Vigente». Cuando la aseguradora responda, se cierra.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-08" },
  { cap: "h5-04", actor: "Administración", titulo: "Lo que reconoció la aseguradora", texto: "Escribe el monto que reconoció la aseguradora: $6.500.000.", a: [["fill", 2], ["click", 3]], cu: "cu-08" },
  { cap: "h5-05", actor: "Sistema", titulo: "Cerrada", texto: "La reclamación queda «Cerrada» con lo reclamado y lo reconocido.", a: [["look", 2], ["look", 3]], cu: "cu-08" }
  ] },
{ id: "h6", titulo: "Llega la renovación", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "La aseguradora renueva la póliza todo riesgo. Marcela sube el PDF de la renovación sobre la misma póliza y la IA actualiza la vigencia y los valores.",
  ficha: "TR-2027-1001 · vigencia 2028-2029",
  pasos: [
  { cap: "h6-01", actor: "Sistema", titulo: "Actualizar desde un PDF", texto: "En la ficha, «Actualizar desde un PDF» relee la póliza. La IA cambió fechas, prima y valor asegurado, pero dejó el valor de la póliza viejo ($2.400.000.000).", a: [["click", 1], ["look", 2], ["look", 6]], cu: "cu-09" },
  { cap: "h6-02", actor: "Administración", titulo: "Corregir y guardar", texto: "Marcela pone el valor nuevo ($2.600.000.000) y pulsa «Guardar póliza». La ventana se cierra sin mensaje.", a: [["fill", 1], ["click", 2]], cu: "cu-09" },
  { cap: "h6-03", actor: "Sistema", titulo: "Vigencia nueva", texto: "La póliza muestra la nueva vigencia y sus días. Ojo: el PDF de la renovación no quedó en el expediente; solo se ve con «Ver PDF origen».", a: [["look", 1]], cu: "cu-09" }
  ] },
{ id: "h7", titulo: "¿Qué vence primero?", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Antes del comité, Marcela busca las pólizas en riesgo: busca por corredor, filtra por estado, ordena y agrupa por vencimiento.",
  ficha: "10 pólizas",
  pasos: [
  { cap: "h7-00", actor: "Administración", titulo: "Buscar", texto: "El buscador encuentra por número, aseguradora o corredor. «aon» trae la póliza que maneja Aon Colombia. Ojo: hay que escribir con tildes («bolivar» no encuentra «Bolívar»).", a: [["fill", 1], ["look", 2]], cu: "cu-10" },
  { cap: "h7-01", actor: "Administración", titulo: "Filtrar por estado", texto: "En «Filtros»: Vencimiento es Crítico, O Vencimiento es Vencida. Quedan 2 pólizas.", a: [["click", 1], ["pick", 2], ["pick", 3], ["pick", 4], ["pick", 5], ["look", 6]], cu: "cu-10" },
  { cap: "h7-02", actor: "Sistema", titulo: "Ordenar por vencimiento", texto: "En «Ordenar», Vencimiento de A a Z. No ordena por fecha sino por el nombre del estado: primero «Al día», luego «Crítico», «Por vencer» y «Vencida».", a: [["click", 1], ["pick", 2], ["look", 3], ["look", 4]], cu: "cu-11" },
  { cap: "h7-03", actor: "Sistema", titulo: "Agrupar por vencimiento", texto: "En «Agrupar», por Vencimiento. Los grupos sí salen de lo más urgente a lo más tranquilo, cada uno con su cantidad y la suma del valor.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-12" }
  ] },
{ id: "h8", titulo: "Ajustar la tabla a la copropiedad", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela agrega un campo propio «Ramo», lo llena en una póliza, prueba el menú de columna y descarga la tabla a Excel.",
  ficha: "Campo propio «Ramo»",
  pasos: [
  { cap: "h8-01", actor: "Administración", titulo: "Un campo propio", texto: "En «Campos» se ordenan y ocultan las columnas y se crean campos propios. Escribe «Ramo», deja el tipo Texto y pulsa «Crear campo».", a: [["click", 1], ["fill", 4], ["click", 5]], cu: "cu-13" },
  { cap: "h8-02", actor: "Administración", titulo: "Llenarlo en la ficha", texto: "El campo aparece al final de la ficha, en «Campos personalizados», y como columna en la tabla.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-13" },
  { cap: "h8-03", actor: "Administración", titulo: "Descargar", texto: "El botón de descarga baja la tabla tal como se ve, en Excel o CSV.", a: [["click", 1], ["click", 2]], cu: "cu-14" },
  { cap: "h8-04", actor: "Administración", titulo: "El menú de la columna", texto: "La flecha de cada columna abre sus opciones: editar, ordenar, agrupar, ocultar. «Eliminar campo» en una columna del sistema no hace nada ni avisa.", a: [["click", 1], ["look", 2], ["look", 3], ["click", 4], ["look", 5]], cu: "cu-15" },
  { cap: "h8-05", actor: "Sistema", titulo: "Columna oculta", texto: "La columna desaparece y el mensaje explica cómo volverla a mostrar: en «Campos».", a: [["look", 1], ["look", 2]], cu: "cu-15" }
  ] },
{ id: "h9", titulo: "Enlaces, fechas y tarjetas", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela comparte el enlace de una póliza con el contador, se equivoca con una fecha en la ficha y mira las pólizas en tarjetas.",
  ficha: "AXA Colpatria · MANEJO-5521",
  pasos: [
  { cap: "h9-01", actor: "Administración", titulo: "Clic derecho en la fila", texto: "El clic derecho ofrece «Abrir ficha» y «Copiar enlace del registro». El enlace se copia, pero no sale ningún mensaje.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-16" },
  { cap: "h9-02", actor: "Sistema", titulo: "El enlace abre la ficha", texto: "Quien abra el enlace (con su sesión) llega directo a la ficha de esa póliza.", a: [["look", 1]], cu: "cu-16" },
  { cap: "h9-03", actor: "Sistema", titulo: "Una fecha al revés", texto: "Marcela puso un fin anterior al inicio. Al guardar, PROPIA no deja y dice por qué.", a: [["look", 1], ["click", 3]], cu: "cu-05" },
  { cap: "h9-04", actor: "Sistema", titulo: "Vista de tarjetas", texto: "«Tarjetas» muestra cada póliza como una tarjeta con su estado, número, vencimiento y valor.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-17" }
  ] },
{ id: "h10", titulo: "Quitar pólizas que sobran", perfil: "Administración", res: "PASA",
  resumen: "Marcela elimina la póliza de cumplimiento desde su ficha y luego dos pólizas de prueba de una vez.",
  ficha: "CUM-2026-0451, RC-2027-2002, MG-2027-3003",
  pasos: [
  { cap: "h10-01", actor: "Sistema", titulo: "Eliminar una", texto: "En la ficha, «Eliminar» pide confirmar. Se borran también sus reclamaciones; los documentos se conservan en Documentos. Sale «Póliza eliminada.».", a: [["look", 1], ["click", 2]], cu: "cu-18" },
  { cap: "h10-03", actor: "Administración", titulo: "Eliminar varias", texto: "Marca las casillas de las filas. Arriba aparece la barra con «Eliminar (2)».", a: [["click", 1], ["click", 2], ["look", 3], ["click", 4]], cu: "cu-18" },
  { cap: "h10-04", actor: "Sistema", titulo: "Confirmar", texto: "Pide confirmar y al final sale «2 pólizas eliminadas.».", a: [["look", 1], ["click", 2]], cu: "cu-18" }
  ] },
{ id: "h11", titulo: "El aviso de vencimiento", perfil: "Sistema", res: "PASA EN PARTE",
  resumen: "PROPIA revisa las pólizas dos veces al día. Cuando una entra en «Por vencer», «Crítico» o «Vencida», avisa en el Inicio, en la campana y crea una tarea.",
  ficha: "AR-2025-4471 · vence el 14 de enero de 2027",
  pasos: [
  { cap: "h11-01", actor: "Sistema", titulo: "En el Inicio", texto: "La tarjeta «Contratos y pólizas por vencer» lista lo vencido y lo que vence en los próximos 60 días. La póliza de Seguros Bolívar aparece con 32 días.", a: [["look", 1], ["look", 3], ["click", 4]], cu: "cu-19" },
  { cap: "h11-02", actor: "Sistema", titulo: "La alerta", texto: "La alerta dice cuántos días faltaban cuando se creó (36) y no se actualiza: hoy faltan 32.", a: [["look", 1]], cu: "cu-19" }
  ] }
];
