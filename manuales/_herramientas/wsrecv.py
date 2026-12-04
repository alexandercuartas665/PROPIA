# Receptor WebSocket minimo (stdlib): cada mensaje de texto "nombre\n<contenido>" se guarda en capt/<nombre>.
import socket, threading, base64, hashlib, os, struct, sys

# Carpeta destino: capt/ (Tareas) o la que se pase como argumento (ej. capt-contratos).
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), sys.argv[1] if len(sys.argv) > 1 else 'capt')
os.makedirs(OUT, exist_ok=True)
GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11'

def recv_exact(c, n):
    b = b''
    while len(b) < n:
        part = c.recv(n - len(b))
        if not part:
            raise ConnectionError
        b += part
    return b

def handle(c):
    try:
        req = b''
        while b'\r\n\r\n' not in req:
            req += c.recv(4096)
        key = [l.split(b':', 1)[1].strip() for l in req.split(b'\r\n') if l.lower().startswith(b'sec-websocket-key')][0]
        acc = base64.b64encode(hashlib.sha1(key + GUID.encode()).digest())
        c.sendall(b'HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + acc + b'\r\n\r\n')
        buf = b''
        while True:
            h = recv_exact(c, 2)
            fin, op = h[0] & 0x80, h[0] & 0x0F
            ln = h[1] & 0x7F
            if ln == 126: ln = struct.unpack('>H', recv_exact(c, 2))[0]
            elif ln == 127: ln = struct.unpack('>Q', recv_exact(c, 8))[0]
            mask = recv_exact(c, 4) if h[1] & 0x80 else b'\0\0\0\0'
            data = bytearray(recv_exact(c, ln))
            for i in range(len(data)):
                data[i] ^= mask[i % 4]
            if op == 8:
                break
            buf += bytes(data)
            if fin:
                txt = buf.decode('utf-8'); buf = b''
                if txt.startswith('GET '):
                    fn = os.path.join(OUT, os.path.basename(txt[4:].strip()))
                    data = open(fn, encoding='utf-8').read().encode('utf-8') if os.path.exists(fn) else b''
                    n = len(data)
                    hdr = bytes([0x81]) + (bytes([n]) if n < 126 else (bytes([126]) + struct.pack('>H', n) if n < 65536 else bytes([127]) + struct.pack('>Q', n)))
                    c.sendall(hdr + data)
                    print('enviado', fn, n, flush=True)
                    continue
                name, _, body = txt.partition('\n')
                name = os.path.basename(name.strip()) or 'sin-nombre.txt'
                with open(os.path.join(OUT, name), 'w', encoding='utf-8', newline='\n') as f:
                    f.write(body)
                msg = ('ok ' + name + ' ' + str(len(body))).encode()
                c.sendall(bytes([0x81, len(msg)]) + msg)
                print('guardado', name, len(body), flush=True)
    except Exception as e:
        print('conexion cerrada', e, flush=True)
    finally:
        c.close()

s = socket.socket(); s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(('127.0.0.1', 8792)); s.listen(5)
print('escuchando 8792', flush=True)
while True:
    conn, _ = s.accept()
    threading.Thread(target=handle, args=(conn,), daemon=True).start()
