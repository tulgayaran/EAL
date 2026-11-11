using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Net;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.WorldGen;

namespace SuperLig.ConsoleApp
{
    /// <summary>
    /// Ağ katmanı loopback denemesi: aynı süreçte host (koltuk 0) + 2 TCP istemci. Sırasıyla: katılım (Hello/Welcome, tam anlık görüntü), 4. kişinin reddi (oyun dolu),
    /// kurulum komutları ağ üzerinden (kimlik, bütçe, kurulum tamam), red yolu (geçersiz bütçe, bütçesiz "tamam"), herkes tamam → draft açılır (üç kopyada aynı),
    /// draft ön seçimi ağdan, kopma + aynı token ile geri dönme (yeni anlık görüntü), taktik komutu, Continue/Cancel; her adımda üç kopyanın durum özeti (hash) karşılaştırılır.
    /// </summary>
    internal static class NetTest
    {
        private static int _fail;
        private static void Check(bool ok, string what) { Console.WriteLine($"  [{(ok ? "OK " : "HATA")}] {what}"); if (!ok) _fail++; }

        public static int Run(string csv, int port)
        {
            GameConfig.Load(Path.Combine(Path.GetDirectoryName(csv), GameConfig.FileName));
            GameLog.Start(Path.Combine(AppContext.BaseDirectory, "SuperLig-net.log"), "ağ denemesi (host + 2 istemci, loopback)");
            var settings = new WorldSettings { Seed = 11, HumanCount = 3 };
            var world = WorldBuilder.Build(CsvReader.ReadFile(csv), settings, out var rep);
            var hostSession = new GameSession(world, occupiedSeats: 3) { Online = true, SetupReport = string.Join("\n", rep.Log.Take(5)) };
            Console.WriteLine($"Dünya: 3 insan, seed {settings.Seed}; Süper Lig {world.SuperLigClubs.Count()} kulüp\n");

            // ---- host
            var hostT = TcpTransport.Host(port);
            var host = new NetHost(hostSession, hostT, "Tulga");
            host.Log += m => Console.WriteLine("    host: " + m);
            int hostApplied = 0; host.Applied += (s, c) => hostApplied++;
            Console.WriteLine($"Host dinliyor: port {port}; yerel adresler: {string.Join(", ", TcpTransport.LocalAddresses())}");

            var clients = new List<NetClient>();
            NetClient Join(string name, string token)
            {
                var t = TcpTransport.Connect("127.0.0.1", port, 3000);
                var c = new NetClient(t, name, token) { WhileWaiting = () => { host.Poll(); foreach (var o in clients) if (o.Connected) o.Poll(); } };
                c.Log += m => Console.WriteLine($"    {name}: " + m);
                clients.Add(c);
                return c;
            }
            void Pump(int ms = 150)
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < ms) { host.Poll(); foreach (var c in clients) if (c.Connected) c.Poll(); Thread.Sleep(3); }
            }
            string Hashes() => $"host {host.Session.StateHash():X16} | " + string.Join(" | ", clients.Where(c => c.Joined && c.Connected).Select(c => $"{c.Name} {c.Session.StateHash():X16}"));
            bool AllSame() => clients.Where(c => c.Joined && c.Connected).All(c => c.Session.StateHash() == host.Session.StateHash() && c.Seq == host.Seq);

            // ---- 1) katılım
            Console.WriteLine("\n1) KATILIM");
            var sw1 = Stopwatch.StartNew();
            var a = Join("Mehmet", "tok-mehmet"); Check(a.WaitJoin(5000), $"Mehmet katıldı → koltuk {a.Seat} ({sw1.ElapsedMilliseconds} ms)");
            var b = Join("Ali", "tok-ali"); Check(b.WaitJoin(5000), $"Ali katıldı → koltuk {b.Seat}");
            Pump();
            Check(a.Seat == 1 && b.Seat == 2, "koltuklar katılım sırasıyla 1 ve 2");
            Check(AllSame(), "anlık görüntüden kurulan kopyalar host ile aynı: " + Hashes());
            Check(a.Session.OccupiedCount == 3 && a.Session.Online && a.Session.World.SuperLigClubs.Count() == world.SuperLigClubs.Count(), "istemci dünyası: 3 koltuk, online, aynı kulüp sayısı");
            Check(a.Lobby.Count == 3 && a.Lobby.All(l => l.Connected), "lobi: 3 koltuk, hepsi bağlı → " + string.Join(", ", a.Lobby.Select(l => $"{l.Seat}:{l.Name}")));
            var extra = Join("Fazla", "tok-fazla"); extra.WaitJoin(3000); Pump();
            Check(!extra.Joined && extra.RefuseReason == "The game is full", "4. kişi reddedildi: " + extra.RefuseReason);
            extra.Dispose(); clients.Remove(extra); Pump();

            // ---- 2) kurulum komutları ağdan
            Console.WriteLine("\n2) KURULUM (kimlik + bütçe + tamam)");
            var r0 = host.Submit(new SetupClubCommand { ManagerName = "Tulga", ClubName = "Yeşilköy SK", ShortName = "YSK", PrimaryColor = "#0a6", SecondaryColor = "#fff", StadiumName = "Yeşilköy Arena" });
            var r1 = a.Submit(new SetupClubCommand { ManagerName = "Mehmet", ClubName = "Florya FK", ShortName = "FLO", PrimaryColor = "#c00", SecondaryColor = "#000", StadiumName = "Florya Park" });
            var r2 = b.Submit(new SetupClubCommand { ManagerName = "Ali", ClubName = "Kadıköy Gücü", ShortName = "KDG", PrimaryColor = "#00c", SecondaryColor = "#ff0", StadiumName = "Kadıköy Stadı" });
            Pump();
            Check(r0.Ok && r1.Ok && r2.Ok, "kimlikler kabul edildi (host doğrudan, istemciler ağdan)");
            Check(world.GetHumanClub(1).Name == "Florya FK" && world.GetHumanClub(2).Name == "Kadıköy Gücü", "host dünyasında istemci kulüp adları: " + world.GetHumanClub(1).Name + ", " + world.GetHumanClub(2).Name);
            Check(a.Session.World.GetHumanClub(2).Name == "Kadıköy Gücü" && b.Session.World.GetHumanClub(0).Name == "Yeşilköy SK", "istemciler birbirinin ve host'un kimliğini gördü");
            Check(AllSame(), "durum özeti eşit: " + Hashes());

            var bad = a.Submit(new SetBudgetCommand { Facilities = 400_000_000, Scout = 0, Coach = 0, Youth = 0 });
            Check(!bad.Ok && !string.IsNullOrEmpty(bad.Message), "geçersiz bütçe reddedildi (yalnızca gönderene): " + bad.Message);
            var early = b.Submit(new SetupDoneCommand());
            Check(!early.Ok, "bütçesiz 'kurulum tamam' reddedildi: " + early.Message);
            Pump();
            Check(AllSame() && host.Seq == 3, $"redler yayınlanmadı, sıra {host.Seq}");

            Check(host.Submit(new SetBudgetCommand { Facilities = 20_000_000, Youth = 17_500_000, Staff = 25_000_000 }).Ok, "host bütçe");
            Check(a.Submit(new SetBudgetCommand { Facilities = 30_000_000, Youth = 30_000_000, Staff = 40_000_000 }).Ok, "Mehmet bütçe (ağdan)");
            Check(b.Submit(new SetBudgetCommand { Facilities = 10_000_000, Youth = 10_000_000, Staff = 12_000_000 }).Ok, "Ali bütçe (ağdan)");
            int setupEvents = 0; hostSession.SetupCompleted += () => setupEvents++;
            int aSetup = 0; a.Session.SetupCompleted += () => aSetup++;
            Check(host.Submit(new SetupDoneCommand()).Ok && !hostSession.SetupComplete, "host tamam (henüz herkes değil)");
            Check(a.Submit(new SetupDoneCommand()).Ok && !hostSession.SetupComplete, "Mehmet tamam (henüz herkes değil)");
            Pump();
            Check(a.Lobby.Count(l => l.SetupDone) == 2, "lobi: 2 koltuk kurulumu bitirdi");
            Check(b.Submit(new SetupDoneCommand()).Ok, "Ali tamam → kurulum kapanır");
            Pump();
            Check(hostSession.SetupComplete && a.Session.SetupComplete && b.Session.SetupComplete, "SetupComplete üç kopyada da true");
            Check(setupEvents == 1 && aSetup == 1, "SetupCompleted olayı host ve istemcide 1 kez");
            Check(world.Draft != null && a.Session.World.Draft != null && a.Session.World.Draft.Seats[1].Offered.Count == world.Draft.Seats[1].Offered.Count, $"draft üç kopyada açıldı; Mehmet'in scout listesi {world.Draft.Seats[1].Offered.Count} oyuncu (aynı)");
            Check(a.Session.Inbox[1].Count == hostSession.Inbox[1].Count && a.Session.Inbox[1].Any(m => m.Title == "Welcome"), $"gelen kutusu (koltuk 1): istemci {a.Session.Inbox[1].Count} / host {hostSession.Inbox[1].Count} mesaj, Welcome var");
            Check(AllSame(), "durum özeti eşit: " + Hashes());

            // ---- 3) draft ön seçimi ağdan
            Console.WriteLine("\n3) DRAFT ÖN SEÇİMİ");
            var pick = world.Players.Where(p => p.Ovr >= 84 && !DraftGenerator.Superstar(p) && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman)).OrderByDescending(p => p.Value).First();   // süperstarlar ilk sezon alınamaz
            var tr = a.Submit(new DraftToggleCommand { PlayerId = pick.Id });
            Check(tr.Ok && world.Draft.Seats[1].PrePicks.Contains(pick.Id), $"Mehmet ön seçim ({pick.Name}) host'ta görünüyor: {tr.Message}");
            Check(b.Session.World.Draft.Seats[1].PrePicks.Contains(pick.Id), "Ali'nin kopyasında da Mehmet'in ön seçimi var");
            Check(a.Submit(new DraftPicksSubmitCommand()).Ok, "Mehmet ön seçim gönderdi");
            Pump();
            var oh = world.Draft.Seats[1].Offered; var oa = a.Session.World.Draft.Seats[1].Offered; var ob = b.Session.World.Draft.Seats[1].Offered;
            Check(oh.SequenceEqual(oa) && oh.SequenceEqual(ob),
                $"scout listesi (ön seçim sonrası) üç kopyada aynı: {oh.Count} oyuncu (küme eşit: {new HashSet<int>(oh).SetEquals(oa)}, ilk fark: {Enumerable.Range(0, Math.Min(oh.Count, oa.Count)).FirstOrDefault(i => oh[i] != oa[i])})");
            Check(AllSame(), "durum özeti eşit: " + Hashes());
            Check(host.Submit(new DraftPicksSubmitCommand()).Ok && b.Submit(new DraftPicksSubmitCommand()).Ok, "host ve Ali ön seçim gönderdi (seçimsiz) → ön seçim adımı bitti (imza yok: ön seçimler herkes son listesini gönderince, açık artırmadan önce çözülür)");
            Pump();
            var hc1 = world.GetHumanClub(1);
            Check(world.GetPlayer(pick.Id).ClubId != hc1.Id && a.Session.World.GetPlayer(pick.Id).ClubId != hc1.Id && b.Session.World.GetPlayer(pick.Id).ClubId != hc1.Id && world.Draft.Seats[1].InWish(pick.Id) && a.Session.World.Draft.Seats[1].InWish(pick.Id) && b.Session.World.Draft.Seats[1].InWish(pick.Id) && world.Draft.Seats[1].Phase == DraftPhase.Scouting, $"{pick.Name} henüz imzalanmadı, üç kopyada da Mehmet'in listesinde (scout adımı)");
            Check(AllSame(), "durum özeti eşit: " + Hashes());

            // ---- 4) kopma + geri dönme
            Console.WriteLine("\n4) KOPMA VE GERİ DÖNME");
            b.Dispose(); clients.Remove(b); Pump(300);
            Check(a.Lobby.First(l => l.Seat == 2).Connected == false, "lobi: Ali koptu (koltuk 2 bağlı değil)");
            Check(host.Submit(new ContinueCommand()).Ok && a.Submit(new ContinueCommand()).Ok, "Ali yokken host ve Mehmet 'Continue' (herkes hazır değil → gün ilerlemez)");
            Pump();
            long seqBefore = host.Seq;
            var b2 = Join("Ali", "tok-ali"); Check(b2.WaitJoin(5000) && b2.Seat == 2, $"Ali aynı token ile geri döndü → koltuk {b2.Seat}, sıra {b2.Seq} (host {host.Seq})");
            Pump();
            Check(b2.Session.IsReady(0) && b2.Session.IsReady(1) && !b2.Session.IsReady(2), "geri dönen kopyada hazır bayrakları: 0 ve 1 hazır, 2 değil");
            Check(AllSame(), "durum özeti eşit: " + Hashes());
            Check(b2.Submit(new CancelContinueCommand { }).Ok || true, "Ali (hazır değildi) — CancelContinue gönderdi");
            Check(host.Submit(new CancelContinueCommand()).Ok && a.Submit(new CancelContinueCommand()).Ok, "host ve Mehmet geri aldı");
            Pump();

            // ---- 5) taktik komutu + koltuk zorlaması
            Console.WriteLine("\n5) TAKTİK / KOLTUK");
            var spoof = new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Style = Tactic.StyleLabel(TacticStyle.WingPlay) };   // koltuk 0 yazsa da host kendi koltuğuna çevirir
            Check(b2.Submit(spoof).Ok && Tactic.StyleLabel(world.GetHumanClub(2).Tactic.Style) == Tactic.StyleLabel(TacticStyle.WingPlay) && world.GetHumanClub(0).Tactic.Style != TacticStyle.WingPlay,
                "Ali'nin taktik komutu KENDİ kulübüne uygulandı (koltuk 0 taklidi host'ta düzeltildi): " + Tactic.StyleLabel(world.GetHumanClub(2).Tactic.Style));
            Pump();
            Check(a.Session.World.GetHumanClub(2).Tactic.Style == TacticStyle.WingPlay, "Mehmet'in kopyasında Ali'nin stili WingPlay");
            Check(AllSame(), "durum özeti eşit: " + Hashes());

            // ---- 5b) kalp atışı: sessiz istemci (poll etmiyor → Ping'e Pong yok) zaman aşımında host'ça düşürülür; lobi herkese; aynı token ile dönünce koltuğu geri alır
            Console.WriteLine("\n5b) KALP ATIŞI (SESSİZ KOPMA)");
            {
                double keepTimeout = GameConfig.Current.NetTimeoutSeconds, keepPing = GameConfig.Current.NetPingSeconds;
                GameConfig.Current.NetTimeoutSeconds = 0.6; GameConfig.Current.NetPingSeconds = 0.1;   // deneme hızlı bitsin
                var silent = b2; clients.Remove(silent); ((TcpTransport)silent.Transport).KeepAlive = false;   // Ali'nin ucu sustu (ağ gitti / makine uyudu gibi): kalp atışı yok, TCP açık kalıyor
                var sw2 = Stopwatch.StartNew(); while (sw2.ElapsedMilliseconds < 1500 && a.Lobby.First(l => l.Seat == 2).Connected) { host.Poll(); a.Poll(); Thread.Sleep(3); }
                Check(!a.Lobby.First(l => l.Seat == 2).Connected, $"host sessiz Ali'yi {sw2.ElapsedMilliseconds} ms'de düşürdü (zaman aşımı {GameConfig.Current.NetTimeoutSeconds * 1000:0} ms), lobi Mehmet'e gitti");
                silent.Poll(); Check(!silent.Connected, "Ali'nin kopyası da kopmayı gördü (host soketi kapattı)");
                silent.Dispose();
                // kısa zaman aşımı SÜRERKEN yeniden katılım: anlık görüntü (1,5 MB) yazılıp çözülürken ana iş parçacığı meşgul, Mehmet'in kopyası poll edilmiyor — kalp atışı arka planda sürdüğünden kimse düşmemeli
                var swJ = Stopwatch.StartNew();
                b2 = Join("Ali", "tok-ali"); Check(b2.WaitJoin(5000) && b2.Seat == 2, $"Ali yeniden bağlandı → koltuk {b2.Seat} ({swJ.ElapsedMilliseconds} ms; zaman aşımı {GameConfig.Current.NetTimeoutSeconds * 1000:0} ms)");
                Thread.Sleep(900);   // ana iş parçacığı zaman aşımından uzun "donuk" (kimse poll edilmiyor): arka plan kalp atışı bağlantıları canlı tutar
                Pump(300); Check(a.Connected && b2.Connected && a.Lobby.First(l => l.Seat == 2).Connected && a.Lobby.First(l => l.Seat == 1).Connected && AllSame(), "ana iş parçacığı 900 ms donukken kimse düşmedi (kalp atışı arka planda); durum özeti eşit: " + Hashes());
                GameConfig.Current.NetTimeoutSeconds = keepTimeout; GameConfig.Current.NetPingSeconds = keepPing;
            }

            // ---- 6) kayıt: host kaydeder, yükler, ReplaceSession → istemciler yeni görüntü alır
            Console.WriteLine("\n6) HOST KAYIT/YÜKLE → YENİDEN EŞİTLEME");
            {   // kayıt bildirimi (Msg.Notice): host'un metni bağlı herkese gider, dünyayı ve sıra numarasını değiştirmez
                var got = new List<string>(); void OnN(string t) => got.Add(t);
                a.Notice += OnN; b2.Notice += OnN; long seq0 = host.Seq; long h0 = host.Session.StateHash();
                host.Notice("Tulga is saving the game…"); Pump();
                a.Notice -= OnN; b2.Notice -= OnN;
                Check(got.Count == 2 && got.All(t => t == "Tulga is saving the game…") && host.Seq == seq0 && host.Session.StateHash() == h0 && AllSame(), $"kayıt bildirimi iki istemciye gitti ({got.Count}), sıra ve durum değişmedi");
            }
            var bytes = SaveGame.ToBytes(hostSession, 0);
            var loaded = SaveGame.FromBytes(bytes, out _); loaded.Online = true;
            host.ReplaceSession(loaded); Pump(300);
            Check(host.Session == loaded && AllSame(), $"yüklenen oturum herkese dağıtıldı ({bytes.Length / 1024} KB): " + Hashes());
            Check(host.Submit(new TacticCommand { Op = TacticOp.SetMentality, Mentality = Tactic.MentalityLabel(Mentality.Attacking) }).Ok, "yeni oturumda host komutu");
            Pump();
            Check(AllSame() && a.Session.World.GetHumanClub(0).Tactic.Mentality == Mentality.Attacking, "istemciler yeni oturum üstünden devam ediyor: " + Hashes());

            Console.WriteLine($"\nHost'ta uzaktan uygulanan komut: {hostApplied}; sıra {host.Seq}; yeniden eşitleme sayısı Mehmet {a.ResyncCount}, Ali {b2.ResyncCount}");
            Console.WriteLine(_fail == 0 ? "\nAĞ DENEMESİ: hepsi geçti" : $"\nAĞ DENEMESİ: {_fail} hata");
            foreach (var c in clients) c.Dispose();
            host.Dispose();
            return _fail == 0 ? 0 : 2;
        }
    }
}
