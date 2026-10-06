using System;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Yapay zekâ kulüplerinin maç hazırlığı (§9.2): diziliş (hazır dizilişlerden kadroya en çok puan vereni), kadro (Quick Pick: sakat ve cezalı hariç),
    /// stil (kadro profilinden: pres+hız → Gegenpress, pas → Control Possession, orta+kanat → Wing Play, hız+hava − pas → Counter Attack) ve mentalite
    /// (rakiple Best11 farkına göre: ≥ +6 Attacking, ≤ −6 Defensive; ≤ −10 ve zayıf kadro → Park the Bus). Yapay zekâ taktiği hep tam aşinadır (100).
    /// Deterministiktir (aynı kadro, aynı rakip → aynı taktik). Yönetim modülü (transfer, kadro yenileme) ayrıdır ve sonra gelir.
    /// </summary>
    public static class AiTactics
    {
        public static void Prepare(World world, Club club, Club opponent)
        {
            var t = club.Tactics[0]; club.ActiveTactic = 0;
            t.Familiarity = 100;
            // Diziliş: her hazır dizilişte Quick Pick ile ilk 11'in yerdeki OVR toplamı
            string bestName = Lineup.DefaultFormation; double best = double.MinValue; Lineup bestLineup = null;
            foreach (var (name, _) in Lineup.Formations)
            {
                var lu = Lineup.AutoPick(world, club, name);
                double sum = 0;
                foreach (var kv in lu.Slots)
                {
                    if (!Lineup.IsPitchCode(kv.Value)) continue;
                    var p = world.GetPlayer(kv.Key); if (p == null) continue;
                    sum += PositionFit.BestAtSlot(p, kv.Value).ovr;
                }
                if (sum > best + 0.5) { best = sum; bestName = name; bestLineup = lu; }
            }
            t.Lineup = bestLineup ?? Lineup.AutoPick(world, club);
            // Profil: ilk 11'in bileşik ortalamaları
            var xi = t.Lineup.Slots.Where(kv => Lineup.IsPitchCode(kv.Value)).Select(kv => world.GetPlayer(kv.Key)).Where(p => p != null && !p.IsGoalkeeper).ToList();
            double Avg(Comp c) => xi.Count == 0 ? 10 : xi.Average(p => MatchRatings.Compute(p)[(int)c]);
            double build = Avg(Comp.BuildUp), press = Avg(Comp.Press), pace = Avg(Comp.Pace), cross = Avg(Comp.Cross), aerial = Avg(Comp.Aerial);
            double gp = press + 0.5 * pace, cp = 1.5 * build, wp = cross + 0.5 * pace - 0.3 * build, ca = pace + 0.5 * aerial - 0.5 * build;
            double mx = Math.Max(Math.Max(gp, cp), Math.Max(wp, ca));
            t.Style = mx == cp ? TacticStyle.ControlPossession : mx == gp ? TacticStyle.Gegenpress : mx == wp ? TacticStyle.WingPlay : TacticStyle.CounterAttack;
            double gap = opponent == null ? 0 : club.Best11(world) - opponent.Best11(world);
            t.Mentality = gap >= 6 ? Mentality.Attacking : gap <= -6 ? Mentality.Defensive : Mentality.Balanced;
            if (gap <= -10) { t.Style = TacticStyle.ParkTheBus; t.Mentality = Mentality.Defensive; }
            else if (gap <= -6 && t.Style == TacticStyle.ControlPossession) t.Style = TacticStyle.CounterAttack;
        }
    }
}
