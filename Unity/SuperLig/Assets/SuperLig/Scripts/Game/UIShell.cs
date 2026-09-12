using System.Collections.Generic;
using System.Globalization;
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

        /// <summary>Oyun dili İngilizce (karar 2026-09-12): tarih/sayı biçimleri en-GB.</summary>
        public static readonly CultureInfo UiCulture = CultureInfo.GetCultureInfo("en-GB");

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
        /// Engel iki yerde: bizim kök (sayfalar, listeler) VE panelin en üst kökü (panel.visualTree) — çünkü açılır menüler
        /// (DropdownField'ın listesi) bizim kökün altına değil, panelin en üstüne eklenir; ilk sürümde o yüzden
        /// listede kayma bitmişken açılır menüde devam ediyordu.
        /// </summary>
        private static readonly HashSet<VisualElement> _navBlocked = new HashSet<VisualElement>();

        private static void BlockNonKeyboardNavigation(VisualElement root)
        {
            void Register(VisualElement target)
            {
                if (target == null || !_navBlocked.Add(target)) return;
                void Block(EventBase e) { e.StopImmediatePropagation(); target.focusController?.IgnoreEvent(e); }
                target.RegisterCallback<NavigationMoveEvent>(e => Block(e), TrickleDown.TrickleDown);
                target.RegisterCallback<NavigationSubmitEvent>(e => Block(e), TrickleDown.TrickleDown);
                target.RegisterCallback<NavigationCancelEvent>(e => Block(e), TrickleDown.TrickleDown);
            }
            Register(root);
            // Panel kökü: root panele bağlandığında (OnEnable sırasında henüz bağlı olmayabilir)
            void RegisterPanelRoot() { var pr = root.panel?.visualTree; if (pr != null && pr != root) Register(pr); }
            if (root.panel != null) RegisterPanelRoot();
            root.RegisterCallback<AttachToPanelEvent>(_ => RegisterPanelRoot());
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

        // --- Sayfa geçmişi: menü dışı sayfalar (oyuncu, kulüp…) Open ile açılır, Back ile geri dönülür ---
        private readonly List<(Page page, string tab)> _history = new List<(Page, string)>();

        /// <summary>Menüde olmayan bir sayfayı (oyuncu detayı vb.) geçmişe ekleyerek açar.</summary>
        public void Open(Page page)
        {
            if (_current != null) _history.Add((_current, _currentTab));
            Show(page);
        }

        /// <summary>Menü sayfasını id ile açar ("squad", "competitions"…).</summary>
        public void ShowPage(string id)
        {
            var p = _pages.FirstOrDefault(x => x.Id == id);
            if (p != null) { _history.Clear(); Show(p); }
        }

        /// <summary>Kulüp kadrosu: kendi kulübümüzse Squad menüsü, değilse ClubSquadPage (geçmişe eklenir).</summary>
        public void OpenClub(Core.Model.Club club)
        {
            if (club == null) return;
            if (GameBootstrap.Instance.MyClub != null && club.Id == GameBootstrap.Instance.MyClub.Id) ShowPage("squad");
            else Open(new ClubSquadPage(club));
        }

        /// <summary>Bir önceki sayfaya döner (geçmiş boşsa Home).</summary>
        public void Back()
        {
            if (_history.Count == 0) { Show(_pages[0]); return; }
            var (p, t) = _history[_history.Count - 1];
            _history.RemoveAt(_history.Count - 1);
            Show(p, t);
        }

        private void BuildMenu()
        {
            _menu.Clear();
            foreach (var p in _pages)
            {
                var b = new Button(() => { _history.Clear(); Show(p); }) { name = "menu-" + p.Id };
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
            // Menü vurgusu: menü sayfasıysa kendisi; menü dışı sayfaysa (oyuncu detayı) açıldığı menü sayfası
            var menuPage = _pages.Contains(page) ? page : _history.Select(h => h.page).LastOrDefault(_pages.Contains);
            foreach (var b in _menu.Children()) b.EnableInClassList("active", menuPage != null && b.name == "menu-" + menuPage.Id);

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
            _brandSub.text = $"Season {w.Calendar.Season}";
            _dateLabel.text = w.Calendar.Today.ToString("ddd d MMM yyyy", UiCulture);
            bool hasEvent = w.Calendar.EventsOn(w.Calendar.Today).Any();
            _dateLabel.EnableInClassList("today-event", hasEvent);

            _readyDots.Clear();
            for (int s = 0; s < Core.Model.World.HumanSeats; s++)
            {
                var d = new VisualElement(); d.AddToClassList("ready-dot");
                d.EnableInClassList("ready", boot.Session.IsReady(s) && boot.Session.SeatOccupied[s]);
                d.tooltip = boot.Session.SeatOccupied[s] ? $"Seat {s + 1}: {(boot.Session.IsReady(s) ? "ready" : "waiting")}" : $"Seat {s + 1}: empty";
                _readyDots.Add(d);
            }
            bool waiting = boot.Session.IsReady(boot.LocalSeat) && boot.Session.SeatOccupied[boot.LocalSeat];
            _continueBtn.text = waiting ? "WAITING…" : "CONTINUE  ▶▶";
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
