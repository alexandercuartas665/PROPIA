/* Historias del simulador de Servicios publicos. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/servicios/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "Configurar el teléfono de la portería", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela agrega el servicio de teléfono fijo de la portería: lo crea en la tabla, PROPIA la frena con un dato mal puesto, y luego le define los topes en la ficha.",
  ficha: "Teléfono portería · Claro Hogar · 8090-776655",
  pasos: [
  { cap: "s01-config", actor: "Administración", titulo: "La pantalla", texto: "Marcela abre Gestión Operativa → Servicios Públicos. En «Configuración» están los servicios de la copropiedad, uno por fila.", a: [["look", 2], ["look", 6], ["click", 7]], cu: "cu-01" },
  { cap: "h1-01", actor: "Administración", titulo: "La fila de alta", texto: "Se abre una fila vacía al final de la tabla para escribir ahí mismo.", a: [["look", 2]], cu: "cu-01" },
  { cap: "h1-02", actor: "Administración", titulo: "Nombre, tipo, prestador y referencia", texto: "Escribe el nombre, elige el tipo, la empresa que presta el servicio y la referencia del contrato: el número que trae el recibo. Con ese número la IA reconoce los recibos.", a: [["fill", 1], ["pick", 2], ["fill", 3], ["fill", 4]], cu: "cu-01" },
  { cap: "h1-03", actor: "Sistema", titulo: "Un dato que no cuadra", texto: "Marcela puso 40 como día de pago. PROPIA no guarda y avisa: el día va de 1 a 31.", a: [["look", 1], ["fill", 2]], cu: "cu-01" },
  { cap: "h1-04", actor: "Sistema", titulo: "Servicio creado", texto: "Con el día corregido, la fila queda guardada y resaltada. El próximo pago lo calcula PROPIA. Ojo: el valor mínimo (90.000) quedó mayor que el máximo (70.000) y la fila lo guardó igual.", a: [["look", 1]], cu: "cu-01" },
  { cap: "h1-05", actor: "Administración", titulo: "Abre la ficha", texto: "Pasa el ratón por la fila y pulsa el icono de flechas.", a: [["click", 1]], cu: "cu-02" },
  { cap: "h1-06", actor: "Administración", titulo: "La ficha del servicio", texto: "Arriba los datos del servicio, luego el pago, los topes para alertas y el último recibo.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-02" },
  { cap: "h1-07", actor: "Sistema", titulo: "La ficha sí revisa los topes", texto: "Al pulsar «Guardar», la ficha no deja pasar un mínimo mayor que el máximo.", a: [["look", 1], ["fill", 2], ["fill", 3]], cu: "cu-02" },
  { cap: "h1-08", actor: "Administración", titulo: "Los topes correctos", texto: "Marcela corrige: entre $60.000 y $90.000 al mes, y entre 600 y 1.200 minutos. Anota el método de pago y guarda.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["fill", 4], ["fill", 5], ["click", 6]], cu: "cu-02" },
  { cap: "h1-09", actor: "Administración", titulo: "Editar en la tabla", texto: "Cualquier dato se cambia directo en la celda: escribe y sal de la celda. Aquí se completa el nombre del prestador de internet.", a: [["fill", 1]], cu: "cu-03" }
  ] },
{ id: "h2", titulo: "Crear servicios subiendo una factura", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Llega la primera factura del gas. Marcela la sube y la IA crea el servicio y guarda el mes. Luego sube una factura de internet que ya estaba registrada.",
  ficha: "Gas natural · Gases del Valle · 7788990011",
  pasos: [
  { cap: "h2-01", actor: "Administración", titulo: "Crear servicios con IA", texto: "En «Configuración», la tarjeta «Crear servicios con IA» recibe una o varias facturas. Pulsa «Subir facturas» y elige el PDF.", a: [["look", 1], ["click", 2]], cu: "cu-04" },
  { cap: "h2-02", actor: "Sistema", titulo: "Servicio creado", texto: "La IA lee la factura, crea el servicio de gas con su prestador, referencia y día de pago, y guarda el recibo de noviembre. El nombre lo arma con el tipo y la referencia; se puede cambiar en la celda.", a: [["look", 1]], cu: "cu-04" },
  { cap: "h2-04", actor: "Sistema", titulo: "Una factura que ya estaba", texto: "La factura de internet de noviembre ya estaba registrada: aquí no se reemplaza. «Limpiar» borra la lista de resultados.", a: [["look", 1], ["click", 2]], cu: "cu-04" }
  ] },
{ id: "h3", titulo: "El recibo del mes: luz y aseo en una factura", perfil: "Administración", res: "PASA",
  resumen: "La empresa de servicios manda una sola factura con la energía y el aseo. Marcela la sube; la IA la parte en dos, crea el servicio de aseo que faltaba y guarda los dos recibos.",
  ficha: "Energía zonas comunes + Aseo · Contrato 4433221100",
  pasos: [
  { cap: "h3-01", actor: "Administración", titulo: "La pestaña de recibos", texto: "En «Recibos y consumo (IA)» se cargan los recibos y se ve el historial de cada servicio.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-05" },
  { cap: "h3-02", actor: "Sistema", titulo: "La IA lo lee", texto: "El recibo entra a la cola y pasa por cuatro pasos: subir, leer, encontrar los datos y validar contra los servicios.", a: [["look", 1]], cu: "cu-06" },
  { cap: "h3-03", actor: "Sistema", titulo: "Es de la copropiedad", texto: "La referencia coincide con la de «Energía zonas comunes». La IA trae el periodo, las lecturas, el consumo, el valor y el desglose. Abajo están «Descartar» y «Confirmar y registrar».", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-06" },
  { cap: "h3-04", actor: "Sistema", titulo: "Falta el servicio de aseo", texto: "La misma factura cobra el aseo, pero la copropiedad no tiene ese servicio. PROPIA ofrece crearlo con la misma referencia.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-07" },
  { cap: "h3-05", actor: "Administración", titulo: "Confirma el aseo", texto: "El servicio quedó creado, todavía sin topes. Revisa los datos y pulsa «Confirmar y registrar».", a: [["look", 2], ["look", 3], ["click", 4]], cu: "cu-07" },
  { cap: "h3-06", actor: "Sistema", titulo: "El historial", texto: "Cada servicio muestra la gráfica de los últimos recibos con la banda de topes, y abajo la lista mes a mes.", a: [["look", 1], ["look", 2]], cu: "cu-08" },
  { cap: "h3-06b", actor: "Sistema", titulo: "Mes a mes", texto: "Cada mes dice consumo, valor, si quedó en rango, si se leyó con IA o a mano y su documento.", a: [["look", 2], ["click", 3], ["click", 4], ["click", 5]], cu: "cu-08" },
  { cap: "h3-07", actor: "Sistema", titulo: "El desglose en la lista", texto: "La flecha abre el desglose del mes ahí mismo: lecturas y cada cobro.", a: [["look", 2]], cu: "cu-08" },
  { cap: "h3-08", actor: "Sistema", titulo: "El desglose en ventana", texto: "«Desglose» abre el mismo detalle en una ventana, con el origen, el documento y la opción de eliminar ese recibo.", a: [["look", 1], ["look", 3], ["click", 4]], cu: "cu-08" }
  ] },
{ id: "h4", titulo: "La luz se dispara en diciembre", perfil: "Administración", res: "PASA",
  resumen: "El recibo de energía de diciembre llega por $5.200.000. Al registrarlo, PROPIA avisa en la pantalla, en la campana y en el Inicio. Marcela lo marca como atendido.",
  ficha: "Energía zonas comunes · dic 2026 · Sobre el tope",
  pasos: [
  { cap: "h4-01", actor: "Sistema", titulo: "Sobre el tope", texto: "La IA compara el recibo con los topes y dice cuánto se pasó, en valor y en consumo. Abajo, «Confirmar y registrar».", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-09" },
  { cap: "h4-02", actor: "Sistema", titulo: "La alerta", texto: "Al confirmar, PROPIA registra el recibo y avisa que quedó sobre el tope.", a: [["look", 1]], cu: "cu-09" },
  { cap: "h4-03", actor: "Sistema", titulo: "En rojo", texto: "El indicador de servicios fuera de tope sube a 1, el servicio tiene un punto rojo y el historial dice por qué.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-09" },
  { cap: "h4-04", actor: "Sistema", titulo: "La campana", texto: "Los administradores reciben la notificación en la campana.", a: [["click", 1], ["look", 2]], cu: "cu-09" },
  { cap: "h4-05", actor: "Administración", titulo: "En el Inicio", texto: "La alerta también sale en el Inicio, en «Alertas críticas». Cuando se atiende, Marcela pulsa «Marcar como atendida» y desaparece.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-09" }
  ] },
{ id: "h5", titulo: "Recibos que no se deben registrar", perfil: "Administración", res: "PASA",
  resumen: "Marcela sube dos recibos a la vez: la foto de un recibo de otro conjunto y una factura de internet repetida. PROPIA reconoce los dos casos. Luego prueba un recibo de ejemplo.",
  ficha: "Bandeja de recibos por revisar",
  pasos: [
  { cap: "h5-01", actor: "Sistema", titulo: "Varios a la vez", texto: "Se pueden subir varios recibos (PDF o foto). Cada uno queda en «Recibos por revisar» y el indicador cuenta cuántos faltan.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-10" },
  { cap: "h5-02", actor: "Sistema", titulo: "No es de la copropiedad", texto: "La referencia de la foto no es de ningún servicio del conjunto y el titular es otro. No se registra. Si sí es tuyo, «Es nuestro» lo agrega como servicio.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-11" },
  { cap: "h5-03", actor: "Sistema", titulo: "Ya había un recibo", texto: "Internet de noviembre ya estaba registrado. Aquí PROPIA avisa que, si confirmas, lo reemplaza. Marcela lo descarta.", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-12" },
  { cap: "h5-04", actor: "Administración", titulo: "Un recibo de ejemplo", texto: "Para practicar sin recibo a la mano, PROPIA arma recibos de ejemplo con los servicios del conjunto.", a: [["look", 1], ["click", 2]], cu: "cu-13" },
  { cap: "h5-05", actor: "Sistema", titulo: "El ejemplo listo", texto: "El recibo de ejemplo pasa por el mismo camino y se puede registrar.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-13" }
  ] },
{ id: "h6", titulo: "Un recibo de papel y una reclamación", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "El recibo del teléfono llega en papel. Marcela lo registra a mano, se equivoca y lo registra dos veces, borra el repetido y radica una reclamación por cobros que no cuadran.",
  ficha: "Teléfono portería · nov 2026",
  pasos: [
  { cap: "h6-01", actor: "Administración", titulo: "Sin recibos todavía", texto: "En la pestaña de recibos elige el teléfono: aún no tiene historial. Pulsa «Registrar a mano».", a: [["click", 1], ["look", 2], ["click", 3]], cu: "cu-14" },
  { cap: "h6-02", actor: "Administración", titulo: "El formulario", texto: "Año, mes, consumo, valor, si es confirmado o estimado, y una nota. El botón de confirmar es el chulo de arriba.", a: [["pick", 1], ["fill", 2], ["fill", 3], ["pick", 4], ["fill", 5], ["click", 6]], cu: "cu-14" },
  { cap: "h6-03", actor: "Sistema", titulo: "Registrado", texto: "El mes queda en el historial con origen «Manual».", a: [["look", 2], ["look", 3]], cu: "cu-14" },
  { cap: "h6-04", actor: "Sistema", titulo: "El mes dos veces", texto: "Marcela lo registró otra vez por error y PROPIA lo aceptó: quedan dos noviembres. Lo borra con la caneca.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-15" },
  { cap: "h6-05", actor: "Administración", titulo: "Confirma", texto: "Solo se borra ese mes; el servicio y los otros meses no cambian.", a: [["look", 1], ["click", 2]], cu: "cu-15" },
  { cap: "h6-06", actor: "Administración", titulo: "Reclamaciones", texto: "El recibo cobra llamadas a celular que la portería no hace. Debajo del historial está «Reclamaciones».", a: [["click", 1]], cu: "cu-16" },
  { cap: "h6-07", actor: "Administración", titulo: "Nueva reclamación", texto: "Motivo, número de radicado que dio el prestador y descripción. El chulo «Radicar» se activa cuando hay motivo.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["click", 4]], cu: "cu-16" },
  { cap: "h6-08", actor: "Sistema", titulo: "Queda en el servicio", texto: "La reclamación aparece con su radicado, la fecha y la descripción.", a: [["look", 1], ["pick", 2], ["look", 3]], cu: "cu-16" },
  { cap: "h6-09", actor: "Administración", titulo: "Cambia el estado", texto: "Cuando el prestador responde, cambia el estado: En trámite, Resuelta o Rechazada.", a: [["pick", 1], ["look", 2]], cu: "cu-16" }
  ] },
{ id: "h7", titulo: "La tabla de servicios al derecho y al revés", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "Marcela busca, filtra, agrupa con totales, ordena por próximo pago, muestra columnas, descarga a Excel, crea un dato propio y usa los menús de la tabla.",
  ficha: "6 servicios · Datos de prueba",
  pasos: [
  { cap: "h7-01", actor: "Administración", titulo: "Buscar", texto: "El buscador mira el nombre, el prestador y la referencia. Con la referencia de la factura combinada salen la energía y el aseo.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-17" },
  { cap: "h7-02", actor: "Administración", titulo: "Filtrar", texto: "En «Filtros»: Valor máximo «esta vacío» Y Último recibo mayor que 500.000. Es decir, servicios sin tope que cobran mucho.", a: [["pick", 1], ["pick", 2], ["pick", 3], ["pick", 4], ["pick", 5], ["fill", 6]], cu: "cu-17" },
  { cap: "h7-03", actor: "Sistema", titulo: "El resultado", texto: "Queda solo el gas: no tiene topes y su recibo fue de $520.000.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-17" },
  { cap: "h7-04", actor: "Administración", titulo: "Agrupar", texto: "En «Agrupar» → «Agregar agrupación», elige Periodicidad.", a: [["click", 1], ["pick", 2]], cu: "cu-18" },
  { cap: "h7-05", actor: "Sistema", titulo: "Totales por grupo", texto: "Cada grupo dice cuántos servicios tiene y suma los valores. Los mensuales suman $6.425.000 en el último recibo.", a: [["look", 1], ["look", 3]], cu: "cu-18" },
  { cap: "h7-06", actor: "Administración", titulo: "Ordenar", texto: "En «Ordenar» elige Próximo pago: primero los que se vencen antes.", a: [["click", 1], ["pick", 2], ["look", 3], ["look", 4]], cu: "cu-19" },
  { cap: "h7-07", actor: "Administración", titulo: "Columnas", texto: "En «Columnas», el ojo muestra u oculta; las flechas cambian el orden; «Restablecer» vuelve al inicio. Aquí se muestra «Consumo mín.».", a: [["click", 1], ["click", 2], ["look", 3], ["look", 4]], cu: "cu-20" },
  { cap: "h7-08", actor: "Administración", titulo: "Descargar", texto: "El botón de descarga saca la tabla, tal como la ves, a Excel o CSV.", a: [["click", 1], ["click", 2], ["look", 3]], cu: "cu-21" },
  { cap: "h7-09", actor: "Administración", titulo: "Un dato propio", texto: "El «+» al final de los encabezados crea un campo nuevo para todos los servicios.", a: [["click", 1]], cu: "cu-22" },
  { cap: "h7-10", actor: "Administración", titulo: "Nombre y tipo", texto: "Marcela crea «Cobro en la cuota de administración», de tipo Sí / No.", a: [["fill", 1], ["click", 2], ["click", 3]], cu: "cu-22" },
  { cap: "h7-11", actor: "Sistema", titulo: "La columna nueva", texto: "Sale al final de la tabla; se marca directo en la celda.", a: [["look", 1], ["click", 2], ["click", 3]], cu: "cu-22" },
  { cap: "h7-12", actor: "Administración", titulo: "El clic derecho", texto: "Sobre una fila: abrir el servicio, copiar su enlace, ver sus recibos, cargar un recibo o eliminarlo.", a: [["look", 1], ["look", 2], ["click", 3], ["click", 4], ["look", 5], ["look", 6]], cu: "cu-23" },
  { cap: "h7-13", actor: "Sistema", titulo: "Directo a sus recibos", texto: "«Ver recibos y consumo» lleva a la pestaña de recibos con ese servicio elegido.", a: [["look", 1], ["look", 2]], cu: "cu-23" },
  { cap: "h7-14", actor: "Sistema", titulo: "El enlace abre la ficha", texto: "Quien abre el enlace copiado llega a la ficha del servicio.", a: [["look", 1], ["look", 2]], cu: "cu-23" },
  { cap: "h7-15", actor: "Administración", titulo: "El menú de la columna", texto: "La flecha de cada encabezado abre sus opciones. «Editar campo» cambia el nombre que se ve.", a: [["click", 1], ["click", 2], ["look", 3]], cu: "cu-24" },
  { cap: "h7-16", actor: "Administración", titulo: "Otro nombre", texto: "Escribe cómo quieres que se llame la columna en tu copropiedad. Vacío vuelve al nombre original.", a: [["fill", 1], ["click", 2]], cu: "cu-24" }
  ] },
{ id: "h8", titulo: "Quitar servicios", perfil: "Administración", res: "PASA EN PARTE",
  resumen: "El conjunto cambia de operador de teléfono y el gas se factura ahora por otro contrato. Marcela elimina los dos servicios de una vez.",
  ficha: "Teléfono portería y Gas zonas comunes",
  pasos: [
  { cap: "h8-01", actor: "Administración", titulo: "Marca y elimina", texto: "Marca las casillas; arriba aparece la barra con «Eliminar».", a: [["look", 3], ["click", 4]], cu: "cu-25" },
  { cap: "h8-02", actor: "Administración", titulo: "Confirma", texto: "El aviso explica que se borra el servicio con su historial, y que los recibos nuevos con esa referencia ya no se reconocerán.", a: [["look", 1], ["click", 2]], cu: "cu-25" },
  { cap: "h8-03", actor: "Sistema", titulo: "Listo", texto: "Quedan 4 servicios configurados.", a: [["look", 1]], cu: "cu-25" }
  ] }
];
