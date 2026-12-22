using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Kondisyon ve maç formu için ekran sözleri (FM gibi; yüzde oyuncu sayfasında gösterilmez, yalnızca listelerdeki ipucunda).
    /// Kondisyon: ≥ 90 Peak condition · ≥ 75 Fresh · ≥ 60 A little tired · ≥ 40 Tired · altı Exhausted.
    /// Maç formu: ≥ 90 Match sharp · ≥ 75 Ready · ≥ 60 Needs match practice · ≥ 40 Lacking match fitness · altı Missing match fitness.</summary>
    public static class Fitness
    {
        // Tıbbi ve günlük kondisyon sınırları kendi hesaplarında uygulanır.
        public static double StartEnergy(Player p) => Math.Max(0, Math.Min(100, p.Condition));

        // Maç sonunda mevcut 15 puanlık koruma, maça daha düşük başlayan oyuncuya enerji vermesin.
        public static int AfterMatch(int start, double energy) =>
            Math.Max(Math.Min(15, start), Math.Min(100, (int)Math.Round(energy)));

        // Devre arası kısa bir dinlenmedir. Maçtan önceki enerji açığını veya sakatlığı silmez.
        public static double HalfTimeEnergy(Player p, double start, double now, bool hurt)
        {
            double limit = hurt ? Math.Min(start, 45) : start;
            double spent = Math.Max(0, limit - now);
            var c = GameConfig.Current;
            double restored = Math.Min(c.HalfTimeRestoreMax, c.HalfTimeRestoreShare * spent) * RecoveryFactor(p);
            return now + Math.Min(spent, restored);
        }

        // Maç yükü, tamamlanmış maç özetlerinden oyuncu kimliğiyle yeniden kurulur.
        // Aynı günkü maçlar, gelecekteki fikstür ve maçta süre almayan oyuncular hesaba girmez.
        public struct MatchLoad
        {
            public int WeekMinutes { get; private set; }
            public int MonthMinutes { get; private set; }
            private int _week, _month;

            // Kayıtlı maç özetlerinden yük toleransı. Haftalık rotasyonda bir maç
            // tek başına dönüşü bitirmez. Eski süreler üçüncü haftaya doğru silinir.
            public double AdaptedMinutes { get; private set; }
            private const int ReturnTarget = 120;
            private static int Exposure(int minutes) => Math.Max(0, Math.Min(75, minutes));
            public bool AdaptedAfter(int minutes) => minutes > 0 && AdaptedMinutes + Exposure(minutes) >= ReturnTarget;
            public bool EarlyReturn(Player p) => p.BackFromInjury && AdaptedMinutes < 30;

            public double ReturnLoad(Player p)
            {
                if (!p.BackFromInjury || p.Injured) return 0;
                // Maçsız bekleyen hazır oyuncuda ek yük az, ritimsiz ve yorgun oyuncuda yüksek.
                double readiness = Math.Max(0, Math.Min(1, (p.Sharpness + p.Condition - 110) / 75.0));
                return Math.Max(0, 1 - AdaptedMinutes / ReturnTarget) * (1 - 0.80 * readiness);
            }

            internal void Add(int days, int minutes, bool keeper)
            {
                int played = Math.Max(0, Math.Min(minutes, 150));
                int work = played * (keeper ? 4 : 10);
                if (days <= 7)
                {
                    WeekMinutes += played;
                    _week += work * (8 - days);
                }
                if (days <= 21)
                    AdaptedMinutes += Exposure(played) * Math.Min(1, (22 - days) / 15.0);
                MonthMinutes += played;
                _month += work * (29 - days);
            }

            // Ağırlık her gün azalır. Seyrek maçlarda yalnızca gündelik kondisyon işler.
            public double Fatigue => Math.Min(1, 0.65 * Math.Max(0, _week / 70.0 - 60) / 155
                + 0.35 * Math.Max(0, _month / 280.0 - 175) / 270);

            public double RiskFactor => 1 + 0.24 * Fatigue;
        }

        public static Dictionary<int, MatchLoad> RecentLoads(World world, DateTime date, HashSet<int> players = null)
        {
            var result = new Dictionary<int, MatchLoad>();
            void Include(IEnumerable<Match> matches)
            {
                foreach (var game in matches)
                {
                    if (!game.Played || game.Summary == null) continue;
                    int days = (date.Date - game.Date.Date).Days;
                    if (days < 1 || days > 28) continue;
                    foreach (var line in game.Summary.Players)
                    {
                        if (line.Minutes <= 0 || players != null && !players.Contains(line.PlayerId)) continue;
                        result.TryGetValue(line.PlayerId, out var load);
                        load.Add(days, line.Minutes, line.Slot == "GK");
                        result[line.PlayerId] = load;
                    }
                }
            }
            Include(world.AllMatches());
            if (world.Calendar.DayIndex < 28)
            {
                var previous = world.ArchiveOf(world.Calendar.Season - 1);
                if (previous != null) Include(previous.AllMatches());
            }
            return result;
        }

        // Bugünkü idman yükü zaten seansların kondisyon maliyetine girer.
        // Yalnızca üst üste gelen yüksek yük sınırın üzerinde ek maliyet taşır.
        public static double TrainingStrain(MatchLoad matches, int week, int today)
        {
            double density = Math.Max(0, Math.Min(1, (week - 22) / 12.0));
            return Math.Min(1, matches.Fatigue + 0.6 * density) * Math.Max(0, Math.Min(1, today / 6.0));
        }

        // Tedaviden çıkan oyuncu idmana azaltılmış hacimle katılır. İki ağır seansı
        // üst üste planlamak, azaltılmış hacme rağmen zorlanma riskini yükseltir.
        public static double TrainingDose(double returnLoad) => 1 - 0.30 * Math.Max(0, Math.Min(1, returnLoad));

        public static double TrainingExposure(int load, double returnLoad)
        {
            if (load <= 0) return 0;
            double gap = Math.Max(0, Math.Min(1, returnLoad));
            return load * TrainingDose(gap) * (1 + gap * (0.18 + 0.46 * Math.Min(1, load / 6.0)));
        }

        public static string ConditionText(int v) => v >= 90 ? "Peak condition" : v >= 75 ? "Fresh" : v >= 60 ? "A little tired" : v >= 40 ? "Tired" : "Exhausted";
        public static string SharpnessText(int v) => v >= 90 ? "Match sharp" : v >= 75 ? "Ready" : v >= 60 ? "Needs match practice" : v >= 40 ? "Lacking match fitness" : "Missing match fitness";

        // ---------- SHP SEMBOLÜ (karar; tasarım §11.5): Sharp ✓ · Gaining ▲▲ · Losing ▼▼ · Lacking — ----------
        /// <summary>Maç formu günlüğünün gün sayısı (Player.SharpLog): bugün, 7 gün önceki gün sonu değeriyle karşılaştırılır.</summary>
        public const int SharpLogDays = 8;
        /// <summary>Günlükte yazılmamış gün.</summary>
        public const byte SharpUnset = 255;
        /// <summary>Uç eşikler (karar): SharpFrom ve üstü Sharp (✓), SharpLackingBelow'un altı Lacking (—); arası oktur (yön son 7 günden).</summary>
        public const int SharpFrom = 90, SharpLackingBelow = 40;
        public enum SharpState { Sharp, Gaining, Losing, Lacking }

        public static byte[] NewSharpLog() { var a = new byte[SharpLogDays]; for (int i = 0; i < a.Length; i++) a[i] = SharpUnset; return a; }
        private static int Slot(int dayIndex) => ((dayIndex % SharpLogDays) + SharpLogDays) % SharpLogDays;

        /// <summary>Gün sonu kaydı (GameSession.FinishAdvanceDay, günün maçları ve antrenmanından sonra): biten günün maç formu halkaya yazılır.</summary>
        public static void LogSharpness(Player p, int dayDone) => p.SharpLog[Slot(dayDone)] = (byte)Math.Max(0, Math.Min(100, p.Sharpness));

        /// <summary>Son 7 günün değişimi: bugünkü değer (dünün gün sonu) − 7 gün önceki gün sonu değeri (bugünün gün indeksi today; o gün yazılmamışsa günlükteki en eski değer).
        /// Günlük boşsa null.</summary>
        public static int? SharpnessChange(Player p, int today)
        {
            for (int back = SharpLogDays; back >= 2; back--)
            {
                byte v = p.SharpLog[Slot(today - back)];
                if (v != SharpUnset) return p.Sharpness - v;
            }
            return null;
        }

        /// <summary>SHP'nin durumu: SharpFrom ve üstü Sharp; SharpLackingBelow'un altı Lacking; arada son 7 günde yükseldiyse Gaining, düştüyse Losing. Değişmediyse (ya da günlük boşsa)
        /// son günün değişimi; o da yoksa Losing (oynamayan oyuncu formunu korumaz).</summary>
        public static SharpState StateOf(Player p, int today)
        {
            if (p.Sharpness >= SharpFrom) return SharpState.Sharp;
            if (p.Sharpness < SharpLackingBelow) return SharpState.Lacking;
            int d = SharpnessChange(p, today) ?? 0;
            if (d == 0) { byte y = p.SharpLog[Slot(today - 2)]; if (y != SharpUnset) d = p.Sharpness - y; }
            return d > 0 ? SharpState.Gaining : SharpState.Losing;
        }

        public static string SharpStateText(SharpState s) => s == SharpState.Sharp ? "Sharp" : s == SharpState.Gaining ? "Gaining sharpness" : s == SharpState.Losing ? "Losing sharpness" : "Lacking sharpness";

        /// <summary>Oyuncu sayfası FITNESS başlığı (sakat değilse): maç formu 60 altı → Lacking match fitness · kondisyon 60 altı → Needs a rest · yoksa Fully fit.</summary>
        public static string Headline(int condition, int sharpness) => sharpness < 60 ? "Lacking match fitness" : condition < 60 ? "Needs a rest" : "Fully fit";

        // ---------- YAŞ YÜKÜ (GameConfig.Age*): veteranın bedeli kondisyon ve sakatlıktır — yıldızı ve piyasa değeri değişmez ----------
        // Maç sonrası toparlanmada yaş ve doğal kondisyon birlikte değerlendirilir.
        /// <summary>Yük yılı: yaş − AgeLoadFrom (kalecide AgeLoadFromGk), en az 0. 30 yaş ve altı (kaleci 34) → 0: hiçbir etki yok.</summary>
        public static int AgeYears(Player p) { var c = GameConfig.Current; return p == null ? 0 : Math.Max(0, p.Age - (p.IsGoalkeeper ? c.AgeLoadFromGk : c.AgeLoadFrom)); }
        /// <summary>Günlük kondisyon kazanımının yaş çarpanı: 1 − AgeRecoveryPct % × yıl (en az AgeRecoveryMin). 31 → 0,94 · 34 → 0,76 · 37 → 0,58.</summary>
        public static double AgeRecovery(Player p) { var c = GameConfig.Current; return Math.Max(c.AgeRecoveryMin, 1 - c.AgeRecoveryPct / 100.0 * AgeYears(p)); }
        /// <summary>Maçta enerji kaybının yaş çarpanı: 1 + AgeFatiguePct % × yıl. 34 → 1,12 · 37 → 1,21 (Stamina çarpanının üstüne).</summary>
        public static double AgeFatigue(Player p) => 1 + GameConfig.Current.AgeFatiguePct / 100.0 * AgeYears(p);
        /// <summary>Sakatlık riskinin yaş çarpanı (maç ve antrenman): 1 + AgeInjuryPct % × yıl. 34 → 1,32 · 37 → 1,56.</summary>
        public static double AgeInjuryRisk(Player p) => 1 + GameConfig.Current.AgeInjuryPct / 100.0 * AgeYears(p);
        /// <summary>Sakatlığın iyileşme hızının yaş çarpanı: 1 − AgeHealPct % × yıl (en az AgeHealMin). 34 → 0,84 · 37 → 0,72.</summary>
        public static double AgeHeal(Player p) { var c = GameConfig.Current; return Math.Max(c.AgeHealMin, 1 - c.AgeHealPct / 100.0 * AgeYears(p)); }

        /// <summary>Maç oynamayan sağlıklı oyuncunun günlük kondisyon kazanımı (seansların etkisi hariç): (taban + (100 − kondisyon) × yüzde %) × kondisyon koçları × yaş çarpanı, yuvarlı.
        /// TABAN VE YÜZDE SABİT DEĞİLDİR (karar: toparlanma her gün aynı adımla olmasın): her oyuncu her gün ikisini de aralığından kurayla çeker — GameConfig.ConditionRecoverBase [2, 4] ve
        /// ConditionRecoverPct [14, 18]; kura dünya seed'i + oyuncu + gün + kalemden türer (MoraleModel.Salt / Unit — her makinede aynı). GameSession.DailyCondition bunu kullanır.
        /// Ortalamayla (3 + açığın %16'sı) 90 dk oynayıp 58'e inen oyuncu gün gün: 28 yaş 68 → 76 → 83 → 89 → 94 → 98 → 100 · 34 yaş 65 → 72 → 78 → 83 → 87 → 91 → 94 → 97 → 100 ·
        /// 37 yaş 64 → 69 → 74 → 78 → 82 → 85 → 88 → 91 → 94 → 96: 90'ı beşinci gün geçer, yedi günde dolar (karar: 4 + %20 ile dördüncü gün / beş-altı gün — hâlâ hızlıydı); 58'deyken günlük kazanım 8–12 arası oynar.</summary>
        public static int DailyRecovery(Player p, double staffRecover, int dayIndex, int seed) => (int)Math.Round(Recovery(p, staffRecover, dayIndex, seed));
        // Kondisyonun 12 olduğu durumda yaş ve personel etkisi aynen kalır.
        private static double RecoveryFactor(Player p) =>
            AgeRecovery(p) * (1 + GameConfig.Current.ConditionRecoverNatural * (p.Attributes.Fm(Attr.NaturalFitness) - 12));
        private static double Recovery(Player p, double staffRecover, int dayIndex, int seed)
        {
            var c = GameConfig.Current;
            double b = Between(c.ConditionRecoverBase, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItRecoverBase)));
            double pct = Between(c.ConditionRecoverPct, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItRecoverPct)));
            return (b + (100 - p.Condition) * pct / 100.0) * staffRecover * RecoveryFactor(p);
        }
        /// <summary>Maçsız günün kondisyon kazanımı (GameSession.DailyCondition): toparlanma + sabah ve öğleden sonra seansının etkisi (TeamTraining.ConditionMod — GameConfig.TrainCond* aralığından
        /// oyuncu başına her gün kurayla; kalemler 103 / 104) + bireysel antrenmanın etkisi (individual: IndividualMod); toplam tek kez yuvarlanır. Seans ve bireysel antrenman etkisini kondisyon koçu ve yaş çarpmaz.</summary>
        public static int DailyGain(Player p, double staffRecover, int dayIndex, int seed, TrainingSession am, TrainingSession pm, bool individual = false, double returnLoad = 0)
        {
            double modAm = TeamTraining.ConditionMod(am, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItSessionAm)));
            double modPm = TeamTraining.ConditionMod(pm, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItSessionPm)));
            double modInd = individual ? IndividualMod(p, dayIndex, seed) : 0;   // bireysel antrenmanı süren oyuncu biraz daha az toparlanır
            double dose = TrainingDose(returnLoad);
            double Session(double value) => value < 0 ? value * dose : value;
            return (int)Math.Round(Recovery(p, staffRecover, dayIndex, seed) + Session(modAm) + Session(modPm) + Session(modInd));
        }
        /// <summary>BİREYSEL ANTRENMANIN KONDİSYON ETKİSİ (maçsız gün; çağıran bireysel antrenmanın o gün ilerlediği kulüplerde ister — insan kulübü, tatilde değil): oyuncunun süren çalışması
        /// (yeni mevki, ek odak) varsa GameConfig.TrainCondIndividual aralığından oyuncu başına her gün kurayla (kalem 105); ikisi birden varsa × TrainCondIndividualBoth. Çalışması yoksa 0.</summary>
        public static double IndividualMod(Player p, int dayIndex, int seed)
        {
            int n = (p.LearningPosition != null ? 1 : 0) + (p.FocusAttr != null ? 1 : 0);
            if (n == 0) return 0;
            var c = GameConfig.Current;
            double m = Between(c.TrainCondIndividual, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItIndividual)));
            return n >= 2 ? m * c.TrainCondIndividualBoth : m;
        }
        /// <summary>Aynı formül, aralıkların ORTASIYLA (kurasız) — ekran / konsol özetleri için beklenen kazanım.</summary>
        public static int ExpectedRecovery(Player p, double staffRecover)
        {
            var c = GameConfig.Current;
            return (int)Math.Round((Between(c.ConditionRecoverBase, 0.5) + (100 - p.Condition) * Between(c.ConditionRecoverPct, 0.5) / 100.0) * staffRecover * RecoveryFactor(p));
        }
        // kuranın kalem numaraları (MoraleModel'in kalemleriyle çakışmaz)
        private const int ItRecoverBase = 101, ItRecoverPct = 102, ItSessionAm = 103, ItSessionPm = 104, ItIndividual = 105;
        /// <summary>Bireysel antrenmanın AUTO PICK kurasının kalemi (IndividualTraining.AutoFocus).</summary>
        internal const int ItAutoFocus = 106;
        /// <summary>Bireysel antrenmanın sonuç kurasının kalemleri (IndividualTraining.Succeeds): ek odak, yeni mevki.</summary>
        internal const int ItFocusResult = 107, ItPositionResult = 108;
        /// <summary>[en az, en çok] aralığından u ∈ [0, 1) ile değer (tek değerli dizi o değer; boş dizi 0).</summary>
        internal static double Between(double[] r, double u)
        {
            if (r == null || r.Length == 0) return 0;
            double lo = r[0], hi = r.Length > 1 ? r[1] : r[0]; if (hi < lo) { double t = lo; lo = hi; hi = t; }
            return lo + (hi - lo) * Math.Max(0, Math.Min(1, u));
        }
    }
}
