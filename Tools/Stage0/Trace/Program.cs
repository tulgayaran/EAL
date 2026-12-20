using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Net;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

// Bir fikstürün kaydedilen her karesini ve olaylarını zaman sırasıyla dışarı al.
GameConfig.ApplyCulture();
var assets=Path.Combine("Assets","StreamingAssets");
if(!GameConfig.LoadJson(File.ReadAllText(Path.Combine(assets,GameConfig.FileName))))throw new InvalidDataException();
var world=WorldBuilder.Build(CsvReader.ReadFile(Path.Combine(assets,PlayerCsvLoader.GameFileName)),new WorldSettings{Seed=2026},out _);
var teams=world.SuperLigClubs.Where(c=>!c.IsHuman && c.PlayerIds.Count>=14).OrderBy(c=>c.Id).ToArray();
var plans=teams.ToDictionary(c=>c.Id,c=>Lineup.AutoPick(world,c,"4-3-3"));
MatchTeamInput Team(Club c)=>new(){
    Club=c,Name=c.Name,Lineup=plans[c.Id],Human=true,Home=false,Crowd=0,
    Tactic=new Tactic{Lineup=plans[c.Id],Familiarity=100},
    Players=plans[c.Id].Slots.Keys.Select(id=>world.GetPlayer(id).MatchCopy()).ToList()
};
int id=int.Parse(args[2]),seed;
MatchTeamInput a,b;
if(args[1]=="integrity"){
    if(id<0 || id>=10000)throw new ArgumentOutOfRangeException(nameof(id));
    var mid=teams.Where(c=>c.Tier==Tier.Mid).ToArray();
    var top=teams.First(c=>c.Tier==Tier.Top);
    var low=teams.First(c=>c.Tier==Tier.Low);
    var fixtures=new[]{(mid[0],mid[1]),(mid[1],mid[0]),(top,low),(low,top)};
    var pair=fixtures[id%4];a=Team(pair.Item1);b=Team(pair.Item2);
    var styles=Enum.GetValues<TacticStyle>();a.Tactic.Style=styles[id/4%styles.Length];
    b.Tactic.Style=TacticStyle.ControlPossession;seed=141001+id%4+4*(id/(styles.Length*4));
}else if(args[1]=="xg"){
    seed=id;
    int i=id>=120001 ? id-120001 : id-110001;
    if(i<0 || i>=10000)throw new ArgumentOutOfRangeException(nameof(id));
    teams=teams.Where(t=>plans[t.Id].StarterCount==11).ToArray();
    int x=i%teams.Length; a=Team(teams[x]);b=Team(teams[(x+1+i/teams.Length%(teams.Length-1))%teams.Length]);
}else throw new ArgumentException(args[1]);
var sim=new MatchSim(world){KeepFrames=true};
var rep=sim.Play(a,b,seed);
// FreeX / FreeY topun sahipsizken alınmadığı karelerde NaN taşır.
var options=new JsonSerializerOptions{IncludeFields=true,
    NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals};
using var buffer=new MemoryStream();
using(var binary=new BinaryWriter(buffer))MatchReportCodec.Write(binary,rep);
var reportHash=Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
var digest=Convert.ToHexString(SHA256.HashData(MatchReportCodec.EncodeDay(new[]{"reference"},new[]{rep})));
object Input(MatchTeamInput t)=>new{t.Club.Id,t.Lineup.Slots,style=t.Tactic.Style.ToString(),mentality=t.Tactic.Mentality.ToString(),t.Home,t.Human,t.Crowd,t.Tactic.Familiarity};
using var zip=new GZipStream(File.Open(args[0],FileMode.CreateNew),CompressionLevel.Fastest);
using var writer=new StreamWriter(zip);
void Line(object data)=>writer.WriteLine(JsonSerializer.Serialize(data,options));
Line(new{mode=args[1],id,seed,a=Input(a),b=Input(b),sim.FrameIds,commands=Array.Empty<string>()});
int j=0;
foreach(var f in sim.Frames){
    while(j<rep.Events.Count && rep.Events[j].At<=f.T)Line(new{At=rep.Events[j].At,ev=rep.Events[j++]});
    Line(new{At=f.T,frame=f});
}
while(j<rep.Events.Count)Line(new{At=rep.Events[j].At,ev=rep.Events[j++]});
Line(new{At=rep.TotalSeconds,rep.Score,digest,reportHash,frames=sim.Frames.Count,events=j});
Console.WriteLine($"{seed} {sim.Frames.Count} {j} {rep.Score} {digest}");
