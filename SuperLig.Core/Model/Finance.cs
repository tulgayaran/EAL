using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Finans defteri kalemi türleri (Club.Ledger). Gelir kalemleri pozitif, gider kalemleri negatif tutarla yazılır (FinanceEntry.Amount).
    /// TV geliri ve ödül parası yarışmaya göre alt kırılımlıdır (FinanceEntry.Competition). FINANCES › Income ve Expenditure sekmeleri bu kalemleri aylık çizer.
    /// Kuruluş harcamaları (draft bonservisleri; sezon başı bütçe dağılımının yatırım kalemleri) gider değil KURULUŞ parasıdır: draft bonservisleri StartUp (kasa hareketi) olarak
    /// yazılır, yatırım kalemlerinin toplamı hiç yazılmaz; gider sekmesine bu kalemlerin AYLIK işletme payı girer (Sim.Finance.Daily: Coaching / Scouting / Facilities yatırımının yüzdesi — CoachMonthlyPct vb.,
    /// Youth Setup U21 kadrosunun maaşının 1/12'si — kasayı oynatmaz, FinanceEntry.Cash = false).
    /// </summary>
    public enum FinanceKind
    {
        // gelir
        GateReceipts = 0, MatchDayIncome = 1, SeasonTickets = 2, Sponsorship = 3, Merchandising = 4, TvRevenue = 5, PrizeMoney = 6, PlayersSold = 7,
        // gider (FM'in listesinden bize uyanlar: Loyalty Bonuses, Staff Wages, Other yok — teknik ekip Coaching, saha Facilities kalemidir)
        Wages = 20, TransferFees = 21, LoanInterest = 22, Scouting = 23, Bonuses = 24, Coaching = 25, Facilities = 26, YouthSetup = 27, TravelCosts = 28, MatchDayExpenses = 29,
        // kasa hareketi (gelir/gider değil): kredi anaparası ve kuruluş (draft bonservisleri) — Summary'nin kasa grafiği defterden kurulur, bu satırlar onun için (Income / Expenditure sekmelerinde ve kâr/zararda sayılmaz)
        LoanTaken = 40, LoanRepaid = 41, StartUp = 42,
    }

    /// <summary>Defter satırı: tarih, tür, (yarışma), tutar (€; gider negatif), kısa not ("v Galatasaray", "August"). Cash: satır kasayı oynattı mı (aylık işletme payları oynatmaz — para sezon başı dağılımında çıkmıştır).</summary>
    public sealed class FinanceEntry
    {
        public DateTime Date { get; set; }
        public FinanceKind Kind { get; set; }
        public CompetitionKind? Competition { get; set; }
        public long Amount { get; set; }
        public string Note { get; set; } = "";
        public bool Cash { get; set; } = true;
    }

    public static class FinanceInfo
    {
        public static bool IsIncome(FinanceKind k) => (int)k < 20;
        public static bool IsExpense(FinanceKind k) => (int)k >= 20 && (int)k < 40;
        /// <summary>Kasa hareketi (kredi anaparası, kuruluş bonservisleri): kasayı oynatır, gelir ya da gider değildir.</summary>
        public static bool IsCashMove(FinanceKind k) => (int)k >= 40;

        /// <summary>Income sekmesindeki sıra (FM düzeni).</summary>
        public static readonly FinanceKind[] IncomeKinds =
        {
            FinanceKind.PlayersSold, FinanceKind.TvRevenue, FinanceKind.PrizeMoney, FinanceKind.GateReceipts, FinanceKind.MatchDayIncome,
            FinanceKind.Merchandising, FinanceKind.SeasonTickets, FinanceKind.Sponsorship,
        };
        /// <summary>Expenditure sekmesindeki sıra.</summary>
        public static readonly FinanceKind[] ExpenseKinds =
        {
            FinanceKind.Wages, FinanceKind.Bonuses, FinanceKind.TransferFees, FinanceKind.Coaching, FinanceKind.TravelCosts, FinanceKind.Facilities,
            FinanceKind.Scouting, FinanceKind.YouthSetup, FinanceKind.LoanInterest, FinanceKind.MatchDayExpenses,
        };

        /// <summary>Yarışmaya göre alt kırılımı olan kalemler ve alt satır sırası.</summary>
        public static bool HasCompetitions(FinanceKind k) => k == FinanceKind.TvRevenue || k == FinanceKind.PrizeMoney;
        public static CompetitionKind[] Competitions(FinanceKind k) => k == FinanceKind.TvRevenue
            ? new[] { CompetitionKind.SuperLig, CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague, CompetitionKind.FaCup, CompetitionKind.Friendly }
            : k == FinanceKind.PrizeMoney ? new[] { CompetitionKind.SuperLig, CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague, CompetitionKind.FaCup }
            : Array.Empty<CompetitionKind>();

        public static string Label(FinanceKind k) => k switch
        {
            FinanceKind.GateReceipts => "Gate Receipts",
            FinanceKind.MatchDayIncome => "Match Day Income",
            FinanceKind.SeasonTickets => "Season Tickets",
            FinanceKind.Sponsorship => "Sponsorship",
            FinanceKind.Merchandising => "Merchandising",
            FinanceKind.TvRevenue => "TV Revenue",
            FinanceKind.PrizeMoney => "Prize Money",
            FinanceKind.PlayersSold => "Players Sold",
            FinanceKind.Wages => "Player Wages",
            FinanceKind.TransferFees => "Transfer Fees",
            FinanceKind.LoanInterest => "Loan Interest",
            FinanceKind.Scouting => "Scouting",
            FinanceKind.Bonuses => "Bonuses",
            FinanceKind.Coaching => "Coaching",
            FinanceKind.Facilities => "Facilities",
            FinanceKind.YouthSetup => "Youth Setup",
            FinanceKind.TravelCosts => "Travel Costs",
            FinanceKind.MatchDayExpenses => "Match Day Expenses",
            FinanceKind.LoanTaken => "Loan Taken",
            FinanceKind.LoanRepaid => "Loan Repaid",
            FinanceKind.StartUp => "Start-up Signings",
            _ => k.ToString(),
        };

        public static string Label(CompetitionKind c) => c switch
        {
            CompetitionKind.SuperLig => "Premier League",
            CompetitionKind.Championship => "Championship",
            CompetitionKind.ChampionsLeague => "UEFA Champions League",
            CompetitionKind.EuropaLeague => "UEFA Europa League",
            CompetitionKind.FaCup => "FA Cup",
            CompetitionKind.Friendly => "Friendly",
            _ => c.ToString(),
        };

        /// <summary>Seçilen kalemlerin (tür + yarışma) tarih aralığındaki toplamı.</summary>
        public static long Sum(IEnumerable<FinanceEntry> ledger, Func<FinanceEntry, bool> pick, DateTime from, DateTime toExclusive)
            => ledger.Where(e => e.Date >= from && e.Date < toExclusive && pick(e)).Sum(e => e.Amount);

        /// <summary>Aylık toplamlar: from ayının 1'inden başlayarak months ay.</summary>
        public static long[] Monthly(IEnumerable<FinanceEntry> ledger, Func<FinanceEntry, bool> pick, DateTime from, int months)
        {
            var start = new DateTime(from.Year, from.Month, 1);
            var r = new long[months];
            foreach (var e in ledger)
            {
                if (!pick(e)) continue;
                int i = (e.Date.Year - start.Year) * 12 + e.Date.Month - start.Month;
                if (i >= 0 && i < months) r[i] += e.Amount;
            }
            return r;
        }
    }
}
