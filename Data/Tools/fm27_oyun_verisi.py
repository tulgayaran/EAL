#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
FM27 dökümü → oyunun veri dosyaları (tasarım §3.10).

Girdi  (Data/FM27):  FM27_Oyuncular.csv, FM27_Kulupler.csv, FM27_Personel.csv, ham/clubs.csv,
                     duzeltme/ulke_adlari.csv, duzeltme/kulup_adlari.csv, duzeltme/lig_adlari.csv
Çıktı  (Data/Oyun):  Oyuncular.csv  kulüplü oyuncular: A takımlar ve alt takımlar (U18 takımları dışında)
                     Serbest.csv    kulüpsüz oyuncular (40 yaşından küçük)
                     U18.csv        U18 takımlarının oyuncuları (oyun yüklemez; genç girişi için saklanır)
                     Kulupler.csv   oyuncusu olan kulüpler
                     Ulkeler.csv    ülke numarası → ad
                     Personel.csv   teknik ekipler ve scoutlar, oyunun beş rolünde (tasarım §7.0)
                     RAPOR.md       sayımlar ve denetimler

Kullanım:  python fm27_oyun_verisi.py [Data/FM27] [Data/Oyun] [--kur 1.214] [--tarih 2026-07-01]

Kurallar
  Para        FM kaydı sterlin ve haftalık maaş tutar. Değer € = £ × kur; maaş €/yıl = £/hafta × 52 × kur.
              Kur 1,214: FM'in kendi kuru (euro bölgesi maaşlarının haftalık tutarı bu kurda 250 €'nun katına oturuyor).
  Nitelik     47 görünür nitelik dosyadaki ham değerle (1–100) yazılır; FM'in ekran değeri = en az 1, (ham + 2) // 5.
              5 gizli nitelik ve 8 kişilik niteliği ekran değeriyle (1–20) yazılır.
  Kademe      A = kulübün A takımı (takım yuvası 0). Alt takımlar yaş profiline göre ayrılır: oyuncularının medyan yaşı
              17 ve altında olan takım U18 takımıdır (U18.csv); ötekiler B'dir (U21, B takım, U19 — Oyuncular.csv).
  Kulüpsüz    40 yaşından küçük kulüpsüz oyuncular Serbest.csv'ye girer (Club boş).
  Yaş         --tarih gününde doldurulmuş yaş (doğum tarihinden).
  Kulüp adı   duzeltme/kulup_adlari.csv'de satırı olan kulüp oradaki adı alır (lisanssız ve uzun FM adlarının yerine: "R. Madrid" → "Real Madrid");
              ötekiler FM'in adını taşır. Tablo elle düzenlenir.
  Lig         LeagueId dökümün kulübe verdiği yarışma numarasıdır (FM27 kaydının fikstürü ve lig tabloları, 2026/27). League ve LeagueKey o numaranın
              duzeltme/lig_adlari.csv'deki adıdır (tür lig ya da eyalet); numara lig değilse (kupa, genç ligi) ya da yoksa boştur.
              Lig üyeliğinin kaynağı lig kataloğudur (fm27_ligler.py: Ligler.csv, LigUyelik.csv).
  Mevki       Position: en yüksek puanlı mevki (eşitlikte FM'in natural sırası). Positions: puanı 2 ve üstü olan mevkiler, "DM:20;MC:20;DC:12".
  Personel    FM'in işleri oyunun beş rolüne bağlanır: Coach ← coach, manager, assistant_manager, head_of_youth_development, set_piece_coach · GkCoach ← goalkeeping_coach ·
              FitnessCoach ← fitness_coach · Physio ← physio, head_physio · Scout ← scout, chief_scout. Öteki işler (doktorlar, spor bilimciler, analistler, yönetim, loan manager,
              işi boş ya da bilinmeyenler) Personel.csv'ye girmez. 16 nitelik oyunun adlarıyla ve FM'in ekran değeriyle (1–20) yazılır: ham 1–100 olanlar en az 1, (ham + 2) // 5;
              Adaptability, Authority (→ Discipline) ve Working with Youngsters veride 1–20'dir. Possession FM27'nin koçluk alanıdır; People Management → ManManagement.
              Maaş €/yıl (kayıtta yoksa boş); kulüp adı oyuncularla aynı tablodan. Kişinin numarası unique_id'dir.
"""
import csv, sys, os, json, collections, statistics, datetime

csv.field_size_limit(10 ** 9)
args = [a for a in sys.argv[1:] if not a.startswith('--')]
def opt(name, default):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else default
SRC = args[0] if len(args) > 0 else os.path.join('Data', 'FM27')
OUT = args[1] if len(args) > 1 else os.path.join('Data', 'Oyun')
KUR = float(opt('--kur', '1.214'))
REF = datetime.date.fromisoformat(opt('--tarih', '2026-07-01'))
U18_MEDIAN = 17          # takımın medyan yaşı bu ve altındaysa U18 takımı
FREE_MAX_AGE = 39        # kulüpsüz oyuncuda en büyük yaş
os.makedirs(OUT, exist_ok=True)

def read(path):
    with open(path, encoding='utf-8-sig', newline='') as f:
        r = csv.reader(f); h = next(r); return h, list(r)
def write(name, header, rows):
    p = os.path.join(OUT, name)
    with open(p, 'w', encoding='utf-8-sig', newline='') as f:
        w = csv.writer(f); w.writerow(header); w.writerows(rows)
    return os.path.getsize(p)
def I(v, d=0):
    try: return int(float(v))
    except Exception: return d

# FM sütunu → oyun dosyasındaki ad (FM'in ekran adları)
TECH = [('corners', 'Corners'), ('crossing', 'Crossing'), ('dribbling', 'Dribbling'), ('finishing', 'Finishing'), ('first_touch', 'First Touch'), ('free_kick_taking', 'Free Kick Taking'),
        ('heading', 'Heading'), ('long_shots', 'Long Shots'), ('long_throws', 'Long Throws'), ('marking', 'Marking'), ('passing', 'Passing'), ('penalty_taking', 'Penalty Taking'),
        ('tackling', 'Tackling'), ('technique', 'Technique')]
MENT = [('aggression', 'Aggression'), ('anticipation', 'Anticipation'), ('bravery', 'Bravery'), ('composure', 'Composure'), ('concentration', 'Concentration'), ('decisions', 'Decisions'),
        ('determination', 'Determination'), ('flair', 'Flair'), ('leadership', 'Leadership'), ('off_the_ball', 'Off the Ball'), ('positioning', 'Positioning'), ('teamwork', 'Teamwork'),
        ('vision', 'Vision'), ('work_rate', 'Work Rate')]
PHYS = [('acceleration', 'Acceleration'), ('agility', 'Agility'), ('balance', 'Balance'), ('jumping_reach', 'Jumping Reach'), ('natural_fitness', 'Natural Fitness'), ('pace', 'Pace'),
        ('stamina', 'Stamina'), ('strength', 'Strength')]
GK = [('aerial_reach', 'Aerial Reach'), ('command_of_area', 'Command of Area'), ('communication', 'Communication'), ('eccentricity', 'Eccentricity'), ('handling', 'Handling'), ('kicking', 'Kicking'),
      ('one_on_ones', 'One on Ones'), ('punching', 'Punching'), ('reflexes', 'Reflexes'), ('rushing_out', 'Rushing Out'), ('throwing', 'Throwing')]
VISIBLE = TECH + MENT + PHYS + GK                                   # 47
HIDDEN = [('consistency', 'Consistency'), ('dirtiness', 'Dirtiness'), ('important_matches', 'Important Matches'), ('injury_proneness', 'Injury Proneness'), ('versatility', 'Versatility')]
PERS = [('adaptability', 'Adaptability'), ('ambition', 'Ambition'), ('controversy', 'Controversy'), ('loyalty', 'Loyalty'), ('pressure', 'Pressure'), ('professionalism', 'Professionalism'),
        ('sportsmanship', 'Sportsmanship'), ('temperament', 'Temperament')]
POS = ['gk', 'sw', 'dl', 'dc', 'dr', 'wbl', 'wbr', 'dm', 'ml', 'mc', 'mr', 'aml', 'amc', 'amr', 'stc']
RELEASE = ('minimum_fee_release', 'minimum_fee_release_domestic', 'minimum_fee_release_foreign', 'minimum_fee_release_domestic_higher_division', 'relegation_release', 'non_promotion_release')

# ---- düzeltme tabloları
nh, nrows = read(os.path.join(SRC, 'duzeltme', 'ulke_adlari.csv'))
NATION = {r[0]: r[1] for r in nrows if r[1]}; NSRC = {r[0]: r[2] for r in nrows}
def N(nid): return '' if nid == '' else NATION.get(nid, f'Nation {nid}')
kh, krows = read(os.path.join(SRC, 'duzeltme', 'kulup_adlari.csv')); ki = {k: i for i, k in enumerate(kh)}
CNAME = {r[ki['club_uid']]: r for r in krows}       # yalnız adı FM adından farklı yazılan kulüpler
lh_, lrows_ = read(os.path.join(SRC, 'duzeltme', 'lig_adlari.csv')); li = {k: i for i, k in enumerate(lh_)}
LEAGUE = {r[li['CompetitionId']]: r for r in lrows_ if r[li['CompetitionId']] and r[li['Type']] in ('lig', 'eyalet')}   # yarışma numarası → lig
ch, crows = read(os.path.join(SRC, 'ham', 'clubs.csv')); ci = {k: i for i, k in enumerate(ch)}
CLUB = {r[ci['uid']]: r for r in crows}
fh, frows = read(os.path.join(SRC, 'FM27_Kulupler.csv')); fi = {k: i for i, k in enumerate(fh)}
FMK = {r[fi['club_uid']]: r for r in frows}
def club_name(cu):
    r = CNAME.get(cu); return r[ki['name']] if r else (CLUB[cu][ci['name']] if cu in CLUB else '')
def club_country(cu): return N(CLUB[cu][ci['nation_id']]) if cu in CLUB else ''
def eur(v): return '' if v in ('', None) else str(int(round(I(v) * KUR)))
def eur_year(v): return '' if v in ('', None) else str(int(round(I(v) * 52 * KUR)))
def age_at(bd):
    try: d = datetime.date.fromisoformat(bd)
    except Exception: return ''
    return str(REF.year - d.year - ((REF.month, REF.day) < (d.month, d.day)))

# ---- oyuncular
ph, prows = read(os.path.join(SRC, 'FM27_Oyuncular.csv')); pi = {k: i for i, k in enumerate(ph)}
ages = collections.defaultdict(list)
for r in prows:
    if r[pi['club_uid']]: ages[(r[pi['club_uid']], r[pi['team_slot']])].append(I(r[pi['age']]))
TEAM = {}   # (kulüp, yuva) → A / B / U18
for (cu, slot), v in ages.items():
    TEAM[(cu, slot)] = 'A' if slot == '0' else ('U18' if statistics.median(v) <= U18_MEDIAN else 'B')

HEAD = (['UID', 'Name', 'FullName', 'BirthDate', 'Age', 'Nation', 'Nation2', 'Height', 'LeftFoot', 'RightFoot', 'Position', 'Positions',
         'ClubUID', 'Club', 'Squad', 'TeamSlot', 'OnLoan', 'LoanFromUID', 'LoanFrom', 'LoanEnd',
         'CA', 'PA', 'Value', 'Wage', 'ContractEnd', 'SquadStatus', 'ReleaseClause', 'Reputation', 'RepHome', 'RepWorld']
        + [n for _, n in VISIBLE] + [n for _, n in HIDDEN] + [n for _, n in PERS] + ['Traits'])
def convert(r):
    g = lambda k: r[pi[k]]
    cu = g('club_uid')
    rat = {p: I(g('positions_' + p)) for p in POS}
    nat = [x.lower() for x in g('natural_positions').split(';') if x]
    best = max(rat.values()); order = nat + [p for p in POS if p not in nat]
    main = next(p for p in order if rat[p] == best)
    positions = ';'.join(f'{p.upper()}:{rat[p]}' for p in sorted(POS, key=lambda p: (-rat[p], order.index(p))) if rat[p] >= 2)
    rel = ''
    if g('contract_clauses'):
        try:
            vals = [c['value'] for c in json.loads(g('contract_clauses')) if c.get('kind') == 'minimum_fee_release' and c.get('value')]
            if vals: rel = eur(min(vals))
        except Exception: pass
    traits = ';'.join(t for t in g('traits').split(';') if t and t != 'unknown')
    loan = g('on_loan') == 'true'; lp = g('loan_parent_club_uid')
    return ([g('unique_id'), g('name'), g('full_name'), g('birth_date'), age_at(g('birth_date')), N(g('nation_id')), ';'.join(N(x) for x in g('second_nation_ids').split(';') if x != ''),
             g('height_cm'), g('left_foot'), g('right_foot'), main.upper(), positions,
             cu, club_name(cu) if cu else '', TEAM.get((cu, g('team_slot')), '') if cu else '', g('team_slot'), 'true' if loan else '', lp if loan else '', club_name(lp) if loan and lp else '', g('loan_end') if loan else '',
             g('ability_current'), g('ability_potential'), eur(g('transfer_value')), eur_year(g('contract_wage')), g('contract_end'), g('contract_squad_status'), rel,
             g('reputation_current'), g('reputation_home'), g('reputation_world')]
            + [g('raw_attributes_' + k) for k, _ in VISIBLE] + [g('attributes_' + k) for k, _ in HIDDEN] + [g('personality_' + k) for k, _ in PERS] + [traits])

main_rows, u18_rows, free_rows, dropped = [], [], [], collections.Counter()
for r in prows:
    cu = r[pi['club_uid']]
    if cu:
        kind = TEAM[(cu, r[pi['team_slot']])]
        (u18_rows if kind == 'U18' else main_rows).append(convert(r))
    else:
        a = age_at(r[pi['birth_date']])
        if a != '' and int(a) > FREE_MAX_AGE: dropped['kulüpsüz, 40 yaş ve üstü'] += 1; continue
        free_rows.append(convert(r))
hi = {k: i for i, k in enumerate(HEAD)}
sq = {'A': 0, 'B': 1, 'U18': 2, '': 3}
def key(x): return (0 if x[hi['ClubUID']] else 1, club_country(x[hi['ClubUID']]) if x[hi['ClubUID']] else x[hi['Nation']], x[hi['Club']], x[hi['ClubUID']], sq[x[hi['Squad']]], I(x[hi['TeamSlot']], 9), -I(x[hi['CA']]))
main_rows.sort(key=key); u18_rows.sort(key=key); free_rows.sort(key=lambda x: (-I(x[hi['CA']]), x[hi['Name']]))
s1 = write('Oyuncular.csv', HEAD, main_rows); s2 = write('U18.csv', HEAD, u18_rows); s5 = write('Serbest.csv', HEAD, free_rows)

# ---- kulüpler
cnt = collections.defaultdict(collections.Counter); ca_a = collections.defaultdict(list)
for x in main_rows + u18_rows:
    cu = x[hi['ClubUID']]
    if not cu: continue
    cnt[cu][x[hi['Squad']]] += 1
    if x[hi['Squad']] == 'A': ca_a[cu].append(I(x[hi['CA']]))
# lig: dökümün yarışma numarası → duzeltme/lig_adlari.csv'deki ad ve anahtar (lig ve eyalet şampiyonası; öteki numaralar ve numarasızlar boş)
KH = ['ClubUID', 'Name', 'ShortName', 'FMName', 'Country', 'LeagueId', 'League', 'LeagueKey', 'Reputation', 'LastLeaguePosition',
      'Players_A', 'Players_B', 'Players_U18', 'A_AvgCA', 'A_Best11CA', 'StadiumCapacity', 'PitchLength', 'PitchWidth', 'Balance', 'TransferBudget', 'WageBudget']
kout = []
for cu in cnt:
    c = CLUB[cu]; f = FMK.get(cu); country = N(c[ci['nation_id']])
    lid = f[fi['league_id']] if f else ''
    lg = LEAGUE.get(lid)
    league, key_ = (lg[li['League']], f"{lg[li['Country']]} - {lg[li['League']]}") if lg else ('', '')
    ca = sorted(ca_a.get(cu, []), reverse=True)
    m = lambda v: '' if not v else str(round(I(v) / 10, 1))       # dm → m
    kout.append([cu, club_name(cu), c[ci['short_name']], c[ci['name']], country, lid, league, key_, c[ci['reputation']], c[ci['last_league_position']],
                 cnt[cu]['A'], cnt[cu]['B'], cnt[cu]['U18'], round(sum(ca) / len(ca), 1) if ca else '', round(sum(ca[:11]) / len(ca[:11]), 1) if ca else '',
                 f[fi['stadium_capacity']] if f else '', m(f[fi['pitch_length_dm']]) if f else '', m(f[fi['pitch_width_dm']]) if f else '',
                 eur(f[fi['balance']]) if f and f[fi['balance']] else '', eur(f[fi['transfer_budget']]) if f and f[fi['transfer_budget']] else '', eur_year(f[fi['wage_budget_weekly']]) if f and f[fi['wage_budget_weekly']] else ''])
def tier_of(lid): return I(LEAGUE[lid][li['Tier']], 9) if lid in LEAGUE else 99
kout.sort(key=lambda r: (r[4], 0 if r[6] else 1, tier_of(r[5]), r[6], -I(r[8]), I(r[0])))
s3 = write('Kulupler.csv', KH, kout)
ALL = main_rows + free_rows + u18_rows
pn = collections.Counter(x[hi['Nation']] for x in ALL); cn = collections.Counter(r[4] for r in kout)
s4 = write('Ulkeler.csv', ['NationId', 'Name', 'Source', 'Players', 'Clubs'], [[r[0], r[1], r[2], pn.get(r[1], 0) if r[1] else 0, cn.get(r[1], 0) if r[1] else 0] for r in nrows])

# ---- personel (teknik ekipler ve scoutlar; tasarım §7.0)
STAFF_ROLE = {'coach': 'Coach', 'manager': 'Coach', 'assistant_manager': 'Coach', 'head_of_youth_development': 'Coach', 'set_piece_coach': 'Coach',
              'goalkeeping_coach': 'GkCoach', 'fitness_coach': 'FitnessCoach', 'physio': 'Physio', 'head_physio': 'Physio', 'scout': 'Scout', 'chief_scout': 'Scout'}
STAFF_ATTR = [('attacking', 'Attacking'), ('defending', 'Defending'), ('fitness', 'Fitness'), ('goalkeeping', 'Goalkeeping'), ('possession', 'Possession'), ('tactical', 'Tactical'),
              ('technical', 'Technical'), ('working_with_youngsters', 'Youngsters'), ('people_management', 'ManManagement'), ('motivating', 'Motivating'), ('authority', 'Discipline'),
              ('determination', 'Determination'), ('judging_player_ability', 'JudgingAbility'), ('judging_player_potential', 'JudgingPotential'), ('adaptability', 'Adaptability'),
              ('physiotherapy', 'Physiotherapy')]            # oyunun nitelik sırası (Model.StaffAttr)
STAFF_20 = {'adaptability', 'authority', 'working_with_youngsters'}   # veride 1–20; ötekiler ham 1–100
SHEAD = ['UID', 'Name', 'BirthDate', 'Age', 'Nation', 'ClubUID', 'Club', 'Job', 'Role', 'Wage', 'ContractEnd', 'CA'] + [n for _, n in STAFF_ATTR]
sth, strows = read(os.path.join(SRC, 'FM27_Personel.csv')); si = {k: i for i, k in enumerate(sth)}
staff_out = []; staff_skip = collections.Counter()
for r in strows:
    g = lambda k: r[si[k]]
    job = g('job')
    if g('is_human_manager').strip().lower() == 'true': staff_skip['insan menajer'] += 1; continue
    if job not in STAFF_ROLE: staff_skip[job or '(boş)'] += 1; continue
    cu = g('club_uid')
    def a20(k):
        v = I(g('attributes_' + k))
        return max(1, min(20, v if k in STAFF_20 else (v + 2) // 5))
    staff_out.append([g('unique_id'), g('name'), g('birth_date'), age_at(g('birth_date')), N(g('nation_id')), cu, club_name(cu) or g('club_name'), job, STAFF_ROLE[job],
                      eur_year(g('wage')) if I(g('wage')) > 0 else '', g('contract_end'), g('ability_current')] + [a20(k) for k, _ in STAFF_ATTR])
staff_out.sort(key=lambda x: I(x[0]))
s6 = write('Personel.csv', SHEAD, staff_out)

# ---- rapor
def pct(a, b): return f'%{100 * a / b:.1f}' if b else '—'
A = [x for x in main_rows if x[hi['Squad']] == 'A']; B = [x for x in main_rows if x[hi['Squad']] == 'B']; F = free_rows
def med(v): return statistics.median(v) if v else 0
L = []
L.append('# Oyun verisi — dönüştürme raporu\n')
L.append(f'Kaynak: `{os.path.basename(os.path.normpath(SRC))}` · kur 1 £ = {KUR} € · yaş tarihi {REF.isoformat()} · U18 takımı ölçüsü: medyan yaş ≤ {U18_MEDIAN}\n')
L.append('| Dosya | Satır | Sütun | Boyut |\n|---|---|---|---|')
for n, rows, hd, s in [('Oyuncular.csv', main_rows, HEAD, s1), ('Serbest.csv', free_rows, HEAD, s5), ('U18.csv', u18_rows, HEAD, s2), ('Kulupler.csv', kout, KH, s3), ('Ulkeler.csv', nrows, range(5), s4), ('Personel.csv', staff_out, SHEAD, s6)]:
    L.append(f'| `{n}` | {len(rows)} | {len(hd)} | {s / 1e6:.1f} MB |')
L.append(f'\nKaynak dökümde {len(prows)} oyuncu. Dışarıda kalan: ' + (', '.join(f'{k} {v}' for k, v in dropped.items()) or 'yok') + '.\n')
L.append('| Kademe | Oyuncu | Yaş (medyan) | CA (ortalama) | PA (ortalama) |\n|---|---|---|---|---|')
for n, rows in [('A takım', A), ('B (alt takım)', B), ('Kulüpsüz', F), ('U18 listesi', u18_rows)]:
    if rows: L.append(f"| {n} | {len(rows)} | {med([I(x[hi['Age']]) for x in rows]):.0f} | {sum(I(x[hi['CA']]) for x in rows) / len(rows):.0f} | {sum(I(x[hi['PA']]) for x in rows) / len(rows):.0f} |")
tk = collections.Counter(TEAM.values()); L.append(f"\nTakımlar: A {tk['A']}, B {tk['B']}, U18 {tk['U18']}. Kulüp: {len(kout)}; yarışma numarası olan {sum(1 for r in kout if r[5])}, numarası katalogda lig ya da eyalet şampiyonası olan {sum(1 for r in kout if r[6])}; adı düzeltme tablosundan gelen {sum(1 for r in kout if r[0] in CNAME)}.\n")
unn = sum(1 for x in ALL if x[hi['Nation']].startswith('Nation ')); L.append(f'Ülke adı: 251 numaranın {len(NATION)}\'i adlı; adsız ülkeden oyuncu {unn}. Güven: ' + ', '.join(f'{k} {v}' for k, v in sorted(collections.Counter(NSRC[n][:1] for n in NATION).items())) + ' (A güçlü oy, B sıra + zayıf oy ya da kulüp adı, C yalnız sıra, D belirsiz).\n')
val = [I(x[hi['Value']]) for x in ALL if x[hi['Value']]]; wg = [I(x[hi['Wage']]) for x in ALL if x[hi['Wage']]]
L.append(f'Para: değeri olan {len(val)} oyuncu, toplam {sum(val) / 1e9:.1f} milyar €, en yüksek {max(val) / 1e6:.1f} M€; maaşı olan {len(wg)} oyuncu, toplam {sum(wg) / 1e9:.2f} milyar €/yıl, en yüksek {max(wg) / 1e6:.1f} M€/yıl. Serbest kalma bedeli olan {sum(1 for x in ALL if x[hi["ReleaseClause"]])}.\n')
bad = sum(1 for x in ALL for k, n in VISIBLE if not (1 <= I(x[hi[n]]) <= 100)) + sum(1 for x in ALL for k, n in HIDDEN + PERS if not (1 <= I(x[hi[n]]) <= 20))
L.append(f'Denetim: ölçek dışı nitelik {bad}; PA < CA olan {sum(1 for x in ALL if I(x[hi["PA"]]) < I(x[hi["CA"]]))}; yaşı boş {sum(1 for x in ALL if x[hi["Age"]] == "")}; mevkisi boş {sum(1 for x in ALL if not x[hi["Position"]])}; yinelenen UID {len(ALL) - len({x[0] for x in ALL})}; kaynak satır = çıkan + dışarıda kalan: {len(prows) == len(ALL) + sum(dropped.values())}.\n')
mp = collections.Counter(x[hi['Position']] for x in A); L.append('A takımlarda ana mevki: ' + ', '.join(f'{k} {v}' for k, v in mp.most_common()) + '.\n')
src_ = collections.Counter(x[8] for x in staff_out); kset = {r[0] for r in kout}
L.append(f'Personel: kaynak dökümde {len(strows)} kişi; oyunun beş rolüne giren {len(staff_out)} (' + ', '.join(f'{k} {src_[k]}' for k in ('Coach', 'GkCoach', 'FitnessCoach', 'Physio', 'Scout')) + f'); '
         f'girmeyen {sum(staff_skip.values())} (' + ', '.join(f'{k} {v}' for k, v in staff_skip.most_common()) + f'). Kulübü Kulupler.csv\'de olan {sum(1 for x in staff_out if x[5] in kset)}; '
         f'maaşı boş {sum(1 for x in staff_out if x[9] == "")}; ülke adı boş {sum(1 for x in staff_out if not x[4])}; yinelenen UID {len(staff_out) - len({x[0] for x in staff_out})}.\n')
open(os.path.join(OUT, 'RAPOR.md'), 'w', encoding='utf-8').write('\n'.join(L) + '\n')
print('\n'.join(L))
