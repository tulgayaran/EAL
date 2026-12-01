using System;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Maaş (yıllık brüt, €). Sözleşme ve listeler YILLIK (karar: draft/arama listelerinde yıllık maaş); haftalık (/52) yalnızca oyuncu sayfasında ek bilgi.
    /// Maaşlar transfer bütçesiyle aynı kasadan ödenir (tek kasa) — draft kısıtı: Σ bonservis + Σ yıllık maaş ≤ transfer bütçesi.
    /// Oyun başında maaş FM27 verisinden gelir (oyun dosyasının Wage sütunu: FM'in haftalık maaşının yıllık karşılığı, €); €0,1M adımına yuvarlanır, alt sınır WageMin.
    /// Verisinde maaşı olmayan oyuncuya ve oyun içinde gereken her tahmine formül (katsayılar GameConfig): yıllık = WageBaseAt70 × WagePerOvr^(OVR − 70) × (1 ± gürültü), alt sınır WageMin.
    /// Formül OVR bazlıdır (değer değil): yaşlı oyuncunun değeri düşer ama maaşı düşmez. 60 → €0,15M · 70 → €0,5M · 80 → €3,6M · 90 → €27M/yıl.
    /// Yuvarlama: €0,1M adımı (alt sınır WageMin = €0,1M) — listeler €M'yi tek ondalıkla gösterir, bonservis + maaş toplamı gizli yuvarlama taşımaz.
    /// </summary>
    public static class WageModel
    {
        public static long Estimate(Player p, int seed = PotentialGenerator.CsvSeed)
        {
            var c = GameConfig.Current;
            double w = c.WageBaseAt70 * DMath.Pow(c.WagePerOvr, p.Ovr - 70);
            var rng = new Random(unchecked(seed * 29 + p.Id * 3 + 7));
            double noise = (rng.NextDouble() * 2 - 1) * c.WageNoisePct / 100.0;
            long v = (long)Math.Round(w * (1 + noise));
            return Math.Max(c.WageMin, Round(v));
        }

        public const long Step = 100_000;
        public static long Round(long v) => (long)Math.Round(v / (double)Step) * Step;

        /// <summary>Haftalık gösterim: "€52K p/w".</summary>
        /// <summary>Listelerdeki gösterim: yıllık, "€3.65M p/a".</summary>
        public static string Annual(long annual) => Money.Format(annual) + " p/a";
        /// <summary>Haftalık gösterim (oyuncu sayfası / kontrat): "€70K p/w".</summary>
        public static string Weekly(long annual) => Money.Format(annual / 52) + " p/w";

        /// <summary>Dünya kurulurken: dosyadan maaşı gelen oyuncuda o maaş (adıma yuvarlanır, alt sınır WageMin), gelmeyende formül. Dönen değer dosyadan gelenlerin sayısı.</summary>
        public static int Assign(World world, int seed)
        {
            var c = GameConfig.Current; int fromData = 0;
            foreach (var p in world.Players)
            {
                if (p.Wage > 0) { p.Wage = Math.Max(c.WageMin, Round(p.Wage)); fromData++; }
                else p.Wage = Estimate(p, seed);
            }
            return fromData;
        }
    }
}
