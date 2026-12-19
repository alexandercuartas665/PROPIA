/* Historias del simulador de Asambleas (todo va bien). Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/asambleas/generar.py */
window.HISTORIAS = [
{ id: "h1", titulo: "Dejar lista la copropiedad", perfil: "Administrador", res: "PASA",
  resumen: "Carlos, el administrador, revisa la configuración de asambleas y registra el consejo de administración y el revisor fiscal.",
  ficha: "Asambleas → Configuración · Órganos de gobierno",
  pasos: [
  { cap: "s05-configuracion", actor: "Administrador", titulo: "La configuración", texto: "«Configuración» define cómo se cierran las votaciones y los plazos de la copropiedad. Se hace una vez y vale para todas las sesiones.", a: [["click", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["click", 7]], cu: "cu-01" },
  { cap: "o01-consejo-buscar", actor: "Administrador", titulo: "El consejo", texto: "«Órganos de gobierno» → «Consejo». Carlos busca a la persona, elige el cargo y la fecha desde la que ejerce.", a: [["look", 1], ["fill", 2], ["click", 3], ["pick", 4], ["look", 5], ["click", 6]], cu: "cu-02" },
  { cap: "o02-consejo-miembros", actor: "Sistema", titulo: "Consejo completo", texto: "Quedan los cuatro miembros con su cargo y fecha. También están las pestañas de comités y revisor fiscal.", a: [["look", 1], ["look", 4], ["look", 5], ["look", 6]], cu: "cu-02" },
  { cap: "o03-revisor-designar", actor: "Administrador", titulo: "El revisor fiscal", texto: "En «Revisor fiscal» elige a la persona, escribe la tarjeta profesional y la fecha de posesión.", a: [["click", 1], ["click", 2], ["fill", 3], ["look", 4], ["click", 5]], cu: "cu-03" },
  { cap: "o04-revisor-designado", actor: "Sistema", titulo: "Revisor designado", texto: "Queda el revisor con su tarjeta y fecha de posesión. Se puede retirar cuando cambie.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-03" }
  ] },
{ id: "h2", titulo: "Convocar la asamblea ordinaria", perfil: "Administrador", res: "PASA",
  resumen: "Carlos crea la Asamblea General Ordinaria 2027 con el asistente de 4 pasos: tipo, fecha, orden del día sugerido por la Ley 675 y puntos con mayoría calificada y elección secreta.",
  ficha: "Asambleas → + Nueva sesión",
  pasos: [
  { cap: "a01-nueva-tipo", actor: "Administrador", titulo: "Tipo y modalidad", texto: "«+ Nueva sesión» abre el asistente. Paso 1: tipo de sesión y modalidad. Cada opción explica qué significa.", a: [["pick", 1], ["look", 2], ["pick", 3], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-04" },
  { cap: "a02-nueva-identificacion", actor: "Administrador", titulo: "Título, fecha y lugar", texto: "Paso 2: título, fecha y hora, lugar y dónde ocurre la reunión virtual: en la sala de Propia o en un enlace externo.", a: [["fill", 1], ["fill", 2], ["fill", 3], ["click", 4], ["look", 5], ["click", 6]], cu: "cu-04" },
  { cap: "a03b-nueva-agregar-punto", actor: "Administrador", titulo: "El orden del día", texto: "Paso 3. Con un clic se carga el orden del día sugerido por la Ley 675. También se agregan o quitan puntos.", a: [["click", 2], ["look", 1], ["look", 3], ["look", 4]], cu: "cu-05" },
  { cap: "a03-nueva-orden-sugerido", actor: "Administrador", titulo: "Cada punto", texto: "Cada punto tiene título, tipo de mayoría, porcentaje, si requiere votación y si el voto es público o secreto.", a: [["look", 1], ["pick", 2], ["look", 3], ["click", 4], ["look", 5], ["look", 6]], cu: "cu-05" },
  { cap: "a05-nueva-punto-calificado", actor: "Administrador", titulo: "Mayoría calificada", texto: "La reforma del reglamento pide mayoría calificada del 70 %, como manda la Ley 675 para ese tema.", a: [["fill", 1], ["pick", 2], ["fill", 3], ["fill", 4], ["look", 5]], cu: "cu-06" },
  { cap: "a04-nueva-eleccion-secreta", actor: "Administrador", titulo: "Elección secreta", texto: "La elección del consejo se vota por planchas y en secreto: se escriben las opciones separadas por coma.", a: [["fill", 1], ["pick", 2], ["look", 3]], cu: "cu-06" },
  { cap: "a06-nueva-revisar", actor: "Administrador", titulo: "Revisar y crear", texto: "Paso 4: revisa todo antes de crear. La sesión queda en Borrador.", a: [["look", 1], ["look", 3]], cu: "cu-04" },
  { cap: "b01-ficha-borrador", actor: "Sistema", titulo: "La sesión en Borrador", texto: "Se abre la ficha de la sesión. En Borrador el orden del día se puede editar; al citar queda fijo.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7], ["look", 8], ["look", 9]], cu: "cu-07" },
  { cap: "b02-editar-punto", actor: "Administrador", titulo: "Editar un punto", texto: "Carlos corrige el punto del presupuesto: le pone la cuota con incremento del 6 % y guarda.", a: [["look", 1], ["look", 3], ["look", 7]], cu: "cu-07" }
  ] },
{ id: "h3", titulo: "Citar, poderes y enlaces de voto", perfil: "Administrador", res: "PASA",
  resumen: "Carlos cita la sesión: se registran los 605 participantes, la convocatoria queda en Documentos, se registran poderes y se envían los enlaces de voto por correo.",
  ficha: "Ficha de la sesión → Citar · Participantes",
  pasos: [
  { cap: "b03-citada-documentos", actor: "Sistema", titulo: "Sesión citada", texto: "«Citar» registra a los participantes y guarda la convocatoria en el expediente de la sesión.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5], ["look", 6], ["look", 7]], cu: "cu-08" },
  { cap: "c01-participantes", actor: "Administrador", titulo: "Los participantes", texto: "Una fila por unidad con su propietario y coeficiente. A la derecha, los poderes.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["click", 6]], cu: "cu-09" },
  { cap: "c02-registrar-poder", actor: "Administrador", titulo: "Registrar un poder", texto: "Mauricio (1-0102) le da poder a Carolina. Se elige la unidad, el apoderado y el medio.", a: [["pick", 1], ["click", 2], ["pick", 3], ["click", 4]], cu: "cu-10" },
  { cap: "c03-poderes", actor: "Administrador", titulo: "Aprobar poderes", texto: "Cada poder queda Pendiente hasta que la administración lo revisa y lo aprueba.", a: [["look", 1], ["look", 3], ["click", 4], ["look", 5]], cu: "cu-10" },
  { cap: "d01-enviar-enlaces", actor: "Administrador", titulo: "Enviar los enlaces", texto: "«Enviar enlaces de voto» explica a quién le llega: propietarios y apoderados. Residentes y arrendatarios no votan.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-11" },
  { cap: "d02-enlaces-enviados", actor: "Sistema", titulo: "Correos en camino", texto: "Salen en segundo plano: 217 correos. Avisa quién no tiene correo registrado para llamarlo.", a: [["look", 1], ["look", 2]], cu: "cu-11" }
  ] },
{ id: "h4", titulo: "Carolina abre su enlace", perfil: "Propietaria", res: "PASA",
  resumen: "Carolina, propietaria de la 1-0101 y apoderada de la 1-0102, abre su enlace desde el celular, ve el quórum y registra su asistencia cuando abren la sala.",
  ficha: "Enlace de voto (celular)",
  pasos: [
  { cap: "v01-publico-antes", actor: "Propietaria", titulo: "Antes de abrir", texto: "Carolina abre el enlace antes de la hora. Ve sus unidades y el quórum en vivo. La sala todavía está cerrada.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-12" },
  { cap: "v02-publico-sala-abierta", actor: "Propietaria", titulo: "La sala abrió", texto: "Ya en curso, puede entrar a la sala virtual o solo registrar asistencia de cada unidad.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4], ["look", 5]], cu: "cu-13" },
  { cap: "v03-publico-presente", actor: "Propietaria", titulo: "Presente", texto: "Sus dos unidades quedan presentes y el quórum sube. «Me retiro» deja constancia de la salida.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5]], cu: "cu-13" }
  ] },
{ id: "h5", titulo: "Abrir la sala e instalar", perfil: "Administrador", res: "PASA",
  resumen: "Carlos abre la sala, marca la asistencia de quienes llegan al salón, y con quórum instala la asamblea con presidenta y secretario.",
  ficha: "Ficha de la sesión → Abrir sala · Instalar",
  pasos: [
  { cap: "e01-abrir-sala-antes", actor: "Administrador", titulo: "Abrir antes de la hora", texto: "Si se abre antes de la hora programada, pide confirmar.", a: [["look", 1], ["click", 2]], cu: "cu-14" },
  { cap: "e02-sala-abierta", actor: "Sistema", titulo: "Sesión en curso", texto: "La sesión pasa a En curso. La sala virtual está lista para el moderador; al lado, las votaciones y quién está en la sala.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 7], ["look", 8]], cu: "cu-14" },
  { cap: "e03-checkin-presencial", actor: "Administrador", titulo: "Asistencia en el salón", texto: "Para quien llega al salón, Carlos marca «Presente» en la fila de su unidad. El quórum se actualiza solo.", a: [["click", 3], ["look", 4], ["look", 5]], cu: "cu-15" },
  { cap: "f01-instalar", actor: "Administrador", titulo: "Instalar la asamblea", texto: "Con quórum, la asamblea designa presidenta y secretario, que luego firman el acta (Ley 675 art. 47).", a: [["look", 1], ["pick", 2], ["pick", 3], ["click", 4]], cu: "cu-16" },
  { cap: "f02-instalada", actor: "Sistema", titulo: "Asamblea instalada", texto: "Queda la hora y el quórum de instalación. Ya se pueden tratar los puntos.", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-16" }
  ] },
{ id: "h6", titulo: "La sala virtual", perfil: "Administrador", res: "PASA EN PARTE",
  resumen: "Carlos entra como moderador. Carolina pide la palabra desde su celular, Carlos se la da y escribe en el chat de la sala.",
  ficha: "Ficha de la sesión → Sala virtual",
  pasos: [
  { cap: "h01-sala-moderador", actor: "Administrador", titulo: "Entrar como moderador", texto: "Dentro de la sala: micrófono, cámara, compartir pantalla, grabar y transcribir. Si el navegador no da permiso de micrófono, lo avisa y entra sin audio.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["look", 5], ["look", 6], ["look", 7]], cu: "cu-17" },
  { cap: "v08-publico-en-sala", actor: "Propietaria", titulo: "Carolina en la sala", texto: "Carolina entra desde el celular. Ve al moderador y puede pedir la palabra.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-18" },
  { cap: "h02-palabra-pedida", actor: "Administrador", titulo: "Pedido de palabra", texto: "A Carlos le llega el pedido con el nombre y las unidades de Carolina.", a: [["look", 1], ["click", 2], ["look", 3], ["look", 4]], cu: "cu-18" },
  { cap: "v09-publico-tiene-palabra", actor: "Propietaria", titulo: "Tiene la palabra", texto: "En su celular le avisa que tiene la palabra y que active el micrófono.", a: [["look", 1], ["click", 2]], cu: "cu-18" },
  { cap: "h03-palabra-dada", actor: "Administrador", titulo: "Terminar la intervención", texto: "Carlos ve quién tiene la palabra y la termina cuando acaba.", a: [["look", 1], ["click", 2]], cu: "cu-18" },
  { cap: "h04-chat-sala", actor: "Administrador", titulo: "El chat", texto: "Carlos escribe en el chat de la sala. Queda con hora.", a: [["look", 2], ["look", 3]], cu: "cu-19" }
  ] },
{ id: "h7", titulo: "Tratar los puntos y votar", perfil: "Administrador", res: "PASA EN PARTE",
  resumen: "Se tratan los 9 puntos: unos sin votación, otros con voto por celular, voto de la sala en bloque, voto asistido, mayoría calificada y la elección secreta del consejo.",
  ficha: "Ficha de la sesión → Orden del día",
  pasos: [
  { cap: "f03-punto-en-discusion", actor: "Administrador", titulo: "Punto sin votación", texto: "«Iniciar punto» lo pone en discusión. Los que no requieren votación se marcan tratados.", a: [["look", 1]], cu: "cu-20" },
  { cap: "f04-punto-iniciado", actor: "Administrador", titulo: "Abrir la votación", texto: "El punto 3 pide mayoría simple del 50 %. «Abrir votación» lo pone a votar.", a: [["look", 1], ["click", 2]], cu: "cu-21" },
  { cap: "v04-publico-votar", actor: "Propietaria", titulo: "Votar desde el celular", texto: "A Carolina le aparece el punto con los botones para cada una de sus unidades.", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-22" },
  { cap: "v05-publico-confirmar-voto", actor: "Propietaria", titulo: "Confirmar", texto: "Antes de enviar avisa que el voto no se puede cambiar.", a: [["look", 1], ["click", 2]], cu: "cu-22" },
  { cap: "v06-publico-voto-registrado", actor: "Propietaria", titulo: "Voto registrado", texto: "Queda «Voto registrado: Sí». Si una unidad no ha registrado asistencia, se lo pide antes de votar.", a: [["look", 1], ["look", 2]], cu: "cu-22" },
  { cap: "g01-votos-sala-bloque", actor: "Administrador", titulo: "Votos del salón en bloque", texto: "Para los que están en el salón, Carlos registra el voto de cada unidad presente. «Todos: Sí» marca a todos y luego se corrige uno por uno.", a: [["look", 1], ["click", 2], ["look", 3], ["click", 4]], cu: "cu-23" },
  { cap: "g04-voto-asistido", actor: "Administrador", titulo: "Voto asistido", texto: "Si alguien vota a viva voz, Carlos pulsa la opción y elige su unidad.", a: [["look", 1], ["pick", 2], ["click", 3]], cu: "cu-24" },
  { cap: "g02-votacion-abierta", actor: "Administrador", titulo: "Cerrar la votación", texto: "Con los 503 votos, Carlos cierra la votación.", a: [["look", 2], ["look", 3], ["click", 4], ["look", 5]], cu: "cu-21" },
  { cap: "g03-resultado-aprobado", actor: "Sistema", titulo: "Resultado", texto: "Aprobado con el 79,53 % de los coeficientes presentes, con el detalle por opción.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-21" },
  { cap: "g05-calificada-aprobada", actor: "Sistema", titulo: "Mayoría calificada", texto: "La reforma del reglamento pasa con más del 70 % de los coeficientes del total de la copropiedad.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-25" },
  { cap: "v07-publico-eleccion-secreta", actor: "Propietaria", titulo: "Elección secreta", texto: "En la elección del consejo, Carolina ve que el voto es secreto: nadie ve por quién votó.", a: [["look", 1], ["look", 2], ["click", 3], ["look", 4]], cu: "cu-26" },
  { cap: "g06-bloque-planchas", actor: "Administrador", titulo: "Planchas en el salón", texto: "En el salón, el bloque trae una columna por plancha. Carlos marca la de cada unidad según las papeletas.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-26" },
  { cap: "g07-eleccion-resultado", actor: "Sistema", titulo: "Plancha elegida", texto: "Al cerrar, la Plancha 1 queda «Elegido» con el 61,58 %.", a: [["look", 1], ["look", 2]], cu: "cu-26" }
  ] },
{ id: "h8", titulo: "Cerrar la sesión y el acta", perfil: "Administrador", res: "PASA EN PARTE",
  resumen: "Carlos cierra la sesión. Propia arma el borrador del acta con todo lo que pasó; Carlos lo corrige y lo envía a firma.",
  ficha: "Ficha de la sesión → Cerrar sesión · Acta",
  pasos: [
  { cap: "i01-cerrar-sesion", actor: "Administrador", titulo: "Cerrar la sesión", texto: "Muestra el quórum de instalación. Si hace falta, se corrige dejando la justificación en el acta.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-27" },
  { cap: "j01-acta-borrador", actor: "Sistema", titulo: "Borrador del acta", texto: "Queda el acta numerada con los asistentes, el quórum, cada punto y sus votos. Se puede editar, rehacer con IA o enviar a firma.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-28" },
  { cap: "j02-acta-editar", actor: "Administrador", titulo: "Editar el acta", texto: "Carlos completa lo que pidió Carolina en proposiciones y varios, y guarda.", a: [["look", 1], ["look", 2]], cu: "cu-29" },
  { cap: "j03-enviar-a-firma", actor: "Administrador", titulo: "Enviar a firma", texto: "Se arma el PDF y se crea una solicitud en Firmas: primero la presidenta, después el secretario.", a: [["look", 1], ["click", 2]], cu: "cu-30" },
  { cap: "j04-acta-en-firma", actor: "Sistema", titulo: "En firma", texto: "El acta queda En firma con su número de solicitud. Ya no se puede cambiar el texto.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-30" }
  ] },
{ id: "h9", titulo: "La presidenta y el secretario firman", perfil: "Presidenta", res: "PASA",
  resumen: "Valentina y Julián firman el acta desde su enlace con un código de un solo uso, en orden: primero la presidenta y luego el secretario.",
  ficha: "Firmas → solicitud del acta",
  pasos: [
  { cap: "k01-firmantes-externos", actor: "Administrador", titulo: "Los firmantes", texto: "En Firmas, la presidenta tiene el turno; el secretario espera. Carlos puede copiar el enlace de cada uno.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4]], cu: "cu-31" },
  { cap: "k02-firma-publica", actor: "Presidenta", titulo: "Valentina abre el enlace", texto: "Ve el acta, su rol de presidenta y el botón para revisar y firmar.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-31" },
  { cap: "k03-firmar-con-codigo", actor: "Presidenta", titulo: "Firmar con código", texto: "Le llega un código de un solo uso. Lo escribe y firma.", a: [["look", 1], ["click", 5]], cu: "cu-31" },
  { cap: "k04-firma-secuencial-turno", actor: "Sistema", titulo: "Turno del secretario", texto: "Con la firma de Valentina, el turno pasa a Julián.", a: [["look", 1], ["look", 2]], cu: "cu-31" },
  { cap: "k05-todos-firmaron", actor: "Secretario", titulo: "Todos firmaron", texto: "Julián firma igual. Al terminar, cualquiera de los dos descarga el documento sellado.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-31" }
  ] },
{ id: "h10", titulo: "Publicar el acta", perfil: "Administrador", res: "PASA EN PARTE",
  resumen: "El acta vuelve firmada a la sesión. Carlos la publica: el PDF queda en Documentos y se prepara un comunicado para los propietarios.",
  ficha: "Ficha de la sesión → Acta · Documentos",
  pasos: [
  { cap: "l01-acta-firmada", actor: "Sistema", titulo: "Acta firmada", texto: "Queda la fecha, quién firmó, la huella del documento y el plazo para publicarla (20 días hábiles, art. 47).", a: [["look", 2], ["click", 3]], cu: "cu-32" },
  { cap: "l02-acta-publicada", actor: "Sistema", titulo: "Publicada", texto: "El PDF firmado queda en Documentos y el comunicado queda en borrador en Comunicaciones, listo para revisar y enviar.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-32" },
  { cap: "l03-documentos-expediente", actor: "Administrador", titulo: "Documentos de la sesión", texto: "La pestaña Documentos ya muestra 2 archivos: la convocatoria y el acta firmada.", a: [["look", 1], ["click", 2]], cu: "cu-33" },
  { cap: "l04-expediente-sesion", actor: "Administrador", titulo: "El expediente", texto: "Las dos piezas quedan en el expediente de la sesión, solo de lectura.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-33" },
  { cap: "l05-comunicado-borrador", actor: "Administrador", titulo: "El comunicado", texto: "En Comunicaciones queda el borrador para los propietarios. No sale solo: Carlos lo revisa y lo envía.", a: [["look", 1], ["look", 2]], cu: "cu-34" },
  { cap: "v10-publico-cerrada", actor: "Propietaria", titulo: "Carolina ve los resultados", texto: "Desde su mismo enlace, Carolina ve la sesión cerrada, el resultado de cada punto y su voto.", a: [["look", 1], ["look", 2]], cu: "cu-35" }
  ] }
];
