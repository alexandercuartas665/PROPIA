/* Manual de PROPIA: arma cada captura real (iframe a tamano de la app, escalado)
   con sus marcas numeradas, el visor ampliado, el filtro de casos y el indice activo. */
(function () {
  'use strict';
  // Abierto con doble clic (file://) no se puede leer capturas/*.html; el paquete trae capturas/*.js
  // (window.__CAPHTML[nombre] = html) y la captura va por srcdoc. Por http se usa el .html.
  var VER = ((document.currentScript || {}).src || '').match(/\?v=\d+/) || '';
  function setCapSrc(ifr, name) {
    if (location.protocol !== 'file:') { ifr.src = 'capturas/' + name + '.html' + VER; return; }
    var H = window.__CAPHTML = window.__CAPHTML || {};
    var put = function () { if (H[name]) ifr.srcdoc = H[name].replace(/\.\.\/(css|img)\//g, '$1/'); };
    if (H[name]) { put(); return; }
    var s = document.createElement('script');
    s.src = 'capturas/' + name + '.js';
    s.onload = put;
    document.head.appendChild(s);
  }
  var CAPS = window.CAPTURAS || {};

  function frameFor(name, only) {
    var c = CAPS[name];
    if (!c) return null;
    var frame = document.createElement('div');
    frame.className = 'cap-frame';
    var stage = document.createElement('div');
    stage.className = 'cap-stage';
    stage.style.width = c.w + 'px';
    stage.style.height = c.h + 'px';
    var ifr = document.createElement('iframe');
    ifr.addEventListener('load', function () {
      var d = null;
      try { d = ifr.contentDocument; } catch (e) { d = null; }
      if (d) [].forEach.call(d.querySelectorAll('[data-st],[data-sl]'), function (e) { e.scrollTop = +e.getAttribute('data-st') || 0; e.scrollLeft = +e.getAttribute('data-sl') || 0; });
    });
    // Se carga solo al acercarse: el manual tiene mas de 150 pantallas.
    if ('IntersectionObserver' in window) {
      new IntersectionObserver(function (es, o) {
        if (es.some(function (x) { return x.isIntersecting; })) { o.disconnect(); setCapSrc(ifr, name); }
      }, { rootMargin: '1200px 0px' }).observe(stage);
    } else setCapSrc(ifr, name);
    ifr.width = c.w;
    ifr.height = c.h;
    ifr.loading = 'lazy';
    ifr.tabIndex = -1;
    ifr.title = 'Captura ' + name;
    ifr.setAttribute('scrolling', 'no');
    ifr.setAttribute('aria-hidden', 'true');
    stage.appendChild(ifr);
    c.marks.forEach(function (m) {
      if (only && only.indexOf(m.n) < 0) return;
      if (m.y > c.h - 4 || m.y + m.h < 4 || m.x > c.w - 4 || m.w < 2) return; // fuera de la vista
      var b = document.createElement('div');
      b.className = 'cap-box';
      b.setAttribute('data-n', m.n);
      var x = Math.max(m.x - 4, 2), y = Math.max(m.y - 4, 2);
      b.style.left = x + 'px';
      b.style.top = y + 'px';
      b.style.width = Math.min(m.w + 8, c.w - x - 2) + 'px';
      b.style.height = Math.min(m.h + 8, c.h - y - 2) + 'px';
      var n = document.createElement('b');
      n.textContent = m.n;
      if (y < 14) n.style.top = '2px';
      if (x < 14) n.style.left = '2px';
      b.appendChild(n);
      stage.appendChild(b);
    });
    frame.appendChild(stage);
    frame._fit = function (width) {
      var s = (width || frame.clientWidth) / c.w;
      stage.style.transform = 'scale(' + s + ')';
      frame.style.height = Math.round(c.h * s) + 'px';
    };
    return frame;
  }

  function parseOnly(fig) {
    var v = fig.getAttribute('data-marks');
    return v ? v.split(',').map(function (s) { return parseInt(s, 10); }) : null;
  }

  var frames = [];
  document.querySelectorAll('figure.cap').forEach(function (fig) {
    var name = fig.getAttribute('data-cap');
    var frame = frameFor(name, parseOnly(fig));
    if (!frame) { fig.classList.add('miss'); return; }
    fig.insertBefore(frame, fig.firstChild);
    frames.push(frame);
    frame.addEventListener('click', function () { openZoom(name, parseOnly(fig)); });
    fig.querySelectorAll('ul.leg li[data-n]').forEach(function (li) {
      var n = li.getAttribute('data-n');
      // el li es flex: el texto va en un solo hijo para que los enlaces no queden separados por el gap
      var txt = document.createElement('span');
      while (li.firstChild) txt.appendChild(li.firstChild);
      li.appendChild(txt);
      var mk = document.createElement('span');
      mk.className = 'm';
      mk.textContent = n;
      li.insertBefore(mk, li.firstChild);
      li.addEventListener('mouseenter', function () { toggle(frame, n, true); });
      li.addEventListener('mouseleave', function () { toggle(frame, n, false); });
    });
  });
  function toggle(frame, n, on) {
    frame.querySelectorAll('.cap-box[data-n="' + n + '"]').forEach(function (b) { b.classList.toggle('hl', on); });
  }
  function fitAll() { frames.forEach(function (f) { f._fit(); }); }
  window.addEventListener('resize', fitAll);
  fitAll();

  // Visor ampliado
  var zoom = document.createElement('div');
  zoom.className = 'zoom';
  zoom.innerHTML = '<div class="zoom-in"><button class="zoom-x" type="button" aria-label="Cerrar">&times;</button></div>';
  document.body.appendChild(zoom);
  var zin = zoom.firstChild;
  function closeZoom() {
    zoom.classList.remove('open');
    var f = zin.querySelector('.cap-frame');
    if (f) f.remove();
  }
  function openZoom(name, only) {
    closeZoom();
    var c = CAPS[name];
    var f = frameFor(name, only);
    var w = Math.min(window.innerWidth - 60, c.w, (window.innerHeight - 60) * c.w / c.h);
    f.style.width = w + 'px';
    zin.appendChild(f);
    f._fit(w);
    f.addEventListener('click', closeZoom);
    zoom.classList.add('open');
  }
  zoom.addEventListener('click', function (e) { if (e.target === zoom || e.target.className === 'zoom-x') closeZoom(); });
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeZoom(); });

  // Filtro de casos (texto + perfil)
  var q = document.getElementById('q');
  var tipo = 'todos';
  function norm(s) { return s.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, ''); }
  function applyFilter() {
    var t = norm(q ? q.value : '');
    document.querySelectorAll('article.cu').forEach(function (cu) {
      var eq = cu.getAttribute('data-perfil') || '';
      var okT = tipo === 'todos' || eq.indexOf(tipo) >= 0;
      var okQ = !t || norm(cu.textContent).indexOf(t) >= 0;
      var show = okT && okQ;
      cu.classList.toggle('hide', !show);
      var a = document.querySelector('.nav a[href="#' + cu.id + '"]');
      if (a) a.classList.toggle('hide', !show);
    });
    fitAll();
  }
  if (q) q.addEventListener('input', applyFilter);
  document.querySelectorAll('.nav-filters button').forEach(function (b) {
    b.addEventListener('click', function () {
      document.querySelectorAll('.nav-filters button').forEach(function (x) { x.classList.remove('on'); });
      b.classList.add('on');
      tipo = b.getAttribute('data-filtro');
      applyFilter();
    });
  });

  // Indice activo segun el scroll
  var links = {};
  document.querySelectorAll('.nav a[href^="#"]').forEach(function (a) { links[a.getAttribute('href').slice(1)] = a; });
  if ('IntersectionObserver' in window) {
    var io = new IntersectionObserver(function (entries) {
      entries.forEach(function (en) {
        if (!en.isIntersecting) return;
        Object.keys(links).forEach(function (k) { links[k].classList.remove('on'); });
        var a = links[en.target.id];
        if (a) a.classList.add('on');
      });
    }, { rootMargin: '-10% 0px -80% 0px' });
    document.querySelectorAll('section.block[id], article.cu[id]').forEach(function (s) { io.observe(s); });
  }
  // Las pantallas cambian la altura de la pagina despues de que el navegador salto al enlace: se repite el salto.
  function saltar() {
    var d = location.hash && document.getElementById(location.hash.slice(1));
    if (d) d.scrollIntoView({ block: 'start', behavior: 'instant' });
  }
  saltar();
  window.addEventListener('load', function () { fitAll(); saltar(); });
})();
