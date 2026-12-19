# Genera manuales/asambleas/index.html, js/historias.js (todo va bien) y js/historias-novedades.js (novedades)
# a partir de historias.py + casos.py + base.html.
# Uso: python -X utf8 manuales/_herramientas/build_simulado.py asambleas && python -X utf8 manuales/_herramientas/asambleas/generar.py
import io, json, os, re, sys, time
here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, here)
from historias import HISTORIAS
from casos import SECCIONES, HALLAZGOS, SIN_PROBAR
out = os.path.join(here, '..', '..', 'asambleas')
rd = lambda p: io.open(p, encoding='utf-8').read()
def wr(p, s):
    with io.open(p, 'w', encoding='utf-8', newline='\n') as f: f.write(s)
caps = json.loads(re.match(r'window\.CAPTURAS = (.*);\s*$', rd(os.path.join(out, 'capturas.js')), re.S).group(1))
base = rd(os.path.join(here, 'base.html'))
FECHA, VERSION = '19 de diciembre de 2026', 'v0.0.281'
PILL = {'PASA': 'ok', 'PASA EN PARTE': 'warn', 'FALLA': 'bad'}
SIM = {'feliz': 'simulador.html', 'novedad': 'simulador-novedades.html'}
casos = {c['id']: c for _, _, cs in SECCIONES for c in cs}
tipo_caso = {c['id']: t for _, t, cs in SECCIONES for c in cs}

# ---- revision: cada marca existe y se ve en la pantalla, cada caso existe y es del mismo tipo que su historia
def visible(c, m): return not (m['y'] > c['h'] - 4 or m['y'] + m['h'] < 4 or m['x'] > c['w'] - 4 or m['w'] < 2)
usados, ids = set(), set()
for h in HISTORIAS:
    assert h['tipo'] in SIM and h['id'] not in ids, h['id']
    ids.add(h['id'])
    for cap, actor, tit, txt, acc, cu in h['pasos']:
        assert cap in caps, cap
        ms = {m['n']: m for m in caps[cap]['marks']}
        for a in acc:
            assert a[1] in ms, (cap, a, sorted(ms))
            assert visible(caps[cap], ms[a[1]]), ('marca fuera de pantalla', cap, a)
        assert cu in casos, cu
        assert tipo_caso[cu] == h['tipo'], (h['id'], cu)
        usados.add(cu)
sin_pasos = [c for c in casos if c not in usados]

# ---- historias.js y historias-novedades.js
js = lambda x: json.dumps(x, ensure_ascii=False)
for tipo, archivo, nombre in (('feliz', 'historias.js', 'todo va bien'), ('novedad', 'historias-novedades.js', 'novedades')):
    bl = []
    for h in [x for x in HISTORIAS if x['tipo'] == tipo]:
        ps = ',\n'.join('  { cap: %s, actor: %s, titulo: %s, texto: %s, a: %s, cu: %s }' % (js(c), js(a), js(t), js(x), js([[k, n] for k, n, _ in acc]), js(cu)) for c, a, t, x, acc, cu in h['pasos'])
        bl.append("{ id: %s, titulo: %s, perfil: %s, res: %s,\n  resumen: %s,\n  ficha: %s,\n  pasos: [\n%s\n  ] }" % (js(h['id']), js(h['titulo']), js(h['perfil']), js(h['res']), js(h['resumen']), js(h['ficha']), ps))
    wr(os.path.join(out, 'js', archivo), '/* Historias del simulador de Asambleas (%s). Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/asambleas/generar.py */\nwindow.HISTORIAS = [\n%s\n];\n' % (nombre, ',\n'.join(bl)))

# ---- index.html
def k(s): return re.sub(r'«([^»]+)»', r'<b>«\1»</b>', s)
def articulo(c):
    pasos, enl = [], []
    for h in HISTORIAS:
        idx = [i + 1 for i, p in enumerate(h['pasos']) if p[5] == c['id']]
        if idx:
            a, b = idx[0], idx[-1]
            enl.append('<a href="%s#%s/%d">%s, %s</a>' % (SIM[h['tipo']], h['id'], a, h['id'].upper(), 'paso %d' % a if a == b else 'pasos %d a %d' % (a, b)))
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
nav, cuerpo, filas, previo = [], [], [], None
for titulo, tipo, cs in SECCIONES:
    if tipo != previo:
        nav.append('  <h4 style="color:%s">%s</h4>' % ('#1A8754' if tipo == 'feliz' else '#B4232F', 'Todo va bien' if tipo == 'feliz' else 'Novedades'))
        previo = tipo
    nav.append('  <h4>%s</h4>' % titulo)
    for c in cs:
        nav.append('  <a href="#%s"><span class="n">%s</span>%s</a>' % (c['id'], c['id'][3:], c['nav']))
        filas.append('      <tr><td><a href="#%s">%s</a></td><td>%s</td><td><span class="pill %s">%s</span></td></tr>' % (c['id'], c['id'][3:], c['titulo'], PILL[c['res']], c['res']))
    cuerpo.append('<section class="block%s">\n  <h2>%s</h2>\n\n  %s\n</section>' % (' nov' if tipo == 'novedad' else '', titulo, '\n\n  '.join(articulo(c) for c in cs)))
cnt = {r: sum(1 for c in casos.values() if c['res'] == r) for r in PILL}
def hs(t): return [h for h in HISTORIAS if h['tipo'] == t]
npas = lambda t: sum(len(h['pasos']) for h in hs(t))
def cards(t): return ''.join('<a class="card hist %s" href="%s#%s/1"><span class="pill %s">%s</span><h3>%s. %s</h3><p>%s</p></a>' % ('ok' if t == 'feliz' else 'nov', SIM[t], h['id'], PILL[h['res']], h['res'], h['id'].upper(), h['titulo'], h['resumen']) for h in hs(t))
hall = ''.join('<tr><td><span class="pill %s">%s</span></td><td>%s</td><td><a href="#%s">%s</a></td></tr>' % ({'Alta': 'bad', 'Media': 'warn', 'Baja': 'gray'}[g], g, k(t), cu, cu[3:]) for g, t, cu in HALLAZGOS)
s = base
for a, b in [('<!--NAV-->', '\n'.join(nav)), ('<!--CUERPO-->', '\n\n'.join(cuerpo)), ('<!--MATRIZ-->', '\n'.join(filas)), ('<!--HISTORIAS-F-->', cards('feliz')), ('<!--HISTORIAS-N-->', cards('novedad')), ('<!--HALLAZGOS-->', hall),
             ('<!--SINPROBAR-->', ''.join('<li>%s</li>' % x for x in SIN_PROBAR)), ('{{N}}', str(len(casos))), ('{{OK}}', str(cnt['PASA'])), ('{{PARTE}}', str(cnt['PASA EN PARTE'])), ('{{FALLA}}', str(cnt['FALLA'])),
             ('{{NHF}}', str(len(hs('feliz')))), ('{{NPF}}', str(npas('feliz'))), ('{{NHN}}', str(len(hs('novedad')))), ('{{NPN}}', str(npas('novedad'))), ('{{FECHA}}', FECHA), ('{{VERSION}}', VERSION)]:
    assert a in s, a
    s = s.replace(a, b)
v = time.strftime('%Y%m%d%H%M')
def sello(x):
    for f in ('css/simulador.css', 'css/manual.css', 'capturas.js', 'js/historias.js', 'js/historias-novedades.js', 'js/simulador.js', 'js/manual.js'):
        x = re.sub('"' + re.escape(f) + r'(\?v=\d+)?"', '"%s?v=%s"' % (f, v), x)
    return x
wr(os.path.join(out, 'index.html'), sello(s))
for pg in ('simulador.html', 'simulador-novedades.html'):
    ps = os.path.join(out, pg)
    wr(ps, sello(rd(ps)))
print(len(casos), 'casos', cnt, '| todo va bien:', len(hs('feliz')), 'historias', npas('feliz'), 'pasos | novedades:', len(hs('novedad')), 'historias', npas('novedad'), 'pasos |',
      s.count('figure class="cap'), 'pantallas en el manual | casos sin pasos:', sin_pasos)
