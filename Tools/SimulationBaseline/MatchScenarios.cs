using System.Globalization;
using System.Text;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    record Scenario(string Group, string Label, string Level, Action<MatchTeamInput> Change,
        TacticStyle Opponent = TacticStyle.ControlPossession, bool Auto = false);
    static IEnumerable<Player> Eleven(MatchTeamInput team) => team.Players.Where(p => team.Lineup.IsStarter(p.Id));

    IEnumerable<Scenario> Scenarios()
    {
        foreach (var style in Enum.GetValues<TacticStyle>())
        foreach (var other in Enum.GetValues<TacticStyle>())
            yield return new("style", style.ToString(), other.ToString(), t => t.Tactic.Style = style, other);

        foreach (var m in Enum.GetValues<Mentality>())
            yield return new("mentality", m.ToString(), "0", t => t.Tactic.Mentality = m);
        foreach (var (name, shape) in Lineup.Formations)
        {
            yield return new("formation", name, "0", t =>
            {
                // Aynı diziliş, mevki ve oyuncuları yeniden dağıtmadan gerçek kontrol görevi görür.
                if(t.Lineup.OccupiedCodes.ToHashSet().SetEquals(shape)) return;
                var moved = Lineup.Refit(world, t.Lineup.Slots.Where(k => Lineup.IsPitchCode(k.Value)), shape);
                var lu = new Lineup();
                foreach (var (id,slot) in t.Lineup.Slots) lu.Slots[id] = moved.GetValueOrDefault(id, slot);
                if (lu.StarterCount != 11 || !lu.OccupiedCodes.ToHashSet().SetEquals(shape)) throw new InvalidDataException(name);
                t.Tactic.Lineup = t.Lineup = lu;
            });
        }
        foreach (var ins in Enum.GetValues<Instruction>())
        foreach (int level in Enumerable.Range(-Tactic.Range(ins), 2*Tactic.Range(ins)+1))
            yield return new("instruction", ins.ToString(), level.ToString(), t => t.Tactic.Set(ins, level));
        yield return new("combination", "GegenpressRegroup", "0", t =>
        {
            t.Tactic.Style = TacticStyle.Gegenpress;
            t.Tactic.Set(Instruction.CounterPress, -1);
        });
        yield return new("combination", "HighLineLowPress", "0", t =>
        {
            t.Tactic.Set(Instruction.Pressing, -2);
            t.Tactic.Set(Instruction.DefensiveLine, 2);
        });
        foreach (int n in new[] { 0, 50, 100 })
            yield return new("state", "Familiarity", n.ToString(), t => t.Tactic.Familiarity = n);
        foreach (int n in new[] { 60, 80, 100 })
            yield return new("state", "Condition", n.ToString(), t => { foreach (var p in Eleven(t)) p.Condition = n; });
        foreach (int n in new[] { 20, 60, 100 })
            yield return new("state", "Sharpness", n.ToString(), t => { foreach (var p in Eleven(t)) p.Sharpness = n; });
        foreach (var m in Enum.GetValues<Morale>())
            yield return new("state", "Morale", m.ToString(), t => { foreach (var p in Eleven(t)) p.Morale = m; });
        foreach (int n in new[] { -1, 0, 1 })
        {
            yield return new("state", "FormStar", n.ToString(), t => { foreach (var p in Eleven(t)) p.FormStar = n; });
            yield return new("state", "Ratings", n.ToString(), t =>
            {
                foreach (var p in Eleven(t))
                {
                    p.RecentRatings.Clear();
                    p.RecentRatings.AddRange(Enumerable.Repeat(6.8 + 0.8*n, 5));
                    p.FormRated = 5;
                }
            });
        }
        foreach (int n in new[] { 22, 35 })
            yield return new("state", "Age", n.ToString(), t => { foreach (var p in Eleven(t)) p.Age = n; });
        foreach (bool back in new[] { false, true })
            yield return new("state", "BackFromInjury", back.ToString(), t => { foreach (var p in Eleven(t)) p.BackFromInjury = back; });
        foreach (var area in Enum.GetValues<TrainingArea>())
        foreach (int n in new[] { 0, 100 })
            yield return new("training", area.ToString(), n.ToString(), t =>
            {
                var levels = TeamTraining.NewLevels();
                levels[(int)area] = n;
                t.Training = TeamTraining.EffectOf(levels);
            });
        foreach (var schedule in new[] { TrainingSession.Rest, TrainingSession.MatchPractice, TrainingSession.Physical, TrainingSession.Technical })
        foreach (int days in new[] { 2, 6 })
            yield return new("recovery", schedule.ToString(), days.ToString(), t =>
            {
                var levels = TeamTraining.NewLevels();
                foreach (var p in Eleven(t)) { p.Condition = 70; p.Sharpness = 50; }
                for (int day = 1; day <= days; day++)
                {
                    TeamTraining.DayTick(levels, schedule, TrainingSession.Rest, false, 1d);
                    foreach (var p in Eleven(t))
                    {
                        p.Condition = Math.Clamp(p.Condition + Fitness.DailyGain(p, 1, day, world.Settings.Seed, schedule, TrainingSession.Rest), 0, 100);
                        p.Sharpness = TeamTraining.SharpnessAfterRestDay(p.Sharpness, day, schedule == TrainingSession.MatchPractice ? 1 : 0);
                    }
                }
                t.Training = TeamTraining.EffectOf(levels);
            });

        yield return new("coach", "Fixed", "0", _ => {});
        yield return new("coach", "AutoManage", "0", _ => {}, Auto: true);
        yield return new("coach", "PrepareAndManage", "0", _ => {}, Auto: true);
        yield return new("venue", "FullHome", "0", t => { t.Home = true; t.Crowd = 1; });
        yield return new("commands", "LiveReplay", "0", _ => {});
    }

    MatchTeamInput Prepare(Club a, Club b, Scenario scenario, bool first)
    {
        var t = Team(a);
        if (scenario.Auto)
        {
            if (scenario.Label == "PrepareAndManage")
            {
                var plan = new Tactic();
                AiTactics.Prepare(world, a, b, plan, new AiTactics.Context { Date = world.Settings.FirstMatchDay, Home = first });
                t = Team(a, plan.Lineup);
                t.Tactic = plan;
                t.Home = first;
                t.Crowd = 1;
            }
            t.Human = false;
            t.AiProfile = AiTactics.ProfileOf(world, a);
            t.StyleInstr = AiTactics.SeasonInstructionsAll(world, a);
            t.StyleFamiliarity = AiTactics.StyleFamiliarityOf(a);
        }
        else if (first) scenario.Change(t);
        else t.Tactic.Style = scenario.Opponent;
        return t;
    }

    public void Matches(TextWriter csv)
    {
        var cfg = GameConfig.Current;
        var diag = MatchSim.Diag;
        var original = (cfg.MatchStarGoalBrake, cfg.MatchStarShotBrake, cfg.MatchStarMarkPri, cfg.MatchStarMarkReach, cfg.MatchStarMarkTight);
        string[]? names = null;
        string[]? reference = null;
        void Batch(Scenario scenario)
        {
            var teams = Enumerable.Range(0, count).Select(i =>
            {
                var (a,b) = fixtures[i % fixtures.Length];
                return (a: Prepare(a,b,scenario,true), b: Prepare(b,a,scenario,false));
            }).ToArray();
            var result = new (Dictionary<string,double> Metrics, string Hash)[count];
            Parallel.For(0, count, Workers, i =>
            {
                var (a,b) = teams[i];
                result[i] = Measure(a,b,41001+i,scenario.Group == "commands");
            });
            if (scenario.Group == "style" && scenario.Label == "ControlPossession" && scenario.Level == "ControlPossession")
                reference = result.Select(r => r.Hash).ToArray();
            if (scenario.Group == "instruction" && scenario.Level == "0" && !result.Select(r => r.Hash).SequenceEqual(reference!))
                throw new InvalidDataException($"Nötr talimat kontrolü tutmadı: {scenario.Label}");
            if (scenario.Group=="formation" && scenario.Label=="4-3-3" &&
                !result.Select(r=>r.Hash).SequenceEqual(reference!))
                throw new InvalidDataException("Aynı dizilişte mevki veya maç değişti");
            for (int i = 0; i < count; i++)
            {
                var (a,b) = teams[i];
                var (metrics,digest) = result[i];
                if (names == null)
                {
                    names = metrics.Keys.ToArray();
                    csv.WriteLine("group,variable,level,seed,club,opponent,startShape,startStyle,startMentality,hash," + string.Join(",",names));
                }
                if (!metrics.Keys.SequenceEqual(names)) throw new InvalidDataException("Ölçüm alanları uyuşmuyor.");
                csv.Write($"{scenario.Group},{scenario.Label},{scenario.Level},{41001+i},{a.Club.Id},{b.Club.Id},{a.Lineup.FormationName},{a.Tactic.Style},{a.Tactic.Mentality},{digest},");
                csv.WriteLine(string.Join(",", metrics.Values.Select(x => x.ToString("0.####", CultureInfo.InvariantCulture))));
            }
            csv.Flush();
            Console.WriteLine($"{scenario.Group} {scenario.Label} {scenario.Level}");
        }
        try
        {
            MatchSim.Diag = true;
            foreach (var scenario in Scenarios()) Batch(scenario);
            // Tek seferde yalnızca bir grup katsayıyı değiştir, paralel maçlar bitmeden geri yükleme.
            foreach (var mode in new[] { "Default", "NoGoalBrake", "NoShotBrake", "NoExtraMark", "NoBrakes" })
            {
                cfg.MatchStarGoalBrake = mode is "NoGoalBrake" or "NoBrakes" ? 0 : original.MatchStarGoalBrake;
                cfg.MatchStarShotBrake = mode is "NoShotBrake" or "NoBrakes" ? 0 : original.MatchStarShotBrake;
                cfg.MatchStarMarkPri = mode == "NoExtraMark" ? 0 : original.MatchStarMarkPri;
                cfg.MatchStarMarkReach = mode == "NoExtraMark" ? 0 : original.MatchStarMarkReach;
                cfg.MatchStarMarkTight = mode == "NoExtraMark" ? 0 : original.MatchStarMarkTight;
                Batch(new Scenario("star", mode, "0", t =>
                {
                    var p = t.Players.Single(p => t.Lineup.SlotOf(p.Id) == "STC");
                    foreach (var attr in new[] { Attr.Finishing, Attr.Composure, Attr.OffTheBall, Attr.Anticipation })
                        p.Attributes[attr] = 95;
                }));
            }
        }
        finally
        {
            MatchSim.Diag = diag;
            (cfg.MatchStarGoalBrake, cfg.MatchStarShotBrake, cfg.MatchStarMarkPri, cfg.MatchStarMarkReach, cfg.MatchStarMarkTight) = original;
        }
    }
}
