using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    /// GÜNCELLEME (karar; NetUpdate, tasarım §10.6): kendi kurulumu (Local) verilmişse Hello'nun sonuna güncelleyici sürümünü, oyun sürümünü ve kurulumun parmak izini ekler. Host UpdateOffer gönderirse
    /// eksik / farklı dosyalar hesaplanır ve UpdateOffered olayı çıkar; arayüz AcceptUpdate (dosyaları ister, Local.Root içindeki NetUpdate.StageDir'e yazar, her dosyanın özetini doğrular — UpdateReady),
    /// SkipUpdate (isteğe bağlıysa güncellemeden katılır) ya da DeclineUpdate (bağlantıyı kapatır) der. İndirilecek dosya yoksa (yalnız yerelde fazla dosya var) kendiliğinden güncellemeden katılır.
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

        /// <summary>Bu bilgisayarın kurulumu (Unity build'i; editörde / konsolda null — o zaman Hello'ya güncelleme eki gitmez).</summary>
        public NetUpdate.Source Local { get; }

        /// <summary>Host'un güncelleme önerisi: host'un sürümü ve protokolü, zorunlu mu (protokol farklı), indirilecek dosyalar ve toplam boy.</summary>
        public sealed class UpdateOffer { public string HostVersion; public int HostProtocol; public bool Required; public List<NetUpdate.Entry> Needed; public long Bytes; }
        public UpdateOffer Offer { get; private set; }
        /// <summary>İndirilen bayt (ilerleme: UpdateReceived / Offer.Bytes).</summary>
        public long UpdateReceived { get; private set; }
        /// <summary>Dosyaların hepsi indi ve doğrulandı: arayüz komut dosyasını çalıştırıp oyunu kapatır.</summary>
        public bool UpdateReady { get; private set; }
        public string UpdateError { get; private set; }
        public event Action<UpdateOffer> UpdateOffered;
        private bool _updating; private FileStream _upFile; private NetUpdate.Entry _upEntry; private Dictionary<string, NetUpdate.Entry> _upByPath; private HashSet<string> _upDone;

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

        /// <param name="local">Bu bilgisayarın kurulumu (güncelleme için; null = yok). Hazır olmalı (Source.Wait) — hazır değilse parmak izi boş gider, güncelleme önerilmez.</param>
        /// <param name="helloVersion">Hello'daki protokol sürümü (yalnız konsol denemesi eski istemciyi taklit eder; oyunda NetProtocol.Version).</param>
        public NetClient(INetTransport transport, string name, string token = null, NetUpdate.Source local = null, int helloVersion = NetProtocol.Version)
        {
            Transport = transport; Name = name ?? "Manager"; Token = token ?? Guid.NewGuid().ToString("N"); Local = local; _helloVersion = helloVersion;
            transport.PeerDisconnected += _ => { Connected = false; if (Session != null) Session.RemoteDayEnd = false;   /* host yok: bekleyen gün sonu burada oynatılır */ Log?.Invoke("host bağlantısı koptu" + (transport is TcpTransport tt && tt.LastTimeout != null ? " — " + tt.LastTimeout : "")); Disconnected?.Invoke(); };
            transport.Received += OnReceived;
            SendHello(Local != null && Local.Ready ? Local.Fingerprint : "");
        }

        private readonly int _helloVersion;
        /// <summary>Hello: protokol, ad, kimlik + güncelleme ekleri (güncelleyici sürümü, oyun sürümü, parmak izi — boşsa host güncelleme önermez —, platform). Kurulum yoksa ek gitmez.</summary>
        private void SendHello(string print)
        {
            Transport.Send(0, NetProtocol.Pack(NetProtocol.Msg.Hello, w =>
            {
                w.Write(_helloVersion); w.Write(Name); w.Write(Token);
                if (Local != null) { w.Write(NetUpdate.Updater); w.Write(NetProtocol.GameVersion); w.Write(print ?? ""); w.Write(Local.Platform); }
            }));
        }

        /// <summary>Güncellemeyi kabul et: indirilecek dosyalar istenir; bekletme klasörü önce boşaltılır.</summary>
        public void AcceptUpdate()
        {
            if (Offer == null || Local == null || _updating) return;
            try
            {
                string stage = Path.Combine(Local.Root, NetUpdate.StageDir);
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
                Directory.CreateDirectory(stage);
            }
            catch (Exception ex) { FailUpdate("cannot write to the game folder — " + ex.Message); return; }
            _updating = true; UpdateReceived = 0; UpdateReady = false; UpdateError = null;
            _upByPath = new Dictionary<string, NetUpdate.Entry>(StringComparer.Ordinal); foreach (var e in Offer.Needed) _upByPath[e.Path] = e;
            _upDone = new HashSet<string>(StringComparer.Ordinal);
            Transport.Send(0, NetProtocol.Pack(NetProtocol.Msg.UpdateGet, w => { w.Write(Offer.Needed.Count); foreach (var e in Offer.Needed) w.Write(e.Path); }));
            Log?.Invoke($"güncelleme indiriliyor: {Offer.Needed.Count} dosya, {NetUpdate.Size(Offer.Bytes)}");
        }

        /// <summary>İsteğe bağlı güncellemeyi geç: güncelleme önermemesi için boş parmak iziyle yeniden Hello (katılım her zamanki gibi).</summary>
        public void SkipUpdate()
        {
            if (Offer == null || Offer.Required) return;
            Offer = null; SendHello("");
        }

        /// <summary>Güncellemeyi reddet: katılım olmaz, bağlantı kapanır (RefuseReason yazılır — arayüz nedeni gösterir).</summary>
        public void DeclineUpdate()
        {
            RefuseReason = $"Update declined — the host runs version {Offer?.HostVersion ?? "?"}.";
            Offer = null; CloseUpdateFile(); Transport.Disconnect(0);
        }

        private void FailUpdate(string why)
        {
            UpdateError = why; _updating = false; CloseUpdateFile();
            Log?.Invoke("güncelleme başarısız: " + why);
            Transport.Disconnect(0);
        }

        private void CloseUpdateFile() { try { _upFile?.Dispose(); } catch { } _upFile = null; _upEntry = null; }

        private void HandleUpdateOffer(BinaryReader r)
        {
            string hv = r.ReadString(); int hp = r.ReadInt32(); bool required = r.ReadBoolean(); var manifest = NetUpdate.Read(r);
            if (Local == null || !Local.Ready) { RefuseReason = "The host offered an update but this copy of the game cannot update itself."; Transport.Disconnect(0); return; }
            if (manifest.Any(e => !NetUpdate.SafePath(e.Path) || e.Size < 0)) { RefuseReason = "The host's update list is not valid."; Transport.Disconnect(0); return; }
            var needed = NetUpdate.Needed(manifest, Local.Manifest);
            long bytes = needed.Sum(e => e.Size);
            if (bytes > NetUpdate.MaxTotal) { RefuseReason = "The host's update is too large."; Transport.Disconnect(0); return; }
            Log?.Invoke($"host güncelleme önerdi: {hv} (protokol {hp}{(required ? ", zorunlu" : "")}) — {needed.Count} dosya, {NetUpdate.Size(bytes)}");
            if (needed.Count == 0 && !required) { SendHello(""); return; }   // indirilecek bir şey yok (yalnız yerelde fazla dosya): güncellemeden katıl
            if (needed.Count == 0) { RefuseReason = $"Version mismatch — the host runs {hv}, but the host's {NetUpdate.PlatformName(Local.Platform)} update files are from another version. The host must rebuild them."; Transport.Disconnect(0); return; }
            Offer = new UpdateOffer { HostVersion = hv, HostProtocol = hp, Required = required, Needed = needed, Bytes = bytes };
            UpdateOffered?.Invoke(Offer);
        }

        /// <summary>Güncelleme parçası: bekletme klasöründeki dosyaya sırayla yazılır; dosya tamamlanınca özeti doğrulanır.</summary>
        private void HandleUpdateFile(BinaryReader r)
        {
            string path = r.ReadString(); long at = r.ReadInt64(); long size = r.ReadInt64(); var data = NetProtocol.ReadBytes(r);
            if (!_updating) return;
            if (!_upByPath.TryGetValue(path, out var e) || e.Size != size) { FailUpdate("unexpected file from the host: " + path); return; }
            try
            {
                if (_upEntry == null || _upEntry.Path != path)
                {
                    CloseUpdateFile();
                    if (at != 0) { FailUpdate("file arrived out of order: " + path); return; }
                    string full = Path.GetFullPath(Path.Combine(Local.Root, NetUpdate.StageDir, path));
                    string stage = Path.GetFullPath(Path.Combine(Local.Root, NetUpdate.StageDir)) + Path.DirectorySeparatorChar;
                    if (!full.StartsWith(stage, StringComparison.OrdinalIgnoreCase)) { FailUpdate("file outside the game folder: " + path); return; }
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    _upFile = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None); _upEntry = e;
                }
                if (at != _upFile.Position) { FailUpdate("file arrived out of order: " + path); return; }
                _upFile.Write(data, 0, data.Length); UpdateReceived += data.Length;
                if (_upFile.Position >= e.Size)
                {
                    string full = _upFile.Name; CloseUpdateFile();
                    if (NetUpdate.HashFile(full) != e.Hash) { FailUpdate("damaged file: " + path); return; }
                    _upDone.Add(path);
                }
            }
            catch (Exception ex) { FailUpdate("cannot write " + path + " — " + ex.Message); }
        }

        private void HandleUpdateDone()
        {
            if (!_updating) return;
            CloseUpdateFile();
            var missing = _upByPath.Keys.Where(p => !_upDone.Contains(p)).ToList();
            if (missing.Count > 0) { FailUpdate($"{missing.Count} file(s) did not arrive"); return; }
            _updating = false; UpdateReady = true;
            Log?.Invoke($"güncelleme indi ve doğrulandı: {_upDone.Count} dosya");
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
                    case NetProtocol.Msg.UpdateOffer: HandleUpdateOffer(r); break;
                    case NetProtocol.Msg.UpdateFile: HandleUpdateFile(r); break;
                    case NetProtocol.Msg.UpdateDone: HandleUpdateDone(); break;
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
