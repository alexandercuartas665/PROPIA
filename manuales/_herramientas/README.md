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
   guía (del manual de PQRSD), `rules.css` y `FR.json`, y copia las fuentes de íconos y el logo a `manuales/tareas/assets/`.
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
