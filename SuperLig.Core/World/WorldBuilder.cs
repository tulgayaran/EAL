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
            report.Load = PlayerCsvLoader.Load(world, csvRows);
            report.Log.Add("Veri: " + report.Load);

            CalibrateOvr(world, report);

            // Güç grupları (yalnızca aday liglerdeki kulüpler)
            var candidates = world.Clubs.Where(c => settings.CandidateLeagues.Contains(c.LeagueKey)).ToList();
            foreach (var c in candidates)
            {
                double b11 = c.Best11(world);
                c.Tier = b11 >= settings.TopThreshold ? Tier.Top : b11 >= settings.MidThreshold ? Tier.Mid : Tier.Low;
            }
            report.TopClubs = candidates.Count(c => c.Tier == Tier.Top);
            report.MidClubs = candidates.Count(c => c.Tier == Tier.Mid);
            report.LowClubs = candidates.Count(c => c.Tier == Tier.Low);
            report.Log.Add($"Gruplar: ÜST {report.TopClubs}, ORTA {report.MidClubs}, ALT {report.LowClubs} ({candidates.Count} aday kulüp)");

            // Kura
            var rng = new Random(settings.Seed);
            var drawn = new List<Club>();
            drawn.AddRange(DrawGroup(candidates.Where(c => c.Tier == Tier.Top).ToList(), settings.TopCount, settings.MaxPerCountryInGroup, rng, report));
            drawn.AddRange(DrawGroup(candidates.Where(c => c.Tier == Tier.Mid).ToList(), settings.MidCount, settings.MaxPerCountryInGroup, rng, report));
            drawn.AddRange(DrawGroup(candidates.Where(c => c.Tier == Tier.Low).ToList(), settings.LowCount, settings.MaxPerCountryInGroup, rng, report));
            foreach (var c in drawn) { c.InSuperLig = true; world.SuperLigClubIds.Add(c.Id); }
            report.Log.Add("Kura: " + string.Join(", ", drawn.Select(c => $"{c.Name} ({c.Tier})")));

            // İnsan koltukları (kadro boş; draft ile dolar)
            for (int s = 0; s < World.HumanSeats; s++)
            {
                var h = new Club
                {
                    Id = world.NextClubId(), Name = settings.HumanClubNames[s], Country = "Türkiye", LeagueKey = "Süper Lig",
                    LeagueName = "Süper Lig", IsHuman = true, Seat = s, InSuperLig = true, ManagerName = $"Menajer {s + 1}"
                };
                world.AddClub(h);
                world.SuperLigClubIds.Add(h.Id);
            }

            // Fikstür + takvim
            world.Fixture = Fixture.Generate(world.SuperLigClubIds, rng, settings.FirstMatchDay);
            world.Calendar = new GameCalendar { Today = settings.SeasonStart, Season = 1 };
            world.Calendar.Events.Add(new CalendarEvent { Date = settings.SeasonStart, Type = CalendarEventType.SeasonStart, Text = "Sezon başı" });
            world.Calendar.Events.Add(new CalendarEvent { Date = settings.SeasonStart, Type = CalendarEventType.TransferWindowOpen, Text = "Yaz transfer penceresi açıldı" });
            world.Calendar.Events.Add(new CalendarEvent { Date = new DateTime(settings.SeasonStart.Year, 9, 1), Type = CalendarEventType.TransferWindowClose, Text = "Yaz transfer penceresi kapandı" });
            world.Calendar.Events.Add(new CalendarEvent { Date = new DateTime(settings.SeasonStart.Year + 1, 1, 1), Type = CalendarEventType.TransferWindowOpen, Text = "Kış transfer penceresi açıldı" });
            world.Calendar.Events.Add(new CalendarEvent { Date = new DateTime(settings.SeasonStart.Year + 1, 2, 1), Type = CalendarEventType.TransferWindowClose, Text = "Kış transfer penceresi kapandı" });
            foreach (var r in Enumerable.Range(1, world.Fixture.RoundCount))
            {
                var date = world.Fixture.Round(r).First().Date;
                world.Calendar.Events.Add(new CalendarEvent { Date = date, Type = CalendarEventType.MatchDay, Round = r, Text = $"{r}. hafta" });
            }
            var last = world.Fixture.Matches.Max(m => m.Date);
            world.Calendar.Events.Add(new CalendarEvent { Date = last.AddDays(7), Type = CalendarEventType.SeasonEnd, Text = "Sezon sonu" });
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
            report.Log.Add($"Fikstür: {world.Fixture.RoundCount} tur, {world.Fixture.Matches.Count} maç; {settings.FirstMatchDay:dd.MM.yyyy} → {last:dd.MM.yyyy}");
            return world;
        }

        /// <summary>Gruptan rastgele n kulüp; aynı ülkeden en fazla maxPerCountry, aşılırsa grup yeniden çekilir.</summary>
        private static List<Club> DrawGroup(List<Club> pool, int n, int maxPerCountry, Random rng, BuildReport report)
        {
            if (pool.Count < n) throw new InvalidOperationException($"grupta yeterli kulüp yok: {pool.Count} < {n}");
            for (int attempt = 1; attempt <= 1000; attempt++)
            {
                report.DrawAttempts++;
                var pick = pool.OrderBy(_ => rng.Next()).Take(n).ToList();
                if (pick.GroupBy(c => c.Country).All(g => g.Count() <= maxPerCountry)) return pick;
            }
            throw new InvalidOperationException("kura kuralı sağlanamadı");
        }

        /// <summary>Formül kalitesi raporu: ham OVR ile EA OVR farkı (kişisel düzeltme öncesi). Oyun içinde fark OvrAdjust ile kapatılır.</summary>
        private static void CalibrateOvr(World world, BuildReport report)
        {
            var sample = world.Players.Where(p => p.SourceOvr > 0).ToList();
            if (sample.Count == 0) return;
            double mae = sample.Average(p => Math.Abs(p.OvrAdjust));
            report.OvrMeanError = mae;
            report.Log.Add($"OVR formülü: ham hesap ile EA arasında ortalama mutlak fark {mae:0.00} (kişisel düzeltme ile kapatıldı)");
            var thin = world.Clubs.Where(c => world.Settings.CandidateLeagues.Contains(c.LeagueKey) && c.PlayerIds.Count < 18).ToList();
            if (thin.Count > 0) report.Log.Add($"Uyarı: {thin.Count} aday kulübün kadrosu 18'in altında: {string.Join(", ", thin.Select(c => c.Name + "(" + c.PlayerIds.Count + ")"))}");
        }
    }
}
