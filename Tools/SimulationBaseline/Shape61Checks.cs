using SuperLig.Core.Rating;
using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Commands;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void Shape61(TextWriter file)
    {
        file.WriteLine("scene,side,case,count,first,second");
        int Index(string code)=>Array.FindIndex(Lineup.Pitch,p=>p.Code==code);
        int Id(object p)=>((Player)Read(p,"P")).Id;
        int Job(object p)=>(int)p.GetType().GetProperty("Job")!.GetValue(p)!;
        double F(object p,string key)=>(double)Read(p,key);
        var custom=new[]{"GK","DR","DCR","DCL","DL","DMR","MCL","MC","WR","AMCL","STC"};
        var shapes=Lineup.Formations.Append((name:"custom",slots:custom)).ToArray();
        for(int side=0;side<2;side++)
        {
            MatchSim sim=null!;object team=null!,ball=null!;
            object[] players=null!;
            object Call(string name,params object[] args)=>typeof(MatchSim).GetMethod(name,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            object At(string slot,int? ti=null)=>players.Single(q=>(int)Read(q,"Team")==(ti??side) && (string)Read(q,"Slot")==slot);
            IEnumerable<object> Pitch()=>players.Where(q=>(int)Read(q,"Team")==side && (bool)q.GetType().GetProperty("OnPitch")!.GetValue(q)!);
            void Begin(int seed)
            {
                var (a,b)=fixtures[0];sim=new MatchSim(world);sim.Begin(Team(a),Team(b),seed);
                team=((object[])Read(sim,"_t"))[side];ball=Read(sim,"_b");
                players=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            }
            void Validate(string label,int men)
            {
                var on=Pitch().ToList();
                Expect(on.Count==men && on.Select(x=>Read(x,"Slot")).Distinct().Count()==men,label);
                foreach(var p in on)
                {
                    string code=(string)Read(p,"Slot");var slot=Lineup.Slot(code)!;
                    int job=Job(p);
                    Expect((int)Read(p,"Row")==slot.Row && (int)Read(p,"Col")==slot.Col &&
                        (bool)p.GetType().GetProperty("Gk")!.GetValue(p)! ==slot.IsGk,"Mevki "+label);
                    Expect(RolePlan.Accepts(Index(code),job) && job==sim.TacticOf(side).Roles.At(code),"Rol "+label);
                    var who=(Player)Read(p,"P");
                    Expect(F(p,"Fam")==MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(who,slot)),"Aşinalık "+label);
                    if(job!=0)Expect(RolePlan.Fit(who,job)>0 && (int)p.GetType().GetProperty("Intent")!.GetValue(p)! ==(int)RolePlan.Duty(job)-1,"Görev "+label);
                }
            }
            Begin(61041);
            var roles=sim.TacticOf(side).Roles;
            foreach(var slot in Lineup.Pitch)
                Expect(roles.Set(Index(slot.Code),RolePlan.Choices(Index(slot.Code)).Skip(1).First()),"Rol atama");
            var initial=Pitch().Select(Id).OrderBy(x=>x).ToArray();
            foreach(var (name,slots) in shapes)
            {
                var on=Pitch().ToArray();
                var next=Lineup.Refit(world,on.ToDictionary(Id,p=>(string)Read(p,"Slot")),slots);
                var edits=next.Where(k=>on.Any(q=>Id(q)==k.Key && (string)Read(q,"Slot")!=k.Value))
                    .Select(k=>new LineupEdit(GameSession.MatchCmdMove,k.Key,Index(k.Value))).ToArray();
                foreach(var p in on){_=Job(p);Set(p,"ReqUntil",200.0);}
                if(edits.Length>0)
                {
                    var result=sim.DispatchCommand(side,new MatchCommandRecord{Kind=GameSession.MatchCmdLineup,Edits=edits});
                    Expect(result.State==MatchSim.ChangeState.Applied,"Paket "+name);
                    foreach(var op in edits)Expect(F(on.Single(p=>Id(p)==op.A),"ReqUntil")<0,"Eski mevkiye koşu");
                }
                Validate(name,11);
                Expect(initial.SequenceEqual(Pitch().Select(Id).OrderBy(x=>x)) &&
                    Pitch().Select(p=>(string)Read(p,"Slot")).ToHashSet().SetEquals(slots),"İlk 11 "+name);
                file.WriteLine($"formation,{side},{name},11,{edits.Length},{Pitch().Count(p=>Job(p)!=0)}");
            }
            Begin(61042);
            var fullback=At("DL");
            Expect(!(bool)Read(fullback,"LoneWide") && sim.DebugSendOffSlot(side,"WL"),"Kanat eksilmesi");
            Validate("red",10);
            Expect((bool)Read(fullback,"LoneWide") && (bool)Read(fullback,"WideAtt") && !sim.SlotsOf(side).Contains("WL"),"Boşalan kanat");
            Expect(sim.ApplyMove(side,Id(At("MCL")),"WL") && !(bool)Read(fullback,"LoneWide"),"Kanadı doldurma");
            Validate("ten",10);
            Expect(sim.DebugSendOffSlot(side,"GK"),"Kaleci ihracı");Validate("keeper",9);
            file.WriteLine($"missing,{side},wideAndKeeper,2,10,9");

            Begin(61043);
            var role=sim.TacticOf(side).Roles;var actor=At("DR");
            double Risk(RoleDuty duty)
            {
                Expect(role.Set(Index("DR"),RolePlan.Encode(PlayerRole.WingBack,duty)),"Bek görevi");
                return (double)Call("RoleChoice",actor,1,null!,false,null!);
            }
            double defend=Risk(RoleDuty.Defend),attack=Risk(RoleDuty.Attack);
            Expect(attack>defend,"Aynı oyuncu ve rolde görev riski");
            file.WriteLine(FormattableString.Invariant($"duty,{side},carry,1,{defend:F5},{attack:F5}"));
            double Depth(PlayerRole r,RoleDuty duty)
            {
                Expect(role.Set(Index("STC"),RolePlan.Encode(r,duty)),"Santrfor");
                return (((double x,double y))Call("RoleOffset",At("STC"),true,70d)).x;
            }
            double drop=Depth(PlayerRole.FalseNine,RoleDuty.Support),high=Depth(PlayerRole.Poacher,RoleDuty.Attack);
            Expect(high>drop+5,"Santrfor hareketi");
            file.WriteLine(FormattableString.Invariant($"run,{side},forward,1,{drop:F5},{high:F5}"));

            // 7.1A: ön liberosuz orta sahada merkez emniyetini iki yönde de sına.
            Begin(71041);
            Set(sim,"_tm",60d);
            Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            Set(team,"BallXS",76d);
            var unitType=typeof(MatchSim).GetNestedType("UnitShape",BindingFlags.NonPublic)!;
            var shape=Activator.CreateInstance(typeof(MatchSim).GetNestedType("AttackShape",BindingFlags.NonPublic)!)!;
            Set(shape,"Settled",true);Set(shape,"BallX",76d);Set(shape,"BallY",50d);
            var duties=(IDictionary)Read(team,"Support"); duties.Clear();Set(shape,"Support",duties);
            var ml=At("MCL");var mr=At("MCR");var wing=At("WR");
            void Locate(object p,double x,double y)
            {
                Set(p,"X",side==0?x:105-x);Set(p,"Y",side==0?y:68-y);Set(p,"VX",0d);Set(p,"VY",0d);
            }
            Locate(ml,62,30);Locate(mr,62,38);Locate(At("DL"),47,7);Locate(At("DR"),47,61);
            (object? player,double x,double y,double weight) Screen(object holder)
            {
                var units=unitType.GetMethod("Read")!.Invoke(null,new[]{team,(object)76d})!;
                var result=(System.Runtime.CompilerServices.ITuple)Call("MidfieldCover",team,units,shape,holder,47d);
                return (result[0],(double)result[1]!, (double)result[2]!, (double)result[3]!);
            }
            Expect(Screen(wing).player==null,"Ön liberoyla ikinci sabit gölge oluştu");
            Expect(sim.ApplyMove(side,Id(At("DMC")),"AMC"),"Ön liberoyu ileri taşıma");
            var jobs=sim.TacticOf(side).Roles;
            void Duty(string code,RoleDuty duty)=>Expect(jobs.Set(Index(code),
                RolePlan.Encode(PlayerRole.CentralMidfielder,duty)),"Orta saha görevi");
            Duty("MCL",RoleDuty.Defend);Duty("MCR",RoleDuty.Attack);
            var guard=Screen(wing);
            Expect(guard.player==ml && guard.x<65 && guard.y>34 && guard.y<40,"Merkez görevi veya top yönü");
            Expect(Screen(ml).player==mr,"Topu taşıyanı geride tutma");
            Duty("MCL",RoleDuty.Attack);Duty("MCR",RoleDuty.Defend);
            Expect(Screen(wing).player==mr,"Görev değişimi");
            Set(ball,"Receiver",mr);Expect(Screen(ml).player==null,"Pas alıcısı");Set(ball,"Receiver",null!);
            Set(mr,"ReqUntil",65d);Expect(Screen(ml).player==null,"Başlayan pas koşusu");Set(mr,"ReqUntil",-1d);
            duties[mr]=2;Expect(Screen(ml).player==null,"İleri pas desteği");duties.Clear();
            Set(shape,"Arriving",mr);Expect(Screen(ml).player==null,"Geç koşu");Set(shape,"Arriving",null!);
            Duty("MCR",RoleDuty.Support);
            var attrs=((Attributes)Read(mr,"A")).Clone();Set(mr,"A",attrs);
            double Readiness(int level)
            {
                foreach(var a in new[]{Attr.Positioning,Attr.Teamwork,Attr.Decisions,Attr.Anticipation,Attr.WorkRate})attrs[a]=level;
                return Screen(ml).weight;
            }
            double weak=Readiness(20),strong=Readiness(90);
            Expect(strong>weak,"Savunma okuma ve çalışma etkisi");
            Readiness(50);
            var safe=Screen(ml);
            Locate(At("DL"),72,7);Locate(At("DR"),72,61);
            var both=Screen(ml);
            Expect(both.x<safe.x && both.y<safe.y && both.weight>safe.weight,"İki bek ileri çıktığında merkez güvenliği");
            Set(shape,"BallX",34d);Expect(Screen(ml).player==null,"Geriden oyun kurma");
            file.WriteLine(FormattableString.Invariant($"cover,{side},reading,1,{weak:F5},{strong:F5}"));
            file.WriteLine(FormattableString.Invariant($"cover,{side},bothBacks,1,{safe.x:F5},{both.x:F5}"));

            foreach(string scene in new[]{"first","cover","path","blocked","free"})
            {
                int tries=0;
                for(int n=0;n<count;n++)
                {
                    Begin(616001+n);
                    Set(sim,"_tm",20d);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    Set(sim,"_turnoverAt",19.5);Set(team,"Regrouping",true);
                    var tac=new Tactic();tac.Set(Instruction.CounterPress,-1);Set(team,"D",MatchRatings.DialsOf(tac));
                    double X(double x)=>side==0?x:105-x;
                    void Place(object p,double x,double y)
                    {
                        Set(p,"X",X(x));Set(p,"Y",y);Set(p,"VX",0d);Set(p,"VY",0d);
                        Set(p,"BeatenUntil",-10d);Set(p,"TackleCd",-10d);
                    }
                    foreach(var p in players)Place(p,30,5);
                    var d=At("MCR");var h=At("MCR",1-side);
                    Place(h,70,34);Place(d,69,34);Set(team,"Press1",scene=="first"?d:At("MCL"));
                    Set(ball,"Holder",h);Set(ball,"LastTeam",1-side);Set(h,"ReceivedAt",18d);
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),scene=="free"?"Loose":"Held"));
                    Set(ball,"X",X(scene=="free"?68.8:70.2));Set(ball,"Y",34d);Set(ball,"Z",0d);
                    if(scene=="free")
                    {
                        Place(h,73,34);Set(ball,"Holder",null!);Call("TryLoosePickup");
                        if(Read(ball,"Holder")==d)tries++;
                    }
                    else
                    {
                        if(scene=="blocked")Set(h,"BlockedBy",d);
                        if(scene=="path"){Set(h,"Carrying",true);Set(h,"VX",side==0?-5d:5d);}
                        Call("Tackles");
                        if(F(d,"TackleCd")>20)tries++;
                    }
                }
                Expect(scene=="free"?tries==count:scene=="cover"?tries==0:count<50 || tries>0,"Geri çekilme "+scene);
                file.WriteLine($"regroup,{side},{scene},{count},{tries},0");
            }
        }
    }
}
