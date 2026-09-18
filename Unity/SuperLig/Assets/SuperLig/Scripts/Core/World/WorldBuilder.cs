using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Yeni oyun dünyası kurar: CSV → kulüpler/oyuncular → güç grupları → seed'li kura (16 kulüp)
    /// → 4 insan koltuğu → fikstür → takvim. Aynı seed aynı dünyayı verir (host paylaşır).
    /// </summary>
    public static class WorldBuilder
    {
        public sealed class BuildReport
        {
            public PlayerCsvLoader.LoadReport Load;
            public int TopClubs, MidClubs, LowClubs;
            public int DrawAttempts;
            public double OvrMeanError;      // hesaplanan OVR – EA OVR (kalibrasyon bilgisi)
            public List<string> Log { get; } = new List<string>();
        }

        public static World Build(IEnumerable<string[]> csvRows, WorldSettings settings, out BuildReport report)
        {
            report = new BuildReport();
            var world = new World { Settings = settings };

            GameLog.Section("Dünya kurulumu — ayarlar");
            GameLog.Line($"Seed: {settings.Seed}   (aynı seed → aynı kura, aynı fikstür)");
            GameLog.Line($"Eşikler: ÜST ≥ {settings.TopThreshold}, ORTA ≥ {settings.MidThreshold}; kura {settings.TopCount}/{settings.MidCount}/{settings.LowCount}; bir grupta aynı ülkeden en fazla {settings.MaxPerCountryInGroup}");
            GameLog.Line($"Aday ligler: {string.Join(", ", settings.CandidateLeagues)}");
            GameLog.Line($"Sezon başı {settings.SeasonStart:dd.MM.yyyy}, ilk maç {settings.FirstMatchDay:dd.MM.yyyy}");

            GameLog.Section("Veri yükleme");
            report.Load = PlayerCsvLoader.Load(world, csvRows);
            report.Log.Add("Veri: " + report.Load);
            GameLog.Line(report.Load.ToString());
            foreach (var w in report.Load.Warnings.Take(20)) GameLog.Line("uyarı: " + w);
            var byLeague = world.Clubs.GroupBy(c => c.LeagueKey).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new[] { g.Key, g.Count().ToString(), g.Sum(c => c.PlayerIds.Count).ToString() });
            GameLog.Sub("Ligler (kulüp / oyuncu sayısı)");
            GameLog.Table(new[] { "Lig", "Kulüp", "Oyuncu" }, byLeague, new[] { false, true, true });

            CalibrateOvr(world, report);
            Rating.GkAttributeGenerator.Assign(world, Rating.PotentialGenerator.CsvSeed);   // CSV'de yoksa; sabit seed → CSV ile aynı değerler
            Rating.PotentialGenerator.Assign(world, settings.Seed);
            Rating.HiddenAttributeGenerator.Assign(world, Rating.PotentialGenerator.CsvSeed);   // CSV'de yoksa; potansiyelden sonra (Ambition)
            Rating.MarketValue.Assign(world, Rating.PotentialGenerator.CsvSeed);   // piyasa değeri: TM_Value ya da formül
            Rating.WageModel.Assign(world, Rating.PotentialGenerator.CsvSeed);       // yıllık maaş (OVR bazlı formül)

            // Güç grupları (yalnızca aday liglerdeki kulüpler)
            var allCandidates = world.Clubs.Where(c => settings.CandidateLeagues.Contains(c.LeagueKey)).ToList();
            Rating.StarRating.LogDistribution("Yıldız dağılımı — aday liglerin tüm oyuncuları (kalibrasyon kontrolü)", allCandidates.SelectMany(world.PlayersOf));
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
            report.Log.Add($"Gruplar: ÜST {report.TopClubs}, ORTA {report.MidClubs}, ALT {report.LowClubs} ({candidates.Count} aday kulüp)");

            GameLog.Section("Güç grupları (Best11 = 1 kaleci + en iyi 10 saha oyuncusu, ortalama OVR)");
            GameLog.Line($"{allCandidates.Count} aday kulüp, {excluded.Count} elendi → {candidates.Count} kulüp: ÜST {report.TopClubs}, ORTA {report.MidClubs}, ALT {report.LowClubs}");
            if (excluded.Count > 0) GameLog.Line($"Kuraya girmeyenler (kadro < {settings.MinSquadForDraw} ya da 11 kurulamıyor): " + string.Join(", ", excluded.Select(c => $"{c.Name} ({c.PlayerIds.Count})")));
            GameLog.Table(new[] { "#", "Kulüp", "Ülke", "Lig", "Kadro", "Best11", "Grup" },
                candidates.OrderByDescending(c => c.Best11(world)).Select((c, i) => new[] { (i + 1).ToString(), c.Name, c.Country, c.LeagueName, c.PlayerIds.Count.ToString(), c.Best11(world).ToString("0.00"), TierName(c.Tier) }),
                new[] { true, false, false, false, true, true, false });

            // Kura
            GameLog.Section($"Kura (seed {settings.Seed})");
            var rng = new Random(settings.Seed);
            var drawn = new List<Club>();
            // İnsan sayısı 4'ten azsa boş kalan koltuklar gerçek kulüple dolar: 1. fazla → ÜST, 2. fazla → ORTA, 3. fazla → ALT (7/6/3 → 3 insan 8/6/3, 2 insan 8/7/3, 1 insan 8/7/4)
            int extra = World.HumanSeats - settings.HumanCount;
            int topCount = settings.TopCount + (extra >= 1 ? 1 : 0), midCount = settings.MidCount + (extra >= 2 ? 1 : 0), lowCount = settings.LowCount + (extra >= 3 ? 1 : 0);
            GameLog.Line($"İnsan menajer: {settings.HumanCount}; gerçek kulüp {World.SuperLigSize - settings.HumanCount} → kura {topCount}/{midCount}/{lowCount}");
            drawn.AddRange(DrawGroup(candidates.Where(c => c.Tier == Tier.Top).ToList(), topCount, settings.MaxPerCountryInGroup, rng, report, "ÜST", world));
            drawn.AddRange(DrawGroup(candidates.Where(c => c.Tier == Tier.Mid).ToList(), midCount, settings.MaxPerCountryInGroup, rng, report, "ORTA", world));
            drawn.AddRange(DrawGroup(candidates.Where(c => c.Tier == Tier.Low).ToList(), lowCount, settings.MaxPerCountryInGroup, rng, report, "ALT", world));
            foreach (var c in drawn) { c.InSuperLig = true; world.SuperLigClubIds.Add(c.Id); }
            report.Log.Add("Kura: " + string.Join(", ", drawn.Select(c => $"{c.Name} ({c.Tier})")));
            GameLog.Sub($"Sonuç — Süper Lig'in {drawn.Count} gerçek kulübü");
            GameLog.Table(new[] { "Grup", "Kulüp", "Ülke", "Best11" },
                drawn.Select(c => new[] { TierName(c.Tier), c.Name, c.Country, c.Best11(world).ToString("0.00") }), new[] { false, false, false, true });
            GameLog.Line($"Toplam deneme sayısı: {report.DrawAttempts} (ülke kuralı tutmayınca grup yeniden çekilir)");
            Rating.StarRating.LogDistribution($"Yıldız dağılımı — Süper Lig'in {drawn.Count} gerçek kulübü", drawn.SelectMany(world.PlayersOf));
            var thinDrawn = drawn.Where(c => c.PlayerIds.Count < settings.TargetSquadSize).ToList();
            if (thinDrawn.Count > 0)
                GameLog.Line($"Takviye bekleyenler (kadro < {settings.TargetSquadSize}; insan kadroları belli olunca havuzdan tamamlanır): " +
                             string.Join(", ", thinDrawn.Select(c => $"{c.Name} ({c.PlayerIds.Count})")));

            // İnsan koltukları (kadro boş; draft ile dolar)
            for (int s = 0; s < settings.HumanCount; s++)
            {
                var h = new Club
                {
                    Id = world.NextClubId(), Name = settings.HumanClubNames[s], Country = "Turkey", LeagueKey = "Süper Lig",
                    LeagueName = "Süper Lig", IsHuman = true, Seat = s, InSuperLig = true, ManagerName = $"Manager {s + 1}",
                    ShortName = $"TM{s + 1}", StadiumName = $"{settings.HumanClubNames[s]} Arena"
                };
                world.AddClub(h);
                world.SuperLigClubIds.Add(h.Id);
            }

            GameLog.Section("İnsan koltukları");
            foreach (var h in world.Clubs.Where(c => c.IsHuman)) GameLog.Line($"Koltuk {h.Seat}: {h.Name} — menajer {h.ManagerName}, kadro boş (draft bekliyor)");

            // Fikstür + takvim
            var fixtureLog = new List<string>();
            var humanIds = new HashSet<int>(world.Clubs.Where(c => c.IsHuman).Select(c => c.Id));
            world.Fixture = Fixture.Generate(world.SuperLigClubIds, rng, settings.FirstMatchDay, humanIds, settings.NoHumanClashRounds, fixtureLog);
            GameLog.Section("Fikstür (çift devreli, 38 hafta; daire şablonu, sıra seed ile karıştırıldı)");
            GameLog.Sub($"Kural: ilk {settings.NoHumanClashRounds} haftada insan–insan maçı yok");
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
            world.Calendar.Events.Add(new CalendarEvent { Date = settings.SeasonStart, Type = CalendarEventType.TransferWindowOpen, Text = "Summer transfer window opens" });
            world.Calendar.Events.Add(new CalendarEvent { Date = new DateTime(settings.SeasonStart.Year, 9, 1), Type = CalendarEventType.TransferWindowClose, Text = "Summer transfer window closes" });
            world.Calendar.Events.Add(new CalendarEvent { Date = new DateTime(settings.SeasonStart.Year + 1, 1, 1), Type = CalendarEventType.TransferWindowOpen, Text = "Winter transfer window opens" });
            world.Calendar.Events.Add(new CalendarEvent { Date = new DateTime(settings.SeasonStart.Year + 1, 2, 1), Type = CalendarEventType.TransferWindowClose, Text = "Winter transfer window closes" });
            foreach (var r in Enumerable.Range(1, world.Fixture.RoundCount))
            {
                var date = world.Fixture.Round(r).First().Date;
                world.Calendar.Events.Add(new CalendarEvent { Date = date, Type = CalendarEventType.MatchDay, Round = r, Text = $"Matchday {r}" });
            }
            var last = world.Fixture.Matches.Max(m => m.Date);
            world.Calendar.Events.Add(new CalendarEvent { Date = last.AddDays(7), Type = CalendarEventType.SeasonEnd, Text = "Season end" });
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
            report.Log.Add($"Fikstür: {world.Fixture.RoundCount} tur, {world.Fixture.Matches.Count} maç; {settings.FirstMatchDay:dd.MM.yyyy} → {last:dd.MM.yyyy}");
            GameLog.Section("Takvim olayları");
            foreach (var e in world.Calendar.Events.Where(e => e.Type != CalendarEventType.MatchDay)) GameLog.Line(e.ToString());
            GameLog.Line($"+ {world.Fixture.RoundCount} maç günü (yukarıdaki fikstür)");
            GameLog.Section("Oyun akışı");
            return world;
        }

        /// <summary>Gruptan rastgele n kulüp; aynı ülkeden en fazla maxPerCountry, aşılırsa grup yeniden çekilir.</summary>
        private static List<Club> DrawGroup(List<Club> pool, int n, int maxPerCountry, Random rng, BuildReport report, string groupName, World world)
        {
            if (pool.Count < n) throw new InvalidOperationException($"grupta yeterli kulüp yok: {pool.Count} < {n}");
            GameLog.Sub($"{groupName} grubu — torbada {pool.Count} kulüp, {n} çekilecek");
            GameLog.Line("Torba: " + string.Join(", ", pool.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => c.Name)));
            for (int attempt = 1; attempt <= 1000; attempt++)
            {
                report.DrawAttempts++;
                var pick = pool.OrderBy(_ => rng.Next()).Take(n).ToList();
                var byCountry = pick.GroupBy(c => c.Country).Select(g => $"{g.Key} {g.Count()}").ToList();
                bool ok = pick.GroupBy(c => c.Country).All(g => g.Count() <= maxPerCountry);
                GameLog.Line($"Deneme {attempt}: {string.Join(", ", pick.Select(c => c.Name))}  [{string.Join(", ", byCountry)}] → {(ok ? "GEÇERLİ" : "aynı ülkeden fazla, yeniden")}");
                if (ok) return pick;
            }
            throw new InvalidOperationException("kura kuralı sağlanamadı");
        }

        private static string TierName(Tier? t) => t switch { Tier.Top => "ÜST", Tier.Mid => "ORTA", Tier.Low => "ALT", _ => "-" };

        /// <summary>Formül kalitesi raporu: ham OVR ile EA OVR farkı (kişisel düzeltme öncesi). Oyun içinde fark OvrAdjust ile kapatılır.</summary>
        private static void CalibrateOvr(World world, BuildReport report)
        {
            var sample = world.Players.Where(p => p.SourceOvr > 0).ToList();
            if (sample.Count == 0) return;
            double mae = sample.Average(p => Math.Abs(p.OvrAdjust));
            report.OvrMeanError = mae;
            report.Log.Add($"OVR formülü: ham hesap ile EA arasında ortalama mutlak fark {mae:0.00} (kişisel düzeltme ile kapatıldı)");
            var thin = world.Clubs.Where(c => world.Settings.CandidateLeagues.Contains(c.LeagueKey) && c.PlayerIds.Count < 18).ToList();
            if (thin.Count > 0)
            {
                report.Log.Add($"Uyarı: {thin.Count} aday kulübün kadrosu 18'in altında: {string.Join(", ", thin.Select(c => c.Name + "(" + c.PlayerIds.Count + ")"))}");
                GameLog.Line("UYARI — kadrosu 18'in altında aday kulüpler: " + string.Join(", ", thin.Select(c => $"{c.Name} ({c.PlayerIds.Count})")));
            }
        }
    }
}
