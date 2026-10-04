using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// FINANCES. Dolu sekmeler: SUMMARY (kasa, bütçe dağılımı, maaş yükü, kredi özeti), INCOME ve EXPENDITURE (aynı düzen: solda çoktan seçmeli kalem listesi, üstte THIS MONTH /
    /// LAST MONTH / THIS SEASON / LAST SEASON şeridi, altında seçilen kalemlerin AYLIK grafiği: toplam alan + kalem çizgileri; Club.Ledger, Sim.Finance) ve DEBT AND LOANS
    /// (kredi al / öde — oyunun her anında, toplam limit LoanMaxPct × başlangıç bütçesi; faiz aylık LoanInterestMonthlyPct, her ay başı kasadan düşer). Wages ve Sponsors and Other sekmeleri yoktur
    /// (maaş ayrıntısı Summary'de yeter, sponsorluk tek kalemdir); FFP ve Projection finans sistemiyle gelecek. Hamleler LoanCommand ile çekirdeğe gider.
    /// </summary>
    public sealed class FinancesPage : Page
    {
        public override string Id => "finances";
        public override string Title => "Finances";
        public override string Icon => "£";
        public override IReadOnlyList<string> Tabs => new[] { "Summary", "Income", "Expenditure", "FFP", "Debt and Loans", "Projection" };

        private string _take = "", _repay = "";

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            if (club == null) { page.Add(Placeholder("No club.")); return page; }
            var title = new Label($"FINANCES — {club.Name.ToUpperInvariant()}"); title.AddToClassList("page-title"); page.Add(title);
            switch (tab)
            {
                case "Debt and Loans": page.Add(Row(LoanPanel(club), Stack(1f, LoanInfoPanel(club)))); break;
                case "Income": page.Add(LedgerTab(club, true)); break;
                case "Expenditure": page.Add(LedgerTab(club, false)); break;
                case null:
                case "Summary": page.Add(Row(BudgetPanel(club), WagesPanel(club), LoanSummaryPanel(club))); break;
                default: page.Add(Placeholder($"Finances › {tab} — arrives with the finance system")); break;
            }
            return page;
        }

        // ---------- SUMMARY ----------
        private VisualElement BudgetPanel(Club club)
        {
            var w = Widget("BUDGET", out var body, 1f);
            var b = club.Budget;
            body.Add(Line($"Transfer budget: {Money.Format(club.TransferBudget)}", "hdr-strong"));
            body.Add(Line("One pot for transfer fees, player wages through the season and loan interest.", "muted"));
            body.Add(Line("SEASON ALLOCATION", "tiny-title"));
            body.Add(Line($"Total budget {Money.Format(b.Total)}"));
            body.Add(Line($"Facilities {Money.Format(b.Facilities)}  ·  Scouting {Money.Format(b.Scout)}  ·  Coaching {Money.Format(b.Coach)}  ·  U21 {Money.Format(b.Youth)}", "muted"));
            body.Add(Line($"Transfer pot at the start {Money.Format(b.Transfer)}  ·  spent on scouting missions {Money.Format(club.ScoutingSpent)}", "muted"));
            var ss = World.Settings.SeasonStart;
            long income = FinanceInfo.Sum(club.Ledger, e => FinanceInfo.IsIncome(e.Kind), ss, ss.AddYears(1)), spend = -FinanceInfo.Sum(club.Ledger, e => !FinanceInfo.IsIncome(e.Kind), ss, ss.AddYears(1));
            body.Add(Line($"This season: income {Money.Format(income)}  ·  expenditure {Money.Format(spend)}  ·  net {(income - spend < 0 ? "−" : "")}{Money.Format(Math.Abs(income - spend))}", "muted"));
            var btns = new VisualElement(); btns.AddToClassList("row"); btns.style.marginTop = 10;
            var go = new Button(() => UIShell.Instance.ShowPage("finances", "Income")) { text = "INCOME  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; btns.Add(go);
            var go2 = new Button(() => UIShell.Instance.ShowPage("finances", "Expenditure")) { text = "EXPENDITURE  ▶" }; go2.AddToClassList("tool-btn"); btns.Add(go2);
            body.Add(btns);
            return w;
        }

        // ---------- INCOME / EXPENDITURE (ortak düzen) ----------
        // Seçim: anahtar "Kind" ya da "Kind/Competition"; oturum boyunca hatırlanır, başlangıçta hepsi seçili (gelir ve gider kalemleri ayrı türler, tek küme yeter)
        private static HashSet<string> s_incomeOff = new HashSet<string>();
        private static string Key(FinanceKind k, CompetitionKind? c = null) => c.HasValue ? $"{k}/{c.Value}" : k.ToString();
        private static bool On(FinanceKind k, CompetitionKind? c = null) => !s_incomeOff.Contains(Key(k, c));

        /// <summary>Kalem rengi (liste noktası ve grafik çizgisi).</summary>
        private static UnityEngine.Color KindColor(FinanceKind k) => k switch
        {
            FinanceKind.PlayersSold => new UnityEngine.Color(0.78f, 0.78f, 0.84f),
            FinanceKind.TvRevenue => new UnityEngine.Color(0.35f, 0.82f, 0.86f),
            FinanceKind.PrizeMoney => new UnityEngine.Color(0.95f, 0.50f, 0.55f),
            FinanceKind.GateReceipts => new UnityEngine.Color(0.43f, 0.87f, 0.43f),
            FinanceKind.MatchDayIncome => new UnityEngine.Color(0.40f, 0.62f, 0.95f),
            FinanceKind.Merchandising => new UnityEngine.Color(1.00f, 0.62f, 0.32f),
            FinanceKind.SeasonTickets => new UnityEngine.Color(0.99f, 0.84f, 0.45f),
            FinanceKind.Sponsorship => new UnityEngine.Color(0.80f, 0.50f, 0.90f),
            FinanceKind.Wages => new UnityEngine.Color(0.95f, 0.45f, 0.45f),
            FinanceKind.Bonuses => new UnityEngine.Color(0.99f, 0.84f, 0.45f),
            FinanceKind.TransferFees => new UnityEngine.Color(0.35f, 0.82f, 0.86f),
            FinanceKind.Coaching => new UnityEngine.Color(0.43f, 0.87f, 0.43f),
            FinanceKind.TravelCosts => new UnityEngine.Color(0.40f, 0.62f, 0.95f),
            FinanceKind.Facilities => new UnityEngine.Color(1.00f, 0.62f, 0.32f),
            FinanceKind.Scouting => new UnityEngine.Color(0.80f, 0.50f, 0.90f),
            FinanceKind.YouthSetup => new UnityEngine.Color(0.60f, 0.90f, 0.70f),
            FinanceKind.LoanInterest => new UnityEngine.Color(0.78f, 0.78f, 0.84f),
            FinanceKind.MatchDayExpenses => new UnityEngine.Color(0.90f, 0.70f, 0.50f),
            _ => new UnityEngine.Color(0.6f, 0.6f, 0.66f),
        };

        /// <summary>Seçili kalemleri süzer (gelir ya da gider tarafı): alt kırılımlı kalemde yarışma da seçili olmalı.</summary>
        private static bool Selected(FinanceEntry e, bool income)
        {
            if (FinanceInfo.IsIncome(e.Kind) != income || !On(e.Kind)) return false;
            return !FinanceInfo.HasCompetitions(e.Kind) || !e.Competition.HasValue || On(e.Kind, e.Competition);
        }
        /// <summary>Gider satırları eksi yazılıdır; ekranda mutlak değer.</summary>
        private static long Abs(long v) => Math.Abs(v);

        private VisualElement LedgerTab(Club club, bool income)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.flexGrow = 1; row.style.alignItems = Align.FlexStart;
            row.Add(LedgerList(club, income));
            var right = new VisualElement(); right.style.flexGrow = 1; right.style.minWidth = 0;
            right.Add(LedgerStrip(club, income));
            right.Add(LedgerChart(club, income));
            row.Add(right);
            return row;
        }

        /// <summary>Sol liste: kalemler (FM sırası), gelirde TV Revenue ve Prize Money altında yarışmalar; onay kutusu + renk noktası + ad + sezon toplamı. ALL / NONE.</summary>
        private VisualElement LedgerList(Club club, bool income)
        {
            var kinds = income ? FinanceInfo.IncomeKinds : FinanceInfo.ExpenseKinds;
            var w = Widget(income ? "INCOME" : "EXPENDITURE", out var body, 0f); w.style.width = 340; w.style.flexShrink = 0; w.style.marginRight = 12;
            var ss = World.Settings.SeasonStart; var to = ss.AddYears(1);
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.style.marginBottom = 6;
            var all = new Button(() => { foreach (var k in kinds) { s_incomeOff.Remove(Key(k)); foreach (var c in FinanceInfo.Competitions(k)) s_incomeOff.Remove(Key(k, c)); } UIShell.Instance.Rebuild(); }) { text = "ALL" }; all.AddToClassList("tool-btn"); all.style.marginLeft = 0; tools.Add(all);
            var none = new Button(() =>
            {
                foreach (var k in kinds) { s_incomeOff.Add(Key(k)); foreach (var c in FinanceInfo.Competitions(k)) s_incomeOff.Add(Key(k, c)); }
                UIShell.Instance.Rebuild();
            }) { text = "NONE" }; none.AddToClassList("tool-btn"); tools.Add(none);
            body.Add(tools);
            foreach (var k in kinds)
            {
                var kind = k;
                long total = Abs(FinanceInfo.Sum(club.Ledger, e => e.Kind == kind, ss, to));
                body.Add(IncomeRow(FinanceInfo.Label(k), total, KindColor(k), On(k), false, v =>
                {
                    if (v) { s_incomeOff.Remove(Key(kind)); foreach (var c in FinanceInfo.Competitions(kind)) s_incomeOff.Remove(Key(kind, c)); }
                    else { s_incomeOff.Add(Key(kind)); foreach (var c in FinanceInfo.Competitions(kind)) s_incomeOff.Add(Key(kind, c)); }
                    UIShell.Instance.Rebuild();
                }));
                foreach (var c in FinanceInfo.Competitions(k))
                {
                    var comp = c;
                    long sub = Abs(FinanceInfo.Sum(club.Ledger, e => e.Kind == kind && e.Competition == comp, ss, to));
                    body.Add(IncomeRow(FinanceInfo.Label(c), sub, KindColor(k), On(k) && On(k, c), true, v =>
                    {
                        if (v) { s_incomeOff.Remove(Key(kind, comp)); s_incomeOff.Remove(Key(kind)); }
                        else { s_incomeOff.Add(Key(kind, comp)); if (FinanceInfo.Competitions(kind).All(x => s_incomeOff.Contains(Key(kind, x)))) s_incomeOff.Add(Key(kind)); }
                        UIShell.Instance.Rebuild();
                    }));
                }
            }
            long season = Abs(FinanceInfo.Sum(club.Ledger, e => FinanceInfo.IsIncome(e.Kind) == income, ss, to));
            var foot = new VisualElement(); foot.AddToClassList("row"); foot.AddToClassList("fin-row"); foot.AddToClassList("total");
            var fl = new Label("TOTAL THIS SEASON"); fl.AddToClassList("fin-name"); fl.style.marginLeft = 30; foot.Add(fl);
            var fv = new Label(Money.Format(season)); fv.AddToClassList("fin-amt"); foot.Add(fv);
            body.Add(foot);
            return w;
        }

        private static VisualElement IncomeRow(string name, long amount, UnityEngine.Color color, bool on, bool sub, Action<bool> set)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("fin-row"); if (sub) r.AddToClassList("sub");
            var t = new Toggle { value = on }; t.AddToClassList("setup-toggle"); t.AddToClassList("fin-toggle");
            t.RegisterValueChangedCallback(e => set(e.newValue)); r.Add(t);
            var dot = new VisualElement(); dot.AddToClassList("fin-dot"); dot.style.backgroundColor = sub ? new UnityEngine.Color(color.r, color.g, color.b, 0.45f) : color; r.Add(dot);
            var n = new Label(name); n.AddToClassList("fin-name"); if (!on) n.AddToClassList("off"); r.Add(n);
            var a = new Label(Money.Format(amount)); a.AddToClassList("fin-amt"); if (!on) a.AddToClassList("off"); r.Add(a);
            r.RegisterCallback<ClickEvent>(e => { if (e.target == r || e.target == n || e.target == a || e.target == dot) set(!on); });
            return r;
        }

        /// <summary>Üst şerit: THIS MONTH · LAST MONTH · THIS SEASON · LAST SEASON — büyük rakam seçili kalemler, altında soluk rakam tarafın tümü.</summary>
        private VisualElement LedgerStrip(Club club, bool income)
        {
            var strip = new VisualElement(); strip.AddToClassList("row"); strip.AddToClassList("fin-strip");
            var today = World.Calendar.Today; var m0 = new DateTime(today.Year, today.Month, 1);
            var ss = World.Settings.SeasonStart;
            var head = new VisualElement(); head.AddToClassList("fin-stat"); head.style.width = 200; head.style.flexGrow = 0;
            var h1 = new Label(income ? "TOTAL INCOME" : "TOTAL EXPENDITURE"); h1.AddToClassList("fin-stat-value"); head.Add(h1);
            var h2 = new Label("selected items · all items below"); h2.AddToClassList("fin-stat-sub"); head.Add(h2);
            strip.Add(head);
            void Stat(string title, DateTime from, DateTime to)
            {
                long sel = Abs(FinanceInfo.Sum(club.Ledger, e => Selected(e, income), from, to)), all = Abs(FinanceInfo.Sum(club.Ledger, e => FinanceInfo.IsIncome(e.Kind) == income, from, to));
                var box = new VisualElement(); box.AddToClassList("fin-stat");
                var t = new Label(title); t.AddToClassList("fin-stat-title"); box.Add(t);
                var v = new Label(Money.Format(sel)); v.AddToClassList("fin-stat-value"); box.Add(v);
                var s2 = new Label(Money.Format(all)); s2.AddToClassList("fin-stat-sub"); box.Add(s2);
                strip.Add(box);
            }
            Stat("THIS MONTH", m0, m0.AddMonths(1));
            Stat("LAST MONTH", m0.AddMonths(-1), m0);
            Stat("THIS SEASON", ss, ss.AddYears(1));
            Stat("LAST SEASON", ss.AddYears(-1), ss);
            return strip;
        }

        /// <summary>Aylık grafik (Painter2D): sezon ayları (Temmuz–Haziran), seçili kalemlerin toplamı dolu alan + çizgi (gelir turuncu, gider kırmızı), birden çok kalem
        /// seçiliyse kalem çizgileri; gelecek aylar boş. Sol eksen 5 kademe; altta ay adları ve aylık toplam satırı (eksen etiketi görevi de görür).</summary>
        private VisualElement LedgerChart(Club club, bool income)
        {
            const int Months = 12, PadL = 64, PadT = 14, PadB = 8;
            var w = Widget(income ? "MONTHLY INCOME" : "MONTHLY EXPENDITURE", out var body, 0f); w.style.marginRight = 0;
            var ss = World.Settings.SeasonStart; var start = new DateTime(ss.Year, ss.Month, 1);
            var today = World.Calendar.Today; int cur = Math.Min(Months - 1, Math.Max(-1, (today.Year - start.Year) * 12 + today.Month - start.Month));
            long[] total = FinanceInfo.Monthly(club.Ledger, e => Selected(e, income), start, Months).Select(Abs).ToArray();
            var series = (income ? FinanceInfo.IncomeKinds : FinanceInfo.ExpenseKinds).Where(k => On(k)).Select(k => (kind: k, vals: FinanceInfo.Monthly(club.Ledger, e => e.Kind == k && Selected(e, income), start, Months).Select(Abs).ToArray())).Where(s => s.vals.Any(v => v != 0)).ToList();
            long max = Math.Max(total.Max(), series.Count > 0 ? series.Max(s => s.vals.Max()) : 0);
            long top = NiceCeiling(max);

            var chart = new VisualElement(); chart.AddToClassList("fin-chart");
            float H = 260; chart.style.height = H;
            chart.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rect = ctx.visualElement.contentRect;
                float plotW = rect.width - PadL - 8, plotH = rect.height - PadT - PadB, colW = plotW / Months;
                float X(int i) => PadL + (i + 0.5f) * colW;
                float Y(long v) => PadT + plotH - (top > 0 ? (float)(plotH * v / (double)top) : 0);
                // ızgara
                p.lineWidth = 1f; p.strokeColor = new UnityEngine.Color(1, 1, 1, 0.08f);
                for (int g = 0; g <= 4; g++) { float y = PadT + plotH * g / 4f; p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(PadL, y)); p.LineTo(new UnityEngine.Vector2(PadL + plotW, y)); p.Stroke(); }
                for (int i = 0; i <= Months; i++) { float x = PadL + i * colW; p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(x, PadT)); p.LineTo(new UnityEngine.Vector2(x, PadT + plotH)); p.Stroke(); }
                if (cur < 0 || top <= 0) return;
                var accent = income ? new UnityEngine.Color(1f, 0.698f, 0.29f) : new UnityEngine.Color(0.93f, 0.36f, 0.32f);
                // toplam: dolu alan + çizgi
                p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(X(0), Y(0)));
                for (int i = 0; i <= cur; i++) p.LineTo(new UnityEngine.Vector2(X(i), Y(total[i])));
                p.LineTo(new UnityEngine.Vector2(X(cur), Y(0))); p.ClosePath();
                p.fillColor = new UnityEngine.Color(accent.r, accent.g, accent.b, 0.22f); p.Fill();
                p.BeginPath(); for (int i = 0; i <= cur; i++) { var pt = new UnityEngine.Vector2(X(i), Y(total[i])); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); }
                p.strokeColor = accent; p.lineWidth = 2.5f; p.lineJoin = LineJoin.Round; p.Stroke();
                // kalem çizgileri (birden çok kalem seçiliyse)
                if (series.Count > 1)
                {
                    foreach (var s in series)
                    {
                        p.BeginPath(); for (int i = 0; i <= cur; i++) { var pt = new UnityEngine.Vector2(X(i), Y(s.vals[i])); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); }
                        var c = KindColor(s.kind); p.strokeColor = new UnityEngine.Color(c.r, c.g, c.b, 0.9f); p.lineWidth = 1.5f; p.Stroke();
                    }
                }
                // toplam noktaları
                p.fillColor = accent;
                for (int i = 0; i <= cur; i++) { p.BeginPath(); p.Arc(new UnityEngine.Vector2(X(i), Y(total[i])), 3.5f, 0f, 360f); p.Fill(); }
            };
            // sol eksen etiketleri (5 kademe; yükseklik sabit olduğundan konum doğrudan)
            float plotHeight = H - PadT - PadB;
            for (int g = 0; g <= 4; g++)
            {
                var l = new Label(Money.Format(top * (4 - g) / 4)); l.AddToClassList("fin-axis");
                l.style.position = UnityEngine.UIElements.Position.Absolute; l.style.left = 0; l.style.width = PadL - 8; l.style.top = PadT + plotHeight * g / 4f - 8;
                chart.Add(l);
            }
            body.Add(chart);
            // ay satırı: ad + seçili toplam (grafiğin sütunlarıyla hizalı)
            var months = new VisualElement(); months.AddToClassList("row"); months.AddToClassList("fin-months");
            var sp = new VisualElement(); sp.style.width = PadL; sp.style.flexShrink = 0; months.Add(sp);
            for (int i = 0; i < Months; i++)
            {
                var cell = new VisualElement(); cell.AddToClassList("fin-month"); if (i == cur) cell.AddToClassList("now"); if (i > cur) cell.AddToClassList("future");
                var mn = new Label(start.AddMonths(i).ToString("MMM", Ui).ToUpperInvariant()); mn.AddToClassList("fin-month-name"); cell.Add(mn);
                var mv = new Label(i <= cur ? Money.Format(total[i]) : "—"); mv.AddToClassList("fin-month-val"); cell.Add(mv);
                months.Add(cell);
            }
            var sp2 = new VisualElement(); sp2.style.width = 8; sp2.style.flexShrink = 0; months.Add(sp2);
            body.Add(months);
            return w;
        }

        /// <summary>Eksen tepesi: 1 · 2 · 2,5 · 5 × 10ⁿ basamaklarından değeri aşan en küçüğü (0 → 1M).</summary>
        private static long NiceCeiling(long v)
        {
            if (v <= 0) return 1_000_000;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            foreach (var m in new[] { 1, 2, 2.5, 4, 5, 10 }) { long c = (long)(m * p); if (c >= v) return c; }
            return (long)(10 * p);
        }

        private VisualElement WagesPanel(Club club)
        {
            var w = Widget("WAGES", out var body, 1f);
            var squad = World.PlayersOf(club).ToList();
            var youth = club.YouthPlayerIds.Select(World.GetPlayer).Where(p => p != null).ToList();
            long squadWages = squad.Sum(p => p.Wage), youthWages = youth.Sum(p => p.Wage);
            body.Add(Line($"Wage bill: {Money.Format(squadWages + youthWages)} per year", "hdr-strong"));
            body.Add(Line($"First team {squad.Count} players — {Money.Format(squadWages)} p/a ({Money.Format(squadWages / 12)} a month)", "muted"));
            body.Add(Line($"U21 {youth.Count} players — {Money.Format(youthWages)} p/a", "muted"));
            var top = squad.OrderByDescending(p => p.Wage).Take(5).ToList();
            if (top.Count > 0)
            {
                body.Add(Line("HIGHEST EARNERS", "tiny-title"));
                foreach (var p in top)
                {
                    var l = Line($"{p.Name} — {Money.Format(p.Wage)} p/a"); l.AddToClassList("link"); var pp = p;
                    l.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); body.Add(l);
                }
            }
            return w;
        }

        private VisualElement LoanSummaryPanel(Club club)
        {
            var w = Widget("LOAN", out var body, 1f);
            var c = GameConfig.Current;
            if (club.Loan > 0)
            {
                body.Add(Line($"Outstanding: {Money.Format(club.Loan)}", "hdr-strong"));
                body.Add(Line($"Interest {Money.Format(GameSession.LoanMonthlyInterest(club))} a month ({c.LoanInterestMonthlyPct:0.##}%), next charge on {NextCharge().ToString("d MMMM yyyy", Ui)}", "muted"));
            }
            else body.Add(Line("No loan.", "hdr-strong"));
            body.Add(Line($"Limit {Money.Format(Session.LoanLimit())} ({c.LoanMaxPct:0}% of the starting budget)  ·  available {Money.Format(Session.LoanRemaining(Boot.LocalSeat))}", "muted"));
            var go = new Button(() => UIShell.Instance.ShowPage("finances", "Debt and Loans")) { text = "DEBT AND LOANS  ▶" }; go.AddToClassList("tool-btn"); go.style.marginTop = 10; go.style.alignSelf = Align.FlexStart; body.Add(go);
            return w;
        }

        private DateTime NextCharge()
        {
            var t = World.Calendar.Today;
            var first = new DateTime(t.Year, t.Month, 1).AddMonths(1);
            return first;
        }

        // ---------- DEBT AND LOANS ----------
        private VisualElement LoanInfoPanel(Club club)
        {
            var w = Widget("HOW LOANS WORK", out var body, 1f);
            var c = GameConfig.Current;
            body.Add(Line($"You can borrow at any time, up to {Money.Format(Session.LoanLimit())} in total ({c.LoanMaxPct:0}% of the starting budget). The money goes straight into your transfer budget and can be used for fees and wages."));
            body.Add(Line($"Interest is {c.LoanInterestMonthlyPct:0.##}% per month on the outstanding amount, taken from your transfer budget on the 1st of every month (a message arrives in your inbox). Repay whenever you have the money — repaying lowers next month's interest.", "muted"));
            body.Add(Line("Before an auction the same loan question is asked on the auction page; both use this limit.", "muted"));
            return w;
        }

        private VisualElement LoanPanel(Club club)
        {
            var c = GameConfig.Current;
            var w = Widget("DEBT AND LOANS", out var body, 0f); w.style.width = 380; w.style.flexShrink = 0;
            long limit = Session.LoanLimit(), remaining = Session.LoanRemaining(Boot.LocalSeat);
            body.Add(Line($"Transfer budget: {Money.Format(club.TransferBudget)}", "hdr-strong"));
            body.Add(Line($"Outstanding loan: {Money.Format(club.Loan)}{(club.Loan > 0 ? $"  ·  interest {Money.Format(GameSession.LoanMonthlyInterest(club))} a month, next on {NextCharge().ToString("d MMM", Ui)}" : "")}", "hdr-strong"));
            body.Add(Line($"Limit {Money.Format(limit)}  ·  available {Money.Format(remaining)}", "muted"));

            // --- Al
            body.Add(Line("TAKE A LOAN", "tiny-title"));
            if (remaining <= 0) body.Add(Line("You have used your full loan limit.", "muted"));
            else
            {
                var (row, setValue, err) = AmountRow(_take, v => _take = v, remaining, v => $"Interest {Money.Format((long)Math.Round(v * c.LoanInterestMonthlyPct / 100.0))} a month", $"At most {Money.Format(remaining)}");
                body.Add(row);
                body.Add(QuickRow(remaining, v => setValue(MoneyText(v))));
                body.Add(err);
                var take = new Button(() => Do(LoanOp.Take, _take)) { text = "TAKE THE LOAN  ▶" }; take.AddToClassList("setup-btn"); take.style.marginTop = 8; body.Add(take);
            }

            // --- Öde
            body.Add(Line("REPAY", "tiny-title"));
            if (club.Loan <= 0) body.Add(Line("Nothing to repay.", "muted"));
            else
            {
                long max = Math.Max(0, Math.Min(club.Loan, club.TransferBudget));
                var (row, setValue, err) = AmountRow(_repay, v => _repay = v, max, v => $"Interest after repaying: {Money.Format((long)Math.Round((club.Loan - v) * c.LoanInterestMonthlyPct / 100.0))} a month",
                    max <= 0 ? "Not enough money in the transfer budget" : $"At most {Money.Format(max)} ({(max < club.Loan ? "what the transfer budget allows" : "the whole loan")})");
                body.Add(row);
                if (max > 0) body.Add(QuickRow(max, v => setValue(MoneyText(v)), max >= club.Loan ? "ALL" : "MAX"));
                body.Add(err);
                var repay = new Button(() => Do(LoanOp.Repay, _repay)) { text = "REPAY  ▶" }; repay.AddToClassList("setup-btn"); repay.style.marginTop = 8; repay.SetEnabled(max > 0); body.Add(repay);
            }
            return w;
        }

        /// <summary>"Amount €" + kutu; kutu değişince alttaki satır ya sınır uyarısı (kırmızı) ya da bilgi (sarı) gösterir. setValue: kısayol düğmeleri kutuyu doldurur.</summary>
        private (VisualElement row, Action<string> setValue, Label err) AmountRow(string value, Action<string> set, long max, Func<long, string> info, string tooMuch)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 4;
            row.Add(new Label("Amount €") { pickingMode = PickingMode.Ignore });
            var field = new TextField { value = value, tooltip = "e.g. 25 or 25M (no suffix = millions)" }; field.AddToClassList("draft-search"); field.AddToClassList("range"); field.style.flexGrow = 1; field.style.flexShrink = 1; field.style.width = StyleKeyword.Auto;
            row.Add(field);
            var err = Line("", "muted"); err.style.whiteSpace = WhiteSpace.Normal; err.style.minHeight = 16;
            void Refresh(string text)
            {
                long v = ParseMoney(text);
                bool over = v > max;
                err.text = over ? tooMuch : v > 0 ? info(v) : "";
                err.style.color = over ? AttrLow : AttrMid;
                field.EnableInClassList("invalid", over);
            }
            field.RegisterValueChangedCallback(e => { set(e.newValue); Refresh(e.newValue); });
            Refresh(value);
            return (row, text => { set(text); field.SetValueWithoutNotify(text); Refresh(text); }, err);
        }

        /// <summary>Kısayollar: %25 · %50 · MAX (üç eşit düğme).</summary>
        private static VisualElement QuickRow(long max, Action<long> pick, string maxLabel = "MAX")
        {
            var quick = new VisualElement(); quick.AddToClassList("row"); quick.style.marginTop = 6;
            int qi = 0;
            foreach (var q in new[] { 0.25, 0.5, 1.0 })
            {
                long v = Money.RoundStep((long)Math.Round(max * q)); if (v <= 0) continue;
                var b = new Button(() => pick(v)) { text = q >= 1 ? $"{maxLabel}  {Money.Format(v)}" : Money.Format(v) };
                b.AddToClassList("tool-btn"); b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.marginLeft = qi++ == 0 ? 0 : 6; quick.Add(b);
            }
            return quick;
        }

        private void Do(LoanOp op, string text)
        {
            long v = Money.RoundStep(ParseMoney(text));
            if (v <= 0) { UIShell.Instance.Toast("Enter an amount"); return; }
            var r = Boot.Send(new LoanCommand { Op = op, Amount = v });
            UIShell.Instance.Toast(r.Message);
            if (r.Ok) { if (op == LoanOp.Take) _take = ""; else _repay = ""; }
            UIShell.Instance.Rebuild();
        }
    }
}
