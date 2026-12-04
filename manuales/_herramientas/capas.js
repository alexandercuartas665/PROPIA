// Auditoria de CAPAS (z-index) de PROPIA: desplegables de la barra superior vs contenido.
// Caso 2026-12-04: el menu del usuario (y la campana) quedaban DEBAJO de la cabecera sticky de la tabla de
// Tareas (z 9-10) porque la barra superior estaba en z 9. Arreglo: barra y menu lateral en z 100.
//
// Uso (javascript_tool del navegador, con sesion iniciada; ~3 s por modulo):
//   1) pegar este archivo completo -> deja window.propiaCapasBarrido
//   2) propiaCapasBarrido()            -> lanza el barrido en segundo plano
//   3) leer window.__capas             -> { fin, out: ['/ruta  AHORA: OK  ||  CON Z9: ...', ...] }
// Para cada modulo del menu lateral: hace scroll arriba/mitad/final, abre el menu del usuario y la campana y
// muestrea su rectangulo con elementFromPoint. "AHORA" debe ser OK en todos. "CON Z9" repite la medicion
// con la barra en el z viejo (9) para demostrar que la prueba SI detecta el problema (Tareas falla ahi).
//
// Regla de capas: lo FIJO del contenido (sticky de tablas, FAB, barras) va por DEBAJO de la barra (z < 100);
// modales, fondos oscuros y popovers flotantes van por ENCIMA (z >= 200).
(function () {
  var sl = function (ms) { return new Promise(function (s) { setTimeout(s, ms); }); };
  function campana() {
    return Array.prototype.find.call(document.querySelectorAll('.app-header-end button'),
      function (b) { return /Notificaciones/i.test(b.title || ''); });
  }
  var PANELES = [
    { nombre: 'usuario', abrir: function () { document.querySelector('.um-trigger').click(); }, sel: '.um-pop',
      cerrar: function () { document.querySelector('.um-trigger').click(); } },
    { nombre: 'campana', abrir: function () { campana().click(); }, sel: '.ht-panel',
      cerrar: function () { var b = document.querySelector('.ht-backdrop'); if (b) b.click(); } }
  ];
  function muestra(sel) {
    var dd = document.querySelector(sel); if (!dd) return null;
    var r = dd.getBoundingClientRect(), t = 0, u = {};
    for (var y = r.top + 3; y < r.bottom - 2; y += 8) for (var x = r.left + 3; x < r.right - 2; x += 14) {
      var e = document.elementFromPoint(x, y);
      if (e && !dd.contains(e) && !/um-clickaway|ht-backdrop/.test(String(e.className))) {
        t++; var k = String(e.className).split(' ')[0] || e.tagName; u[k] = (u[k] || 0) + 1;
      }
    }
    return t ? Object.keys(u).slice(0, 3).join(',') : 0;
  }
  async function caso(z9) {
    var res = [], max = document.scrollingElement.scrollHeight - innerHeight;
    for (var f of [0, 0.5, 1]) {
      window.scrollTo({ top: Math.max(0, max * f), behavior: 'instant' }); await sl(120);
      for (var p of PANELES) {
        p.abrir(); await sl(300);
        var h = document.querySelector('.app-header');
        if (z9) h.style.setProperty('z-index', '9', 'important');
        var m = muestra(p.sel);
        h.style.removeProperty('z-index');
        if (m === null) res.push(p.nombre + ': no abrio'); else if (m) res.push(p.nombre + '@' + (scrollY | 0) + ': ' + m);
        p.cerrar(); await sl(150);
      }
    }
    return res.length ? res.join(' | ') : 'OK';
  }
  window.propiaCapasBarrido = function (rutas) {
    rutas = rutas || Array.from(new Set(Array.prototype.map.call(document.querySelectorAll('.app-menubar-tabs a[href]'),
      function (a) { return a.getAttribute('href'); }).filter(function (h) { return h && h[0] === '/' && h.length > 1; })));
    window.__capas = { fin: false, out: [] };
    (async function () {
      for (var r of rutas) {
        Blazor.navigateTo(r); await sl(2500);
        var ahora = await caso(false), antes = await caso(true);
        window.__capas.out.push(r + '  AHORA: ' + ahora + '  ||  CON Z9: ' + antes);
      }
      window.__capas.fin = true;
    })();
    return rutas.length + ' rutas';
  };
})();
