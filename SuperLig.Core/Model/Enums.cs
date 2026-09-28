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
    /// 32 saha niteliği + 10 kaleci niteliği = 42 ham nitelik. KARAR: nitelik seti FM'inkine göre kurulur —
    /// EA'da olup FM'de olmayanlar ALINMADI (Shot Power, Volleys, Curve, Reactions, Interceptions, GK Diving; CSV'de dururlar, oyun okumaz).
    /// Ad değişiklikleri: Heading Accuracy → Heading, Def Awareness → Marking; Standing + Sliding Tackle → tek Tackling (ortalama).
    /// 6 kaleci niteliği FM'den alındı ve EA verisinden ÜRETİLİR (yalnızca kalecilerde; bkz. GkAttributeGenerator): Aerial Reach, Communication,
    /// Eccentricity, One on Ones, Punching, Throwing (Rushing Out alınmadı; Command of Area ≈ GK Positioning).
    /// FM'in Mental bloğunda olup EA'da olmayan 9 nitelik YER TUTUCU olarak eklendi (şimdilik herkeste 1; üretim yöntemi belirlenecek):
    /// Anticipation, Bravery, Concentration, Decisions, Determination, Flair, Leadership, Teamwork, Work Rate. OVR'a girmezler.
    /// OVR bunlardan türetilir; gelişim/gerileme bu değerler üzerinde işler.
    /// </summary>
    public enum Attr
    {
        // Hız
        Acceleration, SprintSpeed,
        // Şut
        Positioning, Finishing, LongShots, Penalties,
        // Pas
        Vision, Crossing, FreeKickAccuracy, ShortPassing, LongPassing,
        // Dribbling
        Dribbling, Agility, Balance, BallControl, Composure,
        // Defans
        Heading, Marking, Tackling,
        // Fizik
        Jumping, Stamina, Strength, Aggression,
        // Mental — FM23 birleştirmesinden (csv-fm); sütun yoksa yer tutucu 1
        Anticipation, Bravery, Concentration, Decisions, Determination, Flair, Leadership, Teamwork, WorkRate,
        // Kaleci — EA'dan
        GkHandling, GkKicking, GkPositioning, GkReflexes,
        // Kaleci — FM'den, üretilir (saha oyuncusunda 0)
        GkAerialReach, GkCommunication, GkEccentricity, GkOneOnOnes, GkPunching, GkThrowing
    }

    /// <summary>Ham niteliklerin ekran kodu (3-4 harf) ve İngilizce adı (EA adları). Kaleci nitelikleri Gk ile başlar. Ekran değeri 1–20 (Attributes.Fm).</summary>
    public static class AttrInfo
    {
        public static string Code(Attr a) => a switch
        {
            Attr.Acceleration => "Acc", Attr.SprintSpeed => "Spr",
            Attr.Positioning => "Pos", Attr.Finishing => "Fin", Attr.LongShots => "LSh", Attr.Penalties => "Pen",
            Attr.Vision => "Vis", Attr.Crossing => "Cro", Attr.FreeKickAccuracy => "FK", Attr.ShortPassing => "SPa", Attr.LongPassing => "LPa",
            Attr.Dribbling => "Dri", Attr.Agility => "Agi", Attr.Balance => "Bal", Attr.BallControl => "BCt", Attr.Composure => "Com",
            Attr.Heading => "Hea", Attr.Marking => "Mar", Attr.Tackling => "Tck",
            Attr.Jumping => "Jum", Attr.Stamina => "Sta", Attr.Strength => "Str", Attr.Aggression => "Agg",
            Attr.Anticipation => "Ant", Attr.Bravery => "Bra", Attr.Concentration => "Cnt", Attr.Decisions => "Dec", Attr.Determination => "Det",
            Attr.Flair => "Fla", Attr.Leadership => "Ldr", Attr.Teamwork => "Tea", Attr.WorkRate => "Wor",
            Attr.GkHandling => "Han", Attr.GkKicking => "Kic", Attr.GkPositioning => "GPo", Attr.GkReflexes => "Ref",
            Attr.GkAerialReach => "Aer", Attr.GkCommunication => "Cmn", Attr.GkEccentricity => "Ecc", Attr.GkOneOnOnes => "1v1", Attr.GkPunching => "Pun", Attr.GkThrowing => "Thr",
            _ => a.ToString()
        };

        /// <summary>Ekran adı — EA'nın İngilizce nitelik adları; FM'den alınan kaleci ekleri FM adıyla (oyun dili İngilizce).</summary>
        public static string Name(Attr a) => a switch
        {
            Attr.Acceleration => "Acceleration", Attr.SprintSpeed => "Sprint Speed",
            Attr.Positioning => "Positioning", Attr.Finishing => "Finishing", Attr.LongShots => "Long Shots", Attr.Penalties => "Penalties",
            Attr.Vision => "Vision", Attr.Crossing => "Crossing", Attr.FreeKickAccuracy => "Free Kick Accuracy", Attr.ShortPassing => "Short Passing", Attr.LongPassing => "Long Passing",
            Attr.Dribbling => "Dribbling", Attr.Agility => "Agility", Attr.Balance => "Balance", Attr.BallControl => "Ball Control", Attr.Composure => "Composure",
            Attr.Heading => "Heading", Attr.Marking => "Marking", Attr.Tackling => "Tackling",
            Attr.Jumping => "Jumping", Attr.Stamina => "Stamina", Attr.Strength => "Strength", Attr.Aggression => "Aggression",
            Attr.Anticipation => "Anticipation", Attr.Bravery => "Bravery", Attr.Concentration => "Concentration", Attr.Decisions => "Decisions",
            Attr.Determination => "Determination", Attr.Flair => "Flair", Attr.Leadership => "Leadership", Attr.Teamwork => "Teamwork", Attr.WorkRate => "Work Rate",
            Attr.GkHandling => "GK Handling", Attr.GkKicking => "GK Kicking", Attr.GkPositioning => "GK Positioning", Attr.GkReflexes => "GK Reflexes",
            Attr.GkAerialReach => "Aerial Reach", Attr.GkCommunication => "Communication", Attr.GkEccentricity => "Eccentricity",
            Attr.GkOneOnOnes => "One on Ones", Attr.GkPunching => "Punching", Attr.GkThrowing => "Throwing",
            _ => a.ToString()
        };

        public static bool IsGoalkeeperAttr(Attr a) => a >= Attr.GkHandling;

        /// <summary>FM'den alınıp EA verisinden üretilen kaleci nitelikleri (CSV'de yoksa GkAttributeGenerator üretir; saha oyuncusunda 0).</summary>
        public static bool IsGeneratedGkAttr(Attr a) => a >= Attr.GkAerialReach;

        /// <summary>FM'in EA'da olmayan Mental nitelikleri — FM23 birleştirmesi (csv-fm) gerçek değer yazar (eşleşenlerde FM, eşleşmeyenlerde regresyon); CSV'de sütun yoksa herkeste 1.</summary>
        public static readonly Attr[] Placeholder =
        {
            Attr.Anticipation, Attr.Bravery, Attr.Concentration, Attr.Decisions, Attr.Determination, Attr.Flair, Attr.Leadership, Attr.Teamwork, Attr.WorkRate
        };
        public static bool IsPlaceholderAttr(Attr a) => a >= Attr.Anticipation && a <= Attr.WorkRate;
        public const int PlaceholderValue = 1;

        /// <summary>Kaleci bloğundaki tek "Passing" satırı için: Short + Long Passing ortalaması (1–99). Kalecide iki pas niteliği ayrı tutulur, ekranda tek gösterilir.</summary>
        public static int GkPassing(Attributes at) => (at[Attr.ShortPassing] + at[Attr.LongPassing] + 1) / 2;

        /// <summary>
        /// Oyuncu sayfası sütunları (FM'deki Technical / Mental / Physical; kaleciye Technical yerine Goalkeeping).
        /// Goalkeeping bloğuna ekran ayrıca tek bir "Passing" satırı ekler (GkPassing) — Short/Long Passing kalecide ayrı gösterilmez.
        /// </summary>
        public static readonly (string name, Attr[] attrs)[] Groups =
        {
            ("Technical",   new[] { Attr.Crossing, Attr.Dribbling, Attr.Finishing, Attr.FreeKickAccuracy, Attr.Heading, Attr.LongShots, Attr.LongPassing, Attr.Marking, Attr.Penalties, Attr.ShortPassing, Attr.Tackling, Attr.BallControl }),
            ("Mental",      new[] { Attr.Aggression, Attr.Anticipation, Attr.Bravery, Attr.Composure, Attr.Concentration, Attr.Decisions, Attr.Determination, Attr.Flair, Attr.Leadership, Attr.Positioning, Attr.Teamwork, Attr.Vision, Attr.WorkRate }),
            ("Physical",    new[] { Attr.Acceleration, Attr.Agility, Attr.Balance, Attr.Jumping, Attr.SprintSpeed, Attr.Stamina, Attr.Strength }),
            ("Goalkeeping", new[] { Attr.GkAerialReach, Attr.GkCommunication, Attr.GkEccentricity, Attr.GkHandling, Attr.GkKicking, Attr.GkOneOnOnes, Attr.GkPositioning, Attr.GkPunching, Attr.GkReflexes, Attr.GkThrowing }),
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
