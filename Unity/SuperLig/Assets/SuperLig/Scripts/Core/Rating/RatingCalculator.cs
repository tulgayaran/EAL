using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Ham niteliklerden EA'nın 6 ana özetini ve mevkiye göre OVR'ı hesaplar (EA FC ağırlıklarına yakın).
    /// TASARIM KARARI: ne 6 ana özet ne OVR ekranda gösterilir (FM gibi yalnızca ham nitelikler görünür).
    /// OVR arka planda kullanılır: grup kurası, U21 dengesi, AI kararları, piyasa değeri.
    /// 6 ana özet formülleri yalnızca referans (maç motoru için kendi özet niteliklerimizi tanımlayacağız):
    ///   PAC = .45 Acceleration + .55 SprintSpeed
    ///   SHO = .45 Finishing + .20 LongShots + .20 ShotPower + .05 Positioning + .05 Penalties + .05 Volleys
    ///   PAS = .20 Vision + .20 Crossing + .05 FreeKick + .35 ShortPassing + .15 LongPassing + .05 Curve
    ///   DRI = .10 Agility + .05 Balance + .05 Reactions + .30 BallControl + .50 Dribbling
    ///   DEF = .20 Interceptions + .10 Heading + .30 DefAwareness + .30 StandingTackle + .10 SlidingTackle
    ///   PHY = .05 Jumping + .25 Stamina + .50 Strength + .20 Aggression
    /// Ağırlıklar toplamı 100; istenirse ayarlanır.
    /// </summary>
    public static class RatingCalculator
    {
        // ---- 6 ana nitelik (EA FC face stats) ----
        private static readonly (Attr a, double w)[] Pac = { (Attr.Acceleration, .45), (Attr.SprintSpeed, .55) };
        private static readonly (Attr a, double w)[] Sho = { (Attr.Finishing, .45), (Attr.LongShots, .20), (Attr.ShotPower, .20), (Attr.Positioning, .05), (Attr.Penalties, .05), (Attr.Volleys, .05) };
        private static readonly (Attr a, double w)[] Pas = { (Attr.Vision, .20), (Attr.Crossing, .20), (Attr.FreeKickAccuracy, .05), (Attr.ShortPassing, .35), (Attr.LongPassing, .15), (Attr.Curve, .05) };
        private static readonly (Attr a, double w)[] Dri = { (Attr.Agility, .10), (Attr.Balance, .05), (Attr.Reactions, .05), (Attr.BallControl, .30), (Attr.Dribbling, .50) };
        private static readonly (Attr a, double w)[] Def = { (Attr.Interceptions, .20), (Attr.HeadingAccuracy, .10), (Attr.DefAwareness, .30), (Attr.StandingTackle, .30), (Attr.SlidingTackle, .10) };
        private static readonly (Attr a, double w)[] Phy = { (Attr.Jumping, .05), (Attr.Stamina, .25), (Attr.Strength, .50), (Attr.Aggression, .20) };

        public static int Main(Attributes at, MainAttr m)
        {
            var w = m switch
            {
                MainAttr.PAC => Pac, MainAttr.SHO => Sho, MainAttr.PAS => Pas,
                MainAttr.DRI => Dri, MainAttr.DEF => Def, _ => Phy
            };
            return Weighted(at, w);
        }

        /// <summary>Kaleci için ekranda 6 ana nitelik yerine bu 5'i gösteririz: DIV, HAN, KIC, POS, REF (+ SPD).</summary>
        public static int GkMain(Attributes at, int index) => index switch
        {
            0 => at[Attr.GkDiving], 1 => at[Attr.GkHandling], 2 => at[Attr.GkKicking],
            3 => at[Attr.GkPositioning], 4 => at[Attr.GkReflexes],
            _ => (int)Math.Round(at[Attr.Acceleration] * .5 + at[Attr.SprintSpeed] * .5)
        };

        // ---- OVR: mevkiye göre ağırlıklar (toplam 100) ----
        private static readonly Dictionary<Position, (Attr a, double w)[]> OvrWeights = new Dictionary<Position, (Attr, double)[]>
        {
            [Position.GK] = new[] { (Attr.GkDiving, 21.0), (Attr.GkHandling, 21.0), (Attr.GkKicking, 5.0), (Attr.GkPositioning, 21.0), (Attr.GkReflexes, 21.0), (Attr.Reactions, 11.0) },
            [Position.CB] = new[] { (Attr.HeadingAccuracy, 10.0), (Attr.DefAwareness, 14.0), (Attr.StandingTackle, 17.0), (Attr.SlidingTackle, 10.0), (Attr.Interceptions, 13.0), (Attr.Jumping, 3.0), (Attr.Strength, 10.0), (Attr.Aggression, 7.0), (Attr.Reactions, 5.0), (Attr.BallControl, 4.0), (Attr.ShortPassing, 5.0), (Attr.SprintSpeed, 2.0) },
            [Position.RB] = new[] { (Attr.SprintSpeed, 7.0), (Attr.Acceleration, 5.0), (Attr.Crossing, 9.0), (Attr.ShortPassing, 7.0), (Attr.BallControl, 7.0), (Attr.Reactions, 8.0), (Attr.Interceptions, 12.0), (Attr.DefAwareness, 8.0), (Attr.StandingTackle, 11.0), (Attr.SlidingTackle, 14.0), (Attr.HeadingAccuracy, 4.0), (Attr.Stamina, 8.0) },
            [Position.CDM] = new[] { (Attr.Vision, 4.0), (Attr.ShortPassing, 14.0), (Attr.LongPassing, 10.0), (Attr.BallControl, 10.0), (Attr.Reactions, 7.0), (Attr.Interceptions, 14.0), (Attr.DefAwareness, 9.0), (Attr.StandingTackle, 12.0), (Attr.Stamina, 6.0), (Attr.Strength, 4.0), (Attr.Aggression, 5.0), (Attr.LongShots, 5.0) },
            [Position.CM] = new[] { (Attr.Vision, 13.0), (Attr.ShortPassing, 17.0), (Attr.LongPassing, 13.0), (Attr.Dribbling, 7.0), (Attr.Reactions, 8.0), (Attr.BallControl, 14.0), (Attr.Interceptions, 5.0), (Attr.StandingTackle, 5.0), (Attr.Stamina, 6.0), (Attr.Positioning, 6.0), (Attr.LongShots, 4.0), (Attr.Finishing, 2.0) },
            [Position.CAM] = new[] { (Attr.Acceleration, 4.0), (Attr.SprintSpeed, 3.0), (Attr.Positioning, 9.0), (Attr.Finishing, 7.0), (Attr.ShotPower, 5.0), (Attr.LongShots, 4.0), (Attr.Vision, 14.0), (Attr.ShortPassing, 16.0), (Attr.LongPassing, 4.0), (Attr.Dribbling, 13.0), (Attr.Reactions, 7.0), (Attr.BallControl, 14.0) },
            [Position.RM] = new[] { (Attr.Acceleration, 7.0), (Attr.SprintSpeed, 6.0), (Attr.Positioning, 8.0), (Attr.Finishing, 6.0), (Attr.ShotPower, 5.0), (Attr.LongShots, 5.0), (Attr.Vision, 7.0), (Attr.Crossing, 10.0), (Attr.ShortPassing, 11.0), (Attr.Dribbling, 15.0), (Attr.Reactions, 7.0), (Attr.BallControl, 13.0) },
            [Position.RW] = new[] { (Attr.Acceleration, 7.0), (Attr.SprintSpeed, 6.0), (Attr.Positioning, 9.0), (Attr.Finishing, 10.0), (Attr.ShotPower, 6.0), (Attr.LongShots, 4.0), (Attr.Vision, 6.0), (Attr.Crossing, 7.0), (Attr.ShortPassing, 9.0), (Attr.Dribbling, 14.0), (Attr.Agility, 3.0), (Attr.Reactions, 7.0), (Attr.BallControl, 12.0) },
            [Position.CF] = new[] { (Attr.Acceleration, 5.0), (Attr.SprintSpeed, 5.0), (Attr.Positioning, 13.0), (Attr.Finishing, 11.0), (Attr.ShotPower, 5.0), (Attr.LongShots, 4.0), (Attr.Volleys, 2.0), (Attr.Vision, 8.0), (Attr.ShortPassing, 9.0), (Attr.Dribbling, 14.0), (Attr.BallControl, 15.0), (Attr.Reactions, 9.0) },
            [Position.ST] = new[] { (Attr.Acceleration, 4.0), (Attr.SprintSpeed, 5.0), (Attr.Positioning, 13.0), (Attr.Finishing, 18.0), (Attr.ShotPower, 10.0), (Attr.LongShots, 3.0), (Attr.Volleys, 2.0), (Attr.Reactions, 8.0), (Attr.BallControl, 10.0), (Attr.Dribbling, 7.0), (Attr.HeadingAccuracy, 10.0), (Attr.Strength, 5.0), (Attr.Composure, 5.0) },
        };

        static RatingCalculator()
        {
            OvrWeights[Position.LB] = OvrWeights[Position.RB];
            OvrWeights[Position.LM] = OvrWeights[Position.RM];
            OvrWeights[Position.LW] = OvrWeights[Position.RW];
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
