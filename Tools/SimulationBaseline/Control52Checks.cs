using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Tek değişkenli karşılaştırmalar, aynı tohum ve iki hücum yönü.
    public void ControlChecks(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        var totals=new Dictionary<string,(double a,double b)>();
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=522001+n;
            double dir=team==0?1:-1;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
            MatchSim sim=null!;
            object ball=null!,own=null!,opp=null!,plan=null!,h=null!;
            object[] all=Array.Empty<object>();
            object At(string slot,int? who=null)=>all.Single(p=>(int)Read(p,"Team")==(who??team) && (string)Read(p,"Slot")==slot);
            object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Place(object p,double x,double y,double vx=0,double vy=0)
            {
                Set(p,"X",X(x));Set(p,"Y",Y(y));Set(p,"TX",X(x));Set(p,"TY",Y(y));
                Set(p,"X0",X(x));Set(p,"Y0",Y(y));Set(p,"VX",dir*vx);Set(p,"VY",dir*vy);
                Set(p,"SVX",dir*vx);Set(p,"SVY",dir*vy);Set(p,"Energy",95.0);
                Set(p,"NextDecision",21.0);Set(p,"ReqCd",50.0);Set(p,"ShakeCd",50.0);
                Set(p,"NoiseX",0.0);Set(p,"NoiseY",0.0);Set(p,"BeatenUntil",-100.0);
            }
            void Skill(object p,Attr attr,int v)
            {
                var copy=((Attributes)Read(p,"A")).Clone();copy[attr]=5*v;Set(p,"A",copy);
                var source=((Player)Read(p,"P")).MatchCopy();source.Attributes=copy;Set(p,"P",source);
                Set(p,"Comp",MatchRatings.Compute(source,copy));
            }
            void Start(double x,double y,double reception=0.5)
            {
                sim=new MatchSim(world);sim.Begin(a,b,seed);
                Set(sim,"_tm",20.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var sides=(object[])Read(sim,"_t");own=sides[team];opp=sides[1-team];plan=Read(own,"D");
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in all)Place(q,(int)Read(q,"Team")==team?5:98,5);
                h=At("MCL");Place(h,x,y);Set(h,"ReceivedAt",18.0);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",team);Set(ball,"X",X(x));Set(ball,"Y",Y(y));
                Set(plan,"Reception",reception);Set(h,"FaceX",dir);Set(h,"FaceY",0.0);
                Place(At("GK",1-team),103,34);
            }
            double F(object p,string key)=>(double)Read(p,key);
            void Record(string scene,double first,double second)
            {
                var t=totals.GetValueOrDefault(scene);
                totals[scene]=(t.a+first,t.b+second);
                output.WriteLine($"{team},{seed},{scene},{first:F8},{second:F8}");
            }

            (double x,double y,bool rushed,double gap) Kick(int side,int technique=12,double run=0,bool press=false,int foot=5)
            {
                Start(40,2);
                var m=At("WL");Place(m,56,2);
                var marker=At("DCL",1-team);Place(marker,56+side*6,7);
                if(press)Place(At("MCR",1-team),40,3.7);
                Set(h,"VY",dir*run);
                Set(plan,"Tempo",1.0);
                Skill(h,Attr.Technique,technique);
                var player=(Player)Read(h,"P");
                player.PreferredFoot=Foot.Left;player.WeakFoot=foot;
                Set(ball,"Y",Y(2.7));
                double x=0,y=0;bool rushed=false,seen=false;
                sim.OnPassExecution=p=>{
                    Expect(p.receiver==((Player)Read(m,"P")).Id && p.passer==player.Id && p.line,"Niyet");
                    Expect(Math.Abs(X(p.aimX)-56)<1e-8 && Math.Abs(Y(p.aimY)-2)<1e-8,"Çizgi hedefi");
                    seen=true;x=X(p.x);y=Y(p.y);rushed=p.rushed;
                };
                Call("Pass",h,m,false,false);
                Expect(seen && Read(ball,"Receiver")==m && F(ball,"FT1")>20,"Pas alıcısı");
                return (x,y,rushed,Math.Sqrt((x-56)*(x-56)+(y-2)*(y-2)));
            }
            var left=Kick(-1);var right=Kick(1);
            Expect(left==right,"Yakın rakip hedefi çekti");
            Record("rush",left.rushed?1:0,left.gap);
            Record("technique",Kick(1,8).gap,Kick(1,20).gap);
            Record("across",left.gap,Kick(1,run:6).gap);
            Record("pressure",left.gap,Kick(1,press:true).gap);
            Record("weak",left.gap,Kick(1,foot:1).gap);

            (double gap,double time) Touch(double pace,bool behind,bool pressure)
            {
                Start(46,34);Skill(h,Attr.FirstTouch,10);
                if(pressure)Place(At("MCR",1-team),46,35.8);
                Set(ball,"FX0",X(46+(behind?-pace:pace)));Set(ball,"FY0",Y(34));
                Set(ball,"FX1",X(46));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",19d);Set(ball,"FT1",20d);
                Call("FirstContact",h);
                double dx=F(h,"TouchX"),dy=F(h,"TouchY");
                return (Math.Sqrt(dx*dx+dy*dy),F(h,"ControlUntil")-20);
            }
            var soft=Touch(10,false,false);var hard=Touch(20,false,false);
            var back=Touch(20,true,false);var close=Touch(20,true,true);
            Expect(soft.time<hard.time && hard.time<back.time && back.time<close.time,"Karşılama süresi");
            Record("speed",soft.gap,hard.gap);Record("angle",hard.gap,back.gap);Record("contact",back.gap,close.gap);

            // Aynı hız ve hedef. Topa erişemeyen oyuncuya kontrol denemesi yazılamaz.
            void Receive(bool inRange)
            {
                Start(26,34);var m=At("WL");
                Place(m,46,inRange?34:38);Skill(m,Attr.FirstTouch,10);
                Place(At("DCL",1-team),46.5,36.2);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Holder",null!);Set(ball,"Passer",h);Set(ball,"Receiver",m);
                Set(ball,"PassFlight",true);Set(ball,"X",X(46));Set(ball,"Y",Y(34));
                Set(ball,"FX0",X(26));Set(ball,"FY0",Y(34));Set(ball,"FX1",X(46));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",19d);Set(ball,"FT1",20d);Set(sim,"_flightPending",true);
                Set(sim,"_segX0",X(36));Set(sim,"_segY0",Y(34));Set(sim,"_segU0",0.5);Set(sim,"_segU",1d);
                bool? held=null;
                sim.OnFirstControl=sample=>{
                    Expect(sample.passer==((Player)Read(h,"P")).Id && sample.receiver==((Player)Read(m,"P")).Id,"Hata sahibi");
                    held=sample.controlled;
                };
                Call("FlightResolve");
                Expect(held.HasValue==inRange,$"Erişim ve ilk temas ayrımı {seed} {inRange} {Read(ball,"State")}");
                if(held==true)Expect(Read(ball,"Holder")==m,"Kontrol");
                else
                {
                    Expect(Read(ball,"State").ToString()=="Loose","Seken top");
                    if(inRange)Expect(Read(sim,"_lastTouch")==m,"Son temas");
                    Record(inRange?"failedTouch":"missedTarget",Math.Abs(F(ball,"VX")),1);
                }
            }
            Receive(false);Receive(true);

            // Çizgiden önce topu karşılayan oyuncu ile çizgi dışındaki hedefi ayır.
            void MeetLine(bool reachable)
            {
                Start(50,10);var m=At("WL");
                Place(m,reachable?50:54,1.2);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Holder",null!);Set(ball,"Passer",h);Set(ball,"Receiver",m);
                Set(ball,"PassFlight",true);Set(ball,"X",X(50));Set(ball,"Y",Y(-2));
                Set(ball,"FX0",X(50));Set(ball,"FY0",Y(10));Set(ball,"FX1",X(50));Set(ball,"FY1",Y(-2));
                Set(ball,"FT0",19d);Set(ball,"FT1",20d);Set(sim,"_flightPending",true);
                Set(sim,"_segX0",X(50));Set(sim,"_segY0",Y(4));Set(sim,"_segU0",0.5);Set(sim,"_segU",1d);
                bool contact=false,throwIn=false;
                sim.OnFirstControl=_=>contact=true;
                sim.OnPossessionOrRestart=(_,line)=>throwIn|=line;
                Call("FlightResolve");
                Expect(contact==reachable && throwIn!=reachable,"Temas ve taç sırası");
                if(reachable)Expect(Math.Abs(Y(F(ball,"FY1"))-1.2)<1e-8,"Temas noktası");
            }
            MeetLine(true);MeetLine(false);
            // İki kanat ve iki ayak. Aynı takım, tohum, koşu ve baskı altında
            // çizgi etiketinin sapmaya geri beslenmediğini birebir denetle.
            foreach(bool top in new[]{false,true})
            foreach(var foot in new[]{Foot.Left,Foot.Right})
            {
                double band=top?1:-1;
                (double x,double y,double error) Line(double margin,int passing)
                {
                    double y=top?margin:68-margin;
                    Start(40,y);Skill(h,Attr.Passing,passing);
                    var player=(Player)Read(h,"P");
                    player.PreferredFoot=foot;player.WeakFoot=2;
                    Set(ball,"Y",Y(y+band*0.65));
                    var m=At("WL");Place(m,57,y);
                    Place(At("MCR",1-team),40,y+band*2.1);
                    double dx=0,dy=0;
                    sim.OnPassExecution=p=>{
                        Expect(p.line==(margin<5),"Çizgi bölgesi");
                        dx=X(p.x)-X(p.aimX);dy=Y(p.y)-Y(p.aimY);
                    };
                    Call("Pass",h,m,false,false);
                    return (dx,dy,Math.Sqrt(dx*dx+dy*dy));
                }
                double ex=0,ey=0;
                foreach(var width in new[]{1.0,4.9,5.1,10.0})
                {
                    var low=Line(width,8);var high=Line(width,18);
                    if(width==4.9){ex=high.x;ey=high.y;}
                    if(width==5.1)Expect(Math.Abs(high.x-ex)<1e-8 && Math.Abs(high.y-ey)<1e-8,"5 m süreksizliği");
                    Record($"line{width}",low.error,high.error);
                }
            }

            // Karşılamadan ikinci dokunuş penceresine kadar. Pasın ilk
            // hedefini değiştirmeden ilk kontrol veya baskıda kontrol kaybını say.
            (double gap,int lost,double x,double y) Trap(int first)
            {
                Start(32,34);var m=At("MCR");Place(m,48,34);
                Skill(m,Attr.FirstTouch,first);
                Set(m,"FaceX",dir);Set(m,"FaceY",0d);
                var d=At("MCL",1-team);
                Place(d,48.7,34+1.3+0.15*(n%6),0,-1.8);
                Set(d,"TackleCd",0d);Set(d,"TX",X(48));Set(d,"TY",Y(34));
                Call("Pass",h,m,false,false);
                double x=F(ball,"FX1"),y=F(ball,"FY1");
                // Son uçuş dilimindeki gerçek hedefi ve hızı koru.
                Set(ball,"X",x);Set(ball,"Y",y);Set(sim,"_tm",F(ball,"FT1"));
                double u0=Math.Max(0,1-MatchSim.Dt/(F(ball,"FT1")-F(ball,"FT0")));
                Set(sim,"_segX0",X(32)+(x-X(32))*u0);Set(sim,"_segY0",Y(34)+(y-Y(34))*u0);
                Set(sim,"_segU0",u0);Set(sim,"_segU",1d);
                Set(sim,"_flightPending",true);Call("FlightResolve");
                if(Read(ball,"Holder")!=m)return(-1,1,x,y);
                double dx=F(m,"TouchX"),dy=F(m,"TouchY");
                for(int tick=0;tick<2 && Read(ball,"Holder")==m && sim.Time<F(m,"ControlUntil");tick++)
                {
                    Call("Tackles");
                    if(Read(ball,"Holder")!=m)break;
                    Set(sim,"_tm",sim.Time+MatchSim.Dt);Call("Move");Call("SyncBallPosition");
                }
                return(Math.Sqrt(dx*dx+dy*dy),Read(ball,"Holder")==m?0:1,x,y);
            }
            var slow=Trap(8);var fine=Trap(18);
            Expect(slow.x==fine.x && slow.y==fine.y,"Alıcının özelliği pası değiştirdi");
            if(slow.gap>=0 && fine.gap>=0)Record("pairGap",slow.gap,fine.gap);
            Record("pairLoss",slow.lost,fine.lost);

            // Kanat oyuncusu aynı temas ve çıkış açısında eşit ve zayıf bekle karşılaşır.
            (int attempt,int won,int shot) Wing(int defence)
            {
                Start(65,10);h=At("WL");Place(h,85,16,4,0);
                foreach(var skill in new[]{Attr.Dribbling,Attr.Pace,Attr.Acceleration,Attr.FirstTouch,
                    Attr.Agility,Attr.Flair,Attr.Balance})Skill(h,skill,14);
                var d=At("DCL",1-team);Place(d,86.7,16,0,n%3-1);
                foreach(var skill in new[]{Attr.Tackling,Attr.Marking,Attr.Anticipation,Attr.Concentration,
                    Attr.Strength,Attr.Aggression,Attr.Decisions})Skill(d,skill,defence);
                Place(At("STC"),92,34);Place(At("DCR",1-team),96,34);
                Set(ball,"X",X(85));Set(ball,"Y",Y(16));Set(ball,"Holder",h);
                Call("Gain",h,false,0d);
                Set(h,"WideAtt",true);Set(h,"Carrying",true);Set(plan,"Dribble",0.75);
                bool tried=(bool)Call("TryFeint",h,own,opp,85d,16d);
                bool won=tried && F(d,"BeatenUntil")>20;
                bool shot=false;
                if(won)
                {
                    sim.OnShotEstimate=(side,_,_,_,_,_)=>shot|=side==team;
                    for(int tick=0;tick<12 && !shot && (int)Read(ball,"LastTeam")==team &&
                        Read(sim,"_restart").ToString()=="None";tick++)sim.Step();
                }
                return(tried?1:0,won?1:0,shot?1:0);
            }
            var equal=Wing(14);var weak=Wing(7);
            Record("wingTry",equal.attempt,weak.attempt);
            Record("wingWon",equal.won,weak.won);
            Record("wingShot",equal.shot,weak.shot);

            double Sweep(double distance,double vx,bool outlet,string expected,bool blocked=false)
            {
                Start(6,6);var g=At("GK");Place(g,22,34);
                if(outlet)Place(At("DCL"),32,25);
                if(blocked)Place(At("STC",1-team),27,29.5);
                Place(At("MCL",1-team),22+distance,34,vx);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Loose"));
                Set(ball,"Holder",null!);Set(ball,"LastTeam",1-team);Set(ball,"X",X(22));Set(ball,"Y",Y(34));
                Set(g,"GkHands",true);Set(g,"GkSweep",true);
                string result="";double arrival=-1;
                sim.OnSweepDecision=(_,name,eta)=>{result=name;arrival=eta;};
                Call("Gain",g,true,0d);
                Expect(!(bool)Read(g,"GkHands") && !(bool)Read(g,"GkSweep"),"Dışarıda elle oynama");
                Expect(result==expected && arrival>=0,$"Süpürücü {expected} / {result} ({arrival})");
                if(result=="settle")Expect(Read(ball,"Holder")==g && F(g,"NextDecision")>20 && F(g,"NextDecision")<21,"Kontrol");
                else Expect(Read(ball,"State").ToString()=="Flight" && (bool)Read(ball,"PassFlight")==(result=="pass"),"Ayakla çıkış");
                if(result=="pass")Expect(Read(ball,"Receiver")==At("DCL"),"Güvenli pas");
                return arrival;
            }
            Record("sweep",Sweep(15,0,true,"pass"),Sweep(2,-5,true,"clear"));
            Record("settle",Sweep(15,0,false,"settle"),Sweep(15,0,true,"settle",true));
            Record("closing",Sweep(4,5,false,"settle"),Sweep(4,-6,false,"clear"));
            // Son adımın sadece başında ya da sonunda mesafeye girmek aynı şey değildir.
            Start(52,34);Set(ball,"FT1",20-MatchSim.Dt*0.9);
            Set(h,"X0",X(49));Expect(!(bool)Call("CanMeetDelivery",h),"Geç kalan oyuncu");
            Set(h,"X0",X(52));Set(h,"X",X(55));Expect((bool)Call("CanMeetDelivery",h),"Zamanında erişim");
        }
        foreach(var key in new[]{"across","pressure","weak","speed","angle","contact"})
            Expect(totals[key].b>totals[key].a,key);
        Expect(totals["technique"].b<totals["technique"].a,"Pas tekniği");
        if(count>=100)
        {
            Expect(totals["rush"].a>0,"Acele pas örneği");
            foreach(var key in new[]{"line1","line4.9","line5.1","line10","pairGap","pairLoss"})
                Expect(totals[key].a>totals[key].b,key);
            Expect(totals["wingTry"].a>0 && totals["wingTry"].b>0 && totals["wingWon"].b>totals["wingWon"].a,"Kanat düellosu");
            var touch=totals["failedTouch"];var miss=totals["missedTarget"];
            Expect(touch.b>0 && touch.a/touch.b<miss.a/miss.b,"Temasta hız kaybı");
        }
    }
}
