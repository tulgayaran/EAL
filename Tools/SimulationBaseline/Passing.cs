using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Pas yönü takımın hücum ekseninde, uzaklık seçilen bitiş noktasına göre.
    // Taç ve kornerler eski sayaçla birebir uzlaşır, ayrıca filtrelenebilir.
    public void Passing(TextWriter file)
    {
        var jobs=Enumerable.Range(0,count).Select(MethodFixture).ToArray();
        var lines=new string[count];
        file.WriteLine("fixture,seed,style,team,kind,direction,length,pressure,attempts,complete,hash");
        Parallel.For(0,count,Workers,i=>{
            var (a,b,seed)=jobs[i];
            var sim=new MatchSim(world){KeepFrames=true};
            var attempts=new List<(int team,string key)>();
            sim.OnPassAttempt=(side,kind,dx,d,p)=>{
                if(!(d>=0 && double.IsFinite(d) && p>=0 && p<=1))throw new InvalidDataException("Pas ölçümü");
                string direction=dx>3?"forward":dx< -3?"back":"lateral";
                string length=d<12?"short":d<25?"medium":"long";
                string pressure=p>=0.5?"high":p>0?"light":"none";
                attempts.Add((side,$"{side},{kind},{direction},{length},{pressure}"));
            };
            var r=sim.Play(a,b,seed);CheckStats(r,seed);
            var groups=new SortedDictionary<string,(int total,int ok)>(StringComparer.Ordinal);
            int n=0; bool active=false;
            foreach(var e in sim.PassLog)
            {
                if(!e.ok){n++;active=true;}
                if(!active || n>attempts.Count || attempts[n-1].team!=e.team)
                    throw new InvalidDataException($"Pas sırası {seed} {n}");
                var key=attempts[n-1].key;
                var old=groups.GetValueOrDefault(key);
                groups[key]=(old.total+(e.ok?0:1),old.ok+(e.ok?1:0));
                if(e.ok)active=false;
            }
            if(n!=attempts.Count)throw new InvalidDataException($"Eksik pas {seed}");
            for(int side=0;side<2;side++)
            {
                var grouped=groups.Where(x=>x.Key[0]=='0'+side).Select(x=>x.Value).ToArray();
                var s=r.Stats[side];
                if(grouped.Sum(g=>g.total)!=s.Passes || grouped.Sum(g=>g.ok)!=s.PassesOk || grouped.Any(g=>g.ok>g.total))
                    throw new InvalidDataException($"İsabet {seed}/{side}");
            }
            var digest=hash(r);
            var text=new System.Text.StringBuilder();
            foreach(var (key,totals) in groups)
                text.AppendLine($"{i},{seed},{a.Tactic.Style},{key},{totals.total},{totals.ok},{digest}");
            lines[i]=text.ToString();
        });
        foreach(var row in lines)file.Write(row);
    }
}
