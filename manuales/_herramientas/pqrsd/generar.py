# Genera manuales/pqrsd/index.html y js/historias.js a partir de historias.py + casos.py + base.html + historia-h1.js.
# Uso: python manuales/_herramientas/pqrsd/generar.py   (despues de build_simulado.py pqrsd)
import io, json, os, re, sys
here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, here)
from historias import HISTORIAS
from casos import SECCIONES, HALLAZGOS, SIN_PROBAR
out = os.path.join(here, '..', '..', 'pqrsd')
rd = lambda p: io.open(p, encoding='utf-8').read()
def wr(p, s):
    with io.open(p, 'w', encoding='utf-8', newline='\n') as f: f.write(s)
caps = json.loads(re.match(r'window\.CAPTURAS = (.*);\s*$', rd(os.path.join(out, 'capturas.js')), re.S).group(1))
base = rd(os.path.join(here, 'base.html'))
FECHA, VERSION = '11 de diciembre de 2026', 'v0.0.281'
PILL = {'PASA': 'ok', 'PASA EN PARTE': 'warn', 'FALLA': 'bad'}
casos = {c['id']: c for _, cs in SECCIONES for c in cs}

# ---- revision: cada marca existe y cada caso existe
for h in HISTORIAS:
    for cap, actor, tit, txt, acc, cu in h['pasos']:
        assert cap in caps, cap
        ms = {m['n'] for m in caps[cap]['marks']}
        for a in acc: assert a[1] in ms, (cap, a, ms)
        assert cu in casos, cu

# ---- historias.js
js = lambda x: json.dumps(x, ensure_ascii=False)
h1 = rd(os.path.join(here, 'historia-h1.js')).strip().rstrip(',')
bl = [h1]
for h in HISTORIAS:
    ps = ',\n'.join('  { cap: %s, actor: %s, titulo: %s, texto: %s, a: %s, cu: %s }' % (js(c), js(a), js(t), js(x), js([[k, n] for k, n, _ in acc]), js(cu)) for c, a, t, x, acc, cu in h['pasos'])
    bl.append("{ id: %s, titulo: %s, perfil: %s, res: %s%s,\n  resumen: %s,\n  ficha: %s,\n  pasos: [\n%s\n  ] }" % (js(h['id']), js(h['titulo']), js(h['perfil']), js(h['res']), ', movil: true' if h.get('movil') else '', js(h['resumen']), js(h['ficha']), ps))
wr(os.path.join(out, 'js', 'historias.js'), '/* Historias del simulador de PQRSD. Acciones de cada paso: [tipo, numero de la marca]. Generado por _herramientas/pqrsd/generar.py */\nwindow.HISTORIAS = [\n' + ',\n'.join(bl) + '\n];\n')

# ---- index.html
def slug(p): return {'Administración': 'administracion', 'Responsable': 'responsable', 'Solicitante': 'solicitante'}.get(p, 'administracion responsable solicitante')
def pills(c):
    col = {'Administración': 'violet', 'Responsable': 'blue', 'Solicitante': 'gray', 'Todos': 'gray'}
    return ''.join('<span class="pill %s">%s</span>' % (col[p], p) for p in c['perfiles']) + '<span class="pill %s">%s</span>' % (PILL[c['res']], c['res'])
def k(s): return re.sub(r'«([^»]+)»', r'<b>«\1»</b>', s)
def articulo(c):
    if c['vieja']:
        m = re.search(r'<article class="cu" id="%s".*?</article>' % c['id'], base, re.S)
        return m.group(0)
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
    o = ['<article class="cu" id="%s" data-perfil="%s">' % (c['id'], ' '.join(slug(p) for p in c['perfiles'])),
         '    <div class="cu-head"><span class="cu-id">%s</span><div><h3>%s</h3>\n      <div class="cu-meta">%s</div></div></div>' % (c['id'].upper(), c['titulo'], pills(c)),
         '    <div class="cu-goal"><b>Resultado:</b> %s</div>' % c['meta'],
         '    <div class="cu-sim"><span>&#9654; Ver en el simulador</span>%s</div>' % ''.join(enl)]
    if c['antes']: o.append('    <div class="cu-antes">%s</div>' % c['antes'])
    o.append('    <ol class="steps">\n      %s\n    </ol>' % '\n      '.join(li))
    if c['consejos']: o.append('    <div class="tip"><b>%s</b><ul>%s</ul></div>' % ('Ten en cuenta', ''.join('<li>%s</li>' % x for x in c['consejos'])))
    if c['falla']: o.append('    <div class="falla"><b>%s</b> %s</div>' % ('Error encontrado.' if c['res'] == 'FALLA' else 'Por mejorar.' if c['res'] == 'PASA' else 'Por corregir.', c['falla']))
    return '\n'.join(o) + '\n  </article>'
nav, cuerpo, filas = [], [], []
for titulo, cs in SECCIONES:
    nav.append('  <h4>%s</h4>' % titulo)
    for c in cs:
        nav.append('  <a href="#%s"><span class="n">%s</span>%s</a>' % (c['id'], c['id'][3:], c['nav']))
        filas.append('      <tr><td><a href="#%s">%s</a></td><td>%s</td><td>%s</td><td><span class="pill %s">%s</span></td></tr>' % (c['id'], c['id'][3:], c['titulo'], ', '.join(c['perfiles']), PILL[c['res']], c['res']))
    cuerpo.append('<section class="block">\n  <h2>%s</h2>\n\n  %s\n</section>' % (titulo, '\n\n  '.join(articulo(c) for c in cs)))
cnt = {r: sum(1 for c in casos.values() if c['res'] == r) for r in PILL}
npas = sum(len(h['pasos']) for h in HISTORIAS) + h1.count('{ cap:')
hist = ''.join('<a class="card hist" href="simulador.html#%s/1"><span class="pill %s">%s</span><h3>%s</h3><p>%s</p></a>' % (i, PILL[r], r, t, d) for i, r, t, d in
    [('h1', 'PASA EN PARTE', 'Una propietaria pide copia del acta de la asamblea', 'De la llamada a la carta: radicar, asignar, responder y cerrar.')] + [(h['id'], h['res'], h['titulo'], h['resumen']) for h in HISTORIAS])
hall = ''.join('<tr><td><span class="pill %s">%s</span></td><td>%s</td><td><a href="#%s">%s</a></td></tr>' % ({'Alta': 'bad', 'Media': 'warn', 'Baja': 'gray', 'Corregido': 'ok'}[g], g, t, cu, cu[3:]) for g, t, cu in HALLAZGOS)
s = base[:base.index('<!--CASOS-VIEJOS-->')]
for a, b in [('<!--NAV-->', '\n'.join(nav)), ('<!--CUERPO-->', '\n\n'.join(cuerpo)), ('<!--MATRIZ-->', '\n'.join(filas)), ('<!--HISTORIAS-->', hist), ('<!--HALLAZGOS-->', hall),
             ('<!--SINPROBAR-->', ''.join('<li>%s</li>' % x for x in SIN_PROBAR)), ('{{N}}', str(len(casos))), ('{{OK}}', str(cnt['PASA'])), ('{{PARTE}}', str(cnt['PASA EN PARTE'])), ('{{FALLA}}', str(cnt['FALLA'])),
             ('{{NH}}', str(len(HISTORIAS) + 1)), ('{{NP}}', str(npas)), ('{{FECHA}}', FECHA), ('{{VERSION}}', VERSION)]:
    assert a in s, a
    s = s.replace(a, b)
# ?v= para que el navegador no muestre una version guardada de los estilos o los datos
import time
v = time.strftime('%Y%m%d%H%M')
def sello(x):
    for f in ('css/simulador.css', 'css/manual.css', 'capturas.js', 'js/historias.js', 'js/simulador.js', 'js/manual.js'):
        x = re.sub('"' + re.escape(f) + r'(\?v=\d+)?"', '"%s?v=%s"' % (f, v), x)
    return x
wr(os.path.join(out, 'index.html'), sello(s))
ps = os.path.join(out, 'simulador.html')
wr(ps, sello(rd(ps)))
print(len(casos), 'casos', cnt, '|', len(HISTORIAS) + 1, 'historias', npas, 'pasos |', s.count('figure class="cap'), 'pantallas en el manual')
