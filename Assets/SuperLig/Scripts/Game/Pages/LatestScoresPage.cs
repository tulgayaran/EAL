using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using UnityEngine;
using UnityEngine.UIElements;
using Match = SuperLig.Core.Sim.Match;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// LATEST SCORES (§11.15): maçım bitip maç sonu penceresi OK'lenince açılan sayfa — günün bütün maçları Match Day düzeninde (yarışmaya göre gruplu, kendi maçım en üstte, amblemler),
    /// ortada skor ve solunda durum rozeti (FT · 67' · HT; oynanmamış "v"), takım adlarının altında golcüler (dakikayla). Skorlar maç ekranının gün boyunca yaşayan motorlarından
    /// okunur (UIShell.LiveScores): öteki maçlar — kilit adımda rakip menajerin bildirdiği yere kadar — bu sayfa açıkken de ilerler (yarım saniyede bir; satırlar yalnız skor değişince
    /// yeniden çizilir). Gün ilerleyince (sonuçlar işlenince) aynı sayfa dünyadaki sonuçları gösterir. Sağda kendi maçımın yarışmasının CANLI puan tablosu (LeagueTable.ForDay: lig, Championship ya da Avrupa kupasının lig evresi): oynanmış maçlar + soldaki listede görünen günün skorları (sanki bitmiş gibi;
    /// maç ekranındaki canlı tabloyla aynı kural) — insan maçları ilerledikçe tablo da değişir (yalnız sıralama / puan değişince yeniden çizilir). Menüde yoktur: maç sonrasında kendiliğinden açılır,
    /// başka sayfaya gidilince üst şeritteki LATEST SCORES ▶ düğmesi geri getirir (gün ilerleyene kadar "WAITING…" yerine o yazar). Bugün maçı olmayan menajer (çevrimiçi) CONTINUE deyince, öteki menajerler
    /// maçtaysa aynı sayfaya gelir (motorlar o an kurulur; yapay zekâ maçları kısa dilimlerle hesaplanır). Süren insan maçının satırında WATCH ▶: maçın içine girilir (UIShell.WatchMatch — seyirci kipi).
    /// </summary>
    public sealed class LatestScoresPage : Page
    {
        public override string Id => "scores";
        public override string Title => "Latest Scores";
        public override string Icon => "⚽";

        private VisualElement _list; private string _sig;
        private VisualElement _tableBox; private string _tableSig;
        /// <summary>Sağdaki tablo (LeagueTable.ForDay): kendi maçımın yarışması — lig, Championship ya da Avrupa kupasının lig evresi.</summary>
        private EuroCompetition _euro; private IEnumerable<Club> _tClubs; private IEnumerable<Match> _tMatches;

        public override VisualElement Build(string tab)
        {
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            var today = World.Calendar.Today; var club = MyClub;

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label($"LATEST SCORES — {today.ToString("dddd d MMMM yyyy", Ui).ToUpperInvariant()}"); title.AddToClassList("page-title"); title.style.marginBottom = 0; head.Add(title);
            page.Add(head);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1; body.style.alignItems = Align.FlexStart;
            var left = new VisualElement(); left.style.flexGrow = 1; left.style.flexBasis = 0; left.style.alignSelf = Align.Stretch; left.style.marginRight = 10;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1;
            _list = new VisualElement(); scroll.Add(_list); left.Add(scroll); body.Add(left);

            // Sağ: kendi maçımın yarışmasının canlı puan tablosu (lig, Championship ya da Avrupa kupasının lig evresi; FA Cup / eleme turu / maçım yoksa Premier League) — gün ilerleyince yeni sonuçlarla
            var mine = club == null ? null : Session.MainMatchesOn(today).FirstOrDefault(m => m.HomeClubId == club.Id || m.AwayClubId == club.Id);
            var right = new VisualElement(); right.style.width = LeagueTable.PanelWidth; right.style.flexShrink = 0; right.style.alignSelf = Align.Stretch;   // tam tablo sığar (520'de yatay kayıyordu); skor listesi kalan eni alır
            string ttl; (ttl, _euro, _tClubs, _tMatches) = LeagueTable.ForDay(World, mine);   // Avrupa günü: o kupanın lig evresi (eskiden hep Premier League)
            var tw = Widget(ttl, out var twBody, 0f); tw.style.marginRight = 0; tw.style.flexShrink = 1; tw.style.maxHeight = Length.Percent(100); _tableSig = null;
            CompLogos.WidgetIcon(tw, _euro != null ? _euro.Kind : mine != null && mine.Competition == CompetitionKind.Championship ? CompetitionKind.Championship : CompetitionKind.SuperLig);   // tablonun yarışmasının logosu (LeagueTable.ForDay ile aynı seçim)
            var tsv = new ScrollView(ScrollViewMode.Vertical); tsv.style.flexShrink = 1; twBody.Add(tsv); twBody.style.flexShrink = 1;   // Avrupa lig evresi 36 satır: kayar
            _tableBox = tsv;
            right.Add(tw);
            body.Add(right);
            page.Add(body);

            _sig = null; Refresh(); RefreshTable();
            page.schedule.Execute(() => { UIShell.Instance?.AdvanceLiveScores(); Refresh(); RefreshTable(); }).Every(500);   // öteki maçlar ilerler, skor değişince satırlar ve tablo yenilenir
            page.schedule.Execute(() => UIShell.Instance?.PumpLiveScores()).Every(40);   // bugün maçım yoksa: yapay zekâ maçları kısa dilimlerle hesaplanır (dakikaları birlikte akar), sayfa takılmaz
            return page;
        }

        /// <summary>Bir maçın gösterilecek durumu: canlı motor varsa ondan, yoksa dünyadan (oynanmışsa son skor, değilse "v").</summary>
        private new sealed class Row { public Match M; public bool Mine, Played, Watch; public string Status, Pens; public int H, A; public List<ScoreItem> Items = new List<ScoreItem>(); }   // takım adlarının altındakiler: gol · penaltı golü · kaçan penaltı · kırmızı kart · sakatlanıp çıkan

        /// <summary>Premier League'in o güne kadarki lideri (o günün maçları sayılmadan): günün maçlarına lider çıkan kulüp. Henüz lig maçı oynanmadıysa −1 (lider yok).</summary>
        internal static int LeaderBefore(SuperLig.Core.Model.World world, DateTime day)
        {
            var table = LeagueTable.Compute(world, -1, world.SuperLigClubs, world.Fixture.Matches.Where(m => m.Date.Date < day.Date));
            return table.Count > 0 && table[0].P > 0 ? table[0].ClubId : -1;
        }
        /// <summary>MAÇ LİSTELERİNİN SIRASI — karar (bu sayfa, maç ekranındaki kutu, MATCH DAY, yarışma sayfasının maç günü listesi, gelen kutusundaki sonuç listesi): BÜTÜN yarışmalarda önce insan menajer
        /// kulüplerinin maçları (0); Premier League'de hemen ardından maça lider çıkan kulübün maçı (1; leaderId &lt; 0: lider kuralı yok); sonra ötekiler (2).</summary>
        internal static int ListRank(SuperLig.Core.Model.World world, Match m, int leaderId = -1)
        {
            if (world.GetClub(m.HomeClubId)?.IsHuman == true || world.GetClub(m.AwayClubId)?.IsHuman == true) return 0;
            return m.Competition == CompetitionKind.SuperLig && leaderId >= 0 && (m.HomeClubId == leaderId || m.AwayClubId == leaderId) ? 1 : 2;
        }

        private List<Row> Rows()
        {
            var club = MyClub; var rows = new List<Row>();
            var live = UIShell.Instance?.LiveScores();
            var seen = new HashSet<string>();
            if (live != null)
                foreach (var ls in live)
                {
                    rows.Add(new Row { M = ls.Match, Mine = ls.Mine, Played = ls.Done, Watch = ls.Watch, Status = ls.Clock, Pens = ls.Pens, H = ls.Home, A = ls.Away, Items = ls.Items });
                    seen.Add(ls.Match.Key);
                }
            foreach (var m in Session.MainMatchesOn(World.Calendar.Today))
            {
                if (seen.Contains(m.Key)) continue;
                var r = new Row { M = m, Mine = club != null && (m.HomeClubId == club.Id || m.AwayClubId == club.Id), Played = m.Played, Status = m.Played ? (m.HasShootout ? "PEN" : m.ExtraTime ? "AET" : "FT") : "v", Pens = m.HasShootout ? $"{m.PensHome}-{m.PensAway}" : null, H = m.HomeGoals, A = m.AwayGoals };   // uzatma / penaltı atışları
                if (m.Played) foreach (var g in m.Goals) r.Items.Add(new ScoreItem { Team = g.ClubId == m.HomeClubId ? 0 : 1, PlayerId = g.PlayerId, Minute = g.MinuteText, Kind = g.OwnGoal ? ScoreItemKind.OwnGoal : g.Penalty ? ScoreItemKind.PenaltyGoal : ScoreItemKind.Goal });   // dünyadaki sonuç: goller (kart ve sakatlık maç kaydında tutulmaz)
                rows.Add(r);
            }
            return rows;
        }

        /// <summary>Canlı puan tablosu: dünyada oynanmış maçlar + bu ligin günün henüz işlenmemiş maçları, soldaki listedeki skorlarıyla (başlamamış "v" sayılmaz). İmza (sıra, puan, averaj, oynanan) değişince yeniden kurulur.</summary>
        private void RefreshTable()
        {
            if (_tableBox == null) return;
            var keys = new HashSet<string>((_euro != null ? _euro.League : _tMatches).Where(m => !m.Played).Select(m => m.Key));   // maç anahtarıyla (maç ekranının motorlarındaki nesneler de sayılsın)
            var live = Rows().Where(r => keys.Contains(r.M.Key) && !r.M.Played && r.Status != "v").Select(r => (r.M.HomeClubId, r.M.AwayClubId, r.H, r.A)).ToList();   // yalnız o tablonun maçları (Avrupa'da lig evresi; eleme turu sayılmaz)
            string sig = _euro != null ? string.Join("|", _euro.Standings(null, live).Select(r => $"{r.ClubId}:{r.P}:{r.GD}:{r.GF}:{r.Pts}"))
                                       : string.Join("|", LeagueTable.Compute(World, MyClub?.Id ?? -1, _tClubs, _tMatches, live).Select(r => $"{r.ClubId}:{r.P}:{r.GD}:{r.GF}:{r.Pts}"));
            if (sig == _tableSig) return; _tableSig = sig;
            _tableBox.Clear();
            _tableBox.Add(_euro != null ? EuroTable.Build(World, _euro, MyClub?.Id ?? -1, false, live, fill: true) : LeagueTable.Build(World, MyClub?.Id ?? -1, false, _tClubs, _tMatches, 0, false, live, fill: true));
        }

        private void Refresh()
        {
            if (_list == null) return;
            var rows = Rows();
            var sb = new System.Text.StringBuilder();
            foreach (var r in rows) sb.Append(r.M.Key).Append(r.Status).Append(r.H).Append(r.A).Append(r.Items.Count).Append(r.Watch ? 'w' : '-');
            string sig = sb.ToString(); if (sig == _sig) return; _sig = sig;
            _list.Clear();
            if (rows.Count == 0) { _list.Add(Placeholder("No matches today.")); return; }
            var mine = rows.FirstOrDefault(r => r.Mine);
            var order = new List<CompetitionKind> { CompetitionKind.SuperLig, CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague, CompetitionKind.FaCup, CompetitionKind.LeagueCup, CompetitionKind.CommunityShield, CompetitionKind.Championship, CompetitionKind.Friendly };
            if (mine != null) { order.Remove(mine.M.Competition); order.Insert(0, mine.M.Competition); }
            foreach (var kind in order)
            {
                var list = rows.Where(r => r.M.Competition == kind).ToList();
                if (list.Count == 0) continue;
                int leader = kind == CompetitionKind.SuperLig ? LeaderBefore(World, list[0].M.Date) : -1;   // maça lider çıkan (günün maçları sayılmadan)
                list = list.OrderBy(r => r.Mine ? 0 : 1).ThenBy(r => ListRank(World, r.M, leader)).ThenBy(r => World.GetClub(r.M.HomeClubId)?.DisplayName).ToList();   // kendi maçım, insan menajerlerin maçları (her yarışmada), Premier League'de liderin maçı, sonra ev sahibinin adına göre
                var w = Widget($"{GameSession.CompetitionLabel(kind).ToUpperInvariant()}  ·  {list.Count} {(list.Count == 1 ? "MATCH" : "MATCHES")}", out var wb, 0f); w.style.marginRight = 0; CompLogos.WidgetIcon(w, kind);   // başlıkta yarışmanın logosu
                foreach (var r in list)
                {
                    var h = World.GetClub(r.M.HomeClubId); var a = World.GetClub(r.M.AwayClubId);
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fx-row"); row.AddToClassList("md-row"); if (r.Mine) row.AddToClassList("md-mine");
                    var st = new Label(r.Status); st.AddToClassList("md-time"); st.AddToClassList("ls-status"); st.EnableInClassList("live", !r.Played && r.Status != "v"); row.Add(st);
                    var hl = ClubLogos.NameWithLogo(h, h?.DisplayName, 26, true, "fx-home"); Mark(hl.Q<Label>(), h); row.Add(hl);
                    var sc = new Label(r.Status == "v" ? "v" : $"{r.H} - {r.A}" + (r.Pens != null ? $" ({r.Pens} p)" : "")); sc.AddToClassList(r.Status == "v" ? "md-v" : "fx-score"); if (r.Status != "v") sc.AddToClassList("ls-score"); row.Add(sc);
                    var al = ClubLogos.NameWithLogo(a, a?.DisplayName, 26, false, "fx-away"); Mark(al.Q<Label>(), a); row.Add(al);
                    if (r.Watch)
                    {   // süren insan maçı: not sütununda WATCH ▶ — maçın içine girilir (seyirci: aynı maç ekranı, komut yok)
                        var cell = new VisualElement(); cell.AddToClassList("fx-note"); cell.AddToClassList("ls-watch-cell");
                        var wm = r.M; var watchBtn = new Button(() => UIShell.Instance.WatchMatch(wm)) { text = "WATCH  ▶", tooltip = "Watch this match live" }; watchBtn.AddToClassList("tool-btn"); watchBtn.AddToClassList("ls-watch"); cell.Add(watchBtn);
                        row.Add(cell);
                    }
                    else { var note = new Label(h != null && a != null && (h.IsHuman || a.IsHuman) ? (h.IsHuman && a.IsHuman ? "manager v manager" : "manager") : ""); note.AddToClassList("fx-note"); row.Add(note); }
                    wb.Add(row);
                    if (r.Items.Count > 0)
                    {
                        // golcüler takım adlarının altında: ev sağa dayalı, deplasman sola dayalı; ortada skor sütunu kadar boşluk. Penaltı golü "(P)", kaçan penaltı "(missed P)" (soluk); kırmızı kart gören kırmızı,
                        // sakatlanıp çıkan turuncu "(inj)" — hepsi zaman sırasıyla. Ekler ScoreItem.Suffix'ten (maç ekranındaki LATEST SCORES kutusuyla aynı)
                        var gl = new VisualElement(); gl.AddToClassList("row"); gl.AddToClassList("ls-goals");
                        VisualElement Col(int team, TextAnchor align)
                        {
                            var c = new VisualElement(); c.AddToClassList("ls-goal-col");
                            foreach (var g in r.Items.Where(g => g.Team == team))
                            {
                                var l = new Label($"{Sur(g.PlayerId)} {g.Minute}'{g.Suffix}"); l.AddToClassList("ls-scorer");
                                if (g.Kind == ScoreItemKind.RedCard) l.AddToClassList("red"); else if (g.Kind == ScoreItemKind.InjuredOff) l.AddToClassList("inj"); else if (g.Kind == ScoreItemKind.PenaltyMissed) l.AddToClassList("miss");
                                l.style.unityTextAlign = align; c.Add(l);
                            }
                            return c;
                        }
                        gl.Add(Col(0, TextAnchor.MiddleRight));
                        var mid = new VisualElement(); mid.AddToClassList("ls-goal-mid"); gl.Add(mid);
                        gl.Add(Col(1, TextAnchor.MiddleLeft));
                        wb.Add(gl);
                    }
                }
                _list.Add(w);
            }
        }

        private string Sur(int id) { var p = World.GetPlayer(id); if (p == null) return "?"; int i = p.Name.LastIndexOf(' '); return i < 0 ? p.Name : p.Name.Substring(i + 1); }

        /// <summary>OYNANMIŞ MAÇLARIN SONUÇ LİSTESİ — bu sayfanın satırlarının aynısı (durum rozeti FT; ev sahibi sağa dayalı, amblemli; ortada skor; deplasman; not sütunu; altında golcüler dakikayla,
        /// penaltı golü "(P)" — kayıttaki gollerden, Match.Goals): gelen kutusundaki Şampiyonlar Ligi sonuç mesajı bununla çizilir (HomeInboxPages.FillBody). note: maçın not sütunu (rövanşta toplam skor;
        /// null → boş). İnsan kulübü mor, kendi kulübüm (my) kalın; ad tıklanınca kulüp sayfası.</summary>
        public static VisualElement ResultsList(World world, Club my, IEnumerable<Match> matches, Func<Match, string> note)
        {
            var box = new VisualElement(); box.AddToClassList("ls-results");
            string Surname(int id) { var p = world.GetPlayer(id); if (p == null) return "?"; int i = p.Name.LastIndexOf(' '); return i < 0 ? p.Name : p.Name.Substring(i + 1); }
            void MarkClub(VisualElement l, Club c)
            {
                if (l == null || c == null) return;
                if (c.IsHuman) l.AddToClassList("human");
                if (my != null && c.Id == my.Id) l.AddToClassList("mine");
                l.AddToClassList("link"); l.pickingMode = PickingMode.Position; var cc = c; l.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(cc));
            }
            foreach (var m in matches)
            {
                var h = world.GetClub(m.HomeClubId); var a = world.GetClub(m.AwayClubId);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fx-row"); row.AddToClassList("md-row");
                if (my != null && (m.HomeClubId == my.Id || m.AwayClubId == my.Id)) row.AddToClassList("md-mine");
                var st = new Label(m.HasShootout ? "PEN" : m.ExtraTime ? "AET" : "FT"); st.AddToClassList("md-time"); st.AddToClassList("ls-status"); row.Add(st);
                var hl = ClubLogos.NameWithLogo(h, h?.DisplayName, 26, true, "fx-home"); MarkClub(hl.Q<Label>(), h); row.Add(hl);
                var sc = new Label($"{m.HomeGoals} - {m.AwayGoals}" + (m.HasShootout ? $" ({m.PensHome}-{m.PensAway} p)" : "")); sc.AddToClassList("fx-score"); sc.AddToClassList("ls-score"); row.Add(sc);
                var al = ClubLogos.NameWithLogo(a, a?.DisplayName, 26, false, "fx-away"); MarkClub(al.Q<Label>(), a); row.Add(al);
                string nt = note?.Invoke(m) ?? ""; var nl = new Label(nt) { tooltip = nt }; nl.AddToClassList("fx-note"); row.Add(nl);
                box.Add(row);
                if (m.Goals.Count == 0) continue;
                var gl = new VisualElement(); gl.AddToClassList("row"); gl.AddToClassList("ls-goals");
                VisualElement Col(int clubId, TextAnchor align)
                {
                    var c = new VisualElement(); c.AddToClassList("ls-goal-col");
                    foreach (var g in m.Goals.Where(g => g.ClubId == clubId))
                    {
                        var l = new Label($"{Surname(g.PlayerId)} {g.MinuteText}'{(g.OwnGoal ? " (OG)" : g.Penalty ? " (P)" : "")}"); l.AddToClassList("ls-scorer"); l.style.unityTextAlign = align; c.Add(l);
                    }
                    return c;
                }
                gl.Add(Col(m.HomeClubId, TextAnchor.MiddleRight));
                var mid = new VisualElement(); mid.AddToClassList("ls-goal-mid"); gl.Add(mid);
                gl.Add(Col(m.AwayClubId, TextAnchor.MiddleLeft));
                box.Add(gl);
            }
            return box;
        }

        /// <summary>İnsan kulübü mor, kendi kulübüm kalın (Match Day sayfasıyla aynı); ad tıklanınca kulüp sayfası.</summary>
        private void Mark(VisualElement l, Club c)
        {
            if (l == null || c == null) return;
            if (c.IsHuman) l.AddToClassList("human");
            if (MyClub != null && c.Id == MyClub.Id) l.AddToClassList("mine");
            l.AddToClassList("link"); l.pickingMode = PickingMode.Position; var cc = c; l.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(cc));
        }
    }
}
