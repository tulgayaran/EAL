using System.Collections;
using System.Runtime.CompilerServices;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // İki yönde aynı geometri. Yalnız PS.A kopyası değişir; bileşik beceriler, hız ve talimatlar sabit.
    public void DecisionChecks(TextWriter output)
    {
        var decide=typeof(MatchSim).GetMethod("Decide",StateFields)!;
        var target=typeof(MatchSim).GetMethod("PassTarget",StateFields)!;
        var behave=typeof(MatchSim).GetMethod("Behave",StateFields)!;
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        var seeds=new Random(90311);
        var trials=Enumerable.Range(0,2*count).Select(_=>seeds.Next()).ToArray();
        output.WriteLine("attribute,scene,team,level,trials,eligible,chosen,best,regret,shots,carries,early,cover");
        for(int team=0;team<2;team++)
        {
            var results=new Dictionary<(string scene,int level),(int eligible,int chosen,int best,int shots,int early,int cover,double regret)>();
            int dir=team==0?1:-1;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y));
                Set(p,"VX",0.0); Set(p,"VY",0.0);
                Set(p,"FaceX",(double)dir); Set(p,"FaceY",0.0);
            }
            foreach(string scene in new[]{"outlet","finish","read","late","chip","far","scan","front","short","restart","through"})
            {
                bool intercept=scene is "read" or "late" or "chip";
                Attr attribute=intercept ? Attr.Anticipation : scene is "outlet" or "finish" ? Attr.Decisions : Attr.Vision;
                foreach(int level in new[]{5,12,18})
                {
                    int eligible=0,chosen=0,best=0,shots=0,carries=0,early=0,cover=0;
                    double regret=0;
                    for(int i=0;i<count;i++)
                    {
                        var sim=new MatchSim(world){KeepFrames=true};
                        sim.Begin(a,b,41001);
                        Set(sim,"_rng",new Random(trials[team*count+i]));
                        Set(sim,"_tm",60.0);
                        Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                        object ball=Read(sim,"_b");
                        var all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                        object At(int t,string slot)=>all.Single(q=>(int)Read(q,"Team")==t && (string)Read(q,"Slot")==slot);
                        var h=At(team,"MCL"); var m=At(team,"WL"); var def=At(1-team,"DCL");
                        foreach(var p in all)
                            if((int)Read(p,"Team")==team) Place(p,2,4); else Place(p,scene=="through"?79:95,9);
                        Place(At(1-team,"GK"),103,34);
                        var probe=intercept ? def : h;
                        var clone=((Attributes)Read(probe,"A")).Clone();
                        clone[attribute]=level*5;
                        Set(probe,"A",clone);
                        Set(ball,"LastTeam",team);
                        Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),intercept?"Flight":"Held"));
                        if(intercept)
                        {
                            // Gözlenen top 38 m'de. Aynı hızda, pas çizgisine farklı uzaklıklardan yetişme.
                            double offset=1.1+4.0*(i+0.5)/count;
                            Place(def,54,34+offset); Set(def,"FaceX",(double)-dir);
                            Place(At(1-team,"MCR"),39,32);
                            Place(h,29,34); Place(m,65,34);
                            Set(ball,"Passer",h); Set(ball,"Receiver",m);
                            Set(ball,"FX0",X(scene=="late"?20:29)); Set(ball,"FY0",Y(34));
                            Set(ball,"X",X(38)); Set(ball,"Y",Y(34));
                            Set(ball,"FX1",X(65)); Set(ball,"FY1",Y(34));
                            Set(ball,"FT0",scene=="late"?59.0:59.5); Set(ball,"FT1",61.5);
                            Set(ball,"Chip",scene=="chip");
                            var point=((double x,double y))target.Invoke(sim,new[]{def})!;
                            if(X(point.x)<64.99) early++;
                            if(scene!="chip")
                            {
                                behave.Invoke(sim,null);
                                if(((IDictionary)Read(Read(def,"Own"),"Antic")).Contains(def)) cover++;
                            }
                            continue;
                        }
                        double x=scene=="finish"?97:57;
                        Place(h,x,34);
                        Set(ball,"Holder",h); Set(ball,"X",X(x)); Set(ball,"Y",Y(34));
                        Set(h,"ReceivedAt",scene=="scan"?56.0:59.5);
                        Set(h,"NextDecision",60.0);
                        Set(h,"MustPass",scene=="restart");
                        if(scene=="finish") { Place(m,92,43); Place(def,99,30); Set(h,"RoundCd",61.0); }
                        else if(scene=="through") { Place(m,76,29); Place(def,74,23); Place(At(1-team,"MCR"),56,36); }
                        else if(scene is "outlet" or "short") Place(m,scene=="short"?65:69,38);
                        else
                        {
                            Place(m,69,12);
                            Set(h,"FaceX",0.0); Set(h,"FaceY",scene=="front"?-1.0*dir:dir);
                        }
                        if(scene is "outlet" or "far" or "restart" or "scan" or "front") Place(def,56,36);
                        if(scene=="outlet") Place(At(team,"MCR"),55,24);
                        decide.Invoke(sim,null);
                        var action=sim.Decisions.Single();
                        var options=((IEnumerable)Read(sim,"_opts")).Cast<ITuple>().ToArray();
                        int kind=scene=="through"?5:0;
                        if(options.Any(o=>(int)o[0]! == kind && o[1]==m))eligible++;
                        if(action.Kind==kind && action.Target==((Player)Read(m,"P")).Id)chosen++;
                        double gap=options.Max(o=>(double)o[3]!)-action.U;
                        Expect(double.IsFinite(gap) && gap>=0,"Seçenek puanı");
                        regret+=gap;
                        if(gap<1e-9)best++;
                        if(action.Kind==2)shots++;
                        if(action.Kind==1)carries++;
                    }
                    output.WriteLine($"{attribute},{scene},{team},{level},{count},{eligible},{chosen},{best},{regret/count:F6},{shots},{carries},{early},{cover}");
                    Expect(scene!="chip" || early==0,"Aşırtma pasa yerde müdahale");
                    Expect(scene!="restart" || chosen==count,"Zorunlu pas");
                    Expect(scene!="short" || eligible==count,"Açık kısa pas atlandı");
                    results[(scene,level)]=(eligible,chosen,best,shots,early,cover,regret);
                }
            }
            // Aynı kurada bir defa okunmuş pas için tekrar gecikme uygulanmamalı.
            Expect(results[("late",5)]==results[("late",18)],"İkinci adımda tekrar okuma gecikmesi");
            if(count<256) continue;
            foreach(string scene in new[]{"outlet","finish"})
            {
                var low=results[(scene,5)]; var high=results[(scene,18)];
                Expect(high.best>low.best && high.regret<low.regret && high.best<count,"Karar farkı "+scene);
                Expect(scene=="outlet" ? high.chosen>low.chosen : high.shots>low.shots,"Pas ve şut tercihi");
            }
            Expect(results[("read",18)].early>results[("read",5)].early &&
                results[("read",18)].cover>results[("read",5)].cover,"Presçi ve kademenin pası sezmesi");
            foreach(string scene in new[]{"far","through"})
            {
                var low=results[(scene,5)]; var high=results[(scene,18)];
                Expect(high.eligible>low.eligible && high.chosen>low.chosen && low.eligible>0 && high.eligible<count,"Görüş farkı "+scene);
            }
            Expect(results[("front",5)].eligible>results[("far",5)].eligible &&
                results[("scan",5)].eligible>results[("far",5)].eligible,"Gövde yönü ve tarama süresi");
        }
    }
}
