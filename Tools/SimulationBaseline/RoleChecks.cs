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
    public void RolePairs(TextWriter output)
    {
        var clubs=world.SuperLigClubs.Where(c=>!c.IsHuman&&c.PlayerIds.Count>=14).OrderBy(c=>c.Id).ToArray();
        output.WriteLine("style,seed,home,id,shape,covers,stoppers,makers,deep,holding,aggressiveBacks,roles");
        for (int round=0;round<count;round++)
        {
            world.Calendar.Season=round+1;
            int seed=170001+round*clubs.Length*(clubs.Length-1);
            foreach(var a in clubs)
            foreach(var b in clubs)
            {
                if(a==b)continue;
                foreach(bool home in new[]{true,false})
                {
                    var c=home?a:b;
                    var t=new Tactic();
                    AiTactics.Prepare(world,c,home?b:a,t,new AiTactics.Context{Date=world.Settings.FirstMatchDay,Home=home});
                    var slots=t.Roles.Selected().ToArray();
                    PlayerRole Role(int i)=>RolePlan.Role(t.Roles[i]);
                    RoleDuty Task(int i)=>RolePlan.Duty(t.Roles[i]);
                    var covers=slots.Count(i=>Role(i)==PlayerRole.Cover);
                    Expect(covers<=1,"AI duplicate cover");
                    var stoppers=slots.Count(i=>Role(i)==PlayerRole.Stopper);
                    var makers=slots.Count(i=>Role(i) is PlayerRole.DeepLyingPlaymaker or PlayerRole.AdvancedPlaymaker or PlayerRole.WidePlaymaker);
                    var deep=slots.Count(i=>Role(i)==PlayerRole.DeepLyingPlaymaker);
                    var holding=slots.Count(i=>Lineup.Pitch[i].Row is 2 or 3&&Lineup.Pitch[i].Col is >0 and <4&&Task(i)==RoleDuty.Defend);
                    var backs=slots.Count(i=>Lineup.Pitch[i].Row>=3&&Task(i)==RoleDuty.Attack);
                    var codes=string.Join("|",slots.Select(i=>Lineup.Pitch[i].Code+"-"+Role(i)+"-"+Task(i)));
                    output.WriteLine($"{t.Style},{seed},{home},{c.Id},{t.Lineup.FormationName},{covers},{stoppers},{makers},{deep},{holding},{backs},{codes}");
                }
                seed++;
            }
        }

    }

    public void RolesFourteen(TextWriter output)
    {
        output.WriteLine("scene,seed,case,a,b,c,d");
        void Log(string scene,int seed,string row,double a,double b,double c=0,double d=0)
        {
            Expect(double.IsFinite(a+b+c+d),scene);
            output.WriteLine(FormattableString.Invariant($"{scene},{seed},{row},{a:F9},{b:F9},{c:F9},{d:F9}"));
        }
        bool Near(double a,double b)=>Math.Abs(a-b)<1e-9;
        world.MatchSalt=world.Settings.Seed;
        var (home,away)=fixtures[0];
        int Index(string s)=>Array.FindIndex(Lineup.Pitch,p=>p.Code==s);
        int Job(PlayerRole r, RoleDuty d=RoleDuty.Support)=>RolePlan.Encode(r,d);
        var choices=new HashSet<PlayerRole>();
        int combos=0;
        foreach(var pos in Lineup.Pitch)
        foreach(var value in RolePlan.Choices(Index(pos.Code)).Skip(1))
        {
            var plan=new RolePlan();
            Expect(plan.Set(Index(pos.Code),value)&&plan.At(pos.Code)==value,"job selection");
            choices.Add(RolePlan.Role(value));combos++;
        }
        Expect(choices.Count==29,"catalogue");
        int right=Index("DR"),wing=Job(PlayerRole.WingBack,RoleDuty.Attack);
        var original=world.GetHumanClub(0);
        if(original!=null){original.IsHuman=false;original.Seat=-1;}
        home.IsHuman=true;home.Seat=0;home.Tactic.Lineup=starters[home.Id];
        var session=new GameSession(world,occupiedSeats:1);
        bool Choose(int idx,int code,int tab=0)
        {
            var cmd=new TacticCommand{Seat=0,Slot=tab,Op=TacticOp.SetRole,Instr=idx,Level=code};
            return session.Execute(CommandCodec.Decode(CommandCodec.Encode(cmd))).Ok;
        }
        var baseHash=session.StateHashParts()[4];
        Expect(!Choose(-1,wing)&&!Choose(right,wing,99)&&!Choose(right,int.MaxValue)&&!Choose(right,-1)
            &&!Choose(Index("GK"),wing)&&!Choose(Index("STC"),Job(PlayerRole.Poacher)),"bad role request");
        Expect(session.StateHashParts()[4]==baseHash&&Choose(right,wing)&&session.StateHashParts()[4]!=baseHash,"hash");
        var a=Team(home);var b=Team(away);
        a.Tactic.Roles=home.Tactics[0].Roles.Copy();
        Expect(Choose(right,0)&&session.StateHashParts()[4]==baseHash,"clear");
        Expect(Choose(right,wing,1)&&home.Tactics[0].Roles.At("DR")==0,"independent preset");
        a.Presets=home.Tactics;
        var engine=new MatchSim(world);
        engine.Begin(a,b,114);
        var ts=((Array)Read(engine,"_t")).GetValue(0)!;
        Tactic Current()=>((MatchTeamInput)Read(ts,"In")).Tactic;
        engine.ApplyTactic(0,TacticStyle.WingPlay,Mentality.Attacking);
        Expect(Current().Roles.At("DR")==wing&&engine.ApplyPreset(0,0)&&Current().Roles.At("DR")==0
            &&engine.ApplyPreset(0,1)&&Current().Roles.At("DR")==wing,"preset");
        Log("roles",0,"selection",choices.Count,combos,6,Lineup.Pitch.Length);
        int rbId=home.Lineup.PlayerAt("DR")!.Value,lbId=home.Lineup.PlayerAt("DL")!.Value;
        int cbId=home.Lineup.PlayerAt("DCR")!.Value;
        var rbPlayer=world.GetPlayer(rbId);var lbPlayer=world.GetPlayer(lbId);var cbPlayer=world.GetPlayer(cbId);
        var leftInjury=lbPlayer.Injury;var rightInjury=rbPlayer.Injury;var cbInjury=cbPlayer.Injury;
        int day=Enumerable.Range(10,23).First(d=>!session.IsMatchDay(home.Id,d));
        home.ActiveTactic=0;
        rbPlayer.Injury=null;rbPlayer.RestUntilDay=-1;lbPlayer.RestUntilDay=day+1;
        cbPlayer.Injury=new Injury{Start=world.Settings.SeasonStart,TotalDays=60,Severity=InjurySeverity.Light};
        int central=Job(PlayerRole.Cover,RoleDuty.Defend);
        Expect(Choose(right,wing)&&Choose(Index("DL"),wing)&&Choose(Index("DCR"),central),"training selection");
        home.Training.Set(day,TrainingSession.Tactical,TrainingSession.MatchPractice);
        typeof(GameSession).GetMethod("DailyCondition",StateFields)!.Invoke(session,new object[]{day,world.Settings.SeasonStart.AddDays(day).DayOfWeek});
        int trained=home.Familiarity.Practice(rbId,wing);
        Expect(trained==10&&home.Familiarity.Practice(lbId,wing)==0&&home.Familiarity.Practice(cbId,central)==0&&
            home.Familiarity.Practice(rbId,Job(PlayerRole.FullBack))==0,"training, rest, injury, different job");
        rbPlayer.Injury=rightInjury;lbPlayer.Injury=leftInjury;cbPlayer.Injury=cbInjury;
        var frozen=Team(home);frozen.FreezePractice(home.Familiarity);
        frozen.Tactic.Roles=home.Tactic.Roles.Copy();
        Expect(Choose(right,0),"reset before save");
        var bytes=SaveGame.ToBytes(session,0);
        var reload=SaveGame.FromBytes(bytes,out _).World.GetClub(home.Id);
        Expect(reload.Tactics[1].Roles.At("DR")==wing&&reload.Tactics[0].Roles.At("DR")==0,"role save");
        Expect(reload.Familiarity.Practice(rbId,wing)==trained,"training reload");
        var drill=typeof(TacticFamiliarity).GetMethod("Rehearse",StateFields)!;
        drill.Invoke(home.Familiarity,new object[]{rbId,wing,120});
        Expect(home.Familiarity.Practice(rbId,wing)==100,"practice ceiling");
        double Effect(MatchTeamInput side)
        {
            var sim=new MatchSim(world);sim.Begin(side,Team(away),717);
            var actor=((IEnumerable)Read(sim,"_all")).Cast<object>().Single(q=>((Player)Read(q,"P")).Id==rbId);
            return (double)typeof(MatchSim).GetMethod("RoleWeight",StateFields|BindingFlags.Static)!.Invoke(sim,new[]{actor})!;
        }
        double few=Effect(frozen);
        frozen.FreezePractice(home.Familiarity);
        double many=Effect(frozen);
        Expect(many>few&&many<1.15*few,"frozen practice");
        Log("training",day,"practice",trained,reload.Familiarity.Practice(rbId,wing),few,many);
        Log("save",0,"new",wing,reload.Tactics[1].Roles.At("DR"));
        var legacy=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../legacy/v153.test"));
        if(File.Exists(legacy))
        {
            var old=SaveGame.FromBytes(File.ReadAllBytes(legacy),out _).World;
            Expect(old.SuperLigClubs.All(c=>c.Tactics.All(x=>!x.Roles.Selected().Any())),"legacy");
            Log("save",0,"legacy",153,old.SuperLigClubs.Count());
        }
        object Invoke(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(engine,args)!;
        var players=((IEnumerable)Read(engine,"_all")).Cast<object>().ToList();
        object At(string slot,int team=0)=>players.Single(p=>(int)Read(p,"Team")==team&&(string)Read(p,"Slot")==slot);
        (double x,double y) Offset(object p,bool own=true,double ball=70) => ((double,double))Invoke("RoleOffset",p,own,ball);
        double Pick(object p,int kind,object? defender=null)=> (double)Invoke("RoleChoice",p,kind,null!,false,defender!);
        void Assign(string slot,PlayerRole role,RoleDuty duty=RoleDuty.Support) =>
            Expect(Current().Roles.Set(Index(slot),Job(role,duty)),slot+" "+role);
        var pivot=At("MCL"); var finisher=At("STC"); var back=At("DR"); var goalie=At("GK");
        var sample=((Player)Read(pivot,"P")).MatchCopy();
        var dlp=Job(PlayerRole.DeepLyingPlaymaker);
        foreach(var key in new[]{Attr.Passing,Attr.Vision,Attr.Composure,Attr.Teamwork})sample.Attributes[key]=5;
        Expect(Near(RolePlan.Fit(sample,dlp),1),"fit floor");
        foreach(var key in new[]{Attr.Passing,Attr.Vision,Attr.Composure,Attr.Teamwork})sample.Attributes[key]=99;
        Expect(Near(RolePlan.Fit(sample,dlp),20)&&RolePlan.Fit(sample,Job(PlayerRole.BallWinningMidfielder))<20,"fit ceiling");
        foreach(var pos in Lineup.Pitch)
        {
            string slot=pos.Code;
            var p=pos.IsGk?goalie:pivot;
            string oldSlot=(string)Read(p,"Slot");Set(p,"Slot",slot);
            foreach(var v in RolePlan.Choices(Index(slot)).Skip(1))
            {
                Expect(Current().Roles.Set(Index(slot),v),"assignment");
                var off=Offset(p);var pres=(double)Invoke("PressPriority",p);
                Log("job",v,slot,off.x,off.y,pres,Pick(p,5));
                for(int kind=0;kind<=5;kind++)Expect(Pick(p,kind) is >=0.60 and <=1.5,"decision limits");
            }
            Set(p,"Slot",oldSlot);Current().Roles.Set(Index(slot),0);
        }
        Assign("MCL",PlayerRole.DeepLyingPlaymaker);
        double deep=Offset(pivot,true,25).x,pass=Pick(pivot,5);
        Assign("MCL",PlayerRole.BoxToBox);
        double box=Offset(pivot).x,retreat=Offset(pivot,false,20).x,press=(double)Invoke("PressPriority",pivot);
        Assign("MCL",PlayerRole.BallWinningMidfielder);
        double win=(double)Invoke("PressPriority",pivot);
        Expect(deep< -3&&pass>Pick(pivot,5)&&box>3&&retreat<0&&win>press,"midfield jobs");
        Log("midfield",1,"behaviour",deep,box,retreat,win-press);
        Assign("STC",PlayerRole.FalseNine);
        double drop=Offset(finisher).x,link=Pick(finisher,0);
        Assign("STC",PlayerRole.Poacher,RoleDuty.Attack);
        double high=Offset(finisher).x;
        Expect(high>drop+5&&link>Pick(finisher,0),"forward");
        Assign("STC",PlayerRole.PressingForward);
        Expect((double)Invoke("PressPriority",finisher)>0.4,"pressing forward");
        Assign("GK",PlayerRole.Goalkeeper,RoleDuty.Defend);
        double low=(double)Invoke("KeeperRange",goalie);
        Assign("GK",PlayerRole.SweeperKeeper,RoleDuty.Attack);
        double sweep=(double)Invoke("KeeperRange",goalie);
        Expect(sweep>low+2,"sweeper");
        Log("attack",1,"depth",drop,high,low,sweep);
        var opp=At("WL",1);
        Set(back,"X",60.0);Set(back,"Y",58.0);Set(opp,"X",63.0);Set(opp,"Y",58.0);
        Set(opp,"FaceX",-1.0);Set(opp,"FaceY",0.0);
        Assign("DR",PlayerRole.FullBack,RoleDuty.Defend);
        double safe=Pick(back,1,opp);
        Assign("DR",PlayerRole.WingBack,RoleDuty.Attack);
        double face=Pick(back,1,opp);
        Set(opp,"FaceX",1.0);
        double turn=Pick(back,1,opp);
        // 86. dakika ikinci devrededir. İlk yarının uzatmasını da hesaba kat.
        Set(engine,"_period",1);
        Set(engine,"_tm",5200.0);
        engine.Report.FirstHalfSeconds=46*60;
        var report=(MatchReport)Read(engine,"_r");
        report.HomeGoals=1;report.AwayGoals=0;
        double lead=Pick(back,1,opp);
        report.AwayGoals=2;
        double chase=Pick(back,1,opp);
        Expect(face>safe&&turn>face&&chase>turn&&turn>lead,"role, posture, score, time");
        Log("risk",1,"dribble",safe,face,turn,lead);
        Log("risk",1,"score",turn,chase);

        // Keep the XI and the common positions fixed. No formation optimiser or managerial swaps.
        var baseCodes=Lineup.Formations.Single(x=>x.name=="4-4-2").slots;
        var fixedXi=Lineup.AutoPick(world,home,"4-4-2");
        var ids=baseCodes.Select(code=>fixedXi.PlayerAt(code)!.Value).ToArray();
        Lineup Fixed(string[] shape)
        {
            var lu=new Lineup();
            var free=shape.Except(baseCodes).ToList();
            for(int i=0;i<11;i++)
            {
                string code=baseCodes[i];
                if(!shape.Contains(code))
                {
                    string wish=code=="DR"?"WBR":code=="DL"?"WBL":code=="ML"?"MC":code=="MR"?"DC":"";
                    code=free.Contains(wish)?wish:free[0];free.Remove(code);
                }
                lu.Slots.Add(ids[i],code);
            }
            Expect(lu.StarterCount==11&&shape.All(s=>lu.PlayerAt(s).HasValue),"shape");
            return lu;
        }
        string[] custom={"GK","DR","DCR","DCL","DL","DMR","MCL","MC","WR","AMCL","STC"};
        foreach(var (name,shape) in Lineup.Formations.Append(("custom",custom)))
        {
            var lu=Fixed(shape);
            var sim=new MatchSim(world);sim.Begin(Team(home,lu),Team(away),201);
            var xi=((IEnumerable)Read(sim,"_all")).Cast<object>().Where(p=>(int)Read(p,"Team")==0).ToList();
            foreach(var q in xi)Expect((string)Read(q,"Slot")==lu.SlotOf(((Player)Read(q,"P")).Id),"slot "+name);
            Log("formation",0,name,xi.Count,xi.Select(q=>Read(q,"Slot")).Distinct().Count());
        }
        var plans=new[]{"defend","attack","3-5-2","5-3-2","4-3-1-2","4-4-2","custom"};
        int pairs=Math.Clamp(count/4,2,16);
        var results=new (string name,int seed,double[] stats,double[,] map)[plans.Length*pairs];
        Parallel.For(0,results.Length,Workers,n=>
        {
            string name=plans[n%plans.Length];int seed=50801+n/plans.Length;
            string[] shape=name=="custom"?custom:name is "defend" or "attack"?baseCodes:Lineup.Formations.Single(x=>x.name==name).slots;
            var lu=Fixed(shape);
            var input=Team(home,lu);
            if(name is "attack" or "defend")input.Tactic.Roles.Set(right,Job(PlayerRole.FullBack,name=="attack"?RoleDuty.Attack:RoleDuty.Defend));
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Begin(input,Team(away),seed);
            var frames=sim.FrameIds.ToList();var idx=ids.Select(id=>frames.IndexOf(id)).ToArray();
            int rb=idx[1],rcb=idx[2];
            var own=(object[])Read(sim,"_t");
            var st=new double[8];var map=new double[9,6];
            bool ahead=false;double last=0;int lastTeam=-1;double change=-100;
            while(sim.Step())
            {
                if(sim.Frames.Count==0)continue;
                var f=sim.Frames.Last();sim.Frames.Clear();
                double dt=f.T-last;last=f.T;
                if(f.T>3600||idx.Any(i=>f.X[i]<0))break;
                if(f.Dead){lastTeam=-1;ahead=false;change=-100;continue;}
                if(f.Holder<0)continue;
                bool us=lu.Slots.ContainsKey(f.Holder);
                int side=us?0:1;
                if(lastTeam>=0&&side!=lastTeam)change=f.T;
                lastTeam=side;
                double since=f.T-change;double ball=f.BallX;
                int close=idx.Skip(1).Count(i=>Math.Abs(f.Y[i]-34)<14);
                double width=idx.Skip(1).Max(i=>f.Y[i])-idx.Skip(1).Min(i=>f.Y[i]);
                bool pressing=!us&&since<4&&Read(own[0],"Press1")!=null&&!(bool)Read(own[0],"Regrouping");
                int phase=us ? since<4?3:ball<35?0:ball<70?1:2 :
                    since<1?4:since<4?pressing?5:6:ball<30?8:7;
                map[phase,0]+=dt;map[phase,1]+=dt*width;map[phase,2]+=dt*close;
                map[phase,3]+=dt*f.X[rb];map[phase,4]+=dt*idx.Skip(1).Average(i=>f.X[i]);
                map[phase,5]+=dt*idx.Skip(1).Count(i=>Math.Abs(f.Y[i]-34)>20);
                if(us)
                {
                    st[0]+=dt;st[1]+=f.X[rb]*dt;
                    bool run=ball>45&&f.BallY>40&&f.Holder!=ids[1]&&f.Y[rb]>f.BallY+1&&f.X[rb]>ball+2;
                    if(run&&!ahead)st[2]++;
                    if(run)ahead=true;
                    if(f.X[rb]<ball-2||ball<38)ahead=false;
                }
                else
                {
                    ahead=false;
                    if(since<5)
                    {
                        st[3]+=dt;
                        // No teammate within 16 m on or outside the RCB's channel, within 6 m ahead of him.
                        if(!idx.Skip(1).Any(i=>i!=rcb&&f.Y[i]>=f.Y[rcb]-2&&f.X[i]<f.X[rcb]+6&&
                            Math.Pow(f.Y[i]-f.Y[rcb],2)+Math.Pow(f.X[i]-f.X[rcb],2)<256))st[4]+=dt;
                    }
                    st[5]+=dt;st[6]+=width*dt;st[7]+=dt*close;
                }
            }
            results[n]=(name,seed,st,map);
        });
        string[] labels={"build","middle","attack","break","loss","press","retreat","block","deep"};
        foreach(var (name,seed,st,map) in results)
        {
            Log("flank",seed,name,st[1]/st[0],st[2],st[4],st[3]);
            Log("defence",seed,name,st[6]/st[5],st[7]/st[5],st[0],st[5]);
            for(int j=0;j<labels.Length;j++)
            {
                double sec=map[j,0];if(sec==0)continue;
                Log("map-"+labels[j],seed,name,sec,map[j,1]/sec,map[j,2]/sec,map[j,3]/sec);
                Log("shape-"+labels[j],seed,name,sec,map[j,4]/sec,map[j,5]/sec);
            }
        }
        double Average(string s,int metric)=>results.Where(r=>r.name==s).Average(r=>metric==1?r.stats[1]/r.stats[0]:r.stats[metric]);
        Expect(Average("attack",1)>Average("defend",1)+2,"right back depth");
        Expect(Enumerable.Range(0,9).All(j=>results.Sum(r=>r.map[j,0])>0),"all phases");

        var managerPlan=typeof(AiTactics).GetMethod("AssignRoles",StateFields|BindingFlags.Static)!;
        var ranking=typeof(AiClubs).GetMethod("RolePreference",StateFields|BindingFlags.Static)!;
        var bench=world.SuperLigClubs.Where(c=>!c.IsHuman&&c.PlayerIds.Count>16).Take(12).ToArray();
        var jobs=new HashSet<int>();
        foreach(var club in bench)
        {
            AiTactics.Prepare(world,club,home);
            var tactic=club.Tactic;
            Expect(tactic.Roles.Selected().Count()==11,"AI starters");
            var again=(RolePlan)managerPlan.Invoke(null,new object[]{world,club,tactic})!;
            Expect(tactic.Roles.Selected().All(i=>again[i]==tactic.Roles[i]),"AI repeat");
            foreach(var style in Tactic.Styles)
            {
                var testPlan=new Tactic{Lineup=tactic.Lineup,Style=style,Mentality=Mentality.Balanced};
                var plan=(RolePlan)managerPlan.Invoke(null,new object[]{world,club,testPlan})!;
                var used=plan.Selected().ToArray();
                Expect(used.Length==11&&used.All(i=>RolePlan.Accepts(i,plan[i])),"AI role validity");
                int attacks=used.Count(i=>Lineup.Pitch[i].Row>=3&&RolePlan.Duty(plan[i])==RoleDuty.Attack);
                Expect(attacks<=1,"cover");
                Expect(used.Count(i=>RolePlan.Role(plan[i])==PlayerRole.Cover)<=1,"no duplicate cover");
                var manual=new RolePlan();
                Expect(manual.Set(Index("DCR"),central)&&manual.Set(Index("DCL"),central),"manual roles remain free");
                foreach(var i in used)jobs.Add(plan[i]);
                Log("ai",club.Id,style.ToString(),used.Length,attacks,used.Count(i=>RolePlan.Role(plan[i])==PlayerRole.PressingForward),
                    used.Count(i=>RolePlan.Role(plan[i])==PlayerRole.Winger));
            }
        }
        Expect(jobs.Count>12,"AI variation");
        var buyer=bench[0];
        buyer.Tactic.Lineup=starters[home.Id];
        buyer.Tactic.Roles=new RolePlan();
        var candidate=rbPlayer.MatchCopy();candidate.Position=Position.RB;
        double Rank(Club c)=>(double)ranking.Invoke(null,new object[]{c,candidate})!;
        Expect(Rank(buyer)==0,"no target");
        buyer.Tactic.Roles.Set(right,wing);
        var priceBefore=candidate.Value;
        foreach(var key in new[]{Attr.Stamina,Attr.Pace,Attr.Crossing,Attr.OffTheBall})candidate.Attributes[key]=5;
        double poor=Rank(buyer);
        foreach(var key in new[]{Attr.Stamina,Attr.Pace,Attr.Crossing,Attr.OffTheBall})candidate.Attributes[key]=99;
        double good=Rank(buyer);
        Expect(good==1.5&&poor== -1.5&&Rank(home)==0&&candidate.Value==priceBefore,"role shortlist");
        Log("recruitment",0,"role",poor,good,Rank(home),jobs.Count);
        var keep=home.Tactic.Roles;
        var tmp=new Tactic();
        AiTactics.Prepare(world,home,away,tmp,new AiTactics.Context{Date=world.Calendar.Today});
        Expect(tmp.Roles.Selected().Count()==11&&ReferenceEquals(keep,home.Tactic.Roles),"caretaker isolation");

    }
}
