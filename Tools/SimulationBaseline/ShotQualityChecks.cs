using SuperLig.Core.Sim.Matches;
using System.Text;

internal sealed partial class MatchAudit
{
    // MatchSim tarafından zaten üretilen sinyaller. Ölçüm rastgele sayı tüketmez.

    // Direk ve savunma bloklarını kurtarışlardan ayır. İkinci şut için aynı takımın
    // kontrolü sürmeli, araya rakip kontrolü veya duran top girmemeli.
    public void ReboundChecks(TextWriter output)
    {
        world.MatchSalt=world.Settings.Seed;
        output.WriteLine("seed,team,time,source,nextControl,delay,secondShot,xg,secondXg");
        var lines=new string[count];
        Parallel.For(0,count,Workers,i=>
        {
            int seed=163101+i;
            var (a,b)=fixtures[i%fixtures.Length];
            var home=Team(a);var away=Team(b);
            var sim=new MatchSim(world){KeepFrames=true};
            var report=sim.Play(home,away,seed);
            var shots=report.Events.Where(e=>e.Type is MatchEventType.Chance or MatchEventType.Goal).ToList();
            var sb=new StringBuilder();
            int frame=0;
            for(int j=0;j<shots.Count;j++)
            {
                var e=shots[j];
                if(e.Outcome is not (ShotOutcome.Post or ShotOutcome.Blocked))continue;
                var t=e.Measurement.Arrival;
                Expect(!e.Measurement.Xgot.HasValue,"post or block included in xGOT");
                var prior=report.ShotsAt(e.Team,t-.001);var at=report.ShotsAt(e.Team,t);
                Expect(at.Shots==prior.Shots+1 && at.OnTarget==prior.OnTarget && at.Xgot==prior.Xgot &&
                    Math.Abs(at.Xg-prior.Xg-e.Xg)<1e-10,"rebound is not a second shot");
                while(frame<sim.Frames.Count && sim.Frames[frame].T<t)frame++;
                string control="unresolved";
                double delay=-1;
                var next=j+1<shots.Count?shots[j+1]:null;
                bool second=false;
                for(int k=frame;k<sim.Frames.Count;k++)
                {
                    var f=sim.Frames[k];
                    if(f.T>t+5)break;
                    if(f.Dead){if(delay<0)control="stopped";break;}
                    if(next!=null && f.T>=next.At)
                    {
                        second=next.Team==e.Team && control=="attack";
                        break;
                    }
                    if(f.Holder<0)continue;
                    bool same=(e.Team==0?home:away).Lineup.Slots.ContainsKey(f.Holder);
                    if(delay<0){delay=f.T-t;control=same?"attack":"defence";}
                    if(!same)break;
                }
                sb.AppendLine(FormattableString.Invariant($"{seed},{e.Team},{t:F4},{e.Outcome},{control},{delay:F4},{(second?1:0)},{e.Xg:R},{(second?next!.Xg:0):R}"));
            }
            lines[i]=sb.ToString();
        });
        foreach(var row in lines)output.Write(row);
    }

    sealed class ShotQualityTrace
    {
        public const string Header = "round,seed,shot,team,player,time,type,outcome,distance,xg,chance,locked,goalResult,offset,height,speed,xgot";
        readonly List<(int team,double xg,double chance,bool locked,bool goalResult)> samples = new();


        public static void CheckTargets()
        {
            foreach (ChanceType kind in Enum.GetValues<ChanceType>())
            {
                double? E(double xg, double y, double height, double speed) =>
                    MatchSim.ExpectedOnTarget(xg,kind,y,height,speed);
                double? reference=E(.15,2,1,22);
                Expect(reference is >0 and <1 && E(.15,-2,1,22)==reference &&
                    E(.15,0,1,22)<reference && E(.15,2,2,22)>reference && E(.15,2,1,28)>reference &&
                    E(.25,2,1,22)>reference, "target monotonicity "+kind);
                Expect(E(0,0,1,22)==null && E(.15,3.67,1,20)==null && E(.15,0,2.45,22)==null &&
                    E(.15,0,-.1,22)==null && E(.15,0,1,0)==null && E(.15,double.NaN,0,25)==null,
                    "invalid target "+kind);
            }
        }

        public ShotQualityTrace(MatchSim sim)
        {
            sim.OnShotEstimate = (team,_,xg,q,locked,goalResult) => samples.Add((team,xg,q,locked,goalResult));
        }


        private static void CheckReport(MatchReport report,int seed)
        {
            var summary=SuperLig.Core.Sim.MatchSummary.From(report);
            foreach (int side in new[]{0,1})
            {
                var all=report.ShotsAt(side);var stats=report.Stats[side];var saved=summary.Teams[side];
                Expect(all.Shots==stats.Shots && all.Shots==saved.Shots && all.OnTarget==stats.OnTarget &&
                    all.OnTarget==saved.OnTarget && all.Xg==stats.Xg && all.Xg==saved.Xg &&
                    all.Goals+report.Goals.Count(e=>e.Team==side && e.Type!=MatchEventType.Goal)==stats.Goals && all.Blocked==stats.Blocked && all.Blocked==saved.Blocked &&
                    all.BigChances==stats.BigChances && all.BigChances==saved.BigChances &&
                    all.FinishTotal.HasValue && all.Xgot.HasValue, "report "+seed);
                var people=report.Players.Where(r=>r.Team==side && r.Played).ToArray();
                var individual=people.Select(p=>report.ShotsAt(side,playerId:p.PlayerId)).ToArray();
                Expect(individual.Sum(q=>q.Shots)==all.Shots && Math.Abs(individual.Sum(q=>q.Xg)-all.Xg)<1e-9 &&
                    Math.Abs(individual.Sum(q=>q.Xgot.GetValueOrDefault())-all.Xgot.GetValueOrDefault())<1e-9,
                    "player totals "+seed);
                var attempts=report.Events.Where(e=>e.Team==side && e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
                Expect(all.Posts==attempts.Count(e=>e.Outcome==ShotOutcome.Post) &&
                    all.Missed==attempts.Count(e=>e.Outcome==ShotOutcome.Missed),"post or miss");
                for(int j=0;j<attempts.Length;j++)
                {
                    double at=attempts[j].Measurement.Arrival;
                    Expect(at==attempts[j].At && at>attempts[j].Measurement.Intent.KickedAt && report.ShotsAt(side,at-.0001).Shots==j &&
                        report.ShotsAt(side,at).Shots==j+1,"clock "+seed+"/"+j);
                }
                foreach(var g in people)
                {
                    var faced=report.Events.Where(e=>e.Team!=side && e.Measurement?.KeeperId==g.PlayerId &&
                        !e.Measurement.ProtectedSave && e.Measurement.Xgot.HasValue).ToArray();
                    var credited=report.KeeperAt(side,g.PlayerId);
                    Expect(faced.Length==credited.faced && Math.Abs(faced.Sum(e=>e.Measurement.Xgot!.Value)-
                        faced.Count(e=>e.Type==MatchEventType.Goal)-credited.prevented!.Value)<1e-9,"keeper "+seed);
                }
            }
            if (seed%20!=1) return;
            var bytes=SuperLig.Core.Net.MatchReportCodec.EncodeDay(new[]{"match"},new[]{report});
            var remote=SuperLig.Core.Net.MatchReportCodec.DecodeDay(bytes).reps.Single();
            foreach(int side in new[]{0,1})
            {
                var local=report.ShotsAt(side);var received=remote.ShotsAt(side);
                Expect(local.Xg==received.Xg && local.Shots==received.Shots && local.OnTarget==received.OnTarget &&
                    received.FinishTotal==local.FinishTotal && received.Xgot==local.Xgot,
                    "remote shot metrics");
            }
        }

        public string Lines(int round, int seed, MatchReport report, List<(double y,double z,double speed,bool locked)> path)
        {
            var shots = report.Events.Where(e => e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
            CheckReport(report,seed);
            Expect(samples.Count == shots.Length, "shot count");
            var sb = new StringBuilder();
            int n = 0;
            for (int i=0; i<shots.Length; i++)
            {
                var e=shots[i]; var v=samples[i];
                bool goal = e.Type==MatchEventType.Goal;
                Expect(e.Team==v.team && v.xg==e.Xg && v.chance is >=0 and <=1 && v.xg is >=0 and <=1 &&
                    !v.locked && goal==v.goalResult && !e.Measurement.ProtectedSave && goal==(e.Outcome==ShotOutcome.Goal), "shot estimate");
                Expect(e.Measurement.Probability==v.chance && e.Measurement.Xgot.HasValue==
                    (goal||e.Outcome==ShotOutcome.Saved),"event measurement");
                var target=",,,";
                if (goal || e.Outcome==ShotOutcome.Saved)
                {
                    var p=path[n++];
                    var got=MatchSim.ExpectedOnTarget(e.Xg,e.Chance,p.y,p.z,p.speed);
                    Expect(got==e.Measurement.Xgot && p.locked==v.locked && got is >=0 and <=1,"target estimate");
                    target=FormattableString.Invariant($"{p.y:R},{p.z:R},{p.speed:R},{got:R}");
                }
                if(i>0)sb.AppendLine();
                sb.Append(FormattableString.Invariant($"{round},{seed},{i},{e.Team},{e.PlayerId},{e.At:R},{e.Chance},{e.Outcome},{e.Dist:R},{e.Xg:R},{v.chance:R},{(v.locked?1:0)},{(v.goalResult?1:0)},{target}"));
            }
            Expect(n==path.Count,"target count");
            return sb.ToString();
        }
    }
}
