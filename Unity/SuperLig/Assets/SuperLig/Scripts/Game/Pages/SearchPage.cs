using System;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Oyuncu arama (üst şeritteki kutudan, Enter): tüm havuzda ada göre. Draft 1. adımında satırlarda + ADD (ön seçim); 2. adımda yalnızca scout listesindekiler eklenebilir.
    /// Scout listesinde olmayan oyuncular kısmen tanınır: CA aralık, nitelikler aralık (oyuncu sayfası). Sonuç en çok 300, değere göre sıralı.
    /// </summary>
    public sealed class SearchPage : Page
    {
        private readonly string _query;
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();
        public SearchPage(string query) { _query = (query ?? "").Trim(); }

        public override string Id => "search";
        public override string Title => "Search";
        public override string Icon => "⌕";

        public override VisualElement Build(string tab)
        {
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            PlayerCols.DraftChanged = null;   // bu sayfada ekleme → tüm sayfa yeniden çizilir
            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn"); head.Add(back);
            var title = new Label($"SEARCH — \"{_query}\""); title.AddToClassList("page-title"); title.style.marginBottom = 0; head.Add(title);
            page.Add(head);

            if (_query.Length < 2) { page.Add(Placeholder("Type at least 2 letters in the search box and press Enter.")); return page; }
            var rows = PlayerSearch.Find(World.Players, _query, 300);   // aksan/büyük-küçük duyarsız, parçalı ("kyl mba"), isabet → değer sırası
            var keys = PlayerCols.DefaultKeys();
            PlayerCols.Apply(rows, keys, _sort);
            bool draft = World.Draft.Active && !World.Draft.Resolved;

            var cols = new Columns();
            if (draft) cols.Add(PlayerCols.DraftAction(rows));
            cols.Add(PlayerCols.Name(rows, 210));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(SquadPage.TextCol(rows, "val", "VALUE", 76, p => Money.Format(p.Value), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "wage", "WAGE P/A", 88, p => Money.Format(p.Wage), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 180, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", p => "dim"));
            cols.Add(SquadPage.TextCol(rows, "nat", "NAT", 120, p => p.Nation, p => "dim"));
            cols.Add(PlayerCols.Info(rows));
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false);
            PlayerCols.EnableSorting(lv, rows, keys, _sort);
            page.Add(lv);
            var st = World.Draft.Seats[GameBootstrap.Instance.LocalSeat];
            string draftNote = !draft || st == null || st.Submitted ? "" : st.Phase == DraftPhase.PrePicks
                ? $"  Draft step 1: + ADD uses one of your {GameConfig.Current.DraftPrePicks} own picks ({st.PrePicks.Count} used)."
                : "  Draft step 2: only players on your scouting list can be added.";
            var note = new Label($"{rows.Count} players (accents and case ignored; several words match anywhere in the name). INFO partial = not on your scouting list: CA and attributes appear as ranges (white = uncertain)." + draftNote);
            note.AddToClassList("muted"); note.style.marginTop = 4; page.Add(note);
            return page;
        }
    }
}
