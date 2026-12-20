using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Aynı 22 oyuncu ve aynı maç anında sadece skoru değiştir. Taktik ekranıyla birlikte
    // oyuncuların gerçekten kullandığı düğmeleri ve duran top bekleme kararını da oku.
    sealed class ScoreCase
    {
        public readonly MatchSim Sim;
        public readonly int Side;
        public readonly object Squad;
        public readonly MatchTeamInput Input;
        public MatchRatings.Dials D => (MatchRatings.Dials)Read(Squad,"D");
        public double Waste => (double)Call("Tw",Side)!;
        public long Waiting => Sim.PendingInstructions(Side);
        public object? Call(string name,params object[] args) =>
            typeof(MatchSim).GetMethod(name,StateFields)!.Invoke(Sim,args);

        public ScoreCase(MatchAudit audit,int side,int seed,AiProfile? profile=null)
        {
            Side=side;
            Sim=new MatchSim(audit.world);
            var (a,b)=audit.fixtures[seed%audit.fixtures.Length];
            var teams=new[]{audit.Team(a),audit.Team(b)};
            var input=teams[side];
            input.Human=profile==null;
            input.AiProfile=profile??AiProfile.Balanced;
            input.Tactic.Set(Instruction.Width,1);
            Sim.Begin(teams[0],teams[1],seed);
            Squad=((object[])Read(Sim,"_t"))[side];
            Input=(MatchTeamInput)Read(Squad,"In");
            Set(Squad,"AiJit",0.0);
            Sim.Report.FirstHalfSeconds=50*60;
            Sim.Report.TotalSeconds=100*60;
            var ball=Read(Sim,"_b");
            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Dead"));
        }

        public void At(int minute,int lead)
        {
            Set(Sim,"_period",minute<=45?0:1);
            Set(Sim,"_tm",(minute+(minute<=45?0:5))*60.0);
            Sim.Report.HomeGoals=Math.Max(0,Side==0?lead:-lead);
            Sim.Report.AwayGoals=Math.Max(0,Side==0?-lead:lead);
            Call("RefreshMenDials");
        }

        public void Settle()
        {
            Expect(Waiting>=0,"Beklenen talimat yok");
            Call("SettleInstructions",Squad);
        }
    }

    public void ScorePlans(TextWriter output)
    {
        int faults=0;
        output.WriteLine("seed,side,manager,style,mentality,instruction,minute,lead,tempo,risk,forward,press,timeWaste,expectedTimeWaste,changedDials,changedClock");
        for(int n=0;n<count;n++)
        for(int side=0;side<2;side++)
        foreach(bool human in new[]{true,false})
        {
            int seed=187001+n;
            var c=new ScoreCase(this,side,seed,human?null:AiProfile.Balanced);
            // AI için maç başında çekilen kurayı bağımsız doğrula. İnsan takımında
            // veya eşik altında hiçbir ayar kayması kabul edilmez.
            var cfg=SuperLig.Core.Model.GameConfig.Current;
            var draw=new Random(unchecked(seed*31+7919+side));
            double chance=cfg.MatchCoastAiChanceMin+draw.NextDouble()*Math.Max(0,cfg.MatchCoastAiChanceMax-cfg.MatchCoastAiChanceMin);
            bool easeOff=!human && cfg.MatchCoastAiShare>0 && draw.NextDouble()<chance;
            foreach(var style in Enum.GetValues<TacticStyle>())
            foreach(var mentality in Enum.GetValues<Mentality>())
            foreach(int level in new[]{-1,0,1})
            {
                c.Sim.ApplyTactic(side,style,mentality);
                var request=new Tactic();
                request.Set(Instruction.TimeWasting,level);
                request.Set(Instruction.Width,1);
                request.Set(Instruction.Tempo,level==0?1:0);
                c.Sim.ApplyInstructions(side,request.PackInstructions());
                c.Settle();
                var expected=MatchRatings.DialsOf(c.Input.Tactic);
                int log=c.Sim.Report.TacticLog.Count;
                foreach(int minute in new[]{15,70,75,88})
                foreach(int lead in new[]{0,2,3,4,1,-1,-3,0})
                {
                    c.At(minute,lead);
                    if(human)c.Call("AiManage");
                    var d=c.D;
                    bool changed=d.Tempo!=expected.Tempo || d.Risk!=expected.Risk || d.Forward!=expected.Forward ||
                        d.Press!=expected.Press || d.Line!=expected.Line || d.Width!=expected.Width;
                    bool clock=c.Waste!=expected.TimeWaste;
                    var offsets=cfg.MatchCoastDials;
                    bool active=easeOff && cfg.MatchCoastLead>0 && lead>=cfg.MatchCoastLead && offsets is { Length: >=4 };
                    double Target(double value,int index) => active
                        ? Math.Clamp(value+offsets![index]*cfg.MatchCoastAiShare,0,1) : value;
                    // Ham sapmalar CSV'de kalır. Yalnızca tanımlı miktardaki AI
                    // değişimini kabul et. Saat kontrolü iki takım için de katı.
                    if (clock || d.Tempo!=Target(expected.Tempo,0) || d.Press!=Target(expected.Press,1) ||
                        d.Risk!=Target(expected.Risk,2) || d.Forward!=Target(expected.Forward,3) ||
                        d.Line!=expected.Line || d.Width!=expected.Width) faults++;
                    Expect(c.Sim.Report.TacticLog.Count==log && c.Waiting<0 && c.Input.Tactic.Style==style &&
                        c.Input.Tactic.Mentality==mentality && c.Input.Tactic.PackInstructions()==request.PackInstructions(),
                        "Skor tek başına taktiği değiştirdi");
                    var mode=human?"human":"beforeAI";
                    output.WriteLine(FormattableString.Invariant($"{seed},{side},{mode},{style},{mentality},{level},{minute},{lead},{d.Tempo:F3},{d.Risk:F3},{d.Forward:F3},{d.Press:F3},{c.Waste:F3},{expected.TimeWaste:F3},{(changed?1:0)},{(clock?1:0)}"));
                }
            }
            if(!human)continue;
            // Üç farkta verilen, henüz sahaya ulaşmamış bir emri skorun değişmesi iptal edemez.
            var manual=new Tactic();
            manual.Set(Instruction.Tempo,2);
            manual.Set(Instruction.TimeWasting,-1);
            c.At(76,3);
            c.Sim.ApplyInstructions(side,manual.PackInstructions());
            double due=(double)Read(c.Squad,"PendingInstrAt");
            foreach(int lead in new[]{4,2,0,-1})
            {
                c.At(77,lead);
                c.Call("AiManage");
                Expect(c.Waiting==manual.PackInstructions() && (double)Read(c.Squad,"PendingInstrAt")==due,"İnsan emri kayboldu veya ertelendi");
            }
            c.Settle();
            Expect(c.Input.Tactic.PackInstructions()==manual.PackInstructions(),"Menajer talimatı uygulanmadı");
        }
        output.Flush();
        Expect(faults==0,$"Yönetici kararından önce {faults} skor müdahalesi");
        CheckLateInstructions();
    }

    // İki yönde aynı kararları sınarken maç zarının yalnız dakika sapmasını sabitliyoruz.
    // Performans ölçüsü, taktik ve enerji değerleri gerçek maçın kendi geçici kopyasındadır.
    public void LeadDecisions(TextWriter output)
    {
        CheckLateInstructions();
        output.WriteLine("seed,side,profile,minute,lead,tired,threat,plan,mentality,tempo,line,timeWaste,delay");
        for(int n=0;n<count;n++)
        for(int side=0;side<2;side++)
        {
            int seed=188001+n;
            foreach(var profile in Enum.GetValues<AiProfile>())
            foreach(var sample in new[]{
                (15,3,false,false),
                (65,3,false,false),(72,3,false,false),(72,3,true,false),(72,3,false,true),
                (82,3,false,false),(82,3,true,false),(82,3,false,true),(82,1,false,false)})
            {
                var (minute,lead,tired,threat)=sample;
                var c=new ScoreCase(this,side,seed,profile);
                var team=c.Input;
                var initial=team.Tactic.PackInstructions();
                foreach(object player in (System.Collections.IEnumerable)Read(c.Squad,"All"))
                    Set(player,"Energy",tired?50.0:90.0);
                if(threat)c.Sim.Report.Stats[1-side].BigChances=3;
                c.At(minute,lead);
                c.Call("AiManage");
                string plan=Read(c.Squad,"AiLead").ToString()!;
                string expected=minute switch {
                    15=>"Continue",
                    65=>profile==AiProfile.Cautious?"Control":"Continue",
                    72 when threat=>profile==AiProfile.Bold?"Continue":"Protect",
                    72 or 82 when tired=>"Control",
                    82 when threat || lead==1=>"Protect",
                    _=>profile==AiProfile.Bold?"Continue":"Control"
                };
                Expect(plan==expected,$"Skor yönetimi {profile} {minute} {plan}/{expected}");
                Expect(c.Sim.PendingInstructions(1-side)<0,"AI rakip takımın emirlerini değiştirdi");
                int delay=0;
                if(plan=="Continue")
                    Expect(c.Waiting<0 && team.Tactic.Mentality==Mentality.Balanced,"Planını sürdüren AI'a ek müdahale");
                else
                {
                    Expect(c.Waiting>=0 && team.Tactic.PackInstructions()==initial,"Talimat gecikmesi atlandı");
                    double due=(double)Read(c.Squad,"PendingInstrAt");
                    double wait=due-(double)Read(c.Sim,"_tm");
                    Expect(wait>=180 && wait<=300,"AI talimat süresi");
                    delay=(int)wait;
                    c.At(minute+1,lead);
                    c.Call("AiManage");
                    Expect(c.Waiting>=0 && (double)Read(c.Squad,"PendingInstrAt")==due,"Aynı emir yeniden başlatıldı");
                    c.Settle();
                    Expect(c.Sim.Report.TacticLog.Any(r=>r.Team==side && r.Kind=="GAME PLAN" && r.Who=="AI"),"AI kararı kayıtta yok");
                }
                int tempo=team.Tactic.Get(Instruction.Tempo),line=team.Tactic.Get(Instruction.DefensiveLine);
                int waste=team.Tactic.Get(Instruction.TimeWasting);
                Expect(tempo==(plan=="Continue"?0:-1) && line==(plan=="Protect"?-1:0) &&
                    waste==(plan=="Protect"?1:0) && team.Tactic.Get(Instruction.Width)==1,"AI talimat kapsamı");
                Expect((team.Tactic.Mentality<Mentality.Balanced)==(plan=="Protect"),"Mentalite");
                output.WriteLine($"{seed},{side},{profile},{minute},{lead},{tired},{threat},{plan},{team.Tactic.Mentality},{tempo},{line},{waste},{delay}");
            }

            foreach(bool applied in new[]{false,true})
            {
                var c=new ScoreCase(this,side,seed,AiProfile.Balanced);
                long normal=c.Input.Tactic.PackInstructions();
                c.At(73,3);
                c.Call("AiManage");
                Expect(c.Waiting>=0,"Rahat üstünlükte tempo kararı");
                if(applied)c.Settle();
                c.At(73,0);
                // Skor değişimi bir sonraki olağan karar aralığından önce geldi.
                c.Call("AiManage");
                Expect(c.Waiting==(applied?normal:-1L),"Skor değişiminde eski tempo emri kaldı");
                if(applied)c.Settle();
                Expect(c.Input.Tactic.PackInstructions()==normal,"Temel talimatlara dönmedi");
            }
            var handoff=new ScoreCase(this,side,seed);
            handoff.At(88,1);
            handoff.Call("AiManage");
            Expect(handoff.Waiting<0,"Yetki henüz devredilmedi");
            handoff.Sim.ApplyTakeover(side);
            handoff.Call("AiManage");
            Expect(!handoff.Input.Human && handoff.Waiting>=0,"Devirden sonra AI kararı eksik");
        }
    }

    // Gerçek maç akışında skoru elle kurma. Takım insan kontrolündeyse her
    // adımda talimatı ve golle birlikte değişebilen etkin değerleri denetle.
    public void LeadMatches(TextWriter output)
    {
        var jobs=Enumerable.Range(0,count).Select(i=>{
            int j=i%4;
            var (a,b)=fixtures[j];
            var teams=new[]{Team(a),Team(b)};
            int human=(i/4+i)%2;
            teams[human].Tactic.Style=(TacticStyle)((i/4)%5);
            teams[1-human].Human=false;
            teams[1-human].AiProfile=(AiProfile)((i/20)%3);
            return (teams,human,seed:189001+i);
        }).ToArray();
        var lines=new string[count];
        Parallel.For(0,count,Workers,i=>{
            var (teams,h,seed)=jobs[i];
            var sim=new MatchSim(world);
            sim.Begin(teams[0],teams[1],seed);
            var start=teams[h].Tactic;
            var initial=MatchRatings.DialsOf(start);
            var clock=typeof(MatchSim).GetMethod("Tw",StateFields)!;
            var args=new object[]{h};
            var members=(object[])Read(sim,"_t");
            var men=members[0].GetType().GetProperty("Men",StateFields)!;
            int peak=0,low=0,steps=0,three=0;
            bool more;
            do
            {
                more=sim.Step();
                var r=sim.Report;
                int diff=(h==0?1:-1)*(r.HomeGoals-r.AwayGoals);
                peak=Math.Max(peak,diff);low=Math.Min(low,diff);
                var live=sim.TacticOf(h);
                Expect(live.Style==start.Style && live.Mentality==start.Mentality &&
                    live.PackInstructions()==start.PackInstructions() && sim.PendingInstructions(h)<0,"İnsan taktiği değişti");
                var d=sim.Dials(h);
                // Eksik takımın fiziksel alan paylaşımı tempo ve presi de etkiler.
                if((int)men.GetValue(members[0])! == 11 && (int)men.GetValue(members[1])! == 11)
                {
                    Expect(d.Tempo==initial.Tempo && d.Forward==initial.Forward && d.Risk==initial.Risk && d.Press==initial.Press &&
                        (double)clock.Invoke(sim,args)! == initial.TimeWaste,"İnsan takımına skor müdahalesi");
                    steps++;
                    if(diff>=3)three++;
                }
            }while(more);
            var report=sim.Report;
            CheckStats(report,seed);
            Expect(!report.TacticLog.Any(t=>t.Team==h && t.Who=="AI"),"İnsan tarafında AI işlemi");
            var plans=report.TacticLog.Where(t=>t.Kind=="GAME PLAN").ToArray();
            int control=plans.Count(t=>t.Text.Contains("control the tempo")),protect=plans.Count(t=>t.Text.Contains("protect the lead"));
            lines[i]=$"{seed},{h},{start.Style},{teams[1-h].AiProfile},{report.HomeGoals},{report.AwayGoals},{peak},{-low},{steps},{three},{control},{protect},{plans.Length-control-protect},{hash(report)}";
        });
        output.WriteLine("seed,human,style,ai,homeGoals,awayGoals,maxHumanLead,maxAILead,checkedSteps,stepsAtThree,control,protect,release,hash");
        foreach(var line in lines)output.WriteLine(line);
    }
}
