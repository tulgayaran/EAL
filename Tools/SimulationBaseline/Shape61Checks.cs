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
