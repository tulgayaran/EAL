using System;
using System.Linq;

namespace SuperLig.Core.Sim
{
    /// <summary>Antrenman alanları: haftalık planın dilimleri (yüzde, toplam 100). Tactic1–3 kulübün üç taktik yuvasıdır (aşinalık o dilimle büyür).</summary>
    public enum TrainingArea { Attacking, Possession, Defending, Physical, Technical, SetPieces, Recovery, Tactic1, Tactic2, Tactic3 }

    /// <summary>Yoğunluk: hafif (gelişim ×0,75; kondisyon korunur, sakatlık azalır), normal, yoğun (×1,25; kondisyon düşer, sakatlık riski artar).</summary>
    public enum TrainingIntensity { Light, Normal, Intense }

    /// <summary>
    /// Antrenman planı — gün gün değil, bir sonraki maça kadar geçerli tek plan: %100'lük dilim alanlara bölünür, TRAINING sayfasında kaydırıcılarla seçilip APPLY denir
    /// (TrainingCommand). Bugün işleyen etki taktik aşinalığıdır (Tactic.DayTick: dilim × TrainGainPerPct × yoğunluk); diğer alanların etkileri maç motoru ve gelişim
    /// sistemiyle gelir (bkz. tasarım belgesi §11.9). Yapay zekâ kulüpleri varsayılan planı kullanır.
    /// </summary>
    public sealed class TrainingPlan
    {
        public const int AreaCount = 10;
        public const int Step = 5;
        public int[] Shares { get; } = new int[AreaCount];
        public TrainingIntensity Intensity { get; set; } = TrainingIntensity.Normal;

        public int this[TrainingArea a] { get => Shares[(int)a]; set => Shares[(int)a] = value; }
        public int Total => Shares.Sum();
        public int TacticShare(int slot) => slot >= 0 && slot < 3 ? Shares[(int)TrainingArea.Tactic1 + slot] : 0;
        public double IntensityFactor => Intensity == TrainingIntensity.Light ? 0.75 : Intensity == TrainingIntensity.Intense ? 1.25 : 1.0;

        public static TrainingPlan Default() => Preset("Balanced");

        public static readonly string[] Presets = { "Balanced", "Attacking", "Defensive", "Match prep", "Rest" };

        /// <summary>Hazır planlar (kısayol düğmeleri). Hepsi toplam 100.</summary>
        public static TrainingPlan Preset(string name)
        {
            var p = new TrainingPlan();
            int[] v;
            switch (name)
            {
                case "Attacking":  v = new[] { 30, 15, 5, 10, 10, 5, 5, 20, 0, 0 }; break;
                case "Defensive":  v = new[] { 5, 10, 30, 15, 5, 10, 5, 20, 0, 0 }; break;
                case "Match prep": v = new[] { 10, 10, 10, 5, 5, 10, 10, 40, 0, 0 }; break;
                case "Rest":       v = new[] { 5, 5, 5, 5, 5, 5, 60, 10, 0, 0 }; p.Intensity = TrainingIntensity.Light; break;
                default:           v = new[] { 15, 10, 15, 10, 10, 5, 5, 30, 0, 0 }; break;   // Balanced
            }
            Array.Copy(v, p.Shares, AreaCount);
            return p;
        }

        public TrainingPlan Clone()
        {
            var p = new TrainingPlan { Intensity = Intensity };
            Array.Copy(Shares, p.Shares, AreaCount);
            return p;
        }

        public void CopyFrom(TrainingPlan other) { Array.Copy(other.Shares, Shares, AreaCount); Intensity = other.Intensity; }

        /// <summary>Geçerli plan: her dilim 0–100, toplam tam 100.</summary>
        public static bool Validate(int[] shares, out string error)
        {
            error = null;
            if (shares == null || shares.Length != AreaCount) { error = "invalid plan"; return false; }
            if (shares.Any(s => s < 0 || s > 100)) { error = "each area must be between 0% and 100%"; return false; }
            int total = shares.Sum();
            if (total != 100) { error = total < 100 ? $"{100 - total}% of the week is unallocated" : $"the plan is over by {total - 100}%"; return false; }
            return true;
        }

        public static readonly TrainingArea[] Areas = (TrainingArea[])Enum.GetValues(typeof(TrainingArea));

        public static string Label(TrainingArea a) => a switch
        {
            TrainingArea.Attacking => "Attacking", TrainingArea.Possession => "Possession", TrainingArea.Defending => "Defending",
            TrainingArea.Physical => "Physical", TrainingArea.Technical => "Technical", TrainingArea.SetPieces => "Set pieces", TrainingArea.Recovery => "Recovery",
            TrainingArea.Tactic1 => "Tactic 1", TrainingArea.Tactic2 => "Tactic 2", TrainingArea.Tactic3 => "Tactic 3", _ => a.ToString()
        };

        /// <summary>Alanın ne yaptığı (TRAINING sayfasındaki açıklama). Maç motoru gelmeden önce "planlanan etki" anlamındadır.</summary>
        public static string Description(TrainingArea a) => a switch
        {
            TrainingArea.Attacking => "Finishing, movement and crossing in the next match; long term: attacking attributes of forwards and wingers.",
            TrainingArea.Possession => "Passing accuracy and composure under pressure; long term: passing, vision and first touch.",
            TrainingArea.Defending => "Shape, marking and tackling in the next match; long term: defensive attributes of defenders and midfielders.",
            TrainingArea.Physical => "Stamina, pace and strength; players tire less in the next match. Heavy physical work costs condition.",
            TrainingArea.Technical => "Individual skills — dribbling, technique, heading. The main driver of young players' development.",
            TrainingArea.SetPieces => "Corners, free kicks and penalties — both taking and defending them.",
            TrainingArea.Recovery => "Rest and treatment: condition recovers faster, injury risk drops, no development.",
            TrainingArea.Tactic1 => "Familiarity with tactic 1 grows with its share (30% ≈ +1.5 a day); a tactic with 0% loses 0.25 a day.",
            TrainingArea.Tactic2 => "Familiarity with tactic 2 grows with its share.",
            TrainingArea.Tactic3 => "Familiarity with tactic 3 grows with its share.",
            _ => ""
        };

        public static string IntensityLabel(TrainingIntensity i) => i switch { TrainingIntensity.Light => "Light", TrainingIntensity.Intense => "Intense", _ => "Normal" };

        public override string ToString() => string.Join(", ", Areas.Where(a => Shares[(int)a] > 0).Select(a => $"{Label(a)} {Shares[(int)a]}%")) + $" · {IntensityLabel(Intensity)}";
    }
}
