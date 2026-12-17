using System.Collections;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Aynı oyuncunun yalnız maç kopyasındaki Work Rate değerini değiştir.
    public void WorkRateChecks(TextWriter output)
    {
        var seeds=new Random(19117);
        int[] trials=Enumerable.Range(0,2*count).Select(_=>seeds.Next()).ToArray();
        string[] scenes={"pressLow","pressNormal","pressHigh","pressTired","assist","run","runTired",
            "recover","recoverTired","follow","followTired","shape","sprint","pressCost","otherCost","steadyCost"};
        output.WriteLine("scene,team,level,trials,primary,support,requests,recover,follow,distance,energyCost,roam,maxSpeed");
        for(int team=0;team<2;team++)
        {
            double dir=team==0?1:-1;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            var outcomes=new Dictionary<(int level,string scene),double>();
            void Place(object p,double x,double y,double vx=0)
            {
                Set(p,"X",X(x));Set(p,"Y",Y(y));Set(p,"X0",X(x));Set(p,"Y0",Y(y));
                Set(p,"TX",X(x));Set(p,"TY",Y(y));Set(p,"VX",dir*vx);Set(p,"VY",0.0);
                Set(p,"SVX",dir*vx);Set(p,"SVY",0.0);Set(p,"BeatenUntil",-100.0);
                Set(p,"ReqCd",100.0);Set(p,"ReceivedAt",10.0);Set(p,"Energy",100.0);
            }
            foreach(int level in new[]{5,12,18})
            foreach(string scene in scenes)
            {
                var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
                bool run=scene is "run" or "runTired";
                bool recovery=scene is "recover" or "recoverTired";
                bool follow=scene is "follow" or "followTired";
                bool move=scene is "shape" or "sprint" or "pressCost" or "otherCost" or "steadyCost";
                string slot=recovery?"WL":"MCL";
                var own=team==0?a:b;
                own.Players.Single(z=>z.Id==own.Lineup.PlayerAt(slot)).Attributes[Attr.WorkRate]=level*5;
                int primary=0,support=0,requests=0,recover=0,tracked=0;
                double dist=0,loss=0,roam=0,top=0;
                for(int i=0;i<count;i++)
                {
                    double f=(i+0.5)/count;
                    var sim=new MatchSim(world);
                    sim.Begin(a,b,41001);
                    Set(sim,"_rng",new Random(trials[team*count+i]));
                    Set(sim,"_tm",20.0);
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    var all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    object At(int t,string pos)=>all.Single(q=>(int)Read(q,"Team")==t && (string)Read(q,"Slot")==pos);
                    var p=At(team,slot);var h=At(run?team:1-team,"MCR");
                    var side=Read(p,"Own");var plan=Read(side,"D");var ball=Read(sim,"_b");
                    foreach(var q in all)Place(q,(int)Read(q,"Team")==team?10:94,6);
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h);Set(ball,"LastTeam",run?team:1-team);
                    double bx=run?46:recovery?65:70;
                    Place(h,bx,34,follow?-4:0);Set(ball,"X",X(bx));Set(ball,"Y",Y(34));
                    Set(plan,"Press",scene=="pressLow"?0.2:scene is "pressHigh" or "assist"?0.8:0.5);
                    Set(plan,"CounterPress",0.5);
                    Set(plan,"Reception",0.5);
                    Place(p,bx-(2+16*f),34);
                    if(scene=="assist") { Place(At(team,"MCR"),68,34);Place(p,70,34+8+14*f); }
                    if(run) { Place(p,59,29);Set(p,"ReqCd",0.0); }
                    if(recovery)
                    {
                        Set(sim,"_turnoverAt",18.5);Set(side,"LostAt",18.5);
                        Set(plan,"CounterPress",0.25);Set(plan,"Press",0.2);
                        Place(p,45+38*f,12);
                    }
                    if(follow)
                    {
                        Place(p,74,34);Set(p,"BeatenUntil",20-3*f);
                    }
                    if(move)
                    {
                        Place(p,35,15,scene=="shape"?0:6);Set(p,"TX",X(scene=="shape"?42:51));
                        Set(p,"Sprint",scene!="shape");Set(p,"Chase",scene!="shape");
                        Set(p,"Pressing",scene=="pressCost");
                        if(scene is "pressCost" or "otherCost" or "steadyCost")
                        {
                            Set(plan,"CounterPress",0.9);
                            if(scene!="steadyCost") {Set(sim,"_turnoverAt",19.0);Set(side,"LostAt",19.0);}
                        }
                    }
                    if(scene.EndsWith("Tired",StringComparison.Ordinal))Set(p,"Energy",32.0);
                    if(follow)typeof(MatchSim).GetMethod("StartPursuit",StateFields)!.Invoke(sim,new[]{p,h});
                    double x=(double)Read(p,"X"),y=(double)Read(p,"Y"),energy=(double)Read(p,"Energy");
                    if(!move)typeof(MatchSim).GetMethod("Behave",StateFields)!.Invoke(sim,null);
                    if(Read(side,"Press1")==p)primary++;
                    else if((bool)Read(p,"Pressing"))support++;
                    if((double)Read(p,"ReqUntil")>20)requests++;
                    if(recovery && (bool)Read(p,"Sprint") && X((double)Read(p,"TX"))<X(x))recover++;
                    if((byte)Read(p,"DbgRole")==10)tracked++;
                    if(move || recovery)
                    {
                        typeof(MatchSim).GetMethod("Move",StateFields)!.Invoke(sim,null);
                        double dx=(double)Read(p,"X")-x,dy=(double)Read(p,"Y")-y;
                        dist+=Math.Sqrt(dx*dx+dy*dy);
                        loss+=energy-(double)Read(p,"Energy");
                    }
                    roam=(double)Read(p,"Roam");top=(double)Read(p,"MaxSpeed");
                }
                outcomes[(level,scene)]=scene switch
                {
                    "assist"=>support, "run" or "runTired"=>requests,
                    "recover" or "recoverTired"=>recover, "follow" or "followTired"=>tracked,
                    "shape"=>roam, "sprint"=>dist, "pressCost" or "otherCost" or "steadyCost"=>loss,
                    _=>primary
                };
                output.WriteLine($"{scene},{team},{level},{count},{primary},{support},{requests},{recover},{tracked},{dist/count:F7},{loss/count:F9},{roam:F4},{top:F4}");
            }
            foreach(string scene in scenes)
            {
                double low=outcomes[(5,scene)],mid=outcomes[(12,scene)],high=outcomes[(18,scene)];
                if(scene is "shape" or "sprint" or "pressCost" or "otherCost" or "steadyCost")
                {
                    if(low!=mid || high!=mid)throw new InvalidDataException($"Azim tek başına {scene} değerini değiştirdi.");
                }
                else if(low>mid || mid>high || (count>=256 && low==high))
                    throw new InvalidDataException($"Çalışma azmi sıralaması bozuldu, takım {team}, {scene}.");
            }
            foreach(int level in new[]{5,12,18})
            {
                double Value(string scene)=>outcomes[(level,scene)];
                if(Value("otherCost")!=Value("steadyCost") || Value("pressCost")<=Value("otherCost"))
                    throw new InvalidDataException("Karşı pres maliyeti yanlış oyuncuya uygulandı.");
                if(Value("pressLow")>Value("pressNormal") || Value("pressNormal")>Value("pressHigh"))
                    throw new InvalidDataException("Pres talimatı sıralaması bozuldu.");
                foreach(string action in new[]{"press","run","recover","follow"})
                    if(Value(action+"Tired")>Value(action=="press"?"pressNormal":action))
                        throw new InvalidDataException($"Yorgunluk {action} sıklığını artırdı.");
            }
        }
    }

    public void WorkMatches(TextWriter output)
    {
        var jobs=(from seed in Enumerable.Range(0,count)
                  from style in new[]{TacticStyle.ControlPossession,TacticStyle.Gegenpress}
                  from slot in new[]{"MCL","WL"}
                  from level in new[]{5,12,18}
                  select (seed,style,slot,level)).ToArray();
        var games=jobs.Select(job=>{
            var (a,b)=fixtures[job.seed%fixtures.Length];
            var home=Team(a);var away=Team(b);
            home.Tactic.Style=job.style;away.Tactic.Style=TacticStyle.ControlPossession;
            int id=home.Lineup.PlayerAt(job.slot)!.Value;
            home.Players.Single(q=>q.Id==id).Attributes[Attr.WorkRate]=job.level*5;
            return (home,away,id);
        }).ToArray();
        var results=new string[jobs.Length];
        Parallel.For(0,jobs.Length,Workers,i=>{
            var (home,away,id)=games[i];var (n,style,slot,level)=jobs[i];
            int seed=61001+n;
            var sim=new MatchSim(world){KeepFrames=true};
            var r=sim.Play(home,away,seed);
            int j=sim.FrameIds.ToList().IndexOf(id);
            var opponents=away.Players.Select(q=>q.Id).ToHashSet();
            var ours=home.Players.Select(q=>q.Id).ToHashSet();
            double active=0,press=0,follow=0,offBall=0,back=0,total=0,fast=0;
            for(int k=1;k<sim.Frames.Count;k++)
            {
                var f=sim.Frames[k];var prev=sim.Frames[k-1];
                if(f.Dead || prev.Dead || f.X[j]<0 || prev.X[j]<0 || f.T-prev.T!=MatchSim.Dt)continue;
                double dx=f.X[j]-prev.X[j],dy=f.Y[j]-prev.Y[j];
                double d=Math.Sqrt(dx*dx+dy*dy);
                total+=d;active+=MatchSim.Dt;
                if(d>5.5*MatchSim.Dt)fast+=d;
                if(opponents.Contains(f.Holder))
                {
                    if(f.Role[j] is 1 or 2)press+=MatchSim.Dt;
                    if(f.Role[j]==10)follow+=MatchSim.Dt;
                    if(dx < -3*MatchSim.Dt && f.Role[j] is not (1 or 2 or 10))back-=dx;
                }
                if(f.Holder!=id && ours.Contains(f.Holder) && d>3*MatchSim.Dt)offBall+=d;
            }
            var record=r.Players.Single(q=>q.PlayerId==id && q.Started);
            results[i]=$"{seed},{style},{slot},{level},{active},{press},{follow},{offBall:F3},{back:F3},{total:F3},{fast:F3},{record.EnergyEnd:F3},{record.Red},{record.Injury}";
        });
        output.WriteLine("seed,style,slot,level,liveSeconds,pressSeconds,followSeconds,offBallRunM,backRunM,totalM,fastM,energyEnd,red,injury");
        foreach(var row in results)output.WriteLine(row);
    }
}
