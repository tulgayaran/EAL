using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Taktik stili (FM'deki ön ayarlar gibi): takımın oyun planı. Maç motoru gelince etkileri buradan; şimdilik seçim + aşinalık.</summary>
    public enum TacticStyle { Gegenpress, ControlPossession, WingPlay, CounterAttack, ParkTheBus }

    /// <summary>Mentalite: ne kadar risk, ne kadar ileri.</summary>
    public enum Mentality { VeryDefensive, Defensive, Balanced, Attacking, VeryAttacking }

    /// <summary>Maç talimatları (FM'deki takım talimatları gibi). Topa sahipken: genişlik, tempo, zaman geçirme, çalım, pas uzunluğu, kontra, şut seçimi, orta sıklığı ve türü, kaleci dağıtımı, hücum odağı, korner;
    /// top rakipteyken: müdahale sertliği, savunma hattı, pres, ofsayt tuzağı, markaj, rakip kaleciye baskı, karşı pres.
    /// Beş ya da üç kademe (−2 … +2 / −1 … +1; 0 = stilin varsayılanı). Stil ve mentaliteden türeyen düğmeleri kaydırır ya da kendi düğmesini kurar (MatchRatings.DialsOf). Sıra kayıt ve ağ paketinin sırasıdır: yeni talimat sona eklenir.</summary>
    public enum Instruction { Width, Tempo, TimeWasting, Dribbling, Directness, Tackling, DefensiveLine, Pressing, CounterAttack, Shooting, Crossing, CrossType, GkDistribution, Focus, Corners, OffsideTrap, Marking, PreventGk, CounterPress }

    /// <summary>
    /// Bir taktik: stil + mentalite + diziliş/kadro (Lineup) + aşinalık. Kulübün 3 taktik yuvası vardır (FM gibi); biri etkindir, maçta o oynanır.
    /// Aşinalık 0–100, ÖĞRENİLENDEN türetilir: yuva her stil için ayrı bir öğrenilmiş değer (StyleFam) ve takımın alıştığı mentalite ile dizilişi (TrainedMentality, TrainedFormation) tutar;
    /// görünen aşinalık = seçili stilin öğrenilmiş değeri − (mentalite alışılandan farklıysa 10) − (diziliş alışılandan farklıysa 15). Stil, mentalite ya da diziliş DEĞİŞTİRMEK öğrenileni
    /// silmez: aynı gün geri dönülürse eski değer olduğu gibi döner (eskiden her stil değişimi aşinalığı yarıya indiriyordu — stilleri gezip bakmak bile %0'a götürüyordu). Gün biterken
    /// (DayTick) o günkü mentalite ve diziliş alışılan olur, cezaları öğrenilene işlenir, sonra günlük değişim uygulanır: çalışılan stil artar, diğer stiller −0,25 erir.
    /// </summary>
    public sealed class Tactic
    {
        public TacticStyle Style { get; set; } = TacticStyle.ControlPossession;
        public Mentality Mentality { get; set; } = Mentality.Balanced;
        /// <summary>Stil başına öğrenilmiş aşinalık (0–100; Styles sırası = enum sırası).</summary>
        public double[] StyleFam { get; } = new double[5];
        /// <summary>Takımın alıştığı mentalite ve diziliş (null = henüz alışılan diziliş yok, ceza yok). Gün biterken o günkü değer olur.</summary>
        public Mentality TrainedMentality { get; set; } = Mentality.Balanced;
        public string TrainedFormation { get; set; }
        /// <summary>Seçili stilin öğrenilmiş aşinalığı.</summary>
        public double Learned => StyleFam[(int)Style];
        /// <summary>Görünen aşinalık 0–100: öğrenilen − mentalite cezası − diziliş cezası. Yazmak = takım bugünkü stil / mentalite / dizilişi bu düzeyde biliyor (alışılan = bugünkü).</summary>
        public double Familiarity
        {
            get => Math.Max(0, Math.Min(100, Learned - (Mentality != TrainedMentality ? MentalityChangePenalty : 0) - (TrainedFormation != null && Lineup != null && Lineup.FormationName != TrainedFormation ? FormationChangePenalty : 0)));
            set { StyleFam[(int)Style] = Math.Max(0, Math.Min(100, value)); TrainedMentality = Mentality; TrainedFormation = Lineup?.FormationName; }
        }
        public Lineup Lineup { get; set; }
        /// <summary>Maç talimatları: Instruction sırasıyla kademeler (−2 … +2 ya da −1 … +1). Aşinalığı etkilemez; maç içinde değişince 3–5 dakikada yerleşir.</summary>
        public int[] Instr { get; set; } = new int[InstructionCount];
        public const int InstructionCount = 19;
        public int Get(Instruction i) => Instr[(int)i];
        public void Set(Instruction i, int level) { int r = Range(i); Instr[(int)i] = Math.Max(-r, Math.Min(r, level)); }
        /// <summary>Kademe yarıçapı: beş kademeli talimatta 2, üç kademeli (kontra, orta türü, kaleci dağıtımı, ofsayt tuzağı, rakip kaleciye baskı, karşı pres) 1.</summary>
        public static int Range(Instruction i) => i == Instruction.CounterAttack || i == Instruction.CrossType || i == Instruction.GkDistribution || i == Instruction.OffsideTrap || i == Instruction.PreventGk || i == Instruction.CounterPress ? 1 : 2;
        /// <summary>Bütün kademeleri tek sayıya sıkıştırır (5 tabanı, 19 basamak; komut kaydı ve ağ için): 0 … 5¹⁹ (long).</summary>
        public long PackInstructions() { long v = 0; for (int i = InstructionCount - 1; i >= 0; i--) v = v * 5 + (Instr[i] + 2); return v; }
        public static int[] UnpackInstructions(long packed) { var a = new int[InstructionCount]; for (int i = 0; i < InstructionCount; i++) { a[i] = (int)(packed % 5) - 2; packed /= 5; } return a; }
        public int[] InstrCopy() => (int[])Instr.Clone();
        /// <summary>Ekran sırası: topa sahipken (genişlik … korner), sonra top rakipteyken (müdahale … karşı pres).</summary>
        public static readonly Instruction[] Instructions =
        {
            Instruction.Width, Instruction.Tempo, Instruction.Directness, Instruction.Dribbling, Instruction.TimeWasting, Instruction.CounterAttack, Instruction.Shooting, Instruction.Crossing, Instruction.CrossType, Instruction.Focus, Instruction.GkDistribution, Instruction.Corners,
            Instruction.Pressing, Instruction.CounterPress, Instruction.DefensiveLine, Instruction.Tackling, Instruction.Marking, Instruction.PreventGk,
        };   // OffsideTrap talimatı kaldırıldı: enum yeri ve dizideki indeksi (kayıt / ağ uyumu için) durur, ekranda yoktur, motor hep "Normal" sayar (MatchRatings.DialsOf)
        public static bool InPossession(Instruction i) => !(i == Instruction.Tackling || i == Instruction.DefensiveLine || i == Instruction.Pressing || i == Instruction.OffsideTrap || i == Instruction.Marking || i == Instruction.PreventGk || i == Instruction.CounterPress);
        public static string InstructionLabel(Instruction i) => i switch
        {
            Instruction.Width => "Attacking width", Instruction.Tempo => "Tempo", Instruction.TimeWasting => "Time wasting", Instruction.Dribbling => "Dribbling", Instruction.Directness => "Passing directness",
            Instruction.CounterAttack => "Transition", Instruction.Shooting => "Shooting", Instruction.Crossing => "Crossing", Instruction.CrossType => "Cross type", Instruction.GkDistribution => "GK distribution",
            Instruction.Focus => "Attacking focus", Instruction.Corners => "Corners",
            Instruction.Tackling => "Tackling", Instruction.DefensiveLine => "Defensive line", Instruction.Pressing => "Pressing", Instruction.OffsideTrap => "Offside trap", Instruction.Marking => "Marking",
            Instruction.PreventGk => "Opposition keeper", _ => "After losing the ball"
        };
        /// <summary>Kademe adı (−2 … +2 ya da −1 … +1).</summary>
        public static string LevelLabel(Instruction i, int level)
        {
            int r = Range(i); int k = Math.Max(-r, Math.Min(r, level)) + r;
            string[] a = i switch
            {
                Instruction.Width => new[] { "Very narrow", "Narrow", "Normal", "Wide", "Very wide" },
                Instruction.Tempo => new[] { "Very slow", "Slower", "Normal", "Faster", "Very fast" },
                Instruction.TimeWasting => new[] { "Never", "Rarely", "Normal", "Often", "Very often" },
                Instruction.Dribbling => new[] { "Much less", "Less", "Normal", "More", "Much more" },
                Instruction.Directness => new[] { "Very short", "Shorter", "Normal", "More direct", "Very direct" },
                Instruction.CounterAttack => new[] { "Hold up play", "Normal", "Counter-attack" },
                Instruction.Shooting => new[] { "Work into box", "Fewer long shots", "Normal", "More long shots", "Shoot on sight" },
                Instruction.Crossing => new[] { "Much fewer", "Fewer", "Normal", "More", "Much more" },
                Instruction.CrossType => new[] { "Low", "Mixed", "Floated" },
                Instruction.GkDistribution => new[] { "Short", "Mixed", "Long" },
                Instruction.Focus => new[] { "Left wing", "Both wings", "Mixed", "Through the middle", "Right wing" },
                Instruction.Corners => new[] { "Short", "Near post", "Mixed", "Far post", "Edge of box" },
                Instruction.Tackling => new[] { "Very soft", "Soft", "Normal", "Hard", "Very hard" },
                Instruction.DefensiveLine => new[] { "Very low", "Low", "Normal", "High", "Very high" },
                Instruction.OffsideTrap => new[] { "Drop off", "Normal", "Offside trap" },
                Instruction.Marking => new[] { "Zonal", "Looser", "Normal", "Tighter", "Man-to-man" },
                Instruction.PreventGk => new[] { "Sit off", "Normal", "Prevent short" },
                Instruction.CounterPress => new[] { "Regroup", "Normal", "Counter-press" },
                _ => new[] { "Much less", "Less", "Normal", "More", "Much more" },
            };
            return a[k];
        }

        public string StyleName => StyleLabel(Style);
        public string MentalityName => MentalityLabel(Mentality);
        public string FamiliarityLabel => Familiarity >= 90 ? "Fluid" : Familiarity >= 70 ? "Accomplished" : Familiarity >= 45 ? "Competent" : Familiarity >= 20 ? "Awkward" : "Unfamiliar";

        // Aşinalık dinamiği: etkin taktik her Tactical antrenman seansında +1,5 (iki seans → +3/gün; hafta içi şablonu 3 seans → haftada +3,5 ≈ bir sezonda tam,
        // her gün iki taktik seansı → haftada +14,5 ≈ 7 haftada tam); taktik seansı olmayan gün (maç günü dahil) etkin taktik −0,25, etkin olmayan taktikler ve seçili olmayan stiller her gün −0,25;
        // mentalite alışılandan farklı −10, diziliş farklı −15 (görünen aşinalıktan; gün biterken öğrenilene işlenir). StyleChangeFactor yalnız maç içi stil değişiminde (MatchSim.ApplyTactic).
        public const double SessionGain = 1.5, DecayPerDay = 0.25, StyleChangeFactor = 0.5, MentalityChangePenalty = 10, FormationChangePenalty = 15;

        /// <summary>Günlük değişim: çalışılan taktik (antrenmanda seçilen yuva) ve o gün k taktik seansı → +1,5k; yoksa −0,25.</summary>
        public static double DailyChange(bool trained, int tacticalSessions) => trained && tacticalSessions > 0 ? SessionGain * tacticalSessions : -DecayPerDay;
        /// <summary>Maç gününde oynanan (etkin) taktik: +0,5 (oynamak da öğretir; çalışılmayan etkin taktik maç günü erimez).</summary>
        public const double MatchGain = 0.5;
        /// <summary>Başlangıç aşinalığı (yeni oyun, insan kulübü): %40–50 arası rastgele — sıfırdan başlanmaz, oyuncular stili az çok tanır.</summary>
        public static double InitialFamiliarity(Random rnd) => 40 + rnd.NextDouble() * 10;
        /// <summary>Yeni oyun: seçili stil f, diğer stiller f/2 (stil değiştirince sıfırdan değil yarıdan başlar); alışılan mentalite / diziliş = bugünkü.</summary>
        public void InitFamiliarity(double f)
        {
            Familiarity = f;
            for (int i = 0; i < StyleFam.Length; i++) if (i != (int)Style) StyleFam[i] = Math.Max(0, Math.Min(100, f * StyleChangeFactor));
        }

        public void DayTick(bool trained, int tacticalSessions) => DayTick(trained, tacticalSessions, false);
        public void DayTick(bool trained, int tacticalSessions, bool playedMatch)
        {
            // Alışma: bugünkü mentalite ve diziliş artık alışılan — cezaları öğrenilene işlenir (görünen değer korunur)
            double eff = Familiarity;
            StyleFam[(int)Style] = eff; TrainedMentality = Mentality; if (Lineup != null) TrainedFormation = Lineup.FormationName;
            double d = playedMatch && tacticalSessions == 0 ? MatchGain : DailyChange(trained, tacticalSessions);
            StyleFam[(int)Style] = Math.Max(0, Math.Min(100, eff + d));
            for (int i = 0; i < StyleFam.Length; i++) if (i != (int)Style) StyleFam[i] = Math.Max(0, StyleFam[i] - DecayPerDay);   // seçili olmayan stiller erir
        }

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
}
