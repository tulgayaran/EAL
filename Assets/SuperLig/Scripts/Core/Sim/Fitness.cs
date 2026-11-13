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

        /// <summary>Maç oynamayan sağlıklı oyuncunun günlük kondisyon kazanımı (seansların etkisi hariç): (ConditionRecoverBase + (100 − kondisyon) × ConditionRecoverPct %) × kondisyon koçları × yaş çarpanı,
        /// yuvarlı (GameConfig: 4 + açığın %20'si). GameSession.DailyCondition bunu kullanır. 90 dk oynayıp 58'e inen oyuncu gün gün: 28 yaş 70 → 80 → 88 → 94 → 99 → 100 · 34 yaş 67 → 75 → 82 → 88 → 93 → 97 → 100 ·
        /// 37 yaş 65 → 71 → 77 → 82 → 86 → 90 → 93: tam dolması 5–6 gün (karar: 2–3 günde doluyordu, çok hızlıydı).</summary>
        public static int DailyRecovery(Player p, double staffRecover)
        {
            var c = GameConfig.Current;
            return (int)Math.Round((c.ConditionRecoverBase + (100 - p.Condition) * c.ConditionRecoverPct / 100.0) * staffRecover * AgeRecovery(p));
        }
    }
}
