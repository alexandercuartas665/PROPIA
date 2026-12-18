/* Historias del simulador de Residentes. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/residentes/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "La pantalla de Residentes", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela recorre Residentes: las tres pestañas, la carga masiva y la tabla. En tarjetas, el paginador no cambia de página.",
  ficha: "Mi Copropiedad → Residentes",
  pasos: [
  { cap: "s01-residentes", actor: "Administración", titulo: "La pantalla", texto: "Residentes reúne a las personas de cada unidad, sus mascotas y sus vehículos. Arriba, la carga masiva; abajo, la tabla con su barra de herramientas.", a: [["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8], ["look", 9], ["look", 10], ["look", 11], ["look", 12], ["click", 13], ["look", 14]], cu: "cu-01" },
  { cap: "s07-tarjetas", actor: "Sistema", titulo: "En tarjetas", texto: "«Tarjetas» muestra una tarjeta por residente. Abajo, el paginador: «Siguiente» cambia el texto pero las tarjetas siguen siendo las mismas.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-07" }
  ] },
{ id: "h2", titulo: "Encontrar a un residente", perfil: "Administración", res: "PASA",
  resumen: "Marcela busca por nombre, documento o unidad, filtra por rol, agrupa, arregla las columnas y descarga la vista.",
  ficha: "Residentes → tabla",
  pasos: [
  { cap: "s02-buscar", actor: "Administración", titulo: "Buscar", texto: "Busca por nombre, documento o unidad. Con «Arango» salen 20.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-02" },
  { cap: "s03-filtros", actor: "Administración", titulo: "Filtrar por rol", texto: "«Filtros» → campo, condición y valor. «Rol es Residente» deja 2.", a: [["click", 1], ["pick", 2], ["pick", 3], ["pick", 4], ["look", 5], ["look", 6]], cu: "cu-03" },
  { cap: "s04-agrupar", actor: "Administración", titulo: "Agrupar por rol", texto: "«Agrupar» por rol: cuántos propietarios, residentes, familiares...", a: [["click", 1], ["pick", 2], ["look", 3], ["look", 4]], cu: "cu-04" },
  { cap: "s05-columnas", actor: "Administración", titulo: "Columnas", texto: "Ocultar y mover columnas. Queda guardado al volver; «Restablecer» deja todo como venía.", a: [["click", 1], ["look", 2], ["click", 3], ["click", 4], ["look", 5], ["look", 6], ["look", 7]], cu: "cu-05" },
  { cap: "s06-descargar", actor: "Administración", titulo: "Descargar", texto: "Baja la vista tal como se ve, en Excel o CSV.", a: [["click", 1], ["click", 2], ["look", 3]], cu: "cu-06" }
  ] },
{ id: "h3", titulo: "Camilo llega al A1-101", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela agrega a Camilo como arrendatario del A1-101 en la fila de la tabla. Luego lo intenta otra vez con el mismo rol.",
  ficha: "Residente · fila de alta",
  pasos: [
  { cap: "b01-alta-residente", actor: "Administración", titulo: "La fila de alta", texto: "«+ Agregar registro» abre una fila. Se elige la unidad, se busca a la persona en el Directorio (o se crea) y se escoge el rol.", a: [["fill", 1], ["fill", 2], ["click", 3], ["look", 4], ["look", 5], ["pick", 6], ["look", 7], ["look", 8]], cu: "cu-08" },
  { cap: "b02-residente-creado", actor: "Sistema", titulo: "Agregado", texto: "Camilo queda en la tabla, resaltado, con su rol.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-08" },
  { cap: "b03-residente-duplicado", actor: "Sistema", titulo: "Mismo rol, otra vez", texto: "Con el mismo rol en la misma unidad no lo duplica, pero el aviso sale en código.", a: [["look", 1], ["look", 2]], cu: "cu-09" }
  ] },
{ id: "h4", titulo: "Valeria, residente nueva", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Valeria no está en el Directorio. Marcela la crea desde la misma fila y después corrige su teléfono en la celda.",
  ficha: "Residente · crear contacto",
  pasos: [
  { cap: "b04-crear-persona", actor: "Administración", titulo: "Crear contacto nuevo", texto: "Desde la búsqueda de persona, «Crear contacto nuevo» abre un formulario corto: tipo, documento, nombres, apellidos, correo y teléfono.", a: [["click", 1], ["look", 2], ["pick", 3], ["fill", 4], ["fill", 5], ["fill", 6], ["fill", 7], ["fill", 8], ["click", 9]], cu: "cu-10" },
  { cap: "b05-editar-celda", actor: "Administración", titulo: "Corregir en la celda", texto: "Clic en la celda, se escribe y se guarda al salir. El teléfono también queda en el Directorio.", a: [["fill", 1], ["look", 3]], cu: "cu-12" }
  ] },
{ id: "h5", titulo: "La ficha de Valeria", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela completa la ficha de Valeria: fecha de nacimiento, género, foto, documentos y un comentario. Al cambiar el nombre arriba, lo parte mal.",
  ficha: "Ficha del residente",
  pasos: [
  { cap: "c01-ficha-residente", actor: "Administración", titulo: "La ficha", texto: "La flecha de la fila abre la ficha: perfil, documentos y comentarios. El lápiz pasa a modo edición.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8], ["fill", 9], ["pick", 10], ["look", 11], ["click", 12], ["look", 13]], cu: "cu-13" },
  { cap: "c02-nombre-partido", actor: "Sistema", titulo: "El nombre partido", texto: "Marcela escribe «Ana Valeria Mesa Ruiz» arriba. Al guardar queda «Ana» de nombre y «Valeria Mesa Ruiz» de apellidos.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-13" },
  { cap: "c03-foto", actor: "Administración", titulo: "La foto", texto: "«Cambiar foto» sube una imagen. Queda en la ficha y en el Directorio.", a: [["look", 1], ["click", 2]], cu: "cu-14" },
  { cap: "c04-documentos", actor: "Administración", titulo: "Documentos", texto: "La pestaña «Documentos» abre el expediente del residente en el módulo Documentos.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-15" },
  { cap: "c05-comentarios", actor: "Administración", titulo: "Comentarios", texto: "Notas internas sobre el residente. Se escribe y se publica.", a: [["click", 1], ["look", 2], ["fill", 3], ["click", 4]], cu: "cu-16" }
  ] },
{ id: "h6", titulo: "Acceso al portal y salida", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela le da a Valeria acceso al Portal Residente. Después quita a Camilo de la unidad escribiendo su nombre.",
  ficha: "Ficha → acceso y quitar",
  pasos: [
  { cap: "c06-acceso", actor: "Administración", titulo: "Acceso al sistema", texto: "El rol da acceso a Propia. Para un residente, «+ Portal Residente».", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-17" },
  { cap: "c07-invitado", actor: "Sistema", titulo: "Con acceso", texto: "Valeria queda con el rol Portal Residente. El aviso dice «Rol actualizado».", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-17" },
  { cap: "c08-quitar-unidad", actor: "Administración", titulo: "Quitar de la unidad", texto: "Para quitar a Camilo hay que escribir su nombre tal cual, con tildes y mayúsculas.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-18" },
  { cap: "c09-quitado", actor: "Sistema", titulo: "Quitado", texto: "Camilo ya no está en el A1-101. No sale ningún aviso nuevo: arriba queda el mensaje anterior.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-18" }
  ] },
{ id: "h7", titulo: "El formulario y los menús", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela usa el formulario «Nuevo residente», el clic derecho de una fila, el menú de la columna Rol y el borrado por selección.",
  ficha: "Formulario · menús · selección",
  pasos: [
  { cap: "b06-nuevo-residente", actor: "Administración", titulo: "Nuevo residente", texto: "La flecha de la fila vacía abre el formulario completo: unidad, relación, persona, teléfono, correo y si habita.", a: [["fill", 1], ["pick", 2], ["click", 3], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-11" },
  { cap: "d01-menu-derecho", actor: "Administración", titulo: "Clic derecho", texto: "El clic derecho sobre una fila abre su menú.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-19" },
  { cap: "d02-insertar-no", actor: "Sistema", titulo: "Aún no", texto: "«Insertar registro arriba» y «abajo» todavía no funcionan.", a: [["look", 1]], cu: "cu-19" },
  { cap: "d03-editar-rol", actor: "Administración", titulo: "Editar el campo Rol", texto: "El menú de la columna Rol → «Editar campo». Se cambia el nombre visible y los colores; las opciones son fijas.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-20" },
  { cap: "d04-seleccion", actor: "Administración", titulo: "Seleccionar", texto: "La casilla de la fila la selecciona. Arriba aparece «Eliminar».", a: [["click", 1], ["click", 2]], cu: "cu-21" },
  { cap: "d05-confirmar-eliminar", actor: "Administración", titulo: "Confirmar", texto: "Pide confirmar: los quita de sus unidades y no se puede deshacer.", a: [["look", 1], ["click", 2]], cu: "cu-21" }
  ] },
{ id: "h8", titulo: "Un campo propio", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela crea la columna «Parqueadero prueba» y la borra. La papelera del menú Columnas no hace nada; desde el menú de la columna sí.",
  ficha: "Columnas → campo propio",
  pasos: [
  { cap: "e01-crear-campo", actor: "Administración", titulo: "Crear el campo", texto: "El «+» del final de la tabla crea una columna: nombre y tipo.", a: [["fill", 1], ["pick", 2], ["click", 4]], cu: "cu-22" },
  { cap: "e02-papelera", actor: "Sistema", titulo: "La papelera no responde", texto: "En «Columnas», la papelera del campo se pone roja y nada más: el campo sigue.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-23" },
  { cap: "e03-eliminar-campo", actor: "Administración", titulo: "Eliminar desde la columna", texto: "Menú de la columna → «Eliminar campo». Hay que marcar la casilla de que se borran todos sus valores.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-23" }
  ] },
{ id: "h9", titulo: "Lupe, la perra de Valeria", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela registra a Lupe en el A1-101 con Valeria de dueña, corrige la raza y después la quita.",
  ficha: "Mascotas",
  pasos: [
  { cap: "m01-mascotas", actor: "Administración", titulo: "Las mascotas", texto: "La pestaña «Mascotas» lista las de todas las unidades: 266 en la base de prueba.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-24" },
  { cap: "m02-alta-mascota", actor: "Administración", titulo: "Agregar", texto: "La fila de alta pide unidad, nombre, raza, dueño (opcional) y tipo.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["click", 5], ["pick", 6]], cu: "cu-25" },
  { cap: "m03-mascota-creada", actor: "Sistema", titulo: "Agregada", texto: "Lupe queda en la tabla, resaltada.", a: [["look", 1], ["look", 2]], cu: "cu-25" },
  { cap: "m05-ficha-mascota", actor: "Administración", titulo: "La ficha", texto: "La flecha abre la ficha de la mascota. Con el lápiz se editan los datos.", a: [["look", 1], ["look", 2], ["look", 3], ["fill", 4], ["look", 5], ["click", 6], ["look", 7]], cu: "cu-26" },
  { cap: "m06-mascota-guardada", actor: "Sistema", titulo: "Guardada", texto: "La raza queda «Criolla mestiza».", a: [["look", 1], ["look", 2]], cu: "cu-26" },
  { cap: "m07-quitar-mascota", actor: "Administración", titulo: "Quitar", texto: "Para quitarla hay que escribir su nombre.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-27" }
  ] },
{ id: "h10", titulo: "Los vehículos", perfil: "Administración", res: "FALLA",
  resumen: "La pestaña Vehículos muestra 2 de los 264 vehículos que conoce Portería. Lo que se agrega aquí no llega a Portería, y acepta placas repetidas o sin formato.",
  ficha: "Vehículos",
  pasos: [
  { cap: "v01-vehiculos", actor: "Sistema", titulo: "Solo 2", texto: "La pestaña «Vehículos» muestra 2 registros. Portería tiene 264 vehículos activos de la misma copropiedad.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-28" },
  { cap: "v02-alta-vehiculo", actor: "Administración", titulo: "Agregar", texto: "La fila de alta pide unidad, placa, tipo y dueño (opcional).", a: [["fill", 1], ["fill", 2], ["pick", 3], ["look", 4]], cu: "cu-29" },
  { cap: "v03-vehiculo-creado", actor: "Sistema", titulo: "Agregado, pero no en Portería", texto: "QWE12F queda en la tabla. En Portería no aparece: el portero no lo reconoce.", a: [["look", 1], ["look", 2]], cu: "cu-29" },
  { cap: "v04-placa-duplicada", actor: "Sistema", titulo: "Placa repetida", texto: "La misma placa QWE12F en otra unidad: la acepta sin decir nada.", a: [["look", 1], ["look", 2]], cu: "cu-30" },
  { cap: "v05-placa-invalida", actor: "Sistema", titulo: "Placa sin formato", texto: "«@@ 12 ??-*» también se acepta como placa.", a: [["look", 1], ["look", 2]], cu: "cu-30" },
  { cap: "v06-ficha-vehiculo", actor: "Administración", titulo: "La ficha", texto: "Placa, tipo y unidad. El dueño sale «según la unidad».", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-31" },
  { cap: "v07-quitar-vehiculo", actor: "Administración", titulo: "Quitar", texto: "Para quitarlo hay que escribir la placa.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-31" }
  ] },
{ id: "h11", titulo: "La carga masiva", perfil: "Administración", res: "FALLA",
  resumen: "Marcela sube una plantilla con 1 residente, 1 mascota y 1 vehículo. La copropiedad queda con 1 de cada uno: los 594 residentes anteriores desaparecen.",
  ficha: "Carga masiva por plantilla",
  pasos: [
  { cap: "f01-carga-masiva", actor: "Administración", titulo: "La plantilla", texto: "Un solo Excel con tres hojas: PERSONAS, VEHICULOS y MASCOTAS. Trae las listas de la copropiedad (unidades, roles, tipos).", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-32" },
  { cap: "f02-cargar-archivo", actor: "Administración", titulo: "Subir el archivo", texto: "Se elige el archivo. El aviso dice que lo que traiga reemplaza a lo actual.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-33" },
  { cap: "f03-confirmar-reemplazo", actor: "Administración", titulo: "Confirmar", texto: "Hay que marcar la casilla. No dice cuántos se van a borrar ni cuántos trae el archivo.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-33" },
  { cap: "f04-resultado-carga", actor: "Sistema", titulo: "El resultado", texto: "Cuántos creó por hoja y el detalle de cada error, con hoja y fila.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-34" },
  { cap: "f05-tras-reemplazo", actor: "Sistema", titulo: "Queda uno", texto: "Después de la carga, la copropiedad tiene 1 residente. Antes tenía 594.", a: [["look", 1], ["look", 2]], cu: "cu-33" }
  ] }
];
