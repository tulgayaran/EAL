using System.Security.Cryptography;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Net;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;

GameConfig.ApplyCulture();
int count = 12;
bool finishingOnly = args.Length == 2 && args[1] == "--finishing";
bool audit = args.Length == 3 && args[1] is "--rebound16" or "--quality16" or "--patterns15" or "--finish15" or "--response14" or "--adapt14" or "--links14" or "--rolepairs" or "--roles14" or "--devcareer" or "--dev13" or "--train12" or "--form11" or "--morale10" or "--injury9" or "--sharp8" or "--energy7" or "--fit7" or "--keeper6" or "--touch5" or "--movement4" or "--identity" or "--lead-play" or "--lead-ai" or "--score-plan" or "--career" or "--strikers" or "--coverage" or "--profiles" or "--history" or "--integrity" or "--traits" or "--match" or "--checks" or "--defence" or "--ball" or "--keeper" or "--fitness" or "--quality" or "--motion" or "--offball" or "--press" or "--physics" or "--decisions" or "--composure" or "--work-rate" or "--work-matches" or "--attack" or "--box" or "--block" or "--units" or "--tech" or "--balance" or "--scoring" or "--network" or "--network-delay" or "--network-all" or "--flags" or "--xg" or "--league" or "--running" or "--shape" or "--reuse" or "--passing" or "--plans";
bool trace = args.Length == 3 && args[0] is "--trace" or "--turns" or "--isolate" or "--verify";
if (!trace && ((args.Length > 1 && !finishingOnly && !audit) || (args.Length > 0 && (!int.TryParse(args[0], out count) || count < 1 || count > 10000))))
{
    Console.Error.WriteLine("Kullanım: dotnet run --project Tools/SimulationBaseline -c Release -- [1-10000] [--finishing]");
    Console.Error.WriteLine("Tarama: <tekrar> <--keeper6|--rebound16|--quality16|--patterns15|--finish15|--response14|--adapt14|--links14|--rolepairs|--roles14|--devcareer|--dev13|--train12|--form11|--morale10|--injury9|--sharp8|--energy7|--fit7|--touch5|--movement4|--identity|--lead-play|--lead-ai|--score-plan|--career|--strikers|--coverage|--profiles|--history|--integrity|--traits|--match|--checks|--defence|--ball|--keeper|--fitness|--quality|--motion|--offball|--press|--physics|--decisions|--composure|--work-rate|--work-matches|--attack|--box|--block|--units|--tech|--balance|--scoring|--network|--network-delay|--network-all|--flags|--xg|--league|--running|--shape|--reuse|--passing|--plans> <yeni.csv>");
    Console.Error.WriteLine("Hareket kaydı: --trace veya --turns <aynı sürümdeki maçlar.csv> <yeni.csv>");
    Console.Error.WriteLine("Ofsayt deneyi: --isolate <hareket.csv> <yeni.csv>");
    Console.Error.WriteLine("Regresyon: --verify <eski-maçlar.csv> <yeni.csv>");
    return 2;
}

const int worldSeed = 2026;
int firstSeed = finishingOnly ? 28001 : 27001;
var assets = Path.Combine("Assets", "StreamingAssets");
var config = Path.Combine(assets, GameConfig.FileName);
var data = Path.Combine(assets, PlayerCsvLoader.GameFileName);
// Load(path) eksik alanları diske yazabilir. Ağ istemcisindeki salt okunur yolu kullan.
if (!GameConfig.LoadJson(File.ReadAllText(config)))
    throw new InvalidDataException($"Ayar okunamadı: {config}");
foreach (var path in new[] { config, data })
    Console.WriteLine($"{path} SHA256 {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}");

var settings = new WorldSettings { Seed = worldSeed };
if (audit && args[1] is "--network" or "--network-delay")
{
    settings.HumanCount = 2;
    settings.SelectedLeagues = settings.RequiredLeagues();
}
if(audit && (args[1]=="--career" || args[1]=="--devcareer")){settings.HumanCount=1;settings.SelectedLeagues=settings.RequiredLeagues();}
var world = WorldBuilder.Build(CsvReader.ReadFile(data), settings, out _);
if(audit && (args[1]=="--career" || args[1]=="--devcareer"))
{
    StaffCsvLoader.LoadInto(world, StaffCsvLoader.PathBeside(data));
    ClubCsvLoader.LoadInto(world, ClubCsvLoader.PathBeside(data));
    PlayerCsvLoader.LoadAcademyInto(world, PlayerCsvLoader.AcademyPathBeside(data));
}
if (audit || trace)
{
    var suite = new MatchAudit(world, count, ReportHash);
    using var file = new StreamWriter(new FileStream(args[2], FileMode.CreateNew), new System.Text.UTF8Encoding(true));
    if (trace && args[0] == "--verify") suite.Verify(args[1], file);
    else if (trace && args[0] == "--isolate") suite.Isolate(args[1], file);
    else if (trace) suite.Trace(args[1], file, args[0]=="--turns");
    else if (args[1] == "--history") suite.TechnicalChecks(file,"history");
    else if (args[1] == "--integrity") suite.Integrity(file);
    else if (args[1] == "--checks") suite.Checks(file);
    else if (args[1] == "--quality") suite.Quality(file);
    else if (args[1] == "--motion") suite.Motion(file);
    else if (args[1] == "--offball") suite.OffBall(file);
    else if (args[1] == "--press") suite.Press(file);
    else if (args[1] == "--physics") suite.Physics(file);
    else if (args[1] == "--decisions") suite.DecisionChecks(file);
    else if (args[1] == "--composure") suite.ComposureChecks(file);
    else if (args[1] == "--work-rate") suite.WorkRateChecks(file);
    else if (args[1] == "--work-matches") suite.WorkMatches(file);
    else if (args[1] == "--attack") suite.AttackChecks(file);
    else if (args[1] == "--box") suite.BoxChecks(file);
    else if (args[1] == "--block") suite.DefensiveBlock(file);
    else if (args[1] == "--units") suite.DefensiveUnits(file);
    else if (args[1] == "--tech") suite.TechnicalChecks(file);
    else if (args[1] == "--plans") suite.ComparePlans(file);
    else if (args[1] == "--passing") suite.Passing(file);
    else if (args[1] == "--reuse") suite.ReuseCheck(file);
    else if (args[1] == "--shape") suite.ShapeReview(file);
    else if (args[1] == "--running") suite.Running(file);
    else if (args[1] == "--keeper6") suite.KeeperSix(file);
    else if (args[1] == "--patterns15") suite.Patterns(file);
    else if (args[1] == "--finish15") suite.FinishChecks(file);
    else if (args[1] == "--response14") suite.AdaptChecks(file,true);
    else if (args[1] == "--adapt14") suite.AdaptChecks(file);
    else if (args[1] == "--links14") suite.LinkChecks(file);
    else if (args[1] == "--rolepairs") suite.RolePairs(file);
    else if (args[1] == "--roles14") suite.RolesFourteen(file);
    else if (args[1] == "--dev13") suite.DevelopmentThirteen(file);
    else if (args[1] == "--train12") suite.TrainingTwelve(file);
    else if (args[1] == "--form11") suite.FormEleven(file);
    else if (args[1] == "--morale10") suite.MoraleTen(file);
    else if (args[1] == "--injury9") suite.InjuryNine(file);
    else if (args[1] == "--sharp8") suite.SharpnessEight(file);
    else if (args[1] == "--energy7") suite.EnergyByRole(file);
    else if (args[1] == "--fit7") suite.FitnessSeven(file);
    else if (args[1] == "--touch5") suite.TouchFive(file);
    else if (args[1] == "--movement4") suite.MovementFour(file);
    else if (args[1] == "--identity") suite.Identity(file);
    else if (args[1] == "--lead-play") suite.LeadMatches(file);
    else if (args[1] == "--lead-ai") suite.LeadDecisions(file);
    else if (args[1] == "--score-plan") suite.ScorePlans(file);
    else if (args[1] == "--career") suite.Career(file);
    else if (args[1] == "--devcareer")
    {
        using var growth = new StreamWriter(new FileStream(args[2]+".growth.csv",FileMode.CreateNew),new System.Text.UTF8Encoding(true));
        suite.Career(file,growth);
    }
    else if (args[1] == "--strikers") suite.Fixtures(file,false,true);
    else if (args[1] == "--rebound16") suite.ReboundChecks(file);
    else if (args[1] == "--quality16") suite.Fixtures(file,false,quality:true);
    else if (args[1] == "--league") suite.LeagueCheck(file);
    else if (args[1] == "--xg") suite.ExpectedGoals(file);
    else if (args[1] == "--flags") suite.OffsideChecks(file);
    else if (args[1] == "--network-all") suite.MatchNetwork(file);
    else if (args[1] is "--network" or "--network-delay") suite.MatchNetwork(file,args[1]=="--network-delay");
    else if (args[1] == "--scoring") suite.Scoring(file);
    else if (args[1] == "--coverage") suite.StrikerCoverage(file);
    else if (args[1] == "--profiles") suite.Balance(file,true);
    else if (args[1] == "--balance") suite.Balance(file);
    else if (args[1] == "--match") suite.Matches(file);
    else file.Write(suite.Traits(args[1]));
    return 0;
}
var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.Tier == Tier.Mid && c.PlayerIds.Count >= 14)
    .OrderBy(c => c.Id).Take(2).ToArray();
if (clubs.Length != 2) throw new InvalidDataException("İki orta seviye takım bulunamadı.");
var lineups = clubs.Select(c => Lineup.AutoPick(world, c, "4-3-3")).ToArray();
if (lineups.Any(l => l.StarterCount != 11)) throw new InvalidDataException("İlk 11 eksik.");
int PlayerAt(string slot) => lineups[0].PlayerAt(slot) ?? throw new InvalidDataException(slot);
Console.WriteLine($"Dünya {worldSeed}, maçlar {firstSeed}..{firstSeed + count - 1}, {clubs[0].Name} - {clubs[1].Name}");
Console.WriteLine($"STC {world.GetPlayer(PlayerAt("STC")).Name}, DCL {world.GetPlayer(PlayerAt("DCL")).Name}");

MatchTeamInput Team(int side, TacticStyle style)
{
    var lineup = lineups[side];
    return new MatchTeamInput
    {
        Club = clubs[side], Name = clubs[side].Name, Lineup = lineup,
        Human = true, Home = false, Crowd = 0, // Sabit taktik, otomatik değişiklik ve saha avantajı kapalı.
        Tactic = new Tactic { Style = style, Mentality = Mentality.Balanced, Familiarity = 100, Lineup = lineup },
        Players = lineup.Slots.Keys.Select(id => world.GetPlayer(id).MatchCopy()).ToList()
    };
}

static string ReportHash(MatchReport report)
{
    using var buffer = new MemoryStream();
    using var writer = new BinaryWriter(buffer);
    MatchReportCodec.Write(writer, report);
    writer.Flush();
    return Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
}

static string TrackHash(MatchSim sim, int playerId)
{
    // MatchSim.Record kareleri ve rapor oyuncularını aynı kadro sırasıyla üretir.
    int i = sim.Report.Players.FindIndex(p => p.PlayerId == playerId);
    if (i < 0 || sim.Frames.Count == 0) throw new InvalidDataException("Oyuncu izi eksik.");
    using var buffer = new MemoryStream();
    using var writer = new BinaryWriter(buffer);
    foreach (var frame in sim.Frames)
    {
        writer.Write(frame.T);
        writer.Write(frame.X[i]);
        writer.Write(frame.Y[i]);
    }
    writer.Flush();
    return Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
}

const TacticStyle control = TacticStyle.ControlPossession;
var reference = new MatchSim(world);
var expected = reference.Play(Team(0, control), Team(1, control), firstSeed);
var expectedHash = ReportHash(expected);
var payload = MatchReportCodec.EncodeDay(new[] { "reference" }, new[] { expected });
var decoded = MatchReportCodec.DecodeDay(payload);
if (decoded.keys.Single() != "reference" || ReportHash(decoded.reps.Single()) != expectedHash)
    throw new InvalidDataException("Gün sonu raporu paket dönüşümünde değişti.");
var live = new MatchSim(world) { KeepFrames = true };
if (ReportHash(live.Play(Team(0, control), Team(1, control), firstSeed)) != expectedHash || live.Frames.Count == 0)
    throw new InvalidDataException("Kare kaydı açıkken rapor değişti veya kare üretilmedi.");
Console.WriteLine($"İlk rapor SHA256 {expectedHash}, {live.Frames.Count} kare, paket dönüşümü başarılı.");

int injuries = 0, goals = 0, matches = 0;
double minGap = double.PositiveInfinity;
(string Report, string? Track)[] Run(string name, TacticStyle style = control, string? slot = null, Attr attr = default, int raw = 0)
{
    var hashes = new (string Report, string? Track)[count];
    double gf = 0, ga = 0, shots = 0, oppShots = 0, energy = 0, broken = 0, passes = 0, passOk = 0;
    int stShots = 0, stGoals = 0;
    int openGoals = 0, openShots = 0;
    double openChance = 0;
    int strikerId = PlayerAt("STC");
    int targetId = slot == null ? -1 : PlayerAt(slot);
    for (int i = 0; i < count; i++)
    {
        var a = Team(0, style);
        if (slot != null)
        {
            var target = a.Players.Single(p => p.Id == targetId);
            target.Attributes[attr] = raw;
            if (i == 0) Console.WriteLine($"  {slot} {attr} {target.Attributes.Fm(attr)}, OVR {target.Ovr}");
        }
        var sim = new MatchSim(world) { KeepFrames = slot == "DCL" };
        var report = sim.Play(a, Team(1, control), firstSeed + i);
        matches++;
        hashes[i] = (ReportHash(report), sim.KeepFrames ? TrackHash(sim, targetId) : null);
        if (style == control && slot == null && i == 0 && hashes[i].Report != expectedHash)
            throw new InvalidDataException("Aynı maç tekrar üretilemedi.");

        var times = report.Events.Where(e => e.Type == MatchEventType.Goal).Select(e => e.At).ToArray();
        if (times.Length != report.HomeGoals + report.AwayGoals)
            throw new InvalidDataException($"Gol kaydı ve skor uyuşmuyor. Seed {report.Seed}");
        goals += times.Length;
        for (int g = 1; g < times.Length; g++) minGap = Math.Min(minGap, times[g] - times[g - 1]);
        foreach (var e in report.Events.Where(e => e.Type == MatchEventType.Injury))
        {
            injuries++;
            if (e.At < sim.InjuryFromSecond) throw new InvalidDataException($"Erken sakatlık. Seed {report.Seed}");
        }

        var s = report.Stats[0];
        gf += report.HomeGoals;
        ga += report.AwayGoals;
        shots += s.Shots;
        oppShots += report.Stats[1].Shots;
        passes += s.Passes;
        passOk += s.PassesOk;
        broken += sim.PressBreaks[1]; // Rakibin pas veya çalımla aştığı presler.
        energy += sim.Live(0).Where(p => p.OnPitch && !p.Gk).Average(p => p.Energy);
        var striker = report.Players.Single(p => p.PlayerId == strikerId);
        stShots += striker.Shots;
        stGoals += striker.Goals;
        // Kaleci, baskı ve oyuncu becerisini içeren q. Sadece normal bitiriş türleri.
        foreach (var e in report.Events)
        {
            if (e.PlayerId != strikerId || e.Type is not (MatchEventType.Goal or MatchEventType.Chance)
                || e.Chance is not (ChanceType.BoxShot or ChanceType.CutBack or ChanceType.OneOnOne)) continue;
            openShots++;
            openChance += e.Xg;
            if (e.Type == MatchEventType.Goal) openGoals++;
        }
    }
    Console.WriteLine($"{name,-20} gol {gf/count:F2}–{ga/count:F2}, şut {shots/count:F2}–{oppShots/count:F2}, " +
        $"pas {passes/count:F1} (%{100*passOk/Math.Max(1, passes):F1}), enerji {energy/count:F2}, " +
        $"rakip presi aştı {broken/count:F2}, STC toplam gol/şut {stGoals}/{stShots}");
    if (slot == "STC" && openShots > 0)
        Console.WriteLine($"  Yakın bitiriş gol/şut {openGoals}/{openShots}, ortalama xG %{100*openChance/openShots:F2}");
    return hashes;
}

void Compare(string slot, Attr attr)
{
    var low = Run($"{slot} {attr} 5", control, slot, attr, 25);
    var high = Run($"{slot} {attr} 18", control, slot, attr, 90);
    var pairs = low.Zip(high);
    Console.WriteLine($"{slot} aynı rapor {pairs.Count(p => p.First.Report == p.Second.Report)}/{count}");
    if (slot == "DCL")
        Console.WriteLine($"{slot} aynı konum izi {pairs.Count(p => p.First.Track == p.Second.Track)}/{count}");
}

Console.WriteLine($"Oyun ayarları, kalite kontrastı {GameConfig.Current.MatchQualityContrast}");
if (!finishingOnly)
{
    Run("Kontrol");
    Run("Gegenpress", TacticStyle.Gegenpress);
    Run("Park the Bus", TacticStyle.ParkTheBus);
    Compare("DCL", Attr.Positioning);
}

// Bir nitelik değişince OVR üzerinden bütün niteliklere etki etmesini bu iki deneyde engelle.
var contrast = GameConfig.Current.MatchQualityContrast;
try
{
    GameConfig.Current.MatchQualityContrast = 1;
    Console.WriteLine("Tek nitelik deneyi, kalite kontrastı 1");
    Compare("STC", Attr.Finishing);
    if (!finishingOnly) Compare("DCL", Attr.Positioning);
}
finally { GameConfig.Current.MatchQualityContrast = contrast; }

string gap = double.IsFinite(minGap) ? $"{minGap:F1} sn" : "ölçülemedi";
Console.WriteLine($"{matches} maç, {goals} gol, en kısa gol aralığı {gap}, {injuries} sakatlık.");
if (minGap <= 60) throw new InvalidDataException("İki gol arasındaki süre bir dakikayı aşmadı.");
return 0;
