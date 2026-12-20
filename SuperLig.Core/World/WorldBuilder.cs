using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Yeni oyun dünyası kurar: oyun dosyası (FM27_Oyun.dat) → kurulumda seçilen liglerin, zorunlu liglerin ve kupa kulüplerinin kulüpleri/oyuncuları (A takım + alt takım = U21 kadrosu)
    /// → güç grupları → seed'li kura → insan koltukları → fikstür → takvim. Aynı seed ve aynı lig seçimi aynı dünyayı verir (host paylaşır).
    /// </summary>
    public static class WorldBuilder
    {
        public sealed class BuildReport
        {
            public PlayerCsvLoader.LoadReport Load;
            public int TopClubs, MidClubs, LowClubs;
            public int DrawAttempts;
            public double OvrMeanError;      // niteliklerden hesaplanan OVR ile CA'dan gelen OVR'ın ortalama mutlak farkı (kalibrasyon bilgisi)
            public List<string> Log { get; } = new List<string>();
        }

        /// <param name="catalog">Lig kataloğu (FM27_Ligler.csv; LeagueCatalog.Load): arka plan liglerinin biçimi ve adları için — verilmezse devre sayısını LeaguePlan.Legs seçer, çıkma ve düşme sayıları 0'dır.</param>
        public static World Build(IEnumerable<string[]> csvRows, WorldSettings settings, out BuildReport report, IEnumerable<Data.LeagueInfo> catalog = null)
        {
            report = new BuildReport();
            var world = new World { Settings = settings }; world.Reseed();   // maç tuzu: aynı dünya seed'iyle kurulan iki oyunda bile maçlar farklı akar
            { var kc = GameConfig.Current; settings.KnowShares = new[] { kc.KnowPublicPct, kc.KnowGoodPct, kc.KnowFairPct }; }   // bilgi payları oyunun ayarı olur (kayda girer; ayar dosyası sonradan değişse de bu oyun bu paylarla sürer)

            GameLog.Section("Dünya kurulumu — ayarlar");
            GameLog.Line($"Seed: {settings.Seed}   (aynı seed → aynı kura, aynı fikstür)");
            GameLog.Line($"Lig: {settings.LeagueName} ({settings.LeagueKey}); garanti {settings.GuaranteedClubs.Count} kulüp + yedek torba {settings.ReserveClubs.Count}; güç grupları (Avrupa havuzu için) ÜST ≥ {settings.TopThreshold}, ORTA ≥ {settings.MidThreshold}");
            GameLog.Line($"Aday ligler: {string.Join(", ", settings.CandidateLeagues)}");
            GameLog.Line($"Sezon başı {settings.SeasonStart:dd.MM.yyyy}, ilk maç {settings.FirstMatchDay:dd.MM.yyyy}");

            GameLog.Section("Veri yükleme");
            // Kapsam: seçilen ligler + zorunlu ligler (oynanan lig, Championship, FA Cup'ın alanını veren iki alt lig) + kupa kulüpleri + Avrupa kura havuzu — bu kulüpler tam kadroyla yüklenir.
            // OYUNCU HAVUZU (karar; GameConfig.PoolAllClubs): kapsamın dışındaki kulüplerden yalnız kaliteli oyuncular yüklenir (havuz süzgeci — Club.PoolQuality); böyle kulüp havuz kulübüdür
            // (Club.PoolOnly). Havuz kapalıyken kapsam dışı hiçbir şey yüklenmez. Seçim yoksa (null) dosyanın hepsi tam kadroyla.
            Func<string, string, bool> include = null, scope = null, partial = null;
            if (settings.SelectedLeagues != null)
            {
                var keys = new HashSet<string>(settings.SelectedLeagues, StringComparer.Ordinal); foreach (var k in settings.RequiredLeagues()) keys.Add(k);
                var cupNames = EuroDraw.CupClubNames();
                // Avrupa kupalarının kura havuzu: ligi seçilmeyen ülkenin en kuvvetli kulüpleri (lig kataloğunun güç sırasından; tasarım §2.5)
                var euroPool = EuroDraw.PoolClubKeys(catalog, settings.LeagueCountry);
                scope = (key, team) => keys.Contains(key) || cupNames.Contains(team) || euroPool.Contains(key + "|" + team);
                if (!GameConfig.Current.PoolAllClubs) include = scope; else { var inScope = scope; partial = (key, team) => !inScope(key, team); }
                GameLog.Line($"Lig seçimi: {keys.Count} lig (zorunlu {settings.RequiredLeagues().Count} dâhil) + kupa kulüpleri ({cupNames.Count} ad) + Avrupa kura havuzu ({euroPool.Count(k => !keys.Contains(k.Substring(0, k.IndexOf('|'))))} kulüp, ligi seçilmeyen ülkelerden): " + string.Join(", ", keys.OrderBy(k => k, StringComparer.Ordinal)));
                GameLog.Line(GameConfig.Current.PoolAllClubs ? $"Oyuncu havuzu açık: öteki kulüplerden yalnız kaliteli oyuncular yüklenir (OVR ≥ {GameConfig.Current.PoolMinOvr} ya da yaş ≤ {GameConfig.Current.PoolYouthAge} ve potansiyel ≥ {GameConfig.Current.PoolYouthPotential}); havuz kulübü — Club.PoolOnly: maç oynamaz, draft'a girmez, satar ama almaz" : "Oyuncu havuzu kapalı: yalnız yukarıdaki kulüpler yüklenir");
            }
            else GameLog.Line("Lig seçimi yok: oyun dosyasının bütün ligleri yüklenir");
            report.Load = PlayerCsvLoader.Load(world, csvRows, include, partial);
            if (partial != null)   // oyuncu havuzu: kapsam dışındaki kulüpler havuz kulübüdür (yükleyici işaretler: Club.PoolOnly, Club.PoolBest11)
            {
                var pool = world.Clubs.Where(c => c.PoolOnly).ToList();
                GameLog.Line($"Havuz kulübü: {pool.Count} kulüp, {pool.Sum(c => c.PlayerIds.Count + c.YouthPlayerIds.Count)} oyuncu (A takım {pool.Sum(c => c.PlayerIds.Count)} + alt takım {pool.Sum(c => c.YouthPlayerIds.Count)}); süzgeci geçemeyen {report.Load.PoolFilteredRows} oyuncu yüklenmedi; gücü saklanan {pool.Count(c => c.PoolBest11 > 0)} kulüp");
            }
            report.Log.Add("Veri: " + report.Load);
            GameLog.Line(report.Load.ToString());
            foreach (var w in report.Load.Warnings.Take(20)) GameLog.Line("uyarı: " + w);
            var byLeague = world.Clubs.GroupBy(c => c.LeagueKey).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new[] { g.Key, g.Count().ToString(), g.Sum(c => c.PlayerIds.Count).ToString(), g.Sum(c => c.YouthPlayerIds.Count).ToString() });
            GameLog.Sub("Ligler (kulüp / A takım oyuncusu / alt takım oyuncusu)");
            GameLog.Table(new[] { "Lig", "Kulüp", "A takım", "Alt takım" }, byLeague, new[] { false, true, true, true });

            CalibrateOvr(world, report);
            Rating.PotentialGenerator.Assign(world, settings.Seed);   // potansiyel dosyadan (PA); burada gösterim belirsizliği atanır
            Rating.HiddenAttributeGenerator.Assign(world, Rating.PotentialGenerator.CsvSeed);   // gizli nitelikler dosyadan; boş olana üretilir
            { int gen = Rating.PositionRatingGen.AssignMissing(world, Rating.PotentialGenerator.CsvSeed); if (gen > 0) GameLog.Line($"Mevki puanları üretildi: {gen} oyuncu (dosyada Positions_FM boştu)"); }   // mevki puanları dosyadan (FM'in mevki yatkınlıkları); bitişiklik kuralı uygulanmaz — veri olduğu gibi kalır
            Rating.MarketValue.Assign(world, Rating.PotentialGenerator.CsvSeed);   // piyasa değeri: formül (Transfermarkt ölçeği; dosyadaki FM27 değeri kullanılmaz)
            { int wn = Rating.WageModel.Assign(world, Rating.PotentialGenerator.CsvSeed); GameLog.Line($"Maaş: {wn} oyuncu FM27 maaşıyla (yıllık; €0,1M adımı, alt sınır {Money.Format(GameConfig.Current.WageMin)}), {world.Players.Count - wn} oyuncu formülle"); }
            { var (real, gen) = Data.StadiumData.Assign(world); GameLog.Line($"Stadlar: {real} kulüp gerçek stad (ad + kapasite), {gen} kulüp kadro değerinden üretilen kapasite"); }
            { var (real, gen) = Data.ClubColors.Assign(world); GameLog.Line($"Kulüp renkleri: {real} kulüp gerçek renk (ana + ikinci), {gen} kulüp forma paletinden"); }   // yapay zekâ kulüpleri; insan kulüpleri kuruluştaki renklerle   // piyasa değerinden sonra (üretilen kapasite kadro değerine bağlı)
            Model.ContractTerms.AssignContractEnds(world, settings.SeasonStart.Year, Rating.PotentialGenerator.CsvSeed);   // sözleşme bitiş yılı dosyadan (FM27); dosyada olmayana kurayla (1–4 yıl; 33+ yaş 1–2)
            // Başlangıç morali: oyuncuların yarısı Very Good, yarısı Good (seed'e göre deterministik); moral sistemi maç/oynama süresiyle gelecek
            { var mr = new Random(unchecked(settings.Seed * 7 + 101)); int m0 = GameConfig.Current.MoraleStart[0], m1 = GameConfig.Current.MoraleStart[1]; foreach (var p in world.Players) Sim.MoraleModel.Set(p, m0 + mr.Next(Math.Max(1, m1 - m0 + 1))); }   // sezon başı moral Good–Very Good arası (GameConfig.MoraleStart: 58–83 puan)
            // Başlangıç kondisyonu ve maç formu: tatil dönüşü — kondisyon 72–96 (çoğu açık yeşil, dörtte biri yeşil, azı sarı), maç formu 45–80 (sarı / açık yeşil); maç motoru ve antrenman değiştirecek
            { var fr = new Random(unchecked(settings.Seed * 11 + 202)); foreach (var p in world.Players) { p.Condition = 72 + fr.Next(25); p.Sharpness = 45 + fr.Next(36); } }

            // Güç grupları (yalnızca aday liglerdeki kulüpler)
            var allCandidates = world.Clubs.Where(c => settings.CandidateLeagues.Contains(c.LeagueKey)).ToList();
            Rating.StarRating.LogDistribution("Yıldız dağılımı — aday liglerin tüm oyuncuları (kalibrasyon kontrolü)", allCandidates.SelectMany(world.PlayersOf));
            LogPublicKnowledge(world);
            var excluded = allCandidates.Where(c => c.PlayerIds.Count < settings.MinSquadForDraw || c.Best11(world) <= 0).ToList();
            var candidates = allCandidates.Except(excluded).ToList();
            foreach (var c in candidates)
            {
                double b11 = c.Best11(world);
                c.Tier = b11 >= settings.TopThreshold ? Tier.Top : b11 >= settings.MidThreshold ? Tier.Mid : Tier.Low;
            }
            report.TopClubs = candidates.Count(c => c.Tier == Tier.Top);
            report.MidClubs = candidates.Count(c => c.Tier == Tier.Mid);
            report.LowClubs = candidates.Count(c => c.Tier == Tier.Low);

            GameLog.Section("Güç grupları (Best11 = 1 kaleci + en iyi 10 saha oyuncusu, ortalama OVR) — Avrupa kupaları ve FA Cup havuzu, kalibrasyon");
            GameLog.Line($"{allCandidates.Count} aday kulüp, {excluded.Count} elendi → {candidates.Count} kulüp: ÜST {report.TopClubs}, ORTA {report.MidClubs}, ALT {report.LowClubs}");
            if (excluded.Count > 0) GameLog.Line($"Gruplanmayanlar (kadro < {settings.MinSquadForDraw} ya da 11 kurulamıyor): " + string.Join(", ", excluded.Select(c => $"{c.Name} ({c.PlayerIds.Count})")));
            GameLog.Table(new[] { "#", "Kulüp", "Ülke", "Lig", "Kadro", "Best11", "Grup" },
                candidates.OrderByDescending(c => c.Best11(world)).Select((c, i) => new[] { (i + 1).ToString(), c.Name, c.Country, c.LeagueName, c.PlayerIds.Count.ToString(), c.Best11(world).ToString("0.00"), TierName(c.Tier) }),
                new[] { true, false, false, false, true, true, false });

            // Lig kuruluşu: Premier League = insan kulüpleri + garanti gerçek kulüpler + yedek torbadan kurayla (seed) kalan yerler; artan yedekler ve dışarıda kalan İngiliz 1. lig kulüpleri Championship'e
            GameLog.Section($"Lig kuruluşu — {settings.LeagueName} (seed {settings.Seed})");
            var rng = new Random(settings.Seed);
            var drawn = new List<Club>();
            Club FindClub(string name) => world.Clubs.FirstOrDefault(c => !c.IsHuman && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                                        ?? world.Clubs.FirstOrDefault(c => !c.IsHuman && c.LeagueKey != null && c.LeagueKey.StartsWith(settings.LeagueCountry) && c.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
            var guaranteed = new List<Club>(); var missing = new List<string>();
            foreach (var n in settings.GuaranteedClubs) { var c = FindClub(n); if (c == null) missing.Add(n); else if (!guaranteed.Contains(c)) guaranteed.Add(c); }
            var reserve = new List<Club>();
            foreach (var n in settings.ReserveClubs) { var c = FindClub(n); if (c == null) missing.Add(n); else if (!guaranteed.Contains(c) && !reserve.Contains(c)) reserve.Add(c); }
            if (missing.Count > 0) GameLog.Line("UYARI: veri setinde bulunamayan kulüpler: " + string.Join(", ", missing));
            int realSlots = World.SuperLigSize - settings.HumanCount;
            if (guaranteed.Count > realSlots) { GameLog.Line($"UYARI: garanti kulüp {guaranteed.Count} > boş yer {realSlots}; listenin sonundakiler yedek torbaya alındı"); reserve.InsertRange(0, guaranteed.Skip(realSlots)); guaranteed = guaranteed.Take(realSlots).ToList(); }
            int fromReserve = Math.Max(0, realSlots - guaranteed.Count);
            var shuffled = reserve.OrderBy(_ => rng.Next()).ToList();
            var promoted = shuffled.Take(fromReserve).ToList();
            var leftover = shuffled.Skip(fromReserve).ToList();
            report.DrawAttempts = 1;
            GameLog.Line($"İnsan menajer: {settings.HumanCount} → gerçek kulüp {realSlots}: garanti {guaranteed.Count} + yedek torbadan {promoted.Count} (torba {reserve.Count})");
            GameLog.Line("Garanti: " + string.Join(", ", guaranteed.Select(c => c.Name)));
            GameLog.Line("Yedek torba: " + string.Join(", ", reserve.Select(c => c.Name)) + " → kurayla lige: " + (promoted.Count > 0 ? string.Join(", ", promoted.Select(c => c.Name)) : "—"));
            drawn.AddRange(guaranteed); drawn.AddRange(promoted);
            // Lig kulübü her zaman gruplanır: veride başka bir ligin anahtarını taşıyan (aday liglerin dışında kalmış) lig kulübüne grup burada verilir
            foreach (var c in drawn.Where(c => !c.Tier.HasValue)) { double b11 = c.Best11(world); c.Tier = b11 >= settings.TopThreshold ? Tier.Top : b11 >= settings.MidThreshold ? Tier.Mid : Tier.Low; }
            foreach (var c in drawn) { c.InSuperLig = true; world.SuperLigClubIds.Add(c.Id); }
            // Championship (24): lige giremeyen yedekler + veri setinde ligde olup listelerde olmayanlar (FM27 verisinde yok: iki liste verinin Premier League'ini tam kapsar) + veri setinin Championship kulüplerinden Best11'e göre en güçlüler; yapay zekâ oynar
            var champ = new List<Club>(leftover);
            foreach (var c in world.Clubs.Where(c => !c.IsHuman && !c.InSuperLig && c.LeagueKey == settings.LeagueKey && !champ.Contains(c)).OrderBy(c => c.Name, StringComparer.Ordinal)) champ.Add(c);
            string champKey = settings.LeagueCountry + " - Championship";
            foreach (var c in world.Clubs.Where(c => !c.IsHuman && !c.InSuperLig && c.LeagueKey == champKey && c.PlayerIds.Count >= settings.MinSquadForDraw && !champ.Contains(c)).OrderByDescending(c => c.Best11(world)))
            { if (champ.Count >= settings.ChampionshipSize) break; champ.Add(c); }
            if (champ.Count % 2 == 1) champ.RemoveAt(champ.Count - 1);   // çift sayı (round-robin)
            // Kulübün ligi (Club.LeagueKey / LeagueName) oynadığı ligi gösterir: lige giremeyen yedek Championship'te oynar, anahtarı da Championship olur (sezon geçişlerinde Sim.LeagueMoves ve GameSession.SeasonRollover günceller)
            foreach (var c in champ) { c.InChampionship = true; world.ChampionshipClubIds.Add(c.Id); c.LeagueKey = champKey; c.LeagueName = Sim.LeagueMoves.Name(champKey); }
            GameLog.Line($"Championship ({champ.Count}; yapay zekâ, arka planda oynanır; düşme / çıkma adayları): " + string.Join(", ", champ.Select(c => $"{c.Name} ({c.Best11(world):0.0})")));
            report.Log.Add($"Lig: {settings.LeagueName} — garanti {guaranteed.Count}, yedekten {promoted.Count} ({string.Join(", ", promoted.Select(c => c.Name))}); Championship {champ.Count} ({string.Join(", ", champ.Select(c => c.Name))})");
            report.Log.Add("Kura: " + string.Join(", ", drawn.Select(c => c.Name)));   // karar: kulüplerin yanında güç grubu (ÜST / ORTA / ALT) yazmaz — grup yalnız günlükte
            GameLog.Sub($"Sonuç — {settings.LeagueName}'in {drawn.Count} gerçek kulübü");
            GameLog.Table(new[] { "Grup", "Kulüp", "Ülke", "Best11" },
                drawn.OrderByDescending(c => c.Best11(world)).Select(c => new[] { TierName(c.Tier), c.Name, c.Country, c.Best11(world).ToString("0.00") }), new[] { false, false, false, true });
            Rating.StarRating.LogDistribution($"Yıldız dağılımı — {settings.LeagueName}'in {drawn.Count} gerçek kulübü", drawn.SelectMany(world.PlayersOf));
            var thinDrawn = drawn.Where(c => c.PlayerIds.Count < settings.TargetSquadSize).ToList();
            if (thinDrawn.Count > 0)
                GameLog.Line($"Takviye bekleyenler (kadro < {settings.TargetSquadSize}; insan kadroları belli olunca havuzdan tamamlanır): " +
                             string.Join(", ", thinDrawn.Select(c => $"{c.Name} ({c.PlayerIds.Count})")));

            // AI lig kulüplerinin U21 kadroları DÜNYA KURULURKEN (karar 2026-09-22: eskiden draft kapanışında insanlardan sonra kuruluyordu — draft boyunca kulüp sayfalarında U21 görünmüyordu;
            // havuz binlerce genç, insanların "önce seçme" avantajı önemsiz). İnsan kulüplerinin U21'i draft kapanışında (bütçe payı belli olunca).
            // U21 kadrosu kulübün verideki alt takımıdır (FM27; yükleyici Club.YouthPlayerIds'e koyar — bütün kulüplerde). Verisinde alt takımı olmayan lig kulübüne havuzdan kurulur (YouthAcademy.BuildAi).
            GameLog.Sub("U21 kadroları (AI lig kulüpleri): verideki alt takım; alt takımı olmayana Best11'e göre seviye, 25–30 genç");
            var youthTaken = new HashSet<int>();
            var entrants = WorldGen.EuroDraw.Entrants(world);   // yarışmalarda oynayacak kulüpler (lig, Championship, Avrupa kupaları, FA Cup): gençleri alınmaz — maç oynayan kulüp oyuncu havuzu değildir
            foreach (var ai in drawn.OrderByDescending(c => c.Best11(world)).ToList())
            {
                if (ai.YouthPlayerIds.Count == 0) { WorldGen.YouthAcademy.BuildAi(world, ai, youthTaken, settings.Seed, entrants); continue; }
                var ys = world.YouthOf(ai).ToList();
                GameLog.Line($"{ai.Name}: verideki alt takım {ys.Count} oyuncu, ortalama OVR {ys.Average(p => p.Ovr):0.0}, yaş {ys.Average(p => p.Age):0.0}, potansiyel ort. {ys.Average(p => p.Potential ?? p.Ovr):0.0}");
            }
            { var withYouth = world.Clubs.Where(c => !c.IsHuman && c.YouthPlayerIds.Count > 0).ToList(); if (withYouth.Count > 0) GameLog.Line($"Alt takımı olan kulüp: {withYouth.Count} / {world.Clubs.Count(c => !c.IsHuman)}; alt takım oyuncusu {withYouth.Sum(c => c.YouthPlayerIds.Count)} (kulüp başına ortanca {withYouth.Select(c => c.YouthPlayerIds.Count).OrderBy(n => n).ElementAt(withYouth.Count / 2)}, en çok {withYouth.Max(c => c.YouthPlayerIds.Count)})"); }

            // İnsan koltukları (kadro boş; draft ile dolar)
            for (int s = 0; s < settings.HumanCount; s++)
            {
                var h = new Club
                {
                    Id = world.NextClubId(), Name = settings.HumanClubNames[s], Country = settings.LeagueCountry, LeagueKey = settings.LeagueKey,
                    LeagueName = settings.LeagueName, IsHuman = true, Seat = s, InSuperLig = true, ManagerName = $"Manager {s + 1}",
                    ShortName = $"TM{s + 1}", StadiumName = $"{settings.HumanClubNames[s]} Arena"
                };
                // Menajer kadroyu kurmadan da talimat verebilir. Varsayılanı yalnızca
                // yeni insan takımının boş yuvaları oluşturulurken belirle.
                foreach (var tactic in h.Tactics)
                    tactic.Set(Instruction.TimeWasting, Tactic.AutoTimeWasting(tactic.Mentality));
                var famRnd = new Random(settings.Seed * 31 + s * 7 + 11);
                h.Familiarity.Init(famRnd);   // kulübün taktik aşinalığı: bütün dizilişler, stiller ve mentaliteler ayrı ayrı 40–45 arası rastgele (GameConfig.FamStart; tabanları da bu)
                world.AddClub(h);
                world.SuperLigClubIds.Add(h.Id);
            }

            GameLog.Section("İnsan koltukları");
            foreach (var h in world.Clubs.Where(c => c.IsHuman)) GameLog.Line($"Koltuk {h.Seat}: {h.Name} — menajer {h.ManagerName}, kadro boş (draft bekliyor)");

            // Fikstür + takvim
            var fixtureLog = new List<string>();
            var humanIds = new HashSet<int>(world.Clubs.Where(c => c.IsHuman).Select(c => c.Id));
            world.Fixture = Fixture.Generate(world.SuperLigClubIds, rng, settings.FirstMatchDay, humanIds, settings.NoHumanClashRounds, fixtureLog);
            GameLog.Section("Fikstür (çift devreli, 38 hafta, PAZAR günleri; daire şablonu, sıra seed ile karıştırıldı)");
            if (settings.NoHumanClashRounds > 0) GameLog.Sub($"Kural: ilk {settings.NoHumanClashRounds} haftada insan–insan maçı yok");
            foreach (var l in fixtureLog) GameLog.Line(l);
            GameLog.Sub("İnsan–insan maçları");
            foreach (var m in world.Fixture.Matches.Where(m => humanIds.Contains(m.HomeClubId) && humanIds.Contains(m.AwayClubId)).OrderBy(m => m.Round))
                GameLog.Line($"{m.Round,2}. hafta  {world.GetClub(m.HomeClubId).Name} v {world.GetClub(m.AwayClubId).Name}");
            foreach (var r in Enumerable.Range(1, world.Fixture.RoundCount))
            {
                var ms = world.Fixture.Round(r).ToList();
                GameLog.Sub($"{r}. hafta — {ms[0].Date:ddd dd.MM.yyyy}");
                foreach (var m in ms) GameLog.Line($"{world.GetClub(m.HomeClubId).Name,-26} v  {world.GetClub(m.AwayClubId).Name}");
            }
            world.Calendar = new GameCalendar { Today = settings.SeasonStart, Season = 1 };
            world.Calendar.Events.Add(new CalendarEvent { Date = settings.SeasonStart, Type = CalendarEventType.SeasonStart, Text = "Season start" });
            // Kuruluş sezonunda yaz transfer penceresi YOKTUR: kadrolar draft'la kurulur; ilk pencere kış (1 Ocak – 1 Şubat). Yaz penceresi ikinci sezondan itibaren (sezon geçişi kuracak).
            world.Calendar.Events.Add(new CalendarEvent { Date = new DateTime(settings.SeasonStart.Year + 1, 1, 1), Type = CalendarEventType.TransferWindowOpen, Text = "Winter transfer window opens" });
            world.Calendar.Events.Add(new CalendarEvent { Date = new DateTime(settings.SeasonStart.Year + 1, 2, 1), Type = CalendarEventType.TransferWindowClose, Text = "Winter transfer window closes" });
            foreach (var r in Enumerable.Range(1, world.Fixture.RoundCount))
            {
                var date = world.Fixture.Round(r).First().Date;
                world.Calendar.Events.Add(new CalendarEvent { Date = date, Type = CalendarEventType.MatchDay, Round = r, Text = $"Matchday {r}" });
            }
            // Championship fikstürü: 46 tur — cumartesileri (lig pazarının bir gün öncesi) ve yetmeyince eşit aralıklı salı günleri (Championship kulüpleri Avrupa'da oynamaz; yerli kupaların
            // çarşambasına komşu salıya tur konmaz — Fixture.ChampionshipDates: hiçbir kulüp iki gün üst üste oynamaz)
            if (world.ChampionshipClubIds.Count >= 4)
            {
                int cRounds = 2 * (world.ChampionshipClubIds.Count - 1);
                var lastLeague = world.Fixture.Matches.Max(m => m.Date);
                var cDates = Fixture.ChampionshipDates(settings.FirstMatchDay, lastLeague, cRounds, Fixture.DomesticCupDays(settings.SeasonStart.Year));   // cumartesiler + yerli kupa günlerine komşu olmayan salılar
                int satCount = cDates.Count(d => d.DayOfWeek == DayOfWeek.Saturday), extra = cDates.Count - satCount;
                world.ChampionshipFixture = Fixture.Generate(world.ChampionshipClubIds, rng, cDates, CompetitionKind.Championship);
                GameLog.Line($"Championship fikstürü: {world.ChampionshipClubIds.Count} takım, {world.ChampionshipFixture.RoundCount} tur, {world.ChampionshipFixture.Matches.Count} maç; cumartesi {satCount} + salı {Math.Max(0, extra)}; {cDates[0]:dd.MM.yyyy} → {cDates[Math.Min(cDates.Count, cRounds) - 1]:dd.MM.yyyy}");
                report.Log.Add($"Championship: {world.ChampionshipClubIds.Count} takım, {world.ChampionshipFixture.RoundCount} tur");
            }
            // Arka plan ligleri (tasarım §2.11): seçilen ve zorunlu ligler — günleri, fikstürleri; maçları gün sonunda oynanır
            LeagueBuilder.Build(world, catalog);
            if (world.Leagues.Count > 0) report.Log.Add($"Arka plan ligleri: {world.Leagues.Count} lig, {world.Leagues.Sum(l => l.Fixture.Matches.Count)} maç");
            var last = world.Fixture.Matches.Max(m => m.Date);
            world.Calendar.Events.Add(new CalendarEvent { Date = last.AddDays(14), Type = CalendarEventType.SeasonEnd, Text = "Season end" });   // son hafta + FA Cup finali haftası
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
            report.Log.Add($"Fikstür: {world.Fixture.RoundCount} tur, {world.Fixture.Matches.Count} maç; {settings.FirstMatchDay:dd.MM.yyyy} → {last:dd.MM.yyyy}");
            GameLog.Section("Takvim olayları");
            foreach (var e in world.Calendar.Events.Where(e => e.Type != CalendarEventType.MatchDay)) GameLog.Line(e.ToString());
            GameLog.Line($"+ {world.Fixture.RoundCount} maç günü (yukarıdaki fikstür)");
            // Yapay zekâ kulüplerinin stil başına taktik aşinalığı (kendi stili yüksek, ötekiler orta bantta; kura seed + kulüp): maçta oynanan / geçilen stilin değeri taktiğin aşinalığıdır
            int famN = AiTactics.InitStyleFamiliarity(world);
            GameLog.Line($"Yapay zekâ taktik aşinalığı: {famN} kulüp kuruldu");
            {   // Emeklilik (karar; Sim.Retirement): 34 yaşında ve üstündekiler son sezonlarının yaşını çeker; ilk sezonun sonunda bırakacaklar dünya kurulurken açıklar — draft listelerinde rozetle görünürler
                var ret = Retirement.Announce(world);
                GameLog.Line($"Emeklilik açıklamaları (sezon sonunda bırakacak): {ret.Count} oyuncu" + (ret.Count > 0 ? $" — yaş {ret.Min(p => p.Age)}–{ret.Max(p => p.Age)}, kaleci {ret.Count(p => p.IsGoalkeeper)}, lig kulüplerinde {ret.Count(p => p.ClubId.HasValue && world.GetClub(p.ClubId.Value)?.InSuperLig == true)}, kulüpsüz {ret.Count(p => !p.ClubId.HasValue)}" : ""));   // kulüpsüz oyuncu da açıklar (Retirement.Announce): kulübü olmayan sayılmadan önce sorulur — eskiden bu satır kulüpsüz emeklide dünya kurulumunu düşürüyordu
            }
            GameLog.Section("Oyun akışı");
            return world;
        }

        /// <summary>Günlük: kamu bilgisi (tanınırlık) dereceleri — herkese aynı, oyuncu + seed ile deterministik. Bant A yıldızlarının tam listesi (sıra, bilgi),
        /// draft havuzunun bant × bilgi dağılımı. Draft'ta her menajer bu dereceyle görür; sezonda scout listesindekiler bu derecede kalır.</summary>
        private static void LogPublicKnowledge(World world)
        {
            var c = GameConfig.Current;
            GameLog.Section("Kamu bilgisi — tanınırlık dereceleri (herkese aynı; oyuncu + seed ile belirlenir)");
            var stars = world.Players.Where(p => p.Ovr >= c.DraftBandA).OrderByDescending(p => p.Ovr).ThenByDescending(p => p.Value).ThenBy(p => p.Id).ToList();
            GameLog.Line(c.KnowPublicBandA
                ? $"Bant A (OVR ≥ {c.DraftBandA}, {stars.Count} oyuncu): OVR sırasıyla (eşitlikte değer) ilk {c.KnowBandAFull} TAM; kalan {Math.Max(0, stars.Count - c.KnowBandAFull)} seed'e göre karışık sırayla {c.KnowBandAGood} good / {c.KnowBandAFair} fair / gerisi none."
                : $"Bant A (OVR ≥ {c.DraftBandA}, {stars.Count} oyuncu): özel kural kapalı — herkes gibi paylara göre.");
            GameLog.Line($"Diğer oyuncular: %{c.KnowPublicPct} tam / %{c.KnowGoodPct} good / %{c.KnowFairPct} fair / %{100 - c.KnowPublicPct - c.KnowGoodPct - c.KnowFairPct} none; bandın içindeki belirsizlik çarpanı oyuncu + seed ile (good {c.KnowMinFactor:0.##}–{Knowledge.GoodMax:0.##}, fair {Knowledge.GoodMax:0.##}–{Knowledge.FairMax:0.##}, none {Knowledge.FairMax:0.##}–1). " +
                         "Draft boyunca herkes bu dereceyle görür (imza tam açar); sezonda scout listesindekiler bu derecede kalır, listede olmayanlar none.");
            GameLog.Sub($"Bant A yıldızları ({stars.Count}) — sıra, kamu bilgisi");
            GameLog.Table(new[] { "#", "Oyuncu", "Mev", "Yaş", "OVR", "Kulüp", "Değer", "Bilgi", "Çarpan" },
                stars.Select((p, i) => new[]
                {
                    (i + 1).ToString(), p.Name, p.Position.ToString(), p.Age.ToString(), p.Ovr.ToString(), p.ClubId.HasValue ? world.GetClub(p.ClubId.Value)?.Name : "serbest",
                    Money.Format(p.Value), Knowledge.PublicLabel(world, p), Knowledge.PublicFactor(world, p).ToString("0.00")
                }), new[] { true, false, false, true, true, false, true, false, true });
            GameLog.Line("Özet: " + WorldGen.DraftGenerator.InfoSummary(world, stars));
            var pool = world.Players.Where(p => WorldGen.DraftGenerator.InPool(p) && world.InDraftScope(p)).ToList();   // havuz kulüplerinin oyuncuları draft'a girmez
            GameLog.Sub($"Draft havuzu bant × kamu bilgisi ({pool.Count} oyuncu: U21'e düşenler [yaş ≤ {c.U21MaxAge} ve OVR < {c.U21MaxOvr}] ve OVR < {c.DraftBandD} hariç; lig kulüplerinin oyuncuları dahil)");
            var rows = new List<string[]>();
            var bandNames = new[] { $"A ≥{c.DraftBandA}", $"B {c.DraftBandB}–{c.DraftBandA - 1}", $"C {c.DraftBandC}–{c.DraftBandB - 1}", $"D {c.DraftBandD}–{c.DraftBandC - 1}" };
            for (int b = 0; b < 4; b++)
            {
                var l = pool.Where(p => WorldGen.DraftGenerator.Band(p) == WorldGen.DraftGenerator.Bands[b]).ToList();
                rows.Add(PoolRow(world, bandNames[b], l));
            }
            rows.Add(PoolRow(world, "Toplam", pool));
            GameLog.Table(new[] { "Bant", "Oyuncu", "tam", "good", "fair", "poor", "tam %", "GK", "D", "M", "F" }, rows, new[] { false, true, true, true, true, true, true, true, true, true, true });
        }

        private static string[] PoolRow(World world, string name, List<Player> l)
        {
            int full = l.Count(p => Knowledge.PublicLabel(world, p) == "full");
            return new[]
            {
                name, l.Count.ToString(), full.ToString(),
                l.Count(p => Knowledge.PublicLabel(world, p) == "good").ToString(), l.Count(p => Knowledge.PublicLabel(world, p) == "fair").ToString(), l.Count(p => Knowledge.PublicLabel(world, p) == "poor").ToString(),
                l.Count == 0 ? "-" : (100.0 * full / l.Count).ToString("0.0"),
                l.Count(p => p.Position.Group() == PositionGroup.Goalkeeper).ToString(), l.Count(p => p.Position.Group() == PositionGroup.Defender).ToString(),
                l.Count(p => p.Position.Group() == PositionGroup.Midfielder).ToString(), l.Count(p => p.Position.Group() == PositionGroup.Forward).ToString()
            };
        }

        private static string TierName(Tier? t) => t switch { Tier.Top => "ÜST", Tier.Mid => "ORTA", Tier.Low => "ALT", _ => "-" };

        /// <summary>Formül kalitesi raporu: niteliklerden hesaplanan OVR ile CA'dan gelen OVR'ın farkı (kişisel düzeltme öncesi). Oyun içinde fark OvrAdjust ile kapatılır.</summary>
        private static void CalibrateOvr(World world, BuildReport report)
        {
            var sample = world.Players.Where(p => p.SourceOvr > 0).ToList();
            if (sample.Count == 0) return;
            double mae = sample.Average(p => Math.Abs(p.OvrAdjust));
            report.OvrMeanError = mae;
            report.Log.Add($"OVR formülü: niteliklerden hesaplanan ile CA'dan gelen arasında ortalama mutlak fark {mae:0.00} (kişisel düzeltme ile kapatıldı)");
            var thin = world.Clubs.Where(c => world.Settings.CandidateLeagues.Contains(c.LeagueKey) && c.PlayerIds.Count < 18).ToList();
            if (thin.Count > 0)
            {
                report.Log.Add($"Uyarı: {thin.Count} aday kulübün kadrosu 18'in altında: {string.Join(", ", thin.Select(c => c.Name + "(" + c.PlayerIds.Count + ")"))}");
                GameLog.Line("UYARI — kadrosu 18'in altında aday kulüpler: " + string.Join(", ", thin.Select(c => $"{c.Name} ({c.PlayerIds.Count})")));
            }
        }
    }
}
