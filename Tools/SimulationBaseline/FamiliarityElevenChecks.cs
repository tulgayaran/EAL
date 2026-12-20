using SuperLig.Core.Commands;
using SuperLig.Core.Save;
using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Aynı kadro, rakip ve tohumda her stili üç aşinalık düzeyinde oyna.
    // Hücum katılımını aynı saha bölgesinde ve top canlıyken ölç.
    public void FamiliarityMatches(TextWriter output)
    {
        var jobs=(from i in Enumerable.Range(0,count) from style in Enum.GetValues<TacticStyle>()
                  from level in new[]{40,70,100} select (i,style,level)).ToArray();
        var results=new string[jobs.Length];
        var teams=jobs.Select(j=>{
            var (a,b)=fixtures[j.i%fixtures.Length];
            var own=Team(a); var other=Team(b);
            own.Tactic.Style=j.style; own.Tactic.Familiarity=j.level;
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
            Expect(input.Tactic.Style==style && input.Tactic.Familiarity==level,"İnsan taktiği");
            results[j]=FormattableString.Invariant($"{seed},{side},{style},{level},{d.Tempo:F3},{d.Direct:F3},{d.Press:F3},{d.Counter:F3},{d.CounterPress:F3},{d.Line:F3},{d.Risk:F3},{d.Forward:F3},{samples},{ahead},{rear},{cover},{exposed},{st.Passes},{st.PassesOk},{st.LongBalls},{st.Counters},{st.Shots},{st.Xg:F4},{vs.Xg:F4},{st.Goals},{vs.Goals},{hash(r)}");
        });
        output.WriteLine("seed,side,style,fam,tempo,direct,press,counter,cp,line,risk,forward,frames,ahead,rear,cover,exposed,passes,complete,long,counters,shots,xg,xga,goals,against,hash");
        foreach(var row in results)output.WriteLine(row);
    }
    public void FamiliarityDials(TextWriter output)
    {
        output.WriteLine("style,mentality,instruction,level,fam,different");
        var fields=typeof(MatchRatings.Dials).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
        Expect(fields.Length>=15,"Ayar alanları");
        foreach(var style in Enum.GetValues<TacticStyle>())
        foreach(var mental in Enum.GetValues<Mentality>())
        foreach(var order in Enum.GetValues<Instruction>())
        for(int step=-Tactic.Range(order);step<=Tactic.Range(order);step++)
        {
            var plan=new Tactic {Style=style,Mentality=mental};
            plan.Set(order,step);
            var target=MatchRatings.DialsOf(plan);
            foreach(int level in new[]{0,40,70})
            {
                plan.Familiarity=level;
                var actual=MatchRatings.DialsOf(plan);
                int diff=fields.Count(f=>Math.Abs(Convert.ToDouble(f.GetValue(target))-Convert.ToDouble(f.GetValue(actual)))>1e-12);
                output.WriteLine($"{style},{mental},{order},{step},{level},{diff}");
                Expect(diff==0,"Aşinalık taktik emrini değiştirdi");
            }
        }
    }

    // Tek değişkenli karşılaştırmalar, aynı tohum ve iki hücum yönü.
    public void FamiliarityCases(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=91101+n;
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
            void SetLevel(int value)
            {
                ((MatchTeamInput)Read(own,"In")).Tactic.Familiarity=value;
                Set(own,"Coord",0.96+value*0.0004);
            }
            void Check(string name,double low,double high,bool valid)
            {
                output.WriteLine(FormattableString.Invariant($"{team},{seed},{name},{low:F6},{high:F6}"));
                Expect(valid,name+" "+low+" / "+high);
            }
            Start(60,20);
            var full=At("DL");var wing=At("WL");var mate=At("MCR");
            Set(plan,"Forward",0.65);
            Place(full,55,12);Place(wing,64,20);Place(At("DCL"),43,24);Place(At("DCR"),46,39);
            Set(wing,"ReceivedAt",19.5);
            int Route(int level)
            {
                SetLevel(level);
                return (((int rule,double x,double y))Call("FullbackRoute",full,wing,opp,84.0)).rule;
            }
            int hold=Route(40),go=Route(100);
            Check("overlap",hold,go,hold==1&&go==2);
            Set(wing,"ReceivedAt",18.5);
            Expect(Route(40)==2,"Bek hiç çıkmadı");
            Set(wing,"ReceivedAt",19.5);Set(full,"FbRulePrev",2);
            Expect(Route(40)==2,"Başlamış bindirme kesildi");
            double Sep(int level){SetLevel(level);return (double)Call("RunSeparation",full,mate);}
            var close=Sep(40);var far=Sep(100);
            Check("runnerLane",close,far,close>=5&&close<far&&far==7);
            double Link(int level,object player){SetLevel(level);return (double)Call("LinkDelay",player,h);}
            double late=Link(40,mate),quick=Link(100,mate);
            Check("passSupport",late,quick,late>quick&&late<1&&quick==0);
            SetLevel(40);
            foreach(var attr in new[]{Attr.Teamwork,Attr.Decisions,Attr.Anticipation})Skill(mate,attr,4);
            double slow=(double)Call("CoordinationGap",mate);
            foreach(var attr in new[]{Attr.Teamwork,Attr.Decisions,Attr.Anticipation})Skill(mate,attr,18);
            double fast=(double)Call("CoordinationGap",mate);
            Check("reading",slow,fast,slow>fast&&fast>0);
            Start(53,34);
            var rival=At("MCL",1-team);Place(rival,70,34);
            Set(rival,"ReceivedAt",19.5);Set(own,"LostAt",-99.0);
            Set(ball,"Holder",rival);Set(ball,"LastTeam",1-team);Set(ball,"X",X(70));
            Set(sim,"_turnoverAt",-99.0);Set(plan,"Press",0.75);
            Place(h,63,34);mate=At("MCR");Place(mate,62,39);
            int Press(int level)
            {
                SetLevel(level);Set(own,"Press1",null!);
                var result=(System.Runtime.CompilerServices.ITuple)Call("SelectPressers",own,rival,70.0,false,false);
                return (result[0]==null?0:1)+(result[1]==null?0:1);
            }
            int low=Press(40),high=Press(100);
            Check("firstPress",low,high,low==0&&high==2);
            Place(h,68,34);
            int near=Press(40);
            Check("closeAndSupport",near,high,near==1);
            Set(rival,"ReceivedAt",18.5);Expect(Press(40)==2,"İkili baskı geri gelmedi");
            Start(41,34);
            rival=At("MCL",1-team);Place(rival,47,34,3);Set(rival,"ReceivedAt",19.5);
            Set(own,"LostAt",-99.0);Set(plan,"Line",0.90);
            var backs=new[]{At("DL"),At("DCL"),At("DCR"),At("DR")};
            for(int i=0;i<backs.Length;i++)Place(backs[i],31,12+i*14);
            var step=(double)Call("LineStep",own,rival,31.0,0.0);
            double Rise(object def,int fam){SetLevel(fam);return (double)Call("TimedLineStep",def,rival,step);}
            double early=Rise(backs[0],40),ready=Rise(backs[0],100);
            Check("line",early,ready,early<ready&&ready==step&&step>0);
            foreach(var attr in new[]{Attr.Teamwork,Attr.Decisions,Attr.Anticipation})
            { Skill(backs[0],attr,4);Skill(backs[1],attr,18); }
            double behind=Rise(backs[0],40),ahead=Rise(backs[1],40);
            Check("trapLag",behind,ahead,behind<ahead);
            Set(rival,"ReceivedAt",18.0);Expect(Rise(backs[0],40)==step,"Hat toparlanmadı");
            Set(plan,"Mark",0.1);
            Set(ball,"Holder",rival);Set(ball,"LastTeam",1-team);Set(ball,"X",X(47));
            var nine=At("STC",1-team);Place(nine,27,34);
            var old=backs[1];var next=backs[2];
            Place(old,21,34);Place(next,30,34);Set(old,"HY",34.0);Set(next,"HY",34.0);
            int Mark(int level)
            {
                SetLevel(level);var marks=(IDictionary)Read(own,"Marks");
                marks.Clear();marks.Add(old,nine);
                Call("AssignMarkers",own,false,false,47.0,rival,null!,null!,null!,false);
                marks=(IDictionary)Read(own,"Marks");
                return marks[old]==nine?1:marks[next]==nine?2:0;
            }
            int retained=Mark(40),passed=Mark(100);
            Check("handover",retained,passed,retained==1&&passed==2);
            Set(plan,"Mark",0.9);Expect(Mark(100)==1,"Adam markajı bırakıldı");

            Start(55,34);mate=At("MCR");
            var sub=((IEnumerable)Read(own,"Bench")).Cast<object>().First(q=>!((Player)Read(q,"P")).IsGoalkeeper);
            int Id(object q)=>((Player)Read(q,"P")).Id;
            Set(own,"SupportFor",Id(h));Set(h,"SupportUntil",23.0);
            Expect(sim.ApplySub(team,Id(mate),Id(sub),out _),"Oyuncu değişikliği");
            Expect((int)Read(own,"SupportFor")==Id(h) && (double)Read(h,"SupportUntil")==23.0,"Bekleyen değişiklik pas planını bozdu");
            Set(ball,"Holder",null!);Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Dead"));
            Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"ThrowIn"));
            sim.ResolveChanges();
            Expect((int)Read(own,"SupportFor")==-1&&(double)Read(h,"SupportUntil")<20,"Eski pas planı");
            var fresh=Link(40,sub);var steady=Link(40,At("DMC"));
            Set(sim,"_tm",170.0);var halfway=Link(40,sub);
            Set(sim,"_tm",320.0);var settled=Link(40,sub);
            Check("substitution",fresh,settled,fresh>halfway&&halfway>settled&&Link(40,At("DMC"))==steady);
            Expect(sim.ApplyMove(team,Id(sub),"MCR")&&Link(40,sub)==settled,"Aynı komut uyumu sıfırladı");
            Expect(sim.ApplyMove(team,Id(sub),"AMC"),"Mevki değişikliği");
            Check("slot",Link(40,sub),settled,Link(40,sub)>settled);
        }
    }

    public void FamiliarityCareer(TextWriter output)
    {
        var cfg=GameConfig.Current;
        world.MatchSalt=world.Settings.Seed;
        var session=new GameSession(world,occupiedSeats:1);
        output.WriteLine("case,n,a,b");
        void Log(string name,int n,double a,double b) =>
            output.WriteLine(FormattableString.Invariant($"{name},{n},{a:F8},{b:F8}"));
        static bool Equal(TacticFamiliarity a,TacticFamiliarity b) =>
            TacticFamiliarity.Areas.All(area=>a.Values(area).SequenceEqual(b.Values(area)) &&
                                                       a.Floors(area).SequenceEqual(b.Floors(area)));
        void Day(Club c,int day) => typeof(GameSession).GetMethod("FinishFamiliarityDay",StateFields)!
            .Invoke(session,new object[]{c,day,world.Settings.SeasonStart.AddDays(day).DayOfWeek});
        foreach(bool human in new[]{false,true})
        {
            var clubs=world.Clubs.Where(c=>c.IsHuman==human&&(human||c.PlayerIds.Count>=11)).ToArray();
            var entries=clubs.SelectMany(c=>TacticFamiliarity.Areas.SelectMany(a=>c.Familiarity.Values(a))).ToArray();
            Expect(clubs.Length>0 && entries.All(x=>x>=cfg.FamStart[0]&&x<=cfg.FamStart[1]),"Başlangıç aralığı");
            Expect(clubs.All(c=>human||c.AiStyleFam.SequenceEqual(c.Familiarity.Style)),"Stil kopyası");
            Log(human?"human":"ai",clubs.Length,entries.Min(),entries.Max());
        }

        var (home,away)=fixtures[0];
        var m=new Match{HomeClubId=home.Id,AwayClubId=away.Id,Date=world.Calendar.Today,Competition=CompetitionKind.Friendly};
        var (a,b,seed)=session.MatchInputs(m);
        foreach(var input in new[]{a,b})
        {
            var fam=input.Fam;
            Expect(fam!=null&&!ReferenceEquals(fam,input.Club.Familiarity)&&Equal(fam,input.Club.Familiarity),"Dondurulmuş YZ girdisi");
            Expect(input.Tactic.Familiarity==fam!.Combined(fam.IndexOf(input.Lineup),input.Tactic.Style,input.Tactic.Mentality),"Birleşik puan");
        }
        var sim=new MatchSim(world);
        sim.Begin(a,b,seed);
        var other=(TacticStyle)(((int)a.Tactic.Style+1)%5);
        var level=(Mentality)(((int)a.Tactic.Mentality+1)%5);
        double saved=home.Familiarity.Style[(int)other];
        home.Familiarity.Style[(int)other]=100;
        sim.ApplyTactic(0,other,level);
        var after=sim.TacticOf(0).Familiarity;
        Expect(after==a.Fam.Combined(sim.FormationOf(0),other,level),"Maç ortasında canlı kulüp okundu");
        home.Familiarity.Style[(int)other]=saved;
        Log("switch",0,a.Tactic.Familiarity,after);
        var squad=((object[])Read(sim,"_t"))[0];
        var mover=((IEnumerable)Read(squad,"All")).Cast<object>().First(p=>(int)Read(p,"Row")==4);
        Set(sim,"_tm",42.0);Set(squad,"SupportFor",20);
        var target=(string)Read(mover,"Slot")=="DMC"?"AMC":"DMC";
        typeof(MatchSim).GetMethod("AiPlace",StateFields)!.Invoke(sim,new[]{mover,target});
        typeof(MatchSim).GetMethod("AiReshaped",StateFields)!.Invoke(sim,new[]{squad});
        Expect((double)Read(mover,"LinkChangedAt")==42&&(int)Read(squad,"SupportFor")==-1,"YZ yer değişimi");
        // YZ-YZ maçının gerçek oyuncu süreleriyle sonuç işleme.
        var first=home.Familiarity.Clone();var second=away.Familiarity.Clone();
        var game=new MatchSim(world);game.Begin(a,b,seed);
        while(game.Step())if((double)Read(game,"_tm")==1800)game.ApplyTactic(0,other,level);
        var report=game.Report;
        Expect(report.Usage[0].StyleSec.Count(x=>x>0)>=2,"Birden çok stilin süresi");
        typeof(GameSession).GetMethod("ApplyResult",StateFields)!.Invoke(session,new object[]{m,report});
        for(int side=0;side<2;side++)
        {
            var before=side==0?first:second;
            var c=side==0?home:away;
            var use=report.Usage[side];
            foreach(var area in TacticFamiliarity.Areas)
            {
                double[] sec=area==FamArea.Formation?use.FormSec:area==FamArea.Mentality?use.MentSec:use.StyleSec;
                for(int i=0;i<before.CountOf(area);i++)
                {
                    double actual=c.Familiarity.Values(area)[i]-before.Values(area)[i];
                    Expect(Math.Abs(actual-cfg.FamMatchGain*sec[i]/use.TotalSec)<1e-8,"Süre payı "+area);
                }
            }
            Log("match",side,use.TotalSec,c.Familiarity.Style.Sum()-before.Style.Sum());
            Expect(c.AiStyleFam.SequenceEqual(c.Familiarity.Style),"Maç sonrası stil");
            Day(c,world.Calendar.DayIndex);
        }

        // Aynı kulüp, aynı hoca ve katılım. İnsan ve otomatik plan aynı çalışmayı seçiyor.
        var plan=home.Tactic;
        int shape=home.Familiarity.IndexOf(plan.Lineup);
        Expect(shape>=0,"Kayıtlı diziliş");
        int day=Enumerable.Range(10,100).First(d=>!session.IsMatchDay(home.Id,d));
        home.Training.Set(day,TrainingSession.Tactical,TrainingSession.Rest);
        var old=home.Familiarity.Clone();
        Day(home,day);
        var learned=home.Familiarity.Clone();
        double increment=learned.Of(plan)-old.Of(plan);
        Expect(increment>0,"Otomatik plan");
        foreach(var area in TacticFamiliarity.Areas)old.Values(area).CopyTo(home.Familiarity.Values(area),0);
        home.IsHuman=true;
        home.Training.SetWork(day,0,0,new TacticalWork{Form=shape,Style=(int)plan.Style,Ment=(int)plan.Mentality,Src=1});
        Day(home,day);
        home.IsHuman=false;
        Expect(Equal(learned,home.Familiarity),"Aynı çalışma farklı kazanım");
        Log("session",day,increment,home.Familiarity.Of(plan)-old.Of(plan));
        int md=day+1;
        world.Friendlies.Add(new Match{HomeClubId=home.Id,AwayClubId=away.Id,Date=world.Settings.SeasonStart.AddDays(md),Competition=CompetitionKind.Friendly});
        home.Training.Set(md,TrainingSession.Tactical,TrainingSession.Tactical);
        Expect(session.IsMatchDay(home.Id,md),"Maç günü");
        Day(home,md);var expected=learned.Clone();expected.EndDay(cfg.FamDecayPerDay);
        Expect(Equal(expected,home.Familiarity),"Maç günü seans kazancı");
        Log("noDouble",md,learned.Of(plan),expected.Of(plan));

        // Yapay eski kayıt: isim ve oyuncu listesi aynı, sadece beş eski stil dolu.
        var legacy=fixtures[2].A;
        foreach(var area in TacticFamiliarity.Areas)
        {
            Array.Clear(legacy.Familiarity.Values(area));
            Array.Clear(legacy.Familiarity.Floors(area));
        }
        double[] historic={89,65,51,78,93};
        historic.CopyTo(legacy.AiStyleFam,0);
        var testMatch=new Match{HomeClubId=legacy.Id,AwayClubId=away.Id,Date=m.Date,Competition=CompetitionKind.Friendly};
        var snap=session.MatchInputs(testMatch).home;
        Expect(!legacy.Familiarity.IsSet&&snap.Fam.Style.SequenceEqual(historic),"Eski kayıt önizlemesi");
        AiTactics.InitStyleFamiliarity(world,legacy);
        Expect(Equal(snap.Fam,legacy.Familiarity),"Eski kayıt geçişi");
        var reloaded=SaveGame.FromBytes(SaveGame.ToBytes(session,0),out _).World;
        foreach(var c in world.Clubs)
        {
            var loaded=reloaded.GetClub(c.Id);
            Expect(Equal(c.Familiarity,loaded.Familiarity)&&c.AiStyleFam.SequenceEqual(loaded.AiStyleFam),"Kayıt turu "+c.Id);
        }
        Log("reload",world.Clubs.Count(),historic.Sum(),reloaded.GetClub(legacy.Id).Familiarity.Style.Sum());

        // Üç yıllık kontrollü öğrenme çizgisi. Haftada bir çalışma ve bir maç.
        var curve=first.Clone();
        for(int d=0;d<1095;d++)
        {
            int option=d<365?0:d<730?1:0;
            if(d%7==0)foreach(var area in TacticFamiliarity.Areas)curve.Gain(area,option,cfg.FamSessionGain);
            if(d%7==3)
            {
                var use=new TacticUsage{TotalSec=5400};
                use.FormSec[option]=use.StyleSec[option]=use.MentSec[option]=5400;
                curve.AddMatch(use,cfg.FamMatchGain);
            }
            curve.EndDay(cfg.FamDecayPerDay);
            foreach(var area in TacticFamiliarity.Areas)
                Expect(curve.Values(area).Select((v,i)=>v>=curve.Floors(area)[i]&&v<=100).All(v=>v),"Taban / tavan");
            double one=curve.Combined(0,(TacticStyle)0,(Mentality)0),two=curve.Combined(1,(TacticStyle)1,(Mentality)1);
            if(d==364||d==729||d==1094)Expect(option==0?one>two:two>one,"Taktik değişimi");
            Log("day",d+1,one,two);
        }
    }
}
