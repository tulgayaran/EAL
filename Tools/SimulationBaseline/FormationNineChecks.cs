using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    private static void FormationTargets(MatchSim sim,int side,string shape)
    {
        var t=((object[])Read(sim,"_t"))[side];
        var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().Where(q=>(int)Read(q,"Team")==side).ToArray();
        object At(string code)=>all.Single(p=>(string)Read(p,"Slot")==code);
        void Place(string code,double x,double y=34)
        {
            Set(At(code),"X",side==0?x:105-x);
            Set(At(code),"Y",side==0?y:68-y);
        }
        var readUnit=typeof(MatchSim).GetNestedType("UnitShape",BindingFlags.NonPublic)!.GetMethod("Read")!;
        var move=typeof(MatchSim).GetMethod("UnitPosition",StateFields|BindingFlags.Static)!;
        (double x,double y) Target(string code,double x,double y,bool attack=true,double bx=52,double by=14,
            bool recovery=false,string? arriving=null,double limit=85)
        {
            object?[] args={At(code),readUnit.Invoke(null,new object[]{t,bx}),attack,bx,by,limit,24.0,
                recovery,arriving==null?null:At(arriving),x,y};
            move.Invoke(null,args);
            return ((double)args[9]!, (double)args[10]!);
        }
        void Verify(bool ok,string name)=>Expect(ok,$"{shape} / {side} / {name}");
        if(shape=="4-1-4-1")
        {
            Place("DMC",30);Place("MCL",43);Place("MCR",43);Place("STC",76);
            Verify(Target("MCL",48,22).x>48 && Target("MCR",48,46).x==48,"tek iç oyuncu");
            Verify(Target("MCL",48,22,limit:49).x<=49,"pas sınırı");
            Verify(Target("MCL",48,22,arriving:"MCR").x==48,"ikinci koşu yok");
            var wait=typeof(MatchSim).GetMethod("WaitForSupport",StateFields|BindingFlags.Static)!;
            bool NeedsLink(double x)=>(bool)wait.Invoke(sim,new[]{At("STC"),readUnit.Invoke(null,new object[]{t,x}),x,At("ML")})!;
            var others=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>()
                .Where(q=>(int)Read(q,"Team")!=side).ToArray();
            void Block(object q,double y)
            {
                Set(q,"X",side==0?62.0:43.0);Set(q,"Y",side==0?y:68-y);
                Set(q,"VX",0.0);Set(q,"VY",0.0);
            }
            Place("ML",57);
            foreach(var q in others) Block(q,6);
            Verify(!NeedsLink(57),"açık ara pas yolu");
            Block(others[1],34);
            Verify(NeedsLink(57) && !NeedsLink(64),"kapalı hat ve pas mesafesi");
            Verify(Target("STC",76,34).x<76,"yalnız forvet yaklaşır");
            Place("MCR",65);
            Verify(!NeedsLink(57),"yakın destek koşuyu serbest bırakır");
            Verify(Target("STC",76,34).x==76,"bağlantı varsa derinlik");
            Place("DMC",56);
            Verify(Target("MCL",48,22).x==48,"perde yok");
        }
        if(shape=="4-3-3")
        {
            Place("WR",60,57);Place("WL",60,11);Place("MCR",34);Place("MCL",34);
            var weak=Target("DR",37,60,bx:30);
            Verify(weak.x<37 && weak.y<60 && Target("DL",37,8,bx:30)==(37,8),"ters bek geride");
            var settled=Target("DR",50,60,bx:58);
            Verify(settled.x==50 && settled.y<60,"yerleşik hücum");
            Verify(Target("WL",41,13,false).x<41 && Target("WL",41,13,false,recovery:true).x==41,"blok ve geçiş");
            Verify(Target("DMC",24,34,false,29).x>24,"derin savunma");
            int slot=Array.FindIndex(Lineup.Pitch,q=>q.Code=="DR");
            Verify(((MatchTeamInput)Read(t,"In")).Tactic.Roles.Set(slot,RolePlan.Encode(PlayerRole.WingBack,RoleDuty.Attack)),"özel rol");
            Verify(Target("DR",37,60,bx:30)==(37,60),"özel rol önceliği");
        }
        if(shape=="4-3-1-2")
        {
            Place("MC",40);
            Verify(Target("DL",44,14).x>44 && Target("DR",44,54).x==44,"tek bek");
            Verify(Target("MC",51,34).x<51,"elmasın tabanı");
            Place("MC",52);
            Verify(Target("DL",44,14).x==44,"emniyet yok");
        }
        if(shape=="3-4-3")
        {
            Place("ML",37,7);
            var free=Target("STL",66,19);
            Place("ML",64,7);
            Verify(free.y<19 && Target("STL",66,19).y>free.y,"boş ve dolu koridor");
        }
        if(shape=="3-5-2" || shape=="5-3-2")
        {
            if(shape=="3-5-2")Place("DMC",38);
            Place("WBL",52,10);
            Verify(Target("DCL",33,24,false,by:8).y<24 && Target("DCR",33,44,false,by:8).y==44,"dış stoper");
            Place("WBL",34,10);
            Verify(Target("DCL",33,24,false,by:8).y==24,"bek dönmüş");
            var far=Target("WBR",36,55,false,recovery:true);
            Verify(shape=="5-3-2"?far.x<36 && far.y<55:far==(36,55),"ters bek kademesi");
            if(shape=="3-5-2"){
                Place("DMC",60);
                Verify(Target("WBR",36,55,false,recovery:true).x<36,"ön libero ileride");
            }
            else Verify(Target("MC",41,34).x>41,"merkez bağlantısı");
        }
    }

    // Aynı başlangıç oyuncularını yeniden yerleştir. Ölçümler yalnızca ilk 11
    // sahadayken yapılır. Çizgiler forma numarasından değil konumlardan çıkarılır.
    public void FormationsNine(TextWriter output)
    {
        var custom = new[]{"GK","DR","DCR","DCL","DL","DMR","MCL","MC","WR","AMCL","STC"};
        var shapes = Lineup.Formations.Append((name:"custom",slots:custom)).ToArray();
        string[] phases={"build","advance","final","regain","loss","press","recover","block","deep"};
        var jobs=(from n in Enumerable.Range(0,count) from shape in shapes select (n,shape)).ToArray();
        var results=new string[jobs.Length];
        var inputs=jobs.Select(job=>{
            var (owner,other)=fixtures[job.n%fixtures.Length];
            MatchTeamInput Make(SuperLig.Core.Model.Club club,string[] slots)
            {
                var basis=starters[club.Id];
                var lu=basis.Copy();
                if (!basis.OccupiedCodes.ToHashSet().SetEquals(slots))
                    foreach(var item in Lineup.Refit(world,basis.Slots.Where(e=>Lineup.IsPitchCode(e.Value)),slots))
                        lu.Slots[item.Key]=item.Value;
                Expect(lu.StarterCount==11 && slots.All(c=>lu.PlayerAt(c)!=null) &&
                    basis.Slots.Keys.Where(basis.IsStarter).All(lu.IsStarter),"Dizilişte ilk 11");
                var t=Team(club,lu);
                t.Tactic.Style=TacticStyle.ControlPossession;
                t.Tactic.Mentality=Mentality.Balanced;
                return t;
            }
            return (Make(owner,job.shape.slots),Make(other,Lineup.Formations.Single(x=>x.name=="4-2-3-1").slots));
        }).ToArray();
        Parallel.For(0,jobs.Length,Workers,j=>{
            var (n,shape)=jobs[j];
            int side=(n/2)%2, seed=198901+n;
            var (team,other)=inputs[j];
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Begin(side==0?team:other,side==0?other:team,seed);
            if(n==0)
            {
                // Her iki yönde özdeş konumları ayrı maç kopyalarında kur.
                for(int i=0;i<2;i++)
                {
                    var copy=Team(fixtures[0].A,team.Lineup.Copy());
                    copy.Tactic.Style=TacticStyle.ControlPossession;
                    copy.Tactic.Mentality=Mentality.Balanced;
                    var opponent=Team(fixtures[0].B,other.Lineup.Copy());
                    var probe=new MatchSim(world);
                    probe.Begin(i==0?copy:opponent,i==0?opponent:copy,seed);
                    FormationTargets(probe,i,shape.name);
                }
            }
            var ids=sim.FrameIds.Select((id,k)=>(id,k)).ToDictionary(x=>x.id,x=>x.k);
            var slots=shape.slots.Where(c=>c!="GK").ToArray();
            var ix=slots.Select(c=>ids[team.Lineup.PlayerAt(c)!.Value]).ToArray();
            int[] flank=Enumerable.Range(0,10).Where(i=>Lineup.Slot(slots[i]).Col is 0 or 4).ToArray();
            int[] strikers=Enumerable.Range(0,10).Where(i=>Lineup.Slot(slots[i]).Row==0).ToArray();
            var ts=((object[])Read(sim,"_t"))[side];
            var sum=new double[9,14];var xs=new double[10];var ys=new double[10];var sorted=new double[10];
            int previous=-1;double change=-100;
            bool analyse=true;
            do {
                if(sim.Frames.Count==0)continue;
                var f=sim.Frames.Last();sim.Frames.Clear();
                if(!analyse)continue;
                if(f.Dead){previous=-1;change=-100;continue;}
                if(f.Holder<0)continue;
                for(int i=0;i<10;i++)
                {
                    if(!Present(f,ix[i])){analyse=false;break;}
                    sorted[i]=xs[i]=side==0?f.X[ix[i]]:105-f.X[ix[i]];
                    ys[i]=side==0?f.Y[ix[i]]:68-f.Y[ix[i]];
                }
                if(!analyse)continue;
                bool us=team.Lineup.Slots.ContainsKey(f.Holder);
                int who=us?side:1-side;
                if(previous>=0&&who!=previous)change=f.T;
                previous=who;
                double x=side==0?f.BallX:105-f.BallX;
                double since=f.T-change;
                int phase=us ? since<4?3:x<35?0:x<70?1:2 : since<1?4:since<4?
                    (Read(ts,"Press1")!=null && !(bool)Read(ts,"Regrouping")?5:6):x<30?8:7;
                var s=sum;int a=phase;
                s[a,0]++;
                s[a,1]+=ys.Max()-ys.Min();
                s[a,2]+=ys.Count(v=>Math.Abs(v-34)<12);
                s[a,3]+=flank.Average(i=>xs[i]);
                s[a,4]+=strikers.Max(i=>ys[i])-strikers.Min(i=>ys[i]);
                double nearest=105;
                foreach(int k in strikers)for(int i=0;i<10;i++)
                    if(!strikers.Contains(i)) nearest=Math.Min(nearest,Math.Sqrt(Math.Pow(xs[i]-xs[k],2)+Math.Pow(ys[i]-ys[k],2)));
                s[a,5]+=nearest;
                s[a,6]+=xs.Count(v=>v<x-3);
                s[a,7]+=flank.Count(i=>Math.Abs(ys[i]-34)>20 && xs[i]>=x-15);
                Array.Sort(sorted);
                s[a,8]+=(sorted[0]+sorted[1])/2;
                // Bir hat sayılabilmesi için hatlar arası boşluk en az 3 m
                // olmalı ve aynı hattın içindeki boşluklardan büyük olmalı.
                bool Lines(int cut1,int cut2,int cut3=0)
                {
                    double gap=105,inner=0;
                    for(int i=1;i<10;i++){
                        double d=sorted[i]-sorted[i-1];
                        if(i==cut1||i==cut2||i==cut3)gap=Math.Min(gap,d);
                        else inner=Math.Max(inner,d);
                    }
                    return gap>=3 && gap>inner;
                }
                if(Lines(3,5))s[a,9]++;
                if(Lines(2,5))s[a,10]++;
                if(Lines(4,5,9))s[a,11]++;
                if(Lines(4,9))s[a,12]++;
                if(Lines(5,8))s[a,13]++;
            } while(sim.Step());
            var r=sim.Report;CheckStats(r,seed);
            var st=r.Stats[side];var against=r.Stats[1-side];
            var lines=new List<string>();
            for(int a=0;a<9;a++)
            {
                if(sum[a,0]==0)continue;
                var values=string.Join(",",Enumerable.Range(0,14).Select(i=>sum[a,i].ToString("F3",System.Globalization.CultureInfo.InvariantCulture)));
                lines.Add(FormattableString.Invariant($"{shape.name},{side},{seed},{phases[a]},{values},{st.Shots},{against.Shots},{st.Xg:F4},{against.Xg:F4},{st.Offsides+against.Offsides}"));
            }
            Expect(sum[1,0]>0 && sum[7,0]>0,"Hücum ve savunma örnekleri");
            results[j]=string.Join(Environment.NewLine,lines);
        });
        output.WriteLine("shape,side,seed,phase,frames,width,centre,flankX,frontWidth,linkGap,behind,wideSupport,backX,325,235,4141,451,532,shots,against,xg,xga,offside");
        foreach(var line in results)output.WriteLine(line);
    }
}
