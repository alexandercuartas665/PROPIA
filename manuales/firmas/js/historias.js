/* Historias del simulador de Firmas. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/canales/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "El otrosí del contrato de aseo", perfil: "Administración", res: "PASA",
  resumen: "Marcela sube el otrosí del aseo y lo manda a firmar a ella misma y a Patricia, la representante de la empresa, que no tiene usuario en Propia.",
  ficha: "FIR-2026-0001 · Contrato · en paralelo",
  pasos: [
  { cap: "s01-vacio", actor: "Administración", titulo: "La pantalla", texto: "Documentos → Firmas. Dos pestañas: lo que te toca firmar y todas las solicitudes. Arriba, los indicadores.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5], ["look", 7]], cu: "cu-01" },
  { cap: "s02-porfirmar-vacio", actor: "Sistema", titulo: "Nada por firmar", texto: "La pestaña «Por firmar» muestra solo los documentos que esperan tu firma. Todavía está vacía.", a: [["click", 1], ["look", 2]], cu: "cu-02" },
  { cap: "h1-01", actor: "Administración", titulo: "El formulario", texto: "Documento, título, tipo, firmantes, orden, método, cuántos días tienen para firmar y un mensaje.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 9], ["look", 10], ["look", 11], ["look", 12], ["click", 13]], cu: "cu-08" },
  { cap: "h1-02", actor: "Sistema", titulo: "Sin documento", texto: "Si no hay PDF, no deja crear.", a: [["look", 1]], cu: "cu-09" },
  { cap: "h1-03", actor: "Sistema", titulo: "Un Word no sirve", texto: "Marcela arrastra por error un archivo de Word. Solo se aceptan PDF de hasta 20 MB.", a: [["look", 1], ["look", 2]], cu: "cu-10" },
  { cap: "h1-05", actor: "Sistema", titulo: "El correo de Patricia", texto: "Al externo le llega el enlace por correo. Si el correo está mal escrito, no deja crear.", a: [["fill", 1], ["look", 2]], cu: "cu-11" },
  { cap: "h1-04", actor: "Administración", titulo: "Todo listo", texto: "El otrosí subido; Marcela y Patricia como firmantes, en paralelo (a la vez), con código por correo y 10 días para firmar.", a: [["look", 1], ["fill", 2], ["pick", 3], ["look", 4], ["fill", 5], ["pick", 6], ["pick", 7], ["pick", 8], ["fill", 9], ["fill", 10], ["click", 11]], cu: "cu-08" },
  { cap: "h1-06", actor: "Sistema", titulo: "La solicitud", texto: "Queda creada con su código FIR. El resumen muestra el avance, los datos y el mensaje.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 9], ["look", 10], ["look", 12]], cu: "cu-22" },
  { cap: "h1-07", actor: "Administración", titulo: "Los firmantes", texto: "Cada firmante con su rol, método y correo. Al externo se le puede copiar o reenviar el enlace.", a: [["look", 1], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["click", 2]], cu: "cu-23" }
  ] },
{ id: "h2", titulo: "Marcela firma con código", perfil: "Administración", res: "PASA",
  resumen: "Marcela lee el otrosí, dibuja su firma, pide el código al correo y firma. La primera vez escribe mal el código.",
  ficha: "FIR-2026-0001 · firma con código",
  pasos: [
  { cap: "h2-01", actor: "Administración", titulo: "La ventana de firma", texto: "A la izquierda el documento; a la derecha los datos, la casilla de lectura, la firma y el código.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4], ["look", 5], ["look", 6], ["fill", 7], ["click", 8], ["look", 9], ["look", 10]], cu: "cu-16" },
  { cap: "h2-03", actor: "Sistema", titulo: "Código equivocado", texto: "Marcela escribe un código que no es. El sistema no firma y dice «Código incorrecto». Puede pedir otro con «Reenviar».", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-17" },
  { cap: "h2-02", actor: "Administración", titulo: "Firmar", texto: "Con la casilla marcada, la firma dibujada y el código bueno, «Firmar documento» se habilita.", a: [["look", 1], ["look", 2], ["look", 3], ["fill", 4], ["click", 5]], cu: "cu-16" },
  { cap: "h2-04", actor: "Sistema", titulo: "Firmó", texto: "La solicitud pasa a «En proceso», 1 de 2. Falta Patricia.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 6]], cu: "cu-16" },
  { cap: "h2-05", actor: "Sistema", titulo: "Quedó registrado", texto: "Junto a Marcela queda la fecha, la hora y la dirección IP de la firma.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-16" }
  ] },
{ id: "h3", titulo: "Patricia firma desde el enlace", perfil: "Externo", res: "PASA",
  resumen: "Patricia no tiene usuario: firma desde el enlace que le llega al correo. Escribe su firma en letra manuscrita.",
  ficha: "FIR-2026-0001 · enlace público",
  pasos: [
  { cap: "h3-01", actor: "Sistema", titulo: "Copiar el enlace", texto: "Si el navegador no deja copiar, el enlace aparece en un aviso para copiarlo a mano. Es largo, pero se parte dentro del recuadro.", a: [["click", 1], ["look", 2]], cu: "cu-29" },
  { cap: "h3-02", actor: "Externo", titulo: "Lo que ve Patricia", texto: "Una página de la copropiedad con el documento, quién lo pide, su rol, el método y el mensaje. Nada más de Propia.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-31" },
  { cap: "h3-03", actor: "Externo", titulo: "Firmar sin usuario", texto: "La misma ventana de firma, sin «Firma guardada» porque no tiene perfil.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4], ["click", 5], ["click", 6], ["look", 7]], cu: "cu-31" },
  { cap: "h3-04", actor: "Externo", titulo: "Firma escrita", texto: "Patricia escribe su nombre y escoge la letra «manuscrita». El código le llega a su correo.", a: [["fill", 3], ["click", 4], ["look", 5], ["fill", 6], ["click", 7]], cu: "cu-31" },
  { cap: "h3-05", actor: "Sistema", titulo: "Documento firmado", texto: "Firmaron las dos: Patricia ve la evidencia y puede descargar el PDF firmado. Si vuelve a abrir el enlace, ve esta misma página.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-31" }
  ] },
{ id: "h4", titulo: "La circular de la piscina", perfil: "Administración", res: "PASA",
  resumen: "La circular la firman en orden: primero Laura, del consejo, y después Marcela. En el camino se suma el revisor fiscal.",
  ficha: "FIR-2026-0002 · Comunicado · secuencial",
  pasos: [
  { cap: "h4-01", actor: "Administración", titulo: "En orden", texto: "«Secuencial» manda la firma a uno por vez, en el orden de la lista: Laura primero, Marcela después.", a: [["pick", 1], ["look", 2], ["look", 3], ["pick", 4], ["fill", 6]], cu: "cu-13" },
  { cap: "h4-01b", actor: "Administración", titulo: "Cambiar el orden", texto: "En secuencial cada fila tiene flechas: ↓ baja al firmante y ↑ lo sube. Así se corrige el orden sin volver a escoger a las personas.", a: [["look", 1], ["look", 2]], cu: "cu-13" },
  { cap: "h4-02", actor: "Sistema", titulo: "Repetida", texto: "Marcela agrega por error a Laura otra vez. No deja crear: una persona no puede firmar dos veces. Se quita con la ×.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-12" },
  { cap: "h4-03", actor: "Sistema", titulo: "Creada", texto: "La solicitud queda en orden secuencial con 5 días. Las flechas pasan a la solicitud anterior o siguiente.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-13" },
  { cap: "h4-04", actor: "Sistema", titulo: "Esperar el turno", texto: "Le toca a Laura. Marcela espera: todavía no puede firmar.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-21" },
  { cap: "h4-05", actor: "Administración", titulo: "Recordar", texto: "«Recordar a pendientes» le avisa de nuevo a quien le toca.", a: [["click", 2], ["look", 1]], cu: "cu-24" },
  { cap: "h4-06", actor: "Administración", titulo: "Sumar al revisor", texto: "Con la solicitud en curso, Marcela agrega al revisor fiscal como externo.", a: [["look", 1], ["click", 2], ["fill", 3], ["fill", 4], ["pick", 5], ["click", 6]], cu: "cu-25" },
  { cap: "h4-07", actor: "Sistema", titulo: "Firmante 3", texto: "Queda de tercero en la fila. Espera su turno; el aviso dice quién firma ahora: Laura.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-25" }
  ] },
{ id: "h5", titulo: "La cotización de pintura", perfil: "Administración", res: "PASA",
  resumen: "Para aceptar la cotización de la fachada basta un clic de aceptación: Marcela usa la firma electrónica simple. Intenta la certificada, que aún no está.",
  ficha: "FIR-2026-0003 · electrónica simple",
  pasos: [
  { cap: "h5-01", actor: "Administración", titulo: "Electrónica simple", texto: "Sin código: el firmante acepta con un clic y queda el registro de IP, fecha y dispositivo.", a: [["look", 1], ["pick", 2], ["look", 3]], cu: "cu-14" },
  { cap: "h5-02", actor: "Administración", titulo: "Certificada", texto: "La firma con certificado digital aparece como «próximamente».", a: [["pick", 1], ["look", 2]], cu: "cu-15" },
  { cap: "h5-03", actor: "Sistema", titulo: "Todavía no", texto: "Si se intenta crear con firma certificada, el sistema no deja.", a: [["look", 1], ["look", 2]], cu: "cu-15" },
  { cap: "h6-01", actor: "Administración", titulo: "Reenviar el enlace", texto: "Andrés dice que no le llegó el correo. Marcela lo reenvía desde la lista de firmantes.", a: [["click", 1], ["look", 2]], cu: "cu-30" }
  ] },
{ id: "h6", titulo: "Andrés rechaza la cotización", perfil: "Externo", res: "PASA",
  resumen: "Andrés abre el enlace y rechaza: el anticipo no es el que acordaron. Marcela se entera por la campana.",
  ficha: "FIR-2026-0003 · rechazada",
  pasos: [
  { cap: "h6-02", actor: "Externo", titulo: "El motivo", texto: "Para rechazar hay que escribir el motivo; sin motivo el botón no se habilita.", a: [["fill", 1], ["look", 2], ["click", 3]], cu: "cu-32" },
  { cap: "h6-03", actor: "Sistema", titulo: "Rechazada", texto: "Andrés ve que el rechazo quedó registrado.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-32" },
  { cap: "h6-06", actor: "Sistema", titulo: "La campana", texto: "A Marcela le llega el aviso con el motivo.", a: [["click", 1], ["look", 2]], cu: "cu-32" },
  { cap: "h6-04", actor: "Sistema", titulo: "Estado", texto: "La solicitud queda «Rechazado»: ya nadie más firma.", a: [["look", 1], ["look", 2]], cu: "cu-32" },
  { cap: "h6-05", actor: "Sistema", titulo: "El motivo", texto: "En Firmantes se lee el motivo del rechazo.", a: [["look", 1]], cu: "cu-32" },
  { cap: "h6-07", actor: "Administración", titulo: "Eliminarla", texto: "Una solicitud rechazada se puede eliminar. Para mandar el documento corregido, se crea una solicitud nueva.", a: [["look", 1], ["look", 2]], cu: "cu-32" }
  ] },
{ id: "h7", titulo: "El acuerdo de pago que no fue", perfil: "Administración", res: "PASA",
  resumen: "Marcela empieza a firmar un acuerdo de pago, se arrepiente de rechazarlo y al final cancela la solicitud: el propietario pidió otras fechas.",
  ficha: "FIR-2026-0004 · cancelada",
  pasos: [
  { cap: "h7-01", actor: "Administración", titulo: "Firma guardada", texto: "Marcela no tiene una firma guardada en Mi Perfil. El sistema lo dice y ofrece dibujar o escribir.", a: [["click", 1], ["look", 2]], cu: "cu-19" },
  { cap: "h7-02", actor: "Administración", titulo: "Rechazar o volver", texto: "Marcela empieza a rechazar, pero se devuelve: no quiere rechazar, quiere cancelar todo.", a: [["fill", 1], ["click", 2], ["look", 3]], cu: "cu-20" },
  { cap: "h7-03", actor: "Administración", titulo: "Cancelar", texto: "Desde el resumen, «Cancelar solicitud» pide un motivo (opcional).", a: [["fill", 1], ["look", 2], ["click", 3]], cu: "cu-26" },
  { cap: "h7-04", actor: "Sistema", titulo: "Cancelada", texto: "Queda «Cancelado». Una solicitud cancelada se puede eliminar.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-26" },
  { cap: "h7-05", actor: "Sistema", titulo: "Queda la huella", texto: "La trazabilidad guarda quién canceló, cuándo y por qué.", a: [["look", 1]], cu: "cu-26" }
  ] },
{ id: "h8", titulo: "El otrosí quedó sellado", perfil: "Administración", res: "PASA",
  resumen: "Con las dos firmas, el sistema sella el documento: un PDF nuevo con la hoja de firmas y evidencias.",
  ficha: "FIR-2026-0001 · firmado",
  pasos: [
  { cap: "h8-01", actor: "Sistema", titulo: "Firmado", texto: "2 de 2 firmas. Aparece el botón para descargar el PDF firmado.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-28" },
  { cap: "h8-02", actor: "Sistema", titulo: "Trazabilidad", texto: "Todo lo que pasó, con fecha y hora: creación, envío, quién abrió el documento, los códigos y las firmas.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-27" },
  { cap: "h8-03", actor: "Sistema", titulo: "El sello", texto: "Al final: el sellado, adónde fue el PDF firmado y las huellas (hash) del original y del firmado.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-27" },
  { cap: "h8-04", actor: "Sistema", titulo: "El documento", texto: "La pestaña Documento muestra el PDF firmado: al final va la hoja de firmas y evidencias. Se puede bajar el firmado o el original.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-28" }
  ] },
{ id: "h9", titulo: "Encontrar una solicitud", perfil: "Administración", res: "PASA",
  resumen: "Con varias solicitudes, Marcela busca, filtra, agrupa, ordena y descarga la lista.",
  ficha: "Solicitudes · 7 registros",
  pasos: [
  { cap: "s03-lista", actor: "Administración", titulo: "La lista", texto: "Cada solicitud con su tipo, estado, avance de firmas, orden, método, quién la creó y cuándo vence.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4], ["look", 5], ["look", 6], ["look", 8]], cu: "cu-03" },
  { cap: "s04-buscar", actor: "Administración", titulo: "Buscar", texto: "Se busca por documento, código o firmante. «Patricia» trae el otrosí.", a: [["fill", 1], ["look", 2]], cu: "cu-03" },
  { cap: "s05-filtros", actor: "Administración", titulo: "Filtrar", texto: "Filtros por cualquier columna. Aquí: Estado es «Pendiente de firma».", a: [["click", 1], ["pick", 2], ["pick", 3], ["pick", 4]], cu: "cu-04" },
  { cap: "s06-agrupar", actor: "Administración", titulo: "Agrupar", texto: "Agrupar por estado muestra cuántas hay de cada una.", a: [["click", 1], ["pick", 2], ["look", 3], ["look", 4]], cu: "cu-05" },
  { cap: "s08-ordenar", actor: "Administración", titulo: "Ordenar", texto: "Por fecha de vencimiento, la más próxima primero.", a: [["click", 1], ["pick", 2]], cu: "cu-06" },
  { cap: "s07-columnas", actor: "Administración", titulo: "Columnas", texto: "Se ocultan o se cambian de orden las columnas.", a: [["click", 1], ["look", 2]], cu: "cu-06" },
  { cap: "s09-descargar", actor: "Administración", titulo: "Descargar", texto: "La vista sale en Excel o CSV, tal como se ve.", a: [["click", 1], ["look", 2]], cu: "cu-07" },
  { cap: "s11-lista-llena", actor: "Sistema", titulo: "Todos los estados", texto: "Los indicadores cuentan pendientes, en proceso, firmadas y vencidas o rechazadas.", a: [["look", 1], ["look", 4], ["look", 3], ["look", 2]], cu: "cu-39" }
  ] },
{ id: "h10", titulo: "Lo que me toca firmar hoy", perfil: "Administración", res: "PASA",
  resumen: "Al entrar, Marcela ve en Inicio el paz y salvo que le toca firmar. Un clic y firma con la firma electrónica simple.",
  ficha: "FIR-2026-0005 · Paz y salvo",
  pasos: [
  { cap: "f1-01", actor: "Sistema", titulo: "En Inicio", texto: "La tarjeta «Documentos por firmar» muestra los 3 más urgentes y cuántos días quedan.", a: [["look", 1], ["click", 2], ["look", 3], ["look", 4]], cu: "cu-33" },
  { cap: "f1-02", actor: "Sistema", titulo: "La campana", texto: "La campana avisa cuando un documento queda firmado o rechazado.", a: [["click", 1], ["look", 2]], cu: "cu-33" },
  { cap: "f1-03", actor: "Administración", titulo: "Sin código", texto: "Con electrónica simple no hay código: se marca la casilla, se firma y listo.", a: [["click", 2], ["fill", 3], ["click", 4]], cu: "cu-18" },
  { cap: "f1-04", actor: "Sistema", titulo: "Sellado", texto: "Era la única firmante: el documento queda firmado y sellado de una vez.", a: [["look", 1], ["look", 2]], cu: "cu-18" },
  { cap: "s10-porfirmar", actor: "Sistema", titulo: "Lo que queda", texto: "En «Por firmar» solo queda la circular, que espera a Laura.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-02" }
  ] },
{ id: "h11", titulo: "La prórroga de jardinería", perfil: "Administración", res: "PASA",
  resumen: "Desde la ficha del contrato de jardinería, Marcela manda la prórroga a firmar. Al firmar todos, el PDF queda en el expediente del contrato.",
  ficha: "Contrato JV-1188 · FIR-2026-0006",
  pasos: [
  { cap: "f2-01", actor: "Administración", titulo: "Desde el contrato", texto: "En la ficha del contrato, «Enviar a firma».", a: [["click", 1]], cu: "cu-34" },
  { cap: "f2-02", actor: "Sistema", titulo: "Ya viene lleno", texto: "Título y tipo «Contrato», y el contratista como externo. Si no tiene correo en Terceros, el formulario lo avisa: se escribe ahí.", a: [["look", 1], ["look", 2], ["look", 3], ["fill", 4], ["look", 5]], cu: "cu-34" },
  { cap: "f2-03", actor: "Sistema", titulo: "Enviada", texto: "El aviso tiene un atajo a la solicitud.", a: [["look", 1], ["click", 2]], cu: "cu-34" },
  { cap: "f2-04", actor: "Sistema", titulo: "Relacionada", texto: "La solicitud dice de qué contrato es.", a: [["look", 1], ["look", 2]], cu: "cu-34" },
  { cap: "f2-05", actor: "Sistema", titulo: "En el expediente", texto: "Firmaron Marcela y el contratista. En el contrato, la carpeta «Contrato firmado» ya tiene el PDF.", a: [["click", 1], ["look", 2]], cu: "cu-34" },
  { cap: "f2-06", actor: "Sistema", titulo: "El firmado", texto: "El documento lleva el distintivo «Firmado».", a: [["look", 1], ["look", 2]], cu: "cu-34" }
  ] },
{ id: "h12", titulo: "El informe de ascensores", perfil: "Administración", res: "PASA",
  resumen: "Desde Documentos, Marcela manda a firmar un informe que ya estaba cargado. Los distintivos muestran cómo va.",
  ficha: "Documentos generales · FIR-2026-0007",
  pasos: [
  { cap: "f3-02", actor: "Administración", titulo: "Clic derecho", texto: "Sobre un PDF de Documentos, el menú tiene «Enviar a firma».", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-35" },
  { cap: "f3-03", actor: "Sistema", titulo: "Desde Documentos", texto: "El PDF ya viene puesto. Al firmarse, la versión firmada queda en el mismo documento.", a: [["look", 1], ["look", 2]], cu: "cu-35" },
  { cap: "f3-03b", actor: "Sistema", titulo: "Creada", texto: "Documentos confirma que se creó y se envió, con un atajo a la solicitud.", a: [["look", 1], ["look", 2]], cu: "cu-35" },
  { cap: "f3-04", actor: "Sistema", titulo: "Te toca", texto: "En Documentos el informe muestra «Te toca firmar»; un clic abre la firma.", a: [["click", 1]], cu: "cu-35" },
  { cap: "f3-04b", actor: "Sistema", titulo: "Código equivocado", texto: "Marcela se equivoca de código. No firma, y queda en la trazabilidad con el número de intento.", a: [["look", 1], ["look", 2]], cu: "cu-17" },
  { cap: "f3-05", actor: "Sistema", titulo: "En firma", texto: "Marcela firmó; falta Laura. El distintivo dice «En firma 1/2».", a: [["look", 1]], cu: "cu-35" },
  { cap: "f3-01", actor: "Sistema", titulo: "Firmados", texto: "Los PDF que no venían de un documento ni de un contrato quedan en «Documentos generales» con el distintivo «Firmado».", a: [["look", 2], ["look", 3]], cu: "cu-35" }
  ] },
{ id: "h13", titulo: "El acta del consejo", perfil: "Administración", res: "PASA",
  resumen: "Al cerrar la sesión del consejo, el acta se manda a firmar en Firmas: primero la presidenta, después el secretario.",
  ficha: "Acta 2026-001 · FIR-2026-0008",
  pasos: [
  { cap: "f4-01", actor: "Administración", titulo: "El acta", texto: "En la sesión cerrada, la pestaña Acta tiene «Enviar a firma».", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-36" },
  { cap: "f4-02", actor: "Administración", titulo: "Confirmar", texto: "El sistema explica quién firma y en qué orden. Mientras está en firma, el texto no se puede cambiar.", a: [["look", 1], ["click", 2]], cu: "cu-36" },
  { cap: "f4-03", actor: "Sistema", titulo: "En firma", texto: "El acta muestra el código de la solicitud y cuántas firmas lleva.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-36" },
  { cap: "f4-04", actor: "Sistema", titulo: "En Firmas", texto: "Tipo «Acta de asamblea», relacionada con el acta.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-36" },
  { cap: "f4-05", actor: "Sistema", titulo: "Presidente y secretario", texto: "Firma primero la presidenta y después el secretario. En las actas no se pueden agregar firmantes.", a: [["look", 1], ["look", 2]], cu: "cu-36" }
  ] },
{ id: "h14", titulo: "Ajustar el módulo", perfil: "Administración", res: "PASA",
  resumen: "Marcela revisa la configuración de firmas y los permisos del rol Consejero.",
  ficha: "Configuración · Roles",
  pasos: [
  { cap: "g1-01", actor: "Administración", titulo: "Configuración", texto: "Qué métodos se permiten y los valores por defecto: días para firmar, cada cuánto recordar, orden y método.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["fill", 5], ["fill", 6], ["pick", 7], ["pick", 8], ["click", 9]], cu: "cu-37" },
  { cap: "g1-02", actor: "Sistema", titulo: "Al menos uno", texto: "Si se desmarcan todos los métodos, no deja guardar.", a: [["click", 1], ["click", 2], ["look", 3]], cu: "cu-38" },
  { cap: "g1-03", actor: "Sistema", titulo: "Se aplica", texto: "Con 10 días y orden paralelo, la solicitud nueva ya viene así.", a: [["look", 1], ["look", 2]], cu: "cu-37" },
  { cap: "g2-01", actor: "Administración", titulo: "Permisos", texto: "En Roles y permisos, Firmas tiene su fila como los demás módulos.", a: [["look", 1]], cu: "cu-40" }
  ] }
];
