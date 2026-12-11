# Herramientas de los manuales "copia fiel"

El manual de Tareas (`manuales/tareas/manual-tareas.html`) no es una maqueta dibujada a mano: cada pantalla es el
marcado y el CSS **reales** de la app, capturados en vivo y rellenados con datos de ejemplo. Así queda igual a la app.

## Cómo funciona

1. **Captura (app real).** Con la app local (`http://localhost:5105/tareas`, ventana de 1440x860) se recorren los
   estados que usa el manual (tablero, tabla, fila de alta, listas abiertas, menú de columna, Filtros, Columnas,
   Agrupar, modal "Crear campo" en cada tipo, ficha, Sub-tareas, @mención, cierre, Cerrados, calendario, buscador del
   Directorio y alta de contacto) **sin guardar nada**. Cada estado se guarda con `__snap('nombre.html')`
   (`captura.js`) en `capt/`. Las reglas CSS que aplican se acumulan y se exportan con `__exportCss()` a `capt/rules.css`.
   - La CSP de la app solo deja conexiones `ws:`, por eso la captura viaja por WebSocket a `wsrecv.py` (127.0.0.1:8792).
   - Algunos desplegables (`ListaBuscable`, etapa, buscador del Directorio) no abren con `.click()` desde JS: usar clic real.
   - Si hace falta un campo de prueba (por ejemplo uno tipo Directorio), crearlo, capturar y **borrarlo**.
2. **Fragmentos.** `build_fr.py` extrae de las capturas las piezas que usa el manual (`capt/FR.json`) y **limpia los
   datos reales de la demo** (nombres, mensajes, archivos). Después de armar, escanear el HTML final por nombres de la demo.
3. **Armado.** `build_manual.py` junta la plantilla `manual-tareas.tpl.html` (pasos, datos ficticios y motor), el CSS de la
   guía (`guia-base.css`), `rules.css` y `FR.json`, y copia las fuentes de íconos y el logo a `manuales/tareas/assets/`.
4. **Completar CSS.** Exportar las pantallas del manual a `capt/screens.json` (desde la página del manual: recorrer `SC`,
   guardar `#__page` y `#__ov` de cada paso y enviarlo por el mismo WebSocket), correr `__inyectarPantallas()` en la app,
   `__exportCss()` y volver a armar. Así entran las reglas de elementos que la demo no tenía.
5. **Validar.** En el manual, recorrer todos los pasos: cada `hl` debe existir y quedar dentro de la pantalla (completa y
   ampliada), y revisar en celular.

## Comandos

```
python manuales/_herramientas/wsrecv.py          # receptor de capturas (dejarlo corriendo)
python manuales/_herramientas/build_fr.py        # capt/*.html -> capt/FR.json (con limpieza)
python manuales/_herramientas/build_manual.py    # -> manuales/tareas/manual-tareas.html + assets/
python -m http.server 8790 --directory manuales  # servir para probar (el iframe necesita http, no file://)
```

`capt/` no se versiona: trae datos de la demo.

## Detalles que rompen si no se saben

- Chrome serializa mal un atajo con `var()` (`border: 1px solid var(--x)` + `border-left`): `captura.js` toma el texto
  original del `.css` fuente para esas reglas.
- La app usa `scroll-behavior: smooth`; dentro del marco se fuerza `auto` para poder desplazar al instante.
- El iframe del manual no se debe mover ni recrear (se recarga); solo se reemplazan `#__page` y `#__ov`.
- Las reglas CSS se guardan por su TEXTO (no por la posicion de la hoja): los `<style>` de los componentes Blazor
  aparecen y desaparecen y corren el indice de las hojas; con la posicion como clave unas reglas tapaban a otras
  (paso con el fondo de los dialogos `propia-modal-backdrop`).
- `rules-*.json` vive solo en la pagina: exportarlo (`__exportRules('rules-N.json')`) ANTES de recargar la app.

## Manual de Contratos (`manuales/contratos/manual-contratos.html`)

Mismo metodo, con sus propios archivos: capturas en `capt-contratos/` (no se versiona), `build_fr_contratos.py`,
`manual-contratos.tpl.html` (35 escenarios, 166 pasos) y `build_manual_contratos.py`.

```
python manuales/_herramientas/wsrecv.py capt-contratos      # receptor (carpeta como argumento)
# en la app (/contratos, 1440x860): pegar captura.js, __snap(...) de cada estado, __exportRules('rules-N.json')
MANUAL_CAPT=capt-contratos python manuales/_herramientas/build_fr_contratos.py
python manuales/_herramientas/build_manual_contratos.py      # une rules-*.json por texto
```

- PDF de ejemplo para la IA: `capt-contratos/pdf/contrato-ejemplo.html` impreso a PDF con el Chrome headless de las
  pruebas; se carga en el `<input type=file>` con `DataTransfer` (base64 servido por `wsrecv`: `GET contrato-ejemplo.b64`).
- Privacidad: `build_fr_contratos.py` deja un solo molde de cada lista y reemplaza todo nombre de dos o mas palabras,
  codigo, numero de contrato y correo que exista en `capt-contratos/nombres-demo.txt` (sale de la base de desarrollo
  con una consulta a personas, empresas, tenants, contratos, polizas, documentos, usuarios y PQRSD). Despues de armar,
  buscar esos valores en el HTML final: debe dar 0.
- Validar: en el manual, `start(i, j)` de cada paso y comprobar que el `hl` existe y queda dentro de 1440x860.

## Auditoría de capas (`capas.js`)

Los manuales simulados no traen la barra superior real, así que no detectan cuando un desplegable de la barra
(menú del usuario, campana) queda debajo del contenido. `capas.js` lo mide en la app: se pega en el navegador
con sesión iniciada, `propiaCapasBarrido()` recorre los módulos del menú lateral (scroll arriba/mitad/final), abre
los dos paneles y muestrea su área con `elementFromPoint`. Resultado en `window.__capas`: cada ruta debe decir
`AHORA: OK`. La columna `CON Z9` repite la medición con la barra en el nivel viejo para probar que la prueba
sí detecta el problema (Tareas falla ahí).

Regla: lo fijo del contenido (cabeceras sticky, FAB) va por debajo de la barra (z < 100); modales, fondos y
popovers flotantes van por encima (z >= 200).

## Manual de Servicios públicos (`manuales/servicios/manual-servicios.html`)

25 escenarios / 109 pasos. Variante más simple que Contratos: cada pantalla es el **área de trabajo completa**
(`.app-wrapper`) capturada en un estado real de la app, con los datos de una prueba en runtime (servicios y
facturas inventados). No se rellenan datos por DOM; `build_fr_servicios.py` solo reemplaza lo que venga de la demo
(copropiedad, el servicio de energía de la demo, rutas `/uploads/...`) y pasa el filtro de `nombres-demo.txt`.

```
python manuales/_herramientas/wsrecv.py capt-servicios
# en la app (/servicios, 1440x860): pegar captura.js, __snap(...) de cada estado, __exportRules('rules-N.json')
python manuales/_herramientas/build_fr_servicios.py
python manuales/_herramientas/build_manual_servicios.py
```

- Facturas de prueba: HTML en `capt-servicios/pdf/` impresas a PDF con Chrome headless; se cargan en el
  `<input type=file>` con `DataTransfer` (base64 servido por `wsrecv`).
- Si la app se recarga se pierden `__rules`: re-inyectar `captura.js` y volver a recolectar desde las capturas ya
  guardadas (inyectar cada body capturado en un `div` oculto y llamar `__collect`).
- Los menús `position:fixed` (menú de columna, clic derecho) se re-anclan en la plantilla junto a su encabezado o
  fila (`anclar(...)`), porque la posición capturada depende del scroll del momento.
- Validar: `start(i, j)` de cada paso; el `hl` (selector, `selector|texto` o función) debe existir y caber en 1440x860.

## Manual de Siniestros (`manuales/siniestros/manual-siniestros.html`)

20 escenarios / 69 pasos, mismo método que Servicios (pantallas completas). `build_fr_siniestros.py` reemplaza los
equipos, zonas y pólizas de la demo por nombres ficticios, quita los `<style>` repetidos de cada pantalla (ya están
en las reglas recolectadas) y de Tareas deja solo la ficha de la tarea. El visor del PDF subido se reemplaza por la
imagen `capt-siniestros/pdf/informe-ejemplo.png` (el archivo real no viaja al manual).

```
python manuales/_herramientas/wsrecv.py capt-siniestros
python manuales/_herramientas/build_fr_siniestros.py
python manuales/_herramientas/build_manual_siniestros.py
```

- Si una pantalla viene de OTRO módulo (aquí, la tarea en Tareas), exportar sus reglas ESTANDO en ese módulo
  (`__recolectar` con la captura) antes de recargar; si no, sale sin estilos.
- Las fechas de las filas de alta usan `value` + `@oninput`: escribirlas con teclas reales, no con un `change`.
- Cambios de la app hechos DESPUÉS de capturar: textos en `TEXTOS` de `build_fr_siniestros.py` y CSS en el parche de
  `build_manual_siniestros.py` (las reglas viejas siguen en `rules-*.json`; se corrigen al armar).

## Manual de Seguros (`manuales/seguros/manual-seguros.html`)

22 escenarios / 104 pasos, mismo método que Siniestros (pantallas completas). Las pólizas de prueba salen de PDF
ficticios (`capt-seguros/pdf/poliza-*.html` impresos a PDF con Chrome headless; base64 en `capt-seguros/*.b64`, que
`wsrecv` sirve con `GET <nombre>.b64` y se cargan en el `<input type=file>` con `DataTransfer`). `build_fr_seguros.py`
reemplaza las 6 pólizas de la demo (aseguradoras y corredores reales) por ficticias, quita el “de Prueba” de los PDF,
deja del Dashboard solo la tarjeta «Contratos y pólizas por vencer», recorta la campana y cambia el JSON del reporte.

```
python manuales/_herramientas/wsrecv.py capt-seguros
python manuales/_herramientas/build_fr_seguros.py
python manuales/_herramientas/build_manual_seguros.py
```

- La campana abierta vive en el encabezado (fuera de `.app-wrapper`): `build_fr_seguros.py` la guarda en `FR.campana` y
  la plantilla la inserta junto a la campana del shell en ese paso (`campana()`); `pant()` la quita en los demás.
- Los avisos (`.seg-toast`) se ocultan solos antes de capturar: se reponen en `build_fr_seguros.py` (`TOAST`), y la regla
  `.seg-toast--error` se suma en `build_manual_seguros.py`.
- Sin recargar la app entre módulos: `Blazor.navigateTo('/ruta')` conserva las funciones de `captura.js` y `__rules`.
- Recaptura completa el 2026-12-09 tras la Ola B (columnas Valor asegurado y Prima, textos de eliminar, tarea con
  «Viene de Seguros», reporte solo de pólizas). Las capturas anteriores quedaron en `capt-seguros-v1/`. Los días que
  cuenta el manual (11 días, 36 días, 387 días…) son los del día de la captura: al recapturar, revisar los textos.
- El reporte de pólizas sale como JSON crudo con los ids internos: `build_fr_seguros.py` los quita.
- El modo de Documentos de la demo estaba en Plano: se capturó Plano, se pasó a Carpetas en la base local para capturar
  y se devolvió a Plano.

## Modo Plano de Documentos en los manuales (2026-12-07)

Cada copropiedad ve Documentos en modo **Carpetas** o **Plano** (lo fija A&D en Super Admin › Copropiedades,
columna «Documentos»). Los manuales conservan lo de Carpetas y suman lo de Plano:

- Expedientes (dibujado a mano): escenarios 11 a 15 (cambio de modo en la consola A&D, /documentos plano, expediente
  plano del PQR, cargar eligiendo el acceso, Tareas/Contratos/Pólizas). PQRSD: escenario 13.
- Tareas (copia fiel): 3 pasos en el escenario de la ficha. Capturas `capt/t-documentos-plano.html`,
  `t-expediente-plano.html`, `t-cargar-plano.html` y `capt/rules-plano-tareas.json` (build_manual.py suma de ese
  JSON solo las reglas de Documentos que rules.css no tiene).
- Contratos (copia fiel): escenario «Documentos del contrato en modo Plano». Capturas
  `capt-contratos/m-ficha-documentos-plano.html`, `m-expediente-plano.html`, `m-cargar-plano.html` y
  `rules-plano-contratos.json`.

Para recapturar: poner la demo en Plano en la base LOCAL
(`update tenants set modelo_expediente=1 where id='<tenant demo>'`), capturar con `captura.js` y devolverla a
Carpetas (`modelo_expediente=0`). La vista se cachea un minuto por circuito: recargar la página tras el cambio.

## Manual con simulador (PQRSD)

El manual de PQRSD usa el estilo nuevo: `index.html` (casos con pantallas) + `simulador.html` (historias paso a paso).

1. Capturas en `_herramientas/capt-pqrsd/*.json` (no se versionan).
2. `python manuales/_herramientas/build_simulado.py pqrsd` arma `manuales/pqrsd/capturas/`.
3. Los textos viven en `_herramientas/pqrsd/`: `historias.py` (historias y pasos), `casos.py` (casos, resultados, errores),
   `base.html` (portada y casos escritos a mano), `historia-h1.js`.
4. `python manuales/_herramientas/pqrsd/generar.py` genera `index.html` y `js/historias.js`. No editar esos dos a mano.
