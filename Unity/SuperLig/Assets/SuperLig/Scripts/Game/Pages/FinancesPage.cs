using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// FINANCES. Bugün iki sekme doludur: SUMMARY (kasa, bütçe dağılımı, maaş yükü, kredi özeti) ve DEBT AND LOANS (kredi al / öde — oyunun her anında,
    /// toplam limit LoanMaxPct × başlangıç bütçesi; faiz aylık LoanInterestMonthlyPct, her ay başı kasadan düşer). Diğer sekmeler (Income, Expenditure, Wages, FFP,
    /// Sponsors and Other, Projection) finans sistemiyle gelecek. Hamleler LoanCommand ile çekirdeğe gider.
    /// </summary>
    public sealed class FinancesPage : Page
    {
        public override string Id => "finances";
        public override string Title => "Finances";
        public override string Icon => "£";
        public override IReadOnlyList<string> Tabs => new[] { "Summary", "Income", "Expenditure", "Wages", "FFP", "Debt and Loans", "Sponsors and Other", "Projection" };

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
                case null:
                case "Summary": page.Add(Row(BudgetPanel(club), WagesPanel(club), LoanSummaryPanel(club))); break;
                default: page.Add(Placeholder($"Finances › {tab} — arrives with the finance system (income, expenditure, wages, FFP, sponsors, projection)")); break;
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
            return w;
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
