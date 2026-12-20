using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Tek değişkenli karşılaştırmalar, aynı tohum ve iki hücum yönü.
    public void StrikeChecks(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        var totals=new Dictionary<string,(double a,double b)>();
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=172001+n;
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



            (double xg,double q,double skill) Incoming(double lateral,double age,int touch,bool pass=true)
            {
                Start(93,34);
                Skill(h,Attr.FirstTouch,touch);
                Set(ball,"FX0",X(lateral==0?73:93));Set(ball,"FY0",Y(34-lateral));
                Set(ball,"FX1",X(93));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",19.0-age);Set(ball,"FT1",20.0-age);
                Set(h,"ReceivedAt",20.0-age);Set(h,"ReceivedFrom",pass?17:-1);
                double skill=(double)Call("ShotSkill",h,ChanceType.OneOnOne,0.0,false);
                double xg=0,q=0;
                sim.OnShotEstimate=(_,_,v,c,_,_)=>{ xg=v;q=c; };
                Call("Shoot",h,ChanceType.BoxShot,null!); ResolveTestShot(sim);
                return(xg,q,skill);
            }
            var straight=Incoming(0,0,5);var slow=Incoming(8,0,5);var cross=Incoming(20,0,5);
            var expert=Incoming(20,0,18);var plain=Incoming(0,0,18);
            Expect(straight.xg>slow.xg && slow.xg>cross.xg && straight.q>cross.q,"crossing speed");
            Expect(expert.xg==cross.xg && expert.q>cross.q && expert.skill-plain.skill>cross.skill-straight.skill,"receiving technique");
            Expect(Incoming(20,1.5,5)==Incoming(0,1.5,5) && Incoming(20,0,5,false)==straight,"old pass");
            Expect(Incoming(-20,0,5)==cross,"mirrored flank");
            Record("arrivalXg",straight.xg,cross.xg);
            Record("arrivalChance",straight.q,cross.q);
            Record("arrivalTouch",cross.q,expert.q);

            Start(92,34);
            var marker=At("DCL",1-team);
            Place(marker,92,34.5);
            Skill(h,Attr.JumpingReach,5);Skill(marker,Attr.JumpingReach,18);
            double Aerial(double time=0)=>(double)Call("AerialChance",h,marker,X(92),Y(34),time,0.60);
            double Aim(ChanceType type)=>(double)Call("ShotSkill",h,type,0.0,false);
            Skill(h,Attr.Heading,5);
            double small=Aerial(),heading=Aim(ChanceType.Header),corner=Aim(ChanceType.Corner);
            Skill(h,Attr.JumpingReach,18);
            double level=Aerial();
            Skill(marker,Attr.JumpingReach,5);
            double tall=Aerial();
            Expect(small<level && level<tall && heading==Aim(ChanceType.Header) && corner==Aim(ChanceType.Corner),"jump independent of aim");
            Skill(h,Attr.Heading,18);
            Expect(Aerial()==tall && Aim(ChanceType.Header)>heading && Aim(ChanceType.Corner)>corner,"heading independent of jump");
            Record("jump",small,tall);
            Record("heading",heading,Aim(ChanceType.Header));
            Place(h,89.5,34);
            double late=Aerial();
            Expect(late<tall && Aerial(2)==tall,"flight time and position");
            Place(h,89.5,34,4);
            double approaching=Aerial();
            Place(h,89.5,34,-4);
            Expect(Aerial()<late && late<approaching,"approach");
            Record("timing",Aerial(),approaching);

            (double place,double speed,double q,double goal,double hit,double decision) Kick(double x,int technique,bool volley=false,bool press=false)
            {
                Start(x,34);
                Skill(h,Attr.Technique,technique);
                if(press)Place(At("DCL",1-team),x+0.8,34.2);
                double decision=0;
                if(volley)
                {
                    Set(ball,"FX0",X(x));Set(ball,"FY0",Y(15));Set(ball,"FX1",X(x));Set(ball,"FY1",Y(35));
                    Set(ball,"FT0",19.0);Set(ball,"FT1",20.0);Set(ball,"IsCross",true);Set(ball,"Lofted",true);
                    Set(ball,"Chance",ChanceType.BoxShot);Set(ball,"Passer",At("MCR"));
                    Set(h,"ReceivedAt",20.0);
                    Expect((bool)Call("VolleyWindow",h),"descending ball");
                    Set(ball,"Lofted",false);
                    Expect(!(bool)Call("VolleyWindow",h),"ground pass");
                    Set(ball,"Lofted",true);
                    decision=(double)Call("VolleyChoice",h);
                }
                Set(sim,"_lastGoalTm",-1000.0);
                double speed=0,q=0,hit=0;string style="";
                sim.OnSkillSample=(_,name,v)=>{if(name is "Placed" or "Driven" or "Volley"){style=name;speed=v;}};
                sim.OnShotEstimate=(_,_,_,v,_,_)=>q=v;
                sim.OnTargetTrajectory=(_,_,v,_)=>{Expect(speed==v,"trajectory speed");hit=1;};
                Call("Shoot",h,ChanceType.BoxShot,null!); ResolveTestShot(sim);
                Expect(speed>=13 && speed<=32 && (volley?style=="Volley":style is "Placed" or "Driven"),"choice");
                return(style=="Placed"?1:0,speed,q,Read(ball,"Outcome").ToString()=="Goal"?1:0,hit,decision);
            }
            var close=Kick(94,15);var far=Kick(79,15);var rushed=Kick(94,15,false,true);
            var raw=Kick(94,5,true);var clean=Kick(94,18,true);
            Expect(clean.decision>raw.decision && clean.q>raw.q,"volley technique");
            Expect(close.place>=far.place && close.place>=rushed.place,"choice ordering");
            Record("nearFar",close.place,far.place);
            Record("nearPress",close.place,rushed.place);
            Record(close.place>0?"placed":"driven",close.speed,close.q);
            Record(close.place>0?"placedResult":"drivenResult",close.hit,close.goal);
            Record("volleyChoice",raw.decision,clean.decision);
            Record("volleyChance",raw.q,clean.q);
            Record("volleyGoals",raw.goal,clean.goal);

            double DistanceToPass(int reading, double end, double seen, bool target=true)
            {
                Start(82,46);
                var runner=At("STC");Place(runner,93,34,4);
                var defender=At("DCL",1-team);Place(defender,95,33);
                Skill(defender,Attr.Marking,reading);Skill(defender,Attr.Anticipation,reading);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Receiver",target?runner:At("MCR"));
                Set(ball,"FT0",20-seen);Set(ball,"FT1",20.35);
                Set(ball,"FX1",X(end));Set(ball,"FY1",Y(34));
                var (x,y)=((double,double))Call("MarkTarget",defender,runner,null!,16.0,39.0,false,0.5,false,34.0);
                return Math.Sqrt(Math.Pow(105-end-x,2)+Math.Pow(34-y,2));
            }
            double early=DistanceToPass(18,93,0),lateRead=DistanceToPass(5,93,0.6),readPass=DistanceToPass(18,93,0.6);
            Expect(readPass<lateRead && lateRead<early && early-readPass<=3,"closing on the pass");
            Expect(DistanceToPass(18,86,0)==DistanceToPass(18,86,0.6) &&
                DistanceToPass(18,93,0,false)==DistanceToPass(18,93,0.6,false),"stay with the assigned opponent");
            Record("shortService",early,readPass);
            Record("markerReading",lateRead,readPass);

            double Share(int teamPlay,double service)
            {
                Skill(h,Attr.Teamwork,teamPlay);
                return (double)Call("BetterFinish",h,0.09,service);
            }
            double selfish=Share(5,0.26),aware=Share(18,0.26);
            Expect(aware>selfish && selfish>0 && Share(18,0.11)==0 && Share(18,0)==0,"better team shot");
            Record("betterFinish",selfish,aware);

            Start(94,34);
            var striker=At("STC");var stopper=At("DCL",1-team);
            Set(ball,"FT1",19.75);
            foreach(var actor in new[]{striker,stopper})
            {
                Place(actor,97.5,34);
                Expect(!(bool)Call("CanMeetDelivery",actor),"remote header");
                Place(actor,95.2,34);
                Expect((bool)Call("CanMeetDelivery",actor),"reachable cross");
                Place(actor,96,34);Set(actor,"X0",X(92));
                Expect((bool)Call("CanMeetDelivery",actor),"passed meeting point");
            }
            // İki aday da erişemiyorsa top boşta kalmalı.
            Place(h,94,14);Place(striker,97.5,34);Place(stopper,94,36.7);
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
            Set(ball,"Holder",null!);Set(ball,"Receiver",striker);Set(ball,"Passer",h);
            Set(ball,"FX0",X(94));Set(ball,"FY0",Y(14));Set(ball,"FX1",X(94));Set(ball,"FY1",Y(34));
            Set(ball,"FT0",18.5);Set(ball,"IsCross",true);Set(ball,"Lofted",true);
            Set(sim,"_segU",1.0);Set(sim,"_segU0",0.8);Set(sim,"_flightPending",true);
            Set(sim,"_segX0",X(94));Set(sim,"_segY0",Y(30));
            Call("FlightResolve");
            Expect(Read(ball,"State").ToString()=="Loose","unreachable cross must stay live");
            Record("unreachable",3.5,2.7);

        }
        if(count>=128)
        {
            double placed=totals["nearFar"].a, driven=2*count-placed;
            Expect(placed>totals["nearFar"].b && placed>totals["nearPress"].b && driven>0,"distance and pressure");
            Expect(totals["placed"].a/placed<totals["driven"].a/driven,"shot speeds");
            Expect(totals["placedResult"].a/placed>totals["drivenResult"].a/driven,"placement accuracy");
            Expect(totals["volleyGoals"].a<totals["volleyGoals"].b,"volley success");
        }
    }
}
