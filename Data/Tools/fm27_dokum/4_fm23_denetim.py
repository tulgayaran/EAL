# Bağımsız denetim: FM2023 veri kümesi (oyun içi dışa aktarım) ↔ FM27 dökümü, sütun sütun
import csv, sys, math, collections
csv.field_size_limit(10**9)
f23, f27 = sys.argv[1], sys.argv[2]
M = {'Acc':'attributes_acceleration','Wor':'attributes_work_rate','Vis':'attributes_vision','Thr':'attributes_throwing','Tec':'attributes_technique','Tea':'attributes_teamwork','Tck':'attributes_tackling','Str':'attributes_strength','Sta':'attributes_stamina','TRO':'attributes_rushing_out','Ref':'attributes_reflexes','Pun':'attributes_punching','Pos':'attributes_positioning','Pen':'attributes_penalty_taking','Pas':'attributes_passing','Pac':'attributes_pace','1v1':'attributes_one_on_ones','OtB':'attributes_off_the_ball','Nat.1':'attributes_natural_fitness','Mar':'attributes_marking','L Th':'attributes_long_throws','Lon':'attributes_long_shots','Ldr':'attributes_leadership','Kic':'attributes_kicking','Jum':'attributes_jumping_reach','Hea':'attributes_heading','Han':'attributes_handling','Fre':'attributes_free_kick_taking','Fla':'attributes_flair','Fir':'attributes_first_touch','Fin':'attributes_finishing','Ecc':'attributes_eccentricity','Dri':'attributes_dribbling','Det':'attributes_determination','Dec':'attributes_decisions','Cro':'attributes_crossing','Cor':'attributes_corners','Cnt':'attributes_concentration','Cmp':'attributes_composure','Com':'attributes_communication','Cmd':'attributes_command_of_area','Bra':'attributes_bravery','Bal':'attributes_balance','Ant':'attributes_anticipation','Agi':'attributes_agility','Agg':'attributes_aggression','Aer':'attributes_aerial_reach','Vers':'attributes_versatility','Inj Pr':'attributes_injury_proneness','Imp M':'attributes_important_matches','Dirt':'attributes_dirtiness','Cons':'attributes_consistency','Temp':'personality_temperament','Spor':'personality_sportsmanship','Prof':'personality_professionalism','Pres':'personality_pressure','Loy':'personality_loyalty','Amb':'personality_ambition','Ada':'personality_adaptability','Cont':'personality_controversy'}
GK = {'Thr','TRO','Ref','Pun','1v1','Kic','Han','Ecc','Com','Cmd','Aer'}
def I(v):
    try: return int(v)
    except Exception: return None
a = {}
with open(f23, encoding='utf-8-sig', newline='') as f:
    for r in csv.DictReader(f): a[r['UID']] = r
pairs = []
with open(f27, encoding='utf-8', newline='') as f:
    for r in csv.DictReader(f):
        x = a.get(r['unique_id'])
        if x: pairs.append((x, r))
print('FM2023 kümesi', len(a), 'oyuncu; FM27 ile ortak (UID)', len(pairs))
same_name = sum(1 for x, r in pairs if x['Name'].split()[-1].lower() in (r['name'] + ' ' + r['full_name']).lower()); print('soyadı tutan', same_name)
def corr(xs, ys):
    n = len(xs); mx = sum(xs) / n; my = sum(ys) / n; sx = math.sqrt(sum((x - mx) ** 2 for x in xs)); sy = math.sqrt(sum((y - my) ** 2 for y in ys))
    return sum((x - mx) * (y - my) for x, y in zip(xs, ys)) / (sx * sy) if sx and sy else 0.0
def analyse(label, sel, cols):
    ps = [(x, r) for x, r in pairs if sel(x, r)]
    X = {c: [I(x[c]) for x, r in ps] for c in cols}; Y = {c: [I(r[M[c]]) for x, r in ps] for c in cols}
    ok = [i for i in range(len(ps)) if all(X[c][i] is not None and Y[c][i] is not None for c in cols)]
    X = {c: [v[i] for i in ok] for c, v in X.items()}; Y = {c: [v[i] for i in ok] for c, v in Y.items()}
    diag = {}; wrong = []; eq = {}; d1 = {}
    for c in cols:
        cs = {c2: corr(X[c2], Y[c]) for c2 in cols}; best = max(cs, key=cs.get); diag[c] = cs[c]
        eq[c] = sum(p == q for p, q in zip(X[c], Y[c])) / len(ok); d1[c] = sum(abs(p - q) <= 1 for p, q in zip(X[c], Y[c])) / len(ok)
        if best != c: wrong.append((M[c].split('_', 1)[1], M[best].split('_', 1)[1], round(cs[c], 2), round(cs[best], 2)))
    lo = sorted(diag.items(), key=lambda kv: kv[1])[:5]
    print(f'{label}: {len(ok)} oyuncu, {len(cols)} sütun; en iyi eşleşen FM2023 sütunu aynı adlı olan {len(cols) - len(wrong)}/{len(cols)}; aynı adlı korelasyon ort. {sum(diag.values()) / len(diag):.2f}; birebir aynı değer ort. %{100 * sum(eq.values()) / len(eq):.0f}; ±1 içinde %{100 * sum(d1.values()) / len(d1):.0f}')
    print('    en düşük korelasyonlar:', ', '.join(f"{M[c].split('_', 1)[1]} {v:.2f}" for c, v in lo))
    if wrong: print('    aynı adlı olmayan en iyi eşleşmeler (FM27 sütunu → FM2023\'te en çok benzeyen, r aynı adlı / r en iyi):', wrong)
outf = [c for c in M if c not in GK and M[c].startswith('attributes_') and c not in ('Vers', 'Inj Pr', 'Imp M', 'Dirt', 'Cons')]
hid = ['Vers', 'Inj Pr', 'Imp M', 'Dirt', 'Cons']; per = [c for c in M if M[c].startswith('personality_')]
est = lambda x, r: I(r['ability_current']) >= 120 and (I(x['Age']) or 0) >= 22
analyse('SAHA OYUNCULARI, görünen nitelikler (FM27 CA ≥ 120, FM23\'te yaş ≥ 22)', lambda x, r: est(x, r) and 'GK' not in x['Position'], outf)
analyse('KALECİLER, kaleci nitelikleri (FM27 CA ≥ 100)', lambda x, r: I(r['ability_current']) >= 100 and 'GK' in x['Position'], sorted(GK))
analyse('GİZLİ NİTELİKLER (FM27 CA ≥ 120, yaş ≥ 22)', est, hid)
analyse('KİŞİLİK (FM27 CA ≥ 120, yaş ≥ 22)', est, per)
analyse('GİZLİ + KİŞİLİK birlikte (yanlış etiket arayışı)', est, hid + per)
# ayak, boy
ft = {'Very Strong': 20, 'Strong': 17, 'Fairly Strong': 14, 'Reasonable': 10, 'Weak': 6, 'Very Weak': 2}
ps = [(x, r) for x, r in pairs if est(x, r)]
print('ayak (FM23 sözle → FM27 sayı): sol ort.', {k: round(sum(I(r['left_foot']) for x, r in ps if x['Left Foot'] == k) / max(1, sum(1 for x, r in ps if x['Left Foot'] == k)), 1) for k in ft}, '| sağ', {k: round(sum(I(r['right_foot']) for x, r in ps if x['Right Foot'] == k) / max(1, sum(1 for x, r in ps if x['Right Foot'] == k)), 1) for k in ft})
for nm in ['Kevin De Bruyne', 'Thibaut Courtois']:
    for x, r in pairs:
        if x['Name'] == nm:
            print(f'{nm}: FM23 → FM27  ' + ' · '.join(f"{M[c].split('_', 1)[1][:10]} {x[c]}→{r[M[c]]}" for c in ['Pas', 'Vis', 'Tec', 'Fin', 'Pac', 'Sta', 'Det', 'Han', 'Ref', 'Prof', 'Amb', 'Cons', 'Imp M'])); break
