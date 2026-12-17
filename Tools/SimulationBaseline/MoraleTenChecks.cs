using System.Collections;
using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void MoraleTen(TextWriter output)
    {
        // MatchInputs seyirci sayısını da dünyaya özgü tohumla belirler.
        world.MatchSalt=world.Settings.Seed;
        output.WriteLine("scene,seed,case,a,b,c,d");
        void Log(string label,int seed,string variant,double a,double b,double c=0,double d=0)
        {
            Expect(double.IsFinite(a+b+c+d),label);
            output.WriteLine($"{label},{seed},{variant},{a:F8},{b:F8},{c:F8},{d:F8}");
        }

        var today=world.Calendar.Today;
        var (home,away)=fixtures[0];
        MatchSim engine=null!;
        object At(int team=0,string slot="MCR")=>((IEnumerable)Read(engine,"_all")).Cast<object>()
            .Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
        object Call(string name,params object[] args)=>typeof(MatchSim).GetMethod(name,StateFields|BindingFlags.Static)!.Invoke(engine,args)!;
        double Value(object actor,string name)=>(double)Read(actor,name);
        void Start(int seed,Action<MatchTeamInput,MatchTeamInput>? edit=null)
        {
            var a=Team(home);var b=Team(away);
            edit?.Invoke(a,b);
            engine=new MatchSim(world);engine.Begin(a,b,seed);
        }
        for(int i=0;i<count;i++)
        {
            int seed=83001+i;
            double[] prior={0,0};
            foreach(var level in Enum.GetValues<Morale>())
            {
                Start(seed,(a,b)=>{
                    foreach(var p in a.Players.Concat(b.Players))MoraleModel.Set(p,MoraleModel.PtsOf(level));
                });
                for(int side=0;side<2;side++)
                {
                    var q=At(side);
                    double baseMood=Value(q,"MoodBase"),mf=Value(q,"MoraleF");
                    double start=(double)Call("Adjusted",q,12.0,1.0);
                    Expect(Value(q,"MoodF")==1 && Value(q,"Mood")==baseMood,"double application");
                    Set(q,"MoraleF",1.0);
                    double control=(double)Call("Adjusted",q,12.0,1.0);
                    Set(q,"MoraleF",mf);
                    Expect(start>prior[side] && Math.Abs(start/control-mf)<1e-10,"single morale contribution");
                    prior[side]=start;
                    double old=mf*(1+baseMood*Value(q,"MoodW"));
                    double Reaction(double change)
                    {
                        Set(q,"Mood",baseMood);Set(q,"Distract",0.0);Set(q,"Anger",0.0);
                        Call("Bump",q,change);Call("MoodTick");
                        return Value(q,"MoodF");
                    }
                    double low=Reaction(-0.25),high=Reaction(0.25);
                    Expect(low<1 && high>1 && Reaction(0)==1,"live mood");
                    Log("base"+side,seed,level.ToString(),old,mf,low,high);
                }
            }
        }

        {
            var session=new GameSession(world,occupiedSeats:1);
            var subject=world.PlayersOf(home).First(x=>!x.IsGoalkeeper && !x.Injured);
            home.IsHuman=true;
            void Reset(int run=5)
            {
                subject.Age=27;subject.BenchRun=run;subject.PlayingTimeHappiness=Happiness.Concerned;
                subject.PromiseLeft=3;subject.PromiseNeed=2;subject.Injury=null;
                subject.PlayUpsetDrop=subject.PlayUpsetStep=0;
                subject.PlayTalkFrom=subject.PlayTalkDay=subject.PlayTalkTries=0;
                Array.Clear(subject.Bans);Array.Clear(subject.GroupYellows);
                MoraleModel.Set(subject,62);
            }
            void Apply(int day,CompetitionKind comp,int mins=-1,bool injury=false,bool red=false)
            {
                var game=new Match{HomeClubId=home.Id,AwayClubId=away.Id,Date=today.AddDays(day),Competition=comp};
                var rep=new MatchReport{Seed=231+day,TotalSeconds=5400,HomeGoals=1,AwayGoals=0};
                if(mins>=0)rep.Players.Add(new PlayerMatch{PlayerId=subject.Id,Team=0,Started=mins>0,Slot="MCR",
                    OnSecond=mins==0?-1:0,OffSecond=mins*60,EnergyEnd=79,
                    Injury=injury?InjurySeverity.Light:null,Red=red});
                typeof(GameSession).GetMethod("ApplyResult",StateFields)!.Invoke(session,new object[]{game,rep});
            }
            Reset();
            subject.Injury=new Injury{Start=today,Severity=InjurySeverity.Serious,TotalDays=60};
            for(int j=0;j<8;j++) Apply(j*7,CompetitionKind.League);
            Expect(subject.MoralePts>62 && subject.BenchRun==5 && subject.PromiseLeft==3 &&
                subject.PlayingTimeHappiness==Happiness.Concerned && subject.PlayTalkDay==0,"eight forced absences");
            Log("absence",0,"injured",subject.BenchRun,subject.MoralePts,subject.PromiseLeft,subject.PromiseNeed);
            foreach(var comp in new[]{CompetitionKind.SuperLig,CompetitionKind.ChampionsLeague})
            {
                Reset();int group=Suspension.Group(comp);subject.Bans[group]=1;
                Apply(1,comp);
                Expect(subject.Bans[group]==0 && subject.BenchRun==5 && subject.PromiseLeft==3,"served ban");
                Apply(2,comp);
                Expect(subject.BenchRun==6 && subject.PlayingTimeHappiness==Happiness.Unhappy && subject.PromiseLeft==2,"available again");
                Reset();subject.Bans[1-group]=1;Apply(1,comp);
                Expect(subject.Bans[1-group]==1 && subject.BenchRun==6 && subject.PromiseLeft==2,"wrong competition");
                Log("absence",group,"otherBan",subject.BenchRun,subject.MoralePts,subject.PromiseLeft);
            }
            foreach(var entry in new[]{"bench","short","injury","red","threshold","playedHurt","friendly","friendlyBench"})
            {
                Reset();
                bool friendly=entry.StartsWith("friendly",StringComparison.Ordinal);
                int mins=entry switch {"bench" or "friendlyBench"=>0,"threshold" or "playedHurt"=>20,"friendly"=>90,_=>19};
                Apply(2,friendly?CompetitionKind.Friendly:CompetitionKind.League,mins,entry is "injury" or "playedHurt",entry=="red");
                bool used=entry is "threshold" or "playedHurt",shortGame=entry is "bench" or "short";
                Expect(subject.BenchRun==(used?0:shortGame?6:5) && subject.PromiseLeft==(used||shortGame?2:3)
                    && subject.PromiseNeed==(used?1:2),"playing time "+entry);
                Log("absence",mins,entry,subject.BenchRun,subject.MoralePts,subject.PromiseLeft,subject.PromiseNeed);
            }
            Reset(0);subject.PromiseLeft=subject.PromiseNeed=0;
            for(int day=0;day<6;day++)Apply(day,CompetitionKind.League);
            Expect(subject.BenchRun==6 && subject.PlayingTimeHappiness==Happiness.Unhappy,"six genuine omissions");
            subject.Bans[0]=2;Apply(7,CompetitionKind.League);
            Expect(subject.BenchRun==6 && subject.PlayingTimeHappiness==Happiness.Unhappy,"prior unhappiness preserved");
            home.IsHuman=false;
        }


        void Trait(object actor,HiddenAttr key,int level)
        {
            var copy=((Player)Read(actor,"P")).MatchCopy();
            copy.Hidden[key]=5*level;Set(actor,"P",copy);
        }
        double Occasion(object actor,int pressure,int important,bool penalty=false)
        {
            Trait(actor,HiddenAttr.Pressure,pressure);Trait(actor,HiddenAttr.ImportantMatches,important);
            return (double)Call("Occasion",actor,penalty);
        }
        {
            var session=new GameSession(world,occupiedSeats:1);
            var (a,b)=fixtures[2];
            Match Fixture(CompetitionKind kind,int round,int leg)=>new Match{HomeClubId=a.Id,AwayClubId=b.Id,
                Date=today.AddDays(5),Competition=kind,Round=round,Leg=leg,Seed=84401};
            var cup=Fixture(CompetitionKind.FaCup,(int)CupStage.Final,3);
            var euro=Fixture(CompetitionKind.ChampionsLeague,(int)EuroStage.Final,3);
            foreach(var f in new[]{cup,euro,Fixture(CompetitionKind.LeagueCup,(int)LeagueCupStage.Final,3),
                Fixture(CompetitionKind.Championship,(int)PlayoffStage.Final,3),Fixture(CompetitionKind.CommunityShield,1,3)})
                Expect(Knockouts.IsFinal(f),"real final "+f.Competition);
            Expect(!Knockouts.IsFinal(Fixture(CompetitionKind.FaCup,(int)CupStage.SemiFinals,3))
                && !Knockouts.IsFinal(Fixture(CompetitionKind.EuropaLeague,(int)EuroStage.Final,0)),"league phase or semi-final");
            var aa=a.Name;var bb=b.Name;
            try
            {
                a.Name="Arsenal";b.Name="Tottenham Hotspur";
                Expect(MoraleModel.IsDerby(a,b)&&MoraleModel.IsDerby(b,a),"derby order");
                double Context(Match game,bool neutral)
                {
                    var (left,right,seed)=session.MatchInputs(game);
                    Expect(left.Home!=neutral && !right.Home,"neutral ground");
                    engine=new MatchSim(world);
                    engine.Begin(left.ForEngine(),right.ForEngine(),seed);
                    var player=((IEnumerable)Read(engine,"_all")).Cast<object>().First(x=>(int)Read(x,"Team")==0);
                    return Occasion(player,10,18);
                }
                double friendly=Context(Fixture(CompetitionKind.Friendly,1,0),false);
                double derby=Context(Fixture(CompetitionKind.SuperLig,1,0),false);
                double finalDerby=Context(cup,true);
                a.Name=aa;b.Name=bb;
                double final=Context(euro,true);
                double semi=Context(Fixture(CompetitionKind.FaCup,(int)CupStage.SemiFinals,3),true);
                Expect(friendly==0 && derby>0 && final>derby && final==finalDerby && final>semi,"stakes without stacking");
                Log("occasion",84401,"fixture",friendly,derby,semi,final);
            }
            finally {a.Name=aa;b.Name=bb;}
        }
        for(int i=0;i<count;i++)
        {
            int seed=84501+i;
            (double home,double away,double yellow,double boost) Crowd(double fill,bool neutral=false)
            {
                Start(seed,(a,b)=>{a.Home=!neutral;a.Crowd=b.Crowd=fill;});
                var left=At(0);var right=At(1);Set(engine,"_tm",1500.0);
                var odds=((double red,double yellow))Call("CardChances",left,right,MatchPhase.Create,false);
                double low=Occasion(right,4,10),high=Occasion(right,18,10);
                if(fill>0 && !neutral)Expect(low<0 && high>0,"away response");
                return (Occasion(left,4,10),low,odds.yellow,Value(Read(left,"Own"),"Boost"));
            }
            var empty=Crowd(0);var half=Crowd(.5);var full=Crowd(1);var neutral=Crowd(1,true);var none=Crowd(0,true);
            Expect(empty.home==0 && empty.away==0 && full.away<half.away && half.away<0 && full.away<full.home,"isolated crowd");
            Expect(empty.boost<half.boost && half.boost<full.boost && neutral==none && neutral.boost==1,"neutral and crowd");
            Log("crowd",seed,"pressure",empty.away,half.away,full.away,full.home);
            Log("crowd",seed,"home",empty.boost,half.boost,full.boost,neutral.boost);
        }


        void Skill(object actor,Attr key,int level)
        {
            var copy=((Attributes)Read(actor,"A")).Clone();copy[key]=5*level;
            Set(actor,"A",copy);
        }
        foreach(int side in new[]{0,1})
        {
            Start(85002+side);
            var q=At(side);var mate=At(side,"MCL");var ball=Read(engine,"_b");
            double X(double x)=>side==0?x:105-x;
            double initial=Value(q,"MoodBase"),other=Value(mate,"Mood");
            var rec=(PlayerMatch)Read(q,"Rec");double points=rec.Points;
            Set(engine,"_tm",1220.0);
            double Mistake(bool pass,int calm,int pressure,double zone=12,bool cross=false,double length=11)
            {
                Set(q,"LastErrorAt",-1e9);Set(q,"Mood",initial);Set(q,"Distract",0.0);
                Skill(q,Attr.Composure,calm);Trait(q,HiddenAttr.Pressure,pressure);
                if(pass)
                {
                    Set(ball,"LastTeam",side);Set(ball,"Passer",q);Set(ball,"IsCross",cross);
                    Set(ball,"FX0",X(7));Set(ball,"FX1",X(7+length));Set(ball,"FY0",34.0);Set(ball,"FY1",34.0);
                    Set(ball,"X",X(zone));Set(ball,"Y",34.0);Call("InterceptedPassReaction");
                }
                else Call("ErrorReaction",q,X(zone),34.0,false);
                return initial-Value(q,"Mood");
            }
            Expect(Mistake(true,4,4,60)==0 && Mistake(false,4,4,70)==0 && Mistake(true,4,4,12,true)==0 &&
                Mistake(true,4,4,12,false,38)==0,"not a dangerous error");
            double mateX=Value(mate,"X"),mateY=Value(mate,"Y");
            Set(mate,"X",X(8));Set(mate,"Y",34.0);
            Expect(Mistake(false,4,4,12)==0 && Mistake(false,4,4,28)==0,"covered duel or distant press");
            Set(mate,"X",mateX);Set(mate,"Y",mateY);
            foreach(bool pass in new[]{true,false})
            {
                double low=Mistake(pass,4,4),steady=Mistake(pass,18,4),resilient=Mistake(pass,18,18);
                Expect(low>steady && steady>resilient && resilient>0,"individual mistake");
                double focus=Value(q,"Distract");
                Call("ErrorReaction",q,X(12),34.0,pass);
                Expect(initial-Value(q,"Mood")==resilient && other==Value(mate,"Mood") && points==rec.Points,"repeated or shared punishment");
                double from=Value(engine,"_tm");
                Set(q,"LastTouch",from);Set(q,"Energy",100.0);
                for(int j=0;j<120;j++){Set(engine,"_tm",from+(j+1)*.5);Call("MoodTick");}
                Expect(initial-Value(q,"Mood")<resilient && Value(q,"Distract")<focus,$"recovery {side}/{pass}: {initial-Value(q,"Mood")} vs {resilient}, {Value(q,"Distract")} vs {focus}");
                Log("error",side,pass?"pass":"defence",low,steady,resilient,initial-Value(q,"Mood"));
            }
        }
        int passEvents=0,defenceEvents=0;
        for(int i=0;i<Math.Min(count,12);i++)
        {
            engine=new MatchSim(world);
            int passes=0,duels=0;
            engine.OnSkillSample=(_,key,v)=>{if(key=="PassErrorMood")passes++;if(key=="DefensiveErrorMood")duels++;};
            var (a,b)=fixtures[i%4];var l=Team(a);var r=Team(b);l.Human=r.Human=false;
            engine.Play(l,r,85200+i);passEvents+=passes;defenceEvents+=duels;
            Log("live",85200+i,"reactions",passes,duels);
        }
        if(count>=12)Expect(passEvents>0 && defenceEvents>0,"live error reactions");


        foreach(var sh in Enum.GetValues<Shout>())
        {
            int accepted=0;
            for(int i=0;i<Math.Min(count,12);i++)
            {
                Start(86500+i);
                Set(engine,"_tm",4350.0);
                engine.Report.HomeGoals=sh switch {Shout.Praise=>2,Shout.Concentrate=>1,_=>0};
                engine.Report.AwayGoals=sh==Shout.Berate?1:0;
                if(sh==Shout.DemandMore)Set(engine,"_halfTime",true);
                var low=At();var high=At(0,"MCL");
                void Prepare(object q,int v)
                {
                    Set(q,"Sens",1.0);Set(q,"Mood",0.0);Set(q,"MoodBase",0.0);
                    Set(q,"Distract",0.6);Set(q,"Anger",0.6);
                    Skill(q,Attr.Determination,v);Skill(q,Attr.Concentration,v);
                    foreach(var attr in new[]{HiddenAttr.Pressure,HiddenAttr.Ambition,HiddenAttr.Temperament,HiddenAttr.Professionalism})Trait(q,attr,v);
                }
                Prepare(low,4);Prepare(high,18);
                if(sh==Shout.Berate)
                    foreach(var entry in engine.Report.Players.Where(x=>x.Team==0))entry.Points=-1;
                var late=At(0,"DCL");
                var rec=(PlayerMatch)Read(low,"Rec");double points=rec.Points;
                double unchanged=(double)Call("Adjusted",low,12.0,1.0);
                Expect(engine.ApplyShout(0,sh) && !engine.ApplyShout(0,sh),"shout and cooldown");
                Expect(rec.Points==points && unchanged==(double)Call("Adjusted",low,12.0,1.0),"no global stat bonus or rating penalty");
                if(engine.Report.ShoutScore[0]!=1)continue;
                accepted++;
                double weak=Value(low,"Mood"),strong=Value(high,"Mood");
                Expect(strong>weak,"personality "+sh);
                if(sh==Shout.CalmDown)Expect(Value(low,"Anger")>Value(high,"Anger"),"anger response");
                if(sh==Shout.Concentrate)Expect(Value(low,"Distract")>Value(high,"Distract"),"attention response");
                if(sh==Shout.Berate)
                {
                    ((PlayerMatch)Read(late,"Rec")).OnSecond=4450;
                    Set(late,"Mood",0.0);Set(late,"MoodBase",0.0);
                    Set(engine,"_tm",4951.0);Set(engine,"_moodTick",0.0);Call("MoodTick");
                    Expect(Value(late,"Mood")==0 && Value(high,"Mood")>strong && Value(low,"Mood")<weak,"delayed feedback");
                }
                Log("talk",86500+i,sh.ToString(),weak,strong,Value(low,"Mood"),Value(high,"Mood"));
            }
            if(count>=8)Expect(accepted>0,"fit "+sh);
        }
        {
            var p=world.PlayersOf(away).First(x=>!x.Injured);
            var match=new Match{HomeClubId=home.Id,AwayClubId=away.Id,Competition=CompetitionKind.League};
            int changed=0;
            for(int j=0;j<24;j++)
            {
                match.Date=today.AddDays(j);
                int After(int on,int off,int score,int who=1)
                {
                    p.BenchRun=0;MoraleModel.Set(p,60);
                    var rep=new MatchReport{TotalSeconds=5400};
                    rep.Players.Add(new PlayerMatch{PlayerId=p.Id,Team=1,OnSecond=on,OffSecond=off});
                    rep.ShoutScore[1]=score;
                    rep.Events.Add(new MatchEvent{Type=MatchEventType.Shout,Second=2100,Team=who,Success=score>0});
                    MoraleModel.AfterMatch(world,match,rep);return p.MoralePts;
                }
                int plain=After(0,5400,0),encouraged=After(0,5400,1),wrong=After(0,5400,-1);
                Expect(After(2200,5400,1)==plain && After(0,2100,1)==plain && After(0,5400,1,0)==plain,"did not hear shout");
                Expect(encouraged>=plain && wrong<=plain,"direction");
                if(encouraged>plain)changed++;
                Log("heard",j,"during",plain,encouraged,wrong);
            }
            Expect(changed>0,"shout contribution");
        }


        for(int i=0;i<8;i++)
        {
            Start(87000+i);
            Set(engine,"_tm",2400.0);
            engine.Report.HomeGoals=2;
            var actor=At();
            Skill(actor,Attr.Composure,5);
            var rec=(PlayerMatch)Read(actor,"Rec");
            double old=rec.Points;
            Expect(engine.ApplyShout(0,Shout.Berate) && rec.Points==old,"criticism is not a rating event");
            Log("criticism",i,"points",old,rec.Points,Value(actor,"MoodBase"),Value(actor,"Mood"));
        }

        // End scenarios
    }
}
