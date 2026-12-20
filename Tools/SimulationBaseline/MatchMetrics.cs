using SuperLig.Core.Model;
using SuperLig.Core.Net;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Karşılaştırma takımı hep ilk tarafta. İki takımı kapsayan sayaçlar "both" ile başlar.
    (Dictionary<string,double> Metrics, string Hash) Measure(MatchTeamInput a, MatchTeamInput b, int seed, bool replay)
    {
        var sim = new MatchSim(world) { KeepFrames = true };
        double baseQ = 0, chanceQ = 0, shotQ = 0, otherQ = 0, otherXg = 0;
        double lockedQ = 0, lockedXg = 0;
        int estimates = 0, lockedShots = 0, lockedRolls = 0, goalRolls = 0;
        sim.OnShotEstimate = (side,geometry,chance,shot,locked,scored) =>
        {
            if (side == 0)
            {
                estimates++;
                baseQ += geometry;
                chanceQ += chance;
                shotQ += shot;
            }
            else { otherQ += shot; otherXg += chance; }
            if (scored) goalRolls++;
            if (locked) { lockedShots++; lockedQ += shot; lockedXg += chance; if (scored) lockedRolls++; }
        };
        int flights = 0, controlled = 0, cut = 0, loose = 0, close = 0, closeControl = 0;
        sim.OnFlightEnd = (lofted, distance, row, dr, other, code, kind, x0, x1, y1, y0) =>
        {
            if (lofted || kind is -1 or 1) return;
            flights++;
            if (code == 0) controlled++;
            if (code == 3) cut++;
            if (code == 4) loose++;
            if (other >= 0 && other < 2) { close++; if (code == 0) closeControl++; }
        };
        var breaks = new List<double>();
        var commands = new List<MatchCommandRecord>();
        sim.Begin(a,b,seed);
        while (!sim.Done)
        {
            if (replay && sim.CurrentChain >= 5 && commands.Count == 0)
            {
                var plan = new Tactic();
                plan.Set(Instruction.Pressing, 2);
                plan.Set(Instruction.Width, 1);
                long packed = plan.PackInstructions();
                sim.ApplyInstructions(0,packed);
                commands.Add(new() { ClubId = a.Club.Id, Chain = sim.CurrentChain, Kind = 2,
                    A = (int)(packed & ((1L << 30)-1)), B = (int)(packed >> 30) });
            }
            if (replay && sim.CurrentChain >= 25 && commands.Count == 1)
            {
                sim.ApplyTactic(0,TacticStyle.Gegenpress,Mentality.Attacking);
                commands.Add(new() { ClubId = a.Club.Id, Chain = sim.CurrentChain, Kind = 1,
                    A = (int)TacticStyle.Gegenpress, B = (int)Mentality.Attacking });
            }
            if (replay && sim.CurrentChain >= 45 && commands.Count == 2)
            {
                if (!sim.ApplyShout(0, Shout.Encourage)) throw new InvalidDataException($"Bağırış reddedildi {seed}");
                commands.Add(new() { ClubId = a.Club.Id, Chain = sim.CurrentChain, Kind = 4, A = (int)Shout.Encourage });
            }
            sim.Step();
            if (sim.PressBreaks[1] > breaks.Count) breaks.Add(sim.Time);
        }
        var r = sim.Report;
        var digest = hash(r);
        double delay = 0;
        if (replay)
        {
            if (commands.Count != 3 || hash(new MatchSim(world).Play(a,b,seed,commands)) != digest)
                throw new InvalidDataException($"Komut tekrarı farklı {seed}");
            var packet = MatchReportCodec.EncodeDay(new[]{"test"},new[]{r});
            if (hash(MatchReportCodec.DecodeDay(packet).reps.Single()) != digest)
                throw new InvalidDataException($"Paket dönüşümü farklı {seed}");
            delay = r.TacticLog.Single(e => e.Kind == "IN EFFECT").At - r.TacticLog.Single(e => e.Kind == "INSTRUCTIONS").At;
            if (delay < 180 || delay > 300.5) throw new InvalidDataException($"Talimat gecikmesi {delay}");
        }
        var shots = r.Events.Where(e => e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
        var goals = r.Goals.Select(e => e.At).ToArray();
        var gap = goals.Skip(1).Zip(goals,(x,y) => x-y).DefaultIfEmpty(-1).Min();
        if (goals.Length != r.HomeGoals+r.AwayGoals || (goals.Length > 1 && gap <= 0) ||
            sim.InjuryFromSecond != 0)
            throw new InvalidDataException($"Olay / saat tutarsızlığı {seed}");
        var s = r.Stats[0];
        var other = r.Stats[1];
        var live = sim.Live(0).Where(p => p.OnPitch && !p.Gk).ToArray();
        var plays = sim.PlayStats(0);
        var team = r.Players.Where(p => p.Team == 0 && p.Played).ToArray();
        var striker = team.FirstOrDefault(p => p.Started && p.Slot == "STC");
        var late = live.Where(p => p.Rec.OnSecond <= r.TotalSeconds-900).ToArray();
        var d = new Dictionary<string,double>
        {
            ["goals"]=r.HomeGoals, ["against"]=r.AwayGoals, ["shots"]=s.Shots, ["oppShots"]=other.Shots,
            ["onTarget"]=s.OnTarget, ["blocked"]=s.Blocked, ["bigChances"]=s.BigChances, ["sumQ"]=shotQ, ["oppQ"]=otherQ,
            ["xg"]=s.Xg, ["oppXg"]=other.Xg,
            ["longShots"]=shots.Count(e => e.Team == 0 && e.Chance == ChanceType.LongShot),
            ["headers"]=shots.Count(e => e.Team == 0 && e.Chance is ChanceType.Header or ChanceType.Corner),
            ["oneOnOnes"]=shots.Count(e => e.Team == 0 && e.Chance == ChanceType.OneOnOne),
            ["possession"]=s.PossessionPct(other), ["passes"]=s.Passes, ["completed"]=s.PassesOk,
            ["crosses"]=plays.crosses, ["longBalls"]=plays.longBalls, ["gkPasses"]=plays.gkPasses, ["gkLong"]=plays.gkLong,
            ["through"]=sim.DbgThru[0,0]+sim.DbgThru[0,1], ["rushed"]=sim.DbgTempo[0,5],
            ["releaseCount"]=sim.DbgTempo[0,0], ["holdSeconds"]=sim.DbgTp[0,0],
            ["carryChoices"]=sim.DbgDrib[0,0], ["carryMetres"]=sim.DbgDrib[0,1]/10.0,
            ["dribbles"]=sim.DbgDrib[0,2], ["dribbleWins"]=sim.DbgDrib[0,3],
            ["entries"]=s.FinalThirdEntries, ["leftEntries"]=sim.DbgLane[0,0], ["rightEntries"]=sim.DbgLane[0,2],
            ["counters"]=s.Counters, ["ownHalfWins"]=sim.DbgCounter[0,0], ["counterShots15"]=sim.DbgCounter[0,2],
            ["tackles"]=s.Tackles, ["tacklesWon"]=s.TacklesWon, ["dribblesWon"]=s.Dribbles, ["contacts"]=sim.ContactCount, ["activePlayerHours"]=sim.ActivePlayerSeconds/3600, ["interceptions"]=s.Interceptions, ["offside"]=s.Offsides,
            ["oppOffside"]=other.Offsides, ["bothFlagged"]=sim.OffsideFlagged.Sum(),
            ["fouls"]=s.Fouls, ["yellow"]=s.Yellows, ["red"]=s.Reds, ["corners"]=s.Corners,
            ["freeKicks"]=shots.Count(e => e.Team == 0 && e.Chance == ChanceType.FreeKick),
            ["penalties"]=shots.Count(e => e.Team == 0 && e.Chance == ChanceType.Penalty),
            ["injuries"]=r.Events.Count(e => e.Team == 0 && e.Type == MatchEventType.Injury),
            ["bothEarlyCards"]=r.Events.Count(e => e.Type is MatchEventType.YellowCard or MatchEventType.RedCard && e.At < 10 * 60),
            ["bothShotsWithin180"]=shots.Count(e => goals.Any(g => e.At > g && e.At-g < 180)),
            ["minGoalGap"]=gap, ["inPlaySeconds"]=sim.InPlaySeconds, ["totalSeconds"]=r.TotalSeconds,
            ["regained5"]=sim.DbgWidth[0,5], ["highLosses"]=sim.DbgWidth[0,6], ["pressBroken"]=breaks.Count,
            ["breakWithShot10"]=breaks.Count(t => shots.Any(e => e.Team==1 && e.At>=t && e.At<=t+10)),
            ["saves"]=team.Sum(p => p.Saves), ["sweeps"]=r.KeeperSweeps[0], ["sweepClears"]=r.KeeperSweepClears[0],
            ["sweepWrong"]=r.KeeperSweepWrong[0], ["rushes"]=r.KeeperRushes[0], ["claims"]=r.KeeperClaims[0],
            ["catches"]=r.KeeperCatches[0], ["punches"]=r.KeeperPunches[0], ["flaps"]=r.KeeperFlaps[0],
            ["condition"]=Eleven(a).Average(p => p.Condition), ["sharpness"]=Eleven(a).Average(p => p.Sharpness),
            ["energy"]=live.Average(p => p.Energy),
            ["last15Loss"]=late.Select(p => sim.EnergyAt(p.PlayerId,r.TotalSeconds-900)-p.Energy).DefaultIfEmpty().Average(),
            ["subs"]=team.Count(p => !p.Started), ["tacticChanges"]=r.TacticLog.Count(e => e.Team==0 && e.Kind=="TACTIC"),
            ["orders"]=r.TacticLog.Count(e => e.Team==0 && e.Kind=="INSTRUCTIONS"),
            ["shouts"]=r.Events.Count(e => e.Team==0 && e.Type==MatchEventType.Shout),
            ["commandDelay"]=delay, ["strikerGoals"]=striker?.Goals ?? -1, ["strikerShots"]=striker?.Shots ?? -1,
            ["bothGround"]=flights, ["bothControlled"]=controlled, ["bothCut"]=cut, ["bothLoose"]=loose,
            ["bothClose"]=close, ["bothCloseControl"]=closeControl, ["bothRequestedRuns"]=sim.DbgReq[0],
            ["bothOneTwos"]=sim.DbgReq[2], ["bothShotDelta"]=shots.Length-s.Shots-other.Shots
        };
        CheckStats(r,seed);
        if (lockedShots != 0 || goalRolls != goals.Length || estimates != s.Shots ||
            Math.Abs(chanceQ - s.Xg) > 1e-8 || Math.Abs(otherXg - other.Xg) > 1e-8)
            throw new InvalidDataException($"Vuruş sayacı {seed}");
        d["baseQ"] = baseQ;
        d["chanceQ"] = chanceQ;
        d["bothLockedShots"] = lockedShots;
        d["bothLockedRolls"] = lockedRolls;
        d["bothLockedXg"] = lockedXg;
        d["bothLockedQ"] = lockedQ;
        d["bothEffectiveQ"] = shotQ + otherQ;
        Movement(sim, d);
        if (d.Values.Any(x => !double.IsFinite(x))) throw new InvalidDataException($"Geçersiz ölçüm {seed}");
        return (d,digest);
    }
}
