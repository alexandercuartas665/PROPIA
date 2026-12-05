# Arma manuales/siniestros/manual-siniestros.html (copia fiel) desde la plantilla, FR.json y las reglas CSS
# capturadas (capt-siniestros/rules-*.json, unidas por clave de regla: la ultima captura gana).
import io, os, re, json, glob, shutil

S = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(S))
CAP = os.path.join(S, 'capt-siniestros')
OUT_DIR = os.path.join(REPO, 'manuales', 'siniestros')
ASSETS = os.path.join(OUT_DIR, 'assets')
WEB = os.path.join(REPO, 'src', 'Propia.Web', 'wwwroot')

tpl = io.open(os.path.join(S, 'manual-siniestros.tpl.html'), encoding='utf-8').read()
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


# CSS que la app cambio DESPUES de capturar (olas 1-2 de Siniestros): gestor de estados mas ancho, la etiqueta del
# estado de las tarjetas sin cortarse y los elementos del historial como enlace.
css = css.replace('.gec-pop { position: fixed; z-index: 4001; width: 400px;', '.gec-pop { position: fixed; z-index: 4001; width: 540px;')
css += chr(10) + chr(10).join([
    '.seg-card-top { flex-wrap: wrap; }',
    '.seg-card-top .seg-card-aseg { min-width: 0; flex: 1 1 150px; }',
    '.seg-card-top .sin-est { flex-shrink: 0; }',
    '.hrp-item { color: inherit; text-decoration: none; }',
])


def js(o):
    return json.dumps(o, ensure_ascii=False).replace('</', '<\\/')


html = tpl.replace('/*@@GUIDECSS@@*/', guide).replace('/*@@FR@@*/', js(FR)).replace('/*@@APPCSS@@*/', js(css))
assert '@@' not in html.replace('@@media', '')

os.makedirs(ASSETS, exist_ok=True)
for f in ['uicons-regular-rounded.woff2', 'uicons-solid-rounded.woff2']:
    shutil.copyfile(os.path.join(WEB, 'assets', 'libs', 'flaticon', 'webfonts', f), os.path.join(ASSETS, f))
shutil.copyfile(os.path.join(WEB, 'img', 'brand', 'logo-normal.png'), os.path.join(ASSETS, 'logo-normal.png'))
# imagen del informe de ejemplo que reemplaza al visor del PDF subido
shutil.copyfile(os.path.join(CAP, 'pdf', 'informe-ejemplo.png'), os.path.join(ASSETS, 'informe-ejemplo.png'))
io.open(os.path.join(OUT_DIR, 'manual-siniestros.html'), 'w', encoding='utf-8', newline='\n').write(html)
print('manual', len(html), 'bytes; css', len(css), 'reglas', len(reglas), '; FR', len(js(FR)))
