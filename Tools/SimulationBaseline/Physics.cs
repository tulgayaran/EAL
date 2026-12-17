using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void Physics(TextWriter output)
    {
        CheckPhysics();
        foreach(int seed in new[]{41002,41045})
        {
            var fixture=fixtures[(seed-41001)%fixtures.Length];
            var replay=new MatchSim(world);
            replay.Begin(Team(fixture.A),Team(fixture.B),seed);
            var live=((System.Collections.IEnumerable)Read(replay,"_all")).Cast<object>().ToArray();
            while(!replay.Done && (int)Read(replay,"_period")==0) replay.Step();
            foreach(var q in live)
                if((bool)Read(q,"_on") && ((bool)Read(q,"Throwing") || (double)Read(q,"OutsideUntil")>replay.Time))
                    throw new InvalidDataException($"Devre sonrası taç işareti {seed} {replay.Time} {Read(q,"Idx")} son={Read(q,"OutsideUntil")}");
        }
        CheckContactRegressions();
        var games=Enumerable.Range(0,count).Select(i=>
        {
            var (a,b)=fixtures[i%fixtures.Length];
            return (a:Team(a),b:Team(b));
        }).ToArray();
        var totals=new long[count][];
        Parallel.For(0,count,Workers,n=>
        {
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Play(games[n].a,games[n].b,41001+n);
            totals[n]=MeasureMotion(sim);
        });
        string[] keys={"steps","speedOver11","turn135","sprints","accel6","brake6","within55cm","within25cm",
            "meetBetween","meetOpponent","meetHolder","contacts","challenges","goals","fastSteps","sprintHalfSeconds","halfSecondBursts"};
        output.WriteLine("seed,"+string.Join(",",keys));
        for(int i=0;i<count;i++) output.WriteLine($"{41001+i},"+string.Join(",",totals[i]));
        Console.WriteLine(string.Join(" ",keys.Select((name,i)=>name+"="+totals.Sum(r=>r[i]))));
    }

    // Sadece ardışık açık oyun kareleri. İki merkezin aynı anda birbirine en yakın olduğu an.
    static long[] MeasureMotion(MatchSim sim)
    {
        var f=sim.Frames;
        var ids=sim.FrameIds.ToArray();
        var episodes=ids.Select(_=>new SprintSeries()).ToArray();
        var teams=sim.Report.Players.Select(p=>p.Team).ToArray();
        long steps=0,fast=0,turn=0,sprint=0,accel=0,brake=0,overlap=0,deep=0,between=0,rival=0,holder=0,contacts=0;
        for(int k=1;k<f.Count;k++)
        {
            var a=f[k-1];var b=f[k];
            bool continuous=Continuous(a,b,sim.Report);
            if(!continuous)foreach(var e in episodes)e.Add(0);
            if(a.Dead || b.Dead || b.T-a.T!=MatchSim.Dt) continue;
            for(int i=0;i<ids.Length;i++)
            {
                if(!Present(a,i) || !Present(b,i)){episodes[i].Add(0);continue;}
                double dx=b.X[i]-a.X[i],dy=b.Y[i]-a.Y[i],d=Math.Sqrt(dx*dx+dy*dy);
                if(continuous)episodes[i].Add(d);
                double speed=d/MatchSim.Dt;
                steps++;
                if(speed>11)fast++;
                if(speed>5.5)sprint++;
                if(k>=2 && !f[k-2].Dead && a.T-f[k-2].T==MatchSim.Dt && f[k-2].X[i]>=0)
                {
                    var c=f[k-2];
                    double ux=a.X[i]-c.X[i],uy=a.Y[i]-c.Y[i],u=Math.Sqrt(ux*ux+uy*uy);
                    if(speed>=3 && u>=3*MatchSim.Dt && dx*ux+dy*uy < -Math.Sqrt(0.5)*u*d)
                    {
                        turn++;
                        for (int j=k-3;j<=k;j++)
                        {
                            if(j<0)continue;
                            var z=f[j];
                            Console.WriteLine($"Dönüş {z.T} {i} {sim.Report.Players[i].Slot} {z.X[i]:F3}/{z.Y[i]:F3} hedef {z.TX[i]:F2}/{z.TY[i]:F2} rol {z.Role[i]} top {z.Holder} " +
                                string.Join(" ",Enumerable.Range(0,ids.Length).Where(m=>m!=i && z.X[m]>=0 &&
                                    Math.Abs(z.X[m]-z.X[i])<4 && Math.Abs(z.Y[m]-z.Y[i])<4)
                                    .Select(m=>$"{m}={z.X[m]:F2}/{z.Y[m]:F2}")));
                        }
                    }
                    double da=(d-u)/(MatchSim.Dt*MatchSim.Dt);
                    if(da>6)accel++;
                    if(da< -6)brake++;
                }
                for(int j=i+1;j<ids.Length;j++)
                {
                    if(a.X[j]<0 || b.X[j]<0)continue;
                    double x=a.X[j]-a.X[i],y=a.Y[j]-a.Y[i],ex=b.X[j]-b.X[i],ey=b.Y[j]-b.Y[i];
                    if(Math.Min(x,ex)>1 || Math.Max(x,ex)< -1 || Math.Min(y,ey)>1 || Math.Max(y,ey)< -1)continue;
                    double end=ex*ex+ey*ey;
                    if(end<0.55*0.55)
                    {
                        overlap++;
                        Console.WriteLine($"Adım sonu {a.T} {i}/{j}, {a.X[i]:F2},{a.Y[i]:F2} -> {b.X[i]:F2},{b.Y[i]:F2} ve {a.X[j]:F2},{a.Y[j]:F2} -> {b.X[j]:F2},{b.Y[j]:F2} d={Math.Sqrt(end):F3} top={a.Holder}/{b.Holder} yakınlar="+
                            string.Join(" ",Enumerable.Range(0,ids.Length).Where(m=>m!=i && m!=j && b.X[m]>=0 && Math.Abs(b.X[m]-b.X[i])<3 && Math.Abs(b.Y[m]-b.Y[i])<3)
                            .Select(m=>$"{m}={b.X[m]:F2}/{b.Y[m]:F2}")));
                    }
                    if(end<0.25*0.25)deep++;
                    double vx=ex-x,vy=ey-y,den=vx*vx+vy*vy;
                    double t=den==0 ? 0 : Math.Clamp(-(x*vx+y*vy)/den,0,1);
                    double mx=x+t*vx,my=y+t*vy,gap=mx*mx+my*my;
                    if(gap<1 && teams[i]!=teams[j])contacts++;
                    if(gap>=0.55*0.55 || x*x+y*y<0.55*0.55 || end<0.55*0.55)continue;
                    Console.WriteLine($"Yakın geçiş {a.T} {i}/{j}, {a.X[i]:F2},{a.Y[i]:F2} -> {b.X[i]:F2},{b.Y[i]:F2} ve {a.X[j]:F2},{a.Y[j]:F2} -> {b.X[j]:F2},{b.Y[j]:F2} d={Math.Sqrt(gap):F3} baş={Math.Sqrt(x*x+y*y):F3} son={Math.Sqrt(end):F3} top={a.Holder}/{b.Holder} yakınlar="+
                        string.Join(" ",Enumerable.Range(0,ids.Length).Where(m=>m!=i && m!=j && b.X[m]>=0 && Math.Abs(b.X[m]-b.X[i])<3 && Math.Abs(b.Y[m]-b.Y[i])<3)
                        .Select(m=>$"{m}={b.X[m]:F2}/{b.Y[m]:F2}")));
                    between++;
                    if(teams[i]!=teams[j]) rival++;
                    if(ids[i]==a.Holder || ids[j]==a.Holder)holder++;
                }
            }
        }
        Expect(steps>0 && rival<=between && deep<=overlap,"Hareket ölçümü");
        var r=sim.Report;
        foreach(var e in episodes)e.Add(0);
        return new[]{steps,fast,turn,episodes.Sum(e=>e.Episodes),accel,brake,overlap,deep,between,rival,holder,contacts,
            r.Stats[0].Tackles+r.Stats[1].Tackles,r.HomeGoals+r.AwayGoals,sprint,episodes.Sum(e=>e.Steps),episodes.Sum(e=>e.ShortBursts)};
    }

    void CheckContactRegressions()
    {
        var scenario=Scenarios().Single(s=>s.Group=="instruction" && s.Label=="Tempo" && s.Level=="-2");
        var (a,b)=fixtures[0];
        var replay=new MatchSim(world){KeepFrames=true};
        replay.Begin(Prepare(a,b,scenario,true),Prepare(b,a,scenario,false),41005);
        while(!replay.Done) replay.Step();
        var slow=MeasureMotion(replay);
        Expect(slow[1]==0 && slow[2]==0 && slow[6]==0 && slow[8]==0,"Düşük tempoda temas sonrası ani dönüş");
        foreach(int seed in new[]{41185,41188,41253})
        {
            var pair=fixtures[(seed-41001)%fixtures.Length];
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Play(Team(pair.A),Team(pair.B),seed);
            var row=MeasureMotion(sim);
            Expect(row[1]==0 && row[2]==0 && row[6]==0 && row[8]==0,$"{seed} hız, dönüş ve çakışma");
        }
    }

    void CheckPhysics()
    {
        var sim=new MatchSim(world);
        sim.Begin(Team(fixtures[0].A),Team(fixtures[0].B),41001);
        var roster=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
        object Call(string key,params object[] args)=>typeof(MatchSim).GetMethod(key,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
        object At(int t,string slot)=>roster.Single(p=>(int)Read(p,"Team")==t && (string)Read(p,"Slot")==slot);
        for(int team=0;team<2;team++)
        {
            var p=At(team,"MCL");
            double dir=team==0?1:-1;
            void Velocity(double x,double y=0){ Set(p,"VX",dir*x);Set(p,"VY",dir*y); }
            double Vx()=>dir*(double)Read(p,"VX");
            (double x,double y) Step(double vx,double vy=0)
            {
                var v=((double x,double y))Call("Travel",p,dir*vx,dir*vy,Math.Sqrt(vx*vx+vy*vy),4.5);
                return (dir*v.x,dir*v.y);
            }
            Set(p,"MaxSpeed",8.0);
            Velocity(6);
            double stop=0;
            for(int i=0;i<3;i++)stop+=Step(0).x;
            Expect(Math.Abs(stop-2.5)<1e-6 && Math.Abs(Vx())<1e-6,"Fren mesafesi");
            Velocity(7);
            var turn=Step(-7);
            Expect(turn.x>0 && Vx()>0,"Sprintte ani geri dönüş");
            Velocity(7); Step(0,7);
            double side=(double)Read(p,"VY");
            Expect(Vx()>0 && Vx()*Vx()+side*side<49,"Yanal dönüşte hız kaybı");
            Set(p,"X",50.0); Set(p,"Y",34.0); Set(p,"Energy",100.0); Set(p,"Burst",1.0);
            Velocity(0);
            double first=(double)Call("RunAcceleration",p,0.0);
            double covered=0,initial=0;
            for(int n=1;n<=5;n++)
            {
                var step=((double x,double y))Call("Travel",p,8.0*dir,0.0,8.0,first);
                covered+=dir*step.x;
                if(n==1)initial=Vx();
                double eta=(double)Call("PressTime",p,50+dir*5,34.0);
                Expect(eta>0 && double.IsFinite(eta),"Pres varış süresi");
                double save=Vx(); Velocity(0);
                double point=50+dir*(covered+1);
                Expect((bool)Call("CanMeetPass",p,point,34.0,n*MatchSim.Dt+1e-7)
                    && !(bool)Call("CanMeetPass",p,point,34.0,n*MatchSim.Dt-1e-4),"Pas süresi ve gerçek koşu");
                Velocity(save);
            }
            Expect(Math.Abs(initial-first*MatchSim.Dt)<1e-7 && Vx()<=8.000001,"İlk ivme ve azami hız");
            var ball=Read(sim,"_b");
            var h=At(1-team,"MCR");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
            Set(ball,"Holder",h);Set(ball,"X",50.0+dir*5);Set(ball,"Y",34.0);
            Set(p,"FaceX",0.0);Set(p,"FaceY",0.0);
            bool Look(double vx,double vy,double d)=>(bool)Call("FacePlay",p,dir*vx,dir*vy,d);
            Velocity(-2);
            Expect(Look(-3,0,4) && (double)Read(p,"FaceX")*dir>0.99 && Vx()<0,"Geri giderken topa bakış");
            Velocity(-7);
            Expect(!Look(-7,0,12) && (double)Read(p,"FaceX")*dir>0,"Sprintte ani gövde dönüşü");
            for(int j=0;j<6;j++)Look(-7,0,12);
            Expect((double)Read(p,"FaceX")*dir< -0.99,"Uzun dönüş koşusunda gövde hareketi");
            Set(p,"ReceivedAt",sim.Time); Set(p,"AssistFromX",10.0); Set(p,"ReceivedFrom",9);
            Expect((double)Call("BackToGoal",p)>0.7,"Sırtı dönük top kontrolü");
            Set(p,"FaceX",dir);Set(p,"FaceY",0.0);
            Expect((double)Call("BackToGoal",p)==0,"Göğsü kaleye dönük top kontrolü");
            double Limit(double x,double y)=>(double)Call("DefensiveSpeed",p,dir*x,dir*y,Math.Sqrt(x*x+y*y));
            double back=Limit(-8,0);
            Expect(back>2 && back<4 && Limit(8,0)==8 && Limit(-1,0)==1,"Geri adım hız sınırı");
            Set(p,"Energy",25.0);
            Expect(Limit(-8,0)<back,"Yorgunluk ve geri adım");
            Set(p,"Energy",100.0);
            double shuffle=Limit(0,8);
            Expect(shuffle>back && shuffle<6 && shuffle==Limit(0,-8),"İki yönde yanal savunma");
            Expect(Limit(-5,5)>back && Limit(-5,5)<shuffle,"Çapraz geri adım");
            var original=(Attributes)Read(p,"A");
            var test=original.Clone();Set(p,"A",test);
            test[Attr.Agility]=20; double slow=Limit(0,8);
            test[Attr.Agility]=95;
            Expect(Limit(0,8)>slow && Limit(-8,0)==back,"Çeviklik yanal adımı etkilemeli");
            test[Attr.Balance]=20; double low=Limit(-8,0);
            test[Attr.Balance]=95; Expect(Limit(-8,0)>low,"Denge geri adımı etkilemeli");
            Set(p,"A",original);
            void Path(object q,double x,double y,double ex,double ey)
            {
                Set(q,"X0",50+dir*x); Set(q,"Y0",34+dir*y);
                Set(q,"X",50+dir*ex); Set(q,"Y",34+dir*ey);
                Set(q,"VX",dir*(ex-x)/MatchSim.Dt); Set(q,"VY",dir*(ey-y)/MatchSim.Dt);
            }
            bool Hit(object a,object b)=>(bool)Call("BodyContact",a,b);
            double X(object q)=>dir*((double)Read(q,"X")-50);
            // Temasta normal hız silinir. Hareketin tersine kalan hızla ücretsiz çıkış olmamalı.
            Path(p,0,0,-1.5,1); Velocity(1,2);
            Call("StopNormal",p,0.0,dir,1.0);
            Expect(Vx()>=0 && Vx()<1,"Temas sonrası ters ivme");
            Path(p,0,0,1.5,1); Velocity(1,2);
            Call("StopNormal",p,0.0,dir,1.0);
            Expect(Vx()==1,"Temasta aynı yöndeki kayma korunmalı");
            Path(p,-2,0,1,0);Path(h,2,0,-1,0);
            Expect(Hit(p,h) && X(h)-X(p)>0.6 && Math.Abs(Vx())<1e-7,"Karşılıklı koşu ve durma");
            Path(p,-2,0,2,0);Path(h,0,-2,0,2);
            Expect(Hit(h,p) && X(p)<2,"Dik kesişme, aynı zaman");
            Path(p,-1,0,3,0);Path(h,0,-3,0,1);
            Expect(!Hit(p,h) && X(p)==3,"Dik kesişme, farklı zaman");
            Path(p,-1,0,2,0);Path(h,-1,1,2,1);
            Expect(!Hit(p,h),"Paralel koşu");
            // Taç çizgisi hareketi sınırladığında diğer oyuncu eksik mesafeyi karşılar.
            // Hem iki taç çizgisini hem de çiftin işlenme sırasını dene.
            foreach(bool reverse in new[]{false,true})
            {
                Path(p,0,33.8,0.85,33.8);
                Path(h,0.22,33.2,0.93,33.4);
                Expect(reverse?Hit(h,p):Hit(p,h),"Taç çizgisinde temas algılanmadı");
                double dx=X(h)-X(p),dy=(double)Read(h,"Y")-(double)Read(p,"Y");
                Expect(dx*dx+dy*dy>=0.619*0.619 && Math.Abs((double)Read(p,"Y")-34)<=33.80001,
                    "Taç çizgisinde oyuncular iç içe kaldı");
            }
            var mate=At(team,"MCR");
            Path(p,-2,0,1,0);Path(mate,0,0,0,0);
            Expect(Hit(p,mate) && X(mate)==0 && X(p)<-0.6,"Duran takım arkadaşı");
            double Contest(int power,int balance,double energy,bool swap=false)
            {
                Path(p,-1.3,0,0.2,0); Path(h,1.3,0,-0.2,0);
                Set(p,"A",test); test[Attr.Strength]=power; test[Attr.Balance]=balance;
                Set(p,"Energy",energy);
                Expect(swap?Hit(h,p):Hit(p,h),"Gövde teması");
                Expect(X(h)-X(p)>0.6 && X(p)>=-1.3 && X(h)<=1.3,"Temasta geri fırlatma");
                return X(p);
            }
            double strong=Contest(95,95,100);
            Expect(strong>Contest(20,95,100) && strong>Contest(95,20,100)
                && strong>Contest(95,95,20),"Güç, denge ve yorgunluk");
            Expect(Math.Abs(strong-Contest(95,95,100,true))<1e-7,"Temasta sıra bağımsızlığı");
            Set(p,"A",original);
            // Geri kalanları bu bire bir örneğin dışında tut.
            foreach(var other in roster)
                if (other!=h && other!=p) Path(other,-20,-20,-20,-20);
            Set(sim,"_tm",30.0);Set(h,"BeatenUntil",-1.0);Set(h,"DuelUntil",-1.0);
            Set(p,"DuelUntil",-1.0);Set(p,"BlockedBy",null!);Set(ball,"Holder",p);
            Path(p,-2,0,1,0); Path(h,1,0,-1,0);
            Call("ShieldCarrier",p);
            Expect(Read(p,"BlockedBy")==h && X(h)-X(p)>=1.299,"Top sahibinin önünde gövde engeli");
            Set(p,"BlockedBy",null!);
            Path(p,0,0,2,0); Path(h,-2,0,1,0);
            Call("ShieldCarrier",p);
            Expect(Read(p,"BlockedBy")==null && X(p)==2,"Arkadan gelen oyuncu taşıyıcıyı durduramaz");
            Path(p,-2,0,1,0); Path(h,1,0,-1,0);
            Set(h,"BeatenUntil",31.0); Call("ShieldCarrier",p);
            Expect(Read(p,"BlockedBy")==null && X(p)==1,"Geçilen savunmacının yeniden mücadele etmesi");
            Expect(Hit(p,h) && X(h)-X(p)>0.6,"Geçilen savunmacının gövdesi");
            Path(p,0,0,0,0);
            Set(p,"SpaceX",dir*0.6); Set(p,"SpaceY",dir*0.8);
            Call("SpaceStep",p);
            Expect(Math.Abs(X(p)-0.18)<1e-7 && Math.Abs(dir*((double)Read(p,"Y")-34)-0.24)<1e-7,
                "Kalabalıkta toplam yerleşim düzeltmesi");
            Call("SpaceStep",p);
            Expect(Math.Abs(X(p)-0.18)<1e-7,"Önceki adımın itmesi sıfırlanmalı");
        } // iki yönde fizik
    }
}
