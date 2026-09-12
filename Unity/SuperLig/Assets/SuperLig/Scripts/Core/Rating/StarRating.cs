using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// OVR → yıldız (½–5, yarım adım). Menajer OVR'ı görmez, bu yıldızı görür (CA/PA). Ölçek MUTLAK (kulübe göre değil).
    /// Kalibrasyon 2 (2026-09-12): eşik tablosu — her eşik yarım yıldız ekler.
    ///   &lt;63 → ½ · 63 → 1 · 68 → 1½ · 72 → 2 · 75 → 2½ · 78 → 3 · 81 → 3½ · 84 → 4 · 87 → 4½ · 90+ → 5
    /// Veri setinde (7 aday lig): 5★ = 7 oyuncu (OVR ≥ 90), 4½★ = 41, 4★ ≈ 120. Potansiyel 5★ (≥ 90) = 33 oyuncu.
    /// İlk formül ((OVR−50)/8, 88+ → 5★) fazla cömertti ve yuvarlama basamakları düzensiz dağıtıyordu.
    /// </summary>
    public static class StarRating
    {
        /// <summary>Yarım yıldız eşikleri (OVR). Değiştirince konsolda "csv-turet" ile CSV'deki CA/PA sütunları yenilenir.</summary>
        public static int[] Thresholds = { 63, 68, 72, 75, 78, 81, 84, 87, 90 };

        public static double FromOvr(int ovr)
        {
            double stars = 0.5;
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
            GameLog.Line("Eşikler (OVR): " + string.Join(" · ", Thresholds.Select((t, i) => $"{t}→{Text(1.0 + i * 0.5)}")) + $"  ({list.Count} oyuncu)");
            var rows = new List<string[]>();
            for (double s = 5.0; s >= 0.5; s -= 0.5)
                rows.Add(new[] { Text(s), (ca.TryGetValue(s, out var c) ? c : 0).ToString(), (pa.TryGetValue(s, out var q) ? q : 0).ToString() });
            GameLog.Table(new[] { "Yıldız", "CA", "PA" }, rows, new[] { false, true, true });
        }
    }
}
