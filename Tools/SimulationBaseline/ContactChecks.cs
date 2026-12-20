using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Yalnız test motoruna takılır. Sahne bittikten sonra üretim ayarlarına dokunulmaz.
    sealed class InjuryRoll : Random
    {
        readonly Queue<double> rolls;
        public InjuryRoll(params double[] values) : base(1) => rolls=new Queue<double>(values);
        public override double NextDouble() => rolls.Count==0 ? 0.999999 : rolls.Dequeue();
    }

    static void CheckContacts(MatchReport report)
    {
        var seen=new Dictionary<int,MatchEvent>();
        var used=new HashSet<int>();
        foreach(var e in report.Events)
        {
            if(e.Type is MatchEventType.Tackle or MatchEventType.Foul)
            {
                Expect(e.ContactId>=0 && (e.Type!=MatchEventType.Foul || e.ContactId>0),"Faul teması");
                if(e.ContactId>0)
                    Expect(e.ContactRisk>=0 && e.ContactRisk<=1 && e.ContactId==seen.Count+1 &&
                           seen.TryAdd(e.ContactId,e),"Mükerrer temas");
            }
            if(e.Type!=MatchEventType.Injury) continue;
            Expect(e.At>=0 && e.Severity.HasValue && e.PlayerId>=0,"Sakatlık kaydı");
            if(e.OtherId<0) { Expect(e.ContactId==0,"Rakipsiz temas");continue; }
            Expect(seen.TryGetValue(e.ContactId,out var k) && used.Add(e.ContactId) &&
                k.At==e.At && k.ContactRisk==e.ContactRisk && e.OtherId!=e.PlayerId &&
                ((k.PlayerId==e.OtherId && k.OtherId==e.PlayerId) ||
                 (k.OtherId==e.OtherId && k.PlayerId==e.PlayerId)),"Temas zamanı, tarafları veya tekrar");
        }
        var summary=MatchSummary.From(report);
        for(int side=0;side<2;side++)
        {
            var s=report.Stats[side];var f=summary.Teams[side];
            int fouls=report.Events.Count(e=>e.Type==MatchEventType.Foul && e.Team==side);
            int wins=report.Events.Count(e=>e.Type==MatchEventType.Tackle && !e.Success && e.Team!=side);
            int dribbles=report.Events.Count(e=>e.Type==MatchEventType.Tackle && e.Success && e.Team==side);
            Expect(s.Fouls==fouls && s.TacklesWon==wins && s.Dribbles==dribbles &&
                   s.Tackles==wins+fouls+report.Stats[1-side].Dribbles &&
                   (s.Tackles,s.TacklesWon,s.Dribbles,s.Fouls)==(f.Tackles,f.TacklesWon,f.Dribbles,f.Fouls),
                   $"Müdahale sayıları {report.Seed}/{side}");
        }
    }

    void CheckInjuryOrder()
    {
        var (a,b)=fixtures[0];
        var sim=new MatchSim(world);
        object h=null!,d=null!;
        object? Call(string name,params object[] args) =>
            typeof(MatchSim).GetMethod(name,StateFields)!.Invoke(sim,args);
        void Begin()
        {
            sim.Begin(Team(a),Team(b),320001);
            Set(sim,"_tm",15d);
            Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            var ball=Read(sim,"_b");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
            h=CardPlayer(sim,1); d=CardPlayer(sim,0);
            Set(ball,"Holder",h);
            Set(h,"X",52d);Set(h,"Y",34d);Set(d,"X",52.1d);Set(d,"Y",34d);Set(h,"BlockedBy",d);
            Expect(sim.ActivePlayerSeconds==0 && sim.ContactCount==0 && sim.InjuryFromSecond==0,"Yeni maç");
        }
        PlayerMatch Rec(object x)=>(PlayerMatch)Read(x,"Rec");
        void Verify()
        {
            CheckContacts(sim.Report);
            var remote=RoundTripReport(sim.Report);
            CheckContacts(remote);CheckReportFields(sim.Report,remote,sim.Report.Seed);
            Expect(sim.ContactCount==1 && sim.Report.Events.Count(e=>e.Type==MatchEventType.Injury)==1,"Tek sakatlık");
        }

        Begin();
        Set(sim,"_rng",new InjuryRoll());
        Call("InjuryCheck");
        Expect(sim.ActivePlayerSeconds==22*MatchSim.Dt && !sim.Report.Events.Any(e=>e.Type==MatchEventType.Injury),"Temassız kontrol");
        // Aynı temas. Savunmacı kazanırsa temiz top kapma, ihlalde yalnız faul.
        foreach(bool foul in new[]{false,true})
        {
            Begin();
            var att=Rec(h);var def=Rec(d);double before=def.Points;
            Set(sim,"_rng",foul ? new CardRoll(0.000001) : new InjuryRoll(0,0,0.999,0,0,0,0,0,0,0,0,0,0,0,0));
            Call("Tackles");
            var stats=sim.Report.Stats[0];
            Expect(stats.Tackles==1 && stats.Fouls==(foul?1:0) && stats.TacklesWon==(foul?0:1) &&
                   def.DuelsWon==stats.TacklesWon && att.DuelsLost==stats.TacklesWon &&
                   att.DuelsWon==0 && def.DuelsLost==0,"Faulle top kapma kredisi");
            Expect(!foul || (def.Red && Math.Abs(def.Points-before+0.62)<1e-7 &&
                   !sim.Report.Events.Any(e=>e.Type==MatchEventType.Tackle)),"Kart ve faul puanı");
            Expect(att.Injury.HasValue,"İlk dakikada temas");
            if(foul)
            {
                for(int i=0;i<6;i++){Set(sim,"_tm",15.5+0.5*i);Call("InjuryCheck");}
                Expect(sim.ActivePlayerSeconds==0,"Duruşta efor");
            }
            Verify();
        }
        // Başarılı çalımın ardından faul. Sakatlanan için emir zaten sırada.
        Begin();
        var teams=(object[])Read(sim,"_t");
        var attacker=Rec(h);
        var target=sim.Live(1).First(p=>!p.OnPitch && !p.Used && !p.Gk);
        var left=sim.SubsLeft(1);
        var wait=sim.DispatchCommand(1,new MatchCommandRecord{Kind=GameSession.MatchCmdSub,
            RequestId=Guid.NewGuid(),A=attacker.PlayerId,B=target.PlayerId});
        Expect(wait.State==MatchSim.ChangeState.Pending,"Sırada değişiklik");
        Call("CleanDuel",h,d,false,MatchPhase.Create,Lane.Centre,"",0.03,0.02);
        Set(sim,"_rng",new InjuryRoll(0.999,0,0,0.999));
        Call("Foul",teams[1],teams[0],h,d,MatchPhase.Create,Lane.Centre,true);
        Expect(attacker.Injury==InjurySeverity.Serious && attacker.OffSecond==15 &&
               sim.Report.Stats[1].Dribbles==1 && attacker.DuelsWon==1 && sim.Report.Stats[0].TacklesWon==0 &&
               sim.Gaps(1).Count()==1 && sim.SubsLeft(1)==left,"Çalım, faul ve zorunlu çıkış");
        Expect(!ReferenceEquals(Read(sim,"_taker"),h),"Sakat duran top kullanıcısı");
        sim.ResolveChanges();sim.ResolveChanges();
        Expect(wait.State==MatchSim.ChangeState.Applied && sim.SubsLeft(1)==left-1 && !sim.Gaps(1).Any() &&
            sim.Live(1).Any(p=>p.OnPitch && p.PlayerId==target.PlayerId),"Tek yedek girişi");
        Verify();

        // Kartla çıkan oyuncu da temasa maruz kaldı, fakat yerine yedek giremez.
        Begin();teams=(object[])Read(sim,"_t");
        Set(sim,"_rng",new InjuryRoll(0,0,0.999,0.999));
        Call("Foul",teams[1],teams[0],h,d,MatchPhase.Create,Lane.Centre,true);
        Expect(Rec(d).Red && Rec(d).Injury==InjurySeverity.Serious && !sim.Gaps(0).Any() &&
            sim.Live(0).Count(p=>p.OnPitch)==10,"Aynı anda kırmızı ve sakatlık");
        Verify();
        Console.WriteLine("Erken temas, temiz müdahale, faul, kart, çalım, duruş ve bekleyen değişiklik geçti.");
    }
}
