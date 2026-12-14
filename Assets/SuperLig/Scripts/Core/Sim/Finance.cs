using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Kulüp gelirleri (Finans §4). Tek kasa (Club.Balance, FM gibi): bütün gelir ve giderler, bonservis ve satışlar, kredi anaparası oradan; transfer bütçesi (Club.TransferBudget) bonservise harcama sınırıdır
    /// (BookTransfer kasaya işler ve sınırı da oynatır). Her hareket defterde (Club.Ledger) satır olur.
    /// Günlük akış (GameSession.AdvanceDay → Daily): AY SONU (biten ayın son günü tarihiyle, yeni ayın ilk günü işlenir) sponsorluk (başarıya göre, SponsorshipOf) ve forma / ürün geliri (ayın başarısına göre kura + yeni gelen yıldızların forma satışı, Merchandising); kombine (Season Tickets) sezon başında bölüm bölüm satılır (Sim.SeasonTickets);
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

        /// <summary>
        /// FORMA / ÜRÜN SATIŞI (Merchandising; ay sonu, biten ayın son günü tarihiyle — tasarım Finans §4.5). İki satır:
        /// 1) AYLIK SATIŞ — ayın başarısı S (MonthSuccess: resmî maçlarda maç başı puanın 3'e oranı; o ay resmî maç yoksa GameConfig.MerchNoMatchScore) aralığı belirler:
        ///    alt uç MerchLow[0] → MerchHigh[0], üst uç MerchLow[1] → MerchHigh[1] (S ile doğrusal); tutar bu aralıktan kulüp + ay başına kura (MerchUnit), €10K'ya yuvarlı.
        /// 2) YILDIZ FORMASI — ay içinde gelen (transferle — Player.JoinedOn — ya da kiralıkla — PlayerLoan.Starts) ve ay sonunda kulüpte olan oyuncu başına: yıldızı (BaseStars — form yıldızı sayılmaz) MerchStarLevels[1] ve
        ///    üstüyse MerchStarBonusTop, MerchStarLevels[0] ve üstüyse MerchStarBonus aralığından kura (oyuncu + ay başına). Oyunun kuruluş günü (sezon başı: draft ve kadro tamamlama) gelenler sayılmaz.
        /// Deterministik (dünya seed'i + kulüp + oyuncu + ay): çevrimiçi her kopyada aynı.
        /// </summary>
        public static void Merchandising(World world, Club club, DateTime end, string month)
        {
            var c = GameConfig.Current; var m0 = new DateTime(end.Year, end.Month, 1);
            double s = MonthSuccess(world, club, m0, end);
            double At(long[] a, int i) => a != null && a.Length > i ? a[i] : 0;
            double lo = At(c.MerchLow, 0) + (At(c.MerchHigh, 0) - At(c.MerchLow, 0)) * s, hi = At(c.MerchLow, 1) + (At(c.MerchHigh, 1) - At(c.MerchLow, 1)) * s;
            long amount = Round10K(lo + (Math.Max(lo, hi) - lo) * MerchUnit(world, club.Id, 0, end));
            if (amount > 0) Book(club, end, FinanceKind.Merchandising, amount, null, month);
            // yıldız formaları: ay içinde gelen, ay sonunda kulüpte olan oyuncular (transfer + kiralık; kuruluş günü hariç)
            var start = world.Settings.SeasonStart.Date; var arrived = new SortedDictionary<int, Player>();
            foreach (var p in club.PlayerIds.Select(world.GetPlayer))
                if (p != null && p.JoinedOn.HasValue && p.JoinedOn.Value.Date > start && p.JoinedOn.Value.Date >= m0 && p.JoinedOn.Value.Date <= end) arrived[p.Id] = p;
            foreach (var l in world.Loans)
            {
                if (l.ToClubId != club.Id || l.Status != LoanStatus.Active || l.Starts.Date < m0 || l.Starts.Date > end) continue;
                var p = world.GetPlayer(l.PlayerId); if (p != null && p.ClubId == club.Id) arrived[p.Id] = p;
            }
            double lv0 = c.MerchStarLevels != null && c.MerchStarLevels.Length > 0 ? c.MerchStarLevels[0] : 3.5, lv1 = c.MerchStarLevels != null && c.MerchStarLevels.Length > 1 ? c.MerchStarLevels[1] : 4.5;
            foreach (var p in arrived.Values)
            {
                double st = p.BaseStars; var r = st >= lv1 ? c.MerchStarBonusTop : st >= lv0 ? c.MerchStarBonus : null; if (r == null) continue;
                long b = Round10K(At(r, 0) + (Math.Max(At(r, 0), At(r, 1)) - At(r, 0)) * MerchUnit(world, club.Id, p.Id, end));
                if (b > 0) Book(club, end, FinanceKind.Merchandising, b, null, $"{month} · shirt sales: {p.Name} ({st:0.#}★)");
            }
        }

        /// <summary>Kulübün ayın başarısı (0–1): o ayın oynanmış resmî maçlarında (lig, kupa, Avrupa; hazırlık sayılmaz) maç başı puan / 3 — galibiyet 3, beraberlik (penaltıyla biten dâhil) 1.
        /// O ay resmî maç yoksa GameConfig.MerchNoMatchScore.</summary>
        public static double MonthSuccess(World world, Club club, DateTime from, DateTime to)
        {
            int n = 0, pts = 0;
            foreach (var m in world.MatchesOf(club.Id))
            {
                if (!m.Played || m.Competition == CompetitionKind.Friendly || m.Date.Date < from.Date || m.Date.Date > to.Date) continue;
                bool home = m.HomeClubId == club.Id; int f = home ? m.HomeGoals : m.AwayGoals, a = home ? m.AwayGoals : m.HomeGoals;
                pts += f > a ? 3 : f == a ? 1 : 0; n++;
            }
            return n == 0 ? Math.Max(0, Math.Min(1, GameConfig.Current.MerchNoMatchScore)) : pts / (3.0 * n);
        }

        /// <summary>Ürün satışının kurası (0–1): dünya seed'i + kulüp + oyuncu (0 = aylık satış) + aydan deterministik (scout masrafıyla aynı karma, ayrı tuz).</summary>
        private static double MerchUnit(World world, int clubId, int playerId, DateTime monthEnd)
        {
            uint h = unchecked((uint)world.Settings.Seed * 2654435761u ^ (uint)clubId * 40503u ^ (uint)playerId * 2246822519u ^ (uint)(monthEnd.Year * 12 + monthEnd.Month) * 3266489917u ^ 0x3E2Cu);
            h ^= h >> 16; h = unchecked(h * 0x85ebca6b); h ^= h >> 13; h = unchecked(h * 0xc2b2ae35); h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216.0;
        }

        private static long Round10K(double v) => (long)Math.Round(v / 10_000.0) * 10_000;

        /// <summary>
        /// YÖNETİMİN TRANSFER BÜTÇESİ (Finans §2.1; GameSession.BoardBudgets çağırır): kış (1 Ocak — ara transfer) ya da sezon sonu (1 Haziran — yeni sezon) duyurusunda kulübün transfer bütçesine
        /// eklenecek tutar, o günkü kasaya ve lig sırasına göre — kasa, O GÜN işlenen transfer paraları olmadan okunur (BoardBalance). Kasa ≥ 0 → taban aralığından kura + kasa × yüzde aralığından kura. Kasa &lt; 0 ve lig sırası ilk BoardSuccessTop içinde →
        /// taban aralığından: ilk BoardSuccessUpper sıra aralığın üst yarısından, sonrakiler alt yarısından. Kasa &lt; 0 ve başarısız → zarar aralığının alt ucu + (üst − alt) × kura × (1 − borç / sınır);
        /// sınır önce BoardLossLimit aralığından kurayla çekilir, borç sınıra varınca yalnız alt uç kalır. Kuralar dünya seed'i + kulüp + günden deterministik (her kopyada aynı); €10K'ya yuvarlı.
        /// Dönen Case: 0 kasa artıda, 1 ekside ve başarılı, 2 ekside ve başarısız; Rank: lig sırası (0 = ligde değil).
        /// </summary>
        public static (long Amount, int Case, int Rank) BoardBudget(World world, Club club, DateTime day, bool summer)
        {
            var c = GameConfig.Current;
            double At(long[] a, int i) => a != null && a.Length > i ? a[i] : 0;
            double Pc(double[] a, int i) => a != null && a.Length > i ? a[i] : 0;
            long[] bas = summer ? c.BoardSummerBase : c.BoardWinterBase, loss = summer ? c.BoardSummerLoss : c.BoardWinterLoss; double[] pct = summer ? c.BoardSummerPct : c.BoardWinterPct;
            double u1 = BoardUnit(world, club.Id, day, 1), u2 = BoardUnit(world, club.Id, day, 2), u3 = BoardUnit(world, club.Id, day, 3);
            double lo = At(bas, 0), hi = Math.Max(lo, At(bas, 1));
            long bal = BoardBalance(club, day); int rank = MoraleModel.LeagueRank(world, club.Id);
            if (bal >= 0)
            {
                double p0 = Pc(pct, 0), p1 = Math.Max(p0, Pc(pct, 1));
                return (Round10K(lo + (hi - lo) * u1 + bal * (p0 + (p1 - p0) * u2) / 100.0), 0, rank);
            }
            if (rank >= 1 && rank <= c.BoardSuccessTop)
            {
                double mid = (lo + hi) / 2;   // kademeli: ilk BoardSuccessUpper sıra üst yarıdan, sonrakiler alt yarıdan
                return (Round10K(rank <= c.BoardSuccessUpper ? mid + (hi - mid) * u1 : lo + (mid - lo) * u1), 1, rank);
            }
            double l0 = At(loss, 0), l1 = Math.Max(l0, At(loss, 1));
            double m0 = At(c.BoardLossLimit, 0), m1 = Math.Max(m0, At(c.BoardLossLimit, 1)), limit = m0 + (m1 - m0) * u3;   // zararın sınırı: önce bu çekilir
            double share = limit > 0 ? Math.Max(0, 1 - (-(double)bal) / limit) : 0;
            return (Round10K(l0 + (l1 - l0) * u1 * share), 2, rank);
        }

        /// <summary>Yönetimin bütçe hesabında okunan kasa (karar: transfer parası çift etki yapmasın): o günkü kasa, O GÜN işlenen transfer paraları olmadan — günün satış gelirleri (Players Sold:
        /// tamamlanan satışın peşin bonservisi, gelen taksit ve ek kalemler — transfer bütçesine ayrıca doğrudan eklenmiştir, BookTransfer) geri çıkarılır, günün bonservis giderleri (Transfer Fees:
        /// katılan alımın bonservisi, imza parası, menajer ücreti, ödenen taksit ve ek kalemler, oyuncunun satış payı — alımın bedeli onay günü transfer bütçesinden düşülmüştür) geri eklenir.
        /// Pencere açılışında (1 Ocak) tamamlanan satış ve alımlar böylece yönetimin hesabına girmez; önceki günlerde işlenenler kasadadır.</summary>
        public static long BoardBalance(Club club, DateTime day)
        {
            long moved = 0; var d = day.Date;
            foreach (var e in club.Ledger) if (e.Cash && e.Date == d && (e.Kind == FinanceKind.PlayersSold || e.Kind == FinanceKind.TransferFees)) moved += e.Amount;
            return club.Balance - moved;
        }

        /// <summary>Yönetim bütçesinin kurası (0–1): dünya seed'i + kulüp + gün + sıra numarasından deterministik (ürün satışıyla aynı karma, ayrı tuz).</summary>
        private static double BoardUnit(World world, int clubId, DateTime day, int n)
        {
            uint h = unchecked((uint)world.Settings.Seed * 2654435761u ^ (uint)clubId * 40503u ^ (uint)n * 2246822519u ^ (uint)(day.Year * 372 + day.Month * 31 + day.Day) * 3266489917u ^ 0xB0A7Du);
            h ^= h >> 16; h = unchecked(h * 0x85ebca6b); h ^= h >> 13; h = unchecked(h * 0xc2b2ae35); h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216.0;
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

        public static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        // ---------- ÖDÜL PARASI (karar; Finans §4.7; GameConfig Prize*) ----------

        /// <summary>Lig sırası ödülü (€): sezon sonu günü, sıra başına PrizeLeaguePerPlace — sonuncu 1 pay, şampiyon kulüp sayısı kadar pay. rank: kulübün sırası (ligde değilse 0, ödül 0).</summary>
        public static long PrizeLeague(World w, Club club, out int rank)
        {
            int n = w.SuperLigClubIds.Count; rank = MoraleModel.LeagueRank(w, club.Id);
            return rank <= 0 ? 0 : Math.Max(0, n - rank + 1) * GameConfig.Current.PrizeLeaguePerPlace;
        }

        private static long PrizeAt(long[] a, int i) => a != null && i >= 0 && i < a.Length ? Math.Max(0, a[i]) : 0;

        /// <summary>Kulübün bu sezon kupalarda ve Avrupa'da KAZANDIĞI ödül kalemleri (yarışma, defter notu, bugüne kadarki tutar) — yarışmaların durumundan okunur: Avrupa lig evresinde
        /// galibiyet ve beraberlikler ("League phase results": birikimli), kaldığı her eleme turu (o turun eşleşmesinde yer alıyorsa: "Knockout play-off", "Round of 16", "Quarter-final",
        /// "Semi-final", "Final") ve kupa ("Winners"); FA Cup'ta kazandığı her tur ("Third round win" …, "Final win") ve elendiği yarı final / final ("Semi-final", "Runners-up");
        /// Carabao Cup'ta kazandığı her tur ("First round win" …, "Final win") ve kaybettiği final ("Runners-up"). Bay geçilen tur para getirmez.
        /// Deftere yazılan tutar kalemin bu sezon yazılmış kısmından düşülerek bulunur (PrizeBooked): hesap her gün yinelenebilir, aynı para iki kez yazılmaz.</summary>
        public static List<(CompetitionKind comp, string note, long amount)> PrizeItems(World w, Club club)
        {
            var c = GameConfig.Current; var list = new List<(CompetitionKind, string, long)>();
            foreach (var ec in w.EuroCompetitions)
            {
                if (ec == null || !ec.Has(club.Id)) continue;
                var p = ec.Kind == CompetitionKind.ChampionsLeague ? c.PrizeChampionsLeague : c.PrizeEuropaLeague;
                int wins = 0, draws = 0;
                foreach (var m in ec.League)
                {
                    if (!m.Played || m.HomeClubId != club.Id && m.AwayClubId != club.Id) continue;
                    int gf = m.HomeClubId == club.Id ? m.HomeGoals : m.AwayGoals, ga = m.HomeClubId == club.Id ? m.AwayGoals : m.HomeGoals;
                    if (gf > ga) wins++; else if (gf == ga) draws++;
                }
                long results = wins * PrizeAt(p, 0) + draws * PrizeAt(p, 1);
                if (results > 0) list.Add((ec.Kind, "League phase results", results));
                foreach (var r in ec.Rounds)
                {
                    if (!r.Ties.Any(t => t.HighId == club.Id || t.LowId == club.Id)) continue;
                    var (i, name) = r.Stage == EuroStage.Playoffs ? (2, "Knockout play-off") : r.Stage == EuroStage.RoundOf16 ? (3, "Round of 16") : r.Stage == EuroStage.QuarterFinals ? (4, "Quarter-final")
                                  : r.Stage == EuroStage.SemiFinals ? (5, "Semi-final") : r.Stage == EuroStage.Final ? (6, "Final") : (-1, null);
                    if (PrizeAt(p, i) > 0) list.Add((ec.Kind, name, PrizeAt(p, i)));
                }
                if (ec.WinnerId == club.Id && PrizeAt(p, 7) > 0) list.Add((ec.Kind, "Winners", PrizeAt(p, 7)));
            }
            var fa = w.FaCup;
            if (fa != null && fa.ClubIds.Contains(club.Id))
                foreach (var r in fa.Rounds)
                {
                    var t = r.Ties.FirstOrDefault(x => x.HighId == club.Id || x.LowId == club.Id); if (t == null || !t.Decided) continue;
                    int i = (int)r.Stage - (int)CupStage.ThirdRound; bool won = t.WinnerId == club.Id;
                    string name = r.Stage == CupStage.ThirdRound ? "Third round" : r.Stage == CupStage.FourthRound ? "Fourth round" : r.Stage == CupStage.FifthRound ? "Fifth round"
                                : r.Stage == CupStage.QuarterFinals ? "Quarter-final" : r.Stage == CupStage.SemiFinals ? "Semi-final" : "Final";
                    long amount = won ? PrizeAt(c.PrizeFaCup, i) : r.Stage == CupStage.SemiFinals ? PrizeAt(c.PrizeFaCupLosers, 0) : r.Stage == CupStage.Final ? PrizeAt(c.PrizeFaCupLosers, 1) : 0;
                    if (amount > 0) list.Add((CompetitionKind.FaCup, won ? name + " win" : r.Stage == CupStage.Final ? "Runners-up" : name, amount));
                }
            var lc = w.LeagueCup;
            if (lc != null && lc.Has(club.Id))
                foreach (var r in lc.Rounds)
                {
                    var t = lc.TieOf(r, club.Id); if (t == null || !t.Decided) continue;
                    int i = (int)r.Stage - (int)LeagueCupStage.FirstRound; bool won = t.WinnerId == club.Id;
                    string name = r.Stage == LeagueCupStage.QuarterFinals ? "Quarter-final" : r.Stage == LeagueCupStage.SemiFinals ? "Semi-final" : LeagueCup.StageName(r.Stage);
                    long amount = won ? PrizeAt(c.PrizeLeagueCup, i) : r.Stage == LeagueCupStage.Final ? PrizeAt(c.PrizeLeagueCupLosers, 0) : 0;
                    if (amount > 0) list.Add((CompetitionKind.LeagueCup, won ? name + " win" : "Runners-up", amount));
                }
            return list;
        }

        /// <summary>Bu sezon deftere yazılmış ödül parası (€): yarışma ve — verilmişse — nota göre.</summary>
        public static long PrizeBooked(World w, Club club, CompetitionKind comp, string note = null)
        {
            var since = w.SeasonStartDate; long sum = 0;
            foreach (var en in club.Ledger) if (en.Kind == FinanceKind.PrizeMoney && en.Competition == comp && en.Date.Date >= since && (note == null || en.Note == note)) sum += en.Amount;
            return sum;
        }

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
                Merchandising(world, club, end, month);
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
