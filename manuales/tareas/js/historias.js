/* Historias del simulador de Tareas. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/tareas/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "La cerradura del gimnasio", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Un vecino avisó que la puerta del gimnasio no cierra. Marcela crea la tarea completa: prioridad, zona común, responsable, fechas y una lista de pasos.",
  ficha: "T-2026-0014 · Gimnasio · vence el 19 de diciembre",
  pasos: [
  { cap: "s01-tabla", actor: "Administración", titulo: "La pantalla", texto: "Marcela abre Gestión Operativa → Tareas. Se abre el tablero General: cada fila es una tarea con su etapa, responsable, prioridad y fecha.", a: [["look", 2], ["look", 3], ["look", 5], ["look", 7], ["click", 1]], cu: "cu-01" },
  { cap: "h1-01", actor: "Administración", titulo: "La ventana de la tarea", texto: "Lo único obligatorio es el título: mientras está vacío, «Guardar» no se puede pulsar.", a: [["fill", 1], ["fill", 2], ["look", 3], ["look", 4], ["look", 6]], cu: "cu-01" },
  { cap: "h1-02", actor: "Administración", titulo: "Prioridad y zona", texto: "Prioridad Alta y «Relacionado con» Zona común → Gimnasio. Ojo: Esc cierra la ventana y se pierde todo lo escrito sin preguntar.", a: [["pick", 2], ["pick", 3]], cu: "cu-01" },
  { cap: "h1-02b", actor: "Administración", titulo: "Responsable, fechas y pasos", texto: "Más abajo: responsable Marcela, inicio y fin, y los tres pasos del checklist, uno por uno con «Agregar». Luego «Guardar».", a: [["pick", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["fill", 5], ["fill", 6], ["click", 7]], cu: "cu-01" },
  { cap: "h1-03", actor: "Sistema", titulo: "La tarea creada", texto: "Queda en la tabla con su número consecutivo. No sale ningún mensaje.", a: [["look", 1], ["look", 2]], cu: "cu-01" }
  ] },
{ id: "h2", titulo: "Seguir la tarea por dentro", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela deja una nota, agrega una subtarea y marca el primer paso del checklist.",
  ficha: "T-2026-0014",
  pasos: [
  { cap: "h2-01", actor: "Administración", titulo: "La actividad", texto: "A la derecha de la tarea está la actividad: notas del equipo, con @ para mencionar a alguien y el clip para adjuntar.", a: [["fill", 1], ["click", 2], ["look", 3]], cu: "cu-02" },
  { cap: "h2-02", actor: "Sistema", titulo: "La nota", texto: "La nota queda con autor y hora.", a: [["look", 1]], cu: "cu-02" },
  { cap: "h2-03", actor: "Administración", titulo: "Una subtarea", texto: "La pestaña «Sub-tareas» crea tareas hijas, con su propio número y responsable.", a: [["fill", 1]], cu: "cu-03" },
  { cap: "h2-04", actor: "Sistema", titulo: "Subtarea creada", texto: "Enter la guarda.", a: [["look", 1], ["look", 2]], cu: "cu-03" },
  { cap: "h2-05", actor: "Sistema", titulo: "El historial", texto: "«Historial» registra los cambios. Ojo: dice «Tarea creada con prioridad Normal» aunque se creó Alta.", a: [["click", 1], ["look", 2]], cu: "cu-02" },
  { cap: "h2-06", actor: "Administración", titulo: "Marcar un paso", texto: "En «Detalle», el checklist se marca con un clic (1 de 3) y se guarda la tarea.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-02" }
  ] },
{ id: "h3", titulo: "Una tarea rápida en la tabla", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Hay que pintar el muro del parqueadero antes de Navidad. Marcela la crea en la fila de alta, columna por columna, sin abrir ventanas.",
  ficha: "T-2026-0033 · Alta · $850.000",
  pasos: [
  { cap: "h3-01", actor: "Administración", titulo: "Agregar tarea", texto: "Al final de la tabla, «Agregar tarea» abre una fila vacía para escribir ahí mismo.", a: [["click", 1]], cu: "cu-04" },
  { cap: "h3-02", actor: "Administración", titulo: "El título", texto: "El cursor queda en el título. Marcela escribe qué hay que hacer.", a: [["fill", 1]], cu: "cu-04" },
  { cap: "h3-03", actor: "Administración", titulo: "La etapa", texto: "En la columna Etapa se abre la lista y elige «En progreso».", a: [["click", 1], ["click", 2]], cu: "cu-04" },
  { cap: "h3-04", actor: "Administración", titulo: "El responsable", texto: "En «Asignado» elige quién la hace: Marcela.", a: [["click", 1], ["click", 2]], cu: "cu-04" },
  { cap: "h3-05", actor: "Administración", titulo: "La prioridad", texto: "Corre la tabla a la derecha. En Prioridad elige «Alta».", a: [["click", 1], ["click", 2]], cu: "cu-04" },
  { cap: "h3-06", actor: "Administración", titulo: "Vence y valor", texto: "Pone la fecha en que vence y el valor estimado.", a: [["fill", 1], ["fill", 2]], cu: "cu-04" },
  { cap: "h3-07", actor: "Administración", titulo: "Guardar", texto: "De vuelta en el título, Enter guarda la fila; Esc la cancela. Ojo: Enter en el campo del valor no guarda; hay que estar en el título.", a: [["click", 1]], cu: "cu-04" },
  { cap: "h3-08", actor: "Sistema", titulo: "Creada", texto: "La tarea queda creada con su número y la fila resaltada.", a: [["look", 1], ["look", 2]], cu: "cu-04" }
  ] },
{ id: "h4", titulo: "Cerrar la tarea del citófono", perfil: "Administración", res: "PASA",
  resumen: "Llegó el repuesto y el técnico arregló el citófono del 502. Marcela la pasa a «Completada» desde la tabla.",
  ficha: "T-2026-0006",
  pasos: [
  { cap: "h4-01", actor: "Administración", titulo: "Cambiar la etapa", texto: "La etapa se cambia en la misma fila.", a: [["pick", 1], ["click", 2]], cu: "cu-05" },
  { cap: "h4-02", actor: "Administración", titulo: "El motivo de cierre", texto: "Las etapas de cierre piden el motivo. La tarea sale de «Activos» y queda en «Cerrados».", a: [["look", 1], ["pick", 2], ["click", 3]], cu: "cu-05" }
  ] },
{ id: "h5", titulo: "Reabrir una tarea cancelada", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "El inventario de herramientas se canceló, pero el consejo lo pidió de nuevo. Marcela lo reabre.",
  ficha: "T-2026-0008",
  pasos: [
  { cap: "h5-01", actor: "Administración", titulo: "Cerrados", texto: "La pestaña «Cerrados» lista lo terminado con su motivo y fecha. «Reabrir» la devuelve a la primera etapa.", a: [["click", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-06" },
  { cap: "h5-02", actor: "Sistema", titulo: "De vuelta", texto: "Vuelve a «Pendiente» en Activos. No sale mensaje.", a: [["look", 1], ["look", 2]], cu: "cu-06" }
  ] },
{ id: "h6", titulo: "El tablero en tarjetas", perfil: "Administración", res: "PASA",
  resumen: "Carlos ya empezó con las cámaras. Marcela mueve la tarjeta y agrega otra tarea desde la columna.",
  ficha: "T-2026-0001 y una tarjeta nueva",
  pasos: [
  { cap: "h6-01", actor: "Administración", titulo: "Las columnas", texto: "«Tarjetas» muestra una columna por etapa. Marcela arrastra la tarjeta de las cámaras.", a: [["click", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-07" },
  { cap: "h6-02", actor: "Sistema", titulo: "Movida", texto: "Queda en «En progreso» y el cambio queda en el historial.", a: [["look", 1], ["look", 2]], cu: "cu-07" },
  { cap: "h6-03", actor: "Administración", titulo: "Agregar en la columna", texto: "«Agregar» al pie de una columna: título, Tab muestra más campos, Enter crea.", a: [["fill", 1], ["fill", 2], ["look", 3], ["click", 4]], cu: "cu-07" },
  { cap: "h6-04", actor: "Sistema", titulo: "La tarjeta nueva", texto: "La tarjeta aparece en la columna y el cuadro queda listo para otra.", a: [["look", 1]], cu: "cu-07" }
  ] },
{ id: "h7", titulo: "Copiar la fumigación", perfil: "Administración", res: "PASA",
  resumen: "La fumigación es cada tres meses. Marcela copia la tarea dos veces para no olvidarla.",
  ficha: "T-2026-0007 → dos copias",
  pasos: [
  { cap: "h7-01", actor: "Administración", titulo: "Clic derecho", texto: "El clic derecho en una fila ofrece abrir, copiar o eliminar.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-08" },
  { cap: "h7-02", actor: "Administración", titulo: "Las copias", texto: "Título, etapa, cuántas copias (hasta 20) y qué conservar.", a: [["fill", 1], ["pick", 2], ["fill", 3], ["look", 4], ["click", 5]], cu: "cu-08" },
  { cap: "h7-03", actor: "Sistema", titulo: "Dos tareas nuevas", texto: "Cada copia es una tarea aparte, con (1) y (2) al final del título.", a: [["look", 1], ["look", 2]], cu: "cu-08" }
  ] },
{ id: "h8", titulo: "Eliminar tareas", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Las copias sobraron. Marcela borra una con clic derecho y otras dos juntas.",
  ficha: "Copias de la fumigación y la bomba de la piscina",
  pasos: [
  { cap: "h8-01", actor: "Administración", titulo: "Clic derecho → Eliminar", texto: "Ojo: «Eliminar» desde el clic derecho borra la tarea de una vez, sin pedir confirmación.", a: [["look", 1], ["click", 2]], cu: "cu-09" },
  { cap: "h8-02", actor: "Administración", titulo: "Varias a la vez", texto: "Marca las casillas y pulsa «Eliminar» en la barra.", a: [["click", 1], ["click", 2], ["look", 3], ["click", 4]], cu: "cu-09" },
  { cap: "h8-03", actor: "Sistema", titulo: "Confirmar", texto: "Aquí sí pide confirmar y avisa que las subtareas también se borran.", a: [["look", 1], ["click", 2]], cu: "cu-09" }
  ] },
{ id: "h9", titulo: "Buscar y agrupar", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Antes de la reunión del lunes, Marcela revisa quién tiene qué.",
  ficha: "9 tareas activas",
  pasos: [
  { cap: "h9-01", actor: "Administración", titulo: "Buscar", texto: "El buscador mira título y número. Ojo: hay que escribir con tildes («camaras» no encuentra nada).", a: [["fill", 1], ["look", 2]], cu: "cu-10" },
  { cap: "h9-02", actor: "Sistema", titulo: "Agrupar por responsable", texto: "«Agrupar» → Responsable: cada grupo con su cantidad y la suma del valor.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-10" }
  ] },
{ id: "h10", titulo: "Calendario y cronograma", perfil: "Administración", res: "PASA",
  resumen: "Marcela mira el mes y el cronograma de las obras.",
  ficha: "Diciembre de 2026",
  pasos: [
  { cap: "h10-01", actor: "Sistema", titulo: "Calendario", texto: "«Calendario» pone cada tarea en su fecha de vencimiento, por semana o por mes.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-11" },
  { cap: "h10-02", actor: "Sistema", titulo: "Gantt", texto: "«Gantt» dibuja cada tarea de su inicio a su fin. Las que no tienen fechas no salen y se avisa cuántas.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-11" }
  ] },
{ id: "h11", titulo: "Descargar a Excel", perfil: "Administración", res: "PASA",
  resumen: "Marcela baja las tareas para el informe al consejo.",
  ficha: "11 columnas, 9 tareas",
  pasos: [
  { cap: "h11-01", actor: "Administración", titulo: "Descargar", texto: "Baja la tabla tal como se ve. Salieron las 11 columnas y las 9 tareas, con las fechas como fechas.", a: [["click", 1], ["click", 2]], cu: "cu-12" }
  ] },
{ id: "h12", titulo: "Un tablero para la remodelación", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "La asamblea aprobó remodelar el salón social. Marcela le hace un tablero propio y le agrega la etapa «Esperando material».",
  ficha: "Tablero «Remodelación del salón social»",
  pasos: [
  { cap: "h12-01", actor: "Administración", titulo: "Tableros de trabajo", texto: "Menú Tableros: además del General, tableros por proyecto.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-13" },
  { cap: "h12-02", actor: "Administración", titulo: "El tablero nuevo", texto: "Nombre, descripción, color y quién puede trabajar en él. Ojo: la búsqueda de personas no encontró a nadie («Sin resultados en el directorio.»).", a: [["fill", 1], ["fill", 2], ["click", 3], ["fill", 4], ["look", 5], ["click", 6]], cu: "cu-13" },
  { cap: "h12-03", actor: "Sistema", titulo: "Creado", texto: "Aparece con su color.", a: [["look", 1]], cu: "cu-13" },
  { cap: "h12-04", actor: "Sistema", titulo: "Por dentro", texto: "Funciona igual que el General, con «Volver» a la lista de tableros.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-13" },
  { cap: "h12-05", actor: "Administración", titulo: "Una etapa nueva", texto: "El menú de la columna Etapa → «Editar campo»: se añade «Esperando material». Ojo: dice que el campo es «Texto de una sola línea».", a: [["look", 2], ["fill", 3], ["click", 4], ["click", 5]], cu: "cu-14" },
  { cap: "h12-06", actor: "Sistema", titulo: "La columna nueva", texto: "Queda antes de las etapas de cierre.", a: [["look", 2]], cu: "cu-14" }
  ] },
{ id: "h13", titulo: "Las tareas en el Inicio", perfil: "Sistema", res: "PASA",
  resumen: "El Inicio resume las tareas y lleva directo a la vencida.",
  ficha: "1 vencida, 4 en los próximos 7 días",
  pasos: [
  { cap: "h13-01", actor: "Sistema", titulo: "En el Inicio", texto: "La tarjeta «Tareas por etapa» cuenta las tareas y lista las vencidas y las de los próximos 7 días.", a: [["look", 3], ["click", 4], ["look", 5]], cu: "cu-15" },
  { cap: "h13-02", actor: "Sistema", titulo: "Directo a la tarea", texto: "El clic abre la tarea en Tareas.", a: [["look", 1], ["look", 2]], cu: "cu-15" }
  ] }
];
