# Arma FR (pantallas reales de la app) para el manual de Seguros, sin datos de la demo.
# Las capturas viven en capt-seguros/ (no versionado). Mismo metodo que build_fr_siniestros.py: cada pantalla es el
# contenido COMPLETO del area de trabajo (.app-wrapper) en un estado real de la app. Las polizas de prueba (PDF
# ficticios en capt-seguros/pdf/) ya son inventadas; aqui se reemplaza lo que venga de la demo (las 6 polizas con
# aseguradoras y corredores reales, contratos del Dashboard, notificaciones de la campana).
import io, os, re, json, sys
os.environ.setdefault('MANUAL_CAPT', 'capt-seguros')
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from frag import load, find, outer_at, CAP

OUT = os.path.join(CAP, 'FR.json')


def need(x, what):
    if not x:
        raise SystemExit('FALTA fragmento: ' + what)
    return x


def inner(outer):
    return outer[outer.index('>') + 1:outer.rindex('</')]


# Textos de la demo -> datos de ejemplo. Orden: lo mas largo primero cuando un texto contiene a otro.
REEMPLAZOS = [
    ('Conjunto Altos del Bosque', 'Conjunto Residencial Los Almendros'),
    ('admin@demo.propia', 'Administración'), ('Admin Delegado Demo', 'Administración'),
    # polizas de prueba: sin el "de Prueba" de los PDF ficticios
    ('SEGUROS DEL VALLE DE PRUEBA S.A.', 'Seguros del Valle S.A.'), (' de Prueba S.A.', ' S.A.'), (' de Prueba S.', ' S.'),
    # polizas de la demo (aseguradoras y numeros reales) -> ficticias
    ('AR-2025-4471', 'TR-2026-1001'), ('Seguros Bolivar', 'Aseguradora Andina'),
    ('RCE-88123', 'RC-2026-2002'), ('SURA', 'Seguros del Valle'),
    ('MAQ-2024-0099', 'RM-2025-3003'), ('Mapfre', 'Seguros del Llano'),
    ('MANEJO-5521', 'MG-2026-4004'), ('AXA Colpatria', 'Seguros Central'),
    ('VID-7788', 'VG-2025-5005'), ('Previsora Seguros', 'Aseguradora del Pacífico'),
    ('AUTO-3310', 'AU-2026-6006'), ('Liberty Seguros', 'Seguros Horizonte'),
    # corredores de la demo
    ('Aon Colombia', 'Intermediarios Andes Ltda.'), ('Delima Marsh', 'Corredores del Centro S.A.S.'),
    ('Willis Towers Watson', 'Asesores Integrales de Seguros'),
    # textos de la demo sin tildes
    ('Vehiculo de la copropiedad', 'Vehículo de la copropiedad'), ('Amparo para el vehiculo', 'Amparo para el vehículo'),
    ('Poliza de manejo para la administracion.', 'Póliza de manejo para la administración.'),
    ('Todo riesgo danos materiales', 'Todo riesgo daños materiales'), ('Poliza de areas comunes', 'Póliza de áreas comunes'),
    ('Proxima a vencer, gestionar renovacion.', 'Próxima a vencer: gestionar la renovación.'),
    ('CRITICA: vence esta semana.', 'Crítica: vence esta semana.'),
    # campo de formula de la demo
    ('DiasVigencia', 'Días de vigencia'), ('DIASVIGENCIA', 'DÍAS DE VIGENCIA'),
    # zona de la demo (formulario de Siniestros)
    ('Salon Demo', 'Salón social'), ('Gimnasio Demo', 'Gimnasio'), ('Base soporte', 'Cuarto técnico'), ('>G<', '>Parqueadero<'),
    # contratos de la demo (tarjeta del Dashboard)
    ('Jardines Verdes SAS', 'Jardinería El Roble'), ('Mantenimiento Integral', 'Mantenimiento de bombas'),
    ('Fumigax', 'Control de plagas'), ('Poliza Todo Riesgo', 'Póliza todo riesgo'), ('Otis Colombia', 'Ascensores del Norte'),
    ('Limpieza Brillante', 'Aseo y limpieza'), ('Aseo Total SAS', 'Servicio de aseo zonas comunes'),
    ('Seguros del Estado', 'Póliza de cumplimiento'),
]


def limpiar(h):
    for a, b in REEMPLAZOS:
        h = h.replace(a, b)
    h = re.sub(r'<!--.*?-->', '', h, flags=re.S)
    h = re.sub(r'\s(_bl_[\w-]+)="[^"]*"', '', h)
    h = re.sub(r'PKPVU[A-Z]', 'LA7K2M', h)
    h = re.sub(r'href="/uploads/[^"]*"', 'href="#"', h)
    h = re.sub(r'value="C:\\fakepath\\[^"]*"', '', h)
    h = re.sub(r'\n\s+', '\n', h)
    return h


FR = {'P': {}}

# ---------------- shell: la app con el area de trabajo vacia ----------------
T = load('page-inicio.html')
aw = need(find(T, 'app-wrapper'), 'app-wrapper')
ini = aw[:aw.index('>') + 1]
shell = T.replace(aw, ini.replace('class="app-wrapper', 'id="__page" class="app-wrapper') + '</div>', 1)
shell = re.sub(r'<style.*?</style>', '', shell, flags=re.S)
shell = re.sub(r'<img class="cs-logo"[^>]*>', '<span class="cs-logo" style="display:inline-grid;place-items:center;background:#E9E4FB;color:#6D4FE3;font-weight:800">LA</span>', shell)
shell = shell.replace('/img/brand/logo-normal.png', 'assets/logo-normal.png')
FR['shell'] = limpiar(shell) + '<div id="__ov"></div>'


def recortar_campana(h):
    """Deja en la campana el aviso de la poliza y tres avisos genericos (la demo trae decenas)."""
    i = h.find('<div class="ht-panel-list">')
    if i < 0:
        return h
    lista = outer_at(h, i)
    items = []
    for m in re.finditer(r'<button type="button" class="ht-item[ "]', lista):
        items.append(outer_at(lista, m.start()))
    poliza = [x for x in items if 'Póliza por vencer' in x][:1]
    otros = [
        ('PQRSD radicado: PQRSD-2026-0041', 'Se radicó una petición con plazo legal. Asignar y responder dentro del plazo.', '05 dic'),
        ('Tarea asignada: T-2026-0112', 'Te asignaron la tarea «Revisar la bomba de agua 2».', '04 dic'),
        ('Contrato por vencer: Aseo y limpieza', 'Faltan 20 días para que venza el contrato.', '28 nov'),
    ]
    gen = ''.join(f'<button type="button" class="ht-item "><span class="ht-item-body"><span class="ht-item-title">{t}</span><span class="ht-item-txt">{x}</span>'
                  f'<span class="ht-item-time">{d}<span class="ht-item-link">Ver ›</span></span></span></button>' for t, x, d in otros)
    return h.replace(lista, '<div class="ht-panel-list">' + ''.join(poliza) + gen + '</div>', 1)


def solo_tarjeta_dashboard(h):
    """Del Dashboard solo la tarjeta 'Contratos y polizas por vencer' (el resto trae PQRSD, tareas y personas de la demo)."""
    d = need(find(h, 'dsh'), 'dsh')
    k = h.find('dsh-links')
    j = h.rfind('<div class="dsh-card"', 0, k)
    card = outer_at(h, j)
    nuevo = ('<div class="dsh"><div style="padding:28px 32px"><h1 style="font-size:22px;font-weight:800;margin:0 0 4px;color:var(--propia-text-h1)">Inicio</h1>'
             '<div style="color:var(--propia-text-secondary);font-size:13px;margin-bottom:18px">Resumen de la copropiedad: lo que vence, lo pendiente y lo nuevo.</div>'
             '<div style="max-width:460px">' + card + '</div></div></div>')
    return h.replace(d, nuevo, 1)


JSON_REPORTE = ('{"polizasActivas":6,"polizasPorVencer":2,"polizasVencidas":3,"valorAsegurado":420000000,"polizasProximas":['
                '{"nombre":"Seguros del Valle","tipo":"RC-2026-2002","fechaFin":"2026-09-20","diasParaVencer":-79,"semaforo":"rojo"},'
                '{"nombre":"Aseguradora Andina","tipo":"TR-2026-1001","fechaFin":"2027-01-14","diasParaVencer":37,"semaforo":"amarillo"},'
                '{"nombre":"Seguros Central","tipo":"MG-2026-4004","fechaFin":"2027-02-09","diasParaVencer":63,"semaforo":"amarillo"}],'
                '"contratosActivos":11,"contratosPorVencer":2,"contratosVencidos":10}')

# ---------------- campana abierta (vive en el encabezado, fuera del area de trabajo) ----------------
C = load('page-campana.html')
k = C.index('<div class="ht-panel"')
FR['campana'] = limpiar('<div class="ht-backdrop"></div>' + recortar_campana(outer_at(C, k)))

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
    if fn in ('page-campana.html', 'sin-campana.html'):
        h = recortar_campana(h)
    if fn == 'page-dashboard.html':
        h = solo_tarjeta_dashboard(h)
    if fn == 'm-reporte-resultado.html':
        h = re.sub(r'\{&quot;contratosActivos&quot;.*?\}\]\}', JSON_REPORTE.replace('"', '&quot;'), h, flags=re.S)
        h = re.sub(r'\{"contratosActivos".*?\}\]\}', JSON_REPORTE, h, flags=re.S)
    h = re.sub(r'<style.*?</style>', '', h, flags=re.S)
    FR['P'][fn[:-5]] = limpiar(h)

# ---------------- avisos (toast): los que el paso necesita; la captura llego despues de que se ocultaron ----------------
TOAST = {
    'page-multi-creadas': ('2 pólizas creadas.', False), 'page-alta-creada': ('Póliza creada.', False),
    'page-nueva-creada': ('Póliza creada.', False), 'page-ia-creada': ('Póliza creada.', False),
    'st-alta-aviso': ('Falta la aseguradora para guardar la póliza (Esc cancela la fila).', True),
}
AVISOS_VIGENTES = {'page-eliminadas', 'sin-creado'}
for k in list(FR['P']):
    if k not in AVISOS_VIGENTES:
        FR['P'][k] = re.sub(r'<div class="seg-toast[^"]*">[^<]*</div>', '', FR['P'][k])
    if k in TOAST:
        txt, err = TOAST[k]
        div = f'<div class="seg-toast {"seg-toast--error" if err else ""}">{txt}</div>'
        FR['P'][k] = need(FR['P'][k].replace('<button type="button" class="tbl-fab"', div + '<button type="button" class="tbl-fab"', 1)
                          if '<button type="button" class="tbl-fab"' in FR['P'][k] else None, 'ancla del aviso en ' + k)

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
    vistos = {}
    def priv(h, k):
        for n in orden:
            if n in h:
                vistos.setdefault(n, set()).add(k)
                h = h.replace(n, 'usuario@ejemplo.co' if '@' in n else ('X-0000' if ' ' not in n else 'Nombre de ejemplo'))
        return h
    FR['shell'] = priv(FR['shell'], 'shell')
    FR['campana'] = priv(FR['campana'], 'campana')
    for k in FR['P']:
        FR['P'][k] = priv(FR['P'][k], k)
    for n, ks in sorted(vistos.items()):
        print('privacidad:', repr(n), '->', ', '.join(sorted(ks))[:160])

io.open(OUT, 'w', encoding='utf-8').write(json.dumps(FR, ensure_ascii=False))
print('FR', len(FR['P']), 'pantallas,', len(json.dumps(FR, ensure_ascii=False)), 'bytes')
