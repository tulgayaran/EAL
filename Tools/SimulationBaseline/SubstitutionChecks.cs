using SuperLig.Core.Model;
using SuperLig.Core.Commands;
using SuperLig.Core.Net;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using State = SuperLig.Core.Sim.Matches.MatchSim.ChangeState;

internal sealed partial class MatchAudit
{
    public void SubstitutionChecks(TextWriter file)
    {
        var (a,b) = fixtures[0];
        var sim = new MatchSim(world) { KeepFrames = true };
        void Begin(bool cup=false)
        {
            var home=Team(a);
            if(cup) home.Knockout=new KnockoutRule { ExtraTime=true };
            sim.Begin(home,Team(b),110001);
        }
        object Side(int team=0) => ((object[])Read(sim,"_t"))[team];
        object Ball() => Read(sim,"_b");
        object Internal(int id) => ((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().Single(p=>((Player)Read(p,"P")).Id==id);
        object Restart(string name) => Enum.Parse(Read(sim,"_restart").GetType(),name);
        void Stop(string name="ThrowIn") => typeof(MatchSim).GetMethod("SetRestart",StateFields)!
            .Invoke(sim,new[]{Restart(name),0,40d,0d,3d});
        void Live()
        {
            while(!sim.Done && (sim.Frames[^1].Dead || sim.Frames[^1].Holder<0))sim.Step();
            Expect(!sim.Done,"Canlı top");
        }
        MatchCommandRecord Request(params LineupEdit[] edits) =>
            new MatchCommandRecord { Kind=GameSession.MatchCmdLineup,ClubId=a.Id,RequestId=Guid.NewGuid(),Edits=edits,Chain=sim.CurrentChain };
        int[] Pitch()=>sim.Live(0).Where(p=>p.OnPitch && !p.Gk).Select(p=>p.PlayerId).ToArray();
        int[] Bench()=>sim.Live(0).Where(p=>!p.Used && !p.OnPitch && !p.Gk).Select(p=>p.PlayerId).ToArray();
        LineupEdit Sub(int i=0)=>new LineupEdit(GameSession.MatchCmdSub,Pitch()[i],Bench()[i]);
        LineupEdit Move(int id,string pos)=>new LineupEdit(GameSession.MatchCmdMove,id,Array.FindIndex(Lineup.Pitch,x=>x.Code==pos));
        string Slot(int id)=>sim.Live(0).Single(p=>p.PlayerId==id).Slot;
        bool On(int id)=>sim.Live(0).Single(p=>p.PlayerId==id).OnPitch;
        int left = GameConfig.Current.MatchSubs, windows = GameConfig.Current.MatchSubWindows;
        file.WriteLine("case,seed,time,subs,windows");
        void Check(string label,bool valid,int seed=110001,int side=0)
        {
            Expect(valid,label);
            file.WriteLine($"{label},{seed},{sim.Time},{sim.SubsLeft(side)},{sim.SubWindowsLeft(side)}");
        }

        Begin(); Live();
        var first=Sub();
        var rec=Request(first);
        var wait=sim.DispatchCommand(0,rec);
        int holder=sim.Frames[^1].Holder;
        Set(sim,"_tm",sim.Time+35d);
        sim.ResolveChanges();
        Check("open-play",wait.State==State.Pending && sim.SubsLeft(0)==left && On(first.A) && !On(first.B) &&
            ((Player)Read(Read(Ball(),"Holder"),"P")).Id==holder);
        Expect(ReferenceEquals(wait,sim.DispatchCommand(0,rec)),"Tekrar komut");
        Stop(); Set(sim,"_pendingKickOff",true);sim.ResolveChanges();
        Check("celebration",wait.State==State.Pending);
        Set(sim,"_pendingKickOff",false);Set(sim,"_offGoal",true);sim.ResolveChanges();
        Check("offside",wait.State==State.Pending);
        Set(sim,"_offGoal",false);sim.ResolveChanges();
        Check("first-stop",wait.State==State.Applied && !On(first.A) && On(first.B) && sim.SubsLeft(0)==left-1);
        var two=Request(Sub(0),Sub(1));
        Set(sim,"_tm",sim.Time+15d);
        var done=sim.DispatchCommand(0,two);
        sim.ResolveChanges();
        Check("three-one-window",done.State==State.Applied && sim.SubsLeft(0)==left-3 && sim.SubWindowsLeft(0)==windows-1);
        int extra=Bench().First();
        Stop("Corner");
        Expect(sim.ApplySub(0,Pitch().First(),extra,out _),"Korner değişikliği");
        Check("separate-stops",sim.SubWindowsLeft(0)==windows-2 && sim.SubsLeft(0)==left-4);

        Begin();Live();
        first=Sub();rec=Request(first);wait=sim.DispatchCommand(0,rec);
        var cancel=new MatchCommandRecord{Kind=GameSession.MatchCmdCancel,RequestId=rec.RequestId};
        sim.DispatchCommand(0,cancel);Stop();sim.ResolveChanges();
        Check("cancel-retry",wait.State==State.Cancelled && sim.DispatchCommand(0,rec).State==State.Cancelled &&
            sim.SubsLeft(0)==left && On(first.A));

        Begin();Live();
        first=Sub(); var other=Sub(1);
        rec=Request(first,Move(first.B,Slot(other.A)),Move(other.A,Slot(first.A)));
        wait=sim.DispatchCommand(0,rec);
        var valid=Sub(2);var separate=sim.DispatchCommand(0,Request(valid));
        sim.DebugSendOffSlot(0,Slot(other.A));
        Stop("FreeKick");sim.ResolveChanges();
        Check("red-linked-and-independent",wait.State==State.Rejected && !string.IsNullOrEmpty(wait.Message) &&
            separate.State==State.Applied && On(first.A) && !On(first.B) && On(valid.B) && sim.SubsLeft(0)==left-1);

        Begin();Live();
        first=Sub();other=Sub(1);
        string posA=Slot(first.A),posB=Slot(other.A);
        var bad=sim.DispatchCommand(0,Request(first,Move(first.B,posB)));
        Check("occupied-slot",bad.State==State.Rejected && On(first.A) && sim.SubsLeft(0)==left);
        var moved=sim.DispatchCommand(0,Request(Move(first.A,posB),Move(other.A,posA)));
        Check("live-position-swap",moved.State==State.Applied && Slot(first.A)==posB && Slot(other.A)==posA);
        wait=sim.DispatchCommand(0,Request(first,Move(first.B,posA),Move(other.A,posB)));
        Stop();sim.ResolveChanges();
        Check("sub-and-swap",wait.State==State.Applied && Slot(first.B)==posA && Slot(other.A)==posB);

        Begin();Live();
        first=Sub();wait=sim.DispatchCommand(0,Request(first));
        Set(Side(),"WindowsLeft",0);
        Stop();sim.ResolveChanges();
        Check("no-window",wait.State==State.Rejected && On(first.A) && sim.SubsLeft(0)==left);
        Begin();Live();
        first=Sub();wait=sim.DispatchCommand(0,Request(first));
        typeof(MatchSim).GetMethod("MedicalExit",StateFields)!.Invoke(sim,new[]{Side(),Internal(first.A)});
        int off=sim.Live(0).Single(p=>p.PlayerId==first.A).Rec.OffSecond;
        Check("injury-exit",!On(first.A) && !On(first.B) && sim.Gaps(0).Count()==1 && sim.SubsLeft(0)==left);
        Set(sim,"_tm",sim.Time+12);Stop();sim.ResolveChanges();
        Check("injury-fill",wait.State==State.Applied && On(first.B) && !sim.Gaps(0).Any() &&
            sim.Live(0).Single(p=>p.PlayerId==first.A).Rec.OffSecond==off);
        Begin();Live();
        var keeper=sim.Live(0).Single(p=>p.OnPitch && p.Gk);
        var spare=sim.Live(0).First(p=>!p.Used && !p.OnPitch && world.GetPlayer(p.PlayerId).IsGoalkeeper);
        Expect(sim.ApplySub(0,keeper.PlayerId,spare.PlayerId,out _) && On(keeper.PlayerId),"Kaleci bekliyor");
        Stop("GoalKick");sim.ResolveChanges();
        Check("keeper",sim.Live(0).Single(p=>p.OnPitch && p.Gk).PlayerId==spare.PlayerId);

        Begin();Live();
        first=Sub();wait=sim.DispatchCommand(0,Request(first));
        sim.ApplyTakeover(0);
        Check("takeover",wait.State==State.Cancelled && sim.SubsLeft(0)==left && On(first.A));
        typeof(MatchSim).GetMethod("AiInjury",StateFields)!.Invoke(sim,new[]{Side(),Internal(first.A),true});
        Check("ai-injury",!On(first.A) && sim.SubsLeft(0)==left);
        Stop();sim.ResolveChanges();
        Check("ai-entry",sim.SubsLeft(0)==left-1 && sim.Live(0).Count(p=>p.OnPitch)==11);
        Begin();Live();
        first=Sub();wait=sim.DispatchCommand(0,Request(first));
        Set(sim,"_period",1);Set(sim,"_tm",sim.Report.TotalSeconds-0.5);
        sim.Step();
        Check("full-time",sim.Done && wait.State==State.Cancelled && sim.SubsLeft(0)==left);

        Begin(true);Live();
        void Jump(double at) {Set(sim,"_tm",at-0.5);sim.Step();}
        Jump(sim.Report.FirstHalfSeconds);
        Expect(sim.ApplySub(0,Pitch()[0],Bench()[0],out _),"Devre");
        Check("half-time",sim.SubWindowsLeft(0)==windows && sim.SubsLeft(0)==left-1);
        Live();Stop();Expect(sim.ApplySub(0,Pitch()[0],Bench()[0],out _),"Yeniden başlama");
        Check("no-grace-after-kickoff",sim.SubWindowsLeft(0)==windows-1);
        Live();sim.Report.HomeGoals=sim.Report.AwayGoals=0;
        Jump(sim.Report.TotalSeconds);
        int budget=left-2+GameConfig.Current.ExtraTimeSubs;
        int opportunities=windows-1+GameConfig.Current.ExtraTimeWindows;
        Check("extra-time-budget",sim.ExtraTimeBreakPending && sim.SubsLeft(0)==budget && sim.SubWindowsLeft(0)==opportunities);
        Live();Jump((double)Read(sim,"_etEnd1"));
        Expect(sim.ApplySub(0,Pitch()[0],Bench()[0],out _),"Uzatma devresi");
        Check("extra-time-break",sim.SubWindowsLeft(0)==opportunities && sim.SubsLeft(0)==budget-1);
        Live();sim.Report.HomeGoals=sim.Report.AwayGoals=0;
        first=Sub();wait=sim.DispatchCommand(0,Request(first));Jump(sim.Report.TotalSeconds);
        Check("shootout",sim.ShootoutPending && wait.State==State.Cancelled && !sim.ApplySub(0,first.A,first.B,out _) && On(first.A));

        Begin(); Live();
        first=Sub();rec=Request(first);
        var wire=new MatchLineupCommand{Edits=rec.Edits,RequestId=rec.RequestId,Chain=rec.Chain,MatchKey="friendly"};
        var decoded=(MatchLineupCommand)CommandCodec.Decode(CommandCodec.Encode(wire));
        Check("wire-fields",decoded.RequestId==wire.RequestId && decoded.Edits.SequenceEqual(wire.Edits));
        wait=sim.DispatchCommand(0,rec);
        Check("duplicate-player",sim.DispatchCommand(0,Request(first)).State==State.Rejected);
        sim.Begin(Team(a),Team(b),110001);
        Check("reuse",sim.RequestStatus(0,rec.RequestId)==null && sim.SubsLeft(0)==left);
        Live();first=Sub();Set(Side(),"SubsLeft",1);
        var more=Sub(1);
        wait=sim.DispatchCommand(0,Request(first));
        Check("reserve-last",sim.DispatchCommand(0,Request(more)).State==State.Rejected && sim.SubsLeft(0)==1);
        Stop();sim.ResolveChanges();
        Check("exhausted",sim.SubsLeft(0)==0 && !sim.ApplySub(0,more.A,more.B,out _));

        Begin();Live();
        first=Sub();
        sim.Live(0).Single(p=>p.PlayerId==first.A).Rec.Injury=InjurySeverity.Light;
        Expect(sim.ApplyWithdraw(0,first.A,out _),"Sakat çıkışı");
        Check("manual-withdraw-waits",On(first.A));
        Stop();sim.ResolveChanges();
        Check("withdraw-no-charge",!On(first.A) && sim.Gaps(0).Any() && sim.SubsLeft(0)==left && sim.SubWindowsLeft(0)==windows);
        Begin();Live();
        sim.ApplyTakeover(0);
        sim.DebugSendOffSlot(0,"GK");
        Check("temporary-keeper",sim.Live(0).Count(p=>p.OnPitch&&p.Gk)==1 && sim.SubsLeft(0)==left);
        Stop();sim.ResolveChanges();
        Check("ai-keeper",sim.Live(0).Count(p=>p.OnPitch)==10 && sim.Live(0).Count(p=>p.OnPitch&&p.Gk)==1 && sim.SubsLeft(0)==left-1);

        foreach(bool shot in new[]{false,true})
        {
            // Kontra senaryosunda iki taraf da hızlı geçiş arasın.
            // Bekleyen değişiklik ve kontrol maçı aynı koşullarda başlar.
            // Her tohumda kontraatak oluşmayabilir. Aynı sahneyi kontrol maçında da kullan.
            int sceneSeed=110001;
            void StartScene(MatchSim target)
            {
                var home=Team(a);
                var away=Team(b);
                if(!shot) home.Tactic.Style=away.Tactic.Style=TacticStyle.CounterAttack;
                target.Begin(home,away,sceneSeed);
            }
            for(;sceneSeed<110017;sceneSeed++)
            {
                StartScene(sim);
                while(!sim.Done)
                {
                    sim.Step();
                    if (shot ? Read(Ball(),"State").ToString()=="Flight" && (bool)Read(Ball(),"IsShot")
                        : !sim.Frames[^1].Dead && sim.Report.Chains.LastOrDefault()?.Counter==true) break;
                }
                if(!sim.Done) break;
            }
            Expect(!sim.Done,shot?"Şut pozisyonu bulunamadı":"Kontraatak bulunamadı");
            var control=new MatchSim(world){KeepFrames=true};
            StartScene(control);
            while(control.Time<sim.Time)control.Step();
            first=Sub();
            wait=sim.DispatchCommand(0,Request(first));
            while(!sim.CanSubNow(0) && !sim.Done)
            {
                sim.Step();control.Step();
                Expect(wait.State==State.Pending && sim.Frames[^1].Holder==control.Frames[^1].Holder &&
                    On(first.A) && sim.Report.Score==control.Report.Score,"Canlı akış değişti");
            }
            CheckReportFields(sim.Report,control.Report,sceneSeed);
            sim.ResolveChanges();
            Check(shot?"shot-flight":"counterattack",wait.State==State.Applied && On(first.B),sceneSeed);
        }

        for(int i=0;i<count;i++)
        {
            int seed=110001+i;
            sim.Begin(Team(a),Team(b),seed);
            while(!sim.Done && (sim.Time<600 || sim.Frames[^1].Dead || sim.Frames[^1].Holder<0))sim.Step();
            int player=sim.Frames[^1].Holder;
            int side=sim.Live(0).Any(p=>p.OnPitch && p.PlayerId==player)?0:1;
            var incoming=sim.Live(side).First(p=>!p.Used && !p.OnPitch && !p.Gk);
            Expect(sim.ApplySub(side,player,incoming.PlayerId,out _),"Top sahibinin talebi");
            Check("holder",sim.Live(side).Any(p=>p.PlayerId==player && p.OnPitch) && sim.SubsLeft(side)==left,seed,side);
            while(!sim.Done && !sim.CanSubNow(side))sim.Step();
            sim.ResolveChanges();
            Check("holder-stoppage",sim.Live(side).Any(p=>p.PlayerId==incoming.PlayerId && p.OnPitch) && sim.SubsLeft(side)==left-1,seed,side);

            sim.Begin(Team(a),Team(b),seed);
            while(!sim.Done && sim.CurrentChain<12)sim.Step();
            rec=Request(Sub());wait=sim.DispatchCommand(0,rec);
            while(!sim.Done)sim.Step();
            var report=sim.Report;
            var again=sim.Play(Team(a),Team(b),seed,new[]{rec});
            CheckReportFields(report,again,seed);
            Check("live-replay",wait.State==State.Applied && hash(report)==hash(again),seed);
        }
    }
}
