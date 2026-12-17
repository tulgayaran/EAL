using System;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// OYUNCU YENİ KULÜBE GELMEK İSTER Mİ (tasarım §9 "Oyuncunun isteği"). Kulübü satmaya razı olsa da oyuncu gitmeyebilir: bulunduğu kulüple alıcı kulübü karşılaştırır.
    /// KULÜBÜN ÇEKİCİLİĞİ (0–100; Of) = itibar × AppealWeights[0] + lig × [1] + Avrupa × [2] + FA Cup × [3] (yüzde):
    ///  · itibar — yapay zekâ kulübünde FM27'nin itibarı (Club.Reputation), eşdeğer Best XI gücüne çevrilip (RepOvr: GameConfig.ClubRepFm → ClubRepOvr) AppealStrength aralığından 0–100'e;
    ///    itibar verisi olmayan kulüpte kadro gücü (Strength: en iyi 11); insan kulübünde AppealNewClub (yeni kulüp);
    ///  · lig — sezonun ortalama sırası (oynanan her haftanın sonundaki sıra; 1. = 100 · sonuncu = 0), itibarla harmanlı: sıranın ağırlığı oynanan maç ÷ AppealLeagueMatches —
    ///    bugünkü sıra tek başına sayılmaz, birkaç haftalık liderlik kulübü dev yapmaz; İngiltere'nin alt lig kulübünde kadro gücünün AppealLowerLeaguePct %'si; yabancı kulüpte
    ///    (ligi oyunda oynanmaz) kadro gücü;
    ///  · Avrupa — Şampiyonlar Ligi AppealEurope[0] → [1], Avrupa Ligi [2] → [3]: ulaşılan tura göre (AppealEuroProgress: play-off, son 16, çeyrek, yarı, final; şampiyon tam); katılmıyorsa 0;
    ///  · FA Cup — geçilen tur / 6 (şampiyon 100); katılmıyorsa 0.
    /// FARK (Gap) = oyuncunun bugünkü yeri − alıcının çekiciliği. Bugünkü yeri kulübünün çekiciliğidir, ama kendi düzeyini aşamaz (Level: OVR'ı kadro gücü ölçeğinde — dev kulübün
    /// yedeği ya da zayıf oyuncu, düzeyinin üstünde kulüp beklemez); serbest oyuncuda kendi düzeyindeki kulübün itibar + lig payı eksi kulüpsüzlük indirimi (JoinFreeAgentCut).
    /// Oyuncunun kendi durumu farkı azaltır: bugünkü kulübünde ilk 11'de değil ve alıcıda ilk 11'e giriyorsa JoinPlayingTime, oynama süresinden mutsuzsa ya da kulübü
    /// transfer listesine koyduysa JoinUnhappy puan. AVRUPA BEKLENTİSİ farkı büyütür (EuroExpectation / EuroShortfall): yıldız Şampiyonlar Ligi, altı Avrupa Ligi bekler; alıcının
    /// Avrupa puanı beklentinin altındaysa eksik puan başına JoinEuroShortfall puan eklenir (taban olasılık yine geçerlidir). JoinVeteranAge yaş ve üstünde kalan fark JoinVeteran ile, sonra oyuncunun hırsıyla (JoinAmbition) ve yıldız titizliğiyle çarpılır
    /// (StarFactor: düzeyi JoinStarLevels aralığının altındaki oyuncuda 1, üstünde 1 + JoinStarPick, arası doğrusal — yıldız aşağı inmeye sıradan oyuncudan çok daha zor razı olur).
    /// OLASILIK (JoinChance): fark ≤ 0 → 1; değilse taban + (1 − taban) / (1 + e^((fark − JoinCurve[0]) / JoinCurve[1])) — taban oyuncu başına JoinFloor.
    /// KARAR (Willing): oyuncu + alıcı kulüp + sezon başına tek zar olasılıkla karşılaştırılır — aynı sezonda yeniden sormak sonucu değiştirmez; kulüplerin durumu değişince olasılık,
    /// onunla yanıt değişebilir. İsteksiz gelen oyuncu maaş isteğini fark puanı başına JoinWagePremium % artırır (WagePremium). Bütün kuralar deterministiktir (dünya tohumu + oyuncu).
    /// SEÇİM (ChoiceScore; tasarım §9 "Oyuncunun seçimi"): birden çok kulüple anlaşan oyuncu puanı en yüksek kulübü seçer — puan = −fark (Gap) + maaş puanı + kura. Maaş puanı: sözleşme paketinin
    /// (ContractAi.PackageValue) piyasa maaşını (MarketWage: bugünkü maaşı ile maaş modelinin büyüğü — yapay zekâ kulübünün verdiği) aştığı her %10 için JoinChoiceWage puan; kura ± JoinChoiceNoise
    /// (oyuncu + kulüp + sezon başına).
    /// </summary>
    public static class ClubAppeal
    {
        private const int ItAmbition = 1, ItFloor = 2, ItDice = 3, ItFree = 4, ItPlay = 5, ItUnhappy = 6, ItVeteran = 7, ItPremium = 8, ItStar = 9, ItEuro = 10, ItChoice = 11;
        /// <summary>FA Cup'ı kazanmak için geçilen tur sayısı (3. tur … final).</summary>
        private const int CupRounds = 6;

        private static long Seed(World w, Player p) => MoraleModel.Salt(w.Settings.Seed, 0xA99E, p.Id);
        private static double At(double[] a, int i, double fallback) => a != null && i < a.Length ? a[i] : fallback;
        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
        private static double Scale(double v)
        {
            var r = GameConfig.Current.AppealStrength; double lo = At(r, 0, 68), hi = At(r, 1, 88);
            return hi <= lo ? 0 : Clamp01((v - lo) / (hi - lo)) * 100;
        }

        /// <summary>Kadro gücü 0–100: en iyi 11'in ortalama OVR'ı, AppealStrength aralığından.</summary>
        public static double Strength(World w, Club club) => club == null ? 0 : Scale(club.Best11(w));

        /// <summary>KULÜBÜN İTİBAR GÜCÜ, Best XI ölçeğinde (OVR): FM27'nin itibarı (Club.Reputation) GameConfig.ClubRepFm → ClubRepOvr parçalı doğrusal tablosundan eşdeğer Best XI gücüne
        /// çevrilir (uçların dışında uç değer). İtibarı olmayan kulüpte (insan kulübü; veri yok; tablo boş) kadronun Best XI'i. Kulüpleri itibara göre dizen her yer bunu kullanır.</summary>
        public static double RepOvr(World w, Club club)
        {
            if (club == null) return 0;
            var c = GameConfig.Current; double[] x = c.ClubRepFm, y = c.ClubRepOvr;
            if (club.IsHuman || club.Reputation <= 0 || x == null || y == null || x.Length < 2 || y.Length < x.Length) return club.Best11(w);
            double r = club.Reputation;
            if (r <= x[0]) return y[0];
            for (int i = 1; i < x.Length; i++)
                if (r <= x[i]) return x[i] <= x[i - 1] ? y[i] : y[i - 1] + (y[i] - y[i - 1]) * (r - x[i - 1]) / (x[i] - x[i - 1]);
            return y[x.Length - 1];
        }

        /// <summary>İtibar 0–100: yapay zekâ kulübünde FM27'nin itibarı (RepOvr, kadro gücü ölçeğinden), insan kulübünde yeni kulüp değeri.</summary>
        public static double Reputation(World w, Club club) => club == null ? 0 : club.IsHuman ? GameConfig.Current.AppealNewClub : Scale(RepOvr(w, club));

        /// <summary>Lig payı 0–100. Lig kulübünde sezonun ortalama sırası (LeagueSeason: oynanan her haftanın sonundaki sıra, 1. = 100 · sonuncu = 0) itibarla harmanlanır:
        /// pay = (1 − k) × itibar + k × ortalama sıra puanı, k = oynadığı lig maçı ÷ AppealLeagueMatches (en çok 1) — bugünkü sıra tek başına sayılmaz, sıra sezon ilerledikçe ağırlık kazanır.</summary>
        public static double League(World w, Club club)
        {
            if (club == null) return 0;
            var c = GameConfig.Current;
            if (w.SuperLigClubIds.Contains(club.Id))
            {
                double rep = Reputation(w, club);
                var (score, played) = LeagueSeason(w, club.Id);
                if (played == 0) return rep;
                double k = Math.Min(1.0, played / (double)Math.Max(1, c.AppealLeagueMatches));
                return (1 - k) * rep + k * score;
            }
            double strength = Strength(w, club);
            if (club.InChampionship || club.Country == w.Settings.LeagueCountry) return strength * c.AppealLowerLeaguePct / 100.0;
            return strength;
        }

        // Sezonun lig sırası özeti (kulüp → ortalama sıra puanı, oynadığı maç): aynı dünya ve aynı oynanmış maçlar için bir kez hesaplanır
        private static readonly object CacheLock = new object();
        private static WeakReference<World> _cacheWorld; private static long _cacheKey = -1;
        private static System.Collections.Generic.Dictionary<int, (double score, int played)> _cache;

        /// <summary>Kulübün bu sezonki lig sırası puanı (0–100) ve oynadığı lig maçı: oynanan her haftanın sonunda sıra hesaplanır (puan, averaj, atılan gol, ad — LeagueRank ile aynı),
        /// 1. = 100 · sonuncu = 0 puana çevrilir; kulübün maç oynadığı haftaların ortalaması alınır ("20 haftanın kaçında lider").</summary>
        public static (double score, int played) LeagueSeason(World w, int clubId)
        {
            lock (CacheLock)
            {
                long key = 17;
                foreach (var m in w.Fixture.Matches) if (m.Played) key = unchecked(key * 31 + m.Round * 1009 + m.HomeClubId * 7 + m.HomeGoals * 131 + m.AwayGoals * 17 + 1);
                if (_cache == null || _cacheKey != key || _cacheWorld == null || !_cacheWorld.TryGetTarget(out var cw) || !ReferenceEquals(cw, w))
                {
                    _cache = BuildLeagueSeason(w); _cacheKey = key; _cacheWorld = new WeakReference<World>(w);
                }
                return _cache.TryGetValue(clubId, out var v) ? v : (0, 0);
            }
        }

        private static System.Collections.Generic.Dictionary<int, (double score, int played)> BuildLeagueSeason(World w)
        {
            var ids = w.SuperLigClubIds; int n = ids.Count;
            var pts = ids.ToDictionary(id => id, id => (p: 0, gd: 0, gf: 0));
            var sum = ids.ToDictionary(id => id, id => 0.0); var cnt = ids.ToDictionary(id => id, id => 0);
            var names = ids.ToDictionary(id => id, id => w.GetClub(id)?.Name ?? "");
            foreach (var round in w.Fixture.Matches.Where(m => m.Played && pts.ContainsKey(m.HomeClubId) && pts.ContainsKey(m.AwayClubId)).GroupBy(m => m.Round).OrderBy(g => g.Key))
            {
                var inRound = new System.Collections.Generic.HashSet<int>();
                foreach (var m in round)
                {
                    var h = pts[m.HomeClubId]; var a = pts[m.AwayClubId];
                    int hp = m.HomeGoals > m.AwayGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0, ap = m.AwayGoals > m.HomeGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0;
                    pts[m.HomeClubId] = (h.p + hp, h.gd + m.HomeGoals - m.AwayGoals, h.gf + m.HomeGoals);
                    pts[m.AwayClubId] = (a.p + ap, a.gd + m.AwayGoals - m.HomeGoals, a.gf + m.AwayGoals);
                    inRound.Add(m.HomeClubId); inRound.Add(m.AwayClubId);
                }
                var order = pts.OrderByDescending(kv => kv.Value.p).ThenByDescending(kv => kv.Value.gd).ThenByDescending(kv => kv.Value.gf).ThenBy(kv => names[kv.Key], StringComparer.Ordinal).Select(kv => kv.Key).ToList();
                for (int i = 0; i < order.Count; i++)
                    if (inRound.Contains(order[i])) { sum[order[i]] += n < 2 ? 0 : 100.0 * (n - 1 - i) / (n - 1); cnt[order[i]]++; }
            }
            return ids.ToDictionary(id => id, id => (cnt[id] == 0 ? 0 : sum[id] / cnt[id], cnt[id]));
        }

        /// <summary>Avrupa payı 0–100: katıldığı kupa ve ulaştığı tur.</summary>
        public static double Europe(World w, Club club)
        {
            if (club == null) return 0;
            var c = GameConfig.Current; double best = 0;
            foreach (var ec in w.EuroCompetitions)
            {
                if (ec == null || !ec.Has(club.Id)) continue;
                bool cl = ec.Kind == CompetitionKind.ChampionsLeague;
                double lo = At(c.AppealEurope, cl ? 0 : 2, cl ? 70 : 35), hi = At(c.AppealEurope, cl ? 1 : 3, cl ? 100 : 60);
                double prog;
                if (ec.WinnerId == club.Id) prog = 1;
                else
                {
                    var last = ec.Rounds.LastOrDefault(r => r.Ties.Any(t => t.HighId == club.Id || t.LowId == club.Id));
                    int i = last == null ? -1 : last.Stage == EuroStage.Final ? 4 : last.Stage == EuroStage.SemiFinals ? 3 : last.Stage == EuroStage.QuarterFinals ? 2 : last.Stage == EuroStage.RoundOf16 ? 1 : 0;
                    prog = i < 0 ? 0 : At(c.AppealEuroProgress, i, 15 + 20 * i) / 100.0;
                }
                best = Math.Max(best, lo + (hi - lo) * Clamp01(prog));
            }
            return best;
        }

        /// <summary>FA Cup payı 0–100: geçilen tur / 6.</summary>
        public static double Cup(World w, Club club)
        {
            if (club == null || w.FaCup == null || !w.FaCup.ClubIds.Contains(club.Id)) return 0;
            int rounds = w.FaCup.Rounds.Count(r => r.Ties.Any(t => t.HighId == club.Id || t.LowId == club.Id));
            int won = Math.Max(0, rounds - 1) + (w.FaCup.WinnerId == club.Id ? 1 : 0);
            return 100.0 * Math.Min(CupRounds, won) / CupRounds;
        }

        /// <summary>Kulübün çekiciliği 0–100.</summary>
        public static double Of(World w, Club club)
        {
            var wt = GameConfig.Current.AppealWeights;
            return (At(wt, 0, 40) * Reputation(w, club) + At(wt, 1, 30) * League(w, club) + At(wt, 2, 20) * Europe(w, club) + At(wt, 3, 10) * Cup(w, club)) / 100.0;
        }

        /// <summary>Oyuncunun kendi düzeyi 0–100: OVR'ı kadro gücü ölçeğinde (OVR'ı bir kulübün en iyi 11 ortalamasına eşit oyuncu o kulübün olağan ilk 11 oyuncusudur).</summary>
        public static double Level(Player p) => p == null ? 0 : Scale(p.Ovr);

        /// <summary>Oyuncunun bugünkü yeri: kulübünün çekiciliği, kendi düzeyini aşmamak üzere; serbest oyuncuda kendi düzeyindeki kulübün itibar + lig payı eksi kulüpsüzlük indirimi.</summary>
        public static double Home(World w, Player p)
        {
            var cur = p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null;
            if (cur != null) return Math.Min(Of(w, cur), Level(p));
            var c = GameConfig.Current;
            double cut = MoraleModel.PickD(c.JoinFreeAgentCut, MoraleModel.Salt(Seed(w, p), ItFree), 15);
            return Math.Max(0, Level(p) * (At(c.AppealWeights, 0, 40) + At(c.AppealWeights, 1, 30)) / 100.0 - cut);
        }

        /// <summary>Oyuncunun Avrupa beklentisi (Avrupa puanı ölçeğinde, 0 – Şampiyonlar Ligi katılım puanı): düzeyi JoinEuroLevels[0]'ın altındaki oyuncu Avrupa şartı koşmaz, [1] ve
        /// üstündeki oyuncu Şampiyonlar Ligi bekler, arası doğrusal (ortası Avrupa Ligi). Beklenti bugünkü kulübünün Avrupa puanını aşamaz: Avrupa'da oynamayan kulübün yıldızı
        /// (ve serbest oyuncu) Avrupa şartı koşmaz.</summary>
        public static double EuroExpectation(World w, Player p)
        {
            var cur = p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null;
            if (cur == null) return 0;
            var c = GameConfig.Current; double lo = At(c.JoinEuroLevels, 0, 60), hi = At(c.JoinEuroLevels, 1, 100);
            double t = hi <= lo ? (Level(p) >= hi ? 1 : 0) : Clamp01((Level(p) - lo) / (hi - lo));
            return Math.Min(t * At(c.AppealEurope, 0, 70), Europe(w, cur));
        }

        /// <summary>Avrupa eksiği (puan): oyuncunun beklentisi − alıcı kulübün Avrupa puanı; alıcı beklentiyi karşılıyorsa 0.</summary>
        public static double EuroShortfall(World w, Player p, Club buyer) => Math.Max(0, EuroExpectation(w, p) - Europe(w, buyer));

        /// <summary>Yıldız titizliği (farkın çarpanı, ≥ 1): oyuncunun düzeyi JoinStarLevels[0]'ın altındaysa 1, [1] ve üstündeyse 1 + JoinStarPick (oyuncu başına kura), arası doğrusal.</summary>
        public static double StarFactor(World w, Player p)
        {
            var c = GameConfig.Current; double lo = At(c.JoinStarLevels, 0, 75), hi = At(c.JoinStarLevels, 1, 100);
            double t = hi <= lo ? (Level(p) >= hi ? 1 : 0) : Clamp01((Level(p) - lo) / (hi - lo));
            return t <= 0 ? 1 : 1 + t * Math.Max(0, MoraleModel.PickD(c.JoinStarPick, MoraleModel.Salt(Seed(w, p), ItStar), 0.5));
        }

        /// <summary>Oyuncunun gözünde fark (puan): artı = alıcı daha az çekici. Oyuncunun durumu (oynama süresi, mutsuzluk / liste, yaş), hırsı ve yıldız titizliği uygulanmış.</summary>
        public static double Gap(World w, Player p, Club buyer)
        {
            var c = GameConfig.Current; long seed = Seed(w, p);
            double gap = Home(w, p) - Of(w, buyer);
            double euro = EuroShortfall(w, p, buyer);   // Avrupa beklentisi karşılanmıyorsa fark, eksik puan başına JoinEuroShortfall kadar büyür
            if (euro > 0) gap += euro * MoraleModel.PickD(c.JoinEuroShortfall, MoraleModel.Salt(seed, ItEuro), 0.8);
            var cur = p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null;
            if (cur != null && cur.Id != buyer.Id)
            {
                if (ContractAi.SquadBand(w, cur, p) > 0 && ContractAi.SquadBand(w, buyer, p) == 0) gap -= MoraleModel.PickD(c.JoinPlayingTime, MoraleModel.Salt(seed, ItPlay), 11);
                if (p.TransferListed || p.PlayingTimeHappiness == Happiness.Unhappy) gap -= MoraleModel.PickD(c.JoinUnhappy, MoraleModel.Salt(seed, ItUnhappy), 15);
            }
            if (gap <= 0) return gap;
            if (p.Age >= c.JoinVeteranAge) gap *= MoraleModel.PickD(c.JoinVeteran, MoraleModel.Salt(seed, ItVeteran), 0.7);
            return gap * MoraleModel.PickD(c.JoinAmbition, MoraleModel.Salt(seed, ItAmbition), 1) * StarFactor(w, p);
        }

        /// <summary>Gelme olasılığı 0–1.</summary>
        public static double JoinChance(World w, Player p, Club buyer)
        {
            if (p == null || buyer == null) return 0;
            var c = GameConfig.Current;
            double g = Gap(w, p, buyer); if (g <= 0) return 1;
            double floor = Clamp01(MoraleModel.PickD(c.JoinFloor, MoraleModel.Salt(Seed(w, p), ItFloor), 3) / 100.0);
            double mid = At(c.JoinCurve, 0, 15), slope = Math.Max(0.1, At(c.JoinCurve, 1, 4.5));
            return floor + (1 - floor) / (1 + DMath.Exp((g - mid) / slope));
        }

        /// <summary>Oyuncu alıcı kulübe gelmeye razı mı: oyuncu + alıcı + sezon zarı olasılığın altındaysa evet.</summary>
        public static bool Willing(World w, Player p, Club buyer)
            => p != null && buyer != null && MoraleModel.Unit(MoraleModel.Salt(Seed(w, p), ItDice, buyer.Id, w.Calendar.Season)) < JoinChance(w, p, buyer);

        /// <summary>İlgi düzeyi (ekrandaki tek satır): 0 Keen to join · 1 Open to a move · 2 Reluctant · 3 Not interested — olasılığın bandı (JoinInterestBands, %); zarı göstermez.</summary>
        public static int Interest(World w, Player p, Club buyer)
        {
            double pc = JoinChance(w, p, buyer) * 100; var b = GameConfig.Current.JoinInterestBands;
            return pc >= At(b, 0, 75) ? 0 : pc >= At(b, 1, 40) ? 1 : pc >= At(b, 2, 10) ? 2 : 3;
        }

        public static string InterestText(int band) => band <= 0 ? "Keen to join" : band == 1 ? "Open to a move" : band == 2 ? "Reluctant" : "Not interested";

        /// <summary>Maaş isteğinin çarpanı (≥ 1): daha az çekici kulübe gelen oyuncu, gözündeki fark puanı başına JoinWagePremium % fazla ister.</summary>
        public static double WagePremium(World w, Player p, Club buyer)
        {
            double g = Gap(w, p, buyer); if (g <= 0) return 1;
            return 1 + g * MoraleModel.PickD(GameConfig.Current.JoinWagePremium, MoraleModel.Salt(Seed(w, p), ItPremium), 1.5) / 100.0;
        }

        /// <summary>Oyuncunun piyasa maaşı (€ / yıl): bugünkü maaşı ile maaş modelinin değerinden büyüğü — yapay zekâ kulübünün verdiği maaş (GameSession.AiTransferExecute); seçim puanının ölçüsü.</summary>
        public static long MarketWage(World w, Player p) => Math.Max(p.Wage, WageModel.Estimate(p, w.Settings.Seed));

        /// <summary>SEÇİM PUANI: oyuncunun anlaştığı kulüpler arasındaki tercihi — en yüksek puanlı kulübü seçer. package: kulübün verdiği sözleşmenin yıllık maaş karşılığı (insan kulübünde
        /// ContractAi.PackageValue; yapay zekâ kulübünde MarketWage). Parçalar ayrıca döner (günlük): gap = oyuncunun gözündeki fark (artı = kulüp daha az çekici), wagePts = maaş puanı, noise = kura.</summary>
        public static double ChoiceScore(World w, Player p, Club club, double package, out double gap, out double wagePts, out double noise)
        {
            var c = GameConfig.Current;
            gap = Gap(w, p, club);
            double market = Math.Max(1, MarketWage(w, p));
            wagePts = (package / market - 1) * 10 * c.JoinChoiceWage;
            noise = (MoraleModel.Unit(MoraleModel.Salt(Seed(w, p), ItChoice, club.Id, w.Calendar.Season)) * 2 - 1) * Math.Max(0, c.JoinChoiceNoise);
            return -gap + wagePts + noise;
        }

        /// <summary>Günlük ve ölçüm için: iki kulübün çekiciliği, fark ve olasılık tek satırda.</summary>
        public static string Describe(World w, Player p, Club buyer)
        {
            var cur = p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null;
            return $"{(cur != null ? $"{cur.Name} {Of(w, cur):0.0}, düzeyi {Level(p):0}, yeri" : "serbest, yeri")} {Home(w, p):0.0} · {buyer.Name} {Of(w, buyer):0.0} · fark {Gap(w, p, buyer):+0.0;-0.0}{(EuroShortfall(w, p, buyer) > 0 ? $" (Avrupa eksiği {EuroShortfall(w, p, buyer):0})" : "")} · olasılık %{100 * JoinChance(w, p, buyer):0}";
        }
    }
}
