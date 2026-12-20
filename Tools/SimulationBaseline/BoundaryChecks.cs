using System.Collections;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Her iki uçta aynı yörüngeyi, maç motorunun kendi hareket ve gol kaydıyla sınar.
    void CheckBoundary(TextWriter output)
    {
        var (home, away) = fixtures[0];
        MatchReport? ownReport = null, crossReport = null;
        for (int team = 0; team < 2; team++)
        {
            int seed = 42000 + team;
            double dir = team == 0 ? 1 : -1;
            double X(double x) => team == 0 ? x : 105 - x;
            double Y(double y) => team == 0 ? y : 68 - y;
            MatchSim sim = null!;
            object ball = null!, attacker = null!, defender = null!, keeper = null!;
            object[] players = null!;
            double k = 1;
            void Call(string method, params object[] args) =>
                typeof(MatchSim).GetMethod(method, StateFields)!.Invoke(sim, args);
            double F(string key) => (double)Read(ball, key);
            int Id(object p) => ((PlayerMatch)Read(p, "Rec")).PlayerId;
            string Restart() => Read(sim, "_restart").ToString()!;
            bool State(string name) => Read(ball, "State").ToString() == name;
            void Check(string name, bool ok)
            {
                output.WriteLine(FormattableString.Invariant($"{team},{seed},{name},{X(F("X")):R},{Y(F("Y")):R},{(ok ? 1 : 0)}"));
                Expect(ok, $"boundary {name}/{team} {Restart()} x={X(F("X"))} y={Y(F("Y"))} z={F("Z")}");
            }
            void Start()
            {
                sim = new MatchSim(world);
                sim.Begin(Team(home), Team(away), seed);
                Set(sim, "_tm", 20.0);
                Set(sim, "_restart", Enum.Parse(Read(sim, "_restart").GetType(), "None"));
                k = (double)typeof(MatchSim).GetProperty("BallK", StateFields)!.GetValue(sim)!;
                ball = Read(sim, "_b");
                players = ((IEnumerable)Read(sim, "_all")).Cast<object>().ToArray();
                foreach (var p in players)
                {
                    Set(p, "X", X(5)); Set(p, "Y", Y(5));
                    Set(p, "X0", X(5)); Set(p, "Y0", Y(5));
                }
                object At(int t, string slot) => players.Single(p => (int)Read(p, "Team") == t && (string)Read(p, "Slot") == slot);
                attacker = At(team, "MCL"); defender = At(1-team, "MCL");
                keeper = At(1-team, "GK");
            }
            void Free(object player, double x, double y, double vx, double vy = 0, double z = 0, double vz = 0)
            {
                Call("TouchBall", player);
                Call("Loose", X(x), Y(y), dir*vx, dir*vy, (int)Read(player, "Team"), z, vz, 0);
                Set(ball, "RollDecel", 3.0);
            }
            void Move(double t) => Call("LooseMove", t/k);
            bool IsRestart(string kind, int side) => Restart()==kind && (int)Read(sim, "_restartTeam")==side &&
                State("Dead") && !(bool)Read(sim, "_pendingKickOff") && !sim.Report.Goals.Any();
            void Goal(object player, bool own, string name)
            {
                var r = sim.Report;
                var goal = r.Goals.Single();
                var kind = own ? MatchEventType.OwnGoal : MatchEventType.NonShotGoal;
                var item = sim.ScoreItems().Single(x => x.IsGoal);
                Check(name, goal.Type == kind && goal.Team == team && goal.PlayerId == Id(player) &&
                    goal.OtherId == -1 && goal.Xg == 0 && goal.Measurement == null &&
                    goal.IsGoalVisible(goal.At) && !goal.IsGoalVisible(goal.At - 0.01) && !goal.IsShotVisible(goal.At) &&
                    item.Team == team && item.PlayerId == Id(player) && item.Suffix == (own ? " (OG)" : "") &&
                    r.Stats[team].Goals == 1 && r.Stats[1-team].Goals == 0 &&
                    r.Players.Sum(x=>x.Goals) == (own ? 0 : 1) && r.Players.All(x=>x.Shots==0 && x.Assists==0) &&
                    r.Stats.All(s=>s.Shots==0 && s.OnTarget==0 && s.Xg==0) &&
                    State("Dead") && Restart()=="None" && (bool)Read(sim, "_pendingKickOff") &&
                    (int)Read(sim, "_restartTeam")==1-team);
                var wire = RoundTripReport(r);
                CheckStats(wire, seed);
                var g = wire.Goals.Single();
                Check(name + "Wire", g.Type==kind && g.Team==team && g.PlayerId==Id(player) &&
                    MatchSummary.From(wire).Teams.All(x=>x.Shots==0 && x.Xg==0));
                for (int n=1;n<=4;n++) { Set(sim, "_tm", 20.5+n*0.5); Call("UpdateBall"); }
                Check(name + "Once", r.Goals.Count()==1 && r.HomeGoals+r.AwayGoals==1 && Restart()=="None");
            }

            Start(); Free(attacker, 104.9, 34, 2.25);
            Move(0.1); // 0,210 m, topun arka kenarı tam çizgide
            Check("touching", State("Loose") && Math.Abs(X(F("X"))-105.11)<1e-8 && !sim.Report.Goals.Any());
            Move(0.001); Goal(attacker, false, "whole");
            Start(); Free(attacker, 105.02, 34, -4);
            Move(0.1); Check("partialReturn", State("Loose") && X(F("X"))<105);
            Start(); Free(attacker, 101, 38.1, 46);
            Move(0.5); Check("outsideNet", IsRestart("GoalKick",1-team));
            Start(); Free(defender, 101, 38.1, 46);
            Move(0.5); Check("outsideCorner", IsRestart("Corner",team));
            Start(); Free(attacker, 101, 34, 46, 0, 2.85);
            Move(0.5); Check("aboveBar", IsRestart("GoalKick",1-team));
            Start(); Free(attacker, 103, 34, 32, 0, 2.39);
            Move(0.2); Check("barReturn", State("Loose") && dir*F("VX")<0 && X(F("X"))<104);
            Start(); Free(attacker, 103, 37.72, 32);
            Move(0.2); Check("postReturn", State("Loose") && dir*F("VX")<0 && X(F("X"))<104);
            Start(); Free(attacker, 103, 37.57, 32);
            Move(0.2); Goal(attacker, false, "postInside");
            Start(); Free(attacker, 103, 37.87, 32);
            Move(0.2); Check("postOutside", IsRestart("GoalKick",1-team));
            Start(); Free(attacker, 103, 37.72, 32);
            Move(0.07); Move(0.13);
            double split = X(F("X"));
            Start(); Free(attacker, 103, 37.72, 32);
            Move(0.2); Check("stepSplit", Math.Abs(X(F("X"))-split)<1e-6);
            Start(); Free(attacker, 104, 66, 40, 40);
            Move(0.5); Check("endBeforeTouch", IsRestart("GoalKick",1-team));
            Start(); Free(attacker, 103, 67, 40, 40);
            Move(0.5); Check("touchBeforeEnd", IsRestart("ThrowIn",1-team) &&
                Math.Abs(X((double)Read(sim,"_restartX"))-104)<1e-7);
            Start(); Free(attacker, 100, 67, 20, 40);
            Move(0.5); Check("throwLocation", IsRestart("ThrowIn",1-team) &&
                Math.Abs(X((double)Read(sim,"_restartX"))-100.555)<1e-6);
            Start(); Free(attacker, 104, 34, 40, 0, 2.18, 0);
            Move(0.5); Goal(attacker, false, "belowBar");
            Start(); Free(defender, 104, 34, 15);
            Move(0.5); Goal(defender, true, "own");
            Start(); Free(keeper, 104, 34, 15);
            Move(0.5); Goal(keeper, true, "keeper");
            // Kurtarıştan çıkan gerçek topun son dokunuşu şutörde kalmamalı.
            Start(); Set(sim,"_lastShotTeam",team); Set(sim,"_saveKind",2);
            Set(ball,"X",X(104)); Set(ball,"Y",Y(34)); Set(ball,"LastTeam",team);
            Set(ball,"Outcome",ShotOutcome.Saved); Call("TouchBall",attacker);
            Call("ShotLanded");
            Check("keeperParryTouch",State("Loose") && Read(sim,"_lastTouch")==keeper && (int)Read(ball,"LastTeam")==1-team);
            Set(ball,"VX",dir*12*k); Set(ball,"VY",0.0); Set(ball,"VZ",0.0);
            Move(0.2); Goal(keeper,true,"keeperParryOwn");
            Start(); Call("BeginDelivery", attacker, true); Free(attacker,104,34,10);
            Move(0.5); Check("indirect", IsRestart("GoalKick",1-team));
            Start(); Call("BeginDelivery", defender, false); Free(defender,104,34,10);
            Move(0.5); Check("directOwn", IsRestart("Corner",team));
            Start(); Call("BeginDelivery", attacker, true); Free(keeper,104,34,10);
            Move(0.5); Goal(keeper,true,"secondTouch");
            Start(); Call("BeginDelivery", attacker, false); Free(attacker,104,34,10);
            Move(0.5); Goal(attacker,false,"directAllowed");
            Start(); Free(attacker,104,34,10);
            Set(sim,"_lateP",attacker); Set(sim,"_lateX",X(90)); Set(sim,"_lateY",Y(34));
            Move(0.5); Check("lateFlag",IsRestart("FreeKick",1-team) && (bool)Read(sim,"_indirect"));

            void Pass(object p, bool thrown=false)
            {
                Call("TouchBall",p);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Passer",p); Set(ball,"LastTeam", (int)Read(p,"Team"));
                Set(ball,"FX0",X(98)); Set(ball,"FY0",Y(34)); Set(ball,"FX1",X(106)); Set(ball,"FY1",Y(34));
                Set(ball,"FT0",20.0); Set(ball,"FT1",20.5); Set(ball,"Throw",thrown);
                Set(ball,"PassFlight",true); Set(sim,"_tm",20.5);
                Call("FlightTick"); Call("FlightResolve");
            }
            Start(); Set(keeper,"X0",X(104.8)); Set(keeper,"X",X(104.8));
            Set(keeper,"Y0",Y(34)); Set(keeper,"Y",Y(34)); Set(ball,"Receiver",keeper);
            Pass(defender); Check("keeperBeforeLine",!sim.Report.Goals.Any() && State("Held") &&
                Read(ball,"Holder")==keeper && !(bool)Read(keeper,"GkHands"));
            Start(); Set(keeper,"X",X(102)); Set(keeper,"Y",Y(34));
            Free(attacker,97,34,32); Move(0.5);
            Check("keeperBetweenSamples",State("Held") && Read(ball,"Holder")==keeper && !sim.Report.Goals.Any());
            Start(); Pass(defender); Goal(defender,true,"backPass");
            if (team == 0) ownReport = RoundTripReport(sim.Report);
            Start(); Pass(attacker); Goal(attacker,false,"passGoal");
            if (team == 1) crossReport = RoundTripReport(sim.Report);
            Start(); Call("BeginDelivery",attacker,true); Pass(attacker,true);
            Check("throwDirect",IsRestart("GoalKick",1-team));

            Start(); Free(attacker,50,34,0);
            Set(attacker,"X",X(30)); Set(attacker,"Y",Y(34)); Set(sim,"_tm",36.0);
            Call("TryLoosePickup"); Call("RecoverLooseBall");
            Check("noRemoteGain", State("Loose") && sim.LooseRecoveries==1 && (double)Read(attacker,"TX")==X(50));
            Set(attacker,"X",X(49)); Call("TryLoosePickup");
            Check("inReach", State("Held") && Read(ball,"Holder")==attacker && sim.UnreachableBalls==0);
            Start(); Free(attacker,50,34,0); Set(sim,"_tm",51.0);
            Call("RecoverLooseBall"); Call("RecoverLooseBall");
            Check("unreachable", State("Loose") && sim.UnreachableBalls==1 && sim.LastUnreachableAt==51);
        }
        CheckBoundarySave(ownReport!, crossReport!);
        output.WriteLine("0,42000,scoreTableSave,1,0,1");
    }

    void CheckBoundarySave(MatchReport own, MatchReport cross)
    {
        var session = new GameSession(world,occupiedSeats:1);
        var w = session.World;
        int a = fixtures[0].A.Id, b = fixtures[0].B.Id;
        var day = w.Calendar.Today;
        Match Apply(MatchReport r, int offset)
        {
            var m = new Match { HomeClubId=a, AwayClubId=b, Date=day.AddDays(offset), Competition=CompetitionKind.Friendly };
            w.Friendlies.Add(m);
            typeof(GameSession).GetMethod("ApplyResult",StateFields)!.Invoke(session,new object[]{m,r});
            return m;
        }
        int responsible = own.Goals.Single().PlayerId;
        int before = w.GetPlayer(responsible).Goals;
        var game = Apply(own,0);
        var table = LeagueMoves.Table(w,new[]{a,b},new[]{game});
        Expect(table[0].ClubId==a && table[0].GF==1 && table[0].Pts==3 && table[1].GA==1 &&
            table[1].Pts==0 && w.GetPlayer(responsible).Goals==before,"Own goal standings");
        Apply(cross,1);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        Match ReadBack(Match input)
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            typeof(SaveGame).GetMethod("WriteMatch",flags)!.Invoke(null,new object[]{writer,input});
            writer.Flush(); bytes.Position = 0;
            using var reader = new BinaryReader(bytes);
            var loaded = (Match)typeof(SaveGame).GetMethod("ReadMatch",flags)!.Invoke(null,new object[]{reader,158})!;
            Expect(bytes.Position==bytes.Length,"End of match record");
            return loaded;
        }
        var results = w.Friendlies.TakeLast(2).Select(ReadBack).ToArray();
        var og = results[0].Goals.Single(); var normal = results[1].Goals.Single();
        Expect(og.OwnGoal && !og.NonShotGoal && !og.Penalty && og.ClubId==a && og.PlayerId==responsible && og.AssistId==-1 &&
            !normal.OwnGoal && normal.NonShotGoal && normal.ClubId==b && !normal.Penalty && normal.AssistId==-1 &&
            results.All(m=>m.Summary.Teams.All(t=>t.Xg==0 && t.Shots==0)), "Goal data after reload");
    }
}
