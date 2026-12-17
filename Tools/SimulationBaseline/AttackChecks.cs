using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Hedefleri değil, açık oyunda gerçekleşen yerleşimi iki takım için say.
    public void BoxChecks(TextWriter output)
    {
        var games=Enumerable.Range(0,count).Select(i=>(a:Team(fixtures[i%fixtures.Length].A),b:Team(fixtures[i%fixtures.Length].B))).ToArray();
        var results=new string[count];
        Parallel.For(0,count,Workers,i=>{
            var sim=new MatchSim(world){KeepFrames=true};
            int seed=41001+i;
            var report=sim.Play(games[i].a,games[i].b,seed);
            var ids=sim.FrameIds.Select((id,j)=>(id,j)).ToDictionary(z=>z.id,z=>z.j);
            var team=report.Players.ToDictionary(z=>z.PlayerId,z=>z.Team);
            var sides=new[]{0,1}.Select(t=>report.Players.Where(p=>p.Team==t && p.Slot!="GK")
                .Select(p=>ids[p.PlayerId]).ToArray()).ToArray();
            int wide=0,near=0,far=0,pair=0,cutback=0,all=0,cover=0;
            foreach(var f in sim.Frames)
            {
                if(f.Dead || f.Kick || !team.TryGetValue(f.Holder,out int t))continue;
                double X(double x)=>t==0?x:105-x;
                double bx=X(f.BallX);
                if(bx<=76 || Math.Abs(f.BallY-34)<=14)continue;
                wide++;
                bool n=false,a=false,c=false;int behind=0;
                foreach(int j in sides[t])
                {
                    if(f.X[j]<0 || j==ids[f.Holder])continue;
                    double x=X(f.X[j]),y=(f.Y[j]-34)*Math.Sign(f.BallY-34);
                    if(x>=88.5 && y>=0 && y<=10)n=true;
                    if(x>=88.5 && y<0 && y>=-12)a=true;
                    if(x>=77 && x<88.5 && x<=bx-1 && Math.Abs(y)<=10)c=true;
                    if(x<bx-10)behind++;
                }
                if(n)near++;if(a)far++;if(n && a)pair++;
                if(c)cutback++;if(c && n && a)all++;if(behind>=3)cover++;
            }
            results[i]=$"{seed},{wide},{near},{far},{pair},{cutback},{all},{cover}";
        });
        output.WriteLine("seed,wideHeld,near,far,both,cutback,allThree,threeBehind");
        foreach(string row in results)output.WriteLine(row);
    }

    // Aynı sahneyi iki yönde ve farklı başlangıç noktalarından kur. Takımlar maç kopyalarıdır.
    public void AttackChecks(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=71001+n;
            double dir=team==0?1:-1;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            double offset=(n+0.5)/count-0.5;
            var sim=new MatchSim(world);
            var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
            object ball=null!,own=null!,opp=null!;
            object[] all=Array.Empty<object>();
            object At(int t,string slot)=>all.Single(p=>(int)Read(p,"Team")==t && (string)Read(p,"Slot")==slot);
            object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Place(object p,double x,double y,double vx=0,double vy=0)
            {
                Set(p,"X",X(x));Set(p,"Y",Y(y));Set(p,"TX",X(x));Set(p,"TY",Y(y));
                Set(p,"X0",X(x));Set(p,"Y0",Y(y));Set(p,"VX",dir*vx);Set(p,"VY",dir*vy);
                Set(p,"SVX",dir*vx);Set(p,"SVY",dir*vy);Set(p,"NextDecision",20.0);
                Set(p,"ReqCd",50.0);Set(p,"ShakeCd",50.0);Set(p,"Energy",95.0);
                Set(p,"FaceX",dir);Set(p,"FaceY",0.0);
            }
            void Skill(object p,Attr attr,int value)
            {
                var copy=((Attributes)Read(p,"A")).Clone();
                copy[attr]=value*5;Set(p,"A",copy);
            }
            object Start(string slot,double x,double y)
            {
                sim=new MatchSim(world);sim.Begin(a,b,seed);
                Set(sim,"_tm",20.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var sides=(object[])Read(sim,"_t");own=sides[team];opp=sides[1-team];
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in all)Place(q,(int)Read(q,"Team")==team?5:98,5);
                var h=At(team,slot);Place(h,x,y);Set(h,"ReceivedAt",18.0);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",team);Set(ball,"X",X(x));Set(ball,"Y",Y(y));
                Set(Read(own,"D"),"Forward",0.7);
                return h;
            }
            var values=new Dictionary<string,(double a,double b)>();
            void Record(string scene,double v,double u=0)
            {
                Expect(double.IsFinite(v) && double.IsFinite(u),scene);
                values.Add(scene,(v,u));
                output.WriteLine($"{team},{seed},{scene},{v:F6},{u:F6}");
            }

            var passer=Start("MCL",45,30);
            var r=At(team,"STC");var m=At(1-team,"DCL");
            Place(r,56+offset,30,4);
            double Option()=>(double)Call("RunOption",passer,r,X(65),Y(30),opp);
            Record("ready",Option());
            Set(passer,"NextDecision",22.2);Record("late",Option());
            Set(passer,"NextDecision",20.65);Set(passer,"FaceX",-dir);
            Set(passer,"ReceivedFrom",1);Set(passer,"ReceivedAt",19.8);Set(passer,"HeavyTouch",1.0);
            Place(m,43.6,30);Record("awkward",Option());
            Set(passer,"HeavyTouch",0.0);Set(passer,"NextDecision",20.0);Set(passer,"FaceX",dir);
            Place(m,51,30);Record("closed",Option());Place(m,98,5);

            var mate=At(team,"MCR");
            Place(mate,60,26,0,4);Set(mate,"ReqUntil",22.5);
            Set(mate,"ReqX",X(60));Set(mate,"ReqY",Y(37));
            Record("crossing",Option());
            Place(mate,60,19,0,2);Record("staggered",Option());
            Place(mate,60,21,4);Set(mate,"ReqX",X(68));Set(mate,"ReqY",Y(21));
            Record("parallel",Option());

            foreach(string scene in new[]{"depthReady","depthWait","depthFast","depthNovice","depthExpert"})
            {
                var h=Start("MCL",52,34);
                var p=At(team,"STC");
                Place(p,70+offset,34,scene=="depthWait"?0:5.5);
                foreach(var q in all)if((int)Read(q,"Team")!=team)Place(q,74,7);
                Set(h,"NextDecision",scene=="depthReady"?20.0:21.2);
                Set(p,"RunErr",0.0);
                int skill=scene=="depthNovice"?5:scene=="depthExpert"?18:12;
                Skill(p,Attr.OffTheBall,skill);Skill(p,Attr.Anticipation,skill);
                Call("Behave");
                Expect(((IList)Read(own,"Runners")).Contains(p),"Koşucu seçilmedi "+scene);
                double target=X((double)Read(p,"TX"));
                Call("Move");Record(scene,target,X((double)Read(p,"X")));
            }

            foreach(string scene in new[]{"marked","unmarked","noPartner","poorTeam","blockedSpace"})
            {
                Start("WL",83,10);
                var st=At(team,"STC");var mc=At(team,"MCR");
                Place(st,88+offset,34);Place(mc,scene=="noPartner"?52:76,35);
                Place(At(team,"MCL"),70,20);
                Skill(st,Attr.Teamwork,scene=="poorTeam"?3:18);Skill(mc,Attr.OffTheBall,16);
                if(scene!="unmarked")Place(At(1-team,"DCL"),89.6+offset,34);
                if(scene=="blockedSpace")Place(At(1-team,"DCR"),85,41);
                Call("Behave");
                Record(scene,(double)Read(st,"RawTY2"),(double)Read(mc,"RawTX2"));
                if(scene is "marked" or "poorTeam")
                {
                    var marker=At(1-team,"DCL");
                    for(int tick=1;tick<=3;tick++)
                    {
                        Call("Move");Set(sim,"_tm",20+tick*MatchSim.Dt);Call("Behave");
                    }
                    Record(scene+"Move",Y((double)Read(st,"Y"))-34,Y((double)Read(marker,"Y"))-34);
                }
            }

            foreach(string scene in new[]{"aligned","triangle","closing"})
            {
                var h=Start("MCL",45,34);var p=At(team,"MCR");
                Place(p,58,34+offset);
                Set(p,"SupportHolder",((Player)Read(h,"P")).Id);Set(p,"SupportRole",2);
                Set(p,"SupportX",61.0);Set(p,"SupportY",34.0);Set(p,"SupportUntil",22.0);
                var point=scene=="aligned"?(53.0,34.0):(45.0,46.0);
                if(scene=="closing")Place(At(1-team,"DCL"),61,39,0,-5.5);
                var taken=new List<(double,double)>{point};
                var (x,y)=((double,double))Call("SupportPoint",p,h,own,opp,60.0,34.0,2,taken,78.0);
                double triangle=(double)Call("Triangle",h,X(x),Y(y),X(point.Item1),Y(point.Item2),opp);
                Record(scene,triangle,Math.Sqrt((x-61)*(x-61)+(y-34)*(y-34)));
            }

            foreach(string scene in new[]{"left","right","early","defensive","line","covered"})
            {
                bool left=scene!="right";
                var h=Start(left?"WL":"WR",scene=="early"?76:86,left?9:59);
                var st=At(team,"STC");var far=At(team,left?"WR":"WL");
                var mc=At(team,left?"MCL":"MCR");var other=At(team,left?"MCR":"MCL");
                Place(st,84+offset,34);Place(far,80,left?47:21);Place(mc,75,left?24:44);
                Place(other,66,left?41:27);
                if(scene=="defensive")Set(Read(own,"D"),"Forward",0.25);
                if(scene=="line")foreach(var q in all)if((int)Read(q,"Team")!=team)Place(q,89,6);
                if(scene=="covered")Place(At(1-team,"DCL"),92,30);
                Call("Behave");
                void Target(string role,object p)=>Record(scene+role,(double)Read(p,"RawTX2"),(double)Read(p,"RawTY2"));
                Target("Near",st);Target("Far",far);Target("Edge",mc);Target("Cover",other);
            }

            double A(string key)=>values[key].a;
            double B(string key)=>values[key].b;
            Expect(A("ready")>0 && A("late")==0 && A("awkward")==0 && A("closed")==0,"Pasörün hazırlığı veya pas koridoru");
            Expect(A("depthReady")>74 && A("depthFast")<A("depthWait") && A("depthExpert")<A("depthNovice")
                && A("depthNovice")<74,"Çizgide koşu zamanlaması");
            Expect(A("marked")>34 && B("marked")>=89 && A("unmarked")<34 && A("noPartner")<34
                && A("poorTeam")<34 && A("blockedSpace")<34,"Santrforun alan açması");
            Expect(A("crossing")==0 && A("staggered")>0 && A("parallel")>0,"Koşu koridoru ve buluşma zamanı");
            Expect(A("aligned")>0 && B("aligned")>0 && A("triangle")>0 && B("triangle")==0
                && B("closing")>0,"Pas üçgeni veya destek kararının yenilenmesi");
            Expect(B("leftNear")<34 && B("leftFar")>34 && B("rightNear")>34 && B("rightFar")<34
                && A("earlyNear")<96 && A("earlyFar")<96,"Yakın ve uzak direk koşuları");
            Expect(A("lineNear")<89 && A("lineFar")<89 && Math.Abs(B("coveredNear")-B("leftNear"))>2,
                "Ofsayt çizgisi veya kalabalık direk");
            bool Cutback(string scene)=>new[]{"Edge","Cover"}.Any(s=>A(scene+s)>=77 && A(scene+s)<=85
                && Math.Abs(B(scene+s)-34)<9);
            Expect(Cutback("left") && Cutback("right") && !Cutback("defensive"),"Geriye pas ve talimat");
            foreach(bool lost in new[]{false,true})
            {
                var h=Start("MCL",45,30);var first=At(team,"MCR");var third=At(team,"WL");
                Place(first,41,30);Place(third,46,41);
                Set(third,"ReqCd",0.0);Set(h,"NextDecision",22.0);Set(h,"ReceivedAt",20.0);
                Call("ThirdMan",first,h);
                Expect(Read(own,"ThirdRunner")==null,"Pasör hazır olmadan üçüncü koşu başladı");
                Set(sim,"_tm",21.0);
                if(lost) {Set(ball,"LastTeam",1-team);Set(ball,"Holder",At(1-team,"MCL"));}
                Call("Behave");
                Expect(Read(own,"ThirdRunner")==(lost?null:third),"Ertelenen üçüncü koşu yanlış zamanda başladı");
            }
        }
    }
}
