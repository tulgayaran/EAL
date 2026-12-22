using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Net;
using SuperLig.Core.Save;
using SuperLig.Core.WorldGen;
using UnityEngine;

namespace SuperLig.Game
{
    /// <summary>
    /// Oyunu ayağa kaldırır: CSV'yi StreamingAssets'ten okur, dünyayı kurar, oturumu açar; ağda host/istemci ayrımını yapar.
    /// Üç kip: Local (çevrimdışı ya da sıcak koltuk — komutlar doğrudan oturuma), Host (koltuk 0; komutlar uygulanıp herkese yayınlanır),
    /// Client (komutlar host'a gider, yankısı beklenir; dünya host'un anlık görüntüsünden kurulur). Ağ olayları Update'te Poll ile ana iş parçacığında dağıtılır.
    /// </summary>
    public sealed class GameBootstrap : MonoBehaviour
    {
        public static GameBootstrap Instance { get; private set; }

        [Header("Kurulum")]
        [Tooltip("0 = her Play'de yeni kura (rastgele seed; kullanılan seed günlüğe yazılır). Sabit sayı = hep aynı dünya.")]
        public int seed = 0;

        [Header("Açılış")]
        /// <summary>Açılış ekranı ve müziği KODDAN yönetilir (Inspector değil — sahnede kayıtlı değer kod varsayılanını eziyordu ve her açma/kapama alan adı değiştirmeyi gerektiriyordu).
        /// Şimdilik ikisi de KAPALI: oyun doğrudan ana menüyle açılır. Açmak için bu iki ayarı true yap.</summary>
        public static readonly bool IntroEnabled = false;
        public static readonly bool IntroMusicEnabled = false;
        [Tooltip("Oyun başı kurulum ekranlarını (oyuncu sayısı, kimlik, bütçe) atla; devHumanCount kadar koltuk varsayılanlarla açılır. Build'de kapalı olsun.")]
        public bool skipSetup = false;
        [Range(1, 4)] public int devHumanCount = 2;
        [Tooltip("StreamingAssets altındaki açılış müziği (mp3/ogg/wav). Yoksa sessiz açılır. Açık/kapalı: GameBootstrap.IntroMusicEnabled (kod).")]
        public string introMusicFile = "start.mp3";
        [Range(0f, 1f)] public float introMusicVolume = 0.8f;

        [Header("Arayüz")]
        [Tooltip("0 = otomatik (ekrana sığdır: her ekranda aynı tasarım alanı). Elle verilirse (1.25, 1.5, 2…) hepsini ezer — sığma güvencesi kalkar.")]
        public float uiScale = 0f;

        /// <summary>TASARIM ALANI (mantıksal px) — arayüzün kurulduğu ve denendiği görüş alanı: 4K ekran, Windows %150 ölçek, ×1,15 → ölçek 1,725 → 3840 / 1,725 × 2160 / 1,725 = 2226 × 1252.
        /// Her ekranda arayüz bu alanı gösterecek kadar ölçeklenir (EffectiveUiScale): tasarım ekranında sığan her sayfa her çözünürlükte sığar; küçük ekranda her şey orantılı küçülür.</summary>
        public const float DesignWidth = 2226f, DesignHeight = 1252f;
        /// <summary>Ölçeğin alt sınırı (çok küçük pencere: sıfıra yaklaşmasın; bu boyutta yazı zaten okunmaz).</summary>
        public const float MinUiScale = 0.3f;

        /// <summary>
        /// UI ölçeği — SABİT TASARIM ALANI (karar): ekranın çözünürlüğü ve Windows ölçeği ne olursa olsun mantıksal görüş alanı en az DesignWidth × DesignHeight'tır;
        /// ölçek = min(ekran eni / DesignWidth, ekran boyu / DesignHeight). 16:9 ekranların hepsi tam tasarım alanını görür (4K → 1,725 · 2560×1440 → 1,15 · 1920×1080 → 0,8625 · 1366×768 → 0,61);
        /// daha dar oranlı ekranda (16:10, 4:3) en sınırlar — altta fazladan yer kalır; daha geniş ekranda (21:9) boy sınırlar — yanda fazladan yer kalır. Hiçbir ekranda sayfanın altı ya da sağı kesilmez.
        /// Eskiden ölçek Windows DPI'ından geliyor, yalnız 1600 × 1000'in altına düşmüyordu: 4K'da 2226 × 1252 görülürken 1080p'de 1778 × 1000 kalıyor, tasarım ekranında sığan sayfaların altı başka ekranlarda kesiliyordu.
        /// uiScale elle verilmişse onu kullanır.
        /// </summary>
        public float EffectiveUiScale
        {
            get
            {
                if (uiScale > 0.05f) return uiScale;
                return Mathf.Max(MinUiScale, Mathf.Min(Screen.width / DesignWidth, Screen.height / DesignHeight));
            }
        }

        /// <summary>
        /// Yerel oyuncunun koltuğu (0–4). Host 0; istemciye host katılımda atar. Sıcak koltuk (ağsız çok menajer, aynı ekran):
        /// menajerler sırayla oynar; biri Continue deyince sıra sonrakine geçer (SetLocalSeat), hepsi deyince gün ilerler.
        /// </summary>
        public int LocalSeat { get; private set; } = 0;
        public void SetLocalSeat(int seat) { LocalSeat = seat; }

        // ---------- Ağ ----------
        public enum NetMode { Local, Host, Client }
        public NetMode Net { get; private set; } = NetMode.Local;
        public NetHost Host { get; private set; }
        public NetClient Client { get; private set; }
        public bool Networked => Net != NetMode.Local;
        /// <summary>Sıcak koltuk: ağ yok ama birden çok menajer → aynı ekranda sırayla (devir perdesi).</summary>
        public bool HotSeat => !Networked && !PrepMode && Session != null && Session.OccupiedCount > 1;   // hazırlık kipinde (PrepMode) öteki koltuklar yalnız dünyayı tamamlar: sırayla oynanmaz
        public int NetPort { get; private set; } = NetProtocol.DefaultPort;
        /// <summary>Uzaktan (başka koltuktan) bir komut uygulandı: arayüz yenilensin (seat, komut).</summary>
        public event System.Action<int, Command> RemoteApplied;
        /// <summary>Lobi değişti (katılım/kopma/kurulum durumu).</summary>
        public event System.Action LobbyChanged;
        /// <summary>Oturum nesnesi değişti (istemci yeniden eşitlendi, host kayıt yükledi): kabuk olayları yeniden bağlar.</summary>
        public event System.Action SessionReplaced;
        /// <summary>İstemci: host bağlantısı koptu.</summary>
        public event System.Action NetDisconnected;

        /// <summary>BU KURULUM (güncellemeyi host verir — NetUpdate; tasarım §10.6): build'de oyunun dosya listesi (Windows: SuperLig.exe'nin klasörü · Mac: SuperLig.app paketi), açılışta arka planda
        /// hesaplanır (özetler persistentDataPath'teki önbellekte). Host bunu kaynak olarak verir (NetHost.UpdateSources), istemci parmak izini ve platformunu Hello'ya ekler (NetClient.Local). Editörde ve güncelleme askıdayken (NetUpdate.Enabled false) null: güncelleme yok.</summary>
        public static NetUpdate.Source LocalBuild { get; private set; }
        /// <summary>Windows host'un Mac kopyası: build klasörünün yanındaki "&lt;klasör&gt;_Mac" klasöründeki .app (NetUpdate.MacRoot; D:\EAL → D:\EAL_Mac) — Mac'teki menajere bu verilir. Host olurken yeniden okunur.</summary>
        public static NetUpdate.Source MacBuild { get; private set; }
        /// <summary>Bu kopya güncellenemiyorsa nedeni (Mac: macOS oyunu geçici bir yerden çalıştırıyor — App Translocation); null = güncellenebilir.</summary>
        public static string UpdateBlocked { get; private set; }
        /// <summary>Menajer zorunlu güncellemeyi reddetti (UpdatePrompt): otomatik yeniden bağlanma durur — host her seferinde yeniden sorardı. JOIN ONLINE GAME ile elle bağlanınca kalkar.</summary>
        public static bool UpdateDeclined { get; set; }
        /// <summary>İstemci: host'tan kısa bildirim (kayıt sırasında "Saving game…") — kabuk bildirim olarak gösterir.</summary>
        public event System.Action<string> NetNotice;
        public string NetStatus { get; private set; } = "";

        /// <summary>Kalıcı oyuncu kimliği (yeniden bağlanınca aynı koltuk) ve son kullanılan ad/adres (PlayerPrefs).</summary>
        public static string NetToken
        {
            get { var t = PlayerPrefs.GetString("SuperLig.NetToken", ""); if (string.IsNullOrEmpty(t)) { t = System.Guid.NewGuid().ToString("N"); PlayerPrefs.SetString("SuperLig.NetToken", t); PlayerPrefs.Save(); } return t; }
        }
        public static string LastManagerName { get => PlayerPrefs.GetString("SuperLig.ManagerName", ""); set { PlayerPrefs.SetString("SuperLig.ManagerName", value ?? ""); PlayerPrefs.Save(); } }
        /// <summary>Son yeni oyunda seçilen ligler (lig anahtarları; bu bilgisayarda kalır — PlayerPrefs). Kurulumdaki lig seçimi ekranı bu seçimle açılır.</summary>
        public static List<string> LastLeagues
        {
            get { var s = PlayerPrefs.GetString("SuperLig.Leagues", ""); var l = new List<string>(); foreach (var k in s.Split('|')) if (k.Length > 0) l.Add(k); return l; }
            set { PlayerPrefs.SetString("SuperLig.Leagues", value == null ? "" : string.Join("|", value)); PlayerPrefs.Save(); }
        }
        /// <summary>AUTOSAVE anahtarı (üst şerit; bu bilgisayarda kalır — PlayerPrefs): açıksa her pazartesi mevcut kayıt dosyasının üstüne sormadan kaydedilir (UIShell.Autosave).</summary>
        public static bool AutosaveOn { get => PlayerPrefs.GetInt("SuperLig.Autosave", 0) == 1; set { PlayerPrefs.SetInt("SuperLig.Autosave", value ? 1 : 0); PlayerPrefs.Save(); } }
        public static string LastHostAddress { get => PlayerPrefs.GetString("SuperLig.HostAddress", ""); set { PlayerPrefs.SetString("SuperLig.HostAddress", value ?? ""); PlayerPrefs.Save(); } }

        /// <summary>Host olur: verilen portta dinler, mevcut oturum (kurulum sürüyor ya da yüklenmiş oyun) dağıtılır. Koltuk 0 yerel.</summary>
        public bool StartHost(int port, string hostName)
        {
            if (Session == null) { Debug.LogError("StartHost: oturum yok"); return false; }
            try
            {
                var t = TcpTransport.Host(port);
                Host = new NetHost(Session, t, hostName) { BuildVersion = Application.version };   // Mac kopyasının Info.plist sürümü bununla karşılaştırılır (ikisi de bundleVersion)
                if (LocalBuild != null) Host.UpdateSources.Add(LocalBuild);   // güncellemeyi host verir: farklı kurulumla katılana bu klasörün dosyaları
                if (LocalBuild != null && LocalBuild.Platform == NetUpdate.PlatformWindows)   // Mac'teki menajere build'in yanındaki _Mac klasöründeki .app (o an okunur: oyun açıkken alınan Mac build'i de görülür)
                {
                    var mac = NetUpdate.MacRoot(LocalBuild.Root);
                    MacBuild = mac != null ? new NetUpdate.Source(mac, Path.Combine(Application.persistentDataPath, "update-manifest-mac.cache"), NetUpdate.PlatformMac) : null;
                    if (MacBuild != null) { Host.UpdateSources.Add(MacBuild); Debug.Log("[net] Mac update source: " + mac); }
                }
                Host.Log += m => { Debug.Log("[net host] " + m); GameLog.Event(World.Calendar.Today, "ağ: " + m); };
                Host.Applied += (seat, cmd) => RemoteApplied?.Invoke(seat, cmd);
                Host.LobbyChanged += () => LobbyChanged?.Invoke();
                Net = NetMode.Host; NetPort = port; LocalSeat = 0; Online = true; Session.Online = true;
                GameLog.TeamSeat = -1;   // takım günlüğü: host bütün insan kulüplerini yazar
                NetStatus = $"Hosting on port {port}";
                Debug.Log($"[net] host: port {port}, adresler {string.Join(", ", TcpTransport.LocalAddresses())}");
                return true;
            }
            catch (System.Exception ex) { Debug.LogError("Host başlatılamadı: " + ex.Message); NetStatus = "Could not open port " + port + ": " + ex.Message; return false; }
        }

        private Task<TcpTransport> _connectTask;
        private string _connectName;
        private System.Action<string> _connectResult;

        /// <summary>İstemci: host'a bağlanır (arka planda), Hello gönderir; Welcome gelince oturum kurulur (JoinedEvent → SessionReplaced). onResult(null) = bağlandı, aksi halde hata metni.</summary>
        public void JoinAsync(string address, string managerName, System.Action<string> onResult)
        {
            if (_connectTask != null) return;
            string host = address?.Trim() ?? ""; int port = NetProtocol.DefaultPort;
            int colon = host.LastIndexOf(':');
            if (colon > 0 && int.TryParse(host.Substring(colon + 1), out var pp)) { port = pp; host = host.Substring(0, colon); }
            if (string.IsNullOrEmpty(host)) { onResult?.Invoke("Enter the host's address"); return; }
            if (Session == null) Debug.Log("GameConfig: " + GameConfig.Load(Path.Combine(Application.streamingAssetsPath, GameConfig.FileName)));
            if (Session == null && DevLogs) GameLog.Start(GameLogPath, "SuperLig günlüğü — Unity (istemci)");
            _connectName = string.IsNullOrWhiteSpace(managerName) ? "Manager" : managerName.Trim();
            _connectResult = onResult; NetPort = port;
            NetStatus = $"Connecting to {host}:{port}…";
            var build = LocalBuild;
            _connectTask = Task.Run(() => { build?.Wait(120000); return TcpTransport.Connect(host, port, 6000); });   // önce bu kurulumun dosya listesi (parmak izi Hello'ya gider; ilk açılışta birkaç saniye)
            LastHostAddress = address; LastManagerName = _connectName;
        }

        private void FinishConnect()
        {
            var task = _connectTask; _connectTask = null;
            var cb = _connectResult; _connectResult = null;
            if (task.IsFaulted)
            {
                var msg = task.Exception?.GetBaseException().Message ?? "connection failed";
                NetStatus = "Could not connect: " + msg; Debug.LogWarning("[net] " + NetStatus);
                cb?.Invoke(NetStatus); return;
            }
            var t = task.Result;
            Client = new NetClient(t, _connectName, NetToken, LocalBuild);
            { var c = Client; Client.UpdateOffered += o => UpdatePrompt.Show(c, o); }   // host'un kurulumu farklı: güncelleme önerisi
            Client.Log += m => { Debug.Log("[net client] " + m); try { if (World != null) GameLog.Event(World.Calendar.Today, "ağ: " + m); } catch { } };   // yeniden eşitleme nedeni ve kopma oyun günlüğüne de
            Client.Refused += reason => { NetStatus = "Refused: " + reason; };
            Client.Disconnected += () => { NetStatus = "Connection to the host was lost"; HostLost = true; NetDisconnected?.Invoke(); };
            Client.Notice += t => NetNotice?.Invoke(t);
            Client.LobbyChanged += () => LobbyChanged?.Invoke();
            Client.JoinedEvent += OnClientJoined;
            Client.Applied += (seat, cmd) => { if (seat != LocalSeat) RemoteApplied?.Invoke(seat, cmd); };
            Net = NetMode.Client; Online = true;
            NetStatus = "Connected — joining…";
            cb?.Invoke(null);
        }

        /// <summary>Welcome geldi (ilk katılım ya da yeniden eşitleme): oturum host'un anlık görüntüsü, koltuk host'un verdiği.</summary>
        private void OnClientJoined()
        {
            var first = Session == null;
            HostLost = false;   // bağlantı geri geldi, oturum host'un anlık görüntüsü
            Session = Client.Session; Report = null;
            LocalSeat = Client.Seat;
            GameLog.TeamSeat = LocalSeat;   // takım günlüğü: istemci yalnız kendi kulübünü yazar (gün bu bilgisayarda da işlenir — kilit-adım)
            Session.SetupCompleted -= OnSetupCompleted; Session.SetupCompleted += OnSetupCompleted;
            NetStatus = $"Connected to the host — seat {LocalSeat + 1}";
            GameLog.Event(World.Calendar.Today, $"ağ: katıldı, koltuk {LocalSeat}, sıra {Client.Seq}");
            if (Session.SetupComplete) { IsGameReady = true; if (first) _gameReadyPending = true; }
            if (!first) SessionReplaced?.Invoke();
        }

        /// <summary>İSTEMCİ: host'a bağlantı KOPTU ve henüz geri gelmedi (Client.Disconnected → yeniden bağlanıp anlık görüntü gelene kadar). Bu sürede hiçbir komut işlenmez (Send reddeder — eski oturumda
        /// "paralel oyun" olmaz), maç ekranı bekler, kabuk kendiliğinden yeniden bağlanmayı dener (UIShell.OnNetDisconnected).</summary>
        public bool HostLost { get; private set; }
        /// <summary>İstemci: bağlantı koptu ya da TAKILDI (host NetStallSeconds'tan uzun süredir sessiz — NetClient.Stalled): maç ekranı bekler, bildirim gönderilmez.</summary>
        public bool HostStalled => HostLost || (Net == NetMode.Client && Client != null && Client.Stalled);
        /// <summary>Bağlanma denemesi sürüyor mu (TCP bağlanıyor ya da bağlandı, host'un anlık görüntüsü bekleniyor) — bu sırada yeni deneme başlatılmaz.</summary>
        public bool JoinPending => _connectTask != null || (Net == NetMode.Client && Client != null && Client.Connected && !Client.Joined && Client.RefuseReason == null);
        /// <summary>Host'un son ret nedeni (yeniden bağlanma denemesi reddedildiyse; yoksa null).</summary>
        public string JoinRefused => Client?.RefuseReason;
        /// <summary>MAÇTAYKEN KOPMUŞ, BEKLENEN KOLTUKLAR (her bilgisayarda aynı kural: lobideki bağlantı durumu + oturum): bağlı değil, GO TO MATCH demiş, bugünkü maçı bitmemiş ve yapay zekâya devredilmemiş.
        /// Herkesin maç ekranı bunları bekler (MatchPage.NetHold); devralmaya yalnız host karar verir (NetHost.TakeoverMissing).</summary>
        public List<int> MissingAtMatch()
        {
            var list = new List<int>(); if (!Networked || Session == null || World == null) return list;
            foreach (var l in Lobby())
            {
                if (l.Connected || l.Seat == LocalSeat || l.Seat < 0 || l.Seat >= Core.Model.World.HumanSeats || !Session.SeatOccupied[l.Seat] || !Session.MatchReady(l.Seat)) continue;
                var hc = World.GetHumanClub(l.Seat); var m = hc != null ? Session.MatchToday(hc.Id) : null;
                if (m != null && !m.Played && Session.MatchProgress(l.Seat, m.Key) != int.MaxValue && !Session.TakenOver(m.Key, hc.Id)) list.Add(l.Seat);
            }
            return list;
        }

        /// <summary>İstemci: kopan bağlantıyı aynı kimlikle (token) yeniler → host eski koltuğu verir, yeni anlık görüntü gelir.</summary>
        public void Reconnect(System.Action<string> onResult)
        {
            if (Net != NetMode.Client && !HostLost) { onResult?.Invoke("Not a client"); return; }   // başarısız denemeden sonra Net geçici olarak Local kalır: kopukken (HostLost) yeniden denenebilir
            if (UpdateDeclined) { onResult?.Invoke("You declined the host's update — quit and join again to update"); return; }   // host her denemede yeniden sorardı
            try { Client?.Dispose(); } catch { }
            Client = null;
            string addr = LastHostAddress; string name = LastManagerName;
            Net = NetMode.Local;   // JoinAsync yeniden kurar
            _connectTask = null;
            JoinAsync(addr, name, onResult);
        }

        public void StopNetwork()
        {
            try { Host?.Dispose(); } catch { }
            try { Client?.Dispose(); } catch { }
            Host = null; Client = null; Net = NetMode.Local; NetStatus = ""; HostLost = false;
            GameLog.TeamSeat = -1;   // takım günlüğü: tek bilgisayarda bütün insan kulüpleri
        }

        /// <summary>Lobi satırları (host: kendi listesi; istemci: host'un gönderdiği).</summary>
        public List<NetProtocol.LobbySeat> Lobby()
        {
            if (Net == NetMode.Host) return Host.Lobby();
            if (Net == NetMode.Client && Client != null) return Client.Lobby;
            return new List<NetProtocol.LobbySeat>();
        }

        private bool _gameReadyPending;
        private void OnSetupCompleted() { IsGameReady = true; _gameReadyPending = true; }

        public GameSession Session { get; private set; }
        public World World => Session?.World;
        public WorldBuilder.BuildReport Report { get; private set; }
        public Club MyClub => World?.GetHumanClub(LocalSeat);
        /// <summary>Dünya kuruldu ve oyun başı kurulum (kimlik + bütçe) uygulandı → kabuk açılabilir.</summary>
        public bool IsGameReady { get; private set; }

        /// <summary>Dünya arka planda kuruldu (kurulum henüz uygulanmamış olabilir).</summary>
        public event System.Action WorldReady;
        /// <summary>Kurulum da uygulandı; kabuk bunu bekler.</summary>
        public event System.Action GameReady;

        /// <summary>Sahne yüklenmeden önce: oyunun kültürü (ondalık nokta, İngilizce tarih — bölge ayarından bağımsız; GameConfig.ApplyCulture).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void InitCulture() => GameConfig.ApplyCulture();

        private void Awake()
        {
            GameConfig.ApplyCulture();   // ana iş parçacığı (SubsystemRegistration'dan sonra Unity değiştirirse diye bir kez daha)
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true;   // ağ: pencere arkadayken de Ping / Pong sürsün — yoksa alt-tab yapan menajer NetTimeoutSeconds sonra kopmuş sayılır, maçını yapay zekâ devralırdı
            StartUnityLogMirror();   // Unity'nin Player.log'u (AppData\LocalLow) Belgeler\SuperLig\Player.log'a da yazılır — istisnalar dâhil; arkadaşlardan tek klasör istenir
            Debug.Log("Data folder: " + DataDir);
            if (!DevLogs) PurgeDevLogs();   // build: önceki sürümlerden kalan düz metin günlükler ve maç kayıtları silinir (karar; maç kaydı anahtarı olan bilgisayarda maç kayıtları durur)
            MigrateOldSaves();
            BackupMissing();   // yedeği olmayan (ya da yedeğinden yeni) kayıtların yedeği alınır
            bool win = Application.platform == RuntimePlatform.WindowsPlayer, mac = Application.platform == RuntimePlatform.OSXPlayer;
            if (NetUpdate.Enabled && !Application.isEditor && (win || mac) && LocalBuild == null)   // güncelleme (askıdayken — NetUpdate.Enabled false — liste çıkarılmaz): oyunun dosya listesi (arka planda) — Windows exe'nin klasörü, Mac .app paketi (dataPath = SuperLig.app/Contents)
            {
                try { LocalBuild = new NetUpdate.Source(Directory.GetParent(Application.dataPath).FullName, Path.Combine(Application.persistentDataPath, "update-manifest.cache"), mac ? NetUpdate.PlatformMac : NetUpdate.PlatformWindows); }
                catch (System.Exception ex) { Debug.LogWarning("Update manifest unavailable: " + ex.Message); }
                if (mac && Application.dataPath.Contains("/AppTranslocation/"))   // indirilmiş, yeri değiştirilmemiş uygulamayı macOS salt okunur geçici bir kopyadan çalıştırır: oraya yazılamaz
                    UpdateBlocked = "macOS is running this copy of SuperLig from a temporary place, so it cannot update itself. Move SuperLig to the Applications folder, open it from there and join again.";
            }
        }

        /// <summary>GÜNCELLEMEYİ BİTİR (UpdatePrompt; dosyalar indi ve doğrulandı): kurulum klasörüne komut dosyasını yazar (Windows NetUpdate.Script · Mac NetUpdate.MacScript — bu süreç kapanınca
        /// _update'teki dosyaları yerine koyar, oyunu yeniden açar, kendini siler), onu başlatır (Windows ayrı pencerede, Mac /bin/sh ile arka planda) ve oyunu kapatır. Başarısızsa hata metni döner (oyun açık kalır).</summary>
        public string RunUpdateAndQuit()
        {
            var src = LocalBuild; if (src == null) return "This copy of the game cannot update itself.";
            try
            {
                int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
                if (src.Platform == NetUpdate.PlatformMac)
                {
                    string script = Path.Combine(src.Root, NetUpdate.MacScriptName);
                    File.WriteAllText(script, NetUpdate.MacScript(pid), new System.Text.UTF8Encoding(false));
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = "/bin/sh", Arguments = "\"" + script + "\"", WorkingDirectory = src.Root, UseShellExecute = false });
                }
                else
                {
                    string script = Path.Combine(src.Root, NetUpdate.ScriptName);
                    File.WriteAllText(script, NetUpdate.Script(pid, ExeName()), new System.Text.UTF8Encoding(false));
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = script, WorkingDirectory = src.Root, UseShellExecute = true });
                }
            }
            catch (System.Exception ex) { return "Could not start the update: " + ex.Message; }
            Debug.Log("[net] güncelleme: oyun kapanıyor, dosyalar yerine konacak");
            StopNetwork();
            Application.Quit();
            return null;
        }

        /// <summary>Oyunun exe adı (komut dosyası yeniden açar): sürecin kendi dosyası, olmazsa "&lt;Data klasörü adı − _Data&gt;.exe".</summary>
        private static string ExeName()
        {
            try { var f = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName; if (!string.IsNullOrEmpty(f)) return Path.GetFileName(f); } catch { }
            var data = new DirectoryInfo(Application.dataPath).Name;
            return (data.EndsWith("_Data") ? data.Substring(0, data.Length - 5) : "SuperLig") + ".exe";
        }

        private void Start()
        {
            // Kurulum ekranları açıksa dünya, oyuncu sayısı seçilince kurulur (SetupFlow → BuildWorldAsync); atlanıyorsa hemen varsayılanlarla
            if (skipSetup) { BuildWorldAsync(devHumanCount, false, new List<string>()); WorldReady += ApplyDefaultSetup; }   // geliştirme kısayolu: yalnız zorunlu ligler + kupa kulüpleri (en hızlı kurulum)
        }

        private void OnApplicationQuit() { StopNetwork(); GameLog.Close(); }
        private void OnDestroy() { if (Instance == this) { StopNetwork(); GameLog.Close(); } }

        /// <summary>Dünya arka planda kuruluyor mu (açılış ekranı bu sırada oynar).</summary>
        public bool IsBuilding => _buildTask != null && !_buildTask.IsCompleted;
        /// <summary>Dünya kurulamadıysa hatanın kısa metni (null: hata yok): kurulum ekranı "PREPARING THE WORLD…" yazısında sonsuza dek beklemez, bunu gösterir (ayrıntı Player.log'da).</summary>
        public string BuildError { get; private set; }
        private Task<(World world, WorldBuilder.BuildReport report)> _buildTask;
        private WorldSettings _pendingSettings;
        private long _buildMs;

        /// <summary>
        /// Dünyayı arka plan iş parçacığında kurar (CSV okuma + kurulum; süre seçilen lig sayısıyla artar — kimlik ve bütçe ekranları bu sırada doldurulur).
        /// Çekirdek saf C# — Unity API'si kullanmaz; Unity'ye dokunan işler (yol, günlük yolu, olaylar) ana iş parçacığında.
        /// </summary>
        /// <summary>Çevrimiçi oyun mu (birden çok menajer) — yeni oyunda seçilir, kayıt başlığına yazılır.</summary>
        public bool Online { get; private set; }
        /// <summary>Yüklenen ya da son kaydedilen dosyanın adı (SAVE penceresinde varsayılan).</summary>
        public string CurrentSaveName { get; private set; }

        /// <summary>Lig kataloğu (StreamingAssets/FM27_Ligler.csv): kurulumdaki lig seçimi ekranının listesi. Dosya yoksa boş liste.</summary>
        public List<LeagueInfo> LoadLeagueCatalog()
        {
            string path = Path.Combine(Application.streamingAssetsPath, LeagueCatalog.FileName);
            if (!File.Exists(path)) { Debug.LogError($"Lig kataloğu bulunamadı: {path}"); return new List<LeagueInfo>(); }
            return LeagueCatalog.Load(CsvReader.ReadFile(path));
        }

        /// <param name="leagues">Kurulumda seçilen ligler (lig anahtarları). Zorunlu ligler ve kupa kulüpleri seçimden bağımsız yüklenir; null: oyun dosyasının bütün ligleri.</param>
        /// <param name="codeSeed">Oyun kodunun tohumu (Core.Data.GameCode; kurulum ekranı verir): 0'dan büyükse dünya bu tohumla kurulur — aynı kod, aynı dünya. 0: Inspector'daki seed, o da 0 ise yeni tohum.</param>
        public void BuildWorldAsync(int humanCount, bool online = false, List<string> leagues = null, int codeSeed = 0)
        {
            if (_buildTask != null || Session != null) return;
            Online = online; BuildError = null;
            // Oyun ayarları (başlangıç bütçesi, slider sınırları…): StreamingAssets/GameConfig.json — yoksa varsayılanlarla yazılır
            Debug.Log("GameConfig: " + GameConfig.Load(Path.Combine(Application.streamingAssetsPath, GameConfig.FileName)) + " → " + GameConfig.Current);
            // Oyuncu verisi: StreamingAssets/FM27_Oyun.dat (FM27 verisinden; paketli — sıkıştırılmış ve şifreli, CsvReader.ReadFile açar; konsolun oyun-verisi komutu üretir)
            string path = Path.Combine(Application.streamingAssetsPath, PlayerCsvLoader.GameFileName);
            if (!File.Exists(path))
            {
                Debug.LogError($"CSV bulunamadı: {path}");
                return;
            }
            int useSeed = codeSeed > 0 ? codeSeed : seed != 0 ? seed : GameCode.NewSeed();
            // Günlük: editörde proje kökü, build'de Belgeler\SuperLig → SuperLig.log (her Play'de sıfırlanır)
            string logPath = GameLogPath;
            if (DevLogs) Debug.Log("Günlük: " + logPath);
            _pendingSettings = new WorldSettings { Seed = useSeed, HumanCount = humanCount, SelectedLeagues = leagues };
            bool keepLog = DevLogs && !PrepMode;   // oyun günlüğü yalnız Unity Editor'de (DevLogs); offline hazırlıkta orada da tutulmaz
            var settings = _pendingSettings;
            var catalog = LoadLeagueCatalog();   // arka plan liglerinin biçimi ve adları (ana iş parçacığında okunur: streamingAssetsPath)
            string staffPath = Path.Combine(Application.streamingAssetsPath, StaffCsvLoader.FileName);   // personel dosyasının yolu da ana iş parçacığında
            string u18Path = Path.Combine(Application.streamingAssetsPath, PlayerCsvLoader.AcademyFileName);   // U18 listesi (yıllık genç girişi)
            string clubPath = Path.Combine(Application.streamingAssetsPath, ClubCsvLoader.FileName);   // kulüp dosyası (FM27'nin itibarı ve stad kapasitesi)
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _buildTask = Task.Run(() =>
            {
                if (keepLog) GameLog.Start(logPath, "SuperLig günlüğü — Unity");
                var world = WorldBuilder.Build(CsvReader.ReadFile(path), settings, out var report, catalog);
                // Kulüp dosyası: StreamingAssets/FM27_Kulupler.dat — kulübün FM27'deki itibarı (Club.Reputation) ve stad kapasitesi (gerçek stad tablosunda olmayan kulübün stadı).
                // Dosya yoksa itibar yerine kadro gücü kullanılır, stadlar tablodan ya da kadro değerinden gelir.
                ClubCsvLoader.Report clubRep = ClubCsvLoader.LoadInto(world, clubPath);
                GameLog.Line(clubRep.Rows > 0 ? $"Kulüp verisi: {clubRep} ({clubPath})" : $"Kulüp dosyası yok ({clubPath}) — itibar yerine kadro gücü; stadlar tablodan ya da kadro değerinden");
                // Personel: StreamingAssets/FM27_Personel.dat (oyuncu dosyasının yanında) — FM27'nin gerçek teknik ekipleri ve scoutları; herkes kulübüne bağlanır (Sim.StaffPool.Attach).
                // Dosya yoksa personel sistemi devre dışıdır: draft'ta personel adımı atlanır, etkiler nötr.
                int staffN = StaffCsvLoader.LoadInto(world, staffPath);
                int staffAtClubs = 0; foreach (var sx in world.Staff) if (sx.ClubId != null) staffAtClubs++;
                GameLog.Line(staffN > 0 ? $"Personel: {staffN} kişi ({staffPath}); kulüplerde {staffAtClubs}, havuzda {staffN - staffAtClubs}" : $"Personel dosyası yok ({staffPath}) — personel sistemi devre dışı");
                // U18 listesi: StreamingAssets/FM27_U18.dat — gençler dünyaya girmez, giriş yıllarıyla bekler (World.Academy); her 1 Temmuz'da sırası gelen kuşak girer. Dosya yoksa genç girişi olmaz.
                int u18N = PlayerCsvLoader.LoadAcademyInto(world, u18Path);
                string u18Years = ""; foreach (int uy in world.AcademyYears) u18Years += (u18Years.Length > 0 ? " · " : "") + uy + ": " + world.AcademyOf(uy).Count;
                GameLog.Line(u18N > 0 ? $"U18 listesi: {u18N} genç ({u18Path}); giriş yılına göre {u18Years}" : $"U18 dosyası yok ({u18Path}) — yıllık genç girişi olmaz");
                _buildMs = sw.ElapsedMilliseconds;
                return (world, report);
            });
        }

        // ---------- EKRAN KORUMASI (karar: her çözünürlükte aynı sayfa) ----------
        // Oyun tam ekran penceresinde (FullScreenWindow) ve her zaman TASARIM ORANINDA (DesignWidth : DesignHeight ≈ 16:9) çizilir. Çizim çözünürlüğü = ekrana sığan en büyük tasarım oranlı boy
        // (3840×2160 → aynısı · 2560×1600 → 2560×1440 · 3600×2262 → 3600×2025 · 3440×1440 → 2560×1440); oranı farklı ekranda Unity kenarlara siyah bant koyar, görüntü esnemez.
        // Böylece mantıksal görüş alanı her ekranda tam DesignWidth × DesignHeight'tır: sayfalar hiçbir ekranda farklı yerleşmez. Durum her karede denetlenir: pencere kipine düşülmüşse (Alt+Enter),
        // çözünürlük ya da ekran değişmişse (uyku, ikinci monitör, hatırlanan eski çözünürlük) kendiliğinden düzeltilir — saniyede en çok bir kez; beş denemede olmuyorsa o ekranda bırakılır
        // (ölçek yine sığdırır: EffectiveUiScale). Editörde, toplu kipte ve uiScale elle verilmişken dokunulmaz.
        private float _screenNext; private int _screenTries, _screenStuckW, _screenStuckH;
        /// <summary>Ekrana sığan en büyük tasarım oranlı çözünürlük (w × h) ve ekranın kendi boyu (dw × dh).</summary>
        public static (int w, int h, int dw, int dh) TargetResolution()
        {
            var di = Screen.mainWindowDisplayInfo; int dw = di.width, dh = di.height;
            if (dw <= 0 || dh <= 0) { var cr = Screen.currentResolution; dw = cr.width; dh = cr.height; }
            int w = dw, h = Mathf.RoundToInt(dw * DesignHeight / DesignWidth);
            if (h > dh) { h = dh; w = Mathf.RoundToInt(dh * DesignWidth / DesignHeight); }
            return (w, h, dw, dh);
        }
        private void GuardScreen()
        {
            if (Application.isEditor || Application.isBatchMode || uiScale > 0.05f || Time.unscaledTime < _screenNext) return;
            var (w, h, dw, dh) = TargetResolution(); if (w < 320 || h < 180) return;
            bool ok = Screen.fullScreenMode == FullScreenMode.FullScreenWindow && Mathf.Abs(Screen.width - w) <= 2 && Mathf.Abs(Screen.height - h) <= 2;
            if (ok) { _screenTries = 0; _screenStuckW = 0; _screenStuckH = 0; return; }
            if (_screenStuckW == dw && _screenStuckH == dh) return;   // bu ekranda düzeltilemedi: yeniden denenmez (ekran değişirse yeniden başlar)
            if (_screenTries >= 5)
            {
                _screenStuckW = dw; _screenStuckH = dh; _screenTries = 0;
                Debug.LogWarning($"Screen: could not set {w}x{h} (FullScreenWindow) — staying at {Screen.width}x{Screen.height} ({Screen.fullScreenMode}), display {dw}x{dh}");
                return;
            }
            _screenTries++; _screenNext = Time.unscaledTime + 1f;
            Debug.Log($"Screen: {Screen.width}x{Screen.height} ({Screen.fullScreenMode}) → {w}x{h} (FullScreenWindow), display {dw}x{dh}");
            Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
        }

        private void Update()
        {
            GuardScreen();
            // Ağ: olaylar ana iş parçacığında (komut uygulama, lobi, kopma)
            Host?.Poll();
            Client?.Poll();
            // Gün sonu maçları arka planda oynanır (ekran donmaz): oturum ertelenmiş kipte çalışır, biten gün sonu her kare burada işlenir ve gün ilerler (DayAdvanced)
            if (Session != null) { Session.DeferDayEnd = true; Session.PumpDayEnd(); }
            if (_connectTask != null && _connectTask.IsCompleted) FinishConnect();
            if (_gameReadyPending) { _gameReadyPending = false; GameReady?.Invoke(); }
            if (_buildTask == null || !_buildTask.IsCompleted) return;
            var task = _buildTask; _buildTask = null;
            if (task.IsFaulted)
            {
                Debug.LogError("Dünya kurulamadı: " + task.Exception?.GetBaseException());
                BuildError = task.Exception?.GetBaseException()?.Message ?? "unknown error";
                return;
            }
            var (world, report) = task.Result;
            Report = report;
            world.Reseed();   // maç tuzu: yeni oyunda rastgele
            Session = new GameSession(world, occupiedSeats: world.HumanCount) { Online = Online, SetupReport = string.Join("\n", report.Log) };
            Session.SetupCompleted += OnSetupCompleted;
            Debug.Log($"SuperLig dünyası kuruldu ({_buildMs} ms; {world.HumanCount} menajer)\n" + string.Join("\n", report.Log));
            WorldReady?.Invoke();
        }

        /// <summary>
        /// Oyun başı kurulumu komut olarak uygular: her verilen koltuk için kimlik + bütçe + "kurulum tamam". Yerel/sıcak koltukta tüm koltuklar buradan gelir;
        /// host'ta yalnızca koltuk 0 (diğerleri kendi makinelerinden gönderir), istemcide yalnızca kendi koltuğu (host'a gider). Bütün koltuklar tamamlayınca
        /// çekirdek (GameSession.FinishSetup) karşılama mesajlarını atar, draft'ı açar ve SetupCompleted → GameReady.
        /// </summary>
        /// <summary>Ağlı kurulum: kimlik (ad, kulüp, renkler) lobiye geçerken hemen gider ki lobi kulüp adlarını göstersin; bütçe ve "tamam" herkes bağlanınca (FinishSetup).</summary>
        public CommandResult SendIdentity(SetupFlow.SeatSetup seat)
        {
            if (Session == null || seat == null) return CommandResult.Fail("The world is not ready yet.");
            var r = Send(new SetupClubCommand
            {
                ManagerName = seat.ManagerName, ClubName = seat.ClubName, ShortName = seat.ShortName,
                PrimaryColor = seat.PrimaryColor, SecondaryColor = seat.SecondaryColor, StadiumName = seat.StadiumName, BadgeId = seat.BadgeId ?? ""
            }, LocalSeat);
            if (!r.Ok) Debug.LogWarning("Kimlik reddedildi: " + r.Message);
            return r;
        }

        public void FinishSetup(SetupFlow.SetupData data)
        {
            if (Session == null) { Debug.LogError("FinishSetup: dünya hazır değil"); return; }
            if (data == null || data.Seats == null || data.Seats.Length == 0) return;
            void Apply(int s, SetupFlow.SeatSetup seat)
            {
                if (seat == null || !Session.SeatOccupied[s]) return;
                var r1 = Send(new SetupClubCommand
                {
                    ManagerName = seat.ManagerName, ClubName = seat.ClubName, ShortName = seat.ShortName,
                    PrimaryColor = seat.PrimaryColor, SecondaryColor = seat.SecondaryColor, StadiumName = seat.StadiumName, BadgeId = seat.BadgeId ?? ""
                }, s);
                if (!r1.Ok) Debug.LogWarning("Kimlik reddedildi: " + r1.Message);
                var b = seat.Budget ?? ClubBudget.Default();
                var r2 = Send(new SetBudgetCommand { Staff = b.Staff }, s);   // iki bütçe: personel bütçesi; transfer bütçesi toplamdan kalanıdır
                if (!r2.Ok) Debug.LogWarning("Bütçe reddedildi: " + r2.Message);
                var r3 = Send(new SetupDoneCommand(), s);
                if (!r3.Ok) Debug.LogWarning("Kurulum tamam reddedildi: " + r3.Message);
            }
            if (Networked)
            {
                // Host: kendi koltuğu (0) listenin başında; istemci: listede tek kayıt var, koltuğu host'un verdiği
                Apply(LocalSeat, data.Seats.Length > LocalSeat ? data.Seats[LocalSeat] : data.Seats[0]);
                return;
            }
            for (int s = 0; s < Core.Model.World.HumanSeats && s < data.Seats.Length; s++) Apply(s, data.Seats[s]);
            LocalSeat = 0;
            if (PrepMode) LoadPrep();   // draft açıldı: bu kodla daha önce hazırlanan liste geri gelir
        }

        /// <summary>skipSetup: koltuklar varsayılan ad/renk/bütçeyle (Manager n / Team n).</summary>
        private void ApplyDefaultSetup()
        {
            var seats = new SetupFlow.SeatSetup[World.HumanCount];
            for (int s = 0; s < seats.Length; s++)
                seats[s] = new SetupFlow.SeatSetup
                {
                    ManagerName = $"Manager {s + 1}", ClubName = $"Team {s + 1}", ShortName = $"TM{s + 1}",
                    PrimaryColor = SetupFlow.Palette[s * 3 % SetupFlow.Palette.Length].hex, SecondaryColor = "#FFFFFF",
                    StadiumName = $"Team {s + 1} Arena", Budget = ClubBudget.Default()
                };
            FinishSetup(new SetupFlow.SetupData { Count = seats.Length, Seats = seats });
        }

        // ---------- Kullanıcı veri klasörü: Belgeler\SuperLig ----------
        /// <summary>Oyunun kullanıcı verisi klasörü — her PC'de aynı, gizli olmayan yer: Belgeler\SuperLig (Windows: C:\Users\&lt;kullanıcı&gt;\Documents\SuperLig).
        /// Altında Saves\ (kayıtlar), Prep\ (offline draft hazırlıkları) ve build'de Player.log (Unity günlüğünün aynası); test eden arkadaş bu klasörü olduğu gibi gönderir.
        /// Oyun günlüğü (SuperLig.log) yalnız Unity Editor'de tutulur (DevLogs); maç kayıtları (MatchLogs\) Editor'de ve build'de maç kaydı anahtarı olan bilgisayarda (MatchLogs).
        /// Belgeler klasörü yoksa ya da yazılamıyorsa Unity'nin persistentDataPath'i (AppData\LocalLow\&lt;şirket&gt;\&lt;oyun&gt;) kullanılır.</summary>
        public static string DataDir { get { if (s_dataDir == null) s_dataDir = ResolveDataDir(); return s_dataDir; } }

        // ---------- Unity günlüğünün aynası: Belgeler\SuperLig\Player.log (her açılışta sıfırlanır; bir önceki Player-prev.log olarak saklanır) ----------
        private static StreamWriter s_unityLog; private static readonly object s_unityLogLock = new object();
        private void StartUnityLogMirror()
        {
            if (Application.isEditor) return;
            try
            {
                string path = Path.Combine(DataDir, "Player.log"), prev = Path.Combine(DataDir, "Player-prev.log");
                if (File.Exists(path)) { if (File.Exists(prev)) File.Delete(prev); File.Move(path, prev); }
                s_unityLog = new StreamWriter(path, false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
                s_unityLog.WriteLine($"SuperLig {NetProtocol.GameVersion} (protocol {NetProtocol.Version}) — Unity {Application.unityVersion} — {System.DateTime.Now:dd.MM.yyyy HH:mm:ss} — {SystemInfo.operatingSystem}, {Screen.width}x{Screen.height}");
                { float k = EffectiveUiScale; s_unityLog.WriteLine($"Screen {Screen.width}x{Screen.height} ({Screen.fullScreenMode}), display {Screen.currentResolution.width}x{Screen.currentResolution.height}, dpi {Screen.dpi:0} — UI scale {k:0.000}, logical {Screen.width / k:0}x{Screen.height / k:0} (design {DesignWidth:0}x{DesignHeight:0})"); }   // ekran sorunlarında ilk bakılan satır
                Application.logMessageReceivedThreaded += (msg, stack, type) =>
                {
                    lock (s_unityLogLock)
                    {
                        if (s_unityLog == null) return;
                        s_unityLog.WriteLine($"[{System.DateTime.Now:HH:mm:ss}] {type}: {msg}");
                        if ((type == LogType.Exception || type == LogType.Error) && !string.IsNullOrEmpty(stack)) s_unityLog.WriteLine(stack);
                    }
                };
                Application.quitting += () => { lock (s_unityLogLock) { s_unityLog?.Dispose(); s_unityLog = null; } };
            }
            catch (System.Exception ex) { Debug.LogWarning("Player.log aynası açılamadı: " + ex.Message); }
        }
        private static string s_dataDir;
        private static string ResolveDataDir()
        {
            try
            {
                string docs = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
                // Mac'te Mono MyDocuments'ı ev klasörü verir (/Users/ad) → /Users/ad/Documents varsa oraya (Belgeler ile aynı yer)
                if (Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor) { string mdocs = Path.Combine(docs ?? "", "Documents"); if (Directory.Exists(mdocs)) docs = mdocs; }
                if (!string.IsNullOrEmpty(docs) && Directory.Exists(docs))
                {
                    string dir = Path.Combine(docs, "SuperLig"); Directory.CreateDirectory(dir);
                    string probe = Path.Combine(dir, ".write-test"); File.WriteAllText(probe, "ok"); File.Delete(probe);   // yazılabiliyor mu
                    return dir;
                }
            }
            catch (System.Exception ex) { Debug.LogWarning("Documents\\SuperLig unavailable, using persistentDataPath: " + ex.Message); }
            return Application.persistentDataPath;
        }
        /// <summary>GELİŞTİRİCİ GÜNLÜKLERİ — karar: oyun günlüğü (SuperLig.log ve yanındaki takım / aşinalık / yapay zekâ günlükleri — Core.Data.GameLog) ile maç kaydı (MatchLogs — MatchPage.LogOpen)
        /// oyunun iç verisini DÜZ METİN yazar: oyuncuların gerçek OVR'ı ve değeri, draft'ın bant listeleri, yapay zekânın ve rakip menajerin kararları. Bu dosyalar yalnız Unity Editor'de tutulur;
        /// build'de yazılmaz (host dâhil) — menajer veritabanını ve rakibinin hamlelerini dosyadan okuyamaz; tek ayrıcalık maç kaydı anahtarıdır (MatchLogs). Build'de sorun izi Player.log'dur (Unity günlüğünün aynası:
        /// ağ olayları, reddedilen komutlar, istisnalar; gizli veri taşımaz).</summary>
        public static readonly bool DevLogs =
#if UNITY_EDITOR
            true;
#else
            false;
#endif

        /// <summary>MAÇ KAYDI ANAHTARI — karar: maç kaydı (MatchLogs\ — MatchPage.LogOpen) build'de yalnız kullanıcı verisi klasöründe (Belgeler\SuperLig) adı "matchlogs" ile başlayan bir dosyanın
        /// bulunduğu bilgisayarda yazılır (matchlogs.txt; içeriği önemsiz). Dosyayı geliştirici kendi bilgisayarına elle koyar: oyun onu oluşturmaz, arayüzde anılmaz; dosyası olmayan bilgisayar host olsa da
        /// kayıt tutmaz. Unity Editor'de anahtar aranmaz, kayıt hep açıktır. Oyun günlüğü ve yanındaki günlükler anahtardan etkilenmez (yalnız Editor — DevLogs). Her bakışta klasör yeniden okunur
        /// (dosya oyun açıkken konursa sıradaki maçta geçerlidir). Kayıtla birlikte aynı adla bir durum kopyası da yazılır (.slsave — oyun durumu kayıt biçiminde; maçın yeniden oynatılması için,
        /// MatchPage.LogOpen): o da yalnız bu bilgisayarlarda.</summary>
        public const string MatchLogKey = "matchlogs";
        public static bool MatchLogs
        {
            get
            {
                if (DevLogs) return true;
                try { string dir = DataDir; return Directory.Exists(dir) && Directory.GetFiles(dir, MatchLogKey + "*").Length > 0; }
                catch (System.Exception) { return false; }
            }
        }

        /// <summary>Maç kayıtları (MatchPage akış kaydı ve durum kopyası; Unity Editor'de ve maç kaydı anahtarı olan bilgisayarda yazılır — MatchLogs): DataDir\MatchLogs.</summary>
        public static string MatchLogsDir => Path.Combine(DataDir, "MatchLogs");
        /// <summary>Oyun günlüğü: editörde proje kökü (SuperLig.log), build'de DataDir\SuperLig.log (exe'nin yanı yazılamayabilir; test eden tek klasörü gönderir). Her Play'de sıfırlanır.</summary>
        public static string GameLogPath => Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SuperLig.log")) : Path.Combine(DataDir, "SuperLig.log");

        /// <summary>ESKİ GELİŞTİRİCİ GÜNLÜKLERİNİ SİLER — karar (yalnız build'de, her açılışta): kullanıcı verisi klasöründe önceki sürümlerden kalan oyun günlükleri (SuperLig.log ve
        /// SuperLig-*.log: önceki günlük, takım, yapay zekâ ve aşinalık günlükleri) ile maç kayıtları (MatchLogs\*.txt ve yanlarındaki durum kopyaları *.slsave; boşalan klasörle birlikte) silinir — bu dosyalar oyunun iç verisini
        /// düz metin taşır (DevLogs). Maç kaydı anahtarı olan bilgisayarda (MatchLogs) maç kayıtlarına dokunulmaz, yalnız oyun günlükleri silinir. Yalnız klasörün kendi düzeyindeki bu adlara bakılır: kayıtlara (Saves, Backups), hazırlık dosyalarına (Prep), anahtar dosyasına ve Player.log'a dokunulmaz.
        /// Silinemeyen dosya atlanır; silinen dosya sayısı Player.log'a yazılır.</summary>
        private static void PurgeDevLogs()
        {
            int n = 0;
            try
            {
                string dir = DataDir;
                if (!Directory.Exists(dir)) return;
                var files = new List<string>();
                files.AddRange(Directory.GetFiles(dir, "SuperLig.log")); files.AddRange(Directory.GetFiles(dir, "SuperLig-*.log"));
                string ml = MatchLogsDir; bool hasMl = !MatchLogs && Directory.Exists(ml);   // maç kaydı anahtarı olan bilgisayarda maç kayıtları durur
                if (hasMl) { files.AddRange(Directory.GetFiles(ml, "*.txt")); files.AddRange(Directory.GetFiles(ml, "*.slsave")); }
                foreach (var f in files) { try { File.Delete(f); n++; } catch (System.Exception) { } }
                if (hasMl && Directory.GetFileSystemEntries(ml).Length == 0) { try { Directory.Delete(ml); } catch (System.Exception) { } }
            }
            catch (System.Exception ex) { Debug.LogWarning("Eski günlükler silinemedi: " + ex.Message); }
            if (n > 0) Debug.Log($"Old log files removed: {n}");
        }

        /// <summary>Eski kayıt yeri (AppData\LocalLow\&lt;şirket&gt;\&lt;oyun&gt;\saves) → Belgeler\SuperLig\Saves: yeni klasörde olmayan dosyalar bir kez kopyalanır (eskiler silinmez).</summary>
        private void MigrateOldSaves()
        {
            try
            {
                string old = Path.Combine(Application.persistentDataPath, "saves");
                if (!Directory.Exists(old) || string.Equals(Path.GetFullPath(old).TrimEnd('\\', '/'), Path.GetFullPath(SavesDir).TrimEnd('\\', '/'), System.StringComparison.OrdinalIgnoreCase)) return;
                int n = 0;
                foreach (var f in Directory.GetFiles(old, "*" + SaveGame.Extension))
                {
                    string dst = Path.Combine(SavesDir, Path.GetFileName(f));
                    if (File.Exists(dst)) continue;
                    Directory.CreateDirectory(SavesDir); File.Copy(f, dst); n++;
                }
                if (n > 0) Debug.Log($"Saves migrated: {n} file(s) {old} → {SavesDir}");
            }
            catch (System.Exception ex) { Debug.LogWarning("Save migration failed: " + ex.Message); }
        }

        // ---------- Kaydet / yükle: adlı dosyalar (ağ gelince yalnızca host) ----------
        /// <summary>Kayıt klasörü: DataDir\Saves\&lt;ad&gt;.slsave (Windows: C:\Users\&lt;kullanıcı&gt;\Documents\SuperLig\Saves).</summary>
        public string SavesDir => Path.Combine(DataDir, "Saves");
        /// <summary>Yedekler (karar — yanlışlıkla silinen kayıt geri gelmiyordu): DataDir\Backups\&lt;ad&gt;.slsave (Windows: Belgeler\SuperLig\Backups). Her kayıtta kaydın kopyası buraya yazılır (aynı adın
        /// yedeği güncellenir); oyun içi DELETE yedeğe dokunmaz; yedekler LOAD listesinde görünmez (klasörün yolu listenin altında yazar — yedek gerekirse dosya Saves'e elle kopyalanır). Açılışta yedeği olmayan ya da yedeğinden yeni kayıtların yedeği alınır.
        /// ÖNCEKİ SÜRÜM (karar — SAVE artık sormadan üstüne yazar, yedek de aynı anda yeni kayıtla güncellenir: üstüne yazılan kayıt geri gelmiyordu): var olan bir kaydın üstüne yazılmadan önce o dosya
        /// Backups\&lt;ad&gt;.prev.slsave olarak kopyalanır (kayıt adı başına bir önceki sürüm; her üstüne yazmada yenilenir; elle kayıtta da otomatik kayıtta da).</summary>
        public string BackupsDir => Path.Combine(DataDir, "Backups");
        public const string PrevSuffix = ".prev";
        private void KeepPrevious(string path)
        {
            try
            {
                if (!File.Exists(path)) return;   // yeni ad: üstüne yazılan bir şey yok
                Directory.CreateDirectory(BackupsDir);
                File.Copy(path, Path.Combine(BackupsDir, Path.GetFileNameWithoutExtension(path) + PrevSuffix + SaveGame.Extension), true);
            }
            catch (System.Exception ex) { Debug.LogWarning("Previous-version backup failed: " + ex.Message); }
        }
        private void BackupSave(string path)
        {
            try { Directory.CreateDirectory(BackupsDir); File.Copy(path, Path.Combine(BackupsDir, Path.GetFileName(path)), true); }
            catch (System.Exception ex) { Debug.LogWarning("Backup failed: " + ex.Message); }
        }
        private void BackupMissing()
        {
            try
            {
                if (!Directory.Exists(SavesDir)) return;
                int n = 0;
                foreach (var f in Directory.GetFiles(SavesDir, "*" + SaveGame.Extension))
                {
                    string dst = Path.Combine(BackupsDir, Path.GetFileName(f));
                    if (File.Exists(dst) && File.GetLastWriteTimeUtc(dst) >= File.GetLastWriteTimeUtc(f)) continue;
                    Directory.CreateDirectory(BackupsDir); File.Copy(f, dst, true); n++;
                }
                if (n > 0) Debug.Log($"Backups: {n} save(s) copied to {BackupsDir}");
            }
            catch (System.Exception ex) { Debug.LogWarning("Backup sync failed: " + ex.Message); }
        }
        public string SavePathFor(string name) => Path.Combine(SavesDir, SaveBrowser.Sanitize(name) + SaveGame.Extension);
        public List<SaveBrowser.Entry> ListSaves() => SaveBrowser.List();
        public bool HasSave => ListSaves().Count > 0;
        /// <summary>Otomatik kaydın dosya adı: mevcut kayıt (yüklenen ya da son kaydedilen) — hiç kaydedilmemiş oyunda "Kulüp – tarih", o adda başka bir kayıt varsa "(2)", "(3)" … eklenir
        /// (sormadan yazıldığından başka bir oyunun kaydının üstüne gelmez); ilk otomatik kayıttan sonra mevcut kayıt odur.</summary>
        public string AutosaveName()
        {
            if (!string.IsNullOrEmpty(CurrentSaveName)) return CurrentSaveName;
            string baseName = DefaultSaveName(), name = baseName;
            for (int i = 2; File.Exists(SavePathFor(name)) && i < 100; i++) name = $"{baseName} ({i})";
            return name;
        }
        /// <summary>SAVE penceresinin varsayılan adı: yüklenen dosyanın adı, yoksa "Kulüp – tarih".</summary>
        public string DefaultSaveName() => !string.IsNullOrEmpty(CurrentSaveName) ? CurrentSaveName : $"{MyClub?.Name ?? "SuperLig"} – {World?.Calendar.Today.ToString("d MMM yyyy", UIShell.UiCulture)}";

        /// <summary>Kaydetme yalnızca host'ta (ya da ağsız): istemcinin kopyası host'unkiyle aynı olsa da oyunun sahibi host'tur.</summary>
        public bool CanSave => Session != null && Net != NetMode.Client && !PrepMode;   // hazırlık kipi oyun olarak kaydedilmez (kayıt yüklenip draft sürdürülürse imza gerçek değerleri açardı)

        /// <summary>Oyunu adlı dosyaya yazar: dünya, oyuncular, kulüpler, fikstür, draft, gelen kutuları, kurulum/hazır bayrakları — her şey (CSV/seed gerekmez).</summary>
        public string SaveGameToFile(string name)
        {
            if (!CanSave) return null;
            Directory.CreateDirectory(SavesDir);
            string path = SavePathFor(name);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Host?.Notice($"{(string.IsNullOrEmpty(MyClub?.ManagerName) ? "The host" : MyClub.ManagerName)} is saving the game…");   // çevrimiçi: öteki menajerlere bildirim (kayıt sürerken host'un ekranı kısa donar)
            KeepPrevious(path);   // üstüne yazılacak kaydın önceki hali: Backups\<ad>.prev.slsave
            SaveGame.WriteFile(path, Session, LocalSeat);
            BackupSave(path);   // her kayıtta yedek: Belgeler\SuperLig\Backups
            CurrentSaveName = Path.GetFileNameWithoutExtension(path);
            Host?.Notice($"Game saved — \"{CurrentSaveName}\"");
            GameLog.Event(World.Calendar.Today, $"kayıt: {path} ({new FileInfo(path).Length / 1024} KB, {sw.ElapsedMilliseconds} ms)");
            return path;
        }

        /// <summary>Kaydı yükler: dünya tamamen dosyadan gelir, oturum değişir (kabuk OnGameReady ile yeniden kurulur).</summary>
        public bool LoadGameFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                if (Session == null) Debug.Log("GameConfig: " + GameConfig.Load(Path.Combine(Application.streamingAssetsPath, GameConfig.FileName)));
                if (Session == null && DevLogs) GameLog.Start(GameLogPath, "SuperLig günlüğü — Unity (kayıttan)");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var session = SaveGame.ReadFile(path, out int seat);
                session.World.Reseed();   // diskten yükleme: maç tuzu yenilenir (aynı maç yeniden oynanınca aynı skor çıkmasın); ağ anlık görüntüsü (NetClient) yenilemez
                _buildTask = null; _pendingSettings = null;
                if (Session != null) Session.SetupCompleted -= OnSetupCompleted;
                Session = session; Report = null;
                Online = session.Online;
                CurrentSaveName = Path.GetFileNameWithoutExtension(path);
                LocalSeat = Net == NetMode.Host ? 0 : Mathf.Clamp(seat, 0, session.World.HumanCount - 1);
                IsGameReady = session.SetupComplete;
                if (!session.SetupComplete) session.SetupCompleted += OnSetupCompleted;
                if (Net == NetMode.Host) Host.ReplaceSession(session);   // istemcilere yeni anlık görüntü
                GameLog.Event(session.World.Calendar.Today, $"kayıt yüklendi: {path} ({sw.ElapsedMilliseconds} ms)");
                Debug.Log($"Kayıt yüklendi: {path} → {session.World.Calendar.Today:dd.MM.yyyy}, {session.World.HumanCount} menajer ({(Online ? "çevrimiçi" : "çevrimdışı")}), {session.World.Players.Count} oyuncu ({sw.ElapsedMilliseconds} ms)");
                return true;
            }
            catch (System.Exception ex) { Debug.LogError("Kayıt yüklenemedi: " + ex); return false; }
        }

        /// <summary>UI'dan gelen tüm komutlar buradan geçer: yerel → oturum; host → uygula + yayınla; istemci → host'a gönder, yanıtı bekle. Gün sonu arka planda sürerken komut geri çevrilir.</summary>
        public CommandResult Send(Command cmd) => Send(cmd, LocalSeat);

        /// <summary>Sonucu beklenmeyen komut (maç ilerleme bildirimi): istemcide host'un yankısı beklenmez (NetClient.Post — ekran durmaz); host'ta ve tek oyunculuda Send ile aynı (yerel, anında).</summary>
        public void Post(Command cmd)
        {
            cmd.Seat = LocalSeat;
            if (HostLost) return;
            if (Net == NetMode.Client) { Client?.Post(cmd); return; }
            Send(cmd, LocalSeat);
        }

        private CommandResult Send(Command cmd, int seat)
        {
            cmd.Seat = seat;
            if (PrepMode && !PrepFile.Allows(cmd)) return CommandResult.Fail(PrepFile.Blocked);   // hazırlık kipi: yalnız kurulum, liste ve kısa liste (gönderme, açık artırma, imza, gün ilerletme yok)
            if (HostLost) return CommandResult.Fail("Connection to the host was lost — reconnecting…");   // kopukken hiçbir komut eski oturuma işlenmez (yeniden bağlanırken Net geçici olarak Local'dir)
            // Gün sonu arka planda oynanırken menajerden komut alınmaz (karar; ekran da kilitlidir — UIShell.SpinDayEnd): komut, maçların bitmesini beklerken host'un ekranını dondururdu.
            // Otomatik oynatma (deneme düğmeleri) muaftır: gün sonu orada art arda sürer ve durdurma komutu geçmelidir.
            if (Session != null && Session.DayEndPending && !Session.AutoPlay && !(cmd is AutoPlayCommand)) return CommandResult.Fail("The day is still being processed — try again in a moment.");
            CommandResult r;
            switch (Net)
            {
                case NetMode.Host: r = Host.Submit(cmd); break;
                case NetMode.Client: r = Client.Submit(cmd); break;
                default: r = Session.Execute(cmd); break;
            }
            if (!r.Ok) Debug.LogWarning($"Komut reddedildi: {cmd.Describe()} → {r.Message}");
            if (r.Ok && PrepMode && !_prepLoading && Session.SetupComplete && (cmd is DraftToggleCommand || cmd is ShortlistCommand || cmd is SetBudgetCommand)) SavePrep();   // hazırlık: her değişiklikte dosyaya
            return r;
        }

        // ---------- OFFLINE DRAFT HAZIRLIĞI (DRAFT PREP; tasarım §7.10) ----------
        /// <summary>Hazırlık kipi: oyun koduyla (Core.Data.GameCode) kurulan dünyada tek başına draft listesi ve kısa liste hazırlanır. Yerel oturumdur; bütün koltuklar varsayılan kurulumla açılır
        /// (dünya çevrimiçi oyundakiyle aynı olsun), menajer koltuk 0'dır. Yalnız PrepFile.Allows komutları çalışır; oyun kaydedilmez, günlük tutulmaz.</summary>
        public bool PrepMode { get; private set; }
        /// <summary>Hazırlığın oyun kodu (dosya adı ve Draft sayfasının başlığı).</summary>
        public string PrepCode { get; private set; } = "";
        /// <summary>Açılışta gösterilecek uyarı (dosya başka veriyle hazırlanmış, listeden oyuncu atlanmış); yoksa null. Kabuk bir kez gösterir.</summary>
        public string PrepNotice { get; set; }
        private bool _prepLoading; private string _prepView;
        /// <summary>Bu bilgisayarda en son açılan hazırlığın kodu (DRAFT PREP ekranı bununla açılır — PlayerPrefs).</summary>
        public static string LastPrepCode { get => PlayerPrefs.GetString("SuperLig.PrepCode", ""); set { PlayerPrefs.SetString("SuperLig.PrepCode", value ?? ""); PlayerPrefs.Save(); } }
        /// <summary>Hazırlık dosyaları: DataDir\Prep\&lt;kod&gt;.slprep.</summary>
        public static string PrepDir => Path.Combine(DataDir, PrepFile.Folder);
        public static string PrepPath(string code) => Path.Combine(PrepDir, PrepFile.FileName(code));
        /// <summary>Kodun hazırlık dosyası (yoksa ya da okunamıyorsa null).</summary>
        public static PrepFile ReadPrep(string code)
        {
            try { string p = PrepPath(code); return File.Exists(p) ? PrepFile.Parse(File.ReadAllText(p)) : null; }
            catch (System.Exception ex) { Debug.LogWarning("Hazırlık dosyası okunamadı: " + ex.Message); return null; }
        }

        /// <summary>Hazırlığı başlatır: dünya kodun tohumu, menajer sayısı ve ligleriyle arka planda kurulur (kurulum ekranı bu sırada bütçeyi sorar).</summary>
        public void StartPrep(string code, int codeSeed, int humanCount, List<string> leagues)
        {
            if (_buildTask != null || Session != null) return;
            PrepMode = true; PrepCode = code ?? ""; PrepNotice = null; LastPrepCode = PrepCode;
            BuildWorldAsync(humanCount, false, leagues, codeSeed);
        }

        /// <summary>Draft açılınca (FinishSetup): kodun dosyası varsa istek listesi ve kısa liste oturuma geri yazılır; alınamayan oyuncu atlanır (PrepNotice). Sonra dosya yeniden yazılır.</summary>
        private void LoadPrep()
        {
            _prepView = PrepFile.ViewOf(World, LocalSeat);
            var f = ReadPrep(PrepCode);
            if (f != null)
            {
                int skipped = 0;
                _prepLoading = true;
                try
                {
                    var st = World.Draft.Seats[LocalSeat];
                    foreach (int id in f.Wish) if (st == null || (!st.InWish(id) && !Send(new DraftToggleCommand { PlayerId = id }, LocalSeat).Ok)) skipped++;
                    foreach (int id in f.Shortlist) if (!Send(new ShortlistCommand { PlayerId = id, Add = true }, LocalSeat).Ok) skipped++;
                }
                finally { _prepLoading = false; }
                if (!string.IsNullOrEmpty(f.View) && f.View != _prepView) PrepNotice = "Your saved list was made with different game data — check it";
                else if (skipped > 0) PrepNotice = $"{skipped} saved player{(skipped == 1 ? "" : "s")} could not be restored";
            }
            SavePrep();
        }

        /// <summary>Hazırlığı dosyaya yazar (istek listesi, kısa liste, personel bütçesi, görünen bilginin izi). Önce geçici dosya, sonra yer değiştirme: yarım dosya kalmaz.</summary>
        private void SavePrep()
        {
            try
            {
                var f = PrepFile.Capture(World, LocalSeat, PrepCode); f.View = _prepView ?? "";
                Directory.CreateDirectory(PrepDir);
                string path = PrepPath(PrepCode), tmp = path + ".tmp";
                File.WriteAllText(tmp, f.ToText(), new System.Text.UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (System.Exception ex) { Debug.LogWarning("Hazırlık dosyası yazılamadı: " + ex.Message); }
        }

        // ---------- Hazırlık listesinin oyunda yüklenmesi (tasarım §7.10) ----------
        private World _codeWorld; private string _codeOfWorld = "";
        /// <summary>Kurulu oyunun kodu (bu bilgisayarın lig kataloğuyla; dünya başına bir kez hesaplanır).</summary>
        public string CurrentGameCode
        {
            get
            {
                var w = World; if (w == null) return "";
                if (!ReferenceEquals(w, _codeWorld)) { _codeWorld = w; _codeOfWorld = GameCode.Of(w.Settings, LoadLeagueCatalog()); }
                return _codeOfWorld;
            }
        }
        /// <summary>Bu oyunun koduyla bu bilgisayarda hazırlanmış liste (yoksa null; hazırlık kipinde ve sıcak koltukta yok — sıcak koltukta dosyanın hangi menajerin olduğu belli değil).</summary>
        public PrepFile PrepForGame() => PrepMode || HotSeat || World == null ? null : ReadPrep(CurrentGameCode);

        /// <summary>Hazırlık listesi şimdi yüklenebilir mi: liste adımı açık, listem gönderilmemiş ve boş, bu oyunun dosyası var ve içinde oyuncu var. Liste boş değilken dosyaya bakılmaz.</summary>
        public bool CanLoadPrepList(out PrepFile file)
        {
            file = null;
            var d = World?.Draft; var st = d?.Seats[LocalSeat];
            if (PrepMode || HotSeat || d == null || !d.Active || d.Resolved || d.Stage != DraftStage.Lists || st == null || st.Submitted || st.Wish.Count > 0) return false;
            file = PrepForGame();
            return file != null && (file.Wish.Count > 0 || file.Shortlist.Count > 0);
        }

        /// <summary>Hazırlık listesini yükler: istek listesi ve kısa liste tek komutla (DraftImportCommand) — çevrimiçi oyunda host'a gider, her uçta aynı sırayla uygulanır.
        /// Döner: bildirim yazısı ("Prep list loaded — 27 players, 2 skipped · shortlist 6"); yüklenecek liste yoksa null. Dosyanın izi (PrepFile.ViewOf) bu dünyanınkini tutmuyorsa
        /// yazıya uyarı eklenir; iz yalnız draft'ın ilk hâlinde karşılaştırılır (satış ve imza kapsamı değiştirir).</summary>
        public string LoadPrepList()
        {
            if (!CanLoadPrepList(out var f)) return null;
            var d = World.Draft;
            bool pristine = d.ListRound <= 1 && d.SoldPlayerIds.Count == 0;
            bool mismatch = pristine && !string.IsNullOrEmpty(f.View) && f.View != PrepFile.ViewOf(World, LocalSeat);
            var r = Send(new DraftImportCommand { Wish = f.Wish.ToArray(), Shortlist = f.Shortlist.ToArray() });
            if (!r.Ok) return r.Message;
            PlayerPrefs.SetString("SuperLig.PrepLoaded", GameKey); PlayerPrefs.Save();
            return mismatch ? r.Message + " — made with different game data, check it" : r.Message;
        }

        /// <summary>Draft açılınca kendiliğinden yükleme (kabuk açılırken): bu oyunda — kod + maç tuzu — bir kez; sonrası Draft sayfasındaki LOAD PREP LIST düğmesiyle (liste boşken görünür).</summary>
        public string AutoLoadPrepList()
        {
            if (World == null || PrepMode || PlayerPrefs.GetString("SuperLig.PrepLoaded", "") == GameKey) return null;
            return LoadPrepList();
        }
        private string GameKey => CurrentGameCode + "|" + World.MatchSalt.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
