using System.IO;
using System.Threading.Tasks;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Save;
using SuperLig.Core.WorldGen;
using UnityEngine;

namespace SuperLig.Game
{
    /// <summary>
    /// Oyunu ayağa kaldırır: CSV'yi StreamingAssets'ten okur, dünyayı kurar, oturumu açar.
    /// Tek oyunculu iskelet: koltuk 0 yerel oyuncu; ağ geldiğinde bu sınıf host/istemci ayrımını yapar.
    /// </summary>
    public sealed class GameBootstrap : MonoBehaviour
    {
        public static GameBootstrap Instance { get; private set; }

        [Header("Kurulum")]
        public string csvFileName = "FC26_Oyuncular_FM.csv";   // FM23 ile birleştirilmiş (csv-fm); EA kaynağı FC26_Oyuncular_Duzeltilmis.csv
        [Tooltip("0 = her Play'de yeni kura (rastgele seed; kullanılan seed günlüğe yazılır). Sabit sayı = hep aynı dünya.")]
        public int seed = 0;

        [Header("Açılış")]
        [Tooltip("Açılış animasyonunu atla (geliştirme kolaylığı). Build'de kapalı olsun.")]
        public bool skipIntro = false;
        [Tooltip("Oyun başı kurulum ekranlarını (oyuncu sayısı, kimlik, bütçe) atla; devHumanCount kadar koltuk varsayılanlarla açılır. Build'de kapalı olsun.")]
        public bool skipSetup = false;
        [Range(1, 4)] public int devHumanCount = 2;
        [Tooltip("TEST DÖNEMİ: draft listesinde OVR bantlarını (86+, 75–85…) ve BAND sütununu göster. Oyunculara gösterilmeyecek (OVR gizli) — sürüm öncesi kapatılacak.")]
        public bool devShowBands = true;
        [Tooltip("StreamingAssets altındaki açılış müziği (mp3/ogg/wav). Yoksa sessiz açılır.")]
        /// <summary>Açılış müziği açık/kapalı (Inspector). Şimdilik KAPALI (karar: test döneminde rahatsız ediyor); açmak için Inspector'da işaretle.
        /// Not: sahnede kayıtlı değer kod varsayılanını ezer — bu alan sahnede false kayıtlı, kodda da false; müziği koddan açmak gerekirse alanı yeniden adlandırmak gerekir.</summary>
        public bool introMusicOn = false;
        public string introMusicFile = "start.mp3";
        [Range(0f, 1f)] public float introMusicVolume = 0.8f;

        [Header("Arayüz")]
        [Tooltip("0 = otomatik (ekran DPI / 96). 4K + Windows %150 ölçek → 1.5 gibi. Elle 1.25, 1.5, 2 verilebilir.")]
        public float uiScale = 0f;
        [Tooltip("Otomatik ölçeğe çarpan: yazılar dahil her şey bu oranda büyür (1.0 = tasarım boyutu). 1080p'de yazılar küçük kaldığı için 1.15.")]
        public float uiScaleBoost = 1.15f;

        /// <summary>Arayüzün tasarlandığı mantıksal genişlik (px). Pencere bundan darsa ölçek küçültülür ki sığsın.</summary>
        public const float DesignWidth = 1600f;

        /// <summary>
        /// UI ölçeği, her PC'de otomatik:
        ///  1) Windows ölçeğinden başla (DPI/96: 1080p %100 → 1.0, 4K %150 → 1.5, dizüstü %125 → 1.25),
        ///  2) uiScaleBoost ile çarp (yazılar bir tık büyük dursun),
        ///  3) pencere bu ölçekte DesignWidth'ten dar kalıyorsa (HD 1366 gibi) sığacak kadar küçült,
        ///  4) elle uiScale verilmişse hepsini ezer.
        /// </summary>
        public float EffectiveUiScale
        {
            get
            {
                if (uiScale > 0.05f) return uiScale;
                float k = Screen.dpi > 1 ? Screen.dpi / 96f : 1f;
                k = Mathf.Clamp(k, 0.75f, 3f) * Mathf.Max(0.5f, uiScaleBoost);
                float fit = Screen.width / DesignWidth;          // pencereyi tasarım genişliğine sığdıran en büyük ölçek
                if (k > fit) k = Mathf.Max(0.6f, fit);
                return k;
            }
        }

        /// <summary>
        /// Yerel oyuncunun koltuğu (0–3). Ağda istemciye lobby'de atanır. TEST DÖNEMİ — sıcak koltuk: online taklit edilemediği için
        /// menajerler aynı ekranda sırayla oynar; biri Continue deyince sıra sonrakine geçer (SetLocalSeat), hepsi deyince gün ilerler.
        /// </summary>
        public int LocalSeat { get; private set; } = 0;
        public void SetLocalSeat(int seat) { LocalSeat = seat; }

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
        }

        private void Start()
        {
            // Kurulum ekranları açıksa dünya, oyuncu sayısı seçilince kurulur (SetupFlow → BuildWorldAsync); atlanıyorsa hemen varsayılanlarla
            if (skipSetup) { BuildWorldAsync(devHumanCount); WorldReady += ApplyDefaultSetup; }
        }

        private void OnApplicationQuit() => GameLog.Close();
        private void OnDestroy() { if (Instance == this) GameLog.Close(); }

        /// <summary>Dünya arka planda kuruluyor mu (açılış ekranı bu sırada oynar).</summary>
        public bool IsBuilding => _buildTask != null && !_buildTask.IsCompleted;
        private Task<(World world, WorldBuilder.BuildReport report)> _buildTask;
        private WorldSettings _pendingSettings;
        private long _buildMs;

        /// <summary>
        /// Dünyayı arka plan iş parçacığında kurar (CSV okuma + kurulum 1–3 sn; açılış animasyonu bu sırada akıcı kalsın).
        /// Çekirdek saf C# — Unity API'si kullanmaz; Unity'ye dokunan işler (yol, günlük yolu, olaylar) ana iş parçacığında.
        /// </summary>
        public void BuildWorldAsync(int humanCount)
        {
            if (_buildTask != null || Session != null) return;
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
            // Günlük: editörde proje kökü, exe'de exe'nin yanı → SuperLig.log (her Play'de sıfırlanır)
            string logPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SuperLig.log"));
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
            if (_buildTask == null || !_buildTask.IsCompleted) return;
            var task = _buildTask; _buildTask = null;
            if (task.IsFaulted)
            {
                Debug.LogError("Dünya kurulamadı: " + task.Exception?.GetBaseException());
                return;
            }
            var (world, report) = task.Result;
            Report = report;
            Session = new GameSession(world, occupiedSeats: world.HumanCount);
            Debug.Log($"SuperLig dünyası kuruldu ({_buildMs} ms; {world.HumanCount} menajer)\n" + string.Join("\n", report.Log));
            WorldReady?.Invoke();
        }

        /// <summary>Oyun başı kurulumu uygular (her koltuk için kimlik + bütçe), karşılama mesajlarını atar, GameReady'yi ateşler.</summary>
        public void FinishSetup(SetupFlow.SetupData data)
        {
            if (Session == null) { Debug.LogError("FinishSetup: dünya hazır değil"); return; }
            var settings = World.Settings;
            for (int s = 0; s < World.HumanCount; s++)
            {
                var seat = data != null && s < data.Seats.Length ? data.Seats[s] : null;
                if (seat != null)
                {
                    var r1 = Session.Execute(new SetupClubCommand
                    {
                        Seat = s, ManagerName = seat.ManagerName, ClubName = seat.ClubName, ShortName = seat.ShortName,
                        PrimaryColor = seat.PrimaryColor, SecondaryColor = seat.SecondaryColor, StadiumName = seat.StadiumName
                    });
                    if (!r1.Ok) Debug.LogWarning("Kimlik reddedildi: " + r1.Message);
                    var b = seat.Budget ?? ClubBudget.Default();
                    var r2 = Session.Execute(new SetBudgetCommand { Seat = s, Facilities = b.Facilities, Scout = b.Scout, Coach = b.Coach, Youth = b.Youth });
                    if (!r2.Ok) Debug.LogWarning("Bütçe reddedildi: " + r2.Message);
                }
                var club = World.GetHumanClub(s);
                Session.Post(s, InboxKind.Board, "Welcome", $"The board has appointed you as manager of {club.Name}. The season starts on {settings.SeasonStart.ToString("d MMMM yyyy", UIShell.UiCulture)}. " +
                    $"Your allocation: transfer budget {Money.Format(club.Budget.Transfer)} (fees and wages are paid from it), facilities {Money.Format(club.Budget.Facilities)}, scouting {Money.Format(club.Budget.Scout)}, coaching {Money.Format(club.Budget.Coach)}, U21 {Money.Format(club.Budget.Youth)}.");
                Session.Post(s, InboxKind.System, "World setup report (log summary)", string.Join("\n", Report.Log));
            }
            // Kuruluş draft'ı: bütçeler belli → 1. adım (ön seçim) açılır; scout listesi ön seçim gönderilince üretilir
            DraftGenerator.Start(World, Session.SeatOccupied, World.Settings.Seed);
            for (int s = 0; s < World.HumanCount; s++)
            {
                Session.Post(s, InboxKind.Board, "Draft: choose your own picks first",
                    $"Step 1: before your scouts report, search the whole database (search box at the top, or the Draft page) and add up to {GameConfig.Current.DraftPrePicks} players to your list — you may also pick fewer, or none. " +
                    $"Submit your picks; your scouting list will then be built around them (any of your picks the scouts would have offered is replaced by another player of the same class). " +
                    $"Step 2: complete your list to {GameConfig.Current.DraftWishMin}–{GameConfig.Current.DraftWishMax} players from the scouting list only. You may exceed your transfer budget (fees + first-year wages), but then you will not be able to sign everyone.");
            }
            LocalSeat = 0;
            IsGameReady = true;
            GameReady?.Invoke();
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

        // ---------- Hızlı kaydet / yükle (test dönemi: her an; ağ gelince yalnızca host) ----------
        /// <summary>Kayıt dosyası (TAM kayıt, ikili+gzip): kullanıcı verisi klasörü (Windows: %USERPROFILE%\AppData\LocalLow\<şirket>\<oyun>\quicksave.slsave).</summary>
        public string SavePath => Path.Combine(Application.persistentDataPath, "quicksave" + SaveGame.Extension);
        public bool HasSave => File.Exists(SavePath);

        /// <summary>Oyunu dosyaya yazar: dünya, oyuncular, kulüpler, fikstür, draft, gelen kutuları, sıcak koltuk — her şey (CSV/seed gerekmez).</summary>
        public string SaveGameToFile()
        {
            if (Session == null) return null;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            SaveGame.WriteFile(SavePath, Session, LocalSeat);
            GameLog.Event(World.Calendar.Today, $"kayıt: {SavePath} ({new FileInfo(SavePath).Length / 1024} KB, {sw.ElapsedMilliseconds} ms)");
            return SavePath;
        }

        /// <summary>Kayıt başlığı (açıklama) — kurulum ekranındaki LOAD düğmesi için; yoksa null.</summary>
        public string SaveDescription()
        {
            try { return HasSave ? SaveGame.ReadHeader(SavePath).Description : null; } catch { return null; }
        }

        /// <summary>Kaydı yükler: dünya tamamen dosyadan gelir, oturum değişir (kabuk OnGameReady ile yeniden kurulur).</summary>
        public bool LoadGameFromFile()
        {
            if (!HasSave) return false;
            try
            {
                if (Session == null) Debug.Log("GameConfig: " + GameConfig.Load(Path.Combine(Application.streamingAssetsPath, GameConfig.FileName)));
                string logPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SuperLig.log"));
                if (Session == null) GameLog.Start(logPath, "SuperLig günlüğü — Unity (kayıttan)");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var session = SaveGame.ReadFile(SavePath, out int seat);
                _buildTask = null; _pendingSettings = null;
                Session = session; Report = null;
                LocalSeat = Mathf.Clamp(seat, 0, session.World.HumanCount - 1);
                IsGameReady = true;
                GameLog.Event(session.World.Calendar.Today, $"kayıt yüklendi: {SavePath} ({sw.ElapsedMilliseconds} ms)");
                Debug.Log($"Kayıt yüklendi: {SavePath} → {session.World.Calendar.Today:dd.MM.yyyy}, {session.World.HumanCount} menajer, {session.World.Players.Count} oyuncu ({sw.ElapsedMilliseconds} ms)");
                return true;
            }
            catch (System.Exception ex) { Debug.LogError("Kayıt yüklenemedi: " + ex); return false; }
        }

        /// <summary>UI'dan gelen tüm komutlar buradan geçer (ağda: host'a gönderilir).</summary>
        public CommandResult Send(Command cmd)
        {
            cmd.Seat = LocalSeat;
            var r = Session.Execute(cmd);
            if (!r.Ok) Debug.LogWarning($"Komut reddedildi: {cmd.Describe()} → {r.Message}");
            return r;
        }
    }
}
