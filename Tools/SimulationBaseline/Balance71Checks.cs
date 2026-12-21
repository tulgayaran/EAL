using System.Text;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // count, her hücredeki iki saha yönünün toplamıdır.
    // Maç ve şut tabloları aynı set, eşleşme, çift ve yön anahtarını taşır.
    public void Matrix71(TextWriter file,bool screen,bool stars=false)
    {
        if(count%2!=0)throw new ArgumentException("Çift sayıda maç gerekli");
        var styles=new[]{TacticStyle.ControlPossession,TacticStyle.Gegenpress,TacticStyle.WingPlay,
            TacticStyle.CounterAttack,TacticStyle.ParkTheBus};
        string[] profiles={"regular","elite","finisher","runner"};
        var clubs=world.SuperLigClubs.Where(c=>!c.IsHuman && c.PlayerIds.Count>=14).OrderBy(c=>c.Id).ToArray();
        var plans=clubs.ToDictionary(c=>c.Id,c=>Lineup.AutoPick(world,c,"4-3-3"));
        clubs=clubs.Where(c=>plans[c.Id].StarterCount==11 && plans[c.Id].PlayerAt("STC").HasValue).ToArray();
        if(clubs.Length<2)throw new InvalidDataException("Kadro yok");
        var set=stars?"stars":screen?"screen":"holdout";
        int variants=stars?profiles.Length:25;
        int first=stars?7100000:screen?7200000:7400000;
        var path=((FileStream)((StreamWriter)file).BaseStream).Name;
        using var strikes=new StreamWriter(new FileStream(path+".shots.csv",FileMode.CreateNew),Encoding.UTF8);
        file.WriteLine("set,cell,pair,side,seed,style,opponentStyle,club,opponent,score,against,xg,oppXg,shots,oppShots,corner,oppCorner,own,nonShot,atRisk,same,reply,st,seconds,stShots,stGoals,stXg,assists,teamWithBall,opponentWithBall");
        strikes.WriteLine("set,cell,pair,side,seed,team,id,st,type,style,dist,angle,nearest,mark,keeperX,keeperY,skill,pressure,open,stride,speed,aim,height,xg,q,xgot,goal,outcome");
        var options=new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount*2/3,1,18)};
        int length=count*variants;
        for(int start=0;start<length;start+=500)
        {
            int size=Math.Min(500,length-start);
            var rows=new (string game,string shots)[size];
            Parallel.For(0,size,options,k=>{
                int index=start+k,cell=index/count,n=index%count,pair=n/2,side=n%2;
                int seed=first+(stars?0:cell*5000)+pair;
                int sample=pair+(screen?0:5003);
                int a=sample%clubs.Length,b=(a+1+sample/clubs.Length%(clubs.Length-1))%clubs.Length;
                var us=Team(clubs[a],plans[clubs[a].Id]);var them=Team(clubs[b],plans[clubs[b].Id]);
                var st=us.Lineup.PlayerAt("STC")!.Value;
                us.Tactic.Style=styles[stars?pair%5:cell/5];
                them.Tactic.Style=styles[stars?pair/5%5:cell%5];
                if(stars)
                {
                    var p=us.Players.Single(v=>v.Id==st);p.Attributes=p.Attributes.Clone();
                    p.Attributes[Attr.Finishing]=p.Attributes[Attr.Composure]=cell is 1 or 2?95:60;
                    p.Attributes[Attr.OffTheBall]=p.Attributes[Attr.Anticipation]=cell is 1 or 3?95:60;
                }
                var sim=new MatchSim(world){KeepFrames=false};
                var setup=new Dictionary<int,(double angle,double nearest,bool marked,double kx,double ky,double skill,double pressure,bool open,double stride)>();
                sim.OnShotSetup=x=>{
                    double angle=Math.Abs(Math.Atan2(37.66-x.y,105-x.x)-Math.Atan2(30.34-x.y,105-x.x))*180/Math.PI;
                    setup.Add(x.id,(angle,x.nearest,x.marked,x.keeperX,x.keeperY,x.skill,x.pressure,x.open,x.stride));
                };
                var onTarget=new Queue<(double offset,double height)>();
                sim.OnTargetTrajectory=(offset,height,_,_)=>onTarget.Enqueue((Math.Abs(offset),height));
                var r=sim.Play(side==0?us:them,side==0?them:us,seed);
                CheckStats(r,seed);
                if(sim.UnreachableBalls>0)throw new InvalidDataException($"Erişilemeyen top {seed}/{side}");
                var s=r.Stats[side];var opp=r.Stats[1-side];
                var actor=r.Players.Single(p=>p.PlayerId==st);
                string label=stars?profiles[cell]:cell.ToString();
                string key=$"{set},{label},{pair},{side},{seed}";
                var goals=r.Goals.OrderBy(g=>g.At).ToArray();
                int risk=0,same=0,reply=0;
                for(int i=0;i<goals.Length;i++)
                {
                    if(goals[i].At+120>r.TotalSeconds)continue;
                    risk++;
                    if(i+1==goals.Length || goals[i+1].At-goals[i].At>120)continue;
                    if(goals[i+1].Team==goals[i].Team)same++;else reply++;
                }
                int own=goals.Count(g=>g.Type==MatchEventType.OwnGoal);
                int nonShot=goals.Count(g=>g.Type==MatchEventType.NonShotGoal);
                var sb=new StringBuilder();double stXg=0;
                foreach(var e in r.Events.Where(e=>e.Type is MatchEventType.Goal or MatchEventType.Chance))
                {
                    var m=e.Measurement!;var t=m.Intent;var x=setup[t.Id];
                    if(m.ProtectedSave || !(m.Probability is >=0 and <=1) || e.Xg!=t.Xg ||
                        m.Xgot.HasValue!=(e.Outcome==ShotOutcome.Saved || e.Type==MatchEventType.Goal))
                        throw new InvalidDataException($"Şut {key}/{t.Id}");
                    if(e.PlayerId==st)stXg+=e.Xg;
                    // Direkten yön değiştiğinde isabet için son çizgi hedefi kullanılır.
                    (double offset,double height) location=m.Xgot.HasValue ? onTarget.Dequeue() : (Math.Abs(t.AimY-34),t.AimHeight);
                    sb.AppendLine(FormattableString.Invariant($"{key},{(e.Team==side?0:1)},{e.PlayerId},{(e.PlayerId==st?1:0)},{e.Chance},{t.Style},{e.Dist:R},{x.angle:F5},{x.nearest:F4},{(x.marked?1:0)},{x.kx:F4},{x.ky:F4},{x.skill:F4},{x.pressure:F4},{(x.open?1:0)},{x.stride:F4},{t.Speed:R},{location.offset:R},{location.height:R},{e.Xg:R},{m.Probability:R},{m.Xgot:R},{(e.Type==MatchEventType.Goal?1:0)},{e.Outcome}"));
                }
                Expect(onTarget.Count==0,"İsabet kaydı");
                double seconds=actor.ExitTime(r.TotalSeconds)-actor.OnTime;
                var row=FormattableString.Invariant($"{key},{us.Tactic.Style},{them.Tactic.Style},{us.Club.Id},{them.Club.Id},{s.Goals},{opp.Goals},{s.Xg:R},{opp.Xg:R},{s.Shots},{opp.Shots},{s.Corners},{opp.Corners},{own},{nonShot},{risk},{same},{reply},{st},{seconds:F1},{actor.Shots},{actor.Goals},{stXg:R},{actor.Assists},{s.PossessionSeconds},{opp.PossessionSeconds}");
                rows[k]=(row,sb.ToString());
            });
            foreach(var item in rows){file.WriteLine(item.game);strikes.Write(item.shots);}
            file.Flush();strikes.Flush();
            Console.WriteLine($"{set} {start+size}/{length}");
        }
    }

    // Aynı oyuncu, kaleci, top, saha yönü ve rastgele dizi. Yalnız vuruş
    // becerileri değişir. Mesafe katkısının fiziksel sonuca etkisini de ayır.
    public void Paired71(TextWriter file, bool headers = false)
    {
        const string fields = "side,seed,type,level,bias,skill,xg,q,goal,outcome";
        file.WriteLine(headers ? fields+",scene,depth,lateral,keeper,drift,aim,height,speed,arrival,contactY,contactZ" : fields);
        var cfg=GameConfig.Current;double bias=cfg.MatchLongShotBias;
        var shoot=typeof(MatchSim).GetMethod("Shoot",StateFields)!;
        var (a,b)=fixtures[0];var us=Team(a);var them=Team(b);
        var sim=new MatchSim(world){KeepFrames=false};
        world.MatchSalt=world.Settings.Seed;
        try
        {
            var cases=headers ? new[]{ChanceType.Header,ChanceType.Corner}
                : new[]{ChanceType.BoxShot,ChanceType.Header,ChanceType.Penalty,ChanceType.LongShot};
            var totals = new Dictionary<(ChanceType type,bool grid), (int low,int high)>();
            for(int side=0;side<2;side++)
            foreach(var type in cases)
            foreach(bool grid in headers ? new[]{false,true} : new[]{false})
            for(int i=0;i<count;i++)
            {
                int seed=(grid ? 7900000 : 7800000)+i;
                // 3 derinlik × 3 açı × 3 kaleci konumu × 3 hareket yönü. İkinci saha yönü ayna kontrolüdür.
                double depth=grid ? 7.5+3*(i/27%3) : 10.5;
                double lateral=grid ? (i%3-1)*5 : 0;
                double keeper=grid ? (i/9%3-1)*1.2 : 0;
                double drift=grid ? 1.55*(i/3%3-1) : 0;
                double Y(double offset)=>34+(side==0 ? offset : -offset);
                double X(double x)=>side==0?x:105-x;
                double x=X(type switch{ChanceType.Penalty=>94,ChanceType.LongShot=>79,_=>105-depth});
                (double xg,double skill,double probability,ShotOutcome outcome,double aim,double speed) Sample(int level,double far)
                {
                    cfg.MatchLongShotBias=far;
                    sim.Begin(side==0?us:them,side==0?them:us,61013);
                    Set(sim,"_rng",new Random(seed));Set(sim,"_tm",1200d);
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    var players=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                    object At(int team,string slot)=>players.Single(z=>(int)Read(z,"Team")==team&&(string)Read(z,"Slot")==slot);
                    void Put(object p,double px,double y)
                    {
                        Set(p,"X",px);Set(p,"Y",y);Set(p,"TX",px);Set(p,"TY",y);Set(p,"X0",px);Set(p,"Y0",y);
                        Set(p,"VX",0d);Set(p,"VY",0d);Set(p,"Energy",95d);
                    }
                    foreach(var z in players)Put(z,52,6);
                    var h=At(side,"STC");Put(h,x,Y(lateral));
                    var gk=At(1-side,"GK");Put(gk,X(grid?103.5:104.4),Y(keeper));
                    Set(gk,"VY",side==0 ? drift : -drift);
                    if(headers && !grid && i==0 && level==60)
                    {
                        var target=typeof(MatchSim).GetMethod("HeaderTarget",StateFields|System.Reflection.BindingFlags.Static)!;
                        double Aim(double offset,double skill,double pressure)
                        {
                            Set(gk,"Y",Y(offset));
                            return (double)target.Invoke(null,new object[]{side,gk,94.5,34d,34d,skill,pressure})!;
                        }
                        double left=Aim(1,18,0),right=Aim(-1,18,0);
                        Expect(left<34 && right>34 && Math.Abs(left+right-68)<1e-8,"Kalecinin açık bıraktığı köşe");
                        Expect(Aim(1,18,1)>left && Aim(1,12,0)>left,"Baskı ve temas kalitesi");
                        Expect(Aim(0,18,0)==34,"Merkezdeki kaleci");
                    }
                    if(type==ChanceType.BoxShot)Put(At(1-side,"DCL"),X(96),37);
                    Set(h,"FaceX",side==0?1d:-1d);Set(h,"FaceY",0d);Set(h,"ReceivedAt",1196d);
                    var source=((Player)Read(h,"P")).MatchCopy();
                    var skills=((Attributes)Read(h,"A")).Clone();
                    if(headers) skills[Attr.Heading]=level;
                    else
                    {
                        foreach(var attr in new[]{Attr.PenaltyTaking,Attr.Finishing,Attr.Composure,Attr.LongShots,Attr.Technique,Attr.Heading})
                            skills[attr]=level;
                    }
                    source.Attributes=skills;Set(h,"P",source);Set(h,"A",skills);Set(h,"Comp",MatchRatings.Compute(source,skills));
                    var ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h);Set(ball,"LastTeam",side);Set(ball,"X",x);Set(ball,"Y",Y(lateral));
                    double skill=0;sim.OnShotSetup=info=>skill=info.skill;
                    shoot.Invoke(sim,new object?[]{h,type,null});
                    if(grid) ResolveTestShot(sim,n=>Set(gk,"Y",Y(keeper+drift*MatchSim.Dt*(n+1))));
                    else ResolveTestShot(sim);
                    var e=sim.Report.Events.Single(ev=>ev.Measurement!=null);var m=e.Measurement!;
                    Expect(skill>0 && !m.ProtectedSave && e.Chance==type,$"Vuruş ölçümü {type} {e.Chance} {skill}");
                    file.Write(FormattableString.Invariant($"{side},{seed},{type},{level},{far},{skill:R},{e.Xg:R},{m.Probability:R},{(e.Type==MatchEventType.Goal?1:0)},{e.Outcome}"));
                    if(headers)
                    {
                        double aim=(m.Intent.AimY-34)*(side==0?1:-1);
                        file.Write(FormattableString.Invariant($",{(grid?"grid":"fixed")},{depth},{lateral},{keeper},{drift},{aim:R},{m.Intent.AimHeight:R},{m.Intent.Speed:R},{m.Arrival:R},{m.ContactY:R},{m.ContactZ:R}"));
                    }
                    file.WriteLine();
                    return(e.Xg,skill,m.Probability,e.Outcome,m.Intent.AimY,m.Intent.Speed);
                }
                var low=Sample(60,bias);var mid=Sample(75,bias);var high=Sample(95,bias);
                Expect(low.xg==high.xg && low.xg==mid.xg && low.skill<mid.skill && mid.skill<high.skill,
                    "Aynı pozisyonda xG ve beceri "+type);
                if(headers)
                {
                    Expect(low.speed<mid.speed && mid.speed<high.speed && low.speed>0 && high.speed<20,
                        "Aynı temasta kafa vuruşu çıkış hızı");
                    totals.TryGetValue((type,grid),out var goals);
                    if(low.outcome==ShotOutcome.Goal) goals.low++;
                    if(high.outcome==ShotOutcome.Goal) goals.high++;
                    totals[(type,grid)]=goals;
                }
                if(type==ChanceType.LongShot)
                {
                    var off=Sample(95,0);
                    Expect(off.outcome==high.outcome && off.aim==high.aim,"Mesafe katsayısı fiziksel vuruşu etkiledi");
                }
            }
            // Tek atış veya küçük örneklem için skor sıralaması dayatma.
            if(headers && count>=4050)
                foreach(var item in totals)
                    Expect(item.Value.high>item.Value.low,$"Kafa vuruşu örnekleminde ters beceri etkisi {item.Key} {item.Value}");
        }
        finally {cfg.MatchLongShotBias=bias;}
    }
}

