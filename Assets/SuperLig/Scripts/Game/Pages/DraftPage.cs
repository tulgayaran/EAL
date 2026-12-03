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
    /// Kuruluş draft'ı (oyun başı), iki adım, tek tablo:
    ///   1) OWN PICKS — scout listesi gelmeden tüm havuzda arama; + ADD denen oyuncular tablonun EN ÜSTÜNDE sabit kalır, arama sonuçları altına gelir;
    ///      SUBMIT PICKS → scout listesi üretilir.
    ///   2) SCOUTING LIST — arama kutusu yok; üstte seçilenler (istek listesi), altında scout listesinin kalanı (mevki/bant filtresi, sıralama);
    ///      yalnızca listeden eklenir. Sağ panelde yalnızca özet (sayı, bütçe, mevki dağılımı) ve SUBMIT; gönderilince salt okunur.
    /// Kurallar GameConfig'te (DraftPrePicks, DraftWishMin/Max, DraftMinGoalkeepers); doğrulama GameSession.DraftProblem.
    /// </summary>
    public sealed class DraftPage : Page
    {
        public override string Id => "draft";
        public override string Title => "Draft";
        public override string Icon => "★";

        private string _search = "";
        private readonly PlayerFilter _filter = new PlayerFilter();   // FILTER penceresi: mevki, yaş, durum, bilgi, değer, maliyet, CA, PA (sayfa yeniden çizilince korunur)
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();   // seçilenler ve kalanlar kendi içinde sıralanır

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
            var title = new Label(pre ? "DRAFT — STEP 1: YOUR OWN PICKS" : Session.DraftCompletionRound ? "DRAFT — COMPLETION ROUND: COMPLETE YOUR SQUAD" : round >= 2 ? $"DRAFT — ROUND {round}: ADD MORE FROM YOUR SCOUTING LIST" : "DRAFT — STEP 2: SCOUTING LIST"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var signedNow = Session.DraftSigned(Boot.LocalSeat);   // imzalananlar: bonservis kasadan düştü, maaş ayrıldı — başlıktaki bütçe draft boyunca aynı kalır
            string infoText = $"Transfer budget {Money.Format(club.TransferBudget + signedNow.fees)}  (fees + first-year wages)" + (signedNow.count > 0 ? $"  ·  left to spend {Money.Format(Session.DraftSpendable(Boot.LocalSeat))}" : "");   // uzun açıklama yok (karar): yalnızca bütçe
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

        // ---------- Sol: tek tablo — üstte seçilenler (sabit), altında arama sonuçları (1. adım) / scout listesi (2. adım) ----------
        private VisualElement TablePanel(DraftSeatState st, out Action fill, out VisualElement toolsOut)
        {
            var c = GameConfig.Current;
            bool pre = st.Phase == DraftPhase.PrePicks;
            var panel = new VisualElement(); panel.style.flexGrow = 1; panel.style.marginRight = 10;

            var rows = new List<Player>();
            var keys = PlayerCols.DefaultKeys();
            var note = new Label(); note.AddToClassList("muted"); note.style.marginTop = 4; note.style.whiteSpace = WhiteSpace.Normal;
            MultiColumnListView lv = null;

            bool Filter(Player p) => _filter.Match(p);   // FILTER penceresi (PlayerFilter)
            void Fill()   // arama kutusu yeniden çizilmeden liste yerinde yenilenir (odak kaybolmasın)
            {
                var signed = World.PlayersOf(MyClub).Where(Filter).ToList();                 // en üstte: draft'ta imzalananlar (ön seçim, açık artırma) — listeden çıktılar ama görünür kalır
                var picked = st.Wish.Select(World.GetPlayer).Where(Filter).ToList();        // sabit üst grup
                List<Player> rest;
                if (pre)
                {
                    var pool = World.Players.Where(p => !st.InWish(p.Id) && !(p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman)).Where(Filter);
                    rest = PlayerSearch.Find(pool, _search, 300);
                }
                else
                {
                    rest = st.Offered.Where(id => !st.InWish(id) && Session.DraftAvailable(id)).Select(World.GetPlayer).Where(Filter).ToList();   // 2. turda satılanlar / insan kulübüne gidenler yok
                    // Ad araması yalnızca scout listesinin içinde (karar 2026-09-21): iki grup da süzülür; kutu boşsa hepsi
                    if (PlayerSearch.Tokens(_search).Sum(t => t.Length) >= 2) { signed = PlayerSearch.Find(signed, _search, 500); picked = PlayerSearch.Find(picked, _search, 500); rest = PlayerSearch.Find(rest, _search, 500); }
                }
                PlayerCols.Apply(signed, keys, _sort);
                PlayerCols.Apply(picked, keys, _sort);
                PlayerCols.Apply(rest, keys, _sort);
                rows.Clear(); rows.AddRange(signed); rows.AddRange(picked); rows.AddRange(rest);
                string signedTxt = signed.Count > 0 ? $"{signed.Count} signed + " : "";
                lv?.RefreshItems();
                string knowledge = pre ? $"  Every manager sees the same information: well-known players in full, the rest as ranges — from narrow (GOOD) to wide (NONE: CA range up to {Knowledge.CaWidth(World, MyClub):0.#}★ wide, attributes ±{Knowledge.AttrWidth(World, MyClub)}) — until you sign them; buying unseen is your risk. Your scouting budget sharpens the ranges once the season starts." : "";
                note.text = pre
                    ? (PlayerSearch.Tokens(_search).Sum(t => t.Length) < 2 ? $"{picked.Count} picked (top rows). Type at least 2 letters to search the whole database." : $"{picked.Count} picked (top rows) + {rest.Count} search results.") + knowledge
                    : World.Draft.ListRound >= 2
                    ? $"{signedTxt}{picked.Count} on your list (top rows; {st.Confirmed.Count} confirmed from round 1) + {rest.Count} still available from your scouts. Click a column header to sort, a name for details."
                    : $"{signedTxt}{picked.Count} on your list (top rows) + {rest.Count} more offered by your scouts. Click a column header to sort, a name for details.";
            }

            // Araçlar: 1. adımda tüm havuzda arama; 2. adımda ve sonraki turlarda yalnızca scout listesi içinde ad araması; yanında FILTER (ayrı pencere: mevki, yaş, durum, bilgi, değer, maliyet, CA, PA)
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools"); tools.style.flexWrap = Wrap.Wrap;
            {
                var search = new TextField { value = _search, tooltip = pre ? "Search the whole database (at least 2 letters)" : "Filter your scouting list by name" }; search.AddToClassList("draft-search");
                search.RegisterValueChangedCallback(e => { _search = e.newValue; Fill(); });
                tools.Add(new Label(pre ? "Search all players" : "Name") { pickingMode = PickingMode.Ignore });
                tools.Add(search);
            }
            tools.Add(_filter.MakeButton(Fill));   // OK → liste yerinde yenilenir
            toolsOut = tools;   // sayfa üstüne, tam genişlik

            var cols = new Columns();
            cols.Add(PlayerCols.DraftAction(rows));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 200));   // Scouting ile aynı satır: iki satırlı ad + mini mevki haritası
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.AgeCol(rows, 44));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows, pre);   // VALUE · WAGE P/A · 1Y COST — ön seçimde arama bütün dünyada (listemizde olmayan aralık), scout listesi adımında yalnız listemiz
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 120));
            bool Mine(Player p) => p.ClubId.HasValue && p.ClubId == MyClub.Id;   // draft'ta imzalandı (kadroda)
            cols.Add(SquadPage.TextCol(rows, "src", "SOURCE", 84, p => Mine(p) ? "✓ signed" : st.PrePicks.Contains(p.Id) ? "✱ own pick" : st.InWish(p.Id) ? "✓ picked" : pre ? "search" : "scouts",
                                       p => Mine(p) ? "attr-high" : st.InWish(p.Id) ? "attr-mid" : "dim", center: true));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _sort, Fill);
            panel.Add(lv);
            panel.Add(note);
            Fill();
            fill = Fill;
            return panel;
        }

        // ---------- Sağ: özet + gönder (satırlar tabloda) ----------
        private VisualElement SummaryPanel(DraftSeatState st)
        {
            var c = GameConfig.Current; var club = MyClub;
            bool pre = st.Phase == DraftPhase.PrePicks;
            var w = Widget(pre ? "MY OWN PICKS" : "MY DRAFT LIST", out var wbody, 0f);
            w.style.width = 300; w.style.flexShrink = 0; w.style.flexGrow = 1; w.style.minHeight = 0;   // tablo kadar uzasın
            // Gövde: üstte kaydırılabilir içerik (özet, bütçe, mevki planı), altta hep görünen gönder düğmesi — kısa ekranda (1512 × 982 Mac: mantıksal 1000 px) düğme ekran dışına taşıyordu
            wbody.style.flexGrow = 1; wbody.style.minHeight = 0; wbody.style.flexDirection = FlexDirection.Column;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0; wbody.Add(scroll);
            var body = scroll.contentContainer;
            var foot = new VisualElement(); foot.style.flexShrink = 0; wbody.Add(foot);
            var wish = st.Wish.Select(World.GetPlayer).ToList();
            var squad = World.PlayersOf(club).ToList();   // draft'ta imzalananlar: mevki kutuları ve kapsama planında listeyle birlikte
            long total = wish.Sum(p => p.Value), wages = wish.Sum(p => p.Wage);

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
                // Alt alta (karar): ön seçim, scout listesinden seçilenler, kaleci, en sonda toplam
                int own = wish.Count(p => st.PrePicks.Contains(p.Id));
                if (club.PlayerIds.Count > 0) body.Add(Line($"Signed: {club.PlayerIds.Count}", "muted"));
                body.Add(Line($"Own picks: {own}", "muted"));
                body.Add(Line($"Scout list: {wish.Count - own}", "muted"));
                body.Add(Line($"Total: {wish.Count + club.PlayerIds.Count} / {c.DraftWishMin}   (max {c.DraftWishMax})", "hdr-strong"));
            }
            body.Add(DraftBudgetBar(Boot.LocalSeat, total, wages));   // imzalananlar soluk dilimde: ön seçimler imzalanınca LEFT artmaz, maliyetleri kaybolmaz
            if (Session.DraftCompletionRound && !st.Submitted) { var cn = Line("Completion round: you can only add players no other manager has on his list — there is no auction. Signing follows.", "muted"); cn.style.whiteSpace = WhiteSpace.Normal; cn.style.color = AttrLow; body.Add(cn); }
            body.Add(PositionTiles(squad.Concat(wish)));
            body.Add(CoverageBox("POSITION COVERAGE", () => squad.Concat(wish), 320, World, club, club));   // imzalananlar + listedekilerle mevki planı; sağ üstte görünüm: ortalama kapsama / Best XI; tanınmayanların yıldızı aralık

            var problems = Session.DraftProblems(Boot.LocalSeat);
            string problem = problems.Count > 0 ? problems[0] : null;
            if (st.Submitted)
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
                var submit = new Button(() =>
                {
                    var r = Boot.Send(pre ? (Command)new DraftPicksSubmitCommand() : new DraftSubmitCommand());
                    if (!r.Ok) UIShell.Instance.Toast(r.Message);
                    else if (pre) UIShell.Instance.Toast("Your scouting list is ready");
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
    /// mevki haritası, POSITION, AGE, CA, PA, VALUE · WAGE P/A · 1Y COST, CLUB, NAT, SOURCE, INFO). En üstte draft'ta imzalananlar (ön seçim, açık artırma), kalın turuncu çizgiyle ayrılmış altta listemdeki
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
            PlayerCols.AddMoneyCols(cols, rows, false);   // VALUE · WAGE P/A · 1Y COST — imzalananlar ve listemiz: tek değer
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => Signed(p) ? club.DisplayName : p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 120));
            cols.Add(SquadPage.TextCol(rows, "src", "SOURCE", 84, p => Signed(p) ? "✓ signed" : st.PrePicks.Contains(p.Id) ? "✱ own pick" : "✓ picked", p => Signed(p) ? "attr-high" : "attr-mid", center: true));
            cols.Add(SquadPage.TextCol(rows, "auc", "AUCTION", 100, AuctionState, p => AuctionState(p).StartsWith("now") ? "attr-mid" : AuctionState(p).Contains("leading") ? "attr-high" : "dim", center: true));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: true, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _sort, Fill);
            panel.Add(lv);
            Fill();
            body.Add(panel);

            // Sağ: pick sayfasının özeti (gönderme yok)
            var w = Widget("MY DRAFT LIST", out var wbody, 0f); w.style.width = 300; w.style.flexShrink = 0; w.style.flexGrow = 1; w.style.minHeight = 0;
            wbody.style.flexGrow = 1; wbody.style.minHeight = 0;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0; wbody.Add(scroll); var sb = scroll.contentContainer;
            sb.Add(Line($"Signed: {signedAll.Count}", "muted"));
            sb.Add(Line($"On your list: {wishAll.Count}  (in the auction: {wishAll.Count(p => open.Any(x => x.PlayerId == p.Id))})", "muted"));
            sb.Add(Line($"Total: {signedAll.Count + wishAll.Count} / {c.DraftSignMin}", "hdr-strong"));
            sb.Add(DraftBudgetBar(seat, wishAll.Sum(p => p.Value), wishAll.Sum(p => p.Wage)));
            sb.Add(PositionTiles(signedAll.Concat(wishAll)));
            sb.Add(CoverageBox("POSITION COVERAGE", () => World.PlayersOf(club).Concat(st.Wish.Select(World.GetPlayer).Where(p => p != null)), 320, World, club, club));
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
