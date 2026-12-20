using System.Collections;
using System.Reflection;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Yalnız yerleşim ve vuruş koşulları sabit. Uçuş, kesme ve sekme motorun kendi adımları.
    public void BallEleven(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other,pass");
        var failures = new Dictionary<string, int>();
        int cuts = 0, posts = 0, blocks = 0, returns = 0;
        for (int team = 0; team < 2; team++)
        for (int n = 0; n < count; n++)
        {
            int seed = 211001 + n;
            double dir = team == 0 ? 1 : -1;
            double X(double v) => team == 0 ? v : 105 - v;
            double Y(double v) => team == 0 ? v : 68 - v;
            var a = Team(fixtures[0].A);
            var b = Team(fixtures[0].B);
            MatchSim sim = null!;
            object ball = null!, defender = null!, passer = null!;
            double k = 0;
            void Call(string name, params object[] args) =>
                typeof(MatchSim).GetMethod(name, StateFields)!.Invoke(sim, args);
            double F(string name) => (double)Read(ball, name);
            void Check(string scene, double v, double w, bool ok)
            {
                ok &= double.IsFinite(v) && double.IsFinite(w);
                output.WriteLine($"{team},{seed},{scene},{v:R},{w:R},{(ok ? 1 : 0)}");
                if (!ok) failures[scene] = failures.GetValueOrDefault(scene) + 1;
            }
            void Place(object p, double x, double y)
            {
                Set(p, "X0", X(x)); Set(p, "Y0", Y(y)); Set(p, "X", X(x)); Set(p, "Y", Y(y));
            }
            void Start(double distance, double seconds, string kind)
            {
                sim = new MatchSim(world);
                sim.Begin(a, b, seed);
                Set(sim, "_tm", 20.0);
                Set(sim, "_restart", Enum.Parse(Read(sim, "_restart").GetType(), "None"));
                k = (double)typeof(MatchSim).GetProperty("BallK", StateFields)!.GetValue(sim)!;
                var all = ((IEnumerable)Read(sim, "_all")).Cast<object>().ToArray();
                foreach (var p in all) Place(p, 5, 5);
                object Midfield(int side) => all.Single(p => (int)Read(p, "Team") == side && (string)Read(p, "Slot") == "MCL");
                passer = Midfield(team); defender = Midfield(1 - team);
                Place(passer, 25, 34);
                ball = Read(sim, "_b");
                Set(ball, "State", Enum.Parse(Read(ball, "State").GetType(), "Flight"));
                Set(ball, "Passer", passer); Set(ball, "LastTeam", team);
                Set(ball, "FX0", X(25)); Set(ball, "FY0", Y(34));
                Set(ball, "FX1", X(25 + distance)); Set(ball, "FY1", Y(34));
                Set(ball, "FT0", 20.0); Set(ball, "FT1", 20 + seconds);
                Set(ball, "Lofted", kind != "chip" && kind != "ground");
                Set(ball, "Chip", kind == "chip"); Set(ball, "Throw", kind == "throw");
                Set(ball, "IsCross", kind == "cross" || kind == "corner");
                Set(ball, "CrossBend", kind == "corner" ? 0.04 : 0.0);
            }
            void Tick(double seconds)
            {
                Set(sim, "_tm", 20 + seconds);
                Call("FlightTick");
            }

            if (n == 0)
            {
                Start(10, 1, "throw");
                Set(ball, "State", Enum.Parse(Read(ball, "State").GetType(), "Held"));
                Set(ball, "Holder", passer); Set(passer, "Throwing", true);
                Call("SyncBallPosition");
                double hand = F("Z");
                var target = ((IEnumerable)Read(sim, "_all")).Cast<object>().Single(p =>
                    (int)Read(p, "Team") == team && (string)Read(p, "Slot") == "MCR");
                Place(target, 35, 34);
                Call("Throw", passer, target); Call("SyncBallPosition");
                Check("throwRelease", hand, F("Z"), hand > 1.7 && hand < 2.4 && F("Z") == hand);

                foreach (var (kind, metres, speed) in new (string, double, double)[] {
                    ("throw", 10, 9), ("throw", 25, 9), ("loft", 40, 16), ("chip", 24, 16),
                    ("cross", 22, 16), ("corner", 30, 16), ("clearance", 50, 15), ("ground", 15, 18) })
                {
                    double duration = metres / (speed * k);
                    Start(metres, duration, kind);
                    double peak = 0, last = 0, slope = 0, lateral = 0;
                    bool falling = false, valid = true;
                    for (int i = 0; i <= 100; i++)
                    {
                        Tick(i == 100 ? duration : duration * i / 100);
                        double h = F("Z");
                        if (h < last) falling = true;
                        if (falling && h > last || h < -1e-8 || !double.IsFinite(h)) valid = false;
                        if (i == 50) lateral = Y(F("Y")) - 34;
                        if (i == 100) slope = (last - h) * 100 / (duration * k);
                        peak = Math.Max(peak, h); last = h;
                    }
                    string name = kind + metres;
                    Check(name, peak, lateral, valid && last < 1e-6 && Math.Abs(X(F("X")) - 25 - metres) < 1e-6 &&
                        Math.Abs(Y(F("Y")) - 34) < 1e-6 && (kind == "corner" ? Math.Abs(lateral - 1.2) < 1e-6 : lateral == 0) &&
                        (kind == "ground" ? peak < 0.4 : peak >= 2 && peak <= 5.01));
                    Call("FlightResolve");
                    double ratio = F("VZ") / k / slope, side = F("VY") / F("VX");
                    Check(name + "Land", ratio, side, Read(ball, "State").ToString() == "Loose" &&
                        (kind == "ground" ? F("VZ") == 0 : Math.Abs(ratio - 0.55) < 0.012) &&
                        Math.Abs(side - (kind == "corner" ? -0.16 : 0)) < 1e-6);
                }
                // Top ilk yarım saniyenin sonunda yere tam değdiğinde sonraki sekme kaybolmamalı.
                foreach (double gap in new[] { 0.0, 0.01 })
                {
                    Start(10, 1, "ground");
                    Set(ball, "State", Enum.Parse(Read(ball, "State").GetType(), "Loose"));
                Set(ball, "Z", gap); Set(ball, "VZ", 9.81 * k * 0.25);
                    Call("LooseMove", 0.5 / k);
                    Call("LooseMove", 0.1 / k);
                    Check("bounceBoundary", F("Z"), F("VZ"), F("Z") > 0.07 && F("Z") < 0.10 && F("VZ") > 0);
                }
            }

            foreach (bool high in new[] { true, false })
            {
                // Adım sonunda top yerde. Savunmacının hizasında ise iki farklı yükseklikte.
                Start(40, 2, "loft");
                Place(defender, high ? 58 : 63, 34);
                Tick(2);
                Call("FlightResolve");
                bool cut = (int)Read(sim, "_intercept") >= 0;
                if (!high && cut) cuts++;
                Check(high ? "overhead" : "reachable", cut ? 1 : 0, X(F("X")), !high || !cut);
            }

            foreach (string scene in new[] { "empty", "behind", "near", "far" })
            {
                Start(20, 1, "ground");
                Set(sim, "_lastGoalTm", -1000.0);
                Set(ball, "State", Enum.Parse(Read(ball, "State").GetType(), "Held"));
                Set(ball, "Holder", passer);
                Place(passer, 85, 34);
                Set(ball, "X", X(85)); Set(ball, "Y", Y(34));
                double x = scene == "near" ? 87 : scene == "far" ? 92 : scene == "behind" ? 83.5 : 5;
                Place(defender, x, scene == "empty" ? 5 : 34);
                Call("Shoot", passer, ChanceType.BoxShot, null!);
                Check("pending", F("FT0"), F("FT1"), sim.CurrentShot != null && sim.Report.Stats[team].Shots == 0);
                ResolveTestShot(sim);
                var ev = sim.Report.Events.Single(e => e.Measurement != null);
                var m = ev.Measurement;
                bool post = ev.Outcome == ShotOutcome.Post, block = ev.Outcome == ShotOutcome.Blocked;
                double gap = Math.Sqrt(Math.Pow(X(m.ContactX) - x, 2) + Math.Pow(Y(m.ContactY) - 34, 2));
                bool eligible = scene is "near" or "far";
                Check(scene, block ? 1 : 0, block ? gap : 0, !block || eligible && gap <= 0.381 &&
                    m.ContactPlayerId == ((PlayerMatch)Read(defender, "Rec")).PlayerId);
                if (!block && !post) continue;
                if (post) posts++; else blocks++;
                bool free = Read(ball, "State").ToString() == "Loose";
                double vx = dir * F("VX") / k, vy = dir * F("VY") / k;
                double speed = Math.Sqrt(vx * vx + vy * vy);
                double remaining = (double)Read(sim, "_landRem");
                string kind = post ? "post" : "block";
                if (post && !free)
                {
                    Check("postExit", X(m.ContactX), Y(m.ContactY), Read(sim, "_restart").ToString() == "GoalKick");
                    continue;
                }
                double jump = Math.Abs(F("X") - m.ContactX) + Math.Abs(F("Y") - m.ContactY) + Math.Abs(F("Z") - m.ContactZ);
                Check(kind + "Contact", jump, m.ContactZ, free && jump < 1e-5 && m.ContactZ >= 0 &&
                    Math.Abs(remaining - ((double)Read(sim,"_tm") - m.Arrival)) < 1e-6 &&
                    (int)Read(ball, "LastTeam") == (post ? team : 1 - team));
                Check(kind + "Direction", vx, vy, speed > 0 && speed < 34);
                if (vx < 0) returns++;
                double before = X(F("X"));
                Call("LooseMove", 0.01 / k);
                if (Read(ball,"State").ToString()=="Loose" && vx < 0)
                    Check(kind + "Return", before, X(F("X")), X(F("X")) < before);
            }
        }
        if (count >= 64 && (posts == 0 || blocks == 0 || returns == 0)) failures["coverage"] = 1;
        if (cuts == 0) failures["reachable"] = 2 * count;
        CheckBoundary(output);
        Expect(failures.Count == 0, string.Join(", ", failures.Select(p => p.Key + "=" + p.Value)));
    }
}
