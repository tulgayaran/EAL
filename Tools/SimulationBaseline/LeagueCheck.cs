using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Bir tekrar tüm takımların birbirini iç ve dış sahada ağırladığı sabit kadrolu bir fikstür.
    // Maçlar arasında kondisyon, transferler ve puan durumu taşınmaz. Kariyer kaydı kullanılmaz.
    public void LeagueCheck(TextWriter file) => Fixtures(file,false);
    public void ComparePlans(TextWriter file)
    {
        CheckLateInstructions();
        Fixtures(file,true);
    }

    // Aynı takımla iki durum: hücum emri henüz yolda veya oyunculara ulaşmış.
    void CheckLateInstructions()
    {
        for(int side=0;side<2;side++)
        foreach(bool active in new[]{false,true})
        {
            var sim=new MatchSim(world);
            var teams=new[]{Team(fixtures[0].A),Team(fixtures[0].B)};
            teams[side].Human=false;
            teams[side].Tactic.Set(Instruction.Width,1);
            long normal=teams[side].Tactic.PackInstructions();
            sim.Begin(teams[0],teams[1],41001);
            var squad=((object[])Read(sim,"_t"))[side];
            Set(squad,"AiJit",0.0);
            Set(sim,"_period",1);
            sim.Report.FirstHalfSeconds=50*60;
            sim.Report.TotalSeconds=100*60;
            var ball=Read(sim,"_b");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Dead"));
            void Manage(int minute,int goals)
            {
                sim.Report.HomeGoals=side==0?goals:1;
                sim.Report.AwayGoals=side==1?goals:1;
                Set(sim,"_tm",(minute+5)*60.0);
                typeof(MatchSim).GetMethod("AiManage",StateFields)!.Invoke(sim,null);
                Expect(sim.PendingInstructions(1-side)==-1,"İnsan menajerin talimatı değişti");
            }
            void Settle()=>typeof(MatchSim).GetMethod("SettleInstructions",StateFields)!.Invoke(sim,new[]{squad});
            Manage(82,0);
            Expect(!(bool)Read(squad,"AiAllOut"),"45+5 yüzünden 82. dakikada erken son hücum");
            Manage(86,0);
            long chase=sim.PendingInstructions(side);
            Expect(chase>=0 && Tactic.UnpackInstructions(chase)[(int)Instruction.Tempo]==1,"Son bölüm hücumu");
            if(active)Settle();
            Manage(87,1);
            Expect(!(bool)Read(squad,"AiAllOut") && sim.PendingInstructions(side)==(active?normal:-1L),
                "Eşitlikte eski hücum paketi kaldı");
            if(active)Settle();
            Manage(88,2);
            long protect=sim.PendingInstructions(side);
            Expect(protect>=0 && Tactic.UnpackInstructions(protect)[(int)Instruction.Tempo]==-1 &&
                Tactic.UnpackInstructions(protect)[(int)Instruction.Width]==1,"Öne geçince kendi planına göre koruma");
            Manage(89,2);
            Expect(sim.PendingInstructions(side)==protect,"Kararlı skor talimatı");
            Manage(90,1);
            Expect(sim.PendingInstructions(side)==-1,"Artık geçersiz zaman geçirme emri");
        }
    }
    public void Fixtures(TextWriter file,bool compare,bool auditShots=false,bool quality=false)
    {
        if (quality) ShotQualityTrace.CheckTargets();
        double Estimate(double y,double z,double speed) =>
            MatchSim.ExpectedOnTarget(0.2,ChanceType.BoxShot,y,z,speed) ?? throw new InvalidDataException("Vuruş yok");
        double side=Estimate(3,1,20);
        if (side!=Estimate(-3,1,20) || side<=Estimate(0,1,20) || side>=Estimate(3,2,20) || side>=Estimate(3,1,28)
            || MatchSim.ExpectedOnTarget(0.2,ChanceType.BoxShot,0,-1,-1)!=null)
            throw new InvalidDataException("Hedef, yükseklik veya hız etkisi");
        var clubs=world.SuperLigClubs.Where(c=>!c.IsHuman && c.PlayerIds.Count>=14).OrderBy(c=>c.Id).ToArray();
        int perRound=clubs.Length*(clubs.Length-1);
        if (perRound<2 || count>10000/perRound+1) throw new InvalidDataException("Fikstür sayısını kontrol et");
        Console.WriteLine(string.Join(" / ",clubs.Select(c=>c.Name)));
        if(compare)file.Write("mode,");
        file.WriteLine(quality ? ShotQualityTrace.Header : auditShots ? ShotAudit.Header : "round,seed,home,away,homeStyle,awayStyle,goals,against,shots,oppShots,onTarget,oppTarget,xg,oppXg,passes,completed,fouls,yellow,red,injuries,offside,goalsByPlayer,targets,hash,shotGroups");
        int previous=world.Calendar.Season;
        try
        {
            // Yalnız bağımsız maçlar paralel. Sonuçlar fikstür sırasıyla yazılır.
            var parallel=count>8 || auditShots ? new ParallelOptions { MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,16) } : Workers;
            var plans=clubs.ToDictionary(c=>c.Id,c=>Lineup.AutoPick(world,c,"4-3-3"));
            foreach(string mode in compare ? new[]{"neutral","home","manage","prepare"} : new[]{"prepare"})
            for(int n=0;n<count;n++)
            {
                int index=auditShots ? (n==0 ? 37 : n<=37 ? n-1 : n) : n;
                world.Calendar.Season=index+1;
                var jobs=new List<(MatchTeamInput a,MatchTeamInput b)>();
                MatchTeamInput PrepareAi(Club club,Club opponent,bool home)
                {
                    var plan=new Tactic { Lineup=plans[club.Id], Familiarity=100 };
                    if(mode=="prepare")
                    {
                        plan=new Tactic();
                        AiTactics.Prepare(world,club,opponent,plan,new AiTactics.Context { Home=home, Date=world.Settings.FirstMatchDay });
                    }
                    var t=Team(club,plan.Lineup);
                    if(mode=="neutral")return t;
                    t.Home=home; t.Crowd=1; t.Tactic=plan;
                    if(mode=="home")return t;
                    t.Human=false;
                    t.AiProfile=AiTactics.ProfileOf(world,club);
                    t.StyleInstr=AiTactics.SeasonInstructionsAll(world,club);
                    t.StyleFamiliarity=AiTactics.StyleFamiliarityOf(club);
                    return t;
                }
                foreach(var a in clubs)
                foreach(var b in clubs)
                    if(a!=b) jobs.Add((PrepareAi(a,b,true),PrepareAi(b,a,false)));
                var lines=new string[perRound];
                Parallel.For(0,perRound,parallel,i=>{
                    int seed=170001+index*perRound+i;
                    var (a,b)=jobs[i];
                    var styles=$"{a.Tactic.Style},{b.Tactic.Style}";
                    var sim=new MatchSim(world);
                    var path=new List<(double y,double z,double speed,bool locked)>();
                    sim.OnTargetTrajectory=(y,z,speed,locked)=>path.Add((y,z,speed,locked));
                    var trace=quality ? new ShotQualityTrace(sim) : null;
                    var audit=auditShots ? new ShotAudit(sim) : null;
                    var r=sim.Play(a,b,seed);
                    CheckStats(r,seed);
                    var s=r.Stats[0]; var o=r.Stats[1];
                    var events=r.Events.Where(e=>e.Type==MatchEventType.Goal ||
                        (e.Type==MatchEventType.Chance && e.Outcome==ShotOutcome.Saved)).ToArray();
                    if(events.Length!=path.Count || events.Length!=s.OnTarget+o.OnTarget ||
                        r.Goals.Zip(r.Goals.Skip(1)).Any(pair=>pair.Second.At-pair.First.At<180) ||
                        r.Events.Any(e=>e.Type==MatchEventType.Injury && e.At<sim.InjuryFromSecond))
                        throw new InvalidDataException($"Maç {seed}, isabetler {events.Length}/{path.Count}/{s.OnTarget+o.OnTarget}, " +
                            $"goller {string.Join(",",r.Goals.Select(e=>e.At))}, süre {r.TotalSeconds}, " +
                            $"sakatlık sınırı {sim.InjuryFromSecond}, olaylar {string.Join(",",r.Events.Where(e=>e.Type==MatchEventType.Injury).Select(e=>e.At))}");
                    var shots=string.Join("|",events.Select((e,j)=>{
                        var p=path[j];
                        if(p.locked && e.Type==MatchEventType.Goal)throw new InvalidDataException("Gol aralığı");
                        return FormattableString.Invariant($"{e.Team}:{e.Chance}:{e.Xg:F6}:{e.Dist:F3}:{p.y:F3}:{p.z:F3}:{p.speed:F3}:{(p.locked?1:0)}:{(e.Type==MatchEventType.Goal?1:0)}");
                    }));
                    for(int team=0;team<2;team++)
                    {
                        var observed=sim.TargetStats(team);
                        var predicted=events.Zip(path).Where(pair=>pair.First.Team==team)
                            .Select(pair=>MatchSim.ExpectedOnTarget(pair.First.Xg,pair.First.Chance,
                                pair.Second.y,pair.Second.z,pair.Second.speed)).ToArray();
                        if (observed.measured!=predicted.Count(p=>p.HasValue) ||
                            observed.measured+observed.missing!=r.Stats[team].OnTarget ||
                            Math.Abs(observed.sum-predicted.Sum().GetValueOrDefault())>1e-9)
                            throw new InvalidDataException($"xGOT {seed}/{team}");
                    }
                    int injured=r.Events.Count(e=>e.Type==MatchEventType.Injury);
                    string goals=string.Join("|",r.Goals.Select(e=>$"{e.Team}:{e.PlayerId}"));
                    var chances=r.Events.Where(e=>e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
                    if(chances.Length!=s.Shots+o.Shots || Math.Abs(chances.Sum(e=>e.Xg)-s.Xg-o.Xg)>1e-6)
                        throw new InvalidDataException($"Şut grupları {seed}");
                    var groups=string.Join("|",chances.GroupBy(e=>e.Chance).Select(g=>
                        FormattableString.Invariant($"{g.Key}:{g.Count()}:{g.Sum(e=>e.Xg):F6}:{g.Count(e=>e.Type==MatchEventType.Goal)}:{g.Count(e=>e.At>=r.FirstHalfSeconds+1800)}")));
                    lines[i]=trace?.Lines(index+1,seed,r,path) ?? audit?.Lines(r,index+1,seed,a.Club.Id,b.Club.Id,hash(r)) ?? FormattableString.Invariant($"{n+1},{seed},{a.Club.Id},{b.Club.Id},{styles},{s.Goals},{o.Goals},{s.Shots},{o.Shots},{s.OnTarget},{o.OnTarget},{s.Xg:F6},{o.Xg:F6},{s.Passes+o.Passes},{s.PassesOk+o.PassesOk},{s.Fouls+o.Fouls},{s.Yellows+o.Yellows},{s.Reds+o.Reds},{injured},{s.Offsides+o.Offsides},{goals},{shots},{hash(r)},{groups}");
                });
                foreach(var row in lines)file.WriteLine(compare ? mode+","+row : row);
                file.Flush();
                Console.WriteLine($"Fikstür {n+1}/{count}, maç {(n+1)*perRound}");
            }
        }
        finally { world.Calendar.Season=previous; }
    }
}
