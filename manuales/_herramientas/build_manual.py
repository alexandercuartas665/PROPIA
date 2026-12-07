# Arma manuales/tareas/manual-tareas.html (copia fiel) desde la plantilla, FR.json y rules.css.
import io, os, re, json, shutil, glob

S = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(S))   # manuales/_herramientas -> raiz del repo
OUT_DIR = os.path.join(REPO, 'manuales', 'tareas')
ASSETS = os.path.join(OUT_DIR, 'assets')
WEB = os.path.join(REPO, 'src', 'Propia.Web', 'wwwroot')

tpl = io.open(os.path.join(S, 'manual-tareas.tpl.html'), encoding='utf-8').read()
pq = io.open(os.path.join(REPO, 'manuales', 'pqrsd', 'manual-pqrsd.html'), encoding='utf-8').read().split('\n')
assert pq[8].startswith(':root{') and pq[124].startswith('.done-card li') and pq[376].startswith('@media (max-width:980px)')
guide = '\n'.join(pq[8:125]) + '\n' + '\n'.join(pq[376:388])

FR = json.load(io.open(os.path.join(S, 'capt', 'FR.json'), encoding='utf-8'))
css = io.open(os.path.join(S, 'capt', 'rules.css'), encoding='utf-8').read()
# Modo PLANO de Documentos (capt/rules-plano-*.json, 2026-12-07): se suman las reglas que rules.css no tiene, solo
# de las piezas de Documentos (resumen del expediente, explorador y modal de carga).
existentes = set(css.split('\n'))
for f in sorted(glob.glob(os.path.join(S, 'capt', 'rules-plano-*.json'))):
    for _, txt in sorted(json.load(io.open(f, encoding='utf-8')), key=lambda e: int(e[0])):
        if txt not in existentes and re.search(r'gpq-|acc-badge|acc--|exp-|cd-|xf|xft|xpd|doc-|fbrowse|tbl', txt):
            css += '\n' + txt
            existentes.add(txt)
css = re.sub(r'url\("\.\./\.\./webfonts/(uicons-(?:regular|solid)-rounded)\.woff2"\)', r'url("assets/\1.woff2")', css)
css = re.sub(r',\s*url\("\.\./\.\./webfonts/[^"]+\.woff"\)\s*format\("woff"\)', '', css)

def js(o):
    return json.dumps(o, ensure_ascii=False).replace('</', '<\\/')

html = tpl.replace('/*@@GUIDECSS@@*/', guide).replace('/*@@FR@@*/', js(FR)).replace('/*@@APPCSS@@*/', js(css))
assert '@@' not in html.replace('@@media', '')

os.makedirs(ASSETS, exist_ok=True)
for f in ['uicons-regular-rounded.woff2', 'uicons-solid-rounded.woff2']:
    shutil.copyfile(os.path.join(WEB, 'assets', 'libs', 'flaticon', 'webfonts', f), os.path.join(ASSETS, f))
shutil.copyfile(os.path.join(WEB, 'img', 'brand', 'logo-normal.png'), os.path.join(ASSETS, 'logo-normal.png'))
io.open(os.path.join(OUT_DIR, 'manual-tareas.html'), 'w', encoding='utf-8', newline='\n').write(html)
print('manual', len(html), 'bytes; css', len(css), '; FR', len(js(FR)))
