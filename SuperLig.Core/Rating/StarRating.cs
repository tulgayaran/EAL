using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// OVR → yıldız (1–5, yarım adım). Menajer OVR'ı görmez, bu yıldızı görür (CA/PA). Ölçek MUTLAK (kulübe göre değil).
    /// KARAR — dörder OVR'lık eşit basamaklar, FM'in CA ölçeğine göre (OVR = 35 + 0,294 × CA):
    ///   &lt;60 → 1 · 60 → 1½ · 64 → 2 · 68 → 2½ · 72 → 3 · 76 → 3½ · 80 → 4 · 84 → 4½ · 88+ → 5
    /// Oyun dosyasının 17.219 oyuncusunda 5★ 12 (CA 179 ve üstü), 4½★ 42, 4★ 163 oyuncu. Hiçbir yerde ½★ yoktur, en düşük 1★.
    /// </summary>
    public static class StarRating
    {
        /// <summary>En düşük yıldız (½★ yok). Aralık ve gösterim alt sınırı da bu.</summary>
        public const double Min = 1.0;
        /// <summary>Yarım yıldız eşikleri (OVR): her eşik Min'in üstüne yarım yıldız ekler.</summary>
        public static int[] Thresholds = { 60, 64, 68, 72, 76, 80, 84, 88 };

        public static double FromOvr(int ovr)
        {
            double stars = Min;
            foreach (var t in Thresholds) if (ovr >= t) stars += 0.5;
            return Math.Min(5.0, stars);
        }

        /// <summary>Metin gösterimi: "★★★½" gibi (yazı tipi desteği yoksa UI kendi çizer).</summary>
        public static string Text(double stars)
        {
            int full = (int)Math.Floor(stars);
            bool half = stars - full >= 0.5;
            return new string('★', full) + (half ? "½" : "");
        }

        /// <summary>Günlüğe yıldız dağılımı yazar (kalibrasyon kontrolü): verilen oyuncular için CA ve PA sayıları.</summary>
        public static void LogDistribution(string title, IEnumerable<Player> players)
        {
            var list = players.ToList();
            var ca = list.GroupBy(p => p.CurrentStars).ToDictionary(g => g.Key, g => g.Count());
            var pa = list.GroupBy(p => p.PotentialStars).ToDictionary(g => g.Key, g => g.Count());
            GameLog.Sub(title);
            GameLog.Line($"Eşikler (OVR): <{Thresholds[0]}→{Text(Min)} · " + string.Join(" · ", Thresholds.Select((t, i) => $"{t}→{Text(Min + (i + 1) * 0.5)}")) + $"  ({list.Count} oyuncu)");
            var rows = new List<string[]>();
            for (double s = 5.0; s >= Min; s -= 0.5)
                rows.Add(new[] { Text(s), (ca.TryGetValue(s, out var c) ? c : 0).ToString(), (pa.TryGetValue(s, out var q) ? q : 0).ToString() });
            GameLog.Table(new[] { "Yıldız", "CA", "PA" }, rows, new[] { false, true, true });
        }
    }
}
