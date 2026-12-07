using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Niteliklerden mevkiye göre OVR'ı hesaplar. Nitelikler FM ölçeğinde (ekranda 1–20; iç saklama 1–99), ağırlıklar FM'in mevki başına
    /// "anahtar nitelikleri"ne göre — mental nitelikler (Anticipation, Decisions, Composure…) dahil (toplam 100, mevki başına).
    /// OVR ölçeği 0–99'da tutulur ki bant eşikleri, yıldız, değer ve maaş modeli, kura grupları anlamını korusun: ham ağırlıklı ortalama (1–99)
    /// GameConfig'teki kalibrasyon tablosuyla OVR'a çevrilir. Tablo kantil eşlemedir: oyuncuların ham puan dağılımı → FM'in CA'sından çıkan hedef OVR'ın
    /// (GameConfig.OvrCaBase + OvrCaSlope × CA) dağılımı; konsolun oyun-verisi komutu üretir (tasarım §4.1).
    /// TASARIM KARARI: OVR ekranda gösterilmez (FM gibi yalnızca ham nitelikler görünür); arka planda kullanılır: grup kurası, U21 dengesi, AI kararları, piyasa değeri.
    /// </summary>
    public static class RatingCalculator
    {
        // ---- OVR: mevkiye göre ağırlıklar (toplam 100) — FM'in mevki başına anahtar nitelikleri (tasarım Ek A) ----
        private static readonly Dictionary<Position, (Attr a, double w)[]> OvrWeights = new Dictionary<Position, (Attr, double)[]>
        {
            [Position.GK] = new[] { (Attr.Reflexes, 16.0), (Attr.Handling, 14.0), (Attr.OneOnOnes, 10.0), (Attr.AerialReach, 8.0), (Attr.CommandOfArea, 4.0), (Attr.Positioning, 10.0), (Attr.Kicking, 5.0), (Attr.Communication, 5.0), (Attr.Throwing, 2.0), (Attr.RushingOut, 2.0), (Attr.Agility, 6.0), (Attr.Anticipation, 5.0), (Attr.Concentration, 5.0), (Attr.Decisions, 5.0), (Attr.Composure, 3.0) },
            [Position.CB] = new[] { (Attr.Tackling, 14.0), (Attr.Marking, 8.0), (Attr.Positioning, 8.0), (Attr.Heading, 12.0), (Attr.Anticipation, 8.0), (Attr.Concentration, 8.0), (Attr.Decisions, 7.0), (Attr.Strength, 9.0), (Attr.JumpingReach, 8.0), (Attr.Composure, 4.0), (Attr.Bravery, 4.0), (Attr.Acceleration, 3.0), (Attr.Pace, 4.0), (Attr.Passing, 3.0) },
            [Position.RB] = new[] { (Attr.Tackling, 12.0), (Attr.Marking, 5.0), (Attr.Positioning, 5.0), (Attr.Crossing, 9.0), (Attr.Acceleration, 8.0), (Attr.Pace, 8.0), (Attr.Stamina, 9.0), (Attr.WorkRate, 8.0), (Attr.Anticipation, 6.0), (Attr.Concentration, 5.0), (Attr.Decisions, 5.0), (Attr.Dribbling, 5.0), (Attr.Passing, 6.0), (Attr.Teamwork, 4.0), (Attr.Heading, 3.0), (Attr.Strength, 2.0) },
            [Position.CDM] = new[] { (Attr.Tackling, 10.0), (Attr.Marking, 3.0), (Attr.Positioning, 6.0), (Attr.Anticipation, 9.0), (Attr.Concentration, 4.0), (Attr.Decisions, 9.0), (Attr.Passing, 20.0), (Attr.FirstTouch, 4.0), (Attr.Technique, 3.0), (Attr.Vision, 7.0), (Attr.Stamina, 7.0), (Attr.WorkRate, 7.0), (Attr.Teamwork, 5.0), (Attr.Strength, 4.0), (Attr.Composure, 2.0) },
            [Position.CM] = new[] { (Attr.Passing, 20.0), (Attr.Vision, 10.0), (Attr.Decisions, 10.0), (Attr.FirstTouch, 5.0), (Attr.Technique, 4.0), (Attr.Dribbling, 5.0), (Attr.Anticipation, 6.0), (Attr.Composure, 5.0), (Attr.Stamina, 8.0), (Attr.WorkRate, 8.0), (Attr.Teamwork, 6.0), (Attr.Tackling, 6.0), (Attr.LongShots, 3.0), (Attr.Acceleration, 4.0) },
            [Position.CAM] = new[] { (Attr.Vision, 12.0), (Attr.Passing, 12.0), (Attr.FirstTouch, 5.0), (Attr.Technique, 5.0), (Attr.Dribbling, 11.0), (Attr.Decisions, 9.0), (Attr.Composure, 7.0), (Attr.Flair, 6.0), (Attr.OffTheBall, 8.0), (Attr.Finishing, 7.0), (Attr.LongShots, 5.0), (Attr.Anticipation, 4.0), (Attr.Acceleration, 5.0), (Attr.Agility, 4.0) },
            [Position.RM] = new[] { (Attr.Crossing, 12.0), (Attr.Dribbling, 12.0), (Attr.Acceleration, 9.0), (Attr.Pace, 9.0), (Attr.FirstTouch, 5.0), (Attr.Technique, 4.0), (Attr.Passing, 8.0), (Attr.Stamina, 8.0), (Attr.WorkRate, 6.0), (Attr.OffTheBall, 7.0), (Attr.Decisions, 6.0), (Attr.Vision, 5.0), (Attr.Agility, 5.0), (Attr.Finishing, 4.0) },
            [Position.RW] = new[] { (Attr.Dribbling, 14.0), (Attr.Acceleration, 11.0), (Attr.Pace, 9.0), (Attr.Finishing, 10.0), (Attr.OffTheBall, 9.0), (Attr.FirstTouch, 5.0), (Attr.Technique, 4.0), (Attr.Agility, 6.0), (Attr.Flair, 5.0), (Attr.Crossing, 6.0), (Attr.Passing, 6.0), (Attr.Decisions, 5.0), (Attr.Composure, 5.0), (Attr.Anticipation, 3.0), (Attr.Vision, 2.0) },
            [Position.CF] = new[] { (Attr.Finishing, 12.0), (Attr.OffTheBall, 12.0), (Attr.FirstTouch, 6.0), (Attr.Technique, 6.0), (Attr.Dribbling, 10.0), (Attr.Vision, 8.0), (Attr.Passing, 8.0), (Attr.Composure, 8.0), (Attr.Decisions, 7.0), (Attr.Anticipation, 6.0), (Attr.Flair, 5.0), (Attr.Acceleration, 6.0), (Attr.Agility, 3.0), (Attr.LongShots, 3.0) },
            [Position.ST] = new[] { (Attr.Finishing, 20.0), (Attr.OffTheBall, 14.0), (Attr.Composure, 9.0), (Attr.Anticipation, 8.0), (Attr.Heading, 8.0), (Attr.FirstTouch, 5.0), (Attr.Technique, 3.0), (Attr.Dribbling, 5.0), (Attr.Acceleration, 6.0), (Attr.Pace, 6.0), (Attr.Strength, 6.0), (Attr.Decisions, 5.0), (Attr.JumpingReach, 3.0), (Attr.LongShots, 2.0) },
        };

        static RatingCalculator()
        {
            OvrWeights[Position.LB] = OvrWeights[Position.RB];
            OvrWeights[Position.LM] = OvrWeights[Position.RM];
            OvrWeights[Position.LW] = OvrWeights[Position.RW];
        }

        /// <summary>Bir niteliğin verilen mevkideki OVR ağırlığı (0 = o mevkide kullanılmaz). Oyuncu sayfasında "mevkide kullanılanlar" vurgusu için.</summary>
        public static double WeightOf(Position pos, Attr a)
        {
            foreach (var (x, w) in OvrWeights[pos]) if (x == a) return w;
            return 0;
        }

        public static IEnumerable<(Attr a, double w)> WeightsOf(Position pos) => OvrWeights[pos];

        /// <summary>Ham puan: mevki ağırlıklı ortalama, iç ölçekte (1–99). Kalibrasyon öncesi; oyun-verisi komutu dağılımı bundan kurar.</summary>
        public static double RawScore(Attributes at, Position pos)
        {
            double s = 0;
            foreach (var (a, k) in OvrWeights[pos]) s += at[a] * k;
            return s / 100.0;
        }

        /// <summary>Kalibrasyon: ham puan → OVR (0–99), GameConfig.OvrCalibRaw/OvrCalibOvr parçalı doğrusal tablo; tablo yoksa ham puan olduğu gibi.</summary>
        public static double Calibrate(double raw)
        {
            var c = GameConfig.Current;
            var xs = c.OvrCalibRaw; var ys = c.OvrCalibOvr;
            if (xs == null || ys == null || xs.Length < 2 || ys.Length != xs.Length) return raw;
            if (raw <= xs[0]) return ys[0] + (raw - xs[0]) * Slope(xs, ys, 0);
            for (int i = 1; i < xs.Length; i++)
                if (raw <= xs[i]) { double t = xs[i] > xs[i - 1] ? (raw - xs[i - 1]) / (xs[i] - xs[i - 1]) : 1; return ys[i - 1] + (ys[i] - ys[i - 1]) * t; }
            int n = xs.Length - 1;
            return ys[n] + (raw - xs[n]) * Slope(xs, ys, n - 1);
        }
        private static double Slope(double[] xs, double[] ys, int i) => xs[i + 1] > xs[i] ? (ys[i + 1] - ys[i]) / (xs[i + 1] - xs[i]) : 0;

        /// <summary>Yalnızca niteliklerden hesaplanan ham OVR (kişisel düzeltme yok): kalibre(ham puan).</summary>
        public static int RawOvr(Attributes at, Position pos, bool isGoalkeeper) => OvrOfRaw(RawScore(at, pos), pos, isGoalkeeper);

        /// <summary>Ham puandan (RawScore ölçeği) ham OVR: kalibrasyon + kaleci uyumsuzluğu cezası + yuvarlama. Nitelik aralığının uçlarından OVR hesaplarken de bu kullanılır (Knowledge.CaRange) —
        /// uçlar gerçek değere eşitken sonuç RawOvr ile birebir aynıdır.</summary>
        public static int OvrOfRaw(double raw, Position pos, bool isGoalkeeper)
        {
            double ovr = Calibrate(raw);
            // Kaleci dışı bir mevkiye kaleci yazılırsa (veya tersi) ağır ceza — CanPlay kontrolü UI'da yapılır
            if (pos == Position.GK != isGoalkeeper) ovr -= 25;
            return Attributes.Clamp((int)Math.Round(ovr));
        }

        /// <summary>FM'in yeteneği (CA ya da PA, 1–200) → OVR ölçeği: GameConfig.OvrCaBase + OvrCaSlope × CA, yuvarlanır. Oyuncunun OVR'ı ve potansiyeli yüklenirken bununla belirlenir.</summary>
        public static int OvrFromCa(int ca) => Attributes.Clamp((int)Math.Round(OvrFromCaExact(ca), MidpointRounding.AwayFromZero));
        public static double OvrFromCaExact(double ca) { var c = GameConfig.Current; return c.OvrCaBase + c.OvrCaSlope * ca; }

        /// <summary>Oyun içi OVR = ham OVR + oyuncunun kişisel düzeltmesi (bkz. Player.OvrAdjust: yüklenirken OVR'ı CA'dan çıkan hedefe bağlayan fark).</summary>
        public static int Ovr(Player p, Position pos) => Attributes.Clamp(RawOvr(p.Attributes, pos, p.IsGoalkeeper) + p.OvrAdjust);
    }
}
