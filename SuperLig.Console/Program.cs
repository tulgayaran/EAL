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

            // Araç: türetilmiş sütunları CSV'ye yaz — potansiyel, CA/PA yıldızı, niteliklerin FM ölçeği (_20) (bir kez; oyun CSV'den okur)
            //   SuperLig.Console csv-turet [kaynak.csv] [hedef.csv]   (hedef verilmezse kaynağın üzerine yazar)
            if (args.Length > 0 && (args[0].Equals("csv-turet", StringComparison.OrdinalIgnoreCase) || args[0].Equals("potansiyel-yaz", StringComparison.OrdinalIgnoreCase)))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                string dst = args.Length > 2 ? args[2] : src;
                string tmp = dst + ".tmp";
                int n = PotentialGenerator.WriteCsv(src, tmp, PotentialGenerator.CsvSeed);
                File.Copy(tmp, dst, true); File.Delete(tmp);
                Console.WriteLine($"{n} satır yazıldı → {dst}  (sütunlar: {PlayerCsvLoader.PotentialColumn}, {PlayerCsvLoader.CaStarsColumn}, {PlayerCsvLoader.PaStarsColumn}, Tackling, " +
                                  $"{GkAttributeGenerator.Generated.Length} kaleci ek niteliği, {HiddenInfo.Count} gizli nitelik, {Attributes.Count}× *{PlayerCsvLoader.FmSuffix}; seed {PotentialGenerator.CsvSeed})");
                return 0;
            }

            string csv = args.Length > 0 ? args[0] : FindCsv();
            if (csv == null || !File.Exists(csv)) { Console.Error.WriteLine("CSV bulunamadı. Kullanım: SuperLig.Console <FC26_Oyuncular_Duzeltilmis.csv> [seed]"); return 1; }
            Console.WriteLine("Ayar: " + GameConfig.Load(Path.Combine(Path.GetDirectoryName(csv), GameConfig.FileName)) + " → " + GameConfig.Current);
            int seed = args.Length > 1 && int.TryParse(args[1], out var s) ? s : 2026;
            if (seed == 0) seed = Environment.TickCount & 0x7fffffff;   // 0 = her çalıştırmada yeni kura

            // Günlük: konsolun kendi bin klasörüne (proje klasörlerini kirletmesin); oyunda proje kökü / exe yanı
            string logPath = Path.Combine(AppContext.BaseDirectory, "SuperLig.log");
            GameLog.Start(logPath, "SuperLig günlüğü — konsol testi");
            Console.WriteLine("Günlük: " + GameLog.Path);

            var settings = new WorldSettings { Seed = seed, DevFillHumanSquads = true };   // GEÇİCİ: draft yazılana kadar test kadrosu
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
            Console.WriteLine($"KADRO: {sample.Name}  (OVR yalnızca burada kontrol için görünür; nitelikler 1–20)");
            var show = new[] { Attr.Finishing, Attr.ShortPassing, Attr.Dribbling, Attr.Tackling, Attr.SprintSpeed, Attr.Strength, Attr.GkReflexes };
            Console.WriteLine($"  {"Ad",-24} {"Yaş",3} {"Mev",-4} {"Alt",-10} {string.Join(" ", show.Select(a => $"{AttrInfo.Code(a),3}"))}  CA   OVR(EA)");
            foreach (var p in world.PlayersOf(sample).OrderBy(p => p.Position).ThenByDescending(p => p.Ovr))
            {
                string alt = string.Join("/", p.AltPositions);
                string vals = string.Join(" ", show.Select(a => $"{p.Attributes.Fm(a),3}"));
                Console.WriteLine($"  {p.Name,-24} {p.Age,3} {p.Position,-4} {alt,-10} {vals}  {StarRating.Text(p.CurrentStars),-5} {p.Ovr,3}({p.SourceOvr})");
            }
            Console.WriteLine();

            // Havuz özeti
            var pool = world.TransferPool.ToList();
            Console.WriteLine($"Transfer havuzu: {pool.Count} oyuncu; ≤21 yaş & OVR<70: {pool.Count(p => p.Age <= 21 && p.Ovr < 70)}");
            Console.WriteLine();

            // Oturum: 1 insan koltuğu, birkaç gün ilerlet
            var session = new GameSession(world, occupiedSeats: 1);
            session.Execute(new SetManagerNameCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK" });
            session.Execute(new SetBudgetCommand { Seat = 0, MainTeam = 360_000_000, Facilities = 90_000_000, Stadium = 90_000_000, Scout = 45_000_000, Coach = 45_000_000, Youth = 90_000_000 });
            DraftGenerator.Start(world, session.SeatOccupied, seed);
            var dl = world.Draft.Seats[0];
            Console.WriteLine($"Draft listesi: {dl.Offered.Count} oyuncu (A {dl.BandCounts[0]}, B {dl.BandCounts[1]}, C {dl.BandCounts[2]}, D {dl.BandCounts[3]}); ilk 5: " +
                              string.Join(", ", dl.Offered.Take(5).Select(id => { var p = world.GetPlayer(id); return $"{p.Name} {p.Ovr} {Money.Format(p.Value)}"; })));
            foreach (var id in dl.Offered.Where(id => world.GetPlayer(id).Ovr < 80).Take(26)) session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
            Console.WriteLine("Draft gönder: " + (session.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok") + $" — sorun: {session.DraftProblem(0) ?? "yok"}");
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

            // Kaydet / yükle (bu iki yeniden kurulum günlüğe yazılmasın)
            GameLog.Close();
            var fresh = WorldBuilder.Build(CsvReader.ReadFile(csv), new WorldSettings { Seed = seed }, out _);
            var data = SaveGame.Capture(session, fresh);
            string savePath = Path.Combine(Path.GetTempPath(), "superlig_test.json");
            SaveGame.WriteFile(savePath, data);
            var restored = SaveGame.Restore(SaveGame.ReadFile(savePath), CsvReader.ReadFile(csv), new WorldSettings(), 1, out _);
            var hc = restored.World.GetHumanClub(0);
            Console.WriteLine($"Kayıt: {new FileInfo(savePath).Length} bayt → geri yüklendi: {restored.World.Calendar.Today:dd.MM.yyyy}, {hc.Name} / {hc.ManagerName}, inbox {restored.Inbox[0].Count}");
            GameLog.Close();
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
