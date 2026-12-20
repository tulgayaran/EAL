using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Paired 4-3-3 inputs. No career writes. Plan names and the same seed travel with each row.
    public void Matchups(TextWriter file)
    {
        file.WriteLine("style,rival,seed,club,other,goals,against,xg,xga,shots,oppShots,passes,completed,through,wideThrough,switches,cutbacks,pressEscapes,opponentEscapes,counters,oppCounters,offsides,tackles,fouls,hash");
        var jobs=(from i in Enumerable.Range(0,count)
                  from us in Tactic.Styles from them in Tactic.Styles
                  select (i,us,them)).ToArray();
        var results=new string[jobs.Length];
        Parallel.For(0,jobs.Length,Workers,k=>{
            var (n,us,them)=jobs[k];var (home,away)=fixtures[n%fixtures.Length];
            var a=Team(home);var b=Team(away);
            a.Tactic.Style=us;b.Tactic.Style=them;
            int seed=131001+n,through=0,wide=0,switched=0,cut=0;
            var sim=new MatchSim(world);
            sim.OnPassAttempt=(team,kind,dx,d,pressure)=>{
                if(team!=0 || kind is not ("through" or "pass"))return;
                double across=Math.Sqrt(Math.Max(0,d*d-dx*dx));
                if(kind=="through"){through++;if(across>=12)wide++;}
                if(across>=25 && dx>=-4)switched++;
                if(dx<0 && across>=6 && sim.Frames.Count>0)
                {
                    var f=sim.Frames[^1];
                    if(f.BallX>84 && Math.Abs(f.BallY-34)>12 && f.BallX+dx>76)cut++;
                }
            };
            sim.KeepFrames=true;
            var report=sim.Play(a,b,seed);
            CheckStats(report,seed);
            var s=report.Stats[0];var o=report.Stats[1];
            results[k]=FormattableString.Invariant($"{us},{them},{seed},{home.Id},{away.Id},{s.Goals},{o.Goals},{s.Xg:F5},{o.Xg:F5},{s.Shots},{o.Shots},{s.Passes},{s.PassesOk},{through},{wide},{switched},{cut},{sim.PressBreaks[0]},{sim.PressBreaks[1]},{s.Counters},{o.Counters},{s.Offsides},{s.Tackles},{s.Fouls},{hash(report)}");
        });
        foreach(var row in results)file.WriteLine(row);
    }

    public void MatchupCases(TextWriter output)
    {
        output.WriteLine("side,case,value,reference");
        for(int side=0;side<2;side++)
        {
            double sign=side==0?1:-1;
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            var sim=new MatchSim(world);
            object own=null!,opp=null!,ball=null!;
            object[] all=Array.Empty<object>();
            object At(string slot,bool rival=false)=>all.Single(p=>(int)Read(p,"Team")==(rival?1-side:side) && (string)Read(p,"Slot")==slot);
            object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Check(string name,double v,double other,bool good)
            {
                output.WriteLine(FormattableString.Invariant($"{side},{name},{v:F6},{other:F6}"));
                Expect(good,$"{name} {side} {v} / {other}");
            }
            void Place(object q,double x,double y,double vx=0,double vy=0)
            {
                Set(q,"X",X(x));Set(q,"Y",Y(y));Set(q,"TX",X(x));Set(q,"TY",Y(y));
                Set(q,"VX",sign*vx);Set(q,"VY",sign*vy);Set(q,"FaceX",sign);Set(q,"FaceY",0d);
                Set(q,"Energy",95d);Set(q,"BeatenUntil",-100d);Set(q,"ReceivedAt",18d);
                Set(q,"ReqCd",-100d);Set(q,"NextDecision",21d);Set(q,"MustPass",false);
            }
            void Skill(object q,int value,params Attr[] attrs)
            {
                var a=((Attributes)Read(q,"A")).Clone();
                foreach(var attr in attrs)a[attr]=5*value;
                Set(q,"A",a);
            }
            object Setup(string slot,double x,double y,Action<Tactic,Tactic>? configure=null)
            {
                var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
                var t=(side==0?a:b).Tactic;var other=(side==0?b:a).Tactic;
                t.Style=TacticStyle.ControlPossession;other.Style=TacticStyle.Gegenpress;
                configure?.Invoke(t,other);
                sim=new MatchSim(world);sim.Begin(a,b,131001);
                Set(sim,"_tm",20d);Set(sim,"_turnoverAt",0d);
                Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var teams=(object[])Read(sim,"_t");own=teams[side];opp=teams[1-side];
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in all)Place(q,(int)Read(q,"Team")==side?6:98,4);
                var h=At(slot);Place(h,x,y);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",side);Set(ball,"X",X(x));Set(ball,"Y",Y(y));
                return h;
            }

            double Settle(int quality,bool pressed,bool blocked,double spill=0,bool high=false)
            {
                var h=Setup("MCL",34,26);
                Set(h,"ReceivedFrom",1);Set(h,"ReceivedAt",20d);Set(h,"HeavyTouch",spill);
                Set(ball,"FX0",X(24));Set(ball,"FX1",X(34));Set(ball,"FY0",Y(26));Set(ball,"FY1",Y(26));
                Set(ball,"FT0",19.3);Set(ball,"FT1",20d);Set(ball,"Lofted",high);
                Skill(h,quality,Attr.FirstTouch,Attr.Technique,Attr.Vision,Attr.Decisions,Attr.Balance);
                Place(At("MCR"),45,32);
                if(pressed)Place(At("STC",true),32,26,2);
                if(blocked)Place(At("MCR",true),39.5,29);
                Call("FirstContact",h);
                return (double)Read(h,"NextDecision")-20;
            }
            double exit=Settle(18,true,false),weak=Settle(6,true,false);
            Check("press-release",exit,weak,exit==0 && weak>0);
            foreach(var item in new[]{("blocked",Settle(18,true,true)),("unhurried",Settle(18,false,false)),
                ("spill",Settle(18,true,false,0.7)),("aerial",Settle(18,true,false,0,true))})
                Check("press-"+item.Item1,item.Item2,exit,item.Item2>exit);

            bool Screen(int press,bool free,bool near)
            {
                var h=Setup("DCL",23,30,(_,r)=>r.Set(Instruction.Pressing,press));
                var first=At("STC",true);var second=At("WL",true);
                Place(first,near?28:39,30);Place(second,30,42);
                Place(At("DL"),26,43);
                if(!free)Place(At("WR",true),25,38);
                var screen=(System.Runtime.CompilerServices.ITuple)Call("BuildScreen",first,second,h,82d);
                return screen[0]==At("DL") && (double)screen[1]! is >78 and <82 && (double)screen[2]! is >28 and <38;
            }
            bool clear=Screen(2,true,true);
            Check("build-screen",clear?1:0,0,clear);
            Check("build-guards",0,0,!Screen(-2,true,true)&&!Screen(2,true,false)&&!Screen(2,false,true));
            bool WideRun(double vx,bool covered,int reception=0)
            {
                var h=Setup("MCL",29,22,(a,_)=>a.Set(Instruction.PassReception,reception));
                var wing=At("WL");Place(wing,46,10,vx);
                Place(At("DR",true),covered?52:30,10);
                Place(At("DCR",true),74,32);
                return (bool)Call("OpenFlankRun",h,wing,opp,0d);
            }
            Check("vacant-flank",1,0,WideRun(4,false)&&!WideRun(4,true));
            Check("flank-guards",0,0,!WideRun(0,false)&&!WideRun(4,false,-1));
            bool CanFeed(bool back,bool hold)
            {
                var h=Setup("MCL",29,22,(a,_)=>a.Set(Instruction.CounterAttack,hold?-1:1));
                Skill(h,20,Attr.Vision,Attr.Decisions);
                Set(sim,"_turnoverAt",19d);Set(h,"NextDecision",19d);
                Place(At("WL"),46,10,4);
                Place(At("DR",true),back?52:30,10);
                Place(At("DCR",true),74,32);
                bool offered=false;
                sim.OnDecide=(_,_,_,options,_)=>offered=options.Any(q=>q.kind==5 && Math.Abs(q.mx-46)<0.1);
                Call("Decide");
                return offered;
            }
            Check("flank-in-decision",1,0,CanFeed(false,false)&&!CanFeed(true,false)&&!CanFeed(false,true));

            double Race(double speed,double keeperX)
            {
                Setup("MCL",33,32);
                var r=At("STC");Place(r,51,32,4);
                Set(r,"MaxSpeed",speed);
                Place(At("DCL",true),53,36,3.5);
                Place(At("GK",true),keeperX,32);
                return (double)Call("PassRace",r,opp,X(65),Y(32),2.2);
            }
            double quick=Race(8.5,94),slow=Race(5,94),sweeper=Race(8.5,65);
            Check("depth-race",quick,slow,quick>slow);
            Check("depth-keeper",quick,sweeper,quick>sweeper);
            double Lead(double speed)
            {
                var h=Setup("MCL",29,32);
                var runner=At("STC");Place(runner,50,32,4);
                Set(runner,"MaxSpeed",speed);
                var aim=((double run,double y))Call("ThroughAim",h,runner,1d,false);
                return aim.run;
            }
            double fastBall=Lead(8.5),shortBall=Lead(5);
            Check("depth-lead",fastBall,shortBall,fastBall>shortBall);
            var winger=Setup("WL",68,17,(a,_)=>a.Set(Instruction.Width,2));
            var full=At("DL");Place(full,56,11);
            Place(At("DCL"),45,26);Place(At("DCR"),46,41);
            Set(Read(own,"D"),"Forward",0.55);
            Place(At("STC",true),50,34);
            int Route()=>((ValueTuple<int,double,double>)Call("FullbackRoute",full,winger,opp,86d)).Item1;
            int secured=Route();
            Place(At("WL",true),52,45);
            int level=Route();
            Place(At("DMC"),56,30);
            int restored=Route();
            Check("cover-spare",secured,level,secured==2&&level==1&&restored==2);
            Place(At("WR",true),49,9);
            Check("cover-free-runner",Route(),restored,Route()==1);
            Place(At("WR",true),97,8);
            Place(At("DCL",true),76,32);Place(At("DCR",true),74,26);
            double Outside()=>(double)Call("OutsideRoom",full,opp,68d,-1d);
            double narrow=Outside();
            Place(At("DR",true),74,9);
            double wide=Outside();
            Check("width-observed",narrow,wide,narrow>wide&&wide==0);
            Place(At("DR",true),74,18,0,-6);
            Check("width-recovery",Outside(),narrow,Outside()<narrow);
            Place(At("DR",true),76,25);
            Place(At("DCL",true),76,30);
            Set(full,"HolderOut",true);
            int overlap=Route();
            Place(At("DR",true),75,6);
            Check("overlap-open",overlap,Route(),overlap==2&&Route()!=2);
            void Pack()
            {
                int i=0;
                foreach(string s in new[]{"DCL","DCR","MCL","MCR","DMC"})
                    Place(At(s,true),89+(i%2)*3,22+5*i++);
            }
            double Recycle(int patience,bool packed,bool marked,double distance)
            {
                var h=Setup("WL",85,9,(a,_)=>a.Set(Instruction.Patience,patience));
                if(packed)Pack();
                Set(h,"NextDecision",19d);
                Skill(h,20,Attr.Decisions,Attr.Vision);
                Place(At("DL"),85-distance,13);
                if(marked)Place(At("WR",true),85-distance,14);
                double value=0;
                sim.OnDecide=(_,_,_,options,_)=>value=options.FirstOrDefault(q=>q.kind==0 && Math.Abs(q.mx-85+distance)<0.1).u;
                Call("Decide");
                return value;
            }
            double reset=Recycle(1,true,false,14);
            Check("deep-recycle",reset,0,reset>0&&Recycle(-1,true,false,14)==0&&Recycle(1,false,false,14)==0);
            Check("deep-guard",0,reset,Recycle(1,true,true,14)==0&&Recycle(1,true,false,24)==0);
            double Switch(bool mark,int patience)
            {
                var h=Setup("WL",72,12,(a,_)=>a.Set(Instruction.Patience,patience));
                Pack();Place(At("WR"),75,55);
                Set(h,"NextDecision",19d);Skill(h,20,Attr.Vision,Attr.Decisions);
                if(mark)Place(At("DL",true),75,54);
                double value=0;
                sim.OnDecide=(_,_,_,options,_)=>value=options.FirstOrDefault(q=>q.kind==0&&Math.Abs(q.mx-75)<0.1).u;
                Call("Decide");
                return value;
            }
            double freeSwitch=Switch(false,1),coveredSwitch=Switch(true,1);
            Check("deep-switch",freeSwitch,coveredSwitch,freeSwitch>coveredSwitch&&freeSwitch>Switch(false,-1));
            double Edge(bool safe,bool outlet=true)
            {
                Setup("WL",93,6,(a,_)=>a.Set(Instruction.Patience,1));Pack();
                Set(Read(own,"D"),"Forward",0.38);
                var edge=At("MCL");Place(edge,74,32);
                if(outlet)Place(At("DL"),81,10);
                Place(At("DCL"),48,26);Place(At("DCR"),45,40);
                if(!safe)
                {
                    Place(At("STC",true),52,33);Place(At("WR",true),54,21);Place(At("WL",true),54,45);
                }
                Call("Behave");
                return (bool)Read(edge,"BoxOn")?(double)Read(edge,"RawTX2"):0;
            }
            double support=Edge(true),unsafeRun=Edge(false);
            Check("deep-cutback-position",support,unsafeRun,Math.Abs(support-86)<0.01&&unsafeRun==0 && Edge(true,false)==0);
            double Decoy(bool draws,bool switchDefender,bool still,int skill)
            {
                var h=Setup("DMC",55,32,(_,r)=>r.Set(Instruction.Marking,2));
                var mover=At("STC");var runner=At("MCR");
                Place(mover,74,36,0,still?0:4);
                Place(At("DCL",true),75,36,0,draws?4:0);
                Place(runner,64,32,3);
                Skill(runner,skill,Attr.Teamwork,Attr.OffTheBall,Attr.Anticipation,Attr.Decisions);
                if(switchDefender)Place(At("DCR",true),74,31);
                return (double)Call("RunOption",h,runner,X(74),Y(32),opp);
            }
            double gap=Decoy(true,false,false,18),stays=Decoy(false,false,false,18);
            Check("decoy-follow",gap,stays,gap>0 && stays==0);
            Check("decoy-handover",Decoy(true,true,false,18),gap,Decoy(true,true,false,18)==0);
            Check("decoy-stopped",Decoy(true,false,true,18),gap,Decoy(true,false,true,18)==0);
            Check("decoy-reading",gap,Decoy(true,false,false,6),gap>Decoy(true,false,false,6));
            double Overrun(int order,int skill,int balance,double approach,double dx,double dy)
            {
                var h=Setup("WL",65,16,(_,r)=>r.Set(Instruction.Tackling,order));
                var d=At("DR",true);
                Place(h,65,16,4);Place(d,66.4,17,-approach);
                Set(h,"TapAt",20d);Set(ball,"X",X(65+dx));Set(ball,"Y",Y(16+dy));
                Skill(h,skill,Attr.Agility,Attr.Technique,Attr.Dribbling);
                Skill(d,balance,Attr.Anticipation,Attr.Balance);
                return (double)Call("TackleOverrun",h,d);
            }
            double evade=Overrun(1,18,6,6,0.8,-0.5);
            double stiff=Overrun(1,6,6,6,0.8,-0.5);
            double alert=Overrun(1,18,18,6,0.8,-0.5);
            Check("rush-agility",evade,stiff,evade>stiff&&stiff>0);
            Check("rush-balance",evade,alert,evade>alert&&alert>0);
            Check("rush-retreat",0,evade,Overrun(1,18,6,-4,0.8,-0.5)==0&&Overrun(1,18,6,0,0.8,-0.5)==0);
            Check("rush-touch",0,evade,Overrun(1,18,6,6,1.2,0.9)==0&&Overrun(1,18,6,6,2.2,-0.5)==0);
            Check("rush-tactics",0,evade,Overrun(-1,18,6,6,0.8,-0.5)==0&&Overrun(0,18,6,6,0.8,-0.5)==0);
            double Chance(double chance)=>(double)Call("DribbleChance",chance);
            double limit=GameConfig.Current.MatchDribbleWinMax;
            Check("dribble-floor",Chance(0.40),0.40,Chance(0.40)==0.40);
            Check("dribble-curve",Chance(limit+0.05),Chance(limit),Chance(limit+0.05)>Chance(limit));
            double last=0;
            for(int i=1;i<=1000;i++)
            {
                double current=Chance(i/1000d);
                Expect(current>last&&current<=limit&&current<=i/1000d+1e-12,"Çalım tavanı ve tekdüzelik");
                last=current;
            }
            Check("dribble-ceiling",last,limit,last<=limit);
        }
    }

    // Isolate the new close-control response. The original composite carrying
    // rating and body geometry stay fixed while changing only the match copies.
    public void MatchupDuels(TextWriter output)
    {
        output.WriteLine("side,order,skill,attempts,defenderWins,misses,fouls,meanRecovery");
        for(int side=0;side<2;side++)
        foreach(int order in new[]{0,1})
        {
            int reference=-1,referenceCount=0;
            foreach(int skill in new[]{6,18})
            {
                int attempts=0,won=0,fouls=0,recoveries=0;
                double delay=0;
                for(int i=0;i<count;i++)
                {
                    var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
                    (side==0?b:a).Tactic.Set(Instruction.Tackling,order);
                    var sim=new MatchSim(world);
                    sim.Begin(a,b,131501);
                    Set(sim,"_tm",20d);Set(sim,"_turnoverAt",0d);
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    Set(sim,"_rng",new Random(unchecked(i*47417+13901)));
                    double X(double x)=>side==0?x:105-x;
                    double Y(double y)=>side==0?y:68-y;
                    int sign=side==0?1:-1;
                    var all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    foreach(var q in all){Set(q,"X",X(15));Set(q,"Y",Y(4));}
                    var h=all.Single(q=>(int)Read(q,"Team")==side&&(string)Read(q,"Slot")=="WL");
                    var d=all.Single(q=>(int)Read(q,"Team")!=side&&(string)Read(q,"Slot")=="DR");
                    Set(h,"X",X(65));Set(h,"Y",Y(16));Set(h,"VX",sign*4d);Set(h,"VY",0d);
                    Set(h,"FaceX",sign*1d);Set(h,"FaceY",0d);Set(h,"Carrying",true);Set(h,"TapAt",20d);
                    Set(h,"ReceivedAt",17d);Set(h,"LastChallenge",-100d);
                    Set(d,"X",X(66.4));Set(d,"Y",Y(17));Set(d,"VX",sign*(-6d));Set(d,"VY",0d);
                    Set(d,"BeatenUntil",-100d);Set(d,"TackleCd",-100d);
                    var attributes=((Attributes)Read(h,"A")).Clone();
                    foreach(var attr in new[]{Attr.Agility,Attr.Dribbling,Attr.Technique})attributes[attr]=5*skill;
                    Set(h,"A",attributes);
                    var ball=Read(sim,"_b");
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h);Set(ball,"LastTeam",side);Set(ball,"X",X(65.8));Set(ball,"Y",Y(15.5));
                    typeof(MatchSim).GetMethod("Tackles",StateFields)!.Invoke(sim,null);
                    var st=sim.Report.Stats[1-side];attempts+=st.Tackles;won+=st.TacklesWon;fouls+=st.Fouls;
                    double lost=(double)Read(d,"BeatenUntil")-20;
                    if(lost>0){delay+=lost;recoveries++;}
                }
                if(skill==6){reference=won;referenceCount=attempts;}
                else
                {
                    Expect(attempts==referenceCount&&attempts>0,"Müdahale sayısı değişti");
                    if(order==0)Expect(won==reference,"Normal müdahalede ek denge farkı");
                    if(order==1 && count>=512)Expect(won<reference,"Agresif müdahaleye tepki");
                }
                output.WriteLine(FormattableString.Invariant($"{side},{order},{skill},{attempts},{won},{attempts-won},{fouls},{delay/Math.Max(1,recoveries):F5}"));
            }
        }
    }
}
