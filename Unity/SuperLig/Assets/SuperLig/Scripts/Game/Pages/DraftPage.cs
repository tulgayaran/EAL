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
        private int _band = -1;          // -1 hepsi, 0..3 = A..D (yalnızca test modunda)
        private int _group = -1;         // -1 hepsi, 0..3 = GK/D/M/F
        private string _minM = "", _maxM = "";   // serbest fiyat aralığı (€M), boş = sınırsız
        private string _minAge = "", _maxAge = ""; // yaş aralığı, boş = sınırsız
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
            bool dev = Boot.devShowBands;
            string infoText = pre
                ? $"Before your scouts report, search the whole database and add up to {c.DraftPrePicks} players — they stay pinned at the top of the table  ·  transfer budget {Money.Format(club.TransferBudget)} (fees + first-year wages)"
                : round >= 2
                ? $"Your list is open again: {st.Confirmed.Count} confirmed from round 1 (nobody else wanted them — keep or remove them as you like), {club.PlayerIds.Count} already signed at auction  ·  add more from your scouting list (players sold at auction are gone)  ·  list max {c.DraftWishMax}, at least {c.DraftWishMin} in total  ·  when everyone has submitted, contested players go to auction again and the list opens once more — a round with no contested players ends the draft and you sign  ·  transfer budget {Money.Format(club.TransferBudget)}"
                : $"{st.Offered.Count} players offered (scouting budget {st.ScoutPct:0.#}% shapes the mix" + (dev ? $"; TEST: {st.BandCounts[0]} rated {c.DraftBandA}+" : "") +
                  $")  ·  {st.Offered.Count(id => Knowledge.IsPublic(World, World.GetPlayer(id)))} fully known, the rest between good and vague (INFO column) — every manager sees the same  ·  complete the list to {c.DraftWishMin}–{c.DraftWishMax}  ·  transfer budget {Money.Format(club.TransferBudget)} (fees + first-year wages)";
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
            bool dev = Boot.devShowBands;
            var panel = new VisualElement(); panel.style.flexGrow = 1; panel.style.marginRight = 10;

            var rows = new List<Player>();
            var keys = PlayerCols.DefaultKeys();
            var note = new Label(); note.AddToClassList("muted"); note.style.marginTop = 4; note.style.whiteSpace = WhiteSpace.Normal;
            MultiColumnListView lv = null;
            string[] bandNames = { $"{c.DraftBandA}+", $"{c.DraftBandB}–{c.DraftBandA - 1}", $"{c.DraftBandC}–{c.DraftBandB - 1}", $"{c.DraftBandD}–{c.DraftBandC - 1}" };

            // Fiyat aralığı (€M, serbest): boş = sınırsız
            static double ParseM(string t) => double.TryParse((t ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : -1;
            bool InRange(long v) { double lo = ParseM(_minM), hi = ParseM(_maxM); return (lo < 0 || v >= lo * 1e6) && (hi < 0 || v <= hi * 1e6); }
            bool InAge(int age) { double lo = ParseM(_minAge), hi = ParseM(_maxAge); return (lo < 0 || age >= lo) && (hi < 0 || age <= hi); }
            bool Filter(Player p) => p != null && (_band < 0 || Band(p) == _band) && (_group < 0 || (int)p.Position.Group() == _group) && InRange(p.Value) && InAge(p.Age);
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
            if (!(dev && !pre)) _band = -1;
            string[] groups = { "GK", "D", "M", "F" };
            tools.Add(Toggle("ALL POS", _group == -1, () => { _group = -1; }));
            for (int g = 0; g < 4; g++) { int gg = g; tools.Add(Toggle(groups[g], _group == g, () => { _group = gg; })); }
            // Fiyat aralığı (€M): ALL PRICES temizler; yazarken liste yerinde yenilenir
            var sep2 = new Label("  |  "); sep2.AddToClassList("muted"); tools.Add(sep2);
            TextField minF = null, maxF = null;
            Button allPrices = null;
            bool NoRange() => string.IsNullOrWhiteSpace(_minM) && string.IsNullOrWhiteSpace(_maxM);
            allPrices = new Button(() => { _minM = ""; _maxM = ""; minF.SetValueWithoutNotify(""); maxF.SetValueWithoutNotify(""); allPrices.EnableInClassList("active", true); Fill(); }) { text = "ALL PRICES" };
            allPrices.AddToClassList("tool-btn"); allPrices.EnableInClassList("active", NoRange()); tools.Add(allPrices);
            tools.Add(new Label("€M min") { pickingMode = PickingMode.Ignore });
            minF = new TextField { value = _minM }; minF.AddToClassList("draft-search"); minF.AddToClassList("range"); minF.RegisterValueChangedCallback(e => { _minM = e.newValue; allPrices.EnableInClassList("active", NoRange()); Fill(); }); tools.Add(minF);
            tools.Add(new Label("max") { pickingMode = PickingMode.Ignore });
            maxF = new TextField { value = _maxM }; maxF.AddToClassList("draft-search"); maxF.AddToClassList("range"); maxF.RegisterValueChangedCallback(e => { _maxM = e.newValue; allPrices.EnableInClassList("active", NoRange()); Fill(); }); tools.Add(maxF);
            // Yaş aralığı: ALL AGES temizler; yazarken liste yerinde yenilenir
            var sep3 = new Label("  |  "); sep3.AddToClassList("muted"); tools.Add(sep3);
            TextField minA = null, maxA = null;
            Button allAges = null;
            bool NoAge() => string.IsNullOrWhiteSpace(_minAge) && string.IsNullOrWhiteSpace(_maxAge);
            allAges = new Button(() => { _minAge = ""; _maxAge = ""; minA.SetValueWithoutNotify(""); maxA.SetValueWithoutNotify(""); allAges.EnableInClassList("active", true); Fill(); }) { text = "ALL AGES" };
            allAges.AddToClassList("tool-btn"); allAges.EnableInClassList("active", NoAge()); tools.Add(allAges);
            tools.Add(new Label("Age min") { pickingMode = PickingMode.Ignore });
            minA = new TextField { value = _minAge }; minA.AddToClassList("draft-search"); minA.AddToClassList("range"); minA.RegisterValueChangedCallback(e => { _minAge = e.newValue; allAges.EnableInClassList("active", NoAge()); Fill(); }); tools.Add(minA);
            tools.Add(new Label("max") { pickingMode = PickingMode.Ignore });
            maxA = new TextField { value = _maxAge }; maxA.AddToClassList("draft-search"); maxA.AddToClassList("range"); maxA.RegisterValueChangedCallback(e => { _maxAge = e.newValue; allAges.EnableInClassList("active", NoAge()); Fill(); }); tools.Add(maxA);
            toolsOut = tools;   // sayfa üstüne, tam genişlik

            var cols = new Columns();
            cols.Add(PlayerCols.DraftAction(rows));
            cols.Add(PlayerCols.Name(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(SquadPage.TextCol(rows, "val", "VALUE", 76, p => Money.Format(p.Value), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "wage", "WAGE P/A", 88, p => Money.Format(p.Wage), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 120));
            cols.Add(SquadPage.TextCol(rows, "src", "SOURCE", 84, p => st.PrePicks.Contains(p.Id) ? "✱ own pick" : st.InWish(p.Id) ? "✓ picked" : pre ? "search" : "scouts",
                                       p => st.InWish(p.Id) ? "attr-mid" : "dim", center: true));
            cols.Add(PlayerCols.Info(rows));
            if (dev && !pre) cols.Add(SquadPage.TextCol(rows, "band", "BAND (TEST)", 80, p => bandNames[Band(p)], p => "dim", center: true));
            lv = SquadPage.MakeList(rows, cols, openOnClick: false);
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

        private static int Band(Player p)
        {
            var c = GameConfig.Current;
            return p.Ovr >= c.DraftBandA ? 0 : p.Ovr >= c.DraftBandB ? 1 : p.Ovr >= c.DraftBandC ? 2 : 3;
        }

        // ---------- Sağ: özet + gönder (satırlar tabloda) ----------
        private VisualElement SummaryPanel(DraftSeatState st)
        {
            var c = GameConfig.Current; var club = MyClub;
            bool pre = st.Phase == DraftPhase.PrePicks;
            var w = Widget(pre ? "MY OWN PICKS" : "MY DRAFT LIST", out var body, 0f);
            w.style.width = 300; w.style.flexShrink = 0; w.style.flexGrow = 1;   // tablo kadar uzasın
            var wish = st.Wish.Select(World.GetPlayer).ToList();
            long total = wish.Sum(p => p.Value), wages = wish.Sum(p => p.Wage);
            int gk = wish.Count(p => p.IsGoalkeeper);
            bool over = total + wages > club.TransferBudget;

            if (pre)
            {
                body.Add(Line($"Own picks: {st.PrePicks.Count} / {c.DraftPrePicks}", "hdr-strong"));
                body.Add(Line("You may submit fewer, or none. Picks are the top rows of the table.", "muted"));
                body.Add(Line($"Final list will be {c.DraftWishMin}–{c.DraftWishMax} players, at least {c.DraftMinGoalkeepers} goalkeepers.", "muted"));
            }
            else if (World.Draft.ListRound >= 2)
            {
                body.Add(Line($"On the list: {wish.Count}   (max {c.DraftWishMax})   ·   with squad: {wish.Count + club.PlayerIds.Count}/{c.DraftWishMin}", "hdr-strong"));
                body.Add(Line($"Confirmed from round 1: {st.Confirmed.Count}   ·   new this round: {wish.Count - st.Confirmed.Count}   ·   Goalkeepers: {gk}/{c.DraftMinGoalkeepers}", "muted"));
            }
            else
            {
                body.Add(Line($"Players: {wish.Count}/{c.DraftWishMin}   (max {c.DraftWishMax})", "hdr-strong"));
                body.Add(Line($"Own picks: {st.PrePicks.Count}   ·   Goalkeepers: {gk}/{c.DraftMinGoalkeepers}", "muted"));
            }
            body.Add(BudgetBar(total, wages, club.TransferBudget));
            if (over) { var warn = Line(GameConfig.Current.DraftDirectSigning ? "Over budget is allowed — after the auction you choose whom to sign within your budget (at least 20 in the squad)." : "Over budget is allowed — but you cannot sign everyone; targets you cannot afford are dropped at resolution.", "muted"); warn.style.whiteSpace = WhiteSpace.Normal; body.Add(warn); }
            body.Add(PositionTiles(wish));

            var problems = Session.DraftProblems(Boot.LocalSeat);
            string problem = problems.Count > 0 ? problems[0] : null;
            if (Boot.devShowBands && !pre)   // TEST: OVR bant filtresi (oyuncuya gösterilmez; sürüm öncesi kapatılacak) — araç şeridine sığmadığı için burada
            {
                body.Add(Line("TEST — OVR band filter", "tiny-title"));
                string[] bandNames = { $"{c.DraftBandA}+", $"{c.DraftBandB}–{c.DraftBandA - 1}", $"{c.DraftBandC}–{c.DraftBandB - 1}", $"{c.DraftBandD}–{c.DraftBandC - 1}" };
                var bandRow = new VisualElement(); bandRow.AddToClassList("row"); bandRow.AddToClassList("tools"); bandRow.style.flexWrap = Wrap.Wrap;
                bandRow.Add(Toggle("ALL", _band == -1, () => { _band = -1; }));
                for (int b = 0; b < 4; b++) { int bb = b; bandRow.Add(Toggle(bandNames[b], _band == b, () => { _band = bb; })); }
                body.Add(bandRow);
            }
            if (st.Submitted)
            {
                var ok = Line("✓ LIST SUBMITTED — waiting for the other managers. Press CONTINUE.", "hdr-strong"); ok.style.color = AttrHigh; ok.style.marginTop = 10; ok.style.whiteSpace = WhiteSpace.Normal; body.Add(ok);
            }
            else
            {
                if (problems.Count == 0)
                {
                    var msg = Line(pre ? "Submit your picks to receive your scouting list." : "Ready to submit.", "muted"); msg.style.marginTop = 10; msg.style.whiteSpace = WhiteSpace.Normal; body.Add(msg);
                }
                else
                {
                    bool first = true;
                    foreach (var pr in problems) { var msg = Line(pr, "muted"); msg.style.marginTop = first ? 10 : 2; msg.style.whiteSpace = WhiteSpace.Normal; msg.style.color = AttrLow; body.Add(msg); first = false; }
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
                body.Add(submit);
            }
            return w;
        }
    }
}
