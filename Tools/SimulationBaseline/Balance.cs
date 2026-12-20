using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Aynı fikstür ve tohumlar, diskten yüklenen katsayılar yalnızca bu test sürecinde değiştirilir.
    public void Balance(TextWriter file, bool profiles = false)
    {
        var cfg = GameConfig.Current;
        var initial = (cfg.MatchStarGoalBrake, cfg.MatchStarShotBrake);
        var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).OrderBy(c => c.Id).ToArray();
        var plans = clubs.ToDictionary(c => c.Id, c => Lineup.AutoPick(world, c, "4-3-3"));
        clubs = clubs.Where(c => plans[c.Id].StarterCount == 11 && plans[c.Id].PlayerAt("STC").HasValue).ToArray();
        if (clubs.Length < 2) throw new InvalidDataException("Kadro bulunamadı");
        file.WriteLine("mode,seed,club,opponent,goals,against,shots,oppShots,onTarget,offside,flagged,invalidated,locked,lockedRolls,minGap,goals0,goals15,goals30,goals45,goals60,goals75,stShots,stGoals,stXg,stQ,topGoals,topShots,xg,q,preShot,penalties,headers,longShots,hash");
        try
        {
            // Önceki anahtarlar yalnızca geriye uyumluluk deneyi. Maç sonuçlarını etkilememeli.
            var modes = profiles ? new[] { "Squads", "Developing", "Regular", "Good", "Star" }
                                 : new[] { "Squads", "Star", "NoGoalBrake", "NoShotBrake", "NoBrakes" };
            string[]? starReports = null;
            foreach (var mode in modes)
            {
                cfg.MatchStarGoalBrake = mode is "NoGoalBrake" or "NoBrakes" ? 0 : initial.MatchStarGoalBrake;
                cfg.MatchStarShotBrake = mode is "NoShotBrake" or "NoBrakes" ? 0 : initial.MatchStarShotBrake;
                var results = new string[count];
                var matches = Enumerable.Range(0,count).Select(i => {
                    int a = i % clubs.Length, b = (a + 1 + i / clubs.Length % (clubs.Length-1)) % clubs.Length;
                    var home = Team(clubs[a],plans[clubs[a].Id]);
                    var away = Team(clubs[b],plans[clubs[b].Id]);
                    var striker = home.Lineup.PlayerAt("STC")!.Value;
                    if (mode != "Squads")
                        foreach (var attr in new[] { Attr.Finishing, Attr.Composure, Attr.OffTheBall, Attr.Anticipation })
                            home.Players.Single(p => p.Id == striker).Attributes[attr] =
                                mode switch { "Developing" => 40, "Regular" => 60, "Good" => 80, _ => 95 };
                    return (home,away,striker);
                }).ToArray();
                Parallel.For(0,count,Workers,i =>
                {
                    int seed = 82001 + i;
                    var (a,b,id) = matches[i];
                    int locked = 0, rolls = 0;
                    var probes = new List<(int team, double chance, double q)>();
                    var sim = new MatchSim(world);
                    sim.OnShotEstimate = (team,_,chance,q,window,roll) => {
                        probes.Add((team,chance,q));
                        if (window) { locked++; if (roll) rolls++; }
                    };
                    var r = sim.Play(a,b,seed);
                    var s = r.Stats[0]; var o = r.Stats[1];
                    var st = r.Players.Single(p=>p.PlayerId == id);
                    var shots = r.Events.Where(e=>e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
                    var goals = r.Goals.Select(e=>e.At).ToArray();
                    var gap = goals.Skip(1).Zip(goals,(x,y)=>x-y).DefaultIfEmpty(-1).Min();
                    if (locked != 0 || (goals.Length > 1 && gap <= 0) || sim.InjuryFromSecond != 0 ||
                        probes.Count != shots.Length || !probes.Select(p=>p.team).SequenceEqual(shots.Select(e=>e.Team)))
                        throw new InvalidDataException($"Zaman ya da vuruş kaydı farklı {seed}");
                    CheckStats(r, seed);
            if (sim.UnreachableBalls > 0)
                throw new InvalidDataException($"Erişilemeyen top {seed}, saniye {sim.LastUnreachableAt}");
                    int invalid = r.Events.Count(e=>e.Type==MatchEventType.Offside && e.Success);
                    var times = string.Join(",",Enumerable.Range(0,6).Select(k=>goals.Count(g=>Math.Min(5,(int)(g/900))==k)));
                    var stXg = shots.Where(e=>e.PlayerId==id).Sum(e=>e.Xg);
                    var stQ = shots.Zip(probes).Where(x=>x.First.PlayerId==id).Sum(x=>x.Second.q);
                    results[i] = $"{mode},{seed},{a.Club.Id},{b.Club.Id},{s.Goals},{o.Goals},{s.Shots},{o.Shots},{s.OnTarget+o.OnTarget},{s.Offsides+o.Offsides},{sim.OffsideFlagged.Sum()},{invalid},{locked},{rolls},{gap:F2},{times}," +
                        $"{st.Shots},{st.Goals},{stXg:F5},{stQ:F5},{r.Players.Max(p=>p.Goals)},{r.Players.Max(p=>p.Shots)},{s.Xg+o.Xg:F5},{probes.Sum(p=>p.q):F5},{probes.Sum(p=>p.chance):F5}," +
                        $"{shots.Count(e=>e.Chance==ChanceType.Penalty)},{shots.Count(e=>e.Chance is ChanceType.Header or ChanceType.Corner)},{shots.Count(e=>e.Chance==ChanceType.LongShot)},{hash(r)}";
                });
                if (!profiles && mode!="Squads")
                {
                    var actual = results.Select(row => row[(row.LastIndexOf(',') + 1)..]).ToArray();
                    starReports ??= actual;
                    if (!actual.SequenceEqual(starReports))
                        throw new InvalidDataException($"Eski golcü ceza ayarı maçı değiştirdi: {mode}");
                }
                foreach (string row in results) file.WriteLine(row);
                file.Flush();
                Console.WriteLine($"{mode} {results.Length} maç, {clubs.Length} takım");
            }
        }
        finally { (cfg.MatchStarGoalBrake, cfg.MatchStarShotBrake) = initial; }
    }

    static void CheckStats(MatchReport report, int seed)
    {
        CheckDismissals(report);
        CheckContacts(report);
        for (int team=0;team<2;team++)
        {
            var s = report.Stats[team];
            var p = report.Players.Where(x=>x.Team==team).ToArray();
            var shots = report.Events.Where(e=>e.Team==team && e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
            var goals = report.Goals.Where(e=>e.Team==team).ToArray();
            int shotGoals = shots.Count(e=>e.Type==MatchEventType.Goal);
            if (s.Goals != (team==0 ? report.HomeGoals : report.AwayGoals) || s.Goals != goals.Length ||
                goals.Count(e=>e.IsPlayerGoal) != p.Sum(x=>x.Goals) ||
                goals.Any(e=>e.Type==MatchEventType.OwnGoal && (e.OtherId>=0 || e.Xg!=0 || e.Measurement!=null ||
                    !report.Players.Any(v=>v.Team!=team && v.PlayerId==e.PlayerId))) ||
                shots.Any(e=>e.Type==MatchEventType.Chance && e.Outcome==ShotOutcome.Goal) ||
                shotGoals != goals.Count(e=>e.Type==MatchEventType.Goal) || s.Shots != shots.Length || s.Shots != p.Sum(x=>x.Shots) ||
                s.OnTarget != p.Sum(x=>x.OnTarget) || s.OnTarget != shotGoals+shots.Count(e=>e.Outcome==ShotOutcome.Saved) ||
                s.OnTarget != shotGoals+report.Players.Where(x=>x.Team!=team).Sum(x=>x.Saves) ||
                s.Blocked != shots.Count(e=>e.Outcome==ShotOutcome.Blocked) || s.BigChances != shots.Count(e=>e.Xg>=0.20) ||
                s.Offsides != report.Events.Count(e=>e.Team==team && e.Type==MatchEventType.Offside) ||
                shots.Any(e=>!double.IsFinite(e.Xg) || e.Xg<0 || e.Xg>1) || Math.Abs(shots.Sum(e=>e.Xg)-s.Xg)>1e-8)
                throw new InvalidDataException($"Olay, takım ve futbolcu istatistikleri uyuşmuyor {seed}/{team}");
        }
    }
}
