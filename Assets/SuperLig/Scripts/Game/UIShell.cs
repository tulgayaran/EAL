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
        private VisualElement _sidebar, _topbar;
        private Label _clubName, _managerName, _dateLabel, _brandSub, _netLabel;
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
                new MatchDayPage(),       // günün maçları + ilgili lig tablosu; yalnızca maç olan günlerde görünür (maç günü akışının ilk adımı)
                new InboxPage(),
                new SquadPage(),
                new TacticsPage(),        // diziliş + kadro (saha 24 yer, yedekler, tablo); stil/talimatlar sonra
                new TrainingPage(),       // bir sonraki maça kadar tek plan: 10 dilim + yoğunluk
                new SchedulePage(),
                new CompetitionsPage(),
                new ScoutingPage(),
                new TransfersPage(),      // pencere durumu + transfer hareketleri (boş) + kısa liste; Clauses sekmesi madde sistemiyle
                new FinancesPage(),       // Summary + Debt and Loans dolu; diğer sekmeler finans sistemiyle
            });
        }

        private void OnEnable()
        {
            ApplyScale();
            var root = _doc.rootVisualElement;
            _menu = root.Q<VisualElement>("menu");
            _sidebar = root.Q<VisualElement>("sidebar"); _topbar = root.Q<VisualElement>("topbar");
            _tabbar = root.Q<VisualElement>("tabbar");
            _pageHost = root.Q<VisualElement>("page-host");
            _readyDots = root.Q<VisualElement>("ready-dots");
            _clubLogo = root.Q<VisualElement>("club-logo");
            _clubName = root.Q<Label>("club-name");
            _managerName = root.Q<Label>("manager-name");
            _dateLabel = root.Q<Label>("date-label");
            _brandSub = root.Q<Label>("brand-sub");
            var verLabel = root.Q<Label>("version"); if (verLabel != null) verLabel.text = "version " + SuperLig.Core.Net.NetProtocol.GameVersion;   // tek kaynak: NetProtocol.GameVersion (UXML'deki metin yedek)
            _continueBtn = root.Q<Button>("continue-btn");
            _continueBtn.clicked += OnContinue;
            _instantBtn = root.Q<Button>("instant-btn"); _seasonBtn = root.Q<Button>("season-btn");   // geçici deneme düğmeleri (otomatik oynatma)
            if (_instantBtn != null) { _instantBtn.clicked -= OnInstant; _instantBtn.clicked += OnInstant; }
            if (_seasonBtn != null) { _seasonBtn.clicked -= OnRunSeason; _seasonBtn.clicked += OnRunSeason; }
            var saveBtn = root.Q<Button>("save-btn"); var loadBtn = root.Q<Button>("load-btn");
            if (saveBtn != null) { saveBtn.clicked -= OnSave; saveBtn.clicked += OnSave; }
            if (loadBtn != null) { loadBtn.clicked -= OnLoad; loadBtn.clicked += OnLoad; loadBtn.SetEnabled(GameBootstrap.Instance != null && GameBootstrap.Instance.HasSave); }
            var quitBtn = root.Q<Button>("quit-btn");
            if (quitBtn != null) { quitBtn.clicked -= OnQuit; quitBtn.clicked += OnQuit; }
            _search = root.Q<TextField>("search");
            if (_search != null)
            {
                _search.textEdition.placeholder = "Search players or teams…";
                _search.textEdition.hidePlaceholderOnFocus = true;   // imleç girince yer tutucu yazı silinsin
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
            ApplyStylesToPanelRoot(root);
            HookDropdownMenus(root);
            if (debugPointer) SetupPointerDebug(root);
        }

        /// <summary>Açılır liste penceresinin en dar genişliği (mantıksal px); pencere alanın genişliğini ve en uzun satırı esas alır, bu yalnızca alt sınırdır.</summary>
        public const float DropdownMenuMinWidth = 60f;
        /// <summary>En uzun satırın ölçülen genişliğine eklenen pay (px): yuvarlama ve yazı kenarı için.</summary>
        public const float DropdownMenuSlack = 6f;

        /// <summary>
        /// Açılır listelerin penceresi (GenericDropdownMenu) açılınca düzeltilir: kaydırma çubukları kapatılır (ScrollView bunları satır içi biçemle gösterdiği için
        /// USS yetmez), içerik yalnızca dikey akar (yatay taşma yok) ve pencerenin eni = max(alanın eni, en uzun satır, DropdownMenuMinWidth) — dar alanda satırlar
        /// kesilmez, geniş pencere de açılmaz. Pencere basışta açıldığı için bir sonraki karede yakalanır; herhangi bir DropdownField'a basış yeter (tek yerden, bütün sayfalar için).
        /// </summary>
        private void HookDropdownMenus(VisualElement root)
        {
            root.RegisterCallback<PointerDownEvent>(e =>
            {
                var ve = e.target as VisualElement; if (ve == null) return;
                var dd = ve as DropdownField ?? ve.GetFirstAncestorOfType<DropdownField>(); if (dd == null) return;
                float fieldW = dd.resolvedStyle.width;
                root.schedule.Execute(() => FixDropdownMenu(fieldW)).ExecuteLater(1);
                root.schedule.Execute(() => FixDropdownMenu(fieldW)).ExecuteLater(40);
            }, TrickleDown.TrickleDown);
        }

        private void FixDropdownMenu(float fieldWidth)
        {
            var pr = _doc.rootVisualElement.panel?.visualTree; if (pr == null) return;
            var menu = pr.Q(className: "unity-base-dropdown"); if (menu == null) return;
            var sv = menu.Q<ScrollView>();
            if (sv != null)
            {
                sv.mode = ScrollViewMode.Vertical;
                sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                sv.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            }
            var outer = menu.Q(className: "unity-base-dropdown__container-outer");
            if (outer != null)
            {
                float field = float.IsNaN(fieldWidth) ? 0 : fieldWidth;
                float want = Mathf.Max(DropdownMenuMinWidth, Mathf.Max(field, MenuContentWidth(menu, outer)));
                outer.style.width = want; outer.style.minWidth = want; outer.style.maxWidth = want;
            }
        }

        /// <summary>En uzun satırın sığdığı pencere eni: yazının ölçüsü + işaret kutusu + satırın ve pencerenin iç/dış boşlukları + DropdownMenuSlack. Ölçülemezse 0.</summary>
        private static float MenuContentWidth(VisualElement menu, VisualElement outer)
        {
            float row = 0;
            menu.Query(className: "unity-base-dropdown__item").ForEach(item =>
            {
                var lbl = item.Q<Label>(className: "unity-base-dropdown__label") ?? item.Q<Label>();
                if (lbl == null || string.IsNullOrEmpty(lbl.text)) return;
                var size = lbl.MeasureTextSize(lbl.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                if (float.IsNaN(size.x) || size.x <= 0) return;
                var s = item.resolvedStyle; var l = lbl.resolvedStyle;
                float w = size.x + s.paddingLeft + s.paddingRight + s.marginLeft + s.marginRight + s.borderLeftWidth + s.borderRightWidth
                        + l.marginLeft + l.marginRight + l.paddingLeft + l.paddingRight;
                var ck = item.Q(className: "unity-base-dropdown__checkmark");
                if (ck != null) { var c = ck.resolvedStyle; w += (float.IsNaN(c.width) ? 0 : c.width) + c.marginLeft + c.marginRight; }
                if (w > row) row = w;
            });
            if (row <= 0) return 0;
            var o = outer.resolvedStyle;
            float frame = o.borderLeftWidth + o.borderRightWidth + o.paddingLeft + o.paddingRight;
            var inner = menu.Q(className: "unity-base-dropdown__container-inner");
            if (inner != null) { var i = inner.resolvedStyle; frame += i.paddingLeft + i.paddingRight + i.borderLeftWidth + i.borderRightWidth; }
            return row + frame + DropdownMenuSlack;
        }

        /// <summary>
        /// Bizim biçem sayfamızı (MainShell.uss) panelin en üst köküne de yükler. Açılır listelerin pencereleri (DropdownField → GenericDropdownMenu) bizim kökün
        /// altına değil panelin köküne eklenir; oraya yalnızca Unity'nin açık renkli varsayılan teması ulaşıyordu. Kökte de yüklü olunca .unity-base-dropdown kuralları
        /// (koyu fon, kaydırma çubuğu yok) işler. Aynı sayfanın iki yerde yüklü olması zararsızdır (aynı kurallar).
        /// </summary>
        private static void ApplyStylesToPanelRoot(VisualElement root)
        {
            // UXML'deki <Style> sayfası UIDocument köküne ya da klonlanan ilk elemana takılı olabilir (sürüme göre) — ilk üç kademeyi tara
            void Collect(VisualElement e, int depth, List<StyleSheet> into)
            {
                for (int i = 0; i < e.styleSheets.count; i++) { var ss = e.styleSheets[i]; if (ss != null && !into.Contains(ss)) into.Add(ss); }
                if (depth <= 0) return;
                foreach (var c in e.Children()) Collect(c, depth - 1, into);
            }
            void Apply()
            {
                var pr = root.panel?.visualTree; if (pr == null || pr == root) return;
                var sheets = new List<StyleSheet>(); Collect(root, 2, sheets);
                foreach (var ss in sheets) if (!pr.styleSheets.Contains(ss)) pr.styleSheets.Add(ss);
            }
            if (root.panel != null) Apply();
            root.RegisterCallback<AttachToPanelEvent>(_ => Apply());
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
            if (GameBootstrap.IntroEnabled)   // açılış ekranı kod sabitiyle açılıp kapanır (şimdilik kapalı: doğrudan ana menü)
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
            if (_autoRun != 0) AutoRunTick();
        }

        // =====================================================================
        // Geçici deneme düğmeleri: INSTANT RESULT (sıradaki maç gününü anında oynat, ertesi gün dur) · RUN SEASON (sezon maçları bitene kadar; tekrar tıklayınca durur)
        // Otomatik oynatma kipinde (AutoPlayCommand) insan kulüplerinin kadrosunu da yapay zekâ kurar, CONTINUE kilitsiz ilerler; gün sonu maçları arka planda oynanır (DayEndPending), her kare bir gün gönderilir.
        // Yalnız tek oyuncu (oturum bayrağı kayda / anlık görüntüye girmez).
        // =====================================================================
        private Button _instantBtn, _seasonBtn;
        private int _autoRun;                 // 0 kapalı · 1 INSTANT RESULT · 2 RUN SEASON
        private System.DateTime? _autoTarget; // INSTANT RESULT: oynanacak maç günü
        private int _autoWaitDay = -1, _autoDays, _autoMatches;

        private void OnInstant() { if (_autoRun != 0) StopAutoRun(false); else StartAutoRun(1); }
        private void OnRunSeason() { if (_autoRun != 0) StopAutoRun(false); else StartAutoRun(2); }

        private void StartAutoRun(int mode)
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; var w = boot?.World; if (s == null || w == null) return;
            if (boot.Networked) { Toast("Test tools work in single-player games only."); return; }
            if (w.Draft != null && w.Draft.Active && !w.Draft.Resolved) { Toast("Finish the draft first."); return; }
            if (s.DayEndPending) { Toast("The day is still being processed — try again in a moment."); return; }
            if (_current is MatchPage) { Toast("Leave the match screen first."); return; }
            if (mode == 1) { _autoTarget = s.NextMatchDate(); if (_autoTarget == null) { Toast("No matches left to play."); return; } }
            else if (!s.SeasonMatchesLeft) { Toast("The season is complete — no matches left."); return; }
            var r = boot.Send(new AutoPlayCommand { On = true }); if (!r.Ok) { Toast(r.Message); return; }
            _autoRun = mode; _autoWaitDay = -1; _autoDays = 0; _autoMatches = s.AllMatches().Count(m => m.Played);
            Toast(mode == 1 ? $"Playing the matches of {_autoTarget:d MMM} — AI picks every squad" : "Running the season — click STOP to halt");
            RefreshAutoButtons();
        }

        private void AutoRunTick()
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; if (s == null) { _autoRun = 0; RefreshAutoButtons(); return; }
            if (s.DayEndPending) return;   // günün maçları arka planda sürüyor (PumpDayEnd bitirince gün ilerler)
            int day = s.World.Calendar.DayIndex;
            if (_autoWaitDay == day) { Toast("Could not advance the day — stopped."); StopAutoRun(false); return; }   // CONTINUE günü ilerletmedi
            bool done = _autoRun == 1 ? (_autoTarget == null || s.World.Calendar.Today.Date > _autoTarget.Value.Date) : !s.SeasonMatchesLeft;
            if (done || _autoDays >= 420) { StopAutoRun(true); return; }
            _autoWaitDay = day; _autoDays++;
            var r = boot.Send(new ContinueCommand());
            if (!r.Ok) { Toast(r.Message); StopAutoRun(false); return; }
            if (!s.DayEndPending && s.World.Calendar.DayIndex == day) { Toast("Could not advance the day — stopped."); StopAutoRun(false); }
        }

        private void StopAutoRun(bool finished)
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; int mode = _autoRun; _autoRun = 0;
            if (s != null && s.AutoPlay) boot.Send(new AutoPlayCommand { On = false });
            RefreshAutoButtons();
            if (s == null) return;
            int played = s.AllMatches().Count(m => m.Played) - _autoMatches;
            SuperLig.Core.Sim.Match myMatch = null;
            if (mode == 1 && finished && _autoTarget != null)
            {
                var club = boot.MyClub; myMatch = club == null ? null : s.MatchesOn(_autoTarget.Value).FirstOrDefault(m => m.Played && (m.HomeClubId == club.Id || m.AwayClubId == club.Id));
                if (myMatch == null) Toast($"{played} matches played on {_autoTarget:d MMM} — you had no match that day");
            }
            else if (mode == 2) Toast(finished ? $"Season complete — {played} matches in {_autoDays} days" : $"Stopped after {_autoDays} days ({played} matches)");
            RefreshTopbar(); Rebuild();
            if (myMatch != null)
            {   // INSTANT RESULT: kendi maçımın maç sonu ekranı (gün sonu raporundan; canlı maçtaki pencerenin aynısı, OK ile kapanır)
                var rep = s.LastReport(myMatch.Key);
                if (rep != null) MatchPage.ShowReport(myMatch, rep, null);
                else Toast($"Instant result: {boot.World.GetClub(myMatch.HomeClubId)?.Name} {myMatch.HomeGoals}-{myMatch.AwayGoals} {boot.World.GetClub(myMatch.AwayClubId)?.Name}  ·  {played} matches played");
            }
        }

        private void RefreshAutoButtons()
        {
            if (_instantBtn != null) { _instantBtn.text = _autoRun == 1 ? "STOP  ■" : "INSTANT RESULT"; _instantBtn.EnableInClassList("running", _autoRun == 1); _instantBtn.SetEnabled(_autoRun != 2); }
            if (_seasonBtn != null) { _seasonBtn.text = _autoRun == 2 ? $"STOP  ■  ({_autoDays} d)" : "RUN SEASON"; _seasonBtn.EnableInClassList("running", _autoRun == 2); _seasonBtn.SetEnabled(_autoRun != 1); }
            if (_continueBtn != null) _continueBtn.SetEnabled(_autoRun == 0);
        }

        private void OnDisable()
        {
            var boot = GameBootstrap.Instance;
            if (boot != null) { boot.GameReady -= OnGameReady; boot.SessionReplaced -= OnSessionReplaced; boot.RemoteApplied -= OnRemoteApplied; boot.LobbyChanged -= OnLobbyChanged; boot.NetDisconnected -= OnNetDisconnected; }
            if (_continueBtn != null) _continueBtn.clicked -= OnContinue;
        }

        private void OnGameReady()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session;
            s.DayAdvanced -= OnDayAdvanced; s.DayAdvanced += OnDayAdvanced;
            s.ReadyChanged -= OnReadyChanged; s.ReadyChanged += OnReadyChanged;
            s.MatchReadyChanged -= OnMatchReadyChanged; s.MatchReadyChanged += OnMatchReadyChanged;
            boot.SessionReplaced -= OnSessionReplaced; boot.SessionReplaced += OnSessionReplaced;
            boot.RemoteApplied -= OnRemoteApplied; boot.RemoteApplied += OnRemoteApplied;
            boot.LobbyChanged -= OnLobbyChanged; boot.LobbyChanged += OnLobbyChanged;
            boot.NetDisconnected -= OnNetDisconnected; boot.NetDisconnected += OnNetDisconnected;
            var saveBtn = _doc.rootVisualElement.Q<Button>("save-btn"); var loadBtn = _doc.rootVisualElement.Q<Button>("load-btn");
            if (saveBtn != null) { saveBtn.SetEnabled(boot.CanSave); saveBtn.tooltip = boot.CanSave ? "Save the game (named file)" : "Only the host can save"; }
            if (loadBtn != null) { loadBtn.SetEnabled(boot.CanSave && boot.HasSave); loadBtn.tooltip = boot.Net == GameBootstrap.NetMode.Client ? "Only the host can load" : "Load a saved game"; }
            _lastStage = s.World.Draft.Stage; _lastTurn = s.World.Draft.AuctionTurnSeat;
            BuildMenu();
            RefreshTopbar();
            Show(StartPage());
            IntroScreen.FadeOutMusic(this);   // açılış müziği kurulum boyunca çaldı; oyun başlayınca söner
            if (boot.HotSeat) ShowHandover(boot.LocalSeat);
        }

        /// <summary>İstemci yeniden eşitlendi (yeni anlık görüntü) ya da host kayıt yükledi: olaylar yeni oturuma bağlanır, kabuk yeniden çizilir.</summary>
        private void OnSessionReplaced()
        {
            if (!GameBootstrap.Instance.IsGameReady) return;   // kurulum sürerken yeniden bağlanma: lobi sürer, kabuk henüz yok
            _history.Clear();
            OnGameReady();
            if (GameBootstrap.Instance.Net == GameBootstrap.NetMode.Client) Toast("Synchronised with the host");
        }

        // --- Ağ: başka koltuktan gelen komut uygulandı → bir sonraki karede (olay dağıtımı dışında) yenile; evre/sıra değiştiyse açılış sayfasına ---
        private bool _remoteDirty;
        private DraftStage _lastStage; private int _lastTurn = -1;

        private void OnRemoteApplied(int seat, Command cmd)
        {
            if (_remoteDirty) return;
            _remoteDirty = true;
            _doc.rootVisualElement.schedule.Execute(() =>
            {
                _remoteDirty = false;
                var boot = GameBootstrap.Instance; if (boot?.World == null || _current == null) return;
                var d = boot.World.Draft;
                bool stageChanged = d.Stage != _lastStage, turnChanged = d.Stage == DraftStage.Auction && d.AuctionTurnSeat != _lastTurn;
                _lastStage = d.Stage; _lastTurn = d.AuctionTurnSeat;
                BuildMenu(); RefreshTopbar();
                if (stageChanged) { _history.Clear(); Show(StartPage()); Toast(StageToast(d)); }
                else if (turnChanged) { if (d.AuctionTurnSeat == boot.LocalSeat) { Show(StartPage()); Toast("Auction: your turn"); } else Rebuild(); }
                else if (cmd is MatchReadyCommand && TryStartMatch()) { }   // son menajer de GO TO MATCH dedi: maç ekranı herkeste birlikte açılır
                else if (_current is MatchPage) { }   // maç ekranı kendi yeniler (komutları ve ilerlemeyi her karede okur); ağdan gelen her komutta yeniden kurulmasın — duraklatılmışken 0-0 0' görünüyor, görünüm sıfırlanıyordu
                else if (cmd is DraftToggleCommand && PlayerCols.DraftChanged != null) PlayerCols.DraftChanged();   // başka menajerin + ADD / − REMOVE'u: liste yerinde yenilenir (sayfa yeniden kurulunca herkesin listesi başa kayıyordu)
                else if (cmd is DraftToggleCommand && cmd.Seat != boot.LocalSeat && (_current is SearchPage || _current is ScoutingPage)) { }   // başkasının seçimi benim arama / scouting listemi değiştirmez: kaydırma yerinde kalsın
                else if (cmd.Seat != boot.LocalSeat && !AffectsOthers(cmd)) { }   // başkasının kendi kulübüne ait komutu (kadro, taktik, antrenman, kısa liste, bilet…) benim sayfamı değiştirmez: yeniden kurulmaz — gelen kutusunda okunan mesaj, listelerin kaydırması yerinde kalır
                else Rebuild();
            });
        }

        /// <summary>Başka koltuğun komutu benim ekranımda görünen bir şeyi değiştirir mi? Yalnızca kulüpler arası / paylaşılan durum: draft (liste teslimi, açık artırma teklifi, pazarlık, imza, kiralık kararı),
        /// transfer teklifi / geri çekme, hazırlık maçı teklifi. Gün ilerlemesi DayAdvanced ile, hazır noktaları üst şeritle, maç ekranı kendi döngüsüyle yenilenir.</summary>
        private static bool AffectsOthers(Command cmd) =>
            cmd is DraftSubmitCommand || cmd is DraftPicksSubmitCommand || cmd is AuctionBidCommand || cmd is NegotiateOfferCommand || cmd is NegotiateDropCommand || cmd is NegotiationDoneCommand
            || cmd is SignSubmitCommand || cmd is LoanDecideCommand || cmd is TransferOfferCommand || cmd is TransferWithdrawCommand || cmd is FriendlyCommand || cmd is SetupClubCommand || cmd is SetManagerNameCommand || cmd is SetupDoneCommand;

        private static string StageToast(DraftState d)
        {
            if (!d.Active || d.Resolved) return "Draft complete — squads are set, the season can begin";
            switch (d.Stage)
            {
                case DraftStage.AuctionPrep: return "All lists are in — answer the loan question";
                case DraftStage.Auction: return "The auction has started";
                case DraftStage.Negotiation: return DealPageId == "signing" ? "Signing stage: pick your contracts" : "Negotiation stage";
                case DraftStage.Lists: return "Lists reopened — check your draft list";
                default: return null;
            }
        }

        private void OnLobbyChanged() => RefreshTopbar();

        /// <summary>İstemci: host bağlantısı koptu → yeniden bağlanma penceresi (aynı kimlikle aynı koltuk, yeni anlık görüntü).</summary>
        private void OnNetDisconnected()
        {
            RefreshTopbar();
            Confirm("Connection lost", "The connection to the host was lost.", "Reconnect with the same seat? (The host must still be running.)", () =>
            {
                Toast("Reconnecting…");
                GameBootstrap.Instance.Reconnect(err => { if (err != null) { Toast(err); OnNetDisconnected(); } });
            }, "Reconnect", "Stay offline");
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
                if (nx >= 0 && boot.HotSeat) SwitchSeat(nx); else Rebuild();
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
            if (nx >= 0 && boot.HotSeat) SwitchSeat(nx);
            else { _history.Clear(); Show(StartPage()); Rebuild(); if (!d.Active) Toast("Draft complete — squads are set, the season can begin"); }
        }

        /// <summary>Draft listesi gönderildi. Evre ilerlediyse (herkes gönderdi): açık artırma varsa sırası kimdeyse ona, atlandıysa (çakışma yok)
        /// koltuk sırasına göre ilk bitirmemiş menajere devir perdesi — eskiden açık artırma bunu yapıyordu, atlanınca 2. menajer kendi pazarlığına kalıyordu.</summary>
        public void AfterListSubmitted()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var d = boot.World.Draft;
            BuildMenu(); RefreshTopbar();
            if (d.Active && !d.Resolved && boot.HotSeat)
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
            if (d.Stage == DraftStage.Auction && d.AuctionTurnSeat >= 0 && d.AuctionTurnSeat != boot.LocalSeat && boot.HotSeat) SwitchSeat(d.AuctionTurnSeat);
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
            var badge = ClubLogos.Badge(club, 128, 36); badge.style.marginBottom = 10;   // amblem varsa resim, yoksa renkli harf rozeti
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
        public void Confirm(string title, string question, string body, Action onYes, string yes = "Yes", string no = "No", Action onNo = null)
        {
            _modal?.RemoveFromHierarchy();
            void No() { HideModal(); onNo?.Invoke(); }
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card");
            var t = new Label(title); t.AddToClassList("modal-title"); card.Add(t);
            var q = new Label(question); q.AddToClassList("modal-question"); card.Add(q);
            if (!string.IsNullOrEmpty(body)) { var b = new Label(body); b.AddToClassList("modal-body"); card.Add(b); }
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions");
            var yb = new Button(() => { HideModal(); onYes?.Invoke(); }) { text = yes }; yb.AddToClassList("setup-btn"); yb.AddToClassList("compact"); row.Add(yb);
            var nb = new Button(No) { text = no }; nb.AddToClassList("tool-btn"); nb.style.marginLeft = 10; nb.style.height = 32; nb.style.paddingLeft = 18; nb.style.paddingRight = 18; row.Add(nb);
            card.Add(row);
            ov.Add(card);
            ov.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { No(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            ov.RegisterCallback<ClickEvent>(e => { if (e.target == ov) No(); });   // kartın dışına tık = No
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => ov.Focus()).ExecuteLater(30);
            _modal = ov;
        }
        /// <summary>Bilgi penceresi (turnuva kuralları vb.): başlık, bölümler (küçük başlık + paragraf), CLOSE. Esc ya da dışarı tık kapatır.</summary>
        public void Info(string title, IEnumerable<(string head, string text)> sections)
        {
            _modal?.RemoveFromHierarchy();
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide");
            var t = new Label(title); t.AddToClassList("modal-title"); t.style.alignSelf = Align.Center; card.Add(t);
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.maxHeight = 560; scroll.style.flexShrink = 1;
            foreach (var (head, text) in sections)
            {
                if (!string.IsNullOrEmpty(head)) { var h = new Label(head); h.AddToClassList("modal-sec-head"); scroll.Add(h); }
                var b = new Label(text); b.AddToClassList("modal-sec-text"); scroll.Add(b);
            }
            card.Add(scroll);
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions"); row.style.marginTop = 14;
            var cb = new Button(HideModal) { text = "CLOSE" }; cb.AddToClassList("setup-btn"); cb.AddToClassList("compact"); row.Add(cb);
            card.Add(row);
            ov.Add(card);
            ov.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { HideModal(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            ov.RegisterCallback<ClickEvent>(e => { if (e.target == ov) HideModal(); });
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => ov.Focus()).ExecuteLater(30);
            _modal = ov;
        }

        /// <summary>Sayfaların kendi kartıyla açtığı pencere (hazırlık maçı vb.): Esc ya da dışarı tık kapatır; kart içeriği çağıranın.</summary>
        public void ShowModal(VisualElement card)
        {
            _modal?.RemoveFromHierarchy();
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            ov.Add(card);
            ov.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { HideModal(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            ov.RegisterCallback<ClickEvent>(e => { if (e.target == ov) HideModal(); });
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => ov.Focus()).ExecuteLater(30);
            _modal = ov;
        }
        public void CloseModal() => HideModal();

        private void HideModal() { _modal?.RemoveFromHierarchy(); _modal = null; }

        // --- Sayfa geçmişi: menü dışı sayfalar (oyuncu, kulüp…) Open ile açılır, Back ile geri dönülür ---
        private readonly List<(Page page, string tab)> _history = new List<(Page, string)>();

        /// <summary>Menüde olmayan bir sayfayı (oyuncu detayı vb.) geçmişe ekleyerek açar.</summary>
        public void Open(Page page, string tab = null)
        {
            if (_current != null) _history.Add((_current, _currentTab));
            Show(page, tab);
        }

        /// <summary>Menü sayfasını id ile açar ("squad", "competitions"…).</summary>
        public void ShowPage(string id, string tab = null)
        {
            var p = _pages.FirstOrDefault(x => x.Id == id);
            if (p != null) { _history.Clear(); Show(p, tab); }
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
            if (p.Id == "matchday") { var w = GameBootstrap.Instance?.World; var s = GameBootstrap.Instance?.Session; return !on && w != null && s != null && s.MatchesOn(w.Calendar.Today).Any(m => !m.Played); }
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
            SetChrome(!(page is MatchPage));
            // Menü vurgusu: menü sayfasıysa kendisi; menü dışı sayfaysa (oyuncu detayı) açıldığı menü sayfası
            var menuPage = _pages.Contains(page) ? page : _history.Select(h => h.page).LastOrDefault(_pages.Contains);
            foreach (var b in _menu.Children()) b.EnableInClassList("active", menuPage != null && b.name == "menu-" + menuPage.Id);

            var tabs = page.Tabs;
            _tabbar.Clear();
            _tabbar.EnableInClassList("hidden", tabs == null);
            if (tabs != null)
            {
                _currentTab = tab ?? (_pages.Contains(page) && _lastTab.TryGetValue(page.Id, out var lt) ? lt : tabs[0]);   // menü dışı sayfa (oyuncu) hep ilk sekmeyle açılır
                foreach (var t in tabs)
                {
                    var tb = new Button(() => Show(page, t)) { text = t };
                    tb.AddToClassList("tab"); tb.EnableInClassList("active", t == _currentTab);
                    _tabbar.Add(tb);
                }
                _lastTab[page.Id] = _currentTab;
            }
            else _currentTab = null;
            page.OnShow();
            Rebuild();
        }

        /// <summary>Geçerli sayfayı yeniden çizer (veri değişince).</summary>
        public void Rebuild()
        {
            if (_current == null || GameBootstrap.Instance?.World == null) return;
            // Kaydırma yerinde kalır: sayfadaki bütün kaydırma görünümlerinin (listelerin içindekiler dâhil) konumu belge sırasıyla saklanır, yeni sayfa yerleşince aynı sırayla geri yazılır —
            // ağdan gelen komut, gün ilerlemesi ya da yanıt sonrası yeniden kurulan sayfa başa kaymaz
            var offsets = _pageHost.Query<ScrollView>().ToList().Select(sv => sv.scrollOffset).ToList();
            _pageHost.Clear();
            _pageHost.Add(_current.Build(_currentTab));
            if (offsets.Count == 0 || offsets.All(o => o.sqrMagnitude < 0.01f)) return;
            var fresh = _pageHost.Query<ScrollView>().ToList();
            for (int i = 0; i < fresh.Count && i < offsets.Count; i++)
            {
                if (offsets[i].sqrMagnitude < 0.01f) continue;
                var sv = fresh[i]; var want = offsets[i]; int tries = 0;
                void Restore(GeometryChangedEvent _) { sv.scrollOffset = want; if (++tries >= 3 || (sv.scrollOffset - want).sqrMagnitude < 1f) sv.contentContainer.UnregisterCallback<GeometryChangedEvent>(Restore); }
                sv.contentContainer.RegisterCallback<GeometryChangedEvent>(Restore);   // içerik yerleşince (liste satırları gelince) konum geri yazılır
            }
        }

        private void RefreshTopbar()
        {
            var boot = GameBootstrap.Instance; var w = boot.World; var club = boot.MyClub;
            _clubName.text = club?.Name ?? "—";
            _managerName.text = club?.ManagerName ?? "";
            if (club != null && _clubLogo != null)
            {
                _clubLogo.Clear();
                var logo = ClubLogos.Logo(club, 34);
                _clubLogo.EnableInClassList("has-logo", logo != null);
                if (logo != null) _clubLogo.Add(logo);
                else
                {
                    _clubLogo.style.backgroundColor = SetupFlow.ParseColor(club.PrimaryColor, new Color(0.47f, 0.16f, 0.27f));
                    var sec = SetupFlow.ParseColor(club.SecondaryColor, Color.white);
                    _clubLogo.style.borderTopColor = _clubLogo.style.borderBottomColor = _clubLogo.style.borderLeftColor = _clubLogo.style.borderRightColor = sec;
                }
            }
            _brandSub.text = $"Season {w.Calendar.Season}";
            _dateLabel.text = w.Calendar.Today.ToString("ddd d MMM yyyy", UiCulture);
            bool hasEvent = w.Calendar.EventsOn(w.Calendar.Today).Any();
            _dateLabel.EnableInClassList("today-event", hasEvent);

            _readyDots.Clear();
            var lobby = boot.Networked ? boot.Lobby() : null;
            for (int s = 0; s < Core.Model.World.HumanSeats; s++)
            {
                if (!boot.Session.SeatOccupied[s]) continue;
                var d = new VisualElement(); d.AddToClassList("ready-dot");
                var ls = lobby?.FirstOrDefault(l => l.Seat == s);
                bool offline = ls != null && !ls.Connected;
                bool done = boot.Session.SeatDone(s);   // adıma göre: draft'ta liste / kredi / sıra / pazarlık, maç günü GO TO MATCH, diğer günler CONTINUE
                d.EnableInClassList("ready", done);
                d.EnableInClassList("offline", offline);
                var hc = w.GetHumanClub(s); string who = hc == null ? $"Seat {s + 1}" : string.IsNullOrEmpty(hc.ManagerName) ? "Manager " + (s + 1) : hc.ManagerName;   // yalnız menajer adı (kulüp yazılmaz)
                string status = offline ? "not connected" : done ? "ready" : "waiting";
                d.tooltip = $"{who}: {status}";
                // Üstüne gelince kim olduğu: küçük etiket (çalışma zamanında ipucu balonu çıkmıyor)
                var dd = d; string txt = $"{who}  —  {status}";
                d.RegisterCallback<MouseEnterEvent>(_ => ShowDotPop(dd, txt));
                d.RegisterCallback<MouseLeaveEvent>(_ => HideDotPop());
                _readyDots.Add(d);
            }
            if (_netLabel == null) { _netLabel = _doc.rootVisualElement.Q<Label>("net-label"); }
            if (_netLabel != null)
            {
                string nt = ""; string cls = "";
                if (boot.Net == GameBootstrap.NetMode.Host) { int con = lobby?.Count(l => l.Connected) ?? 1, tot = lobby?.Count ?? 1; nt = $"HOST · {con}/{tot}"; cls = con < tot ? "warn" : "ok"; _netLabel.tooltip = $"Hosting on port {boot.NetPort} — {string.Join(", ", SuperLig.Core.Net.TcpTransport.LocalAddresses())}"; }
                else if (boot.Net == GameBootstrap.NetMode.Client) { bool on = boot.Client != null && boot.Client.Connected; nt = on ? "ONLINE" : "OFFLINE"; cls = on ? "ok" : "bad"; _netLabel.tooltip = boot.NetStatus; }
                _netLabel.text = nt; _netLabel.style.display = nt.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                _netLabel.EnableInClassList("ok", cls == "ok"); _netLabel.EnableInClassList("warn", cls == "warn"); _netLabel.EnableInClassList("bad", cls == "bad");
            }
            string HandOver(int nx) => nx < 0 ? "WAITING…" : boot.HotSeat ? $"HAND OVER TO {w.GetHumanClub(nx)?.ShortName}  ▶" : "WAITING…";   // çevrimiçi: kimin beklendiği noktalardan okunur (ad yazılmaz)
            bool waiting = boot.Session.IsReady(boot.LocalSeat) && boot.Session.SeatOccupied[boot.LocalSeat];
            var draft = w.Draft;
            bool draftOn = draft.Active && !draft.Resolved;
            bool listPending = draftOn && draft.Stage == DraftStage.Lists && !(draft.Seats[boot.LocalSeat]?.Submitted ?? true);
            bool prePicks = listPending && draft.Seats[boot.LocalSeat].Phase == DraftPhase.PrePicks;
            string text; bool dim;
            if (prePicks) { text = "DRAFT: SUBMIT YOUR PICKS"; dim = true; }
            else if (listPending) { text = "SUBMIT YOUR DRAFT LIST"; dim = true; }
            else if (draftOn && draft.Stage == DraftStage.Lists) { int nx = NextListSeat(); text = HandOver(nx); dim = nx < 0 || !boot.HotSeat; }
            else if (draftOn && draft.Stage == DraftStage.AuctionPrep)
            {
                bool done = draft.Seats[boot.LocalSeat]?.LoanDecided ?? true;
                int nx = NextLoanSeat();
                text = !done ? "AUCTION: ANSWER THE LOAN QUESTION" : HandOver(nx); dim = !done || nx < 0 || !boot.HotSeat;
            }
            else if (draftOn && draft.Stage == DraftStage.Auction)
            {
                bool my = draft.AuctionTurnSeat == boot.LocalSeat;
                text = my ? "AUCTION: YOUR TURN" : HandOver(draft.AuctionTurnSeat); dim = my || !boot.HotSeat;
            }
            else if (draftOn && draft.Stage == DraftStage.Negotiation)
            {
                bool done = draft.Seats[boot.LocalSeat]?.NegotiationDone ?? true;
                int nx = NextNegotiationSeat();
                text = !done ? (DealPageId == "signing" ? "SIGNING: SUBMIT FIRST" : "NEGOTIATIONS: FINISH FIRST") : HandOver(nx); dim = !done || nx < 0 || !boot.HotSeat;
            }
            else if (boot.Session.DayEndPending) { text = "CONTINUE  ▶▶"; dim = true; }   // gün sonu maçları arka planda oynanıyor (kısa sürer): düğme sönük — tıklama işe yaramaz, ileti yok; bitince gün ilerler, düğme yanar
            else if (boot.Session.PendingResponse(boot.LocalSeat)) { text = "RESPONSE REQUIRED"; dim = false; }   // gelen kutusunda yanıtsız soru: gün ilerlemez
            else if (!waiting && MatchPending())
            {
                // Maç günü akışı: CONTINUE → günün maçları · CONTINUE → Tactics (maç kadrosu) · GO TO MATCH → (çevrimiçi: herkes basınca) maç ekranı
                if (boot.Session.MatchReady(boot.LocalSeat))
                {
                    bool othersWaiting = boot.Session.MatchWaitingSeats().Any();
                    text = othersWaiting ? "WAITING…" : "GO TO MATCH  ▶"; dim = othersWaiting;   // kimin beklendiği noktalardan okunur (ad yazılmaz; düğme sabit ende)
                }
                else { text = MdStage >= 2 ? "GO TO MATCH  ▶" : "CONTINUE  ▶▶"; dim = false; }
            }
            else { text = waiting ? "WAITING…" : "CONTINUE  ▶▶"; dim = waiting; }
            _continueBtn.text = text;
            _continueBtn.EnableInClassList("waiting", dim);
            _continueBtn.EnableInClassList("response", !draftOn && boot.Session.PendingResponse(boot.LocalSeat));
            _continueBtn.tooltip = draftOn ? "The season starts when the draft is resolved" : "";
        }

        // ---------- Hazır noktalarının etiketi: noktanın altında, kim ve durumu ----------
        private Label _dotPop;
        private void ShowDotPop(VisualElement dot, string text)
        {
            if (_dotPop == null) { _dotPop = new Label { pickingMode = PickingMode.Ignore }; _dotPop.AddToClassList("ready-pop"); _doc.rootVisualElement.Add(_dotPop); }
            _dotPop.text = text; _dotPop.style.display = DisplayStyle.Flex;
            _dotPop.BringToFront(); var r = dot.worldBound; _dotPop.style.left = r.xMin - 60; _dotPop.style.top = r.yMax + 6; _dotPop.style.bottom = StyleKeyword.Auto;
        }
        private void HideDotPop() { if (_dotPop != null) _dotPop.style.display = DisplayStyle.None; }

        /// <summary>Genel üstüne-gelince etiketi (çalışma zamanında ipucu balonu çıkmadığından): çapanın altında (ekranın altına sığmıyorsa üstünde), sağa taşmaz; hep en önde.
        /// Inj rozeti, maç ekranındaki ruh hali yüzleri gibi küçük öğeler için.</summary>
        public void ShowHover(VisualElement anchor, string text)
        {
            if (string.IsNullOrEmpty(text)) { HideDotPop(); return; }
            if (_dotPop == null) { _dotPop = new Label { pickingMode = PickingMode.Ignore }; _dotPop.AddToClassList("ready-pop"); _doc.rootVisualElement.Add(_dotPop); }
            _dotPop.text = text; _dotPop.style.display = DisplayStyle.Flex; _dotPop.BringToFront();
            var r = anchor.worldBound; float rw = _doc.rootVisualElement.resolvedStyle.width, rh = _doc.rootVisualElement.resolvedStyle.height;
            float left = r.xMin; if (!float.IsNaN(rw) && rw > 0 && left + 320 > rw) left = Math.Max(4, rw - 320);
            _dotPop.style.left = left;
            if (!float.IsNaN(rh) && rh > 0 && r.yMax + 44 > rh) { _dotPop.style.top = StyleKeyword.Auto; _dotPop.style.bottom = rh - r.yMin + 4; }   // alt şerit gibi ekranın dibindeki öğeler: etiket üstte
            else { _dotPop.style.bottom = StyleKeyword.Auto; _dotPop.style.top = r.yMax + 4; }
        }
        public void HideHover() => HideDotPop();

        // ---------- Kaydet / yükle: adlı dosyalar ----------
        /// <summary>SAVE: ad sorulur (varsayılan: yüklenen dosyanın adı ya da "Kulüp – tarih"); aynı adda dosya varsa — yüklenen kaydın kendisi de olsa — "Are you sure?" onayı istenir, onaylanınca üstüne yazılır.</summary>
        private void OnSave()
        {
            var boot = GameBootstrap.Instance;
            if (boot.Session == null) { Toast("Nothing to save"); return; }
            if (!boot.CanSave) { Toast("Only the host can save"); return; }
            Prompt("Save game", "Name this save:", boot.DefaultSaveName(), name =>
            {
                string path = boot.SavePathFor(name);
                void DoSave()
                {
                    var p = boot.SaveGameToFile(name);
                    Toast(p != null ? $"Saved as \"{System.IO.Path.GetFileNameWithoutExtension(p)}\"" : "Save failed");
                    var loadBtn = _doc.rootVisualElement.Q<Button>("load-btn"); if (loadBtn != null) loadBtn.SetEnabled(boot.HasSave);
                }
                if (System.IO.File.Exists(path))
                {
                    bool same = System.IO.Path.GetFileNameWithoutExtension(path) == boot.CurrentSaveName;
                    string when = ""; try { when = System.IO.File.GetLastWriteTime(path).ToString("d MMM yyyy HH:mm", UiCulture); } catch { }
                    Confirm("Are you sure?", $"A save named \"{SaveBrowser.Sanitize(name)}\" already exists{(when.Length > 0 ? $" (saved {when})" : "")}{(same ? " — it is the game you loaded" : "")}.", "Overwrite it with the current game? The old save cannot be recovered.", DoSave, "Overwrite", "Cancel");
                }
                else DoSave();
            });
        }

        /// <summary>QUIT: onay penceresi (kaydetmediyse uyarı; host ise diğerlerinin kopacağı notu) → uygulamadan çıkış (editörde Play durur).</summary>
        private void OnQuit()
        {
            var boot = GameBootstrap.Instance;
            string body = boot != null && boot.Session != null ? "Unsaved progress will be lost — use SAVE first if you want to keep it." : "";
            if (boot != null && boot.Net == GameBootstrap.NetMode.Host) body += " You are the host: the other managers will be disconnected and the game continues only from your save.";
            Confirm("Quit", "Quit SuperLig?", body.Trim(), () =>
            {
                boot?.StopNetwork();
                Core.Data.GameLog.Close();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }, "Quit", "Cancel");
        }

        /// <summary>LOAD (oyun içi): kayıt listesi pencerede; seçilen dosya yüklenir, kabuk yeniden kurulur.</summary>
        private void OnLoad()
        {
            var boot = GameBootstrap.Instance;
            if (boot.Net == GameBootstrap.NetMode.Client) { Toast("Only the host can load"); return; }
            ShowSaveList(path =>
            {
                if (!boot.LoadGameFromFile(path)) { Toast("Load failed (see Console)"); return; }
                HideModal();
                _history.Clear();
                OnGameReady();
                Toast("Loaded: " + boot.CurrentSaveName + (boot.Net == GameBootstrap.NetMode.Host ? " — sent to the connected players" : ""));
            });
        }

        /// <summary>Kurulum ekranındaki LOAD GAME listesinden: kurulumu atlayıp kaydı açar. Çevrimiçi kayıt (birden çok menajer) → host olarak aç ya da sıcak koltuk.</summary>
        public void LoadFromSetup(string path)
        {
            var boot = GameBootstrap.Instance;
            if (!boot.LoadGameFromFile(path)) { Toast("Load failed (see Console)"); return; }
            if (_setup != null) { _setup.Cancel(); _setup = null; }
            if (boot.Session.Online && boot.Session.OccupiedCount > 1)
            {
                Confirm("Online game", $"This save has {boot.Session.OccupiedCount} managers.", "Host it on the network (the others join with JOIN ONLINE GAME), or play everyone on this screen (hot seat)?", () =>
                {
                    string name = boot.World.GetHumanClub(0)?.ManagerName ?? GameBootstrap.LastManagerName;
                    if (boot.StartHost(SuperLig.Core.Net.NetProtocol.DefaultPort, name)) Toast($"Hosting on port {boot.NetPort} — {string.Join(", ", SuperLig.Core.Net.TcpTransport.LocalAddresses())}");
                    else Toast(boot.NetStatus);
                    OnGameReady();
                }, "Host online", "Hot seat", OnGameReady);   // "Hot seat" → kabuk sıcak koltukla açılır
                return;
            }
            OnGameReady();
        }

        /// <summary>Kayıt listesi penceresi (oyun içi LOAD).</summary>
        private void ShowSaveList(Action<string> onLoad)
        {
            _modal?.RemoveFromHierarchy();
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 720; card.style.alignItems = Align.Stretch;
            var t = new Label("LOAD GAME"); t.AddToClassList("modal-title"); t.style.alignSelf = Align.Center; card.Add(t);
            var host = new VisualElement(); card.Add(host);
            void Fill() { host.Clear(); host.Add(SaveBrowser.Build(onLoad, Fill)); }
            Fill();
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions"); row.style.marginTop = 12;
            var nb = new Button(HideModal) { text = "Close" }; nb.AddToClassList("tool-btn"); nb.style.height = 32; nb.style.paddingLeft = 18; nb.style.paddingRight = 18; row.Add(nb);
            card.Add(row);
            ov.Add(card);
            ov.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { HideModal(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            ov.RegisterCallback<ClickEvent>(e => { if (e.target == ov) HideModal(); });
            _doc.rootVisualElement.Add(ov);
            _modal = ov;
        }

        /// <summary>Metin sorusu penceresi: başlık · soru · kutu (varsayılan değer) · OK / Cancel; Enter = OK, Esc = Cancel.</summary>
        public void Prompt(string title, string question, string defaultValue, Action<string> onOk, string ok = "OK", string cancel = "Cancel")
        {
            _modal?.RemoveFromHierarchy();
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card");
            var t = new Label(title); t.AddToClassList("modal-title"); card.Add(t);
            var q = new Label(question); q.AddToClassList("modal-question"); card.Add(q);
            var field = new TextField { value = defaultValue ?? "", maxLength = 60 }; field.AddToClassList("draft-search"); field.AddToClassList("modal-input"); card.Add(field);
            void Ok() { var v = field.value; HideModal(); onOk?.Invoke(v); }
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions"); row.style.marginTop = 14;
            var yb = new Button(Ok) { text = ok }; yb.AddToClassList("setup-btn"); yb.AddToClassList("compact"); row.Add(yb);
            var nb = new Button(HideModal) { text = cancel }; nb.AddToClassList("tool-btn"); nb.style.marginLeft = 10; nb.style.height = 32; nb.style.paddingLeft = 18; nb.style.paddingRight = 18; row.Add(nb);
            card.Add(row);
            ov.Add(card);
            ov.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Escape) { HideModal(); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { Ok(); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            ov.RegisterCallback<ClickEvent>(e => { if (e.target == ov) HideModal(); });
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => { field.Focus(); field.SelectAll(); }).ExecuteLater(30);
            _modal = ov;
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
            // Günlüğe: düğmenin neden günü ilerletmediği (ağ sorunlarını log'dan bulmak için — "herkes takıldı" derken sebep görünsün)
            void Blocked(string why) => Core.Data.GameLog.Event(boot.World.Calendar.Today, $"continue engellendi (koltuk {boot.LocalSeat}): {why}");
            if (s.DayEndPending) { Blocked("gün sonu maçları arka planda sürüyor"); return; }   // gün sonu arka planda oynanırken ikinci tıklama bir sonraki günü de ilerletmesin
            if (!(d.Active && !d.Resolved) && s.PendingResponse(boot.LocalSeat)) { Blocked("gelen kutusunda yanıt bekleyen mesaj"); ShowPage("inbox"); Toast("Answer the question in your inbox first"); return; }
            if (d.Active && !d.Resolved)
            {
                // Draft sürerken gün ilerlemez; düğme sıcak koltukta devir işi görür
                if (d.Stage == DraftStage.Lists)
                {
                    if (!(d.Seats[boot.LocalSeat]?.Submitted ?? true)) { ShowPage("draft"); Toast(d.Seats[boot.LocalSeat].Phase == DraftPhase.PrePicks ? "Submit your own picks first" : "Submit your draft list first"); return; }
                    int nx = NextListSeat();
                    if (nx >= 0 && boot.HotSeat) SwitchSeat(nx); else Toast("Waiting for the other managers");
                    return;
                }
                if (d.Stage == DraftStage.AuctionPrep)
                {
                    if (!(d.Seats[boot.LocalSeat]?.LoanDecided ?? true)) { ShowPage("auction-prep"); Toast("Answer the loan question first"); return; }
                    int nx = NextLoanSeat();
                    if (nx >= 0 && boot.HotSeat) SwitchSeat(nx); else Toast("Waiting for the other managers");
                    return;
                }
                if (d.Stage == DraftStage.Auction)
                {
                    if (d.AuctionTurnSeat == boot.LocalSeat) { ShowPage("auction"); Toast("Your turn — raise or pass on the Auction page"); }
                    else if (d.AuctionTurnSeat >= 0 && boot.HotSeat) SwitchSeat(d.AuctionTurnSeat);
                    else Toast("Waiting for the other managers");
                    return;
                }
                if (d.Stage == DraftStage.Negotiation)
                {
                    if (!(d.Seats[boot.LocalSeat]?.NegotiationDone ?? true)) { ShowPage(DealPageId); Toast(DealPageId == "signing" ? "Submit your signings first" : "Finish your negotiations first"); return; }
                    int nx = NextNegotiationSeat();
                    if (nx >= 0 && boot.HotSeat) SwitchSeat(nx); else Toast("Waiting for the other managers");
                    return;
                }
            }
            if (s.IsReady(boot.LocalSeat)) { Blocked("zaten hazırdı → Continue iptal"); boot.Send(new CancelContinueCommand()); RefreshTopbar(); return; }
            if (MatchPending())
            {
                // Maç günü akışı (koltuk + gün): 0 CONTINUE → günün maçları sayfası · 1 CONTINUE → Tactics (maç kadrosu) · 2 GO TO MATCH → hazır; çevrimiçi oyunda bugün maçı olan herkes basınca maç ekranları birlikte açılır
                if (s.MatchReady(boot.LocalSeat)) { if (!TryStartMatch()) { Blocked("maç bekleniyor: " + string.Join(", ", s.MatchWaitingSeats())); Toast("Waiting for the other managers to go to the match"); } return; }
                int st = MdStage;
                if (st == 0) { MdStage = 1; ShowPage("matchday"); RefreshTopbar(); return; }
                if (st == 1) { MdStage = 2; ShowPage("tactics"); RefreshTopbar(); Toast("Set your match squad, then press GO TO MATCH"); return; }
                { string lp = s.LineupProblem(boot.LocalSeat); if (lp != null) { Blocked("kadro sorunu: " + lp); Confirm("Line-up problem", lp, "Injured and suspended players cannot play. Pick a replacement on the Tactics page.", () => ShowPage("tactics"), "TACTICS", "LATER"); return; } }
                if (boot.Networked)
                {
                    var r = boot.Send(new MatchReadyCommand()); if (!r.Ok) { Toast(r.Message); return; }
                    if (!TryStartMatch()) { RefreshTopbar(); Toast("Waiting for the other managers to go to the match"); }
                }
                else { var r = boot.Send(new MatchReadyCommand()); if (!r.Ok) { Toast(r.Message); return; } OpenMatch(); }   // tek oyuncu / sıcak koltuk: hemen — ama komut yine gider: kadro / taktik kilidi ve maç seed'i kilidi (gün sonu tekrarı canlı maçla aynı kalsın; eskiden komutsuz açılıyor, maçtan sonra taktik değiştirilince ya da kayıt yüklenince tekrar farklı çıkıyordu)
                return;
            }
            // kadro sorunu (sakat / cezalı oyuncu ilk 11'de, eksik oyuncu): gün ilerlemez — Tactics'e yönlendir (oturum da ContinueCommand'ı reddeder)
            { string lp = s.LineupProblem(boot.LocalSeat); if (lp != null) { Blocked("kadro sorunu: " + lp); Confirm("Line-up problem", lp, "Injured and suspended players cannot play. Pick a replacement on the Tactics page.", () => ShowPage("tactics"), "TACTICS", "LATER"); return; } }
            _inboxAtContinue[boot.LocalSeat] = s.Inbox[boot.LocalSeat].Count;   // gün ilerleyince bundan fazla mesaj varsa Inbox açılır (OnDayAdvanced)
            boot.Send(new ContinueCommand());   // herkes hazırsa gün burada ilerler (DayAdvanced)
            // Sıcak koltuk: sıradaki hazır olmayan menajere geç (gün ilerlediyse hepsi sıfırlandı → ilk koltuk); onun son CONTINUE'sundan beri yeni mesajı varsa Inbox'la açılır
            int next = s.NextUnreadySeat(boot.LocalSeat);
            if (next >= 0 && next != boot.LocalSeat && boot.HotSeat) { SwitchSeat(next); if (NewMailSinceContinue(next)) ShowPage("inbox"); }
            else RefreshTopbar();
        }

        private void OnReadyChanged(int seat, bool ready) => RefreshTopbar();
        private void OnMatchReadyChanged(int seat) => RefreshTopbar();

        // --- Maç günü akışının adımı (koltuk + gün): 0 günün maçları görülmedi · 1 görüldü (sıradaki CONTINUE → Tactics) · 2 Tactics açıldı (düğme GO TO MATCH) ---
        private readonly Dictionary<string, int> _mdStage = new Dictionary<string, int>();
        private string MdKey => GameBootstrap.Instance.World.Calendar.Today.ToString("yyyyMMdd") + ":" + GameBootstrap.Instance.LocalSeat;
        private int MdStage { get => _mdStage.TryGetValue(MdKey, out var v) ? v : 0; set => _mdStage[MdKey] = value; }

        /// <summary>Çevrimiçi: bugün maçı olan bütün menajerler GO TO MATCH dediyse (ve benim maçım izlenmediyse) maç ekranını açar; true = açıldı.</summary>
        private bool TryStartMatch()
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; if (s == null) return false;
            if (!MatchPending() || !s.MatchReady(boot.LocalSeat) || !s.AllMatchReady) return false;
            if (_current is MatchPage) return true;
            OpenMatch(); return true;
        }

        // --- Maç günü: koltuk bugünkü maçını izledi mi (sıcak koltukta koltuk başına) ---
        private readonly HashSet<string> _watched = new HashSet<string>();
        private bool MatchPending()
        {
            var boot = GameBootstrap.Instance; var club = boot?.MyClub; if (club == null || boot.World?.Draft == null || (boot.World.Draft.Active && !boot.World.Draft.Resolved)) return false;
            var m = boot.Session.MatchToday(club.Id);
            return m != null && !_watched.Contains($"{boot.LocalSeat}:{m.Key}");
        }
        public void MatchWatched(string key) => _watched.Add($"{GameBootstrap.Instance.LocalSeat}:{key}");
        /// <summary>Maç ekranındaki CONTINUE: ana sayfaya dön ve günü ilerlet (sonuç gün sonu simülasyonuyla işlenir, gelen kutusuna düşer; yeni mesaj gelince Inbox açılır).</summary>
        public void AfterMatch() { _matchPage = null; _history.Clear(); ShowPage("home"); OnContinue(); }
        /// <summary>EXIT: maç ekranından çıkar (maç izlenmiş sayılmaz; PLAY MATCH aynı maça kaldığı yerden döner — sayfa örneği ve motorlar korunur).</summary>
        public void ExitMatch() { _history.Clear(); ShowPage("home"); }

        // --- Maç ekranı tam ekrandır: kenar çubuğu, üst şerit ve sekmeler gizlenir; sayfa örneği gün boyunca korunur (çıkıp dönünce kaldığı yerden) ---
        private MatchPage _matchPage; private string _matchDay;
        private void OpenMatch()
        {
            string day = GameBootstrap.Instance.World.Calendar.Today.ToString("yyyyMMdd") + ":" + GameBootstrap.Instance.LocalSeat;
            if (_matchPage == null || _matchDay != day) { _matchPage = new MatchPage(); _matchDay = day; }
            Open(_matchPage);
        }
        private void SetChrome(bool visible)
        {
            var d = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (_sidebar != null) _sidebar.style.display = d;
            if (_topbar != null) _topbar.style.display = d;
            if (_tabbar != null) { if (visible) _tabbar.style.display = StyleKeyword.Null; else _tabbar.style.display = DisplayStyle.None; }
            if (_pageHost != null) { _pageHost.style.paddingLeft = visible ? 16 : 10; _pageHost.style.paddingRight = visible ? 16 : 10; _pageHost.style.paddingTop = visible ? 12 : 8; }
        }

        private void OnDayAdvanced(Core.Model.World w)
        {
            RefreshTopbar();
            if (_autoRun != 0) { RefreshAutoButtons(); return; }   // otomatik oynatmada her gün sayfa yeniden çizilmez (durunca çizilir); üst şerit tarihi ve gün sayacı ilerler
            if (NewMailSinceContinue(GameBootstrap.Instance.LocalSeat) && !(_current is InboxPage) && !(_current is MatchPage)) ShowPage("inbox");   // yeni mesaj geldiyse Inbox; yoksa sayfa yerinde kalır
            else Rebuild();
        }

        // --- CONTINUE yalnız yeni mesaj gelince Inbox'a götürür: koltuğun CONTINUE anındaki mesaj sayısı saklanır; gün ilerleyince sayı arttıysa Inbox açılır, yoksa hangi sayfadaysa orada kalır ---
        private readonly Dictionary<int, int> _inboxAtContinue = new Dictionary<int, int>();
        private bool NewMailSinceContinue(int seat)
        {
            var s = GameBootstrap.Instance?.Session; if (s == null || seat < 0 || seat >= s.Inbox.Length) return false;
            return _inboxAtContinue.TryGetValue(seat, out int n) && s.Inbox[seat].Count > n;
        }
    }
}
