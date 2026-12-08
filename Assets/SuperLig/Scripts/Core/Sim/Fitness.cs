using System;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Kondisyon ve maç formu için ekran sözleri (FM gibi; yüzde oyuncu sayfasında gösterilmez, yalnızca listelerdeki ipucunda).
    /// Kondisyon: ≥ 90 Peak condition · ≥ 75 Fresh · ≥ 60 A little tired · ≥ 40 Tired · altı Exhausted.
    /// Maç formu: ≥ 90 Match sharp · ≥ 75 Ready · ≥ 60 Needs match practice · ≥ 40 Lacking match fitness · altı Missing match fitness.</summary>
    public static class Fitness
    {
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
        // Fiziksel nitelikler (Stamina) maç içi yorulmayı zaten belirler; maç SONRASI toparlanma ve sakatlık ise nitelikten bağımsızdı (herkes aynı hızda toparlanıyordu): yaş buraya girer.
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
        private static double Recovery(Player p, double staffRecover, int dayIndex, int seed)
        {
            var c = GameConfig.Current;
            double b = Between(c.ConditionRecoverBase, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItRecoverBase)));
            double pct = Between(c.ConditionRecoverPct, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItRecoverPct)));
            return (b + (100 - p.Condition) * pct / 100.0) * staffRecover * AgeRecovery(p);
        }
        /// <summary>Maçsız günün kondisyon kazanımı (GameSession.DailyCondition): toparlanma + sabah ve öğleden sonra seansının etkisi (TeamTraining.ConditionMod — GameConfig.TrainCond* aralığından
        /// oyuncu başına her gün kurayla; kalemler 103 / 104) + bireysel antrenmanın etkisi (individual: IndividualMod); toplam tek kez yuvarlanır. Seans ve bireysel antrenman etkisini kondisyon koçu ve yaş çarpmaz.</summary>
        public static int DailyGain(Player p, double staffRecover, int dayIndex, int seed, TrainingSession am, TrainingSession pm, bool individual = false)
        {
            double modAm = TeamTraining.ConditionMod(am, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItSessionAm)));
            double modPm = TeamTraining.ConditionMod(pm, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, ItSessionPm)));
            double modInd = individual ? IndividualMod(p, dayIndex, seed) : 0;   // bireysel antrenmanı süren oyuncu biraz daha az toparlanır
            return (int)Math.Round(Recovery(p, staffRecover, dayIndex, seed) + modAm + modPm + modInd);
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
            return (int)Math.Round((Between(c.ConditionRecoverBase, 0.5) + (100 - p.Condition) * Between(c.ConditionRecoverPct, 0.5) / 100.0) * staffRecover * AgeRecovery(p));
        }
        // kuranın kalem numaraları (MoraleModel'in kalemleriyle çakışmaz)
        private const int ItRecoverBase = 101, ItRecoverPct = 102, ItSessionAm = 103, ItSessionPm = 104, ItIndividual = 105;
        /// <summary>Bireysel antrenmanın AUTO PICK kurasının kalemi (IndividualTraining.AutoFocus).</summary>
        internal const int ItAutoFocus = 106;
        /// <summary>[en az, en çok] aralığından u ∈ [0, 1) ile değer (tek değerli dizi o değer; boş dizi 0).</summary>
        internal static double Between(double[] r, double u)
        {
            if (r == null || r.Length == 0) return 0;
            double lo = r[0], hi = r.Length > 1 ? r[1] : r[0]; if (hi < lo) { double t = lo; lo = hi; hi = t; }
            return lo + (hi - lo) * Math.Max(0, Math.Min(1, u));
        }
    }
}
