using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Net;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;
using System.Text.Json;
using System.Security.Cryptography;

// Salt gözlem. Yeni dünya ve maç girdileri geçici kopyadan kurulur.
// İki kümedeki eşleşme sırası SimulationBaseline/ExpectedGoals.cs ile aynıdır.
GameConfig.ApplyCulture();
var dir = args[0];
int count = int.Parse(args[1]), samples = Math.Min(int.Parse(args[2]), count);
if (count < 1 || count > 10000 || samples < 0 || Directory.Exists(dir)) throw new ArgumentException();
Directory.CreateDirectory(dir);
var assets = Path.Combine("Assets","StreamingAssets");
if (!GameConfig.LoadJson(File.ReadAllText(Path.Combine(assets, GameConfig.FileName)))) throw new InvalidDataException();
var world = WorldBuilder.Build(CsvReader.ReadFile(Path.Combine(assets,PlayerCsvLoader.GameFileName)),new WorldSettings{Seed=2026},out _);
var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).OrderBy(c => c.Id).ToArray();
var plans = clubs.ToDictionary(c=>c.Id,c=>Lineup.AutoPick(world,c,"4-3-3"));
clubs = clubs.Where(c=>plans[c.Id].StarterCount==11).ToArray();
MatchTeamInput Team(Club c) => new() {
    Club=c, Name=c.Name, Lineup=plans[c.Id], Human=true, Home=false, Crowd=0,
    Tactic=new Tactic{Lineup=plans[c.Id], Familiarity=100},
    Players=plans[c.Id].Slots.Keys.Select(id=>world.GetPlayer(id).MatchCopy()).ToList()
};
var opts = new JsonSerializerOptions{IncludeFields=true};
string J(object x) => JsonSerializer.Serialize(x,opts);
void Save(string file,IEnumerable<string> lines) => File.WriteAllLines(Path.Combine(dir,file),lines);
Save("rosters.jsonl",clubs.Select(c=>J(new{c.Id,slots=plans[c.Id].Slots,style=Team(c).Tactic.Style.ToString(),
    mentality=Team(c).Tactic.Mentality.ToString(),human=true,home=false,crowd=0,familiarity=100,formation="4-3-3",commands=Array.Empty<string>()})));
static bool Shot(MatchEvent e) => e.Type is MatchEventType.Chance or MatchEventType.Goal;
static byte[] Encode(MatchReport r) => MatchReportCodec.EncodeDay(new[]{"reference"},new[]{r});
static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
static int[] Starts(MatchReport r)=>r.Usage.Select(u=>u.ShapeLog.Count==0 ? -1:u.ShapeLog[0].second).ToArray();
static int[] ShapeTime(MatchReport r)=>MatchSummary.From(r).Shapes.Select(s=>s.Sum(x=>x.Seconds)).ToArray();
static object? FirstChange(string[] a,string[] b) {
    for(int i=0;i<Math.Max(a.Length,b.Length);i++)
        if(i>=a.Length || i>=b.Length || a[i]!=b[i])return new{index=i,expected=a.ElementAtOrDefault(i),actual=b.ElementAtOrDefault(i)};
    return null;
}
var matches = new string[count*2];
var shots = new string[count*2][];
var extra = new string[samples];
Parallel.For(0,2*count,new ParallelOptions{MaxDegreeOfParallelism=6},i=>{
    int k=i%count, seed=(i<count ? 110001:120001)+k;
    int a=k%clubs.Length,b=(a+1+k/clubs.Length%(clubs.Length-1))%clubs.Length;
    MatchTeamInput A()=>Team(clubs[a]);
    MatchTeamInput B()=>Team(clubs[b]);
    var sim = new MatchSim(world);
    var rolls=new List<(int team,double xg,double q,bool locked,bool roll)>();
    sim.OnShotEstimate=(team,_,xg,q,locked,roll)=>rolls.Add((team,xg,q,locked,roll));
    var r=sim.Play(A(),B(),seed);
    var ev=r.Events.Where(Shot).ToArray();
    if(ev.Length!=rolls.Count || ev.Length!=r.Stats.Sum(s=>s.Shots))throw new InvalidDataException($"{seed} counts");
    double? last=null;
    shots[i]=ev.Select((e,n)=>{
        var u=rolls[n];var m=e.Measurement ?? throw new InvalidDataException($"{seed}/{n} missing");
        bool goal=e.Type==MatchEventType.Goal;
        if(e.Xg!=u.xg || e.Team!=u.team || m.Probability!=u.q || goal!=(u.roll && !u.locked))throw new InvalidDataException($"{seed}/{n} event");
        string line=J(new{seed,n,e.At,e.MinuteText,e.Team,e.PlayerId,m.KeeperId,type=e.Chance.ToString(),
            outcome=e.Outcome.ToString(),e.Xg,u.q,u.locked,u.roll,goal,m.Xgot,m.Arrival,m.ProtectedSave,gap=e.At-last});
        if(goal)last=e.At;
        return line;
    }).ToArray();
    var bytes=Encode(r);
    var z=MatchReportCodec.DecodeDay(bytes).reps[0];
    var fouls=r.Events.Where(e=>e.Type==MatchEventType.Foul).ToArray();
    var contacts=r.Events.Count(e=>e.Type==MatchEventType.Tackle && !e.Success &&
        fouls.Any(f=>f.At==e.At && f.Team!=e.Team && f.PlayerId==e.OtherId && f.OtherId==e.PlayerId));
    var ms=MatchSummary.From(r);
    var cards=r.Events.Where(e=>e.Type is MatchEventType.YellowCard or MatchEventType.RedCard).Select(e=>e.At);
    var injuries=r.Events.Where(e=>e.Type==MatchEventType.Injury).Select(e=>e.At);
    var sides=Enumerable.Range(0,2).Select(t=>new{
        finish=r.ShotsAt(t).FinishTotal,wireFinish=z.ShotsAt(t).FinishTotal,
        target=r.ShotsAt(t).Xgot,wireTarget=z.ShotsAt(t).Xgot,
        summaryTackles=ms.Teams[t].Tackles,summaryWon=ms.Teams[t].TacklesWon
    }).ToArray();
    matches[i]=J(new{seed,a=clubs[a].Id,b=clubs[b].Id,r.Score,r.TotalSeconds,sim.InPlaySeconds,
        sim.CardFromSecond,sim.InjuryFromSecond,cards,injuries,contacts,r.Stats,sides,starts=Starts(r),
        duration=ShapeTime(r),wireStarts=Starts(z),wireDuration=ShapeTime(z),wireMeasures=z.Events.Count(e=>e.Measurement!=null),
        codecHash=Hash(bytes),codecSize=bytes.Length,roundTrip=bytes.SequenceEqual(Encode(z)),
        scoreOk=r.Score==z.Score,statsOk=J(r.Stats)==J(z.Stats),eventsOk=r.Events.Select(e=>(e.Type,e.Team,e.At,e.PlayerId,e.OtherId))
            .SequenceEqual(z.Events.Select(e=>(e.Type,e.Team,e.At,e.PlayerId,e.OtherId)))});
    if(i>=samples)return;
    // Ayrı test kolları. Ana örnekte komut, geri sarma veya oyuncu değişikliği yoktur.
    var expected=r.Events.Select(e=>J(e)).ToArray();
    Save($"events-{seed}.jsonl",expected);
    object Restart(bool finish) {
        var s=new MatchSim(world){KeepFrames=true};
        if(finish)s.Play(A(),B(),seed);
        else {s.Begin(A(),B(),seed);while(s.Time<600 && s.Step()){}}
        var before=s.Time;
        var p=s.Play(A(),B(),seed);
        return new{before,starts=Starts(p),duration=ShapeTime(p),p.Score,sameReport=bytes.SequenceEqual(Encode(p)),
            firstEventChange=FirstChange(expected,p.Events.Select(e=>J(e)).ToArray())};
    }
    object Sub() {
        var s=new MatchSim(world){KeepFrames=true};s.Begin(A(),B(),seed);
        while(s.Time<2400 && s.Step()){
            if(s.Time<600 || s.Frames.Count==0) continue;
            var frame=s.Frames[^1];
            if(frame.Dead || frame.Holder<0)continue;
            for(int t=0;t<2;t++){
                var team=s.Live(t).ToArray();
                if(!team.Any(p=>p.OnPitch && !p.Gk && p.PlayerId==frame.Holder))continue;
                var sub=team.FirstOrDefault(p=>!p.Used && !p.OnPitch && !p.Gk);
                if(sub==null)continue;
                bool ok=s.ApplySub(t,frame.Holder,sub.PlayerId,out var error);
                return new{s.Time,frame.T,frame.Holder,frame.Dead,t,inId=sub.PlayerId,ok,error,
                  immediate=s.Live(t).Any(p=>p.OnPitch && p.PlayerId==sub.PlayerId) && !s.Live(t).Any(p=>p.OnPitch && p.PlayerId==frame.Holder)};
            }
        }
        return new{skipped=true};
    }
    extra[i]=J(new{seed,r.TotalSeconds,starts=Starts(r),duration=ShapeTime(r),finished=Restart(true),rewind=Restart(false),sub=Sub()});
});
Save("matches.jsonl",matches);
Save("shots.jsonl",shots.SelectMany(x=>x));
Save("controls.jsonl",extra);
Console.WriteLine($"{matches.Length} matches, {shots.Sum(x=>x.Length)} shots, {samples} independent control sets");
