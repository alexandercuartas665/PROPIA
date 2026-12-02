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

# ================= limpieza de datos reales de la demo (privacidad) =================
del FR['ganttWrap']   # no se usa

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


out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'capt', 'FR.json')
io.open(out, 'w', encoding='utf-8').write(json.dumps(FR, ensure_ascii=False))
print('FR', len(FR), 'claves,', sum(len(v) for v in FR.values()), 'bytes')
