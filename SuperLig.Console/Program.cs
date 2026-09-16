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

            // Araç: ad araması denemesi — SuperLig.Console ara "kyl mba" gundogan ...  (PlayerSearch: aksan/büyük-küçük duyarsız, parçalı)
            if (args.Length > 1 && args[0].Equals("ara", StringComparison.OrdinalIgnoreCase))
            {
                string src = FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                var w = new World(); PlayerCsvLoader.Load(w, CsvReader.ReadFile(src));
                foreach (var q in args.Skip(1))
                    Console.WriteLine($"{q,-14} → {string.Join(", ", PlayerSearch.Find(w.Players, q, 5).Select(p => $"{p.Name} ({p.SourceOvr})"))}");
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

            // Oturum: 2 insan koltuğu (draft + açık artırma denemesi), birkaç gün ilerlet
            var session = new GameSession(world, occupiedSeats: 2);
            session.Execute(new SetManagerNameCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK" });
            session.Execute(new SetBudgetCommand { Seat = 0, Facilities = 90_000_000, Scout = 45_000_000, Coach = 45_000_000, Youth = 90_000_000 });
            session.Execute(new SetManagerNameCommand { Seat = 1, ManagerName = "Mehmet", ClubName = "Florya FK" });
            session.Execute(new SetBudgetCommand { Seat = 1, Facilities = 45_000_000, Scout = 135_000_000, Coach = 45_000_000, Youth = 90_000_000 });
            DraftGenerator.Start(world, session.SeatOccupied, seed);
            var dl = world.Draft.Seats[0];
            // 1) Ön seçim: arama ile 3 oyuncu (2'si A bandından → scout listesinden düşer, 1'i B bandından → yerine aynı banttan başkası)
            var picks = world.Players.Where(p => p.Ovr >= 86 && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman)).OrderByDescending(p => p.Value).Take(2)
                .Concat(world.Players.Where(p => p.Ovr == 80 && p.Age > 21).OrderByDescending(p => p.Value).Take(1)).ToList();
            foreach (var p in picks) Console.WriteLine("  ön seçim: " + session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = p.Id }).Message + $" — {p.Name} {p.Ovr} {Money.Format(p.Value)}");
            Console.WriteLine("Ön seçim gönder: " + (session.Execute(new DraftPicksSubmitCommand { Seat = 0 }).Message ?? "ok") + $" → adım {dl.Phase}");
            Console.WriteLine($"Scout listesi: {dl.Offered.Count} oyuncu (A {dl.BandCounts[0]}, B {dl.BandCounts[1]}, C {dl.BandCounts[2]}, D {dl.BandCounts[3]}; A'dan düşen ön seçim {dl.ReplacedInBandA}); " +
                              $"ön seçimler listede mi: {picks.Any(p => dl.IsOffered(p.Id))}; ilk 5: " +
                              string.Join(", ", dl.Offered.Take(5).Select(id => { var p = world.GetPlayer(id); return $"{p.Name} {p.Ovr} {Money.Format(p.Value)}"; })));
            // 2) Scout listesinden tamamla (liste dışı deneme reddedilmeli)
            var outsider = world.Players.First(p => p.Ovr == 78 && !dl.IsOffered(p.Id) && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman));
            Console.WriteLine("  liste dışı ekleme: " + session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = outsider.Id }).Message);
            foreach (var id in dl.Offered.Where(id => world.GetPlayer(id).Ovr < 80).Take(23)) session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
            foreach (var id in dl.Offered.Where(id => world.GetPlayer(id).IsGoalkeeper && !dl.InWish(id)).Take(2)) session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
            Console.WriteLine("Draft gönder (0): " + (session.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok") + $" — adım {dl.Phase}, liste {dl.Wish.Count} (ön seçim {dl.PrePicks.Count})");
            // Koltuk 1: ön seçim yok; scout listesinden 25 oyuncu, bunların 6'sı koltuk 0'ın listesinden (çakışma → açık artırma)
            session.Execute(new DraftPicksSubmitCommand { Seat = 1 });
            var d2 = world.Draft.Seats[1];
            foreach (var id in dl.Wish.Where(id => d2.IsOffered(id)).Take(6)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
            foreach (var id in d2.Offered.Where(id => world.GetPlayer(id).IsGoalkeeper && !d2.InWish(id) && !dl.InWish(id)).Take(2)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
            foreach (var id in d2.Offered.Where(id => !d2.InWish(id) && !dl.InWish(id) && world.GetPlayer(id).Ovr < 82).Take(25 - d2.Wish.Count)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
            Console.WriteLine("Draft gönder (1): " + (session.Execute(new DraftSubmitCommand { Seat = 1 }).Message ?? "ok") + $" — liste {d2.Wish.Count}; evre {world.Draft.Stage}, çakışan {world.Draft.Auction.Count}, sıra koltuk {world.Draft.AuctionTurnSeat}");
            // Açık artırma (tek tek): koltuk 0 ilk 3 oyuncuda 3 kez artırır, sonra pas; koltuk 1 ilk oyuncuda 2 kez artırır, ikincide hiç teklif vermez (0 da vermezse → vazgeçildi), gerisine ilk teklifi verir
            int guard = 0;
            while (world.Draft.Stage == DraftStage.Auction && guard++ < 200)
            {
                var a = world.Draft.CurrentAuction; int t = world.Draft.AuctionTurnSeat; var p = world.GetPlayer(a.PlayerId);
                int idx = world.Draft.AuctionIndex, myBids = a.History.Count(h => h.Seat == t);
                bool raise = t == 0 ? (idx == 1 ? false : myBids < 3) : (idx == 0 ? myBids < 2 : idx == 1 ? false : myBids < 1);
                var cmd = raise ? new AuctionBidCommand { Seat = t, Amount = a.MinBid(p.Value) } : new AuctionBidCommand { Seat = t, Pass = true };
                var r = session.Execute(cmd);
                if (!r.Ok) { Console.WriteLine($"  {p.Name}: koltuk {t} RED {r.Message}"); break; }
                Console.WriteLine($"  {idx + 1}. {p.Name,-20} koltuk {t}: {(raise ? Money.Format(cmd.Amount) : "pas")}{(a.Closed ? (a.Sold ? "  → SATILDI" : "  → VAZGEÇİLDİ") : "")}");
            }
            foreach (var a in world.Draft.Auction) Console.WriteLine($"  {world.GetPlayer(a.PlayerId).Name,-22} değer {Money.Format(world.GetPlayer(a.PlayerId).Value),-8} → {(a.Sold ? $"{world.GetHumanClub(a.LeaderSeat).Name} {Money.Format(a.Bid)}" : "vazgeçildi")}  ({a.History.Count} teklif)");
            Console.WriteLine($"Evre {world.Draft.Stage}; kadro 0: {world.GetHumanClub(0).PlayerIds.Count} (bütçe {Money.Format(world.GetHumanClub(0).TransferBudget)}), kadro 1: {world.GetHumanClub(1).PlayerIds.Count} (bütçe {Money.Format(world.GetHumanClub(1).TransferBudget)}); kalan istek 0/1: {dl.Wish.Count}/{d2.Wish.Count}");
            // Pazarlık: koltuk 0 — ilk 3 oyuncuya değer/maaş teklif (çoğu karşı teklif), 4.'ye absürt (%50) teklif → masadan kalkmalı; karşı teklifleri kabul ederek imzala; kalanına DONE
            var hc0 = world.GetHumanClub(0);
            int negIdx = 0;
            foreach (var id in dl.Wish.Take(4).ToList())
            {
                var p = world.GetPlayer(id); bool absurd = negIdx++ == 3;
                var r = session.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = id, Fee = absurd ? p.Value / 2 : p.Value, Wage = absurd ? p.Wage / 2 : p.Wage });
                Console.WriteLine($"  pazarlık {p.Name} ({Money.Format(p.Value)}/{Money.Format(p.Wage)}): {r.Message}");
                var n = session.GetNegotiation(0, id);
                for (int k = 0; k < 6 && n.Status == NegotiationStatus.Open; k++)
                {
                    r = session.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = id, Fee = n.CounterFee > 0 ? n.CounterFee : n.LastFee, Wage = n.CounterWage > 0 ? n.CounterWage : n.LastWage });
                    Console.WriteLine($"     tur {n.Round}: {r.Message}");
                }
            }
            Console.WriteLine("Pazarlık bitir (0): " + (session.Execute(new NegotiationDoneCommand { Seat = 0 }).Message ?? "ok") + $"; (1): " + (session.Execute(new NegotiationDoneCommand { Seat = 1 }).Message ?? "ok") + $" → evre {world.Draft.Stage}, transfer {world.Draft.Transfers.Count}, ikame {world.Draft.Transfers.Count(t => t.ReplacementId.HasValue)}");
            Console.WriteLine($"Kadro 0: {hc0.PlayerIds.Count} oyuncu, kasa {Money.Format(hc0.TransferBudget)}; reddedenler {hc0.RefusedPlayerIds.Count}");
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

            // Kaydet / yükle: TAM kayıt (ikili + gzip), dünya dosyadan gelir (CSV/seed gerekmez)
            string savePath = Path.Combine(Path.GetTempPath(), "superlig_test" + SaveGame.Extension);
            var swSave = System.Diagnostics.Stopwatch.StartNew();
            SaveGame.WriteFile(savePath, session, 0);
            long saveMs = swSave.ElapsedMilliseconds; swSave.Restart();
            var hdr = SaveGame.ReadHeader(savePath);
            var restored = SaveGame.ReadFile(savePath, out int localSeat);
            var hc = restored.World.GetHumanClub(0);
            var rd = restored.World.Draft.Seats[0];
            var chk = restored.World.GetPlayer(world.Players.First(x => x.ClubId == hc.Id).Id);
            Console.WriteLine($"Kayıt: {new FileInfo(savePath).Length / 1024} KB, yazma {saveMs} ms, okuma {swSave.ElapsedMilliseconds} ms · başlık: \"{hdr.Description}\" → oyuncu {restored.World.Players.Count}, kulüp {restored.World.Clubs.Count}, " +
                              $"{restored.World.Calendar.Today:dd.MM.yyyy}, {hc.Name} / {hc.ManagerName}, kadro {hc.PlayerIds.Count}, kasa {Money.Format(hc.TransferBudget)}, inbox {restored.Inbox[0].Count}, koltuk {localSeat}, " +
                              $"draft {restored.World.Draft.Stage} (transfer {restored.World.Draft.Transfers.Count}, açık artırma {restored.World.Draft.Auction.Count}), tanınan {hc.KnownPlayerIds.Count}; örnek {chk.Name} OVR {chk.Ovr} maaş {Money.Format(chk.Wage)} = orijinal {world.GetPlayer(chk.Id).Ovr}/{Money.Format(world.GetPlayer(chk.Id).Wage)}");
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
