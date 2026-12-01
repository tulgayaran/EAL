using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>Mevkiler (oyunun kodları). FM'in mevkileriyle karşılığı: GK = GK · RB = D (R) ve WB (R) · LB = D (L) ve WB (L) · CB = D (C) · CDM = DM · CM = M (C) · CAM = AM (C) ·
    /// RM = M (R) · LM = M (L) · RW = AM (R) · LW = AM (L) · ST = ST (C); CF ayrı mevki değildir (ST ile bir).</summary>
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
    /// OYUNCU NİTELİKLERİ — FM'in nitelik seti (karar; tasarım §3.4): 47 görünür nitelik — Technical 14, Mental 14, Physical 8, Goalkeeping 11.
    /// Kaynak FM27 verisidir (Data/Oyun; tasarım §3.10); değerler FM'in ham ölçeğinden gelir (bkz. Attributes). Sıra FM'in ekran sırasıdır: grup içinde alfabetik.
    /// 47 niteliğin hepsi her oyuncuda doludur (FM'deki gibi: saha oyuncusunun kaleci nitelikleri ve kalecinin teknik nitelikleri de vardır, düşük sayılardır).
    /// OVR bunlardan türetilir (Rating.RatingCalculator); gelişim ve gerileme bu değerler üzerinde işler (Sim.Development).
    /// Gizli nitelikler ve kişilik ayrı durur (Model.HiddenAttr).
    /// </summary>
    public enum Attr
    {
        // Technical (14)
        Corners, Crossing, Dribbling, Finishing, FirstTouch, FreeKickTaking, Heading, LongShots, LongThrows, Marking, Passing, PenaltyTaking, Tackling, Technique,
        // Mental (14)
        Aggression, Anticipation, Bravery, Composure, Concentration, Decisions, Determination, Flair, Leadership, OffTheBall, Positioning, Teamwork, Vision, WorkRate,
        // Physical (8)
        Acceleration, Agility, Balance, JumpingReach, NaturalFitness, Pace, Stamina, Strength,
        // Goalkeeping (11)
        AerialReach, CommandOfArea, Communication, Eccentricity, Handling, Kicking, OneOnOnes, Punching, Reflexes, RushingOut, Throwing
    }

    /// <summary>Niteliklerin ekran kodu (FM'in üç harfli kısaltmaları) ve adı (FM'in İngilizce adları; oyun verisinin sütun adları da bunlardır). Ekran değeri 1–20 (Attributes.Fm).</summary>
    public static class AttrInfo
    {
        public static string Code(Attr a) => a switch
        {
            Attr.Corners => "Cor", Attr.Crossing => "Cro", Attr.Dribbling => "Dri", Attr.Finishing => "Fin", Attr.FirstTouch => "Fir", Attr.FreeKickTaking => "Fre", Attr.Heading => "Hea",
            Attr.LongShots => "Lon", Attr.LongThrows => "LTh", Attr.Marking => "Mar", Attr.Passing => "Pas", Attr.PenaltyTaking => "Pen", Attr.Tackling => "Tck", Attr.Technique => "Tec",
            Attr.Aggression => "Agg", Attr.Anticipation => "Ant", Attr.Bravery => "Bra", Attr.Composure => "Cmp", Attr.Concentration => "Cnt", Attr.Decisions => "Dec", Attr.Determination => "Det",
            Attr.Flair => "Fla", Attr.Leadership => "Ldr", Attr.OffTheBall => "OtB", Attr.Positioning => "Pos", Attr.Teamwork => "Tea", Attr.Vision => "Vis", Attr.WorkRate => "Wor",
            Attr.Acceleration => "Acc", Attr.Agility => "Agi", Attr.Balance => "Bal", Attr.JumpingReach => "Jum", Attr.NaturalFitness => "Nat", Attr.Pace => "Pac", Attr.Stamina => "Sta", Attr.Strength => "Str",
            Attr.AerialReach => "Aer", Attr.CommandOfArea => "Cmd", Attr.Communication => "Com", Attr.Eccentricity => "Ecc", Attr.Handling => "Han", Attr.Kicking => "Kic", Attr.OneOnOnes => "1v1",
            Attr.Punching => "Pun", Attr.Reflexes => "Ref", Attr.RushingOut => "TRO", Attr.Throwing => "Thr",
            _ => a.ToString()
        };

        /// <summary>Ekran adı — FM'in İngilizce nitelik adları (oyun dili İngilizce). Oyun verisinin (Data/Oyun) sütun adlarıyla aynıdır.</summary>
        public static string Name(Attr a) => a switch
        {
            Attr.Corners => "Corners", Attr.Crossing => "Crossing", Attr.Dribbling => "Dribbling", Attr.Finishing => "Finishing", Attr.FirstTouch => "First Touch", Attr.FreeKickTaking => "Free Kick Taking",
            Attr.Heading => "Heading", Attr.LongShots => "Long Shots", Attr.LongThrows => "Long Throws", Attr.Marking => "Marking", Attr.Passing => "Passing", Attr.PenaltyTaking => "Penalty Taking",
            Attr.Tackling => "Tackling", Attr.Technique => "Technique",
            Attr.Aggression => "Aggression", Attr.Anticipation => "Anticipation", Attr.Bravery => "Bravery", Attr.Composure => "Composure", Attr.Concentration => "Concentration", Attr.Decisions => "Decisions",
            Attr.Determination => "Determination", Attr.Flair => "Flair", Attr.Leadership => "Leadership", Attr.OffTheBall => "Off the Ball", Attr.Positioning => "Positioning", Attr.Teamwork => "Teamwork",
            Attr.Vision => "Vision", Attr.WorkRate => "Work Rate",
            Attr.Acceleration => "Acceleration", Attr.Agility => "Agility", Attr.Balance => "Balance", Attr.JumpingReach => "Jumping Reach", Attr.NaturalFitness => "Natural Fitness", Attr.Pace => "Pace",
            Attr.Stamina => "Stamina", Attr.Strength => "Strength",
            Attr.AerialReach => "Aerial Reach", Attr.CommandOfArea => "Command of Area", Attr.Communication => "Communication", Attr.Eccentricity => "Eccentricity", Attr.Handling => "Handling",
            Attr.Kicking => "Kicking", Attr.OneOnOnes => "One on Ones", Attr.Punching => "Punching", Attr.Reflexes => "Reflexes", Attr.RushingOut => "Rushing Out", Attr.Throwing => "Throwing",
            _ => a.ToString()
        };

        public static bool IsGoalkeeperAttr(Attr a) => a >= Attr.AerialReach;

        /// <summary>
        /// Oyuncu sayfası sütunları (FM'deki Technical / Mental / Physical; kaleciye Technical yerine Goalkeeping).
        /// Kalecinin Goalkeeping sütununa ekran, FM'deki gibi, First Touch ve Passing'i de ekler (<see cref="GkExtra"/>).
        /// </summary>
        public static readonly (string name, Attr[] attrs)[] Groups =
        {
            ("Technical",   new[] { Attr.Corners, Attr.Crossing, Attr.Dribbling, Attr.Finishing, Attr.FirstTouch, Attr.FreeKickTaking, Attr.Heading, Attr.LongShots, Attr.LongThrows, Attr.Marking, Attr.Passing, Attr.PenaltyTaking, Attr.Tackling, Attr.Technique }),
            ("Mental",      new[] { Attr.Aggression, Attr.Anticipation, Attr.Bravery, Attr.Composure, Attr.Concentration, Attr.Decisions, Attr.Determination, Attr.Flair, Attr.Leadership, Attr.OffTheBall, Attr.Positioning, Attr.Teamwork, Attr.Vision, Attr.WorkRate }),
            ("Physical",    new[] { Attr.Acceleration, Attr.Agility, Attr.Balance, Attr.JumpingReach, Attr.NaturalFitness, Attr.Pace, Attr.Stamina, Attr.Strength }),
            ("Goalkeeping", new[] { Attr.AerialReach, Attr.CommandOfArea, Attr.Communication, Attr.Eccentricity, Attr.Handling, Attr.Kicking, Attr.OneOnOnes, Attr.Punching, Attr.Reflexes, Attr.RushingOut, Attr.Throwing }),
        };

        /// <summary>Kalecinin Goalkeeping sütununda ayrıca gösterilen teknik nitelikler (FM'in kaleci profili).</summary>
        public static readonly Attr[] GkExtra = { Attr.FirstTouch, Attr.Passing };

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
        /// <summary>FM'in uzun adı: CAM → "Attacking Midfielder (Centre)", RB → "Defender (Right)", CDM → "Defensive Midfielder", ST/CF → "Striker (Centre)".</summary>
        public static string LongName(Position p) => p switch
        {
            Position.GK => "Goalkeeper", Position.CB => "Defender (Centre)", Position.RB => "Defender (Right)", Position.LB => "Defender (Left)",
            Position.CDM => "Defensive Midfielder", Position.CM => "Midfielder (Centre)", Position.RM => "Midfielder (Right)", Position.LM => "Midfielder (Left)",
            Position.CAM => "Attacking Midfielder (Centre)", Position.RW => "Attacking Midfielder (Right)", Position.LW => "Attacking Midfielder (Left)",
            _ => "Striker (Centre)"
        };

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
