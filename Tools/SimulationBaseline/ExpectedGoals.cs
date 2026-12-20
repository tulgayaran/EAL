using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // İki ayrı tohum kümesi, her turda aynı sıralı eşleşmeler. Kadrolar ve katsayılar değiştirilmez.
    public void ExpectedGoals(TextWriter file)
    {
        var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).OrderBy(c => c.Id).ToArray();
        var plans = clubs.ToDictionary(c => c.Id, c => Lineup.AutoPick(world,c,"4-3-3"));
        clubs = clubs.Where(c => plans[c.Id].StarterCount == 11).ToArray();
        if (clubs.Length < 2) throw new InvalidDataException("İki tam kadro gerekli");
        file.WriteLine("set,seed,club,opponent,shot,team,type,outside,dist,baseXg,xg,q,brake,locked,roll,goal");
        foreach (string set in new[] { "calibration", "validation" })
        {
            var output = new string[count];
            Parallel.For(0,count,Workers,i =>
            {
                int seed = (set == "calibration" ? 110001 : 120001) + i;
                int a = i % clubs.Length, b = (a + 1 + i / clubs.Length % (clubs.Length-1)) % clubs.Length;
                var sim = new MatchSim(world);
                var context = new List<(bool outside,double raw,double brake)>();
                var chances = new List<(int team,double xg,double q,bool locked,bool roll)>();
                sim.OnShotContext = (outside,raw,brake) => context.Add((outside,raw,brake));
                sim.OnShotEstimate = (team,_,xg,q,locked,roll) => chances.Add((team,xg,q,locked,roll));
                var r = sim.Play(Team(clubs[a],plans[clubs[a].Id]), Team(clubs[b],plans[clubs[b].Id]),seed);
                CheckStats(r,seed);
                var shots = r.Events.Where(e => e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
                if (shots.Length != chances.Count || shots.Length != context.Count || shots.Length != r.Stats.Sum(s => s.Shots))
                    throw new InvalidDataException($"Şut kaydı uyuşmuyor {seed}");
                var lines = new System.Text.StringBuilder();
                for (int j=0; j<shots.Length; j++)
                {
                    var e = shots[j]; var c = chances[j]; var x = context[j];
                    bool goal = e.Type == MatchEventType.Goal;
                    if (c.team != e.Team || c.xg != e.Xg || c.locked || goal != c.roll ||
                        e.Measurement == null || e.Measurement.ProtectedSave ||
                        !(c.xg is >= 0 and <= 1 && c.q is >= 0 and <= 1))
                        throw new InvalidDataException($"Şut/sonuç tutarsız {seed}/{j}");
                    lines.AppendLine(FormattableString.Invariant($"{set},{seed},{clubs[a].Id},{clubs[b].Id},{j},{e.Team},{e.Chance},{(x.outside?1:0)},{e.Dist:F3},{x.raw:R},{c.xg:R},{c.q:R},{x.brake:R},{(c.locked?1:0)},{(c.roll?1:0)},{(goal?1:0)}"));
                }
                output[i] = lines.ToString();
            });
            foreach (string lines in output) file.Write(lines);
            file.Flush();
            Console.WriteLine($"{set} {count} maç, {clubs.Length} takım");
        }
    }
}
