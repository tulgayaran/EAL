using SuperLig.Core.Sim.Matches;
using SuperLig.Core.Model;

internal sealed partial class MatchAudit
{
    // Eski koşuların başlangıç girdilerini tekrar kullan. Kararlar değiştiğinde maç yolu ayrışabilir.
    public void Verify(string input, TextWriter output)
    {
        using var reader = File.OpenText(input);
        var fields = (reader.ReadLine() ?? throw new InvalidDataException(input)).Split(',');
        var list = Scenarios().ToDictionary(s => (s.Group,s.Label,s.Level));
        var jobs = new List<(Scenario scenario,int seed,MatchTeamInput a,MatchTeamInput b)>();
        while (reader.ReadLine() is string row)
        {
            var cells = row.Split(',');
            string Get(string key) => cells[Array.IndexOf(fields,key)];
            if (int.Parse(Get("over11")) == 0 && int.Parse(Get("turn135")) == 0 && Get("group") != "commands") continue;
            var s = list[(Get("group"),Get("variable"),Get("level"))];
            int seed = int.Parse(Get("seed"));
            var (a,b) = fixtures[(seed-41001)%fixtures.Length];
            if (a.Id != int.Parse(Get("club")) || b.Id != int.Parse(Get("opponent"))) throw new InvalidDataException("Takımlar değişti");
            jobs.Add((s,seed,Prepare(a,b,s,true),Prepare(b,a,s,false)));
        }
        if (jobs.Count == 0) throw new InvalidDataException("Örnek yok");
        var rows = new Dictionary<string,double>[jobs.Count];
        Parallel.For(0,jobs.Count,Workers,i =>
        {
            var (scenario, seed, a,b) = jobs[i];
            rows[i] = Measure(a,b,seed,scenario.Group == "commands").Metrics;
        });
        string[] columns = { "over11","maxSpeed","turn135","allSteps","allOver11","allMaxSpeed","allTurn135","bothFlagged","offside","oppOffside","shots","oppShots","goals","against","commandDelay" };
        output.WriteLine("group,variable,level,seed,"+string.Join(",",columns));
        for (int i=0; i<jobs.Count; i++)
        {
            var s = jobs[i].scenario;
            output.WriteLine($"{s.Group},{s.Label},{s.Level},{jobs[i].seed},"+string.Join(",",columns.Select(c => rows[i][c].ToString("0.####"))));
        }
        Console.WriteLine($"Koşu {rows.Length}, hız aşımı {rows.Sum(r=>r["allOver11"])}, en hızlı {rows.Max(r=>r["allMaxSpeed"]):F2}, işaret {rows.Sum(r=>r["bothFlagged"])}, ofsayt {rows.Sum(r=>r["offside"]+r["oppOffside"])}, komut {rows.Count(r=>r["commandDelay"]>0)}");
        Console.WriteLine($"İki takımda sert dönüş {rows.Sum(r=>r["allTurn135"])}");
        if (rows.Any(r => r["allOver11"] > 0 || r["allTurn135"] > 0) || rows.Sum(r => r["offside"]+r["oppOffside"]) == 0)
            throw new InvalidDataException("Hız, dönüş veya ofsayt regresyonu");
    }

    // İlk tekrarın bir önceki karesiyle eşleş. Sadece tek pas adımında koşucunun ileri alınmasını kapat.
    public void Isolate(string input, TextWriter output)
    {
        using var source = File.OpenText(input);
        var fields = (source.ReadLine() ?? throw new InvalidDataException(input)).Split(',');
        var cases = Scenarios().ToDictionary(s => (s.Group,s.Label,s.Level));
        output.WriteLine("group,variable,level,seed,player,second,defaultSpeed,noNudgeSpeed,xShift,flaggedNoNudge");
        string? row;
        string[]? previous = null;
        while ((row = source.ReadLine()) != null)
        {
            var cells = row.Split(',');
            string Get(string name) => cells[Array.IndexOf(fields,name)];
            if (Get("offset") != "0") { previous = cells; continue; }
            string Prev(string name) => previous![Array.IndexOf(fields,name)];
            var key = (Get("group"),Get("variable"),Get("level"));
            var scenario = cases[key];
            int seed = int.Parse(Get("seed")), id = int.Parse(Get("player"));
            var (a,b) = fixtures[(seed-41001)%fixtures.Length];
            var sim = new MatchSim(world) { KeepFrames = true };
            sim.Begin(Prepare(a,b,scenario,true),Prepare(b,a,scenario,false),seed);
            double at = double.Parse(Get("at"));
            while (sim.Time < at-MatchSim.Dt && !sim.Done) sim.Step();
            var frame = sim.Frames[^1];
            int i = sim.FrameIds.ToList().IndexOf(id);
            if (previous == null || frame.T != at-MatchSim.Dt || frame.T != double.Parse(Prev("at")) ||
                frame.X[i] != float.Parse(Prev("x")) || frame.Y[i] != float.Parse(Prev("y")) ||
                frame.Holder != int.Parse(Prev("holder")) || frame.BallX != float.Parse(Prev("ballX")) ||
                frame.BallY != float.Parse(Prev("ballY"))) throw new InvalidDataException($"Başlangıç farklı {seed}");
            var c = GameConfig.Current;
            double nudge = c.MatchOffsideNudge;
            int flagged = sim.OffsideFlagged[0];
            try { c.MatchOffsideNudge = 0; sim.Step(); }
            finally { c.MatchOffsideNudge = nudge; }
            var end = sim.Frames[^1];
            if (!end.Kick || end.Receiver != id || end.T != at) throw new InvalidDataException($"Pas değişti {seed}");
            double dx = end.X[i]-frame.X[i], dy = end.Y[i]-frame.Y[i];
            double speed = Math.Sqrt(dx*dx+dy*dy)/MatchSim.Dt;
            output.WriteLine($"{scenario.Group},{scenario.Label},{scenario.Level},{seed},{id},{at},{Get("metresPerSecond")},{speed:F4},{float.Parse(Get("x"))-end.X[i]:F4},{sim.OffsideFlagged[0]-flagged}");
        }
    }

    // Yalnız bu aracın ürettiği sayısal ve enum alanlarından oluşan maç tablosunu oku.
    public void Trace(string input, TextWriter output, bool turns)
    {
        using var source = File.OpenText(input);
        var header = (source.ReadLine() ?? throw new InvalidDataException(input)).Split(',');
        var cases = Scenarios().ToDictionary(s => (s.Group,s.Label,s.Level));
        output.WriteLine("group,variable,level,seed,player,slot,at,offset,x,y,metresPerSecond,role,flags,holder,receiver,ballX,ballY,ballState,dead,kick,duel,intercept,targetX,targetY");
        string? row;
        while ((row = source.ReadLine()) != null)
        {
            var cells = row.Split(',');
            string Get(string name) => cells[Array.IndexOf(header,name)];
            if (int.Parse(Get(turns ? "turn135" : "over11")) == 0) continue;
            var key = (Get("group"),Get("variable"),Get("level"));
            if (!cases.TryGetValue(key,out var scenario) || scenario.Group == "commands")
            {
                Console.WriteLine($"Özel ayarlı deney atlandı: {key}");
                continue;
            }
            int seed = int.Parse(Get("seed"));
            var (a,b) = fixtures[(seed-41001)%fixtures.Length];
            var sim = new MatchSim(world) { KeepFrames = true };
            var report = sim.Play(Prepare(a,b,scenario,true),Prepare(b,a,scenario,false),seed);
            if (hash(report) != Get("hash")) throw new InvalidDataException($"Kayıt tekrarı farklı {key} {seed}");
            if (turns)
            {
                var metrics = new Dictionary<string,double>();
                Movement(sim,metrics,WritePeak);
                if (metrics["turn135"] != int.Parse(Get("turn135"))) throw new InvalidDataException("Yön tekrarı");
            }
            else
                WritePeak(sim.FrameIds.ToList().IndexOf(int.Parse(Get("maxPlayer"))),
                    sim.Frames.FindIndex(f => f.T == double.Parse(Get("maxAt"))));
            void WritePeak(int i,int peak)
            {
                int id = sim.FrameIds[i];
                double at = sim.Frames[peak].T;
                for (int k = Math.Max(1,peak-3); k <= Math.Min(peak+3,sim.Frames.Count-1); k++)
                {
                    var f = sim.Frames[k];
                    var p = sim.Frames[k-1];
                    double dx = f.X[i]-p.X[i], dy = f.Y[i]-p.Y[i];
                    double v = Math.Sqrt(dx*dx+dy*dy)/MatchSim.Dt;
                    if (!turns && k == peak && Math.Abs(v-double.Parse(Get("maxSpeed"))) > 0.0001) throw new InvalidDataException("Adım tekrarı");
                    output.WriteLine($"{scenario.Group},{scenario.Label},{scenario.Level},{seed},{id},{report.Players[i].Slot},{f.T},{f.T-at},{f.X[i]},{f.Y[i]},{v:F4},{f.Role[i]},{f.Flags[i]},{f.Holder},{f.Receiver},{f.BallX},{f.BallY},{f.BallState},{f.Dead},{f.Kick},{(f.DuelA==id || f.DuelB==id)},{f.Intercept==id},{f.TX[i]},{f.TY[i]}");
                }
            }
            output.Flush();
        }
    }

    // Sadece açık oyundaki kesintisiz adımları ölç. Duran top yerleşimi ve devre arası kesiliyor.
    static void Movement(MatchSim sim, Dictionary<string,double> metrics, Action<int,int>? onTurn = null)
    {
        var frames = sim.Frames;
        var roster = sim.Report.Players;
        var ids = sim.FrameIds;
        if (!roster.Select(p => p.PlayerId).SequenceEqual(ids)) throw new InvalidDataException("Kare sırası");
        var own = roster.Where(p => p.Team == 0).Select(p => p.PlayerId).ToHashSet();
        var outfield = Enumerable.Range(0,roster.Count).Where(i => roster[i].Team == 0 && roster[i].Slot != "GK").ToArray();
        var others = Enumerable.Range(0,roster.Count).Except(outfield).ToArray();
        int extraSteps = 0, extraSpikes = 0, extraTurns = 0;
        double extraMax = 0;
        double metres = 0, sprint = 0, carrying = 0, carryTime = 0, fastest = 0, fastestAt = 0, fastestId = -1;
        double width = 0, behind = 0, line = 0, press1 = 0, press2 = 0, mark = 0;
        int attacking = 0, defending = 0, reversals = 0, spikes = 0, steps = 0, accelerating = 0, braking = 0;
        for (int k = 1; k < frames.Count; k++)
        {
            var f = frames[k];
            if (f.Dead) continue;
            var prev = frames[k-1];
            bool continuous = !prev.Dead && f.T-prev.T == MatchSim.Dt && f.T != sim.Report.FirstHalfSeconds;
            // İlk tarafın eski ölçümlerini koru. İki kaleci ve rakibi de ayrı ve toplam olarak sınayalım.
            if (continuous)
            foreach (int j in others)
            {
                if (f.X[j] < 0 || prev.X[j] < 0) continue;
                double dx = f.X[j] - prev.X[j], dy = f.Y[j] - prev.Y[j];
                double v = Math.Sqrt(dx*dx+dy*dy)/MatchSim.Dt;
                if (!double.IsFinite(v)) throw new InvalidDataException("Hız");
                extraSteps++;
                if (v > 11) extraSpikes++;
                extraMax = Math.Max(v, extraMax);
                if (v < 3 || v > 11 || k < 2 || prev.T == sim.Report.FirstHalfSeconds) continue;
                var prior = frames[k-2];
                if (prior.Dead || prior.T+MatchSim.Dt != prev.T || prior.X[j] < 0) continue;
                double ax = prev.X[j]-prior.X[j], ay = prev.Y[j]-prior.Y[j];
                double priorSpeed = Math.Sqrt(ax*ax+ay*ay)/MatchSim.Dt;
                if (priorSpeed >= 3 && priorSpeed <= 11 && dx*ax+dy*ay < -0.70710678*v*priorSpeed*MatchSim.Dt*MatchSim.Dt)
                    extraTurns++;
            }
            bool attack = f.Holder >= 0 && own.Contains(f.Holder);
            double left = 68, right = 0, deepest = 105;
            foreach (int i in outfield)
            {
                if (f.X[i] == -1 && f.Y[i] == -1) continue;
                if (attack)
                {
                    left = Math.Min(left,f.Y[i]);
                    right = Math.Max(right,f.Y[i]);
                    if (f.X[i] < f.BallX) behind++;
                }
                else if (f.Holder >= 0)
                {
                    deepest = Math.Min(deepest,f.X[i]);
                    if (f.Role[i] == 1) press1++;
                    if (f.Role[i] == 2) press2++;
                    if (f.Role[i] == 4) mark++;
                }
                if (!continuous || (prev.X[i] == -1 && prev.Y[i] == -1)) continue;
                double x = f.X[i]-prev.X[i], y = f.Y[i]-prev.Y[i], dist = Math.Sqrt(x*x+y*y);
                double speed = dist/MatchSim.Dt;
                if (!double.IsFinite(speed)) throw new InvalidDataException("Hız");
                steps++;
                if (speed > fastest) { fastest = speed; fastestAt = f.T; fastestId = ids[i]; }
                if (speed > 11) { spikes++; continue; }
                metres += dist;
                if (speed > 5.5) sprint += dist;
                if (prev.Holder == ids[i] && f.Holder == ids[i]) { carrying += dist; carryTime += MatchSim.Dt; }
                if (k < 2 || frames[k-2].Dead || frames[k-2].T+MatchSim.Dt != prev.T || prev.T == sim.Report.FirstHalfSeconds) continue;
                var old = frames[k-2];
                if (old.X[i] == -1 && old.Y[i] == -1) continue;
                double dx = prev.X[i]-old.X[i], dy = prev.Y[i]-old.Y[i], past = Math.Sqrt(dx*dx+dy*dy);
                double oldSpeed = past/MatchSim.Dt;
                if (oldSpeed > 11) continue;
                if (speed >= 3 && oldSpeed >= 3 && x*dx+y*dy < -0.70710678*dist*past)
                {
                    reversals++;
                    onTurn?.Invoke(i,k);
                }
                if (speed-oldSpeed > 6 * MatchSim.Dt) accelerating++;
                if (oldSpeed-speed > 6 * MatchSim.Dt) braking++;
            }
            if (attack) { attacking++; width += right-left; }
            else if (f.Holder >= 0) { defending++; line += deepest; }
        }
        if (attacking == 0 || defending == 0) throw new InvalidDataException("Topa sahip olma örneği yok.");
        metrics["attackWidth"] = width/attacking;
        metrics["behindBall"] = behind/attacking;
        metrics["lastDefender"] = line/defending;
        metrics["primaryPress"] = press1/defending;
        metrics["extraPress"] = press2/defending;
        metrics["marking"] = mark/defending;
        metrics["liveMetres"] = metres;
        metrics["sprintMetres"] = sprint;
        metrics["holderMetres"] = carrying;
        metrics["holderTime"] = carryTime;
        metrics["steps"] = steps;
        metrics["allSteps"] = steps + extraSteps;
        metrics["allMaxSpeed"] = Math.Max(fastest,extraMax);
        metrics["allOver11"] = spikes + extraSpikes;
        metrics["allTurn135"] = reversals + extraTurns;
        metrics["over11"] = spikes;
        metrics["maxSpeed"] = fastest;
        metrics["maxAt"] = fastestAt;
        metrics["maxPlayer"] = fastestId;
        metrics["turn135"] = reversals;
        metrics["accel6"] = accelerating;
        metrics["brake6"] = braking;
    }
}
