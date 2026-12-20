using System.Collections;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void CardRiskChanges(TextWriter output)
    {
        output.WriteLine("team,case,slot,changed,expected,subsLeft");
        var check = typeof(MatchSim).GetMethod("AutoSubs", StateFields)!;
        foreach (int team in new[] { 0, 1 })
        foreach (var scene in new[] { "risk", "clean", "oneFoul", "noCard", "angry", "calm", "human", "live", "early",
            "noWindow", "lastEarly", "lastLate", "chasing", "noSubs", "tiredBench", "recentSub", "recentWindow" })
        {
            var home = Team(fixtures[0].A); var away = Team(fixtures[0].B);
            (team == 0 ? home : away).Human = scene == "human";
            var sim = new MatchSim(world);
            sim.Begin(home, away, 246001);
            var t = ((object[])Read(sim, "_t"))[team];
            var ball = Read(sim, "_b");
            double now = sim.Report.FirstHalfSeconds + (scene == "early" ? 9d : scene is "lastLate" or "chasing" ? 34d : 20d) * 60;
            Set(sim, "_period", 1); Set(sim, "_tm", now);
            Set(ball, "State", Enum.Parse(Read(ball, "State").GetType(), scene == "live" ? "Held" : "Dead"));
            Set(ball, "Holder", null!);
            var squad = ((IEnumerable)Read(sim, "_all")).Cast<object>().Where(q => (int)Read(q, "Team") == team).ToArray();
            bool Playing(object p) => (bool)Read(p, "_on");
            var bench = ((IEnumerable)Read(t, "Bench")).Cast<object>().ToArray();
            foreach (var p in squad) Set(p, "Energy", !Playing(p) ? scene == "tiredBench" ? 45d : 100d : 80d);
            var p1 = squad.First(q => Playing(q) && (int)Read(q, "Row") is >= 2 and <= 4 && (string)Read(q, "Slot") != "GK" &&
                bench.Any(b => {
                    var slot = (string)Read(q, "Slot");
                    var sub = (Player)Read(b, "P");
                    var starter = (Player)Read(q, "P");
                    return !sub.IsGoalkeeper && (int)PositionFit.FamiliarityAtSlot(sub, slot) <= (int)Familiarity.Accomplished &&
                        PositionFit.BestAtSlot(sub, slot).ovr >= 0.90 * PositionFit.BestAtSlot(starter, slot).ovr;
                }));
            var rec = (PlayerMatch)Read(p1, "Rec");
            rec.Yellow = scene is "clean" or "noCard" ? 0 : 1;
            rec.Fouls = scene is "clean" or "oneFoul" ? 1 : scene is "calm" or "angry" ? 2 : 3;
            Set(p1, "Anger", scene == "angry" ? 0.8d : 0d);
            if (scene == "recentSub") rec.OnSecond = (int)now - 120;
            if (scene == "recentWindow") Set(t, "WindowAt", now - 120d);
            if (scene is "lastEarly" or "lastLate" or "chasing") Set(t, "WindowsLeft", 1);
            if (scene == "noWindow") Set(t, "WindowsLeft", 0);
            if (scene == "noSubs") Set(t, "SubsLeft", 0);
            if (scene == "chasing") { if (team == 0) sim.Report.AwayGoals = 1; else sim.Report.HomeGoals = 1; }
            int before = (int)Read(t, "SubsLeft");
            check.Invoke(sim, null);
            bool actual = !Playing(p1), expected = scene is "risk" or "lastLate" or "angry";
            int left = (int)Read(t, "SubsLeft");
            output.WriteLine($"{team},{scene},{rec.Slot},{actual},{expected},{left}");
            Expect(actual == expected && left == before - (expected ? 1 : 0), $"Kart riski {team} {scene}");
            Expect(squad.Count(Playing) == 11 && sim.Report.HomeGoals + sim.Report.AwayGoals == (scene == "chasing" ? 1 : 0), "Kadro ve skor");
        }
    }
}
