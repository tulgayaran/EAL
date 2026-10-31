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
        public string csvFileName = "FC26_Oyuncular_FM.csv";   // FM23 ile birleştirilmiş (csv-fm); EA kaynağı FC26_Oyuncular_Duzeltilmis.csv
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
        [Tooltip("0 = otomatik (ekran DPI / 96). 4K + Windows %150 ölçek → 1.5 gibi. Elle 1.25, 1.5, 2 verilebilir.")]
        public float uiScale = 0f;
        [Tooltip("Otomatik ölçeğe çarpan: yazılar dahil her şey bu oranda büyür (1.0 = tasarım boyutu). 1080p'de yazılar küçük kaldığı için 1.15.")]
        public float uiScaleBoost = 1.15f;

        /// <summary>Arayüzün tasarlandığı mantıksal boyut (px): her sayfa 1600 × 1000'e sığacak şekilde kurulur. Pencere bu ölçekte bundan dar ya da alçak kalıyorsa
        /// ölçek küçültülür ki sığsın — mantıksal görüş alanı hiçbir ekranda 1600 × 1000'in altına düşmez (1512×982 → ölçek 0,945; 1920×1080 → 1,08; 2560×1440 → DPI ölçeği).</summary>
        public const float DesignWidth = 1600f, DesignHeight = 1000f;

        /// <summary>
        /// UI ölçeği, her PC'de otomatik:
        ///  1) Windows ölçeğinden başla (DPI/96: 1080p %100 → 1.0, 4K %150 → 1.5, dizüstü %125 → 1.25),
        ///  2) uiScaleBoost ile çarp (yazılar bir tık büyük dursun),
        ///  3) pencere bu ölçekte DesignWidth'ten dar ya da DesignHeight'tan alçak kalıyorsa (1080p, HD 1366 gibi) sığacak kadar küçült,
        ///  4) elle uiScale verilmişse hepsini ezer.
        /// </summary>
        public float EffectiveUiScale
        {
            get
            {
                if (uiScale > 0.05f) return uiScale;
                float k = Screen.dpi > 1 ? Screen.dpi / 96f : 1f;
                k = Mathf.Clamp(k, 0.75f, 3f) * Mathf.Max(0.5f, uiScaleBoost);
                float fit = Mathf.Min(Screen.width / DesignWidth, Screen.height / DesignHeight);   // pencereyi tasarım boyutuna (en VE boy) sığdıran en büyük ölçek
                if (k > fit) k = Mathf.Max(0.6f, fit);
                return k;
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
        public bool HotSeat => !Networked && Session != null && Session.OccupiedCount > 1;
        public int NetPort { get; private set; } = NetProtocol.DefaultPort;
        /// <summary>Uzaktan (başka koltuktan) bir komut uygulandı: arayüz yenilensin (seat, komut).</summary>
        public event System.Action<int, Command> RemoteApplied;
        /// <summary>Lobi değişti (katılım/kopma/kurulum durumu).</summary>
        public event System.Action LobbyChanged;
        /// <summary>Oturum nesnesi değişti (istemci yeniden eşitlendi, host kayıt yükledi): kabuk olayları yeniden bağlar.</summary>
        public event System.Action SessionReplaced;
        /// <summary>İstemci: host bağlantısı koptu.</summary>
        public event System.Action NetDisconnected;
        public string NetStatus { get; private set; } = "";

        /// <summary>Kalıcı oyuncu kimliği (yeniden bağlanınca aynı koltuk) ve son kullanılan ad/adres (PlayerPrefs).</summary>
        public static string NetToken
        {
            get { var t = PlayerPrefs.GetString("SuperLig.NetToken", ""); if (string.IsNullOrEmpty(t)) { t = System.Guid.NewGuid().ToString("N"); PlayerPrefs.SetString("SuperLig.NetToken", t); PlayerPrefs.Save(); } return t; }
        }
        public static string LastManagerName { get => PlayerPrefs.GetString("SuperLig.ManagerName", ""); set { PlayerPrefs.SetString("SuperLig.ManagerName", value ?? ""); PlayerPrefs.Save(); } }
        public static string LastHostAddress { get => PlayerPrefs.GetString("SuperLig.HostAddress", ""); set { PlayerPrefs.SetString("SuperLig.HostAddress", value ?? ""); PlayerPrefs.Save(); } }

        /// <summary>Host olur: verilen portta dinler, mevcut oturum (kurulum sürüyor ya da yüklenmiş oyun) dağıtılır. Koltuk 0 yerel.</summary>
        public bool StartHost(int port, string hostName)
        {
            if (Session == null) { Debug.LogError("StartHost: oturum yok"); return false; }
            try
            {
                var t = TcpTransport.Host(port);
                Host = new NetHost(Session, t, hostName);
                Host.Log += m => { Debug.Log("[net host] " + m); GameLog.Event(World.Calendar.Today, "ağ: " + m); };
                Host.Applied += (seat, cmd) => RemoteApplied?.Invoke(seat, cmd);
                Host.LobbyChanged += () => LobbyChanged?.Invoke();
                Net = NetMode.Host; NetPort = port; LocalSeat = 0; Online = true; Session.Online = true;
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
            if (Session == null) GameLog.Start(GameLogPath, "SuperLig günlüğü — Unity (istemci)");
            _connectName = string.IsNullOrWhiteSpace(managerName) ? "Manager" : managerName.Trim();
            _connectResult = onResult; NetPort = port;
            NetStatus = $"Connecting to {host}:{port}…";
            _connectTask = Task.Run(() => TcpTransport.Connect(host, port, 6000));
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
            Client = new NetClient(t, _connectName, NetToken);
            Client.Log += m => { Debug.Log("[net client] " + m); try { if (World != null) GameLog.Event(World.Calendar.Today, "ağ: " + m); } catch { } };   // yeniden eşitleme nedeni ve kopma oyun günlüğüne de
            Client.Refused += reason => { NetStatus = "Refused: " + reason; };
            Client.Disconnected += () => { NetStatus = "Connection to the host was lost"; NetDisconnected?.Invoke(); };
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
            Session = Client.Session; Report = null;
            LocalSeat = Client.Seat;
            Session.SetupCompleted -= OnSetupCompleted; Session.SetupCompleted += OnSetupCompleted;
            NetStatus = $"Connected to the host — seat {LocalSeat + 1}";
            GameLog.Event(World.Calendar.Today, $"ağ: katıldı, koltuk {LocalSeat}, sıra {Client.Seq}");
            if (Session.SetupComplete) { IsGameReady = true; if (first) _gameReadyPending = true; }
            if (!first) SessionReplaced?.Invoke();
        }

        /// <summary>İstemci: kopan bağlantıyı aynı kimlikle (token) yeniler → host eski koltuğu verir, yeni anlık görüntü gelir.</summary>
        public void Reconnect(System.Action<string> onResult)
        {
            if (Net != NetMode.Client) { onResult?.Invoke("Not a client"); return; }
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
            Host = null; Client = null; Net = NetMode.Local; NetStatus = "";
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

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            StartUnityLogMirror();   // Unity'nin Player.log'u (AppData\LocalLow) Belgeler\SuperLig\Player.log'a da yazılır — istisnalar dâhil; arkadaşlardan tek klasör istenir
            Debug.Log("Data folder: " + DataDir);
            MigrateOldSaves();
        }

        private void Start()
        {
            // Kurulum ekranları açıksa dünya, oyuncu sayısı seçilince kurulur (SetupFlow → BuildWorldAsync); atlanıyorsa hemen varsayılanlarla
            if (skipSetup) { BuildWorldAsync(devHumanCount); WorldReady += ApplyDefaultSetup; }
        }

        private void OnApplicationQuit() { StopNetwork(); GameLog.Close(); }
        private void OnDestroy() { if (Instance == this) { StopNetwork(); GameLog.Close(); } }

        /// <summary>Dünya arka planda kuruluyor mu (açılış ekranı bu sırada oynar).</summary>
        public bool IsBuilding => _buildTask != null && !_buildTask.IsCompleted;
        private Task<(World world, WorldBuilder.BuildReport report)> _buildTask;
        private WorldSettings _pendingSettings;
        private long _buildMs;

        /// <summary>
        /// Dünyayı arka plan iş parçacığında kurar (CSV okuma + kurulum 1–3 sn; açılış animasyonu bu sırada akıcı kalsın).
        /// Çekirdek saf C# — Unity API'si kullanmaz; Unity'ye dokunan işler (yol, günlük yolu, olaylar) ana iş parçacığında.
        /// </summary>
        /// <summary>Çevrimiçi oyun mu (birden çok menajer) — yeni oyunda seçilir, kayıt başlığına yazılır.</summary>
        public bool Online { get; private set; }
        /// <summary>Yüklenen ya da son kaydedilen dosyanın adı (SAVE penceresinde varsayılan).</summary>
        public string CurrentSaveName { get; private set; }

        public void BuildWorldAsync(int humanCount, bool online = false)
        {
            if (_buildTask != null || Session != null) return;
            Online = online;
            // Oyun ayarları (başlangıç bütçesi, slider sınırları…): StreamingAssets/GameConfig.json — yoksa varsayılanlarla yazılır
            Debug.Log("GameConfig: " + GameConfig.Load(Path.Combine(Application.streamingAssetsPath, GameConfig.FileName)) + " → " + GameConfig.Current);
            // FM23 ile birleştirilmiş dosya varsa her zaman o (Inspector'daki eski ad kalmış olsa bile); yoksa alandaki ad
            string merged = Path.Combine(Application.streamingAssetsPath, PlayerCsvLoader.MergedFileName);
            string path = File.Exists(merged) ? merged : Path.Combine(Application.streamingAssetsPath, csvFileName);
            if (!File.Exists(path))
            {
                Debug.LogError($"CSV bulunamadı: {path}");
                return;
            }
            int useSeed = seed != 0 ? seed : (System.Environment.TickCount & 0x7fffffff);
            // Günlük: editörde proje kökü, build'de Belgeler\SuperLig → SuperLig.log (her Play'de sıfırlanır)
            string logPath = GameLogPath;
            Debug.Log("Günlük: " + logPath);
            _pendingSettings = new WorldSettings { Seed = useSeed, HumanCount = humanCount };
            var settings = _pendingSettings;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _buildTask = Task.Run(() =>
            {
                GameLog.Start(logPath, "SuperLig günlüğü — Unity");
                var world = WorldBuilder.Build(CsvReader.ReadFile(path), settings, out var report);
                _buildMs = sw.ElapsedMilliseconds;
                return (world, report);
            });
        }

        private void Update()
        {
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
                var r2 = Send(new SetBudgetCommand { Facilities = b.Facilities, Scout = b.Scout, Coach = b.Coach, Youth = b.Youth }, s);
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
        /// Altında Saves\ (kayıtlar), MatchLogs\ (maç kayıtları) ve build'de SuperLig.log (oyun günlüğü); test eden arkadaş bu klasörü olduğu gibi gönderir.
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
                s_unityLog.WriteLine($"SuperLig {Application.version} — Unity {Application.unityVersion} — {System.DateTime.Now:dd.MM.yyyy HH:mm:ss} — {SystemInfo.operatingSystem}, {Screen.width}x{Screen.height}");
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
        /// <summary>Maç kayıtları (MatchPage akış kaydı): DataDir\MatchLogs.</summary>
        public static string MatchLogsDir => Path.Combine(DataDir, "MatchLogs");
        /// <summary>Oyun günlüğü: editörde proje kökü (SuperLig.log), build'de DataDir\SuperLig.log (exe'nin yanı yazılamayabilir; test eden tek klasörü gönderir). Her Play'de sıfırlanır.</summary>
        public static string GameLogPath => Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SuperLig.log")) : Path.Combine(DataDir, "SuperLig.log");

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
        public string SavePathFor(string name) => Path.Combine(SavesDir, SaveBrowser.Sanitize(name) + SaveGame.Extension);
        public List<SaveBrowser.Entry> ListSaves() => SaveBrowser.List();
        public bool HasSave => ListSaves().Count > 0;
        /// <summary>SAVE penceresinin varsayılan adı: yüklenen dosyanın adı, yoksa "Kulüp – tarih".</summary>
        public string DefaultSaveName() => !string.IsNullOrEmpty(CurrentSaveName) ? CurrentSaveName : $"{MyClub?.Name ?? "SuperLig"} – {World?.Calendar.Today.ToString("d MMM yyyy", UIShell.UiCulture)}";

        /// <summary>Kaydetme yalnızca host'ta (ya da ağsız): istemcinin kopyası host'unkiyle aynı olsa da oyunun sahibi host'tur.</summary>
        public bool CanSave => Session != null && Net != NetMode.Client;

        /// <summary>Oyunu adlı dosyaya yazar: dünya, oyuncular, kulüpler, fikstür, draft, gelen kutuları, kurulum/hazır bayrakları — her şey (CSV/seed gerekmez).</summary>
        public string SaveGameToFile(string name)
        {
            if (!CanSave) return null;
            Directory.CreateDirectory(SavesDir);
            string path = SavePathFor(name);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            SaveGame.WriteFile(path, Session, LocalSeat);
            CurrentSaveName = Path.GetFileNameWithoutExtension(path);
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
                if (Session == null) GameLog.Start(GameLogPath, "SuperLig günlüğü — Unity (kayıttan)");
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

        /// <summary>UI'dan gelen tüm komutlar buradan geçer: yerel → oturum; host → uygula + yayınla; istemci → host'a gönder, yanıtı bekle.</summary>
        public CommandResult Send(Command cmd) => Send(cmd, LocalSeat);

        private CommandResult Send(Command cmd, int seat)
        {
            cmd.Seat = seat;
            CommandResult r;
            switch (Net)
            {
                case NetMode.Host: r = Host.Submit(cmd); break;
                case NetMode.Client: r = Client.Submit(cmd); break;
                default: r = Session.Execute(cmd); break;
            }
            if (!r.Ok) Debug.LogWarning($"Komut reddedildi: {cmd.Describe()} → {r.Message}");
            return r;
        }
    }
}
