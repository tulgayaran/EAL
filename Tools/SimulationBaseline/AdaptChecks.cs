using System.Collections;
using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Net;
using SuperLig.Core.Save;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // The same XI plays both ways, with fixed seeds. Only sample open play, on a controlled ball.

    public void AdaptChecks(TextWriter output, bool responses=false)
    {
        world.MatchSalt=world.Settings.Seed;
        if(!responses)output.WriteLine("plan,opponent,seed,side,frames,outlets,crowded,thin,highEntries,flankEntries,centralEntries,actions,relaxed,firstAction");
        var plans=new[]{"split","crowd","guard"};
        var shapes=new[]{"4-4-2","4-1-4-1","5-3-2","4-3-1-2","AI"};
        var (home,away)=fixtures[0];
        void Give(MatchTeamInput team,string slot,PlayerRole role,RoleDuty duty=RoleDuty.Support)
        {
            int i=Array.FindIndex(Lineup.Pitch,x=>x.Code==slot);
            Expect(team.Tactic.Roles.Set(i,RolePlan.Encode(role,duty)),"adapt "+slot);
        }
        MatchTeamInput Setup(string variant)
        {
            var team=Team(home);
            bool crowd=variant=="crowd",guard=variant=="guard";
            const RoleDuty attack=RoleDuty.Attack,def=RoleDuty.Defend;
            Give(team,"GK",guard?PlayerRole.Goalkeeper:PlayerRole.SweeperKeeper,def);
            Give(team,"DCR",PlayerRole.BallPlayingDefender,def);
            Give(team,"DCL",PlayerRole.CentralDefender,def);
            Give(team,"DR",guard?PlayerRole.FullBack:PlayerRole.WingBack,guard?def:attack);
            if(crowd)Give(team,"DL",PlayerRole.WingBack,attack);
            else Give(team,"DL",PlayerRole.InvertedFullBack);
            Give(team,"DMC",crowd?PlayerRole.BallWinningMidfielder:PlayerRole.Anchor,crowd?RoleDuty.Support:def);
            Give(team,"MCR",crowd?PlayerRole.Mezzala:PlayerRole.CentralMidfielder,crowd?attack:RoleDuty.Support);
            Give(team,"MCL",guard?PlayerRole.DeepLyingPlaymaker:PlayerRole.BoxToBox);
            Give(team,"WR",crowd?PlayerRole.Winger:PlayerRole.InvertedWinger,attack);
            Give(team,"WL",PlayerRole.Winger,attack);
            Give(team,"STC",guard?PlayerRole.PressingForward:PlayerRole.AdvancedForward,attack);
            return team;
        }
        MatchTeamInput Opponent(string shape)
        {
            if(shape=="AI"){var ai=Team(away);ai.Human=false;ai.AiProfile=AiProfile.Balanced;return ai;}
            var slots=Lineup.Formations.Single(x=>x.name==shape).slots;
            var basis=starters[away.Id];
            var lineup=new Lineup();
            foreach(var pair in basis.Slots)
            {
                var slot=pair.Value;
                if(Lineup.IsPitchCode(slot)&&!slots.Contains(slot))
                    slot=(shape,slot) switch
                    {
                        ("4-4-2","DMC")=>"STR",("4-4-2","STC")=>"STL",
                        ("5-3-2","DR")=>"WBR",("5-3-2","DL")=>"WBL",("5-3-2","DMC")=>"DC",
                        ("5-3-2","WR")=>"MC",("5-3-2","WL")=>"STL",("5-3-2","STC")=>"STR",
                        ("4-3-1-2","DMC")=>"MC",("4-3-1-2","WR")=>"AMC",
                        ("4-3-1-2","WL")=>"STL",("4-3-1-2","STC")=>"STR",
                        (_,"WR")=>"MR",(_,"WL")=>"ML",
                        _=>throw new InvalidDataException(shape+" "+slot)
                    };
                lineup.Slots.Add(pair.Key,slot);
            }
            Expect(slots.All(x=>lineup.PlayerAt(x)!=null),"same XI");
            return Team(away,lineup);
        }
        if(responses)
        {
            // Eşlenmiş iki maçta yalnızca rakip AI menajerin yeni önlemini devre dışı bırak.
            // İlk karar öncesindeki gözlemler aynı olmalı. Geç veya eksik gözlem kullanılmaz.
            output.WriteLine("plan,seed,side,at,from,to,lane,pairOn,pairOff,laneOn,laneOff,totalOn,totalOff");
            string[] audit=new string[count*plans.Length];
            Parallel.For(0,audit.Length,Workers,index=>
            {
                int seed=89301+index/plans.Length,side=seed%2;
                var plan=plans[index%plans.Length];
                double when=0;
                int source=0,target=0,lane=0;
                string Evidence(object q)=>$"{Read(q,"Chain")}-{Read(q,"At")}-{Id(q,"From")}-{Id(q,"To")}-{Read(q,"Lane")}";
                int Id(object q,string key)=>((Player)Read(Read(q,key),"P")).Id;
                string[] original=Array.Empty<string>();
                (int pair,int channel,int total) Observe(bool on)
                {
                    var h=Setup(plan);var a=Opponent("AI");
                    var engine=new MatchSim(world){KeepFrames=true};
                    engine.Begin(side==0?h:a,side==0?a:h,seed);
                    var def=((object[])Read(engine,"_t"))[1-side];
                    if(!on)Set(def,"ReviewAfter",double.MaxValue);
                    var seen=(IList)Read(def,"Seen");
                    bool checkedStart=false;
                    while(engine.Step())
                    {
                        engine.Frames.Clear();
                        if(!checkedStart)
                        {
                            if(on)
                            {
                                if(engine.Time>3120)return default;
                                if(engine.Report.TacticLog.Count==0||engine.Report.TacticLog.Last().At<engine.Time-MatchSim.Dt)continue;
                                object concern=Read(def,"Concern");
                                if(Read(concern,"To")==null)continue;
                                when=engine.Time;source=Id(concern,"From");target=Id(concern,"To");lane=(int)Read(concern,"Lane");
                                original=seen.Cast<object>().Select(Evidence).ToArray();
                            }
                            else if(engine.Time<when)continue;
                            else Expect(engine.Time==when&&original.SequenceEqual(seen.Cast<object>().Select(Evidence)),"same pre-decision history");
                            checkedStart=true;
                        }
                        if(engine.Time>=when+480)break;
                    }
                    Expect(checkedStart&&engine.Time>=when+480,"eight minutes complete");
                    if(!on)Expect(!engine.Report.TacticLog.Any(e=>e.Kind=="ADAPT"),"adaptation disabled");
                    var next=seen.Cast<object>().Where(q=>(double)Read(q,"At")>when).ToList();
                    var channel=next.Where(q=>(int)Read(q,"Lane")==lane).ToList();
                    return (channel.Count(q=>Id(q,"From")==source&&Id(q,"To")==target),channel.Count,next.Count);
                }
                var active=Observe(true);
                if(when==0){audit[index]=$"{plan},{seed},{side},0,0,0,0,0,0,0,0,0,0";return;}
                var idle=Observe(false);
                audit[index]=$"{plan},{seed},{side},{(int)when},{source},{target},{lane},{active.pair},{idle.pair},{active.channel},{idle.channel},{active.total},{idle.total}";
            });
            foreach(var r in audit)output.WriteLine(r);
            return;
        }
        var rows=new string[count*shapes.Length*plans.Length];
        Parallel.For(0,rows.Length,Workers,i=>
        {
            int seed=89301+i/(plans.Length*shapes.Length),side=seed%2;
            string plan=plans[i%plans.Length],shape=shapes[i/plans.Length%shapes.Length];
            var h=Setup(plan);var a=Opponent(shape);
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Begin(side==0?h:a,side==0?a:h,seed);
            var ids=sim.FrameIds.ToList();
            int[] XI(MatchTeamInput v)=>v.Lineup.Slots.Where(x=>Lineup.IsPitchCode(x.Value)&&x.Value!="GK")
                .Select(x=>ids.IndexOf(x.Key)).ToArray();
            var ours=XI(h);var theirs=XI(a);
            int frames=0,open=0,crowded=0,thin=0,wide=0,central=0;
            bool entered=false;
            while(sim.Step())
            {
                if(sim.Frames.Count==0)continue;
                var f=sim.Frames.Last();sim.Frames.Clear();
                if(f.T>3600||ours.Any(j=>f.X[j]<0)||theirs.Any(j=>f.X[j]<0))break;
                if(f.Dead){entered=false;continue;}
                if(f.Holder<0)continue;
                if(!h.Lineup.Slots.ContainsKey(f.Holder)){entered=false;continue;}
                double X(int j)=>side==0?f.X[j]:105-f.X[j];
                double bx=side==0?f.BallX:105-f.BallX;
                if(!entered&&bx>=70){entered=true;if(Math.Abs(f.BallY-34)>14)wide++;else central++;}
                if(bx<45||bx>85)continue;
                frames++;
                int behind=0;bool clash=false;
                foreach(int j in ours)
                {
                    if(X(j)<bx-4&&Math.Abs(f.Y[j]-34)<22)behind++;
                    if(ids[j]==f.Holder)continue;
                    foreach(int k in ours)
                        if(k>j&&ids[k]!=f.Holder&&Math.Pow(X(j)-X(k),2)+Math.Pow(f.Y[j]-f.Y[k],2)<16)clash=true;
                    double dx=X(j)-bx,dy=f.Y[j]-f.BallY,sq=dx*dx+dy*dy;
                    if(sq<16||sq>484)continue;
                    bool free=true;
                    foreach(int k in theirs)
                    {
                        double u=X(k)-bx,v=f.Y[k]-f.BallY,r=Math.Clamp((u*dx+v*dy)/sq,0,1);
                        if(Math.Pow(u-r*dx,2)+Math.Pow(v-r*dy,2)<2.25){free=false;break;}
                    }
                    if(free)open++;
                }
                if(clash)crowded++;
                if(behind<3)thin++;
            }
            var log=sim.Report.TacticLog.Where(x=>x.Kind=="ADAPT").ToArray();
            Expect(log.All(x=>shape=="AI"&&x.Team!=side&&x.At>=0),"human control");
            var actions=log.Where(x=>!x.Text.StartsWith("Release")).ToArray();
            rows[i]=$"{plan},{shape},{seed},{side},{frames},{open},{crowded},{thin},{wide+central},{wide},{central},{actions.Length},{log.Length-actions.Length},{(int)(actions.FirstOrDefault()?.At??-1)}";
        });
        foreach(var row in rows)output.WriteLine(row);
        output.Flush();
        for(int side=0;side<2;side++)
        {
            double X(double x)=>side==0?x:105-x;
            double Y(double y)=>side==0?y:68-y;
            var sim=new MatchSim(world);
            object[] men=Array.Empty<object>();
            object own=null!,opp=null!,ball=null!,plan=null!;
            object At(string code,bool rival=false)=>men.Single(q=>(int)Read(q,"Team")== (rival?1-side:side)&&(string)Read(q,"Slot")==code);
            object Call(string name,params object[] args)=>typeof(MatchSim).GetMethod(name,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Place(object q,double x,double y)
            {
                foreach(var k in new[]{"X","X0","TX"})Set(q,k,X(x));
                foreach(var k in new[]{"Y","Y0","TY"})Set(q,k,Y(y));
                foreach(var k in new[]{"NoiseX","NoiseY","VX","VY","SVX","SVY","FaceY"})Set(q,k,0.0);
                Set(q,"Energy",95.0);Set(q,"BeatenUntil",-100.0);
            }
            void Start(string name)
            {
                var input=Setup(name);var other=Team(away);
                sim.Begin(side==0?input:other,side==0?other:input,19597);
                Set(sim,"_tm",50.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var teams=(object[])Read(sim,"_t");own=teams[side];opp=teams[1-side];plan=Read(own,"D");
                men=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in men)Place(q,(int)Read(q,"Team")==side?15:100,6);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"LastTeam",side);Set(plan,"Forward",0.68);
                Place(At("DCR"),47,43);Place(At("DCL"),46,26);Place(At("DMC"),56,34);
            }
            object Hold(string s,double x,double y)
            {
                var h=At(s);Place(h,x,y);Set(ball,"Holder",h);Set(ball,"X",X(x));Set(ball,"Y",Y(y));return h;
            }
            Start("split");Hold("MCR",58,45);
            Expect(At("DR")!=At("DL")&&(double)Read(plan,"Forward")>0,"base fixture");
            Call("Behave");
            foreach(var q in men)Expect(double.IsFinite((double)Read(q,"TX")+(double)Read(q,"TY")),"finite");
            foreach(var role in Enum.GetValues<PlayerRole>())
                Expect((Call("LinkOf",role).ToString()=="None")==(role==PlayerRole.Default),"link coverage "+role);
            (double x,double y) Link(string slot,object h,double bx,double by,double x,double y,double max=88)=>
                ((double,double))Call("LinkPosition",At(slot),h,opp,bx,by,x,y,max);
            Start("split");
            var keeper=Hold("GK",8,34);
            var cb=Link("DCR",keeper,8,34,17,44);
            Expect(cb.x>17&&cb.y>44&&Link("DCL",keeper,8,34,17,24).y<24,"split to play out");
            var distributor=Hold("DCR",35,43);
            Expect(Link("DMC",distributor,35,43,49,40).y<40,"pivot offers diagonal");
            var inside=Hold("WR",61,48);
            Expect(Link("STC",inside,61,48,78,35)==(78,35),"no unrelated forward pull");
            var cm=Hold("MCR",60,42);
            var run=Link("STC",cm,60,42,68,34,71);
            Expect(run.x>68&&run.x<=71&&run.y<34,"run into channel");
            Place(At("DL",true),run.x,run.y);
            Expect(Link("STC",cm,60,42,68,34,71)==(68,34),"occupied by opponent");
            Start("crowd");var outside=Hold("WR",63,59);
            var mez=Link("MCR",outside,63,59,64,43);
            Expect(mez.x>64&&mez.y>43,"wide triangle");

            Start("crowd");
            var pivot=Hold("DMC",52,34);var back=At("DR");var wing=At("WR");
            Place(back,59,59);Place(wing,64,60);
            (double x,double y) Separate(object q,double x,double y)=>
                ((double,double))Call("SeparateJobs",q,pivot,opp,52.0,x,y,78.0);
            var tuck=Separate(back,64,60);
            Expect(tuck.y<58&&tuck.x<64&&tuck.x>60,"wide overload underlap");
            Expect(Separate(wing,59,59)==(59,59),"priority to wide forward");
            Place(At("DCL",true),tuck.x,tuck.y);
            Expect(Separate(back,64,60)==(64,60),"blocked inside alternative");
            Place(At("DCL",true),96,9);
            Expect(Separate(back,42,60)==(42,60),"separated roles leave space");
            var roster=(MatchTeamInput)Read(own,"In");
            Give(roster,"DR",PlayerRole.FullBack);
            Expect(Separate(back,64,60).x<tuck.x,"support offers a deeper angle");
            Expect((bool)Call("SpareDefender",back,opp,65.0),"spare defender");
            Place(At("STC",true),53,38);Place(At("WL",true),51,28);Place(At("WR",true),50,44);
            Expect(!(bool)Call("SpareDefender",back,opp,65.0),"three high opponents");

            Start("guard");
            var press=At("STC");Place(press,70,34);
            var teamPlan=(MatchTeamInput)Read(own,"In");
            void Apply(TacticStyle style,Mentality mentality,Instruction inst=Instruction.Width,int v=0)
            {
                var tac=teamPlan.Tactic; tac.Style=style;tac.Mentality=mentality;
                Array.Clear(tac.Instr);tac.Set(inst,v);Set(own,"D",MatchRatings.DialsOf(tac));
            }
            (double x,double y) Offset(string slot)=>((double,double))Call("PlannedOffset",At(slot),true,72.0);
            double Commit()=>(double)Call("PressCommitment",press);
            Apply(TacticStyle.ParkTheBus,Mentality.Defensive);
            double cautious=Commit(),shortRun=Offset("WL").x;
            Apply(TacticStyle.Gegenpress,Mentality.Attacking);
            double isolated=Commit();
            Place(At("MCR"),64,39);
            Expect(Commit()>isolated&&isolated>cautious&&Offset("WL").x>shortRun,"pressure support and block");
            Apply(TacticStyle.WingPlay,Mentality.Balanced,Instruction.Width,2);
            double broad=Offset("WL").y;
            Apply(TacticStyle.WingPlay,Mentality.Balanced,Instruction.Width,-2);
            Expect(broad<Offset("WL").y&&Offset("WL").y<0,"narrower winger keeps role");
            var gk=Hold("GK",8,34);
            Apply(TacticStyle.ControlPossession,Mentality.Balanced,Instruction.Directness,-2);
            double spread=Link("DCR",gk,8,34,17,44).y;
            Apply(TacticStyle.ControlPossession,Mentality.Balanced,Instruction.Directness,2);
            Expect(spread>Link("DCR",gk,8,34,17,44).y,"short build vs direct");
            var sample=At("MCR");
            int combinations=0;
            foreach(var style in Enum.GetValues<TacticStyle>())
            foreach(var ment in Enum.GetValues<Mentality>())
            foreach(int level in new[]{-2,0,2})
            {
                Apply(style,ment,Instruction.Width,level);
                for(int j=0;j<Lineup.Pitch.Length;j++)
                {
                    var pos=Lineup.Pitch[j];
                    Set(sample,"Slot",pos.Code);Set(sample,"Row",(int)pos.Row);Set(sample,"Col",(int)pos.Col);
                    foreach(int job in RolePlan.Choices(j).Skip(1))
                    {
                        Expect(teamPlan.Tactic.Roles.Set(j,job),"legal duty");
                        var v=((double,double))Call("PlannedOffset",sample,true,72.0);
                        var w=((double,double))Call("PlannedOffset",sample,false,42.0);
                        Expect(Math.Abs(v.Item1)<18&&Math.Abs(v.Item2)<14&&Math.Abs(w.Item1)<13&&Math.Abs(w.Item2)<13,"bounded role effects");
                        combinations++;
                    }
                }
            }
            Expect(combinations==173*75,"style, mentality, width matrix");

            Start("split");
            var coach=(MatchTeamInput)Read(opp,"In");
            var supply=Hold("MCR",64,47);var receive=At("WR");Place(receive,82,54);
            var evidence=(IList)Read(opp,"Seen");
            void Seen(int chain,double time)
            {
                Set(sim,"_chainNo",chain);Set(sim,"_tm",time);
                Call("ObserveConnection",supply,receive,X(64),Y(47));
            }
            void Review(double time,bool dead=true,int margin=0)
            {
                Set(sim,"_tm",time);Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),dead?"Dead":"Held"));
                Call("ReviewConnections",opp,margin);
            }
            bool Active()=>Read(Read(opp,"Concern"),"To")==receive;
            Seen(1,60);Seen(2,100);Review(120);
            Expect(!Active()&&evidence.Count==0,"human manager left alone");
            coach.Human=false;
            Seen(3,150);Seen(3,151);Review(160);
            Expect(!Active()&&evidence.Count==1,"one attack insufficient");
            Seen(4,230);Review(240,false);
            Expect(!Active(),"wait for stoppage");
            Review(245);
            Expect(Active()&&sim.Report.TacticLog.Count(x=>x.Kind=="ADAPT")==1,"manager reacts once");
            Expect((double)Call("ConnectionPriority",opp,supply,receive)>3,"mark this passing partner");
            var marker=At("DCL",true);Place(marker,77,49);
            var args=new object[]{marker,supply,41.0,31.0,23.0};
            Expect((bool)Call("ScreenConnection",args)&&(double)args[4]<23,"cover observed channel");
            Place(receive,82,13);
            Expect((double)Call("ConnectionPriority",opp,supply,receive)==0,"no marking bonus after switch");
            Place(receive,82,54);receive.GetType().GetProperty("OnPitch",StateFields)!.SetValue(receive,false);
            Expect((double)Call("ConnectionPriority",opp,supply,receive)==0,"substitution");
            receive.GetType().GetProperty("OnPitch",StateFields)!.SetValue(receive,true);
            Review(340);Expect(Active()&&sim.Report.TacticLog.Count(x=>x.Kind=="ADAPT")==1,"no churn");
            Review(800);Expect(!Active(),"release stale threat");
            evidence.Clear();Place(receive,72,34);
            Seen(6,900);Seen(7,970);
            coach.AiProfile=AiProfile.Bold;Review(990);
            Expect(!Active(),"bold coach waits");
            coach.AiProfile=AiProfile.Cautious;Review(995);
            Expect(Active(),"cautious coach covers earlier");
            Start("split");
            Expect(((IList)Read(opp,"Seen")).Count==0&&Read(Read(opp,"Concern"),"To")==null,"fresh match");

            var pass=Hold("MCR",52,32);
            Place(At("STC",true),62,32);
            Expect((bool)Call("ClosesOutlet",At("WR"),pass,opp,68.0,44.0,68.0,32.0),"preserve pass angle");
            Expect(!(bool)Call("ClosesOutlet",At("WR"),pass,opp,68.0,32.0,68.0,44.0),"allow opening");
            // Tüm farklı mevkilerdeki yasal rol ve görev çiftleri için sonlu hedef ve ofsayt denetimi.
            Start("split");
            var sheet=(MatchTeamInput)Read(own,"In");
            var actor=At("MCR");var partner=At("MCL");
            var coverage=new HashSet<(PlayerRole,PlayerRole)>();
            void Slot(object q,PitchSlot s)
            {
                Set(q,"Slot",s.Code);Set(q,"Row",s.Row);Set(q,"Col",s.Col);Set(q,"HY",34.0+11*(s.Col-2));
                q.GetType().GetProperty("Gk",StateFields)!.SetValue(q,s.IsGk);
            }
            int pairs=0,moves=0;
            for(int i=0;i<Lineup.Pitch.Length;i++)
            {
                var pos=Lineup.Pitch[i];if(pos.IsGk)continue;
                Slot(actor,pos);
                foreach(int code in RolePlan.Choices(i).Skip(1))
                {
                    sheet.Tactic.Roles.Set(i,code);
                    for(int j=0;j<Lineup.Pitch.Length;j++)
                    {
                        if(i==j) continue;
                        var otherPos=Lineup.Pitch[j];Slot(partner,otherPos);
                        double fx=otherPos.IsGk?9:otherPos.Row>=3?37:60,fy=34+10*(otherPos.Col-2);
                        Place(partner,fx,fy);Set(ball,"Holder",partner);Set(ball,"X",X(fx));Set(ball,"Y",Y(fy));
                        double x=fx+8,y=34+8*(pos.Col-2);
                        Place(actor,x,y);
                        foreach(int mate in RolePlan.Choices(j).Skip(1))
                        {
                            sheet.Tactic.Roles.Set(j,mate);
                            var point=((double,double))Call("LinkPosition",actor,partner,opp,fx,fy,x,y,78.0);
                            Expect(point.Item1 is >=0 and <=78&&point.Item2 is >=1 and <=67,"legal pair bounds");
                            if(point!=(x,y))moves++;
                            coverage.Add((RolePlan.Role(code),RolePlan.Role(mate)));
                            pairs++;
                        }
                    }
                }
            }
            Expect(coverage.Count==27*29&&moves>0,"all role combinations with an outfield runner");
            Console.WriteLine($"Link matrix side {side}, legal assignments {pairs}, role pairs {coverage.Count}, adjusted {moves}");

        }
    }
}
