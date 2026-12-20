using System.Collections;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    sealed class CardRoll : Random
    {
        readonly double value;
        public CardRoll(double value) : base(1) { this.value=value; }
        public override double NextDouble() => value;
    }

    static void CheckDismissals(MatchReport report)
    {
        var events=report.Events.Where(e=>e.Type==MatchEventType.RedCard).ToArray();
        Expect(events.Length==report.Players.Count(p=>p.Red) && events.Length==report.Stats.Sum(s=>s.Reds),
            $"İhraç sayısı {report.Seed}");
        foreach(var e in events)
        {
            var player=report.Players.Single(p=>p.PlayerId==e.PlayerId && p.Team==e.Team);
            Expect(e.Dismissal!=DismissalKind.Unknown && player.Red && player.Dismissal==e.Dismissal &&
                player.OffSecond==e.Second && (e.Dismissal!=DismissalKind.SecondYellow || player.Yellow>0),
                $"İhraç kaydı {report.Seed}/{e.PlayerId}");
        }
    }

    static object CardPlayer(MatchSim sim, int team) =>
        ((IEnumerable)Read(((object[])Read(sim,"_t"))[team],"All")).Cast<object>()
            .First(p=>(bool)Read(p,"_on") && (string)Read(p,"Slot")!="GK");

    public void CheckCardRules()
    {
        var (a,b)=fixtures[0];
        var sim=new MatchSim(world);
        object? Invoke(string name,params object[] args) =>
            typeof(MatchSim).GetMethod(name,StateFields)!.Invoke(sim,args);
        void Begin(int seed=310001)
        {
            sim.Begin(Team(a),Team(b),seed);
            Set(sim,"_tm",15d);
        }
        Begin();
        var attacker=CardPlayer(sim,1);
        var defender=CardPlayer(sim,0);
        (double red,double yellow) Odds(bool behind) =>
            ((double,double))Invoke("CardChances",attacker,defender,MatchPhase.Create,behind)!;
        var early=Odds(true);
        Expect(sim.CardFromSecond==0 && early.red>0 && early.yellow>0 && early.yellow>=Odds(false).yellow,"Erken kart bağlamı");
        Set(sim,"_tm",2200d);
        Expect(early==Odds(true),"Zamana bağlı kart katsayısı");
        Begin();
        defender=CardPlayer(sim,0);attacker=CardPlayer(sim,1);
        var ballState=Read(sim,"_b");
        Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
        Set(ballState,"State",Enum.Parse(Read(ballState,"State").GetType(),"Held"));
        Set(ballState,"Holder",attacker);
        Set(attacker,"X",52d);Set(attacker,"Y",34d);
        Set(defender,"X",52.1d);Set(defender,"Y",34d);Set(attacker,"BlockedBy",defender);
        Set(sim,"_rng",new CardRoll(0.45));
        Invoke("Tackles");
        Expect(sim.Report.Events.Any(e=>e.Type==MatchEventType.Tackle && e.Second==15) &&
            !sim.Report.Events.Any(e=>e.Type==MatchEventType.Foul || e.Type==MatchEventType.YellowCard ||
                e.Type==MatchEventType.RedCard),"Temiz müdahalede faul veya kart");
        foreach(var kind in new[]{DismissalKind.StraightRed,DismissalKind.SecondYellow,DismissalKind.Unknown})
        {
            Begin();
            defender=CardPlayer(sim,0);attacker=CardPlayer(sim,1);
            var teams=(object[])Read(sim,"_t");
            var pm=(PlayerMatch)Read(defender,"Rec");
            pm.Yellow=1;sim.Report.Stats[0].Yellows=1;
            var odds=Odds(true);
            double roll=kind==DismissalKind.StraightRed?odds.red/2:
                kind==DismissalKind.SecondYellow?odds.red+odds.yellow/2:0.999999;
            Set(sim,"_rng",new CardRoll(roll));
            Invoke("Foul",teams[1],teams[0],attacker,defender,MatchPhase.Create,Lane.Centre,true);
            bool sent=kind!=DismissalKind.Unknown;
            Expect(pm.Red==sent && pm.Dismissal==kind && sim.Live(0).Count(p=>p.OnPitch)==(sent?10:11),"Faul kararı "+kind);
            Expect(pm.Yellow==1 && sim.Report.Stats[0].Yellows==1,"Önceki sarı değişti");
            CheckDismissals(sim.Report);
            var wire=RoundTripReport(sim.Report);
            CheckReportFields(sim.Report,wire,sim.Report.Seed);
            Expect(MatchSummary.From(wire).Players.Single(p=>p.PlayerId==pm.PlayerId).Dismissal==kind,"Özette ihraç");
        }

        // Aynı gecikmeyi iki kez cezalandırma ve hiçbir koşulda ihraç edilen oyuncuya topu verme.
        foreach(string name in new[]{"ThrowIn","GoalKick","Corner","FreeKick"})
        {
            Begin();
            var team=((object[])Read(sim,"_t"))[0];
            Set(Read(team,"D"),"TimeWaste",1d);
            var kind=Enum.Parse(Read(sim,"_restart").GetType(),name);
            double x=name=="GoalKick"?5.5:name=="Corner"?105:84;
            Invoke("SetRestart",kind,0,x,name=="ThrowIn"||name=="Corner"?0d:34d,3d);
            var old=Read(sim,"_taker");
            var record=(PlayerMatch)Read(old,"Rec");
            record.Yellow=1;sim.Report.Stats[0].Yellows=1;
            int stop=(int)Read(sim,"_stop");
            Set(sim,"_rng",new CardRoll(0.00001));
            Invoke("ExecuteRestart");
            var next=Read(sim,"_taker");
            var ball=Read(sim,"_b");
            Expect(record.Red && record.Dismissal==DismissalKind.SecondYellow && !ReferenceEquals(next,old) &&
                (bool)Read(next,"_on") && Read(ball,"Holder")==null && Read(sim,"_restart").Equals(kind) &&
                (int)Read(sim,"_stop")==stop && sim.Live(0).Count(p=>p.OnPitch)==10 &&
                sim.Live(0).Count(p=>p.OnPitch && p.Gk)==1,"Kullanıcı değişimi "+name);
            Expect(!((IEnumerable)Read(sim,"_throwMates")).Cast<object>().Contains(old),"Taç hedefi");
            Set(sim,"_rng",new Random(314));
            int start=sim.Report.Events.Count;
            for(int i=0;i<60 && Read(sim,"_restart").Equals(kind) && (int)Read(sim,"_stop")==stop;i++)
            {
                sim.Step();
                Expect(!ReferenceEquals(Read(ball,"Holder"),old),"Atılan oyuncu top aldı");
            }
            Expect(!Read(sim,"_restart").Equals(kind) || (int)Read(sim,"_stop")!=stop,"Duruş ilerlemedi "+name);
            Expect(sim.Report.Stats[0].Yellows==1 && sim.Report.Stats[0].Reds==1 &&
                !sim.Report.Events.Skip(start).Any(e=>e.PlayerId==record.PlayerId),"Tekrar ihraç "+name);
            if(name=="Corner") Expect(sim.Report.Stats[0].Corners==1,"Çift korner");
            CheckDismissals(sim.Report);
            CheckReportFields(sim.Report,RoundTripReport(sim.Report),sim.Report.Seed);
        }
        Console.WriteLine("Kart olasılıkları, iki ihraç türü ve dört duran top geçti.");
    }

    public void DisciplineChecks(TextWriter file)
    {
        CheckCardRules();
        var (a,b)=fixtures[0];
        var session=new GameSession(world,occupiedSeats:2){Online=true,SetupComplete=true};
        var cfg=GameConfig.Current;
        var sim=new MatchSim(world);
        sim.Begin(Team(a),Team(b),310101);
        var players=sim.Live(0).Where(p=>p.OnPitch && !p.Gk).ToList();
        var direct=players[0].Rec;
        var second=players[1].Rec;
        var threshold=players[2].Rec;
        var youth=world.GetPlayer(direct.PlayerId);
        var other=world.GetPlayer(second.PlayerId);
        var limit=world.GetPlayer(threshold.PlayerId);
        world.MoveToYouth(youth,a);
        limit.GroupYellows[0]=cfg.SuspensionYellowLimit-1;
        var team=((object[])Read(sim,"_t"))[0];
        var members=((IEnumerable)Read(team,"All")).Cast<object>().ToArray();
        foreach(var pm in new[]{direct,second,threshold}) pm.Yellow=1;
        sim.Report.Stats[0].Yellows=3;
        foreach(var pm in new[]{direct,second})
        {
            var p=members.Single(x=>((Player)Read(x,"P")).Id==pm.PlayerId);
            typeof(MatchSim).GetMethod("SendOff",StateFields)!.Invoke(sim,new[]{team,p,"test",pm==direct});
        }
        CheckDismissals(sim.Report);
        var remote=RoundTripReport(sim.Report);
        var date=world.Calendar.Today;
        Match Game(CompetitionKind competition,int round) =>
            new Match{HomeClubId=a.Id,AwayClubId=b.Id,Date=date.AddDays(round-1),Round=round,Competition=competition};
        void Apply(Match m,MatchReport report)
        {
            typeof(GameSession).GetMethod("ApplyResult",StateFields)!.Invoke(session,new object[]{m,report});
        }
        var match=Game(CompetitionKind.SuperLig,1);
        world.Fixture.Matches.Add(match);
        Apply(match,remote);
        file.WriteLine("stage,youth,secondYellow,accumulated,europe");
        void Check(string step,int domestic,int one,int europe)
        {
            file.WriteLine($"{step},{youth.Bans[0]},{other.Bans[0]},{limit.Bans[0]},{youth.Bans[1]}");
            Expect(youth.Bans[0]==domestic && other.Bans[0]==one && limit.Bans[0]==one && youth.Bans[1]==europe &&
                youth.AvailableFor(CompetitionKind.SuperLig)==(domestic==0) && limit.GroupYellows[0]==0,"Ceza "+step);
        }
        Check("new",cfg.SuspensionStraightRed,cfg.SuspensionSecondYellow,0);
        youth.Bans[1]=1;
        session=SaveGame.FromBytes(SaveGame.ToBytes(session,0),out _);
        var saved=session.World;
        var stored=saved.Fixture.Matches.Single(f=>f.Key==match.Key).Summary;
        Expect(stored.Players.Single(p=>p.PlayerId==direct.PlayerId).Dismissal==DismissalKind.StraightRed &&
            stored.Players.Single(p=>p.PlayerId==second.PlayerId).Dismissal==DismissalKind.SecondYellow,"Kayıt türü");
        youth=saved.GetPlayer(direct.PlayerId);other=saved.GetPlayer(second.PlayerId);limit=saved.GetPlayer(threshold.PlayerId);
        Check("reload",2,1,1);
        Apply(Game(CompetitionKind.Friendly,2),new MatchReport{TotalSeconds=5400});
        Check("friendly",2,1,1);
        Apply(Game(CompetitionKind.EuropaLeague,3),new MatchReport{TotalSeconds=5400});
        Check("europe",2,1,0);
        var club=saved.GetClub(a.Id);
        Expect(club.YouthPlayerIds.Contains(youth.Id),"Genç oyuncunun kulübü");
        club.PlayerIds.Add(youth.Id);
        Apply(Game(CompetitionKind.FaCup,4),new MatchReport{TotalSeconds=5400});
        Check("domestic-duplicate",1,0,0);
        club.PlayerIds.Remove(youth.Id);
        Apply(Game(CompetitionKind.SuperLig,5),new MatchReport{TotalSeconds=5400});
        Check("domestic-youth",0,0,0);
    }
}
