#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using UnityEditor;
using UnityEngine;

namespace SuperLig.Editor
{
    /// <summary>Gerçek MatchSim ile izole kontroller. Mevcut kayıt / oyun dünyası değiştirilmez.</summary>
    public static class MatchMovementChecks
    {
        private sealed class Fixture
        {
            public World World = new World(); public MatchTeamInput Home, Away;
        }

        [MenuItem("SuperLig/Checks/Match movement")]
        private static void RunChecks()
        {
            if (Application.isPlaying) { Debug.LogWarning("Stop Play mode before running the match movement checks."); return; }
            var config = GameConfig.Current; double injuryRate = config.MatchInjuryPerMille;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // Yerleşim denetiminde rastgele sakatlığı kapat; bitince aynı ayar geri gelir.
                config.MatchInjuryPerMille = 0;
                var cases = new[] { "4-2-3-1", "4-3-3", "4-4-2", "3-5-2" };
                for (int n = 0; n < cases.Length; n++)
                {
                    EditorUtility.DisplayProgressBar("Match movement checks", cases[n], (float)n / (cases.Length + 1));
                    var fixture = CreateFixture(cases[n]); int seed = 61005 + n;
                    var first = Run(fixture, new MatchSim(fixture.World) { KeepFrames = true }, seed, 900);
                    ValidateFrames(first);
                    var repeat = Run(fixture, new MatchSim(fixture.World) { KeepFrames = true }, seed, 900);
                    Require(Signature(first, true) == Signature(repeat, true), cases[n] + ": identical inputs changed the trajectory.");
                    var headless = Run(fixture, new MatchSim(fixture.World), seed, 900);
                    Require(Signature(first, false) == Signature(headless, false), cases[n] + ": keeping display frames changed the match.");
                    var reused = new MatchSim(fixture.World) { KeepFrames = true };
                    Run(fixture, reused, seed + 100, 300);
                    Run(fixture, reused, seed, 900);
                    Require(Signature(first, true) == Signature(reused, true), cases[n] + ": a previous match leaked into a new match.");
                    Debug.Log("[Match movement] " + cases[n] + ": " + Metrics(first));
                }
                CheckDecisions();
                CheckProgression();
                var shotTotals = new List<int>(); var passTotals = new List<int>(); int scoreless = 0, zeroShotTeams = 0;
                for (int n = 0; n < 8; n++)
                {
                    EditorUtility.DisplayProgressBar("Match movement checks", "Full match " + (n + 1) + "/8", 0.8f + 0.025f * n);
                    var fullFixture = CreateFixture("4-3-3"); var full = new MatchSim(fullFixture.World) { KeepFrames = true };
                    full.Begin(fullFixture.Home, fullFixture.Away, 62005 + n);
                    int steps = 0;
                    while (full.Step()) { Require(++steps < 13000, "The match did not finish."); }
                    Require(full.Done && full.Report.Events.Last().Type == MatchEventType.FullTime, "Missing full-time result.");
                    Require(full.Report.Players.Where(p => p.Played).All(p => Finite(p.EnergyEnd) && p.EnergyEnd >= 0 && p.EnergyEnd <= 100), "Invalid final player energy.");
                    ValidateFrames(full);
                    shotTotals.Add(full.Report.Stats.Sum(s => s.Shots));
                    passTotals.Add(full.PassStats(0).passes + full.PassStats(1).passes);
                    zeroShotTeams += full.Report.Stats.Count(s => s.Shots == 0);
                    if (full.Report.HomeGoals + full.Report.AwayGoals == 0) scoreless++;
                    Debug.Log("[Match attack] seed " + (62005 + n) + ": " + full.Report.Score + "; " + Metrics(full));
                }
                Debug.Log("[Match attack] 8 full matches: average total shots " + shotTotals.Average().ToString("0.0")
                    + ", range " + shotTotals.Min() + "-" + shotTotals.Max() + ", average total pass attempts " + passTotals.Average().ToString("0.0")
                    + ", zero-shot teams " + zeroShotTeams + "/16, 0-0 matches " + scoreless + "/8. These are observations, not a football-quality PASS.");
                Debug.Log("[Match movement] PASS: repeatability, frame/headless parity, reused engine, coordinates, ball ownership and full-time. "
                    + "Decision scenarios also passed. Elapsed " + watch.Elapsed.TotalSeconds.ToString("0.0") + "s. Watch an actual match to assess the football movement.");
            }
            catch (Exception e) { Debug.LogException(e); }
            finally { config.MatchInjuryPerMille = injuryRate; EditorUtility.ClearProgressBar(); }
        }

        private static MatchSim Run(Fixture fixture, MatchSim sim, int seed, int seconds)
        {
            sim.Begin(fixture.Home, fixture.Away, seed);
            while (sim.Time < seconds && sim.Step()) { }
            return sim;
        }

        private static Fixture CreateFixture(string formation)
        {
            var f = new Fixture();
            f.Home = CreateTeam(f.World, 1, formation, TacticStyle.ControlPossession, true);
            f.Away = CreateTeam(f.World, 2, "4-4-2", TacticStyle.Gegenpress, false);
            return f;
        }

        private static MatchTeamInput CreateTeam(World world, int team, string formation, TacticStyle style, bool home)
        {
            var club = new Club { Id = team, Name = "Check team " + team }; world.AddClub(club);
            var slots = Lineup.Formations.First(f => f.name == formation).slots;
            var lineup = new Lineup(); var players = new List<Player>();
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = Lineup.Slot(slots[i]);
                var p = new Player { Id = team * 100 + i, Name = "Check player " + team + " " + i,
                    Position = slot.Prefs[0], HeightCm = 181, Age = 25, Condition = 100, Sharpness = 80, Morale = Morale.Good };
                foreach (Attr attr in Enum.GetValues(typeof(Attr))) p.Attributes[attr] = 68;
                foreach (HiddenAttr attr in Enum.GetValues(typeof(HiddenAttr))) p.Hidden[attr] = 58;
                world.AddPlayer(p); world.MovePlayer(p, club); players.Add(p); lineup.Slots[p.Id] = slot.Code;
            }
            return new MatchTeamInput { Club = club, Name = club.Name, Home = home, Players = players, Lineup = lineup,
                Tactic = new Tactic { Style = style, Mentality = Mentality.Balanced, Familiarity = 100 } };
        }

        private static void ValidateFrames(MatchSim sim)
        {
            var ids = sim.FrameIds; Require(sim.Frames.Count > 100, "Missing movement frames."); double previous = -1;
            foreach (var frame in sim.Frames)
            {
                Require(frame.T > previous, "Frame times are not strictly increasing."); previous = frame.T;
                Require(frame.X.Length == ids.Count && frame.Y.Length == ids.Count, "Player/frame count mismatch.");
                Require(Finite(frame.BallX) && Finite(frame.BallY) && Finite(frame.BallZ), "Invalid ball coordinates.");
                for (int i = 0; i < ids.Count; i++)
                {
                    Require(Finite(frame.X[i]) && Finite(frame.Y[i]), "Invalid player coordinates.");
                    if (frame.X[i] < 0) continue;
                    Require(frame.X[i] <= MatchSim.L + 1 && frame.Y[i] >= -1 && frame.Y[i] <= MatchSim.W + 1, "Player escaped the pitch.");
                }
                if (frame.Holder < 0) continue;
                int holder = -1; for (int i = 0; i < ids.Count; i++) if (ids[i] == frame.Holder) holder = i;
                Require(holder >= 0 && frame.X[holder] >= 0, "The ball holder is not on the pitch.");
                double dx = frame.X[holder] - frame.BallX, dy = frame.Y[holder] - frame.BallY;
                Require(dx * dx + dy * dy <= 2.1 * 2.1, "The held ball lagged behind its player.");
            }
        }

        private static string Signature(MatchSim sim, bool frames)
        {
            using var memory = new MemoryStream();
            using (var writer = new BinaryWriter(memory, Encoding.UTF8, true))
            {
                var r = sim.Report; writer.Write(sim.Time); writer.Write(r.Score); writer.Write(r.Events.Count);
                foreach (var e in r.Events) { writer.Write(e.Second); writer.Write((int)e.Type); writer.Write(e.Team); writer.Write(e.PlayerId); writer.Write(e.OtherId); writer.Write(e.Success); writer.Write(e.Xg); writer.Write((int)e.Outcome); }
                for (int team = 0; team < 2; team++) { var p = sim.PassStats(team); writer.Write(p.passes); writer.Write(p.ok); writer.Write(r.Stats[team].Shots); writer.Write(r.Stats[team].Xg); }
                if (frames) foreach (var f in sim.Frames) { writer.Write(f.T); writer.Write(f.BallX); writer.Write(f.BallY); writer.Write(f.BallZ); writer.Write(f.Holder); writer.Write(f.Receiver); writer.Write(f.Kick); for (int i = 0; i < f.X.Length; i++) { writer.Write(f.X[i]); writer.Write(f.Y[i]); } }
            }
            using var hash = SHA256.Create(); return Convert.ToBase64String(hash.ComputeHash(memory.ToArray()));
        }

        private static string Metrics(MatchSim sim)
        {
            var ids = sim.FrameIds; double widths = 0, near = 0; int samples = 0, pairs = 0;
            foreach (var f in sim.Frames.Where(f => f.T >= 30 && f.Holder >= 0).Where((f, i) => i % 4 == 0))
                for (int team = 1; team <= 2; team++)
                {
                    var ix = Enumerable.Range(0, ids.Count).Where(i => ids[i] / 100 == team && ids[i] % 100 != 0 && f.X[i] >= 0).ToList();
                    if (ix.Count < 2) continue;
                    widths += ix.Max(i => f.Y[i]) - ix.Min(i => f.Y[i]); samples++;
                    foreach (int i in ix) { double min = 105; foreach (int j in ix) if (i != j) { double dx = f.X[i] - f.X[j], dy = f.Y[i] - f.Y[j]; min = Math.Min(min, Math.Sqrt(dx * dx + dy * dy)); } near += min; pairs++; }
                }
            var a = sim.PassStats(0); var b = sim.PassStats(1);
            var held = new int[2]; var thirds = new int[2]; var boxes = new int[2]; var advance = new double[2];
            var index = ids.Select((id, i) => new { id, i }).ToDictionary(p => p.id, p => p.i);
            foreach (var f in sim.Frames)
            {
                if (f.Holder < 0 || !index.TryGetValue(f.Holder, out int h)) continue;
                int team = f.Holder / 100 - 1;
                double x = team == 0 ? f.X[h] : MatchSim.L - f.X[h];
                held[team]++; advance[team] += x;
                if (x > 70) thirds[team]++;
                if (x > MatchSim.L - 16.5 && Math.Abs(f.Y[h] - 34) < 20.16) boxes[team]++;
            }
            string zones = string.Join(" / ", Enumerable.Range(0, 2).Select(team => held[team] == 0 ? "no possession"
                : "x " + (advance[team] / held[team]).ToString("0.0") + "m, final third " + (100.0 * thirds[team] / held[team]).ToString("0.0")
                    + "%, box " + (100.0 * boxes[team] / held[team]).ToString("0.0") + "%"));
            var kicks = new int[2]; var forward = new int[2]; var backward = new int[2]; var lengths = new double[2];
            foreach (var f in sim.Frames)
            {
                if (!f.Kick || f.Receiver < 0 || !index.TryGetValue(f.Receiver, out int r) || f.X[r] < 0) continue;
                int team = f.Receiver / 100 - 1; double dx = f.X[r] - f.BallX, dy = f.Y[r] - f.BallY;
                double advanceX = team == 0 ? dx : -dx; kicks[team]++; lengths[team] += Math.Sqrt(dx * dx + dy * dy);
                if (advanceX > 3) forward[team]++; else if (advanceX < -3) backward[team]++;
            }
            string directions = string.Join(" / ", Enumerable.Range(0, 2).Select(team => kicks[team] == 0 ? "no targeted passes"
                : "forward " + (100.0 * forward[team] / kicks[team]).ToString("0.0") + "%, backward "
                    + (100.0 * backward[team] / kicks[team]).ToString("0.0") + "%, length " + (lengths[team] / kicks[team]).ToString("0.0") + "m"));
            return "average team width " + (samples == 0 ? 0 : widths / samples).ToString("0.0") + "m, nearest teammate "
                + (pairs == 0 ? 0 : near / pairs).ToString("0.0") + "m, passes " + a.ok + "/" + a.passes + " and " + b.ok + "/" + b.passes
                + ", shots " + sim.Report.Stats[0].Shots + "-" + sim.Report.Stats[1].Shots + ", xG "
                + sim.Report.Stats[0].Xg.ToString("0.00") + "-" + sim.Report.Stats[1].Xg.ToString("0.00")
                + "; held-ball zones (home / away): " + zones + "; launch-to-receiver directions: " + directions + ".";
        }

        // Gerçek karar fonksiyonuna izole saha durumları verilir; oyunun dünyasına veya motor API'sine teşhis alanı eklenmez.
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static object Get(object target, string name) => target.GetType().GetField(name, Fields).GetValue(target);
        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Fields).SetValue(target, value);

        private static (MatchSim sim, object holder, List<object> players) SetUpScenario(int seed, int receivers, bool inBox)
        {
            var fixture = CreateFixture("4-3-3"); var sim = new MatchSim(fixture.World);
            sim.Begin(fixture.Home, fixture.Away, seed);
            var players = ((IEnumerable)Get(sim, "_all")).Cast<object>().ToList();
            var holder = players.First(p => (int)Get(p, "Team") == 0 && (int)Get(p, "Row") == 2);
            double hx = inBox ? 94 : 45; int kept = 0;
            foreach (var p in players)
            {
                int team = (int)Get(p, "Team"); bool gk = (bool)Get(p, "Gk");
                bool onPitch = team == 1 || gk || p == holder || kept < receivers;
                if (team == 0 && !gk && p != holder && onPitch) kept++;
                Set(p, "OnPitch", onPitch);
                double x = team == 0 ? (gk ? 7 : hx - 15) : (gk ? 103 : inBox ? 45 : 82);
                double y = gk ? 34 : 6 + ((int)Get(p, "Idx") % 11) * 5.5;
                if (p == holder) { x = hx; y = 34; }
                Set(p, "X", x); Set(p, "Y", y); Set(p, "TX", x); Set(p, "TY", y);
                Set(p, "VX", 0.0); Set(p, "VY", 0.0);
            }
            Set(sim, "_tm", 10.0);
            Set(sim, "_restart", Enum.Parse(Get(sim, "_restart").GetType(), "None"));
            typeof(MatchSim).GetMethod("Gain", Fields).Invoke(sim, new[] { holder, (object)false });
            Set(sim, "_turnoverAt", -100.0); Set(holder, "NextDecision", 0.0);
            var ball = Get(sim, "_b"); Set(ball, "X", hx); Set(ball, "Y", 34.0);
            return (sim, holder, players);
        }

        private static bool DecisionScenario(int seed, int receivers, bool inBox, out bool shot)
        {
            var scenario = SetUpScenario(seed, receivers, inBox); var sim = scenario.sim; var holder = scenario.holder;
            double hx = (double)Get(holder, "X");
            typeof(MatchSim).GetMethod("Decide", Fields).Invoke(sim, null);
            shot = sim.Report.Stats[0].Shots > 0;
            bool carrying = (bool)Get(holder, "Carrying");
            if (carrying) Require((double)Get(holder, "TX") > hx + 2, "An open-lane carry failed to advance.");
            return carrying;
        }

        private static void CheckDecisions()
        {
            int carries = 0, shots = 0;
            for (int n = 0; n < 64; n++)
            {
                bool four = DecisionScenario(63005 + n, 4, false, out _);
                bool eight = DecisionScenario(63005 + n, 8, false, out _);
                Require(four == eight, "Adding equivalent safe passes changed the carry decision.");
                if (four) carries++;
                DecisionScenario(64005 + n, 8, true, out bool shot); if (shot) shots++;
            }
            Require(carries >= 40, "An open forward corridor was ignored in favour of backward circulation.");
            Require(shots >= 60, "An unmarked close-range chance was repeatedly passed up.");
            Debug.Log("[Match decisions] PASS: open-lane carries " + carries + "/64; 4 vs 8 equivalent safe receivers gave the same action; clear close-range shots " + shots + "/64.");
        }

        private static void Place(object player, double x, double y)
        {
            Set(player, "X", x); Set(player, "Y", y); Set(player, "TX", x); Set(player, "TY", y);
            Set(player, "VX", 0.0); Set(player, "VY", 0.0);
        }

        private static void CheckProgression()
        {
            int forwardPasses = 0;
            for (int n = 0; n < 64; n++)
            {
                var s = SetUpScenario(65005 + n, 8, false);
                var receiver = s.players.First(p => p != s.holder && (int)Get(p, "Team") == 0
                    && (int)Get(p, "Row") == 2 && (bool)Get(p, "OnPitch"));
                Place(receiver, 60, 34);
                var defenders = s.players.Where(p => (int)Get(p, "Team") == 1 && !(bool)Get(p, "Gk")).Take(2).ToList();
                // Öndeki hat 2,8 m boş; topu tutanın arkasındaki baskı, açık ileri pası kapatmaz.
                Place(defenders[0], 53, 36.8); Place(defenders[1], 44.5, 34);
                var formerPasser = s.players.First(p => p != s.holder && p != receiver && (int)Get(p, "Team") == 0
                    && !(bool)Get(p, "Gk") && (bool)Get(p, "OnPitch"));
                Set(s.holder, "ReceivedFrom", ((Player)Get(formerPasser, "P")).Id); Set(s.holder, "ReceivedAt", s.sim.Time);
                typeof(MatchSim).GetMethod("Decide", Fields).Invoke(s.sim, null);
                if (Get(Get(s.sim, "_b"), "Receiver") == receiver) forwardPasses++;
            }
            Require(forwardPasses >= 40, "A usable forward pass corridor lost repeatedly to backward circulation.");
            var shape = SetUpScenario(66005, 9, false);
            for (int n = 0; n < 8; n++)
            {
                typeof(MatchSim).GetMethod("Behave", Fields).Invoke(shape.sim, null);
                Set(shape.sim, "_tm", shape.sim.Time + MatchSim.Dt);
            }
            var team = ((Array)Get(shape.sim, "_t")).GetValue(0); var support = (IDictionary)Get(team, "Support");
            object link = null;
            foreach (DictionaryEntry entry in support) if ((int)entry.Value == 2) link = entry.Key;
            Require(link != null && (double)Get(link, "SupportX") >= 50 && (double)Get(link, "TX") > 49,
                "The support triangle failed to offer a forward connection.");
            var striker = shape.players.First(p => (int)Get(p, "Team") == 0 && (int)Get(p, "Row") == 0);
            Require(!support.Contains(striker) && (double)Get(striker, "TX") > 55, "Build-up pulled the striker behind the ball.");
            Debug.Log("[Match progression] PASS: usable forward passes " + forwardPasses + "/64; an advanced support link and striker depth were preserved.");
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException("[Match movement] " + message); }
    }
}
#endif
