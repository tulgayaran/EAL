using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Taktik stili (FM'deki ön ayarlar gibi): takımın oyun planı. Maç motoru gelince etkileri buradan; şimdilik seçim + aşinalık.</summary>
    public enum TacticStyle { Gegenpress, ControlPossession, WingPlay, CounterAttack, ParkTheBus }

    /// <summary>Mentalite: ne kadar risk, ne kadar ileri.</summary>
    public enum Mentality { VeryDefensive, Defensive, Balanced, Attacking, VeryAttacking }

    /// <summary>Maç talimatları (FM'deki takım talimatları gibi). Topa sahipken: genişlik, tempo, zaman geçirme, çalım, pas uzunluğu, geçiş, sabır (son üçlük), hücum odağı, pas alımı (ayağa / boşluğa);
    /// top rakipteyken: müdahale sertliği, savunma hattı, pres, markaj, karşı pres.
    /// Beş ya da üç kademe (−2 … +2 / −1 … +1; 0 = stilin varsayılanı). Stil ve mentaliteden türeyen düğmeleri kaydırır ya da kendi düğmesini kurar (MatchRatings.DialsOf). Sıra kayıt ve ağ paketinin sırasıdır: yeni talimat sona eklenir.</summary>
    public enum Instruction { Width, Tempo, TimeWasting, Dribbling, Directness, Tackling, DefensiveLine, Pressing, CounterAttack, Patience, Focus, Marking, CounterPress, PassReception, LongShots }   // rakip kaleciye baskı (eski 13.) kaldırıldı: eski kayıt ve paket açılırken düşer;   // LongShots (16., Shots from distance) sona eklendi: eski 15 kademelik kayıt ve paket açılırken 16. Balanced (0);   // PassReception (15.) sona eklendi: eski kayıt ve komut paketi 14 kademeyle açılır, 15. Balanced (0) olur; kaldırılanlar eski kayıt ve komut kaydı yüklenirken düşer (SaveGame): kaleci dağıtımı (eski 12.), orta türü (eski 11.), korner (eski 13.), orta sıklığı (eski 10.); Patience eski Shooting'in yeridir (işareti ters: Work ball into box +1)

    // These numbers are saved. A position keeps its job on substitution, the player keeps his own skills.
    public enum PlayerRole
    {
        Default = 0,
        Goalkeeper = 1,
        SweeperKeeper = 2,
        CentralDefender = 3,
        BallPlayingDefender = 4,
        Stopper = 5,
        Cover = 6,
        FullBack = 7,
        WingBack = 8,
        InvertedFullBack = 9,
        Anchor = 10,
        HalfBack = 11,
        DeepLyingPlaymaker = 12,
        CentralMidfielder = 13,
        BoxToBox = 14,
        BallWinningMidfielder = 15,
        Mezzala = 16,
        AdvancedPlaymaker = 17,
        AttackingMidfielder = 18,
        ShadowStriker = 19,
        Winger = 20,
        InsideForward = 21,
        InvertedWinger = 22,
        WidePlaymaker = 23,
        AdvancedForward = 24,
        TargetForward = 25,
        FalseNine = 26,
        PressingForward = 27,
        Poacher = 28,
        CompleteForward = 29,
    }

    public enum RoleDuty { Defend, Support, Attack }

    public sealed class RolePlan
    {
        private sealed class Entry
        {
            public readonly string Name, Bands, Duties;
            public readonly Attr A, B, C;
            public Entry(string name, string bands, string duties, Attr a, Attr b, Attr c)
            { Name = name; Bands = bands; Duties = duties; A = a; B = b; C = c; }
        }
        private static readonly Entry[] Pool =
        {
            null,
            new Entry("Goalkeeper", "G", "D", Attr.Reflexes, Attr.Handling, Attr.Positioning),
            new Entry("Sweeper Keeper", "G", "DSA", Attr.RushingOut, Attr.Anticipation, Attr.OneOnOnes),
            new Entry("Central Defender", "C", "D", Attr.Marking, Attr.Heading, Attr.Positioning),
            new Entry("Ball Playing Defender", "C", "D", Attr.Passing, Attr.Composure, Attr.Decisions),
            new Entry("Stopper", "C", "D", Attr.Aggression, Attr.Tackling, Attr.Bravery),
            new Entry("Cover", "C", "D", Attr.Anticipation, Attr.Pace, Attr.Positioning),
            new Entry("Full Back", "B", "DSA", Attr.Positioning, Attr.Tackling, Attr.Crossing),
            new Entry("Wing Back", "B", "DSA", Attr.Stamina, Attr.Crossing, Attr.Pace),
            new Entry("Inverted Full Back", "B", "DS", Attr.Decisions, Attr.Passing, Attr.Positioning),
            new Entry("Anchor", "D", "D", Attr.Positioning, Attr.Marking, Attr.Concentration),
            new Entry("Half Back", "D", "D", Attr.Positioning, Attr.Decisions, Attr.Passing),
            new Entry("Deep Lying Playmaker", "DM", "DS", Attr.Vision, Attr.Passing, Attr.Composure),
            new Entry("Central Midfielder", "M", "DSA", Attr.Passing, Attr.Decisions, Attr.Teamwork),
            new Entry("Box to Box", "M", "S", Attr.Stamina, Attr.WorkRate, Attr.OffTheBall),
            new Entry("Ball Winning Midfielder", "DM", "DS", Attr.Tackling, Attr.WorkRate, Attr.Aggression),
            new Entry("Mezzala", "M", "SA", Attr.OffTheBall, Attr.Technique, Attr.Dribbling),
            new Entry("Advanced Playmaker", "A", "SA", Attr.Vision, Attr.Passing, Attr.FirstTouch),
            new Entry("Attacking Midfielder", "A", "SA", Attr.Decisions, Attr.FirstTouch, Attr.OffTheBall),
            new Entry("Shadow Striker", "A", "A", Attr.Anticipation, Attr.OffTheBall, Attr.Finishing),
            new Entry("Winger", "W", "SA", Attr.Crossing, Attr.Pace, Attr.Dribbling),
            new Entry("Inside Forward", "W", "SA", Attr.Finishing, Attr.Dribbling, Attr.OffTheBall),
            new Entry("Inverted Winger", "W", "SA", Attr.Dribbling, Attr.Technique, Attr.Passing),
            new Entry("Wide Playmaker", "W", "SA", Attr.Vision, Attr.Passing, Attr.FirstTouch),
            new Entry("Advanced Forward", "F", "A", Attr.Pace, Attr.OffTheBall, Attr.Finishing),
            new Entry("Target Forward", "F", "SA", Attr.Strength, Attr.Heading, Attr.FirstTouch),
            new Entry("False Nine", "F", "S", Attr.Vision, Attr.FirstTouch, Attr.Passing),
            new Entry("Pressing Forward", "F", "DSA", Attr.WorkRate, Attr.Stamina, Attr.Aggression),
            new Entry("Poacher", "F", "A", Attr.Anticipation, Attr.Finishing, Attr.OffTheBall),
            new Entry("Complete Forward", "F", "SA", Attr.Technique, Attr.Strength, Attr.Decisions),
        };

        // One code per pitch slot. Zero preserves the normal team instructions.
        private readonly int[] codes = new int[Lineup.Pitch.Length];
        public int this[int i] => codes[i];
        public int At(string slot)
        {
            for (int i = 0; i < codes.Length; i++) if (Lineup.Pitch[i].Code == slot) return codes[i];
            return 0;
        }
        public RolePlan Copy()
        {
            var copy = new RolePlan();
            Array.Copy(codes, copy.codes, codes.Length);
            return copy;
        }
        public static int Encode(PlayerRole role, RoleDuty duty) => (int)role * 3 + (int)duty;
        public static PlayerRole Role(int value) => (PlayerRole)(value / 3);
        public static RoleDuty Duty(int value) => value == 0 ? RoleDuty.Support : (RoleDuty)(value % 3);
        private static char Band(PitchSlot s)
        {
            bool side = s.Col == 0 || s.Col == 4;
            return s.IsGk ? 'G' : s.Row == 4 ? side ? 'B' : 'C' : s.Row == 3 ? side ? 'B' : 'D'
                : side ? 'W' : s.Row == 2 ? 'M' : s.Row == 1 ? 'A' : 'F';
        }
        public static bool Accepts(int index, int value)
        {
            if (index < 0 || index >= Lineup.Pitch.Length) return false;
            if (value == 0) return true;
            if (value < 3 || value >= Pool.Length * 3) return false;
            var e = Pool[value / 3];
            return e.Bands.IndexOf(Band(Lineup.Pitch[index])) >= 0 && e.Duties.IndexOf("DSA"[value % 3]) >= 0;
        }
        public bool Set(int index, int value)
        {
            if (!Accepts(index, value)) return false;
            codes[index] = value;
            return true;
        }
        public IEnumerable<int> Selected()
        {
            for (int i = 0; i < codes.Length; i++) if (codes[i] != 0) yield return i;
        }
        public static IEnumerable<int> Choices(int index)
        {
            yield return 0;
            for (int i = 3; i < Pool.Length * 3; i++) if (Accepts(index, i)) yield return i;
        }
        public static string Label(int value) => value == 0 ? "Team default" : Pool[value / 3].Name + " · " + Duty(value);
        private static Attr DutyKey(int value) => Duty(value) == RoleDuty.Defend ? Attr.Positioning :
            Duty(value) == RoleDuty.Attack ? (Role(value) == PlayerRole.SweeperKeeper ? Attr.Decisions : Attr.OffTheBall) : Attr.Teamwork;
        public static string Keys(int value)
        {
            if (value == 0) return "";
            var e = Pool[value / 3];
            return $"{e.A}, {e.B}, {e.C}  ·  {DutyKey(value)}";
        }
        // Evaluation on the player's 1..20 scale. This never changes a rating or an attribute.
        public static double Fit(Player p, int value)
        {
            if (p == null || value == 0) return 0;
            var e = Pool[value / 3]; var a = p.Attributes;
            return (a.Fm(e.A) + a.Fm(e.B) + a.Fm(e.C) + a.Fm(DutyKey(value))) / 4.0;
        }
    }


    /// <summary>
    /// Bir taktik: stil + mentalite + diziliş/kadro (Lineup) + talimatlar. Kulübün 3 taktik yuvası vardır (FM gibi); biri etkindir, maçta o oynanır — yuvalar yalnız HAZIR KOMBİNASYONDUR.
    /// Aşinalık yuvaya değil KULÜBE aittir (TacticFamiliarity — Club.Familiarity): diziliş, stil ve mentalite seçeneklerinin her biri için ayrı bir değer; yuvanın aşinalığı o üç seçeneğin
    /// değerlerinden okunur (TacticFamiliarity.Of). Buradaki Familiarity yalnız MAÇ MOTORUNUN taşıdığı değerdir (MatchTeamInput.Tactic — motor oynanan seçime göre kendisi günceller);
    /// kulübün yuvalarında anlamı yoktur.
    /// </summary>
    public sealed class Tactic
    {
        public TacticStyle Style { get; set; } = TacticStyle.ControlPossession;
        public Mentality Mentality { get; set; } = Mentality.Balanced;
        /// <summary>Maç motorunun taşıdığı birleşik aşinalık (0–100). Kulüp yuvasında kullanılmaz: ekranlar TacticFamiliarity.Of(taktik) okur.</summary>
        public double Familiarity { get; set; } = 100;
        public Lineup Lineup { get; set; }
        /// <summary>Maç talimatları: Instruction sırasıyla kademeler (−2 … +2 ya da −1 … +1). Aşinalığı etkilemez; maç içinde değişince 3–5 dakikada yerleşir.</summary>
        public int[] Instr { get; set; } = new int[InstructionCount];
        public RolePlan Roles { get; set; } = new RolePlan();
        public const int InstructionCount = 15;   // 15: rakip kaleciye baskı kaldırıldı (eski 16 kademelik kayıt ve paketten 13. düşer); 16: uzaktan şut (Shots from distance) sona eklendi (eski 15 kademelik kayıt ve paket açılırken 16. = 0); 15: pas alımı (Pass reception) sona eklendi (eski 14 kademelik kayıt ve paket açılırken 15. = 0); 14: orta sıklığı kaldırıldı (15 kademeden 10. düşer — SaveGame); 15: orta türü ve korner kaldırıldı (17 kademeden 11. ve 13. düşer); 17: kaleci dağıtımı kaldırıldı (18 kademeden 12. düşer); 18: ofsayt tuzağı kaldırıldı (19 kademeden 15. düşer)
        public int Get(Instruction i) => Instr[(int)i];
        public void Set(Instruction i, int level) { int r = Range(i); Instr[(int)i] = Math.Max(-r, Math.Min(r, level)); }
        /// <summary>Kademe yarıçapı: beş kademeli talimatta 2, üç kademeli (geçiş, zaman geçirme, sabır, pas alımı, uzaktan şut, karşı pres, çalım, müdahale) 1.</summary>
        public static int Range(Instruction i) => i == Instruction.CounterAttack || i == Instruction.TimeWasting || i == Instruction.Patience || i == Instruction.PassReception || i == Instruction.LongShots || i == Instruction.CounterPress || i == Instruction.Dribbling || i == Instruction.Tackling ? 1 : 2;
        /// <summary>Kademeyi talimatın yarıçapına kırpar (eski kayıt / komut kaydında beş kademeliyken ±2 yazılmış şut ve orta kademeleri ±1 olur).</summary>
        public static int Clamp(Instruction i, int level) { int r = Range(i); return Math.Max(-r, Math.Min(r, level)); }
        /// <summary>Bütün kademeleri tek sayıya sıkıştırır (5 tabanı, InstructionCount basamak; komut kaydı ve ağ için): 0 … 5¹⁵ (long).</summary>
        public long PackInstructions() { long v = 0; for (int i = InstructionCount - 1; i >= 0; i--) v = v * 5 + (Instr[i] + 2); return v; }
        public static int[] UnpackInstructions(long packed) { var a = new int[InstructionCount]; for (int i = 0; i < InstructionCount; i++) { a[i] = Clamp((Instruction)i, (int)(packed % 5) - 2); packed /= 5; } return a; }
        public int[] InstrCopy() => (int[])Instr.Clone();
        /// <summary>Mentalitenin zaman geçirme talimatı (karar): Balanced ve üstü Never (−1), Defensive Standard (0), Very Defensive More often (+1). Menajer takımında mentalite değişince talimat buna kendiliğinden
        /// ayarlanır (GameSession.TacticMove; yuva kurulunca da) — kilit yok: menajer sonra elle değiştirebilir, seçtiği değer maça öyle gider. Eski kayıtta Standard kalmış talimat yüklenince buna çekilir (kayıt v81).</summary>
        public static int AutoTimeWasting(Mentality m) => m >= Mentality.Balanced ? -1 : m == Mentality.Defensive ? 0 : 1;
        /// <summary>Ekran sırası: topa sahipken (genişlik … hücum odağı), sonra top rakipteyken (pres … markaj).</summary>
        public static readonly Instruction[] Instructions =
        {
            Instruction.Width, Instruction.Tempo, Instruction.Directness, Instruction.Dribbling, Instruction.TimeWasting, Instruction.CounterAttack, Instruction.Patience, Instruction.LongShots, Instruction.PassReception, Instruction.Focus,
            Instruction.Pressing, Instruction.CounterPress, Instruction.DefensiveLine, Instruction.Tackling, Instruction.Marking,
        };
        public static bool InPossession(Instruction i) => !(i == Instruction.Tackling || i == Instruction.DefensiveLine || i == Instruction.Pressing || i == Instruction.Marking || i == Instruction.CounterPress);
        public static string InstructionLabel(Instruction i) => i switch
        {
            Instruction.Width => "Attacking width", Instruction.Tempo => "Tempo", Instruction.TimeWasting => "Time wasting", Instruction.Dribbling => "Dribbling", Instruction.Directness => "Passing directness",
            Instruction.CounterAttack => "Attacking transition", Instruction.Patience => "Patience", Instruction.PassReception => "Pass reception", Instruction.LongShots => "Shots from distance",
            Instruction.Focus => "Attacking focus",
            Instruction.Tackling => "Tackling", Instruction.DefensiveLine => "Defensive line", Instruction.Pressing => "Pressing", Instruction.Marking => "Marking",
            _ => "Defensive transition"
        };
        /// <summary>Kademe adı (−2 … +2 ya da −1 … +1).</summary>
        public static string LevelLabel(Instruction i, int level)
        {
            int r = Range(i); int k = Math.Max(-r, Math.Min(r, level)) + r;
            string[] a = i switch
            {
                Instruction.Width => new[] { "Very narrow", "Narrow", "Normal", "Wide", "Very wide" },
                Instruction.Tempo => new[] { "Much lower", "Lower", "Standard", "Higher", "Much higher" },
                Instruction.TimeWasting => new[] { "Never", "Standard", "More often" },   // Never: hiç zaman geçirmez (eski "Less often")
                Instruction.Dribbling => new[] { "Discourage", "Balanced", "Encourage" },
                Instruction.Directness => new[] { "Much shorter", "Shorter", "Standard", "More direct", "Much more direct" },
                Instruction.CounterAttack => new[] { "Hold shape", "Standard", "Counter-attack" },
                Instruction.Patience => new[] { "Hit early crosses", "Standard", "Work ball into box" },
                Instruction.PassReception => new[] { "Pass to feet", "Balanced", "Pass into space" },
                Instruction.LongShots => new[] { "Discourage", "Balanced", "Encourage" },
                Instruction.Focus => new[] { "Left wing", "Both wings", "Mixed", "Through the middle", "Right wing" },
                Instruction.Tackling => new[] { "Stay on feet", "Standard", "Get stuck in" },
                Instruction.DefensiveLine => new[] { "Much lower", "Lower", "Standard", "Higher", "Much higher" },
                Instruction.Marking => new[] { "Zonal", "Looser", "Normal", "Tighter", "Man-to-man" },
                Instruction.CounterPress => new[] { "Regroup", "Standard", "Counter-press" },
                _ => new[] { "Much less", "Less", "Normal", "More", "Much more" },
            };
            return a[k];
        }

        public string StyleName => StyleLabel(Style);
        public string MentalityName => MentalityLabel(Mentality);
        public static readonly TacticStyle[] Styles = { TacticStyle.Gegenpress, TacticStyle.ControlPossession, TacticStyle.WingPlay, TacticStyle.CounterAttack, TacticStyle.ParkTheBus };
        public static readonly Mentality[] Mentalities = { Mentality.VeryDefensive, Mentality.Defensive, Mentality.Balanced, Mentality.Attacking, Mentality.VeryAttacking };

        public static string StyleLabel(TacticStyle s) => s switch
        {
            TacticStyle.Gegenpress => "Gegenpress", TacticStyle.ControlPossession => "Control Possession", TacticStyle.WingPlay => "Wing Play",
            TacticStyle.CounterAttack => "Counter Attack", _ => "Park the Bus"
        };
        public static string MentalityLabel(Mentality m) => m switch
        {
            Mentality.VeryDefensive => "Very Defensive", Mentality.Defensive => "Defensive", Mentality.Balanced => "Balanced", Mentality.Attacking => "Attacking", _ => "Very Attacking"
        };
        public static bool TryParseStyle(string label, out TacticStyle s)
        {
            foreach (var x in Styles) if (string.Equals(StyleLabel(x), label, StringComparison.OrdinalIgnoreCase) || string.Equals(x.ToString(), label, StringComparison.OrdinalIgnoreCase)) { s = x; return true; }
            s = default; return false;
        }
        public static bool TryParseMentality(string label, out Mentality m)
        {
            foreach (var x in Mentalities) if (string.Equals(MentalityLabel(x), label, StringComparison.OrdinalIgnoreCase) || string.Equals(x.ToString(), label, StringComparison.OrdinalIgnoreCase)) { m = x; return true; }
            m = default; return false;
        }
    }

    /// <summary>Aşinalığın üç alanı.</summary>
    public enum FamArea { Formation, Style, Mentality }

    /// <summary>Kulübün KAYDETTİĞİ özel diziliş (karar): menajerin sahada kurduğu, hazır dizilişlerden olmayan şekil — adı (menajer verir), 11 yeri (Lineup.Pitch sırasıyla) ve yerlerin maskesi
    /// (Lineup.MaskOf). Diziliş alanındaki dizini hazır dizilişlerden sonra gelir: Lineup.Formations.Length + kayıt sırası. Yalnız o kulübündür.</summary>
    public sealed class CustomFormation
    {
        public string Name = ""; public string[] Slots = Array.Empty<string>(); public int Mask;
    }

    /// <summary>
    /// KULÜBÜN TAKTİK AŞİNALIĞI (karar — eskiden yuva başınaydı: aynı stil üç yuvada üç ayrı değerdi, hangi yuvanın "çalışılan" / "etkin" olduğu kazancı belirliyordu). Üç alan, her alanda seçenek başına
    /// bir değer (0–100): DİZİLİŞ (hazır dizilişler — Lineup.Formations sırası), STİL (TacticStyle), MENTALİTE (Mentality). Yuvaların (1-2-3) aşinalıkla ilgisi yoktur: bir taktiğin aşinalığı
    /// seçili üç seçeneğin BİRLEŞİK puanıdır — diziliş %40 + stil %40 + mentalite %20 (GameConfig.FamWeights).
    /// KAZANÇ: (1) MAÇ — oynanan seçenekler, oynandıkları süreyle orantılı (AddMatch: alan başına GameConfig.FamMatchGain, maçın süresine bölünür; hazır dizilişlerin dışında oynanan süre diziliş
    /// alanında boş kalır). (2) ANTRENMAN — günü gelen Tactical seansında seçili diziliş, stil ve mentalite (GameSession: seans başına GameConfig.FamSessionGain, × antrenör).
    /// DÜŞME: o gün çalışılmayan ve maçta oynanmayan her seçenek GameConfig.FamDecayPerDay kadar (EndDay) — tabanının altına inmez. TABAN: yeni oyunda her değer GameConfig.FamStart aralığından
    /// (40–45) ayrı ayrı çekilir (Init) ve o değerin tabanıdır. Kurulmamış tablo (eski kayıt; konsol yaması `kayit-yama` kurar): her şey 100 sayılır, kazanç / düşme işlemez.
    /// ÖZEL DİZİLİŞ: hazır dizilişlerin dışındaki şekil kayıtsızken diziliş payı sabit 40'tır ve kazanmaz; menajer kaydedince (Customs) kendi değeriyle hazır diziliş gibi işler.
    /// </summary>
    public sealed class TacticFamiliarity
    {
        // Club practice belongs to the player and job, never to his replacement.
        internal readonly SortedDictionary<long, int> RolePractice = new SortedDictionary<long, int>();
        internal void Rehearse(int id, int code, int sessions)
        {
            if (code == 0 || sessions <= 0) return;
            long key = ((long)id << 8) | (byte)code;
            // The first rehearsals matter most. The ceiling is coordination, never extra skill.
            int n = Practice(id, code);
            for (int j = 0; j < sessions && n < 100; j++) n = Math.Min(100, n + (n < 50 ? 5 : n < 80 ? 3 : 1));
            RolePractice[key] = n;
        }
        public int Practice(int id, int code) => RolePractice.TryGetValue(((long)id << 8) | (byte)code, out var n) ? n : 0;
        /// <summary>Diziliş değerleri: önce hazır dizilişler (Lineup.Formations sırası), sonra kulübün kayıtlı özel dizilişleri (Customs sırası).</summary>
        public double[] Form { get; private set; } = new double[Lineup.Formations.Length];
        public double[] Style { get; } = new double[5];
        public double[] Ment { get; } = new double[5];
        public double[] FormFloor { get; private set; } = new double[Lineup.Formations.Length];
        public double[] StyleFloor { get; } = new double[5];
        public double[] MentFloor { get; } = new double[5];
        // o gün çalışılan / oynanan seçenekler (gün sonunda düşmez; EndDay temizler — gün içinde kalıcı değildir: kayda ve özete girmez)
        private bool[] _formUsed = new bool[Lineup.Formations.Length]; private readonly bool[] _styleUsed = new bool[5], _mentUsed = new bool[5];

        /// <summary>KAYITLI ÖZEL DİZİLİŞLER (karar): hazır dizilişlerin dışındaki şekil aşinalık kazanmaz (diziliş payı sabit 40); menajer Tactics sayfasında REGISTER ile şekle ad verip kulübünün
        /// dizilişlerine ekler — o andan sonra şekil hazır diziliş gibidir: kendi değeri ve tabanı vardır (kayıt anında GameConfig.FamStart aralığından), Tactical çalışmasında seçilir, maçta oynandığı
        /// süreyle kazanır, FORMATION menüsünde durur. En çok GameConfig.FamCustomMax. GameSession.RegisterFormation.</summary>
        public List<CustomFormation> Customs { get; } = new List<CustomFormation>();
        /// <summary>Diziliş seçeneği sayısı: hazır dizilişler + kayıtlı özel dizilişler.</summary>
        public int FormCount => Form.Length;
        public int CountOf(FamArea a) => a == FamArea.Formation ? Form.Length : 5;
        /// <summary>Seçeneğin adı — kulübün kayıtlı özel dizilişleri dâhil (OptionLabel yalnız hazır dizilişleri bilir).</summary>
        public string OptionName(FamArea a, int i) => a == FamArea.Formation && i >= Lineup.Formations.Length && i < Lineup.Formations.Length + Customs.Count ? Customs[i - Lineup.Formations.Length].Name : OptionLabel(a, i);
        /// <summary>Kadronun dizilişi: hazır diziliş (yerler birebir), kulübün kayıtlı özel dizilişi (11 yer birebir) ya da −1 (kayıtsız özel şekil ya da kurulmamış kadro). Şekil dolu + boş yerlerdir (Lineup.ShapeCodes).</summary>
        public int IndexOf(Lineup lu)
        {
            if (lu == null) return -1;
            int p = lu.PresetIndex; if (p >= 0) return p;
            return Customs.Count == 0 || lu.ShapeCount != 11 ? -1 : IndexOfMask(lu.PitchMask);   // şekil: dolu + boş yerler (bir oyuncu eksikken de kayıtlı diziliş tanınır)
        }
        /// <summary>Maskesi verilen kayıtlı özel dizilişin dizini (yoksa −1).</summary>
        public int IndexOfMask(int mask) { for (int i = 0; i < Customs.Count; i++) if (Customs[i].Mask == mask) return Lineup.Formations.Length + i; return -1; }
        /// <summary>Kadronun diziliş adı: hazır dizilişin ya da kayıtlı özel dizilişin adı; kayıtsız şekilde satır sayıları ("4-3-2-1" — Lineup.FormationName).</summary>
        public string FormationLabel(Lineup lu) { if (lu == null) return "–"; int i = IndexOf(lu); return i >= 0 ? OptionName(FamArea.Formation, i) : lu.FormationName; }
        /// <summary>Adı verilen kayıtlı özel dizilişin yerleri (yoksa null; hazır diziliş adları burada aranmaz).</summary>
        public string[] CustomSlots(string name) { if (name != null) foreach (var c in Customs) if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) return c.Slots; return null; }
        /// <summary>Menüler için bütün dizilişler: hazır dizilişler, ardından kulübün kayıtlı özel dizilişleri (ad, yerler).</summary>
        public IEnumerable<(string name, string[] slots)> AllFormations() { foreach (var f in Lineup.Formations) yield return f; foreach (var c in Customs) yield return (c.Name, c.Slots); }
        /// <summary>Özel dizilişi kaydeder: yerler Lineup.Pitch sırasına dizilir, değeri ve tabanı `value` olur; diziliş alanındaki dizinini döndürür.</summary>
        public int AddCustom(string name, IEnumerable<string> slots, double value, double floor)
        {
            var set = new HashSet<string>(slots ?? Array.Empty<string>()); var codes = new List<string>();
            foreach (var ps in Lineup.Pitch) if (set.Contains(ps.Code)) codes.Add(ps.Code);
            Customs.Add(new CustomFormation { Name = name ?? "", Slots = codes.ToArray(), Mask = Lineup.MaskOf(codes) });
            int n = Form.Length;
            var f = Form; var ff = FormFloor; var u = _formUsed;
            Array.Resize(ref f, n + 1); Array.Resize(ref ff, n + 1); Array.Resize(ref u, n + 1);
            Form = f; FormFloor = ff; _formUsed = u; Form[n] = value; FormFloor[n] = floor;
            return n;
        }

        public double[] Values(FamArea a) => a == FamArea.Formation ? Form : a == FamArea.Style ? Style : Ment;
        public double[] Floors(FamArea a) => a == FamArea.Formation ? FormFloor : a == FamArea.Style ? StyleFloor : MentFloor;
        private bool[] Used(FamArea a) => a == FamArea.Formation ? _formUsed : a == FamArea.Style ? _styleUsed : _mentUsed;
        /// <summary>Hazır seçenek sayısı (kulübün kayıtlı özel dizilişleri hariç — onlarla birlikte: CountOf).</summary>
        public static int Count(FamArea a) => a == FamArea.Formation ? Lineup.Formations.Length : 5;
        public static string AreaLabel(FamArea a) => a == FamArea.Formation ? "Formation" : a == FamArea.Style ? "Style" : "Mentality";
        public static string OptionLabel(FamArea a, int i) => i < 0 || i >= Count(a) ? "—" : a == FamArea.Formation ? Lineup.Formations[i].name : a == FamArea.Style ? Tactic.StyleLabel((TacticStyle)i) : Tactic.MentalityLabel((Mentality)i);
        public static readonly FamArea[] Areas = { FamArea.Formation, FamArea.Style, FamArea.Mentality };

        /// <summary>Hazır dizilişin sırası (Lineup.Formations); hazır dizilişlerden biri değilse −1.</summary>
        public static int FormationIndex(string name)
        {
            if (name != null) for (int i = 0; i < Lineup.Formations.Length; i++) if (Lineup.Formations[i].name == name) return i;
            return -1;
        }

        /// <summary>Tablo kurulu mu (en az bir değer var). Kurulmamışsa her şey 100 sayılır.</summary>
        public bool IsSet { get { foreach (var v in Style) if (v > 0) return true; foreach (var v in Form) if (v > 0) return true; foreach (var v in Ment) if (v > 0) return true; return false; } }

        /// <summary>Yeni oyun: bütün seçenekler ayrı ayrı GameConfig.FamStart aralığından (40–45) — bu değerler aynı zamanda tabanlardır.</summary>
        public void Init(Random rnd)
        {
            var r = GameConfig.Current.FamStart; double lo = r != null && r.Length > 0 ? r[0] : 40, hi = r != null && r.Length > 1 ? r[1] : lo;
            foreach (var a in Areas) { var v = Values(a); var f = Floors(a); for (int i = 0; i < v.Length; i++) v[i] = f[i] = lo + rnd.NextDouble() * Math.Max(0, hi - lo); }
        }

        private static double W(int i) { var w = GameConfig.Current.FamWeights; return w != null && i < w.Length ? Math.Max(0, w[i]) : 0; }
        /// <summary>Birleşik aşinalık (0–100): diziliş × w0 + stil × w1 + mentalite × w2, ağırlıklar toplamına bölünür (GameConfig.FamWeights 40 / 40 / 20). form &lt; 0 (hazır dizilişlerin dışında bir şekil —
        /// eksik adam, elle kaydırma): diziliş payı GameConfig.FamUnknownFormation (40). Kurulmamış tablo: 100.</summary>
        public double Combined(int form, TacticStyle s, Mentality m)
        {
            if (!IsSet) return 100;
            double wf = W(0), ws = W(1), wm = W(2), sum = wf + ws + wm; if (sum <= 0) return 100;
            double f = form >= 0 && form < Form.Length ? Form[form] : GameConfig.Current.FamUnknownFormation;
            return Math.Max(0, Math.Min(100, (wf * f + ws * Style[(int)s] + wm * Ment[(int)m]) / sum));
        }
        /// <summary>Taktiğin (yuvanın) aşinalığı: dizilişi, stili ve mentalitesinin birleşik puanı. Kadrosu kurulmamış yuvada diziliş payı bilinmeyen diziliş sayılır.</summary>
        public double Of(Tactic t) => t == null ? 0 : Combined(IndexOf(t.Lineup), t.Style, t.Mentality);

        /// <summary>Kademe adı: 90+ Fluid · 70+ Accomplished · 45+ Competent · 20+ Awkward · altı Unfamiliar.</summary>
        public static string Label(double v) => v >= 90 ? "Fluid" : v >= 70 ? "Accomplished" : v >= 45 ? "Competent" : v >= 20 ? "Awkward" : "Unfamiliar";

        /// <summary>Seçeneğe kazanç (antrenman / maç): 100'ü aşmaz; o gün "kullanıldı" sayılır (gün sonunda düşmez). Kurulmamış tabloda ve geçersiz dizinde işlemez.</summary>
        public void Gain(FamArea a, int i, double amount)
        {
            var v = Values(a); if (i < 0 || i >= v.Length || !IsSet) return;
            Used(a)[i] = true;
            if (amount > 0) v[i] = Math.Min(100, v[i] + amount);
        }

        /// <summary>Maç kazancı (karar): alan başına `gain`, oynanan seçeneklere OYNANDIKLARI SÜREYLE orantılı paylaşılır (seçeneğin saniyesi / maçın saniyesi). Hazır dizilişlerin dışında oynanan süre
        /// diziliş alanında boş kalır (20 dk hazır diziliş + 70 dk başka şekil → diziliş kazancı gain × 20 / 90).</summary>
        public void AddMatch(Matches.TacticUsage u, double gain)
        {
            if (u == null || u.TotalSec <= 0) return;
            for (int i = 0; i < Form.Length && i < u.FormSec.Length; i++) if (u.FormSec[i] > 0) Gain(FamArea.Formation, i, gain * u.FormSec[i] / u.TotalSec);
            for (int i = 0; i < 5; i++) if (u.StyleSec[i] > 0) Gain(FamArea.Style, i, gain * u.StyleSec[i] / u.TotalSec);
            for (int i = 0; i < 5; i++) if (u.MentSec[i] > 0) Gain(FamArea.Mentality, i, gain * u.MentSec[i] / u.TotalSec);
        }

        /// <summary>Gün sonu: o gün çalışılmayan ve oynanmayan her seçenek `decay` kadar düşer (tabanının altına inmez; zaten altındaysa olduğu yerde kalır); "kullanıldı" işaretleri temizlenir.</summary>
        public void EndDay(double decay)
        {
            bool set = IsSet;
            foreach (var a in Areas)
            {
                var v = Values(a); var f = Floors(a); var u = Used(a);
                for (int i = 0; i < v.Length; i++) { if (set && !u[i] && decay > 0 && v[i] > f[i]) v[i] = Math.Max(f[i], v[i] - decay); u[i] = false; }
            }
        }

        /// <summary>Değerlerin kopyası (maç girdisi: motor yalnız okur; gün içi işaretler kopyalanmaz).</summary>
        public TacticFamiliarity Clone()
        {
            var c = new TacticFamiliarity();
            for (int i = 0; i < Customs.Count; i++) c.AddCustom(Customs[i].Name, Customs[i].Slots, 0, 0);   // özel dizilişler (diziler büyür; değerler aşağıda kopyalanır)
            foreach (var a in Areas) { Array.Copy(Values(a), c.Values(a), Values(a).Length); Array.Copy(Floors(a), c.Floors(a), Floors(a).Length); }
            return c;
        }

        /// <summary>Günlük (familiarity log): üç alanın bütün değerleri tek satırda.</summary>
        public string Dump()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var a in Areas)
            {
                sb.Append(AreaLabel(a)).Append(':');
                var v = Values(a); for (int i = 0; i < v.Length; i++) sb.Append(' ').Append(OptionName(a, i)).Append(' ').Append(v[i].ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append("  |  ");
            }
            return sb.ToString().TrimEnd(' ', '|');
        }
    }
}
