using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Kuruluş draft'ı (oyun başı): solda scout'ların sunduğu liste (bant/mevki filtresi, arama; "SEARCH ALL" ile liste dışı arama → wildcard),
    /// sağda istek listesi (sayı, liste dışı sayısı, kaleci, toplam değer / ana takım bütçesi) ve SUBMIT. Gönderilince salt okunur.
    /// Kurallar GameConfig'te (DraftWishMin/Max, DraftWildcards, DraftMinGoalkeepers); doğrulama GameSession.DraftProblem.
    /// </summary>
    public sealed class DraftPage : Page
    {
        public override string Id => "draft";
        public override string Title => "Draft";
        public override string Icon => "★";

        private string _search = "";
        private int _band = -1;          // -1 hepsi, 0..3 = A..D
        private int _group = -1;         // -1 hepsi, 0..3 = GK/D/M/F
        private bool _searchAll;         // liste dışı arama (wildcard)
        private bool _onlyWish;
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();   // varsayılan: bant A→D, bant içinde değere göre

        public override VisualElement Build(string tab)
        {
            var c = GameConfig.Current;
            var st = World.Draft.Seats[Boot.LocalSeat];
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            if (st == null || !World.Draft.Active) { page.Add(Placeholder("The draft is not open.")); return page; }
            var club = MyClub;

            // Başlık
            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label("DRAFT — SCOUTING LIST"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            bool dev = Boot.devShowBands;
            var info = new Label($"{st.Offered.Count} players offered (scouting budget {st.ScoutPct:0.#}%" + (dev ? $"; TEST: {st.BandCounts[0]} rated {c.DraftBandA}+" : "") + $")  ·  pick {c.DraftWishMin}–{c.DraftWishMax}, up to {c.DraftWildcards} from outside the list  ·  main-team budget {Money.Format(club.Budget.MainTeam)}");
            info.AddToClassList("muted"); head.Add(info);
            page.Add(head);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            body.Add(ListPanel(st));
            body.Add(WishPanel(st));
            page.Add(body);
            return page;
        }

        // ---------- Sol: sunulan liste ----------
        private VisualElement ListPanel(DraftSeatState st)
        {
            var c = GameConfig.Current;
            var panel = new VisualElement(); panel.style.flexGrow = 1; panel.style.marginRight = 10;

            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools");
            var search = new TextField { value = _search }; search.AddToClassList("draft-search");
            search.RegisterValueChangedCallback(e => { _search = e.newValue; UIShell.Instance.Rebuild(); });
            tools.Add(new Label("Search") { pickingMode = PickingMode.Ignore });
            tools.Add(search);
            var all = new Button(() => { _searchAll = !_searchAll; _onlyWish = false; UIShell.Instance.Rebuild(); }) { text = _searchAll ? "◉ ALL PLAYERS (wildcard)" : "○ ALL PLAYERS (wildcard)" };
            all.AddToClassList("tool-btn"); all.EnableInClassList("active", _searchAll); all.tooltip = "Search outside your scouting list; such players count as wildcards";
            tools.Add(all);
            var wishOnly = new Button(() => { _onlyWish = !_onlyWish; _searchAll = false; UIShell.Instance.Rebuild(); }) { text = _onlyWish ? "◉ MY LIST" : "○ MY LIST" };
            wishOnly.AddToClassList("tool-btn"); wishOnly.EnableInClassList("active", _onlyWish);
            tools.Add(wishOnly);
            panel.Add(tools);

            var filters = new VisualElement(); filters.AddToClassList("row"); filters.AddToClassList("tools");
            string[] bandNames = { $"{c.DraftBandA}+", $"{c.DraftBandB}–{c.DraftBandA - 1}", $"{c.DraftBandC}–{c.DraftBandB - 1}", $"{c.DraftBandD}–{c.DraftBandC - 1}" };
            bool dev = Boot.devShowBands;   // OVR bantları yalnızca test modunda görünür (OVR oyuncuya gizli)
            if (dev)
            {
                filters.Add(Toggle("ALL", _band == -1, () => { _band = -1; }));
                for (int b = 0; b < 4; b++) { int bb = b; filters.Add(Toggle(bandNames[b], _band == b, () => { _band = bb; })); }
                var sep = new Label("  |  "); sep.AddToClassList("muted"); filters.Add(sep);
            }
            else _band = -1;
            string[] groups = { "GK", "D", "M", "F" };
            filters.Add(Toggle("ALL POS", _group == -1, () => { _group = -1; }));
            for (int g = 0; g < 4; g++) { int gg = g; filters.Add(Toggle(groups[g], _group == g, () => { _group = gg; })); }
            panel.Add(filters);

            // Satırlar
            IEnumerable<Player> source;
            if (_onlyWish) source = st.Wish.Select(World.GetPlayer);
            else if (_searchAll)
                source = _search.Trim().Length >= 3
                    ? World.Players.Where(p => !(p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman)).OrderByDescending(p => p.Value)
                    : Enumerable.Empty<Player>();
            else source = st.Offered.Select(World.GetPlayer);
            string q = _search.Trim();
            var rows = source.Where(p => p != null)
                .Where(p => q.Length == 0 || p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                .Where(p => _band < 0 || Band(p) == _band)
                .Where(p => _group < 0 || (int)p.Position.Group() == _group)
                .Take(400).ToList();
            var keys = PlayerCols.DefaultKeys();
            PlayerCols.Apply(rows, keys, _sort);

            var cols = new Columns();
            cols.Add(PlayerCols.DraftAction(rows));
            cols.Add(PlayerCols.Name(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(SquadPage.TextCol(rows, "val", "VALUE", 76, p => Money.Format(p.Value), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", p => "dim"));
            cols.Add(SquadPage.TextCol(rows, "src", "SOURCE", 64, p => st.IsOffered(p.Id) ? "list" : "✱ outside", p => st.IsOffered(p.Id) ? "dim" : "attr-mid", center: true));
            if (dev) cols.Add(SquadPage.TextCol(rows, "band", "BAND (TEST)", 80, p => bandNames[Band(p)], p => "dim", center: true));
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false);
            PlayerCols.EnableSorting(lv, rows, keys, _sort);
            panel.Add(lv);
            var note = new Label(_searchAll && q.Length < 3 ? "Type at least 3 letters to search all players (✱ = outside your list, uses a wildcard slot)." : $"{rows.Count} players shown. Click a column header to sort, a name for details." + (_searchAll ? "  Players outside your list are only partially known: CA and attributes show as ranges." : ""));
            note.AddToClassList("muted"); note.style.marginTop = 4; panel.Add(note);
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

        // ---------- Sağ: istek listesi ----------
        private VisualElement WishPanel(DraftSeatState st)
        {
            var c = GameConfig.Current; var club = MyClub;
            var w = Widget("MY DRAFT LIST", out var body, 0f);
            w.style.width = 340; w.style.flexShrink = 0;
            var wish = st.Wish.Select(World.GetPlayer).ToList();
            long total = wish.Sum(p => p.Value);
            int gk = wish.Count(p => p.IsGoalkeeper);
            bool over = total > club.Budget.MainTeam;

            body.Add(Line($"Players: {wish.Count} / {c.DraftWishMax}   (min {c.DraftWishMin})", "hdr-strong"));
            body.Add(Line($"From outside the list: {st.Wildcards.Count} / {c.DraftWildcards}   ·   Goalkeepers: {gk} (min {c.DraftMinGoalkeepers})", "muted"));
            var tot = Line($"Total value: {Money.Format(total)}  of  {Money.Format(club.Budget.MainTeam)}", "hdr-strong");
            tot.style.color = over ? AttrLow : AttrHigh; body.Add(tot);
            body.Add(Line($"By position: GK {gk} · D {wish.Count(p => p.Position.Group() == PositionGroup.Defender)} · M {wish.Count(p => p.Position.Group() == PositionGroup.Midfielder)} · F {wish.Count(p => p.Position.Group() == PositionGroup.Forward)}", "muted"));

            var list = new ScrollView(ScrollViewMode.Vertical); list.style.flexGrow = 1; list.style.marginTop = 6; list.style.maxHeight = 520;
            foreach (var p in wish.OrderBy(p => p.Position).ThenByDescending(p => p.Value))
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("wish-row");
                var n = new Label(p.Name); n.AddToClassList("wish-name"); n.AddToClassList("link"); n.RegisterCallback<ClickEvent>(_ => OpenPlayer(p)); row.Add(n);
                var pos = new Label(p.Position.ToString()); pos.AddToClassList("wish-pos"); pos.AddToClassList(PosClass(p.Position)); row.Add(pos);
                var v = new Label(Money.Format(p.Value) + (st.Wildcards.Contains(p.Id) ? " ✱" : "")); v.AddToClassList("wish-val"); row.Add(v);
                if (!st.Submitted)
                {
                    var x = new Button(() => { Boot.Send(new DraftToggleCommand { PlayerId = p.Id }); UIShell.Instance.Rebuild(); }) { text = "✕" };
                    x.AddToClassList("wish-x"); row.Add(x);
                }
                list.Add(row);
            }
            body.Add(list);

            string problem = Session.DraftProblem(Boot.LocalSeat);
            if (st.Submitted)
            {
                var ok = Line("✓ LIST SUBMITTED — waiting for the other managers. Press CONTINUE.", "hdr-strong"); ok.style.color = AttrHigh; ok.style.marginTop = 8; body.Add(ok);
            }
            else
            {
                var msg = Line(problem ?? "Ready to submit.", "muted"); msg.style.marginTop = 8; msg.style.whiteSpace = WhiteSpace.Normal;
                if (problem != null) msg.style.color = AttrLow;
                body.Add(msg);
                var submit = new Button(() =>
                {
                    var r = Boot.Send(new DraftSubmitCommand());
                    if (!r.Ok) UIShell.Instance.Toast(r.Message);
                    UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic();
                }) { text = "SUBMIT MY LIST  ▶" };
                submit.AddToClassList("setup-btn"); submit.style.marginTop = 8; submit.SetEnabled(problem == null);
                body.Add(submit);
            }
            return w;
        }
    }
}
