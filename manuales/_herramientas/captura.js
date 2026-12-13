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

/* Manual estilo SIMULADOR (PQRSD 2026-12-10; guardado aqui 2026-12-12): __cap congela el DOM, las marcas
   numeradas (selectores o funciones) y las reglas CSS que aplican, y lo manda como <nombre>.json a wsrecv.py.
   build_simulado.py <modulo> arma el paquete. __tx/__set/__pick ayudan a llenar formularios Blazor. */
/* ===== Captura para el manual simulado: DOM congelado + marcas + reglas ===== */
window.__cap = async (name, marks) => {
  if (!window.__ws || __ws.readyState !== 1) await __init();
  const html = document.documentElement, body = document.body;
  // valores vivos -> atributos
  const b = body.cloneNode(true);
  const all = [...body.querySelectorAll('*')], cl = [...b.querySelectorAll('*')];
  all.forEach((x, i) => { const c = cl[i];
    if (x.scrollTop > 2 && getComputedStyle(x).overflowY !== 'visible') c.setAttribute('data-st', Math.round(x.scrollTop));
    if (x.scrollLeft > 2 && getComputedStyle(x).overflowX !== 'visible') c.setAttribute('data-sl', Math.round(x.scrollLeft));
    if (x.tagName === 'SELECT') [...c.options].forEach((o, j) => j === x.selectedIndex ? o.setAttribute('selected', '') : o.removeAttribute('selected'));
    else if (x.tagName === 'TEXTAREA') c.textContent = x.value;
    else if (x.tagName === 'INPUT') { if (/checkbox|radio/.test(x.type)) x.checked ? c.setAttribute('checked', '') : c.removeAttribute('checked'); else c.setAttribute('value', x.value); }
  });
  // iframes (editor, vista previa): se congelan como srcdoc con su CSS en linea
  const fr = [...body.querySelectorAll('iframe')], fc = [...b.querySelectorAll('iframe')];
  fr.forEach((f, i) => { const c = fc[i]; let d = null; try { d = f.contentDocument; } catch (e) {}
    c.removeAttribute('src'); if (!d || !d.body) { c.setAttribute('data-sin', f.src); return; }
    let css = ''; for (const sh of d.styleSheets) { try { for (const r of sh.cssRules) css += r.cssText + ' '; } catch (e) {} }
    const bd = d.body.cloneNode(true); bd.querySelectorAll('script,style').forEach(x => x.remove()); bd.removeAttribute('contenteditable');
    const at = el => [...el.attributes].filter(a => !/^(on|contenteditable)/.test(a.name)).map(a => a.name + '="' + a.value.replace(/"/g, '&quot;') + '"').join(' ');
    c.setAttribute('srcdoc', '<!doctype html><html ' + at(d.documentElement) + '><head><meta charset="utf-8"><style>' + css + '</style></head><body ' + at(bd) + '>' + bd.innerHTML + '</body></html>'); });
  b.querySelectorAll('script,style,link,template,#blazor-error-ui,#components-reconnect-modal').forEach(x => x.remove());
  b.querySelectorAll('*').forEach(x => { for (const a of [...x.attributes]) if (/^(on|_bl_|blazor:)/.test(a.name)) x.removeAttribute(a.name); if (x.tagName === 'A') x.removeAttribute('href'); });
  __rules.clear(); __collect(document.body);
  // animaciones ya terminadas: se marcan para que el congelado no arranque de cero (ver css del paquete)
  const m = [], falta = [];
  (marks || []).forEach((s, i) => {
    let e = typeof s === 'function' ? s() : typeof s === 'string' ? document.querySelector(s) : s;
    if (!e) { falta.push(i + 1); return; }
    const r = e.getBoundingClientRect();
    m.push({ n: i + 1, x: Math.round(r.left), y: Math.round(r.top), w: Math.round(r.width), h: Math.round(r.height) });
  });
  const attr = el => [...el.attributes].filter(a => !/^on/.test(a.name)).map(a => a.name + '="' + a.value.replace(/"/g, '&quot;') + '"').join(' ');
  const sy = Math.round(scrollY); const out = { w: innerWidth, cw: html.clientWidth, h: innerHeight, html: attr(html) + (sy > 2 ? ' data-st="' + sy + '"' : ''), bodyAttr: attr(body), body: __clean(b.innerHTML), marks: m, rules: [...__rules.entries()].map(e => [e[1], e[0]]),
    links: [...document.querySelectorAll('link[rel=stylesheet]')].map(l => l.href) };
  __send(name + '.json', JSON.stringify(out)); await __w(500);
  return name + ' marcas ' + m.length + (falta.length ? ' FALTAN ' + falta : '') + ' ' + __acks.slice(-1)[0];
}
;
window.__tx = (sel, txt, n) => [...document.querySelectorAll(sel)].filter(e => e.textContent.trim().includes(txt) && e.getBoundingClientRect().width > 0)[n || 0];
window.__set = (e, v) => { const p = e.tagName === 'TEXTAREA' ? HTMLTextAreaElement : e.tagName === 'SELECT' ? HTMLSelectElement : HTMLInputElement;
  Object.getOwnPropertyDescriptor(p.prototype, 'value').set.call(e, v); e.dispatchEvent(new Event('input', { bubbles: true })); e.dispatchEvent(new Event('change', { bubbles: true })); };
window.__pick = (e, txt) => { const o = [...e.options].find(o => o.textContent.includes(txt)); if (!o) throw 'sin opcion ' + txt; __set(e, o.value); };
;
/* Ayudas de captura (manual de Siniestros 2026-12-12) */
window.__leaf=(txt,sel)=>{const a=[...document.querySelectorAll(sel||'*')].filter(e=>e.textContent.includes(txt)&&e.getBoundingClientRect().width>0); return a.filter(e=>![...e.children].some(c=>c.textContent.includes(txt)))[0];};
window.__row=(txt)=>{let r=__leaf(txt); while(r&&!(r.getBoundingClientRect().width>900&&r.getBoundingClientRect().height<70)) r=r.parentElement; return r;};
window.__fld=(t,root)=>{const l=[...(root||document).querySelectorAll('label')].find(l=>l.offsetParent&&l.textContent.trim().startsWith(t)); if(!l) return null; let p=l.parentElement; for(let i=0;i<3&&p;i++){const e=p.querySelector('input:not([type=checkbox]),select,textarea'); if(e) return e; p=p.parentElement;} return null;};
window.__box=(e,minw)=>{while(e&&e.getBoundingClientRect().width<(minw||200)) e=e.parentElement; return e;};
window.__btn=(t)=>[...document.querySelectorAll('button')].find(b=>b.textContent.trim()===t&&b.getBoundingClientRect().width>0) || [...document.querySelectorAll('button')].find(b=>b.textContent.trim().startsWith(t)&&b.getBoundingClientRect().width>0);
window.__ficha=async(num)=>{__row(num).querySelector('.seg-exp').click(); await __w(2200); return document.querySelector('.seg-modal');};
window.__toasts=()=>[...document.querySelectorAll('[class*=toast]')].filter(e=>e.offsetParent).map(e=>e.textContent.trim());
window.__boot=async()=>{ if(!window.__ws||__ws.readyState!==1) await __init(); return 'ok'; };
window.__cl=(t)=>[...document.querySelectorAll('button,label,a,[role=button]')].find(b=>b.textContent.trim().startsWith(t)&&b.getBoundingClientRect().width>0);
window.__inp=(v)=>[...document.querySelectorAll('input,textarea')].find(i=>i.value===v&&i.getBoundingClientRect().width>0);
window.__tr=(v)=>__inp(v)?.closest('tr');
window.__files=async(input,urls)=>{const dt=new DataTransfer(); for(const u of urls){const b=await (await fetch(u)).blob(); dt.items.add(new File([b],u.split('/').pop(),{type:b.type}));} input.files=dt.files; input.dispatchEvent(new Event('change',{bubbles:true}));};
