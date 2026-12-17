using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Save;

namespace SuperLig.Core.Net
{
    /// <summary>
    /// Host tarafı: dünyanın asıl kopyası buradadır. Host'un kendi komutları Submit ile doğrudan uygulanır ve yayınlanır; istemcilerin komutları Cmd olarak gelir,
    /// koltuk numarası host tarafından ATANIR (istemci başkasının koltuğuna komut veremez), uygulanır, kabul edilenler Apply ile herkese (gönderen dahil) yayınlanır, reddedilenler
    /// yalnızca gönderene Reject ile döner. Koltuk dağıtımı: host 0; katılan istemciler dolu koltuklara katılım sırasıyla (1, 2, …); aynı token ile geri gelen istemci eski koltuğunu alır
    /// (kopma sonrası yeniden bağlanma). Katılan her istemciye Welcome: koltuk, sıra numarası, GameConfig JSON, tam anlık görüntü (kayıt baytları).
    ///
    /// KALP ATIŞI taşıma katmanındadır (TcpTransport: arka plan iş parçacığı, boş çerçeve; NetPingSeconds / NetTimeoutSeconds) — ana iş parçacığı meşgulken de sürer; sessiz eş düşürülünce PeerDisconnected → lobi herkese.
    /// (TCP sessiz kopmayı — WiFi, uyku — dakikalarca bildirmez.)
    /// MAÇ DEVRALMA: maçtayken kopan menajer BEKLENİR (herkesin maç ekranı durur); yarıdaki maçını yapay zekâya yalnız HOST devreder (TakeoverMissing / AiForMissing → koltuk ADINA MatchTakeoverCommand, SubmitFor —
    /// GameSession.MatchTakeover). NetTakeoverSeconds > 0 ise o kadar saniye kopuk kalan koltuk kendiliğinden devredilir (Poll → TakeoverCheck; varsayılan 0: kapalı). Başka hiçbir adımda koltuk adına komut üretilmez.
    /// VEKİL YÖNETİM: host isterse bağlı olmayan koltukları yapay zekâya emanet eder (AiForMissing → SeatAiCommand; GameSession.SeatAi) — oyun onları beklemez. Menajer bağlanınca (Hello) koltuğu kendiliğinden
    /// geri alır: host önce SeatAiCommand (Off) yayınlar, sonra anlık görüntüyü gönderir. Welcome, vekildeki koltukların maskesini de taşır (kayda girmediği için anlık görüntüde yoktur).
    /// KOLTUK EŞLEME (Hello; HandleHello): oyun başlamışsa (kayıt yüklendi / host yeniden açıldı) herkes hangi sırayla katılırsa katılsın KENDİ kulübüne oturur, kimse başkasının koltuğuna kaymaz —
    /// 1) AD: katılanın yazdığı ad tek bir kulübün menajer adına uyuyorsa (SeatNames.Find: büyük / küçük harf, Türkçe ve aksanlı harf, boşluk sayılmaz; küçük yazım farkı hoş görülür — "gunnison" = "GUNNİSSON")
    ///    ve o koltuk boşsa o koltuk; 2) KİMLİK: bu oturumda ya da kayıtta (GameSession.SeatTokens) aynı bilgisayar kimliğiyle (token) oturulmuş koltuk — ad tanınmasa da; 3) ad bir kulübe uyuyor ama koltukta
    ///    başka biri bağlıysa RET (başka koltuğa kaydırılmaz); 4) hiçbiri değilse: tek boş koltuk kaldıysa o, birden çok boş koltuk varsa RET — mesaj boş koltukların menajer adlarını sayar.
    /// Koltukta aynı kimliğin eski bağlantısı hâlâ açık görünüyorsa (host kopmayı henüz fark etmedi) eskisi kapatılır, yenisi oturur.
    /// Oyun başlamamışsa (kurulum lobisi): aynı kimlikle oturulmuş koltuk, yoksa boş ilk koltuk (önce vekilde olmayanlar). Oturulan koltuğun kimliği kaydedilir; bir kimlik tek koltuğa bağlıdır.
    /// GÜNCELLEME (karar; NetUpdate, tasarım §10.6): UpdateSources'ta katılanın platformunun kaynağı varsa (host oyunu build'inden açtı; Mac kopyası build'in yanındaki _Mac klasöründe) ve katılanın kurulumunun
    /// parmak izi o kaynağınkinden farklıysa Hello'ya katılım yerine UpdateOffer döner (protokol farklıysa zorunlu, aynıysa isteğe bağlı); istenen dosyalar arka plan iş parçacığında gönderilir (SendFiles).
    /// Sürümü host'unkinden farklı Mac kopyası verilmez (eski Mac build'i). Katılanın protokolü host'unkinden yeniyse güncelleme önerilmez — reddedilir.
    /// </summary>
    public sealed class NetHost
    {
        public GameSession Session { get; private set; }
        public INetTransport Transport { get; }
        public long Seq { get; private set; }
        public int HostSeat => 0;
        public string HostName { get; }

        private sealed class SeatInfo { public string Name; public string Token; public int Peer = -1; public double OfflineSince = -1; public string Version; }   // Version: menajerin oyun sürümü (Hello eki; MANAGERS penceresi)   // OfflineSince: kopma anı (saniye, _clock); bağlıyken −1
        private readonly SeatInfo[] _seats = new SeatInfo[World.HumanSeats];
        private readonly Dictionary<int, int> _peerSeat = new Dictionary<int, int>();
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private double Now => _clock.Elapsed.TotalSeconds;

        /// <summary>GÜNCELLEME KAYNAĞI: host'un kendi kurulumu (Unity build'i; editörde ve konsolda null — o zaman güncelleme önerilmez). NetUpdate.</summary>
        /// <summary>Güncelleme kaynakları — platform başına bir kurulum (host'un kendi build'i; Windows host'ta varsa Mac kopyası).</summary>
        public List<NetUpdate.Source> UpdateSources { get; } = new List<NetUpdate.Source>();
        /// <summary>Host'un build sürümü (Unity'de Application.version = bundleVersion; Mac kopyasının Info.plist sürümü bununla karşılaştırılır). Boşsa NetProtocol.GameVersion.</summary>
        public string BuildVersion { get; set; }
        private readonly Dictionary<int, NetUpdate.Source> _offered = new Dictionary<int, NetUpdate.Source>();   // eş → önerilen kaynak (UpdateGet o kaynaktan verilir)
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, CancellationTokenSource> _sending = new System.Collections.Concurrent.ConcurrentDictionary<int, CancellationTokenSource>();
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _bgLog = new System.Collections.Concurrent.ConcurrentQueue<string>();   // arka plan gönderiminin günlük satırları (Poll ana iş parçacığında yazar)

        /// <summary>Uzaktan gelen bir komut uygulandı (arayüz yenilensin).</summary>
        public event Action<int, Command> Applied;
        /// <summary>Lobi değişti (katılım, kopma, kurulum bitti).</summary>
        public event Action LobbyChanged;
        public event Action<string> Log;

        public NetHost(GameSession session, INetTransport transport, string hostName)
        {
            Session = session; Transport = transport; HostName = hostName ?? "Host"; Hook(null, session);
            _seats[0] = new SeatInfo { Name = HostName, Token = "host", Peer = -1 };
            transport.PeerConnected += OnPeerConnected;
            transport.PeerDisconnected += OnPeerDisconnected;
            transport.Received += OnReceived;
        }

        public void Poll()
        {
            Transport.Poll();
            while (_bgLog.TryDequeue(out var line)) Log?.Invoke(line);
            TakeoverCheck();
        }

        /// <summary>Maça gitmiş ve NetTakeoverSeconds boyunca kopuk kalan koltuğun maçını yapay zekâ devralır: koltuk adına MatchTakeoverCommand (sahiplik = bildirdiği son + 1; GameSession doğrular). Bir kez; maçı yoksa / gitmemişse / bitmişse hiçbir şey.</summary>
        private void TakeoverCheck()
        {
            var c = GameConfig.Current; double now = Now;
            if (c.NetTakeoverSeconds <= 0) return;   // 0: kendiliğinden devralma yok — kopan beklenir, devralmaya host karar verir (TakeoverMissing)
            for (int s = 1; s < World.HumanSeats; s++)
            {
                var info = _seats[s]; if (info == null || info.Peer >= 0 || info.OfflineSince < 0 || now - info.OfflineSince < c.NetTakeoverSeconds) continue;
                TakeoverSeat(s);
            }
        }

        /// <summary>Koltuk bağlı değil, maça gitmiş ve maçı bitmemişse (devredilmemişse) maçını yapay zekâya devreder (koltuk adına MatchTakeoverCommand); devredildiyse true.</summary>
        private bool TakeoverSeat(int s)
        {
            var info = _seats[s]; if (info != null && info.Peer >= 0) return false;
            if (!Session.SeatOccupied[s] || !Session.MatchReady(s)) return false;
            var hc = Session.World.GetHumanClub(s); var m = hc != null ? Session.MatchToday(hc.Id) : null;
            if (m == null || m.Played || Session.MatchProgress(s, m.Key) == int.MaxValue || Session.TakenOver(m.Key, hc.Id)) return false;
            var r = SubmitFor(s, new MatchTakeoverCommand { MatchKey = m.Key, Chain = Session.MatchProgress(s, m.Key) + 1 });
            Log?.Invoke($"koltuk {s} ({info?.Name}) maçta kopuk → devralma: {(r.Ok ? r.Message : "RET " + r.Message)}");
            return r.Ok;
        }

        /// <summary>Maçtayken kopmuş, maçı yarıda bekleyen koltuklar (bağlı değil, GO TO MATCH demiş, maçı bitmemiş ve devredilmemiş) — herkesin maç ekranı bunları bekler.</summary>
        public List<int> MissingAtMatch()
        {
            var list = new List<int>();
            for (int s = 1; s < World.HumanSeats; s++)
            {
                if (!Session.SeatOccupied[s] || (_seats[s] != null && _seats[s].Peer >= 0) || !Session.MatchReady(s)) continue;
                var hc = Session.World.GetHumanClub(s); var m = hc != null ? Session.MatchToday(hc.Id) : null;
                if (m != null && !m.Played && Session.MatchProgress(s, m.Key) != int.MaxValue && !Session.TakenOver(m.Key, hc.Id)) list.Add(s);
            }
            return list;
        }

        /// <summary>HOST KARARI: maçtayken kopmuş bütün koltukların maçını yapay zekâya devreder (kopan beklenmez); döner: devredilen maç sayısı.</summary>
        public int TakeoverMissing()
        {
            int n = 0;
            foreach (int s in MissingAtMatch()) if (TakeoverSeat(s)) n++;
            return n;
        }

        /// <summary>Bağlı herkese kısa bildirim (Msg.Notice; ör. kayıt sırasında "Saving game…"): dünyayı değiştirmez, sıra numarası almaz — istemci arayüzü bildirim olarak gösterir.</summary>
        public void Notice(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var pkt = NetProtocol.Pack(NetProtocol.Msg.Notice, w => w.Write(text));
            foreach (var p in _peerSeat.Keys.ToList()) Transport.Send(p, pkt);
        }

        /// <summary>Host'un bir KOLTUK ADINA ürettiği komut (maç devralma): o koltukla uygulanır, kabul edildiyse herkese yayınlanır ve Applied ile host arayüzüne bildirilir.</summary>
        public CommandResult SubmitFor(int seat, Command cmd)
        {
            cmd.Seat = seat;
            var r = Session.Execute(cmd);
            if (r.Ok) { Broadcast(cmd, seat, 0); Applied?.Invoke(seat, cmd); }
            return r;
        }

        /// <summary>Host'un kendi komutu: uygula, kabul edildiyse yayınla.</summary>
        public CommandResult Submit(Command cmd)
        {
            cmd.Seat = HostSeat;
            var r = Session.Execute(cmd);
            if (r.Ok) Broadcast(cmd, HostSeat, 0);
            return r;
        }

        /// <summary>Gün sonu yalnız host'ta (tasarım §10.1): oturumun gün sonu olayına bağlanır — maçlar oynanınca raporlar bağlı herkese tek pakette gider (Msg.DayEnd: gün numarası + paket).
        /// Bağlı istemci yoksa raporlar kodlanmaz.</summary>
        private void Hook(GameSession old, GameSession now)
        {
            if (old != null) old.DayEndSimulated -= OnDayEndSimulated;
            if (now != null) { now.RemoteDayEnd = false; now.DayEndSimulated += OnDayEndSimulated; }
        }

        private void OnDayEndSimulated(int day, Func<byte[]> encode)
        {
            if (_peerSeat.Count == 0) return;
            var data = encode();
            var pkt = NetProtocol.Pack(NetProtocol.Msg.DayEnd, w => { w.Write(day); NetProtocol.WriteBytes(w, data); });
            foreach (var p in _peerSeat.Keys.ToList()) Transport.Send(p, pkt);
            Log?.Invoke($"gün sonu raporları gönderildi: gün {day}, {data.Length / 1024} KB, {_peerSeat.Count} istemci");
        }

        /// <summary>Host kayıt yükledi / oturum değişti: herkese yeni anlık görüntü.</summary>
        public void ReplaceSession(GameSession session)
        {
            Hook(Session, session); Session = session;
            foreach (var kv in _peerSeat.ToList()) SendWelcome(kv.Key, kv.Value);
            LobbyChanged?.Invoke();
        }

        /// <summary>Koltuktaki menajerin oyun sürümü (host'ta MANAGERS penceresi): host'un kendisi NetProtocol.GameVersion, bağlı menajer Hello'da bildirdiği sürüm; bağlı değilse null.</summary>
        public string SeatVersion(int seat)
        {
            if (seat == HostSeat) return NetProtocol.GameVersion;
            var info = seat >= 0 && seat < _seats.Length ? _seats[seat] : null;
            return info != null && info.Peer >= 0 ? info.Version : null;
        }

        public List<NetProtocol.LobbySeat> Lobby()
        {
            var list = new List<NetProtocol.LobbySeat>();
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!Session.SeatOccupied[s]) continue;
                var info = _seats[s];
                list.Add(new NetProtocol.LobbySeat
                {
                    Seat = s, Name = info?.Name ?? (Session.SetupComplete ? Session.World.GetHumanClub(s)?.ManagerName : null) ?? "", Club = Session.World.GetHumanClub(s)?.Name ?? "",   // oyun başlamışsa hiç bağlanmamış koltukta kulübün menajer adı
                    Connected = s == HostSeat || (info != null && info.Peer >= 0), SetupDone = Session.SetupDone[s], Ready = Session.ReadyFlag(s)
                });
            }
            return list;
        }

        /// <summary>Bağlı olmayan, vekilde ya da tatilde de olmayan dolu koltuklar (host'un "AI devralsın" düğmesi bunlar için; tatildeki koltuk zaten beklenmez — GameSession.SeatAway).</summary>
        public List<int> MissingSeats()
        {
            var list = new List<int>();
            for (int s = 1; s < World.HumanSeats; s++) if (Session.SeatOccupied[s] && !Session.SeatAway(s) && (_seats[s] == null || _seats[s].Peer < 0)) list.Add(s);
            return list;
        }

        /// <summary>Koltuk kaç saniyedir kopuk (bağlıysa ya da bu oturumda hiç bağlanmadıysa −1) — host'un devir sorusu (UIShell.AskAiForMissing) bununla.</summary>
        public double OfflineFor(int seat)
        {
            if (seat <= 0 || seat >= World.HumanSeats) return -1;
            var info = _seats[seat]; if (info == null || info.Peer >= 0 || info.OfflineSince < 0) return -1;
            return Now - info.OfflineSince;
        }

        /// <summary>Tek koltuğu yapay zekâya emanet eder (host'un devir sorusunda AI TAKES OVER): SeatAiCommand On; maçtayken koptuysa yarıdaki maçı da (TakeoverSeat). Döner: devredildi mi, ret nedeni.</summary>
        public (bool ok, string error) AiForSeat(int seat)
        {
            if (!MissingSeats().Contains(seat)) return (false, "That manager is connected or already run by the AI.");
            var r = Submit(new SeatAiCommand { TargetSeat = seat, On = true });
            bool match = TakeoverSeat(seat);
            if (r.Ok || match) BroadcastLobby();
            return (r.Ok || match, r.Ok ? null : r.Message);
        }

        /// <summary>Bağlı olmayan bütün koltukları yapay zekâya emanet eder (SeatAiCommand On, koltuk başına); döner: devredilen koltuk sayısı ve ilk ret nedeni (draft sürüyorsa hiçbiri devredilmez).</summary>
        public (int count, string error) AiForMissing()
        {
            int n = 0; string err = null;
            foreach (int s in MissingSeats()) { var r = Submit(new SeatAiCommand { TargetSeat = s, On = true }); if (r.Ok) n++; else err ??= r.Message; }
            n += TakeoverMissing();   // maçtayken kopmuş olanın yarıdaki maçı da yapay zekâya geçer (vekil kilidi maça gitmiş koltuğa dokunmaz)
            if (n > 0) BroadcastLobby();
            return (n, err);
        }

        /// <summary>Vekildeki bütün koltukları menajerlerine geri verir (host vazgeçti: yeniden beklenirler).</summary>
        public int ReleaseAi()
        {
            int n = 0;
            for (int s = 1; s < World.HumanSeats; s++) if (Session.SeatOccupied[s] && Session.SeatAi[s] && Submit(new SeatAiCommand { TargetSeat = s, On = false }).Ok) n++;
            if (n > 0) BroadcastLobby();
            return n;
        }

        public int ConnectedCount => 1 + _peerSeat.Count;
        public int ExpectedCount => Session.OccupiedCount;
        public bool AllConnected => Lobby().All(l => l.Connected);

        // ---------- taşıma olayları ----------
        private void OnPeerConnected(int peer) => Log?.Invoke($"eş {peer} bağlandı, Hello bekleniyor");

        private void OnPeerDisconnected(int peer)
        {
            if (_sending.TryRemove(peer, out var cts)) cts.Cancel();   // güncelleme gönderimi sürüyorduysa durur
            _offered.Remove(peer);
            if (_peerSeat.TryGetValue(peer, out int seat))
            {
                _peerSeat.Remove(peer);
                if (_seats[seat] != null) { _seats[seat].Peer = -1; _seats[seat].OfflineSince = Now; }
                if (Session.Watching(seat) != null) SubmitFor(seat, new MatchWatchCommand());   // maç seyrederken koptu: seyredenler listesinden düşer (herkeste)
                Log?.Invoke($"koltuk {seat} ({_seats[seat]?.Name}) koptu{(Transport is TcpTransport tt && tt.LastTimeout != null && tt.LastTimeout.StartsWith($"eş {peer} ") ? " — " + tt.LastTimeout : "")}");
                BroadcastLobby();
            }
        }

        private void OnReceived(int peer, byte[] data)
        {
            try
            {
                using var ms = new MemoryStream(data);
                using var r = new BinaryReader(ms, Encoding.UTF8);
                var type = (NetProtocol.Msg)r.ReadByte();
                switch (type)
                {
                    case NetProtocol.Msg.Hello: HandleHello(peer, r); break;
                    case NetProtocol.Msg.UpdateGet: HandleUpdateGet(peer, r); break;
                    case NetProtocol.Msg.Cmd: HandleCmd(peer, r); break;
                    case NetProtocol.Msg.Resync: if (_peerSeat.TryGetValue(peer, out int s)) { Log?.Invoke($"koltuk {s} yeniden eşitleme istedi (sıra {Seq})"); SendWelcome(peer, s); } break;
                    case NetProtocol.Msg.Ping: Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.Pong, null)); break;
                    case NetProtocol.Msg.Pong: break;   // eski kalp atışı iletisi (artık taşıma katmanında): yok sayılır
                }
            }
            catch (Exception ex) { Log?.Invoke($"eş {peer} paketi işlenemedi: {ex.Message}"); }
        }

        private void HandleHello(int peer, BinaryReader r)
        {
            int ver = r.ReadInt32(); string name = r.ReadString(); string token = r.ReadString();
            // Güncelleme ekleri (eski istemcide yok; yalnız sona eklenerek büyür): 1 oyun sürümü + kurulumun parmak izi (boş = güncelleme önerme) · 2 + platform (yoksa Windows)
            int updater = 0; string theirVersion = null, theirPrint = "", platform = NetUpdate.PlatformWindows;
            if (r.BaseStream.Position < r.BaseStream.Length) { updater = r.ReadInt32(); theirVersion = r.ReadString(); theirPrint = r.ReadString(); }
            if (updater >= 2 && r.BaseStream.Position < r.BaseStream.Length) platform = r.ReadString();
            if (ver > NetProtocol.Version) { Refuse(peer, $"Version mismatch — your game ({(theirVersion != null ? theirVersion + ", " : "")}protocol {ver}) is newer than the host's ({NetProtocol.GameVersion}, protocol {NetProtocol.Version}). The host must update first."); return; }
            var src = NetUpdate.Enabled ? UpdateSources.FirstOrDefault(x => x != null && x.Platform == platform) : null;   // güncelleme askıdayken kaynak yok: öneri çıkmaz
            bool stale = src != null && src.Ready && src.Version != null && src.Version != (string.IsNullOrEmpty(BuildVersion) ? NetProtocol.GameVersion : BuildVersion);   // host'un Mac kopyası başka sürümün build'i
            if (updater >= 1 && !string.IsNullOrEmpty(theirPrint) && src != null && src.Ready && !stale && theirPrint != src.Fingerprint)
            {   // kurulumlar farklı: katılım yerine güncelleme önerisi (protokol farklıysa zorunlu)
                bool required = ver != NetProtocol.Version;
                _offered[peer] = src;
                Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.UpdateOffer, w => { w.Write(NetProtocol.GameVersion); w.Write(NetProtocol.Version); w.Write(required); NetUpdate.Write(w, src.Manifest); }));
                Log?.Invoke($"eş {peer} ({name}, {theirVersion}, {NetUpdate.PlatformName(platform)}) — kurulumu farklı: güncelleme önerildi{(required ? " (zorunlu)" : "")}");
                return;
            }
            if (ver != NetProtocol.Version)
            {
                string pn = NetUpdate.PlatformName(platform);
                string why = updater < 1 || !NetUpdate.Enabled ? " Everyone must use the same build."
                    : src == null ? $" The host has no {pn} copy of this version to send."
                    : !src.Ready ? " The host is still preparing the update — try again in a few seconds."
                    : stale ? $" The host's {pn} copy is out of date ({src.Version})."
                    : " Everyone must use the same build.";
                if (updater >= 1 && (src == null || stale)) Log?.Invoke($"eş {peer} ({name}, {pn}): host'ta bu sürümün {pn} kopyası yok{(stale ? $" — {src.Root} {src.Version} sürümü" : "")}");
                Refuse(peer, $"Version mismatch — the host runs game version {NetProtocol.GameVersion} (protocol {NetProtocol.Version}, yours {ver}).{why}"); return;
            }
            int seat = -1;
            bool Free(int s) => Session.SeatOccupied[s] && (_seats[s] == null || _seats[s].Peer < 0);
            // 1) AD (oyun başlamışsa): yazılan ad tek bir kulübün menajer adına uyuyor mu — katılım sırası ne olursa olsun herkes kendi kulübüne
            int nameSeat = -1;
            if (Session.SetupComplete)
            {
                var managers = new string[World.HumanSeats];
                for (int s = 1; s < World.HumanSeats; s++) if (Session.SeatOccupied[s]) managers[s] = Session.World.GetHumanClub(s)?.ManagerName;
                nameSeat = SeatNames.Find(name, managers, GameConfig.Current.NetSeatNameTolerance);
            }
            // 2) KİMLİK: bu oturumda aynı token'la oturulmuş koltuk (geri dönen), yoksa kayıttaki koltuk kimliği
            int tokSeat = -1;
            if (!string.IsNullOrEmpty(token))
            {
                for (int s = 1; s < World.HumanSeats && tokSeat < 0; s++) if (_seats[s] != null && _seats[s].Token == token) tokSeat = s;
                for (int s = 1; s < World.HumanSeats && tokSeat < 0; s++) if (Session.SeatOccupied[s] && Session.SeatTokens[s] == token) tokSeat = s;
            }
            if (nameSeat >= 0 && Free(nameSeat)) seat = nameSeat;
            else if (tokSeat >= 0) seat = tokSeat;
            else if (nameSeat >= 0)
            {
                // adı bir kulübe uyuyor ama o koltukta başka biri bağlı: başka koltuğa kaydırılmaz (iki menajerin kulüpleri yer değiştirirdi)
                var nc = Session.World.GetHumanClub(nameSeat);
                Refuse(peer, $"{nc?.Name} ({nc?.ManagerName}) is in use by another connected player ({_seats[nameSeat]?.Name}). Ask the host to sort it out, then join again."); return;
            }
            else if (!Session.SetupComplete)
            {
                // kurulum lobisi: bağlı eşi olmayan ilk dolu koltuk; önce vekilde olmayanlar
                for (int s = 1; s < World.HumanSeats && seat < 0; s++) if (Free(s) && !Session.SeatAi[s]) seat = s;
                for (int s = 1; s < World.HumanSeats && seat < 0; s++) if (Free(s)) seat = s;
            }
            else
            {
                // oyun başlamış, ne adı ne bilgisayarı tanınıyor: tek boş koltuk kaldıysa o; birden çok boş koltuk varsa tahmin edilmez — hangi adla girileceği söylenir
                var free = new List<int>(); for (int s = 1; s < World.HumanSeats; s++) if (Free(s)) free.Add(s);
                if (free.Count == 1) seat = free[0];
                else if (free.Count > 1)
                {
                    Refuse(peer, $"No manager called \"{name}\" in this game. Join with your manager name: {string.Join(", ", free.Select(s => { var fc = Session.World.GetHumanClub(s); return $"{fc?.ManagerName} ({fc?.Name})"; }))}."); return;
                }
            }
            if (seat < 0) { Refuse(peer, "The game is full"); return; }
            if (_seats[seat] != null && _seats[seat].Peer >= 0)
            {
                // koltukta bağlı biri var. AYNI BİLGİSAYARSA (aynı kimlik) bu, kopan bağlantısını yenileyen menajerdir — host eski bağlantının öldüğünü henüz görmemiştir (NetTimeoutSeconds): eski bağlantı
                // kapatılır, yenisi koltuğa oturur. Başka bilgisayarsa koltuk doludur.
                if (string.IsNullOrEmpty(token) || _seats[seat].Token != token) { Refuse(peer, "That seat is taken"); return; }
                int old = _seats[seat].Peer; _peerSeat.Remove(old); _seats[seat].Peer = -1;
                Log?.Invoke($"koltuk {seat} ({_seats[seat].Name}): aynı bilgisayardan yeni bağlantı — eski bağlantı (eş {old}) kapatıldı");
                try { Transport.Disconnect(old); } catch { }
            }
            if (Session.SeatAi[seat])
            {
                // menajer döndü: koltuk yine onun — önce herkese yayınlanır (dönen eş henüz listede değil), anlık görüntüsü bunu içerir
                var back = Submit(new SeatAiCommand { TargetSeat = seat, On = false });
                Log?.Invoke($"koltuk {seat} vekilden geri alındı: {(back.Ok ? back.Message : "RET " + back.Message)}");
            }
            // kimlik tek koltuğa bağlıdır: başka koltuktaki eski kaydı silinir; oturulan koltuğa yazılır (host'un kaydına girer — sonraki yüklemede ad ne yazılırsa yazılsın aynı koltuk)
            if (!string.IsNullOrEmpty(token))
                for (int s = 1; s < World.HumanSeats; s++)
                {
                    if (s == seat) continue;
                    if (_seats[s] != null && _seats[s].Peer < 0 && _seats[s].Token == token) _seats[s].Token = null;
                    if (Session.SeatTokens[s] == token) Session.SeatTokens[s] = null;
                }
            Session.SeatTokens[seat] = string.IsNullOrEmpty(token) ? null : token;
            _seats[seat] = new SeatInfo { Name = string.IsNullOrWhiteSpace(name) ? $"Manager {seat + 1}" : name.Trim(), Token = token, Peer = peer, OfflineSince = -1, Version = theirVersion };
            _peerSeat[peer] = seat;
            Log?.Invoke($"{_seats[seat].Name} → koltuk {seat}");
            SendWelcome(peer, seat);
            BroadcastLobby();
        }

        private void HandleCmd(int peer, BinaryReader r)
        {
            int cmdId = r.ReadInt32();
            var cmd = CommandCodec.Read(r);
            if (!_peerSeat.TryGetValue(peer, out int seat)) { Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.Reject, w => { w.Write(cmdId); w.Write("Not joined"); })); return; }
            cmd.Seat = seat;
            var res = Session.Execute(cmd);
            if (!res.Ok) { Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.Reject, w => { w.Write(cmdId); w.Write(res.Message ?? "rejected"); })); return; }
            Broadcast(cmd, seat, cmdId);
            Applied?.Invoke(seat, cmd);
            if (cmd is SetupDoneCommand || cmd is SetupClubCommand) BroadcastLobby();
        }

        private void Broadcast(Command cmd, int seat, int cmdId)
        {
            Seq++;
            var parts = Session.StateHashParts(); long hash = 1469598103934665603L; unchecked { foreach (var p in parts) hash = (hash ^ p) * 1099511628211L; }
            var bytes = CommandCodec.Encode(cmd);
            var pkt = NetProtocol.Pack(NetProtocol.Msg.Apply, w => { w.Write(Seq); w.Write(seat); w.Write(cmdId); NetProtocol.WriteBytes(w, bytes); w.Write(hash); w.Write(parts.Length); foreach (var p in parts) w.Write(p); });   // bölüm özetleri: istemci tutmayanı günlüğe yazar
            foreach (var p in _peerSeat.Keys.ToList()) Transport.Send(p, pkt);
            if (cmd is ContinueCommand || cmd is CancelContinueCommand) BroadcastLobby();
        }

        private void BroadcastLobby()
        {
            var lobby = Lobby();
            var pkt = NetProtocol.Pack(NetProtocol.Msg.Lobby, w => NetProtocol.WriteLobby(w, lobby));
            foreach (var p in _peerSeat.Keys.ToList()) Transport.Send(p, pkt);
            LobbyChanged?.Invoke();
        }

        private void SendWelcome(int peer, int seat)
        {
            var snapshot = SaveGame.ToBytes(Session, seat, seatTokens: false);   // koltuk kimlikleri istemciye gitmez
            string config = GameConfig.ToJson();
            var lobby = Lobby();
            int aiMask = 0; for (int s = 0; s < World.HumanSeats; s++) if (Session.SeatAi[s]) aiMask |= 1 << s;
            Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.Welcome, w =>
            {
                w.Write(seat); w.Write(Seq); w.Write(config); NetProtocol.WriteBytes(w, snapshot); NetProtocol.WriteLobby(w, lobby); w.Write(aiMask);   // vekildeki koltuklar (kayda girmez: anlık görüntüde yok)
            }));
            Log?.Invoke($"koltuk {seat}'a anlık görüntü gönderildi ({snapshot.Length / 1024} KB, sıra {Seq})");
        }

        /// <summary>GÜNCELLEME İSTEĞİ (UpdateGet: istenen göreli yollar): yalnız host'un listesindeki dosyalar gönderilir — arka plan iş parçacığında, ChunkSize'lık UpdateFile çerçeveleriyle (yol, konum, boy, baytlar),
        /// bitince UpdateDone. Eş koparsa gönderim durur. Koltuğa oturmuş eşe gönderilmez.</summary>
        private void HandleUpdateGet(int peer, BinaryReader r)
        {
            if (!_offered.TryGetValue(peer, out var src) || src == null || !src.Ready || _peerSeat.ContainsKey(peer)) return;
            int n = r.ReadInt32(); if (n < 0 || n > src.Manifest.Count) return;
            var byPath = src.Manifest.ToDictionary(e => e.Path, StringComparer.Ordinal);
            var files = new List<NetUpdate.Entry>();
            for (int i = 0; i < n; i++) { string p = r.ReadString(); if (byPath.TryGetValue(p, out var e)) files.Add(e); }
            var cts = new CancellationTokenSource();
            if (_sending.TryRemove(peer, out var old)) old.Cancel();
            _sending[peer] = cts;
            long total = files.Sum(e => e.Size);
            Log?.Invoke($"eş {peer}'e güncelleme gönderiliyor: {files.Count} dosya, {NetUpdate.Size(total)}");
            var t = new Thread(() => SendFiles(peer, src.Root, files, cts.Token)) { IsBackground = true, Name = "SuperLig.Update" + peer };
            t.Start();
        }

        private void SendFiles(int peer, string root, List<NetUpdate.Entry> files, CancellationToken ct)
        {
            try
            {
                var buf = new byte[NetUpdate.ChunkSize];
                foreach (var e in files)
                {
                    using var fs = new FileStream(e.Local ?? Path.Combine(root, e.Path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    long off = 0;
                    do
                    {
                        if (ct.IsCancellationRequested) { _bgLog.Enqueue($"eş {peer}: güncelleme gönderimi kesildi"); return; }
                        int k = fs.Read(buf, 0, buf.Length);
                        var chunk = new byte[k]; Array.Copy(buf, chunk, k);
                        long at = off;
                        Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.UpdateFile, w => { w.Write(e.Path); w.Write(at); w.Write(e.Size); NetProtocol.WriteBytes(w, chunk); }));
                        off += k;
                        if (k == 0) break;
                    } while (off < e.Size);
                }
                Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.UpdateDone, null));
                _bgLog.Enqueue($"eş {peer}: güncelleme gönderildi ({files.Count} dosya)");
            }
            catch (Exception ex) { _bgLog.Enqueue($"eş {peer}: güncelleme gönderilemedi — {ex.Message}"); Transport.Disconnect(peer); }
            finally { _sending.TryRemove(peer, out _); }
        }

        private void Refuse(int peer, string reason)
        {
            Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.Refuse, w => w.Write(reason)));
            Log?.Invoke($"eş {peer} reddedildi: {reason}");
        }

        public void Dispose() { foreach (var c in _sending.Values) c.Cancel(); Transport.Dispose(); }
    }

    /// <summary>
    /// KOLTUK ADI EŞLEME (NetHost.HandleHello): yüklenen çevrimiçi oyunda katılanın yazdığı adı kulüplerin menajer adlarıyla karşılaştırır. Karşılaştırma yalın biçimde yapılır (Normalize):
    /// küçük harf; Türkçe ve aksanlı harfler yalın (İ I ı → i, ş → s, ğ → g, ü → u, ö → o, ç → c, é → e…); harf ve rakam dışındaki her şey (boşluk, nokta, tire) atılır.
    /// Find: 1) yalın biçimi birebir aynı olan TEK koltuk; 2) yoksa yakın olan TEK koltuk — yazım farkı (Distance: ekleme / silme / değiştirme sayısı) kısa adın uzunluğu / hoşgörü kadar
    /// (GameConfig.NetSeatNameTolerance 4 → 4–7 harfte 1, 8–11 harfte 2) ya da adlardan biri ötekinin başı (en az 3 harf: "eren" = "Erenov"). Birden çok koltuk uyuyorsa belirsizdir: −1.
    /// </summary>
    public static class SeatNames
    {
        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char raw in s)
            {
                char ch = raw == 'İ' || raw == 'I' || raw == 'ı' ? 'i' : char.ToLowerInvariant(raw);
                switch (ch)
                {
                    case 'ş': ch = 's'; break; case 'ğ': ch = 'g'; break; case 'ç': ch = 'c'; break; case 'ñ': ch = 'n'; break;
                    case 'ü': case 'ú': case 'ù': case 'û': ch = 'u'; break;
                    case 'ö': case 'ó': case 'ò': case 'ô': case 'õ': ch = 'o'; break;
                    case 'á': case 'à': case 'â': case 'ä': case 'ã': case 'å': ch = 'a'; break;
                    case 'é': case 'è': case 'ê': case 'ë': ch = 'e'; break;
                    case 'í': case 'ì': case 'î': case 'ï': ch = 'i'; break;
                }
                if (ch == '\u0307') continue;   // "i̇": bazı ortamlarda İ'nin küçüğü i + birleşen nokta olarak gelir
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            }
            return sb.ToString();
        }

        /// <summary>Yazım farkı (Levenshtein): bir adı ötekine çeviren en az ekleme / silme / değiştirme sayısı.</summary>
        public static int Distance(string a, string b)
        {
            a ??= ""; b ??= "";
            var prev = new int[b.Length + 1]; var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++) cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                var t = prev; prev = cur; cur = t;
            }
            return prev[b.Length];
        }

        /// <summary>Katılanın adına uyan TEK koltuğun dizini (managers: koltuk başına menajer adı, boş koltuk null); uyan yoksa ya da birden çok koltuk uyuyorsa −1.</summary>
        public static int Find(string joinName, IReadOnlyList<string> managers, int tolerance)
        {
            string j = Normalize(joinName); if (j.Length == 0 || managers == null) return -1;
            int hit = -1, n = 0;
            for (int i = 0; i < managers.Count; i++) { string m = Normalize(managers[i]); if (m.Length > 0 && m == j) { hit = i; n++; } }
            if (n == 1) return hit;
            if (n > 1) return -1;
            hit = -1; n = 0;
            for (int i = 0; i < managers.Count; i++)
            {
                string m = Normalize(managers[i]); if (m.Length == 0) continue;
                int shorter = Math.Min(j.Length, m.Length), limit = shorter / Math.Max(1, tolerance);
                bool prefix = shorter >= 3 && (m.StartsWith(j, StringComparison.Ordinal) || j.StartsWith(m, StringComparison.Ordinal));
                if (prefix || (limit > 0 && Distance(j, m) <= limit)) { hit = i; n++; }
            }
            return n == 1 ? hit : -1;
        }
    }
}
