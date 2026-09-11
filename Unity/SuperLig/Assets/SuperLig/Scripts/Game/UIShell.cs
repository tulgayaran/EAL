using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Game.Pages;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// Ana kabuk (UI Toolkit): sol menü, üst şerit (kulüp, tarih, hazır noktaları, CONTINUE), alt sekme şeridi, sayfa alanı.
    /// Sayfa listesi tasarım belgesindeki 11 menüdür; sekmeler belgede kararlaştırılanlar.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class UIShell : MonoBehaviour
    {
        public static UIShell Instance { get; private set; }

        [Tooltip("Teşhis: UI'nin algıladığı fare konumuna kırmızı nokta ve alt bilgi satırı çizer.")]
        public bool debugPointer = false;

        private UIDocument _doc;
        private VisualElement _menu, _tabbar, _pageHost, _readyDots;
        private Label _clubName, _managerName, _dateLabel, _brandSub;
        private Button _continueBtn;

        private readonly List<Page> _pages = new List<Page>();
        private Page _current;
        private string _currentTab;
        private readonly Dictionary<string, string> _lastTab = new Dictionary<string, string>();

        private void Awake()
        {
            Instance = this;
            _doc = GetComponent<UIDocument>();
            _pages.AddRange(new Page[]
            {
                new HomePage(),
                new InboxPage(),
                new SquadPage(),
                new PlaceholderPage("tactics", "Tactics", "◈", "Overview"),
                new PlaceholderPage("staff", "Staff", "☺", "Overview", "Coaching Team", "Recruitment Team", "Medical Team", "Staff Search"),
                new PlaceholderPage("training", "Training", "⚑"),
                new SchedulePage(),
                new CompetitionsPage(),
                new PlaceholderPage("scouting", "Scouting", "⌕"),
                new PlaceholderPage("transfers", "Transfers", "⇄", "Transfer Centre", "Clauses"),
                new PlaceholderPage("finances", "Finances", "£", "Summary", "Income", "Expenditure", "Wages", "FFP", "Debt and Loans", "Sponsors and Other", "Projection"),
            });
        }

        private void OnEnable()
        {
            ApplyScale();
            var root = _doc.rootVisualElement;
            _menu = root.Q<VisualElement>("menu");
            _tabbar = root.Q<VisualElement>("tabbar");
            _pageHost = root.Q<VisualElement>("page-host");
            _readyDots = root.Q<VisualElement>("ready-dots");
            _clubName = root.Q<Label>("club-name");
            _managerName = root.Q<Label>("manager-name");
            _dateLabel = root.Q<Label>("date-label");
            _brandSub = root.Q<Label>("brand-sub");
            _continueBtn = root.Q<Button>("continue-btn");
            _continueBtn.clicked += OnContinue;

            BuildMenu();
            BlockNonKeyboardNavigation(root);
            if (debugPointer) SetupPointerDebug(root);
        }

        /// <summary>
        /// Joystick/gamepad ekseninden gelen yön girişini UI'a sokma. Merkeze oturmayan bir eksen (uçuş donanımı,
        /// gamepad) UI Toolkit'te "Navigate" üretir; seçim listelerde/menülerde kendi kendine yukarı-aşağı yürür.
        /// Bu sürümde olayın hangi cihazdan geldiği dışa açık değil; tüm Navigation olayları engellenir
        /// (klavye okları da dahil — liste içinde ok tuşu gezinmesi gerekirse KeyDownEvent ile ayrıca eklenir).
        /// Fare tıklaması etkilenmez.
        /// </summary>
        private static void BlockNonKeyboardNavigation(VisualElement root)
        {
            void Block(EventBase e) { e.StopImmediatePropagation(); root.focusController?.IgnoreEvent(e); }
            root.RegisterCallback<NavigationMoveEvent>(e => Block(e), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(e => Block(e), TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(e => Block(e), TrickleDown.TrickleDown);
        }

        // --- Teşhis: imlecin UI'ca algılandığı yere kırmızı nokta koyar. İmleçle çakışmıyorsa giriş koordinatı kayıyor demektir. ---
        private VisualElement _dot; private Label _dotInfo;
        private void SetupPointerDebug(VisualElement root)
        {
            _dot = new VisualElement { pickingMode = PickingMode.Ignore };
            _dot.style.position = UnityEngine.UIElements.Position.Absolute;
            _dot.style.width = 10; _dot.style.height = 10; _dot.style.borderTopLeftRadius = 5; _dot.style.borderTopRightRadius = 5; _dot.style.borderBottomLeftRadius = 5; _dot.style.borderBottomRightRadius = 5;
            _dot.style.backgroundColor = Color.red;
            _dotInfo = new Label { pickingMode = PickingMode.Ignore };
            _dotInfo.style.position = UnityEngine.UIElements.Position.Absolute; _dotInfo.style.bottom = 4; _dotInfo.style.left = 200;
            _dotInfo.style.color = Color.yellow; _dotInfo.style.fontSize = 11;
            root.Add(_dot); root.Add(_dotInfo);
            root.RegisterCallback<PointerMoveEvent>(e =>
            {
                _dot.style.left = e.position.x - 5; _dot.style.top = e.position.y - 5;
                var over = root.panel?.Pick(e.position);
                _dotInfo.text = $"panel {e.position.x:0},{e.position.y:0} | ekran {Screen.width}x{Screen.height} dpi {Screen.dpi:0} | ölçek {_doc.panelSettings.scale:0.00} | üstünde: {over?.GetType().Name} {(over is Label l ? "\"" + l.text + "\"" : "")}";
            }, TrickleDown.TrickleDown);
        }

        private void Start()
        {
            // Awake'ler bitti: GameBootstrap kesin var. Dünya hazırsa hemen, değilse olayla bağlan.
            var boot = GameBootstrap.Instance;
            if (boot == null) { Debug.LogError("Sahnede GameBootstrap yok (SuperLig ▸ Sahneyi Kur)"); return; }
            if (boot.World != null) OnWorldReady(); else boot.WorldReady += OnWorldReady;
        }

        /// <summary>Sabit piksel modu + DPI'a göre ölçek (ScaleWithScreenSize işaretçiyi kaydırıyordu).</summary>
        private void ApplyScale()
        {
            var ps = _doc.panelSettings;
            if (ps == null) return;
            ps.scaleMode = PanelScaleMode.ConstantPixelSize;
            float k = GameBootstrap.Instance != null ? GameBootstrap.Instance.EffectiveUiScale : Mathf.Max(1f, Screen.dpi / 96f);
            ps.scale = k;
            _lastScreen = new Vector2Int(Screen.width, Screen.height);
            Debug.Log($"UI ölçeği {k:0.00} (dpi {Screen.dpi}, ekran {Screen.width}x{Screen.height}, mantıksal {Screen.width / k:0}x{Screen.height / k:0})");
        }

        private Vector2Int _lastScreen;

        private void Update()
        {
            // Pencere boyutu değişirse (tam ekran, sürükleme) ölçeği yeniden hesapla
            if (Screen.width != _lastScreen.x || Screen.height != _lastScreen.y) ApplyScale();
        }

        private void OnDisable()
        {
            if (GameBootstrap.Instance != null) GameBootstrap.Instance.WorldReady -= OnWorldReady;
            if (_continueBtn != null) _continueBtn.clicked -= OnContinue;
        }

        private void OnWorldReady()
        {
            var s = GameBootstrap.Instance.Session;
            s.DayAdvanced -= OnDayAdvanced; s.DayAdvanced += OnDayAdvanced;
            s.ReadyChanged -= OnReadyChanged; s.ReadyChanged += OnReadyChanged;
            RefreshTopbar();
            Show(_pages[0]);
        }

        private void BuildMenu()
        {
            _menu.Clear();
            foreach (var p in _pages)
            {
                var b = new Button(() => Show(p)) { name = "menu-" + p.Id };
                b.AddToClassList("menu-item");
                var icon = new Label(p.Icon); icon.AddToClassList("menu-icon");
                b.Add(icon);
                b.Add(new Label(p.Title));
                _menu.Add(b);
            }
        }

        public void Show(Page page, string tab = null)
        {
            _current = page;
            foreach (var b in _menu.Children()) b.EnableInClassList("active", b.name == "menu-" + page.Id);

            var tabs = page.Tabs;
            _tabbar.Clear();
            _tabbar.EnableInClassList("hidden", tabs == null);
            if (tabs != null)
            {
                _currentTab = tab ?? (_lastTab.TryGetValue(page.Id, out var lt) ? lt : tabs[0]);
                foreach (var t in tabs)
                {
                    var tb = new Button(() => Show(page, t)) { text = t };
                    tb.AddToClassList("tab"); tb.EnableInClassList("active", t == _currentTab);
                    _tabbar.Add(tb);
                }
                _lastTab[page.Id] = _currentTab;
            }
            else _currentTab = null;
            Rebuild();
        }

        /// <summary>Geçerli sayfayı yeniden çizer (veri değişince).</summary>
        public void Rebuild()
        {
            if (_current == null || GameBootstrap.Instance?.World == null) return;
            _pageHost.Clear();
            _pageHost.Add(_current.Build(_currentTab));
        }

        private void RefreshTopbar()
        {
            var boot = GameBootstrap.Instance; var w = boot.World; var club = boot.MyClub;
            _clubName.text = club?.Name ?? "—";
            _managerName.text = club?.ManagerName ?? "";
            _brandSub.text = $"Sezon {w.Calendar.Season}";
            _dateLabel.text = w.Calendar.Today.ToString("ddd d MMM yyyy");
            bool hasEvent = w.Calendar.EventsOn(w.Calendar.Today).Any();
            _dateLabel.EnableInClassList("today-event", hasEvent);

            _readyDots.Clear();
            for (int s = 0; s < Core.Model.World.HumanSeats; s++)
            {
                var d = new VisualElement(); d.AddToClassList("ready-dot");
                d.EnableInClassList("ready", boot.Session.IsReady(s) && boot.Session.SeatOccupied[s]);
                d.tooltip = boot.Session.SeatOccupied[s] ? $"Koltuk {s + 1}: {(boot.Session.IsReady(s) ? "hazır" : "bekliyor")}" : $"Koltuk {s + 1}: boş";
                _readyDots.Add(d);
            }
            bool waiting = boot.Session.IsReady(boot.LocalSeat) && boot.Session.SeatOccupied[boot.LocalSeat];
            _continueBtn.text = waiting ? "BEKLENİYOR…" : "CONTINUE  ▶▶";
            _continueBtn.EnableInClassList("waiting", waiting);
        }

        private void OnContinue()
        {
            var boot = GameBootstrap.Instance;
            if (boot.Session.IsReady(boot.LocalSeat)) boot.Send(new CancelContinueCommand());
            else boot.Send(new ContinueCommand());
            RefreshTopbar();
        }

        private void OnReadyChanged(int seat, bool ready) => RefreshTopbar();

        private void OnDayAdvanced(Core.Model.World w)
        {
            RefreshTopbar();
            Rebuild();
        }
    }
}
