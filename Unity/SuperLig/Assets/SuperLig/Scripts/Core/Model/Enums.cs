using System.Collections.Generic;
using System.Linq;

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

    /// <summary>
    /// EA'nın 6 ana özeti. TASARIM KARARI (2026-09-12): ekranda GÖSTERİLMEZ — FM gibi yalnızca ham nitelikler görünür.
    /// Formülleri RatingCalculator'da referans olarak duruyor; ileride maç motoru için kendi özet niteliklerimiz tanımlanacak.
    /// </summary>
    public enum MainAttr { PAC, SHO, PAS, DRI, DEF, PHY }

    /// <summary>Ham niteliklerin ekran kodu (3-4 harf) ve İngilizce adı (EA adları). Kaleci nitelikleri Gk ile başlar. Ekran değeri 1–20 (Attributes.Fm).</summary>
    public static class AttrInfo
    {
        public static string Code(Attr a) => a switch
        {
            Attr.Acceleration => "Acc", Attr.SprintSpeed => "Spr",
            Attr.Positioning => "Pos", Attr.Finishing => "Fin", Attr.ShotPower => "ShP", Attr.LongShots => "LSh", Attr.Volleys => "Vol", Attr.Penalties => "Pen",
            Attr.Vision => "Vis", Attr.Crossing => "Cro", Attr.FreeKickAccuracy => "FK", Attr.ShortPassing => "SPa", Attr.LongPassing => "LPa", Attr.Curve => "Cur",
            Attr.Dribbling => "Dri", Attr.Agility => "Agi", Attr.Balance => "Bal", Attr.Reactions => "Rea", Attr.BallControl => "BCt", Attr.Composure => "Com",
            Attr.Interceptions => "Int", Attr.HeadingAccuracy => "Hea", Attr.DefAwareness => "DAw", Attr.StandingTackle => "STa", Attr.SlidingTackle => "SlT",
            Attr.Jumping => "Jum", Attr.Stamina => "Sta", Attr.Strength => "Str", Attr.Aggression => "Agg",
            Attr.GkDiving => "Div", Attr.GkHandling => "Han", Attr.GkKicking => "Kic", Attr.GkPositioning => "GPo", Attr.GkReflexes => "Ref",
            _ => a.ToString()
        };

        /// <summary>Ekran adı — EA'nın İngilizce nitelik adları (oyun dili İngilizce, karar 2026-09-12).</summary>
        public static string Name(Attr a) => a switch
        {
            Attr.Acceleration => "Acceleration", Attr.SprintSpeed => "Sprint Speed",
            Attr.Positioning => "Positioning", Attr.Finishing => "Finishing", Attr.ShotPower => "Shot Power", Attr.LongShots => "Long Shots", Attr.Volleys => "Volleys", Attr.Penalties => "Penalties",
            Attr.Vision => "Vision", Attr.Crossing => "Crossing", Attr.FreeKickAccuracy => "Free Kick Accuracy", Attr.ShortPassing => "Short Passing", Attr.LongPassing => "Long Passing", Attr.Curve => "Curve",
            Attr.Dribbling => "Dribbling", Attr.Agility => "Agility", Attr.Balance => "Balance", Attr.Reactions => "Reactions", Attr.BallControl => "Ball Control", Attr.Composure => "Composure",
            Attr.Interceptions => "Interceptions", Attr.HeadingAccuracy => "Heading Accuracy", Attr.DefAwareness => "Def Awareness", Attr.StandingTackle => "Standing Tackle", Attr.SlidingTackle => "Sliding Tackle",
            Attr.Jumping => "Jumping", Attr.Stamina => "Stamina", Attr.Strength => "Strength", Attr.Aggression => "Aggression",
            Attr.GkDiving => "GK Diving", Attr.GkHandling => "GK Handling", Attr.GkKicking => "GK Kicking", Attr.GkPositioning => "GK Positioning", Attr.GkReflexes => "GK Reflexes",
            _ => a.ToString()
        };

        public static bool IsGoalkeeperAttr(Attr a) => a >= Attr.GkDiving;

        /// <summary>Oyuncu sayfası sütunları (FM'deki Technical / Mental / Physical; kaleciye Technical yerine Goalkeeping).</summary>
        public static readonly (string name, Attr[] attrs)[] Groups =
        {
            ("Technical",   new[] { Attr.Crossing, Attr.Curve, Attr.Dribbling, Attr.Finishing, Attr.FreeKickAccuracy, Attr.HeadingAccuracy, Attr.LongShots, Attr.LongPassing, Attr.Penalties, Attr.ShortPassing, Attr.ShotPower, Attr.Volleys, Attr.BallControl, Attr.StandingTackle, Attr.SlidingTackle }),
            ("Mental",      new[] { Attr.Aggression, Attr.Composure, Attr.DefAwareness, Attr.Interceptions, Attr.Positioning, Attr.Reactions, Attr.Vision }),
            ("Physical",    new[] { Attr.Acceleration, Attr.Agility, Attr.Balance, Attr.Jumping, Attr.SprintSpeed, Attr.Stamina, Attr.Strength }),
            ("Goalkeeping", new[] { Attr.GkDiving, Attr.GkHandling, Attr.GkKicking, Attr.GkPositioning, Attr.GkReflexes, Attr.ShortPassing, Attr.LongPassing }),
        };

    }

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

    public enum Morale { VeryPoor, Poor, Okay, Good, VeryGood, Superb }
    public enum Happiness { Unhappy, Concerned, Satisfied, Happy, VeryHappy }

    public static class PositionFormat
    {
        /// <summary>FM yazımı: RB+CB+LB → "D (RLC)", CDM → "DM", CM → "M (C)", CAM → "AM (C)", RW → "AM (R)", ST/CF → "ST (C)".</summary>
        public static string Fm(Position main, IEnumerable<Position> alts)
        {
            var all = new List<Position> { main }; all.AddRange(alts);
            var fam = new Dictionary<string, HashSet<char>>();
            var order = new List<string>();
            foreach (var p in all)
            {
                string f; char side;
                switch (p)
                {
                    case Position.GK: f = "GK"; side = ' '; break;
                    case Position.RB: f = "D"; side = 'R'; break;
                    case Position.LB: f = "D"; side = 'L'; break;
                    case Position.CB: f = "D"; side = 'C'; break;
                    case Position.CDM: f = "DM"; side = ' '; break;
                    case Position.CM: f = "M"; side = 'C'; break;
                    case Position.RM: f = "M"; side = 'R'; break;
                    case Position.LM: f = "M"; side = 'L'; break;
                    case Position.CAM: f = "AM"; side = 'C'; break;
                    case Position.RW: f = "AM"; side = 'R'; break;
                    case Position.LW: f = "AM"; side = 'L'; break;
                    default: f = "ST"; side = 'C'; break;
                }
                if (!fam.ContainsKey(f)) { fam[f] = new HashSet<char>(); order.Add(f); }
                if (side != ' ') fam[f].Add(side);
            }
            string[] famOrder = { "GK", "D", "DM", "M", "AM", "ST" };
            var parts = new List<string>();
            foreach (var f in famOrder)
            {
                if (!fam.ContainsKey(f)) continue;
                var sides = fam[f];
                string sideStr = string.Concat(new[] { 'R', 'L', 'C' }.Where(sides.Contains));
                parts.Add(sideStr.Length == 0 ? f : $"{f} ({sideStr})");
            }
            return string.Join(", ", parts);
        }
    }
}
