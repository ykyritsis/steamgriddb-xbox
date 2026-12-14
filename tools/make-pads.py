# Draws the widget's controller pictures as SVG and renders them with headless Edge. Own drawings, no product photos.
import os, subprocess, sys, tempfile
from PIL import Image
S = tempfile.mkdtemp()
OUT = sys.argv[1]   # SteamGridDB.Xbox/Assets/Pads
W, H = 240, 164

def mirror(half):
    """half: list of segments from the top centre down the left side to the bottom centre. L = [x,y], C = [6 numbers]"""
    pts = [half[0]]
    d = 'M%g %g' % tuple(half[0])
    for s in half[1:]:
        d += (' L' if len(s) == 2 else ' C') + ' '.join('%g' % v for v in s)
        pts.append(s)
    # back up the right side
    prev = [p[-2:] for p in pts]
    for i in range(len(pts) - 1, 0, -1):
        s, to = pts[i], prev[i - 1]
        if len(s) == 2: d += ' L%g %g' % (W - to[0], to[1])
        else: d += ' C%g %g %g %g %g %g' % (W - s[2], s[3], W - s[0], s[1], W - to[0], to[1])
    return d + 'Z'

BODY = dict(
 xbox=[[120,32],[92,32],[84,24,62,22,50,32],[36,44,24,78,17,108],[12,130,16,150,32,150],[48,150,56,128,70,119],[80,113,100,113,120,113]],
 ps5=[[120,34],[90,34],[84,24,60,22,48,32],[36,44,28,76,20,104],[13,130,14,152,30,152],[46,152,50,130,62,121],[72,114,78,118,90,118],[100,118,108,115,120,115]],
 ps4=[[120,36],[88,36],[82,28,60,26,50,34],[38,46,30,76,23,104],[16,130,16,150,31,150],[45,150,52,128,62,114],[70,110,92,112,120,112]],
 switch=[[120,32],[96,32],[78,26,54,28,42,42],[28,60,20,86,16,110],[12,134,18,150,33,149],[48,147,54,126,70,119],[82,115,104,115,120,115]],
 ult=[[120,32],[86,32],[64,28,46,34,38,48],[26,70,20,94,19,114],[18,134,26,146,39,143],[52,140,58,122,72,116],[84,112,104,112,120,112]],
 pro2=[[120,36],[72,36],[44,36,26,52,23,76],[19,102,20,128,30,139],[41,148,55,138,62,124],[68,116,82,116,120,116]],
 dog=[[120,46],[68,46],[40,46,20,62,20,86],[20,110,40,126,64,126],[78,126,88,121,98,121],[106,121,112,121,120,121]],
 three=[[120,44],[90,44],[84,32,58,30,46,40],[32,54,24,82,22,104],[20,128,28,146,42,142],[54,138,58,122,72,118],[88,114,104,118,120,118]],
)

PAL = {  # body light, body dark, edge, trigger, detail, stick, stick rim
 'white': ('#fbfcfd','#c3c8ce','#ffffff','#8d939b','#5b6068','#2b2e33','#6d737b'),
 'black': ('#54585f','#26282c','#7c818a','#44484f','#a9aeb6','#17181b','#5c6168'),
 'grey':  ('#d4d6d8','#8f9399','#f1f2f3','#5e6269','#4b4f55','#33363b','#70757c'),
 'char':  ('#656a72','#33363b','#8d939c','#4c5159','#b8bdc4','#1b1c1f','#777d86'),
 'retro': ('#dfdbd3','#a9a499','#f4f1ea','#7c776d','#5b574f','#3b3e45','#7a7e86'),
}

def stick(x, y, p, r=15, cap=None):
    c = cap or p[5]
    return (f'<circle cx="{x}" cy="{y}" r="{r+2.5}" fill="#000" opacity=".28"/><circle cx="{x}" cy="{y}" r="{r}" fill="{p[6]}"/><circle cx="{x}" cy="{y}" r="{r-1.6}" fill="{c}"/>'
            f'<circle cx="{x}" cy="{y-1}" r="{r-5}" fill="url(#cap)"/><path d="M{x-r+4} {y-3}A{r-3} {r-3} 0 0 1 {x+r-4} {y-3}" fill="none" stroke="#fff" stroke-opacity=".35" stroke-width="1.6"/>')

def dpad(x, y, c, r=13, w=8.4, disc=None, hi=.28):
    a, b = r, w / 2
    path = f'M{x-b} {y-a}h{w}v{a-b}h{a-b}v{w}h-{a-b}v{a-b}h-{w}v-{a-b}h-{a-b}v-{w}h{a-b}z'
    s = f'<circle cx="{x}" cy="{y}" r="{r+3}" fill="{disc}"/>' if disc else ''
    return s + f'<path d="{path}" fill="#000" opacity=".3" transform="translate(0 1.6)"/><path d="{path}" fill="{c}" stroke="#fff" stroke-opacity="{hi}" stroke-width=".9" stroke-linejoin="round"/>'

XB = {'t': '#f2c230', 'l': '#3f8ef0', 'r': '#ee4b44', 'b': '#5cc34e'}
NIN = {'t': '#3f8ef0', 'l': '#4fb457', 'r': '#e5483f', 'b': '#f2c230'}
def abxy(x, y, cols, base='#1d1f22', g=11.5, r=6.4):
    s = ''
    for k, (dx, dy) in {'t': (0,-g), 'l': (-g,0), 'r': (g,0), 'b': (0,g)}.items():
        col = cols[k] if cols else '#e9ebee'
        s += f'<circle cx="{x+dx}" cy="{y+dy+1.2}" r="{r}" fill="#000" opacity=".3"/><circle cx="{x+dx}" cy="{y+dy}" r="{r}" fill="{base}"/><circle cx="{x+dx}" cy="{y+dy}" r="{r-2.3}" fill="{col}"/>'
    return s
def solid(x, y, cols, g=11.5, r=6.2):
    return ''.join(f'<circle cx="{x+dx}" cy="{y+dy+1.2}" r="{r}" fill="#000" opacity=".3"/><circle cx="{x+dx}" cy="{y+dy}" r="{r}" fill="{cols[k]}"/><circle cx="{x+dx-1.5}" cy="{y+dy-2}" r="{r/3:.1f}" fill="#fff" opacity=".4"/>'
                   for k, (dx, dy) in {'t': (0,-g), 'l': (-g,0), 'r': (g,0), 'b': (0,g)}.items())
def ps(x, y, base, ink, g=12):
    s = ''.join(f'<circle cx="{x+dx}" cy="{y+dy}" r="6.6" fill="{base}" stroke="#000" stroke-opacity=".22"/>' for dx, dy in ((0,-g),(-g,0),(g,0),(0,g)))
    i = ink if isinstance(ink, tuple) else (ink,) * 4
    return s + (f'<path d="M{x} {y-g-3.4}l3.3 5.6h-6.6z" fill="none" stroke="{i[0]}" stroke-width="1.5"/><rect x="{x-g-2.7}" y="{y-2.7}" width="5.4" height="5.4" fill="none" stroke="{i[1]}" stroke-width="1.5"/>'
                f'<circle cx="{x+g}" cy="{y}" r="3" fill="none" stroke="{i[2]}" stroke-width="1.5"/><path d="M{x-2.6} {y+g-2.6}l5.2 5.2m0-5.2l-5.2 5.2" stroke="{i[3]}" stroke-width="1.5"/>')
def guide(x, y, r=9, ring='#fff', ink='#33363b'):
    return f'<circle cx="{x}" cy="{y}" r="{r}" fill="{ring}"/><path d="M{x-r*.52} {y-r*.5}Q{x-1} {y-r*.3} {x} {y}T{x+r*.52} {y+r*.58}M{x+r*.52} {y-r*.5}Q{x+1} {y-r*.3} {x} {y}T{x-r*.52} {y+r*.58}" stroke="{ink}" stroke-width="{r*.24:.1f}" fill="none" stroke-linecap="round"/>'
def dot(x, y, c, r=3): return f'<circle cx="{x}" cy="{y}" r="{r}" fill="{c}"/>'
def pill(x, y, c, w=8, h=3.6): return f'<rect x="{x-w/2}" y="{y-h/2}" width="{w}" height="{h}" rx="{h/2}" fill="{c}"/>'

def trig(p, y=24, x=44, w=40, h=26):
    t = f'<path d="M{x} {y+h}Q{x+1} {y-6} {x+w*.62:.1f} {y-9}Q{x+w+3} {y-9} {x+w+4} {y+6}L{x+w+6} {y+h}Z"/>'
    return f'<g fill="{p[3]}" stroke="#000" stroke-opacity=".25">{t}<g transform="translate({W} 0) scale(-1 1)">{t}</g></g>'

def body(shape, p, uid, extra=''):
    d = mirror(BODY[shape])
    return (f'<linearGradient id="b{uid}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{p[0]}"/><stop offset="1" stop-color="{p[1]}"/></linearGradient>'
            f'<clipPath id="c{uid}"><path d="{d}"/></clipPath><path d="{d}" fill="url(#b{uid})"/><g clip-path="url(#c{uid})">{extra}'
            f'<path d="{d}" fill="none" stroke="#000" stroke-opacity=".22" stroke-width="7" transform="translate(0 -2.5)"/><path d="{d}" fill="none" stroke="{p[2]}" stroke-opacity=".85" stroke-width="3.2"/></g>')

def xbox(p, uid, btn=XB, base='#1d1f22', elite=False, old=False, ring='#fff', shape='xbox', grips=None):
    ex = f'<path d="M0 84Q44 92 50 164H0zM240 84Q196 92 190 164H240z" fill="{grips}"/>' if grips else ''
    s = trig(p) + body(shape, p, uid, ex)
    s += stick(66, 60, p, cap='#8d939b' if elite else None) + dpad(92, 90, '#b9bec6' if elite else p[4] if old else p[5], disc='#1b1c1f' if elite else None if old else p[1], r=12)
    s += stick(148, 90, p, cap='#8d939b' if elite else None) + (solid(174, 60, btn) if old else abxy(174, 60, btn, base))
    s += guide(120, 47, 9.5, ring, '#107c10' if old else '#3a3d42') + dot(104, 64, p[4], 3) + dot(136, 64, p[4], 3) + ('' if old else pill(120, 71, p[4]))
    return s

ART = {}
P = PAL
ART['xbox'] = xbox(P['white'], 'xb')
ART['elite'] = xbox(P['black'], 'el', elite=True, grips='#191a1d')
ART['xbox360'] = xbox(P['grey'], 'x3', old=True)
ART['third'] = xbox(P['char'], 'th', btn=None, ring='#9aa0a8', base='#1d1f22')

p = P['white']
pad5 = '<path d="M92 33L96 70Q97 75 102 75H138Q143 75 144 70L148 33Z" fill="#eef0f3" stroke="#3b7bf0" stroke-width="2.4"/>'
low5 = '<path d="M60 121Q66 84 92 80H148Q174 84 180 121L150 130H90Z" fill="#1c1d20"/>'
ART['ps5'] = trig(P['char'], y=25) + body('ps5', p, 'p5', low5 + pad5) + dpad(64, 62, '#eceef1', r=13, w=8, disc='#d5d9de', hi=0) + ps(176, 62, '#f4f5f7', '#80868f') + stick(89, 94, P['black']) + stick(151, 94, P['black']) + pill(120, 92, '#70757d', 10, 4) + dot(84, 44, '#80868f', 2) + dot(156, 44, '#80868f', 2)
p = P['black']
ART['ps4'] = trig(p, y=27) + body('ps4', p, 'p4', '<path d="M90 35V66Q90 71 95 71H145Q150 71 150 66V35Z" fill="#3b3e44" stroke="#17181a" stroke-width="1.5"/>') + '<path d="M98 33H142" stroke="#3b82f6" stroke-width="4.5" stroke-linecap="round"/>' + dpad(64, 62, '#1a1b1e', r=13, w=8.4) + ps(176, 62, '#1a1b1e', ('#4fc3a1','#e08bc0','#ee5a52','#7fa8ee')) + stick(91, 92, p, 14) + stick(149, 92, p, 14) + dot(120, 92, '#8b9098', 3.6)
p = P['char']
ART['switch'] = trig(p, y=26, x=42) + body('switch', p, 'sw', '<path d="M0 88Q42 94 48 164H0zM240 88Q198 94 192 164H240z" fill="#202225"/>') + stick(64, 62, p) + dpad(92, 90, '#1b1c1f', r=12.5) + stick(148, 90, p) + abxy(176, 62, None, '#1b1c1f') + pill(100, 50, '#d7dade', 8, 2.6) + pill(140, 50, '#d7dade', 8, 2.6) + pill(140, 50, '#d7dade', 2.6, 8) + '<rect x="103" y="62" width="7" height="7" rx="1.5" fill="#1b1c1f"/>' + dot(133.5, 65.5, '#1b1c1f', 4)
p = P['white']
ART['8bitdo'] = trig(P['grey'], y=26, x=42) + body('ult', p, '8u') + stick(64, 62, p) + dpad(93, 89, '#2b2e33', r=12) + stick(147, 89, p) + abxy(176, 62, XB) + dot(120, 52, '#2b2e33', 6.5) + dot(120, 52, '#ee7a30', 3) + pill(102, 60, '#5b6068', 8, 4) + pill(138, 60, '#5b6068', 8, 4) + pill(120, 98, '#ee7a30', 12, 3)
p = P['retro']
ART['8bitdo-pro'] = trig(P['retro'], y=29, x=46) + body('pro2', p, '8p', '<rect x="0" y="0" width="240" height="38" fill="#6f7178"/>') + dpad(62, 68, '#3a3d44', r=14.5, w=9.6) + solid(178, 68, NIN, g=12.5, r=6.8) + stick(93, 94, p, 14.5) + stick(147, 94, p, 14.5) + pill(106, 62, '#3a3d44', 11, 5) + pill(134, 62, '#3a3d44', 11, 5) + dot(112, 78, '#8a867c', 3.4) + dot(128, 78, '#8a867c', 3.4)
ART['8bitdo-retro'] = f'<path d="M34 62Q40 40 66 38H88Q96 38 98 48V60zM206 62Q200 40 174 38H152Q144 38 142 48V60z" fill="#7c776d"/>' + body('dog', p, '8r') + '<circle cx="178" cy="86" r="29" fill="#8f949c" opacity=".55"/>' + dpad(62, 86, '#3a3d44', r=18, w=12) + solid(178, 86, NIN, g=14.5, r=7.6) + pill(108, 90, '#4a4d55', 15, 6) + pill(134, 90, '#4a4d55', 15, 6)
p = P['char']
ART['gamesir'] = trig(P['black'], y=24) + body('xbox', P['black'], 'gs', '<path d="M86 24Q60 20 48 34Q36 54 32 84Q66 78 78 106Q96 124 120 124T162 106Q174 78 208 84Q204 54 192 34Q180 20 154 24Z" fill="url(#plate)"/>') + stick(66, 60, P['white'], cap='#26282c') + dpad(92, 90, '#26282c', r=12) + stick(148, 90, P['white'], cap='#26282c') + abxy(174, 60, XB) + dot(120, 48, '#26282c', 8) + '<path d="M120 43.5a4.5 4.5 0 1 0 4.5 4.500h-4" fill="none" stroke="#fff" stroke-width="1.8"/>' + pill(103, 64, '#5b6068', 8, 3.6) + pill(137, 64, '#5b6068', 8, 3.6) + pill(120, 74, '#5b6068', 8, 3.6)
def phone():
    p = P['char']
    side = '<path d="M70 34H40Q18 34 16 60L14 108Q14 134 36 132Q50 130 70 130Z" fill="url(#side)" stroke="#8d939c" stroke-width="2"/>'
    return ('<rect x="62" y="38" width="116" height="84" rx="10" fill="#0c0d0f" stroke="#6b7078" stroke-width="2"/><rect x="70" y="44" width="100" height="72" rx="5" fill="url(#scr)"/>' + side + f'<g transform="translate({W} 0) scale(-1 1)">{side}</g>'
            + stick(42, 60, p, 13) + dpad(44, 98, '#1b1c1f', r=12) + abxy(198, 60, XB, g=10, r=5.6) + stick(196, 98, p, 13))
ART['phone'] = phone()
def handheld(body_l, body_d, edge, p):
    half = [[120,34],[60,34],[34,32,18,40,14,58],[8,84,10,116,20,130],[28,138,42,134,52,130],[60,128,100,128,120,128]]
    d = mirror(half)
    return (f'<linearGradient id="h{p[5][1:]}{body_l[1:]}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{body_l}"/><stop offset="1" stop-color="{body_d}"/></linearGradient>'
            f'<path d="{d}" fill="url(#h{p[5][1:]}{body_l[1:]})" stroke="{edge}" stroke-width="2.4"/><rect x="58" y="42" width="124" height="78" rx="4" fill="#0b0c0e"/><rect x="63" y="46" width="114" height="70" rx="2" fill="url(#scr)"/>'
            + stick(36, 62, p, 12.5) + dpad(37, 95, '#26282c', r=10.5, w=7) + abxy(204, 62, XB, g=9.6, r=5.3) + stick(203, 95, p, 12.5))
ART['handheld'] = handheld('#f7f8f9', '#c2c7cd', '#ffffff', P['white'])
ART['handheld-dark'] = handheld('#54585f', '#26282c', '#7c818a', P['black'])
p = P['char']
ART['pad'] = trig(p, y=27, x=44) + body('three', p, 'pd') + dpad(62, 68, '#1b1c1f', r=13.5, w=9) + abxy(178, 68, None, '#1b1c1f') + stick(93, 96, p, 14) + stick(147, 96, p, 14) + dot(120, 62, '#9aa0a8', 5) + pill(102, 64, '#9aa0a8', 8, 3.6) + pill(138, 64, '#9aa0a8', 8, 3.6)

DEFS = ('<defs><radialGradient id="cap" cx=".5" cy=".3" r=".8"><stop offset="0" stop-color="#fff" stop-opacity=".26"/><stop offset="1" stop-color="#000" stop-opacity=".35"/></radialGradient>'
        '<linearGradient id="scr" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#1f7a35"/><stop offset=".55" stop-color="#134a2a"/><stop offset="1" stop-color="#101c18"/></linearGradient>'
        '<linearGradient id="plate" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f4f5f7"/><stop offset="1" stop-color="#bfc4ca"/></linearGradient>'
        '<linearGradient id="side" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#656a72"/><stop offset="1" stop-color="#33363b"/></linearGradient></defs>')
names = list(ART)
COLS, K = 4, 3
rows = (len(names) + COLS - 1) // COLS
html = '<!doctype html><meta charset=utf-8><style>*{margin:0}body{width:%dpx;height:%dpx}svg.a{position:absolute}</style><svg width=0 height=0 style="position:absolute">%s</svg>' % (COLS * W * K, rows * H * K, DEFS)
for i, n in enumerate(names):
    html += f'<svg class=a style="left:{i%COLS*W*K}px;top:{i//COLS*H*K}px" width="{W*K}" height="{H*K}" viewBox="0 0 {W} {H}">{ART[n]}</svg>'
os.makedirs(OUT, exist_ok=True)
page = os.path.join(S, 'art.html'); open(page, 'w', encoding='utf-8').write(html)
big = os.path.join(S, 'art.png')
subprocess.run([r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe', '--headless=new', '--user-data-dir=' + os.path.join(S, 'edgeprof'), '--hide-scrollbars', '--default-background-color=00000000',
                f'--window-size={COLS*W*K},{rows*H*K}', '--screenshot=' + big, 'file:///' + page.replace('\\', '/')], capture_output=True, timeout=60)
sheet = Image.open(big).convert('RGBA')
test = Image.new('RGB', (COLS * 330, rows * 190), '#1f2024')
from PIL import ImageDraw
for i, n in enumerate(names):
    one = sheet.crop((i % COLS * W * K, i // COLS * H * K, i % COLS * W * K + W * K, i // COLS * H * K + H * K)).resize((W, H), Image.LANCZOS)
    one.save(os.path.join(OUT, n + '.png'), optimize=True)
    x, y = i % COLS * 330, i // COLS * 190
    test.paste(one, (x + 5, y + 5), one)
    small = one.resize((72, 49), Image.LANCZOS); test.paste(small, (x + 250, y + 60), small)
    ImageDraw.Draw(test).text((x + 252, y + 120), n, fill='#9a9ca1')
test.save(os.path.join(S, 'art-sheet.png'))
print(len(names), 'drawn', sum(os.path.getsize(os.path.join(OUT, n + '.png')) for n in names) // 1024, 'KB')
