using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// Oyun başı kurulum ekranları (açılıştan sonra, kabuktan önce; tam ekran katman):
    ///   Ağlı sıra: kimlik → lobi (herkes bağlanana kadar) → bütçe → lobi (herkes hazır olana kadar) → oyun. Bütçe herkes bağlanmadan sorulmaz (host dahil).
    ///   0) Ana menü: LOAD GAME (adlı kayıt dosyaları) · START OFFLINE GAME (tek menajer, 19 gerçek kulüp) · START ONLINE GAME (host: 2–5 menajer; HOT SEAT anahtarı = aynı ekranda sırayla) · JOIN ONLINE GAME (istemci)
    ///      · DRAFT PREP (offline draft hazırlığı: oyun koduyla aynı dünya, yalnız liste — ShowPrepPage; OPEN: yazılan kod, NEW CODE: menajer sayısı → LEAGUES → kod üretilir; sonra bütçe → Draft sayfası)
    ///   1) Host: kaç menajer? (2–5; "hot seat" işaretlenirse herkes bu ekranda sırayla) — ya da GAME CODE: önceden paylaşılan oyun koduyla (Core.Data.GameCode) aynı dünya; sayı ve ligler koddan gelir
    ///   1a) LEAGUES: dünyaya alınacak ligler (ülke ülke işaret kutuları; zorunlu ligler kilitli; toplam lig, kulüp ve oyuncu sayısı) → dünya arka planda kurulmaya başlar (gerçek kulüp sayısı 20 − N).
    ///       Çevrimiçi oyunda ligleri host seçer; istemci dünyayı host'tan alır. Altta kurulacak oyunun kodu (GAME CODE + COPY): tohum + menajer sayısı + lig seçimi.
    ///   2) Kimlik (menajer adı, kulüp adı, kısa ad, renkler, stad) → bütçe dağılımı. Yerel/sıcak koltukta her menajer sırayla; host ve istemci yalnızca kendi koltuğunu girer
    ///   3) Yerel: kurulum uygulanır, kabuk açılır. Host: port dinlenir, kendi kurulumu gönderilir, LOBİ (adresler, katılanlar). İstemci: host'a bağlanır, dünya gelir, kendi kurulumunu gönderir, LOBİ.
    ///      Bütün menajerler kurulumu bitirince çekirdek draft'ı açar (SetupCompleted) → kabuk.
    /// </summary>
    public sealed class SetupFlow : MonoBehaviour
    {
        private enum Mode { Local, Host, Client }
        private Mode _mode = Mode.Local;
        /// <summary>DRAFT PREP akışı (offline hazırlık): sayı ve lig ekranları kod üretir, bütçe ekranından sonra hazırlık açılır (GameBootstrap.StartPrep).</summary>
        private bool _prep;
        /// <summary>Bütçe ekranı bu oyunun hazırlık dosyasındaki personel bütçesiyle bir kez açılır (GameBootstrap.PrepForGame; tasarım §7.10).</summary>
        private bool _prepBudgetTried;

        public sealed class SeatSetup
        {
            public string ManagerName, ClubName, ShortName, PrimaryColor, SecondaryColor, StadiumName;
            public string BadgeId = "";   // hazır amblem ("" = renkli harf rozeti)
            public ClubBudget Budget;
        }
        public sealed class SetupData { public int Count; public SeatSetup[] Seats; public bool Online; }
        public const int MaxOnline = Core.Model.World.HumanSeats;   // 5

        /// <summary>Renk paleti (forma/rozet). Ad ekranda tooltip.</summary>
        public static readonly (string name, string hex)[] Palette =
        {
            ("Red", "#C0392B"), ("Blue", "#1F5FBF"), ("Navy", "#1B2A6B"), ("Green", "#1E8449"), ("Yellow", "#F1C40F"), ("Orange", "#E67E22"),
            ("Purple", "#6C3483"), ("Black", "#111111"), ("White", "#FFFFFF"), ("Claret", "#7B1F3A"), ("Sky blue", "#5DADE2"), ("Teal", "#148F77"),
            ("Pink", "#E91E63"), ("Grey", "#7F8C8D"),
        };

        private VisualElement _root, _overlay, _card;
        private SetupData _data;
        private int _seat;
        private Action<SetupData> _onDone;

        public void Begin(VisualElement root, Action<SetupData> onDone)
        {
            _root = root; _onDone = onDone;
            _overlay = new VisualElement { name = "setup" }; _overlay.AddToClassList("setup");
            _card = new VisualElement(); _card.AddToClassList("setup-card");
            _overlay.Add(_card);
            // QUIT: açılış ekranlarının hepsinde (ana menü, kayıt listesi, lobi, kimlik, bütçe) sağ üstte — onay sorar, ağı kapatır, çıkar
            var quit = new Button(AskQuit) { text = "QUIT", tooltip = "Quit the game" }; quit.AddToClassList("tool-btn"); quit.AddToClassList("topbar-btn"); quit.AddToClassList("quit"); quit.AddToClassList("setup-quit");
            _overlay.Add(quit);
            // Sürüm etiketi: açılış ekranlarının hepsinde sol altta (tek kaynak NetProtocol.GameVersion)
            var ver = new Label("version " + SuperLig.Core.Net.NetProtocol.GameVersion); ver.AddToClassList("setup-version"); ver.pickingMode = PickingMode.Ignore;
            _overlay.Add(ver);
            _root.Add(_overlay);
            ShowMainMenu();
        }

        private void AskQuit()
        {
            var boot = GameBootstrap.Instance;
            var dim = new VisualElement(); dim.AddToClassList("modal");
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 420;
            var t = new Label("Quit SuperLig?"); t.AddToClassList("modal-title"); card.Add(t);
            if (boot != null && boot.Net == GameBootstrap.NetMode.Host) card.Add(Note("You are the host: the other managers will be disconnected."));
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.justifyContent = Justify.FlexEnd;
            var cancel = new Button(() => dim.RemoveFromHierarchy()) { text = "CANCEL" }; cancel.AddToClassList("tool-btn"); actions.Add(cancel);
            var ok = new Button(() =>
            {
                boot?.StopNetwork();
                SuperLig.Core.Data.GameLog.Close();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }) { text = "QUIT" }; ok.AddToClassList("setup-btn"); ok.AddToClassList("compact"); ok.style.marginLeft = 8; actions.Add(ok);
            card.Add(actions); dim.Add(card); _overlay.Add(dim);
        }

        // ---------- 0) Ana menü ----------
        private void ShowMainMenu()
        {
            _prep = false;
            _card.Clear();
            _card.Add(Title("SÜPER LİG"));
            _card.Add(Note("Load a saved game, or start a new one — offline (you against 19 real clubs) or online (2–5 managers, each on their own PC)."));
            var col = new VisualElement(); col.style.alignItems = Align.Center; col.style.marginTop = 24;
            bool hasSaves = GameBootstrap.Instance != null && GameBootstrap.Instance.ListSaves().Count > 0;
            var load = new Button(ShowLoadPage) { text = "LOAD GAME", tooltip = hasSaves ? "Saved games" : "No saved games yet" }; load.AddToClassList("setup-menubtn"); load.SetEnabled(hasSaves); col.Add(load);
            var off = new Button(() => OnCountChosen(1, false, false)) { text = "START OFFLINE GAME", tooltip = "One manager — Team 1 against 19 real clubs" }; off.AddToClassList("setup-menubtn"); col.Add(off);
            var on = new Button(() => ShowCountPage(true)) { text = "START ONLINE GAME", tooltip = "You host: 2–5 managers; friends join with JOIN ONLINE GAME" }; on.AddToClassList("setup-menubtn"); col.Add(on);
            var join = new Button(ShowJoinPage) { text = "JOIN ONLINE GAME", tooltip = "Connect to a friend's game (their address)" }; join.AddToClassList("setup-menubtn"); col.Add(join);
            var prep = new Button(ShowPrepPage) { text = "DRAFT PREP", tooltip = "Prepare your draft list offline with a game code — it loads when the online draft opens" }; prep.AddToClassList("setup-menubtn"); col.Add(prep);
            _card.Add(col);
        }

        // ---------- 0b) Kayıt listesi ----------
        private void ShowLoadPage()
        {
            _card.Clear();
            _card.Add(Title("LOAD GAME"));
            _card.Add(SaveBrowser.Build(path => UIShell.Instance.LoadFromSetup(path), ShowLoadPage));
            var back = new Button(ShowMainMenu) { text = "‹  BACK" }; back.AddToClassList("setup-btn"); back.AddToClassList("secondary"); back.style.marginTop = 16; back.style.alignSelf = Align.FlexStart;
            _card.Add(back);
        }

        // ---------- 1) Kaç menajer (çevrimiçi host 2–5; HOT SEAT anahtarıyla aynı ekranda sırayla) ----------
        private void ShowCountPage(bool online)
        {
            _card.Clear();
            _card.Add(Title("HOW MANY MANAGERS?"));
            _card.Add(Note(_prep ? $"2–{MaxOnline} managers in the online game you are preparing for."
                           : online ? $"2–{MaxOnline} managers. You are the host (seat 1); the others join from their own PCs with JOIN ONLINE GAME and your address. The game starts when everyone has finished setup."
                                  : $"1–{MaxOnline} managers on this screen, in turn (hot seat, no network). Each manager sets up his club one after another; the day advances when everyone has pressed Continue."));
            var row = new VisualElement(); row.AddToClassList("setup-row"); row.style.justifyContent = Justify.Center; row.style.marginTop = 24;
            var hot = new Toggle { text = "HOT SEAT — everyone plays in turn on this screen (no network)", value = false }; hot.AddToClassList("setup-toggle");
            for (int n = online ? 2 : 1; n <= MaxOnline; n++)
            {
                int count = n;
                var b = new Button(() => OnCountChosen(count, online && !_prep, online && !_prep && hot.value)) { text = count.ToString(), tooltip = $"{count} manager{(count == 1 ? "" : "s")}, {20 - count} real clubs" };
                b.AddToClassList("setup-bigbtn");
                row.Add(b);
            }
            _card.Add(row);
            hot.style.marginTop = 18; hot.style.alignSelf = Align.Center;
            if (online && !_prep) _card.Add(hot);
            if (online && !_prep)
            {   // GAME CODE: önceden paylaşılan kodla aynı dünya — tohum, menajer sayısı ve ligler koddan gelir (LEAGUES ekranı atlanır); HOT SEAT anahtarı kodla da geçerlidir
                var catalog = GameBootstrap.Instance.LoadLeagueCatalog();
                string code = "";
                var crow = new VisualElement(); crow.AddToClassList("setup-row"); crow.style.justifyContent = Justify.Center; crow.style.marginTop = 26;
                var cl = new Label("GAME CODE") { pickingMode = PickingMode.Ignore }; cl.AddToClassList("league-sum"); cl.style.marginRight = 10; crow.Add(cl);
                var tf = new TextField { value = "", maxLength = 64, tooltip = "Start the game from a shared game code — the same world for everyone who prepared with it" }; tf.AddToClassList("setup-input"); tf.style.width = 360; crow.Add(tf);
                var status = Note(""); status.AddToClassList("setup-status"); status.style.alignSelf = Align.Center;
                Button start = null;
                bool Read(out int seed, out int count, out List<string> leagues, out string err)
                {
                    if (!Core.Data.GameCode.TryDecode(code, catalog, out seed, out count, out leagues, out err)) return false;
                    if (count < 2) { err = "This code is for a one-manager game"; return false; }
                    return true;
                }
                start = new Button(() => { if (Read(out int seed, out int count, out var leagues, out _)) OnCodeChosen(seed, count, leagues, hot.value); }) { text = "START  ›" };
                start.AddToClassList("setup-btn"); start.AddToClassList("compact"); start.style.marginLeft = 10; start.SetEnabled(false); crow.Add(start);
                tf.RegisterValueChangedCallback(e =>
                {
                    code = e.newValue ?? "";
                    bool ok = Read(out _, out _, out _, out string err);
                    start.SetEnabled(ok); status.text = ok || string.IsNullOrWhiteSpace(code) ? "" : err;
                });
                _card.Add(crow); _card.Add(status);
            }
            var back = new Button(() => { if (_prep) ShowPrepPage(); else ShowMainMenu(); }) { text = "‹  BACK" }; back.AddToClassList("setup-btn"); back.AddToClassList("secondary"); back.style.marginTop = 24; back.style.alignSelf = Align.FlexStart;
            _card.Add(back);
        }

        // ---------- 0c) DRAFT PREP: offline draft hazırlığı ----------
        /// <summary>DRAFT PREP ekranı: GAME CODE kutusu (bu bilgisayarda en son açılan hazırlığın koduyla gelir) ve OPEN — kodun dünyası kurulur, bütçe sorulur, Draft sayfası açılır;
        /// NEW CODE — menajer sayısı ve LEAGUES ekranlarından yeni kod üretilir (host). Tutmayan kodun nedeni kutunun altında yazar.</summary>
        private void ShowPrepPage()
        {
            _prep = true;
            var catalog = GameBootstrap.Instance.LoadLeagueCatalog();
            _card.Clear();
            _card.Add(Title("DRAFT PREP"));
            _card.Add(Note("Build your draft list and shortlist offline. It is saved on this PC and loads when the online draft opens."));
            string code = GameBootstrap.LastPrepCode;
            var status = Note(""); status.AddToClassList("setup-status");
            Button open = null;
            bool Read(out int seed, out int count, out List<string> leagues, out string err)
            {
                if (!Core.Data.GameCode.TryDecode(code, catalog, out seed, out count, out leagues, out err)) return false;
                if (count < 2) { err = "This code is for a one-manager game"; return false; }
                return true;
            }
            void Check() { bool ok = Read(out _, out _, out _, out string err); open?.SetEnabled(ok); status.text = ok || string.IsNullOrWhiteSpace(code) ? "" : err; }
            _card.Add(Field("Game code", code, v => { code = v ?? ""; Check(); }, maxLength: 64));
            _card.Add(status);
            var buttons = new VisualElement(); buttons.AddToClassList("setup-row"); buttons.style.marginTop = 18;
            var back = new Button(ShowMainMenu) { text = "‹  BACK" }; back.AddToClassList("setup-btn"); back.AddToClassList("secondary"); buttons.Add(back);
            var fresh = new Button(() => ShowCountPage(true)) { text = "NEW CODE", tooltip = "Make a new game code: number of managers and leagues" }; fresh.AddToClassList("setup-btn"); fresh.AddToClassList("secondary"); fresh.style.marginLeft = 8; buttons.Add(fresh);
            var spacer = new VisualElement(); spacer.style.flexGrow = 1; buttons.Add(spacer);
            open = new Button(() => { if (Read(out int seed, out int count, out var leagues, out _)) BeginPrep(Core.Data.GameCode.Encode(seed, count, leagues, catalog), seed, count, leagues); }) { text = "OPEN  ›" };
            open.AddToClassList("setup-btn"); buttons.Add(open);
            _card.Add(buttons);
            Check();
        }

        /// <summary>Hazırlığı başlatır: koltuklar varsayılan kimlikle (dünya çevrimiçi oyundakiyle aynı sayıda insan kulübüyle kurulur), dünya arka planda kurulurken koltuk 0'ın bütçesi sorulur
        /// (kodun dosyası varsa oradaki personel bütçesiyle açılır); CONFIRM → Finish → GameBootstrap.FinishSetup → draft açılır.</summary>
        private void BeginPrep(string code, int seed, int count, List<string> leagues)
        {
            InitSeats(count, false, true);
            _prep = true;
            if (!string.IsNullOrEmpty(GameBootstrap.LastManagerName)) _data.Seats[0].ManagerName = GameBootstrap.LastManagerName;
            var saved = GameBootstrap.ReadPrep(code);
            if (saved != null && saved.Staff >= 0) _data.Seats[0].Budget.Staff = saved.Staff;
            GameBootstrap.Instance.StartPrep(code, seed, count, leagues);
            _seat = 0;
            ShowBudgetPage();
        }

        /// <summary>Kurulumu iptal eder (kayıt yüklendi): ekranı kaldırır, geri çağrı yapılmaz.</summary>
        public void Cancel()
        {
            _onDone = null;
            _overlay?.RemoveFromHierarchy();
            Destroy(this);
        }

        private void OnCountChosen(int count, bool online, bool hotSeat)
        {
            InitSeats(count, online, hotSeat);
            ShowLeaguePage();
        }

        /// <summary>Oyun koduyla başlama (çevrimiçi; HOW MANY MANAGERS? ekranındaki GAME CODE kutusu): menajer sayısı, ligler ve tohum koddan — dünya hemen kurulmaya başlar, kimlik ekranı açılır.</summary>
        private void OnCodeChosen(int seed, int count, List<string> leagues, bool hotSeat)
        {
            InitSeats(count, true, hotSeat);
            if (leagues != null) GameBootstrap.LastLeagues = leagues;
            GameBootstrap.Instance.BuildWorldAsync(count, true, leagues, seed);
            _seat = 0;
            ShowIdentityPage();
        }

        private void InitSeats(int count, bool online, bool hotSeat)
        {
            _mode = online && !hotSeat ? Mode.Host : Mode.Local;
            _data = new SetupData { Count = count, Seats = new SeatSetup[count], Online = online };
            for (int s = 0; s < count; s++) _data.Seats[s] = DefaultSeat(s);
            if (_mode == Mode.Host && !string.IsNullOrEmpty(GameBootstrap.LastManagerName)) _data.Seats[0].ManagerName = GameBootstrap.LastManagerName;
        }

        // ---------- 1a) LEAGUES: dünyaya alınacak ligler ----------
        /// <summary>Lig seçimi: katalogdaki (FM27_Ligler.csv) seçmeli ligler ülke ülke, üç sütunda; zorunlu ligler işaretli ve kilitli. Ülke başlığındaki kutu ülkenin bütün liglerini açar / kapatır.
        /// Üstte toplam: lig, kulüp, oyuncu (seçilen ve zorunlu ligler + öteki liglerin kupa kulüpleri — LeagueCatalog.Totals). Ekran son oyunun seçimiyle açılır (GameBootstrap.LastLeagues).
        /// CONTINUE: seçim WorldSettings.SelectedLeagues olarak dünya kurulumuna gider; kurulum arka planda başlar, kimlik ekranı açılır.
        /// Altta GAME CODE: kurulacak oyunun kodu (Core.Data.GameCode — bu sayfa açılırken çekilen tohum + menajer sayısı + işaretli ligler; her işarette yenilenir) ve COPY (panoya).</summary>
        private void ShowLeaguePage()
        {
            var boot = GameBootstrap.Instance;
            var catalog = boot.LoadLeagueCatalog();
            var listed = catalog.Where(x => x.IsRequired || x.IsSelectable).ToList();
            var valid = new HashSet<string>(listed.Where(x => x.IsSelectable).Select(x => x.Key));
            var selected = new HashSet<string>(GameBootstrap.LastLeagues.Where(valid.Contains));
            int pageSeed = boot.seed != 0 ? boot.seed : Core.Data.GameCode.NewSeed();   // kurulacak oyunun tohumu (oyun kodunda yazar; CONTINUE dünyayı bu tohumla kurar)
            var codeLabel = new Label { tooltip = "Game code — everyone who enters it gets this same world" }; codeLabel.AddToClassList("league-sum");
            _card.Clear();
            _card.style.width = 1000;   // üç sütunlu liste: bu sayfada kart geniş; sayfadan çıkarken stil dosyasındaki genişliğe döner (Leave)
            void Leave() { _card.style.width = StyleKeyword.Null; }
            var head = new VisualElement(); head.AddToClassList("setup-row"); head.style.justifyContent = Justify.SpaceBetween;
            head.Add(Title("LEAGUES"));
            var sum = new Label(); sum.AddToClassList("league-sum"); head.Add(sum);
            _card.Add(head);

            var toggles = new List<(Core.Data.LeagueInfo info, Toggle toggle)>();
            var countryToggles = new List<(string country, Toggle toggle)>();
            bool busy = false;   // toplu değişiklikte (ülke kutusu, ALL / NONE) tek tek geri çağrılar ekranı yeniden hesaplamasın
            void Refresh()
            {
                var t = Core.Data.LeagueCatalog.Totals(catalog, selected);
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                sum.text = $"{t.leagues} LEAGUES   ·   {t.clubs.ToString("N0", inv)} CLUBS   ·   {(t.players + t.youth).ToString("N0", inv)} PLAYERS";
                codeLabel.text = Core.Data.GameCode.Encode(pageSeed, _data.Count, selected, catalog);
                busy = true;
                foreach (var (country, ct) in countryToggles)
                {
                    var own = listed.Where(x => x.Country == country).ToList();
                    ct.SetValueWithoutNotify(own.All(x => x.IsRequired || selected.Contains(x.Key)));
                }
                busy = false;
            }
            void Set(Core.Data.LeagueInfo x, bool on) { if (!x.IsSelectable) return; if (on) selected.Add(x.Key); else selected.Remove(x.Key); }

            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("league-scroll");
            var cols = new VisualElement(); cols.AddToClassList("league-cols");
            var col = new VisualElement[3]; for (int i = 0; i < col.Length; i++) { col[i] = new VisualElement(); col[i].AddToClassList("league-col"); cols.Add(col[i]); }
            // Ülkeler: zorunlu ligi olan ülke (İngiltere) önce, ötekiler adıyla; sütunlar satır sayısına göre dengelenir
            var countries = listed.GroupBy(x => x.Country).OrderBy(g => g.Any(x => x.IsRequired) ? 0 : 1).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
            int rows = countries.Sum(g => g.Count() + 1), perCol = (rows + col.Length - 1) / col.Length, used = 0, ci = 0;
            foreach (var g in countries)
            {
                if (used >= perCol && ci < col.Length - 1) { ci++; used = 0; }
                var box = new VisualElement(); box.AddToClassList("league-country");
                var hrow = new VisualElement(); hrow.AddToClassList("league-head");
                var ct = new Toggle { value = false }; ct.AddToClassList("setup-toggle"); ct.AddToClassList("league-toggle");
                ct.SetEnabled(g.Any(x => x.IsSelectable));
                string country = g.Key; var own = g.OrderBy(x => x.Tier).ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
                ct.RegisterValueChangedCallback(e =>
                {
                    if (busy) return;
                    foreach (var x in own) Set(x, e.newValue);
                    busy = true; foreach (var (info, tg) in toggles) if (info.Country == country && info.IsSelectable) tg.SetValueWithoutNotify(e.newValue); busy = false;
                    Refresh();
                });
                hrow.Add(ct);
                hrow.Add(Pages.Flags.Icon(country, 20, 15));
                var cn = new Label(country.ToUpperInvariant()); cn.AddToClassList("league-cname"); hrow.Add(cn);
                box.Add(hrow);
                countryToggles.Add((country, ct));
                foreach (var x in own)
                {
                    var row = new VisualElement(); row.AddToClassList("league-row");
                    var tg = new Toggle { text = x.Name, value = x.IsRequired || selected.Contains(x.Key) }; tg.AddToClassList("setup-toggle"); tg.AddToClassList("league-toggle");
                    if (x.IsRequired) tg.SetEnabled(false);
                    var info = x;
                    tg.RegisterValueChangedCallback(e => { if (busy) return; Set(info, e.newValue); Refresh(); });
                    row.Add(tg);
                    var n = new Label(x.Clubs.ToString()) { tooltip = $"{x.Clubs} clubs · {(x.Players + x.Youth).ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} players" }; n.AddToClassList("league-count"); row.Add(n);
                    box.Add(row);
                    toggles.Add((x, tg));
                }
                col[ci].Add(box); used += own.Count + 1;
            }
            scroll.Add(cols);
            _card.Add(scroll);

            void SetAll(bool on)
            {
                busy = true;
                foreach (var (info, tg) in toggles) { if (!info.IsSelectable) continue; Set(info, on); tg.SetValueWithoutNotify(on); }
                busy = false; Refresh();
            }
            var foot = new VisualElement(); foot.AddToClassList("setup-row"); foot.style.marginTop = 16;
            var back = new Button(() => { Leave(); if (_prep) ShowPrepPage(); else ShowMainMenu(); }) { text = "‹  BACK" }; back.AddToClassList("setup-btn"); back.AddToClassList("secondary"); foot.Add(back);
            var all = new Button(() => SetAll(true)) { text = "ALL" }; all.AddToClassList("setup-btn"); all.AddToClassList("secondary"); all.style.marginLeft = 8; foot.Add(all);
            var none = new Button(() => SetAll(false)) { text = "NONE" }; none.AddToClassList("setup-btn"); none.AddToClassList("secondary"); none.style.marginLeft = 8; foot.Add(none);
            // GAME CODE: kurulacak oyunun kodu + COPY (panoya)
            var cl = new Label("GAME CODE") { pickingMode = PickingMode.Ignore }; cl.AddToClassList("setup-note"); cl.style.marginLeft = 28; cl.style.marginRight = 8; cl.style.marginBottom = 0; foot.Add(cl);
            foot.Add(codeLabel);
            Button copy = null;
            copy = new Button(() => { GUIUtility.systemCopyBuffer = codeLabel.text; copy.text = "COPIED"; copy.schedule.Execute(() => copy.text = "COPY").ExecuteLater(1500); }) { text = "COPY", tooltip = "Copy the game code" };
            copy.AddToClassList("setup-btn"); copy.AddToClassList("secondary"); copy.AddToClassList("compact"); copy.style.marginLeft = 10; foot.Add(copy);
            var spacer = new VisualElement(); spacer.style.flexGrow = 1; foot.Add(spacer);
            var go = new Button(() =>
            {
                var picked = listed.Where(x => x.IsSelectable && selected.Contains(x.Key)).Select(x => x.Key).ToList();
                GameBootstrap.LastLeagues = picked;
                if (_prep) { Leave(); BeginPrep(Core.Data.GameCode.Encode(pageSeed, _data.Count, picked, catalog), pageSeed, _data.Count, picked); return; }   // DRAFT PREP › NEW CODE: bu kodla hazırlık açılır
                boot.BuildWorldAsync(_data.Count, _data.Online, picked, pageSeed);   // dünya arka planda kurulurken kimlik/bütçe girilir; tohum sayfada yazan oyun kodununki
                _seat = 0;
                Leave();
                ShowIdentityPage();
            }) { text = "CONTINUE  ›" }; go.AddToClassList("setup-btn"); foot.Add(go);
            go.SetEnabled(catalog.Count > 0);
            _card.Add(foot);
            Refresh();
        }

        private static SeatSetup DefaultSeat(int s) => new SeatSetup
        {
            ManagerName = $"Manager {s + 1}", ClubName = $"Team {s + 1}", ShortName = $"TM{s + 1}",
            PrimaryColor = Palette[s * 3 % Palette.Length].hex, SecondaryColor = "#FFFFFF", StadiumName = "", Budget = ClubBudget.Default()
        };

        // ---------- 1b) JOIN ONLINE GAME ----------
        private void ShowJoinPage()
        {
            _card.Clear();
            _card.Add(Title("JOIN ONLINE GAME"));
            _card.Add(Note("Your name and the host's address (IP or IP:port; the host sees it on the lobby screen). The port is 7777 unless the host says otherwise."));
            string name = GameBootstrap.LastManagerName, addr = GameBootstrap.LastHostAddress;
            _card.Add(Field("Manager name", name, v => name = v));
            _card.Add(Field("Host address", addr, v => addr = v, maxLength: 64));
            var status = Note(""); status.AddToClassList("setup-status"); _card.Add(status);
            var buttons = new VisualElement(); buttons.AddToClassList("setup-row"); buttons.style.justifyContent = Justify.SpaceBetween; buttons.style.marginTop = 18;
            var back = new Button(ShowMainMenu) { text = "‹  BACK" }; back.AddToClassList("setup-btn"); back.AddToClassList("secondary");
            Button connect = null;
            connect = new Button(() =>
            {
                if (string.IsNullOrWhiteSpace(addr)) { status.text = "Enter the host's address"; return; }
                connect.SetEnabled(false); back.SetEnabled(false);
                status.text = "Connecting…";
                GameBootstrap.UpdateDeclined = false;   // elle bağlanma: reddedilen güncelleme yeniden sorulur
                GameBootstrap.Instance.JoinAsync(addr, name, err =>
                {
                    if (err != null) { status.text = err; connect.SetEnabled(true); back.SetEnabled(true); return; }
                    ShowJoiningPage();
                });
            }) { text = "CONNECT  ▶" };
            connect.AddToClassList("setup-btn");
            buttons.Add(back); buttons.Add(connect);
            _card.Add(buttons);
        }

        /// <summary>Bağlandı, host'un dünyası (anlık görüntü) bekleniyor; gelince koltuğa göre yönlendirme.</summary>
        private void ShowJoiningPage()
        {
            _card.Clear();
            _card.Add(Title("JOINING…"));
            var note = Note("Connected — receiving the host's world (about 1 MB)."); _card.Add(note);
            var boot = GameBootstrap.Instance;
            IVisualElementScheduledItem poll = null;
            poll = _card.schedule.Execute(() =>
            {
                var c = boot.Client;
                if (c == null) { poll.Pause(); Fail("Connection failed"); return; }
                if (c.RefuseReason != null) { poll.Pause(); Fail("The host refused: " + c.RefuseReason); return; }
                if (!c.Connected) { poll.Pause(); Fail("Connection to the host was lost"); return; }
                if (!c.Joined) return;
                poll.Pause();
                _mode = Mode.Client;
                if (boot.Session.SetupComplete) { CloseOverlay(); return; }               // oyun sürüyor (geç katılım / yeniden bağlanma): kabuk GameReady ile açılır
                if (boot.Session.SetupDone[boot.LocalSeat]) { ShowLobbyPage(); return; }  // kurulumumuz gönderilmişti: diğerleri bekleniyor
                var seat = DefaultSeat(boot.LocalSeat);
                seat.ManagerName = c.Name;
                var club = boot.World.GetHumanClub(boot.LocalSeat);
                if (club != null && !string.IsNullOrEmpty(club.Name)) { seat.ClubName = club.Name; seat.ShortName = club.ShortName ?? seat.ShortName; }
                _data = new SetupData { Count = 1, Seats = new[] { seat }, Online = true };
                _seat = 0;
                ShowIdentityPage();
            }).Every(100);
            void Fail(string msg)
            {
                note.text = msg;
                var back = new Button(() => { boot.StopNetwork(); ShowJoinPage(); }) { text = "‹  BACK" }; back.AddToClassList("setup-btn"); back.AddToClassList("secondary"); back.style.marginTop = 16; back.style.alignSelf = Align.FlexStart;
                _card.Add(back);
            }
        }

        // ---------- 3b) LOBİ (host ve istemci) ----------
        private void ShowLobbyPage()
        {
            var boot = GameBootstrap.Instance;
            _card.Clear();
            _card.Add(Title("LOBBY"));
            if (boot.Net == GameBootstrap.NetMode.Host)
            {
                var ips = TcpTransport.LocalAddresses();
                _card.Add(Note($"Your address for the others (JOIN ONLINE GAME): {(ips.Count > 0 ? string.Join("  ·  ", ips) : "no network address found")}   —   port {boot.NetPort}"));
                _card.Add(Note("Same network (LAN): give the address above. Over the internet: forward TCP port " + boot.NetPort + " on your router and give your public IP, or use a VPN such as Radmin VPN / ZeroTier / Tailscale and give that address."));
            }
            else _card.Add(Note("Connected to the host. Budgets are set once everyone has connected; the game starts when every manager is ready."));
            var list = new VisualElement(); list.AddToClassList("lobby-list"); _card.Add(list);
            var status = Note(""); status.AddToClassList("setup-status"); _card.Add(status);
            var budget = new Button(ShowBudgetPage) { text = "SET YOUR BUDGET  ▶" }; budget.AddToClassList("setup-btn"); budget.style.marginTop = 12; budget.style.alignSelf = Align.Center; budget.style.display = DisplayStyle.None; _card.Add(budget);
            bool Mine() => boot.Session != null && boot.Session.SetupDone[boot.LocalSeat];
            string last = null;
            void Refresh()
            {
                var rows = boot.Lobby();
                string key = string.Join("|", rows.Select(r => $"{r.Seat}{r.Name}{r.Club}{r.Connected}{r.SetupDone}{boot.World?.GetHumanClub(r.Seat)?.BadgeId}")) + Mine();
                if (key == last) return;
                last = key;
                list.Clear();
                foreach (var r in rows)
                {
                    var row = new VisualElement(); row.AddToClassList("lobby-row");
                    var seat = new Label($"SEAT {r.Seat + 1}"); seat.AddToClassList("lobby-seat"); row.Add(seat);
                    var hcl = boot.World?.GetHumanClub(r.Seat);
                    if (hcl != null) { var bd = ClubLogos.Badge(hcl, 22, 8); bd.style.marginRight = 8; row.Add(bd); }
                    var who = new Label(string.IsNullOrEmpty(r.Name) ? "—" : r.Name); who.AddToClassList("lobby-name"); row.Add(who);
                    var club = new Label(r.Club ?? ""); club.AddToClassList("lobby-club"); row.Add(club);
                    string st = !r.Connected ? "not connected" : r.SetupDone ? "ready" : "budget…";
                    var stL = new Label(st); stL.AddToClassList("lobby-status"); stL.EnableInClassList("ok", r.Connected && r.SetupDone); stL.EnableInClassList("off", !r.Connected); row.Add(stL);
                    list.Add(row);
                }
                int done = rows.Count(r => r.SetupDone), connected = rows.Count(r => r.Connected), total = rows.Count;
                bool all = total > 0 && connected == total;
                budget.style.display = all && !Mine() ? DisplayStyle.Flex : DisplayStyle.None;
                status.text = total == 0 ? "" : !all ? $"Waiting for everyone to connect — {connected} of {total}" : !Mine() ? "Everyone is here — set your budget" : $"{done} of {total} managers ready";
            }
            Refresh();
            IVisualElementScheduledItem poll = null;
            poll = _card.schedule.Execute(() =>
            {
                if (boot.IsGameReady) { poll.Pause(); CloseOverlay(); return; }
                if (boot.Net == GameBootstrap.NetMode.Client && boot.Client != null && !boot.Client.Connected) { status.text = "Connection to the host was lost — reconnecting…"; if (!_reconnecting) { _reconnecting = true; boot.Reconnect(err => { _reconnecting = false; if (err != null) status.text = err; }); } return; }
                Refresh();
                // Herkes bağlandı ve bütçemiz verilmedi: bütçe sayfası bir kez kendiliğinden açılır (sonra lobideki düğmeyle)
                if (!_budgetOffered && !Mine()) { var rows = boot.Lobby(); if (rows.Count > 0 && rows.All(r => r.Connected)) { _budgetOffered = true; poll.Pause(); ShowBudgetPage(); } }
            }).Every(300);
        }
        private bool _reconnecting, _budgetOffered;

        /// <summary>Kurulum katmanını kaldırır (kabuk GameReady ile zaten kuruluyor).</summary>
        private void CloseOverlay()
        {
            _onDone = null;
            _overlay?.RemoveFromHierarchy();
            Destroy(this);
        }

        // ---------- 2a) Kimlik ----------
        private void ShowIdentityPage()
        {
            var d = _data.Seats[_seat];
            _card.Clear();
            _card.Add(Title(_mode == Mode.Local ? $"MANAGER {_seat + 1} OF {_data.Count}" : _mode == Mode.Host ? "YOUR CLUB — HOST" : $"YOUR CLUB — SEAT {GameBootstrap.Instance.LocalSeat + 1}"));
            _card.Add(Note(_mode == Mode.Local ? "Your name, your club and its colours. Press NEXT to set the budget." : "Your name, your club and its colours. Press NEXT to go to the lobby; budgets are set once everyone has connected."));

            var manager = Field("Manager name", d.ManagerName, v => d.ManagerName = v);
            var club = Field("Club name", d.ClubName, v =>
            {
                d.ClubName = v;
                if (!_shortEdited) { d.ShortName = Core.Commands.GameSession.MakeShortName(v); _shortField.SetValueWithoutNotify(d.ShortName); }
                UpdateBadge(d);
            });
            _shortEdited = false;
            var shortF = Field("Short name (3 letters)", d.ShortName, v => { _shortEdited = true; d.ShortName = v.ToUpperInvariant(); UpdateBadge(d); }, maxLength: 3);
            _shortField = shortF.Q<TextField>();
            var stadium = Field("Stadium name (optional)", d.StadiumName, v => d.StadiumName = v);
            _card.Add(manager); _card.Add(club); _card.Add(shortF); _card.Add(stadium);

            // Hazır amblemler (20 özgün tasarım): tıkla → seçilir, renkler amblemin çiftine döner; başka menajerin aldığı amblem soluk ve kapalı
            _card.Add(CrestPicker(d));

            // Renkler + rozet önizleme
            var colors = new VisualElement(); colors.AddToClassList("setup-row"); colors.style.alignItems = Align.FlexStart;
            var left = new VisualElement(); left.style.flexGrow = 1;
            left.Add(SwatchRow("Primary colour", d.PrimaryColor, hex => { d.PrimaryColor = hex; UpdateBadge(d); }));
            left.Add(SwatchRow("Secondary colour", d.SecondaryColor, hex => { d.SecondaryColor = hex; UpdateBadge(d); }));
            colors.Add(left);
            _badge = new VisualElement(); _badge.AddToClassList("setup-badge");
            _badgeText = new Label(); _badgeText.AddToClassList("setup-badge-text"); _badge.Add(_badgeText);
            var badgeBox = new VisualElement(); badgeBox.AddToClassList("setup-badgebox"); badgeBox.Add(_badge);
            badgeBox.Add(Note("badge preview"));
            colors.Add(badgeBox);
            _card.Add(colors);
            UpdateBadge(d);
            var idStatus = Note(""); idStatus.AddToClassList("setup-status"); idStatus.style.color = Pages.Page.AttrLow; _card.Add(idStatus);

            var buttons = new VisualElement(); buttons.AddToClassList("setup-row"); buttons.style.justifyContent = Justify.FlexEnd; buttons.style.marginTop = 18;
            var next = new Button(() =>
            {
                if (string.IsNullOrEmpty(d.BadgeId)) { idStatus.text = "Pick a badge for your club."; return; }   // amblemsiz ilerlenmez (her menajerin kulübünün bir amblemi olur)
                if (string.IsNullOrWhiteSpace(d.ManagerName)) d.ManagerName = $"Manager {_seat + 1}";
                if (string.IsNullOrWhiteSpace(d.ClubName)) d.ClubName = $"Team {_seat + 1}";
                if (string.IsNullOrWhiteSpace(d.ShortName)) d.ShortName = Core.Commands.GameSession.MakeShortName(d.ClubName);
                var boot = GameBootstrap.Instance;
                if (_mode == Mode.Local)
                {
                    // Aynı ekranda sırayla: önceki menajerin aldığı amblem alınamaz
                    for (int s = 0; s < _seat; s++) if (!string.IsNullOrEmpty(d.BadgeId) && _data.Seats[s].BadgeId == d.BadgeId) { idStatus.text = $"That badge is already taken by {_data.Seats[s].ClubName} ({_data.Seats[s].ManagerName}). Pick another one."; return; }
                    ShowBudgetPage();
                }
                else if (_mode == Mode.Host && !boot.Networked) Finish();                      // dünya + host başlat + kimlik → lobi
                else
                {
                    GameBootstrap.LastManagerName = d.ManagerName;
                    var r = boot.SendIdentity(d);                                              // istemci ya da kimliği düzelten host; amblem çakışırsa host reddeder
                    if (!r.Ok) { idStatus.text = r.Message; return; }
                    ShowLobbyPage();
                }
            }) { text = "NEXT  ▶" };
            next.AddToClassList("setup-btn");
            buttons.Add(next);
            _card.Add(buttons);
        }

        /// <summary>Amblem ızgarası: Badges klasöründeki bütün PNG'ler (56 px; Crests.All, tasarımın varsayılan renkleriyle), seçili olan turuncu çerçeveli; amblem seçimi zorunludur ("None" yok — seçilmeden NEXT ilerlemez). Seçilince kulüp renkleri tasarımın çiftine döner; renk değiştirilince büyük önizlemedeki amblem o renklere boyanır. Başka insan kulübünün (dünyada ya da bu ekranda önceki koltukta) aldığı amblem soluk ve tıklanamaz.</summary>
        private VisualElement CrestPicker(SeatSetup d)
        {
            var box = new VisualElement(); box.style.marginTop = 10;
            var title = Note("Badge — pick one of the ready-made designs (each manager gets a different one)."); title.style.marginBottom = 4; box.Add(title);
            var grid = new VisualElement(); grid.AddToClassList("crest-grid");
            var world = GameBootstrap.Instance?.World;
            string TakenBy(string id)
            {
                if (string.IsNullOrEmpty(id)) return null;
                if (world != null) foreach (var c in world.Clubs) if (c.IsHuman && c.BadgeId == id && !(_mode != Mode.Local && c.Seat == GameBootstrap.Instance.LocalSeat) && !(_mode == Mode.Local && c.Seat == _seat)) return $"{c.DisplayName} ({c.ManagerName})";
                if (_data != null) for (int s = 0; s < _data.Count; s++) if (s != _seat && _data.Seats[s] != null && _data.Seats[s].BadgeId == id) return $"{_data.Seats[s].ClubName} ({_data.Seats[s].ManagerName})";
                return null;
            }
            var tiles = new List<(string id, VisualElement el)>();
            void Refresh() { foreach (var (id, el) in tiles) el.EnableInClassList("selected", (d.BadgeId ?? "") == id); }
            // "None" seçeneği yok: kulübün amblemi seçilmeden NEXT ilerlemez ("Pick a badge for your club.")
            foreach (var cr in Crests.All)
            {
                var tile = new VisualElement(); tile.AddToClassList("crest-tile");
                var tex = Crests.Texture(cr.Id, cr.Primary, cr.Secondary);   // ızgarada tasarımın varsayılan renkleri; büyük önizleme kulübün seçtiği renklerle
                if (tex != null) { var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore }; img.style.width = 48; img.style.height = 48; tile.Add(img); }
                else { var l = new Label(cr.Name) { pickingMode = PickingMode.Ignore }; l.AddToClassList("crest-none"); tile.Add(l); }
                string taken = TakenBy(cr.Id);
                tile.tooltip = taken != null ? $"{cr.Name} — taken by {taken}" : cr.Name;
                if (taken != null) tile.AddToClassList("taken");
                else
                {
                    var c = cr;
                    tile.RegisterCallback<ClickEvent>(_ =>
                    {
                        d.BadgeId = c.Id; if (!string.IsNullOrEmpty(c.Primary)) d.PrimaryColor = c.Primary; if (!string.IsNullOrEmpty(c.Secondary)) d.SecondaryColor = c.Secondary;   // renkler amblemin çiftine döner (sonradan değiştirilebilir)
                        Refresh(); ShowIdentityPage();   // renk satırları da yenilensin
                    });
                }
                grid.Add(tile); tiles.Add((cr.Id, tile));
            }
            Refresh();
            box.Add(grid);
            return box;
        }

        private bool _shortEdited;
        private TextField _shortField;
        private VisualElement _badge; private Label _badgeText;

        private void UpdateBadge(SeatSetup d)
        {
            if (_badge == null) return;
            var tex = Crests.Texture(d.BadgeId, d.PrimaryColor, d.SecondaryColor);   // amblem seçili renklerle boyanır; renk değişince yenilenir
            _badge.EnableInClassList("has-crest", tex != null);
            _badge.style.backgroundImage = tex != null ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
            if (tex != null)
            {
                _badge.style.backgroundColor = Color.clear;
                _badge.style.borderTopColor = _badge.style.borderBottomColor = _badge.style.borderLeftColor = _badge.style.borderRightColor = Color.clear;
                _badgeText.text = "";
                return;
            }
            _badge.style.backgroundColor = ParseColor(d.PrimaryColor, Color.blue);
            _badge.style.borderTopColor = _badge.style.borderBottomColor = _badge.style.borderLeftColor = _badge.style.borderRightColor = ParseColor(d.SecondaryColor, Color.white);
            _badgeText.text = string.IsNullOrEmpty(d.ShortName) ? "" : d.ShortName;
            _badgeText.style.color = ParseColor(d.SecondaryColor, Color.white);
        }

        private VisualElement SwatchRow(string label, string current, Action<string> onPick)
        {
            var box = new VisualElement(); box.AddToClassList("setup-field");
            box.Add(new Label(label) { pickingMode = PickingMode.Ignore });
            var row = new VisualElement(); row.AddToClassList("swatch-row");
            var swatches = new List<VisualElement>();
            foreach (var (name, hex) in Palette)
            {
                var sw = new VisualElement { tooltip = name }; sw.AddToClassList("swatch");
                sw.style.backgroundColor = ParseColor(hex, Color.grey);
                sw.EnableInClassList("selected", string.Equals(hex, current, StringComparison.OrdinalIgnoreCase));
                string h = hex;
                sw.RegisterCallback<ClickEvent>(_ =>
                {
                    foreach (var o in swatches) o.RemoveFromClassList("selected");
                    sw.AddToClassList("selected");
                    onPick(h);
                });
                swatches.Add(sw); row.Add(sw);
            }
            box.Add(row);
            return box;
        }

        // ---------- 2b) Bütçe ----------
        /// <summary>BÜTÇE (Finans §1; karar): iki bütçe ve aralarında TEK kaydırıcı — yıllık personel bütçesi (StaffBudgetDefault) ve transfer bütçesi (GameConfig.StartingBudget); toplam sabittir,
        /// kaydırıcı personel bütçesini StaffBudgetMin–StaffBudgetMax arasında StaffBudgetStep (€1M) adımıyla oynatır, fark transfer bütçesinden düşer ya da ona eklenir. Görünüm FM27'nin Budget Adjustment penceresidir
        /// (Pages.SplitSlider: solda Staff Budget, sağda Transfer Budget, ‹ · noktalı ray · ›; sağa = transfer bütçesine). Tesis ve U21 sorulmaz. Aynı kaydırıcı oyun boyunca
        /// FINANCES'ta ve draft'ın Staff sayfasında açıktır (Page.BudgetSplit).</summary>
        private void ShowBudgetPage()
        {
            var d = _data.Seats[_seat];
            var b = d.Budget;
            if (!_prep && !b.Allocated && !_prepBudgetTried && GameBootstrap.Instance.World != null)
            {   // bu oyunun koduyla offline hazırlık yapılmışsa: orada seçilen personel bütçesiyle açılır (menajer yine değiştirebilir)
                _prepBudgetTried = true;
                var pf = GameBootstrap.Instance.PrepForGame();
                if (pf != null && pf.Staff >= 0) b.Staff = pf.Staff;
            }
            _card.Clear();
            _card.Add(Title(_prep ? "BUDGET — DRAFT PREP" : $"BUDGET — {d.ClubName.ToUpperInvariant()}"));

            long total = b.Total, min = BudgetRules.StaffMin, max = Math.Min(BudgetRules.StaffMax, total), step = BudgetRules.Step;
            b.Staff = Math.Max(min, Math.Min(max, BudgetRules.RoundStep(b.Staff)));
            var error = new Label(); error.AddToClassList("budget-error");

            // Kaydırıcının değeri: en yüksek personel bütçesinden kaç adım aşağıda (0 = sol uç; sağ uç = en yüksek transfer bütçesi)
            var view = new Pages.SplitSlider((int)Math.Max(0, (max - min) / step), (int)((max - b.Staff) / step));
            view.Root.style.marginTop = 12;
            _card.Add(view.Root);
            _card.Add(error);

            void Refresh()
            {
                view.TransferValue.text = Money.Format(b.Transfer);
                view.StaffValue.text = Money.Format(b.Staff) + " p/a";
                error.text = BudgetRules.Validate(b, out var err) ? "" : err;
            }
            view.Slider.RegisterValueChangedCallback(e =>
            {
                b.Staff = Math.Max(min, Math.Min(max, BudgetRules.RoundStep(max - e.newValue * step)));
                Refresh();
            });
            Refresh();

            var buttons = new VisualElement(); buttons.AddToClassList("setup-row"); buttons.style.justifyContent = Justify.SpaceBetween; buttons.style.marginTop = 12;
            var back = new Button(ShowIdentityPage) { text = "◀  BACK" }; back.AddToClassList("setup-btn"); back.AddToClassList("secondary");
            var confirm = new Button(() =>
            {
                if (!BudgetRules.Validate(b, out var err)) { error.text = err; return; }
                b.Allocated = true;
                if (_prep) { Finish(); return; }   // hazırlık: yalnız koltuk 0 sorulur; öteki koltuklar varsayılanla
                if (_mode != Mode.Local)
                {
                    // Ağ: kimlik + bütçe + tamam host'a gider, lobide diğerleri beklenir
                    GameBootstrap.LastManagerName = _data.Seats[0].ManagerName;
                    GameBootstrap.Instance.FinishSetup(_data);
                    ShowLobbyPage();
                    return;
                }
                _seat++;
                if (_seat < _data.Count) ShowIdentityPage(); else Finish();
            }) { text = _prep ? "CONFIRM — OPEN THE DATABASE  ▶" : _mode != Mode.Local ? "CONFIRM — READY  ▶" : _seat + 1 < _data.Count ? "CONFIRM — NEXT MANAGER  ▶" : "CONFIRM — START THE GAME  ▶" };
            confirm.AddToClassList("setup-btn");
            if (_prep) { back.style.visibility = Visibility.Hidden; back.SetEnabled(false); }   // dünya kurulmaya başladı: geri dönülmez
            buttons.Add(back); buttons.Add(confirm);
            _card.Add(buttons);
        }

        // ---------- 3) Bitir ----------
        private void Finish()
        {
            var boot = GameBootstrap.Instance;
            if (_mode == Mode.Client)
            {
                // Kendi kurulumu host'a gider (kimlik + bütçe + tamam); sonra lobi
                GameBootstrap.LastManagerName = _data.Seats[0].ManagerName;
                boot.FinishSetup(_data);
                ShowLobbyPage();
                return;
            }
            _card.Clear();
            _card.Add(Title("PREPARING THE WORLD…"));
            var note = Note("Drawing the league, building squads and fixtures.");
            _card.Add(note);
            IVisualElementScheduledItem poll = null;
            poll = _card.schedule.Execute(() =>
            {
                if (boot.Session == null)
                {   // dünya kurulamadıysa ekran sonsuza dek beklemesin: hata yazılır (ayrıntı Player.log'da)
                    if (boot.BuildError != null) { poll.Pause(); note.text = "The world could not be prepared: " + boot.BuildError + "\nPlease send Player.log from the SuperLig folder in Documents."; }
                    return;
                }
                poll.Pause();
                if (_mode == Mode.Host)
                {
                    GameBootstrap.LastManagerName = _data.Seats[0].ManagerName;
                    if (!boot.StartHost(NetProtocol.DefaultPort, _data.Seats[0].ManagerName)) { note.text = boot.NetStatus; return; }
                    boot.SendIdentity(_data.Seats[0]);   // kimlik hemen (lobi kulüp adını göstersin); bütçe herkes bağlanınca
                    ShowLobbyPage();
                    return;
                }
                _overlay.RemoveFromHierarchy();
                var done = _onDone; _onDone = null;
                Destroy(this);
                done?.Invoke(_data);
            }).Every(100);
        }

        // ---------- yardımcılar ----------
        private static Label Title(string t) { var l = new Label(t); l.AddToClassList("setup-title"); return l; }
        private static Label Note(string t) { var l = new Label(t); l.AddToClassList("setup-note"); return l; }

        private static VisualElement Field(string label, string value, Action<string> onChange, int maxLength = 40)
        {
            var box = new VisualElement(); box.AddToClassList("setup-field");
            box.Add(new Label(label) { pickingMode = PickingMode.Ignore });
            var tf = new TextField { value = value ?? "", maxLength = maxLength };
            tf.AddToClassList("setup-input");
            tf.RegisterValueChangedCallback(e => onChange(e.newValue));
            box.Add(tf);
            return box;
        }

        public static Color ParseColor(string hex, Color fallback) => ColorUtility.TryParseHtmlString(hex ?? "", out var c) ? c : fallback;
    }
}
