# Arma las capturas de un manual estilo simulador (modelo 2026-12-10) a partir de capt-<modulo>/*.json (ver captura.js).
# Uso: python build_simulado.py pqrsd     -> escribe capturas/, capturas.js y css/propia-app.css en manuales/<modulo>/
import glob, io, json, os, re, shutil, sys
mod = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
src, out = os.path.join(here, 'capt-' + mod), os.path.join(here, '..', mod)
www = os.path.join(here, '..', '..', 'src', 'Propia.Web', 'wwwroot')
cfg = os.path.join(out, 'capturas.config.json')
cfg = json.load(io.open(cfg, encoding='utf-8')) if os.path.exists(cfg) else {}
caps, rules, n = {}, {}, 0
os.makedirs(os.path.join(out, 'capturas'), exist_ok=True)
for f in glob.glob(os.path.join(out, 'capturas', '*')): os.remove(f)
def w(rel, s):
    with io.open(os.path.join(out, rel), 'w', encoding='utf-8', newline='\n') as fh: fh.write(s)
for f in sorted(glob.glob(os.path.join(src, '*.json'))):
    name = os.path.splitext(os.path.basename(f))[0]
    d = json.load(io.open(f, encoding='utf-8'))
    for o, t in d['rules']:
        if t not in rules: rules[t] = o
    body = d['body']
    body = re.sub(r'(src|href)="/(img/brand/)', r'\1="../img/', body)
    body = re.sub(r'href="(?!#)[^"]*"', 'href="#"', body)
    for a, b in cfg.get('reemplazos', {}).get('*', []):
        body = body.replace(a, b)
    for a, b in cfg.get('reemplazos_re', []):  # cambios de marcado de la app posteriores a la captura
        body = re.sub(a, b, body)
    for a, b in cfg.get('reemplazos', {}).get(name, []):  # los de una captura deben estar en ella
        assert a in body, (name, a)
        body = body.replace(a, b)
    ext = ''.join('<link rel="stylesheet" href="%s">\n' % l for l in d['links'] if 'tinymce' in l and 'tox-' in body)
    html = ('<!DOCTYPE html>\n<html lang="es" %s>\n<head>\n<meta charset="utf-8">\n<title>Captura %s</title>\n%s'
            '<link rel="stylesheet" href="../css/propia-app.css">\n<style>html,body{overflow:hidden!important}'
            '*{scroll-behavior:auto!important;animation:none!important;transition:none!important}a,button,input,select,textarea{cursor:default!important}</style>\n'
            '</head>\n<body %s>%s</body>\n</html>\n') % (re.sub(r'\blang="[^"]*"', '', d['html']), name, ext, d['bodyAttr'], body)
    w('capturas/%s.html' % name, html)
    w('capturas/%s.js' % name, '(window.__CAPHTML=window.__CAPHTML||{})[%s]=%s;\n' % (json.dumps(name), json.dumps(html, ensure_ascii=False).replace('</', '<\\/')))
    marks = [{k: (round(m[k]) if k != 'n' else m[k]) for k in ('n', 'x', 'y', 'w', 'h')} for m in d['marks']]
    for m in cfg.get('marcas', {}).get(name, []): marks = [x for x in marks if x['n'] != m['n']] + [m]
    anchos = cfg.get('ancho', {})  # sin la barra de desplazamiento que tenia la pagina al capturar
    caps[name] = {'w': anchos.get(name, d['cw'] if 'cw' in d else anchos.get('*', d['w'])), 'h': d['h'], 'marks': marks}
    n += 1
w('capturas.js', 'window.CAPTURAS = %s;\n' % json.dumps(caps))
for t in cfg.get('quitar_reglas', []):  # reglas viejas que traen capturas de antes de un cambio de CSS
    assert rules.pop(t, None) is not None, ('regla no encontrada', t)
for i, t in enumerate(cfg.get('reglas_extra', [])):  # reglas nuevas de la app (copiadas de su hoja en vivo)
    rules.setdefault(t, 10 ** 9 + i)
css = '\n'.join(t for t, _ in sorted(rules.items(), key=lambda kv: kv[1]))
css = css.replace('/img/brand/', '../img/')  # logo del tema oscuro
fonts = set(re.findall(r'uicons-[a-z-]+\.woff2', css))
os.makedirs(os.path.join(out, 'css', 'webfonts'), exist_ok=True)
for x in fonts: shutil.copy(os.path.join(www, 'assets', 'libs', 'flaticon', 'webfonts', x), os.path.join(out, 'css', 'webfonts', x))
css = re.sub(r'url\((["\']?)[^)"\']*/(uicons-[a-z-]+\.woff2?)', r'url(\1webfonts/\2', css)
w('css/propia-app.css', "@import url('https://fonts.googleapis.com/css2?family=Lexend:wght@300;400;500;600;700;800&display=swap');\n" + css + '\n')
print(mod, n, 'capturas;', len(rules), 'reglas;', sorted(fonts))
