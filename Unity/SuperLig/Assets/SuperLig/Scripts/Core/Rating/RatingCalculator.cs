using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Ham niteliklerden mevkiye göre OVR'ı hesaplar (EA FC ağırlıklarına yakın; alınmayan nitelikler — Shot Power, Volleys, Curve,
    /// Reactions, Interceptions, GK Diving — çıkarılıp kalan ağırlıklar oransal büyütüldü, toplam 100).
    /// TASARIM KARARI: OVR ekranda gösterilmez (FM gibi yalnızca ham nitelikler görünür); arka planda kullanılır:
    /// grup kurası, U21 dengesi, AI kararları, piyasa değeri. EA'nın 6 kart özeti (PAC/SHO/…) hesaplanmaz — formülleri tasarım Ek A'da kaynak bilgisi olarak durur.
    /// </summary>
    public static class RatingCalculator
    {
        // ---- OVR: mevkiye göre ağırlıklar (toplam 100) ----
        private static readonly Dictionary<Position, (Attr a, double w)[]> OvrWeights = new Dictionary<Position, (Attr, double)[]>
        {
            [Position.GK] = new[] { (Attr.GkHandling, 31.0), (Attr.GkKicking, 7.0), (Attr.GkPositioning, 31.0), (Attr.GkReflexes, 31.0) },
            [Position.CB] = new[] { (Attr.Heading, 12.0), (Attr.Marking, 17.0), (Attr.Jumping, 4.0), (Attr.Strength, 12.0), (Attr.Aggression, 9.0), (Attr.BallControl, 5.0), (Attr.ShortPassing, 6.0), (Attr.SprintSpeed, 2.0), (Attr.Tackling, 33.0) },
            [Position.RB] = new[] { (Attr.SprintSpeed, 9.0), (Attr.Acceleration, 6.0), (Attr.Crossing, 11.0), (Attr.ShortPassing, 9.0), (Attr.BallControl, 9.0), (Attr.Marking, 10.0), (Attr.Heading, 5.0), (Attr.Stamina, 10.0), (Attr.Tackling, 31.0) },
            [Position.CDM] = new[] { (Attr.Vision, 5.0), (Attr.ShortPassing, 18.0), (Attr.LongPassing, 13.0), (Attr.BallControl, 13.0), (Attr.Marking, 11.0), (Attr.Stamina, 8.0), (Attr.Strength, 5.0), (Attr.Aggression, 6.0), (Attr.LongShots, 6.0), (Attr.Tackling, 15.0) },
            [Position.CM] = new[] { (Attr.Vision, 15.0), (Attr.ShortPassing, 19.0), (Attr.LongPassing, 15.0), (Attr.Dribbling, 8.0), (Attr.BallControl, 16.0), (Attr.Stamina, 7.0), (Attr.Positioning, 7.0), (Attr.LongShots, 5.0), (Attr.Finishing, 2.0), (Attr.Tackling, 6.0) },
            [Position.CAM] = new[] { (Attr.Acceleration, 5.0), (Attr.SprintSpeed, 3.0), (Attr.Positioning, 10.0), (Attr.Finishing, 8.0), (Attr.LongShots, 5.0), (Attr.Vision, 16.0), (Attr.ShortPassing, 18.0), (Attr.LongPassing, 4.0), (Attr.Dribbling, 15.0), (Attr.BallControl, 16.0) },
            [Position.RM] = new[] { (Attr.Acceleration, 8.0), (Attr.SprintSpeed, 7.0), (Attr.Positioning, 9.0), (Attr.Finishing, 7.0), (Attr.LongShots, 6.0), (Attr.Vision, 8.0), (Attr.Crossing, 11.0), (Attr.ShortPassing, 12.0), (Attr.Dribbling, 17.0), (Attr.BallControl, 15.0) },
            [Position.RW] = new[] { (Attr.Acceleration, 8.0), (Attr.SprintSpeed, 7.0), (Attr.Positioning, 10.0), (Attr.Finishing, 12.0), (Attr.LongShots, 5.0), (Attr.Vision, 7.0), (Attr.Crossing, 8.0), (Attr.ShortPassing, 10.0), (Attr.Dribbling, 16.0), (Attr.Agility, 3.0), (Attr.BallControl, 14.0) },
            [Position.CF] = new[] { (Attr.Acceleration, 6.0), (Attr.SprintSpeed, 6.0), (Attr.Positioning, 15.0), (Attr.Finishing, 13.0), (Attr.LongShots, 5.0), (Attr.Vision, 9.0), (Attr.ShortPassing, 11.0), (Attr.Dribbling, 17.0), (Attr.BallControl, 18.0) },
            [Position.ST] = new[] { (Attr.Acceleration, 5.0), (Attr.SprintSpeed, 6.0), (Attr.Positioning, 16.0), (Attr.Finishing, 23.0), (Attr.LongShots, 4.0), (Attr.BallControl, 13.0), (Attr.Dribbling, 9.0), (Attr.Heading, 12.0), (Attr.Strength, 6.0), (Attr.Composure, 6.0) },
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

        /// <summary>Yalnızca niteliklerden hesaplanan ham OVR (kişisel düzeltme yok).</summary>
        public static int RawOvr(Attributes at, Position pos, bool isGoalkeeper)
        {
            double raw = WeightedD(at, OvrWeights[pos]) / 100.0;
            // Kaleci dışı bir mevkiye kaleci yazılırsa (veya tersi) ağır ceza — CanPlay kontrolü UI'da yapılır
            if (pos == Position.GK != isGoalkeeper) raw -= 25;
            return Attributes.Clamp((int)Math.Round(raw));
        }

        /// <summary>Oyun içi OVR = ham OVR + oyuncunun kişisel düzeltmesi (bkz. Player.OvrAdjust).</summary>
        public static int Ovr(Player p, Position pos) => Attributes.Clamp(RawOvr(p.Attributes, pos, p.IsGoalkeeper) + p.OvrAdjust);

        private static int Weighted(Attributes at, (Attr a, double w)[] w) => (int)Math.Round(WeightedD(at, w));

        private static double WeightedD(Attributes at, (Attr a, double w)[] w)
        {
            double s = 0;
            foreach (var (a, k) in w) s += at[a] * k;
            return s;
        }
    }
}
