using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
    /// MAÇ DEVRALMA (Poll): maça gitmiş (GO TO MATCH) koltuk NetTakeoverSeconds boyunca kopuk kalırsa host o koltuk ADINA MatchTakeoverCommand üretir (SubmitFor) — maçını yapay zekâ sürdürür (GameSession.MatchTakeover). Başka hiçbir adımda koltuk adına komut üretilmez; kopan beklenir.
    /// VEKİL YÖNETİM: host isterse bağlı olmayan koltukları yapay zekâya emanet eder (AiForMissing → SeatAiCommand; GameSession.SeatAi) — oyun onları beklemez. Menajer bağlanınca (Hello) koltuğu kendiliğinden
    /// geri alır: host önce SeatAiCommand (Off) yayınlar, sonra anlık görüntüyü gönderir. Welcome, vekildeki koltukların maskesini de taşır (kayda girmediği için anlık görüntüde yoktur).
    /// KOLTUK EŞLEME (Hello): 1) bu oturumda aynı kimlikle (token) oturmuş koltuk; 2) oyun başlamışsa (kayıt yüklendi) MENAJER ADI kulübün menajer adıyla aynı olan boş koltuk — yüklenen oyunda herkes hangi sırayla
    /// katılırsa katılsın kendi kulübüne oturur, biri eksikse ötekiler kaymaz; 3) boş ilk koltuk (önce vekilde olmayanlar).
    /// </summary>
    public sealed class NetHost
    {
        public GameSession Session { get; private set; }
        public INetTransport Transport { get; }
        public long Seq { get; private set; }
        public int HostSeat => 0;
        public string HostName { get; }

        private sealed class SeatInfo { public string Name; public string Token; public int Peer = -1; public double OfflineSince = -1; }   // OfflineSince: kopma anı (saniye, _clock); bağlıyken −1
        private readonly SeatInfo[] _seats = new SeatInfo[World.HumanSeats];
        private readonly Dictionary<int, int> _peerSeat = new Dictionary<int, int>();
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private double Now => _clock.Elapsed.TotalSeconds;

        /// <summary>Uzaktan gelen bir komut uygulandı (arayüz yenilensin).</summary>
        public event Action<int, Command> Applied;
        /// <summary>Lobi değişti (katılım, kopma, kurulum bitti).</summary>
        public event Action LobbyChanged;
        public event Action<string> Log;

        public NetHost(GameSession session, INetTransport transport, string hostName)
        {
            Session = session; Transport = transport; HostName = hostName ?? "Host";
            _seats[0] = new SeatInfo { Name = HostName, Token = "host", Peer = -1 };
            transport.PeerConnected += OnPeerConnected;
            transport.PeerDisconnected += OnPeerDisconnected;
            transport.Received += OnReceived;
        }

        public void Poll()
        {
            Transport.Poll();
            TakeoverCheck();
        }

        /// <summary>Maça gitmiş ve NetTakeoverSeconds boyunca kopuk kalan koltuğun maçını yapay zekâ devralır: koltuk adına MatchTakeoverCommand (sahiplik = bildirdiği son + 1; GameSession doğrular). Bir kez; maçı yoksa / gitmemişse / bitmişse hiçbir şey.</summary>
        private void TakeoverCheck()
        {
            var c = GameConfig.Current; double now = Now;
            for (int s = 1; s < World.HumanSeats; s++)
            {
                var info = _seats[s]; if (info == null || info.Peer >= 0 || info.OfflineSince < 0 || now - info.OfflineSince < c.NetTakeoverSeconds) continue;
                if (!Session.SeatOccupied[s] || !Session.MatchReady(s)) continue;
                var hc = Session.World.GetHumanClub(s); var m = hc != null ? Session.MatchToday(hc.Id) : null;
                if (m == null || m.Played || Session.MatchProgress(s, m.Key) == int.MaxValue || Session.TakenOver(m.Key, hc.Id)) continue;
                var r = SubmitFor(s, new MatchTakeoverCommand { MatchKey = m.Key, Chain = Session.MatchProgress(s, m.Key) + 1 });
                Log?.Invoke($"koltuk {s} ({info.Name}) maçta kopuk kaldı → devralma: {(r.Ok ? r.Message : "RET " + r.Message)}");
            }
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

        /// <summary>Host kayıt yükledi / oturum değişti: herkese yeni anlık görüntü.</summary>
        public void ReplaceSession(GameSession session)
        {
            Session = session;
            foreach (var kv in _peerSeat.ToList()) SendWelcome(kv.Key, kv.Value);
            LobbyChanged?.Invoke();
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

        /// <summary>Bağlı olmayan, vekilde de olmayan dolu koltuklar (host'un "AI devralsın" düğmesi bunlar için).</summary>
        public List<int> MissingSeats()
        {
            var list = new List<int>();
            for (int s = 1; s < World.HumanSeats; s++) if (Session.SeatOccupied[s] && !Session.SeatAi[s] && (_seats[s] == null || _seats[s].Peer < 0)) list.Add(s);
            return list;
        }

        /// <summary>Bağlı olmayan bütün koltukları yapay zekâya emanet eder (SeatAiCommand On, koltuk başına); döner: devredilen koltuk sayısı ve ilk ret nedeni (draft sürüyorsa hiçbiri devredilmez).</summary>
        public (int count, string error) AiForMissing()
        {
            int n = 0; string err = null;
            foreach (int s in MissingSeats()) { var r = Submit(new SeatAiCommand { TargetSeat = s, On = true }); if (r.Ok) n++; else err ??= r.Message; }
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
            if (ver != NetProtocol.Version) { Refuse(peer, $"Version mismatch — the host runs game version {NetProtocol.GameVersion} (protocol {NetProtocol.Version}, yours {ver}). Everyone must use the same build."); return; }
            int seat = -1;
            bool Free(int s) => Session.SeatOccupied[s] && (_seats[s] == null || _seats[s].Peer < 0);
            for (int s = 1; s < World.HumanSeats; s++) if (_seats[s] != null && _seats[s].Token == token) { seat = s; break; }   // geri dönen
            if (seat < 0 && Session.SetupComplete && !string.IsNullOrWhiteSpace(name))
            {
                // oyun başlamış (yüklenen kayıt / host yeniden açıldı): menajer adı kulübün menajer adıyla aynı olan boş koltuk — katılım sırası ne olursa olsun herkes kendi kulübüne oturur
                for (int s = 1; s < World.HumanSeats; s++)
                    if (Free(s) && string.Equals(Session.World.GetHumanClub(s)?.ManagerName?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) { seat = s; break; }
            }
            if (seat < 0)
            {
                // yeni katılım: bağlı eşi olmayan ilk dolu koltuk (kopan oyuncu yeni token'la / başka makineden de girebilsin diye koltuk kilitlenmez); önce vekilde olmayanlar
                for (int s = 1; s < World.HumanSeats && seat < 0; s++) if (Free(s) && !Session.SeatAi[s]) seat = s;
                for (int s = 1; s < World.HumanSeats && seat < 0; s++) if (Free(s)) seat = s;
            }
            if (seat < 0) { Refuse(peer, "The game is full"); return; }
            if (_seats[seat] != null && _seats[seat].Peer >= 0) { Refuse(peer, "That seat is taken"); return; }
            if (Session.SeatAi[seat])
            {
                // menajer döndü: koltuk yine onun — önce herkese yayınlanır (dönen eş henüz listede değil), anlık görüntüsü bunu içerir
                var back = Submit(new SeatAiCommand { TargetSeat = seat, On = false });
                Log?.Invoke($"koltuk {seat} vekilden geri alındı: {(back.Ok ? back.Message : "RET " + back.Message)}");
            }
            _seats[seat] = new SeatInfo { Name = string.IsNullOrWhiteSpace(name) ? $"Manager {seat + 1}" : name.Trim(), Token = token, Peer = peer, OfflineSince = -1 };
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
            var snapshot = SaveGame.ToBytes(Session, seat);
            string config = GameConfig.ToJson();
            var lobby = Lobby();
            int aiMask = 0; for (int s = 0; s < World.HumanSeats; s++) if (Session.SeatAi[s]) aiMask |= 1 << s;
            Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.Welcome, w =>
            {
                w.Write(seat); w.Write(Seq); w.Write(config); NetProtocol.WriteBytes(w, snapshot); NetProtocol.WriteLobby(w, lobby); w.Write(aiMask);   // vekildeki koltuklar (kayda girmez: anlık görüntüde yok)
            }));
            Log?.Invoke($"koltuk {seat}'a anlık görüntü gönderildi ({snapshot.Length / 1024} KB, sıra {Seq})");
        }

        private void Refuse(int peer, string reason)
        {
            Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.Refuse, w => w.Write(reason)));
            Log?.Invoke($"eş {peer} reddedildi: {reason}");
        }

        public void Dispose() => Transport.Dispose();
    }
}
