using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Aynı yıldız ve aynı rakiplerle yalnız ek markajı değiştir. Normal markaj iki koşulda da çalışır.
    public void StrikerCoverage(TextWriter file)
    {
        var cfg = GameConfig.Current;
        var original = (cfg.MatchStarMarkPri, cfg.MatchStarMarkReach, cfg.MatchStarMarkTight);
        var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).OrderBy(c => c.Id).ToArray();
        var plans = clubs.ToDictionary(c => c.Id,c => Lineup.AutoPick(world,c,"4-3-3"));
        clubs = clubs.Where(c => plans[c.Id].StarterCount==11 && plans[c.Id].PlayerAt("STC").HasValue).ToArray();
        if (clubs.Length < 2) throw new InvalidDataException("İki geçerli kadro gerekli");
        file.WriteLine("mode,seed,club,opponent,hash,shots,goals,xg,stShots,stGoals,stXg,samples,metres,close,doubleClose,otherSamples,otherFree");
        try
        {
            foreach (bool extra in new[]{ false,true })
            {
                (cfg.MatchStarMarkPri,cfg.MatchStarMarkReach,cfg.MatchStarMarkTight) = extra ? original : (0d,0d,0d);
                var jobs=Enumerable.Range(0,count).Select(i=>{
                    int a=i%clubs.Length, b=(a+1+i/clubs.Length%(clubs.Length-1))%clubs.Length;
                    var first=Team(clubs[a],plans[clubs[a].Id]);
                    var striker=first.Lineup.PlayerAt("STC")!.Value;
                    var star=first.Players.Single(q=>q.Id==striker);
                    foreach (var attr in new[]{Attr.Finishing,Attr.Composure,Attr.OffTheBall,Attr.Anticipation})
                        star.Attributes[attr]=95;
                    return (first,second:Team(clubs[b],plans[clubs[b].Id]),striker);
                }).ToArray();
                var lines=new string[count];
                Parallel.For(0,count,Workers,i=>{
                    var (a,b,id)=jobs[i];
                    int seed=82001+i;
                    var sim=new MatchSim(world){KeepFrames=true};
                    var r=sim.Play(a,b,seed);
                    CheckStats(r,seed);
                    var index=sim.FrameIds.Select((pid,j)=>(pid,j)).ToDictionary(x=>x.pid,x=>x.j);
                    var us=r.Players.Where(q=>q.Team==0 && q.Slot!="GK").Select(q=>index[q.PlayerId]).ToArray();
                    var them=r.Players.Where(q=>q.Team==1 && q.Slot!="GK").Select(q=>index[q.PlayerId]).ToArray();
                    int st=index[id],samples=0,close=0,doubled=0,others=0,open=0;
                    double total=0;
                    foreach(var f in sim.Frames)
                    {
                        // Sahada topu kontrol eden takım arkadaşları. Kaleciyi, duran topu ve pas uçuşunu çıkar.
                        if(f.Dead || f.Kick || f.T%1!=0 || f.BallX<70 || !index.TryGetValue(f.Holder,out int h)
                            || h==st || !us.Contains(h) || !Present(f,st) || f.X[st]<78)continue;
                        foreach(var j in us)
                        {
                            if(j==h || !Present(f,j) || f.X[j]<78)continue;
                            double nearest=double.MaxValue;
                            int near=0;
                            foreach(var k in them)
                            {
                                if(!Present(f,k))continue;
                                double dx=f.X[j]-f.X[k],dy=f.Y[j]-f.Y[k];
                                double d2=dx*dx+dy*dy;
                                nearest=Math.Min(nearest,d2);
                                if(d2<=9)near++;
                            }
                            if(nearest==double.MaxValue)continue;
                            if(j==st)
                            {
                                samples++;total+=Math.Sqrt(nearest);
                                if(nearest<=4)close++;
                                if(near>=2)doubled++;
                            }
                            else { others++; if(near==0)open++; }
                        }
                    }
                    var player=r.Players.Single(q=>q.PlayerId==id);
                    var stats=r.Stats[0];
                    var xg=r.Events.Where(e=>e.PlayerId==id && e.Type is MatchEventType.Chance or MatchEventType.Goal).Sum(e=>e.Xg);
                    lines[i]=FormattableString.Invariant($"{(extra?1:0)},{seed},{a.Club.Id},{b.Club.Id},{hash(r)},{stats.Shots},{stats.Goals},{stats.Xg:F6},{player.Shots},{player.Goals},{xg:F6},{samples},{total:F5},{close},{doubled},{others},{open}");
                });
                foreach(string row in lines)file.WriteLine(row);
                file.Flush();
            }
        }
        finally { (cfg.MatchStarMarkPri,cfg.MatchStarMarkReach,cfg.MatchStarMarkTight)=original; }
    }
}
