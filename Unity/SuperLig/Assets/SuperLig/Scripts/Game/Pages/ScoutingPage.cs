using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Scouting: kulübün scout listesi (Club.ScoutedPlayerIds — draft'ta sunulan 250 + ileride scout raporlarıyla keşfedilenler). Sezon boyunca bu oyuncular
    /// draft'taki bilgi derecesiyle (INFO: full / good / fair / vague) görünür; listede olmayan herkes vague (bkz. Knowledge). Kendi kadromuzdakiler burada değil (Squad).
    /// Filtreler: ad arama (liste içinde), mevki sınıfı, bilgi derecesi; sütun sıralaması. Draft kapanmadan liste boş.
    /// </summary>
    public sealed class ScoutingPage : Page
    {
        public override string Id => "scouting";
        public override string Title => "Scouting";
        public override string Icon => "⌕";

        private string _search = "";
        private int _group = -1;            // -1 hepsi, 0..3 = GK/D/M/F
        private string _info = "";          // "" hepsi, full / good / fair / vague
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            PlayerCols.DraftChanged = null;

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label("SCOUTING — KNOWN PLAYERS"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            // Scout listesi + görevle raporlananlar + tam bilinenler (imza/tam rapor); kendi kadromuz hariç
            var all = club.ScoutedPlayerIds.Concat(club.ScoutReports.Keys).Concat(club.KnownPlayerIds).Distinct().Select(World.GetPlayer).Where(p => p != null && p.ClubId != club.Id).ToList();
            var info = new Label(all.Count == 0
                ? "Your scouts' report arrives with the draft and stays here for the season."
                : $"{all.Count} players your scouts have reported on  ·  INFO shows how well they are known (full / good / fair / vague)  ·  everyone else in the database is vague until your scouts get to them  ·  click a name for details");
            info.AddToClassList("muted"); head.Add(info);
            page.Add(head);
            if (all.Count == 0) { page.Add(Placeholder(World.Draft.Active ? "The draft is still in progress — your scouting list is on the Draft page." : "No scouting reports yet.")); return page; }

            // Araç şeridi: arama (liste içinde) · mevki sınıfı · bilgi derecesi
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools"); tools.style.flexWrap = Wrap.Wrap;
            var search = new TextField { value = _search, tooltip = "Filter the list by name" }; search.AddToClassList("draft-search");
            tools.Add(new Label("Name") { pickingMode = PickingMode.Ignore }); tools.Add(search);
            var sep = new Label("  |  "); sep.AddToClassList("muted"); tools.Add(sep);
            string[] groups = { "GK", "D", "M", "F" };
            tools.Add(Toggle("ALL POS", _group == -1, () => _group = -1));
            for (int g = 0; g < 4; g++) { int gg = g; tools.Add(Toggle(groups[g], _group == g, () => _group = gg)); }
            var sep2 = new Label("  |  "); sep2.AddToClassList("muted"); tools.Add(sep2);
            tools.Add(Toggle("ALL INFO", _info == "", () => _info = ""));
            foreach (var lbl in new[] { "full", "good", "fair", "vague" }) { string l = lbl; tools.Add(Toggle(l.ToUpperInvariant(), _info == l, () => _info = l)); }
            page.Add(tools);

            var rows = new List<Player>();
            var keys = PlayerCols.DefaultKeys();
            MultiColumnListView lv = null;
            var note = new Label(); note.AddToClassList("muted"); note.style.marginTop = 4;
            void Fill()
            {
                IEnumerable<Player> q = all;
                if (_group >= 0) q = q.Where(p => (int)p.Position.Group() == _group);
                if (_info != "") q = q.Where(p => Knowledge.InfoLabel(World, club, p) == _info);
                var list = PlayerSearch.Tokens(_search).Sum(t => t.Length) >= 2 ? PlayerSearch.Find(q, _search, 500) : q.OrderByDescending(p => p.Value).ToList();
                PlayerCols.Apply(list, keys, _sort);
                rows.Clear(); rows.AddRange(list);
                lv?.RefreshItems();
                note.text = $"{rows.Count} of {all.Count} players shown.";
            }
            search.RegisterValueChangedCallback(e => { _search = e.newValue; Fill(); });

            var cols = new Columns();
            cols.Add(PlayerCols.Name(rows, 210));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(SquadPage.TextCol(rows, "val", "VALUE", 76, p => Money.Format(p.Value), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "wage", "WAGE P/A", 88, p => Money.Format(p.Wage), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 180, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 130));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: false);
            PlayerCols.EnableSorting(lv, rows, keys, _sort, Fill);
            page.Add(lv);
            page.Add(note);
            Fill();
            return page;
        }

        private Button Toggle(string text, bool active, Action set)
        {
            var b = new Button(() => { set(); UIShell.Instance.Rebuild(); }) { text = text };
            b.AddToClassList("tool-btn"); b.EnableInClassList("active", active);
            return b;
        }
    }
}
