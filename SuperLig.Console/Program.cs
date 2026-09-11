using System;
using System.IO;
using System.Linq;
using System.Text;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Save;
using SuperLig.Core.WorldGen;

namespace SuperLig.ConsoleApp
{
    /// <summary>Çekirdeği Unity olmadan denemek için konsol: dünya kur, listele, birkaç gün ilerlet, kaydet/yükle.</summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            string csv = args.Length > 0 ? args[0] : FindCsv();
            if (csv == null || !File.Exists(csv)) { Console.Error.WriteLine("CSV bulunamadı. Kullanım: SuperLig.Console <FC26_Oyuncular_Duzeltilmis.csv> [seed]"); return 1; }
            int seed = args.Length > 1 && int.TryParse(args[1], out var s) ? s : 2026;

            var settings = new WorldSettings { Seed = seed };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var world = WorldBuilder.Build(CsvReader.ReadFile(csv), settings, out var report);
            Console.WriteLine($"Dünya kuruldu ({sw.ElapsedMilliseconds} ms), seed {seed}");
            foreach (var l in report.Log) Console.WriteLine("  " + l);
            Console.WriteLine();

            // 20 takım
            Console.WriteLine("SÜPER LİG");
            foreach (var c in world.SuperLigClubs.OrderBy(c => c.IsHuman).ThenBy(c => c.Tier).ThenByDescending(c => c.Best11(world)))
                Console.WriteLine($"  {c.Name,-22} {c.Country,-10} {(c.IsHuman ? "İNSAN" : c.Tier.ToString()),-6} Best11 {c.Best11(world),5:0.0}  kadro {c.PlayerIds.Count}");
            Console.WriteLine();

            // Örnek kadro
            var sample = world.SuperLigClubs.First(c => !c.IsHuman);
            Console.WriteLine($"KADRO: {sample.Name}  (OVR yalnızca burada kontrol için görünür)");
            Console.WriteLine($"  {"Ad",-24} {"Yaş",3} {"Mev",-4} {"Alt",-10} PAC SHO PAS DRI DEF PHY  OVR(EA)");
            foreach (var p in world.PlayersOf(sample).OrderBy(p => p.Position).ThenByDescending(p => p.Ovr))
            {
                string alt = string.Join("/", p.AltPositions);
                string main = p.IsGoalkeeper
                    ? string.Join(" ", Enumerable.Range(0, 6).Select(i => $"{RatingCalculator.GkMain(p.Attributes, i),3}"))
                    : string.Join(" ", Enum.GetValues(typeof(MainAttr)).Cast<MainAttr>().Select(m => $"{p.Main(m),3}"));
                Console.WriteLine($"  {p.Name,-24} {p.Age,3} {p.Position,-4} {alt,-10} {main}  {p.Ovr,3}({p.SourceOvr})");
            }
            Console.WriteLine();

            // Havuz özeti
            var pool = world.TransferPool.ToList();
            Console.WriteLine($"Transfer havuzu: {pool.Count} oyuncu; ≤21 yaş & OVR<70: {pool.Count(p => p.Age <= 21 && p.Ovr < 70)}");
            Console.WriteLine();

            // Oturum: 1 insan koltuğu, birkaç gün ilerlet
            var session = new GameSession(world, occupiedSeats: 1);
            session.Execute(new SetManagerNameCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK" });
            Console.WriteLine($"Takvim: {world.Calendar.Today:dd.MM.yyyy}; ilk maç {settings.FirstMatchDay:dd.MM.yyyy}");
            for (int i = 0; i < 5; i++) session.Execute(new ContinueCommand { Seat = 0 });
            Console.WriteLine($"5 Continue sonrası: {world.Calendar.Today:dd.MM.yyyy} (gün {world.Calendar.DayIndex})");
            Console.WriteLine("Gelen kutusu:");
            foreach (var m in session.Inbox[0]) Console.WriteLine($"  {m.Date:dd.MM} [{m.Kind}] {m.Title}");
            Console.WriteLine();

            // İlk hafta fikstürü
            Console.WriteLine("1. HAFTA");
            foreach (var m in world.Fixture.Round(1))
                Console.WriteLine($"  {world.GetClub(m.HomeClubId).Name,-22} v {world.GetClub(m.AwayClubId).Name}");
            Console.WriteLine();

            // Kaydet / yükle
            var fresh = WorldBuilder.Build(CsvReader.ReadFile(csv), new WorldSettings { Seed = seed }, out _);
            var data = SaveGame.Capture(session, fresh);
            string savePath = Path.Combine(Path.GetTempPath(), "superlig_test.json");
            SaveGame.WriteFile(savePath, data);
            var restored = SaveGame.Restore(SaveGame.ReadFile(savePath), CsvReader.ReadFile(csv), new WorldSettings(), 1, out _);
            var hc = restored.World.GetHumanClub(0);
            Console.WriteLine($"Kayıt: {new FileInfo(savePath).Length} bayt → geri yüklendi: {restored.World.Calendar.Today:dd.MM.yyyy}, {hc.Name} / {hc.ManagerName}, inbox {restored.Inbox[0].Count}");
            return 0;
        }

        private static string FindCsv()
        {
            var dir = AppContext.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                var p = Path.Combine(dir, "Data", "FC26_Oyuncular_Duzeltilmis.csv");
                if (File.Exists(p)) return p;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }
    }
}
