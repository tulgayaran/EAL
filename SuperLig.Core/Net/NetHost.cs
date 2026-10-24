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
    /// </summary>
    public sealed class NetHost
    {
        public GameSession Session { get; private set; }
        public INetTransport Transport { get; }
        public long Seq { get; private set; }
        public int HostSeat => 0;
        public string HostName { get; }

        private sealed class SeatInfo { public string Name; public string Token; public int Peer = -1; }
        private readonly SeatInfo[] _seats = new SeatInfo[World.HumanSeats];
        private readonly Dictionary<int, int> _peerSeat = new Dictionary<int, int>();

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

        public void Poll() => Transport.Poll();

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
                    Seat = s, Name = info?.Name ?? "", Club = Session.World.GetHumanClub(s)?.Name ?? "",
                    Connected = s == HostSeat || (info != null && info.Peer >= 0), SetupDone = Session.SetupDone[s], Ready = Session.ReadyFlag(s)
                });
            }
            return list;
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
                if (_seats[seat] != null) _seats[seat].Peer = -1;
                Log?.Invoke($"koltuk {seat} ({_seats[seat]?.Name}) koptu");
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
                }
            }
            catch (Exception ex) { Log?.Invoke($"eş {peer} paketi işlenemedi: {ex.Message}"); }
        }

        private void HandleHello(int peer, BinaryReader r)
        {
            int ver = r.ReadInt32(); string name = r.ReadString(); string token = r.ReadString();
            if (ver != NetProtocol.Version) { Refuse(peer, $"Version mismatch — the host runs game version {NetProtocol.GameVersion} (protocol {NetProtocol.Version}, yours {ver}). Everyone must use the same build."); return; }
            int seat = -1;
            for (int s = 1; s < World.HumanSeats; s++) if (_seats[s] != null && _seats[s].Token == token) { seat = s; break; }   // geri dönen
            if (seat < 0)
            {
                // yeni katılım: bağlı eşi olmayan ilk dolu koltuk (kopan oyuncu yeni token'la / başka makineden de girebilsin diye koltuk kilitlenmez)
                for (int s = 1; s < World.HumanSeats; s++)
                    if (Session.SeatOccupied[s] && (_seats[s] == null || _seats[s].Peer < 0)) { seat = s; break; }
            }
            if (seat < 0) { Refuse(peer, "The game is full"); return; }
            if (_seats[seat] != null && _seats[seat].Peer >= 0) { Refuse(peer, "That seat is taken"); return; }
            _seats[seat] = new SeatInfo { Name = string.IsNullOrWhiteSpace(name) ? $"Manager {seat + 1}" : name.Trim(), Token = token, Peer = peer };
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
            Transport.Send(peer, NetProtocol.Pack(NetProtocol.Msg.Welcome, w =>
            {
                w.Write(seat); w.Write(Seq); w.Write(config); NetProtocol.WriteBytes(w, snapshot); NetProtocol.WriteLobby(w, lobby);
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
