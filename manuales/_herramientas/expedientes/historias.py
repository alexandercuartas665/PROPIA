# Historias del simulador de Expedientes. Paso: (captura, actor, titulo, texto, [(accion, marca, leyenda)], caso)
# Capturas: _herramientas/capt-expedientes/<captura>.json (corrida del 13 de diciembre de 2026, base de prueba).
A, S, X = 'Administración', 'Sistema', 'Persona de afuera'
HISTORIAS = [
dict(id='h1', titulo='El informe de los ascensores', perfil=A, res='PASA',
 resumen='El técnico de los ascensores entregó su informe de diciembre. Marcela lo sube al archivo de la copropiedad.',
 ficha='Modo «solo archivo» · RAD-2026-0014', pasos=[
 ('s01-archivo', A, 'El archivo', 'En las copropiedades que A&D dejó en modo «solo archivo», Documentos es una sola lista con todos los archivos, vengan del módulo que vengan.', [('click',1,'Subir documento.'),('look',2,'Filtros.'),('look',3,'Agrupar.'),('look',4,'Columnas.'),('look',5,'Un documento.'),('look',6,'Dónde está guardado.')], 'cu-01'),
 ('h1-01', A, 'Subirlo', 'Se escoge el archivo (hasta 20 MB). El nombre se toma del archivo si se deja vacío; las notas quedan en la versión.', [('look',1,'El archivo.'),('fill',2,'Nombre.'),('fill',3,'Notas.'),('click',4,'Cargar documento.')], 'cu-01'),
 ('h1-02', S, 'Subido', 'Queda en «Documentos generales» con su número de radicado, y sale el mensaje de confirmación.', [('look',1,'El documento.'),('look',3,'Documentos generales.'),('look',4,'El mensaje.')], 'cu-01'),
 ]),
dict(id='h2', titulo='La versión firmada', perfil=A, res='PASA',
 resumen='Al día siguiente llega el mismo informe firmado. Marcela no lo sube aparte: lo reemplaza y el sistema guarda las dos versiones.',
 ficha='v1 → v2', pasos=[
 ('h2-01', A, 'El visor', 'Al abrir un documento se ve en grande, con sus versiones y sus datos al lado.', [('look',1,'El documento.'),('look',2,'Versiones.'),('click',3,'Reemplazar.'),('look',4,'Descargar.')], 'cu-02'),
 ('h2-02', A, 'La versión nueva', 'Se escoge el archivo firmado y se anota qué cambió.', [('look',1,'El archivo.'),('fill',2,'Qué cambió.'),('click',3,'Subir versión.')], 'cu-02'),
 ('h2-03', S, 'Las dos versiones', 'La nueva queda como actual; la anterior se puede ver o descargar cuando se quiera.', [('look',1,'Versión 2, la actual.'),('look',2,'Versión 1.'),('look',3,'Ver la versión 1.'),('look',4,'Subir otra.')], 'cu-02'),
 ]),
dict(id='h3', titulo='Un folder para la remodelación', perfil=A, res='PASA',
 resumen='La asamblea aprobó remodelar el salón social. Marcela le abre un folder propio, con radicado, dentro de las actas de asamblea.',
 ficha='RAD-2026-0015 · Actas y gobierno / Actas de Asamblea', pasos=[
 ('s01-folders', A, 'Los folders', 'En el modo de folders, Documentos muestra los folders de la copropiedad: los de siempre (actas, contratos, financieros…) y uno por módulo, donde nace un expediente por cada registro.', [('click',2,'Nuevo folder.'),('look',3,'Folders.'),('look',4,'Archivo central.'),('look',6,'Un folder.'),('look',7,'El de Contratos.'),('look',1,'Configurar.')], 'cu-03'),
 ('h3-01', A, 'El folder nuevo', 'Nombre, en qué folder y en qué subfolder queda. El radicado lo pone el sistema.', [('fill',1,'Nombre.'),('pick',3,'Folder.'),('pick',4,'Subfolder.'),('click',5,'Crear folder.')], 'cu-03'),
 ('h3-02', S, 'Creado', 'Sale el mensaje con su radicado. Para entrar, se abre el folder que lo contiene.', [('look',1,'El mensaje.'),('click',2,'Actas y gobierno.')], 'cu-03'),
 ('h3-03', A, 'El explorador', 'A la izquierda, el árbol de folders; en el centro, los documentos; a la derecha, el chat con los documentos.', [('click',1,'Desplegar.'),('click',2,'El folder nuevo.')], 'cu-03'),
 ]),
dict(id='h4', titulo='La cotización de los pisos', perfil=A, res='PASA EN PARTE',
 resumen='Marcela sube la cotización de los pisos al folder de la remodelación, llena sus datos y le pide a la IA un resumen.',
 ficha='Cotización $11.050.000', pasos=[
 ('h4-01', A, 'Cargar con datos', 'Cada folder pide sus datos (metadatos): fecha, tercero, vigencia, folios. La IA los usa para buscar dentro del documento.', [('look',1,'El archivo.'),('fill',2,'Nombre.'),('fill',3,'Fecha.'),('fill',4,'Tercero.'),('fill',5,'Vence.'),('click',6,'Cargar documento.')], 'cu-04'),
 ('h4-02', S, 'Cargado', 'Queda «Cargado» con 4 de 4 datos.', [('look',1,'El documento.'),('look',2,'Cargado.'),('look',3,'4 de 4.'),('click',4,'Resume el folder.')], 'cu-05'),
 ('h4-03', S, 'El resumen de la IA', 'La IA resume con los datos que tiene. Ojo: los títulos y tablas de la respuesta salen como texto crudo («##», «|---|»).', [('look',1,'La pregunta.'),('look',2,'La respuesta.'),('fill',3,'Otra pregunta.')], 'cu-05'),
 ]),
dict(id='h5', titulo='Quién ve la remodelación', perfil=A, res='PASA EN PARTE',
 resumen='El consejo puede ver la remodelación; el personal operativo no.',
 ficha='Consejero: Ver · Personal Operativo: Sin acceso', pasos=[
 ('h5-01', A, 'Permisos del folder', 'Clic derecho en el folder del árbol → «Permisos…».', [('look',1,'Abrir el folder.'),('click',2,'Permisos.')], 'cu-06'),
 ('h5-02', A, 'Las reglas', 'Por rol o por persona: Ver, Ver y subir, Editar, Administrar o Sin acceso. Pasan a las subcarpetas. Ojo: al guardar no sale mensaje.', [('look',1,'Equipo interno.'),('look',4,'Agregar otro.'),('look',5,'Solicitante.'),('click',6,'Guardar.')], 'cu-06'),
 ]),
dict(id='h6', titulo='El acta que no puede faltar', perfil=A, res='PASA EN PARTE',
 resumen='Marcela deja anunciado que el folder debe tener el acta de aprobación de la obra, con el valor aprobado.',
 ficha='Casilla «Acta de aprobación de la obra»', pasos=[
 ('h6-01', A, 'Configurar folders', 'En «Configurar folders» → Estructura: el folder, sus documentos esperados (casillas) y los datos de cada uno. Los cambios se guardan solos.', [('look',1,'El folder.'),('look',2,'La casilla nueva.'),('click',3,'Nuevo documento.'),('click',4,'Agregar campo.')], 'cu-07'),
 ('h6-02', A, 'Un dato nuevo', 'Nombre y tipo del dato: texto, número, moneda, fecha, lista, persona…', [('fill',1,'Nombre.'),('click',2,'Moneda.'),('click',3,'Crear campo.')], 'cu-07'),
 ('h6-03', S, 'Obligatorio', 'La estrella lo vuelve obligatorio: no se podrá cargar el acta sin el valor. Ojo: la casilla del documento en sí no se puede marcar como obligatoria aquí.', [('look',1,'El dato.'),('click',2,'Obligatorio.'),('click',3,'Listo.')], 'cu-07'),
 ]),
dict(id='h7', titulo='Las carpetas de cada tarea', perfil=A, res='PASA',
 resumen='Marcela revisa con qué subcarpetas nace el expediente de cada tarea.',
 ficha='Tareas: Evidencias y Soportes', pasos=[
 ('h7-01', A, 'Expedientes por módulo', 'Para cada módulo: en qué folder nacen sus expedientes y con qué subcarpetas, y si la persona de afuera las ve y sube, solo las lee o no las ve (interna). Solo aplica a los registros nuevos.', [('click',1,'Tareas.'),('look',2,'Folder raíz.'),('fill',3,'Subcarpeta.'),('pick',4,'Qué ve la persona de afuera.'),('click',5,'Agregar.')], 'cu-08'),
 ]),
dict(id='h8', titulo='Compartir con el cerrajero', perfil=A, res='PASA',
 resumen='El cerrajero del gimnasio debe mandar la factura. Marcela le comparte el expediente de la tarea con un enlace, sin crearle usuario.',
 ficha='T-2026-0014 · enlace por 30 días', pasos=[
 ('h8-01', A, 'El expediente de la tarea', 'En la tarea, pestaña «Documentos»: su expediente con sus carpetas.', [('click',1,'Documentos.'),('look',2,'El expediente.'),('look',3,'Abrir expediente.'),('look',4,'Evidencias.'),('click',5,'Compartir.')], 'cu-09'),
 ('h8-02', A, 'Crear el enlace', 'Se ve qué carpetas verá la persona y qué puede hacer en cada una.', [('look',1,'Evidencias.'),('click',3,'Crear enlace.')], 'cu-09'),
 ('h8-03', S, 'El enlace', 'Se copia y se manda por correo o WhatsApp. Vence en 30 días (se puede cambiar la fecha).', [('look',1,'El enlace.'),('click',2,'Copiar.'),('fill',3,'Vence el.'),('look',4,'Aún no lo abren.'),('look',5,'Anular.')], 'cu-09'),
 ]),
dict(id='h9', titulo='El cerrajero manda la factura', perfil=X, res='PASA EN PARTE',
 resumen='El cerrajero abre el enlace en su celular, sin usuario, y envía la factura.',
 ficha='factura-cerradura-gimnasio.pdf', pasos=[
 ('h9-01', X, 'Lo que ve', 'Solo las carpetas compartidas, con lo que puede hacer en cada una.', [('look',1,'Documentos compartidos.'),('look',2,'La tarea.'),('look',5,'Puede ver y enviar.')], 'cu-10'),
 ('h9-02', X, 'Enviado', 'El archivo queda en la carpeta y recibe la confirmación.', [('look',1,'La factura.'),('look',2,'Recibido.')], 'cu-10'),
 ('h9-03', A, 'Marcela la ve', 'En la tarea, Evidencias pasa a 1 de 1 y el enlace cuenta las visitas y los archivos recibidos. Ojo: a nadie le llega un aviso de que llegó un archivo.', [('look',1,'Evidencias 1/1.'),('look',3,'Abierto 1 vez.'),('look',4,'Anular.')], 'cu-10'),
 ]),
dict(id='h10', titulo='Anular el enlace', perfil=A, res='PASA EN PARTE',
 resumen='Ya llegó la factura. Marcela anula el enlace para que nadie más entre.',
 ficha='Enlace anulado', pasos=[
 ('h10-01', A, 'Anulado', 'El enlace deja de abrir y se puede crear otro cuando haga falta.', [('look',1,'Anulado.'),('look',2,'Los anteriores.'),('look',3,'Crear otro.')], 'cu-11'),
 ('h10-02', X, 'Para el de afuera', 'Quien lo abra ve este aviso. Ojo: en la prueba, la dirección directa del archivo siguió descargando después de anular.', [('look',1,'El aviso.')], 'cu-11'),
 ]),
dict(id='h11', titulo='El archivo central', perfil=A, res='PASA',
 resumen='Antes del informe al consejo, Marcela revisa todo lo que se ha subido, venga de donde venga.',
 ficha='6 documentos', pasos=[
 ('h11-01', A, 'Todo en una lista', '«Archivo central» junta los documentos de todos los folders y módulos. Se ve quién lo subió (o si vino del enlace).', [('click',1,'Archivo central.'),('fill',2,'Buscar.'),('look',3,'La factura.'),('look',4,'Dónde está.'),('look',6,'Descargar a Excel.')], 'cu-12'),
 ('h11-02', S, 'Agrupado por módulo', '«Agrupar» → Módulo: cuántos documentos hay de cada parte.', [('click',1,'Agrupar.'),('pick',2,'Módulo.'),('look',3,'Siniestros.')], 'cu-12'),
 ]),
dict(id='h12', titulo='Archivar y restaurar', perfil=A, res='PASA EN PARTE',
 resumen='El informe ya no se usa, pero no se puede botar. Marcela lo archiva y luego lo devuelve.',
 ficha='Informe de los ascensores', pasos=[
 ('h12-01', A, 'Ir a su carpeta', 'Clic derecho en el archivo central → «Abrir la carpeta».', [('look',1,'El documento.'),('look',2,'Abrir.'),('look',3,'Descargar.'),('click',4,'Abrir la carpeta.')], 'cu-13'),
 ('h12-02', A, 'Archivar', 'En miniaturas, el botón de archivar. Archivar no borra: el documento sale de los activos. No pide confirmación ni muestra mensaje.', [('click',1,'Miniaturas.'),('look',2,'El documento.'),('click',3,'Archivar.')], 'cu-13'),
 ('h12-03', A, 'Archivados', 'Aparecen las pestañas Activos y Archivados. «Restaurar» lo devuelve con todas sus versiones.', [('look',1,'Activos 0.'),('click',2,'Archivados.'),('look',3,'Archivado.'),('click',4,'Restaurar.')], 'cu-13'),
 ]),
]
