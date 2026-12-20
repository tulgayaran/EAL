using System.Collections;
using System.Runtime.CompilerServices;
using System.Reflection;
using SuperLig.Core.Sim;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{

    public void Patterns(TextWriter output)
    {
        world.MatchSalt=world.Settings.Seed;
        var scenarios=Scenarios().Where(x=>x.Group is "style" or "mentality" or "instruction").ToArray();
        var lines=new string[count*scenarios.Length];
        output.WriteLine("group,name,level,seed,side,seconds,shots,xg,goals,oppShots,oppXg,energy,passes,complete,longBalls,crosses,clearances,losses,deepLosses,pressedDeepLosses,regains,fastRegains,attFrames,width,ahead,safety,thin,overlap,exposedBreaks,breaks,isolated,breakSpace,oppFrames,boxProtection,maxPressure,line,marked,pressClose,fouls,offsides,behindPasses,channels,controls,controlAhead,neutralFrames,neutralAhead,neutralBehind,locations,lowAngle,mediumAngle,wideAngle,angle,pressure,keeperGap,blockers,shotSupport,shotOutlets,shotGuards,assisted,goalsAgainst,shotsFromBreak,passLength,sampledPasses,shotDistance,boxFrames,thinLosses");
        Parallel.For(0,lines.Length,Workers,i=>
        {
            var spec=scenarios[i%scenarios.Length];
            int rep=i/scenarios.Length,side=rep%2,seed=151100+rep;
            var (club,other)=fixtures[rep%fixtures.Length];
            var a=Prepare(club,other,spec,true);var b=Prepare(other,club,spec,false);
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Begin(side==0?a:b,side==0?b:a,seed);
            var ids=sim.FrameIds.ToList();
            var all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            int[] Xi(MatchTeamInput input)=>input.Lineup.Slots.Where(v=>Lineup.IsPitchCode(v.Value)&&v.Value!="GK").Select(x=>ids.IndexOf(x.Key)).ToArray();
            int At(string slot)=>ids.IndexOf(a.Lineup.PlayerAt(slot)!.Value);
            var xi=Xi(a);var rivals=Xi(b);
            int dl=At("DL"),dr=At("DR"),st=At("STC"),cl=At("DCL"),cr=At("DCR");
            int keeper=ids.IndexOf(b.Lineup.PlayerAt("GK")!.Value);
            double X(double raw)=>side==0?raw:105-raw;
            double Y(double raw)=>side==0?raw:68-raw;
            double Dist(double dx,double dy)=>Math.Sqrt(dx*dx+dy*dy);
            double regainAt=-1000;
            int n=0,low=0,mid=0,wide=0,press=0,blockers=0,support=0,outlets=0,guards=0,prepared=0,fastShots=0;
            double angle=0,keeperGap=0,distance=0,passLength=0;
            int passN=0;
            double lastKick=-100;
            var recs=all.Select(q=>(PlayerMatch)Read(q,"Rec")).ToArray();
            var seen=new int[all.Length];
            sim.OnPassAttempt=(team,kind,_,length,_)=>{
                if(team==side)lastKick=sim.Time;
                if(team==side&&kind is "pass" or "through"){passN++;passLength+=length;}
            };
            sim.OnShotEstimate=(team,_,_,_,_,_)=>{
                if(team!=side)return;
                int shooter=-1;
                for(int j=0;j<recs.Length;j++)if(recs[j].Shots>seen[j]&&(int)Read(all[j],"Team")==side){shooter=j;break;}
                Expect(shooter>=0,"shot trace");
                seen[shooter]++;
                double Px(int j)=>X((double)Read(all[j],"X"));
                double Py(int j)=>Y((double)Read(all[j],"Y"));
                double x=Px(shooter),y=Py(shooter),dx=105-x,dy=34-y;
                double d=Math.Max(0.01,Dist(dx,dy));
                double deg=(Math.Atan2(37.66-y,dx)-Math.Atan2(30.34-y,dx))*180/Math.PI;
                n++;angle+=deg;distance+=d;
                if(deg<15)low++;else if(deg<30)mid++;else wide++;
                if(sim.Time-regainAt<10)fastShots++;
                if(sim.Time-(double)Read(all[shooter],"ReceivedAt")<3 && (int)Read(all[shooter],"ReceivedFrom")>=0)prepared++;
                keeperGap+=Dist(Px(keeper)-x,Py(keeper)-y);
                bool tight=false;
                foreach(int j in rivals)
                {
                    double rx=Px(j)-x,ry=Py(j)-y;
                    if(Dist(rx,ry)<2.5)tight=true;
                    if(Px(j)>=88.5&&Math.Abs(Py(j)-34)<20.16)guards++;
                    double forward=(rx*dx+ry*dy)/d;
                    if(forward>0.5&&forward<d-1&&Math.Abs(rx*dy-ry*dx)/d<1.2+3*forward/d)blockers++;
                }
                if(tight)press++;
                foreach(int j in xi)
                {
                    if(j==shooter)continue;
                    double ax=Px(j)-x,ay=Py(j)-y,len=ax*ax+ay*ay;
                    if(Px(j)>=84&&Math.Abs(Py(j)-34)<20.16)support++;
                    if(len<16||len>484)continue;
                    bool free=true;
                    foreach(int k in rivals)
                    {
                        double u=Px(k)-x,v=Py(k)-y,r=Math.Clamp((u*ax+v*ay)/len,0,1);
                        if(Dist(u-r*ax,v-r*ay)<1.5){free=false;break;}
                    }
                    if(free)outlets++;
                }
            };
            int losses=0,deep=0,under=0,regains=0,fast=0,held=0,ahead=0,safety=0,thin=0,overlap=0,exposed=0;
            int counter=0,alone=0,space=0,defending=0,box=0,marked=0,close=0,neutral=0,na=0,nb=0,backPass=0,channels=0;
            int controls=0,clear=0,boxFrames=0;
            double push=0,width=0,line=0,maxPressure=0,pressureStart=-1,lastLoss=-1000,lastX=0;
            int previous=-1;
            int thinLosses=0;bool scarce=false;
            bool wasPress=false,highBack=false;
            var ball=Read(sim,"_b");
            while(sim.Time<3600 && sim.Step())
            {
                if(sim.Frames.Count==0)continue;
                var f=sim.Frames.Last();sim.Frames.Clear();
                double P(int j)=>X(f.X[j]);
                double W(int j)=>Y(f.Y[j]);
                if(xi.Any(j=>f.X[j]<0)||rivals.Any(j=>f.X[j]<0))break;
                double bx=X(f.BallX),by=Y(f.BallY);
                if(f.Dead){previous=-1;lastLoss=regainAt=-1000;pressureStart=-1;continue;}
                if(f.Kick&&!f.IsShot&&!f.IsCross&&f.Kicker>=0)
                {
                    int j=ids.IndexOf(f.Receiver);
                    if(a.Lineup.Slots.ContainsKey(f.Kicker))
                    {
                        if(f.Lofted&&f.Receiver<0&&bx<35&&Math.Abs(f.T-lastKick)>0.25)clear++;
                        if(j>=0)
                        {
                            double tx=X((double)Read(ball,"FX1"));
                            controls++;push+=tx-P(j);
                        }
                    }
                    else if(j>=0&&bx>Math.Min(P(cl),P(cr))&&X((double)Read(ball,"FX1"))<Math.Min(P(cl),P(cr)))backPass++;
                }
                if(f.Holder<0)continue;
                int current=a.Lineup.Slots.ContainsKey(f.Holder)?1:0;
                if(current==1&&previous==0)
                {
                    regains++;regainAt=f.T;
                    if(f.T-lastLoss<=5)fast++;
                    if(bx<65)
                    {
                        counter++;
                        if(!xi.Any(j=>j!=st&&Dist(P(j)-P(st),W(j)-W(st))<15))alone++;
                        if(!rivals.Any(j=>P(j)>P(st)&&P(j)<P(st)+12&&Math.Abs(W(j)-W(st))<6))space++;
                    }
                }
                if(current==0&&previous==1)
                {
                    losses++;lastLoss=f.T;
                    if(lastX<35){deep++;if(wasPress)under++;}
                    if(highBack)exposed++;
                    if(scarce)thinLosses++;
                }
                if(current==1)
                {
                    pressureStart=-1;
                    wasPress=rivals.Any(j=>Dist(P(j)-bx,W(j)-by)<3);
                    highBack=(P(dl)>60&&P(dl)>bx-5&&rivals.Any(j=>P(j)<P(dl)&&W(j)<20))||
                        (P(dr)>60&&P(dr)>bx-5&&rivals.Any(j=>P(j)<P(dr)&&W(j)>48));
                    int front=xi.Count(j=>P(j)>bx+1);
                    int rest=xi.Count(j=>P(j)<bx-4&&Math.Abs(W(j)-34)<22);
                    scarce=bx>55&&rest<3;
                    if(bx>=50&&bx<=80&&f.T<=900&&sim.Report.HomeGoals+sim.Report.AwayGoals==0)
                    {neutral++;na+=front;nb+=rest;}
                    if(bx>55)
                    {
                        held++;width+=xi.Max(W)-xi.Min(W);ahead+=front;safety+=rest;
                        if(rest<3)thin++;
                        if(P(dl)>bx+1||P(dr)>bx+1)overlap++;
                    }
                }
                else
                {
                    defending++;line+=(P(cl)+P(cr))/2;
                    if(bx<35)
                    {
                        if(pressureStart<0)pressureStart=f.T;
                        maxPressure=Math.Max(maxPressure,f.T-pressureStart);
                        boxFrames++;box+=xi.Count(j=>P(j)<16.5&&Math.Abs(W(j)-34)<20.16);
                    }
                    else pressureStart=-1;
                    if(xi.Any(j=>Dist(P(j)-bx,W(j)-by)<3))close++;
                    marked+=xi.Count(j=>f.Role[j]==4);
                    if(rivals.Any(j=>P(j)+2<Math.Min(P(cl),P(cr))&&P(j)<bx&&Math.Abs(W(j)-by)<12))channels++;
                }
                previous=current;lastX=bx;
            }
            var stats=sim.Report.Stats[side];var opp=sim.Report.Stats[1-side];
            double energy=sim.Live(side).Where(x=>x.OnPitch&&!x.Gk).Average(x=>x.Energy);
            Expect(stats.Shots==n&&n==low+mid+wide,"shot reconciliation");
            lines[i]=FormattableString.Invariant($"{spec.Group},{spec.Label},{spec.Level},{seed},{side},{sim.Time},{stats.Shots},{stats.Xg:F6},{stats.Goals},{opp.Shots},{opp.Xg:F6},{energy:F4},{sim.PassStats(side).passes},{sim.PassStats(side).ok},{stats.LongBalls},{sim.PlayStats(side).crosses},{clear},{losses},{deep},{under},{regains},{fast},{held},{width:F3},{ahead},{safety},{thin},{overlap},{exposed},{counter},{alone},{space},{defending},{box},{maxPressure:F1},{line:F3},{marked},{close},{stats.Fouls},{opp.Offsides},{backPass},{channels},{controls},{push:F4},{neutral},{na},{nb},{n},{low},{mid},{wide},{angle:F5},{press},{keeperGap:F4},{blockers},{support},{outlets},{guards},{prepared},{opp.Goals},{fastShots},{passLength:F4},{passN},{distance:F4},{boxFrames},{thinLosses}");
        });
        foreach(var row in lines)output.WriteLine(row);
    }

    public void FinishChecks(TextWriter output)
    {
        output.WriteLine("test,side,kind,seed,variant,geometry,xg,chance,shotValue,shot,passValue");
        world.MatchSalt=world.Settings.Seed;
        var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
        var shoot=typeof(MatchSim).GetMethod("Shoot",StateFields)!;
        var decide=typeof(MatchSim).GetMethod("Decide",StateFields)!;
        for(int side=0;side<2;side++)
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            object[] all=Array.Empty<object>();object own=null!,opp=null!,ball=null!,h=null!;
            MatchSim sim=new MatchSim(world);
            object At(string slot,bool rival=false)=>all.Single(p=>(int)Read(p,"Team")== (rival?1-side:side)&&(string)Read(p,"Slot")==slot);
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x));Set(p,"Y",Y(y));Set(p,"VX",0.0);Set(p,"VY",0.0);
                Set(p,"FaceX",side==0?1.0:-1.0);Set(p,"FaceY",0.0);
            }
            void Start(int seed,double x,double y)
            {
                sim.Begin(side==0?a:b,side==0?b:a,61013);
                sim.KeepFrames=true;
                Set(sim,"_rng",new Random(seed));Set(sim,"_tm",1200.0);
                Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var teams=(object[])Read(sim,"_t");own=teams[side];opp=teams[1-side];
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var p in all)Place(p,20,6);
                h=At("MCL"); Place(h,x,y); Place(At("GK",true),103,34);
                Place(At("DCL",true),97,38);Place(At("DCR",true),96,29);
                Set(h,"NextDecision",1200.0);Set(h,"ReceivedAt",1197.0);Set(h,"RoundCd",1201.0);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"X",X(x));Set(ball,"Y",Y(y));Set(ball,"LastTeam",side);
            }
            void Tactics(object t,TacticStyle style,Mentality mentality,Instruction inst=Instruction.Width,int level=0)
            {
                var tac=((MatchTeamInput)Read(t,"In")).Tactic;
                tac.Style=style;tac.Mentality=mentality;Array.Clear(tac.Instr);tac.Set(inst,level);
                Set(t,"D",MatchRatings.DialsOf(tac));
            }
            void Missing()
            {
                var man=At("STC",true);
                man.GetType().GetProperty("OnPitch",StateFields)!.SetValue(man,false);
                Set(opp,"Missing",1);
            }
            (double geo,double xg,double goal) Strike(ChanceType type,string label,int seed,string variant)
            {
                double geo=-1,xg=-1,goal=-1;
                sim.OnShotEstimate=(_,g,v,q,locked,_)=>{geo=g;xg=v;goal=q;Expect(!locked,"goal interval");};
                shoot.Invoke(sim,new object?[]{h,type,null}); ResolveTestShot(sim);
                Expect(geo>=0 && xg is >0 and <=1 && goal is >=0 and <=1,"shot result");
                output.WriteLine(FormattableString.Invariant($"{label},{side},{type},{seed},{variant},{geo:R},{xg:R},{goal:R},0,0,0"));
                return (geo,xg,goal);
            }
            foreach(var type in Enum.GetValues<ChanceType>())
            {
                double x=type switch {ChanceType.Penalty=>94,ChanceType.FreeKick=>81,ChanceType.LongShot=>78,_=>92};
                double y=type==ChanceType.Penalty?34:36;
                int seed=9012+(int)type;
                Start(seed,x,y);
                var reference=Strike(type,"fixed",seed,"neutral");
                foreach(bool rival in new[]{false,true})
                {
                    void Same(string key,TacticStyle style,Mentality mental,Instruction inst=Instruction.Width,int level=0)
                    {
                        Start(seed,x,y);
                        Tactics(rival?opp:own,style,mental,inst,level);
                        var result=Strike(type,"fixed",seed,(rival?"def-":"att-")+key);
                        Expect(result==reference,"tactic affected execution "+key);
                    }
                    foreach(var st in Enum.GetValues<TacticStyle>())Same(st.ToString(),st,Mentality.Balanced);
                    foreach(var mt in Enum.GetValues<Mentality>())Same(mt.ToString(),TacticStyle.ControlPossession,mt);
                    foreach(var instruction in Tactic.Instructions)
                        for(int v=-Tactic.Range(instruction);v<=Tactic.Range(instruction);v++)
                            Same(instruction+"-"+v,TacticStyle.ControlPossession,Mentality.Balanced,instruction,v);
                }
                Start(seed,x,y);Missing();
                var fewer=Strike(type,"manpower",seed,"ten");
                Expect(fewer==reference,"remote missing defender "+type);
                Start(seed,x,y);
                var teammate=At("DMC");
                teammate.GetType().GetProperty("OnPitch",StateFields)!.SetValue(teammate,false);
                Set(own,"Missing",1);
                Expect(Strike(type,"manpower",seed,"ownTen")==reference,"remote missing teammate "+type);
                Start(seed,x,y);Place(At("DCL",true),x+1.1,y-0.5);
                var closed=Strike(type,"pressure",seed,"near");
                if(type==ChanceType.BoxShot)Expect(closed.goal<reference.goal,"nearby defender matters");
            }
            double Decide(string label,string scene,int seed,string variant)
            {
                decide.Invoke(sim,null);
                var options=((IEnumerable)Read(sim,"_opts")).Cast<ITuple>().ToList();
                double Value(int kind)=>options.Where(q=>(int)q[0]! ==kind).Select(q=>(double)q[3]!).DefaultIfEmpty(0).Max();
                double u=Value(2),pass=Value(0);
                Expect(double.IsFinite(u)&&double.IsFinite(pass),"choice");
                int picked=sim.Decisions.Any(d=>d.Kind==2)?1:0;
                output.WriteLine(FormattableString.Invariant($"{label},{side},{scene},{seed},{variant},0,0,0,{u:R},{picked},{pass:R}"));
                return u;
            }
            for(int i=0;i<count;i++)
            {
                int seed=113550+i;
                double history=-1;
                foreach(int n in new[]{0,30})
                {
                    Start(seed,82,34);
                    int k=0;
                    foreach(string slot in new[]{"WR","WL","DR","DL","MCR","MCL","DMC"})
                        Place(At(slot,true),86+1.2*k, k++%2==0?16:51);
                    sim.Report.Stats[side].Shots=n;
                    double score=Decide("history","packed",seed,n.ToString());
                    if(n==0)history=score;
                    else Expect(score==history&&history>0,"packed defence shot history");
                }
                Start(seed,82,34);Place(At("DMC",true),89,34);Place(At("MCR",true),92,34);
                var denied=Decide("blocked","line",seed,"blocked");
                Expect(denied<history,"actual shot blockers");
                foreach(string scene in new[]{"long","angle","pressed","box","service","cut","free"})
                foreach(int level in new[]{-1,0,1})
                {
                    double x=scene is "box" or "service" or "cut"?92:82;
                    double y=scene=="angle"?47:scene=="cut"?41:34;
                    Start(seed,x,y);
                    if(scene=="pressed")Place(At("DMC",true),83,35);
                    if(scene=="service")
                    {
                        Place(At("STC"),98,31);
                        Place(At("DCL",true),100,46); Place(At("DCR",true),99,23);
                    }
                    if(scene=="cut"){Set(h,"WideAtt",true);Set(h,"CarryM",5.0);}
                    var ins=scene is "box" or "service" or "free"?Instruction.Patience:Instruction.LongShots;
                    Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,ins,level);
                    Decide(ins.ToString(),scene,seed,level.ToString());
                }
            }
            foreach(bool angle in new[]{false,true})
            foreach(bool marked in new[]{false,true})
            foreach(int skill in new[]{5,18})
            {
                var values=new List<double>();
                for(int v=-1;v<=1;v++)
                {
                    double y=angle?46:34;
                    Start(47731,84,y);
                    if(marked)Place(At("MCR",true),83.8,y+2);
                    var attr=((Attributes)Read(h,"A")).Clone();attr[Attr.LongShots]=skill*5;Set(h,"A",attr);
                    ((double[])Read(h,"Comp"))[(int)Comp.LongShot]=skill;
                    Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,Instruction.LongShots,v);
                    values.Add(Decide("distance",$"wide{angle}-pressure{marked}-skill{skill}",47731,v.ToString()));
                }
                Expect(values[0]<=values[1]&&values[1]<=values[2]&&values[2]<=1.56*values[1],"bounded shot instruction");
                if(!angle&&!marked)Expect(values[2]>values[0],"open long shot");
            }
            var close=new List<double>();
            foreach(int v in new[]{-1,0,1})
            {
                Start(59113,92,41);Set(h,"WideAtt",true);Set(h,"CarryM",5.0);
                Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,Instruction.LongShots,v);
                close.Add(Decide("near","cut-in",59113,v.ToString()));
            }
            Expect(close.Distinct().Count()==1&&close[0]>0,"cut-in close to goal");
            var single=new List<double>();
            var passScore=new List<double>();var crossScore=new List<double>();
            foreach(int v in new[]{-1,0,1})
            {
                Start(61341,92,34);Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,Instruction.Patience,v);
                single.Add(Decide("patience","alone",61341,v.ToString()));
                Start(61341,92,34);Place(At("STC"),98,31);
                Place(At("DCL",true),100,46);Place(At("DCR",true),99,23);
                Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,Instruction.Patience,v);
                Decide("patience","open",61341,v.ToString());
                double Utility(int kind)=>((IEnumerable)Read(sim,"_opts")).Cast<ITuple>().Where(o=>(int)o[0]! ==kind).Select(o=>(double)o[3]!).DefaultIfEmpty(0).Max();
                passScore.Add(Utility(0));
                Start(61341,74,56);Place(At("STC"),92,34);
                Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,Instruction.Patience,v);
                Decide("patience","wing",61341,v.ToString());
                crossScore.Add(Utility(4));
            }
            Expect(single[0]>0&&single.Distinct().Count()==1,"uncontested finish");
            Expect(passScore[2]>passScore[1]&&passScore[0]==passScore[1],"open inside pass "+string.Join(",",passScore));
            Expect(crossScore[0]>crossScore[1]&&crossScore[1]>crossScore[2],"early crossing "+string.Join(",",crossScore));

            var aim=typeof(MatchSim).GetMethod("ShortAim",StateFields)!;
            foreach(string slot in new[]{"DCL","DMC","MCR","WL","STC"})
            foreach(int speed in new[]{0,4})
            {
                var leads=new List<double>();
                foreach(int v in new[]{-1,0,1})
                {
                    Start(62155,50,34);
                    Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,Instruction.PassReception,v);
                    var r=At(slot);Place(r,65,34);Set(r,"VX",side==0?(double)speed:-speed);
                    var target=(ITuple)aim.Invoke(sim,new object[]{h,r,opp,15.0})!;
                    double advance=X((double)target[0]!)-65;
                    leads.Add(advance);
                    output.WriteLine(FormattableString.Invariant($"reception,{side},{slot},{speed},{v},0,0,0,0,0,{advance:R}"));
                }
                Expect(speed==0?leads.All(l=>l==0):leads[0]<leads[1]&&leads[1]<leads[2],"reception "+slot);
            }
            var focus=typeof(MatchSim).GetMethod("InFocus",BindingFlags.NonPublic|BindingFlags.Static)!;
            var normal=a;
            foreach(var formation in Scenarios().Where(x=>x.Group=="formation"))
            {
                a=Prepare(fixtures[0].A,fixtures[0].B,formation,true);
                Start(62233,52,34);
                foreach(int v in new[]{-2,-1,0,1,2})
                {
                    Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,Instruction.Focus,v);
                    foreach(string code in a.Lineup.OccupiedCodes)
                    {
                        var slot=Lineup.Slot(code);
                        bool actual=(bool)focus.Invoke(null,new[]{own,At(code)})!;
                        bool expected=v switch
                        {
                            -2=>slot.Col==0,-1=>slot.Col is 0 or 4,1=>slot.Row<=2&&slot.Col is 1 or 2 or 3,
                            2=>slot.Col==4,_=>false
                        };
                        output.WriteLine($"zone,{side},{formation.Label}/{code},62233,{v},0,0,0,0,{(expected?1:0)},{(actual?1:0)}");
                        Expect(actual==expected,"focus "+formation.Label+" "+code+" "+v);
                    }
                }
                foreach(int lane in new[]{-1,0,1})
                {
                    var scores=new List<double>();
                    foreach(int v in new[]{-2,-1,0,1,2})
                    {
                        Start(62233,52,34);
                        string slot=a.Lineup.OccupiedCodes.Where(s=>s!="GK"&&s!="MCL")
                            .OrderBy(s=>Math.Abs(Lineup.Slot(s).Col-(lane*2+2))).ThenBy(s=>Lineup.Slot(s).Row).First();
                        var receiver=At(slot);Place(receiver,66,34+lane*18);
                        Tactics(own,TacticStyle.ControlPossession,Mentality.Balanced,Instruction.Focus,v);
                        decide.Invoke(sim,null);
                        double value=((IEnumerable)Read(sim,"_opts")).Cast<ITuple>().Where(o=>(int)o[0]! ==0&&o[1]==receiver).Select(o=>(double)o[3]!).DefaultIfEmpty(0).Max();
                        scores.Add(value);
                        output.WriteLine(FormattableString.Invariant($"lane,{side},{formation.Label}/{lane},62233,{v},0,0,0,0,0,{value:R}"));
                    }
                    Expect(scores[2]>0&&(lane==0?scores[3]>scores[2]&&scores[2]>scores[1]:
                        scores[2+2*lane]>scores[2]&&scores[2]>scores[2-2*lane]&&scores[1]>scores[3]),
                        "actual lane "+formation.Label+" "+lane+" "+string.Join("/",scores));
                }
            }
            a=normal;
            // Aynı 0-0 anına dönüp yalnız mentaliteyi değiştir. Yeni hedefleri 4 saniye izle.
            for(int i=0;i<4*count;i++)
            {
                int seed=154700+i;
                double moment=-1;
                foreach(var mentality in Enum.GetValues<Mentality>())
                {
                    var home=Team(fixtures[i%fixtures.Length].A);var away=Team(fixtures[i%fixtures.Length].B);
                    sim.Begin(side==0?home:away,side==0?away:home,seed);
                    sim.KeepFrames=true;
                    var ids=sim.FrameIds.ToList();
                    var xi=home.Lineup.Slots.Where(q=>Lineup.IsPitchCode(q.Value)&&q.Value!="GK").Select(q=>ids.IndexOf(q.Key)).ToArray();
                    while(sim.Time<900 && sim.Step())
                    {
                        if(sim.Report.HomeGoals+sim.Report.AwayGoals>0)break;
                        if(sim.Frames.Count==0)continue;
                        var f=sim.Frames.Last();sim.Frames.Clear();
                        double bx=X(f.BallX);
                        if(f.Dead||sim.Time<30||!home.Lineup.Slots.ContainsKey(f.Holder)||bx<50||bx>75||xi.Any(j=>f.X[j]<0))continue;
                        if(moment<0)moment=sim.Time;
                        Expect(moment==sim.Time,"matched second");
                        var team=((object[])Read(sim,"_t"))[side];
                        Tactics(team,TacticStyle.ControlPossession,mentality);
                        Set(team,"BaseD",Read(team,"D"));
                        int forward=0,back=0,frames=0;
                        while(sim.Time<moment+4&&sim.Step())
                        {
                            if(sim.Frames.Count==0)continue;
                            var now=sim.Frames.Last();sim.Frames.Clear();
                            if(now.Dead||sim.Report.HomeGoals+sim.Report.AwayGoals>0||xi.Any(j=>now.X[j]<0))break;
                            if(now.Holder>=0&&!home.Lineup.Slots.ContainsKey(now.Holder))break;
                            frames++;forward+=xi.Count(j=>X(now.X[j])>bx+1);
                            back+=xi.Count(j=>X(now.X[j])<bx-4&&Math.Abs(Y(now.Y[j])-34)<22);
                        }
                        output.WriteLine(FormattableString.Invariant($"mental,{side},{mentality},{seed},{moment},{bx:R},{frames},0,{forward},0,{back}"));
                        break;
                    }
                }
            }
            var manage=typeof(MatchSim).GetMethod("AiManage",StateFields)!;
            foreach(bool human in new[]{true,false})
            foreach(int missing in new[]{1,2})
            foreach(var style in Enum.GetValues<TacticStyle>())
            {
                var home=Team(fixtures[0].A);var away=Team(fixtures[0].B);
                home.Human=away.Human=human;home.Tactic.Style=away.Tactic.Style=style;
                sim.Begin(home,away,62500+(int)style);
                var teams=(object[])Read(sim,"_t");
                Set(sim,"_tm",1200.0);
                string[] keys={"Press","Line","Width","Direct","Tempo","Risk"};
                double[] Dials(int j)=>keys.Select(key=>(double)Read(Read(teams[j],"D"),key)).ToArray();
                var prior=new[]{Dials(0),Dials(1)};
                sim.DebugSendOff(side,missing);
                for(int j=0;j<2;j++)
                {
                    var after=Dials(j);
                    int diff=after.Where((v,k)=>v!=prior[j][k]).Count();
                    output.WriteLine($"card,{side},{style}/{(human?"human":"ai")},{missing},{j},0,0,0,{diff},0,0");
                    Expect(diff==0,"automatic change after card");
                }
                var bstate=Read(sim,"_b");
                Set(bstate,"State",Enum.Parse(Read(bstate,"State").GetType(),"Dead"));
                manage.Invoke(sim,null);
                bool down=(bool)Read(teams[side],"AiDownStyleAsked");
                bool up=(bool)Read(teams[1-side],"AiManUpAsked");
                Expect(down==!human&&up==!human,"manager response");
                output.WriteLine($"manager,{side},{style}/{(human?"human":"ai")},{missing},both,0,0,0,0,{(down?1:0)},{(up?1:0)}");
            }
        }
    }
}
