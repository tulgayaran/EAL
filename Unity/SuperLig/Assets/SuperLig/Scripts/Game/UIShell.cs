using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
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
        private VisualElement _menu, _tabbar, _pageHost, _readyDots, _clubLogo;
        private Label _clubName, _managerName, _dateLabel, _brandSub;
        private Button _continueBtn;
        private TextField _search;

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
                new DraftPage(),
                new AuctionPage(),
                new AuctionPrepPage(),    // açık artırma öncesi: çakışma listesi + kredi sorusu
                new NegotiationPage(),
                new SigningPage(),        // pazarlık yerine doğrudan imza (GameConfig.DraftDirectSigning); ikisinden yalnızca biri görünür
                new HomePage(),
                new InboxPage(),
                new SquadPage(),
                new PlaceholderPage("tactics", "Tactics", "◈", "Overview"),
                new PlaceholderPage("staff", "Staff", "☺", "Overview", "Coaching Team", "Recruitment Team", "Medical Team", "Staff Search"),
                new PlaceholderPage("training", "Training", "⚑"),
                new SchedulePage(),
                new CompetitionsPage(),
                new ScoutingPage(),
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
            _clubLogo = root.Q<VisualElement>("club-logo");
            _clubName = root.Q<Label>("club-name");
            _managerName = root.Q<Label>("manager-name");
            _dateLabel = root.Q<Label>("date-label");
            _brandSub = root.Q<Label>("brand-sub");
            _continueBtn = root.Q<Button>("continue-btn");
            _continueBtn.clicked += OnContinue;
            var saveBtn = root.Q<Button>("save-btn"); var loadBtn = root.Q<Button>("load-btn");
            if (saveBtn != null) { saveBtn.clicked -= OnSave; saveBtn.clicked += OnSave; }
            if (loadBtn != null) { loadBtn.clicked -= OnLoad; loadBtn.clicked += OnLoad; loadBtn.SetEnabled(GameBootstrap.Instance != null && GameBootstrap.Instance.HasSave); }
            _search = root.Q<TextField>("search");
            if (_search != null)
            {
                _search.textEdition.placeholder = "Search players…";
                _search.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                    if (GameBootstrap.Instance?.World == null) return;
                    Open(new SearchPage(_search.value));
                    _search.SetValueWithoutNotify(""); _search.Blur();
                    e.StopPropagation();
                }, TrickleDown.TrickleDown);
            }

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

        private IntroScreen _intro;
        private SetupFlow _setup;

        private void Start()
        {
            // Akış: açılış (IntroScreen) → kurulum (SetupFlow: kaç menajer, kimlik, bütçe; dünya bu arada kurulur) → kabuk (GameReady)
            var boot = GameBootstrap.Instance;
            if (boot == null) { Debug.LogError("Sahnede GameBootstrap yok (SuperLig ▸ Sahneyi Kur)"); return; }
            if (boot.IsGameReady) OnGameReady(); else boot.GameReady += OnGameReady;
            if (!boot.skipIntro)
            {
                _intro = gameObject.AddComponent<IntroScreen>();
                // Kurulum ekranı varsa dünya daha sonra kurulur → açılış tuşla hemen kapanabilir; kurulum atlanıyorsa dünya hazır olana kadar bekler
                _intro.Begin(_doc.rootVisualElement, () => { _intro = null; StartSetup(); });
                if (!boot.skipSetup) _intro.SetWorldReady();
                else if (boot.World != null) _intro.SetWorldReady(); else boot.WorldReady += () => _intro?.SetWorldReady();
            }
            else StartSetup();
        }

        private void StartSetup()
        {
            var boot = GameBootstrap.Instance;
            if (boot.skipSetup) return;   // GameBootstrap varsayılanlarla kuruyor
            _setup = gameObject.AddComponent<SetupFlow>();
            _setup.Begin(_doc.rootVisualElement, data => { _setup = null; boot.FinishSetup(data); });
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
            if (GameBootstrap.Instance != null) GameBootstrap.Instance.GameReady -= OnGameReady;
            if (_continueBtn != null) _continueBtn.clicked -= OnContinue;
        }

        private void OnGameReady()
        {
            var s = GameBootstrap.Instance.Session;
            s.DayAdvanced -= OnDayAdvanced; s.DayAdvanced += OnDayAdvanced;
            s.ReadyChanged -= OnReadyChanged; s.ReadyChanged += OnReadyChanged;
            BuildMenu();
            RefreshTopbar();
            Show(StartPage());
            IntroScreen.FadeOutMusic(this);   // açılış müziği kurulum boyunca çaldı; oyun başlayınca söner
            if (s.OccupiedCount > 1) ShowHandover(GameBootstrap.Instance.LocalSeat);
        }

        /// <summary>Koltuğun açılış sayfası: draft listesi bekliyorsa Draft, açık artırma sürüyorsa Auction, yoksa Home.</summary>
        private Page StartPage()
        {
            var boot = GameBootstrap.Instance; var d = boot.World.Draft;
            if (d.Active && !d.Resolved)
            {
                if (d.Stage == DraftStage.Lists && !(d.Seats[boot.LocalSeat]?.Submitted ?? true)) return _pages.First(p => p.Id == "draft");
                if (d.Stage == DraftStage.AuctionPrep) return _pages.First(p => p.Id == "auction-prep");
                if (d.Stage == DraftStage.Auction) return _pages.First(p => p.Id == "auction");
                if (d.Stage == DraftStage.Negotiation && !(d.Seats[boot.LocalSeat]?.NegotiationDone ?? true)) return _pages.First(p => p.Id == DealPageId);
            }
            return _pages.First(p => p.Id == "home");
        }

        /// <summary>Draft'ın 3. evresinin sayfası: doğrudan imza (varsayılan) ya da pazarlık (GameConfig.DraftDirectSigning = false).</summary>
        private static string DealPageId => Core.Model.GameConfig.Current.DraftDirectSigning ? "signing" : "negotiation";

        /// <summary>Kredi sorusunu yanıtlamamış sıradaki koltuk (−1 = herkes yanıtladı).</summary>
        private int NextLoanSeat()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var d = boot.World.Draft;
            for (int i = 1; i <= Core.Model.World.HumanSeats; i++)
            {
                int k = (boot.LocalSeat + i) % Core.Model.World.HumanSeats;
                if (s.SeatOccupied[k] && !(d.Seats[k]?.LoanDecided ?? true)) return k;
            }
            return -1;
        }

        /// <summary>Kredi sorusu yanıtlandı: sıradaki yanıtlamamış koltuğa devir; herkes yanıtladıysa açık artırma açıldı → sırası kimdeyse ona.</summary>
        public void AfterLoanDecided()
        {
            var boot = GameBootstrap.Instance; var d = boot.World.Draft;
            BuildMenu(); RefreshTopbar();
            if (d.Stage == DraftStage.AuctionPrep)
            {
                int nx = NextLoanSeat();
                if (nx >= 0 && boot.Session.OccupiedCount > 1) SwitchSeat(nx); else Rebuild();
                return;
            }
            AfterAuctionMove();
        }

        /// <summary>Pazarlık/imza evresinde bitirmemiş sıradaki koltuk (−1 = herkes bitirdi).</summary>
        private int NextNegotiationSeat()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var d = boot.World.Draft;
            for (int i = 1; i <= Core.Model.World.HumanSeats; i++)
            {
                int k = (boot.LocalSeat + i) % Core.Model.World.HumanSeats;
                if (s.SeatOccupied[k] && !(d.Seats[k]?.NegotiationDone ?? true)) return k;
            }
            return -1;
        }

        /// <summary>Menajer pazarlığı bitirdi: sıradaki bitirmemiş koltuğa geç; herkes bitirdiyse draft kapandı → Home.</summary>
        public void AfterNegotiationDone()
        {
            var boot = GameBootstrap.Instance; var d = boot.World.Draft;
            BuildMenu(); RefreshTopbar();
            int nx = d.Active && d.Stage == DraftStage.Negotiation ? NextNegotiationSeat() : -1;
            if (nx >= 0 && boot.Session.OccupiedCount > 1) SwitchSeat(nx);
            else { _history.Clear(); Show(StartPage()); Rebuild(); if (!d.Active) Toast("Draft complete — squads are set, the season can begin"); }
        }

        /// <summary>Draft listesi gönderildi. Evre ilerlediyse (herkes gönderdi): açık artırma varsa sırası kimdeyse ona, atlandıysa (çakışma yok)
        /// koltuk sırasına göre ilk bitirmemiş menajere devir perdesi — eskiden açık artırma bunu yapıyordu, atlanınca 2. menajer kendi pazarlığına kalıyordu.</summary>
        public void AfterListSubmitted()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var d = boot.World.Draft;
            BuildMenu(); RefreshTopbar();
            if (d.Active && !d.Resolved && s.OccupiedCount > 1)
            {
                if (d.Stage == DraftStage.AuctionPrep)
                {
                    int first = -1;
                    for (int k = 0; k < Core.Model.World.HumanSeats; k++) if (s.SeatOccupied[k] && !(d.Seats[k]?.LoanDecided ?? true)) { first = k; break; }
                    if (first >= 0 && first != boot.LocalSeat) { SwitchSeat(first); return; }
                }
                if (d.Stage == DraftStage.Auction && d.AuctionTurnSeat >= 0 && d.AuctionTurnSeat != boot.LocalSeat) { SwitchSeat(d.AuctionTurnSeat); return; }
                if (d.Stage == DraftStage.Negotiation)
                {
                    int first = -1;
                    for (int k = 0; k < Core.Model.World.HumanSeats; k++) if (s.SeatOccupied[k] && !(d.Seats[k]?.NegotiationDone ?? true)) { first = k; break; }
                    if (first >= 0 && first != boot.LocalSeat) { SwitchSeat(first); return; }
                }
            }
            if (d.Active && d.Stage == DraftStage.Lists) { Rebuild(); return; }   // diğerleri henüz göndermedi: sayfa yerinde kalır, üst düğme "HAND OVER TO …"
            _history.Clear(); Show(StartPage()); Rebuild();
        }

        /// <summary>Açık artırmada hamle gönderildi: sıra kimdeyse ona geç (sıcak koltuk); bitti ise sayfayı yenile.</summary>
        public void AfterAuctionMove()
        {
            var boot = GameBootstrap.Instance; var d = boot.World.Draft;
            BuildMenu(); RefreshTopbar();
            if (d.Stage == DraftStage.Auction && d.AuctionTurnSeat >= 0 && d.AuctionTurnSeat != boot.LocalSeat && boot.Session.OccupiedCount > 1) SwitchSeat(d.AuctionTurnSeat);
            else { _history.Clear(); Show(StartPage()); if (d.Stage != DraftStage.Auction) Toast("Auction finished — see your inbox"); }
        }

        public void RefreshTopbarPublic() { BuildMenu(); RefreshTopbar(); }

        // --- Kısa uyarı (komut reddi vb.): alt ortada 2,5 sn görünür ---
        private Label _toast;
        public void Toast(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (_toast == null) { _toast = new Label { pickingMode = PickingMode.Ignore }; _toast.AddToClassList("toast"); _doc.rootVisualElement.Add(_toast); }
            _toast.text = text; _toast.style.display = DisplayStyle.Flex; _toast.BringToFront();
            _toast.schedule.Execute(() => _toast.style.display = DisplayStyle.None).ExecuteLater(2500);
        }

        // --- Sıcak koltuk (test dönemi): menajerler aynı ekranda sırayla oynar; sıra değişince araya "devir" perdesi girer ---
        private VisualElement _handover;

        private void SwitchSeat(int seat)
        {
            var boot = GameBootstrap.Instance;
            boot.SetLocalSeat(seat);
            _history.Clear();
            RefreshTopbar();
            Show(StartPage());
            ShowHandover(seat);
        }

        /// <summary>Devir perdesi: kulüp renkleri, "sıra sende"; tuş/tık ile kalkar (diğer menajerin ekranını gizler).</summary>
        private void ShowHandover(int seat)
        {
            var boot = GameBootstrap.Instance; var club = boot.World.GetHumanClub(seat); if (club == null) return;
            _handover?.RemoveFromHierarchy();
            var ov = new VisualElement { name = "handover", focusable = true }; ov.AddToClassList("handover");
            var badge = new VisualElement(); badge.AddToClassList("setup-badge"); badge.style.width = 96; badge.style.height = 96;
            badge.style.backgroundColor = SetupFlow.ParseColor(club.PrimaryColor, Color.blue);
            var sec = SetupFlow.ParseColor(club.SecondaryColor, Color.white);
            badge.style.borderTopColor = badge.style.borderBottomColor = badge.style.borderLeftColor = badge.style.borderRightColor = sec;
            var bt = new Label(club.ShortName ?? "") { pickingMode = PickingMode.Ignore }; bt.AddToClassList("setup-badge-text"); bt.style.fontSize = 30; bt.style.color = sec; badge.Add(bt);
            ov.Add(badge);
            var t = new Label(club.Name.ToUpperInvariant()); t.AddToClassList("handover-title"); t.style.color = SetupFlow.ParseColor(club.PrimaryColor, Color.white); ov.Add(t);
            var m = new Label($"{club.ManagerName} — it's your turn"); m.AddToClassList("handover-sub"); ov.Add(m);
            var d = new Label(boot.World.Calendar.Today.ToString("dddd d MMMM yyyy", UiCulture)); d.AddToClassList("handover-date"); ov.Add(d);
            var b = new Button(HideHandover) { text = "TAKE OVER  ▶" }; b.AddToClassList("setup-btn"); b.style.marginTop = 26; ov.Add(b);
            ov.RegisterCallback<KeyDownEvent>(e => { HideHandover(); e.StopPropagation(); }, TrickleDown.TrickleDown);
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => ov.Focus()).ExecuteLater(30);
            _handover = ov;
        }

        private void HideHandover() { _handover?.RemoveFromHierarchy(); _handover = null; }

        // --- Onay penceresi (FM'deki "Scout Player" gibi): başlık, soru, açıklama, YES / NO; Esc = No ---
        private VisualElement _modal;
        public void Confirm(string title, string question, string body, Action onYes, string yes = "Yes", string no = "No")
        {
            _modal?.RemoveFromHierarchy();
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card");
            var t = new Label(title); t.AddToClassList("modal-title"); card.Add(t);
            var q = new Label(question); q.AddToClassList("modal-question"); card.Add(q);
            if (!string.IsNullOrEmpty(body)) { var b = new Label(body); b.AddToClassList("modal-body"); card.Add(b); }
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions");
            var yb = new Button(() => { HideModal(); onYes?.Invoke(); }) { text = yes }; yb.AddToClassList("setup-btn"); yb.AddToClassList("compact"); row.Add(yb);
            var nb = new Button(HideModal) { text = no }; nb.AddToClassList("tool-btn"); nb.style.marginLeft = 10; nb.style.height = 32; nb.style.paddingLeft = 18; nb.style.paddingRight = 18; row.Add(nb);
            card.Add(row);
            ov.Add(card);
            ov.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { HideModal(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            ov.RegisterCallback<ClickEvent>(e => { if (e.target == ov) HideModal(); });   // kartın dışına tık = No
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => ov.Focus()).ExecuteLater(30);
            _modal = ov;
        }
        private void HideModal() { _modal?.RemoveFromHierarchy(); _modal = null; }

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
            if (_history.Count == 0) { Show(_pages.First(p => p.Id == "home")); return; }
            var (p, t) = _history[_history.Count - 1];
            _history.RemoveAt(_history.Count - 1);
            Show(p, t);
        }

        /// <summary>Draft sayfası yalnızca liste evresinde, Auction yalnızca açık artırma evresinde görünür.</summary>
        private bool PageVisible(Page p)
        {
            var d = GameBootstrap.Instance?.World?.Draft;
            bool on = d != null && d.Active && !d.Resolved;
            if (p.Id == "draft") return on && d.Stage == DraftStage.Lists;
            if (p.Id == "auction") return on && d.Stage == DraftStage.Auction;
            if (p.Id == "auction-prep") return on && d.Stage == DraftStage.AuctionPrep;
            if (p.Id == "negotiation" || p.Id == "signing") return on && d.Stage == DraftStage.Negotiation && p.Id == DealPageId;
            return true;
        }

        private void BuildMenu()
        {
            _menu.Clear();
            foreach (var p in _pages)
            {
                if (!PageVisible(p)) continue;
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
            if (club != null && _clubLogo != null)
            {
                _clubLogo.style.backgroundColor = SetupFlow.ParseColor(club.PrimaryColor, new Color(0.47f, 0.16f, 0.27f));
                var sec = SetupFlow.ParseColor(club.SecondaryColor, Color.white);
                _clubLogo.style.borderTopColor = _clubLogo.style.borderBottomColor = _clubLogo.style.borderLeftColor = _clubLogo.style.borderRightColor = sec;
            }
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
            var draft = w.Draft;
            bool draftOn = draft.Active && !draft.Resolved;
            bool listPending = draftOn && draft.Stage == DraftStage.Lists && !(draft.Seats[boot.LocalSeat]?.Submitted ?? true);
            bool prePicks = listPending && draft.Seats[boot.LocalSeat].Phase == DraftPhase.PrePicks;
            string text; bool dim;
            if (prePicks) { text = "DRAFT: SUBMIT YOUR PICKS"; dim = true; }
            else if (listPending) { text = "SUBMIT YOUR DRAFT LIST"; dim = true; }
            else if (draftOn && draft.Stage == DraftStage.Lists) { int nx = NextListSeat(); text = nx >= 0 ? $"HAND OVER TO {w.GetHumanClub(nx)?.ShortName}  ▶" : "WAITING…"; dim = nx < 0; }
            else if (draftOn && draft.Stage == DraftStage.AuctionPrep)
            {
                bool done = draft.Seats[boot.LocalSeat]?.LoanDecided ?? true;
                int nx = NextLoanSeat();
                text = !done ? "AUCTION: ANSWER THE LOAN QUESTION" : nx >= 0 ? $"HAND OVER TO {w.GetHumanClub(nx)?.ShortName}  ▶" : "WAITING…"; dim = !done || nx < 0;
            }
            else if (draftOn && draft.Stage == DraftStage.Auction)
            {
                bool my = draft.AuctionTurnSeat == boot.LocalSeat;
                text = my ? "AUCTION: YOUR TURN" : $"HAND OVER TO {w.GetHumanClub(draft.AuctionTurnSeat)?.ShortName}  ▶"; dim = my;
            }
            else if (draftOn && draft.Stage == DraftStage.Negotiation)
            {
                bool done = draft.Seats[boot.LocalSeat]?.NegotiationDone ?? true;
                int nx = NextNegotiationSeat();
                text = !done ? (DealPageId == "signing" ? "SIGNING: SUBMIT FIRST" : "NEGOTIATIONS: FINISH FIRST") : nx >= 0 ? $"HAND OVER TO {w.GetHumanClub(nx)?.ShortName}  ▶" : "WAITING…"; dim = !done || nx < 0;
            }
            else { text = waiting ? "WAITING…" : "CONTINUE  ▶▶"; dim = waiting; }
            _continueBtn.text = text;
            _continueBtn.EnableInClassList("waiting", dim);
            _continueBtn.tooltip = draftOn ? "The season starts when the draft is resolved" : "";
        }

        // ---------- Hızlı kaydet / yükle (test dönemi) ----------
        private void OnSave()
        {
            var boot = GameBootstrap.Instance;
            var path = boot.SaveGameToFile();
            Toast(path != null ? "Saved: " + path : "Nothing to save");
            var loadBtn = _doc.rootVisualElement.Q<Button>("load-btn"); if (loadBtn != null) loadBtn.SetEnabled(boot.HasSave);
        }

        private void OnLoad()
        {
            var boot = GameBootstrap.Instance;
            if (!boot.LoadGameFromFile()) { Toast("No save found or load failed (see Console)"); return; }
            _history.Clear();
            OnGameReady();
            Toast("Loaded: " + boot.SavePath);
        }

        /// <summary>Kurulum ekranındaki "LOAD SAVED GAME": kurulumu atlayıp kaydı açar.</summary>
        public void LoadFromSetup()
        {
            var boot = GameBootstrap.Instance;
            if (!boot.LoadGameFromFile()) { Toast("Load failed (see Console)"); return; }
            if (_setup != null) { _setup.Cancel(); _setup = null; }
            OnGameReady();
        }

        /// <summary>Liste evresinde listesi gönderilmemiş sıradaki koltuk (−1 = herkes gönderdi).</summary>
        private int NextListSeat()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var d = boot.World.Draft;
            for (int i = 1; i <= Core.Model.World.HumanSeats; i++)
            {
                int k = (boot.LocalSeat + i) % Core.Model.World.HumanSeats;
                if (s.SeatOccupied[k] && !(d.Seats[k]?.Submitted ?? true)) return k;
            }
            return -1;
        }

        private void OnContinue()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var d = boot.World.Draft;
            if (d.Active && !d.Resolved)
            {
                // Draft sürerken gün ilerlemez; düğme sıcak koltukta devir işi görür
                if (d.Stage == DraftStage.Lists)
                {
                    if (!(d.Seats[boot.LocalSeat]?.Submitted ?? true)) { ShowPage("draft"); Toast(d.Seats[boot.LocalSeat].Phase == DraftPhase.PrePicks ? "Submit your own picks first" : "Submit your draft list first"); return; }
                    int nx = NextListSeat();
                    if (nx >= 0 && s.OccupiedCount > 1) SwitchSeat(nx); else Toast("Waiting for the other managers");
                    return;
                }
                if (d.Stage == DraftStage.AuctionPrep)
                {
                    if (!(d.Seats[boot.LocalSeat]?.LoanDecided ?? true)) { ShowPage("auction-prep"); Toast("Answer the loan question first"); return; }
                    int nx = NextLoanSeat();
                    if (nx >= 0 && s.OccupiedCount > 1) SwitchSeat(nx); else Toast("Waiting for the other managers");
                    return;
                }
                if (d.Stage == DraftStage.Auction)
                {
                    if (d.AuctionTurnSeat == boot.LocalSeat) { ShowPage("auction"); Toast("Your turn — raise or pass on the Auction page"); }
                    else if (d.AuctionTurnSeat >= 0) SwitchSeat(d.AuctionTurnSeat);
                    return;
                }
                if (d.Stage == DraftStage.Negotiation)
                {
                    if (!(d.Seats[boot.LocalSeat]?.NegotiationDone ?? true)) { ShowPage(DealPageId); Toast(DealPageId == "signing" ? "Submit your signings first" : "Finish your negotiations first"); return; }
                    int nx = NextNegotiationSeat();
                    if (nx >= 0 && s.OccupiedCount > 1) SwitchSeat(nx); else Toast("Waiting for the other managers");
                    return;
                }
            }
            if (s.IsReady(boot.LocalSeat)) { boot.Send(new CancelContinueCommand()); RefreshTopbar(); return; }
            boot.Send(new ContinueCommand());   // herkes hazırsa gün burada ilerler (DayAdvanced)
            // Sıcak koltuk: sıradaki hazır olmayan menajere geç (gün ilerlediyse hepsi sıfırlandı → ilk koltuk)
            int next = s.NextUnreadySeat(boot.LocalSeat);
            if (next >= 0 && next != boot.LocalSeat && s.OccupiedCount > 1) SwitchSeat(next);
            else RefreshTopbar();
        }

        private void OnReadyChanged(int seat, bool ready) => RefreshTopbar();

        private void OnDayAdvanced(Core.Model.World w)
        {
            RefreshTopbar();
            Rebuild();
        }
    }
}
