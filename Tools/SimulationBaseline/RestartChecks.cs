using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Bu ölçüm 6.1'de de çalışır. Yalnız gerçek vuruşları sınıflandırır.
    public void Restarts62(TextWriter file)
    {
        file.WriteLine("seed,first,second,board1,board2,dead,celebration,pens,corners,high,shortPass,edge,other,near,shot,cross,pass,goals,shots,xg");
        var jobs=Enumerable.Range(0,count).Select(i=>{
            var (a,b)=fixtures[i%fixtures.Length];
            return (home:Team(a),away:Team(b),seed:620001+i);
        }).ToArray();
        var lines=new string[jobs.Length];
        Parallel.For(0,jobs.Length,i=>{
            var (home,away,seed)=jobs[i];
            var sim=new MatchSim(world);
            sim.Begin(home,away,seed);
            var ball=Read(sim,"_b");
            double dead=0,celebration=0,pens=0;
            int corners=0,high=0,shortPass=0,edge=0,other=0,near=0,shot=0,cross=0,pass=0;
            double Pos(object o,string key)=>(double)Read(o,key);
            while(!sim.Done)
            {
                Expect(sim.Time<10000,"Bitmeyen maç");
                bool stopped=Read(ball,"State").ToString()=="Dead";
                var kind=stopped?Read(sim,"_restart").ToString():"";
                if(stopped)dead+=MatchSim.Dt;
                if(stopped && (bool)Read(sim,"_pendingKickOff"))celebration+=MatchSim.Dt;
                if(kind=="Penalty")pens+=MatchSim.Dt;
                if(kind!="Corner" && kind!="FreeKick"){sim.Step();continue;}
                int side=(int)Read(sim,"_restartTeam");
                double x=Pos(sim,"_restartX"),dy=Pos(sim,"_restartY")-34;
                double dx=(side==0?105-x:x)+0.8;
                bool close=!(bool)Read(sim,"_indirect") && dx*dx+dy*dy<900 && Math.Abs(dy)<18;
                sim.Step();
                if(!(bool)Read(sim,"_kick") || Read(ball,"State").ToString()!="Flight")continue;
                bool loft=(bool)Read(ball,"IsCross");
                if(kind=="Corner")
                {
                    corners++;
                    if(loft)high++;
                    else
                    {
                        var mate=Read(ball,"Receiver");
                        double mx=Pos(mate,"X"),my=Pos(mate,"Y")-34;
                        double depth=side==0?mx:105-mx;
                        if(Math.Abs(my)>19 && Math.Abs(x-mx)<19)shortPass++;
                        else if(depth>=76 && depth<88 && Math.Abs(my)<=15)edge++;
                        else other++;
                    }
                }
                else if(close)
                {
                    near++;
                    if((bool)Read(ball,"IsShot"))shot++;
                    else if(loft)cross++;
                    else pass++;
                }
            }
            var r=sim.Report;
            CheckStats(r,seed);
            lines[i]=FormattableString.Invariant($"{seed},{r.FirstHalfSeconds-2700},{r.TotalSeconds-r.FirstHalfSeconds-2700},{r.AddedFirst},{r.AddedSecond},{dead},{celebration},{pens},{corners},{high},{shortPass},{edge},{other},{near},{shot},{cross},{pass},{r.HomeGoals+r.AwayGoals},{r.Stats.Sum(t=>t.Shots)},{r.Stats.Sum(t=>t.Xg):F4}");
        });
        foreach(string line in lines)file.WriteLine(line);
    }
    public void Pieces62(TextWriter file)
    {
        file.WriteLine("side,scene,n,shot,high,shortPass,edge,back");
        var (a,b)=fixtures[0];
        var sim=new MatchSim(world);
        object Call(string name,params object[] args)=>typeof(MatchSim).GetMethod(name,StateFields)!.Invoke(sim,args)!;
        var restart=Read(sim,"_restart").GetType();
        var ball=Read(sim,"_b");
        int trials=Math.Max(100,count);
        for(int side=0;side<2;side++)
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            var results=new Dictionary<string,(int shot,int high,int shortPass,int edge)>();
            foreach(string scene in new[]{"open","marked","lane","weakHead","strongHead","edgeOnly","backOnly",
                "fk8","fk18","noWall","angle","indirect","offside"})
            {
                int shot=0,high=0,shortPass=0,edge=0,back=0;
                bool corner=scene is "open" or "marked" or "lane" or "weakHead" or "strongHead" or "edgeOnly" or "backOnly";
                int n=scene is "edgeOnly" or "backOnly" or "offside"?10:trials;
                for(int i=0;i<n;i++)
                {
                    sim.Begin(Team(a),Team(b),622001+i);
                    var xi=((IEnumerable)Read(sim,"_all")).Cast<object>().Where(p=>(bool)p.GetType().GetProperty("OnPitch")!.GetValue(p)!).ToArray();
                    object At(string code,int team)=>xi.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==code);
                    void Place(object p,double x,double y)
                    {
                        Set(p,"X",X(x));Set(p,"Y",Y(y));Set(p,"TX",X(x));Set(p,"TY",Y(y));
                        Set(p,"VX",0d);Set(p,"VY",0d);
                    }
                    Set(sim,"_tm",150d);
                    double bx=corner?104.7:scene=="angle"?88.0:82, by=corner?0.3:scene=="angle"?18:34;
                    Call("SetRestart",Enum.Parse(restart,corner?"Corner":"FreeKick"),side,X(bx),Y(by),6d);
                    var h=Read(sim,"_taker");
                    var mates=xi.Where(q=>(int)Read(q,"Team")==side && q!=h && (string)Read(q,"Slot")!="GK").ToArray();
                    var cf=mates[0];var wide=mates[1];var top=mates[2];
                    var opp=1-side;
                    var marker=At("DCL",opp);
                    foreach(var p in xi)Place(p,48,50);
                    Place(At("GK",opp),104,34);
                    Place(At("DCR",opp),scene=="offside"?87:100,45);
                    Place(h,bx,by);
                    if(scene is not ("edgeOnly" or "backOnly"))Place(cf,94,31);
                    if(corner && scene!="backOnly")Place(top,82,22);
                    if(scene is not ("edgeOnly" or "backOnly"))Place(wide,corner?99:76,corner?5:43);
                    if(scene=="marked")Place(marker,99,5.4);
                    if(scene=="lane")Place(marker,102,2.45);
                    if(!corner)
                    {
                        var wall=(IList)Read(sim,"_wall");
                        wall.Clear();
                        if(scene!="noWall" && scene!="offside")
                        {
                            double wx=X((double)Read(sim,"_wallX")),wy=Y((double)Read(sim,"_wallY"));
                            var defenders=xi.Where(q=>(int)Read(q,"Team")==opp && (string)Read(q,"Slot") is not ("GK" or "DCR")).Take(4);
                            foreach(var d in defenders){Place(d,wx,wy+wall.Count-1.5);wall.Add(d);}
                        }
                    }
                    var skills=(double[])Read(h,"Comp");skills[(int)Comp.FreeKick]=scene=="fk8"?8:18;
                    skills[(int)Comp.Corner]=skills[(int)Comp.Cross]=14;
                    ((double[])Read(cf,"Comp"))[(int)Comp.Heading]=scene=="weakHead"?6:scene=="strongHead"?19:12;
                    Set(sim,"_indirect",scene=="indirect" || scene=="offside");
                    Call("ExecuteRestart");
                    bool goalTry=(bool)Read(ball,"IsShot");
                    if(goalTry)shot++;
                    else
                    {
                        object r=Read(ball,"Receiver");
                        if((bool)Read(ball,"IsCross")){Expect(r==cf,"Koşucu seçimi "+scene);high++;}
                        else if(r==wide || !corner && r==cf)shortPass++;
                        else if(r==top)edge++;
                        else {Expect(r!=null && mates.Contains(r),"Gerçek alıcı "+scene);back++;}
                    }
                    if(corner)Expect(((IList)Read(sim,"_offFrame")).Count==0,"İlk kornerde ofsayt");
                    if(scene=="offside")Expect(((IList)Read(sim,"_offPositions")).Count>0 && !goalTry &&
                        Read(ball,"Receiver")!=cf,"Serbest vuruşta ofsayt çizgisi");
                    if(scene=="indirect")Expect((bool)Read(sim,"_noDirectGoal") && !goalTry,"Endirekt vuruş");
                }
                file.WriteLine($"{side},{scene},{n},{shot},{high},{shortPass},{edge},{back}");
                results[scene]=(shot,high,shortPass,edge);
                if(scene=="edgeOnly")Expect(edge==n,"Yayda boş oyuncu");
                if(scene=="backOnly")Expect(back==n,"Boş alana zorlama");
            }
            Expect(results["open"].shortPass>results["marked"].shortPass && results["lane"].shortPass==0,"Kısa destek");
            Expect(results["strongHead"].high>results["weakHead"].high,"Hava tehdidi");
            Expect(results["fk18"].shot>results["fk8"].shot && results["fk18"].shot<trials,"Usta vurucu");
            Expect(results["noWall"].shot>results["fk18"].shot && results["angle"].shot<results["fk18"].shot,"Baraj ve açı");
        }
    }

    public void Clock62(TextWriter file)
    {
        var (a,b)=fixtures[0];
        var s=new MatchSim(world);
        var ball=Read(s,"_b");
        var kind=Read(s,"_restart").GetType();
        object Call(string name,params object[] args)=>typeof(MatchSim).GetMethod(name,StateFields)!.Invoke(s,args)!;
        void Begin(bool waste=false)
        {
            var home=Team(a);
            if(waste)home.Tactic.Set(Instruction.TimeWasting,1);
            s.Begin(home,Team(b),627001);
            Expect(s.Stoppages.Count==0 && s.Report.FirstHalfSeconds==2700 && s.Report.TotalSeconds==5400,"Başlangıç süresi");
        }
        void Tick(int n)
        {
            for(int i=0;i<n;i++)
            {
                Call("TrackStoppage");
                Set(s,"_tm",s.Time+MatchSim.Dt);
                Call("AnnounceTime");
            }
        }
        double Credit(string reason)=>s.Stoppages.Where(q=>q.reason==reason).Sum(q=>q.credit);
        void Near(double a1,double b1,string label)=>Expect(Math.Abs(a1-b1)<1e-6,$"{label} {a1} / {b1}");
        double share=GameConfig.Current.MatchTimeWasteAddedPct/100.0;
        Begin(true);
        var parent=((object[])Read(s,"_t"))[0];
        object keeper=parent.GetType().GetProperty("Gk")!.GetValue(parent)!;
        Set(s,"_tm",100d);Set(s,"_restart",Enum.Parse(kind,"None"));
        Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Loose"));Set(ball,"LastTeam",1);
        Set(keeper,"X",5d);Set(keeper,"Y",34d);Set(ball,"X",5d);Set(ball,"Y",34d);
        Call("Gain",keeper,false,0d);
        Expect((bool)Read(keeper,"GkHands"),"Kaleci topu almadı");
        double from=(double)Read(s,"_keeperDelayFrom");
        Tick((int)Math.Ceiling((from-100+1)/MatchSim.Dt));
        double actual=s.Time-from;
        Near(Credit("KeeperDelay"),actual*share,"Kaleci gerçekleşen süre");
        Call("SetRestart",Enum.Parse(kind,"ThrowIn"),0,45d,0.2d,3d);
        double extra=(double)Read(s,"_restartDelay");
        double planned=(double)Read(s,"_restartAt");
        Expect(extra>0 && s.Report.FirstHalfSeconds==2700,"Erken telafi");
        Tick((int)Math.Ceiling((planned-s.Time)/MatchSim.Dt));
        Near(Credit("KeeperDelay"),actual*share,"Kesilmiş bekleme");
        Near(Credit("RestartDelay"),extra*share,"Gecikmeli taç");
        Near(s.Report.FirstHalfSeconds,2700+Math.Floor((actual+extra)*share+1e-8),"Tek kez telafi");
        Begin(true);
        Call("SetRestart",Enum.Parse(kind,"GoalKick"),0,5.5d,34d,4d);
        double delay=(double)Read(s,"_restartDelay");
        Tick(20);Near(Credit("RestartDelay"),0,"Kaleci henüz hazır değil");
        Set(s,"_gkReadyAt",s.Time);
        Tick((int)Math.Ceiling(((double)Read(s,"_gkHold")+(double)Read(s,"_gkExtra"))/MatchSim.Dt));
        Near(Credit("RestartDelay"),delay*share,"Kale vuruşu");
        Begin(true);
        Call("SetRestart",Enum.Parse(kind,"Corner"),0,104.7,0.3,6d);
        foreach(object t in (object[])Read(s,"_t"))Set(t,"LastStop",Read(s,"_stop"));
        Tick(100);
        Near(Credit("Substitution"),50,"İki takım aynı aralık");
        Near(Credit("RestartDelay"),0,"Aynı aralık iki kez eklenmedi");
        Begin();
        double boardAt=2700-GameConfig.Current.MatchAddedBoardLead*60;
        Set(s,"_tm",boardAt-65);Set(s,"_pendingKickOff",true);
        Tick(130);
        Expect(s.Report.AddedFirst==1 && s.Report.FirstHalfSeconds==2765,"İlan");
        Tick(126);
        Expect(s.Report.AddedFirst==1 && s.Report.FirstHalfSeconds==2828,"İlandan sonra");
        Near(s.Stoppages.Where(q=>q.afterBoard).Sum(q=>q.credit),63,"İlan sonrası pay");
        Begin();
        Set(s,"_tm",boardAt);
        Call("AnnounceTime");Set(s,"_pendingKickOff",true);Tick(130);
        Expect(s.Report.AddedFirst==0 && s.Report.FirstHalfSeconds==2765,"Sıfır ilan korunur");
        Begin();
        // Duruşu olmayan devrede otomatik bir dakika yok.
        Set(s,"_tm",2699.5);s.Step();
        Expect(s.Period==1 && s.Report.FirstHalfSeconds==2700 && s.Report.AddedFirst==0,"Olağan devre sonu");

        file.WriteLine("seed,ai,period,board,credited,after,actual,goal,pens,subs,keeper,restart");
        var jobs=Enumerable.Range(0,count).Select(i=>{
            var (h,v)=fixtures[i%fixtures.Length];
            var home=Team(h);var away=Team(v);
            home.Knockout=new KnockoutRule{ExtraTime=true};
            home.Human=away.Human=i%2==0;
            return (home,away,seed:628001+i);
        }).ToArray();
        var rows=new string[count][];
        Parallel.For(0,count,i=>{
            var (home,away,seed)=jobs[i];
            var sim=new MatchSim(world);
            var r=sim.Play(home,away,seed);
            CheckStats(r,seed);
            var events=sim.Stoppages;
            double end=0;
            foreach(var q in events)
            {
                Expect(q.until>q.from && q.from>=end-1e-8 && q.credit>=0 && q.credit<=q.until-q.from+1e-6 && q.period<4,"Çakışma "+seed);
                end=q.until;
            }
            int periods=r.ExtraTime?4:2;
            rows[i]=new string[periods];
            int[] boards={r.AddedFirst,r.AddedSecond,r.AddedEt1,r.AddedEt2};
            int[] times={0,r.FirstHalfSeconds,r.ExtraTime?r.EtStartSeconds:r.TotalSeconds,r.EtHalfSeconds,r.TotalSeconds};
            for(int p=0;p<periods;p++)
            {
                var part=events.Where(x=>x.period==p).ToArray();
                double Sum(string cause)=>part.Where(x=>x.reason==cause).Sum(x=>x.credit);
                double credit=part.Sum(x=>x.credit),post=part.Where(x=>x.afterBoard).Sum(x=>x.credit);
                int extra=times[p+1]-times[p]-60*(p<2?45:GameConfig.Current.ExtraTimeHalfMinutes);
                Expect(extra>=Math.Floor(credit+1e-8) && boards[p]==(int)((credit-post+1e-8)/60),$"Saat {seed} {p} {extra} {credit}");
                Expect(part.All(q=>q.from>=times[p] && q.until<=times[p+1]+0.5),"Devre sınırı "+seed);
                rows[i][p]=FormattableString.Invariant($"{seed},{i%2},{p},{boards[p]},{credit:F4},{post:F4},{extra},{Sum("Goal"):F4},{Sum("Penalty"):F4},{Sum("Substitution"):F4},{Sum("KeeperDelay"):F4},{Sum("RestartDelay"):F4}");
            }
        });
        foreach(var line in rows.SelectMany(x=>x))file.WriteLine(line);
    }
}
