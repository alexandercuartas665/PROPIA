# Arma FR (pantallas reales de la app) para el manual de Siniestros, sin datos de la demo.
# Las capturas viven en capt-siniestros/ (no versionado). Mismo metodo que build_fr_servicios.py: cada pantalla es el
# contenido COMPLETO del area de trabajo (.app-wrapper) en un estado real de la app: los datos que se ven son
# los de la prueba en runtime (siniestros inventados); aqui se reemplaza lo que venga de la demo (equipos, zonas, polizas).
import io, os, re, json, sys
os.environ.setdefault('MANUAL_CAPT', 'capt-siniestros')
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
    ('admin@demo.propia', 'Administración'),
    ('Admin Delegado Demo', 'Administración'), ('value="Planta"', 'value="Ascensor torre 1"'),
    # equipos y zonas de la demo
    ('Planta Electrica Demo', 'Planta eléctrica'), ('Bomba Demo', 'Bomba de agua 2'), ('Gimnasio Demo', 'Gimnasio'),
    ('Salon Demo', 'Salón social'), ('Base soporte', 'Cuarto técnico'), ('>Planta<', '>Ascensor torre 1<'), ('>G<', '>Parqueadero<'),
    ('SER-D1', 'B2-0457'), ('Cuarto bombas', 'Cuarto de bombas'),
    # polizas de la demo (aseguradoras y numeros) -> ficticias
    ('AR-2025-4471', 'TR-2026-1001'), ('Seguros Bolivar', 'Aseguradora Andina'),
    ('RCE-88123', 'RC-2026-2002'), ('SURA', 'Seguros del Valle'),
    ('MAQ-2024-0099', 'RM-2025-3003'), ('Mapfre', 'Protección Total'),
    ('MANEJO-5521', 'MG-2026-4004'), ('AXA Colpatria', 'Seguros Central'),
    ('VID-7788', 'VG-2025-5005'), ('Previsora Seguros', 'Aseguradora Nacional'),
    ('AUTO-3310', 'AU-2026-6006'), ('Liberty Seguros', 'Seguros Unión'),
]


def limpiar(h):
    for a, b in REEMPLAZOS:
        h = h.replace(a, b)
    h = re.sub(r'<!--.*?-->', '', h, flags=re.S)
    h = re.sub(r'\s(_bl_[\w-]+)="[^"]*"', '', h)
    h = re.sub(r'PKPVU[A-Z]', 'LA7K2M', h)
    h = re.sub(r'href="/uploads/[^"]*"', 'href="#"', h)
    # visor del PDF subido -> imagen de ejemplo del mismo informe (el archivo real no viaja al manual)
    h = re.sub(r'<iframe class="dap-viewer-pdf"[^>]*></iframe>', '<img class="dap-viewer-pdf" src="assets/informe-ejemplo.png" alt="Informe técnico" style="object-fit:contain;background:#525659">', h)
    h = re.sub(r'value="C:\\fakepath\\[^"]*"', '', h)
    h = re.sub(r'\n\s+', '\n', h)
    return h


FR = {'P': {}}

# ---------------- shell: la app con el area de trabajo vacia ----------------
T = load('page-tres-final.html')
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
    if not fn.endswith('.html'):
        continue
    h = load(fn)
    a = find(h, 'app-wrapper')
    if a is None:
        print('sin app-wrapper:', fn)
        continue
    h = inner(a)
    if fn == 'page-tarea.html':
        # de Tareas solo la ficha de la tarea (el tablero trae las tareas de la demo)
        h = need(find(h, 'tb-modal-bd'), 'tb-modal-bd')
    # los <style> de los componentes ya estan en las reglas recolectadas (APPCSS)
    h = re.sub(r'<style.*?</style>', '', h, flags=re.S)
    FR['P'][fn[:-5]] = limpiar(h)

# ---------------- textos que la app corrigio DESPUES de capturar (olas 1-2 de Siniestros, 2026-12-05) ----------------
TEXTOS = [
    ('El siniestro ocurrio el', 'El siniestro ocurrió el'), ('fuera de la vigencia de la poliza', 'fuera de la vigencia de la póliza'),
    ('>Abrir en pestana<', '>Abrir en pestaña<'), ('Vacio = &quot;', 'Vacío = &quot;'), ('Vacio = "', 'Vacío = "'),
    ('Texto corto de una linea', 'Texto corto de una línea'), ('>Numero<', '>Número<'), ('placeholder="sin limite"', 'placeholder="sin límite"'),
    ('>Max. caracteres<', '>Máx. caracteres<'),
]
for k in list(FR['P']):
    for a_, b_ in TEXTOS:
        FR['P'][k] = FR['P'][k].replace(a_, b_)

# ---------------- avisos (toast): solo donde son del paso (en Siniestros no se ocultan solos) ----------------
AVISOS_VIGENTES = {'page-uno', 'page-dos', 'm-nuevo-error-poliza'}
for k in list(FR['P']):
    if k not in AVISOS_VIGENTES:
        FR['P'][k] = re.sub(r'<div class="seg-toast[^"]*">[^<]*</div>', '', FR['P'][k])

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
    for k in FR['P']:
        FR['P'][k] = priv(FR['P'][k])

io.open(OUT, 'w', encoding='utf-8').write(json.dumps(FR, ensure_ascii=False))
print('FR', len(FR['P']), 'pantallas,', len(json.dumps(FR, ensure_ascii=False)), 'bytes')
