/* Historias del simulador de Expedientes. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/expedientes/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "El informe de los ascensores", perfil: "Administración", res: "PASA",
  resumen: "El técnico de los ascensores entregó su informe de diciembre. Marcela lo sube al archivo de la copropiedad.",
  ficha: "Modo «solo archivo» · RAD-2026-0014",
  pasos: [
  { cap: "s01-archivo", actor: "Administración", titulo: "El archivo", texto: "En las copropiedades que A&D dejó en modo «solo archivo», Documentos es una sola lista con todos los archivos, vengan del módulo que vengan.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-01" },
  { cap: "h1-01", actor: "Administración", titulo: "Subirlo", texto: "Se escoge el archivo (hasta 20 MB). El nombre se toma del archivo si se deja vacío; las notas quedan en la versión.", a: [["look", 1], ["fill", 2], ["fill", 3], ["click", 4]], cu: "cu-01" },
  { cap: "h1-02", actor: "Sistema", titulo: "Subido", texto: "Queda en «Documentos generales» con su número de radicado, y sale el mensaje de confirmación.", a: [["look", 1], ["look", 3], ["look", 4]], cu: "cu-01" }
  ] },
{ id: "h2", titulo: "La versión firmada", perfil: "Administración", res: "PASA",
  resumen: "Al día siguiente llega el mismo informe firmado. Marcela no lo sube aparte: lo reemplaza y el sistema guarda las dos versiones.",
  ficha: "v1 → v2",
  pasos: [
  { cap: "h2-01", actor: "Administración", titulo: "El visor", texto: "Al abrir un documento se ve en grande, con sus versiones y sus datos al lado.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-02" },
  { cap: "h2-02", actor: "Administración", titulo: "La versión nueva", texto: "Se escoge el archivo firmado y se anota qué cambió.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-02" },
  { cap: "h2-03", actor: "Sistema", titulo: "Las dos versiones", texto: "La nueva queda como actual; la anterior se puede ver o descargar cuando se quiera.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-02" }
  ] },
{ id: "h3", titulo: "Un folder para la remodelación", perfil: "Administración", res: "PASA",
  resumen: "La asamblea aprobó remodelar el salón social. Marcela le abre un folder propio, con radicado, dentro de las actas de asamblea.",
  ficha: "RAD-2026-0015 · Actas y gobierno / Actas de Asamblea",
  pasos: [
  { cap: "s01-folders", actor: "Administración", titulo: "Los folders", texto: "En el modo de folders, Documentos muestra los folders de la copropiedad: los de siempre (actas, contratos, financieros…) y uno por módulo, donde nace un expediente por cada registro.", a: [["click", 2], ["look", 3], ["look", 4], ["look", 6], ["look", 7], ["look", 1]], cu: "cu-03" },
  { cap: "h3-01", actor: "Administración", titulo: "El folder nuevo", texto: "Nombre, en qué folder y en qué subfolder queda. El radicado lo pone el sistema.", a: [["fill", 1], ["pick", 3], ["pick", 4], ["click", 5]], cu: "cu-03" },
  { cap: "h3-02", actor: "Sistema", titulo: "Creado", texto: "Sale el mensaje con su radicado. Para entrar, se abre el folder que lo contiene.", a: [["look", 1], ["click", 2]], cu: "cu-03" },
  { cap: "h3-03", actor: "Administración", titulo: "El explorador", texto: "A la izquierda, el árbol de folders; en el centro, los documentos; a la derecha, el chat con los documentos.", a: [["click", 1], ["click", 2]], cu: "cu-03" }
  ] },
{ id: "h4", titulo: "La cotización de los pisos", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela sube la cotización de los pisos al folder de la remodelación, llena sus datos y le pide a la IA un resumen.",
  ficha: "Cotización $11.050.000",
  pasos: [
  { cap: "h4-01", actor: "Administración", titulo: "Cargar con datos", texto: "Cada folder pide sus datos (metadatos): fecha, tercero, vigencia, folios. La IA los usa para buscar dentro del documento.", a: [["look", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["fill", 5], ["click", 6]], cu: "cu-04" },
  { cap: "h4-02", actor: "Sistema", titulo: "Cargado", texto: "Queda «Cargado» con 4 de 4 datos.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-05" },
  { cap: "h4-03", actor: "Sistema", titulo: "El resumen de la IA", texto: "La IA resume con los datos que tiene. Ojo: los títulos y tablas de la respuesta salen como texto crudo («##», «|---|»).", a: [["look", 1], ["look", 2], ["fill", 3]], cu: "cu-05" }
  ] },
{ id: "h5", titulo: "Quién ve la remodelación", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "El consejo puede ver la remodelación; el personal operativo no.",
  ficha: "Consejero: Ver · Personal Operativo: Sin acceso",
  pasos: [
  { cap: "h5-01", actor: "Administración", titulo: "Permisos del folder", texto: "Clic derecho en el folder del árbol → «Permisos…».", a: [["look", 1], ["click", 2]], cu: "cu-06" },
  { cap: "h5-02", actor: "Administración", titulo: "Las reglas", texto: "Por rol o por persona: Ver, Ver y subir, Editar, Administrar o Sin acceso. Pasan a las subcarpetas. Ojo: al guardar no sale mensaje.", a: [["look", 1], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-06" }
  ] },
{ id: "h6", titulo: "El acta que no puede faltar", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela deja anunciado que el folder debe tener el acta de aprobación de la obra, con el valor aprobado.",
  ficha: "Casilla «Acta de aprobación de la obra»",
  pasos: [
  { cap: "h6-01", actor: "Administración", titulo: "Configurar folders", texto: "En «Configurar folders» → Estructura: el folder, sus documentos esperados (casillas) y los datos de cada uno. Los cambios se guardan solos.", a: [["look", 1], ["look", 2], ["click", 3], ["click", 4]], cu: "cu-07" },
  { cap: "h6-02", actor: "Administración", titulo: "Un dato nuevo", texto: "Nombre y tipo del dato: texto, número, moneda, fecha, lista, persona…", a: [["fill", 1], ["click", 2], ["click", 3]], cu: "cu-07" },
  { cap: "h6-03", actor: "Sistema", titulo: "Obligatorio", texto: "La estrella lo vuelve obligatorio: no se podrá cargar el acta sin el valor. Ojo: la casilla del documento en sí no se puede marcar como obligatoria aquí.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-07" }
  ] },
{ id: "h7", titulo: "Las carpetas de cada tarea", perfil: "Administración", res: "PASA",
  resumen: "Marcela revisa con qué subcarpetas nace el expediente de cada tarea.",
  ficha: "Tareas: Evidencias y Soportes",
  pasos: [
  { cap: "h7-01", actor: "Administración", titulo: "Expedientes por módulo", texto: "Para cada módulo: en qué folder nacen sus expedientes y con qué subcarpetas, y si la persona de afuera las ve y sube, solo las lee o no las ve (interna). Solo aplica a los registros nuevos.", a: [["click", 1], ["look", 2], ["fill", 3], ["pick", 4], ["click", 5]], cu: "cu-08" }
  ] },
{ id: "h8", titulo: "Compartir con el cerrajero", perfil: "Administración", res: "PASA",
  resumen: "El cerrajero del gimnasio debe mandar la factura. Marcela le comparte el expediente de la tarea con un enlace, sin crearle usuario.",
  ficha: "T-2026-0014 · enlace por 30 días",
  pasos: [
  { cap: "h8-01", actor: "Administración", titulo: "El expediente de la tarea", texto: "En la tarea, pestaña «Documentos»: su expediente con sus carpetas.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-09" },
  { cap: "h8-02", actor: "Administración", titulo: "Crear el enlace", texto: "Se ve qué carpetas verá la persona y qué puede hacer en cada una.", a: [["look", 1], ["click", 3]], cu: "cu-09" },
  { cap: "h8-03", actor: "Sistema", titulo: "El enlace", texto: "Se copia y se manda por correo o WhatsApp. Vence en 30 días (se puede cambiar la fecha).", a: [["look", 1], ["click", 2], ["fill", 3], ["look", 4], ["look", 5]], cu: "cu-09" }
  ] },
{ id: "h9", titulo: "El cerrajero manda la factura", perfil: "Persona de afuera", res: "PASA EN PARTE",
  resumen: "El cerrajero abre el enlace en su celular, sin usuario, y envía la factura.",
  ficha: "factura-cerradura-gimnasio.pdf",
  pasos: [
  { cap: "h9-01", actor: "Persona de afuera", titulo: "Lo que ve", texto: "Solo las carpetas compartidas, con lo que puede hacer en cada una.", a: [["look", 1], ["look", 2], ["look", 5]], cu: "cu-10" },
  { cap: "h9-02", actor: "Persona de afuera", titulo: "Enviado", texto: "El archivo queda en la carpeta y recibe la confirmación.", a: [["look", 1], ["look", 2]], cu: "cu-10" },
  { cap: "h9-03", actor: "Administración", titulo: "Marcela la ve", texto: "En la tarea, Evidencias pasa a 1 de 1 y el enlace cuenta las visitas y los archivos recibidos. Ojo: a nadie le llega un aviso de que llegó un archivo.", a: [["look", 1], ["look", 3], ["look", 4]], cu: "cu-10" }
  ] },
{ id: "h10", titulo: "Anular el enlace", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Ya llegó la factura. Marcela anula el enlace para que nadie más entre.",
  ficha: "Enlace anulado",
  pasos: [
  { cap: "h10-01", actor: "Administración", titulo: "Anulado", texto: "El enlace deja de abrir y se puede crear otro cuando haga falta.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-11" },
  { cap: "h10-02", actor: "Persona de afuera", titulo: "Para el de afuera", texto: "Quien lo abra ve este aviso. Ojo: en la prueba, la dirección directa del archivo siguió descargando después de anular.", a: [["look", 1]], cu: "cu-11" }
  ] },
{ id: "h11", titulo: "El archivo central", perfil: "Administración", res: "PASA",
  resumen: "Antes del informe al consejo, Marcela revisa todo lo que se ha subido, venga de donde venga.",
  ficha: "6 documentos",
  pasos: [
  { cap: "h11-01", actor: "Administración", titulo: "Todo en una lista", texto: "«Archivo central» junta los documentos de todos los folders y módulos. Se ve quién lo subió (o si vino del enlace).", a: [["click", 1], ["fill", 2], ["look", 3], ["look", 4], ["look", 6]], cu: "cu-12" },
  { cap: "h11-02", actor: "Sistema", titulo: "Agrupado por módulo", texto: "«Agrupar» → Módulo: cuántos documentos hay de cada parte.", a: [["click", 1], ["pick", 2], ["look", 3]], cu: "cu-12" }
  ] },
{ id: "h12", titulo: "Archivar y restaurar", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "El informe ya no se usa, pero no se puede botar. Marcela lo archiva y luego lo devuelve.",
  ficha: "Informe de los ascensores",
  pasos: [
  { cap: "h12-01", actor: "Administración", titulo: "Ir a su carpeta", texto: "Clic derecho en el archivo central → «Abrir la carpeta».", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-13" },
  { cap: "h12-02", actor: "Administración", titulo: "Archivar", texto: "En miniaturas, el botón de archivar. Archivar no borra: el documento sale de los activos. No pide confirmación ni muestra mensaje.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-13" },
  { cap: "h12-03", actor: "Administración", titulo: "Archivados", texto: "Aparecen las pestañas Activos y Archivados. «Restaurar» lo devuelve con todas sus versiones.", a: [["look", 1], ["click", 2], ["look", 3], ["click", 4]], cu: "cu-13" }
  ] }
];
