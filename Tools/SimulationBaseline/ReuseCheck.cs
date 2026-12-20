using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void ReuseCheck(TextWriter file)
    {
        file.WriteLine("seed,passEntries,decisions,stalePasses,staleDecisions,sameReport,okPassCounts");
        for (int i=0;i<count;i++)
        {
            var (a,b,seed)=MethodFixture(i);
            var sim=new MatchSim(world){KeepFrames=true};
            var first=sim.Play(a,b,seed);
            var digest=hash(first);
            CheckOpeningShape(first,seed);
            int attempts=sim.PassLog.Count,decisions=sim.Decisions.Count;
            var next=MethodFixture(i);
            sim.Begin(next.a,next.b,seed);
            int stalePass=sim.PassLog.Count, staleDecisions=sim.Decisions.Count;
            while(!sim.Done)sim.Step();
            CheckStats(sim.Report,seed);
            CheckOpeningShape(sim.Report,seed);
            CheckReportFields(first,sim.Report,seed);
            bool ok=Enumerable.Range(0,2).All(t=>sim.PassLog.Count(p=>!p.ok && p.team==t)==sim.Report.Stats[t].Passes &&
                sim.PassLog.Count(p=>p.ok && p.team==t)==sim.Report.Stats[t].PassesOk);
            file.WriteLine($"{seed},{attempts},{decisions},{stalePass},{staleDecisions},{(digest==hash(sim.Report)?1:0)},{(ok?1:0)}");
            if(!ok || stalePass!=0 || staleDecisions!=0 || digest!=hash(sim.Report))
                throw new InvalidDataException($"Yeniden başlatma {i}/{seed}");
        }
    }
}
