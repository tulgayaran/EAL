using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Koşu, baskı ve boşluk ölçümleri aynı yön ve kadro çiftleriyle karşılaştırılır.
    (MatchTeamInput a,MatchTeamInput b,int seed) MethodFixture(int i)
    {
        var (a,b)=fixtures[i%fixtures.Length];
        var first=Team(a); var other=Team(b);
        var styles=Enum.GetValues<TacticStyle>();
        first.Tactic.Style=styles[(i/fixtures.Length)%styles.Length];
        other.Tactic.Style=TacticStyle.ControlPossession;
        return (first,other,141001+i%fixtures.Length+fixtures.Length*(i/(styles.Length*fixtures.Length)));
    }

    static bool Present(SimFrame f,int i)=>!(f.X[i]==-1 && f.Y[i]==-1);
    static bool Continuous(SimFrame a, SimFrame b, MatchReport r)=>
        !a.Dead && !b.Dead && b.T-a.T==MatchSim.Dt &&
        !(a.T<=r.FirstHalfSeconds && b.T>=r.FirstHalfSeconds);

    sealed class SprintSeries
    {
        readonly double threshold;
        public SprintSeries(double threshold=5.5) => this.threshold=threshold;
        public int Episodes, Steps, ShortBursts, Longest;
        public double Metres;
        int streak;
        double length;
        public void Add(double step)
        {
            if(step/MatchSim.Dt>threshold) {streak++;length+=step;return;}
            // İki ardışık örnek (1 s). Yarım saniyelik hızlanmaları ayrı tut.
            if(streak>=2)
            {
                Episodes++; Steps+=streak; Metres+=length; Longest=Math.Max(Longest,streak);
            }
            else if(streak==1)ShortBursts++;
            streak=0;length=0;
        }
    }

    public void Running(TextWriter file)
    {
        var probe=new SprintSeries();
        foreach(double d in new[]{3,3,0,3,0,3,3,3,0})probe.Add(d);
        if(probe.Episodes!=2 || probe.Steps!=5 || probe.ShortBursts!=1 || probe.Longest!=3 || probe.Metres!=15)
            throw new InvalidDataException("Sprint bölümleme");
        var jobs=Enumerable.Range(0,count).Select(MethodFixture).ToArray();
        var output=new string[count];
        // İlk alanlar eski 5,5 m/s raporlarıyla uyumlu. Mesafe bantları tek adımları da içerir.
        file.WriteLine("fixture,seed,style,team,player,slot,liveSeconds,liveMetres,sprints,sprintSeconds,longestSeconds,sprintMetres,halfSecondBursts,maxSpeed,hash,travelMetres,deadMetres,fast55to70,over70,sprints70,seconds70");
        Parallel.For(0,count,Workers,i=>{
            var (a,b,seed)=jobs[i];
            var sim=new MatchSim(world){KeepFrames=true};
            var travel=new Dictionary<int,(double metres,double dead)>();
            sim.OnPlayerTravel=(id,d,dead)=>{
                var old=travel.GetValueOrDefault(id);
                if(!double.IsFinite(d) || d<0)throw new InvalidDataException("Adım");
                travel[id]=(old.metres+d,old.dead+(dead?d:0));
            };
            var r=sim.Play(a,b,seed);
            CheckStats(r,seed);
            if(!r.Players.Select(p=>p.PlayerId).SequenceEqual(sim.FrameIds))throw new InvalidDataException("Oyuncu sırası");
            var digest=hash(r);
            var lines=new System.Text.StringBuilder();
            var frames=sim.Frames;
            for(int j=0;j<r.Players.Count;j++)
            {
                var player=r.Players[j];
                double metres=0,seconds=0,max=0;
                var series=new SprintSeries();
                var top=new SprintSeries(7);
                double high=0,sprint=0;
                for(int k=1;k<frames.Count;k++)
                {
                    var f=frames[k-1];var g=frames[k];
                    if(!Continuous(f,g,r) || !Present(f,j) || !Present(g,j))
                    {series.Add(0);top.Add(0);continue;}
                    double dx=g.X[j]-f.X[j],dy=g.Y[j]-f.Y[j];
                    double d=Math.Sqrt(dx*dx+dy*dy);
                    metres+=d;seconds+=MatchSim.Dt;max=Math.Max(max,d/MatchSim.Dt);
                    series.Add(d);
                    top.Add(d);
                    if(d>7*MatchSim.Dt)sprint+=d;
                    else if(d>5.5*MatchSim.Dt)high+=d;
                }
                series.Add(0);
                top.Add(0);
                if(top.Metres>sprint+1e-6 || sprint+high>metres+1e-6)throw new InvalidDataException("Hız bantları");
                if(seconds==0)continue;
                if(!double.IsFinite(metres) || max>11 || series.Metres>metres || series.Steps*MatchSim.Dt>seconds ||
                    series.Longest>series.Steps || metres>seconds*max+1e-5)
                    throw new InvalidDataException($"Koşu {seed}/{j}");
                var moved=travel[player.PlayerId];
                if(moved.metres<=0 || moved.dead>moved.metres)throw new InvalidDataException("Toplam mesafe");
                lines.AppendLine(FormattableString.Invariant($"{i},{seed},{a.Tactic.Style},{player.Team},{player.PlayerId},{player.Slot},{seconds:F1},{metres:F3},{series.Episodes},{series.Steps*MatchSim.Dt:F1},{series.Longest*MatchSim.Dt:F1},{series.Metres:F3},{series.ShortBursts},{max:F5},{digest},{moved.metres:F3},{moved.dead:F3},{high:F3},{sprint:F3},{top.Episodes},{top.Steps*MatchSim.Dt:F1}"));
            }
            output[i]=lines.ToString();
        });
        foreach(var row in output)file.Write(row);
    }
}
