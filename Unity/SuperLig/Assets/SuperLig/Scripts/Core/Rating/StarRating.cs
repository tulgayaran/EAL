using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// OVR → yıldız (1–5, yarım adım). Menajer OVR'ı görmez, bu yıldızı görür (CA/PA). Ölçek MUTLAK (kulübe göre değil).
    /// Kalibrasyon 4 (2026-09-21): KARAR — alt taraf genişletildi, 4'er OVR'lık eşit basamaklar; tepe aynı (5★ yine yalnızca OVR ≥ 90):
    ///   &lt;62 → 1 · 62 → 1½ · 66 → 2 · 70 → 2½ · 74 → 3 · 78 → 3½ · 82 → 4 · 86 → 4½ · 90+ → 5
    /// Gerekçe: eski ölçekte (&lt;68 → 1★) ligin alt kademe kulüpleri (Rio Ave, NAC Breda: kadro OVR 60–70) baştan sona 1★ görünüyordu — 16 gerçek kulübün
    /// 429 oyuncusunun 100'ü 1★, 63'ü 1½★ idi; şimdi Primeira Liga'nın orta sıra takımı 1½–2½★. Draft hedefleri (75–85) 3–4★, Haaland 90 → 5★ (7 oyuncu).
    /// Kalibrasyon 3 (2026-09-19): hiçbir yerde ½★ yok, en düşük 1★. İlk formül ((OVR−50)/8, 88+ → 5★) fazla cömertti.
    /// </summary>
    public static class StarRating
    {
        /// <summary>En düşük yıldız (½★ yok). Aralık ve gösterim alt sınırı da bu.</summary>
        public const double Min = 1.0;
        /// <summary>Yarım yıldız eşikleri (OVR): her eşik Min'in üstüne yarım yıldız ekler. Değiştirince konsolda "csv-fm" ile CSV'deki (bilgi amaçlı) CA/PA sütunları yenilenir.</summary>
        public static int[] Thresholds = { 62, 66, 70, 74, 78, 82, 86, 90 };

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
