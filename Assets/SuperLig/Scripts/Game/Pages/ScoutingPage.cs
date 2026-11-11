using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Scouting: kulübün scout listesi (Club.ScoutedPlayerIds — draft'ta sunulan 250 + ileride scout raporlarıyla keşfedilenler). Sezon boyunca bu oyuncular
    /// draft'taki bilgi derecesiyle (INFO: full / good / fair / vague) görünür; listede olmayan herkes vague (bkz. Knowledge). Kendi kadromuzdakiler burada değil (Squad).
    /// Filtreler: ad arama (liste içinde) ve FILTER penceresi (PlayerFilter: mevki, yaş, durum, bilgi derecesi, değer, maliyet, CA, PA); sütun sıralaması. Draft kapanmadan liste boş.
    /// </summary>
    public sealed class ScoutingPage : Page
    {
        public override string Id => "scouting";
        public override string Title => "Scouting";
        public override string Icon => "⌕";

        private string _search = "";
        private readonly PlayerFilter _filter = new PlayerFilter();   // FILTER penceresi (sayfa yeniden çizilince korunur)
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
            if (all.Count > 0) { var info = new Label($"{all.Count} players reported on"); info.AddToClassList("muted"); head.Add(info); }
            // Sağda scout kadrosu: sayı, seviye (StaffEffects), süren görev / sığa, görevlere harcanan; tıklanınca Staff sayfası
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); head.Add(spacer);
            var bud = new VisualElement(); bud.AddToClassList("row"); bud.style.alignItems = Align.Center; bud.AddToClassList("link"); bud.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage("staff"));
            var bl = new Label("SCOUTS"); bl.AddToClassList("panel-title"); bl.style.marginBottom = 0; bl.style.marginRight = 8; bud.Add(bl);
            int nSc = StaffEffects.Count(World, club, StaffRole.Scout); int cap = StaffEffects.ScoutCapacity(World, club);
            var bv = new Label($"{nSc} scouts"); bv.AddToClassList("budget-big"); bud.Add(bv);
            var bp = new Label($"scouting level {club.ScoutLevel:0.0} / 5  ·  assignments {club.ScoutAssignments.Count}{(cap < int.MaxValue ? $" / {cap}" : "")}" + (club.ScoutingSpent > 0 ? $"  ·  spent {Money.Format(club.ScoutingSpent)}" : "")); bp.AddToClassList("muted"); bp.style.marginLeft = 8; bud.Add(bp);
            head.Add(bud);
            page.Add(head);
            if (all.Count == 0) { page.Add(Placeholder(World.Draft.Active ? "The draft is still in progress — your scouting list is on the Draft page." : "No scouting reports yet.")); return page; }

            // Araç şeridi: arama (liste içinde) · FILTER (ayrı pencere)
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools"); tools.style.flexWrap = Wrap.Wrap;
            var search = new TextField { value = _search, tooltip = "Filter the list by name" }; search.AddToClassList("draft-search");
            tools.Add(new Label("Name") { pickingMode = PickingMode.Ignore }); tools.Add(search);
            page.Add(tools);

            var rows = new List<Player>();
            var keys = PlayerCols.DefaultKeys();
            MultiColumnListView lv = null;
            var note = new Label(); note.AddToClassList("muted"); note.style.marginTop = 4;
            void Fill()
            {
                IEnumerable<Player> q = all.Where(_filter.Match);
                var list = PlayerSearch.Tokens(_search).Sum(t => t.Length) >= 2 ? PlayerSearch.Find(q, _search, 500) : q.OrderByDescending(p => Knowledge.ValueEstimate(World, MyClub, p)).ToList();
                PlayerCols.Apply(list, keys, _sort);
                rows.Clear(); rows.AddRange(list);
                lv?.RefreshItems();
                note.text = $"{rows.Count} of {all.Count} players shown.";
            }
            search.RegisterValueChangedCallback(e => { _search = e.newValue; Fill(); });
            tools.Add(_filter.MakeButton(Fill));   // OK → liste yerinde yenilenir

            var cols = new Columns();
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 210));   // iki satır: ad + yaş / mevki
            cols.Add(PlayerCols.PosMapCol(rows));   // mini mevki haritası
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows);   // VALUE · WAGE P/A · 1Y COST
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 180, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 130));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);   // mevki haritası ve iki satırlı ad için uzun satır (64 px)
            PlayerCols.EnableSorting(lv, rows, keys, _sort, Fill);
            page.Add(lv);
            page.Add(note);
            Fill();
            return page;
        }
    }
}
