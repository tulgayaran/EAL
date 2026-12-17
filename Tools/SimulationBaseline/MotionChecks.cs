using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Yalnızca test maçının iç durumunu kur. Canlı motorun API'sine test komutu ekleme.
    const BindingFlags StateFields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static object Read(object obj, string key) => obj.GetType().GetField(key, StateFields)!.GetValue(obj)!;
    static void Set(object obj, string key, object value) => obj.GetType().GetField(key, StateFields)!.SetValue(obj, value);
    static void Expect(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException(label);
    }

    void CheckRunning()
    {
        var acceleration = typeof(MatchSim).GetMethod("RunAcceleration",BindingFlags.NonPublic|BindingFlags.Static)!;
        (double top,double start) Profile(int pace,int first)
        {
            var sim = new MatchSim(world);
            var a = Team(fixtures[0].A);
            var p = a.Players.Single(q=>q.Id==a.Lineup.PlayerAt("WL"));
            p.Attributes[Attr.Pace]=pace;
            p.Attributes[Attr.Acceleration]=first;
            sim.Begin(a, Team(fixtures[0].B), 41001);
            var ps = ((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>()
                .Single(q=>((Player)Read(q,"P")).Id==p.Id);
            return ((double)Read(ps,"MaxSpeed"), (double)acceleration.Invoke(null,new object[] {ps,0.0})!);
        }
        var both=Profile(95,95); var quick=Profile(25,95); var fast=Profile(95,25);
        Expect(quick.start==both.start && quick.top<both.top,"Sürat ilk adım ivmesini değiştirdi");
        Expect(fast.top==both.top && fast.start<both.start,"Hızlanma azami sürati değiştirdi");
        Console.WriteLine($"Azami sürat {quick.top:F2}/{both.top:F2} m/s, ilk ivme {fast.start:F3}/{both.start:F3} m/s²");
    }

    void CheckMotionRules()
    {
        var sim = new MatchSim(world) { KeepFrames = true };
        sim.Begin(Team(fixtures[0].A), Team(fixtures[0].B), 41001);
        var ball = Read(sim, "_b");
        do sim.Step(); while (!sim.Done && (sim.Time < 30 || sim.Frames[^1].Holder < 0));
        var players = ((System.Collections.IEnumerable)Read(sim, "_all")).Cast<object>().ToArray();
        int team = (int)Read(ball, "LastTeam");
        var pair = players.Where(p => (int)Read(p,"Team")==team && p!=Read(ball,"Holder")
            && (string)Read(p,"Slot") is "WL" or "STC" or "WR").Take(2).ToArray();
        for (int j=0; j<2; j++)
        {
            var p = pair[j];
            string run = j==0 ? "Req" : "Run";
            Set(p, run+"Until", sim.Time+2);
            Set(p, run+"X", team==0 ? 41.0 : 64.0);
            Set(p, run+"Y", 31.0+j);
            Set(p, "NoiseY", 4.0);
            Set(p, "DriftY", -3.0);
        }
        typeof(MatchSim).GetMethod("Behave", StateFields)!.Invoke(sim,null);
        for (int j=0; j<2; j++)
            Expect((double)Read(pair[j],"TX")==(team==0 ? 41.0 : 64.0) && (double)Read(pair[j],"TY")==31+j,
                "Koşu hedefi sonradan değişti " + j);

        var method = typeof(MatchSim).GetMethod("PassTarget", StateFields)!;
        var runner = pair[0];
        Set(runner,"X",10.0); Set(runner,"Y",4.0); Set(runner,"VX",0.0); Set(runner,"VY",-3.0);
        Set(ball,"X",0.0); Set(ball,"Y",0.0); Set(ball,"FX1",20.0); Set(ball,"FY1",0.0);
        Set(ball,"Throw",false); Set(ball,"Lofted",false); Set(ball,"Chip",false);
        double Meet(double time)
        {
            Set(ball,"FT1",sim.Time+time);
            return (((double x,double y))method.Invoke(sim,new[] { runner })!).x;
        }
        Set(ball,"VX",0.0);
        double slow = Meet(2.5);
        Set(ball,"VX",40.0);
        Expect(slow==Meet(2.5) && slow<20 && Meet(0.2)==20 && Meet(0)==20,"Pasın kalan süresi");
        Set(runner,"VY",3.0);
        Expect(Meet(2.5)>slow,"Ters yöne koşan presçi");
        Set(ball,"Chip",true);
        Expect(Meet(4)==20,"Aşırtma pasın iniş noktası");
        Set(ball,"Chip",false); Set(ball,"Lofted",true);
        Expect(Meet(4)==20,"Yüksek pasın iniş noktası");

        var lane = typeof(MatchSim).GetMethod("LaneSeparation", BindingFlags.NonPublic|BindingFlags.Static)!;
        Set(runner,"VX",4.0); Set(runner,"VY",0.0); Set(pair[1],"X",11.0);
        double Side(double vx, double vy, double y)
        {
            Set(pair[1],"VX",vx); Set(pair[1],"VY",vy); Set(pair[1],"Y",y);
            return (double)lane.Invoke(null,new object[] { runner,pair[1],1.0,0.0 })!;
        }
        Expect(Side(0,0,5)==0 && Side(-4,0,5)==0 && Side(0,4,5)==0,"Duran, karşıdan veya çapraz gelen arkadaş");
        Expect(Side(4,1,5)==0 && Side(4,0,8)==0,"Ayrılan koridorlar");
        Expect(Side(4,0,5) is <0 and >=-2 && Side(4,0,3) is >0 and <=2,"Paralel koşuda ayrışma yönü");

        var travel = typeof(MatchSim).GetMethod("Travel",BindingFlags.NonPublic|BindingFlags.Static)!;
        double Metres(double initial, double wanted)
        {
            Set(runner,"VX",initial); Set(runner,"VY",0.0);
            return (((double x,double y))travel.Invoke(null,new object[] {runner,wanted,0.0,Math.Abs(wanted),4.0})!).x;
        }
        // İlk evrede verilen ivme aynen uygulanır. Duruştan x = a·t²/2, v = a·t.
        Expect(Math.Abs(Metres(0,6)-0.5*4*MatchSim.Dt*MatchSim.Dt)<1e-6
            && Math.Abs((double)Read(runner,"VX")-4*MatchSim.Dt)<1e-6,"İlk adım mesafesi ve hızı");
        Expect(Math.Abs(Metres(6,6)-3)<1e-6,"Sabit hız mesafesi");
        Expect(Math.Abs(Metres(6,0)-2.2)<1e-6,"Fren mesafesi");
        Expect(Math.Abs(Metres(1.6,0)-0.2)<1e-6,"Adım içinde durma");
        Expect(Metres(6,-6)>0 && (double)Read(runner,"VX")>0,"Yön değiştirmeden önce fren");

        var steady = typeof(MatchSim).GetMethod("SteadyShape",BindingFlags.NonPublic|BindingFlags.Static)!;
        foreach (int side in new[] { 0,1 })
        {
            var p = players.First(q=>(int)Read(q,"Team")==side && (string)Read(q,"Slot")=="WL");
            double dir=side==0 ? 1 : -1;
            Set(p,"X",52.5); Set(p,"Y",32.0); Set(p,"X0",52.5-2*dir); Set(p,"Y0",32.0);
            Set(p,"VX",4*dir); Set(p,"VY",0.0); Set(p,"TX",52.5-6*dir); Set(p,"TY",33.0);
            steady.Invoke(null,new object[] {p,70.0});
            Expect((double)Read(p,"TX")==52.5 && (double)Read(p,"TY")==33,"Koşarken geri hedef");
            Set(p,"X0",52.5-0.5*dir); Set(p,"TX",52.5-6*dir);
            steady.Invoke(null,new object[] {p,70.0});
            Expect((double)Read(p,"TX")==52.5-6*dir,"Yavaşladıktan sonra dönüş serbest olmalı");
        }
    }

    // Aynı oyuncu topu tutarken iki takımın da topsuz hücumcularını izle.
    // Eski 4–6 sn'lik zorunlu salınımla hedef değişiminin ortak bileşeni (metre).
    public void Motion(TextWriter output)
    {
        CheckMotionRules();
        CheckRunning();
        var games = Enumerable.Range(0, count).Select(i =>
        {
            var (a,b) = fixtures[i % fixtures.Length];
            return (a:Team(a), b:Team(b));
        }).ToArray();
        var rows = new (int steps, double xy, double xx, double lateral, int still, int runs, int flips, int retreats, int losses, int missed)[count];
        Parallel.For(0, count, Workers, n =>
        {
            var sim = new MatchSim(world) { KeepFrames = true };
            sim.Begin(games[n].a, games[n].b, 41001+n);
            ref var row = ref rows[n];
            var sides = (object[])Read(sim,"_t");
            var clock = sides[0].GetType().GetField("LostAt",StateFields)!;
            var chain = typeof(MatchSim).GetField("_chain",StateFields)!;
            while (!sim.Done)
            {
                var before = (MatchChain?)chain.GetValue(sim);
                bool live = sim.Frames.Count > 0 && !sim.Frames[^1].Dead;
                sim.Step();
                if (!live || sim.Frames[^1].Dead || before==null || chain.GetValue(sim) is not MatchChain after
                    || before.Team==after.Team) continue;
                row.losses++;
                if ((double)clock.GetValue(sides[before.Team])! != sim.Time) row.missed++;
            }
            var roster = sim.Report.Players;
            var teams = roster.ToDictionary(p => p.PlayerId, p => p.Team);
            var frames = sim.Frames;
            for (int i=0; i<roster.Count; ++i)
            {
                var p = roster[i];
                if (p.Slot is not ("WL" or "WR" or "STC")) continue;
                double Wave(double t) => Math.Sin(2*Math.PI*t/(4+i%3)+i*1.3)*(p.Team==0 ? 1 : -1);
                for (int k=2; k<frames.Count; ++k)
                {
                    var f = frames[k]; var prev = frames[k-1]; var old = frames[k-2];
                    if (f.Dead || prev.Dead || old.Dead || f.T-prev.T!=MatchSim.Dt || prev.T-old.T!=MatchSim.Dt
                        || f.Holder<0 || f.Holder==p.PlayerId || teams[f.Holder]!=p.Team
                        || f.Holder!=prev.Holder || prev.Holder!=old.Holder || f.X[i]<0 || prev.X[i]<0 || old.X[i]<0
                        || ((f.Flags[i]|prev.Flags[i]|old.Flags[i]) & 4)!=0) continue;
                    double w=Wave(f.T)-Wave(prev.T), y=f.TY[i]-prev.TY[i], last=prev.TY[i]-old.TY[i];
                    row.xy+=w*y; row.xx+=w*w; row.steps++;
                    double dx=f.X[i]-prev.X[i], dy=f.Y[i]-prev.Y[i];
                    row.lateral+=Math.Abs(dy);
                    double speed=Math.Sqrt(dx*dx+dy*dy)/MatchSim.Dt;
                    if (speed<0.35) row.still++;
                    if (speed>4) row.runs++;
                    if (Math.Abs(y)>0.4 && Math.Abs(last)>0.4 && y*last<0) row.flips++;
                    // Koşarken yeni hedefin, hareket yönünde en az 1 m geriye düşmesi.
                    double vx=prev.X[i]-old.X[i], vy=prev.Y[i]-old.Y[i], d=Math.Sqrt(vx*vx+vy*vy);
                    if (d>=3*MatchSim.Dt && (f.TX[i]-prev.X[i])*vx+(f.TY[i]-prev.Y[i])*vy < -d) row.retreats++;
                }
            }
        });
        output.WriteLine("seed,steps,waveXY,waveXX,lateralMetres,still,runs,sideFlips,targetBehind,liveLosses,missedLosses");
        for(int n=0;n<count;n++)
        {
            var r=rows[n];
            if (r.steps==0 || r.xx<=0) throw new InvalidDataException("Topsuz hücum örneği yok");
            output.WriteLine($"{41001+n},{r.steps},{r.xy:F6},{r.xx:F6},{r.lateral:F4},{r.still},{r.runs},{r.flips},{r.retreats},{r.losses},{r.missed}");
        }
        double total=rows.Sum(r=>r.steps);
        Console.WriteLine($"Canlı top kaybı {rows.Sum(r=>r.losses)}, kayıp saati eksik {rows.Sum(r=>r.missed)}");
        Expect(rows.All(r=>r.losses>0 && r.missed==0),"Açık oyunda kayıp saati");
        if (count>=24)
        {
            Expect(Math.Abs(rows.Sum(r=>r.xy)/rows.Sum(r=>r.xx))<0.2,"Hücumcu hedefinde periyodik salınım");
            Expect(rows.All(r=>r.still>0 && r.runs>0),"Hücumcular hem bekleyebilmeli hem koşabilmeli");
        }
        Console.WriteLine($"Adım {total}, salınım {rows.Sum(r=>r.xy)/rows.Sum(r=>r.xx):F4} m, yanal {rows.Sum(r=>r.lateral)/total:F3} m/adım, duruş {rows.Sum(r=>r.still)/total:P2}, koşu {rows.Sum(r=>r.runs)/total:P2}, sağ-sol {rows.Sum(r=>r.flips)/total:P2}, geriye hedef {rows.Sum(r=>r.retreats)/total:P2}");
    }
}
