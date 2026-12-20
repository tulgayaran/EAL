using System.Collections;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Diğer bağımsız teknik testlerde saha dizilimini sabit tutarak gerçek uçuş kodunu çalıştır.
    static void ResolveTestShot(MatchSim sim, Action<int>? move = null)
    {
        var players = ((IEnumerable)Read(sim, "_all")).Cast<object>().ToArray();
        var tick = typeof(MatchSim).GetMethod("FlightTick", StateFields)!;
        var resolve = typeof(MatchSim).GetMethod("FlightResolve", StateFields)!;
        for (int n = 0; n < 40 && sim.CurrentShot != null; n++)
        {
            foreach (var p in players) { Set(p, "X0", Read(p, "X")); Set(p, "Y0", Read(p, "Y")); }
            Set(sim, "_tm", (double)Read(sim, "_tm") + 0.5);
            tick.Invoke(sim, null);
            move?.Invoke(n);
            resolve.Invoke(sim, null);
        }
        Expect(sim.CurrentShot == null, "unfinished shot");
    }

    void CheckShotContacts()
    {
        foreach (int team in new[] { 0, 1 })
        {
            var saves = new HashSet<int>();
            int corners = 0;
            foreach (string scene in new[] { "intercept", "late", "outside", "noHands", "body", "down", "high", "postL",
                "postR", "bar", "inside", "offside", "whistle", "keeper" })
            for (int seed = 1; seed <= (scene == "keeper" ? 64 : 1); seed++)
            {
                string label = $"contact {team}/{scene}/{seed}";
                var sim = new MatchSim(world) { KeepFrames = true };
                sim.Begin(Team(fixtures[0].A), Team(fixtures[0].B), 457000 + seed);
                var r = sim.Report;
                var b = Read(sim, "_b");
                var players = ((IEnumerable)Read(sim, "_all")).Cast<object>().ToArray();
                object At(int side, string slot) => players.Single(p => (int)Read(p, "Team") == side && (string)Read(p, "Slot") == slot);
                double X(double x) => team == 0 ? x : 105 - x;
                void Put(object p, double x, double y)
                {
                    Set(p, "X", X(x)); Set(p, "Y", y); Set(p, "TX", X(x)); Set(p, "TY", y);
                    Set(p, "VX", 0.0); Set(p, "VY", 0.0);
                }
                foreach (var p in players) Put(p, 12, 6);
                var striker = At(team, "STC"); var defender = At(1-team, "DCL");
                var keeper = At(1-team, "GK"); var assist = At(team, "MCL");
                double spot = scene is "noHands" or "body" ? 76 : 88;
                Put(striker, spot, 34);
                if (spot == 76) Put(keeper, 85, scene == "body" ? 34 : 34.70);
                if (scene is "intercept" or "late") Put(defender, 101, 37);
                if (scene is "keeper" or "down" or "high") Put(keeper, 103, 34);
                if (scene == "outside") Put(keeper, 103, 40);
                if (scene == "down") Set(keeper, "DownUntil", 23.0);
                Set(sim, "_restart", Enum.Parse(Read(sim, "_restart").GetType(), "None"));
                double t = scene == "whistle" ? r.TotalSeconds - 0.5 : 20;
                if (scene == "whistle") { Set(sim, "_period", 1); Set(sim, "_halfTime", true); }
                if (scene == "offside") Set(sim, "_lateP", striker);
                Set(sim, "_tm", t);
                Set(b, "State", Enum.Parse(Read(b, "State").GetType(), "Held"));
                Set(b, "Holder", striker); Set(b, "LastTeam", team);
                Set(b, "X", X(spot)); Set(b, "Y", 34.0);
                PlayerMatch R(object p) => (PlayerMatch)Read(p, "Rec");
                var stats = r.Stats[team];
                var sp = R(striker).Points; var ap = R(assist).Points; var kp = R(keeper).Points;
                double mood = (double)Read(striker, "Mood");
                bool Untouched() => stats.Shots == 0 && stats.Goals == 0 && stats.Xg == 0 &&
                    R(striker).Points == sp && R(assist).Points == ap && R(keeper).Points == kp &&
                    R(striker).Goals == 0 && R(assist).Assists == 0 && (double)Read(striker,"Mood") == mood &&
                    !r.Events.Any(e => e.Measurement != null) && r.HomeGoals + r.AwayGoals == 0;
                typeof(MatchSim).GetMethod("Shoot", StateFields)!.Invoke(sim, new object[] { striker, ChanceType.BoxShot, assist });
                var intent = sim.CurrentShot!;
                Expect(intent != null && intent.Id == 1 && intent.KickedAt == t && Untouched(), label + " early");
                // Sabit hedef yalnız bu yalıtılmış sahnede kullanılır. Temas ve sonuç motor tarafından bulunur.
                double y = scene switch { "postL" => 30.28, "postR" => 37.72, "inside" => 37.59, _ => 34 };
                double z = scene == "bar" ? 2.39 : scene == "high" ? 4 : 0.6;
                Set(b, "FY1", y); Set(b, "FT1", t + 1.0);
                Set(intent!, "<AimY>k__BackingField", y); Set(intent!, "<AimHeight>k__BackingField", z);
                Set(Read(sim, "_shot"), "Arc", 0.10);
                if (scene == "whistle")
                {
                    sim.Step();
                    Expect(!sim.Done && Untouched(), label + " premature whistle");
                    for (int i = 0; i < 20 && !sim.Done; i++) sim.Step();
                    Expect(sim.Done && sim.CurrentShot == null, label + " finish");
                }
                else ResolveTestShot(sim, n => {
                    if (n == 1 && (scene == "late" || scene == "intercept"))
                        Put(defender, 101, scene == "late" ? 34.0 : 31.5);
                });
                typeof(MatchSim).GetMethod("FlightResolve", StateFields)!.Invoke(sim, null);
                if (scene == "offside")
                {
                    Set(sim, "_tm", t + 4.0);
                    typeof(MatchSim).GetMethod("LateOffsideTick", StateFields)!.Invoke(sim, null);
                    Expect(Untouched() && r.Events.Count(e => e.Type == MatchEventType.Offside && e.Success) == 1, label);
                    continue;
                }
                var ev = r.Events.Single(e => e.Measurement != null);
                var m = ev.Measurement;
                Expect(m.Intent == intent && stats.Shots == 1 && stats.Xg == intent!.Xg && ev.At == m.Arrival &&
                    m.Arrival > t && !ev.IsShotVisible(m.Arrival - 1e-5) && ev.IsShotVisible(m.Arrival), label + " identity");
                if (scene == "body")
                    Expect(ev.Outcome == ShotOutcome.Blocked && m.ContactPlayerId == R(keeper).PlayerId && R(keeper).Saves == 0, label);
                else if (scene == "intercept")
                    Expect(ev.Outcome == ShotOutcome.Blocked && m.ContactPlayerId == R(defender).PlayerId &&
                        m.Arrival > t + 0.5 && X(m.ContactX) < 101 && stats.Goals == 0, label);
                else if (scene == "keeper")
                {
                    int kind = (int)Read(sim, "_saveKind"); saves.Add(kind);
                    Expect(ev.Outcome == ShotOutcome.Saved && m.ContactPlayerId == R(keeper).PlayerId &&
                        R(keeper).Saves == 1 && Read(b, "State").ToString() == (kind == 0 ? "Held" : "Loose"), label);
                    if (kind != 0) Expect((double)Read(b, "Z") == m.ContactZ, label + " height");
                    if (kind == 1)
                    {
                        var step = typeof(MatchSim).GetMethod("LooseMove", StateFields)!;
                        for (int i = 0; i < 240 && Read(b, "State").ToString() == "Loose"; i++)
                            step.Invoke(sim, new object[] { 0.05 });
                        // Zayıf bir çelme çizgiye ulaşmadan durabilir. Çıkarsa son temas kalecinindir.
                        if (Read(sim, "_restart").ToString() == "Corner")
                        {
                            corners++;
                            Expect((int)Read(sim, "_restartTeam") == team, label + " corner");
                        }
                        else Expect(Read(b, "State").ToString() == "Loose" && X((double)Read(b, "X")) <= 105.11 &&
                            (double)Read(b, "VX") == 0 && (double)Read(b, "VY") == 0, label + " stopped tip");
                    }
                }
                else if (scene == "high") Expect(ev.Outcome == ShotOutcome.Missed && R(keeper).Saves == 0, label);
                else if (scene is "postL" or "postR" or "bar")
                    Expect(ev.Outcome == ShotOutcome.Post && (scene == "bar" ? m.ContactZ > 2.2 :
                        Math.Sign(m.ContactY - 34) == Math.Sign(y - 34)) && (double)Read(b, "VX") * (team == 0 ? 1 : -1) < 0, label);
                else
                    Expect(ev.Outcome == ShotOutcome.Goal && X(m.ContactX) >= 105.10999 && stats.Goals == 1 &&
                        r.Goals.Count() == 1 && R(assist).Assists == 1 && R(striker).Goals == 1 && R(keeper).Saves == 0 &&
                        sim.ScoreItems(m.Arrival - 1e-5).Count == 0 && sim.ScoreItems(m.Arrival).Count == 1,
                        label + " goal, assist and reveal");
                Expect(r.Events.Zip(r.Events.Skip(1)).All(pair => pair.First.At <= pair.Second.At), label + " order");
                if (scene == "whistle") Expect(sim.Frames.Count(f => f.Impact == m) == 1, label + " replay");
            }
            Expect(corners > 0 && saves.SetEquals(new[] { 0, 1, 2 }), "catch, tip and parry");
        }
    }
}
