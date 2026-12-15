/* Historias del simulador de Canales. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/canales/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "Los turnos de portería", perfil: "Administración", res: "PASA",
  resumen: "Marcela abre un canal de tema con Laura, del consejo, para coordinar los turnos de vigilancia de diciembre.",
  ficha: "Canal Tema · Portería y vigilancia",
  pasos: [
  { cap: "s01-canales", actor: "Administración", titulo: "La pantalla", texto: "Inicio → Canales. A la izquierda los canales por grupos; en el centro la conversación; a la derecha lo que hacen los agentes de IA.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 5], ["look", 9], ["look", 12]], cu: "cu-01" },
  { cap: "h1-01", actor: "Administración", titulo: "Un canal de tema", texto: "Se escoge la clase de canal, se le pone nombre y se marcan los compañeros del equipo que entran.", a: [["look", 1], ["look", 2], ["look", 3], ["fill", 4], ["click", 5], ["look", 6], ["look", 7]], cu: "cu-02" },
  { cap: "h1-02", actor: "Administración", titulo: "Crear", texto: "Laura queda marcada. En un canal de tema no entran residentes ni proveedores (regla de privacidad).", a: [["look", 1], ["look", 3], ["click", 4]], cu: "cu-02" },
  { cap: "h1-03", actor: "Sistema", titulo: "Creado", texto: "El canal queda en la lista con sus miembros y el aviso «Canal creado». Marcela escribe el primer mensaje.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["fill", 5], ["click", 6]], cu: "cu-02" },
  { cap: "h1-04", actor: "Sistema", titulo: "Sin leer", texto: "Laura contesta. En la lista el canal muestra cuántos mensajes no ha leído Marcela, el último mensaje y la hora.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-03" },
  { cap: "h1-05", actor: "Administración", titulo: "La conversación", texto: "Al abrir el canal el contador se borra. Los mensajes propios van a la derecha y los de los demás a la izquierda, con su nombre.", a: [["look", 1], ["look", 2], ["look", 3], ["fill", 5]], cu: "cu-03" }
  ] },
{ id: "h2", titulo: "¿Y si invito al vigilante?", perfil: "Administración", res: "PASA",
  resumen: "Marcela intenta invitar a alguien de afuera al canal de portería. El sistema no lo deja: los externos solo entran a su caso.",
  ficha: "Invitar · regla de privacidad",
  pasos: [
  { cap: "h2-01", actor: "Administración", titulo: "Invitar", texto: "«Invitar» abre dos opciones: equipo interno o externo. Aquí todo el equipo ya está en el canal.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-04" },
  { cap: "h2-02", actor: "Sistema", titulo: "La regla", texto: "Un residente o proveedor no puede entrar a un canal de tema: vería conversaciones que no son suyas. Solo entra a un canal de caso o inteligente, y solo a su registro.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-04" }
  ] },
{ id: "h3", titulo: "El cobro doble de Natalia", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Natalia Ruiz reclamó que le cobraron dos veces la cuota de noviembre. Marcela abre el canal del caso desde el PQRSD y lo trabaja con Laura.",
  ficha: "PQRSD-2026-0011 · Reclamo",
  pasos: [
  { cap: "h3-01", actor: "Administración", titulo: "Desde el PQRSD", texto: "En la ficha del PQRSD, el botón «Canal» abre su canal de caso; si no existe, lo crea.", a: [["look", 2], ["look", 3], ["click", 1]], cu: "cu-06" },
  { cap: "h3-02", actor: "Administración", titulo: "Canal de caso", texto: "El canal ya viene anclado al PQRSD. Se marca a Laura y se crea.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4], ["look", 6], ["click", 7]], cu: "cu-06" },
  { cap: "h3-03", actor: "Sistema", titulo: "Anclado", texto: "El canal muestra de qué registro es. Un clic en la fuente abre el PQRSD.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-06" },
  { cap: "h3-04", actor: "Administración", titulo: "Se mueve el PQRSD", texto: "En el PQRSD, Marcela lo pasa a «En gestión» y asigna a Laura como responsable.", a: [["click", 2], ["click", 3]], cu: "cu-07" },
  { cap: "h3-05", actor: "Sistema", titulo: "El canal se entera", texto: "Sin escribir nada, el canal anota el cambio de estado y el responsable.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-07" }
  ] },
{ id: "h4", titulo: "La tarea para Laura", perfil: "Administración", res: "PASA",
  resumen: "Desde el canal del cobro doble, Marcela le crea a Laura la tarea de revisar el extracto, ligada al PQRSD.",
  ficha: "T-2026-0034 · vence 18 dic",
  pasos: [
  { cap: "h4-01", actor: "Administración", titulo: "Acciones", texto: "El botón «+» al lado de la caja de mensaje abre las acciones del canal.", a: [["click", 1], ["click", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-08" },
  { cap: "h4-02", actor: "Administración", titulo: "La tarea", texto: "La tarea queda ligada al PQRSD del canal. Título, responsable y fecha de vencimiento.", a: [["look", 1], ["fill", 2], ["pick", 3], ["fill", 4], ["click", 5]], cu: "cu-08" },
  { cap: "h4-03", actor: "Sistema", titulo: "Creada", texto: "El canal anota la tarea con su código. La tarea aparece en Tareas con el PQRSD como origen.", a: [["look", 1], ["look", 3]], cu: "cu-08" }
  ] },
{ id: "h5", titulo: "La motobomba que suena raro", perfil: "Administración", res: "PASA",
  resumen: "En el canal de la motobomba 1, Marcela programa la revisión trimestral, guarda la conversación en el expediente y pide un resumen a la IA.",
  ficha: "PD-22-04817 · Motobomba de agua potable 1",
  pasos: [
  { cap: "h5-01", actor: "Administración", titulo: "Canal de un equipo", texto: "En el canal de un equipo, las acciones incluyen programar mantenimiento.", a: [["look", 4], ["click", 1], ["look", 2], ["look", 3]], cu: "cu-09" },
  { cap: "h5-02", actor: "Administración", titulo: "La programación", texto: "Título, cada cuánto, la próxima fecha y el detalle. El sistema creará cada visita en Tareas.", a: [["look", 1], ["fill", 2], ["pick", 3], ["fill", 4], ["fill", 5], ["click", 6]], cu: "cu-09" },
  { cap: "h5-03", actor: "Sistema", titulo: "Programada", texto: "El canal anota el mantenimiento programado.", a: [["look", 1]], cu: "cu-09" },
  { cap: "h5-04", actor: "Sistema", titulo: "En el expediente", texto: "«Guardar en el expediente» deja la conversación en PDF en el expediente del equipo, y el canal lo anota.", a: [["look", 1]], cu: "cu-10" },
  { cap: "h5-05", actor: "Sistema", titulo: "Resumen con IA", texto: "Marcela escribe que la bomba arrancó con un ruido metálico y pide el resumen. La IA lo deja en el canal en unos segundos.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-11" }
  ] },
{ id: "h6", titulo: "Todo lo de seguridad en un solo canal", perfil: "Administración", res: "PASA",
  resumen: "Marcela crea un canal inteligente con los PQRSD de Seguridad. Cada solicitud tiene su hilo y las nuevas entran solas.",
  ficha: "Canal inteligente · PQRSD de Seguridad",
  pasos: [
  { cap: "h6-01", actor: "Administración", titulo: "Canal inteligente", texto: "La fuente es una consulta: PQRSD con categoría Seguridad. Se pueden sumar más filtros.", a: [["look", 1], ["fill", 2], ["look", 3], ["pick", 4], ["pick", 5], ["look", 6], ["look", 7], ["click", 8], ["click", 9]], cu: "cu-12" },
  { cap: "h6-02", actor: "Sistema", titulo: "Los registros", texto: "El canal trae las dos solicitudes de Seguridad, cada una con su hilo, y una conversación general.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["click", 8], ["look", 9]], cu: "cu-12" },
  { cap: "h6-03", actor: "Administración", titulo: "Un hilo por registro", texto: "Al escoger un registro, lo que se escriba queda en su hilo. La barra dice en qué hilo se está.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["fill", 6]], cu: "cu-13" },
  { cap: "h6-04", actor: "Sistema", titulo: "Sin leer en otro hilo", texto: "Laura escribe en el hilo de la PQRSD-2026-0022. Ese registro muestra un punto de mensajes sin leer.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-14" },
  { cap: "h6-05", actor: "Administración", titulo: "El mensaje de Laura", texto: "Al abrir el hilo se ve lo que escribió Laura.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-14" },
  { cap: "h6-06", actor: "Sistema", titulo: "Entra solo", texto: "Llega una queja nueva de Seguridad (el citófono de la torre 3). Sin hacer nada, aparece en el canal.", a: [["look", 1], ["look", 2]], cu: "cu-15" },
  { cap: "h6-07", actor: "Administración", titulo: "Por estado", texto: "Los botones filtran los registros por estado. Ninguno está «En curso» todavía.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-16" }
  ] },
{ id: "h7", titulo: "Natalia entra a su caso", perfil: "Administración", res: "PASA",
  resumen: "Marcela invita a Natalia, la residente del cobro doble, con un enlace personal. Ella responde desde el celular y, al cerrar el tema, Marcela la saca del canal.",
  ficha: "PQRSD-2026-0011 · enlace personal",
  pasos: [
  { cap: "h7-01", actor: "Administración", titulo: "Invitar a la residente", texto: "En un canal de caso, «Invitar → Externo» propone a quien radicó el PQRSD.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-17" },
  { cap: "h7-02", actor: "Sistema", titulo: "El enlace", texto: "Sale un enlace personal que dura 30 días. Se copia y se le manda a Natalia por el medio que se quiera.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-17" },
  { cap: "h7-03", actor: "Residente", titulo: "Lo que ve Natalia", texto: "En el celular, sin usuario ni contraseña, Natalia ve solo su caso: los mensajes del equipo y los cambios de estado.", a: [["look", 1], ["look", 2], ["look", 3], ["fill", 4], ["click", 5]], cu: "cu-18" },
  { cap: "h7-04", actor: "Residente", titulo: "Responde", texto: "Su respuesta queda en la conversación.", a: [["look", 1]], cu: "cu-18" },
  { cap: "h7-05", actor: "Sistema", titulo: "Llega al canal", texto: "El equipo ve el mensaje de Natalia, marcado como residente y con la vía por la que entró.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-18" },
  { cap: "h7-06", actor: "Administración", titulo: "Sus opciones", texto: "Un clic en el avatar de Natalia muestra cómo entra y deja darle un enlace nuevo o quitarla del canal.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-19" },
  { cap: "h7-07", actor: "Administración", titulo: "Confirmar", texto: "Deja de recibir y su enlace ya no abre; sus mensajes quedan en el historial.", a: [["look", 1], ["click", 2]], cu: "cu-19" },
  { cap: "h7-08", actor: "Sistema", titulo: "Fuera", texto: "El canal anota la salida y vuelve a dos miembros.", a: [["look", 1], ["look", 2]], cu: "cu-19" },
  { cap: "h7-09", actor: "Residente", titulo: "El enlace ya no abre", texto: "Si Natalia vuelve a abrir el enlace, ve que ya no es válido.", a: [["look", 1]], cu: "cu-19" }
  ] },
{ id: "h8", titulo: "El portón que no cierra", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "El portón de la torre 2 se queda abierto. Marcela abre el canal del contrato de Portones Automáticos del Valle e invita al proveedor por WhatsApp.",
  ficha: "Contrato PAV-2026-3 · proveedor por WhatsApp",
  pasos: [
  { cap: "h8-01", actor: "Administración", titulo: "Desde el contrato", texto: "En la ficha del contrato, el botón «Canal» abre su canal de caso.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-20" },
  { cap: "h8-02", actor: "Administración", titulo: "Canal del contrato", texto: "El canal queda anclado al contrato.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-20" },
  { cap: "h8-03", actor: "Sistema", titulo: "Falta ligar al proveedor", texto: "El contratista estaba escrito a mano: el canal no encuentra a quién invitar. Hay que escogerlo en Terceros desde la ficha del contrato y guardar.", a: [["look", 1]], cu: "cu-20" },
  { cap: "h8-04", actor: "Administración", titulo: "Ahora sí", texto: "Con el contratista ligado a Terceros, el canal lo propone con su teléfono.", a: [["look", 1], ["click", 2]], cu: "cu-20" },
  { cap: "h8-05", actor: "Sistema", titulo: "Dentro", texto: "El canal anota que el proveedor entró por WhatsApp, acotado a su contrato.", a: [["look", 1], ["look", 2]], cu: "cu-20" },
  { cap: "h8-06", actor: "Administración", titulo: "El mensaje no sale", texto: "Marcela escribe al proveedor. Como la copropiedad de prueba no tiene una línea de WhatsApp conectada, el mensaje avisa que no llegó.", a: [["look", 1], ["look", 2]], cu: "cu-20" },
  { cap: "h8-07", actor: "Proveedor", titulo: "Respuesta por WhatsApp", texto: "Cuando hay línea, lo que el proveedor contesta por WhatsApp entra al canal (aquí se simuló).", a: [["look", 1], ["look", 2]], cu: "cu-20" }
  ] },
{ id: "h9", titulo: "Lo que pasó ayer", perfil: "Sistema", res: "PASA",
  resumen: "Cada día el sistema deja en el canal un resumen corto de lo que pasó, para quien no alcanzó a leer todo.",
  ficha: "Resumen del canal",
  pasos: [
  { cap: "h9-01", actor: "Sistema", titulo: "Resumen del día", texto: "El resumen diario cuenta mensajes y avisos desde el último resumen. El de la IA (historia 5), pedido a mano, va más al detalle.", a: [["look", 1], ["look", 2]], cu: "cu-21" }
  ] },
{ id: "h10", titulo: "¿Dónde quedó el canal del portón?", perfil: "Administración", res: "PASA",
  resumen: "Con varios canales, Marcela busca por una palabra.",
  ficha: "Buscar canal",
  pasos: [
  { cap: "h10-01", actor: "Administración", titulo: "Buscar", texto: "El buscador filtra la lista mientras se escribe.", a: [["fill", 1], ["look", 2]], cu: "cu-05" }
  ] },
{ id: "h11", titulo: "¿Qué está haciendo la IA?", perfil: "Administración", res: "PASA",
  resumen: "La columna de la derecha muestra los agentes de IA y su última tarea.",
  ficha: "Agentes PROPIA",
  pasos: [
  { cap: "h11-01", actor: "Sistema", titulo: "Agentes", texto: "Cada tarjeta es un agente con su proveedor, su estado y su última tarea. Arriba, cuántos trabajan y en qué canal.", a: [["look", 1], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7]], cu: "cu-22" }
  ] },
{ id: "h12", titulo: "Ordenar los canales", perfil: "Administración", res: "PASA",
  resumen: "Marcela renombra el canal de seguridad, le ajusta los filtros, lo silencia, lo archiva y lo restaura.",
  ficha: "Más opciones",
  pasos: [
  { cap: "h12-01", actor: "Administración", titulo: "Más opciones", texto: "El botón de los tres puntos abre las opciones del canal.", a: [["click", 1], ["click", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-23" },
  { cap: "h12-02", actor: "Administración", titulo: "Nombre e ícono", texto: "Se cambia el nombre y se escoge un ícono.", a: [["fill", 1], ["click", 2], ["click", 3]], cu: "cu-23" },
  { cap: "h12-03", actor: "Sistema", titulo: "Renombrado", texto: "El canal anota el cambio de nombre.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-23" },
  { cap: "h12-04", actor: "Administración", titulo: "Editar filtros", texto: "Se suma un filtro: tipo Queja. Varios valores del mismo campo suman; campos distintos se cumplen a la vez.", a: [["look", 1], ["pick", 2], ["pick", 3], ["look", 4], ["click", 5]], cu: "cu-24" },
  { cap: "h12-05", actor: "Sistema", titulo: "Nueva lista", texto: "Ahora trae solo las quejas de seguridad, y el canal anota el cambio. Los hilos de cada registro se conservan.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-24" },
  { cap: "h12-06", actor: "Administración", titulo: "Silenciar", texto: "Un canal silenciado no cuenta mensajes sin leer. Muestra una campana tachada.", a: [["look", 1], ["look", 2]], cu: "cu-25" },
  { cap: "h12-07", actor: "Administración", titulo: "Archivar", texto: "Archivar deja el canal de solo lectura: nadie escribe y los externos ya no entran.", a: [["look", 1], ["click", 2]], cu: "cu-26" },
  { cap: "h12-08", actor: "Sistema", titulo: "Archivado", texto: "El canal pasa al grupo «Archivados», sin caja de mensaje ni «Invitar».", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-26" },
  { cap: "h12-09", actor: "Sistema", titulo: "Restaurado", texto: "Vuelve a su grupo y se puede escribir otra vez.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-26" },
  { cap: "h12-10", actor: "Administración", titulo: "Salir", texto: "Salir del canal deja de mostrarlo. Para volver, alguien del canal tiene que invitar de nuevo.", a: [["look", 1], ["look", 2]], cu: "cu-27" }
  ] },
{ id: "h13", titulo: "Llamar a Propia", perfil: "Administración", res: "PASA",
  resumen: "En el canal «Comité de administración», Marcela escribe @ y aparece la lista: Propia, la asistente, y sus compañeros del canal.",
  ficha: "Canal Tema · @Propia",
  pasos: [
  { cap: "h13-01", actor: "Administración", titulo: "La @", texto: "Al escribir @ se abre «Mencionar»: primero Propia y luego los integrantes del equipo que están en el canal. Flechas para moverse, Enter o Tab para escoger, Esc para cerrar.", a: [["look", 5], ["fill", 4], ["look", 1], ["click", 2], ["look", 3]], cu: "cu-28" }
  ] },
{ id: "h14", titulo: "¿Qué contratos vencen?", perfil: "Administración", res: "PASA",
  resumen: "Marcela le pregunta a Propia qué contratos terminan en los próximos dos meses.",
  ficha: "Contratos · por vencer",
  pasos: [
  { cap: "h14-01", actor: "Administración", titulo: "La pregunta", texto: "Con Propia escogida, Marcela escribe la pregunta y la envía. Lo que se le pregunta a Propia no sale a residentes ni proveedores.", a: [["fill", 1], ["click", 2]], cu: "cu-29" },
  { cap: "h14-02", actor: "Sistema", titulo: "Responde con datos", texto: "Propia consulta los contratos y responde en el canal: número, proveedor, fecha de fin, días que faltan y valor. Solo lo ve el equipo.", a: [["look", 1], ["look", 3], ["look", 4]], cu: "cu-29" }
  ] },
{ id: "h15", titulo: "Un resumen para el comité", perfil: "Administración", res: "PASA",
  resumen: "Antes del comité, Marcela le pide a Propia un resumen de datos de la copropiedad.",
  ficha: "Resumen de datos",
  pasos: [
  { cap: "h15-01", actor: "Sistema", titulo: "El resumen", texto: "Propia junta la ficha de la copropiedad, los contratos, los PQRSD y las tareas, y avisa lo que no cuadra (aquí, que los coeficientes no suman 100 %).", a: [["look", 1], ["look", 2]], cu: "cu-30" }
  ] },
{ id: "h16", titulo: "El apartamento T4-102", perfil: "Administración", res: "PASA",
  resumen: "Falta registrar el apartamento T4-102. Marcela se lo pide a Propia, revisa la propuesta y la confirma.",
  ficha: "Unidad T4-102 · creada desde el canal",
  pasos: [
  { cap: "h16-01", actor: "Sistema", titulo: "Propia trabaja", texto: "Marcela pide crear el apartamento. Mientras Propia revisa, la columna de agentes la muestra trabajando.", a: [["look", 1], ["look", 3]], cu: "cu-31" },
  { cap: "h16-02", actor: "Sistema", titulo: "La propuesta", texto: "Propia revisa que el número no exista y deja una tarjeta con los datos. Todavía no se ha creado nada.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-31" },
  { cap: "h16-03", actor: "Sistema", titulo: "Creada", texto: "Al confirmar, la unidad se crea. La tarjeta dice quién la confirmó y el canal lo anota.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-31" },
  { cap: "h16-04", actor: "Administración", titulo: "En Unidades", texto: "El enlace lleva a Unidades: ahí está la T4-102 con su coeficiente.", a: [["look", 1], ["look", 3]], cu: "cu-31" }
  ] },
{ id: "h17", titulo: "La queja por ruido", perfil: "Administración", res: "PASA",
  resumen: "El residente de la T4-102 se queja del ruido del vecino de arriba. Marcela radica la queja desde el canal con Propia.",
  ficha: "PQRSD-2026-0026 · Queja de convivencia",
  pasos: [
  { cap: "h17-01", actor: "Sistema", titulo: "La propuesta", texto: "Propia escoge el tipo, la categoría y la unidad, redacta la descripción y deja la tarjeta.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["click", 7]], cu: "cu-32" },
  { cap: "h17-02", actor: "Sistema", titulo: "Radicada", texto: "Al confirmar, el PQRSD queda radicado con su número y empieza a correr el plazo. El canal lo anota.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-32" },
  { cap: "h17-03", actor: "Administración", titulo: "En PQRSD", texto: "El enlace abre la ficha del PQRSD: recibido, con la unidad y la descripción. El medio de recibido queda en «Otro».", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-32" }
  ] },
{ id: "h18", titulo: "Una tarea con Propia", perfil: "Administración", res: "PASA",
  resumen: "Marcela le pide a Propia una tarea para Laura con fecha de vencimiento. Después pide otra sin datos y decide no crearla.",
  ficha: "T-2026-0036 · vence 19 dic",
  pasos: [
  { cap: "h18-01", actor: "Sistema", titulo: "La propuesta", texto: "Propia arma la tarea con título, detalle, responsable y vencimiento; el radicado de la queja va en el detalle.", a: [["look", 2], ["look", 3], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-33" },
  { cap: "h18-02", actor: "Sistema", titulo: "Creada", texto: "La tarea queda creada en este canal, a nombre de Laura.", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-33" },
  { cap: "h18-03", actor: "Sistema", titulo: "Otra propuesta", texto: "Marcela pide otra tarea sin decir responsable ni fecha. Propia lo advierte y Marcela decide no crearla.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-33" },
  { cap: "h18-04", actor: "Sistema", titulo: "Descartada", texto: "La tarjeta queda descartada y no se crea nada. Ya no se puede confirmar.", a: [["look", 1], ["look", 2]], cu: "cu-33" }
  ] },
{ id: "h19", titulo: "¿Cómo va el caso de Natalia?", perfil: "Administración", res: "PASA",
  resumen: "En el canal del cobro doble, Marcela le pregunta a Propia por el caso y luego le pide responderlo.",
  ficha: "PQRSD-2026-0011 · consulta",
  pasos: [
  { cap: "h19-01", actor: "Sistema", titulo: "El caso del canal", texto: "Propia lee el PQRSD del canal: estado, responsable, plazo, respuesta y tareas ligadas.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-34" },
  { cap: "h19-02", actor: "Sistema", titulo: "Lo que no hace", texto: "Propia no responde ni cierra PQRSD: eso se hace en su módulo. Lo dice y ofrece lo que sí puede hacer.", a: [["look", 1], ["look", 2]], cu: "cu-34" }
  ] },
{ id: "h20", titulo: "Avisarle a Laura", perfil: "Administración", res: "PASA",
  resumen: "Marcela menciona a Laura para que sepa que le quedó la tarea del ruido.",
  ficha: "@mención",
  pasos: [
  { cap: "h20-01", actor: "Administración", titulo: "Buscar a Laura", texto: "Al escribir «@lau» la lista se filtra.", a: [["fill", 1], ["look", 2], ["click", 3]], cu: "cu-35" },
  { cap: "h20-02", actor: "Sistema", titulo: "La mención", texto: "El nombre queda resaltado y Laura recibe un aviso (en la campana y por correo). Quien escribe no se avisa a sí mismo.", a: [["look", 1], ["look", 2]], cu: "cu-35" }
  ] }
];
