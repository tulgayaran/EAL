using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// TEKNİK EKİBİN VE SCOUTLARIN ETKİLERİ (Tasarım "Teknik ekip ve scout kadrosu — etkiler"). Kulübün personeli (Club.StaffIds) nitelikleriyle (1–20) ölçülür; her etki bir KALİTE ÖLÇÜSÜ
    /// q ∈ [0, 1]'den çıkar. ANTRENMANIN q'SU KOÇ İŞLERİNDEN GELİR (karar; Sim.CoachJobs — FM'in Coach Assignments tablosu): sekiz iş vardır, her işin kalitesi O İŞE ATANAN koçların o işin
    /// niteliğindeki gücüdür. q ORTALAMA DEĞİLDİR — KAPSAMA ölçüsüdür: tam zamanlı koç kadronun 1 / gereken kadarına yetişir (genel işte ve Physical'da 2 koç kadroyu kapsar, Goalkeeping'de 1 —
    /// GameConfig.CoachJobNeed); koçlar niteliğe göre iyiden kötüye sıralanır, her biri yetiştiği pay kadar katkı verir (niteliği / 20 × pay); kadro kapsandıktan sonra gelen koç yardımcıdır
    /// (payının AssistShare'i). Üstüne baş koç payı: q = HeadShare × en iyi katkı + (1 − HeadShare) × kapsama. k işe bakan koçun EMEĞİ BÖLÜNÜR: her işine 1 / k sayılır. Kapsama BÜTÜN
    /// OYUNCULARA EŞİT uygulanır (kulüp başına tek çarpan). Örnek (25 kişilik kadro, genel iş): niteliği 20 olan iki tam zamanlı koç q 1 (×1,30); bir koç q 0,64 (×1,19); niteliği 12 olan iki
    /// koç q 0,60 (×1,18); boş iş q 0 (×1,00).
    /// PERSONEL YALNIZ EKLER (karar: "koç koçtur, hiç olmamasından iyidir"): boş işte ve personeli olmayan kulüpte çarpan ×1,00 — nötr, eksi etki yok. Tavanlar GameConfig'te (Staff…Max / Min).
    /// HER KULÜPTE AYNI FORMÜL (karar): yapay zekâ kulüpleri kendi gerçek ekipleriyle (Sim.StaffPool.Attach) aynı formüllerle çalışır; onların ataması her zaman otomatiktir (CoachJobs.Auto),
    /// insan kulübünde tablodadır (Club.CoachJobs). Personeli olmayan kulüpte her çarpan ×1,00. Yalnız scouting insan kulübüne özeldir (yapay zekâ kulübünde scout seviyesi 3, görev sınırı yok).
    /// q → ÇARPAN 1 + (StaffTrainingMax − 1) × q (×1,00 … ×1,30):
    /// • Takım antrenmanı (TeamTraining.DayTick): alan başına seans kazancı × çarpan — Attacking, Defending, Possession, Technical → aynı adlı iş (genel koçlar), Physical → Physical işi
    ///   (kondisyon koçlarının Fitness'ı).
    /// • Taktik aşinalığı (Tactic.DayTick seans kazancı): Tactical işi.
    /// • Bireysel antrenman ve gelişim (IndividualTraining; Development — <see cref="DevelopmentFactor"/>): kaleciler için Goalkeeping işi (kaleci koçları; kaleciler üstünde kapsama), ötekiler için
    ///   Technical ve Possession işlerinin ortalaması; 21 yaş ve altında ayrıca Youth işi (Working with Youngsters; gençler üstünde kapsama) × 1 + (StaffYouthMax − 1) × q (×1,00 … ×1,15).
    /// • Kondisyon (GameSession.DailyCondition): günlük toparlanma × 1 + (StaffRecoveryMax − 1) × q (×1,00 … ×1,15), antrenman sakatlığı riski × 1 − (1 − StaffInjuryRiskMin) × q (×1,00 … ×0,80) — Physical işi.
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
        /// <summary>Tam etki için gereken kişi sayısı: genel koç = altı genel iş × iş başına gereken tam zamanlı koç (CoachJobs.Need: 6 × 2 = 12), kondisyon koçu ve kaleci koçu işinin
        /// gerektirdiği (2, 1 — GameConfig.CoachJobNeed); fizyo 2 (ekranda gösterim), scout 6 (bölge).</summary>
        public static int NeedCoaches => CoachJobs.General.Length * CoachJobs.Need(CoachJob.Attacking);
        public static int NeedFitness => CoachJobs.Need(CoachJob.Physical);
        public static int NeedGk => CoachJobs.Need(CoachJob.Goalkeeping);
        public const int NeedScouts = 6, NeedPhysios = 2;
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

        /// <summary>Antrenman alanının koç işi: Attacking / Defending / Possession / Technical aynı adlı iş, Physical → Physical işi (kondisyon koçları).</summary>
        public static CoachJob JobOf(TrainingArea area) => area switch
        {
            TrainingArea.Attacking => CoachJob.Attacking, TrainingArea.Defending => CoachJob.Defending, TrainingArea.Possession => CoachJob.Possession, TrainingArea.Technical => CoachJob.Technical,
            _ => CoachJob.Physical,
        };

        /// <summary>Kulübün günlük kullanılan kalite ölçüleri — KOÇ İŞLERİNDEN (CoachJobs; karar): her işin kalitesi o işe atanan koçlardan çıkar. Her kulüp her gün sorar (GameSession.DailyCondition),
        /// o yüzden saklanır. Geçerlilik BİREBİR karşılaştırmayla (karar): saklanan değer, kurulduğu andaki personel listesinin (sırasıyla) ve insan kulübünde atama tablosunun (koç → maske)
        /// KOPYASI bugünkünün aynısıysa ve kadro büyüklüğü değişmediyse kullanılır — özet (toplam) karşılaştırılmaz: bir işi bir koçtan ötekine taşımak toplamı değiştirmez. Tabloyu ya da personeli
        /// değiştiren her yol ayrıca <see cref="Invalidate"/> çağırır. Personelin nitelikleri değişmez. Kayda yazılmaz; her makinede aynı durumdan aynı değer çıkar — sürekli çalışan kopya ile
        /// kayıttan / anlık görüntüden yüklenen kopya aynı çarpanı hesaplar.</summary>
        private sealed class ClubCache
        {
            public int Squad; public int[] Staff; public KeyValuePair<int, int>[] Table; public double[] Job; public Dictionary<int, int> Map;
            /// <summary>Goalkeeping (kaleci sayısına göre) ve Youth (21 yaş ve altı sayısına göre) işleri — sayı değişince yenilenir.</summary>
            public int GkKeepers = -1, YoungCount = -1;
        }
        /// <summary>İnsan kulübünün atama tablosu kurulu mu (ilk dağıtım yapılmış); değilse ve yapay zekâ kulübünde etkiler otomatik dağıtımdan çıkar (saklanan tablo kopyası yok: null).</summary>
        private static bool HasTable(Club club) => club.IsHuman && club.CoachJobsSet;
        private static bool SameStaff(int[] kept, List<int> now)
        {
            if (kept == null || kept.Length != now.Count) return false;
            for (int i = 0; i < kept.Length; i++) if (kept[i] != now[i]) return false;
            return true;
        }
        private static bool SameTable(KeyValuePair<int, int>[] kept, Club club)
        {
            if (!HasTable(club)) return kept == null;
            if (kept == null || kept.Length != club.CoachJobs.Count) return false;
            foreach (var kv in kept) if (!club.CoachJobs.TryGetValue(kv.Key, out int m) || m != kv.Value) return false;
            return true;
        }
        /// <summary>Saklanan ölçüleri siler (sıradaki soruda yeniden hesaplanır): koç tablosunu ya da personeli değiştiren her yol çağırır (GameSession.CoachJobMove, <see cref="Refresh"/>).</summary>
        public static void Invalidate(Club club) { if (club != null) club.StaffCache = null; }
        /// <summary>Bütün kulüplerin saklanan ölçülerini siler — SAKLANAN HESAP KOMUTTAN VE GÜNDEN ÖTEYE YAŞAMAZ (karar): her komutun başında ve her gün ilerlerken çağrılır (GameSession.Execute,
        /// AdvanceDay). Saklama yalnız aynı komutun / aynı günün içindeki tekrar soruları hızlandırır (aylık gelişim adımı her oyuncuda sorar); durum değişince eski değer zaten yoktur.</summary>
        public static void InvalidateAll(World world) { if (world == null) return; foreach (var c in world.Clubs) c.StaffCache = null; }
        private static ClubCache CacheOf(World world, Club club)
        {
            var ids = club.StaffIds; int n = Squad(world, club);
            var c = club.StaffCache as ClubCache;
            if (c != null && c.Squad == n && SameStaff(c.Staff, ids) && SameTable(c.Table, club)) return c;
            c = new ClubCache { Squad = n, Staff = ids.ToArray(), Table = HasTable(club) ? club.CoachJobs.ToArray() : null, Job = new double[CoachJobs.Count], Map = CoachJobs.Map(world, club) };
            foreach (var j in CoachJobs.All)
                if (j != CoachJob.Youth && j != CoachJob.Goalkeeping) c.Job[(int)j] = CoachJobs.Quality(world, club, j, c.Map, n, out _, out _, out _);
            club.StaffCache = c;
            return c;
        }

        /// <summary>Koç işinin kalite ölçüsü q ∈ [0, 1] (CoachJobs.Quality; kulübün geçerli atamalarıyla). Personel sistemi yoksa 0 (nötr).</summary>
        public static double JobQuality(World world, Club club, CoachJob job)
        {
            if (!Active(world, club)) return 0;
            var cc = CacheOf(world, club);
            if (job == CoachJob.Goalkeeping)
            {
                int k = Keepers(world, club);
                if (cc.GkKeepers != k) { cc.Job[(int)job] = CoachJobs.Quality(world, club, job, cc.Map, k, out _, out _, out _); cc.GkKeepers = k; }
            }
            else if (job == CoachJob.Youth)
            {
                int young = CoachJobs.Players(world, club, job);
                if (cc.YoungCount != young) { cc.Job[(int)job] = CoachJobs.Quality(world, club, job, cc.Map, young, out _, out _, out _); cc.YoungCount = young; }
            }
            return cc.Job[(int)job];
        }

        /// <summary>Antrenman alanının kalite ölçüsü: alanın koç işinin kalitesi (bkz. sınıf özeti).</summary>
        public static double AreaQuality(World world, Club club, TrainingArea area) => JobQuality(world, club, JobOf(area));

        /// <summary>Takım günlüğü (GameLog.Team): alanın antrenör çarpanının nasıl hesaplandığı, tek satır — çarpan = 1 + (StaffTrainingMax − 1) × q; q = baş koç payı × en iyi katkı + (1 − pay) × kadro kapsaması;
        /// işe atanan koçlar niteliği ve emeğiyle, kadro ve tam zamanlı koçun yetiştiği oyuncu.</summary>
        public static string CoachDetail(World world, Club club, TrainingArea area)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (!Active(world, club)) return $"×{Factor(0).ToString("0.000", inv)} (personel sistemi yok)";
            var job = JobOf(area); var map = CacheOf(world, club).Map; int players = CoachJobs.Players(world, club, job);
            double q = CoachJobs.Quality(world, club, job, map, players, out double head, out double cov, out double load), f = Factor(q);
            var xs = CoachJobs.Assigned(world, club, job, map);
            if (xs.Count == 0) return $"×{f.ToString("0.000", inv)} · {CoachJobs.Label(job)} işinde koç yok";
            return $"×{f.ToString("0.000", inv)} = 1 + {(GameConfig.Current.StaffTrainingMax - 1).ToString("0.###", inv)} × q {q.ToString("0.000", inv)} · q = {HeadShare.ToString("0.##", inv)} × baş koç {head.ToString("0.00", inv)} + {(1 - HeadShare).ToString("0.##", inv)} × kapsama {cov.ToString("0.000", inv)}"
                 + $" · {CoachJobs.Label(job)} işi, {xs.Count} koç ({Staff.AttrLabel(CoachJobs.AttrOf(job))} × emek): {string.Join(" ", xs.Select(x => x.v.ToString(inv) + (x.share < 1 ? "×" + x.share.ToString("0.##", inv) : "")))}"
                 + $" · kadro {players}, tam zamanlı koç başına {Math.Ceiling(players / (double)CoachJobs.Need(job)).ToString("0", inv)} oyuncu, yük {load.ToString("0.00", inv)} (kadro kapsandıktan sonraki koç yardımcı: ×{AssistShare.ToString("0.##", inv)})";
        }

        /// <summary>Alan başına takım antrenmanı çarpanları (TeamTraining.DayTick); nötr 1,0.</summary>
        public static double[] CoachFactors(World world, Club club)
        {
            var f = new double[TeamTraining.Areas];
            for (int i = 0; i < f.Length; i++) f[i] = Factor(AreaQuality(world, club, (TrainingArea)i));
            return f;
        }

        /// <summary>Taktik aşinalığı seans kazancı çarpanı: Tactical işinin kalitesi.</summary>
        public static double TacticalFactor(World world, Club club) => Active(world, club) ? Factor(JobQuality(world, club, CoachJob.Tactical)) : 1.0;

        /// <summary>Bireysel antrenman çarpanı: kaleci → Goalkeeping işi (kaleci koçları; kaleciler üstünde kapsama), öteki → Technical ve Possession işlerinin ortalaması; ≤ 21 yaş × Youth işi (×1,00–×1,15).</summary>
        public static double IndividualFactor(World world, Club club, Player p)
        {
            if (!Active(world, club) || p == null) return 1.0;
            double q = p.IsGoalkeeper ? JobQuality(world, club, CoachJob.Goalkeeping) : (JobQuality(world, club, CoachJob.Technical) + JobQuality(world, club, CoachJob.Possession)) / 2;
            double f = Factor(q);
            if (p.Age <= GameConfig.Current.U21MaxAge)
                f *= 1.0 + (GameConfig.Current.StaffYouthMax - 1.0) * JobQuality(world, club, CoachJob.Youth);   // gençlerle çalışma yalnız ekler (×1,00 … ×1,15)
            return f;
        }

        /// <summary>GELİŞİMİN antrenör çarpanı (Development.GrowShare): bireysel antrenmanın çarpanıdır (<see cref="IndividualFactor"/>) — her kulüpte kendi ekibinden: kaleci → kaleci koçları,
        /// öteki → genel koçlar (×1,00 … StaffTrainingMax); ≤ 21 yaş × gençlerle çalışma (×1,00 … StaffYouthMax). Kulüpsüz oyuncuda, personeli olmayan kulüpte ve personel sistemi olmayan oyunda ×1,00.</summary>
        public static double DevelopmentFactor(World world, Club club, Player p)
        {
            if (world == null || club == null || p == null || world.Staff.Count == 0) return 1.0;
            return IndividualFactor(world, club, p);
        }

        /// <summary>Kondisyon koçlarının kalite ölçüsü: Physical işinin kalitesi; yoksa 0. Sistem kapalıysa 0 (çarpanlar ×1,00).</summary>
        public static double FitnessQuality(World world, Club club) => JobQuality(world, club, CoachJob.Physical);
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

        /// <summary>Boştaki scoutlar — genel taramadakiler (oyuncu izleme, talimatlı arama ve rakip analizi işi olmayanlar; ScoutJobs.KindOf), görev sırasıyla.</summary>
        public static List<Staff> FreeScouts(World world, Club club)
            => Scouts(world, club).Where(s => ScoutJobs.IsGeneral(club, s.Id)).ToList();

        /// <summary>Aynı anda sürdürülebilecek scout görevi sayısı = scout sayısı (sistem kapalıysa sınırsız).</summary>
        public static int ScoutCapacity(World world, Club club) => ScoutingActive(world, club) ? Of(world, club, StaffRole.Scout).Count() : int.MaxValue;

        /// <summary>Saklanan türevleri yeniler (Club.ScoutLevel), insan kulübünün koç işleri tablosunu düzeltir (CoachJobs.Sync: ilk dağıtım, ayrılanın satırı) ve koç işlerinin saklanan ölçülerini
        /// siler (<see cref="Invalidate"/>) — personel değişince ve yüklemede.</summary>
        public static void Refresh(World world, Club club) { if (club == null) return; club.ScoutLevel = ScoutLevel(world, club); CoachJobs.Sync(world, club); Invalidate(club); }
        public static void RefreshAll(World world) { foreach (var c in world.Clubs) Refresh(world, c); }

        /// <summary>Ekran için yıldız (0–5): q × 5, yarım adım.</summary>
        public static double Stars(double q) => Math.Round(Math.Max(0, Math.Min(1, q)) * 10) / 2.0;
        public static int Count(World world, Club club, StaffRole role) => world == null || club == null ? 0 : Of(world, club, role).Count();
        public static long YearlyWages(World world, Club club) => world == null || club == null ? 0 : world.StaffOf(club).Sum(s => s.Wage);
        /// <summary>Personel bütçesinden kalan (yıllık): Club.StaffBudget − kulübün personelinin yıllık maaşları.</summary>
        public static long BudgetLeft(World world, Club club) => (club?.StaffBudget ?? 0) - YearlyWages(world, club);
    }
}
