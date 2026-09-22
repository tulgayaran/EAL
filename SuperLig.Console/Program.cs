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

            // Araç: benzer oyuncu — SuperLig.Console benzer <ad> [<ad> …]: ikame mantığının (SquadFiller.Distance) en yakın 6 adayı (aynı mevki, OVR ±3, yaş ±6 gevşetilerek)
            if (args.Length > 1 && args[0].Equals("benzer", StringComparison.OrdinalIgnoreCase))
            {
                string src = FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                GameConfig.Load(Path.Combine(Path.GetDirectoryName(src), GameConfig.FileName));
                var w = new World(); PlayerCsvLoader.Load(w, CsvReader.ReadFile(src));
                foreach (var q in args.Skip(1))
                {
                    var p = PlayerSearch.Find(w.Players, q, 1).FirstOrDefault(); if (p == null) { Console.WriteLine($"{q}: bulunamadı"); continue; }
                    Console.WriteLine($"{p.Name} ({p.Position} {p.Ovr}, {p.Age}, {(p.ClubId.HasValue ? w.GetClub(p.ClubId.Value).Name : "serbest")}):");
                    var list = w.Players.Where(x => x.Id != p.Id && x.Position == p.Position && Math.Abs(x.Ovr - p.Ovr) <= 3 && Math.Abs(x.Age - p.Age) <= 6)
                        .Select(x => (x, dist: SquadFiller.Distance(p, x, p.Position)))
                        .OrderBy(t => t.dist + 0.6 * Math.Abs(t.x.Ovr - p.Ovr) + 0.15 * Math.Abs(t.x.Age - p.Age)).Take(6);
                    foreach (var (x, dist) in list) Console.WriteLine($"   {dist,5:0.00}  {x.Name,-26} {x.Position} {x.Ovr} {x.Age,3}  {(x.ClubId.HasValue ? w.GetClub(x.ClubId.Value).Name : "serbest")}");
                }
                return 0;
            }

            // Araç: FM23 birleştirme — SuperLig.Console csv-fm [EA.csv] [FM2023_players.csv] ["FM 2023_limited.csv"] [hedef.csv]
            //   Kimlik EA'dan, nitelikler FM23'ten (eşleşen), kalibre EA (eşleşmeyen); OVR yeniden (kalibrasyon GameConfig.json'a yazılır); rapor Data/FM_Birlestirme_Raporu.md
            if (args.Length > 0 && args[0].Equals("csv-fm", StringComparison.OrdinalIgnoreCase))
            {
                string eaCsv = args.Length > 1 ? args[1] : FindEaCsv(); if (eaCsv == null || !File.Exists(eaCsv)) { Console.Error.WriteLine("EA CSV bulunamadı."); return 1; }
                string dir = Path.GetDirectoryName(Path.GetFullPath(eaCsv));
                string fmBig = args.Length > 2 ? args[2] : Path.Combine(dir, "FM2023_players.csv");
                string fmLim = args.Length > 3 ? args[3] : Path.Combine(dir, "FM 2023_limited.csv");
                string dst = args.Length > 4 ? args[4] : Path.Combine(dir, PlayerCsvLoader.MergedFileName);
                if (!File.Exists(fmBig) || !File.Exists(fmLim)) { Console.Error.WriteLine($"FM dosyaları bulunamadı: {fmBig} / {fmLim}"); return 1; }
                string cfg = Path.Combine(dir, GameConfig.FileName);
                GameConfig.Load(cfg);
                var sw0 = System.Diagnostics.Stopwatch.StartNew();
                var res = FmMerge.Run(eaCsv, fmBig, fmLim, dst, Path.Combine(dir, "FM_Birlestirme_Raporu.md"), cfg);
                Console.WriteLine($"{res.Players} oyuncu; eşleşme tam {res.Exact} + bulanık {res.Fuzzy}, eşleşmeyen {res.Unmatched} ({sw0.ElapsedMilliseconds} ms)");
                Console.WriteLine($"→ {dst}\n→ rapor: {Path.Combine(dir, "FM_Birlestirme_Raporu.md")}\n→ OVR kalibrasyonu: {cfg}");
                return 0;
            }

            // Araç: tek kişilik akış denemesi — SuperLig.Console tek [csv]: 1 insan + 19 gerçek kulüp; draft'ta açık artırma olmaz, doğrudan pazarlık
            if (args.Length > 0 && args[0].Equals("tek", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                GameConfig.Load(Path.Combine(Path.GetDirectoryName(src), GameConfig.FileName));
                GameLog.Start(Path.Combine(AppContext.BaseDirectory, "SuperLig-tek.log"), "tek kişilik deneme");
                var st1 = new WorldSettings { Seed = 7, HumanCount = 1 };
                var w1 = WorldBuilder.Build(CsvReader.ReadFile(src), st1, out var rep1);
                Console.WriteLine($"Tek kişilik: insan {w1.HumanCount}, Süper Lig kulüp {w1.SuperLigClubs.Count()} (gerçek {w1.SuperLigClubs.Count(c => !c.IsHuman)}); kura: {rep1.Log.First(l => l.StartsWith("Kura"))}");
                var ses = new GameSession(w1, occupiedSeats: 1);
                ses.Execute(new SetManagerNameCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK" });
                ses.Execute(new SetBudgetCommand { Seat = 0, Facilities = 20_000_000, Scout = 12_500_000, Coach = 17_500_000, Youth = 25_000_000 });
                DraftGenerator.Start(w1, ses.SeatOccupied, 7);
                var d1 = w1.Draft.Seats[0];
                Console.WriteLine("Ön seçim gönder: " + (ses.Execute(new DraftPicksSubmitCommand { Seat = 0 }).Message ?? "ok") + $" → liste {d1.Offered.Count}");
                var gks = d1.Offered.Where(id => w1.GetPlayer(id).Position == Position.GK).Take(2);
                foreach (var id in gks.Concat(d1.Offered.Where(id => w1.GetPlayer(id).Position != Position.GK).Take(18))) ses.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
                Console.WriteLine($"Liste gönder: {(ses.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok")} → evre {w1.Draft.Stage} (açık artırma {w1.Draft.Auction.Count} oyuncu), istek {d1.Wish.Count}");
                var first = d1.Wish.First(); var n1 = ses.GetNegotiation(0, first);
                Console.WriteLine("  pazarlık: " + ses.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = first, Fee = n1.FeeAsk, Wage = n1.WageAsk }).Message);
                Console.WriteLine("Pazarlık bitir: " + (ses.Execute(new NegotiationDoneCommand { Seat = 0 }).Message ?? "ok") + $" → evre {w1.Draft.Stage}, kadro {w1.GetHumanClub(0).PlayerIds.Count} + U21 {w1.GetHumanClub(0).YouthPlayerIds.Count}, transfer {w1.Draft.Transfers.Count}");
                for (int i = 0; i < 3; i++) ses.Execute(new ContinueCommand { Seat = 0 });
                Console.WriteLine($"3 Continue: {w1.Calendar.Today:dd.MM.yyyy}");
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
            Console.WriteLine($"  {"Ad",-24} {"Yaş",3} {"Mev",-4} {"Alt",-10} {string.Join(" ", show.Select(a => $"{AttrInfo.Code(a),3}"))}  CA   OVR(CSV)");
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
            session.Execute(new SetBudgetCommand { Seat = 0, Facilities = 20_000_000, Scout = 12_500_000, Coach = 17_500_000, Youth = 17_500_000 });   // varsayılanlar (orta nokta)
            session.Execute(new SetManagerNameCommand { Seat = 1, ManagerName = "Mehmet", ClubName = "Florya FK" });
            session.Execute(new SetBudgetCommand { Seat = 1, Facilities = 30_000_000, Scout = 20_000_000, Coach = 25_000_000, Youth = 30_000_000 });   // üst sınırlar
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
            // Bilgi dereceleri: listeden örnekler (herkese aynı görünür; imza açar)
            var hk = world.GetHumanClub(0);
            Console.WriteLine("Bilgi örnekleri (INFO · CA aralığı · Finishing aralığı): " + string.Join(" | ", dl.Offered.Take(10).Select(id =>
            {
                var p = world.GetPlayer(id); var ca = Knowledge.CaRange(world, hk, p); var fr = Knowledge.AttrRange(world, hk, p, Attr.Finishing);
                return $"{p.Name.Split(' ').Last()} {Knowledge.InfoLabel(world, hk, p)} {ca.low:0.#}–{ca.high:0.#}★ {fr.low}–{fr.high}";
            })));
            {
                var fp = dl.Offered.Select(world.GetPlayer).First(p => Knowledge.InfoLabel(world, hk, p) == "fair");
                Console.WriteLine($"Nitelik sapması ({fp.Name}, fair, temel sınıf {Knowledge.AttrClass(world, hk, fp)}): " + string.Join(" ", new[] { Attr.Finishing, Attr.ShortPassing, Attr.Dribbling, Attr.Tackling, Attr.SprintSpeed, Attr.Strength, Attr.Stamina, Attr.Heading, Attr.LongPassing, Attr.Vision }
                    .Select(a => { var (lo, hi) = Knowledge.AttrRange(world, hk, fp, a); return $"{AttrInfo.Code(a)} {lo}–{hi}"; })));
                var allAttrs = AttrInfo.Groups.SelectMany(g => g.attrs).ToList();
                foreach (var lbl in new[] { "good", "fair", "vague" })
                {
                    var ps = dl.Offered.Select(world.GetPlayer).Where(p => Knowledge.InfoLabel(world, hk, p) == lbl).ToList();
                    var cnt = new int[Knowledge.AttrClasses + 1];
                    foreach (var p in ps) foreach (var a in allAttrs) cnt[Knowledge.AttrClass(world, hk, p, a)]++;
                    int tot = cnt.Sum();
                    Console.WriteLine($"  {lbl,-5} ({ps.Count} oyuncu) nitelik sınıfı dağılımı: " + string.Join("  ", Enumerable.Range(1, Knowledge.AttrClasses).Select(k => $"S{k} %{100.0 * cnt[k] / Math.Max(1, tot):0}")));
                }
            }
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
            // KREDİ (açık artırma öncesi ara sayfa): koltuk 0 önce limit üstü dener (60M → red), 30M alır; koltuk 1 kredi almaz → herkes yanıtlayınca açık artırma açılır
            void Loans(long a0, long a1)
            {
                if (world.Draft.Stage != DraftStage.AuctionPrep) { Console.WriteLine($"  kredi sorusu yok (evre {world.Draft.Stage})"); return; }
                var bad = session.Execute(new LoanDecideCommand { Seat = 0, Amount = 60_000_000 });
                var r0 = session.Execute(new LoanDecideCommand { Seat = 0, Amount = a0 }); var r1 = session.Execute(new LoanDecideCommand { Seat = 1, Amount = a1 });
                Console.WriteLine($"  kredi: limit {Money.Format(session.LoanLimit())}; 60M denemesi: {bad.Message}; koltuk 0 → {r0.Message}; koltuk 1 → {r1.Message}; toplam kredi {Money.Format(world.GetHumanClub(0).Loan)} / {Money.Format(world.GetHumanClub(1).Loan)}; evre {world.Draft.Stage}, sıra koltuk {world.Draft.AuctionTurnSeat}");
            }
            Loans(30_000_000, 0);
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
            // 2. LİSTE TURU (toplantı kararı): açık artırmadan sonra listeler yeniden açılır — onaylılar kilitli, satılanlar eklenemez; koltuk 0 koltuk 1'in onaylı bir oyuncusunu da ister (çakışma → 2. açık artırma)
            if (world.Draft.Stage == DraftStage.Lists && world.Draft.ListRound == 2)
            {
                Console.WriteLine($"Liste turu 2: koltuk 0 onaylı {dl.Confirmed.Count} (liste {dl.Wish.Count}, kadro {world.GetHumanClub(0).PlayerIds.Count}), koltuk 1 onaylı {d2.Confirmed.Count}; satılan {world.Draft.SoldPlayerIds.Count}");
                var sold = world.Draft.SoldPlayerIds.First();
                Console.WriteLine("  satılanı ekleme: " + session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = sold }).Message + "; onaylıyı çıkarma (serbest): " + session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = dl.Confirmed.First() }).Message);
                var steal = d2.Wish.First(id => dl.IsOffered(id) && session.DraftAvailable(id));
                session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = steal });
                foreach (var id in dl.Offered.Where(id => !dl.InWish(id) && !d2.InWish(id) && session.DraftAvailable(id) && world.GetPlayer(id).Ovr < 78).Take(2)) session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
                Console.WriteLine("  gönder (0): " + (session.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok") + $" — liste {dl.Wish.Count} (+{dl.Wish.Count - dl.Confirmed.Count})");
                foreach (var id in d2.Offered.Where(id => !d2.InWish(id) && !dl.InWish(id) && session.DraftAvailable(id) && world.GetPlayer(id).Ovr < 78).Take(1)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
                Console.WriteLine("  gönder (1): " + (session.Execute(new DraftSubmitCommand { Seat = 1 }).Message ?? "ok") + $" — liste {d2.Wish.Count}; evre {world.Draft.Stage}, çakışan {world.Draft.Auction.Count} ({world.GetPlayer(steal).Name} ikisinde)");
                Loans(30_000_000, 10_000_000);   // koltuk 0'ın kalan limiti 20M: 30M red → aşağıda düzeltilir
                if (world.Draft.Stage == DraftStage.AuctionPrep) { var r = session.Execute(new LoanDecideCommand { Seat = 0, Amount = 20_000_000 }); Console.WriteLine($"  kredi (0, kalan limit): {r.Message}; evre {world.Draft.Stage}"); }
                guard = 0;
                while (world.Draft.Stage == DraftStage.Auction && guard++ < 50)
                {
                    var a = world.Draft.CurrentAuction; int t = world.Draft.AuctionTurnSeat; var p = world.GetPlayer(a.PlayerId);
                    bool raise = a.History.Count(h => h.Seat == t) < (t == 0 ? 2 : 1);
                    var cmd = raise ? new AuctionBidCommand { Seat = t, Amount = a.MinBid(p.Value) } : new AuctionBidCommand { Seat = t, Pass = true };
                    var r = session.Execute(cmd);
                    if (!r.Ok) { Console.WriteLine($"  {p.Name}: koltuk {t} RED {r.Message}"); break; }
                    Console.WriteLine($"  2. açık artırma {p.Name,-20} koltuk {t}: {(raise ? Money.Format(cmd.Amount) : "pas")}{(a.Closed ? (a.Sold ? $"  → SATILDI ({world.GetHumanClub(a.LeaderSeat).Name})" : "  → VAZGEÇİLDİ") : "")}");
                }
                Console.WriteLine($"Evre {world.Draft.Stage} (liste turu {world.Draft.ListRound}); kadro 0: {world.GetHumanClub(0).PlayerIds.Count}, kadro 1: {world.GetHumanClub(1).PlayerIds.Count}; kalan istek 0/1: {dl.Wish.Count}/{d2.Wish.Count}");
                // 3. tur ve sonrası: çakışma olduğu sürece listeler yeniden açılır; kimse değiştirmezse çakışma yok → imza
                int extra = 0;
                while (world.Draft.Stage == DraftStage.Lists && world.Draft.ListRound >= 3 && extra++ < 5)
                {
                    var r0 = session.Execute(new DraftSubmitCommand { Seat = 0 }); var r1 = session.Execute(new DraftSubmitCommand { Seat = 1 });
                    Console.WriteLine($"  liste turu {world.Draft.ListRound}: değişiklik yok, gönder (0) {r0.Message ?? "ok"} / (1) {r1.Message ?? "ok"} → evre {world.Draft.Stage}");
                }
            }
            var hc0 = world.GetHumanClub(0);
            if (GameConfig.Current.DraftDirectSigning)
            {
                // DOĞRUDAN İMZA (pazarlık yok): herkes seçili gelir; bütçeyi aşıyorsa en pahalı seçilenden başlayarak çıkar; sözleşme yılı örnekleri; SUBMIT → herkes gönderince kapanış
                for (int seat = 0; seat < 2; seat++)
                {
                    var st = world.Draft.Seats[seat]; var hcS = world.GetHumanClub(seat);
                    var (f0, w0) = session.SigningTotals(seat);
                    Console.WriteLine($"  imza koltuk {seat} {hcS.Name}: listede {st.Wish.Count}, seçili {st.Picks.Count}, en az {session.SigningNeed(seat)}; toplam {Money.Format(f0)} + {Money.Format(w0)} = {Money.Format(f0 + w0)} / kasa {Money.Format(hcS.TransferBudget)}; engeller: {string.Join(" | ", session.SigningProblems(seat))}");
                    // Bütçeyi aşıyorsa: hepsini bırak, en ucuzdan başlayarak sığdığı kadar seç (menajerin ekranda yapacağı şey)
                    int removed = 0;
                    if (session.SigningProblems(seat).Any(x => x.StartsWith("Over budget")))
                    {
                        foreach (var id in st.Wish.Where(st.Picks.Contains).ToList()) { session.Execute(new SignToggleCommand { Seat = seat, PlayerId = id }); removed++; }
                        foreach (var id in st.Wish.OrderBy(id => { var (f, w) = session.SigningTerms(seat, id); return f + w; }).ToList())
                        {
                            session.Execute(new SignToggleCommand { Seat = seat, PlayerId = id });
                            if (session.SigningProblems(seat).Any(x => x.StartsWith("Over budget"))) { session.Execute(new SignToggleCommand { Seat = seat, PlayerId = id }); break; }
                            removed--;
                        }
                    }
                    if (st.Wish.Count > 0) session.Execute(new SignYearsCommand { Seat = seat, PlayerId = st.Wish[0], Years = 1 });
                    if (st.Wish.Count > 1) session.Execute(new SignYearsCommand { Seat = seat, PlayerId = st.Wish[1], Years = 5 });
                    var bad = session.Execute(new SignYearsCommand { Seat = seat, PlayerId = st.Wish.Count > 0 ? st.Wish[0] : 0, Years = 9 });
                    var (f1, w1) = session.SigningTotals(seat);
                    Console.WriteLine($"     bütçe için dışarıda kalan {removed} → seçili {st.Picks.Count}, toplam {Money.Format(f1 + w1)}; 9 yıl denemesi: {bad.Message}; engeller: {(session.SigningProblems(seat).Count == 0 ? "yok" : string.Join(" | ", session.SigningProblems(seat)))}");
                    var r = session.Execute(new SignSubmitCommand { Seat = seat });
                    Console.WriteLine($"     SUBMIT: {(r.Ok ? r.Message : "HATA " + r.Message)} → kadro {hcS.PlayerIds.Count}, kasa {Money.Format(hcS.TransferBudget)}, sözleşmeler: " + string.Join(", ", world.PlayersOf(hcS).Take(4).Select(p => $"{p.Name} {p.ContractUntil}")));
                }
                Console.WriteLine($"İmza evresi bitti → evre {world.Draft.Stage}, transfer {world.Draft.Transfers.Count}, ikame {world.Draft.Transfers.Count(t => t.ReplacementId.HasValue)}");
            }
            else
            {

                // Pazarlık: koltuk 0 — ilk 3 oyuncuya değer/maaş teklif (çoğu karşı teklif), 4.'ye absürt (%50) teklif → masadan kalkmalı; karşı teklifleri kabul ederek imzala; kalanına DONE
                int negIdx = 0;
                foreach (var id in dl.Wish.Take(4).ToList())
                {
                    var p = world.GetPlayer(id); bool absurd = negIdx++ == 3;
                    var n0 = session.GetNegotiation(0, id);
                    Console.WriteLine($"  açılış {p.Name}: {n0.LastResponse} [{n0.ClubLine} | {n0.PlayerLine}]");
                    var r = session.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = id, Fee = absurd ? p.Value / 2 : p.Value, Wage = absurd ? p.Wage / 2 : p.Wage });
                    Console.WriteLine($"  pazarlık {p.Name} ({Money.Format(p.Value)}/{Money.Format(p.Wage)}): {r.Message}");
                    var n = session.GetNegotiation(0, id);
                    for (int k = 0; k < 6 && n.Status == NegotiationStatus.Open; k++)
                    {
                        r = session.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = id, Fee = n.CounterFee > 0 ? n.CounterFee : n.LastFee, Wage = n.CounterWage > 0 ? n.CounterWage : n.LastWage });
                        Console.WriteLine($"     tur {n.Round}: {r.Message}");
                    }
                }
                // Koltuk 1 — 1. oyuncu: inatçı düşük teklif (%80 bonservis + %80 maaş, hep aynı): menajerin sabrı erimeli, masadan kalkmalı (ya da şanslı kabul);
                //            2. oyuncu: maaş tam, bonservis %80 hep aynı: kulüp kalkmaz, sabır düşmez, her tur kendi fiyatını tekrarlar (~%40 diretir, kalanında %2 ama en az €0,5M iner; taban açılışın ~%90'ı → "final price");
                //            3. oyuncu (en sabırlı menajer): bonservis tam, maaş açılış beklentisinin %92'sinden her tur +%1 artarak: menajer DİRETMELİ (çoğu turda aynı rakam, en çok %2 yumuşama, açılışın %90'ı taban)
                int stub = 0;
                var stubIds = d2.Wish.Take(2).ToList();
                stubIds.Add(d2.Wish.Skip(2).OrderByDescending(id => session.GetNegotiation(1, id).Patience).First());   // 3. oyuncu: en sabırlı menajer (diretme görünsün)
                foreach (var id in stubIds)
                {
                    var p = world.GetPlayer(id); int mode = stub++; bool wageOk = mode == 1, creep = mode == 2;
                    var n0 = session.GetNegotiation(1, id);
                    Console.WriteLine($"  {(creep ? "menajere yavaş artan maaş" : wageOk ? "kulüple ısrar" : "menajerle ısrar")} {p.Name} ({Money.Format(p.Value)}/{Money.Format(p.Wage)}; açılış {Money.Format(n0.FeeAsk)}/{Money.Format(n0.WageAsk)}; diretme kulüp %{n0.ClubHoldPct:0} / menajer %{n0.PlayerHoldPct:0}, taban %{n0.ClubFloorPct:0} / %{n0.PlayerFloorPct:0}):");
                    long openW = n0.WageAsk, openF = n0.FeeAsk;
                    for (int k = 0; k < 8; k++)
                    {
                        var r = session.Execute(new NegotiateOfferCommand { Seat = 1, PlayerId = id, Fee = creep ? openF : Money.RoundFee(p.Value * 8 / 10), Wage = creep ? WageModel.Round((long)(openW * (0.92 + 0.01 * k))) : wageOk ? p.Wage * 2 : p.Wage * 8 / 10 });
                        var n = session.GetNegotiation(1, id);
                        Console.WriteLine($"     tur {n.Round} sabır {n.Mood,3} [{n.ClubLine} | {n.PlayerLine}]{(creep && n.CounterWage > 0 ? $" beklenti açılışın %{100.0 * n.CounterWage / openW:0}'i" : "")}: {r.Message}");
                        if (n.Status != NegotiationStatus.Open) break;
                    }
                }
                Console.WriteLine("Pazarlık bitir (0): " + (session.Execute(new NegotiationDoneCommand { Seat = 0 }).Message ?? "ok") + $"; (1): " + (session.Execute(new NegotiationDoneCommand { Seat = 1 }).Message ?? "ok") + $" → evre {world.Draft.Stage}, transfer {world.Draft.Transfers.Count}, ikame {world.Draft.Transfers.Count(t => t.ReplacementId.HasValue)}");
            }
            Console.WriteLine($"Kadro 0: {hc0.PlayerIds.Count} oyuncu, kasa {Money.Format(hc0.TransferBudget)}; reddedenler {hc0.RefusedPlayerIds.Count}");
            // Sezon bilgi modeli: scout listesi (draft'ta sunulan 250) derecesiyle, diğer herkes vague
            var scoutedLabels = hc0.ScoutedPlayerIds.Select(id => Knowledge.InfoLabel(world, hc0, world.GetPlayer(id))).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
            var othersLabels = world.Players.Where(p => !hc0.ScoutedPlayerIds.Contains(p.Id) && p.ClubId != hc0.Id).Select(p => Knowledge.InfoLabel(world, hc0, p)).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
            Console.WriteLine($"Scout listesi ({hc0.ScoutedPlayerIds.Count}): " + string.Join(", ", scoutedLabels.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")) + "  ·  liste dışı: " + string.Join(", ", othersLabels.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
            Console.WriteLine($"Takvim: {world.Calendar.Today:dd.MM.yyyy}; ilk maç {settings.FirstMatchDay:dd.MM.yyyy}");
            // Değer çeşitliliği: aynı değerde en çok kaç oyuncu var (TM kaba basamakları + esneme payı sonrası)
            var valGroups = world.Players.GroupBy(p => p.Value).OrderByDescending(g => g.Count()).Take(3).ToList();
            Console.WriteLine($"Değer çeşitliliği: {world.Players.Select(p => p.Value).Distinct().Count()} farklı değer / {world.Players.Count} oyuncu; en kalabalık: " + string.Join(", ", valGroups.Select(g => $"{Money.Format(g.Key)} × {g.Count()}")) + "; örnek: " + string.Join(", ", world.Players.Where(p => p.Value >= 1_300_000 && p.Value <= 1_700_000).Take(8).Select(p => Money.Format(p.Value))));
            // Scout görevi: liste dışı üç oyuncu — 1 hafta (bir basamak), 1 hafta + 1 hafta (iki basamak → good), tam rapor (vague ~60 ± 7 gün); günler ilerleyince rapor
            var targets = world.Players.Where(p => p.ClubId.HasValue && !hc0.ScoutedPlayerIds.Contains(p.Id) && p.ClubId != hc0.Id && world.GetClub(p.ClubId.Value).InSuperLig).OrderByDescending(p => p.Value).Take(3).ToList();
            foreach (var (t, mode) in new[] { (targets[0], ScoutMode.Week), (targets[1], ScoutMode.Week), (targets[2], ScoutMode.Full) })
            {
                var r = session.Execute(new ScoutPlayerCommand { Seat = 0, PlayerId = t.Id, Mode = mode });
                Console.WriteLine($"  scout {t.Name} ({Knowledge.InfoLabel(world, hc0, t)}) {mode}: {r.Message}");
            }
            string Lbls() => string.Join(", ", targets.Select(t => $"{t.Name} → {Knowledge.InfoLabel(world, hc0, t)}"));
            for (int day = 0; day < 70; day++)
            {
                session.Execute(new ContinueCommand { Seat = 0 }); session.Execute(new ContinueCommand { Seat = 1 });
                if (day == 6) { Console.WriteLine($"  {day + 1}. gün: {Lbls()}"); var r2 = session.Execute(new ScoutPlayerCommand { Seat = 0, PlayerId = targets[1].Id, Mode = ScoutMode.Week }); Console.WriteLine($"  scout {targets[1].Name} ikinci hafta: {r2.Message}"); }
                if (day == 13 || day == 52) Console.WriteLine($"  {day + 1}. gün: {Lbls()}; süren görev {hc0.ScoutAssignments.Count}");
            }
            Console.WriteLine($"  70. gün: {Lbls()}; scout harcaması {Money.Format(hc0.ScoutingSpent)}, kasa {Money.Format(hc0.TransferBudget)}; süren görev {hc0.ScoutAssignments.Count}");
            Console.WriteLine($"70 gün sonrası: {world.Calendar.Today:dd.MM.yyyy} (gün {world.Calendar.DayIndex})");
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
                              $"{restored.World.Calendar.Today:dd.MM.yyyy}, {hc.Name} / {hc.ManagerName}, kadro {hc.PlayerIds.Count} + U21 {hc.YouthPlayerIds.Count}, kasa {Money.Format(hc.TransferBudget)}, inbox {restored.Inbox[0].Count}, koltuk {localSeat}, " +
                              $"draft {restored.World.Draft.Stage} (transfer {restored.World.Draft.Transfers.Count}, açık artırma {restored.World.Draft.Auction.Count}), tanınan {hc.KnownPlayerIds.Count}; örnek {chk.Name} OVR {chk.Ovr} maaş {Money.Format(chk.Wage)} = orijinal {world.GetPlayer(chk.Id).Ovr}/{Money.Format(world.GetPlayer(chk.Id).Wage)}");
            GameLog.Close();
            return 0;
        }

        /// <summary>Oyun verisi: FM23 ile birleştirilmiş dosya (FC26_Oyuncular_FM.csv) varsa o; yoksa EA kaynağı. csv-fm/csv-turet için kaynak: FindEaCsv.</summary>
        private static string FindCsv() => FindData(PlayerCsvLoader.MergedFileName) ?? FindData(PlayerCsvLoader.SourceFileName);
        private static string FindEaCsv() => FindData(PlayerCsvLoader.SourceFileName);
        private static string FindData(string name)
        {
            var dir = AppContext.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                var p = Path.Combine(dir, "Data", name);
                if (File.Exists(p)) return p;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }
    }
}
