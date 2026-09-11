using System.IO;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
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
        public string csvFileName = "FC26_Oyuncular_Duzeltilmis.csv";
        public int seed = 2026;
        public string managerName = "Menajer";
        public string clubName = "Takım 1";

        [Header("Arayüz")]
        [Tooltip("0 = otomatik (ekran DPI / 96). 4K + Windows %150 ölçek → 1.5 gibi. Elle 1.25, 1.5, 2 verilebilir.")]
        public float uiScale = 0f;

        /// <summary>Arayüzün tasarlandığı mantıksal genişlik (px). Pencere bundan darsa ölçek küçültülür ki sığsın.</summary>
        public const float DesignWidth = 1600f;

        /// <summary>
        /// UI ölçeği, her PC'de otomatik:
        ///  1) Windows ölçeğinden başla (DPI/96: 1080p %100 → 1.0, 4K %150 → 1.5, dizüstü %125 → 1.25),
        ///  2) pencere bu ölçekte DesignWidth'ten dar kalıyorsa (HD 1366 gibi) sığacak kadar küçült,
        ///  3) elle uiScale verilmişse hepsini ezer.
        /// </summary>
        public float EffectiveUiScale
        {
            get
            {
                if (uiScale > 0.05f) return uiScale;
                float k = Screen.dpi > 1 ? Screen.dpi / 96f : 1f;
                k = Mathf.Clamp(k, 0.75f, 3f);
                float fit = Screen.width / DesignWidth;          // pencereyi tasarım genişliğine sığdıran en büyük ölçek
                if (k > fit) k = Mathf.Max(0.6f, fit);
                return k;
            }
        }

        /// <summary>Yerel oyuncunun koltuğu (0–3). Ağda istemciye lobby'de atanır.</summary>
        public int LocalSeat { get; private set; } = 0;

        public GameSession Session { get; private set; }
        public World World => Session?.World;
        public WorldBuilder.BuildReport Report { get; private set; }
        public Club MyClub => World?.GetHumanClub(LocalSeat);

        public event System.Action WorldReady;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            BuildWorld();
        }

        public void BuildWorld()
        {
            string path = Path.Combine(Application.streamingAssetsPath, csvFileName);
            if (!File.Exists(path))
            {
                Debug.LogError($"CSV bulunamadı: {path}");
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var settings = new WorldSettings { Seed = seed };
            var world = WorldBuilder.Build(CsvReader.ReadFile(path), settings, out var report);
            Report = report;
            Session = new GameSession(world, occupiedSeats: 1);
            Session.Execute(new SetManagerNameCommand { Seat = LocalSeat, ManagerName = managerName, ClubName = clubName });
            Session.Post(LocalSeat, InboxKind.Board, "Hoş geldiniz", $"Yönetim kurulu sizi {clubName} teknik direktörü olarak atadı. Sezon {settings.SeasonStart:d MMMM yyyy} tarihinde başlıyor.");
            Session.Post(LocalSeat, InboxKind.System, "Dünya kuruldu", string.Join("\n", report.Log));
            Debug.Log($"SuperLig dünyası kuruldu ({sw.ElapsedMilliseconds} ms)\n" + string.Join("\n", report.Log));
            WorldReady?.Invoke();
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
