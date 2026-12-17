using System.Text;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    readonly World world;
    readonly int count;
    readonly Func<MatchReport, string> hash;
    readonly (Club A, Club B)[] fixtures;
    readonly Dictionary<int, Lineup> starters;
    static readonly ParallelOptions Workers = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) };

    public MatchAudit(World world, int count, Func<MatchReport, string> hash)
    {
        this.world = world;
        this.count = count;
        this.hash = hash;
        Club[] TierClubs(Tier tier) => world.SuperLigClubs
            .Where(c => !c.IsHuman && c.Tier == tier && c.PlayerIds.Count >= 14).OrderBy(c => c.Id).ToArray();
        var mid = TierClubs(Tier.Mid);
        var top = TierClubs(Tier.Top);
        var low = TierClubs(Tier.Low);
        fixtures = new[] { (mid[0], mid[1]), (mid[1], mid[0]), (top[0], low[0]), (low[0], top[0]) };
        starters = fixtures.Select(f => f.A).ToDictionary(c => c.Id, c => Lineup.AutoPick(world, c, "4-3-3"));
        foreach (var (a,b) in fixtures) Console.WriteLine($"{a.Name} / {b.Name}");
    }

    MatchTeamInput Team(Club club, Lineup? lineup = null)
    {
        lineup ??= starters[club.Id];
        if (lineup.StarterCount != 11) throw new InvalidDataException($"Eksik ilk 11 {club.Name}");
        return new MatchTeamInput
        {
            Club = club, Name = club.Name, Lineup = lineup, Human = true, Home = false, Crowd = 0,
            Tactic = new Tactic { Lineup = lineup, Familiarity = 100 },
            Players = lineup.Slots.Keys.Select(id => world.GetPlayer(id).MatchCopy()).ToList()
        };
    }

    static string Role(Attr a) => a switch
    {
        >= Attr.AerialReach => "GK",
        Attr.Positioning or Attr.Marking or Attr.Tackling or Attr.Concentration or Attr.JumpingReach
            or Attr.Strength or Attr.Bravery or Attr.Anticipation => "DCL",
        Attr.Pace or Attr.Acceleration or Attr.Crossing or Attr.Dribbling or Attr.Flair or Attr.Agility
            or Attr.Balance or Attr.Corners => "WL",
        Attr.LongThrows => "DL",
        Attr.Finishing or Attr.PenaltyTaking or Attr.Heading or Attr.OffTheBall or Attr.Composure => "STC",
        _ => "MCL"
    };

    record Probe(string Kind, string Name, string Slot, Action<Player,int> Set);
    record Sample(string Hash, PlayerMatch Player, int Goals, int Against, double Energy,
        double LineError, double Press, int TeamPasses, int Completed, int Claims, int Rushes, double SampleSum, int SampleCount);

    public string Traits(string group)
    {
        if (group is "--fitness" or "--traits") CheckRecovery();
        var probes = Enum.GetValues<Attr>().Select(a => new Probe("visible", a.ToString(), Role(a), (p,x) => p.Attributes[a] = x))
            .Concat(Enum.GetValues<HiddenAttr>().Select(a => new Probe("hidden", a.ToString(), "MCL", (p,x) => p.Hidden[a] = x)))
            .Append(new("visible", "Positioning", "GK", (p,x) => p.Attributes[Attr.Positioning] = x))
            .Append(new("foot", "WeakFoot", "WL", (p,x) => p.WeakFoot = x == 25 ? 1 : 5))
            .Append(new("foot", "WeakFoot", "DCL", (p,x) => p.WeakFoot = x == 25 ? 1 : 5))
            .Where(p => group switch
            {
                "--defence" => p.Slot != "GK" && p.Name is "Positioning" or "Teamwork" or "Leadership" or "Marking",
                "--ball" => p.Name is "Balance" or "Technique" or "LongThrows" or "WeakFoot",
                "--keeper" => p.Name is "Kicking" or "Throwing" or "RushingOut" or "Eccentricity" or "CommandOfArea" or "AerialReach",
                "--fitness" => p.Name == "NaturalFitness",
                _ => true
            }).ToArray();
        var csv = new StringBuilder("group,attribute,slot,pairs,changedReports,changedPlayerStats,lowShots,highShots,lowGoals,highGoals,lowDuelsWon,highDuelsWon,lowSaves,highSaves,lowEnergy,highEnergy,lowTeamGoals,highTeamGoals,lowConceded,highConceded,lowLineError,highLineError,lowPressSeconds,highPressSeconds,lowTeamPasses,highTeamPasses,lowCompleted,highCompleted,lowClaims,highClaims,lowRushes,highRushes,lowEvents,highEvents,lowValue,highValue\n");
        var config = GameConfig.Current;
        double saved = config.MatchQualityContrast;
        try
        {
            config.MatchQualityContrast = 1;
            foreach (var probe in probes)
            {
                var results = new Sample[2 * count];
                // Nitelik yazımları küresel sürüm sayacını artırır. Kopyaları ana iş parçacığında hazırla.
                var teams = Enumerable.Range(0, results.Length).Select(i =>
                {
                    var (a,b) = fixtures[(i / 2) % fixtures.Length];
                    var home = Team(a);
                    int id = home.Lineup.PlayerAt(probe.Slot) ?? throw new InvalidDataException(probe.Slot);
                    probe.Set(home.Players.Single(p => p.Id == id), i % 2 == 0 ? 25 : 90);
                    return (home, away: Team(b), id);
                }).ToArray();
                Parallel.For(0, results.Length, Workers, i =>
                {
                    var (a,b,id) = teams[i];
                    var sim = new MatchSim(world) { KeepFrames = probe.Slot is "DCL" or "MCL" };
                    double sum = 0;
                    int events = 0;
                    sim.OnSkillSample = (pid,key,value) =>
                    {
                        if (pid != id || key != probe.Name) return;
                        if (!double.IsFinite(value)) throw new InvalidDataException(key);
                        sum += value;
                        events++;
                    };
                    var report = sim.Play(a, b, 31001 + i / 2);
                    var player = report.Players.Single(p => p.PlayerId == id && p.Started && p.Slot == probe.Slot);
                    double error = 0, press = 0;
                    int n = 0;
                    if (sim.KeepFrames)
                    {
                        int j = sim.FrameIds.ToList().IndexOf(id);
                        var back = new[] { "DL","DCR","DR" }.Select(slot => sim.FrameIds.ToList().IndexOf(a.Lineup.PlayerAt(slot)!.Value)).ToArray();
                        var opp = b.Players.Select(p => p.Id).ToHashSet();
                        foreach (var f in sim.Frames)
                        {
                            if (f.Dead || !opp.Contains(f.Holder) || f.X[j] < 0) continue;
                            if (f.Role[j] is 1 or 2) press += MatchSim.Dt;
                            if (probe.Slot != "DCL" || f.Role[j] != 0 || f.BallX < 30 || f.BallX > 70) continue;
                            double l = f.X[back[0]], c = f.X[back[1]], r = f.X[back[2]];
                            if (Math.Min(l,Math.Min(c,r)) < 0) continue;
                            double median = l+c+r-Math.Max(l,Math.Max(c,r))-Math.Min(l,Math.Min(c,r));
                            error += Math.Abs(f.X[j]-median);
                            n++;
                        }
                    }
                    results[i] = new(hash(report), player, report.HomeGoals, report.AwayGoals, player.EnergyEnd,
                        n == 0 ? -1 : error/n, sim.KeepFrames ? press : -1, report.Stats[0].Passes, report.Stats[0].PassesOk, report.KeeperClaims[0],report.KeeperRushes[0],sum,events);
                });
                var low = results.Where((_,i) => i % 2 == 0).ToArray();
                var high = results.Where((_,i) => i % 2 == 1).ToArray();
                int changed = low.Zip(high).Count(z => z.First.Hash != z.Second.Hash);
                static object Stats(PlayerMatch p) => (p.Goals,p.Shots,p.OnTarget,p.DuelsWon,p.DuelsLost,p.Saves,p.ChancesCreated,p.EnergyEnd,p.Rating,p.Fouls,p.Assists,p.Injury,p.Red,p.Yellow);
                int personal = low.Zip(high).Count(z => !Stats(z.First.Player).Equals(Stats(z.Second.Player)));
                csv.Append($"{probe.Kind},{probe.Name},{probe.Slot},{count},{changed},{personal}");
                foreach (Func<Sample,double> f in new Func<Sample,double>[] { x => x.Player.Shots, x => x.Player.Goals, x => x.Player.DuelsWon, x => x.Player.Saves, x => x.Energy, x => x.Goals, x => x.Against, x => x.LineError, x => x.Press, x => x.TeamPasses, x => x.Completed, x => x.Claims, x => x.Rushes })
                    csv.Append($",{low.Average(f):F4},{high.Average(f):F4}");
                static double Mean(Sample[] samples) => samples.Sum(s=>s.SampleCount) == 0 ? -1 : samples.Sum(s=>s.SampleSum) / samples.Sum(s=>s.SampleCount);
                csv.Append($",{low.Sum(s=>s.SampleCount)},{high.Sum(s=>s.SampleCount)},{Mean(low):F5},{Mean(high):F5}");
                csv.AppendLine();
                Console.WriteLine($"{probe.Name} {probe.Slot}: {changed}/{count}");
            }
        }
        finally { config.MatchQualityContrast = saved; }
        return csv.ToString();
    }

    void CheckRecovery()
    {
        var team = Team(fixtures[0].A);
        var p = team.Players.Single(x => x.Id == team.Lineup.PlayerAt("MCL"));
        p.Condition = 55;
        int[] Days(int rating)
        {
            p.Attributes[Attr.NaturalFitness] = rating;
            var days = Enumerable.Range(1,512).Select(d => Fitness.DailyRecovery(p,1,d,2026)).ToArray();
            int expected = Fitness.ExpectedRecovery(p,1);
            Console.WriteLine($"Kondisyon 55, doğal kondisyon {rating/5}: günlük {days.Average():F2}, ekranda {expected}");
            if (Math.Abs(days.Average()-expected)>1) throw new InvalidDataException("Toparlanma tahmini");
            return days;
        }
        var low = Days(25);
        var high = Days(90);
        if (low.Zip(high).Any(d => d.First > d.Second) || high.Average() <= low.Average())
            throw new InvalidDataException("Doğal kondisyon etkisi");
    }
}
