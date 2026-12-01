# FM27 geniş kayıt → düzenli CSV'ler
# Kullanım: python 3_dosyalar.py HAM maps.json CIKTI DUZELTME
# DUZELTME = Data/FM27/duzeltme: ülke adları ulke_adlari.csv'den, lig adları lig_adlari.csv'den (yarışma numarasıyla) alınır.
# Adı tabloda olmayan yarışma ülke içi sırayla yazılır ("Colombia #3").
import csv, sys, os, json, collections
csv.field_size_limit(10**9)
ham, mp, outd, duz = sys.argv[1], json.load(open(sys.argv[2], encoding='utf-8')), sys.argv[3], sys.argv[4]
os.makedirs(outd, exist_ok=True)
def rd(t):
    with open(os.path.join(ham, t + '.csv'), encoding='utf-8', newline='') as f:
        r = csv.reader(f); h = next(r); return h, list(r)
def wr(name, header, rows):
    p = os.path.join(outd, name)
    with open(p, 'w', encoding='utf-8-sig', newline='') as f:
        w = csv.writer(f); w.writerow(header); w.writerows(rows)
    print(f'{name}: {len(rows)} satır, {len(header)} sütun, {os.path.getsize(p) / 1e6:.1f} MB')
league_of, how, leagues = (mp[k] for k in ('league_of', 'league_how', 'leagues'))
nation = {}; nsrc = {}
for r in csv.DictReader(open(os.path.join(duz, 'ulke_adlari.csv'), encoding='utf-8-sig', newline='')):
    if r['name']: nation[r['nation_id']] = r['name']; nsrc[r['nation_id']] = r['source']
def N(nid): return '' if nid == '' else nation.get(nid, f'Nation {nid}')
for L in leagues.values(): L['country'] = N(L['nation_id']); L['name'] = f"{L['country']} #{L['rank']}"; L['hand'] = ''
for r in csv.DictReader(open(os.path.join(duz, 'lig_adlari.csv'), encoding='utf-8-sig', newline='')):
    if r['CompetitionId'] in leagues and r['League']: leagues[r['CompetitionId']]['name'] = r['League']; leagues[r['CompetitionId']]['hand'] = r['Type']
SQ = {'0': 'First team', '1': 'Team 2', '2': 'Team 3', '3': 'Team 4', '4': 'Team 5', '5': 'Team 6', '': ''}
ch, crows = rd('clubs'); ci = {k: i for i, k in enumerate(ch)}; clubs = {r[ci['uid']]: r for r in crows}
def club_country(cu): return N(clubs[cu][ci['nation_id']]) if cu in clubs else ''
def league_name(cu): return leagues[league_of[cu]]['name'] if cu in league_of else ''
def league_src(cu): return how.get(cu, '')
def league_key(cu):   # sıralama: ülke içinde lig sırası, ligi bilinmeyen sona
    return (0, leagues[league_of[cu]]['rank'], leagues[league_of[cu]]['name']) if cu in league_of else (2, 0, '')
def I(v, d=0):
    try: return int(float(v))
    except Exception: return d

# ---------- OYUNCULAR
ph, prow = rd('players'); pi = {k: i for i, k in enumerate(ph)}
def pkey(r):
    cu = r[pi['club_uid']]
    if cu: return (0, club_country(cu), league_key(cu), r[pi['club_name']], cu, I(r[pi['team_slot']], 9), -I(r[pi['ability_current']]))
    return (1, N(r[pi['nation_id']]), (9, 0, ''), '', '', 9, -I(r[pi['ability_current']]))
prow.sort(key=pkey)
add = ['club_country', 'league', 'league_id', 'league_source', 'squad', 'nation', 'second_nations', 'gender']
out = []
for r in prow:
    cu = r[pi['club_uid']]
    g = clubs[cu][ci['gender']] if cu in clubs else ''
    sn = ';'.join(N(x) for x in r[pi['second_nation_ids']].split(';') if x != '') if r[pi['second_nation_ids']] else ''
    out.append([club_country(cu) if cu else '', league_name(cu) if cu else '', league_of.get(cu, '') if cu else '', league_src(cu) if cu else '', SQ.get(r[pi['team_slot']], r[pi['team_slot']]), N(r[pi['nation_id']]), sn, g] + r)
wr('FM27_Oyuncular.csv', add + ph, out)
# kısa kadro listesi (kulübü olanlar)
short = [('Country', 'club_country'), ('League', 'league'), ('Club', 'club_name'), ('Squad', 'squad'), ('Name', 'name'), ('Age', 'age'), ('Born', 'birth_date'), ('Nation', 'nation'), ('Positions', 'natural_positions'), ('Other positions', 'accomplished_positions'), ('Height', 'height_cm'), ('Left foot', 'left_foot'), ('Right foot', 'right_foot'), ('CA', 'ability_current'), ('PA', 'ability_potential'), ('Value', 'transfer_value'), ('Wage', 'contract_wage'), ('Contract end', 'contract_end'), ('Squad status', 'contract_squad_status'), ('On loan', 'on_loan'), ('Loan from', 'loan_parent_club_name'), ('FM UID', 'unique_id')]
oh = add + ph; oi = {k: i for i, k in enumerate(oh)}
wr('FM27_Kadrolar.csv', [a for a, _ in short], [[r[oi[b]] for _, b in short] for r in out if r[oi['club_uid']]])
genders = collections.Counter(r[oi['gender']] for r in out); print('   cinsiyet (kulübe göre):', dict(genders))
# kulüp özetleri için sayımlar
agg = collections.defaultdict(lambda: {'n': collections.Counter(), 'ca': [], 'val': 0, 'wage': 0})
for r in out:
    cu = r[oi['club_uid']]
    if not cu: continue
    a = agg[cu]; a['n'][r[oi['team_slot']]] += 1
    if r[oi['team_slot']] == '0': a['ca'].append(I(r[oi['ability_current']])); a['val'] += I(r[oi['transfer_value']]); a['wage'] += I(r[oi['contract_wage']])
del out, prow

# ---------- PERSONEL
sh, srow = rd('staff'); si = {k: i for i, k in enumerate(sh)}
humans = [r[si['name']] + ' (' + r[si['club_name']] + ')' for r in srow if r[si['is_human_manager']] == 'true']; srow = [r for r in srow if r[si['is_human_manager']] != 'true']; print('   insan menajer satırı çıkarıldı:', humans)
JOB = ['manager', 'assistant_manager', 'coach', 'goalkeeping_coach', 'fitness_coach', 'set_piece_coach', 'head_of_youth_development', 'director_of_football', 'technical_director', 'chief_scout', 'scout', 'recruitment_analyst', 'head_performance_analyst', 'performance_analyst', 'chief_data_analyst', 'head_physio', 'physio', 'chief_doctor', 'doctor', 'head_of_sports_science', 'sports_scientist', 'loan_manager', 'chairperson', 'president', 'owner', 'managing_director', 'director']
jo = {j: i for i, j in enumerate(JOB)}
def skey(r):
    cu = r[si['club_uid']]
    return (club_country(cu), league_key(cu), r[si['club_name']], cu, I(r[si['team_slot']], 9), jo.get(r[si['job']], 99), -I(r[si['ability_current']]))
srow.sort(key=skey)
sadd = ['club_country', 'league', 'squad', 'nation']
sout = [[club_country(r[si['club_uid']]), league_name(r[si['club_uid']]), SQ.get(r[si['team_slot']], r[si['team_slot']]), N(r[si['nation_id']])] + r for r in srow]
wr('FM27_Personel.csv', sadd + sh, sout)
mgr = {}; scount = collections.Counter()
for r in srow:
    scount[r[si['club_uid']]] += 1
    if r[si['job']] == 'manager' and r[si['team_slot']] == '0' and r[si['club_uid']] not in mgr: mgr[r[si['club_uid']]] = r[si['name']]
print('   görevler:', dict(collections.Counter(r[si['job']] for r in srow).most_common(8)))

# ---------- STADYUMLAR, FİNANS, TESİS
th, trow = rd('stadiums'); ti = {k: i for i, k in enumerate(th)}
stad = {}
for r in trow:
    for cu in filter(None, [r[ti['owner_club_uid']]] + r[ti['home_club_uids']].split(';')):
        if cu not in stad or I(r[ti['capacity']]) > I(stad[cu][ti['capacity']]): stad[cu] = r
wr('FM27_Stadyumlar.csv', ['owner_country'] + th, sorted([[club_country(r[ti['owner_club_uid']])] + r for r in trow], key=lambda r: (r[0], r[1 + ti['owner_club_name']], -I(r[1 + ti['capacity']]))))
fh, frow = rd('finances'); fi = {k: i for i, k in enumerate(fh)}; fin = {}
for r in frow:
    if r[fi['club_uid']] not in fin or r[fi['month']] > fin[r[fi['club_uid']]][fi['month']]: fin[r[fi['club_uid']]] = r
ah, arow = rd('facilities'); ai = {k: i for i, k in enumerate(ah)}; fac = {r[ai['club_uid']]: r[ai['corporate_facilities']] for r in arow}

# ---------- KULÜPLER (oyuncusu, personeli ya da ligi olanlar)
kh = ['country', 'league', 'league_id', 'league_source', 'club', 'short_name', 'club_uid', 'unique_id', 'gender', 'reputation', 'last_league_position', 'parent_club',
      'players', 'first_team', 'team_2', 'team_3', 'other_teams', 'first_team_avg_ca', 'first_team_best11_ca', 'first_team_value', 'first_team_wages', 'staff', 'manager',
      'stadium_capacity', 'pitch_length_dm', 'pitch_width_dm', 'balance', 'transfer_budget', 'wage_budget_weekly', 'corporate_facilities']
kout = []
for cu, c in clubs.items():
    a = agg.get(cu)
    if not a and cu not in scount and cu not in league_of: continue
    n = a['n'] if a else collections.Counter(); ca = sorted(a['ca'], reverse=True) if a else []
    s = stad.get(cu); f = fin.get(cu)
    kout.append([N(c[ci['nation_id']]), league_name(cu), league_of.get(cu, ''), league_src(cu), c[ci['name']], c[ci['short_name']], cu, c[ci['unique_id']], c[ci['gender']], c[ci['reputation']], c[ci['last_league_position']], c[ci['parent_club_name']],
                 sum(n.values()), n.get('0', 0), n.get('1', 0), n.get('2', 0), sum(v for k, v in n.items() if k not in ('0', '1', '2')), round(sum(ca) / len(ca), 1) if ca else '', round(sum(ca[:11]) / len(ca[:11]), 1) if ca else '', a['val'] if a else '', a['wage'] if a else '', scount.get(cu, 0), mgr.get(cu, ''),
                 s[ti['capacity']] if s else '', s[ti['pitch_length_dm']] if s else '', s[ti['pitch_width_dm']] if s else '', f[fi['balance']] if f else '', f[fi['transfer_budget_allocated']] if f else '', f[fi['wage_budget_weekly']] if f else '', fac.get(cu, '')])
kout.sort(key=lambda r: (r[0], league_key(r[6]), -I(r[9])))
wr('FM27_Kulupler.csv', kh, kout)

# ---------- LİGLER, ÜLKELER
lout = []
for c, L in leagues.items():
    members = sorted([cu for cu, x in league_of.items() if x == c], key=lambda cu: -I(clubs[cu][ci['reputation']]))
    lout.append([L['country'], L['rank'], L['name'], c, f"lig_adlari.csv ({L['hand']})" if L['hand'] else 'ad yok (ülke içi sıra: kulüp reputation ortalaması)', L['clubs'], round(L['rep']), sum(sum(agg[cu]['n'].values()) for cu in members if cu in agg), '; '.join(clubs[cu][ci['short_name']] or clubs[cu][ci['name']] for cu in members)])
lout.sort(key=lambda r: (r[0], r[1]))
wr('FM27_Yarismalar.csv', ['country', 'rank_in_country', 'league', 'competition_id', 'name_source', 'clubs', 'avg_reputation', 'players', 'club_list'], lout)
nh, nrow = rd('nations'); pn = collections.Counter(); cn = collections.Counter(c[ci['nation_id']] for c in clubs.values())
with open(os.path.join(ham, 'players.csv'), encoding='utf-8', newline='') as f:
    r = csv.reader(f); h = next(r); k = h.index('nation_id')
    for row in r: pn[row[k]] += 1
wr('FM27_Ulkeler.csv', ['nation_id', 'database_id', 'name', 'name_source', 'players_by_nationality', 'clubs'], [[r[0], r[1], nation.get(r[0], ''), nsrc.get(r[0], ''), pn.get(r[0], 0), cn.get(r[0], 0)] for r in nrow])
