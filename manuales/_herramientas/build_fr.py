# Arma FR (fragmentos reales de la app) para el manual de Tareas, limpiando datos reales de la demo.
import io, os, re, json, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from frag import load, find, outer_at

def nostyle(s):
    s = re.sub(r'<style.*?</style>', '', s or '', flags=re.S)
    s = re.sub(r'\s(data-tbu|data-nf-tit|id)="[^"]*"', '', s)
    s = re.sub(r'\n\s+', '\n', s)
    return s

def need(x, what):
    if not x:
        raise SystemExit('FALTA fragmento: ' + what)
    return x

def containing(h, cls, inner_cls):
    """outer del primer elemento con clase cls que contiene inner_cls."""
    n = 0
    while True:
        o = find(h, cls, n)
        if o is None:
            return None
        if inner_cls in o:
            return o
        n += 1

K = load('page-kanban.html'); T = load('page-tabla.html')
FR = {}

# ---- shell: body con la pagina de tareas reemplazada por un hueco ----
wrap = need(find(K, 'tb-wrap'), 'tb-wrap')
shell = K.replace(wrap, '@@PAGE@@', 1)
shell = re.sub(r'<style.*?</style>', '', shell, flags=re.S)
shell = shell.replace('miércoles, 02 de diciembre de 2026', 'martes, 01 de diciembre de 2026')
shell = re.sub(r'<img class="cs-logo"[^>]*>', '<span class="cs-logo" style="display:inline-grid;place-items:center;background:#E9E4FB;color:#6D4FE3;font-weight:800">AB</span>', shell)
shell = shell.replace('/img/brand/logo-normal.png', 'assets/logo-normal.png')
shell = re.sub(r'(<span class="ht-badge"[^>]*>)\s*\d+\s*(</span>)', r'\g<1>3\2', shell)
FR['shell'] = nostyle(shell).replace('@@PAGE@@', '<div id="__page"></div>') + '<div id="__ov"></div>'

FR['head'] = nostyle(need(find(K, 'tb-board-head'), 'head'))
FR['tabs'] = nostyle(need(find(K, 'tb-board-tabs'), 'tabs'))
FR['filtK'] = nostyle(need(find(K, 'tb-cardbar'), 'filtK'))
FR['filtT'] = nostyle(need(find(T, 'tb-filters'), 'filtT'))
col = need(find(K, 'tb-col'), 'col')
body = need(find(col, 'tb-col-body'), 'col-body')
inner_start = body.index('>') + 1
FR['col'] = nostyle(col.replace(body, body[:inner_start] + '</div>', 1))
FR['card'] = nostyle(need(find(K, 'tb-tcard'), 'card'))
FR['colAdd'] = nostyle(need(find(K, 'tb-col-add'), 'colAdd'))
FR['topscroll'] = nostyle(need(find(T, 'tb-topscroll'), 'topscroll'))
lb = need(find(T, 'tb-listbox'), 'listbox')
lst = need(find(lb, 'tb-list'), 'tb-list')
FR['listbox'] = nostyle(lb.replace(lst, '<div class="tb-list" id="tbList"></div>', 1))
FR['lhdr'] = nostyle(need(find(T, 'tb-list-hdr'), 'lhdr'))
FR['row'] = nostyle(need(find(T, 'tb-row'), 'row'))
rr = None; n = 0
while True:
    r = find(T, 'tb-row', n)
    if r is None: break
    if 'tb-asig-pill' in r:
        rr = r; break
    n += 1
FR['respPill'] = nostyle(need(find(rr, 'tb-asig-pill'), 'respPill'))
FR['cta'] = nostyle(need(find(T, 'tb-cta-row'), 'cta'))
A = load('st-alta.html')
FR['alta'] = nostyle(need(find(A, 'tb-newrow--alta'), 'alta'))
FR['hint'] = nostyle(need(find(A, 'tbl-nf-hintrow'), 'hint'))
G = load('page-agrupada.html')
FR['group'] = nostyle(need(find(G, 'tb-list-group'), 'group'))
FR['lbxAsig'] = nostyle(need(find(load('st-lbx-asig.html'), 'lbx-pop'), 'lbxAsig'))
FR['lbxPrio'] = nostyle(need(find(load('st-lbx-prio.html'), 'lbx-pop'), 'lbxPrio'))
FR['lbxEtapa'] = nostyle(need(find(load('st-lbx-etapa.html'), 'lbx-pop'), 'lbxEtapa'))
FR['ctx'] = nostyle(need(find(load('st-colmenu.html'), 'ctx-menu'), 'ctx'))
FR['filterpop'] = nostyle(need(find(load('st-filtros.html'), 'tb-filterpop'), 'filterpop'))
FR['tcol'] = nostyle(need(find(load('st-columnas.html'), 'tcol-menu'), 'tcol'))
FR['tagr'] = nostyle(need(find(load('st-agrupar.html'), 'tagr-menu'), 'tagr'))
for k in ['base', 'lista', 'color', 'fx0', 'fx1', 'fx2', 'dir', 'edit']:
    FR['ccm_' + k] = nostyle(need(find(load('m-ccm-%s.html' % k), 'ccm-back'), 'ccm ' + k))
for k in ['detalle', 'mencion', 'sub', 'nueva']:
    FR['ficha_' + k] = nostyle(need(containing(load('m-ficha-%s.html' % k), 'tb-modal-bd', 'tbc-modal'), 'ficha ' + k))
FR['cierre'] = nostyle(need(containing(load('m-cierre.html'), 'tb-modal-bd', 'tb-cierre'), 'cierre'))
FR['cerrWrap'] = nostyle(need(find(load('page-cerrados.html'), 'tb-wrap'), 'cerrWrap'))
FR['calWrap'] = nostyle(need(find(load('page-calendario.html'), 'tb-wrap'), 'calWrap'))
FR['ganttWrap'] = nostyle(need(find(load('page-gantt.html'), 'tb-wrap'), 'ganttWrap'))
FR['cdirV'] = nostyle(need(find(load('st-cdir-vacio.html'), 'cdir-pop'), 'cdirV'))
FR['cdirR'] = nostyle(need(find(load('st-cdir-res.html'), 'cdir-pop'), 'cdirR'))
FR['spModal'] = nostyle(need(find(load('m-sp-persona.html'), 'sp-modal-bd'), 'spModal'))
FR['composer'] = nostyle(need(find(load('k-composer2.html'), 'tb-composer'), 'composer'))

# opciones de personas reales en selects del composer: se dejan solo las genericas
FR['composer'] = re.sub(r'(<select class="tb-composer-sel[^"]*"[^>]*>)(.*?)(</select>)',
                        lambda m: m.group(1) + (re.search(r'<option value="" selected="">Sin asignar</option>', m.group(2)) and '<option value="" selected="">Sin asignar</option><option>Jorge Pérez</option><option>Laura Méndez</option>' or m.group(2)) + m.group(3),
                        FR['composer'], flags=re.S)

# ================= piezas de la ampliacion (chat, tabla a fondo, configuracion, calendario) =================
def msg_con(h, clase):
    n = 0
    while True:
        m = find(h, 'tbc-msg', n)
        if m is None: return None
        if clase in m: return m
        n += 1
CF = load('m-chatfiles.html')
FR['msgPdf'] = nostyle(need(msg_con(CF, 'tbc-bubble-pdf'), 'msgPdf'))
FR['msgImg'] = nostyle(need(msg_con(CF, 'tbc-bubble-img'), 'msgImg'))
FR['lightbox'] = nostyle(need(find(load('m-lightbox.html'), 'tbc-lightbox'), 'lightbox'))
FR['pendFile'] = nostyle(need(find(load('m-chatpend.html'), 'tbc-pendfile'), 'pendFile'))
FR['docsTab'] = nostyle(need(find(load('m-documentos.html'), 'tbc-expwrap'), 'docsTab'))
FR['histTab'] = nostyle(need(find(load('m-historial.html'), 'tbc-histtab'), 'histTab'))
# Modo PLANO de Documentos (capturas con la copropiedad demo en Plano, 2026-12-07): resumen sin carpetas, expediente
# en una lista con ACCESO y el modal de carga con el selector de acceso.
FR['docsTabPlano'] = nostyle(need(find(load('t-documentos-plano.html'), 'tbc-expwrap'), 'docsTabPlano'))
FR['xpdPlano'] = nostyle(need(find(load('t-expediente-plano.html'), 'xpd'), 'xpdPlano'))
FR['xpdPlanoCargar'] = nostyle(need(find(load('t-cargar-plano.html'), 'xpd'), 'xpdPlanoCargar'))
FR['texp'] = nostyle(need(find(load('st-texp.html'), 'texp-menu'), 'texp'))
FR['selbar'] = nostyle(need(find(load('st-selbar.html'), 'tb-selbar'), 'selbar'))
FR['ctxRow'] = nostyle(need(find(load('st-ctxrow.html'), 'ctx-menu'), 'ctxRow'))
FR['copia'] = nostyle(need(containing(load('m-copia.html'), 'tb-modal-bd', 'tbcopy'), 'copia'))
SFL = load('st-subfila.html')
FR['rowChild'] = nostyle(need(find(SFL, 'tb-row-child'), 'rowChild'))
FR['subAdd'] = nostyle(need(find(SFL, 'tb-subadd-row'), 'subAdd'))
FR['tagr2'] = nostyle(need(find(load('st-agrupar2-menu.html'), 'tagr-menu'), 'tagr2'))
FR['group1'] = nostyle(need(find(load('page-agrupada2.html'), 'tb-grp-lvl1'), 'group1'))
FR['filterpop2'] = nostyle(need(find(load('st-filtros2.html'), 'tb-filterpop'), 'filterpop2'))
FR['tord'] = nostyle(need(find(load('st-ordenar2.html'), 'tord-menu'), 'tord'))
FR['ecsEtapa'] = nostyle(need(find(load('m-etapa.html'), 'ecs-back'), 'ecsEtapa'))
FR['ecsEtiq'] = nostyle(need(find(load('m-etiq.html'), 'ecs-back'), 'ecsEtiq'))
FR['ecsPrio'] = nostyle(need(find(load('m-prio.html'), 'ecs-back'), 'ecsPrio'))
FR['gecEtapas'] = nostyle(need(find(load('m-etapas-gestor.html'), 'gec-pop'), 'gecEtapas'))
FR['popEtiq'] = nostyle(need(find(load('m-etiq-gestor.html'), 'tbfld-pop'), 'popEtiq'))
FR['popPrio'] = nostyle(need(find(load('m-prio-gestor.html'), 'tbfld-pop'), 'popPrio'))
FR['semana'] = nostyle(need(find(load('page-semana.html'), 'tcal'), 'semana'))
FR['gantt'] = nostyle(need(find(load('page-gantt2.html'), 'tg'), 'gantt'))
FR['tablerosWrap'] = nostyle(need(find(load('page-tableros.html'), 'tb-wrap'), 'tablerosWrap'))
FR['nuevoTablero'] = nostyle(need(containing(load('m-nuevo-tablero.html'), 'tb-modal-bd', 'Nombre del tablero'), 'nuevoTablero'))

# ================= limpieza de datos reales de la demo (privacidad) =================
del FR['ganttWrap']   # no se usa
# archivos: sin enlaces ni contenido real
for k in ['msgPdf', 'msgImg', 'lightbox']:
    v = re.sub(r'\s(href|src)="[^"]*"', ' \\1="#"', FR[k])
    v = re.sub(r'(<iframe class="tbc-bubble-pdf-fr")[^>]*>', r'\1 src="about:blank" tabindex="-1">', v)
    v = re.sub(r'title="Abrir [^"]*"', 'title="Abrir archivo"', v)
    v = re.sub(r'(<a class="tbc-bubble-file"[^>]*title=")[^"]*', r'\1archivo', v)
    v = re.sub(r'(<span class="tbc-bubble-fnm">)[^<]*', r'\1archivo', v)
    v = re.sub(r'alt="[^"]*"', 'alt=""', v)
    v = re.sub(r'(<div class="tbc-bubble-tx tbc-bubble-cap">)[^<]*', r'\1Mensaje', v)
    v = re.sub(r'(<span class="tbc-msg-au">)[^<]*', r'\1Admin', v)
    FR[k] = re.sub(r'(<div class="tb-ava tbc-msg-ava">)[^<]*', r'\1AD', v)
FR['pendFile'] = re.sub(r'(<span class="tbc-pendfile-nm">)[^<]*', r'\1archivo.pdf', FR['pendFile'])
FR['docsTab'] = re.sub(r'Expediente T-\d{4}-\d{4}', 'Expediente T-2026-0041', FR['docsTab'])
# modo plano: tarea, archivos y personas de la demo -> los del manual (la plantilla ajusta conteos y fechas)
for k in ['docsTabPlano', 'xpdPlano', 'xpdPlanoCargar']:
    v = re.sub(r'T-\d{4}-\d{4}( · [^<"”]*)?', lambda m: 'T-2026-0041' + (' · Cambio de luminarias pasillo torre 2' if m.group(1) else ''), FR[k])
    v = v.replace('CREDENCIALES-PRIVADO-no-subir', 'cotizacion-luminarias').replace('Screenshot_1', 'pasillo-torre2')
    v = re.sub(r'Admin Delegado[^<"]*', 'Jorge Pérez', v)
    FR[k] = re.sub(r'(<span class="xft-ava"[^>]*>)[^<]*', r'JP', v)
# historial: una sola entrada plantilla
h = FR['histTab']; its = []
n = 0
while True:
    o = find(h, 'tbc-log-i', n)
    if o is None: break
    its.append(o); n += 1
for x in its[1:]: h = h.replace(x, '', 1)
FR['histTab'] = re.sub(r'(<div class="tbc-log-t">)[^<]*', r'\1Evento', h)
FR['copia'] = re.sub(r'(<div class="tbcopy-src">Original: <b>)[^<]*', r'\1Tarea', FR['copia'])
FR['copia'] = re.sub(r'(placeholder="Título de la copia\.\.\." value=")[^"]*', r'\1', FR['copia'])
FR['rowChild'] = re.sub(r'(<div class="tb-row-t tb-editable"[^>]*>)[^<]*', r'\1Subtarea', FR['rowChild'])
FR['rowChild'] = re.sub(r'(<div class="tb-editable tb-row-desc-prev"[^>]*>)[^<]*', r'\1-', FR['rowChild'])
FR['rowChild'] = re.sub(r'(<span class="tb-row-num cod-key"[^>]*>)[^<]*', r'\1T-2026-0045', FR['rowChild'])
# etiquetas de la demo -> ejemplo
ETQ = ['Torre 2', 'Torre 1', 'Zonas comunes', 'Proveedor externo', 'Garantía', 'Urgente cliente', 'Consejo']
for k in ['ecsEtiq', 'popEtiq']:
    i = iter(ETQ)
    FR[k] = re.sub(r'(<span class="(?:tb-tag-tx|ecs-opt-txt)"[^>]*>)[^<]*', lambda m: m.group(1) + next(i, 'Etiqueta'), FR[k])
    i = iter(ETQ)
    FR[k] = re.sub(r'(<input class="ecs-opt-in"[^>]*value=")[^"]*', lambda m: m.group(1) + next(i, 'Etiqueta'), FR[k])
# etiquetas de la demo en cualquier otra plantilla (filas, etc.)
for k in FR:
    if k not in ('ecsEtiq', 'popEtiq'):
        FR[k] = re.sub(r'(<span class="tb-tag-tx"[^>]*>)[^<]*', r'\1Etiqueta', FR[k])
# tableros de proyecto: nombres de ejemplo
FR['tablerosWrap'] = re.sub(r'(<div class="tb-card-nom">)fachada', r'\1Proyecto fachada 2027', FR['tablerosWrap'])
FR['tablerosWrap'] = neutral_avatars(FR['tablerosWrap']) if 'neutral_avatars' in dir() else FR['tablerosWrap']
# semana y gantt: titulos de la demo -> neutros (el manual pone los suyos)
FR['semana'] = re.sub(r'(<div class="tcal-wev-t">)[^<]*', r'\1Tarea', FR['semana'])
FR['semana'] = re.sub(r'(<div class="tcal-wev-r">)[^<]*', r'\1Responsable', FR['semana'])
g = FR['gantt']
g = re.sub(r'(<span class="tg-task-t"[^>]*>)[^<]*', r'\1Tarea', g)
g = re.sub(r'(<span class="tg-bar-lbl">)[^<]*', r'\1Tarea', g)
g = re.sub(r'(<button class="tg-task-btn" title=")[^"]*', r'\1Tarea', g)
FR['gantt'] = re.sub(r'(<button class="tg-bar[^"]*"[^>]*title=")[^"]*', r'\1Tarea', g)

def all_of(h, cls):
    res, n = [], 0
    while True:
        o = find(h, cls, n)
        if o is None: return res
        res.append(o); n += 1

def neutral_avatars(s):
    # avatares del encabezado del tablero: nombres ficticios, en orden
    gente = iter([('Jorge Pérez', 'JP'), ('Laura Méndez', 'LM')] * 5)
    def sub(m):
        n, i = next(gente)
        return '%stitle="%s">%s<' % (m.group(1), n, i)
    return re.sub(r'(<div class="tb-ava" )title="[^"]*">[A-Z]{1,3}<', sub, s)

for k in ['head', 'cerrWrap', 'calWrap']:
    FR[k] = neutral_avatars(FR[k])

p = FR['respPill']
p = re.sub(r'(<span class="tb-asig-pill" title=")[^"]*', r'\1Jorge Pérez', p)
p = re.sub(r'(<span class="tb-asig-pill-nom">)[^<]*', r'\1Jorge Pérez', p)
FR['respPill'] = re.sub(r'(<span class="tb-ava tb-ava-sm">)[^<]*', r'\1JP', p)

# lista de Asignado: dos plantillas (sin sub / con sub) con nombres neutros
items = all_of(FR['lbxAsig'], 'lbx-it')
lst = find(FR['lbxAsig'], 'lbx-list')
it0 = items[0]
it1 = re.sub(r'(<span class="lbx-it-tx">)[^<]*', r'\1Jorge Pérez', items[1])
it1 = re.sub(r'(<span class="lbx-it-sub">)[^<]*', r'\1Administrativo', it1)
FR['lbxAsig'] = FR['lbxAsig'].replace(lst, lst[:lst.index('>') + 1] + it0 + it1 + '</div>')

# chat de la ficha: un mensaje de otro y uno propio, sin archivos ni textos reales
for k in [x for x in FR if x.startswith('ficha_')]:
    f = FR[k]
    chat = find(f, 'tbc-chat')
    if chat:
        msgs = all_of(chat, 'tbc-msg')
        sin_arch = [m for m in msgs if 'has-file' not in m]
        mine = next((m for m in sin_arch if 'tbc-msg mine' in m), None)
        other = next((m for m in sin_arch if 'tbc-msg mine' not in m), None) or (mine.replace('tbc-msg mine', 'tbc-msg', 1) if mine else '')
        def neu(m):
            m = re.sub(r'(<span class="tbc-msg-au">)[^<]*', r'\1Admin', m)
            m = re.sub(r'(<div class="tbc-bubble-tx">)[^<]*', r'\1Mensaje', m)
            return re.sub(r'(<div class="tb-ava tbc-msg-ava">)[^<]*', r'\1AD', m)
        new = chat[:chat.index('>') + 1] + neu(other or '') + neu(mine or '') + '</div>'
        f = f.replace(chat, new)
    f = re.sub(r'(<div class="sp-chip-nom">)[^<]*', r'\1Admin', f)
    f = re.sub(r'(<span class="sp-chip-ava">)[^<]*', r'\1AD', f)
    f = re.sub(r'(<span class="tbc-mencion-nm">)[^<]*', r'\1Laura Méndez', f)
    f = re.sub(r'(<span class="tb-ava tbc-mencion-ava">)[^<]*', r'\1LM', f)
    f = re.sub(r'(<div class="tb-row-t tb-editable"[^>]*>)[^<]*', r'\1Subtarea', f)
    f = re.sub(r'(<span class="tb-row-resp-empty">)[^<]*', r'\1Sin asignar', f)
    f = re.sub(r'(<span class="tb-asig-pill-nom">)[^<]*', r'\1Jorge Pérez', f)
    FR[k] = f

# resultados del Directorio: una plantilla "Aqui" y una "Traer", neutras
r = FR['cdirR']
items = all_of(r, 'sp-item')
aqui = next(i for i in items if 'sp-badge--aqui' in i)
traer = next(i for i in items if 'sp-badge--traer' in i)
def neu_item(i):
    i = re.sub(r'(<span class="sp-item-nom">)[^<]*', r'\1Tercero', i)
    i = re.sub(r'(<span class="sp-item-ava">)[^<]*', r'\1TE', i)
    i = re.sub(r'(<span class="sp-item-otra">)[^<]*', r'\1· en Otra copropiedad', i)
    return re.sub(r'(<span class="sp-item-meta">)[^<]*', r'\1NIT ****0000', i)
lst = find(r, 'sp-list')
nueva = find(lst, 'sp-nueva')
FR['cdirR'] = r.replace(lst, lst[:lst.index('>') + 1] + neu_item(aqui) + neu_item(traer) + nueva + '</div>')
for k in ['cdirR', 'cdirV']:
    FR[k] = re.sub(r'(<div class="cdir-head">)[^<]*', r'\1Proveedor', FR[k])

# cerrados: una sola fila plantilla
c = FR['cerrWrap']; rows = all_of(c, 'tb-cerr-row')
for x in rows[1:]: c = c.replace(x, '', 1)
c = re.sub(r'(<td class="tb-cerr-tit">)[^<]*', r'\1Tarea', c)
FR['cerrWrap'] = c

# calendario: eventos de la demo -> neutros (el manual pone los suyos)
FR['calWrap'] = re.sub(r'(<button class="tcal-ev "[^>]*title=")[^"]*("[^>]*>)[^<]*', r'\1Tarea\2Tarea', FR['calWrap'])

# Textos que la app corrigio despues de las capturas (tildes, 2026-12-03; verificados en la app). Se aplican a
# todos los fragmentos para no recapturar estados que solo cambiaron de texto.
TEXTOS = [
    ('>TITULO<', '>TÍTULO<'), ('>DESCRIPCION<', '>DESCRIPCIÓN<'), ('>CODIGO<', '>CÓDIGO<'),
    ('"TITULO"', '"TÍTULO"'), ('"DESCRIPCION"', '"DESCRIPCIÓN"'), ('"CODIGO"', '"CÓDIGO"'),
    ('>Titulo<', '>Título<'), ('>Descripcion<', '>Descripción<'), ('>Codigo<', '>Código<'),
    ('>esta vacio<', '>está vacío<'), ('>no esta vacio<', '>no está vacío<'), ('>despues de<', '>después de<'),
    ('Sin agrupacion aplicada.', 'Sin agrupación aplicada.'), ('Agregar agrupacion', 'Agregar agrupación'),
    ('Agrega una condicion', 'Agrega una condición'), ('Quitar condicion', 'Quitar condición'),
    ('Anade un comentario', 'Añade un comentario'), ('Elegir opcion...', 'Elegir opción...'),
    ('placeholder="Descripcion"', 'placeholder="Descripción"'),
    ('Conjunto Altos del Bosque', 'Conjunto de ejemplo'),   # privacidad: nombre de la copropiedad demo
]
for k in FR:
    for a, b in TEXTOS:
        FR[k] = FR[k].replace(a, b)

out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'capt', 'FR.json')
io.open(out, 'w', encoding='utf-8').write(json.dumps(FR, ensure_ascii=False))
print('FR', len(FR), 'claves,', sum(len(v) for v in FR.values()), 'bytes')
