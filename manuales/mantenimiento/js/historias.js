/* Historias del simulador de Mantenimiento. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/mantenimiento/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "Una motobomba nueva", perfil: "Administración", res: "PASA",
  resumen: "El conjunto compró una segunda motobomba de agua potable. Marcela la crea desde la tabla de equipos.",
  ficha: "Equipos · Motobomba de agua potable 2",
  pasos: [
  { cap: "s01-equipos", actor: "Administración", titulo: "Los equipos", texto: "Mi Copropiedad → Equipos y Zonas Comunes. Cada fila es un equipo o activo de la copropiedad: motobombas, planta eléctrica, ascensores, video beam.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 7], ["look", 8], ["look", 9]], cu: "cu-01" },
  { cap: "s01-equipos", actor: "Administración", titulo: "Carga masiva", texto: "Si son muchos equipos, se baja la plantilla de Excel, se llena y se vuelve a cargar.", a: [["look", 5], ["look", 6]], cu: "cu-01" },
  { cap: "h1-01", actor: "Administración", titulo: "La fila nueva", texto: "Se escribe el nombre y se escoge la categoría en la lista. Con Tab o clic afuera se guarda la fila.", a: [["fill", 1], ["look", 2], ["pick", 3], ["look", 4], ["look", 5]], cu: "cu-02" },
  { cap: "h1-02", actor: "Sistema", titulo: "Creada", texto: "La fila nueva queda resaltada en violeta hasta que se recarga la lista.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-02" }
  ] },
{ id: "h2", titulo: "La hoja de vida de la motobomba", perfil: "Administración", res: "PASA",
  resumen: "Marcela completa la ficha: marca, modelo, serie, garantía, valor de compra y vida útil. El sistema calcula la depreciación.",
  ficha: "Ficha del activo · vida útil y costos",
  pasos: [
  { cap: "h2-01", actor: "Administración", titulo: "Editar la ficha", texto: "En la ficha del activo se llenan los datos del equipo.", a: [["look", 8], ["fill", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["look", 9]], cu: "cu-03" },
  { cap: "h2-02", actor: "Administración", titulo: "Vida útil y costos", texto: "Con la fecha de instalación, el valor y la vida útil el sistema calcula cuánto se deprecia cada año.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["fill", 5], ["fill", 6], ["click", 7]], cu: "cu-03" },
  { cap: "h2-03", actor: "Sistema", titulo: "Guardada", texto: "La ficha muestra el valor en libros y la depreciación, y abajo sale «Datos guardados.».", a: [["look", 7], ["look", 2], ["look", 3], ["look", 5], ["look", 6]], cu: "cu-03" }
  ] },
{ id: "h3", titulo: "La factura y la mejora", perfil: "Administración", res: "PASA",
  resumen: "Marcela registra la factura de compra con su PDF, una mejora de $1.850.000 y vincula la motobomba nueva con la vieja.",
  ficha: "Factura FE-20931 · mejora $1.850.000",
  pasos: [
  { cap: "h3-01", actor: "Administración", titulo: "La factura", texto: "El proveedor se busca en el Directorio. Se anota número, fecha y valor, y se adjunta el PDF.", a: [["pick", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["click", 5], ["click", 6]], cu: "cu-04" },
  { cap: "h3-02", actor: "Sistema", titulo: "Registrada", texto: "La factura queda en la ficha y su PDF se guarda también en Documentos.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-04" },
  { cap: "h3-02", actor: "Administración", titulo: "Una mejora", texto: "Una mejora (un repuesto mayor, una adecuación) suma al costo del activo.", a: [["fill", 5], ["fill", 6], ["click", 7]], cu: "cu-04" },
  { cap: "h3-03", actor: "Administración", titulo: "Activos vinculados", texto: "Se vincula con la otra motobomba: trabajan juntas. Al vincular sale «Activo vinculado.».", a: [["look", 1], ["fill", 2], ["pick", 3], ["look", 4], ["fill", 5]], cu: "cu-04" },
  { cap: "h3-04", actor: "Sistema", titulo: "Valor y depreciación", texto: "El valor en libros suma la mejora: $9.050.000.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 6]], cu: "cu-04" }
  ] },
{ id: "h4", titulo: "Avisar que ya funciona", perfil: "Administración", res: "PASA",
  resumen: "Marcela publica en las novedades del equipo que la motobomba 2 quedó instalada. Alguien comenta.",
  ficha: "Novedades del equipo",
  pasos: [
  { cap: "h4-01", actor: "Administración", titulo: "La novedad", texto: "Cada equipo tiene un muro de novedades con texto e imagen.", a: [["fill", 1], ["fill", 2], ["look", 3], ["click", 4]], cu: "cu-05" },
  { cap: "h4-02", actor: "Sistema", titulo: "Publicada", texto: "Se puede comentar y dar «me gusta».", a: [["look", 1], ["look", 2], ["look", 3], ["fill", 4], ["look", 5]], cu: "cu-05" }
  ] },
{ id: "h5", titulo: "El video beam para la novena", perfil: "Administración", res: "PASA",
  resumen: "Camilo Cardona pide el video beam del salón social para la novena del 19 de diciembre. Marcela registra el préstamo, la entrega con foto y la devolución.",
  ficha: "PRE-2026-0001 · 19 dic 17:00 a 22:00",
  pasos: [
  { cap: "h5-01", actor: "Administración", titulo: "Hacerlo prestable", texto: "Al marcar el equipo como reservable aparecen sus condiciones de uso, horarios y préstamos.", a: [["click", 1], ["fill", 3], ["look", 4], ["click", 5], ["click", 7], ["click", 2]], cu: "cu-06" },
  { cap: "h5-02", actor: "Administración", titulo: "El préstamo", texto: "Quién lo pide, qué día, de qué hora a qué hora y para qué.", a: [["pick", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["fill", 5], ["look", 6], ["click", 7]], cu: "cu-06" },
  { cap: "h5-03", actor: "Sistema", titulo: "Reservado", texto: "Queda PRE-2026-0001 «Reservado», con el día y de qué hora a qué hora.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 6], ["look", 5], ["click", 4]], cu: "cu-06" },
  { cap: "h5-04", actor: "Administración", titulo: "La entrega", texto: "Se toma una foto de cómo sale el equipo. Si la fecha reservada todavía no llega, la ventana lo avisa; se puede registrar igual si el equipo sale antes.", a: [["look", 4], ["look", 1], ["click", 2], ["look", 3]], cu: "cu-06" },
  { cap: "h5-05", actor: "Sistema", titulo: "Entregado", texto: "El préstamo pasa a «Entregado» con la hora y la foto.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 5], ["click", 4]], cu: "cu-06" },
  { cap: "h5-05b", actor: "Administración", titulo: "La devolución", texto: "Cuando el equipo vuelve, «Registrar devolución» abre la misma ventana: se toma la foto de cómo vuelve (la observación es opcional) y «Guardar».", a: [["look", 5], ["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-06" },
  { cap: "h5-06", actor: "Sistema", titulo: "Devuelto", texto: "Con la devolución se cierra el préstamo.", a: [["look", 1], ["look", 2], ["look", 5], ["look", 3], ["look", 4]], cu: "cu-06" }
  ] },
{ id: "h6", titulo: "El gimnasio cerrado por arreglo", perfil: "Administración", res: "PASA",
  resumen: "Una caminadora del gimnasio se dañó. Marcela pone la zona en mantenimiento y el sistema ya no deja reservarla.",
  ficha: "Gimnasio · En mantenimiento",
  pasos: [
  { cap: "s02-zonas", actor: "Administración", titulo: "Las zonas comunes", texto: "La otra pestaña: salón social, gimnasio, portería, parqueadero. Con su aforo (más a la derecha), si se pueden reservar y su estado.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 5], ["click", 6], ["look", 7]], cu: "cu-07" },
  { cap: "h6-01", actor: "Administración", titulo: "Cambiar el estado", texto: "El estado se cambia en la misma tabla.", a: [["look", 1], ["look", 2], ["pick", 3]], cu: "cu-08" },
  { cap: "h6-02", actor: "Sistema", titulo: "En mantenimiento", texto: "Queda guardado al instante.", a: [["look", 2], ["look", 3]], cu: "cu-08" },
  { cap: "h6-03", actor: "Administración", titulo: "Alguien intenta reservarlo", texto: "En Reservas, «Nueva reserva» ya no ofrece el gimnasio. Si se pulsa su casilla en la agenda, sale el aviso y no abre el formulario.", a: [["look", 1], ["click", 2], ["look", 3], ["look", 4]], cu: "cu-09" }
  ] },
{ id: "h7", titulo: "La ficha del salón social", perfil: "Administración", res: "PASA",
  resumen: "Marcela actualiza la descripción y las condiciones del salón. Después lo quita de reservas desde la vista de la ficha, y el cambio queda guardado al instante.",
  ficha: "Salón social · aforo 60",
  pasos: [
  { cap: "h7-01", actor: "Administración", titulo: "Editar la zona", texto: "Categoría, estado, tarifa, descripción y condiciones de uso. Al guardar sale «Datos guardados.».", a: [["look", 1], ["pick", 2], ["pick", 3], ["fill", 4], ["fill", 5], ["fill", 6], ["look", 8], ["click", 7]], cu: "cu-10" },
  { cap: "h7-02", actor: "Administración", titulo: "Fuera de reservas", texto: "En la vista de la ficha (sin editar) están el interruptor «Reservable», las condiciones con su botón «Guardar condiciones» y, más abajo, el aforo y los horarios con «Guardar disponibilidad».", a: [["look", 1], ["click", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-11" },
  { cap: "h7-03", actor: "Sistema", titulo: "Guardado al instante", texto: "El interruptor guarda solo: el salón queda «No reservable», la tabla de datos dice «No» y abajo sale «Cambios guardados.». Para volver a ofrecerlo, se enciende otra vez.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-11" }
  ] },
{ id: "h8", titulo: "El mantenimiento mensual del ascensor", perfil: "Administración", res: "PASA",
  resumen: "Schindler hace la revisión del ascensor de la torre 1 cada mes. Marcela la programa con su contrato y le pone responsables.",
  ficha: "Ascensor torre 1 · mensual · contrato SCH-77812 · $2.150.000",
  pasos: [
  { cap: "s03-mantenimiento", actor: "Administración", titulo: "Mantenimiento", texto: "Gestión Operativa → Mantenimientos. Dos pestañas: la programación (lo que se repite) y las intervenciones (cada trabajo hecho o por hacer).", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8]], cu: "cu-12" },
  { cap: "h8-01", actor: "Administración", titulo: "La fila de programación", texto: "Activo, título, contrato, costo y tablero donde caerán las tareas. Más a la derecha, la periodicidad (Mensual) y la primera fecha (15 de diciembre). Enter guarda.", a: [["pick", 1], ["pick", 2], ["fill", 3], ["look", 4], ["pick", 5], ["fill", 6], ["pick", 7], ["look", 11]], cu: "cu-12" },
  { cap: "h8-02", actor: "Sistema", titulo: "Creada", texto: "La programación queda en la tabla. Con el expansor se abre el formulario completo.", a: [["look", 1], ["click", 5]], cu: "cu-12" },
  { cap: "h8-03", actor: "Administración", titulo: "El formulario completo", texto: "Aquí se agrega el detalle de lo que debe hacerse en cada visita.", a: [["look", 1], ["fill", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8]], cu: "cu-13" },
  { cap: "h8-04", actor: "Administración", titulo: "Responsables y anticipación", texto: "Quién recibe las tareas, con cuánta anticipación se crean y si se avisa por correo.", a: [["fill", 1], ["click", 2], ["click", 3], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-13" },
  { cap: "h8-05", actor: "Sistema", titulo: "Guardada", texto: "El formulario se cierra y arriba sale «Programación actualizada.». Al volver a abrirla, ahí están los responsables marcados y la anticipación escogida.", a: [["look", 1], ["look", 2]], cu: "cu-13" }
  ] },
{ id: "h9", titulo: "Dónde se ve lo programado", perfil: "Administración", res: "PASA",
  resumen: "La programación del ascensor se ve en tarjetas y en el calendario. El sistema crea la tarea del 15 de diciembre en Tareas.",
  ficha: "Tarjetas · Calendario · la tarea del 15",
  pasos: [
  { cap: "h9-01", actor: "Sistema", titulo: "Tarjetas", texto: "Cada programación en una tarjeta, con su próxima fecha.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-14" },
  { cap: "h9-02", actor: "Sistema", titulo: "Calendario", texto: "Cada programación se pinta en sus fechas. La visita del 15, cuya tarea ya se creó, sigue en el calendario hasta registrarla (si la fecha ya pasó, sale en rojo). Clic en una visita para registrar que se hizo.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-14" },
  { cap: "h9-03", actor: "Sistema", titulo: "La tarea que llega", texto: "Un proceso automático crea la tarea en el tablero escogido. Dice que viene de Mantenimiento, queda ligada al ascensor y su lista de estados es la de su tablero.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-15" }
  ] },
{ id: "h10", titulo: "Schindler vino el 15", perfil: "Administración", res: "PASA",
  resumen: "El técnico de Schindler hizo la revisión. Marcela la registra desde la visita del calendario; el sistema deja la intervención completada y cierra la tarea de esa visita.",
  ficha: "MNT-2026-0007 · T-2026-0025",
  pasos: [
  { cap: "h9-02", actor: "Administración", titulo: "Desde el calendario", texto: "La visita del 15 está en el calendario. Clic en ella para registrar lo que se hizo.", a: [["click", 2]], cu: "cu-16" },
  { cap: "h10-01", actor: "Administración", titulo: "Registrar ejecución", texto: "Fecha y detalle del trabajo. Al registrar, queda como intervención completada y se cierra la tarea de esa visita; las fotos o la factura se suben en los documentos de la tarea.", a: [["look", 1], ["look", 2], ["fill", 3], ["fill", 4], ["look", 5], ["click", 6]], cu: "cu-16" },
  { cap: "h10-02", actor: "Sistema", titulo: "Completada y ligada", texto: "Arriba sale «Ejecución registrada; la tarea de la visita quedó completada.». La intervención queda «Completada» y ligada a la tarea de la visita (columna Tarea, a la derecha). La visita sale del calendario.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-16" },
  { cap: "h10-03", actor: "Sistema", titulo: "La tarea, cerrada", texto: "La tarea de la visita quedó «Completada», con el motivo de cierre «Resuelta satisfactoriamente» en su historial. No se creó ninguna tarea nueva.", a: [["look", 1], ["look", 3], ["look", 4]], cu: "cu-16" }
  ] },
{ id: "h11", titulo: "La puerta del ascensor", perfil: "Administración", res: "PASA",
  resumen: "La puerta del ascensor de la torre 1 no cierra bien en el piso 3. Marcela abre una correctiva, sigue el trabajo en la bitácora y la cierra.",
  ficha: "MNT-2026-0009 · Correctivo · Alta",
  pasos: [
  { cap: "h11-01", actor: "Administración", titulo: "La intervención", texto: "Activo o zona, preventivo o correctivo, título, prioridad y fecha. Enter guarda.", a: [["pick", 1], ["pick", 2], ["fill", 3], ["pick", 4], ["fill", 5], ["look", 6]], cu: "cu-17" },
  { cap: "h11-02", actor: "Sistema", titulo: "Creada con su tarea", texto: "Nace «Programada», arriba sale «Intervención creada con su tarea vinculada.» y su tarea queda en Tareas: T-2026-0027 (columna Tarea: corre la tabla a la derecha para verla).", a: [["look", 1], ["look", 2], ["look", 3], ["click", 5]], cu: "cu-17" },
  { cap: "h11-03", actor: "Administración", titulo: "La ficha", texto: "Estado, prioridad, proveedor y la bitácora. Cada entrada dice quién la escribió y cuándo.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8]], cu: "cu-18" },
  { cap: "h11-04", actor: "Administración", titulo: "La bitácora", texto: "Cada cambio de estado queda escrito en la bitácora («Programada → En ejecución») y arriba de la ficha sale el aviso. Aquí se anota cómo va el trabajo.", a: [["look", 1], ["look", 2], ["fill", 3], ["pick", 4], ["click", 5], ["click", 6]], cu: "cu-18" },
  { cap: "h11-05", actor: "Administración", titulo: "Cerrar", texto: "Fecha, nota de cierre y, si se quiere, el estado en que queda el activo. El ascensor ya estaba «Operativo»: se deja igual.", a: [["look", 1], ["fill", 2], ["fill", 3], ["click", 4], ["pick", 5], ["click", 6]], cu: "cu-18" },
  { cap: "h11-06", actor: "Sistema", titulo: "Completada", texto: "Queda «Completada» con su nota y sale «Intervención cerrada.». Su tarea T-2026-0027 también se cierra en Tareas, como Completada.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-18" }
  ] },
{ id: "h12", titulo: "La demarcación ya no hace falta", perfil: "Administración", res: "PASA",
  resumen: "La demarcación de los parqueaderos quedó incluida en el contrato de pintura general. Marcela cancela la intervención con su motivo.",
  ficha: "MNT-2026-0010 · Cancelada",
  pasos: [
  { cap: "h12-01", actor: "Administración", titulo: "Cancelar", texto: "Pide el motivo, que queda en la bitácora.", a: [["look", 1], ["fill", 2], ["click", 3], ["look", 4]], cu: "cu-19" },
  { cap: "h12-02", actor: "Sistema", titulo: "Cancelada", texto: "Queda «Cancelada» con el motivo en la bitácora, y el aviso dice «Intervención cancelada.». Su tarea T-2026-0028 también pasa a Cancelada en Tareas.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-19" }
  ] },
{ id: "h13", titulo: "El portero reporta un daño", perfil: "Portería", res: "PASA",
  resumen: "En la noche la motobomba 1 gotea. El portero lo anota en la minuta. La primera vez la ventana le avisa que las tareas de seguimiento están apagadas; el administrador las enciende y la segunda novedad sí llega a Mantenimiento.",
  ficha: "Portería → MNT-2026-0005",
  pasos: [
  { cap: "h13-01", actor: "Portería", titulo: "La novedad", texto: "Portería → Minuta → «Registrar novedad»: tipo Daño, el equipo y qué pasó. En vez de la casilla «Generar tarea de seguimiento», la ventana avisa que esas tareas están apagadas y dónde se activan.", a: [["pick", 1], ["pick", 2], ["pick", 3], ["fill", 4], ["look", 5], ["click", 6]], cu: "cu-20" },
  { cap: "h13-02", actor: "Sistema", titulo: "Solo en la minuta", texto: "La novedad queda solo en la minuta: con la opción apagada no se crea nada en Mantenimiento, tal como avisó la ventana.", a: [["look", 1], ["look", 2]], cu: "cu-20" },
  { cap: "h13-03", actor: "Administración", titulo: "La configuración", texto: "Portería → Configuración: activar «Generar tarea automática desde novedad» y guardar.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-20" },
  { cap: "h13-04", actor: "Portería", titulo: "Otra vez", texto: "El portero registra la misma novedad con el formulario del primer paso (Daño, la motobomba y qué pasó). Con la opción encendida, ahora la novedad muestra su «Tarea».", a: [["look", 1], ["look", 2]], cu: "cu-20" },
  { cap: "h13-05", actor: "Sistema", titulo: "La correctiva", texto: "En Mantenimiento nace MNT-2026-0005, correctiva, prioridad Alta, con su tarea y «Origen: Portería». Ojo: sin fecha programada.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-20" }
  ] },
{ id: "h14", titulo: "Todo lo de la motobomba", perfil: "Administración", res: "PASA",
  resumen: "Marcela abre la ficha de la motobomba 1 para ver sus tareas, mantenimientos y su historia.",
  ficha: "Motobomba 1 · Tareas y mant. · Historial",
  pasos: [
  { cap: "h14-01", actor: "Sistema", titulo: "Tareas y mantenimientos", texto: "La correctiva del portero y su tarea.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-21" },
  { cap: "h14-02", actor: "Sistema", titulo: "Historial", texto: "Tareas, mantenimientos y siniestros del equipo, del más reciente al más antiguo.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-21" }
  ] },
{ id: "h15", titulo: "Hablarlo en un canal", perfil: "Administración", res: "PASA",
  resumen: "Desde la ficha de la motobomba, Marcela abre un canal del caso y desde ahí programa una revisión trimestral del sello.",
  ficha: "Canal PD-22-04817 · trimestral desde el 10 ene 2027",
  pasos: [
  { cap: "h15-01", actor: "Administración", titulo: "El canal del equipo", texto: "El botón de Canales en la ficha abre el canal del equipo o lo crea, ya anclado a él.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-22" },
  { cap: "h15-02", actor: "Administración", titulo: "Acciones", texto: "Desde el canal se crean tareas, se programa mantenimiento o se guarda en el expediente.", a: [["look", 1], ["click", 2], ["click", 3], ["look", 4]], cu: "cu-22" },
  { cap: "h15-03", actor: "Administración", titulo: "Programar", texto: "Título, periodicidad, próxima fecha y detalle.", a: [["look", 1], ["fill", 2], ["pick", 3], ["fill", 4], ["fill", 5], ["click", 6]], cu: "cu-22" },
  { cap: "h15-04", actor: "Sistema", titulo: "Queda en el canal", texto: "El canal deja constancia, y la programación aparece en Mantenimiento.", a: [["look", 1], ["look", 2], ["fill", 3]], cu: "cu-22" }
  ] },
{ id: "h16", titulo: "El informe para el consejo", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela genera el reporte de intervenciones de noviembre y diciembre para el consejo. Las cifras cuadran, pero el resultado sale como texto técnico.",
  ficha: "Reportes · Intervenciones del periodo",
  pasos: [
  { cap: "h16-01", actor: "Administración", titulo: "El reporte", texto: "Reportes e Indicadores → Mantenimiento → «Intervenciones del periodo» → «Generar».", a: [["look", 1], ["fill", 2], ["fill", 3], ["click", 4]], cu: "cu-23" },
  { cap: "h16-02", actor: "Sistema", titulo: "El resultado", texto: "Cuenta 5 intervenciones: 3 preventivas y 2 correctivas (las canceladas no cuentan), y cuántas tuvo cada activo. Ojo: el resultado todavía sale como texto técnico (JSON).", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-23" }
  ] }
];
