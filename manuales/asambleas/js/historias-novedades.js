/* Historias del simulador de Asambleas (novedades). Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/asambleas/generar.py */
window.HISTORIAS = [
{ id: "h11", titulo: "Fechas que no sirven", perfil: "Administrador", res: "PASA",
  resumen: "Carlos intenta convocar con una fecha que ya pasó y con menos días que el plazo de citación. El asistente dice qué está mal. Una extraordinaria sí se puede citar con aviso.",
  ficha: "Asambleas → + Nueva sesión",
  pasos: [
  { cap: "n26-asistente-fecha-pasada", actor: "Administrador", titulo: "Fecha pasada", texto: "Con una fecha anterior a hoy no deja seguir y dice por qué.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-36" },
  { cap: "n27-asistente-plazo-ordinaria", actor: "Administrador", titulo: "Plazo de citación", texto: "Una ordinaria a 3 días no cumple el plazo de 5 días: lo dice con los números.", a: [["fill", 1], ["look", 2], ["look", 3]], cu: "cu-37" },
  { cap: "p01-extraordinaria-revisar", actor: "Administrador", titulo: "Una extraordinaria", texto: "Para la reparación de fachada, Carlos crea una extraordinaria virtual con un punto de mayoría calificada.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-38" },
  { cap: "n10-plazo-citacion-aviso", actor: "Administrador", titulo: "Citar dentro del plazo", texto: "La extraordinaria es en 2 días. La ficha lo advierte; al citar pide confirmar «¿Citar de todos modos?».", a: [["look", 1], ["click", 2], ["look", 3]], cu: "cu-38" }
  ] },
{ id: "h12", titulo: "Datos que no cuadran", perfil: "Administrador", res: "PASA EN PARTE",
  resumen: "Al citar, Propia avisa que los coeficientes no suman 100 %. Al enviar enlaces, avisa que el correo de la plataforma no está configurado.",
  ficha: "Ficha de la sesión → Citar · Enviar enlaces",
  pasos: [
  { cap: "n01-coeficientes-no-suman", actor: "Sistema", titulo: "Coeficientes que no suman", texto: "Los coeficientes de la copropiedad suman 103,63 %. El quórum y los votos se calculan sobre esa suma; hay que corregirlos en Unidades Privadas.", a: [["look", 1], ["look", 2], ["look", 4]], cu: "cu-39" },
  { cap: "n02-enlaces-sin-correo", actor: "Sistema", titulo: "Sin correo saliente", texto: "Si el correo de la plataforma no está configurado, no envía ninguno y lo dice. No envía a medias.", a: [["look", 1], ["look", 2]], cu: "cu-40" }
  ] },
{ id: "h13", titulo: "Poderes con problemas", perfil: "Administrador", res: "PASA EN PARTE",
  resumen: "Carlos intenta registrar un poder a la misma propietaria, rechaza otro y trata de registrar dos para la misma unidad.",
  ficha: "Ficha de la sesión → Participantes → Poderes",
  pasos: [
  { cap: "n11-poder-mismo-propietario", actor: "Administrador", titulo: "Poder a sí misma", texto: "Carolina no puede ser apoderada de su propia unidad.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-41" },
  { cap: "n12-poder-rechazado", actor: "Administrador", titulo: "Rechazar un poder", texto: "«Rechazar» deja el poder en Rechazado. Después se puede registrar otro para la misma unidad.", a: [["look", 1], ["click", 3]], cu: "cu-42" },
  { cap: "n13-poder-repetido", actor: "Administrador", titulo: "Dos poderes para una unidad", texto: "Mientras haya uno pendiente o aprobado, no deja registrar otro.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-43" }
  ] },
{ id: "h14", titulo: "No hubo quórum", perfil: "Administrador", res: "PASA",
  resumen: "La extraordinaria abre con 3 unidades. Sin quórum no se instala ni se vota; Carlos la cierra como Quórum fallido.",
  ficha: "Ficha de la sesión → Orden del día",
  pasos: [
  { cap: "n14-sin-instalar-sin-votacion", actor: "Sistema", titulo: "Sin instalar, sin votos", texto: "Sin quórum no se puede instalar, y sin instalación los puntos no muestran botones para votar.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-44" },
  { cap: "n03-sin-quorum-no-instala", actor: "Sistema", titulo: "Quórum insuficiente", texto: "Con 4 de 605 unidades, la instalación sigue bloqueada.", a: [["look", 1], ["look", 2]], cu: "cu-44" },
  { cap: "n15-cerrar-quorum-fallido", actor: "Administrador", titulo: "Cerrar sin quórum", texto: "Al cerrar avisa que no se instaló y que los puntos quedan como No tratado.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-45" },
  { cap: "n16-quorum-fallido", actor: "Sistema", titulo: "Quórum fallido", texto: "La sesión queda «Quórum fallido» y ofrece convocar la segunda convocatoria.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-45" }
  ] },
{ id: "h15", titulo: "La segunda convocatoria", perfil: "Administrador", res: "PASA EN PARTE",
  resumen: "La segunda convocatoria se reúne con 4 unidades: basta un número plural. Pero la reforma de mayoría calificada no pasa, porque necesita el 70 % del total.",
  ficha: "Segunda convocatoria (Ley 675 art. 41)",
  pasos: [
  { cap: "n17-segunda-convocatoria", actor: "Sistema", titulo: "Creada sola", texto: "Se crea en Borrador para el tercer día hábil a las 8:00 p. m., con el mismo orden del día y enlazada a la primera.", a: [["look", 1], ["look", 2], ["look", 3], ["look", 4], ["click", 5]], cu: "cu-46" },
  { cap: "n18-segunda-numero-plural", actor: "Sistema", titulo: "Basta un número plural", texto: "Con 4 unidades (1,53 %) el quórum queda Alcanzado: en segunda convocatoria basta un número plural.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-47" },
  { cap: "n19-cerrar-con-votacion-abierta", actor: "Administrador", titulo: "Votación abierta", texto: "Carlos intenta cerrar la sesión con la votación del punto 2 abierta. No deja: primero hay que cerrarla.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-48" },
  { cap: "n20-calificada-no-alcanza", actor: "Sistema", titulo: "La calificada no alcanza", texto: "Los 4 votan Sí, pero la mayoría calificada se mide sobre el total de coeficientes: 1,53 % no llega al 70 %. Queda No aprobado.", a: [["look", 3], ["look", 4]], cu: "cu-49" },
  { cap: "n21-acta-segunda-convocatoria", actor: "Sistema", titulo: "El acta lo dice", texto: "El acta se titula segunda convocatoria y deja constancia de las unidades presentes.", a: [["look", 1], ["look", 2]], cu: "cu-50" }
  ] },
{ id: "h16", titulo: "Errores al instalar y votar", perfil: "Administrador", res: "PASA",
  resumen: "Carlos intenta poner a la misma persona como presidente y secretario, y registrar dos veces el voto de una unidad. Carolina sale de la sala y su salida queda registrada.",
  ficha: "Sala · instalación · votaciones",
  pasos: [
  { cap: "n22-presidente-igual-secretario", actor: "Administrador", titulo: "La misma persona dos veces", texto: "Presidente y secretario deben ser personas distintas.", a: [["look", 1], ["pick", 2], ["pick", 3], ["click", 4]], cu: "cu-51" },
  { cap: "n04-voto-asistido-ya-voto", actor: "Administrador", titulo: "Una unidad que ya votó", texto: "En el voto asistido, las unidades que ya votaron no aparecen en la lista. No hay forma de votar dos veces.", a: [["look", 1], ["pick", 2], ["look", 3]], cu: "cu-52" },
  { cap: "n04-voto-repetido-bloque", actor: "Sistema", titulo: "Votos repetidos en bloque", texto: "Si en el bloque del salón va una unidad que ya votó por celular, registra las demás y dice cuáles no.", a: [["look", 1], ["look", 2]], cu: "cu-53" },
  { cap: "n05-salida-tras-gracia", actor: "Propietaria", titulo: "Carolina sale de la sala", texto: "Al salir, su salida se registra después de la gracia de reconexión (60 s), por si se le cayó la conexión. El quórum baja.", a: [["look", 1], ["look", 2], ["look", 3]], cu: "cu-54" }
  ] },
{ id: "h17", titulo: "El acta tiene un error", perfil: "Administrador", res: "PASA EN PARTE",
  resumen: "La IA no pudo redactar el acta. Ya en firma, Carlos nota un error: cancela la solicitud, corrige y reenvía. La presidenta escribe mal el código.",
  ficha: "Acta · Firmas",
  pasos: [
  { cap: "n06-acta-ia-fallo", actor: "Sistema", titulo: "La IA no responde", texto: "Si la IA no puede redactar, lo dice y deja el borrador con los datos de la sesión. Nada se pierde.", a: [["look", 1], ["look", 2]], cu: "cu-55" },
  { cap: "j05-firmas-solicitud-acta", actor: "Administrador", titulo: "La solicitud de firma", texto: "En Firmas está la solicitud con el PDF y el orden de firma. Carlos ve un error en el acta.", a: [["look", 1], ["look", 2], ["look", 3], ["click", 4]], cu: "cu-56" },
  { cap: "n07-cancelar-firma-acta", actor: "Administrador", titulo: "Cancelar con motivo", texto: "Pide el motivo, que queda en la solicitud.", a: [["fill", 1], ["click", 2]], cu: "cu-56" },
  { cap: "n08-firma-cancelada-reenviar", actor: "Sistema", titulo: "Corregir y reenviar", texto: "El acta vuelve a Borrador con el aviso de la cancelación. Se corrige y se envía de nuevo.", a: [["look", 1], ["click", 2]], cu: "cu-56" },
  { cap: "n09-firma-codigo-errado", actor: "Presidenta", titulo: "Código equivocado", texto: "Valentina escribe mal el código: sale «Código incorrecto.» y no firma. Con el código correcto firma bien.", a: [["click", 3]], cu: "cu-57" }
  ] },
{ id: "h18", titulo: "Cancelar y eliminar sesiones", perfil: "Administrador", res: "PASA",
  resumen: "Carlos cancela una sesión con motivo y la elimina. Una sesión cerrada no se puede eliminar.",
  ficha: "Asambleas → ficha · clic derecho en la fila",
  pasos: [
  { cap: "n23-cancelar-sesion", actor: "Administrador", titulo: "Cancelar", texto: "Pide el motivo y advierte que no se puede reabrir.", a: [["look", 1], ["fill", 2], ["click", 3]], cu: "cu-58" },
  { cap: "n24-eliminar-sesion-menu", actor: "Administrador", titulo: "Eliminar desde la tabla", texto: "Clic derecho en la fila: «Eliminar sesión».", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-59" },
  { cap: "n25-eliminar-sesion-confirmar", actor: "Administrador", titulo: "Confirmar", texto: "Pide confirmar y explica que solo se borran las de Borrador o Canceladas.", a: [["look", 1], ["look", 2], ["click", 3]], cu: "cu-59" },
  { cap: "n28-eliminar-cerrada-no", actor: "Sistema", titulo: "Una cerrada no se borra", texto: "Con una sesión Cerrada, no la borra y lo dice: el acta y los votos se conservan.", a: [["look", 1], ["look", 2]], cu: "cu-60" }
  ] }
];
