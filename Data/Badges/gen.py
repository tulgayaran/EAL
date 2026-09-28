# Amblem üreteci — çıktı tasarımın VARSAYILAN renkleriyle boyanmış normal PNG (klasörde bakınca amblem görünür). Oyun çalışma anında pikselleri
# varsayılan çifte (crests.json → ClubLogos.cs gömülü tablo: primary, secondary; vurgu = koyu birincilde beyaz, açıkta siyah) göre ağırlıklara ayrıştırır ve
# kulübün seçtiği renklerle yeniden boyar (Crests.Texture(id, primary, secondary)). SVG'de P/S/K yer tutucuları son adımda gerçek renklerle değiştirilir.
import cairosvg, math, json, os
from PIL import Image
W = 256
P, S, K = '#FF0000', '#00FF00', '#0000FF'   # yer tutucu kanallar

def shield(p, s):
    return f'<path d="M40 30 H216 V140 C216 200 160 232 128 240 C96 232 40 200 40 140 Z" fill="{p}" stroke="{s}" stroke-width="10" stroke-linejoin="round"/>'
def shield_pointed(p, s):
    return f'<path d="M36 34 H220 V150 L128 238 L36 150 Z" fill="{p}" stroke="{s}" stroke-width="10" stroke-linejoin="round"/>'
def circle(p, s):
    return f'<circle cx="128" cy="128" r="104" fill="{p}" stroke="{s}" stroke-width="12"/>'
def hexagon(p, s):
    pts = ' '.join(f'{128+104*math.cos(math.radians(a)):.1f},{128+104*math.sin(math.radians(a)):.1f}' for a in range(-90, 270, 60))
    return f'<polygon points="{pts}" fill="{p}" stroke="{s}" stroke-width="10" stroke-linejoin="round"/>'
def diamond(p, s):
    return f'<polygon points="128,22 234,128 128,234 22,128" fill="{p}" stroke="{s}" stroke-width="10" stroke-linejoin="round"/>'
def star(cx, cy, r, fill, n=5, inner=0.45, rot=-90):
    pts = []
    for i in range(2 * n):
        a = math.radians(rot + i * 180 / n); rr = r if i % 2 == 0 else r * inner
        pts.append(f'{cx+rr*math.cos(a):.1f},{cy+rr*math.sin(a):.1f}')
    return f'<polygon points="{" ".join(pts)}" fill="{fill}"/>'
def pol(pts, fill, extra=''):
    return f'<polygon points="{" ".join(f"{x:.1f},{y:.1f}" for x, y in pts)}" fill="{fill}" {extra}/>'
def rot(body, deg, cx=128, cy=128):
    return f'<g transform="rotate({deg} {cx} {cy})">{body}</g>'

designs = []
def add(id, name, p, s, body, shape='shield'):
    designs.append(dict(id=id, name=name, primary=p, secondary=s, body=body, shape=shape))

# ---- 1–20: eski tasarımlar (renkler yer tutucuya çevrildi) ----
add('crest01', 'Crimson Stripes', '#C0262E', '#FFFFFF', '<g clip-path="url(#c)">' + ''.join(f'<rect x="{40+i*35.2}" y="0" width="17.6" height="256" fill="{S}"/>' for i in range(5)) + f'</g><rect x="40" y="30" width="176" height="34" fill="{P}"/>')
add('crest02', 'Azure Star', '#1F4FBF', '#FFFFFF', star(128, 128, 62, S) + f'<circle cx="128" cy="128" r="104" fill="none" stroke="{S}" stroke-width="4" stroke-dasharray="6 8"/>', 'circle')
add('crest03', 'Golden Chevron', '#E0B020', '#111111', f'<polygon points="60,150 128,86 196,150 196,182 128,118 60,182" fill="{S}"/><polygon points="60,100 128,36 196,100 196,120 128,56 60,120" fill="{S}" opacity="0.35"/>', 'hexagon')
add('crest04', 'Emerald Band', '#1E8F4E', '#FFFFFF', f'<g clip-path="url(#c)"><polygon points="0,180 180,0 236,0 0,236" fill="{S}"/><polygon points="20,236 236,20 256,60 60,256" fill="{S}" opacity="0.4"/></g>', 'diamond')
add('crest05', 'Violet Crescent', '#5B2A86', '#F2C94C', f'<circle cx="128" cy="122" r="58" fill="{S}"/><circle cx="150" cy="110" r="52" fill="{P}"/>', 'pointed')
add('crest06', 'Amber Bars', '#141414', '#F39C12', '<g clip-path="url(#c)">' + ''.join(f'<rect x="0" y="{70+i*48}" width="256" height="22" fill="{S}"/>' for i in range(3)) + '</g>')
wave = ''.join(f'<path d="M24 {120+i*30} q26 -18 52 0 t52 0 t52 0 t52 0" fill="none" stroke="{S}" stroke-width="10" stroke-linecap="round"/>' for i in range(3))
add('crest07', 'Sea Wave', '#1FA3A8', '#123C6B', '<g clip-path="url(#c)">' + wave + '</g>', 'circle')
add('crest08', 'Lightning', '#2F3542', '#A4D65E', f'<polygon points="150,44 92,140 128,140 104,222 172,116 136,116 160,44" fill="{S}"/>')
petals = ''.join(f'<ellipse cx="128" cy="86" rx="20" ry="42" fill="{S}" transform="rotate({i*60} 128 128)"/>' for i in range(6))
add('crest09', 'Claret Rose', '#7A1F3D', '#8FC7F0', petals + f'<circle cx="128" cy="128" r="22" fill="{P}"/>', 'circle')
anchor = f'<rect x="121" y="70" width="14" height="110" fill="{S}"/><circle cx="128" cy="58" r="14" fill="none" stroke="{S}" stroke-width="10"/><rect x="84" y="96" width="88" height="12" fill="{S}"/><path d="M60 160 q68 70 136 0 l-18 -14 q-50 40 -100 0 z" fill="{S}"/>'
add('crest10', 'Iron Anchor', '#5C6370', '#C0262E', anchor)
towers = f'<rect x="68" y="90" width="36" height="120" fill="{S}"/><rect x="152" y="90" width="36" height="120" fill="{S}"/>' + ''.join(f'<rect x="{x}" y="76" width="10" height="16" fill="{S}"/>' for x in (66, 80, 94, 150, 164, 178)) + f'<rect x="104" y="150" width="48" height="60" fill="{S}" opacity="0.6"/>'
add('crest11', 'Twin Towers', '#12285A', '#FFFFFF', towers)
rays = ''.join(f'<polygon points="128,128 {128+104*math.cos(math.radians(a-7)):.1f},{128+104*math.sin(math.radians(a-7)):.1f} {128+104*math.cos(math.radians(a+7)):.1f},{128+104*math.sin(math.radians(a+7)):.1f}" fill="{S}" opacity="0.9"/>' for a in range(0, 360, 30))
add('crest12', 'Sunburst', '#E8641B', '#FFFFFF', '<g clip-path="url(#c)">' + rays + f'</g><circle cx="128" cy="128" r="40" fill="{P}" stroke="{S}" stroke-width="8"/>', 'circle')
add('crest13', 'Silver Cross', '#6B1E2E', '#E6E6E6', f'<rect x="112" y="52" width="32" height="150" fill="{S}"/><rect x="66" y="100" width="124" height="32" fill="{S}"/>')
checks = '<g clip-path="url(#c)">' + ''.join(f'<rect x="{x}" y="{y}" width="32" height="32" fill="{S}"/>' for x in range(40, 256, 64) for y in range(30, 256, 64)) + ''.join(f'<rect x="{x}" y="{y}" width="32" height="32" fill="{S}"/>' for x in range(72, 256, 64) for y in range(62, 256, 64)) + '</g>'
add('crest14', 'Checkerboard', '#C0262E', '#FFFFFF', checks)
add('crest15', 'Mountain Peaks', '#2E7D32', '#FFFFFF', f'<g clip-path="url(#c)"><polygon points="20,200 88,90 130,160 160,120 236,200" fill="{S}"/><polygon points="88,90 100,110 76,110" fill="{P}"/><polygon points="160,120 170,136 150,136" fill="{P}"/></g>', 'circle')
wing = ''.join(f'<polygon points="{60+i*14},{70+i*26} 196,{70+i*26} 196,{86+i*26} {60+i*14},{86+i*26}" fill="{S}" opacity="{1-i*0.12}"/>' for i in range(5))
add('crest16', 'Falcon Wing', '#1A1A1A', '#FFFFFF', wing)
add('crest17', 'Star Trio', '#3D8FD1', '#FFFFFF', star(128, 88, 30, S) + star(92, 150, 30, S) + star(164, 150, 30, S), 'circle')
add('crest18', 'Halved', '#1E5BC6', '#101010', f'<g clip-path="url(#c)"><rect x="128" y="0" width="128" height="256" fill="{S}"/></g><circle cx="128" cy="132" r="36" fill="none" stroke="{K}" stroke-width="10"/>')
add('crest19', 'Quartered', '#1B8A3A', '#F4D03F', f'<g clip-path="url(#c)"><rect x="128" y="0" width="128" height="128" fill="{S}"/><rect x="0" y="128" width="128" height="128" fill="{S}"/></g>')
add('crest20', 'Northern Saltire', '#F4F4F4', '#C0262E', f'<g clip-path="url(#c)"><polygon points="24,40 40,24 232,216 216,232" fill="{S}"/><polygon points="216,24 232,40 40,232 24,216" fill="{S}"/></g>', 'hexagon')

# ---- 21–30: örneklerden sadeleştirilmiş yeni tasarımlar ----
# 21 Pusula: lacivert daire, altın sekiz köşeli pusula yıldızı + ince halka
compass = star(128, 128, 84, S, n=4, inner=0.22) + star(128, 128, 54, S, n=4, inner=0.28, rot=-45) + f'<circle cx="128" cy="128" r="12" fill="{P}"/><circle cx="128" cy="128" r="94" fill="none" stroke="{S}" stroke-width="3"/>'
add('crest21', 'Compass Rose', '#0F2B5B', '#E8C547', compass, 'circle')
# 22 Çam ormanı: sivri kalkan, üç beyaz çam + dere
def pine(cx, base, h, w, fill):
    layers = ''
    for i in range(3):
        y0 = base - i * h * 0.28; hh = h * (0.55 - i * 0.08); ww = w * (1 - i * 0.22)
        layers += pol([(cx, y0 - hh), (cx + ww / 2, y0), (cx - ww / 2, y0)], fill)
    return layers + f'<rect x="{cx-5}" y="{base-2}" width="10" height="16" fill="{fill}"/>'
pines = pine(128, 150, 96, 74, S) + pine(80, 166, 76, 58, S) + pine(176, 166, 76, 58, S) + f'<path d="M40 200 q44 -16 88 0 t88 0" fill="none" stroke="{S}" stroke-width="8" stroke-linecap="round"/>'
add('crest22', 'Pine Forest', '#1F5F3A', '#FFFFFF', '<g clip-path="url(#c)">' + pines + '</g>', 'pointed')
# 23 Deniz feneri: kalkan, altın kule + ışık huzmeleri + dalgalar
lighthouse = (f'<polygon points="80,64 176,64 128,20" fill="{S}" opacity="0.35"/>'
              f'<polygon points="0,52 106,74 106,84 0,110" fill="{S}" opacity="0.28"/><polygon points="256,52 150,74 150,84 256,110" fill="{S}" opacity="0.28"/>'
              f'<polygon points="112,84 144,84 156,178 100,178" fill="{S}"/><rect x="108" y="70" width="40" height="16" fill="{S}"/><rect x="104" y="60" width="48" height="8" fill="{S}"/>'
              f'<rect x="118" y="96" width="20" height="10" fill="{P}"/><rect x="116" y="122" width="24" height="10" fill="{P}"/><rect x="114" y="148" width="28" height="10" fill="{P}"/>'
              + ''.join(f'<path d="M24 {190+i*18} q26 -14 52 0 t52 0 t52 0 t52 0" fill="none" stroke="{S}" stroke-width="7" stroke-linecap="round"/>' for i in range(2)))
add('crest23', 'Lighthouse', '#0B2545', '#F2C14E', '<g clip-path="url(#c)">' + lighthouse + '</g>')
# 24 Çapraz kılıçlar: siyah kalkan, gümüş iki kılıç
sword = f'<polygon points="128,36 138,50 136,150 120,150 118,50" fill="{S}"/><rect x="104" y="148" width="48" height="12" rx="4" fill="{S}"/><rect x="122" y="160" width="12" height="30" fill="{S}"/><circle cx="128" cy="198" r="9" fill="{S}"/>'
add('crest24', 'Crossed Swords', '#1A1A1A', '#D9D9D9', rot(sword, -35, 128, 130) + rot(sword, 35, 128, 130))
# 25 Yonca: beyaz daire, yeşil üç yapraklı yonca
leaf = f'<circle cx="112" cy="70" r="26" fill="{S}"/><circle cx="144" cy="70" r="26" fill="{S}"/><circle cx="128" cy="92" r="24" fill="{S}"/>'
shamrock = rot(leaf, 0) + rot(leaf, 120) + rot(leaf, 240) + f'<path d="M128 130 q6 40 26 60" fill="none" stroke="{S}" stroke-width="12" stroke-linecap="round"/>'
add('crest25', 'Shamrock', '#FFFFFF', '#1E8F4E', shamrock, 'circle')
# 26 Güneş ve deniz: kalkan, ufukta güneş + ışınlar + dalgalar
sun = f'<circle cx="128" cy="120" r="34" fill="{S}"/>' + ''.join(f'<polygon points="128,120 {128+80*math.cos(math.radians(a-6)):.1f},{120+80*math.sin(math.radians(a-6)):.1f} {128+80*math.cos(math.radians(a+6)):.1f},{120+80*math.sin(math.radians(a+6)):.1f}" fill="{S}" opacity="0.8"/>' for a in range(195, 350, 22))
sea = f'<rect x="0" y="120" width="256" height="136" fill="{P}"/>' + ''.join(f'<path d="M24 {138+i*22} q26 -14 52 0 t52 0 t52 0 t52 0" fill="none" stroke="{S}" stroke-width="8" stroke-linecap="round"/>' for i in range(4))
add('crest26', 'Sun and Sea', '#0B2545', '#F2C14E', '<g clip-path="url(#c)">' + sun + sea + '</g>')
# 27 Futbol topu: siyah kalkan, beyaz top + siyah beşgenler
def pent(cx, cy, r, fill, rot_=-90):
    return pol([(cx + r * math.cos(math.radians(rot_ + i * 72)), cy + r * math.sin(math.radians(rot_ + i * 72))) for i in range(5)], fill)
ball = f'<circle cx="128" cy="134" r="70" fill="{S}"/>' + pent(128, 134, 24, P)
for i in range(5):
    a = math.radians(-90 + i * 72); cx, cy = 128 + 58 * math.cos(a), 134 + 58 * math.sin(a)
    ball += pent(cx, cy, 20, P, rot_=-90 + i * 72 + 36)
    ball += f'<line x1="{128+24*math.cos(a):.1f}" y1="{134+24*math.sin(a):.1f}" x2="{cx:.1f}" y2="{cy:.1f}" stroke="{P}" stroke-width="5"/>'
ball += f'<circle cx="128" cy="134" r="70" fill="none" stroke="{P}" stroke-width="6"/>'
add('crest27', 'The Ball', '#1E1E1E', '#FFFFFF', ball)
# 28 Kar tanesi: lacivert daire, buz mavisi altı kollu tane
arm = f'<line x1="128" y1="128" x2="128" y2="40" stroke="{S}" stroke-width="10" stroke-linecap="round"/><line x1="128" y1="70" x2="108" y2="52" stroke="{S}" stroke-width="8" stroke-linecap="round"/><line x1="128" y1="70" x2="148" y2="52" stroke="{S}" stroke-width="8" stroke-linecap="round"/><line x1="128" y1="98" x2="112" y2="84" stroke="{S}" stroke-width="7" stroke-linecap="round"/><line x1="128" y1="98" x2="144" y2="84" stroke="{S}" stroke-width="7" stroke-linecap="round"/>'
flake = ''.join(rot(arm, i * 60) for i in range(6)) + f'<circle cx="128" cy="128" r="12" fill="{S}"/>'
add('crest28', 'Snowflake', '#0F2B5B', '#A9DDF3', flake, 'circle')
# 29 Trident: koyu deniz mavisi daire, camgöbeği üç dişli mızrak + dalgalar
trident = (f'<rect x="122" y="92" width="12" height="96" rx="4" fill="{S}"/>'
           f'<polygon points="128,36 120,68 136,68" fill="{S}"/>'
           f'<path d="M84 74 v30 q0 22 22 22 h44 q22 0 22 -22 v-30" fill="none" stroke="{S}" stroke-width="11" stroke-linecap="round"/>'
           f'<polygon points="84,74 76,60 92,60" fill="{S}"/><polygon points="172,74 164,60 180,60" fill="{S}"/>'
           f'<rect x="96" y="122" width="64" height="10" rx="4" fill="{S}"/>'
           + ''.join(f'<path d="M40 {196+i*18} q22 -12 44 0 t44 0 t44 0 t44 0" fill="none" stroke="{S}" stroke-width="7" stroke-linecap="round"/>' for i in range(2)))
add('crest29', 'Trident', '#0F2B3F', '#3EDBF0', '<g clip-path="url(#c)">' + trident + '</g>', 'circle')
# 30 Tapınak ve defne: siyah daire, altın alınlık + dört sütun + defne yaprakları
temple = (f'<polygon points="60,104 128,64 196,104" fill="{S}"/><rect x="64" y="108" width="128" height="10" fill="{S}"/>'
          + ''.join(f'<rect x="{x}" y="122" width="14" height="52" fill="{S}"/>' for x in (70, 104, 138, 172))
          + f'<rect x="60" y="178" width="136" height="10" fill="{S}"/><rect x="54" y="192" width="148" height="8" fill="{S}" opacity="0.7"/>')
laurel = ''
for side in (-1, 1):
    for i in range(7):
        a = math.radians(200 + i * 20) if side < 0 else math.radians(340 - i * 20)
        cx, cy = 128 + 92 * math.cos(a), 140 + 92 * math.sin(a)
        laurel += f'<ellipse cx="{cx:.1f}" cy="{cy:.1f}" rx="7" ry="14" fill="{S}" transform="rotate({math.degrees(a)+90:.0f} {cx:.1f} {cy:.1f})"/>'
add('crest30', 'Acropolis', '#101010', '#E8C547', temple + laurel, 'circle')

shapes = {'shield': shield, 'pointed': shield_pointed, 'circle': circle, 'hexagon': hexagon, 'diamond': diamond}
os.makedirs('out', exist_ok=True); os.makedirs('preview', exist_ok=True)

def hex2rgb(h): h = h.lstrip('#'); return tuple(int(h[i:i+2], 16) for i in (0, 2, 4))
def accent(pr): return (20, 20, 20) if 0.299 * pr[0] + 0.587 * pr[1] + 0.114 * pr[2] > 140 else (255, 255, 255)
def composite(img, p0, s0, p, s):   # C# ile aynı (Crests.Texture): piksel = wP·P0 + wS·S0 + wK·K0 ayrıştırması (en küçük kareler), sonra yeni renklerle toplanır
    P0, S0 = hex2rgb(p0), hex2rgb(s0); K0 = accent(P0)
    P1, S1 = hex2rgb(p), hex2rgb(s); K1 = accent(P1)
    u = [S0[i] - P0[i] for i in range(3)]; v = [K0[i] - P0[i] for i in range(3)]
    uu = sum(x * x for x in u); vv = sum(x * x for x in v); uv = sum(u[i] * v[i] for i in range(3)); det = uu * vv - uv * uv
    px = img.load(); out = Image.new('RGBA', img.size); po = out.load()
    for y in range(img.size[1]):
        for x in range(img.size[0]):
            r, g, b, a = px[x, y]
            if a == 0: po[x, y] = (0, 0, 0, 0); continue
            d = (r - P0[0], g - P0[1], b - P0[2]); bu = sum(d[i] * u[i] for i in range(3)); bv = sum(d[i] * v[i] for i in range(3))
            if det > 1e-3 * uu * vv and det > 1: ws = (bu * vv - bv * uv) / det; wk = (bv * uu - bu * uv) / det
            else: ws = bu / uu if uu > 0 else 0; wk = 0
            ws = min(1, max(0, ws)); wk = min(1, max(0, wk))
            if ws + wk > 1: t = ws + wk; ws /= t; wk /= t
            wp = 1 - ws - wk
            po[x, y] = tuple(int(round(wp * P1[i] + ws * S1[i] + wk * K1[i])) for i in range(3)) + (a,)
    return out

for d in designs:
    base = shapes[d['shape']](P, S)
    clipshape = base.replace(f'stroke="{S}"', 'stroke="none"')
    outline = base.replace(f'fill="{P}"', 'fill="none"')
    svg = '<svg xmlns="http://www.w3.org/2000/svg" width="%d" height="%d" viewBox="0 0 256 256"><defs><clipPath id="c">%s</clipPath></defs>%s%s%s</svg>' % (W, W, clipshape, base, d['body'], outline)
    pr = hex2rgb(d['primary']); lum = 0.299 * pr[0] + 0.587 * pr[1] + 0.114 * pr[2]
    k0 = '#141414' if lum > 140 else '#FFFFFF'
    svg = svg.replace(P, d['primary']).replace(S, d['secondary']).replace(K, k0)   # yer tutucular → varsayılan renkler
    cairosvg.svg2png(bytestring=svg.encode(), write_to=f'out/{d["id"]}.png', output_width=256, output_height=256)
    Image.open(f'out/{d["id"]}.png').convert('RGBA').save(f'preview/{d["id"]}.png')
json.dump([{k: d[k] for k in ('id', 'name', 'primary', 'secondary')} for d in designs], open('out/crests.json', 'w'), indent=1)

# önizleme sayfası: varsayılan renkler + iki tasarımın başka renklerle boyanmış hali
th = 132; cols = 10; rows = (len(designs) + cols - 1) // cols + 1
sheet = Image.new('RGBA', (cols * th, rows * th), (28, 30, 36, 255))
for i, d in enumerate(designs):
    im = Image.open(f'preview/{d["id"]}.png'); im.thumbnail((th - 12, th - 12)); sheet.paste(im, ((i % cols) * th + 6, (i // cols) * th + 6), im)
alt = [('crest21', '#C0392B', '#FFFFFF'), ('crest25', '#1B2A6B', '#F1C40F'), ('crest27', '#1E8449', '#FFFFFF'), ('crest01', '#111111', '#E67E22'), ('crest23', '#6C3483', '#FFFFFF'), ('crest30', '#FFFFFF', '#C0392B')]
for i, (id, p, s) in enumerate(alt):
    d0 = next(d for d in designs if d['id'] == id)
    im = composite(Image.open(f'out/{id}.png').convert('RGBA'), d0['primary'], d0['secondary'], p, s); im.thumbnail((th - 12, th - 12)); sheet.paste(im, (i * th + 6, (rows - 1) * th + 6), im)
sheet.save('sheet.png')
print(len(designs))
