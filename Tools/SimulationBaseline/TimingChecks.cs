using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    static void CheckClockPacket(MatchReport a,MatchReport b)
    {
        Expect(a.Players.Select(p=>(p.PlayerId,p.OnTime,p.OffTime)).SequenceEqual(
            b.Players.Select(p=>(p.PlayerId,p.OnTime,p.OffTime))),"Giriş ve çıkış saatleri");
        for(double at=0;at<=a.EndSeconds;at+=MatchSim.Dt)
        {
            var x=a.PossessionAt(at);var y=b.PossessionAt(at);
            if((x.Home,x.Away,x.Neutral)!=(y.Home,y.Away,y.Neutral))
                throw new InvalidDataException($"Kontrol çizelgesi {a.Seed}/{at}");
        }
        for(int side=0;side<2;side++)
            Expect(a.Stats[side].PossessionSeconds==b.Stats[side].PossessionSeconds &&
                a.Possession.Percent(side)==b.Possession.Percent(side),"Kontrol toplamı");
    }

    static void CheckClockSummary(MatchReport r, MatchSummary s)
    {
        var p=r.Possession;
        Expect(s.NeutralSeconds==p.Neutral && s.Teams[0].ControlSeconds==p.Home &&
            s.Teams[1].ControlSeconds==p.Away && s.Teams[0].Possession==p.Percent(0) &&
            s.Teams[1].Possession==p.Percent(1),"Kayıtlı top kontrolü");
        int end=r.ShootoutSeconds>0?Math.Min(r.ShootoutSeconds,r.TotalSeconds):r.TotalSeconds;
        foreach(var player in r.Players.Where(p=>p.Played))
        {
            var stored=s.Players.Single(p=>p.PlayerId==player.PlayerId && p.Team==player.Team);
            Expect(stored.HasInterval && stored.OnSecond==player.OnTime &&
                stored.OffSecond==(player.OffTime<0?end:Math.Min(player.OffTime,end)) &&
                stored.OffSecond<=end,"Kayıtlı oyuncu aralığı");
        }
    }

    void CheckPossessionClock(TextWriter log)
    {
        var (home,away)=fixtures[0];
        MatchReport Play(int wait)
        {
            var sim=new MatchSim(world);
            sim.Begin(Team(home),Team(away),4111);
            var ball=Read(sim,"_b");
            object h=CardPlayer(sim,0),v=CardPlayer(sim,1);
            var record=typeof(MatchSim).GetMethod("TrackPossession",StateFields)!;
            int i=0;
            void Add(string state,int n,object? holder=null,object? passer=null,bool pass=false,bool shot=false)
            {
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),state));
                Set(ball,"Holder",holder!);Set(ball,"Passer",passer!);
                Set(ball,"PassFlight",pass);Set(ball,"IsShot",shot);
                for(int k=0;k<n;k++){Set(sim,"_tm",++i*MatchSim.Dt);record.Invoke(sim,null);}
            }
            Add("Dead",3);
            Expect(sim.Report.Possession.Label(0)=="—" && MatchSummary.From(sim.Report).Teams[1].Possession==-1,"Veri öncesi yüzde");
            Add("Held",1,h);
            Add("Flight",2,null,h,true);
            Add("Dead",wait);
            Add("Loose",1);
            Add("Flight",1,null,v,false,true);
            Add("Flight",1,null,v);
            Add("Held",5,v);
            var r=sim.Report;r.TotalSeconds=(int)Math.Ceiling(i*MatchSim.Dt);
            var p=r.Possession;
            Expect(p.Home==1.5 && p.Away==2.5 && p.Neutral==1.5 && p.Active==sim.InPlaySeconds &&
                p.Percent(0)==38 && p.Percent(1)==62 && r.PossessionAt(1.99).Percent(0)==-1 &&
                r.PossessionAt(2).Home==0.5 && r.PossessionAt(3).Away==0,"Kontrol, uçuş ve tarafsız süre");
            var wire=RoundTripReport(r);
            CheckClockPacket(r,wire);
            CheckClockSummary(r,MatchSummary.From(wire));
            log.WriteLine($"possession,4111,dead-{wait/2},{p.Home},{p.Away},{p.Neutral},{p.Percent(0)}");
            return r;
        }
        var normal=Play(0).Possession;var delayed=Play(100).Possession;
        Expect(normal.Active==delayed.Active && normal.Percent(0)==delayed.Percent(0),"50 saniye duruş");

        var engine=new MatchSim(world);
        engine.Begin(Team(home),Team(away),4111);
        var b=Read(engine,"_b");double active=0;
        while(engine.Step())
        {
            if(Read(b,"State").ToString()!="Dead")active+=MatchSim.Dt;
            var p=engine.Report.Possession;
            Expect(p.Active==active && p.Home==engine.Report.Stats[0].PossessionSeconds &&
                p.Away==engine.Report.Stats[1].PossessionSeconds,$"Adım bazında etkin süre {engine.Time}: {p.Active}/{active}, {Read(b,"State")}, {engine.Report.Events.LastOrDefault()?.Type}");
        }
        var final=engine.Report;
        CheckClockPacket(final,RoundTripReport(final));CheckClockSummary(final,MatchSummary.From(final));
        var t=final.Possession;
        log.WriteLine($"possession,4111,match,{t.Home},{t.Away},{t.Neutral},{t.Active}");
        Console.WriteLine($"control {t.Home+t.Away} neutral {t.Neutral} active {active} score {final.Score}");
    }

    void CheckSharedTime(TextWriter log,Match game,Club club,DateTime today,int a,int b)
    {
        var original=game.Summary;
        var competition=game.Competition;
        var date=game.Date;
        game.Competition=CompetitionKind.Friendly;
        TrainingEffect History() => TeamTraining.EffectOf(world,club,today);
        void Verify(double enterA,double exitA,double enterB,double exitB,int end,double seconds,
            string label,int shootout=0,int age=1)
        {
            game.Date=today.AddDays(-age);
            var r=new MatchReport{TotalSeconds=end,ShootoutSeconds=shootout,ShootoutEndSeconds=shootout>0?shootout+240:0};
            r.Players.Add(new PlayerMatch{PlayerId=a,Team=0,Started=enterA==0,Slot="MCR",OnTime=enterA,OffTime=exitA});
            r.Players.Add(new PlayerMatch{PlayerId=b,Team=0,Started=enterB==0,Slot="STC",OnTime=enterB,OffTime=exitB});
            game.Summary=MatchSummary.From(RoundTripReport(r));
            CheckClockSummary(r,game.Summary);
            double weighted=Math.Min(90,seconds/60.0)*Math.Max(0,43-age)/42.0;
            double expected=weighted/(weighted+270);
            for(int order=0;order<2;order++)
            {
                var effect=History();
                Expect(!effect.PairEstimated(a,b) && Math.Abs(effect.Pair(a,b)-expected)<1e-10 &&
                    effect.Pair(a,b)==effect.Pair(b,a),"Kesişim "+label);
                game.Summary.Players.Reverse();
            }
            log.WriteLine(FormattableString.Invariant($"overlap,4111,{label},{seconds},{weighted},{expected},{History().Pair(a,b)}"));
        }
        try
        {
            Verify(0,-1,4200,-1,5700,1500,"95+25");
            Verify(4200,-1,4800,-1,5700,900,"25+15");
            Verify(0,4200,4200,-1,5700,0,"handoff");
            Verify(0,3650.5,3620,-1,5700,30.5,"under-minute");
            Verify(0,-1,0,-1,7450,7450,"cap");
            Verify(0,-1,4200,-1,5700,1500,"last-day",age:42);
            Verify(0,-1,4200,-1,5700,1500,"expired",age:43);
            Verify(0,-1,6960.5,-1,7441,480.5,"pens-half",7441);
            Verify(0,-1,6960,-1,7440,480,"extra-time",7440);
            var before=History();
            var session=new GameSession(world,occupiedSeats:1);
            var loaded=SaveGame.FromBytes(SaveGame.ToBytes(session,0),out _);
            var restored=TeamTraining.EffectOf(loaded.World,loaded.World.GetClub(club.Id),today);
            var summary=loaded.World.Friendlies.Last(x=>x.HomeClubId==club.Id && x.Date==game.Date).Summary;
            Expect(before.Pair(a,b)==restored.Pair(a,b) && !restored.PairEstimated(a,b) &&
                summary.Players.Single(p=>p.PlayerId==b).OnSecond==6960 &&
                summary.Players.All(p=>p.OffSecond==7440) && summary.Teams.All(t=>t.Possession==-1),
                "Ortak süre ve kontrol verisi olmayan maçın kaydı");
            Console.WriteLine("Ortak süre, uzatma, seri penaltı, sıra, tavan, geçmiş ağırlığı ve kayıt geçti.");
        }
        finally{game.Summary=original;game.Date=date;game.Competition=competition;}
    }
}
