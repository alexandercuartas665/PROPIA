/* Historias del simulador de Unidades. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/mantenimiento/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "Recorrer la tabla de unidades", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela revisa cuántas unidades tiene el conjunto, filtra los apartamentos de la torre 1, los agrupa por tipo, pasa a tarjetas y descarga la tabla.",
  ficha: "Unidades · 605 unidades · 103,626 %",
  pasos: [
  { cap: "s01-unidades", actor: "Administración", titulo: "Las unidades", texto: "Mi Copropiedad → Unidades Privadas. Arriba, cuántas unidades hay y la suma de los coeficientes; abajo, una fila por unidad.", a: [["look", 2], ["look", 3], ["look", 12], ["look", 13], ["look", 16]], cu: "cu-01" },
  { cap: "s01-unidades", actor: "Administración", titulo: "La barra", texto: "Con la barra se filtra, se busca, se ordena, se agrupa, se escogen las columnas y se descarga.", a: [["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8], ["look", 9], ["look", 10], ["look", 14]], cu: "cu-01" },
  { cap: "h1-01", actor: "Administración", titulo: "Un filtro", texto: "«Filtros» → «Agregar filtro»: campo Unidad, operador «contiene», valor T1-. Quedan los apartamentos de la torre 1.", a: [["look", 1], ["pick", 2], ["pick", 3], ["fill", 4], ["look", 5], ["look", 6], ["look", 7]], cu: "cu-02" },
  { cap: "h1-02", actor: "Administración", titulo: "Agrupar", texto: "«Agrupar» → Tipo Registro. Cada grupo dice cuántas unidades tiene y cuánto suma su coeficiente.", a: [["look", 1], ["pick", 2], ["look", 4], ["look", 6]], cu: "cu-02" },
  { cap: "h1-03", actor: "Administración", titulo: "Tarjetas", texto: "En tarjetas cada unidad muestra su tipo, su propietario y su coeficiente.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-03" },
  { cap: "h1-04", actor: "Sistema", titulo: "Páginas", texto: "Las tarjetas van de 25 en 25. El pie dice «Mostrando 1-25 de 328 unidades», aunque arriba dice 605: las anexas no se listan.", a: [["look", 4], ["look", 1], ["look", 2], ["click", 3]], cu: "cu-03" },
  { cap: "h1-05", actor: "Administración", titulo: "Descargar", texto: "«Descargar la vista» → Excel o CSV. El archivo trae las mismas columnas de la tabla, pero tampoco trae las anexas.", a: [["click", 1], ["click", 2], ["look", 3]], cu: "cu-04" }
  ] },
{ id: "h2", titulo: "¿De quién es?", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela busca las unidades de la familia Cardona. El buscador las encuentra, pero la tabla no dice quién es el propietario; en tarjetas sí.",
  ficha: "Buscar · Cardona · 27 unidades",
  pasos: [
  { cap: "h6-01", actor: "Administración", titulo: "Buscar por apellido", texto: "En el buscador se escribe «Cardona». Salen 27 unidades, pero la tabla no tiene columna de propietario.", a: [["fill", 1], ["look", 2]], cu: "cu-14" },
  { cap: "h6-02", actor: "Administración", titulo: "En tarjetas", texto: "En tarjetas cada unidad muestra a su propietario. Los propietarios se asignan desde Residentes.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-14" }
  ] },
{ id: "h3", titulo: "Un apartamento nuevo en la torre 3", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "La constructora entregó la torre 3. Marcela crea el T3-101 en la tabla, le pone el estado e intenta repetir un código que ya existe.",
  ficha: "T3-101 · Apartamento · 0,335 %",
  pasos: [
  { cap: "h2-01", actor: "Administración", titulo: "La fila nueva", texto: "«Agregar registro» abre una fila al final. Se escribe el código, el coeficiente y el tipo.", a: [["fill", 1], ["fill", 2], ["pick", 3], ["look", 4], ["look", 5]], cu: "cu-05" },
  { cap: "h2-02", actor: "Sistema", titulo: "Creada", texto: "Con Enter se guarda. La unidad nueva queda en violeta.", a: [["look", 1]], cu: "cu-05" },
  { cap: "h2-03", actor: "Sistema", titulo: "Los mensajes", texto: "Al pie de la tabla salen «Unidad T3-101 creada.» y el aviso de la suma de coeficientes. En una laptop hay que bajar para verlos.", a: [["look", 1], ["look", 2], ["look", 4]], cu: "cu-09" },
  { cap: "h2-04", actor: "Administración", titulo: "El estado", texto: "Clic en la celda de estado: sale la lista con buscador.", a: [["click", 3], ["look", 4]], cu: "cu-07" },
  { cap: "h2-05", actor: "Sistema", titulo: "Guardado", texto: "El estado queda guardado al escogerlo.", a: [["look", 1]], cu: "cu-07" },
  { cap: "h2-06", actor: "Administración", titulo: "Un código repetido", texto: "En otra fila nueva se escribe t1-1001, que ya existe. El sistema no la crea, pero el mensaje sale en verde, como si todo estuviera bien.", a: [["fill", 1], ["look", 2]], cu: "cu-08" }
  ] },
{ id: "h4", titulo: "Con el formulario y la ficha", perfil: "Administración", res: "PASA",
  resumen: "Marcela crea el T3-102 con el formulario «Nueva unidad», y en su ficha le pone la matrícula y el estado.",
  ficha: "T3-102 · piso 1 · 72,5 m²",
  pasos: [
  { cap: "h3-01", actor: "Administración", titulo: "Nueva unidad", texto: "Con la fila nueva vacía, el expansor abre el formulario. Si se pulsa «Crear unidad» sin código, avisa.", a: [["look", 6], ["fill", 1], ["pick", 2], ["look", 8]], cu: "cu-06" },
  { cap: "h3-02", actor: "Administración", titulo: "Los datos", texto: "Código, piso, área y coeficiente.", a: [["fill", 1], ["fill", 3], ["fill", 4], ["fill", 5], ["click", 6]], cu: "cu-06" },
  { cap: "h3-03", actor: "Sistema", titulo: "La ficha", texto: "La unidad se crea y se abre su ficha para completar el resto.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 9]], cu: "cu-06" },
  { cap: "h10-01", actor: "Administración", titulo: "Completar", texto: "Se escoge el estado y se escribe la matrícula. El botón ✓ guarda.", a: [["pick", 1], ["fill", 2], ["click", 3], ["look", 4]], cu: "cu-22" },
  { cap: "h10-02", actor: "Sistema", titulo: "Guardada", texto: "La ficha vuelve a modo lectura con los datos guardados.", a: [["look", 1], ["look", 2], ["look", 4], ["look", 5], ["look", 3]], cu: "cu-22" }
  ] },
{ id: "h5", titulo: "El parqueadero del apartamento", perfil: "Administración", res: "FALLA",
  resumen: "Marcela le crea al T3-102 el parqueadero PQ-102, lo edita, lo pasa a otra unidad y al final lo elimina. Al editarlo, el parqueadero pierde datos.",
  ficha: "PQ-102 · Parqueadero · 0,014 %",
  pasos: [
  { cap: "h5-01", actor: "Administración", titulo: "Unidades anexas", texto: "En la ficha, pestaña «Unidades anexas».", a: [["click", 1], ["click", 2]], cu: "cu-10" },
  { cap: "h5-02", actor: "Administración", titulo: "El parqueadero", texto: "Código, tipo, área y coeficiente.", a: [["fill", 1], ["pick", 2], ["fill", 3], ["fill", 4], ["click", 5]], cu: "cu-10" },
  { cap: "h5-03", actor: "Sistema", titulo: "Vinculado", texto: "El parqueadero queda en la ficha del apartamento. Los tres puntos dan las opciones.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-10" },
  { cap: "h5-04", actor: "Administración", titulo: "Las opciones", texto: "Editar, mover a otra unidad o eliminar.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-11" },
  { cap: "h5-05", actor: "Administración", titulo: "Editar", texto: "Se cambia el área a 13 y se guarda. El formulario no muestra el estado, las observaciones ni la cuota.", a: [["look", 1], ["fill", 2]], cu: "cu-11" },
  { cap: "h5-06", actor: "Sistema", titulo: "Perdió datos", texto: "El área quedó en 13, pero el parqueadero perdió su estado «Arrendada», sus observaciones, su cuota de $45.000 y su módulo contributivo.", a: [["look", 1]], cu: "cu-11" },
  { cap: "h5-07", actor: "Administración", titulo: "Mover", texto: "«Mover a otra unidad privada» ofrece solo 14 unidades, sin buscador. Se escoge A-999.", a: [["click", 1], ["look", 2], ["look", 3]], cu: "cu-12" },
  { cap: "h5-08", actor: "Sistema", titulo: "Movido", texto: "El parqueadero sale de esta ficha. No aparece ningún mensaje.", a: [["look", 1]], cu: "cu-12" },
  { cap: "h5-09", actor: "Administración", titulo: "En su nueva unidad", texto: "En la ficha de A-999 aparece el PQ-102.", a: [["look", 1]], cu: "cu-13" },
  { cap: "h5-10", actor: "Administración", titulo: "Eliminar", texto: "Los tres puntos → «Eliminar». La ventana advierte que borra la unidad, no solo el vínculo.", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-13" },
  { cap: "h5-11", actor: "Sistema", titulo: "Eliminado", texto: "Queda solo la otra anexa de A-999.", a: [["look", 1]], cu: "cu-13" }
  ] },
{ id: "h6", titulo: "Historial, documentos y eliminar", perfil: "Administración", res: "PASA",
  resumen: "Marcela revisa la bitácora y el expediente del T3-102, y después lo elimina porque era de prueba.",
  ficha: "T3-102 · bitácora · expediente",
  pasos: [
  { cap: "h10-03", actor: "Administración", titulo: "Historial", texto: "Arriba, lo relacionado (tareas, PQRSD, mantenimientos, siniestros); abajo, la bitácora de cambios.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-23" },
  { cap: "h10-04", actor: "Administración", titulo: "Documentos", texto: "El expediente de la unidad, el mismo del módulo Documentos.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-24" },
  { cap: "h10-05", actor: "Administración", titulo: "Eliminar", texto: "La papelera de la ficha pide escribir el código para confirmar.", a: [["look", 1], ["look", 2], ["fill", 3], ["click", 4]], cu: "cu-25" },
  { cap: "h10-06", actor: "Sistema", titulo: "Eliminada", texto: "Los indicadores bajan. No sale ningún mensaje de confirmación.", a: [["look", 1], ["look", 2]], cu: "cu-25" }
  ] },
{ id: "h7", titulo: "El medidor de agua", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela crea el campo «Medidor de agua», lo llena, lo cambia de lugar, lo oculta y al final lo borra.",
  ficha: "Campo propio · Medidor de agua",
  pasos: [
  { cap: "h7-02", actor: "Administración", titulo: "Crear campo", texto: "El «+» al final del encabezado abre «Crear campo nuevo»: nombre y tipo.", a: [["fill", 1], ["click", 2], ["look", 3], ["click", 4]], cu: "cu-15" },
  { cap: "h7-06", actor: "Sistema", titulo: "La columna nueva", texto: "Aparece la columna «Medidor de agua» y se llena en la celda (MA-55821).", a: [["look", 1]], cu: "cu-15" },
  { cap: "h7-01", actor: "Administración", titulo: "Columnas", texto: "El menú «Columnas» sube, baja, oculta y muestra columnas.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 7], ["look", 8], ["look", 9]], cu: "cu-16" },
  { cap: "h7-04", actor: "Administración", titulo: "Subir y ocultar", texto: "Se sube el medidor un lugar y se oculta con el ojo.", a: [["click", 1], ["click", 2], ["look", 3]], cu: "cu-16" },
  { cap: "h7-05", actor: "Administración", titulo: "La papelera", texto: "La papelera del campo no hace nada: no pide confirmación ni borra.", a: [["click", 2], ["look", 1]], cu: "cu-16" },
  { cap: "h7-06", actor: "Administración", titulo: "Menú de la columna", texto: "Para borrarlo se usa el menú de la columna.", a: [["look", 2], ["click", 3]], cu: "cu-18" },
  { cap: "h7-07", actor: "Administración", titulo: "Confirmar", texto: "Pide marcar que se entiende que se borran todos los valores.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-18" },
  { cap: "h7-08", actor: "Sistema", titulo: "Borrado", texto: "Sale «Campo \"Medidor de agua\" eliminado.» y la columna desaparece.", a: [["look", 1], ["look", 2]], cu: "cu-18" }
  ] },
{ id: "h8", titulo: "Un estado nuevo", perfil: "Administración", res: "FALLA",
  resumen: "Marcela quiere el estado «En remodelación». Lo añade y pulsa «Guardar cambios», y la opción se pierde.",
  ficha: "Estado · En remodelación",
  pasos: [
  { cap: "h8-01", actor: "Administración", titulo: "Añadir la opción", texto: "Menú de la columna ESTADO → «Editar campo». Se escribe la opción y «Añadir»: aparece en la lista.", a: [["look", 2], ["look", 3], ["fill", 5], ["look", 4], ["look", 8], ["look", 6]], cu: "cu-17" },
  { cap: "h8-01", actor: "Sistema", titulo: "Guardar la borra", texto: "Al pulsar «Guardar cambios» la opción desaparece: el formulario vuelve a enviar la lista que tenía al abrir. Para conservarla, cerrar con «Cancelar».", a: [["click", 7], ["look", 4]], cu: "cu-17" }
  ] },
{ id: "h9", titulo: "Cargar la torre 3 desde Excel", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela baja la plantilla, llena cuatro unidades y la carga. Dos entran, dos tienen error, y una entra con coeficiente 0 sin aviso.",
  ficha: "Plantilla · 4 filas · 2 creadas · 2 errores",
  pasos: [
  { cap: "h9-01", actor: "Administración", titulo: "La plantilla", texto: "La plantilla se baja en Configuración → Copropiedad, no en Unidades.", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-19" },
  { cap: "h9-02", actor: "Administración", titulo: "Cargar", texto: "En Unidades, «Cargar plantilla (Excel)». La ventana advierte qué se reemplaza.", a: [["click", 1], ["click", 2], ["look", 3], ["look", 4]], cu: "cu-20" },
  { cap: "h9-03", actor: "Administración", titulo: "El archivo", texto: "Escogido el archivo, «Continuar».", a: [["look", 1], ["click", 2]], cu: "cu-20" },
  { cap: "h9-04", actor: "Administración", titulo: "Confirmar", texto: "Pide marcar que se entiende el reemplazo.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-20" },
  { cap: "h9-05", actor: "Sistema", titulo: "El resultado", texto: "Dos creadas y dos errores, con la hoja, la fila y el motivo.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 6]], cu: "cu-21" },
  { cap: "h9-06", actor: "Sistema", titulo: "Sin coeficiente", texto: "El T3-202 venía sin coeficiente y quedó con 0 %, sin ninguna advertencia.", a: [["look", 2], ["look", 1]], cu: "cu-21" }
  ] },
{ id: "h10", titulo: "Limpiar lo de prueba", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela usa el clic derecho y borra la unidad de prueba con la selección múltiple.",
  ficha: "T3-101 · eliminar",
  pasos: [
  { cap: "h11-01", actor: "Administración", titulo: "Clic derecho", texto: "Sobre la fila: insertar, abrir la ficha, copiar el enlace y eliminar.", a: [["look", 1], ["click", 2], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-27" },
  { cap: "h11-02", actor: "Sistema", titulo: "No disponible", texto: "«Insertar registro arriba» responde que la acción aún no está disponible.", a: [["look", 1]], cu: "cu-27" },
  { cap: "h11-03", actor: "Administración", titulo: "Seleccionar", texto: "Se marca la casilla. Aparece la barra violeta.", a: [["click", 1], ["click", 3], ["look", 4], ["look", 5]], cu: "cu-26" },
  { cap: "h11-04", actor: "Administración", titulo: "Confirmar", texto: "La ventana pide confirmar.", a: [["look", 1], ["click", 2]], cu: "cu-26" },
  { cap: "h11-05", actor: "Sistema", titulo: "Eliminada", texto: "La unidad desaparece y el indicador vuelve a 605.", a: [["look", 1], ["look", 2]], cu: "cu-26" }
  ] }
];
