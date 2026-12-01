# -*- coding: utf-8 -*-
"""
Teknik ekip ve scout havuzu üretici — Assets/StreamingAssets/Staff.csv (SuperLig; Tasarım §7.0 "Teknik ekip ve scout kadrosu"): genel koç, kaleci koçu, kondisyon koçu, fizyoterapist, scout.
Kullanım:  python make_staff.py <FM27_Oyun.csv> <Staff.csv> [seed]
Girdi oyunun oyuncu dosyasıdır (Name ve Nation sütunları okunur). Adlar oyuncu dosyasından ülke ülke ad ve soyad listeleri çıkarılarak, aynı ülkeden ad + soyad birleştirilerek üretilir (ülkede sık geçen adlar daha sık
seçilir; gerçek bir oyuncunun tam adıyla çakışan ad atılır; 40'tan az oyuncusu olan ülke kullanılmaz). Her kişiye önce bir KALİTE bandı ve hedefi (Quality 70–200, FM'in CA'sı
gibi; %55 2–2½★, %30 3–3½★, %15 4–5★; 2★'ın altı yok) çekilir, nitelikler (1–20) rolüne göre kalitenin etrafında dağıtılır, yaş ve yıllık maaş kaliteden hesaplanır (maaş üstel: kalite 50 → €100K, 195 → €3,5M; her yıldız ≈ ×2,7 — yıldızı yüksek personel çok daha pahalı). Deterministik (seed).
"""
import csv, random, sys, math, collections, unicodedata

src, dst = sys.argv[1], sys.argv[2]
seed = int(sys.argv[3]) if len(sys.argv) > 3 else 2026
rnd = random.Random(seed)

rows = list(csv.DictReader(open(src, encoding='utf-8-sig')))
nat_count = collections.Counter(r['Nation'] for r in rows)
first = collections.defaultdict(collections.Counter); last = collections.defaultdict(collections.Counter); real = set()
for r in rows:
    parts = r['Name'].split()
    real.add(r['Name'].strip().lower())
    if len(parts) < 2: continue
    first[r['Nation']][parts[0]] += 1; last[r['Nation']][' '.join(parts[1:])] += 1
nations = [n for n, c in nat_count.items() if c >= 40]
weights = [nat_count[n] for n in nations]          # ülke sıklığı veritabanındaki oyuncu sayısıyla orantılı

def pick_name(nation):
    fs, fw = zip(*first[nation].items()); ls, lw = zip(*last[nation].items())
    for _ in range(50):
        name = f"{rnd.choices(fs, fw)[0]} {rnd.choices(ls, lw)[0]}"
        if name.lower() not in real and name not in used: used.add(name); return name
    return None
used = set()

def clamp(v, lo, hi): return max(lo, min(hi, v))
def attr(center, sigma=2.0, lo=1, hi=20): return int(clamp(round(rnd.gauss(center, sigma)), lo, hi))
# Kalite bantları (ekranda yıldız = kalite / 40, yarım adım): 2–2½★ = 70–109, 3–3½★ = 110–149, 4–5★ = 150–200. Havuzun %55'i alt, %30'u orta, %15'i üst bantta; 2★'ın altında kimse yok.
# Hedef kalite banttan çekilir (üst bantta 4★'a yığılan üçgen dağılım — 5★ seyrek), nitelikler bunun etrafında dağıtılır; hesaplanan kalite bandın dışına düşerse nitelikler yeniden çekilir.
BANDS = [(70, 109, 0.55), (110, 149, 0.30), (150, 200, 0.15)]
def pick_band():
    r = rnd.random(); acc = 0.0
    for b in BANDS:
        acc += b[2]
        if r < acc: return b
    return BANDS[-1]
def target_q(band):
    lo, hi, _ = band
    return int(round(rnd.triangular(lo, hi, lo + 10))) if lo >= 150 else rnd.randint(lo, hi)

# Roller ve havuz büyüklükleri: genel koç 450, kaleci koçu 150, kondisyon koçu 150, fizyoterapist 150, scout 450
ROLES = [('Coach', 450), ('GkCoach', 150), ('FitnessCoach', 150), ('Physio', 150), ('Scout', 450)]
COLS = ['ID', 'Name', 'Nation', 'Age', 'Role', 'Quality', 'Attacking', 'Defending', 'Fitness', 'Goalkeeping', 'Mental', 'Tactical', 'Technical', 'Youngsters',
        'ManManagement', 'Motivating', 'Discipline', 'Determination', 'JudgingAbility', 'JudgingPotential', 'Adaptability', 'Physiotherapy', 'Wage']
out = []; sid = 1
for role, n in ROLES:
    for _ in range(n):
        band = pick_band(); q = target_q(band); c = q / 10.0          # 7–20: ana niteliklerin merkezi
        low = q / 20.0 + 2                   # 5,5–12: rol dışı niteliklerin merkezi
        nation = rnd.choices(nations, weights)[0]
        name = pick_name(nation)
        while name is None:
            nation = rnd.choices(nations, weights)[0]; name = pick_name(nation)
        age = int(clamp(round(rnd.gauss(45 + (q - 100) / 10.0, 8)), 30, 68))
        for attempt in range(200):   # hesaplanan kalite hedef bantta kalana dek nitelikler yeniden çekilir
          a = dict.fromkeys(COLS, 0)
          a.update(ID=sid, Name=name, Nation=nation, Age=age, Role=role, Quality=q)
          if role == 'Coach':
              a.update(Attacking=attr(c), Defending=attr(c), Tactical=attr(c), Technical=attr(c), Mental=attr(c - 1), Fitness=attr(low), Goalkeeping=attr(low - 2), Physiotherapy=attr(low - 2))
          elif role == 'GkCoach':
              a.update(Goalkeeping=attr(c), Technical=attr(c - 1), Mental=attr(c - 1), Attacking=attr(low - 2), Defending=attr(low), Tactical=attr(low - 1), Fitness=attr(low), Physiotherapy=attr(low - 2))
          elif role == 'FitnessCoach':
              a.update(Fitness=attr(c), Mental=attr(c - 1), Attacking=attr(low - 2), Defending=attr(low - 1), Tactical=attr(c - 1), Technical=attr(low - 1), Goalkeeping=attr(low - 3), Physiotherapy=attr(low))
          elif role == 'Physio':
              a.update(Physiotherapy=attr(c), Fitness=attr(c - 1), Mental=attr(c - 1), Attacking=attr(low - 3), Defending=attr(low - 3), Tactical=attr(low - 2), Technical=attr(low - 2), Goalkeeping=attr(low - 3))
          else:
              a.update(JudgingAbility=attr(c), JudgingPotential=attr(c - 0.5), Adaptability=attr(11, 3.5))
          if role != 'Scout':
              a.update(Youngsters=attr(q / 12.0 + 3, 2.5), ManManagement=attr(q / 12.0 + 3, 2.5), Motivating=attr(q / 12.0 + 3, 2.5), Discipline=attr(10, 3.5))
          a['Determination'] = attr(11, 3.5)
          # Kalite = rolün ana niteliklerinin ortalaması × 10 (ekranda yıldız: Quality / 40; listeler bu değere göre dilimlenir) — oyunda StaffEffects aynı formülle okur
          if role == 'Coach': qf = round((a['Attacking'] + a['Defending'] + a['Tactical'] + a['Technical'] + a['Mental']) / 5 * 10)
          elif role == 'GkCoach': qf = round((a['Goalkeeping'] * 3 + a['Technical'] + a['Mental']) / 5 * 10)
          elif role == 'FitnessCoach': qf = round((a['Fitness'] * 3 + a['Mental'] + a['Tactical']) / 5 * 10)
          elif role == 'Physio': qf = round((a['Physiotherapy'] * 3 + a['Fitness'] + a['Mental']) / 5 * 10)
          else: qf = round((a['JudgingAbility'] + a['JudgingPotential']) / 2 * 10)
          if band[0] <= qf <= band[1]: break
        a['Quality'] = q = qf
        wage = 100_000 * 35 ** ((q - 50) / 145) * rnd.uniform(0.9, 1.1)   # üstel: q 50 → €100K, 195 → €3,5M; her yıldız (40 kalite) ≈ ×2,7 — 2★ ≈ €215K, 3★ ≈ €545K, 4★ ≈ €1,4M, 5★ ≈ €3,5M (yıllık)
        a['Wage'] = int(round(wage / 10_000) * 10_000)
        out.append(a); sid += 1

with open(dst, 'w', encoding='utf-8', newline='') as f:
    w = csv.DictWriter(f, fieldnames=COLS); w.writeheader()
    for a in out: w.writerow(a)
qs = [a['Quality'] for a in out]
print(f"{len(out)} kişi → {dst}; kalite ort {sum(qs)/len(qs):.0f}, en düşük {min(qs)}, 2–2½★ {sum(70 <= q < 110 for q in qs)} · 3–3½★ {sum(110 <= q < 150 for q in qs)} · 4–5★ {sum(q >= 150 for q in qs)}, maaş toplamı {sum(a['Wage'] for a in out)/1e6:.1f}M, ülke {len(set(a['Nation'] for a in out))}")
