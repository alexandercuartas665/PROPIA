# Extrae fragmentos (outerHTML) de las capturas por clase, con un recorrido de etiquetas balanceado.
import io, os, re, sys, json

# Carpeta de capturas: capt/ (Tareas) o la de la variable MANUAL_CAPT (ej. capt-contratos).
CAP = os.path.join(os.path.dirname(os.path.abspath(__file__)), os.environ.get('MANUAL_CAPT', 'capt'))
VOID = {'area','base','br','col','embed','hr','img','input','link','meta','source','track','wbr','path','circle','rect','line','polyline','polygon','ellipse'}

def load(name):
    h = io.open(os.path.join(CAP, name), encoding='utf-8').read()
    h = re.sub(r'\s_bl_[\w-]+=""', '', h)
    return h

TAG = re.compile(r'<(/?)([a-zA-Z][\w-]*)([^>]*?)(/?)>', re.S)

def outer_at(h, start):
    """outerHTML del elemento cuya etiqueta de apertura empieza en start."""
    m = TAG.match(h, start)
    name = m.group(2).lower()
    if name in VOID or m.group(4):
        return h[start:m.end()]
    depth = 0
    for t in TAG.finditer(h, start):
        tn = t.group(2).lower()
        if tn != name or t.group(4):
            continue
        if t.group(1) == '':
            depth += 1
        else:
            depth -= 1
            if depth == 0:
                return h[start:t.end()]
    raise ValueError('sin cierre ' + name)

def find(h, cls, nth=0, tag=None):
    """outerHTML del n-esimo elemento cuya lista de clases contiene cls."""
    pat = re.compile(r'<(%s)\b[^>]*\bclass="([^"]*)"' % (tag or r'[a-zA-Z][\w-]*'))
    k = 0
    for m in pat.finditer(h):
        if cls in m.group(2).split():
            if k == nth:
                return outer_at(h, m.start())
            k += 1
    return None

def strip_svg(s):
    return re.sub(r'<svg.*?</svg>', '[svg]', s, flags=re.S)

if __name__ == '__main__':
    f, cls = sys.argv[1], sys.argv[2]
    nth = int(sys.argv[3]) if len(sys.argv) > 3 else 0
    full = len(sys.argv) > 4
    o = find(load(f), cls, nth)
    print(o if full else (strip_svg(o)[:6000] if o else 'NO'))
