using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Taktik stili (FM'deki ön ayarlar gibi): takımın oyun planı. Maç motoru gelince etkileri buradan; şimdilik seçim + aşinalık.</summary>
    public enum TacticStyle { Gegenpress, ControlPossession, WingPlay, CounterAttack, ParkTheBus }

    /// <summary>Mentalite: ne kadar risk, ne kadar ileri.</summary>
    public enum Mentality { VeryDefensive, Defensive, Balanced, Attacking, VeryAttacking }

    /// <summary>
    /// Bir taktik: stil + mentalite + diziliş/kadro (Lineup) + aşinalık. Kulübün 3 taktik yuvası vardır (FM gibi); biri etkindir, maçta o oynanır.
    /// Aşinalık 0–100: etkin taktik her gün biraz artar, diğerleri yavaş düşer; stil değişince yarıya iner, mentalite ve diziliş değişince biraz düşer (ilk taslak — antrenman sistemiyle ayarlanır).
    /// </summary>
    public sealed class Tactic
    {
        public TacticStyle Style { get; set; } = TacticStyle.ControlPossession;
        public Mentality Mentality { get; set; } = Mentality.Balanced;
        /// <summary>Aşinalık 0–100.</summary>
        public double Familiarity { get; set; }
        public Lineup Lineup { get; set; }

        public string StyleName => StyleLabel(Style);
        public string MentalityName => MentalityLabel(Mentality);
        public string FamiliarityLabel => Familiarity >= 90 ? "Fluid" : Familiarity >= 70 ? "Accomplished" : Familiarity >= 45 ? "Competent" : Familiarity >= 20 ? "Awkward" : "Unfamiliar";

        // Aşinalık dinamiği: etkin taktik her Tactical antrenman seansında +1,5 (iki seans → +3/gün; hafta içi şablonu 3 seans → haftada +3,5 ≈ bir sezonda tam,
        // her gün iki taktik seansı → haftada +14,5 ≈ 7 haftada tam); taktik seansı olmayan gün (maç günü dahil) etkin taktik −0,25, etkin olmayan taktikler her gün −0,25;
        // stil değişimi ×0,5; mentalite −10; diziliş −15
        public const double SessionGain = 1.5, DecayPerDay = 0.25, StyleChangeFactor = 0.5, MentalityChangePenalty = 10, FormationChangePenalty = 15;

        /// <summary>Günlük değişim: etkin taktik ve o gün k taktik seansı → +1,5k; yoksa −0,25.</summary>
        public static double DailyChange(bool active, int tacticalSessions) => active && tacticalSessions > 0 ? SessionGain * tacticalSessions : -DecayPerDay;

        public void DayTick(bool active, int tacticalSessions)
        {
            Familiarity = Math.Max(0, Math.Min(100, Familiarity + DailyChange(active, tacticalSessions)));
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
