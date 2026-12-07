# Arma FR (fragmentos reales de la app) para el manual de Contratos, sin datos de la demo.
# Las capturas viven en capt-contratos/ (no versionado). Los datos que se ven en el manual los pone la
# plantilla (manual-contratos.tpl.html); aqui solo se guarda la ESTRUCTURA (marcado + clases).
import io, os, re, json, sys
os.environ.setdefault('MANUAL_CAPT', 'capt-contratos')
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from frag import load, find, CAP

OUT = os.path.join(CAP, 'FR.json')


def nostyle(s):
    s = re.sub(r'<style.*?</style>', '', s or '', flags=re.S)
    s = re.sub(r'\s(id|_bl_[\w-]+)="[^"]*"', '', s)
    s = re.sub(r'\n\s+', '\n', s)
    return s


def need(x, what):
    if not x:
        raise SystemExit('FALTA fragmento: ' + what)
    return x


def sin_opciones(s):
    """Vacia los <select> (la plantilla pone las opciones de ejemplo). Conserva SOLO la primera opcion si es
    un marcador ("- Nada -", "- Tipo -"...), que es texto de la app y no dato de la demo."""
    def f(m):
        ops = re.findall(r'<option\b[^>]*>[^<]*</option>', m.group(2))
        keep = ops[0] if ops and re.search(r'>\s*-\s', ops[0]) else ''
        keep = re.sub(r'\sselected=""', '', keep)
        return m.group(1) + keep + m.group(3)
    return re.sub(r'(<select\b[^>]*>)(.*?)(</select>)', f, s, flags=re.S)


def sin_valores(s):
    """Quita value="..." de los inputs (la plantilla pone los valores)."""
    s = re.sub(r'(<input\b[^>]*?)\svalue="[^"]*"', r'\1', s)
    s = re.sub(r'(<textarea\b[^>]*>).*?(</textarea>)', r'\1\2', s, flags=re.S)
    return s


def vaciar(h, cls, relleno=''):
    """Deja vacio el contenido del primer elemento con clase cls."""
    o = find(h, cls)
    if o is None:
        return h
    ini = o.index('>') + 1
    cierre = o.rindex('</')
    return h.replace(o, o[:ini] + relleno + o[cierre:], 1)


def primero_hijo(h, cls):
    """outer del primer elemento con clase cls (para usar como molde)."""
    return find(h, cls)


FR = {}

# ---------------- pagina: shell + piezas de la tabla ----------------
T = load('page-tabla.html')
wrap = need(find(T, 'srv-wrap'), 'srv-wrap')
shell = T.replace(wrap, '@@PAGE@@', 1)
# fuera los modales/overlays que hubiera en la captura
shell = re.sub(r'<div class="srv-ov"></div>', '', shell)
shell = nostyle(shell)
shell = re.sub(r'(jueves|miércoles|martes|lunes|viernes), \d\d de diciembre de 2026', 'jueves, 03 de diciembre de 2026', shell)
shell = re.sub(r'<img class="cs-logo"[^>]*>', '<span class="cs-logo" style="display:inline-grid;place-items:center;background:#E9E4FB;color:#6D4FE3;font-weight:800">LA</span>', shell)
shell = shell.replace('/img/brand/logo-normal.png', 'assets/logo-normal.png')
shell = re.sub(r'(<span class="ht-badge"[^>]*>)\s*\d+\s*(</span>)', r'\g<1>4\2', shell)
shell = re.sub(r'(<span class="cs-nombre">)[^<]*(</span>)', r'\1Conjunto Residencial Los Almendros\2', shell)
shell = re.sub(r'(<span class="cs-cod"[^>]*>)[^<]*(</span>)', r'\1LA7K2M\2', shell)
FR['shell'] = shell.replace('@@PAGE@@', '<div id="__page"></div>') + '<div id="__ov"></div>'

FR['head'] = nostyle(need(find(T, 'srv-head'), 'srv-head'))
FR['filtros'] = nostyle(need(find(T, 'ctr-filtros'), 'ctr-filtros'))
FR['topscroll'] = nostyle(need(find(T, 'ctr-topscroll'), 'ctr-topscroll'))
tb = need(find(T, 'ctr-tablebox'), 'ctr-tablebox')
tb = re.sub(r'<thead\b[^>]*>.*?</thead>', '<thead><tr data-thr=""></tr></thead>', tb, flags=re.S)
tb = re.sub(r'(<tbody\b[^>]*>).*?(</tbody>)', r'\1\2', tb, flags=re.S)
FR['tablebox'] = nostyle(tb)
ths = re.findall(r'<th\b.*?</th>', wrap, flags=re.S)
FR['thSel'] = nostyle(ths[0])
FR['thExp'] = nostyle(ths[1])
FR['thCol'] = nostyle(next(t for t in ths if 'data-clave="tipocontrato"' in t))
FR['thAdd'] = nostyle(ths[-1])
fila = need(find(T, 'ctr-row'), 'ctr-row')
tds = re.findall(r'<td\b.*?</td>', fila, flags=re.S)
FR['tdSel'] = nostyle(tds[0])
FR['tdExp'] = nostyle(tds[1])
FR['tdTerc'] = nostyle(next(t for t in tds if 'ctr-terc' in t))
FR['tdEtapa'] = nostyle(sin_opciones(next(t for t in tds if 'ctr-etsel' in t)))
FR['cta'] = nostyle(need(find(T, 'ctr-cta-row'), 'cta'))

# ---------------- tarjetas ----------------
K = load('page-tarjetas.html')
kcol = need(find(K, 'ctr-kcol'), 'ctr-kcol')
FR['kcard'] = nostyle(need(find(kcol, 'ctr-kcard'), 'kcard'))
FR['kcol'] = nostyle(vaciar(kcol, 'ctr-kcol-body'))
FR['kanban'] = '<div class="ctr-kanban"></div>'
kwrap = need(find(K, 'srv-wrap'), 'srv-wrap tarjetas')
FR['filtrosK'] = nostyle(need(find(kwrap, 'ctr-filtros'), 'filtros tarjetas'))

# ---------------- menus y estados de la tabla ----------------
FR['ctxCol'] = nostyle(need(find(load('st-colmenu.html'), 'ctx-menu'), 'ctx col'))
FR['ctxColFx'] = nostyle(need(find(load('st-colmenu-fx.html'), 'ctx-menu'), 'ctx col fx'))
FR['ctxColPropio'] = nostyle(need(find(load('st-colmenu-propio.html'), 'ctx-menu'), 'ctx col propio'))
FR['ctxRow'] = nostyle(need(find(load('st-ctxrow.html'), 'ctx-menu'), 'ctx row'))
FR['fpop'] = nostyle(need(find(load('st-filtros.html'), 'ctr-fpop'), 'fpop'))
fp2 = need(find(load('st-filtros2.html'), 'ctr-fpop'), 'fpop2')
reglas = re.findall(r'<div class="ctr-frule">.*?</button></div>', fp2, flags=re.S)
FR['frule1'] = nostyle(sin_opciones(reglas[0]))
FR['frule2'] = nostyle(sin_opciones(reglas[1]))
FR['fpopFoot'] = nostyle(need(find(fp2, 'ctr-fpop-foot'), 'fpop foot'))
FR['tord'] = nostyle(need(find(load('st-ordenar.html'), 'tord-menu'), 'tord'))
FR['tord2'] = nostyle(sin_opciones(need(find(load('st-ordenar2.html'), 'tord-menu'), 'tord2')))
FR['tagr'] = nostyle(need(find(load('st-agrupar.html'), 'tagr-menu'), 'tagr'))
FR['tagr2'] = nostyle(sin_opciones(need(find(load('st-agrupar2.html'), 'tagr-menu'), 'tagr2')))
FR['tcol'] = nostyle(need(find(load('st-columnas.html'), 'tcol-menu'), 'tcol'))
FR['colspop'] = nostyle(need(find(load('st-campos.html'), 'ctr-colspop'), 'colspop'))
FR['texp'] = nostyle(need(find(load('st-texp.html'), 'texp-menu'), 'texp'))
FR['selbar'] = nostyle(need(find(load('st-selbar.html'), 'ctr-selbar'), 'selbar'))
G = load('page-agrupada.html')
FR['grp'] = nostyle(need(find(G, 'tgrt-hd'), 'grp'))
A = load('st-alta.html')
alta = need(find(A, 'ctr-newrow'), 'alta')
atds = re.findall(r'<td\b.*?</td>', nostyle(alta), flags=re.S)
FR['altaTr'] = re.sub(r'(<tr\b[^>]*>).*', r'\1</tr>', nostyle(alta).split('<td')[0], flags=re.S)
FR['altaSel'] = atds[0]
FR['altaExp'] = atds[1]
FR['altaSelect'] = sin_opciones(next(t for t in atds if '<select class="ctr-inp"' in t))
FR['altaTerc'] = sin_valores(next(t for t in atds if 'ctr-terc-sel' in t))
FR['altaTxt'] = sin_valores(next(t for t in atds if re.search(r'<input class="ctr-inp" [^>]*placeholder', t) and 'type=' not in t))
FR['altaFecha'] = sin_valores(next(t for t in atds if 'type="date"' in t))
FR['altaNum'] = sin_valores(next(t for t in atds if 'ctr-inp-r' in t))
FR['altaUlt'] = atds[-1]
FR['hint'] = nostyle(need(find(A, 'tbl-nf-hintrow'), 'hint'))

# ---------------- formulario / ficha del contrato ----------------
def modal(fn):
    h = load(fn)
    m = need(find(h, 'srv-modal'), 'srv-modal ' + fn)
    return nostyle(sin_valores(sin_opciones(m)))

FR['ov'] = '<div class="srv-ov"></div>'
FR['mNuevo'] = modal('m-nuevo.html')
FR['mFicha'] = modal('m-ficha-contrato.html')
FR['mDocs'] = modal('m-ficha-documentos.html')
FR['mHist'] = modal('m-ficha-historial.html')
FR['mChat'] = modal('m-ficha-chat.html')
FR['mIaLeyendo'] = modal('m-ia-leyendo.html')
FR['mIaListo'] = modal('m-ia-listo.html')
FR['mIaVarios'] = modal('m-ia-varios.html')
FR['spPop'] = nostyle(need(find(load('st-sp-buscar.html'), 'sp-pop'), 'sp-pop'))
FR['spEmpresa'] = nostyle(sin_valores(need(find(load('m-sp-empresa.html'), 'sp-modal-bd'), 'sp empresa')))
FR['spPersona'] = nostyle(sin_valores(sin_opciones(need(find(load('m-sp-persona.html'), 'sp-modal-bd'), 'sp persona'))))
X = load('m-expediente.html')
FR['xpd'] = nostyle(need(find(X, 'xpd'), 'xpd'))
FR['xpdCtx'] = nostyle(need(find(load('m-expediente-ctx.html'), 'ctx-menu'), 'xpd ctx'))
# Modo PLANO de Documentos (capturas con la copropiedad demo en Plano, 2026-12-07): resumen sin carpetas, expediente
# en una lista con ACCESO y el modal de carga con el selector de acceso (subcarpeta + acceso).
FR['mDocsPlano'] = modal('m-ficha-documentos-plano.html')
FR['xpdPlano'] = nostyle(need(find(load('m-expediente-plano.html'), 'xpd'), 'xpd plano'))
FR['xpdPlanoCargar'] = nostyle(need(find(load('m-cargar-plano.html'), 'xpd'), 'xpd plano cargar'))
for k in ['xpd', 'mDocsPlano', 'xpdPlano', 'xpdPlanoCargar']:
    v = FR[k].replace('23-09-0269', 'CT-0000').replace('Carlos Alberto Lozano Escobar', 'Nombre de ejemplo')
    FR[k] = v.replace('CONTRATO DE IMPLEMENTACION DE REQUISITOS LEGALES', 'CONTRATO FIRMADO')
P = load('m-programar.html')
FR['prog'] = nostyle(sin_valores(sin_opciones(need(find(P, 'propia-modal-backdrop'), 'programar'))))
FR['progMensual'] = nostyle(sin_valores(sin_opciones(need(find(load('m-programar-mensual.html'), 'propia-modal-backdrop'), 'programar mensual'))))
for k in ['base', 'lista', 'fx0', 'fx1', 'fx2']:
    FR['ccm_' + k] = nostyle(need(find(load('m-ccm-%s.html' % k), 'ccm-back'), 'ccm ' + k))
FR['ecs'] = nostyle(sin_valores(need(find(load('m-editar-categoria.html'), 'ecs-back'), 'ecs')))
FR['ecsG'] = nostyle(sin_valores(need(find(load('m-gestionar-colores.html'), 'ecs-gback'), 'ecs gestor')))
for k, fn in [('cfmCampo', 'm-eliminar-campo.html'), ('cfmVarios', 'm-eliminar-varios.html'), ('cfmBorradores', 'm-cerrar-borradores.html')]:
    FR[k] = nostyle(need(find(load(fn), 'propia-modal-backdrop'), k))

# ---------------- otras pantallas ----------------
D = load('page-dashboard.html')
FR['dshCard'] = nostyle(need(next((find(D, 'dsh-card', i) for i in range(40) if find(D, 'dsh-card', i) and 'Contratos y pólizas por vencer' in find(D, 'dsh-card', i)), None), 'dsh card'))
R = load('m-reporte-contratos.html')
FR['repModal'] = nostyle(need(find(R, 'propia-modal-backdrop'), 'reporte'))
N = load('st-notificaciones.html')
FR['notifPanel'] = nostyle(need(find(N, 'ht-panel'), 'notif'))
FR['notifItem'] = nostyle(need(find(N, 'ht-item'), 'notif item'))

# ---------------- limpieza de datos de la demo ----------------
# 1) listas de datos: se deja UN molde (la plantilla llena con datos de ejemplo)
def dejar_primero(h, cls_item):
    items = []
    n = 0
    while True:
        o = find(h, cls_item, n)
        if o is None:
            break
        items.append(o)
        n += 1
    for o in items[1:]:
        h = h.replace(o, '', 1)
    return h

FR['notifPanel'] = vaciar(FR['notifPanel'], 'ht-panel-list')
for k, cls in [('dshCard', 'dsh-item'), ('spPop', 'sp-item'), ('repModal', 'cpv-pill'), ('repModal', 'cpv-bar-row')]:
    FR[k] = dejar_primero(FR[k], cls)
FR['repModal'] = re.sub(r'(<tbody>)(<tr>.*?</tr>).*?(</tbody>)', r'\1\2\3', FR['repModal'], flags=re.S)
for k in ('prog', 'progMensual'):
    labs = re.findall(r'<label class="ptm-persona[^"]*">.*?</label>', FR[k], flags=re.S)
    for l in labs[1:]:
        FR[k] = FR[k].replace(l, '', 1)

# 2) nombres, codigos, numeros y correos que existen en la base de desarrollo (nombres-demo.txt, ver README)
lista = os.path.join(CAP, 'nombres-demo.txt')
if os.path.exists(lista):
    vals = set()
    for n in io.open(lista, encoding='utf-8'):
        n = n.strip()
        if not n:
            continue
        multi = ' ' in n and len(n) >= 8
        codigo = ' ' not in n and len(n) >= 6 and (re.search(r'\d', n) or re.fullmatch(r'[A-Z0-9]{6,}', n)) and not re.fullmatch(r'\d{1,4}', n)
        correo = '@' in n
        if multi or codigo or correo:
            vals.add(n)
    orden = sorted(vals, key=len, reverse=True)
    for k in list(FR):
        h = FR[k]
        for n in orden:
            if n in h:
                h = h.replace(n, 'usuario@ejemplo.co' if '@' in n else ('X-0000' if ' ' not in n else 'Nombre de ejemplo'))
        FR[k] = h

# 3) textos que la app corrigio DESPUES de capturar (migracion TildesListasContratos, 2026-12-04):
#    se ajustan aqui en vez de recapturar. Solo textos exactos entre etiquetas o en title=.
TEXTOS = [
    ('>En tramite<', '>En trámite<'),
    ('>Pendiente aprobacion asamblea<', '>Pendiente aprobación asamblea<'),
    ('>Prestacion de servicios<', '>Prestación de servicios<'),
    ('>Administracion<', '>Administración<'),
    ('>Asesoria<', '>Asesoría<'),
    ('>Jardineria<', '>Jardinería<'),
    ('>Servicios publicos<', '>Servicios públicos<'),
    ('>Debito automatico<', '>Débito automático<'),
    ('>Energia<', '>Energía<'),
    ('Vigente, En renovacion, Vencido', 'Vigente, En renovación, Vencido'),
]
for k in list(FR):
    for a, b in TEXTOS:
        FR[k] = FR[k].replace(a, b)

io.open(OUT, 'w', encoding='utf-8').write(json.dumps(FR, ensure_ascii=False))
print('FR', len(FR), 'piezas,', sum(len(v) for v in FR.values()), 'bytes')
