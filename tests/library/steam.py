"""Steam's details for the Xbox app, with made-up games: steam.py <LibraryManagerHelper.exe> <empty folder to work in>
With a third argument it compares two results instead: steam.py compare <a.vdf> <b.vdf>"""
import hashlib, os, shutil, struct, subprocess, sys

sha = lambda b: hashlib.sha1(b).digest()

def kv(d, ids):
    out = b''
    for k, v in d.items():
        i = struct.pack('<i', ids.setdefault(k, len(ids)))
        out += (b'\0' + i + kv(v, ids) + b'\x08') if isinstance(v, dict) else (b'\x01' + i + v.encode() + b'\0')
    return out

def unkv(b, names):
    p, stack = 0, [{}]
    while True:
        t = b[p]; p += 1
        if t in (8, 11):
            if len(stack) == 1: assert p == len(b); return stack[0]
            stack.pop(); continue
        k = names[struct.unpack_from('<i', b, p)[0]]; p += 4
        if t == 0: d = {}; stack[-1][k] = d; stack.append(d)
        elif t == 1: e = b.index(0, p); stack[-1][k] = b[p:e].decode('latin1'); p = e + 1
        else: n = 8 if t in (7, 10) else 4; stack[-1][k] = b[p:p + n]; p += n

def one(apps):
    ids, out = {}, b''
    for a, d in apps.items():
        body = kv(d, ids) + b'\x08'
        out += struct.pack('<IIIIQ', a, 60 + len(body), 2, 1, 0) + b't' * 20 + struct.pack('<I', 7) + sha(body) + body
    out += b'\0\0\0\0'
    return struct.pack('<IIq', 0x07564429, 1, 16 + len(out)) + out + struct.pack('<I', len(ids)) + b''.join(k.encode() + b'\0' for k in ids)

def many(apps):
    ids, recs, data = {}, b'', b''
    for a, d in apps.items():
        body = kv(d, ids) + b'\x08'; body = sha(body) + body
        recs += struct.pack('<4I', a, len(data), len(body), 37) + struct.pack('<IIQ', 7, 1, 0) + b'\0' + b't' * 20
        data += body
    names = b''.join(k.encode() + b'\0' for k in ids)
    return struct.pack('<9I', 0x0756442A, 1, 0, 256, len(apps), len(recs), len(ids), len(names), len(data)) + b'\0' * 8 + recs + names + data

def read(path):
    b = open(path, 'rb').read(); assert struct.unpack_from('<I', b)[0] == 0x07564429
    t = struct.unpack_from('<q', b, 8)[0]; names = [n.decode('latin1') for n in b[t + 4:].split(b'\0')]
    p, apps = 16, {}
    while True:
        a, n = struct.unpack_from('<II', b, p)
        if not a: return apps
        body = b[p + 68:p + 8 + n]; assert sha(body) == b[p + 48:p + 68]
        apps[a] = unkv(body, names); p += 8 + n

if sys.argv[1] == 'compare':
    a, b = read(sys.argv[2]), read(sys.argv[3])
    print(len(a), len(b), 'apps, changed:', [(k, b[k]['appinfo']['common']['name']) for k in a if a[k] != b.get(k)])
    sys.exit()

def picked(app):
    """The program the Xbox app looks for (read from XboxPcAppFT.exe 2702): a normal start option without a config at once,
    else the first of those for 64-bit Windows by kind, branch and program."""
    normal = lambda v: v.get('type', '') in ('', 'default', 'none')
    o = [v for v in app['appinfo']['config']['launch'].values() if normal(v) or v['type'] in ('option1', 'option2', 'option3')]
    o = [v for v in o if 'windows' in v.get('config', {}).get('oslist', 'windows') and '64' in v.get('config', {}).get('osarch', '64')]
    plain = [v for v in o if 'config' not in v and normal(v)]
    return plain[0]['executable'] if plain else min(o, key=lambda v: (not normal(v), v['config'].get('BetaKey', ''), v['executable']))['executable']

def game(*options):
    return {'appinfo': {'common': {'name': 'x'}, 'config': {'installdir': 'G', 'launch': {str(i): dict(executable=o[0], **({'config': o[1]} if o[1] else {}), **({'type': o[2]} if len(o) > 2 else {})) for i, o in enumerate(options)}}}}

W = {'oslist': 'windows'}
beta = lambda k: dict(W, BetaKey=k)
apps = {
    10: game(('Game.exe', beta('default, valve_review')), ('Test\\Game.exe', beta('aim-assist')), ('Dev.exe', beta('zz')), ('A.exe', dict(beta('a'), osarch='64'), 'option1')),
    20: game(('Good.exe', W), ('Beta.exe', beta('default'))),
    30: game(('Beta.exe', beta('a')), ('Other.exe', beta('b'))),
    40: game(('game.sh', {'oslist': 'linux'}), ('Win.exe', beta('public')), ('A.exe', beta('a'))),
    50: game(('Plain.exe', None)),
    70: game(('Dev.exe', beta('a'), 'option1'), ('Right.exe', beta('public, b'), 'default'), ('Mods.exe', beta('public'), 'option1')),   # as Gothic 1 Remake: right already
    60: game(('Far.exe', beta('default')), ('Test.exe', beta('a'))),   # not installed
}
exe, work = sys.argv[1], sys.argv[2]
bad = 0
def check(name, ok):
    global bad; print('ok  ' if ok else 'FAIL', name); bad += not ok

for form in ('one', 'many'):
    root = os.path.join(work, form); shutil.rmtree(root, ignore_errors=True)
    cache = os.path.join(root, 'appcache'); os.makedirs(os.path.join(root, 'steamapps', 'common', 'G')); os.makedirs(cache)
    for a in (10, 20, 30, 40, 50, 70): open(os.path.join(root, 'steamapps', 'appmanifest_%d.acf' % a), 'w').write('"AppState"\n{\n"installdir"\t"G"\n}')
    target = os.path.join(cache, 'appinfo.vdf')
    if form == 'one': open(target, 'wb').write(one(apps)); os.utime(target, (1e9, 1e9))
    else: os.makedirs(os.path.join(cache, 'appinfo')); open(os.path.join(cache, 'appinfo', 'appinfo_00.vdf'), 'wb').write(many(apps))
    run = lambda: subprocess.run([exe, 'steam', 'once', os.path.normpath(root)], capture_output=True, text=True, timeout=60, creationflags=0x08000000).stdout.strip()
    print(form + ':', run()); got = read(target)
    check('normal option of a game with branches only', picked(apps[10]) == 'Test\\Game.exe' and picked(got[10]) == 'Game.exe')
    check('and where the other one is for Linux', picked(got[40]) == 'Win.exe')
    check('everything else as Steam wrote it', all(got[a] == apps[a] for a in (20, 30, 50, 60, 70)))
    was = open(target, 'rb').read(); second = run()
    check('nothing to do the second time', second == 'current' and open(target, 'rb').read() == was)
print('problems:', bad)
sys.exit(1 if bad else 0)
