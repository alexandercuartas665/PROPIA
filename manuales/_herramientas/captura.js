/* Funciones de captura para los manuales "copia fiel". Se ejecutan en la consola (o con la herramienta de JS del
   navegador) sobre la app real abierta en http://localhost:5105, con la ventana a 1440x860 y wsrecv.py corriendo.
   La CSP de la app permite conexiones ws:, por eso la captura viaja por WebSocket a 127.0.0.1:8792.

   Uso:
     await __init();                 // conecta y carga el texto fuente de las hojas de estilo
     await __snap('page-kanban.html') // guarda el body actual en capt/ y acumula las reglas CSS que aplican
     __exportCss()                   // guarda capt/rules.css con todas las reglas acumuladas
     await __inyectarPantallas()     // pasa las pantallas del manual (capt/screens.json) por la app y suma reglas
*/
window.__w = ms => new Promise(r => setTimeout(r, ms));
window.__clean = h => h.replace(/<!--[\s\S]*?-->/g, '').replace(/\s+b-[a-z0-9]{10}=""/g, '');
window.__rules = window.__rules || new Map();
window.__acks = [];

window.__init = async () => {
  window.__ws = new WebSocket('ws://127.0.0.1:8792');
  await new Promise(r => (__ws.onopen = r));
  __ws.onmessage = e => __acks.push(e.data);
  window.__src = {};
  for (const sh of document.styleSheets) {
    if (sh.href && sh.href.startsWith(location.origin)) {
      try { __src[sh.href] = (await (await fetch(sh.href)).text()).replace(/\/\*[\s\S]*?\*\//g, ''); } catch (e) {}
    }
  }
  return 'listo';
};
window.__send = (n, s) => __ws.send(n + '\n' + s);

/* Chrome serializa mal un atajo con var() (border: 1px solid var(--x)) cuando otra propiedad lo pisa: deja
   longhands vacios. En ese caso se toma el texto original de la regla desde el .css fuente (o del <style>). */
window.__fromSrc = (r) => {
  const sh = r.parentStyleSheet;
  const txt = sh && (sh.href ? __src[sh.href] : (sh.ownerNode ? sh.ownerNode.textContent.replace(/\/\*[\s\S]*?\*\//g, '') : null));
  if (!txt) return null;
  const norm = s => s.replace(/\s+/g, ' ').replace(/\s*([,>+~{])\s*/g, '$1').trim();
  const target = norm(r.selectorText);
  let i = 0;
  while (true) {
    const j = txt.indexOf('{', i); if (j < 0) return null;
    const k = Math.max(txt.lastIndexOf('}', j), txt.lastIndexOf('{', j - 1));
    if (norm(txt.slice(k + 1, j)) === target) {
      let d = 1, e = j + 1;
      while (d && e < txt.length) { if (txt[e] === '{') d++; else if (txt[e] === '}') d--; e++; }
      const body = txt.slice(j + 1, e - 1);
      if (!body.includes('{')) return r.selectorText + ' {' + body + '}';
    }
    i = j + 1;
  }
};
window.__ser = r => (/:\s*;/.test(r.cssText) ? (__fromSrc(r) || r.cssText) : r.cssText);

/* Acumula las reglas que aplican a algun elemento de root (o a html/body). Las pseudo-clases se ignoran al
   comparar, para conservar :hover/:focus/::before. Solo media queries que aplican al ancho actual. */
window.__collect = (root) => {
  let added = 0; const H = document.documentElement, B = document.body;
  [...document.styleSheets].forEach((sh, si) => {
    let rules; try { rules = sh.cssRules; } catch (e) { return; }
    let idx = 0;
    const walk = (list, wrap) => {
      for (const r of list) {
        idx++; const key = si * 1e6 + idx;
        if (r.type === 4) { if (matchMedia(r.conditionText || r.media.mediaText).matches) walk(r.cssRules, '@media ' + (r.conditionText || r.media.mediaText)); continue; }
        // La clave del mapa es el TEXTO de la regla (no la posicion): los <style> de los componentes Blazor
        // aparecen y desaparecen y corren el indice de las hojas; con la posicion como clave unas reglas
        // tapaban a otras. El valor es el orden (hoja*1e6 + indice) de la primera vez que se vio.
        if (r.type === 5 || r.type === 7) { if (!__rules.has(r.cssText)) { __rules.set(r.cssText, key); added++; } continue; }
        if (r.type !== 1) continue;
        let hit = false;
        for (const p of r.selectorText.split(',')) {
          const t = p.trim();
          if (/^(html|body|:root|\*)$/.test(t)) { hit = true; break; }
          let b = t.replace(/::?-?[a-z-]+(\((?:[^()]|\([^()]*\))*\))?/gi, '').trim(); if (!b) b = '*';
          try { if (H.matches(b) || B.matches(b) || root.matches(b) || root.querySelector(b)) { hit = true; break; } } catch (e) {}
        }
        if (hit) { const tx = __ser(r); const txt = wrap ? wrap + '{' + tx + '}' : tx; if (!__rules.has(txt)) { __rules.set(txt, key); added++; } }
      }
    };
    walk(rules, null);
  });
  return added;
};
window.__exportCss = () => { const css = [...__rules.entries()].sort((a, b) => a[1] - b[1]).map(e => e[0]).join('\n'); __send('rules.css', css); return css.length; };
/* Exporta [orden, regla] para unir capturas de varias sesiones (build_manual_contratos.py las une por texto). */
window.__exportRules = (n) => { __send(n, JSON.stringify([...__rules.entries()].map(e => [e[1], e[0]]))); return __rules.size; };

/* Guarda el body actual (con los valores de inputs/selects) y acumula sus reglas. */
window.__snap = async (name) => {
  const b = document.body.cloneNode(true);
  b.querySelectorAll('script,#blazor-error-ui,#components-reconnect-modal').forEach(x => x.remove());
  const live = [...document.body.querySelectorAll('input,textarea,select')], cl = [...b.querySelectorAll('input,textarea,select')];
  live.forEach((x, i) => { const c = cl[i]; if (!c) return;
    if (x.tagName === 'SELECT') [...c.options].forEach((o, j) => j === x.selectedIndex ? o.setAttribute('selected', '') : o.removeAttribute('selected'));
    else if (x.type === 'checkbox') x.checked ? c.setAttribute('checked', '') : c.removeAttribute('checked');
    else if (x.tagName === 'TEXTAREA') c.textContent = x.value;
    else c.setAttribute('value', x.value); });
  __collect(document.body);
  __send(name, __clean(b.innerHTML));
  await __w(400);
  return __acks.slice(-1)[0];
};

/* Pasa cada pantalla del manual por la app real para sumar las reglas de elementos que la demo no tenia.
   El manual exporta capt/screens.json (ver README). */
window.__inyectarPantallas = async (wrapSel = '.tb-wrap') => {   // Contratos: '.srv-page' u otro contenedor de la pagina
  const data = await new Promise(r => { const prev = __ws.onmessage; __ws.onmessage = e => { __ws.onmessage = prev; r(e.data); }; __ws.send('GET screens.json'); });
  const screens = JSON.parse(data);
  const wrap = document.querySelector(wrapSel);
  const antes = __rules.size;
  for (const s of screens) {
    const p = document.createElement('div'); p.id = '__page'; p.innerHTML = s.page; wrap.after(p);
    const o = document.createElement('div'); o.id = '__ov'; o.innerHTML = s.ov; document.body.append(o);
    __collect(document.body); p.remove(); o.remove();
  }
  return `pantallas ${screens.length}, reglas ${antes} -> ${__rules.size}`;
};
