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
    public void DevelopmentThirteen(TextWriter output)
    {
        output.WriteLine("scene,seed,case,a,b,c,d");
        void Log(string scene,int seed,string row,double a,double b,double c=0,double d=0)
        {
            Expect(double.IsFinite(a+b+c+d),scene);
            output.WriteLine(FormattableString.Invariant($"{scene},{seed},{row},{a:F9},{b:F9},{c:F9},{d:F9}"));
        }
        bool Near(double a,double b)=>Math.Abs(a-b)<1e-9;
        var w=new World();
        w.Settings.Seed=1959;
        var first=w.Settings.SeasonStart.Date;
        w.Calendar.Today=first.AddDays(90);
        var team=new Club{Id=11,InSuperLig=true};var opp=new Club{Id=12};var former=new Club{Id=13};
        w.AddClub(team);w.AddClub(opp);w.AddClub(former);
        Player Make(int id,Position pos=Position.CM,int age=19)
        {
            var x=new Player{Id=id,Age=age,Position=pos,ClubId=team.Id,Potential=90};
            foreach(var a in Development.WaveAttrs(x))x.Attributes[a]=68;
            x.Hidden[HiddenAttr.Professionalism]=50;x.Hidden[HiddenAttr.Ambition]=50;
            w.AddPlayer(x);team.PlayerIds.Add(x.Id);
            return x;
        }
        var youth=Make(1);
        var matches=new List<MatchPlayerLine>();
        for(int j=0;j<10;j++)
        {
            var game=new Match{Date=first.AddDays(5+j*7),HomeClubId=11,AwayClubId=12,Played=true,Summary=new MatchSummary()};
            var line=new MatchPlayerLine{PlayerId=1,Team=0,Started=true};
            game.Summary.Players.Add(line);matches.Add(line);w.Fixture.Matches.Add(game);
        }
        var played=Development.PlayedByClub(w);
        double Play(int minutes,int age=19)
        {
            youth.Age=age;
            foreach(var line in matches)line.Minutes=minutes;
            return Development.PlayFactor(w,youth,played,Development.ActiveLoans(w));
        }
        double last=0;
        foreach(int age in new[]{16,18,19,20,21,22,25})
        {
            double none=Play(0,age),some=Play(27,age),full=Play(54,age),more=Play(90,age);
            Expect(none<some&&some<full&&Near(full,more)&&Near((none+full)/2,some),"time");
            Expect(age==25?Near(full-none,last):full-none>last,"age "+age);
            Log("age",age,"minutes",none,some,full,more);last=full-none;
        }
        youth.StatsFor((int)CompetitionKind.SuperLig).Minutes=900;
        youth.StatsFor((int)CompetitionKind.Friendly).Minutes=900;
        youth.JoinedOn=first.AddDays(40);
        var prior=new Match{Played=true,Date=first.AddDays(1),HomeClubId=13,AwayClubId=12,Summary=new MatchSummary()};
        prior.Summary.Players.Add(new MatchPlayerLine{PlayerId=1,Minutes=90});w.Fixture.Matches.Add(prior);
        var friendly=new Match{Played=true,Date=first.AddDays(42),HomeClubId=11,AwayClubId=12,Summary=prior.Summary,Competition=CompetitionKind.Friendly};
        w.Friendlies.Add(friendly);
        double transferred=Play(0);
        var loan=new PlayerLoan{PlayerId=1,ToClubId=11,FromClubId=13,Status=LoanStatus.Active,Starts=first.AddDays(40)};
        w.Loans.Add(loan);youth.JoinedOn=null;
        double idleLoan=Play(0),regularLoan=Play(54);
        Expect(Near(transferred,.835)&&Near(transferred,idleLoan)&&Near(regularLoan,1.11),"tracked loan");
        loan.Starts=first.AddDays(68);Expect(Near(Play(0),.967),"one game");
        loan.Starts=first.AddDays(76);Expect(Near(Play(0),1),"no matches");
        team.InSuperLig=false;
        loan.MonthsUnused=3;Expect(Near(Play(0),idleLoan),"no loan minutes");
        loan.MonthsPlayed=3;Expect(Near(Play(0),(idleLoan+regularLoan)/2),"simulated months");
        Log("loans",0,"same-window",transferred,idleLoan,regularLoan,Play(0));
        w.Loans.Clear();team.InSuperLig=true;youth.StatsFor((int)CompetitionKind.SuperLig).Minutes=0;
        opp.PoolOnly=true;opp.PoolBest11=youth.Ovr;
        double appropriate=Play(30);opp.PoolBest11=youth.Ovr-18;double easy=Play(30);
        opp.PoolBest11=youth.Ovr+22;double hard=Play(30);
        Expect(easy<appropriate&&hard<appropriate&&hard>Play(0),"opposition");
        Log("level",0,"30min",easy,appropriate,hard,youth.Ovr);
        double Growth(int prof,int ambition)
        {
            youth.Hidden[HiddenAttr.Professionalism]=prof;youth.Hidden[HiddenAttr.Ambition]=ambition;
            return Development.GrowShare(w,youth,played,Development.ActiveLoans(w));
        }
        double p1=Growth(10,50),p2=Growth(95,50),a1=Growth(50,10),a2=Growth(50,95);
        Expect(p1<a1&&a1<a2&&a2<p2,"professionalism and ambition");
        Log("personality",0,"annual",p1,p2,a1,a2);
        Player trainee=Make(50);
        int orig=trainee.Ovr;
        trainee.FocusAttr=Attr.Passing;trainee.Potential=orig;trainee.FocusProgress=98;
        int initial=trainee.Attributes[Attr.Passing];
        for(int i=0;i<365;i++)IndividualTraining.FocusDayTick(trainee,false);
        Expect(trainee.Attributes[Attr.Passing]==initial&&Near(trainee.FocusProgress,98)&&IndividualTraining.FocusDailyRate(trainee)==0,"no hidden bank");
        trainee.Potential=orig+1;
        for(int i=0;i<700;i++)IndividualTraining.FocusDayTick(trainee,false);
        Expect(trainee.Ovr==orig+1&&trainee.Attributes[Attr.Passing]>initial,"room");
        int priorValue=trainee.Attributes[Attr.Passing];trainee.Potential=orig-2;
        for(int i=0;i<150;i++)IndividualTraining.FocusDayTick(trainee,false);
        Expect(trainee.Ovr==orig+1&&trainee.Attributes[Attr.Passing]==priorValue,"legacy over");
        Log("focus",0,"limit",orig,trainee.Ovr,initial,priorValue);
        trainee.Potential=null;trainee.FocusProgress=99;
        IndividualTraining.FocusDayTick(trainee,false);
        Expect(trainee.Attributes[Attr.Passing]==priorValue+1,"unknown potential");

        var capGroup=Enumerable.Range(100,Math.Max(32,count)).Select(i=>Make(i,i%2==0?Position.GK:Position.CM,17+i%14)).ToArray();
        foreach(var x in capGroup)x.Potential=x.Ovr+x.Id%3;
        var record=capGroup.ToDictionary(x=>x.Id,x=>new List<int[]>{x.Attributes.ToArray()});
        int checks=0;
        for(int i=0;i<48;i++)
        {
            w.Calendar.Today=first.AddMonths(i);
            w.Calendar.Season=1+i/12;
            if(i>0&&i%12==0)foreach(var x in capGroup)x.Age++;
            Development.MonthlyStep(w);
            foreach(var x in capGroup)
            {
                Expect(x.Ovr<=x.Potential,$"monthly ceiling {x.Id} at {i} {x.Ovr}>{x.Potential}");
                checks++;record[x.Id].Add(x.Attributes.ToArray());
            }
        }
        foreach(var x in capGroup)
        {
            var series=Development.History(w,x).values;
            var expected=record[x.Id].TakeLast(series.Length).ToArray();
            for(int j=0;j<series.Length;j++)
                Expect(series[j].SequenceEqual(expected[j]),$"history {x.Id} at {j}");
        }
        Log("monthly",48,"cap",checks,capGroup.Length,capGroup.Count(x=>x.Ovr==x.Potential),capGroup.Max(x=>x.Ovr-x.Potential!.Value));
        var club=fixtures[0].A;
        var original=world.GetHumanClub(0);
        if(original!=null){original.IsHuman=false;original.Seat=-1;}
        int originalSeat=club.Seat;club.Seat=0;
        var session=new GameSession(world,occupiedSeats:1);
        var reserves=world.PlayersOf(club).Where(x=>!x.Injured).Take(4).ToArray();
        var active=reserves[0];var resting=reserves[1];var hurt=reserves[2];var called=reserves[3];
        bool human=club.IsHuman;club.IsHuman=true;
        foreach(var q in reserves)
        {
            world.MoveToYouth(q,club);q.Condition=64;q.Sharpness=42;q.RestUntilDay=-1;
            q.FocusAttr=null;q.LearningPosition=null;q.BackFromInjury=false;
        }
        int practiceDay=Enumerable.Range(1,28).First(i=>world.Settings.SeasonStart.AddDays(i).DayOfWeek==DayOfWeek.Wednesday);
        void Tick(int d)=>typeof(GameSession).GetMethod("DailyCondition",StateFields)!.Invoke(session,new object[]{d,world.Settings.SeasonStart.AddDays(d).DayOfWeek});
        resting.RestUntilDay=practiceDay+4;
        hurt.Injury=new Injury{Severity=InjurySeverity.Light,TotalDays=7,Start=world.Settings.SeasonStart};
        var appearance=new Match{Date=world.Settings.SeasonStart.AddDays(practiceDay),HomeClubId=club.Id,AwayClubId=fixtures[0].B.Id,
            Played=true,Competition=CompetitionKind.Friendly,Summary=new MatchSummary()};
        appearance.Summary.Players.Add(new MatchPlayerLine{PlayerId=called.Id,Team=0,Minutes=45});
        world.Friendlies.Add(appearance);
        int minutes=Development.SeasonMinutes(active);
        Tick(practiceDay);
        Expect(!active.Injured&&active.Condition>64&&active.Sharpness==TeamTraining.SharpnessAfterRestDay(42,practiceDay,1),"youth practice");
        Expect(resting.Sharpness==TeamTraining.SharpnessAfterRestDay(42,practiceDay,0)&&resting.Condition>64,"resting youth");
        Expect(called.Condition==64&&called.Sharpness==42&&hurt.Condition==64&&hurt.Sharpness==42,"played or injured");
        Expect(Development.SeasonMinutes(active)==minutes&&TeamTraining.YouthSessions(DayOfWeek.Saturday,true)==(TrainingSession.Rest,TrainingSession.Rest),"no fake games");
        Log("u21",practiceDay,"practice",active.Condition,active.Sharpness,resting.Condition,resting.Sharpness);
        var bytes=SaveGame.ToBytes(session,0);
        var loaded=SaveGame.FromBytes(bytes,out _);
        var promoted=loaded.World.GetPlayer(active.Id);
        var parent=loaded.World.GetClub(club.Id);
        Expect(parent.YouthPlayerIds.Contains(active.Id)&&promoted.Condition==active.Condition&&promoted.Sharpness==active.Sharpness,"U21 save");
        loaded.World.MovePlayer(promoted,parent);
        Expect(!parent.YouthPlayerIds.Contains(active.Id)&&promoted.Condition==active.Condition&&promoted.Sharpness==active.Sharpness,"promotion");
        Log("u21",practiceDay,"promotion",promoted.Condition,promoted.Sharpness,called.Condition,called.Sharpness);
        world.Friendlies.Remove(appearance);hurt.Injury=null;
        club.IsHuman=false;
        for(int d=practiceDay+1;d<=practiceDay+21;d++)Tick(d);
        Expect(active.Sharpness>42&&Development.SeasonMinutes(active)==minutes,"AI youth rhythm");
        Log("u21",21,"AI",active.Condition,active.Sharpness,Development.SeasonMinutes(active),minutes);
        club.IsHuman=human;club.Seat=originalSeat;
        if(original!=null){original.IsHuman=true;original.Seat=0;}
        // Aynı seviyedeki oyuncuları farklı yaşlardan başlat. Yaş etkilerini
        // transfer ve emeklilik seçimlerinden ayırmak için kadroyu sabit tut.
        var lab=new World();lab.Settings.Seed=33691;
        var squad=new Club{Id=501,InSuperLig=true};lab.AddClub(squad);
        var rival=new Club{Id=502,PoolOnly=true,PoolBest11=76};lab.AddClub(rival);
        int perGroup=Math.Max(32,count);
        var entries=new List<(Player q,int startAge,int role,int usage)>();
        foreach(int age in new[]{16,19,23,27,30,33})
        foreach(int role in new[]{0,1})
        foreach(int usage in new[]{0,1})
        for(int j=0;j<perGroup;j++)
        {
            var q=new Player{Id=10000+entries.Count,Age=age,Position=role==0?Position.CM:Position.GK,ClubId=501};
            foreach(var a in Development.WaveAttrs(q))q.Attributes[a]=68;
            q.Potential=age>=27?q.Ovr+3:q.Ovr+12;
            lab.AddPlayer(q);squad.PlayerIds.Add(q.Id);entries.Add((q,age,role,usage));
            var retirement=Retirement.DrawAge(lab,q);
            Expect(retirement==Retirement.DrawAge(lab,q)&&retirement>=Retirement.Range(q).lo&&retirement<=Retirement.Range(q).hi,"retirement");
        }
        double Physical(Player q)=>(q.Attributes[Attr.Acceleration]+q.Attributes[Attr.Stamina]+q.Attributes[Attr.Pace])/3d;
        double Mental(Player q)=>(q.Attributes[Attr.Anticipation]+q.Attributes[Attr.Decisions]+q.Attributes[Attr.Positioning])/3d;
        var start=lab.Settings.SeasonStart.Date;
        foreach(int year in Enumerable.Range(0,9))
        {
            if(year>0)
            {
                lab.Calendar.Season=year;
                lab.Fixture.Matches.Clear();
                for(int g=0;g<10;g++)lab.Fixture.Matches.Add(new Match{HomeClubId=501,AwayClubId=502,Played=true,Date=start.AddYears(year-1).AddDays(g)});
                foreach(var (q,age,role,use) in entries)
                {
                    q.Age=age+year-1;
                    q.StatsFor((int)CompetitionKind.SuperLig).Minutes=use*630;
                }
                for(int j=0;j<12;j++)
                {
                    lab.Calendar.Today=start.AddYears(year-1).AddMonths(j+1);
                    Development.MonthlyStep(lab);
                    Expect(entries.All(z=>z.q.Ovr<=z.q.Potential),"cohort potential");
                }
            }
            foreach(var group in entries.GroupBy(x=>(x.startAge,x.role,x.usage)))
            {
                var players=group.Select(z=>z.q).ToArray();
                var key=group.Key;
                Log("cohort",year,$"{key.startAge}-{key.role}-{key.usage}",players.Average(q=>q.Ovr),
                    players.Average(Physical),players.Average(Mental),players.Average(q=>Development.WaveAttrs(q).Average(a=>q.Attributes[a])));
            }
            if(year==4)
            {
                double Mean(int age,int role,int usage,Func<Player,double> selector)=>entries
                    .Where(v=>v.startAge==age&&v.role==role&&v.usage==usage).Average(v=>selector(v.q));
                double field=Mean(30,0,1,Physical),keeper=Mean(30,1,1,Physical);
                Expect(field<keeper&&Mean(30,0,1,Mental)>68,"physical decline and mental maturity");
                Expect(Mean(19,0,0,x=>x.Ovr)<Mean(19,0,1,x=>x.Ovr),"minutes and long term growth");
            }
        }
        Log("retire",entries.Count,"ranges",Retirement.Range(entries.First(x=>x.role==0).q).lo,Retirement.Range(entries.First(x=>x.role==0).q).hi,
            Retirement.Range(entries.First(x=>x.role==1).q).lo,Retirement.Range(entries.First(x=>x.role==1).q).hi);
    }
}
