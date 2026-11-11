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
    /// Sonuçları: koç eklemek q'yu hiç düşürmez (zayıf koç, güçlü koçun payını almaz — kalan payı alır); 5★ koçlarla 25 kişilik kadroda 4 koç tam etki (×1,30) → 3 koç ×1,23 (%95) → 2 koç ×1,10 (%85)
    /// → 1 koç ×0,98 (%75) → hiç koç ×0,70 (%54); 4 × 2½★ (nitelik 10) tam kadro → q 0,5 = NÖTR (eski oyunla aynı); kimse yoksa q 0.
    /// q → ÇARPAN 0,7 + 0,6 q (0,7 … 1,3):
    /// • Takım antrenmanı (TeamTraining.DayTick): alan başına seans kazancı × çarpan — Attacking → genel koçların Attacking'i, Defending → Defending, Possession → (Tactical + Technical)/2,
    ///   Technical → Technical, Physical → KONDİSYON koçlarının Fitness'ı (kondisyon koçu yoksa genel koçların Fitness'ı × 0,7).
    /// • Taktik aşinalığı (Tactic.DayTick seans kazancı): genel koçların Tactical'ı.
    /// • Bireysel antrenman (IndividualTraining; yeni mevki ve odak niteliği): kaleciler için KALECİ koçlarının Goalkeeping'i (kaleciler üstünde kapsama), ötekiler için genel koçların
    ///   (Technical + Mental)/2; 21 yaş ve altında ayrıca bütün koçların Working with Youngsters'ı (gençler üstünde kapsama) × (0,85 … 1,15).
    /// • Kondisyon (GameSession.DailyCondition): günlük toparlanma × (0,85 … 1,15), antrenman sakatlığı riski × (1,2 … 0,8) — kondisyon koçlarının Fitness'ı.
    /// • SAKATLIK TEDAVİSİ (Injuries.DayTick): her fizyoterapist aynı anda PhysioPatients (4) sakatla ilgilenir; sakatlar kalan süreye göre (en uzun önce), fizyolar Physiotherapy'ye göre
    ///   sıralanır, en iyi fizyo en uzun sakatları alır. Sakat her gün tedavi hızı kadar iyileşir: fizyosu varsa 0,85 + 0,3 × (Physiotherapy / 20) (2½★ → 1,0 gün/gün, 5★ → 1,15, 1★ → 0,91),
    ///   fizyo yetmiyorsa 0,85 — az fizyo çok sakata yetişemez, iyileşme uzar. Sakatlığın süresi başta değişmez (Injury.TotalDays); ilerleme Injury.Progress'te birikir.
    /// • Scout seviyesi (Club.ScoutLevel, Knowledge): scoutların (Judging Ability + Judging Potential)/2 → NeedScouts (6) bölge üstünde kapsama → 1 + 4 q (1–5); aynı anda sürdürülebilecek
    ///   scout görevi sayısı = scout sayısı.
    /// Personel sistemi yoksa (World.Staff boş: eski kayıt, dosya yok) ve yapay zekâ kulüplerinde her şey nötr: çarpanlar 1, tedavi 1 gün/gün, scout seviyesi 3, görev sınırı yok. Kuruluş draft'ı
    /// sürerken scout seviyesi 3'tür (personel draft'ın son adımında seçilir); draft kapanınca personelden yeniden hesaplanır (GameSession.FinishDraft → RefreshAll).
    /// </summary>
    public static class StaffEffects
    {
        public const double NeutralQ = 0.5;
        /// <summary>Tam etki için gereken kişi sayısı (kapasite = kadro / gereken): genel koç 4, kondisyon koçu 2, kaleci koçu 1, fizyo 2 (ekranda gösterim), scout 6 (bölge).</summary>
        public const int NeedCoaches = 4, NeedFitness = 2, NeedGk = 1, NeedScouts = 6, NeedPhysios = 2;
        /// <summary>Baş koç payı (en iyi koçun niteliği) ve yardımcı payı (herkes kapsandıktan sonra gelen koçun kapasite payının çarpanı).</summary>
        public const double HeadShare = 0.25, AssistShare = 0.5;
        /// <summary>Fizyo başına aynı anda bakılan sakat sayısı; fizyosuz sakatın günlük iyileşmesi; fizyolu sakatın iyileşmesi 0,85 + 0,3 × nitelik/20.</summary>
        public const int PhysioPatients = 4;
        public const double TreatmentUncovered = 0.85, TreatmentBase = 0.85, TreatmentSpan = 0.30;

        public static bool Active(World world, Club club) => world != null && club != null && club.IsHuman && world.Staff.Count > 0;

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

        /// <summary>q → antrenman çarpanı: 0,7 + 0,6 q (q 0,5 → 1,0).</summary>
        public static double Factor(double q) => 0.7 + 0.6 * q;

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

        /// <summary>Antrenman alanının kalite ölçüsü (bkz. sınıf özeti).</summary>
        public static double AreaQuality(World world, Club club, TrainingArea area)
        {
            if (!Active(world, club)) return NeutralQ;
            switch (area)
            {
                case TrainingArea.Attacking: return CoachQ(world, club, s => s[StaffAttr.Attacking]);
                case TrainingArea.Defending: return CoachQ(world, club, s => s[StaffAttr.Defending]);
                case TrainingArea.Possession: return CoachQ(world, club, s => Avg(s, StaffAttr.Tactical, StaffAttr.Technical));
                case TrainingArea.Technical: return CoachQ(world, club, s => s[StaffAttr.Technical]);
                default:
                {
                    var fit = Of(world, club, StaffRole.FitnessCoach).ToList(); int n = Squad(world, club);
                    return fit.Count > 0 ? Coverage(fit.Select(s => (double)s[StaffAttr.Fitness]), n, Cap(n, NeedFitness)) : CoachQ(world, club, s => s[StaffAttr.Fitness] * 0.7);
                }
            }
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

        /// <summary>Bireysel antrenman çarpanı: kaleci → kaleci koçları (Goalkeeping; kaleciler üstünde kapsama), öteki → genel koçlar ((Technical + Mental)/2); ≤ 21 yaş × gençlerle çalışma (0,85–1,15).</summary>
        public static double IndividualFactor(World world, Club club, Player p)
        {
            if (!Active(world, club) || p == null) return 1.0;
            double q = p.IsGoalkeeper
                ? Coverage(Of(world, club, StaffRole.GkCoach).Select(s => (double)s[StaffAttr.Goalkeeping]), Keepers(world, club), Cap(Keepers(world, club), NeedGk))
                : CoachQ(world, club, s => Avg(s, StaffAttr.Technical, StaffAttr.Mental));
            double f = Factor(q);
            if (p.Age <= GameConfig.Current.U21MaxAge)
            {
                int young = Math.Max(1, world.PlayersOf(club).Count(x => x.Age <= GameConfig.Current.U21MaxAge));
                double qy = Coverage(world.StaffOf(club).Where(s => s.IsCoach).Select(s => (double)s[StaffAttr.Youngsters]), young, Cap(young, NeedCoaches));
                f *= 0.85 + 0.3 * qy;
            }
            return f;
        }

        /// <summary>Kondisyon koçlarının kalite ölçüsü (Fitness, kadro kapsaması); yoksa 0 (sistem açıkken), sistem kapalıysa nötr.</summary>
        public static double FitnessQuality(World world, Club club)
        {
            if (!Active(world, club)) return NeutralQ;
            int n = Squad(world, club);
            return Coverage(Of(world, club, StaffRole.FitnessCoach).Select(s => (double)s[StaffAttr.Fitness]), n, Cap(n, NeedFitness));
        }
        /// <summary>Günlük toparlanma çarpanı 0,85–1,15.</summary>
        public static double RecoveryFactor(World world, Club club) => 0.85 + 0.3 * FitnessQuality(world, club);
        /// <summary>Antrenman sakatlığı riski çarpanı 1,2–0,8.</summary>
        public static double InjuryRiskFactor(World world, Club club) => 1.2 - 0.4 * FitnessQuality(world, club);

        /// <summary>Sakatların günlük tedavi hızı (gün/gün): sakatlar kalan süreye göre (en uzun önce), fizyolar Physiotherapy'ye göre sıralanır; her fizyo PhysioPatients sakat alır →
        /// 0,85 + 0,3 × nitelik/20; fizyosuz sakat 0,85. Sistem kapalı / yapay zekâ → herkes 1,0.</summary>
        public static Dictionary<int, double> TreatmentRates(World world, Club club, DateTime today)
        {
            var hurt = world.PlayersOf(club).Concat(world.YouthOf(club)).Where(p => p.Injury != null).ToList();
            var rates = new Dictionary<int, double>();
            if (!Active(world, club)) { foreach (var p in hurt) rates[p.Id] = 1.0; return rates; }
            var physios = Of(world, club, StaffRole.Physio).OrderByDescending(s => s[StaffAttr.Physiotherapy]).ThenBy(s => s.Id).ToList();
            var order = hurt.OrderByDescending(p => p.Injury.TotalDays - p.Injury.Progress).ThenBy(p => p.Id).ToList();
            for (int i = 0; i < order.Count; i++)
            {
                int k = i / PhysioPatients;
                rates[order[i].Id] = k < physios.Count ? TreatmentBase + TreatmentSpan * physios[k][StaffAttr.Physiotherapy] / 20.0 : TreatmentUncovered;
            }
            return rates;
        }

        /// <summary>Ekran için: en iyi fizyonun tedavi hızı (sakat yokken de) ve aynı anda bakılabilen sakat sayısı. Sistem kapalı → 1,0 / sınırsız.</summary>
        public static (double rate, int patients) Treatment(World world, Club club)
        {
            if (!Active(world, club)) return (1.0, int.MaxValue);
            var physios = Of(world, club, StaffRole.Physio).ToList();
            if (physios.Count == 0) return (TreatmentUncovered, 0);
            return (TreatmentBase + TreatmentSpan * physios.Max(s => s[StaffAttr.Physiotherapy]) / 20.0, physios.Count * PhysioPatients);
        }

        /// <summary>ÖN SCOUTLAMA (draft kapanışında bir kez): scoutlar kaliteye göre iyiden kötüye sıralanır; her scout kulübün scout listesinden (draft'ın 250'si) henüz tam bilinmeyen en DEĞERLİ
        /// PreScoutPerScout oyuncuyu alır (en iyi scout en değerlileri) ve derecesini yükseltir: yıldızı ≥ PreScoutGoodStars olan scout GOOD'a (2), altı FAIR'e (1) çıkarır (Club.ScoutReports; düzey =
        /// max(liste, rapor), tam bilgi yalnız imza / tam görevle). Zayıf scout zaten fair olan oyuncuya bir şey katmaz, o yüzden yalnız vague oyuncu alır. Sayı → kaç oyuncu, kalite → ne kadar net.
        /// Dönüş: (bakılan, good'a çıkan, fair'e çıkan). Sistem kapalı → (0, 0, 0).</summary>
        public static (int looked, int good, int fair) PreScout(World world, Club club)
        {
            if (!Active(world, club)) return (0, 0, 0);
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
                    pool.Remove(p); looked++; if (target == 2) good++; else fair++;
                }
            }
            return (looked, good, fair);
        }

        /// <summary>Scout seviyesi 1–5: scoutların (Judging Ability + Judging Potential)/2 → NeedScouts bölge üstünde kapsama → 1 + 4 q. Sistem kapalı / yapay zekâ / kuruluş draft'ı sürerken
        /// (personel draft'ın son adımında seçilir; bilgi herkese eşit) → 3.</summary>
        public static double ScoutLevel(World world, Club club)
            => Active(world, club) && !(world.Draft != null && world.Draft.Active)
                ? 1 + 4 * Coverage(Of(world, club, StaffRole.Scout).Select(s => Avg(s, StaffAttr.JudgingAbility, StaffAttr.JudgingPotential)), NeedScouts, 1) : 3;

        /// <summary>Aynı anda sürdürülebilecek scout görevi sayısı = scout sayısı (sistem kapalıysa sınırsız).</summary>
        public static int ScoutCapacity(World world, Club club) => Active(world, club) ? Of(world, club, StaffRole.Scout).Count() : int.MaxValue;

        /// <summary>Saklanan türevleri yeniler (Club.ScoutLevel) — personel değişince ve yüklemede.</summary>
        public static void Refresh(World world, Club club) { if (club != null) club.ScoutLevel = ScoutLevel(world, club); }
        public static void RefreshAll(World world) { foreach (var c in world.Clubs) Refresh(world, c); }

        /// <summary>Ekran için yıldız (0–5): q × 5, yarım adım.</summary>
        public static double Stars(double q) => Math.Round(Math.Max(0, Math.Min(1, q)) * 10) / 2.0;
        public static int Count(World world, Club club, StaffRole role) => world == null || club == null ? 0 : Of(world, club, role).Count();
        public static long YearlyWages(World world, Club club) => world == null || club == null ? 0 : world.StaffOf(club).Sum(s => s.Wage);
        /// <summary>Personel bütçesinden kalan (yıllık): Budget.Staff − kulübün personelinin yıllık maaşları (draft kapanışında transfer bütçesine katılan tutar).</summary>
        public static long BudgetLeft(World world, Club club) => (club?.Budget?.Staff ?? 0) - YearlyWages(world, club);
    }
}
