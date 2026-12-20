using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Her eşleştirmede değişen tek bilgi rakibin geçmiş maç özetidir.
    // Bir kanatta ileriyi zorlayan bekin karşısında ters taraftaki kanat değerlendirilir.
    Match PreviousGame(Club opponent, DateTime date, int n, string pattern)
    {
        int side=n%2;
        var summary=new MatchSummary();
        string form=pattern switch {
            "both"=>"3-5-2", "centre"=>"4-4-2", "ten"=>"4-2-3-1", _=>"4-3-3"};
        var slots=Lineup.Formations.Single(f=>f.name==form).slots;
        summary.Shapes[side].Add(new MatchShapeLine {Mask=Lineup.MaskOf(slots),Seconds=5400});
        summary.Teams[1-side].BigChances=pattern=="centre"?4:0;
        foreach(var slot in slots)
        {
            bool active=pattern switch {
                "right"=>slot=="DR","left"=>slot=="DL","both"=>slot=="WBL"||slot=="WBR",
                "ten"=>slot=="AMC",_=>false};
            summary.Players.Add(new MatchPlayerLine{Team=side,Started=true,Slot=slot,
                Minutes=90,Shots=active?2:0,Assists=active?1:0});
        }
        return new Match {HomeClubId=side==0?opponent.Id:-99,AwayClubId=side==1?opponent.Id:-99,
            Date=date.AddDays(-7*(n+1)),Round=101+n,Played=true,Summary=summary,Competition=CompetitionKind.Friendly};
    }

    public void OpponentPlans(TextWriter file)
    {
        file.WriteLine("club,rival,day,home,pattern,formation,style,mentality,orders,wide,attackingWings,screen,ten,fitness,fit,selectedBase,defaultBase,focus");
        var clubs=world.SuperLigClubs.Where(c=>!c.IsHuman && c.PlayerIds.Count>=14).OrderBy(c=>c.Id).ToArray();
        for(int n=0;n<count;n++)
        for(int i=0;i<clubs.Length;i++)
        {
            var club=clubs[i];var rival=clubs[(i+1+n%(clubs.Length-1))%clubs.Length];
            var ctx=new AiTactics.Context {Date=world.Settings.FirstMatchDay.AddDays(n*5),Home=(n+i)%2==0};
            Tactic Pick()
            {
                var t=new Tactic();
                AiTactics.Prepare(world,club,rival,t,ctx);
                return t;
            }
            var usual=AiTactics.BaseStyle(world,club);
            var basis=Pick();
            foreach(string pattern in new[]{"none","quiet","right","left","both","centre","ten"})
            {
                var games=Enumerable.Range(0,4).Select(j=>PreviousGame(rival,ctx.Date,j,pattern)).ToArray();
                if(pattern!="none") world.Friendlies.AddRange(games);
                try
                {
                    var plan=Pick();var lu=plan.Lineup;
                    var actual=AiTactics.BaseStyle(world,club,lu);
                    int Spots(params string[] slots)=>slots.Count(s=>lu.PlayerAt(s).HasValue);
                    var xi=lu.Slots.Where(x=>Lineup.IsPitchCode(x.Value)).ToArray();
                    Expect(xi.Length==11&&xi.Select(x=>x.Value).Distinct().Count()==11,"Eksik saha kadrosu");
                    var fitness=xi.Average(x=>world.GetPlayer(x.Key).Condition);
                    var fit=xi.Sum(x=>PositionFit.BestAtSlot(world.GetPlayer(x.Key),x.Value).ovr);
                    file.WriteLine(FormattableString.Invariant($"{club.Id},{rival.Id},{n},{ctx.Home},{pattern},{lu.FormationName},{plan.Style},{plan.Mentality},{plan.PackInstructions()},{Spots("WL","WR","ML","MR")},{Spots("WL","WR")},{Spots("DMC","DMR","DML")},{Spots("AMC")},{fitness:F3},{fit},{actual},{usual},{plan.Get(Instruction.Focus)}"));
                    if(pattern=="none"||pattern=="quiet")
                        Expect(basis.Lineup.PitchMask==lu.PitchMask&&basis.PackInstructions()==plan.PackInstructions()&&basis.Style==plan.Style,"Belirtisiz rakip");
                }
                finally{foreach(var item in games)world.Friendlies.Remove(item);}
            }
        }
    }

    public void OpponentEvidence(TextWriter file)
    {
        file.WriteLine("case,left,right,between,screen");
        var (mine,rival)=fixtures[0];
        var date=world.Settings.FirstMatchDay;
        var type=typeof(AiTactics).GetNestedType("Opposition",BindingFlags.NonPublic)!;
        var observe=type.GetMethod("Observe")!;
        double[] Sample(string pattern,int n,Action<Match>? change=null)
        {
            var matches=Enumerable.Range(0,n).Select(j=>PreviousGame(rival,date,j,pattern)).ToArray();
            foreach(var m in matches)change?.Invoke(m);
            world.Friendlies.AddRange(matches);
            try
            {
                var info=observe.Invoke(null,new object[]{world,rival,date})!;
                return new[]{"Left","Right","Between","Screen"}.Select(k=>(double)type.GetField(k)!.GetValue(info)!).ToArray();
            }
            finally{foreach(var m in matches)world.Friendlies.Remove(m);}
        }
        void Check(string label,double[] values,params double[] expected)
        {
            Expect(values.SequenceEqual(expected.Length>0?expected:new double[4]),label);
            file.WriteLine(label+","+string.Join(",",values.Select(x=>x.ToString("F3",System.Globalization.CultureInfo.InvariantCulture))));
        }
        Check("none",Sample("both",0));Check("single",Sample("both",1));
        Check("partial",Sample("right",2),.5,0,0,0);
        Check("right",Sample("right",4),1,0,0,0);
        Check("left",Sample("left",4),0,1,0,0);
        Check("both",Sample("both",4),1,1,0,0);
        Check("centre",Sample("centre",4),0,0,1,0);
        Check("ten",Sample("ten",4),0,0,0,1);
        Check("today",Sample("both",4,m=>m.Date=date));
        Check("future",Sample("both",4,m=>m.Date=date.AddDays(1)));
        Check("old",Sample("both",4,m=>m.Date=date.AddDays(-61)));
        Check("unplayed",Sample("both",4,m=>m.Played=false));
        Check("short",Sample("both",4,m=>m.Summary.Players.ForEach(p=>p.Minutes=15)));
        Check("red",Sample("both",4,m=>m.Summary.Teams[1].Reds=1));
        Check("empty",Sample("both",4,m=>m.Summary=new MatchSummary()));
        Check("limit",Sample("both",6,m=>{if(m.Date>date.AddDays(-35))m.Summary=new MatchSummary();}));
        var ctx=new AiTactics.Context{Date=date};
        var basePlan=new Tactic();var same=new Tactic();
        AiTactics.Prepare(world,mine,rival,basePlan,ctx);
        var privatePlan=rival.Tactic;
        var oldStyle=privatePlan.Style;var oldMentality=privatePlan.Mentality;
        int order=privatePlan.Get(Instruction.Width);var oldXi=privatePlan.Lineup;
        try
        {
            privatePlan.Style=TacticStyle.ParkTheBus;
            privatePlan.Mentality=Mentality.VeryDefensive;
            privatePlan.Set(Instruction.Width,-2);
            privatePlan.Lineup=Lineup.AutoPick(world,rival,"5-3-2");
            AiTactics.Prepare(world,mine,rival,same,ctx);
            Expect(basePlan.Lineup.Slots.SequenceEqual(same.Lineup.Slots)&&basePlan.Style==same.Style&&
                basePlan.Mentality==same.Mentality&&basePlan.PackInstructions()==same.PackInstructions(),"Gizli plan");
        }
        finally
        {
            privatePlan.Style=oldStyle;privatePlan.Mentality=oldMentality;privatePlan.Lineup=oldXi;
            privatePlan.Set(Instruction.Width,order);
        }
        file.WriteLine("privatePlan,0,0,0,0");
    }

    public void SelectedEleven(TextWriter output)
    {
        var session=new GameSession(world,occupiedSeats:1);
        var clubs=world.SuperLigClubs.Where(c=>!c.IsHuman && c.PlayerIds.Count>=14).OrderBy(c=>c.Id).ToArray();
        output.WriteLine("club,other,home,style,selectionBase,usualBase,mentality,orderSetsChanged,ovr,usualOvr");
        int changed=0,changedOrders=0;
        for(int n=0;n<count;n++)
        for(int i=0;i<clubs.Length;i+=2)
        {
            var home=clubs[i];var away=clubs[(i+1+2*n)%clubs.Length];
            var m=new Match{Date=world.Settings.FirstMatchDay.AddDays(n*5),HomeClubId=home.Id,AwayClubId=away.Id,
                Round=600+n*clubs.Length+i,Competition=CompetitionKind.Friendly};
            var (a,b,_)=session.MatchInputs(m);
            foreach(var input in new[]{a,b})
            {
                var club=input.Club;var opp=club==home?away:home;
                var selected=input.Lineup;var usual=Lineup.AutoPick(world,club);
                var basis=AiTactics.BaseStyle(world,club,selected);var old=AiTactics.BaseStyle(world,club,usual);
                double actual=selected.Slots.Where(k=>Lineup.IsPitchCode(k.Value)).Average(k=>(double)world.GetPlayer(k.Key).Ovr);
                double g=actual-opp.Best11(world)+(input.Home?1:-1)+(input.AiProfile==AiProfile.Bold?2:input.AiProfile==AiProfile.Cautious?-2:0);
                var expected=g<=-10?TacticStyle.ParkTheBus:g<=-7?TacticStyle.CounterAttack:basis;
                Expect(input.Tactic.Style==expected,"Stil seçilen kadroyla uyuşmuyor");
                var mentality=g>=14?Mentality.VeryAttacking:g>=5?Mentality.Attacking:g> -5?Mentality.Balanced:g> -12?Mentality.Defensive:Mentality.VeryDefensive;
                Expect(input.Tactic.Mentality==mentality,"Seçilen kadronun güç farkı");
                int different=0;
                foreach(var style in Tactic.Styles)
                {
                    var orders=AiTactics.SeasonInstructions(world,club,style,selected);
                    Expect(orders.SequenceEqual(input.StyleInstr[(int)style]),"Yedek oyun planı "+style);
                    if(!orders.SequenceEqual(AiTactics.SeasonInstructions(world,club,style,usual)))different++;
                }
                if(basis!=old)changed++;
                changedOrders+=different;
                output.WriteLine(FormattableString.Invariant($"{club.Id},{opp.Id},{input.Home},{input.Tactic.Style},{basis},{old},{input.Tactic.Mentality},{different},{actual:F4},{club.Best11(world):F4}"));
            }
        }
        Expect(changed>0 && changedOrders>0,"Alternatif ilk 11 sınanmadı");
    }

    public void CommonStyleOrders(TextWriter file)
    {
        file.WriteLine("style,club,order1,order2,otherOrders");
        var clubs=world.SuperLigClubs.Where(c=>!c.IsHuman&&c.PlayerIds.Count>=14).ToArray();
        foreach(var style in Tactic.Styles)
        {
            var plain=new Tactic{Style=style};
            var basic=AiTactics.SeasonInstructions(null!,null!,style);
            Expect(basic.SequenceEqual(plain.Instr),"Sabit YZ emri "+style);
            var (first,second)=style switch {
                TacticStyle.Gegenpress=>(Instruction.Pressing,Instruction.CounterPress),
                TacticStyle.ControlPossession=>(Instruction.Directness,Instruction.PassReception),
                TacticStyle.WingPlay=>(Instruction.Width,Instruction.Focus),
                TacticStyle.CounterAttack=>(Instruction.CounterAttack,Instruction.Directness),
                _=>(Instruction.Pressing,Instruction.DefensiveLine)};
            bool firstNeutral=false,secondNeutral=false;
            var variants=new HashSet<long>();
            foreach(var club in clubs)
            {
                var lineup=Lineup.AutoPick(world,club);
                var levels=AiTactics.SeasonInstructions(world,club,style,lineup);
                firstNeutral|=levels[(int)first]==0;
                secondNeutral|=levels[(int)second]==0;
                Expect(Tactic.Instructions.All(ins=>Math.Abs(levels[(int)ins])<=Tactic.Range(ins)),"Talimat sınırı");
                var plan=new Tactic{Style=style,Instr=levels};
                variants.Add(plan.PackInstructions());
                file.WriteLine($"{style},{club.Id},{plan.Get(first)},{plan.Get(second)},{levels.Count(x=>x!=0)}");
            }
            Expect(firstNeutral&&secondNeutral&&variants.Count>1,"Her kulübe aynı zorunlu emir "+style);
        }
        for(int side=0;side<2;side++)
        foreach(var style in Tactic.Styles)
        {
            var c=new ScoreCase(this,side,30122+side);
            var manual=new Tactic();
            foreach(var ins in Tactic.Instructions)manual.Set(ins,(int)ins%2==0?-1:1);
            c.Sim.ApplyInstructions(side,manual.PackInstructions());
            c.Settle();
            c.Sim.ApplyTactic(side,style,Mentality.Defensive);
            Expect(c.Input.Tactic.Instr.SequenceEqual(manual.Instr),"Stil değişiminde insan talimatı");
        }
    }

    public void PlannedMatches(TextWriter output)
    {
        output.WriteLine("seed,pattern,homeShape,awayShape,homeStyle,awayStyle,homeOrders,awayOrders,hash");
        for(int i=0;i<count;i++)
        {
            var (home,away)=fixtures[i%4];
            var date=world.Settings.FirstMatchDay.AddDays(i);
            var pattern=new[]{"none","right","left","both","centre","ten"}[i%6];
            var games=Enumerable.Range(0,4).Select(n=>PreviousGame(away,date,n,pattern)).ToArray();
            if(pattern!="none")world.Friendlies.AddRange(games);
            MatchTeamInput Select(Club team,Club other,bool host)
            {
                var plan=new Tactic();
                AiTactics.Prepare(world,team,other,plan,new AiTactics.Context{Date=date,Home=host});
                return new MatchTeamInput{Club=team,Name=team.Name,Home=host,Human=false,Lineup=plan.Lineup,
                    Tactic=plan,AiProfile=AiTactics.ProfileOf(world,team),Fam=team.Familiarity.Clone(),
                    StyleInstr=AiTactics.SeasonInstructionsAll(world,team,plan.Lineup),
                    Players=plan.Lineup.Slots.Keys.Select(id=>world.GetPlayer(id).MatchCopy()).ToList()};
            }
            try
            {
                int seed=121201+i;
                var a=Select(home,away,true);var b=Select(away,home,false);
                string planRow=$"{seed},{pattern},{a.Lineup.FormationName},{b.Lineup.FormationName},{a.Tactic.Style},{b.Tactic.Style},{a.Tactic.PackInstructions()},{b.Tactic.PackInstructions()}";
                var report=new MatchSim(world).Play(a,b,seed);
                CheckStats(report,seed);
                output.WriteLine(planRow+","+hash(report));
            }
            finally{foreach(var item in games)world.Friendlies.Remove(item);}
        }
    }

    public void ClearChaseOrders(TextWriter output)
    {
        CheckLateInstructions();
        output.WriteLine("team,profile,style,active,clock,afterChase,resetPending,protectPending");
        foreach(int side in new[]{0,1})
        foreach(var profile in Enum.GetValues<AiProfile>())
        foreach(var style in Tactic.Styles)
        foreach(bool active in new[]{false,true})
        foreach(int clock in new[]{-1,0,1})
        {
            var c=new ScoreCase(this,side,33012+(int)profile,profile);
            var other=c.Sim.TacticOf(1-side).PackInstructions();
            c.Sim.ApplyTactic(side,style,Mentality.Balanced);
            c.Input.Tactic.Set(Instruction.TimeWasting,clock);
            Set(c.Squad,"AiBaseInstr",c.Input.Tactic.InstrCopy());
            c.Input.StyleInstr=Tactic.Styles.Select(x=>{
                var extra=new Tactic();extra.Set(Instruction.Width,-1);
                extra.Set(Instruction.Marking,1);
                return extra.InstrCopy();
            }).ToArray();
            void Manage(int minute,int diff)
            {
                c.At(minute,diff);c.Call("AiManage");
                Expect(c.Sim.PendingInstructions(1-side)<0&&c.Sim.TacticOf(1-side).PackInstructions()==other,"Rakip insan planı");
            }
            Manage(90,-1);
            Expect((bool)Read(c.Squad,"AiAllOut")&&c.Waiting>=0,"Son hücum emri");
            var newStyle=c.Input.Tactic.Style;
            var baseOrders=new Tactic{Instr=(int[])((int[])Read(c.Squad,"AiBaseInstr")).Clone()};
            Expect(baseOrders.Get(Instruction.TimeWasting)==clock,"Stil değişikliği süre tercihine dokundu");
            if(active)c.Settle();
            Manage(91,0);
            Expect(!(bool)Read(c.Squad,"AiAllOut"),"Eşitlikte son hücum işareti");
            long reset=c.Waiting;
            bool installed=c.Input.Tactic.PackInstructions()==baseOrders.PackInstructions();
            Expect(reset==(installed?-1:baseOrders.PackInstructions()),"Temel pakete dönüş");
            Manage(92,1);
            Expect(Read(c.Squad,"AiLead").ToString()=="Protect" && c.Waiting>=0,"Öne geçince koruma");
            var due=(double)Read(c.Squad,"PendingInstrAt");
            double delay=due-(double)Read(c.Sim,"_tm");
            Expect(delay>=180&&delay<=300,"Talimat süresi");
            var protectionBase=new Tactic{Instr=(int[])((int[])Read(c.Squad,"AiBaseInstr")).Clone()};
            Expect(protectionBase.Get(Instruction.TimeWasting)==clock,"Süre tabanı");
            if(c.Input.Tactic.Style==newStyle)
                Expect(protectionBase.Instr.SequenceEqual(baseOrders.Instr),"Stil aynıyken talimat tabanı değişti");
            else
                Expect(protectionBase.Get(Instruction.Marking)==1&&protectionBase.Get(Instruction.Width)==-1,"Yeni stilin tabanı");
            var protect=c.Waiting;
            Manage(93,1);
            Expect(c.Waiting==protect && (double)Read(c.Squad,"PendingInstrAt")==due,"Koruma planı ertelendi");
            c.Settle();
            var t=c.Input.Tactic;
            Expect(t.Get(Instruction.TimeWasting)==1,$"Skor koruma emri {profile} {style}, başlangıç {clock}, sonuç {t.Get(Instruction.TimeWasting)}");
            Expect(t.Get(Instruction.Pressing)==protectionBase.Get(Instruction.Pressing) &&
                t.Get(Instruction.Patience)==protectionBase.Get(Instruction.Patience) &&
                t.Get(Instruction.Tempo)==-1 &&
                t.Get(Instruction.DefensiveLine)==-1,"Eski emir koruma planına sızdı");
            Manage(94,0);
            Expect(c.Waiting==protectionBase.PackInstructions(),"İkinci beraberlikte koruma kaldı");
            c.Settle();
            Expect(c.Input.Tactic.Instr.SequenceEqual(protectionBase.Instr),"Başlangıç talimatlarına dönülmedi");
            output.WriteLine($"{side},{profile},{style},{active},{clock},{newStyle},{reset},{protect}");
        }
    }

    // Yalnız maç motorunun ürettiği geçmiş. Karşılaştırmada süreler, skorlar,
    // kadrolar ve tarihler sabit, sadece gözlemde kullanılan istatistikler kapatılır.
    public void ScoutingSeries(TextWriter output)
    {
        var pool=world.SuperLigClubs.Where(c=>!c.IsHuman&&c.PlayerIds.Count>=14).OrderBy(c=>c.Id).ToList();
        if(pool.Count%2!=0)pool.RemoveAt(pool.Count-1);
        var played=new List<Match>();
        output.WriteLine("round,club,rival,shapeBefore,shape,styleBefore,style,focusBefore,focus,ordersChanged");
        try
        {
            for(int round=0;round<Math.Min(count,pool.Count-1);round++)
            {
                DateTime day=world.Settings.FirstMatchDay.AddDays(7*round);
                var jobs=new List<(Match m,MatchTeamInput a,MatchTeamInput b)>();
                MatchTeamInput Prepare(Club club,Club other,bool home)
                {
                    var ctx=new AiTactics.Context{Home=home,Date=day,Competition=CompetitionKind.Friendly};
                    var plan=new Tactic();var masked=new Tactic();
                    AiTactics.Prepare(world,club,other,plan,ctx);
                    var history=played.Where(m=>m.HomeClubId==other.Id||m.AwayClubId==other.Id)
                        .Select(m=>(m,summary:m.Summary)).ToArray();
                    try
                    {
                        foreach(var (match,report) in history)
                        {
                            var hidden=new MatchSummary();
                            foreach(var p in report.Players)hidden.Players.Add(new MatchPlayerLine{
                                PlayerId=p.PlayerId,Team=p.Team,Started=p.Started,Minutes=p.Minutes,Slot=p.Slot,
                                Yellow=p.Yellow,Red=p.Red,Rating=p.Rating});
                            match.Summary=hidden;
                        }
                        AiTactics.Prepare(world,club,other,masked,ctx);
                    }
                    finally{foreach(var (match,report) in history)match.Summary=report;}
                    bool changed=plan.PackInstructions()!=masked.PackInstructions();
                    if(round<2)Expect(!changed&&plan.Lineup.PitchMask==masked.Lineup.PitchMask,"Tek gözlemle karar değişti");
                    output.WriteLine($"{round+1},{club.Id},{other.Id},{masked.Lineup.FormationName},{plan.Lineup.FormationName},{masked.Style},{plan.Style},{masked.Get(Instruction.Focus)},{plan.Get(Instruction.Focus)},{changed}");
                    var input=Team(club,plan.Lineup);input.Home=home;input.Human=false;input.Tactic=plan;
                    input.AiProfile=AiTactics.ProfileOf(world,club);input.Fam=club.Familiarity.Clone();
                    input.StyleInstr=AiTactics.SeasonInstructionsAll(world,club,plan.Lineup);
                    return input;
                }
                for(int i=0;i<pool.Count/2;i++)
                {
                    var h=pool[i];var a=pool[pool.Count-1-i];
                    if((round+i)%2==1)(a,h)=(h,a);
                    var match=new Match{HomeClubId=h.Id,AwayClubId=a.Id,Date=day,Round=800+round,Competition=CompetitionKind.Friendly};
                    jobs.Add((match,Prepare(h,a,true),Prepare(a,h,false)));
                }
                Parallel.For(0,jobs.Count,Workers,i=>{
                    var (m,a,b)=jobs[i];int seed=122001+round*100+i;
                    var report=new MatchSim(world).Play(a,b,seed);
                    CheckStats(report,seed);
                    m.Summary=MatchSummary.From(report);m.Played=true;
                    m.HomeGoals=report.HomeGoals;m.AwayGoals=report.AwayGoals;
                });
                foreach(var j in jobs){world.Friendlies.Add(j.m);played.Add(j.m);}
                var tail=pool[^1];pool.RemoveAt(pool.Count-1);pool.Insert(1,tail);
            }
        }
        finally{foreach(var m in played)world.Friendlies.Remove(m);}
    }
}
