using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Same XI, seed and opponent in each pair. Only edit the copies used for this game.
    public void Trade61(TextWriter output) => StyleSix(output,false,true);

    public void StyleSix(TextWriter output, bool transitions = false, bool trade = false)
    {
        var jobs=(from n in Enumerable.Range(0,count)
                  from plan in (trade ? new[]{"Gegen","Control","Wing","Counter","Bus"}
                       : new[]{"Control","Build6","Build18","Wing","WeakAir","StrongAir","Counter","Hold","Bus","BusHigh"})
                  where !transitions || plan=="Counter"
                  select (n,plan)).ToArray();
        var games=jobs.Select(job=>{
            var (home,away)=fixtures[job.n%fixtures.Length];
            var team=Team(home); var opp=Team(away);
            team.Tactic.Style=job.plan switch {
                "Wing" or "WeakAir" or "StrongAir"=>TacticStyle.WingPlay,
                "Counter" or "Hold"=>TacticStyle.CounterAttack,
                "Bus" or "BusHigh"=>TacticStyle.ParkTheBus,
                "Gegen"=>TacticStyle.Gegenpress,
                _=>TacticStyle.ControlPossession };
            opp.Tactic.Style=TacticStyle.Gegenpress;
            if(job.plan=="BusHigh") team.Tactic.Set(Instruction.DefensiveLine,2);
            if(job.plan=="Hold") team.Tactic.Set(Instruction.CounterAttack,-1);
            if(job.plan is "Build6" or "Build18")
                foreach(var p in team.Players)
                    foreach(var attr in new[]{Attr.FirstTouch,Attr.Passing,Attr.Composure,Attr.Technique})
                        p.Attributes[attr]=job.plan=="Build6"?30:90;
            if(job.plan is "WeakAir" or "StrongAir")
                foreach(var p in opp.Players.Where(x=>x.Id==opp.Lineup.PlayerAt("DCL")||x.Id==opp.Lineup.PlayerAt("DCR")))
                    foreach(var attr in new[]{Attr.JumpingReach,Attr.Heading,Attr.Strength})
                        p.Attributes[attr]=job.plan=="WeakAir"?30:90;
            return (team,opp);
        }).ToArray();
        var result=new string[jobs.Length];
        Parallel.For(0,jobs.Length,Workers,i=>{
            var (n,plan)=jobs[i];var (team,opp)=games[i];
            int side=n/2%2,seed=186001+n;
            var sim=new MatchSim(world){KeepFrames=true};
            int shortCount=0;
            if(trade)sim.OnPassAttempt=(t,k,_,distance,_)=>{if(t==side && k=="pass" && distance<15)shortCount++;};
            var r=sim.Play(side==0?team:opp,side==0?opp:team,seed);
            CheckStats(r,seed);
            var ids=sim.FrameIds.Select((id,j)=>(id,j)).ToDictionary(x=>x.id,x=>x.j);
            int At(string slot)=>ids[team.Lineup.PlayerAt(slot)!.Value];
            int l=At("DCL"),right=At("DCR"),st=At("STC"),dl=At("DL"),dr=At("DR");
            var xi=r.Players.Where(q=>q.Team==side && q.Started && q.Slot!="GK").Select(q=>ids[q.PlayerId]).ToArray();
            var rivals=r.Players.Where(q=>q.Team!=side && q.Started && q.Slot!="GK").Select(q=>ids[q.PlayerId]).ToArray();
            double X(double x)=>side==0?x:105-x;
            int build=0,triangle=0,diamond=0,loss=0,low=0,cross=0,wide=0,paired=0,looseSide=0;
            int regains=0,quick=0,attacks=0,guard=0,deep=0,isolated=0,second=0,loose=0;
            int prior=-1;double regain=-100,lastHeld=-1,line=0,gap=0;
            int lostHigh=0,regainedHigh=0,broken=0,inAttack=0,inside=0,duelsWide=0;
            double lostAt=-100,lostX=0;
            int early=0;
            double firstX=0,firstT=-100;
            var frames=sim.Frames;
            for(int k=1;k<frames.Count;k++)
            {
                var a=frames[k-1];var f=frames[k];
                if(!Continuous(a,f,r)){prior=-1;lostAt=regain=firstT=-100;continue;}
                if(f.IsCross && !a.IsCross && ids.TryGetValue(a.Holder,out int c) && r.Players[c].Team==side)
                { cross++; if(!f.Lofted)low++; }
                if(a.BallState==2 && X(a.BallX)<36 && ids.TryGetValue(f.Holder,out int pickup))
                {loose++; if(r.Players[pickup].Team==side)second++;}
                if(!ids.TryGetValue(f.Holder,out int h))continue;
                bool us=r.Players[h].Team==side;
                double x=X(f.X[h]),y=f.Y[h];
                double D(int j,int q)=>Math.Sqrt(Math.Pow(f.X[j]-f.X[q],2)+Math.Pow(f.Y[j]-f.Y[q],2));
                if(trade)
                {
                    if(!us && prior==1 && x>=52.5){lostAt=f.T;lostX=x;lostHigh++;}
                    if(f.T-lostAt<=5)
                    {
                        if(us){if(x>=52.5)regainedHigh++;lostAt=-100;}
                        else if(x<=lostX-12){broken++;lostAt=-100;}
                    }
                    if(us && x>55)
                    {
                        inAttack++;
                        foreach(var j in xi)if(Present(f,j) && Math.Abs(f.Y[j]-34)<12)inside++;
                        if(Math.Abs(y-34)>16 && rivals.Count(j=>Present(f,j) && D(h,j)<4)==1)duelsWide++;
                    }
                }
                if(!us && prior==1 && lastHeld<35 && x<40)loss++;
                if(us && prior==0 && x<53 && r.Players[h].Slot!="GK"){regains++;regain=firstT=f.T;firstX=x;}
                if(us && f.T-firstT<=4 && x>=firstX+12){early++;firstT=-100;}
                if(us && f.T-regain<=10 && x>70){quick++;regain=-100;}
                if(!us) regain=firstT=-100;
                prior=us?1:0;lastHeld=x;
                if(us && x<35)
                {
                    build++;
                    int left=0,other=0,forward=0;
                    foreach(int j in xi)
                    {
                        if(j==h || !Present(f,j) || D(h,j) is <5 or >22 || rivals.Any(q=>Present(f,q)&&D(j,q)<2.5))continue;
                        double dx=f.X[j]-f.X[h],dy=f.Y[j]-y;
                        if(rivals.Any(q=>{
                            if(!Present(f,q))return false;
                            double t=((f.X[q]-f.X[h])*dx+(f.Y[q]-y)*dy)/(dx*dx+dy*dy);
                            return t>0.08 && t<0.94 && Math.Abs((f.Y[q]-y)*dx-(f.X[q]-f.X[h])*dy)<1.5*D(j,h);
                        }))continue;
                        if(dy < -4)left++;else if(dy>4)other++;else if(X(f.X[j])>x+5)forward++;
                    }
                    if(left*other>0){triangle++;if(forward>0)diamond++;}
                }
                if(us && x>55 && Math.Abs(y-34)>16 && r.Players[h].Slot!="GK")
                {
                    int near=(y<34)==(side==0)?dl:dr,far=near==dl?dr:dl;
                    if(!Present(f,near)||!Present(f,far))continue;
                    wide++;
                    if(h!=near && D(h,near)<18 && Math.Abs(y-f.Y[near])>4)paired++;
                    if(X(f.X[far])>x-8 || Math.Abs(f.Y[far]-34)>22)looseSide++;
                }
                if(!us && x is >=22 and <=49 && Present(f,l)&&Present(f,right))
                {
                    attacks++;line+=(X(f.X[l])+X(f.X[right]))/2;
                    int centre=0; double nearest=105;
                    foreach(int j in xi)if(Present(f,j)){
                        if(X(f.X[j])<x && Math.Abs(f.Y[j]-34)<12)centre++;
                        if(j!=st)nearest=Math.Min(nearest,D(j,st));
                    }
                    if(centre>=4)guard++;
                    if(Present(f,st)){deep++;gap+=nearest;if(nearest>=15)isolated++;}
                }
            }
            var s=r.Stats[side]; var o=r.Stats[1-side];
            Expect(build>=diamond && triangle>=diamond && cross>=low && regains>=quick && guard<=attacks,"style sample");
            result[i]=FormattableString.Invariant($"{plan},{seed},{side},{build},{triangle},{diamond},{loss},{s.Passes},{s.PassesOk},{s.LongBalls},{cross},{low},{wide},{paired},{looseSide},{regains},{quick},{s.Counters},{attacks},{line:F2},{guard},{deep},{gap:F2},{isolated},{second},{loose},{s.Shots},{o.Shots},{s.Xg:F3},{o.Xg:F3},{s.Goals},{o.Goals},{xi.Average(j=>r.Players[j].EnergyEnd):F2}")+(transitions?$",{early}":"")
                +(trade?$",{lostHigh},{regainedHigh},{broken},{shortCount},{inAttack},{inside},{duelsWide},{early}":"");
        });
        output.WriteLine("plan,seed,side,build,bothSides,diamond,deepLoss,passes,complete,long,cross,low,wide,pair,exposed,regains,quick,counters,attacks,lineSum,guard,deep,gapSum,isolated,pickup,loose,shots,against,xg,xga,gf,ga,energy"+(transitions?",advance12in4":"")
            +(trade?",lostHigh,regainedHigh,broken,shortPass,attackFrames,centralPlayers,wideDuelFrames,early":""));
        foreach(var line in result)output.WriteLine(line);
    }
    public void StyleCases(TextWriter output)
    {
        output.WriteLine("side,case,value,reference");
        for(int side=0;side<2;side++)
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            var sim=new MatchSim(world);
            object own=null!,opp=null!,ball=null!;
            object[] all=Array.Empty<object>();
            object At(string slot,bool rival=false)=>all.Single(p=>(int)Read(p,"Team")==(rival?1-side:side) && (string)Read(p,"Slot")==slot);
            object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Check(string name,double v,double other,bool good)
            {
                output.WriteLine(FormattableString.Invariant($"{side},{name},{v:F5},{other:F5}"));
                Expect(good,$"{name} {side} {v} / {other}");
            }
            void Place(object q,double x,double y)
            {
                Set(q,"X",X(x));Set(q,"Y",Y(y));Set(q,"TX",X(x));Set(q,"TY",Y(y));
                Set(q,"VX",0d);Set(q,"VY",0d);Set(q,"SVX",0d);Set(q,"SVY",0d);
                Set(q,"Energy",95d);Set(q,"BeatenUntil",-100d);Set(q,"ReceivedAt",18d);
                Set(q,"ReqCd",-100d); Set(q,"NextDecision",20.5d);
            }
            object Setup(TacticStyle style,string slot,double x,double y,bool rival=false,Action<Tactic>? configure=null)
            {
                var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);var t=(side==0?a:b).Tactic;
                t.Style=style;configure?.Invoke(t);
                sim=new MatchSim(world);sim.Begin(a,b,186001);
                Set(sim,"_tm",20d);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var teams=(object[])Read(sim,"_t");own=teams[side];opp=teams[1-side];
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in all)Place(q,(int)Read(q,"Team")==side?6:98,4);
                var h=At(slot,rival); Place(h,x,y);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",rival?1-side:side);Set(ball,"X",X(x));Set(ball,"Y",Y(y));
                return h;
            }
            var keeper=Setup(TacticStyle.ControlPossession,"GK",8,34);
            Place(At("DCL"),17,23);Place(At("DCR"),17,45);Place(At("DMC"),26,34);
            var roles=(IDictionary)Call("SupportRoles",own,keeper,own.GetType().GetProperty("Pitch",StateFields)!.GetValue(own)!);
            var taken=new List<(double x,double y)>();
            foreach(string slot in new[]{"DCL","DCR","DMC"})
            {
                var q=At(slot); int role=(int)roles[q]!;
                var point=((double x,double y))Call("SupportPoint",q,keeper,own,opp,slot=="DMC"?26d:17d,slot=="DCL"?23d:slot=="DCR"?45d:34d,role,taken,70d);
                Check(slot,point.x,point.y,point.x>10 && (slot=="DMC"?Math.Abs(point.y-34)<6:slot=="DCL"?point.y<30:point.y>38));
                taken.Add(point);
            }
            var h=Setup(TacticStyle.ControlPossession,"MCL",50,11);var target=At("WR");Place(target,54,54);
            Set(own,"LastSwitchAt",19d);
            double Switch()=>(double)Call("SwitchValue",h,target,opp,2.2);
            double empty=Switch();
            foreach(string slot in new[]{"DL","DCL","MCL","MCR","WL"})Place(At(slot,true),60,15);
            double shifted=Switch();Place(At("DR",true),54,55);
            double marked=Switch();
            Check("switch",shifted,empty,shifted>empty && shifted>marked);
            h=Setup(TacticStyle.WingPlay,"WL",89,7);
            var striker=At("STC");var blocker=At("DCL",true);
            Place(striker,92,34);Place(blocker,93.4,34);
            double Low(int power, int height)
            {
                var a=((Attributes)Read(blocker,"A")).Clone();
                a[Attr.JumpingReach]=a[Attr.Strength]=5*power;Set(blocker,"A",a);
                ((Player)Read(striker,"P")).HeightCm=height;
                return (double)Call("LowCrossChance",h);
            }
            double weak=Low(5,178), strong=Low(18,178), tall=Low(18,195);
            Check("aerial",strong,weak,strong>weak && strong>tall);
            var widePlayer=At("WR");
            Place(widePlayer,82,54);
            double distant=Low(18,178), distantWeak=Low(5,178);
            Check("wideDecoy",distant,distantWeak,distant>distantWeak && Math.Abs(distant-strong)<0.00001);
            Place(widePlayer,6,4);
            Place(At("DCR",true),90.5,20.5);
            double closed=Low(18,178);
            Check("closedCutback",closed,strong,closed<strong);
            var near=At("DL"); var far=At("DR");
            double Cover(bool up)
            {
                Place(near,up?75:42,6);
                object[] args={far,78d,8d,42d,61d,60d};
                Call("BalanceFlank",args);
                return (double)args[4];
            }
            double up=Cover(true), back=Cover(false);
            Check("flankCover",up,back,up<back);
            h=Setup(TacticStyle.CounterAttack,"MCL",34,28);
            Set(sim,"_turnoverAt",17d);
            Set(h,"FaceX",side==0?1d:-1d);Set(h,"FaceY",0d);
            var receiver=At("STC");Place(receiver,46,35);
            bool relay=(bool)Call("CanRelay",h,0.90,0.35);
            Place(At("DCL",true),40,31.5);
            bool blocked=(bool)Call("CanRelay",h,0.90,0.35);
            Check("relay",relay?1:0,blocked?1:0,relay&&!blocked);
            Set(h,"CarryM",5d);
            double drawn=(double)Call("ReleaseValue",h,receiver,0.9,0.9,true);
            double free=(double)Call("ReleaseValue",h,receiver,0.9,0.9,false);
            Check("draw",drawn,free,drawn>free);
            var mate=At("WR");Set(mate,"Row",0);Place(mate,43,35);
            double s1=(double)Call("SplitChannel",mate,receiver),s2=(double)Call("SplitChannel",receiver,mate);
            Check("channels",s1,s2,s1*s2<0&&Math.Abs(s1-s2)>=7);
            Call("StartChain",side);Set(sim,"_turnoverAt",17d);
            bool active=(bool)Call("CounterActive",side);
            int count=0;
            foreach(var q in all.Where(q=>(int)Read(q,"Team")!=side&&(string)Read(q,"Slot")!="GK"))Place(q,40+count%3*3,13+count++*4);
            Call("ReassessBreak",h);
            bool restored=(bool)Call("CounterActive",side);
            Check("reset",active?1:0,restored?1:0,active&&!restored);
            Setup(TacticStyle.CounterAttack,"MCL",34,28,false,t=>t.Set(Instruction.CounterAttack,-1));
            Set(sim,"_turnoverAt",19d);
            Check("hold",0,0,!(bool)Call("CounterPlan",side)&&!(bool)Call("CounterActive",side));
            h=Setup(TacticStyle.ParkTheBus,"MCL",34,24,true);
            var cb=At("DCL");
            double line=(double)Read(Read(own,"D"),"Line");
            object[] zone={cb,34d,24d,17d,20d,14d};
            Call("NarrowBlock",zone);
            Check("narrow",(double)zone[5],14,(double)zone[5]>14 && (double)zone[4]<20);
            double inner=(double)Call("PressSide",cb,h,34d,24d,4d);
            double mirror=(double)Call("PressSide",cb,h,34d,44d,4d);
            Check("funnel",inner,mirror,inner>0 && mirror<0);
            var first=At("MCL");var cover=At("DMC");
            Place(first,24,24);Place(cover,19,27);
            Check("secondBall",1,0,ReferenceEquals(cover,Call("SecondCover",own,first,19d,28d)));
            Setup(TacticStyle.ParkTheBus,"DCL",14,30,false,t=>t.Set(Instruction.DefensiveLine,2));
            var highLine=(double)Read(Read(own,"D"),"Line");
            Setup(TacticStyle.ParkTheBus,"DCL",14,30,false,t=>t.Set(Instruction.DefensiveLine,-2));
            var lowLine=(double)Read(Read(own,"D"),"Line");
            Check("lineOrder",line,highLine,lowLine<line && line<0.5 && highLine>0.5);
            h=Setup(TacticStyle.ParkTheBus,"DCL",14,30);
            double safe=(double)Call("ClearanceRisk",h,14d,0.15);
            Place(At("STC",true),15,30);
            double danger=(double)Call("ClearanceRisk",h,14d,0.15);
            double outlet=(double)Call("ClearanceRisk",h,14d,0.88);
            Check("clear",danger,outlet,danger>0 && outlet==0 && safe==0);
            Place(h,17,31);Call("StartChain",1-side);
            Set(h,"LastTouch",20d);
            double fresh=(double)Call("FocusTarget",h,0);
            Set(sim,"_tm",73d);
            double tired=(double)Call("FocusTarget",h,0);
            Check("sustained",tired,fresh,tired>fresh);
        }
    }
}
