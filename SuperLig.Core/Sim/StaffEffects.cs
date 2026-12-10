using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// TEKNİK EKİBİN VE SCOUTLARIN ETKİLERİ (Tasarım "Teknik ekip ve scout kadrosu — etkiler"). Kulübün personeli (Club.StaffIds) nitelikleriyle (1–20) ölçülür; her etki bir KALİTE ÖLÇÜSÜ
    /// q ∈ [0, 1]'den çıkar. q ORTALAMA DEĞİLDİR — KAPSAMA ölçüsüdür (Coverage): bir koç ancak belli sayıda oyuncuya yetişir (kapasite = kadro / gereken: genel koç 25/4 → 7 oyuncu, kondisyon koçu 13,
    /// kaleci koçu bütün kaleciler, scout 1 bölge); koçlar o niteliğe göre iyiden kötüye sıralanır, her koç kadronun kapasite / kadro payı kadar katkı verir (niteliği / 20 × pay), en iyi koç
    /// tam payını alır, sonrakiler kalan payı… — kapsama = bu katkıların toplamı. Kapsama BÜTÜN OYUNCULARA EŞİT uygulanır (kulüp başına tek çarpan): kimse koçsuz kalmaz, eksik koçla herkesin
    /// gelişimi birlikte düşer. Kadro tamamen kapsandıktan sonra gelen koçlar yardımcı sayılır: kapasite payının yarısı kadar eklerler (gruplar küçülür). Üstüne baş koç payı:
    /// q = 0,25 × (en iyi koçun niteliği / 20) + 0,75 × kapsama — en iyi koç antrenmanın çıtasını koyar.
    /// Sonuçları: koç eklemek q'yu hiç düşürmez (zayıf koç, güçlü koçun payını almaz — kalan payı alır); niteliği 20 olan koçlarla 25 kişilik kadroda 4 koç tam etki (×1,30) → 3 koç ×1,26 → 2 koç ×1,20
    /// → 1 koç ×1,14 → hiç koç ×1,00; 4 koç × nitelik 10 → q 0,5 → ×1,15; kimse yoksa q 0.
    /// PERSONEL YALNIZ EKLER (karar: "koç koçtur, hiç olmamasından iyidir"): personel yoksa her çarpan ×1,00 — nötr, eksi etki yok; en zayıf koç da bir şey katar. Tavanlar GameConfig'te (Staff…Max / Min).
    /// HER KULÜPTE AYNI FORMÜL (karar): yapay zekâ kulüpleri kendi gerçek ekipleriyle (Sim.StaffPool.Attach) insan kulübündeki formüllerle çalışır — takım antrenmanı, taktik aşinalığı, gelişim,
    /// toparlanma, antrenman sakatlığı riski, tedavi. Personeli olmayan kulüpte her çarpan ×1,00. Yalnız scouting insan kulübüne özeldir (yapay zekâ kulübünde scout seviyesi 3, görev sınırı yok).
    /// q → ÇARPAN 1 + (StaffTrainingMax − 1) × q (×1,00 … ×1,30):
    /// • Takım antrenmanı (TeamTraining.DayTick): alan başına seans kazancı × çarpan — Attacking → genel koçların Attacking'i, Defending → Defending, Possession → Possession,
    ///   Technical → Technical, Physical → KONDİSYON koçlarının Fitness'ı (kondisyon koçu yoksa genel koçların Fitness'ı × 0,7).
    /// • Taktik aşinalığı (Tactic.DayTick seans kazancı): genel koçların Tactical'ı.
    /// • Bireysel antrenman ve gelişim (IndividualTraining; Development — <see cref="DevelopmentFactor"/>): kaleciler için KALECİ koçlarının Goalkeeping'i (kaleciler üstünde kapsama), ötekiler için genel koçların
    ///   (Technical + Possession)/2; 21 yaş ve altında ayrıca bütün koçların Working with Youngsters'ı (gençler üstünde kapsama) × 1 + (StaffYouthMax − 1) × q (×1,00 … ×1,15).
    /// • Kondisyon (GameSession.DailyCondition): günlük toparlanma × 1 + (StaffRecoveryMax − 1) × q (×1,00 … ×1,15), antrenman sakatlığı riski × 1 − (1 − StaffInjuryRiskMin) × q (×1,00 … ×0,80) — kondisyon koçlarının Fitness'ı.
    /// • SAKATLIK TEDAVİSİ (Injuries.DayTick): her fizyoterapist aynı anda PhysioPatients (4) sakatla ilgilenir; sakatlar kalan süreye göre (en uzun önce), fizyolar Physiotherapy'ye göre
    ///   sıralanır, en iyi fizyo en uzun sakatları alır. Sakat her gün tedavi hızı kadar iyileşir: fizyosu varsa 1 + (StaffTreatmentMax − 1) × (Physiotherapy / 20) (nitelik 4 → 1,03 gün/gün, 10 → 1,075, 20 → 1,15),
    ///   fizyo yetmiyorsa 1,0 — az fizyo çok sakata yetişemez, kazanç azalır. Sakatlığın süresi başta değişmez (Injury.TotalDays); ilerleme Injury.Progress'te birikir.
    /// • Scout seviyesi (Club.ScoutLevel, Knowledge; yalnız insan kulübü): scoutların (Judging Ability + Judging Potential)/2 → NeedScouts (6) bölge üstünde kapsama → 1 + 4 q (1–5); aynı anda sürdürülebilecek
    ///   scout görevi sayısı = scout sayısı.
    /// Personel sistemi yoksa (World.Staff boş: dosya yok) her şey nötrdür: çarpanlar ×1,00, tedavi 1 gün/gün, scout seviyesi 3, görev sınırı yok. Kuruluş draft'ı sürerken scout seviyesi 3'tür
    /// (personel draft'ın son adımında seçilir); draft kapanınca personelden yeniden hesaplanır (GameSession.FinishDraft → RefreshAll).
    /// </summary>
    public static class StaffEffects
    {
        /// <summary>Tam etki için gereken kişi sayısı (kapasite = kadro / gereken): genel koç 4, kondisyon koçu 2, kaleci koçu 1, fizyo 2 (ekranda gösterim), scout 6 (bölge).</summary>
        public const int NeedCoaches = 4, NeedFitness = 2, NeedGk = 1, NeedScouts = 6, NeedPhysios = 2;
        /// <summary>Baş koç payı (en iyi koçun niteliği) ve yardımcı payı (herkes kapsandıktan sonra gelen koçun kapasite payının çarpanı).</summary>
        public const double HeadShare = 0.25, AssistShare = 0.5;
        /// <summary>Fizyo başına aynı anda bakılan sakat sayısı (fizyosuz sakat 1 gün/gün; fizyolu 1 + (StaffTreatmentMax − 1) × nitelik/20 — TreatmentRate).</summary>
        public const int PhysioPatients = 4;

        /// <summary>Personel sistemi bu kulüpte işliyor mu: dünyada personel varsa her kulüpte (insan ve yapay zekâ aynı formül).</summary>
        public static bool Active(World world, Club club) => world != null && club != null && world.Staff.Count > 0;
        /// <summary>Scouting insan kulübüne özeldir (yapay zekâ kulübünde scout seviyesi 3, görev sınırı yok).</summary>
        private static bool ScoutingActive(World world, Club club) => Active(world, club) && club.IsHuman;

        /// <summary>KAPSAMA ölçüsü (bkz. sınıf özeti): values (0–20) iyiden kötüye sıralanır; her koç cap / players payı kadar katkı verir (kadro kapsanınca yardımcı: cap × AssistShare), katkılar
        /// toplanır (bütün oyunculara eşit uygulanır); + baş koç payı. Boşsa 0.</summary>
        public static double Coverage(IEnumerable<double> values, int players, int cap)
        {
            var xs = values.OrderByDescending(v => v).ToList(); if (xs.Count == 0 || players <= 0) return 0;
            cap = Math.Max(1, cap); int remaining = players; double cov = 0;
            foreach (var v in xs)
            {
                int take = Math.Min(cap, remaining);
                if (take > 0) { cov += v / 20.0 * take / players; remaining -= take; }
                else cov += v / 20.0 * cap / players * AssistShare;
            }
            cov = Math.Min(1, cov);
            return Math.Max(0, Math.Min(1, HeadShare * xs[0] / 20.0 + (1 - HeadShare) * cov));
        }

        /// <summary>Kapasite: kadro / gereken, yukarı yuvarlı (25 / 4 → 7).</summary>
        public static int Cap(int players, int need) => Math.Max(1, (int)Math.Ceiling(players / (double)Math.Max(1, need)));

        /// <summary>q → antrenman çarpanı: 1 + (StaffTrainingMax − 1) × q — koçsuz ×1,00, q 0,5 → ×1,15, q 1 → ×1,30 (personel yalnız ekler).</summary>
        public static double Factor(double q) => 1.0 + (GameConfig.Current.StaffTrainingMax - 1.0) * q;
        /// <summary>Fizyonun tedavi hızı (gün/gün): 1 + (StaffTreatmentMax − 1) × Physiotherapy / 20; fizyosuz 1,0.</summary>
        private static double TreatmentRate(int physiotherapy) => 1.0 + (GameConfig.Current.StaffTreatmentMax - 1.0) * physiotherapy / 20.0;

        private static IEnumerable<Staff> Of(World world, Club club, StaffRole role) => world.StaffOf(club).Where(s => s.Role == role);
        private static double Avg(Staff s, params StaffAttr[] attrs) => attrs.Average(a => (double)s[a]);
        private static int Squad(World world, Club club) => Math.Max(1, club.PlayerIds.Count);
        private static int Keepers(World world, Club club) => Math.Max(1, world.PlayersOf(club).Count(p => p.IsGoalkeeper));

        /// <summary>Genel koçların bir niteliği üstünde kadro kapsaması.</summary>
        private static double CoachQ(World world, Club club, Func<Staff, double> value)
        {
            int n = Squad(world, club);
            return Coverage(Of(world, club, StaffRole.Coach).Select(value), n, Cap(n, NeedCoaches));
        }

        /// <summary>Antrenman alanının kalite ölçüsünün girdileri: sayılan koçların nitelik değerleri (0–20), kadro, koç başına kapasite; günlük için kimlerin ve hangi niteliğin sayıldığı (who, attr).
        /// Attacking / Defending / Possession / Technical genel koçların o niteliği, Physical kondisyon koçlarının Fitness'ı (kondisyon koçu yoksa genel koçların Fitness'ı × 0,7).</summary>
        private static (List<double> values, int players, int cap, string who, string attr) AreaInputs(World world, Club club, TrainingArea area)
        {
            int n = Squad(world, club); var coaches = Of(world, club, StaffRole.Coach);
            switch (area)
            {
                case TrainingArea.Attacking: return (coaches.Select(s => (double)s[StaffAttr.Attacking]).ToList(), n, Cap(n, NeedCoaches), "koç", "Attacking");
                case TrainingArea.Defending: return (coaches.Select(s => (double)s[StaffAttr.Defending]).ToList(), n, Cap(n, NeedCoaches), "koç", "Defending");
                case TrainingArea.Possession: return (coaches.Select(s => (double)s[StaffAttr.Possession]).ToList(), n, Cap(n, NeedCoaches), "koç", "Possession");
                case TrainingArea.Technical: return (coaches.Select(s => (double)s[StaffAttr.Technical]).ToList(), n, Cap(n, NeedCoaches), "koç", "Technical");
                default:
                {
                    var fit = Of(world, club, StaffRole.FitnessCoach).ToList();
                    return fit.Count > 0 ? (fit.Select(s => (double)s[StaffAttr.Fitness]).ToList(), n, Cap(n, NeedFitness), "kondisyon koçu", "Fitness")
                                         : (coaches.Select(s => s[StaffAttr.Fitness] * 0.7).ToList(), n, Cap(n, NeedCoaches), "koç (kondisyon koçu yok)", "Fitness × 0.7");
                }
            }
        }

        /// <summary>Kulübün günlük kullanılan kalite ölçüleri (beş antrenman alanı, kondisyon) — her kulüp her gün sorar (GameSession.DailyCondition), o yüzden saklanır. Anahtar: personelin
        /// sayısı ve numaralarının toplamı + kadro büyüklüğü; biri değişince yeniden hesaplanır (personelin nitelikleri değişmez). Kayda yazılmaz; her makinede aynı durumdan aynı değer çıkar.</summary>
        private sealed class ClubCache
        {
            public int Count, Squad; public long IdSum; public double[] Area; public double Fitness;
            /// <summary>Bireysel antrenman / gelişim: saha oyuncularının ölçüsü (genel koçlar), kalecilerinki (kaleci sayısına göre) ve gençlerle çalışma (genç sayısına göre) — sayı değişince yenilenir.</summary>
            public double Individual, GkQ, YoungQ; public int GkKeepers = -1, YoungCount = -1;
        }
        private static ClubCache CacheOf(World world, Club club)
        {
            var ids = club.StaffIds; int n = Squad(world, club); long sum = 0;
            for (int i = 0; i < ids.Count; i++) sum += ids[i];
            var c = club.StaffCache as ClubCache;
            if (c != null && c.Count == ids.Count && c.IdSum == sum && c.Squad == n) return c;
            c = new ClubCache { Count = ids.Count, IdSum = sum, Squad = n, Area = new double[TeamTraining.Areas] };
            for (int i = 0; i < c.Area.Length; i++) { var (values, players, cap, _, _) = AreaInputs(world, club, (TrainingArea)i); c.Area[i] = Coverage(values, players, cap); }
            c.Fitness = Coverage(Of(world, club, StaffRole.FitnessCoach).Select(s => (double)s[StaffAttr.Fitness]), n, Cap(n, NeedFitness));
            c.Individual = CoachQ(world, club, s => Avg(s, StaffAttr.Technical, StaffAttr.Possession));
            club.StaffCache = c;
            return c;
        }

        /// <summary>Antrenman alanının kalite ölçüsü (bkz. sınıf özeti).</summary>
        public static double AreaQuality(World world, Club club, TrainingArea area)
        {
            if (!Active(world, club)) return 0;   // personel sistemi yok: nötr (×1,00)
            return CacheOf(world, club).Area[(int)area];
        }

        /// <summary>Takım günlüğü (GameLog.Team): alanın antrenör çarpanının nasıl hesaplandığı, tek satır — çarpan = 1 + (StaffTrainingMax − 1) × q; q = baş koç payı × en iyi nitelik / 20 + (1 − pay) × kadro kapsaması;
        /// sayılan koçların nitelikleri iyiden kötüye, kadro ve koç başına kapasite.</summary>
        public static string CoachDetail(World world, Club club, TrainingArea area)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (!Active(world, club)) return $"×{Factor(0).ToString("0.000", inv)} (personel sistemi yok)";
            var (values, players, cap, who, attr) = AreaInputs(world, club, area);
            var xs = values.OrderByDescending(v => v).ToList();
            double q = Coverage(values, players, cap), f = Factor(q);
            if (xs.Count == 0) return $"×{f.ToString("0.000", inv)} · {who} yok";
            double head = xs[0] / 20.0, cov = (q - HeadShare * head) / (1 - HeadShare);
            return $"×{f.ToString("0.000", inv)} = 1 + {(GameConfig.Current.StaffTrainingMax - 1).ToString("0.###", inv)} × q {q.ToString("0.000", inv)} · q = {HeadShare.ToString("0.##", inv)} × baş koç {head.ToString("0.00", inv)} + {(1 - HeadShare).ToString("0.##", inv)} × kapsama {cov.ToString("0.000", inv)}"
                 + $" · {xs.Count} {who}, {attr}: {string.Join(" ", xs.Select(v => v.ToString("0.#", inv)))} · kadro {players}, koç başına {cap} oyuncu (kadro kapsandıktan sonraki koç yardımcı: ×{AssistShare.ToString("0.##", inv)})";
        }

        /// <summary>Alan başına takım antrenmanı çarpanları (TeamTraining.DayTick); nötr 1,0.</summary>
        public static double[] CoachFactors(World world, Club club)
        {
            var f = new double[TeamTraining.Areas];
            for (int i = 0; i < f.Length; i++) f[i] = Factor(AreaQuality(world, club, (TrainingArea)i));
            return f;
        }

        /// <summary>Taktik aşinalığı seans kazancı çarpanı: genel koçların Tactical'ı.</summary>
        public static double TacticalFactor(World world, Club club) => Active(world, club) ? Factor(CoachQ(world, club, s => s[StaffAttr.Tactical])) : 1.0;

        /// <summary>Bireysel antrenman çarpanı: kaleci → kaleci koçları (Goalkeeping; kaleciler üstünde kapsama), öteki → genel koçlar ((Technical + Possession)/2); ≤ 21 yaş × gençlerle çalışma (×1,00–×1,15).</summary>
        public static double IndividualFactor(World world, Club club, Player p)
        {
            if (!Active(world, club) || p == null) return 1.0;
            var cc = CacheOf(world, club); double q;
            if (p.IsGoalkeeper)
            {
                int k = Keepers(world, club);
                if (cc.GkKeepers != k) { cc.GkQ = Coverage(Of(world, club, StaffRole.GkCoach).Select(s => (double)s[StaffAttr.Goalkeeping]), k, Cap(k, NeedGk)); cc.GkKeepers = k; }
                q = cc.GkQ;
            }
            else q = cc.Individual;
            double f = Factor(q);
            if (p.Age <= GameConfig.Current.U21MaxAge)
            {
                int young = Math.Max(1, world.PlayersOf(club).Count(x => x.Age <= GameConfig.Current.U21MaxAge));
                if (cc.YoungCount != young) { cc.YoungQ = Coverage(world.StaffOf(club).Where(s => s.IsCoach).Select(s => (double)s[StaffAttr.Youngsters]), young, Cap(young, NeedCoaches)); cc.YoungCount = young; }
                f *= 1.0 + (GameConfig.Current.StaffYouthMax - 1.0) * cc.YoungQ;   // gençlerle çalışma yalnız ekler (×1,00 … ×1,15)
            }
            return f;
        }

        /// <summary>GELİŞİMİN antrenör çarpanı (Development.GrowShare): bireysel antrenmanın çarpanıdır (<see cref="IndividualFactor"/>) — her kulüpte kendi ekibinden: kaleci → kaleci koçları,
        /// öteki → genel koçlar (×1,00 … StaffTrainingMax); ≤ 21 yaş × gençlerle çalışma (×1,00 … StaffYouthMax). Kulüpsüz oyuncuda, personeli olmayan kulüpte ve personel sistemi olmayan oyunda ×1,00.</summary>
        public static double DevelopmentFactor(World world, Club club, Player p)
        {
            if (world == null || club == null || p == null || world.Staff.Count == 0) return 1.0;
            return IndividualFactor(world, club, p);
        }

        /// <summary>Kondisyon koçlarının kalite ölçüsü (Fitness, kadro kapsaması); yoksa 0. Sistem kapalıysa 0 (çarpanlar ×1,00).</summary>
        public static double FitnessQuality(World world, Club club)
        {
            if (!Active(world, club)) return 0;
            return CacheOf(world, club).Fitness;
        }
        /// <summary>Günlük toparlanma çarpanı: 1 + (StaffRecoveryMax − 1) × q — kondisyon koçu yoksa ×1,00, en iyi kadro ×1,15.</summary>
        public static double RecoveryFactor(World world, Club club) => 1.0 + (GameConfig.Current.StaffRecoveryMax - 1.0) * FitnessQuality(world, club);
        /// <summary>Antrenman sakatlığı riski çarpanı: 1 − (1 − StaffInjuryRiskMin) × q — kondisyon koçu yoksa ×1,00, en iyi kadro ×0,80.</summary>
        public static double InjuryRiskFactor(World world, Club club) => 1.0 - (1.0 - GameConfig.Current.StaffInjuryRiskMin) * FitnessQuality(world, club);

        /// <summary>Sakatların günlük tedavi hızı (gün/gün): sakatlar kalan süreye göre (en uzun önce), fizyolar Physiotherapy'ye göre sıralanır; her fizyo PhysioPatients sakat alır →
        /// 1 + (StaffTreatmentMax − 1) × nitelik/20 (×1,00 … ×1,15); fizyosuz sakat 1,0. Sistem kapalı → herkes 1,0.</summary>
        public static Dictionary<int, double> TreatmentRates(World world, Club club, DateTime today)
        {
            var hurt = world.PlayersOf(club).Concat(world.YouthOf(club)).Where(p => p.Injury != null).ToList();
            var rates = new Dictionary<int, double>();
            if (hurt.Count == 0) return rates;
            if (!Active(world, club)) { foreach (var p in hurt) rates[p.Id] = 1.0; return rates; }
            var physios = Of(world, club, StaffRole.Physio).OrderByDescending(s => s[StaffAttr.Physiotherapy]).ThenBy(s => s.Id).ToList();
            var order = hurt.OrderByDescending(p => p.Injury.TotalDays - p.Injury.Progress).ThenBy(p => p.Id).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                int k = i / PhysioPatients;
                rates[order[i].Id] = k < physios.Count ? TreatmentRate(physios[k][StaffAttr.Physiotherapy]) : 1.0;
            }
            return rates;
        }

        /// <summary>Ekran için: en iyi fizyonun tedavi hızı (sakat yokken de) ve aynı anda bakılabilen sakat sayısı. Sistem kapalı → 1,0 / sınırsız.</summary>
        public static (double rate, int patients) Treatment(World world, Club club)
        {
            if (!Active(world, club)) return (1.0, int.MaxValue);
            var physios = Of(world, club, StaffRole.Physio).ToList();
            if (physios.Count == 0) return (1.0, 0);
            return (TreatmentRate(physios.Max(s => s[StaffAttr.Physiotherapy])), physios.Count * PhysioPatients);
        }

        /// <summary>ÖN SCOUTLAMA (draft kapanışında bir kez): scoutlar kaliteye göre iyiden kötüye sıralanır; her scout kulübün scout listesinden (draft'ta sunulan liste) henüz tam bilinmeyen en DEĞERLİ
        /// PreScoutPerScout oyuncuyu alır (en iyi scout en değerlileri) ve derecesini yükseltir: yıldızı ≥ PreScoutGoodStars olan scout GOOD'a (2), altı FAIR'e (1) çıkarır (Club.ScoutReports; düzey =
        /// max(liste, rapor), tam bilgi yalnız imza / tam görevle). Zayıf scout zaten fair olan oyuncuya bir şey katmaz, o yüzden yalnız poor oyuncu alır. Sayı → kaç oyuncu, kalite → ne kadar net.
        /// Dönüş: (bakılan, good'a çıkan, fair'e çıkan). Sistem kapalı → (0, 0, 0).</summary>
        public static (int looked, int good, int fair) PreScout(World world, Club club)
        {
            if (!ScoutingActive(world, club)) return (0, 0, 0);
            var c = GameConfig.Current; int per = Math.Max(0, c.PreScoutPerScout); if (per == 0) return (0, 0, 0);
            var scouts = Of(world, club, StaffRole.Scout).OrderByDescending(s => s.Quality).ThenBy(s => s.Id).ToList();
            var pool = club.ScoutedPlayerIds.Select(world.GetPlayer).Where(p => p != null && p.ClubId != club.Id && Knowledge.LevelIndex(world, club, p) < 2).OrderByDescending(p => p.Value).ThenBy(p => p.Id).ToList();
            int good = 0, fair = 0, looked = 0;
            foreach (var s in scouts)
            {
                int target = s.Stars >= c.PreScoutGoodStars ? 2 : 1;
                var mine = pool.Where(p => Knowledge.LevelIndex(world, club, p) < target).Take(per).ToList();
                foreach (var p in mine)
                {
                    club.ScoutReports[p.Id] = Math.Max(club.ScoutReports.TryGetValue(p.Id, out int old) ? old : 0, target);
                    RecordView(club, p.Id, s);   // oyuncunun değerleri bu scoutun inandığı sayılara göre görünür
                    ScoutAge.Stamp(world, club, p.Id);   // raporun tarihi (eskime — Sim.ScoutAge)
                    pool.Remove(p); looked++; if (target == 2) good++; else fair++;
                }
            }
            return (looked, good, fair);
        }

        /// <summary>Scout seviyesi 1–5: scoutların (Judging Ability + Judging Potential)/2 → NeedScouts bölge üstünde kapsama → 1 + 4 q. Sistem kapalı / yapay zekâ / kuruluş draft'ı sürerken
        /// (personel draft'ın son adımında seçilir; bilgi herkese eşit) → 3.</summary>
        public static double ScoutLevel(World world, Club club)
            => ScoutingActive(world, club) && !(world.Draft != null && world.Draft.Active)
                ? 1 + 4 * Coverage(Of(world, club, StaffRole.Scout).Select(s => Avg(s, StaffAttr.JudgingAbility, StaffAttr.JudgingPotential)), NeedScouts, 1) : 3;

        /// <summary>SCOUT GÖRÜŞÜNÜ YAZAR (karar): oyuncuya SON rapor veren scout — kulübün o oyuncuda gördüğü değerler onun inandığı sayılardır (Knowledge.Viewed; Club.ScoutViews). Scoutun Judging
        /// nitelikleri raporu verdiği andaki değerleriyle saklanır. Görev raporu, iki haftalık rapor ve ön scoutlama çağırır; scout yoksa (null) kayıt değişmez.</summary>
        public static void RecordView(Club club, int playerId, Staff scout)
        {
            if (club == null || scout == null) return;
            club.ScoutViews[playerId] = new ScoutView { ScoutId = scout.Id, Ability = scout[StaffAttr.JudgingAbility], Potential = scout[StaffAttr.JudgingPotential] };
        }

        /// <summary>Kulübün scoutları, görev sırasıyla: kalite (iyi önce), sonra id — otomatik atama boştakilerin ilkini alır.</summary>
        public static List<Staff> Scouts(World world, Club club)
            => world == null || club == null ? new List<Staff>() : Of(world, club, StaffRole.Scout).OrderByDescending(s => s.Quality).ThenBy(s => s.Id).ToList();

        /// <summary>Boştaki scoutlar (süren bir görevi olmayanlar), görev sırasıyla.</summary>
        public static List<Staff> FreeScouts(World world, Club club)
        {
            var busy = new HashSet<int>(); if (club != null) foreach (var a in club.ScoutAssignments) if (a.ScoutId != 0) busy.Add(a.ScoutId);
            return Scouts(world, club).Where(s => !busy.Contains(s.Id)).ToList();
        }

        /// <summary>Aynı anda sürdürülebilecek scout görevi sayısı = scout sayısı (sistem kapalıysa sınırsız).</summary>
        public static int ScoutCapacity(World world, Club club) => ScoutingActive(world, club) ? Of(world, club, StaffRole.Scout).Count() : int.MaxValue;

        /// <summary>Saklanan türevleri yeniler (Club.ScoutLevel) — personel değişince ve yüklemede.</summary>
        public static void Refresh(World world, Club club) { if (club != null) club.ScoutLevel = ScoutLevel(world, club); }
        public static void RefreshAll(World world) { foreach (var c in world.Clubs) Refresh(world, c); }

        /// <summary>Ekran için yıldız (0–5): q × 5, yarım adım.</summary>
        public static double Stars(double q) => Math.Round(Math.Max(0, Math.Min(1, q)) * 10) / 2.0;
        public static int Count(World world, Club club, StaffRole role) => world == null || club == null ? 0 : Of(world, club, role).Count();
        public static long YearlyWages(World world, Club club) => world == null || club == null ? 0 : world.StaffOf(club).Sum(s => s.Wage);
        /// <summary>Personel bütçesinden kalan (yıllık): Club.StaffBudget − kulübün personelinin yıllık maaşları.</summary>
        public static long BudgetLeft(World world, Club club) => (club?.StaffBudget ?? 0) - YearlyWages(world, club);
    }
}
