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
        public static readonly CultureInfo UiCulture = Core.Model.GameConfig.Culture;   // oyunun kültürü (GameConfig.ApplyCulture: her yerde ondalık nokta)

        [Tooltip("Teşhis: UI'nin algıladığı fare konumuna kırmızı nokta ve alt bilgi satırı çizer.")]
        public bool debugPointer = false;

        private UIDocument _doc;
        private VisualElement _menu, _tabbar, _pageHost, _readyDots, _clubLogo;
        private VisualElement _sidebar, _topbar;
        private Label _clubName, _managerName, _dateLabel, _brandSub, _netLabel;
        private Button _continueBtn;
        private VisualElement _daySpinner, _daySpinnerWrap, _daySpinnerBox;   // gün sonu arka planda sürerken ekranın ortasında dönen daire (arka plan ligleri: onlarca maç; tasarım §2.11) ve onu ortalayan tam ekran katman
        private double _dayEndSince = -1; private float _spinAngle;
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
                new StaffDraftPage(),     // draft'ın ilk adımı: teknik ekip ve scout seçimi (yalnız o evrede görünür)
                new AuctionPrepPage(),    // açık artırma öncesi: çakışma listesi + kredi sorusu
                new NegotiationPage(),
                new SigningPage(),        // pazarlık yerine doğrudan imza (GameConfig.DraftDirectSigning); ikisinden yalnızca biri görünür
                new HomePage(),
                new MatchDayPage(),       // günün maçları + ilgili lig tablosu; yalnızca maç olan günlerde görünür (maç günü akışının ilk adımı)
                new LatestScoresPage(),   // günün skorları (maç sonrası; menüde yok — üst şeritteki LATEST SCORES ▶ düğmesi açar)
                new InboxPage(),
                new SquadPage(),
                new TacticsPage(),        // diziliş + kadro (saha 24 yer, yedekler, tablo); stil/talimatlar sonra
                new TrainingPage(),       // bir sonraki maça kadar tek plan: 10 dilim + yoğunluk
                new StaffPage(),          // teknik ekip ve scoutlar (özet + tablolar)
                new SchedulePage(),
                new CompetitionsPage(),
                new ScoutingPage(),
                new TransfersPage(),      // pencere durumu + transfer hareketleri (boş) + kısa liste; Clauses sekmesi madde sistemiyle
                new FinancesPage(),       // Summary + Debt and Loans dolu; diğer sekmeler finans sistemiyle
                new WorldPage(),          // öteki ülkelerin ligleri: altı lig paneli (Overview) + bütün arka plan ligleri (All Leagues)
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
            {   // HOLIDAY: CONTINUE'nun solunda; draft bitince hep görünür (RefreshHolidayButton)
                root.Q<Button>("holiday-btn")?.RemoveFromHierarchy();
                _holidayBtn = new Button(OnHoliday) { name = "holiday-btn", text = "HOLIDAY  ▶▶" };
                _holidayBtn.AddToClassList("holiday-btn"); _holidayBtn.style.display = DisplayStyle.None;
                if (_continueBtn.parent != null) _continueBtn.parent.Insert(_continueBtn.parent.IndexOf(_continueBtn), _holidayBtn);
            }
            {   // dönen daire: gün sonu maçları DayEndSpinnerDelay sn'den uzun sürerse ekranın ortasında görünür (Update) — her sayfanın, maç ekranının ve pencerelerin üstünde; katman gün sonu boyunca tıklamayı tutar (SpinDayEnd)
                root.Q<VisualElement>("day-spinner-wrap")?.RemoveFromHierarchy(); root.Q<VisualElement>("day-spinner")?.RemoveFromHierarchy();
                _daySpinnerWrap = new VisualElement { name = "day-spinner-wrap", pickingMode = PickingMode.Ignore }; _daySpinnerWrap.AddToClassList("day-spinner-wrap"); _daySpinnerWrap.style.display = DisplayStyle.None;
                _daySpinnerBox = new VisualElement { pickingMode = PickingMode.Ignore }; _daySpinnerBox.AddToClassList("day-spinner-box"); _daySpinnerWrap.Add(_daySpinnerBox);
                _daySpinner = new VisualElement { name = "day-spinner", pickingMode = PickingMode.Ignore }; _daySpinner.AddToClassList("day-spinner"); _daySpinnerBox.Add(_daySpinner);
                root.Add(_daySpinnerWrap);
            }
            _instantBtn = root.Q<Button>("instant-btn"); _seasonBtn = root.Q<Button>("season-btn");   // geçici deneme düğmeleri (otomatik oynatma)
            if (_instantBtn != null) { _instantBtn.clicked -= OnInstant; _instantBtn.clicked += OnInstant; }
            if (_seasonBtn != null) { _seasonBtn.clicked -= OnRunSeason; _seasonBtn.clicked += OnRunSeason; }
            var saveBtn = root.Q<Button>("save-btn"); var loadBtn = root.Q<Button>("load-btn");
            if (saveBtn != null) { saveBtn.clicked -= OnSave; saveBtn.clicked += OnSave; }
            if (loadBtn != null) { loadBtn.clicked -= OnLoad; loadBtn.clicked += OnLoad; loadBtn.SetEnabled(GameBootstrap.Instance != null && GameBootstrap.Instance.HasSave); }
            var quitBtn = root.Q<Button>("quit-btn");
            if (quitBtn != null) { quitBtn.clicked -= OnQuit; quitBtn.clicked += OnQuit; }
            _autosaveToggle = root.Q<Toggle>("autosave-toggle");   // AUTOSAVE: her pazartesi mevcut kaydın üstüne (OnDayAdvanced → Autosave); seçim bu bilgisayarda kalır
            if (_autosaveToggle != null) { _autosaveToggle.SetValueWithoutNotify(GameBootstrap.AutosaveOn); _autosaveToggle.UnregisterValueChangedCallback(OnAutosaveToggle); _autosaveToggle.RegisterValueChangedCallback(OnAutosaveToggle); }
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
            SetupTips(root);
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

        /// <summary>Sabit piksel modu + ekrana sığdıran ölçek (GameBootstrap.EffectiveUiScale: her ekranda aynı tasarım alanı; ScaleWithScreenSize işaretçiyi kaydırıyordu). Ekran boyutu değişince yeniden (Update).</summary>
        private void ApplyScale()
        {
            var ps = _doc.panelSettings;
            if (ps == null) return;
            ps.scaleMode = PanelScaleMode.ConstantPixelSize;
            float k = GameBootstrap.Instance != null ? GameBootstrap.Instance.EffectiveUiScale : Mathf.Max(1f, Screen.dpi / 96f);
            ps.scale = k;
            _lastScreen = new Vector2Int(Screen.width, Screen.height);
            Debug.Log($"UI ölçeği {k:0.000} (ekran {Screen.width}x{Screen.height}, dpi {Screen.dpi:0}, mantıksal {Screen.width / k:0}x{Screen.height / k:0}; tasarım {GameBootstrap.DesignWidth:0}x{GameBootstrap.DesignHeight:0})");
        }

        private Vector2Int _lastScreen;

        private void Update()
        {
            // Pencere boyutu değişirse (tam ekran, sürükleme) ölçeği yeniden hesapla
            if (Screen.width != _lastScreen.x || Screen.height != _lastScreen.y) ApplyScale();
            if (_autoRun != 0) AutoRunTick();
            SyncHoliday();   // menajer tatili çekirdekte (HolidayCommand): durum her karede eşitlenir
            if (_holidayRun) HolidayTick();
            AskAiForMissing();
            SpinDayEnd();
            TipTick();
        }

        /// <summary>Gün sonu arka planda oynanırken (GameSession.DayEndPending) EKRAN KİLİTLİDİR (karar): tam ekran katman ilk kareden gün ilerleyene kadar tıklamayı ve tekerleği tutar —
        /// hiçbir menajer komut gönderemez, herkes bekler (gelen komut maçların bitmesini beklerken host'un ekranını dondururdu; komutlar ayrıca GameBootstrap.Send'de geri çevrilir). Bekleme
        /// GameConfig.DayEndSpinnerDelay saniyeyi geçerse ekranın ortasında dönen daire görünür (en önde); gün ilerleyince katman kalkar. Çevrimiçi oyunda her menajerin ekranında, o an hangi
        /// sayfada olursa olsun (maç ekranı dâhil) böyledir. Otomatik oynatmada (deneme düğmeleri; GameSession.AutoPlay) ekran kilitlenmez — gün sonu orada art arda sürer, STOP düğmesi çalışmalıdır.</summary>
        private void SpinDayEnd()
        {
            if (_daySpinner == null || _daySpinnerWrap == null || _daySpinnerBox == null) return;
            var ses = GameBootstrap.Instance != null ? GameBootstrap.Instance.Session : null;
            if (ses == null || !ses.DayEndPending)
            {
                if (_dayEndSince >= 0) { _dayEndSince = -1; _daySpinnerWrap.style.display = DisplayStyle.None; _daySpinnerWrap.pickingMode = PickingMode.Ignore; }
                return;
            }
            double now = Time.realtimeSinceStartupAsDouble;
            bool first = _dayEndSince < 0; if (first) _dayEndSince = now;
            bool block = !ses.AutoPlay && _autoRun == 0;   // ekran kilidi (otomatik oynatmada yok)
            bool show = now - _dayEndSince >= GameConfig.Current.DayEndSpinnerDelay;   // daire
            _daySpinnerWrap.pickingMode = block ? PickingMode.Position : PickingMode.Ignore;
            if (first && block) { HideHover(); _doc.rootVisualElement.focusController?.focusedElement?.Blur(); }   // üstüne-gelince etiketi kapanır; klavye odağı bırakılır (odaklı düğme Enter / Space ile tetiklenmesin)
            if (!block && !show) { if (_daySpinnerWrap.style.display != DisplayStyle.None) _daySpinnerWrap.style.display = DisplayStyle.None; return; }
            if (_daySpinnerWrap.style.display != DisplayStyle.Flex) { _daySpinnerWrap.style.display = DisplayStyle.Flex; _daySpinnerWrap.BringToFront(); }
            _daySpinnerBox.style.visibility = show ? Visibility.Visible : Visibility.Hidden;
            if (!show) return;
            _spinAngle = (_spinAngle + 360f * Time.unscaledDeltaTime) % 360f;
            _daySpinner.style.rotate = new Rotate(_spinAngle);
        }

        // ---------- Host'a devir sorusu: kopan menajer NetAiAskSeconds sn dönmezse "AI devralsın mı?" ----------
        private readonly HashSet<int> _aiAsked = new HashSet<int>();   // bu kopuşta sorulmuş koltuklar (menajer dönünce ya da vekile geçince silinir: yeniden koparsa yine sorulur)
        private float _aiAskAt;

        /// <summary>HOST: sezon içinde (kurulum bitmiş, draft kapanmış) bir menajer GameConfig.NetAiAskSeconds (180 sn = 3 dk) kopuk kalınca pencere açılır — "X is not connected — let the AI run their club until they
        /// return?" · AI TAKES OVER (yalnız o koltuk vekile: NetHost.AiForSeat — maçtayken koptuysa yarıdaki maçı da) · KEEP WAITING (o kopuşta bir daha sorulmaz). Menajer dönünce ya da vekile geçince
        /// koltuk yeniden sorulabilir olur. Başka bir pencere açıkken ve host maç ekranındayken sorulmaz (maçta LET THE AI TAKE OVER düğmesi var), sırası gelince sorulur. Saniyede bir bakılır.</summary>
        private void AskAiForMissing()
        {
            if (Time.unscaledTime < _aiAskAt) return;
            _aiAskAt = Time.unscaledTime + 1f;
            var boot = GameBootstrap.Instance; var ses = boot?.Session; var host = boot?.Host;
            if (ses == null || boot.World == null || boot.Net != GameBootstrap.NetMode.Host || host == null) { _aiAsked.Clear(); return; }
            double wait = GameConfig.Current.NetAiAskSeconds; if (wait <= 0) return;
            var missing = host.MissingSeats();
            _aiAsked.RemoveWhere(s => !missing.Contains(s));   // döndü ya da vekile geçti: yeniden koparsa yine sorulur
            var d = boot.World.Draft; if (!ses.SetupComplete || d == null || !d.Resolved) return;   // vekil yalnız sezon içinde (draft ve kurulum lobisinde yok)
            if (_modal != null || _current is MatchPage) return;   // başka pencere açık ya da maç ekranı (orada LET THE AI TAKE OVER): sırası gelince
            foreach (int s in missing)
            {
                if (_aiAsked.Contains(s) || host.OfflineFor(s) < wait) continue;
                _aiAsked.Add(s);
                var hc = boot.World.GetHumanClub(s); string who = hc == null ? $"Seat {s + 1}" : string.IsNullOrEmpty(hc.ManagerName) ? hc.DisplayName : hc.ManagerName, club = hc?.DisplayName ?? $"seat {s + 1}";
                int seat = s;
                Confirm("Manager not connected", $"{who} is not connected — let the AI run {club} until they return?",
                    "The game waits for them until then. The club goes back to its manager the moment he connects.",
                    () => { var (ok, err) = host.AiForSeat(seat); if (!ok && err != null) Toast(err); else Toast($"The AI is now running {club}"); RefreshTopbar(); _managersRefresh?.Invoke(); },
                    "AI TAKES OVER", "KEEP WAITING");
                return;   // tek seferde bir pencere
            }
        }

        // =====================================================================
        // Geçici deneme düğmeleri: INSTANT RESULT (yalnız kendi maç günümde: bugünün maçlarını anında oynat, ertesi gün dur) · RUN SEASON (sezon maçları bitene kadar; tekrar tıklayınca durur)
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
            if (mode == 1) { if (!InstantAvailable()) { Toast("Instant result works on your match days only."); return; } _autoTarget = w.Calendar.Today.Date; }   // bugünkü maç günü: gün sonu maçları oynanır, ertesi gün durur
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
                var club = boot.MyClub; myMatch = club == null ? null : s.MainMatchesOn(_autoTarget.Value).FirstOrDefault(m => m.Played && (m.HomeClubId == club.Id || m.AwayClubId == club.Id));
                if (myMatch == null) Toast($"{played} matches played on {_autoTarget:d MMM} — you had no match that day");
            }
            else if (mode == 2) Toast(finished ? $"Season complete — {played} matches in {_autoDays} days" : $"Stopped after {_autoDays} days ({played} matches)");
            RefreshTopbar(); Rebuild();
            if (myMatch != null)
            {   // INSTANT RESULT: kendi maçımın maç sonu ekranı (gün sonu raporundan; canlı maçtaki pencerenin aynısı, OK ile kapanır)
                var rep = s.LastReport(myMatch.Key);
                if (rep != null) MatchPage.ShowReport(myMatch, rep, null);
                else Toast($"Instant result: {boot.World.GetClub(myMatch.HomeClubId)?.DisplayName} {myMatch.HomeGoals}-{myMatch.AwayGoals}{myMatch.ResultNote} {boot.World.GetClub(myMatch.AwayClubId)?.DisplayName}  ·  {played} matches played");
            }
        }

        /// <summary>INSTANT RESULT yalnız kendi maç günümde açıktır: bugün kulübümün oynanmamış maçı var (draft bitmiş, gün sonu işlenmiyor). Maçsız günde kapalı (soluk) — eskiden sıradaki herhangi bir maç gününe kadar ilerliyordu.</summary>
        private bool InstantAvailable()
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; var w = boot?.World; var club = boot?.MyClub;
            if (s == null || w == null || club == null || s.DayEndPending) return false;
            if (w.Draft != null && w.Draft.Active && !w.Draft.Resolved) return false;
            return s.MatchToday(club.Id) != null;
        }

        private void RefreshAutoButtons()
        {
            if (_instantBtn != null) { _instantBtn.text = _autoRun == 1 ? "STOP  ■" : "INSTANT RESULT"; _instantBtn.EnableInClassList("running", _autoRun == 1); _instantBtn.SetEnabled(_autoRun == 1 || (_autoRun == 0 && InstantAvailable())); }
            if (_seasonBtn != null) { _seasonBtn.text = _autoRun == 2 ? $"STOP  ■  ({_autoDays} d)" : "RUN SEASON"; _seasonBtn.EnableInClassList("running", _autoRun == 2); _seasonBtn.SetEnabled(_autoRun != 1); }
            if (_continueBtn != null) _continueBtn.SetEnabled(_autoRun == 0 && !_holidayRun);
        }

        // =====================================================================
        // HOLIDAY (karar; tasarım §2.8 "Menajer tatili"): üst şeritte CONTINUE'nun solunda hep durur (draft bitince; sıcak koltukta yok). Basınca HOLIDAY penceresi (AskHoliday): dönüş günü ve seçenekler;
        // CONFIRM HOLIDAY → HolidayCommand (çekirdek: Club.MgrHoliday — tatilde kulübü yardımcı yönetir; kayda ve ağa girer). Tatildeyken düğme kırmızı STOP ■ (HolidayCommand Off), CONTINUE söner ve koltuk
        // her yeni günde CONTINUE'yu kendisi gönderir (bayrağı yoksa — tatildeki koltuk günü bekletmez). Biter: dönüş günü sabahı (çekirdek), STOP, biten sözleşme hatırlatması gelince ("Contracts are running out").
        // Bitince o andan beri gelen mesaj varsa Inbox, yoksa Home açılır. Tatil sürerken sayfa her gün yeniden çizilmez (üst şerit ilerler); maç ekranı açılmaz (MatchPending).
        // =====================================================================
        private Button _holidayBtn;
        private bool _holidayRun;   // yerel koltuk tatilde (çekirdekten her karede eşitlenir — SyncHoliday)

        private bool HolidayAvailable()
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; var w = boot?.World; var club = boot?.MyClub;
            if (s == null || w == null || club == null || boot.HotSeat || !boot.IsGameReady || !s.SetupComplete) return false;
            if (w.Draft == null || !w.Draft.Resolved || w.Draft.Active && !w.Draft.Resolved) return false;
            if (!_holidayRun && s.MatchReady(boot.LocalSeat) && s.MatchToday(club.Id) != null) return false;   // GO TO MATCH dedi: bugünkü maçını kendisi oynar
            return true;
        }

        private void OnHoliday()
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; if (s == null) return;
            if (s.OnHoliday(boot.LocalSeat)) { var r = boot.Send(new HolidayCommand { On = false }); if (!r.Ok) Toast(r.Message); return; }   // STOP: tatilden dön
            if (_autoRun != 0 || !HolidayAvailable()) return;
            AskHoliday();
        }

        /// <summary>Yerel koltuğun tatil durumunu çekirdekten eşitler (her kare): başlayınca gelen kutusunun anlık görüntüsü alınır; bitince (dönüş günü, STOP, sözleşme) Inbox ya da Home açılır.</summary>
        private void SyncHoliday()
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session;
            bool on = s != null && boot.IsGameReady && s.OnHoliday(boot.LocalSeat);
            if (on == _holidayRun) return;
            _holidayRun = on;
            if (on) _inboxAtContinue[boot.LocalSeat] = new HashSet<Core.Commands.InboxMessage>(s.VisibleInbox(boot.LocalSeat));   // dönünce: bu andan beri gelen mesaj varsa Inbox açılır
            RefreshTopbar();
            if (on || _current is MatchPage) return;
            if (NewMailSinceContinue(boot.LocalSeat)) GoToNewMail(boot.LocalSeat); else { _history.Clear(); ShowPage("home"); }
        }

        /// <summary>HOLIDAY PENCERESİ (karar; tasarım §2.8 "Menajer tatili" — FM27'deki gibi): üstte dönüş günü, altta seçenekler. RETURN DATE: kısa yollar 1 WEEK (7 gün) · 1 MONTH (bir takvim ayı) ·
        /// PICK A DATE (takvim: düğmenin altında ay görünümü açılır — ‹ ay yıl ›, pazartesiden başlayan hafta; bugün ve öncesi seçilemez, bugün çerçeveli, kulübün maç günlerinde nokta (ipucu rakip ve
        /// iç saha / deplasman); güne tıklayınca dönüş o gün olur, takvim kapanır, düğmede "UNTIL 14 MAR" yazar) · INDEFINITELY (STOP'a kadar) ve gün kutusu + DAYS — kısa yol ve takvim gün sayısını
        /// kutuya yazar, kutudaki sayıya eşit kısa yol (ya da seçilen tarih, ya da INDEFINITELY) vurguludur; açık takvim kutudaki sayının gününü vurgular.
        /// TRANSFER OFFERS: Accept all offers · Only accept offers matching asking price · Reject all offers (biri seçili, vurgulu) ve Only sell transfer listed players (Reject all'da sönük).
        /// TACTICS AND TEAM SELECTION: Use current match tactics · Use team selection where possible (taktik kullanılmıyorsa sönük). Seçenekler kulüpte hatırlanır (Club.MgrHoliday).
        /// Dönüş seçilince CONFIRM HOLIDAY SARI yanar (WIN BONUS'taki düzen); CONFIRM HOLIDAY ya da Enter HolidayCommand gönderir; Esc / dışarı tık / CANCEL kapatır. Bu yaz sözleşmesi bitip serbest kalacak
        /// oyuncum varsa üstte kırmızı satır: "N contracts end on 30 June".</summary>
        private const int HolidayWarnDays = 28;   // süresiz tatilde antrenman uyarısının baktığı gün sayısı (yalnız arayüz)
        private void AskHoliday()
        {
            var boot = GameBootstrap.Instance; var w = boot?.World; var club = boot?.MyClub; if (w == null || club == null) return;
            _modal?.RemoveFromHierarchy();
            var today = w.Calendar.Today.Date; var ends = Core.Sim.Holiday.Ends(w); var mh = club.MgrHoliday;
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("holiday-card");
            var t = new Label("HOLIDAY"); t.AddToClassList("modal-title"); card.Add(t);
            int exp = ExpiringContracts();
            if (exp > 0) { var wl = new Label($"{exp} contract{(exp == 1 ? " ends" : "s end")} on {ends.AddDays(-1).ToString("d MMMM", UiCulture)}"); wl.AddToClassList("holiday-warn"); card.Add(wl); }
            var trainWarn = new Label(); trainWarn.AddToClassList("holiday-warn"); trainWarn.style.display = DisplayStyle.None; card.Add(trainWarn);   // antrenmanı seçilmemiş günler: bu haftanın programı tekrarlanır (Mark günceller)
            void Sec(string text) { var l = new Label(text); l.AddToClassList("holiday-sec"); card.Add(l); }

            // denetimler (önce kurulur; durum Mark'ta)
            bool indefinite = false; var offers = mh.Offers;
            var field = new TextField { value = "", maxLength = 4 }; field.AddToClassList("draft-search"); field.AddToClassList("holiday-days");
            var quick = new List<(Button b, int days)>();
            var indef = new Button { text = "INDEFINITELY" }; indef.AddToClassList("tool-btn"); indef.AddToClassList("holiday-opt");
            DateTime? picked = null; var calMonth = new DateTime(today.Year, today.Month, 1);   // takvimden seçilen dönüş günü; takvimin gösterdiği ay
            var calBtn = new Button { text = "PICK A DATE" }; calBtn.AddToClassList("tool-btn"); calBtn.AddToClassList("holiday-opt");
            var cal = new VisualElement(); cal.AddToClassList("holiday-cal"); cal.style.display = DisplayStyle.None;
            var matchDays = new Dictionary<DateTime, string>();   // kulübün maç günleri → ipucu (rakip, iç saha / deplasman)
            foreach (var m in boot.Session?.ShownMatchesOf(boot.LocalSeat, club.Id) ?? w.MatchesOf(club.Id))   // lig fikstürü açıklanmadıysa lig maçları yok (GameSession.FixturesOut)
            {
                if (m.Date.Date <= today || matchDays.ContainsKey(m.Date.Date)) continue;
                bool home = m.HomeClubId == club.Id; var opp = w.GetClub(home ? m.AwayClubId : m.HomeClubId);
                matchDays[m.Date.Date] = $"{opp?.DisplayName ?? "?"} ({(home ? "H" : "A")})";
            }
            string DateText(DateTime d) => d.ToString(d.Year == today.Year ? "d MMM" : "d MMM yyyy", UiCulture).ToUpperInvariant();
            var radios = new List<(Button b, HolidayOffers o)>();
            var listed = new Toggle { text = "Only sell transfer listed players", value = mh.ListedOnly }; listed.AddToClassList("setup-toggle"); listed.AddToClassList("holiday-check");
            var tac = new Toggle { text = "Use current match tactics", value = mh.UseTactics }; tac.AddToClassList("setup-toggle"); tac.AddToClassList("holiday-check");
            var sel = new Toggle { text = "Use team selection where possible", value = mh.UseSelection }; sel.AddToClassList("setup-toggle"); sel.AddToClassList("holiday-check");
            var go = new Button { text = "CONFIRM HOLIDAY" }; go.AddToClassList("tool-btn"); go.AddToClassList("holiday-go");

            void Mark()
            {
                bool days = int.TryParse(field.value, out int n) && n >= 1;
                if (days) indefinite = false;
                if (picked.HasValue && (!days || (picked.Value - today).Days != n)) picked = null;   // kutuya başka sayı yazıldı: takvim seçimi düşer
                calBtn.text = picked.HasValue ? "UNTIL " + DateText(picked.Value) : "PICK A DATE";
                calBtn.EnableInClassList("active", picked.HasValue);
                if (cal.style.display == DisplayStyle.Flex) Cal();
                go.EnableInClassList("pending", days || indefinite);
                foreach (var (b, d) in quick) b.EnableInClassList("active", days && n == d && !picked.HasValue);
                indef.EnableInClassList("active", indefinite);
                foreach (var (b, o) in radios) b.EnableInClassList("active", offers == o);
                // Antrenman uyarısı (karar): tatil boyunca seçilmemiş gün varsa bu haftanın programı gün gün tekrarlanır (GameSession.HolidaySourceDay); süresiz tatilde dört haftaya bakılır
                int t0 = w.Calendar.DayIndex, unset = boot.Session == null ? 0 : boot.Session.UnsetTrainingDays(club, t0, days ? t0 + n : indefinite ? t0 + HolidayWarnDays : t0);
                trainWarn.style.display = unset > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                trainWarn.text = days ? $"Some days before {DateText(today.AddDays(n))} have no training — this week's sessions will be repeated" : "Days without training will repeat this week's sessions";   // gün sayısı yazılmaz (karar: yazılarda rakam yok)
                listed.SetEnabled(offers != HolidayOffers.RejectAll);
                sel.SetEnabled(tac.value);
            }
            void Confirm()
            {
                bool days = int.TryParse(field.value, out int n) && n >= 1;
                if (!days && !indefinite) { field.Focus(); return; }
                var r = boot.Send(new HolidayCommand { On = true, UntilTicks = days ? today.AddDays(n).Ticks : 0, Offers = offers, ListedOnly = listed.value, UseTactics = tac.value, UseSelection = sel.value });
                if (!r.Ok) { Toast(r.Message); return; }
                HideModal(); Toast(r.Message);
            }

            // RETURN DATE
            Sec("RETURN DATE");
            var opts = new VisualElement(); opts.AddToClassList("row"); opts.AddToClassList("holiday-opts");
            void Opt(string text, int days) { var b = new Button(() => { indefinite = false; picked = null; field.value = days.ToString(); field.Focus(); }) { text = text }; b.AddToClassList("tool-btn"); b.AddToClassList("holiday-opt"); opts.Add(b); quick.Add((b, days)); }
            Opt("1 WEEK", 7); Opt("1 MONTH", (today.AddMonths(1) - today).Days);
            opts.Add(calBtn);
            indef.clicked += () => { indefinite = true; picked = null; field.SetValueWithoutNotify(""); Mark(); };
            opts.Add(indef);
            card.Add(opts);
            // TAKVİM (PICK A DATE): ay görünümü — ‹ ay yıl ›, pazartesiden başlayan haftalar; bugün ve öncesi seçilemez
            void Cal()
            {
                cal.Clear();
                bool okDays = int.TryParse(field.value, out int nd) && nd >= 1;
                DateTime? chosen = picked ?? (okDays ? today.AddDays(nd) : (DateTime?)null);
                var first = new DateTime(today.Year, today.Month, 1);
                var head = new VisualElement(); head.AddToClassList("holiday-cal-head");
                var prev = new Button(() => { calMonth = calMonth.AddMonths(-1); Cal(); }) { text = "‹" }; prev.AddToClassList("tool-btn"); prev.AddToClassList("holiday-cal-nav"); prev.SetEnabled(calMonth > first); head.Add(prev);
                var title = new Label(calMonth.ToString("MMMM yyyy", UiCulture).ToUpperInvariant()); title.AddToClassList("holiday-cal-title"); head.Add(title);
                var next = new Button(() => { calMonth = calMonth.AddMonths(1); Cal(); }) { text = "›" }; next.AddToClassList("tool-btn"); next.AddToClassList("holiday-cal-nav"); head.Add(next);
                cal.Add(head);
                var dow = new VisualElement(); dow.AddToClassList("holiday-cal-row");
                foreach (var dn in new[] { "MO", "TU", "WE", "TH", "FR", "SA", "SU" }) { var l = new Label(dn); l.AddToClassList("holiday-cal-dow"); dow.Add(l); }
                cal.Add(dow);
                int lead = ((int)calMonth.DayOfWeek + 6) % 7, dim = DateTime.DaysInMonth(calMonth.Year, calMonth.Month);
                VisualElement row = null;
                for (int i = 0; i < lead + dim; i++)
                {
                    if (i % 7 == 0) { row = new VisualElement(); row.AddToClassList("holiday-cal-row"); cal.Add(row); }
                    if (i < lead) { var blank = new VisualElement(); blank.AddToClassList("holiday-cal-blank"); row.Add(blank); continue; }
                    var d = calMonth.AddDays(i - lead); var dd = d;
                    var b = new Button(() => { picked = dd; indefinite = false; field.SetValueWithoutNotify((dd - today).Days.ToString()); cal.style.display = DisplayStyle.None; Mark(); }) { text = d.Day.ToString() };
                    b.AddToClassList("holiday-cal-day");
                    b.EnableInClassList("today", d == today); b.EnableInClassList("active", chosen.HasValue && d == chosen.Value.Date);
                    if (d <= today) b.SetEnabled(false);
                    if (matchDays.TryGetValue(d, out var opp)) { var dot = new VisualElement { pickingMode = PickingMode.Ignore }; dot.AddToClassList("holiday-cal-dot"); b.Add(dot); b.tooltip = opp; }
                    row.Add(b);
                }
                while (row != null && row.childCount < 7) { var blank = new VisualElement(); blank.AddToClassList("holiday-cal-blank"); row.Add(blank); }
            }
            calBtn.clicked += () =>
            {
                bool show = cal.style.display != DisplayStyle.Flex;
                if (show)
                {
                    var at = picked ?? (int.TryParse(field.value, out int cd) && cd >= 1 ? today.AddDays(cd) : today.AddDays(1));
                    calMonth = new DateTime(at.Year, at.Month, 1); Cal();
                }
                cal.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            };
            card.Add(cal);
            var drow = new VisualElement(); drow.AddToClassList("row"); drow.AddToClassList("holiday-opts");
            drow.Add(field);
            var dl = new Label("DAYS"); dl.AddToClassList("holiday-days-label"); drow.Add(dl);
            card.Add(drow);
            field.RegisterValueChangedCallback(e => { var d = new string((e.newValue ?? "").Where(char.IsDigit).ToArray()); if (d != e.newValue) field.SetValueWithoutNotify(d); Mark(); });

            // TRANSFER OFFERS
            Sec("TRANSFER OFFERS");
            var col = new VisualElement(); col.AddToClassList("holiday-col");
            void Radio(string text, HolidayOffers o) { var b = new Button(() => { offers = o; Mark(); }) { text = text }; b.AddToClassList("tool-btn"); b.AddToClassList("holiday-radio"); col.Add(b); radios.Add((b, o)); }
            Radio("Accept all offers", HolidayOffers.AcceptAll); Radio("Only accept offers matching asking price", HolidayOffers.AskingPrice); Radio("Reject all offers", HolidayOffers.RejectAll);
            col.Add(listed);
            card.Add(col);

            // TACTICS AND TEAM SELECTION
            Sec("TACTICS AND TEAM SELECTION");
            var col2 = new VisualElement(); col2.AddToClassList("holiday-col");
            col2.Add(tac); col2.Add(sel);
            tac.RegisterValueChangedCallback(_ => Mark());
            card.Add(col2);

            Mark();
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions"); row.style.marginTop = 14;
            var nb = new Button(HideModal) { text = "CANCEL" }; nb.AddToClassList("tool-btn"); nb.style.height = 32; nb.style.paddingLeft = 18; nb.style.paddingRight = 18; nb.style.marginRight = 10; row.Add(nb);
            go.clicked += Confirm; go.style.height = 32; row.Add(go);
            card.Add(row);
            ov.Add(card);
            ov.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Escape) { HideModal(); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { Confirm(); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            ov.RegisterCallback<ClickEvent>(e => { if (e.target == ov) HideModal(); });
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => field.Focus()).ExecuteLater(30);
            _modal = ov;
        }

        /// <summary>Bu yaz (30 Haziran) sözleşmesi bitip serbest kalacak oyuncularım — GameSession.HumanContractsExpire ile aynı ölçü: A takımı ve U21; bana kiralık gelen, kiralığa giden ya da
        /// gidişi kesinleşmiş oyuncu sayılmaz.</summary>
        private static int ExpiringContracts()
        {
            var boot = GameBootstrap.Instance; var w = boot?.World; var club = boot?.MyClub; if (w == null || club == null) return 0;
            int year = w.SeasonStartDate.AddYears(1).Year;
            return w.PlayersOf(club).Concat(w.YouthOf(club)).Count(p => p.ContractUntil > 0 && p.ContractUntil <= year && w.LoanLive(p.Id) == null && w.Leaving(p) == null);
        }

        /// <summary>Koşu başladığından beri biten sözleşme hatırlatması geldi mi (GameSession.ContractReminders'ın Board mesajı: "Contract running out: …" / "Contracts running out: N players" —
        /// 1 Haziran'da ve ön sözleşme döneminin açıldığı gün). Mesaj yanıt beklemez; koşu onunla durur ki sözleşmeler tatil geçilirken sessizce bitmesin.</summary>
        private bool ContractWarningArrived(int seat)
        {
            var s = GameBootstrap.Instance?.Session; if (s == null || !_inboxAtContinue.TryGetValue(seat, out var seen)) return false;
            return s.VisibleInbox(seat).Any(m => !seen.Contains(m) && m.Kind == InboxKind.Board && m.Title != null
                && (m.Title.StartsWith("Contract running out", StringComparison.Ordinal) || m.Title.StartsWith("Contracts running out", StringComparison.Ordinal)));
        }

        /// <summary>Tatil sürerken her kare: gün sonu sürüyorsa bekler; biten sözleşme hatırlatması geldiyse tatil biter (sözleşmeler sessizce bitmesin); CONTINUE bayrağım yoksa gönderilir (gün öteki
        /// menajerleri bekliyorsa bayrak durur). CONTINUE reddedilirse tatil biter, nedeni bildirilir.</summary>
        private void HolidayTick()
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; if (s == null) return;
            if (s.DayEndPending) return;   // günün maçları arka planda sürüyor
            int seat = boot.LocalSeat;
            if (ContractWarningArrived(seat)) { if (boot.Send(new HolidayCommand { On = false }).Ok) Toast("Contracts are running out"); return; }
            if (s.ReadyFlag(seat)) return;   // gün öteki menajerleri bekliyor
            var r = boot.Send(new ContinueCommand());
            if (!r.Ok) { boot.Send(new HolidayCommand { On = false }); Toast(r.Message); }
        }

        private void RefreshHolidayButton()
        {
            if (_holidayBtn == null) return;
            _holidayBtn.style.display = _holidayRun || HolidayAvailable() ? DisplayStyle.Flex : DisplayStyle.None;
            _holidayBtn.text = _holidayRun ? "STOP  ■" : "HOLIDAY  ▶▶";
            _holidayBtn.EnableInClassList("running", _holidayRun);
            _holidayBtn.SetEnabled(_autoRun == 0);
            if (_continueBtn != null) _continueBtn.SetEnabled(_autoRun == 0 && !_holidayRun);
        }

        private void OnDisable()
        {
            var boot = GameBootstrap.Instance;
            if (boot != null) { boot.GameReady -= OnGameReady; boot.SessionReplaced -= OnSessionReplaced; boot.RemoteApplied -= OnRemoteApplied; boot.LobbyChanged -= OnLobbyChanged; boot.NetDisconnected -= OnNetDisconnected; boot.NetNotice -= Toast; }
            if (_continueBtn != null) _continueBtn.clicked -= OnContinue;
        }

        /// <summary>Draft sayfasındaki LOAD PREP LIST düğmesi: offline hazırlık listesini yükler (GameBootstrap.LoadPrepList), sonucu bildirir, sayfayı yeniler.</summary>
        public void LoadPrepList()
        {
            string msg = GameBootstrap.Instance.LoadPrepList();
            if (msg != null) Toast(msg);
            Rebuild(); RefreshTopbarPublic();
        }

        private void OnGameReady()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session;
            s.DayAdvanced -= OnDayAdvanced; s.DayAdvanced += OnDayAdvanced;
            s.ReadyChanged -= OnReadyChanged; s.ReadyChanged += OnReadyChanged;
            s.MatchReadyChanged -= OnMatchReadyChanged; s.MatchReadyChanged += OnMatchReadyChanged;
            s.DraftNotice -= OnDraftNotice; s.DraftNotice += OnDraftNotice;
            s.SeatAiChanged -= OnSeatAiChanged; s.SeatAiChanged += OnSeatAiChanged;
            s.Diagnostic -= OnDiagnostic; s.Diagnostic += OnDiagnostic;
            boot.SessionReplaced -= OnSessionReplaced; boot.SessionReplaced += OnSessionReplaced;
            boot.RemoteApplied -= OnRemoteApplied; boot.RemoteApplied += OnRemoteApplied;
            boot.LobbyChanged -= OnLobbyChanged; boot.LobbyChanged += OnLobbyChanged;
            boot.NetDisconnected -= OnNetDisconnected; boot.NetDisconnected += OnNetDisconnected;
            boot.NetNotice -= Toast; boot.NetNotice += Toast;   // host bildirimi (kayıt: "Saving game…" / "Game saved")
            var saveBtn = _doc.rootVisualElement.Q<Button>("save-btn"); var loadBtn = _doc.rootVisualElement.Q<Button>("load-btn");
            if (saveBtn != null) { saveBtn.SetEnabled(boot.CanSave); saveBtn.tooltip = boot.CanSave ? "Save the game — over its current save file, without asking" : boot.PrepMode ? Core.Data.PrepFile.Blocked : "Only the host can save"; }
            if (loadBtn != null) { loadBtn.SetEnabled(boot.CanSave && boot.HasSave); loadBtn.tooltip = boot.PrepMode ? Core.Data.PrepFile.Blocked : boot.Net == GameBootstrap.NetMode.Client ? "Only the host can load" : "Load a saved game"; }
            if (_autosaveToggle != null) { _autosaveToggle.SetEnabled(boot.CanSave); _autosaveToggle.tooltip = boot.CanSave ? "Every Monday the game is saved over the current save file, without asking" : boot.PrepMode ? Core.Data.PrepFile.Blocked : "Only the host can save"; }
            _lastStage = s.World.Draft.Stage; _lastTurn = s.World.Draft.AuctionTurnSeat;
            string prepMsg = boot.AutoLoadPrepList();   // offline hazırlık listesi (tasarım §7.10): draft açıkken, bu oyunda bir kez, sayfa çizilmeden önce
            BuildMenu();
            RefreshTopbar();
            Show(StartPage());
            if (prepMsg != null) Toast(prepMsg);
            IntroScreen.FadeOutMusic(this);   // açılış müziği kurulum boyunca çaldı; oyun başlayınca söner
            if (boot.PrepMode && boot.PrepNotice != null) { Toast(boot.PrepNotice); boot.PrepNotice = null; }   // offline hazırlık: dosya başka veriyle hazırlanmış ya da oyuncu atlanmış
            if (boot.HotSeat) ShowHandover(boot.LocalSeat);
        }

        /// <summary>İstemci yeniden eşitlendi (yeni anlık görüntü) ya da host kayıt yükledi: olaylar yeni oturuma bağlanır, kabuk yeniden çizilir.</summary>
        /// <summary>Oturumun tanı satırı (GameSession.Diagnostic: canlı maç ile gün sonu tekrarı ayrıştı — hangi maç, hangi girdi) Player.log'a yazılır; ekranda gösterilmez.</summary>
        private void OnDiagnostic(string line) => Debug.LogWarning(line);

        private void OnSessionReplaced()
        {
            EndNetOverlay();   // bağlantı geri geldi: yeniden bağlanma penceresi kalkar
            if (!GameBootstrap.Instance.IsGameReady) return;   // kurulum sürerken yeniden bağlanma: lobi sürer, kabuk henüz yok
            _history.Clear(); _holidayRun = false;   // yeni oturum (kayıt yüklendi / yeniden eşitlendi): tatil durumu yeni oturumdan yeniden eşitlenir (SyncHoliday)
            bool wasPlaying = _matchPage != null && _matchPage.RunningNow;   // maçım akıyordu: dönüşte de akar (duruyorduysa durur)
            _matchPage = null; _matchDay = null;   // eski oturumun motorları geçersiz: maç sayfası yeni anlık görüntüden yeniden kurulur — kayıtlı komutlar (devralma dâhil) aynı sahipliklerde uygulanır
            OnGameReady();
            if (GameBootstrap.Instance.Net == GameBootstrap.NetMode.Client) Toast("Synchronised with the host");
            ResumeMatch(wasPlaying);
        }

        // --- Ağ: başka koltuktan gelen komut uygulandı → bir sonraki karede (olay dağıtımı dışında) yenile; evre/sıra değiştiyse açılış sayfasına ---
        private bool _remoteDirty;
        private DraftStage _lastStage; private int _lastTurn = -1;

        private void OnRemoteApplied(int seat, Command cmd)
        {
            if (cmd is InboxReadCommand) return;    // mesaj okundu bildirimi (yalnız gösterim; okuyan ekranında zaten işaretledi): menü / sayfa yenilenmez — gelen kutusu yeniden kurulup seçim kaymasın
            if (cmd is MatchWatchCommand) return;   // maç seyri bildirimi (yalnız gösterim): maç ekranı seyredenleri kendi okur — menü / sayfa yenilenmez
            if (cmd is MatchProgressCommand mpc && mpc.Chain != int.MaxValue) return;   // maç ilerlemesi (saniyede bir gelir; yalnız gösterim): menü / üst şerit / sayfa yenilenmez — maç ve skor sayfaları kendi okur. "Maçım bitti" (sonsuz) bildirimi geçer: hazır noktası değişir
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
                if (stageChanged && !d.Active && d.Resolved) OpenAfterDraft();   // başka koltuğun son gönderimiyle draft kapandı: gelen kutusu, Welcome seçili
                else if (stageChanged) { _history.Clear(); Show(StartPage()); Toast(StageToast(d)); }
                else if (turnChanged) { if (d.AuctionTurnSeat == boot.LocalSeat) { Show(StartPage()); Toast("Auction: your turn"); } else Rebuild(); }
                else if (cmd is MatchReadyCommand && TryStartMatch()) { }   // son menajer de GO TO MATCH dedi: maç ekranı herkeste birlikte açılır
                else if (cmd is MatchTakeoverCommand) { var tc = boot.World.GetHumanClub(cmd.Seat); Toast($"{(tc == null ? "A manager" : string.IsNullOrEmpty(tc.ManagerName) ? tc.DisplayName : tc.ManagerName)} dropped — the assistant has taken charge of {tc?.DisplayName}'s match"); }   // maç sayfası komutu kendi uygular
                else if (_current is MatchPage) { }   // maç ekranı kendi yeniler (komutları ve ilerlemeyi her karede okur); ağdan gelen her komutta yeniden kurulmasın — duraklatılmışken 0-0 0' görünüyor, görünüm sıfırlanıyordu
                else if (cmd is DraftToggleCommand && PlayerCols.DraftChanged != null) PlayerCols.DraftChanged();   // başka menajerin + ADD / − REMOVE'u: liste yerinde yenilenir (sayfa yeniden kurulunca herkesin listesi başa kayıyordu)
                else if (cmd is DraftToggleCommand && cmd.Seat != boot.LocalSeat && (_current is SearchPage || _current is ScoutingPage)) { }   // başkasının seçimi benim arama / scouting listemi değiştirmez: kaydırma yerinde kalsın
                else if (cmd is StaffCommand smc && (smc.Op == StaffOp.Hire || smc.Op == StaffOp.Fire) && cmd.Seat != boot.LocalSeat && !(_current is StaffPage)) { }   // başka menajerin sezon içi personel alımı / kovması: yalnız Staff sayfası açıkken yenilenir (işe alınabilecekler listesi değişir)
                else if (cmd.Seat != boot.LocalSeat && !AffectsOthers(cmd)) { }   // başkasının kendi kulübüne ait komutu (kadro, taktik, antrenman, kısa liste, bilet…) benim sayfamı değiştirmez: yeniden kurulmaz — gelen kutusunda okunan mesaj, listelerin kaydırması yerinde kalır
                else Rebuild();
            });
        }

        /// <summary>Başka koltuğun komutu benim ekranımda görünen bir şeyi değiştirir mi? Yalnızca kulüpler arası / paylaşılan durum: draft (liste teslimi, açık artırma teklifi, pazarlık, imza, kiralık kararı),
        /// transfer teklifi / geri çekme, kulübe teklif / yanıt / geri çekme (karşı insan menajerin yanıtı açık teklif sayfamı yeniler), hazırlık maçı teklifi. Gün ilerlemesi DayAdvanced ile, hazır noktaları üst şeritle, maç ekranı kendi döngüsüyle yenilenir.</summary>
        private static bool AffectsOthers(Command cmd) =>
            cmd is DraftSubmitCommand || cmd is DraftPicksSubmitCommand || cmd is StaffCommand || cmd is AuctionBidCommand || cmd is NegotiateOfferCommand || cmd is NegotiateDropCommand || cmd is NegotiationDoneCommand
            || cmd is SignSubmitCommand || cmd is LoanDecideCommand || cmd is ContractOfferCommand || cmd is TransferWithdrawCommand
            || cmd is TransferBidCommand || cmd is TransferBidRespondCommand || cmd is TransferBidWithdrawCommand || cmd is FriendlyCommand || cmd is SetupClubCommand || cmd is SetManagerNameCommand || cmd is SetupDoneCommand;

        private static string StageToast(DraftState d)
        {
            if (!d.Active || d.Resolved) return "Draft complete — squads are set, the season can begin";
            switch (d.Stage)
            {
                case DraftStage.AuctionPrep: return "All lists are in — answer the loan question";
                case DraftStage.Auction: return "The auction has started";
                case DraftStage.Negotiation: return DealPageId == "signing" ? "Signing stage: pick your contracts" : "Negotiation stage";
                case DraftStage.Lists: return "Lists reopened — check your draft list";
                case DraftStage.Staff: return "Hire your coaches and scouts";
                default: return null;
            }
        }

        /// <summary>Lobi değişti (katılım / kopma): üst şerit yenilenir; oyun içinde bir koltuk koptuysa ya da döndüyse herkese bildirim ("X dropped — waiting for them to reconnect" / "X is back"). Kopan koltuk için başka hiçbir
        /// şey yapılmaz — beklenir (maçtaysa herkesin maç ekranı da bekler); yarıdaki maçını yapay zekâya yalnız host devreder (maç ekranındaki düğme / üst şeritteki liste; MatchTakeoverCommand bildirimi ayrı).</summary>
        private void OnLobbyChanged()
        {
            RefreshTopbar();
            var boot = GameBootstrap.Instance; if (boot?.World == null || !boot.Networked || !boot.IsGameReady) return;
            var now = new HashSet<int>(boot.Lobby().Where(l => l.Connected).Select(l => l.Seat));
            if (_lastConnected != null)
            {
                foreach (int s in _lastConnected.Where(s => !now.Contains(s))) { var hc = boot.World.GetHumanClub(s); Toast($"{Who(hc, s)} dropped — waiting for them to reconnect"); }
                foreach (int s in now.Where(s => !_lastConnected.Contains(s))) { var hc = boot.World.GetHumanClub(s); if (s != boot.LocalSeat) Toast($"{Who(hc, s)} is back"); }
            }
            _lastConnected = now;
            string Who(Core.Model.Club hc, int s) => hc == null ? $"Seat {s + 1}" : string.IsNullOrEmpty(hc.ManagerName) ? hc.DisplayName : hc.ManagerName;
        }
        private HashSet<int> _lastConnected;

        /// <summary>İstemci: host bağlantısı koptu → oyun KENDİLİĞİNDEN yeniden bağlanmayı dener (karar: kopan beklenir; çevrimiçi oyunda "Stay offline" yok). Kapatılamayan pencere — "Connection lost",
        /// altında durum ("Reconnecting… (attempt 3)" ya da host'un ret nedeni) ve tek düğme QUIT GAME; NetReconnectSeconds aralıkla GameBootstrap.Reconnect (aynı kimlik → aynı koltuk).
        /// Host'un anlık görüntüsü gelince (OnSessionReplaced) pencere kalkar, maç kaldığı saniyeden sürer. Bu sürede komut işlenmez (GameBootstrap.HostLost), maç ekranı bekler (MatchPage.NetHold).</summary>
        private VisualElement _netOverlay; private Label _netOverlayMsg; private IVisualElementScheduledItem _netRetry; private int _netTries;
        private void OnNetDisconnected()
        {
            RefreshTopbar();
            if (_netOverlay != null) return;   // pencere açık: deneme sürüyor
            var ov = new VisualElement { name = "net-overlay", focusable = true }; ov.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card");
            var title = new Label("Connection lost"); title.AddToClassList("modal-title"); card.Add(title);
            _netOverlayMsg = new Label("Reconnecting…"); _netOverlayMsg.AddToClassList("modal-question"); card.Add(_netOverlayMsg);
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions");
            var quit = new Button(() =>
            {
                GameBootstrap.Instance?.StopNetwork();
                Core.Data.GameLog.Close();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }) { text = "QUIT GAME" };
            quit.AddToClassList("tool-btn"); quit.style.height = 32; quit.style.paddingLeft = 18; quit.style.paddingRight = 18; row.Add(quit);
            card.Add(row); ov.Add(card);
            _doc.rootVisualElement.Add(ov);
            _netOverlay = ov; _netTries = 0;
            double every = Math.Max(1.0, Core.Model.GameConfig.Current.NetReconnectSeconds);
            _netRetry = ov.schedule.Execute(NetRetry).Every((long)(every * 1000));
        }
        /// <summary>Yeniden bağlanma denemesi (zamanlayıcı): deneme sürüyorsa beklenir; reddedildiyse nedeni yazılır ve yeniden denenir; bağlantı kurulup anlık görüntü gelince OnSessionReplaced pencereyi kapatır.</summary>
        private void NetRetry()
        {
            var boot = GameBootstrap.Instance; if (boot == null || _netOverlay == null) return;
            if (!boot.HostLost) { EndNetOverlay(); return; }   // bağlantı geri geldi (anlık görüntü işlendi)
            if (boot.JoinPending) return;                       // TCP bağlanıyor ya da host'un dünyası bekleniyor
            string refused = boot.JoinRefused;
            _netTries++;
            if (_netOverlayMsg != null) _netOverlayMsg.text = refused != null ? $"The host refused: {refused}" : $"Reconnecting… (attempt {_netTries})";
            boot.Reconnect(err => { if (err != null && _netOverlayMsg != null) _netOverlayMsg.text = $"{err} — trying again… (attempt {_netTries})"; });
        }
        private void EndNetOverlay()
        {
            _netRetry?.Pause(); _netRetry = null;
            _netOverlay?.RemoveFromHierarchy(); _netOverlay = null; _netOverlayMsg = null;
        }

        /// <summary>Koltuğun açılış sayfası: draft listesi bekliyorsa Draft, açık artırma sürüyorsa Auction, yoksa Home.</summary>
        private Page StartPage()
        {
            var boot = GameBootstrap.Instance; var d = boot.World.Draft;
            if (d.Active && !d.Resolved)
            {
                if (d.Stage == DraftStage.Staff && !(d.Seats[boot.LocalSeat]?.StaffDone ?? true)) return _pages.First(p => p.Id == "staff-draft");
                if (d.Stage == DraftStage.Lists && !(d.Seats[boot.LocalSeat]?.Submitted ?? true)) return _pages.First(p => p.Id == "draft");
                if (d.Stage == DraftStage.AuctionPrep) return _pages.First(p => p.Id == "auction-prep");
                if (d.Stage == DraftStage.Auction) return _pages.First(p => p.Id == "auction");
                if (d.Stage == DraftStage.Negotiation && !(d.Seats[boot.LocalSeat]?.NegotiationDone ?? true)) return _pages.First(p => p.Id == DealPageId);
            }
            return _pages.First(p => p.Id == "home");
        }

        /// <summary>Draft'ın 3. evresinin sayfası: doğrudan imza (varsayılan) ya da pazarlık (GameConfig.DraftDirectSigning = false).</summary>
        private static string DealPageId => Core.Model.GameConfig.Current.DraftDirectSigning ? "signing" : "negotiation";

        /// <summary>Personelini göndermemiş sıradaki koltuk (−1 = herkes gönderdi).</summary>
        private int NextStaffSeat()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var d = boot.World.Draft;
            for (int i = 1; i <= Core.Model.World.HumanSeats; i++)
            {
                int k = (boot.LocalSeat + i) % Core.Model.World.HumanSeats;
                if (s.SeatOccupied[k] && !(d.Seats[k]?.StaffDone ?? true)) return k;
            }
            return -1;
        }

        /// <summary>SUBMIT STAFF sonrası: sıcak koltukta sıradaki menajere geçer; herkes gönderdiyse draft kapandı → başlangıç sayfası (Home).</summary>
        public void AfterStaffSubmitted()
        {
            var boot = GameBootstrap.Instance; var d = boot.World.Draft;
            if (d.Active && d.Stage == DraftStage.Staff)
            {
                int nx = NextStaffSeat();
                if (nx >= 0 && boot.HotSeat) { SwitchSeat(nx); return; }
                Rebuild(); RefreshTopbar(); return;
            }
            OpenAfterDraft();   // herkes gönderdi: draft kapandı → gelen kutusu, Welcome seçili
        }

        /// <summary>Draft kapanınca açılış: menü ve üst şerit yenilenir (draft düğmesi kalkar), gelen kutusu Welcome (kulüp kartı) mesajıyla açılır.</summary>
        private void OpenAfterDraft()
        {
            var boot = GameBootstrap.Instance;
            BuildMenu(); RefreshTopbar();
            _history.Clear();
            InboxPage.FocusWelcome(boot.LocalSeat);
            ShowPage("inbox");
            Toast(StageToast(boot.World.Draft));
        }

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

        /// <summary>Menajer pazarlığı / imzayı bitirdi: sıradaki bitirmemiş koltuğa geç; herkes bitirdiyse personel adımı (Staff) açıldı → personel sayfası (havuz yoksa draft kapandı → Home).</summary>
        public void AfterNegotiationDone()
        {
            var boot = GameBootstrap.Instance; var d = boot.World.Draft;
            BuildMenu(); RefreshTopbar();
            int nx = d.Active && d.Stage == DraftStage.Negotiation ? NextNegotiationSeat() : -1;
            if (nx >= 0 && boot.HotSeat) SwitchSeat(nx);
            else if (!d.Active) OpenAfterDraft();   // personel havuzu yok: imzalarla draft kapandı → gelen kutusu, Welcome seçili
            else { _history.Clear(); Show(StartPage()); Rebuild(); if (d.Stage == DraftStage.Staff) Toast(StageToast(d)); }   // herkes imzaladı → personel adımı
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
            else { _history.Clear(); Show(StartPage()); if (d.Stage != DraftStage.Auction) Toast("Auction finished"); }
        }

        public void RefreshTopbarPublic() { BuildMenu(); RefreshTopbar(); }

        // --- Kısa uyarı (komut reddi vb.): alt ortada 2,5 sn görünür ---
        private Label _toast;
        public void Toast(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            text = ClubNames.Shorten(GameBootstrap.Instance?.World, text);   // çekirdeğin bildirimi tam kulüp adı taşır: ekranda puan cetvelindeki kısa adla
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
            var t = new Label(club.DisplayName.ToUpperInvariant()); t.AddToClassList("handover-title"); t.style.color = SetupFlow.ParseColor(club.PrimaryColor, Color.white); ov.Add(t);
            var m = new Label($"{club.ManagerName} — it's your turn"); m.AddToClassList("handover-sub"); ov.Add(m);
            var d = new Label(boot.World.Calendar.Today.ToString("dddd d MMMM yyyy", UiCulture)); d.AddToClassList("handover-date"); ov.Add(d);
            var b = new Button(HideHandover) { text = "TAKE OVER  ▶" }; b.AddToClassList("setup-btn"); b.style.marginTop = 26; ov.Add(b);
            ov.RegisterCallback<KeyDownEvent>(e => { HideHandover(); e.StopPropagation(); }, TrickleDown.TrickleDown);
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => ov.Focus()).ExecuteLater(30);
            _handover = ov;
        }

        private void HideHandover() { _handover?.RemoveFromHierarchy(); _handover = null; }

        // --- Onay penceresi (FM'deki "Scout Player" gibi): başlık, soru, açıklama, YES / NO; Esc = No. extra: açıklama ile düğmeler arasına konan öğe (scout seçimi gibi) ---
        private VisualElement _modal;
        public void Confirm(string title, string question, string body, Action onYes, string yes = "Yes", string no = "No", Action onNo = null, VisualElement extra = null)
        {
            _modal?.RemoveFromHierarchy();
            void No() { HideModal(); onNo?.Invoke(); }
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card");
            var t = new Label(title); t.AddToClassList("modal-title"); card.Add(t);
            var w = GameBootstrap.Instance?.World;   // çekirdeğin yazısı tam kulüp adı taşıyabilir: kısa adla
            var q = new Label(ClubNames.Shorten(w, question)); q.AddToClassList("modal-question"); card.Add(q);
            if (!string.IsNullOrEmpty(body)) { var b = new Label(ClubNames.Shorten(w, body)); b.AddToClassList("modal-body"); card.Add(b); }
            if (extra != null) card.Add(extra);
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions");
            var yb = new Button(() => { HideModal(); onYes?.Invoke(); }) { text = yes }; yb.AddToClassList("setup-btn"); yb.AddToClassList("compact"); row.Add(yb);
            // no == null: tek düğmeli pencere (gün kilidi — iş yapılmadan geçilemez: "sonra" seçeneği yok); Esc ve dışarı tık yine pencereyi kapatır
            if (no != null) { var nb = new Button(No) { text = no }; nb.AddToClassList("tool-btn"); nb.style.marginLeft = 10; nb.style.height = 32; nb.style.paddingLeft = 18; nb.style.paddingRight = 18; row.Add(nb); }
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

        /// <summary>Sayfaların kendi kartıyla açtığı pencere (hazırlık maçı vb.): Esc ya da dışarı tık kapatır; kart içeriği çağıranın.
        /// dismissable false: Esc ve dışarı tık kapatmaz — pencere yalnız kendi düğmeleriyle kapanır (maçtaki TACTICS & SUBS onaylanmamış taslak varken: yanlışlıkla taslak atılmasın).</summary>
        public void ShowModal(VisualElement card, bool dismissable = true)
        {
            _modal?.RemoveFromHierarchy();
            var ov = new VisualElement { name = "modal", focusable = true }; ov.AddToClassList("modal");
            ov.Add(card);
            ov.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { if (dismissable) HideModal(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            ov.RegisterCallback<ClickEvent>(e => { if (e.target == ov && dismissable) HideModal(); });
            _doc.rootVisualElement.Add(ov);
            ov.schedule.Execute(() => ov.Focus()).ExecuteLater(30);
            _modal = ov;
        }
        public void CloseModal() => HideModal();

        // --- Açılır menü (oyuncu adına sağ tık — PlayerMenu): imlecin yanında, ekrana sığacak biçimde; dışarı tık, Esc ya da sayfa değişimi kapatır ---
        private VisualElement _popup;
        /// <summary>Açılır menü açık mı (liste satırına sağ tıkta seçim değişse de oyuncu sayfası açılmasın).</summary>
        public bool PopupOpen => _popup != null;
        /// <summary>Maç ekranı açık mı (oyuncu menüsünün işinden sonra sayfa yeniden çizilmez — maç ekranı kendi akışında yenilenir).</summary>
        public bool OnMatchScreen => _current is MatchPage;
        public void ShowPopup(VisualElement menu, Vector2 worldPos)
        {
            HidePopup();
            var root = _doc.rootVisualElement;
            var ov = new VisualElement { name = "popup-layer", focusable = true }; ov.AddToClassList("popup-layer");
            ov.RegisterCallback<PointerDownEvent>(e => { if (e.target == ov) { HidePopup(); e.StopPropagation(); } });   // menünün dışına tık (sol ya da sağ) kapatır
            ov.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Escape) { HidePopup(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            var at = root.WorldToLocal(worldPos);
            menu.style.position = UnityEngine.UIElements.Position.Absolute; menu.style.left = at.x + 2; menu.style.top = at.y + 2;
            menu.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                float rw = root.resolvedStyle.width, rh = root.resolvedStyle.height, mw = menu.resolvedStyle.width, mh = menu.resolvedStyle.height;
                if (at.x + 2 + mw > rw - 4) menu.style.left = Math.Max(4, at.x - mw - 2);   // sağa sığmazsa imlecin soluna, alta sığmazsa üstüne
                if (at.y + 2 + mh > rh - 4) menu.style.top = Math.Max(4, at.y - mh - 2);
            });
            ov.Add(menu); root.Add(ov);
            _popup = ov;
            ov.schedule.Execute(() => ov.Focus()).ExecuteLater(10);
        }
        public void HidePopup() { _popup?.RemoveFromHierarchy(); _popup = null; }

        private void HideModal() { _modal?.RemoveFromHierarchy(); _modal = null; }

        // --- Sayfa geçmişi: menü dışı sayfalar (oyuncu, kulüp…) Open ile açılır, Back ile geri dönülür ---
        private readonly List<(Page page, string tab)> _history = new List<(Page, string)>();
        /// <summary>GERİ DÖNÜNCE KALDIĞIN YER (karar): Open ile ayrılınan sayfanın kaydırma konumları (sayfadaki bütün kaydırma görünümleri, belge sırasıyla — listelerin içindekiler dâhil);
        /// Back o sayfayı yeniden kurunca aynı sırayla geri yazılır (Draft'ta oyuncuya tıklayıp dönünce liste baştan değil, bırakılan satırdan açılır). Yalnız geçmişteki sayfalar için tutulur.</summary>
        private readonly Dictionary<Page, List<Vector2>> _backScroll = new Dictionary<Page, List<Vector2>>();

        /// <summary>Menüde olmayan bir sayfayı (oyuncu detayı vb.) geçmişe ekleyerek açar.</summary>
        public void Open(Page page, string tab = null)
        {
            if (_current != null)
            {
                _history.Add((_current, _currentTab));
                _backScroll[_current] = _pageHost.Query<ScrollView>().ToList().Select(sv => sv.scrollOffset).ToList();   // dönüşte kaldığı yer
                foreach (var k in _backScroll.Keys.Where(k => !_history.Any(h => h.page == k)).ToList()) _backScroll.Remove(k);   // geçmişten düşmüş sayfalarınki atılır
            }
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
            _backScroll.TryGetValue(p, out var scroll); _backScroll.Remove(p);
            Show(p, t, scroll);   // sayfa ayrıldığı kaydırma konumuyla açılır
        }

        /// <summary>Draft sayfası yalnızca liste evresinde, Auction yalnızca açık artırma evresinde görünür.</summary>
        private bool PageVisible(Page p)
        {
            var d = GameBootstrap.Instance?.World?.Draft;
            bool on = d != null && d.Active && !d.Resolved;
            if (p.Id == "draft") return on && d.Stage == DraftStage.Lists;
            if (p.Id == "staff-draft") return on && d.Stage == DraftStage.Staff;
            if (p.Id == "staff") return !on;   // kulübün personel sayfası draft bitince (personel draft'ın son adımında seçilir)
            if (p.Id == "auction") return on && d.Stage == DraftStage.Auction;
            if (p.Id == "auction-prep") return on && d.Stage == DraftStage.AuctionPrep;
            if (p.Id == "negotiation" || p.Id == "signing") return on && d.Stage == DraftStage.Negotiation && p.Id == DealPageId;
            if (p.Id == "matchday") { var w = GameBootstrap.Instance?.World; var s = GameBootstrap.Instance?.Session; return !on && w != null && s != null && s.MainMatchesOn(w.Calendar.Today).Any(m => !m.Played); }
            if (p.Id == "scores") return false;   // menüde yok: maç sonrasında kendiliğinden açılır, üst şeritteki LATEST SCORES ▶ geri getirir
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
                var icon = new Label(p.Icon); icon.AddToClassList("menu-icon"); if (p.Id == "world") icon.AddToClassList("world");   // World'ün simgesi (renkli emoji) ötekilerden küçük
                b.Add(icon);
                b.Add(new Label(p.Title));
                if (p.Id == "inbox") { var badge = new Label { name = "inbox-badge" }; badge.AddToClassList("menu-badge"); b.Add(badge); }   // okunmamış mesaj sayısı
                _menu.Add(b);
            }
            RefreshInboxBadge();
        }

        /// <summary>Menüdeki Inbox satırının rozeti: yerel koltuğun okunmamış mesaj sayısı (0 ise gizli). Menü kurulunca, gün ilerleyince (üst şerit) ve mesaj okununca yenilenir.</summary>
        public void RefreshInboxBadge()
        {
            var badge = _menu?.Q<Label>("inbox-badge"); if (badge == null) return;
            var boot = GameBootstrap.Instance; var s = boot?.Session;
            int n = s == null || boot.LocalSeat < 0 || boot.LocalSeat >= s.Inbox.Length ? 0 : s.VisibleInbox(boot.LocalSeat).Count(m => !m.Read);   // tarihi gelmemiş (zamanlanmış) haberler sayılmaz
            badge.text = n > 99 ? "99+" : n.ToString();
            badge.style.display = n > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if ((n > 0) != _hadUnread) { _hadUnread = n > 0; RefreshContinueButton(); }   // MESSAGES ↔ CONTINUE: son okunmamış okununca (ya da yeni mesaj gelince) düğme hemen değişir
        }
        private bool _hadUnread;

        /// <summary>Düğme MESSAGES mı: draft sürmüyor, gün sonu arka planda oynanmıyor, CONTINUE denmemiş (WAITING… değil) ve gelen kutusunda okunmamış mesaj var (tarihi gelmemiş zamanlanmış haber sayılmaz).</summary>
        private bool ShowMessages()
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; var w = boot?.World;
            if (s == null || w == null || boot.PrepMode || s.DayEndPending || boot.LocalSeat < 0 || boot.LocalSeat >= s.Inbox.Length) return false;
            if (w.Draft != null && w.Draft.Active && !w.Draft.Resolved) return false;
            if (s.SeatOccupied[boot.LocalSeat] && s.IsReady(boot.LocalSeat)) return false;
            return s.VisibleInbox(boot.LocalSeat).Any(m => !m.Read);
        }

        public void Show(Page page, string tab = null) => Show(page, tab, null);

        /// <summary>scroll: Back'in verdiği, sayfanın ayrıldığı andaki kaydırma konumları (yoksa olağan kural — Rebuild).</summary>
        private void Show(Page page, string tab, List<Vector2> scroll)
        {
            _current = page;
            HideBadgeStrip(); HideDotPop(); HidePopup();   // üstüne gelince etiketi ve açılır menü de eski sayfaya aittir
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
            Rebuild(scroll);
            if (ScoresLive || MatchPending()) RefreshTopbar();   // düğme yazısı bulunduğum sayfaya göre: maç sonrası bekleme (LATEST SCORES'ta WAITING…, başka sayfada LATEST SCORES ▶); maç günü (Tactics'te GO TO MATCH ▶, başka sayfada GO TO TACTICS ▶)
        }

        /// <summary>Geçerli sayfayı yeniden çizer (veri değişince).</summary>
        public void Rebuild() => Rebuild(null);

        /// <summary>restore: geri yazılacak kaydırma konumları (Back — sayfanın ayrıldığı an); null ise o anki sayfanınkiler (yeniden kurulan sayfa başa kaymaz).</summary>
        private void Rebuild(List<Vector2> restore)
        {
            if (_current == null || GameBootstrap.Instance?.World == null) return;
            RefreshInboxBadge();   // komut sonrası gelen mesajlar (scout raporu, teklif…) rozete yansısın
            HideBadgeStrip();      // açık INF şeridi eski satıra aittir
            HideDotPop();          // üstüne gelince etiketi de (rozet açıklaması — ör. sağ tıkla kadrodan çıkarılan sakatın "Knock to the knee…" yazısı yeni satırın üstünde kalıyordu)
            // Kaydırma yerinde kalır: sayfadaki bütün kaydırma görünümlerinin (listelerin içindekiler dâhil) konumu belge sırasıyla saklanır, yeni sayfa yerleşince aynı sırayla geri yazılır —
            // ağdan gelen komut, gün ilerlemesi ya da yanıt sonrası yeniden kurulan sayfa başa kaymaz
            var offsets = restore ?? _pageHost.Query<ScrollView>().ToList().Select(sv => sv.scrollOffset).ToList();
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
            RefreshInboxBadge();
            _clubName.text = club?.DisplayName ?? "—";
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
            RefreshNextMatch(boot, club);
            _brandSub.text = $"Season {w.Calendar.Season}";
            _dateLabel.text = w.Calendar.Today.ToString("ddd d MMM yyyy", UiCulture);
            bool hasEvent = w.Calendar.EventsOn(w.Calendar.Today).Any();
            _dateLabel.EnableInClassList("today-event", hasEvent);
            RefreshAutoButtons();   // INSTANT RESULT yalnız kendi maç günümde açık

            _readyDots.Clear();
            var lobby = boot.Networked ? boot.Lobby() : null;
            for (int s = 0; s < Core.Model.World.HumanSeats; s++)
            {
                if (!boot.Session.SeatOccupied[s]) continue;
                var d = new VisualElement(); d.AddToClassList("ready-dot");
                var ls = lobby?.FirstOrDefault(l => l.Seat == s);
                bool hol = boot.Session.OnHoliday(s);   // menajer tatilde (mavi nokta; beklenmez)
                bool ai = boot.Session.SeatAi[s] || hol;   // vekil yönetim: koltuk yapay zekâda (mavi nokta; beklenmez)
                bool offline = ls != null && !ls.Connected && !ai;
                bool done = boot.Session.SeatDone(s);   // adıma göre: draft'ta liste / kredi / sıra / pazarlık, maç günü GO TO MATCH, diğer günler CONTINUE
                d.EnableInClassList("ready", done && !ai);
                d.EnableInClassList("offline", offline);
                d.EnableInClassList("ai", ai);
                var hc = w.GetHumanClub(s); string who = hc == null ? $"Seat {s + 1}" : string.IsNullOrEmpty(hc.ManagerName) ? "Manager " + (s + 1) : hc.ManagerName;   // yalnız menajer adı (kulüp yazılmaz)
                string status = hol ? "on holiday" : ai ? "AI in charge" : offline ? "not connected" : done ? "ready" : "waiting";
                d.tooltip = $"{who}: {status}";
                // Üstüne gelince kim olduğu: küçük etiket (çalışma zamanında ipucu balonu çıkmıyor)
                var dd = d; string txt = $"{who}  —  {status}";
                d.RegisterCallback<MouseEnterEvent>(_ => ShowDotPop(dd, txt));
                d.RegisterCallback<MouseLeaveEvent>(_ => HideDotPop());
                _readyDots.Add(d);
            }
            if (_netLabel == null)
            {
                _netLabel = _doc.rootVisualElement.Q<Label>("net-label");
                _netLabel?.RegisterCallback<ClickEvent>(_ => { if (GameBootstrap.Instance.Net == GameBootstrap.NetMode.Host) ShowManagers(); });   // host: menajer listesi (adres, kim bağlı, AI devri)
            }
            if (_netLabel != null)
            {
                string nt = ""; string cls = "";
                if (boot.Net == GameBootstrap.NetMode.Host)
                {
                    int con = lobby?.Count(l => l.Connected) ?? 1, tot = lobby?.Count ?? 1, ais = lobby?.Count(l => !l.Connected && boot.Session.SeatAi[l.Seat]) ?? 0;
                    nt = $"HOST · {con}/{tot}" + (ais > 0 ? $" · AI {ais}" : ""); cls = con + ais < tot ? "warn" : "ok";
                    _netLabel.tooltip = $"Hosting on port {boot.NetPort} — {string.Join(", ", SuperLig.Core.Net.TcpTransport.LocalAddresses())} — click for the managers";
                }
                else if (boot.Net == GameBootstrap.NetMode.Client) { bool on = boot.Client != null && boot.Client.Connected; nt = on ? "ONLINE" : "OFFLINE"; cls = on ? "ok" : "bad"; _netLabel.tooltip = boot.NetStatus; }
                _netLabel.text = nt; _netLabel.style.display = nt.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                _netLabel.EnableInClassList("ok", cls == "ok"); _netLabel.EnableInClassList("warn", cls == "warn"); _netLabel.EnableInClassList("bad", cls == "bad");
                _netLabel.EnableInClassList("clickable", boot.Net == GameBootstrap.NetMode.Host);
            }
            RefreshContinueButton();
        }

        /// <summary>Üst şeritteki ana düğmenin yazısı ve durumu (CONTINUE / MESSAGES / MUST RESPOND / maç akışı / draft adımları). RefreshTopbar sonunda ve okunmamış sayısı değişince (RefreshInboxBadge) çağrılır.</summary>
        private void RefreshContinueButton()
        {
            var boot = GameBootstrap.Instance; var w = boot?.World; if (_continueBtn == null || w == null || boot.Session == null) return;
            string HandOver(int nx) => nx < 0 ? "WAITING…" : boot.HotSeat ? $"HAND OVER TO {w.GetHumanClub(nx)?.ShortName}  ▶" : "WAITING…";   // çevrimiçi: kimin beklendiği noktalardan okunur (ad yazılmaz)
            bool waiting = boot.Session.IsReady(boot.LocalSeat) && boot.Session.SeatOccupied[boot.LocalSeat];
            var draft = w.Draft;
            bool draftOn = draft.Active && !draft.Resolved;
            bool listPending = draftOn && draft.Stage == DraftStage.Lists && !(draft.Seats[boot.LocalSeat]?.Submitted ?? true);
            bool prePicks = listPending && draft.Seats[boot.LocalSeat].Phase == DraftPhase.PrePicks;
            bool staffPending = draftOn && draft.Stage == DraftStage.Staff && !(draft.Seats[boot.LocalSeat]?.StaffDone ?? true);
            string text; bool dim;
            if (boot.PrepMode) { text = "DRAFT PREP"; dim = true; }   // offline hazırlık: gün ilerlemez, liste gönderilmez (düğme yalnız kipi gösterir)
            else if (staffPending) { text = "DRAFT: SUBMIT YOUR STAFF"; dim = true; }
            else if (draftOn && draft.Stage == DraftStage.Staff) { int nx = NextStaffSeat(); text = HandOver(nx); dim = nx < 0 || !boot.HotSeat; }
            else if (prePicks) { text = "DRAFT: SUBMIT YOUR PICKS"; dim = true; }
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
            else if (ShowMessages()) { text = "MESSAGES  ▶▶"; dim = false; }   // okunmamış mesaj var: düğme sıradakini (en eski okunmamış) açar — hepsi okununca CONTINUE / MUST RESPOND / maç akışı
            else if (boot.Session.PendingResponse(boot.LocalSeat)) { text = "MUST RESPOND"; dim = false; }   // gelen kutusunda yanıtsız soru: gün ilerlemez
            else if (!waiting && MatchPending())
            {
                // Maç günü akışı: CONTINUE → günün maçları · CONTINUE → Tactics (maç kadrosu) · GO TO MATCH → (çevrimiçi: herkes basınca) maç ekranı
                if (boot.Session.MatchReady(boot.LocalSeat))
                {
                    bool othersWaiting = boot.Session.MatchWaitingSeats().Any();
                    text = othersWaiting ? "WAITING…" : "GO TO MATCH  ▶"; dim = othersWaiting;   // kimin beklendiği noktalardan okunur (ad yazılmaz; düğme sabit ende)
                }
                else { text = MdStage >= 2 ? (_current is TacticsPage ? "GO TO MATCH  ▶" : "GO TO TACTICS  ▶") : "CONTINUE  ▶▶"; dim = false; }   // maça yalnız Tactics sayfasından çıkılır: başka sayfadaysam (geri gidip günün maçlarına baktım) düğme önce oraya döndürür
            }
            else if (waiting && ScoresLive) { bool here = _current is LatestScoresPage; text = here ? "WAITING…" : "LATEST SCORES  ▶"; dim = here; }   // maçım bitti, CONTINUE dedim, gün öteki menajerleri bekliyor: skor sayfasındaysam WAITING…, başka sayfadaysam düğme skorlara götürür
            else { text = waiting ? "WAITING…" : "CONTINUE  ▶▶"; dim = waiting; }
            _continueBtn.text = text;
            _continueBtn.EnableInClassList("waiting", dim);
            _continueBtn.EnableInClassList("response", text == "MUST RESPOND");
            _continueBtn.tooltip = boot.PrepMode ? "Offline preparation — your list is saved on this PC" : draftOn ? "The season starts when the draft is resolved" : "";
            RefreshHolidayButton();
        }

        // ---------- Üst şerit: sıradaki maç (kulüp ve menajer adının sağında, her sayfada) ----------
        private VisualElement _nextBox, _nextLogo; private Label _nextClub, _nextInfo, _nextWhen; private Core.Model.Club _nextOpp; private string _nextSig;
        private const float NextLogoSize = 30f;   // orta boy amblem (kulübün kendi amblemi 34 px)
        /// <summary>Sıradaki maç (GameSession.NextMatch — bugün oynanmamış maç dâhil): rakibin amblemi, adı ve hemen yanında (H) / (A) — ev sahibi miyim; adın sağında soluk yazıyla yarışma bilgisi —
        /// lig maçında ligin adı ve rakibin sırası ("Premier League · 7th"; rakip henüz maç oynamadıysa yalnız ligin adı), kupa maçında kupa ve tur ("FA Cup · Third round",
        /// "Europa League · League phase · Matchday 6"), hazırlık maçında "Friendly"; altta kalan gün (today / tomorrow / in N days). Tıklanınca rakibin kulüp sayfası.
        /// Sıradaki maç yoksa (draft, sezon arası) görünmez. Sıra yalnız maç ya da gün değişince yeniden hesaplanır.</summary>
        private void RefreshNextMatch(GameBootstrap boot, Core.Model.Club club)
        {
            if (_topbar == null) return;
            if (_nextBox == null)
            {
                _nextBox = new VisualElement(); _nextBox.AddToClassList("next-match");
                _nextLogo = new VisualElement { pickingMode = PickingMode.Ignore }; _nextLogo.AddToClassList("next-match-logo"); _nextBox.Add(_nextLogo);
                var texts = new VisualElement { pickingMode = PickingMode.Ignore }; texts.AddToClassList("next-match-texts"); _nextBox.Add(texts);
                var top = new VisualElement { pickingMode = PickingMode.Ignore }; top.AddToClassList("next-match-top"); texts.Add(top);
                _nextClub = new Label { pickingMode = PickingMode.Ignore }; _nextClub.AddToClassList("next-match-club"); top.Add(_nextClub);
                _nextInfo = new Label { pickingMode = PickingMode.Ignore }; _nextInfo.AddToClassList("next-match-info"); top.Add(_nextInfo);
                _nextWhen = new Label { pickingMode = PickingMode.Ignore }; _nextWhen.AddToClassList("next-match-when"); texts.Add(_nextWhen);
                _nextBox.RegisterCallback<ClickEvent>(_ => { if (_nextOpp != null) OpenClub(_nextOpp); });
                var titles = _topbar.Q<VisualElement>(className: "topbar-titles");
                _topbar.Insert(titles != null && titles.parent == _topbar ? _topbar.IndexOf(titles) + 1 : 0, _nextBox);   // kulüp ve menajer adının hemen sağı
            }
            var s = boot.Session; var w = boot.World;
            var m = club != null && s != null && w != null ? s.NextShownMatch(boot.LocalSeat, club.Id) : null;   // lig fikstürü açıklanmadıysa lig maçı sayılmaz (GameSession.FixturesOut): gösterilecek maç yoksa kutu gizlenir
            _nextOpp = m == null ? null : w.GetClub(m.HomeClubId == club.Id ? m.AwayClubId : m.HomeClubId);
            _nextBox.style.display = _nextOpp == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (_nextOpp == null) return;
            int days = (m.Date.Date - w.Calendar.Today.Date).Days;
            string sig = $"{m.Key}|{m.Date.Ticks}|{w.Calendar.Today.Ticks}|{_nextOpp.Id}|{w.Fixture.Matches.Count(x => x.Played)}";   // maç, gün, rakip ya da oynanan lig maçı sayısı değişince yeniden
            if (sig != _nextSig)
            {
                _nextSig = sig;
                _nextLogo.Clear(); _nextLogo.Add(ClubLogos.Badge(_nextOpp, NextLogoSize));
                _nextClub.text = $"{_nextOpp.DisplayName} ({(m.HomeClubId == club.Id ? "H" : "A")})";
                string comp = Core.Sim.EuroCompetition.KindName(m.Competition);
                if (m.Competition == Core.Sim.CompetitionKind.Friendly) _nextInfo.text = "Friendly";
                else if (m.IsLeague)
                {   // lig maçı: ligin adı ve rakibin sırası (rakip henüz maç oynamadıysa sıra yazılmaz)
                    var row = Pages.LeagueTable.Compute(w, club.Id).FirstOrDefault(r => r.ClubId == _nextOpp.Id);
                    _nextInfo.text = row != null && row.P > 0 ? $"{comp} · {NextOrdinal(row.Rank)}" : comp;
                }
                else _nextInfo.text = $"{comp} · {Core.Sim.EuroCompetition.MatchLabel(m)}";   // kupa: kupa ve tur
            }
            _nextWhen.text = "Next match · " + (days <= 0 ? "today" : days == 1 ? "tomorrow" : $"in {days} days");
        }

        private static string NextOrdinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        // ---------- Hazır noktalarının etiketi: noktanın altında, kim ve durumu ----------
        private Label _dotPop;
        private void ShowDotPop(VisualElement dot, string text)
        {
            if (_dotPop == null) { _dotPop = new Label { pickingMode = PickingMode.Ignore }; _dotPop.AddToClassList("ready-pop"); _doc.rootVisualElement.Add(_dotPop); }
            _dotPop.text = text; _dotPop.style.display = DisplayStyle.Flex;
            _dotPop.BringToFront(); var r = dot.worldBound; _dotPop.style.left = r.xMin - 60; _dotPop.style.top = r.yMax + 6; _dotPop.style.bottom = StyleKeyword.Auto;
        }
        private void HideDotPop() { if (_dotPop != null) _dotPop.style.display = DisplayStyle.None; }

        /// <summary>Üstüne-gelince etiketinin tahmini yüksekliği: tek satır 44 px (kenar payıyla), her ek satır 15 px (12 px yazı).</summary>
        private const float HoverOneLine = 44f, HoverLineH = 15f;

        /// <summary>Genel üstüne-gelince etiketi (çalışma zamanında ipucu balonu çıkmadığından): çapanın altında (ekranın altına sığmıyorsa üstünde), sağa taşmaz; hep en önde.
        /// Inj rozeti, maç ekranındaki ruh hali yüzleri gibi küçük öğeler ve çok satırlı listeler (puan cetvelinin W / D / L maçları) için. Yükseklik satır sayısından tahmin edilir:
        /// liste ne alta ne üste sığıyorsa çapanın sağında, ekranın altına yaslı açılır (etiket fare olaylarını almaz).</summary>
        public void ShowHover(VisualElement anchor, string text)
        {
            if (string.IsNullOrEmpty(text)) { HideDotPop(); return; }
            SuppressTip();   // sayfanın kendi etiketi açılıyor: aynı öğenin açıklama etiketi üstüne binmesin
            if (_dotPop == null) { _dotPop = new Label { pickingMode = PickingMode.Ignore }; _dotPop.AddToClassList("ready-pop"); _doc.rootVisualElement.Add(_dotPop); }
            _dotPop.text = text; _dotPop.style.display = DisplayStyle.Flex; _dotPop.BringToFront();
            var r = anchor.worldBound; float rw = _doc.rootVisualElement.resolvedStyle.width, rh = _doc.rootVisualElement.resolvedStyle.height;
            int lines = 1; foreach (char ch in text) if (ch == '\n') lines++;
            float est = HoverOneLine + (lines - 1) * HoverLineH;
            bool tall = !float.IsNaN(rh) && rh > 0 && r.yMax + est > rh;   // altta yer yok
            bool side = tall && r.yMin - est < 0;                          // üstte de yok: çapanın sağında, ekranın altına yaslı
            float left = side ? r.xMax + 6 : r.xMin; if (!float.IsNaN(rw) && rw > 0 && left + 320 > rw) left = Math.Max(4, rw - 320);
            _dotPop.style.left = left;
            if (side) { _dotPop.style.bottom = StyleKeyword.Auto; _dotPop.style.top = Math.Max(4, rh - est); }
            else if (tall) { _dotPop.style.top = StyleKeyword.Auto; _dotPop.style.bottom = rh - r.yMin + 4; }   // alt şerit gibi ekranın dibindeki öğeler: etiket üstte
            else { _dotPop.style.bottom = StyleKeyword.Auto; _dotPop.style.top = r.yMax + 4; }
        }
        public void HideHover() { HideDotPop(); if (_hoverCard != null) _hoverCard.style.display = DisplayStyle.None; }

        // ---------- Açıklama etiketi: öğelerin tooltip yazısı ----------
        // Unity'nin ipucu balonu yalnız editörde çıkar; derlenmiş oyunda öğelere yazılan tooltip görünmez. Kabuk imleci izler ve açıklamayı kendi etiketiyle gösterir: sayfalar
        // yalnız tooltip yazar (düğme, sütun başlığı, hücre, kart — metin gösterilirken okunur, bağlamada değişen yazı da geçerlidir).
        private Label _tipPop; private VisualElement _tipOwner, _tipOver; private Vector2 _tipPos; private float _tipSince; private bool _tipDone, _tipShown;
        /// <summary>Etiketin en çok genişliği (USS .tip-pop max-width ile aynı) ve imlecin yanında açılacağı öğe boyu: bundan büyük öğede (kart, saha, tablo) etiket öğenin altında değil imlecin yanında açılır.</summary>
        private const float TipMaxWidth = 380f, TipAnchorMaxW = 360f, TipAnchorMaxH = 48f;

        /// <summary>İmleç izleme: imlecin altındaki öğenin (ya da onu saran ilk öğenin) açıklaması varsa GameConfig.HoverTipDelay saniye sonra etiket açılır (TipTick); imleç başka öğeye
        /// geçince, tıklayınca, tekerlek çevrilince ya da pencereden çıkınca kapanır.</summary>
        private void SetupTips(VisualElement root)
        {
            root.RegisterCallback<PointerMoveEvent>(e => TipTrack(root, e.position), TrickleDown.TrickleDown);
            root.RegisterCallback<PointerDownEvent>(_ => SuppressTip(), TrickleDown.TrickleDown);
            root.RegisterCallback<WheelEvent>(_ => SuppressTip(), TrickleDown.TrickleDown);   // liste kayıyor: imlecin altındaki satır değişir
            root.RegisterCallback<MouseLeaveEvent>(_ => { HideTip(); _tipOwner = null; });
        }

        /// <summary>İmlecin altındaki açıklamalı öğe: önce tıklamayı almayan alt öğeler (PickingMode.Ignore — maç ekranının olay simgeleri gibi; panelin seçtiği öğenin içinde aranır), sonra
        /// seçilen öğeden köke doğru açıklaması olan ilk öğe. Öğe değiştiyse bekleme yeniden başlar.</summary>
        private void TipTrack(VisualElement root, Vector2 pos)
        {
            _tipPos = pos;
            VisualElement over = root.panel?.Pick(pos), owner = null;
            if (over != null)
            {
                owner = TipBelow(over, pos, 0);
                for (var v = over; owner == null && v != null; v = v.parent) if (!string.IsNullOrEmpty(v.tooltip)) owner = v;
            }
            _tipOver = over;
            if (owner == _tipOwner) return;
            HideTip(); _tipOwner = owner; _tipSince = Time.unscaledTime; _tipDone = false;
        }

        private static VisualElement TipBelow(VisualElement v, Vector2 pos, int depth)
        {
            if (depth > 8) return null;
            for (int i = v.childCount - 1; i >= 0; i--)   // üstte çizilen önce
            {
                var c = v[i];
                if (c.resolvedStyle.display == DisplayStyle.None || !c.worldBound.Contains(pos)) continue;
                var d = TipBelow(c, pos, depth + 1);
                if (d != null) return d;
                if (!string.IsNullOrEmpty(c.tooltip)) return c;
            }
            return null;
        }

        /// <summary>Her karede (Update): bekleme dolduysa etiketi açar; açık etiketin öğesi panelden çıktıysa ya da imlecin altından kaydıysa (sayfa yeniden kuruldu, liste kaydırıldı) kapatır.
        /// Bir sayfanın kendi etiketi ya da kartı açıkken (ShowHover / ShowHoverCard) açıklama etiketi açılmaz.</summary>
        private void TipTick()
        {
            if (_tipOwner == null) return;
            // öğe panelden çıktı ya da imlecin altından kaydı (imleç öğenin taşan bir alt öğesindeyse o alt öğe yerindedir)
            bool gone = _tipOwner.panel == null || !_tipOwner.worldBound.Contains(_tipPos) && (_tipOver == null || _tipOver.panel == null || !_tipOver.worldBound.Contains(_tipPos));
            if (_tipShown) { if (gone) { HideTip(); _tipOwner = null; } return; }
            if (_tipDone) return;
            if (Time.unscaledTime - _tipSince < GameConfig.Current.HoverTipDelay) return;
            _tipDone = true;
            if (gone) { _tipOwner = null; return; }
            if (_dotPop != null && _dotPop.resolvedStyle.display == DisplayStyle.Flex || _hoverCard != null && _hoverCard.resolvedStyle.display == DisplayStyle.Flex) return;
            string text = _tipOwner.tooltip; if (string.IsNullOrEmpty(text)) return;
            if (_tipPop == null)
            {
                _tipPop = new Label { pickingMode = PickingMode.Ignore }; _tipPop.AddToClassList("tip-pop"); _doc.rootVisualElement.Add(_tipPop);
                _tipPop.RegisterCallback<GeometryChangedEvent>(_ => PlaceTip());   // gerçek boyut yerleşince konum düzeltilir
            }
            _tipPop.text = text; _tipPop.style.display = DisplayStyle.Flex; _tipPop.BringToFront(); _tipShown = true;
            PlaceTip();
        }

        /// <summary>Etiketin yeri: küçük öğede öğenin altında, sola yaslı; büyük öğede imlecin sağ altında. Sağa ve alta taşmaz — alta sığmıyorsa üstte açılır. Boyut yerleşmeden önce
        /// yazıdan tahmin edilir (satır başına 15 px, harf başına 6,6 px), yerleşince gerçek boyutla yeniden konur.</summary>
        private void PlaceTip()
        {
            if (!_tipShown || _tipPop == null || _tipOwner == null) return;
            var root = _doc.rootVisualElement; float rw = root.resolvedStyle.width, rh = root.resolvedStyle.height;
            float w = _tipPop.resolvedStyle.width, h = _tipPop.resolvedStyle.height;
            if (float.IsNaN(w) || w <= 1 || float.IsNaN(h) || h <= 1)
            {
                int lines = 0, longest = 0; string shown = _tipPop.text ?? "";
                foreach (string line in shown.Split('\n')) { lines += Math.Max(1, (int)Math.Ceiling(line.Length / 54.0)); longest = Math.Max(longest, line.Length); }
                w = Math.Min(TipMaxWidth, 20 + longest * 6.6f); h = 12 + lines * 15f;
            }
            var r = _tipOwner.worldBound; bool small = r.width <= TipAnchorMaxW && r.height <= TipAnchorMaxH;
            float left = small ? r.xMin : _tipPos.x + 12, top = small ? r.yMax + 4 : _tipPos.y + 18, above = (small ? r.yMin : _tipPos.y) - 4 - h;
            if (!float.IsNaN(rw) && rw > 0 && left + w > rw - 4) left = Math.Max(4, rw - 4 - w);
            if (!float.IsNaN(rh) && rh > 0 && top + h > rh - 4) top = above >= 4 ? above : Math.Max(4, rh - 4 - h);
            _tipPop.style.left = left; _tipPop.style.top = top;
        }

        private void HideTip() { if (_tipPop != null) _tipPop.style.display = DisplayStyle.None; _tipShown = false; }
        /// <summary>Açık açıklama etiketini kapatır ve imleç başka öğeye geçene kadar yeniden açmaz (tıklama; sayfanın kendi etiketi açıldı).</summary>
        private void SuppressTip() { HideTip(); _tipDone = true; }

        private VisualElement _hoverCard;
        /// <summary>Üstüne-gelince KARTI (puan cetvelinin W / D / L penceresi — LeagueTable.ResultsCard): hazır kurulmuş içerik, eni ve boyu çağırandan (içerik sabit boylu satırlardan oluşur; yerleşim
        /// beklenmeden yer hesaplanır). Çapanın altında, sola yaslı; alta sığmıyorsa üstünde; ikisine de sığmıyorsa çapanın sağında, ekrana sığacak yükseklikte. Sağa ve alta taşmaz, hep en önde,
        /// fare olaylarını almaz (imleç altındaki hücrede kalır). HideHover kapatır.</summary>
        public void ShowHoverCard(VisualElement anchor, VisualElement content, float width, float height)
        {
            SuppressTip();
            HideDotPop();
            if (_hoverCard == null) { _hoverCard = new VisualElement { pickingMode = PickingMode.Ignore }; _hoverCard.AddToClassList("hover-card"); _doc.rootVisualElement.Add(_hoverCard); }
            _hoverCard.Clear(); _hoverCard.Add(content);
            content.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
            _hoverCard.style.width = width; _hoverCard.style.height = height; _hoverCard.style.display = DisplayStyle.Flex; _hoverCard.BringToFront();
            var r = anchor.worldBound; float rw = _doc.rootVisualElement.resolvedStyle.width, rh = _doc.rootVisualElement.resolvedStyle.height;
            if (float.IsNaN(rw) || rw <= 0) rw = Screen.width; if (float.IsNaN(rh) || rh <= 0) rh = Screen.height;
            const float gap = 6f, edge = 4f;
            bool below = r.yMax + gap + height <= rh - edge, above = r.yMin - gap - height >= edge;
            float left, top;
            if (below) { left = r.xMin; top = r.yMax + gap; }
            else if (above) { left = r.xMin; top = r.yMin - gap - height; }
            else { left = r.xMax + gap; top = Mathf.Clamp(r.center.y - height / 2f, edge, Mathf.Max(edge, rh - edge - height)); }   // çapanın yanında, dikeyde ortalı
            if (left + width > rw - edge) left = !below && !above ? Mathf.Max(edge, r.xMin - gap - width) : Mathf.Max(edge, rw - edge - width);   // sağa sığmıyor: yan açılışta çapanın soluna, öbürlerinde ekrana yaslı
            _hoverCard.style.left = left; _hoverCard.style.top = top;
        }

        // ---------- INF rozet şeridi: üst üste duran rozetler üstüne gelince kayarak yan yana açılır ----------
        /// <summary>INF rozeti ölçüleri (FM'deki gibi): 38 × 22 px; yığında her arkadaki kart 3 px sağa, 3 px aşağı kayar (yalnız kenarı görünür). Yığın (SquadPage.InfCol) ve şerit aynı ölçüleri kullanır.</summary>
        public const float InfBadgeW = 38f, InfBadgeH = 22f, InfStepX = 3f, InfStepY = 3f;
        private const float BadgeStripPad = 4f, BadgeStripGap = 3f, BadgeStripOpenMs = 150f, BadgeStripCloseMs = 110f;
        private VisualElement _badgeStrip, _badgeAnchor; private Rect _badgeStripRect; private readonly List<Label> _stripBadges = new List<Label>();
        private IVisualElementScheduledItem _badgeAnim; private bool _badgeClosing; private Label _badgeHoverEl; private string _badgeHoverTip;

        /// <summary>INF yığınının üstüne gelince rozetler kökte, her şeyin üstünde (hücrenin içinde açılınca komşu sütun üstünü örtüyor ve imleci kapıyordu) yığındaki yerlerinden başlayıp
        /// sağa doğru **kayarak** yan yana açılır (FM gibi; ease-out, BadgeStripOpenMs); öndeki kart üstte kalır, arkadakiler altından çıkar. Açıkken hücredeki yığın gizlenir.
        /// Şeridin dokunma alanı yığının bütün izini ve açılmış rozetleri örter (saydam); şeritteki rozetin üstüne gelince açıklaması (ShowHover). İmleç alandan çıkınca rozetler kayarak
        /// yığına döner ve şerit kapanır; tekerlek dönünce ya da sayfa yeniden çizilince hemen kapanır.</summary>
        public void ShowBadgeStrip(VisualElement anchor, IReadOnlyList<(string tag, string cls, string tip)> items, Vector2 footprint)
        {
            if (anchor == null || items == null || items.Count == 0) return;
            var root = _doc.rootVisualElement;
            if (_badgeStrip == null)
            {
                _badgeStrip = new VisualElement(); _badgeStrip.AddToClassList("inf-strip"); root.Add(_badgeStrip);
                // İmleç şerit dikdörtgeninin dışına çıkınca kapanır (dikdörtgen elle hesaplanır — şerit yeni açıldığında yerleşimi henüz oturmamış olabilir)
                root.RegisterCallback<PointerMoveEvent>(e => { if (BadgeStripOpen && !_badgeClosing && !_badgeStripRect.Contains(e.position)) CloseBadgeStrip(); }, TrickleDown.TrickleDown);
                root.RegisterCallback<WheelEvent>(_ => HideBadgeStrip(), TrickleDown.TrickleDown);
            }
            HideBadgeStrip();
            int n = items.Count;
            var r = anchor.worldBound;
            float w = Math.Max(n * InfBadgeW + (n - 1) * BadgeStripGap, footprint.x) + 2 * BadgeStripPad;
            float h = Math.Max(InfBadgeH, footprint.y) + 2 * BadgeStripPad;
            _badgeStripRect = new Rect(r.xMin - BadgeStripPad, r.yMin - BadgeStripPad, w, h);
            _badgeStrip.style.left = _badgeStripRect.x; _badgeStrip.style.top = _badgeStripRect.y;
            _badgeStrip.style.width = w; _badgeStrip.style.height = h;
            _badgeStrip.pickingMode = PickingMode.Position;
            // Çizim sırası: en arkadaki önce eklenir, öndeki (0) en son — kayarken öndeki üstte kalır
            for (int k = 0; k < n; k++) _stripBadges.Add(null);
            for (int k = n - 1; k >= 0; k--)
            {
                var it = items[k];
                var b = new Label(it.tag); b.AddToClassList("inf-badge"); foreach (var cl in it.cls.Split(' ')) b.AddToClassList(cl);
                string tip = it.tip;
                b.RegisterCallback<MouseEnterEvent>(_ => { if (_badgeClosing) return; _badgeHoverEl = b; _badgeHoverTip = tip; ShowHover(b, tip); });
                b.RegisterCallback<MouseLeaveEvent>(_ => { if (_badgeHoverEl == b) _badgeHoverEl = null; HideDotPop(); });
                _badgeStrip.Add(b); _stripBadges[k] = b;
            }
            _badgeAnchor = anchor; anchor.style.visibility = Visibility.Hidden;   // hücredeki yığın şeridin altında kalmasın
            _badgeStrip.style.display = DisplayStyle.Flex; _badgeStrip.BringToFront();
            AnimateBadgeStrip(true, () => { if (_badgeHoverEl != null) ShowHover(_badgeHoverEl, _badgeHoverTip); });   // açıklama rozetin son yerinde
        }

        /// <summary>Rozetleri yığın yeri (k × 3 px sağa/aşağı) ile açık yeri (k × (38 + 3) px sağa) arasında kaydırır: ease-out kübik, ~10 ms adımlarla (USS geçişi yeni eklenen öğede başlamıyordu).</summary>
        private void AnimateBadgeStrip(bool open, Action done)
        {
            _badgeAnim?.Pause();
            var sw = System.Diagnostics.Stopwatch.StartNew(); float dur = open ? BadgeStripOpenMs : BadgeStripCloseMs;
            void Place(float t)
            {
                float e = 1 - (1 - t) * (1 - t) * (1 - t); float u = open ? e : 1 - e;
                for (int k = 0; k < _stripBadges.Count; k++)
                {
                    float x0 = BadgeStripPad + k * InfStepX, y0 = BadgeStripPad + k * InfStepY, x1 = BadgeStripPad + k * (InfBadgeW + BadgeStripGap), y1 = BadgeStripPad;
                    _stripBadges[k].style.left = x0 + (x1 - x0) * u; _stripBadges[k].style.top = y0 + (y1 - y0) * u;
                }
            }
            Place(0);
            IVisualElementScheduledItem item = null;
            item = _badgeStrip.schedule.Execute(() =>
            {
                float t = Math.Min(1f, (float)sw.Elapsed.TotalMilliseconds / dur);
                Place(t);
                if (t >= 1f) { item.Pause(); done?.Invoke(); }
            }).Every(10);
            _badgeAnim = item;
        }

        /// <summary>Kayarak kapanış: dokunma kapanır, rozetler yığına döner, sonra şerit gizlenir ve hücredeki yığın geri gelir.</summary>
        private void CloseBadgeStrip()
        {
            if (!BadgeStripOpen || _badgeClosing) return;
            _badgeClosing = true; _badgeStrip.pickingMode = PickingMode.Ignore; foreach (var b in _stripBadges) b.pickingMode = PickingMode.Ignore;
            _badgeHoverEl = null; HideDotPop();
            AnimateBadgeStrip(false, HideBadgeStrip);
        }

        private bool BadgeStripOpen => _badgeStrip != null && _badgeStrip.style.display == DisplayStyle.Flex;

        /// <summary>Hemen kapanış (tekerlek, sayfa değişimi, yeni şerit).</summary>
        public void HideBadgeStrip()
        {
            if (_badgeStrip == null || (!BadgeStripOpen && _badgeAnchor == null)) return;
            _badgeAnim?.Pause(); _badgeAnim = null;
            _badgeStrip.style.display = DisplayStyle.None; _badgeStrip.Clear(); _stripBadges.Clear();
            _badgeClosing = false; _badgeHoverEl = null; HideDotPop();
            if (_badgeAnchor != null) { _badgeAnchor.style.visibility = StyleKeyword.Null; _badgeAnchor = null; }
        }

        // ---------- Kaydet / yükle: adlı dosyalar ----------
        /// <summary>SAVE: oyunun mevcut kaydı varsa (yüklenmiş ya da daha önce kaydedilmiş oyun — GameBootstrap.CurrentSaveName) HİÇBİR ŞEY SORMADAN o dosyanın üstüne yazar (karar: her kayıtta ad ve
        /// "Are you sure?" soruluyordu — kaldırıldı): önce "Saving…", kayıt bir sonraki karede (ekran donmadan yazı görünsün), sonra "Saved as …". Hiç kaydedilmemiş oyunda bir kez ad sorulur
        /// (varsayılan "Kulüp – tarih"; o adda dosya varsa yine sormadan üstüne yazılır). Üstüne yazılan kaydın önceki hali Backups\<ad>.prev.slsave olarak kalır (GameBootstrap.KeepPrevious).</summary>
        private void OnSave()
        {
            var boot = GameBootstrap.Instance;
            if (boot.Session == null) { Toast("Nothing to save"); return; }
            if (!boot.CanSave) { Toast("Only the host can save"); return; }
            void Save(string name)
            {
                if (!boot.CanSave) return;
                var p = boot.SaveGameToFile(name);   // aynı adda kayıt varsa sormadan üstüne yazar
                Toast(p != null ? $"Saved as \"{System.IO.Path.GetFileNameWithoutExtension(p)}\"" : "Save failed");
                var loadBtn = _doc.rootVisualElement.Q<Button>("load-btn"); if (loadBtn != null) loadBtn.SetEnabled(boot.HasSave);
            }
            if (!string.IsNullOrEmpty(boot.CurrentSaveName))
            {   // mevcut kayıt: ad sorulmaz
                string cur = boot.CurrentSaveName; Toast("Saving…");
                _doc.rootVisualElement.schedule.Execute(() => Save(cur)).ExecuteLater(60);
                return;
            }
            Prompt("Save game", "Name this save:", boot.DefaultSaveName(), Save);
        }

        // ---------- AUTOSAVE ----------
        private Toggle _autosaveToggle;
        private void OnAutosaveToggle(ChangeEvent<bool> e) { GameBootstrap.AutosaveOn = e.newValue; Toast(e.newValue ? "Autosave on — the game is saved every Monday" : "Autosave off"); }
        /// <summary>Otomatik kayıt (AUTOSAVE açıkken gün pazartesiye geçince): sormadan mevcut kayıt dosyasının üstüne yazar (GameBootstrap.AutosaveName — hiç kaydedilmemiş oyunda "Kulüp – tarih").
        /// Önce "Saving…" yazısı çıkar; kayıt bir sonraki karede yapılır (ekran donmadan önce yazı görünsün), sonra "Autosaved — <ad>". Yalnız host ya da ağsız oyun (istemci kaydetmez);
        /// çevrimiçinde öteki menajerler host'un bildirimini görür. Yedek (Backups) her kayıttaki gibi alınır.</summary>
        private void Autosave()
        {
            var boot = GameBootstrap.Instance;
            if (boot == null || !boot.CanSave) return;
            string name = boot.AutosaveName();
            Toast("Saving…");
            _doc.rootVisualElement.schedule.Execute(() =>
            {
                if (!boot.CanSave) return;
                var p = boot.SaveGameToFile(name);
                Toast(p != null ? $"Autosaved — \"{System.IO.Path.GetFileNameWithoutExtension(p)}\"" : "Autosave failed");
                var loadBtn = _doc.rootVisualElement.Q<Button>("load-btn"); if (loadBtn != null) loadBtn.SetEnabled(boot.HasSave);
            }).ExecuteLater(60);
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
                    bool hosting = boot.StartHost(SuperLig.Core.Net.NetProtocol.DefaultPort, name);
                    if (!hosting) Toast(boot.NetStatus);
                    OnGameReady();
                    if (hosting) ShowManagers();   // lobi: adres, kim bağlandı; gelmeyen olursa AI TAKES OVER FOR MISSING MANAGERS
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

        private bool _noBonusOk;   // primsiz maça çıkış onaylandı (onay penceresinin GO TO MATCH'i OnContinue'yu yeniden çağırır; bir kez kullanılır)
        private int _benchOkFilled = -1;   // eksik yedekle maça çıkış onaylandı: onaylanan dolu yedek sayısı (kadro değişip sayı değişirse yeniden sorulur); maça çıkınca silinir
        private string _injectionOkKey;   // iğneyle oynatma onaylandı: onaylanan iğneli oyuncuların kimlikleri (kadro değişip başka iğneli girerse yeniden sorulur); maça çıkınca silinir
        private void OnContinue()
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var d = boot.World.Draft;
            if (boot.PrepMode) return;   // offline hazırlık: düğme iş görmez
            // Günlüğe: düğmenin neden günü ilerletmediği (ağ sorunlarını log'dan bulmak için — "herkes takıldı" derken sebep görünsün)
            void Blocked(string why) { string line = $"continue engellendi (koltuk {boot.LocalSeat}): {why}"; Core.Data.GameLog.Event(boot.World.Calendar.Today, line); Debug.Log(line); }   // Player.log'a da: build'de oyun günlüğü tutulmaz
            if (s.DayEndPending) { Blocked("gün sonu maçları arka planda sürüyor"); return; }   // gün sonu arka planda oynanırken ikinci tıklama bir sonraki günü de ilerletmesin
            if (ShowMessages()) { InboxPage.FocusOldestUnread(boot.LocalSeat); ShowPage("inbox"); return; }   // MESSAGES ▶▶: sıradaki okunmamış mesaj (en eski) açılır, okunmuş sayılır — liste aşağıdan yukarı okunur
            if (!(d.Active && !d.Resolved) && s.PendingResponse(boot.LocalSeat)) { Blocked("gelen kutusunda yanıt bekleyen mesaj"); InboxPage.FocusOldestPending(boot.LocalSeat); ShowPage("inbox"); Toast("Answer the question in your inbox first"); return; }   // MUST RESPOND: Inbox en eski tarihli yanıt bekleyen mesajla açılır
            if (d.Active && !d.Resolved)
            {
                // Draft sürerken gün ilerlemez; düğme sıcak koltukta devir işi görür
                if (d.Stage == DraftStage.Staff)
                {
                    if (!(d.Seats[boot.LocalSeat]?.StaffDone ?? true)) { ShowPage("staff-draft"); Toast("Submit your staff first"); return; }
                    int nx = NextStaffSeat();
                    if (nx >= 0 && boot.HotSeat) SwitchSeat(nx); else Toast("Waiting for the other managers");
                    return;
                }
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
            if (s.IsReady(boot.LocalSeat) && ScoresLive) { ShowPage("scores"); return; }   // maç sonrası bekleme: düğme LATEST SCORES'a götürür (hazırlık iptal edilmez)
            if (s.IsReady(boot.LocalSeat)) { Blocked("zaten hazırdı → Continue iptal"); boot.Send(new CancelContinueCommand()); RefreshTopbar(); return; }
            if (MatchPending())
            {
                // Maç günü akışı (koltuk + gün): 0 CONTINUE → günün maçları sayfası · 1 CONTINUE → Tactics (maç kadrosu) · 2 GO TO MATCH → hazır; çevrimiçi oyunda bugün maçı olan herkes basınca maç ekranları birlikte açılır
                if (s.MatchReady(boot.LocalSeat)) { if (!TryStartMatch()) { Blocked("maç bekleniyor: " + string.Join(", ", s.MatchWaitingSeats())); Toast("Waiting for the other managers to go to the match"); } return; }
                int st = MdStage;
                if (st == 0) { MdStage = 1; ShowPage("matchday"); RefreshTopbar(); return; }
                if (st == 1) { MdStage = 2; ShowPage("tactics"); RefreshTopbar(); Toast("Set your match squad, then press GO TO MATCH"); return; }
                if (!(_current is TacticsPage)) { ShowPage("tactics"); RefreshTopbar(); return; }   // GO TO TACTICS: maç öncesi taktik ekranına dönülür — maç yalnız oradan başlar (eskiden başka sayfadan da doğrudan maça giriliyordu)
                { string lp = s.LineupProblem(boot.LocalSeat); if (lp != null) { Blocked("kadro sorunu: " + lp); Confirm("Line-up problem", lp, "Injured and suspended players cannot play. Pick a replacement on the Tactics page.", () => ShowPage("tactics"), "TACTICS", null); return; } }
                // iğneli oyuncu maç kadrosundaysa uyar (karar): oynar ama sakatlığı uzayabilir (ücret varsa tutar da yazılır) — "GO TO MATCH" ile sürer, "BACK TO SQUAD" Tactics'te kalır (kadro değiştirilir)
                var shots = s.InjectionPlayers(boot.LocalSeat); string shotKey = string.Join(",", shots.Select(p => p.Id));
                if (shots.Count > 0 && _injectionOkKey != shotKey)
                {
                    string names = shots.Count == 1 ? shots[0].Name : string.Join(", ", shots.Take(shots.Count - 1).Select(p => p.Name)) + " and " + shots[shots.Count - 1].Name;
                    Confirm("Painkilling injection", $"{names} will play with a painkilling injection.",
                        $"{(shots.Count == 1 ? "His" : "Their")} injury may get worse — {Core.Sim.Injuries.InjectionWeeks()} more out." + (GameConfig.Current.InjuryInjectionCost > 0 ? $" The injection costs {Money.Format(GameConfig.Current.InjuryInjectionCost)}{(shots.Count > 1 ? " per player" : "")}." : ""),   // iğne ücretsizse (karar: 0) tutar yazılmaz
                        () => { _injectionOkKey = shotKey; OnContinue(); }, "GO TO MATCH", "BACK TO SQUAD");
                    return;
                }
                var myMd = boot.MyClub == null ? null : s.MatchToday(boot.MyClub.Id);
                // yedek yerleri dolmadıysa uyar (karar): o maçın yedek sınırı (Lineup.BenchFor — yurt içi 9, Avrupa 12) — "GO TO MATCH" ile sürer, "BACK TO SQUAD" Tactics'te kalır (kadro tamamlanır)
                var mdLu = myMd == null ? null : boot.MyClub.Tactic?.Lineup?.ForCompetition(myMd.Competition);
                if (mdLu != null)
                {
                    int benchLim = Core.Sim.Lineup.BenchFor(myMd.Competition), benchN = TacticsPage.BenchFilled(mdLu, benchLim);
                    if (benchN < benchLim && _benchOkFilled != benchN)
                    {
                        Confirm("Bench not full", $"Go to the match with {benchN} of {benchLim} substitutes?", null,   /* açıklama yazısı yok */
                            () => { _benchOkFilled = benchN; OnContinue(); }, "GO TO MATCH", "BACK TO SQUAD");
                        return;
                    }
                }
                // galibiyet primi vadedilmediyse sor (karar: prim vermeden maça çıkıldığı fark edilmiyordu) — "GO TO MATCH" ile sorulmadan sürer, "SET A BONUS" Tactics'te kalır
                if (myMd != null && !_noBonusOk && (myMd.HomeClubId == boot.MyClub.Id ? myMd.HomeBonus : myMd.AwayBonus) <= 0)
                {
                    Confirm("No win bonus", "Go to the match without a win bonus?", null,   /* açıklama yazısı yok (karar: gereksiz bulundu) */
                        () => { _noBonusOk = true; OnContinue(); }, "GO TO MATCH", "SET A BONUS");
                    return;
                }
                _noBonusOk = false; _injectionOkKey = null; _benchOkFilled = -1;
                if (boot.Networked)
                {
                    var r = boot.Send(new MatchReadyCommand()); if (!r.Ok) { Toast(r.Message); return; }
                    if (!TryStartMatch()) { RefreshTopbar(); Toast("Waiting for the other managers to go to the match"); }
                }
                else { var r = boot.Send(new MatchReadyCommand()); if (!r.Ok) { Toast(r.Message); return; } OpenMatch(); }   // tek oyuncu / sıcak koltuk: hemen — ama komut yine gider: kadro / taktik kilidi ve maç seed'i kilidi (gün sonu tekrarı canlı maçla aynı kalsın; eskiden komutsuz açılıyor, maçtan sonra taktik değiştirilince ya da kayıt yüklenince tekrar farklı çıkıyordu)
                return;
            }
            // kadro sorunu (sakat / cezalı oyuncu ilk 11'de, eksik oyuncu): gün ilerlemez — Tactics'e yönlendir (oturum da ContinueCommand'ı reddeder)
            { string lp = s.LineupProblem(boot.LocalSeat); if (lp != null) { Blocked("kadro sorunu: " + lp); Confirm("Line-up problem", lp, "Injured and suspended players cannot play. Pick a replacement on the Tactics page.", () => ShowPage("tactics"), "TACTICS", null); return; } }
            // bugünün Tactical seansında ne çalışılacağı seçilmemiş: gün ilerlemez (seans boşa gitmesin) — Training'e yönlendir (oturum da ContinueCommand'ı reddeder)
            { string tp = s.TacticalPlanProblem(boot.LocalSeat); if (tp != null) { Blocked("Tactical seansı ayarsız"); Confirm("Tactical session", tp, null, () => ShowPage("training"), "TRAINING", null); return; } }
            _inboxAtContinue[boot.LocalSeat] = new HashSet<Core.Commands.InboxMessage>(s.VisibleInbox(boot.LocalSeat));   // gün ilerleyince görünür olan yeni mesaj varsa Inbox açılır (OnDayAdvanced; zamanlanmış haberler dâhil)
            boot.Send(new ContinueCommand());   // herkes hazırsa gün burada ilerler (DayAdvanced)
            // Bugün maçım yok, öteki menajerler maçta: gün onları bekler — LATEST SCORES açılır (canlı skorlar; WATCH ▶ ile maçlarını seyredebilirim)
            if (boot.Networked && s.IsReady(boot.LocalSeat) && !(_current is LatestScoresPage) && boot.MyClub != null && s.MatchToday(boot.MyClub.Id) == null && ScoresLive) { ShowPage("scores"); RefreshTopbar(); return; }
            // Sıcak koltuk: sıradaki hazır olmayan menajere geç (gün ilerlediyse hepsi sıfırlandı → ilk koltuk); onun son CONTINUE'sundan beri yeni mesajı varsa Inbox'la açılır
            int next = s.NextUnreadySeat(boot.LocalSeat);
            if (next >= 0 && next != boot.LocalSeat && boot.HotSeat) { SwitchSeat(next); if (NewMailSinceContinue(next)) GoToNewMail(next); }
            else RefreshTopbar();
        }

        private void OnReadyChanged(int seat, bool ready) => RefreshTopbar();

        // --- Draft uyarıları (gelen kutusuna gitmez): açık artırmada tek istekli kalıp parası yetmediği için düşen oyuncu — o koltuğun ekranında pencere ---
        // Koltuk başına kuyruk: çevrimiçi / tek oyunculuda yerel koltuğunsa hemen (bir sonraki karede), sıcak koltukta sırası gelince; açık pencere ya da devir perdesi varken bekler (yarım saniyede bir bakılır).
        private readonly Dictionary<int, List<(string title, string text)>> _draftNotes = new Dictionary<int, List<(string, string)>>();
        private bool _draftNotePoll;
        private void OnDraftNotice(int seat, string title, string text)
        {
            if (!_draftNotes.TryGetValue(seat, out var q)) _draftNotes[seat] = q = new List<(string, string)>();
            q.Add((title, text));
            if (!_draftNotePoll) { _draftNotePoll = true; _doc.rootVisualElement.schedule.Execute(FlushDraftNotes).Every(500); }
        }
        private void FlushDraftNotes()
        {
            var boot = GameBootstrap.Instance; if (boot == null || _modal != null || _handover != null) return;
            if (!_draftNotes.TryGetValue(boot.LocalSeat, out var q) || q.Count == 0) return;
            var (title, text) = q[0]; q.RemoveAt(0);
            Info(title, new[] { ((string)null, text) });
        }
        private void OnMatchReadyChanged(int seat) => RefreshTopbar();

        // --- VEKİL YÖNETİM (AI koltuğu; GameSession.SeatAi): host, bağlı olmayan menajerlerin kulüplerini yapay zekâya emanet eder — oyun onları beklemez; menajer bağlanınca kulübünü geri alır ---
        /// <summary>Koltuk vekile geçti / menajerine döndü (her bilgisayarda, komut uygulanınca): bir sonraki karede üst şerit ve menajer penceresi yenilenir, bildirim çıkar, yalnız o koltuk beklendiği için
        /// açılamayan maç ekranı açılır. Menajer bağlanarak döndüyse bildirimi lobi verir ("X is back").</summary>
        private void OnSeatAiChanged(int seat, bool on)
        {
            _doc.rootVisualElement.schedule.Execute(() =>
            {
                var boot = GameBootstrap.Instance; if (boot?.World == null || !boot.IsGameReady) return;
                var hc = boot.World.GetHumanClub(seat); string who = hc == null ? $"Seat {seat + 1}" : string.IsNullOrEmpty(hc.ManagerName) ? hc.DisplayName : hc.ManagerName;
                RefreshTopbar();
                if (on) Toast($"The AI is now in charge of {hc?.DisplayName} — {who} is not connected");
                else if (boot.Lobby().FirstOrDefault(l => l.Seat == seat)?.Connected != true) Toast($"{hc?.DisplayName} is waiting for {who} again");
                _managersRefresh?.Invoke();
                TryStartMatch();
            });
        }

        private Action _managersRefresh;
        /// <summary>MANAGERS penceresi (host; üst şeritte HOST · n/m etiketine tıklanınca, kayıtlı çevrimiçi oyun host edilince kendiliğinden): adres, koltuklar (menajer, kulüp, bağlıysa oyun sürümü — NetHost.SeatVersion,
        /// durum: connected / not connected / AI in charge),
        /// AI TAKES OVER FOR MISSING MANAGERS (bağlı olmayan bütün koltuklar vekile — NetHost.AiForMissing; draft sürerken kapalı) ve WAIT FOR THEM AGAIN (vekildekiler geri verilir). Liste açıkken kendini yeniler.</summary>
        public void ShowManagers()
        {
            var boot = GameBootstrap.Instance; if (boot?.World == null || boot.Net != GameBootstrap.NetMode.Host || boot.Host == null) return;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide");
            var t = new Label("MANAGERS"); t.AddToClassList("modal-title"); t.style.alignSelf = Align.Center; card.Add(t);
            var ips = SuperLig.Core.Net.TcpTransport.LocalAddresses();
            var addr = new Label($"Your address for the others (JOIN ONLINE GAME): {(ips.Count > 0 ? string.Join("  ·  ", ips) : "no network address found")}   —   port {boot.NetPort}"); addr.AddToClassList("modal-sec-text"); card.Add(addr);
            var list = new VisualElement(); list.AddToClassList("lobby-list"); card.Add(list);
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("modal-actions"); row.style.marginTop = 16;
            var aiBtn = new Button { text = "AI TAKES OVER FOR MISSING MANAGERS", tooltip = "The AI runs the clubs of the managers who are not connected — the game no longer waits for them. Each club goes back to its manager the moment he connects." };
            aiBtn.AddToClassList("setup-btn"); aiBtn.AddToClassList("compact"); row.Add(aiBtn);
            var backBtn = new Button { text = "WAIT FOR THEM AGAIN", tooltip = "Take the clubs back from the AI and wait for their managers" }; backBtn.AddToClassList("tool-btn"); backBtn.style.marginLeft = 10; backBtn.style.height = 32; backBtn.style.paddingLeft = 18; backBtn.style.paddingRight = 18; row.Add(backBtn);
            var close = new Button(HideModal) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.marginLeft = 10; close.style.height = 32; close.style.paddingLeft = 18; close.style.paddingRight = 18; row.Add(close);
            card.Add(row);
            string last = null;
            void Refresh()
            {
                if (boot.Host == null || boot.Session == null) return;
                var rows = boot.Lobby(); var ses = boot.Session; var d = boot.World.Draft;
                bool season = ses.SetupComplete && d != null && d.Resolved;   // vekil yalnız draft bittikten sonra
                string key = string.Join("|", rows.Select(r => $"{r.Seat}{r.Name}{r.Club}{r.Connected}{ses.SeatAi[r.Seat]}{ses.OnHoliday(r.Seat)}{boot.Host.SeatVersion(r.Seat)}")) + season;
                if (key == last) return;
                last = key;
                list.Clear();
                foreach (var r in rows)
                {
                    bool ai = ses.SeatAi[r.Seat];
                    var line = new VisualElement(); line.AddToClassList("lobby-row");
                    var seat = new Label($"SEAT {r.Seat + 1}"); seat.AddToClassList("lobby-seat"); line.Add(seat);
                    var hcl = boot.World.GetHumanClub(r.Seat);
                    if (hcl != null) { var bd = ClubLogos.Badge(hcl, 22, 8); bd.style.marginRight = 8; line.Add(bd); }
                    string name = !string.IsNullOrEmpty(hcl?.ManagerName) ? hcl.ManagerName : string.IsNullOrEmpty(r.Name) ? "—" : r.Name;
                    var who = new Label(name); who.AddToClassList("lobby-name"); line.Add(who);
                    var club = new Label(r.Club ?? ""); club.AddToClassList("lobby-club"); line.Add(club);
                    var ver = new Label(r.Connected ? boot.Host.SeatVersion(r.Seat) ?? "" : ""); ver.AddToClassList("lobby-ver"); line.Add(ver);   // oyun sürümü (bağlıysa)
                    bool hol = ses.OnHoliday(r.Seat);   // menajer tatilde: kulübü yardımcı yönetir, beklenmez
                    var stL = new Label(hol ? "on holiday" : r.Connected ? "connected" : ai ? "AI in charge" : "not connected"); stL.AddToClassList("lobby-status"); ai |= hol;
                    stL.EnableInClassList("ok", r.Connected); stL.EnableInClassList("ai", !r.Connected && ai); stL.EnableInClassList("off", !r.Connected && !ai); line.Add(stL);
                    list.Add(line);
                }
                int missing = boot.Host.MissingSeats().Count, ais = rows.Count(r => ses.SeatAi[r.Seat]);
                aiBtn.SetEnabled(missing > 0);   // draft sürerken de basılabilir: oturum reddeder, nedeni bildirim olarak çıkar (çalışma zamanında ipucu balonu görünmez)
                aiBtn.tooltip = !season ? "The AI can only stand in once the draft is over" : missing == 0 ? "Everyone is connected or already run by the AI" : "The AI runs the clubs of the managers who are not connected — the game no longer waits for them. Each club goes back to its manager the moment he connects.";
                backBtn.style.display = ais > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
            aiBtn.clicked += () => { var (n, err) = boot.Host.AiForMissing(); if (n == 0 && err != null) Toast(err); last = null; Refresh(); RefreshTopbar(); };
            backBtn.clicked += () => { boot.Host.ReleaseAi(); last = null; Refresh(); RefreshTopbar(); };
            Refresh();
            ShowModal(card);
            Action refresh = Refresh;
            _managersRefresh = refresh;
            var poll = card.schedule.Execute(refresh).Every(300);   // katılım / kopma / devir: pencere açıkken liste kendini yeniler
            card.RegisterCallback<DetachFromPanelEvent>(_ => { poll.Pause(); if (_managersRefresh == refresh) _managersRefresh = null; });
        }

        // --- Maç günü akışının adımı (koltuk + gün): 0 günün maçları görülmedi · 1 görüldü (sıradaki CONTINUE → Tactics) · 2 Tactics açıldı (düğme Tactics sayfasında GO TO MATCH, başka sayfada GO TO TACTICS) ---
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
            if (boot.Session.OnHoliday(boot.LocalSeat)) return false;   // tatildeyim: maçı yardımcı arka planda oynar, maç ekranı açılmaz
            var m = boot.Session.MatchToday(club.Id);
            return m != null && !_watched.Contains($"{boot.LocalSeat}:{m.Key}");
        }
        public void MatchWatched(string key) => _watched.Add($"{GameBootstrap.Instance.LocalSeat}:{key}");
        /// <summary>Maç ekranındaki LATEST SCORES ▶ / maç sonu penceresinin düğmesi. Her kipte (karar — çevrimiçi, tek oyuncu, sıcak koltuk): CONTINUE kendiliğinden VERİLMEZ — menajer LATEST SCORES sayfasına gider ve orada kalır
        /// (öteki maçlar canlı akar, canlı puan tablosu); günü üst şeritteki CONTINUE ile kendisi ilerletir (çevrimiçi: herkes basınca; sıcak koltuk: sıradaki menajere geçer). Eskiden tek oyuncu / sıcak koltukta maç sonu düğmesi
        /// CONTINUE'yu da veriyordu: tek oyunculuda gün hemen ilerliyor, skor sayfası anında kayboluyordu. Maç sayfası örneği gün boyunca yaşar, skorlar oradan okunur; o yoksa (yedek yol) Home + CONTINUE.</summary>
        public void AfterMatch()
        {
            _history.Clear();
            if (ScoresLive) { ShowPage("scores"); RefreshTopbar(); return; }
            ShowPage("home"); OnContinue();
        }

        /// <summary>Bugünün maç sayfası yaşıyor ve maçım bitti mi: LATEST SCORES sayfası canlı skorları ondan okur; üst şerit WAITING… yerine LATEST SCORES ▶ yazar. Bugün maçım yoksa ve öteki menajerler
        /// maçtaysa sayfa örneği burada kurulur (EnsureWatchHost) — skorları ben de canlı görür, maçlarını seyredebilirim.</summary>
        public bool ScoresLive
        {
            get
            {
                var boot = GameBootstrap.Instance; if (boot?.World == null) return false;
                string day = boot.World.Calendar.Today.ToString("yyyyMMdd") + ":" + boot.LocalSeat;
                if (_matchPage == null || _matchDay != day) EnsureWatchHost(day);
                return _matchPage != null && _matchDay == day && _matchPage.Finished;
            }
        }
        /// <summary>Bugün maçı OLMAYAN menajerin skor / seyir örneği (çevrimiçi): bugün maçı olan menajerlerin hepsi GO TO MATCH dedikten sonra (kadrolar ve seed kilitli) günün motorları kurulur — sayfa açılmaz.
        /// İnsan maçları kilit adımda o menajerlerin bildirdiği yere kadar, yapay zekâ maçları baştan, bütçeli ilerler (MatchPage.AdvanceOthers; PumpLiveScores).</summary>
        private void EnsureWatchHost(string day)
        {
            var boot = GameBootstrap.Instance; var s = boot.Session; var w = boot.World;
            if (s == null || !boot.Networked || !boot.IsGameReady || s.DayEndPending || w.Draft == null || (w.Draft.Active && !w.Draft.Resolved)) return;
            var club = boot.MyClub; if (club == null || s.MatchToday(club.Id) != null || !s.AllMatchReady) return;
            bool any = false;
            for (int seat = 0; seat < Core.Model.World.HumanSeats && !any; seat++)
            {
                if (seat == boot.LocalSeat || !s.SeatOccupied[seat]) continue;
                var hc = w.GetHumanClub(seat); var m = hc == null ? null : s.MatchToday(hc.Id);
                any = m != null && !m.Played;
            }
            if (!any) return;
            var mp = new MatchPage(); if (!mp.EnsureSetup()) return;
            _matchPage = mp; _matchDay = day;
        }
        /// <summary>Günün maçlarının canlı skorları (maç sayfasının motorlarından); maç sayfası yoksa null — sayfa dünyadaki sonuçları gösterir.</summary>
        public List<MatchPage.LiveScore> LiveScores() => ScoresLive ? _matchPage.LiveScores() : null;
        /// <summary>LATEST SCORES sayfası açıkken öteki maçları ilerletir (kilit adımda izin verilen yere kadar).</summary>
        public bool AdvanceLiveScores() => ScoresLive && _matchPage.AdvanceOthers();
        /// <summary>LATEST SCORES sayfası sık çağırır: bugün maçım yoksa yapay zekâ maçları baştan hesaplanır — kısa dilimlerle (kare başına birkaç ms), sayfa takılmadan.</summary>
        public bool PumpLiveScores() => ScoresLive && _matchPage.Catching && _matchPage.AdvanceOthers(8);
        /// <summary>LATEST SCORES › WATCH ▶: günün süren bir maçını seyret (maçı biten ya da bugün maçı olmayan menajer). Seyir sayfası ayrı bir örnektir (MatchPage — seyirci kipi); CONTINUE verilmişse geri alınır:
        /// seyrederken gün ilerlemez (dönünce CONTINUE yeniden verilir).</summary>
        public void WatchMatch(Core.Sim.Match m)
        {
            var boot = GameBootstrap.Instance; if (m == null || boot?.Session == null || !ScoresLive || !_matchPage.CanWatch(m)) return;
            if (boot.Session.IsReady(boot.LocalSeat)) boot.Send(new CancelContinueCommand());
            Open(new MatchPage(_matchPage, m));
            boot.Send(new MatchWatchCommand { MatchKey = m.Key });   // o maçın ekranlarında "Watchers: …" listesine girerim
        }
        /// <summary>Seyirden çıkış (EXIT / maç sonu): LATEST SCORES'a döner (gün ilerlediyse Home).</summary>
        public void ExitWatch()
        {
            var boot = GameBootstrap.Instance; if (boot?.Session != null && boot.Session.Watching(boot.LocalSeat) != null) boot.Send(new MatchWatchCommand());   // seyredenler listesinden çıkarım
            _history.Clear(); ShowPage(ScoresLive ? "scores" : "home"); RefreshTopbar();
        }
        /// <summary>EXIT: maç ekranından çıkar (maç izlenmiş sayılmaz; PLAY MATCH aynı maça kaldığı yerden döner — sayfa örneği ve motorlar korunur).</summary>
        public void ExitMatch() { _history.Clear(); ShowPage("home"); }

        // --- Maç ekranı tam ekrandır: kenar çubuğu, üst şerit ve sekmeler gizlenir; sayfa örneği gün boyunca korunur (çıkıp dönünce kaldığı yerden) ---
        private MatchPage _matchPage; private string _matchDay;
        private void OpenMatch(bool resumePlay = false)
        {
            string day = GameBootstrap.Instance.World.Calendar.Today.ToString("yyyyMMdd") + ":" + GameBootstrap.Instance.LocalSeat;
            if (_matchPage == null || _matchDay != day) { _matchPage = new MatchPage { ResumePlay = resumePlay }; _matchDay = day; }
            Open(_matchPage);
        }
        /// <summary>KALDIĞI YERDEN (yeniden bağlanma / yeniden eşitleme sonrası): maçım sürüyorsa — herkes maça gitmiş, bugünkü maçım oynanmamış, ekranımın ilerlemesi bildirilmiş ve maçım bitmemiş /
        /// devredilmemiş — maç ekranı kendiliğinden açılır ve host'un bildiği son saniyemden sürer (MatchPage.ResumeMine). Maç başlamamışsa ya da benim için bitmişse bir şey yapmaz (PLAY MATCH / LATEST SCORES olağan akış).</summary>
        private void ResumeMatch(bool resumePlay)
        {
            var boot = GameBootstrap.Instance; var s = boot?.Session; var club = boot?.MyClub; if (s == null || club == null || !boot.Networked) return;
            if (boot.World?.Draft == null || (boot.World.Draft.Active && !boot.World.Draft.Resolved)) return;
            var m = s.MatchToday(club.Id); if (m == null || m.Played || !s.MatchReady(boot.LocalSeat) || !s.AllMatchReady) return;
            int prog = s.MatchProgress(boot.LocalSeat, m.Key); if (prog < 0 || prog == int.MaxValue) return;
            OpenMatch(resumePlay);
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
            if (_autoRun == 0 && w.Calendar.Today.DayOfWeek == DayOfWeek.Monday && GameBootstrap.AutosaveOn) Autosave();   // AUTOSAVE: her pazartesi (deneme düğmeleriyle — INSTANT RESULT / RUN SEASON — ilerleyen günlerde değil)
            if (_autoRun != 0) { RefreshAutoButtons(); return; }   // otomatik oynatmada her gün sayfa yeniden çizilmez (durunca çizilir); üst şerit tarihi ve gün sayacı ilerler
            if (_holidayRun) return;   // tatildeyim: sayfa her gün yeniden çizilmez (dönünce Inbox / Home — SyncHoliday)
            if (_current is MatchPage cmp && !cmp.IsSpectator) { Rebuild(); return; }   // maç ekranı kendi akışında kalır (seyir sayfası değil: günün motorları artık geçersiz — Home / Inbox)
            if (NewMailSinceContinue(GameBootstrap.Instance.LocalSeat)) GoToNewMail(GameBootstrap.Instance.LocalSeat);   // yeni mesaj geldiyse Inbox, o mesaj açık
            else { _history.Clear(); ShowPage("home"); }   // yeni mesaj yoksa Home (karar: her gün ilerleyişinde ya Inbox ya Home — eskiden sayfa yerinde kalıyordu)
        }

        // --- Gün ilerleyince: koltuğun CONTINUE anında GÖRÜNEN mesajları saklanır; görünür olup o kümede olmayan mesaj varsa (yeni yazılan ya da tarihi gelen zamanlanmış haber) Inbox açılır (en eski okunmamış
        //     mesaj seçili), yoksa Home ---
        private readonly Dictionary<int, HashSet<Core.Commands.InboxMessage>> _inboxAtContinue = new Dictionary<int, HashSet<Core.Commands.InboxMessage>>();
        private bool NewMailSinceContinue(int seat)
        {
            var s = GameBootstrap.Instance?.Session; if (s == null || seat < 0 || seat >= s.Inbox.Length) return false;
            return _inboxAtContinue.TryGetValue(seat, out var seen) && s.VisibleInbox(seat).Any(m => !seen.Contains(m));
        }
        /// <summary>Yeni mesaj geldi: Inbox açılır ve EN ESKİ OKUNMAMIŞ mesaj seçilir (karar: mesajlar eskiden yeniye okunur; okunmuş sayılır, liste ona kaydırılır) — Inbox zaten açıksa da yeniden kurulur
        /// (Show; eski kaydırma geri yazılmaz). Sonrakileri üst şeritteki MESSAGES ▶▶ birer birer açar (InboxPage.FocusOldestUnread bir kez kullanılır).</summary>
        private void GoToNewMail(int seat)
        {
            InboxPage.FocusOldestUnread(seat);
            ShowPage("inbox");
        }
    }
}
