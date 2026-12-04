using System;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Oyuncu ve takım arama (üst şeritteki kutudan, Enter): önce adı eşleşen kulüpler (en çok 12; rozet, ülke · lig, Best XI — tıklanınca kulüp sayfası), altında tüm havuzda ada göre oyuncular.
    /// Draft 1. adımında satırlarda + ADD (ön seçim); 2. adımda yalnızca scout listesindekiler eklenebilir.
    /// Scout listesinde olmayan oyuncular kısmen tanınır: CA aralık, nitelikler aralık (oyuncu sayfası). Sonuç en çok 300, değere göre sıralı.
    /// </summary>
    public sealed class SearchPage : Page
    {
        private readonly string _query;
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();
        private readonly PlayerFilter _filter = new PlayerFilter();   // FILTER penceresi (sonuçlar süzülür; sayfa yeniden çizilir)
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
            var sp = new VisualElement(); sp.AddToClassList("grow"); head.Add(sp);
            head.Add(_filter.MakeButton(() => UIShell.Instance.Rebuild()));
            page.Add(head);

            if (_query.Length < 2) { page.Add(Placeholder("Type at least 2 letters in the search box and press Enter.")); return page; }
            // Takımlar: parçaların hepsi kulübün (kısa) adında geçen kulüpler — isabet (kelime başı), sonra Best XI sırası; en çok 12
            var tokens = PlayerSearch.Tokens(_query);
            var clubs = World.Clubs.Where(c => tokens.Length > 0 && (ClubMatch(c.Name, tokens) || ClubMatch(c.DisplayName, tokens) || ClubMatch(c.ShortName, tokens)))   // ekrandaki kısa adla da bulunur ("Wolves")
                .Select(c => (c, score: ClubScore(c, tokens), best: c.Best11(World)))
                .OrderByDescending(x => x.score).ThenByDescending(x => x.best).Take(12).ToList();
            if (clubs.Count > 0)
            {
                var tl = new Label("TEAMS"); tl.AddToClassList("widget-title"); tl.style.marginBottom = 4; page.Add(tl);
                var box = new VisualElement(); box.style.marginBottom = 12;
                foreach (var (c, _, best) in clubs)
                {
                    var club = c;
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fr-row"); row.style.alignItems = Align.Center;
                    var badge = ClubLogos.Badge(club, 26, 8); badge.style.marginRight = 8; row.Add(badge);
                    var name = new Label(club.DisplayName); name.AddToClassList("fr-name"); row.Add(name);
                    var where = new Label($"{club.Country} · {club.LeagueName}"); where.AddToClassList("fr-where"); row.Add(where);
                    // güç yalnız sözle, kendi kadromuza göre (Friendlies.Strength: Much stronger … Much weaker; hazırlık maçı listesindeki etiket) — Best XI rakamı gizlidir, yazılmaz; kendi kulübümde boş
                    var mine = MyClub; string strText = ""; int strLvl = 0;
                    if (mine != null && club.Id != mine.Id && best > 0) (strText, strLvl) = SuperLig.Core.Sim.Friendlies.Strength(World, mine, club);
                    var str = new Label(strText); str.AddToClassList("fr-str"); str.style.color = strLvl > 0 ? AttrHigh : strLvl == 0 ? AttrMid : AttrLow; str.tooltip = club.IsHuman ? $"Managed by {club.ManagerName}" : ""; row.Add(str);
                    row.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(club));
                    box.Add(row);
                }
                page.Add(box);
                var pl = new Label("PLAYERS"); pl.AddToClassList("widget-title"); pl.style.marginBottom = 4; page.Add(pl);
            }
            var rows = _filter.Apply(PlayerSearch.Find(World.Players, _query, 300));   // aksan/büyük-küçük duyarsız, parçalı ("kyl mba"), isabet → değer sırası; FILTER penceresi süzer
            var keys = PlayerCols.DefaultKeys();
            PlayerCols.Apply(rows, keys, _sort);
            bool draft = World.Draft.Active && !World.Draft.Resolved;

            var cols = new Columns();
            if (draft) cols.Add(PlayerCols.DraftAction(rows));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 210));   // Scouting ile aynı satır
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.AgeCol(rows, 44));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows);   // VALUE · WAGE P/A · 1Y COST
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 180, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 130));
            cols.Add(PlayerCols.Info(rows));
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _sort);
            page.Add(lv);
            var st = World.Draft.Seats[GameBootstrap.Instance.LocalSeat];
            string draftNote = !draft || st == null || st.Submitted ? "" : st.Phase == DraftPhase.PrePicks
                ? $"  Draft step 1: + ADD uses one of your {GameConfig.Current.DraftPrePicks} own picks ({st.PrePicks.Count} used)."
                : "";
            var note = new Label($"{(clubs.Count > 0 ? clubs.Count + (clubs.Count == 1 ? " team, " : " teams, ") : "")}{rows.Count} players (accents and case ignored; several words match anywhere in the name). INFO partial = not on your scouting list: CA and attributes appear as ranges (white = uncertain)." + draftNote);
            note.AddToClassList("muted"); note.style.marginTop = 4; page.Add(note);
            return page;
        }

        private static bool ClubMatch(string name, string[] tokens)
        {
            if (string.IsNullOrEmpty(name)) return false;
            var n = PlayerSearch.Normalize(name);
            foreach (var t in tokens) if (n.IndexOf(t, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        /// <summary>Kulüp isabeti: parça adın bir kelimesine eşitse 3, kelime başındaysa 2, içinde geçiyorsa 1 (kısa ad da sayılır); ligdeki kulüp +1.</summary>
        private static int ClubScore(Club c, string[] tokens)
        {
            var words = (PlayerSearch.Normalize(c.Name) + " " + PlayerSearch.Normalize(c.DisplayName) + " " + PlayerSearch.Normalize(c.ShortName ?? "")).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int score = c.InSuperLig ? 1 : 0;
            foreach (var t in tokens)
            {
                int best = 1;
                foreach (var w in words) { if (w == t) { best = 3; break; } if (w.StartsWith(t, StringComparison.Ordinal)) best = Math.Max(best, 2); }
                score += best;
            }
            return score;
        }
    }
}
