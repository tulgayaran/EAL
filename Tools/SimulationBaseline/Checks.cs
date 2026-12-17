using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void Quality(TextWriter file)
    {
        var config = GameConfig.Current;
        double original = config.MatchQualityContrast;
        file.WriteLine("contrast,club,opponent,seed,goals,against,shots,oppShots,q,oppQ,passes,completed,hash");
        try
        {
            foreach (double contrast in new[] { 1.4, 1.0 })
            {
                config.MatchQualityContrast = contrast;
                var teams = Enumerable.Range(0,count).Select(i =>
                {
                    var (a,b) = fixtures[i % fixtures.Length];
                    return (a:Team(a),b:Team(b));
                }).ToArray();
                var results = new string[count];
                Parallel.For(0,count,Workers,i =>
                {
                    var (a,b) = teams[i];
                    var sim = new MatchSim(world);
                    var qSum = new double[2];
                    sim.OnShotEstimate = (side,_,_,q,_,_) => qSum[side] += q;
                    var r = sim.Play(a,b,61001+i);
                    double Q(int side) => qSum[side];
                    results[i] = $"{contrast},{a.Club.Id},{b.Club.Id},{61001+i},{r.HomeGoals},{r.AwayGoals},{r.Stats[0].Shots},{r.Stats[1].Shots},{Q(0):F4},{Q(1):F4},{r.Stats[0].Passes},{r.Stats[0].PassesOk},{hash(r)}";
                });
                foreach (var row in results) file.WriteLine(row);
                file.Flush();
            }
        }
        finally { config.MatchQualityContrast = original; }
    }

    // İlk şuttan önce sonuçlar henüz ayrışmadığı için aynı sahadaki aynı vuruş karşılaştırılabilir.
    record Shot(int Team, int Player, double At, ChanceType Kind, double Q, SimFrame Before);

    Shot FirstShot(Club a, Club b, int seed)
    {
        var first = Team(a);
        first.Tactic.Style = TacticStyle.Gegenpress;
        var sim = new MatchSim(world) { KeepFrames = true };
        double probability = double.NaN;
        sim.OnShotEstimate = (_,_,_,q,_,_) => probability = q;
        sim.Begin(first, Team(b), seed);
        int read = 0;
        while (!sim.Done)
        {
            sim.Step();
            while (read < sim.Report.Events.Count)
            {
                var e = sim.Report.Events[read++];
                if (e.Type is not (MatchEventType.Goal or MatchEventType.Chance)) continue;
                return new Shot(e.Team, e.PlayerId, e.At, e.Chance, probability, sim.FrameAt(e.At - MatchSim.Dt, out _));
            }
        }
        throw new InvalidDataException($"Şutsuz maç {seed}");
    }

    public void Checks(TextWriter file)
    {
        var config = GameConfig.Current;
        var trade = config.MatchTacticTrade;
        double contrast = config.MatchQualityContrast;
        file.WriteLine("shotSeed,club,firstShooterTeam,shooterId,shotSecond,kind,qDefault,qNoTrade,berateSeed,changedAfterBerate,refitChanges");
        try
        {
            var pair = Enumerable.Range(0,count).Select(i => fixtures[i % fixtures.Length]).ToArray();
            var control = new Shot[count];
            var test = new Shot[count];
            Parallel.For(0,count,Workers,i => control[i] = FirstShot(pair[i].A,pair[i].B,51001+i));
            config.MatchTacticTrade = new double[trade.Length];
            Parallel.For(0,count,Workers,i => test[i] = FirstShot(pair[i].A,pair[i].B,51001+i));
            config.MatchTacticTrade = trade;

            config.MatchQualityContrast = 1;
            var pairs = pair.Select(f =>
            {
                var low = Team(f.A);
                var high = Team(f.A);
                int id = low.Lineup.PlayerAt("MCL")!.Value;
                low.Players.Single(p => p.Id == id).Attributes[Attr.Determination] = 25;
                high.Players.Single(p => p.Id == id).Attributes[Attr.Determination] = 90;
                var moved = Lineup.Refit(world,low.Lineup.Slots.Where(k => Lineup.IsPitchCode(k.Value)),low.Lineup.OccupiedCodes);
                int changes = moved.Count(k => low.Lineup.SlotOf(k.Key) != k.Value);
                return (low, high, changes);
            }).ToArray();
            var changed = new bool[count];
            Parallel.For(0,count,Workers,i =>
            {
                string Run(MatchTeamInput input)
                {
                    var cmd = new MatchCommandRecord { ClubId = input.Club.Id, Chain = 5, Kind = 4, A = (int)Shout.Berate };
                    var r = new MatchSim(world).Play(input,Team(pair[i].B),31001+i,new[] { cmd });
                    if (!r.Events.Any(e => e.Type == MatchEventType.Shout)) throw new InvalidDataException("Bağırış eksik");
                    return hash(r);
                }
                changed[i] = Run(pairs[i].low) != Run(pairs[i].high);
            });
            for (int i=0; i<count; i++)
            {
                var x = control[i];
                var y = test[i];
                var p = x.Before;
                var q = y.Before;
                if ((x.Team,x.Player,x.At,x.Kind) != (y.Team,y.Player,y.At,y.Kind) ||
                    (p.T,p.BallX,p.BallY,p.BallZ,p.Holder) != (q.T,q.BallX,q.BallY,q.BallZ,q.Holder) ||
                    !p.X.SequenceEqual(q.X) || !p.Y.SequenceEqual(q.Y))
                    throw new InvalidDataException($"İlk şut geometrisi farklı {51001+i}");
                if (x.Q != y.Q) throw new InvalidDataException($"Doğrudan taktik katsayısı {51001+i}");
                file.WriteLine($"{51001+i},{pair[i].A.Id},{x.Team},{x.Player},{x.At},{x.Kind},{x.Q:R},{y.Q:R},{31001+i},{(changed[i]?1:0)},{pairs[i].changes}");
            }
        }
        finally { config.MatchTacticTrade = trade; config.MatchQualityContrast = contrast; }
    }
}
