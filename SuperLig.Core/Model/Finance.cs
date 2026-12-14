using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Finans defteri kalemi türleri (Club.Ledger). Gelir kalemleri pozitif, gider kalemleri negatif tutarla yazılır (FinanceEntry.Amount).
    /// TV geliri ve ödül parası yarışmaya göre alt kırılımlıdır (FinanceEntry.Competition). FINANCES › Income ve Expenditure sekmeleri bu kalemleri aylık çizer.
    /// TEK KASA (FM gibi): genel bakiye (Club.Balance) kulübün parasıdır — açılış bakiyesi draft kapanışında yönetimin koyduğu sabit para (GameConfig.StartCash; StartFunds, Cash = true), kalan transfer bütçesi kasaya girmez;
    /// bütün gelirler (oyuncu satışı dâhil) girer, bütün giderler (bonservis, kredi taksiti ve faizi dâhil) çıkar; transfer bütçesi (Club.TransferBudget) kasa değil, bonservise harcama SINIRIDIR (FM'in transfer budget'ı).
    /// Kuruluş: draft bonservisleri StartUp olarak yazılır (transfer bütçesinden düşer; kasa draft'ta boştur, Cash = false), yatırım kalemlerinin toplamı hiç yazılmaz; gider sekmesine bu kalemlerin
    /// AYLIK işletme payı girer (Sim.Finance.Daily: Facilities yatırımının yüzdesi — FacilitiesMonthlyPct, Youth Setup U21 kadrosunun maaşının 1/12'si — kasayı oynatmaz, FinanceEntry.Cash = false).
    /// Teknik ekip ve scout maaşları (Staff Wages) ve oyuncu maaşları ay sonunda kasadan çıkar. Coaching ve Scouting türleri eski kayıtların satırları içindir (Scouting: görev ücretleri hâlâ bu kaleme yazılır).
    /// </summary>
    public enum FinanceKind
    {
        // gelir
        GateReceipts = 0, MatchDayIncome = 1, SeasonTickets = 2, Sponsorship = 3, Merchandising = 4, TvRevenue = 5, PrizeMoney = 6, PlayersSold = 7,
        LoanFeesReceived = 8,   // kiralığa verilen oyuncunun aylık ücreti (alan kulüp öder; GameSession.Loans.cs)
        // gider (FM'in listesinden bize uyanlar: Loyalty Bonuses, Other yok; Staff Wages teknik ekip ve scout maaşları; Scouting scout görevleri ve scoutların aylık yol / otel / yemek gideri;
        // Coaching KULLANILMAZ — teknik ekibin parası Staff Wages'tır; eski kayıtlardaki Coaching satırları yüklenirken Staff Wages olur, değer kayıt biçimi için durur; saha Facilities kalemidir)
        Wages = 20, TransferFees = 21, LoanRepayment = 22, Scouting = 23, Bonuses = 24, Coaching = 25, Facilities = 26, YouthSetup = 27, TravelCosts = 28, MatchDayExpenses = 29, StaffWages = 30,
        LoanFees = 31,   // kiralanan oyuncunun aylık ücreti (veren kulübe); maaş payları Player Wages kalemine yazılır
        // kasa hareketi (gelir/gider değil): alınan kredi anaparası (Loan Taken; geri ödemeler — taksit, faiz, erken kapatma — FM gibi GİDERDİR: LoanRepayment), kuruluş bonservisleri (transfer bütçesini
        // düşürür, kasayı oynatmaz: Cash = false) ve draft kapanışında yönetimin koyduğu açılış parası (StartFunds, Cash = true; GameConfig.StartCash).
        // Summary'nin kasa grafiği defterden kurulur; Income / Expenditure sekmelerinde ve kâr/zararda sayılmaz. (41 = eski Loan Repaid; v75'te LoanRepayment'a çevrildi)
        LoanTaken = 40, StartUp = 42, StartFunds = 43,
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
        /// <summary>Gelir (aylık tablo ve kâr/zarar; FM gibi oyuncu satışı da gelirdir).</summary>
        public static bool IsIncome(FinanceKind k) => (int)k < 20;
        /// <summary>Gider (aylık tablo ve kâr/zarar; FM gibi bonservis de giderdir).</summary>
        public static bool IsExpense(FinanceKind k) => (int)k >= 20 && (int)k < 40;
        /// <summary>Kasa hareketi (gelir / gider değil): alınan kredi anaparası, kuruluş bonservisleri, açılış bakiyesi.</summary>
        public static bool IsCashMove(FinanceKind k) => (int)k >= 40;

        /// <summary>Tek kasa vardır (Club.Balance): Cash = true olan her satır onu oynatır; kasa = açılış bakiyesinden beri bu satırların toplamı. Transfer bütçesi (Club.TransferBudget) kasa değil
        /// harcama sınırıdır (yönetimin izni); şu satırlar onu da oynatır (GameSession): kuruluş bonservisleri (Start-up Signings), Transfer Fees (anlaşma günü), Players Sold (bonservisin SaleToTransferBudgetPct'si), Loan Taken.</summary>
        public static bool MovesTransferBudget(FinanceKind k) => k == FinanceKind.StartUp || k == FinanceKind.TransferFees || k == FinanceKind.PlayersSold || k == FinanceKind.LoanTaken;

        /// <summary>Income sekmesindeki sıra (FM düzeni).</summary>
        public static readonly FinanceKind[] IncomeKinds =
        {
            FinanceKind.PlayersSold, FinanceKind.LoanFeesReceived, FinanceKind.TvRevenue, FinanceKind.PrizeMoney, FinanceKind.GateReceipts, FinanceKind.MatchDayIncome,
            FinanceKind.Merchandising, FinanceKind.SeasonTickets, FinanceKind.Sponsorship,
        };
        /// <summary>Expenditure sekmesindeki sıra.</summary>
        public static readonly FinanceKind[] ExpenseKinds =
        {
            FinanceKind.Wages, FinanceKind.StaffWages, FinanceKind.Bonuses, FinanceKind.TransferFees, FinanceKind.LoanFees, FinanceKind.TravelCosts, FinanceKind.Facilities,   // Coaching yok (Staff Wages)
            FinanceKind.Scouting, FinanceKind.YouthSetup, FinanceKind.LoanRepayment, FinanceKind.MatchDayExpenses,
        };

        /// <summary>Yarışmaya göre alt kırılımı olan kalemler ve alt satır sırası.</summary>
        public static bool HasCompetitions(FinanceKind k) => k == FinanceKind.TvRevenue || k == FinanceKind.PrizeMoney;
        public static CompetitionKind[] Competitions(FinanceKind k) => k == FinanceKind.TvRevenue
            ? new[] { CompetitionKind.SuperLig, CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague, CompetitionKind.FaCup, CompetitionKind.LeagueCup, CompetitionKind.CommunityShield, CompetitionKind.Friendly }
            : k == FinanceKind.PrizeMoney ? new[] { CompetitionKind.SuperLig, CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague, CompetitionKind.FaCup, CompetitionKind.LeagueCup }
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
            FinanceKind.LoanFeesReceived => "Loan Fees Received",
            FinanceKind.LoanFees => "Loan Fees",
            FinanceKind.Wages => "Player Wages",
            FinanceKind.StaffWages => "Staff Wages",
            FinanceKind.TransferFees => "Transfer Fees",
            FinanceKind.LoanRepayment => "Loan Repayments and Interest",
            FinanceKind.Scouting => "Scouting",
            FinanceKind.Bonuses => "Bonuses",
            FinanceKind.Coaching => "Coaching",
            FinanceKind.Facilities => "Facilities",
            FinanceKind.YouthSetup => "Youth Setup",
            FinanceKind.TravelCosts => "Travel Costs",
            FinanceKind.MatchDayExpenses => "Match Day Expenses",
            FinanceKind.LoanTaken => "Loan Taken",
            FinanceKind.StartUp => "Start-up Signings",
            FinanceKind.StartFunds => "Start-up Funds",
            _ => k.ToString(),
        };

        public static string Label(CompetitionKind c) => c switch
        {
            CompetitionKind.SuperLig => "Premier League",
            CompetitionKind.Championship => "Championship",
            CompetitionKind.ChampionsLeague => "UEFA Champions League",
            CompetitionKind.EuropaLeague => "UEFA Europa League",
            CompetitionKind.FaCup => "FA Cup",
            CompetitionKind.LeagueCup => LeagueCup.DefaultName,
            CompetitionKind.CommunityShield => CommunityShield.DefaultName,
            CompetitionKind.Friendly => "Friendly",
            CompetitionKind.League => "League",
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
