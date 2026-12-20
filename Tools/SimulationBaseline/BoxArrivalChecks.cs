using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Aynı koşuları iki kaleye ve her iki taç çizgisinden kur.
    public void BoxChannels(TextWriter output)
    {
        output.WriteLine("side,flank,case,farX,farY,midX,midY,gap,farRun,midRun,farShift,midShift");
        int errors=0;
        var (home,away)=fixtures[0];
        var a=Team(home,Lineup.AutoPick(world,home,"4-2-3-1"));
        var b=Team(away,Lineup.AutoPick(world,away,"4-2-3-1"));
        for(int side=0;side<2;side++)
        foreach(int flank in new[]{-1,1})
        foreach(string scene in new[]{"short","deep","line","centralMarker"})
        {
            var sim=new MatchSim(world);
            sim.Begin(a,b,905107);
            Set(sim,"_tm",60d);
            Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            object At(string slot,bool opponent=false)=>all.Single(p=>(int)Read(p,"Team")==
                (opponent?1-side:side) && (string)Read(p,"Slot")==slot);
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"TX",X(x)); Set(p,"TY",Y(y));
                Set(p,"X0",X(x)); Set(p,"Y0",Y(y)); Set(p,"VX",0d); Set(p,"VY",0d);
                Set(p,"ReqCd",80d); Set(p,"ShakeCd",80d); Set(p,"React",0d);
            }
            foreach(var p in all) Place(p,30,4);
            var h=At(flank<0?"WL":"WR"); var far=At(flank<0?"WR":"WL"); var mid=At("AMC");
            double bx=scene=="line"?84:90, by=34+24*flank;
            double line=scene=="line"?87:scene=="deep"?98:90.5;
            Place(h,bx,by); Place(far,81,34-17*flank); Place(mid,81,34-4*flank);
            Place(At("STC"),86,34+4*flank); Place(At("MCL"),70,23); Place(At("MCR"),71,42);
            Place(At("DCL"),50,29); Place(At("DCR"),50,38);
            Place(At("GK",true),104,34); Place(At("DL",true),line,6);
            if(scene=="centralMarker") Place(At("DCL",true),89,34);
            var ball=Read(sim,"_b");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
            Set(ball,"Holder",h); Set(ball,"X",X(bx)); Set(ball,"Y",Y(by)); Set(ball,"LastTeam",side);
            Set(h,"NextDecision",60d); Set(h,"ReceivedAt",58d);
            var own=Read(h,"Own");
            Place(At(flank<0?"DL":"DR"),bx-6,by-2*flank);
            Set(own,"BallXS",bx); Set(Read(own,"D"),"Forward",0.7);
            typeof(MatchSim).GetMethod("Behave",StateFields)!.Invoke(sim,null);
            double fx=X((double)Read(far,"TX")),fy=Y((double)Read(far,"TY"));
            double mx=X((double)Read(mid,"TX")),my=Y((double)Read(mid,"TY"));
            double gap=Math.Sqrt((mx-fx)*(mx-fx)+(my-fy)*(my-fy));
            bool farRun=(bool)Read(far,"BoxOn"),midRun=(bool)Read(mid,"BoxOn");
            // Aynı kanatta bir arkadaşa pas havadayken, iki koşucu da alıcı değil.
            Set(sim,"_tm",60d+MatchSim.Dt);
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
            Set(ball,"Holder",null!); Set(ball,"Receiver",At(flank<0?"DL":"DR"));
            Set(ball,"Passer",h); Set(ball,"FT0",60d); Set(ball,"FT1",61.5);
            Set(ball,"FX0",X(bx)); Set(ball,"FY0",Y(by));
            Set(ball,"FX1",X(bx-3)); Set(ball,"FY1",Y(by-2*flank));
            Set(ball,"X",X(bx-1)); Set(ball,"Y",Y(by-0.7*flank));
            typeof(MatchSim).GetMethod("Behave",StateFields)!.Invoke(sim,null);
            double Shift(object p,double x,double y)=>Math.Sqrt(Math.Pow(X((double)Read(p,"TX"))-x,2)
                +Math.Pow(Y((double)Read(p,"TY"))-y,2));
            double df=Shift(far,fx,fy),dm=Shift(mid,mx,my);
            output.WriteLine(FormattableString.Invariant($"{side},{flank},{scene},{fx:F3},{fy:F3},{mx:F3},{my:F3},{gap:F3},{farRun},{midRun},{df:F3},{dm:F3}"));
            if(!farRun || !midRun || df>0.01 || dm>0.01) errors++;
            if(gap<3.5 || Math.Max(mx,fx)>line+0.01 || flank*(fy-34)>=0 ||
                scene=="centralMarker" && Math.Abs(my-34)<2) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Kanat ve on numara koşu koridorları {errors}");
    }

    public void LateArrivals(TextWriter output)
    {
        output.WriteLine("side,flank,case,runnerX,runnerY,outletX,run");
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(int flank in new[]{-1,1})
        foreach(string scene in new[]{"attack","normal","hold","early","noCover","noOutlet","full","closed","counterRisk","otherOutlet","deepBlock","equalBreak","blockedOutlet"})
        {
            string runner=flank<0?"MCR":"MCL";
            var sim=new MatchSim(world);
            sim.Begin(a,b,906027);
            Set(sim,"_tm",60d); Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            object At(string slot,bool rival=false)=>all.Single(p=>(int)Read(p,"Team")== (rival?1-side:side)
                && (string)Read(p,"Slot")==slot);
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"TX",X(x)); Set(p,"TY",Y(y));
                Set(p,"X0",X(x)); Set(p,"Y0",Y(y)); Set(p,"VX",0d); Set(p,"VY",0d);
                Set(p,"ReqCd",70d); Set(p,"ShakeCd",70d); Set(p,"React",0d);
            }
            foreach(var p in all) Place(p,30,4);
            var h=At(flank<0?"WL":"WR"); var mid=At(runner); var outlet=At(flank<0?"MCL":"MCR");
            var own=Read(h,"Own");
            var plan=((MatchTeamInput)Read(own,"In")).Tactic.Roles;
            if(scene!="normal")
                Expect(plan.Set(Array.FindIndex(Lineup.Pitch,t=>t.Code==runner),
                    RolePlan.Encode(PlayerRole.CentralMidfielder,scene=="hold"?RoleDuty.Defend:RoleDuty.Attack)),"Orta saha görevi");
            double x=scene=="early"?80:94, y=34+flank*23;
            Place(h,x,y); Place(mid,82,34-2*flank); Place(At("STC"),95,34+flank*5);
            Place(At(flank<0?"WR":"WL"),92,34-9*flank);
            Place(outlet,scene=="noOutlet"?61:82,34+10*flank);
            Place(At("DCL"),53,28);
            if(scene!="noCover"){ Place(At("DCR"),53,40); Place(At("DMC"),65,34); }
            if(scene=="full") Place(At("DL"),91,44);
            if(scene=="otherOutlet")Place(At(flank<0?"DL":"DR"),82,34+21*flank);
            Place(At("GK",true),104,34); Place(At("DR",true),98,7);
            if(scene=="closed")
            {
                Place(At("MCR",true),91,34); Place(At("DCL",true),91,29); Place(At("DCR",true),91,39);
            }
            if(scene=="deepBlock")
            {
                // Dört rakip yay çevresinde ama geri pası ve orta koridoru kapatmıyor.
                Place(At("DCL",true),85,34-flank*9); Place(At("DCR",true),85,34-flank*15);
                Place(At("MCL",true),83,34-flank*18); Place(At("MCR",true),87,34-flank*12);
            }
            if(scene=="blockedOutlet")
            {
                // Derinde kapanan takımın ceza yayı yanındaki oyuncuları çıkışta beklemiyor.
                Place(At("DCL",true),85,23); Place(At("DCR",true),85,45);
                Place(At("MCL",true),86,21); Place(At("MCR",true),86,47);
                Place(At("WL",true),84,20); Place(At("WR",true),84,48);
            }
            if(scene=="equalBreak")
            {
                Place(At("STC",true),56,34); Place(At("WL",true),61,43); Place(At("WR",true),61,24);
            }
            if(scene=="counterRisk")
            {
                Place(At("STC",true),57,31); Place(At("WL",true),57,40);
                Place(At("WR",true),58,24); Place(At("MCL",true),66,35);
            }
            var ball=Read(sim,"_b");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
            Set(ball,"Holder",h); Set(ball,"X",X(x)); Set(ball,"Y",Y(y)); Set(ball,"LastTeam",side);
            Set(h,"NextDecision",60d); Set(h,"ReceivedAt",58d);
            Set(own,"ShapeShift",40d); Set(own,"BallXS",x); Set(Read(own,"D"),"Forward",0.7);
            typeof(MatchSim).GetMethod("Behave",StateFields)!.Invoke(sim,null);
            double rx=X((double)Read(mid,"TX")),ry=Y((double)Read(mid,"TY")),back=X((double)Read(outlet,"TX"));
            bool run=(bool)Read(mid,"BoxOn") && rx>=88.5;
            output.WriteLine(FormattableString.Invariant($"{side},{flank},{scene},{rx:F3},{ry:F3},{back:F3},{run}"));
            if(run!=(scene is "attack" or "normal" or "otherOutlet" or "deepBlock") || (run && (back<76 || back>=88.5))) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Geç koşu veya geride emniyet {errors}");
    }

    // Pas verildiği an çizginin dışındaki koşucu ile sabit desteği ayır.
    public void BoxService(TextWriter output)
    {
        output.WriteLine("side,flank,slot,case,trials,offers,passes,aimX,aimY,meanValue");
        var (home,away)=fixtures[0];
        var decide=typeof(MatchSim).GetMethod("Decide",StateFields)!;
        var aim=typeof(MatchSim).GetMethod("ShortAim",StateFields)!;
        int errors=0;
        const int count=32;
        for(int side=0;side<2;side++)
        foreach(int flank in new[]{-1,1})
        foreach(string slot in new[]{"WL","MCL","AMC"})
        {
            string formation=slot=="AMC"?"4-2-3-1":"4-3-3";
            var a=Team(home,Lineup.AutoPick(world,home,formation));
            var b=Team(away,Lineup.AutoPick(world,away,formation));
            int free=0;
            foreach(string scene in new[]{"run","stand","screen","stop","outside"})
            {
                int offers=0,passes=0;
                double ax=0,ay=0,value=0;
                for(int n=0;n<count;n++)
                {
                    var sim=new MatchSim(world);
                    sim.Begin(a,b,906027+n*23);
                    Set(sim,"_tm",60d); Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    object At(string slot,bool rival=false)=>all.Single(p=>(int)Read(p,"Team")== (rival?1-side:side)
                        && (string)Read(p,"Slot")==slot);
                    double X(double x)=>side==0?x:105-x;
                    double Y(double y)=>side==0?y:68-y;
                    void Place(object p,double x,double y)
                    {
                        Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"TX",X(x)); Set(p,"TY",Y(y));
                        Set(p,"X0",X(x)); Set(p,"Y0",Y(y)); Set(p,"VX",0d); Set(p,"VY",0d);
                        Set(p,"ReqCd",70d); Set(p,"ShakeCd",70d); Set(p,"React",0d);
                    }
                    foreach(var p in all) Place(p,30,4);
                    var h=At("STC"); var r=At(slot);
                    double x=94.5,y=34+8*flank,rx=scene=="stop"?91:87.45,ry=34-2*flank;
                    Place(h,x,y); Place(r,rx,ry); Place(At("GK",true),104,34); Place(At("DR",true),98,7);
                    if(scene=="screen") Place(At("DCL",true),92,34+3*flank);
                    double tx=scene=="stop"?91.65:scene=="outside"?88:92;
                    Set(r,"TX",X(tx)); Set(r,"BoxOn",scene!="stand");
                    Set(r,"VX",(side==0?1d:-1d)*(scene=="stand"?0:5));
                    var skills=((Attributes)Read(h,"A")).Clone();
                    skills[Attr.Vision]=skills[Attr.Decisions]=skills[Attr.Teamwork]=90; Set(h,"A",skills);
                    Set(h,"ReceivedAt",57d); Set(h,"NextDecision",60d);
                    var ball=Read(sim,"_b");
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h); Set(ball,"LastTeam",side); Set(ball,"X",X(x)); Set(ball,"Y",Y(y));
                    var target=((double x,double y,double open))aim.Invoke(sim,new object[]{h,r,Read(At("GK",true),"Own"),Math.Sqrt((rx-x)*(rx-x)+100)})!;
                    ax=X(target.x); ay=Y(target.y);
                    sim.OnDecide=(_,_,_,list,pick)=>
                    {
                        double u=list.Where(q=>q.kind==0 && Math.Abs(q.mx-rx)<0.01).Sum(q=>q.u);
                        if(u>0) offers++;
                        value+=u;
                    };
                    decide.Invoke(sim,null);
                    if(Read(ball,"Receiver")==r) passes++;
                }
                output.WriteLine(FormattableString.Invariant($"{side},{flank},{slot},{scene},{count},{offers},{passes},{ax:F3},{ay:F3},{value/count:F4}"));
                if(scene=="run") {free=offers; if(ax<88.5 || free==0) errors++;}
                if(scene=="screen" && offers>=free || scene=="stand" && offers!=0 ||
                    scene=="stop" && ax>91.651 || scene=="outside" && (offers!=0 || ax>88.01)) errors++;
            }
        }
        output.Flush();
        Expect(errors==0,$"Koşu yoluna servis {errors}");
    }

    // Aynı alıcı ve vuruş hattı, yalnızca servisin yönü ve kontrol koşulları farklı.
    public void BoxFinish(TextWriter output)
    {
        output.WriteLine("side,flank,slot,case,samples,shots,utility");
        var (home,away)=fixtures[0];
        var decide=typeof(MatchSim).GetMethod("Decide",StateFields)!;
        const int samples=48;
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(int flank in new[]{-1,1})
        foreach(string slot in new[]{"WL","MCL","AMC"})
        {
            string formation=slot=="AMC"?"4-2-3-1":"4-3-3";
            var a=Team(home,Lineup.AutoPick(world,home,formation));
            var b=Team(away,Lineup.AutoPick(world,away,formation));
            var values=new Dictionary<string,double>();
            foreach(string scene in new[]{"square","back","near","forward","weak","heavy","screen","older"})
            {
                int shots=0;
                double u=0;
                for(int n=0;n<samples;n++)
                {
                    var sim=new MatchSim(world);
                    sim.Begin(a,b,906027+n*23);
                    Set(sim,"_tm",60d); Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    object At(string slot,bool rival=false)=>all.Single(p=>(int)Read(p,"Team")== (rival?1-side:side)
                        && (string)Read(p,"Slot")==slot);
                    double X(double x)=>side==0?x:105-x;
                    double Y(double y)=>side==0?y:68-y;
                    void Place(object p,double x,double y)
                    {
                        Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"TX",X(x)); Set(p,"TY",Y(y));
                        Set(p,"X0",X(x)); Set(p,"Y0",Y(y)); Set(p,"VX",0d); Set(p,"VY",0d);
                        Set(p,"ReqCd",70d); Set(p,"ShakeCd",70d); Set(p,"React",0d);
                    }
                    foreach(var p in all) Place(p,30,4);
                    var h=At(slot); double x=93,y=34+12*flank;
                    Place(h,x,y); Place(At("GK",true),104,34); Place(At("DCR",true),94,34+5*flank);
                    if(scene=="screen") Place(At("DCL",true),94.5,34+10.5*flank);
                    var skills=((Attributes)Read(h,"A")).Clone();
                    skills[Attr.FirstTouch]=skills[Attr.Technique]=scene=="weak"?20:90; Set(h,"A",skills);
                    Set(h,"ReceivedAt",scene=="older"?57d:59.5); Set(h,"NextDecision",60d);
                    Set(h,"RoundCd",67d); Set(h,"HeavyTouch",scene=="heavy"?0.85:0d);
                    Set(h,"AssistFromX",scene=="back"?94.05:scene=="near"?93.95:scene=="forward"?84d:x);
                    Set(h,"AssistFromY",34d+20*flank);
                    Set(h,"ReceivedFrom",((Player)Read(At("STC"),"P")).Id);
                    var ball=Read(sim,"_b");
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h); Set(ball,"LastTeam",side); Set(ball,"X",X(x)); Set(ball,"Y",Y(y));
                    sim.OnDecide=(_,_,_,list,pick)=>
                    {
                        if(pick==2) shots++;
                        u+=list.Where(q=>q.kind==2).Sum(q=>q.u);
                    };
                    decide.Invoke(sim,null);
                }
                values[scene]=u/samples;
                output.WriteLine(FormattableString.Invariant($"{side},{flank},{slot},{scene},{samples},{shots},{u/samples:F6}"));
            }
            double square=values["square"];
            if(square<=values["forward"] || square<=values["weak"] || square<=values["heavy"] ||
                square<=values["screen"] || Math.Abs(values["back"]-values["near"])>0.05) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Yan pas sonrası karar {errors}");
    }

    public void ArrivalCross(TextWriter output)
    {
        output.WriteLine("side,flank,slot,low,samples,meanX,meanY,within4m,biasX,biasY");
        var (home,away)=fixtures[0];
        var cross=typeof(MatchSim).GetMethod("Cross",StateFields)!;
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(int flank in new[]{-1,1})
        foreach(string slot in new[]{"WR","MCL","AMC"})
        {
            string formation=slot=="AMC"?"4-2-3-1":"4-3-3";
            var a=Team(home,Lineup.AutoPick(world,home,formation));
            var b=Team(away,Lineup.AutoPick(world,away,formation));
            bool wide=slot=="WR";
            foreach(bool low in new[]{true,false})
            {
                int count=0,near=0;
                double sx=0,sy=0,biasX=0,biasY=0;
                for(int n=0;n<128;n++)
                {
                    var sim=new MatchSim(world);
                    sim.Begin(a,b,906027+n*23);
                    Set(sim,"_tm",60d); Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    object At(string slot,bool rival=false)=>all.Single(p=>(int)Read(p,"Team")== (rival?1-side:side)
                        && (string)Read(p,"Slot")==slot);
                    double X(double x)=>side==0?x:105-x;
                    double Y(double y)=>side==0?y:68-y;
                    void Place(object p,double x,double y)
                    {
                        Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"TX",X(x)); Set(p,"TY",Y(y));
                        Set(p,"X0",X(x)); Set(p,"Y0",Y(y)); Set(p,"VX",0d); Set(p,"VY",0d);
                        Set(p,"ReqCd",70d); Set(p,"ShakeCd",70d); Set(p,"React",0d);
                    }
                    foreach(var p in all) Place(p,30,4);

                    var h=At("WL"); var r=At(slot);
                    double x=97,y=34+flank*24;
                    Place(h,x,y); Place(r,wide?93:85,wide?34-flank*9.5:34);
                    Place(At("GK",true),104,34); Place(At("DR",true),99,7);
                    Set(r,"BoxOn",true); Set(r,"TX",X(93)); Set(r,"TY",Y(34));
                    Set(r,"VX",wide?0d:(side==0?6d:-6d)); Set(r,"VY",wide?(side==0?6d:-6d)*flank:0d);
                    var ball=Read(sim,"_b");
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h); Set(ball,"LastTeam",side); Set(ball,"X",X(x)); Set(ball,"Y",Y(y));
                    cross.Invoke(sim,new object[]{h,false,false});
                    Expect((bool)Read(ball,"IsCross") && Read(ball,"Receiver")==r,"Orta adresi");
                    if((bool)Read(ball,"Lofted")==low) continue;
                    double px=X((double)Read(ball,"FX1")),py=Y((double)Read(ball,"FY1"));
                    count++; sx+=px; sy+=py;
                    double t=(double)Read(ball,"FT1")-60;
                    double dx=px-(wide?93:Math.Min(93,85+6*t));
                    double dy=py-(wide?34-flank*Math.Max(0,9.5-6*t):34);
                    biasX+=dx; biasY+=dy;
                    if(dx*dx+dy*dy<=16) near++;
                }
                output.WriteLine(FormattableString.Invariant($"{side},{flank},{slot},{low},{count},{sx/count:F3},{sy/count:F3},{near},{biasX/count:F3},{biasY/count:F3}"));
                // Kısa uçuşta koşucu henüz son hedefine ulaşamaz. Hedefi değil,
                // aynı hızla top indiğinde varacağı yeri iki eksende de denetle.
                if(count<5 || near<0.70*count || Math.Sqrt(biasX*biasX+biasY*biasY)>2*count) errors++;
            }
        }
        output.Flush();
        Expect(errors==0,$"Koşucunun arkasına gelen ortalar {errors}");
    }

    private sealed class BoxTotals
    {
        public int Entries, Visits, BackIn, OffBall, WideSource, Received, Free, Finish, Shots, Goals, Attempts;
        public double Xg, Seconds;
    }

    // Aynı test dünyasında sabit kadrolu fikstür. Saat ve mevkiler olay anında okunur.
    // EAL_TEST_CLUB=0 tüm lig, >0 seçilen kulübün iç ve dış saha maçları.
    public void BoxArrivals(TextWriter output)
    {
        var session = StartCareer();
        int focus = int.Parse(Environment.GetEnvironmentVariable("EAL_TEST_CLUB") ?? "0");
        var matches = world.Fixture.Matches
            .Where(m => focus == 0 || m.HomeClubId == focus || m.AwayClubId == focus)
            .OrderBy(m => m.Round).Select(m => session.MatchInputs(m)).ToArray();
        Expect(matches.Length > 0 && count <= 10000 / matches.Length, "Ceza sahası fikstürü");
        output.WriteLine("seed,club,side,hash,slot,entries,visits,backIn,offBall,fromWide,received,free,quickShot,boxShots,boxXg,boxGoals,allShots,seconds");
        for (int round = 0; round < count; round++)
        {
            var blocks = new string[matches.Length];
            Parallel.For(0, matches.Length, Workers, j =>
            {
                var (a,b,salt) = matches[j];
                int seed = unchecked(salt + round * 7919);
                var sim = new MatchSim(world) { KeepFrames = true };
                sim.Begin(a,b,seed);
                var ids = sim.FrameIds;
                var index = ids.Select((id,i)=>(id,i)).ToDictionary(x=>x.id,x=>x.i);
                var all = ((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                var sides = all.Select(p=>(int)Read(p,"Team")).ToArray();
                var records = all.Select(p=>(PlayerMatch)Read(p,"Rec")).ToArray();
                var ball = Read(sim,"_b");
                var slots = new Dictionary<(int side,string slot),BoxTotals>();
                var slotField = all[0].GetType().GetField("Slot",StateFields)!;
                var lastSlot = new string?[ids.Count];
                var active = new BoxTotals?[ids.Count];
                BoxTotals Totals(int i)
                {
                    string slot=(string)slotField.GetValue(all[i])!;
                    if(lastSlot[i]==slot) return active[i]!;
                    var key = (sides[i],slot);
                    if (!slots.TryGetValue(key,out var r)) slots.Add(key,r = new BoxTotals());
                    lastSlot[i]=slot;
                    return active[i]=r;
                }
                static bool Inside(int side,double x,double y) =>
                    (side==0 ? x>=88.5 && x<=105 : x<=16.5 && x>=0) && Math.Abs(y-34)<=20.16;

                // Pasın hedefi değişebilir. Topa fiilen dokunan oyuncuyu, başarılı
                // pas kaydıyla eşleştir. Çekişmeli kafa düellosu bu ölçüme girmez.
                int touch = -1;
                double touchX = 0, touchY = 0;
                sim.OnSkillSample = (id,skill,_) =>
                {
                    if (skill != "WeakFoot") return;
                    touch = index[id];
                    touchX = (double)Read(all[touch],"X");
                    touchY = (double)Read(all[touch],"Y");
                };
                var last = Enumerable.Repeat(-100d,ids.Count).ToArray();
                var fromSlot = new BoxTotals?[ids.Count];
                int start = 0;
                var shots = new List<(int i,BoxTotals slot,bool inside,bool quick)>();
                int[] seen = new int[ids.Count];
                sim.OnShotEstimate = (side,_,_,_,_,_) =>
                {
                    int i = Array.FindIndex(records, r => r.Shots > seen[index[r.PlayerId]]);
                    Expect(i>=0 && sides[i]==side,"Vuruş sahibi");
                    seen[i]++;
                    var p = all[i];
                    bool inside = Inside(side,(double)Read(p,"X"),(double)Read(p,"Y"));
                    double now = (double)Read(sim,"_tm");
                    bool quick = touch==i && Inside(side,touchX,touchY) &&
                        sim.PassLog.Skip(start).Any(p=>p.ok && p.team==side) ||
                        fromSlot[i]==Totals(i) &&
                        last[i]>=now-3 && (double)Read(p,"ReceivedAt")==last[i] && (int)Read(p,"ReceivedFrom")>=0;
                    shots.Add((i,Totals(i),inside,quick));
                    fromSlot[i]=null;
                };
                // Aynı hücumda çizgi etrafındaki küçük çıkışları ayrı koşular sayma.
                var entered = new bool[ids.Count];
                int previousSide = -1;
                while (!sim.Done)
                {
                    var prev = sim.Frames[^1];
                    // Devre ve değişikliklerde süreyi aralığın başındaki mevkiye yaz.
                    // Giren oyuncu ve diziliş değişimleri bir sonraki karede hesaba katılır.
                    for(int i=0;i<ids.Count;i++) if(Present(prev,i)) Totals(i);
                    start = sim.PassLog.Count;
                    touch = -1;
                    sim.Step();
                    var frame = sim.Frames[^1];
                    double dt = frame.T - prev.T;
                    if(dt>0) for(int i=0;i<ids.Count;i++)
                        if(Present(prev,i)) active[i]!.Seconds+=dt;
                    if (touch>=0 && Inside(sides[touch],touchX,touchY))
                    {
                        for (int k=start;k<sim.PassLog.Count;k++)
                        {
                            var pass=sim.PassLog[k];
                            if (!pass.ok || pass.team!=sides[touch]) continue;
                            var r=Totals(touch);
                            r.Received++;
                            last[touch]=frame.T;
                            fromSlot[touch]=frame.Holder==ids[touch] ? r : null;
                            bool free=true;
                            for(int i=0;i<ids.Count;i++)
                            {
                                if(sides[i]==pass.team || !Present(frame,i)) continue;
                                double dx=frame.X[i]-touchX,dy=frame.Y[i]-touchY;
                                if(dx*dx+dy*dy<9) { free=false; break; }
                            }
                            if(free) r.Free++;
                            break;
                        }
                    }
                    if (frame.Dead || prev.Dead) { previousSide=-1; continue; }
                    int team=(int)Read(ball,"LastTeam");
                    if (team!=previousSide) Array.Clear(entered);
                    previousSide=team;
                    for (int i=0;i<ids.Count;i++)
                    {
                        if (entered[i] && (Math.Abs(frame.Y[i]-34)>22.16 ||
                            (team==0 ? frame.X[i]<86.5 : frame.X[i]>18.5))) entered[i]=false;
                        if (sides[i]!=team || !Present(prev,i) || !Present(frame,i) ||
                            !Inside(team,frame.X[i],frame.Y[i]) || Inside(team,prev.X[i],prev.Y[i])) continue;
                        var r=Totals(i);
                        r.Entries++;
                        if (!entered[i]) r.Visits++; else r.BackIn++;
                        entered[i]=true;
                        if (prev.Holder!=ids[i] && frame.Holder!=ids[i]) r.OffBall++;
                        if (Math.Abs(prev.BallY-34)>14) r.WideSource++;
                    }
                }
                var report = sim.Report;
                CheckStats(report,seed);
                var events = report.Events.Where(e=>e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
                Expect(events.Length==shots.Count,"Tüm şutlar");
                for(int i=0;i<shots.Count;i++)
                {
                    var shot=shots[i]; var e=events[i];
                    Expect(ids[shot.i]==e.PlayerId,"Olay sahibi");
                    var r=shot.slot;
                    r.Attempts++;
                    if(!shot.inside || e.Chance is ChanceType.Penalty or ChanceType.FreeKick or ChanceType.Corner) continue;
                    r.Shots++; r.Xg+=e.Xg;
                    if(shot.quick) r.Finish++;
                    if(e.Type==MatchEventType.Goal) r.Goals++;
                }
                string digest=hash(report);
                blocks[j]=string.Join(Environment.NewLine,slots.Select(kv=>{
                    var (side,slot)=kv.Key; var r=kv.Value;
                    Expect(r.Free<=r.Received && r.Finish<=r.Received && r.Goals<=r.Shots,$"Ceza sahası sayımı {seed} {side} {slot} {r.Free}/{r.Received}/{r.Finish}");
                    return FormattableString.Invariant($"{seed},{(side==0?a:b).Club.Id},{side},{digest},{slot},{r.Entries},{r.Visits},{r.BackIn},{r.OffBall},{r.WideSource},{r.Received},{r.Free},{r.Finish},{r.Shots},{r.Xg:F6},{r.Goals},{r.Attempts},{r.Seconds:F2}");
                }));
            });
            foreach (var block in blocks) output.WriteLine(block);
            output.Flush();
            Console.WriteLine($"Ceza sahası {(round+1)*matches.Length}");
        }
    }
}
