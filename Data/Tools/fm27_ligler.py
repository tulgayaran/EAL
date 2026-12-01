#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
FM27 lig verisi → lig kataloğu ve kulüp–lig üyeliği (tasarım §3.10).

Girdi   Data/FM27/ligler/lig_tablolari.csv      sezonu başlamış kaydın lig tabloları: yarışma, tablo, tablonun satır sayısı, kulüp, takım yuvası
        Data/FM27/ligler/yarisma_kurallari.csv  yarışma kuralları: takım başına maç, çıkan, play-off, düşen
        Data/FM27/duzeltme/lig_adlari.csv       elle: yarışma numarası → tür, ülke, kademe, lig adı, güven
        Data/FM27/ham/clubs.csv                 kulüp → ad, ülke, reputation, cinsiyet
        Data/Oyun/Kulupler.csv, Ulkeler.csv     oyundaki kulüp adı, A takım ve alt takım oyuncu sayısı, dökümün kulübe verdiği yarışma numarası; ülke adları
Çıktı   Data/Oyun/Ligler.csv        her lig bir satır
        Data/Oyun/LigUyelik.csv     her ligin takımları (kulüp + takım yuvası; alt takımda kadronun geldiği kulüp)
        Data/Oyun/Ligler_Rapor.md   sayımlar ve denetimler

Kullanım:  python fm27_ligler.py [Data] [--ham KLASOR [--ekle]]
           --ham KLASOR   fmsave'in verdiği league-tables.csv ve competition-rules.csv'den iki özet girdiyi yeniden yazar
                          (fmsave export --all -o KLASOR/league-tables.csv KAYIT league-tables; aynısı competition-rules için)
           --ekle         --ham ile birlikte: özet girdilerde tablosu bulunmayan yarışmaların tablo satırlarını ve kuralı bulunmayan
                          yarışmaların kural satırlarını ekler; var olan satırlara dokunmaz (aynı veritabanının başka ligler yüklü bir
                          kaydından lig eklemek için)

Kurallar
  Kayıttan    Yalnız lig verisi okunur: hangi takım hangi yarışmanın tablosunda; yarışmanın kural sayıları.
              Fikstür, maç sonucu, puan, oyuncu, değer ve transfer okunmaz. Kulüp adı, ülkesi ve reputation'ı Data/FM27 dökümünden gelir.
  Takım       Kulüp + takım yuvası. Yuva 0 A takımdır; öteki yuvalar kulübün alt takımıdır (ligde ayrı takım olarak oynar).
  Alt takım   Ligde oynayan alt takım iki biçimde gelir: (1) kulübün 0'dan büyük takım yuvası (Jong Ajax = Ajax, yuva 1);
              (2) üst kulübü olan ve kendi oyuncusu bulunmayan ayrı kulüp kaydı (FC Porto B → FC Porto). İkisinde de kadro üst
              kulübün alt takım oyuncularıdır: Team sütunu "B", SquadClubUID kadronun geldiği kulüp. Öteki takımlarda Team "A".
  Yarışma     Bir yarışmanın takımları, o yarışmanın en az 4 satırlı bütün tablolarındaki takımların birleşimidir
              (gruplu ve aşamalı liglerde gruplar ayrı tablodur).
  Tür         Kulüp satırı olmayan yarışma milli takım yarışmasıdır. A takımı olmayan yarışma alt takım ligidir. A takım kulüplerinin
              çoğu kadın kulübüyse kadın yarışmasıdır. A takım kulüplerinin %75'i aynı ülkeden değilse kıta yarışmasıdır.
              A takımların payı %60'ın altındaysa genç ya da yedek ligidir. Kalan her yarışma lig_adlari.csv'de bulunmalıdır:
              lig (ülke kademesi), eyalet (Brezilya eyalet şampiyonası), kupa (kupanın grup ya da lig aşaması), genç (genç ligi),
              kadrosuz (ülke ligidir ama kulüplerinin oyuncu dökümünde kadrosu yoktur; kataloğa girmez).
              Tabloda bulunmayan yarışma raporda "sınıflanmamış" olarak yazılır ve araç 1 koduyla çıkar.
  Ad, kademe  Lig adı ve kademesi elle yazılır (kayıtta yarışma adı yoktur). Güven: kesin = bilinen büyük lig; yüksek = kulüp listesinden
              açıkça belli; orta = adı belirsiz (yalnız kupalarda). Araç her ülkede kademe sırasını kulüplerin reputation ortalamasıyla denetler.
  Kural       Kural satırlarından takım başına maç sayısı (takım − 1)'in katı olan satır ligin ana aşamasıdır: maç, devre (kat),
              çıkan, play-off ve düşen sayıları ondan gelir. Böyle satır yoksa en çok maçlı satır yazılır ve Rules "uymuyor" olur.
              Üst kademede "çıkan" sayısı, lig aşamasından sonraki aşamaya geçen takım sayısıdır.
  Kadro       Kataloğa giren ligin kulüplerinin oyuncu dökümünde kadrosu olmalıdır: kulüp başına A takım oyuncusunun ortancası
              11'in altında olan lig sorun olarak bildirilir (oyuncu dökümü alınırken yüklü olmayan ligin kulüpleri birkaç oyuncuyla gelir);
              böyle lig lig_adlari.csv'de "kadrosuz" diye işaretlenir.
  Tablosuz    lig_adlari.csv'de olup kayıtta tablosu bulunmayan ligin üyeliği Kulupler.csv'deki yarışma numarasından gelir (A-League).
              FM27 kaydında yüklü olmayan lig (tablosu da fikstürü de yok) kataloğa girmez.
  Oyun        Oyun dosyasını ve oyunun lig kataloğunu konsolun oyun-verisi komutu bu çıktılardan üretir: türü lig olan bütün liglerin kulüpleri.
"""
import csv, sys, os, json, collections, statistics

csv.field_size_limit(10 ** 9)
def opt(name, default=None):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else default
RAW = opt('--ham'); ADD = '--ekle' in sys.argv
args = [a for i, a in enumerate(sys.argv[1:], 1) if not a.startswith('--') and sys.argv[i - 1] != '--ham']
DATA = args[0] if args else 'Data'
SRC = os.path.join(DATA, 'FM27', 'ligler'); FIX = os.path.join(DATA, 'FM27', 'duzeltme'); OUT = os.path.join(DATA, 'Oyun')
MIN_ROWS = 4            # tablo en az bu kadar satırlıysa üyeliğe girer
NATION_SHARE = 0.75     # A takım kulüplerinin bu payı aynı ülkedense ulusal yarışma
FIRST_TEAM_SHARE = 0.60 # A takımların payı bunun altındaysa genç / yedek ligi
SMALL_SQUAD = 16        # A takımında bundan az oyuncusu olan kulüp raporda sayılır
MIN_MEDIAN_SQUAD = 11   # ligin kulüplerinde A takım oyuncusunun ortancası bunun altındaysa lig kataloğa giremez (kadrosuz)
NOT_LEAGUE = ('kupa', 'genç', 'kadrosuz')   # elle tablodaki, kataloğa girmeyen türler

def read(path, enc='utf-8-sig'):
    with open(path, encoding=enc, newline='') as f:
        return list(csv.DictReader(f))
def write(path, header, rows):
    with open(path, 'w', encoding='utf-8-sig', newline='') as f:
        w = csv.writer(f, lineterminator='\n'); w.writerow(header); w.writerows(rows)
    return os.path.getsize(path)
def I(v, d=0):
    try: return int(float(v))
    except Exception: return d

# ---- 0) fmsave dökümünden özet girdiler
if RAW:
    os.makedirs(SRC, exist_ok=True)
    out = []; tno = collections.Counter()
    for t in read(os.path.join(RAW, 'league-tables.csv'), 'utf-8'):
        rws = json.loads(t['rows']); comp = t['competition_id']; tno[comp] += 1
        for x in rws:
            if x.get('club_uid') is None: continue
            out.append([I(comp), tno[comp], len(rws), x['club_uid'], x.get('team_slot') or 0])
    seen = []
    for r in read(os.path.join(RAW, 'competition-rules.csv'), 'utf-8'):
        k = [r['competition_id'], r['fixtures_per_club'], r['promotion_places'], r['playoff_places'], r['relegation_places']]
        if k[0] != '' and k not in seen and any(k[1:]): seen.append(k)
    if ADD:   # var olan özet girdiler durur; yalnız orada bulunmayan yarışmalar eklenir
        old_t = read(os.path.join(SRC, 'lig_tablolari.csv')); old_r = read(os.path.join(SRC, 'yarisma_kurallari.csv'))
        have_t = {r['CompetitionId'] for r in old_t}; have_r = {r['CompetitionId'] for r in old_r}
        add_t = [r for r in out if str(r[0]) not in have_t]; add_r = [k for k in seen if k[0] not in have_r]   # tablosu olmayan yarışmanın tablosu, kuralı olmayan yarışmanın kuralı
        print(f"ekleme: tablosu eklenen {len({r[0] for r in add_t})} yarışma ({', '.join(str(c) for c in sorted({r[0] for r in add_t}))}), {len(add_t)} tablo satırı; "
              f"kuralı eklenen {len({k[0] for k in add_r})} yarışma, {len(add_r)} kural satırı; özet girdilerde tablosu bulunan {len({str(r[0]) for r in out} & have_t)} yarışmanın tablosuna dokunulmadı")
        out = [[I(r['CompetitionId']), I(r['Table']), I(r['Rows']), I(r['ClubUID']), I(r['TeamSlot'])] for r in old_t] + add_t
        seen = [[r['CompetitionId'], r['Matches'], r['Promotion'], r['Playoff'], r['Relegation']] for r in old_r] + add_r
    out.sort(key=lambda r: (r[0], r[1]))
    write(os.path.join(SRC, 'lig_tablolari.csv'), ['CompetitionId', 'Table', 'Rows', 'ClubUID', 'TeamSlot'], out)
    seen.sort(key=lambda k: (I(k[0]), -I(k[1])))
    write(os.path.join(SRC, 'yarisma_kurallari.csv'), ['CompetitionId', 'Matches', 'Promotion', 'Playoff', 'Relegation'], seen)
    print(f'özet: {len(out)} tablo satırı ({len({(r[0], r[1]) for r in out})} tablo, {len({r[0] for r in out})} yarışma), {len(seen)} kural satırı → {SRC}')

# ---- 1) girdiler
TAB = read(os.path.join(SRC, 'lig_tablolari.csv'))
RULE = collections.defaultdict(list)
for r in read(os.path.join(SRC, 'yarisma_kurallari.csv')): RULE[r['CompetitionId']].append(r)
HAND = read(os.path.join(FIX, 'lig_adlari.csv'))
CLUB = {r['uid']: r for r in read(os.path.join(DATA, 'FM27', 'ham', 'clubs.csv'), 'utf-8')}
KUL = {r['ClubUID']: r for r in read(os.path.join(OUT, 'Kulupler.csv'))}
NAT = {r['NationId']: r['Name'] for r in read(os.path.join(OUT, 'Ulkeler.csv'))}
def N(nid): return NAT.get(nid) or f'Nation {nid}'
def rep(u): return I(CLUB[u]['reputation']) if u in CLUB else 0
def cname(u): return KUL[u]['Name'] if u in KUL else (CLUB[u]['name'] if u in CLUB else u)
def cshort(u): return KUL[u]['ShortName'] if u in KUL else (CLUB[u]['short_name'] if u in CLUB else '')
def ccountry(u): return N(CLUB[u]['nation_id']) if u in CLUB else ''
def squad(u): return I(KUL[u]['Players_A']) if u in KUL else 0
def parent(u):
    p = CLUB[u]['parent_club_uid'] if u in CLUB else ''
    return p if p and squad(u) == 0 else ''                    # üst kulübü olan ve kendi oyuncusu bulunmayan kulüp kaydı = alt takım
def is_second(u, s): return s != 0 or bool(parent(u))
def squad_club(u, s): return u if s != 0 else (parent(u) or u)
def team_players(u, s): return (I(KUL[squad_club(u, s)]['Players_B']) if squad_club(u, s) in KUL else 0) if is_second(u, s) else squad(u)

hand_id = {h['CompetitionId']: h for h in HAND if h['CompetitionId']}
assert len(hand_id) == len(HAND), 'lig_adlari.csv: yarışma numarası boş ya da yinelenen satır'
def key_of(h): return f"{h['Country']} - {h['League']}" if h['League'] else ''
keys = [key_of(h) for h in HAND if h['Type'] in ('lig', 'eyalet')]
assert len(keys) == len(set(keys)), 'lig_adlari.csv: yinelenen lig anahtarı ' + str([k for k, n in collections.Counter(keys).items() if n > 1])

# ---- 2) yarışmaların takımları ve türü
tables = collections.defaultdict(lambda: collections.defaultdict(list))     # yarışma → tablo → satırlar
for r in TAB: tables[r['CompetitionId']][r['Table']].append(r)
all_comps = set(tables)
COMP = {}
for comp, tl in tables.items():
    teams = set(); ntab = 0
    for tno, rws in tl.items():
        if I(rws[0]['Rows']) < MIN_ROWS: continue
        ntab += 1
        for x in rws: teams.add((x['ClubUID'], I(x['TeamSlot'])))
    if not teams: continue
    first = sorted((u for (u, s) in teams if s == 0), key=I)
    nat = collections.Counter(CLUB[u]['nation_id'] for u in first if u in CLUB)
    women = sum(1 for u in first if u in CLUB and CLUB[u]['gender'] == 'women')
    top, k = nat.most_common(1)[0] if nat else ('', 0)
    COMP[comp] = {'id': comp, 'teams': teams, 'first': first, 'tables': ntab, 'nat': top, 'country': N(top) if top != '' else '',
                  'share': k / len(first) if first else 0, 'women': women}
def auto_type(c):
    if not c['first']: return 'alt takım ligi'
    if c['women'] * 2 > len(c['first']): return 'kadın'
    if c['share'] < NATION_SHARE: return 'kıta'
    if len(c['first']) / len(c['teams']) < FIRST_TEAM_SHARE: return 'genç / yedek ligi'
    return ''
problems = []
for comp, c in COMP.items():
    h = hand_id.get(comp)
    c['type'] = h['Type'] if h else (auto_type(c) or 'sınıflanmamış')
    if h and h['Country'] != c['country']: problems.append(f"yarışma {comp}: lig_adlari.csv ülkesi {h['Country']}, tablodaki kulüplerin ülkesi {c['country']}")
no_club_comps = len(all_comps) - len(COMP)    # yalnız küçük tabloları olan yarışmalar (eleme eşleşmeleri)

# ---- 3) kural satırı
def rule_for(comp, n):
    rs = RULE.get(comp, [])
    if not rs: return ('', '', '', '', '', 'yok')
    fit = [r for r in rs if I(r['Matches']) > 0 and n > 1 and I(r['Matches']) % (n - 1) == 0]
    if fit:
        r = max(fit, key=lambda r: I(r['Matches']))
        return (I(r['Matches']), I(r['Matches']) // (n - 1), I(r['Promotion']), I(r['Playoff']), I(r['Relegation']), 'uyuyor')
    r = max(rs, key=lambda r: I(r['Matches']))
    return (r['Matches'], '', r['Promotion'], r['Playoff'], r['Relegation'], 'uymuyor')

# ---- 4) ligler ve üyelik
by_league_id = collections.defaultdict(list)
for u, r in KUL.items():
    if r['LeagueId']: by_league_id[r['LeagueId']].append(u)

LEAGUES = []
for h in HAND:
    if h['Type'] not in ('lig', 'eyalet'): continue
    comp = h['CompetitionId']; key = key_of(h)
    if comp in COMP:
        teams = sorted(COMP[comp]['teams'], key=lambda k: (-rep(k[0]), k[1], I(k[0]))); src = 'lig tablosu'
    else:
        teams = [(u, 0) for u in sorted(by_league_id.get(comp, []), key=lambda u: (-rep(u), I(u)))]; src = 'kulüp dosyası (tablosuz lig)'
        if not teams: problems.append(f'yarışma {comp} ({key}): ne tabloda ne kulüp dosyasında')
    first = [u for u, s in teams if not is_second(u, s)]       # kendi kadrosu olan kulüpler
    m, rounds, pro, po, rel, fit = rule_for(comp, len(teams))
    sq = [squad(u) for u in first]
    LEAGUES.append({'h': h, 'key': key, 'comp': comp, 'teams': teams, 'first': first, 'src': src,
                    'slot2': [(u, s) for u, s in teams if s != 0], 'rec2': [(u, s) for u, s in teams if s == 0 and parent(u)],
                    'm': m, 'rounds': rounds, 'pro': pro, 'po': po, 'rel': rel, 'fit': fit,
                    'rep': round(statistics.mean(rep(u) for u in first)) if first else 0, 'players': sum(sq), 'small': min(sq) if sq else 0})
order = {'lig': 0, 'eyalet': 1}
LEAGUES.sort(key=lambda L: (L['h']['Country'], order[L['h']['Type']], I(L['h']['Tier'], 99), L['h']['League'] if L['h']['Type'] == 'lig' else '', -L['rep']))   # aynı kademedeki gruplar ada göre

LH = ['LeagueKey', 'Country', 'League', 'Tier', 'Type', 'CompetitionId', 'Teams', 'Clubs', 'SecondTeams', 'Matches', 'Rounds', 'Promotion', 'Playoff', 'Relegation', 'Rules',
      'AvgReputation', 'Players', 'SmallestSquad', 'Source', 'NameConfidence', 'Note']
lrows = [[L['key'], L['h']['Country'], L['h']['League'], L['h']['Tier'], L['h']['Type'], L['comp'], len(L['teams']), len(L['first']), len(L['teams']) - len(L['first']),
          L['m'], L['rounds'], L['pro'], L['po'], L['rel'], L['fit'], L['rep'], L['players'], L['small'], L['src'], L['h']['Confidence'], L['h']['Note']] for L in LEAGUES]
s1 = write(os.path.join(OUT, 'Ligler.csv'), LH, lrows)
UH = ['LeagueKey', 'Country', 'League', 'Tier', 'Type', 'CompetitionId', 'ClubUID', 'TeamSlot', 'Club', 'ShortName', 'ClubCountry', 'Reputation',
      'Team', 'SquadClubUID', 'SquadClub', 'Players', 'Source']
urows = [[L['key'], L['h']['Country'], L['h']['League'], L['h']['Tier'], L['h']['Type'], L['comp'], u, s, cname(u), cshort(u), ccountry(u), rep(u),
          'B' if is_second(u, s) else 'A', squad_club(u, s), cname(squad_club(u, s)), team_players(u, s), L['src']]
         for L in LEAGUES for u, s in L['teams']]
s2 = write(os.path.join(OUT, 'LigUyelik.csv'), UH, urows)

# ---- 5) denetimler
div = [L for L in LEAGUES if L['h']['Type'] == 'lig']; state = [L for L in LEAGUES if L['h']['Type'] == 'eyalet']
club_div = collections.defaultdict(list)
for L in div:
    for u in L['first']: club_div[u].append(L['key'])
double = {u: v for u, v in club_div.items() if len(v) > 1}
for u, v in double.items(): problems.append(f'{cname(u)}: iki ligde ({", ".join(v)})')
by_country = collections.defaultdict(list)
for L in div: by_country[L['h']['Country']].append(L)
for c, v in by_country.items():                               # kademe sırası: üst kademenin reputation ortalaması alt kademeninkinden yüksek olmalı
    for a in v:
        for b in v:
            if I(b['h']['Tier']) > I(a['h']['Tier']) and b['rep'] >= a['rep']: problems.append(f"{c}: {b['h']['League']} ({b['h']['Tier']}. kademe) reputation ortalaması {a['h']['League']} ({a['h']['Tier']}. kademe) ile aynı ya da yüksek")
unclassified = [c for c in COMP.values() if c['type'] == 'sınıflanmamış']
for c in unclassified: problems.append(f"yarışma {c['id']} ({c['country']}, {len(c['first'])} A takım): lig_adlari.csv'de yok")
for h in HAND:
    if h['Type'] in NOT_LEAGUE and h['CompetitionId'] not in COMP: problems.append(f"yarışma {h['CompetitionId']}: lig_adlari.csv'de var, tablolarda yok")
for L in div:   # kataloğa giren ligin kulüplerinin dökümde kadrosu olmalı
    med = statistics.median(squad(u) for u in L['first']) if L['first'] else 0
    if med < MIN_MEDIAN_SQUAD: problems.append(f"{L['key']}: kulüplerin dökümde kadrosu yok (kulüp başına A takım oyuncusu ortancası {med:.0f}); lig_adlari.csv'de türü kadrosuz olmalı")

# dökümün yarışma numarasıyla karşılaştırma: fikstürden çıkan numara (Kulupler.csv LeagueId) ile lig tablosundan çıkan üyelik aynı mı
new_member = {u: L['key'] for L in div for u in L['first']}
with_league = [u for u, r in KUL.items() if r['LeagueId']]
comp_of_key = {L['key']: L['comp'] for L in div}
same = [u for u in with_league if u in new_member and KUL[u]['LeagueId'] == comp_of_key[new_member[u]]]
moved = [u for u in with_league if u in new_member and KUL[u]['LeagueId'] != comp_of_key[new_member[u]]]
state_ids = {L['comp'] for L in state}; cup_ids = {h['CompetitionId'] for h in HAND if h['Type'] == 'kupa'}
rest = [u for u in with_league if u not in new_member]
rest_state = [u for u in rest if KUL[u]['LeagueId'] in state_ids]; rest_cup = [u for u in rest if KUL[u]['LeagueId'] in cup_ids]
rest_other = [u for u in rest if KUL[u]['LeagueId'] not in state_ids | cup_ids]
state_only = {u for L in state for u in L['first']} - set(new_member)
new_clubs = [u for u in new_member if u in KUL and not KUL[u]['LeagueId']]
for u in moved: problems.append(f"{cname(u)}: dökümün yarışma numarası {KUL[u]['LeagueId']}, katalogdaki ligi {new_member[u]}")

# ---- 6) rapor
def fmt(n): return f'{n:,}'.replace(',', '.')
R = []
R.append('# Lig verisi — üretim raporu\n')
R.append(f'Kaynak: `Data/FM27/ligler/` (sezonu başlamış kaydın lig tabloları ve yarışma kuralları) + `Data/FM27/duzeltme/lig_adlari.csv` (elle). '
         f'Üreten: `Data/Tools/fm27_ligler.py`.\n')
R.append('| Dosya | Satır | Sütun | Boyut |\n|---|---|---|---|')
R.append(f'| `Ligler.csv` | {len(lrows)} | {len(LH)} | {s1 / 1e3:.0f} KB |')
R.append(f'| `LigUyelik.csv` | {fmt(len(urows))} | {len(UH)} | {s2 / 1e3:.0f} KB |\n')
tc = collections.Counter(c['type'] for c in COMP.values())
R.append(f'**Yarışmalar.** Tablolarda kulüp satırı olan {len(all_comps)} yarışma, {sum(len(t) for t in tables.values())} tablo. En az {MIN_ROWS} satırlı tablosu olan {len(COMP)} yarışmanın türü: '
         + ', '.join(f'{k} {v}' for k, v in sorted(tc.items(), key=lambda kv: -kv[1])) + f'. Yalnız eleme eşleşmesi tablosu olan {no_club_comps} yarışma dışarıda.\n')
R.append(f'**Ligler.** {len(div)} lig, {len({L["h"]["Country"] for L in div})} ülke: kayıttaki tablodan {sum(1 for L in div if L["src"] == "lig tablosu")}, tablosuz {sum(1 for L in div if L["src"].startswith("kulüp"))}. Kademe: '
         + ', '.join(f'{t}. kademe {n}' for t, n in sorted(collections.Counter(I(L['h']['Tier']) for L in div).items())) + '. '
         f'{fmt(sum(len(L["teams"]) for L in div))} takım: {fmt(sum(len(L["first"]) for L in div))} kulüp + {sum(len(L["teams"]) - len(L["first"]) for L in div)} alt takım '
         f'({sum(len(L["slot2"]) for L in div)} takım yuvası, {sum(len(L["rec2"]) for L in div)} üst kulübe bağlı kulüp kaydı); kulüplerin A takım oyuncusu {fmt(sum(L["players"] for L in div))}. Eyalet şampiyonası {len(state)} ({sum(len(L["first"]) for L in state)} kulüp satırı; {len(state_only)} kulübün ülke liginde yeri yok).\n')
R.append(f'**Lig adı (elle).** Güven kesin {sum(1 for L in div if L["h"]["Confidence"] == "kesin")}, yüksek {sum(1 for L in div if L["h"]["Confidence"] == "yüksek")}, '
         f'orta {sum(1 for L in div if L["h"]["Confidence"] == "orta")}.\n')
fitc = collections.Counter(L['fit'] for L in div)
R.append(f'**Kural satırı.** {len(div)} ligin {fitc["uyuyor"]}\'inde maç sayısı takım sayısına uyuyor (devre sayısı: '
         + ', '.join(f'{k} devre {v} lig' for k, v in sorted(collections.Counter(L['rounds'] for L in div if L['fit'] == 'uyuyor').items()))
         + f'); {fitc["uymuyor"]} ligde uymuyor (gruplu ya da aşamalı lig), {fitc["yok"]} ligde kural satırı yok.\n')
sub = [L for L in div if len(L['teams']) > len(L['first'])]
def second_name(u, s): return (cshort(u) or cname(u)) + (f' ({s}. yuva)' if s else f' → {cshort(parent(u)) or cname(parent(u))}')
R.append(f'**Alt takımlı ligler ({len(sub)}).** ' + ('; '.join(f'{L["key"]} ({len(L["teams"]) - len(L["first"])}: ' + ', '.join(second_name(u, s) for u, s in L['teams'] if is_second(u, s)) + ')' for L in sub) or 'yok') + '.\n')
small = [(L['key'], u) for L in div for u in L['first'] if squad(u) < SMALL_SQUAD]
R.append(f'**Kadro.** A takımında {SMALL_SQUAD}\'dan az oyuncusu olan kulüp: {len(small)}'
         + (f' (en küçük kadro {min(squad(u) for k, u in small)}) — ' + ', '.join(f'{k}: {n}' for k, n in collections.Counter(k for k, u in small).most_common()) if small else '')
         + f'. Kulüp başına A takım oyuncusu: ortanca {statistics.median(squad(u) for L in div for u in L["first"]):.0f}.\n')
R.append(f'**Dökümün yarışma numarasıyla karşılaştırma.** `Kulupler.csv`\'de yarışma numarası taşıyan {fmt(len(with_league))} kulüp: {fmt(len(same))} kulüp katalogda aynı yarışmanın liginde, '
         f'{len(moved)} kulüp başka ligde; {len(rest_state)} kulübün numarası eyalet şampiyonası, {len(rest_cup)} kulübünki kupa'
         + (f', {len(rest_other)} kulübünki genç ya da yedek ligi' if rest_other else '')
         + f'. Katalogda ligi olup kulüp dosyasında yarışma numarası taşımayan kulüp: {len(new_clubs)}.\n')
R.append('**Ülke ülke.**\n\n| Ülke | Kademe | Lig | Takım | Alt takım | Maç | Çıkan | Play-off | Düşen | Kural |\n|---|---|---|---|---|---|---|---|---|---|')
for L in div:
    R.append(f"| {L['h']['Country']} | {L['h']['Tier']} | {L['h']['League']} | {len(L['teams'])} | {len(L['teams']) - len(L['first']) or ''} | {L['m']} | {L['pro']} | {L['po']} | {L['rel']} | {L['fit']} |")
R.append('')
R.append('**Lig sayılmayan yarışmalar (elle).** ' + '; '.join(f"{h['Country']} {h['League'] or h['Note']} ({h['Type']}, {len(COMP[h['CompetitionId']]['first'])} kulüp)" for h in HAND if h['Type'] in NOT_LEAGUE and h['CompetitionId'] in COMP) + '.\n')
R.append('**Denetim.** ' + ('Sorun yok: her yarışma sınıflandı, hiçbir kulüp iki ligde değil, katalogdaki her ligin kulüplerinin dökümde kadrosu var, elle tablodaki ülkeler tablolardaki kulüplerin ülkesiyle aynı, dökümün yarışma numarası katalogdaki ligle çelişmiyor, her ülkede kademe sırası reputation ortalamasıyla tutarlı.' if not problems else 'SORUNLAR: ' + ' | '.join(problems)) + '\n')
open(os.path.join(OUT, 'Ligler_Rapor.md'), 'w', encoding='utf-8', newline='\n').write('\n'.join(R) + '\n')
print('\n'.join(R))
sys.exit(1 if problems else 0)
