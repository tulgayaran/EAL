using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Tek değişkenli karşılaştırmalar, aynı tohum ve iki hücum yönü.
    public void KeeperSix(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        var totals=new Dictionary<string,(double a,double b)>();
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=128001+n;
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

            Start(91,8);
            var keeper=At("GK",1-team);var centre=At("DCL",1-team);Place(centre,97,32);
            double Guide(int command)
            {
                Skill(keeper,Attr.CommandOfArea,command);
                return (double)Call("KeeperGuidance",centre);
            }
            Expect(Guide(4)==Guide(18),"open play guidance");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
            Set(ball,"Holder",null!);Set(ball,"IsCross",true);Set(ball,"Lofted",true);
            Set(ball,"FX1",X(99));Set(ball,"FY1",Y(34));Set(ball,"FT0",19.5);Set(ball,"FT1",22.0);
            double weak=Guide(4),strong=Guide(18);
            Expect(strong>weak,"organise nearby defenders");Record("guideCross",weak,strong);
            Place(centre,81,24);Expect(Guide(4)==Guide(18),"away from landing zone");
            Set(ball,"X",X(101));Set(ball,"Y",Y(34));
            Set(keeper,"GkClaim",true);Set(keeper,"GkClaimEv",19.5);
            Expect((bool)Call("CanClaim",keeper),"active claim");
            Set(ball,"FT0",19.9);Set(ball,"FX1",X(80));
            Expect(!(bool)Call("CanClaim",keeper),"old decision");
            Call("Behave");Expect(!(bool)Read(keeper,"GkClaim"),"new cross");
            Set(ball,"X",X(102.5));Expect((bool)Call("CanClaim",keeper),"close aerial ball");
            foreach(string key in new[]{"DownUntil","FlapUntil","BeatenUntil"})
            {
                Set(keeper,key,21.0);Place(centre,97,32);Set(ball,"FX1",X(102.5));Call("Behave");
                Expect(!(bool)Call("CanClaim",keeper) && !(bool)Read(keeper,"GkRush") &&
                       !(bool)Read(keeper,"GkSweep") && Guide(18)==0,key);
                Set(keeper,key,0.0);
            }
            Record("activeClaim",1,0);

            double Depth(int skill=12,bool cover=false,double offset=0,double vx=0,double depth=12,bool beaten=false)
            {
                Start(105-depth,34+offset);Place(h,105-depth,34+offset,vx);
                keeper=At("GK",1-team);Skill(keeper,Attr.OneOnOnes,skill);Skill(keeper,Attr.RushingOut,12);
                if(cover){centre=At("DCL",1-team);Place(centre,98,34);if(beaten)Set(centre,"BeatenUntil",22.0);}
                Call("Behave");
                double target=105-X(F(keeper,"TX")),lat=Y(F(keeper,"TY"))-34;
                Expect(target>0 && target<depth && Math.Abs(lat)<=3.01 && offset*lat>=0,"between posts");
                if(offset==0 && depth==12 && !cover)Expect((bool)Read(keeper,"Sprint"),"close space");
                return target;
            }
            double clear=Depth(),covered=Depth(cover:true),angled=Depth(offset:10);
            Expect(clear>covered && clear>angled && Math.Abs(Depth(cover:true,beaten:true)-clear)<1e-7,"keeper cover");
            Record("depthCover",clear,covered);Record("depthAngle",clear,angled);
            double low=Depth(4),high=Depth(18),back=Depth(vx:-5),forward=Depth(vx:5);
            Expect(high>low && forward>back && Depth(depth:0.6,offset:-7)<0.6,"angle and approach");
            Record("depthSkill",low,high);Record("depthRun",back,forward);
            double Screen(double y)
            {
                Start(93,34);keeper=At("GK",1-team);Place(keeper,100,y);
                return (double)Call("KeeperScreen",h,keeper,false);
            }
            double aligned=Screen(34),wide=Screen(40);
            Expect(aligned>0 && wide==0,"screen");Record("keeperScreen",aligned,wide);

            (double time,double angle) Parry(int mobility,int hands,double stretch)
            {
                Start(95,34);keeper=At("GK",1-team);
                Skill(keeper,Attr.Agility,mobility);Skill(keeper,Attr.Balance,mobility);Skill(keeper,Attr.Handling,hands);
                Set(sim,"_lastShotTeam",team);Set(sim,"_saveKind",2);Set(sim,"_saveStretch",stretch);
                Set(ball,"Outcome",Enum.Parse(Read(ball,"Outcome").GetType(),"Saved"));
                Set(ball,"X",X(103));Set(ball,"Y",Y(34.7));Set(ball,"Holder",null!);
                Call("ShotLanded");
                double until=F(keeper,"DownUntil"),angle=Math.Atan2(Math.Abs(F(ball,"VY")),Math.Abs(F(ball,"VX")))*180/Math.PI;
                Expect(until>=21 && until<=21.5 && angle>=24.99 && angle<=75.01 && dir*F(ball,"VX")<0 && dir*F(ball,"VY")>0,"parry bounds");
                Call("Behave");Call("Move");
                Expect(!(bool)Read(keeper,"Sprint") && Math.Abs(F(keeper,"VX"))<1e-6,"down movement");
                Call("TryLoosePickup");Expect(Read(ball,"State").ToString()=="Loose","no instant pickup");
                Set(sim,"_tm",until);Call("TryLoosePickup");
                Expect(Read(ball,"Holder")==keeper,"second effort");
                return(until-20,angle);
            }
            var stiff=Parry(4,11,0.5);var agile=Parry(18,11,0.5);var safe=Parry(4,18,0.5);var dive=Parry(4,11,1);
            Expect(agile.time<=stiff.time && dive.time>=stiff.time && safe.angle>=stiff.angle && safe.time==stiff.time,"recovery");
            Record("getUp",stiff.time,agile.time);Record("parryAngle",stiff.angle,safe.angle);Record("stretch",stiff.time,dive.time);
            double Second(double left)
            {
                Start(97,34);keeper=At("GK",1-team);Set(keeper,"DownUntil",20+left);
                return (double)Call("KeeperReach",keeper,0.45,0.8,Y(36));
            }
            double early=Second(1),soon=Second(0.1),standing=Second(0);
            Expect(early<soon && soon<standing,"recovering reach");Record("secondReach",early,soon);

            (string kind,double error) Release(bool hands,int kicking=12,int throwing=12,double distance=14,
                bool tight=false,bool press=false,bool restart=false,bool loft=false)
            {
                Start(8,34);h=At("GK");Place(h,8,34);Set(ball,"Holder",h);Set(h,"GkHands",hands);
                var outlet=At("DCL");Place(outlet,8+distance,34);
                if(restart)Set(sim,"_gkKick",h);
                if(press)Place(At("STC",1-team),8,35.2);
                if(tight)Place(At("MCL",1-team),8+distance,39,0,-5);
                Skill(h,Attr.Kicking,kicking);Skill(h,Attr.Throwing,throwing);
                string kind="";double err=0;
                sim.OnSkillSample=(_,label,value)=>{if(label=="Kicking" || label=="Throwing"){kind=label;err=value;}};
                Call("Pass",h,outlet,loft,restart);
                Expect(err>0 && !(bool)Read(h,"GkHands"),"distribution");
                return(kind,err);
            }
            var hand=Release(true);var foot=Release(false);
            Expect(hand.kind=="Throwing" && foot.kind=="Kicking" && Release(true,tight:true).kind=="Kicking","closing receiver");
            Expect(Release(true,distance:26).kind=="Kicking" && Release(true,loft:true).kind=="Kicking" &&
                   Release(false,restart:true).kind=="Kicking","foot only");
            Expect(Release(true,18,4,20).kind=="Kicking" && Release(true,4,18,20).kind=="Throwing","keeper preference");
            double handA=Release(true,throwing:4).error,handB=Release(true,throwing:18).error;
            double footA=Release(false,4).error,footB=Release(false,18).error;
            double pressed=Release(false,press:true).error;
            Expect(handA>handB && footA>footB && pressed>foot.error && Release(true,press:true)==hand,"pressure");
            Expect(Release(false,throwing:4)==foot && Release(false,press:true,restart:true)==foot,"isolated feet");
            Record("byHand",handA,handB);Record("byFoot",footA,footB);Record("footPressure",foot.error,pressed);

            (double chance,double save,double goal,double block) Strike(ChanceType type,int reflex,bool wall=false)
            {
                Start(type==ChanceType.FreeKick?80:94,34);keeper=At("GK",1-team);
                Place(keeper,104.3,34);Skill(keeper,Attr.Reflexes,reflex);
                if(wall)
                {
                    var members=(IList)Read(sim,"_wall");
                    foreach(var (slot,side) in new[]{("DCL",-1.3),("DCR",0.0),("DMC",1.3)})
                    {
                        var man=At(slot,1-team);Place(man,89.15,34+side);members.Add(man);
                    }
                }
                if(wall)
                {
                    var onLine=((double chance,double fraction))Call("WallContact",team,80.0,34.0,34.0,0.25);
                    var offLine=((double chance,double fraction))Call("WallContact",team,80.0,34.0,43.0,0.25);
                    var above=((double chance,double fraction))Call("WallContact",team,80.0,34.0,34.0,2.44);
                    Expect(onLine.chance>above.chance && offLine.chance==0,"wall geometry");
                }
                Set(sim,"_lastGoalTm",-1000.0);double q=-1;bool trajectory=false;
                sim.OnShotEstimate=(_,_,_,value,_,_)=>q=value;
                sim.OnTargetTrajectory=(y,z,v,_)=>trajectory=Math.Abs(y)<=3.66 && z>0 && z<=2.44 &&
                    (type==ChanceType.Penalty?v>=22 && v<=26:type==ChanceType.FreeKick?v>=20 && v<=26:v>=12 && v<=16);
                Call("Shoot",h,type,null!); ResolveTestShot(sim);string result=Read(ball,"Outcome").ToString()!;
                bool saved=result=="Saved",goal=result=="Goal",blocked=result=="Blocked";
                Expect(q>0 && trajectory==(saved || goal) && sim.TargetStats(team).missing==0,"trajectory "+type);
                var m=sim.Report.Events.Last(e=>e.Measurement!=null).Measurement;
                int keeperId=((PlayerMatch)Read(keeper,"Rec")).PlayerId;
                if(saved)
                {
                    double down=F(keeper,"DownUntil");
                    Set(keeper,"DownUntil",0.0); // Müdahaleden sonraki yere düşme, temas anındaki erişimi sınırlamaz.
                    double reach=(double)Call("KeeperReach",keeper,m.Arrival-m.Intent.KickedAt,m.ContactZ,m.ContactY);
                    Set(keeper,"DownUntil",down);
                    Expect(m.ContactPlayerId==keeperId && Math.Abs(m.ContactY-F(keeper,"Y"))<=reach+1e-6,"reachable "+type);
                }
                if(type==ChanceType.FreeKick && blocked && m.ContactPlayerId!=keeperId)
                    Expect(wall && Math.Abs(X(m.ContactX)-89.15)<=0.401 && m.ContactZ>0,"wall point");
                return(q,saved?1:0,goal?1:0,blocked && m.ContactPlayerId!=keeperId?1:0);
            }
            foreach(var kind in new[]{ChanceType.Penalty,ChanceType.FreeKick,ChanceType.Corner})
            {
                var slower=Strike(kind,4);var quicker=Strike(kind,18);
                Expect(quicker.chance<slower.chance,"reflex "+kind);
                Record("goalChance"+kind,slower.chance,quicker.chance);
                Record("saves"+kind,slower.save,quicker.save);
                Record("goals"+kind,slower.goal,quicker.goal);
            }
            var unopposed=Strike(ChanceType.FreeKick,12);var opposed=Strike(ChanceType.FreeKick,12,true);
            Expect(unopposed.block==0 && opposed.chance<=unopposed.chance,"free kick wall");
            Record("wall",unopposed.block,opposed.block);Record("wallChance",unopposed.chance,opposed.chance);

            // Gerçek uçuş çözümü, kaleciye ikinci bir saha oyuncusu müdahalesi vermemeli.
            void Resolve(bool cross,bool down)
            {
                Start(81,12);keeper=At("GK",1-team);
                double end=down?102.6:101;
                if(down)Set(keeper,"DownUntil",21.0);
                Set(ball,"Holder",null!);Set(ball,"Passer",h);Set(ball,"Receiver",null!);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"IsCross",cross);Set(ball,"Lofted",cross);Set(ball,"LastTeam",team);
                Set(ball,"FT0",18.0);Set(ball,"FT1",20.0);Set(ball,"FX0",X(81));Set(ball,"FY0",Y(12));
                Set(ball,"X",X(end));Set(ball,"Y",Y(34));Set(ball,"FX1",X(end));Set(ball,"FY1",Y(34));
                Set(sim,"_segU",1.0);Set(sim,"_segX0",X(end-1));Set(sim,"_segY0",Y(34));
                Set(sim,"_flightPending",true);
                Call("FlightResolve");
                Expect(Read(ball,"State").ToString()=="Loose" && (int)Read(ball,"LastTeam")==team,"interception fallback");
                if(down){Call("TryLoosePickup");Expect(Read(ball,"State").ToString()=="Loose","pickup fallback");}
            }
            Resolve(true,false);Resolve(true,true);Resolve(false,true);
            Start(102.5,34);keeper=At("GK",1-team);Set(keeper,"DownUntil",21.0);Call("Tackles");
            Expect(!((IList)Read(sim,"_tackleCand")).Contains(keeper),"grounded tackle");
            Record("interceptionFallback",3,0);
        }
    }
}
