using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Save;

namespace SuperLig.Core.Net
{
    /// <summary>
    /// İstemci tarafı: host'a bağlanır, Hello gönderir, Welcome ile koltuğunu + ayarları + tam anlık görüntüyü alır ve dünyanın kendi kopyasını kurar.
    /// Sonrasında her komutu host'a gönderir (Cmd) ve host'un yayınladığı Apply'ları (kendi komutları dahil) sırayla kendi kopyasında çalıştırır;
    /// her Apply'daki host durum özeti (hash) kendi özetiyle tutmazsa Resync ister (host yeni anlık görüntü gönderir). <see cref="Submit"/> host'un yanıtını
    /// (yankı Apply ya da Reject) bekleyerek döner — arayüz komut sonucunu eskisi gibi anında görür.
    /// </summary>
    public sealed class NetClient
    {
        public GameSession Session { get; private set; }
        public INetTransport Transport { get; }
        public int Seat { get; private set; } = -1;
        public long Seq { get; private set; }
        public bool Joined => Session != null && Seat >= 0;
        public bool Connected { get; private set; } = true;
        /// <summary>Host'tan son çerçevenin üstünden geçen süre (sn).</summary>
        public double HostSilence => Connected && Transport is TcpTransport tt ? tt.SilenceSeconds(0) : 0;
        /// <summary>BAĞLANTI TAKILDI: host NetStallSeconds'tan uzun süredir sessiz ama henüz kopmuş sayılmadı (NetTimeoutSeconds). Arayüz maçı bekletir ve komut göndermez; veri yeniden akınca
        /// kendiliğinden sürer, akmazsa bağlantı kopmuş sayılır (Disconnected → yeniden bağlanma).</summary>
        public bool Stalled => Connected && HostSilence > GameConfig.Current.NetStallSeconds;
        public string Name { get; }
        public string Token { get; }
        public List<NetProtocol.LobbySeat> Lobby { get; private set; } = new List<NetProtocol.LobbySeat>();
        public string RefuseReason { get; private set; }
        public int ResyncCount { get; private set; }

        /// <summary>Welcome geldi: Session ve Seat hazır (ilk katılım ya da yeniden eşitleme).</summary>
        public event Action JoinedEvent;
        /// <summary>Bir komut (kendi ya da başkasının) uygulandı: seat, komut.</summary>
        public event Action<int, Command> Applied;
        public event Action LobbyChanged;
        public event Action<string> Refused;
        public event Action Disconnected;
        /// <summary>Host'tan bildirim (Msg.Notice; ör. "Saving game…").</summary>
        public event Action<string> Notice;
        public event Action<string> Log;

        /// <summary>Yanıt beklenirken her turda çağrılır (aynı süreçte host da çalışıyorsa — konsol loopback denemesi — host'u da döndürmek için; Unity'de boş).</summary>
        public Action WhileWaiting { get; set; }

        private int _nextCmdId = 1;
        private int _waitCmdId = -1;
        private CommandResult _waitResult;

        public NetClient(INetTransport transport, string name, string token = null)
        {
            Transport = transport; Name = name ?? "Manager"; Token = token ?? Guid.NewGuid().ToString("N");
            transport.PeerDisconnected += _ => { Connected = false; if (Session != null) Session.RemoteDayEnd = false;   /* host yok: bekleyen gün sonu burada oynatılır */ Log?.Invoke("host bağlantısı koptu" + (transport is TcpTransport tt && tt.LastTimeout != null ? " — " + tt.LastTimeout : "")); Disconnected?.Invoke(); };
            transport.Received += OnReceived;
            transport.Send(0, NetProtocol.Pack(NetProtocol.Msg.Hello, w => { w.Write(NetProtocol.Version); w.Write(Name); w.Write(Token); }));
        }

        /// <summary>Taşıma olaylarını dağıtır. Kalp atışı taşıma katmanındadır (TcpTransport, arka plan): host NetTimeoutSeconds sessiz kalırsa bağlantı kapanır → Disconnected.</summary>
        public void Poll() => Transport.Poll();

        /// <summary>Welcome (ya da Refuse) gelene kadar bekler. Katıldıysa true.</summary>
        public bool WaitJoin(int timeoutMs = 10000)
        {
            var sw = Stopwatch.StartNew();
            while (!Joined && RefuseReason == null && Connected && sw.ElapsedMilliseconds < timeoutMs) { WhileWaiting?.Invoke(); Poll(); Thread.Sleep(5); }
            return Joined;
        }

        /// <summary>Komutu host'a gönderir, yankısını (Apply) ya da reddini (Reject) bekler ve sonucu döner. Beklerken diğer paketler de işlenir.</summary>
        public CommandResult Submit(Command cmd, int timeoutMs = 10000)
        {
            if (!Joined) return CommandResult.Fail("Not connected to the host");
            if (!Connected) return CommandResult.Fail("Connection to the host was lost");
            cmd.Seat = Seat;
            byte[] bytes;
            try { bytes = CommandCodec.Encode(cmd); }
            catch (Exception ex) { return CommandResult.Fail("Command cannot be sent: " + ex.Message); }
            int id = _nextCmdId++;
            _waitCmdId = id; _waitResult = null;
            Transport.Send(0, NetProtocol.Pack(NetProtocol.Msg.Cmd, w => { w.Write(id); w.Write(bytes); }));
            var sw = Stopwatch.StartNew();
            while (_waitResult == null && Connected && sw.ElapsedMilliseconds < timeoutMs && !Stalled) { WhileWaiting?.Invoke(); Poll(); Thread.Sleep(2); }   // bağlantı takıldıysa beklenmez (ekran donmasın): yankı sonra gelirse yine uygulanır
            _waitCmdId = -1;
            var r = _waitResult;
            _waitResult = null;
            if (r != null) return r;
            return CommandResult.Fail(!Connected ? "Connection to the host was lost" : Stalled ? "The host is not answering — waiting for the connection" : "The host did not answer in time");
        }

        /// <summary>Komutu host'a gönderir, yankısını BEKLEMEZ (maç ilerleme bildirimi — MatchProgressCommand — gibi sık ve sonucu kullanılmayan komutlar): yankı gelince her zamanki gibi sırasıyla
        /// uygulanır (HandleApply), reddi yok sayılır. Submit ekranı bir gidiş-dönüş boyunca durdurur (yarım saniyede bir bildirimde maç ekranı takılıyordu); bu durdurmaz. TCP sırası korunur:
        /// sonra gönderilen komut host'a sonra varır.</summary>
        public bool Post(Command cmd)
        {
            if (!Joined || !Connected) return false;
            cmd.Seat = Seat;
            byte[] bytes;
            try { bytes = CommandCodec.Encode(cmd); }
            catch (Exception ex) { Log?.Invoke("komut gönderilemedi: " + ex.Message); return false; }
            int id = _nextCmdId++;
            Transport.Send(0, NetProtocol.Pack(NetProtocol.Msg.Cmd, w => { w.Write(id); w.Write(bytes); }));
            return true;
        }

        private bool _resyncPending;

        /// <summary>Host'tan yeni anlık görüntü ister; Welcome gelene kadar Apply'lar yok sayılır (Welcome'daki sıra numarasından devam edilir).</summary>
        public void RequestResync()
        {
            if (_resyncPending) return;
            _resyncPending = true; ResyncCount++;
            Transport.Send(0, NetProtocol.Pack(NetProtocol.Msg.Resync, null));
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
                    case NetProtocol.Msg.Ping: break;   // eski kalp atışı iletisi (artık taşıma katmanında): yok sayılır
                    case NetProtocol.Msg.Welcome: HandleWelcome(r); break;
                    case NetProtocol.Msg.Refuse: RefuseReason = r.ReadString(); Log?.Invoke("host reddetti: " + RefuseReason); Refused?.Invoke(RefuseReason); break;
                    case NetProtocol.Msg.Apply: HandleApply(r); break;
                    case NetProtocol.Msg.Reject:
                    {
                        int cmdId = r.ReadInt32(); string msg = r.ReadString();
                        if (cmdId == _waitCmdId) _waitResult = CommandResult.Fail(msg);
                        break;
                    }
                    case NetProtocol.Msg.Lobby: Lobby = NetProtocol.ReadLobby(r); LobbyChanged?.Invoke(); break;
                    case NetProtocol.Msg.DayEnd: { int day = r.ReadInt32(); var packet = NetProtocol.ReadBytes(r); if (Session != null && !_resyncPending) Session.ReceiveDayEnd(day, packet); break; }   // host'un gün sonu raporları (yeni anlık görüntü bekleniyorsa yok sayılır)
                    case NetProtocol.Msg.Notice: { string t = r.ReadString(); Log?.Invoke("host bildirimi: " + t); Notice?.Invoke(t); break; }
                    case NetProtocol.Msg.Pong: break;
                }
            }
            catch (Exception ex) { Log?.Invoke("paket işlenemedi: " + ex.Message); }
        }

        private void HandleWelcome(BinaryReader r)
        {
            int seat = r.ReadInt32(); long seq = r.ReadInt64(); string config = r.ReadString();
            var snapshot = NetProtocol.ReadBytes(r);
            var lobby = NetProtocol.ReadLobby(r);
            int aiMask = r.BaseStream.Position < r.BaseStream.Length ? r.ReadInt32() : 0;   // vekildeki koltuklar
            GameConfig.LoadJson(config);
            var session = SaveGame.FromBytes(snapshot, out int savedSeat);
            session.Online = true;
            session.RemoteDayEnd = true;   // gün sonu maçlarını host oynatır; bu kopya raporları bekler (tasarım §10.1)
            for (int s = 0; s < World.HumanSeats; s++) session.SeatAi[s] = (aiMask & (1 << s)) != 0;
            Session = session; Seat = seat; Seq = seq; Lobby = lobby; _resyncPending = false;
            Log?.Invoke($"katıldı: koltuk {seat}, sıra {seq}, anlık görüntü {snapshot.Length / 1024} KB");
            JoinedEvent?.Invoke();
            LobbyChanged?.Invoke();
        }

        private void HandleApply(BinaryReader r)
        {
            long seq = r.ReadInt64(); int seat = r.ReadInt32(); int cmdId = r.ReadInt32();
            var bytes = NetProtocol.ReadBytes(r); long hostHash = r.ReadInt64();
            long[] hostParts = null;
            if (r.BaseStream.Position < r.BaseStream.Length) { int np = r.ReadInt32(); hostParts = new long[np]; for (int i = 0; i < np; i++) hostParts[i] = r.ReadInt64(); }
            if (Session == null) return;
            if (_resyncPending)
            {
                // yeni anlık görüntü bekleniyor: Apply yok sayılır (görüntü zaten bunu içerir); kendi komutumuzun yankısıysa sonucu yine bildir
                if (seat == Seat && cmdId == _waitCmdId && cmdId != 0) _waitResult = CommandResult.Success();
                return;
            }
            if (seq != Seq + 1)
            {
                Log?.Invoke($"sıra atladı (beklenen {Seq + 1}, gelen {seq}) → yeniden eşitleme");
                RequestResync();
                return;
            }
            Seq = seq;
            var cmd = CommandCodec.Decode(bytes);
            cmd.Seat = seat;
            var res = Session.Execute(cmd);
            long myHash = Session.StateHash();
            bool mine = seat == Seat && cmdId == _waitCmdId && cmdId != 0;
            if (mine) _waitResult = res.Ok ? res : CommandResult.Success(res.Message);   // host kabul etti: yerel kopyada da uygulanmış olmalı
            if (!res.Ok || myHash != hostHash)
            {
                string diff = "";
                if (hostParts != null)
                {
                    var myParts = Session.StateHashParts(); var names = new System.Collections.Generic.List<string>();
                    for (int i = 0; i < hostParts.Length && i < myParts.Length; i++) if (hostParts[i] != myParts[i]) names.Add(i < GameSession.HashPartNames.Length ? GameSession.HashPartNames[i] : i.ToString());
                    diff = names.Count == 0 ? "" : " — tutmayan bölümler: " + string.Join(", ", names);
                }
                Log?.Invoke(!res.Ok ? $"host'un kabul ettiği komut yerelde reddedildi ({res.Message}; komut: koltuk {seat} {cmd.Describe()}) → yeniden eşitleme"
                                    : $"durum özeti tutmadı (sıra {seq}; komut: koltuk {seat} {cmd.Describe()}){diff} → yeniden eşitleme");
                RequestResync();
            }
            Applied?.Invoke(seat, cmd);
        }

        public void Dispose() => Transport.Dispose();
    }
}
