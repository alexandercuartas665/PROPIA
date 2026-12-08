# Arma manuales/seguros/manual-seguros.html (copia fiel) desde la plantilla, FR.json y las reglas CSS
# capturadas (capt-seguros/rules-*.json, unidas por texto de regla).
import io, os, re, json, glob, shutil

S = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(S))
CAP = os.path.join(S, 'capt-seguros')
OUT_DIR = os.path.join(REPO, 'manuales', 'seguros')
ASSETS = os.path.join(OUT_DIR, 'assets')
WEB = os.path.join(REPO, 'src', 'Propia.Web', 'wwwroot')

tpl = io.open(os.path.join(S, 'manual-seguros.tpl.html'), encoding='utf-8').read()
pq = io.open(os.path.join(REPO, 'manuales', 'pqrsd', 'manual-pqrsd.html'), encoding='utf-8').read().split('\n')
assert pq[8].startswith(':root{') and pq[124].startswith('.done-card li') and pq[376].startswith('@media (max-width:980px)')
guide = '\n'.join(pq[8:125]) + '\n' + '\n'.join(pq[376:388])

FR = json.load(io.open(os.path.join(CAP, 'FR.json'), encoding='utf-8'))
reglas = {}   # texto de la regla -> orden (el menor visto)
for f in glob.glob(os.path.join(CAP, 'rules-*.json')):
    for orden, txt in json.load(io.open(f, encoding='utf-8')):
        reglas[txt] = min(int(orden), reglas.get(txt, 10 ** 12))
css = '\n'.join(t for t, _ in sorted(reglas.items(), key=lambda e: e[1]))
css = re.sub(r'url\("\.\./\.\./webfonts/(uicons-(?:regular|solid)-rounded)\.woff2"\)', r'url("assets/\1.woff2")', css)
css = re.sub(r',\s*url\("\.\./\.\./webfonts/[^"]+\.woff"\)\s*format\("woff"\)', '', css)


# Reglas de elementos que no estaban en pantalla al capturar: el aviso rojo de la fila de alta (se oculto antes de
# la captura y se repone en build_fr_seguros.py).
css += chr(10) + '.seg-toast--error { background: var(--propia-danger); box-shadow: 0 6px 18px rgba(215,38,61,.28); }'


def js(o):
    return json.dumps(o, ensure_ascii=False).replace('</', '<\\/')


html = tpl.replace('/*@@GUIDECSS@@*/', guide).replace('/*@@FR@@*/', js(FR)).replace('/*@@APPCSS@@*/', js(css))
assert '@@' not in html.replace('@@media', '')

os.makedirs(ASSETS, exist_ok=True)
for f in ['uicons-regular-rounded.woff2', 'uicons-solid-rounded.woff2']:
    shutil.copyfile(os.path.join(WEB, 'assets', 'libs', 'flaticon', 'webfonts', f), os.path.join(ASSETS, f))
shutil.copyfile(os.path.join(WEB, 'img', 'brand', 'logo-normal.png'), os.path.join(ASSETS, 'logo-normal.png'))
io.open(os.path.join(OUT_DIR, 'manual-seguros.html'), 'w', encoding='utf-8', newline='\n').write(html)
print('manual', len(html), 'bytes; css', len(css), 'reglas', len(reglas), '; FR', len(js(FR)))
