using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Tek değişkenli karşılaştırmalar, aynı tohum ve iki hücum yönü.
    public void MovementFour(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=91001+n;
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
                data.Add(name,(v,u));output.WriteLine($"{team},{seed},{name},{v:F8},{u:F8}");
            }

            double F(object player,string key)=>(double)Read(player,key);

            // Hızlanma yalnızca ilk adımı, top tekniği ise taşıma hızını etkiler.
            Start(50,34);
            (double accel,double factor) Carry(int first,int dribble)
            {
                Skill(h,Attr.Acceleration,first);Skill(h,Attr.Dribbling,dribble);
                return ((double)Call("RunAcceleration",h,0.0),(double)Call("CarrySpeedFactor",h));
            }
            var slow=Carry(4,12);var fast=Carry(18,12);
            Expect(slow.accel<fast.accel && slow.factor==fast.factor && Carry(12,4).factor<Carry(12,18).factor,"carry pace");
            Record("firstStep",slow.accel,fast.accel);Record("speedFactor",slow.factor,fast.factor);

            double Protect(int balance,bool front)
            {
                Start(50,34);var challenge=At("MCL",1-team);
                Place(challenge,front?51:49,34);Skill(h,Attr.Balance,balance);
                Set(challenge,"TackleCd",0.0);
                for(int step=0;step<16;step++)
                {
                    Set(sim,"_tm",20.0+step*MatchSim.Dt);
                    Call("Tackles");
                    if(!ReferenceEquals(Read(ball,"Holder"),h) || Read(ball,"State").ToString()!="Held")
                        return step*MatchSim.Dt;
                }
                return 16*MatchSim.Dt;
            }
            double backA=Protect(4,false),backB=Protect(18,false);
            Expect(Protect(4,true)==Protect(18,true),"frontal balance");
            Record("shieldSeconds",backA,backB);

            void PressSetup()
            {
                Start(35,34);
                Set(Read(opp,"D"),"Press",7.0/12);Set(Read(opp,"D"),"CounterPress",0.5);
                Set(sim,"_turnoverAt",-100.0);
            }
            PressSetup();var first=At("MCL",1-team);var reserve=At("MCR",1-team);
            Place(first,42,34);Place(reserve,43,34);Set(opp,"Press1",first);
            Set(first,"Energy",40.0);Call("Behave");
            Expect(Read(opp,"Press1")==reserve,"fresh fallback at eight metres");
            Place(first,38,34);Set(first,"Energy",40.0);Set(opp,"Press1",first);Call("Behave");
            Expect(Read(opp,"Press1")==first,"close fatigued defender");
            Record("freshFallback",8,3);

            double Steer(Foot foot,int weak,double y,double depth=70)
            {
                var clone=((Player)Read(h,"P")).MatchCopy();clone.PreferredFoot=foot;clone.WeakFoot=weak;Set(h,"P",clone);
                return (double)Call("PressSide",first,h,depth,y,5.0);
            }
            double right=Steer(Foot.Right,1,34),left=Steer(Foot.Left,1,34);
            Expect(right<0 && left>0 && Steer(Foot.Left,5,34)==0 && Steer(Foot.Left,1,34,12)==0,"strong side");
            Expect(Steer(Foot.Right,1,4)>0 && Steer(Foot.Left,1,64)<0,"protect inside");
            Record("closeStrongSide",right,left);
            double Screen(double vy)
            {
                PressSetup();var defender=At("MCL",1-team);var wing=At("WL");
                Place(wing,47,34);Place(defender,42.8,40,0,vy);
                var route=Call("ScreenOutlet",defender,h,null!);
                Expect(Read(route,"Item1")==wing,"screen target");
                double x=(double)Read(route,"Item2"),y=(double)Read(route,"Item3");
                return (double)Call("ReachTime",defender,X(105-x),Y(68-y),1.2);
            }
            double closing=Screen(-3),away=Screen(2);
            Expect(closing<away,"screen arrival");Record("screenSeconds",closing,away);

            double TestLine(double lag,double line,double threat,bool stay,bool transition=false)
            {
                Start(52,34);Place(h,52,34,-3);
                foreach(var q in all.Where(q=>(int)Read(q,"Team")!=team))Place(q,49,9);
                Place(At("GK",1-team),103,34);Set(opp,"LostAt",transition?19.5:-99.0);
                Set(Read(opp,"D"),"Line",line);
                var backs=new[]{At("DL",1-team),At("DCL",1-team),At("DCR",1-team),At("DR",1-team)};
                for(int i=0;i<backs.Length;i++)Place(backs[i],74+(i==0?lag:0),12+i*14);
                var nine=At("STC");Place(nine,73.95,34);
                double step=(double)Call("LineStep",opp,h,31.0,threat);
                Call("MarkOffside",h,nine);Expect(Read(sim,"_offP")==null,"no teleport");
                for(int i=0;i<backs.Length;i++)
                {
                    var def=backs[i];if(step==0 || stay&&i==0)continue;
                    var delta=((double x,double y))Call("Travel",def,-dir*step/MatchSim.Dt,0.0,step/MatchSim.Dt,4.5);
                    Set(def,"X",F(def,"X")+delta.x);
                }
                Call("MarkOffside",h,nine);
                Expect((Read(sim,"_offP")==nine)==(step>0 && !stay),"trap at release");
                return step;
            }
            double coordinated=TestLine(0,1,0,false);
            Expect(coordinated>0 && TestLine(0,0.45,0,false)==0 && TestLine(5,1,0,false)==0,"line readiness");
            Expect(TestLine(0,1,0.7,false)==0 && TestLine(0,1,0,false,true)==0,"transition safety");
            TestLine(0,1,0,true);
            Record("stepUp",coordinated,0);Record("trapOnRelease",1,0);

            int Rebound(string kind)
            {
                Start(67,28);
                foreach(var q in all.Where(q=>(int)Read(q,"Team")!=team))Place(q,72,18);
                Place(At("GK",1-team),103,34);
                var nine=At("STC");Place(nine,74,34);
                var winger=At("WR");Place(winger,71,38);
                var defender=At("DCL",1-team);
                if(kind=="shot" || kind=="post" || kind=="save")Call("Shoot",h,ChanceType.LongShot,null!);
                else if(kind=="cross" || kind=="corner")Call("Cross",h,kind=="corner",false);
                else Call("MarkOffside",h,kind=="other"?winger:nine);
                if(kind=="clearance")Call("Clearance",defender);
                if(kind=="control")Call("Gain",defender,true,0.0);
                if(kind=="punch")Call("Punch",At("GK",1-team));
                if(kind=="newTouch")Call("Gain",winger,false,0.0);
                if(kind=="block")Call("CrossBlockBehind",defender,h);
                Place(nine,69,34);
                int origin=kind=="save"?9:kind=="post"?8:kind=="shot"?10:1;
                Call("Loose",X(69),Y(34),0.0,0.0,kind=="save"||kind=="post"?team:1-team,0.0,0.0,origin);
                Call("Gain",kind=="passive"?winger:nine,false,0.0);
                return sim.Report.Stats[team].Offsides;
            }
            foreach(string scene in new[]{"other","cross","corner","block","post","save","shot","clearance","control","punch","newTouch","passive"})
            {
                int expected=scene is "other" or "cross" or "block" or "post" or "save" or "shot"?1:0;
                int actual=Rebound(scene);Expect(actual==expected,"offside "+scene);
                Record("rebound"+scene,actual,expected);
            }

            Start(48,34);var runner=At("STC");var marker=At("DCR",1-team);
            Place(runner,59,34,2);Place(marker,58,34);Set(h,"NextDecision",20.0);
            double Window()=>(double)Call("SeparationWindow",h,runner,marker,X(64),Y(34));
            double now=Window();Set(h,"NextDecision",22.0);
            Expect(now>0 && Window()==0,"wait for passer");
            Set(h,"NextDecision",20.0);Place(marker,60,34,5);
            Expect(Window()<now,"covering run");Record("separation",now,Window());
            Start(77,12);runner=At("MCR");marker=At("DCR",1-team);
            Place(runner,79,31);Place(At("STC"),89,36,0,5);
            double Opening(double speed)
            {
                Place(marker,89,35,0,speed);
                return (double)Call("VacatedSpace",h,runner,X(89),Y(34));
            }
            Expect(Opening(5)>0 && Opening(0)==0,"decoy versus holding defender");
            Record("openedSpace",Opening(0),Opening(5));
            foreach(int angle in new[]{-60,-30,0,30,60})
            {
                Start(46,34);runner=At("STC");Set(h,"NextDecision",20.0);
                double vx=Math.Cos(angle*Math.PI/180),vy=Math.Sin(angle*Math.PI/180);
                Place(runner,58,34,4*vx,4*vy);Set(runner,"RunUntil",23.0);
                Set(runner,"RunX",X(58+9*vx));Set(runner,"RunY",Y(34+9*vy));
                var point=((double x,double y,double lane))Call("RunAim",h,runner,opp,12.0);
                Expect(point.lane>0 && X(point.x)>58 && (angle==0 || Math.Sign(Y(point.y)-34)==Math.Sign(angle)),"angle "+angle);
                Call("Pass",h,runner,false,false);
                Advance();
                Record("diagonal"+angle,Read(ball,"Holder")==runner?1:0,Y(point.y)-34);
            }

            void Advance()
            {
                for(int tick=0;tick<25 && Read(ball,"State").ToString()=="Flight";tick++)
                {
                    Set(sim,"_tm",F(sim,"_tm")+MatchSim.Dt);
                    Call("UpdateBall");Call("Behave");Call("Move");Call("FlightResolve");
                }
            }

            (double delay,int returned,double miss) Wall(bool pressure,bool wrong)
            {
                Start(59,34);var passer=At("MCR");Place(passer,60,32,4,-2);
                Set(passer,"RunX",X(69));Set(passer,"RunY",Y(25));Set(passer,"RunUntil",23.0);
                Set(h,"ReceivedAt",20.0);Set(h,"ReceivedFrom",((Player)Read(passer,"P")).Id);
                Set(h,"NextDecision",21.7);Set(ball,"Y",Y(33.3));
                var clone=((Player)Read(h,"P")).MatchCopy();clone.PreferredFoot=wrong?Foot.Right:Foot.Left;
                clone.WeakFoot=1;Set(h,"P",clone);
                if(pressure)Place(At("MCR",1-team),59.4,35.8,-1,-1);
                Call("ReturnWindow",passer,h);
                double seconds=F(h,"NextDecision")-20;
                var aim=((double x,double y,double lane))Call("ShortAim",h,passer,opp,Math.Sqrt(5.0));
                Call("Pass",h,passer,false,false);
                double dx=F(ball,"FX1")-aim.x,dy=F(ball,"FY1")-aim.y;
                Advance();return (seconds,Read(ball,"Holder")==passer?1:0,Math.Sqrt(dx*dx+dy*dy));
            }
            var clean=Wall(false,false);var hurried=Wall(true,false);var awkward=Wall(true,true);
            Expect(clean.delay<=hurried.delay && hurried.delay<=awkward.delay && clean.delay<awkward.delay,$"return window {clean} {hurried} {awkward}");
            Record("wallDelay",clean.delay,awkward.delay);Record("wallControl",clean.returned,awkward.returned);
            Record("wallPressure",hurried.delay,awkward.delay);
            Record("returnMiss",clean.miss,awkward.miss);
            Start(45,34);var origin=At("MCR");runner=At("STC");
            Place(origin,41,34);Place(runner,52,44,3,0);Set(runner,"ReqCd",-10.0);
            Set(h,"NextDecision",20.0);Set(own,"ReqCd",-10.0);
            Call("ThirdMan",origin,h);
            Expect(Read(own,"ThirdRunner")==runner,"third player selected");
            Call("Pass",h,runner,false,false);
            Set(runner,"ReqUntil",20.1);Call("Behave");
            Expect(Read(own,"ThirdRunner")==runner && F(runner,"ReqUntil")>=F(ball,"FT1"),"third player during pass");
            Advance();Record("thirdControl",Read(ball,"Holder")==runner?1:0);
            Call("Behave");Expect(Read(own,"ThirdRunner")==null,"no stale third run");

            // 4-3-3'te çizgiyi kanat tutar. 3-5-2'de kanat beki tek başınadır.
            void Flank(bool single)
            {
                var full=At(single?"WBL":"DL");
                var wing=single?h:At("WL");var threat=At("WR",1-team);
                Set(plan,"Forward",0.65);
                Place(full,55,12);Place(wing,64,20);Place(At("DCL"),43,24);Place(At("DCR"),46,39);
                Expect((bool)Read(full,"LoneWide")==single,"formation width");
                (int rule,double x,double y) Route()=>((int,double,double))Call("FullbackRoute",full,wing,opp,84.0);
                var overlap=Route();
                Expect(overlap.rule==2 && overlap.y<15,"wide route");
                Place(threat,52,9);
                var hold=Route();
                Expect(hold.rule==1 && hold.x<64,"wide outlet uncovered");
                Place(At("DMC"),48,13);Expect(Route().rule==2,"defensive cover");
                Place(At("DMC"),48,16,4,7);Expect(Route().rule==1,"support leaving flank");
                Place(threat,98,5);
                Place(At("DCL",1-team),overlap.x,overlap.y);
                var blocked=Route();
                Expect(blocked.rule==(single?1:3),$"width retained {single} {blocked}");
                Place(wing,64,6);var channel=Route();
                Expect(channel.rule==3 && channel.y>11,"inside option once touchline is occupied");
                Record(single?"wingback":"fullback",blocked.rule,channel.rule);
                Record(single?"wingbackCover":"fullbackCover",overlap.x,hold.x);
            }
            Start(64,20);Flank(false);
            if(team==0)a=Team(fixtures[0].A,Lineup.AutoPick(world,fixtures[0].A,"3-5-2"));
            else b=Team(fixtures[0].B,Lineup.AutoPick(world,fixtures[0].B,"3-5-2"));
            Start(64,20);Flank(true);
            a=Team(fixtures[0].A);b=Team(fixtures[0].B);

            // Gerçek takım hedeflerini kontrol et. İki merkezden biri yayda kalmalı.
            (double front,double edge) Arrival(string variant)
            {
                Start(86,7);Set(own,"BallXS",86.0);Set(own,"ShapeShift",36.0);
                var wide=At("WL");Place(wide,86,7);Set(wide,"ReceivedAt",19.0);
                Set(ball,"Holder",wide);Set(plan,"Forward",variant=="sit"?0.35:0.66);
                Place(h,82,29);var mid=At("MCR");Place(mid,80,35,3,0);
                Place(At("STC"),variant=="early"?85:94,29);Place(At("WR"),variant=="early"?83:94,42);
                Place(At("DMC"),74,15);Place(At("DCL"),53,25);Place(At("DCR"),54,40);
                if(variant=="crowd")Place(At("DR"),91,24);
                if(variant=="wait")Set(wide,"NextDecision",23.0);
                if(variant=="risk"){Place(At("DCR"),81,45);Place(At("DCL"),80,23);}
                if(variant=="line")foreach(var q in all)if((int)Read(q,"Team")!=team && (string)Read(q,"Slot")!="GK")Place(q,87,52);
                Call("Behave");
                double hx=F(h,"RawTX2"),mx=F(mid,"RawTX2");
                Record("box"+variant,mx,hx);
                return (Math.Max(hx,mx),Math.Min(hx,mx));
            }
            var openBox=Arrival("open");
            Expect(openBox.front>=89.5 && openBox.edge>=77 && openBox.edge<=86,$"late arrival and cutback {openBox}");
            foreach(string v in new[]{"early","wait","crowd","risk","line","sit"})
            {
                var check=Arrival(v);Expect(check.front<89.5,$"late arrival {v} {check}");
            }

            double SupportDistance(double tempo,double direct,int role=2,double line=82,double y=38)
            {
                Start(50,34);var link=At("MCR");Place(link,62,38);
                Set(plan,"Tempo",tempo);Set(plan,"Direct",direct);Set(plan,"Width",0.5);
                var point=((double x,double y))Call("SupportPoint",link,h,own,opp,62.0,y,role,new List<(double x,double y)>(),line);
                Expect(point.x<=line-1 && (role!=0 || point.x<=46),"support line and safety");
                return Math.Sqrt(Math.Pow(point.x-50,2)+Math.Pow(point.y-34,2));
            }
            double Typical(double tempo,double direct)
                =>Enumerable.Range(31,11).Average(y=>SupportDistance(tempo,direct,y:y));
            var patient=Typical(0.2,0.35);var quick=Typical(0.8,0.35);var direct=Typical(0.8,0.85);
            Record("supportStay",SupportDistance(0.2,0.35),SupportDistance(0.8,0.35));
            var safeSlow=SupportDistance(0.2,0.35,0);var safeQuick=SupportDistance(0.8,0.35,0);
            Record("supportTempo",patient,quick);Record("supportStyle",quick,direct);
            Record("supportSafety",safeSlow,safeQuick);Record("supportLine",SupportDistance(0.2,0.35,2,59));
            Expect(quick<patient && quick<direct && Math.Abs(safeSlow-safeQuick)<1e-6,
                $"spacing {patient} {quick} {direct} {safeSlow} {safeQuick}");
        }
    }
}
