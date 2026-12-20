using SuperLig.Core.Sim;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Aynı iki takım ve tohum, yalnızca maç planları değişir. İsabetsiz pas
    // otomatik top kaybı sayılmaz. Sonraki kazanım veya duran top beklenir.
    public void ServiceMatches(TextWriter output)
    {
        var jobs=(from n in Enumerable.Range(0,count)
                  from style in new[]{"control","wing","press","wingPress"}
                  select (n,style)).ToArray();
        var lines=new string[jobs.Length];
        output.WriteLine("n,style,seed,goals,shots,attempts,ok,throws,line,offPitch,lineLost,lineThrow,unresolved,rushed,rushLost,contacts,failed,clear,pass,settle,hash");
        Parallel.For(0,jobs.Length,Workers,i=>{
            var (n,style)=jobs[i];
            var (a,b,_)=MethodFixture(n);
            int seed=521001+n;
            a.Tactic.Style=style is "wing" or "wingPress"?TacticStyle.WingPlay:TacticStyle.ControlPossession;
            b.Tactic.Style=style is "press" or "wingPress"?TacticStyle.Gegenpress:TacticStyle.ControlPossession;
            int line=0,off=0,lost=0,throws=0,lineThrow=0,pending=-1,unknown=0;
            int rush=0,rushLost=0,contacts=0,failed=0,clear=0,pass=0,settle=0;
            bool wide=false,hurry=false;
            var sim=new MatchSim(world);
            void Close(int side,bool touch)
            {
                if(pending<0)return;
                if(wide && side<0)unknown++;
                if(side>=0 && pending!=side)
                {
                    if(wide){lost++;if(touch)lineThrow++;}
                    if(hurry)rushLost++;
                }
                pending=-1;
            }
            sim.OnPossessionOrRestart=(team,touch)=>{if(touch) throws++;Close(team,touch);};
            sim.OnPassAttempt=(team,_,_,_,_)=>Close(team,false);
            sim.OnPassExecution=p=>{
                if(!double.IsFinite(p.x+p.y+p.aimX+p.aimY) || p.passer==p.receiver)throw new InvalidDataException("Pas hedefi");
                pending=p.team;wide=p.line;hurry=p.rushed;
                if(wide){line++;if(p.y<0 || p.y>68)off++;}
                if(hurry)rush++;
            };
            sim.OnFirstControl=p=>{
                if(!(p.probability>=0 && p.probability<=1))throw new InvalidDataException("İlk kontrol");
                contacts++;if(!p.controlled)failed++;
            };
            sim.OnSweepDecision=(_,action,_)=>{
                switch(action){case "clear":clear++;break;case "pass":pass++;break;case "settle":settle++;break;
                    default:throw new InvalidDataException(action);}
            };
            var r=sim.Play(a,b,seed);
            Close(-1,false);CheckStats(r,seed);
            Expect(lineThrow<=lost && lost<=line && off<=line && rushLost<=rush && lineThrow<=throws,"Servis sayıları");
            lines[i]=$"{n},{style},{seed},{r.HomeGoals+r.AwayGoals},{r.Stats.Sum(t=>t.Shots)},{r.Stats.Sum(t=>t.Passes)},{r.Stats.Sum(t=>t.PassesOk)},{throws},{line},{off},{lost},{lineThrow},{unknown},{rush},{rushLost},{contacts},{failed},{clear},{pass},{settle},{hash(r)}";
        });
        foreach(var row in lines)output.WriteLine(row);
    }
}
