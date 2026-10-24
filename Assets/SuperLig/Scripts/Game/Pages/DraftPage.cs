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
        private int _group = -1;         // -1 hepsi, 0..3 = GK/D/M/F
        private readonly PlayerCols.NumRange _price = new PlayerCols.NumRange();   // bonservis aralığı (€M), boş = sınırsız
        private readonly PlayerCols.NumRange _age = new PlayerCols.NumRange();     // yaş aralığı
        private readonly PlayerCols.NumRange _cost = new PlayerCols.NumRange();    // 1 yıllık toplam maliyet aralığı (€M): bonservis + yıllık maaş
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
            var title = new Label(pre ? "DRAFT — STEP 1: YOUR OWN PICKS" : round >= 2 ? $"DRAFT — ROUND {round}: ADD MORE FROM YOUR SCOUTING LIST" : "DRAFT — STEP 2: SCOUTING LIST"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            string infoText = $"Transfer budget {Money.Format(club.TransferBudget)}  (fees + first-year wages)";   // uzun açıklama yok (karar): yalnızca bütçe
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

            // Mevki · bonservis (€M) · yaş · 1 yıllık maliyet (€M) — boş kutu = sınırsız
            bool Filter(Player p) => p != null && (_group < 0 || (int)p.Position.Group() == _group) && _price.Has(p.Value, 1e6) && _age.Has(p.Age) && _cost.Has(PlayerCols.Cost1Y(p), 1e6);
            void Fill()   // arama kutusu yeniden çizilmeden liste yerinde yenilenir (odak kaybolmasın)
            {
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
                    if (PlayerSearch.Tokens(_search).Sum(t => t.Length) >= 2) { picked = PlayerSearch.Find(picked, _search, 500); rest = PlayerSearch.Find(rest, _search, 500); }
                }
                PlayerCols.Apply(picked, keys, _sort);
                PlayerCols.Apply(rest, keys, _sort);
                rows.Clear(); rows.AddRange(picked); rows.AddRange(rest);
                lv?.RefreshItems();
                string knowledge = pre ? $"  Every manager sees the same information: well-known players in full, the rest as ranges — from narrow (good) to wide (vague: up to CA ±{Knowledge.CaWidth(World, MyClub):0.#}★, attributes ±{Knowledge.AttrWidth(World, MyClub)}) — until you sign them; buying unseen is your risk. Your scouting budget sharpens the ranges once the season starts." : "";
                note.text = pre
                    ? (PlayerSearch.Tokens(_search).Sum(t => t.Length) < 2 ? $"{picked.Count} picked (top rows). Type at least 2 letters to search the whole database." : $"{picked.Count} picked (top rows) + {rest.Count} search results.") + knowledge
                    : World.Draft.ListRound >= 2
                    ? $"{picked.Count} on your list (top rows; {st.Confirmed.Count} confirmed from round 1) + {rest.Count} still available from your scouts. Click a column header to sort, a name for details."
                    : $"{picked.Count} on your list (top rows) + {rest.Count} more offered by your scouts. Click a column header to sort, a name for details.";
            }

            // Araçlar: 1. adımda tüm havuzda arama; 2. adımda ve sonraki turlarda yalnızca scout listesi içinde ad araması (karar 2026-09-21)
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools"); tools.style.flexWrap = Wrap.Wrap;
            {
                var search = new TextField { value = _search, tooltip = pre ? "Search the whole database (at least 2 letters)" : "Filter your scouting list by name" }; search.AddToClassList("draft-search");
                search.RegisterValueChangedCallback(e => { _search = e.newValue; Fill(); });
                tools.Add(new Label(pre ? "Search all players" : "Name") { pickingMode = PickingMode.Ignore });
                tools.Add(search);
                var sep0 = new Label("  |  "); sep0.AddToClassList("muted"); tools.Add(sep0);
            }
            string[] groups = { "GK", "D", "M", "F" };
            tools.Add(Toggle("ALL POS", _group == -1, () => { _group = -1; }));
            for (int g = 0; g < 4; g++) { int gg = g; tools.Add(Toggle(groups[g], _group == g, () => { _group = gg; })); }
            // Aralık filtreleri: ALL … temizler; yazarken liste yerinde yenilenir (sayfa yeniden çizilmez, odak kaybolmaz)
            PlayerCols.RangeTools(tools, "ALL PRICES", "€M min", _price, Fill);
            PlayerCols.RangeTools(tools, "ALL AGES", "Age min", _age, Fill);
            PlayerCols.RangeTools(tools, "ALL COSTS", "1Y €M min", _cost, Fill);   // bonservis + yıllık maaş
            toolsOut = tools;   // sayfa üstüne, tam genişlik; sığmazsa alt satıra sarar

            var cols = new Columns();
            cols.Add(PlayerCols.DraftAction(rows));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 200));   // Scouting ile aynı satır: iki satırlı ad + mini mevki haritası
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows);   // VALUE · WAGE P/A · 1Y COST
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 120));
            cols.Add(SquadPage.TextCol(rows, "src", "SOURCE", 84, p => st.PrePicks.Contains(p.Id) ? "✱ own pick" : st.InWish(p.Id) ? "✓ picked" : pre ? "search" : "scouts",
                                       p => st.InWish(p.Id) ? "attr-mid" : "dim", center: true));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _sort, Fill);
            panel.Add(lv);
            panel.Add(note);
            Fill();
            fill = Fill;
            return panel;
        }

        private Button Toggle(string text, bool active, Action set)
        {
            var b = new Button(() => { set(); UIShell.Instance.Rebuild(); }) { text = text };
            b.AddToClassList("tool-btn"); b.EnableInClassList("active", active);
            return b;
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
            long total = wish.Sum(p => p.Value), wages = wish.Sum(p => p.Wage);
            int gk = wish.Count(p => p.IsGoalkeeper);
            bool over = total + wages > club.TransferBudget;

            if (pre)
            {
                body.Add(Line($"Own picks: {st.PrePicks.Count} / {c.DraftPrePicks}", "hdr-strong"));
                var note = Line($"Fewer or none is fine. Own picks must fit your transfer budget: when every manager has submitted, picks nobody else wanted are signed at once at market value; contested ones go to auction. Final list {c.DraftWishMin}–{c.DraftWishMax} players, {c.DraftMinGoalkeepers}+ goalkeepers.", "muted"); note.style.whiteSpace = WhiteSpace.Normal; body.Add(note);
            }
            else if (World.Draft.ListRound >= 2)
            {
                body.Add(Line($"On the list: {wish.Count}   (max {c.DraftWishMax})   ·   with squad: {wish.Count + club.PlayerIds.Count}/{c.DraftWishMin}", "hdr-strong"));
                body.Add(Line($"Confirmed from round 1: {st.Confirmed.Count}   ·   new this round: {wish.Count - st.Confirmed.Count}   ·   Goalkeepers: {gk}/{c.DraftMinGoalkeepers}", "muted"));
            }
            else
            {
                int ownSigned = World.Draft.Transfers.Count(t => t.Seat == Boot.LocalSeat && !t.Auction);   // 1. turda açık artırma yokken tek imza yolu ön seçim çözümüdür
                body.Add(Line($"Players: {wish.Count}/{c.DraftWishMin}   (max {c.DraftWishMax})" + (club.PlayerIds.Count > 0 ? $"   ·   with squad: {wish.Count + club.PlayerIds.Count}" : ""), "hdr-strong"));
                body.Add(Line($"Own picks on the list: {st.PrePicks.Count}" + (ownSigned > 0 ? $"   ·   signed from own picks: {ownSigned}" : "") + $"   ·   Goalkeepers: {gk}/{c.DraftMinGoalkeepers}", "muted"));
                if (!Session.AllPicksSubmitted && st.PrePicks.Count > 0) { var wait = Line("Own picks are resolved when every manager has submitted their picks: uncontested ones are signed at once.", "muted"); wait.style.whiteSpace = WhiteSpace.Normal; body.Add(wait); }
            }
            body.Add(BudgetBar(total, wages, club.TransferBudget));
            if (over && !pre) { var warn = Line(GameConfig.Current.DraftDirectSigning ? "Over budget is allowed — after the auction you choose whom to sign within your budget (at least 20 in the squad)." : "Over budget is allowed — but you cannot sign everyone; targets you cannot afford are dropped at resolution.", "muted"); warn.style.whiteSpace = WhiteSpace.Normal; body.Add(warn); }
            body.Add(PositionTiles(wish));
            body.Add(Line("POSITION COVERAGE", "tiny-title"));   // listedeki oyuncularla mevki planı (sayı rozeti: oynayabilen; altında yıldız ortalaması)
            body.Add(CoveragePlan(wish, 320, World, club));   // tanınmayanların yıldızı aralık

            var problems = Session.DraftProblems(Boot.LocalSeat);
            string problem = problems.Count > 0 ? problems[0] : null;
            if (st.Submitted)
            {
                var ok = Line("✓ LIST SUBMITTED — waiting for the other managers. Press CONTINUE.", "hdr-strong"); ok.style.color = AttrHigh; ok.style.marginTop = 10; ok.style.whiteSpace = WhiteSpace.Normal; foot.Add(ok);
            }
            else
            {
                if (problems.Count > 0)
                {
                    bool first = true;
                    foreach (var pr in problems) { var msg = Line(pr, "muted"); msg.style.marginTop = first ? 8 : 2; msg.style.whiteSpace = WhiteSpace.Normal; msg.style.color = AttrLow; foot.Add(msg); first = false; }
                }
                var submit = new Button(() =>
                {
                    var r = Boot.Send(pre ? (Command)new DraftPicksSubmitCommand() : new DraftSubmitCommand());
                    if (!r.Ok) UIShell.Instance.Toast(r.Message);
                    else if (pre) UIShell.Instance.Toast("Your scouting list is ready");
                    _search = "";
                    if (r.Ok && !pre) UIShell.Instance.AfterListSubmitted();   // son liste geldiyse evre ilerledi: sıradaki koltuğa devir perdesi (açık artırma atlanınca 1. menajer)
                    else { UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic(); }
                }) { text = pre ? "SUBMIT PICKS  ▶" : World.Draft.ListRound >= 2 ? $"SUBMIT ROUND {World.Draft.ListRound}  ▶" : "SUBMIT MY LIST  ▶" };
                submit.AddToClassList("setup-btn"); submit.style.marginTop = 8; submit.SetEnabled(problem == null);
                foot.Add(submit);
            }
            return w;
        }
    }
}
