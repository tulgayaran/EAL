using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Geçici kariyerde aynı başlangıç kadrolarıyla iç ve dış saha.
    // Bir karşılaşmanın sakatlığı veya sonucu sonraki maçın girdisine geçmez.
    public void ShotVolume(TextWriter output)
    {
        var session = StartCareer();
        int focus = int.Parse(Environment.GetEnvironmentVariable("EAL_TEST_CLUB") ?? "135");
        var games = world.Fixture.Matches.Where(m => m.HomeClubId == focus || m.AwayClubId == focus)
            .OrderBy(m => m.Round).Select(m => session.MatchInputs(m)).ToArray();
        Expect(games.Length > 0 && count <= 10000 / games.Length, "Fikstür");
        output.WriteLine(ShotAudit.Header + ",style,mentality,orders,home,clock,previousShot,source,shotU,passU,carryU,teamShots,teamGoals,teamXg");
        for (int n = 0; n < count; n++)
        {
            var blocks = new string[games.Length];
            Parallel.For(0, games.Length, Workers, i =>
            {
                var (a,b,salt) = games[i];
                int seed = unchecked(salt + n * 7919);
                var sim = new MatchSim(world);
                var trace = new ShotAudit(sim);
                var utility = new Dictionary<double,(double shot,double pass,double carry)>();
                sim.OnDecide = (_,_,_,options,chosen) =>
                {
                    if (chosen != 2) return;
                    double Best(int k) => options.Where(q => q.kind == k).Select(q => q.u).DefaultIfEmpty(0).Max();
                    utility[(double)Read(sim,"_tm")] = (Best(2),Best(0),Best(1));
                };
                var r = sim.Play(a, b, seed);
                CheckStats(r, seed);
                var shots = r.Events.Where(e => e.Type is MatchEventType.Chance or MatchEventType.Goal).ToArray();
                var lines = trace.Lines(r,n,seed,a.Club.Id,b.Club.Id,hash(r)).Split(Environment.NewLine);
                Expect(shots.Length == lines.Length, "Şut izlemesi");
                double[] prior = { -1000, -1000 };
                for (int j = 0; j < shots.Length; j++)
                {
                    var e = shots[j]; var t = (e.Team == 0 ? a : b).Tactic;
                    var stats = r.Stats[e.Team];
                    var pass = sim.Decisions.LastOrDefault(d => d.Target == e.PlayerId && d.T <= e.At && d.T > e.At - 7);
                    var u = utility.GetValueOrDefault(e.At);
                    lines[j] += FormattableString.Invariant($",{t.Style},{t.Mentality},{t.PackInstructions()},{1-e.Team},{e.At:F2},{e.At-prior[e.Team]:F2},{pass?.Kind ?? -1},{u.shot:F4},{u.pass:F4},{u.carry:F4},{stats.Shots},{stats.Goals},{stats.Xg:F6}");
                    prior[e.Team] = e.At;
                }
                blocks[i] = string.Join(Environment.NewLine,lines);
            });
            foreach (var s in blocks) output.WriteLine(s);
            output.Flush();
            Console.WriteLine($"Fikstür {n+1}/{count}, maç {(n+1)*games.Length}");
        }
    }

    public void ShotSpace(TextWriter output)
    {
        output.WriteLine("side,case,samples,shots,passes,kept,passOptions,shotUtility");
        var decide = typeof(MatchSim).GetMethod("Decide", StateFields)!;
        var a = Team(fixtures[0].A); var b = Team(fixtures[0].B);
        int errors = 0;
        foreach (int side in new[]{0,1})
        {
            double X(double x) => side == 0 ? x : 105-x;
            double Y(double y) => side == 0 ? y : 68-y;
            var stats = new Dictionary<string,(int shots, int passes, int kept, int options, double utility)>();
            foreach (string scene in new[]{"clear","blocked","support","soloist","cutLane","close","farInside","farOutside","farRecycle","farFree","farScreen","farWeak","farAsk","farAvoid","back","backSupport","facing","edgeIn","edgeOut","edgeWall","edgeNear","edgeAloneIn","edgeAloneOut","channel","channelCut","channelWall","channelLow"})
            {
                int shots = 0, passes = 0, kept = 0, options = 0;
                double utility = 0;
                bool far = scene.StartsWith("far", StringComparison.Ordinal);
                for (int n = 0; n < count; n++)
                {
                    var sim = new MatchSim(world);
                    (side == 0 ? a : b).Tactic.Set(Instruction.LongShots, scene == "farAsk" ? 1 : scene == "farAvoid" ? -1 : 0);
                    sim.Begin(a,b,262001+n);
                    Set(sim,"_tm",60d);
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    var all = ((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    object At(int team,string slot) => all.Single(q => (int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
                    void Place(object p, double x, double y)
                    {
                        Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"VX",0d); Set(p,"VY",0d);
                        Set(p,"FaceX",side == 0 ? 1d : -1d); Set(p,"FaceY",0d);
                    }
                    foreach(var p in all) Place(p,10,4);
                    bool wing = scene is "farInside" or "farOutside";
                    var h = At(side, wing ? "WL" : "STC");
                    double hx = far ? 82 : scene=="close" ? 101 : 95;
                    if(scene.StartsWith("edge",StringComparison.Ordinal))
                        hx=scene is "edgeIn" or "edgeAloneIn"?87.05:scene=="edgeNear"?88.5:86.95;
                    double hy = wing ? 44 : 34;
                    bool channel=scene.StartsWith("channel",StringComparison.Ordinal);
                    if (wing) hx = 86;
                    if (channel) { hx=93; hy=46; Place(At(1-side,"DCR"),94,39); }
                    if (scene=="channelWall") Place(At(1-side,"DCL"),94.5,44.5);
                    Place(h,hx,hy);
                    if (wing)
                    {
                        Set(h,"VY",(side==0 ? 1d : -1d) * (scene=="farInside" ? -4 : 4));
                        Set(h,"CarryM",4d);
                    }
                    if (scene=="farRecycle")
                    {
                        Place(At(1-side,"DCL"),hx+3,34);
                        Place(At(side,"MCL"),hx-10,39);
                    }
                    Place(At(1-side,"GK"),104,34);
                    if(scene is "blocked" or "support" or "soloist" or "cutLane" or "farScreen" or "edgeWall")
                        Place(At(1-side,"DCL"), hx+1.6,34);
                    if(scene is "support" or "soloist" or "cutLane") Place(At(side,"MCL"),86,38);
                    if(scene is "edgeIn" or "edgeOut" or "edgeNear") Place(At(1-side,"DCR"),93,41);
                    if(scene is "back" or "backSupport" or "facing") Place(At(1-side,"DCL"),hx+1.6,34);
                    if(scene=="backSupport") Place(At(side,"MCL"),86,38);
                    if(scene=="cutLane") Place(At(1-side,"DCR"),90.5,36);
                    var skills = ((Attributes)Read(h,"A")).Clone();
                    skills[Attr.LongShots] = scene=="farWeak" ? 25 : 90;
                    skills[Attr.Vision] = skills[Attr.Decisions] = skills[Attr.Teamwork] = 85;
                    if(channel) skills[Attr.FirstTouch]=skills[Attr.Technique]=scene=="channelLow"?20:90;
                    if(scene=="soloist") skills[Attr.Teamwork] = 15;
                    Set(h,"A",skills);
                    var comp = (double[])((double[])Read(h,"Comp")).Clone();
                    comp[(int)Comp.LongShot] = skills[Attr.LongShots]/5.0; Set(h,"Comp",comp);
                    Set(h,"ReceivedAt",58d); Set(h,"RoundCd",67d); Set(h,"NextDecision",60d);
                    if(scene=="channelCut")
                    {
                        Set(h,"ReceivedAt",59.5); Set(h,"AssistFromX",99d); Set(h,"AssistFromY",54d);
                        Set(h,"ReceivedFrom",((Player)Read(At(side,"WL"),"P")).Id);
                    }
                    if(scene is "back" or "backSupport" or "facing")
                    {
                        Set(h,"ReceivedAt",60d); Set(h,"ReceivedFrom",((Player)Read(At(side,"MCL"),"P")).Id);
                        Set(h,"AssistFromX",78d); Set(h,"AssistFromY",34d);
                        Set(h,"FaceX",(side==0?1d:-1d)*(scene=="facing"?1d:-1d)); Set(h,"FaceY",0d);
                    }
                    var ball = Read(sim,"_b");
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h); Set(ball,"LastTeam",side); Set(ball,"X",X(hx)); Set(ball,"Y",Y(hy));
                    sim.OnDecide = (_,_,_,list,pick) =>
                    {
                        if(pick==2) shots++;
                        if(pick==0) passes++;
                        if(pick is 1 or 3) kept++;
                        if(list.Any(x=>x.kind==0)) options++;
                        utility += list.Where(x=>x.kind==2).Sum(x=>x.u);
                    };
                    decide.Invoke(sim,null);
                }
                output.WriteLine(FormattableString.Invariant($"{side},{scene},{count},{shots},{passes},{kept},{options},{utility/count:F6}"));
                stats[scene]=(shots,passes,kept,options,utility/count);
            }
            if(stats["clear"].shots != count || stats["close"].shots != count ||
                stats["blocked"].kept == 0 || stats["support"].passes <= stats["cutLane"].passes ||
                stats["cutLane"].options != 0 || stats["support"].shots >= stats["blocked"].shots ||
                stats["support"].shots == 0 || stats["support"].passes <= stats["soloist"].passes) errors++;
            if(stats["channel"].utility<=stats["channelWall"].utility ||
                stats["channelCut"].shots<=stats["channel"].shots ||
                stats["channel"].utility<=stats["channelLow"].utility) errors++;
            if(stats["edgeIn"].utility<=0 || stats["edgeNear"].utility<=0 ||
                Math.Abs(stats["edgeIn"].utility-stats["edgeOut"].utility)>0.025 ||
                Math.Abs(stats["edgeAloneIn"].utility-stats["edgeAloneOut"].utility)>0.025 ||
                stats["edgeOut"].utility<=stats["edgeWall"].utility) errors++;
            if(stats["back"].shots!=0 || stats["facing"].shots<=0 ||
                stats["back"].kept!=count || stats["backSupport"].passes==0) errors++;
            if(stats["farInside"].utility <= stats["farOutside"].utility + 0.01 ||
                stats["farRecycle"].options == 0) errors++;
            if(stats["farAsk"].utility <= stats["farAvoid"].utility ||
                stats["farFree"].utility <= stats["farScreen"].utility ||
                stats["farFree"].utility <= stats["farWeak"].utility) errors++;
        }
        output.Flush();
        Expect(errors == 0, $"Şut ve destek seçimi {errors}");
    }

    // Aynı iniş noktasında serbest karşılama ve omuz omuza hava topu.
    public void ContestedCross(TextWriter output)
    {
        output.WriteLine("side,scene,samples,won,header,held,loose,towardSupport,instant,linked,recoveredAtContact,recoveredAfterMove");
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        var resolve=typeof(MatchSim).GetMethod("FlightResolve",StateFields)!;
        // Boşa düşen topun sonraki adımda alınması için kısa testlerde da yeterli örnek topla.
        int samples=Math.Max(count,128);
        int errors=0;
        int[] free=new int[2];
        for(int side=0;side<2;side++)
        foreach(string scene in new[]{"free","duel","runner","corner","clearBox","nearBox","secondBox"})
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            bool box=scene.EndsWith("Box",StringComparison.Ordinal);
            double x=box?96:92;
            int instant=0, linked=0, same=0, after=0;
            int won=0, shots=0, held=0, loose=0, toward=0;
            for(int n=0;n<samples;n++)
            {
                var sim=new MatchSim(world);
                sim.Begin(a,b,264001+n);
                Set(sim,"_tm",60d);
                Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                object At(int team,string slot)=>all.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
                void Place(object p,double x,double y)
                {
                    Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"X0",X(x)); Set(p,"Y0",Y(y));
                    Set(p,"VX",0d); Set(p,"VY",0d);
                }
                foreach(var q in all) Place(q,25,12);
                var r=At(side,"STC"); var h=At(side,"WL");
                Place(h,93,9); Place(r,x,34); Place(At(1-side,"GK"),104,34);
                if(!box && scene != "free") Place(At(1-side,"DCL"),93,34);
                if(scene=="nearBox") Place(At(1-side,"DCL"),x+1.7,34);
                if(scene == "runner") Place(At(side,"MCL"),88,30);
                var ball=Read(sim,"_b");
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Holder",null!); Set(ball,"LastTeam",side);
                Set(ball,"Receiver",scene=="secondBox"?At(side,"MCL"):r); Set(ball,"Passer",h); Set(ball,"Assist",h);
                Set(ball,"Lofted",true); Set(ball,"IsCross",true); Set(ball,"DeliveryMul",1d);
                Set(ball,"Chance",scene=="corner"?ChanceType.Corner:ChanceType.Header);
                Set(ball,"X",X(x)); Set(ball,"Y",Y(34)); Set(ball,"Z",0d);
                Set(ball,"FX0",X(93)); Set(ball,"FY0",Y(9)); Set(ball,"FX1",X(x)); Set(ball,"FY1",Y(34));
                Set(ball,"FT0",58.5); Set(ball,"FT1",60d);
                Set(sim,"_segX0",X(x)); Set(sim,"_segY0",Y(34)); Set(sim,"_segU",1d);
                Set(sim,"_flightPending",true);
                resolve.Invoke(sim,null);
                var rec=(PlayerMatch)Read(r,"Rec");
                if(!box && scene!="free" && rec.DuelsWon==0) continue;
                won++;
                // Şut ancak topun uçuşu sonuçlandığında oyuncu istatistiğine geçer.
                if(sim.CurrentShot!=null)
                {
                    ResolveTestShot(sim);
                    Expect(rec.Shots==1,"Orta sonrası vuruş kayda geçmedi");
                }
                if(rec.Shots>0) shots++;
                else if(Read(ball,"Holder")==r)
                {
                    held++;
                    if((double)Read(r,"ControlUntil")<=60) instant++;
                    if((int)Read(r,"ReceivedFrom")==((Player)Read(h,"P")).Id) linked++;
                }
                else if(Read(ball,"State").ToString()=="Loose")
                {
                    loose++;
                    if(box)
                    {
                        var pickup=typeof(MatchSim).GetMethod("TryLoosePickup",StateFields)!;
                        pickup.Invoke(sim,null);
                        if(Read(ball,"Holder")==r) same++;
                        else
                        {
                            typeof(MatchSim).GetMethod("LooseMove",StateFields)!.Invoke(sim,new object[]{0.1d});
                            pickup.Invoke(sim,null);
                            if(Read(ball,"Holder")==r) after++;
                        }
                    }
                    if(((double)Read(ball,"VY"))*(side==0?1:-1)<0) toward++;
                    Expect((int)Read(ball,"LastTeam")==side && !(bool)Read(ball,"IsShot"),"İkinci top");
                }
            }
            output.WriteLine($"{side},{scene},{samples},{won},{shots},{held},{loose},{toward},{instant},{linked},{same},{after}");
            if(box)
            {
                if(scene=="clearBox") free[side]=held;
                if(same!=0 || after==0 || instant!=0 || linked!=held || held==0 || shots==0 || scene=="nearBox" && held>=free[side]) errors++;
                continue;
            }
            if(scene=="free" ? held==0 : shots==0 || loose==0 || held!=0 || shots+loose!=won) errors++;
            if(scene=="runner" && toward*2<=loose) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Hava topu sonrası {errors}");
    }

    public void GroundContact(TextWriter output)
    {
        output.WriteLine("side,case,samples,received,defender,loose");
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        var resolve=typeof(MatchSim).GetMethod("FlightResolve",StateFields)!;
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(string scene in new[]{"clean","overhit","closer","farDef","reached","midfield"})
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            int received=0, stolen=0, loose=0;
            for(int n=0;n<count;n++)
            {
                var sim=new MatchSim(world);
                sim.Begin(a,b,264001+n);
                Set(sim,"_tm",60d);
                Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                object At(int team,string slot)=>all.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
                void Place(object p,double x,double y)
                {
                    Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"X0",X(x)); Set(p,"Y0",Y(y));
                    Set(p,"VX",0d); Set(p,"VY",0d);
                }
                foreach(var q in all) Place(q,25,12);
                var r=At(side,"STC"); var h=At(side,"WL");
                double x=scene=="midfield"?58:92;
                Place(h,x-20,34);
                Place(r,x,scene=="clean"?34.25:36.5);
                var marker=At(1-side,"DCL");
                if(scene=="closer") Place(marker,x,35.1);
                if(scene=="farDef") { Place(marker,x,31.7); Place(r,x,39); }
                if(scene=="reached") Set(r,"Y0",Y(33.5));
                Place(At(1-side,"GK"),104,34);
                var ball=Read(sim,"_b");
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Holder",null!); Set(ball,"LastTeam",side);
                Set(ball,"Receiver",r); Set(ball,"Passer",h);
                Set(ball,"Lofted",false); Set(ball,"IsCross",false);
                Set(ball,"X",X(x)); Set(ball,"Y",Y(34)); Set(ball,"Z",0d);
                Set(ball,"FX0",X(x-20)); Set(ball,"FY0",Y(34)); Set(ball,"FX1",X(x)); Set(ball,"FY1",Y(34));
                Set(ball,"FT0",58.5); Set(ball,"FT1",59.6);
                Set(sim,"_segX0",X(x)); Set(sim,"_segY0",Y(34)); Set(sim,"_segU",1d);
                Set(sim,"_flightPending",true);
                resolve.Invoke(sim,null);
                if(Read(ball,"Holder")==r) received++;
                else if(Read(ball,"Holder")==marker) stolen++;
                else if(Read(ball,"State").ToString()=="Loose") loose++;
            }
            output.WriteLine($"{side},{scene},{count},{received},{stolen},{loose}");
            if(received+stolen+loose!=count) errors++;
            if(scene is "clean" or "reached" ? received*2<=count :
                scene=="closer" ? stolen!=count : loose!=count) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Yerden pas, temas mesafesi {errors}");
    }

    public void CoverRun(TextWriter output)
    {
        output.WriteLine("side,case,samples,anticipating,sprinting,advance");
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        var resolve=typeof(MatchSim).GetMethod("Behave",StateFields)!;
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(string scene in new[]{"through","beaten","wide","cover","backpass"})
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            int active=0, tracking=0; double advance=0;
            for(int n=0;n<count;n++)
            {
                var sim=new MatchSim(world);
                sim.Begin(a,b,264001+n);
                Set(sim,"_tm",60d);
                Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                object At(int team,string slot)=>all.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
                void Place(object p,double x,double y)
                {
                    Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"X0",X(x)); Set(p,"Y0",Y(y));
                    Set(p,"VX",0d); Set(p,"VY",0d);
                }
                foreach(var q in all) Place(q,25,12);
                var r=At(side,"STC"); var h=At(side,"WL");
                Place(h,60,34);
                Place(r,82,34);
                Set(r,"VX",side==0 ? 5d : -5d);
                Place(At(1-side,"GK"),104,34);
                Place(At(1-side,"MCL"),71,34.6);
                var marker=At(1-side,"DCL");
                Place(marker,83.5,scene=="wide"?53:37.5);
                Place(At(1-side,"DCR"),84,scene=="cover"?33:46);
                Set(marker,"BeatenUntil",scene=="beaten"?62d:0d);
                var ball=Read(sim,"_b");
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Holder",null!); Set(ball,"LastTeam",side);
                Set(ball,"Receiver",r); Set(ball,"Passer",h);
                Set(ball,"Lofted",false); Set(ball,"IsCross",false);
                Set(ball,"X",X(71)); Set(ball,"Y",Y(34)); Set(ball,"Z",0d);
                Set(ball,"FX0",X(60)); Set(ball,"FY0",Y(34)); Set(ball,"FX1",X(scene=="backpass"?75:90)); Set(ball,"FY1",Y(34));
                Set(ball,"FT0",59.5); Set(ball,"FT1",60.9);
                resolve.Invoke(sim,null);
                var reads=(System.Collections.IDictionary)Read(Read(marker,"Own"),"Antic");
                if(reads.Contains(marker)) active++;
                double dx=X((double)Read(marker,"TX"))-83.5;
                advance+=dx;
                if(dx>2 && (bool)Read(marker,"Sprint")) tracking++;
            }
            output.WriteLine(FormattableString.Invariant($"{side},{scene},{count},{active},{tracking},{advance/count:F3}"));
            if(scene=="through" ? tracking!=count || active!=count : active!=0) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Koşuya pas savunması {errors}");
    }

    public void ServiceLane(TextWriter output)
    {
        output.WriteLine("side,scene,samples,central,through,wide,centreUtility,wideUtility");
        var decide = typeof(MatchSim).GetMethod("Decide", StateFields)!;
        var a = Team(fixtures[0].A); var b = Team(fixtures[0].B);
        int errors = 0;
        foreach (int side in new[]{0,1})
        {
            double X(double x) => side == 0 ? x : 105-x;
            double Y(double y) => side == 0 ? y : 68-y;
            var ratio = new Dictionary<string,(int central,int wide,double score)>();
            foreach (string scene in new[]{"free","front","marked","tight","alone"})
            {
                int central=0, wide=0, runs=0;
                double value=0, other=0;
                for (int n=0;n<count;n++)
                {
                    var sim = new MatchSim(world);
                    sim.Begin(a,b,262001+n);
                    Set(sim,"_tm",60d);
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    var all = ((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    object At(int team,string slot) => all.Single(q => (int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
                    void Place(object p, double x, double y)
                    {
                        Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"VX",0d); Set(p,"VY",0d);
                        Set(p,"FaceX",side == 0 ? 1d : -1d); Set(p,"FaceY",0d);
                    }
                    foreach(var p in all) Place(p,10,4);
                    var h=At(side,"MCL"); var r=At(side,"STC"); var outWide=At(side,"WL");
                    Place(h,72,34); Place(r,86,34);
                    Set(r,"VX",side==0?4d:-4d);
                    if(scene!="alone") Place(outWide,84,23);
                    Place(At(1-side,"GK"),104,34);
                    Place(At(1-side,"DCR"),89,47);
                    if(scene!="free")
                    {
                        var marker=At(1-side,"DCL");
                        Place(marker,scene=="front"?84:88,scene=="tight"?35.1:36.8);
                        if(scene!="front") Set(marker,"VX",side==0?5d:-5d);
                    }
                    var skills=((Attributes)Read(h,"A")).Clone();
                    skills[Attr.Vision]=skills[Attr.Decisions]=skills[Attr.Teamwork]=90; Set(h,"A",skills);
                    Set(h,"ReceivedAt",57d); Set(h,"NextDecision",60d);
                    var ball=Read(sim,"_b");
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h); Set(ball,"LastTeam",side); Set(ball,"X",X(72)); Set(ball,"Y",Y(34));
                    sim.OnDecide=(_,_,_,list,pick)=>
                    {
                        value+=list.Where(q=>q.mx==86).Sum(q=>q.u);
                        other+=list.Where(q=>q.mx==84).Sum(q=>q.u);
                    };
                    decide.Invoke(sim,null);
                    if(Read(ball,"Receiver")==r) { central++; if((bool)Read(sim,"_thru")) runs++; }
                    if(Read(ball,"Receiver")==outWide) wide++;
                }
                output.WriteLine(FormattableString.Invariant($"{side},{scene},{count},{central},{runs},{wide},{value/count:F4},{other/count:F4}"));
                ratio[scene]=(central,wide,value);
            }
            if(ratio["free"].central<=ratio["marked"].central || ratio["marked"].score<=ratio["tight"].score ||
                ratio["marked"].wide<=ratio["free"].wide || ratio["alone"].central<=ratio["marked"].central) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Boş koşucu {errors}");
    }

    public void MarkNoise(TextWriter output)
    {
        output.WriteLine("side,marking,shift,expected");
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        var resolve=typeof(MatchSim).GetMethod("Behave",StateFields)!;
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(string grade in new[]{"weak","strong"})
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            double[] target = new double[2];
            double expected=0;
            for(int n=0;n<2;n++)
            {
                var sim=new MatchSim(world);
                sim.Begin(a,b,264001);
                Set(sim,"_tm",60d);
                Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                object At(int team,string slot)=>all.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
                void Place(object p,double x,double y)
                {
                    Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"X0",X(x)); Set(p,"Y0",Y(y));
                    Set(p,"VX",0d); Set(p,"VY",0d);
                }
                foreach(var q in all) Place(q,25,12);
                var r=At(side,"STC"); var h=At(side,"WL");
                Place(h,83,9); Place(r,92,34);
                Place(At(1-side,"GK"),104,34);
                Place(At(1-side,"MCL"),82,10);
                Place(At(1-side,"DL"),81,13);
                var marker=At(1-side,"DCL");
                Place(marker,93,35);
                Set(marker,"NoiseX",(double)n); Set(marker,"NoiseY",0d); Set(marker,"React",0d);
                var skills=((Attributes)Read(marker,"A")).Clone();
                skills[Attr.Marking]=grade=="weak"?25:90;
                Set(marker,"A",skills);
                var ball=Read(sim,"_b");
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h); Set(ball,"LastTeam",side);
                Set(ball,"X",X(83)); Set(ball,"Y",Y(9));
                resolve.Invoke(sim,null);
                var team=Read(marker,"Own");
                var marks=(System.Collections.IDictionary)Read(team,"Marks");
                Expect(marks[marker]==r && (byte)Read(marker,"DbgRole")==4,"Stoperin markajı");
                double marking=(double)Read(Read(team,"D"),"Mark");
                expected=GameConfig.Current.MatchMarkSlop*(1-skills.Fm(Attr.Marking)/20.0)*(0.5+marking);
                target[n]=X((double)Read(marker,"TX"));
            }
            double error=Math.Abs(target[1]-target[0]);
            output.WriteLine(FormattableString.Invariant($"{side},{grade},{error:F6},{expected:F6}"));
            if(Math.Abs(error-expected)>0.0001) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Markaj sapması {errors}");
    }

    public void GoalSide(TextWriter output)
    {
        output.WriteLine("side,depth,markerDepth,goalSide");
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        var resolve=typeof(MatchSim).GetMethod("Behave",StateFields)!;
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(double depth in new[]{4.5, 5.5, 8.0})
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            var sim=new MatchSim(world);
            sim.Begin(a,b,264001);
            Set(sim,"_tm",60d);
            Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            object At(int team,string slot)=>all.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"X0",X(x)); Set(p,"Y0",Y(y));
                Set(p,"VX",0d); Set(p,"VY",0d);
            }
            foreach(var q in all) Place(q,25,12);
            var r=At(side,"STC"); var h=At(side,"WL");
            Place(h,103,9); Place(r,105-depth,34);
            Place(At(1-side,"GK"),104,34);
            Place(At(1-side,"MCL"),102,10);
            Place(At(1-side,"DL"),101,13);
            var marker=At(1-side,"DCL");
            Place(marker,106-depth,35);
            Set(marker,"NoiseX",0d); Set(marker,"NoiseY",0d); Set(marker,"React",0d);
            var skills=((Attributes)Read(marker,"A")).Clone();
            skills[Attr.Marking]=90;
            Set(marker,"A",skills);
            var ball=Read(sim,"_b");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
            Set(ball,"Holder",h); Set(ball,"LastTeam",side);
            Set(ball,"X",X(103)); Set(ball,"Y",Y(9));
            resolve.Invoke(sim,null);
            var team=Read(marker,"Own");
            var marks=(System.Collections.IDictionary)Read(team,"Marks");
            Expect(marks[marker]==r && (byte)Read(marker,"DbgRole")==4,"Stoperin markajı");
            double aim=105-X((double)Read(marker,"TX"));
            bool goalSide=aim<depth && aim>0;
            output.WriteLine(FormattableString.Invariant($"{side},{depth:F1},{aim:F4},{goalSide}"));
            if(!goalSide) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Altıpas markajında kale tarafı {errors}");
    }

    public void BoxPartners(TextWriter output)
    {
        output.WriteLine("side,case,rotate");
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        var resolve=typeof(MatchSim).GetMethod("BoxRotation",StateFields)!;
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(string scene in new[]{"early","open","closed","unmarked","weak","wide","crowded","reserved"})
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;

            var sim=new MatchSim(world);
            sim.Begin(a,b,264001);
            Set(sim,"_tm",60d);
            Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            object At(int team,string slot)=>all.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"X0",X(x)); Set(p,"Y0",Y(y));
                Set(p,"VX",0d); Set(p,"VY",0d);
            }
            foreach(var q in all) Place(q,25,12);
            var r=At(side,"STC"); var h=At(side,"MCL");
            bool early=scene=="early";
            Place(h,early?70:80,44); Place(r,early?78:87,34);
            var runner=At(side,"WL");
            Place(runner,early?72:81,scene=="wide"?4:24);
            Place(At(1-side,"GK"),104,34);
            if(scene!="unmarked") Place(At(1-side,"DCL"),early?78:87,36);
            if(scene=="closed") Place(At(1-side,"DCR"),91,34);
            if(scene=="crowded") Place(At(side,"MCR"),85,41);
            foreach(var p in new[]{r,runner})
            {
                var skills=((Attributes)Read(p,"A")).Clone();
                skills[Attr.Teamwork]=skills[Attr.OffTheBall]=scene=="weak"?20:88;
                Set(p,"A",skills);
            }
            var support=(System.Collections.IDictionary)Read(Read(h,"Own"),"Support");
            support.Clear();
            if(scene=="reserved") support.Add(runner,0);
            var pair=resolve.Invoke(sim,new object[]{h,Read(At(1-side,"DCR"),"Own"),support,44d,early?82d:94d})!;
            bool picked=Read(pair,"Item1")==r && Read(pair,"Item2")==runner;
            output.WriteLine($"{side},{scene},{(picked?1:0)}");
            if(picked!=(scene is "open" or "early")) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Kanat ve santrfor {errors}");
    }

    // Canlı top kaybı, pas perdesi ve koşu takibi. Her sahne iki yönde de aynı sonucu vermeli.
    private void RecoveryChecks(TextWriter output)
    {
        for (int side=0; side<2; side++)
        {
            var sim=new MatchSim(world);
            sim.Begin(Team(fixtures[0].A), Team(fixtures[0].B),271009);
            var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            object At(int team,string slot)=>all.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
            object Call(string name,params object[] args)=>typeof(MatchSim)
                .GetMethod(name,StateFields|System.Reflection.BindingFlags.Static)!.Invoke(sim,args)!;
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            void Place(object p,double x,double y,double vx=0)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"VX",side==0?vx:-vx); Set(p,"VY",0d);
            }
            void Check(bool ok,string label)=>Expect(ok,$"Geçiş {side}: {label}");
            var first=At(side,"MCL");var second=At(side,"MCR");var cb=At(side,"DCL");
            var holder=At(1-side,"MCL");var run=At(1-side,"STC");
            var team=Read(first,"Own");var ball=Read(sim,"_b");
            Set(sim,"_tm",60d);
            Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            Set(team,"LostAt",56d);Set(ball,"LastTeam",1-side);Set(ball,"Holder",holder);
            Set(ball,"IsShot",false);Set(ball,"X",X(53));Set(ball,"Y",Y(40));
            void State(string value)=>Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),value));
            State("Held");
            foreach(var p in all) Place(p,74,5);
            Place(holder,53,40);Place(run,37,32);Place(first,52,42);Place(second,46,36);
            bool Open()=> (bool)Call("RecoveringBlock",team,holder,53d);
            Check(Open(),"açık blok");
            Set(team,"LostAt",44d);Check(!Open(),"geçiş bitti");Set(team,"LostAt",56d);
            State("Dead");Check(!Open(),"duran top");State("Held");
            Set(ball,"IsShot",true);Check(!Open(),"şut");Set(ball,"IsShot",false);
            Check(!(bool)Call("RecoveringBlock",team,At(1-side,"GK"),53d),"kaleci");
            Check(!(bool)Call("InRecoveryLine",cb,53d,true) &&
                  (bool)Call("InRecoveryLine",cb,53d,false),"dönmeyen savunmacı");
            object Screen()=>Call("RecoveryScreen",first,second,holder);
            var s=Screen();
            Check(Read(s,"Item1")==run && (double)Read(s,"Item2")<53 && (double)Read(s,"Item2")>37,
                "merkez pas kanalı");
            Place(cb,46,36);Check(Read(Screen(),"Item1")==null,"dolu kanala ikinci oyuncu");
            Place(cb,45,17);Place(first,67,42);Check(Read(Screen(),"Item1")==null,"ilk pres uzakta");
            Place(first,52,42);Place(second,70,5);
            var shape=Activator.CreateInstance(typeof(MatchSim).GetNestedType("DefenceShape",
                System.Reflection.BindingFlags.NonPublic)!)!;
            Set(shape,"First",first);Set(shape,"BallX",53d);Set(shape,"BallY",40d);
            Place(second,58,37);
            object Cover()=>Call("RecoveryCover",team,holder,shape);
            Check(Read(Cover(),"Item1")==second,"boş iç koridor");
            Set(shape,"Second",second);Check(Read(Cover(),"Item1")==null,"pres görevini koru");
            Set(shape,"Second",null!);Place(cb,46,37);
            Check(Read(Cover(),"Item1")==null,"yerleşik merkez");

            Place(run,37,32,-5);Place(cb,39,34);
            double Lag()=> (double)Call("RecoveryMarkCost",cb,run,5d);
            double behind=Lag();Place(cb,33,34,-4);Check(Lag()<behind,"kale tarafındaki markajcı");
            Place(cb,39,34);
            var attrs=((Attributes)Read(cb,"A")).Clone();Set(cb,"A",attrs);
            double Target(int skill,double onside=30)
            {
                foreach(var key in new[]{Attr.Positioning,Attr.Anticipation,Attr.Decisions,Attr.Marking})attrs[key]=skill;
                object[] args={cb,run,53d,onside,35d,32d};
                Call("TrackBreakRun",args);
                return (double)args[4];
            }
            double weak=Target(20),strong=Target(90);
            Check(strong<weak && weak<35,"koşuyu önceden okuma");
            Check(Target(90,40)==35,"ofsaytta bekleyen koşucu");
            Place(run,37,32,1);Check(Target(90)==35,"kaleden uzaklaşan oyuncu");
            int pos=0;
            foreach(var p in all.Where(q=>(int)Read(q,"Team")==side && (bool)q.GetType().GetProperty("OnPitch")!.GetValue(q)!))
                Place(p,42-pos++,34);
            Check(!Open(),"yeniden kurulan blok");
            output.WriteLine(FormattableString.Invariant($"{side},recovery,1,{weak:F3},{strong:F3}"));
        }
    }



    public void ProtectMiddle(TextWriter output)
    {
        output.WriteLine("side,case,screen,x,y");
        RecoveryChecks(output);
        var a=Team(fixtures[0].A); var b=Team(fixtures[0].B);
        var resolve=typeof(MatchSim).GetMethod("BuildScreen",StateFields)!;
        int errors=0;
        for(int side=0;side<2;side++)
        foreach(string scene in new[]{"danger","closed","alone","far","outlet","marked"})
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;

            var sim=new MatchSim(world);
            sim.Begin(a,b,264001);
            Set(sim,"_tm",60d);
            Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            object At(int team,string slot)=>all.Single(q=>(int)Read(q,"Team")==team && (string)Read(q,"Slot")==slot);
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"X0",X(x)); Set(p,"Y0",Y(y));
                Set(p,"VX",0d); Set(p,"VY",0d);
            }
            foreach(var q in all) Place(q,25,12);
            var r=At(side,"STC"); var h=At(side,"MCL");
            Place(h,78,42); Place(r,91,34);
            var first=At(1-side,"MCL"); var second=At(1-side,"MCR"); var marker=At(1-side,"DCL");
            Place(first,77,44); Place(second,scene=="far"?68:84,39); Place(marker,93,34);
            Place(At(1-side,"GK"),104,34);
            if(scene=="closed") Place(At(1-side,"DCR"),85,38);
            if(scene=="outlet") Place(At(side,"WR"),84,41);
            var team=Read(second,"Own");
            var marked=Read(team,"Marked");
            marked.GetType().GetMethod("Add")!.Invoke(marked,new[]{r});
            ((System.Collections.IDictionary)Read(team,"Marks")).Add(marker,r);
            Set(r,"MarkDanger",scene=="marked"?0.08d:0.88d);
            var choice=resolve.Invoke(sim,new object[]{scene=="alone"?null!:first,second,h,27d})!;
            bool screen=Read(choice,"Item1")==r;
            double x=(double)Read(choice,"Item2"), y=(double)Read(choice,"Item3");
            output.WriteLine(FormattableString.Invariant($"{side},{scene},{(screen?1:0)},{x:F3},{y:F3}"));
            if(screen!=(scene=="danger") || screen && (x<=14 || x>=27 ||
                Math.Abs((x-14)*(-8) - (y-34)*13)>0.01)) errors++;
        }
        output.Flush();
        Expect(errors==0,$"Merkezde pas gölgesi {errors}");
    }
}
