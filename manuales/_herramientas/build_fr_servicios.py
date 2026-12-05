# Arma FR (pantallas reales de la app) para el manual de Servicios publicos, sin datos de la demo.
# Las capturas viven en capt-servicios/ (no versionado). A diferencia de Contratos, cada pantalla es el
# contenido COMPLETO del area de trabajo (.app-wrapper) en un estado real de la app: los datos que se ven son
# los de la prueba en runtime (servicios y facturas inventados); aqui solo se reemplaza lo que venga de la demo.
import io, os, re, json, sys
os.environ.setdefault('MANUAL_CAPT', 'capt-servicios')
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from frag import load, find, CAP

OUT = os.path.join(CAP, 'FR.json')


def need(x, what):
    if not x:
        raise SystemExit('FALTA fragmento: ' + what)
    return x


def inner(outer):
    return outer[outer.index('>') + 1:outer.rindex('</')]


# Textos de la demo -> datos de ejemplo. El servicio de energia de la demo (prestador y contrato reales) se
# reemplaza por uno ficticio; la copropiedad demo por la de los manuales.
REEMPLAZOS = [
    ('Conjunto Altos del Bosque', 'Conjunto Residencial Los Almendros'),
    ('EMCALI', 'ENERCOL S.A. E.S.P.'),
    ('133611', '7700112233'),
    ('value="Energia"', 'value="Energía portería"'),
    ('>Energia<', '>Energía portería<'),
    ('Energia · referencia', 'Energía portería · referencia'),
    ('PKPVUR', 'LA7K2M'),
]


def limpiar(h):
    for a, b in REEMPLAZOS:
        h = h.replace(a, b)
    h = re.sub(r'<!--.*?-->', '', h, flags=re.S)
    h = re.sub(r'\s(_bl_[\w-]+)="[^"]*"', '', h)
    h = re.sub(r'href="/uploads/[^"]*"', 'href="#"', h)
    h = re.sub(r'value="C:\\fakepath\\[^"]*"', '', h)
    h = re.sub(r'\n\s+', '\n', h)
    return h


FR = {'P': {}}

# ---------------- shell: la app con el area de trabajo vacia ----------------
T = load('page-config-6.html')
aw = need(find(T, 'app-wrapper'), 'app-wrapper')
ini = aw[:aw.index('>') + 1]
shell = T.replace(aw, ini.replace('class="app-wrapper', 'id="__page" class="app-wrapper') + '</div>', 1)
shell = re.sub(r'<style.*?</style>', '', shell, flags=re.S)
shell = re.sub(r'<img class="cs-logo"[^>]*>', '<span class="cs-logo" style="display:inline-grid;place-items:center;background:#E9E4FB;color:#6D4FE3;font-weight:800">LA</span>', shell)
shell = shell.replace('/img/brand/logo-normal.png', 'assets/logo-normal.png')
shell = re.sub(r'(<span class="ht-badge"[^>]*>)\s*\d+\s*(</span>)', r'\g<1>4\2', shell)
shell = re.sub(r'(<span class="cs-nombre">)[^<]*(</span>)', r'\1Conjunto Residencial Los Almendros\2', shell)
shell = re.sub(r'(<span class="cs-cod"[^>]*>)[^<]*(</span>)', r'\1LA7K2M\2', shell)
FR['shell'] = limpiar(shell) + '<div id="__ov"></div>'

# ---------------- pantallas ----------------
for fn in sorted(os.listdir(CAP)):
    if not fn.endswith('.html') or fn == 'page-dashboard.html':
        continue
    h = load(fn)
    a = find(h, 'app-wrapper')
    if a is None:
        print('sin app-wrapper:', fn)
        continue
    FR['P'][fn[:-5]] = limpiar(inner(a))

# ---------------- textos que la app corrigio DESPUES de capturar (olas 1-2, 2026-12-05) ----------------
# Se ajustan aqui en vez de recapturar. Cada cambio se verifico en la app antes de reflejarlo en el manual.
TEXTOS = [
    ('Energía EPM (sobre el tope)', 'Energía (sobre el tope)'),
    ('>Si, eliminar<', '>Sí, eliminar<'),
]
AVISOS_VIGENTES = {   # pantallas donde el aviso (toast) es del paso; en las demas era un aviso viejo que no se ocultaba
    'page-recibos-registrado', 'page-recibos-sin-recibos', 'st-alerta-toast', 'st-cola-es-nuestro',
    'page-recibos-acueducto-2', 'st-alta-sin-ref',
}
for k in list(FR['P']):
    h = FR['P'][k]
    for a, b in TEXTOS:
        h = h.replace(a, b)
    # fila de alta: Proximo pago y Ultimo recibo son automaticos
    h = h.replace('<td class="nf-mut" title="Se define en la ficha">En la ficha</td>', '@@AUTO@@')
    h = h.replace('@@AUTO@@', '<td class="nf-mut" title="Lo calcula el sistema con el día de pago">(auto)</td>', 1)
    h = h.replace('@@AUTO@@', '<td class="nf-mut" title="Sale de los recibos cargados">(auto)</td>')
    # clic derecho: "Insertar registro arriba/abajo" salieron (solo decian "aun no disponible")
    h = re.sub(r'<button type="button" class="ctx-it " role="menuitem"><i class="fi fi-rr-arrow-small-(?:up|down)"></i><span>Insertar registro (?:arriba|abajo)</span></button>', '', h)
    # ficha: el aviso de error va entre la cabecera y el cuerpo (antes quedaba al final, fuera de la vista)
    h = h.replace('<div class="srv-banner err" hidden=""></div>', '')
    m = re.search(r'<div class="srv-banner err">([^<]*)</div>', h)
    if m and 'spx-ficha' in h:
        h = h.replace(m.group(0), '', 1)
        h = h.replace('<div class="srv-modal-body">', '<div class="srv-banner err spx-ficha-err">' + m.group(1) + '</div><div class="srv-modal-body">', 1)
    # avisos viejos que ya no se verian (ahora se ocultan solos)
    if k not in AVISOS_VIGENTES:
        h = re.sub(r'<div class="dst-toast[^"]*">[^<]*</div>', '', h)
    FR['P'][k] = h
FR['P']['page-recibos-acueducto-2'] = re.sub(r'(<div class="dst-toast)[^"]*(">)[^<]*(</div>)',
    r'\1 \2Recibo de Acueducto zonas comunes (sep 2026) registrado a mano.\3', FR['P']['page-recibos-acueducto-2'])

# ---------------- Inicio: solo la tarjeta de alertas con la alerta de servicios ----------------
D = load('page-dashboard.html')
card = need(find(D, 'dsh-card--alertas'), 'dsh-card--alertas')
items = []
n = 0
while True:
    o = find(card, 'dsh-alerta', n)
    if o is None:
        break
    items.append(o)
    n += 1
mio = next(o for o in items if 'Recibo fuera de tope' in o)
for o in items:
    if o is not mio:
        card = card.replace(o, '', 1)
card = re.sub(r'Alertas críticas \(\d+\)', 'Alertas críticas (1)', card)
# etiqueta legible y enlace al modulo (olas 1-2: antes salia "Otro" y sin enlace)
card = re.sub(r'(<span class="dsh-alerta-tag">)[^<]*(</span>)', r'\1Servicios públicos\2', card)
card = re.sub(r'<strong>(Recibo fuera de tope[^<]*)</strong>', r'<a class="dsh-alerta-link" href="/servicios" title="Ir al módulo"><strong>\1</strong></a>', card)
FR['dshAlertas'] = limpiar(card)

# ---------------- privacidad: valores que existen en la base de desarrollo ----------------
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
    def priv(h):
        for n in orden:
            if n in h:
                h = h.replace(n, 'usuario@ejemplo.co' if '@' in n else ('X-0000' if ' ' not in n else 'Nombre de ejemplo'))
        return h
    FR['shell'] = priv(FR['shell'])
    FR['dshAlertas'] = priv(FR['dshAlertas'])
    for k in FR['P']:
        FR['P'][k] = priv(FR['P'][k])

io.open(OUT, 'w', encoding='utf-8').write(json.dumps(FR, ensure_ascii=False))
print('FR', len(FR['P']), 'pantallas,', len(json.dumps(FR, ensure_ascii=False)), 'bytes')
