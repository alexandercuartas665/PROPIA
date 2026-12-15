/* Auditoria de un simulador (2026-12-14): por cada paso cuenta los campos que diligencia cada marca.
   Uso: en la pagina simulador.html, ejecutar y esperar window.__AUD. Solo lectura. */
(async function () {
  var C = window.CAPTURAS, H = window.HISTORIAS, out = [];
  function inR(r, m) { return r.width > 0 && r.left >= m.x - 2 && r.right <= m.x + m.w + 2 && r.top >= m.y - 2 && r.bottom <= m.y + m.h + 2; }
  function cuenta(doc, kind, m) {
    var sel = kind === 'fill' ? 'input:not([type=checkbox]):not([type=radio]):not([type=hidden]):not([type=file]),textarea'
      : kind === 'pick' ? 'select,.lbx-trg,[role=combobox]' : kind === 'check' ? 'input[type=checkbox],input[type=radio]' : null;
    if (!sel) return -1;
    return [].filter.call(doc.querySelectorAll(sel), function (e) { return inR(e.getBoundingClientRect(), m) && (kind !== 'fill' || e.value); }).length;
  }
  var ifr = document.createElement('iframe');
  ifr.style.cssText = 'position:fixed;left:-20000px;top:0;border:0';
  document.body.appendChild(ifr);
  for (var hi = 0; hi < H.length; hi++) {
    var h = H[hi];
    for (var si = 0; si < h.pasos.length; si++) {
      var p = h.pasos[si], c = C[p.cap], row = { h: h.id, n: si + 1, t: p.titulo, ops: (p.a || []).length, multi: 0, vacio: 0, campos: 0 };
      if (c) {
        ifr.width = c.w; ifr.height = c.h;
        await new Promise(function (res) { ifr.onload = res; ifr.src = 'capturas/' + p.cap + '.html?aud=1'; setTimeout(res, 4000); });
        var doc = ifr.contentDocument;
        [].forEach.call(doc.querySelectorAll('[data-st],[data-sl]'), function (x) { x.scrollTop = +x.getAttribute('data-st') || 0; x.scrollLeft = +x.getAttribute('data-sl') || 0; });
        (p.a || []).forEach(function (a) {
          var m = c.marks.filter(function (k) { return k.n === a[1]; })[0];
          if (!m) return;
          var n = cuenta(doc, a[0], m);
          if (n < 0) return;
          row.campos += n;
          if (n >= 3) row.multi++;
          if (n === 0) row.vacio++;
        });
      }
      out.push(row);
    }
  }
  ifr.remove();
  window.__AUD = out;
})();
