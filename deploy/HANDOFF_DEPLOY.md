# HAND-OFF DEPLOY - PROPIA

> **v0.0.376 (2026-12-24): Comunicados con ENVIO REAL por correo y WhatsApp, y Paty los crea desde un PDF; Paty crea por lote desde un archivo (unidades, terceros, PQRSD y mantenimientos); el recibo original de Servicios se descarga por la app (commits 520e2744, d0d9b3c9 y 9df36f10). MIGRACION AddEnvioComunicados (7 columnas, aditiva), aplicada a prod antes de publicar. Sin variables nuevas. OJO: prod usa Storage__Provider=Local con volumen de Railway montado en /app/wwwroot/uploads (no R2); los archivos se conservan entre deploys. Detalle y verificacion en los bloques de abajo. API y Web.**

> **Servicios publicos: el recibo original se descarga (2026-12-24): SIN migracion, SOLO CODIGO.**
> - El boton "Ver" enlazaba directo al almacenamiento (R2) y en produccion no abria. Ahora "Descargar" lo entrega la app con la sesion del
>   Administrador (`GET /api/servicios-publicos/registros/{id}/documento`), igual que Seguros. Sirve para los recibos ya cargados.
> - Si el archivo no esta en el almacenamiento lo dice con un mensaje. OJO: si eso pasa con recibos recien cargados, revisar en Railway que
>   `Storage__Provider=R2` y `Storage__R2__*` esten puestos (sin R2 los archivos se pierden en cada deploy). Diagnostico (token de Super Admin): `GET /admin/storage/health`.
> - Los archivos de los comunicados salen por la app con el mismo criterio. `servicios.css?v=43`.
> - VERIFICAR en prod: Servicios > Recibos y consumo > un recibo leido con IA > Descargar -> baja el PDF con su nombre.

> **MIGRACION `AddEnvioComunicados` (2026-12-24, comunicados: envio real y desde Paty): 7 COLUMNAS, aditiva.**
> `comunicado_destinatarios.correo/whatsapp/intentos/error_envio`, `paty_adjuntos.archivo_key/archivo_mime/archivo_bytes`. Sin backfill, sin
> tablas nuevas. Aplicada en dev; en asmsb NO.
> - OJO, CAMBIA EL COMPORTAMIENTO: hasta hoy "Enviar" y "Programar" en Comunicaciones eran simulados (no le llegaba a nadie). Desde este deploy
>   SALEN CORREOS REALES a todos los destinatarios elegidos que tengan correo, con o sin autorizacion de datos (decision de Alex 2026-12-24).
> - Job nuevo `EnvioComunicados` (cada 2 min). Un programado con mas de 2 horas de atraso NO sale: vuelve a borrador y se avisa a su autor
>   (asi los que quedaron "Programado" de antes no se disparan al desplegar). Antes de desplegar conviene mirar si hay alguno programado para despues.
> - Cada persona recibe un enlace propio (/c/{token}). Usa `App:PublicBaseUrl` (ya esta en appsettings.Production.json) y el correo de la plataforma.
> - WhatsApp: solo con autorizacion de datos y WhatsApp registrado en el Directorio, y si la copropiedad tiene aprobada por Meta la plantilla
>   `propia_comunicado` ({{1}} nombre, {{2}} copropiedad, {{3}} asunto, {{4}} enlace). Sin ella sale solo por correo y la pantalla lo dice.
> - Paty: `comunicado_crear`. Se le sube un PDF, JPG o PNG, pregunta a quien va y cuando sale, propone y espera el boton. Pide el permiso de Crear
>   en Comunicaciones y, para enviar o programar, el de Aprobar. Los archivos adjuntos a Paty se guardan en el storage (`tenants/{id}/paty/`).
> - Pantalla: adjuntar archivos (5 de 10 MB), retomar un borrador o programado, a quien no le llego y por que, reintentar y reenviar.
> - En Development NO se envia nada (salvo `Comunicados__EnviarEnDesarrollo=true`).
> - VERIFICAR en prod SIN avisarle a nadie: Paty con un PDF -> "este documento es un comunicado" -> pregunta destinatarios y fecha -> "dejalo en
>   borrador" -> Crear -> aparece en Comunicaciones con el PDF. Para probar el envio, elegir UNA unidad propia (filtro "Una unidad").

> **Paty crea por lote desde un archivo: unidades, terceros, PQRSD y mantenimientos (2026-12-23): SIN migracion, SOLO CODIGO.**
> - `archivo_crear_unidades` (500 filas), `archivo_crear_terceros` (200), `archivo_crear_pqrsd` (50), `archivo_crear_mantenimientos` (100; si la
>   fila trae frecuencia queda como programacion que se repite, solo Administrador). Un solo boton; avisa las filas malas y no duplica.
> - Los lotes esperan hasta 2 minutos (las demas herramientas, 20 s). PQRSD y mantenimientos se detienen a los 70 s y dicen cuantas faltan.
> - PQRSD: cada solicitante recibe su aviso real al confirmar.
> - Las herramientas MCP se registran en un solo lugar (`RegistroToolsMcp`), para la API y el Web.
> - VERIFICAR en prod: adjuntar un Excel de unidades en Paty -> propuesta con el total y un solo boton. Pulsar Cancelar.

> **v0.0.375 (2026-12-23): Paty lee Excel y CSV completos, guarda su historial por modulo, gestiona PQRSD, edita y cierra tareas y crea mantenimientos, polizas y siniestros; Primeros pasos pasan a la Ayuda de la barra superior, banner de Mi Copropiedad a todo el ancho y tarjeta de Paty oculta; arreglo del chat del expediente (commits 595b998e, f57f364d, bf758a65, 736bc295 y bb9ae2f8). MIGRACION AddPatyModuloYDatosAdjunto (3 columnas + 1 indice, aditiva), aplicada a prod antes de publicar. Sin config nueva. Detalle y verificacion en los bloques de abajo. API y Web.**

> **Paty edita tareas y crea mantenimientos, polizas y siniestros (2026-12-22, Ola 3): SIN migracion, SOLO CODIGO.**
> - Tareas: `tarea_actualizar` (titulo, descripcion, fechas, prioridad, responsable, avance) y `tarea_cambiar_estado` (mover, cerrar
>   con motivo, reabrir). El responsable nuevo recibe el mismo aviso que desde la pantalla.
> - `mantenimiento_crear` (uno, para un equipo o zona; crea su tarea y avisa dentro de la app), `poliza_crear` (modulo Seguros) y
>   `siniestro_crear` (enlazado a su poliza, solo si estaba vigente ese dia).
> - Todas proponen y esperan el boton, piden el permiso de su pantalla y no corren por WhatsApp. Ninguna elimina.
> - PQRSD, Mantenimiento, Seguros y Siniestros se refrescan solos cuando se confirma algo en Paty.
> - Agente Documental: la semilla nueva crea polizas con `poliza_crear`. Las plantillas que YA existen no se tocan: se ajustan en Super
>   Admin > Plantillas de Agentes IA (quitar "Tipo=SeguroPH", marcar `poliza_crear`) y "Actualizar copropiedades".
> - VERIFICAR en prod: "Ponle prioridad alta a la tarea T-..." -> propuesta con boton; pulsarlo y ver el cambio en Tareas.

> **MIGRACION `AddPatyModuloYDatosAdjunto` (2026-12-22, Paty: archivos, historial por modulo y PQRSD): 3 COLUMNAS + 1 INDICE, aditiva.**
> `paty_conversaciones.modulo`, `paty_adjuntos.datos_json`, `paty_adjuntos.filas`. Sin backfill, sin tablas nuevas, sin config nueva.
> Aplicada en dev; en asmsb NO. Las conversaciones que ya existen quedan como generales (se ven en /paty).
> - Archivos en el panel lateral y en /paty: Excel, CSV y TXT con columnas se leen completos (hasta 20.000 filas). Las cuentas las hace
>   el servidor (`archivo_consultar`), no el modelo. `archivo_crear_tareas` propone hasta 100 tareas desde un archivo.
> - El panel guarda una conversacion por usuario y por modulo; al entrar a otro modulo abre la ultima de ese modulo. Boton Historial.
> - Microfono (dictado del navegador) en el panel y en /paty. Artefactos: se eliminan desde la galeria; una integracion activa hay que
>   pausarla antes. Lo ya guardado en Expedientes o Comunicaciones no se toca.
> - PQRSD: el equipo ve el caso completo, radica a nombre de un residente, asigna, cambia de estado y deja respuestas en borrador.
>   Radicar y cambiar de estado AVISAN al solicitante, igual que la pantalla. Enviar la respuesta y cerrar siguen siendo de una persona.
> - Permisos: las herramientas de Paty piden el mismo permiso que la pantalla; contratos, finanzas y bitacora exigen ver Mi Copropiedad.
> - Suma de coeficientes: el tipo principal sale de las unidades (asignar uno por tipo bajaba el total). Es solo lectura, no cambia datos.
> - `paty.css?v=5`, `paty-studio.css?v=6`, `propia-dictado.css?v=12`, `propia-ui.js?v=69`.
> - VERIFICAR en prod: en Tareas, preguntarle algo a Paty, ir a PQRSD (panel vacio o su conversacion) y volver a Tareas (sigue la
>   anterior); adjuntar un Excel y pedir un total; "Cuantas unidades hay por tipo?" responde en segundos.

> **v0.0.374 (2026-12-22): el cliente ya no ve que proveedor de IA usa PROPIA (Paty, Canales, Agentes de IA, chat de Expedientes, errores y manuales; la copropiedad ya no elige proveedor ni modelo) (commit cdbc0b0c). SIN migracion, sin config nueva. Detalle y verificacion en el bloque de abajo. API y Web.**

> **El cliente ya no ve que proveedor de IA se usa (2026-12-22): SIN migracion, SOLO CODIGO.**
> - Fuera el nombre y el modelo en Paty (panel, tarjeta, pagina y Contexto), Canales > Agentes PROPIA, chat de Expedientes, Agentes
>   de IA y los mensajes de error. Los agentes tienen la regla de no decirlo si les preguntan (`MarcaIa.Regla`).
> - Agentes de IA: la copropiedad ya no elige proveedor ni modelo. Al editar se conserva el del agente; uno nuevo toma el habilitado
>   mas reciente. Se cambia en Super Admin > Plantillas de Agentes IA (agentes vinculados) o por `PUT /admin/tenants/{id}/agents/{agentId}`.
> - El detalle del fallo del proveedor queda SOLO en el log ("IA: fallo de ..."). En la bitacora de WhatsApp sale neutro, tambien lo viejo.
> - `propia-tokens.css?v=18`, `canales.css?v=19`, `paty.css?v=4`. Manuales limpios tambien.
> - VERIFICAR en prod: Paty no muestra proveedor; preguntarle "Eres DeepSeek?" -> no lo dice; Super Admin > Consumo de Paty igual.

> **v0.0.373 (2026-12-22): ARREGLO de Paty - trae siempre sus 17 herramientas propias (tareas, PQRSD, mantenimientos, polizas, reservas, asamblea, cartera e indicadores) aunque el agente de la copropiedad no las tenga marcadas (commit 278a98c7). SIN migracion, sin config nueva. El paso manual de marcar herramientas para Paty ya no hace falta. Detalle y verificacion en el bloque de abajo. API y Web.**

> **ARREGLO: Paty trae sus propias herramientas (2026-12-22): SIN migracion, SOLO CODIGO.**
> - En prod "Crear una tarea" respondia "No tengo una herramienta..." (Edificio Santa Ines): el agente "ASISTENTE MI PROPIEDAD" solo
>   tiene marcadas las de Mi Copropiedad. Ahora Paty suma siempre 17 propias (`PatyHerramientas.Propias`: crear y consultar tareas,
>   PQRSD, mantenimientos, polizas, reservas, asamblea, cartera e indicadores) a las del agente que la respalda.
> - El PASO MANUAL de marcar herramientas en la plantilla + "Actualizar copropiedades" YA NO HACE FALTA para Paty. Ademas no servia para
>   esos agentes viejos: no estan vinculados a la plantilla.
> - WhatsApp no cambia: el agente sigue solo con las suyas. No se escribe nada en `ai_agent_mcp_tools`.
> - `crear_tarea` exige ahora Tareas > Crear de quien pregunta (antes la tool no lo revisaba). El agente de WhatsApp corre como servicio
>   y sigue igual.
> - VERIFICAR en prod: en Edificio Santa Ines, Paty > "Crear una tarea" -> pide los datos y propone con Crear/Cancelar. Pulsar Cancelar.

> **v0.0.372 (2026-12-22): ARREGLO URGENTE de Paty (siempre DeepSeek; agentes Gemini 3 devuelven su firma), Paty por plan y por copropiedad con tope y consumo de tokens, y orden de los avisos de PQRSD en integraciones (commits 7b6a784d, 59c73139, 87bedcfe). 1 MIGRACION aditiva: `20261222111100_AddPatyPorPlan` (planes.incluye_paty, planes.limite_tokens_paty_mensual, tenants.acceso_paty). Sin config nueva. REQUISITO: DeepSeek habilitado y con clave (verificado antes del deploy). Detalle y verificacion en los bloques de abajo. API y Web.**

> **ARREGLO URGENTE: Paty siempre con DeepSeek, y agentes con Gemini (2026-12-22): SIN migracion, SOLO CODIGO.**
> - Paty (pagina, panel y @Paty en Canales) usa SIEMPRE DeepSeek, con el modelo de Super Admin > Servidores de IA. Del agente que la
>   respalda toma instrucciones y herramientas; ese agente conserva su proveedor para WhatsApp, fotos y audios.
>   REQUISITO: DeepSeek habilitado y con clave valida en prod (ya lo usan correos y Canales). Sin eso Paty no responde.
> - Con los modelos Gemini 3 y posteriores, toda respuesta que usaba herramientas fallaba con HTTP 400 "missing a thought_signature".
>   Ahora la llamada vuelve a Google intacta, con su firma. DeepSeek, OpenAI y Claude no cambian. Aplica a los
>   agentes que siguen en Gemini (p. ej. WhatsApp).
> - El usuario ya no ve el error tecnico del proveedor: ve una frase clara. El detalle queda en el log ("fallo del proveedor de IA").
> - NO probado contra el Gemini real en dev (la clave guardada alli no se puede leer); si con un servidor que rechaza igual que Google.
> - VERIFICAR en prod: en la copropiedad que fallaba, /paty > "Que tengo pendiente hoy?" -> responde usando herramientas y dice DeepSeek
>   en Contexto; en Consumo de Paty suben los tokens.

> **MIGRACION `AddPatyPorPlan` (2026-12-22, Paty por plan y por copropiedad): 3 COLUMNAS, aditiva, sin backfill.**
> `planes.incluye_paty` (NOT NULL default true), `planes.limite_tokens_paty_mensual` (null = sin tope), `tenants.acceso_paty`
> (0 segun plan, 1 encendida, 2 apagada; default 0). Aplicada en dev; en asmsb NO. Sin config nueva.
> - Al desplegar NADIE pierde a Paty: los planes actuales quedan con ella incluida, y una copropiedad sin plan tambien la conserva.
> - Super Admin > Planes: casilla "Incluye a Paty" y tope mensual de tokens (por copropiedad). Super Admin > Copropiedades: columna
>   Paty (Segun el plan / Encendida / Apagada; el ajuste de la copropiedad manda). Plan vigente = suscripcion de la copropiedad o,
>   si no tiene, la de su organizacion.
> - Apagada: sin menu, pagina, panel, tarjeta ni @Paty en Canales, la API responde 403 y las integraciones quedan quietas. No borra nada.
> - Super Admin > Billing > "Consumo de Paty" (`/admin/paty/consumo`): tokens, consultas y costo estimado por copropiedad y mes, Excel.
>   Tambien por API con token pak_: `GET /api/admin/paty/consumo?anio=&mes=`, `PUT /admin/tenants/{id}/paty`.
> - Los tokens se anotan tambien cuando el usuario detiene la respuesta o el proveedor falla a mitad (antes se perdian). Aplica a
>   todos los agentes, asi que el consumo registrado puede subir un poco.
> - VERIFICAR en prod: en Copropiedades todas salen "Segun el plan (si)"; Consumo de Paty abre; apagar una copropiedad de prueba,
>   recargar con un usuario suyo -> Paty desaparece; volver a "Segun el plan".

> **v0.0.371 (2026-12-22): Paty Studio completo (/paty, documentos, widgets e integraciones), candado de escritura de Paty y arreglo del planificador de jobs (commits 087c482a..1c4469c3). 5 MIGRACIONES aditivas, en orden: `20261222021635_AddPatyConversaciones`, `20261222030939_AddPatyContexto`, `20261222041620_AddPatyDocumentos`, `20261222053340_AddPatyWidgets` y `20261222091415_AddIntegraciones` (11 tablas nuevas con RLS; columnas nuevas solo en tablas paty_). Sin config nueva; NO definir Integraciones__PermitirRedLocal en prod. PASO MANUAL de Super Admin: marcar cartera_en_mora + las 5 tools de widgets. Detalle y verificacion en los bloques de abajo. API y Web.**

> **MIGRACION `AddIntegraciones` (2026-12-22, Paty Studio - Ola 5): 4 TABLAS NUEVAS con RLS + 1 COLUMNA, aditiva.**
> `integraciones`, `integracion_ejecuciones`, `integracion_dominios`, `pagos_por_confirmar`; en `paty_mensajes`: `integracion_id`.
> Aplicada en dev; en asmsb NO. Sin config nueva obligatoria. NO definir `Integraciones__PermitirRedLocal` en prod (solo
> desarrollo; fuera de Development se ignora).
> - Paty deja BORRADORES de dos integraciones: pagos del banco -> Cartera (consulta programada) y PQRSD radicada -> otro sistema
>   (aviso firmado con HMAC). Ciclo: borrador -> prueba en seco -> solicitud -> un Administrador la activa. Cambiar la conexion la
>   devuelve a borrador; cambiar de dominio borra la credencial.
> - La credencial se escribe en un formulario aparte, queda cifrada (misma llave de los demas secretos) y ninguna respuesta la
>   devuelve. Lo que parezca una clave en el chat de Paty se tapa antes de guardarlo o mandarlo al modelo.
> - Llamadas salientes solo a dominios autorizados por un Administrador, por https, sin redirecciones y nunca a la red interna.
> - Los pagos traidos quedan en Cartera > "Pagos por confirmar". Ningun saldo cambia hasta que alguien con Cartera > Editar
>   confirma: se aplica a la cuota mas antigua y lo que sobre queda como excedente.
> - JOB NUEVO `Integraciones` (cada 2 min): sin integraciones activas no hace nada.
> - ARREGLO del planificador de jobs: `FirmasPendientes` y `PlantillasWhatsAppSync` quedaban siempre "Ejecutando" y a los 30 min se
>   marcaban como colgados aunque hubieran terminado bien. Ahora cierran como Exitoso.
> - `paty-studio.css?v=5`, `pagos-por-confirmar.css?v=1` (nuevo).
> - VERIFICAR en prod: las 4 tablas con RLS forzado; en /paty aparece "Conectar otro sistema" y Paty explica los 2 casos; en
>   Monitoria los jobs Integraciones, FirmasPendientes y PlantillasWhatsAppSync salen Exitoso. No crear integraciones de prueba.

> **MIGRACION `AddPatyWidgets` (2026-12-22, Paty Studio - Ola 4): 1 TABLA NUEVA con RLS + 2 COLUMNAS, aditiva.**
> `paty_widgets`; en `paty_mensajes`: `widget_id`, `widget_version`. Aplicada en dev; en asmsb NO.
> - Paty arma widgets de datos (barras, tabla, cifra) que se pueden fijar en la tarjeta del Inicio y de Mi Copropiedad. Se guarda la
>   consulta, nunca los datos: cada quien los ve con los permisos de su rol. Galeria "Artefactos" en /paty.
> - 5 tools MCP nuevas de solo lectura: `recaudo_por_mes`, `pqrsd_por_estado`, `tareas_por_responsable`, `mora_por_rango`,
>   `vencimientos_por_plazo`. Cada una exige el permiso Ver de su modulo.
>   **PASO MANUAL:** Super Admin > Plantillas de Agentes IA > plantilla del asistente > marcar las 5 (y `cartera_en_mora` de la Ola 3)
>   > "Actualizar copropiedades". Sin eso Paty dice que los indicadores no estan activos.
> - `paty-widgets.css?v=1` (nuevo), `paty-studio.css?v=4`.
> - VERIFICAR en prod: "Hazme un widget de PQRSD por estado" -> Fijar en el Inicio -> sale en el Dashboard; quitarlo.

> **MIGRACION `AddPatyDocumentos` (2026-12-21, Paty Studio - Ola 3): 2 TABLAS NUEVAS con RLS + 2 COLUMNAS, aditiva.**
> `paty_documentos`, `paty_documento_versiones`; en `paty_mensajes`: `documento_id`, `documento_version`. Aplicada en dev; en asmsb NO.
> - Paty entrega comunicados, cartas de cobro e informes como documentos con versiones, editables a mano, PDF con membrete.
>   La accion final la pulsa el usuario y NUNCA envia: borrador en Comunicaciones (permiso Comunicaciones > Crear) o PDF en
>   Expedientes (permiso Documentos > Crear; cartas: una por unidad, en la carpeta interna de su expediente).
> - Tool MCP nueva de solo lectura `cartera_en_mora` (exige Cartera > Ver de quien pregunta). Sin ella las cartas no salen.
>   **PASO MANUAL:** Super Admin > Plantillas de Agentes IA > plantilla del asistente > marcar `cartera_en_mora` > "Actualizar copropiedades".
> - El tope de respuesta de Claude sube de 1024 a 8192 tokens en todos los agentes (cortaba textos largos). DeepSeek y Gemini sin cambio.
> - `propia-ui.js?v=68`, `paty-studio.css?v=3`.
> - VERIFICAR en prod: "Redacta un comunicado..." -> se abre a la derecha; "Hazlo mas corto" -> v2; descargar el PDF.

> **MIGRACION `AddPatyContexto` (2026-12-21, Paty Studio - Ola 2): 2 TABLAS NUEVAS con RLS + 2 COLUMNAS, aditiva.**
> `paty_memoria`, `paty_adjuntos`; en `paty_conversaciones`: `modo` y `tools_apagadas_json`. Aplicada en dev; en asmsb NO.
> - Respuestas con pasos en vivo: `POST /api/ia/asistente/mensajes/stream` (text/event-stream). OJO si algun proxy acumula la
>   respuesta: la API manda `X-Accel-Buffering: no`; si aun asi se acumula, solo se pierde el efecto en vivo, no la respuesta.
> - Modo Preguntar / Actuar, herramientas por conversacion, memoria del usuario y adjuntos (archivo de hasta 25 MB o documento
>   de Expedientes con los permisos de carpeta). Del archivo subido se guarda solo el TEXTO, no el archivo.
> - Escaneados e imagenes: los lee el motor de Super Admin > OCR; sin el, Paty avisa que no pudo leerlos.
> - La extraccion de texto del chat de Expedientes paso a `ExtractorTextoDocumento` (mismo comportamiento).
> - `propia-ui.js?v=67`, `propia-pdfthumb.js?v=7`, `paty-studio.css?v=2`.
> - VERIFICAR en prod: en /paty, modo Preguntar + "crea una tarea" -> dice que cambie a Actuar; adjuntar un PDF y preguntar por el.

> **MIGRACION `AddPatyConversaciones` (2026-12-21, Paty Studio - Ola 1): 2 TABLAS NUEVAS con RLS, aditiva.**
> `paty_conversaciones` y `paty_mensajes` (ENABLE + FORCE + policy tenant_isolation + GRANT propia_app). No toca tablas existentes.
> Aplicada en dev; en el sandbox asmsb NO.
> - Pagina nueva `/paty` (menu Inicio > Paty, debajo de Dashboard): historial guardado, privado de cada usuario por copropiedad.
>   El orden del menu base cambia (Paty 2, Canales 3, Calendario 4); el Super Admin puede moverla en "Menu del sistema".
> - El panel lateral gana "Abrir en pantalla completa" (guarda la conversacion y la abre en /paty) y la tarjeta "Abrir Paty".
> - Sin agente de conversacion activo, la copropiedad no ve la entrada del menu.
> - Al confirmar una propuesta guardada solo pueden escribir las tools que se propusieron, y una sola vez (doble clic incluido).
> - `propia-ui.js?v=66`, `paty.css?v=3`, `paty-studio.css?v=1`. Sin config nueva.
> - VERIFICAR en prod: entrar a /paty, preguntar algo, recargar (sigue ahi), eliminarla. Con otro usuario de la misma
>   copropiedad el historial sale vacio.

> **Paty - candado de escritura (2026-12-21): SIN migracion, SOLO CODIGO. Arreglo de seguridad, conviene desplegarlo pronto.**
> - Antes el "solo propone hasta que pulses el boton" cubria las tools crear_*; quedaban por fuera 9 que tambien escriben
>   (micopropiedad_actualizar_contrato / _finanzas / _identidad, _cambiar_estado_zona / _equipo, _set_coeficiente_unidad,
>   servicios_agregar_alerta, serviciospublicos_agregar_reclamacion / _registrar_consumo). Ahora toda tool que escribe va en dry-run.
> - El boton dice "Crear" si la propuesta solo crea y "Confirmar" si cambia algo existente.
> - VERIFICAR en prod: pedirle a Paty cambiar el estado de una zona -> sale la propuesta con "Confirmar" y la zona NO cambia
>   hasta pulsarlo (Cancelar para no dejar el cambio).

> **v0.0.370 (2026-12-22): asistente Paty + 6 consultas, Ola C de Asambleas, escrutinio de papeletas y filtros de Comunicaciones (commits acf582d6..abe5dfa1). 2 MIGRACIONES aditivas: `20261221145216_AddAsistentePatyCopropiedad` (tenants.asistente_agent_id / asistente_nombre) y `20261221224529_AddEscrutinioSalaVotacion` (votaciones.escrutinio_sala). Sin config nueva. PASOS MANUALES de Super Admin en los bloques de Paty. Detalle y verificacion en los bloques de abajo. API y Web.**

> **MIGRACION `AddEscrutinioSalaVotacion` (2026-12-21, Asambleas - voto secreto en el salon): 1 COLUMNA NUEVA, aditiva.**
> `votaciones.escrutinio_sala text NULL` (JSON con los totales por opcion del escrutinio de papeletas). `votaciones` ya tiene
> RLS; sin backfill (null = no hubo escrutinio). Aplicada en dev y en el sandbox asmsb.
> - Cambia comportamiento: en una votacion SECRETA la administracion ya NO marca la opcion de cada unidad (voto asistido y
>   "Registrar votos de la sala" se rechazan con 400). En su lugar, boton "Escrutinio de papeletas": se marcan las unidades
>   que depositaron papeleta y se digitan papeletas + coeficiente por opcion; debe cuadrar (tolerancia 0,001). Esas unidades
>   quedan como votantes con `votos.opcion = '(papeleta)'`, sin su opcion. El voto por enlace (celular) no cambia.
>   Votaciones publicas: sin cambios. `asambleas.css?v=7`.
> - VERIFICAR en prod: abrir una votacion secreta de prueba -> aparece "Escrutinio de papeletas" y no los botones por opcion.

> **Asambleas - hallazgos restantes del manual (2026-12-21): SIN migracion, SOLO CODIGO.**
> - Rechazar un poder exige motivo (dialogo con confirmacion; la API devuelve 400 sin motivo). `asambleas.css?v=6`.
> - El acta nombra todas las unidades presentes del presidente; parqueadero/deposito solo si no tiene otra.
>   Solo aplica a actas que se generen despues del deploy (las ya redactadas no cambian).
> - El menu de clic derecho de la bandeja ya no ofrece "Eliminar sesion" en sesiones citadas/cerradas.

> **Ola C Asambleas + filtros de Comunicaciones (2026-12-21): SIN migracion, SOLO CODIGO. Cambia comportamiento.**
> - Asamblea ORDINARIA: la citacion exige minimo 15 dias calendario (Ley 675 art. 39) aunque la copropiedad tenga 5
>   configurado; la extraordinaria sigue con el plazo configurado. Una ordinaria en Borrador a menos de 15 dias ya NO se
>   puede citar (hay que cambiar la fecha).
> - Segunda convocatoria: copia los poderes aprobados y pendientes de la primera.
> - Pagina publica del propietario: boton "Chat" en la sala virtual (CSS `asambleas.css?v=5`).
> - Comunicaciones: los segmentos Tipo de persona / Unidad / Torre-piso / Estado de cuenta / Etiqueta AHORA filtran (antes
>   todo iba a todo el directorio). Endpoint nuevo `GET /api/comunicaciones/segmentos/opciones`; CSS nuevo
>   `comunicaciones.css?v=1`. Comunicados viejos con segmento `{}` en esas capas: se ignoran (sin valor = sin filtro).
> - VERIFICAR en prod: Comunicaciones > Nuevo comunicado > paso 3 > "Por tipo de persona" > Propietarios: el conteo baja
>   frente a "Toda la comunidad"; la bandeja muestra "Propietarios" en la columna Segmento.

> **Paty - 6 consultas MCP de solo lectura (2026-12-21): SIN migracion, SOLO CODIGO.**
> - Clase nueva `Mcp/AsistenteConsultaTools` registrada en el MCP de Api y Web: `listar_tareas` (vencidas/hoy/semana/abiertas,
>   responsable "yo" o nombre, tablero), `pqrsd_por_vencer` (dias habiles), `mantenimientos_proximos`, `polizas_por_vencer`
>   (+ siniestros abiertos), `reservas_proximas` (+ pendientes de aprobar) y `proxima_asamblea`. "Hoy" = fecha de Colombia.
> - PASO MANUAL post-deploy: Super Admin > Plantillas de Agentes IA > plantilla del asistente de conversacion ("Asistente de
>   {COPROPIEDAD_NOMBRE}") > marcar las 6 tools > guardar > "Actualizar copropiedades". Sin eso Paty no las tiene.
> - VERIFICAR en prod: en IA > Agentes > Configurar > MCP Copropiedades aparecen las 6 (el contador sube en 6); a Paty:
>   "¿Que tareas estan vencidas?" debe dar el mismo numero que la tarjeta "Tareas activas - N vencidas" del Inicio.

> **MIGRACION `AddAsistentePatyCopropiedad` (2026-12-21, asistente Paty): 2 COLUMNAS NUEVAS en `tenants`, aditiva.**
> `asistente_agent_id uuid NULL` (agente de IA que respalda a Paty en la copropiedad; null = el primer agente de
> conversacion activo) y `asistente_nombre varchar(40) NULL` (null = "Paty"). `tenants` no tiene RLS: sin backfill ni
> SQL extra. Down: borra las 2 columnas. Endpoints nuevos: `GET api/ia/asistente` (config: nombre + agente + agentes
> elegibles), `PUT api/ia/asistente` (solo Administrador: cambia agente/nombre), `POST api/ia/asistente/mensajes`
> (conversa con el token del usuario; origen de uso IA `asistente-paty`). Solo respaldan a Paty los agentes de
> conversacion (sin plantilla o de plantilla SIN clave): los del sistema (Documental, Corrector, Paty de Canales...) no.
> Las tools de creacion corren SIEMPRE en dry-run hasta que el usuario pulsa "Crear" (un "si, creala" escrito no ejecuta).
> UI: boton flotante + panel lateral en toda pagina con menu, tarjeta "Hola, soy Paty" en Inicio y Mi Copropiedad, y en
> Tareas "En foco" + "Usar en el chat". Sin agente de conversacion ACTIVO la copropiedad no ve a Paty.
> - CANALES: el asistente de los canales se llama ahora **Paty** (`@Paty`; `@Propia` sigue funcionando). El seeder
>   `AsistenteCanalSeeder`, si la plantilla `asistente-canal` tiene el prompt sembrado SIN editar, la renombra a Paty y
>   sube su version (dev: v1 -> v2). PASO MANUAL post-deploy: Super Admin > Plantillas de Agentes IA > "Actualizar
>   copropiedades" para llevar el prompt nuevo a los agentes de las copropiedades (el nombre del autor "Paty" ya sale sin eso).
> - OJO cupo IA: cada mensaje a Paty es 1+ llamada al proveedor y cuenta en el cupo mensual del plan.
> - VERIFICAR en prod: Inicio muestra la tarjeta de Paty (si la copropiedad tiene un agente de conversacion activo);
>   preguntar "¿Que contratos vencen pronto?" con un agente que tenga `micopropiedad_contratos_por_vencer`; pedir crear
>   una tarea -> sale la propuesta con Crear/Cancelar y Cancelar NO crea nada; en un canal `@Paty` responde como "Paty".

> **v0.0.369 (2026-12-21): Calendario global + cierre de escalada de privilegios en Usuarios y Accesos (commits dad36239..fdfe2b53). SIN MIGRACION, SIN CONFIG NUEVA. API y Web.** Calendario: pagina nueva /calendario (menu Inicio > Calendario) con los eventos de las copropiedades del usuario. Seguridad (ef7b5f16): con solo "Ver" en Usuarios y Accesos ya no se pueden cambiar roles ni permisos (403). Tablas (fdfe2b53): la pagina se repinta al terminar una accion del menu de clic derecho. Asambleas (dad36239): manual, simuladores y arreglos hallados. VERIFICAR: Inicio > Calendario abre en vista Mes; clic derecho > Eliminar quita la fila sin recargar; usuario con solo "Ver" en Usuarios recibe 403 al cambiar un rol.**

> **v0.0.368 (2026-12-18): Terceros y Residentes - Olas 1 a 4 del manual + una sola barra en las tablas (commits 00435f01..b17a5829). 2 MIGRACIONES, en orden: `20261217120000_SincronizarVehiculosPlacas` (solo datos: une unidad_placas y vehiculos_autorizados) y `20261217221525_CamposPropiosDirectorio` (2 tablas nuevas con RLS + copia de los campos de Residentes). Sin config nueva. CAMBIOS: el registro publico de terceros exige acepta=true (sin la casilla, 400); vincular una persona a una unidad ya NO crea usuario. propia-ui.js?v=63. Detalle en los bloques de abajo. API y Web.**

> **Tablas: una sola barra de desplazamiento - T3 (2026-12-18): SIN migracion, SOLO JS.**
> - `propia-ui.js` (v=63 en App.razor) calcula el alto del area de filas de todas las vistas tabla: la pagina ya
>   no se desplaza, solo las filas; minimo ~6 filas (320 px). En celular (< 768 px) la tabla no tiene tope y baja la pagina. VERIFICAR en prod: Directorio y Unidades en un
>   portatil (1440x860) sin barra de la pagina y con el pie "Mostrando..." visible.
>
> **Terceros y Residentes - Ola 4 (2026-12-18): SIN migracion, SOLO CODIGO.**
> - Endpoint nuevo `POST api/directorio/empresas/{id}/logo` (multipart `file`, JPG/PNG/WEBP <= 5 MB, firma real validada,
>   permiso DIRECTORIO/Editar; 404 si la empresa no esta en el Directorio de la copropiedad). Usa el mismo storage que
>   la foto de persona (prod: R2). La ficha de la empresa ya sube el logo.
> - CAMBIO DE COMPORTAMIENTO (decision de Alex, R5): vincular una persona a una unidad YA NO crea usuario por debajo
>   aunque la copropiedad tenga rol semilla para esa faceta; el acceso se da desde la ficha o Usuarios. El backfill de
>   roles semilla (al configurarlos) ahora tambien escribe la fila en `usuario_tenant_roles`.
> - Quitar a alguien de una unidad deja rastro en la bitacora de la unidad ("Rol 'Nombre' quitado de la unidad 'X'.").
> - Solo UI: quitar "Insertar registro arriba/abajo" (Directorio, Residentes, Mascotas, Vehiculos), avisos que se van
>   solos, filtro por columna fija en el Directorio, ficha de empresa con razon social, alta inline sin franja roja.
> - VERIFICAR en prod: subir un logo desde la ficha de una empresa y que se vea al reabrirla.

> **MIGRACION `CamposPropiosDirectorio` (2026-12-17, Terceros y Residentes - Ola 3): 2 TABLAS NUEVAS + copia de datos.**
> `directorio_campos_definiciones` y `directorio_campos_valores` (TenantEntity, RLS FORCE + policy tenant_isolation +
> GRANT a propia_app). Son el catalogo PROPIO de campos del Directorio de terceros: el valor cuelga de la persona o la
> empresa (entidad_tipo 1/2 + entidad_id), tenga o no unidad. SQL: NO FORCE RLS en persona_campos_definiciones,
> persona_campos_valores y unidad_personas solo para leer; copia las definiciones de Residentes con el MISMO id (la
> config de columnas "cd:{id}" y las formulas siguen valiendo) y el valor que el Directorio mostraba (vinculo
> unidad-persona activo mas antiguo); FORCE RLS de nuevo. Residentes conserva su catalogo intacto. Down: borra las 2
> tablas. En dev: 1 definicion / 0 valores copiados; sandbox de terceros: 1 / 2. Endpoints nuevos en
> `api/mi-copropiedad`: `GET|POST directorio-campos`, `PUT|DELETE directorio-campos/{id}`, `GET directorio-campos-valores`,
> `PUT directorio-campos-valores/{entidadId}/{definicionId}` (permisos del modulo DIRECTORIO; 404 si la persona/empresa
> no es de la copropiedad). Tambien nuevos: `GET api/directorio/personas/{id}/relaciones` y `.../empresas/{id}/relaciones`
> (pestanas Vinculos e Historial de la ficha). Sin config nueva. Otros cambios de la ola (sin migracion): vista Tarjetas
> del Directorio visible; busqueda por etiqueta y nombre completo; Ctrl K encuentra empresas y abre la ficha; el enlace
> copiado (`/directorio?persona=` / `?empresa=`) abre la ficha; tarjetas de Residentes paginan; la papelera de
> "Columnas" borra el campo (Residentes, Vehiculos, Mascotas, Equipos, Zonas). VERIFICAR en prod: Directorio > Tabla >
> un proveedor sin unidad > llenar un campo propio > recargar > sigue ahi; ficha de un propietario > Vinculos lista sus
> unidades.

> **TERCEROS Y RESIDENTES - OLA 2 (2026-12-17): SIN MIGRACION, sin config nueva.** CAMBIO DE API: el registro publico
> de terceros (`POST api/publico/terceros/{tenantId}/registrar`) exige el campo de formulario `acepta=true` (la casilla de
> autorizacion); sin el responde 400. Con el, la persona natural (el tercero o el representante legal de la empresa) queda
> con la evidencia: acepto_tratamiento_datos, fecha, canal FormularioWeb e IP. Web y API van juntos, no hay ventana rota.
> Otros cambios: correo y telefono del Directorio se validan (crear y al cambiarlos; lo leido por IA mal escrito se
> descarta); los campos propios Numero/Moneda/etc. de personas, vehiculos, mascotas, unidades y Tareas rechazan valores
> que no son de su tipo; la carga de Residentes respeta TIPO ID (CE/Pasaporte/TI/NIT); "Servicio que presta" usa la lista
> propia `tercero.servicio` (Configuracion > listas) y se pueden agregar servicios nuevos desde la ficha; el DV de
> "Nueva empresa" se calcula bien si el NIT trae "-DV". VERIFICAR en prod: link publico de terceros > subir un RUT con la
> casilla marcada > se registra; Directorio > ficha de un tercero > "Otro servicio" > Agregar > queda asignado.

> **MIGRACION `SincronizarVehiculosPlacas` (2026-12-17, Terceros y Residentes - Ola 1): SOLO DATOS, sin tablas nuevas.**
> Une las dos listas de vehiculos: `unidad_placas` (ficha del inmueble) y `vehiculos_autorizados` (Porteria/Residentes).
> SQL: NO FORCE RLS en ambas; normaliza `unidad_placas.placa` (A-Z0-9, solo si queda de 3 a 10 caracteres); inserta un
> vehiculo por cada placa que no lo tenga y una placa por cada vehiculo activo que no la tenga (DISTINCT ON tenant+placa);
> FORCE RLS de nuevo. Down vacio. En dev: placas 266 / vehiculos 266 tras aplicarla. Desde aqui, crear/editar/borrar en
> cualquiera de las dos pantallas actualiza la otra; la placa se valida (letras, numeros, espacio o guion; 3 a 10) y no se
> repite en la copropiedad ("La placa X ya esta registrada en la unidad N."). Sin config nueva. Otros cambios de la ola
> (sin migracion): carga de Residentes pregunta Agregar (por defecto) o Reemplazar con conteos (`POST api/mi-copropiedad/
> distribucion/importar-carga/conteo`, permiso Crear); Directorio lista todo (sin tope de 200), muestra Inactivo a quien
> se quito y conserva a usuarios con etiqueta; plantilla de Directorio sin fila de ejemplo y con listas; registro publico
> de terceros exige que los datos vengan de la lectura de la IA + limite por IP; vincular persona/empresa a una unidad
> exige que este en el Directorio de la copropiedad. VERIFICAR en prod: Residentes > Vehiculos > agregar placa "abc-123"
> > queda ABC123 y aparece en la ficha del inmueble > Placas; repetirla en otra unidad -> mensaje de placa repetida.

> **v0.0.367 (2026-12-17): Firmas, modulo nuevo - Olas 1 a 4 + arreglos (commits 78f7bf11..c1f0ba7e). 1 MIGRACION nueva: `20261216092737_AddFirmas` (4 tablas con RLS, permiso FIRMAS, com-firmas en el menu). Sin config nueva (usa App:PublicBaseUrl, ya en appsettings.Production.json). Job nuevo FirmasPendientes (60 min). CAMBIO DE API en Asambleas: se quitan `POST actas/{id}/codigo-firma` y `PUT actas/{id}/firmar`; entra `POST actas/{id}/enviar-a-firma`. Detalle y verificacion en los bloques FIRMAS de abajo. API y Web.**

> **FIRMAS - OLA 4 (2026-12-16): SIN MIGRACION.** El acta de asamblea se firma en el modulo Firmas. CAMBIO DE API en
> `api/asambleas`: se QUITARON `POST actas/{id}/codigo-firma` y `PUT actas/{id}/firmar` (la doble firma vieja con
> codigo) y se agrego `POST actas/{id}/enviar-a-firma` (permiso Asambleas Editar). Crea un sobre "Acta de asamblea"
> secuencial Presidente -> Secretario con OTP; quien no tenga usuario activo en la copropiedad firma por enlace publico
> (necesita correo en el Directorio). Al sellarse, el acta queda Firmada sola; "Publicar" usa el PDF sellado y lo deja
> tambien en el expediente de la asamblea (subcarpeta "Acta firmada"). Actas que ya estaban firmadas no cambian.
> VERIFICAR en prod: asamblea cerrada con acta en borrador > pestana Acta > "Enviar a firma" > firman presidente y
> secretario > el acta pasa a Firmada > Publicar > el PDF publicado trae la hoja de evidencias.

> **FIRMAS - OLA 3 (2026-12-16): SIN MIGRACION.** Firmas conectado con el resto. Endpoints nuevos en `api/firmas`:
> `POST desde-documento/{documentoId}` (crea el sobre con un PDF que ya esta en Documentos; exige permiso Firmas Crear +
> acceso de lectura a ese documento), `POST estado-documentos` (estado de firma de una lista de documentos, para los
> distintivos) y `GET pdfs-contrato/{contratoId}` (PDFs del expediente del contrato). Al quedar Firmado, el PDF sellado
> se guarda solo en Documentos: como version nueva del documento de origen; si vino de un contrato sin documento, en el
> expediente del contrato; si no, en "Documentos generales". Si eso falla, el sobre igual queda Firmado (se descarga
> desde Firmas) y se anota en la trazabilidad. UI: tarjeta "Documentos por firmar" en Inicio, boton "Enviar a firma" en
> la ficha del contrato y en el visor/menu de Documentos, distintivos "Te toca firmar / En firma n/t / Firmado" en
> Documentos y Expedientes. firmas.css?v=5. VERIFICAR en prod: abrir un contrato con PDF en su expediente > "Enviar a
> firma" > Incluirme > Crear y enviar > Inicio muestra la tarjeta > firmar > en Documentos el PDF queda "Firmado" con
> version 2 (la firmada, con la hoja de evidencias).

> **FIRMAS - OLA 2 (2026-12-16): SIN MIGRACION.** Firmantes EXTERNOS (sin usuario) por enlace publico + job nuevo.
> API anonima nueva `api/publico/firmas/{tenantId}/{token}` (GET, POST visto, GET documento, POST codigo, POST firmar,
> POST rechazar; rate limit "auth") y pagina publica `/publico/firma/{tenantId}/{token}` (ya cubierta por el prefijo
> /publico/ anonimo). El token es DataProtection con limite de tiempo (vence 30 dias despues de la fecha limite del sobre)
> y se revoca al cambiar `firmantes_solicitud.token_hash`. Endpoints internos nuevos: `GET api/firmas/{id}/firmantes/
> {fid}/enlace` y `POST api/firmas/{id}/firmantes/{fid}/reenviar`. Job nuevo `FirmasPendientes` (cada 60 min, solo en la
> instancia con Jobs habilitado): vence sobres atrasados (avisa al autor) y manda recordatorios automaticos segun
> Configuracion. El correo al externo usa `App:PublicBaseUrl` (la misma llave de restablecer contrasena; si falta, no se
> envia y queda un warning en el log). firmas.css?v=3. VERIFICAR en prod: Nueva solicitud > "+ Externo" con un correo
> propio > Crear y enviar > llega el correo "Revisar y firmar" > abrir en ventana privada > firmar con el codigo que
> llega al correo > el sobre queda Firmado y el PDF trae la hoja de evidencias con el externo.

> **MIGRACION `AddFirmas` (2026-12-16, modulo nuevo Firmas - Ola 1): 4 TABLAS NUEVAS + PERMISOS + MENU.**
> Crea `solicitudes_firma`, `firmantes_solicitud`, `eventos_firma` y `firma_configuracion` (ENABLE + FORCE RLS, policy
> tenant_isolation, GRANT a propia_app). Siembra el permiso FIRMAS: Administrador copia sus acciones de DOCUMENTOS; los
> roles globales Administrativo/Personal Operativo (menos Administrador) quedan con Ver + Exportar (nivel 2). Si una
> copropiedad tiene `menu_overrides` de Documentos, inserta 'com-firmas' a continuacion. Down borra overrides y permisos
> FIRMAS. Sin config nueva. API nueva `api/firmas` (listar, crear con PDF base64 hasta 20 MB, enviar/cancelar/recordar/
> eliminar, firmar/rechazar/codigo OTP). En PRODUCCION el codigo OTP sale por correo (IEmailSender); solo en Development
> vuelve en la respuesta. El PDF sellado (original + hoja de evidencias) se arma con QuestPDF (ya en uso) y se guarda
> en el storage (R2) bajo `tenants/{tid}/firmas/{id}/`. La evidencia (IP y navegador) llega de la Web por las cabeceras
> internas `X-Propia-Cliente-Ip` / `X-Propia-Cliente-Agente` (ClienteIpHandler). firmas.css?v=2, propia-ui.js?v=60.
> VERIFICAR en prod: menu Documentos > Firmas; Nueva solicitud con un PDF, "Incluirme", metodo OTP > Firmar: llega el
> codigo al correo, dibujar firma, Firmar -> "Firmado"; pestana Documento muestra el PDF de 2 paginas (hoja de evidencias
> con la IP real del navegador, no la del servidor). Roles y Permisos > un rol > fila "Firmas" en la matriz.

> **v0.0.366 (2026-12-15): Canales - asistente @Propia + @menciones + menu "Mas opciones" (commits d944f099, aa31283e). 2 MIGRACIONES nuevas, aditivas, sin tocar datos: `20261215130729_AddCanalSilenciado` (canal_miembros.silenciado) y `20261215174459_AddCanalPropuestaAsistente` (canal_mensajes.propuesta_json / propuesta_estado). Sin config nueva. Incluye ademas los manuales (Olas 4-6) y dos tildes en Unidades. Al arrancar se siembra la plantilla de agente "Propia" (clave asistente-canal). Detalle y verificacion en las dos entradas de abajo. API y Web.**

> **MIGRACION `AddCanalPropuestaAsistente` (2026-12-15, asistente @Propia en Canales): 2 COLUMNAS NUEVAS, sin tocar datos.**
> `canal_mensajes.propuesta_json` (varchar 8000, null) y `canal_mensajes.propuesta_estado` (varchar 20, null). Sin config
> nueva. Al arrancar, la API y el Web siembran la plantilla de agente "Propia" (clave `asistente-canal`, Super Admin >
> Plantillas de Agentes IA, sin tools MCP: sus herramientas son locales) con el proveedor habilitado mas reciente; el
> agente se crea en cada copropiedad al primer uso. API nueva en `api/canales/{id}`: `POST propia` (body `{mensajeId}`,
> responde a un mensaje que menciona @Propia), `POST mensajes/{mensajeId}/confirmar` (permiso segun la propuesta:
> MI_COPROPIEDAD Crear / PQRS Crear / TAREAS Crear) y `POST mensajes/{mensajeId}/descartar`. `EnviarMensajeCanalRequest`
> acepta `menciones` (personas del equipo del canal: reciben aviso en la app y por correo). Los mensajes con @Propia y
> sus respuestas NO salen a externos ni por WhatsApp. canales.css?v=17, propia-ui.js?v=59. VERIFICAR en prod: /canales >
> un canal de tema > escribir "@" (sale Propia y los companeros) > "@Propia que contratos vencen?" -> responde con datos;
> "@Propia crea una tarea para revisar X" -> tarjeta > Descartar (no crea nada). Si responde "no hay proveedor/llave",
> revisar el proveedor de la plantilla "Propia" en Super Admin.

> **MIGRACION `AddCanalSilenciado` (2026-12-15, menu "Mas opciones" de Canales): COLUMNA NUEVA, sin tocar datos.**
> `canal_miembros.silenciado` (boolean NOT NULL default false). Sin config nueva. API nueva en `api/canales/{id}`: `PUT`
> (renombrar, icono, filtros del Inteligente; CANALES Editar), `POST archivar` / `POST restaurar` (CANALES Editar),
> `POST silenciar?activo=` y `POST salir` (solo ser integrante). Los canales archivados ya NO desaparecen: salen en el
> grupo "Archivados" de la lista, de solo lectura. canales.css?v=16. VERIFICAR en prod: /canales > un canal > "..." >
> Renombrar (queda el aviso en la conversacion); Archivar -> pasa a "Archivados" sin caja de escribir; Restaurar.

> **v0.0.365 (2026-12-14): Unidades - alta en la ficha grande + indice central de manuales (commit c53e7074). SIN MIGRACION, SIN CONFIG NUEVA. API y Web.** Unidades: el expansor de la fila de alta (sin codigo) abre la ficha grande en modo "nueva unidad" con lo escrito en la fila; se quito el formulario chico; al crear se queda en la misma ficha (campos propios, anexas, documentos); la ficha nueva trae Piso. Manuales: manuales/index.html (indice central) + enlace "Todos los manuales" en cada manual (no afecta la app). VERIFICAR: /distribucion > Agregar registro > expansor con la fila vacia > abre la ficha grande; cancelar con la flecha de deshacer (sin crear datos).**

> **v0.0.364 (2026-12-14): Mi Copropiedad dentro de la grilla + Buzones log de causa SMTP (commits be0547b6, 2e234e82). SIN MIGRACION, SIN CONFIG NUEVA. API y Web.** Mi Copropiedad: presentacion y Primeros pasos van en la grilla de widgets (foto 180 px completa; sin titulo "Vistas del sistema"; botones Restablecer / + Nueva vista en la cabecera; Restablecer con doble confirmacion). CSS: mi-copropiedad.css?v=10 + vistas.css?v=7. Buzones: el envio de respuestas PQRSD por buzon logea la causa REAL del fallo SMTP (fase, host, tipo de excepcion; nunca la contrasena) y muestra "Detalle tecnico" corto en el error devuelto al usuario; cubre el diagnostico pendiente del dia (catch (Exception) ya no silencia el error). Pruebas: correo PQRSD 10/10. VERIFICAR: (1) /mi-copropiedad con botones arriba y foto full; (2) si un buzon falla al responder, el mensaje trae "Detalle tecnico" y en logs aparece `BuzonEnvioService` con fase+host+excepcion.**

> **v0.0.363 (2026-12-14): Mi Copropiedad - presentacion y Primeros pasos lado a lado (commit 90b0fbe3). SIN MIGRACION, SIN CONFIG NUEVA. Solo Web.** En `/mi-copropiedad` las dos tarjetas quedan como widgets de 1/2 cada una; imagen de la copropiedad +20%. CSS: `mi-copropiedad.css?v=7`. VERIFICAR: /mi-copropiedad muestra ambas tarjetas lado a lado.**

> **v0.0.362 (2026-12-14): Mantenimiento Ola 2 + Unidades ficha real + carga Excel campos propios (incluye commits 4aad220c..14bccbd3). 1 MIGRACION, SOLO DATOS (`20261214000329_BackfillTareasMantenimiento`, idempotente, suspende FORCE RLS en 8 tablas durante el UPDATE; alinea tareas viejas del job de programaciones equipo/zona -> Origen ModuloExterno + modulo MANTENIMIENTO + activo en OrigenEntidadId; cierra tareas abiertas de intervenciones ya Completadas/Canceladas con motivo "correcto"/"perdida" y entrada en historial). API y Web.** Mantenimiento: hallazgos del manual (tildes, nombres legibles, avisos, cierre con mismo estado, tarea al cerrar/cancelar, Porteria, prestamos, reservas, historial). Unidades: retirada ficha vieja `/mi-copropiedad/unidades/{id}` y enlace directo a la real; hallazgos Alta/Media del manual. Carga por Excel: campos propios validados por tipo, fechas Excel en ISO, Usuario/Directorio por nombre/correo/documento, plantilla con ayuda por tipo y desplegables. Docs manuales (Unidades estilo simulador + seccion H 16 tipos). VERIFICAR antes/despues: en prod, contar tareas con `programacion_tarea_id` de programaciones equipo/zona y `modulo_origen_codigo IS NULL` (-> 0). Prueba rapida: descargar plantilla de carga y ver que las columnas propias traen ayuda por tipo. Pruebas: 236/236 unit + 640/640 integracion. Sin config.**

> **v0.0.361 (2026-12-13): fix de seguridad Expedientes - enlace publico anulado ya no sirve (incluye commit f84782ad). SIN MIGRACION, SIN CONFIG NUEVA. API y Web.** Los archivos del enlace publico `/expediente/{tenant}/{token}` ahora se descargan por `GET /api/publico/expedientes/{tenant}/{token}/archivos/{documento}`, que revisa en cada descarga que el enlace siga activo (vigente + no anulado). Antes, al anular el enlace, los archivos se seguian bajando con la direccion directa de R2. Arrastra ademas las olas de main de 2026-12-11 y 2026-12-12 (Olas A/B/C de registro+vigilante+privacidad terminos, Ola D tablet, Ola E login, Ola 1 Mantenimiento, simuladores de manuales). Limite conocido: una direccion de R2 copiada antes de este cambio sigue abriendo mientras el bucket sea publico (S-09, ola aparte). VERIFICAR en prod: (1) expediente con archivos > crear enlace > abrir en incognito > las direcciones empiezan por `/api/publico/expedientes/...` (no `uploads.propia...`); (2) anular el enlace y recargar el archivo > 404 "Este enlace no es valido, vencio o fue anulado"; (3) borrar el enlace de prueba.**

> **v0.0.360 (2026-12-11): paquete PQRSD + privacidad Portal Residente + rate limit (commit eed93f56). 1 MIGRACION, solo datos (`20261211182603_TildesPlantillasPqrsd`, tildes en 5 cartas semilla + copia por copropiedad en plantillas_documento + 4 reportes PQRSD; idempotente, suspende FORCE RLS en plantillas_documento y reporte_catalogo mientras actualiza). PRIVACIDAD: Portal Residente responde 403 fuera de /api/pqrsd, /api/mis-permisos, /api/mi-perfil, /api/preferencias y /api/notificaciones (ResidenteSoloPqrsdMiddleware en Api y Web; en Web solo ve PQRSD en el menu). RATE LIMIT: AddLimiteIntentos+UseRateLimiter en host unificado (16 intentos de auth fallidos por persona desde un navegador, con X-Propia-Cliente-Ip). PQRSD: pantalla "Mis solicitudes" del vecino + reportes legibles (pantalla+PDF Chromium+Excel) + correcciones manual (reserva oculta unidad, editar respuestas, enlace solicitante con docs, hora Colombia, responsables con permiso, subir docs desde enlace 25MB, enlace por correo/WhatsApp, motivo al archivar varios, columna Responsable, historial con autor, tarea abre caso). Al arrancar: UPDATE idempotente "Via interna agotada" con tilde. CSS: pqrs.css?v=36. Sin config. API y Web.**

> **v0.0.359 (2026-12-10): tildes en menus (commit 9fc7eb5f). 1 MIGRACION, solo datos (`20261210221256_TildeMenuServiciosPublicos`, en menu_overrides pone tilde a "Servicios Publicos" -> "Servicios Públicos"; idempotente). Resto de tildes del menu base + consola A&D + menu de usuario va en codigo. Sin config. API y Web.**

> **v0.0.358 (2026-12-10): URGENTE privacidad - cuentas Portal Residente/Terceros/sin rol ya NO ven expedientes de modulo en Documentos (PQRSD, contratos, polizas, tareas, asambleas, etc.) (commits 547ca804, d1b1f50f, f0cf19fb). Incluye Servicios publicos + Siniestros Ola 4 (gasto mensual, campana por recibo fuera de tope, estado Rechazada=5, totales al agrupar). Sin migracion ni config. API y Web.**

> **v0.0.357 (2026-12-10): Seguros Olas A+B+C (commits 4e58bfd1, ec9b57bd, 17dce57b). 2 MIGRACIONES nuevas, solo datos: `20261208182220_TildesReportePolizas` (tildes al reporte global `seguros.polizas_por_vencer`, idempotente) + `20261209154115_SegurosPermisoPropio` (siembra permiso SEGUROS al rol base Administrador, copia de SINIESTROS, NOT EXISTS). CAMBIOS: Seguros pasa a permiso propio (16 escrituras piden [RequierePermiso(SEGUROS,...)] en vez de rol Administrador); job ContratosVencimiento avisa polizas con nivel "vencida" + campana (/seguros#poliza-{id}); columnas nuevas Valor asegurado/Prima/NIT aseguradora/Tomador/Asegurado/Deducible; expediente de poliza conservado al borrar; tareas emitidas por Seguros/Contratos traen enlace "Abrir la poliza/el contrato". Sin config. API y Web.**

> **v0.0.356 (2026-12-08): Tareas 2a+2b - tableros solo para sus miembros + campo "Contratista" (commit 5339da68). 1 MIGRACION nueva, solo datos (`20261207214948_AddCampoContratistaTableros`, inserta campo Contratista tipo Directorio en todos los tableros sin FORCE RLS temporal). CAMBIO DE COMPORTAMIENTO: no-admin solo ve tablero General + tableros donde es miembro + tareas donde es responsable/colaborador. Mantenimiento: proveedor/tercero van a "Contratista", responsable pasa a interno. Sin config. API y Web.**

> **v0.0.355 (2026-12-07): Canales - columna "Agentes PROPIA / IA trabajando" con actividad real (commit 18c1b3e5). Sin migracion ni config: usa `ai_usage_logs.source` (filas viejas quedan "test") como etiqueta de en-que-trabajaba (correo-entrante, ocr-poliza, canal-resumen, etc). CSS: `propia-tokens.css?v=16` + `canales.css?v=14`. API y Web.**

> **v0.0.354 (2026-12-07): modulo Canales F1-F4 (merge 639171c7). 4 MIGRACIONES nuevas aditivas con RLS (`AddCanales`, `AddCanalAncla`, `AddCanalHilos`, `AddCanalPuente`). Jobs nuevos: CanalesResumenDiario (60min) + CanalesPuenteSalida (2min). Semilla: plantilla IA "Resumen de canal" (resumen-canal). PENDIENTE META: plantilla WhatsApp `propia_canal_mensaje` (3 vars: canal/autor/texto) por linea Cloud/YCloud. Sin config nueva. API y Web.**

> **v0.0.353 (2026-12-07): fix UI + Directorio - nombre de la copropiedad en la barra ya no se recorta (380px; 260px en <=1280px con tooltip); Terceros ya no lista usuarios/invitados sin unidad activa (siguen en Directorio y en todos los buscadores de persona; GET /api/directorio/personas?ocultarUsuarios=true solo en /terceros) (commit aa656da7). Sin migracion ni config. Archivos: DirectorioController + DirectorioService + CopropiedadSwitcher + DirectorioPanel + DirectorioFlowTests.**

> **v0.0.352 (2026-12-07): Documentos - modo PLANO por copropiedad (switch en Super Admin) (commits 65950cb4, a2b959a2). 1 MIGRACION NUEVA, aditiva (`20261207104308_AddTenantModeloExpediente`, `tenants.modelo_expediente int NOT NULL DEFAULT 0` = Carpetas). Sin backfill: todas las copropiedades quedan en Carpetas, la app se ve igual que hoy. Endpoints: `PUT /api/admin/tenants/{id}/modelo-expediente`, `GET /api/folders/modelo`, `GET /api/folders/{id}/plano`, `POST /api/folders/destino-general`. API y Web.**

> **v0.0.351 (2026-12-05): Servicios + Siniestros - manuales simulados (25+20 escenarios) y reparacion de desajustes hallados al probarlos; incluye Siniestros > Eliminar varios (dialogo de app), click en siniestro desde Historial del equipo abre su ficha, aviso de Seguros se autooculta (commits 4c464e57, 7f9a11ac). Sin migracion ni config. Archivos: Servicios + Siniestros + servicios.css + config-campos.css + manuales nuevos.**

> **v0.0.350 (2026-12-04): Layout - barra superior y menu lateral a z-index 100, para que el menu del usuario y la campana no se abran debajo de las tablas (commit 96eeee7a). Sin migracion ni config. Archivos: MainLayout.razor + App.razor + CopropiedadSwitcher.razor + IaLineas/IaPlantillas + porteria.css + manuales/_herramientas/capas.js.**

> **v0.0.349 (2026-12-04): Tareas - al expandir la fila de alta sin titulo, la ficha abre con el Titulo en blanco y el cursor puesto (tarea y subtarea) (commit 77342e08). Sin migracion ni config, sin CSS/JS. Archivos: TableroTareas.razor + manual-tareas.tpl.html/manual-tareas.html.**

> **v0.0.348 (2026-12-04): Contratos - reparaciones (23 desajustes) + avisos a la campana + tildes en listas (commit 05eccbbf). 1 MIGRACION DE DATOS, aditiva (`20261204124002_TildesListasContratos`, solo UPDATE de textos). API y Web.**

> **v0.0.347 (2026-12-03): Tareas - formula y total en vivo en la fila de alta ("(auto)" si faltan datos); Esc cancela desde cualquier campo (commit 6b4985b8). Sin migracion ni config, sin CSS/JS. Archivo tocado: TableroTareas.razor.**

> **v0.0.346 (2026-12-03): Tareas - Esc cancela la fila de alta desde cualquier campo; con lista abierta, primer Esc la cierra y segundo cancela la fila (commit 5e16f019). Sin migracion ni config, sin CSS/JS. Archivos: TableroTareas.razor + SelectorOrigenAlta.razor + CampoDirectorio.razor.**

> **v0.0.345 (2026-12-03): Tareas - filtros persistentes, Asignado multi-responsable, buscador en Cerrados, formula filtrable + recalculada al editar, Excel con totales por grupo y fechas reales, reabrir deja avance en 0, cerrar desde ficha guarda antes, listas sin salto de pagina (commit 4eb9d867). Sin migracion ni config. `propia-ui.js?v=55`. Toca piezas compartidas (TablaExportacion.cs, ConfirmModal/ConfirmExtensions, TablaAgruparMenu, ListaBuscable).**

> **v0.0.344 (2026-12-02): manual de Tareas + fix Editar campo formula/Directorio/Usuario con modal compartido + tildes (commits 276f1b60, 1f88ad06). Sin migracion ni config.**

> **v0.0.343 (2026-12-01): PQRSD plazos con festivos + dias habiles + menciones + regenerar link (commit bdee2dfa). 1 MIGRACION DE DATOS, aditiva (`20261201204439_AddFestivoAsuncion`, 9 festivos Asuncion 2024-2032). API y Web. APLICAR MIGRACION ANTES de arrancar la API nueva (job PqrsdAlertaPlazo recalcula vencimientos al arrancar).**

> **v0.0.342 (2026-12-01): manuales de Expedientes y PQRSD + arreglos de PQRSD (commits b4e76bde, 52c91d17, 1e7ed2e3). Sin migracion ni config. DATO: al abrir pestana Tareas de una PQRSD, las tareas origen PQRSD que esten en tablero "PQRSD" se migran solas al tablero General (columna homonima).**

> **v0.0.341 (2026-12-01): Documentos del contrato y de la poliza = su expediente en Documentos (commit b1b6c36b, Ola 4). Sin migracion ni config.**

> **v0.0.340 (2026-12-01): pestana Documentos de la tarea = expediente en Documentos (commit 4a751811, Ola 4 Tareas). Sin migracion ni config.**

> **v0.0.339 (2026-11-30): Archivo central = indice de todos los archivos en vista tabla canon (commit 15083845). Solo Web, sin migracion ni config.**

> **v0.0.338 (2026-11-30): visor de PDF del explorador de folders + Archivados como pestana (commit 825a1707). Solo Web, sin migracion. Cambia CSP: `frame-src 'self' blob:` en Program.cs.**

> **v0.0.337 (2026-11-30): expedientes Olas 2+3 - permisos del equipo interno por carpeta (commit 09c73d18). 1 MIGRACION, aditiva (`20261130165348_AddFolderPermisos`). API y Web.**

> **v0.0.336 (2026-11-30): fix Kanban drag - las tarjetas vuelven a arrastrarse entre etapas (commit 33cc2e36). Solo Web, sin migracion.**

> **v0.0.335 (2026-11-29): modelos de directorio del Super Admin - expedientes Ola 1 (commit 36910da7). 1 MIGRACION, aditiva (`20261128232553_AddModelosDirectorio`). API y Web.**

> **v0.0.334 (2026-11-28): expedientes por PQR (commit e322f974). 1 MIGRACION, aditiva (`20261128190008_AddExpedientesPorOrigen`). API y Web.**

> **v0.0.333 (2026-11-28): borde fila de alta un poco mas gris. Solo Web, sin migracion.**
> - Incluye los commits 3fdaff00 (Tab sale de Directorio/Origen sin recorrer resultados), b91ca442 (Unidades/Equipos/Zonas:
>   fila de alta tipo Tareas, permisos en pantalla, menu oculta modulos sin Ver; Servicios publicos/Seguros/IA/Informes
>   solo Administrador) y 31d1fdc0 (borde de la fila de alta un poco mas claro + sombra mini via token nuevo
>   `--fila-alta-borde` en `propia-tokens.css`).
> - Verificar tras Ctrl+F5: (1) Tareas/Unidades/Equipos/Zonas: fila de alta con borde gris mas claro + sombra mini;
>   Tab desde Directorio u Origen sale sin recorrer resultados. (2) Unidades/Equipos/Zonas: listas abren con Tab,
>   chips pastel, fila recien creada violeta fuerte. Ficha de unidad muestra nombre en Directorio y Usuario (Formula
>   es solo lectura). (3) Usuario no admin: sin Crear => sin fila de alta ni "Cargar plantilla" ni boton flotante;
>   sin Editar => celdas y ficha solo lectura; menu oculta modulos sin permiso Ver.
> **MIGRACION `BackfillTareasMantenimiento` (2026-12-13, hallazgos Media de Mantenimiento): SOLO DATOS, sin cambios de
> esquema ni config.** Va junto con el codigo de `e357f4cc`. Alinea las tareas viejas con lo que el codigo hace hoy:
> (1) tareas del job de programaciones de equipo/zona -> Origen ModuloExterno, modulo MANTENIMIENTO, activo en
> OrigenEntidadId (antes decian "Manual"); (2)-(3) tareas de intervenciones -> modulo y activo; (4) tareas ABIERTAS de
> intervenciones ya Completadas/Canceladas -> se cierran (Completada + motivo "correcto" o Cancelada + motivo "perdida")
> con una entrada en su historial ("... la intervencion MNT-xxxx ya estaba cerrada/cancelada"). Idempotente; Down no
> deshace. Suspende FORCE RLS solo durante el UPDATE en 8 tablas. Probado en seco (BEGIN/ROLLBACK): dev 64+2 tareas
> alineadas, 0 cerradas (1 sin tablero se deja igual); sandbox 62+7 alineadas, 3 cerradas. VERIFICAR en prod: contar
> antes/despues `tareas` con `programacion_tarea_id` de programaciones equipo/zona y `modulo_origen_codigo IS NULL` (-> 0).

> **REGISTRO DE CUENTAS NUEVAS (2026-12-12, Ola C): SIN MIGRACION, SIN CONFIG NUEVA. API y Web.** Endpoint nuevo
> `POST /api/onboarding/paso1/reenviar-codigo` (anonimo, politica "auth": 60 s entre codigos, maximo 5 por registro) y
> `GET /api/mi-copropiedad/primeros-pasos` (guia en Mi Copropiedad, solo Administrador). Errores del registro en espanol;
> la persona natural da nombre y cedula. OJO: las sesiones del registro viven en memoria (como antes): un reinicio del
> servicio a mitad de un registro obliga a empezar de nuevo. VERIFICAR en prod: /registro con un correo real -> llega el
> codigo; "Reenviar codigo" se habilita a los 60 s y el codigo anterior deja de servir.

> **MIGRACION `AddRolVigilante` (2026-12-12, Ola B): SOLO DATOS, sin cambios de esquema.** Crea el rol del sistema
> "Vigilante" (id fijo `a0000000-0000-0000-0000-000000000008`, categoria Personal Operativo) con PORTERIA Ver/Crear/
> Editar/Aprobar (cerrar turno pide Aprobar), DASHBOARD Ver y TAREAS Ver (propio). Idempotente (ON CONFLICT DO NOTHING);
> Down solo si nadie tiene el rol. Sin config nueva. Tambien en Web: menu/botones segun permisos (Tareas, Porteria, Vistas
> del sistema), Agentes de IA con aviso de "sin acceso" y el aviso 403 apunta a "Configuracion > Roles y Permisos".
> VERIFICAR en prod: Usuarios > asignar a alguien el rol "Vigilante" -> en Porteria puede "Registrar ingreso" (antes 403)
> y su menu muestra solo Inicio, Tareas, Tableros y Porteria.

> **PRIVACIDAD Y TERMINOS (2026-12-12, Ola A, commit 8039a439): SIN MIGRACION, SIN CONFIG NUEVA.** Correos recibidos
> (`/api/correos-recibidos` y `/{id}`) solo para el rol Administrador; paginas publicas `/terminos` y `/privacidad`
> (BORRADOR: Alex debe pasarlas por un abogado y completar NIT/direccion/correo de A&D antes de anunciarlas); casilla
> obligatoria de aceptacion en `/registro` y en "Activar mi cuenta" (cuentas creadas con Google). propia-auth.js?v=8.

> **MIGRACION `AddExpedienteEnlaces` (2026-12-11): TABLA NUEVA, sin tocar datos.** Crea `expediente_enlaces` (enlace
> publico de un expediente: token unico, vence_at, anulado_at, accesos, archivos_recibidos) con indices, ENABLE + FORCE
> RLS, policy tenant_isolation y GRANT a propia_app. Sin config nueva. Rutas nuevas: `/api/folders/{id}/enlaces`
> (equipo, autenticado) y `/api/publico/expedientes/{tenantId}/{token}` (anonimo, politica de limite "auth", maximo 10
> archivos por 10 min y 30 por enlace). Pagina publica `/expediente/{tenantId}/{token}` (agregada a las rutas publicas
> de App.razor y propia-auth.js?v=7). VERIFICAR en prod: ficha de un contrato > Documentos > "Compartir expediente" >
> Crear enlace; abrirlo en ventana privada (sin sesion) muestra solo las carpetas "solo lee / ve y sube"; Anular -> el
> enlace dice "Este enlace no es valido, vencio o fue anulado". Borrar el enlace de prueba (Anular).

> **MIGRACION `TildesCatalogoReportes` (2026-12-11): SOLO DATOS, sin cambios de esquema.** Pone tildes en el catalogo
> global de Reportes: categoria "Gestion Operativa" -> "Gestión Operativa" y 5 nombres + 10 descripciones de reportes
> (ej. "Recaudo de cuota de administración", "Evolución de la mora"). UPDATE por texto exacto, idempotente; quita y
> vuelve a poner FORCE RLS en reporte_categorias y reporte_catalogo. VERIFICAR: Reportes muestra "Gestión Operativa".

> **SEGURIDAD: RESIDENTE SOLO PQRSD + LIMITE DE INTENTOS POR PERSONA (2026-12-11): SIN MIGRACION, SIN CONFIG NUEVA. API y Web.**
> - PRIVACIDAD (conviene subirla pronto): quien entra con rol Portal Residente veia el directorio (documentos, correos,
>   telefonos), contratos, porteria, correos recibidos y polizas. Ahora el API le responde 403 en todo /api, /hubs y /mcp
>   salvo /api/pqrsd, /api/mis-permisos, /api/mi-perfil, /api/preferencias y /api/notificaciones
>   (`ResidenteSoloPqrsdMiddleware`, registrado en Propia.Api Y en Propia.Web). En la Web solo ve PQRSD en el menu.
> - LIMITE DE INTENTOS (login, OTP, onboarding, PQRSD publico; politica "auth"): el host unificado (Propia.Web) NO tenia
>   limitador; ahora si (`AddLimiteIntentos` + `UseRateLimiter`). Cuenta por persona: la Web manda la IP del navegador
>   (`X-Propia-Cliente-Ip`, tomada de la conexion de Blazor) y la API solo la cree en llamadas internas (clave del proceso o
>   loopback sin proxy). VERIFICAR EN PROD: 16 intentos de login fallidos seguidos desde un navegador -> el 16 dice "Hiciste
>   muchos intentos seguidos"; desde otro navegador/celular (otra red) se puede entrar normal en ese mismo minuto.
>   Si prod corre la API como servicio APARTE (no dentro de la Web), el limite vuelve a ser compartido: avisar.

> **PQRSD: PANTALLA DEL VECINO, REPORTES LEGIBLES Y TILDES DE LAS CARTAS (2026-12-11): 1 MIGRACION NUEVA, SOLO DATOS. API y Web.**
> - Migracion `20261211182603_TildesPlantillasPqrsd` (owner `propia`, `dotnet ef database update`): pone las tildes en las 5
>   cartas de PQRSD que vienen de fabrica (`pqrsd_plantillas_semilla` y la copia de cada copropiedad en `plantillas_documento`)
>   y en los 4 reportes de PQRSD de `reporte_catalogo`. Cambia frases puntuales: lo que cada copropiedad escribio se conserva.
>   Idempotente, sin cambio de modelo. Las dos ultimas tablas tienen RLS FORCE: la migracion lo quita solo mientras actualiza.
> - Portal Residente: al entrar a PQRSD ve "Mis solicitudes" (sus casos y radicar), no el tablero. Solo radica por sus unidades.
> - Reportes de PQRSD: cifras y tablas en pantalla, PDF con membrete (Chromium) y Excel. Los ya generados piden "Regenerar".
> - CSS con version nueva: pqrs.css?v=36.

> **PQRSD: CORRECCIONES DEL MANUAL (2026-12-11): SIN MIGRACION. API y Web.**
> - Graves (7aebb5be): reserva oculta el apartamento, editar respuestas, documentos compartidos en el enlace del solicitante,
>   hora de Colombia, responsables solo con permiso de PQRSD.
> - Medianos y leves: el solicitante sube documentos desde su enlace (hasta 25 MB), el enlace se envia por correo o WhatsApp,
>   archivar varios pide motivo, columna Responsable, historial con autor, la tarea abre el caso, botones segun permisos.
> - Olas 1 a 4: PRIVACIDAD (conviene desplegar pronto): quien entra como Portal Residente veia las PQRSD de todos los
>   vecinos y podia contestarlas; ahora solo ve las suyas. La conversacion interna del canal quedaba en una carpeta visible
>   para el solicitante. Un caso ya no puede apuntar a un archivo de otra copropiedad.
> - Tambien: modo oscuro y celular, doble clic sin duplicados, carta con espacios sin llenar no sale, alertas de plazo que se apagan.
> - Al arrancar corrige solo el texto "Via interna agotada" (le pone la tilde) en los catalogos ya sembrados. Idempotente.

> **TILDES EN LOS MENUS (2026-12-10): 1 MIGRACION NUEVA, SOLO DATOS. API y Web.**
> - Migracion `20261210221256_TildeMenuServiciosPublicos` (owner `propia`, `dotnet ef database update`): en `menu_overrides`
>   (global, sin RLS) cambia "Servicios Publicos" por la misma palabra con tilde, solo si sigue sin tilde. Idempotente, sin cambio
>   de modelo. El resto de las tildes (menu base, consola A&D, menu de usuario) va en el codigo.

> **PRIVACIDAD DE EXPEDIENTES + SERVICIOS PUBLICOS Y SINIESTROS OLA 4 (2026-12-10): SIN MIGRACION. API y Web.**
> - PRIVACIDAD (conviene subirla pronto): las cuentas Portal Residente, Terceros o sin rol ya NO ven en Documentos ningun
>   expediente de modulo (PQRSD, contratos, polizas, tareas, asambleas, etc.); antes los veian. El equipo los ve igual.
> - /servicios: el gasto es de un solo mes; aviso en la campana a los administradores por recibo fuera de tope; estado de la
>   reclamacion (estado nuevo Rechazada = 5, entero, sin cambio de modelo); totales al agrupar; renombrar columnas.
>   Endpoint nuevo: PUT /api/servicios-publicos/reclamaciones/{id}/estado.
> - /siniestros: sale el menu "Campos" duplicado. El menu de columna (todos los modulos) ya no se sale de la pantalla.
> - CSS con version nueva: tabla-base.css?v=17, servicios.css?v=41. Incluye tambien a28376ab (sesion vencida en Tareas).

> **DOCUMENTOS: EXPEDIENTE EN TODOS LOS MODULOS (2026-12-10): SIN MIGRACION. API y Web.**
> - La pestana Documentos de Equipos, Zonas, Siniestros, Unidades, Residentes, Terceros, Usuarios y Asambleas abre el
>   expediente del registro (en copropiedades en Plano, la lista unica). Commits 9d2f9b2f, c28fb03f y el de Asambleas.
> - Las carpetas raiz nuevas se crean solas al primer uso; los adjuntos viejos se reflejan sin copiar el archivo.
> - Privacidad: las cuentas Portal Residente y Terceros no ven los expedientes de Unidades, Residentes, Terceros y Usuarios.

> **SEGUROS OLA C: PERMISO PROPIO "SEGUROS" (2026-12-09): 1 MIGRACION NUEVA, SOLO DATOS. API y Web.**
> - Migracion `20261209154115_SegurosPermisoPropio` (owner `propia`, `dotnet ef database update`): siembra en `rol_permisos`
>   las 6 acciones del modulo `SEGUROS` para el rol base Administrador (global), copiando las de `SINIESTROS`. Idempotente
>   (NOT EXISTS). Sin cambio de modelo. Los demas roles quedan sin permisos de Seguros (como antes: solo el admin escribia).
> - Las 16 escrituras de `/api/seguros/*` dejan de pedir el rol Administrador y piden `[RequierePermiso(SEGUROS, ...)]`:
>   POST polizas = Crear; DELETE polizas = Eliminar; el resto (editar, campos, reclamaciones, chat, documentos) = Editar.
>   El 403 trae el mensaje "No tienes permiso para ... en Seguros". El Administrador sigue pasando por bypass.
> - Roles y permisos: Seguros aparece como modulo en la matriz (Ver, Crear, Editar, Eliminar, Exportar) con su ayuda.
>   El menu muestra Seguros a quien tenga Ver (antes solo al administrador). La descarga de /seguros exige Exportar de SEGUROS.
> - /seguros oculta lo que el usuario no puede hacer (Nueva poliza, alta, FAB, Eliminar, Campos, editar/eliminar columnas,
>   chat, reclamaciones, "Actualizar desde un PDF"); sin Editar la ficha queda de solo lectura.

> **SEGUROS OLA B: DATOS, COLUMNAS NUEVAS, FORMULAS, EXPEDIENTE AL BORRAR, TAREA CON ENLACE, REPORTE (2026-12-08): 1 MIGRACION
> NUEVA, SOLO DATOS. API y Web.**
> - Migracion `20261208182220_TildesReportePolizas` (owner `propia`, `dotnet ef database update`): pone tildes al nombre y la
>   descripcion del reporte global `seguros.polizas_por_vencer` ("Pólizas de seguro próximas a vencer"). Solo filas globales
>   (tenant_id NULL, la policy las deja ver). Idempotente (filtra por el texto viejo). Sin cambio de modelo.
> - El reporte `seguros.polizas_por_vencer` trae SOLO polizas (antes tambien contratos) y suma el VALOR ASEGURADO (antes el
>   valor de la poliza). El indicador compartido Contratos/Seguros tambien suma el valor asegurado.
> - /seguros: columnas nuevas Valor asegurado y Prima (visibles por defecto) y NIT aseguradora, Tomador, Asegurado, Deducible
>   (ocultas; en Columnas), tambien en Filtros, Excel y como datos de formulas. En copropiedades con config de columnas guardada
>   las nuevas aparecen al final.
> - PUT `/api/seguros/polizas/{id}`: nuevo `limpiar: [...]` (fecha_fin, valor_poliza, valor_asegurado, prima, forma_pago_cuotas,
>   aseguradora_directorio, corredor_directorio) para borrar opcionales; sin `limpiar` el MERGE sigue igual. Validacion: valor
>   asegurado y prima no negativos (mensajes propios).
> - Al eliminar una poliza su expediente se CONSERVA en Documentos con " (póliza eliminada)" en el nombre.
> - Ficha de tarea: las tareas emitidas por Seguros/Contratos dicen "Viene de Seguros" con enlace "Abrir la póliza" (o "Abrir el
>   contrato"). Zona de PDF de Seguros: solo PDF y hasta 10 MB, con aviso; la poliza creada desde PDF guarda su "PDF origen".
> - Sin config nueva.
> - Verificar en prod: (1) `select nombre from reporte_catalogo where clave='seguros.polizas_por_vencer' and tenant_id is null`
>   = "Pólizas de seguro próximas a vencer"; (2) /seguros muestra las columnas Valor asegurado y Prima; (3) en una ficha, vaciar
>   la fecha de finalización y guardar: la fila queda "Sin fin".

> **SEGUROS OLA A: ENLACES A LA POLIZA, SEMAFORO UNICO, AVISO "POLIZA VENCIDA" + CAMPANA (2026-12-08): SIN MIGRACION. API y Web.**
> - Job `ContratosVencimiento`: las polizas suman el nivel "vencida" (alerta "Poliza vencida" + campana) y avisan en la campana a
>   los administradores (InApp, modulo `2.3.SEG`) al pasar a por vencer, critico y vencida. Las alertas llevan
>   `/seguros#poliza-{id}`. **Primera corrida tras el deploy:** las polizas vencidas hace mas de un dia que ya tenian aviso
>   (marca 10/20) se marcan como vencidas SIN alerta ni campana (no inunda el panel).
> - /seguros abre la ficha con `#poliza-{id}` o `?abrir={id}`. Dashboard: tarjeta "Contratos y polizas por vencer" con enlaces
>   "Contratos" y "Polizas"; cada poliza abre su ficha. Dashboard e indicadores usan el mismo semaforo que /seguros.
> - Sin config nueva.
> - Verificar en prod: (1) abrir /seguros, clic derecho en una poliza > "Copiar enlace del registro" y pegarlo en otra pestana:
>   abre la ficha; (2) tras la primera corrida del job, `select count(*) from alertas_copropiedad where titulo like 'P%liza vencida'
>   and created_at > <hora del deploy>` debe ser bajo (solo polizas que vencieron ese dia).

> **TAREAS: SEGURIDAD DE TABLEROS + CAMPO "CONTRATISTA" (2026-12-07): 1 MIGRACION NUEVA, SOLO DATOS. API y Web.**
> - Migracion `20261207214948_AddCampoContratistaTableros` (owner `propia`, `dotnet ef database update`): inserta en
>   `tablero_campos` un campo "Contratista" (tipo Directorio = 17) al final de cada tablero que no tenga uno con esa etiqueta.
>   Suspende FORCE RLS solo durante el INSERT y lo restaura. Sin cambio de modelo. Down borra esos campos y sus valores.
> - **CAMBIO DE COMPORTAMIENTO (avisar al cliente):** un usuario que NO es Administrador ahora solo ve el tablero General, los
>   tableros donde es MIEMBRO y las tareas donde es responsable o colaborador. Un tablero de proyecto SIN miembros solo lo ve el
>   Administrador (en dev 13 de 14 tableros de proyecto no tenian miembros): el Administrador debe agregar a la gente en cada
>   tablero. Lo no visible responde 404. Quien crea un tablero queda como miembro.
> - Mantenimiento: el proveedor de la intervencion y el tercero de la programacion van al campo "Contratista" de la tarea; el
>   responsable de la tarea de una intervencion pasa a ser el responsable interno (si no hay, el proveedor, como antes).
> - Sin config nueva.
> - Verificar en prod: (1) `select count(*) from tableros t where not exists (select 1 from tablero_campos c where
>   c.tablero_id = t.id and c.label = 'Contratista')` = 0 tras migrar; (2) con un usuario no Administrador, /tableros muestra
>   solo sus tableros; (3) una programacion de Mantenimiento con tercero genera la tarea con "Contratista" lleno.

> **DOCUMENTOS: MODELO PLANO POR COPROPIEDAD (SWITCH EN SUPER ADMIN) (2026-12-07): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Migracion `20261207104308_AddTenantModeloExpediente` (owner `propia`, `dotnet ef database update`): columna
>   `tenants.modelo_expediente int NOT NULL DEFAULT 0` (0 = Carpetas, 1 = Plano). Las copropiedades existentes quedan en
>   Carpetas: NADA cambia hasta que el Super Admin elija Plano. Down borra la columna.
> - Super Admin > Copropiedades: columna "Documentos" con selector Carpetas / Plano (`PUT /admin/tenants/{id}/modelo-expediente`,
>   queda en el log `CHANGE_TENANT_MODELO_EXPEDIENTE`). Solo cambia la VISTA: no mueve carpetas ni archivos; es reversible.
> - En Plano: /documentos queda solo con el Archivo central + "Subir documento" (cae en el folder raiz "Documentos generales",
>   se crea al primer uso); los expedientes de PQRSD/Tareas/Contratos/Polizas se ven como UNA lista con columna y filtro ACCESO
>   (Ve y sube / Solo lee / Interna = permiso del solicitante de la subcarpeta) y al cargar se elige el acceso.
>   API nueva: `GET /api/folders/modelo`, `GET /api/folders/{id}/plano`, `POST /api/folders/destino-general`.
> - Para todos: columna "Creado por" (quien subio la version 1) en el explorador y en el Archivo central (antes "Propietario" /
>   "Subido por" = ultima version); la pestana Documentos del PQR muestra el conteo "(N)" antes de abrirla; zona de arrastre
>   mas grande. CSS: `folders.css?v=16`, `pqrsd-modal.css?v=19`.
> - Sin config nueva.
> - Verificar en prod: (1) `select count(*) from tenants where modelo_expediente <> 0` = 0 tras migrar; (2) /documentos de una
>   copropiedad sigue con Folders y Archivo central; (3) Super Admin > Copropiedades muestra la columna "Documentos".

> **CANALES - FASE 4 (puente a residentes y proveedores: WhatsApp + enlace) (2026-12-06): 1 MIGRACION NUEVA, ADITIVA. API, Web y JOB nuevo.**
> - Migracion `20261206194050_AddCanalPuente` (owner `propia`, `dotnet ef database update`): en `canal_miembros` las columnas
>   `entidad_tipo`, `telefono`, `ultimo_entrante_at` (+ indice por telefono); en `canal_mensajes` `autor_miembro_id`,
>   `visible_externos`, `external_id` (unico por copropiedad), `estado_envio`, `envio_error`, `envio_intentos`. Sin datos.
> - ENTRADA: `ChatIngestService` (Evolution, Meta y YCloud) consulta primero el puente: si el telefono es de un residente o
>   proveedor de un canal abierto, el mensaje va AL CANAL (no a Conversaciones ni al agente IA). Si el puente falla, sigue
>   el camino de siempre.
> - SALIDA: lo que escribe el equipo y los cambios de ESTADO del registro salen por la primera linea de WhatsApp conectada
>   de la copropiedad: texto libre en Evolution o dentro de 24 h del ultimo mensaje del externo; fuera de la ventana, con la
>   plantilla **`propia_canal_mensaje`** (3 variables: canal, autor, texto). **Pendiente de crear y aprobar en Meta por cada
>   linea Cloud/YCloud**; sin ella el mensaje queda "No llego por WhatsApp" con el motivo. JOB nuevo `CanalesPuenteSalida`
>   (cada 2 min, solo donde `Jobs:Enabled`) envia los cambios de estado y reintenta (3 intentos).
> - Enlace personal: `/publico/canal/{tenantId}/{token}` (token DataProtection, 30 dias, sin tabla). API anonima
>   `GET/POST api/publico/canales/{tenantId}/{token}[/mensajes]` (20 mensajes / 10 min por enlace).
> - API nueva (sesion): `GET /api/canales/{id}/externos`, `POST /api/canales/{id}/externos` y
>   `POST /api/canales/{id}/miembros/{miembroId}/enlace` y `DELETE /api/canales/{id}/miembros/{miembroId}` (quitar a un
>   externo: corta su WhatsApp y su enlace) (CANALES Editar). Web: pestana Externo del modal Invitar, modal del
>   enlace, modal del externo (enlace nuevo / quitar), estado de envio bajo cada mensaje. `canales.css?v=12`, `propia-ui.js?v=57` (`propiaUI.copiarTexto`).
> - Regla de privacidad (servidor): un externo solo entra a un canal de Caso o Inteligente ligado a SU registro (radicador del
>   PQRSD; proveedor del contrato, de las intervenciones/facturas/programaciones del equipo) y solo ve el hilo de su registro.
> - Verificar en prod: (1) crear la plantilla `propia_canal_mensaje` en la linea; (2) invitar por WhatsApp al radicador de un
>   PQRSD con telefono y escribirle: llega; su respuesta entra al canal (no a Conversaciones); (3) invitar por enlace y abrirlo
>   en un celular sin sesion.

> **CANALES - FASE 3 (canal Inteligente + resumen diario) (2026-12-06): 1 MIGRACION NUEVA, ADITIVA. API, Web y JOB nuevo.**
> - Migracion `20261206153444_AddCanalHilos` (owner `propia`, `dotnet ef database update`): columna `canales.ultimo_resumen_at`
>   y tabla `canal_lecturas_hilo` (lectura por hilo de cada miembro; TenantEntity con RLS ENABLE + FORCE + policy
>   `tenant_isolation` + GRANT a `propia_app`; FK a `canal_miembros` en cascada). Sin datos.
> - JOB nuevo `CanalesResumenDiario` (cada 60 min; solo corre donde `Jobs:Enabled` = true): desde las 7:00 hora de Colombia
>   publica UNA tarjeta "Resumen del canal" por dia en cada canal con actividad desde el ultimo resumen. Sin IA (lo calcula el
>   sistema: estado del registro o de la consulta, vencidos, proximos a vencer, hilos activos, mensajes e hitos).
> - Canal Inteligente: fuente = modulo (PQRSD, Tareas, Equipos, Contratos) + filtros de un catalogo cerrado por modulo; la
>   lista de registros se resuelve en vivo; cada registro tiene su hilo. Los hitos del SaveChanges tambien caen en el hilo del
>   registro en los Inteligentes cuyo filtro cumple (antes o despues del cambio).
> - API nueva: `GET /api/canales/fuentes/{modulo}/campos`, `GET /api/canales/{id}/registros`; `GET /api/canales/{id}/mensajes`
>   y `POST /api/canales/{id}/leido` aceptan `?hilo=`; las acciones `POST /api/canales/{id}/acciones/*` aceptan `?hilo=`.
> - Web: vista dividida del Inteligente y constructor de filtros en "Nuevo canal". CSS `css/modules/canales.css?v=9`.
> - Sin config nueva. Verificar en prod: (1) crear "PQRSD · categoria = X" y ver la lista con sus registros; (2) escribir en el
>   hilo de un registro y moverlo de estado: el hito cae en su hilo; (3) al dia siguiente despues de las 7:00, la tarjeta
>   "Resumen del canal" en los canales con actividad (tabla `job_ejecuciones`, nombre `CanalesResumenDiario`).

> **CANALES - FASE 2 (canal de Caso + hitos + de chat a accion) (2026-12-06): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Migracion `20261206142245_AddCanalAncla` (owner `propia`, `dotnet ef database update`): agrega a `canales` las columnas
>   `ancla_modulo` (varchar 30) y `ancla_registro_id` (uuid) + indice `(tenant_id, ancla_modulo, ancla_registro_id)`. Sin datos.
> - Semilla nueva al arrancar API/Web: plantilla global de agente IA **"Resumen de canal"** (clave `resumen-canal`, Super Admin >
>   Plantillas de agentes IA; idempotente, no pisa el prompt). El agente se crea en cada copropiedad al primer "Pedir resumen".
> - HITOS: `PropiaDbContext.SaveChangesAsync` detecta cambios de estado/asignacion de PQRSD, tareas (y tareas/subtareas nacidas
>   del registro), estado de equipos, intervenciones de equipos, programaciones de un equipo y estado/etapa de contratos, y
>   escribe la linea de hito en los canales de Caso anclados a ese registro (misma transaccion; un fallo no rompe el guardado).
> - API nueva: `GET /api/canales/registros?modulo=&q=&id=`, `GET /api/canales/registros/{modulo}/{id}/canales`,
>   `POST /api/canales/{id}/acciones/tarea` (TAREAS Crear), `/acciones/mantenimiento` (MANTENIMIENTO Crear),
>   `/acciones/expediente` (DOCUMENTOS Crear; PDF con Chromium al expediente del registro), `/acciones/resumen` (miembro).
> - Web: boton "Canal" en la cabecera de las fichas de PQRSD, tarea, equipo y contrato (`/canales?ancla=m&id=g`); deep-link
>   nuevo `/equipos-activos?abrir={id}` y `/contratos?abrir={id}`. CSS `css/modules/canales.css?v=7`.
> - Sin config nueva. Verificar en prod: (1) Plantillas de agentes IA muestra "Resumen de canal"; (2) desde la ficha de un PQRSD,
>   "Canal" -> crear el caso; mover el PQRSD de estado y ver el hito en el canal; (3) "+ > Guardar en el expediente" deja el PDF
>   en el expediente del PQRSD (requiere Chromium en el contenedor, igual que las respuestas PQRSD).

> **CANALES - MODULO NUEVO, FASE 1 (canal de Tema interno) (2026-12-05): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Migracion `20261205232958_AddCanales` (owner `propia`, `dotnet ef database update`): crea `canales`, `canal_miembros` y
>   `canal_mensajes` (TenantEntity, RLS ENABLE + FORCE + policy `tenant_isolation` + GRANT a `propia_app`). Permiso nuevo
>   `CANALES`: el rol global Administrador recibe las mismas acciones que tiene en DOCUMENTOS (todas); los roles globales de
>   categoria Administrativo y Personal operativo reciben solo Ver (para ver el menu). Residentes/terceros no. Menu: item
>   `ini-canales` (Inicio > Canales, `/canales`); si el Super Admin movio Dashboard de seccion, Canales queda junto a el
>   (override en `menu_overrides`). Idempotente; Down borra permisos, override y tablas.
> - API: `GET/POST /api/canales`, `GET /api/canales/candidatos`, `GET /api/canales/{id}`, `GET/POST /api/canales/{id}/mensajes`,
>   `POST /api/canales/{id}/leido`, `POST /api/canales/{id}/miembros`. Ver/escribir = ser miembro (404 si no); crear = permiso
>   CANALES Crear; invitar = CANALES Editar. Regla de privacidad en el servidor: externos nunca en un canal de Tema.
> - Web: pagina `/canales` (CSS `css/modules/canales.css?v=4`), tokens nuevos `--propia-whatsapp*` (`propia-tokens.css?v=15`),
>   helper `propiaUI.chatEnter` (`propia-ui.js?v=56`). La conversacion se refresca cada 5 s (sondeo).
> - Sin config nueva. Verificar en prod: (1) menu Inicio > Canales visible para el administrador; (2) crear un canal de Tema
>   con otro integrante, escribir, y que al otro le aparezca el no-leido; (3) `select relforcerowsecurity from pg_class where
>   relname='canal_mensajes'` = true.

> **CONTRATOS: REPARACIONES + AVISOS A LA CAMPANA + TILDES (2026-12-04): 1 MIGRACION NUEVA, SOLO DATOS. API y Web.**
> - Migracion `20261204124002_TildesListasContratos` (owner `propia`, `dotnet ef database update`): solo UPDATE de textos, sin
>   esquema. Pone tilde en los textos de fabrica de Contratos: listas `contrato.tipocontrato/categoria/formapago/tiposervicio`
>   (solo el LABEL en `catalogo_opciones` y en la copia por copropiedad `lista_opciones`; la CLAVE queda sin tilde), el valor
>   identico guardado en `contratos_servicio`, las etapas base "En tramite" y "Pendiente aprobacion asamblea" y el nombre y
>   descripcion de los 2 reportes de contratos en `reporte_catalogo`. Solo toca filas con el texto de fabrica (lo que una
>   copropiedad renombro no cambia). Hace NO FORCE / FORCE RLS alrededor de cada UPDATE. Idempotente; Down revierte.
> - Job `ContratosVencimiento`: el aviso de vencimiento ahora tambien llega a la CAMPANA (InApp, sin correo) de los
>   administradores activos de la copropiedad, con enlace a la ficha (`/contratos#contrato-{id}`). Los contratos vencidos que
>   ya se avisaron con la regla anterior (marca 10/20) NO generan un aviso nuevo al desplegar (se pasan a la marca 2 en silencio).
> - Crear un contrato con el aviso apagado (0 dias) ya guarda 0 (antes quedaba en 30). Enum `EstadoContrato.Cancelado = 4`
>   nuevo (sin migracion: la columna es int).
> - Sin config nueva.
> - Verificar en prod: (1) `select label from catalogo_opciones where lista='contrato.categoria' and clave='Administracion'`
>   = "Administracion" con tilde; (2) /contratos -> Tarjetas muestra la etapa "En tramite" con tilde; (3) tras el primer tick
>   del job NO aparecen tareas "Contrato vencido" nuevas en contratos vencidos hace meses.

> **PQRSD: PLAZOS CON FESTIVOS + DIAS HABILES + ARREGLOS (2026-12-01): 1 MIGRACION NUEVA DE DATOS, ADITIVA. API y Web.**
> - Migracion `20261201204439_AddFestivoAsuncion`: inserta en `festivos_colombianos` (tabla global, sin RLS) las 9 fechas de
>   la Asuncion 2024-2032 que la siembra original omitio. Idempotente (NOT EXISTS). Down las borra.
>   **Aplicarla ANTES de arrancar la API nueva**: el job `PqrsdAlertaPlazo` (cada 12 h, primer tick ~30 s tras arrancar si
>   esta atrasado) recalcula los vencimientos con esa tabla y el recalculo reconoce solo los calculados SIN festivos.
> - El plazo legal de PQRSD (radicar, prorroga, recalculo por fecha de recibido), el semaforo y los "dias que quedan" usan
>   `ICalendarioHabilService` (sin sabados, domingos ni festivos). Las tarjetas/tabla muestran "N d hab.".
> - DATO: el job recalcula UNA vez las PQRSD abiertas cuyo vencimiento coincide con el calculo viejo; deja nota en su
>   historial "Plazo recalculado con festivos: vence X (antes Y)" y reinicia la marca de alerta. Decision de Alex.
> - Regenerar link de seguimiento crea token nuevo (`POST /api/pqrsd/{id}/compartir/regenerar`, permiso Editar).
> - @menciones: aceptan tildes/enie y solo resuelven usuarios de la copropiedad (antes buscaba en todas las personas).
> - Explorador de Documentos: Archivar/Restaurar solo con nivel Editar; Quitar casilla con Eliminar (antes daban 403).
> - Sin config nueva.

> **PERMISOS DEL EQUIPO INTERNO POR CARPETA - EXPEDIENTES OLAS 2 Y 3 (2026-11-30): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Ola 2 (sin migracion): Configurar folders > pestana "Expedientes por modulo" (carpeta raiz de cada modulo + plantilla de
>   subcarpetas editable); clic derecho "Permisos..." por folder; icono de permiso del solicitante siempre visible (heredado
>   atenuado). "Actualizar copropiedades" del Super Admin ya no repone subcarpetas de plantilla editadas.
> - Ola 3: dialogo "Permisos" con pestana "Equipo interno": reglas por ROL (Administrativo / Personal operativo) y excepcion por
>   USUARIO con nivel Sin acceso / Ver / Ver y subir / Editar / Administrar. Se heredan a las subcarpetas; la del usuario gana
>   sobre la del rol; Sin acceso oculta la carpeta y todo lo que contiene. SIN reglas todo sigue como antes (matriz de
>   Documentos). El Administrador siempre puede todo. Aplica en arbol, tarjetas, detalle, documentos, descargas, ZIP y chat IA.
>   Endpoints nuevos: `GET/PUT /api/folders/{id}/permisos` (nivel Administrar). Los endpoints de folders/documentos pasaron de
>   `[RequierePermiso(Documentos,...)]` a `[AccesoFolder(...)]` (mismo gate cuando no hay reglas).
> - Migracion `20261130165348_AddFolderPermisos` (owner `propia`, `dotnet ef database update`): tabla nueva `folder_permisos`
>   (folder_id, rol_id | persona_id, nivel) con CHECK rol-o-persona, indices unicos parciales y RLS ENABLE + FORCE + policy +
>   GRANT propia_app. No toca datos existentes (ninguna copropiedad nace con reglas).
> - Verificar en prod: (1) /documentos > clic derecho en un folder > Permisos... -> pestana "Equipo interno" con "Ninguna" y la
>   lista de roles/usuarios del equipo (sin residentes); (2) Configurar folders > "Expedientes por modulo" lista los 7 modulos;
>   (3) `select count(*) from folder_permisos` = 0 recien desplegado.

> **MODELOS DE DIRECTORIO DEL SUPER ADMIN - EXPEDIENTES OLA 1 (2026-11-29): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Consola A&D > Plantillas > "Modelos de directorio" (`/admin/plantillas/modelos-directorio`): modelos versionados con
>   carpetas, metadatos por carpeta, documentos esperados, carpeta raiz ligada a cada modulo y plantilla del expediente por
>   registro con el permiso del solicitante. API `api/admin/modelos-directorio` (policy SuperAdmin).
> - Modelo "General" (se siembra solo la primera vez y queda por defecto): PQRSD, Contratos, Seguros, Tareas, Equipos,
>   Zonas comunes, Asambleas (ligadas a modulo) + Financieros y Legal y constitucion.
> - Una copropiedad SIN carpetas recibe el modelo por defecto al abrir Documentos (reemplaza la siembra vieja de 4 carpetas).
>   Las copropiedades EXISTENTES no cambian solas: en la pantalla, "Actualizar copropiedades..." muestra la vista previa y
>   al aplicar solo AGREGA lo que falte (reconoce por nombre/modulo las carpetas viejas, no borra ni renombra).
> - Migracion `20261128232553_AddModelosDirectorio` (owner `propia`): tablas GLOBALES `modelos_directorio`,
>   `modelo_directorio_carpetas`, `modelo_directorio_campos`, `modelo_directorio_documentos` (sin tenant_id ni RLS, GRANT a
>   propia_app) + columna nullable `folders.modelo_carpeta_id`. No toca datos.
> - Verificar en prod: (1) Super Admin > Plantillas > Modelos de directorio -> aparece "General" (Por defecto) con 9 carpetas
>   raiz; (2) "Actualizar copropiedades..." -> la vista previa lista cada copropiedad con lo que se agregaria (NO aplicar sin
>   OK de Alex); (3) una copropiedad nueva abre /documentos y ve las 9 carpetas.

> **EXPEDIENTES POR PQR (DOCUMENTOS <-> PQRSD) FASES 1+2 (2026-11-28): 1 MIGRACION NUEVA, ADITIVA + IMPORTACION PEREZOSA DE ADJUNTOS. API y Web.**
> - Cada PQR tiene su EXPEDIENTE en Documentos: carpeta raiz "PQRSD" (sin radicado RAD) -> una carpeta por PQR
>   ("{radicado} . {tipo}") -> 3 subcarpetas de plantilla con permiso para el solicitante: "Soportes del solicitante"
>   (ve y sube), "Respuestas y oficios" (solo lee), "Anexos internos" (oculta). Se crea la primera vez que se abre la
>   pestana Documentos del PQR (`GET /api/pqrsd/{id}/expediente-documentos`).
> - Pestana Documentos del PQR: el cargador suelto de adjuntos se reemplaza por el panel del expediente; "Abrir expediente"
>   o clic en una carpeta abre el explorador de Documentos ACOTADO a ese PQR (sin chat) encima del modal.
> - Explorador de Documentos: vista Tabla estilo Drive por defecto (Propietario/Modificado/Tamano) y, dentro de un
>   expediente, "Ver como Gestor / Solicitante" (poda Interna, candado en Lectura, solo sube en Escritura).
>   Endpoints: `GET /api/folders/arbol?raizId=&comoRol=solicitante`, `GET /api/folders/{id}?comoRol=solicitante`,
>   `PUT /api/folders/{id}/rol-vista` (Documentos.Editar).
> - IMPORTACION DE ADJUNTOS (la "migracion de datos", PEREZOSA, por PQR): al abrir el expediente (y tras cada adjunto nuevo:
>   radicacion, carga, PDF de respuesta, envio por correo) los `pqrsd_adjuntos` del PQR se registran como documentos del
>   expediente apuntando al MISMO blob (no se copia; idempotente por llave). Respuestas oficiales y compartidos -> Respuestas
>   y oficios; del solicitante -> Soportes; resto del staff -> Anexos internos. `pqrsd_adjuntos` NO se toca (lo siguen
>   leyendo el chat de actividad y el link publico de seguimiento hasta la Fase 3). Requiere OK de Alex antes de desplegar.
> - Migracion `20261128190008_AddExpedientesPorOrigen` (owner `propia`, `dotnet ef database update`): en `folders` columnas
>   nullable `sistema`, `es_expediente_raiz` (bool default false), `origen_tipo`, `origen_id` (indice unico parcial
>   tenant+origen) y `rol_vista`; en `folder_documento_versiones` `subido_por_nombre`; tabla nueva
>   `folder_plantilla_subcarpetas` con RLS ENABLE + FORCE + policy + GRANT propia_app. No toca datos existentes.
> - Verificar en prod: (1) abrir un PQR > Documentos -> "Expediente {radicado}" con 3 carpetas y contadores; (2) "Abrir
>   expediente" -> solo ese PQR, Ver como Solicitante oculta "Anexos internos"; (3) /documentos -> tarjeta "PQRSD";
>   (4) `select count(*) from folder_plantilla_subcarpetas` = 3 por copropiedad que ya abrio un expediente.

> **MODULO BUZONES DE CORREO (2026-11-22): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Pagina nueva `/buzones` (menu Configuracion > "Buzones de correo"): crear/editar/probar/eliminar las cuentas de correo
>   de la copropiedad. Gestion de correos (boton "Buzones" de /correos) ahora solo elige QUE buzones lee y como (temas,
>   radicar PQRSD, respuesta de radicado); ya no crea ni borra cuentas.
> - PQRSD > Configurar > Respuestas > pestana "Buzones" (antes "Correo", un SMTP propio que NO se usaba): marca desde que
>   buzones salen las respuestas y cual es el predeterminado. `PUT /api/correos-recibidos/buzones/pqrsd` (permiso Pqrs.Editar).
> - Enviar respuesta de PQRSD: si PQRSD tiene buzones, sale por SMTP de esa cuenta (misma contrasena de aplicacion,
>   smtp.gmail.com:587) con el PDF adjunto; con varios, "Enviar desde" en el modal. Sin buzones marcados: igual que antes
>   (conexion Gmail). `POST .../respuestas/{id}/enviar` acepta `buzonId` opcional.
> - Migracion `20261122212851_AddModuloBuzones` (owner `propia`): columnas `responde_pqrsd` y `pqrsd_predeterminado`
>   (boolean, default false) en `buzones_correo` + item de menu `cfg-buzones` en la seccion "Configuracion" de
>   menu_overrides (idempotente). La tabla `tenant_email_configs` no se toca (solo deja de mostrarse).
> - Verificar en prod: (1) Configuracion > Buzones de correo lista los buzones; (2) /correos > Buzones muestra "Buzones que lee
>   Gestion de correos" sin boton de agregar; (3) PQRSD > Configurar > Respuestas > Buzones: marcar uno y guardar; (4) enviar
>   una respuesta de PQRSD de prueba a un correo propio y ver que llega desde esa cuenta (y queda en "Enviados" de Gmail).

> **CONDICIONES DE USO CON ARCHIVO (PDF/IMAGEN) EN ZONAS Y ACTIVOS RESERVABLES (2026-11-22): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Ficha de la zona y ficha del activo reservable: debajo del texto "Condiciones de uso" se adjunta UN archivo (PDF, JPG,
>   PNG o WEBP, max 10 MB), aparte de la pestana Documentos. Se guarda al instante (no depende de "Guardar cambios").
> - Endpoints nuevos (permiso MiCopropiedad.Editar): `POST|DELETE /api/mi-copropiedad/zonas/{id}/condiciones-archivo` y
>   `POST|DELETE /api/mi-copropiedad/equipos/{id}/condiciones-archivo`. Blob en `tenants/{t}/{zonas|equipos}/{id}/condiciones/`.
> - Reservas > Nueva reserva: enlace "Ver condiciones de uso" (texto + archivo en visor) bajo la casilla del reglamento
>   (la casilla sigue opcional). `GET /api/reservas/galeria` trae `condicionesTexto/condicionesArchivoUrl/condicionesArchivoNombre`.
>   El prestamo del activo (ficha > Nuevo prestamo) muestra el mismo enlace.
> - Migracion `20261122154751_CondicionesArchivoZonaEquipo` (owner `propia`, `dotnet ef database update`): 4 columnas
>   nullable `condiciones_archivo_url` varchar(1000) y `condiciones_archivo_nombre` varchar(300) en `zonas_comunes` y
>   `equipos_activos` (tablas que ya tienen RLS). No toca datos.
> - Verificar en prod: (1) ficha de una zona reservable > Adjuntar PDF o imagen -> queda el archivo con Reemplazar/Quitar;
>   (2) Reservas > Nueva reserva con esa zona -> "Ver condiciones de uso" abre el texto y el PDF; (3) Quitar el archivo
>   de prueba al terminar.

> **MATRIZ DE ROLES OLA 1 + OLA 2 EXPORTAR (2026-11-21): 1 MIGRACION NUEVA, SOLO DATOS (sin esquema). API y Web.**
> - Ola 1 (solo Web): la matriz de Roles deja marcar acciones que la API YA exigia y solo el Administrador podia hacer
>   (cerrar PQRSD, enviar comunicaciones, cerrar intervenciones, borrar unidades, configurar tableros de Tareas, etc.).
>   Nadie gana permisos solo: las casillas nuevas empiezan sin marcar. Cada casilla tiene texto de ayuda (title).
> - Ola 2 (Exportar real): el boton "Descargar" (Excel/CSV) de las 22 tablas solo aparece si el rol tiene Exportar en el
>   modulo de esa tabla (Administrador siempre). `POST /api/reportes/contratos-por-vencer/excel` exige Exportar (antes
>   Crear). Endpoint nuevo `GET /api/mis-permisos` (solo [Authorize]: lo que puede el usuario actual).
> - Migracion `20261121114411_ExportarIgualAVer` (owner `propia`, `dotnet ef database update`): copia Ver -> Exportar
>   por rol y modulo exportable en `rol_permisos` (catalogo + roles personalizados) y en `rol_permisos_tenant` (overrides;
>   `NO FORCE` solo durante el INSERT y vuelve a `FORCE`). Idempotente, no pisa celdas Exportar existentes. Sin ella, al
>   desplegar el codigo todos los roles que no son Administrador PIERDEN el boton Descargar.
> - Verificar en prod: (1) `select count(*) from rol_permisos where accion=6` sube; (2) con un usuario no administrador
>   el boton Descargar se ve en Directorio/Unidades; (3) en Roles > ficha de un rol, quitarle Exportar en Directorio ->
>   al recargar, ese usuario ya no ve Descargar en Directorio (volver a marcarlo despues).

> **CORREO SALIENTE CON LIMITE DE TIEMPO + SENDGRID POR API (2026-11-20): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Bug prod v0.0.310: activar-con-clave-temporal se colgaba ~5 min en el SMTP (System.Net.Mail sin timeout en async),
>   el proxy devolvia 502 y la cuenta quedaba con una clave que nadie recibio. Ahora TODO envio de correo (invitaciones,
>   clave temporal, olvide mi contrasena, OTP, asambleas, prueba por copropiedad) corta a los 20 s (`Email:TimeoutSegundos`,
>   opcional) con error "SMTP timeout (host:puerto)" y Warning en el log; activar responde 200 con `fallidos` y se reintenta.
> - Migracion `20261120153639_AddEmailConfigProveedor`: columna `email_configs.proveedor` varchar(30) NOT NULL default
>   'smtp' (tabla global, sin RLS). Con default 'smtp' prod sigue igual hasta cambiarlo.
> - Proveedor nuevo `sendgrid_api` (SendGrid Web API v3 por HTTPS 443): Super Admin > Servidor de correo > Proveedor =
>   "SendGrid por API" y pegar la API key de SendGrid (la misma del SMTP, con permiso Mail Send) en "API key de SendGrid".
>   Railway bloquea SMTP saliente (25/465/587) en Free/Trial/Hobby: si el diagnostico da "SMTP timeout", usar este.
> - Nuevo diagnostico (policy SuperAdmin, acepta `pak_`): `POST /api/admin/email/probar {"to":"..."}` ->
>   `{ ok, proveedor, host, puerto, ms, error }` con el mismo limite. Verificar en prod: (1) probar con SMTP -> si da
>   timeout a los ~20 s, el puerto esta bloqueado; (2) cambiar a SendGrid por API, guardar la key, probar -> ok=true y el
>   correo llega; (3) activar-con-clave-temporal de un usuario de prueba -> correo con la clave.
> - Al activarse la cuenta (clave temporal o invitacion aceptada) el colaborador de la org pasa de Pendiente a Activo.

> **API SUPER ADMIN v2 - USUARIOS LISTOS (2026-11-20): SIN MIGRACION, SIN CONFIG NUEVA. API y Web.**
> - CAMBIO DE COMPORTAMIENTO: las invitaciones de usuarios AHORA SE ENVIAN (antes solo creaban el link), tambien desde la
>   UI de Usuarios. Correo por el SMTP global (EmailConfig) con link absoluto `App:PublicBaseUrl`/invitacion/<token>.
>   WhatsApp solo si la copropiedad tiene la plantilla APROBADA de nombre fijo `propia_invitacion` (si no: "omitido").
> - Nuevos (policy SuperAdmin, aceptan `pak_`): `POST /admin/tenants/{t}/usuarios/{id}/activar-con-clave-temporal`,
>   `PUT /admin/tenants/{t}/personas/{id}`, `GET|POST /api/admin/organizaciones/{org}/equipo`,
>   `GET /api/admin/organizaciones/{org}/cargos`, `PUT .../equipo/{id}/cargo|desactivar|reactivar`.
>   Cambian: `PUT /admin/tenants/{t}/invitaciones/{id}/reenviar` 204 -> 200 con resultado del envio; alta repetida 200 +
>   `yaExistia`; `POST /api/admin/organizaciones/{org}/admin` acepta persona existente y `password` opcional (sin clave:
>   temporal entregada al correo). La clave temporal NUNCA va en la respuesta: la genera y la entrega el servidor
>   (correo "Tu acceso a PROPIA - {copropiedad}" y/o WhatsApp plantilla `propia_acceso`).
> - Verificar en prod: (1) reenviar una invitacion de prueba -> 200 y el correo llega con dominio app.propia-ad.com;
>   (2) activar-con-clave-temporal sobre un usuario de prueba -> correo con la clave, login -> /cambiar-contrasena.

> **RESTABLECER CONTRASENA (2026-11-19): SIN MIGRACION, SIN CONFIG NUEVA. API y Web.**
> - Usuarios > ficha del usuario > "Restablecer contrasena": el admin pone una clave TEMPORAL (o la genera); el usuario
>   queda marcado (claim `propia:debe_cambiar_clave` en `asp_net_user_claims`, tabla de Identity que ya existe) y al
>   ingresar va a `/cambiar-contrasena`. Mientras tanto su JWT lleva `pwd_chg` y el API responde 403
>   `debe_cambiar_clave` en /api, /hubs y /mcp (middleware nuevo `ClaveTemporalMiddleware`, en Api Y Web Program.cs).
> - Si el usuario tambien esta ACTIVO en otra copropiedad o su correo es de la consola A&D, NO se pone temporal: se le
>   manda el enlace a su correo. Un no-Administrador con permiso de editar Usuarios no puede con un Administrador.
> - "Olvidaste tu contrasena?" del login ya funciona: `/recuperar-contrasena` -> correo con enlace de un solo uso (24 h)
>   -> `/restablecer-contrasena`. Endpoints anonimos `/connect/recuperar-clave` y `/connect/restablecer-clave`
>   (rate limit "auth"). El enlace usa `App:PublicBaseUrl` (en prod ya esta en appsettings.Production.json del Web =
>   https://app.propia-ad.com; verificar que el correo llegue con ese dominio). Correo por el SMTP global (EmailConfig).
> - Web: `propia-auth.js?v=6`, `usuarios.css?v=32`. Verificar en prod: el enlace del login abre la pagina y el correo llega.

> **PQRSD POR CORREO - OLA P2: RESPUESTA DE RADICADO POR EL BUZON + REENVIOS (2026-11-19): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Va DESPUES de `20261118204320_AddCorreoPqrsd` (bloque de abajo, P1); aplicar ANTES o JUNTO con el deploy.
> - Migracion `20261119162249_AddRespuestaRadicadoBuzon` (owner `propia`): `buzones_correo` suma `responder_radicado`
>   boolean NOT NULL DEFAULT true (los buzones existentes quedan respondiendo; ADD COLUMN con DEFAULT, sin UPDATE por fila)
>   y `plantilla_acuse_id` (FK a `plantillas_documento`, SET NULL); `correos_recibidos` suma `acuse_enviado_at`,
>   `acuse_destino`(320), `acuse_error`(1000). Sin tablas nuevas. En dev: aplicada.
> - Al radicar un correo (solo o a mano) se le responde al remitente DESDE LA MISMA CUENTA DEL BUZON (SMTP smtp.gmail.com:587
>   con la misma contrasena de aplicacion), en el mismo hilo ("Re: ...", In-Reply-To), con la plantilla del buzon. Si sale,
>   la plataforma NO manda su "Radicado recibido"; si falla, se anota el error y SI sale la de la plataforma.
> - Plantilla: la copropiedad recibe al primer uso "Acuse de radicado por correo" (categoria PQRSD, sin membrete); cada buzon
>   puede elegir otra o "No responder". Dato nuevo de plantillas PQRSD: `{radicado.vencimiento}`.
> - Reenvios ("RV:"/"Fwd:"): el solicitante es el remitente ORIGINAL del bloque reenviado (regla fija; si no alcanza, lo que
>   vea el Radicador); la respuesta va a quien reenvio. Un correo que menciona un radicado existente NO se radica solo
>   (seguimiento; adjuntarlo al expediente es la Ola P3).
> - Semilla: la plantilla "Radicador de PQRSD" sube a version 2 sola si su prompt seguia intacto (Super Admin > Plantillas
>   de Agentes IA > "Actualizar copropiedades" para llevarla a los agentes ya creados). Paquete: usa MailKit (ya estaba).
> - Web: selector "Responder con el numero de radicado" en el buzon; lineas de reenvio / respuesta en el detalle del correo
>   (`correos.css?v=9`). Sin config nueva.
> - OJO prod: igual que P1, nada pasa mientras ningun buzon de prod lea. No activar sin OK de Alex.

> **PQRSD POR CORREO - OLA P1 (2026-11-18): 1 MIGRACION NUEVA, ADITIVA. API y Web.**
> - Va DESPUES de `20261118004700_AddBuzonesCorreo` (bloque de abajo); aplicar ANTES o JUNTO con el deploy.
> - Migracion `20261118204320_AddCorreoPqrsd` (owner `propia`): `correos_recibidos` suma `propuesta_pqrsd_json`,
>   `pqrsd_expediente_id` (FK a `pqrsd_expedientes`, SET NULL), `pqrsd_radicado`, `pqrsd_automatico`;
>   `buzones_correo` suma `umbral_auto_pqrsd` numeric(4,3) con backfill 0.900 (NO FORCE temporal). Sin tablas nuevas.
>   En dev: aplicada.
> - Semilla nueva: plantilla "Radicador de PQRSD" (clave `radicador-pqrsd-correo`) con el MISMO proveedor/modelo que el
>   Coordinador de correo. Revisar en prod que ese proveedor tenga llave vigente.
> - Comportamiento: un correo de tema PQRSD pasa al Radicador; con confianza del Coordinador Y del Radicador >= umbral del
>   buzon (90% por defecto, "Nunca" = solo manual) se radica solo (medio Correo, fecha de recibido = fecha del correo,
>   adjuntos + `correo-original.txt`; radicador = persona del directorio con ese correo o persona externa nueva con
>   documento PENDIENTE-). El acuse "Radicado recibido" sale por el correo del sistema (igual que el radicar manual).
> - API: `POST api/correos-recibidos/{id}/radicar-pqrsd` (permiso PQRS Crear). Web: bloque PQRSD en el detalle del
>   correo, estado "Radicado PQRSD-..." en la bandeja y "Radicar PQRSD solo" en el buzon (`correos.css?v=8`). Sin config nueva.
> - OJO prod: con un buzon con lectura activa, los PQRSD que lleguen se radican solos desde el deploy. Hoy ningun buzon de
>   prod lee (la Ola 1 sigue en pruebas); no activar sin OK de Alex.

> **LECTOR DE BUZON - VARIOS BUZONES + TEMAS CONFIGURABLES (2026-11-17): 1 MIGRACION NUEVA. API y Web.**
> - Va DESPUES de `20261117195714_AddLectorBuzon` (bloque de abajo). Si el deploy de la Ola 1 aun no salio, se suben
>   juntas en orden (`dotnet ef database update` aplica las dos). Aplicar ANTES o JUNTO con el deploy.
> - Migracion `20261118004700_AddBuzonesCorreo` (owner `propia`): tabla nueva `buzones_correo` (RLS ENABLE+FORCE+policy
>   `tenant_isolation`+GRANT propia_app; unico tenant+cuenta); `correos_recibidos` suma `buzon_id` (FK SET NULL) y
>   `tema_clave` (reemplaza la columna `tema` numerica); backfill con NO FORCE temporal: la lectura de la Ola 1 que
>   hubiera en `tenant_email_configs` pasa a un buzon "Administracion" y el tema numerico a su clave. Luego QUITA de
>   `tenant_email_configs` las columnas imap_*/lectura_* (el correo saliente de PQRSD queda como antes de la Ola 1).
>   En dev: aplicada (backfill probado con una fila Ola 1 simulada y borrada).
> - Temas = lista por copropiedad `correo.tema` (catalogo global sembrado al arrancar: 5 base con descripcion en Meta;
>   la copropiedad agrega los suyos desde /correos > Buzones > Temas). La plantilla "Coordinador de correo" sube a
>   version 2 sola si su prompt seguia intacto; si el Super Admin lo edito, no se toca (los temas viajan en el mensaje).
> - API: `api/correos-recibidos/buzones` (GET; POST/PUT/DELETE y `buzones/probar` con permiso COMUNICACIONES Editar);
>   se retiran `config` y `config/probar`. Web: `/correos` sin la tarjeta de cuenta; boton "Buzones" abre el modal
>   (`correos.css?v=3`). Sin config nueva.

> **LECTOR DE BUZON - OLA 1 (2026-11-17): 1 MIGRACION NUEVA, ADITIVA. API y Web. Paquete NuGet nuevo: MailKit 5.0.0.**
> - IMPORTANTE (leccion de Siniestros): aplicar ANTES o JUNTO con el deploy. `TenantEmailConfig` suma columnas que lee
>   tambien el correo saliente de PQRSD: desplegar sin la migracion rompe `/api/config/correo` y el envio de PQRSD.
> - Migracion `20261117195714_AddLectorBuzon` (owner `propia`, `dotnet ef database update`): tabla nueva
>   `correos_recibidos` (RLS ENABLE+FORCE+policy `tenant_isolation`+GRANT propia_app); columnas nuevas en
>   `tenant_email_configs` (imap_host/imap_port 993/lectura_*; backfill imap_host='imap.gmail.com' con NO FORCE temporal);
>   y en `menu_overrides` el item `com-correos` en la seccion "Infraestructura..." (o junto a `ia-agentes`; idempotente). Si en prod no queda ahi, moverlo en Super Admin > Menu.
>   En dev: aplicada.
> - API nueva `api/correos-recibidos` (GET abiertos; escrituras con permiso COMUNICACIONES Editar). Job nuevo
>   `CorreoEntrante` cada 10 min (solo copropiedades con "Leer buzon" activo; con `Jobs:Enabled=false` no corre).
> - Semilla nueva: plantilla de agente "Coordinador de correo" (clave `coordinador-correo`) con el proveedor habilitado mas
>   reciente; revisar en prod que ese proveedor tenga llave vigente (Super Admin > Plantillas de Agentes IA).
> - Web: pagina `/correos` ("Correos recibidos"). (El bloque de arriba reemplaza la config de cuenta por buzones.)
> - Sin config nueva. Lectura por IMAP con contrasena de aplicacion (no OAuth de Google).
> - Verificar en prod: abrir `/correos` (debe cargar vacio, sin errores) y `/pqrsd` > Configurar > Correo sigue cargando.
>   NO activar "Leer buzon" en prod hasta que Alex lo pida (Ola 1 esta en pruebas).

> **SINIESTROS - MENU + S3 HISTORIAL Y TAREA DE REPARACION (2026-11-16): 1 MIGRACION NUEVA (solo datos). API y Web.**
> - Migracion `20261116202113_AddMenuSiniestros` (owner `propia`, `dotnet ef database update`, va DESPUES de
>   `AddSiniestros`): solo inserta en `menu_overrides` el item `fin-siniestros` en la MISMA seccion y orden que
>   `fin-seguros`, si el Super Admin movio Seguros (en dev: `tabOperacion`, queda Seguros -> Siniestros -> Servicios). Si
>   Seguros no fue movido no inserta nada (el catalogo base ya lo pone en Finanzas). Idempotente; Down borra la fila.
>   En dev: aplicada. Esto reemplaza el "OJO menu" de S2: ya no hay que ubicarlo a mano.
> - API: `POST /api/siniestros/{id}/tarea-reparacion` (permiso SINIESTROS Editar) crea la tarea en el tablero General,
>   ligada al elemento afectado (sale en su historial) y al siniestro (columna Origen = "Siniestros"); una por siniestro.
>   `SiniestroDto` suma `TareaNumero`/`TareaEstado`. `GET /api/historial/{tipo}/{id}` suma los siniestros del elemento
>   (`TotalSiniestros`) y corrige la fecha de mantenimientos/siniestros (se veia un dia antes por la zona horaria).
> - Web: boton "Crear tarea de reparacion" en la ficha del siniestro; el historial de Zonas/Equipos muestra siniestros y la
>   ficha de la Unidad (pestana Historial) gana el "Historial relacionado" (tareas, PQRSD, siniestros) sobre la bitacora.
> - Sin config nueva. Verificar en prod: el menu muestra Siniestros junto a Seguros; en un siniestro de prueba ligado a una
>   zona, "Crear tarea de reparacion" y ver el siniestro + la tarea en el Historial de la zona; borrar ambos.

> **SINIESTROS - S2 PANTALLA (2026-11-16): SIN MIGRACION. Solo Web (+ 1 linea en API).**
> - Pagina nueva `/siniestros` (Finanzas). Los estilos `seg-*` de Seguros pasaron a `Shared/SegurosEstilos.razor`, que
>   ahora usan Seguros y Siniestros (sin cambio visual en Seguros).
> - API: la entidad de config de columnas `siniestro` entra a la lista blanca de `unidades-config` (MiCopropiedadService).
> - Menu: item base `fin-siniestros` en la seccion Finanzas. (Ubicacion junto a Seguros: ver la migracion AddMenuSiniestros arriba.)
> - Verificar en prod: abrir `/siniestros`, crear un siniestro de prueba en la fila de alta y borrarlo.

> **SINIESTROS - S1 BACKEND (2026-11-16): 1 MIGRACION NUEVA, ADITIVA. Solo API (sin pantalla todavia).**
> - Migracion `20261116131711_AddSiniestros` (owner `propia`, `dotnet ef database update`): 6 tablas nuevas
>   (`siniestros`, `siniestro_estados`, `siniestro_documentos`, `siniestro_comentarios`, `siniestro_campos`,
>   `siniestro_campo_valores`) con RLS ENABLE+FORCE+policy `tenant_isolation`+GRANT propia_app, y siembra el permiso
>   `SINIESTROS` al rol base Administrador (copia de su fila DOCUMENTOS). No toca tablas existentes. En dev: aplicada.
> - API nueva `api/siniestros` (`SiniestrosController`): CRUD, `PUT {id}/estado`, estados editables, campos propios,
>   documentos y actividad. GET abiertos al tenant; escrituras con `[RequierePermiso(SINIESTROS, ...)]`.
> - Lista nueva del catalogo global `siniestro.tipo` (9 opciones): la siembra `CatalogoListasSeeder` al arrancar, sin SQL.
> - Los 6 estados base se crean solos por copropiedad al primer uso. Sin config nueva. La pantalla llega en S2.
> - Verificar en prod tras el deploy: `GET /api/siniestros/estados` con un token de copropiedad devuelve 6 estados.

> **TERCEROS - OLA C, LINK PUBLICO DE REGISTRO (2026-11-14): SIN MIGRACION. API y Web.**
> - Terceros tiene el boton **"Compartir link de registro"**: copia `https://app.propia-ad.com/terceros/registro/{tenantId}`.
>   La pagina publica (sin sesion) deja subir RUT / Camara / certificacion bancaria; el tercero queda CREADO directo.
> - API nueva anonima `api/publico/terceros/{tenantId}/{config|leer|registrar}` (`PublicTercerosController`): copropiedad
>   activa, 20 documentos/hora por IP (IMemoryCache, por instancia), honeypot `website`, solo PDF/imagen, SetTenant + RLS.
>   `leer` reusa el Agente Documental de la copropiedad (`OcrController.ExtraerAgenteParaCopropiedadAsync`, refactor sin
>   cambio de comportamiento para `/api/ocr/extraer-agente`). Consume tokens de IA de la copropiedad.
> - Web: ruta `/terceros/registro/` agregada a las rutas publicas (App.razor y `propia-auth.js?v=5`); `directorio.css?v=15`.
> - Sin config nueva. Verificar en prod: abrir el link en ventana de incognito y subir un RUT de prueba (luego borrarlo).

> **TERCEROS - OLA B, CERTIFICACION BANCARIA (2026-11-14): SIN MIGRACION. API y Web.**
> - "Crear con IA" en Terceros tambien acepta certificaciones bancarias: el TITULAR es el tercero (empresa por NIT o persona
>   por documento; se crea si no existe) y el documento queda en sus Documentos con los datos de la cuenta en el nombre
>   ("Certificacion bancaria · Bancolombia · Corriente No. 045-123456-78 - archivo.pdf"). Decision de Alex: sin tabla nueva.

> **TERCEROS - CREAR CON IA (RUT / CAMARA) + FIX DIGITO DE VERIFICACION DEL NIT (2026-11-14): SIN MIGRACION. API y Web + 1 SQL de datos.**
> - Directorio (Terceros): el boton "Agregar" de arriba se reemplazo por **"Crear con IA"** (la fila de alta de la tabla sigue).
>   Se suben varios RUT / Camaras de Comercio: la IA (perfil nuevo `tercero` en `/api/ocr/extraer-agente`) lee cada uno y
>   `POST /api/directorio/terceros/desde-documento` crea o actualiza el tercero (empresa por NIT, persona por documento; al
>   actualizar solo completa lo vacio), vincula al representante legal y guarda el archivo en sus Documentos ("RUT - ...").
> - **BUG CORREGIDO:** `CalcularDigitoVerificacionNit` aplicaba los pesos DIAN al reves (Bancolombia 890903938 daba 3, es 8). Con
>   el DV correcto un NIT real era rechazado ("DV invalido") y sin DV se guardaba uno errado. Ahora usa la formula DIAN.
> - **SQL DE DATOS (solo con OK de Alex, Alex ya lo aprobo para recalcular):** `deploy/sql/2026-11-14_recalcular_dv_empresas.sql`
>   recalcula el DV guardado de las empresas que lo tienen (dato derivado del NIT, no se pierde nada). Correr con el owner y
>   reportar cuantas filas actualizo. En dev actualizo 4.

> **SERVICIOS PUBLICOS - "CREAR SERVICIOS CON IA" EN LA PESTANA CONFIGURACION (2026-11-13): SOLO Web, sin migracion.**
> - Ajuste pedido por Alex sobre la ola D: el boton "Subir facturas" ya no pasa a Recibos. Las facturas se procesan en la misma
>   pestana Configuracion: cada servicio se crea en la tabla (resaltado) y su recibo queda como primer mes del historial
>   (documento + desglose). Facturas combinadas crean un servicio por tipo. Si el servicio ya existe se usa; si el mes ya estaba
>   registrado no se reemplaza. Lista de resultados por factura en la tarjeta.

> **LINEAS WHATSAPP - WEBHOOK EN EL ALTA DE LINEA YCLOUD (2026-11-13): SOLO Web, sin migracion.**
> - Modal "Nueva linea" con proveedor YCloud: muestra la URL universal del webhook (`https://app.propia-ad.com/webhooks/ycloud`,
>   boton Copiar), los pasos en YCloud y un campo opcional para el secreto. Con secreto, la linea nace con el webhook configurado;
>   sin secreto, al crearla se abre solo el panel Webhook de la linea. El modal ahora tiene scroll y botones fijos abajo.

> **PLANTILLAS DE WHATSAPP COMO FUENTE UNICA (2026-11-13): SIN MIGRACION, SIN CONFIG NUEVA. API y Web + 1 JOB.**
> - Las plantillas de las lineas YCloud caen solas al modulo `/ia/plantillas`: al abrirlo (`POST /api/ia/plantillas/sincronizar`,
>   no repite antes de 2 min) y por el job nuevo **PlantillasWhatsAppSync** cada 30 min (corre donde `Jobs:Enabled=true`, es decir
>   en la API; itera copropiedades con SetTenant). Boton "Sincronizar ahora".
> - Columna "Se usa en" y aviso si un modulo apunta a una plantilla que no existe, no esta aprobada o esta archivada
>   (`GET /api/ia/plantillas/usos`). PQRSD > Configurar > Respuestas > WhatsApp: la plantilla se ELIGE de una lista con las
>   aprobadas del modulo (antes era texto libre; lo ya configurado sigue funcionando y se marca si no esta aprobado).
> - **Verificar en PROD**: abrir Plantillas de WhatsApp y ver "Sincronizado ahora (N lineas)..." con las plantillas de YCloud.

> **USUARIOS - CARGA POR PLANTILLA (2026-11-13): SIN MIGRACION, SIN CONFIG NUEVA. API y Web.**
> - Usuarios > "Descargar plantilla" (`GET /api/usuarios/plantilla`: hojas Instrucciones, Usuarios y Catalogos con la lista de
>   roles activos de la copropiedad) y "Cargar plantilla" (`POST /api/usuarios/importar`, permiso UsuariosAccesos/Crear).
> - Por fila: busca la persona por tipo+documento en el Directorio (si no existe la crea), da el alta en PENDIENTE con sus roles
>   y cargos, y NO envia invitacion. Activos no se tocan; inactivos no se reactivan; errores por fila con su motivo.

> **SERVICIOS PUBLICOS - OLA D, CREAR SERVICIOS CON IA (2026-11-13): SIN MIGRACION, SOLO Web.**
> - Configuracion > bloque "Crear servicios con IA" > "Subir facturas": pasa a Recibos en modo crear. Cada recibo cuyo servicio
>   no existe sale como "Servicio nuevo" con un solo boton "Crear servicio y registrar" (crea la cuenta con tipo, prestador,
>   referencia, unidad y dia de pago del recibo, y registra ese mes con documento y desglose). "Crear y registrar todos (N)".
>   Usa los endpoints existentes `recibos/agregar-servicio` y `recibos/confirmar` (requiere la migracion de la ola C).

> **SERVICIOS PUBLICOS - OLA C, FACTURAS COMBINADAS (2026-11-13): 1 MIGRACION (solo indice) + API y Web.**
> - **MIGRACION `20261113131102_ServiciosPublicosReferenciaPorTipo`** (va DESPUES de `AddYCloudRutaUniversal`): cambia el
>   indice unico de `cuentas_servicio_publico` de (tenant_id, referencia_normalizada) a (tenant_id, referencia_normalizada, tipo).
>   No toca datos ni RLS; las cuentas actuales siguen siendo validas. Aplicada en dev. En prod: solo con OK de Alex.
> - Un contrato puede tener un servicio POR TIPO (EMCALI: energia, acueducto y aseo con el mismo numero). Una factura que
>   cobra varios servicios se reparte en una tarjeta por servicio (clave nueva `servicios` del perfil `recibo_servicio`),
>   cada una se valida contra el servicio de SU tipo y todas comparten el documento. Si el contrato no tiene servicio de ese
>   tipo, la tarjeta ofrece "Crear servicio de <tipo>".
> - **Verificar en PROD tras aplicar**: `select indexdef from pg_indexes where indexname like 'IX_cuentas_servicio_publico_tenant_id_referencia_normalizada%';`
>   debe incluir `tipo`.

> **SERVICIOS PUBLICOS - OLA B (2026-11-13): SIN MIGRACION, SIN CONFIG NUEVA. API y Web.**
> - Al leer un recibo, si es de OTRO tipo que el servicio con el que coincidio la referencia (ej. recibo de aseo de EMCALI en
>   el servicio de energia con el mismo contrato) o mide en otra unidad, la tarjeta lo avisa antes de confirmar.
> - Consumo: si la IA no lo trae pero hay lecturas, se registra lectura actual - anterior. Los consumos se muestran con
>   decimales (0,19 ya no se ve como 0). Instrucciones de lectura del perfil `recibo_servicio` reforzadas (tipo por lo que
>   COBRA el recibo; consumo nunca es la tarifa ni los dias).
> - Historial: flecha por mes que despliega el desglose en linea.

> **SERVICIOS PUBLICOS - OLA A (2026-11-13): SIN MIGRACION, SIN CONFIG NUEVA. API y Web.**
> - Historial de recibos (`/servicios` > Recibos y consumos): columna **Documento** (Ver / "Sin guardar") y boton para
>   **eliminar UN recibo** (un mes) con confirmacion; tambien desde el modal Desglose ("Eliminar este recibo"). Borra el mes,
>   su desglose (cascada) y su documento del storage si ningun otro registro lo usa.
> - `OcrController`: si el documento origen NO se puede guardar en el storage, ahora queda en el log como
>   `[OCR] No se pudo guardar el documento origen ...` (antes se perdia en silencio) y la tarjeta del recibo lo avisa.
> - **ACCION EN PROD tras el deploy (Alex reporto que en prod el PDF no queda guardado):** cargar un recibo PDF en `/servicios`
>   y buscar en el log de Railway `[OCR] No se pudo guardar el documento origen`: la excepcion dice por que falla R2
>   (credenciales, bucket, permisos). Reportar el mensaje exacto.

> **DICTADO POR VOZ + "MEJORAR REDACCION" CON IA (2026-11-13): SIN MIGRACION, SIN CONFIG NUEVA. API y Web.**
> - Microfono en las cajas `textarea[data-dictado]` (voz a texto del navegador, `js/propia-dictado.js?v=11` +
>   `css/propia-dictado.css?v=11`) y boton ✨ que propone una version mejorada del texto (el usuario decide si la usa). En
>   celular la propuesta sale como hoja inferior sobre el teclado. Activo SOLO en PQRSD (radicar, gestion, comentarios,
>   formulario publico), Polizas/Seguros y Tareas (descripcion, comentarios, campos adicionales).
> - Fix c0388aa7: el panel desaparecia al navegar por el menu sin recargar (Blazor quitaba los nodos del body).
> - Endpoint `POST /api/texto/mejorar` ([Authorize], cualquier usuario de la copropiedad) -> agente del sistema por clave
>   `corrector-redaccion`. Seeder `CorrectorTextoSeeder` (Api y Web, al arrancar): crea la plantilla global "Corrector de
>   redaccion" si no existe, con el proveedor IA habilitado de llave mas reciente; el agente se crea en cada copropiedad al
>   primer uso. **Verificar en PROD**: Super Admin > Plantillas de Agentes IA muestra "Corrector de redaccion" y su proveedor
>   tiene llave vigente (si no, cambiar el proveedor de la plantilla y "Actualizar copropiedades").
> - El modal muestra "minimo 10 caracteres - faltan N" y el boton Radicar dice cuanto falta.

> **WEBHOOK YCLOUD - URL UNIVERSAL (2026-11-13): 1 MIGRACION (funcion SQL) + API y Web.**
> - **MIGRACION `20261113002100_AddYCloudRutaUniversal`** (va DESPUES de `AddYCloudWebhookSecret`): crea la funcion
>   `resolver_tenants_ycloud(text)` SECURITY DEFINER (solo lectura, devuelve tenant_id de las lineas YCloud con ese numero) con
>   GRANT EXECUTE a propia_app y REVOKE a PUBLIC. Mismo patron que `admin_list_active_agents` (requiere que el owner de la
>   migracion pase el RLS, como ya ocurre en prod).
> - **URL para TODAS las copropiedades: `https://app.propia-ad.com/webhooks/ycloud`** (sin tenant). La copropiedad sale del
>   numero de la linea del evento y la firma se valida con el secreto de esa linea. Sirve para una cuenta YCloud por
>   copropiedad o una cuenta compartida (un solo endpoint en YCloud). La ruta con tenant `/webhooks/ycloud/{tenantId}` sigue viva.
> - Un numero YCloud ya no puede registrarse en dos lineas (ni en dos copropiedades).
> - **Verificar en PROD tras aplicar**: `select has_function_privilege('propia_app','resolver_tenants_ycloud(text)','EXECUTE');` (t).

> **WEBHOOK DE ENTRADA DE YCLOUD (2026-11-12): 1 MIGRACION (solo columna) + API y Web.**
> - **MIGRACION `20261112234705_AddYCloudWebhookSecret`** (va DESPUES de `PorteriaHuecosOperacion`): columna
>   `whats_app_lines.y_cloud_webhook_secret_encrypted` (text, nullable). Tabla existente (RLS ya aplica).
> - Endpoint publico `POST /webhooks/ycloud/{tenantId}`: mensajes entrantes (`whatsapp.inbound_message.received`, entran a la
>   misma ingesta que Meta/Evolution: conversaciones, lista negra, agentes) y estados de entrega (`whatsapp.message.updated`).
>   Firma `YCloud-Signature: t=..,s=..` (HMAC-SHA256 de "t.cuerpo" con el secreto del endpoint, ventana 10 min).
>   **En Production sin secreto configurado responde 401** (`webhook_not_configured`).
> - Configuracion por copropiedad (no hay variables de entorno): Lineas WhatsApp > boton **Webhook** de la linea YCloud muestra
>   la URL (`https://app.propia-ad.com/webhooks/ycloud/{tenantId}`); en YCloud > Developers > Webhooks se crea el endpoint con
>   esa URL y los 2 eventos, y el secreto (signing secret) se pega en PROPIA.

> **PLANTILLAS DE WHATSAPP (2026-11-12, rama feat/plantillas-whatsapp integrada a main): 1 MIGRACION (TABLA NUEVA con RLS) + API y Web.**
> - **MIGRACION `20261105113252_AddPlantillasWhatsApp`**: tabla `plantillas_whatsapp` (tenant, RLS ENABLE + FORCE + policy
>   tenant_isolation + GRANT a propia_app, en la misma migracion). OJO: queda INTERCALADA (timestamp anterior a migraciones de
>   main ya aplicadas en prod); `dotnet ef database update` la aplica igual porque no esta en `__EFMigrationsHistory`. No regenerar.
>   Correrla a mano DESPUES del deploy, solo cuando Alex lo pida. En dev ya esta aplicada.
> - Pagina `/ia/plantillas` (menu Comunicacion y documentos, "Plantillas de WhatsApp", orden 11). Endpoints `api/ia/plantillas*`
>   (importar desde YCloud por la linea WhatsApp, {id}, {id}/archivar, {id}/probar). Sin config nueva: usa ApiKey + FromNumber de
>   la linea YCloud y resuelve la WABA por API.
> - **Verificar en PROD tras aplicar**: `select relforcerowsecurity from pg_class where relname='plantillas_whatsapp';` (t).

> **PORTERIA: HUECOS DE OPERACION + UX GUARDA DE EDAD + MANUAL (2026-11-12): 1 MIGRACION (solo columnas) + API y Web + 1 AJUSTE DE MENU.**
> - **MIGRACION `20261112201435_PorteriaHuecosOperacion`** (va DESPUES de `AsambleaOla5Sala`): `correspondencias.entregado_doc`
>   (varchar 60), `correspondencias.recordatorios` (int, default 0), `correspondencias.ultimo_recordatorio_at`,
>   `novedades_turno.intervencion_id` (uuid). Tablas existentes (RLS ya aplica). Sin datos tocados.
> - **MENU (prod)**: "Porteria y accesos" (`op-porteria`) viene OCULTO en `menu_overrides` (hidden = true). Activarlo en
>   **Super Admin > Menu** (o `update menu_overrides set hidden=false where node_key='op-porteria'`). En dev ya esta activo.
> - Endpoints nuevos: `POST api/porteria/correspondencia/{id}/notificar` (recordatorio al residente),
>   `POST api/porteria/turnos/{turnoId}/alerta-seguridad`. `PUT .../entregar` ahora EXIGE quien retira (+ documento opcional).
> - Avisos: paquete registrado/recordatorio/devuelto -> al residente de la unidad (app + canal de Configuracion de Porteria:
>   WhatsApp/correo/ninguno); novedad -> administracion siempre, residente si es sobre una unidad, vigilancia (guardas de
>   turnos activos + usuarios con cargo portero/vigilancia/seguridad) con prioridad Critica si es de seguridad. Con
>   "Generar tarea" (opcion RN-14 de la copropiedad): dano/mantenimiento sobre equipo o zona -> intervencion correctiva en
>   Mantenimiento (origen Porteria); lo demas -> tarea en Tareas (origen "Porteria", tablero General).
> - UI: pestanas grandes con icono, Vehiculos y Paquetes con modales, boton "Alerta de seguridad" y "Manual"
>   (`/ayuda/porteria.html`, estatico). `porteria.css?v=5`.

> **ASAMBLEAS OLA 5: SALA VIRTUAL CON LIVEKIT (2026-11-12): 1 MIGRACION (solo columnas) + CONFIG NUEVA (env) + API y Web.**
> - **MIGRACION `20261112172720_AsambleaOla5Sala`** (va DESPUES de `AsambleaOla4Transcripcion`): `sesiones.grabacion_egress_id`
>   (varchar 100), `sesiones.grabacion_iniciada_en`, `sesion_participantes.salida_pendiente_en` (timestamptz, nullable). Sin
>   tablas nuevas (RLS ya existente) y sin datos tocados.
> - **VARIABLES NUEVAS en Railway (API y Web)** - las carga Alex con su cuenta de LiveKit (Cloud o propio):
>   `LiveKit__Url` (wss://<proyecto>.livekit.cloud), `LiveKit__ApiKey`, `LiveKit__ApiSecret`. Sin ellas la ficha muestra
>   "La sala virtual no está configurada" y todo lo demas funciona igual.
> - **Webhook en LiveKit** (Settings > Webhooks): URL `https://app.propia-ad.com/api/livekit/webhook` (o el host del API), firmado
>   con la misma API key. Sin webhook la videollamada funciona pero la asistencia NO se marca sola.
> - **Grabacion (opcional)**: `LiveKit__Grabacion__Bucket`, `__AccessKey`, `__Secret`, `__Endpoint` (R2:
>   https://<account>.r2.cloudflarestorage.com), `__Region` (auto), `__PublicUrl` (dominio publico del bucket para descargar).
>   Usar un token R2 propio con permiso solo de escritura en ese bucket (LiveKit lo recibe para subir el MP4). Sin estas
>   variables el boton Grabar queda deshabilitado. La grabacion real (egress) NO se probo: solo con tests.
> - Funcionamiento: la administracion entra como moderadora desde la ficha (pestana Sala virtual); el copropietario o apoderado
>   entra desde su enlace de la asamblea. Al entrar quedan PRESENTES todas sus unidades habilitadas; al salir, la salida se
>   confirma tras la gracia de reconexion (Configuracion de asambleas, 60 s por defecto). Manos, palabra, chat y "silenciar a
>   todos" van por el canal de datos de LiveKit (el chat no se guarda). Cliente `livekit-client@2.5.7` desde jsdelivr (CSP ya
>   lo permite). `propia-sala.js?v=2`, `asambleas.css?v=3`.
> - Gotcha local: el webhook a `http://host.docker.internal:5153` falla porque el API redirige a https con certificado de
>   localhost; para probar en local se levanta una instancia del API solo en http (otro puerto) para el webhook.

> **ASAMBLEAS OLA 4: TRANSCRIPCION DE LA SESION (2026-11-12): 1 MIGRACION (TABLA NUEVA con RLS) + API y Web.**
> - **MIGRACION `20261112162627_AsambleaOla4Transcripcion`** (va DESPUES de `AsambleaOla3Acta`): tabla nueva
>   `sesion_transcripcion_lineas` (sesion, punto, hora, tipo Voz/Sistema, persona, unidad, autor, texto, confianza, origen) con
>   tenant_id, **RLS ENABLE + FORCE + policy tenant_isolation + GRANT a propia_app** (en la misma migracion) e indice
>   (sesion_id, hora); `sesiones.transcripcion_activa` (bool, default false). Sin datos tocados.
> - Bitacora: eventos del sistema automaticos (sala, instalacion, puntos, votaciones con resultado, poderes, cierre) + voz a
>   texto con "Mi voz a texto" (Web Speech API del NAVEGADOR, Chrome/Edge; el servidor solo recibe texto). Proveedor de pago
>   preparado detras de `ITranscripcionProvider` (hoy `NavegadorTranscripcionProvider`). Endpoints: `GET/POST
>   api/asambleas/{id}/transcripcion`, `PUT {id}/transcripcion/activa`.
> - Subtitulos en la pagina publica del residente (refresco cada 4 s con transcripcion activa). El acta (ola 3) usa la
>   transcripcion: resumen por punto en el borrador base y texto completo para la IA. `propia-ui.js?v=30`.
> - El microfono requiere HTTPS (o localhost) y permiso del navegador: en prod (https://app.propia-ad.com) aplica.
> - **Verificar en PROD tras aplicar**: `select relforcerowsecurity from pg_class where relname='sesion_transcripcion_lineas';` (t).

> **ASAMBLEAS OLA 3: ACTA REDACTADA POR IA + DOBLE FIRMA + PUBLICACION (2026-11-12): 1 MIGRACION (aditiva) + API y Web.**
> - **MIGRACION `20261112151947_AsambleaOla3Acta`** (va DESPUES de `AsambleaOla2Ley675`): solo columnas en `actas` (numero,
>   borrador_html, estado/error/fecha de redaccion, redactada_por_ia, editada, firma presidente y secretario: fecha, usuario,
>   metodo, ip; comunicado_id) + indice UNICO parcial `(tenant_id, numero) WHERE numero IS NOT NULL`. Sin datos tocados.
> - **Agente IA nuevo "Redactor de actas"** (clave `redactor-actas`): lo siembra `AgenteActaAsambleaSeeder` al arrancar (Api y
>   Web), con el primer proveedor habilitado; cada copropiedad recibe su agente al primer uso. **Verificar en PROD que el
>   proveedor/API key de IA este vigente** (en dev la key estaba "cifrada con version anterior" y la redaccion cayo al
>   borrador base, que es el comportamiento previsto).
> - Al cerrar con quorum: acta No. AAAA-NNN + borrador base con los datos del sistema + redaccion por IA en segundo plano.
>   Editar/Regenerar solo sin firmas. Firmas: presidente y secretario desde su cuenta o con codigo de 6 digitos al correo
>   (SMTP global). Con las dos -> inmutable con hash SHA-256. **En Development el codigo NO se envia por correo: vuelve en la
>   respuesta** (como /dev/login); en Production siempre se envia.
> - Publicar: PDF con membrete (plantilla "Acta de asamblea", categoria Asambleas, se crea sola si falta) en Documentos +
>   comunicado en BORRADOR en Comunicaciones (no se envia solo). Plazo legal mostrado: 20 dias habiles (art. 47).
> - Se retiraron la firma unica vieja (`FirmarActaAsync` con narrativa) y su DTO. `propia-ui.js?v=29` (`propiaUI.htmlDe`).
> - **Verificar en PROD tras aplicar**: el agente "Redactor de actas" aparece en Super Admin > Plantillas de Agentes IA.

> **ASAMBLEAS: BANDEJA CANONICA + FICHA Y ASISTENTE EN MODAL (ola 1) Y REGLAS DE LA LEY 675 (ola 2) (2026-11-12): 1 MIGRACION
> (aditiva) + API y Web cambian.**
> - **MIGRACION `20261112131928_AsambleaOla2Ley675`** (va DESPUES de `AddSuperAdminApiTokens`): solo columnas nuevas, sin
>   tablas ni datos tocados. `sesiones`: `sala_propia` (bool, default false), `presidente_persona_id`, `presidente_nombre`,
>   `secretario_persona_id`, `secretario_nombre`, `instalada_en`, `quorum_instalacion_pct`, `justificacion_quorum`,
>   `motivo_cancelacion`, `punto_actual_id` (todas nullable). `sesion_documentos`: `tipo` (int, default 0 = Otro). Las tablas
>   ya tienen RLS: no hay policy nueva.
> - **Comportamiento nuevo (Ley 675)**: sin INSTALACION (presidente + secretario, con quorum) no se abren votaciones; el
>   quorum es "MAS de la mitad" (o el criterio de Configuracion) y en segunda convocatoria basta un numero plural (2+
>   unidades); al cerrar, el quorum es el de la instalacion (corregirlo exige justificacion) y los puntos sin tratar quedan
>   "No tratado"; no se cierra con una votacion abierta; una votacion a la vez. **Sesiones que esten EN CURSO al desplegar
>   no tienen instalacion: hay que instalarlas antes de abrir votaciones** (o cerrarlas con correccion justificada).
> - Al CITAR se valida el plazo de citacion (ordinaria bloquea; extraordinaria/consejo/comite pide confirmacion -> 409) y se
>   genera la **Convocatoria en PDF** (membrete predeterminado + Chromium + storage) como documento de la sesion. Si el PDF
>   falla, la citacion queda hecha y responde con aviso. Los participantes se citan a nombre del PROPIETARIO activo de la
>   unidad (antes: el admin como placeholder).
> - Endpoints nuevos en `api/asambleas`: `PUT {id}` (MERGE), `DELETE {id}` (solo Borrador/Cancelada), `POST {id}/puntos`,
>   `DELETE puntos/{id}`, `PUT {id}/cancelar`, `POST {id}/segunda-convocatoria` (3er dia habil 8 p. m. con festivos),
>   `PUT {id}/instalar`, `PUT puntos/{id}/iniciar|tratado`, `POST votaciones/{id}/votar-bloque`, `POST {id}/documentos/archivo`.
>   Poderes: un poder por unidad, apoderado del directorio de la copropiedad, limite por persona de Configuracion.
> - **Web**: `/asambleas` = bandeja canonica de solo lectura; la ficha y "Nueva sesion" son modales (`/asambleas/{id}` y
>   `/asambleas/nueva` quedan como enlaces). Paginas `AsambleaFicha`/`AsambleaNueva` borradas. CSS nuevo
>   `css/modules/asambleas.css?v=1`, `bandeja-canonica.css?v=3`. Manual estatico en `/ayuda/asambleas.html` (+ imagenes).
> - Sin config/env nueva. **Verificar en PROD tras aplicar**: abrir /asambleas, crear una sesion de prueba en Borrador,
>   citarla (ver la Convocatoria en Documentos) y eliminarla/cancelarla.

> **API DE SUPER ADMIN CON TOKENS + API DE TODAS LAS SEMILLAS (2026-11-12): 1 MIGRACION (tabla nueva global) + API y Web.**
> - **MIGRACION `20261112110203_AddSuperAdminApiTokens`** (va DESPUES de `CorregirEtiquetasListasEnum`): tabla global
>   `super_admin_api_tokens` (sin tenant_id, sin RLS; FK a `super_admin_usuarios`, indice unico por `token_hash`) + GRANT a
>   propia_app. Solo guarda el sha256 del token.
> - **Tokens**: Super Admin > Plataforma > "Tokens de API" crea tokens `pak_...` (se muestran UNA vez; vencen en 30/90/365
>   dias o nunca; se revocan). Con `Authorization: Bearer pak_...` se llama TODA la API de Super Admin (politica SuperAdmin),
>   con el poder del Super Admin que lo creo, EXCEPTO: gestionar tokens, MFA y alta/baja del equipo A&D (exigen sesion).
>   No abre endpoints de copropiedad. Escrituras con token -> `super_admin_logs` (`API_TOKEN_USO`).
> - **Semillas**: `GET /api/admin/semillas` = indice de todo lo que siembra el Super Admin con sus rutas. Nuevos CRUD en
>   `/api/admin/semillas/{roles|comunicados|etiquetas-directorio|etiquetas-documentos|reportes}` (PUT MERGE; reportes
>   solo editar/activar; "Administrador" no se renombra ni desactiva; rol en uso no se elimina).
> - Auth: nuevo esquema `SuperAdminApiToken` en los dos hosts (Api y Web); el JwtBearer ignora los `pak_`. Sin config/env nueva.
> - **Verificar en PROD tras aplicar**: entrar a Super Admin > Tokens de API, crear uno de 30 dias, probar
>   `curl -H "Authorization: Bearer pak_..." https://app.propia-ad.com/api/admin/semillas` (200) y revocarlo (401).

> **ETIQUETAS LEGIBLES EN LISTAS DE ENUM + FIN DE `eval` BLOQUEADO POR LA CSP (2026-11-12): 1 MIGRACION (solo datos) +
> Infrastructure y Web cambian.**
> - **MIGRACION `20261112100618_CorregirEtiquetasListasEnum`** (va DESPUES de `AddMembretesDocumento`; sin cambio de
>   esquema): en `catalogo_opciones` y `lista_opciones` pasa a texto legible las etiquetas sembradas con el nombre crudo
>   del enum: Mantenimiento estado de intervencion `EnEjecucion`/`EnRevision` -> "En ejecución"/"En revisión",
>   periodicidad `Unica` -> "Única"; Equipos categoria `Climatizacion`/`Recreacion` -> con tilde; Zonas categoria
>   `Circulacion` -> "Circulación" y estado `EnMantenimiento` -> "En mantenimiento"; Directorio sexo `NoBinario`/
>   `NoIdentificado` -> "No binario"/"No identificado". SOLO donde la etiqueta es exactamente la cruda (no pisa lo que
>   A&D renombro ni lo que la copropiedad edito: `override_visual = false`). Suspende el FORCE de `lista_opciones` solo
>   durante el UPDATE. Claves `e:<Enum>` y registros sin cambios. En dev: 0 etiquetas crudas restantes.
> - La semilla (`CatalogoListasSeeder.EtiquetasEnum`) ya siembra las legibles; el fold de overrides viejos acepta el
>   nombre crudo como alias (no duplica opciones).
> - **Web**: la CSP no permite `eval`; 8 llamadas `Js.InvokeVoidAsync("eval", ...)` fallaban en silencio. La mas grave:
>   al terminar el Onboarding (paso 5, activar) la sesion no se guardaba ni redirigia a /mi-copropiedad. Ahora usan
>   funciones de `propia-ui.js` (`?v=28`) y el boton de Google navega con `NavigationManager`.
> - **Verificar en PROD tras aplicar**: `select lista, clave, label from catalogo_opciones where label in ('EnEjecucion','EnRevision','Unica','Climatizacion','Recreacion','Circulacion','EnMantenimiento','NoBinario','NoIdentificado');`
>   (0 filas). Sin config/env nueva.

> **EXPEDIENTES (/documentos) CON BANDEJA + RADICADO, Y ENCABEZADOS Y PIES DE PAGINA EN PLANTILLAS (2026-11-11, Web 0.0.281 /
> API 0.0.216): 2 MIGRACIONES (aditivas) + API y Web cambian.**
> - **MIGRACION `20261112020601_AddFolderRadicado`** (va DESPUES de `AddAgentesPlantillaVersion`): `folders` + `radicado`
>   (varchar 20) con indice UNICO parcial `(tenant_id, radicado) WHERE radicado IS NOT NULL`. **Backfill**: RAD-AAAA-NNNN a todos
>   los folders existentes, consecutivo ANUAL por copropiedad (anio de `created_at` en hora de Colombia) en orden de creacion
>   (desempate: raiz antes que subfolder, orden, nombre). Suspende el FORCE de `folders` solo durante el UPDATE. En dev: 50
>   folders, 0 sin radicado. Los folders nuevos toman el siguiente al crearse (`FoldersService.CrearFolderAsync`, reintenta si
>   choca el indice); la estructura base sembrada tambien los lleva.
> - **MIGRACION `20261112025452_AddMembretesDocumento`**: tabla nueva `membretes_documento` (encabezados y pies de pagina,
>   RLS FORCE + policy + GRANT a propia_app, indice unico parcial: un predeterminado por tipo y copropiedad) y
>   `plantillas_documento` + `encabezado_modo`, `encabezado_id`, `pie_modo`, `pie_id` (default 0 = Predeterminado: las
>   plantillas existentes quedan en Predeterminado). Sin backfill: cada copropiedad nace con "Institucional" (encabezado y pie)
>   la primera vez que se consultan sus membretes o se compone un documento, armado con su config de membrete
>   (`membrete_color_acento`, `membrete_linea_legal`, `membrete_contacto_footer`, `membrete_mostrar_logo`).
> - **Cambio visible en PQRSD**: el PDF / vista previa de la respuesta oficial se compone con el encabezado y el pie
>   PREDETERMINADOS de la copropiedad (antes el membrete era fijo en codigo). El Institucional replica el aspecto anterior
>   (identidad + tipo/radicado/fecha a la derecha + linea de color; pie con linea legal, contacto y "Operado por").
>   Firmante y numeracion siguen saliendo de la config del tenant.
> - **Verificar en PROD tras aplicar**: `select count(*) filter (where radicado is null), count(*) from folders;` (0 nulos);
>   abrir /documentos (Galeria / Tabla con RADICADO); abrir Configuracion > Plantillas de documentos > "Encabezados y pies"
>   (debe aparecer Institucional x2) y generar la vista previa de una respuesta PQRSD. Sin config/env nueva.

> **AGENTES SEMILLA CON ACTUALIZACION DESDE EL SUPER ADMIN (2026-11-11, Web 0.0.280): 1 MIGRACION (aditiva + backfill) +
> API y Web cambian.**
> - **MIGRACION `20261111234845_AddAgentesPlantillaVersion`** (va DESPUES de `AddServiciosPublicosRecibosIA`):
>   `ai_agent_templates` + `version` (default 1) + `clave` (unica, parcial); `ai_agents` + `template_id` (FK SetNull),
>   `template_version`, `template_prompt_hash`. Backfill: clave `agente-documental` / `auxiliar-administrativo` a las
>   plantillas con esos nombres, y ENLACE de cada agente de copropiedad con su plantilla por nombre (con los placeholders
>   reemplazados) + huella del prompt que la plantilla le habria puesto (si el prompt actual difiere, cuenta como EDITADO por
>   la copropiedad y la actualizacion lo respeta). Suspende el FORCE de `ai_agents` solo durante el UPDATE. En dev: 80
>   Auxiliar (80 intactos), 80 Documental (78 intactos, 2 editados), 3 Asistente; 20 agentes propios quedan sin plantilla.
> - Las semillas `AgenteDocumentalSeeder` y `AuxiliarAdministrativoSeeder` ahora corren en TODOS los ambientes pero SOLO
>   crean la plantilla si falta (no pisan prompts ni tocan agentes). **Se retira** `deploy/sql/2026-11-11_agente_documental_prompt.sql`:
>   las mejoras de prompt se hacen en Super Admin > Plantillas de Agentes IA y se llevan con "Actualizar copropiedades".
> - "Actualizar copropiedades" lleva prompt, tools, PROVEEDOR y MODELO de la plantilla (la version sube si cambia cualquiera).
> - La lectura con IA (Contratos, Seguros, Servicios publicos) y el Auxiliar Administrativo buscan su agente por la CLAVE de la
>   plantilla (no por nombre) y, si la copropiedad no lo tiene, lo CREAN al usarlo desde la plantilla.
> - **ANTES de usar en PROD**: en Super Admin > Plantillas de Agentes IA, revisar que "Agente Documental" y "Auxiliar
>   Administrativo" tengan el **proveedor con llave valida** (los agentes que se creen al usarlo toman el proveedor de la
>   plantilla; en dev la plantilla decia Gemini y la copropiedad demo usaba DeepSeek).
> - **Verificar en PROD tras aplicar**: `select name, clave, version from ai_agent_templates;` (las 2 claves asignadas);
>   `select count(*) filter (where template_id is not null), count(*) from ai_agents;`; abrir Plantillas de Agentes IA >
>   "Actualizar copropiedades" en el Agente Documental y revisar la vista previa (sin aplicar si no hace falta).
>   Sin config/env nueva.

> **SERVICIOS PUBLICOS (/servicios) CON RECIBOS LEIDOS POR IA + RECARGA AUTOMATICA AL RECONECTAR (2026-11-11): 1 MIGRACION
> (aditiva + backfill) + API y Web cambian.**
> - **MIGRACION `20261111202708_AddServiciosPublicosRecibosIA`** (va DESPUES de `AddCamposAgenteDocumental`):
>   1. `cuentas_servicio_publico`: + `referencia_normalizada`, `periodicidad` (default 1 = Mensual), `dia_pago`, `valor_min`,
>      `valor_max`, `consumo_min`, `consumo_max`. **Backfill** de `referencia_normalizada` (numero_cuenta sin espacios, puntos
>      ni guiones, mayusculas) con el FORCE suspendido solo durante el UPDATE. Si una copropiedad tiene referencias
>      DUPLICADAS, la cuenta mas antigua conserva la normalizada y las demas quedan en NULL: la migracion NO falla y las
>      reporta con `RAISE NOTICE 'Servicios publicos: referencia duplicada ...'` -> **revisar la salida del deploy** y
>      corregirlas en Servicios publicos > Configuracion. Luego crea el indice UNICO parcial (tenant_id, referencia_normalizada).
>   2. `registros_consumo_servicio`: + `fecha_limite_pago`, `lectura_anterior`, `lectura_actual`, `origen` (default 1 = Manual),
>      `archivo_key`, `archivo_nombre`.
>   3. Tablas nuevas `registros_consumo_conceptos`, `servicio_publico_campo_definiciones`, `servicio_publico_campo_valores`
>      con RLS FORCE + policy `tenant_isolation` + GRANT a `propia_app`.
>   4. `contratos_servicio`: + `cuenta_servicio_publico_id` (FK SetNull a `cuentas_servicio_publico`). El vinculo viejo
>      `servicio_id` (catalogo "Servicios contratados") se CONSERVA en la base, ya no se muestra.
>   Down: borra columnas, tablas y FK.
> - API: `PUT /api/servicios-publicos/cuentas/{id}` (merge), `POST .../recibos/evaluar|confirmar|agregar-servicio`,
>   `GET .../recibos/ejemplo/{alto|ok|ajeno}` (PDF de ejemplo con **Chromium**: usa el mismo PuppeteerSharp que los PDF de
>   PQRSD), campos propios `.../campos` y `.../campos-valores`. `/api/ocr/extraer-agente`: perfil nuevo `recibo_servicio`
>   (tipos `lista`/`decimal`/`referencia`, cuadre del desglose, 2a pasada); el prompt va en el codigo. Fotos JPG/PNG/WebP van
>   directo a vision.
> - Web: `/servicios` es la pagina nueva `ServiciosPublicosPagina` (Configuracion + Recibos y consumo); `/contratos` sigue en
>   Servicios.razor (sin el catalogo viejo). Bumps: `servicios.css?v=32`, `propia-iai.js?v=2`, `propia-pdfthumb.js?v=6`.
>   `App.razor`: el overlay "Reconectando..." ahora sondea `/health` cada 2s y **recarga solo** apenas el servidor responde
>   (antes un solo intento fallido durante el deploy dejaba al usuario con el boton "Recargar pagina").
> - **Verificar en PROD tras aplicar**: `select count(*) from cuentas_servicio_publico where numero_cuenta is not null and
>   referencia_normalizada is null` (= duplicados reportados, idealmente 0); `select relname, relforcerowsecurity from pg_class
>   where relname in ('registros_consumo_conceptos','servicio_publico_campo_definiciones','servicio_publico_campo_valores')`
>   -> `t`; en /servicios > Recibos y consumo, "Prueba con uno de ejemplo" lee el recibo con el Agente Documental.
>   Sin config/env nueva.

> **AGENTE DOCUMENTAL REFORZADO + TRANSICION "LA IA CONSUME EL DOCUMENTO" (2026-11-11): 1 MIGRACION ADITIVA + API y Web cambian.**
> - **MIGRACION `20261111163506_AddCamposAgenteDocumental`** (va DESPUES de `AddPlantillaCampos`): agrega columnas nullable
>   a `polizas` (`nit_aseguradora`, `tomador`, `asegurado`, `valor_asegurado`, `prima`, `deducible`) y a `contratos_servicio`
>   (`representante_legal`, `ciudad`). Sin datos que migrar; las tablas ya tienen RLS. Down: borra las 8 columnas.
> - `/api/ocr/extraer-agente`: perfiles ampliados (contrato y poliza), normalizacion en el servidor (NIT sin puntos con DV,
>   montos, fechas en texto, si/no), vision si el texto del PDF es pobre (acepta `Imagenes` + `Texto` + `Paginas`) y 2a
>   pasada dirigida cuando faltan datos clave. El prompt de EXTRACCION va en el codigo (llega con el deploy).
> - **Prompt base del agente (chat)**: el seeder solo corre en Development, asi que en PROD se aplica con
>   `deploy/sql/2026-11-11_agente_documental_prompt.sql` (owner `propia`; quita y repone el FORCE de `ai_agents` en la misma
>   transaccion; pisa el prompt en todas las copropiedades, como el seeder). Probado en dev: 79/79. Opcional para la extraccion.
> - Web: `css/modules/ia-ingesta.css?v=1`, `js/propia-iai.js?v=1`, `js/propia-pdfthumb.js?v=5`.
> - **Verificar en PROD tras aplicar**: `\d polizas` y `\d contratos_servicio` muestran las columnas nuevas; en Contratos >
>   Nuevo contrato, soltar un PDF muestra el panel de lectura y llena el formulario. Sin config/env nueva.

> **PLANTILLAS: CAMPOS PROPIOS (columna "+") + ASUNTO COMPLETO EN EXCEL DE PQRSD (2026-11-11): 1 MIGRACION ADITIVA + API y Web cambian.**
> - **MIGRACION `20261111140504_AddPlantillaCampos`** (va DESPUES de `AddPlantillasDocumento`): crea
>   `plantilla_campo_definiciones` y `plantilla_campo_valores` (FK en cascada a la definicion y a `plantillas_documento`),
>   ambas con RLS FORCE + policy `tenant_isolation` + GRANT a `propia_app`. Sin datos que migrar. Down: borra las 2 tablas.
> - API nueva: `/api/plantillas/campos` (GET/POST/PUT/DELETE) y `/api/plantillas/campos-valores` (GET, PUT
>   `{plantillaId}/{definicionId}`); escrituras con permiso `PLANTILLAS:Editar`. `POST /api/pqrsd/descripciones` (lectura,
>   permiso `PQRS:Ver`): texto completo del asunto para la descarga de la vista tabla.
> - **Verificar en PROD tras aplicar**: `select relname, relrowsecurity, relforcerowsecurity from pg_class where relname like
>   'plantilla_campo%'` -> ambas `t|t`. Sin config/env nueva.

> **CONFIGURACION > PLANTILLAS DE DOCUMENTOS (2026-11-11): 1 MIGRACION (con DATOS + DROP) + API y Web cambian.**
> - Modulo nuevo `/configuracion/plantillas`: catalogo central de plantillas (categorias pqrsd/cartera/asambleas/
>   comunicaciones/contratos/reservas/certificados), API `/api/plantillas`, permiso nuevo `PLANTILLAS` en la matriz
>   de Roles. PQRSD (Configurar > Plantillas y la columna PLANTILLAS de Responder) lee de aqui.
> - **MIGRACION `20261111102427_AddPlantillasDocumento`** (en este orden, en una sola migracion):
>   1. crea `plantillas_documento` (RLS FORCE + policy `tenant_isolation` + GRANT a `propia_app`);
>   2. **copia** las filas activas de `pqrsd_plantillas_respuesta` con `categoria='pqrsd'` (mismo id/tenant/fechas;
>      quita el FORCE de la tabla vieja antes de leer, para que el owner vea TODAS las filas aunque no sea superusuario);
>   3. **BORRA `pqrsd_plantillas_respuesta`** (decision de Alex). El Down la recrea y devuelve las de PQRSD.
>   4. **menu**: si existe la seccion custom "Configuracion" (menu_overrides, node_type=section), agrega el override
>      `cfg-plantillas` ahi con el sort_order de `mi-config-hub` (queda despues de "Copropiedad"). Idempotente.
> - **Verificar en PROD tras aplicar**: `select count(*) from plantillas_documento` == filas activas que tenia
>   `pqrsd_plantillas_respuesta` (en dev: 90 filas / 18 tenants); y que el item aparece en Configuracion.
> - Sin config/env nueva. Bump de `propia-tokens.css?v=11` (tokens `--propia-paper-*`).

> **INTEGRACION ASAMBLEA (2026-11-11, merge en main): 1 MIGRACION NUEVA (ADITIVA) + API y Web cambian.**
> - Voto self-service del residente (enlace firmado por token, pagina publica `/asambleas/...` sin login),
>   envio de enlaces por correo, ola A (conteo al cierre, voto secreto, fallos de correo), criterio de mayoria
>   configurable por copropiedad, y rutas publicas de Asambleas y PQRSD (`/pqr/{tenantId}`) que no exigen sesion.
> - **MIGRACION `20261110201200_AsambleaCriterioMayoria`:** agrega la columna `criterio_mayoria` (int, NOT NULL,
>   **DEFAULT 2** = "mas del porcentaje") a `asamblea_config`. No necesita datos ni backfill: las filas existentes
>   toman el default. Ya aplicada en dev (`propia_dev`).
> - **Aplicar en PROD:** `cd src/Propia.Api && dotnet ef database update --project ../Propia.Infrastructure --startup-project .`
> - **Como desplegar:** redeploy de **API y Web** + la migracion. Sin config/env nueva (el correo usa el SMTP ya configurado).
> - **Rollback:** redeploy previo; la columna puede quedarse (aditiva, con default).
>

> **VERSION A DESPLEGAR = 0.0.276 (Web) + API (nuevos endpoints)** (sigue a 0.0.275, 2026-11-04).
> **1 MIGRACION NUEVA (ADITIVA) + LA API CAMBIA. Redeployar API y Web.**
> **Contratos: el modal de Contrato queda identico a la maqueta (modal-contrato.html), hermano del de Poliza.**
> Cambios de esta tanda:
> - **Modal de Contrato a 2 columnas:** la pestana **Contrato** pasa a formulario (izquierda, scroll propio) +
>   **panel de Actividad lateral** (`.act-*`, chat por-contrato, mismo look que Poliza/Tarea/PQRSD) a la derecha.
>   En contrato NUEVO queda a 1 columna (sin Actividad hasta guardar). El frame estandar 1056x86vh ya existia.
> - **Chat por-contrato (MIGRACION aditiva `20261104160730_AddContratoComentario`):** tabla nueva
>   `contrato_comentarios` (RLS FORCE + policy `tenant_isolation` + GRANT a `propia_app`, FK a `contratos_servicio`
>   ON DELETE CASCADE) + endpoints `GET/POST /api/servicios/contratos/{id}/comentarios`. Espejo EXACTO de
>   `poliza_reclamacion_comentarios`. No toca datos existentes. `ServiciosService` ahora recibe `IHttpContextAccessor`
>   (para el autor del comentario desde los claims) — ya registrado en DI, no cambia config.
> - **Pestana Documentos = panel comun `DocumentosPanel`** (miniaturas + visor inline + lightbox) sobre los
>   **adjuntos de contrato que ya existian** (endpoint `/api/servicios/contratos/{id}/adjuntos`, sin backend nuevo).
>   Se conservan arriba los **Expedientes conectados** y abajo **Programar tarea** (no estan en la maqueta pero son
>   features vivas).
> - **Configuracion de alertas:** se agregan "Avisar antes del vencimiento" (checkbox) y "Canal de aviso"
>   (informativo, default del sistema) para calcar la maqueta; el canal NO se persiste por-contrato.
> - **Vinculos internos** (Servicio/Proyecto/Valor mensual) se **conservan** (decision de Alex) aunque la maqueta
>   los retira: hoy solo se capturan ahi. Icono del header -> `file-signature`. Bump `servicios.css ?v=25`.
> - Todo por tokens `--propia-*` (ok en claro y oscuro).
>
> **Aplicar la migracion:** `cd src/Propia.Api && dotnet ef database update --project ../Propia.Infrastructure --startup-project .`
> **Como desplegar:** redeploy de **API y Web** (Railway) + aplicar la migracion (aditiva). NO tocar config/env.
> **Rollback:** redeploy del artefacto previo (0.0.275); la tabla nueva puede quedarse (es aditiva y nada mas la usa).
> **Verificado** E2E en dev (demo "Conjunto Altos del Bosque", contrato Aseo Total SAS): modal a 2 columnas con
> Actividad (mensaje persiste fila en BD + estilo "mine"), Documentos (subida real por API -> miniatura + visor +
> borrado), Alertas y Vinculos, claro y oscuro. `dotnet build` 0 err / 46 warn (baseline); RlsCoverage + test de
> aislamiento de `contrato_comentarios` verdes. Datos de prueba borrados.
>
> **VERSION PREVIA = 0.0.275 (Web) + API (nuevos endpoints)** (sigue a 0.0.274, 2026-11-03).
> **1 MIGRACION NUEVA (ADITIVA) + LA API CAMBIA. Redeployar API y Web.**
> **Seguros: el modal de Poliza queda identico al diseno CARNET / 2 columnas de la maqueta (modal-poliza.html).**
> Cambios de esta tanda:
> - **Modal de Poliza a 2 columnas:** la pestana **Poliza** pasa a formulario (izquierda) + **panel de Actividad
>   lateral** (`.act-*`, chat por-poliza, mismo look que Tarea/PQRSD) a la derecha. Antes el chat vivia dentro de
>   la pestana Reclamaciones; ahora es columna permanente de la vista por defecto.
> - **Pestana Documentos = panel comun `DocumentosPanel`** (caratula, certificados y anexos con miniaturas +
>   visor inline + lightbox). Reemplaza el viejo enlace "expediente". **MIGRACION aditiva
>   `20261104010324_AddPolizaDocumentos`**: tabla nueva `poliza_documentos` (RLS FORCE + policy `tenant_isolation`
>   + GRANT a `propia_app`, FK a `polizas` ON DELETE CASCADE) y endpoints nuevos
>   `GET/POST/DELETE /api/seguros/polizas/{id}/documentos` (POST/DELETE gateados a Administrador). No toca datos
>   existentes.
> - **Reclamaciones intactas:** CRUD completo (tabla + nueva reclamacion + cerrar con monto reconocido); solo se
>   alinearon estilos y se saco el chat (ahora en Actividad).
> - **Ortografia de produccion** en el modal: Poliza, Numero, Finalizacion, etc. **Aseguradora y Corredor** siguen
>   como relacion al Directorio (`SelectorPersona`) + snapshot de nombre.
> - Todo por tokens `--propia-*` (ok en claro y oscuro). El CSS de Seguros es inline en `Seguros.razor`, por eso
>   NO hay bump de `?v` de CSS en `App.razor`.
>
> **Aplicar la migracion:** `cd src/Propia.Api && dotnet ef database update --project ../Propia.Infrastructure --startup-project .`
> **Como desplegar:** redeploy de **API y Web** (Railway) + aplicar la migracion (aditiva). NO tocar config/env.
> **Rollback:** redeploy del artefacto previo (0.0.274); la tabla nueva puede quedarse (es aditiva y nada mas la usa).
> **Verificado** E2E en dev (demo "Conjunto Altos del Bosque", poliza AR-2025-4471): Actividad (mensaje persiste
> entre reaperturas + estilo "mine"), Documentos (subida real por API -> miniatura + visor PDF + borrado),
> Reclamaciones CRUD intacto, claro y oscuro. `dotnet build` 0 errores; tests Seguros 28/28 + RlsCoverage verdes
> (la tabla nueva pasa la cobertura de RLS). Datos de prueba borrados.
>
> **VERSION PREVIA = 0.0.274 (Web)** (sigue a 0.0.273, 2026-11-03). **SOLO CODIGO FRONTEND, SIN MIGRACION,
> SIN CONFIG. API SIN CAMBIOS (diff de Api/Infrastructure/Domain/Application vacio). Redeployar SOLO Web.**
> Cambios de esta tanda (todos UI; commits 454b09de, 63b87516, 05f3b234 + bump):
> - **Mi Copropiedad -> Identidad:** la seccion pasa a un **CARNET a 2 columnas** (resumen a la izquierda +
>   datos en lista label/valor con hairline, por secciones). Elimina la grilla `.mc-readgrid` que mostraba la
>   banda gris en filas incompletas; vacios -> "—". CSS `.mcv2-*` por tokens `--propia-*` (ok en claro y oscuro).
>   Ruta: `/configuracion-copropiedad` (pestana General). Bump `mi-copropiedad.css ?v=6`.
> - **Tareas (vista tabla):** el editor inline de **Descripcion** y el dropdown de **Asignado** ya NO se recortan
>   al abrirse en la ultima fila (pasan a `position:fixed` anclado al clic, patron `.tb-etqpop`). Asignado muestra
>   una **pildora con el nombre** (antes solo el circulo). Ayuda del alta inline corregida ("Enter o clic fuera
>   para guardar; Tab entre campos; Esc cancelar"). Bump `tareas.css ?v=58`.
> - **Editor de estados (PQRSD / Contratos / Tareas):** los mensajes de validacion/rechazo salen **dentro del
>   modal** (antes en el banner de pagina, detras del modal). Contratos ademas lee el error del API al
>   eliminar/mover etapa.
> - **SelectorPersona:** oculta la linea de documento cuando esta vacia.
>
> **Como desplegar:** redeploy de **Web** (Railway). **NO** ejecutar migraciones (no hay). **NO** tocar
> config/env. El `?v` de los CSS ya esta bumpeado, no hace falta purgar cache manualmente.
> **Rollback:** redeploy del artefacto previo (0.0.273); **no toca BD**, es seguro.
> **Verificado** E2E en dev (demo "Conjunto Altos del Bosque" + "Edificio Portal del Sol"), claro y oscuro,
> responsive; `dotnet build` 0 errores.
>
> _Nota de gap: las versiones 0.0.263-0.0.273 (olas de "color por copropiedad" en campos-lista: Ola 2b/2c/3/3b/3c,
> todas frontend) ya estan en `main` pero NO quedaron documentadas en este handoff por las sesiones del equipo.
> Este bloque 0.0.274 reanuda el registro desde el estado actual de `main`._
>
> **VERSION PREVIA = 0.0.262 (Web) + 0.0.215 (API)** (sigue a 0.0.260, 2026-10-29). **1 MIGRACION NUEVA
> (ADITIVA), SIN CONFIG. Redeployar API y Web.** **PQRSD: color por copropiedad en estado/tipo/categoria (Ola 1).**
> - **0.0.261 (Web, sin migracion):** PQRSD·**estado** -> la celda ETAPA de la tabla ahora se pinta con el color
>   del estado (igual que el dot de la columna del Kanban); y "Editar campo" de estado/tipo/categoria muestra el
>   boton "Gestionar colores y orden" que abre el panel de config en la pestana correcta.
> - **0.0.262 Web + 0.0.215 API (CON migracion):** PQRSD·**tipo** y **categoria** -> **MIGRACION aditiva**
>   `20261029153431_AddColorPqrsdTipoCategoria` (agrega columna `color` a `pqrsd_tipos` y `pqrsd_categorias`; no
>   toca datos ni la metadata legal/plazos). Picker de color en las pestanas Tipos/Categorias del panel; las
>   celdas TIPO y CATEGORIA de la tabla se pintan con el color (mapeo por TipoNombre/base y por Nombre). Color es
>   solo display: el motor legal (plazos Ley 1755, workflow) NO se toca. Los handlers de rename/dias/legal/activa
>   preservan el color (ya no lo pisan). Verificado E2E en demo (categoria Administracion -> celdas #ff8a3d; tipo
>   Peticion -> celdas #2ec4b6; revertido a null por SQL). Build 0 errores.
>
> **Aplicar la migracion:** `cd src/Propia.Api && dotnet ef database update --project ../Propia.Infrastructure --startup-project .`
> Rollback = redeploy previo (la migracion aditiva puede quedarse). Parte 2 de la Ola 1; falta Directorio·etiquetas.
>
> **VERSION PREVIA = 0.0.260 (Web)** (sigue a 0.0.259, 2026-10-29). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.214). **Unidades: color y ocultar por copropiedad en los campos-lista del
> sistema (Tipo/Estado) — Ola 0 del plan.** La copropiedad ya puede, desde "Editar campo" -> "Gestionar colores
> y orden", cambiar el COLOR de cada opcion (se pinta en la celda como pill) y OCULTAR opciones (en vez de
> borrar): las ocultas dejan de ofrecerse en nuevas filas pero las unidades que ya las usan las conservan; las
> opciones de fabrica (semilla A&D) no se eliminan, solo se ocultan (candado), solo las propias de la
> copropiedad se borran. El editor completo YA existia en `DistribucionPanel` (popup `_listaAbierta` con la
> regla 3 implementada) pero estaba HUERFANO (anidado en el gestor viejo `_configCamposAbierto` que ya no se
> abre, y nada lo llamaba). Fix: (1) el modal `EditarCampoSistemaModal` muestra el boton "Gestionar colores y
> orden" (`AbrirGestorAvanzado`) que reabre el editor; (2) el popup se saco a nivel superior (tiene su propio
> backdrop); (3) las celdas `tipo`/`estado` ahora pintan el color (`ColorTipoCelda`/`ColorEstadoCelda` +
> `SelectListaStyle`). Sin migracion ni cambio de schema (el override vive en `unidad_campos_config.Opciones`,
> ya existente). Verificado E2E en demo (color+ocultar+regla3+con-vigente). Rollback = redeploy previo.
>
> Nota: es la Ola 0 (solo Unidades) de un rollout por olas; el resto de modulos va en olas siguientes (ver
> Obsidian "Inventario - Color y Ocultar por copropiedad en campos-lista (olas)").
>
> **VERSION PREVIA = 0.0.259 (Web) + 0.0.214 (API)** (sigue a 0.0.258, 2026-10-29). **SOLO CODIGO, SIN
> MIGRACION, SIN CONFIG.** **OJO: esta version SI cambia la API (0.0.213 -> 0.0.214); hay que redeployar API,
> no solo Web.** **Fix: la ficha de un residente ya no da "404 (Not Found)" ni se queda en "Cargando roles...".**
> Causa: la lista de Residentes se arma de `unidad_personas`, pero la ficha (GET `/api/directorio/personas/{id}`)
> exigia una fila en `directorio_vinculos` (chequeo de seguridad S-08). Residentes de carga masiva/seed tienen el
> link de unidad pero NO esa fila -> su ficha daba 404 (y "Cargando roles..." colgado, porque la carga abortaba
> antes). Afecta varias copropiedades (en una, 11 de 13 residentes). Fix en `DirectorioService.TieneVinculoEnTenantAsync`
> (Propia.Infrastructure): ademas del vinculo de directorio, acepta como vinculo valido un link de `unidad_personas`
> en el tenant actual (TenantEntity -> ya acotado al tenant; un residente de una unidad del tenant SI esta vinculado;
> no debilita S-08 ni filtra de mas). Tambien resiliencia en `FichaResidenteModal`: el spinner de roles se libera
> siempre (`finally`) aunque la carga falle. **Sin migracion ni backfill de datos.** Verificado E2E en el demo:
> se borro el `directorio_vinculos` de un residente -> con el codigo viejo reproducia el 404 exacto; con el fix
> carga completo (nombre/correo/foto/roles); vinculo restaurado despues. Sin regresion (residentes con vinculo
> cargan igual; tests `DirectorioFlowTests` no afectados). Rollback = redeploy del artefacto previo (no toca BD).
>
> Nota aparte (no bloquea): queda la inconsistencia de datos de fondo (residentes con `unidad_personas` pero sin
> `directorio_vinculos`); el fix la hace inofensiva para la ficha. Backfill opcional + revisar el camino de alta
> de residentes (que cree ambos) queda para decidir con Alex.
>
> **VERSION PREVIA = 0.0.258 (Web)** (sigue a 0.0.255, 2026-10-29). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). Modal "Editar usuario" (`UsuariosPanel.razor` + `usuarios.css?v=28`),
> acercandolo al canon de las fichas Residentes/Terceros (3 cambios acumulados, solo frontend):
> - **0.0.256** - Redistribucion a 2 columnas canon Residentes (`.usr-ficha-cols` 4fr/8fr): columna izquierda con
>   imagen grande dedicada (avatar 150px) + ROL/CARGO debajo en seccion con divisor; columna derecha ancha con
>   los datos (Nombre, Documento, Correo, Celular) + Estado + Datos del sistema + Persona unica.
> - **0.0.257** - Pestanas **Documentos** (canon `DocumentosPanel`, reusa adjuntos de Directorio por la PersonaId
>   del usuario) e **Historial** (hitos del acceso: vinculacion/ultimo acceso/aceptacion datos/estado). Las
>   acciones del header (Guardar/Revocar) se gatean a la pestana Perfil. Solo aparecen al editar (no al crear).
> - **0.0.258** - Navegacion **anterior/siguiente** entre registros en el header (canon ficha Residentes) +
>   **edicion de identidad**: Nombres/Apellidos/Correo/Celular editables, se guardan en la Persona del Directorio
>   (`PUT /api/directorio/personas/{id}`, mismo mecanismo que Residentes; el Documento no se edita). Guard: si la
>   persona no existe (cuenta sembrada sin persona en el Directorio, p.ej. admin demo -> 404) esos campos quedan
>   de solo lectura y el celular usa el endpoint propio del usuario, sin fallo silencioso ni regresion.
>
> Verificado en runtime (demo): navegacion 1/2<->2/2; edicion del celular de un usuario real persiste y sobrevive
> al reinicio (en BD); admin demo cae al modo solo-lectura. Documentos carga por PersonaId; Historial muestra los
> hitos. Build 0 errores, sin warnings nuevos. Rollback = redeploy del artefacto previo (no toca BD).
>
> **VERSION PREVIA = 0.0.255 (Web)** (sigue a 0.0.254, 2026-10-28). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). **Usuarios - ancho del modal Editar usuario igualado a las fichas.**
> `.usr-modal-user` pasa de `width:900px` a `width:1056px; max-width:96vw; max-height:86vh`, el mismo ancho
> intrinseco que las fichas de Residentes/Terceros (is-fixedh 1056 x 86vh) y que la ficha de rol
> (`.usr-modal-roles`). En viewports anchos ambos miden 1056; en panes estrechas caen a su cap responsive
> (dif ~7px por el padding del overlay, imperceptible). CSS module (`usuarios.css?v=25`). Verificado en runtime.
> Rollback = redeploy del artefacto previo.
>
> **VERSION PREVIA = 0.0.254 (Web)** (sigue a 0.0.253, 2026-10-28). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). **Usuarios - bordes simetricos del modal Editar usuario.** La barra de
> scroll vertical de `.usr-modal-body` comia ~15px solo del lado derecho (margen izq 24 / der 24+scroll), dejando
> el formulario visualmente corrido. Fix: `scrollbar-gutter: stable both-edges` reserva el ancho de la barra en
> AMBOS lados -> gutters 39/39 simetricos, contenido centrado. CSS module (`usuarios.css?v=24` en App.razor).
> Verificado en runtime (demo). Rollback = redeploy del artefacto previo.
>
> **VERSION PREVIA = 0.0.253 (Web)** (sigue a 0.0.250, 2026-10-28). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). Homogeneizacion de las fichas Terceros/Residentes (3 cambios acumulados,
> solo frontend; `<style>` inline, no toca CSS module ni `?v=`):
> - **0.0.251** - Pestana **Documentos de Terceros** (`FichaTerceroModal`) pasa del listado viejo `.fr-doc*` al
>   componente compartido `DocumentosPanel` (miniaturas + visor inline + lightbox), igual que Residentes/Zonas
>   (`Padding="0"` porque `.pm-body` no es flex-column). Reusa el mismo backend de adjuntos de Directorio
>   (Persona/Empresa); `SubirDocumento` ahora multi-archivo. Se quito CSS `.fr-doc*` + `FmtTam` (muertos).
> - **0.0.252** - **Acceso bajo la foto en Residentes** (`FichaResidenteModal`): se retira la pestana "Acceso"
>   (de la 0.0.248) y su seccion (ACCESO AL SISTEMA + hint + chips de rol + asignar/quitar + nota de invitacion)
>   vuelve a la columna izquierda del Perfil, debajo de la foto (pedido de Alex). El rol ya no se duplica como
>   chip arriba (queda solo el de relacion). Header: lapiz/guardar/eliminar vuelven a gatearse solo en Perfil.
> - **0.0.253** - **Terceros "Servicio que presta" estructurado** (`FichaTerceroModal`): la columna izquierda
>   calca a Residentes (etiqueta "FOTO DE LA PERSONA"/"LOGO DE LA EMPRESA"; los servicios pasan de botones
>   sueltos a una seccion `.fr-access` con divisor + titulo + hint + chips pill + "Clic para asignar"). Se quito
>   CSS `.fr-tags`/`.chip`/`.chip-x` (muertos).
>
> Verificado en runtime (demo): Terceros Documentos (Luz Adriana con doc real: miniatura+visor+lightbox),
> Residentes Acceso bajo la foto (Mariano), Terceros Servicio estructurado (lectura+edicion). Build 0 errores,
> sin warnings nuevos. Rollback = redeploy del artefacto previo (no toca BD).
>
> **VERSION PREVIA = 0.0.250 (Web)** (sigue a 0.0.249, 2026-10-28). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). **Rollout del fix de "recuperar sesion ante 401 (token vencido)" al
> resto de los modales de ficha** (la 0.0.249 ya lo hizo en Terceros+Residentes). Mismo patron: ante un 401
> en la carga, `SessionHelper.HandleUnauthorizedAsync` (refresh sliding o /login), actualizar `Jwt` y reintentar
> una vez. **15 modales ahora cubiertos** (los 2 previos + 13 nuevos): FichaEquipo, FichaZona, FichaEmpresa,
> GestionarUnidades, GestionarFinanzas, GestionarEquipo, GestionarPqrsd, NuevaPqrsdWizard, NuevaTarea,
> ReporteContratosPorVencer, y GestionarGobierno/GestionarServicios/GestionarPlantillasPqrsd/RedactarRespuestaPqrsd/
> BitacoraCambios (estos 5 tragaban el 401 en un `catch` sordo -> ahora interceptan el 401 antes de dejar la
> lista vacia). **3 modales NO necesitaban el fix** (no cargan datos autenticados al abrir): GestionarZonas,
> GestionarEquiposActivos, EditarIdentidad. Cada cambio es aditivo (inyectar IJSRuntime/NavigationManager si
> faltaban + extraer/parametrizar el metodo de carga con `reintento` + una clausula catch). Sin backend ni BD;
> `<style>`/config sin cambios. Verificado: build 0 errores, sin warnings nuevos; GestionarGobierno carga
> normal en runtime; el patron ya fue probado E2E en Terceros (0.0.249). Rollback = redeploy del artefacto
> previo (no toca BD).
>
> **VERSION PREVIA = 0.0.249 (Web)** (sigue a 0.0.248, 2026-10-28). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). **Fix: los modales de ficha de Terceros y Residentes ya recuperan la
> sesion ante un 401 (token vencido), en vez de mostrar "Response status code does not indicate success: 401".**
> Causa: el JWT dura 8h; cuando vence, los modales usaban el `Jwt` snapshot y mostraban el 401 crudo (las
> paginas si refrescan). Fix: `FichaTerceroModal` y `FichaResidenteModal` ahora, ante un 401 en la carga,
> llaman `SessionHelper.HandleUnauthorizedAsync` (refresh sliding `/connect/refresh` o redireccion a /login),
> actualizan el `Jwt` y reintentan una vez -- mismo patron que `DirectorioPanel`. Inyectan `IJSRuntime` +
> `NavigationManager`; la carga se extrajo a `CargarAsync(reintento)`. Sin backend ni BD. Verificado E2E en
> runtime bajando el token a 2 min: el modal de Terceros dio **401 -> refresh -> 200** (log del API) y cargo
> los datos en vez del error; sin regresion con token valido (Terceros y Residentes cargan normal). **PENDIENTE
> (no incluido):** el mismo fix falta en los otros ~18 modales de ficha con `Jwt` snapshot (mismo bug latente);
> rollout en una ola aparte. Rollback = redeploy del artefacto previo (no toca BD).
>
> **VERSION PREVIA = 0.0.248 (Web)** (sigue a 0.0.247, 2026-10-28). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). **Ficha de Residentes reorganizada en 4 pestanas (canon Terceros):
> Perfil / Documentos / Comentarios / Acceso.** En `FichaResidenteModal` el tab unico "Ficha del residente"
> (que amontonaba datos + comentarios + un bloque "Acceso al sistema" en un solo scroll) se partio: el tab
> **Perfil** queda solo con foto/chips + DATOS; **Comentarios** y **Acceso** pasan a tabs propios; Documentos
> sigue con `DocumentosPanel` (sin cambios). El lapiz/guardar del header se habilita en Perfil **y** Acceso
> (el rol se sigue guardando junto con los datos via el checkmark; el modelo de guardado separado queda para
> una fase futura); la papelera "quitar de la unidad" solo en Perfil. Se quito CSS muerto (`.fr-roles`,
> `.fr-sectlbl--sep`). Sin cambios de backend ni de datos; `<style>` inline (no toca CSS module ni `?v=`).
> Verificado en runtime (demo, residente Mariano): 4 tabs, Perfil limpio, Comentarios y Acceso funcionan
> (chip de rol removible + roles disponibles), Documentos sin regresion. Build 0 errores / 45 warnings
> (baseline). Rollback = redeploy del artefacto previo (no toca BD).
>
> **VERSION PREVIA = 0.0.247 (Web)** (sigue a 0.0.246, 2026-10-28). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). **Documentos de Residentes AHORA en una pestana propia** (canon
> Zonas/Unidades). En `FichaResidenteModal` los documentos ya no son una seccion inline del scroll de la ficha:
> se agrego una barra de pestanas (`.fr-tabs`, mismos valores que `.fz-tabs` de Zonas) con **"Ficha del
> residente"** y **"Documentos (N)"** (contador). La pestana Documentos usa `<DocumentosPanel Fill="true">`
> (ocupa todo el alto del modal, como la pestana Documentos de Zonas). El lapiz/eliminar del header quedan
> gateados a la pestana Ficha. Mismo backend de adjuntos de Directorio (sin cambios de API ni BD); `<style>`
> inline (no toca CSS module ni `?v=`). Verificado en runtime (demo, residente Mariano): dos pestanas, panel
> Fill a alto completo, subida (por API) + render en visor, borrado por la X con contador 1->0. Rollback =
> redeploy del artefacto previo (no toca BD).
>
> **VERSION PREVIA = 0.0.246 (Web)** (sigue a 0.0.245, 2026-10-27). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.213). **Pestana "Documentos" homogenea tambien en Residentes**
> (`FichaResidenteModal`): la seccion "DOCUMENTOS (CEDULA, RUT, ETC.)" pasa de una lista simple al mismo canon
> compartido `DocumentosPanel` (miniaturas + visor inline con lightbox / iframe PDF, subida multiple). Reutiliza
> el backend de adjuntos de Directorio que YA existia (`GET/POST api/directorio/adjuntos/Persona/{id}`,
> `DELETE api/directorio/adjuntos/{id}`; una persona = un residente), asi que no hay migracion ni cambio de API.
> La subida/borrado quedan disponibles siempre en el panel (como en los otros modulos), no solo en modo edicion;
> el RBAC del endpoint (`Directorio` Crear/Eliminar) sigue protegiendo el servidor. Se quito CSS/ayudante muerto
> (`.fr-doc*`, `FmtTam`). Verificado en runtime (demo): render de PDF+imagen, cambio de visor, borrado con
> reselección, subida multiple por API. Rollback = redeploy del artefacto previo (no toca BD).
>
> **VERSION PREVIA = 0.0.245 (Web) + 0.0.213 (API)** (sigue a 0.0.244, 2026-10-27). **1 MIGRACION NUEVA
> (ADITIVA), SIN CONFIG.** **Pestana "Documentos" homogenea en Zonas, Unidades privadas y Equipos** (mismo
> canon PQRSD: columna de miniaturas + visor inline con lightbox para imagenes / iframe para PDF / tarjeta
> de archivo). Se extrajo un componente compartido `Components/Shared/DocumentosPanel.razor` (clases `.dap-*`,
> `<style>` global) que consumen los 3 modales (`FichaZonaModal`, `GestionarUnidadesModal`, `FichaEquipoModal`),
> para no triplicar el markup. **Zonas y Unidades = solo frontend** (sus endpoints de documentos ya existian).
> **Equipos = backend nuevo** (no existia): entidad `EquipoDocumento`, DbSet, model config (FK cascade +
> indices + HasQueryFilter) y **1 MIGRACION `20261028010516_AddEquipoDocumentos`** -- crea la tabla
> `equipo_documentos` con **RLS FORCE + policy `tenant_isolation` + GRANT a `propia_app`** (bloque RLS agregado
> a mano; EF no lo genera). APLICAR en prod con `dotnet ef database update` (owner `propia`). Aditiva, sin
> backup especial, aplicada en `propia_dev` el 2026-10-27 (OK de Alex). API: DTO `EquipoDocumentoDto` +
> `Documentos` en `EquipoFichaDto`; servicio `Agregar/EliminarEquipoDocumentoAsync`; endpoints
> `POST api/mi-copropiedad/equipos/{id}/documentos` (RequierePermiso MiCopropiedad.Crear, max 10MB) y
> `DELETE api/mi-copropiedad/equipos/documentos/{docId}` (MiCopropiedad.Eliminar). Blobs en
> `tenants/{tid}/equipos/{id}/docs/`. **Sin config nueva.** Verificado en runtime: los 3 modulos suben/ven/
> borran documentos (Equipos probado por API real + render en el navegador interno). Rollback = `Down`
> (dropea `equipo_documentos`; las otras 2 tablas de documentos no se tocan).
>
> **VERSION PREVIA = 0.0.244 (Web)** (sigue a 0.0.243, 2026-10-27). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.212). **Ola 3 (parte 3) de "totales por columna en grupos": Directorio**
> (`/directorio`), ambas sub-vistas (**Personas** y **Empresas**). Con esto el rollout queda COMPLETO en todos
> los modulos de vista-tabla. Directorio es padre (`DirectorioPanel`) + 2 sub-vistas con grid propio: el menu
> y el estado (`_aggDir`) viven en el padre y se pasan a cada hija por un nuevo parametro `Agg`; cada hija
> pinta su cabecera de grupo (antes un banner flex) como una fila en su mismo grid, con la franja al nivel del
> contenedor y el total alineado bajo cada columna. Numericas = solo campos propios Numero/Moneda/Porcentaje
> (las columnas de sistema del Directorio son texto; los campos propios se comparten entre ambas pestanas).
> **Bump `directorio.css?v=13`** en `App.razor`. Verificado en runtime: Personas (Contar 200 por grupo CC),
> Empresas (Contar 2 por grupo). Sin advertencias nuevas (baseline 45).
>
> **Resumen del rollout completo (0.0.240 -> 0.0.244, todo solo codigo):** la funcion "totales por columna en
> grupos" (Suma/Promedio/Minimo/Maximo/Contar, opt-in por la flecha de columna, persistido por modulo en
> localStorage) esta ahora en TODOS los modulos de vista-tabla: Unidades y Tareas (previos), Contratos, PQRSD,
> Equipos/Activos, Residentes, Polizas/Seguros, Zonas, Mascotas, Vehiculos, Usuarios, Roles y Directorio.
> Componentes compartidos tocados una sola vez: `TablaColMenu` (`ModoAgregado`/`AggOferta`), `TablaGruposRenderTr`
> y `TablaGruposRender` (`CabeceraTemplate` opcional, retrocompatible). Sin migracion ni config en toda la serie.
>
> **VERSION PREVIA = 0.0.243 (Web)** (sigue a 0.0.242, 2026-10-27). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.212). **Ola 3 (parte 2) de "totales por columna en grupos": Roles**
> (`/roles`). La tabla de Roles usa la tabla compartida `tbl` con agrupacion manual (un solo nivel, por
> Categoria o Tipo); la fila de grupo (antes un `<td colspan>` unico) pasa a pintar un total por columna. La
> unica columna numerica es "usuarios" (usuarios asignados), que suma por grupo; Contar aplica a cualquier
> columna. **Bump `roles.css?v=16`** en `App.razor`. Verificado en runtime: suma de usuarios por categoria
> (Administrativo 2, Personal Operativo 0, Portal Residente 244). **Directorio queda fuera de esta tanda**
> (pendiente de decision: es el de mayor esfuerzo y menor valor del rollout — padre + 2 sub-vistas
> heterogeneas con grid propio; un directorio de personas/empresas rara vez suma campos numericos).
>
> **VERSION PREVIA = 0.0.242 (Web)** (sigue a 0.0.241, 2026-10-27). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.212). **Ola 3 (parte 1) de "totales por columna en grupos"**: se extiende la
> funcion a **Zonas comunes** (`/zonas-comunes`), **Mascotas** (`/mascotas`), **Vehiculos** (`/vehiculos`) y
> **Usuarios** (`/usuarios`). Zonas/Mascotas/Vehiculos reusan el `CabeceraTemplate` del `TablaGruposRender`
> (sin cambios en el componente). Usuarios tiene arquitectura padre/hijo: el menu y el estado de agregado
> viven en `UsuariosPanel` y la cabecera se pasa al hijo `UsuariosTablaVista` por un nuevo parametro
> `CabeceraGrupo`. Numericas: Zonas (aforo, tarifa + custom); Mascotas/Vehiculos/Usuarios solo custom
> Numero/Moneda/Porcentaje (sus columnas de sistema son texto). **Bump `usuarios.css?v=23`** en `App.razor`.
> Verificado en runtime: Zonas (suma de aforo 20/60), Usuarios (Contar 1/1 por grupo). Sin advertencias nuevas
> (baseline 45). **Pendiente Ola 3 (parte 2): Directorio y Roles** (render no estandar: Directorio = padre + 2
> sub-vistas heterogeneas; Roles = tabla con agrupacion manual).
>
> **VERSION PREVIA = 0.0.241 (Web)** (sigue a 0.0.240, 2026-10-27). **SOLO CODIGO, SIN MIGRACION, SIN
> CONFIG.** API sin cambios (0.0.212). **Ola 2 de "totales por columna en grupos"**: se extiende la funcion
> (Suma/Promedio/Minimo/Maximo/Contar, opt-in desde la flecha de columna, persistido por modulo en
> localStorage) a **Equipos/Activos** (`/equipos-activos`), **Residentes** (`/residentes`) y **Polizas/Seguros**
> (`/seguros`). Estos usan render de grupo **div-grid** (no `<table>`): se agrega un `CabeceraTemplate` opcional
> y retrocompatible al componente compartido `TablaGruposRender` (los consumidores que no lo pasan siguen con
> el banner clasico); Seguros, que tiene su propio aplanado, lleva el nodo del grupo en su record `Fila`. La
> cabecera de grupo pasa a ser una fila en el MISMO grid que las filas, con la franja a nivel del contenedor
> (cubre toda la fila) y el total alineado bajo cada columna. "Contar (no vacios)" usa getters dedicados por
> clave de columna en Seguros (`TextoAggColS`), y `SortStr*` en Equipos/Residentes. Verificado en runtime:
> Equipos (suma de Cantidad 2/2 + Contar), Residentes (Contar 1/591), Seguros (VALOR $147M/$273M, cuotas 18/19).
> Sin advertencias nuevas (las de `EquiposActivosPanel:888`/`ResidentesPanel:639` son campos sin usar previos).
> Pendiente Ola 3: Zonas, Directorio, Mascotas, Vehiculos, Usuarios, Roles.
>
> **VERSION PREVIA = 0.0.240 (Web)** (base `main` HEAD `e2973c0b` = 0.0.239, 2026-10-27). **SOLO
> CODIGO, SIN MIGRACION, SIN CONFIG, SIN PAQUETES NUEVOS.** API sin cambios (sigue 0.0.212). Tanda de
> vista-tabla: (1) **decimales hasta 6** (antes 4) en el formato numerico de campos, en TODOS los modulos
> (CrearCampoModal/EditarCampoSistemaModal/ConfigCamposEntidad); (2) **totales por columna en grupos**
> (Suma/Promedio/Minimo/Maximo/Contar), opt-in desde la flecha de columna, persistido por modulo en
> localStorage (clave `propia_agregado_<modulo>`), rollout Unidades (piloto, +Contar/Min/Max) + **Ola 1
> Contratos y PQRSD** (Tareas ya lo tenia); componentes compartidos nuevos: `TablaColMenu.ModoAgregado`
> + `AggOferta`, `TablaGruposRenderTr.CabeceraTemplate` (opcional, retrocompatible); (3) **fix** de la
> franja del total de grupo que se cortaba en el primer total (ahora cubre toda la fila). **Bump
> `tabla-grupos.css?v=3`** en `App.razor`. Toda la persistencia es cliente (localStorage); nada toca BD.
> Verificado en runtime (demo). Detalle en `deploy/DEPLOY_HANDOFF_2026-10-27_v0.0.240.md`.
>
> **VERSION PREVIA = 0.0.239 (Web)** (`main` HEAD `1b63c211`, 2026-10-26). **MI TANDA (sesion UI) ES
> SOLO CODIGO, SIN MIGRACION NI CONFIG:** (1) campos **Funcion/calculado** ahora ofrecidos en el "+" de los 8
> modulos que no exponen relaciones (Vehiculos, Mascotas, Zonas, Equipos, Residentes, Directorio, Contratos,
> Polizas) via el nuevo parametro `OfreceFuncion` de `CrearCampoModal` (el computo ya estaba en backend);
> (2) tres **indicadores** en Unidades Privadas (`/distribucion`): total de unidades, apartamentos y suma de
> coeficientes (con `%`), mismo patron visual que los KPIs de Usuarios; (3) **Equipos (tabla): alineacion
> header/filas** (se quito `min-width:max-content`, pisos px + recorte de celdas) que corregia el valor que se
> iba a la derecha del "+"; (4) **logo del sidebar** a 68px/max-80px. Verificado en runtime + BD. Detalle en
> **ESTADO 2026-10-26** mas abajo.
>
> **CRITICO - el deploy de `main` HEAD NO es solo mi tanda:** entre la version antes documentada (0.0.212) y
> este HEAD hay ~35 commits que este banner aun no resumia. Lo mas importante para el deploy: el **merge de
> Folders v2** (modulo 2.15 Documentos, `ffd47588`) YA ESTA EN MAIN y trae **3 MIGRACIONES**:
> `20261022105420_AddFoldersDocumentos`, `20261022170331_AddFolderChatIndexacion` y
> **`20261023210234_DropExpedientesV1` (DESTRUCTIVA: elimina las tablas v1 de Expedientes)**. Aplicar con
> `dotnet ef database update` (owner `propia`), en ese orden. El resto del rango (homogenizacion de
> modales/fichas "la ficha abre en edicion", `ModalHeaderActions`, limpieza de modales huerfanos de
> Mantenimiento, tipo "Modulo contributivo" en Unidades) es SOLO CODIGO. **Esas migraciones de Folders y su
> ensayo las debe confirmar el responsable de ese epico** (ver `ESTADO 2026-10-22 Folders` y su doc per-deploy);
> la sesion UI que bumpeo a 0.0.238 no las probo. La **API sigue en 0.0.212**; 0.0.238 es la version del Web
> (la del pie de la app).
>
> **VERSION A DESPLEGAR = 0.0.212** (`main` HEAD `4a042760`, merge de CARGA 02 = la plantilla de carga sale en
> el orden de columnas configurado de cada tabla). **SOLO CODIGO, SIN MIGRACION, SIN CONFIG.** Afecta solo la
> generacion de la plantilla Excel (6 hojas): manda el `orden` guardado en `unidad_campos_config` por entidad;
> UNIDAD PRIVADA/NOMBRE fija de primera y PRINCIPAL pegada a AGRUPACION; los campos propios se intercalan donde
> el usuario los puso. El importador no cambia (lee por encabezado). Encima de 0.0.211, que SI trae la migracion
> `EquipoCarga_CoeficientesCincoDecimales` (ver banner de abajo): si prod venia de <=0.0.209, esa migracion
> sigue pendiente de aplicar.
>
> **VERSION PREVIA = 0.0.211** (`main` HEAD `b8130b39`, merge de `equipo/carga-plantilla` = CARGA 01,
> carga masiva de unidades; incluye tambien los ajustes del modal de Tareas/subtarea, solo codigo). **1 MIGRACION**
> `EquipoCarga_CoeficientesCincoDecimales`: `coeficiente_propiedad` y `modulo_contributivo_1..5` de
> `unidades_privadas` pasan de `numeric(7,4)` a `numeric(8,5)` (ampliacion, sin perdida de datos; aplicada en
> `propia_dev` el 2026-10-20). Va con cambios de codigo en el importador (anexo sin PRINCIPAL o con principal
> inexistente se rechaza y no se crea; vinculos de anexos nacen con "incluye en facturacion"), 5 decimales en
> la tabla de unidades y en el rebalanceo. Al desplegar: `dotnet ef database update` (o el SQL equivalente:
> `ALTER TABLE unidades_privadas ALTER COLUMN coeficiente_propiedad TYPE numeric(8,5)` y lo mismo para
> `modulo_contributivo_1..5`). Sin config nueva. **Paquete NuGet nuevo** en `Propia.Infrastructure`: `ExcelDataReader 3.7.0` (MIT), para que la carga
> masiva acepte tambien `.xls` (Excel 97-2003): `ExcelEntrada` detecta la firma binaria y convierte el .xls a un
> XLWorkbook en memoria; los importadores no cambian. `dotnet restore` normal; sin dependencias nativas.
>
> **ULTIMA ACTUALIZACION 2026-10-14: VERSION A DESPLEGAR = 0.0.147** (`main` HEAD `0969b57f`, rama
> `equipo/alex-header-zonas-equipos` ya mergeada a `main`). Tanda grande **SOLO CODIGO (SIN MIGRACION, SIN
> CONFIG)**: homogenizacion de la vista-tabla (Filtros y Agrupar con TODOS los campos incl. dinamicos en todos
> los modulos; Agrupar = Ordenar/Columnas) + expander del alta = crear+abrir ficha en todos (Usuarios, Roles,
> y ficha nueva en Vehiculos/Mascotas) + arreglos de Usuarios (alta con rol obligatorio, sin lapiz por fila,
> multi-rol en el modal) y Roles (editor sin "Semilla"). Detalle en `DEPLOY_HANDOFF_2026-10-14_v0.0.147.md`.
> No agrega migracion sobre 0.0.145 (`AddUsuarioTenantArchivado` sigue siendo la ultima).
>
> _(Historico 2026-10-13: VERSION 0.0.146 (`0e64eaf4`): fix subida de imagenes Identidad + drag&drop, solo codigo.)_
>
> _(Historico: VERSION 0.0.145 (`3c1e864a`): 1 MIGRACION `AddUsuarioTenantArchivado` + vista "Archivadas" del
> selector. Si prod NO tiene 0.0.145, aplicar esa migracion. 0.0.146/0.0.147 no agregan migracion.)_
>
> _Lo que sigue abajo es el detalle historico de tandas previas (0.0.146, 0.0.145, ...)._
>
> **(banner previo 0.0.146) VERSION A DESPLEGAR = 0.0.146** (`main` HEAD `0e64eaf4`, rama
> `equipo/alex-header-zonas-equipos` ya mergeada a `main`). Esta tanda (0.0.146) es **SOLO CODIGO (SIN
> MIGRACION, SIN CONFIG)**: arregla la **subida de imagenes** (logo/fachada) de la Identidad de la copropiedad
> + tarjeta **drag & drop**. Causa raiz del 401: `IdentidadForm` recibia el parametro `Jwt` como literal
> (`Jwt="_jwt"` sin `@`) y mandaba `Bearer _jwt` -> `IDX14100 no dots` -> 401. Detalle en la seccion
> **ESTADO 2026-10-13 Subida de imagenes Identidad** y en el doc `DEPLOY_HANDOFF_2026-10-13_v0.0.146.md`.
> Recomendado (aparte): activar storage **R2** en prod para que las imagenes subidas no se pierdan en cada
> redeploy (`LocalBlobStorage` usa filesystem efimero). Ver "Config" del doc per-deploy.
>
> **Tanda anterior (0.0.145, `3c1e864a`): 1 MIGRACION** + UI/servicio: vista **"Archivadas"** en el selector
> "Mis copropiedades" (archivar/activar copropiedades POR USUARIO). **Si prod NO tiene aun 0.0.145, APLICAR la
> migracion** `AddUsuarioTenantArchivado` (columna `archivado` en `usuarios_tenant` + recrea `get_tenants_for_persona`
> y agrega `set_usuario_tenant_archivado`). La tanda 0.0.146 NO agrega migracion sobre 0.0.145.
> Detalle en **ESTADO 2026-10-13 Selector: vista Archivadas** y en `DEPLOY_HANDOFF_2026-10-13_v0.0.145.md`.
>
> **OJO - prod ya esta en 0.0.141** (la migracion `AddOrganizacionLimiteCopropiedades` ya se aplico). Las
> tandas 0.0.142-0.0.144 (expander del alta + hotfix del limite) son UI/servicio SIN migracion. La UNICA
> migracion pendiente de 0.0.141 a 0.0.145 es `AddUsuarioTenantArchivado` (esta tanda). Si se despliega sobre
> una prod ANTERIOR a 0.0.141, aplicar ademas `AddOrganizacionLimiteCopropiedades` (ver doc 0.0.141).
> Todo lo anterior a 0.0.132 sigue vigente. El bloque "> Generado..." de abajo es HISTORICO (describe 0.0.99).
>
> Generado 2026-09-10, actualizado **2026-09-28 (TANDA 2: carga masiva single-tenant + ficha unidad + AGRUPAR compartido + hubs)**.
> Version a desplegar: **0.0.99** (csproj bumpeado). HEAD `main` (`0a9e147`) incluye ademas de la tanda 0.0.98:
> carga masiva sin columna COPROPIEDAD (single-tenant), desplegable de UNIDAD PRIVADA en Residentes, la ficha
> de unidad reestilizada (editor `.cpe-*`), el componente compartido de agrupacion `TablaAgruparMenu`, y la
> tarjeta de carga masiva movida arriba de las pestanas en los hubs.
> Prod (ultimo dato conocido, deploy 2026-09-24): **0.0.95** (`025676b`). Este deploy sube TODO lo acumulado
> desde ahi (0.0.96 Usuarios + 0.0.98 + esta tanda 0.0.99). Lo nuevo de ESTA tanda esta en la seccion
> **ESTADO 2026-09-28 TANDA 2**; la anterior en **ESTADO 2026-09-28 (SPLIT TAREAS)**.
> Repo: https://github.com/alexandercuartas665/PROPIA  ·  rama `main` (HEAD al desplegar).
> Companion: `DEPLOY_CHECKLIST.md` (misma carpeta) con el detalle version por version.
> Este archivo es el resumen operativo para la sesion de deploy. **Vive en el repo** (`deploy/`) y se
> copia a la carpeta de trabajo; asi no se pierde.

---

## ESTADO 2026-10-26 Funcion en el "+" + indicadores Unidades + alineacion Equipos + logo  [v0.0.239, SOLO CODIGO]

**SIN MIGRACION, SIN CONFIG.** Commits en `main` (HEAD `1b63c211`): `594819a6` (Funcion), `098bc64f`
(indicadores), `d498d5e2` (bump 0.0.238), `80a4c601` (alineacion Equipos), `1b63c211` (logo + bump 0.0.239).

### 1) Campos Funcion/calculado ofrecidos en el "+" de los 8 modulos sin relaciones
- `CrearCampoModal.razor` gana el parametro `OfreceFuncion` (default false). El tipo **Funcion/calculado**
  aparece al CREAR si `(TiposAvanzados || OfreceFuncion) && !EsEdicion`. Usuario/Directorio (tipos de
  RELACION) siguen gateados SOLO por `TiposAvanzados`, asi que esto NO expone relaciones donde no las habia.
- Se puso `OfreceFuncion="true"` en el "+" de: Vehiculos, Mascotas, Zonas, Equipos, Residentes, Directorio,
  Contratos (`Servicios.razor`) y Polizas (`Seguros.razor`). Antes, en esos 8 la unica via para crear un campo
  Funcion era el gestor viejo `ConfigCamposEntidad`. Los 4 que ya la ofrecian (Unidades/PQRSD/Tareas/Usuarios)
  no cambian. **El computo de la Funcion ya estaba soportado en backend** para todos; no hay cambio de API/BD.
- Verificado runtime (copropiedad demo): el "+" ofrece "Funcion / calculado" y NO "Relacion" en Mascotas
  (vinculado) y Polizas (no-vinculado); piloto Vehiculos con create + computo end-to-end.

### 2) Indicadores en Unidades Privadas (`/distribucion`, `DistribucionPanel.razor`)
- Tres tarjetas encima de la tabla, mismo patron visual que los KPIs de Usuarios (clases `.dst-kpi*`, tokens de
  `propia-tokens.css` -> dark mode cubierto; fuente/tamano identicos validados por `getComputedStyle`):
  **Unidades privadas** (`_unidades.Count`), **Apartamentos** (tipo base Apartamento, `tipo=1` sin tipo custom)
  y **Suma de coeficientes** (`sum(CoeficientePropiedad)` de TODAS las unidades, sin filtrar, con sufijo `%`).
- Verificado contra BD (tenant demo): 605 / 264 / 103.626% coinciden 1:1 con count/filter/sum sobre
  `unidades_privadas`. Solo lectura; no toca endpoints ni esquema.

### 3) Equipos (tabla): alineacion header vs filas (`EquiposActivosPanel.razor`, solo CSS)
- Bug: con un campo presente (p.ej. el campo Funcion `ValorTotalAdq`), su valor se pintaba a la DERECHA del
  "+", bajo ningun titulo. Causa: `.ea-listgrid { min-width: max-content }` se evalua por elemento; el header
  (labels cortos) quedaba mas angosto que las filas (infladas por `<select>` con texto largo), y las pistas
  `fr` se resolvian distinto -> celdas del cuerpo corridas.
- Fix: se quita `min-width:max-content`; cada pista flexible lleva piso en px (`minmax` en `ColWidth` y en el
  fallback de `.ea-listgrid`) y las celdas recortan (`.ea-cell`/`.ea-th-dyn` con `min-width:0` + `overflow:hidden`
  + ellipsis). Header y filas quedan al mismo ancho; scroll horizontal cuando no caben. Verificado: ambos a
  1012px, celda VALORTOTALADQ del header coincide 1:1 con las filas. **Solo Equipos** (no se tocaron los demas
  `*-listgrid`).

### 4) Logo del sidebar (`NavMenu.razor`, solo CSS)
- `.pnav-logo`: de 46px/max-170px a **68px/max-80px** (`object-fit:contain`, `display:block`). Cabe en
  `.pnav-brand` (74px) sin recorte. Verificado render 68x68, maxWidth 80px. El override de sidebar mini
  (30px/60px) no cambia.

**Deploy:** redeploy de `Propia.Web` normal (`dotnet publish`), sin pasos de BD para ESTA tanda. Las migraciones
de Folders del rango 0.0.213-0.0.238 son aparte (ver banner arriba).

---

## ESTADO 2026-10-22 Documentos v2 "Folders" - Ola 0 (modelo + API)  [RAMA `equipo/expedientes`, NO en main]

Evolucion del modulo 2.15 Expedientes/TRD al concepto "Folders y documentos" (maqueta `expedientes-v2`).
Ola 0 = backend solamente; la UI vieja (`Documentos.razor` -> `/api/expedientes`) sigue funcionando sin cambios.

### 1 MIGRACION NUEVA - ADITIVA CON COPIA DE DATOS - APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
`20261022105420_AddFoldersDocumentos`: crea `folders` (arbol, `parent_id`), `folder_documentos`,
`folder_documento_versiones`, `folder_campo_definiciones` (metadatos tipados de folder o documento, check XOR),
`folder_documento_campo_valores` (EAV). Las 5 con RLS FORCE + policy + GRANT a `propia_app`.
**Copia los datos v1 conservando Ids**: serie -> folder raiz; subserie -> subfolder; expediente -> subfolder
(mismo Id, por eso `contrato_expedientes.expediente_id` y `polizas.expediente_id` siguen validos); tipologias ->
documentos (archivo, versiones; si habia archivo sin fila de version se sintetiza la v1); campos -> metadatos
Texto (los del expediente que duplicaban a los de la subserie no se copian: ya se heredan); `meta_json` -> valores.
Durante la copia se quita `FORCE` RLS a las 8 tablas v1 (el owner no es superuser en prod) y se restaura al final,
todo en la misma transaccion. **No borra las tablas v1** (se retiran en la Ola 4, cuando la UI v2 este en main).
Rollback = `Down` (dropea las 5 tablas nuevas; las v1 quedan intactas). Ensayada el 2026-10-22 sobre una copia
de `propia_dev` (`propia_folders_test`, borrada despues): 2 expedientes, 3 archivos, 5 versiones, 3 valores migrados.
Sin config nueva. Sin paquetes nuevos (`System.IO.Compression` para el ZIP).

### API nueva `api/folders` (`FoldersController` / `FoldersService`)
Arbol, tarjetas, detalle con ruta y campos heredados, CRUD de folders (mover sin ciclos; eliminar solo vacio),
documentos (casilla, cargar, versionar, archivar/restaurar, duplicar, descargar, preview, versiones), metadatos
(crear/editar/eliminar; valores con validacion por tipo y obligatorios que bloquean) y `GET {id}/zip` recursivo.
Limite 20 MB, extensiones PDF/imagen/Office/texto. RBAC: `Documentos` Crear/Editar/Eliminar; GET abiertos al tenant.
Tests: `FoldersFlowTests` (6) + `RlsCoverageTests` verdes.

### Ola 1 (misma rama, solo codigo, sin migracion): UI "Folders"
`Documentos.razor` pasa a la vista v2: tarjetas de folders raiz + modales "Configurar folders" (3 columnas, arbol de
profundidad arbitraria, documentos, metadatos con `CrearCampoModal`) y "Nuevo folder". La vista Expedientes/TRD
v1 desaparece de la UI (el API `/api/expedientes` sigue vivo hasta la Ola 4). Archivo central sin cambios.
Archivos nuevos: `Components/Shared/Folders/*.razor`, `wwwroot/css/modules/folders.css` (link en `App.razor`),
`propiaUI.modalFocus` en `propia-ui.js` (`?v=25`). Contratos y Seguros conectan ahora FOLDERS (`/api/folders/lista`;
`GobiernoYServicios` consulta `Folders`, mismos Ids que los expedientes migrados).

### Ola 2 (misma rama, solo codigo): explorador de folders
Clic en una tarjeta abre `ExploradorFoldersModal` (98vw x 95vh): estructura | documentos como miniaturas | visor |
captura de metadatos | chat ocultable, con separadores redimensionables (`propiaUI.explorerSplits`, anchos en
localStorage `propia.folders.colw`). Cargar / reemplazar (versiones) / duplicar / archivar-restaurar / ZIP desde la
UI contra `api/folders`. El chat responde con datos del folder (vista previa); la IA real entra en la Ola 3.
Archivos: `Components/Shared/Folders/{ExploradorFoldersModal,CargarDocumentoModal,FolderCampoInput}.razor`,
`FolderUi.cs`; `folders.css?v=2`; `propia-ui.js?v=26`.

### Ola 3 (misma rama): chat con IA real + 1 MIGRACION NUEVA - ADITIVA
`20261022170331_AddFolderChatIndexacion`: tablas `folder_chat_mensajes` (conversacion por copropiedad + folder raiz +
usuario) y `folder_documento_textos` (texto extraido del archivo actual, una fila por documento) con RLS FORCE +
policy + GRANT a `propia_app`. Sin datos que migrar. Rollback = `Down`.
`FolderChatService`: proveedor = el habilitado en Super Admin (`ai_provider_configs`, prioridad Claude > Gemini >
ChatGPT > DeepSeek; modelo de la config o el del catalogo), cuota del plan via `IAiUsageService` (se registra con
source `folders-chat`). Contexto = estructura del folder raiz + por documento nombre/archivo/metadatos (con su
descripcion) + texto extraido (txt/csv/md directo; docx/xlsx en local; PDF e imagenes via el extractor de IA de
Super Admin, `IAiDocumentExtractor`, modulo `folders`). Limites: 4.000 caracteres por documento, 48.000 de contexto,
12 indexaciones por turno, 16 turnos de historial. API: `GET/POST/DELETE api/folders/{raiz}/chat`,
`POST api/folders/documentos/{id}/indexar?forzar=`. Sin IA configurada el chat responde un aviso y no rompe.
**Config necesaria en prod**: un proveedor habilitado con API key en Super Admin > Servidores de IA (ya existe para
los agentes) y, para leer PDF/imagenes, el motor de extraccion de IA (el mismo que usa Seguros/OCR).

### Ola 4 (misma rama): cierre + 1 MIGRACION NUEVA - DESTRUCTIVA
`20261023210234_DropExpedientesV1`: elimina las 8 tablas v1 (`series_documentales`, `subseries_documentales`,
`subserie_tipologias`, `subserie_campos`, `expedientes`, `expediente_tipologias`, `expediente_tipologia_versiones`,
`expediente_campos`). Sus datos ya estan copiados en las tablas `folder*` por `AddFoldersDocumentos` (mismos Ids).
Orden en prod: backup -> `AddFoldersDocumentos` -> validar en la UI que los expedientes aparecen como folders ->
`AddFolderChatIndexacion` -> `DropExpedientesV1`. El codigo v1 (controller `api/expedientes`, servicio, entidades)
ya no existe en esta rama. Rollback real = backup previo (el `Down` recrea el esquema vacio).
**Resumen de las 3 migraciones de esta rama (en orden):** `20261022105420_AddFoldersDocumentos` (aditiva + copia),
`20261022170331_AddFolderChatIndexacion` (aditiva), `20261023210234_DropExpedientesV1` (destructiva).
**Nota de entorno (dev):** la API key del proveedor Gemini de agentes en `propia_dev` esta cifrada con una llave de
Data Protection que ya no existe en `data_protection_keys` (`a0384552-...`); vuelve a guardarla en Super Admin >
Servidores de IA. Mientras tanto el chat de Folders usa el motor de documentos (OCR Gemini), cuya clave si descifra.
**Menu lateral:** el catalogo base dice "Documentos" (`MenuCatalog.cs`); si una copropiedad ve "Expedientes" es su
menu personalizado (editable desde la app), no codigo.

## ESTADO 2026-10-13 Subida de imagenes Identidad (logo/fachada) + drag & drop  [VERSION ACTUAL 0.0.146]

Version **0.0.146**. Commit `0e64eaf4`. Rama `equipo/alex-header-zonas-equipos` (ya en `main`). **SIN migracion, SIN config obligatoria.**

### Que cambia
- **Fix del 401 al subir logo/fachada.** Causa raiz (Blazor): un parametro de componente tipo `string` pasado
  como `Attr="_jwt"` **sin `@`** se interpreta como el literal `"_jwt"`, no como el campo. `IdentidadForm`
  enviaba `Bearer _jwt` al API -> `IDX14100: JWT is not well formed, there are no dots` -> 401. Fix:
  `MiCopropiedadPanel.razor` `Jwt="@_jwt"` y `EditarIdentidadModal.razor` `Jwt="@Jwt"`.
- **Subida robusta + drag & drop**: `IdentidadForm.razor` bufferiza el `InputFile` a bytes (`ByteArrayContent`)
  antes del POST, y las tarjetas de Logo/Fachada aceptan arrastrar/soltar o clic, con preview y boton quitar.
- CSS `.pmm-drop*` en `propia-tokens.css`; bump `?v` del link en `App.razor`.

### Migracion / Config
- **Ninguna migracion.** La ultima sigue siendo `AddUsuarioTenantArchivado` (tanda 0.0.145).
- **Sin cambios de env obligatorios.** Recomendado (opcional, para persistir imagenes en prod): `Storage__Provider=R2`
  + `Storage__R2__{AccountId,AccessKeyId,SecretAccessKey,BucketName,PublicUrl}`. Sin R2 las subidas funcionan pero
  el filesystem de Railway es efimero y la imagen se pierde en el siguiente redeploy.

### Verificacion post-deploy
- `Configuracion Copropiedad` > Identidad > **Editar datos** > tarjeta **Logo**/**Fachada**: arrastrar/soltar o
  clic -> sube y muestra preview (sin "No se pudo subir la imagen"). **Guardar** -> recargar -> el logo persiste
  y la tarjeta del selector "Mis copropiedades" lo muestra.

### Verificado en dev (copropiedad demo)
POST `/api/uploads/imagen/logo` **200** (antes 401); blob escrito en `wwwroot/uploads/tenants/<tid>/logo.png`;
preview renderizada; al Guardar, `tenants.logo_url` persiste la URL subida. Datos de prueba revertidos.

### Rollback
Redeploy del artefacto 0.0.145. **No toca BD** (sin migracion en esta tanda).

---

## ESTADO 2026-10-13 Selector "Mis copropiedades": vista Archivadas (archivar/activar por usuario)

Version **0.0.145**. Commit `3c1e864a`. Rama `equipo/alex-header-zonas-equipos` (ya en `main`).

### 1 MIGRACION NUEVA - APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
- **`20261013214928_AddUsuarioTenantArchivado`**:
  - Agrega columna `archivado boolean not null default false` a `usuarios_tenant` (TenantEntity; la RLS existente
    ya la cubre, no hay bloque RLS nuevo).
  - **Recrea la funcion SQL `get_tenants_for_persona(uuid)`** para devolver ademas `archivado` y `ultimo_acceso`
    (cambia la firma -> DROP + CREATE; SECURITY DEFINER, igual que antes).
  - **Crea la funcion `set_usuario_tenant_archivado(persona, tenant, archivado)`** (SECURITY DEFINER, row_security
    off) que archiva/activa el vinculo de UNA persona con UN tenant saltando la RLS de `usuarios_tenant`.
  Reversible (Down restaura la firma vieja de la funcion y quita la columna).

### Que habilita
En el selector "Mis copropiedades" (`CopropiedadSwitcher`, el modal que abre al tocar el nombre de la copropiedad
arriba):
- 3ra vista **"Archivadas"** (siempre en tabla) con contador en el toggle.
- **Icono de archivar** en las tarjetas (galeria) y **boton Archivar** en la vista Tabla; en Archivadas,
  **boton Activar** (desarchivar). Las archivadas NO salen en Galeria ni Tabla.
- Vista **Tabla**: quitada la columna **Rol**; ahora `Copropiedad | Codigo | Ultimo ingreso | accion`.
- **Archivar es POR USUARIO** (preferencia personal del selector; NO cambia el estado global de la copropiedad
  ni afecta a otros usuarios). "Ultimo ingreso" = `usuarios_tenant.ultimo_acceso` del propio usuario.

### Cambios de codigo (sin seeds ni config)
- `UsuarioTenant.cs` (+`Archivado`). Migracion arriba.
- `TenantInfo` (Application) / `TenantInfoDto` (Shared) += `Archivado`, `UltimoAcceso`; `AuthService.cs` lee las
  columnas nuevas de la funcion (GoogleSignInService solo lee 2 columnas -> no cambia).
- `MisCopropiedadesController.cs` (`PUT ~/api/mis-copropiedades/{tenantId}/archivar` y `/desarchivar`) +
  `IMisCopropiedadesService`/`MisCopropiedadesService.cs` (`ArchivarAsync`, via la funcion SECURITY DEFINER).
- `CopropiedadSwitcher.razor` (3 vistas + iconos + columnas + CSS).

### Verificacion (dev, demo admin con varias copropiedades, Web 5105)
Archivar [YUNQUE] desde la tabla -> sale de Tabla y Galeria, "Archivadas" pasa a 1; en Archivadas -> Activar ->
vuelve a la lista; galeria con icono de archivar en cada tarjeta; Tabla sin Rol y con Ultimo ingreso. Es por-usuario
(la funcion solo toca el vinculo de la persona autenticada). Sin datos de prueba (0 `archivado=true` al cerrar).

### Rollback
Redeploy del artefacto previo. La columna es aditiva e inerte para el codigo viejo; opcionalmente `database update`
a la migracion anterior (restaura la firma vieja de `get_tenants_for_persona`). OJO: el codigo viejo espera la
funcion con 4 columnas, asi que si se hace rollback del CODIGO hay que revertir TAMBIEN la migracion (o la funcion
devolveria 6 columnas y AuthService leeria por indice 0-3 sin romper, pero mejor revertir ambos juntos).

---

## ESTADO 2026-10-13 Expander del alta (crear+abrir ficha) + hotfix del limite de copropiedades

Versiones **0.0.142 -> 0.0.144**. Commits `554195f5`, `4d99d7c1`, `12115655`. **UI + servicio, SIN migraciones.**
Deploy = redeploy del artefacto de `main`. Rollback = redeploy del artefacto previo.

### 1) Expander del alta: crear + abrir ficha (0.0.142/143)
El icono de expandir de la fila de alta (vista Tabla) ahora crea el registro con lo escrito y abre su
ficha/modal para completar, igual que Unidades. Modulos igualados: **Zonas Comunes, Equipos y Activos**
(`554195f5`), **Residentes, Seguros, Contratos** (`4d99d7c1`). Detalle: `<span>` muteado -> `<button>` que
llama al handler de crear-y-abrir (en Zonas/Equipos `CrearYAbrirFichaAsync` ahora tambien persiste los campos
dinamicos del alta y cierra la fila; en Residentes reusa el `abrir` que ya tenia `AgregarAsync`; en Seguros y
Contratos se agrego `bool abrir` que abre el modal tras crear). Pendientes (NO en esta tanda): Usuarios/Roles
(decision de producto) y Vehiculos/Mascotas (no tienen ficha de registro aun).

### 2) HOTFIX: el error del limite de copropiedades nombra la organizacion (0.0.144)
Reporte de prod: "amplie el limite en Super Admin pero el tenant sigue pegado en 1". El limite de copropiedades
es **por ORGANIZACION** y el mensaje no decia de cual, asi que no se sabia si se amplio la correcta (la
copropiedad nueva cuelga de la organizacion de la copropiedad que el usuario ADMINISTRA; si sus copropiedades
estan repartidas en varias orgs, puede ampliar una distinta a la que recibe la nueva). **No es un bug de
logica** (el override se lee y aplica; verificado). Cambios (`MisCopropiedadesService.CrearAsync`):
- El error ahora nombra la org: *"El limite de copropiedades de la organizacion 'X' es N y ya tiene M. Amplia
  el limite de ESA organizacion en la consola (Super Admin) o contacta a soporte."*
- Log (Information) con tenantActivo + orgDestino (id + nombre) + override + limite del plan + limite efectivo +
  conteo, para rastrear que organizacion evalua el enforcement.
Sin cambio de la regla (`override de la org ?? plan ?? 1`). **Sin migracion.**

### Verificacion (dev, Web 5105)
Expander: Seguros happy-path completo (crea poliza + abre modal, luego borrada); Zonas/Equipos crean + abren
ficha; Residentes/Contratos: el expander dispara el handler (validacion de minimos visible). Hotfix: con
override=1 en una org con 7 copropiedades, el create responde "...organizacion 'Administraciones del Valle SAS'
es 1 y ya tiene 7...". Sin datos de prueba.

---

## ESTADO 2026-10-13 Super Admin: limite de copropiedades por organizacion + ver plan

Version **0.0.141**. Commit `978950c2`. Rama `equipo/alex-header-zonas-equipos` (ya en `main`).

### 1 MIGRACION NUEVA - ADITIVA - APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
- **`20261013194852_AddOrganizacionLimiteCopropiedades`**: agrega 1 columna NULLABLE a `organizaciones`:
  `limite_copropiedades integer null`. **Sin backfill.** **Sin tabla nueva.** `organizaciones` es GLOBAL (sin
  RLS), asi que no hay bloque RLS. Reversible (DropColumn). Inerte para el codigo viejo (null = comportamiento
  actual).

### Que habilita
En `/admin/organizaciones` (consola A&D) el operador ahora puede:
- **Editar el limite de copropiedades de UNA organizacion** (override): un numero propio que tiene prioridad
  sobre el limite del plan; dejarlo vacio = usar el limite del plan (comportamiento de hoy). 0 = no puede crear mas.
- **Ver el plan** de cada organizacion (nombre del plan de su suscripcion activa) y el limite efectivo junto al
  conteo (`count / limite`, badge "propio" si hay override).

Enforcement (al crear copropiedad por el flujo tenant-admin, `MisCopropiedadesService`):
`limite = override de la org ?? limite del plan ?? (sin suscripcion -> 1)`. El override es el unico cambio de
prioridad; el resto de la logica no cambia.

### Cambios de codigo (todo backend + UI, sin seeds ni config)
- `Organizacion.cs` (+`LimiteCopropiedades int?`). Migracion arriba.
- `SuperAdmin/Dtos.cs`: `OrganizacionDto` += `LimiteOverride`, `PlanNombre`, `LimitePlan`, `LimiteEfectivo`
  (params opcionales -> compatible con los clientes/tests que lo deserializan); nuevo `CambiarLimiteOrganizacionRequest`.
- `ISuperAdminService`/`SuperAdminService.cs`: `ListOrganizacionesAsync` trae plan + limites; nuevo
  `CambiarLimiteCopropiedadesAsync` (con log de auditoria `CHANGE_LIMITE_ORGANIZACION`).
- `AdminController.cs`: `PUT ~/api/admin/organizaciones/{orgId}/limite` (policy SuperAdmin).
- `MisCopropiedadesService.cs`: enforcement con override.
- `Organizaciones.razor`: columna Plan + celda limite editable + modal.

### Verificacion (hecha en dev, founder super-admin, Web 5105)
GET organizaciones trae plan + limites; PUT override=10 persiste (BD) y efectivo=10 (gana sobre el plan),
revertir a null vuelve al plan; **enforcement end-to-end**: override=1 en una org con 7 copropiedades ->
el create por el flujo tenant-admin rechaza 400 "El limite permitido es 1 ... ya tienes 7"; UI muestra la
columna Plan y, tras editar, la fila pasa a "0 / 5 propio". Datos de prueba borrados (0 overrides en BD).

### Rollback
Redeploy del artefacto previo. La migracion es aditiva e inerte para el codigo viejo; opcionalmente
`database update` a la migracion anterior para quitar la columna (no necesario).

---

## ESTADO 2026-10-13 Homogeneidad alta inline + fila recien creada VIOLETA + limpieza CSS

Versiones **0.0.133 -> 0.0.140**. Rama `equipo/alex-header-zonas-equipos` (ya en `main`, HEAD `8c9b6fff`).
**SIN migraciones. SIN cambios de backend/servicio. SIN config/seeds nuevos. 100% UI (.razor + .css).**
Deploy: redeploy del artefacto de `main`. Rollback: redeploy del artefacto previo (no hay esquema que revertir).

Que incluye (todas las vistas-tabla quedan homogeneas en el alta inline y en el resaltado de recien creado):

1. **Roles - bandeja homogenizada (0.0.133, commit `e192630d`).** El modal/bandeja de Roles y Permisos usa
   ahora los controles canonicos: `FiltroDinamico` + Ordenar + Agrupar + menu de columna (incl. ver/crear
   categorias desde la columna Categoria). La matriz de permisos pasa de "." a checkbox deshabilitado
   (simetrica). `roles.css ?v=15`.
2. **Alta inline al canon VIOLETA (0.0.134-0.0.138).** El estilo de la fila de alta se unifico en TODOS los
   modulos: input "fantasma" (`border:1px solid transparent` + fondo transparente, `padding:10px 12px`,
   `font:13px`, radius 8) con borde+glow violeta al foco (`1.5px var(--propia-brand)` + `0 0 0 3px
   rgba(109,79,227,.14)`); fila de alta abierta con fondo `brand-soft-2`; hint "Tab/Esc" presente.
   - Corregidos: Vehiculos, Mascotas, Residentes, Contratos, Mantenimiento, Tareas, Seguros, Roles
     (commit `fcfcfd66`), Zonas y Equipos -padding/font que faltaban- (`f368c88a`).
   - Unidades: el foco pasa del anillo `::after` inset (recuadro flotante) a **borde sobre el input** como
     el resto (`b45174de`), y la celda de alta gana aire vertical (`padding:7px 4px`) para que el glow no se
     recorte (`a06cd16b`).
3. **Fila recien creada VIOLETA en los 11 modulos vista-tabla (0.0.139, commit `790cd41a`).** El resaltado
   de "recien creado" pasa de VERDE (`ok-soft`/`#34C759`) a VIOLETA (`var(--propia-brand-soft-2)` +
   `inset 3px var(--propia-brand)`). Modulos: Unidades, Vehiculos, Mascotas, Residentes (fila+tarjeta),
   Seguros, Equipos, Zonas, Directorio, Mantenimiento, PQRSD, Contratos. El verde queda SOLO para
   toasts/mensajes de exito (po-flash.ok, ctr-toast), que NO se tocaron.
4. **Limpieza CSS muerto en Unidades (0.0.140, commit `8c9b6fff`).** Se quitaron ~85 selectores `.dst-*`
   muertos (144 lineas) del `<style>` inline de `DistribucionPanel.razor`, residuo de la migracion al canon
   `.tbl`. Verificado sin uso en todo el repo; sin efecto funcional ni visual.

**CSS cache-bust (en `App.razor`, viajan con el artefacto):** `tabla-base.css ?v=10`, `servicios.css ?v=19`,
`mantenimiento.css ?v=5`, `directorio.css ?v=12`, `pqrs.css ?v=23`, `roles.css ?v=15`, `tareas.css ?v=28`.
El resto del alta es inline en el `.razor` (sin `?v`). Al servir detras de CDN/proxy, purgar cache de esos CSS
o confiar en el `?v` (recomendado: el `?v` ya fuerza la recarga).

**Verificacion (hecha en dev, demo, Web 5105):** build sin errores; alta inline validada modulo por modulo
(input transparente + glow violeta + hint); fila recien creada validada en los 11 modulos (escaneo de
stylesheets -> todas en `brand-soft-2`+`brand`, 0 reglas verdes residuales; render real en Zonas
`rgb(245,241,254)`+`rgb(109,79,227)`); Unidades tras la limpieza CSS renderiza igual (tabla+282 registros,
menu Columnas, vista Tarjetas, alta+hint, footer). Llaves/comentarios del `<style>` balanceados.

**Pendiente conocido, NO en esta tanda (diagnostico, no deploy):** en `DistribucionPanel.razor` queda un token
CSS roto cosmetico (`.cg-row-warn td { background: var(--propia-bg-card)af2; }`) y codigo C# muerto (ruta de
import CSV huerfana + banner `_impResult` inalcanzable). No afectan el deploy; se corrigen aparte.

---

## ESTADO 2026-10-13 Columnas mover+ancho (10 modulos) + retiro PQRSD legacy

Versiones 0.0.126-0.0.132. **Sin migraciones.** Todo UI salvo UN cambio de backend (constante):
- `MiCopropiedadService.Unidades.cs` -> `EntidadesCampoConfig` += `comunicacion, listanegra, asamblea,
  lineawhatsapp, cartera, intervencion, porteria_visitantes, porteria_movimientos, porteria_vehiculos,
  porteria_correspondencia` (whitelist del endpoint generico `unidades-config`; la tabla ya es generica, sin
  migracion). (`programacion` ya estaba.) Sin esto, esos modulos dan 400 al guardar orden/ancho de columnas.
- UI: reorder-drag + resize de columnas en Seguros, Tareas (vista Tabla), Comunicaciones, Lista negra,
  Asambleas, Lineas WhatsApp, Cartera, Porteria (4 tablas) y Mantenimiento (Programacion + Intervenciones).
  Persisten en unidades-config por entidad (Seguros=poliza, Tareas=config del tablero, y las entidades
  nuevas de arriba). Porteria y Mantenimiento enrutan sus varias tablas por prefijo del data-clave. Tareas:
  fix de `GuardarColCfgT` que borraba el ancho al reordenar/ocultar.
- **Retirada** la lista PQRSD legacy (`Pqrs.razor`, rutas `/pqrs-list` y `/pqrsd-list`): estaba huerfana, la
  reemplaza `PqrsKanban.razor` (`/pqrs`,`/pqrsd`). Rollback: redeploy del artefacto previo.
- **Programa COMPLETO:** toda vista-tabla de datos del tenant tiene mover-columna + ancho. (La tabla de
  Planes/plantillas de Mantenimiento y la normalizacion grande al `.tbl` son otro plan, fuera de esto.)

---

## ESTADO 2026-10-12 E5.1 Mascotas·tipo: agregar tipos por copropiedad

Version 0.0.125. Rama `equipo/alex-header-zonas-equipos`.

### 1 MIGRACION NUEVA — ADITIVA — APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
- `20261012230340_AddMascotaTipoCustom`: agrega 1 columna NULLABLE a `unidad_mascotas`:
  `tipo_custom text null`. **Sin backfill** (las filas existentes siguen usando el enum `tipo`).
  **Sin tabla nueva** (la RLS existente de `unidad_mascotas` ya cubre la columna). Reversible (DropColumn).

Qué habilita: la copropiedad puede AGREGAR tipos de mascota propios (igual que `tipos_unidad_custom`).
El select de Tipo muestra las semillas A&D (`mascota.tipo`) + las propias (guardadas en `unidad_campos_config`
entidad=`mascotas`, clave=`tipo`, que escribe el modal canónico AutoServido). Una fila con tipo propio guarda
`tipo = Otro (4)` + `tipo_custom = <etiqueta>`; al volver a una semilla, `tipo_custom` se limpia. El enum sigue
intacto como semilla/respaldo, así que Portería/reservas/reportes que leen el enum NO cambian. La plantilla
Excel ofrece las propias en el desplegable (export) y el import resuelve una etiqueta no-semilla como tipo
propio (en vez de colapsar a Perro). Sin catálogo nuevo (reusa `mascota.tipo`). Rollback: redeploy del
artefacto previo + `database update` a la migración anterior si se desea quitar la columna (no es necesario,
es aditiva e inerte para el código viejo). Es la primera ola del enum-agregar (E5.1); E5.2–E5.4 pendientes.

---

## ESTADO 2026-10-12 E1b/Usuarios/Tareas/Mantenimiento: editores de lista + Mantenimiento al catalogo

Version 0.0.124. **Sin migraciones nuevas** (todo UI + seeding de catalogo). El `CatalogoListasSeeder`
(arranque) siembra 5 listas nuevas de Mantenimiento: `mantenimiento.periodicidad` (9), `mantenimiento.prioridad`
(4), `mantenimiento.intervtipo` (2), `mantenimiento.intervestado` (5), `mantenimiento.intervprioridad` (4).
Son ENUMS PUROS: A&D renombra los labels en /admin/catalogos y se reflejan en Mantenimiento; el VALOR sigue
siendo el enum, asi que el scheduler (periodicidad) y el workflow (estado) NO cambian.

UI (sin migracion ni catalogo nuevo): "Editar campo" muestra la lista en Vehiculos/Mascotas/Equipos/Zonas/
Directorio(sexo); Usuarios(cargo) agrega opciones por copropiedad (texto, sin migracion); Tareas
(etapa/prioridad/etiquetas) usa el modal canonico por-tablero (lista del tablero + agregar + gestor de
color/orden). Rollback: redeploy del artefacto previo; el seeder es idempotente y no destructivo.

---

## ESTADO 2026-10-12 PQRSD: tipo (plazo) + estado (columnas Kanban) al catalogo A&D — global + override (LEER PRIMERO)

Rama `equipo/alex-header-zonas-equipos`. E2 COMPLETO: las listas PQRSD **tipo** (plazo legal Ley 1755) y
**estado** (columnas del tablero) pasan al catalogo global A&D. Diseno SEGURO: **el motor de plazos/workflow
NO se toca** (sigue leyendo el enum + las tablas por copropiedad); A&D manda el valor base global (plazo del
tipo; nombre/color del estado) y se PROPAGA a cada copropiedad por el seeder, salvo override.

### 2 MIGRACIONES NUEVAS — ADITIVAS — APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
- `20261012182837_PqrsdTipoOverridePlazo`: `pqrsd_tipos` += `override_plazo` (bool, default false) +
  **backfill** que marca override=true los tipos base cuyo `dias_habiles` difiere del plazo de fabrica
  (PqrsdCatalogo.PlazosBase) de su `legal`. No destructiva.
- `20261012195911_PqrsdEstadoOverrideVisual`: `pqrsd_estados` += `override_visual` (bool, default false) +
  **backfill** que marca override=true las columnas base cuyo nombre/color difiere del de fabrica. No destructiva.

### CONFIG/ARRANQUE — seeder de catalogo (idempotente)
- `CatalogoListasSeeder` siembra 2 listas globales nuevas: `pqrsd.tipo` (clave `e:<TipoPqrsd>`, Meta
  `{plazoDias,diasInconformidad,nivelUrgencia,legal}`) y `pqrsd.estado` (clave `e:<EstadoPqrsd>`, color +
  Meta `{semanticaLegal,terminal,orden}`), paridad con PlazosBase / EstadosBase.
- `PqrsdService.AsegurarCatalogoBaseAsync` / `AsegurarTableroBaseAsync` PROPAGAN (perezoso) el plazo del tipo
  y el nombre/color de la columna base desde el catalogo a las copropiedades sin override. Inicio identico.

### Que cambia para el usuario
- A&D ya puede editar en `/admin/catalogos`: el **plazo** de los tipos (columna "Plazo (dias)" en `pqrsd.tipo`)
  y el **nombre/color** de las columnas base (`pqrsd.estado`). Al guardar, aplica a las copropiedades que no
  lo hayan personalizado. La **semantica legal/terminal** de las columnas es backbone (no editable).
- En `/pqrsd`, el "Editar campo" de las columnas **Tipo** y **Etapa** ya muestra la lista + agregar.
- Verificado en dev: propagacion A&D->copropiedad OK (plazo y color); override respetado; "Editar campo"
  muestra y agrega; integracion PQRSD+Calendario 28/28 (motor legal sin regresion).

---

## ESTADO 2026-10-12 CONTRATOS: edicion completa + listas Forma de pago / Tipo de servicio (LEER PRIMERO)

Rama `equipo/alex-header-zonas-equipos`. En /contratos: todos los campos editables (celda + fila de
alta), y **Forma de pago** y **Tipo de servicio** pasan a ser LISTAS del catalogo global A&D.

### 1 MIGRACION NUEVA — ADITIVA — APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
- `20261012165334_ContratosFormaPagoYTipoServicio`: agrega 2 columnas nullable a `contratos_servicio`
  (`forma_pago` text, `tipo_servicio_texto` text) + **backfill** de `tipo_servicio_texto` desde el enum
  `tipo` (etiquetas: 1=Aseo ... 13=Otros). Sin RLS nueva (la tabla ya tiene RLS). No destructiva: el
  codigo viejo ignora las columnas. `forma_pago` queda NULL (concepto nuevo = metodo de pago); el N de
  cuotas sigue en `forma_pago_cuotas`.
- Aplicada en **dev** (OK de Alex 2026-10-12).

### CONFIG/ARRANQUE — seeder de catalogo (idempotente, ya existente)
El `CatalogoListasSeeder` (corre al arrancar) ahora siembra 2 listas globales nuevas: `contrato.formapago`
(Efectivo/Transferencia/PSE/Cheque/Tarjeta/Debito automatico/Otro) y `contrato.tiposervicio` (paridad con
el enum). Idempotente: solo inserta lo que falta; A&D las edita en `/admin/catalogos`.

### Que cambia para el usuario
- "Forma de pago" ya no es "N de cuotas": es un metodo de pago (lista editable). El N de cuotas queda como
  columna aparte "N de cuotas" (no visible por defecto).
- "Tipo de servicio" es editable desde A&D (antes enum fijo).
- Valor, Pago mensual, Forma de pago, Tipo de servicio, N de cuotas: editables en la celda y en el alta
  (antes salian "-"). La fila de alta captura TODOS los campos visibles (sistema + propios + Etapa).
- "Vencimiento" sigue automatico (derivado por fecha), por decision.

---

## ESTADO 2026-10-09 DEPLOY 0.0.113 (LEER PRIMERO)

Rama `equipo/alex-header-zonas-equipos` -> mergear a `main` (ya en 0.0.112, HEAD `ff8e7502`).
Version **0.0.113** (desde 0.0.112). **25 commits.** Detalle completo en
**`deploy/DEPLOY_HANDOFF_2026-10-09_v0.0.113.md`** (leer ese). Resumen:

- **Directorio: etiquetas como LISTA DE CATALOGO** (1 MIGRACION `20261008030714_DirectorioEtiquetasListaCatalogo`):
  las etiquetas pasan de FK al catalogo rico `etiquetas_catalogo` a un VALOR de texto respaldado por la lista
  global `directorio.etiqueta` + custom por copropiedad. La migracion AGREGA `valor`, hace BACKFILL desde el
  nombre y luego DROPEA FK/columna `etiqueta_id` (parcialmente destructiva; `etiquetas_catalogo` se conserva).
  `directorio_etiquetas` ya tiene RLS FORCE (sin cambio de RLS). `CatalogoListasSeeder` siembra la lista nueva.
- **Homogenizacion vista-tabla (migration-free):** cierre completo con Unidades como referencia -- guardado
  invisible + quitar cesto, CTA `.row-add--sm` + FAB, columna de seleccion/accion masiva, 1a columna rigurosa
  (checkbox 38px pegado al borde, expander 26x26 icono pelado, padding sel/exp `0 4px`), header 47px, campos
  custom inline en Unidades, codigo de unidad en violeta. Replicado a todos los modulos vista-tabla.
- **Tareas (migration-free):** la vista Tabla ya NO lleva fila de alta predispuesta -> "Agregar tarea" ABRE la
  fila (estilo Tablero); y se quitaron los mini indicadores (KPIs) de Tareas y Tableros.

### 1 MIGRACION NUEVA — parcialmente destructiva — APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
- `20261008030714_DirectorioEtiquetasListaCatalogo` — AGREGA `directorio_etiquetas.valor`, BACKFILL desde
  `etiquetas_catalogo.nombre`, luego DROP FK + indices + columna `etiqueta_id`; nuevo indice unico
  `(vinculo_id, valor)`. **Aplicada y verificada en dev.**
- **ORDEN:** desplegar el codigo 0.0.113 PRIMERO y aplicar la migracion INMEDIATAMENTE despues. Es un rename de
  columna (viejo lee `etiqueta_id`, nuevo lee `valor`): hay una ventana breve de desajuste cualquiera sea el
  orden, pero afecta SOLO a las etiquetas del Directorio; el resto de la app no depende de esta migracion.

### Cache-busting (ya en App.razor): servir
`tabla-base.css?v=7`, `tareas.css?v=20`, `pqrs.css?v=21`, `servicios.css?v=15`, `directorio.css?v=11`,
`usuarios.css?v=21`, `roles.css?v=14`, `porteria.css?v=3`, `propia-ui.js?v=23`.

### Pendiente (NO en este deploy)
Replicar el "boton abre la linea" (alta estilo Tablero) al resto de modulos vista-tabla, para no desalinear el
canon (Tareas es la referencia). Decidir en proxima tanda.

---

## ESTADO 2026-10-07 DEPLOY 0.0.112 (LEER PRIMERO)

Rama `equipo/alex-header-zonas-equipos` -> mergear a `main`. Version **0.0.112** (desde 0.0.111).
Detalle completo en **`deploy/DEPLOY_HANDOFF_2026-10-07_v0.0.112.md`** (leer ese). Resumen:

- **B2b - rol activo por sesion** (SIN migracion): el JWT lleva `rol_id`; el RBAC autoriza con el rol activo;
  `POST /connect/switch-rol`; gate "elige tu rol" para multi-rol. Aditivo (tokens viejos/mono-rol = sin cambio).
- **Unidades: eliminado el concepto Torre** (1 MIGRACION DESTRUCTIVA): la unidad se identifica solo por su
  codigo (`numero`); se quitaron entidad/tabla/columna/FK `Torre`, CRUD `/torres`, tools MCP de torres, y
  `TorreNombre`/`TorreId` de los DTOs. **+ validacion de codigo duplicado** (sin mayus/tildes, con mensaje).
- **Cosmetico**: codigo de unidad en violeta de marca en todos los modulos (CSS/markup, sin migracion).
  Cache-bust en `App.razor`: `pqrs.css?v=17`, `porteria.css?v=2`.

### 1 MIGRACION NUEVA — DESTRUCTIVA — APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
- `20261007214045_RemoveTorreDeUnidades` — **hornea** el codigo en `numero` (`<torreShort>-<numero>`,
  desambigua duplicados por tenant) y luego **DROP** FK + tabla `torres` + columna `torre_id`. Irreversible
  (el Down recrea la estructura vacia pero los codigos ya horneados no se des-hornean).
- **ORDEN CRITICO:** desplegar el codigo 0.0.112 PRIMERO (no consulta `torres`), y recien DESPUES aplicar la
  migracion. Si se aplica antes de que el codigo nuevo este vivo, el codigo viejo (0.0.111) da 500 (consulta
  `torres`/`torre_id`). `database update` aplica tambien `20261007135437` si prod venia por detras de 0.0.111.

---

## ESTADO 2026-10-06 DEPLOY 0.0.103 (LEER PRIMERO)

Rama `equipo/alex-header-zonas-equipos` -> **mergeada a `main`** (HEAD `0d110c5`). Version **0.0.103**.
Este deploy acumula: **catalogo global de listas (Olas 1-4A)**, **alta inline de Unidades completa**, y la
**vista-tabla reordenar/redimensionar columnas** (Contratos + PQRSD). Detalle del catalogo:
`deploy/PLAN_CATALOGOS_SUPER_ADMIN.md`.

### 2 MIGRACIONES NUEVAS — APLICAR EN PROD (owner `propia`, `dotnet ef database update`)
1. `20261006120327_ContratoTipoCategoriaAString` — `contrato_servicios.tipo_contrato` y `.categoria` de
   `integer` (enum) a `text`, mapeando los valores existentes (int -> etiqueta) con un `CASE`. Habilita que
   "Tipo de contrato"/"Categoria" sean listas editables por copropiedad. Rollback real = redeploy anterior
   (su `Down` vuelve a int; texto nuevo sin mapeo quedaria NULL).
2. `20261006164654_AddCatalogoOpcion` — tabla GLOBAL `catalogo_opciones` (sin tenant_id, **sin RLS** a
   proposito: tabla de plataforma; `RlsCoverageTests` solo mira tablas con tenant_id, asi que no aplica) +
   GRANT a `propia_app`. Rollback = redeploy anterior, sin revertir esquema (la tabla queda sin uso).

### CONFIG/ARRANQUE NUEVO — seeder idempotente
`CatalogoListasSeeder.EnsureAsync` corre en CADA arranque (Web y Api), SIEMPRE. Siembra las 12 listas de
fabrica (unidad.tipo/estado, contrato.tipocontrato/categoria, vehiculo.tipovehiculo, mascota.tipo,
equipo.categoria/tipo/estado, zona.categoria/estado, persona.sexo) desde los enums/semillas. Solo inserta
lo que falta; NO pisa lo que A&D edite. No-op tras la primera vez. Va en try/catch: si falla, loguea y NO
bloquea el arranque. **La migracion debe estar aplicada ANTES de arrancar** (si no, loguea warning y al
proximo arranque siembra).

### Que cambia para el usuario
- **Consola A&D -> nueva pagina `/admin/catalogos`** (pestana Plataforma): editar labels/orden/color/activo
  y agregar opciones de las 12 listas, para TODAS las copropiedades, sin tocar codigo. La clave no se edita
  (los datos apuntan a ella); las semilla no se borran, se desactivan.
- Cada modulo (Unidades, Contratos, Vehiculos, Mascotas, Equipos, Zonas, Personas-sexo) **lee sus labels/
  opciones del catalogo**, componiendo el override por copropiedad encima. Sin catalogo, usa el fallback de
  codigo (comportamiento identico al actual), asi que es seguro aun si el seeder no corrio.
- **Alta inline de Unidades** ahora captura estado, habitaciones, banos, parqueaderos, paga admin, cuota,
  observaciones y modulos contributivos (antes "En la ficha"). Sin migracion (el request ya los soportaba).
- **Contratos y PQRSD**: reordenar (arrastrar header) + redimensionar columnas (tirador + doble-clic).

### Pendiente (NO en este deploy): PQRSD-unify (Ola 4 Tranche B) — proxima sesion.

## ESTADO 2026-10-02 ROLES REFINO VISUAL + MENU (LEER PRIMERO)

Rama `equipo/alex-roles-refino` mergeada a `main` (commits `95da282` Roles refino + `43172f3` EditarCampoSistema).
**NO trae migraciones nuevas** (el esquema de Roles ya entro con la migracion de 2026-09-29 OLA A de abajo).
Es UI + un cambio de DATO en la tabla global `menu_overrides`.

**UI (auto-deploy desde main):**
- Roles y Permisos (`RolesPanel.razor`): matriz muestra SOLO acciones validas por modulo (MP-04/MP-06; el
  resto pinta "."); ficha del rol como MODAL (`.usr-modal-roles`); bandeja migrada al frame canonico `.tbl`
  (llena el ancho, header sticky, footer); barra Filtros/Buscar/Ordenar/Agrupar; badge base "Sistema".
- EditarCampoSistema (`EditarCampoSistemaModal.razor` + `DistribucionPanel.razor`): campos de sistema tipo
  lista muestran opciones rigidas (solo lectura) + permiten agregar propias.
- CSS bumps: `usuarios.css?v=9`, `roles.css?v=4`, (App.razor).
- Menu base (`MenuCatalog.cs`): `mi-usuarios` "Usuarios y roles" -> "Usuarios"; nuevo item `mi-roles`
  "Roles" -> `/roles`.

**ACCION MANUAL EN PROD (correr tu, Alex): mover "Roles" a la seccion Configuracion del menu.**
El menu real lo arma `menu_overrides` (tabla GLOBAL, sin tenant_id). En dev ya se aplico. En prod, el
`parent_key` de la seccion "Configuracion" puede tener OTRO id (es un custom-sec-*). Pasos:
1. Ver el id real de la seccion Configuracion en prod:
   `SELECT node_key,label FROM menu_overrides WHERE label ILIKE 'config%' AND is_custom=true;`
2. Con ese `<ID_CONFIG>`, correr (ajusta `sort_order` si choca con otro item de esa seccion):
   ```sql
   BEGIN;
   UPDATE menu_overrides SET label='Usuarios', updated_at=now() WHERE node_key='mi-usuarios';
   UPDATE menu_overrides SET sort_order=6, updated_at=now() WHERE node_key='mi-directorio';
   INSERT INTO menu_overrides (id, node_key, label, parent_key, sort_order, created_at, is_custom, hidden)
   VALUES (gen_random_uuid(), 'mi-roles', NULL, '<ID_CONFIG>', 5, now(), false, false);
   COMMIT;
   ```
   (En dev el id fue `custom-sec-3954c8fdc250481f9197e077ba2c6893` y quedo Usuarios(4) -> Roles(5) -> Terceros(6).)
   Si NO se corre: "Roles" igual funciona y aparece, pero bajo "Mi Copropiedad" (el catalogo base), no en Configuracion.

---

## ESTADO 2026-09-29 MODULO 2.5 v2.0 OLA A (matriz de roles por copropiedad + bandeja - LEER PRIMERO)

Rama `equipo/atlas-usuarios-roles-25`. **Trae UNA migracion nueva ADITIVA que SI hay que aplicar en
prod**: `20260929212521_Modulo25V2_RolCategoria_MatrizPorTenant` (owner `propia`, `dotnet ef database update`).
- Agrega `roles_copropiedad.categoria` (int, default 1 = Administrativo).
- Crea tabla `rol_permisos_tenant` (override de la matriz de permisos POR COPROPIEDAD) con **RLS FORCE +
  policy `tenant_isolation` (USING+WITH CHECK) + GRANT a propia_app**. Fix critico: antes editar la
  matriz de un rol base (global) mutaba la matriz de TODAS las copropiedades; ahora cada una guarda su
  override y lee la matriz efectiva (default global + override del tenant). Cubierta por `RlsCoverageTests`.
- Puramente aditiva y reversible (Down). **NO re-siembra roles**: el re-seed de los 7 roles base + el
  remapeo de usuarios (Propietario/Residente->Portal Residente, Operario->Personal Operativo, etc.) es
  el **D2**, que va en una migracion de DATOS SEPARADA posterior (con OK de Alex antes de aplicar).
- UI: bandeja de Roles nueva en `/roles` (`RolesPanel.razor` + `css/modules/roles.css?v=1`, ya linkeado
  en `App.razor`); el modal viejo de roles en Usuarios se elimino (el boton "Roles y permisos" navega a
  `/roles`). Sin config nueva.

## ESTADO 2026-09-29 MODULO 2.5 v2.0 D2 (re-seed de roles base + remapeo de usuarios)

Rama `equipo/atlas-roles-d2` (sale de Ola A). **Migracion de DATOS** (no toca esquema):
`20260930021045_Modulo25V2_D2_ReseedRolesBase`. Debe correr DESPUES de la migracion de Ola A.
- **Correr como owner `propia`** (`dotnet ef database update`). `propia` es superuser/BYPASSRLS, asi que
  el remap alcanza todas las copropiedades. **NO aplicar como `propia_app`**: con RLS FORCE y sin
  `app.tenant_id` la policy filtraria a 0 filas y el remap se saltaria en silencio.
- Que hace (todo en 1 transaccion, con aserciones `DO` que ABORTAN si queda cualquier huerfano):
  deja **7 roles base** (Administrador, Consejero, Coordinador, Asistente [categoria Administrativo];
  Personal Operativo [ex-Operario, Operativo]; Portal Residente [NUEVO, fusiona Propietario+Residente,
  categoria Portal Residente]; Terceros [NUEVO]); **borra** Propietario, Residente, Inmobiliaria,
  Revisor Fiscal, Vigilante; **remapea** usuarios+invitaciones de Propietario/Residente a Portal
  Residente; Portal Residente HEREDA la matriz de Propietario (10 celdas, decision de Alex); Contador
  pasa a **personalizado** del tenant de su usuario; facetas de siembra Propietario+Residente se
  fusionan por tenant en Portal Residente.
- **Destructiva y NO reversible** (Down = no-op deliberado: el merge Propietario+Residente pierde la
  distincion). **Antes de aplicar en prod: BACKUP.**
- **DEV: APLICADO y verificado 2026-09-29** (7 roles base OK; 244 usuarios en Portal Residente; Contador
  tipo=Personalizado tenant-scoped; matriz Portal Residente=10 celdas; facetas="1,2"; **0 huerfanos** en
  usuarios_tenant / usuario_invitaciones / rol_permisos / rol_permisos_tenant). **PROD: PENDIENTE del
  dale de Alex.**

---

## ESTADO 2026-09-28 TANDA 2 (carga masiva single-tenant + ficha + AGRUPAR - LEER PRIMERO)

Tanda posterior a 0.0.98. Todo esta en `main` (HEAD `0a9e147`). **Es 100% migration-free: NO agrega ni una
migracion vs 0.0.98** (las 3 migraciones aditivas siguen siendo las de la seccion "ESTADO 2026-09-28 (SPLIT
TAREAS)"; si prod ya recibio 0.0.98 no hay nada que aplicar). Cambios (6 commits, `191393c..0a9e147`):

1. **Carga masiva SINGLE-TENANT** (`7e59b65`): la plantilla Excel ya **NO emite la columna COPROPIEDAD** en
   ninguna de las 7 hojas. Cada archivo carga en **una sola copropiedad: la activa**. El importador
   (`UnidadesCargaImportService`) enruta las filas sin COPROPIEDAD a la copropiedad activa con **UPSERT**
   (grupo interno "SoloVacias"); la logica de grupos multi-copropiedad no se toco. La fila de ejemplo se
   marca con el sentinel `EJEMPLO (borrar fila)` en una celda de texto y el importador la ignora en cualquier
   hoja. **COMPAT: los archivos VIEJOS que aun traigan COPROPIEDAD (incl. "Todas las copropiedades") se
   siguen procesando** sin cambios. Migration-free.
2. **Residentes: desplegable de UNIDAD PRIVADA** (`7e59b65`): en las hojas PERSONAS/VEHICULOS/MASCOTAS la
   columna UNIDAD PRIVADA trae un desplegable (`LISTA_UNIDADES`) con los codigos TORRE-NUMERO de las unidades
   ya cargadas. En onboarding (sin unidades) queda como texto libre. Los campos dinamicos siguen saliendo
   como columnas `[Label]` por cada campo VISIBLE de la copropiedad (verificado en runtime). Migration-free.
3. **Ficha de unidad reestilizada** (`6e5b411`, merge de `equipo/atlas-ficha-unidad`): `GestionarUnidadesModal`
   pasa a editor `.cpe-*` de 4 pestanas. **Cache-busting: servir `unidades-modal.css?v=4`** (ya bumpeado en
   `Components/App.razor`). Migration-free.
4. **Descarga de plantilla solo en el hub** (`03e3a4c`): se quito el boton "Descargar plantilla" de la vista
   Unidades standalone (`/distribucion`); la descarga vive UNICAMENTE en los hubs (`HubCargaMasiva`). Se
   conserva "Cargar plantilla" en standalone. Migration-free.
5. **AGRUPAR centralizado** (`a6790d7`, merge de `equipo/atlas-orden-agrupar`): nuevo componente compartido
   **`Components/Shared/TablaAgruparMenu.razor`** (gemelo de `TablaOrdenarMenu`, agrupacion N-niveles, solo
   tokens `--propia-*`), cableado en **Directorio** como modulo de referencia. Sin CSS nuevo (estilos inline
   en el componente). Migration-free. (El rollout al resto de modulos, incluido Unidades, sigue en curso.)
6. **Carga masiva ARRIBA de las pestanas** (`0a9e147`): la tarjeta `HubCargaMasiva` se movio de debajo de
   `.cfg-tabs` a encima (entre titulo y pestanas) en los dos hubs (`ConfiguracionCopropiedad` scope config y
   `ResidentesHub` scope residentes). Solo reorden de markup. Migration-free.

**Verificacion post-deploy TANDA 2:**
- [ ] **Carga masiva:** descargar la plantilla del hub -> **NINGUNA hoja pide COPROPIEDAD**; en Residentes la
      columna UNIDAD PRIVADA trae desplegable con las unidades; los campos dinamicos visibles salen como `[Label]`.
      Importar OK (cae en la copropiedad activa). Reimportar un archivo VIEJO con COPROPIEDAD -> tambien OK.
- [ ] **Hubs:** la tarjeta "Carga masiva por plantilla" (Descargar/Cargar) aparece ARRIBA de las pestanas en
      `/configuracion-copropiedad` y `/residentes-hub`.
- [ ] **Unidades standalone** (`/distribucion`): solo boton "Cargar plantilla" (sin "Descargar").
- [ ] **Ficha de unidad:** abrir una unidad -> editor de 4 pestanas `.cpe-*` con estilos correctos (verificar
      que se sirve `unidades-modal.css?v=4`, sin CSS viejo cacheado).
- [ ] **Agrupar (Directorio):** el boton "Agrupar" abre el menu compartido (`AGRUPAR POR` / `Agregar agrupacion`).

---

## ESTADO 2026-09-28 (SPLIT TAREAS + ORTOGRAFIA A-F - LEER PRIMERO)

Tanda posterior al handoff del 09-24. Todo esta en `main` (HEAD `fbfea4c`). Trae: menu de columna estilo
Airtable en las bandejas, cierre de la reorg de hubs, **descripcion de campo** (1 migracion aditiva),
**confirmacion in-app** (adios `confirm()` nativo), **split del modulo Tareas** (1 migracion aditiva),
**Contratos/Seguros -> tarea al tablero General al vencer**, y la **auditoria ortografica completa (tildes),
Olas A-F**. Las secciones 0-7 de mas abajo siguen vigentes TAL CUAL. **Solo 2 migraciones, ambas aditivas
y sin RLS nueva; el resto es migration-free.**

### CON MIGRACION (3 nuevas vs el handoff 09-24, TODAS ADITIVAS, sin RLS nueva)
El `ef database update` (seccion 2) aplica solo lo que falte. Vs `20260924143830_AddUsuarioCampos`:
1. **`20260926023023_AddDescripcionCamposDefinicion`** - agrega `descripcion text NULL` a las 7 tablas
   `*_campos_definiciones` (unidad/persona/vehiculo/mascota/tercero/zona/usuario). Solo columnas; no toca
   RLS (esas tablas ya la tienen). `Down()` dropea las columnas.
2. **`20260927131731_AddTableroEsGeneral`** - agrega `es_general boolean NOT NULL default false` a
   `tableros`. Marca el tablero "General" unico del nuevo modulo Tareas. Aditiva; `Down()` dropea la columna.
3. **`20260928161525_AddDescripcionCampoConfig`** - agrega `descripcion text NULL` a `unidad_campos_config`
   (config de campos de SISTEMA por copropiedad; la usa el nuevo editor focalizado "Editar campo" para
   guardar la descripcion de un campo fijo). Aditiva; `Down()` dropea la columna.

Ninguna crea tablas -> **no suma a las 8 tablas sin RLS conocidas** (seccion 6); `RlsCoverageTests` sigue
igual. Comprobacion:
```sql
select count(*) from information_schema.columns
 where table_name like '%_campos_definiciones' and column_name='descripcion';   -- debe dar 7
select column_name from information_schema.columns
 where table_name='tableros' and column_name='es_general';                      -- debe existir
select column_name from information_schema.columns
 where table_name='unidad_campos_config' and column_name='descripcion';         -- debe existir
```

### "Editar campo" en columnas de sistema = editor focalizado (UI, migration 3 arriba)
Antes, "Editar campo" del menu de columna solo salia en campos propios; sobre un campo fijo no hacia nada
util. Ahora sale siempre: en campo propio abre el editor del campo; en campo de SISTEMA abre un editor
focalizado (alias/descripcion/visibilidad; el tipo es fijo). Aplica a Distribucion, Residentes, Mascotas,
Vehiculos, Zonas, Equipos y Directorio, y tambien a PQRSD, Seguros y Servicios. Tambien se homogenizo el
boton "+ Agregar registro" en Directorio y Usuarios. Todo migration-free salvo la columna `descripcion`
(migracion 3).

### Fix ancho de tabla en Directorio y Usuarios (UI, migration-free)
Esas 2 tablas quedaban mas angostas que las demas por un contenedor de pagina con padding horizontal
extra (`.dir-page` 34px, `.usr-wrap` 28px) que Distribucion/Mascotas no tienen. Se quito ese padding para
que usen el ancho total. **Cache-busting:** el deploy debe servir `directorio.css?v=4` y `usuarios.css?v=6`
(ya bumpeados en `Components/App.razor`).

### CopropiedadSwitcher milimetrico (UI, migration-free)
Integrado por fast-forward de `equipo/atlas-copropiedad-switcher` (rama de ATLAS, re-revisada por VIGIA):
el selector de copropiedad (modal galeria/tabla + creacion en formulario unico) calca la maqueta
`modal-copropiedad.html` con tokens claro/oscuro. **1 solo archivo** (`CopropiedadSwitcher.razor`), SIN
backend, SIN migracion. Decision de producto: se muestran las imagenes reales del logo (sin fallback de
avatar). Verificado en runtime lado a lado con la maqueta.

### SPLIT DEL MODULO TAREAS (cambio de comportamiento - leer)
- **`/tareas`** ahora es el **tablero General unico**: siempre abre listo para recibir actividades y trae la
  columna **ORIGEN** (que modulo emitio la tarea: PQRSD, Contratos, Seguros, Mantenimiento, o "Propia" si es
  manual). El **selector de tablero destino de PQRSD desaparecio**: toda tarea de modulo cae en el General
  marcada con su Origen (inmutable, lo fija el modulo emisor).
- **`/tableros`** es el **modulo nuevo de proyectos** (los tableros multi-columna de antes), EXCLUYE el
  General.
- **Migracion de datos (lazy, sin script):** al abrir Tareas por primera vez tras el deploy, el tablero
  default existente se marca `es_general=true` (get-or-create idempotente en `AsegurarTableroGeneralAsync`).
  Las tareas historicas se quedan donde estan (Origen = Propia); solo las nuevas de modulos caen al General.
- **MENU (ver 0.7): es DATA.** El codigo agrega al catalogo los items **"Tareas"** (`/tareas`) y **"Tableros"**
  (`/tableros`) bajo Operacion; pero la ORGANIZACION del menu vive en `menu_overrides`. Reimportar
  `menu-propia.json` en Super Admin si se quiere la organizacion afinada (sin el import, ambos son
  alcanzables por su ruta desde el catalogo del codigo).

### CONTRATOS/SEGUROS -> TAREA AL GENERAL (migration-free)
- El job `ContratosVencimientoJob` (2 corridas/dia), ademas de la alerta de vencimiento, ahora **emite UNA
  tarea de seguimiento al tablero General** cuando un contrato/poliza entra en "por vencer": Origen =
  **CONTRATOS** / **SEGUROS**. Idempotente (no duplica si ya hay una tarea no eliminada para esa entidad).
- **DE PASO SE ARREGLO** el bug preexistente que estaba en la seccion 6 de este handoff: el job hacia
  `if (contratos.Count == 0) continue;` y **nunca alertaba polizas** en copropiedades sin contratos con
  fecha fin. Ahora recorre ambos. (El `catch` por tenant ya logueaba desde antes.)

### ORTOGRAFIA (tildes) - Olas A-F, con BACKFILLS SELF-HEALING (sin paso manual)
Se corrigieron tildes en UI, catalogos y plantillas. Lo relevante para deploy:
- **Backfills idempotentes por tenant (NO son migracion, NO hay script manual):** los catalogos que ya
  estaban sembrados en ASCII se renombran solos la primera vez que cada tenant abre el modulo
  (`ExecuteUpdateAsync` con `WHERE nombre_viejo`, tenant-scoped; tras el rename es UPDATE de 0 filas).
  Cubre: estado PQRSD "En gestion"->"En gestion" con tilde; estados de Cartera (Notificacion/Pre-juridico/
  Juridico); rubros de Presupuesto; TRD de Documentos (series/subseries/tipologias); cargo EquipoOrg
  "Asistente de Facturacion". **Respetan ediciones del usuario** (solo tocan la fila que conserva el ASCII
  por defecto). No hay nada que ejecutar a mano.
- **Carga masiva ahora TOLERA acentos:** los encabezados de la plantilla pasaron a llevar tilde
  (TELEFONO->con tilde, AREA, MATRICULA, etc.), pero el importador (`UnidadesCargaImportService`) compara
  insensible a acentos, asi que **un archivo viejo con encabezados en ASCII sigue importando igual**. No
  rompe plantillas guardadas por los clientes.
- **Carga masiva ahora es single-tenant (0.0.98):** la plantilla ya no pide COPROPIEDAD; todo carga en la
  copropiedad activa. Los archivos viejos con COPROPIEDAD se siguen procesando (ver 0.2). Residentes gana
  desplegable de UNIDAD PRIVADA con las unidades ya cargadas.
- El resto (labels/placeholders/`.razor`, mensajes de toast, `<option>`) es texto visible, migration-free.

### Verificacion post-deploy especifica de esta tanda
- [ ] **Migraciones:** correr los 2 `select` de arriba (descripcion x7, es_general en tableros).
- [ ] **Tareas:** `/tareas` abre el General con columna **ORIGEN**; generar un PQRSD nuevo -> aparece una
      tarea en el General con Origen **PQRSD**. `/tableros` lista proyectos SIN el General.
- [ ] **Contratos/Seguros:** (si hay datos por vencer) tras la corrida del job, el General muestra tareas con
      Origen Contratos/Seguros. Una copropiedad SIN contratos ya recibe alertas de **polizas** (bug 09-24
      resuelto).
- [ ] **Ortografia:** kanban PQRSD muestra la columna **"En gestion" con tilde**; Cartera/Presupuesto/TRD de
      Documentos con tildes; formularios y menus con tildes, sin caracteres rotos (mojibake).
- [ ] **Carga masiva (single-tenant + compat):** descargar la plantilla -> **NINGUNA hoja pide COPROPIEDAD**;
      en Residentes la columna UNIDAD PRIVADA trae desplegable con las unidades cargadas. Importar OK (cae en
      la copropiedad activa). **Compat:** reimportar un archivo VIEJO con COPROPIEDAD (y/o encabezados ASCII)
      -> tambien importa sin errores.
- [ ] **Menu:** reimportar `menu-propia.json` si se quiere Tareas/Tableros en su ubicacion afinada (ver 0.7).

---

## ESTADO 2026-09-24 (VISTA TABLA + CAMPOS EN USUARIOS - LEER PRIMERO)

Esta tanda cierra la homogeneizacion de la **vista tabla** en los modulos de administracion y agrega
**campos dinamicos a Usuarios**. Las secciones 0-7 de abajo siguen vigentes TAL CUAL. **Casi todo es
migration-free y ya esta en `main`; lo unico con migracion es Usuarios (1 migracion aditiva).**

### YA EN `main` (migration-free, reusa columnas/config existentes)
Commits `0ba2cc0` (paquete vista tabla) y `63aa46e` (correcciones de auditoria):
- **Vista tabla estandar completa** en Residentes, Mascotas, Vehiculos, Usuarios y Directorio
  (Personas/Empresas): seleccion + accion masiva, alta inline, menu **Columnas**, ordenar, **arrastrar/
  mover columnas** (pointer-drag JS, no DnD nativo), **ancho + autoajuste**, menu **clic-derecho** (sin
  "Duplicar"), footer `TablaPager`. Componentes compartidos nuevos: `CrearCampoModal`, `TablaCtxMenu`.
- **Directorio - columnas dinamicas**: reusa el subsistema `personas` (compartido con Residentes); el
  valor vive sobre el **vinculo activo principal** de la persona/empresa (coincide con Residentes). Borrado
  masivo = **inactivar vinculo** (se expuso `VinculoId` en los DTOs). Personas y Empresas comparten el
  mismo set de campos.
- **Formula/tipos avanzados habilitados en Zonas y Equipos** (antes inalcanzables): su `ConfigCamposEntidad`
  ahora pasa `TiposAvanzados="true"`. Reusa el EAV existente (`zona_campos_*` / `equipo_campos_*`). **Sin
  migracion.**
- **Usuarios - acciones de la vista tabla**: revocar masivo + **columnas configurables server-side**. Esto
  reusa `unidad_campos_config` con `entidad='usuario'`: se **amplio la whitelist** `EntidadesCampoConfig`
  en codigo (aditivo, **sin migracion**; la tabla ya es generica Entidad+CampoClave).
- **Limpieza CSS**: se eliminaron assets muertos y ausentes en la maqueta (`wwwroot/lib/` bootstrap por
  defecto, `assets/libs/fontawesome`, `assets/libs/lucide`, `assets/css/styles-rtl.css`). **Cache-busting:
  el deploy debe servir `usuarios.css?v=3` y `propia-ui.js?v=14`** (ya bumpeados en `Components/App.razor`).
- **Correcciones de auditoria vs maqueta**: valor CSS malformado en Distribucion (`.cg-summary.warn`),
  backdrop del modal y menu contextual 1:1 con la maqueta, inputs de alta punteados en Mascotas/Vehiculos.
- Verificado en runtime (5105) sobre la copropiedad demo; datos de prueba borrados. Build 0 errores.

### CON MIGRACION - Usuarios campos dinamicos (NUEVO, 1 migracion aditiva)
> **Estado:** codigo completo y compilando (0 errores), **commiteado y en el lote de este deploy (0.0.96)**.
> AVISO IMPORTANTE: la migracion **no se pudo aplicar en dev** (el modo automatico bloqueo la BD compartida),
> asi que **el deploy es la primera vez que corre `AddUsuarioCampos` y la primera vez que se ejercita el EAV
> de Usuarios en runtime**. Por eso la verificacion de humo de Usuarios (crear campo + editar valor + F5)
> es **paso #1 obligatorio post-deploy**; si algo falla, el `Down()` de la migracion dropea solo esas 2
> tablas y no afecta nada mas (ver seccion Rollback).

- **Que agrega**: paridad total de la vista tabla en Usuarios: crear campo ("+"/modal), gestor de campos,
  **Formula/tipos avanzados**, y **celda editable por tipo**. Unico ausente (como en todos): "Duplicar".
- **Migracion `20260924143830_AddUsuarioCampos`** (aditiva): 2 tablas nuevas
  `usuario_campos_definiciones` y `usuario_campos_valores`, **cada una con ENABLE + FORCE ROW LEVEL
  SECURITY + policy `tenant_isolation` + GRANT a `propia_app`** (patron identico a Equipo/Zona). No toca
  ninguna tabla existente. El registro del valor es el **`usuarios_tenant.id`** (membresia del usuario en
  la copropiedad), no el usuario global.
- **Endpoints nuevos** (en `MiCopropiedadController`, gateados con `MI_COPROPIEDAD`): `usuarios-campos`
  (GET/POST/PUT/DELETE) y `usuarios-campos-valores` (GET, PUT `/{registroId}/{definicionId}`).
- **Sin pasos manuales de datos**: los campos nacen vacios; cada copropiedad crea los suyos (igual que en
  los demas modulos). El gestor de Usuarios usa `SinConfigSistema` para NO chocar con el menu Columnas.

### Migraciones de esta tanda (2 nuevas vs origin/main 025676b)
El `ef database update` de la seccion 2 aplica solo lo que falte (compara `__EFMigrationsHistory`). Vs el
punto de prod (`025676b` = 0.0.95) quedan **2 aditivas**:
1. `20260915135206_EquipoAtlas_AddTableroCamposConfig` - viene con la integracion de atlas-tareas (estaba
   en rama en el handoff del 09-15, ahora integrada a main). Tabla `tablero_campos_config`.
2. `20260924143830_AddUsuarioCampos` - las 2 tablas de campos de Usuarios (ver arriba), con RLS.
- Verificacion rapida de que quedaron aplicadas:
```sql
select relname, relrowsecurity, relforcerowsecurity
from pg_class where relname in ('usuario_campos_definiciones','usuario_campos_valores','tablero_campos_config');
-- las 3 deben existir; las de usuario_* con relrowsecurity=t y relforcerowsecurity=t
```
- `RlsCoverageTests`: las 2 tablas nuevas ya llevan RLS con el patron estandar, asi que **no** deben sumar
  a las 8 tablas sin RLS conocidas (seccion 6). Correr la suite de integracion para reconfirmar.

### Verificacion post-deploy especifica de esta tanda
- [ ] **Usuarios (tras aplicar la migracion):** en `/usuarios` (vista Tabla) el boton **Campos** abre el
      gestor; el "+" crea una columna; crear un campo de cada tipo + una **Formula** y editar un valor sobre
      un usuario; **F5 persiste** (valor guardado sobre `usuarios_tenant.id`). Sin la migracion, "Configurar
      campos" dara 500 `column/table does not exist`.
- [ ] **Zonas y Equipos:** el selector de tipo del gestor ya lista **Formula/Usuario/Directorio**.
- [ ] **Directorio:** columnas dinamicas visibles en Personas y Empresas; el valor coincide con Residentes
      para la unidad principal; "Quitar del directorio" (masivo) inactiva el vinculo sin borrar la persona.
- [ ] **CSS:** con `?v=3`/`?v=14` servidos, iconos (flaticon) intactos tras quitar fontawesome/lucide.

---

## ESTADO 2026-09-15 (POST-INTEGRACION B - LEER PRIMERO)

**Desplegable HOY = `origin/main` @ `40ab5da`, version `0.0.95`.** Se integro el paquete B
(`feature/hub-config`) a main. Las secciones 0-7 de abajo siguen vigentes TAL CUAL (migraciones, config,
permisos, RLS); esta seccion dice QUE sumo B y que sigue faltando. **B es 100% migration-free.**

### Lo que ENTRO en main con B (todo SIN migracion, reusa columnas/config existentes)
- **Hub "Configuracion Copropiedad"** (`/configuracion-copropiedad`): 9 pestañas (General, Unidades,
  Residentes, Mascotas, Vehiculos, Zonas, Equipos, Usuarios, Directorio) que reusan cada modulo COMPLETO
  via patron *Panel + parametro Embedded. Item de sidebar nuevo (MenuCatalog, en codigo). Rutas sueltas
  y accesos previos INTACTOS. Verificado runtime (las 9 pestañas rinden el modulo completo).
- **Fase 2 replicada a Vehiculos, Mascotas y Residentes**: los 3 tipos (Formula/Usuario/Directorio) ahora
  tambien en esos modulos (antes solo en Unidades). Reusan los catalogos EAV existentes (unidad_placas /
  unidad_mascotas / unidad_personas + sus campos). Residentes ademas: toggle Tabla/Tarjetas.
- **Gestor de campos (ConfigCamposEntidad, componente COMPARTIDO -> lo heredan las 9 superficies):**
  - **Formula MULTI-PASO**: la formula pasa de 1 operacion a una lista de PASOS (op + operandos: campo
    Numero/Moneda, constante, o resultado de un paso anterior) + operaciones binarias Resta/Division/
    Multiplicacion. Retrocompatible: las formulas de 1-op ya guardadas computan IDENTICO. Test de
    regresion 11/11 verde. Verificado runtime (formula de 2 pasos = Coef-10, F5 persiste).
  - **Selector de tipo amigable**: dropdown con categorias + descripcion por tipo.
  - **Crear == Editar**: al editar, el tipo se agrupa igual que al crear; los avanzados salen bloqueados
    (candado + tooltip) porque no se convierten sin recrear.
- **Fix del modal del gestor**: el CSS `.cg-*` del modal se movio a `config-campos.css` (global) para que
  el gestor FLOTE en cualquier superficie/pestaña (antes vivia inline en Distribucion y caia inline fuera).
- **Deploy docs** (este handoff + checklists) actualizados.

Pendiente #4 (ortografia de nombres/valores) DIFERIDO por decision de Alex (revision por-modulo despues).

### Migraciones: SIN NOVEDAD (B no agrega ninguna)
La ultima migracion en `main` sigue siendo `20260913005909_AddCostoEstimadoProgramacionTarea`. B es
migration-free. El set pendiente vs prod 0.0.67 es EXACTAMENTE el de la **seccion 2** (9 aditivas). Si
prod ya recibio 0.0.93/0.0.94, **no queda ninguna migracion pendiente** y 0.0.95 seria solo-codigo.
(Nota: entre 0.0.93 y 0.0.95 hubo un bump intermedio 0.0.94 "para deploy"; ni ese ni B tocaron el esquema.)

### CRITICO - LO QUE **NO** ESTA EN MAIN (aun en ramas)
- **Fase 2 en Seguros/Contratos (SELLO)** y **Mantenimiento (YUNQUE)** - en curso; rebasean sobre este
  main (heredan el gestor corregido) y luego se integran. Migration-free (reusan el componente).
- **Ronda de ajustes de homogeneidad**: ATLAS (Tareas, orden + T-11 + T-09) **CON migracion
  `tablero_campos_config`** (rama `equipo/atlas-tareas`, no aplicada), FARO (PQRSD), YUNQUE (color/forma).
- **Directorio / Usuarios con campos propios (EAV nuevo, CON migracion)** - solo planificado, sin codigo.

### Verificacion de lo que SI va (B)
- Build Release del Web sobre el main mergeado: **0 errores**.
- Runtime (5105): hub 9 pestañas OK; Fase 2 en Veh/Mas/Residentes OK (columnas, captura, F5, cross-tenant);
  formula multi-paso OK (2 pasos, computo correcto, F5); modal del gestor FLOTA en todas. Datos de prueba borrados.
- Tests: gestor de formula 11/11 (unit); Fase 2 integracion (Unidades 7/7, Veh/Mas 10/10, Residentes 5/5 Release).
- Baseline de integracion: **224 verdes / 8-9 rojos PREEXISTENTES** (deuda conocida). Correr `dotnet test`
  en el commit exacto antes de desplegar para reconfirmar.

**Paso post-deploy del MENU (ver 0.7): el hub agrega el item "Configuracion Copropiedad" desde el catalogo
del CODIGO (no requiere import), pero la ORGANIZACION del menu sigue siendo data (menu_overrides). Importar
el JSON como siempre si se quiere la organizacion afinada.**

---

## 0. LO CRITICO (leer antes de aplicar)

### 0.1 Hay una migracion de SEGURIDAD

Un test nuevo descubrio que **26 de las 230 tablas con `tenant_id` no tenian RLS EN ABSOLUTO**
(`relrowsecurity = false` y cero politicas) - no que les faltara el FORCE. El `HasQueryFilter` de EF las
seguia filtrando, asi que **no habia fuga por la via normal de la aplicacion**, pero les faltaba la red de
seguridad final: una consulta cruda que olvidara el filtro no tenia nada que la detuviera. Las mas
sensibles eran **Directorio** y **Seguros**.

`AddRlsTablasFaltantes` protege las **18 que son TenantEntity**.

**Riesgo revisado antes de aplicarla** (FORCE RLS ata tambien al dueno de la tabla, y un lector sin tenant
de sesion pasaria de "ve todo" a "ve cero filas" **en silencio, sin error**): ninguna de las 18 se lee con
`IgnoreQueryFilters`, SQL crudo ni Dapper; ningun seeder ni controller de SuperAdmin las toca; y los dos
caminos que corren fuera de un request normal fijan el tenant antes de leer. En dev quedo verificado en el
navegador y la suite de integracion no tuvo regresiones.

**Aun asi, la verificacion #1 post-deploy es entrar a Directorio, Seguros y Contratos y confirmar que
listan datos.** Si alguno queda vacio, revertir con el `Down()` de esa migracion.

**Regla nueva permanente:** cualquier migracion futura que rellene datos en esas 18 tablas debe fijar
`app.tenant_id` primero, o vera cero filas.

### 0.2 Cambio de comportamiento en la plantilla de carga

La hoja UNIDADES ahora emite **solo las columnas de los campos VISIBLES**. Si una copropiedad oculta un
campo en "Configurar", ese campo **deja de salir en la plantilla**. Es lo pedido, pero si alguien reporta
que "desaparecio una columna de la plantilla", la causa es esa.

`UNIDAD PRIVADA` y `PRINCIPAL` estan blindadas y salen siempre.

**Cambio 0.0.98: la plantilla ya NO trae la columna `COPROPIEDAD`** (en ninguna de las 7 hojas). Cada
archivo carga en **UNA sola copropiedad: la activa**. El importador enruta las filas (sin COPROPIEDAD) a la
copropiedad activa con **UPSERT** (grupo interno "SoloVacias"); la logica de grupos multi-copropiedad no se
toco, solo se retiro la columna del generador. **Compat: los archivos VIEJOS que aun traigan COPROPIEDAD se
siguen procesando** (el importador reconoce la columna y el valor "Todas las copropiedades"). La fila de
ejemplo se marca con el sentinel `EJEMPLO (borrar fila)` en una celda de texto (UNIDAD PRIVADA / NOMBRE /
PLACA) y el importador la ignora en cualquier hoja.

**Plantilla de Residentes: la columna `UNIDAD PRIVADA` de PERSONAS/VEHICULOS/MASCOTAS trae un desplegable**
con los codigos de las unidades ya cargadas (TORRE-NUMERO, o Numero suelto). En onboarding (aun sin unidades)
la columna queda como texto libre y se referencia contra la hoja UNIDADES del mismo archivo.

### 0.3 NO hay que crear ni confirmar ningun campo en prod

Los **5 modulos contributivos** son **columnas del sistema**: aparecen solos en todas las copropiedades en
cuanto corre la migracion. **No hay seed, ni script, ni paso manual de creacion.**

Lo unico manual es que **nacen ocultos**: cada copropiedad que los quiera usar los activa en
**Unidades > Configurar** con el icono del ojo. Igual para las 4 pestanas nuevas: los campos del SISTEMA
de Personas/Vehiculos/Mascotas/Terceros salen solos; los campos PROPIOS los crea cada copropiedad.

Consecuencia practica: **tras el deploy nadie vera nada nuevo en la tabla de unidades hasta que active los
campos.** Eso es lo esperado, no un fallo.

### 0.4 PERMISOS: quien puede usar el gestor de campos

**Esto ya mordio en produccion** (403 al activar un campo). Las escrituras de "Configurar" exigen
`MI_COPROPIEDAD / Editar`, con bypass solo si el rol es **EXACTAMENTE** `Administrador`. Y la matriz
`rol_permisos` esta sembrada **escasa**:

| Rol | Permisos MI_COPROPIEDAD habilitados |
|---|---|
| **Administrador** | 6 |
| Consejero, Propietario | 1 (solo ver) |
| Asistente, Contador, Coordinador, Operario, Residente, Vigilante, Inmobiliaria, Revisor Fiscal | **0** |

O sea: **un 403 al activar un campo es lo ESPERADO para casi cualquier rol**, no un bug.

**Caso traicionero:** un Administrador de la copropiedad A que **cambia a la copropiedad B sin tener
vinculo alli** pierde el bypass (`GetRolActorAsync` devuelve null) y todo escribir da 403, aunque la
cabecera le siga mostrando "Admin". Comprobar:

```sql
select ut.rol, ut.estado, t.nombre
from usuarios_tenant ut
  join tenants t on t.id = ut.tenant_id
  join personas p on p.id = ut.persona_id
where lower(p.email) = 'EMAIL_DEL_USUARIO';
```

Si para esa copropiedad no hay fila, o el rol no es exactamente `Administrador`, ahi esta la causa.

**Decision pendiente:** si se espera que un Coordinador o un Asistente configure campos, hay que
habilitarles `MI_COPROPIEDAD / Editar` en la matriz por defecto. Hoy no pueden.

### 0.7 EL MENU LATERAL ES DATA, NO CODIGO (paso manual post-deploy)

La reorganizacion del menu (grupo **Configuracion** con Unidades Privadas, Residentes, Mascotas,
Vehiculos, Equipos y Zonas, Usuarios, Directorio, Lineas WhatsApp, Lista negra; y **Mi Copropiedad**
reducido a "Mi copropiedad") **NO viaja por git**. Vive en la tabla global `menu_overrides` y se
gestiona desde **Super Admin > Configuracion de menu**. Un `git push` NO la lleva a prod.

**Paso post-deploy (una sola vez):**
1. Desplegar el codigo PRIMERO (para que existan en el catalogo las rutas nuevas `/vehiculos` y
   `/mascotas`; si se importa antes, esas dos entradas se descartan en silencio al guardar).
2. En prod: **Super Admin > Configuracion de menu > Importar JSON** (el `menu-propia.json` que exporta
   Alex desde dev) **> Guardar cambios**.
3. El import **reemplaza** TODO el menu de prod (borra los overrides viejos y reinserta los del JSON):
   asi desaparece el "Residentes" dummy (`/proximamente`) y queda el modulo real, sin pasos extra.

**Sin este import, el deploy NO falla:** los modulos `/vehiculos` y `/mascotas` son alcanzables igual
(salen en su ubicacion por defecto, Mi Copropiedad, desde el catalogo del codigo). Lo que el import
cambia es solo la ORGANIZACION del menu. El cache del menu es en memoria (TTL 10 min) y se invalida
solo al Guardar, asi que el cambio se ve al instante tras importar.

### 0.6 IMAGENES: las de las copropiedades son URLs EXTERNAS

En prod las imagenes de copropiedad estaban guardadas como rutas del almacenamiento LOCAL
(`/uploads/tenants/...`). En Railway el disco es **efimero**: se borra en cada redeploy, asi que daban 404
y se veian rotas. Se limpiaron esas 8 URLs muertas (4 logos + 3 fachadas + una cadena vacia) y se pusieron
**URLs externas** (Unsplash, licencia libre) que no dependen del disco y sobreviven a los redeploys.

**Para que se vean hace falta el fix de 0.0.92** (ver seccion 1): hasta ese deploy siguen rotas, porque el
bug estaba en el codigo, no en el dato.

**Pendiente de infraestructura:** confirmar `Storage__Provider=R2` y las `R2__*` en Railway. Mientras no
este, **cualquier imagen que suba un usuario por la app se volvera a perder en el siguiente deploy**.

```bash
railway variables | grep -iE "Storage__Provider|R2__"
```

Nota: las fotos actuales son de archivo, genericas. Conviene reemplazarlas por fotos reales de cada
copropiedad cuando se tengan.

### 0.5 Si "Configurar" parece no responder

Desde 0.0.91 el panel **avisa y dice la causa**:
- **500** con `column ... does not exist` -> **faltan migraciones** (seccion 2).
- **403** -> **permisos** (seccion 0.4). El mensaje distingue si es el rol, el permiso, o que el usuario
  no esta vinculado a esa copropiedad.

(Hasta 0.0.89 se quedaba mudo: un entorno sin migrar o sin permisos era indistinguible de un boton roto.
Ese fue justamente el sintoma que costo diagnosticar.)

---

## 1. Que se despliega (0.0.68 -> 0.0.93, acumulado sobre prod 0.0.67)

- **0.0.93 - Vehiculos y Mascotas son modulos propios; el panel Campos de Unidades queda solo con la
  unidad; y llega el lote del equipo (Tareas + Mantenimiento).** Detalle:
  - **Vehiculos (`/vehiculos`) y Mascotas (`/mascotas`)** salen de la ficha de la unidad a modulos
    independientes con la vista tabla estandar y su propio panel de Campos. **Sin migracion**: reusan
    `unidad_placas` y `unidad_mascotas` y sus catalogos de campos, que ya existian. Backend nuevo: GET
    agregado por copropiedad y **PUT** de placa/mascota (antes solo habia alta y baja; la edicion en
    linea los necesita), gateado con `MI_COPROPIEDAD/Editar`.
  - **Panel "Campos" de Unidades = solo la unidad.** Se unifico la entrada (se fue el boton "Configurar"
    duplicado) y salieron las pestanas Personas/Vehiculos/Mascotas/Terceros. Personas se configura en su
    modulo (`/residentes`); Vehiculos/Mascotas en los suyos. Terceros configuraba las empleadas de la
    unidad (no el Directorio) y quedaba confuso: se quito.
  - **Carga por Excel (afinada sobre 0.0.88):** un campo VISIBLE ahora si sale como columna en la
    plantilla y se importa (faltaban 9 de sistema); TIPO propio de la copropiedad se ofrece y se importa,
    y ya no se reescribe a "Apartamento" en silencio; las listas de los desplegables pasaron a una hoja
    oculta (sin tope de longitud). **Sin migracion.**
  - **Lote del equipo (con migracion, ver seccion 2):** Tareas T-01..T-05 (permisos en 41 endpoints,
    validacion de pertenencia al tenant, un solo camino de cambio de estado, aislamiento), permiso
    Operario-crear-tareas, e indices `tenant_id` en las tablas de tableros; Mantenimiento M-01 (job
    diario del preventivo, idempotente, sin columna nueva).
  - **Menu lateral reorganizado -> es DATA, ver 0.7.** No viaja por git; se importa en Super Admin.
- **0.0.92 - Una imagen EXTERNA ya no se rompe al resolver su URL.** Ninguno de los dos proveedores de
  almacenamiento podia guardar una imagen alojada fuera de la plataforma: `ResolveUrl` asumia que toda URL
  absoluta era un blob propio con host viejo y la reescribia (Local le arrancaba el host y devolvia solo el
  path; R2 colgaba el path de su propio endpoint). En ambos casos -> 404 e imagen rota. Ahora solo se
  reescribe lo propio (path con `/uploads/`, o host del bucket/dominio publico en R2); el resto queda
  intacto. **Es el fix que hace visibles las imagenes de copropiedad (ver 0.6).** Solo codigo.
- **0.0.91 - El 403 de Configurar ya dice por que y que hacer.** El backend distingue la causa en `reason`
  (`permiso_insuficiente`, `rol_insuficiente`, `sin_persona`) y no se estaba leyendo. Ver 0.4 y 0.5.
- **0.0.90 - Un guardado fallido de configuracion ya no se queda mudo.** Ver 0.5.
- **0.0.89 - 5 modulos contributivos + plantilla filtrada por visibilidad.**
  `unidades_privadas` +`modulo_contributivo_1..5` `numeric(7,4)` NULL (misma precision que
  `coeficiente_propiedad`). En el gestor de campos salen debajo de Coeficiente y **ocultos por defecto**.
  El importador los lee; celda vacia no pisa el valor existente. Ver 0.2 para la plantilla.
  **Sin validacion de suma al 100%** -> seccion 6.
- **0.0.88 - Carga por Excel: los campos dinamicos ya se guardan.** La plantilla emitia las columnas
  `[Label]` pero **el importador no las leia**: el dato se descartaba sin un solo error. Ahora se guardan
  en las 6 hojas con catalogo (UNIDADES, PERSONAS, VEHICULOS, MASCOTAS, ZONAS COMUNES, EQUIPOS), al crear
  y al actualizar. Una columna `[X]` desconocida avisa una vez por hoja.
- **0.0.87/0.0.86 - SEGURIDAD: RLS en 18 tablas.** Ver 0.1.
- **0.0.85/0.0.84 - Gestor de campos Fase 3 + listas con semilla.** Las 4 pestanas del panel "Configurar"
  (Personas, Vehiculos, Mascotas, Terceros) ya son funcionales: campos propios por entidad + los campos
  del sistema de cada ficha con alias, visibilidad, ubicacion y -donde la columna real lo permite- tipo y
  formato. **La seccion TERCEROS no existia en la ficha** (el backend estaba completo pero no se
  renderizaba en ninguna parte): se le construyo pestana y seccion. Los tres estados de fabrica ya son
  semilla de verdad (candado, solo se ocultan), igual que los tipos base. La lista se administra en un
  popup. Al ocultar una opcion, las unidades que ya la usan la conservan. Migraciones
  `AddCamposEntidadesVinculadasUnidad` (8 tablas con su RLS) y `AddEntidadAUnidadCampoConfig`.
- **0.0.87 - Etapa B:** tipo de dato cambiable (solo entre tipos compatibles con la columna real) y
  formato (decimales, separador de miles, moneda, maximo de caracteres).
- **0.0.86 - Todos los campos como columnas + drag & drop.** La "ubicacion" del panel ES el orden de la
  tabla. Orden y visibilidad pasan de `localStorage` por usuario a configuracion **por copropiedad**.
- **0.0.83 - Carga de unidades: anexos idempotentes.**
- **0.0.82 - Configurar unidades = administrador de campos.** Migracion `AddUnidadCampoConfig`.
- **0.0.81 - Tipos de unidad configurables** (+tipo base "Cajeros"). Migracion `AddUnidadTipoCustom`.
- **0.0.74-0.0.80 - Modulo Mantenimiento reelaborado** (Programacion en tabla con alta inline, Tercero +
  Contrato opcionales, sin Cron, Calendario Mes/Semana, fix del flotante del SelectorPersona por CSP).
- **0.0.69/0.0.71 - Campos dinamicos tipados en Zonas y Equipos.**
- **0.0.68 - Unidades: campos dinamicos como columnas + Estado dropdown.**
- **0.0.64 - PQRSD alertas de plazo.**
- Incluye lo de 0.0.63-0.0.67 que no haya llegado a prod (Contratos IA, hotfix 403 OCR, etc.).

## 2. Migraciones a aplicar (17 pendientes vs prod, todas ADITIVAS)

```bash
cd src/Propia.Api
dotnet ef database update --project ../Propia.Infrastructure --startup-project .
```

`ef database update` aplica SOLO las que falten (compara `__EFMigrationsHistory`). Las **9 nuevas de esta
tanda**, en orden:

1. `20260910005638_AddUnidadCampoConfig` - tabla nueva `unidad_campos_config` con RLS FORCE + policy + GRANT.
2. `20260910112409_AddUnidadCampoConfigTipoFormatoOrden` - +`tipo` int null, +`formato` text null,
   +`oculto` bool default false, +`orden` int null.
3. `20260910120849_AddCamposEntidadesVinculadasUnidad` - **8 tablas nuevas** (persona/vehiculo/mascota/
   tercero x definiciones+valores), **cada una con ENABLE + FORCE + policy tenant_isolation + GRANT**.
4. `20260910132959_AddEntidadAUnidadCampoConfig` - +`entidad` varchar(20) NOT NULL default `'unidad'`;
   DROP del unico `(tenant_id, campo_clave)` y CREATE de `(tenant_id, entidad, campo_clave)`.
5. `20260910140101_AddRlsTablasFaltantes` - **SEGURIDAD**, ver 0.1. Solo SQL, sin cambios de esquema.
6. `20260910202226_AddModulosContributivosUnidad` - `unidades_privadas` +`modulo_contributivo_1..5`
   numeric(7,4) NULL.

7. `20260910235018_EquipoAtlas_AddIndicesTenantIdTareas` - **solo indices**: 6 CREATE INDEX de
   `tenant_id` en `tableros`, `tablero_usuarios`, `tablero_campos`, `tarea_campo_valores`,
   `tarea_adjuntos`, `tarea_subtareas`. No cambia esquema ni datos.
8. `20260912205405_AddPermisoCrearTareasOperario` - seed en la tabla global `rol_permisos`: da al rol
   Operario el permiso Crear sobre TAREAS. Solo datos (idempotente).
9. `20260913005909_AddCostoEstimadoProgramacionTarea` - `programacion_tareas` +`costo_estimado`
   numeric(14,2) NULL. Modulo Mantenimiento (YUNQUE): costo estimado de una programacion. Aditiva, sin
   datos ni indices; el `Down()` hace DROP de la columna.

(Las anteriores 0.0.68-0.0.83 estan listadas en `DEPLOY_CHECKLIST.md`.)

**Comprobacion rapida de que quedaron aplicadas:**

```sql
select column_name from information_schema.columns
where table_name = 'unidad_campos_config' order by 1;
-- deben estar: alias, campo_clave, entidad, formato, id, oculto, opciones, orden, tenant_id, ...

select count(*) from information_schema.columns
where table_name = 'unidades_privadas' and column_name like 'modulo_contributivo%';  -- debe dar 5
```

> Ninguna borra datos. La 4 recrea un indice unico; la 5 no toca esquema.

## 3. REGLA CRITICA (no romper el login otra vez)

- **Criptografia se queda en 9.x.** NO subir `Microsoft.AspNetCore.Cryptography.KeyDerivation` ni
  `DataProtection` a 10.x. Mezclar 10.x rompio el login en 0.0.66.
- Build de Railway con restore fresh `-warnaserror`: verificar 0 NU1603/NU1605.
- **CSP:** el sitio corre sin `unsafe-eval` (solo `wasm-unsafe-eval`). No introducir JS que dependa de
  `eval()`; los helpers van en `wwwroot/js/*.js` (subir `?v=` en `Components/App.razor` al tocarlos).
  El drag & drop de esta tanda usa eventos nativos de Blazor, sin JS.

## 4. Variables de entorno obligatorias en prod

`Jwt__SigningKey` (>=32 chars real), `Propia__WebhookToken`, `Meta__AppSecret`,
`Storage__Provider=R2` + `R2__*`, `ConnectionStrings__*` (owner + app con RLS).
Recomendadas: `Metrics__ScrapeToken`, `ForwardedHeaders__KnownNetworks__0` (CIDR del proxy Railway).

## 5. Post-deploy (verificacion minima)

- [ ] Login OK; el footer muestra `v0.0.93`.
- [ ] **Menu (ver 0.7):** tras importar el JSON en Super Admin y Guardar, el grupo **Configuracion**
      muestra Unidades Privadas, Residentes, Mascotas, Vehiculos, Equipos y Zonas...; y **Mi Copropiedad**
      queda solo con "Mi copropiedad". Entrar a `/vehiculos` y `/mascotas` y confirmar que listan.
- [ ] **Imagenes de copropiedad:** el selector "Mis copropiedades" muestra la foto de cada una, no el
      icono roto. Si sale rota, revisar que el `src` renderizado conserve el host completo (era el bug
      de 0.0.92).
- [ ] **PRIMERO (RLS):** entrar a **Directorio**, **Seguros** y **Contratos** y confirmar que **listan
      datos**. Si alguno sale vacio -> revisar logs por `row-level security` / `42501` y revertir el
      `Down()` de `AddRlsTablasFaltantes`. (En dev: Directorio 200 filas, Seguros 7, Contratos 21.)
- [ ] Las 18 tablas quedan con `relrowsecurity` y `relforcerowsecurity` en `true` y >=1 politica; en toda
      la BD deben quedar solo **8** tablas de tenant sin RLS (las de la seccion 6).
- [ ] **Probar "Configurar" con un usuario cuyo rol sea EXACTAMENTE `Administrador` en esa copropiedad**
      (ver 0.4): con otro rol el 403 es lo esperado, no un fallo.
- [ ] **Si no responde:** el aviso rojo dice la causa. 500 con `column ... does not exist` = faltan
      migraciones (seccion 2). 403 = permisos (seccion 0.4).
- [ ] **Modulos contributivos:** en Unidades > Configurar salen "Modulo Contributivo 1..5" debajo de
      Coeficiente y **ocultos**; activar uno lo saca como columna y guarda decimales (ej. 12.3456).
- [ ] **Plantilla filtrada:** con un modulo activo, la plantilla trae SOLO ese (no los otros 4); ocultar
      un campo (ej. Matricula) lo saca de la plantilla y la fila de EJEMPLO sigue alineada.
      `COPROPIEDAD`, `UNIDAD PRIVADA` y `PRINCIPAL` deben salir SIEMPRE.
- [ ] **Configurar > pestanas Personas/Vehiculos/Mascotas/Terceros:** cada una lista sus campos del
      sistema; crear un campo propio (ej. "Numero de chip" en Mascotas) y comprobar que aparece en esa
      seccion de la **ficha** y guarda su valor. La ficha debe tener pestana **Terceros**.
- [ ] **Listas:** "Gestionar lista" abre un **popup** encima del modal. Los tres estados de fabrica y los
      tipos base salen con candado y **sin eliminar**, solo el ojo. Ocultar una opcion la saca de los
      selectores pero una unidad que ya la usaba la **sigue mostrando en su fila**.
- [ ] **Columnas:** mostrar/ocultar cualquier campo como columna y reubicarlo arrastrando; el orden se
      mantiene al recargar **y lo ven todos los usuarios de la copropiedad** (ya no es por usuario).
- [ ] **Carga por Excel con campos dinamicos:** con un campo propio configurado, descargar la plantilla,
      verificar la columna `[Nombre del campo]`, llenarla, cargar y confirmar el valor en la ficha. Una
      columna `[X]` inventada debe dar **un** aviso por hoja.
- [ ] `/mantenimiento`: solo tabs Programacion y Calendario; alta inline; el panel del SelectorPersona
      FLOTA sin deformar la fila; Calendario Mes/Semana.
- [ ] `/health` = 200; cabeceras de seguridad presentes; un rol no-admin recibe 403 en una escritura gateada.

## 6. Pendientes que necesitan DECISION (no bloquean el deploy)

- **Permisos del gestor de campos.** Hoy solo el rol `Administrador` puede configurar campos. Decidir si
  Coordinador/Asistente deben poder, y en ese caso habilitarles `MI_COPROPIEDAD / Editar` en la matriz por
  defecto (hoy la siembra les deja 0 permisos en ese modulo). Ver 0.4.
- **8 tablas de tenant siguen sin RLS** y el test de cobertura **falla a proposito** listandolas: 6 con
  `tenant_id` NULLABLE (`calendario_eventos`, `notificaciones`, `login_audit_events`, `sistema_logs`,
  `usuario_sesiones`, `document_extraction_logs`) y 2 de Capa 1 cruzadas por diseno
  (`org_colaborador_copropiedades`, `panel_snapshot_copropiedades`). Decidir por cada una: politica que
  tolere `NULL`, o exencion documentada en el test.
- **Modulos contributivos sin validacion de suma.** Son campos libres. El dominio YA tiene
  `TipoCoeficiente` + `UnidadCoeficiente` con la regla RN-02 (cada tipo debe sumar 100%) y sus endpoints
  (`tipos-coeficiente`, `unidades/{id}/coeficientes`), pero **sin ninguna UI que los consuma**. Decidir si
  los modulos migran a ese modelo (permite N modulos y valida la suma) o se quedan como columnas planas.
- **TERCEROS = dos conceptos con el mismo nombre.** El catalogo de la pestana cuelga de `UnidadEmpleada`
  (empleadas de servicio de una unidad); la hoja TERCEROS de la plantilla carga terceros del **Directorio**
  (crea Empresa/Persona global + vinculo, sin columna UNIDAD PRIVADA). Por eso esa hoja quedo sin columnas
  dinamicas. Decidir: renombrar la pestana a "Empleadas/Personal" y dar al Directorio su propio catalogo,
  o que la hoja TERCEROS cree `UnidadEmpleada`.
- **Campos de sistema de Personas incompletos en el panel:** la hoja PERSONAS de la plantilla tiene `SEXO`,
  `FECHA NACIMIENTO` y `PROFESION`, que no aparecen en la pestana de configuracion porque viven en la tabla
  global `personas`, no en `UnidadPersona`.
- **Visibilidad/orden de los campos de SISTEMA de las fichas vinculadas:** se guardan pero todavia no
  cambian el render de la ficha. Los campos **propios** si se ordenan y ocultan.
- **Separador de miles:** se guarda y se aplican decimales y maximo de caracteres, pero el separador no se
  pinta dentro de celdas editables (reparsear "1.234" es donde se corrompen coeficientes y cuotas).
- **Dato malo (revisar en prod):** en dev habia 1 unidad con `tipo = 0`, fuera del enum `TipoUnidad` (que
  empieza en 1). Antes se mostraba como "Apartamento" y cualquier edicion la habria guardado asi; ahora se
  ve `(sin definir: 0)`. Buscar en prod:
  `select id, numero, tipo from unidades_privadas where tipo not between 1 and 20;`
- **Bug preexistente en `ContratosVencimientoJob`:** el `continue` de la linea 45
  (`if (contratos.Count == 0) continue;`) salta al siguiente tenant, asi que el bloque de alertas de
  **polizas** (linea 83) nunca corre para una copropiedad sin contratos con fecha fin -> esa copropiedad
  **no recibe alertas de vencimiento de seguros**. Ademas la linea 115 (`catch { errores++; }`) se traga
  toda excepcion por tenant sin log.

## 7. Rollback

Si algo falla: redeploy del artefacto **0.0.67** (ultimo bueno en prod). Las migraciones son aditivas, no
hace falta revertir esquema para volver (las columnas/tablas nuevas quedan sin uso).

**Excepcion:** si el problema es RLS (modulos que salen vacios), correr el `Down()` de
`AddRlsTablasFaltantes`, que desactiva la RLS de esas 18 tablas y las deja como estaban.
