# FM27 geniş kayıt: kulüp → yarışma (fikstür + lig tablosu) ve yarışmaların ülke içi sırası. Çıktı: maps.json
# Kullanım: python 2_ligler.py HAM maps.json
# Ligin adı, türü ve kademesi lig kataloğundadır (fm27_ligler.py); ülke ve lig adlarını 3_dosyalar.py düzeltme tablolarından yazar.
import csv, sys, os, json, collections
csv.field_size_limit(10**9)
ham, out = sys.argv[1], sys.argv[2]
def rows(t):
    with open(os.path.join(ham, t + '.csv'), encoding='utf-8', newline='') as f: yield from csv.DictReader(f)
clubs = {r['uid']: r for r in rows('clubs')}
pc = collections.Counter(r['club_uid'] for r in rows('players') if r['club_uid'])
# ---- kulüp → yarışma
fx = collections.defaultdict(collections.Counter)
for r in rows('fixtures'):
    if r['season_start_year'] not in ('2026', ''): continue
    for side in ('home', 'away'):
        cu = r[side + '_club_uid']
        if cu and r[side + '_team_slot'] == '0': fx[cu][r['competition_id']] += 1
league_of = {}; how = {}
for cu, v in fx.items():
    comp, k = v.most_common(1)[0]
    if k >= 14: league_of[cu] = comp; how[cu] = 'fikstür'
tabs = collections.defaultdict(list)   # kulüp -> [(tablo büyüklüğü, yarışma)]
for t in rows('league-tables'):
    rws = [x for x in json.loads(t['rows']) if x.get('club_uid') is not None and x.get('team_slot') in (0, None)]
    if len(rws) < 8: continue
    nat = collections.Counter(clubs[str(x['club_uid'])]['nation_id'] for x in rws if str(x['club_uid']) in clubs)
    if not nat or nat.most_common(1)[0][1] / len(rws) < 0.75: continue
    for x in rws: tabs[str(x['club_uid'])].append((len(rws), t['competition_id']))
for cu, v in tabs.items():
    if cu in league_of: continue
    league_of[cu] = max(v)[1]; how[cu] = 'lig tablosu'
comp_clubs = collections.defaultdict(list)
for cu, c in league_of.items(): comp_clubs[c].append(cu)
# tek-iki kulüplü yarışmaları at (kupa artıkları)
for c in [c for c, v in comp_clubs.items() if len(v) < 6]:
    for cu in comp_clubs[c]: league_of.pop(cu, None); how.pop(cu, None)
    del comp_clubs[c]
print('yarışmaya bağlanan kulüp', len(league_of), '(fikstür', sum(1 for v in how.values() if v == 'fikstür'), ', lig tablosu', sum(1 for v in how.values() if v == 'lig tablosu'), '); yarışma', len(comp_clubs), '; oyunculu kulüp', len(pc), '; yarışmalı kulüplerdeki oyuncu', sum(pc[c] for c in league_of), '/', sum(pc.values()))
# ---- yarışmanın ülkesi (kulüplerinin çoğunluğu) ve ülke içi sıra (kulüp reputation ortalaması)
leagues = {}; bycountry = collections.defaultdict(list)
for c, cl in comp_clubs.items():
    nat = sorted(collections.Counter(clubs[x]['nation_id'] for x in cl).items(), key=lambda kv: (-kv[1], int(kv[0])))[0][0]
    rep = [int(clubs[x]['reputation'] or 0) for x in cl]
    leagues[c] = {'id': c, 'nation_id': nat, 'clubs': len(cl), 'rep': sum(rep) / len(rep)}
    bycountry[nat].append(c)
for nat, cs in bycountry.items():
    for i, c in enumerate(sorted(cs, key=lambda c: (-leagues[c]['rep'], int(c))), 1): leagues[c]['rank'] = i
json.dump({'league_of': league_of, 'league_how': how, 'leagues': leagues}, open(out, 'w', encoding='utf-8'), ensure_ascii=False)
