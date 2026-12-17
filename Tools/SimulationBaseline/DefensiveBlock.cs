using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Birinci takım savunurken aynı maçları üç markaj talimatıyla karşılaştır.
    public void DefensiveUnits(TextWriter output)
    {
        var jobs=Enumerable.Range(0,3*count).Select(i=>{
            var (h,a)=fixtures[(i/3)%fixtures.Length];
            var side=Team(h);int level=2*(i%3-1);
            side.Tactic.Set(Instruction.Marking,level);
            return (side,opp:Team(a),level,seed:81001+i/3);
        }).ToArray();
        var result=new string[jobs.Length];
        Parallel.For(0,jobs.Length,Workers,i=>{
            var job=jobs[i];var sim=new MatchSim(world){KeepFrames=true};
            var report=sim.Play(job.side,job.opp,job.seed);
            var ids=sim.FrameIds.Select((id,j)=>(id,j)).ToDictionary(x=>x.id,x=>x.j);
            var us=report.Players.Where(q=>q.Team==0 && q.Slot!="GK").Select(q=>ids[q.PlayerId]).ToArray();
            var them=report.Players.Where(q=>q.Team==1 && q.Slot!="GK").Select(q=>ids[q.PlayerId]).ToArray();
            var back=report.Players.Where(q=>q.Team==0 && q.Slot is "DL" or "DR" or "DCL" or "DCR")
                .Select(q=>ids[q.PlayerId]).ToHashSet();
            var mid=report.Players.Where(q=>q.Team==0 && q.Slot is "MCL" or "MCR").Select(q=>ids[q.PlayerId]).ToHashSet();
            int held=0,marks=0,receivers=0,close=0,shape=0,wideGap=0;
            double dist=0,gaps=0;
            foreach(var f in sim.Frames)
            {
                if(f.Dead || f.Kick || !ids.TryGetValue(f.Holder,out int b) || !them.Contains(b) || f.BallX>60)continue;
                held++;
                double bx=0,mx=0;int bn=0,mn=0;
                foreach(int j in us)
                {
                    if(f.X[j]<0)continue;
                    if(f.Role[j]==4)marks++;
                    if(f.Role[j] is 1 or 2 or 10)continue;
                    if(back.Contains(j)){bx+=f.X[j];bn++;}
                    if(mid.Contains(j)){mx+=f.X[j];mn++;}
                }
                if(bn>=2 && mn>0)
                {
                    double gap=mx/mn-bx/bn;
                    shape++;gaps+=gap;
                    if(gap>18)wideGap++;
                }
                foreach(int j in them)
                {
                    if(f.X[j]<0 || f.X[j]>=40 || j==b)continue;
                    double d2=double.MaxValue;
                    foreach(int k in us)
                    {
                        if(f.X[k]<0)continue;
                        double x=f.X[j]-f.X[k],y=f.Y[j]-f.Y[k];
                        d2=Math.Min(d2,x*x+y*y);
                    }
                    receivers++;dist+=Math.Sqrt(d2);
                    if(d2<9)close++;
                }
            }
            Expect(receivers>0 && shape>0,"Savunma mesafesi örneği yok");
            result[i]=$"{job.level},{job.seed},{held},{marks},{receivers},{dist:F4},{close},{shape},{gaps:F4},{wideGap}";
        });
        output.WriteLine("marking,seed,held,marks,receivers,distSum,within3,shapeSteps,gapSum,gapOver18");
        foreach(var row in result)output.WriteLine(row);
    }

    // Tüm konumlar savunan takımın bakışında. Sadece maç kopyalarını değiştir.
    public void DefensiveBlock(TextWriter output)
    {
        output.WriteLine("team,seed,scene,value,other");
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=81001+n;
            double dir=team==0?1:-1;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            double offset=(n+0.5)/count-0.5;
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
            }
            void Start(double x,double y,double press=0.5,double cp=0.5)
            {
                sim=new MatchSim(world);sim.Begin(a,b,seed);
                Set(sim,"_tm",20.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var sides=(object[])Read(sim,"_t");own=sides[team];opp=sides[1-team];plan=Read(own,"D");
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in all)Place(q,(int)Read(q,"Team")==team?5:98,5);
                h=At("MCL",1-team);Place(h,x,y);Set(h,"ReceivedAt",18.0);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",1-team);Set(ball,"X",X(x));Set(ball,"Y",Y(y));
                Set(plan,"Press",press);Set(plan,"CounterPress",cp);Set(plan,"Mark",0.5);
            }
            var data=new Dictionary<string,(double a,double b)>();
            void Record(string name,double v,double u=0)
            {
                Expect(double.IsFinite(v)&&double.IsFinite(u),name);
                data.Add(name,(v,u));output.WriteLine($"{team},{seed},{name},{v:F8},{u:F8}");
            }

            foreach(bool cover in new[]{false,true})
            {
                Start(52,34,0.8,0.9);
                Place(At("MCL"),51,34);Place(At("DCL"),39+offset,34);
                if(cover)Place(At("DCR"),33,39);
                bool supported=(bool)Call("CounterSupport",own,X(52),Y(34));
                Record(cover?"covered":"alone",supported?1:0);
            }
            foreach(bool moving in new[]{false,true})
            {
                Start(70,34,0.8,0.9);
                var ch=At("MCR");Place(ch,65,39);
                var exit=At("MCR",1-team);Place(exit,63,43,0,moving?4+offset:0);
                var s=Call("ScreenOutlet",ch,h,null!);
                Record(moving?"movingOutlet":"stillOutlet",(double)Read(s,"Item3"),Read(s,"Item1")==exit?1:0);
            }
            foreach(string tag in new[]{"zone","mixed","man"})
            {
                double mark=tag=="zone"?0.1:tag=="man"?0.9:0.5;
                Start(45,12,0.2);Set(plan,"Mark",mark);
                var left=At("DCL");var right=At("DCR");var player=At("STC",1-team);
                Place(left,24,27);Place(right,24,44);Place(player,23,40+offset);
                Skill(left,Attr.Marking,18);Skill(right,Attr.Marking,18);
                ((IDictionary)Read(own,"Marks"))[left]=player;
                Call("Behave");
                var marks=(IDictionary)Read(own,"Marks");
                Record(tag+"Duty",marks[left]==player?1:0,marks[right]==player?1:0);

                Start(50,34);Set(plan,"Mark",mark);
                player=At("MCR",1-team);Place(player,37,34);Place(At("DCL"),36,34);
                Call("Pass",h,player,false,false);
                double dx=X((double)Read(ball,"FX1"))-37,dy=Y((double)Read(ball,"FY1"))-34;
                Record(tag+"Pass",Math.Sqrt(dx*dx+dy*dy));
            }

            foreach(string tag in new[]{"spread","compact","weakSide","noSwitch","narrow","switchWatch"})
            {
                Start(58,9,0.35);
                var mid=At("MCR");var fb=At("DR");
                Place(At("MCL"),57,9);Place(mid,43,42);Place(fb,28,52);
                Place(At("DCL"),25,26);Place(At("DCR"),26,38);Place(At("DL"),27,10);
                Set(own,"ShapeShift",10.0);Set(own,"ShapeSide",-7.0);
                if(tag is "weakSide" or "narrow")Place(At("WL",1-team),37,tag=="narrow"?39:61);
                if(tag=="switchWatch")Place(At("WL",1-team),50,61);
                Skill(mid,Attr.Teamwork,tag=="spread"?4:18);
                Skill(mid,Attr.Positioning,tag=="spread"?4:18);
                Call("Behave");
                Record(tag,(double)Read(mid,"RawTX2"),(double)Read(fb,"RawTY2"));
            }

            foreach(string tag in new[]{"facing","turned","shut","slow","alert"})
            {
                Start(65,34,0.7);
                Set(plan,"Line",0.8);Set(own,"ShapeShift",35.0);
                var cb=At("DCR");
                Place(At("DL"),46,10);Place(At("DCL"),46,27);Place(cb,46,41);Place(At("DR"),46,58);
                Place(At("STC",1-team),48,29,tag=="slow"?0:-5+offset);
                Place(At("MCR"),tag=="shut"?64:57,34);
                Set(h,"FaceX",tag=="turned"?dir:-dir);Set(h,"FaceY",0.0);
                Skill(cb,Attr.Anticipation,tag=="alert"?18:4);
                Call("Behave");
                Record(tag,X((double)Read(cb,"TX")));
            }
            Expect(data["facing"].a<data["turned"].a && data["alert"].a<data["facing"].a
                && data["facing"].a<data["shut"].a && data["facing"].a<data["slow"].a,
                $"Savunma arkası riski {team}/{seed}: {data["facing"]}, {data["turned"]}, {data["shut"]}, {data["slow"]}, {data["alert"]}");

            foreach(string tag in new[]{"empty","switch","trapped","wall","split","passive"})
            {
                bool split=tag is "split" or "passive",wall=tag=="wall";
                Start(70,12,0.85,0.85);
                var r=At("MCR",1-team);
                double x=split?56:wall?64:68,y=split?12:wall?18:55;
                Place(r,x,y);
                if(tag is not ("empty" or "passive"))
                {
                    Place(At("MCL"),69,13+offset);Place(At("MCR"),67,12);
                    Set(At("MCL"),"Pressing",true);Set(At("MCR"),"Pressing",true);
                }
                else if(split){Place(At("MCL"),68,32);Place(At("MCR"),65,40);}
                Place(At("WL"),75,23);Place(At("WR"),77,38);Place(At("STC"),78,12);
                if(tag=="trapped")Place(At("DR"),67,54);
                Call("Pass",h,r,!split&&!wall,false);
                Set(ball,"FX1",X(x));Set(ball,"FY1",Y(y));Set(ball,"Receiver",r);
                Set(ball,"X",X(x));Set(ball,"Y",Y(y));
                Call("PressBeaten");
                Record(tag,sim.PressBreaks[1-team],(double)Read(At("WR"),"BeatenUntil")>20?1:0);
            }
            foreach(string tag in new[]{"carryFree","carryClosed","carryPassive","duelWon","duelCovered"})
            {
                Start(70,12,0.85,0.85);
                var p=At("MCL");Place(p,69,12+offset);Set(p,"Pressing",tag!="carryPassive");
                Place(At("MCR"),72,18);Place(At("WL"),75,23);Place(At("WR"),77,38);Place(At("STC"),78,12);
                if(tag is "carryClosed" or "duelCovered")Place(At("DR"),65,13);
                Call("TrackPassed",h);Place(h,67,12);
                if(tag is "duelWon" or "duelCovered")
                {
                    Set(p,"BeatenUntil",21.0);
                    Call("StartPursuit",p,h);
                }
                else Call("TrackPassed",h);
                Record(tag,sim.PressBreaks[1-team]);
            }
            foreach(string tag in new[]{"regain","beaten","unsupported","regroup"})
            {
                Start(68,34,0.8,tag=="regroup"?0.2:0.9);
                Set(sim,"_turnoverAt",19.0);Set(own,"LostAt",19.0);
                var wing=At("WL");Place(wing,79,15);Set(wing,"TX",X(96));
                Place(At("MCL"),66,34);
                if(tag!="unsupported")Place(At("MCR"),63,33);
                if(tag=="beaten")
                {
                    Set(sim,"_pressBrokenTeam",1-team);Set(sim,"_pressBrokenAt",19.5);
                    Set(sim,"_pressBrokenFor",4.0);
                }
                Call("Behave");
                Record(tag,X((double)Read(wing,"TX")),(bool)Read(At("MCR"),"Pressing")?1:0);
                Record(tag+"Tackle",(bool)Call("CounterTackle",own,h)?1:0);
            }
            foreach(string tag in new[]{"steady","accelerate","turn","jog","turnFree","idle","idleFree"})
            {
                Start(65,34);
                bool turn=tag is "turn" or "turnFree",idle=tag is "idle" or "idleFree";
                var p=At("MCL");Place(p,48,34,tag=="steady"?5:turn||idle?0:2,turn?4:0);
                Set(p,"TX",X(idle?48:63));Set(p,"Sprint",true);Set(p,"Chase",true);Set(p,"Pressing",tag is not ("jog" or "idleFree" or "turnFree"));
                Call("Move");
                Record(tag,95-(double)Read(p,"Energy"),X((double)Read(p,"X"))-48);
            }
            foreach(string tag in new[]{"lowPress","highPress","early","late","tired","skilled","rash","front","rear"})
            {
                Start(68,34,tag=="lowPress"?0.1:0.9);
                var p=At("MCL");
                bool slow=tag is "lowPress" or "highPress";
                bool side=tag is "rear" or "front";
                if(side)
                {
                    Place(h,68,34,0,4);Place(p,68,tag=="rear"?32.5:35.5,0,4);
                }
                else Place(p,67,34,slow?0:7+offset);
                Set(p,"Pressing",true);Set(sim,"_tm",tag=="early"?20.0:1200.0);
                if(tag=="tired")Set(p,"Energy",24.0);
                foreach(var attr in new[]{Attr.Tackling,Attr.Decisions,Attr.Anticipation})
                    Skill(p,attr,tag=="skilled"?18:tag=="rash"?4:12);
                bool rear=(bool)Call("ChasingFromBehind",h,p,side?4.0:0.0);
                double foul=(double)Call("FoulChance",h,p,rear,false,false);
                var cards=Call("CardChances",h,p,MatchPhase.Create,rear);
                Record(tag,foul,(double)Read(cards,"Item2"));
                Record(tag+"Red",(double)Read(cards,"Item1"),rear?1:0);
            }
            double A(string key)=>data[key].a;
            double B(string key)=>data[key].b;
            Expect(A("alone")==0 && A("covered")==1,"Kademesiz stoper karşı pres desteği sayılamaz");
            Expect(B("movingOutlet")==1 && B("stillOutlet")==1 && A("movingOutlet")>A("stillOutlet"),"Hareketli çıkış pası");
            Expect(A("zoneDuty")==0 && B("zoneDuty")==1 && A("manDuty")==1 && B("manDuty")==0,"Bölge devri veya adam takibi");
            Expect(A("zonePass")==A("mixedPass") && A("manPass")==A("mixedPass"),"Talimat tek başına pası saptırdı");
            Expect(A("compact")+2<A("spread"),"Orta saha gerideki hattı beklemeli");
            Expect(B("narrow")==B("noSwitch") && B("switchWatch")>B("noSwitch") && B("weakSide")>B("switchWatch") && B("weakSide")<58,"Ters kanat ve merkez dengesi");
            Expect(A("empty")==0 && A("passive")==0 && A("trapped")==0,"Yanlış pres kırılması");
            Expect(A("switch")==1 && A("split")==1 && A("wall")==1 && B("split")==0,"Pres çıkışı ve ilgisiz oyuncunun hareketi");
            Expect(A("carryFree")==1 && A("carryPassive")==0 && A("carryClosed")==0,"Baskıdan topla çıkış");
            Expect(B("regain")==1 && B("regroup")==0 && B("beaten")==0 && A("unsupported")<79 && A("beaten")<79,"Geçişte geri dönüş");
            double Load(string tag)=>(A(tag)-A("idle"));
            Expect(A("idle")==A("idleFree") && B("accelerate")==B("jog") && B("turn")==B("turnFree"),"Enerji hesabı hareketi değiştirdi");
            Expect(Load("accelerate")>Load("jog")*GameConfig.Current.MatchPressRunCost && Load("turn")>Load("turnFree")*GameConfig.Current.MatchPressRunCost,"İvme ve dönüş maliyeti");
            Expect(A("highPress")==A("lowPress") && B("highPress")==B("lowPress"),"Talimat tek başına faul riskini değiştirdi");
            Expect(A("late")>A("highPress") && B("late")>B("highPress") && A("lateRed")>A("highPressRed"),"Hızlı yaklaşma etkisi");
            Expect(A("tired")>A("late") && A("rash")>A("skilled") && B("rash")>B("skilled"),"Yorgunluk ve müdahale becerisi");
            Expect(B("rearRed")==1 && B("frontRed")==0 && A("rear")>A("front") && B("rear")>B("front"),"Yanal koşuda müdahale açısı");
            Expect(A("early")>0 && B("early")==0 && A("earlyRed")==0,"Erken kart sınırı");
            Expect(A("regainTackle")==1 && A("beatenTackle")==0 && A("unsupportedTackle")==0 && A("regroupTackle")==0,"Karşı pres müdahale penceresi");
            Expect(A("duelWon")==1 && A("duelCovered")==0,"Kazanılan çalımda açık alan");
        }
    }
}
