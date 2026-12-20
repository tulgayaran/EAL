using System.Collections;
using System.Reflection;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void GoalTimingChecks(TextWriter output)
    {
        var shoot = typeof(MatchSim).GetMethod("Shoot",StateFields)!;
        CheckShotContacts();
        output.WriteLine("seed,side,previous,period,scene,gap,xg,q,confirmed,goal,outcome,keeperPoints,score");
        int goals=0,other=0;
        for (int n=0;n<count;n++)
        foreach (int side in new[]{0,1})
        foreach (int previous in new[]{0,1})
        foreach (int period in new[]{0,1,2})
        foreach (string scene in new[]{"normal","open","penalty"})
        {
            int seed=951001+n;
            (double xg,double q,bool confirmed,ShotOutcome result,double credit) baseline=default;
            foreach (double gap in new[]{300.0,60,90,119.5,120,150,180})
            {
                string label=$"{seed}/{side}/{previous}/{period}/{scene}/{gap}";
                var sim=new MatchSim(world);
                sim.Begin(Team(fixtures[0].A),Team(fixtures[0].B),seed);
                var r=sim.Report;
                var ball=Read(sim,"_b");
                var players=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                object At(int team,string slot)=>players.Single(p=>(int)Read(p,"Team")==team && (string)Read(p,"Slot")==slot);
                PlayerMatch Rec(object p)=>(PlayerMatch)Read(p,"Rec");
                void Place(object p,double x,double y)
                {
                    Set(p,"X",x); Set(p,"Y",y); Set(p,"TX",x); Set(p,"TY",y);
                    Set(p,"VX",0.0); Set(p,"VY",0.0); Set(p,"Energy",95.0);
                }
                void Take(int team,string slot,string kind,double time,Random? random)
                {
                    Set(sim,"_tm",time);
                    Set(sim,"_rng",random ?? new Random(19));
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    foreach(var p in players)Place(p,52,6);
                    var striker=At(team,slot);
                    double x=kind=="penalty"?94:89.5;
                    double pos=team==0?x:105-x;
                    Place(striker,pos,34);
                    Set(striker,"FaceX",team==0?1.0:-1.0);Set(striker,"FaceY",0.0);
                    Place(At(1-team,"GK"),team==0?103:2,kind=="open" || random==null?18:34);
                    if(kind=="normal") Place(At(1-team,"DCL"),team==0?94:11,40);
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",striker);Set(ball,"LastTeam",team);
                    Set(ball,"X",pos);Set(ball,"Y",34.0);
                    var chance=kind=="penalty"?ChanceType.Penalty:ChanceType.BoxShot;
                    shoot.Invoke(sim,new object?[]{striker,chance,null});
                    ResolveTestShot(sim);
                }
                // İkinci vuruş ilk yarıda, devre arasından sonra veya uzatmada.
                // Başlangıç golünü de Shoot üretir. İki vuruşun arasındaki oyun atlanır.
                double now=period==0?900:period==1?r.FirstHalfSeconds+30:r.TotalSeconds+360;
                if(period==2)
                {
                    r.EtStartSeconds=r.TotalSeconds;
                    r.TotalSeconds+=1800;
                    Set(sim,"_period",2);
                }
                Take(previous,"MCL","penalty",now-gap,null);
                Expect(r.Stats[previous].Goals==1 && r.Goals.Single().PlayerId==Rec(At(previous,"MCL")).PlayerId,label+" setup");
                Set(sim,"_period",period);
                Set(sim,"_halfTime",period!=0);
                var keeper=Rec(At(1-side,"GK"));
                double points=keeper.Points;
                int saves=keeper.Saves,seen=0;
                bool success=false;
                double xg=-1,q=-1;
                sim.OnShotEstimate=(team,_,x,p,locked,confirmed)=>{
                    Expect(!locked && team==side,label+" locked");
                    seen++;xg=x;q=p;success=confirmed;
                };
                Take(side,"STC",scene,now,new Random(seed));
                var e=r.Events.Last(v=>v.Type is MatchEventType.Goal or MatchEventType.Chance);
                bool scored=e.Type==MatchEventType.Goal;
                double credit=keeper.Points-points;
                Expect(seen==1 && scored==success && e.Measurement.Intent.KickedAt==now && e.At>now && e.Team==side &&
                       e.PlayerId==Rec(At(side,"STC")).PlayerId && e.Measurement?.ProtectedSave==false,label+" shot");
                Expect(r.HomeGoals==(previous==0?1:0)+(side==0 && scored?1:0) &&
                       r.AwayGoals==(previous==1?1:0)+(side==1 && scored?1:0) &&
                       r.Goals.Count()==(scored?2:1) && (!scored || r.Goals.Last().Measurement.Intent.KickedAt-r.Goals.First().Measurement.Intent.KickedAt==gap),label+" score");
                Expect(keeper.Saves-saves==(e.Outcome==ShotOutcome.Saved?1:0) &&
                       (scene!="open" || keeper.Saves==saves),label+" keeper");
                var observed=(xg,q,success,e.Outcome,credit);
                if(gap==300)baseline=observed;
                else Expect(baseline==observed,label+" timing");
                if(scored)goals++;else other++;
                output.WriteLine(FormattableString.Invariant($"{seed},{side},{previous},{period},{scene},{gap},{xg:R},{q:R},{success},{scored},{e.Outcome},{credit:R},{r.Score}"));
            }
        }
        if(count>=12)Expect(goals>0 && other>0,"both outcomes");

        // Seri atışlar normal skor ve şut istatistiklerinden bağımsız kalmalı.
        var home=Team(fixtures[0].A);
        home.Knockout=new KnockoutRule();
        var shootout=new MatchSim(world);
        shootout.Begin(home,Team(fixtures[0].B),961001);
        Set(shootout,"_tm",(double)shootout.Report.TotalSeconds);
        Set(shootout,"_period",1);
        typeof(MatchSim).GetMethod("StartShootout",StateFields)!.Invoke(shootout,null);
        for(int k=0;k<12000 && !shootout.Done;k++)shootout.Step();
        var final=shootout.Report;
        Expect(shootout.Done && final.PensHome!=final.PensAway && final.Events.Any(e=>e.Type==MatchEventType.Shootout)
            && final.Stats.All(t=>t.Shots==0) && final.HomeGoals==0 && final.AwayGoals==0 && !final.Goals.Any(),"shootout separation");
        Console.WriteLine($"Goal timing: {goals} goals, {other} non-goals. Contact, timing and shootout passed.");
    }
}
