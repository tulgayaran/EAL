using System.Collections;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Her senaryoda aynı tohumlar. Yalnız simülasyondaki oyuncunun beceri kopyası değişir.
    public void FinishingDecisions(TextWriter output)
    {
        output.WriteLine("side,case,samples,shots,passes,shotUtility,passUtility");
        var decide = typeof(MatchSim).GetMethod("Decide", StateFields)!;
        var header = typeof(MatchSim).GetMethod("HeaderChance", StateFields)!;
        var a = Team(fixtures[0].A); var b = Team(fixtures[0].B);
        int samples = Math.Max(128, count);
        foreach (int team in new[] { 0, 1 })
        {
            var totals = new Dictionary<string, (int shots, int passes, double utility)>();
            foreach (var scene in new[] { "close", "far", "farWeak", "farHasty", "corner", "cornerFar", "solo", "square", "selfish", "behindKeeper", "marked", "offside", "worse" })
            {
                double dir = team == 0 ? 1 : -1;
                double X(double x) => team == 0 ? x : 105 - x;
                double Y(double y) => team == 0 ? y : 68 - y;
                int shots = 0, passes = 0;
                double u = 0, v = 0;
                for (int n = 0; n < samples; n++)
                {
                    var sim = new MatchSim(world);
                    sim.Begin(a, b, 248001 + n);
                    Set(sim, "_tm", 60.0);
                    Set(sim, "_restart", Enum.Parse(Read(sim, "_restart").GetType(), "None"));
                    var ball = Read(sim, "_b");
                    var all = ((IEnumerable)Read(sim, "_all")).Cast<object>().ToArray();
                    object At(int side, string slot) => all.Single(p => (int)Read(p, "Team") == side && (string)Read(p, "Slot") == slot);
                    void Place(object p, double x, double y)
                    {
                        Set(p, "X", X(x)); Set(p, "Y", Y(y)); Set(p, "VX", 0.0); Set(p, "VY", 0.0);
                        Set(p, "FaceX", dir); Set(p, "FaceY", 0.0);
                    }
                    var h = At(team, "STC"); var mate = At(team, "MCL"); var keeper = At(1 - team, "GK");
                    foreach (var p in all) Place(p, (int)Read(p, "Team") == team ? 10 : 62, 4);
                    var skills = ((Attributes)Read(h, "A")).Clone();
                    skills[Attr.Heading] = scene == "farWeak" ? 20 : 90;
                    skills[Attr.Decisions] = scene == "farHasty" ? 20 : 90;
                    skills[Attr.Teamwork] = scene == "selfish" ? 20 : 90;
                    skills[Attr.Vision] = 90;
                    Set(h, "A", skills);
                    Set(h, "ReceivedAt", 57.0); Set(h, "NextDecision", 60.0); Set(h, "RoundCd", 65.0);
                    Set(ball, "LastTeam", team);
                    if (scene is "close" or "far" or "farWeak" or "farHasty" or "corner" or "cornerFar")
                    {
                        double target = scene is "close" or "corner" ? 98 : 89;
                        Place(h, target, 34); Place(keeper, 103, 34);
                        Set(ball, "X", X(target)); Set(ball, "Y", Y(34));
                        Set(ball, "IsCross", true); Set(ball, "Lofted", true); Set(ball, "DeliveryMul", 1.0);
                        Set(ball, "Chance", scene.StartsWith("corner") ? ChanceType.Corner : ChanceType.Header);
                        Set(ball, "State", Enum.Parse(Read(ball, "State").GetType(), "Flight"));
                        if ((bool)header.Invoke(sim, new[] { h })!) shots++;
                        continue;
                    }
                    Place(h, 98, 41);
                    Place(keeper, scene == "behindKeeper" ? 96 : 100, 39);
                    if (scene != "solo") Place(mate, scene == "offside" ? 101 : scene == "worse" ? 90 : 97.8, scene == "marked" ? 29 : 34);
                    if (scene == "marked") Place(At(1 - team, "DCL"), 98, 29);
                    Set(ball, "Holder", h); Set(ball, "X", X(98)); Set(ball, "Y", Y(41));
                    Set(ball, "State", Enum.Parse(Read(ball, "State").GetType(), "Held"));
                    sim.OnDecide = (_, _, _, options, pick) =>
                    {
                        if (pick == 2) shots++;
                        if (pick == 0) passes++;
                        foreach (var o in options)
                        {
                            if (o.Item1 == 2) u += o.Item2;
                            if (o.Item1 == 0) v += o.Item2;
                        }
                    };
                    decide.Invoke(sim, null);
                }
                totals[scene] = (shots, passes, u / samples);
                output.WriteLine(FormattableString.Invariant($"{team},{scene},{samples},{shots},{passes},{u/samples:F6},{v/samples:F6}"));
            }
            Expect(totals["close"].shots > totals["far"].shots && totals["corner"].shots > totals["cornerFar"].shots, "Kafa mesafesi");
            Expect(totals["farWeak"].shots < totals["far"].shots && totals["far"].shots < totals["farHasty"].shots, "Kafa kararı ve becerisi");
            Expect(totals["square"].passes > totals["selfish"].passes && totals["square"].passes > totals["worse"].passes, "Boş kaleye servis");
            Expect(totals["square"].utility < totals["solo"].utility &&
                totals["marked"].utility == totals["solo"].utility && totals["worse"].utility == totals["solo"].utility &&
                totals["offside"].utility == totals["solo"].utility,
                "Bire birde markaj ve ofsayt");
            Expect(totals["solo"].passes == 0 && totals["offside"].passes == 0, "Geçersiz servis");
        }
    }

    public void BoxHandover(TextWriter output)
    {
        output.WriteLine("side,scene,marker,expected");
        var assign = typeof(MatchSim).GetMethod("AssignMarkers", StateFields)!;
        int failed = 0;
        for (int side = 0; side < 2; side++)
        foreach (var scene in new[] { "near", "equal", "beaten", "pressing", "busy", "late", "midfield", "close", "beatenNear" })
        {
            double X(double x) => side == 0 ? x : 105 - x;
            double Y(double y) => side == 0 ? y : 68 - y;
            var sim = new MatchSim(world);
            sim.Begin(Team(fixtures[0].A), Team(fixtures[0].B), 254901);
            Set(sim, "_tm", 20d);
            var opp = ((object[])Read(sim, "_t"))[1-side];
            var all = ((IEnumerable)Read(sim, "_all")).Cast<object>().ToArray();
            object At(string slot, int team) => all.Single(q => (int)Read(q, "Team") == team && (string)Read(q, "Slot") == slot);
            void Place(object q, double x, double y)
            {
                Set(q, "X", X(x)); Set(q, "Y", Y(y)); Set(q, "VX", 0d); Set(q, "VY", 0d);
                Set(q, "BeatenUntil", 0d);
            }
            foreach (var q in all) Place(q, 15, 5);
            var h = At("MCL", side); var target = At("STC", side);
            var was = At("DCL", 1-side); var cover = At("DCR", 1-side);
            var marks = (IDictionary)Read(opp, "Marks");
            double spot = scene == "midfield" ? 80 : 94;
            Place(h, spot-5, 46); Place(target, spot, 34);
            Place(was, spot, scene is "close" or "beatenNear" ? 36 : scene == "equal" ? 37 : 42);
            Place(cover, spot+1, scene == "late" ? 26.5 : 33);
            if (scene is "beatenNear" or "beaten") Set(was, "BeatenUntil", 21d);
            if (scene == "busy")
            {
                var runner = At("MCR", side); Place(runner, spot, 31);
                marks[cover] = runner;
            }
            marks[was] = target;
            var ball = Read(sim, "_b");
            Set(ball, "X", X(spot-5)); Set(ball, "Y", Y(46)); Set(ball, "Holder", h);
            assign.Invoke(sim, new object?[]{opp, false, false, 110-spot, h, scene == "pressing" ? cover : null, null, null, false});
            marks = (IDictionary)Read(opp, "Marks");
            var actual = marks.Keys.Cast<object>().SingleOrDefault(q => marks[q] == target);
            var expected = scene is "near" or "beaten" or "beatenNear" ? cover : was;
            output.WriteLine($"{side},{scene},{(actual == null ? "none" : Read(actual, "Slot"))},{Read(expected, "Slot")}");
            if (actual != expected) failed++;
        }
        output.Flush();
        Expect(failed == 0, $"Ceza sahasında markaj devri {failed}");
    }
}
