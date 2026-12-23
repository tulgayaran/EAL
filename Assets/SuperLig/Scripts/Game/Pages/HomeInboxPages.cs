using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Home (FM düzeni, alt sekme yok). Yan yana üç blok: SOL BLOK (iki sütun eninde) — üstte NEXT MATCH, altında LEAGUE TABLE (sıra grafiği + tam dar tablo) | PLAYER STATS / TEAM STATS;
    /// ÜÇÜNCÜ SÜTUN — MANAGER RANKING · TEAM NEWS · COMPETITIONS · SQUAD STATUS (FM'in Targets / Promises yeri — o sistemler yok); DÖRDÜNCÜ SÜTUN — FIXTURES · FINANCE &amp; SALARY · TRAINING.
    /// Sütunun bütün widget'ları aynı endedir (eskiden üst satır ayrıydı: TEAM NEWS altındaki sütunla hizalanmıyordu). Başlığında "›" olan widget
    /// tıklanınca ilgili sayfa açılır; oyuncu ve kulüp adları tıklanır. Bütün rakamlar oyunun kendi kayıtlarından (fikstür, yarışma istatistiği, defter, antrenman takvimi) gelir.
    /// </summary>
    public sealed class HomePage : Page
    {
        public override string Id => "home";
        public override string Title => "Home";
        public override string Icon => "⌂";

        private static readonly Color ColWin = new Color(0.30f, 0.85f, 0.39f), ColDraw = new Color(0.88f, 0.75f, 0.38f), ColLoss = new Color(1f, 0.33f, 0.33f);
        private static readonly Color MatchBlue = new Color(0.23f, 0.36f, 0.86f), BalancePink = new Color(0.93f, 0.36f, 0.62f);

        public override VisualElement Build(string tab)
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page");
            var root = scroll.contentContainer;
            // Sol blok (iki sütun eninde): NEXT MATCH içeriği kadar yüksek, altındaki iki sütun bloğun kalanını doldurur
            var next = NextMatchWidget(1f);
            var under = Row(Column(LeagueTableWidget()), Column(PlayerStatsWidget(), TeamStatsWidget()));
            var left = Stack(2f, next, under); Sized(next, false); Sized(under, true);
            root.Add(Row(left,
                Column(ManagerRankingWidget(), TeamNewsWidget(), CompetitionsWidget(), SquadStatusWidget()),
                Column(FixturesWidget(), FinanceWidget(), TrainingWidget())));
            return scroll;
        }

        /// <summary>Sütun: widget'lar alt alta, her biri içeriği kadar yüksek ve küçülmez (Widget'ın grow / basis 0'ı satır içindir; sütunda dikeyde uygulanınca
        /// widget'lar sütun boyunu paylaşıyor, içerik eziliyor ve yazılar üst üste biniyordu). Sondaki widget sütunun kalanını doldurur; sayfanın boyu en uzun blok kadardır.</summary>
        private static VisualElement Column(params VisualElement[] ws)
        {
            var col = Stack(1f, ws);
            for (int i = 0; i < ws.Length; i++) Sized(ws[i], i == ws.Length - 1);
            return col;
        }

        /// <summary>Dikey yığındaki öğe (widget ya da satır): içeriği kadar yüksek, küçülmez; fill = yığının kalan boyunu doldurur.</summary>
        private static void Sized(VisualElement e, bool fill) { e.style.flexBasis = new StyleLength(StyleKeyword.Auto); e.style.flexShrink = 0; e.style.flexGrow = fill ? 1 : 0; }

        // ---------- Ortak ----------
        /// <summary>Menajere gösterilen maçlar: lig fikstürü açıklanmadıysa (draft sürüyor ya da "fixtures released" haberi gelmedi — GameSession.FixturesOut) lig maçları yoktur.</summary>
        private IEnumerable<Match> ShownMatches => Session.ShownMatchesOf(Boot.LocalSeat, MyClub.Id);
        private Match NextMatch() => ShownMatches.Where(m => !m.Played).OrderBy(m => m.Date).FirstOrDefault();
        private bool InChamp => MyClub.InChampionship && World.ChampionshipFixture != null;
        private IEnumerable<Club> LeagueClubs => InChamp ? World.ChampionshipClubs : World.SuperLigClubs;
        private IEnumerable<Match> LeagueMatches => InChamp ? World.ChampionshipFixture.Matches : World.Fixture.Matches;
        private CompetitionKind LeagueKind => InChamp ? CompetitionKind.Championship : CompetitionKind.SuperLig;

        /// <summary>Başlığı tıklanır widget ("BAŞLIK ›"): tıklanınca sayfa açılır.</summary>
        private static VisualElement LinkWidget(string title, out VisualElement body, float grow, string pageId, string tabName = null)
        {
            var w = Widget(title + "  ›", out body, grow);
            var t = w.Q<Label>(className: "widget-title");
            if (t != null) { t.AddToClassList("link"); t.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage(pageId, tabName)); }
            return w;
        }

        /// <summary>Sonuç: bizim golümüz – rakibinki ve G/B/M.</summary>
        private (int gf, int ga, char res) ResultOf(Match m)
        {
            bool home = m.HomeClubId == MyClub.Id;
            int gf = home ? m.HomeGoals : m.AwayGoals, ga = home ? m.AwayGoals : m.HomeGoals;
            return (gf, ga, gf > ga ? 'W' : gf == ga ? 'D' : 'L');
        }

        private static Color ResColor(char r) => r == 'W' ? ColWin : r == 'D' ? ColDraw : ColLoss;

        private static VisualElement Dot(Color c, float size = 10)
        {
            var d = new VisualElement(); d.style.width = size; d.style.height = size; d.style.flexShrink = 0;
            d.style.borderTopLeftRadius = d.style.borderTopRightRadius = d.style.borderBottomLeftRadius = d.style.borderBottomRightRadius = size / 2;
            d.style.backgroundColor = c; return d;
        }

        private static string CompCode(CompetitionKind k) => k switch
        {
            CompetitionKind.SuperLig => "PRM", CompetitionKind.Championship => "CHA", CompetitionKind.FaCup => "FA", CompetitionKind.LeagueCup => "CC", CompetitionKind.CommunityShield => "CS",
            CompetitionKind.ChampionsLeague => "UCL", CompetitionKind.EuropaLeague => "UEL", CompetitionKind.League => "LGE", _ => "FRI"
        };

        private static Label PlayerLink(Player p, string text, string cls = null)
        {
            var l = Line(text, cls); l.AddToClassList("link"); var pp = p; l.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.Attach(l, pp); return l;
        }

        // ---------- NEXT MATCH ----------
        private VisualElement NextMatchWidget(float grow)
        {
            var w = Widget("NEXT MATCH", out var body, grow);
            var next = NextMatch();
            if (next == null) { body.Add(Line("No fixtures", "muted")); return w; }
            var h = World.GetClub(next.HomeClubId); var a = World.GetClub(next.AwayClubId);
            var opp = h.Id == MyClub.Id ? a : h;
            int days = (next.Date - World.Calendar.Today).Days;
            var table = LeagueTable.Compute(World, MyClub.Id, LeagueClubs, LeagueMatches);
            string Pos(int id) { var r = table.FirstOrDefault(x => x.ClubId == id); return r == null ? "—" : Ordinal(r.Rank); }
            // FM düzeni: solda ev sahibi, sağda deplasman amblemi (büyük); ortada tarih, "Ev v Deplasman", sıralar, turnuva, stad ve kapasite; altta MANAGER ve PREVIOUS MEETINGS
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 2;
            var lb = ClubLogos.Badge(h, 104, 30); lb.style.marginRight = 14; lb.style.flexShrink = 0; row.Add(lb);
            var mid = new VisualElement(); mid.style.flexGrow = 1; mid.style.flexBasis = 0; mid.style.alignItems = Align.Center;
            mid.Add(NmLine($"{next.Date.ToString("dddd d MMMM yyyy", Ui)}  ·  {(next.IsLeague ? "15:00" : "20:00")}  ({(days == 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days")})", "nm-date"));
            mid.Add(NmRule());
            { var tl = new VisualElement(); tl.AddToClassList("row"); tl.style.alignItems = Align.Center; tl.style.justifyContent = Justify.Center;
              var hl = NmLine(h.DisplayName, "nm-title"); hl.AddToClassList("link"); var hc = h; hl.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(hc)); tl.Add(hl);
              { var vl = NmLine("v", "nm-title"); vl.style.marginLeft = 12; vl.style.marginRight = 12; tl.Add(vl); }   // boşluk metinle değil kenar payıyla: UI Toolkit sondaki boşlukları yutuyordu
              var al = NmLine(a.DisplayName, "nm-title"); al.AddToClassList("link"); var ac = a; al.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(ac)); tl.Add(al);
              mid.Add(tl); }
            bool friendly = next.Competition == CompetitionKind.Friendly;
            mid.Add(NmLine(next.IsLeague ? $"{Pos(h.Id)} vs {Pos(a.Id)}" : friendly ? (h.Id == MyClub.Id ? "Home friendly" : "Away friendly") : EuroCompetition.MatchLabel(next), "nm-sub"));
            mid.Add(CompLogos.Prefix(next.Competition, NmLine(next.IsLeague ? $"{EuroCompetition.KindName(next.Competition)} · Matchday {next.Round}" : friendly ? "Friendly" : EuroCompetition.KindName(next.Competition), "nm-sub"), 18, Justify.Center));   // yarışmanın logosu adın solunda
            bool neutral = DomesticCup.IsNeutral(next);   // FA Cup yarı final / final: Wembley (tarafsız)
            int cap = neutral ? DomesticCup.NeutralCapacity : h.Stadium?.Capacity ?? 0;
            mid.Add(NmLine($"⌂ {(neutral ? DomesticCup.NeutralVenue + " (neutral)" : string.IsNullOrEmpty(h.StadiumName) ? h.Name + " Arena" : h.StadiumName)}  ·  capacity {cap:N0}" + (next.Attendance > 0 ? $"  ·  attendance {next.Attendance:N0}" : ""), "nm-sub"));
            mid.Add(NmRule());
            var foot = new VisualElement(); foot.AddToClassList("row"); foot.style.alignSelf = Align.Stretch; foot.style.marginTop = 2;
            var mgr = new VisualElement(); mgr.style.flexGrow = 1; mgr.style.flexBasis = 0; mgr.style.alignItems = Align.Center;
            mgr.Add(NmLine("MANAGER", "nm-head")); mgr.Add(NmLine(string.IsNullOrEmpty(opp.ManagerName) ? "—" : opp.ManagerName, "nm-sub"));
            var prev = new VisualElement(); prev.style.flexGrow = 1; prev.style.flexBasis = 0; prev.style.alignItems = Align.Center;
            prev.Add(NmLine("PREVIOUS MEETINGS", "nm-head"));
            // Önceki karşılaşmalar (bu oyunda, bütün yarışmalar): son beşi eskiden yeniye G/B/M kutucuğu; ipucunda tarih, yarışma ve skor
            var meet = World.MatchesOf(MyClub.Id).Where(m => m.Played && (m.HomeClubId == opp.Id || m.AwayClubId == opp.Id)).OrderBy(m => m.Date).ToList();
            if (meet.Count == 0) prev.Add(NmLine("None", "nm-sub"));
            else
            {
                var chips = new VisualElement(); chips.AddToClassList("row"); chips.style.justifyContent = Justify.Center; chips.style.marginTop = 2;
                foreach (var m in meet.Skip(Math.Max(0, meet.Count - 5)))
                {
                    var (gf, ga, r) = ResultOf(m);
                    var chip = new Label(r.ToString()); chip.AddToClassList("form-chip"); chip.AddToClassList(r == 'W' ? "w" : r == 'D' ? "d" : "l");
                    chip.tooltip = $"{m.Date.ToString("d MMM yyyy", Ui)} · {EuroCompetition.KindName(m.Competition)} · {(m.HomeClubId == MyClub.Id ? "H" : "A")} {gf}-{ga}"; chips.Add(chip);
                }
                prev.Add(chips);
            }
            foot.Add(mgr); foot.Add(prev);
            mid.Add(foot);
            row.Add(mid);
            var rb = ClubLogos.Badge(a, 104, 30); rb.style.marginLeft = 14; rb.style.flexShrink = 0; row.Add(rb);
            body.Add(row);
            return w;
        }

        internal static Label NmLine(string text, string cls) { var l = new Label(text); l.AddToClassList("nm-line"); l.AddToClassList(cls); return l; }
        private static VisualElement NmRule() { var r = new VisualElement(); r.AddToClassList("nm-rule"); return r; }

        // ---------- TEAM NEWS ----------
        /// <summary>İki takımın haberleri (önce kendi kulübüm, sonra rakip — FM gibi): sakat oyuncu "out" (görünen iyileşme aralığı maç gününü geçiyor) ya da "doubtful" (aralık maç gününe
        /// değiyor), cezalı oyuncu "suspended"; iyileşmesi maçtan önce kesin olan yazılmaz. Satırın sonunda durum işareti (kırmızı / kehribar artı, kırmızı S). Ad tıklanınca oyuncu sayfası.</summary>
        private VisualElement TeamNewsWidget()
        {
            var w = Widget("TEAM NEWS", out var body, 1f);
            var next = NextMatch();
            int toMatch = next == null ? 0 : Math.Max(0, (next.Date.Date - World.Calendar.Today.Date).Days);
            var clubs = new List<Club> { MyClub };
            if (next != null) clubs.Add(World.GetClub(next.HomeClubId == MyClub.Id ? next.AwayClubId : next.HomeClubId));
            foreach (var c in clubs)
            {
                var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginTop = c == MyClub ? 0 : 10; head.style.marginBottom = 4;
                var bd = ClubLogos.Badge(c, 18, 7); bd.style.marginRight = 6; head.Add(bd);
                var ht = Line($"{c.DisplayName.ToUpperInvariant()} TEAM NEWS", "hn-head"); head.Add(ht);
                body.Add(head);
                var items = new List<(int order, Player p, string text, Color col, string mark)>();
                foreach (var p in World.PlayersOf(c))
                {
                    if (p.Injury != null)
                    {
                        var (low, high) = Injuries.Range(p.Injury, World.Calendar.Today);
                        if (high <= toMatch) continue;   // maçtan önce iyileşir
                        bool doubt = low <= toMatch;
                        string what = string.IsNullOrEmpty(p.Injury.Name) ? Injuries.Label(p.Injury, World.Calendar.Today) : $"{p.Injury.Name}, {Injuries.Label(p.Injury, World.Calendar.Today)}";
                        items.Add((doubt ? 1 : 0, p, $"{p.Name} {(doubt ? "doubtful" : "out")} ({what})", doubt ? ColDraw : ColLoss, "+"));
                    }
                    // ceza sıradaki maçın yarışma grubunda sayılır (Suspension: yurt içi / Avrupa); maç yoksa bütün cezalar
                    int ban = next != null ? p.BanFor(next.Competition) : 0;
                    if (ban > 0) items.Add((2, p, $"{p.Name} suspended ({ban} match{(ban == 1 ? "" : "es")})", ColLoss, "S"));
                    else if (next == null && p.Suspended) items.Add((2, p, $"{p.Name} suspended ({Suspension.Text(p)})", ColLoss, "S"));
                }
                if (items.Count == 0) { body.Add(Line("No team news", "muted")); continue; }
                foreach (var it in items.OrderBy(x => x.order).ThenBy(x => x.p.Name).Take(6))
                {
                    var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("hn-row");
                    var l = PlayerLink(it.p, it.text, "hn-text"); r.Add(l);
                    var mk = new Label(it.mark); mk.AddToClassList("hn-mark"); mk.style.backgroundColor = it.col; r.Add(mk);
                    body.Add(r);
                }
                if (items.Count > 6) body.Add(Line($"+{items.Count - 6} more", "muted"));
            }
            return w;
        }

        // ---------- FIXTURES ----------
        /// <summary>Son iki sonuç + sıradaki beş maç (bütün yarışmalar): tarih · H/A · amblem ve rakip (tıklanır) · sonuç noktası (yeşil galibiyet, sarı beraberlik, kırmızı mağlubiyet) ·
        /// skor (bizim golümüz önce) ya da yarışma kodu (PRM, CHA, FA, UCL, UEL, FRI).</summary>
        private VisualElement FixturesWidget()
        {
            var w = LinkWidget($"{MyClub.DisplayName.ToUpperInvariant()} FIXTURES", out var body, 1f, "schedule");
            var all = ShownMatches.ToList();
            var recent = all.Where(m => m.Played).TakeLast(2).ToList();
            var upcoming = all.Where(m => !m.Played).Take(7 - recent.Count).ToList();
            if (recent.Count == 0 && upcoming.Count == 0) { body.Add(Line("No fixtures", "muted")); return w; }
            foreach (var m in recent.Concat(upcoming))
            {
                bool home = m.HomeClubId == MyClub.Id;
                var opp = World.GetClub(home ? m.AwayClubId : m.HomeClubId);
                var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("hf-row");
                var d = Line(m.Date.ToString("dd/MM", Ui), "hf-date"); r.Add(d);
                var ha = Line(home ? "H" : "A", "hf-ha"); r.Add(ha);
                var nl = ClubLogos.NameWithLogo(opp, opp?.DisplayName ?? "?", 20, false, "hf-opp"); var oc = opp; nl.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(oc)); nl.AddToClassList("hf-oppbox"); r.Add(nl);
                var dotBox = new VisualElement(); dotBox.AddToClassList("hf-dot");
                string right;
                if (m.Played) { var (gf, ga, res) = ResultOf(m); dotBox.Add(Dot(ResColor(res))); right = $"{gf} - {ga}"; }
                else right = CompCode(m.Competition);
                r.Add(dotBox);
                var hl = m.Played ? null : CompLogos.Icon(m.Competition, 18);   // oynanmamış maç: yarışmanın logosu (logosuz yarışmada kısaltma — CHA, LGE, FRI)
                if (hl != null) { var hb = new VisualElement(); hb.AddToClassList("hf-comp-logo"); hb.Add(hl); r.Add(hb); }
                else { var rl = Line(right, m.Played ? "hf-res" : "hf-comp"); r.Add(rl); }
                r.tooltip = $"{m.Date.ToString("dddd d MMMM", Ui)} · {EuroCompetition.KindName(m.Competition)}";
                body.Add(r);
            }
            return w;
        }

        // ---------- LEAGUE TABLE ----------
        /// <summary>Lig tablosu: üstte sıra grafiği (League Positions — her oynanmış haftanın sonundaki sıra; 1 üstte, sonuncu altta; yanındaki küçük ▶ ya da grafiğin kendisi büyük grafiği açar:
        /// LeaguePositionsWindow — kulüpleri seçip karşılaştırma), altında dar tablo (POS · TEAM · P · GD · PTS),
        /// bütün takımlar (kaydırmasız; satır yüksekliği sabit, widget içeriği kadar uzar).</summary>
        private VisualElement LeagueTableWidget()
        {
            var w = LinkWidget("LEAGUE TABLE", out var body, 1f, "competitions"); CompLogos.WidgetIcon(w, LeagueKind);   // başlıkta ligin logosu (Championship'te nokta)
            var clubs = LeagueClubs.ToList(); var matches = LeagueMatches.ToList();
            var played = matches.Where(m => m.Played).ToList();
            int maxRound = played.Count == 0 ? 0 : played.Max(m => m.Round);
            var pos = new List<int>();
            for (int r = 1; r <= maxRound; r++)
            {
                var upTo = played.Where(m => m.Round <= r).ToList();
                if (!upTo.Any(m => m.HomeClubId == MyClub.Id || m.AwayClubId == MyClub.Id)) continue;
                pos.Add(LeagueTable.Compute(World, MyClub.Id, clubs, upTo).First(x => x.Mine).Rank);
            }
            void OpenBig() => LeaguePositionsWindow.Show(World, MyClub.Id, EuroCompetition.KindName(LeagueKind), clubs, matches);   // büyük grafik: kulüpleri seçip karşılaştırma
            var sub = new VisualElement(); sub.AddToClassList("row"); sub.style.alignItems = Align.Center;
            sub.Add(Line("League Positions", "hl-sub"));
            var big = new Button(OpenBig) { text = "", tooltip = "Compare league positions" }; big.AddToClassList("hl-expand"); sub.Add(big);
            var tri = new VisualElement { pickingMode = PickingMode.Ignore }; tri.AddToClassList("hl-expand-tri"); tri.style.backgroundImage = new StyleBackground(TacticsPage.ArrowTexture()); big.Add(tri);   // çizilmiş üçgen (yazı tipindeki ▶ glifi büyütülse de küçük kalıyordu): aşağı üçgen dokusu sağa döndürülür
            body.Add(sub);
            var chart = PositionChart(pos, clubs.Count, Math.Max(maxRound, matches.Count == 0 ? 38 : matches.Max(m => m.Round)));
            chart.AddToClassList("link"); chart.RegisterCallback<ClickEvent>(_ => OpenBig()); body.Add(chart);
            body.Add(LeagueTable.Build(World, MyClub.Id, true, clubs, matches, 0));
            return w;
        }

        /// <summary>Sıra grafiği (Painter2D): yatay eksen haftalar (sezonun tamamı), dikey eksen sıra (1 üstte); çizgi + noktalar, sonuncu nokta büyük; ızgara 1 · orta · son.</summary>
        private static VisualElement PositionChart(List<int> pos, int clubs, int rounds)
        {
            var c = new VisualElement(); c.AddToClassList("hl-chart");
            var last = new Label(pos.Count == 0 ? "—" : Ordinal(pos[pos.Count - 1])); last.AddToClassList("hl-chart-now"); c.Add(last);
            c.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rect = ctx.visualElement.contentRect;
                float L = 6, R = rect.width - 44, T = 6, B = rect.height - 6;
                float X(int i) => L + (R - L) * (rounds <= 1 ? 0 : i / (float)(rounds - 1));
                float Y(int r) => T + (B - T) * (clubs <= 1 ? 0 : (r - 1) / (float)(clubs - 1));
                p.lineWidth = 1f; p.strokeColor = new Color(1, 1, 1, 0.08f);
                foreach (int g in new[] { 1, (clubs + 1) / 2, clubs }) { p.BeginPath(); p.MoveTo(new Vector2(L, Y(g))); p.LineTo(new Vector2(R, Y(g))); p.Stroke(); }
                if (pos.Count == 0) return;
                var col = new Color(0.55f, 0.62f, 0.95f);
                p.strokeColor = col; p.lineWidth = 1.6f; p.lineJoin = LineJoin.Round;
                p.BeginPath(); for (int i = 0; i < pos.Count; i++) { var pt = new Vector2(X(i), Y(pos[i])); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); } p.Stroke();
                p.fillColor = col;
                for (int i = 0; i < pos.Count; i++) { p.BeginPath(); p.Arc(new Vector2(X(i), Y(pos[i])), i == pos.Count - 1 ? 3.5f : 1.6f, 0f, 360f); p.Fill(); }
            };
            return c;
        }

        // ---------- PLAYER STATS ----------
        /// <summary>Kulübümün lig sezonu ilkleri (yarışma istatistiği, her maç sonunda yazılır): TOP GOALSCORER · HIGHEST AVERAGE RATING (en az 3 puanlanmış maç) · MOST ASSISTS ·
        /// MOST PLAYER OF THE MATCH AWARDS · MOST CLEAN SHEETS · MOST YELLOW CARDS. Eşitlikte adlar birlikte ("A and B"); ad tıklanınca oyuncu sayfası.</summary>
        private VisualElement PlayerStatsWidget()
        {
            var w = LinkWidget("PLAYER STATS", out var body, 1f, "squad");
            var squad = World.PlayersOf(MyClub).Concat(World.YouthOf(MyClub)).ToList();
            if (squad.Count == 0) { body.Add(Line("Squad is empty (draft pending)", "muted")); return w; }
            int comp = (int)LeagueKind;
            void Entry(string title, Func<CompStats, double> f, Func<double, string> fmt, int minRated = 0)
            {
                double best = 0; var top = new List<Player>();
                foreach (var p in squad)
                {
                    var cs = p.StatsIn(comp); if (cs == null || cs.Rated < minRated) continue;
                    double v = f(cs); if (v <= 0) continue;
                    if (v > best + 1e-9) { best = v; top.Clear(); top.Add(p); } else if (Math.Abs(v - best) < 1e-9) top.Add(p);
                }
                var box = new VisualElement(); box.AddToClassList("hs-item");
                box.Add(Line(title, "hs-title"));
                if (top.Count == 0) { box.Add(Line("—", "muted")); body.Add(box); return; }
                var names = new VisualElement(); names.AddToClassList("row"); names.style.flexWrap = Wrap.Wrap;
                for (int i = 0; i < Math.Min(2, top.Count); i++)
                {
                    if (i > 0) names.Add(Line("and", "hs-and"));
                    names.Add(PlayerLink(top[i], top[i].Name, "hs-name"));
                }
                if (top.Count > 2) names.Add(Line($"+{top.Count - 2} more", "hs-and"));
                box.Add(names);
                box.Add(Line(fmt(best), "hs-value"));
                body.Add(box);
            }
            string N(double v, string one, string many) { int n = (int)Math.Round(v); return $"{n} {(n == 1 ? one : many)}"; }
            Entry("TOP GOALSCORER", c => c.Goals, v => N(v, "goal", "goals"));
            Entry("HIGHEST AVERAGE RATING", c => c.AvgRating, v => v.ToString("0.00", Ui), 3);
            Entry("MOST ASSISTS", c => c.Assists, v => N(v, "assist", "assists"));
            Entry("MOST PLAYER OF THE MATCH AWARDS", c => c.MotM, v => N(v, "award", "awards"));
            Entry("MOST CLEAN SHEETS", c => c.CleanSheets, v => N(v, "clean sheet", "clean sheets"));
            Entry("MOST YELLOW CARDS", c => c.Yellows, v => N(v, "yellow card", "yellow cards"));
            return w;
        }

        // ---------- TEAM STATS ----------
        /// <summary>Lig sezonu takım istatistikleri ve ligdeki yeri ("53 · 3rd best", "42 · 7th worst"): atılan gol (çok iyi), yenilen gol (az iyi), ev maçı seyirci ortalaması (çok iyi).
        /// Kartlar yok (gereksiz bulundu). Sıra ligin ilk yarısındaysa "best", değilse sondan sayılarak "worst".</summary>
        private VisualElement TeamStatsWidget()
        {
            var w = Widget("TEAM STATS", out var body, 1f);
            var clubs = LeagueClubs.ToList(); var matches = LeagueMatches.Where(m => m.Played).ToList();
            var rows = LeagueTable.Compute(World, MyClub.Id, clubs, matches);
            var me = rows.First(r => r.Mine);
            var head = Line(EuroCompetition.KindName(LeagueKind), "hs-name"); head.tooltip = $"{me.P} {(me.P == 1 ? "match" : "matches")} played";   // oynanan maç sayısı ipucunda: ayrı satır sütunu taşırıp sayfayı kaydırıyordu
            { var hrow = CompLogos.Prefix(LeagueKind, head, 16); hrow.style.marginBottom = 6; body.Add(hrow); }   // ligin logosu adın solunda
            Dictionary<int, double> Per(Func<Club, double> f) => clubs.ToDictionary(c => c.Id, f);
            double Att(Club c) { var hm = matches.Where(m => m.HomeClubId == c.Id && m.Attendance > 0).ToList(); return hm.Count == 0 ? 0 : hm.Average(m => (double)m.Attendance); }
            void Stat(string title, Dictionary<int, double> vals, bool moreIsBetter, Func<double, string> fmt)
            {
                double mine = vals[MyClub.Id];
                int better = vals.Values.Count(v => moreIsBetter ? v > mine : v < mine);   // benden iyi olanlar
                int rank = better + 1, n = vals.Count;
                string where = rank <= (n + 1) / 2 ? $"{Ordinal(rank)} best" : $"{Ordinal(n - vals.Values.Count(v => moreIsBetter ? v >= mine : v <= mine) + 1)} worst";
                var r = new VisualElement(); r.AddToClassList("hs-item");
                r.Add(Line(title, "hs-title"));
                r.Add(Line(me.P == 0 ? "—" : $"{fmt(mine)}  ·  {where}", "hs-name"));
                body.Add(r);
            }
            Stat("GOALS SCORED", Per(c => rows.First(x => x.ClubId == c.Id).GF), true, v => v.ToString("0", Ui));
            Stat("GOALS CONCEDED", Per(c => rows.First(x => x.ClubId == c.Id).GA), false, v => v.ToString("0", Ui));
            Stat("AVERAGE ATTENDANCE", Per(Att), true, v => v.ToString("N0", Ui));
            return w;
        }

        // ---------- COMPETITIONS ----------
        /// <summary>Kulübün bu sezonki yarışmaları, birer satır: lig (sıra · puan, son beş maç kutucukları), Avrupa kupası (lig evresi sırası ya da eleme turu ve rakip; elendiyse
        /// tur ve eleyen; şampiyonluk), FA Cup ve Carabao Cup (tur ve sıradaki rakip, elendiyse tur ve eleyen; Carabao Cup'a girmeden önce girdiği tur), Community Shield (oynayan kulüpte: rakip ve gün,
        /// sonra sonuç). Başlık tıklanınca Competitions sayfası.</summary>
        private VisualElement CompetitionsWidget()
        {
            var w = LinkWidget("COMPETITIONS", out var body, 1f, "competitions");
            void Item(CompetitionKind kind, string title, string status, VisualElement extra = null)
            {
                var r = new VisualElement(); r.AddToClassList("hs-item");
                var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center;
                var t = Line(title, "hs-title"); var tt = CompLogos.Prefix(kind, t, 16); tt.style.flexGrow = 1; top.Add(tt); if (extra != null) top.Add(extra);   // yarışmanın logosu adın solunda
                r.Add(top); r.Add(Line(status, "hs-name")); body.Add(r);
            }
            // Lig
            {
                var rows = LeagueTable.Compute(World, MyClub.Id, LeagueClubs, LeagueMatches);
                var me = rows.First(r => r.Mine);
                var form = new VisualElement(); form.AddToClassList("row");
                var lg = LeagueMatches.Where(m => m.Played && (m.HomeClubId == MyClub.Id || m.AwayClubId == MyClub.Id)).OrderBy(m => m.Date).ToList();
                foreach (var m in lg.Skip(Math.Max(0, lg.Count - 5))) { var (_, _, r) = ResultOf(m); var chip = new Label(r.ToString()); chip.AddToClassList("form-chip"); chip.AddToClassList(r == 'W' ? "w" : r == 'D' ? "d" : "l"); form.Add(chip); }
                Item(LeagueKind, EuroCompetition.KindName(LeagueKind).ToUpperInvariant(), me.P == 0 ? "Season not started" : $"{Ordinal(me.Rank)}  ·  {me.Pts} pts  ·  {me.W}W {me.D}D {me.L}L", form);
            }
            // Avrupa
            var euro = World.EuroCompetitions.FirstOrDefault(c => c.Has(MyClub.Id));
            if (euro != null)
            {
                string st;
                Tie lost = null; KnockoutRound lostIn = null;
                foreach (var rd in euro.Rounds) { var t = rd.Ties.FirstOrDefault(x => x.LowId == MyClub.Id || x.HighId == MyClub.Id); if (t != null && t.Decided && t.WinnerId != MyClub.Id) { lost = t; lostIn = rd; } }
                if (euro.Stage == EuroStage.Finished && euro.WinnerId == MyClub.Id) st = "Winners!";
                else if (lost != null) st = $"Out in the {lostIn.Name.ToLowerInvariant()} — {World.GetClub(lost.WinnerId.Value)?.DisplayName} ({lost.Aggregate}{(lost.PenaltyWinnerId.HasValue ? ", pens" : "")})";
                else if (euro.Stage == EuroStage.LeaguePhase) st = euro.LeagueMatchdaysPlayed == 0 ? "League phase · not started" : $"League phase  ·  {Ordinal(euro.RankOf(MyClub.Id))} after {euro.LeagueMatchdaysPlayed} of 8";
                else
                {
                    var t = euro.CurrentRound?.Ties.FirstOrDefault(x => x.LowId == MyClub.Id || x.HighId == MyClub.Id);
                    if (t == null) st = euro.Rounds.Count == 0 ? "League phase complete" : $"Out after the league phase ({Ordinal(euro.RankOf(MyClub.Id))})";
                    else { var opp = World.GetClub(t.LowId == MyClub.Id ? t.HighId : t.LowId); st = $"{euro.CurrentRound.Name}  ·  v {opp?.DisplayName}" + (t.First.Played ? $" ({t.Aggregate})" : $" · {t.First.Date.ToString("d MMM", Ui)}"); }
                }
                Item(euro.Kind, euro.Name.ToUpperInvariant(), st);
            }
            // FA Cup
            var cup = World.FaCup;
            if (cup != null && cup.Has(MyClub.Id))
            {
                string st; var ko = cup.KnockedOut(MyClub.Id);
                if (cup.Stage == CupStage.Finished && cup.WinnerId == MyClub.Id) st = "Winners!";
                else if (ko != null) st = $"Out in the {ko.Value.round.Name.ToLowerInvariant()} — {World.GetClub(ko.Value.tie.WinnerId.Value)?.DisplayName} ({ko.Value.tie.Aggregate}{(ko.Value.tie.PenaltyWinnerId.HasValue ? ", pens" : "")})";
                else
                {
                    var t = cup.CurrentRound?.Ties.FirstOrDefault(x => x.LowId == MyClub.Id || x.HighId == MyClub.Id);
                    if (t == null) st = cup.CurrentRound?.Name ?? "—";
                    else { var opp = World.GetClub(t.LowId == MyClub.Id ? t.HighId : t.LowId); st = $"{cup.CurrentRound.Name}  ·  {(t.LowId == MyClub.Id ? "v" : "at")} {opp?.DisplayName}" + (t.First.Played ? $" ({t.Aggregate})" : $" · {t.First.Date.ToString("d MMM", Ui)}"); }
                }
                Item(CompetitionKind.FaCup, "FA CUP", st);
            }
            // Carabao Cup
            var lc = World.LeagueCup;
            if (lc != null && lc.Has(MyClub.Id))
            {
                string st; var ko = lc.KnockedOut(MyClub.Id); var t = lc.TieOf(lc.CurrentRound, MyClub.Id);
                if (lc.Stage == LeagueCupStage.Finished && lc.WinnerId == MyClub.Id) st = "Winners!";
                else if (ko != null) st = $"Out in the {ko.Value.round.Name.ToLowerInvariant()} — {World.GetClub(ko.Value.tie.WinnerId.Value)?.DisplayName} ({ko.Value.tie.Aggregate}{(ko.Value.tie.PenaltyWinnerId.HasValue ? ", pens" : "")})";
                else if (t != null)
                {
                    var opp = World.GetClub(t.LowId == MyClub.Id ? t.HighId : t.LowId); var next = t.First.Played && t.Second != null && !t.Second.Played ? t.Second : t.First;
                    st = $"{lc.CurrentRound.Name}  ·  {(t.LowId == MyClub.Id || LeagueCup.IsNeutral(next) ? "v" : "at")} {opp?.DisplayName}" + (t.Complete ? $" ({t.Aggregate})" : $" · {next.Date.ToString("d MMM", Ui)}");
                }
                else if ((int)lc.Stage < (int)lc.EntersAt(MyClub.Id)) st = $"Enters in the {LeagueCup.StageName(lc.EntersAt(MyClub.Id)).ToLowerInvariant()}  ·  {lc.DateOf(lc.EntersAt(MyClub.Id)).ToString("d MMM", Ui)}";
                else st = lc.CurrentRound?.Name ?? "—";
                Item(CompetitionKind.LeagueCup, LeagueCup.DefaultName.ToUpperInvariant(), st);
            }
            // Community Shield (yalnız oynayan kulüpte)
            var sh = World.CommunityShield;
            if (sh != null && sh.Has(MyClub.Id))
            {
                var m = sh.Tie.First; var opp = World.GetClub(sh.Tie.LowId == MyClub.Id ? sh.Tie.HighId : sh.Tie.LowId);
                string st = !sh.Finished ? $"v {opp?.DisplayName}  ·  Wembley  ·  {m.Date.ToString("d MMM", Ui)}"
                    : sh.WinnerId == MyClub.Id ? $"Winners!  ·  v {opp?.DisplayName} ({sh.Tie.GoalsOf(MyClub.Id)}-{sh.Tie.GoalsOf(opp?.Id ?? -1)}{(sh.Tie.PenaltyWinnerId.HasValue ? ", pens" : "")})"
                    : $"Lost to {opp?.DisplayName} ({sh.Tie.GoalsOf(MyClub.Id)}-{sh.Tie.GoalsOf(opp?.Id ?? -1)}{(sh.Tie.PenaltyWinnerId.HasValue ? ", pens" : "")})";
                Item(CompetitionKind.CommunityShield, CommunityShield.DefaultName.ToUpperInvariant(), st);
            }
            return w;
        }

        // ---------- SQUAD STATUS ----------
        /// <summary>Kadronun durumu: takım morali (ortalama moral puanının kademesi), kadro sayısı (A takımı + U21), sakat ve cezalı, ortalama kondisyon ve maç formu (A takımı),
        /// oynama süresinden mutsuz olanlar ve sözleşmesi bu sezon biten oyuncular (ilk üçü adıyla, tıklanır). Başlık tıklanınca Squad sayfası.</summary>
        private VisualElement SquadStatusWidget()
        {
            var w = LinkWidget("SQUAD STATUS", out var body, 1f, "squad");
            var squad = World.PlayersOf(MyClub).ToList(); var youth = World.YouthOf(MyClub).ToList();
            if (squad.Count == 0) { body.Add(Line("Squad is empty (draft pending)", "muted")); return w; }
            var morale = SuperLig.Core.Sim.MoraleModel.Of((int)Math.Round(squad.Average(p => p.MoralePts)));
            body.Add(KeyValue("Team morale", MoraleText(morale)));
            body.Add(KeyValue("Squad", $"{squad.Count} first team · {youth.Count} U21"));
            body.Add(KeyValue("Injured · suspended", $"{squad.Count(p => p.Injured)} · {squad.Count(p => p.Suspended)}"));
            body.Add(KeyValue("Average condition", $"{squad.Average(p => p.Condition):0}%"));
            body.Add(KeyValue("Average match sharpness", $"{squad.Average(p => p.Sharpness):0}%"));
            void Names(string title, List<Player> ps)
            {
                body.Add(Line($"{title}: {ps.Count}", ps.Count == 0 ? "muted" : "hs-sub"));
                if (ps.Count == 0) return;
                var names = new VisualElement(); names.AddToClassList("row"); names.style.flexWrap = Wrap.Wrap;
                foreach (var p in ps.Take(3)) { var l = PlayerLink(p, p.Name, "hs-chip"); names.Add(l); }
                if (ps.Count > 3) names.Add(Line($"+{ps.Count - 3}", "hs-and"));
                body.Add(names);
            }
            Names("Unhappy with playing time", squad.Where(p => p.PlayingTimeHappiness <= Happiness.Concerned).OrderBy(p => p.PlayingTimeHappiness).ToList());
            var upset = squad.Where(p => p.ListUpset).OrderByDescending(p => p.ListUpsetDrop).ToList();   // listeye konduğu için küskün (moral tavanı sürüyor): yalnız varsa yazılır
            if (upset.Count > 0) Names("Upset at being listed", upset);
            var benchUpset = squad.Where(p => p.PlayUpset).OrderByDescending(p => p.PlayUpsetDrop).ToList();   // oynatılmadığı için küskün (moral tavanı; yalnız oynadıkça geçer)
            if (benchUpset.Count > 0) Names("Upset about lack of games", benchUpset);
            var promised = squad.Where(p => p.Promised).OrderBy(p => p.PromiseLeft - p.PromiseNeed).ToList();   // söz verilenler: payı en dar olan önce
            if (promised.Count > 0) Names("Promised more games", promised);
            var regUpset = squad.Where(p => p.RegUpset).OrderByDescending(p => p.RegUpsetDrop).ToList();   // kayıt listesine alınmadığı için küskün (moral tavanı; haftalar içinde söner)
            if (regUpset.Count > 0) Names("Upset at being left off the squad list", regUpset);
            var regPromised = squad.Where(p => p.RegPromised).OrderBy(p => p.Name).ToList();   // sıradaki pencerede kayıt sözü verilenler
            if (regPromised.Count > 0) Names("Promised a place on the squad list", regPromised);
            int seasonEnd = World.Settings.SeasonStart.Year + World.Calendar.Season;   // sezonun bittiği Haziran
            Names("Contracts expiring in June", squad.Where(p => p.ContractUntil > 0 && p.ContractUntil <= seasonEnd).OrderByDescending(p => p.Wage).ToList());
            return w;
        }

        private static string MoraleText(Morale m) => m switch
        {
            Morale.Superb => "Superb", Morale.VeryGood => "Very Good", Morale.Good => "Good", Morale.Okay => "Okay", Morale.Poor => "Poor", _ => "Very Poor"
        };

        // ---------- MANAGER RANKING ----------
        /// <summary>İnsan menajerlerin başarı sıralaması (Sim.ManagerRanking — kayıtta tutulmaz; sayfa her çizildiğinde dünyanın o anki durumundan hesaplanır, bu yüzden her maçtan sonra günceldir):
        /// POS · MANAGER (kulüp amblemi + menajer adı, yanında soluk kısa kulüp adı) · PL (Premier League sırasının puanı; küme düşme hattında eksi, kırmızı) · TP (team points: menajerler arası lig puanı farkı) ·
        /// EUR (Avrupa kupası) · CUP (FA Cup) · PTS (toplam, kalın). Üçüncü sütunun en üstünde durur (TEAM NEWS'ün üstünde). Sıfırlar soluk, kendi satırım mor. Satır tıklanınca o menajerin kulübü açılır; hücre ipucu puanın nereden geldiğini söyler.
        /// Başlıktaki "›" grafiği açar (ManagerRankingWindow): beş menajerin sezon sezon birikimli toplam puanı.</summary>
        private VisualElement ManagerRankingWidget()
        {
            var w = Widget("MANAGER RANKING  ›", out var body, 1f);
            { var t = w.Q<Label>(className: "widget-title"); if (t != null) { t.AddToClassList("link"); t.RegisterCallback<ClickEvent>(_ => ManagerRankingWindow.Show(World, MyClub.Id)); } }   // › : sezon sezon birikimli toplam grafiği
            var rows = ManagerRanking.Compute(World);
            if (rows.Count == 0) { body.Add(Line("—", "muted")); return w; }
            string FinishText(ManagerRanking.Finish f) => f == ManagerRanking.Finish.Winner ? "winners" : f == ManagerRanking.Finish.Final ? "final" : f == ManagerRanking.Finish.SemiFinal ? "semi-finals" : f == ManagerRanking.Finish.QuarterFinal ? "quarter-finals" : null;
            string With(string name, ManagerRanking.Finish f) => FinishText(f) == null ? name : $"{name} · {FinishText(f)}";
            var cols = new Columns();
            void Head(Column c, bool center, string tip)
            {
                c.makeHeader = () => { var l = new Label(); l.AddToClassList("hdr-cell"); if (center) l.AddToClassList("num"); l.tooltip = tip; return l; };
                c.bindHeader = e => ((Label)e).text = c.title;
            }
            void Num(string name, string title, float width, string headTip, Func<ManagerRanking.Row, int> f, Func<ManagerRanking.Row, string> tip, bool total = false)
            {
                // Sütun eni en uzun değere göre (karar: "-100" gibi değerler kesilmeden sığar): rakam başına 9 px + 10 px pay; taban en verilen en
                int maxLen = rows.Count > 0 ? rows.Max(r => f(r).ToString(Ui).Length) : 1;
                var c = new Column { name = name, title = title, width = Math.Max(width, 10 + 9 * maxLen) };
                Head(c, true, headTip);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("num"); if (total) l.AddToClassList("mr-total"); return l; };
                c.bindCell = (e, i) =>
                {
                    var l = (Label)e; var r = rows[i]; int v = f(r);
                    l.text = v.ToString(Ui); l.tooltip = tip(r);
                    l.EnableInClassList("mine", r.ClubId == MyClub.Id); l.EnableInClassList("mr-zero", v == 0 && !total); l.EnableInClassList("mr-neg", v < 0);
                };
                cols.Add(c);
            }
            {
                var c = new Column { name = "pos", title = "POS", width = 34 };
                Head(c, true, null);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("num"); return l; };
                c.bindCell = (e, i) => { var l = (Label)e; l.text = rows[i].Rank.ToString(Ui); l.EnableInClassList("mine", rows[i].ClubId == MyClub.Id); };
                cols.Add(c);
            }
            {
                var c = new Column { name = "manager", title = "MANAGER", width = 126, minWidth = 90, stretchable = true };
                Head(c, false, null);
                c.makeCell = () => { var cell = ClubLogos.TeamCell(); var club = new Label { pickingMode = PickingMode.Ignore }; club.AddToClassList("mr-club"); cell.Add(club); return cell; };
                c.bindCell = (e, i) =>
                {
                    var r = rows[i]; var club = World.GetClub(r.ClubId);
                    ClubLogos.Bind(e, club, string.IsNullOrEmpty(r.Manager) ? LeagueTable.Short(r.Club) : r.Manager);
                    e.Q<Label>(className: "mr-club").text = string.IsNullOrEmpty(r.Manager) ? "" : LeagueTable.Short(r.Club);
                    e.EnableInClassList("mine", r.ClubId == MyClub.Id); e.tooltip = LeagueTable.Short(r.Club);
                };
                cols.Add(c);
            }
            Num("pl", "PL", 38, "Premier League position", r => r.League, r => r.LeaguePos <= 0 ? "Not in the Premier League" : r.LeaguePlayed == 0 ? "Season not started" : $"{Ordinal(r.LeaguePos)} in the Premier League{(r.Relegation ? " · relegation zone" : "")}");
            Num("tp", "TP", 38, "Team points — league points ahead of the managers below", r => r.Gap, r => r.LeaguePos <= 0 ? "Not in the Premier League" : $"{r.LeaguePts} league points");
            Num("eur", "EUR", 38, "European competitions", r => r.Europe, r => r.Euro == null ? "Not in Europe" : With(r.Euro.Name, r.EuroFinish));
            Num("cup", "CUP", 38, "Domestic cups", r => r.Cup, r => With("FA Cup", r.CupFinish) + "\n" + With(LeagueCup.DefaultName, r.LeagueCupFinish) + (r.ShieldWon ? $"\n{CommunityShield.DefaultName} · winners" : ""));
            Num("pts", "PTS", 44, "Total", r => r.Total, r => null, true);
            var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 27, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly, selectionType = SelectionType.Single };
            SquadPage.FixHeader(lv);   // başlık satırı: dikey ortalı, 28 px
            lv.style.height = 27 * rows.Count + 28 + 6; lv.style.flexShrink = 0;
            // Satıra tıklama → o menajerin kulübü (kendi kulübümse Squad). Liste yeniden çizileceği için bir sonraki karede.
            lv.selectionChanged += objs =>
            {
                var r = objs.OfType<ManagerRanking.Row>().FirstOrDefault();
                if (r != null) lv.schedule.Execute(() => UIShell.Instance.OpenClub(World.GetClub(r.ClubId)));
            };
            body.Add(lv);
            return w;
        }

        // ---------- FINANCE & SALARY ----------
        /// <summary>FM'in Finance &amp; Salary widget'ı: ay sonu bakiyelerinin alan grafiği (defterden geriye kurulur — FINANCES › Summary ile aynı), OVERALL BALANCE ve
        /// PROFIT / (LOSS) THIS SEASON (eksi parantezli kırmızı), TRANSFER BUDGET (bonservise harcama sınırı; başlangıcı, kredi), WAGE BILL (A takımı yıllık ve aylık, U21 aylık).</summary>
        private VisualElement FinanceWidget()
        {
            var w = LinkWidget("FINANCE & SALARY", out var body, 1f, "finances");
            var club = MyClub; var today = World.Calendar.Today;
            var ss = World.Settings.SeasonStart; var s0 = new DateTime(ss.Year, ss.Month, 1);
            var first = club.Ledger.Count > 0 ? club.Ledger.Min(e => e.Date) : ss; var f0 = new DateTime(first.Year, first.Month, 1);
            var start = f0 < s0 ? f0 : s0; var m0 = new DateTime(today.Year, today.Month, 1);
            int n = Math.Max(1, (m0.Year - start.Year) * 12 + m0.Month - start.Month + 1), cur = n - 1;
            long[] cash = FinanceInfo.Monthly(club.Ledger, e => e.Cash, start, n);   // kasanın hareketi (tek kasa: bonservis, satış, kredi ve açılış bakiyesi dâhil; aylık işletme payları ve draft satırları girmez)
            long[] bal = new long[n]; bal[cur] = club.Balance; for (int i = cur - 1; i >= 0; i--) bal[i] = bal[i + 1] - cash[i + 1];
            body.Add(BalanceChart(bal, start));
            var seasonFrom = Finance.SeasonStartFor(World, today);
            long seasonNet = FinanceInfo.Sum(club.Ledger, e => FinanceInfo.IsIncome(e.Kind) || FinanceInfo.IsExpense(e.Kind), seasonFrom, seasonFrom.AddYears(1));
            var two = new VisualElement(); two.AddToClassList("row"); two.style.flexShrink = 0; two.style.marginTop = 4;
            two.Add(BigStat("OVERALL BALANCE", club.Balance));
            two.Add(BigStat("PROFIT / (LOSS) THIS SEASON", seasonNet));
            body.Add(two);
            body.Add(Line("TRANSFER BUDGET", "tiny-title"));
            body.Add(Line(Signed(club.TransferBudget), club.TransferBudget < 0 ? "hf-neg" : "hdr-strong"));
            if (club.Budget != null && club.Budget.Allocated) body.Add(Line($"Initial transfer budget {Money.Format(club.Budget.Transfer)}", "muted"));
            body.Add(Line(club.Loan > 0 ? $"Loans {Money.Format(club.Loan)} outstanding · {Money.Format(club.LoanNextPayment())} a month · {club.LoanMonthsLeft()} months left" : "No loan", "muted"));
            long bill = World.PlayersOf(club).Sum(p => p.Wage), youthBill = World.YouthOf(club).Sum(p => p.Wage);
            body.Add(Line("WAGE BILL", "tiny-title"));
            body.Add(Line($"{Money.Format(bill)} p/a", "hdr-strong"));
            body.Add(Line($"{Money.Format(bill / 12)} a month · U21 {Money.Format(youthBill / 12)} a month", "muted"));
            return w;
        }

        private static string Signed(long v) => v < 0 ? $"({Money.Format(-v)})" : Money.Format(v);

        private static VisualElement BigStat(string title, long value)
        {
            var col = new VisualElement(); col.style.flexGrow = 1; col.style.flexBasis = 0;
            col.Add(Line(title, "tiny-title"));
            var v = Line(Signed(value), value < 0 ? "hf-neg" : "hdr-strong"); v.style.fontSize = 15; col.Add(v);
            return col;
        }

        /// <summary>Ay sonu bakiyesi alan grafiği (Painter2D, pembe): sıfır çizgisi, artı alan üstte eksi altta; solda üst ve alt sınır, altta ilk ve son ay.</summary>
        private static VisualElement BalanceChart(long[] vals, DateTime start)
        {
            int n = vals.Length;
            long hi = Math.Max(0, vals.Max()), lo = Math.Min(0, vals.Min());
            if (hi == lo) hi = lo + 1_000_000;
            var box = new VisualElement(); box.AddToClassList("hfin-box");
            var c = new VisualElement(); c.AddToClassList("hfin-chart");
            c.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rect = ctx.visualElement.contentRect;
                float L = 70, R = rect.width - 4, T = 6, B = rect.height - 6;
                float X(int i) => n <= 1 ? (L + R) / 2 : L + (R - L) * i / (n - 1f);
                float Y(long v) => T + (B - T) * (float)((hi - v) / (double)(hi - lo));
                p.lineWidth = 1f; p.strokeColor = new Color(1, 1, 1, 0.3f);
                p.BeginPath(); p.MoveTo(new Vector2(L, Y(0))); p.LineTo(new Vector2(R, Y(0))); p.Stroke();
                p.BeginPath(); p.MoveTo(new Vector2(X(0), Y(0)));
                for (int i = 0; i < n; i++) p.LineTo(new Vector2(X(i), Y(vals[i])));
                p.LineTo(new Vector2(X(n - 1), Y(0))); p.ClosePath();
                p.fillColor = new Color(BalancePink.r, BalancePink.g, BalancePink.b, 0.6f); p.Fill();
                p.BeginPath(); for (int i = 0; i < n; i++) { var pt = new Vector2(X(i), Y(vals[i])); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); }
                p.strokeColor = BalancePink; p.lineWidth = 1.6f; p.Stroke();
            };
            void Axis(string t, bool top) { var l = new Label(t); l.AddToClassList("hfin-axis"); l.style.top = top ? new StyleLength(0f) : new StyleLength(StyleKeyword.Auto); l.style.bottom = top ? new StyleLength(StyleKeyword.Auto) : new StyleLength(0f); c.Add(l); }
            Axis(Signed(hi), true); Axis(Signed(lo), false);
            box.Add(c);
            var months = new VisualElement(); months.AddToClassList("row"); months.AddToClassList("hfin-months");
            months.Add(Line(start.ToString("MMM yy", Ui), "hfin-month")); var sp = new VisualElement(); sp.style.flexGrow = 1; months.Add(sp);
            months.Add(Line(start.AddMonths(n - 1).ToString("MMM yy", Ui), "hfin-month"));
            box.Add(months);
            return box;
        }

        // ---------- TRAINING ----------
        /// <summary>Bu hafta (Pazartesi–Pazar): etkin taktiğin stili, iki sıra seans hücresi (sabah / öğleden sonra, seans renginde — ayarı seçilmemiş Tactical seansı gri; maç günü iki sırayı kaplayan mavi hücre — rakibin
        /// kısa adı; bugünün başlığı turuncu, geçmiş günler soluk; ipucunda seans adı) ve TEAM TRAINING LEVELS — yedi satır (beş alan seviyesi, Tactical = etkin taktiğin birleşik aşinalığı, Match Practice = kadronun maç formu):
        /// bugünkü değer çubuğu, nötr (beyaz; yalnız beş alan) ve 7 gün sonrası (sarı) çizgileri, yön oku (sayı yok; sayılar ipucunda — Training sayfasının TEAM TRAINING kutusuyla aynı). Başlık tıklanınca Training.</summary>
        private VisualElement TrainingWidget()
        {
            var w = LinkWidget("TRAINING", out var body, 1f, "training");
            var club = MyClub; var today = World.Calendar.Today.Date;
            var tac = club.Tactic;
            body.Add(Line("THIS WEEK", "hs-title"));
            body.Add(Line($"TACTICAL STYLE — {tac.StyleName.ToUpperInvariant()}", "hs-name"));
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            var matches = ShownMatches.Where(m => m.Date.Date >= monday && m.Date.Date < monday.AddDays(7)).ToList();
            var grid = new VisualElement(); grid.AddToClassList("row"); grid.AddToClassList("ht-grid");
            for (int d = 0; d < 7; d++)
            {
                var date = monday.AddDays(d); bool past = date < today;
                var col = new VisualElement(); col.AddToClassList("ht-col"); if (past) col.AddToClassList("past");
                var hd = new Label(date.ToString("ddd", Ui)); hd.AddToClassList("ht-day"); if (date == today) hd.AddToClassList("today"); col.Add(hd);
                var m = matches.FirstOrDefault(x => x.Date.Date == date);
                if (m != null)
                {
                    bool home = m.HomeClubId == club.Id; var opp = World.GetClub(home ? m.AwayClubId : m.HomeClubId);
                    var mc = new VisualElement(); mc.AddToClassList("ht-match"); mc.style.backgroundColor = MatchBlue;
                    var b = ClubLogos.Badge(opp, 20, 7); b.style.alignSelf = Align.Center; mc.Add(b);
                    var ml = new Label(home ? "H" : "A"); ml.AddToClassList("ht-match-txt"); mc.Add(ml);
                    mc.tooltip = $"{(home ? "v" : "at")} {opp?.DisplayName} · {EuroCompetition.KindName(m.Competition)}";
                    col.Add(mc);
                }
                else
                {
                    int idx = (date - World.Settings.SeasonStart.Date).Days;
                    var (am, pm) = club.Training.Get(idx, date.DayOfWeek, template: !club.IsHuman);
                    for (int half = 0; half < 2; half++)
                    {
                        var s = half == 0 ? am : pm; bool unset = s == TrainingSession.Tactical && !past && club.IsHuman && !club.Training.PlanComplete(idx, half);   // ayarı seçilmemiş Tactical seansı gri (Training sayfasındaki gibi)
                        var cell = new VisualElement(); cell.AddToClassList("ht-cell"); cell.style.backgroundColor = unset ? TrainingPage.UnsetGrey : TrainingPage.SessionColor(s);
                        cell.tooltip = s == TrainingSession.None ? "Not set" : unset ? "Tactical — select tactic" : TrainingSchedule.Label(s); col.Add(cell);
                    }
                }
                grid.Add(col);
            }
            grid.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage("training"));
            body.Add(grid);
            body.Add(Line("TEAM TRAINING LEVELS", "tiny-title"));
            // Training sayfasındaki TEAM TRAINING kutusuyla aynı yedi satır: çubukta bugünkü seviye, beyaz çizgi nötr (yalnız beş alan), sarı çizgi 7 gün sonrası (kulübün takvimi; maç günü seans yok);
            // Tactical = etkin taktiğin birleşik aşinalığı (GameSession.ProjectFamiliarity), Match Practice = kadronun ortalama maç formu; sağda yalnız ok (▲ yükseliyor · → sabit · ▼ düşüyor, 7 günde ±1'den az sabit), sayılar ipucunda
            var levels = TeamTraining.LevelsOf(club); var lv7 = (double[])levels.Clone(); var coach = StaffEffects.CoachFactors(World, club);   // alan başına antrenör çarpanı (teknik ekip)
            var mdays = new HashSet<DateTime>(ShownMatches.Select(m => m.Date.Date));
            var shDays = new List<(int dayIndex, bool matchDay, int practice)>();
            for (int d = 0; d < 7; d++)
            {
                var date = today.AddDays(d); bool mdx = mdays.Contains(date); int idx = (date - World.Settings.SeasonStart.Date).Days;
                var (am, pm) = mdx ? (TrainingSession.None, TrainingSession.None) : club.Training.Get(idx, date.DayOfWeek, template: !club.IsHuman);
                TeamTraining.DayTick(lv7, am, pm, mdx, TeamTraining.DayFactors(World, club, idx, coach));   // × katılım payı (dinlenen oyuncular)
                shDays.Add((idx, mdx, (am == TrainingSession.MatchPractice ? 1 : 0) + (pm == TrainingSession.MatchPractice ? 1 : 0)));
            }
            double shNow = TeamTraining.SquadSharpness(World, club), sh7 = TeamTraining.ProjectSharpness(World, club, shDays);
            double famNow = club.Familiarity.Of(tac), fam7 = Session.ProjectFamiliarity(club, 7).Of(tac);
            foreach (var ses in TeamTraining.DisplayRows)
            {
                double now, later; string tip;
                if (TeamTraining.AreaOf(ses) is TrainingArea area) { int i = (int)area; now = levels[i]; later = lv7[i]; tip = $"{TeamTraining.Label(area)}: level {(Math.Round(later) > Math.Round(now) ? "rising" : Math.Round(later) < Math.Round(now) ? "falling" : "steady")} with this calendar"; }
                else if (ses == TrainingSession.Tactical) { now = famNow; later = fam7; tip = $"Tactical: active tactic ({club.Familiarity.FormationLabel(tac?.Lineup)} · {tac?.StyleName} · {tac?.MentalityName}) familiarity {TacticFamiliarity.Label(now).ToLowerInvariant()}"; }
                else { now = shNow; later = sh7; tip = $"Match Practice: squad match sharpness {(Math.Round(later) > Math.Round(now) ? "rising" : Math.Round(later) < Math.Round(now) ? "falling" : "steady")}"; }
                now = Math.Max(0, Math.Min(100, now)); later = Math.Max(0, Math.Min(100, later)); double delta = later - now;
                var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("ht-lvl");
                r.Add(Line(TrainingSchedule.Label(ses), "ht-lvl-name"));
                var bar = new VisualElement(); bar.AddToClassList("ht-bar");
                var fill = new VisualElement(); fill.AddToClassList("ht-fill"); fill.style.width = Length.Percent((float)now); fill.style.backgroundColor = TrainingPage.SessionColor(ses); bar.Add(fill);
                if (TeamTraining.AreaOf(ses) is TrainingArea na) { var neutral = new VisualElement(); neutral.AddToClassList("ht-mark"); neutral.AddToClassList("neutral"); neutral.style.left = Length.Percent((float)TeamTraining.Neutral[(int)na]); bar.Add(neutral); }
                var proj = new VisualElement(); proj.AddToClassList("ht-mark"); proj.AddToClassList("proj"); proj.style.left = Length.Percent((float)later); bar.Add(proj);
                r.Add(bar);
                var arrow = Line(delta > 1.0 ? "▲" : delta < -1.0 ? "▼" : "→", "ht-lvl-val");
                arrow.style.color = delta > 1.0 ? ColWin : delta < -1.0 ? ColLoss : Color.white;
                r.tooltip = tip;
                r.Add(arrow);
                body.Add(r);
            }
            return w;
        }

        private static VisualElement KeyValue(string k, string v)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("kv");
            var kl = new Label(k); kl.AddToClassList("wline"); kl.AddToClassList("muted"); kl.style.flexGrow = 1; row.Add(kl);
            var vl = new Label(v); vl.AddToClassList("wline"); vl.style.unityTextAlign = TextAnchor.MiddleRight; row.Add(vl);
            return row;
        }

        private static string Ordinal(int n)
        {
            int m100 = n % 100, m10 = n % 10;
            string suf = (m100 >= 11 && m100 <= 13) ? "th" : m10 == 1 ? "st" : m10 == 2 ? "nd" : m10 == 3 ? "rd" : "th";
            return n + suf;
        }
    }

    /// <summary>Inbox: alt sekme yok. Solda liste, sağda seçili mesaj (bkz. Şema 3).</summary>
    public sealed class InboxPage : Page
    {
        public override string Id => "inbox";
        public override string Title => "Inbox";
        public override string Icon => "✉";
        // Okunan mesaj yerinde kalır: koltuk başına son seçilen mesaj ve görülmüş yanıt bekleyen sorular — sayfa yeniden kurulunca (ağdan komut, gün ilerlemesi, yanıt) seçim ilk mesaja atlamaz;
        // yalnız YENİ gelen yanıt bekleyen soru öne geçer
        private static readonly Dictionary<int, InboxMessage> _lastSel = new Dictionary<int, InboxMessage>();
        private static readonly Dictionary<int, HashSet<InboxMessage>> _seenPending = new Dictionary<int, HashSet<InboxMessage>>();
        // En eski okunmamış mesaj (UIShell: gün ilerleyince yeni mesaj geldiyse — GoToNewMail — ve üst şeritteki MESSAGES ▶▶): sayfa bir kez onu açar
        private static readonly HashSet<int> _focusOldestUnread = new HashSet<int>();
        /// <summary>Bir sonraki kurulumda EN ESKİ OKUNMAMIŞ mesaj seçilir (en eski tarihli; aynı günde önce gelen), okunmuş sayılır ve görünür yere kaydırılır — karar: mesajlar eskiden yeniye, listede aşağıdan
        /// yukarı okunur. Yanıt bekleyen soru da sırası gelince açılır; okunmuş sayılır ama yanıtlanana kadar listede okunmamış görünür (MUST RESPOND).</summary>
        public static void FocusOldestUnread(int seat) => _focusOldestUnread.Add(seat);
        // Draft kapanışı (son personel gönderimi): sayfa bir kez Welcome (kulüp kartlı) mesajını açar — yanıt bekleyen sorular öne geçmez, okunmuş sayılır
        private static readonly HashSet<int> _focusWelcome = new HashSet<int>();
        /// <summary>Bir sonraki kurulumda Welcome mesajı seçilir (kulüp kartı; UIShell draft kapanınca çağırır).</summary>
        public static void FocusWelcome(int seat) => _focusWelcome.Add(seat);
        // Üst şeritteki MUST RESPOND düğmesi (UIShell.OnContinue): sayfa bir kez EN ESKİ TARİHLİ yanıt bekleyen mesajı açar
        private static readonly HashSet<int> _focusOldestPending = new HashSet<int>();
        /// <summary>Bir sonraki kurulumda en eski tarihli yanıt bekleyen mesaj seçilir (aynı günün mesajlarından önce geleni), okunmuş sayılır ve görünür yere kaydırılır; en eski okunmamış mesaj
        /// odağının (FocusOldestUnread) yerine geçer.</summary>
        public static void FocusOldestPending(int seat) => _focusOldestPending.Add(seat);

        // Teklif mesajının paneli (TransferOfferPage gömülü kipi): seçili mesaj için bir örnek — sayfa yeniden kurulunca (yanıt, ağdan komut) aynı örnek kullanılır, taslak ve geçmiş adımı korunur
        private TransferOfferPage _offer; private InboxMessage _offerMsg;

        /// <summary>Teklif mesajı mı (transfer ya da kiralık: bana gelen teklif sorusu ya da teklif bağlantılı yanıt — karşı teklif, kabul, ret, çekilme, kurul engeli): öyleyse mesajın altında
        /// açılacak teklif paneli (alıcı bensem oyuncu için güncel teklifim, satıcı bensem o teklif), değilse null.</summary>
        private TransferOfferPage OfferPanel(InboxMessage m)
        {
            if (m == null) return null;
            if (ReferenceEquals(m, _offerMsg)) return _offer;
            static int KeyId(string key, string prefix) => key != null && key.StartsWith(prefix) && int.TryParse(key.Substring(prefix.Length), out int v) ? v : 0;
            var my = MyClub; TransferOfferPage pg = null;
            int tb = KeyId(m.MatchKey, GameSession.BidLinkPrefix); if (tb == 0) tb = KeyId(m.ActionKey, GameSession.AskBid);
            int lb = KeyId(m.MatchKey, GameSession.LoanLinkPrefix); if (lb == 0) lb = KeyId(m.ActionKey, GameSession.AskLoan);
            if (tb > 0 && Session.GetBid(tb) is TransferBid b && World.GetPlayer(b.PlayerId) is Player p)
                pg = new TransferOfferPage(p, my != null && b.BuyerClubId == my.Id ? 0 : b.Id, embedded: true);
            else if (lb > 0 && Session.GetLoanBid(lb) is LoanBid l && World.GetPlayer(l.PlayerId) is Player lp)
                pg = new TransferOfferPage(lp, 0, true, my != null && l.BuyerClubId == my.Id ? 0 : l.Id, embedded: true);
            _offerMsg = m; _offer = pg;
            return pg;
        }

        /// <summary>Mesaj okundu: bu ekranda hemen işaretlenir (menü rozeti düşer); çevrimiçi istemcide host'a da bildirilir (InboxReadCommand, yankısı beklenmez — GameBootstrap.Post): okundu bilgisi
        /// host'un oturumunda ve kaydında durur — yeniden bağlanınca, yeniden eşitlenince ya da oyuna yeniden girince host'un gönderdiği gelen kutusunda mesaj okunmuş gelir. Host'ta ve tek
        /// bilgisayarda oturum zaten bu bilgisayardadır: bildirim gerekmez.</summary>
        private void MarkRead(InboxMessage m)
        {
            if (m == null) return;
            bool was = m.Read; m.Read = true; UIShell.Instance.RefreshInboxBadge();
            if (was || Boot.Net != GameBootstrap.NetMode.Client) return;
            int idx = Session.Inbox[Boot.LocalSeat].IndexOf(m); if (idx < 0) return;
            Boot.Post(new InboxReadCommand { MessageIndex = idx, DateTicks = m.Date.Ticks, TitleHash = GameSession.InboxTitleHash(m.Title) });
        }

        public override VisualElement Build(string tab)
        {
            var root = new VisualElement(); root.AddToClassList("page"); root.AddToClassList("row");
            int seat = Boot.LocalSeat;
            // En yeni en üstte, e-posta gibi: tarih azalan, aynı gün içinde de sonra gelen önce (OrderByDescending kararlıdır — aynı günün mesajları eklenme sırasında kalıyordu)
            var msgs = Session.Inbox[Boot.LocalSeat].Select((m, i) => (m, i)).Where(x => x.m.Date.Date <= World.Calendar.Today.Date).OrderByDescending(x => x.m.Date).ThenByDescending(x => x.i).Select(x => x.m).ToList();   // tarihi gelmemiş zamanlanmış haberler görünmez

            var list = new ListView
            {
                itemsSource = msgs,
                fixedItemHeight = 48,
                selectionType = SelectionType.Single,
                makeItem = () =>
                {
                    // satır: başlık ve alt satır (tarih · yanıt durumu, sağda TÜR etiketi — FM'deki gibi türün renginde çerçeveli kutu); amblem yok (karar: listede fazla geldi — amblem açık mesajın başlığında)
                    var v = new VisualElement(); v.AddToClassList("inbox-row");
                    var tx = new VisualElement(); tx.AddToClassList("inbox-row-text"); v.Add(tx);
                    var t = new Label(); t.AddToClassList("inbox-title"); tx.Add(t);
                    var mr = new VisualElement(); mr.AddToClassList("inbox-meta-row"); tx.Add(mr);
                    var d = new Label(); d.AddToClassList("inbox-meta"); mr.Add(d);
                    var a = new Label(); a.AddToClassList("inbox-meta"); a.AddToClassList("answer"); mr.Add(a);
                    var gap = new VisualElement(); gap.AddToClassList("inbox-meta-gap"); mr.Add(gap);
                    var k = new Label(); k.AddToClassList("inbox-meta"); k.AddToClassList("inbox-kind"); mr.Add(k);
                    return v;
                },
                bindItem = (v, i) =>
                {
                    var m = msgs[i];
                    bool unread = !m.Read || m.Pending;   // yanıt bekleyen soru yanıtlanana kadar okunmamış görünür
                    var tx = v[0];
                    var t = (Label)tx[0]; t.text = ClubNames.Shorten(World, m.Title); t.EnableInClassList("unread", unread);
                    v.EnableInClassList("unread", unread);   // okunmamış: sol başta mavi bant, beyaz kalın başlık; okunmuş: gri başlık
                    var mr = tx[1];
                    ((Label)mr[0]).text = m.Date.ToString("dd MMM yyyy", Ui);   // ayraç boşluğu USS'de (.inbox-meta.answer; etiketin baş boşluğu ölçülmüyor)
                    var k = (Label)mr[3]; k.text = KindLabel(m.Kind); foreach (var kc in KindClasses) k.RemoveFromClassList(kc); k.AddToClassList(KindClass(m.Kind));
                    var a = (Label)mr[1]; a.text = m.Pending ? "· MUST RESPOND" : !m.RequiresResponse ? ""
                                                 : m.ActionKey.StartsWith(GameSession.AskListTalk) ? (m.Answer == true ? "· off the list" : "· stays listed")
                                                 : m.ActionKey.StartsWith(GameSession.AskPlayTalk) ? (m.Answer == true ? "· promised" : "· no promise")
                                                 : m.ActionKey.StartsWith(GameSession.AskRegTalk) ? (m.Answer == true ? "· next window" : "· not in plans")
                                                 : m.Kind == InboxKind.Transfer ? "" : $"· answered {(m.Answer == true ? "YES" : "NO")}";   // transfer mesajında yanıt etiketi yok (karar: işin sonucu mesajın içinde yazar, "answered YES" kafa karıştırıyordu)
                    a.EnableInClassList("ask", m.Pending);
                }
            };
            list.style.flexGrow = 1; list.AddToClassList("panel");
            // Sol sütun: üstte MARK ALL READ, altında liste. Basınca görünen okunmamış mesajların hepsi okunmuş olur (MarkRead — çevrimiçi istemcide her biri host'a bildirilir); yanıt bekleyen soru
            // yanıtlanana kadar okunmamış görünür (mavi bant) — o yine açılıp yanıtlanmalıdır. Okunmamış yoksa düğme kapalı.
            var left = new VisualElement(); left.style.width = 320; left.style.marginRight = 10; left.style.flexShrink = 0; left.style.flexDirection = FlexDirection.Column;
            var readAll = new Button { text = "MARK ALL READ" }; readAll.AddToClassList("tool-btn"); readAll.style.marginLeft = 0; readAll.style.marginBottom = 6; readAll.style.alignSelf = Align.FlexStart;
            readAll.SetEnabled(msgs.Any(m => !m.Read));
            readAll.clicked += () => { foreach (var m in msgs.Where(x => !x.Read).ToList()) MarkRead(m); list.RefreshItems(); readAll.SetEnabled(false); };
            left.Add(readAll); left.Add(list);

            var detail = Panel(null, out var detailBody); detail.style.flexGrow = 1; detailBody.style.flexGrow = 1;
            var detailScroll = new ScrollView(ScrollViewMode.Vertical); detailScroll.style.flexGrow = 1; detailBody.Add(detailScroll);   // teklif paneli mesajı uzatır: mesaj kaydırılır
            var body = detailScroll.contentContainer;
            var headRow = new VisualElement(); headRow.AddToClassList("row"); headRow.AddToClassList("inbox-head-row"); body.Add(headRow);   // başlık satırı: solda mesajın kulübünün amblemi (kulüpsüz mesajda yok)
            var headBadge = new VisualElement(); headBadge.AddToClassList("inbox-head-badge"); headRow.Add(headBadge);
            var title = new Label(); title.AddToClassList("page-title"); title.AddToClassList("inbox-head"); headRow.Add(title);
            var text = new VisualElement(); text.AddToClassList("inbox-body"); body.Add(text);   // paragraf paragraf Label; **vurgu** kalın + vurgu rengi
            // Yes/No sorusu: yanıt düğmeleri (yanıtlanınca yanıt satırı); yanıt InboxReplyCommand ile gider, gün yanıt gelmeden ilerlemez (uyarı metni yok — üst şeritteki kırmızı düğme yeter)
            var answer = new VisualElement(); answer.AddToClassList("row"); answer.AddToClassList("inbox-answer"); answer.style.alignItems = Align.Center; body.Add(answer);
            // Teklif ve karşı teklif mesajı: teklif paneli doğrudan mesajın altında (ayrı sayfa açılmaz) — yanıt (kabul / ret / pazarlık), yeni teklif ve geçmişin okları panelde
            var offerHost = new VisualElement(); body.Add(offerHost);   // panel varken "inbox-offer" (üst çizgi, boşluk)
            // MatchKey'li mesaj (maç günü önizlemesi, maç sonucu): gövdenin üstünde amblemli maç kartı; önizlemenin ilk paragrafı ("**Ev v Deplasman** — …") kartın söylediğidir, atlanır
            void FillBody(VisualElement host, InboxMessage m)
            {
                var match = m.MatchKey == null ? null : Session.World.MainMatches().FirstOrDefault(x => x.Key == m.MatchKey);
                string b = m.Body;
                if (match != null)
                {
                    var h = World.GetClub(match.HomeClubId); var a = World.GetClub(match.AwayClubId);
                    var paras = InboxFormat.Paragraphs(b);
                    if (paras.Length > 0 && paras[0].StartsWith($"**{h?.Name} v {a?.Name}**")) b = string.Join("\n\n", paras.Skip(1));
                }
                var results = CompResults(m);
                if (results != null)
                {   // yarışmanın sonuç mesajı (Şampiyonlar Ligi, Championship play-off'u): maçlar LATEST SCORES satırlarıyla (ilk paragraf — satır satır sonuçlar — yerine); kalan paragraflar (finalde şampiyon / lige çıkan) yazı olarak
                    host.Clear();   // önceki mesajın gövdesi (InboxFormat.Fill kendi temizler; bu dal onu çağırmaz — temizlenmeyince önceki mesajın kartı ve yazısı listenin üstünde kalıyordu)
                    host.Add(results);
                    var rest = InboxFormat.Paragraphs(b).Skip(1).ToArray();
                    if (rest.Length > 0) { var tail = new VisualElement(); tail.style.marginTop = 12; InboxFormat.Fill(tail, string.Join("\n\n", rest), "inbox-para"); host.Add(tail); }
                }
                else InboxFormat.Fill(host, b, "inbox-para");
                var mp = OfferPanel(m) == null ? MessagePlayer(m) : null; if (mp != null) host.Add(PlayerStrip(mp));
                if (mp != null && m.Kind == InboxKind.Scout && MyClub != null) host.Add(PlayerPage.AttributeColumns(World, MyClub, mp));   // tek oyuncunun scout raporu: nitelikleri mesajın içinde (günün bilgisiyle)
                if (mp != null && MyClub != null && m.MatchKey != null && m.MatchKey.StartsWith(GameSession.IndividualCardPrefix) && int.TryParse(m.MatchKey.Substring(GameSession.IndividualCardPrefix.Length), out int ia))
                    host.Add(PlayerPage.AttributeColumns(World, MyClub, mp, ia >= 0 ? (Attr)ia : (Attr?)null));   // bireysel antrenmanın sonucu: oyuncunun bütün nitelikleri, eğilim oklarıyla; çalışılan nitelik çerçeveli
                if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.TrainingCardPrefix) && int.TryParse(m.MatchKey.Substring(GameSession.TrainingCardPrefix.Length), out int wd) && MyClub != null)
                    host.Add(TrainingPage.WeeksCard(MyClub, World.Settings.SeasonStart.Date.AddDays(wd), 2));   // haftalık antrenman mesajı: bu haftanın ve gelecek haftanın takvimi (salt okunur, bugünkü hâli)   // transfer mesajı: gelen / giden oyuncunun bilgi şeridi (scouting listesindeki satır) — metnin altında, yanıt düğmelerinin üstünde; teklif panelli mesajda şerit yok (panelde oyuncu kartı var)
                if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.ScoutReportPrefix)) host.Add(ScoutReportList(m));   // scout raporu: raporlanan oyuncuların listesi (günün bilgisiyle)
                if (match != null && m.Kind == InboxKind.Calendar && MyClub != null) { var opr = OppositionPanel.Build(World, MyClub, match, m.OppositionReport); if (opr != null) host.Add(opr); }   // maç günü mesajı: yazının altında RAKİP RAPORU (rakibin o maçtan önceki maçlarından; taktiğine bakılmaz) — mesaj düştüğünde rakip analizinde scout yoksa yerine tek satır yazı
                if (match != null) host.Insert(0, MatchCard(match, m.Kind == InboxKind.Match));
                else if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.ClubCardPrefix) && int.TryParse(m.MatchKey.Substring(GameSession.ClubCardPrefix.Length), out int cid) && World.GetClub(cid) is Club cc)
                    host.Insert(0, ClubCard(cc));   // Welcome: kulübün amblemli kartı   // skor yalnız sonuç mesajında: önizleme kartı maç oynandıktan sonra da "v" kalır (okunmuş mesaj değişmez)
                else if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.PreviewPrefix) && int.TryParse(m.MatchKey.Substring(GameSession.PreviewPrefix.Length), out int py))
                {   // sezon önizlemesi: üstte Premier League bandı, yazının altında önizleme tablosu (o sezonun önizlemesi — dünyada ya da arşivde; Season Preview sekmesindeki tablo, lig sırası sütunu olmadan)
                    var pvw = World.SeasonPreview != null && World.SeasonPreview.Year == py ? World.SeasonPreview : World.History.Select(a => a.Preview).FirstOrDefault(p => p != null && p.Year == py);
                    if (pvw != null) { var tbl = CompetitionPage.PreviewTable(World, pvw, MyClub?.Id ?? -1); tbl.style.marginTop = 12; host.Add(tbl); }
                    var pb = CompetitionBanner(CompetitionKind.SuperLig); pb.style.marginBottom = 14; host.Insert(0, pb);
                }
                else if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.CompBannerPrefix) && int.TryParse(m.MatchKey.Substring(GameSession.CompBannerPrefix.Length), out int ck))
                { var banner = CompetitionBanner((CompetitionKind)ck); banner.style.marginBottom = 14; host.Insert(0, banner); }   // kura / tur mesajı: yarışmanın renkli bandı (ad → turnuva sayfası, RULES)
            }
            // Yarışmanın sonuç mesajı (GameSession.PostEuroResults / PostPlayoffResults — tür Match, anahtar yarışma bandı): mesajın gününden bir gün önce oynanan maçlar, mesajdaki sırayla (insan menajerlerin
            // maçları üstte — burada önce kendi maçım —, sonra lig evresi ev sahibi adına göre, eleme turu eşleşme sırasıyla); not sütununda rövanşın toplam skoru (o maçın ev–deplasman sırasıyla) ve penaltıyla geçen. Bant Championship ise maçlar play-off'tandır
            // (World.ChampionshipPlayoff). Öyle mesaj değilse ya da maç bulunamazsa null (gövde yazı olarak çizilir).
            VisualElement CompResults(InboxMessage m)
            {
                if (m.Kind != InboxKind.Match || m.MatchKey == null || !m.MatchKey.StartsWith(GameSession.CompBannerPrefix) || !int.TryParse(m.MatchKey.Substring(GameSession.CompBannerPrefix.Length), out int ck)) return null;
                var day = m.Date.Date.AddDays(-1);
                List<Match> played; List<Tie> ties;
                if (ck == (int)CompetitionKind.Championship)
                {
                    var po = World.ChampionshipPlayoff; if (po == null) return null;
                    played = po.AllMatches.Where(x => x.Played && x.Date.Date == day).ToList(); ties = po.Ties.ToList();
                }
                else
                {
                    var comp = World.EuroCompetitions.FirstOrDefault(c => (int)c.Kind == ck); if (comp == null) return null;
                    played = comp.AllMatches.Where(x => x.Played && x.Date.Date == day).ToList(); ties = comp.Rounds.SelectMany(r => r.Ties).ToList();
                }
                if (played.Count == 0) return null;
                if (played[0].Leg == 0) played = played.OrderBy(x => World.GetClub(x.HomeClubId)?.Name).ToList();
                var myClub = MyClub;   // kendi maçım, sonra insan menajerlerin maçları üstte (kararlı sıralama: gerisi mesajdaki sırada)
                played = played.OrderBy(x => myClub != null && (x.HomeClubId == myClub.Id || x.AwayClubId == myClub.Id) ? 0 : 1).ThenBy(x => LatestScoresPage.ListRank(World, x)).ToList();
                string Note(Match x)
                {
                    if (x.Leg == 0) return "";
                    var tie = ties.FirstOrDefault(t => t.First == x || t.Second == x); if (tie == null) return "";
                    string pens = tie.PenaltyWinnerId.HasValue && tie.WinnerId == tie.PenaltyWinnerId ? $"{World.GetClub(tie.PenaltyWinnerId.Value)?.DisplayName} on pens" : null;
                    if (x.Leg == 2) return $"agg {tie.GoalsOf(x.HomeClubId)}-{tie.GoalsOf(x.AwayClubId)}" + (pens != null ? " · " + pens : "");
                    return x.Leg == 3 && pens != null ? pens : "";
                }
                return LatestScoresPage.ResultsList(World, MyClub, played, Note);
            }
            void ShowAnswer(InboxMessage m)
            {
                answer.Clear(); offerHost.Clear();
                var op = OfferPanel(m);
                offerHost.EnableInClassList("inbox-offer", op != null);
                if (op != null) { offerHost.Add(op.Embed()); return; }   // teklif mesajı: panel mesajın altında (yanıt ve geçmiş orada)
                if (m.MatchKey != null && (m.MatchKey.StartsWith(GameSession.BidLinkPrefix) || m.MatchKey.StartsWith(GameSession.LoanLinkPrefix))) return;
                if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.ScoutReportPrefix))   // scout raporu: yanıt yok, oyuncular Scouting › Player Database'te ("Scouted players only")
                {
                    var go = new Button(() => UIShell.Instance.ShowPage("scouting")) { text = "GO TO SCOUTING  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; answer.Add(go);
                    return;
                }
                if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.TrainingCardPrefix))   // haftalık antrenman mesajı: yanıt yok, değişiklik Training sayfasında
                {
                    var go = new Button(() => UIShell.Instance.ShowPage("training")) { text = "GO TO TRAINING  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; answer.Add(go);
                    return;
                }   // teklifi bulunamayan teklif mesajı (panel yok): düğme de yok
                if (!m.RequiresResponse) return;
                if (m.ActionKey != null && (m.ActionKey.StartsWith(GameSession.AskLoan) || m.ActionKey.StartsWith(GameSession.AskBid)))   // bana gelen teklif: yanıt mesajın altındaki panelde verilir (teklif bulunamazsa yalnız durum)
                {
                    if (m.Answer != null) { var a = new Label("Answered."); a.AddToClassList("inbox-answer-text"); answer.Add(a); }
                    return;
                }
                if (m.ActionKey != null && m.ActionKey.StartsWith(GameSession.AskContract))   // oyuncunun menajeri geldi: sözleşme sayfasında (ContractOfferPage) görüşülür; görüşme bitince mesaj kendiliğinden kapanır
                {
                    var cBid = int.TryParse(m.ActionKey.Substring(GameSession.AskContract.Length), out int cId) ? Session.GetBid(cId) : null;
                    var cPlayer = cBid == null ? null : World.GetPlayer(cBid.PlayerId);
                    if (m.Answer != null)
                    {
                        var cDeal = World.Deals.LastOrDefault(d => d.BidId == cId);
                        var a = new Label(cDeal == null ? "Talks over." : cDeal.Status == DealStatus.Agreed || cDeal.Status == DealStatus.Completed ? "Contract agreed." : cDeal.Status == DealStatus.Failed ? "Talks over — his agent walked away." : "Talks withdrawn.");
                        a.AddToClassList("inbox-answer-text"); answer.Add(a); return;
                    }
                    if (cPlayer != null) { var go = new Button(() => UIShell.Instance.Open(new ContractOfferPage(cPlayer))) { text = "GO TO CONTRACT  ▶" }; go.AddToClassList("setup-btn"); go.AddToClassList("inbox-answer-btn"); answer.Add(go); }
                    return;
                }
                if (m.ActionKey != null && m.ActionKey.StartsWith(GameSession.AskConfirm))   // alımın onayı: ACCEPT (bütçe yetmiyorsa kapalı; nedeni düğmelerin sağında yazar — "Over transfer budget by …") / DELAY (kalan hak gösterilmez) / CANCEL (onaylı) — TransferConfirmCommand
                {                                                                             // satışın onayı (kendi oyuncum, yapay zekâ alıcı): aynı üç düğme, bütçe denetimi yok
                    var cd = int.TryParse(m.ActionKey.Substring(GameSession.AskConfirm.Length), out int cdId) ? World.Deals.FirstOrDefault(d => d.Id == cdId) : null;
                    bool selling = cd != null && cd.Sale;
                    if (m.Answer != null || cd == null || !(selling ? cd.SaleAwaitingConfirm : cd.AwaitingConfirm))
                    {
                        var a = new Label(cd == null ? "Answered." : cd.CalledOff ? (selling ? "Sale cancelled." : "Transfer cancelled.") : cd.Confirmed ? (selling ? "Sale confirmed." : "Transfer confirmed.")
                                          : selling && cd.Status == DealStatus.Cancelled ? "The sale is off." : "Decision delayed."); a.AddToClassList("inbox-answer-text"); answer.Add(a); return;
                    }
                    var cp = World.GetPlayer(cd.PlayerId); long cost = selling ? 0 : Session.ConfirmCost(cd), shortBy = selling || MyClub == null ? 0 : cost - MyClub.TransferBudget;
                    void Answer(int action)
                    {
                        var r = Boot.Send(new TransferConfirmCommand { PlayerId = cd.PlayerId, Action = action });
                        UIShell.Instance.Toast(r.Message);
                        UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic();
                    }
                    var acc = new Button(() => Answer(1)) { text = "ACCEPT" }; acc.AddToClassList("setup-btn"); acc.AddToClassList("inbox-answer-btn"); acc.style.marginRight = 12;
                    if (shortBy > 0) acc.SetEnabled(false);
                    answer.Add(acc);
                    var del = new Button(() => Answer(2)) { text = DelayLabel() }; del.AddToClassList("setup-btn"); del.AddToClassList("inbox-answer-btn"); del.AddToClassList("secondary"); del.style.marginRight = 12;   // kalan erteleme hakkı gizli: hak bitince basılınca reddedilir (kulüp beklemez)
                    answer.Add(del);
                    var can = new Button(() => { if (selling) UIShell.Instance.Confirm("Cancel Sale", $"Cancel the sale of {cp?.Name} to {World.GetClub(cd.BuyerClubId)?.DisplayName}?", "He stays at the club.", () => Answer(3));
                                                 else UIShell.Instance.Confirm("Cancel Transfer", $"Cancel the transfer of {cp?.Name}?", "He will not talk to you again this season.", () => Answer(3)); }) { text = "CANCEL" };
                    can.AddToClassList("setup-btn"); can.AddToClassList("inbox-answer-btn"); can.AddToClassList("secondary"); answer.Add(can);
                    if (shortBy > 0) { var why = new Label($"Over transfer budget by {Money.Format(shortBy)}"); why.AddToClassList("inbox-answer-note"); answer.Add(why); }   // ACCEPT neden kapalı
                    return;
                }
                if (m.ActionKey == GameSession.AskSeasonTickets)   // yanıt yok: kombine satılınca kendiliğinden kapanır; düğme Finances › Tickets'a götürür
                {
                    if (m.Answer != null) { var a = new Label("On sale."); a.AddToClassList("inbox-answer-text"); answer.Add(a); return; }
                    var go = new Button(() => UIShell.Instance.ShowPage("finances", "Tickets")) { text = "GO TO TICKETS  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; answer.Add(go);
                    return;
                }
                if (m.ActionKey != null && m.ActionKey.StartsWith(GameSession.AskRegistration))   // yanıt yok: liste geçerli olunca kendiliğinden kapanır; düğme Squad › Registration'a götürür
                {
                    if (m.Answer != null) { var a = new Label("Squad registered."); a.AddToClassList("inbox-answer-text"); answer.Add(a); return; }
                    var go = new Button(() => UIShell.Instance.ShowPage("squad", "Registration")) { text = "GO TO REGISTRATION  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; answer.Add(go);
                    return;
                }
                if (m.ActionKey == GameSession.AskTactics)   // yanıt yok: bir taktik kurulunca kendiliğinden kapanır; düğme Tactics sayfasına götürür
                {
                    if (m.Answer != null) { var a = new Label("Tactics set."); a.AddToClassList("inbox-answer-text"); answer.Add(a); return; }
                    var go = new Button(() => UIShell.Instance.ShowPage("tactics")) { text = "GO TO TACTICS  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; answer.Add(go);
                    return;
                }
                if (m.ActionKey == GameSession.AskTrainingWeek)   // yanıt yok: takvim dolunca kendiliğinden kapanır; düğme Training sayfasına götürür
                {
                    if (m.Answer != null) { var a = new Label("Schedule complete."); a.AddToClassList("inbox-answer-text"); answer.Add(a); return; }
                    var go = new Button(() => UIShell.Instance.ShowPage("training")) { text = "GO TO TRAINING  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; answer.Add(go);
                    return;
                }
                bool listTalk = m.ActionKey != null && m.ActionKey.StartsWith(GameSession.AskListTalk);   // liste konuşması (listeye konan mutlu oyuncu): düğmeler ne yapacağını yazar — YES listeden çıkarır, NO listede bırakır
                bool playTalk = m.ActionKey != null && m.ActionKey.StartsWith(GameSession.AskPlayTalk);   // oynama süresi konuşması (oynamayan mutsuz oyuncu): YES söz verir, NO sabretmesini ister
                bool regTalk = m.ActionKey != null && m.ActionKey.StartsWith(GameSession.AskRegTalk);   // kayıt konuşması (lig listesine alınmayan oyuncu): YES sıradaki pencerede kayıt sözü, NO planlarımda yoksun
                if (m.Answer != null)
                {
                    var a = new Label(listTalk ? (m.Answer == true ? "Taken off the list." : "Stays on the list.") : playTalk ? (m.Answer == true ? "You promised him more games." : "You asked him to be patient.")
                                    : regTalk ? (m.Answer == true ? "You told him he will be registered in the next transfer window." : "You told him he is not in your plans.") : $"You answered {(m.Answer == true ? "YES" : "NO")}.");
                    a.AddToClassList("inbox-answer-text"); answer.Add(a); return;
                }
                int idx = Session.Inbox[Boot.LocalSeat].IndexOf(m);
                var q = new Label("Your answer:"); q.AddToClassList("inbox-answer-text"); q.style.marginRight = 16; answer.Add(q);
                foreach (var (txt, yes) in listTalk ? new[] { ("TAKE HIM OFF THE LIST", true), ("HE STAYS ON THE LIST", false) } : playTalk ? new[] { ("PROMISE HIM MORE GAMES", true), ("ASK HIM TO BE PATIENT", false) }
                                         : regTalk ? new[] { ("NEXT WINDOW", true), ("NOT IN MY PLANS", false) } : new[] { ("YES", true), ("NO", false) })
                {
                    bool y = yes;
                    var b = new Button(() =>
                    {
                        var r = Boot.Send(new InboxReplyCommand { MessageIndex = idx, Yes = y });
                        UIShell.Instance.Toast(r.Message);
                        UIShell.Instance.Rebuild();
                    }) { text = txt };
                    b.AddToClassList("setup-btn"); b.AddToClassList("inbox-answer-btn"); if (!yes) b.AddToClassList("secondary"); b.style.marginRight = 12; answer.Add(b);
                }
            }
            bool autoSelect = false;
            list.selectionChanged += sel =>
            {
                var m = sel.OfType<InboxMessage>().FirstOrDefault();
                if (m == null) return;
                if (!autoSelect) MarkRead(m);   // sayfa açılırken kendiliğinden seçilen mesaj okunmuş sayılmaz; tıklanınca sayılır (menü rozeti düşer)
                readAll.SetEnabled(msgs.Any(x => !x.Read));
                _lastSel[seat] = m;
                title.text = ClubNames.Shorten(World, m.Title); FillBody(text, m);
                headBadge.Clear(); var hc = RelatedClub(m); if (hc != null) headBadge.Add(ClubLogos.Badge(hc, HeadBadge));
                headBadge.style.display = hc != null ? DisplayStyle.Flex : DisplayStyle.None;
                ShowAnswer(m);
                list.RefreshItems();
            };
            root.Add(left); root.Add(detail);
            if (!_seenPending.TryGetValue(seat, out var seen)) _seenPending[seat] = seen = new HashSet<InboxMessage>();
            int newPending = msgs.FindIndex(m => m.Pending && !seen.Contains(m));   // yeni gelen yanıt bekleyen soru varsa o açılır
            foreach (var m in msgs) if (m.Pending) seen.Add(m);
            int remembered = _lastSel.TryGetValue(seat, out var lm) ? msgs.IndexOf(lm) : -1;   // son okunan mesaj (varsa) yerinde kalır
            int firstPending = msgs.FindIndex(m => m.Pending);
            // Gün ilerleyince yeni mesaj geldiyse ya da MESSAGES ▶▶: en eski okunmamış mesaj açılır ve okunmuş sayılır
            int focus = -1;
            if (_focusOldestPending.Remove(seat))
            {
                _focusOldestUnread.Remove(seat);   // MUST RESPOND tıklandı: okunmamış odağı kullanılmış sayılır (soru yanıtlanıp sayfa yeniden kurulunca başka mesaja atlamasın)
                int op = msgs.FindLastIndex(m => m.Pending);   // liste en yeniden en eskiye: sondaki yanıt bekleyen = en eski tarihli (aynı günde önce gelen)
                if (op >= 0) { focus = op; MarkRead(msgs[op]); }
            }
            if (focus >= 0) { }
            else if (_focusWelcome.Remove(seat))
            {
                var wel = msgs.FirstOrDefault(m => m.MatchKey != null && m.MatchKey.StartsWith(GameSession.ClubCardPrefix)) ?? msgs.FirstOrDefault(m => m.Title == "Welcome");
                if (wel != null) { focus = msgs.IndexOf(wel); MarkRead(wel); }
            }
            else if (_focusOldestUnread.Remove(seat))
            {
                int ou = msgs.FindLastIndex(m => !m.Read);   // liste en yeniden en eskiye: sondaki okunmamış = en eski (aynı günde önce gelen)
                if (ou >= 0) { focus = ou; MarkRead(msgs[ou]); }
            }
            int sel = focus >= 0 ? focus : newPending >= 0 ? newPending : remembered >= 0 ? remembered : firstPending >= 0 ? firstPending : 0;
            if (msgs.Count > 0) { autoSelect = true; list.SetSelection(sel); autoSelect = false; if (focus >= 0 || newPending >= 0) list.RegisterCallbackOnce<GeometryChangedEvent>(_ => list.ScrollToItem(sel)); }   // yeni mesaj / soru görünür yere kaydırılır; diğer durumda kaydırma yerinde kalır (UIShell.Rebuild geri yazar)
            return root;
        }

        private const float HeadBadge = 34f;   // açık mesajın başlığındaki amblem
        private readonly Dictionary<InboxMessage, Club> _relClub = new Dictionary<InboxMessage, Club>();   // mesajın kulübü (bir kez bulunur)

        /// <summary>Mesajın ilgili olduğu kulüp (açık mesajın başlığında amblemi çizilir): maç mesajında rakip (iki takım da başkasıysa ev sahibi), Welcome kartında kulüp, transfer / kiralık teklifi ve
        /// anlaşma mesajında karşı kulüp (teklif, karşı teklif, sözleşme, onay, satış teklifi anahtarlarından); değilse başlıkta, sonra metinde geçen ilk başka kulüp, o da yoksa adı geçen kendi kulübüm.
        /// Hiç kulüp yoksa ve yarışmanın sonuç mesajında (Şampiyonlar Ligi sonuçları — bütün maçlar) null (kutu boş kalır).</summary>
        private Club RelatedClub(InboxMessage m)
        {
            if (m == null) return null;
            if (_relClub.TryGetValue(m, out var c)) return c;
            c = FindRelatedClub(m); _relClub[m] = c; return c;
        }
        private Club FindRelatedClub(InboxMessage m)
        {
            var my = MyClub; int myId = my?.Id ?? -1;
            if (m.Kind == InboxKind.Match && m.MatchKey != null && m.MatchKey.StartsWith(GameSession.CompBannerPrefix)) return null;   // yarışmanın sonuç mesajı (bütün maçlar): tek bir kulübün mesajı değil — amblem yok
            if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.PreviewPrefix)) return null;   // sezon önizlemesi (bütün kulüpler): amblem yok
            Club Other(int a, int b) => World.GetClub(a == myId ? b : a);
            static int KeyId(string key, string prefix) => key != null && key.StartsWith(prefix) && int.TryParse(key.Substring(prefix.Length), out int v) ? v : 0;
            if (m.MatchKey != null && m.MatchKey.StartsWith(GameSession.ClubCardPrefix)) { int cid = KeyId(m.MatchKey, GameSession.ClubCardPrefix); if (World.GetClub(cid) is Club cc) return cc; }
            int tb = Math.Max(KeyId(m.MatchKey, GameSession.BidLinkPrefix), Math.Max(KeyId(m.ActionKey, GameSession.AskBid), KeyId(m.ActionKey, GameSession.AskContract)));
            if (tb > 0 && Session.GetBid(tb) is TransferBid b) return Other(b.BuyerClubId, b.SellerClubId);
            int lb = Math.Max(KeyId(m.MatchKey, GameSession.LoanLinkPrefix), KeyId(m.ActionKey, GameSession.AskLoan));
            if (lb > 0 && Session.GetLoanBid(lb) is LoanBid l) return Other(l.BuyerClubId, l.SellerClubId);
            int dl = Math.Max(KeyId(m.ActionKey, GameSession.AskConfirm), KeyId(m.ActionKey, GameSession.AskSaleOffer));
            if (dl > 0 && World.Deals.FirstOrDefault(d => d.Id == dl) is TransferDeal deal && (deal.SellerClubId.HasValue || deal.BuyerClubId != myId)) return Other(deal.BuyerClubId, deal.SellerClubId ?? -1);
            if (m.MatchKey != null && !m.MatchKey.StartsWith(GameSession.CompBannerPrefix) && !m.MatchKey.StartsWith(GameSession.TrainingCardPrefix) && !m.MatchKey.StartsWith(GameSession.ScoutReportPrefix))   // maç anahtarı ("yarışma:tur:ayak:ev:deplasman"); kura bandı anahtarı maç değildir
            {
                var match = Session.World.MainMatches().FirstOrDefault(x => x.Key == m.MatchKey);
                if (match != null) return Other(match.HomeClubId, match.AwayClubId);
            }
            Club mine = null;
            foreach (var text in new[] { m.Title, m.Body })
                foreach (var seg in NameLinks.Segments(text ?? "", World))
                {
                    if (seg.LinkId == null || !seg.LinkId.StartsWith("c:") || !int.TryParse(seg.LinkId.Substring(2), out int id)) continue;
                    if (id != myId) return World.GetClub(id);
                    mine = mine ?? World.GetClub(id);
                }
            return mine;
        }

        /// <summary>Listede satırın sağındaki tür etiketi: FM'deki gibi türün renginde çerçeveli kutu, kalın yazı (USS .inbox-kind.k-…).</summary>
        private static string KindLabel(InboxKind k) => k == InboxKind.RivalManager ? "Rival Manager" : k.ToString();
        private static string KindClass(InboxKind k) => "k-" + k.ToString().ToLowerInvariant();
        private static readonly string[] KindClasses = ((InboxKind[])Enum.GetValues(typeof(InboxKind))).Select(KindClass).ToArray();

        /// <summary>Onay sorusunun DELAY düğmesi: erteleme süresi sabitse (TransferConfirmDelayDays iki ucu eşit) yazar — 7 gün "DELAY FOR 1 WEEK", 7'nin katı "… WEEKS", değilse "… DAYS"; aralıksa yalnız "DELAY".
        /// Kalan erteleme hakkı yazmaz (gizli).</summary>
        private static string DelayLabel()
        {
            var r = GameConfig.Current.TransferConfirmDelayDays;
            if (r == null || r.Length == 0 || (r.Length > 1 && r[1] != r[0]) || r[0] <= 0) return "DELAY";
            int d = r[0];
            return d % 7 == 0 ? (d == 7 ? "DELAY FOR 1 WEEK" : $"DELAY FOR {d / 7} WEEKS") : d == 1 ? "DELAY FOR 1 DAY" : $"DELAY FOR {d} DAYS";
        }

        /// <summary>Mesajın oyuncusu: InboxMessage.PlayerId (transfer mesajları); eski kayıtta yalnız transfer mesajında soru ya da teklif bağlantısı anahtarından (bid: / contract: teklif,
        /// confirm: / sale-offer: anlaşma, bidlink: teklif). Bulunamazsa null — şerit çizilmez.</summary>
        private Player MessagePlayer(InboxMessage m)
        {
            if (m.PlayerId > 0) return World.GetPlayer(m.PlayerId);
            if (m.Kind != InboxKind.Transfer) return null;
            int Id(string key, string prefix) => key != null && key.StartsWith(prefix) && int.TryParse(key.Substring(prefix.Length), out int v) ? v : -1;
            int bidId = Math.Max(Math.Max(Id(m.ActionKey, GameSession.AskBid), Id(m.ActionKey, GameSession.AskContract)), Id(m.MatchKey, GameSession.BidLinkPrefix));
            if (bidId > 0 && Session.GetBid(bidId) is TransferBid bid) return World.GetPlayer(bid.PlayerId);
            int dealId = Math.Max(Id(m.ActionKey, GameSession.AskConfirm), Id(m.ActionKey, GameSession.AskSaleOffer));
            var deal = dealId > 0 ? World.Deals.FirstOrDefault(d => d.Id == dealId) : null;
            return deal != null ? World.GetPlayer(deal.PlayerId) : null;
        }

        /// <summary>Scout raporu listesinin sıralaması (başlığa tıklanınca; sayfa yeniden çizilince ve öteki raporlarda da korunur). Seçim yokken tahmini değere göre.</summary>
        private readonly PlayerCols.SortState _scoutSort = new PlayerCols.SortState();
        /// <summary>Liste mesaj alanının içinde kendi kaydırması olmadan durur: tekerlek mesaj alanını kaydırır (bu kadar piksel × tekerlek adımı).</summary>
        private const float ScoutWheelStep = 18f;

        /// <summary>Scout raporu mesajının oyuncu listesi (GameSession.ScoutReportPrefix; metnin altında) — **Scouting › Player Database listesinin satır düzeni** (karar; SquadPage.MakeList, PlayerCols):
        /// NAME (iki satır: ad + "yaş-year-old mevki"; tıklanır → oyuncu sayfası) · mevki haritası · POSITION · AGE · CA · PA · VALUE · WAGE P/A · 1Y COST · CLUB · NAT · SCOUT (oyuncuyu scout eden: ona son rapor veren scout — Club.ScoutViews) · INFO (tam raporlanan FULL),
        /// 64 px satır; **her sütun başlığa tıklanınca sıralanır** (mevki haritası hariç; ilk tık azalan, ikinci artan — PlayerCols.EnableSorting;
        /// seçim yokken tahmini değere göre), satırın her yerinde sağ tık oyuncu menüsü (teklif, kısa liste, scout…). Liste bütün satırları gösterecek boydadır (kendi dikey kaydırması yok):
        /// fare tekerleği mesaj alanını kaydırır. Hücreler günün bilgisini gösterir (oyuncu sonradan tam tanınırsa satırı da öyle görünür).</summary>
        private VisualElement ScoutReportList(InboxMessage m)
        {
            var box = new VisualElement(); box.AddToClassList("inbox-scout");
            if (MyClub == null || !GameSession.ParseScoutReport(m.MatchKey, out var ids)) return box;
            var rows = ids.Select(World.GetPlayer).Where(p => p != null).OrderByDescending(p => Knowledge.ValueEstimate(World, MyClub, p)).ThenBy(p => p.Id).ToList();
            // Oyuncuyu scout eden: ona son rapor veren scout (Club.ScoutViews) — değerler onun inandığı sayılardır
            string ScoutOf(Player x) => MyClub.ScoutViews.TryGetValue(x.Id, out var sv) && sv != null ? World.GetStaff(sv.ScoutId)?.Name ?? "" : "";
            var keys = PlayerCols.DefaultKeys();
            keys["scout"] = p => ScoutOf(p);
            PlayerCols.Apply(rows, keys, _scoutSort);
            var cols = new Columns();   // ScoutingPage (Player Database) ile aynı sütunlar + SCOUT
            cols.Add(PlayerCols.NameSub(rows, x => $"{x.Age}-year-old {PositionFormat.LongName(x.Position).ToLowerInvariant()}", 210));   // iki satır: ad + yaş / mevki
            cols.Add(PlayerCols.PosMapCol(rows));   // mini mevki haritası
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, x => PositionFormat.Fm(x.Position, x.AltPositions)));
            cols.Add(SquadPage.AgeCol(rows, 44));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows);   // VALUE · WAGE P/A · 1Y COST
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 150, x => x.ClubId.HasValue ? World.GetClub(x.ClubId.Value)?.DisplayName ?? "Free agent" : "Free agent", x => "dim"));
            cols.Add(PlayerCols.Nat(rows, 130));
            cols.Add(SquadPage.TextCol(rows, "scout", "SCOUT", 150, ScoutOf));
            cols.Add(PlayerCols.Info(rows));
            const float rowH = PlayerCols.MapRowHeight;   // mevki haritası ve iki satırlı ad için uzun satır (64 px)
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: rowH);   // sağ tık menüsü satırın her yerinde (PlayerMenu.AttachList); ad hücresi tıklanınca oyuncu sayfası
            PlayerCols.EnableSorting(lv, rows, keys, _scoutSort);
            lv.style.flexGrow = 0; lv.style.flexShrink = 0;
            lv.style.height = 28f + rows.Count * rowH + 16f;   // başlık (SquadPage.FixHeader 28 px) + satırlar + yatay kaydırma çubuğuna pay: liste kendi içinde dikey kaymaz
            lv.RegisterCallback<WheelEvent>(e =>
            {   // tekerlek: listenin iç kaydırması yerine mesaj alanı kayar (liste mesajın içinde; iç kaydırma tekerleği yutuyordu)
                var outer = lv.GetFirstAncestorOfType<ScrollView>(); if (outer == null) return;
                outer.scrollOffset = new Vector2(outer.scrollOffset.x, outer.scrollOffset.y + e.delta.y * ScoutWheelStep);
                e.StopPropagation();
            }, TrickleDown.TrickleDown);
            box.Add(lv);
            return box;
        }

        /// <summary>Oyuncu bilgi şeridi (transfer mesajlarında metnin altında, yanıt düğmelerinin üstünde): scouting listesindeki satırın aynısı — ad (tıklanır → oyuncu sayfası; sağ tık menüsü) ve "yaş-year-old mevki",
        /// mevki haritası, mevkiler, yaş, CA, PA, değer etiketi (başkasının oyuncusunda bilgiye göre aralık), kulüp, uyruk, bilgi düzeyi rozeti. Hücreler listelerin sütun kurucularıyla (PlayerCols) çizilir:
        /// tek satırlık listede ne görünüyorsa şeritte o görünür.</summary>
        private VisualElement PlayerStrip(Player p)
        {
            var rows = new List<Player> { p };
            var cols = new List<Column>
            {
                PlayerCols.NameSub(rows, x => $"{x.Age}-year-old {PositionFormat.LongName(x.Position).ToLowerInvariant()}", 210),
                PlayerCols.PosMapCol(rows),
                SquadPage.TextCol(rows, "pos", "POSITION", 120, x => PositionFormat.Fm(x.Position, x.AltPositions)),
                SquadPage.AgeCol(rows, 44),
                PlayerCols.Ca(rows),
                PlayerCols.Pa(rows),
                PlayerCols.ValueCol(rows, PlayerCols.ValueRangeColW),
                SquadPage.TextCol(rows, "club", "CLUB", 180, x => x.ClubId.HasValue ? World.GetClub(x.ClubId.Value)?.DisplayName ?? "" : "Free agent", x => "dim"),
                PlayerCols.Nat(rows, 130),
                PlayerCols.Info(rows),
            };
            var strip = new VisualElement(); strip.AddToClassList("row"); strip.AddToClassList("pl-strip"); PlayerMenu.AttachArea(strip, p);   // şeridin her yerinde sağ tık
            foreach (var c in cols)
            {
                var cell = c.makeCell(); c.bindCell(cell, 0);
                var box = new VisualElement(); box.AddToClassList("pl-strip-cell"); box.style.width = c.width.value; box.Add(cell);
                strip.Add(box);
            }
            return strip;
        }

        /// <summary>Kulüp kartı (Welcome mesajı; maç kartıyla aynı çerçeve): solda büyük amblem (96 px), yanında kulüp adı, menajer, stad · kapasite, yarışmalar (lig · Avrupa · FA Cup), kuruluş yılı (sezon);
        /// sağda formanın iki rengi. Ad tıklanınca kulüp sayfası.</summary>
        private VisualElement ClubCard(Club c)
        {
            var card = new VisualElement(); card.AddToClassList("row"); card.AddToClassList("inbox-match");
            var badge = ClubLogos.Badge(c, 96, 28); badge.style.marginRight = 20; badge.style.flexShrink = 0; card.Add(badge);
            var mid = new VisualElement(); mid.style.flexGrow = 1; mid.style.flexBasis = 0; mid.style.alignItems = Align.FlexStart;
            var name = HomePage.NmLine(c.DisplayName, "nm-title"); name.AddToClassList("link"); name.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(c)); mid.Add(name);
            if (!string.IsNullOrEmpty(c.ManagerName)) mid.Add(HomePage.NmLine($"Manager: {c.ManagerName}", "nm-sub"));
            string venue = string.IsNullOrEmpty(c.StadiumName) ? c.Name + " Arena" : c.StadiumName;
            mid.Add(HomePage.NmLine($"⌂ {venue}  ·  capacity {(c.Stadium?.Capacity ?? 0):N0}", "nm-sub"));
            var comps = new List<string> { EuroCompetition.KindName(c.InSuperLig ? CompetitionKind.SuperLig : CompetitionKind.Championship) };
            foreach (var e in World.EuroCompetitions) if (e.Has(c.Id)) comps.Add(e.Name);
            if (World.FaCup != null && World.FaCup.Has(c.Id)) comps.Add(World.FaCup.Name);
            if (World.LeagueCup != null && World.LeagueCup.Has(c.Id)) comps.Add(World.LeagueCup.Name);
            if (World.CommunityShield != null && World.CommunityShield.Has(c.Id)) comps.Add(World.CommunityShield.Name);
            mid.Add(HomePage.NmLine(string.Join("  ·  ", comps) + $"  ·  season {World.SeasonYear}/{(World.SeasonYear + 1) % 100:00}", "nm-sub"));
            card.Add(mid);
            return card;
        }

        /// <summary>Maç kartı (Home'daki NEXT MATCH düzeni, daha küçük): solda ev sahibi, sağda deplasman amblemi (80 px); ortada tarih · saat, "Ev v Deplasman" (sonuç mesajında skor; adlar tıklanır, uzun ad kısalır),
        /// yarışma · tur, stad · seyirci (önizlemede "expected"; kesinleşmemişse kapasite). Kart mesajın anına bağlıdır: önizleme kartı maç oynandıktan sonra da aynı kalır.</summary>
        private VisualElement MatchCard(Match m, bool showScore)
        {
            var h = World.GetClub(m.HomeClubId); var a = World.GetClub(m.AwayClubId);
            var card = new VisualElement(); card.AddToClassList("row"); card.AddToClassList("inbox-match");
            var lb = ClubLogos.Badge(h, 80, 24); lb.style.marginRight = 16; lb.style.flexShrink = 0; card.Add(lb);
            var mid = new VisualElement(); mid.style.flexGrow = 1; mid.style.flexBasis = 0; mid.style.alignItems = Align.Center;
            mid.Add(HomePage.NmLine($"{m.Date.ToString("dddd d MMMM yyyy", Ui)}  ·  {(m.IsLeague ? "15:00" : "20:00")}", "nm-date"));
            // Başlık satırı amblemlerin arasına sığar: satır ve ad etiketleri küçülebilir (min-width 0), uzun ad üç noktayla kısalır (nm-line: nowrap + ellipsis); "v" / skor küçülmez
            var tl = new VisualElement(); tl.AddToClassList("row"); tl.style.alignItems = Align.Center; tl.style.justifyContent = Justify.Center; tl.style.alignSelf = Align.Stretch; tl.style.minWidth = 0;
            bool score = showScore && m.Played;
            var hl = HomePage.NmLine(h?.DisplayName ?? "?", "nm-title"); hl.AddToClassList("link"); hl.AddToClassList("im-name"); var hc = h; hl.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(hc)); tl.Add(hl);
            var vl = HomePage.NmLine(score ? $"{m.HomeGoals} - {m.AwayGoals}{m.ResultNote}" : "v", "nm-title"); vl.AddToClassList("im-mid"); if (score) vl.style.color = new Color(1f, 0.72f, 0.30f); tl.Add(vl);
            var al = HomePage.NmLine(a?.DisplayName ?? "?", "nm-title"); al.AddToClassList("link"); al.AddToClassList("im-name"); var ac = a; al.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(ac)); tl.Add(al);
            mid.Add(tl);
            bool friendly = m.Competition == CompetitionKind.Friendly;
            mid.Add(CompLogos.Prefix(m.Competition, HomePage.NmLine(friendly ? "Friendly" : $"{EuroCompetition.KindName(m.Competition)} · {EuroCompetition.MatchLabel(m)}", "nm-sub"), 18, Justify.Center));   // yarışmanın logosu adın solunda
            bool neutral = DomesticCup.IsNeutral(m);
            string venue = neutral ? DomesticCup.NeutralVenue + " (neutral)" : string.IsNullOrEmpty(h?.StadiumName) ? (h?.Name ?? "?") + " Arena" : h.StadiumName;
            int cap = neutral ? DomesticCup.NeutralCapacity : h?.Stadium?.Capacity ?? 0;
            mid.Add(HomePage.NmLine($"⌂ {venue}  ·  {(m.Attendance > 0 ? $"{(showScore ? "attendance" : "expected attendance")} {m.Attendance:N0}" : $"capacity {cap:N0}")}", "nm-sub"));
            card.Add(mid);
            var rb = ClubLogos.Badge(a, 80, 24); rb.style.marginLeft = 16; rb.style.flexShrink = 0; card.Add(rb);
            return card;
        }
    }

    /// <summary>Gelen kutusu gövdesi: "\n\n" paragraf ayırır, **çift yıldız** vurgudur (kalın, vurgu rengi), oyuncu/kulüp adları tıklanır (NameLinks).
    /// Zengin metin kullanılmaz: her paragraf akış düzeninde (satır, sarmalı) kelime kelime Label'lardan kurulur; ad parçası tek Label'dır (satır içinde bölünmez),
    /// "link" sınıfıyla üstüne gelince turuncu olur, tıklanınca sayfa açılır. Vurgulu parçalar "strong" sınıfı alır.</summary>
    public static class InboxFormat
    {
        public static string[] Paragraphs(string body)
        {
            var paras = (body ?? "").Replace("\r\n", "\n").Split(new[] { "\n\n" }, System.StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            if (paras.Length == 1 && paras[0].Length > 220) { var two = SplitLong(paras[0]); if (two != null) return two; }   // eski kayıttaki tek paragraflık mesaj: ortaya en yakın cümle sonundan ikiye böl
            return paras;
        }

        /// <summary>Paragraf işareti taşımayan uzun metni (eski kayıtlar) ortaya en yakın cümle sınırından ikiye böler; en az üç cümle yoksa null.</summary>
        private static string[] SplitLong(string text)
        {
            var cuts = new List<int>();
            for (int i = 1; i < text.Length - 2; i++)
                if ((text[i] == '.' || text[i] == '!' || text[i] == '?') && text[i + 1] == ' ' && char.IsUpper(text[i + 2])) cuts.Add(i + 1);
            if (cuts.Count < 2) return null;
            int mid = text.Length / 2, best = cuts.OrderBy(c => System.Math.Abs(c - mid)).First();
            return new[] { text.Substring(0, best).Trim(), text.Substring(best).Trim() };
        }

        public static void Fill(VisualElement host, string body, string paraClass)
        {
            host.Clear();
            var world = GameBootstrap.Instance?.Session?.World;
            foreach (var para in Paragraphs(body))
            {
                if (para.StartsWith("|")) { host.Add(Table(para)); continue; }   // tablo paragrafı: her satır "| hücre | hücre |" (kombine satışı)
                // Tek satır sonu = satır başı (liste: sakatlık raporu, ikame haberi — her kayıt kendi satırında); boş satır paragraf ayırır (Paragraphs)
                var lines = para.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                // alt alta form satırları (maç öncesi mesajı: "<Kulüp> form: W D L …", iki takım): satır başları aynı genişliğe getirilir — kutular iki satırda da aynı yerden başlar (uzun ada göre)
                var leads = lines.Count(x => x.IndexOf(" form:", System.StringComparison.OrdinalIgnoreCase) >= 0) >= 2 ? new List<VisualElement>() : null;
                for (int li = 0; li < lines.Length; li++)
                {
                    var flow = new VisualElement(); flow.AddToClassList("inbox-flow");
                    if (lines.Length == 1) flow.AddToClassList(paraClass);
                    else { flow.AddToClassList(paraClass); flow.style.marginBottom = li == lines.Length - 1 ? 12 : 2; }   // listenin satırları sık, listeden sonra paragraf boşluğu
                    host.Add(flow);
                    FillLine(flow, lines[li], world, leads);
                }
                AlignLeads(leads);
            }
        }

        /// <summary>Bir satırı kelime kelime döker: ** vurgu, oyuncu / kulüp adları tıklanır (NameLinks). Form satırı ("form:" geçen satır): "form:"un ya da bir kulüp adının hemen ardından gelen
        /// tek harfli W / D / L kelimeleri Home'daki gibi renkli kutu olur (FormChip — W yeşil, D sarı, L kırmızı; ardındaki nokta / virgül kutudan sonra yazılır).</summary>
        private static void FillLine(VisualElement flow, string para, Core.Model.World world, List<VisualElement> leads = null)
        {
            {
                // ** işaretleri sökülür, vurgu maskesi karakter karakter tutulur
                var sb = new System.Text.StringBuilder(para.Length); var strong = new List<bool>(para.Length); bool on = false;
                for (int i = 0; i < para.Length; i++)
                {
                    if (para[i] == '*' && i + 1 < para.Length && para[i + 1] == '*') { on = !on; i++; continue; }
                    sb.Append(para[i] == '\n' ? ' ' : para[i]); strong.Add(on);
                }
                string plain = sb.ToString(); int pos = 0;
                bool formLine = plain.IndexOf("form:", System.StringComparison.OrdinalIgnoreCase) >= 0, formNext = false;   // form satırı: sıradaki W / D / L kutu olur
                // form satırının başı (kulüp adı + "form:") kendi kutusuna konur: genişliği alt alta gelen öbür form satırıyla eşitlenir (AlignLeads); "form:"dan / ilk kutudan sonrası yine satırın kendisine eklenir
                VisualElement into = flow;
                if (formLine && leads != null) { into = new VisualElement(); into.AddToClassList("inbox-form-lead"); flow.Add(into); leads.Add(into); }
                foreach (var seg in NameLinks.Segments(plain, world))
                {
                    if (seg.LinkId != null)
                    {
                        bool sp = SpaceAfter(plain, pos + seg.Len);
                        var club = seg.LinkId.StartsWith("c:") && int.TryParse(seg.LinkId.Substring(2), out int cid) ? world?.GetClub(cid) : null;
                        if (club != null) into.Add(ClubChip(club, seg.Text, seg.LinkId, sp));   // kulüp: amblem + kalın, bir tık büyük ad, kulübün renginde
                        else { var w = Word(seg.Text, strong[pos], sp); NameLinks.Attach(w, seg.LinkId); into.Add(w); }
                        formNext = formLine && club != null;
                        pos += seg.Len; continue;   // kulüp adı kısa yazılır: kaynaktaki (tam ad) uzunluk kadar ilerlenir
                    }
                    int i = 0;
                    while (i < seg.Text.Length)
                    {
                        if (seg.Text[i] == ' ') { i++; continue; }
                        int e = i; while (e < seg.Text.Length && seg.Text[e] != ' ' && strong[pos + e] == strong[pos + i]) e++;   // kelime: boşluğa ya da vurgu sınırına kadar
                        string word = seg.Text.Substring(i, e - i); bool sp = SpaceAfter(plain, pos + e);
                        if (formNext && FormChip(flow, word, sp)) { into = flow; i = e; continue; }   // form harfi: renkli kutu (dizi sürer)
                        into.Add(Word(word, strong[pos + i], sp));
                        formNext = formLine && word.Equals("form:", System.StringComparison.OrdinalIgnoreCase);
                        if (formNext) into = flow;   // satır başı "form:" ile biter
                        i = e;
                    }
                    pos += seg.Text.Length;
                }
            }
        }

        /// <summary>Tablo paragrafı: satırlar "|" ile ayrılmış hücreler; ilk satır başlık (küçük, soluk), "Total" ile başlayan son satır kalın (vurgu rengi; başlığı "Income" olan tabloda yeşil,
        /// "Expenditure" olanda kırmızı — aylık finans raporu). İlk sütun geniş ve sola, diğerleri sağa yaslı.</summary>
        private static VisualElement Table(string para)
        {
            var box = new VisualElement(); box.AddToClassList("inbox-table");
            var lines = para.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("|")).ToList();
            string head = lines.Count > 0 ? lines[0].Trim('|').Split('|')[0].Trim() : "";
            if (head == "Income") box.AddToClassList("income"); else if (head == "Expenditure") box.AddToClassList("expense");   // toplam satırı: gelir yeşil, gider kırmızı
            for (int li = 0; li < lines.Count; li++)
            {
                var cells = lines[li].Trim('|').Split('|').Select(c => c.Trim()).ToList();
                var row = new VisualElement(); row.AddToClassList("inbox-trow");
                if (li == 0) row.AddToClassList("head"); else if (li == lines.Count - 1 && cells.Count > 0 && cells[0].StartsWith("Total")) row.AddToClassList("total");
                for (int ci = 0; ci < cells.Count; ci++) { var l = new Label(ClubNames.Shorten(GameBootstrap.Instance?.World, cells[ci])); l.AddToClassList("inbox-tcell"); if (ci == 0) l.AddToClassList("first"); row.Add(l); }
                box.Add(row);
            }
            return box;
        }

        /// <summary>Alt alta form satırlarının başlarını (kulüp adı + "form:") en geniş olanın genişliğine getirir: form kutuları bütün satırlarda aynı yerden başlar. Genişlikler ilk yerleşimde
        /// ölçülür (yazı boyu ve ölçek ne olursa olsun), bir kez uygulanır.</summary>
        private static void AlignLeads(List<VisualElement> leads)
        {
            if (leads == null || leads.Count < 2) return;
            bool done = false;
            void Fit(GeometryChangedEvent _)
            {
                if (done) return;
                float max = 0; foreach (var l in leads) { float w = l.layout.width; if (float.IsNaN(w) || w <= 0) return; if (w > max) max = w; }   // hepsi ölçülünce
                done = true; float fit = (float)System.Math.Ceiling(max); foreach (var l in leads) l.style.minWidth = fit;
            }
            foreach (var l in leads) l.RegisterCallback<GeometryChangedEvent>(Fit);
        }

        private static bool SpaceAfter(string text, int idx) => idx >= text.Length || text[idx] == ' ';

        /// <summary>Form harfi (W / D / L, ardında en çok bir nokta / virgül / noktalı virgül): Home'daki form kutusunun aynısı (USS .form-chip, mesajda .inbox-form-chip ile bir tık büyük); değilse false.</summary>
        private static bool FormChip(VisualElement flow, string word, bool spaceAfter)
        {
            if (word.Length < 1 || word.Length > 2 || "WDL".IndexOf(word[0]) < 0 || (word.Length == 2 && ".,;".IndexOf(word[1]) < 0)) return false;
            char r = word[0];
            var chip = new Label(r.ToString()); chip.AddToClassList("form-chip"); chip.AddToClassList(r == 'W' ? "w" : r == 'D' ? "d" : "l"); chip.AddToClassList("inbox-form-chip");
            flow.Add(chip);
            if (word.Length == 2) flow.Add(Word(word.Substring(1), false, spaceAfter));
            return true;
        }

        /// <summary>Metindeki kulüp adı: önünde amblem (ClubBadge px), ad BEYAZ ve kalın, metinden bir tık büyük (USS .inbox-club-name; karar: kulübün renginde değil); tıklanınca kulüp sayfası,
        /// üstüne gelince vurgu rengi (Accent). Tek parçadır (satır içinde bölünmez).</summary>
        private static VisualElement ClubChip(Club c, string text, string linkId, bool spaceAfter)
        {
            var chip = new VisualElement(); chip.AddToClassList("inbox-club"); if (!spaceAfter) chip.AddToClassList("tight");
            var bd = ClubLogos.Badge(c, ClubBadge); bd.AddToClassList("inbox-club-badge"); chip.Add(bd);
            var nm = new Label(text) { pickingMode = PickingMode.Ignore }; nm.AddToClassList("inbox-club-name"); nm.style.color = Color.white; chip.Add(nm);
            NameLinks.Attach(chip, linkId);
            chip.RegisterCallback<MouseEnterEvent>(_ => nm.style.color = Page.Accent);
            chip.RegisterCallback<MouseLeaveEvent>(_ => nm.style.color = Color.white);
            return chip;
        }
        private const float ClubBadge = 20f;

        /// <summary>Akıştaki bir kelime: sonrasında boşluk yoksa (noktalama, parantez) sağ aralığı sıfır ("tight").</summary>
        private static Label Word(string text, bool strong, bool spaceAfter)
        {
            var l = new Label(text); l.AddToClassList("inbox-word"); if (strong) l.AddToClassList("strong"); if (!spaceAfter) l.AddToClassList("tight");
            return l;
        }
    }

    /// <summary>Puan tablosu bileşeni (Home ve Competitions kullanır).</summary>
    public static class LeagueTable
    {
        public sealed class Row { public int Rank; public int ClubId; public string Name; public int P, W, D, L, GF, GA, Pts; public bool Mine, Human; public int GD => GF - GA; }

        public static List<Row> Compute(Core.Model.World world, int myClubId) => Compute(world, myClubId, world.SuperLigClubs, world.Fixture.Matches);

        /// <summary>Herhangi bir lig tablosu (Premier League ya da Championship): kulüpler + o ligin maçları.</summary>
        /// <summary>Kulübün ekrandaki kısa adı (puan cetvelindeki gibi: "Tottenham", "Wolves") — Core.Model.ClubNames.Short.</summary>
        public static string Short(string name) => ClubNames.Short(name);

        /// <param name="live">Canlı skorlar (LATEST SCORES): dünyada henüz oynanmamış günün maçları o anki skorlarıyla, sanki bitmiş gibi sayılır (maç ekranındaki canlı tabloyla aynı kural). null = yalnız oynanmışlar.</param>
        public static List<Row> Compute(Core.Model.World world, int myClubId, IEnumerable<Core.Model.Club> clubs, IEnumerable<Match> matches, IEnumerable<(int home, int away, int hg, int ag)> live = null)
        {
            var rows = clubs.ToDictionary(c => c.Id, c => new Row { ClubId = c.Id, Name = c.Name, Mine = c.Id == myClubId, Human = c.IsHuman });
            void Add(int hId, int aId, int hg, int ag)
            {
                if (!rows.TryGetValue(hId, out var h) || !rows.TryGetValue(aId, out var a)) return;
                h.P++; a.P++; h.GF += hg; h.GA += ag; a.GF += ag; a.GA += hg;
                if (hg > ag) { h.W++; a.L++; h.Pts += 3; }
                else if (hg < ag) { a.W++; h.L++; a.Pts += 3; }
                else { h.D++; a.D++; h.Pts++; a.Pts++; }
            }
            foreach (var m in matches.Where(m => m.Played)) Add(m.HomeClubId, m.AwayClubId, m.HomeGoals, m.AwayGoals);
            if (live != null) foreach (var (hId, aId, hg, ag) in live) Add(hId, aId, hg, ag);
            var list = rows.Values.OrderByDescending(r => r.Pts).ThenByDescending(r => r.GD).ThenByDescending(r => r.GF).ThenBy(r => r.Name).ToList();
            for (int i = 0; i < list.Count; i++) list[i].Rank = i + 1;
            return list;
        }

        /// <summary>Sonuç sütunu olmayan hücre (ResultsHover bağlanmaz).</summary>
        public const char NoResult = '\0';
        private static VisualElement _resHover;   // penceresi açık olan W / D / L hücresi

        /// <summary>Puan cetvelinin W / D / L hücresi (lig tabloları ve Avrupa kupası lig evresi tabloları): üstüne gelince o kulübün kazandığı / berabere bitirdiği / kaybettiği maçların
        /// kartı açılır (ResultsCard; UIShell.ShowHoverCard — çalışma zamanında ipucu balonu çıkmaz). Hücrenin kulübü bağlamada userData'ya yazılır (satırlar yeniden kullanılır).
        /// Sayı 0 ise pencere açılmaz. İmleç hücreden çıkınca ya da hücre panelden ayrılınca (canlı tablo yeniden kurulur) kapanır.</summary>
        public static void ResultsHover(Label cell, char res, Core.Model.World world, IEnumerable<Match> matches, IEnumerable<(int home, int away, int hg, int ag)> live)
        {
            void Off() { if (_resHover != cell) return; _resHover = null; UIShell.Instance?.HideHover(); }
            cell.RegisterCallback<MouseEnterEvent>(_ =>
            {
                if (!(cell.userData is int id)) return;
                var rows = Results(world, id, res, matches, live);
                if (rows.Count == 0) return;
                float screenH = cell.panel?.visualTree.resolvedStyle.height ?? 0; if (float.IsNaN(screenH) || screenH <= 0) screenH = Screen.height;
                var card = ResultsCard(world, id, res, rows, screenH, out float w, out float h);
                _resHover = cell; UIShell.Instance?.ShowHoverCard(cell, card, w, h);
            });
            cell.RegisterCallback<MouseLeaveEvent>(_ => Off());
            cell.RegisterCallback<DetachFromPanelEvent>(_ => Off());
        }

        /// <summary>Kulübün sonucu res ('W' / 'D' / 'L') olan maçları, tarih sırasıyla: (rakip, kendi golü, rakibin golü, ev sahibi miydi, canlı mı). Canlı skorlar (live) tablodaki sayıyla aynı
        /// kuralla, oynanmışlardan sonra eklenir. Öyle maç yoksa boş liste.</summary>
        public static List<(int opp, int gf, int ga, bool home, bool live)> Results(Core.Model.World world, int clubId, char res, IEnumerable<Match> matches, IEnumerable<(int home, int away, int hg, int ag)> live)
        {
            var rows = new List<(int, int, int, bool, bool)>();
            void Add(int hId, int aId, int hg, int ag, bool isLive)
            {
                if (hId != clubId && aId != clubId) return;
                bool home = hId == clubId; int mine = home ? hg : ag, theirs = home ? ag : hg;
                if ((mine > theirs ? 'W' : mine < theirs ? 'L' : 'D') != res) return;
                rows.Add((home ? aId : hId, mine, theirs, home, isLive));
            }
            if (matches != null) foreach (var m in matches.Where(m => m.Played).OrderBy(m => m.Date)) Add(m.HomeClubId, m.AwayClubId, m.HomeGoals, m.AwayGoals, false);
            if (live != null) foreach (var (hId, aId, hg, ag) in live) Add(hId, aId, hg, ag, true);
            return rows;
        }

        /// <summary>W / D / L kartının ölçüleri (px): kart kenar payı, başlık (amblem), ayırıcı payı, satır boyu, sütun eni ve sütun arası. Kartın boyu bunlardan hesaplanır (yerleşim beklenmez).</summary>
        private const float RcPad = 14f, RcHead = 56f, RcSep = 21f, RcRow = 30f, RcCol = 300f, RcColGap = 14f, RcBadge = 48f, RcOppBadge = 22f;

        /// <summary>W / D / L KARTI (FM düzeni): üstte kulübün amblemi, adı ve altında soluk "19 games won" / "3 games drawn" / "5 games lost"; ince çizgi; altında maç başına bir satır —
        /// skor KULÜBÜN gözünden (kendi golü önce: deplasmanda 3-1 kazandıysa "3-1"), H / A (evinde mi), rakibin amblemi ve kısa adı (insan menajerin kulübü mor); canlı sayılan maçta sağda LIVE.
        /// Satırlar tarih sırasıyla, biri açık biri koyu zeminde. Ekrana sığmayan liste yan yana sütunlara bölünür (sütun başına ekranın aldığı kadar satır). w / h: kartın eni ve boyu.</summary>
        public static VisualElement ResultsCard(Core.Model.World world, int clubId, char res, List<(int opp, int gf, int ga, bool home, bool live)> rows, float screenH, out float w, out float h)
        {
            var club = world.GetClub(clubId);
            var card = new VisualElement(); card.AddToClassList("rc-card");
            var head = new VisualElement(); head.AddToClassList("rc-head");
            var bd = ClubLogos.Badge(club, RcBadge); bd.AddToClassList("rc-badge"); head.Add(bd);
            var titles = new VisualElement(); titles.AddToClassList("rc-titles");
            var name = new Label(club?.DisplayName ?? "?"); name.AddToClassList("rc-title"); titles.Add(name);
            var sub = new Label($"{rows.Count} {(rows.Count == 1 ? "game" : "games")} {(res == 'W' ? "won" : res == 'L' ? "lost" : "drawn")}"); sub.AddToClassList("rc-sub"); titles.Add(sub);
            head.Add(titles); card.Add(head);
            var sep = new VisualElement(); sep.AddToClassList("rc-sep"); card.Add(sep);

            float fixedH = 2 * RcPad + RcHead + RcSep + 2;   // +2: kartın kenar çizgisi
            int perCol = Mathf.Max(6, Mathf.FloorToInt((screenH - 8f - fixedH) / RcRow));
            int cols = Mathf.Max(1, Mathf.CeilToInt(rows.Count / (float)perCol)); perCol = Mathf.CeilToInt(rows.Count / (float)cols);   // sütunlar dengeli dolar
            var body = new VisualElement(); body.AddToClassList("rc-cols");
            for (int c = 0; c < cols; c++)
            {
                var col = new VisualElement(); col.AddToClassList("rc-col"); col.style.width = RcCol; if (c > 0) col.style.marginLeft = RcColGap;
                for (int i = c * perCol; i < Mathf.Min(rows.Count, (c + 1) * perCol); i++)
                {
                    var r = rows[i]; var opp = world.GetClub(r.opp);
                    var row = new VisualElement(); row.AddToClassList("rc-row"); if ((i - c * perCol) % 2 == 0) row.AddToClassList("alt");
                    var sc = new Label($"{r.gf}-{r.ga}"); sc.AddToClassList("rc-score"); row.Add(sc);
                    var ha = new Label(r.home ? "H" : "A"); ha.AddToClassList("rc-ha"); row.Add(ha);
                    var ob = ClubLogos.Badge(opp, RcOppBadge); ob.AddToClassList("rc-opp-badge"); row.Add(ob);
                    var on = new Label(opp?.DisplayName ?? "?"); on.AddToClassList("rc-opp"); if (opp != null && opp.IsHuman) on.AddToClassList("mine"); row.Add(on);
                    if (r.live) { var lv = new Label("LIVE"); lv.AddToClassList("rc-live"); row.Add(lv); }
                    col.Add(row);
                }
                body.Add(col);
            }
            card.Add(body);
            w = 2 * RcPad + 2 + cols * RcCol + (cols - 1) * RcColGap;
            h = fixedH + perCol * RcRow;
            return card;
        }

        /// <summary>Tam tablonun sütun eni toplamı (POS 40 · TEAM 220 · P W D L 4 × 36 · GF GA GD 3 × 40 · PTS 44 = 568 px) ve sayfanın sağ sütununda onu taşıyan panelin eni (LATEST SCORES, MATCH DAY):
        /// 568 + widget kenarları (22) + TEAM'in esneme payı (50). 520 px'lik panelde tablo sığmıyordu (yatay kaydırma); fill ile TEAM sütunu kalan yeri alır.</summary>
        public const float FullWidth = 568f, PanelWidth = 640f;

        /// <summary>Maç günü sayfalarının (MATCH DAY, LATEST SCORES) sağdaki tablosu: kendi maçımın yarışması — Premier League, Championship ya da Avrupa kupasının LİG EVRESİ (maçım o kupanın lig evresindeyse);
        /// FA Cup, Avrupa eleme turu, hazırlık maçı ya da maçım yoksa Premier League. Döner: başlık, Avrupa kupası (lig evresiyse, yoksa null), lig kulüpleri ve maçları (Avrupa'da null).
        /// Eskiden yalnız Championship ayrılıyordu: Avrupa günü de Premier League tablosu çıkıyordu.</summary>
        public static (string title, EuroCompetition euro, IEnumerable<Core.Model.Club> clubs, IEnumerable<Match> matches) ForDay(Core.Model.World world, Match mine)
        {
            if (mine != null && mine.Competition == CompetitionKind.Championship && world.ChampionshipFixture != null) return ("CHAMPIONSHIP TABLE", null, world.ChampionshipClubs, world.ChampionshipFixture.Matches);
            if (mine != null && (mine.Competition == CompetitionKind.ChampionsLeague || mine.Competition == CompetitionKind.EuropaLeague))
            {
                var ec = world.EuroCompetitions.FirstOrDefault(c => c.Kind == mine.Competition);
                if (ec != null && ec.League.Contains(mine)) return ($"{ec.Name.ToUpperInvariant()} — LEAGUE PHASE", ec, null, null);
            }
            return ("PREMIER LEAGUE TABLE", null, world.SuperLigClubs, world.Fixture.Matches);
        }

        /// <param name="compact">Home widget'ı için dar sürüm: POS · TEAM · P · GD · PTS.</param>
        public static VisualElement Build(Core.Model.World world, int myClubId, bool compact = false) => Build(world, myClubId, compact, world.SuperLigClubs, world.Fixture.Matches, 0);

        /// <summary>Lig tablosu (genel): kulüpler + maçlar; maxRows > 0 ise yalnız ilk n satır (özet). narrow: Competitions sütunları için dar sürüm (FM düzeni) — POS · TEAM (kısa ad, sütun esner) · P W D L · GD · PTS, ~320 px.</summary>
        /// <param name="fill">TEAM sütunu esner (paneli doldurur; PanelWidth'li sağ sütunlar).</param>
        /// <param name="results">false: W / D / L hücrelerinde maç kartı açılmaz (Competitions sayfası — orada maç sonucu yok).</param>
        public static VisualElement Build(Core.Model.World world, int myClubId, bool compact, IEnumerable<Core.Model.Club> clubs, IEnumerable<Match> matches, int maxRows, bool narrow = false, IEnumerable<(int home, int away, int hg, int ag)> live = null, bool fill = false, bool results = true)
        {
            var rows = Compute(world, myClubId, clubs, matches, live);
            if (maxRows > 0 && rows.Count > maxRows) rows = rows.Take(maxRows).ToList();
            return BuildRows(world, rows, results ? matches : null, results ? live : null, compact, narrow, fill);
        }

        /// <summary>Arşivlenmiş son tablonun satırları (arka plan liginin biten sezonu — SeasonArchive.Leagues; tasarım §2.11): saklanan sırayla, maçlar olmadan.</summary>
        public static List<Row> FromArchive(Core.Model.World world, int myClubId, IEnumerable<LeagueRow> table)
        {
            var list = new List<Row>();
            foreach (var t in table)
            {
                var c = world.GetClub(t.ClubId);
                list.Add(new Row { Rank = list.Count + 1, ClubId = t.ClubId, Name = c?.Name ?? "—", P = t.P, W = t.W, D = t.D, L = t.L, GF = t.GF, GA = t.GA, Pts = t.Pts, Mine = t.ClubId == myClubId, Human = c?.IsHuman == true });
            }
            return list;
        }

        /// <summary>Lig tablosu, hazır satırlardan (sıra satırların sırasıdır). matches null olabilir: W / D / L hücrelerinde maç kartı açılmaz (arşivlenmiş arka plan ligi).</summary>
        public static VisualElement BuildRows(Core.Model.World world, List<Row> rows, IEnumerable<Match> matches, IEnumerable<(int home, int away, int hg, int ag)> live, bool compact, bool narrow, bool fill)
        {
            var cols = new Columns();
            float k = narrow ? 0.67f : 1f;   // dar sürümde sayı sütunları ~2/3
            void Col(string name, string title, float w, System.Func<Row, string> f, bool center = true, char res = NoResult)
            {
                var c = new Column { name = name, title = title, width = Mathf.Round(w * k) };
                SquadPage.Header(c, center);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); if (res != NoResult) ResultsHover(l, res, world, matches, live); return l; };
                c.bindCell = (e, i) => { var l = (Label)e; l.text = f(rows[i]); l.userData = rows[i].ClubId; l.EnableInClassList("human", rows[i].Human); l.EnableInClassList("mine", rows[i].Mine); };
                cols.Add(c);
            }
            Col("pos", "POS", 40, r => r.Rank.ToString());
            {
                var c = new Column { name = "team", title = "TEAM", width = narrow ? 118 : compact ? 200 : 220, stretchable = narrow || fill };
                SquadPage.Header(c, false);
                c.makeCell = ClubLogos.TeamCell;
                c.bindCell = (e, i) => { ClubLogos.Bind(e, world.GetClub(rows[i].ClubId), Short(rows[i].Name)); e.EnableInClassList("human", rows[i].Human); e.EnableInClassList("mine", rows[i].Mine); };
                cols.Add(c);
            }
            Col("p", "P", 36, r => r.P.ToString());
            if (!compact)
            {
                Col("w", "W", 36, r => r.W.ToString(), res: 'W'); Col("d", "D", 36, r => r.D.ToString(), res: 'D'); Col("l", "L", 36, r => r.L.ToString(), res: 'L');   // üstüne gelince: o maçlar (ResultsHover)
                if (!narrow) { Col("gf", "GF", 40, r => r.GF.ToString()); Col("ga", "GA", 40, r => r.GA.ToString()); }
            }
            Col("gd", "GD", narrow ? 45 : 40, r => r.GD.ToString()); Col("pts", "PTS", narrow ? 48 : 44, r => r.Pts.ToString());   // dar sürümde ×0,67 → 30 / 32
            var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 27, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly, selectionType = SelectionType.Single };
            SquadPage.FixHeader(lv);   // başlık satırı: dikey ortalı, 28 px (Unity varsayılanı yazıyı alta yaslıyordu)
            lv.style.height = 27 * rows.Count + 28 + 6;
            lv.tooltip = "Click a team to view its squad";
            // Takıma tıklama → kulüp kadrosu (kendi kulübümüzse Squad menüsü). Liste yeniden çizileceği için bir sonraki karede.
            lv.selectionChanged += objs =>
            {
                var r = objs.OfType<Row>().FirstOrDefault();
                if (r != null) lv.schedule.Execute(() => UIShell.Instance.OpenClub(world.GetClub(r.ClubId)));
            };
            return lv;
        }
    }
}
