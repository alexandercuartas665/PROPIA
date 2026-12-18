/* Historias del simulador de Terceros. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/terceros/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "La pantalla de Terceros", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela recorre Terceros: personas y empresas, los botones de arriba y la tabla. La lista se corta en 200 personas y la vista de tarjetas no abre.",
  ficha: "Mi Copropiedad → Terceros",
  pasos: [
  { cap: "s01-personas", actor: "Administración", titulo: "La pantalla", texto: "Terceros es la libreta de la copropiedad: todas las personas y empresas, sean propietarios, residentes, proveedores o contratistas. Arriba, cuatro formas de agregar; abajo, la tabla.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8], ["look", 12], ["look", 13], ["click", 14]], cu: "cu-01" },
  { cap: "s02-empresas", actor: "Administración", titulo: "Las empresas", texto: "La pestaña «Empresas» trae las razones sociales con su NIT y dígito de verificación.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-02" },
  { cap: "s09-tarjetas", actor: "Sistema", titulo: "Las tarjetas no salen", texto: "Marcela pulsa «Tarjetas». El botón se marca, pero la pantalla sigue mostrando la tabla.", a: [["click", 1], ["look", 2]], cu: "cu-09" }
  ] },
{ id: "h2", titulo: "Encontrar a alguien", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela busca, filtra, ordena, agrupa, arregla las columnas y descarga la vista. La búsqueda no encuentra por etiqueta.",
  ficha: "Terceros → Personas",
  pasos: [
  { cap: "s03-buscar", actor: "Administración", titulo: "Buscar", texto: "Busca por nombre, apellido, documento o correo. Con «Londoño» sale Luis.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-03" },
  { cap: "s03b-buscar-etiqueta", actor: "Sistema", titulo: "Por etiqueta, no", texto: "Con «Apoderado» no sale nadie, aunque hay 3 apoderados. Para eso se usa «Filtros».", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-03" },
  { cap: "s04-filtros", actor: "Administración", titulo: "Filtrar", texto: "«Filtros» → campo, condición y valor. «Etiqueta tiene Apoderado» deja los 3.", a: [["click", 1], ["pick", 2], ["pick", 3], ["pick", 4], ["look", 5], ["look", 6], ["look", 7]], cu: "cu-04" },
  { cap: "s05-ordenar", actor: "Administración", titulo: "Ordenar", texto: "«Ordenar» → campo y sentido. Se pueden sumar varios criterios.", a: [["click", 1], ["pick", 2], ["click", 3], ["look", 4], ["look", 5]], cu: "cu-05" },
  { cap: "s06-agrupar", actor: "Administración", titulo: "Agrupar", texto: "«Agrupar» por etiqueta: cuántos propietarios, residentes, apoderados...", a: [["click", 1], ["pick", 2], ["look", 3], ["look", 4]], cu: "cu-06" },
  { cap: "s07-columnas", actor: "Administración", titulo: "Columnas", texto: "Ocultar, renombrar y mover columnas. Queda guardado al volver; «Restablecer» deja todo como estaba.", a: [["click", 1], ["look", 2], ["click", 3], ["fill", 4], ["click", 5], ["look", 6], ["look", 7]], cu: "cu-07" },
  { cap: "s08-descargar", actor: "Administración", titulo: "Descargar", texto: "Baja la vista tal como se ve, en Excel o CSV.", a: [["click", 1], ["click", 2], ["look", 3]], cu: "cu-08" }
  ] },
{ id: "h3", titulo: "Camilo, el contratista", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela agrega a Camilo, el electricista, en la fila de la tabla. Después intenta agregar a alguien con un documento que ya existe.",
  ficha: "Persona · fila de alta",
  pasos: [
  { cap: "b01-alta-persona", actor: "Administración", titulo: "La fila de alta", texto: "«+ Agregar registro» abre una fila: nombres, apellidos, tipo y número de documento, correo, teléfono y etiqueta.", a: [["fill", 1], ["fill", 2], ["pick", 3], ["fill", 4], ["look", 5], ["look", 6], ["pick", 7], ["look", 8]], cu: "cu-10" },
  { cap: "b02-persona-creada", actor: "Sistema", titulo: "Creado", texto: "Camilo queda en la tabla, resaltado, con su etiqueta.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-10" },
  { cap: "b03-persona-duplicada", actor: "Sistema", titulo: "Documento repetido", texto: "Con un documento que ya existe sale un error arriba, con «Reintentar». La fila escrita se pierde.", a: [["look", 1], ["look", 2]], cu: "cu-11" }
  ] },
{ id: "h4", titulo: "Luis y Lucía", perfil: "Administración", res: "PASA",
  resumen: "Desde el formulario, Marcela busca a Luis por cédula: ya estaba en Propia y lo vincula. Después crea a Lucía, que no existía.",
  ficha: "Persona · formulario",
  pasos: [
  { cap: "b04-modal-buscar", actor: "Administración", titulo: "Buscar primero", texto: "El formulario pide primero el documento, para no duplicar personas.", a: [["pick", 1], ["fill", 2], ["click", 3], ["look", 4]], cu: "cu-12" },
  { cap: "b05-ya-existe", actor: "Sistema", titulo: "Ya existe", texto: "Luis ya está en Propia (de otra parte). Basta vincularlo a la copropiedad.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-12" },
  { cap: "b06-modal-persona-nueva", actor: "Administración", titulo: "Persona nueva", texto: "Lucía no existe: se escriben sus datos, la fecha de nacimiento, el género y la etiqueta.", a: [["fill", 1], ["fill", 2], ["look", 3], ["look", 4], ["look", 5], ["fill", 6], ["fill", 7], ["fill", 8], ["pick", 9], ["click", 10]], cu: "cu-13" }
  ] },
{ id: "h5", titulo: "Las empresas de pintura y cerrajería", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela crea una empresa por el formulario y otra en la fila. La fila acepta un correo sin @ y un teléfono de 2 dígitos.",
  ficha: "Empresa · formulario y fila",
  pasos: [
  { cap: "b07-modal-empresa-dv-mal", actor: "Administración", titulo: "Empresa por formulario", texto: "Razón social, NIT y DV, y el resto de datos. Si el NIT se escribe con guion, la vista previa del DV se equivoca; al guardar, el sistema lo calcula bien.", a: [["fill", 1], ["fill", 2], ["look", 3], ["pick", 4], ["click", 5]], cu: "cu-14" },
  { cap: "b08-alta-empresa", actor: "Administración", titulo: "Empresa en la fila", texto: "En «Empresas», la fila de alta pide razón social, nombre comercial, NIT, correo y teléfono.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["fill", 5]], cu: "cu-15" },
  { cap: "b09-empresa-correo-malo", actor: "Sistema", titulo: "Sin revisar", texto: "Guardó «sin-arroba» como correo y «12» como teléfono.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-16" },
  { cap: "b10-editar-celda", actor: "Administración", titulo: "Corregir en la celda", texto: "Clic en la celda, se escribe y se guarda al salir.", a: [["fill", 1]], cu: "cu-17" }
  ] },
{ id: "h6", titulo: "Crear terceros con IA", perfil: "Administración", res: "PASA",
  resumen: "Marcela sube RUT, cámara de comercio y una certificación bancaria. La IA lee cada documento, crea la empresa o persona y guarda el documento en su expediente.",
  ficha: "Crear con IA · 5 documentos",
  pasos: [
  { cap: "c01-ia-procesando", actor: "Sistema", titulo: "Leyendo", texto: "Se suben varios PDF a la vez. Cada uno muestra su avance.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-18" },
  { cap: "c02-ia-resultado", actor: "Sistema", titulo: "Resultado", texto: "De la cámara creó Ascensores Cumbre Andina con su representante. La certificación era de Jardines, que ya existía: guardó el documento en su expediente.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-19" },
  { cap: "c03-ia-sin-datos", actor: "Sistema", titulo: "Sin datos", texto: "Una nota sin NIT no crea nada y lo dice.", a: [["look", 1], ["look", 2]], cu: "cu-20" }
  ] },
{ id: "h7", titulo: "Río Verde se registra solo", perfil: "Externo", res: "PASA EN PARTE",
  resumen: "Marcela comparte el link de registro. El proveedor de fumigación lo abre, sube su RUT y queda creado con sus contactos.",
  ficha: "Link público de registro",
  pasos: [
  { cap: "d01-link-registro", actor: "Administración", titulo: "Compartir el link", texto: "Un enlace de la copropiedad para que proveedores y contratistas se registren solos.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-21" },
  { cap: "d02-publico-inicio", actor: "Externo", titulo: "Lo que ve el proveedor", texto: "Una página con el nombre de la copropiedad. Pide autorizar el tratamiento de datos y subir RUT, cámara o certificación.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4], ["click", 5], ["look", 6]], cu: "cu-22" },
  { cap: "d03-publico-procesando", actor: "Sistema", titulo: "Leyendo el RUT", texto: "La IA lee el documento.", a: [["look", 1]], cu: "cu-22" },
  { cap: "d04-publico-registrado", actor: "Externo", titulo: "Registrado", texto: "Queda creada la empresa con lo que leyó la IA y el documento en su expediente.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-22" },
  { cap: "d05-publico-tel-malo", actor: "Externo", titulo: "Contactos", texto: "Después pide los contactos. Un teléfono de 2 dígitos no pasa.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["fill", 5], ["look", 6], ["click", 7]], cu: "cu-23" },
  { cap: "d06-publico-contactos-ok", actor: "Sistema", titulo: "Listo", texto: "Con los datos bien, guarda los contactos.", a: [["click", 1], ["look", 2]], cu: "cu-23" },
  { cap: "d07-publico-link-malo", actor: "Sistema", titulo: "Link equivocado", texto: "Si el enlace no es de una copropiedad, la página lo dice.", a: [["look", 1], ["look", 2]], cu: "cu-24" },
  { cap: "d04-publico-registrado", actor: "Sistema", titulo: "El servidor confía", texto: "La página manda lo que leyó la IA. Quien conozca el enlace puede mandar datos inventados con cualquier PDF y el sistema crea la empresa igual.", a: [["look", 3]], cu: "cu-25" }
  ] },
{ id: "h8", titulo: "Cargar personas por Excel", perfil: "Administración", res: "FALLA",
  resumen: "Marcela baja la plantilla, la llena con 5 filas y la carga. Borra datos con las celdas vacías y se salta filas sin avisar.",
  ficha: "Plantilla de personas",
  pasos: [
  { cap: "s01-personas", actor: "Administración", titulo: "La plantilla", texto: "«Descargar plantilla» baja un Excel con instrucciones y la hoja «Personas». Se llena y se sube con «Cargar plantilla».", a: [["click", 3], ["click", 4]], cu: "cu-26" },
  { cap: "e01-carga-resultado", actor: "Sistema", titulo: "El resultado", texto: "Dice «2 creadas, 1 actualizadas». No dice que dos filas no entraron, y a Camilo le borró el correo y el teléfono.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-26" }
  ] },
{ id: "h9", titulo: "La ficha de Jardines", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela abre la ficha de Jardines Bosque Claro. El título muestra el nombre comercial en lugar de la razón social.",
  ficha: "Ficha de empresa",
  pasos: [
  { cap: "f01-ficha-empresa", actor: "Administración", titulo: "La ficha", texto: "Seis pestañas: Perfil, Documentos, Comentarios, Vínculos, Acceso e Historial. Con ‹ › se pasa a la siguiente empresa.", a: [["look", 1], ["click", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8], ["look", 9], ["look", 10]], cu: "cu-27" }
  ] },
{ id: "h10", titulo: "Lucía pierde su fecha de nacimiento", perfil: "Administración", res: "FALLA",
  resumen: "Marcela cambia el celular de Lucía y guarda. El sistema borra la fecha de nacimiento y el género.",
  ficha: "Ficha de persona",
  pasos: [
  { cap: "f02-ficha-persona", actor: "Administración", titulo: "Cambiar el celular", texto: "Marcela corrige el celular y pulsa guardar. Se guarda el celular, pero se borran la fecha de nacimiento y el género.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["fill", 6], ["look", 7], ["click", 8]], cu: "cu-28" }
  ] },
{ id: "h11", titulo: "Gustavo, el electricista", perfil: "Administración", res: "FALLA",
  resumen: "Marcela le asigna servicio, comenta, revisa su RUT y lo invita al sistema. Al invitarlo, desaparece de Terceros.",
  ficha: "Ficha de persona · RUT leído por IA",
  pasos: [
  { cap: "f03-servicio-que-presta", actor: "Administración", titulo: "Qué servicio presta", texto: "Clic en un servicio para asignarlo. Al guardar, el nombre «Gustavo Andrés» quedó partido: «Gustavo» y «Andrés Osorio Vélez».", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-29" },
  { cap: "f04-comentarios", actor: "Administración", titulo: "Comentarios", texto: "Notas internas sobre el tercero, con autor y fecha.", a: [["click", 1], ["look", 2], ["fill", 3], ["click", 4]], cu: "cu-30" },
  { cap: "f05-documentos", actor: "Administración", titulo: "Documentos", texto: "Los documentos viven en su expediente, en el módulo Documentos.", a: [["click", 1], ["look", 2], ["click", 3], ["look", 4], ["look", 5]], cu: "cu-31" },
  { cap: "f06-expediente", actor: "Sistema", titulo: "El expediente", texto: "Ahí está el RUT que leyó la IA. Se pueden cargar más.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-31" },
  { cap: "f07-acceso-admin", actor: "Sistema", titulo: "Cuidado con Administrador", texto: "Si se escoge el rol Administrador, pide confirmar: da acceso total.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-33" },
  { cap: "f08-acceso-terceros", actor: "Administración", titulo: "Invitar con el rol Terceros", texto: "Marcela escoge «Terceros» y lo invita.", a: [["click", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-33" },
  { cap: "f09-invitado-desaparece", actor: "Sistema", titulo: "Desapareció", texto: "Al buscar su cédula, Gustavo ya no sale en Terceros. La lista oculta a los usuarios que no tienen unidad.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-33" }
  ] },
{ id: "h12", titulo: "La ficha de Rosa", perfil: "Administración", res: "FALLA",
  resumen: "Marcela sube la foto de Rosa, propietaria de dos inmuebles. Las pestañas Vínculos e Historial están vacías.",
  ficha: "Ficha de propietaria",
  pasos: [
  { cap: "f10-foto", actor: "Administración", titulo: "La foto", texto: "«Cambiar foto» sube una imagen y se ve de una.", a: [["look", 1], ["click", 2]], cu: "cu-32" },
  { cap: "f13-logo-no", actor: "Sistema", titulo: "El logo de una empresa", texto: "En la ficha de una empresa, «Cambiar logo» no sube la imagen: dice que se gestiona desde el Directorio, que es donde ya está.", a: [["click", 1], ["look", 2]], cu: "cu-32" },
  { cap: "f11-vinculos", actor: "Sistema", titulo: "Vínculos vacío", texto: "Rosa es propietaria de dos inmuebles, pero aquí dice que no tiene vínculos.", a: [["click", 1], ["look", 2]], cu: "cu-34" },
  { cap: "f12-historial", actor: "Sistema", titulo: "Historial vacío", texto: "Le subieron foto y le cambiaron datos, pero dice «Sin movimientos».", a: [["click", 1], ["look", 2]], cu: "cu-35" },
  { cap: "f01-ficha-empresa", actor: "Administración", titulo: "Pasar a la siguiente", texto: "Con ‹ › se recorren las fichas de la lista, en el orden de la tabla.", a: [["click", 2]], cu: "cu-36" }
  ] },
{ id: "h13", titulo: "Quitar a Lucía", perfil: "Administración", res: "FALLA",
  resumen: "Marcela quita a Lucía del directorio. Queda inactiva en la base, pero en la tabla sigue «Activo» y no sale aviso.",
  ficha: "Quitar del directorio · menú del clic derecho",
  pasos: [
  { cap: "g01-seleccion", actor: "Administración", titulo: "Seleccionar", texto: "Se marcan una o varias filas y sale la barra de acciones.", a: [["click", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-37" },
  { cap: "g02-confirmar-quitar", actor: "Administración", titulo: "Confirmar", texto: "Pide confirmar: se inactiva su vínculo con la copropiedad.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-37" },
  { cap: "g03-sigue-activo", actor: "Sistema", titulo: "Sigue igual", texto: "Lucía sigue en la tabla, con estado «Activo».", a: [["look", 1], ["look", 2]], cu: "cu-37" },
  { cap: "g04-menu-derecho", actor: "Administración", titulo: "Clic derecho", texto: "El clic derecho sobre una fila: abrir ficha, copiar enlace, insertar y quitar.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4], ["look", 5]], cu: "cu-38" },
  { cap: "g05-insertar-no-disponible", actor: "Sistema", titulo: "No disponible", texto: "«Insertar registro» todavía no hace nada.", a: [["look", 1]], cu: "cu-38" }
  ] },
{ id: "h14", titulo: "El parqueadero asignado", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela crea un campo propio, lo llena para Rosa y no lo puede llenar para Camilo, que no tiene unidad. Al final lo elimina.",
  ficha: "Campos propios de Personas",
  pasos: [
  { cap: "h01-crear-campo", actor: "Administración", titulo: "Campo nuevo", texto: "El «+» al final de las columnas: nombre y tipo (texto, número, fecha, lista, sí/no, correo, fórmula...).", a: [["fill", 1], ["click", 2], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-39" },
  { cap: "h02-valor-campo", actor: "Administración", titulo: "Llenarlo", texto: "Clic en la celda de Rosa y se escribe el parqueadero.", a: [["fill", 1], ["look", 2]], cu: "cu-40" },
  { cap: "h03-campo-sin-unidad", actor: "Sistema", titulo: "Sin unidad, no", texto: "Para Camilo la celda no se deja editar: «los campos propios se editan desde una unidad».", a: [["look", 1], ["look", 2]], cu: "cu-40" },
  { cap: "h04-menu-columna", actor: "Administración", titulo: "Menú de la columna", texto: "La flecha del encabezado: editar, duplicar, insertar, ordenar, filtrar, agrupar, ocultar y eliminar.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-41" },
  { cap: "h05-filtrar-no-disponible", actor: "Sistema", titulo: "Filtrar desde la columna", texto: "En NOMBRES, «Filtrar por este campo» dice que no está disponible.", a: [["look", 1], ["look", 2]], cu: "cu-41" },
  { cap: "h06-eliminar-campo", actor: "Administración", titulo: "Eliminar el campo", texto: "Borra el campo y todos sus valores. Hay que marcar que se entiende.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-42" }
  ] },
{ id: "h15", titulo: "Buscar desde cualquier parte", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Con Ctrl K, Marcela busca a una empresa y a una persona. Las empresas no salen y la persona no abre su ficha.",
  ficha: "Búsqueda global",
  pasos: [
  { cap: "i01-ctrlk-empresa", actor: "Sistema", titulo: "Una empresa", texto: "«Pinturas Express» no sale.", a: [["fill", 1], ["look", 2]], cu: "cu-43" },
  { cap: "i02-ctrlk-persona", actor: "Administración", titulo: "Una persona", texto: "Rosa sí sale. Al escogerla, lleva a Terceros pero no abre su ficha.", a: [["fill", 1], ["click", 2]], cu: "cu-43" }
  ] }
];
