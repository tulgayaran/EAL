using System.Collections;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void MentalitySituations(TextWriter output)
    {
        output.WriteLine("side,style,level,minute,margin,role,intent,dribble,through,shot,commit,thin");
        for(int side=0;side<2;side++)
        {
            var c=new ScoreCase(this,side,191121);
            var opp=((object[])Read(c.Sim,"_t"))[1-side];
            var all=((IEnumerable)Read(c.Sim,"_all")).Cast<object>().ToArray();
            var mid=all.Single(q=>(int)Read(q,"Team")==side && (string)Read(q,"Slot")=="MCL");
            int slot=Array.FindIndex(Lineup.Pitch,q=>q.Code=="MCL");
            double X(double x)=>side==0?x:105-x;
            double Urge()=>(double)c.Call("ScoreIntent",c.Squad)!;
            double Option(int k)=>(double)c.Call("RoleChoice",mid,k,null!,false,null!)!;
            double Shape(bool thin)
            {
                int n=0;
                foreach(var p in all)
                {
                    bool our=(int)Read(p,"Team")==side;
                    if(p==mid || (string)Read(p,"Slot")=="GK")continue;
                    double x=our ? (++n<=(thin?2:5)?42:68) : 72;
                    if(!our && (int)Read(p,"Row")<=1)x=40;
                    Set(p,"X",X(x));Set(p,"Y",34.0);Set(p,"VX",0.0);
                }
                return (double)c.Call("AttackCommitment",c.Squad,opp,60.0,mid)!;
            }
            Set(mid,"X",X(60));Set(mid,"MustPass",false);
            foreach(var style in Enum.GetValues<TacticStyle>())
            foreach(var level in Enum.GetValues<Mentality>())
            foreach(int role in new[]{0,RolePlan.Encode(PlayerRole.BoxToBox,RoleDuty.Support)})
            {
                c.Sim.ApplyTactic(side,style,level);
                c.Input.Tactic.Roles.Set(slot,role);
                var plan=c.Input.Tactic;
                long orders=plan.PackInstructions();
                var baseline=MatchRatings.DialsOf(plan);
                double previous=0;
                foreach(int minute in new[]{15,60,70,89,94})
                {
                    c.At(minute,0);
                    var safe=Option(0);var dribble=Option(1);var through=Option(5);var shot=Option(2);
                    double neutral=Shape(false);
                    foreach(int margin in new[]{-2,-1,0,1,2})
                    {
                        c.At(minute,margin);
                        var urge=Urge();var action=Option(1);
                        double commit=Shape(false), thin=Shape(true);
                        bool fixedPlan=minute<=60 || margin==0 ||
                            (level==Mentality.VeryAttacking && margin>0) ||
                            (level==Mentality.VeryDefensive && margin<0);
                        int direction=fixedPlan?0:-Math.Sign(margin);
                        Expect(Math.Sign(urge)==direction && Math.Abs(urge)<=0.10001,"dakika ve skor");
                        Expect(Math.Sign(action-dribble)==direction && Math.Sign(Option(5)-through)==direction &&
                            Math.Sign(Option(2)-shot)==direction && Option(0)==safe,"karar önceliği");
                        Expect(Math.Sign(commit-neutral)==direction && thin<commit,"gerideki emniyet");
                        if(margin==-1){Expect(urge>=previous,"son dakikalar");previous=urge;}
                        Expect(c.D.Forward==baseline.Forward && c.D.Risk==baseline.Risk &&
                            plan.PackInstructions()==orders && plan.Style==style && plan.Mentality==level &&
                            plan.Roles[slot]==role && c.Waiting<0,"insan tercihleri");
                        output.WriteLine(FormattableString.Invariant($"{side},{style},{(int)level},{minute},{margin},{role},{urge:F5},{action:F5},{Option(5):F5},{Option(2):F5},{commit:F5},{thin:F5}"));
                    }
                }
            }
            c.Sim.ApplyTactic(side,TacticStyle.ControlPossession,Mentality.Balanced);
            var t=c.Input.Tactic;
            t.Set(Instruction.Dribbling,-1);t.Set(Instruction.PassReception,-1);t.Set(Instruction.LongShots,-1);
            Set(c.Squad,"BaseD",MatchRatings.DialsOf(t));
            c.At(89,0);var restricted=new[]{Option(1),Option(2),Option(5)};
            c.At(89,-1);
            Expect(restricted.SequenceEqual(new[]{Option(1),Option(2),Option(5)}),"talimat önceliği");
            Set(c.Sim,"_ko",new KnockoutRule{SecondLeg=true,HomeCarry=side==0?1:0,AwayCarry=side==1?1:0});
            Expect(Urge()==0,"toplam skor eşit");
            c.At(89,0);Expect(Urge()<0,"toplamda önde");
            c.At(90,-2);Set(c.Sim,"_period",2);
            c.Sim.Report.EtStartSeconds=(int)c.Sim.Time;
            Expect(Urge()==0,"uzatma başlangıcı");
            Set(c.Sim,"_period",3); c.Sim.Report.EtHalfSeconds=(int)c.Sim.Time;
            Set(c.Sim,"_tm",c.Sim.Time+14*60);
            Expect(Urge()>0,"uzatmada geride");
            Set(c.Sim,"_period",4);Expect(Urge()==0,"seri penaltılar");
        }
    }

    private static void AssertStyleIdentity()
    {
        foreach (var style in Enum.GetValues<TacticStyle>())
        foreach (var familiarity in new[]{0,50,100})
        foreach (var instruction in Enum.GetValues<Instruction>())
        for (int value=-Tactic.Range(instruction);value<=Tactic.Range(instruction);value++)
        {
            var tactic=new Tactic{Style=style,Familiarity=familiarity};
            tactic.Set(instruction,value);
            var baseline=MatchRatings.DialsOf(tactic);
            var order=tactic.PackInstructions();
            double risk=-1, forward=-1;
            foreach (var level in Enum.GetValues<Mentality>())
            {
                tactic.Mentality=level;
                var d=MatchRatings.DialsOf(tactic);
                Expect(d.Tempo==baseline.Tempo && d.Direct==baseline.Direct &&
                    d.Press==baseline.Press && d.Counter==baseline.Counter &&
                    d.CounterPress==baseline.CounterPress && d.Line==baseline.Line &&
                    d.Width==baseline.Width && d.Reception==baseline.Reception &&
                    tactic.PackInstructions()==order,"Stil ve emirler "+style+" "+instruction);
                Expect(d.Risk>risk && d.Forward>forward,"Mentalite sırası "+level);
                risk=d.Risk; forward=d.Forward;
            }
        }
    }

    // Her kombinasyonda yalnızca ilk takımın stili ve mentalitesi değişir.
    // Hücum katılımını aynı saha bölgesinde ve top canlıyken ölç.
    public void MentalityMatches(TextWriter output)
    {
        AssertStyleIdentity();
        var jobs=(from i in Enumerable.Range(0,count) from style in Enum.GetValues<TacticStyle>()
                  from level in Enum.GetValues<Mentality>() select (i,style,level)).ToArray();
        var results=new string[jobs.Length];
        var teams=jobs.Select(j=>{
            var (a,b)=fixtures[j.i%fixtures.Length];
            var own=Team(a); var other=Team(b);
            own.Tactic.Style=j.style; own.Tactic.Mentality=j.level;
            other.Tactic.Style=TacticStyle.ControlPossession;
            other.Tactic.Mentality=Mentality.Balanced;
            return (own,other);
        }).ToArray();
        Parallel.For(0,jobs.Length,Workers,j=>{
            var (n,style,level)=jobs[j];
            var (own,other)=teams[j];
            int side=(n/2+n/4)%2, seed=199501+n;
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Begin(side==0?own:other,side==0?other:own,seed);
            var d=MatchRatings.DialsOf(own.Tactic);
            var ids=sim.FrameIds.ToList();
            var xi=own.Lineup.Slots.Where(q=>Lineup.IsPitchCode(q.Value)&&q.Value!="GK")
                .Select(q=>ids.IndexOf(q.Key)).ToArray();
            int samples=0,ahead=0,rear=0,cover=0,exposed=0;
            double since=-1;
            bool intact=true;
            while(sim.Step())
            {
                if(sim.Frames.Count==0)continue;
                var f=sim.Frames.Last();sim.Frames.Clear();
                if(!intact)continue;
                if(f.Dead || f.Holder>=0&&!own.Lineup.Slots.ContainsKey(f.Holder)){since=-1;continue;}
                if(f.Holder<0)continue;
                if(since<0)since=f.T;
                double bx=side==0?f.BallX:105-f.BallX;
                if(f.T-since<3 || bx<50 || bx>=70)continue;
                int up=0,back=0,guard=0;
                foreach(int k in xi)
                {
                    if(!Present(f,k)){intact=false;break;}
                    double x=side==0?f.X[k]:105-f.X[k];
                    if(x>bx+2)up++;
                    if(x<bx-4)back++;
                    if(x<bx-7 && Math.Abs(f.Y[k]-34)<22)guard++;
                }
                if(!intact)continue;
                samples++;ahead+=up;rear+=back;cover+=guard;
                if(guard<3)exposed++;
            }
            var r=sim.Report;CheckStats(r,seed);
            var st=r.Stats[side]; var vs=r.Stats[1-side];
            var input=(MatchTeamInput)Read(((object[])Read(sim,"_t"))[side],"In");
            Expect(input.Tactic.Style==style && input.Tactic.Mentality==level,"İnsan taktiği");
            results[j]=FormattableString.Invariant($"{seed},{side},{style},{(int)level},{d.Tempo:F3},{d.Direct:F3},{d.Press:F3},{d.Counter:F3},{d.CounterPress:F3},{d.Line:F3},{d.Risk:F3},{d.Forward:F3},{samples},{ahead},{rear},{cover},{exposed},{st.Passes},{st.PassesOk},{st.LongBalls},{st.Counters},{st.Shots},{st.Xg:F4},{vs.Xg:F4},{st.Goals},{vs.Goals},{hash(r)}");
        });
        output.WriteLine("seed,side,style,level,tempo,direct,press,counter,cp,line,risk,forward,frames,ahead,rear,cover,exposed,passes,complete,long,counters,shots,xg,xga,goals,against,hash");
        foreach(var row in results)output.WriteLine(row);
    }
}
