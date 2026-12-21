using System.Collections;
using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void Daily63(TextWriter file)
    {
        file.WriteLine("test,human,ai");
        var (a,b)=fixtures[0];

        int id=Team(a).Lineup.PlayerAt("MCL")!.Value;
        var main=world.GetPlayer(id);
        main.Injury=null;main.RestUntilDay=-1;main.JoinedOn=null;
        main.Age=20;main.FocusAttr=Attr.Passing;main.FocusProgress=0;main.LearningPosition=null;
        main.Attributes[Attr.Passing]=60;main.Potential=99;
        world.MatchSalt=world.Settings.Seed;

        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        (double progress,int monthly,int total,double share) Compare(bool human)
        {
            var w=new World{Settings=world.Settings,Calendar=world.Calendar};
            var club=new Club{Id=a.Id,IsHuman=human,Seat=human?0:-1,InSuperLig=true,Name=a.Name};
            w.AddClub(club);w.SuperLigClubIds.Add(club.Id);
            var play=new GameSession(w);
            var p=SaveGame.Clone(main);
            w.AddPlayer(p);club.PlayerIds.Add(id);
            int start=Development.WaveAttrs(p).Sum(k=>p.Attributes[k]);
            double growth=Development.GrowShare(w,p,Development.PlayedByClub(w),Development.ActiveLoans(w));
            int day=Enumerable.Range(0,28).First(n=>!play.IsMatchDay(club.Id,n));
            var run=typeof(GameSession).GetMethod("AdvanceIndividualTraining",flags)!;
            run.Invoke(play,new object[]{day});
            double delta=p.FocusProgress;
            // Bir gün henüz ham beceri puanı üretmez. Aylık dalgayı aynı başlangıçtan karşılaştır.
            Expect(p.Attributes[Attr.Passing]==60,"İlk gün özellik");
            Development.MonthlyStep(w);
            int monthly=Development.WaveAttrs(p).Sum(k=>p.Attributes[k])-start;
            int after=p.Attributes[Attr.Passing];
            for(int d=1;d<=56;d++)run.Invoke(play,new object[]{day+d});
            return(delta,monthly,p.Attributes[Attr.Passing]-after,growth);
        }
        var h=Compare(true);var ai=Compare(false);
        void Row(string key,double one,double two)=>file.WriteLine(FormattableString.Invariant($"{key},{one:F8},{two:F8}"));
        Row("first",h.progress,ai.progress);Row("growthShare",h.share,ai.share);
        Row("monthly",h.monthly,ai.monthly);Row("focus56",h.total,ai.total);
        Expect(h.progress>0 && h.monthly==ai.monthly && h.share==ai.share,"Aylık karşılaştırma");
        double Prep(bool youth)
        {
            var home=Team(a);home.Training=new TrainingEffect{Attacking=1};
            if(youth){a.PlayerIds.Remove(id);a.YouthPlayerIds.Add(id);}
            var sim=new MatchSim(world);sim.Begin(home,Team(b),630001);
            object ps=((IEnumerable)Read(sim,"_all")).Cast<object>().Single(q=>((Player)Read(q,"P")).Id==id);
            return ((MatchPreparation)Read(ps,"Prep")).Run;
        }
        double senior=Prep(false),young=Prep(true);
        Row("sameHistory",senior,young);
        Expect(h.progress==ai.progress && h.total==ai.total && h.total>0,"Bireysel ilerleme");
        Expect(senior>0 && young==0,"Geçmiş yokken liste güvenliği");
    }

    public void Attendance63(TextWriter file)
    {
        file.WriteLine("case,observed,expected");
        void Check(string key,double actual,double expected)
        {
            file.WriteLine(FormattableString.Invariant($"{key},{actual:F9},{expected:F9}"));
            Expect(double.IsFinite(actual) && Math.Abs(actual-expected)<1e-9,key);
        }
        var (a,b)=fixtures[0];
        int id=Team(a).Lineup.PlayerAt("MCL")!.Value;
        var p=world.GetPlayer(id);
        p.RestUntilDay=-1;p.Injury=null;p.JoinedOn=null;p.BackFromInjury=false;
        var log=typeof(TeamTraining).GetMethod("RecordAttendance",BindingFlags.Static|BindingFlags.NonPublic)!;
        void Log(int day,bool value)=>log.Invoke(null,new object[]{p,day,value});
        double Rate(Player player,int day=14)=>TeamTraining.SquadAttendance(player,day,true);
        world.Calendar.DayIndex=14;world.Calendar.Today=world.Settings.SeasonStart.AddDays(14);
        double Prep()
        {
            var team=Team(a);team.Training=new TrainingEffect{Attacking=1};
            var sim=new MatchSim(world);sim.Begin(team,Team(b),630001);
            var actor=((IEnumerable)Read(sim,"_all")).Cast<object>().Single(q=>((Player)Read(q,"P")).Id==id);
            return ((MatchPreparation)Read(actor,"Prep")).Run;
        }
        for(int day=0;day<14;day++)Log(day,day%2==0);
        double half=Prep();
        world.MoveToYouth(p,a);
        Check("sameClub",Prep(),half);
        Expect(half>0,"A takım katkısı");
        Check("half",Rate(p),0.5);
        Check("rolling",Rate(p,15),6.0/13);
        Check("expired",Rate(p,28),0);
        Check("serialized",Rate(SaveGame.Clone(p)),0.5);
        var session=new GameSession(world);
        long hash=session.StateHash();
        Log(13,true);Log(13,true);
        Check("idempotent",Rate(p),8.0/14);
        Expect(session.StateHash()!=hash,"Yoklama özeti");
        Log(13,false);
        Expect(session.StateHash()==hash,"Yoklama tekrarı");
        world.MovePlayer(p,a);
        Check("promotion",Prep(),half);
        world.MovePlayer(p,b);
        Check("transfer",Rate(p),0);
        for(int day=0;day<14;day++)Log(day,true);
        world.MovePlayer(p,a);
        for(int day=0;day<14;day++)Log(day,true);
        Check("full",Prep(),half*2);
        world.MoveToYouth(p,b);
        Check("youthTransfer",Rate(p),0);

        // Aynı gün sonu akışını, maçsız tek kulüpte çalıştır.
        var w=new World{Settings=world.Settings,Calendar=new GameCalendar{Today=world.Settings.SeasonStart,Season=1}};
        var club=new Club{Id=a.Id,Name=a.Name,InSuperLig=true};
        w.AddClub(club);w.SuperLigClubIds.Add(club.Id);
        var q=SaveGame.Clone(p);q.ClubId=club.Id;q.FocusAttr=null;q.LearningPosition=null;
        q.Age=20;q.Potential=99;q.Attributes[Attr.Passing]=60;
        w.AddPlayer(q);club.PlayerIds.Add(id);
        var play=new GameSession(w);
        var control=SaveGame.Clone(q);
        IndividualTraining.FillEmpty(control,w.Settings.Seed,0);
        Expect(control.FocusAttr.HasValue,"Otomatik hedef");
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        void Day(int day)
        {
            w.Calendar.DayIndex=day;w.Calendar.Today=w.Settings.SeasonStart.AddDays(day);
            club.Training.Set(day,TrainingSession.SetPieces,TrainingSession.Rest);
            typeof(GameSession).GetMethod("DailyCondition",flags)!.Invoke(play,new object[]{day,w.Calendar.Today.DayOfWeek});
            typeof(GameSession).GetMethod("AdvanceIndividualTraining",flags)!.Invoke(play,new object[]{day});
        }
        Day(0);
        Expect(q.FocusAttr==control.FocusAttr && q.LearningPosition==control.LearningPosition &&
            q.FocusProgress>0,"AI otomatik seçim");
        double before=q.FocusProgress;
        IndividualTraining.FillEmpty(q,w.Settings.Seed,31);
        Check("retained",q.FocusProgress,before);
        Check("trained",Rate(q,1),1);
        club.IsHuman=true;club.Seat=0;q.RestUntilDay=1;
        Day(1);Check("rest",Rate(q,2),0.5);Check("noProgress",q.FocusProgress,before);
        q.RestUntilDay=-1;
        w.MoveToYouth(q,club);Day(2);
        Check("youthOnly",Rate(q,3),1.0/3);
        var day3=w.Settings.SeasonStart.AddDays(3);
        var prep=TeamTraining.EffectOf(w,club,day3);
        double credited=prep.Drill(q,false,true);
        Expect(credited>0,"Özel çalışma");
        club.Training.Set(1,TrainingSession.Rest,TrainingSession.Rest);
        club.Training.Set(2,TrainingSession.Rest,TrainingSession.Rest);
        Check("missedDrills",credited,TeamTraining.EffectOf(w,club,day3).Drill(q,false,true));
        Check("drillOnce",new MatchPreparation(prep,1.0/3,false,q,1,true).Delivery,credited);
        string? legacy=Environment.GetEnvironmentVariable("SUPERLIG_BASELINE_SAVE158");
        if(!string.IsNullOrEmpty(legacy))
        {
            var loaded=SaveGame.FromBytes(File.ReadAllBytes(legacy),out _);
            var old=loaded.World.GetPlayer(id);
            Check("legacyYouth",Rate(old),0);
            Check("legacyFirstTeam",TeamTraining.SquadAttendance(old,14,false),1);
        }
    }

    public void Factors63(TextWriter file)
    {
        file.WriteLine("seed,team,energy,sharp,morale,rating,skill,familiarity,energyF,moraleF,formF,noise,day,home,bonus,mood,effective,execution,decision,touch,runSeen,receiver,error,sprint,cost,recovery,repeat");
        var (a,b)=fixtures[0];
        world.MatchSalt=world.Settings.Seed;
        const double now=4800;
        const double skill=15;
        double F(object obj,string field)=>(double)Read(obj,field);
        bool Near(double x,double y)=>Math.Abs(x-y)<1e-8;
        for(int team=0;team<2;team++)
        for(int i=0;i<count;i++)
        {
            int seed=630100+i;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            double dir=team==0?1:-1;
            MatchSim Start(int sharp,int morale,double rating,double bonus)
            {
                var t=Team(a);t.Home=true;t.Crowd=0.8;t.BonusRatio=bonus;
                var p=t.Players.Single(x=>x.Id==t.Lineup.PlayerAt("MCL"));
                p.Attributes=p.Attributes.Clone();p.Attributes[Attr.Vision]=90;
                p.Sharpness=sharp;p.Injury=null;p.BackFromInjury=false;
                MoraleModel.Set(p,morale);
                p.FormStar=0;p.FormRated=5;p.RecentRatings.Clear();p.RecentRatings.AddRange(Enumerable.Repeat(rating,5));
                var sim=new MatchSim(world);
                if(team==0)sim.Begin(t,Team(b),seed);else sim.Begin(Team(b),t,seed);
                return sim;
            }
            double home=F(((object[])Read(Start(85,85,8,0),"_t"))[team],"Boost");
            double[]? raw=null;
            (double eff,double exec,double delay,double touch,bool run,double cost,double speed) Scene(
                int energy,int sharp,int morale=85,double rating=8)
            {
                var sim=Start(sharp,morale,rating,1);
                object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
                var all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                object At(string slot,int? side=null)=>all.Single(q=>(int)Read(q,"Team")==(side??team)&&(string)Read(q,"Slot")==slot);
                Set(sim,"_tm",now);Set(sim,"_period",1);Set(sim,"_kickOffWalk",false);Set(sim,"_taker",null!);
                Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                void Place(object q,double x,double y,double v=0)
                {
                    Set(q,"X",X(x));Set(q,"Y",Y(y));Set(q,"TX",X(x));Set(q,"TY",Y(y));
                    Set(q,"X0",X(x));Set(q,"Y0",Y(y));Set(q,"VX",dir*v);Set(q,"VY",0d);
                    Set(q,"FaceX",(int)Read(q,"Team")==team?dir:-dir);Set(q,"FaceY",0d);
                    Set(q,"NextDecision",now);Set(q,"Energy",95d);Set(q,"BeatenUntil",-100d);
                }
                foreach(var q in all)
                {
                    bool same=(int)Read(q,"Team")==team;
                    double x=(int)Read(q,"Row") switch {0=>66,1=>60,2=>43,3=>34,4=>24,_=>4};
                    double y=10+12*(int)Read(q,"Col");
                    Place(q,same?x:105-x,same?y:68-y);
                }
                var h=At("MCL");var m=At("STC");var own=Read(h,"Own");
                Place(h,52,34);Place(m,77,27,4.5);Place(At("MCR"),58,21);
                Place(At("MCL",1-team),52,35.25);Place(At("DCL",1-team),80,47);Place(At("DCR",1-team),80,21);
                Set(h,"Energy",(double)energy);Set(h,"FaceX",-dir);Set(h,"ReceivedAt",now-0.5);Set(h,"MustPass",false);
                var ball=Read(sim,"_b");
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",team);Set(ball,"X",X(52));Set(ball,"Y",Y(34));
                Set(ball,"FX0",X(32));Set(ball,"FY0",Y(34));Set(ball,"FX1",X(52));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",now-1);Set(ball,"FT1",now);
                var comp=(double[])Read(h,"Comp");raw??=comp;
                Expect(comp.SequenceEqual(raw),"Temel beceri tekrar değişti");
                double fam=F(h,"Fam"),ef=MatchRatings.EnergyFactor(energy),mf=F(h,"MoraleF"),form=F(h,"Form");
                double noise=F(h,"Noise"),day=F(own,"DayForm"),boost=F(own,"Boost"),mood=F(h,"MoodF");
                double eff=(double)Call("Eff",h,skill),exec=(double)Call("Execution",h,skill,1d);
                double combined=Math.Clamp(noise+day-1,0.85,1.15);
                Expect(Near(eff,skill*fam*ef*mf*combined*form*boost*mood),"Etki bileşimi");
                double bonus=boost/home;
                Set(own,"Boost",home);
                Expect(bonus>1 && Near((double)Call("Eff",h,skill)*bonus,eff) &&
                    Near((double)Call("Execution",h,skill,1d)*bonus,exec),"Prim tek uygulama");
                Set(own,"Boost",boost);
                var sight=((bool player,bool run))Call("PassSight",h,m,Math.Sqrt(674),true,true,false);
                Call("Gain",h,false,0d);
                double delay=F(h,"NextDecision")-now;
                Call("FirstContact",h);double touch=F(h,"ControlUntil")-now;
                int receiver=-1;double error=-1;
                sim.OnPassExecution=x=>{
                    receiver=x.receiver;
                    error=Math.Sqrt(Math.Pow(x.x-x.aimX,2)+Math.Pow(x.y-x.aimY,2));
                };
                Set(h,"NextDecision",now);Set(h,"ControlUntil",now);Set(h,"ReceivedAt",now-1);
                Call("Decide");

                // Aynı oyuncuyu boş koridorda iki kez hızlandır, arada durdur.
                foreach(var q in all)if(q!=h)Place(q,8+3*(int)Read(q,"Idx"),52);
                Place(h,18,10,6.7);Set(h,"Energy",(double)energy);Set(h,"Burst",0.55);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));Set(ball,"Holder",At("MCR"));
                Set(h,"Carrying",false);
                void Move(bool fast)
                {
                    Set(h,"Chase",fast);Set(h,"Sprint",fast);
                    Set(h,"TX",fast?X(85):F(h,"X"));Set(h,"TY",Y(10));
                    Set(sim,"_tm",F(sim,"_tm")+MatchSim.Dt);Call("Move");
                }
                Move(true);
                double speed=Math.Abs(F(h,"VX")),cost=energy-F(h,"Energy"),burst=F(h,"Burst");
                Set(h,"VX",0d);Set(h,"VY",0d);Move(false);
                double recovery=F(h,"Burst")-burst;
                for(int step=0;step<5;step++)Move(true);
                double repeat=Math.Abs(F(h,"VX"));
                Expect(double.IsFinite(error+eff+exec+delay+touch+speed+recovery+repeat) && cost>0 && speed>0 && recovery>0 && repeat>0,"Sprint");
                file.WriteLine(FormattableString.Invariant($"{seed},{team},{energy},{sharp},{morale},{rating},{skill},{fam},{ef},{mf},{form},{noise},{day},{home},{bonus},{mood},{eff},{exec},{delay},{touch},{(sight.run?1:0)},{receiver},{error},{speed},{cost},{recovery},{repeat}"));
                return(eff,exec,delay,touch,sight.run,cost,speed);
            }
            double previous=0;
            foreach(int energy in new[]{60,80,100})
            {
                var low=Scene(energy,40);var mid=Scene(energy,85);var high=Scene(energy,95);
                Expect(Near(low.eff,high.eff) && low.exec<mid.exec && mid.exec<=high.exec &&
                    low.delay>high.delay && low.touch>high.touch && low.run==high.run,"Ritim");
                Expect(low.cost>=high.cost && high.speed>previous,"Efor");
                previous=high.speed;
            }
            var good=Scene(100,85,85,5);var bad=Scene(100,85,15,5);
            var better=Scene(100,85,15,8);
            Expect(good.eff>bad.eff && better.eff>bad.eff && good.run==bad.run && bad.run==better.run,"Moral, form ve görüş");
        }
        var sample=world.GetPlayer(Team(a).Lineup.PlayerAt("MCL")!.Value).MatchCopy();
        sample.BackFromInjury=true;sample.Sharpness=55;sample.Condition=65;sample.Injury=null;
        object load=new Fitness.MatchLoad();
        var add=typeof(Fitness.MatchLoad).GetMethod("Add",BindingFlags.Instance|BindingFlags.NonPublic)!;
        double initial=((Fitness.MatchLoad)load).ReturnLoad(sample);
        add.Invoke(load,new object[]{1,90,false});var first=(Fitness.MatchLoad)load;
        add.Invoke(load,new object[]{3,90,false});var second=(Fitness.MatchLoad)load;
        Expect(initial>first.ReturnLoad(sample) && first.ReturnLoad(sample)>0 && second.ReturnLoad(sample)==0 &&
            second.RiskFactor>first.RiskFactor,"Sakatlık dönüşü ve birikmiş maç yükü");
        Console.WriteLine($"return {initial:F4}/{first.ReturnLoad(sample):F4}/0 fatigueRisk 1/{first.RiskFactor:F4}/{second.RiskFactor:F4}");
    }
}

