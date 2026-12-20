using System.Collections;
using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void InjuryNine(TextWriter output)
    {
        output.WriteLine("scene,seed,case,a,b,c,d");
        void Log(string label,int seed,string variant,double a,double b,double c=0,double d=0)
        {
            Expect(double.IsFinite(a+b+c+d),label);
            output.WriteLine($"{label},{seed},{variant},{a:F8},{b:F8},{c:F8},{d:F8}");
        }
        var today=world.Calendar.Today;
        var session=new GameSession(world,occupiedSeats:1);
        void Daily(int day)=>typeof(GameSession).GetMethod("AdvanceIndividualTraining",StateFields)!
            .Invoke(session,new object[]{day});

        {
            // Geçici test dünyasında aynı çalışmayı A takım ve U21 ile yürüt.
            var club=fixtures[0].A;
            var group=world.PlayersOf(club).Where(q=>!q.IsGoalkeeper && !q.Injured && !Development.AtPotential(q)).Take(4).ToArray();
            var senior=group[0];var youth=group[1];var rested=group[2];var control=group[3];
            int index=club.PlayerIds.IndexOf(youth.Id);
            club.PlayerIds.RemoveAt(index);club.YouthPlayerIds.Add(youth.Id);
            club.IsHuman=true;
            int day=Enumerable.Range(0,30).First(x=>!session.IsMatchDay(club.Id,x));
            foreach(var q in group)
            {
                q.LearningPosition=IndividualTraining.Options(q).First();
                q.FocusAttr=IndividualTraining.FocusOptions(q).First();
                q.FocusFrom=q.Attributes[q.FocusAttr.Value];
                q.FocusProgress=q.LearningProgress=36;
                q.Age=25;q.RestUntilDay=-1;
            }
            foreach(var q in new[]{senior,youth})
                q.Injury=new Injury{Severity=InjurySeverity.Light,TotalDays=2,Start=today};
            rested.RestUntilDay=day;
            foreach(var q in new[]{senior,youth})
            {
                foreach(var sev in Enum.GetValues<InjurySeverity>())
                {
                    var copy=q.MatchCopy();copy.Injury=new Injury{Severity=sev,Start=today,TotalDays=30};
                    copy.FocusProgress=copy.LearningProgress=99.99;
                    var target=copy.LearningPosition!.Value;var focus=copy.FocusAttr!.Value;
                    int rating=copy.PosRating(target),attribute=copy.Attributes[focus];
                    for(int i=0;i<60;i++)
                    {
                        Expect(IndividualTraining.DayTick(copy,false,1.2)==0,"position guard");
                        Expect(IndividualTraining.FocusDayTick(copy,false,1.2)==0,"focus guard");
                    }
                    Expect(copy.FocusAttr==focus && copy.LearningPosition==target && copy.FocusProgress==99.99 &&
                        copy.LearningProgress==99.99 && copy.PosRating(target)==rating && copy.Attributes[focus]==attribute,"injured progress");
                    Log("paused",q==senior?1:2,sev.ToString(),copy.LearningProgress,copy.FocusProgress,rating,attribute);
                }
            }
            Daily(day);
            Expect(rested.LearningProgress==36 && rested.FocusProgress==36 && control.LearningProgress>36 && control.FocusProgress>36,"rest and control");
            foreach(var q in new[]{senior,youth})Expect(q.FocusProgress==36 && q.LearningProgress==36,"injured daily");
            for(int k=0;k<27;k++)Daily(day);
            Injuries.DayTick(world,club,today.AddDays(1));
            Daily(day);
            foreach(var q in new[]{senior,youth})Expect(q.FocusProgress==36 && q.LearningProgress==36,"last day");
            Injuries.DayTick(world,club,today.AddDays(2));
            foreach(var q in new[]{senior,youth})
            {
                Expect(!q.Injured,"cleared");
                IndividualTraining.DayTick(q,true);IndividualTraining.FocusDayTick(q,true);
                Expect(q.FocusProgress==36 && q.LearningProgress==36,"match day");
            }
            Daily(day);
            foreach(var q in new[]{senior,youth})
            {
                Expect(q.FocusProgress>36 && q.LearningProgress>36,"resume");
                Log("resume",0,q==senior?"senior":"youth",36,q.LearningProgress,36,q.FocusProgress);
            }
            club.IsHuman=false;club.YouthPlayerIds.Remove(youth.Id);club.PlayerIds.Insert(index,youth.Id);
        }

        // Aynı oyuncu ve aynı tohum. Gerçek sonuç uygulamasını ve motorun kullandığı yükü ölç.
        foreach(var (club,away) in fixtures.Skip(2))
        {
            int id=starters[club.Id].PlayerAt("MCR")!.Value;
            var q=world.GetPlayer(id);
            q.BackFromInjury=true;q.Sharpness=38;q.Condition=72;
            var games=new List<Match>();
            DateTime date=today.AddDays(-18);
            void Play(int minutes)
            {
                var game=new Match{Date=date,HomeClubId=club.Id,AwayClubId=away.Id,Competition=CompetitionKind.Friendly};
                var rep=new MatchReport{TotalSeconds=5400,Seed=204};
                rep.Players.Add(new PlayerMatch{PlayerId=id,Slot="MCR",Team=0,OnSecond=minutes<0?-1:5400-minutes*60,EnergyEnd=72});
                typeof(GameSession).GetMethod("ApplyResult",StateFields)!.Invoke(session,new object[]{game,rep});
                games.Add(game);world.Friendlies.Add(game);date=date.AddDays(4);
            }
            (double gap,double risk,double tire,double rotation) Values()
            {
                var engine=new MatchSim(world);engine.Begin(Team(club),Team(away),1702);
                var a=((IEnumerable)Read(engine,"_all")).Cast<object>().Single(x=>((Player)Read(x,"P")).Id==id);
                double rotation=(double)typeof(MatchSim).GetMethod("RotationEnergy",StateFields|BindingFlags.Static)!.Invoke(null,new[]{a})!;
                return ((double)Read(a,"ReturnLoad"),(double)Read(a,"BackRisk"),(double)Read(a,"BackTire"),rotation);
            }
            Play(-1);Play(0);Expect(q.BackFromInjury,"unused or zero seconds");
            var start=Values();Play(5);var cameo=Values();
            Expect(q.BackFromInjury && start.risk>cameo.risk && cameo.risk>1.15,"five minutes");
            Play(45);var middle=Values();
            Expect(q.BackFromInjury && middle.tire<cameo.tire && middle.rotation>cameo.rotation,"partial return");
            Play(90);var done=Values();
            Expect(!q.BackFromInjury && done.gap==0 && done.risk==1 && done.tire==1,"completed");
            Log("return",id,"risk",start.risk,cameo.risk,middle.risk,done.risk);
            Log("return",id,"energy",start.tire,cameo.tire,middle.tire,done.tire);
            Log("return",id,"rotation",start.rotation,cameo.rotation,middle.rotation,done.rotation);
            foreach(var f in games)world.Friendlies.Remove(f);
            q.BackFromInjury=true;
            double Fit(int rhythm,int con){q.Sharpness=rhythm;q.Condition=con;return Values().risk;}
            double low=Fit(35,70),steady=Fit(70,70),fit=Fit(70,100);
            Expect(low>steady && steady>fit,"readiness");
            Log("return",id,"readiness",low,steady,fit);
            var old=new Match{Played=true,Date=today.AddDays(-22),Summary=new MatchSummary(),Competition=CompetitionKind.Friendly};
            old.Summary.Players.Add(new MatchPlayerLine{PlayerId=id,Slot="MCR",Minutes=120});world.Friendlies.Add(old);
            double Credit(int ago){old.Date=today.AddDays(-ago);return Fitness.RecentLoads(world,today).GetValueOrDefault(id).AdaptedMinutes;}
            Expect(Credit(22)==0 && Credit(21)>0 && Credit(21)<Credit(14) && Credit(14)<Credit(7) && Credit(1)==75 && Credit(0)==0,"exposure window");
            Log("return",id,"window",Credit(1),Credit(7),Credit(14),Credit(21));
            world.Friendlies.Remove(old);
            var rng=new Random(13);
            Injuries.Apply(q,Injuries.Make(InjurySeverity.Light,today,rng),rng);
            Expect(!q.BackFromInjury && q.Injured,"reset on relapse");
            q.Injury=null;
        }


        CheckInjuryOrder();
        // Tekrarlanabilir çekilişlerle iki mekanizmayı ve dört dereceyi ayrı ayrı sına.
        var muscleDegrees=new HashSet<InjurySeverity>();var contactDegrees=new HashSet<InjurySeverity>();
        var aNames=new HashSet<string>();var bNames=new HashSet<string>();
        for(int i=0;i<Math.Max(128,count);i++)
        {
            int seed=74001+i;
            var (c,d)=fixtures[2];
            var a=Team(c);var b=Team(d);
            foreach(var q in a.Players.Concat(b.Players))q.BackFromInjury=true;
            var engine=new MatchSim(world);engine.Begin(a,b,seed);
            var rep=(MatchReport)Read(engine,"_r");
            var ball=Read(engine,"_b");
            void State(string state)=>Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),state));
            void Check()=>typeof(MatchSim).GetMethod("InjuryCheck",StateFields)!.Invoke(engine,null);
            object Call(string method,object arg)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(engine,new[]{arg})!;
            var people=((IEnumerable)Read(engine,"_all")).Cast<object>().Where(o=>(string)Read(o,"Slot")=="MCR").ToArray();
            Set(engine,"_tm",15d);State("Dead");Set(engine,"_rng",new CardRoll(0));
            Check();
            Expect(rep.Events.All(e=>e.Type!=MatchEventType.Injury) && engine.ActivePlayerSeconds==0,"dead");
            State("Held");
            foreach(var x in people)
            {
                Set(x,"VX",0.0);Set(x,"VY",0.0);
                double rest=(double)Call("InjuryWeight",x);
                Set(x,"VX",7.0);
                double sprint=(double)Call("InjuryWeight",x);
                Expect(sprint>rest,"sprint without opponent");
                double contact=(double)Call("ContactWeight",x);
                double before=(double)Read(x,"BackRisk");
                Set(x,"BackRisk",1.0);
                Expect(contact>0 && contact==(double)Call("ContactWeight",x) && (double)Call("InjuryWeight",x)<sprint,"independent exposures");
                Set(x,"BackRisk",before);
            }
            double severityRoll=new[]{0.1,0.55,0.85,0.99}[(i/2)%4];
            if(i%2==0)
            {
                var teams=(object[])Read(engine,"_t");
                var carrier=people.Single(x=>(int)Read(x,"Team")==1);
                var defender=people.Single(x=>(int)Read(x,"Team")==0);
                Set(engine,"_rng",new InjuryRoll(0.999,0,i%4==0?0:0.999,severityRoll));
                typeof(MatchSim).GetMethod("Foul",StateFields)!.Invoke(engine,
                    new object[]{teams[1],teams[0],carrier,defender,MatchPhase.Create,Lane.Centre,false});
                Check();
            }
            else
            {
                Set(engine,"_rng",new InjuryRoll(0,0.5,severityRoll,0,0.5,severityRoll));
                Check();
            }
            CheckContacts(rep);
            var packet=SuperLig.Core.Net.MatchReportCodec.EncodeDay(new[]{"sample"},new[]{rep});
            var copy=SuperLig.Core.Net.MatchReportCodec.DecodeDay(packet).reps.Single();
            var hits=copy.Events.Where(e=>e.Type==MatchEventType.Injury).GroupBy(e=>e.PlayerId).Select(g=>g.First()).ToArray();
            Expect(hits.Length==(i%2==0?1:2),"forced incidents");
            foreach(var hit in hits)
            {
                var cause=Injuries.MatchCause(copy,hit.PlayerId);
                Expect(hit.Severity.HasValue && cause==Injuries.MatchCause(rep,hit.PlayerId),"report round trip");
                Expect(cause==(i%2==0?Injuries.Cause.Contact:Injuries.Cause.Muscle),"injury mechanism");
                var severity=hit.Severity!.Value;
                (cause==Injuries.Cause.Muscle?muscleDegrees:contactDegrees).Add(severity);
                var rng=new Random(seed+hit.Team);
                var injury=Injuries.Make(severity,today,rng,cause);
                (cause==Injuries.Cause.Muscle?aNames:bNames).Add(injury.Name);
                var returner=world.GetPlayer(hit.PlayerId);
                var original=returner.Injury;int con=returner.Condition,sharp=returner.Sharpness;
                bool marker=returner.BackFromInjury;
                returner.BackFromInjury=true;returner.Injury=null;
                var game=new Match{HomeClubId=c.Id,AwayClubId=d.Id,Date=today,Competition=CompetitionKind.Friendly};
                var one=new MatchReport{TotalSeconds=5400,Seed=seed};
                one.Events.Add(hit);
                one.Players.Add(new PlayerMatch{Team=hit.Team,PlayerId=hit.PlayerId,Slot="MCR",OnSecond=0,OffSecond=1000,EnergyEnd=65,Injury=severity});
                typeof(GameSession).GetMethod("ApplyResult",StateFields)!.Invoke(session,new object[]{game,one});
                Expect(returner.Injured && !returner.BackFromInjury && returner.Injury!.Severity==severity,"relapse severity");
                (cause==Injuries.Cause.Muscle?aNames:bNames).Add(returner.Injury!.Name);
                returner.Injury=original;returner.BackFromInjury=marker;returner.Condition=con;returner.Sharpness=sharp;
                var bounds=Injuries.Window(severity);
                Expect(injury.TotalDays>=bounds.min && injury.TotalDays<=bounds.max,"duration");
                Log("forced",seed,cause.ToString(),hit.PlayerId,hit.OtherId,(int)severity,injury.TotalDays);
            }
        }
        Expect(muscleDegrees.Count==4 && contactDegrees.Count==4 && !aNames.Overlaps(bNames),"severity and mechanisms");
        double playerHours=0;
        int contacts=0,muscles=0,collisions=0;
        for(int i=0;i<count;i++)
        {
            var (c,d)=fixtures[i%4];var a=Team(c);var b=Team(d);
            a.Human=b.Human=false;
            var engine=new MatchSim(world);
            var rep=engine.Play(a,b,74150+i);
            var hits=rep.Events.Where(e=>e.Type==MatchEventType.Injury).GroupBy(e=>e.PlayerId).Select(g=>g.First()).ToArray();
            foreach(var e in hits)
            {
                Expect(engine.InjuryFromSecond==0 && e.At>=0,"ilk düdük");
                if(e.OtherId>=0) Expect(rep.Events.Any(k=>k.At==e.At && (k.Type is MatchEventType.Tackle or MatchEventType.Foul) &&
                    (k.PlayerId==e.OtherId && k.OtherId==e.PlayerId || k.OtherId==e.OtherId && k.PlayerId==e.PlayerId)),"real opponent");
            }
            CheckContacts(rep);
            Expect(engine.ContactCount==rep.Events.Count(e=>e.ContactId>0 && e.Type!=MatchEventType.Injury),"temas toplamı");
            playerHours+=engine.ActivePlayerSeconds/3600;
            contacts+=engine.ContactCount;
            muscles+=hits.Count(e=>e.OtherId<0);
            collisions+=hits.Count(e=>e.OtherId>=0);
            Log("live",74150+i,"AI",hits.Count(e=>e.OtherId==-1),hits.Count(e=>e.OtherId>=0),
                rep.Events.Count(e=>e.Type==MatchEventType.Tackle),rep.Events.Count(e=>e.Type==MatchEventType.Foul));
        }
        Log("exposure",count,"muscle-per-1000-player-hours",muscles,playerHours,1000*muscles/Math.Max(1e-9,playerHours));
        Log("exposure",count,"contact-per-1000-contacts",collisions,contacts,1000.0*collisions/Math.Max(1,contacts));



        {
            var club=fixtures[0].B;
            var group=world.PlayersOf(club).Where(q=>!q.IsGoalkeeper).OrderBy(q=>q.Id).Take(5).ToArray();
            var patient=group[0];var oldStaff=club.StaffIds.ToArray();club.StaffIds.Clear();
            var therapist=new Staff{Id=world.Staff.Select(s=>s.Id).DefaultIfEmpty().Max()+1,ClubId=club.Id,Role=StaffRole.Physio};
            world.Staff.Add(therapist);
            void Start(Player q,int days)
            {
                q.Sharpness=80;q.Condition=25;q.BackFromInjury=false;
                q.Injury=new Injury{Start=today,TotalDays=days,Severity=InjurySeverity.Medium};
            }
            int Recover(int age,int skill)
            {
                club.StaffIds.Clear();if(skill>0)club.StaffIds.Add(therapist.Id);
                therapist.Attr[(int)StaffAttr.Physiotherapy]=skill;
                Start(patient,50);patient.Age=age;
                int days=0;
                while(patient.Injured && days<100)Injuries.DayTick(world,club,today.AddDays(++days));
                Expect(!patient.Injured && patient.BackFromInjury && patient.Condition>=70 && patient.Sharpness<80,"return from treatment");
                return days;
            }
            int plain=Recover(25,0),average=Recover(25,10),best=Recover(25,20),older=Recover(35,20);
            Expect(plain==50 && best<average && average<plain && older>best,"physio and age");
            Log("clinic",0,"days",plain,average,best,older);
            for(int i=0;i<5;i++){Start(group[i],55-i);group[i].Age=25;}
            Injuries.DayTick(world,club,today.AddDays(1));
            double high=group[0].Injury.Progress,low=group[4].Injury.Progress;
            Expect(group.Take(4).All(q=>q.Injury.Progress==high) && high>1 && low==1,"four patients");
            group[0].Injury=null;Injuries.DayTick(world,club,today.AddDays(2));
            Expect(Math.Abs(group[4].Injury.Progress-low-high)<1e-6,"treatment slot released");
            Log("clinic",0,"capacity",high,low,group[4].Injury.Progress-low,StaffEffects.PhysioPatients);
            foreach(var q in group)q.Injury=null;
            club.StaffIds.Clear();club.StaffIds.AddRange(oldStaff);world.Staff.Remove(therapist);
            foreach(var sev in Enum.GetValues<InjurySeverity>())
            {
                var sample=patient.MatchCopy();sample.Condition=12;
                var rng=new Random(7412);Injuries.Apply(sample,Injuries.Make(sev,today,rng),rng);
                Expect(sample.Condition<=12,"injury cannot restore energy");
            }
            var open=default(Fitness.MatchLoad);
            patient.BackFromInjury=true;patient.Sharpness=35;patient.Condition=70;
            double gap=open.ReturnLoad(patient);
            double hard=Fitness.TrainingExposure(6,gap),easy=Fitness.TrainingExposure(1,gap);
            Expect(hard>6 && easy<1 && Fitness.TrainingExposure(0,gap)==0 && Fitness.TrainingExposure(6,0)==6,"training exposure");
            Log("rehab",0,"training",Fitness.TrainingDose(gap),easy,hard,Fitness.TrainingExposure(6,0));
            int day=Enumerable.Range(9,16).First(d=>!session.IsMatchDay(club.Id,d));
            var date=world.Settings.SeasonStart.AddDays(day);
            var match=new Match{Played=true,Competition=CompetitionKind.Friendly,Date=date.AddDays(-4),HomeClubId=club.Id,
                AwayClubId=fixtures[0].A.Id,Summary=new MatchSummary()};
            match.Summary.Players.Add(new MatchPlayerLine{PlayerId=patient.Id,Slot="MCR",Minutes=45});
            world.Friendlies.Add(match);
            var bytes=SuperLig.Core.Save.SaveGame.ToBytes(session,0);
            var loaded=SuperLig.Core.Save.SaveGame.FromBytes(bytes,out _);
            var copy=loaded.World.GetPlayer(patient.Id);
            var recent=Fitness.RecentLoads(loaded.World,date)[patient.Id];
            Expect(copy.BackFromInjury && recent.AdaptedMinutes==45 && recent.ReturnLoad(copy)==0.625,"saved adaptation");
            var team=loaded.World.GetClub(club.Id);
            int RunDay(TrainingSession kind,bool back)
            {
                copy.Condition=70;copy.Sharpness=35;copy.BackFromInjury=back;
                team.Training.Set(day,kind,kind);
                double factor=StaffEffects.RecoveryFactor(loaded.World,team);
                int week=(int)typeof(GameSession).GetMethod("WeeklyTrainingLoad",StateFields)!.Invoke(loaded,new object[]{team,day,6})!;
                double load=kind==TrainingSession.Rest?0:recent.ReturnLoad(copy);
                int expected=Fitness.DailyGain(copy,factor,day,loaded.World.Settings.Seed,kind,kind,false,load)
                    -(kind==TrainingSession.Rest?0:(int)Math.Round(2*Fitness.TrainingStrain(recent,week,6)*Fitness.TrainingDose(load)));
                typeof(GameSession).GetMethod("DailyCondition",StateFields)!.Invoke(loaded,new object[]{day,date.DayOfWeek});
                Expect(!copy.Injured && copy.Condition==70+expected,"daily dose "+kind+" "+(copy.Condition-70)+"/"+expected);
                return copy.Condition-70;
            }
            int rehab=RunDay(TrainingSession.Physical,true),full=RunDay(TrainingSession.Physical,false);
            int rest=RunDay(TrainingSession.Rest,true),normalRest=RunDay(TrainingSession.Rest,false);
            Expect(rehab>full && rest==normalRest && rest>rehab,"adjusted recovery");
            Log("rehab",0,"saved",rehab,full,rest,normalRest);
            world.Friendlies.Remove(match);
        }

        // End scenarios
    }
}
