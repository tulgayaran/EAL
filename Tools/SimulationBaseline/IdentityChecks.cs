using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Tek değişkenli karşılaştırmalar, aynı tohum ve iki hücum yönü.
    public void Identity(TextWriter output)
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

            void Cross(int technique)
            {
                Start(94,33);
                Skill(h,Attr.Technique,technique);
                Set(ball,"FX0",X(94));Set(ball,"FY0",Y(12));Set(ball,"FX1",X(94));Set(ball,"FY1",Y(34));
                Set(ball,"Lofted",true);Set(ball,"IsCross",true);Set(ball,"Chance",ChanceType.Header);
                Set(ball,"Passer",At("GK"));Set(ball,"Assist",At("GK"));Set(ball,"Receiver",h);
                Set(ball,"FT0",18.0);Set(ball,"FT1",20.0);
            }
            (double pick,double q,double shot) Volley(int skill)
            {
                Cross(skill);
                Expect((bool)Call("VolleyWindow",h),"reachable cross");
                double pick=(double)Call("VolleyChoice",h);
                double q=(double)Call("ShotSkill",h,ChanceType.BoxShot,0.0,false);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));Set(ball,"Holder",null!);
                double shot=0;
                sim.OnShotEstimate=(_,_,_,prob,_,_)=>shot=prob;
                Call("UpdateBall");Call("FlightResolve");ResolveTestShot(sim);
                if(shot>0)Expect((int)Read(Read(At("GK"),"Rec"),"ChancesCreated")==1,"single chance");
                return (pick,q,shot);
            }
            var vl=Volley(4);var vh=Volley(18);
            Expect(vh.pick>vl.pick && vh.q>vl.q && (vl.shot==0||vh.shot>vl.shot),"volley");
            Record("volleyDecision",vl.pick,vh.pick);Record("volleySkill",vl.q,vh.q);Record("volleyShot",vl.shot,vh.shot);
            Cross(18);Set(ball,"Chance",ChanceType.Corner);Expect(!(bool)Call("VolleyWindow",h),"corner");
            Set(ball,"Chance",ChanceType.Header);Place(h,94,30);Expect(!(bool)Call("VolleyWindow",h),"high");
            Place(h,96,33);Expect(!(bool)Call("VolleyWindow",h),"out of reach");
            Place(h,94,33);Set(ball,"Lofted",false);Expect(!(bool)Call("VolleyWindow",h),"ground");
            Record("volleyExclusions",4);

            Start(51,34);
            object rival=At("MCL",1-team);
            double Shield(int balance,double x,double y)
            {
                Skill(h,Attr.Balance,balance);Place(rival,x,y);
                return (double)Call("ShieldCarry",h,rival,0.0);
            }
            var back=(Shield(4,50,34),Shield(18,50,34));var side=(Shield(4,51,35),Shield(18,51,35));
            Expect(back.Item2-back.Item1>side.Item2-side.Item1 && side.Item2>side.Item1,"shield");
            Expect(Shield(4,52,34)==Shield(18,52,34)&&Shield(4,49,34)==Shield(18,49,34),"front or too far");
            Record("back",back.Item1,back.Item2);Record("shoulder",side.Item1,side.Item2);
            Place(rival,51,35);
            double Stumble(int balance,object loser,object winner)
            {
                Skill(loser,Attr.Balance,balance);return (double)Call("StumbleTime",loser,winner,1.5);
            }
            foreach(bool attack in new[]{true,false})
            {
                var loser=attack?h:rival;var winner=attack?rival:h;
                double lo=Stumble(4,loser,winner),hi=Stumble(18,loser,winner);
                Expect(lo>1.5 && hi<1.5 && hi>1.0,"contact recovery");
                Record(attack?"carrierRecovery":"defenderRecovery",lo,hi);
            }

            Start(48,35);
            foreach(var q in all)Skill(q,Attr.Leadership,5);
            var keeper=At("GK");Skill(keeper,Attr.Leadership,9);Skill(h,Attr.Leadership,10);
            Expect(Call("FieldLeader",own)==h,"first leader");
            double org=(double)Call("Organisation",own),loss=(double)Call("ConcessionMood",keeper,h);
            double personal=(double)Call("ConcessionMood",h,h);
            Skill(h,Attr.Leadership,18);
            double led=(double)Call("Organisation",own),help=(double)Call("ConcessionMood",keeper,h);
            Expect(led>org && loss<help && help<0 && personal==(double)Call("ConcessionMood",h,h),"support");
            Record("lineOrganisation",org,led);Record("concession",loss,help);
            h.GetType().GetProperty("OnPitch")!.SetValue(h,false);
            Expect(Call("FieldLeader",own)==keeper && (double)Call("Organisation",own)<led,"new leader");
            Skill(h,Attr.Leadership,1);
            Expect(Call("FieldLeader",own)==keeper,"off pitch");
            Record("succession",1);

            Start(60,30);keeper=At("GK");
            double Sweep(int ecc,double arrival,double mate=5,double error=0)
            {
                Skill(keeper,Attr.Eccentricity,ecc);
                return (double)Call("SweepChance",keeper,arrival,mate,2.0,error,0.65);
            }
            double safe=Sweep(4,0.8);
            Expect(safe==Sweep(18,0.8) && safe>0,"routine sweep");
            Expect(Sweep(4,2.1)==0 && Sweep(18,2.1)>0,"speculative sweep");
            Expect(Sweep(18,2.8,5,0.99)==0 && Sweep(18,1.9,1.7)==0,"no chase");
            Record("sweepClose",Sweep(4,1.75),Sweep(18,1.75));
            Record("sweepRisk",Sweep(4,2.1),Sweep(18,2.1));Record("sweepClear",safe,Sweep(18,0.8));

            Start(62,34);keeper=At("GK");var central=At("DCL");
            Place(keeper,3,34);Place(central,15,29);
            double[] KeeperScores(Attr key,int v)
            {
                Skill(keeper,key,v);
                var values=MatchRatings.Compute((Player)Read(keeper,"P"),(Attributes)Read(keeper,"A"));
                Set(keeper,"Comp",values);
                return values;
            }
            double Guide(int v)
            {
                KeeperScores(Attr.Communication,v);
                return (double)Call("KeeperGuidance",central);
            }
            var first=KeeperScores(Attr.Communication,4);
            var second=KeeperScores(Attr.Communication,18);
            Expect(first[(int)Comp.GkAerial]==second[(int)Comp.GkAerial] && first[(int)Comp.GkStop]==second[(int)Comp.GkStop],"communication isolation");
            double lowGuide=Guide(4),highGuide=Guide(18);
            Expect(highGuide>lowGuide,"nearby line");Record("lineErrorCorrection",0.1*lowGuide,0.1*highGuide);
            Place(central,52,29);Expect(Guide(4)==Guide(18),"distant");
            Place(central,15,29);Set(keeper,"DownUntil",23.0);Expect(Guide(18)==0,"down");
            Set(keeper,"DownUntil",0.0);keeper.GetType().GetProperty("OnPitch")!.SetValue(keeper,false);
            Expect(Guide(18)==0,"absent");
            Record("keeperCommunicationAerial",first[(int)Comp.GkAerial],second[(int)Comp.GkAerial]);

            Start(94,34);keeper=At("GK",1-team);Skill(keeper,Attr.Handling,12);
            double Catch(int punch,int crowd)
            {
                KeeperScores(Attr.Punching,punch);
                return (double)Call("CatchChoice",keeper,crowd);
            }
            first=KeeperScores(Attr.Punching,4);second=KeeperScores(Attr.Punching,18);
            Expect(first[(int)Comp.GkAerial]==second[(int)Comp.GkAerial] && first[(int)Comp.GkStop]==second[(int)Comp.GkStop],"punch isolation");
            double cleanA=Catch(4,0),cleanB=Catch(18,0),busyA=Catch(4,2),busyB=Catch(18,2);
            Expect(cleanA>cleanB && cleanA>busyA && cleanB>busyB && busyA-busyB>cleanA-cleanB,"punch choice");
            Record("catchOpen",cleanA,cleanB);Record("catchCrowd",busyA,busyB);
            int Claim(int tendency)
            {
                Cross(12);Place(h,100,34);keeper=At("GK",1-team);Place(keeper,101,34);
                Skill(keeper,Attr.Handling,12);KeeperScores(Attr.Punching,tendency);
                Set(ball,"X",X(100));Set(ball,"Y",Y(34));Set(ball,"Holder",null!);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                if(!(bool)Call("KeeperClaim",keeper))return 0;
                return Read(ball,"State").ToString()=="Held"?1:2;
            }
            int punchA=Claim(4),punchB=Claim(18);
            Expect((punchA==0)==(punchB==0) && punchA<=punchB,"claim success unchanged");
            Record("punchEvent",punchA,punchB);

            Start(38,34);keeper=At("GK");central=At("DCL");Set(sim,"_tm",540.0);
            Set(central,"LastTouch",0.0);Set(central,"Pressing",false);Set(central,"Chase",false);
            double Quiet(int c)
            {
                Skill(central,Attr.Concentration,c);return (double)Call("FocusTarget",central,0);
            }
            double sleepy=Quiet(4),alert=Quiet(18);Expect(sleepy>alert && alert>0,"idle");
            Set(central,"Pressing",true);Expect(Quiet(4)==0,"pressing");
            Set(central,"Pressing",false);Set(central,"DuelUntil",541.0);Expect(Quiet(4)==0,"duel");
            Record("quiet",sleepy,alert);
            double Lag(int c,double focus)
            {
                Skill(central,Attr.Concentration,c);Set(central,"Distract",focus);
                return (double)Call("FocusDelay",central);
            }
            Expect(Lag(4,0)==Lag(18,0) && Lag(4,0.7)>Lag(18,0.7),"tracking delay");
            Record("trackingSeconds",Lag(4,0.7),Lag(18,0.7));
            double Reach(int c)
            {
                Skill(keeper,Attr.Concentration,c);Set(keeper,"Distract",0.7);
                return (double)Call("KeeperReach",keeper,0.41,1.0,Y(34));
            }
            Expect(Reach(18)>Reach(4),"concentration reach");Record("alertReach",Reach(4),Reach(18));

            // MatchCopy klonunu değiştir. Sonraki denemede aynı veriyle başla.
            void Trait(object actor,HiddenAttr key,int level)
            {
                var copy=((Player)Read(actor,"P")).MatchCopy();
                copy.Hidden[key]=5*level;Set(actor,"P",copy);
            }
            Start(94,34);
            double Pressure(int v,bool penalty=false)
            {
                Trait(h,HiddenAttr.Pressure,v);return (double)Call("Occasion",h,penalty);
            }
            double Importance(int v)
            {
                Trait(h,HiddenAttr.ImportantMatches,v);return (double)Call("Occasion",h,false);
            }
            Expect(Pressure(4)==0 && Pressure(18)==0 && Importance(4)==Importance(18),"routine league");
            Expect(Pressure(18,true)>Pressure(4,true),"penalty stakes");
            Set(sim,"_tm",sim.Report.TotalSeconds-90.0);
            Record("latePressure",Pressure(4),Pressure(18));
            Place(At("MCL",1-team),94.8,34);
            double PassRisk(int v)
            {
                Trait(h,HiddenAttr.Pressure,v);return (double)Call("DeliveryError",h);
            }
            Expect(PassRisk(4)>PassRisk(18),"tight pressured pass");
            Record("latePassError",PassRisk(4),PassRisk(18));
            sim.Report.HomeGoals=3;Expect(Pressure(4)==Pressure(18),"decided");
            Set(sim,"_ko",new KnockoutRule{SecondLeg=true,AwayCarry=3});
            Expect(Pressure(4)<Pressure(18),"aggregate");
            Expect(Importance(4)<Importance(18),"knockout");Record("aggregate",Importance(4),Importance(18));
            Set(sim,"_tm",20.0);
            Expect(Pressure(4)==Pressure(18) && Importance(4)<Importance(18),"early knockout");
            var missing=((Player)Read(h,"P")).MatchCopy();missing.Hidden=new HiddenAttributes();Set(h,"P",missing);
            Expect((double)Call("Occasion",h,true)==0,"missing neutral");
            (double q,double x) Spot(int v)
            {
                Start(94,34);Trait(h,HiddenAttr.Pressure,v);
                double q=0,x=0;sim.OnShotEstimate=(_,_,quality,prob,_,_)=>{x=quality;q=prob;};
                Call("Shoot",h,ChanceType.Penalty,null!); ResolveTestShot(sim);return (q,x);
            }
            var spotA=Spot(4);var spotB=Spot(18);
            Expect(spotA.x==spotB.x && spotB.q>spotA.q,"penalty execution");
            Record("spotQuality",spotA.x,spotB.x);Record("spotChance",spotA.q,spotB.q);

            Start(62,34);rival=At("MCL",1-team);Place(rival,61,34);
            double Anger(int v)
            {
                Trait(rival,HiddenAttr.Temperament,v);return (double)Call("AngerSensitivity",rival);
            }
            double ContactRisk(HiddenAttr key,int v,bool rear)
            {
                Trait(rival,key,v);return (double)Call("FoulChance",h,rival,rear,false,false);
            }
            Expect(Anger(4)>Anger(18),"temperament");Record("anger",Anger(4),Anger(18));
            double sportA=ContactRisk(HiddenAttr.Sportsmanship,4,true),sportB=ContactRisk(HiddenAttr.Sportsmanship,18,true);
            Expect(sportA>sportB && ContactRisk(HiddenAttr.Sportsmanship,4,false)==ContactRisk(HiddenAttr.Sportsmanship,18,false),"fair challenge");
            Record("chaseFoul",sportA,sportB);
            double dirtA=ContactRisk(HiddenAttr.Dirtiness,4,false),dirtB=ContactRisk(HiddenAttr.Dirtiness,18,false);
            Expect(dirtA<dirtB,"dirty");Record("dirty",dirtA,dirtB);

            double Response(HiddenAttr key,int v)
            {
                Start(41,36);Skill(h,Attr.Determination,12);
                Trait(h,HiddenAttr.Professionalism,10);Trait(h,HiddenAttr.Ambition,10);Trait(h,key,v);
                Set(h,"Mood",0.0);Set(h,"MoodBase",0.0);Set(h,"Sens",1.0);
                Set(own,"BerateAt",21.0);Set(own,"BerateK",1.0);Set(sim,"_moodTick",0.0);
                Call("MoodTick");Expect(F(h,"Mood")==0,"premature shout reaction");
                Set(sim,"_tm",26.0);Call("MoodTick");return F(h,"Mood");
            }
            foreach(var key in new[]{HiddenAttr.Professionalism,HiddenAttr.Ambition})
            {
                double lo=Response(key,4),hi=Response(key,18);
                Expect(hi>lo,"feedback "+key);Record("feedback"+key,lo,hi);
            }
            foreach(var key in new[]{HiddenAttr.Loyalty,HiddenAttr.Adaptability,HiddenAttr.Controversy,HiddenAttr.Versatility})
            {
                double lo=Response(key,4),hi=Response(key,18);
                Expect(lo==hi,"neutral "+key);Record("neutral"+key,lo,hi);
            }
            var playerCopy=((Player)Read(h,"P")).MatchCopy();playerCopy.FocusAttr=Attr.FirstTouch;
                // Bu kopya gelişim hızını ölçüyor. Potansiyel sınırı ayrı sınanıyor.
                playerCopy.Potential=99;
            playerCopy.Hidden[HiddenAttr.Versatility]=20;playerCopy.Hidden[HiddenAttr.Professionalism]=20;
            double learn=IndividualTraining.DailyRate(playerCopy),train=IndividualTraining.FocusDailyRate(playerCopy);
            playerCopy.Hidden[HiddenAttr.Versatility]=90;playerCopy.Hidden[HiddenAttr.Professionalism]=90;
            Expect(IndividualTraining.DailyRate(playerCopy)>learn && IndividualTraining.FocusDailyRate(playerCopy)>train,"existing training");
            Record("roleLearning",learn,IndividualTraining.DailyRate(playerCopy));Record("training",train,IndividualTraining.FocusDailyRate(playerCopy));
            Trait(h,HiddenAttr.InjuryProneness,4);double weight=(double)Call("InjuryWeight",h);
            Trait(h,HiddenAttr.InjuryProneness,18);double risk=(double)Call("InjuryWeight",h);
            Expect(risk>weight,"injury selection");Record("injuryWeight",weight,risk);
            double Variation(int level)
            {
                var squad=team==0?a:b;
                var athlete=squad.Players.Single(x=>x.Id==((Player)Read(h,"P")).Id);
                int original=athlete.Hidden[HiddenAttr.Consistency];
                try { athlete.Hidden[HiddenAttr.Consistency]=level*5;Start(62,34);return Math.Abs(F(h,"Noise")-1); }
                finally { athlete.Hidden[HiddenAttr.Consistency]=original; }
            }
            double errA=Variation(4),errB=Variation(18);
            Expect(errB<=errA,"consistency");Record("dayVariation",errA,errB);

            Expect((string)Call("MoodText",-0.00499)=="+0.00" && (string)Call("MoodText",0.0)=="+0.00"
                && (string)Call("MoodText",-0.005)=="-0.01" && (string)Call("MoodText",0.005)=="+0.01","signed zero");
            Record("signedZero",1);
        }
    }
}
