using System.Collections;
using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void SharpnessEight(TextWriter output)
    {
        output.WriteLine("scene,team,seed,x,a,b,c");
        void Log(string scene,double x,double a,double b,double c=0,int team=0,int seed=0)
        {
            Expect(double.IsFinite(a+b+c),scene);
            output.WriteLine($"{scene},{team},{seed},{x:F6},{a:F8},{b:F8},{c:F8}");
        }

        // Eşit dakikada maç türü ve önceki haftanın yoğunluğu dışında her şey sabit.
        for(int start=0;start<=100;start++)
        for(int min=0;min<=125;min++)
        {
            int Gain(int t,bool friendly=false,int prior=0)=>TeamTraining.SharpnessAfterMatch(start,t,friendly,prior)-start;
            int a=Gain(min),b=Gain(min,true),c=Gain(min,false,270);
            Expect(a>=b && a>=c && b>=0 && c>=0 && start+a<=100,"duration bounds");
            Expect(a-Gain(min-1) is 0 or 1 && b-Gain(min-1,true) is 0 or 1,"minute step");
            if(start==70)Log("minutes",min,a,b,c);
        }
        Expect(TeamTraining.SharpnessAfterMatch(70,1)==70 && TeamTraining.SharpnessAfterMatch(70,19)>70,"short appearances");
        Expect(TeamTraining.SharpnessAfterMatch(70,90)==76 && TeamTraining.SharpnessAfterMatch(70,90,true)<76,"full match");



        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=182101+n;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
            MatchSim sim=null!;
            object ball=null!,h=null!;
            object[] all=Array.Empty<object>();
            object At(string slot,int? who=null)=>all.Single(p=>(int)Read(p,"Team")==(who??team) && (string)Read(p,"Slot")==slot);
            object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            double F(object who,string key)=>(double)Read(who,key);
            void Prepare(int sharp,bool pressure)
            {
                sim=new MatchSim(world);sim.Begin(a,b,seed);
                Set(sim,"_tm",20.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                void Place(object q,double x,double y)
                {
                    Set(q,"X",X(x));Set(q,"Y",Y(y));Set(q,"VX",0.0);Set(q,"VY",0.0);
                    Set(q,"Energy",95.0);Set(q,"BeatenUntil",-100.0);
                }
                foreach(var q in all)Place(q,5,5);
                h=At("MCL");Place(h,60,34);Place(At("MCR"),75,34);Place(At("GK",1-team),103,34);
                if(pressure)Place(At("MCL",1-team),60,35.2);
                ((Player)Read(h,"P")).Sharpness=sharp;
                Set(h,"FaceX",team==0?1.0:-1.0);Set(h,"FaceY",0.0);Set(h,"ReceivedAt",19.5);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",team);Set(ball,"X",X(60));Set(ball,"Y",Y(34));
                Set(ball,"FX0",X(40));Set(ball,"FY0",Y(34));Set(ball,"FX1",X(60));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",19.0);Set(ball,"FT1",20.0);
            }
            (double control,double decision,double shot,double pass,double baseSkill) Event(int sharp,bool press)
            {
                Prepare(sharp,press);
                Call("Gain",h,false,0.0);
                double decision=F(h,"NextDecision")-20;
                Call("FirstContact",h);
                double touch=F(h,"ControlUntil")-20;
                double shot=(double)Call("ShotSkill",h,ChanceType.BoxShot,0.0,false);
                double baseSkill=(double)Call("Eff",h,15.0);
                double err=0;
                sim.OnSkillSample=(_,tag,v)=>{if(tag=="Technique")err=v;};
                Call("Pass",h,At("MCR"),false,false);
                return(touch,decision,shot,err,baseSkill);
            }
            var ready=Event(100,true);var low=Event(20,true);var mid=Event(60,true);
            var open=Event(100,false);var rusty=Event(20,false);
            Expect(ready.control<mid.control && mid.control<low.control,"first touch");
            Expect(ready.decision<mid.decision && mid.decision<low.decision &&
                low.decision-ready.decision>rusty.decision-open.decision,"decision time");
            Expect(low.shot<mid.shot && mid.shot<ready.shot && low.shot/ready.shot<rusty.shot/open.shot,"shot");
            Expect(low.pass>ready.pass && ready.pass>0 && ready.baseSkill==low.baseSkill,"pass and general skill");
            Log("touch",20,low.control,mid.control,ready.control,team,seed);
            Log("decision",20,low.decision,mid.decision,ready.decision,team,seed);
            Log("shot",20,low.shot,mid.shot,ready.shot,team,seed);
            Log("passSpread",20,low.pass,mid.pass,ready.pass,team,seed);
            Log("energy",20,MatchRatings.SharpnessTire(20),MatchRatings.SharpnessTire(60),MatchRatings.SharpnessTire(100),team,seed);
            (double reach,double early,double delay,bool beyond) Timing(int sharp,double margin)
            {
                Prepare(sharp,true);
                var d=At("MCL",1-team);
                ((Player)Read(d,"P")).Sharpness=sharp;
                double reach=(double)Call("TackleReach",h,d,false,false);
                Expect((double)Call("TackleReach",h,d,false,true)==2.0,"blocking");
                var runner=At("STC");
                ((Player)Read(runner,"P")).Sharpness=sharp;
                Call("PossessionChanged",1-team);
                Set(At("DCL",1-team),"X",X(75));Set(runner,"X",X(75+margin));
                Call("MarkOffside",h,runner);
                return(reach,F(runner,"RunErr"),F(runner,"RunDelay"),Read(sim,"_offP")==runner);
            }
            var late=Timing(20,0.6);var alert=Timing(100,0.6);
            Expect(late.reach<alert.reach && alert.reach==2,"duel timing");
            Expect(late.early>=alert.early && late.delay>=alert.delay && late.delay*late.early==0,"release timing");
            Expect(late.beyond && alert.beyond && !Timing(20,-0.6).beyond && !Timing(100,-0.6).beyond,"offside line");
            Log("duelReach",20,late.reach,alert.reach,0,team,seed);
            Log("early",20,late.early,alert.early,0,team,seed);
            Log("late",20,late.delay,alert.delay,0,team,seed);
            (double near,double far,double reaction,double exit) Keeper(int sharp)
            {
                Prepare(100,false);
                var gk=At("GK",1-team);
                ((Player)Read(gk,"P")).Sharpness=sharp;
                return((double)Call("KeeperReach",gk,0.45,0.8,Y(36)),
                    (double)Call("KeeperReach",gk,2.0,0.8,Y(36)),
                    (double)Call("KeeperTimingDelay",gk,false),(double)Call("KeeperTimingDelay",gk,true));
            }
            var k0=Keeper(20);var k1=Keeper(60);var k2=Keeper(100);
            Expect(k0.near<k1.near && k1.near<k2.near && k0.far==k2.far,"keeper reach");
            Expect(k0.exit>k1.exit && k1.exit>k2.exit && k2.exit==0 && k0.exit>k0.reaction,"keeper exits");
            Log("gkReach",0.45,k0.near,k1.near,k2.near,team,seed);
            Log("gkReaction",0,k0.reaction,k1.reaction,k2.reaction,team,seed);
            Log("gkExit",0,k0.exit,k1.exit,k2.exit,team,seed);
        }

        {
            // Her takvim başlangıcında yedeklerin ritmi 0'a yapışmadan süreyle yükselmeli.
            for(int phase=0;phase<63;phase++)
            {
                int Repeat(int minutes)
                {
                    int rhythm=0;
                    for(int d=0;d<84;d++)
                        rhythm=d%7==6 && minutes>0 ? TeamTraining.SharpnessAfterMatch(rhythm,minutes)
                            : TeamTraining.SharpnessAfterRestDay(rhythm,phase+d,0);
                    return rhythm;
                }
                int absent=Repeat(0),shortSub=Repeat(20),sub=Repeat(30),full=Repeat(90);
                Expect(absent==0 && shortSub>0 && shortSub<sub && sub<full,"regular substitutes");
                Log("subWeeks",phase,shortSub,sub,full);
            }
            int s=90,trained=40;
            for(int d=0;d<60;d++)
            {
                s=TeamTraining.SharpnessAfterRestDay(s,d,0);
                trained=TeamTraining.SharpnessAfterRestDay(trained,d,2);
                Expect(trained<=80,"practice cap");Log("absence",d+1,s,trained);
            }
            Expect(s==60 && trained==80,"60 days");
            Expect(TeamTraining.SharpnessAfterRestDay(94,1,2)==94 && TeamTraining.SharpnessAfterRestDay(1,0,0)==0,"bounds");
            Expect(TeamTraining.SharpnessAfterRestDay(50,1,1)==52 && TeamTraining.SharpnessAfterRestDay(50,1,2)==53,"practice gain");

            var club=fixtures[0].A;
            var squad=world.PlayersOf(club).Where(x=>!x.Injured).ToArray();
            var session=new GameSession(world,occupiedSeats:1);
            var date=world.Settings.SeasonStart;
            var game=new Match {Date=date,HomeClubId=club.Id,AwayClubId=fixtures[0].B.Id,Played=true,Competition=CompetitionKind.Friendly};
            var r=new MatchReport{TotalSeconds=5400};
            r.Players.Add(new PlayerMatch{PlayerId=squad[0].Id,Started=true,OnSecond=0});
            r.Players.Add(new PlayerMatch{PlayerId=squad[1].Id,OnSecond=5380});
            r.Players.Add(new PlayerMatch{PlayerId=squad[2].Id,OnSecond=-1});
            game.Summary=MatchSummary.From(r);
            world.Friendlies.Add(game);
            try
            {
                foreach(var q in squad)q.Sharpness=70;
                typeof(GameSession).GetMethod("DailyCondition",StateFields)!.Invoke(session,new object[]{0,date.DayOfWeek});
                Expect(squad[0].Sharpness==70 && squad[1].Sharpness==70 && squad[2].Sharpness==69 && squad[3].Sharpness==69,"match day idle");
                Log("unused",0,squad[2].Sharpness,squad[3].Sharpness,squad[1].Sharpness);
                game.Played=false;
                var lu=starters[club.Id];club.Tactic.Lineup=lu;
                foreach(var q in squad)q.Sharpness=70;
                var expected=squad.Average(q=>lu.IsStarter(q.Id)?75:69);
                double projection=TeamTraining.ProjectSharpness(world,club,new[]{(0,true,0)});
                Expect(Math.Abs(projection-expected)<1e-8,$"friendly forecast {projection}/{expected}");
                Log("projection",0,expected,projection);
            }
            finally {world.Friendlies.Remove(game);}
        }


        {
            var (club,away)=fixtures[0];
            var date=world.Calendar.Today;
            var subject=world.PlayersOf(club).First(q=>!q.Injured);
            foreach(var severity in Enum.GetValues<InjurySeverity>())
            for(int sharp=0;sharp<=100;sharp++)
            for(int n=0;n<count;n++)
            {
                var q=subject.MatchCopy();q.Sharpness=sharp;
                var rng=new Random(17801+n);
                Injuries.Apply(q,Injuries.Make(severity,date,rng),rng);
                Expect(q.Sharpness>=0 && q.Sharpness<=sharp && sharp-q.Sharpness<=4,"injury cap");
                if(sharp is 15 or 100)Log("onset",sharp,q.Sharpness,(int)severity,0,0,n);
            }
            subject.Sharpness=90;subject.Age=25;
            subject.Injury=new Injury{Start=date,Severity=InjurySeverity.Serious,TotalDays=35};
            int days=0;
            while(subject.Injured && days<70)
            {
                int before=subject.Sharpness;
                Injuries.DayTick(world,club,date.AddDays(++days));
                Expect(before>=subject.Sharpness && before-subject.Sharpness<=1,"missed training");
                Log("rehab",days,subject.Sharpness,subject.Condition);
            }
            Expect(!subject.Injured && subject.BackFromInjury && subject.Sharpness<80,"return");
            var session=new GameSession(world,occupiedSeats:1);
            var returnDay=date.AddDays(days);
            int Apply(int minutes,bool hurt)
            {
                var match=new Match{HomeClubId=club.Id,AwayClubId=away.Id,Date=returnDay,Competition=CompetitionKind.Friendly};
                var report=new MatchReport{TotalSeconds=5400,Seed=907};
                report.Players.Add(new PlayerMatch{PlayerId=subject.Id,Team=0,Slot="MCL",Started=minutes==90,
                    OnSecond=minutes==0?-1:5400-minutes*60,EnergyEnd=68,Injury=hurt?InjurySeverity.Minor:null});
                int previous=subject.Sharpness;
                typeof(GameSession).GetMethod("ApplyResult",StateFields)!.Invoke(session,new object[]{match,report});
                world.Friendlies.Add(match);
                returnDay=returnDay.AddDays(7);
                return subject.Sharpness-previous;
            }
            int start=subject.Sharpness;
            Expect(Apply(0,false)==0 && subject.BackFromInjury,"bench return");
            int first=Apply(90,false);
            Expect(subject.BackFromInjury && first>0 && first<TeamTraining.SharpnessAfterMatch(start,90,true)-start,"first game");
            int next=Apply(90,false);
            Expect(next>first && !subject.BackFromInjury,"return gain and adaptation");Log("return",start,first,next,days);
            subject.Sharpness=15;
            Expect(Apply(90,true)<=0 && subject.Sharpness<=15,"injured during match");
            subject.Injury=null;
        }



        // Yedi günlük ekran tahmini ve gerçek sonuç / gün sonu akışı aynı takvimle karşılaştırılır.
        {
            var (club,away)=fixtures[2];
            var session=new GameSession(world,occupiedSeats:1);
            var lineup=starters[club.Id];
            club.Tactic.Lineup=lineup;
            int day0=Enumerable.Range(0,360).First(first=>Enumerable.Range(first,7).All(d=>!session.IsMatchDay(club.Id,d)));
            var schedule=Enumerable.Range(day0,7).Select(d=>(dayIndex:d,matchDay:(d-day0)%3==0,practice:0)).ToArray();
            var squad=world.PlayersOf(club).Where(q=>!q.Injured).ToArray();
            foreach(var q in squad)q.Sharpness=70;
            var games=new Dictionary<int,Match>();
            foreach(var (day,md,_) in schedule)
            {
                club.Training.Set(day,TrainingSession.Rest,TrainingSession.Rest);
                if(!md)continue;
                var match=new Match{Date=world.Settings.SeasonStart.AddDays(day),Competition=CompetitionKind.Friendly,
                    HomeClubId=club.Id,AwayClubId=away.Id};
                games.Add(day,match);world.Friendlies.Add(match);
            }
            double predicted=TeamTraining.ProjectSharpness(world,club,schedule);
            foreach(var (day,md,_) in schedule)
            {
                if(md)
                {
                    var report=new MatchReport{TotalSeconds=5400,Seed=908+day};
                    foreach(var entry in lineup.Slots)
                    {
                        bool start=lineup.IsStarter(entry.Key);
                        report.Players.Add(new PlayerMatch{PlayerId=entry.Key,Slot=entry.Value,Started=start,Team=0,OnSecond=start?0:-1,EnergyEnd=68});
                    }
                    typeof(GameSession).GetMethod("ApplyResult",StateFields)!.Invoke(session,new object[]{games[day],report});
                }
                typeof(GameSession).GetMethod("DailyCondition",StateFields)!.Invoke(session,new object[]{day,world.Settings.SeasonStart.AddDays(day).DayOfWeek});
                Log("week",day,TeamTraining.SquadSharpness(world,club),predicted,squad.First(q=>lineup.IsStarter(q.Id)).Sharpness);
            }
            double actual=TeamTraining.SquadSharpness(world,club);
            Expect(Math.Abs(predicted-actual)<1e-8,$"weekly forecast {predicted}/{actual}");
            foreach(var match in games.Values)world.Friendlies.Remove(match);
        }
    }
}
