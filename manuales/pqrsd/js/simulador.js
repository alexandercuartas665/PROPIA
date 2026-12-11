/* Simulador de historias de usuario de PROPIA.
   Columna izquierda: historias y sus pasos. Derecha: la pantalla REAL del paso (captura congelada de la app),
   un cursor que va a cada control marcado y lo diligencia (escribe, elige, marca, firma, pulsa) y la narracion.
   Reproducir avanza solo: cada paso dura lo que diga el control de velocidad (1 a 10 s, 3 s por defecto).
   Dos modos: Ver (se reproduce solo) y Practicar (la persona hace clic en cada numero para avanzar). */
(function () {
  'use strict';
  // Abierto con doble clic (file://) no se puede leer capturas/*.html; el paquete trae capturas/*.js
  // (window.__CAPHTML[nombre] = html) y la captura va por srcdoc. Por http se usa el .html.
  var VER = ((document.currentScript || {}).src || '').match(/\?v=\d+/) || '';
  function setCapSrc(ifr, name, listo) {
    if (location.protocol !== 'file:') { ifr.src = 'capturas/' + name + '.html' + VER; listo(); return; }
    var H = window.__CAPHTML = window.__CAPHTML || {};
    var put = function () { if (H[name]) ifr.srcdoc = H[name].replace(/\.\.\/(css|img)\//g, '$1/'); listo(); };
    if (H[name]) { put(); return; }
    var s = document.createElement('script');
    s.src = 'capturas/' + name + '.js';
    s.onload = put;
    document.head.appendChild(s);
  }
  var CAPS = window.CAPTURAS || {};
  var HIST = window.HISTORIAS || [];
  var $ = function (s, r) { return (r || document).querySelector(s); };
  var el = function (tag, cls, html) { var e = document.createElement(tag); if (cls) e.className = cls; if (html != null) e.innerHTML = html; return e; };

  var st = { h: 0, s: 0, playing: false, speed: 3, tok: 0, stepDone: false, prac: false, all: false };
  var CURSOR = '<svg viewBox="0 0 26 30" width="26" height="30"><path d="M3 2 L3 24 L9 18.5 L13 27.5 L17 25.8 L13 17 L21 17 Z" fill="#1B1B1E" stroke="#fff" stroke-width="2" stroke-linejoin="round"/></svg>';

  // ---------- estructura ----------
  var storiesBox = $('#stories'), info = $('#story-info'), stepsOl = $('#steps');
  var actorEl = $('#actor'), titleEl = $('#step-t'), textEl = $('#step-x');
  var viewport = $('#viewport'), frame = $('#frame'), stage = $('#stage'), ov = $('#ov');
  var prog = $('#prog'), btnPlay = $('#play'), btnPrev = $('#prev'), btnNext = $('#next'), btnRe = $('#replay'), btnAll = $('#all');
  var speedIn = $('#speed'), speedOut = $('#speed-v'), badge = $('#done-badge');
  var cursor = el('div', 'cursor', CURSOR);
  ov.appendChild(cursor);

  function slug(s) { return (s || '').toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z]/g, ''); }

  HIST.forEach(function (h, i) {
    var b = el('button', 'story');
    b.type = 'button';
    var tags = (h.res ? '<span class="tag ' + ({ 'PASA': 'r-ok', 'PASA EN PARTE': 'r-warn', 'FALLA': 'r-bad' })[h.res] + '">' + h.res + '</span>' : '') + (h.movil ? '<span class="tag movil">Celular</span>' : '');
    b.innerHTML = '<span class="id">' + h.id.toUpperCase() + '</span><span class="t"></span><span class="m">' + tags + h.pasos.length + ' pasos</span>';
    b.querySelector('.t').textContent = h.titulo;
    b.addEventListener('click', function () { go(i, 0, false); if (innerWidth < 981) scrollTo(0, 0); });
    storiesBox.appendChild(b);
  });

  // Deja visible un elemento moviendo solo su lista (no la pagina: en el celular la lista queda debajo).
  function dentro(caja, e) {
    var r = e.getBoundingClientRect(), c = caja.getBoundingClientRect();
    if (r.top < c.top) caja.scrollTop += r.top - c.top - 8;
    else if (r.bottom > c.bottom) caja.scrollTop += r.bottom - c.bottom + 8;
  }

  function renderStory() {
    var h = HIST[st.h];
    setTimeout(function () { dentro(storiesBox, storiesBox.children[st.h]); }, 0);
    [].forEach.call(storiesBox.children, function (b, i) { b.classList.toggle('on', i === st.h); });
    info.innerHTML = '<h2></h2><p></p><div class="ficha"></div>';
    info.querySelector('h2').textContent = h.titulo;
    info.querySelector('p').textContent = h.resumen;
    info.querySelector('.ficha').textContent = h.ficha;
    stepsOl.innerHTML = '';
    prog.innerHTML = '';
    h.pasos.forEach(function (p, i) {
      var li = el('li');
      li.innerHTML = '<span class="n">' + (i + 1) + '</span><span class="t"></span><span class="a"></span>';
      li.querySelector('.t').textContent = p.titulo;
      li.querySelector('.a').textContent = p.actor;
      li.addEventListener('click', function () { go(st.h, i, st.playing); });
      stepsOl.appendChild(li);
      var seg = el('i');
      seg.title = (i + 1) + '. ' + p.titulo;
      seg.addEventListener('click', function () { go(st.h, i, st.playing); });
      prog.appendChild(seg);
    });
  }

  // ---------- navegacion ----------
  function go(h, s, play) {
    var storyChanged = h !== st.h || !stepsOl.children.length;
    st.h = h; st.s = s; st.playing = !!play;
    if (storyChanged) renderStory();
    syncPlay();
    showStep();
  }
  function syncPlay() {
    btnPlay.innerHTML = st.playing ? '&#10074;&#10074; Pausar' : '&#9654; Reproducir';
    btnPrev.disabled = st.s === 0;
    btnNext.disabled = st.s >= HIST[st.h].pasos.length - 1;
    btnAll.classList.toggle('on', st.all && st.playing);
    btnAll.setAttribute('aria-pressed', st.all && st.playing ? 'true' : 'false');
  }
  function next() {
    if (st.s < HIST[st.h].pasos.length - 1) go(st.h, st.s + 1, st.playing);
    else if (st.all && st.h < HIST.length - 1) go(st.h + 1, 0, true);
    else { st.playing = false; st.all = false; syncPlay(); }
  }

  btnPlay.addEventListener('click', function () {
    var last = st.s >= HIST[st.h].pasos.length - 1;
    if (st.prac) { st.prac = false; syncPrac(); st.playing = true; go(st.h, st.s, true); return; }
    if (st.playing) { st.playing = false; syncPlay(); markRun(false); return; }
    st.playing = true; syncPlay();
    if (st.stepDone) { if (last) go(st.h, 0, true); else next(); }
    else markRun(true);
  });
  btnAll.addEventListener('click', function () {
    if (st.all && st.playing) { st.all = false; st.playing = false; syncPlay(); markRun(false); return; }
    if (st.prac) { st.prac = false; syncPrac(); }
    st.all = true;
    go(0, 0, true);
  });
  btnPrev.addEventListener('click', function () { if (st.s > 0) go(st.h, st.s - 1, st.playing); });
  btnNext.addEventListener('click', function () { if (st.s < HIST[st.h].pasos.length - 1) go(st.h, st.s + 1, st.playing); });
  btnRe.addEventListener('click', function () { go(st.h, st.s, st.playing); });
  speedIn.addEventListener('input', function () { st.speed = +speedIn.value; speedOut.textContent = st.speed + ' s'; try { localStorage.setItem('sim-speed', st.speed); } catch (e) {} });
  document.addEventListener('keydown', function (e) {
    if (e.target && e.target.id === 'prac' && e.key === ' ') return;
    if (e.target && /INPUT|SELECT|TEXTAREA/.test(e.target.tagName) && e.target.type !== 'range') return;
    if (e.key === 'ArrowRight') { e.preventDefault(); btnNext.click(); }
    else if (e.key === 'ArrowLeft') { e.preventDefault(); btnPrev.click(); }
    else if (e.key === ' ') { e.preventDefault(); btnPlay.click(); }
    else if (e.key === 'Home') { e.preventDefault(); go(st.h, 0, false); }
  });

  // ---------- paso ----------
  function showStep() {
    var tok = ++st.tok;
    st.stepDone = false;
    var h = HIST[st.h], p = h.pasos[st.s], c = CAPS[p.cap];
    if (history.replaceState) history.replaceState(null, '', '#' + h.id + '/' + (st.s + 1));
    [].forEach.call(stepsOl.children, function (li, i) { li.classList.toggle('on', i === st.s); li.classList.toggle('done', i < st.s); });
    var cur = stepsOl.children[st.s];
    if (cur) dentro(stepsOl, cur);
    [].forEach.call(prog.children, function (seg, i) { seg.className = i < st.s ? 'done' : i === st.s ? 'on' : ''; });
    actorEl.textContent = p.actor;
    actorEl.className = 'actor ' + slug(p.actor);
    titleEl.innerHTML = '<small>Paso ' + (st.s + 1) + ' de ' + h.pasos.length + '</small> ';
    titleEl.appendChild(document.createTextNode(p.titulo));
    textEl.textContent = p.texto + ' ';
    if (p.cu) {
      var a = el('a', 'step-cu');
      a.href = 'index.html#' + p.cu;
      a.target = '_blank';
      a.rel = 'noopener';
      a.textContent = 'Ver ' + p.cu.toUpperCase() + ' en el manual \u2197';
      textEl.appendChild(a);
    }
    badge.classList.remove('show');
    [].forEach.call(ov.querySelectorAll('.box, .ripple'), function (b) { b.remove(); });
    if (!c) { stage.innerHTML = ''; viewport.classList.add('nocap'); return; }
    fit(c);
    loadCapture(p.cap, c, function (doc) {
      if (tok !== st.tok) return;
      prefetch();
      if (st.prac) practice(tok, p, c, doc); else run(tok, p, c, doc);
    });
  }

  var scale = 1;
  function fit(c) {
    var vw = viewport.clientWidth - 48, vh = viewport.clientHeight - 36;
    var movil = c.w < 600;
    frame.classList.toggle('movil', movil);
    var border = movil ? 16 : 2;
    scale = Math.min((vw - border) / c.w, (vh - border) / c.h, 1);
    frame.style.width = Math.round(c.w * scale) + border + 'px';
    frame.style.height = Math.round(c.h * scale) + border + 'px';
    stage.style.width = c.w + 'px';
    stage.style.height = c.h + 'px';
    stage.style.transform = 'scale(' + scale + ')';
  }
  window.addEventListener('resize', function () { var p = HIST[st.h].pasos[st.s], c = CAPS[p.cap]; if (c) { fit(c); placeBoxes(c, p); } });

  function loadCapture(name, c, cb) {
    var old = stage.querySelector('iframe:not(.back)');
    var ifr = el('iframe', 'back');
    ifr.width = c.w; ifr.height = c.h;
    ifr.tabIndex = -1;
    ifr.title = 'Pantalla ' + name;
    ifr.setAttribute('scrolling', 'no');
    ifr.setAttribute('aria-hidden', 'true');
    ifr.addEventListener('load', function () {
      var doc = null;
      try { doc = ifr.contentDocument; if (!doc || !doc.body) doc = null; } catch (e) { doc = null; }
      if (doc) [].forEach.call(doc.querySelectorAll('[data-st],[data-sl]'), function (x) { x.scrollTop = +x.getAttribute('data-st') || 0; x.scrollLeft = +x.getAttribute('data-sl') || 0; });
      var ops = doc ? prepare(doc, HIST[st.h].pasos[st.s], c) : [];
      ifr.classList.remove('back');
      [].forEach.call(stage.querySelectorAll('iframe'), function (f) { if (f !== ifr) setTimeout(function () { f.remove(); }, 260); });
      cb({ doc: doc, ops: ops });
    }, { once: true });
    ifr.style.zIndex = 1;
    // Se agrega a la pagina cuando ya tiene contenido: si no, 'load' se dispara con el marco vacio.
    setCapSrc(ifr, name, function () {
      if (old) old.style.zIndex = 0;
      stage.appendChild(ifr);
    });
  }
  function prefetch() {
    var p = HIST[st.h].pasos[st.s + 1];
    if (p && window.fetch && location.protocol.indexOf('http') === 0) fetch('capturas/' + p.cap + '.html' + VER).catch(function () {});
  }

  // ---------- marcas en pantalla ----------
  function markOf(c, n) { for (var i = 0; i < c.marks.length; i++) if (c.marks[i].n === n) return c.marks[i]; return null; }
  function visible(c, m) { return m && !(m.y > c.h - 4 || m.y + m.h < 4 || m.x > c.w - 4 || m.w < 2); }
  function placeBoxes(c, p) {
    [].forEach.call(ov.querySelectorAll('.box'), function (b) {
      var m = markOf(c, +b.getAttribute('data-n'));
      if (!m) return;
      var x = Math.max(m.x - 4, 2), y = Math.max(m.y - 4, 2);
      var off = frame.classList.contains('movil') ? 0 : 0;
      b.style.left = (x * scale + off) + 'px';
      b.style.top = (y * scale + off) + 'px';
      b.style.width = Math.min(m.w + 8, c.w - x - 2) * scale + 'px';
      b.style.height = Math.min(m.h + 8, c.h - y - 2) * scale + 'px';
    });
  }
  function boxFor(c, n) {
    var b = ov.querySelector('.box[data-n="' + n + '"]');
    if (b) return b;
    b = el('div', 'box', '<b>' + n + '</b>');
    b.setAttribute('data-n', n);
    ov.appendChild(b);
    placeBoxes(c);
    return b;
  }
  function pointOf(m, kind) {
    var x = kind === 'fill' ? m.x + Math.min(30, m.w / 2) : m.x + m.w / 2;
    var y = m.y + Math.min(m.h / 2, 40);
    return { x: x * scale, y: y * scale };
  }
  function moveCursor(pt, ms) {
    cursor.style.transitionDuration = ms + 'ms';
    cursor.style.transform = 'translate(' + (pt.x - 4) + 'px,' + (pt.y - 2) + 'px)';
  }
  function ripple(pt) {
    var r = el('div', 'ripple');
    r.style.left = pt.x + 'px';
    r.style.top = pt.y + 'px';
    ov.appendChild(r);
    setTimeout(function () { r.remove(); }, 700);
  }

  // ---------- preparar la captura: vaciar lo que el paso va a diligenciar ----------
  function inRect(e, m, doc) {
    var r = e.getBoundingClientRect();
    if (r.width < 1 || r.height < 1) {
      var l = e.closest('label');
      if (!l) return false;
      r = l.getBoundingClientRect();
    }
    var ix = Math.max(0, Math.min(r.right, m.x + m.w) - Math.max(r.left, m.x));
    var iy = Math.max(0, Math.min(r.bottom, m.y + m.h) - Math.max(r.top, m.y));
    return ix * iy >= 0.5 * Math.max(1, r.width * r.height) || (ix > 0 && iy > 0 && r.width * r.height > m.w * m.h);
  }
  function prepare(doc, p, c) {
    var ops = [];
    (p.a || []).forEach(function (act) {
      var kind = act[0], m = markOf(c, act[1]), op = { kind: kind, m: m, items: [] };
      ops.push(op);
      if (!m) return;
      var q = function (sel) { return [].filter.call(doc.querySelectorAll(sel), function (e) { return inRect(e, m, doc); }); };
      if (kind === 'fill') {
        q('input:not([type=checkbox]):not([type=radio]):not([type=hidden]):not([type=file]):not([type=button]):not([type=submit]), textarea').forEach(function (e) {
          var v = e.value;
          if (!v) return;
          op.items.push({ e: e, v: v, whole: /date|time|month|week|color/.test(e.type) });
          e.value = '';
        });
      } else if (kind === 'pick') {
        q('select').forEach(function (e) { op.items.push({ e: e, v: e.selectedIndex }); e.selectedIndex = -1; });
      } else if (kind === 'check') {
        q('input[type=checkbox], input[type=radio]').forEach(function (e) { if (e.checked) { op.items.push({ e: e }); e.checked = false; } });
      } else if (kind === 'sign') {
        q('img, canvas').forEach(function (e) { op.items.push({ e: e }); e.style.clipPath = 'inset(0 100% 0 0)'; });
      }
    });
    return ops;
  }

  // ---------- animacion ----------
  function wait(ms, tok) {
    return new Promise(function (res, rej) { setTimeout(function () { if (tok === st.tok) res(); else rej('cancel'); }, ms); });
  }
  function typeInto(item, ms, tok) {
    if (item.whole) { item.e.value = item.v; return wait(Math.min(ms, 200), tok); }
    var v = item.v, n = v.length, steps = Math.max(1, Math.min(n, Math.floor(ms / 28))), per = ms / steps;
    var k = 0;
    return new Promise(function (res, rej) {
      (function tick() {
        if (tok !== st.tok) { rej('cancel'); return; }
        k++;
        item.e.value = v.slice(0, Math.ceil(n * k / steps));
        if (item.e.tagName === 'TEXTAREA') item.e.scrollTop = item.e.scrollHeight;
        if (k >= steps) res(); else setTimeout(tick, per);
      })();
    });
  }
  function markRun(on) {
    var seg = prog.children[st.s];
    if (!seg) return;
    seg.classList.remove('run');
    if (on) { seg.style.setProperty('--d', (st.speed) + 's'); void seg.offsetWidth; seg.classList.add('run'); }
  }

  async function run(tok, p, c, loaded) {
    var ops = loaded.ops.length ? loaded.ops : (p.a || []).map(function (a) { return { kind: a[0], m: markOf(c, a[1]), items: [] }; });
    var T = st.speed * 1000, t0 = Date.now();
    if (st.playing) markRun(true);
    try {
      ops.forEach(function (op) { if (visible(c, op.m)) boxFor(c, op.m.n); });
      await wait(Math.min(350, T * 0.12), tok);
      var budget = T * 0.86 - (Date.now() - t0), slot = Math.max(260, budget / Math.max(1, ops.length));
      for (var i = 0; i < ops.length; i++) {
        var op = ops[i];
        if (!visible(c, op.m)) continue;
        var box = boxFor(c, op.m.n), pt = pointOf(op.m, op.kind), mv = Math.min(650, slot * 0.38);
        [].forEach.call(ov.querySelectorAll('.box'), function (b) { b.classList.remove('act'); });
        box.classList.add('show', 'act');
        moveCursor(pt, mv);
        await wait(mv + 40, tok);
        var rest = Math.max(120, slot - mv - 40);
        if (op.kind === 'fill') {
          ripple(pt);
          var per = rest * 0.9 / Math.max(1, op.items.length);
          for (var k = 0; k < op.items.length; k++) await typeInto(op.items[k], per, tok);
          await wait(rest * 0.1, tok);
        } else if (op.kind === 'pick') {
          ripple(pt);
          await wait(rest * 0.4, tok);
          op.items.forEach(function (it) { it.e.selectedIndex = it.v; });
          await wait(rest * 0.6, tok);
        } else if (op.kind === 'check') {
          await wait(rest * 0.25, tok);
          ripple(pt);
          op.items.forEach(function (it) { it.e.checked = true; });
          await wait(rest * 0.75, tok);
        } else if (op.kind === 'sign') {
          var d = Math.max(200, rest * 0.8);
          op.items.forEach(function (it) { it.e.style.transition = 'clip-path ' + d + 'ms ease-in-out'; void it.e.offsetWidth; it.e.style.clipPath = 'inset(0 0 0 0)'; });
          var r0 = op.m;
          moveCursor({ x: (r0.x + r0.w * 0.85) * scale, y: (r0.y + r0.h * 0.6) * scale }, d);
          await wait(rest, tok);
        } else if (op.kind === 'click') {
          await wait(rest * 0.3, tok);
          ripple(pt);
          await wait(rest * 0.7, tok);
        } else {
          await wait(rest, tok);
        }
      }
      [].forEach.call(ov.querySelectorAll('.box'), function (b) { b.classList.remove('act'); });
      st.stepDone = true;
      var last = st.s >= HIST[st.h].pasos.length - 1;
      var left = T - (Date.now() - t0);
      if (left > 0) await wait(left, tok);
      if (last) badge.classList.add('show');
      if (st.playing) next();
    } catch (e) {
      if (e !== 'cancel') throw e;
    }
  }

  // ---------- practicar: la persona hace clic en cada marca ----------
  var hint = $('#hint'), btnPrac = $('#prac');
  function syncPrac() {
    btnPrac.classList.toggle('on', st.prac);
    btnPrac.setAttribute('aria-pressed', st.prac ? 'true' : 'false');
    document.body.classList.toggle('practica', st.prac);
    if (!st.prac) hint.textContent = '';
  }
  btnPrac.addEventListener('click', function () {
    st.prac = !st.prac; st.playing = false; syncPrac();
    go(st.h, st.s, false);
  });
  var VERBO = { fill: 'para escribir', pick: 'para elegir', check: 'para marcar', sign: 'para firmar', click: 'para pulsar' };
  async function practice(tok, p, c, loaded) {
    var ops = loaded.ops.length ? loaded.ops : (p.a || []).map(function (a) { return { kind: a[0], m: markOf(c, a[1]), items: [] }; });
    try {
      for (var i = 0; i < ops.length; i++) {
        var op = ops[i];
        if (!visible(c, op.m)) continue;
        [].forEach.call(ov.querySelectorAll('.box'), function (b) { b.classList.remove('act', 'toca'); b.classList.remove('show'); });
        var box = boxFor(c, op.m.n), pt = pointOf(op.m, op.kind);
        box.classList.add('show', 'act', 'toca');
        hint.textContent = op.kind === 'look' ? 'Mira el ' + op.m.n + ' y haz clic para seguir' : 'Te toca: haz clic en el ' + op.m.n + ' ' + VERBO[op.kind];
        await new Promise(function (res, rej) {
          box.onclick = function () { if (tok === st.tok) res(); else rej('cancel'); };
        });
        box.onclick = null;
        box.classList.remove('toca');
        moveCursor(pt, 120);
        ripple(pt);
        for (var k = 0; k < op.items.length; k++) {
          var it = op.items[k];
          if (op.kind === 'fill') await typeInto(it, 900 / op.items.length, tok);
          else if (op.kind === 'pick') it.e.selectedIndex = it.v;
          else if (op.kind === 'check') it.e.checked = true;
          else it.e.style.clipPath = 'none';
        }
        await wait(op.kind === 'look' ? 150 : 450, tok);
      }
      st.stepDone = true;
      var h = HIST[st.h];
      if (st.s >= h.pasos.length - 1) { hint.textContent = '¡Listo! Terminaste la historia.'; badge.classList.add('show'); }
      else next();
    } catch (e) { if (e !== 'cancel') throw e; }
  }

  // ---------- arranque ----------
  try { var sv = +localStorage.getItem('sim-speed'); if (sv >= 1 && sv <= 10) st.speed = sv; } catch (e) {}
  speedIn.value = st.speed;
  speedOut.textContent = st.speed + ' s';
  var m = /^#(h\d+)(?:\/(\d+))?/.exec(location.hash), hi = 0, si = 0;
  if (m) {
    HIST.forEach(function (h, i) { if (h.id === m[1]) hi = i; });
    si = Math.max(0, Math.min((+m[2] || 1) - 1, HIST[hi].pasos.length - 1));
  }
  if (HIST.length) go(hi, si, false);
  window.addEventListener('hashchange', function () {
    var mm = /^#(h\d+)(?:\/(\d+))?/.exec(location.hash);
    if (!mm) return;
    HIST.forEach(function (h, i) { if (h.id === mm[1] && (i !== st.h || (+mm[2] || 1) - 1 !== st.s)) go(i, Math.max(0, (+mm[2] || 1) - 1), false); });
  });
})();
