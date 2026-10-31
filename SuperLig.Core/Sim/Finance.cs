using System;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Kulüp gelirleri (§6.4). Tek kasa: her gelir transfer bütçesine (ve bakiyeye) girer, defterde (Club.Ledger) satır olur.
    /// Günlük akış (GameSession.AdvanceDay → Daily): ayın 1'i sponsorluk ve forma/ürün geliri; sezonun ilk maç ayının 1'i kombine (Season Tickets);
    /// kulübün o günkü her maçında yarışmaya göre TV geliri (ev/deplasman); ev maçında bilet geliri (Gate Receipts = seyirci × bölüm fiyatları, Sim.Attendance; not satırında seyirci sayısı) ve onun yüzdesi kadar maç günü geliri
    /// (yiyecek, içecek, otopark). Ödül parası (lig sırası, kupa turları) ve oyuncu satışı maç sonuçları/transferlerle yazılır. Tutarlar GameConfig.Income*.
    /// Giderler (§6.5): ayın 1'i A takımı maaşları (yıllık toplamın 1/12'si, Player Wages); deplasman maçında yol gideri (Travel Costs, yarışmaya göre);
    /// ev maçında maç günü gideri (Match Day Expenses, bilet gelirinin yüzdesi). Sezon başı yatırım kalemleri (Coaching, Facilities, Scouting, Youth Setup) bütçe
    /// dağılımında deftere yazılır (GameSession SetBudget); bonservis, kredi faizi ve scout görevi ücreti yerlerinde yazılır. Yapay zekâ kulüpleri de aynı akışı alır.
    /// </summary>
    public static class Finance
    {
        /// <summary>Deftere yazar ve kasaya işler (gelir +, gider −).</summary>
        public static FinanceEntry Book(Club club, DateTime date, FinanceKind kind, long amount, CompetitionKind? comp = null, string note = "")
        {
            var e = Log(club, date, kind, amount, comp, note);
            club.TransferBudget += amount; club.Balance += amount;
            return e;
        }

        /// <summary>Yalnızca deftere yazar (kasa çağıranca işlenmiştir).</summary>
        public static FinanceEntry Log(Club club, DateTime date, FinanceKind kind, long amount, CompetitionKind? comp = null, string note = "")
        {
            var e = new FinanceEntry { Date = date.Date, Kind = kind, Competition = comp, Amount = amount, Note = note ?? "" };
            club.Ledger.Add(e);
            return e;
        }

        /// <summary>Sezon başı bütçe dağılımının yatırım kalemleri deftere (kasa zaten dağılımda düşülmüştür).</summary>
        public static void LogAllocation(Club club, DateTime date)
        {
            var b = club.Budget; if (b == null || !b.Allocated) return;
            string note = $"{date.Year}/{date.Year + 1 - 2000:00} season allocation";
            if (b.Facilities > 0) Log(club, date, FinanceKind.Facilities, -b.Facilities, null, note);
            if (b.Scout > 0) Log(club, date, FinanceKind.Scouting, -b.Scout, null, note);
            if (b.Coach > 0) Log(club, date, FinanceKind.Coaching, -b.Coach, null, note);
            if (b.Youth > 0) Log(club, date, FinanceKind.YouthSetup, -b.Youth, null, note);
        }

        /// <summary>Yeni güne geçildiğinde kulübün o günkü gelir ve giderleri. Deterministik: tutarlar sabit, sıra kulüp id sırası (çağıran).</summary>
        public static void Daily(World world, Club club, DateTime today)
        {
            var c = GameConfig.Current;
            if (today.Day == 1)
            {
                string month = today.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);
                long wages = club.PlayerIds.Select(world.GetPlayer).Where(p => p != null).Sum(p => p.Wage) / 12;   // A takımı; U21 maaşları U21 bütçesinden
                if (wages > 0) Book(club, today, FinanceKind.Wages, -wages, null, month);
                if (c.IncomeSponsorshipMonthly > 0) Book(club, today, FinanceKind.Sponsorship, c.IncomeSponsorshipMonthly, null, month);
                if (c.IncomeMerchandisingMonthly > 0) Book(club, today, FinanceKind.Merchandising, c.IncomeMerchandisingMonthly, null, month);
                var fm = world.Settings.FirstMatchDay;
                if (today.Year == fm.Year && today.Month == fm.Month && c.IncomeSeasonTickets > 0) Book(club, today, FinanceKind.SeasonTickets, c.IncomeSeasonTickets, null, $"{today.Year}/{today.Year + 1 - 2000:00} season");
            }
            foreach (var m in world.MatchesOf(club.Id).Where(m => m.Date.Date == today.Date))
            {
                int k = (int)m.Competition;
                bool home = m.HomeClubId == club.Id, neutral = DomesticCup.IsNeutral(m);   // tarafsız saha (FA Cup yarı final / final, Wembley): iki kulüp de deplasman gideri öder, hasılat yarı yarıya
                var opp = world.GetClub(home ? m.AwayClubId : m.HomeClubId);
                string note = (neutral ? "v " : home ? "v " : "at ") + (opp?.Name ?? "?") + (neutral ? " · " + DomesticCup.NeutralVenue : "");
                long tv = k < c.IncomeTvPerMatch.Length ? c.IncomeTvPerMatch[k] : 0;
                if (tv > 0) Book(club, today, FinanceKind.TvRevenue, tv, m.Competition, note);
                if (!home || neutral)
                {
                    long travel = k < c.ExpenseTravelPerAwayMatch.Length ? c.ExpenseTravelPerAwayMatch[k] : 0;
                    if (travel > 0) Book(club, today, FinanceKind.TravelCosts, -travel, m.Competition, note);
                    if (!neutral) continue;
                }
                if (m.Attendance <= 0 && !m.Played) Attendance.Settle(world, m);   // olağan akışta AdvanceDay günün maçlarını önce kesinleştirir
                long gate = neutral ? m.Gate / 2 : m.Gate;   // seyirci × bölüm fiyatları (Sim.Attendance); tarafsız sahada yarısı
                if (gate <= 0) continue;
                Book(club, today, FinanceKind.GateReceipts, gate, m.Competition, note + " · " + m.Attendance.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " attendance");
                long md = (long)Math.Round(gate * c.IncomeMatchDayPct / 100.0);
                if (md > 0) Book(club, today, FinanceKind.MatchDayIncome, md, m.Competition, note);
                long mde = (long)Math.Round(gate * c.ExpenseMatchDayPct / 100.0);
                if (mde > 0) Book(club, today, FinanceKind.MatchDayExpenses, -mde, m.Competition, note);
            }
        }
    }
}
