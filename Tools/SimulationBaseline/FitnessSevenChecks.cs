using SuperLig.Core.Save;
using SuperLig.Core.Commands;
using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Tek değişkenli karşılaştırmalar, aynı tohum ve iki hücum yönü.
    public void FitnessSeven(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        var totals=new Dictionary<string,(double a,double b)>();
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=137001+n;
            double dir=team==0?1:-1;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
            MatchSim sim=null!;
            object ball=null!,own=null!,opp=null!,plan=null!,h=null!;
            object[] all=Array.Empty<object>();
            object At(string slot,int? who=null)=>all.Single(p=>(int)Read(p,"Team")==(who??team) && (string)Read(p,"Slot")==slot);
            object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Place(object p,double x,double y,double vx=0,double vy=0)
            {
                Set(p,"X",X(x));Set(p,"Y",Y(y));Set(p,"TX",X(x));Set(p,"TY",Y(y));
                Set(p,"X0",X(x));Set(p,"Y0",Y(y));Set(p,"VX",dir*vx);Set(p,"VY",dir*vy);
                Set(p,"SVX",dir*vx);Set(p,"SVY",dir*vy);Set(p,"Energy",95.0);
                Set(p,"NextDecision",21.0);Set(p,"ReqCd",50.0);Set(p,"ShakeCd",50.0);
                Set(p,"NoiseX",0.0);Set(p,"NoiseY",0.0);Set(p,"BeatenUntil",-100.0);
            }
            void Skill(object p,Attr attr,int v)
            {
                var copy=((Attributes)Read(p,"A")).Clone();copy[attr]=5*v;Set(p,"A",copy);
                var source=((Player)Read(p,"P")).MatchCopy();source.Attributes=copy;Set(p,"P",source);
                Set(p,"Comp",MatchRatings.Compute(source,copy));
            }
            void Start(double x,double y,double reception=0.5)
            {
                sim=new MatchSim(world);sim.Begin(a,b,seed);
                Set(sim,"_tm",20.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var sides=(object[])Read(sim,"_t");own=sides[team];opp=sides[1-team];plan=Read(own,"D");
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in all)Place(q,(int)Read(q,"Team")==team?5:98,5);
                h=At("MCL");Place(h,x,y);Set(h,"ReceivedAt",18.0);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",team);Set(ball,"X",X(x));Set(ball,"Y",Y(y));
                Set(plan,"Reception",reception);Set(h,"FaceX",dir);Set(h,"FaceY",0.0);
                Place(At("GK",1-team),103,34);
            }
            var data=new Dictionary<string,(double a,double b)>();
            void Record(string name,double v,double u=0)
            {
                Expect(double.IsFinite(v)&&double.IsFinite(u),name);
                data.Add(name,(v,u));
                var sum=totals.GetValueOrDefault(name);
                totals[name]=(sum.a+v,sum.b+u);
                output.WriteLine($"{team},{seed},{name},{v:F8},{u:F8}");
            }

            double F(object player,string key)=>(double)Read(player,key);

            (double pass,double sight,double lag,double focus,double accel,double speed,double reach,double shot,double error) ActionAt(int energy,bool pressure)
            {
                Start(52,34);Set(h,"Energy",(double)energy);Skill(h,Attr.Vision,18);
                ((Player)Read(h,"P")).Age=35;
                var m=At("MCR");Place(m,70,34);
                if(pressure)Place(At("MCL",1-team),52,35.25);
                var sight=((bool player,bool run))Call("PassSight",h,m,25.0,pressure,true,false);
                double stress=(double)Call("ClosingPressure",h);
                double pass=(double)Call("Execution",h,15.0,stress);
                double shot=(double)Call("ShotSkill",h,ChanceType.BoxShot,0.0,false);
                double lag=(double)Call("FocusDelay",h),focus=(double)Call("FocusTarget",h,0);
                double tired=(double)Call("Tire",h),accel=(double)Call("RunAcceleration",h,tired);
                double speed=(double)Call("SprintLimit",h,tired,false);
                double reach=(double)Call("ReachTime",h,X(31),Y(34),1.3);
                double err=0;sim.OnSkillSample=(_,tag,v)=>{if(tag=="Technique")err=v;};
                Call("Pass",h,m,false,false);
                return(pass,sight.run?1:0,lag,focus,accel,speed,reach,shot,err);
            }
            var fresh=ActionAt(100,false);var tired=ActionAt(40,false);
            var sharp=ActionAt(100,true);var spent=ActionAt(40,true);
            Expect(fresh.sight==tired.sight && sharp.sight==spent.sight,"vision isolated");
            Expect(tired.pass<fresh.pass && tired.pass/fresh.pass>spent.pass/sharp.pass,"pressure gradient");
            Expect(tired.shot<fresh.shot && tired.shot/fresh.shot>spent.shot/sharp.shot,"shot execution");
            Expect(spent.error>sharp.error && sharp.error>0,"actual pass spread");
            Expect(tired.lag>fresh.lag && tired.focus>fresh.focus && tired.accel<fresh.accel &&
                   tired.speed<fresh.speed && tired.reach>fresh.reach,"physical fatigue");
            Record("passRetained",tired.pass/fresh.pass,spent.pass/sharp.pass);
            Record("runSeen",fresh.sight,tired.sight);Record("focus",fresh.focus,tired.focus);
            Record("reaction",fresh.lag,tired.lag);Record("tracking",fresh.reach,tired.reach);
            Record("acceleration",fresh.accel,tired.accel);Record("sprintLimit",fresh.speed,tired.speed);
            Record("shotRetained",tired.shot/fresh.shot,spent.shot/sharp.shot);Record("pressedPass",sharp.error,spent.error);

            (double burst,double cost,double speed) Exert(int stamina,int natural,int rhythm,bool running,double energy=85)
            {
                Start(35,34);var runner=At("MCR");Place(runner,50,25,running?6.7:0);
                Skill(runner,Attr.Stamina,stamina);Skill(runner,Attr.NaturalFitness,natural);
                Set(runner,"Energy",energy);Set(runner,"SharpTire",MatchRatings.SharpnessTire(rhythm));
                Set(runner,"Chase",running);Set(runner,"Sprint",running);Set(runner,"Burst",0.55);
                Set(runner,"TX",X(running?80:50));Set(runner,"FaceX",dir);Set(runner,"FaceY",0.0);
                Call("Move");
                return(F(runner,"Burst"),energy-F(runner,"Energy"),Math.Abs(F(runner,"VX")));
            }
            var lowSt=Exert(4,12,85,true);var highSt=Exert(18,12,85,true);
            var lowFit=Exert(12,4,85,false);var highFit=Exert(12,18,85,false);
            var tiredFit=Exert(12,18,85,false,40);
            Expect(lowSt.cost>highSt.cost && lowSt.burst<highSt.burst,$"stamina {lowSt} {highSt}");
            Expect(highFit.burst>lowFit.burst && lowFit.cost==highFit.cost && tiredFit.burst<highFit.burst,"natural fitness");
            Expect(Exert(12,4,85,true)==Exert(12,18,85,true),"same sprint cost");
            double burn=Exert(12,12,85,true).cost,unfit=Exert(12,12,20,true).cost;
            Expect(unfit>burn && burn==Exert(12,12,100,true).cost,"sharpness cost");
            Record("staminaCost",lowSt.cost,highSt.cost);Record("sprintReserve",lowSt.burst,highSt.burst);
            Record("restored",lowFit.burst-0.55,highFit.burst-0.55);Record("rhythmCost",unfit,burn);
            double Recovery(int natural)
            {
                Skill(h,Attr.NaturalFitness,natural);var player=(Player)Read(h,"P");player.Condition=55;
                return Enumerable.Range(0,32).Average(day=>Fitness.DailyRecovery(player,1,day,seed));
            }
            double slow=Recovery(4),fast=Recovery(18);
            Expect(fast>slow,"daily gain");Record("recovery",slow,fast);

            if(n==0)
            {
                var input=team==0?a:b;
                var first=input.Players.Single(x=>x.Id==input.Lineup.PlayerAt("MCL"));
                int before=first.Condition;
                foreach(int c in new[]{0,1,15,29,30,31,60,80,100})
                {
                    first.Condition=c;
                    var sim2=new MatchSim(world){KeepFrames=true};sim2.Begin(a,b,seed);
                    var legacy=new MatchEngine(world);legacy.Begin(a,b,seed);
                    double initial=sim2.Live(team).Single(x=>x.PlayerId==first.Id).Energy;
                    double other=legacy.Live(team).Single(x=>x.PlayerId==first.Id).Energy;
                    Expect(initial==c && other==c && sim2.EnergyAt(first.Id,0)==c,"start "+c);
                    Record("kickoff"+c,initial,other);
                }
                first.Condition=before;
            }

            if(team==1 && n==count-1)
            {
                // Son deneme yalnız bu test sürecinin geçici dünyasında bir gün işler.
                var club=fixtures[0].A;
                var squad=world.PlayersOf(club).Where(q=>!q.Injured).Take(5).ToArray();
                foreach(var player in squad)player.Condition=55;
                var today=world.Calendar.Today;
                var friendly=new Match{Date=today,Competition=CompetitionKind.Friendly,HomeClubId=club.Id,
                    AwayClubId=fixtures[0].B.Id,Played=true};
                var report=new MatchReport{TotalSeconds=5400};
                report.Players.Add(new PlayerMatch{PlayerId=squad[0].Id,OnSecond=0,Started=true});
                report.Players.Add(new PlayerMatch{PlayerId=squad[1].Id,OnSecond=5380});
                report.Players.Add(new PlayerMatch{PlayerId=squad[2].Id,OnSecond=-1});
                friendly.Summary=MatchSummary.From(report);
                world.Friendlies.Add(friendly);
                var session=new GameSession(world,occupiedSeats:1);
                int day=world.Calendar.DayIndex;
                double staff=StaffEffects.RecoveryFactor(world,club);
                int Expected(Player player)=>Math.Min(100,player.Condition+Fitness.DailyRecovery(player,staff,day,world.Settings.Seed));
                squad[4].Condition=99;
                int bench=Expected(squad[2]),outside=Expected(squad[3]);
                typeof(GameSession).GetMethod("DailyCondition",StateFields)!.Invoke(session,new object[]{day,today.DayOfWeek});
                Expect(squad[0].Condition==55 && squad[1].Condition==55,"played including 20 seconds");
                Expect(squad[2].Condition==bench && squad[3].Condition==outside && squad[4].Condition==100,"unused");
                Expect(Fitness.AfterMatch(8,4)==8 && Fitness.AfterMatch(85,6)==15,"post-match guard");
                Record("unusedGain",bench-55,outside-55);Record("playedGain",squad[0].Condition-55,squad[1].Condition-55);
                world.Friendlies.Remove(friendly);
            }

            double Half(int natural,int age,double spent,bool hurt=false)
            {
                Start(55,34);Skill(h,Attr.NaturalFitness,natural);
                var player=(Player)Read(h,"P");player.Age=age;
                return Fitness.HalfTimeEnergy(player,90,90-spent,hurt)-(90-spent);
            }
            double weakHalf=Half(4,25,20),strongHalf=Half(18,25,20),veteran=Half(18,36,20);
            Expect(strongHalf>weakHalf && strongHalf>veteran && Half(18,25,4)<strongHalf,"half time");
            Expect(Half(18,25,0)==0 && Half(18,25,45,true)==0 && Half(18,25,75)<7,"rest cap");
            Record("halfNatural",weakHalf,strongHalf);Record("halfAge",strongHalf,veteran);
            Record("halfEffort",Half(18,25,4),strongHalf);
            if(n==0)
            {
                Start(55,34);sim.KeepFrames=true;
                Set(h,"Base",90.0);Set(h,"Energy",70.0);Set(h,"Burst",0.1);
                var player=(Player)Read(h,"P");var benchPlayer=all.First(q=>(int)Read(q,"Team")==team && !(bool)Read(q,"_on"));
                double unmoved=F(benchPlayer,"Energy");
                Set(sim,"_tm",(double)sim.Report.FirstHalfSeconds);
                sim.Step();
                double expected=Fitness.HalfTimeEnergy(player,90,70,false);
                Expect(sim.HalfTimeReached && Math.Abs(sim.EnergyAt(player.Id,sim.Report.FirstHalfSeconds)-expected)<0.01 &&
                    F(h,"Burst")>0.9 && F(benchPlayer,"Energy")==unmoved,"half time log");
                Record("halfLog",expected,F(h,"Energy"));
            }

            if(n==0)
            {
                // Aynı oyuncu, aynı başlangıç enerjisi. Geçmiş özetlerde yalnızca fikstür aralığı değişiyor.
                var owner=team==0?a:b;
                int id=owner.Lineup.PlayerAt("MCR") ?? throw new InvalidDataException("MCR");
                var dates=new List<Match>();
                (double load,double reserve,double risk,int week,int month) Series(int gap,int mins=90,string slot="MCR")
                {
                    foreach(var f in dates)world.Friendlies.Remove(f);
                    dates.Clear();
                    foreach(int ago in new[]{gap,2*gap,3*gap,4*gap,0,-1,29})
                    {
                        var x=new Match { Date=world.Calendar.Today.AddDays(-ago),Competition=CompetitionKind.Friendly,
                            Played=true,HomeClubId=fixtures[0].A.Id,AwayClubId=fixtures[0].B.Id,Summary=new MatchSummary() };
                        x.Summary.Players.Add(new MatchPlayerLine{PlayerId=id,Slot=slot,Minutes=mins,Started=true});
                        dates.Add(x);world.Friendlies.Add(x);
                    }
                    Start(35,34);var runner=At("MCR");
                    var load=(Fitness.MatchLoad)Read(runner,"Load");
                    double risk=(double)Call("InjuryWeight",runner);
                    Place(runner,50,25);Set(runner,"Burst",0.30);Set(runner,"Chase",true);Set(runner,"Sprint",false);
                    for(int i=0;i<4;i++)Call("Move");
                    return(load.Fatigue,F(runner,"Burst"),risk,load.WeekMinutes,load.MonthMinutes);
                }
                var regular=Series(7);var packed=Series(3);var cameo=Series(3,15);var keeper=Series(3,90,"GK");
                Expect(regular.week==90 && packed.week==180 && packed.month==360 && regular.month==360,"7 and 28 day windows");
                Expect(packed.load>regular.load && packed.reserve<regular.reserve && packed.risk>regular.risk,"fixture pressure");
                Expect(cameo.load<packed.load && keeper.load<packed.load && Series(3,120).load>packed.load,"minutes and role");
                Expect(Series(30).load==0 && Series(3,0).load==0,"rest and unused");
                Record("fixtureLoad",regular.load,packed.load);Record("fixtureReserve",regular.reserve,packed.reserve);
                Record("fixtureRisk",regular.risk,packed.risk);Record("minutesWeek",regular.week,packed.week);
                foreach(var f in dates)world.Friendlies.Remove(f);
            }

            if(team==1 && n==count-1)
            {
                var club=fixtures[0].A;var player=world.PlayersOf(club).First(p=>!p.Injured);
                var session=new GameSession(world,occupiedSeats:1);
                int day=world.Calendar.DayIndex+9;
                day=Enumerable.Range(day,14).First(d=>!session.IsMatchDay(club.Id,d));
                DateTime date=world.Settings.SeasonStart.AddDays(day);
                int scheduled=0;
                for(int d=day-7;d<=day;d++)
                {
                    club.Training.Set(d,TrainingSession.Physical,TrainingSession.Physical);
                    if(d>day-7 && !session.IsMatchDay(club.Id,d))scheduled+=6;
                }
                var marks=new List<Match>();
                foreach(var ago in new[]{3,6,9,12})
                {
                    var fixture=new Match{Date=date.AddDays(-ago),Competition=CompetitionKind.Friendly,HomeClubId=club.Id,
                        AwayClubId=fixtures[0].B.Id,Played=true,Summary=new MatchSummary()};
                    fixture.Summary.Players.Add(new MatchPlayerLine{PlayerId=player.Id,Slot="MCL",Minutes=90});
                    if(ago<=6 && !session.IsMatchDay(club.Id,day-ago))scheduled-=6;
                    marks.Add(fixture);world.Friendlies.Add(fixture);
                }
                int week=(int)typeof(GameSession).GetMethod("WeeklyTrainingLoad",StateFields)!.Invoke(session,new object[]{club,day,6})!;
                Expect(week==scheduled,"weekly training "+week+"/"+scheduled);
                var load=Fitness.RecentLoads(world,date)[player.Id];
                double exercise=Fitness.TrainingStrain(load,week,6),rest=Fitness.TrainingStrain(load,week,0);
                Expect(rest==0 && exercise>Fitness.TrainingStrain(default,week,6) && exercise<1,"session strain");
                Expect(Fitness.TrainingStrain(load,42,6)>Fitness.TrainingStrain(load,18,6),"weekly intensity");
                player.Condition=65;
                int physical=Fitness.DailyGain(player,1,day,seed,TrainingSession.Physical,TrainingSession.Physical)-(int)Math.Round(2*exercise);
                int resting=Fitness.DailyGain(player,1,day,seed,TrainingSession.Rest,TrainingSession.Rest);
                Expect(resting>physical,"rest decision");Record("trainingWeek",week,load.WeekMinutes);
                Record("trainingStrain",exercise,rest);Record("netRecovery",physical,resting);

                // İki ayrı gün sonu aynı kayıt kopyasından başlar. Kayda yeni bir alan eklenmez.
                var bytes=SaveGame.ToBytes(session,0);
                int ApplyDay(TrainingSession kind,double strain)
                {
                    var loaded=SaveGame.FromBytes(bytes,out _);
                    var teamCopy=loaded.World.GetClub(club.Id);
                    var copy=loaded.World.GetPlayer(player.Id);
                    var restored=Fitness.RecentLoads(loaded.World,date)[copy.Id];
                    Expect(restored.WeekMinutes==180 && restored.MonthMinutes==360 &&
                           restored.Fatigue==load.Fatigue,$"saved workload {restored.WeekMinutes}/{restored.MonthMinutes} {load.Fatigue}/{restored.Fatigue}");
                    teamCopy.Training.Set(day,kind,kind);
                    int before=copy.Condition;
                    double factor=StaffEffects.RecoveryFactor(loaded.World,teamCopy);
                    // Gün 0'daki kadro testinde AI için de bireysel plan açıldı.
                    // Önceki testte bu yük yalnız insan kulüpleri için etkindi.
                    Expect(copy.FocusAttr==player.FocusAttr && copy.LearningPosition==player.LearningPosition,"saved training targets");
                    int expected=Fitness.DailyGain(copy,factor,day,loaded.World.Settings.Seed,kind,kind,individual:true)-(int)Math.Round(2*strain);
                    typeof(GameSession).GetMethod("DailyCondition",StateFields)!.Invoke(loaded,new object[]{day,date.DayOfWeek});
                    Expect(!copy.Injured && copy.Condition-before==expected,$"daily training {kind} {copy.Condition-before}/{expected}");
                    return copy.Condition-before;
                }
                int hardDay=ApplyDay(TrainingSession.Physical,exercise),restDay=ApplyDay(TrainingSession.Rest,0);
                Expect(hardDay<restDay,"daily training recovery");
                Record("savedDailyGain",hardDay,restDay);
                foreach(var f in marks)world.Friendlies.Remove(f);
            }

            if(n==0)
            {
                // Top kaybında iki yakın destek aranır. İkinci oyuncunun mesafesi ve enerjisi değişir.
                bool Support(double distance,double energy)
                {
                    Start(60,34);
                    var other=At("MCR");Place(other,60,34+distance);Set(other,"Energy",energy);
                    var carrier=At("MCL",1-team);Place(carrier,60,34);
                    Set(ball,"Holder",carrier);Set(ball,"LastTeam",1-team);
                    return (bool)Call("CounterSupport",own,X(60),Y(34));
                }
                bool rested=Support(16,95),tiredSupport=Support(16,40),close=Support(8,40);
                Expect(rested && !tiredSupport && close,"counterpress support");
                Record("supportAt16m",rested?1:0,tiredSupport?1:0);
                Record("supportAt8m",Support(8,95)?1:0,close?1:0);
            }

            if(n==1)
            {
                var owner=team==0?a:b;var rival=team==0?b:a;
                var dates=new List<Match>();
                foreach(int age in new[]{1,3,5,7,9,11})
                {
                    var fixture=new Match{Date=world.Calendar.Today.AddDays(-age),Competition=CompetitionKind.Friendly,Played=true,
                        HomeClubId=owner.Club.Id,AwayClubId=rival.Club.Id,Summary=new MatchSummary()};
                    dates.Add(fixture);world.Friendlies.Add(fixture);
                }
                int[] Starters()
                {
                    var policy=new Tactic();
                    AiTactics.Prepare(world,owner.Club,rival.Club,policy,new AiTactics.Context{Date=world.Calendar.Today});
                    return policy.Lineup.Slots.Where(kv=>Lineup.IsPitchCode(kv.Value)).Select(kv=>kv.Key).ToArray();
                }
                var normal=Starters();
                foreach(var fixture in dates)
                    foreach(var id in normal.Append(owner.Lineup.PlayerAt("MCL")!.Value).Distinct())
                        fixture.Summary.Players.Add(new MatchPlayerLine{PlayerId=id,Slot=world.GetPlayer(id).IsGoalkeeper?"GK":"MCL",Minutes=90});
                var rotated=Starters();
                Expect(normal.Length==11 && rotated.Length==11 && rotated.SequenceEqual(Starters()) && rotated.Intersect(normal).Count()<11,"AI lineup");
                Record("rotationXI",11,rotated.Intersect(normal).Count());
                bool Replaced(bool human,bool loaded)
                {
                    owner.Human=human;Start(60,34);
                    if(!loaded)Set(h,"Load",default(Fitness.MatchLoad));
                    Set(h,"Energy",63.0);Set(sim,"_period",1);Set(sim,"_tm",sim.Report.FirstHalfSeconds+900.0);
                    Set(ball,"Holder",null!);Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Dead"));
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"ThrowIn"));
                    Call("AutoSubs");owner.Human=true;
                    return !(bool)Read(h,"_on");
                }
                bool none=Replaced(false,false),ai=Replaced(false,true),human=Replaced(true,true);
                Expect(!none && ai && !human,"manual control");Record("rotationSub",ai?1:0,human?1:0);
                foreach(var f in dates)world.Friendlies.Remove(f);
            }
        }
    }

    // İlk 11'den maçı tamamlayanların ekran günlüğü. Uzatma dakikaları devrenin son dilimine dahildir.
    public void EnergyByRole(TextWriter output)
    {
        output.WriteLine("seed,team,id,slot,period,seconds,start,end,loss,halfGain");
        for(int i=0;i<count;i++)
        {
            var (home,away)=fixtures[i%fixtures.Length];
            var a=Team(home);var b=Team(away);
            foreach(var player in a.Players.Concat(b.Players)){player.Condition=95;player.Sharpness=85;}
            int seed=149001+i;
            var sim=new MatchSim(world){KeepFrames=true};
            var report=sim.Play(a,b,seed);
            double half=report.HalfTimeAt;
            Expect(half==report.Events.Single(e=>e.Type==MatchEventType.HalfTime).At &&
                (int)half==report.FirstHalfSeconds, "half time clock");
            double[] cut={0,900,1800,half,half+900,half+1800,report.TotalSeconds};
            int tested=0;
            foreach(var pm in report.Players.Where(x=>x.Started && x.OffSecond<0 && x.Injury==null && !x.Red))
            {
                double At(double t)=>sim.EnergyAt(pm.PlayerId,t);
                double gain=At(half)-At(half-0.001);
                Expect(At(0)==95 && gain>=0 && gain<=7.5,$"half time energy {seed}/{pm.PlayerId} at {half}, gain {gain}");
                double total=0;
                for(int j=0;j<6;j++)
                {
                    double start=At(cut[j]);
                    double end=j==5?pm.EnergyEnd:j==2?At(half-0.001):At(cut[j+1]);
                    double loss=start-end;
                    double seconds=cut[j+1]-cut[j];
                    Expect(seconds>0 && loss>=0 && end>=0 && start<=95,"energy by period");
                    total+=loss;
                    output.WriteLine($"{seed},{pm.Team},{pm.PlayerId},{pm.Slot},{j+1},{seconds},{start:F6},{end:F6},{loss:F6},{(j==2?gain:0):F6}");
                }
                Expect(Math.Abs(95-total+gain-pm.EnergyEnd)<1e-6,"energy balance");
                tested++;
            }
            Expect(tested>0,"empty match");
        }
    }
}
