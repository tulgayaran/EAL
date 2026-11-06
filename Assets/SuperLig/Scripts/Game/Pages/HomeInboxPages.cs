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
            // FM düzeni: solda ev sahibi, sağda deplasman amblemi (büyük); ortada tarih, "Ev v Deplasman", sıralar, turnuva, stad · hava; altta MANAGER ve PREVIOUS MEETINGS
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 2;
            var lb = ClubLogos.Badge(h, 104, 30); lb.style.marginRight = 14; lb.style.flexShrink = 0; row.Add(lb);
            var mid = new VisualElement(); mid.style.flexGrow = 1; mid.style.flexBasis = 0; mid.style.alignItems = Align.Center;
            mid.Add(NmLine($"{next.Date.ToString("dddd d MMMM yyyy", Ui)}  ·  {(next.IsLeague ? "15:00" : "20:00")}  ({(days == 0 ? "today" : days == 1 ? "tomorrow" : $"{days} days")})", "nm-date"));
            mid.Add(NmRule());
            { var tl = new VisualElement(); tl.AddToClassList("row"); tl.style.alignItems = Align.Center; tl.style.justifyContent = Justify.Center;
              var hl = NmLine(h.Name, "nm-title"); hl.AddToClassList("link"); var hc = h; hl.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(hc)); tl.Add(hl);
              { var vl = NmLine("v", "nm-title"); vl.style.marginLeft = 12; vl.style.marginRight = 12; tl.Add(vl); }   // boşluk metinle değil kenar payıyla: UI Toolkit sondaki boşlukları yutuyordu ("Fener  vGirona")
              var al = NmLine(a.Name, "nm-title"); al.AddToClassList("link"); var ac = a; al.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(ac)); tl.Add(al);
              mid.Add(tl); }   // kulüp adları tıklanır → kulüp sayfası
            bool friendly = next.Competition == CompetitionKind.Friendly;
            mid.Add(NmLine(next.IsLeague ? $"{Pos(h.Id)} vs {Pos(a.Id)}" : friendly ? (h.Id == MyClub.Id ? "Home friendly" : "Away friendly") : EuroCompetition.MatchLabel(next), "nm-sub"));
            mid.Add(NmLine(next.IsLeague ? $"Premier League · Matchday {next.Round}" : friendly ? "Friendly" : EuroCompetition.KindName(next.Competition), "nm-sub"));
            bool neutral = DomesticCup.IsNeutral(next);   // FA Cup yarı final / final: Wembley (tarafsız)
            mid.Add(NmLine($"⌂ {(neutral ? DomesticCup.NeutralVenue + " (neutral)" : string.IsNullOrEmpty(h.StadiumName) ? h.Name + " Arena" : h.StadiumName)}     ☁ Weather —", "nm-sub"));
            // Stadın altında kapasite; maç günü (seyirci kesinleşince) gerçek sayı — tahmin yazılmaz
            { int cap = neutral ? DomesticCup.NeutralCapacity : h.Stadium?.Capacity ?? 0;
              mid.Add(NmLine($"Capacity {cap:N0}" + (next.Attendance > 0 ? $"  ·  Attendance {next.Attendance:N0}" : ""), "nm-sub")); }
            mid.Add(NmRule());
            var foot = new VisualElement(); foot.AddToClassList("row"); foot.style.alignSelf = Align.Stretch; foot.style.marginTop = 2;
            var mgr = new VisualElement(); mgr.style.flexGrow = 1; mgr.style.flexBasis = 0; mgr.style.alignItems = Align.Center;
            mgr.Add(NmLine("MANAGER", "nm-head")); mgr.Add(NmLine(string.IsNullOrEmpty(opp.ManagerName) ? "—" : opp.ManagerName + (opp.IsHuman ? "" : "  (AI)"), "nm-sub"));
            var prev = new VisualElement(); prev.style.flexGrow = 1; prev.style.flexBasis = 0; prev.style.alignItems = Align.Center;
            prev.Add(NmLine("PREVIOUS MEETINGS", "nm-head")); prev.Add(NmLine("—", "nm-sub"));
            foot.Add(mgr); foot.Add(prev);
            mid.Add(foot);
            row.Add(mid);
            var rb = ClubLogos.Badge(a, 104, 30); rb.style.marginLeft = 14; rb.style.flexShrink = 0; row.Add(rb);
            body.Add(row);
            return w;
        }

        private static Label NmLine(string text, string cls) { var l = new Label(text); l.AddToClassList("nm-line"); l.AddToClassList(cls); return l; }
        private static VisualElement NmRule() { var r = new VisualElement(); r.AddToClassList("nm-rule"); return r; }

        private VisualElement TeamNewsWidget()
        {
            var w = Widget("TEAM NEWS", out var body, 1f);
            var next = NextMatch();
            if (next == null) { body.Add(Line("—", "muted")); return w; }
            var opp = World.GetClub(next.HomeClubId == MyClub.Id ? next.AwayClubId : next.HomeClubId);
            foreach (var c in new[] { opp, MyClub })
            {
                var inj = World.PlayersOf(c).Where(p => p.Injury != null).OrderBy(p => p.Injury.Severity).Select(p => $"{p.Name} ({SuperLig.Core.Sim.Injuries.Label(p.Injury, World.Calendar.Today)})").ToList();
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
                string res = m.Played ? $"{m.HomeGoals}-{m.AwayGoals}" : m.Competition == CompetitionKind.SuperLig ? "PL" : m.Competition == CompetitionKind.EuropaLeague ? "EL" : "CL";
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

        /// <summary>PLAYER STATS: kulübümün lig (Premier League / Championship) sezon istatistiklerinin ilkleri — oyuncu başına yarışma kaydından (Player.CompStats; her maç sonunda yazılır):
        /// gol kralı, asist, en yüksek puan ortalaması (en az 3 puanlanmış maç), maçın oyuncusu, gol yemeden biten maç (kaleci), sarı kart. Satır tıklanınca oyuncu sayfası.</summary>
        private VisualElement PlayerStatsWidget()
        {
            var w = Widget("PLAYER STATS", out var body, 1f);
            var squad = World.PlayersOf(MyClub).ToList();
            if (squad.Count == 0) { body.Add(Line("Squad is empty (draft pending)", "muted")); return w; }
            int comp = (int)(MyClub.InChampionship ? CompetitionKind.Championship : CompetitionKind.SuperLig);
            string Top(System.Func<Core.Model.CompStats, double> f, string fmt, int minRated = 0)
            {
                Core.Model.Player best = null; double bv = 0;
                foreach (var p in squad) { var cs = p.StatsIn(comp); if (cs == null || cs.Rated < minRated) continue; double v = f(cs); if (v > bv) { bv = v; best = p; } }
                return best == null ? "—" : $"{best.Name}  {bv.ToString(fmt)}";
            }
            body.Add(KeyValue("Top scorer", Top(c => c.Goals, "0")));
            body.Add(KeyValue("Most assists", Top(c => c.Assists, "0")));
            body.Add(KeyValue("Highest av. rating", Top(c => c.AvgRating, "0.00", 3)));
            body.Add(KeyValue("Player of the match", Top(c => c.MotM, "0")));
            body.Add(KeyValue("Clean sheets", Top(c => c.CleanSheets, "0")));
            body.Add(KeyValue("Yellow cards", Top(c => c.Yellows, "0")));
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
        // Okunan mesaj yerinde kalır: koltuk başına son seçilen mesaj ve görülmüş yanıt bekleyen sorular — sayfa yeniden kurulunca (ağdan komut, gün ilerlemesi, yanıt) seçim ilk mesaja atlamaz;
        // yalnız YENİ gelen yanıt bekleyen soru öne geçer
        private static readonly Dictionary<int, InboxMessage> _lastSel = new Dictionary<int, InboxMessage>();
        private static readonly Dictionary<int, HashSet<InboxMessage>> _seenPending = new Dictionary<int, HashSet<InboxMessage>>();

        public override VisualElement Build(string tab)
        {
            var root = new VisualElement(); root.AddToClassList("page"); root.AddToClassList("row");
            int seat = Boot.LocalSeat;
            // En yeni en üstte, e-posta gibi: tarih azalan, aynı gün içinde de sonra gelen önce (OrderByDescending kararlıdır — aynı günün mesajları eklenme sırasında kalıyordu)
            var msgs = Session.Inbox[Boot.LocalSeat].Select((m, i) => (m, i)).OrderByDescending(x => x.m.Date).ThenByDescending(x => x.i).Select(x => x.m).ToList();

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
                    bool unread = !m.Read || m.Pending;   // yanıt bekleyen soru yanıtlanana kadar okunmamış görünür
                    var t = (Label)v[0]; t.text = m.Title; t.EnableInClassList("unread", unread);
                    v.EnableInClassList("unread", unread);   // okunmamış: mavi zemin, beyaz kalın başlık; okunmuş: gri başlık
                    var meta = (Label)v[1]; meta.text = $"{m.Date.ToString("dd MMM yyyy", Ui)} · {m.Kind}" + (m.Pending ? "  ·  RESPONSE REQUIRED" : m.RequiresResponse ? $"  ·  answered {(m.Answer == true ? "YES" : "NO")}" : "");
                    meta.EnableInClassList("ask", m.Pending);
                }
            };
            list.style.width = 320; list.style.marginRight = 10; list.style.flexShrink = 0; list.AddToClassList("panel");

            var detail = Panel(null, out var body); detail.style.flexGrow = 1;
            var title = new Label(); title.AddToClassList("page-title"); title.AddToClassList("inbox-head"); body.Add(title);
            var text = new VisualElement(); text.AddToClassList("inbox-body"); body.Add(text);   // paragraf paragraf Label; **vurgu** kalın + vurgu rengi
            // Yes/No sorusu: yanıt düğmeleri (yanıtlanınca yanıt satırı); yanıt InboxReplyCommand ile gider, gün yanıt gelmeden ilerlemez (uyarı metni yok — üst şeritteki kırmızı düğme yeter)
            var answer = new VisualElement(); answer.AddToClassList("row"); answer.AddToClassList("inbox-answer"); answer.style.alignItems = Align.Center; body.Add(answer);
            void FillBody(VisualElement host, string b) => InboxFormat.Fill(host, b, "inbox-para");
            void ShowAnswer(InboxMessage m)
            {
                answer.Clear();
                if (!m.RequiresResponse) return;
                if (m.ActionKey == GameSession.AskSeasonTickets)   // yanıt yok: kombine satılınca kendiliğinden kapanır; düğme Finances › Tickets'a götürür
                {
                    if (m.Answer != null) { var a = new Label("On sale."); a.AddToClassList("inbox-answer-text"); answer.Add(a); return; }
                    var go = new Button(() => UIShell.Instance.ShowPage("finances", "Tickets")) { text = "GO TO TICKETS  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; answer.Add(go);
                    return;
                }
                if (m.ActionKey == GameSession.AskTrainingWeek)   // yanıt yok: takvim dolunca kendiliğinden kapanır; düğme Training sayfasına götürür
                {
                    if (m.Answer != null) { var a = new Label("Schedule complete."); a.AddToClassList("inbox-answer-text"); answer.Add(a); return; }
                    var go = new Button(() => UIShell.Instance.ShowPage("training")) { text = "GO TO TRAINING  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; answer.Add(go);
                    return;
                }
                if (m.Answer != null) { var a = new Label($"You answered {(m.Answer == true ? "YES" : "NO")}."); a.AddToClassList("inbox-answer-text"); answer.Add(a); return; }
                int idx = Session.Inbox[Boot.LocalSeat].IndexOf(m);
                var q = new Label("Your answer:"); q.AddToClassList("inbox-answer-text"); q.style.marginRight = 16; answer.Add(q);
                foreach (var (txt, yes) in new[] { ("YES", true), ("NO", false) })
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
                if (!autoSelect) m.Read = true;   // sayfa açılırken kendiliğinden seçilen mesaj okunmuş sayılmaz; tıklanınca sayılır
                _lastSel[seat] = m;
                title.text = m.Title; FillBody(text, m.Body);
                ShowAnswer(m);
                list.RefreshItems();
            };
            root.Add(list); root.Add(detail);
            if (!_seenPending.TryGetValue(seat, out var seen)) _seenPending[seat] = seen = new HashSet<InboxMessage>();
            int newPending = msgs.FindIndex(m => m.Pending && !seen.Contains(m));   // yeni gelen yanıt bekleyen soru varsa o açılır
            foreach (var m in msgs) if (m.Pending) seen.Add(m);
            int remembered = _lastSel.TryGetValue(seat, out var lm) ? msgs.IndexOf(lm) : -1;   // son okunan mesaj (varsa) yerinde kalır
            int firstPending = msgs.FindIndex(m => m.Pending);
            int sel = newPending >= 0 ? newPending : remembered >= 0 ? remembered : firstPending >= 0 ? firstPending : 0;
            if (msgs.Count > 0) { autoSelect = true; list.SetSelection(sel); autoSelect = false; if (newPending >= 0) list.RegisterCallbackOnce<GeometryChangedEvent>(_ => list.ScrollToItem(sel)); }   // yeni soru görünür yere kaydırılır; diğer durumda kaydırma yerinde kalır (UIShell.Rebuild geri yazar)
            return root;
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
                var flow = new VisualElement(); flow.AddToClassList(paraClass); flow.AddToClassList("inbox-flow"); host.Add(flow);
                // ** işaretleri sökülür, vurgu maskesi karakter karakter tutulur
                var sb = new System.Text.StringBuilder(para.Length); var strong = new List<bool>(para.Length); bool on = false;
                for (int i = 0; i < para.Length; i++)
                {
                    if (para[i] == '*' && i + 1 < para.Length && para[i + 1] == '*') { on = !on; i++; continue; }
                    sb.Append(para[i] == '\n' ? ' ' : para[i]); strong.Add(on);
                }
                string plain = sb.ToString(); int pos = 0;
                foreach (var seg in NameLinks.Segments(plain, world))
                {
                    if (seg.LinkId != null)
                    {
                        var w = Word(seg.Text, strong[pos], SpaceAfter(plain, pos + seg.Text.Length)); NameLinks.Attach(w, seg.LinkId); flow.Add(w);
                        pos += seg.Text.Length; continue;
                    }
                    int i = 0;
                    while (i < seg.Text.Length)
                    {
                        if (seg.Text[i] == ' ') { i++; continue; }
                        int e = i; while (e < seg.Text.Length && seg.Text[e] != ' ' && strong[pos + e] == strong[pos + i]) e++;   // kelime: boşluğa ya da vurgu sınırına kadar
                        flow.Add(Word(seg.Text.Substring(i, e - i), strong[pos + i], SpaceAfter(plain, pos + e)));
                        i = e;
                    }
                    pos += seg.Text.Length;
                }
            }
        }

        /// <summary>Tablo paragrafı: satırlar "|" ile ayrılmış hücreler; ilk satır başlık (küçük, soluk), "Total" ile başlayan son satır kalın. İlk sütun geniş ve sola, diğerleri sağa yaslı.</summary>
        private static VisualElement Table(string para)
        {
            var box = new VisualElement(); box.AddToClassList("inbox-table");
            var lines = para.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("|")).ToList();
            for (int li = 0; li < lines.Count; li++)
            {
                var cells = lines[li].Trim('|').Split('|').Select(c => c.Trim()).ToList();
                var row = new VisualElement(); row.AddToClassList("inbox-trow");
                if (li == 0) row.AddToClassList("head"); else if (li == lines.Count - 1 && cells.Count > 0 && cells[0].StartsWith("Total")) row.AddToClassList("total");
                for (int ci = 0; ci < cells.Count; ci++) { var l = new Label(cells[ci]); l.AddToClassList("inbox-tcell"); if (ci == 0) l.AddToClassList("first"); row.Add(l); }
                box.Add(row);
            }
            return box;
        }

        private static bool SpaceAfter(string text, int idx) => idx >= text.Length || text[idx] == ' ';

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
        /// <summary>Dar tablolar ve özet satırları için kısa kulüp adı (FM gibi: "Man Utd", "Nottm Forest", "Wolves"): önce bilinen uzun adlar, sonra baştaki / sondaki kulüp kısaltmaları (FC, AFC, SC, AS, SS, 1. …)
        /// ve sondaki kuruluş yılı atılır ("FC Barcelona" → Barcelona, "Villarreal CF" → Villarreal, "FC Basel 1893" → Basel). Sığmayan ad yine üç noktayla kısalır.</summary>
        public static string Short(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            if (ShortNames.TryGetValue(name, out var known)) return known;
            var parts = name.Split(' ').ToList();
            while (parts.Count > 1 && ShortPrefixes.Contains(parts[0])) parts.RemoveAt(0);
            while (parts.Count > 1 && (ShortSuffixes.Contains(parts[parts.Count - 1]) || parts[parts.Count - 1].Length == 4 && parts[parts.Count - 1].All(char.IsDigit))) parts.RemoveAt(parts.Count - 1);
            return string.Join(" ", parts);
        }
        private static readonly HashSet<string> ShortPrefixes = new HashSet<string> { "FC", "AFC", "SC", "AS", "AC", "SS", "SSC", "RC", "RCD", "CD", "UD", "SD", "CA", "1.", "FSV", "VfB", "VfL", "TSG", "SV", "FK", "SK", "NK", "GNK", "HNK", "KRC", "KAA", "RSC", "OGC", "SL" };
        private static readonly HashSet<string> ShortSuffixes = new HashSet<string> { "FC", "CF", "AFC", "SC", "FK", "SK", "Calcio", "BC", "CFC" };
        private static readonly Dictionary<string, string> ShortNames = new Dictionary<string, string>
        {
            ["Manchester United"] = "Man Utd", ["Manchester City"] = "Man City", ["Wolverhampton Wanderers"] = "Wolves", ["Brighton & Hove Albion"] = "Brighton",
            ["Nottingham Forest"] = "Nottm Forest", ["Tottenham Hotspur"] = "Tottenham", ["West Ham United"] = "West Ham", ["Newcastle United"] = "Newcastle",
            ["AFC Bournemouth"] = "Bournemouth", ["Leeds United"] = "Leeds", ["Leicester City"] = "Leicester", ["Sheffield United"] = "Sheffield Utd",
            ["Sheffield Wednesday"] = "Sheffield Wed", ["West Bromwich Albion"] = "West Brom", ["Queens Park Rangers"] = "QPR", ["Paris Saint-Germain"] = "Paris SG",
            ["Borussia Dortmund"] = "Dortmund", ["Bayer 04 Leverkusen"] = "Leverkusen", ["FC Bayern München"] = "Bayern", ["Borussia Mönchengladbach"] = "M'gladbach",
            ["Eintracht Frankfurt"] = "Frankfurt", ["Atlético de Madrid"] = "Atlético", ["Olympique de Marseille"] = "Marseille", ["Olympique Lyonnais"] = "Lyon",
            ["Huddersfield Town"] = "Huddersfield", ["Blackburn Rovers"] = "Blackburn", ["Preston North End"] = "Preston", ["Wycombe Wanderers"] = "Wycombe",
        };

        public static List<Row> Compute(Core.Model.World world, int myClubId, IEnumerable<Core.Model.Club> clubs, IEnumerable<Match> matches)
        {
            var rows = clubs.ToDictionary(c => c.Id, c => new Row { ClubId = c.Id, Name = c.Name, Mine = c.Id == myClubId, Human = c.IsHuman });
            foreach (var m in matches.Where(m => m.Played))
            {
                if (!rows.TryGetValue(m.HomeClubId, out var h) || !rows.TryGetValue(m.AwayClubId, out var a)) continue;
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
        public static VisualElement Build(Core.Model.World world, int myClubId, bool compact = false) => Build(world, myClubId, compact, world.SuperLigClubs, world.Fixture.Matches, 0);

        /// <summary>Lig tablosu (genel): kulüpler + maçlar; maxRows > 0 ise yalnız ilk n satır (özet). narrow: Competitions sütunları için dar sürüm (FM düzeni) — POS · TEAM (kısa ad, sütun esner) · P W D L · GD · PTS, ~320 px.</summary>
        public static VisualElement Build(Core.Model.World world, int myClubId, bool compact, IEnumerable<Core.Model.Club> clubs, IEnumerable<Match> matches, int maxRows, bool narrow = false)
        {
            var rows = Compute(world, myClubId, clubs, matches);
            if (maxRows > 0 && rows.Count > maxRows) rows = rows.Take(maxRows).ToList();
            var cols = new Columns();
            float k = narrow ? 0.67f : 1f;   // dar sürümde sayı sütunları ~2/3
            void Col(string name, string title, float w, System.Func<Row, string> f, bool center = true)
            {
                var c = new Column { name = name, title = title, width = Mathf.Round(w * k) };
                SquadPage.Header(c, center);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); return l; };
                c.bindCell = (e, i) => { var l = (Label)e; l.text = f(rows[i]); l.EnableInClassList("human", rows[i].Human); l.EnableInClassList("mine", rows[i].Mine); };
                cols.Add(c);
            }
            Col("pos", "POS", 40, r => r.Rank.ToString());
            {
                var c = new Column { name = "team", title = "TEAM", width = narrow ? 118 : compact ? 200 : 220, stretchable = narrow };
                SquadPage.Header(c, false);
                c.makeCell = ClubLogos.TeamCell;
                c.bindCell = (e, i) => { ClubLogos.Bind(e, world.GetClub(rows[i].ClubId), narrow ? Short(rows[i].Name) : rows[i].Name); e.EnableInClassList("human", rows[i].Human); e.EnableInClassList("mine", rows[i].Mine); };
                cols.Add(c);
            }
            Col("p", "P", 36, r => r.P.ToString());
            if (!compact)
            {
                Col("w", "W", 36, r => r.W.ToString()); Col("d", "D", 36, r => r.D.ToString()); Col("l", "L", 36, r => r.L.ToString());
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
