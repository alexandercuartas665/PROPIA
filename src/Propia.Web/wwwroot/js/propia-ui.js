// =============================================================================
// PROPIA UI - control del theme (claro/oscuro) y sidebar.
// Inspirado en la plantilla NexLink (assets/js/main.js + appSettings.js).
// Persistencia: localStorage como cache + endpoint /api/preferences/theme
// para sincronizar entre dispositivos del mismo usuario.
// =============================================================================

(function () {
    'use strict';

    // Reproductor de audio simple para los adjuntos de la Actividad (PQRSD): toca/pausa 1 audio a la vez.
    var _propiaAudio = null;
    window.propiaPlayAudio = function (url) {
        try {
            if (_propiaAudio && !_propiaAudio.paused) { _propiaAudio.pause(); return; }
            _propiaAudio = new Audio(url);
            _propiaAudio.play().catch(function () {});
        } catch (e) {}
    };

    var docEl = document.documentElement;
    var STORAGE_KEY = 'propia_theme';

    // ---------- Theme ----------

    // Preferencia del usuario: 'auto' | 'light' | 'dark'. 'auto' sigue al SO (opcion explicita);
    // sin preferencia guardada -> 'light' (NO se hereda el SO por defecto).
    function getStoredPref() {
        try {
            var s = localStorage.getItem(STORAGE_KEY);
            return (s === 'dark' || s === 'light' || s === 'auto') ? s : 'light';
        } catch (e) { return 'light'; }
    }

    function systemTheme() {
        return (window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches) ? 'dark' : 'light';
    }

    // Resuelve la preferencia a un tema concreto (lo que se pinta).
    function resolvePref(pref) {
        return pref === 'auto' ? systemTheme() : (pref === 'dark' ? 'dark' : 'light');
    }

    // D-01: persiste la preferencia en localStorage + COOKIE (para que el HTML del servidor ya salga
    // con el tema correcto y no haya flash claro->oscuro en cargas completas).
    function setStoredTheme(pref) {
        try { localStorage.setItem(STORAGE_KEY, pref); } catch (e) { /* ignore */ }
        try { document.cookie = 'propia_theme=' + pref + '; path=/; max-age=31536000; SameSite=Lax'; } catch (e) { /* ignore */ }
    }

    // Compat: getPreferredTheme devuelve el tema RESUELTO (claro/oscuro).
    function getPreferredTheme() { return resolvePref(getStoredPref()); }

    function applyTheme(theme) {
        docEl.setAttribute('data-bs-theme', theme);
        var btns = document.querySelectorAll('.theme-btn');
        for (var i = 0; i < btns.length; i++) {
            if (theme === 'dark') btns[i].classList.add('active');
            else btns[i].classList.remove('active');
        }
    }

    // Si la preferencia es 'auto', re-aplicar cuando cambie el tema del SO.
    try {
        var mq = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)');
        if (mq && mq.addEventListener) {
            mq.addEventListener('change', function () {
                if (getStoredPref() === 'auto') applyTheme(systemTheme());
            });
        }
    } catch (e) { /* ignore */ }

    // Persistencia en backend (si hay sesion). No bloqueante - localStorage es el cache local.
    function persistThemeServer(theme) {
        try {
            var jwt = sessionStorage.getItem('propia_jwt');
            if (!jwt) return;
            // El Web tiene IHttpClientFactory hacia propia-api, pero desde JS hacemos fetch directo
            // a la API. La URL la inferimos del meta "propia:api-base" si existe, sino llamamos
            // al mismo origen y dejamos que el proxy resuelva.
            var meta = document.querySelector('meta[name="propia-api-base"]');
            var base = meta ? meta.getAttribute('content') : '';
            var url = (base || '') + '/api/preferencias/ui-theme';
            fetch(url, {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + jwt },
                body: JSON.stringify({ theme: theme })
            }).catch(function () { /* ignorar - localStorage es el fallback */ });
        } catch (e) { /* ignorar */ }
    }

    // Sincronizar desde backend al cargar (si hay sesion)
    function pullThemeFromServer() {
        try {
            var jwt = sessionStorage.getItem('propia_jwt');
            if (!jwt) return;
            var meta = document.querySelector('meta[name="propia-api-base"]');
            var base = meta ? meta.getAttribute('content') : '';
            // Si en este dispositivo la preferencia es 'auto', se respeta (no se pisa con el server).
            if (getStoredPref() === 'auto') return;
            var url = (base || '') + '/api/preferencias/ui-theme';
            fetch(url, { headers: { 'Authorization': 'Bearer ' + jwt } })
                .then(function (r) { return r.ok ? r.json() : null; })
                .then(function (data) {
                    if (data && (data.theme === 'light' || data.theme === 'dark')) {
                        applyTheme(data.theme);
                        setStoredTheme(data.theme);
                    }
                })
                .catch(function () { /* ignorar */ });
        } catch (e) { /* ignorar */ }
    }

    // API expuesta a Blazor: leer/setear/togglear el theme
    window.propiaUI = window.propiaUI || {};
    window.propiaUI.getTheme = function () {
        return docEl.getAttribute('data-bs-theme') || getPreferredTheme();
    };
    // Devuelve la PREFERENCIA (auto/light/dark) para la UI del toggle.
    window.propiaUI.getThemePref = function () { return getStoredPref(); };

    // Ola D (TB-02, 2026-12-12): el selector de copropiedad (isla de la barra) se registra aqui y el menu de
    // usuario lo abre en tablet/celular, donde el pill de la barra no se muestra.
    var selectorCopropiedad = null;
    window.propiaUI.registrarSelectorCopropiedad = function (ref) { selectorCopropiedad = ref; };
    window.propiaUI.abrirSelectorCopropiedad = function () {
        if (selectorCopropiedad) { selectorCopropiedad.invokeMethodAsync('AbrirDesdeMenu'); }
    };
    // setTheme acepta 'auto' | 'light' | 'dark'. Persiste al servidor solo el tema explicito
    // (el endpoint valida light/dark); 'auto' es una eleccion local del dispositivo.
    window.propiaUI.setTheme = function (pref) {
        if (pref !== 'dark' && pref !== 'light' && pref !== 'auto') return;
        setStoredTheme(pref);
        applyTheme(resolvePref(pref));
        if (pref === 'light' || pref === 'dark') persistThemeServer(pref);
        return pref;
    };
    window.propiaUI.toggleTheme = function () {
        // Alterna claro/oscuro tomando el tema RESUELTO actual como base.
        var next = getPreferredTheme() === 'dark' ? 'light' : 'dark';
        window.propiaUI.setTheme(next);
        return next;
    };
    // Cicla la preferencia: Automatico -> Claro -> Oscuro -> Automatico.
    window.propiaUI.cycleTheme = function () {
        var order = ['auto', 'light', 'dark'];
        var idx = order.indexOf(getStoredPref());
        var next = order[(idx + 1) % order.length];
        window.propiaUI.setTheme(next);
        return next;
    };
    window.propiaUI.syncThemeFromServer = pullThemeFromServer;

    // Ancla un menu flotante (position:fixed) al boton indicado, escapando del overflow de la tabla
    // (mismo problema que SelectorPersona Flotante). Flip arriba si no cabe abajo; clamp al viewport.
    window.propiaUI.anchorFloatMenu = function (btnSel, menuSel) {
        try {
            var btn = document.querySelector(btnSel), menu = document.querySelector(menuSel);
            if (!btn || !menu) return;
            var b = btn.getBoundingClientRect();
            menu.style.position = 'fixed';
            var mh = menu.offsetHeight || 280, mw = menu.offsetWidth || 210;
            var top = b.bottom + 4, left = b.left;
            if (top + mh > window.innerHeight - 8) top = Math.max(8, b.top - mh - 4);
            if (left + mw > window.innerWidth - 8) left = Math.max(8, window.innerWidth - mw - 8);
            menu.style.top = top + 'px';
            menu.style.left = left + 'px';
        } catch (e) { }
    };

    // Variante para un panel que CRECE despues de abrir (p.ej. CampoDirectorio: buscador y luego resultados): decide
    // arriba/abajo por el alto maximo esperado (altoMax), ancla por bottom cuando abre hacia arriba (crece hacia
    // arriba sin taparse) y limita max-height al espacio disponible.
    window.propiaUI.anchorFloatMenuCrece = function (btnSel, menuSel, altoMax) {
        try {
            var btn = document.querySelector(btnSel), menu = document.querySelector(menuSel);
            if (!btn || !menu) return;
            var b = btn.getBoundingClientRect(), vh = window.innerHeight, vw = window.innerWidth;
            var mw = menu.offsetWidth || 340, abajo = vh - b.bottom - 12, arriba = b.top - 12;
            menu.style.position = 'fixed';
            var left = b.left;
            if (left + mw > vw - 8) left = Math.max(8, vw - mw - 8);
            menu.style.left = left + 'px';
            if (abajo >= (altoMax || 380) || abajo >= arriba) {
                menu.style.bottom = 'auto';
                menu.style.top = (b.bottom + 4) + 'px';
                menu.style.maxHeight = Math.max(160, abajo) + 'px';
            } else {
                menu.style.top = 'auto';
                menu.style.bottom = (vh - b.top + 4) + 'px';
                menu.style.maxHeight = Math.max(160, arriba) + 'px';
            }
            menu.style.overflowY = 'auto';
        } catch (e) { }
    };

    // ---------- Sidebar toggle (mobile/responsive) ----------

    // Aplica el "hueco" que el contenido y el header dejan para el sidebar de columna unica.
    // Se hace con estilos INLINE !important porque la plantilla NexLink trae reglas :has()
    // por-breakpoint (80px entre 1200-1480, etc.) que, en este motor, le ganan de forma anomala
    // a nuestras reglas :has()/planas del <style> del layout. El inline !important gana a todo.
    var SIDEBAR_W = 276;     // debe coincidir con --app-menubar-tabs del MainLayout
    var SIDEBAR_MINI = 72;   // riel de iconos en modo mini (debe coincidir con --pnav-w mini)
    function syncSidebarLayout() {
        try {
            var mode = docEl.getAttribute('data-app-sidebar');
            var mobile = window.innerWidth < 1200;
            var off = mobile ? '0px' : (mode === 'mini' ? (SIDEBAR_MINI + 'px') : (SIDEBAR_W + 'px'));
            var w = document.querySelector('.app-wrapper');
            var h = document.querySelector('.app-header');
            if (w) w.style.setProperty('margin-left', off, 'important');
            if (h) h.style.setProperty('padding-left', off, 'important');
        } catch (e) { }
    }

    // Re-aplica el estado guardado del sidebar (mini/full) al <html>. Idempotente: se llama en
    // cada rebind (incluido tras navegacion enhanced de Blazor) para no quedar desincronizado.
    function restoreSidebar() {
        try {
            var toggler = document.querySelector('.app-toggler');
            var saved = localStorage.getItem('propia_sidebar_mode');
            if (saved === 'mini' && window.innerWidth >= 1200) {
                docEl.setAttribute('data-app-sidebar', 'mini');
                if (toggler) toggler.classList.add('active');
            } else {
                docEl.setAttribute('data-app-sidebar', 'full');
                if (toggler) toggler.classList.remove('active');
            }
        } catch (e) { }
        syncSidebarLayout();
    }

    var _sidebarDelegated = false;
    // Toggle del sidebar via DELEGACION en document: un unico listener global que sobrevive a
    // cualquier reemplazo del DOM (navegacion enhanced de Blazor) y NO se puede duplicar. Esto
    // evita que el boton "abrir menu" se "congele" tras entrar a un modulo.
    function bindSidebarToggle() {
        if (_sidebarDelegated) return;
        _sidebarDelegated = true;
        document.addEventListener('click', function (e) {
            var toggler = e.target.closest ? e.target.closest('.app-toggler') : null;
            if (!toggler) return;
            e.preventDefault();
            var menubar = document.querySelector('.app-menubar-tabs');
            if (window.innerWidth >= 1200) {
                // Desktop: oculta/muestra todo el sidebar (modo "mini" = fuera de pantalla)
                var current = docEl.getAttribute('data-app-sidebar');
                var next = current === 'mini' ? 'full' : 'mini';
                docEl.setAttribute('data-app-sidebar', next);
                toggler.classList.toggle('active', next === 'mini');
                try { localStorage.setItem('propia_sidebar_mode', next); } catch (e2) { }
                syncSidebarLayout();
            } else {
                // Mobile/tablet: muestra/oculta el cajon
                if (menubar) menubar.classList.toggle('open');
                toggler.classList.toggle('active');
            }
        });
        // Reajustar el hueco del contenido cuando cambia el ancho de ventana (cruces de breakpoint).
        window.addEventListener('resize', function () { syncSidebarLayout(); });
    }

    var _searchHotkeyBound = false;
    // Atajo Cmd/Ctrl+K -> abre el buscador global del topbar (clic sobre [data-propia-search]).
    // Delegado en document e idempotente (sobrevive a la navegacion enhanced de Blazor).
    function bindSearchHotkey() {
        if (_searchHotkeyBound) return;
        _searchHotkeyBound = true;
        document.addEventListener('keydown', function (e) {
            var k = (e.key || '').toLowerCase();
            if (k === 'k' && (e.metaKey || e.ctrlKey)) {
                var trigger = document.querySelector('[data-propia-search]');
                if (trigger) { e.preventDefault(); trigger.click(); }
            }
        });
    }

    function bindThemeButtons() {
        var btns = document.querySelectorAll('.theme-btn');
        for (var i = 0; i < btns.length; i++) {
            if (btns[i].dataset.bound === '1') continue;
            btns[i].dataset.bound = '1';
            btns[i].addEventListener('click', function (e) {
                e.preventDefault();
                window.propiaUI.toggleTheme();
            });
        }
    }

    // ---------- Tabs del rail (sin Bootstrap) ----------
    // Click en .app-navbar-tabs .menu-link cambia tab-pane activo.

    function bindRailTabs() {
        // BUG FIX (validacion MCP 16/05/2026): el comportamiento previo guardaba el ultimo
        // tab clickeado en sessionStorage.propia_rail_tab y lo RESTAURABA en cada carga,
        // sobrescribiendo el tab activo que el server-side pone via URL en NavMenu.razor.
        // Ahora el server-side gobierna: la URL determina el tab activo. El click en el
        // rail solo permite "preview" visual de otro grupo sin navegar (el usuario clickea
        // un NavLink del panel para navegar realmente, y el tab se reajusta segun la URL
        // resultante en el siguiente render). Limpiamos cualquier valor previo para no
        // dejar la regresion latente.
        try { sessionStorage.removeItem('propia_rail_tab'); } catch (e) { }

        var links = document.querySelectorAll('.app-navbar-tabs .menu-link[data-tab-target]');
        for (var i = 0; i < links.length; i++) {
            if (links[i].dataset.bound === '1') continue;
            links[i].dataset.bound = '1';
            links[i].addEventListener('click', function (e) {
                e.preventDefault();
                var target = this.getAttribute('data-tab-target');
                if (!target) return;
                var prevActiveLink = document.querySelector('.app-navbar-tabs .menu-link.active');
                if (prevActiveLink) prevActiveLink.classList.remove('active');
                this.classList.add('active');
                var panes = document.querySelectorAll('.tab-content .tab-pane');
                for (var j = 0; j < panes.length; j++) {
                    panes[j].classList.remove('show');
                    panes[j].classList.remove('active');
                }
                var pane = document.getElementById(target);
                if (pane) {
                    pane.classList.add('show');
                    pane.classList.add('active');
                }
                // No persistimos en sessionStorage: la siguiente navegacion debe usar
                // la URL como fuente de verdad (NavMenu.razor ResolveTab(Nav.Uri)).
            });
        }
    }

    // ---------- Inicializacion ----------

    function init() {
        applyTheme(getPreferredTheme());
        bindSidebarToggle();
        bindSearchHotkey();
        restoreSidebar();
        bindThemeButtons();
        bindRailTabs();
        syncAuthCta();
        bindLogout();
        pullThemeFromServer();  // si hay sesion, sincroniza desde backend (override local)
    }

    // Aplicar theme ASAP (antes de DOMContentLoaded para evitar flash)
    applyTheme(getPreferredTheme());

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }

    // Blazor "enhanced navigation" reemplaza el body sin recargar la pagina y NO dispara
    // DOMContentLoaded. Por eso el header (CTA Ingresar/Salir) y el sidebar quedaban
    // desincronizados tras cada navegacion (se veia "Ingresar" como si se deslogueara).
    // Re-sincronizamos en cada enhancedload.
    document.addEventListener('enhancedload', function () {
        try { window.propiaUI.rebind(); } catch (e) { }
    });

    // Sincroniza el CTA del header (Ingresar vs nombre copropiedad + Salir) con el
    // estado de sesion en sessionStorage. Es JS puro porque MainLayout es SSR puro
    // y no hidrata interactivamente con Blazor.
    function syncAuthCta() {
        try {
            var jwt = sessionStorage.getItem('propia_jwt');
            var nombre = sessionStorage.getItem('propia_copropiedad_nombre') || '';
            // Sincronizamos el data attribute global asi el CSS pre-resuelve el CTA
            // incluso en navegaciones SPA donde el script inline solo corre una vez.
            try { document.documentElement.setAttribute('data-propia-auth', jwt ? 'in' : 'out'); } catch (e) { }
            var cta = document.querySelector('[data-propia-cta]');
            if (!cta) return;
            var login = cta.querySelector('[data-propia-cta-login]');
            var logout = cta.querySelector('[data-propia-cta-logout]');
            var copropiedadEl = cta.querySelector('[data-propia-cta-copropiedad]');
            var copropiedadNombre = cta.querySelector('[data-propia-cta-copropiedad-nombre]');
            if (jwt) {
                if (login) login.style.display = 'none';
                if (logout) logout.style.display = '';
                if (copropiedadEl) {
                    copropiedadEl.style.display = nombre ? '' : 'none';
                    if (copropiedadNombre && nombre) copropiedadNombre.textContent = nombre;
                }
            } else {
                if (login) login.style.display = '';
                if (logout) logout.style.display = 'none';
                if (copropiedadEl) copropiedadEl.style.display = 'none';
            }
        } catch (e) { /* sin sessionStorage = solo CTA Ingresar */ }
    }

    function bindLogout() {
        var btn = document.querySelector('[data-propia-cta-logout]');
        if (!btn || btn._propiaLogoutBound) return;
        btn._propiaLogoutBound = true;
        btn.addEventListener('click', function (e) {
            e.preventDefault();
            try {
                if (window.propiaAuth && window.propiaAuth.clear) {
                    window.propiaAuth.clear();
                } else {
                    sessionStorage.removeItem('propia_jwt');
                    sessionStorage.removeItem('propia_tenant_id');
                    sessionStorage.removeItem('propia_copropiedad_nombre');
                    localStorage.removeItem('propia_jwt');
                    localStorage.removeItem('propia_tenant_id');
                    localStorage.removeItem('propia_copropiedad_nombre');
                }
            } catch (err) { }
            window.location.href = '/login';
        });
    }

    // Blazor: cada vez que se renderiza una pagina (Server-side interactive)
    // los bindings deben re-aplicarse porque algunos elementos pueden recrearse.
    window.propiaUI.rebind = function () {
        bindSidebarToggle();
        bindSearchHotkey();
        restoreSidebar();
        bindThemeButtons();
        bindRailTabs();
        syncAuthCta();
        bindLogout();
    };

    // Expuesto para que login.razor lo llame justo despues de setItem('propia_jwt').
    window.propiaUI.refreshAuthCta = syncAuthCta;

    // Toolbar de formato (estilo WhatsApp) para textareas: envuelve la seleccion con
    // los marcadores (before/after), o los inserta en el cursor si no hay seleccion.
    // Luego dispara 'input' para que el @bind de Blazor capture el nuevo valor.
    window.propiaUI.wrapField = function (id, before, after) {
        var el = document.getElementById(id);
        if (!el) return;
        var start = el.selectionStart, end = el.selectionEnd, v = el.value;
        var sel = v.substring(start, end);
        var ins = before + (sel || '') + (after || '');
        el.value = v.substring(0, start) + ins + v.substring(end);
        var pos = sel ? start + ins.length : start + before.length;
        el.focus();
        try { el.setSelectionRange(pos, pos); } catch (e) { }
        el.dispatchEvent(new Event('input', { bubbles: true }));
    };

    // Enfoca el primer elemento que coincida con el selector. Lo usan las filas de alta
    // inline que se recrean con @key tras crear (Blazor pierde el foco al recrear el DOM).
    window.propiaUI.focusBySelector = function (selector) {
        try { var el = document.querySelector(selector); if (el) el.focus(); } catch (e) { }
    };

    // Scrollea un contenedor (por selector) hasta el fondo. Lo usa el chat de actividad de Tareas
    // para dejar visible el ultimo mensaje al abrir la tarjeta o tras enviar/adjuntar.
    // Reintenta unas veces porque el contenido (imagenes/PDF embebidos) cambia de alto al cargar
    // asincronicamente, y un unico scroll quedaria a mitad.
    window.propiaUI.scrollBottom = function (selector) {
        var delays = [0, 60, 180, 400, 800];
        delays.forEach(function (d) {
            setTimeout(function () {
                try { var el = document.querySelector(selector); if (el) el.scrollTop = el.scrollHeight; } catch (e) { }
            }, d);
        });
    };

    // Paty (asistente de IA): marca el body mientras el panel esta abierto (el modal de Tareas se corre a la
    // izquierda para quedar lado a lado) y cierra el panel con Esc avisando al componente .NET.
    window.propiaUI.bodyClase = function (clase, on) {
        try { document.body.classList.toggle(clase, !!on); } catch (e) { }
    };
    var _patyEsc = null;
    window.propiaUI.patyEsc = function (dotnet) {
        if (_patyEsc) document.removeEventListener('keydown', _patyEsc);
        _patyEsc = null;
        if (!dotnet) return;
        _patyEsc = function (e) {
            if (e.key === 'Escape' && document.body.classList.contains('paty-open')) {
                try { dotnet.invokeMethodAsync('CerrarDesdeJs'); } catch (x) { }
            }
        };
        document.addEventListener('keydown', _patyEsc);
    };

    // Visor de PDF del explorador de folders: convierte el data: URI que entrega el API en un blob: local
    // (la CSP solo deja enmarcar 'self' y blob:; un data: URI en un iframe sale "contenido bloqueado").
    // Mantiene UN blob vivo: cada llamada libera el anterior; con null solo libera.
    var _visorBlob = null;
    window.propiaUI.visorBlobUrl = function (dataUri) {
        if (_visorBlob) { try { URL.revokeObjectURL(_visorBlob); } catch (e) { } _visorBlob = null; }
        if (!dataUri) return null;
        var coma = dataUri.indexOf(',');
        var mime = (dataUri.substring(5, coma).split(';')[0]) || 'application/pdf';
        var bin = atob(dataUri.substring(coma + 1));
        var bytes = new Uint8Array(bin.length);
        for (var i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
        _visorBlob = URL.createObjectURL(new Blob([bytes], { type: mime }));
        return _visorBlob;
    };

    // Helper para descargar bytes desde base64 (modulo 2.15 Documentos).
    window.propiaUI.downloadBase64 = function (filename, mime, base64) {
        var byteCharacters = atob(base64);
        var byteNumbers = new Array(byteCharacters.length);
        for (var i = 0; i < byteCharacters.length; i++) {
            byteNumbers[i] = byteCharacters.charCodeAt(i);
        }
        var byteArray = new Uint8Array(byteNumbers);
        var blob = new Blob([byteArray], { type: mime || 'application/octet-stream' });
        var url = URL.createObjectURL(blob);
        var a = document.createElement('a');
        a.href = url;
        a.download = filename || 'documento';
        document.body.appendChild(a);
        a.click();
        setTimeout(function () { URL.revokeObjectURL(url); document.body.removeChild(a); }, 100);
    };

    // -------------------------------------------------------------------------
    // Redimensionar columnas de la vista tabla (grids CSS por fila, como la maqueta).
    // El handle del header llama a start(): mide el ancho actual de la celda (por data-clave),
    // arrastra una guia vertical y, al soltar, devuelve el ancho final a .NET (OnColResize), que
    // fija grid-template-columns de TODAS las filas. Doble clic = autoajustar (ancho 0 -> default).
    // -------------------------------------------------------------------------
    window.propiaTablaResize = {
        // Ancho minimo de una columna al arrastrar (piso por tipo de dato, 2026-11-23). Antes era 70px para
        // todas: una columna de fecha quedaba ilegible ("dd/mm/a"). Orden: data-minw del header (lo pone el
        // modulo cuando conoce el tipo) y, si no, se detecta un input de fecha en la misma franja horizontal
        // de la tabla (fila de alta abierta o celdas editables) -> 150px, lo que ocupa "dd/mm/aaaa" + icono.
        PISO_FECHA: 150,
        pisoDe: function (cell, base) {
            if (!cell) return base;
            var dm = parseInt(cell.getAttribute('data-minw') || '', 10);
            if (dm > 0) return Math.max(base, dm);
            var r = cell.getBoundingClientRect();
            var root = cell.parentElement;
            for (var i = 0; root && i < 8; i++, root = root.parentElement) {
                if (root.getBoundingClientRect().height > r.height * 2.5) break;
            }
            if (!root) return base;
            var fechas = root.querySelectorAll('input[type="date"],input[type="datetime-local"]');
            for (var j = 0; j < fechas.length; j++) {
                var fr = fechas[j].getBoundingClientRect();
                var cx = fr.left + fr.width / 2;
                if (fr.width && cx >= r.left && cx <= r.right) return Math.max(base, window.propiaTablaResize.PISO_FECHA);
            }
            return base;
        },
        start: function (dotnetRef, clave, clientX) {
            var minW = 70;
            // Busca la celda de cabecera por data-clave (agnostico al prefijo de cada tabla). Solo las
            // celdas del header llevan data-clave; se toma la de mayor ancho por si hubiera colisiones.
            var cell = [...document.querySelectorAll('[data-clave="' + CSS.escape(clave) + '"]')]
                .sort((a, b) => b.getBoundingClientRect().width - a.getBoundingClientRect().width)[0] || null;
            var startWidth = cell ? cell.getBoundingClientRect().width : 160;
            minW = window.propiaTablaResize.pisoDe(cell, minW);
            if (cell) cell.setAttribute('draggable', 'false');   // evita que arranque el drag de reordenar
            var line = document.createElement('div');
            line.style.cssText = 'position:fixed;top:0;bottom:0;width:2px;background:var(--propia-brand,#6D4FE3);z-index:6000;pointer-events:none;opacity:.8;';
            line.style.left = clientX + 'px';
            document.body.appendChild(line);
            var prevCursor = document.body.style.cursor, prevSel = document.body.style.userSelect;
            document.body.style.cursor = 'col-resize';
            document.body.style.userSelect = 'none';
            var curW = startWidth, moved = false;
            // start() llega desde .NET DESPUES del mousedown (viaje por SignalR). Con un clic rapido o con
            // latencia, el mouseup ya paso y estos listeners quedarian vivos: el siguiente movimiento
            // cambiaria el ancho y el siguiente clic lo guardaria. Por eso: si el boton ya no esta
            // apretado se cancela sin guardar, y un start() nuevo cancela el anterior.
            if (window.__propiaColResizeAbort) window.__propiaColResizeAbort();
            function fin(guardar) {
                document.removeEventListener('mousemove', mv);
                document.removeEventListener('mouseup', up);
                if (window.__propiaColResizeAbort === abort) window.__propiaColResizeAbort = null;
                if (line.parentNode) line.parentNode.removeChild(line);
                document.body.style.cursor = prevCursor;
                document.body.style.userSelect = prevSel;
                if (cell) setTimeout(function () { cell.setAttribute('draggable', 'true'); }, 0);
                if (guardar) { try { dotnetRef.invokeMethodAsync('OnColResize', clave, Math.round(curW)); } catch (e) { } }
            }
            function abort() { fin(false); }
            function mv(e) {
                if ((e.buttons & 1) === 0) { abort(); return; }
                var minX = clientX - (startWidth - minW);
                var x = Math.max(e.clientX, minX);
                curW = startWidth + (x - clientX);
                if (Math.abs(e.clientX - clientX) >= 2) moved = true;
                line.style.left = x + 'px';
            }
            function up() { fin(moved); }
            window.__propiaColResizeAbort = abort;
            document.addEventListener('mousemove', mv);
            document.addEventListener('mouseup', up);
        },
        // Doble clic en el handle: autoajustar (quita el ancho manual -> vuelve al default).
        reset: function (dotnetRef, clave) {
            try { dotnetRef.invokeMethodAsync('OnColResize', clave, 0); } catch (e) { }
        }
    };

    // -------------------------------------------------------------------------
    // Reordenar columnas por ARRASTRE de puntero (el HTML5 drag nativo es poco fiable
    // en Blazor Server). El header llama a start() en mousedown; si el puntero se mueve
    // > umbral entra en modo arrastre, resalta la columna destino bajo el cursor y, al
    // soltar, devuelve (origen, destino) a .NET (OnColReorder). Un clic sin arrastre NO
    // reordena (deja pasar el @onclick de ordenar); tras un arrastre se traga el click.
    // -------------------------------------------------------------------------
    // Reorden de columnas por arrastre (compartido por las vistas-tabla). Feedback visual estilo pro:
    // columna FANTASMA elevada que sigue el cursor + DROP-LINE vertical en el punto de insercion.
    // La logica de reorden/persistencia no cambia (OnColReorder en el .razor). Solo columnas con
    // [data-clave]: la columna de acciones / "+ Agregar" no lo tiene, asi que nunca es destino.
    window.propiaTablaColReorder = {
        start: function (dotnetRef, srcClave, clientX, clientY) {
            var startX = clientX, startY = clientY, dragging = false, ghost = null, dropline = null;
            var srcCell = (function () { var el = document.elementFromPoint(clientX, clientY); return el ? el.closest('[data-clave]') : null; })();
            var tbl = srcCell ? (srcCell.closest('table') || srcCell.parentElement) : null;
            function cellAt(x, y) { var el = document.elementFromPoint(x, y); return el ? el.closest('[data-clave]') : null; }
            function cleanup() {
                if (ghost) { ghost.remove(); ghost = null; }
                if (dropline) { dropline.remove(); dropline = null; }
                if (srcCell) srcCell.classList.remove('tbl-col-dragging');
            }
            function makeGhost() {
                if (!srcCell) return;
                var r = srcCell.getBoundingClientRect();
                ghost = document.createElement('div');
                ghost.className = 'tbl-col-ghost';
                ghost.textContent = (srcCell.innerText || '').trim();
                ghost.style.minWidth = Math.min(Math.max(r.width, 80), 240) + 'px';
                document.body.appendChild(ghost);
                srcCell.classList.add('tbl-col-dragging');
                dropline = document.createElement('div');
                dropline.className = 'tbl-col-dropline';
                document.body.appendChild(dropline);
            }
            function showDrop(cell, x) {
                if (!dropline || !cell) return;
                var r = cell.getBoundingClientRect();
                var lineX = (x > r.left + r.width / 2) ? r.right : r.left;
                var top = r.top, h = r.height;
                if (tbl) { var tr = tbl.getBoundingClientRect(); top = tr.top; h = Math.min(tr.height, window.innerHeight - tr.top - 4); }
                dropline.style.left = (lineX - 1) + 'px';
                dropline.style.top = top + 'px';
                dropline.style.height = h + 'px';
                dropline.style.display = 'block';
            }
            function hideDrop() { if (dropline) dropline.style.display = 'none'; }
            // start() llega desde .NET DESPUES del mousedown (viaje por SignalR). Con un clic rapido o con
            // latencia, el mouseup ya paso: sin esta guarda los listeners quedaban vivos, el siguiente
            // movimiento se tomaba como arrastre y el siguiente clic "soltaba" la columna en otro lugar.
            // Si el boton ya no esta apretado se cancela sin mover nada; un start() nuevo cancela el anterior.
            if (window.__propiaColReorderAbort) window.__propiaColReorderAbort();
            function abort() {
                document.removeEventListener('mousemove', mv);
                document.removeEventListener('mouseup', up);
                if (window.__propiaColReorderAbort === abort) window.__propiaColReorderAbort = null;
                document.body.style.cursor = '';
                document.body.style.userSelect = '';
                cleanup();
            }
            window.__propiaColReorderAbort = abort;
            function mv(e) {
                if ((e.buttons & 1) === 0) { abort(); return; }
                if (!dragging) {
                    if (Math.abs(e.clientX - startX) < 5 && Math.abs(e.clientY - startY) < 5) return;
                    dragging = true;
                    document.body.style.cursor = 'grabbing';
                    document.body.style.userSelect = 'none';
                    makeGhost();
                }
                if (ghost) { ghost.style.left = (e.clientX + 12) + 'px'; ghost.style.top = (e.clientY + 10) + 'px'; }
                var cell = cellAt(e.clientX, e.clientY);
                var dest = cell && cell.getAttribute('data-clave');
                if (cell && dest && dest !== srcClave) showDrop(cell, e.clientX); else hideDrop();
            }
            function up(e) {
                abort();
                if (dragging) {
                    // traga el click sintetico que sigue al arrastre (no ordenar).
                    var supp = function (ev) { ev.stopPropagation(); ev.preventDefault(); document.removeEventListener('click', supp, true); };
                    document.addEventListener('click', supp, true);
                    setTimeout(function () { document.removeEventListener('click', supp, true); }, 350);
                    var cell = cellAt(e.clientX, e.clientY);
                    var dest = cell && cell.getAttribute('data-clave');
                    if (dest && dest !== srcClave) { try { dotnetRef.invokeMethodAsync('OnColReorder', srcClave, dest); } catch (x) { } }
                }
            }
            document.addEventListener('mousemove', mv);
            document.addEventListener('mouseup', up);
        }
    };

    // -------------------------------------------------------------------------
    // Scroll horizontal superior espejo (vista Lista de Tareas): una barra arriba
    // sincronizada con el scroll real de la tabla, para no tener que bajar hasta
    // el pie para desplazarse cuando hay muchas columnas.
    // -------------------------------------------------------------------------
    window.propiaUI.syncTopScroll = function (topId, innerId, listId) {
        var top = document.getElementById(topId);
        var inner = document.getElementById(innerId);
        var list = document.getElementById(listId);
        if (!top || !inner || !list) return;

        function syncWidth() { inner.style.width = list.scrollWidth + 'px'; }

        if (top.__ptSynced) { syncWidth(); return; }
        top.__ptSynced = true;

        var lock = false;
        top.addEventListener('scroll', function () {
            if (lock) return; lock = true; list.scrollLeft = top.scrollLeft; lock = false;
        });
        list.addEventListener('scroll', function () {
            if (lock) return; lock = true; top.scrollLeft = list.scrollLeft; lock = false;
        });

        syncWidth();
        if (window.ResizeObserver) {
            var ro = new ResizeObserver(function () { syncWidth(); });
            ro.observe(list);
            if (list.firstElementChild) ro.observe(list.firstElementChild);
        }
        window.addEventListener('resize', syncWidth);
    };

    // -------------------------------------------------------------------------
    // Tooltip del rail de iconos (titulo + descripcion de lo que hace el modulo).
    //
    // No se usa el de Bootstrap: su init vive en assets/js/main.js, que esta app no
    // carga, y ademas solo admite texto plano. Tampoco sirve un tooltip CSS dentro
    // del <li>: el rail es un contenedor con scroll (simplebar) y lo recortaria.
    // Por eso el globo se crea UNA vez en el <body> y se posiciona a mano.
    //
    // Delegacion en document: los items del rail los pinta Blazor y se re-renderizan,
    // asi que enganchar un listener a cada uno se perderia en el siguiente render.
    // -------------------------------------------------------------------------
    var tipEl = null;

    function asegurarTip() {
        if (tipEl && document.body.contains(tipEl)) return tipEl;
        tipEl = document.createElement('div');
        tipEl.className = 'propia-railtip';
        tipEl.innerHTML = '<div class="propia-railtip-t"></div><div class="propia-railtip-d"></div>';
        document.body.appendChild(tipEl);
        return tipEl;
    }

    function mostrarTip(target) {
        var titulo = target.getAttribute('data-tip-title');
        if (!titulo) return;
        var el = asegurarTip();
        el.querySelector('.propia-railtip-t').textContent = titulo;
        el.querySelector('.propia-railtip-d').textContent = target.getAttribute('data-tip-desc') || '';

        // Se muestra invisible primero para poder medir el alto real y centrarlo.
        el.style.visibility = 'hidden';
        el.classList.add('is-on');

        var r = target.getBoundingClientRect();
        var top = r.top + (r.height / 2) - (el.offsetHeight / 2);
        // Que no se salga por arriba ni por abajo de la ventana.
        top = Math.max(8, Math.min(top, window.innerHeight - el.offsetHeight - 8));
        el.style.top = top + 'px';
        el.style.left = (r.right + 12) + 'px';
        el.style.visibility = '';
    }

    function ocultarTip() {
        if (tipEl) tipEl.classList.remove('is-on');
    }

    document.addEventListener('mouseover', function (e) {
        var t = e.target && e.target.closest ? e.target.closest('[data-tip-title]') : null;
        if (t) mostrarTip(t);
    });
    document.addEventListener('mouseout', function (e) {
        var t = e.target && e.target.closest ? e.target.closest('[data-tip-title]') : null;
        if (t) ocultarTip();
    });
    // Al hacer click se navega: el globo no debe quedar flotando sobre la pantalla nueva.
    document.addEventListener('click', ocultarTip);
    window.addEventListener('scroll', ocultarTip, true);
})();

// Alto del viewport, para que los popover anclados decidan si abren hacia abajo o arriba.
window.propiaViewportH = function () { return window.innerHeight || document.documentElement.clientHeight || 0; };

// Sincroniza una barra de scroll horizontal "fantasma" (arriba) con el contenedor real de la
// tabla (abajo). Idempotente: se puede llamar en cada render sin duplicar listeners.
window.propiaSyncScroll = function (topSel, bodySel) {
    try {
        var top = document.querySelector(topSel);
        var body = document.querySelector(bodySel);
        if (!top || !body) return;
        var inner = top.firstElementChild;
        var tabla = body.querySelector('table');
        var w = (tabla ? tabla.scrollWidth : body.scrollWidth);
        if (inner) inner.style.width = w + 'px';
        var syncing = false;
        top.onscroll = function () { if (syncing) return; syncing = true; body.scrollLeft = top.scrollLeft; syncing = false; };
        body.onscroll = function () { if (syncing) return; syncing = true; top.scrollLeft = body.scrollLeft; syncing = false; };
    } catch (e) { /* no-op */ }
};

// Posicionamiento de paneles flotantes (SelectorPersona): calcula un rect fixed anclado al
// input, con flip hacia arriba si no cabe abajo, clamp horizontal y max-height. Vive aqui (no
// via eval) porque la CSP del sitio no permite 'unsafe-eval'. Devuelve [top, left, width, maxH].
window.propiaFloatPos = window.propiaFloatPos || function (a, p, minW) {
    if (!a) return null;
    var r = a.getBoundingClientRect();
    var vw = window.innerWidth, vh = window.innerHeight, m = 8, gap = 4;
    // minW: ancho MINIMO del panel. Por defecto 300 (resultados comodos). Si se pasa 0 (o un valor
    // chico), el panel toma el ancho del input/ancla y no invade las columnas vecinas (ej. alta de tabla).
    var w = Math.max(r.width, (minW === undefined || minW === null ? 300 : minW));
    var left = r.left; if (left + w > vw - m) left = Math.max(m, vw - w - m);
    var ph = p ? p.scrollHeight : 0;
    var below = vh - r.bottom - m, above = r.top - m;
    var up = ph > below && above > below;
    var top, maxH;
    if (up) { maxH = above; top = Math.max(m, r.top - gap - Math.min(ph, maxH)); }
    else { maxH = below; top = r.bottom + gap; }
    return [Math.round(top), Math.round(left), Math.round(w), Math.round(maxH)];
};

// ===== Vista tabla de Unidades: scroll infinito + visibilidad del boton flotante (FAB) =====
// (Re)instala 2 IntersectionObserver sobre el contenedor de scroll de la tabla:
//  - sentinel: al entrar en vista, pide al servidor cargar el siguiente lote (CargarMas).
//  - cta: la fila "+ Agregar registro" en linea; cuando esta visible, el FAB se oculta (SetCtaVisible).
// Idempotente: desconecta los observers previos antes de reconectar (se llama tras cada render relevante).
window.propiaUI = window.propiaUI || {};
// Scroll infinito + FAB por POSICION de scroll (listener 'scroll', no IntersectionObserver): el observer
// se pausa en paginas ocultas y es fragil sobre <tr>; el listener dispara siempre y es testeable.
//  - cerca del fondo -> pide el siguiente lote (CargarMas; el guard .NET frena al llegar al total).
//  - "cerca del fondo" = se ve el final/la fila de alta -> oculta el FAB (SetCtaVisible).
window.propiaUI.dstInfinite = function (dotnetRef, scrollSel) {
    try {
        var scroller = document.querySelector(scrollSel);
        if (!scroller) return;
        if (scroller.__dstScrollH) { scroller.removeEventListener('scroll', scroller.__dstScrollH); }
        function evalNow() {
            var nearBottom = (scroller.scrollTop + scroller.clientHeight) >= (scroller.scrollHeight - 160);
            if (nearBottom) { dotnetRef.invokeMethodAsync('CargarMas'); }
            dotnetRef.invokeMethodAsync('SetCtaVisible', nearBottom);
        }
        var handler = function () {
            if (scroller.__dstT) return;
            scroller.__dstT = setTimeout(function () { scroller.__dstT = null; evalNow(); }, 80);
        };
        scroller.__dstScrollH = handler;
        scroller.addEventListener('scroll', handler, { passive: true });
        evalNow();   // estado inicial (FAB + posible primer lote)
    } catch (e) { /* no-op */ }
};
// Lleva el scroll de la tabla al final (donde esta la fila de alta). Doble intento (inmediato + tras el
// reflujo) por si el contenido aun esta creciendo al pintar todas las filas.
window.propiaUI.dstScrollToCta = function (scrollSel) {
    try {
        var s = document.querySelector(scrollSel); if (!s) return;
        s.scrollTop = s.scrollHeight;
        setTimeout(function () { try { s.scrollTop = s.scrollHeight; } catch (e) { } }, 120);
        setTimeout(function () { try { s.scrollTop = s.scrollHeight; } catch (e) { } }, 320);
    } catch (e) { }
};
// Guardar al salir de la fila (alta inline sin botones): observa focusout de la fila; cuando el foco
// sale de ella (y no a otra celda de la misma fila), invoca el metodo .NET (que crea si hay titulo, o
// descarta si esta vacia). Re-attachable (idempotente): quita el handler previo antes de montar.
window.propiaUI.rowBlurSave = function (dotnetRef, rowSel, method) {
    try {
        var row = document.querySelector(rowSel);
        if (!row) return;
        if (row.__blurH) { row.removeEventListener('focusout', row.__blurH); }
        var h = function () {
            setTimeout(function () {
                try {
                    if (!document.body.contains(row)) return;
                    if (!row.contains(document.activeElement)) { dotnetRef.invokeMethodAsync(method); }
                } catch (e) { }
            }, 140);
        };
        row.__blurH = h;
        row.addEventListener('focusout', h);
    } catch (e) { }
};
// Guardado invisible ROBUSTO para la fila de alta (sin botones ✓/×). A diferencia de rowBlurSave (focusout,
// se dispara con pickers nativos de fecha/select y re-renders), este guarda SOLO en dos gestos reales:
//   - focusin: el foco pasa de DENTRO de la fila a un elemento REAL fuera de ella (Tab tras el ultimo campo
//     = "fin del tabulado"); usa relatedTarget para confirmar que venia de la fila.
//   - mousedown: clic fuera de la fila ("al salir").
// En ambos se IGNORA el foco/clic hacia paneles flotantes lanzados desde la fila (floatSel, ej. .sp-pop del
// selector de persona) y hacia menus de columna. Idempotente: altaAutoSaveOff() quita los listeners previos.
// tabMethod (opcional, Tareas 2026-11-22): Tab SIN Shift desde el ULTIMO campo de la fila no deja que el foco caiga
// en el siguiente control de la pagina (menu, selectores): se cancela y se llama tabMethod (guarda, cierra y enfoca
// "Agregar tarea"). Si el foco esta en el buscador de una ListaBuscable (.lbx-pop), cuenta su disparador.
window.propiaUI.altaAutoSave = function (dotnetRef, rowSel, method, floatSel, tabMethod) {
    try {
        window.propiaUI.altaAutoSaveOff();
        var esFlotante = function (el) {
            if (!el || !el.closest) return false;
            if (floatSel && el.closest(floatSel)) return true;
            return !!el.closest('.sp-pop, .selu-pop, .tbl-colmenu, .dst-menu, .tbl-ctx, [data-row-float]');
        };
        var onFocusIn = function (e) {
            try {
                var row = document.querySelector(rowSel);
                if (!row) return;
                // Solo si el foco VENIA de dentro de la fila (tab-out real) y va a un elemento fuera, no flotante.
                if (e.relatedTarget && row.contains(e.relatedTarget) && !row.contains(e.target) && !esFlotante(e.target)) {
                    dotnetRef.invokeMethodAsync(method);
                }
            } catch (x) { }
        };
        var onMouseDown = function (e) {
            try {
                var row = document.querySelector(rowSel);
                if (!row) return;
                if (!row.contains(e.target) && !esFlotante(e.target)) { dotnetRef.invokeMethodAsync(method); }
            } catch (x) { }
        };
        var onKeyDown = function (e) {
            try {
                if (!tabMethod || e.key !== 'Tab' || e.shiftKey || e.altKey || e.ctrlKey || e.metaKey) return;
                var row = document.querySelector(rowSel);
                var act = document.activeElement;
                if (!row || !act || !row.contains(act)) return;
                var pop = act.closest('.lbx-pop');
                if (pop) { var w = pop.closest('.lbx-wrap'); act = w ? w.querySelector('.lbx-trg') : act; }
                // Orden VISUAL de las columnas (propiaUI.focosFilaAlta); respaldo: orden del DOM.
                var focos = window.propiaUI.focosFilaAlta ? window.propiaUI.focosFilaAlta(row) : Array.prototype.filter.call(
                    row.querySelectorAll('input, textarea, select, button, [tabindex]'),
                    function (el) {
                        return !el.disabled && el.tabIndex >= 0 && el.offsetParent !== null
                            && !el.closest('.lbx-pop') && el.type !== 'hidden';
                    });
                if (!focos.length || focos[focos.length - 1] !== act) return;
                e.preventDefault();
                // Con un pequeno margen: deja que Blazor procese antes el keydown propio del campo (p.ej. la
                // ListaBuscable elige lo resaltado con Tab) para que la tarea se cree con ese valor.
                setTimeout(function () { try { dotnetRef.invokeMethodAsync(tabMethod); } catch (x) { } }, 60);
            } catch (x) { }
        };
        window.__altaFocusIn = onFocusIn;
        window.__altaMouseDown = onMouseDown;
        window.__altaKeyDown = onKeyDown;
        document.addEventListener('focusin', onFocusIn, true);
        document.addEventListener('mousedown', onMouseDown, true);
        document.addEventListener('keydown', onKeyDown, true);
    } catch (e) { }
};
window.propiaUI.altaAutoSaveOff = function () {
    try {
        if (window.__altaFocusIn) document.removeEventListener('focusin', window.__altaFocusIn, true);
        if (window.__altaMouseDown) document.removeEventListener('mousedown', window.__altaMouseDown, true);
        if (window.__altaKeyDown) document.removeEventListener('keydown', window.__altaKeyDown, true);
        window.__altaFocusIn = null; window.__altaMouseDown = null; window.__altaKeyDown = null;
    } catch (e) { }
};

// Accesibilidad de modales (Folders v2): foco inicial en el primer campo del dialogo y trap de foco con
// Tab / Shift+Tab dentro del contenedor. Esc lo maneja Blazor (@onkeydown). Idempotente por elemento.
// ---- Reemplazos de los antiguos Js.InvokeVoidAsync("eval", ...): la CSP (Program.cs) no incluye 'unsafe-eval',
// asi que eval desde la interop fallaba en silencio. Cada uso tiene aqui su funcion con nombre. ----
// Sube el scroll de un contenedor (por selector) al inicio.
window.propiaUI.scrollTopSel = function (selector) {
    try { var el = document.querySelector(selector); if (el) el.scrollTop = 0; } catch (e) { }
};
// Deja el scroll de un contenedor en una posicion (Calendario: la grilla de Semana/Dia abre en las 7:00).
window.propiaUI.scrollTopPx = function (selector, px) {
    try { var el = document.querySelector(selector); if (el) el.scrollTop = px || 0; } catch (e) { }
};
// Copia un texto al portapapeles (Canales: enlace personal). Devuelve true si se pudo.
window.propiaUI.copiarTexto = async function (texto) {
    try { await navigator.clipboard.writeText(texto || ''); return true; } catch (e) { return false; }
};
// Selecciona el texto del input/textarea con el foco (clic en un enlace para copiarlo).
window.propiaUI.seleccionarActivo = function () {
    try { var el = document.activeElement; if (el && el.select) el.select(); } catch (e) { }
};
// Guarda la sesion (JWT + copropiedad) y navega con recarga, en UNA llamada: las escrituras y la navegacion
// van juntas del lado del navegador para que forceLoad no corte el circuito antes de guardar (Onboarding).
window.propiaUI.guardarSesionEIr = function (token, tenantId, coproNombre, url, demoraMs) {
    try { if (window.propiaAuth && window.propiaAuth.save) window.propiaAuth.save(token, tenantId, coproNombre); } catch (e) { }
    setTimeout(function () { window.location.href = url; }, demoraMs || 0);
};

// Paty Studio (/paty): cambia la URL sin navegar (la conversacion abierta queda en la barra de direcciones).
window.propiaUI.urlSilenciosa = function (url) {
    try { history.replaceState(history.state, '', url); } catch (e) { }
};
// Copia el contenido de un elemento con su formato (se pega bien en Word o en un correo) y como texto plano.
window.propiaUI.copiarDe = async function (sel) {
    var el = document.querySelector(sel);
    if (!el) return false;
    try {
        await navigator.clipboard.write([new ClipboardItem({
            'text/html': new Blob([el.innerHTML], { type: 'text/html' }), 'text/plain': new Blob([el.innerText], { type: 'text/plain' })
        })]);
        return true;
    } catch (e) { return window.propiaUI.copiarTexto(el.innerText); }
};
// Panel lateral de Paty: Enter envia y Shift+Enter hace salto de linea (Blazor Server no puede frenar el Enter solo a veces).
document.addEventListener('keydown', function (e) {
    var t = e.target;
    if (e.key !== 'Enter' || e.shiftKey || e.isComposing || !t || t.id !== 'paty-in') return;
    e.preventDefault();
    if (t.value.trim() && !t.disabled) t.form.requestSubmit();
});
// Paty Studio: teclado del compositor. Enter envia (Shift+Enter = salto de linea); Esc cierra el menu de agente, luego
// el historial en celular y, si no hay nada abierto, detiene la respuesta. Un solo listener delegado para toda la app.
document.addEventListener('keydown', function (e) {
    if (!document.querySelector('.pst')) return;
    var t = e.target;
    if (e.key === 'Enter' && !e.shiftKey && !e.isComposing && t && t.classList && t.classList.contains('pst-in')) {
        e.preventDefault();
        // Con una respuesta en curso, Enter no hace nada (el mismo boton seria Detener). requestSubmit no depende de que
        // el servidor ya haya habilitado el boton de enviar.
        if (t.value.trim() && !t.form.querySelector('.pst-send.is-stop')) t.form.requestSubmit();
        return;
    }
    if (e.key === 'Escape' && !document.querySelector('.modal.show, .modal-backdrop')) {
        var c = document.querySelector('.pst-pick-bd') || document.querySelector('.pst-menu-bd') || document.querySelector('.pst--side-mv .pst-veil') || document.querySelector('.pst-send.is-stop');
        if (c) c.click();
    }
});

// Ancho del viewport (la CSP no permite eval desde la interop). Lo usa el explorador de folders para que en
// tablet/celular el chat arranque cerrado.
window.propiaUI.anchoVentana = function () { return window.innerWidth; };
// Ancho en pantalla de un elemento (0 = no esta o esta oculto).
window.propiaUI.anchoDe = function (sel) { var el = document.querySelector(sel); return el ? el.offsetWidth : 0; };
// Asambleas (acta): HTML de un elemento editable (contenteditable). La CSP no permite eval desde C#.
window.propiaUI.htmlDe = function (sel) { var el = document.querySelector(sel); return el ? el.innerHTML : null; };
// Asambleas (ola 4): "Mi voz a texto" con el reconocimiento de voz del navegador (Web Speech API, Chrome/Edge).
// Las frases finales van a .NET (DictadoFinal), el texto parcial a DictadoParcial; los errores a DictadoError.
// Chrome corta el reconocimiento tras un silencio: mientras siga encendido se reinicia solo.
window.propiaUI.dictado = (function () {
    var rec = null, ref = null, encendido = false;
    function Clase() { return window.SpeechRecognition || window.webkitSpeechRecognition || null; }
    return {
        soportado: function () { return !!Clase(); },
        start: function (dotnet, lang) {
            var R = Clase();
            if (!R) return 'no-soportado';
            ref = dotnet; encendido = true;
            rec = new R(); rec.lang = lang || 'es-CO'; rec.continuous = true; rec.interimResults = true;
            rec.onresult = function (e) {
                var parcial = '';
                for (var i = e.resultIndex; i < e.results.length; i++) {
                    var r = e.results[i];
                    if (r.isFinal) { var c = r[0].confidence; ref.invokeMethodAsync('DictadoFinal', r[0].transcript, c > 0 ? c : null); }
                    else parcial += r[0].transcript;
                }
                ref.invokeMethodAsync('DictadoParcial', parcial);
            };
            rec.onerror = function (e) { if (e.error === 'no-speech' || e.error === 'aborted') return; encendido = false; ref.invokeMethodAsync('DictadoError', e.error || 'error'); };
            rec.onend = function () { if (encendido && rec) { try { rec.start(); } catch (x) { } } };
            try { rec.start(); } catch (x) { encendido = false; return 'error'; }
            return 'ok';
        },
        stop: function () { encendido = false; if (rec) { try { rec.stop(); } catch (x) { } rec = null; } }
    };
})();

window.propiaUI.modalFocus = function (selector) {
    try {
        var root = document.querySelector(selector); if (!root) return;
        var q = 'input:not([type=hidden]):not([disabled]), select:not([disabled]), textarea:not([disabled]), button:not([disabled]), [tabindex]:not([tabindex="-1"])';
        var first = root.querySelector('input:not([type=hidden]):not([disabled]), select:not([disabled]), textarea:not([disabled])') || root.querySelector(q);
        if (first) first.focus();
        if (root.__propiaTrap) return;
        root.__propiaTrap = true;
        root.addEventListener('keydown', function (e) {
            if (e.key !== 'Tab') return;
            var items = Array.prototype.filter.call(root.querySelectorAll(q), function (el) { return el.offsetParent !== null; });
            if (!items.length) return;
            var a = items[0], z = items[items.length - 1];
            if (e.shiftKey && document.activeElement === a) { e.preventDefault(); z.focus(); }
            else if (!e.shiftKey && document.activeElement === z) { e.preventDefault(); a.focus(); }
        });
    } catch (e) { }
};

// Explorador de folders (Documentos v2): columnas redimensionables arrastrando los separadores .exp-split.
// data-resize = struct|docs|meta|chat (columna que cambia), data-side = left (la anterior) | right (la siguiente).
// El visor (centro) es elastico y absorbe. Los anchos persisten en localStorage y se re-aplican en cada
// llamada (Blazor repinta las columnas al mostrar/ocultar el chat). Idempotente por separador.
window.propiaUI.explorerSplits = function (rootSelector, storageKey) {
    try {
        var root = document.querySelector(rootSelector); if (!root) return;
        var key = storageKey || 'propia.folders.colw';
        var MIN = { struct: 170, docs: 210, meta: 240, chat: 280 }, MAX = 720;
        var sel = { struct: '.exp-col-struct', docs: '.exp-col-docs', meta: '.exp-col-meta', chat: '.exp-col-chat' };
        var saved = {};
        try { saved = JSON.parse(localStorage.getItem(key) || '{}') || {}; } catch (e) { saved = {}; }
        Object.keys(sel).forEach(function (k) {
            var col = root.querySelector(sel[k]); if (!col) return;
            var w = saved[k]; if (w) col.style.flex = '0 0 ' + w + 'px';
        });
        root.querySelectorAll('.exp-split').forEach(function (sp) {
            if (sp.__propiaSplit) return; sp.__propiaSplit = true;
            sp.addEventListener('mousedown', function (e) {
                e.preventDefault();
                var k = sp.getAttribute('data-resize'), side = sp.getAttribute('data-side');
                var col = root.querySelector(sel[k]); if (!col) return;
                var startX = e.clientX, startW = col.getBoundingClientRect().width, min = MIN[k] || 180;
                sp.classList.add('dragging'); document.body.style.cursor = 'col-resize'; document.body.style.userSelect = 'none';
                function mm(ev) {
                    var dx = ev.clientX - startX; var w = (side === 'left') ? (startW + dx) : (startW - dx);
                    w = Math.max(min, Math.min(MAX, w)); col.style.flex = '0 0 ' + Math.round(w) + 'px';
                }
                function mu() {
                    document.removeEventListener('mousemove', mm); document.removeEventListener('mouseup', mu);
                    sp.classList.remove('dragging'); document.body.style.cursor = ''; document.body.style.userSelect = '';
                    try { saved = JSON.parse(localStorage.getItem(key) || '{}') || {}; } catch (e2) { saved = {}; }
                    saved[k] = Math.round(col.getBoundingClientRect().width);
                    try { localStorage.setItem(key, JSON.stringify(saved)); } catch (e3) { }
                }
                document.addEventListener('mousemove', mm); document.addEventListener('mouseup', mu);
            });
        });
    } catch (e) { }
};

// ---------- Fila de alta de Tareas: foco visible + caja grande de texto (2026-11-21) ----------
// Delegado a nivel documento (los nodos los pinta Blazor y se recrean):
// 1) Al enfocar una casilla de una fila de alta (.tb-newrow), desplaza SOLO el contenedor horizontal de la
//    tabla para que la casilla quede a la vista (sin scrollIntoView: ese mueve tambien el documento) y sin
//    quedar debajo de la columna Titulo fijada.
// 2) textarea.tb-nf-area (Descripcion y campos de parrafo): al enfocar flota como una caja mas grande sobre la
//    celda (position:fixed, clamp al viewport); al salir vuelve a su tamano. Enter (sin Shift) no escribe salto
//    de linea: Blazor crea la tarea con ese Enter; Shift+Enter si hace salto de linea.
(function () {
    // Fila de alta (Alex 2026-11-24: el teclado de Tareas se replica en las demas tablas): la de Tareas (.tb-newrow,
    // salvo la fila CTA) o cualquier fila marcada con data-alta-fila en el modulo.
    function filaAlta(el) {
        if (!el || !el.closest) return null;
        var r = el.closest('.tb-newrow, [data-alta-fila]');
        return r && !r.classList.contains('tb-cta-row') ? r : null;
    }
    // Enter / Tab en un texto de la fila de alta: los @bind por defecto (onchange) solo toman el valor al salir del
    // campo, pero Enter guarda la fila sin salir y el Tab final la guarda sin dejar salir el foco. Se emite 'change'
    // ANTES de que Blazor procese la tecla (captura en window), asi la fila se crea con lo ultimo escrito.
    window.addEventListener('keydown', function (e) {
        try {
            if ((e.key !== 'Enter' && e.key !== 'Tab') || e.altKey || e.ctrlKey || e.metaKey) return;
            var el = e.target;
            if (!el || (el.tagName !== 'INPUT' && el.tagName !== 'TEXTAREA') || !filaAlta(el)) return;
            if (el.type === 'checkbox' || el.type === 'radio' || el.type === 'button') return;
            el.dispatchEvent(new Event('change', { bubbles: true }));
        } catch (x) { }
    }, true);
    // Celda de la fila que contiene el elemento (hijo directo de la fila).
    function celdaDe(row, el) {
        var c = el;
        while (c && c.parentElement && c.parentElement !== row) c = c.parentElement;
        return c && c.parentElement === row ? c : el;
    }
    function contenedorX(el) {
        var p = el.parentElement;
        while (p && p !== document.body) {
            var ox = getComputedStyle(p).overflowX;
            if ((ox === 'auto' || ox === 'scroll') && p.scrollWidth > p.clientWidth + 1) return p;
            p = p.parentElement;
        }
        return null;
    }
    function traerALaVista(el) {
        try {
            var row = filaAlta(el); if (!row) return;
            var sc = contenedorX(row); if (!sc) return;
            var cell = el.closest('[class*="tb-row-"]') || celdaDe(row, el);
            var c = cell.getBoundingClientRect(), s = sc.getBoundingClientRect();
            var izq = s.left;
            // Columnas fijadas a la izquierda (Titulo de Tareas .tb-pin, o celdas sticky de otros modulos): la casilla
            // no debe quedar debajo de ellas.
            Array.prototype.forEach.call(row.children, function (ch) {
                if (ch.contains(el)) return;
                if (ch.classList.contains('tb-pin') || getComputedStyle(ch).position === 'sticky') {
                    var rr = ch.getBoundingClientRect();
                    if (rr.left <= c.left) izq = Math.max(izq, rr.right);
                }
            });
            if (c.left < izq) sc.scrollLeft -= (izq - c.left + 8);
            else if (c.right > s.right) sc.scrollLeft += (c.right - s.right + 8);
        } catch (e) { }
    }
    function abrirArea(ta) {
        try {
            var cell = ta.parentElement || ta;
            var r = cell.getBoundingClientRect();
            var w = Math.max(r.width, 360), h = 140;
            var left = r.left, top = r.top;
            if (left + w > window.innerWidth - 8) left = Math.max(8, window.innerWidth - w - 8);
            if (top + h > window.innerHeight - 8) top = Math.max(8, window.innerHeight - h - 8);
            ta.style.position = 'fixed'; ta.style.left = left + 'px'; ta.style.top = top + 'px';
            ta.style.width = w + 'px'; ta.style.height = h + 'px'; ta.style.zIndex = '4000';
            ta.classList.add('tb-nf-area--open');
        } catch (e) { }
    }
    function cerrarArea(ta) {
        ['position', 'left', 'top', 'width', 'height', 'zIndex'].forEach(function (k) { ta.style[k] = ''; });
        ta.classList.remove('tb-nf-area--open');
        ta.scrollTop = 0;
    }
    document.addEventListener('focusin', function (e) {
        var el = e.target;
        if (!el || !el.closest || el.closest('.lbx-pop')) return;
        traerALaVista(el);
        if (el.matches && el.matches('textarea.tb-nf-area')) abrirArea(el);
    });
    document.addEventListener('focusout', function (e) {
        var el = e.target;
        if (el && el.matches && el.matches('textarea.tb-nf-area')) cerrarArea(el);
    });
    // Focos de una fila de alta, en el ORDEN VISUAL de las columnas (sin los de una lista abierta). Tareas reordena
    // las columnas con `order` de flexbox (solo visual): el orden del DOM no cambia, asi que se ordena por el `order`
    // de la celda (hijo directo de la fila) y, a igual `order`, por el DOM (sort estable). En tablas sin `order`
    // (td, grids) todo vale 0 y queda el orden del DOM (Alex 2026-11-26: "que el Tab salte como estan las columnas").
    function focosDe(row) {
        var fs = Array.prototype.filter.call(row.querySelectorAll('input, textarea, select, button, [tabindex]'), function (x) {
            // La descripcion abierta (tb-nf-area--open) es position:fixed -> offsetParent null, pero sigue en la fila.
            return !x.disabled && x.tabIndex >= 0 && (x.offsetParent !== null || x.classList.contains('tb-nf-area--open'))
                && !x.closest('.lbx-pop') && x.type !== 'hidden';
        });
        var orden = fs.map(function (x, i) {
            var o = 0;
            try { o = parseInt(getComputedStyle(celdaDe(row, x)).order, 10) || 0; } catch (z) { }
            return { el: x, o: o, i: i };
        });
        orden.sort(function (a, b) { return a.o - b.o || a.i - b.i; });
        return orden.map(function (r) { return r.el; });
    }
    window.propiaUI.focosFilaAlta = focosDe;
    // 6) Fila de alta (Tareas y las tablas con data-alta-fila; Alex 2026-11-26): al LLEGAR con Tab / Shift+Tab a una lista (Etapa, Responsable,
    //    Etiquetas, Prioridad, campos de lista) se abre sola, como ya hacia Origen. Se abre con la misma tecla que la
    //    lista ya entiende (flecha abajo). Solo si el foco llego por Tab hace un instante: al volver al disparador por
    //    Enter/Esc de la propia lista no se reabre. Origen (.sora-trg) se abre solo al enfocarse.
    var tabTs = 0;
    document.addEventListener('keydown', function (e) { if (e.key === 'Tab') tabTs = Date.now(); }, true);
    document.addEventListener('focusin', function (e) {
        try {
            var el = e.target;
            if (!el || !el.matches || !el.matches('.lbx-trg') || el.matches('.sora-trg') || el.disabled) return;
            if (Date.now() - tabTs > 500) return;
            // Tareas (fila y subfila) y cualquier fila de alta marcada data-alta-fila (Unidades, Equipos, Zonas...,
            // Alex 2026-11-26: "migrar los ajustes de Tareas").
            var row = filaAlta(el) || el.closest('.tb-subadd-row');
            if (!row) return;
            el.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', code: 'ArrowDown', bubbles: true }));
        } catch (x) { }
    });
    // Guarda (2026-11-26): a veces la caja de la lista que se acaba de abrir se vuelve a pintar entre el anclaje y el foco
    // y queda sin posicion (fuera de pantalla, top -9999px) aunque el buscador ya tiene el foco. Al recibir el foco el
    // buscador, si su caja no esta anclada, se ancla a su disparador.
    document.addEventListener('focusin', function (e) {
        try {
            var q = e.target;
            if (!q || !q.matches || !q.matches('.lbx-q')) return;
            var pop = q.closest('.lbx-pop');
            if (!pop || !pop.id || pop.style.top) return;
            var w = pop.closest('.lbx-wrap'), t = w && w.querySelector('.lbx-trg');
            if (t && t.id) window.propiaUI.anchorFloatMenu('#' + t.id, '#' + pop.id);
        } catch (x) { }
    });
    // 5) Tab / Shift+Tab en una fila de alta: pasan al campo siguiente/anterior en el orden VISUAL (focosDe). Si el foco
    //    esta en el buscador de una lista abierta (.lbx-pop) cuenta su disparador (la lista elige/cierra con su propio
    //    keydown). Desde el ultimo campo (Tab) o el primero (Shift+Tab) no se toca: el Tab final lo maneja
    //    altaAutoSave/subfilaTab (guardar) y si no, el navegador. Respeta defaultPrevented (fecha, Tab final, trampas).
    document.addEventListener('keydown', function (e) {
        try {
            if (e.key !== 'Tab' || e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey) return;
            var el = e.target;
            if (!el || !el.closest) return;
            var pop = el.closest('.lbx-pop');
            if (pop) { var w = pop.closest('.lbx-wrap'); el = w ? w.querySelector('.lbx-trg') : el; }
            var row = filaAlta(el); if (!row) return;
            var f = focosDe(row), i = f.indexOf(el);
            if (i < 0) return;
            var dest = e.shiftKey ? f[i - 1] : f[i + 1];
            if (!dest) return;
            e.preventDefault();
            // Desde el buscador de una lista abierta, el foco se mueve DESPUES de que Blazor tome el keydown (la lista
            // elige lo resaltado con Tab); moverlo ya dispararia antes el focusout que cierra la lista sin elegir.
            if (pop) setTimeout(function () { try { dest.focus(); } catch (z) { } }, 0);
            else dest.focus();
        } catch (x) { }
    });
    document.addEventListener('keydown', function (e) {
        var el = e.target;
        if (e.key === 'Enter' && !e.shiftKey && el && el.matches && el.matches('textarea.tb-nf-area')) e.preventDefault();
        // 3) Fecha (2026-11-22): el input date del navegador tiene varias paradas de Tab (dia, mes, anio y el icono
        //    del calendario). En la fila de alta, Tab salta al SIGUIENTE campo y Shift+Tab al anterior. Al escribir
        //    la fecha el navegador pasa solo de dia a mes y a anio. Si la fecha es el ultimo campo, el Tab lo maneja
        //    altaAutoSave (guarda y enfoca "Agregar tarea"): por eso se respeta defaultPrevented.
        if (e.key === 'Tab' && !e.defaultPrevented && !e.altKey && !e.ctrlKey && !e.metaKey
            && el && el.matches && el.matches('input[type="date"]')) {
            var row = filaAlta(el); if (!row) return;
            var f = focosDe(row), i = f.indexOf(el);
            var dest = e.shiftKey ? f[i - 1] : f[i + 1];
            if (i < 0 || !dest) return;
            e.preventDefault();
            dest.focus();
        }
        // 4) Flechas izquierda/derecha (Alex 2026-11-23): en una fila de alta (tarea o subtarea) pasan a la columna
        //    anterior/siguiente. En campos de texto solo cuando el cursor ya esta al inicio/fin (sin seleccion), para no
        //    quitarle la flecha a quien corrige lo escrito; en listas, fecha y numero siempre. Con una lista abierta las
        //    flechas son de la lista (.lbx-pop).
        if ((e.key === 'ArrowLeft' || e.key === 'ArrowRight') && !e.defaultPrevented && !e.altKey && !e.ctrlKey
            && !e.metaKey && !e.shiftKey && el && el.closest && !el.closest('.lbx-pop')) {
            var fila = filaAlta(el);
            if (!fila) return;
            var izq = e.key === 'ArrowLeft';
            var esTexto = el.tagName === 'TEXTAREA'
                || (el.tagName === 'INPUT' && /^(text|search|email|tel|url)$/.test(el.type || 'text'));
            // type=email no expone selectionStart (null): ahi la flecha siempre pasa de columna.
            if (esTexto && el.selectionStart != null) {
                var a = el.selectionStart, b = el.selectionEnd, n = (el.value || '').length;
                if (a !== b) return;
                if (izq ? a !== 0 : a !== n) return;
            }
            var fs = focosDe(fila), k = fs.indexOf(el);
            var d = k < 0 ? null : (izq ? fs[k - 1] : fs[k + 1]);
            if (!d) return;
            e.preventDefault();
            d.focus();
            // Al llegar a un texto, el cursor queda en el borde por el que se sigue avanzando (otra flecha = otra columna).
            try {
                if (d.tagName === 'TEXTAREA' || (d.tagName === 'INPUT' && /^(text|search|email|tel|url)$/.test(d.type || 'text'))) {
                    var m = izq ? 0 : (d.value || '').length; d.setSelectionRange(m, m);
                }
            } catch (x) { }
        }
    });
    // Fila "+ Agregar subtarea" (Tareas, Alex 2026-11-23): Tab SIN Shift desde su ULTIMO campo, con titulo escrito, crea
    // la subtarea (method del componente, con el id del padre) y el componente devuelve el foco al titulo de esa fila.
    // Una escucha por instancia (uid): el tablero de Sub-tareas del modal es otra instancia en la misma pagina.
    window.__subfilaTab = window.__subfilaTab || {};
    window.propiaUI.subfilaTab = function (dotnetRef, uid, method) {
        try {
            window.propiaUI.subfilaTabOff(uid);
            var h = function (e) {
                try {
                    if (e.key !== 'Tab' || e.shiftKey || e.altKey || e.ctrlKey || e.metaKey || e.defaultPrevented) return;
                    var act = document.activeElement;
                    if (!act || !act.closest) return;
                    var pop = act.closest('.lbx-pop');
                    if (pop) { var w = pop.closest('.lbx-wrap'); act = w ? w.querySelector('.lbx-trg') : act; }
                    var row = act && act.closest ? act.closest('.tb-subadd-row') : null;
                    if (!row || row.getAttribute('data-tbu') !== uid) return;
                    var tit = row.querySelector('.tb-subadd-inp');
                    if (!tit || !(tit.value || '').trim()) return;   // sin titulo: Tab normal
                    var fs = focosDe(row);
                    if (!fs.length || fs[fs.length - 1] !== act) return;
                    e.preventDefault();
                    var padre = row.getAttribute('data-padre');
                    // Margen para que Blazor procese antes el keydown del campo (p.ej. la lista elige lo resaltado).
                    setTimeout(function () { try { dotnetRef.invokeMethodAsync(method, padre); } catch (x) { } }, 60);
                } catch (x) { }
            };
            window.__subfilaTab[uid] = h;
            document.addEventListener('keydown', h, true);
        } catch (e) { }
    };
    window.propiaUI.subfilaTabOff = function (uid) {
        try {
            var h = window.__subfilaTab[uid];
            if (h) document.removeEventListener('keydown', h, true);
            delete window.__subfilaTab[uid];
        } catch (e) { }
    };
    // Lista con busqueda (ListaBuscable): devuelve el foco a la lista (buscador o disparador) SOLO si el usuario sigue
    // en ella (o el foco quedo en el body porque se quito el buscador). Si ya se fue con Tab/flecha mientras el
    // servidor respondia (latencia de prod), no lo trae de vuelta (el "salta y rebota") y devuelve false.
    window.propiaUI.focoSiSigue = function (wrap, el, alFinal) {
        try {
            var a = document.activeElement;
            if (a && a !== document.body && wrap && !wrap.contains(a)) return false;
            if (!el) return true;
            // preventScroll: el buscador de una lista flotante (position:fixed) recien abierta aun no esta en su sitio;
            // sin esto el navegador desplazaba la pagina para "mostrarlo" y la tabla saltaba (Etapa en filas bajas).
            el.focus({ preventScroll: true });
            if (alFinal) { var n = (el.value || '').length; try { el.setSelectionRange(n, n); } catch (x) { } }
            return true;
        } catch (e) { return true; }
    };
    // Mini modal con foco atrapado (Alex 2026-11-24, Origen de la fila de alta: Shared/Tareas/SelectorOrigenAlta):
    // dentro de un [data-trampa-foco], Tab / Shift+Tab recorren SOLO sus [data-foco] visibles y dan la vuelta. Se
    // registra al cargar (antes que altaAutoSave / subfilaTab) y corta la propagacion: esos handlers NO deben tomar ese
    // Tab como "fin de la fila" (guardar). Para salir del mini modal: Esc.
    document.addEventListener('keydown', function (e) {
        try {
            if (e.key !== 'Tab' || e.altKey || e.ctrlKey || e.metaKey) return;
            var el = e.target, box = el && el.closest ? el.closest('[data-trampa-foco]') : null;
            if (!box) return;
            // Sin [data-foco] marcados (p.ej. el modal de alta de SelectorPersona, o CampoDirectorio que lo envuelve):
            // se recorren los controles enfocables visibles de la caja.
            var sel = box.querySelector('[data-foco]') ? '[data-foco]'
                : 'input, select, textarea, button, a[href], [tabindex]:not([tabindex="-1"])';
            var f = Array.prototype.filter.call(box.querySelectorAll(sel), function (x) {
                if (x.disabled || x.offsetParent === null || x.type === 'hidden') return false;
                // Un modal anidado (otra trampa dentro de esta caja) no entra en el recorrido de la de afuera.
                var dueno = x.closest('[data-trampa-foco]');
                return dueno === box && (sel === '[data-foco]' || x.tabIndex >= 0);
            });
            var i = f.indexOf(el);
            // Mini modal de un CAMPO de la fila de alta de Tareas (Origen, Directorio: .lbx-pop; Alex 2026-11-26: "rebotaba"
            // y hacian falta muchos Tab para salir, uno por cada resultado del Directorio): Tab / Shift+Tab NO recorren el
            // modal: salen al campo siguiente / anterior de la fila (o, desde el ultimo campo, al Tab final que guarda), como
            // en las listas. Dentro se elige con flechas + Enter. Lo hacen altaAutoSave y el Tab de la fila (5), que tratan
            // .lbx-pop como su disparador. Un modal anidado (p.ej. "Crear contacto nuevo") sigue atrapando el foco.
            if (box.matches('.lbx-pop') && box.closest('.tb-newrow, .tb-subadd-row')) return;
            e.preventDefault();
            e.stopImmediatePropagation();
            if (!f.length) return;
            var n = e.shiftKey ? (i <= 0 ? f.length - 1 : i - 1) : (i < 0 || i >= f.length - 1 ? 0 : i + 1);
            f[n].focus();
        } catch (x) { }
    }, true);
    // Voto del propietario por su enlace: si el clic en "Confirmar" se pierde por falta de red, el servidor no se entera y
    // la pantalla quedaba igual, sin decir que el voto no salio. El navegador recuerda el clic (sessionStorage, sirve
    // aunque la pagina se recargue) y, si a los segundos la unidad sigue sin voto, muestra el aviso junto al boton.
    var PRE_VOTO = 'propia-voto:', ESPERA_VOTO = 8000, tmVoto = null;
    function votosPendientes() {
        var r = [];
        try { for (var i = 0; i < sessionStorage.length; i++) { var k = sessionStorage.key(i); if (k && k.indexOf(PRE_VOTO) === 0) r.push(k); } } catch (e) { }
        return r;
    }
    function revisarVotos() {
        var ks = votosPendientes();
        if (!ks.length) { clearInterval(tmVoto); tmVoto = null; return; }
        ks.forEach(function (k) {
            var caja = document.querySelector('[data-voto-clave="' + k.slice(PRE_VOTO.length) + '"]');
            var dato = String(sessionStorage.getItem(k) || '0|0').split('|');
            var hace = Date.now() - Number(dato[0]);
            // Ya quedo registrado, o el clic si llego al servidor (que da su propia respuesta), o la votacion se cerro: se olvida.
            if (caja && (caja.getAttribute('data-voto-listo') === 'si' || Number(caja.getAttribute('data-voto-recibidos')) > Number(dato[1]))) { sessionStorage.removeItem(k); return; }
            if (!caja) { if (hace > 600000) sessionStorage.removeItem(k); return; }
            var b = caja.querySelector('[data-voto-confirmar]'), av = caja.querySelector('.asmp-voto-perdido');
            if (av && hace > ESPERA_VOTO && !(b && b.disabled)) av.hidden = false;
        });
    }
    document.addEventListener('click', function (e) {
        var b = e.target && e.target.closest ? e.target.closest('[data-voto-confirmar]') : null;
        var caja = b && b.closest('[data-voto-clave]');
        if (!caja) return;
        try { sessionStorage.setItem(PRE_VOTO + caja.getAttribute('data-voto-clave'), Date.now() + '|' + (caja.getAttribute('data-voto-recibidos') || 0)); } catch (x) { return; }
        var av = caja.querySelector('.asmp-voto-perdido'); if (av) av.hidden = true;
        if (!tmVoto) tmVoto = setInterval(revisarVotos, 1500);
    }, true);
    if (votosPendientes().length) tmVoto = setInterval(revisarVotos, 1500);

    // Escape CANCELA la edicion de una celda de tabla (2026-12-25; regla de Tareas: Enter o salir guarda, Escape deja el
    // valor anterior y no guarda). Las celdas son <input value=... @onchange=...>: sin esto, al salir el navegador dispara
    // "change" y lo descartado se guardaba. Se recuerda el valor al entrar; mientras se edita, los "change" intermedios
    // (partes de una fecha, flechas de un numero) se retienen y sale UNO solo al confirmar, asi Escape nunca llega tarde.
    // Las listas (select) no entran: elegir una opcion ya es confirmar. Las filas de alta manejan su propio Escape.
    var SEL_CELDA = 'input.tbl-cell, input.dtab-cell, input.utb-cell, input.res-editcell, input.veh-editcell, input.mas-editcell, '
        + 'input.zc-cell, input.ea-cell, input.mtp-nf-inp, input.pk-cfg-name, input.pk-cfg-dias, input[data-celda]';
    function celdaDe(e) {
        var t = e.target;
        return t && t.matches && t.matches(SEL_CELDA) && !t.readOnly && t.type !== 'checkbox' && !t.closest('[data-alta-fila]') ? t : null;
    }
    // antes: valor de partida; editada: hubo cambios desde ahi; emitiendo: el "change" es el nuestro; descartada: hubo Escape.
    function empezarCelda(c) { return (c._celda = { antes: c.value, editada: false, emitiendo: false, descartada: false }); }
    function emitirCelda(c, s) {
        if (c.value === s.antes) return;
        s.emitiendo = true;
        try { c.dispatchEvent(new Event('change', { bubbles: true })); } finally { s.emitiendo = false; }
    }
    window.addEventListener('focusin', function (e) { var c = celdaDe(e); if (c) empezarCelda(c); }, true);
    window.addEventListener('beforeinput', function (e) {
        var c = celdaDe(e);
        if (!c || e.inputType === 'insertLineBreak') return;   // Enter
        // Primer cambio: el valor de partida es el que hay AHORA (tras un Enter el servidor pudo corregirlo).
        if (!c._celda || !c._celda.editada) empezarCelda(c).editada = true;
    }, true);
    window.addEventListener('change', function (e) {
        var c = celdaDe(e), s = c && c._celda;
        if (!s || s.emitiendo) return;
        e.stopImmediatePropagation();   // sale uno solo: con Enter o al salir
        if (c.value !== s.antes) s.editada = true;
    }, true);
    window.addEventListener('focusout', function (e) {
        var c = celdaDe(e), s = c && c._celda;
        if (!s) return;
        if (!s.descartada) { emitirCelda(c, s); s.antes = c.value; }
        // El estado se suelta un instante despues, para frenar el "change" del navegador que llega tras salir.
        setTimeout(function () { if (c._celda === s) c._celda = null; }, 0);
    }, true);
    window.addEventListener('keydown', function (e) {
        var c = celdaDe(e);
        if (!c || e.isComposing) return;
        var s = c._celda || empezarCelda(c);   // el foco pudo llegar sin "focusin"
        if (e.key === 'Enter') { emitirCelda(c, s); empezarCelda(c); return; }
        if (e.key !== 'Escape') return;
        // Solo cancela la celda: no cierra ademas la ficha o el panel de atras.
        e.preventDefault(); e.stopImmediatePropagation();
        // Sin ediciones y con otro valor = lo corrigio el servidor tras un Enter: no se toca.
        if (s.editada || c.value === s.antes) c.value = s.antes;
        s.descartada = true;
        c.blur();
    }, true);

    // Escape cierra TODO (auditoria UX S-06 y relacionados, 2026-11-25; decision de Alex: siempre cierra, sin confirmar).
    // Regla UNICA: Escape cierra la capa flotante MAS RECIENTE (la ultima visible en el documento: un popover dentro de
    // un modal va despues del modal) haciendo lo mismo que el clic fuera = clic sobre su fondo. Capas = fondos que cierran
    // al clic (clases *-bd / *-backdrop / *-overlay / *-modal-bg, el ModalHost, o [data-capa]). Si la capa trae un
    // [data-esc-cerrar] propio (ModalHost: cierra aunque el modal no cierre al clic fuera) se pulsa ese.
    // No interviene cuando el foco esta en un control que ya maneja su propio Escape (listas, filas de alta, edicion de
    // celda, mini modales) ni con un dropdown de Bootstrap abierto (Bootstrap ya lo cierra).
    var RX_CAPA = /(^|\s)([a-z0-9]+-)*(bd|backdrop|overlay|modal-bg|mback|lightbox|clickaway)(\s|$)|(^|\s)modal-backdrop-propia(\s|$)/;
    // Sufijos ambiguos (-back, -ov, -lb: "mtm-back", "po-ov", "rs-lb"...): solo cuentan si son fixed y cubren al menos
    // media pantalla (un fondo de modal), para no confundirlos con otros elementos.
    var RX_CAPA_DEBIL = /(^|\s)([a-z0-9]+-)+(back|ov|lb)(\s|$)/;
    var SEL_CANDIDATAS = '[class*="-bd"], [class*="backdrop"], [class*="overlay"], [class*="-modal-bg"], [class*="mback"], '
        + '[class*="lightbox"], [class*="clickaway"], [class*="-back"], [class*="-ov"], [class*="-lb"], [data-capa]';
    var SEL_ESC_PROPIO = '.lbx-pop, .lbx-trg--open, .cdir-pop, .sora-pop, .sp-modal, .sp-pop, .tb-newrow, .tb-subadd-row, '
        + '[data-alta-fila], .tb-cell-inp, .tb-cell-area, .dropdown-menu, [data-esc-propio]';
    function esCapa(el) {
        if (!el || !el.classList) return false;
        if (el.hasAttribute('data-capa')) return true;
        var c = el.className && el.className.baseVal === undefined ? el.className : '';
        if (RX_CAPA.test(c)) return true;
        if (!RX_CAPA_DEBIL.test(c)) return false;
        var r = el.getBoundingClientRect();
        return getComputedStyle(el).position === 'fixed' && r.width >= window.innerWidth / 2 && r.height >= window.innerHeight / 2;
    }
    // Visible y flotante: un fondo de capa es position fixed/absolute (descarta p.ej. ".mtp-card-bd", el cuerpo de una
    // tarjeta de Mantenimiento, que comparte el sufijo -bd).
    function visible(el) {
        if (!el.getClientRects().length) return false;
        var cs = getComputedStyle(el);
        return cs.visibility !== 'hidden' && cs.display !== 'none' && (cs.position === 'fixed' || cs.position === 'absolute');
    }
    // Popovers SIN fondo que se cierran con su propia "x" (p.ej. .gpq-pop de la ficha PQRSD): tambien son capa; Escape
    // pulsa esa "x". Si el popover no tiene boton de cerrar, no cuenta (no se cierra el modal de abajo por error).
    var RX_POP = /(^|\s)[a-z0-9-]+-pop(\s|$)/;
    var RX_X = /(^|\s)[a-z0-9-]*-(x|close|cerrar)(\s|$)/;
    function clase(el) { return el.className && el.className.baseVal === undefined ? el.className : ''; }
    function botonCerrarDe(pop) {
        return Array.prototype.find.call(pop.querySelectorAll('button'), function (b) {
            var c = b.parentElement; while (c && c !== pop && !RX_POP.test(clase(c))) c = c.parentElement;
            if (c !== pop) return false;
            var lbl = (b.getAttribute('aria-label') || b.getAttribute('title') || '').toLowerCase();
            return RX_X.test(clase(b)) || lbl === 'cerrar';
        }) || null;
    }
    // Que pulsar para cerrar la capa (null = la capa no se puede cerrar por Escape).
    function cierreDe(capa) {
        var propio = Array.prototype.find.call(capa.querySelectorAll('[data-esc-cerrar]'), function (b) {
            var c = b.parentElement; while (c && !esCapa(c)) c = c.parentElement;
            return c === capa;
        });
        if (propio) return propio;
        if (esCapa(capa)) return capa;
        return botonCerrarDe(capa);
    }
    window.propiaUI.capaSuperior = function () {
        var cands = Array.prototype.filter.call(document.querySelectorAll(SEL_CANDIDATAS + ', [class*="-pop"]'), function (el) {
            return (esCapa(el) || RX_POP.test(clase(el))) && visible(el);
        });
        for (var i = cands.length - 1; i >= 0; i--) { if (cierreDe(cands[i])) return cands[i]; }
        return null;
    };
    window.addEventListener('keydown', function (e) {
        try {
            if (e.key !== 'Escape' || e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;
            var t = e.target;
            if (t && t.closest && t.closest(SEL_ESC_PROPIO)) return;
            if (document.querySelector('.dropdown-menu.show')) return;   // Bootstrap lo cierra
            var capa = window.propiaUI.capaSuperior();
            var cierre = capa ? cierreDe(capa) : null;
            if (!cierre) return;
            e.preventDefault();
            cierre.click();
        } catch (x) { }
    });

    // Trae a la vista (dentro de su lista con scroll) el elemento con ese id, sin mover la pagina.
    window.propiaUI.scrollIntoViewById = function (id) {
        try { var el = document.getElementById(id); if (el) el.scrollIntoView({ block: 'nearest' }); } catch (e) { }
    };
    // Como focoSiSigue, pero el destino es un selector dentro de la caja (un input de un componente hijo sin ref).
    window.propiaUI.focoSelSiSigue = function (wrap, sel) {
        try {
            var a = document.activeElement;
            if (a && a !== document.body && wrap && !wrap.contains(a)) return false;
            var el = wrap ? wrap.querySelector(sel) : null;
            if (el) el.focus();
            return true;
        } catch (e) { return true; }
    };
    // Agrega texto al final de un input de la caja, lo enfoca y dispara 'input' (Blazor @oninput lo toma): letras
    // tecleadas antes de que el buscador de un mini modal tuviera el foco.
    window.propiaUI.semillaEn = function (wrap, sel, texto) {
        try {
            var el = wrap ? wrap.querySelector(sel) : null;
            if (!el || !texto) return;
            el.focus();
            el.value = (el.value || '') + texto;
            var n = el.value.length; try { el.setSelectionRange(n, n); } catch (x) { }
            el.dispatchEvent(new Event('input', { bubbles: true }));
        } catch (e) { }
    };
    // true si el foco sigue dentro del contenedor (para cerrar un mini modal solo cuando el foco se va de el).
    window.propiaUI.focoDentro = function (box) {
        try { var a = document.activeElement; return !!(box && a && box.contains(a)); } catch (e) { return true; }
    };
    // Lista con busqueda (ListaBuscable): enfoca el buscador con el cursor al final de lo ya escrito.
    window.propiaUI.focoAlFinal = function (el) {
        try { if (!el) return; el.focus(); var n = (el.value || '').length; el.setSelectionRange(n, n); } catch (e) { }
    };

    // Compositor de chat (Canales): Enter envia (clic en el boton de enviar), Shift+Enter hace salto de linea.
    // Blazor no puede cancelar el Enter de forma condicional; este listener lo hace. Idempotente por textarea.
    /* Autocompletado de @menciones (Canales): con la lista abierta, flechas mueven la seleccion, Enter/Tab
       eligen y Esc cierra. Se registra ANTES de chatEnter y corta la propagacion para que Enter no envie. */
    window.propiaUI.chatMenciones = function (textareaSel, popSel) {
        try {
            var ta = document.querySelector(textareaSel);
            if (!ta || ta._chatMenciones) return;
            ta._chatMenciones = true;
            var items = function () {
                var pop = document.querySelector(popSel);
                return pop ? Array.prototype.slice.call(pop.querySelectorAll('[data-mencion]')) : [];
            };
            var pulsar = function (el) { if (el) el.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true })); };
            ta.addEventListener('keydown', function (e) {
                var it = items();
                if (!it.length || e.isComposing) return;
                var i = it.findIndex(function (x) { return x.classList.contains('on'); });
                if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
                    e.preventDefault(); e.stopImmediatePropagation();
                    it.forEach(function (x) { x.classList.remove('on'); });
                    i = e.key === 'ArrowDown' ? (i + 1) % it.length : (i - 1 + it.length) % it.length;
                    it[i].classList.add('on');
                    it[i].scrollIntoView({ block: 'nearest' });
                } else if ((e.key === 'Enter' && !e.shiftKey) || e.key === 'Tab') {
                    e.preventDefault(); e.stopImmediatePropagation();
                    pulsar(it[i >= 0 ? i : 0]);
                } else if (e.key === 'Escape') {
                    e.preventDefault(); e.stopImmediatePropagation();
                    var pop = document.querySelector(popSel);
                    pulsar(pop && pop.querySelector('[data-cerrar]'));
                }
            }, true);
            // Al escribir, la seleccion vuelve a la primera opcion (la lista cambia con cada letra).
            ta.addEventListener('input', function () {
                setTimeout(function () { items().forEach(function (x, k) { x.classList.toggle('on', k === 0); }); }, 30);
            });
        } catch (e) { }
    };

    window.propiaUI.chatEnter = function (textareaSel, sendSel) {
        try {
            var ta = document.querySelector(textareaSel);
            if (!ta || ta._chatEnter) return;
            ta._chatEnter = true;
            ta.addEventListener('keydown', function (e) {
                if (e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
                e.preventDefault();
                var b = document.querySelector(sendSel);
                if (b && !b.disabled) b.click();
            });
        } catch (e) { }
    };
})();

// ===== Firmas (2026-12-16): lienzo para dibujar la firma y firma escrita -> PNG =====
// propiaFirma.iniciar(canvas): activa el dibujo (mouse/dedo) en un <canvas class="frm-canvas">.
// propiaFirma.imagen(canvas): PNG en base64 (data URI) o null si el lienzo esta vacio.
// propiaFirma.limpiar(canvas). propiaFirma.texto(texto, fuente): PNG de la firma escrita (fondo transparente).
(function () {
    'use strict';
    var tinta = '#1D2433';
    function ajustar(cv) {
        var r = cv.getBoundingClientRect();
        if (r.width > 0 && Math.abs(cv.width - Math.round(r.width)) > 1) { cv.width = Math.round(r.width); cv.height = Math.round(r.height || 150); }
    }
    window.propiaFirma = {
        iniciar: function (cv) {
            if (!cv || cv._frmOk) return;
            cv._frmOk = true; cv._frmVacio = true;
            ajustar(cv);
            var ctx = cv.getContext('2d');
            function pen() { ctx.lineWidth = 2.4; ctx.lineCap = 'round'; ctx.lineJoin = 'round'; ctx.strokeStyle = tinta; }
            pen();
            var dib = false, last = null;
            function pos(e) { var r = cv.getBoundingClientRect(); var t = e.touches ? e.touches[0] : e; return { x: (t.clientX - r.left) * (cv.width / r.width), y: (t.clientY - r.top) * (cv.height / r.height) }; }
            function down(e) { dib = true; last = pos(e); pen(); e.preventDefault(); }
            function move(e) { if (!dib) return; var p = pos(e); ctx.beginPath(); ctx.moveTo(last.x, last.y); ctx.lineTo(p.x, p.y); ctx.stroke(); last = p; cv._frmVacio = false; e.preventDefault(); }
            function up() { if (dib) { dib = false; cv.dispatchEvent(new Event('frmcambio', { bubbles: true })); } }
            cv.addEventListener('mousedown', down); cv.addEventListener('mousemove', move); window.addEventListener('mouseup', up);
            cv.addEventListener('touchstart', down, { passive: false }); cv.addEventListener('touchmove', move, { passive: false }); cv.addEventListener('touchend', up);
        },
        limpiar: function (cv) {
            if (!cv) return;
            cv.getContext('2d').clearRect(0, 0, cv.width, cv.height);
            cv._frmVacio = true;
        },
        vacio: function (cv) { return !cv || cv._frmVacio !== false; },
        imagen: function (cv) {
            if (!cv || cv._frmVacio !== false) return null;
            return cv.toDataURL('image/png');
        },
        texto: function (texto, fuente) {
            texto = (texto || '').trim();
            if (!texto) return null;
            var cv = document.createElement('canvas');
            cv.width = 880; cv.height = 300;
            var ctx = cv.getContext('2d');
            var size = 120;
            ctx.font = size + "px '" + fuente + "', cursive";
            while (ctx.measureText(texto).width > cv.width - 60 && size > 30) { size -= 6; ctx.font = size + "px '" + fuente + "', cursive"; }
            ctx.fillStyle = tinta; ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
            ctx.fillText(texto, cv.width / 2, cv.height / 2);
            return cv.toDataURL('image/png');
        }
    };
})();

// ===== Vista tabla: alto automatico del area de filas (T3, 2026-12-18) =====
// Antes cada tabla tenia max-height fijo (calc(100vh - 300px) y variantes) y en pantallas de portatil la
// tabla quedaba mas larga que el espacio libre: dos barras (la de las filas y la de la pagina), y el pie
// "Mostrando..." y la fila de alta quedaban bajo el borde. Esto mide donde empieza cada area de filas y le
// da justo el alto libre hasta abajo (contando el pie de la tabla y los rellenos de la pagina), con un
// minimo de ~6 filas (320 px). Asi la pagina no se desplaza y solo se mueven las filas. El CSS fijo queda
// como respaldo si este script falla. Las tablas dentro de modales (ancestro position:fixed) no se tocan.
// En celular (ancho < 768) la tabla no tiene tope y se desplaza la pagina.
(function () {
    var SEL = '.tblscroll, .dst-scroll, .dtab-scroll, .ea-scroll, .mas-scroll, .res-scroll, .veh-scroll, '
        + '.zc-scroll, .seg-scroll, .pk-table-wrap, .rol-scroll, .ctr-table-wrap, .tb-list, .utb-scroll';
    var MIN = 320, MARGEN = 16, ANCHO_CEL = 768, timer = null;

    function enFijo(el) {
        for (var p = el.parentElement; p && p !== document.body; p = p.parentElement) {
            var pos = getComputedStyle(p).position;
            if (pos === 'fixed' || pos === 'sticky') return true;
        }
        return false;
    }
    // Lo que va debajo del area de filas: hermanos siguientes en cada nivel (pie, fila de alta) y los
    // rellenos/bordes/margenes inferiores de los contenedores. No usa el alto del documento porque el
    // layout tiene min-height y eso no dejaria crecer la tabla en pantallas grandes.
    function debajo(el) {
        var r = el.getBoundingClientRect(), fondo = r.bottom, extra = 0;
        for (var a = el; a && a !== document.body; a = a.parentElement) {
            for (var s = a.nextElementSibling; s; s = s.nextElementSibling) {
                var cs = getComputedStyle(s);
                if (cs.display === 'none' || cs.position === 'fixed' || cs.position === 'absolute') continue;
                var rr = s.getBoundingClientRect();
                if (rr.height <= 0) continue;
                var b = rr.bottom + (parseFloat(cs.marginBottom) || 0);
                if (b > fondo) fondo = b;
            }
            if (a !== el) {
                var ca = getComputedStyle(a);
                extra += (parseFloat(ca.paddingBottom) || 0) + (parseFloat(ca.borderBottomWidth) || 0)
                    + (parseFloat(ca.marginBottom) || 0);
            }
        }
        return { total: (fondo - r.bottom) + extra, extra: extra };
    }
    function ajustar() {
        timer = null;
        try {
            var vistos = [];
            document.querySelectorAll(SEL).forEach(function (el) {
                if (vistos.indexOf(el) >= 0) return;
                vistos.push(el);
                if (!el.offsetParent || enFijo(el)) { return; }
                // Celular (ancho < 768): el encabezado ocupa casi toda la pantalla; ahi la tabla crece con sus
                // filas y solo se desplaza la pagina (decision de Alex 2026-12-18).
                if (window.innerWidth < ANCHO_CEL) { if (el.style.maxHeight !== 'none') el.style.maxHeight = 'none'; return; }
                var top = el.getBoundingClientRect().top + window.scrollY;
                var abajo = debajo(el);
                // el relleno inferior de la pagina ya separa del borde; MARGEN solo si no lo hay
                var alto = Math.floor(window.innerHeight - top - abajo.total - Math.max(0, MARGEN - abajo.extra));
                alto = Math.max(MIN, alto);
                var nuevo = alto + 'px';
                if (el.style.maxHeight !== nuevo) el.style.maxHeight = nuevo;
            });
        } catch (e) { /* respaldo: queda el max-height del CSS */ }
    }
    function programar() { if (!timer) timer = setTimeout(ajustar, 90); }
    window.propiaUI = window.propiaUI || {};
    window.propiaUI.ajustarAltoTablas = ajustar;
    window.addEventListener('resize', programar);
    function iniciar() {
        // Blazor repinta sin recargar: cualquier cambio del DOM (navegar, abrir la fila de alta, mostrar
        // filtros) reprograma el calculo. Escribir el max-height no cambia la lista de hijos, asi que no
        // entra en bucle.
        // Tambien cambios de clase/hidden: una vista que pasa de oculta a visible (pestanas, carga) sin
        // agregar nodos.
        new MutationObserver(programar).observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'hidden'] });
        programar();
    }
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', iniciar);
    else iniciar();
})();
