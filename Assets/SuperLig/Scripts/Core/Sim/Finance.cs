using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Kulüp gelirleri (Finans §4). Tek kasa (Club.Balance, FM gibi): bütün gelir ve giderler, bonservis ve satışlar, kredi anaparası oradan; transfer bütçesi (Club.TransferBudget) bonservise harcama sınırıdır
    /// (BookTransfer kasaya işler ve sınırı da oynatır). Her hareket defterde (Club.Ledger) satır olur.
    /// Günlük akış (GameSession.AdvanceDay → Daily): AY SONU (biten ayın son günü tarihiyle, yeni ayın ilk günü işlenir) sponsorluk (başarıya göre, SponsorshipOf) ve forma/ürün geliri; kombine (Season Tickets) sezon başında bölüm bölüm satılır (Sim.SeasonTickets);
    /// kulübün o günkü her maçında yarışmaya göre TV geliri (ev/deplasman); ev maçında bilet geliri (Gate Receipts = (seyirci − kombineli) × bölüm fiyatları, Sim.Attendance; not satırında seyirci sayısı) ve seyirci başına
    /// maç günü geliri (yiyecek, içecek, otopark). Ödül parası (lig sırası, kupa turları) ve oyuncu satışı maç sonuçları/transferlerle yazılır. Tutarlar GameConfig.Income*.
    /// Giderler (§6.5): ay sonu A takımı maaşları (yıllık toplamın 1/12'si, Player Wages) ve kuruluş yatırımlarının AYLIK işletme payları (Coaching / Scouting / Facilities
    /// yatırımının yüzdesi — *MonthlyPct, Youth Setup = U21 kadrosunun yıllık maaşının 1/12'si — kasayı oynatmaz, para dağılımda çıkmıştır; FinanceEntry.Cash = false); deplasman maçında yol gideri
    /// (Travel Costs, yarışmaya göre); ev maçında maç günü gideri (Match Day Expenses, bilet gelirinin yüzdesi). Dağılımın toplamı ve draft bonservisleri kuruluş parasıdır, gider
    /// değildir (bonservis StartUp kasa hareketi); sezon içi bonservis, kredi faizi ve scout görevi ücreti yerlerinde yazılır. Yapay zekâ kulüpleri de aynı akışı alır.
    /// Her ayın 1'i insan kulübüne biten ayın finans raporu gelir (MonthReport).
    /// </summary>
    public static class Finance
    {
        /// <summary>Deftere yazar ve kasaya işler (gelir +, gider −). Transfer bütçesi (sınır) buradan oynamaz (BookTransfer ya da çağıran).</summary>
        public static FinanceEntry Book(Club club, DateTime date, FinanceKind kind, long amount, CompetitionKind? comp = null, string note = "")
        {
            var e = Log(club, date, kind, amount, comp, note);
            club.Balance += amount;
            return e;
        }

        /// <summary>Transfer parası (FM): deftere yazar, KASAYA işler ve insan kulübünde transfer bütçesini (sınırı) de oynatır — kredi anaparası tam (+), oyuncu satışı bonservisin
        /// SaleToTransferBudgetPct yüzdesi kadar (+; FM'in "% of transfer revenue made available" ayarı). limit = false: yalnız kasa (sezon içi bonservis katılım günü — sınırdan anlaşma günü
        /// ayrılmıştı; kredi geri ödemesi — sınır değişmez). Yapay zekâ kulübünde yalnız kasa.</summary>
        public static FinanceEntry BookTransfer(Club club, DateTime date, FinanceKind kind, long amount, string note, bool limit = true)
        {
            var e = Book(club, date, kind, amount, null, note);
            if (limit && club.IsHuman) club.TransferBudget += kind == FinanceKind.PlayersSold ? SaleToBudget(amount) : amount;
            return e;
        }

        /// <summary>Satış bonservisinin transfer bütçesine eklenen payı (€; SaleToTransferBudgetPct).</summary>
        public static long SaleToBudget(long fee) => (long)Math.Round(fee * GameConfig.Current.SaleToTransferBudgetPct / 100.0);

        /// <summary>Yalnızca deftere yazar (kasa çağıranca işlenmiştir).</summary>
        public static FinanceEntry Log(Club club, DateTime date, FinanceKind kind, long amount, CompetitionKind? comp = null, string note = "")
        {
            var e = new FinanceEntry { Date = date.Date, Kind = kind, Competition = comp, Amount = amount, Note = note ?? "" };
            club.Ledger.Add(e);
            return e;
        }

        /// <summary>Yalnızca deftere yazar, kasayı OYNATMAZ ve kasa hareketi sayılmaz (Cash = false): sezon başı dağılımının aylık işletme payları; draft bonservisleri ve draft kredisi (kasa draft'ta boştur; transfer bütçesini çağıran oynatır).</summary>
        public static FinanceEntry LogNoCash(Club club, DateTime date, FinanceKind kind, long amount, string note)
        {
            var e = Log(club, date, kind, amount, null, note); e.Cash = false;
            return e;
        }

        /// <summary>Kuruluş yatırımının aylık işletme payı (ay sonu, biten ayın son günü tarihiyle; insan kulübü): Facilities yatırımının FacilitiesMonthlyPct yüzdesi
        /// (bakım ve işletme), Youth Setup U21 kadrosunun yıllık maaşının 1/12'si. Yatırımın kendisi kuruluş parasıdır (deftere yazılmaz); bu satırlar gider sekmesi ve kâr/zarar içindir, kasayı oynatmaz.</summary>
        public static void MonthlyAllocation(World world, Club club, DateTime today, string month)
        {
            var b = club.Budget; if (b == null || !b.Allocated) return;
            var c = GameConfig.Current;
            long Pct(long v, double pct) => (long)Math.Round(v * pct / 100.0);
            if (b.Facilities > 0 && c.FacilitiesMonthlyPct > 0) LogNoCash(club, today, FinanceKind.Facilities, -Pct(b.Facilities, c.FacilitiesMonthlyPct), month);
            long youthWages = club.YouthPlayerIds.Select(world.GetPlayer).Where(p => p != null).Sum(p => p.Wage) / 12;
            if (youthWages > 0) LogNoCash(club, today, FinanceKind.YouthSetup, -youthWages, month + " · U21 wages");
        }

        /// <summary>Bir scoutun bir aylık yol / otel / yemek masrafı: GameConfig.ScoutExpenseMonthlyMin…Max arasında, seed + kulüp + scout + aydan deterministik (her kopyada aynı), €100'e yuvarlı.</summary>
        public static long ScoutMonthlyCost(World world, Club club, Staff scout, DateTime monthEnd)
        {
            var c = GameConfig.Current; long lo = Math.Max(0, c.ScoutExpenseMonthlyMin), hi = Math.Max(lo, c.ScoutExpenseMonthlyMax);
            // karma (murmur sonu): yakın tohumlu System.Random'ın ilk değerleri birbirine yakın çıkıyordu (iki scout aynı tutar)
            uint h = unchecked((uint)world.Settings.Seed * 2654435761u ^ (uint)club.Id * 40503u ^ (uint)scout.Id * 2246822519u ^ (uint)(monthEnd.Year * 12 + monthEnd.Month) * 3266489917u ^ 0x5C07u);
            h ^= h >> 16; h = unchecked(h * 0x85ebca6b); h ^= h >> 13; h = unchecked(h * 0xc2b2ae35); h ^= h >> 16;
            double u = (h & 0xFFFFFF) / 16777216.0;
            return (long)Math.Round((lo + (hi - lo) * u) / 100.0) * 100;
        }

        /// <summary>Bu sezonun aylık sponsorluğu: ilk sezon herkese ayar varsayılanı; sonraki sezonlarda bir önceki sezonun başarı puanından kurulmuş kulüp değeri (Club.SponsorMonthly, geçerli sezondan itibaren).</summary>
        public static long SponsorshipOf(World world, Club club)
            => club.SponsorMonthly > 0 && world.Calendar.Season >= club.SponsorSeason ? club.SponsorMonthly : GameConfig.Current.IncomeSponsorshipMonthly;

        /// <summary>Sezon başarı puanı S (0–1) ve parçaları: lig sırası (şampiyon 1 · sonuncu 0), Avrupa merdiveni (Şampiyonlar Ligi: lig evresinde elenen 0,30 · play-off 0,40 · son 16 0,55 · çeyrek 0,70 ·
        /// yarı 0,85 · finalist 0,95 · şampiyon 1; Avrupa Ligi aynı merdiven × SponsorEuropaPct; Avrupa'da değil 0), FA Cup (kazanılan tur / 6: 3. turda elenen 0 … kupa 1).
        /// S = Σ parça × ağırlık (SponsorLeaguePct / SponsorEuroPct / SponsorCupPct, yüzde). Metin: gelen kutusu ve günlük için ("5th · Europa League last 16 · FA Cup semi-final").</summary>
        public static (double score, double league, double euro, double cup, string text) SeasonSuccess(World w, Club club)
        {
            var c = GameConfig.Current;
            int n = w.SuperLigClubIds.Count, rank = MoraleModel.LeagueRank(w, club.Id);
            double league = rank <= 0 || n < 2 ? 0 : (double)(n - rank) / (n - 1);
            string text = rank > 0 ? Ordinal(rank) : "no league";
            double euro = 0;
            foreach (var ec in w.EuroCompetitions)
            {
                if (ec == null || !ec.Has(club.Id)) continue;
                double v; string stage;
                if (ec.WinnerId == club.Id) { v = 1.0; stage = "winners"; }
                else
                {
                    var last = ec.Rounds.LastOrDefault(r => r.Ties.Any(t => t.HighId == club.Id || t.LowId == club.Id));
                    (v, stage) = last == null ? (0.30, "league phase") : last.Stage switch
                    {
                        EuroStage.Final => (0.95, "final"), EuroStage.SemiFinals => (0.85, "semi-final"), EuroStage.QuarterFinals => (0.70, "quarter-final"),
                        EuroStage.RoundOf16 => (0.55, "last 16"), _ => (0.40, "play-off"),
                    };
                }
                if (ec.Kind == CompetitionKind.EuropaLeague) v *= c.SponsorEuropaPct / 100.0;
                euro = Math.Max(euro, v); text += " · " + ec.Name + " " + stage;
            }
            double cup = 0;
            if (w.FaCup != null && w.FaCup.ClubIds.Contains(club.Id))
            {
                int rounds = w.FaCup.Rounds.Count(r => r.Ties.Any(t => t.HighId == club.Id || t.LowId == club.Id));
                int won = Math.Max(0, rounds - 1) + (w.FaCup.WinnerId == club.Id ? 1 : 0);
                cup = won / 6.0;
                text += " · FA Cup " + (w.FaCup.WinnerId == club.Id ? "winners" : won >= 5 ? "final" : won == 4 ? "semi-final" : won == 3 ? "quarter-final" : won == 2 ? "5th round" : won == 1 ? "4th round" : "3rd round");
            }
            double score = Math.Max(0, Math.Min(1, (c.SponsorLeaguePct * league + c.SponsorEuroPct * euro + c.SponsorCupPct * cup) / 100.0));
            return (score, league, euro, cup, text);
        }

        /// <summary>Başarı puanından sonraki sezonun aylık sponsorluğu: taban × (SponsorFloorPct + (SponsorCeilPct − SponsorFloorPct) × S) / 100, €100K'ya yuvarlı.</summary>
        public static long SponsorshipFor(double score)
        {
            var c = GameConfig.Current;
            double f = (c.SponsorFloorPct + (c.SponsorCeilPct - c.SponsorFloorPct) * Math.Max(0, Math.Min(1, score))) / 100.0;
            return Money.RoundFee((long)Math.Round(c.IncomeSponsorshipMonthly * f));
        }

        /// <summary>Sezon sonu (takvimdeki SeasonEnd günü): lig kulüplerinin başarı puanı ve sonraki sezonun sponsorluğu kulübe yazılır; dönen liste gelen kutusu / günlük için.</summary>
        public static List<(Club club, double score, long sponsor, string text)> CloseSeason(World w)
        {
            var list = new List<(Club, double, long, string)>();
            foreach (var id in w.SuperLigClubIds)
            {
                var club = w.GetClub(id); if (club == null) continue;
                var (score, _, _, _, text) = SeasonSuccess(w, club);
                club.SeasonScore = score; club.SponsorMonthly = SponsorshipFor(score); club.SponsorSeason = w.Calendar.Season + 1;
                list.Add((club, score, club.SponsorMonthly, text));
            }
            return list;
        }

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        /// <summary>Verilen günü içeren sezonun başladığı gün: kurulumdaki sezon başı tarihinin o güne kadarki son yıl dönümü (ilk sezondan geriye gitmez).</summary>
        public static DateTime SeasonStartFor(World world, DateTime day)
        {
            var ss = world.Settings.SeasonStart.Date; day = day.Date;
            if (day <= ss) return ss;
            DateTime On(int y) => new DateTime(y, ss.Month, Math.Min(ss.Day, DateTime.DaysInMonth(y, ss.Month)));
            return On(day.Year) <= day ? On(day.Year) : On(day.Year - 1);
        }

        /// <summary>
        /// Biten ayın finans raporu (gelen kutusu, ayın 1'i; GameSession.PostMonthlyFinanceReports): özet paragraf (ayın geliri, gideri, kâr / zararı ve sezonun kâr / zararı),
        /// gelir ve gider tabloları (kalem · ay · sezon başından ayın sonuna; ayda ya da sezonda tutarı olan kalemler, FINANCES sekmelerinin sırasıyla; son satır Total),
        /// varsa ayın kasa hareketleri (kuruluş bonservisleri, kredi alma / ödeme — gelir-gider dışı) ve genel durum (bakiye, transfer bütçesi, aylık maaş yükü, kredi).
        /// Aylık işletme payları (Cash = false) giderdir, tabloya girer. Dönen income / expense ayın toplamlarıdır (gider pozitif).
        /// </summary>
        public static (string title, string body, long income, long expense) MonthReport(World world, Club club, DateTime anyDayOfMonth)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var m0 = new DateTime(anyDayOfMonth.Year, anyDayOfMonth.Month, 1); var m1 = m0.AddMonths(1);
            var s0 = SeasonStartFor(world, m1.AddDays(-1));
            var month = club.Ledger.Where(e => e.Date >= m0 && e.Date < m1).ToList();
            var season = club.Ledger.Where(e => e.Date >= s0 && e.Date < m1).ToList();
            long Sum(List<FinanceEntry> es, Func<FinanceEntry, bool> f) => es.Where(f).Sum(e => e.Amount);
            long mi = Sum(month, e => FinanceInfo.IsIncome(e.Kind)), me = -Sum(month, e => FinanceInfo.IsExpense(e.Kind));
            long si = Sum(season, e => FinanceInfo.IsIncome(e.Kind)), se = -Sum(season, e => FinanceInfo.IsExpense(e.Kind));
            string mName = m0.ToString("MMMM", inv);
            string Cell(long v) => v == 0 ? "—" : Money.Format(Math.Abs(v));
            string PL(long v) => v >= 0 ? $"profit of {Money.Format(v)}" : $"loss of {Money.Format(-v)}";

            var sb = new System.Text.StringBuilder();
            sb.Append($"**{mName} {m0.Year}**: income {Money.Format(mi)}, expenditure {Money.Format(me)} — a **{PL(mi - me)}**. Season so far: a {PL(si - se)}.\n\n");
            void Table(string head, FinanceKind[] kinds, long mTot, long sTot)
            {
                sb.Append($"| {head} | {mName} | Season |\n");
                foreach (var k in kinds)
                {
                    long a = Sum(month, e => e.Kind == k), b = Sum(season, e => e.Kind == k);
                    if (a != 0 || b != 0) sb.Append($"| {FinanceInfo.Label(k)} | {Cell(a)} | {Cell(b)} |\n");
                }
                sb.Append($"| Total | {Cell(mTot)} | {Cell(sTot)} |\n\n");
            }
            Table("Income", FinanceInfo.IncomeKinds, mi, si);
            Table("Expenditure", FinanceInfo.ExpenseKinds, me, se);
            var moves = new[] { FinanceKind.StartFunds, FinanceKind.StartUp, FinanceKind.LoanTaken }
                .Select(k => (k, v: Sum(month, e => e.Kind == k && e.Cash))).Where(x => x.v != 0).Select(x => $"{FinanceInfo.Label(x.k)} {Money.Format(Math.Abs(x.v))}").ToList();   // yalnız kasayı oynatanlar (draft bonservisleri bütçeden düşer, kasadan değil)
            long wages = club.PlayerIds.Select(world.GetPlayer).Where(p => p != null && world.LoanOf(p) == null).Sum(p => p.Wage) / 12;   // kiralık gelenlerin maaş payı ayrı yazılır (GameSession.Loans.cs)
            long youth = club.YouthPlayerIds.Select(world.GetPlayer).Where(p => p != null).Sum(p => p.Wage) / 12;
            sb.Append($"Overall balance **{Money.Format(club.Balance)}** · transfer budget {Money.Format(club.TransferBudget)} · wages {Money.Format(wages)} a month" + (youth > 0 ? $" (U21 {Money.Format(youth)})" : "")
                + (club.Loan > 0 ? $" · loans {Money.Format(club.Loan)} outstanding ({club.LoanMonthsLeft()} months left, next payment {Money.Format(club.LoanNextPayment())})" : "") + "."
                + (moves.Count > 0 ? " Cash moves this month: " + string.Join(" · ", moves) + "." : ""));
            return ($"Finance report: {mName} {m0.Year}", sb.ToString(), mi, me);
        }

        /// <summary>Yeni güne geçildiğinde kulübün o günkü gelir ve giderleri. Deterministik: tutarlar sabit, sıra kulüp id sırası (çağıran).</summary>
        public static void Daily(World world, Club club, DateTime today)
        {
            var c = GameConfig.Current;
            // AY SONU: biten ayın aylık kalemleri (maaş, işletme payları, sponsorluk, ürün) yeni ayın ilk günü işlenir ve biten ayın SON GÜNÜNE yazılır — Temmuz'un kalemleri 1 Ağustos'ta,
            // 31 Temmuz tarihiyle (aylık tablolarda Temmuz'a düşer; ayın raporu aynı gün, hemen sonra yazılır). Oyun 1 Temmuz'da açılır: ilk işlenen ay Temmuz'dur, sezon başından önceki ay işlenmez.
            if (today.Day == 1 && today.AddDays(-1).Date >= world.Settings.SeasonStart.Date)
            {
                var end = today.AddDays(-1).Date;
                string month = end.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);
                long wages = club.PlayerIds.Select(world.GetPlayer).Where(p => p != null && world.LoanOf(p) == null).Sum(p => p.Wage) / 12;   // A takımı; U21 maaşları U21 bütçesinden (Youth Setup aylık payı). Kiralık GELEN oyuncu sayılmaz: maaşı kiralık şartlarındaki payla, ayrı satırda ödenir (GameSession.LoanSettle)
                if (wages > 0) Book(club, end, FinanceKind.Wages, -wages, null, month);
                long staff = StaffEffects.YearlyWages(world, club) / 12;   // teknik ekip ve scoutlar (Staff Wages; yıllık maaşların 1/12'si)
                if (staff > 0) Book(club, end, FinanceKind.StaffWages, -staff, null, month);
                var scouts = world.StaffOf(club).Where(s => s.Role == StaffRole.Scout).OrderBy(s => s.Id).ToList();   // scoutların yol / otel / yemek masrafı (Scouting; maaş dışı)
                if (scouts.Count > 0)
                {
                    long trips = scouts.Sum(s => ScoutMonthlyCost(world, club, s, end));
                    if (trips > 0) Book(club, end, FinanceKind.Scouting, -trips, null, $"{month} · {scouts.Count} scout{(scouts.Count == 1 ? "" : "s")}: travel, hotels, meals");
                }
                MonthlyAllocation(world, club, end, month);
                long sponsor = SponsorshipOf(world, club);
                if (sponsor > 0) Book(club, end, FinanceKind.Sponsorship, sponsor, null, month);
                if (c.IncomeMerchandisingMonthly > 0) Book(club, end, FinanceKind.Merchandising, c.IncomeMerchandisingMonthly, null, month);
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
                long gate = neutral ? m.Gate / 2 : m.Gate;   // maç bileti satışı: (seyirci − kombineli) × bölüm fiyatları (Sim.Attendance; kombine parası sezon başında alınmıştır); tarafsız sahada yarısı
                int heads = neutral ? m.Attendance / 2 : m.Attendance;
                if (gate > 0) Book(club, today, FinanceKind.GateReceipts, gate, m.Competition, note + " · " + m.Attendance.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " attendance");
                // maç günü geliri ve gideri seyirci başına (kombineli seyirci de yer, içer, park eder)
                long md = (long)Math.Round(heads * c.IncomeMatchDayPerHead);
                if (md > 0) Book(club, today, FinanceKind.MatchDayIncome, md, m.Competition, note);
                long mde = (long)Math.Round(heads * c.ExpenseMatchDayPerHead);
                if (mde > 0) Book(club, today, FinanceKind.MatchDayExpenses, -mde, m.Competition, note);
            }
        }
    }
}
