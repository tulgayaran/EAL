using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Kuruluş draft'ı (oyun başı), tek adım, tek tablo — PLAYER DATABASE (karar: menajere özel liste yok, herkes aynı veritabanından seçer): üstte seçilenler (istek listesi; sabit),
    /// altında draft'ın BÜTÜN oyuncuları (ad araması, "Scouted players only" kutusu, FILTER, sıralama; sıra seçilmemişken tahmini değere göre). Bilinen oyuncular herkese aynıdır (INFO FULL / GOOD / FAIR / POOR, tek değer);
    /// öteki herkes NONE'dır, değeri aralıktır, bütçe çubuğunda aralığın alt sınırı sayılır (GameSession.DraftFee). + ADD / − REMOVE listeyi yerinde yeniler. Sağ panelde özet (sayı, bütçe, mevki dağılımı) ve SUBMIT;
    /// gönderilince salt okunur. Kurallar GameConfig'te (DraftWishMin/Max, DraftMinGoalkeepers); doğrulama GameSession.DraftProblem.
    /// Ön seçim adımında kaydedilmiş oyunda o adımın görünümü açılır (pre).
    /// </summary>
    public sealed class DraftPage : Page
    {
        public override string Id => "draft";
        public override string Title => "Draft";
        public override string Icon => "★";

        private string _search = "";
        private const long SearchDelayMs = 200;   // arama kutusu: son tuştan sonra bekleme (ms) — yalnız arayüz
        private readonly PlayerFilter _filter = new PlayerFilter();   // FILTER penceresi: mevki, yaş, durum, bilgi, değer, maliyet, CA, PA (sayfa yeniden çizilince korunur)
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();   // seçilenler ve kalanlar kendi içinde sıralanır
        private readonly PlayerCols.Pager _pager = new PlayerCols.Pager();   // araç şeridindeki oyuncu sayısı ve veritabanının seçili grubu (1–5,000 · 5,001–10,000 · …)
        private bool _scoutedOnly;   // "Scouted players only" kutusu: yalnız hakkında bilgi olan oyuncular (draft'ın bilinen 218 oyuncusu); draft'ta işaretsiz açılır (veritabanının tamamı)

        /// <summary>Sağ panelin (MY DRAFT LIST) eni ve içindeki mevki planının boyu — pick sayfası ve My List sayfası aynı (yalnız arayüz): tablonun sağında boş kalan yer panele verildi.</summary>
        internal const float PanelW = 400, PitchH = 470;

        /// <summary>Sağ panelde mevki planının altındaki SQUAD PLANNER düğmesi: imzalananlar + o anki listeyle Squad Planner şeması pencerede (SquadPage.PlannerWindow).</summary>
        internal static VisualElement PlannerButton(Func<IEnumerable<Player>> players, Club club)
        {
            var b = new Button(() => SquadPage.PlannerWindow(players, GameBootstrap.Instance.World, club)) { text = "SQUAD PLANNER", tooltip = "Every position with your signed and listed players" };
            b.AddToClassList("tool-btn"); b.AddToClassList("draft-planner-btn");
            return b;
        }

        public override VisualElement Build(string tab)
        {
            var c = GameConfig.Current;
            var st = World.Draft.Seats[Boot.LocalSeat];
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            if (st == null || !World.Draft.Active) { page.Add(Placeholder("The draft is not open.")); return page; }
            var club = MyClub;
            bool pre = st.Phase == DraftPhase.PrePicks;

            // Başlık
            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            int round = World.Draft.ListRound;
            var title = new Label(Boot.PrepMode ? "DRAFT PREP — PLAYER DATABASE" : pre ? "DRAFT — STEP 1: YOUR OWN PICKS" : Session.DraftCompletionRound ? "DRAFT — COMPLETION ROUND: COMPLETE YOUR SQUAD" : round >= 2 ? $"DRAFT — ROUND {round}: ADD MORE PLAYERS" : "DRAFT — PLAYER DATABASE"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var signedNow = Session.DraftSigned(Boot.LocalSeat);   // imzalananlar: bonservis kasadan düştü, maaş ayrıldı — başlıktaki bütçe draft boyunca aynı kalır
            string infoText = $"Transfer budget {Money.Format(club.TransferBudget + signedNow.fees)}  (fees + first-year wages)" + (signedNow.count > 0 ? $"  ·  left to spend {Money.Format(Session.DraftSpendable(Boot.LocalSeat))}" : "") + (Boot.PrepMode ? $"  ·  game code {Boot.PrepCode}" : "");   // uzun açıklama yok (karar): yalnızca bütçe; offline hazırlıkta oyun kodu
            var info = new Label(infoText); info.AddToClassList("muted"); head.Add(info);
            page.Add(head);

            // Filtre şeridi tam genişlikte, tablo ile sağ panel aynı hizada başlar
            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            var table = TablePanel(st, out var fill, out var tools);
            page.Add(tools);
            body.Add(table);
            var summaryHost = new VisualElement(); summaryHost.style.flexShrink = 0; summaryHost.style.flexDirection = FlexDirection.Column; summaryHost.style.alignSelf = Align.Stretch; summaryHost.Add(SummaryPanel(st));
            body.Add(summaryHost);
            page.Add(body);
            // + ADD / − REMOVE: sayfa yeniden çizilmez (liste başa kaymasın) — tablo yerinde yenilenir, sağ panel yeniden kurulur
            PlayerCols.DraftChanged = () =>
            {
                if (summaryHost.panel == null) { PlayerCols.DraftChanged = null; UIShell.Instance.Rebuild(); return; }   // sayfa değişmiş
                fill();
                summaryHost.Clear(); summaryHost.Add(SummaryPanel(st));
                UIShell.Instance.RefreshTopbarPublic();
            };
            return page;
        }

        // ---------- Sol: tek tablo — üstte imzalananlar ve seçilenler (sabit), altında Player Database: draft'ın bütün oyuncuları ----------
        private VisualElement TablePanel(DraftSeatState st, out Action fill, out VisualElement toolsOut)
        {
            var c = GameConfig.Current;
            bool pre = st.Phase == DraftPhase.PrePicks;
            var panel = new VisualElement(); panel.style.flexGrow = 1; panel.style.marginRight = 10;

            var rows = new List<Player>();
            var keys = PlayerCols.DefaultKeys();
            var note = new Label(); note.AddToClassList("muted"); note.style.marginTop = 4; note.style.whiteSpace = WhiteSpace.Normal;
            MultiColumnListView lv = null;

            bool Filter(Player p) => _filter.Match(p) && (!_scoutedOnly || !Knowledge.Unscouted(World, MyClub, p));   // FILTER penceresi (PlayerFilter) + "Scouted players only" kutusu
            List<Player> scouted = null;   // bilinen oyuncular (INFO'su NONE olmayanlar): kutu ilk işaretlendiğinde bir kez toplanır
            // Veritabanı: draft'ın bütün oyuncuları (açık artırmada satılanlar ve insan kulübüne gidenler hariç) — sayfa kurulurken bir kez toplanır
            var all = pre ? new List<Player>() : World.Players.Where(p => World.InDraftScope(p) && !World.Draft.SoldPlayerIds.Contains(p.Id) && !(p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman)).ToList();
            List<Player> cached = null;   // süzülmüş veritabanı, taban sırada (tahmini değer; aramada isabet): arama / kutu / FILTER değişince yeniden kurulur
            List<Player> shown = null;    // seçili grup (PlayerCols.Pager), sütun sırasına dizilmiş: grup ya da sıra değişince yeniden kurulur; + ADD / − REMOVE yalnız üst satırları ayırır (her tıkta sıralanmaz)
            void Fill(bool recompute, bool regroup = false)   // arama kutusu yeniden çizilmeden liste yerinde yenilenir (odak kaybolmasın)
            {
                var signed = World.PlayersOf(MyClub).Where(Filter).ToList();                 // en üstte: draft'ta imzalananlar (açık artırma) — listeden çıktılar ama görünür kalır
                var tk = PlayerSearch.Tokens(_search); bool searching = tk.Sum(t => t.Length) >= 2;
                var picked = st.Wish.Select(World.GetPlayer).Where(p => p != null).Where(Filter).ToList();        // sabit üst grup
                List<Player> rest;
                if (pre)
                {
                    var pool = World.Players.Where(p => PlayerSearch.Matches(p, tk) && !st.InWish(p.Id) && World.InDraftScope(p) && !(p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman)).Where(Filter);   // havuz kulüplerinin oyuncuları draft'ta aranmaz (yalnız sezon içi)
                    rest = PlayerSearch.Find(pool, _search, 300);
                }
                else
                {
                    if (recompute || cached == null)
                    {
                        // Önce kutu ve AD (ucuz: adlar önbellekli), FILTER yalnız kalanlarda; taban sıra tahmini değere göre (gerçek değer sızmaz), aramada isabete göre
                        if (_scoutedOnly && scouted == null) scouted = all.Where(p => !Knowledge.Unscouted(World, MyClub, p)).ToList();
                        var source = _scoutedOnly ? scouted : all;
                        IEnumerable<Player> q = searching ? source.Where(p => PlayerSearch.Matches(p, tk)) : source;
                        var list = q.Where(p => _filter.Match(p)).ToList();
                        list = searching ? PlayerSearch.Find(list, _search, int.MaxValue) : list.OrderByDescending(p => Knowledge.ValueEstimate(World, MyClub, p)).ThenBy(p => p.Name).ToList();   // eşleşmelerin hepsi: uzun liste gruplara bölünür (PlayerCols.Pager)
                        if (cached != null) _pager.Page = 0;   // arama / kutu / FILTER değişti: ilk grup (sayfa ilk kurulurken seçili grup korunur)
                        cached = list; shown = null;
                    }
                    if (regroup || shown == null) { shown = _pager.Slice(cached, all.Count); PlayerCols.Apply(shown, keys, _sort); }   // sütun sıralaması yalnız gösterilen grubu dizer (grup değişmez)
                    if (searching) { signed = PlayerSearch.Find(signed, _search, 500); picked = PlayerSearch.Find(picked, _search, 500); }
                    var wish = new HashSet<int>(st.Wish);
                    rest = shown.Where(p => !wish.Contains(p.Id)).ToList();   // seçili grubun listemde olmayanları (listemdekiler üst satırlarda)
                }
                PlayerCols.Apply(signed, keys, _sort);
                PlayerCols.Apply(picked, keys, _sort);
                if (pre) PlayerCols.Apply(rest, keys, _sort);
                rows.Clear(); rows.AddRange(signed); rows.AddRange(picked); rows.AddRange(rest);
                string signedTxt = signed.Count > 0 ? $"{signed.Count} signed + " : "";
                lv?.RefreshItems();
                string knowledge = pre ? $"  Every manager sees the same information: well-known players in full, the rest as ranges — from narrow (GOOD) to wide (NONE) — until you sign them; buying unseen is your risk. Your scouting budget sharpens the ranges once the season starts." : "";
                note.text = pre
                    ? (PlayerSearch.Tokens(_search).Sum(t => t.Length) < 2 ? $"{picked.Count} picked (top rows). Type at least 2 letters to search the whole database." : $"{picked.Count} picked (top rows) + {rest.Count} search results.") + knowledge
                    : signed.Count + picked.Count > 0 ? $"{signedTxt}{picked.Count} on your list (top rows)." : "";   // veritabanının sayısı üst şeritte (PlayerCols.Pager)
                note.style.display = note.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
            void Fill0() => Fill(true);
            void Regroup() => Fill(false, true);   // grup ya da sütun sırası değişti: veritabanı yeniden süzülmez, gösterilen grup yeniden kurulur

            // Araçlar: ad araması (en az 2 harf; veritabanını ada göre süzer); yanında FILTER (ayrı pencere: mevki, yaş, durum, bilgi, değer, maliyet, CA, PA), süzgece uyan oyuncu sayısı ve "Showing" grup seçimi (PlayerCols.Pager)
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools"); tools.style.flexWrap = Wrap.Wrap;
            {
                var search = new TextField { value = _search, tooltip = "Filter the database by name (at least 2 letters)" }; search.AddToClassList("draft-search");
                // Yazarken her harfte değil, son tuştan SearchDelayMs sonra BİR KEZ yenilenir (her harfte bütün listeyi yeniden kurmak yazmayı takıyordu — üst şerit araması gibi akıcı)
                IVisualElementScheduledItem pending = null;
                search.RegisterValueChangedCallback(e =>
                {
                    _search = e.newValue;
                    if (pending == null) pending = search.schedule.Execute(Fill0);
                    pending.ExecuteLater(SearchDelayMs);
                });
                tools.Add(new Label("Name") { pickingMode = PickingMode.Ignore });
                tools.Add(search);
                if (!pre)
                {   // "Scouted players only" (Scouting › Player Database'teki kutunun aynısı): yalnız INFO'su NONE olmayanlar
                    var only = new Toggle { text = "Scouted players only", value = _scoutedOnly }; only.AddToClassList("setup-toggle"); only.AddToClassList("tc-hide"); only.style.marginLeft = 12;
                    only.RegisterValueChangedCallback(e => { _scoutedOnly = e.newValue; Fill0(); });
                    tools.Add(only);
                }
            }
            tools.Add(_filter.MakeButton(Fill0));   // OK → liste yerinde yenilenir
            if (!pre) _pager.AddTo(tools, () => { Regroup(); lv.schedule.Execute(() => { if (rows.Count > 0) lv.ScrollToItem(0); }); });   // oyuncu sayısı + "Showing" grubu; grup değişince liste başa döner
            toolsOut = tools;   // sayfa üstüne, tam genişlik

            var cols = new Columns();
            cols.Add(PlayerCols.DraftAction(rows));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 200));   // Scouting ile aynı satır: iki satırlı ad + mini mevki haritası
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.AgeCol(rows, 44));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows, true);   // VALUE · WAGE P/A · 1Y COST — bilinen oyuncuda tek değer, NONE oyuncuda aralık
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 120));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _sort, Regroup);   // sıra: yalnız gösterilen grup dizilir
            panel.Add(lv);
            panel.Add(note);
            Fill(true);
            fill = () => Fill(false);   // + ADD / − REMOVE: veritabanı yeniden süzülmez / sıralanmaz, üst satırlar yeniden ayrılır
            return panel;
        }

        // ---------- Sağ: özet + gönder (satırlar tabloda) ----------
        private VisualElement SummaryPanel(DraftSeatState st)
        {
            var c = GameConfig.Current; var club = MyClub;
            bool pre = st.Phase == DraftPhase.PrePicks;
            var w = Widget(pre ? "MY OWN PICKS" : "MY DRAFT LIST", out var wbody, 0f);
            w.style.width = PanelW; w.style.flexShrink = 0; w.style.flexGrow = 1; w.style.minHeight = 0;   // tablo kadar uzasın
            // Gövde: üstte kaydırılabilir içerik (özet, bütçe, mevki planı), altta hep görünen gönder düğmesi — kısa ekranda (1512 × 982 Mac: mantıksal 1000 px) düğme ekran dışına taşıyordu
            wbody.style.flexGrow = 1; wbody.style.minHeight = 0; wbody.style.flexDirection = FlexDirection.Column;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0; wbody.Add(scroll);
            var body = scroll.contentContainer;
            var foot = new VisualElement(); foot.style.flexShrink = 0; wbody.Add(foot);
            var wish = st.Wish.Select(World.GetPlayer).ToList();
            var squad = World.PlayersOf(club).ToList();   // draft'ta imzalananlar: mevki kutuları ve kapsama planında listeyle birlikte
            long total = wish.Sum(p => Session.DraftFee(Boot.LocalSeat, p)), wages = wish.Sum(p => p.Wage);   // liste dışı oyuncuda değer aralığının alt sınırı

            if (pre)
            {
                body.Add(Line($"Own picks: {st.PrePicks.Count} / {c.DraftPrePicks}", "hdr-strong"));
                var note = Line($"You can pick up to {c.DraftPrePicks} players yourself from the whole database.", "muted"); note.style.whiteSpace = WhiteSpace.Normal; body.Add(note);   // uzun açıklama yok (karar)
            }
            else if (World.Draft.ListRound >= 2)
            {
                // Alt alta (karar): kaynaklar, kaleci, en sonda toplam
                int confirmed = wish.Count(p => st.Confirmed.Contains(p.Id));
                body.Add(Line($"Signed: {club.PlayerIds.Count}", "muted"));
                body.Add(Line($"Confirmed from earlier rounds: {confirmed}", "muted"));
                body.Add(Line($"New this round: {wish.Count - confirmed}", "muted"));
                body.Add(Line($"Total: {wish.Count + club.PlayerIds.Count} / {c.DraftWishMin}   (list max {c.DraftWishMax})", "hdr-strong"));
            }
            else
            {
                // Tek ortak veritabanı (karar): kaynak ayrımı yok — yalnız toplam
                if (club.PlayerIds.Count > 0) body.Add(Line($"Signed: {club.PlayerIds.Count}", "muted"));
                body.Add(Line($"Total: {wish.Count + club.PlayerIds.Count} / {c.DraftWishMin}   (max {c.DraftWishMax})", "hdr-strong"));
            }
            body.Add(DraftBudgetBar(Boot.LocalSeat, total, wages));   // imzalananlar soluk dilimde: imzalanınca LEFT artmaz, maliyetleri kaybolmaz
            if (Session.DraftCompletionRound && !st.Submitted) { var cn = Line("Completion round: you can only add players no other manager has on his list — there is no auction. Signing follows.", "muted"); cn.style.whiteSpace = WhiteSpace.Normal; cn.style.color = AttrLow; body.Add(cn); }
            body.Add(PositionTiles(squad.Concat(wish)));
            body.Add(CoverageBox("POSITION COVERAGE", () => squad.Concat(wish), PitchH, World, club, club));   // imzalananlar + listedekilerle mevki planı; sağ üstte görünüm: ortalama kapsama / Best XI; tanınmayanların yıldızı aralık
            body.Add(PlannerButton(() => squad.Concat(wish), club));   // Squad Planner şeması pencerede: imzalananlar + o anki liste

            var problems = Session.DraftProblems(Boot.LocalSeat);
            string problem = problems.Count > 0 ? problems[0] : null;
            if (Boot.PrepMode)
            {   // offline hazırlık: liste gönderilmez — her değişiklikte bu bilgisayardaki dosyaya yazılır (GameBootstrap.SavePrep), çevrimiçi draft açılınca oradan yüklenir
                bool first = true;
                foreach (var pr in problems) { if (pr.StartsWith("Over budget")) continue; var msg = Line(pr, "muted"); msg.style.marginTop = first ? 8 : 2; msg.style.whiteSpace = WhiteSpace.Normal; msg.style.color = AttrLow; foot.Add(msg); first = false; }
                var saved = Line("✓ SAVED ON THIS PC", "hdr-strong"); saved.style.color = AttrHigh; saved.style.marginTop = 8; foot.Add(saved);
            }
            else if (st.Submitted)
            {
                var ok = Line(Session.DraftCompletionRound ? "✓ YOUR SQUAD IS COMPLETE WITHIN BUDGET — waiting for the managers in the completion round. Press CONTINUE." : "✓ LIST SUBMITTED — waiting for the other managers. Press CONTINUE.", "hdr-strong"); ok.style.color = AttrHigh; ok.style.marginTop = 10; ok.style.whiteSpace = WhiteSpace.Normal; foot.Add(ok);
            }
            else
            {
                if (problems.Count > 0)
                {
                    // bütçe aşımı satırı yazılmaz: bütçe çubuğu OVER BY'ı kırmızı gösterir; yalnız sayı / kaleci eksikleri yazılır (gönderme düğmesi yine kapalı)
                    bool first = true;
                    foreach (var pr in problems) { if (pr.StartsWith("Over budget")) continue; var msg = Line(pr, "muted"); msg.style.marginTop = first ? 8 : 2; msg.style.whiteSpace = WhiteSpace.Normal; msg.style.color = AttrLow; foot.Add(msg); first = false; }
                }
                if (!pre && Boot.CanLoadPrepList(out var prepFile))
                {   // offline hazırlık listesi (tasarım §7.10): draft açılınca kendiliğinden yüklenir; liste boşken bu düğmeyle de yüklenir
                    var load = new Button(() => UIShell.Instance.LoadPrepList()) { text = $"LOAD PREP LIST ({prepFile.Wish.Count})", tooltip = "Load the list you prepared offline in DRAFT PREP" };
                    load.AddToClassList("setup-btn"); load.AddToClassList("secondary"); load.style.marginTop = 8; foot.Add(load);
                }
                var submit = new Button(() =>
                {
                    var r = Boot.Send(pre ? (Command)new DraftPicksSubmitCommand() : new DraftSubmitCommand());
                    if (!r.Ok) UIShell.Instance.Toast(r.Message);
                    else if (pre) UIShell.Instance.Toast("The player database is open");
                    _search = "";
                    if (r.Ok && !pre) UIShell.Instance.AfterListSubmitted();   // son liste geldiyse evre ilerledi: sıradaki koltuğa devir perdesi (açık artırma atlanınca 1. menajer)
                    else { UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic(); }
                }) { text = pre ? "SUBMIT PICKS  ▶" : Session.DraftCompletionRound ? "SUBMIT COMPLETED LIST  ▶" : World.Draft.ListRound >= 2 ? $"SUBMIT ROUND {World.Draft.ListRound}  ▶" : "SUBMIT MY LIST  ▶" };
                submit.AddToClassList("setup-btn"); submit.style.marginTop = 8; submit.SetEnabled(problem == null);
                foot.Add(submit);
            }
            return w;
        }
    }

    /// <summary>
    /// MY LIST (açık artırma sırasında; AuctionPage sağ paneldeki SEE YOUR LIST ▶ açar, ‹ geri götürür — menüde yok): o andaki listem, pick sayfasının tablosuyla aynı sütunlar (ad + yaş/mevki satırı,
    /// mevki haritası, POSITION, AGE, CA, PA, VALUE · WAGE P/A · 1Y COST, CLUB, NAT, INFO). En üstte draft'ta imzalananlar (açık artırma), kalın turuncu çizgiyle ayrılmış altta listemdeki
    /// (pick edilmiş) oyuncular; AUCTION sütunu çekişmeli olanların durumunu yazar (now · to come · leading). Salt okunur (liste gönderildi); başlığa tıklayarak sıralanır (iki grup kendi içinde), ada tıklanınca oyuncu.
    /// Sağda pick sayfasının özeti: sayılar, mevki kutuları, kapsama planı (imzalananlar + liste).
    /// </summary>
    public sealed class MyDraftListPage : Page
    {
        public override string Id => "draft-list";
        public override string Title => "My List";
        public override string Icon => "★";
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();

        public override VisualElement Build(string tab)
        {
            var c = GameConfig.Current; int seat = Boot.LocalSeat; var d = World.Draft;
            var st = d?.Seats[seat];
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            var club = MyClub;
            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back to the auction" }; back.AddToClassList("back-btn"); head.Add(back);
            var title = new Label("MY LIST"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            page.Add(head);
            if (st == null || !d.Active) { page.Add(Placeholder("The draft is not open.")); return page; }
            var signedAll = World.PlayersOf(club).ToList(); var wishAll = st.Wish.Select(World.GetPlayer).Where(p => p != null).ToList();
            var info = new Label($"{signedAll.Count} signed  ·  {wishAll.Count} on your list  ·  total {signedAll.Count + wishAll.Count} / {c.DraftSignMin}"); info.AddToClassList("muted"); head.Add(info);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            // Sol: tablo — üstte imzalananlar, çizgi, altta listedekiler
            var panel = new VisualElement(); panel.style.flexGrow = 1; panel.style.marginRight = 10;
            var rows = new List<Player>(); var keys = PlayerCols.DefaultKeys();
            MultiColumnListView lv = null;
            bool Signed(Player p) => p.ClubId.HasValue && p.ClubId == club.Id;
            void Fill()
            {
                var signed = World.PlayersOf(club).ToList(); var picked = st.Wish.Select(World.GetPlayer).Where(p => p != null).ToList();
                PlayerCols.Apply(signed, keys, _sort); PlayerCols.Apply(picked, keys, _sort);
                rows.Clear(); rows.AddRange(signed); rows.AddRange(picked);
                lv?.RefreshItems();
            }
            var open = d.Auction.Where(x => !x.Closed).ToList(); var cur = d.CurrentAuction;
            string AuctionState(Player p)
            {
                var a = open.FirstOrDefault(x => x.PlayerId == p.Id); if (a == null) return "";
                return a == cur ? (a.LeaderSeat == seat ? "now · leading" : "now") : a.LeaderSeat == seat ? "leading" : "to come";
            }
            var cols = new Columns();
            cols.Add(StatusCol(rows, Signed));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 200));
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.AgeCol(rows, 44));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows, true);   // VALUE · WAGE P/A · 1Y COST — imzalananlar ve bilinen oyuncular tek değer, NONE oyuncular aralık
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => Signed(p) ? club.DisplayName : p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 120));
            cols.Add(SquadPage.TextCol(rows, "auc", "AUCTION", 100, AuctionState, p => AuctionState(p).StartsWith("now") ? "attr-mid" : AuctionState(p).Contains("leading") ? "attr-high" : "dim", center: true));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: true, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _sort, Fill);
            panel.Add(lv);
            Fill();
            body.Add(panel);

            // Sağ: pick sayfasının özeti (gönderme yok)
            var w = Widget("MY DRAFT LIST", out var wbody, 0f); w.style.width = DraftPage.PanelW; w.style.flexShrink = 0; w.style.flexGrow = 1; w.style.minHeight = 0;
            wbody.style.flexGrow = 1; wbody.style.minHeight = 0;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0; wbody.Add(scroll); var sb = scroll.contentContainer;
            sb.Add(Line($"Signed: {signedAll.Count}", "muted"));
            sb.Add(Line($"On your list: {wishAll.Count}  (in the auction: {wishAll.Count(p => open.Any(x => x.PlayerId == p.Id))})", "muted"));
            sb.Add(Line($"Total: {signedAll.Count + wishAll.Count} / {c.DraftSignMin}", "hdr-strong"));
            sb.Add(DraftBudgetBar(seat, wishAll.Sum(p => Session.DraftFee(seat, p)), wishAll.Sum(p => p.Wage)));   // liste dışı oyuncuda değer aralığının alt sınırı
            sb.Add(PositionTiles(signedAll.Concat(wishAll)));
            sb.Add(CoverageBox("POSITION COVERAGE", () => World.PlayersOf(club).Concat(st.Wish.Select(World.GetPlayer).Where(p => p != null)), DraftPage.PitchH, World, club, club));
            sb.Add(DraftPage.PlannerButton(() => World.PlayersOf(club).Concat(st.Wish.Select(World.GetPlayer).Where(p => p != null)), club));   // Squad Planner şeması pencerede
            body.Add(w);
            page.Add(body);
            return page;
        }

        /// <summary>İlk sütun: ✓ SIGNED / ✓ (pick sayfasındaki düğmenin kapalı hali) ve imzalananlar ile listedekilerin sınırı — listedekilerin ilk satırının üstünde kalın turuncu çizgi (pick-sep; satırlar geri dönüşümlü, her bağlamada yeniden).</summary>
        private static Column StatusCol(List<Player> rows, Func<Player, bool> signed)
        {
            var c = new Column { name = "act", title = "", width = 82, resizable = false, sortable = false }; SquadPage.LeftHeader(c);
            c.makeCell = () => { var b = new Button(); b.AddToClassList("draft-btn"); b.SetEnabled(false); return b; };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var b = (Button)e;
                b.text = signed(p) ? "✓ SIGNED" : "✓";
                bool sep = !signed(p) && i > 0 && signed(rows[i - 1]);
                void MarkRow() { var row = b.parent; while (row != null && !row.ClassListContains("unity-multi-column-view__row-container")) row = row.parent; row?.EnableInClassList("pick-sep", sep); }
                if (b.parent != null) MarkRow(); else b.schedule.Execute(MarkRow);
            };
            return c;
        }
    }
}
