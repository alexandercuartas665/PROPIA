# Genera manuales/mantenimiento/index.html y js/historias.js a partir de historias.py + casos.py + base.html.
# Uso: python manuales/_herramientas/build_simulado.py mantenimiento && python manuales/_herramientas/mantenimiento/generar.py
import io, json, os, re, sys, time
here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, here)
from historias import HISTORIAS
from casos import SECCIONES, HALLAZGOS, SIN_PROBAR
out = os.path.join(here, '..', '..', 'mantenimiento')
rd = lambda p: io.open(p, encoding='utf-8').read()
def wr(p, s):
    with io.open(p, 'w', encoding='utf-8', newline='\n') as f: f.write(s)
caps = json.loads(re.match(r'window\.CAPTURAS = (.*);\s*$', rd(os.path.join(out, 'capturas.js')), re.S).group(1))
base = rd(os.path.join(here, 'base.html'))
FECHA, VERSION = '13 de diciembre de 2026', 'v0.0.281'
PILL = {'PASA': 'ok', 'PASA EN PARTE': 'warn', 'FALLA': 'bad'}
casos = {c['id']: c for _, cs in SECCIONES for c in cs}

# ---- revision: cada marca existe, cada caso existe y cada caso tiene al menos un paso
usados = set()
for h in HISTORIAS:
    for cap, actor, tit, txt, acc, cu in h['pasos']:
        assert cap in caps, cap
        ms = {m['n'] for m in caps[cap]['marks']}
        for a in acc: assert a[1] in ms, (cap, a, ms)
        assert cu in casos, cu
        usados.add(cu)
sin_pasos = [c for c in casos if c not in usados]

# ---- historias.js
js = lambda x: json.dumps(x, ensure_ascii=False)
bl = []
for h in HISTORIAS:
    ps = ',\n'.join('  { cap: %s, actor: %s, titulo: %s, texto: %s, a: %s, cu: %s }' % (js(c), js(a), js(t), js(x), js([[k, n] for k, n, _ in acc]), js(cu)) for c, a, t, x, acc, cu in h['pasos'])
    bl.append("{ id: %s, titulo: %s, perfil: %s, res: %s,\n  resumen: %s,\n  ficha: %s,\n  pasos: [\n%s\n  ] }" % (js(h['id']), js(h['titulo']), js(h['perfil']), js(h['res']), js(h['resumen']), js(h['ficha']), ps))
wr(os.path.join(out, 'js', 'historias.js'), '/* Historias del simulador de Mantenimiento. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/mantenimiento/generar.py */\nwindow.HISTORIAS = [\n' + ',\n'.join(bl) + '\n];\n')

# ---- index.html
def k(s): return re.sub(r'«([^»]+)»', r'<b>«\1»</b>', s)
def articulo(c):
    pasos, enl = [], []
    for h in HISTORIAS:
        idx = [i + 1 for i, p in enumerate(h['pasos']) if p[5] == c['id']]
        if idx:
            a, b = idx[0], idx[-1]
            enl.append('<a href="simulador.html#%s/%d">%s, %s</a>' % (h['id'], a, h['id'].upper(), 'paso %d' % a if a == b else 'pasos %d a %d' % (a, b)))
            pasos += [h['pasos'][i - 1] for i in idx]
    li = []
    for cap, actor, tit, txt, acc, _ in pasos:
        leg = sorted((n, l) for _, n, l in acc)
        fig = '<figure class="cap%s" data-cap="%s" data-marks="%s"><ul class="leg">%s</ul></figure>' % (
            ' cel' if caps[cap]['w'] < 600 else '', cap, ','.join(str(n) for n, _ in leg), ''.join('<li data-n="%d">%s</li>' % x for x in leg))
        li.append('<li><p><b>%s.</b> %s</p>\n        %s</li>' % (tit, k(txt), fig))
    o = ['<article class="cu" id="%s" data-perfil="%s">' % (c['id'], 'pasa' if c['res'] == 'PASA' else 'corregir'),
         '    <div class="cu-head"><span class="cu-id">%s</span><div><h3>%s</h3>\n      <div class="cu-meta"><span class="pill %s">%s</span></div></div></div>' % (c['id'].upper(), c['titulo'], PILL[c['res']], c['res']),
         '    <div class="cu-goal"><b>Resultado:</b> %s</div>' % c['meta']]
    if enl: o.append('    <div class="cu-sim"><span>&#9654; Ver en el simulador</span>%s</div>' % ''.join(enl))
    if c['antes']: o.append('    <div class="cu-antes">%s</div>' % k(c['antes']))
    if li: o.append('    <ol class="steps">\n      %s\n    </ol>' % '\n      '.join(li))
    if c['consejos']: o.append('    <div class="tip"><b>Ten en cuenta</b><ul>%s</ul></div>' % ''.join('<li>%s</li>' % k(x) for x in c['consejos']))
    if c['falla']: o.append('    <div class="falla"><b>%s</b> %s</div>' % ('Error encontrado.' if c['res'] == 'FALLA' else 'Por corregir.', k(c['falla'])))
    return '\n'.join(o) + '\n  </article>'
nav, cuerpo, filas = [], [], []
for titulo, cs in SECCIONES:
    nav.append('  <h4>%s</h4>' % titulo)
    for c in cs:
        nav.append('  <a href="#%s"><span class="n">%s</span>%s</a>' % (c['id'], c['id'][3:], c['nav']))
        filas.append('      <tr><td><a href="#%s">%s</a></td><td>%s</td><td><span class="pill %s">%s</span></td></tr>' % (c['id'], c['id'][3:], c['titulo'], PILL[c['res']], c['res']))
    cuerpo.append('<section class="block">\n  <h2>%s</h2>\n\n  %s\n</section>' % (titulo, '\n\n  '.join(articulo(c) for c in cs)))
cnt = {r: sum(1 for c in casos.values() if c['res'] == r) for r in PILL}
npas = sum(len(h['pasos']) for h in HISTORIAS)
hist = ''.join('<a class="card hist" href="simulador.html#%s/1"><span class="pill %s">%s</span><h3>%s</h3><p>%s</p></a>' % (h['id'], PILL[h['res']], h['res'], h['titulo'], h['resumen']) for h in HISTORIAS)
hall = ''.join('<tr><td><span class="pill %s">%s</span></td><td>%s</td><td><a href="#%s">%s</a></td></tr>' % ({'Alta': 'bad', 'Media': 'warn', 'Baja': 'gray'}[g], g, k(t), cu, cu[3:]) for g, t, cu in HALLAZGOS)
s = base
for a, b in [('<!--NAV-->', '\n'.join(nav)), ('<!--CUERPO-->', '\n\n'.join(cuerpo)), ('<!--MATRIZ-->', '\n'.join(filas)), ('<!--HISTORIAS-->', hist), ('<!--HALLAZGOS-->', hall),
             ('<!--SINPROBAR-->', ''.join('<li>%s</li>' % x for x in SIN_PROBAR)), ('{{N}}', str(len(casos))), ('{{OK}}', str(cnt['PASA'])), ('{{PARTE}}', str(cnt['PASA EN PARTE'])), ('{{FALLA}}', str(cnt['FALLA'])),
             ('{{NH}}', str(len(HISTORIAS))), ('{{NP}}', str(npas)), ('{{FECHA}}', FECHA), ('{{VERSION}}', VERSION)]:
    assert a in s, a
    s = s.replace(a, b)
v = time.strftime('%Y%m%d%H%M')
def sello(x):
    for f in ('css/simulador.css', 'css/manual.css', 'capturas.js', 'js/historias.js', 'js/simulador.js', 'js/manual.js'):
        x = re.sub('"' + re.escape(f) + r'(\?v=\d+)?"', '"%s?v=%s"' % (f, v), x)
    return x
wr(os.path.join(out, 'index.html'), sello(s))
ps = os.path.join(out, 'simulador.html')
wr(ps, sello(rd(ps)))
print(len(casos), 'casos', cnt, '|', len(HISTORIAS), 'historias', npas, 'pasos |', s.count('figure class="cap'), 'pantallas en el manual', '| casos sin pasos:', sin_pasos)
