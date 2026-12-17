using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Tek değişkenli karşılaştırmalar, aynı tohum ve iki hücum yönü.
    public void TouchFive(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        var totals=new Dictionary<string,(double a,double b)>();
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=117001+n;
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
            var data=new Dictionary<string,(double a,double b)>();
            void Record(string name,double v,double u=0)
            {
                Expect(double.IsFinite(v)&&double.IsFinite(u),name);
                data.Add(name,(v,u));
                var sum=totals.GetValueOrDefault(name);
                totals[name]=(sum.a+v,sum.b+u);
                output.WriteLine($"{team},{seed},{name},{v:F8},{u:F8}");
            }

            double F(object player,string key)=>(double)Read(player,key);

            void Advance()
            {
                for(int tick=0;tick<25 && Read(ball,"State").ToString()=="Flight";tick++)
                {
                    Set(sim,"_tm",F(sim,"_tm")+MatchSim.Dt);
                    Call("UpdateBall");Call("Behave");Call("Move");Call("FlightResolve");
                }
            }


            void FootOf(object who,Foot foot,int rating)
            {
                var src=((Player)Read(who,"P")).MatchCopy();src.PreferredFoot=foot;src.WeakFoot=rating;Set(who,"P",src);
            }
            double DistTo(object who,double x,double y)
            {
                double dx=F(who,"X")-x,dy=F(who,"Y")-y;return Math.Sqrt(dx*dx+dy*dy);
            }

            // Kontrollü pas. Başarılı ilk dokunuştan bir saniye sonra top kimde, rakip ne kadar uzakta?
            (double gap,double settle,double step,int clear) Receive(int touch,double speed,bool blocked=false,int pos=-1)
            {
                Start(52,34);Skill(h,Attr.FirstTouch,touch);Set(h,"ReceivedFrom",88);Set(h,"ReceivedAt",20.0);
                var rival=At("MCR",1-team);Place(rival,52.4,35.45);
                if(pos>=0)
                {
                    double side=pos%2==0?1:-1;
                    Place(rival,51.2+0.55*(pos%5),34+side*(1.25+0.28*(pos%4)),0.25*(pos%3),-side*(pos%3)*0.6);
                    Set(rival,"TX",X(52));Set(rival,"TY",Y(34));
                    Set(h,"TX",X(54));Set(h,"TY",Y(34));
                }Set(rival,"TackleCd",0.0);
                if(blocked)Place(At("DMC",1-team),54,32.5);
                Set(ball,"FX0",X(38));Set(ball,"FY0",Y(34));Set(ball,"FX1",X(52));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",20.0-14/speed);Set(ball,"FT1",20.0);
                Call("FirstContact",h);Call("SyncBallPosition");
                double gap=DistTo(h,F(ball,"X"),F(ball,"Y")),delay=F(h,"ControlUntil")-20,step=34-Y(F(h,"TY"));
                for(int t=0;t<2 && Read(ball,"Holder")==h;t++)
                {
                    Call("Tackles");if(Read(ball,"Holder")!=h)break;
                    Set(sim,"_tm",20+(t+1)*MatchSim.Dt);Call("Move");Call("SyncBallPosition");
                }
                return (gap,delay,step,Read(ball,"Holder")==h && DistTo(rival,F(h,"X"),F(h,"Y"))>2.1?1:0);
            }
            var rough=Receive(4,20);var deft=Receive(18,20);var gentle=Receive(4,10);var closed=Receive(18,20,true);
            Expect(rough.gap>deft.gap && rough.settle>deft.settle && gentle.gap<rough.gap && gentle.settle<rough.settle,"incoming pace");
            Expect(deft.step>rough.step && closed.step==0,$"first step {rough} {deft} {closed}");
            Record("firstGap",rough.gap,deft.gap);Record("firstSettle",rough.settle,deft.settle);
            Record("powerGap",gentle.gap,rough.gap);Record("powerSettle",gentle.settle,rough.settle);
            Record("pressureStep",rough.step,deft.step);Record("pressureEscape",rough.clear,deft.clear);
            Start(52,34);
            double Side()=> (double)Call("ReceivingSide",h,X(48),Y(37));
            var face=Side();Set(h,"FaceX",-dir);Expect(face>0 && Side()==-face,"body orientation");
            Record("oppositeSide",face,Side());
            int angle=n%20;
            Record("escapeMixed",Receive(4,16,false,angle).clear,Receive(18,16,false,angle).clear);

            // Aynı taşıyıcı için değişen tek etken rakibin hareket yönü veya rol.
            (int attempt,int won,double intent) Fake(double lateral,bool wide,bool covered=false)
            {
                Start(58,34);Place(h,58,34,4,0);Set(h,"Carrying",true);Set(h,"WideAtt",wide);
                Skill(h,Attr.Dribbling,16);Skill(h,Attr.Flair,16);Skill(h,Attr.Agility,16);
                Set(plan,"Dribble",0.75);
                var d=At("DCL",1-team);Place(d,59.7,34,0,lateral);
                if(covered){Place(At("DCR",1-team),61.4,36.5);Place(At("DMC",1-team),61.4,31.5);}
                var route=((double x,double y,double wrongWay))Call("FeintRoute",h,d,opp,4.0);
                double intent=(double)Call("FeintIntent",h,route.wrongWay);
                bool tried=(bool)Call("TryFeint",h,own,opp,58.0,34.0);
                bool won=tried && F(d,"BeatenUntil")>20;
                if(covered)Expect(!tried && route.x==0,"feint with no exit");
                else if(lateral!=0)Expect((Y(route.y)-34)*lateral<0,"wrong-side momentum");
                if(won)Expect(F(h,"TX")==route.x && F(h,"TY")==route.y && Read(ball,"Holder")==h,"actual exit");
                return(tried?1:0,won?1:0,intent);
            }
            var pivot=Fake(0,false);var wing=Fake(0,true);var rush=Fake(4,true);var mirror=Fake(-4,true);
            Expect(wing.intent>pivot.intent && rush.intent>wing.intent && rush==mirror,"role and direction");
            Fake(4,true,true);
            Record("feintRole",pivot.attempt,wing.attempt);Record("feintStep",wing.attempt,rush.attempt);
            Record("feintWon",wing.won,rush.won);

            // Üç ayrı rakip sırayla müdahale eder. Sadece gerçekten başlayan ikili mücadeleyi say.
            (int tried,int wins) Series(double energy,double reach,int dribble,int prior,double interval)
            {
                Start(56,34);Place(h,56,34,4,0);Set(h,"Carrying",true);
                Set(h,"Energy",energy);Set(h,"BeatN",prior);
                Skill(h,Attr.Dribbling,dribble);Skill(h,Attr.Balance,12);
                var rec=(PlayerMatch)Read(h,"Rec");
                int trials=0,wins=0;
                foreach(string slot in new[]{"DCL","DCR","DMC"})
                {
                    var d=At(slot,1-team);
                    double tm=20+trials*interval;
                    Set(sim,"_tm",tm);Set(h,"TapAt",tm);Set(h,"TackleCd",0.0);
                    Set(ball,"X",X(56+reach));Set(ball,"Y",Y(34));
                    Place(d,57.9,34.35,-1,0);Set(d,"TackleCd",0.0);
                    int w=rec.DuelsWon,l=rec.DuelsLost;
                    Call("Tackles");if(rec.DuelsWon+rec.DuelsLost==w+l)break;
                    trials++;
                    if(rec.DuelsWon==w || Read(ball,"Holder")!=h || Read(sim,"_restart").ToString()!="None")break;
                    wins++;Place(d,97,4);
                }
                return(trials,wins);
            }
            var fresh=Series(95,0.75,16,0,0.5);
            Expect(Series(95,0.75,16,5,0.5)==fresh,"past success changed duel outcome");
            var tired=Series(35,0.75,16,0,0.5);
            var exposed=Series(95,1.85,16,0,0.5);
            var poor=Series(95,0.75,4,0,0.5);
            var spaced=Series(95,0.75,16,0,3);
            for(int i=1;i<=3;i++)
                Record("duel"+i,fresh.tried>=i?1:0,fresh.wins>=i?1:0);
            Record("duelFatigue",fresh.wins>0?1:0,tired.wins>0?1:0);
            Record("duelTiming",fresh.wins>0?1:0,exposed.wins>0?1:0);
            Record("duelTechnique",poor.wins>0?1:0,fresh.wins>0?1:0);
            Record("duelRecovery",fresh.wins,spaced.wins);
            Start(56,34);Set(h,"LastChallenge",19.5);Set(h,"BeatN",3);
            double Load()=> (double)Call("RecoveryLoad",h);
            double demand=Load();Set(sim,"_tm",23.0);Expect(demand>0 && Load()==0,"recovered");
            Record("recovered",demand,Load());

            // Aynı hedefe vuruşta ayak, gövde ve baskı ayrı ayrı değiştirilir.
            double Strike(string kind,Foot foot,int weak,bool back,bool pressed)
            {
                bool cross=kind=="cross",sw=kind=="switch",air=kind=="long"||sw;
                bool through=kind=="through"||kind=="chip";
                double x=cross?78:32,y=cross?11:sw?12:34;
                double tx=cross?93:sw?46:air?70:through?54:44,ty=sw?53:34;
                Start(x,y);FootOf(h,foot,weak);
                var r=At("STC");Place(r,tx,ty);
                double len=DistTo(h,X(tx),Y(ty)),fx=(tx-x)/len,fy=(ty-y)/len;
                Set(h,"FaceX",dir*fx*(back?-1:1));Set(h,"FaceY",dir*fy*(back?-1:1));
                Set(h,"ReceivedAt",18.0);Set(ball,"X",X(x+0.78*fy));Set(ball,"Y",Y(y-0.78*fx));
                if(pressed)Place(At("MCR",1-team),x-1.4,y);
                if(cross)Call("Cross",h,false,false);
                else if(through)
                {
                    double high=(double)Call("HighLine",(double)Call("OffsideLine",team));
                    var aim=((double run,double y))Call("ThroughAim",h,r,high,kind=="chip");
                    tx+=aim.run;ty=Y(aim.y);Call("ThroughBall",h,r,kind=="chip",false);
                }
                else Call("Pass",h,r,air,false);
                double dx=F(ball,"FX1")-X(tx),dy=F(ball,"FY1")-Y(ty);
                return Math.Sqrt(dx*dx+dy*dy);
            }
            foreach(string type in new[]{"short","long","through","chip","switch","cross"})
            {
                double Miss(Foot foot,int weak,bool back=false,bool press=true)=>Strike(type,foot,weak,back,press);
                double good=Miss(Foot.Left,1),awkward=Miss(Foot.Right,1),turned=Miss(Foot.Right,1,true);
                double free=Miss(Foot.Right,1,false,false);
                Expect(Math.Abs(good-Miss(Foot.Right,5))<1e-6,"two-footed "+type);
                Record(type+"Foot",good,awkward);Record(type+"Body",awkward,turned);Record(type+"Pressure",free,awkward);
            }
            double Bend(bool corner,Foot foot,int weak)
            {
                Start(corner?104.5:70,corner?0.5:11);FootOf(h,foot,weak);
                Place(At("STC"),93,34);Call("Cross",h,corner,!corner);
                double t0=F(ball,"FT0"),t1=F(ball,"FT1"),endX=F(ball,"FX1"),endY=F(ball,"FY1");
                Set(sim,"_tm",(t0+t1)/2);Call("FlightTick");
                double dx=dir*(F(ball,"X")-(endX+F(ball,"FX0"))*0.5);
                Set(sim,"_tm",t1);Call("FlightTick");
                Expect(DistTo(ball,endX,endY)<1e-6,"restart endpoint");
                return dx;
            }
            foreach(bool corner in new[]{true,false})
            {
                double right=Bend(corner,Foot.Right,1),left=Bend(corner,Foot.Left,1);
                Expect(Math.Abs(right+left)<1e-6 && (!corner||right<0) && right==Bend(corner,Foot.Right,5),"restart foot");
                Record(corner?"cornerCurve":"freeCurve",left,right);
            }

            // Aynı ayak, aynı hazırlanma süresi. Mesafe, vuruş niteliği ve uçuş profili ayrı değişir.
            (double miss,double time,double height,int received) Flight(double distance,int quality,string mode)
            {
                Start(32,34);Skill(h,Attr.Passing,quality);Set(plan,"Tempo",0.5);
                var target=At("STC");Place(target,32+distance,34,mode=="chip"?4:0,0);
                double x=32+distance;
                if(mode=="chip")
                {
                    var aim=((double run,double y))Call("ThroughAim",h,target,(double)Call("HighLine",(double)Call("OffsideLine",team)),true);
                    x+=aim.run;Call("ThroughBall",h,target,true,false);
                }
                else Call("Pass",h,target,mode=="loft",false);
                double dx=F(ball,"FX1")-X(x),dy=F(ball,"FY1")-Y(34);
                double time=F(ball,"FT1")-F(ball,"FT0"),peak=0;
                for(int t=0;t<20 && Read(ball,"State").ToString()=="Flight";t++)
                {
                    Set(sim,"_tm",F(sim,"_tm")+MatchSim.Dt);Call("UpdateBall");peak=Math.Max(peak,F(ball,"Z"));
                    Call("Behave");Call("Move");Call("FlightResolve");
                }
                Expect(Read(ball,"State").ToString()!="Flight" && time>0,"flight end");
                return(Math.Sqrt(dx*dx+dy*dy),time,peak,Read(ball,"Holder")==target?1:0);
            }
            var near=Flight(10,12,"ground");var medium=Flight(19,12,"ground");var far=Flight(38,12,"loft");
            var below=Flight(24.99,12,"ground");var above=Flight(25.01,12,"ground");var chip=Flight(24,12,"chip");
            var weakLong=Flight(38,4,"loft");var greatLong=Flight(38,18,"loft");
            Expect(Math.Abs(below.miss-above.miss)<0.05,"distance discontinuity");
            Expect(chip.height>1.5 && chip.height<3.51 && far.height>2 && near.height<1,"flight height");
            Record("boundary25",below.miss,above.miss);Record("rangeError",near.miss,far.miss);
            Record("midflight",medium.miss,medium.received);Record("rangeControl",near.received,far.received);
            Record("rangeTime",near.time,far.time);Record("longSkill",weakLong.miss,greatLong.miss);
            Record("chipArrival",chip.time,chip.height);Record("chipReceived",chip.received);

            (double u,int sent,int free) Switch(bool press,bool marked,bool recent,bool trapped=true)
            {
                Start(45,12);var wide=At("WR");Place(wide,61,54);
                Set(h,"NextDecision",20.0);Set(h,"FaceX",dir*0.6);Set(h,"FaceY",dir*0.8);
                Set(plan,"Direct",0.65);Set(plan,"Width",0.65);Skill(h,Attr.Vision,17);
                if(recent)Set(own,"LastSwitchAt",17.0);
                if(trapped)
                {
                    Place(At("WR",1-team),48.2,8);Place(At("MCR",1-team),48.5,12);
                    Place(At("DR",1-team),48,16);Place(At("STC",1-team),43,17);
                    Place(At("DL"),39,8);Place(At("DMC"),47,19);
                }
                if(press)Place(At("MCL",1-team),43.55,12,1,0);
                if(marked)Place(At("DL",1-team),60.4,54.6);
                double weight=0;
                sim.OnDecide=(_,_,_,opts,_)=>weight=opts.Where(x=>x.kind==0 && x.mx==61).Sum(x=>x.u);
                Call("Decide");
                bool sent=Read(ball,"State").ToString()=="Flight" && Read(ball,"Receiver")==wide;
                if(sent)Advance();
                return (weight,sent?1:0,sent && Read(ball,"Holder")==wide && (double)Call("ClosingPressure",wide)<0.25?1:0);
            }
            var calm=Switch(false,false,false);var under=Switch(true,false,false);
            var repeat=Switch(true,false,true);var covered=Switch(true,true,true);
            Expect(under.u==repeat.u && covered.u<=repeat.u,"switch ban or marked receiver");
            Record("switchValue",calm.u,under.u);Record("switchChoice",calm.sent,under.sent);
            var freeRun=Switch(true,false,true,false);
            Record("switchFreeRun",freeRun.sent,freeRun.u);
            Record("switchRecent",repeat.sent,covered.sent);Record("switchRelief",repeat.sent,repeat.free);

            // v²/(2a) ve adım bölme. Zaman ölçeği durma mesafesini değiştirmemeli.
            double Stop(double speed,double step,double height=0)
            {
                Start(40,34);Call("Loose",X(40),Y(34),dir*speed*0.8,dir*speed*0.6,team,height,0.0,0);
                Set(ball,"RollDecel",3.0);
                for(int tick=0;tick<100 && (F(ball,"Z")>0 || F(ball,"VX")!=0);tick++)Call("LooseMove",step);
                double run=DistTo(ball,X(40),Y(34));
                Expect(Math.Abs(F(ball,"VX"))<1e-7 && Math.Abs(Y(F(ball,"Y"))-34-run*0.6)<1e-6,"roll direction");
                if(height==0)Expect(Math.Abs(run-speed*speed/6)<1e-6,$"stopping distance {run}");
                return run;
            }
            foreach(double v in new[]{2.0,6.0,10.0})Record("roll"+v,Stop(v,0.5),Stop(v,0.1));
            double hop=Stop(6,0.5,1.5),fine=Stop(6,0.1,1.5);
            Expect(hop>6 && Math.Abs(hop-fine)<0.10,$"bounce travel {hop} {fine}");
            Record("bounce",hop,fine);
            foreach((double dx,double dy) in new[]{(1.0,0.0),(0.0,1.0),(-0.8,-0.6)})
            {
                Start(42,34);var interceptor=At("MCR",1-team);
                Place(interceptor,42+dx*5.5,34+dy*5.5);
                Call("Loose",X(42),Y(34),dir*dx*6,dir*dy*6,team,0.0,0.0,0);
                Set(ball,"RollDecel",3.0);Call("UpdateBall");Call("UpdateBall");
                Expect(Read(ball,"Holder")==interceptor,"loose interception");
            }
            Record("looseIntercept",3);
        }
        // Sabit tohumlu yeterli örneklemde olasılıksal etkilerin yönünü de doğrula.
        if(count<96)return;
        foreach(string scene in new[]{"escapeMixed","feintRole","feintStep","duelTechnique","rangeError","switchChoice",
            "switchValue","shortFoot","shortBody","longFoot","chipFoot","throughFoot","switchFoot","crossFoot"})
            Expect(totals[scene].b>totals[scene].a,"expected increase "+scene);
        foreach(string scene in new[]{"duelFatigue","duelTiming","longSkill","switchRecent"})
            Expect(totals[scene].a>totals[scene].b,"expected decrease "+scene);
        Expect(totals["switchRelief"].b>0 && totals["duel3"].b>0 && totals["chipReceived"].a>0,"sequence completion");
    }
}
