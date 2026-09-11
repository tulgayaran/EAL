namespace SuperLig.Core.Model
{
    /// <summary>Mevkiler — EA FC kodları. CAM = AM (FM'deki hücum ortası).</summary>
    public enum Position
    {
        GK, RB, LB, CB, CDM, CM, CAM, RM, LM, RW, LW, ST, CF
    }

    /// <summary>Kulüp güç grubu (Best11 ortalama OVR'a göre). Kura bu gruplardan çekilir.</summary>
    public enum Tier
    {
        Top,    // ÜST  ≥ 80
        Mid,    // ORTA 75–79.9
        Low     // ALT  < 75
    }

    public enum Foot { Right, Left }

    /// <summary>
    /// 29 saha niteliği + 5 kaleci niteliği. Ham veri bunlar; PAC/SHO/… ve OVR bunlardan türetilir.
    /// Gelişim/gerileme bu değerler üzerinde işler.
    /// </summary>
    public enum Attr
    {
        // Hız
        Acceleration, SprintSpeed,
        // Şut
        Positioning, Finishing, ShotPower, LongShots, Volleys, Penalties,
        // Pas
        Vision, Crossing, FreeKickAccuracy, ShortPassing, LongPassing, Curve,
        // Dribbling
        Dribbling, Agility, Balance, Reactions, BallControl, Composure,
        // Defans
        Interceptions, HeadingAccuracy, DefAwareness, StandingTackle, SlidingTackle,
        // Fizik
        Jumping, Stamina, Strength, Aggression,
        // Kaleci
        GkDiving, GkHandling, GkKicking, GkPositioning, GkReflexes
    }

    /// <summary>Ekranda gösterilen 6 ana nitelik (OVR gösterilmez — tasarım kararı).</summary>
    public enum MainAttr { PAC, SHO, PAS, DRI, DEF, PHY }

    public static class PositionExtensions
    {
        public static bool IsGoalkeeper(this Position p) => p == Position.GK;

        /// <summary>Kaba sınıf: kaleci / defans / orta saha / forvet (renk ve sıralama için).</summary>
        public static PositionGroup Group(this Position p) => p switch
        {
            Position.GK => PositionGroup.Goalkeeper,
            Position.RB or Position.LB or Position.CB => PositionGroup.Defender,
            Position.CDM or Position.CM or Position.CAM or Position.RM or Position.LM => PositionGroup.Midfielder,
            _ => PositionGroup.Forward
        };

        public static bool TryParse(string code, out Position p)
        {
            switch ((code ?? "").Trim().ToUpperInvariant())
            {
                case "GK": p = Position.GK; return true;
                case "RB": case "RWB": p = Position.RB; return true;
                case "LB": case "LWB": p = Position.LB; return true;
                case "CB": p = Position.CB; return true;
                case "CDM": p = Position.CDM; return true;
                case "CM": p = Position.CM; return true;
                case "CAM": p = Position.CAM; return true;
                case "RM": p = Position.RM; return true;
                case "LM": p = Position.LM; return true;
                case "RW": p = Position.RW; return true;
                case "LW": p = Position.LW; return true;
                case "ST": p = Position.ST; return true;
                case "CF": p = Position.CF; return true;
                default: p = Position.CM; return false;
            }
        }
    }

    public enum PositionGroup { Goalkeeper, Defender, Midfielder, Forward }
}
