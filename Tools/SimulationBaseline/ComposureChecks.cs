using System.Collections;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Eşleştirilmiş denemeler. Aynı pozisyon, aynı kura ve aynı takım. Tek fark maç kopyasındaki soğukkanlılık.
    public void ComposureChecks(TextWriter output)
    {
        var seeds=new Random(18071);
        int[] trials=Enumerable.Range(0,2*count).Select(_=>seeds.Next()).ToArray();
        string[] scenes={"decisionFree","decisionPress","touchFree","touchPress","passFree","passPress",
            "passClosing","passLeaving","longPress","throughFree","throughPress","chipPress","crossPress",
            "shotFree","shotPress","oneOnOne","keeperClose","penalty","freeKick"};
        output.WriteLine("scene,team,level,trials,chosenPass,controlled,controlChance,meanErrorM,rushed,baseXg,goalChance,scored");
        var a=Team(fixtures[0].A);
        var b=Team(fixtures[0].B);
        for(int team=0;team<2;team++)
        {
            var outcomes=new Dictionary<(string scene,int level),(int chosen,double control,double error,double xg,double goal)>();
            double dir=team==0?1:-1;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            void Place(object p,double x,double y,double vx=0)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"X0",X(x)); Set(p,"Y0",Y(y));
                Set(p,"VX",dir*vx); Set(p,"VY",0.0); Set(p,"FaceX",dir); Set(p,"FaceY",0.0);
            }
            foreach(var scene in scenes)
            foreach(int level in new[]{5,12,18})
            {
                int chosen=0,controlled=0,rushed=0,scored=0;
                double control=0,error=0,baseXg=0,goal=0;
                for(int i=0;i<count;i++)
                {
                    bool shot=scene is "shotFree" or "shotPress" or "oneOnOne" or "keeperClose" or "penalty" or "freeKick";
                    bool touch=scene is "touchFree" or "touchPress";
                    bool decision=scene is "decisionFree" or "decisionPress";
                    bool through=scene is "throughFree" or "throughPress" or "chipPress";
                    bool cross=scene=="crossPress";
                    var sim=new MatchSim(world){KeepFrames=decision};
                    sim.Begin(a,b,41001);
                    Set(sim,"_rng",new Random(trials[team*count+i]));
                    Set(sim,"_tm",600.0);
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    var all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    object At(int side,string slot)=>all.Single(z=>(int)Read(z,"Team")==side && (string)Read(z,"Slot")==slot);
                    void Call(string name,params object?[] args)=>typeof(MatchSim).GetMethod(name,StateFields)!.Invoke(sim,args);
                    var h=At(team,shot?"STC":"MCL");
                    var mate=At(team,"WL"); var def=At(1-team,"DCL");
                    var ball=Read(sim,"_b");
                    foreach(var p in all)
                        if((int)Read(p,"Team")==team) Place(p,2,4); else Place(p,95,9);
                    var attrs=((Attributes)Read(h,"A")).Clone();
                    attrs[Attr.Composure]=level*5;
                    Set(h,"A",attrs);
                    Set(h,"Comp",MatchRatings.Compute((Player)Read(h,"P"),attrs));
                    double x=shot ? (scene=="freeKick"?83:scene=="penalty"?94:92) : cross?85:57;
                    double y=cross?7:34;
                    Place(h,x,y);
                    Place(At(1-team,"GK"),scene=="keeperClose"?95:103,34);
                    if(scene.EndsWith("Press",StringComparison.Ordinal)) Place(def,x-1.4,y);
                    if(scene is "passClosing" or "passLeaving") Place(def,x-3.2,y,scene=="passClosing"?5:-5);
                    Set(h,"ReceivedAt",598.0); Set(h,"NextDecision",600.0);
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),touch?"Flight":"Held"));
                    Set(ball,"X",X(x)); Set(ball,"Y",Y(y)); Set(ball,"LastTeam",team);
                    if(!touch) Set(ball,"Holder",h);
                    if(decision)
                    {
                        Place(mate,69,38); Place(At(team,"MCR"),55,24);
                        if(scene=="decisionPress") Place(def,56,36);
                        Call("Decide");
                        if(sim.Decisions.Single().Target==((Player)Read(mate,"P")).Id) chosen++;
                    }
                    else if(touch)
                    {
                        Place(mate,41,34);
                        if(scene=="touchPress") Place(def,x,y+1.4);
                        Set(ball,"FX0",X(41)); Set(ball,"FY0",Y(34)); Set(ball,"FX1",X(x)); Set(ball,"FY1",Y(y));
                        Set(ball,"FT0",599.0); Set(ball,"FT1",600.0);
                        Set(ball,"Passer",mate); Set(ball,"Receiver",h);
                        double chance=-1;
                        sim.OnSkillSample=(id,key,value)=>{ if(key=="WeakFoot") chance=value; };
                        Call("FlightTick"); Call("FlightResolve");
                        Expect(chance is >0 and <1,"İlk kontrol ölçümü");
                        control+=chance;
                        if(Read(ball,"Holder")==h) controlled++;
                    }
                    else if(shot)
                    {
                        if(scene=="shotFree") Place(def,97,41);
                        var type=scene switch {
                            "penalty"=>ChanceType.Penalty,"freeKick"=>ChanceType.FreeKick,
                            "oneOnOne" or "keeperClose"=>ChanceType.OneOnOne,_=>ChanceType.BoxShot };
                        double quality=-1;
                        sim.OnShotEstimate=(_,_,xg,q,locked,roll)=>{
                            Expect(!locked,"İlk şutta gol kilidi");
                            baseXg+=xg; quality=q;
                            if(roll)scored++;
                        };
                        Call("Shoot",h,type,null); ResolveTestShot(sim);
                        Expect(quality is >0 and <1,"Şut olasılığı");
                        goal+=quality;
                    }
                    else
                    {
                        double mx=cross?93:through?76:scene=="longPress"?89:73;
                        Place(mate,mx,34);
                        // Duran top kullanıcısına 3,2 m uzaktan yaklaşma açık oyun baskısı üretmemeli.
                        if(i==0 && (scene is "passClosing" or "throughPress" or "crossPress"))
                        {
                            (double,double) Restart(double vx)
                            {
                                Place(def,x-3.2,y,vx);
                                Set(sim,"_rng",new Random(906));
                                Set(ball,"Holder",h);
                                if(cross) Call("Cross",h,false,true);
                                else if(through) Call("ThroughBall",h,mate,false,true);
                                else Call("Pass",h,mate,false,true);
                                return ((double)Read(ball,"FX1"),(double)Read(ball,"FY1"));
                            }
                            Expect(Restart(5)==Restart(-5),"Duran topa açık oyun baskısı uygulandı "+scene);
                            Place(def,x-(scene=="passClosing"?3.2:1.4),y,scene=="passClosing"?5:0);
                            Set(sim,"_rng",new Random(trials[team*count+i]));
                            Set(ball,"Holder",h);
                            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                        }
                        if(cross) Call("Cross",h,false,false);
                        else if(through) Call("ThroughBall",h,mate,scene=="chipPress",false);
                        else Call("Pass",h,mate,scene=="longPress",false);
                        Expect(Read(ball,"State").ToString()=="Flight","Pas çıkmadı "+scene);
                        if((bool)Read(ball,"Rushed"))rushed++;
                        // Ara pasta koşu payı değişebilir. Yalnız enine sapmayı ölç.
                        double dx=through?0:X((double)Read(ball,"FX1"))-mx;
                        double dy=Y((double)Read(ball,"FY1"))-34;
                        error+=Math.Sqrt(dx*dx+dy*dy);
                    }
                }
                output.WriteLine($"{scene},{team},{level},{count},{chosen},{controlled},{control/count:F8},{error/count:F8},{rushed},{baseXg/count:F8},{goal/count:F8},{scored}");
                outcomes[(scene,level)]=(chosen,control,error,baseXg,goal);
            }
            foreach(int level in new[]{5,12,18})
            {
                Expect(outcomes[("decisionFree",level)].chosen==outcomes[("decisionFree",12)].chosen,
                    "Baskısız karar değişti");
                Expect(outcomes[("touchFree",level)].control==outcomes[("touchFree",12)].control,
                    "Baskısız ilk kontrol değişti");
                double free=outcomes[("passFree",level)].error, closing=outcomes[("passClosing",level)].error;
                Expect(outcomes[("passLeaving",level)].error==free && free<closing && closing<outcomes[("passPress",level)].error,
                    "Yaklaşan, uzaklaşan ve yakın rakip");
                foreach(var s in new[]{"shotFree","shotPress","oneOnOne","keeperClose","penalty","freeKick"})
                    Expect(outcomes[(s,level)].xg==outcomes[(s,12)].xg,"Pozisyon kalitesi değişti "+s);
            }
            if(count<256) continue;
            Expect(outcomes[("touchPress",18)].control>outcomes[("touchPress",5)].control,"Baskıda ilk kontrol");
            Expect(outcomes[("decisionPress",18)].chosen>=outcomes[("decisionPress",5)].chosen,"Baskıda pas kararı");
            foreach(var s in new[]{"passPress","longPress","throughPress","chipPress","crossPress"})
                Expect(outcomes[(s,5)].error>outcomes[(s,12)].error && outcomes[(s,12)].error>outcomes[(s,18)].error,
                    "Baskıda pas sapması "+s);
            double Gap(string s)=>outcomes[(s,18)].goal-outcomes[(s,5)].goal;
            Expect(Gap("shotFree")>0 && Gap("oneOnOne")>Gap("shotFree") && Gap("keeperClose")>0 && Gap("shotPress")>0,
                "Soğukkanlılık karşı karşıya daha belirgin olmalı");
        }
    }
}
