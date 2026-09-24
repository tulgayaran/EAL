using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Home: alt sekme yok. Şema 2'deki 10 widget: NEXT MATCH · TEAM NEWS · FIXTURES / LEAGUE TABLE · PLAYER STATS · TEAM STATS ·
    /// TARGETS · PROMISES · FINANCE · TRAINING. Verisi olanlar dolu; olmayanlar yer tutucu (ilgili sistem gelince dolacak).
    /// </summary>
    public sealed class HomePage : Page
    {
        public override string Id => "home";
        public override string Title => "Home";
        public override string Icon => "⌂";

        public override VisualElement Build(string tab)
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page");
            var root = scroll.contentContainer;

            // Satır 1: NEXT MATCH (2 sütun) · TEAM NEWS · FIXTURES
            root.Add(Row(NextMatchWidget(2f), TeamNewsWidget(), FixturesWidget()));

            // Satır 2: LEAGUE TABLE (uzun) · PLAYER STATS / TEAM STATS · FINANCE & SALARY (geniş, FM gibi) / TRAINING
            // (Targets ve Promises widget'ları alınmadı — karar 2026-09-12; yerini Finance aldı)
            root.Add(Row(
                LeagueTableWidget(),
                Stack(1f, PlayerStatsWidget(), TeamStatsWidget()),
                Stack(1.35f, FinanceWidget(),
                    PlaceholderWidget("TRAINING", "Weekly schedule: —", "Tactical style: —", "Worst training performance (last 7 days): —", "", "Arrives with the Training screen"))));
            return scroll;
        }

        private Match NextMatch() => World.MatchesOf(MyClub.Id).Where(m => !m.Played).OrderBy(m => m.Date).FirstOrDefault();

        private VisualElement NextMatchWidget(float grow)
        {
            var w = Widget("NEXT MATCH", out var body, grow);
            var next = NextMatch();
            if (next == null) { body.Add(Line("No fixtures", "muted")); return w; }
            var h = World.GetClub(next.HomeClubId); var a = World.GetClub(next.AwayClubId);
            var opp = h.Id == MyClub.Id ? a : h;
            int days = (next.Date - World.Calendar.Today).Days;
            var table = LeagueTable.Compute(World, MyClub.Id);
            string Pos(int id) { var r = table.FirstOrDefault(x => x.ClubId == id); return r == null ? "—" : Ordinal(r.Rank); }
            body.Add(Line($"{h.Name}  v  {a.Name}", "hdr-strong"));
            body.Add(Line($"{next.Date.ToString("dddd, d MMMM yyyy", Ui)}  ·  {(next.IsLeague ? "15:00" : "20:00")}  ·  {(days == 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days")}"));
            body.Add(Line(next.IsLeague ? $"Süper Lig · Matchday {next.Round}  ·  {Pos(h.Id)} v {Pos(a.Id)}" : $"{EuroCompetition.KindName(next.Competition)} · {EuroCompetition.MatchLabel(next)}", "muted"));
            body.Add(Line($"{(h.Id == MyClub.Id ? "Home" : "Away")}  ·  Stadium: —  ·  Weather: —", "muted"));
            body.Add(Line($"Opposing manager: {(string.IsNullOrEmpty(opp.ManagerName) ? "—" : opp.ManagerName)}  ·  {(opp.IsHuman ? "human manager" : "AI")}", "muted"));
            body.Add(Line("Previous meetings: —", "muted"));
            return w;
        }

        private VisualElement TeamNewsWidget()
        {
            var w = Widget("TEAM NEWS", out var body, 1f);
            var next = NextMatch();
            if (next == null) { body.Add(Line("—", "muted")); return w; }
            var opp = World.GetClub(next.HomeClubId == MyClub.Id ? next.AwayClubId : next.HomeClubId);
            foreach (var c in new[] { opp, MyClub })
            {
                var inj = World.PlayersOf(c).Where(p => p.Injured).Select(p => p.Name).ToList();
                body.Add(Line(c.Name, "tiny-title"));
                body.Add(Line(inj.Count == 0 ? "No injuries" : "Injured: " + string.Join(", ", inj), inj.Count == 0 ? "muted" : "attr-lo"));
                body.Add(Line("Suspended: — (cards arrive with the match engine)", "muted"));
            }
            return w;
        }

        private VisualElement FixturesWidget()
        {
            var w = Widget("FIXTURES", out var body, 1f);
            var all = World.MatchesOf(MyClub.Id).ToList();
            var recent = all.Where(m => m.Played).TakeLast(3).ToList();
            var upcoming = all.Where(m => !m.Played).Take(6 - recent.Count).ToList();
            foreach (var m in recent.Concat(upcoming))
            {
                bool home = m.HomeClubId == MyClub.Id;
                var opp = World.GetClub(home ? m.AwayClubId : m.HomeClubId);
                string res = m.Played ? $"{m.HomeGoals}-{m.AwayGoals}" : m.Competition == CompetitionKind.SuperLig ? "SL" : m.Competition == CompetitionKind.EuropaLeague ? "EL" : "CL";
                body.Add(Line($"{m.Date.ToString("dd/MM", Ui)}  {(home ? "H" : "A")}  {opp.Name}   {res}", m.Played ? null : "muted"));
            }
            if (recent.Count == 0 && upcoming.Count == 0) body.Add(Line("No fixtures", "muted"));
            return w;
        }

        private VisualElement LeagueTableWidget()
        {
            var w = Widget("LEAGUE TABLE", out var body, 0f);
            w.style.width = 470; w.style.flexShrink = 0;
            body.Add(Line("Position chart: — (after matches)", "muted"));
            body.Add(LeagueTable.Build(World, MyClub.Id, compact: true));
            return w;
        }

        private VisualElement PlayerStatsWidget()
        {
            var w = Widget("PLAYER STATS", out var body, 1f);
            var squad = World.PlayersOf(MyClub).ToList();
            if (squad.Count == 0) { body.Add(Line("Squad is empty (draft pending)", "muted")); return w; }
            string Top(System.Func<Core.Model.Player, double> f, string fmt)
            {
                var p = squad.OrderByDescending(f).First();
                return f(p) <= 0 ? "—" : $"{p.Name}  {f(p).ToString(fmt)}";
            }
            body.Add(KeyValue("Top scorer", Top(p => p.Goals, "0")));
            body.Add(KeyValue("Highest av. rating", Top(p => p.RecentRatings.Count == 0 ? 0 : p.AvgRating, "0.00")));
            body.Add(KeyValue("Most assists", Top(p => p.Assists, "0")));
            body.Add(KeyValue("Pass completion", "—"));
            body.Add(KeyValue("Player of the match", "—"));
            body.Add(KeyValue("Yellow cards", "—"));
            return w;
        }

        private VisualElement TeamStatsWidget()
        {
            var w = Widget("TEAM STATS", out var body, 1f);
            var row = LeagueTable.Compute(World, MyClub.Id).First(r => r.Mine);
            body.Add(KeyValue("Goals scored", $"{row.GF}  ({Ordinal(RankBy(r => r.GF, true))} in league)"));
            body.Add(KeyValue("Goals conceded", $"{row.GA}  ({Ordinal(RankBy(r => r.GA, false))} in league)"));
            body.Add(KeyValue("Cards", "—"));
            body.Add(KeyValue("Average attendance", "—"));
            return w;
        }

        private int RankBy(System.Func<LeagueTable.Row, int> f, bool desc)
        {
            var rows = LeagueTable.Compute(World, MyClub.Id);
            var ordered = desc ? rows.OrderByDescending(f).ToList() : rows.OrderBy(f).ToList();
            return ordered.FindIndex(r => r.Mine) + 1;
        }

        /// <summary>FM'in Finance &amp; Salary widget'ı: bakiye grafiği alanı, OVERALL BALANCE / PROFIT (LOSS) THIS SEASON, TRANSFER BUDGET (tek kasa), WAGE BILL (kadro yıllık maaş toplamı).</summary>
        private VisualElement FinanceWidget()
        {
            // Doğal yükseklik (grow 0): sütunda TRAINING ile eşit paylaşınca içerik sığmıyor, satırlar üst üste biniyordu (karar 2026-09-21); kalan boşluğu TRAINING alır
            var w = Widget("FINANCE & SALARY", out var body, 0f);
            w.style.flexShrink = 0;

            // Bakiye grafiği (finans sistemi gelince gerçek eğri; şimdilik eksenli boş alan)
            var chart = new VisualElement(); chart.AddToClassList("fin-chart"); chart.style.flexShrink = 0;
            var axis = new Label("Balance (Jul → Jun) — chart arrives with the finance system"); axis.AddToClassList("wline"); axis.AddToClassList("muted"); axis.AddToClassList("fin-chart-note");
            chart.Add(axis);
            body.Add(chart);

            // İki sütun: bakiye · kâr/zarar
            var two = new VisualElement(); two.AddToClassList("row"); two.style.flexShrink = 0;
            two.Add(BigStat("OVERALL BALANCE", Money(MyClub.Balance)));
            two.Add(BigStat("PROFIT / (LOSS) THIS SEASON", "—"));
            body.Add(two);

            body.Add(Line("TRANSFER BUDGET", "tiny-title"));
            body.Add(Line(Money(MyClub.TransferBudget), "hdr-strong"));
            body.Add(Line($"Loan taken: {(MyClub.Loan > 0 ? SuperLig.Core.Model.Money.Format(MyClub.Loan) + $" (interest {SuperLig.Core.Model.Money.Format(GameSession.LoanMonthlyInterest(MyClub))}/month — monthly expenses, finance system)" : "none")}  ·  transfer revenue made available: —", "muted"));

            long bill = World.PlayersOf(MyClub).Sum(p => p.Wage);
            body.Add(Line("WAGE BILL", "tiny-title"));
            body.Add(Line(Money(bill) + " p/a", "hdr-strong"));
            body.Add(Line("Paid from the transfer budget during the season  ·  " + Money(bill / 52) + " p/w", "muted"));
            body.Add(Line("Everyone starts with the same finances; numbers arrive with the finance system", "muted"));
            return w;
        }

        private static VisualElement BigStat(string title, string value)
        {
            var col = new VisualElement(); col.style.flexGrow = 1; col.style.flexBasis = 0;
            col.Add(Line(title, "tiny-title"));
            var v = Line(value, "hdr-strong"); v.style.fontSize = 15; col.Add(v);
            return col;
        }

        private static string Money(long v) => v == 0 ? "—" : SuperLig.Core.Model.Money.Format(v);   // € (eskiden £ ve tam rakam)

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

        public override VisualElement Build(string tab)
        {
            var root = new VisualElement(); root.AddToClassList("page"); root.AddToClassList("row");
            var msgs = Session.Inbox[Boot.LocalSeat].OrderByDescending(m => m.Date).ToList();

            var list = new ListView
            {
                itemsSource = msgs,
                fixedItemHeight = 48,
                selectionType = SelectionType.Single,
                makeItem = () =>
                {
                    var v = new VisualElement(); v.AddToClassList("inbox-row");
                    var t = new Label(); t.AddToClassList("inbox-title"); v.Add(t);
                    var s = new Label(); s.AddToClassList("inbox-meta"); v.Add(s);
                    return v;
                },
                bindItem = (v, i) =>
                {
                    var m = msgs[i];
                    var t = (Label)v[0]; t.text = m.Title; t.EnableInClassList("unread", !m.Read);
                    ((Label)v[1]).text = $"{m.Date.ToString("dd MMM yyyy", Ui)} · {m.Kind}";
                }
            };
            list.style.width = 320; list.style.marginRight = 10; list.style.flexShrink = 0; list.AddToClassList("panel");

            var detail = Panel(null, out var body); detail.style.flexGrow = 1;
            var title = new Label(); title.AddToClassList("page-title"); body.Add(title);
            var text = new Label(); text.AddToClassList("inbox-body"); body.Add(text);
            list.selectionChanged += sel =>
            {
                var m = sel.OfType<InboxMessage>().FirstOrDefault();
                if (m == null) return;
                m.Read = true; title.text = m.Title; text.text = m.Body ?? "";
                list.RefreshItems();
            };
            root.Add(list); root.Add(detail);
            if (msgs.Count > 0) list.SetSelection(0);
            return root;
        }
    }

    /// <summary>Puan tablosu bileşeni (Home ve Competitions kullanır).</summary>
    public static class LeagueTable
    {
        public sealed class Row { public int Rank; public int ClubId; public string Name; public int P, W, D, L, GF, GA, Pts; public bool Mine, Human; public int GD => GF - GA; }

        public static List<Row> Compute(Core.Model.World world, int myClubId)
        {
            var rows = world.SuperLigClubs.ToDictionary(c => c.Id, c => new Row { ClubId = c.Id, Name = c.Name, Mine = c.Id == myClubId, Human = c.IsHuman });
            foreach (var m in world.Fixture.Matches.Where(m => m.Played))
            {
                var h = rows[m.HomeClubId]; var a = rows[m.AwayClubId];
                h.P++; a.P++; h.GF += m.HomeGoals; h.GA += m.AwayGoals; a.GF += m.AwayGoals; a.GA += m.HomeGoals;
                if (m.HomeGoals > m.AwayGoals) { h.W++; a.L++; h.Pts += 3; }
                else if (m.HomeGoals < m.AwayGoals) { a.W++; h.L++; a.Pts += 3; }
                else { h.D++; a.D++; h.Pts++; a.Pts++; }
            }
            var list = rows.Values.OrderByDescending(r => r.Pts).ThenByDescending(r => r.GD).ThenByDescending(r => r.GF).ThenBy(r => r.Name).ToList();
            for (int i = 0; i < list.Count; i++) list[i].Rank = i + 1;
            return list;
        }

        /// <param name="compact">Home widget'ı için dar sürüm: POS · TEAM · P · GD · PTS.</param>
        public static VisualElement Build(Core.Model.World world, int myClubId, bool compact = false)
        {
            var rows = Compute(world, myClubId);
            var cols = new Columns();
            void Col(string name, string title, float w, System.Func<Row, string> f, bool center = true)
            {
                var c = new Column { name = name, title = title, width = w };
                SquadPage.Header(c, center);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); return l; };
                c.bindCell = (e, i) => { var l = (Label)e; l.text = f(rows[i]); l.EnableInClassList("human", rows[i].Human); l.EnableInClassList("mine", rows[i].Mine); };
                cols.Add(c);
            }
            Col("pos", "POS", 40, r => r.Rank.ToString());
            Col("team", "TEAM", compact ? 200 : 220, r => r.Name, false);
            Col("p", "P", 36, r => r.P.ToString());
            if (!compact)
            {
                Col("w", "W", 36, r => r.W.ToString()); Col("d", "D", 36, r => r.D.ToString()); Col("l", "L", 36, r => r.L.ToString());
                Col("gf", "GF", 40, r => r.GF.ToString()); Col("ga", "GA", 40, r => r.GA.ToString());
            }
            Col("gd", "GD", 40, r => r.GD.ToString()); Col("pts", "PTS", 44, r => r.Pts.ToString());
            var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 24, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly, selectionType = SelectionType.Single };
            SquadPage.FixHeader(lv);   // başlık satırı: dikey ortalı, 28 px (Unity varsayılanı yazıyı alta yaslıyordu)
            lv.style.height = 24 * rows.Count + 28 + 6;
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
