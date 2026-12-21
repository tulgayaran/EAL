using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using System.Reflection;

internal sealed partial class MatchAudit
{
    // Motorun fayda puanından bağımsız ölçüm. Aynı 4 eşleşme ve tohumlarla iki yönü de incele.
    public void OffBall(TextWriter output)
    {
        CheckOffBall();
        var games = Enumerable.Range(0,count).Select(i =>
        {
            var (a,b) = fixtures[i%fixtures.Length];
            return (a:Team(a), b:Team(b));
        }).ToArray();
        var results = new long[count][];
        Parallel.For(0,count,Workers,n =>
        {
            var sim = new MatchSim(world) { KeepFrames = true };
            sim.Begin(games[n].a,games[n].b,41001+n);
            var sides=(object[])Read(sim,"_t");
            var field=sides[0].GetType().GetField("ThirdRunner",StateFields)!;
            var tracked=new object?[2];
            int starts=0, passes=0, controls=0, pending=-1;
            while (!sim.Done)
            {
                sim.Step();
                var f=sim.Frames[^1];
                if (pending>=0 && (f.BallState!=1 || f.Kick))
                {
                    if (!f.Dead && f.Holder==pending) controls++;
                    pending=-1;
                }
                for(int side=0;side<2;side++)
                {
                    var runner=field.GetValue(sides[side]);
                    if (runner!=null && runner!=tracked[side]) starts++;
                    if (f.Kick && f.Receiver>=0 && runner!=null && sim.FrameIds[(int)Read(runner,"Idx")]==f.Receiver)
                    { passes++; pending=f.Receiver; }
                    tracked[side]=runner;
                }
            }
            results[n] = InspectOffBall(sim).Concat(new long[] {starts,passes,controls}).ToArray();
        });
        string[] names = { "held","triangles","runs","openRuns","openBlind","requests","toRequest","returns","toReturn",
            "shortPasses","received","oneTwos","thirdMan","outside","inside","plannedThird","passedThird","controlledThird" };
        output.WriteLine("seed,"+string.Join(",",names));
        for (int i=0; i<count; i++) output.WriteLine($"{41001+i},"+string.Join(",",results[i]));
        Console.WriteLine(string.Join(" ",names.Select((name,i)=>name+"="+results.Sum(a=>a[i]))));
    }

    // Sahadaki tek değişkeni iki hücum yönünde de değiştir. Yalnızca kopyalar kullanılır.
    void CheckOffBall()
    {
        for (int t=0; t<2; t++)
        {
            var sim=new MatchSim(world);
            sim.Begin(Team(fixtures[0].A),Team(fixtures[0].B),41001);
            var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            var teams=(object[])Read(sim,"_t");
            object opp=teams[1-t], ball=Read(sim,"_b");
            double X(double x)=>t==0 ? x : 105-x;
            double Y(double y)=>t==0 ? y : 68-y;
            void Place(object p,double x,double y,double speed=0)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"TX",X(x)); Set(p,"TY",Y(y));
                Set(p,"VX",t==0 ? speed : -speed); Set(p,"VY",0.0);
            }
            object At(int team,string slot)=>all.Single(p=>(int)Read(p,"Team")==team && (string)Read(p,"Slot")==slot);
            object Call(string name,params object[] args)=>typeof(MatchSim).GetMethod(name,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            // Aynı pozisyonda tek bir niteliği değiştir. Maçtaki değerler de kopyadan ayrı kalır.
            double Effect(object player,Attr attribute,Func<double> measure)
            {
                var original=(Attributes)Read(player,"A");
                var test=original.Clone();
                Set(player,"A",test);
                try
                {
                    test[attribute]=25;
                    double low=measure();
                    test[attribute]=90;
                    return measure()-low;
                }
                finally { Set(player,"A",original); }
            }
            foreach(var p in all) Place(p,8,5);
            var h=At(t,"MCL"); var r=At(t,"WL"); var marker=At(1-t,"DCL");
            Place(h,45,30); Place(r,56,30,4); Place(marker,56,18);
            Set(ball,"Holder",h); Set(ball,"X",X(45)); Set(ball,"Y",Y(30));
            Set(r,"ReqUntil",2.0); Set(r,"ReqX",X(64)); Set(r,"ReqY",Y(30));
            double Option()=>(double)Call("RunOption",h,r,X(64),Y(30),opp);
            double Aim()=>X((((double x,double y,double open))Call("RunAim",h,r,opp,11.0)).x);
            double ahead=Aim();
            Expect(Option()>0 && ahead>56 && ahead<=64,$"Boş ve erişilebilir buluşma noktası {t} {Option()} {ahead}");
            Place(r,56,30,-4);
            Expect(Aim()<ahead,"Ters koşuda öne pas");
            Place(r,56,30,4); Place(marker,56,25);
            Expect(Option()==0,"Savunmacı pas sırasında hatta yetişebiliyor");
            Place(marker,52,30);
            Expect(Option()==0,"Kapalı pas koridoru");
            Call("ReviewRun",h,r,opp);
            Expect((double)Read(r,"ReqUntil")>0,"Anlık kapanmada koşu bozuldu");
            Place(marker,56,18); Set(sim,"_tm",MatchSim.Dt);
            Call("ReviewRun",h,r,opp);
            Expect((double)Read(r,"ReqUntil")>0,"Yeniden açılan pas kanalı");
            Place(marker,52,30); Set(sim,"_tm",2*MatchSim.Dt); Call("ReviewRun",h,r,opp);
            Set(sim,"_tm",3*MatchSim.Dt); Call("ReviewRun",h,r,opp);
            Expect((double)Read(r,"ReqUntil")<0,"Kapanan koşu sonlandırılmadı");
            Set(sim,"_tm",0.0); Set(r,"ReqUntil",2.0);
            Place(marker,64,30);
            Expect(Option()==0,"Dolu koşu hedefi");
            Place(marker,58,30);
            double Blind()=>(double)Call("BlindSide",h,r,marker,X(61),Y(33));
            double back=Blind();
            double front=(double)Call("BlindSide",h,r,marker,X(55),Y(33));
            Expect(back>front && front==0,"Savunmacının kör omzu");
            foreach (var attr in new[] {Attr.OffTheBall,Attr.Anticipation})
                Expect(Effect(r,attr,Blind)>0,$"{attr} kör nokta avantajını artırmalı");
            foreach (var attr in new[] {Attr.Marking,Attr.Concentration})
                Expect(Effect(marker,attr,Blind)<0,$"{attr} kör nokta avantajını azaltmalı");
            Expect(Option()==0,"Kör omuz kapalı pas yolunu açamaz");
            Place(marker,10,10);
            var mate=At(t,"MCR");
            double Space()=>(double)Call("VacatedSpace",h,r,X(55),Y(30));
            Place(mate,59,30,5);
            Expect(Space()>0,"Koşucunun açtığı alan");
            Place(mate,59,30,-5);
            Expect(Space()==0,"Dolmak üzere olan alan");
            Place(mate,59,30,0);
            Expect(Space()==0,"Hareketsiz arkadaş");
            double TriangleAt(double x,double y)=>(double)Call("Triangle",h,X(57),Y(30),X(x),Y(y),opp);
            Expect(TriangleAt(45,42)>0 && TriangleAt(33,30)==0,"Üçgen ve düz hat ayrımı");
            Place(marker,51,36);
            Expect(TriangleAt(45,42)==0,"Destekler arasındaki kapalı hat");
            Place(marker,10,10); Place(r,46,41); Place(mate,41,30);
            Set(r,"ReqUntil",-1.0); Set(mate,"RunUntil",3.0); Set(mate,"RunY",Y(41));
            Call("ThirdMan",mate,h);
            Expect(Read(teams[t],"ThirdRunner")==null,"Verkaç koridorunu kapatma");
            Set(mate,"RunUntil",-1.0);
            Call("ThirdMan",mate,h);
            Expect(Read(teams[t],"ThirdRunner")==r && (double)Read(r,"ReqUntil")>0
                && X((double)Read(r,"ReqX"))>46,"Üçüncü oyuncu seçimi");
            foreach (var p in all) Place(p,8,5);
            var fullback=At(t,"DL");
            var dials=Read(teams[t],"D");
            Set(dials,"Forward",0.65); Set(fullback,"Energy",95.0);
            Place(fullback,55,12); Place(r,64,20);
            (int rule,double x,double y) Route(double limit=84)=>
                ((int,double,double))Call("FullbackRoute",fullback,r,opp,limit);
            Expect(Route().rule==1,"Savunmada emniyet yokken bindirme");
            Place(At(t,"DCL"),43,24); Place(At(t,"DCR"),46,39);
            Expect(Route().rule==2 && Route().y<15,"İçe kat eden kanadın dışından bindirme");
            Place(r,64,6);
            var inner=Route();
            Expect(inner.rule==3 && inner.y>11,"Çizgideki kanadın içinden koşu");
            Place(marker,inner.x,inner.y);
            Expect(Route().rule==1 && Route().x<64,"İç koridorda rakip varsa geride destek");
            Place(marker,8,5);
            Expect(Route(65).rule==1,"Ofsayt çizgisinde bindirmeyi iptal et");
            Set(dials,"Forward",0.30);
            Expect(Route().rule==1,"Savunmacı anlayışta bek emniyeti");
            Set(dials,"Forward",0.65);
            Place(h,41,30); Place(mate,47,30);
            Call("OneTwo",h,mate);
            Expect((double)Read(h,"RunUntil")>0 && X((double)Read(h,"RunX"))>45,"Verkaçta açık dönüş yolu");
            Set(ball,"Holder",mate); Set(ball,"X",X(47)); Set(ball,"Y",Y(30));
            double ReturnTime()
            {
                Set(mate,"NextDecision",1.8); Set(h,"RunUntil",0.55);
                Call("ReturnWindow",h,mate);
                return (double)Read(mate,"NextDecision");
            }
            foreach (var attr in new[] {Attr.FirstTouch,Attr.Decisions,Attr.Teamwork,Attr.Vision})
                Expect(Effect(mate,attr,ReturnTime)<0,$"{attr} açık dönüş pası kararını hızlandırmalı");
            double ready=ReturnTime();
            Expect(ready>=MatchSim.Dt && ready<1.8 && (double)Read(h,"RunUntil")>ready,"Dönüş pası karar süresi");
            Set(h,"RunUntil",-1.0);
            Place(marker,51.7,25); Place(At(1-t,"DCR"),51.7,35);
            Call("OneTwo",h,mate);
            Expect((double)Read(h,"RunUntil")<0,"İki dönüş yolu da kapalı");
            Place(marker,8,5); Place(At(1-t,"DCR"),8,5);
            Place(h,56,28); Place(mate,55,37,4);
            Set(ball,"Holder",h); Set(ball,"X",X(56)); Set(ball,"Y",Y(28));
            var support=Read(teams[t],"Support");
            object? Late(double forward,bool counter=false)=>
                Call("LateMidfielder",h,opp,support,80.0,forward,counter);
            Expect(Late(0.65)==mate,"Geç koşu için açık kanal");
            Place(marker,67,37);
            Expect(Late(0.65)==null,"Geç koşu için kapalı kanal");
            Place(marker,8,5);

            // Özel roller takımın geride bıraktığı oyuncuları dikkate almalı.
            int index=Array.FindIndex(Lineup.Pitch,q=>q.Code=="MCR");
            void Assign(RoleDuty duty)=>Expect(sim.TacticOf(t).Roles.Set(index,
                RolePlan.Encode(PlayerRole.CentralMidfielder,duty)),"Orta saha görevi");
            double Advance(double depth)=>(double)Call("FocusAdvance",mate,depth);
            Set(dials,"FocusWide",-1d);
            Assign(RoleDuty.Support);
            Expect(Late(0.30)==null && Late(0.65)==mate && Late(0.30,true)==mate,"Destek, emniyet ve kontra");
            Expect(Advance(0.30)>0 && Advance(0.30)<Advance(0.65),"Odak ve gerideki emniyet");
            Assign(RoleDuty.Defend);
            Expect(Late(0.65)==null && Late(0.65,true)==null && Advance(0.65)==0,"Savunma görevini koru");
            Assign(RoleDuty.Attack);
            Expect(Late(0.30)==mate && Advance(0.30)==1,"Açık hücum görevini koru");
            Set(dials,"FocusWide",0d);
            Expect(Advance(0.65)==0,"Karma hücumda ek ileri çıkış yok");

            // Pasın gözlenebilir işaretleri iki saha yönünde de aynı sonucu vermeli.
            Place(mate,67,30); Place(marker,69,30);
            Set(h,"FaceX",t==0?1d:-1d); Set(h,"FaceY",0d);
            double Cue()=>(double)Call("ReadOutlet",h,mate);
            double Awareness()=>(double)Call("OutletReadiness",marker);
            Expect(Cue()>0.9 && (double)Call("ReadOutlet",null!,mate)==0,"Pasörün yönü");
            Expect(Effect(marker,Attr.Anticipation,Awareness)>0 && Effect(marker,Attr.Marking,Awareness)>0,
                "Markaj ve sezgi etkisi");
            (double x,double y) Mark()=>
                ((double,double))Call("MarkTarget",marker,mate,h,49d,40d,false,0.5,false,34d);
            var neutral=Mark();
            Set(dials,"FocusWide",-1d);
            Expect(Mark()==neutral,"Rakibin gizli odak talimatını okuma");
            Set(h,"FaceX",t==0?-1d:1d);
            // MarkTarget savunmanın yerel koordinatlarını döndürür. Kale x=0 yönündedir.
            Expect(Cue()==0 && Mark().x<neutral.x,"Ters yöne bakan pasörde kale tarafını koru");
            Set(h,"FaceX",t==0?1d:-1d);
            Place(mate,67,30,5);
            Expect(Cue()==0,"Derin koşuda kale tarafını bırakma");
            Place(mate,67,18);
            Expect(Cue()==0,"Farklı koridordaki oyuncuya otomatik sıkı markaj yok");
        }
    }

    static long[] InspectOffBall(MatchSim sim)
    {
        var roster = sim.Report.Players;
        var ids = sim.FrameIds.Select((id,i)=>(id,i)).ToDictionary(x=>x.id,x=>x.i);
        var team = roster.Select(p=>p.Team).ToArray();
        var side = new[] {0,1}.Select(t=>Enumerable.Range(0,team.Length).Where(i=>team[i]==t).ToArray()).ToArray();
        var frames = sim.Frames;
        int held=0, triangles=0, runs=0, openRuns=0, blind=0, passes=0, received=0, wall=0, third=0, outside=0, inside=0;
        var options = new int[team.Length];
        int lastKick=-1, lastFrom=-1, lastTo=-1;
        static double D2(SimFrame f,int i,int j)
        {
            double dx=f.X[i]-f.X[j], dy=f.Y[i]-f.Y[j];
            return dx*dx+dy*dy;
        }
        // İki oyuncu arasındaki doğru parçasının 2 m çevresi boş olmalı.
        bool Clear(SimFrame f,int i,int j)
        {
            double x=f.X[i], y=f.Y[i], dx=f.X[j]-x, dy=f.Y[j]-y, d2=dx*dx+dy*dy;
            if (d2<16) return false;
            foreach (int o in side[1-team[i]])
            {
                if (f.X[o]<0) continue;
                double ox=f.X[o]-x, oy=f.Y[o]-y, k=(dx*ox+dy*oy)/d2;
                if (k<=0.05 || k>=1) continue;
                ox-=dx*k; oy-=dy*k;
                if (ox*ox+oy*oy<4) return false;
            }
            return true;
        }
        for (int k=1;k<frames.Count;k++)
        {
            var f=frames[k]; var prev=frames[k-1];
            if (f.Dead || prev.Dead || f.T-prev.T!=MatchSim.Dt) { lastKick=-1; continue; }
            if (f.Kick)
            {
                int oldKick=lastKick;
                lastKick=-1;
                if (f.Lofted || f.IsCross || f.IsShot || !ids.TryGetValue(f.Kicker,out int a) ||
                    !ids.TryGetValue(f.Receiver,out int b) || team[a]!=team[b] || D2(f,a,b)>900) continue;
                passes++;
                int end=k+1;
                while (end<frames.Count && frames[end].BallState==1 && !frames[end].Kick) end++;
                if (end>=frames.Count || frames[end].Dead || frames[end].Holder!=f.Receiver) continue;
                received++;
                if (oldKick>=0 && lastTo==a && f.T-frames[oldKick].T<=5)
                {
                    var start=frames[oldKick];
                    if (start.X[b]>=0 && (team[a]==0?1:-1)*(f.X[b]-start.X[b])>=3)
                    {
                        if (b==lastFrom) wall++;
                        else third++;
                    }
                }
                lastKick=k; lastFrom=a; lastTo=b;
                continue;
            }
            if (!ids.TryGetValue(f.Holder,out int h)) continue;
            if (lastKick>=0 && lastTo!=h) lastKick=-1;
            if (roster[h].Slot=="GK" || f.Holder!=prev.Holder) continue;
            int t=team[h], sign=t==0?1:-1, size=0;
            double Depth(int i) => sign*(f.X[i]-52.5);
            double top=double.NegativeInfinity, line=top;
            foreach (int o in side[1-t])
            {
                if (f.X[o]<0) continue;
                double x=Depth(o);
                if (x>=top) { line=top; top=x; } else if (x>line) line=x;
            }
            line=Math.Max(0,Math.Max(line,sign*(f.BallX-52.5)));
            held++;
            bool triangle=false;
            foreach (int i in side[t])
            {
                if (i==h || roster[i].Slot=="GK" || f.X[i]<0 || prev.X[i]<0) continue;
                double d2=D2(f,i,h);
                if (d2<36 || d2>784) continue;
                double dx=f.X[i]-prev.X[i], dy=f.Y[i]-prev.Y[i];
                bool run=dx*dx+dy*dy>=2.25 && Depth(i)>=Depth(h)-3;
                if (run) runs++;
                if (Depth(i)>line) continue;
                int mark=-1;
                double nearest=double.MaxValue;
                foreach (int o in side[1-t])
                {
                    if (f.X[o]<0) continue;
                    double dd=D2(f,i,o);
                    if (dd<nearest) { mark=o; nearest=dd; }
                }
                if (nearest<6.25 || !Clear(f,h,i)) continue;
                if (run)
                {
                    openRuns++;
                    // Ölçümde savunmacının topa baktığı varsayılır.
                    if (nearest<49 && (f.X[i]-f.X[mark])*(f.BallX-f.X[mark])+(f.Y[i]-f.Y[mark])*(f.BallY-f.Y[mark])<0)
                        blind++;
                    if (roster[i].Slot is "DL" or "DR" && sign*dx>1 && Math.Abs(f.Y[h]-34)>12
                        && (f.Y[h]-34)*(f.Y[i]-34)>0 && Depth(i)>Depth(h))
                    {
                        double gap=Math.Abs(f.Y[i]-34)-Math.Abs(f.Y[h]-34);
                        if (gap>3) outside++;
                        if (gap< -3) inside++;
                    }
                }
                if (triangle || d2>576) continue;
                for(int z=0; z<size; z++)
                {
                    int j=options[z];
                    double other=D2(f,h,j), edge=D2(f,i,j);
                    if (edge<36 || edge>676) continue;
                    double cos=(d2+other-edge)/(2*Math.Sqrt(d2*other));
                    if (cos>=-0.64 && cos<=0.82 && Clear(f,i,j)) { triangle=true; triangles++; break; }
                }
                options[size++]=i;
            }
        }
        Expect(held>0 && runs>0 && openRuns<=runs && triangles<=held && received<=passes,"Topsuz ölçüm");
        return new long[] {held,triangles,runs,openRuns,blind,sim.DbgReq[0],sim.DbgReq[1],sim.DbgReq[2],sim.DbgReq[3],
            passes,received,wall,third,outside,inside};
    }
}
