/* Historias del simulador de Residentes. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/residentes/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "La pantalla de Residentes", perfil: "Administración", res: "PASA",
  resumen: "Marcela recorre Residentes: las tres pestañas, la carga masiva y la tabla. En tarjetas, el paginador pasa de página.",
  ficha: "Mi Copropiedad → Residentes",
  pasos: [
  { cap: "s01-residentes", actor: "Administración", titulo: "La pantalla", texto: "Residentes reúne a las personas de cada unidad, sus mascotas y sus vehículos. Arriba, la carga masiva; abajo, la tabla con su barra de herramientas.", a: [["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8], ["look", 9], ["look", 10], ["look", 11], ["look", 12], ["click", 13], ["look", 14]], cu: "cu-01" },
  { cap: "s07-tarjetas", actor: "Administración", titulo: "En tarjetas", texto: "«Tarjetas» muestra una tarjeta por residente, 25 por página.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-07" },
  { cap: "s07b-tarjetas-pagina2", actor: "Sistema", titulo: "Página 2", texto: "Abajo, el paginador. «Siguiente» pasa de verdad a la página 2: «Mostrando 26-50 de 600 residentes».", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-07" }
  ] },
{ id: "h2", titulo: "Encontrar a un residente", perfil: "Administración", res: "PASA",
  resumen: "Marcela busca por nombre, documento o unidad, filtra por rol, agrupa, arregla las columnas y descarga la vista.",
  ficha: "Residentes → tabla",
  pasos: [
  { cap: "s02-buscar", actor: "Administración", titulo: "Buscar", texto: "Busca por nombre, documento o unidad. Con «Arango» salen 20.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-02" },
  { cap: "s03-filtros", actor: "Administración", titulo: "Filtrar por rol", texto: "«Filtros» → campo, condición y valor. «Rol es Residente» deja 6.", a: [["click", 1], ["pick", 2], ["pick", 3], ["pick", 4], ["look", 5], ["look", 6]], cu: "cu-03" },
  { cap: "s04-agrupar", actor: "Administración", titulo: "Agrupar por rol", texto: "«Agrupar» por rol: cuántos propietarios, residentes, familiares...", a: [["click", 1], ["pick", 2], ["look", 3], ["look", 4]], cu: "cu-04" },
  { cap: "s05-columnas", actor: "Administración", titulo: "Columnas", texto: "Ocultar y mover columnas. Queda guardado al volver; «Restablecer» deja todo como venía. La papelera borra un campo propio (historia 8).", a: [["click", 1], ["look", 2], ["click", 3], ["click", 4], ["look", 5], ["look", 6], ["look", 7]], cu: "cu-05" },
  { cap: "s06-descargar", actor: "Administración", titulo: "Descargar", texto: "Baja la vista tal como se ve, en Excel o CSV.", a: [["click", 1], ["click", 2], ["look", 3]], cu: "cu-06" }
  ] },
{ id: "h3", titulo: "Camilo llega al A1-101", perfil: "Administración", res: "PASA",
  resumen: "Marcela agrega a Camilo como arrendatario del A1-101 en la fila de la tabla. Luego lo intenta otra vez con el mismo rol.",
  ficha: "Residente · fila de alta",
  pasos: [
  { cap: "b01-alta-residente", actor: "Administración", titulo: "La fila de alta", texto: "«+ Agregar registro» abre una fila. Se elige la unidad, se busca a la persona en el Directorio (o se crea) y se escoge el rol.", a: [["fill", 1], ["fill", 2], ["click", 3], ["look", 4], ["look", 5], ["pick", 6], ["look", 7], ["look", 8]], cu: "cu-08" },
  { cap: "b02-residente-creado", actor: "Sistema", titulo: "Agregado", texto: "Camilo queda en la tabla, resaltado, con su rol. No se le crea ningún usuario: el acceso se da aparte, en su ficha.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-08" },
  { cap: "b03-residente-duplicado", actor: "Sistema", titulo: "Mismo rol, otra vez", texto: "Con el mismo rol en la misma unidad no lo duplica y lo dice claro: «Esta persona ya es Arrendatario de la unidad A1-101».", a: [["look", 1]], cu: "cu-09" }
  ] },
{ id: "h4", titulo: "Paula, residente nueva", perfil: "Administración", res: "PASA",
  resumen: "Paula no está en el Directorio. Marcela la crea desde la misma fila y después corrige su teléfono en la celda.",
  ficha: "Residente · crear contacto",
  pasos: [
  { cap: "b04-crear-persona", actor: "Administración", titulo: "Crear contacto nuevo", texto: "Desde la búsqueda de persona, «Crear contacto nuevo» abre un formulario corto: tipo, documento, nombres, apellidos, correo y teléfono.", a: [["click", 1], ["look", 2], ["pick", 3], ["fill", 4], ["fill", 5], ["fill", 6], ["fill", 7], ["fill", 8], ["click", 9]], cu: "cu-10" },
  { cap: "b05-editar-celda", actor: "Administración", titulo: "Corregir en la celda", texto: "Clic en la celda, se escribe y se guarda al salir. El teléfono también queda en el Directorio.", a: [["fill", 1], ["look", 3]], cu: "cu-12" },
  { cap: "b05b-numero-texto", actor: "Sistema", titulo: "Un número es un número", texto: "En el campo SEGURO, que es de tipo Número, Marcela escribe «Sura hogar 456». No lo guarda y explica por qué.", a: [["fill", 1], ["look", 2]], cu: "cu-12" }
  ] },
{ id: "h5", titulo: "La ficha de Paula", perfil: "Administración", res: "PASA",
  resumen: "Marcela completa la ficha de Paula: fecha de nacimiento, género, foto, documentos y un comentario. Nombres y apellidos quedan como se escribieron.",
  ficha: "Ficha del residente",
  pasos: [
  { cap: "c01-ficha-residente", actor: "Administración", titulo: "La ficha", texto: "La flecha de la fila abre la ficha: perfil, documentos y comentarios. El lápiz pasa a modo edición.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8], ["fill", 9], ["pick", 10], ["look", 11], ["click", 12], ["look", 13]], cu: "cu-13" },
  { cap: "c02-nombre-completo", actor: "Sistema", titulo: "Guardado", texto: "«Datos guardados.» Nombres queda «Paula Andrea» y apellidos «Gil Mora», sin partir nada.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-13" },
  { cap: "c03-foto", actor: "Administración", titulo: "La foto", texto: "«Cambiar foto» sube una imagen. Queda en la ficha y en el Directorio.", a: [["look", 1], ["click", 2]], cu: "cu-14" },
  { cap: "c04-documentos", actor: "Administración", titulo: "Documentos", texto: "La pestaña «Documentos» abre el expediente del residente en el módulo Documentos.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-15" },
  { cap: "c05-comentarios", actor: "Administración", titulo: "Comentarios", texto: "Notas internas sobre el residente. Se escribe y se publica.", a: [["click", 1], ["look", 2], ["fill", 3], ["click", 4]], cu: "cu-16" }
  ] },
{ id: "h6", titulo: "Acceso al portal y salida", perfil: "Administración", res: "PASA",
  resumen: "Marcela le da a Paula acceso al Portal Residente. Después quita a Camilo de la unidad escribiendo su nombre.",
  ficha: "Ficha → acceso y quitar",
  pasos: [
  { cap: "c06-acceso", actor: "Administración", titulo: "Acceso al sistema", texto: "El rol da acceso a Propia. Para un residente, «+ Portal Residente».", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-17" },
  { cap: "c07-invitado", actor: "Sistema", titulo: "Con acceso", texto: "Paula queda con el rol Portal Residente: «Invitado como usuario con el rol». Si luego se guarda sin tocar el rol, solo dice «Datos guardados.».", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-17" },
  { cap: "c08-quitar-unidad", actor: "Administración", titulo: "Quitar de la unidad", texto: "Para quitar a Camilo hay que escribir su nombre tal cual, con tildes y mayúsculas.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-18" },
  { cap: "c09-quitado", actor: "Sistema", titulo: "Quitado", texto: "Camilo ya no está en el A1-101 y el aviso lo confirma. Queda anotado en la bitácora de la copropiedad.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-18" }
  ] },
{ id: "h7", titulo: "El formulario y los menús", perfil: "Administración", res: "PASA",
  resumen: "Marcela usa el formulario «Nuevo residente», el clic derecho de una fila, el menú de la columna Rol y el borrado por selección.",
  ficha: "Formulario · menús · selección",
  pasos: [
  { cap: "b06-nuevo-residente", actor: "Administración", titulo: "Nuevo residente", texto: "La flecha de la fila vacía abre el formulario completo: unidad, relación, persona, teléfono, correo y si habita.", a: [["fill", 1], ["pick", 2], ["click", 3], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-11" },
  { cap: "d01-menu-derecho", actor: "Administración", titulo: "Clic derecho", texto: "El clic derecho sobre una fila abre su menú: abrir la ficha o eliminar.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-19" },
  { cap: "d03-editar-rol", actor: "Administración", titulo: "Editar el campo Rol", texto: "El menú de la columna Rol → «Editar campo». Se cambia el nombre visible y los colores; las opciones son fijas.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-20" },
  { cap: "d04-seleccion", actor: "Administración", titulo: "Seleccionar", texto: "La casilla de la fila la selecciona. Arriba aparece «Eliminar».", a: [["click", 1], ["click", 2]], cu: "cu-21" },
  { cap: "d05-confirmar-eliminar", actor: "Administración", titulo: "Confirmar", texto: "Pide confirmar: los quita de sus unidades y no se puede deshacer.", a: [["look", 1], ["click", 2]], cu: "cu-21" }
  ] },
{ id: "h8", titulo: "Un campo propio", perfil: "Administración", res: "PASA",
  resumen: "Marcela crea la columna «Parqueadero prueba» y la borra con la papelera del menú Columnas.",
  ficha: "Columnas → campo propio",
  pasos: [
  { cap: "e01-crear-campo", actor: "Administración", titulo: "Crear el campo", texto: "El «+» del final de la tabla crea una columna: nombre y tipo.", a: [["fill", 1], ["pick", 2], ["click", 4]], cu: "cu-22" },
  { cap: "e02-papelera", actor: "Administración", titulo: "La papelera", texto: "En «Columnas», la papelera del campo propio abre la confirmación para borrarlo.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-23" },
  { cap: "e03-eliminar-campo", actor: "Administración", titulo: "Confirmar el borrado", texto: "Hay que marcar la casilla de que se borran todos sus valores. Después, «Eliminar»: la columna desaparece.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-23" }
  ] },
{ id: "h9", titulo: "Toby, el perro de Paula", perfil: "Administración", res: "PASA",
  resumen: "Marcela registra a Toby en el A1-101 con Paula de dueña, prueba una fila incompleta, corrige la raza y después lo quita.",
  ficha: "Mascotas",
  pasos: [
  { cap: "m01-mascotas", actor: "Administración", titulo: "Las mascotas", texto: "La pestaña «Mascotas» lista las de todas las unidades: 267 en la base de prueba.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-24" },
  { cap: "m02-alta-mascota", actor: "Administración", titulo: "Agregar", texto: "La fila de alta pide unidad, nombre, raza, dueño (opcional) y tipo.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["click", 5], ["pick", 6]], cu: "cu-25" },
  { cap: "m03-mascota-creada", actor: "Sistema", titulo: "Agregada", texto: "Toby queda en la tabla, resaltado, con Paula de dueña.", a: [["look", 1], ["look", 2]], cu: "cu-25" },
  { cap: "m04-mascota-sin-datos", actor: "Sistema", titulo: "Fila incompleta", texto: "Si falta la unidad o el nombre, la fila no se cierra: dice qué falta y conserva lo escrito.", a: [["look", 1], ["look", 2]], cu: "cu-25" },
  { cap: "m05-ficha-mascota", actor: "Administración", titulo: "La ficha", texto: "La flecha abre la ficha de la mascota. Con el lápiz se editan los datos.", a: [["look", 1], ["look", 2], ["look", 3], ["fill", 4], ["look", 5], ["click", 6], ["look", 7]], cu: "cu-26" },
  { cap: "m06-mascota-guardada", actor: "Sistema", titulo: "Guardada", texto: "La raza queda «Beagle mestizo».", a: [["look", 1], ["look", 2]], cu: "cu-26" },
  { cap: "m07-quitar-mascota", actor: "Administración", titulo: "Quitar", texto: "Para quitarlo hay que escribir su nombre.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-27" }
  ] },
{ id: "h10", titulo: "Los vehículos", perfil: "Administración", res: "PASA",
  resumen: "La pestaña Vehículos y Portería usan la misma lista. Lo que se agrega aquí llega a Portería; las placas repetidas o sin formato se rechazan.",
  ficha: "Vehículos",
  pasos: [
  { cap: "v01-vehiculos", actor: "Sistema", titulo: "La misma lista de Portería", texto: "La pestaña «Vehículos» muestra los vehículos de todas las unidades, los mismos que ve el portero.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-28" },
  { cap: "v02-alta-vehiculo", actor: "Administración", titulo: "Agregar", texto: "La fila de alta pide unidad, placa, tipo y dueño (opcional). Marcela escribe la placa en minúsculas y con guion: «pgl-45e».", a: [["fill", 1], ["fill", 2], ["pick", 3], ["look", 4]], cu: "cu-29" },
  { cap: "v03-vehiculo-creado", actor: "Sistema", titulo: "Agregado y en Portería", texto: "Queda «PGL45E»: en mayúsculas y sin el guion. Portería ya lo reconoce.", a: [["look", 1], ["look", 2]], cu: "cu-29" },
  { cap: "v04-placa-duplicada", actor: "Sistema", titulo: "Placa repetida", texto: "La misma placa en otra unidad: «La placa PGL45E ya está registrada en la unidad A1-101». No la guarda.", a: [["look", 1], ["look", 2]], cu: "cu-30" },
  { cap: "v05-placa-invalida", actor: "Sistema", titulo: "Placa sin formato", texto: "«@@ 12 ??-*» no se acepta: la placa solo puede tener letras y números.", a: [["look", 1], ["look", 2]], cu: "cu-30" },
  { cap: "v06-ficha-vehiculo", actor: "Administración", titulo: "La ficha", texto: "Placa, tipo y unidad. El dueño sale «según la unidad».", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-31" },
  { cap: "v07-quitar-vehiculo", actor: "Administración", titulo: "Quitar", texto: "Para quitarlo hay que escribir la placa. Sale también de Portería.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-31" }
  ] },
{ id: "h11", titulo: "La carga masiva", perfil: "Administración", res: "PASA",
  resumen: "Marcela sube una plantilla con 2 residentes, 1 mascota y 1 vehículo. Elige «Agregar a lo que ya hay»: se suman y no se borra nada.",
  ficha: "Carga masiva por plantilla",
  pasos: [
  { cap: "f01-carga-masiva", actor: "Administración", titulo: "La plantilla", texto: "Un solo Excel con tres hojas: PERSONAS, VEHICULOS y MASCOTAS. Trae las listas de la copropiedad (unidades, roles, tipos).", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-32" },
  { cap: "f02-cargar-archivo", actor: "Administración", titulo: "Subir el archivo", texto: "Se elige el archivo. Al continuar se escoge si se agrega o si reemplaza.", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-33" },
  { cap: "f03-elegir-modo", actor: "Administración", titulo: "¿Agregar o reemplazar?", texto: "«Agregar a lo que ya hay» viene marcado. Cada opción dice cuántos registros suma o cuántos cambia.", a: [["look", 1], ["click", 2], ["look", 3], ["click", 4]], cu: "cu-33" },
  { cap: "f03b-reemplazar", actor: "Sistema", titulo: "Si se elige reemplazar", texto: "Reemplazar dice cuántos se borran (599 residentes, 268 mascotas, 269 vehículos) y pide marcar la casilla; sin ella, el botón no se activa.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-33" },
  { cap: "f04-resultado-carga", actor: "Sistema", titulo: "El resultado", texto: "Cuántos creó por hoja y el detalle de cada error, con hoja y fila.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-34" },
  { cap: "f05-tras-agregar", actor: "Sistema", titulo: "Sumados", texto: "Lucia Fernanda queda en el A-999 junto a los que ya estaban: no se borró a nadie.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-33" }
  ] }
];
