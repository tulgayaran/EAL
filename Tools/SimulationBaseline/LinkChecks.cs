using System.Collections;
using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Net;
using SuperLig.Core.Save;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // The same XI plays both ways, with fixed seeds. Only sample open play, on a controlled ball.
    public void LinkChecks(TextWriter output)
    {
        world.MatchSalt=world.Settings.Seed;
        output.WriteLine("case,seed,side,samples,nearX,nearGap,detached,nearTarget,nearOpen,farX,centreX,pivotX,pivotGap,farWidth,farBox,rest,turns,nearBehind,farBehind,overlaps,links,losses,exposed,defenceSpread");
        var (home,away)=fixtures[0];
        int Index(string code)=>Array.FindIndex(Lineup.Pitch,s=>s.Code==code);
        void Give(MatchTeamInput input,string slot,PlayerRole role,RoleDuty duty=RoleDuty.Support) =>
            Expect(input.Tactic.Roles.Set(Index(slot),RolePlan.Encode(role,duty)),"assignment "+slot);
        var labels=new[]{"default","attack","defend","inverted","twin","nine","target"};
        Lineup Change(Club club,string plan)
        {
            var l=new Lineup();
            foreach(var kv in starters[club.Id].Slots)
            {
                string s=kv.Value;
                if(plan=="nine"&&s=="MCL")s="AMC";
                if(plan=="target"&&s=="WL")s="STL";
                l.Slots[kv.Key]=s;
            }
            return l;
        }
        MatchTeamInput Setup(Club club,string plan)
        {
            var a=Team(club,Change(club,plan));
            if(plan is "attack" or "defend")
                foreach(var s in new[]{"DR","DL"})Give(a,s,PlayerRole.FullBack,plan=="attack"?RoleDuty.Attack:RoleDuty.Defend);
            if(plan=="inverted")
            {
                Give(a,"DR",PlayerRole.InvertedFullBack);Give(a,"WR",PlayerRole.Winger,RoleDuty.Attack);
                Give(a,"DL",PlayerRole.WingBack,RoleDuty.Attack);Give(a,"WL",PlayerRole.InsideForward,RoleDuty.Attack);
            }
            if(plan=="twin")
            {
                Give(a,"DMC",PlayerRole.HalfBack,RoleDuty.Defend);
                Give(a,"DR",PlayerRole.WingBack,RoleDuty.Attack);Give(a,"DL",PlayerRole.WingBack,RoleDuty.Attack);
                Give(a,"MCL",PlayerRole.DeepLyingPlaymaker);Give(a,"MCR",PlayerRole.DeepLyingPlaymaker);
                Give(a,"DCR",PlayerRole.Stopper,RoleDuty.Defend);Give(a,"DCL",PlayerRole.Cover,RoleDuty.Defend);
            }
            if(plan=="nine"){Give(a,"STC",PlayerRole.FalseNine);Give(a,"AMC",PlayerRole.ShadowStriker,RoleDuty.Attack);}
            if(plan=="target"){Give(a,"STC",PlayerRole.TargetForward);Give(a,"STL",PlayerRole.Poacher,RoleDuty.Attack);}
            return a;
        }
        int size=labels.Length*count;
        var lines=new string[size];
        Parallel.For(0,size,Workers,index=>
        {
            int seed=62201+index/labels.Length,side=(seed%2);
            string label=labels[index%labels.Length];
            var h=Setup(home,label);var a=Team(away);
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Begin(side==0?h:a,side==0?a:h,seed);
            var ids=sim.FrameIds.ToList();
            int At(string slot)=>ids.IndexOf(h.Lineup.PlayerAt(slot)!.Value);
            var xi=h.Lineup.Slots.Where(kv=>Lineup.IsPitchCode(kv.Value)&&kv.Value!="GK").Select(kv=>ids.IndexOf(kv.Key)).ToArray();
            var opp=a.Lineup.Slots.Where(kv=>Lineup.IsPitchCode(kv.Value)&&kv.Value!="GK").Select(kv=>ids.IndexOf(kv.Key)).ToArray();
            int dl=At("DL"), dr=At("DR"), cl=At("DCL"), cr=At("DCR"),dm=At("DMC"),wl=At(label=="target"?"STL":"WL"),wr=At("WR");
            int n=0,turns=0,overlaps=0,links=0,losses=0,exposed=0,prevNear=-1;
            double began=-50,previous=-10,dx=0,prevX=0,lastCount=-50;
            var sums=new double[15];
            bool ours=false,wasHigh=false;int? lastHolder=null;
            while(sim.Step())
            {
                if(sim.Frames.Count==0)continue;
                var f=sim.Frames.Last();sim.Frames.Clear();
                if(f.T>3600||xi.Any(i=>f.X[i]<0))break;
                if(f.Dead){ours=false;lastHolder=null;wasHigh=false;continue;}
                if(f.Holder<0)continue;
                bool on=h.Lineup.Slots.ContainsKey(f.Holder);
                double X(int i)=>side==0?f.X[i]:105-f.X[i];
                double Y(int i)=>side==0?f.Y[i]:68-f.Y[i];
                double bx=side==0?f.BallX:105-f.BallX, by=side==0?f.BallY:68-f.BallY;
                if(!on)
                {
                    if(ours&&wasHigh)
                    {
                        losses++;
                        if(xi.Count(i=>X(i)<bx-4&&Math.Abs(Y(i)-34)<23)<3)exposed++;
                    }
                    ours=false;lastHolder=null;wasHigh=false;continue;
                }
                if(!ours)began=f.T;
                ours=true;
                if(lastHolder!=f.Holder&&lastHolder!=null&&bx>55&&(f.Holder==ids[dl]||f.Holder==ids[dr]))links++;
                lastHolder=f.Holder;wasHigh=bx>=70&&f.T-began>=4;
                if(!wasHigh||Math.Abs(by-34)<10)continue;
                bool right=by>34;int near=right?dr:dl,far=right?dl:dr,wing=right?wl:wr;
                if(f.Holder==ids[near]||f.Holder==ids[far])continue;
                n++;
                double gap=bx-X(near),lat=by-Y(near);
                double len=gap*gap+lat*lat;
                bool open=len<400&&len>16;
                foreach(int o in opp)
                {
                    if(f.X[o]<0||!open)continue;
                    double t=Math.Clamp(((bx-X(o))*gap+(by-Y(o))*lat)/len,0,1);
                    if(Math.Pow(bx-X(o)-t*gap,2)+Math.Pow(by-Y(o)-t*lat,2)<2.25)open=false;
                }
                double centre=(X(cl)+X(cr))/2;
                sums[0]+=X(near);sums[1]+=gap;sums[2]+=gap>20?1:0;sums[3]+=side==0?f.TX[near]:105-f.TX[near];sums[4]+=open?1:0;
                sums[5]+=X(far);sums[6]+=centre;sums[7]+=X(dm);sums[8]+=X(dm)-centre;
                sums[9]+=Math.Abs(Y(wing)-34);sums[10]+=X(wing)>88.5&&Math.Abs(Y(wing)-34)<20?1:0;
                sums[11]+=xi.Count(i=>X(i)<bx-4&&Math.Abs(Y(i)-34)<23);
                sums[12]+=gap>0?1:0;sums[13]+=X(far)<bx-4?1:0;sums[14]+=Math.Abs(Y(cl)-Y(cr));
                if(prevNear==near&&f.T-previous<0.76)
                {
                    double move=X(near)-prevX;
                    if(dx*move< -0.09)turns++;
                    if(gap< -1&&Math.Abs(Y(near)-34)>Math.Abs(by-34)+1&&f.T-lastCount>5){overlaps++;lastCount=f.T;}
                    dx=move;
                }
                else dx=0;
                previous=f.T;prevX=X(near);prevNear=near;
            }
            var r=sums.Select(v=>(v/Math.Max(1,n)).ToString("F5",System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            lines[index]=$"{label},{seed},{side},{n},"+string.Join(",",r.Take(12))+$",{turns},{r[12]},{r[13]},{overlaps},{links},{losses},{exposed},{r[14]}";
        });
        foreach(var line in lines)output.WriteLine(line);
        output.Flush();
        Expect(lines.All(r=>!r.Contains("NaN")),"finite");
        for(int side=0;side<2;side++)
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            var sim=new MatchSim(world);
            object[] men=Array.Empty<object>();
            object own=null!,opp=null!,ball=null!,plan=null!;
            object At(string code,bool rival=false)=>men.Single(q=>(int)Read(q,"Team")== (rival?1-side:side)&&(string)Read(q,"Slot")==code);
            object Call(string name,params object[] args)=>typeof(MatchSim).GetMethod(name,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Place(object q,double x,double y)
            {
                foreach(var k in new[]{"X","X0","TX"})Set(q,k,X(x));
                foreach(var k in new[]{"Y","Y0","TY"})Set(q,k,Y(y));
                foreach(var k in new[]{"NoiseX","NoiseY","VX","VY","SVX","SVY","FaceY"})Set(q,k,0.0);
                Set(q,"Energy",95.0);Set(q,"BeatenUntil",-100.0);
            }
            void Start(string name)
            {
                var input=Setup(home,name);var other=Team(away);
                sim.Begin(side==0?input:other,side==0?other:input,19597);
                Set(sim,"_tm",50.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var teams=(object[])Read(sim,"_t");own=teams[side];opp=teams[1-side];plan=Read(own,"D");
                men=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in men)Place(q,(int)Read(q,"Team")==side?15:100,6);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"LastTeam",side);Set(plan,"Forward",0.68);
                Place(At("DCR"),47,43);Place(At("DCL"),46,26);Place(At("DMC"),56,34);
            }
            object Hold(string s,double x,double y)
            {
                var h=At(s);Place(h,x,y);Set(ball,"Holder",h);Set(ball,"X",X(x));Set(ball,"Y",Y(y));return h;
            }
            Start("attack");
            var fb=At("DR");Place(fb,51,56);var wide=Hold("WR",68,48);
            double Urge(double by,double fwd)=>(double)Call("SupportUrgency",fb,68.0,by,fwd);
            Expect(Urge(49,16)>Urge(16,16)&&Urge(49,2)==0,"close gap and settle");
            double fresh=Urge(49,16);Set(fb,"Energy",30.0);
            Expect(Urge(49,16)<fresh,"tired support");Set(fb,"Energy",95.0);
            (int rule,double x,double y) Route()=>((int,double,double))Call("FullbackRoute",fb,wide,opp,88.0);
            Expect(Route().rule==2,"late but covered overlap");
            Place(At("WL",true),54,60);
            var hold=Route();
            Expect(hold.rule==1&&hold.x<62&&Math.Abs(hold.y-48)>3,"uncovered outlet");
            Place(At("DCL",true),hold.x,hold.y);
            var otherRoute=Route();
            Expect(otherRoute.rule==1&&otherRoute.y!=hold.y,"escape a blocked return pass");
            Start("default");
            var left=At("DL");var right=At("DR");var centre=At("DCR");var dm=At("DMC");
            (double x,double y) Line(object q,double y)=>((double,double))Call("BehindAttack",q,48.0,78.0,y);
            Expect(Line(dm,58).x>Line(centre,58).x+8&&Line(dm,58).y>34,"pivot and clearance");
            Expect(Line(centre,57).y>Line(centre,12).y&&Line(left,57).y>10,"cover shift");
            var openLine=(double)Call("SecurityLine",own,opp,86.0);
            Place(At("STC",true),48,34);
            Expect((double)Call("SecurityLine",own,opp,86.0)<openLine,"forward threat");
            var switchPass=((double x,double y))Call("WeakWing",At("WL"),69.0,57.0,92.0);
            var post=((double x,double y))Call("WeakWing",At("WL"),87.0,57.0,92.0);
            Expect(post.x>switchPass.x&&post.y>switchPass.y+4&&post.x<=92,"switch then far post");
            Place(At("WR"),75,58);Hold("MCR",74,55);Set(own,"BallXS",76.0);
            Call("Behave");
            foreach(var q in men)Expect(double.IsFinite((double)Read(q,"TX")+(double)Read(q,"TY")),"valid targets");

            double Check(double x,double speed,double target,double bx,double line)=>(double)Call("CheckRunDepth",x,speed,target,bx,line);
            Expect(Check(66,3,63,77,88)==66 && Check(66,-2,69,76,88)==66,"brake a small reversal");
            Expect(Check(66,3,55,70,88)==55 && Check(48,1,50,80,63)<=63,"retreat and line");

            Start("twin");
            var pivot=At("DMC");var stop=At("DCR");var cover=At("DCL");
            var passer=Hold("MCR",56,42);
            Expect(Call("DroppingPivot",own,passer,null!)==pivot&&Call("DroppingPivot",own,pivot,null!)==null&&
                Call("DroppingPivot",own,passer,pivot)==null,"half back and pass priority");
            Place(pivot,48,34);
            (double x,double y) Split(object q,double y)=>((double,double))Call("SplitBacks",q,pivot,47.0,34.0,52.0,y);
            Expect(Split(stop,44).y>46&&Split(cover,24).y<22&&Split(pivot,34).x<50,"three behind two attacking backs");
            Expect((bool)Call("ProtectStopper",cover,stop,X(50),Y(43))&&
                !(bool)Call("ProtectStopper",cover,stop,X(46),Y(26)),"cover or rescue");
            var channel=((double x,double y))Call("CoverChannel",cover,stop,47.0,24.0);
            Expect(channel.x<47&&channel.y>24,"cover vacated channel");
            Start("inverted");
            Place(At("DL"),52,9);var cuts=Hold("WL",65,25);
            var cutRun=((int rule,double x,double y))Call("FullbackRoute",At("DL"),cuts,opp,86.0);
            Expect(cutRun.rule==2&&cutRun.y<10,"inside forward releases wing back");
            Place(At("WR",true),53,10);
            Expect(((ValueTuple<int,double,double>)Call("FullbackRoute",At("DL"),cuts,opp,86.0)).Item1==1,"unsafe partnership");
            var wideRight=Hold("WR",65,61);Place(At("DR"),52,53);
            Expect(((ValueTuple<int,double,double>)Call("FullbackRoute",At("DR"),wideRight,opp,86.0)).Item1!=2,"inverted back stays inside");

            (bool ok,double x,double y) Move(object man,object? carrier,double bx,double by,double limit,double tx=77,double ty=33)
            {
                object[] args={man,carrier!,opp,bx,by,limit,tx,ty};
                bool ok=(bool)Call("PartnerMove",args);
                return(ok,(double)args[6],(double)args[7]);
            }
            Start("nine");
            var nine=At("STC");var shadow=At("AMC");
            var feeder=Hold("MCR",57,41);
            Place(nine,79,35);Place(shadow,61,30);
            var check=Move(nine,feeder,57,41,81);
            Expect(check.ok&&check.x<72&&check.x>60,"nine comes short");
            Place(nine,check.x,check.y);
            var arrive=Move(shadow,feeder,57,41,81);
            Expect(arrive.ok&&arrive.x>check.x+6&&arrive.x<=81&&arrive.y<34,"shadow attacks opposite lane");
            Place(At("DCL",true),arrive.x,arrive.y);
            Expect(!Move(shadow,feeder,57,41,81).ok,"occupied channel");
            Place(shadow,arrive.x,arrive.y);
            double PassWeight(object from,object to)=>(double)Call("RoleChoice",from,0,to,false,null!);
            double linked=PassWeight(nine,shadow);
            Place(shadow,check.x-2,arrive.y);
            Expect(linked>PassWeight(nine,shadow),"forward layoff decision");
            Start("target");
            var poach=At("STL");var target=At("STC");
            Place(poach,68,23);Place(target,68,33);
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));Set(ball,"Lofted",true);
            Set(ball,"FX1",X(70));Set(ball,"FY1",Y(34));Set(ball,"Receiver",target);
            var second=Move(poach,null,46,38,78);
            Expect(second.ok&&second.x>70&&second.x<=78&&second.y<=30,"second ball");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));Set(ball,"Receiver",null!);
            target=Hold("STC",70,34);
            var beyond=Move(poach,target,70,34,84);
            Expect(beyond.ok&&beyond.x>second.x,"beyond after reception");
            Set(poach,"RunUntil",60.0);
            Expect(!Move(poach,target,70,34,84).ok,"existing timed run");
            Start("twin");
            feeder=Hold("WR",64,56);
            Place(At("MCR"),61,37);Place(At("MCL"),59,31);
            var stagger=Move(At("MCL"),feeder,64,56,82,61,34);
            Expect(stagger.ok&&stagger.y<30&&!Move(At("MCR"),feeder,64,56,82,61,34).ok,"two playmakers");
            Place(At("MCL"),48,15);
            Expect(!Move(At("MCL"),feeder,64,56,82,61,34).ok,"no correction when apart");

            Start("default");
            var checkBack=At("DR");Place(checkBack,65,56);
            Set(checkBack,"VX",side==0?2.0:-2.0);Set(checkBack,"TX",X(59));Set(checkBack,"TY",Y(51));
            Call("SettleFullback",checkBack,checkBack,76.0);
            Expect((double)Read(checkBack,"TX")==X(59),"receive immediately");
            Call("SettleFullback",checkBack,null!,64.0);
            Expect((double)Read(checkBack,"TX")==X(59),"recover onside immediately");
            Call("SettleFullback",checkBack,null!,76.0);
            Expect((double)Read(checkBack,"TX")==X(65)&&(double)Read(checkBack,"TY")==Y(51),"brake without losing width");

            Start("nine");
            var wall=Hold("STC",72,32);var runner=At("AMC");Place(runner,75,38);
            double RunThreat(object q,object? h)=>(double)Call("PairedRunThreat",q,h!);
            double Rank()
            {
                Call("AssignMarkers",opp,false,false,33.0,wall,null!,null!,null!,false);
                var list=((IEnumerable)Read(opp,"Threats")).Cast<object>();
                return (double)Read(list.Single(o=>Read(o,"Item2")==runner),"Item1");
            }
            double back=Rank();
            Set(runner,"VX",side==0?4.0:-4.0);
            Expect(RunThreat(runner,wall)>0.6&&Rank()<back-1.5,"mark the through runner");
            Set(runner,"VX",side==0?-4.0:4.0);
            Expect(RunThreat(runner,wall)==0,"no boost retreating");
            Start("default");
            wall=Hold("WR",70,51);runner=At("DR");Place(runner,68,57);
            Set(runner,"VX",side==0?5.0:-5.0);
            Expect(RunThreat(runner,wall)>0.9,"recognise overlap without role assignments");
            Place(runner,68,11);Set(runner,"VX",side==0?5.0:-5.0);
            Expect(RunThreat(runner,wall)==0,"far side is not an overlap");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));Set(ball,"Lofted",true);
            Set(ball,"FX1",X(73));Set(ball,"FY1",Y(16));Set(ball,"Receiver",wall);
            Expect(RunThreat(runner,null)>0.9&&RunThreat(wall,null)==0,"second ball threat");
            Set(ball,"IsShot",true);
            Expect(RunThreat(runner,null)==0,"shot priority");

        }
    }
}
