using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    static readonly Attr[] PressReading = { Attr.WorkRate, Attr.Teamwork, Attr.Anticipation, Attr.Decisions, Attr.Positioning };

    // Aynı top kaybını iki saha yönünde kur. Oyuncuları yalnızca maç kopyasında değiştir.
    public void CounterChecks(TextWriter output)
    {
        output.WriteLine("team,scene,level,seconds,primary,support,third,ready,tackle,screen,acceleration,familiarity,distance,approach,energy,cbSeconds,runnerSeconds,keeperRange,keeperRush,keeperSweep");
        var errors = new List<string>();
        for (int side = 0; side < 2; side++)
        {
            double X(double x) => side == 0 ? x : 105 - x;
            double Y(double y) => side == 0 ? y : 68 - y;
            (bool help, bool ready, bool screen) Scene(string name, int level, double elapsed,
                double distance = 11, double speed = 0, double energy = 95, bool extra = false,
                bool regroup = false, bool beaten = false, double familiarity = 100, Attr? only = null, int acceleration = 12)
            {
                var a = Team(fixtures[0].A); var b = Team(fixtures[0].B);
                var team = side == 0 ? a : b;
                team.Tactic.Style = TacticStyle.Gegenpress;
                team.Tactic.Familiarity = familiarity;
                if (regroup) team.Tactic.Set(Instruction.CounterPress, -1);
                var copy = team.Players.Single(q => q.Id == team.Lineup.PlayerAt("WL"));
                foreach (var attr in PressReading) copy.Attributes[attr] = (only == null || only == attr ? level : 12) * 5;
                copy.Attributes[Attr.Acceleration] = 5 * acceleration;
                var sim = new MatchSim(world);
                sim.Begin(a,b,145001);
                object Call(string method, params object[] args) => typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
                var all = ((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                object At(int t,string pos) => all.Single(q => (int)Read(q,"Team")==t && (string)Read(q,"Slot")==pos);
                void Place(object p,double x,double y,double vy=0)
                {
                    Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"TX",X(x)); Set(p,"TY",Y(y));
                    Set(p,"VX",0d); Set(p,"VY",side==0 ? vy : -vy); Set(p,"SVX",0d); Set(p,"SVY",Read(p,"VY"));
                    Set(p,"Energy",95d); Set(p,"BeatenUntil",-100d); Set(p,"ReceivedAt",15d);
                }
                foreach (var q in all) Place(q,(int)Read(q,"Team")==side ? 15 : 98,6);
                var carrier = At(1-side,"MCL"); var exit = At(1-side,"DR");
                var first = At(side,"STC"); var wing = At(side,"WL");
                var own = Read(first,"Own"); var ball = Read(sim,"_b");
                Set(sim,"_tm",20d); Set(sim,"_turnoverAt",20-elapsed); Set(own,"LostAt",20-elapsed);
                Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",carrier); Set(ball,"LastTeam",1-side); Set(ball,"X",X(70)); Set(ball,"Y",Y(34));
                Place(carrier,70,34); Place(exit,67,19); Place(first,68,34);
                Place(wing,70,34-distance,speed); Set(wing,"Energy",energy);
                if (beaten) Set(wing,"BeatenUntil",21d);
                if (extra) Place(At(side,"MCR"),66,38);
                var pick = Call("SelectPressers",own,carrier,70d,false,false);
                bool primary = Read(pick,"Item1")==first;
                bool second = Read(pick,"Item2")==wing, third = Read(pick,"Item3")==wing;
                bool ready = (bool)Read(pick,"Item4"), tackle = (bool)Call("CounterTackle",own,carrier);
                bool screen = (second || third) && ready && Read(Call("ScreenOutlet",wing,carrier,null!),"Item1")==exit;
                output.WriteLine($"{side},{name},{level},{elapsed:F2},{primary},{second},{third},{ready},{tackle},{screen},{acceleration},{familiarity:F0},{distance:F1},{speed:F1},{energy:F0},,,,,");
                if (!primary || (!regroup && ready!=tackle)) errors.Add($"{side} {name} first/tackle");
                return (second || third, ready, screen);
            }
            void Check(bool ok,string label) { if (!ok) errors.Add($"{side} {label}"); }
            var low = Scene("late",5,0.5);
            var high = Scene("read",18,0.5);
            Check(!low.help && !low.ready && !low.screen && high.help && high.ready && high.screen,"wing timing");
            Check(Scene("caughtUp",5,1.5).screen,"late arrival");
            Check(Scene("near",5,0,3,energy:25).ready,"close support");
            Check(!Scene("beaten",18,1,4,beaten:true).ready,"beaten");
            Check(!Scene("spent",18,1,16,energy:30).ready,"spent");
            Check(!Scene("retreat",18,0.5,6,regroup:true).help,"regroup");
            var away = Scene("away",18,1,18,-5);
            var towards = Scene("towards",18,1,18,5);
            Check(!away.ready && !away.help && towards.ready && towards.help,"running direction");
            var third = Scene("lateThird",5,0.5,extra:true);
            Check(third.ready && !third.help && Scene("readyThird",18,0.5,extra:true).help,"third player");
            Check(!Scene("windowEnd",18,5,18).ready,"remaining time");
            Check(Scene("alreadyNear",5,0.5,7).help && !Scene("lagging",5,0.5,12).help,"distance gradient");
            Check(Scene("closing",12,0.5,11,4).help && !Scene("turning",12,0.5,11,-4).help,"approach cue");
            Check(Scene("known",12,0.5).help && !Scene("new",12,0.5,familiarity:0).help,"familiarity");
            Check(!Scene("slowStart",18,1,19.8,acceleration:4).ready &&
                Scene("quickStart",18,1,19.8,acceleration:18).ready,"acceleration");
            // Değişkenleri tek tek tara. İlk destek anını ölçerken simülasyonun yarım saniyelik adımlarını kullan.
            foreach (var attr in PressReading)
            foreach (var level in new[]{5,18})
            foreach (var seconds in new[]{0d,0.5,1d,1.5})
            {
                var mark = Scene(attr.ToString(),level,seconds,only:attr);
                if (seconds==0.5) Check(mark.screen==(level==18),attr.ToString());
            }
            CheckHighLine(side, output);
        }
        if (errors.Count!=0) throw new InvalidDataException(string.Join(", ",errors));
    }

    // Koşu yarışında stoper önce yetişiyorsa kaleci gereksiz yere çıkmamalı.
    // Her iki rolde de topa ve kaleye olan mesafeler aynı.
    void CheckHighLine(int side,TextWriter output)
    {
        double X(double x) => side==0 ? x : 105-x;
        double Y(double y) => side==0 ? y : 68-y;
        foreach (int level in new[]{5,18})
        foreach (var role in new[]{PlayerRole.Goalkeeper,PlayerRole.SweeperKeeper})
        {
            var a = Team(fixtures[0].A); var b = Team(fixtures[0].B);
            var team = side==0 ? a : b;
            team.Tactic.Style = TacticStyle.Gegenpress;
            team.Tactic.Set(Instruction.DefensiveLine,2);
            int index = Array.FindIndex(Lineup.Pitch,s=>s.Code=="GK");
            Expect(team.Tactic.Roles.Set(index,RolePlan.Encode(role,RoleDuty.Defend)),"keeper role");
            team.Players.Single(p=>p.Id==team.Lineup.PlayerAt("GK")).Attributes[Attr.RushingOut]=55;
            var defender = team.Players.Single(p=>p.Id==team.Lineup.PlayerAt("DCL"));
            defender.Attributes[Attr.Pace]=defender.Attributes[Attr.Acceleration]=5*level;
            var sim = new MatchSim(world);
            sim.Begin(a,b,145002);
            var all = ((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            object At(int t,string pos) => all.Single(q=>(int)Read(q,"Team")==t && (string)Read(q,"Slot")==pos);
            object Call(string name,params object[] args) => typeof(MatchSim).GetMethod(name,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x));Set(p,"Y",Y(y));Set(p,"VX",0d);Set(p,"VY",0d);Set(p,"Energy",95d);
            }
            var keeper=At(side,"GK"); var cb=At(side,"DCL"); var carrier=At(1-side,"STC");
            var own=Read(cb,"Own"); var ball=Read(sim,"_b");
            Set(sim,"_tm",20d); Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
            Set(ball,"LastTeam",1-side); Set(ball,"Receiver",carrier); Set(ball,"FT0",20d); Set(ball,"FT1",23.5);
            // Yüksek çizgide iki rolün çıkış aralığının arasına bir ara pası.
            double target = 20 + GameConfig.Current.MatchLineSweep * 0.8;
            Set(ball,"FX1",X(target)); Set(ball,"FY1",Y(34));
            foreach (var p in all) Place(p,65,7);
            Place(keeper,target-12,34); Place(carrier,target+16,34); Place(cb,target+15,34);
            double time=(double)Call("ReachTime",cb,X(target),Y(34),1.3);
            double race=(double)Call("ReachTime",carrier,X(target),Y(34),1.3);
            double range=(double)Call("KeeperRange",keeper);
            Call("PositionKeeper",keeper,own,null!,55d,34d,false,false,false);
            bool rush=(bool)Read(keeper,"GkRush"), sweep=(bool)Read(keeper,"GkSweep");
            output.WriteLine($"{side},highLine{role},{level},,,,,,,,,,,,,{time:F3},{race:F3},{range:F3},{rush},{sweep}");
            Expect((time<race)==(level==18),$"cover race {side} {level} {time} {race}");
            Expect((range>0)==(role==PlayerRole.SweeperKeeper),"keeper depth");
            Expect(level!=18 || (!rush && !sweep),"covered ball");
            if (level==5) Expect(rush==(role==PlayerRole.SweeperKeeper),"sweeper cover");
        }
    }

    // Üçer gün arayla aynı 11. Maçlar arasında sadece kondisyon taşınır.
    // Rotasyon, antrenman, sakatlık tedavisi ve transferler bu kontrollü deneye dahil değil.
    public void CounterLoad(TextWriter output)
    {
        var jobs = (from n in Enumerable.Range(0,count)
                    from plan in new[]{"Control","Gegen","SlowRead","FastRead","LowStamina","HighStamina","WeakExit","SkilledExit"}
                    select (n,plan)).ToArray();
        var games = jobs.Select(job => {
            var (a,b) = fixtures[job.n%fixtures.Length];
            var ours = Team(a); var opp = Team(b);
            ours.Tactic.Style = job.plan=="Control" ? TacticStyle.ControlPossession : TacticStyle.Gegenpress;
            opp.Tactic.Style = TacticStyle.ControlPossession;
            foreach (var p in ours.Players.Where(x=>!x.IsGoalkeeper))
            {
                p.Condition = 95;
                if (job.plan is "LowStamina" or "HighStamina") p.Attributes[Attr.Stamina] = job.plan=="LowStamina" ? 30 : 90;
                if (job.plan is "SlowRead" or "FastRead")
                    foreach (var attr in PressReading) p.Attributes[attr] = job.plan=="SlowRead" ? 30 : 90;
            }
            if (job.plan is "WeakExit" or "SkilledExit")
                foreach (var p in opp.Players)
                    foreach (var attr in new[]{Attr.FirstTouch,Attr.Passing,Attr.Composure,Attr.Technique})
                        p.Attributes[attr] = job.plan=="WeakExit" ? 30 : 90;
            return (ours,opp);
        }).ToArray();
        var results = new string[jobs.Length];
        var firstGame = new (int losses,int joined,int lateLoss,int lateJoined,double end)[jobs.Length];
        Parallel.For(0,jobs.Length,Workers,i=>{
            var (ours,opp) = games[i]; var (n,plan) = jobs[i];
            var lines = new List<string>();
            int rounds = plan is "WeakExit" or "SkilledExit" or "SlowRead" or "FastRead" ? 1 : 3;
            for (int round=1; round<=rounds; round++)
            {
                int seed = 145001+n*3+round-1;
                var sim = new MatchSim(world){KeepFrames=true};
                var r = sim.Play(ours,opp,seed);
                CheckStats(r,seed);
                var ids = sim.FrameIds.Select((id,k)=>(id,k)).ToDictionary(x=>x.id,x=>x.k);
                var field = r.Players.Where(p=>p.Team==0 && p.Started && p.Slot!="GK").ToArray();
                Expect(field.Length==10 && r.Players.Select(p=>p.PlayerId).SequenceEqual(sim.FrameIds),"press roster");
                var home = field.Select(p=>ids[p.PlayerId]).ToArray();
                var team = ours.Players.ToDictionary(p=>p.Id);
                double start = field.Average(p=>team[p.PlayerId].Condition);
                double end = field.Average(p=>p.EnergyEnd);
                int[] losses=new int[2], joined=new int[2], won=new int[2], near=new int[2];
                int last=-1,half=0; double lostAt=-1;
                // Bir kayıp için tek pencere. Duran topu, devre arasını ve kaleciye giden topu dışarıda bırak.
                for (int k=1;k<sim.Frames.Count;k++)
                {
                    var a=sim.Frames[k-1]; var next=sim.Frames[k];
                    if (!Continuous(a,next,r)) { last=-1; lostAt=-1; continue; }
                    if (lostAt>=0 && a.T-lostAt>5) lostAt=-1;
                    if (!ids.TryGetValue(a.Holder,out int h)) continue;
                    int owner=r.Players[h].Team;
                    if (owner==0 && lostAt>=0) { won[half]++; lostAt=-1; }
                    if (owner==1 && last==0 && a.X[h]>55 && r.Players[h].Slot!="GK")
                    {
                        half=a.T<r.FirstHalfSeconds ? 0 : 1;
                        losses[half]++; lostAt=a.T;
                        bool first=false, second=false, close=false;
                        foreach (int j in home)
                        {
                            if (!Present(a,j)) continue;
                            if (next.Role[j]==1) first=true;
                            if (next.Role[j]!=2) continue;
                            second=true;
                            double dx=a.X[h]-a.X[j],dy=a.Y[h]-a.Y[j];
                            if (dx*dx+dy*dy<=64) close=true;
                        }
                        if (first && second) joined[half]++;
                        if (first && close) near[half]++;
                    }
                    last=owner;
                }
                for (int h=0;h<2;h++)
                    Expect(near[h]<=joined[h] && joined[h]<=losses[h] && won[h]<=losses[h],"press counts");
                if (round==1) firstGame[i]=(losses.Sum(),joined.Sum(),losses[1],joined[1],end);
                lines.Add($"{plan},{n},{round},{seed},{start:F3},{end:F3},{losses[0]},{joined[0]},{near[0]},{won[0]},{losses[1]},{joined[1]},{near[1]},{won[1]},{sim.PressBreaks[1]},{r.Stats[0].Shots},{r.Stats[1].Shots},{r.HomeGoals},{r.AwayGoals}");
                if (round==rounds) break;
                foreach (var pm in field)
                {
                    var p=team[pm.PlayerId];
                    p.Condition=Fitness.AfterMatch(p.Condition,pm.EnergyEnd);
                    for (int day=1;day<=2;day++)
                        p.Condition=Math.Min(100,p.Condition+Fitness.DailyRecovery(p,1,3*(round-1)+day,145001+n));
                }
            }
            results[i]=string.Join(Environment.NewLine,lines);
        });
        output.WriteLine("plan,pair,round,seed,start,end,loss1,joined1,near1,won1,loss2,joined2,near2,won2,broken,shots,against,gf,ga");
        foreach (var lines in results) output.WriteLine(lines);
        // Küçük denemelerde skor veya destek yüzdesi için eşik koyma.
        if (count<12) return;
        (double joined,double late,double energy) Summary(string plan)
        {
            var data=firstGame.Where((_,i)=>jobs[i].plan==plan).ToArray();
            return (data.Sum(x=>x.joined)/(double)data.Sum(x=>x.losses),
                data.Sum(x=>x.lateJoined)/(double)data.Sum(x=>x.lateLoss),data.Average(x=>x.end));
        }
        var strong=Summary("HighStamina"); var weak=Summary("LowStamina");
        Expect(strong.energy>weak.energy && strong.late>weak.late,"stamina and second-half support");
        Expect(Summary("FastRead").joined>Summary("SlowRead").joined,"collective reaction");
        Expect(Summary("Control").energy>Summary("Gegen").energy,"pressing workload");
    }
}
