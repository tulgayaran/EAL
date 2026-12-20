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
    public void TrainingTwelve(TextWriter output)
    {
        output.WriteLine("scene,seed,case,a,b,c,d");
        CheckPossessionClock(output);
        void Log(string scene,int seed,string row,double a,double b,double c=0,double d=0)
        {
            Expect(double.IsFinite(a+b+c+d),scene);
            output.WriteLine(FormattableString.Invariant($"{scene},{seed},{row},{a:F9},{b:F9},{c:F9},{d:F9}"));
        }
        bool Near(double a,double b)=>Math.Abs(a-b)<1e-9;
        world.MatchSalt=world.Settings.Seed;
        var (home,away)=fixtures[0];
        MatchSim engine=null!;
        void Start(int seed,Action<MatchTeamInput,MatchTeamInput>? edit=null)
        {
            var a=Team(home);var b=Team(away);edit?.Invoke(a,b);
            engine=new MatchSim(world);engine.Begin(a,b,seed);
        }
        object At(int team=0,string slot="MCR")=>((IEnumerable)Read(engine,"_all")).Cast<object>()
            .Single(x=>(int)Read(x,"Team")==team && (string)Read(x,"Slot")==slot);
        object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(engine,args)!;
        double V(object p,string key)=>(double)Read(p,key);
        var max=new TrainingEffect{Attacking=1,Defending=1,Possession=1,Technical=1,Physical=1};
        var cap=new MatchPreparation(max,1,false,null);
        Expect(Near(cap.Run,.12)&&Near(cap.Shape,.12)&&Near(cap.Pass,.04)&&Near(cap.Control,.06),"caps");
        Expect(Near(cap.Rush,.08)&&Near(cap.Support,.08)&&Near(cap.Energy,.05),"caps2");
        Log("caps",0,"shape",cap.Run,cap.Shape,cap.Support,cap.Rush);
        Log("caps",0,"execution",cap.Pass,cap.Control,cap.Energy);
        foreach(var area in TeamTraining.All)
        {
            var e=new TrainingEffect();e.Set(area,1);
            var one=new MatchPreparation(e,1,false,null);
            var idle=new MatchPreparation(e,0,false,null);
            Expect(idle.Equals(default(MatchPreparation)),"no attendance");
            Expect((one.Run>0)==(area==TrainingArea.Attacking)&&(one.Shape>0)==(area==TrainingArea.Defending)
                &&(one.Support>0)==(area==TrainingArea.Possession)&&(one.Rush>0)==(area==TrainingArea.Possession)
                &&(one.Control>0)==(area==TrainingArea.Technical)&&(one.Pass>0)==(area==TrainingArea.Technical)
                &&(one.Energy>0)==(area==TrainingArea.Physical),"specific "+area);
            for(int n=0;n<=2;n++)
            {
                var levels=(double[])TeamTraining.Neutral.Clone();
                int idx=(int)area;double before=levels[idx];var ses=TeamTraining.SessionOf(area);
                TeamTraining.DayTick(levels,n>=1?ses:TrainingSession.Rest,n>=2?ses:TrainingSession.Rest,false,1);
                var prep=new MatchPreparation(TeamTraining.EffectOf(levels),1,false,null);
                double k=area switch {TrainingArea.Attacking=>prep.Run,TrainingArea.Defending=>prep.Shape,
                    TrainingArea.Possession=>prep.Support,TrainingArea.Technical=>prep.Control,_=>prep.Energy};
                Expect(n==0?k<0:k>0,"dose "+area);
                Log("dose",n,area.ToString(),before,levels[idx],k,prep.Pass);
            }
        }
        for(int i=0;i<count;i++)
        {
            int seed=91200+i;
            (double error,double delay,double[] comp) Check(TrainingEffect? e)
            {
                Start(seed,(a,b)=>{a.Training=e;foreach(var p in a.Players){p.JoinedOn=null;p.BackFromInjury=false;p.RestUntilDay=-1;p.Injury=null;}});
                Call("PossessionChanged",1);
                var ps=((IEnumerable)Read(engine,"_all")).Cast<object>().Where(x=>(int)Read(x,"Team")==0 && (string)Read(x,"Slot")!="GK" &&
                    Lineup.IsPitchCode((string)Read(x,"Slot")) && !home.YouthPlayerIds.Contains(((Player)Read(x,"P")).Id)).ToArray();
                var gk=(MatchPreparation)Read(At(0,"GK"),"Prep");
                Expect(gk.Run==0&&gk.Pass==0&&gk.Control==0,"keeper");
                return(ps.Sum(x=>V(x,"RunErr")),ps.Sum(x=>V(x,"RunDelay")),ps.SelectMany(x=>(double[])Read(x,"Comp")).ToArray());
            }
            var raw=Check(null);var trained=Check(max);
            Expect(raw.comp.SequenceEqual(trained.comp),"composites unchanged");
            Expect(Near(raw.error*.88,trained.error)&&Near(raw.delay*.88,trained.delay),$"timing {raw}/{trained}");
            Log("timing",seed,"same",raw.error,trained.error,raw.delay,trained.delay);
        }
        var day=world.Calendar.DayIndex;var today=world.Calendar.Today;
        var sample=Team(home).Players.First().MatchCopy();sample.RestUntilDay=-1;
        double Ready(int days,double load=0)
        {
            sample.JoinedOn=today.AddDays(-days);
            return TeamTraining.Readiness(sample,today,day,load,true);
        }
        Expect(Ready(0)==0&&Near(Ready(7),.5)&&Ready(14)==1&&Near(Ready(14,1),.3),"join and recovery");
        Log("ready",0,"join",Ready(0),Ready(7),Ready(14),Ready(14,1));
        sample.RestUntilDay=day;Expect(Near(Ready(30),.75),"rest");
        var group=new Club{IsHuman=true};
        var two=world.PlayersOf(home).Where(x=>!x.Injured).Take(2).ToArray();
        group.PlayerIds.AddRange(two.Select(x=>x.Id));
        var saved=two[0].RestUntilDay;
        try
        {
            two[0].RestUntilDay=day;
            Expect(TeamTraining.Participation(world,group,day)==.5,"half");
            two[1].Injury=new Injury();
            Expect(TeamTraining.Participation(world,group,day)==0,"absent");
            group.IsHuman=false;
            Expect(TeamTraining.Participation(world,group,day)==.5,"ai");
            two[0].Injury=new Injury();
            Expect(TeamTraining.Participation(world,group,day)==0,"no healthy players");
        }
        finally{two[0].RestUntilDay=saved;foreach(var v in two)v.Injury=null;}
        double Gain(double q,double attendance,bool md=false)
        {
            var lv=TeamTraining.NewLevels();var other=(double[])lv.Clone();
            TeamTraining.DayTick(lv,TrainingSession.Defending,TrainingSession.Rest,md,StaffEffects.Factor(q)*attendance);
            TeamTraining.DayTick(other,TrainingSession.Rest,TrainingSession.Rest,false,1);
            return lv[1]-other[1];
        }
        Expect(Gain(0,1)<Gain(1,1)&&Near(2*Gain(1,.5),Gain(1,1))&&Gain(1,0)==0&&Gain(1,1,true)==0,"coach and attendance");
        Log("coach",0,"gain",Gain(0,1),Gain(1,1),Gain(1,.5),Gain(1,0));
        Start(9457);
        int Id(object x)=>((Player)Read(x,"P")).Id;
        int aId=Id(At()),bId=Id(At(0,"STC"));
        var aReal=world.GetPlayer(aId);var bReal=world.GetPlayer(bId);
        var dateA=aReal.JoinedOn;var dateB=bReal.JoinedOn;
        var game=new Match{Date=today.AddDays(-1),HomeClubId=home.Id,AwayClubId=away.Id,Played=true,Summary=new MatchSummary()};
        var left=new MatchPlayerLine{PlayerId=aId,Team=0,Started=true,Minutes=90};
        var right=new MatchPlayerLine{PlayerId=bId,Team=0,Started=true,Minutes=90};
        game.Summary.Players.Add(left);game.Summary.Players.Add(right);
        world.Friendlies.Add(game);
        try
        {
            aReal.JoinedOn=null;bReal.JoinedOn=null;
            TrainingEffect FromHistory()=>TeamTraining.EffectOf(world,home,today);
            double Pair()=>FromHistory().Pair(aId,bId);
            var existing=FromHistory();
            Expect(existing.PairEstimated(aId,bId),"Eski özet tahmini");
            CheckSharedTime(output,game,home,today,aId,bId);
            Expect(Near(Pair(),.25)&&Near(existing.Pair(bId,aId),.25),"shared time");
            Start(9457,(a,b)=>a.Training=existing);
            double Scatter(double pressure)=>(double)Call("PassScatter",At(),At(0,"STC"),pressure);
            Expect(Near(Scatter(1),.99)&&Near(Scatter(0),1),"pressure");
            left.Minutes=60;right.Started=false;right.Minutes=30;Expect(Pair()==0,"no overlap");
            left.Minutes=75;Expect(Near(Pair(),15.0/285),"overlap");
            right.Team=1;Expect(Pair()==0,"opposition");right.Team=0;
            game.Date=today;Expect(Pair()==0,"no hindsight");
            game.Date=today.AddDays(-43);Expect(Pair()==0,"old match");
            game.Date=today.AddDays(-1);bReal.JoinedOn=today;Expect(Pair()==0,"transfer");
            Log("pair",0,"pressure",Scatter(0),Scatter(1),existing.Pair(aId,bId),Pair());
        }
        finally{world.Friendlies.Remove(game);aReal.JoinedOn=dateA;bReal.JoinedOn=dateB;}
        foreach(var area in TacticFamiliarity.Areas)
        {
            var fam=new TacticFamiliarity();
            foreach(var key in TacticFamiliarity.Areas)fam.Values(key)[0]=100;
            fam.Values(area)[0]=20;
            (double error,double support,double skill) Probe()
            {
                var val=fam.Combined(0,(TacticStyle)0,(Mentality)0);
                Start(5701,(a,b)=>a.Tactic.Familiarity=val);
                return ((double)Call("OrganisationError",At()),(double)Call("SupportWeight",At()),(double)Call("Adjusted",At(),15d,1d));
            }
            var low=Probe();
            int days=0;
            while(fam.Values(area)[0]<100 && days<180)
            {
                fam.Gain(area,0,GameConfig.Current.FamSessionGain);fam.EndDay(GameConfig.Current.FamDecayPerDay);days++;
            }
            var high=Probe();
            Expect(high.error<low.error&&high.support>low.support&&Near(high.skill,low.skill),"organisation "+area);
            Log("tactic",days,area.ToString(),low.error,high.error,low.support,high.support);
        }
        const TrainingSession sp=TrainingSession.SetPieces,gkSession=TrainingSession.Goalkeeping;
        Expect((int)TrainingSession.None==8&&TeamTraining.Areas==5&&TrainingSchedule.All.Distinct().Count()==10,"legacy values");
        foreach(var drill in new[]{sp,gkSession})
        {
            Expect(TeamTraining.Load(drill)==1&&TeamTraining.ConditionRange(drill)==GameConfig.Current.TrainCondCalm,"load");
            var levels=TeamTraining.NewLevels();var rest=TeamTraining.NewLevels();
            TeamTraining.DayTick(levels,drill,drill,false,1);
            TeamTraining.DayTick(rest,TrainingSession.Rest,TrainingSession.Rest,false,1);
            Expect(levels.SequenceEqual(rest),"general effects");
        }
        var original=world.GetHumanClub(0);
        if(original!=null){original.IsHuman=false;original.Seat=-1;}
        var club=home;
        club.IsHuman=true;club.Seat=0;
        var session=new GameSession(world,occupiedSeats:1);
        int scheduled=Enumerable.Range(10,23).First(d=>!session.IsMatchDay(club.Id,d));
        var command=new TrainingCommand{Days=new[]{scheduled},Am=new[]{sp},Pm=new[]{gkSession},Seat=0};
        var round=(TrainingCommand)CommandCodec.Decode(CommandCodec.Encode(command));
        Expect(round.Am[0]==sp&&round.Pm[0]==gkSession&&session.Execute(round).Ok,"command");
        var date=world.Settings.SeasonStart.AddDays(scheduled+1);
        var observed=TeamTraining.EffectOf(world,club,date);
        var person=world.PlayersOf(club).First().MatchCopy();person.RestUntilDay=-1;person.JoinedOn=null;person.Injury=null;
        double delivery=observed.Drill(person,false),gloves=observed.Drill(person,true);
        Expect(delivery>0 && delivery<.08&&gloves>0&&gloves<.08,"two programmes");
        var bytes=SaveGame.ToBytes(session,0);
        var loaded=SaveGame.FromBytes(bytes,out _);
        var copy=loaded.World.GetClub(club.Id);
        Expect(copy.Training.TryGet(scheduled,out var ss)&&ss.am==sp&&ss.pm==gkSession,"calendar");
        var restored=TeamTraining.EffectOf(loaded.World,copy,date);
        Expect(Near(restored.Drill(person,true),gloves)&&Near(restored.Drill(person,false),delivery),"save replay");
        Log("schedule",scheduled,"save",delivery,gloves,restored.Drill(person,false),restored.Drill(person,true));
        person.JoinedOn=date;Expect(observed.Drill(person,false)==0,"joined late");
        person.JoinedOn=null;person.RestUntilDay=scheduled;Expect(observed.Drill(person,true)==0,"rested");
        person.RestUntilDay=scheduled+GameConfig.Current.PlayerRestMaxDays;
        Expect(Near(observed.Drill(person,true),gloves),"prior session");person.RestUntilDay=-1;
        double DrillAt(int offset)=>TeamTraining.EffectOf(world,club,date.AddDays(offset)).Drill(person,false);
        Expect(DrillAt(-1)==0&&DrillAt(14)==0&&DrillAt(6)<delivery&&DrillAt(6)>0,"time window");
        var block=new Match{Date=date.AddDays(-1),HomeClubId=club.Id,AwayClubId=away.Id};
        world.Friendlies.Add(block);
        try{Expect(DrillAt(0)==0,"match day");}finally{world.Friendlies.Remove(block);}
        club.Training.Set(scheduled,sp,sp);
        var more=TeamTraining.EffectOf(world,club,date);
        Expect(more.Drill(person,false)>delivery&&more.Drill(person,false)<2*delivery&&more.Drill(person,true)==0,"diminishing");
        Log("schedule",scheduled,"decay",delivery,more.Drill(person,false),DrillAt(6),DrillAt(14));
        int aiCorners=0,aiGloves=0,tech=0;
        for(int k=0;k<36;k++)
        {
            var fixture=new Match{Date=today.AddDays(7*(k+1)),HomeClubId=away.Id,AwayClubId=home.Id};
            var dow=fixture.Date.AddDays(-3).DayOfWeek;
            var plan=AiTraining.SessionsFor(world,away,dow,4,3,fixture);
            var after=AiTraining.SessionsFor(world,away,dow,1,3,fixture);
            Expect(!TeamTraining.Special(after.am)&&!TeamTraining.Special(after.pm),"post match");
            foreach(var slot in new[]{plan.am,plan.pm})
            {
                if(slot==sp)aiCorners++;else if(slot==gkSession)aiGloves++;else if(slot==TrainingSession.Technical)tech++;
            }
        }
        Expect(aiCorners>0&&aiGloves>0&&tech>0,"AI mix");Log("schedule",36,"AI",aiCorners,aiGloves,tech);
        (double x,double y,double catches) Events(int seed,TrainingEffect? drills)
        {
            Start(seed,(a,b)=>{
                a.Training=drills;
                foreach(var player in a.Players){player.JoinedOn=null;player.RestUntilDay=-1;player.Injury=null;player.BackFromInjury=false;}
            });
            var keeper=At(0,"GK");var taker=At();
            var p0=(MatchPreparation)Read(taker,"Prep");var p1=(MatchPreparation)Read(keeper,"Prep");
            if(seed==91230)Log("state",seed,drills==null?"raw":drills==observed?"both":"sp",p0.Delivery,p1.Keeper,(int)((Player)Read(keeper,"P")).Position,V(keeper,"ReturnLoad"));
            Expect(p0.Keeper==0&&p1.Delivery==0,"position limits");
            Call("Cross",taker,true,false);
            var ball=Read(engine,"_b");
            return (V(ball,"FX1"),V(ball,"FY1"),(double)Call("CatchChance",keeper,.5,.5,21d));
        }
        int changed=0;
        for(int i=0;i<count;i++)
        {
            var basic=Events(91230+i,null);var full=Events(91230+i,observed);var corners=Events(91230+i,more);
            Expect(Near(basic.catches,corners.catches)&&Near(full.catches-basic.catches,.25*gloves),$"catch {basic.catches}/{full.catches}/{corners.catches} expected {gloves}");
            if(!Near(basic.x,full.x)||!Near(basic.y,full.y))changed++;
            Log("corner",i,"cross",basic.x,full.x,basic.y,full.y);
            if(i==0)Log("keeper",i,"handling",basic.catches,full.catches,corners.catches);
        }
        Expect(changed>0,"corner delivery");
        var prospect=Team(home).Players.First(x=>x.Position!=Position.GK&&x.Attributes[Attr.Passing]<90);
        prospect.FocusAttr=Attr.Passing;prospect.Injury=null;prospect.FocusProgress=0;
        int baseline=prospect.Attributes[Attr.Passing],daysWorked=0;
        IndividualTraining.FocusDayTick(prospect,true);
        Expect(prospect.FocusProgress==0,"match day development");
        while(prospect.Attributes[Attr.Passing]==baseline&&daysWorked<1000)
        {
            IndividualTraining.FocusDayTick(prospect,false);daysWorked++;
        }
        Expect(daysWorked>1&&prospect.Attributes[Attr.Passing]==baseline+1,"individual focus");
        Log("duration",daysWorked,"copy",baseline,prospect.Attributes[Attr.Passing],DrillAt(14),TeamTraining.HalfLife(TrainingArea.Physical));
    }
}
