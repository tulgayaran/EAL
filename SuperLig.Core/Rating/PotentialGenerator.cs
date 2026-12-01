using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Gizli potansiyel. Oyuncunun potansiyeli FM27 verisindeki PA'dan gelir (PlayerCsvLoader: RatingCalculator.OvrFromCa(PA), OVR'dan küçük olamaz).
    /// Ekranda gerçek PA değil, belirsizlik aralığı gösterilir (AssignUncertainty).
    /// Dosyada potansiyeli olmayan oyuncuya (yedek yol) burada üretilir — yaşa göre büyüme aralığı [min,max], oyuncu numarasına bağlı deterministik kura:
    ///   17: +12…+20  18: +10…+18  19: +8…+16  20: +6…+13  21: +5…+11  22: +4…+9  23: +3…+7
    ///   24: +2…+5    25: +1…+3    26: +0…+2   27+: 0
    /// Potansiyel = min(94, OVR + büyüme). Gelişim motoru oyuncuyu bu tavana doğru götürür.
    /// </summary>
    public static class PotentialGenerator
    {
        /// <summary>Veriye bağlı kuraların sabit tohumu (formülden gelen değer ve maaş, mevki puanı, gizli nitelik): oyun tohumundan bağımsız, her oyunda aynı.</summary>
        public const int CsvSeed = 2026;

        private static readonly (int age, int min, int max)[] Growth =
        {
            (17, 12, 20), (18, 10, 18), (19, 8, 16), (20, 6, 13), (21, 5, 11), (22, 4, 9), (23, 3, 7), (24, 2, 5), (25, 1, 3), (26, 0, 2)
        };

        public static int Generate(Player p, int seed)
        {
            var rng = new Random(unchecked(seed * 31 + p.Id));   // oyuncu başına deterministik
            var g = Growth.FirstOrDefault(x => x.age == Math.Max(17, p.Age));
            int growth = p.Age >= 27 ? 0 : rng.Next(g.min, g.max + 1);
            return Math.Min(94, p.Ovr + growth);   // tavan 94 (PA 200'ün karşılığı)
        }

        /// <summary>Potansiyeli olmayan oyunculara üretir, herkese gösterim belirsizliği atar; günlüğe kaynak ve örnek tablo yazar.</summary>
        public static void Assign(World world, int seed)
        {
            int fromCsv = world.Players.Count(p => p.Potential.HasValue), generated = 0;
            foreach (var p in world.Players)
            {
                if (p.Potential.HasValue) continue;
                p.Potential = Generate(p, seed);
                generated++;
            }
            foreach (var p in world.Players) AssignUncertainty(p, seed);

            GameLog.Sub("Potansiyel");
            GameLog.Line($"{fromCsv} oyuncunun potansiyeli oyun dosyasından (FM27'nin PA'sı); {generated} oyuncuya üretildi (dosyada yoktu).");
            GameLog.Line("Gösterim: gerçek PA gizli; menajer alt–üst yıldız aralığı görür (alt sınıra kadar mavi, arası beyaz). Genişlik oyuncu başına rastgele: " +
                         "≤26 yaş ½–2★, 27–29 yaş 0–1★, 30+ kesin; aralığın üst ucu gerçek değerdir ya da ondan en çok PaTopOverHalf yarım yıldız yukarıdadır (kura, seed'e bağlı), " +
                         "aralık üst uçtan aşağı açılır. Tam 5★ hiç gösterilmez (en fazla 4½ + ½ beyaz).");
            var sample = world.Players.Where(p => p.Age <= 21 && p.Ovr >= 70).OrderByDescending(p => p.Potential - p.Ovr).Take(8)
                .Select(p => new[] { p.Name, p.Age.ToString(), p.Ovr.ToString(), p.Potential.ToString(), StarRating.Text(p.CurrentStars), StarRating.Text(p.PotentialStars), RangeText(p) });
            GameLog.Table(new[] { "Oyuncu", "Yaş", "OVR", "Pot", "CA", "PA (gerçek)", "PA (gösterilen)" }, sample, new[] { false, true, true, true, false, false, false });
        }

        /// <summary>Gösterim aralığı (karar: beyazın tepesi gerçek potansiyele yakındır). ÜST uç gerçek PA'dır ya da ondan GameConfig.PaTopOverHalf yarım yıldız yukarıdadır
        /// (oyuncu başına kura; [en az, en çok] — 0–1: gerçek PA ya da ½★ fazlası; genişlikten büyük olamaz). Aralık üst uçtan aşağı açılır: genişlik w (yarım adımlı; ≤26 yaş ½–2★,
        /// 27–29 yaş 0–1★, 30+ yok), alt uç CA'nın altına inmez — CA'sı potansiyeline yakın oyuncuda beyaz kısım dardır. Üst ≤ 5; tam 5 gösterilmez.</summary>
        public static void AssignUncertainty(Player p, int seed)
        {
            var rng = new Random(unchecked(seed * 17 + p.Id * 3 + 101));
            double truth = p.PotentialStars, ca = p.CurrentStars;
            int maxHalf = p.Age >= 30 ? 0 : p.Age >= 27 ? 2 : 4;            // en fazla 0 / 1 / 2 yıldız genişlik
            int minHalf = p.Age >= 27 ? 0 : 1;                               // gençlerde en az ½
            int wHalf = maxHalf == 0 ? 0 : rng.Next(minHalf, maxHalf + 1);
            var ov = GameConfig.Current.PaTopOverHalf;
            int ovLo = ov != null && ov.Length > 0 ? Math.Max(0, ov[0]) : 0, ovHi = ov != null && ov.Length > 1 ? Math.Max(ovLo, ov[1]) : ovLo;
            int overHalf = wHalf == 0 ? 0 : Math.Min(wHalf, rng.Next(ovLo, ovHi + 1));   // üst ucun gerçek değerin üstündeki payı (yarım yıldız)
            double high = Math.Min(5.0, truth + overHalf * 0.5), low = high - wHalf * 0.5;
            if (low < ca) low = ca;
            if (low > truth) low = truth;
            if (high < truth) high = truth;
            // Tam 5★ hiç gösterilmez: gerçek PA 5 olsa bile en fazla 4½ mavi + ½ beyaz (CA zaten 5 olan oyuncu hariç)
            if (high >= 5.0 && low >= 5.0) low = Math.Max(ca, 4.5);
            p.PaLow = low; p.PaHigh = high;
        }

        public static string RangeText(Player p)
        {
            var (lo, hi) = p.PotentialRange;
            return lo == hi ? StarRating.Text(lo) : $"{StarRating.Text(lo)} – {StarRating.Text(hi)}";
        }
    }
}
