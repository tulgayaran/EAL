using System.Collections;
using System.Runtime.CompilerServices;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Okunan değerler yerel karar tamponunda. Bu denetim oyuna ek bir kura sokmaz.
    static IEnumerable<ITuple> Choices(MatchSim sim) =>
        ((IEnumerable)Read(sim, "_opts")).Cast<ITuple>();

    static void ValidateForecast(ITuple choice)
    {
        double p = (double)choice[4]!;
        Expect(double.IsFinite(p) && p >= 0 && p <= 1 && double.IsFinite((double)choice[3]!), "Karar tahmini");
    }

    public void ChoiceMatches(TextWriter output)
    {
        output.WriteLine("fixture,seed,second,kind,air,forecast,success");
        var jobs = Enumerable.Range(0, count).Select(MethodFixture).ToArray();
        var lines = new string[count];
        Parallel.For(0, count, Workers, i =>
        {
            var (a, b, seed) = jobs[i];
            var sim = new MatchSim(world) { KeepFrames = true };
            sim.Begin(a, b, seed);
            var chosen = new List<(double p, bool air, int frame, int log, int shot)>();
            while (sim.Step())
            {
                if (sim.Decisions.Count == chosen.Count) continue;
                var entry = sim.Decisions[^1];
                var options = Choices(sim).ToArray();
                foreach (var o in options) ValidateForecast(o);
                var pick = options.First(o => (int)o[0]! == entry.Kind && (double)o[3]! == entry.U &&
                    (o[1] == null ? -1 : ((Player)Read(o[1]!, "P")).Id) == entry.Target);
                int shot = entry.Kind == 2 ? sim.CurrentShot?.Id ?? 0 : 0;
                chosen.Add(((double)pick[4]!, (bool)pick[2]!, sim.Frames.Count - 1, sim.PassLog.Count, shot));
            }
            Expect(chosen.Count == sim.Decisions.Count, "Karar sayısı");
            var shots = sim.Report.Events.Where(ev => ev.Measurement?.Intent != null)
                .ToDictionary(ev => ev.Measurement.Intent.Id);
            var text = new System.Text.StringBuilder();
            for (int j = 0; j < chosen.Count; j++)
            {
                var (p, air, frame, log, shot) = chosen[j];
                var e = sim.Decisions[j];
                bool ok;
                if (e.Kind == 2)
                {
                    // Geç ofsayt nedeniyle iptal edilen bir vuruş başarısız şut değildir.
                    if (!shots.TryGetValue(shot, out var attempt)) continue;
                    Expect(attempt.PlayerId == e.Player && attempt.Measurement.Intent.KickedAt == e.T &&
                        attempt.At > e.T, "Karar ile şut kimliği uyuşmuyor");
                    ok = attempt.Type == MatchEventType.Goal;
                }
                else if (e.Kind is 1 or 3)
                {
                    if (frame + 1 == sim.Frames.Count || sim.Frames[frame + 1].T != e.T + MatchSim.Dt) continue;
                    var next = sim.Frames[frame + 1];
                    ok = next.Holder == e.Player || next.Kicker == e.Player;
                }
                else
                {
                    // Önceki pasın aynı adımdaki kabulü hesaba karışmasın.
                    // Çıkışta bloklanan ortanın pas kaydı oluşmaz.
                    ok = log > 0 && sim.PassLog[log - 1].t == e.T && !sim.PassLog[log - 1].ok
                        && log < sim.PassLog.Count && sim.PassLog[log].ok
                        && sim.PassLog[log - 1].team == sim.PassLog[log].team;
                }
                int flight = e.Kind is 0 or 5 && air ? 1 : 0;
                text.AppendLine(FormattableString.Invariant($"{i},{seed},{e.T},{e.Kind},{flight},{p:F7},{(ok ? 1 : 0)}"));
            }
            lines[i] = text.ToString();
        });
        foreach (string line in lines) output.Write(line);
    }

    // İki yönde, aynı tohum ve aynı rakipler. Tek bir değişkeni sırayla değiştir.
    public void ChoicePairs(TextWriter output)
    {
        output.WriteLine("team,scene,hard,samples,eligible,chosen,chance,utility");
        var a = Team(fixtures[0].A); var b = Team(fixtures[0].B);
        var feint = typeof(MatchSim).GetMethod("TryFeint", StateFields)!;
        var around = typeof(MatchSim).GetMethod("TryRoundKeeper", StateFields)!;
        var decide = typeof(MatchSim).GetMethod("Decide", StateFields)!;
        foreach (int team in new[] { 0, 1 })
        foreach (var (scene, kind) in new[] {
            ("touch", 0), ("pair", 0), ("long", 0), ("run", 5), ("chip", 5), ("pressure", 1),
            ("hold", 3), ("stride", 2), ("block", 4), ("mark", 4), ("restart", 0), ("feint", -1), ("round", -1) })
        {
            double dir = team == 0 ? 1 : -1;
            double X(double x) => team == 0 ? x : 105 - x;
            double Y(double y) => team == 0 ? y : 68 - y;
            double before = 0, easyWeight = 0;
            int easyPicks = 0;
            foreach (bool hard in new[] { false, true })
            {
                double sum = 0, weight = 0;
                int choices = 0, found = 0;
                for (int n = 0; n < count; n++)
                {
                    var sim = new MatchSim(world) { KeepFrames = true };
                    sim.Begin(a, b, 212001 + n);
                    Set(sim, "_tm", 60.0);
                    Set(sim, "_restart", Enum.Parse(Read(sim, "_restart").GetType(), "None"));
                    var ball = Read(sim, "_b");
                    var all = ((IEnumerable)Read(sim, "_all")).Cast<object>().ToArray();
                    object At(int side, string slot) => all.Single(p => (int)Read(p, "Team") == side && (string)Read(p, "Slot") == slot);
                    void Place(object p, double x, double y, double vx = 0, double vy = 0)
                    {
                        Set(p, "X", X(x)); Set(p, "Y", Y(y)); Set(p, "VX", vx * dir); Set(p, "VY", vy * dir);
                        Set(p, "FaceX", dir); Set(p, "FaceY", 0.0);
                    }
                    void Skill(object p, Attr skill, int value)
                    {
                        var copy = ((Attributes)Read(p, "A")).Clone();
                        copy[skill] = value * 5;
                        Set(p, "A", copy);
                    }
                    var h = At(team, "MCL"); var r = At(team, "STC"); var def = At(1 - team, "DCL");
                    double line = scene == "run" ? 79 : scene == "chip" ? 66 : 99;
                    foreach (var p in all) Place(p, (int)Read(p, "Team") == team ? 1 : line, 4);
                    Place(At(1 - team, "GK"), 103, 34);
                    double hx = scene switch { "stride" => 93, "block" or "mark" => 83, "long" => 32, "chip" => 41, _ => 57 };
                    double hy = scene is "block" or "mark" ? 55 : 34;
                    Place(h, hx, hy, 0, hard && scene == "stride" ? 6 : 0);
                    Set(h, "ReceivedAt", 57.0); Set(h, "NextDecision", 60.0); Set(h, "RoundCd", 65.0);
                    Set(h, "MustPass", scene == "restart");
                    Set(ball, "Holder", h); Set(ball, "X", X(hx)); Set(ball, "Y", Y(hy));
                    Set(ball, "LastTeam", team); Set(ball, "State", Enum.Parse(Read(ball, "State").GetType(), "Held"));
                    switch (scene)
                    {
                        case "touch": case "restart":
                            Place(r, 72, 34); Place(def, 73.2, 36);
                            Skill(r, Attr.FirstTouch, hard ? 4 : 18); break;
                        case "pair":
                            // İki simetrik pas. Sadece alıcıların ilk kontrol becerileri yer değiştirir.
                            var mate = At(team, "MCR");
                            Place(r, 70, 28); Place(mate, 70, 40);
                            Place(def, 71, 26); Place(At(1 - team, "DCR"), 71, 42);
                            Place(At(1 - team, "MCR"), 55, 34);
                            Place(At(1 - team, "DMC"), 55, 36);
                            Skill(r, Attr.FirstTouch, hard ? 4 : 18);
                            Skill(mate, Attr.FirstTouch, hard ? 18 : 4);
                            break;
                        case "long":
                            Place(r, 80, 34); Skill(h, Attr.Passing, hard ? 4 : 18); break;
                        case "run": case "chip":
                            Place(r, line - 2, 34, 5);
                            if (scene == "chip") Place(def, 52, 34);
                            Skill(h, Attr.Technique, hard ? 4 : 18); break;
                        case "hold": case "pressure":
                            Place(r, 64, 44); Place(def, 59, 36, 0, hard ? -4 : 4); break;
                        case "stride":
                            Place(r, 94, 41); Place(def, 96, 29); break;
                        case "mark": case "block":
                            Place(r, 93, 34); Place(At(team, "WL"), 75, 52);
                            if (hard) Place(def, scene == "block" ? 84.2 : 93, scene == "block" ? 55 : 35);
                            break;
                    }
                    if (kind < 0)
                    {
                        bool field = scene == "feint";
                        var rival = field ? def : At(1 - team, "GK");
                        double x = field ? 58 : 93;
                        Place(h, x, 34, 4); Place(rival, x + (field ? 1.7 : 5), 34);
                        Set(ball, "X", X(x)); Set(h, "Carrying", true); Set(h, "RoundCd", 0.0);
                        var original = (double[])Read(rival, "Comp");
                        var skills = (double[])original.Clone();
                        skills[(int)(field ? Comp.Defend : Comp.GkStop)] = hard ? 18 : 4;
                        Set(rival, "Comp", skills);
                        object[] args = { h, Read(h, "Own"), Read(rival, "Own"), x, 34.0 };
                        bool tried = (bool)(field ? feint : around).Invoke(sim, args)!;
                        if (tried) choices++;
                        continue;
                    }
                    decide.Invoke(sim, null);
                    var decision = sim.Decisions.Single();
                    var options = Choices(sim).ToArray();
                    foreach (var o in options) ValidateForecast(o);
                    if (scene == "restart") Expect(options.All(o => (int)o[0]! == 0), "Zorunlu pas");
                    var option = options.FirstOrDefault(o => (int)o[0]! == kind && (kind is not (0 or 5) || o[1] == r));
                    if (option == null) continue;
                    if (kind is 0 or 5) Expect((bool)option[2]! == (scene is "chip" or "long"), "Pas türü " + scene);
                    sum += (double)option[4]!; weight += (double)option[3]!; found++;
                    if (decision.Kind == kind && (kind is not (0 or 5) || decision.Target == ((Player)Read(r, "P")).Id)) choices++;
                }
                if (kind < 0)
                {
                    output.WriteLine($"{team},{scene},{(hard ? 1 : 0)},{count},{count},{choices},,");
                    if (hard && count >= 512) Expect(choices < easyPicks, $"Rakibe göre çalım {scene} {team}");
                    easyPicks = choices;
                    continue;
                }
                output.WriteLine(FormattableString.Invariant($"{team},{scene},{(hard ? 1 : 0)},{count},{found},{choices},{sum/found:F7},{weight/found:F7}"));
                Expect(found > 0, $"Seçenek bulunamadı {team} {scene}");
                if (hard) Expect(sum / found < before, $"Başarı tahmini {team} {scene} {sum/found} >= {before}");
                if (hard)
                {
                    if (scene == "restart") Expect(weight == easyWeight && choices == count, "Zorunlu tercih değişti");
                    else Expect(weight < easyWeight, $"Seçime yansımadı {team}/{scene} {weight} >= {easyWeight}");
                    if (scene == "pair" && count >= 512)
                        Expect(choices < easyPicks, $"Kontrolü iyi oyuncuya yönelme {team} {easyPicks} / {choices}");
                }
                easyPicks = choices;
                easyWeight = weight;
                before = sum / found;
            }
        }
    }
}
