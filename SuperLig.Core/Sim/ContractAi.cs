using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// SÖZLEŞME GÖRÜŞMESİ — oyuncunun menajeri (tasarım §9 "Sözleşme ekranı"; sayfa ContractOfferPage; komut ContractOfferCommand → GameSession.ContractOffer).
    /// Menajer teklifi YILLIK MAAŞ KARŞILIĞINA çevirir (PackageValue — paket): maaş tam; imza parası sözleşme yıllarına bölünüp ContractSigningCount payıyla; primler beklenen yıllık tutarın
    /// ContractBonusCount payıyla (beklenen lig maçı oyuncunun alan kulübün kadrosundaki sırasından, gol ve asist mevkiden, yarışma primi kulübün lig sırasından); N maçtan sonraki maaş ve
    /// yıllık artış getirdikleri ortalama yıllık fazlayla; oyuncunun satış payı değer × pay × ContractSellOnWorth, yıllara bölünür. Koşullu kalemler (primler, N maçtan sonraki maaş, satış payı)
    /// paketin en çok ContractCondShareMax payı kadar sayılır. Serbest kalma bedeli paketi büyütmez, isteği düşürür (ReleaseCut).
    /// İstek (Need): pazarlığın maaş isteği (Negotiation.WageAsk — Negotiator.Open: oyuncunun maaşının %90–120'si), serbest oyuncuda imza parası isteğinin maaş karşılığı eklenir.
    /// Paket isteği karşılıyorsa imza; altındaysa küçük şansla kabul; sabır her turda düşer (sabır türü ContractPatience — tur başına 100 / tür puan; isteğe uzaklık, ısrar ve menajer ücretindeki
    /// eksik hızlandırır), menajer diretir ya da biraz yumuşar, açılış isteğinin tabanının altına inmez. Menajer yalnız sabrı bitince masadan kalkar: absürt paket (isteğin NegInsultPct'inin altı)
    /// onu anında kaldırmaz — sabrı en hızlı düşürür, o tur yumuşamaz, ücretini indirmez, kalem önermez. Yanıt cümlesi sabırdan söz etmez (sabır çubuğu gösterir).
    /// Menajer ücreti ayrıca pazarlık edilir: teklif menajerin isteğinin altındaysa menajer karşı teklifinde ücretini ContractAgentFeeDrops kez, her seferinde ContractAgentFeeDrop % indirir
    /// (açılışın ContractAgentFeeFloor %'sinin altına inmez); eksik ücret sabrı en çok ContractAgentShortDrain % hızlandırır, imzayı engellemez.
    /// Karşı teklif menajerin şartlarından kurulur: menajer ücreti masadaki isteğe çıkarılır, serbest oyuncuda imza parası isteğe çıkarılır; eksik kalan paketin bir kısmı için
    /// menajer KALEM önerebilir (ContractCounterItemChance olasılıkla, karşı teklif başına bir değişiklik — ItemMove): menajerin bir kalemini pazarlık eder (primi artırır, serbest kalma
    /// bedelini indirir, yıllık artışı yükseltir) ya da kendi kalemini ekler (ilk 11 oyuncusu maç başı prim, forvet ve kanat gol primi, genç oyuncu serbest kalma bedeli, ötekiler yıllık artış ya da
    /// imza parası); kalan eksik maaşa eklenir. Bütün kuralar deterministiktir (oyuncu + alan kulüp; tur zarları tur sayısıyla).
    /// SÜRE: oyuncu kurayla ContractYearsAsk yıl ister (yaşı ContractYearsOldAge ve üstüyse ContractYearsAskOld; YearsAsk) — açılış şartlarında bu süre yazar. İstediğinden kısa süreli teklifi paketi ne olursa olsun
    /// imzalamaz (şanslı kabul de yok); karşı teklifte süre isteğe çekilir, tur olağan sabrı harcar. Menajer direnir: teklif art arda ContractYearsHold tur isteğin altında kalırsa bir yıl iner — görüşme başına
    /// en çok ContractYearsDrops kez, aralığının alt ucunun altına inmez (YearsFloor); istediğinden uzun süreyi kabul eder.
    /// Bu sınıf durumu (TransferDeal.Talks / Offer / Counter) günceller ve sonucu döner; bütçe, kadro ve mesaj etkilerini çağıran yapar.
    /// </summary>
    public static class ContractAi
    {
        public static readonly ContractItemKind[] BonusKinds = { ContractItemKind.AppearanceFee, ContractItemKind.GoalBonus, ContractItemKind.AssistBonus, ContractItemKind.LeagueTitleBonus, ContractItemKind.TopFourBonus, ContractItemKind.FaCupBonus, ContractItemKind.EuropeanCupBonus };
        public static readonly ContractItemKind[] ClauseKinds = { ContractItemKind.ReleaseClause, ContractItemKind.WageAfterGames, ContractItemKind.YearlyWageRise, ContractItemKind.SellOnPct };

        private const int ItSign = 1, ItFree = 2, ItAgent = 3, ItBonus = 4, ItApps = 5, ItGoal = 6, ItAssist = 7, ItReleaseNear = 8, ItReleaseFar = 9, ItSellOn = 10, ItRound = 11, ItCond = 12, ItAgentDrain = 13, ItAgentDrops = 14, ItAgentFloor = 15, ItItemChance = 16, ItPatience = 17, ItYears = 18, ItYearsHold = 19, ItYearsDrops = 20;

        /// <summary>Kuraların tohumu: oyuncu + alan kulüp — aynı görüşmede (ve yeniden açılan görüşmede) aynı teklif aynı değerlenir.</summary>
        private static long Seed(World w, Club club, Player p) => MoraleModel.Salt(w.Settings.Seed, 0xC0A7, p.Id, club.Id);
        private static double At(double[] a, int i, double fallback) => a != null && i >= 0 && i < a.Length ? a[i] : fallback;
        private static long RoundStep(double v, long step) { if (step <= 0) step = 1; return v <= 0 ? 0 : (long)Math.Round(v / step, MidpointRounding.AwayFromZero) * step; }
        private static long RoundUp(double v, long step) { if (step <= 0) step = 1; return v <= 0 ? 0 : (long)Math.Ceiling(v / step - 1e-9) * step; }

        // ---------- Menajerin istekleri ----------

        /// <summary>Menajerin kendi ücretinin AÇILIŞ isteği: açılış maaş isteğinin ContractAgentFeeAsk yüzdesi (imzada bir kez, transfer bütçesinden).</summary>
        public static long AgentFeeAsk(World w, Club club, Player p, Negotiation n)
        {
            var c = GameConfig.Current;
            return RoundStep(n.OpenWageAsk * MoraleModel.PickD(c.ContractAgentFeeAsk, MoraleModel.Salt(Seed(w, club, p), ItAgent), 15) / 100.0, c.ContractFeeStep);
        }

        /// <summary>Menajerin kendi ücretinin MASADAKİ isteği (TransferDeal.AgentAsk — pazarlıkla iner; yazılmamışsa açılış isteği).</summary>
        public static long AgentFeeNow(World w, Club club, Player p, TransferDeal deal) => deal.AgentAsk > 0 ? deal.AgentAsk : AgentFeeAsk(w, club, p, deal.Talks);

        /// <summary>Serbest oyuncunun imza parası isteği: açılış maaş isteğinin ContractFreeSigningAsk yüzdesi; kulübü olan oyuncu imza parası istemez (0).</summary>
        public static long SigningAsk(World w, Club club, Player p, Negotiation n, bool free)
        {
            if (!free) return 0;
            var c = GameConfig.Current;
            return RoundStep(n.OpenWageAsk * MoraleModel.PickD(c.ContractFreeSigningAsk, MoraleModel.Salt(Seed(w, club, p), ItFree), 35) / 100.0, c.ContractFeeStep);
        }

        /// <summary>Oyuncunun süre isteğinin aralığı: yaşı ContractYearsOldAge ve üstüyse ContractYearsAskOld, değilse ContractYearsAsk.</summary>
        private static int[] YearsRange(Player p) { var c = GameConfig.Current; return p.Age >= c.ContractYearsOldAge ? c.ContractYearsAskOld : c.ContractYearsAsk; }

        /// <summary>Süre isteğinin AÇILIŞI (yıl): aralıktan kura (oyuncu + alan kulüp başına), 1 … ContractYearsMax. Oyuncu bundan kısa süreli sözleşmeyi imzalamaz.</summary>
        public static int YearsAsk(World w, Club club, Player p) => Math.Max(1, Math.Min(GameConfig.Current.ContractYearsMax, MoraleModel.Pick(YearsRange(p), MoraleModel.Salt(Seed(w, club, p), ItYears))));

        /// <summary>Süre isteğinin tabanı (yıl): aralığın alt ucu — menajer ısrarla da bunun altına inmez.</summary>
        public static int YearsFloor(Player p)
        {
            var r = YearsRange(p); int lo = r == null || r.Length == 0 ? 1 : Math.Min(r[0], r.Length > 1 ? r[1] : r[0]);
            return Math.Max(1, Math.Min(GameConfig.Current.ContractYearsMax, lo));
        }

        /// <summary>Süre isteğinin MASADAKİ değeri (TransferDeal.YearsAsk — ısrarla bir yıl inebilir; yazılmamışsa açılış isteği).</summary>
        public static int YearsAskNow(World w, Club club, Player p, TransferDeal deal) => deal.YearsAsk > 0 ? deal.YearsAsk : YearsAsk(w, club, p);

        /// <summary>Menajerin sabır türü: sabrın kaç olağan turda biteceği (ContractPatience aralığından, oyuncu + alan kulüp başına kura). Görüşme açılırken Negotiation.Patience'a yazılır.</summary>
        public static int PatienceOf(World w, Club club, Player p) => Math.Max(1, MoraleModel.Pick(GameConfig.Current.ContractPatience, MoraleModel.Salt(Seed(w, club, p), ItPatience)));

        /// <summary>İmza parasının maaşa sayılan payı (0–1).</summary>
        private static double SigningCount(World w, Club club, Player p) => MoraleModel.PickD(GameConfig.Current.ContractSigningCount, MoraleModel.Salt(Seed(w, club, p), ItSign), 90) / 100.0;

        /// <summary>Açılış şartları — görüşme açılınca menajerin masaya koydukları: maaş isteği, serbest oyuncuda imza parası, menajer ücreti.</summary>
        public static ContractOffer Opening(World w, Club club, Player p, Negotiation n, bool free, int years)
            => new ContractOffer { Wage = n.WageAsk, Years = Math.Max(1, Math.Min(GameConfig.Current.ContractYearsMax, years)), SigningFee = SigningAsk(w, club, p, n, free), AgentFee = AgentFeeAsk(w, club, p, n) };

        // ---------- Değerleme ----------

        /// <summary>Oyuncunun alan kulübün kadrosundaki yeri: 0 ilk 11 · 1 rotasyon · 2 yedek — A takımındaki OVR sırasına göre (ContractSquadRanks). Kaleci kalecilerin arasında sıralanır:
        /// en iyisi ilk 11, ötekiler yedek.</summary>
        public static int SquadBand(World w, Club club, Player p)
        {
            var c = GameConfig.Current;
            int first = c.ContractSquadRanks != null && c.ContractSquadRanks.Length > 0 ? c.ContractSquadRanks[0] : 11, rot = c.ContractSquadRanks != null && c.ContractSquadRanks.Length > 1 ? c.ContractSquadRanks[1] : 18;
            var squad = w.PlayersOf(club).Where(x => x.Id != p.Id).ToList();
            int place;
            if (p.IsGoalkeeper) place = squad.Any(x => x.IsGoalkeeper && (x.Ovr > p.Ovr || x.Ovr == p.Ovr && x.Id < p.Id)) ? rot + 1 : 1;
            else place = squad.Count(x => x.Ovr > p.Ovr || x.Ovr == p.Ovr && x.Id < p.Id) + 1;
            return place <= first ? 0 : place <= rot ? 1 : 2;
        }

        /// <summary>Oyuncunun alan kulüpte bir sezonda çıkması beklenen lig maçı: kadrodaki yerine göre (SquadBand: ilk 11 · rotasyon · yedek) aralıktan kurayla.</summary>
        public static int ExpectedApps(World w, Club club, Player p)
        {
            var c = GameConfig.Current; int band = SquadBand(w, club, p);
            var range = band == 0 ? c.ContractAppsFirst : band == 1 ? c.ContractAppsRotation : c.ContractAppsBackup;
            return Math.Max(1, MoraleModel.Pick(range, MoraleModel.Salt(Seed(w, club, p), ItApps)));
        }

        /// <summary>Primlerin ve maaş maddelerinin beklenen tutarının sayılan payı (0–1).</summary>
        private static double BonusCount(World w, Club club, Player p) => MoraleModel.PickD(GameConfig.Current.ContractBonusCount, MoraleModel.Salt(Seed(w, club, p), ItBonus), 80) / 100.0;

        /// <summary>Mevki grubu: 0 forvet · 1 kanat ve on numara · 2 kenar orta saha · 3 merkez orta saha · 4 savunma (ve ön libero) · 5 kaleci.</summary>
        private static int PosGroup(Position pos)
        {
            switch (pos)
            {
                case Position.ST: case Position.CF: return 0;
                case Position.LW: case Position.RW: case Position.CAM: return 1;
                case Position.LM: case Position.RM: return 2;
                case Position.CM: return 3;
                case Position.GK: return 5;
                default: return 4;
            }
        }

        /// <summary>Lig maçı başına beklenen gol / asist: mevki grubunun oranı (ContractGoalRate / ContractAssistRate) × oyuncuya özgü sapma (ContractRateSpread).</summary>
        public static double GoalRate(World w, Club club, Player p)
            => At(GameConfig.Current.ContractGoalRate, PosGroup(p.Position), 0) * MoraleModel.PickD(GameConfig.Current.ContractRateSpread, MoraleModel.Salt(Seed(w, club, p), ItGoal), 1);
        public static double AssistRate(World w, Club club, Player p)
            => At(GameConfig.Current.ContractAssistRate, PosGroup(p.Position), 0) * MoraleModel.PickD(GameConfig.Current.ContractRateSpread, MoraleModel.Salt(Seed(w, club, p), ItAssist), 1);

        /// <summary>Paket: teklifin oyuncunun menajerinin gözündeki yıllık maaş karşılığı (€). Garanti kısım (maaş, imza parası, yıllık artış) tam yazılır; KOŞULLU kısım (primler, N maçtan sonraki
        /// maaş, oyuncunun satış payı) paketin en çok ContractCondShareMax payı kadar sayılır — menajer paranın çoğunu garanti ister, küçük maaş + büyük koşullu kalemle imzalamaz.</summary>
        public static double PackageValue(World w, Club club, Player p, ContractOffer o)
        {
            var c = GameConfig.Current; long seed = Seed(w, club, p);
            int years = Math.Max(1, o.Years);
            double g = o.Wage + o.SigningFee * SigningCount(w, club, p) / years;
            if (o.Items.Count == 0) return g;
            double count = BonusCount(w, club, p);
            double apps = ExpectedApps(w, club, p), cond = 0;
            foreach (var it in o.Items)
            {
                switch (it.Kind)
                {
                    case ContractItemKind.AppearanceFee: cond += it.Amount * apps * count; break;
                    case ContractItemKind.GoalBonus: cond += it.Amount * apps * GoalRate(w, club, p) * count; break;
                    case ContractItemKind.AssistBonus: cond += it.Amount * apps * AssistRate(w, club, p) * count; break;
                    case ContractItemKind.LeagueTitleBonus: cond += it.Amount * TransferAi.AchievementChance(w, club.Id, (int)BidAchievement.LeagueTitle) * count; break;
                    case ContractItemKind.TopFourBonus: cond += it.Amount * TransferAi.AchievementChance(w, club.Id, (int)BidAchievement.TopFour) * count; break;
                    case ContractItemKind.FaCupBonus: cond += it.Amount * TransferAi.AchievementChance(w, club.Id, (int)BidAchievement.FaCup) * count; break;
                    case ContractItemKind.EuropeanCupBonus: cond += it.Amount * TransferAi.AchievementChance(w, club.Id, (int)BidAchievement.EuropeanCup) * count; break;
                    case ContractItemKind.WageAfterGames:
                    {
                        // N lig maçına ulaşması beklenen süre (yıl) geçtikten sonra kalan sözleşme süresinde maaş farkı
                        double reach = it.N / Math.Max(1.0, apps);
                        cond += Math.Max(0, it.Amount - o.Wage) * Math.Max(0, years - reach) / years * count;
                        break;
                    }
                    case ContractItemKind.YearlyWageRise:
                    {
                        // sözleşme boyunca ortalama yıllık maaşın ilk yılın maaşını aşan kısmı (garanti: koşula bağlı değil)
                        double f = 1, sum = 0; for (int y = 0; y < years; y++) { sum += f; f *= 1 + it.N / 100.0; }
                        g += o.Wage * (sum / years - 1) * count;
                        break;
                    }
                    case ContractItemKind.SellOnPct:
                        cond += p.Value * (it.N / 100.0) * MoraleModel.PickD(c.ContractSellOnWorth, MoraleModel.Salt(seed, ItSellOn), 40) / 100.0 / years;
                        break;
                }
            }
            double k = Math.Max(0, Math.Min(0.95, MoraleModel.PickD(c.ContractCondShareMax, MoraleModel.Salt(seed, ItCond), 40) / 100.0));
            return g + Math.Min(cond, g * k / (1 - k));
        }

        /// <summary>Serbest kalma bedelinin maaş isteğine etkisi (0–1): bedel değerin ContractReleaseBands[0] katına kadarsa ContractReleaseNear, [1] katına kadarsa ContractReleaseFar; üstünde 0.</summary>
        public static double ReleaseCut(World w, Club club, Player p, ContractOffer o)
        {
            var rc = o.Find(ContractItemKind.ReleaseClause); if (rc == null || rc.Amount <= 0 || p.Value <= 0) return 0;
            var c = GameConfig.Current; long seed = Seed(w, club, p);
            double k = rc.Amount / (double)p.Value;
            if (k <= At(c.ContractReleaseBands, 0, 1.5)) return MoraleModel.PickD(c.ContractReleaseNear, MoraleModel.Salt(seed, ItReleaseNear), 10) / 100.0;
            if (k <= At(c.ContractReleaseBands, 1, 2.5)) return MoraleModel.PickD(c.ContractReleaseFar, MoraleModel.Salt(seed, ItReleaseFar), 4.5) / 100.0;
            return 0;
        }

        /// <summary>İstek: bu şartlarla imza için gereken paket (yıllık maaş karşılığı) — maaş isteği (serbest kalma bedeli düşürür) + serbest oyuncuda imza parası isteğinin maaş karşılığı.</summary>
        public static double Need(World w, Club club, Player p, Negotiation n, ContractOffer o, bool free)
        {
            double need = n.WageAsk * (1 - ReleaseCut(w, club, p, o));
            if (free) need += SigningAsk(w, club, p, n, true) * SigningCount(w, club, p) / Math.Max(1, o.Years);
            return need;
        }

        /// <summary>Menajer tabanında mı (artık inmez — "final").</summary>
        public static bool AtFloor(Negotiation n) => n.WageAsk <= FloorOf(n);
        private static long FloorOf(Negotiation n) => WageModel.Round((long)Math.Round((n.OpenWageAsk > 0 ? n.OpenWageAsk : n.WageAsk) * n.PlayerFloorPct / 100.0));

        // ---------- Teklifin düzeltilmesi ve denetimi ----------

        /// <summary>Teklifi kurallara oturtur (yuvarlama, sınırlar, kalem sırası); geçersizse hata cümlesi döner, geçerliyse null.</summary>
        public static string Normalize(ContractOffer o)
        {
            if (o == null) return "invalid offer";
            var c = GameConfig.Current;
            o.Wage = WageModel.Round(o.Wage); if (o.Wage < c.WageMin) return "Enter a wage.";
            o.Years = Math.Max(1, Math.Min(c.ContractYearsMax, o.Years));
            o.SigningFee = RoundStep(o.SigningFee, c.ContractFeeStep); o.AgentFee = RoundStep(o.AgentFee, c.ContractFeeStep);
            if (o.Items == null) o.Items = new List<ContractItem>();
            var seen = new HashSet<ContractItemKind>();
            foreach (var it in o.Items)
            {
                if (!BonusKinds.Contains(it.Kind) && !ClauseKinds.Contains(it.Kind)) return "invalid contract term";
                if (!seen.Add(it.Kind)) return $"\"{Label(it.Kind)}\" is in the offer twice.";
                it.Count = 0;
                switch (it.Kind)
                {
                    case ContractItemKind.AppearanceFee: case ContractItemKind.GoalBonus: case ContractItemKind.AssistBonus:
                        it.N = 0; it.Amount = RoundStep(it.Amount, c.ContractBonusStep); if (it.Amount <= 0) return $"Enter an amount for \"{Label(it.Kind)}\"."; break;
                    case ContractItemKind.LeagueTitleBonus: case ContractItemKind.TopFourBonus: case ContractItemKind.FaCupBonus: case ContractItemKind.EuropeanCupBonus:
                        it.N = 0; it.Amount = RoundStep(it.Amount, c.ContractFeeStep); if (it.Amount <= 0) return $"Enter an amount for \"{Label(it.Kind)}\"."; break;
                    case ContractItemKind.ReleaseClause:
                        it.N = 0; it.Amount = Money.RoundOffer(it.Amount); if (it.Amount <= 0) return "Enter the release fee."; break;
                    case ContractItemKind.WageAfterGames:
                        it.Amount = WageModel.Round(it.Amount);
                        if (it.N < 1 || it.N > c.ContractGamesMax) return $"The wage rise needs 1 to {c.ContractGamesMax} league games.";
                        if (it.Amount <= o.Wage) return "The wage after league games must be higher than the wage."; break;
                    case ContractItemKind.YearlyWageRise:
                        it.Amount = 0; if (it.N < 1 || it.N > c.ContractRiseMaxPct) return $"The yearly wage rise runs from 1% to {c.ContractRiseMaxPct}%."; break;
                    case ContractItemKind.SellOnPct:
                        it.Amount = 0; if (it.N < 1 || it.N > c.ContractSellOnMaxPct) return $"The player's share of his next fee runs from 1% to {c.ContractSellOnMaxPct}%."; break;
                }
            }
            o.Items = o.Items.OrderBy(i => (int)i.Kind).ToList();
            return null;
        }

        // ---------- Görüşme turu ----------

        /// <summary>Bir teklif turu: deal.Talks (tur, sabır, istek, satırlar, LastResponse), deal.Offer ve deal.Counter güncellenir. Agreed → lucky (isteğin altında kabul).
        /// offer önceden Normalize edilmiş olmalıdır.</summary>
        public static NegOutcome Offer(World w, int seat, Club club, Player p, TransferDeal deal, ContractOffer offer, out bool lucky)
        {
            var c = GameConfig.Current; var n = deal.Talks; lucky = false; bool free = !deal.SellerClubId.HasValue;
            long prevPack = n.LastWage;
            n.Round++;
            double pack = PackageValue(w, club, p, offer), need = Need(w, club, p, n, offer, free);
            n.LastWage = (long)Math.Round(pack); n.LastFee = deal.Fee; n.ClubAgreed = true;
            deal.Offer = offer.Clone();
            string sur = Negotiator.Surname(p.Name), terms = Describe(offer, false);
            int pick = p.Id * 7 + n.Round * 3 + seat;
            long rs = MoraleModel.Salt(Seed(w, club, p), ItRound, n.Round);
            double insult = c.NegInsultPct / 100.0;
            bool insulting = pack < need * insult;
            // Absürt paket (isteğin NegInsultPct'inin altı) menajeri masadan kaldırmaz: sabrı en hızlı düşürür (uzaklık çarpanı 2), o tur şanslı kabul, yumuşama, ücret inişi ve kalem önerisi yoktur
            // Kabul: paket isteği karşılıyorsa; altındaysa küçük şansla (isteğe yakınlıkla orantılı)
            // Süre: oyuncu istediğinden kısa süreli sözleşmeyi paketi ne olursa olsun imzalamaz (şanslı kabul de yok)
            int yearsAsk = YearsAskNow(w, club, p, deal); bool shortYears = offer.Years < yearsAsk;
            bool agreed = pack >= need - 0.5 && !shortYears;
            if (!agreed && !insulting && !shortYears && MoraleModel.Unit(MoraleModel.Salt(rs, 1)) < c.NegLuckPct / 100.0 * (1 - Gap(pack, need, insult))) agreed = lucky = true;
            if (agreed)
            {
                n.Status = NegotiationStatus.Agreed; n.PlayerAgreed = true; n.CounterFee = 0; n.CounterWage = 0; deal.Counter = null;
                n.PlayerLine = lucky ? "settles for less than he asked" : "happy with the terms ✓";
                n.LastResponse = lucky
                    ? Negotiator.Pick(pick, $"They blinked first! {p.Name} signs: {terms} — below what his agent was holding out for.",
                                            $"A bargain: {p.Name} accepts {terms}, under his agent's asking terms.",
                                            $"Surprise handshake — {p.Name} takes {terms}, cheaper than his agent wanted.")
                    : Negotiator.Pick(pick, $"DEAL! {p.Name} signs: {terms}.",
                                            $"Handshakes all round — {p.Name} accepts {terms}.",
                                            $"Pens out: {p.Name} is yours on {terms}.");
                GameLog.Event(w.Calendar.Today, $"sözleşme ANLAŞMA ({club.Name} ← {p.Name}) tur {n.Round}: {Describe(offer, true)}; paket {Money.Format((long)pack)}, istek {Money.Format((long)need)}{(lucky ? "; şanslı kabul" : "")}");
                return NegOutcome.Agreed;
            }
            // Sabır: temel 100 / Patience; paket istekten uzaksa (absürt eşiğine doğru) 2 kata kadar; iyileşmeyen paket (ısrar) ek ceza; menajer ücreti masadaki isteğin altındaysa
            // eksikle orantılı, en çok ContractAgentShortDrain % hızlanır (oyuncunun parasındaki eksikten çok daha az)
            long seed = Seed(w, club, p);
            long agentAsk = AgentFeeNow(w, club, p, deal);
            double gap = Gap(pack, need, insult);
            bool insist = n.Round > 1 && n.LastWage <= prevPack;
            double feeShort = agentAsk <= 0 ? 0 : Math.Max(0, 1 - offer.AgentFee / (double)agentAsk);
            double feeDrain = MoraleModel.PickD(c.ContractAgentShortDrain, MoraleModel.Salt(seed, ItAgentDrain), 15) / 100.0;
            int drain = (int)Math.Round(100.0 / Math.Max(1, n.Patience) * (1 + gap) * (insist ? 1 + c.NegInsistPenaltyPct / 100.0 : 1) * (1 + feeShort * feeDrain));
            n.Mood -= drain;
            if (n.Round == 1 && n.Mood < c.NegFirstRoundMoodMin) n.Mood = c.NegFirstRoundMoodMin;   // ilk teklif ne olursa olsun masadan kalkmaz
            if (n.Mood <= 0)
            {
                n.Mood = 0; n.Status = NegotiationStatus.WalkedAway; n.CounterFee = 0; n.CounterWage = 0; n.PlayerAgreed = false; deal.Counter = null;
                n.PlayerLine = "agent walked out";
                n.LastResponse = Negotiator.Pick(pick, $"{sur}'s agent has had enough — {n.Round} rounds of haggling and he is gone for good.",
                                                       $"{sur}'s agent stands up mid-sentence: \"We're done here.\" He will not be back.",
                                                       $"Too much haggling. {sur}'s agent walks out and blocks your number.");
                GameLog.Event(w.Calendar.Today, $"sözleşme ({club.Name} → {p.Name}) tur {n.Round}: menajerin sabrı bitti (−{drain}) → masadan kalktı");
                return NegOutcome.WalkedAway;
            }
            // İstek: menajer diretir (PlayerHoldPct olasılıkla aynı rakam) ya da NegSoftenPct yumuşar; açılış isteğinin tabanının altına inmez; absürt pakete yumuşamaz.
            // Yumuşayan istek teklifin altına inecekse bu tur yumuşamaz (karşı teklif her zaman teklifin üstündedir).
            bool final = AtFloor(n), held = false;
            if (!insulting && !final)
            {
                held = MoraleModel.Unit(MoraleModel.Salt(rs, 2)) < n.PlayerHoldPct / 100.0;
                if (!held)
                {
                    long before = n.WageAsk, target = WageModel.Round((long)Math.Round(n.WageAsk * (1 - c.NegSoftenPct / 100.0)));
                    if (target >= n.WageAsk) target = n.WageAsk - c.ContractFeeStep;   // yuvarlama yumuşamayı yutmasın
                    n.WageAsk = Math.Max(FloorOf(n), target);
                    if (Need(w, club, p, n, offer, free) <= pack) { n.WageAsk = before; held = true; }
                    final = AtFloor(n);
                }
            }
            // Menajer kendi ücretinde pazarlık eder: teklif masadaki isteğinin altındaysa isteğini ContractAgentFeeDrops kez, her seferinde ContractAgentFeeDrop % indirir;
            // açılış isteğinin ContractAgentFeeFloor %'sinin ve teklifin altına inmez. Absürt pakette inmez.
            long agentWas = agentAsk;
            if (!insulting && offer.AgentFee < agentAsk && deal.AgentDrops < MoraleModel.Pick(c.ContractAgentFeeDrops, MoraleModel.Salt(seed, ItAgentDrops)))
            {
                long step = Math.Max(1, c.ContractFeeStep);
                long floor = RoundStep(AgentFeeAsk(w, club, p, n) * MoraleModel.PickD(c.ContractAgentFeeFloor, MoraleModel.Salt(seed, ItAgentFloor), 57) / 100.0, step);
                long next = RoundStep(agentAsk * (1 - MoraleModel.PickD(c.ContractAgentFeeDrop, MoraleModel.Salt(rs, 6), 20) / 100.0), step);
                if (next >= agentAsk) next = agentAsk - step;   // yuvarlama inişi yutmasın
                agentAsk = Math.Min(agentAsk, Math.Max(Math.Max(floor, offer.AgentFee), next));
                deal.AgentDrops++;
            }
            deal.AgentAsk = agentAsk;
            // Süre isteği: menajer direnir (karşı teklifte süre isteğe çekilir). Teklif art arda ContractYearsHold tur isteğin altında kalırsa bir yıl iner — görüşme başına en çok ContractYearsDrops kez,
            // aralığının alt ucunun (YearsFloor) altına inmez; absürt pakette inmez, o tur sayılmaz.
            string yearsNote = null;
            if (shortYears)
            {
                if (!insulting) deal.YearsPush++;
                bool drop = !insulting && yearsAsk > YearsFloor(p) && deal.YearsDrops < MoraleModel.Pick(c.ContractYearsDrops, MoraleModel.Salt(seed, ItYearsDrops))
                            && deal.YearsPush >= Math.Max(1, MoraleModel.Pick(c.ContractYearsHold, MoraleModel.Salt(seed, ItYearsHold, deal.YearsDrops)));
                if (drop) { yearsAsk--; deal.YearsDrops++; deal.YearsPush = 0; }
                yearsNote = drop ? $" His agent gives a year: {yearsAsk} years, no fewer." : $" {sur} will not sign for fewer than {yearsAsk} years.";
            }
            else deal.YearsPush = 0;
            deal.YearsAsk = yearsAsk;
            var counter = BuildCounter(w, club, p, n, offer, free, agentAsk, yearsAsk, rs, insulting, out string move);
            deal.Counter = counter; n.CounterFee = 0; n.CounterWage = counter.Wage; n.PlayerAgreed = false;
            string ask = Describe(counter, false);
            n.PlayerLine = insulting ? $"won't even discuss it — {ask}" : final ? $"final — {ask}" : held && n.Round > 1 ? $"won't budge — {ask}" : $"asks {ask}";
            n.LastResponse = Negotiator.Pick(pick, $"{sur}'s agent wants {ask}.",
                                                   $"Not yet. {sur}'s agent holds out for {ask}.",
                                                   $"{sur}'s agent slides his terms back across the table: {ask}.") + (yearsNote ?? "") + (move ?? "");
            GameLog.Event(w.Calendar.Today, $"sözleşme ({club.Name} → {p.Name}) tur {n.Round}: {Describe(offer, true)} — paket {Money.Format((long)pack)}, istek {Money.Format((long)need)} → karşı {Describe(counter, true)}; süre isteği {yearsAsk} yıl{(shortYears ? $" (teklif {offer.Years} yıl: kısa; ısrar {deal.YearsPush}, iniş {deal.YearsDrops})" : "")}; sabır {n.Mood} (−{drain}{(insist ? ", ısrar" : "")}{(feeShort > 0 ? $", menajer ücreti eksik %{feeShort * 100:0}" : "")}){(agentAsk < agentWas ? $"; menajer ücreti isteği {Money.Format(agentWas)} → {Money.Format(agentAsk)} ({deal.AgentDrops}. iniş)" : "")}{(move != null ? "; kalem:" + move : "")}{(insulting ? "; absürt paket, yumuşamadı" : final ? "; menajer tabanda" : held ? "; diretti" : "; yumuşadı")}");
            return NegOutcome.Counter;
        }

        /// <summary>Menajerin karşı teklifi: menajerin şartlarından — süre isteğin altındaysa isteğe çıkar; menajer ücreti masadaki isteğe çıkar; serbest oyuncuda imza parası isteğe çıkar (eksiği kapatmaya yettiği kadar);
        /// eksik paketin bir kısmı için menajer bir kalem önerebilir (ItemMove; move = yanıt cümlesine eklenen açıklama); kalan eksik maaşa eklenir — isteği karşılayan en düşük maaş.</summary>
        private static ContractOffer BuildCounter(World w, Club club, Player p, Negotiation n, ContractOffer offer, bool free, long agentAsk, int yearsAsk, long rs, bool insulting, out string move)
        {
            var c = GameConfig.Current; move = null;
            var ct = offer.Clone();
            if (ct.Years < yearsAsk) ct.Years = yearsAsk;   // süre isteğin altındaysa menajer onu isteğine çeker (eksik paket bu süreyle hesaplanır)
            if (ct.AgentFee < agentAsk) ct.AgentFee = agentAsk;
            double share = Math.Max(0.01, SigningCount(w, club, p)); int years = Math.Max(1, ct.Years);
            double Short() => Need(w, club, p, n, ct, free) - PackageValue(w, club, p, ct);
            if (free)
            {
                long ask = SigningAsk(w, club, p, n, true);
                if (ct.SigningFee < ask) ct.SigningFee = Math.Min(ask, Math.Max(ct.SigningFee, RoundUp(ct.SigningFee + Short() * years / share, c.ContractFeeStep)));
            }
            if (!insulting && Short() > 0.5) move = ItemMove(w, club, p, n, ct, free, rs);
            if (Short() > 0.5)
            {
                ct.Wage = RoundUp(ct.Wage + Short(), WageModel.Step);
                for (int guard = 0; guard < 200; guard++)
                {
                    ct.Items.RemoveAll(i => i.Kind == ContractItemKind.WageAfterGames && i.Amount <= ct.Wage);   // maaş o maddenin maaşına ulaştı: madde düşer
                    if (Short() <= 0.5) break;
                    ct.Wage += WageModel.Step;
                }
                // fazla istemesin: isteği hâlâ karşılayan en düşük maaşa iner (maaş artınca koşullu kalemlerin sayılan kısmı da artar — ilk sıçrama aşabilir)
                for (int guard = 0; guard < 200 && ct.Wage - WageModel.Step > offer.Wage; guard++)
                {
                    ct.Wage -= WageModel.Step;
                    if (Short() > 0.5) { ct.Wage += WageModel.Step; break; }
                }
            }
            return ct;
        }

        /// <summary>
        /// Menajerin karşı teklifte KALEM kullanması — eksik kalan paketi yalnız maaşa istemek yerine bir kısmını tek bir kalemle kapatmayı önerir (ct yerinde değişir; dönen cümle yanıta eklenir,
        /// değişiklik yoksa null). Olasılık ContractCounterItemChance (oyuncu + kulüp başına kura; tur başına zar). İki yol, ikisi de mümkünse yarı yarıya:
        ///   1) menajerin bir kalemini pazarlık eder — primi ContractCounterBonusRaise % artırır (eksiğin ContractCounterItemShare payını aşmayacak kadar), serbest kalma bedelini
        ///      ContractCounterReleaseCut % indirir (oyuncunun değerinin altına inmez), yıllık artışı ContractCounterRiseAdd puan yükseltir;
        ///   2) kendi kalemini ekler — kadroda ilk 11'e giren oyuncu maç başı prim, forvet / kanat / on numara gol primi (ikisi de eksiğin ContractCounterItemShare payı kadar değerde),
        ///      ContractCounterYoungAge yaşından genç oyuncu serbest kalma bedeli (değerin ContractCounterRelease katı); bunlardan hiçbiri uymuyorsa yıllık artış (ContractCounterRise %) ya da
        ///      imza parası (eksiğin payı kadar değerde).
        /// Yalnız eksiği gerçekten azaltan değişiklik yapılır (koşullu kalem sınırına takılan prim önerilmez); karşı teklif başına en çok bir değişiklik.
        /// </summary>
        private static string ItemMove(World w, Club club, Player p, Negotiation n, ContractOffer ct, bool free, long rs)
        {
            var c = GameConfig.Current; long seed = Seed(w, club, p);
            if (MoraleModel.Unit(MoraleModel.Salt(rs, 3)) >= MoraleModel.PickD(c.ContractCounterItemChance, MoraleModel.Salt(seed, ItItemChance), 50) / 100.0) return null;
            double Short() => Need(w, club, p, n, ct, free) - PackageValue(w, club, p, ct);
            double gap = Short(); if (gap <= 0.5) return null;
            double target = gap * MoraleModel.PickD(c.ContractCounterItemShare, MoraleModel.Salt(rs, 7), 45) / 100.0;
            double count = BonusCount(w, club, p), apps = ExpectedApps(w, club, p);
            int years = Math.Max(1, ct.Years); long bonusStep = Math.Max(1, c.ContractBonusStep), feeStep = Math.Max(1, c.ContractFeeStep);
            // Bir kalemin 1 €'sunun pakete yazdığı (koşullu sınır hesaba katılmadan): prim tutarını hedefe göre boyutlamak için
            double UnitOf(ContractItemKind k)
            {
                switch (k)
                {
                    case ContractItemKind.AppearanceFee: return apps * count;
                    case ContractItemKind.GoalBonus: return apps * GoalRate(w, club, p) * count;
                    case ContractItemKind.AssistBonus: return apps * AssistRate(w, club, p) * count;
                    case ContractItemKind.LeagueTitleBonus: return TransferAi.AchievementChance(w, club.Id, (int)BidAchievement.LeagueTitle) * count;
                    case ContractItemKind.TopFourBonus: return TransferAi.AchievementChance(w, club.Id, (int)BidAchievement.TopFour) * count;
                    case ContractItemKind.FaCupBonus: return TransferAi.AchievementChance(w, club.Id, (int)BidAchievement.FaCup) * count;
                    case ContractItemKind.EuropeanCupBonus: return TransferAi.AchievementChance(w, club.Id, (int)BidAchievement.EuropeanCup) * count;
                    default: return 0;
                }
            }
            long StepOf(ContractItemKind k) => k == ContractItemKind.AppearanceFee || k == ContractItemKind.GoalBonus || k == ContractItemKind.AssistBonus ? bonusStep : feeStep;

            // 1) menajerin kalemleri (pazarlığı yapılabilen türler)
            var mine = ct.Items.Where(i => ContractOffer.IsBonus(i.Kind) || i.Kind == ContractItemKind.ReleaseClause || i.Kind == ContractItemKind.YearlyWageRise).ToList();
            // 2) kendi ekleyeceği kalemler (0 = imza parası)
            var add = new List<ContractItemKind>();
            if (SquadBand(w, club, p) == 0 && ct.Find(ContractItemKind.AppearanceFee) == null) add.Add(ContractItemKind.AppearanceFee);
            int grp = PosGroup(p.Position);
            if ((grp == 0 || grp == 1) && ct.Find(ContractItemKind.GoalBonus) == null) add.Add(ContractItemKind.GoalBonus);
            if (p.Age < c.ContractCounterYoungAge && ct.Find(ContractItemKind.ReleaseClause) == null) add.Add(ContractItemKind.ReleaseClause);
            if (add.Count == 0)
            {
                if (ct.Find(ContractItemKind.YearlyWageRise) == null) add.Add(ContractItemKind.YearlyWageRise);
                if (ct.SigningFee <= 0) add.Add(0);
            }
            bool own = mine.Count > 0 && (add.Count == 0 || MoraleModel.Unit(MoraleModel.Salt(rs, 4)) < 0.5);
            double u = MoraleModel.Unit(MoraleModel.Salt(rs, 5));
            for (int pass = 0; pass < 2; pass++, own = !own)
            {
                if (own)
                {
                    int start = (int)(u * mine.Count);
                    for (int k = 0; k < mine.Count; k++)
                    {
                        var it = mine[(start + k) % mine.Count]; long amount = it.Amount; int num = it.N; string was = Describe(it);
                        if (ContractOffer.IsBonus(it.Kind))
                        {
                            double unit = UnitOf(it.Kind); if (unit <= 0) continue;
                            long cap = (long)Math.Round(it.Amount * (1 + MoraleModel.PickD(c.ContractCounterBonusRaise, MoraleModel.Salt(rs, 8), 35) / 100.0));
                            it.Amount = RoundStep(Math.Min(cap, it.Amount + target / unit), StepOf(it.Kind));
                        }
                        else if (it.Kind == ContractItemKind.ReleaseClause)
                            it.Amount = Math.Max(Money.RoundOffer(p.Value), Money.RoundOffer((long)Math.Round(it.Amount * (1 - MoraleModel.PickD(c.ContractCounterReleaseCut, MoraleModel.Salt(rs, 8), 17) / 100.0))));
                        else
                            it.N = Math.Min(c.ContractRiseMaxPct, it.N + Math.Max(1, MoraleModel.Pick(c.ContractCounterRiseAdd, MoraleModel.Salt(rs, 8))));
                        if ((it.Amount != amount || it.N != num) && Short() < gap - 1) return $" He would take less in wages for {Phrase(it)} instead of {was}.";
                        it.Amount = amount; it.N = num;   // eksiği azaltmadı: geri al
                    }
                }
                else
                {
                    int start = (int)(u * add.Count);
                    for (int k = 0; k < add.Count; k++)
                    {
                        var kind = add[(start + k) % add.Count];
                        if (kind == 0)
                        {
                            long fee = RoundStep(target * years / Math.Max(0.01, SigningCount(w, club, p)), feeStep); if (fee <= 0) continue;
                            ct.SigningFee = fee;
                            if (Short() < gap - 1) return $" He would take less in wages for a {Money.Format(fee)} signing-on fee.";
                            ct.SigningFee = 0; continue;
                        }
                        var it = new ContractItem { Kind = kind };
                        switch (kind)
                        {
                            case ContractItemKind.AppearanceFee: case ContractItemKind.GoalBonus:
                            { double unit = UnitOf(kind); if (unit <= 0) continue; it.Amount = RoundStep(target / unit, bonusStep); if (it.Amount <= 0) continue; break; }
                            case ContractItemKind.ReleaseClause:
                                it.Amount = Money.RoundOffer((long)Math.Round(p.Value * MoraleModel.PickD(c.ContractCounterRelease, MoraleModel.Salt(rs, 9), 2.0))); if (it.Amount <= 0) continue; break;
                            default:
                                it.N = Math.Max(1, Math.Min(c.ContractRiseMaxPct, MoraleModel.Pick(c.ContractCounterRise, MoraleModel.Salt(rs, 9)))); break;
                        }
                        ct.Items.Add(it);
                        if (Short() < gap - 1) { ct.Items = ct.Items.OrderBy(i => (int)i.Kind).ToList(); return $" He would take less in wages for {Phrase(it)}."; }
                        ct.Items.Remove(it);
                    }
                }
            }
            return null;
        }

        /// <summary>Paketin istekten uzaklığı: 0 = istekte, 1 = absürt eşiğinde (arası doğrusal).</summary>
        private static double Gap(double pack, double need, double insult)
        {
            double lo = need * insult; if (need <= lo || pack >= need) return 0; if (pack <= lo) return 1;
            return (need - pack) / (need - lo);
        }

        // ---------- Metin ----------

        public static string Label(ContractItemKind k) => k switch
        {
            ContractItemKind.AppearanceFee => "Appearance Fee",
            ContractItemKind.GoalBonus => "Goal Bonus",
            ContractItemKind.AssistBonus => "Assist Bonus",
            ContractItemKind.LeagueTitleBonus => "League Title Bonus",
            ContractItemKind.TopFourBonus => "Top Four Bonus",
            ContractItemKind.FaCupBonus => "FA Cup Bonus",
            ContractItemKind.EuropeanCupBonus => "European Trophy Bonus",
            ContractItemKind.ReleaseClause => "Minimum Fee Release Clause",
            ContractItemKind.WageAfterGames => "Wage After Reaching Club League Games",
            ContractItemKind.YearlyWageRise => "Yearly Wage Rise",
            _ => "Sell-On Fee Percentage",
        };

        public static string Describe(ContractItem it) => it.Kind switch
        {
            ContractItemKind.AppearanceFee => $"{Money.Format(it.Amount)} per league appearance",
            ContractItemKind.GoalBonus => $"{Money.Format(it.Amount)} per league goal",
            ContractItemKind.AssistBonus => $"{Money.Format(it.Amount)} per league assist",
            ContractItemKind.LeagueTitleBonus => $"{Money.Format(it.Amount)} for the league title",
            ContractItemKind.TopFourBonus => $"{Money.Format(it.Amount)} for a top-four finish",
            ContractItemKind.FaCupBonus => $"{Money.Format(it.Amount)} for winning the FA Cup",
            ContractItemKind.EuropeanCupBonus => $"{Money.Format(it.Amount)} for a European trophy",
            ContractItemKind.ReleaseClause => $"{Money.Format(it.Amount)} release clause",
            ContractItemKind.WageAfterGames => $"{Money.Format(it.Amount)} p/a after {it.N} league games",
            ContractItemKind.YearlyWageRise => $"{it.N}% yearly wage rise",
            _ => $"{it.N}% of his next transfer fee",
        };

        /// <summary>Kalemin cümle içindeki hali: tekil maddeler tanımlıkla ("a €40M release clause", "a 5% yearly wage rise").</summary>
        private static string Phrase(ContractItem it) => (it.Kind == ContractItemKind.ReleaseClause || it.Kind == ContractItemKind.YearlyWageRise ? "a " : "") + Describe(it);

        /// <summary>Şartların tek satırı: "€2.4M p/a for 3 years, €500K signing-on fee, €300K agent fee" (+ items: kalemler de yazılır).</summary>
        public static string Describe(ContractOffer o, bool items)
        {
            if (o == null) return "—";
            var parts = new List<string> { $"{Money.Format(o.Wage)} p/a for {o.Years} year{(o.Years == 1 ? "" : "s")}" };
            if (o.SigningFee > 0) parts.Add($"{Money.Format(o.SigningFee)} signing-on fee");
            if (o.AgentFee > 0) parts.Add($"{Money.Format(o.AgentFee)} agent fee");
            if (items) parts.AddRange(o.Items.Select(Describe));
            return string.Join(", ", parts);
        }
    }
}
