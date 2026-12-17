using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// SEZON ÖNİZLEMESİNİN HESABI (karar; tasarım §2.13). Girdi: Premier League kulüplerinin O GÜNKÜ kadroları. Zar yoktur, maç oynatılmaz — her kopyada aynı sonuç.
    /// 1) GÜÇ: kulübün en iyi 11'inin ortalama OVR'ı (Club.Best11) — motor ölçümlerinde sezon puanını en iyi açıklayan ölçü (puanla korelasyonu 0,80–0,89; Maç Motoru §24).
    /// 2) BEKLENEN PUAN: güç × GameConfig.SeasonPreviewPointsPerOvr (ölçü: Best11'de 1 OVR ≈ sezonda 5,5 puan). Yalnız kulüpler arasındaki fark önemlidir.
    /// 3) BELİRSİZLİK: her kulübün sezon puanı beklenenin çevresinde normal dağılır, standart sapma GameConfig.SeasonPreviewSigma puan (ölçülen artık ≈ 9,5 puan: aynı kadro sezondan sezona
    ///    7,3 puan oynar, sezonluk stil ±4; üstüne sakatlık, transfer ve menajer payı — varsayılan 12).
    /// 4) ŞAMPİYONLUK OLASILIĞI: kulübün puanının bütün ötekilerden yüksek olma olasılığı — ∫ φ_i(x) · Π_{j≠i} Φ_j(x) dx (sayısal integral; kulüpler bağımsız sayılır), toplam 1'e ölçeklenir.
    /// 5) ORAN: adil oran (1 − p) / p, bahis merdiveninin (İngiliz kesirli oranları: 4-6, evens, 9-4, 33-1, 2500-1 …) en yakın basamağına (logaritmik uzaklık) yuvarlanır;
    ///    en uzun oran GameConfig.SeasonPreviewMaxOdds-1.
    /// SIRA: beklenen puana (güce) göre; eşitlikte kulüp kimliği. Yalnız sıra ve oran saklanır (Model.SeasonPreview).
    /// </summary>
    public static class SeasonPreviewModel
    {
        /// <summary>Bahis merdiveni (pay, payda) kısadan uzuna — gösterim kuralı (İngiliz kesirli oranlarının alışılmış basamakları); en uzun basamak SeasonPreviewMaxOdds ile kesilir.</summary>
        private static readonly int[][] Ladder =
        {
            new[] { 1, 5 }, new[] { 2, 9 }, new[] { 1, 4 }, new[] { 2, 7 }, new[] { 1, 3 }, new[] { 4, 11 }, new[] { 2, 5 }, new[] { 4, 9 }, new[] { 1, 2 }, new[] { 8, 15 }, new[] { 4, 7 }, new[] { 8, 13 },
            new[] { 4, 6 }, new[] { 8, 11 }, new[] { 4, 5 }, new[] { 5, 6 }, new[] { 10, 11 }, new[] { 1, 1 }, new[] { 11, 10 }, new[] { 6, 5 }, new[] { 5, 4 }, new[] { 11, 8 }, new[] { 6, 4 }, new[] { 13, 8 },
            new[] { 7, 4 }, new[] { 15, 8 }, new[] { 2, 1 }, new[] { 9, 4 }, new[] { 5, 2 }, new[] { 11, 4 }, new[] { 3, 1 }, new[] { 10, 3 }, new[] { 7, 2 }, new[] { 4, 1 }, new[] { 9, 2 }, new[] { 5, 1 },
            new[] { 11, 2 }, new[] { 6, 1 }, new[] { 13, 2 }, new[] { 7, 1 }, new[] { 15, 2 }, new[] { 8, 1 }, new[] { 17, 2 }, new[] { 9, 1 }, new[] { 10, 1 }, new[] { 11, 1 }, new[] { 12, 1 }, new[] { 14, 1 },
            new[] { 16, 1 }, new[] { 18, 1 }, new[] { 20, 1 }, new[] { 22, 1 }, new[] { 25, 1 }, new[] { 28, 1 }, new[] { 33, 1 }, new[] { 40, 1 }, new[] { 50, 1 }, new[] { 66, 1 }, new[] { 80, 1 }, new[] { 100, 1 },
            new[] { 125, 1 }, new[] { 150, 1 }, new[] { 200, 1 }, new[] { 250, 1 }, new[] { 300, 1 }, new[] { 400, 1 }, new[] { 500, 1 }, new[] { 750, 1 }, new[] { 1000, 1 }, new[] { 1500, 1 }, new[] { 2000, 1 },
            new[] { 2500, 1 }, new[] { 3000, 1 }, new[] { 4000, 1 }, new[] { 5000, 1 }, new[] { 7500, 1 }, new[] { 10000, 1 },
        };

        /// <summary>Süren sezonun önizlemesi: Premier League kulüpleri bugünkü kadrolarıyla. İki kulüpten azsa null.</summary>
        public static SeasonPreview Build(World w)
        {
            var c = GameConfig.Current;
            var clubs = w.SuperLigClubs.Where(x => x != null).OrderBy(x => x.Id).ToList();
            if (clubs.Count < 2) return null;
            double k = c.SeasonPreviewPointsPerOvr, sigma = Math.Max(0.5, c.SeasonPreviewSigma);
            var mu = clubs.Select(x => x.Best11(w) * k).ToArray();
            var p = TitleProbabilities(mu, sigma);
            var pv = new SeasonPreview { Year = w.SeasonYear, Date = w.Calendar.Today.Date };
            foreach (int i in Enumerable.Range(0, clubs.Count).OrderByDescending(i => mu[i]).ThenBy(i => clubs[i].Id))
            {
                var (num, den) = OddsFor(p[i], c.SeasonPreviewMaxOdds);
                pv.Rows.Add(new PreviewRow { ClubId = clubs[i].Id, Num = num, Den = den });
            }
            return pv;
        }

        /// <summary>Her kulübün ligi en yüksek puanla bitirme olasılığı: puanlar N(mu_i, sigma²), bağımsız. Yamuk kuralıyla sayısal integral (en düşük beklenen − 6σ … en yüksek + 6σ, 1 200 adım);
        /// toplam 1'e ölçeklenir.</summary>
        public static double[] TitleProbabilities(double[] mu, double sigma)
        {
            int n = mu.Length; var p = new double[n];
            if (n == 0) return p;
            const int Steps = 1200;
            double lo = mu.Min() - 6 * sigma, hi = mu.Max() + 6 * sigma, h = (hi - lo) / Steps, norm = 1.0 / (sigma * Math.Sqrt(2 * Math.PI));
            var cdf = new double[n];
            for (int s = 0; s <= Steps; s++)
            {
                double x = lo + s * h, wgt = s == 0 || s == Steps ? 0.5 : 1.0;
                for (int j = 0; j < n; j++) cdf[j] = Phi((x - mu[j]) / sigma);
                for (int i = 0; i < n; i++)
                {
                    double z = (x - mu[i]) / sigma, f = norm * DMath.Exp(-0.5 * z * z);
                    if (f <= 0) continue;
                    double prod = 1.0;
                    for (int j = 0; j < n; j++) if (j != i) prod *= cdf[j];
                    p[i] += wgt * f * prod * h;
                }
            }
            double total = p.Sum();
            if (total > 0) for (int i = 0; i < n; i++) p[i] /= total;
            return p;
        }

        /// <summary>Olasılığın oranı: adil oran (1 − p) / p'ye logaritmik olarak en yakın merdiven basamağı; basamaklar maxOdds-1'i aşmaz.</summary>
        public static (int num, int den) OddsFor(double p, double maxOdds)
        {
            double cap = Math.Max(1.0, maxOdds);
            double fair = p <= 0 ? double.MaxValue : (1 - p) / p;
            if (fair > cap) fair = cap;
            if (fair < 1e-6) fair = 1e-6;
            double lf = DMath.Log(fair), best = double.MaxValue; int bi = 0;
            for (int i = 0; i < Ladder.Length; i++)
            {
                double v = Ladder[i][0] / (double)Ladder[i][1];
                if (v > cap + 1e-9) break;
                double d = Math.Abs(DMath.Log(v) - lf);
                if (d < best) { best = d; bi = i; }
            }
            return (Ladder[bi][0], Ladder[bi][1]);
        }

        /// <summary>Standart normal dağılımın birikimli olasılığı.</summary>
        private static double Phi(double z) => 0.5 * Erfc(-z / Math.Sqrt(2.0));

        /// <summary>Tamamlayıcı hata fonksiyonu (Chebyshev yaklaşımı; bağıl hata her yerde &lt; 1,2 × 10⁻⁷ — kuyruk olasılıkları da doğru).</summary>
        private static double Erfc(double x)
        {
            double z = Math.Abs(x), t = 1.0 / (1.0 + 0.5 * z);
            double r = t * DMath.Exp(-z * z - 1.26551223 + t * (1.00002368 + t * (0.37409196 + t * (0.09678418 + t * (-0.18628806 + t * (0.27886807 + t * (-1.13520398 + t * (1.48851587 + t * (-0.82215223 + t * 0.17087277)))))))));
            return x >= 0 ? r : 2.0 - r;
        }
    }
}
