using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Scouting: iki sekme. Başlık şeridi (scout kadrosu) iki sekmede de aynıdır.
    /// • Player Database (<see cref="DatabaseTab"/>) — havuzdaki BÜTÜN oyuncular tek listede: sezonda kendi kadromuz dışındaki herkes; draft sürerken draft'ın bütün oyuncuları (Draft sayfasının
    ///   tablosuyla aynı veritabanı, herkese aynı; + ADD / − REMOVE ile istek listesine alınır). Üstte "Scouted players only" kutusu (karar: ayrı Known Players sekmesi yok; işaretsiz açılır): işaretliyken yalnız
    ///   hakkında bilgi olan oyuncular — INFO'su NONE olmayanlar (Knowledge.Unscouted değil): draft'ta bilinen 218 oyuncu; sezonda kulübün scout listesi, scout raporlarıyla ve görevlerle öğrenilenler,
    ///   tam bilinenler. Ad araması, FILTER penceresi (PlayerFilter: mevki, yaş, durum, bilgi derecesi, değer, maliyet, CA, PA) ve sütun sıralaması.
    /// • Shortlist — kısa liste (Club.ShortlistIds: oyuncu sayfasındaki ADD TO SHORTLIST ya da oyuncu adının sağ tık menüsüyle eklenir; ✕ ile çıkarılır, FILTER penceresi ayrı).
    /// </summary>
    public sealed class ScoutingPage : Page
    {
        public override string Id => "scouting";
        public override string Title => "Scouting";
        public override string Icon => "⌕";
        private const string ShortlistTabName = "Shortlist", DatabaseTabName = "Player Database";
        public override IReadOnlyList<string> Tabs => new[] { DatabaseTabName, ShortlistTabName };

        private readonly PlayerFilter _slFilter = new PlayerFilter();   // kısa listenin FILTER penceresi
        private string _dbSearch = "";                                    // Player Database: ad araması, FILTER ve sıralama (sekmenin kendi durumu)
        private readonly PlayerFilter _dbFilter = new PlayerFilter();
        private readonly PlayerCols.SortState _dbSort = new PlayerCols.SortState();
        private readonly PlayerCols.Pager _dbPager = new PlayerCols.Pager();   // araç şeridindeki oyuncu sayısı ve listenin seçili grubu (1–10,000 · 10,001–20,000 · …)
        /// <summary>"Scouted players only" kutusu: işaretsiz açılır (karar: Player Database kendi kadromuz dışındaki herkesi gösterir); menajerin seçimi sayfa yeniden çizilince korunur.</summary>
        private bool _dbScoutedOnly;
        private const long SearchDelayMs = 200;   // Player Database araması: son tuştan sonra bekleme (ms) — on binlerce oyuncu her harfte yeniden süzülmesin (yalnız arayüz)

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            PlayerCols.DraftChanged = null;

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            bool shortlist = tab == ShortlistTabName;   // öteki her sekme adı: Player Database
            var title = new Label(shortlist ? "SCOUTING — SHORTLIST" : "SCOUTING — PLAYER DATABASE"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            // Sağda scout kadrosu: sayı, seviye (StaffEffects), süren görev / sığa, görevlere harcanan; tıklanınca Staff sayfası
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); head.Add(spacer);
            var bud = new VisualElement(); bud.AddToClassList("row"); bud.style.alignItems = Align.Center; bud.AddToClassList("link"); bud.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage("staff"));
            var bl = new Label("SCOUTS"); bl.AddToClassList("panel-title"); bl.style.marginBottom = 0; bl.style.marginRight = 8; bud.Add(bl);
            int nSc = StaffEffects.Count(World, club, StaffRole.Scout); int cap = StaffEffects.ScoutCapacity(World, club);
            var bv = new Label($"{nSc} scouts"); bv.AddToClassList("budget-big"); bud.Add(bv);
            var bp = new Label($"scouting level {club.ScoutLevel:0.0} / 5  ·  assignments {club.ScoutAssignments.Count}{(cap < int.MaxValue ? $" / {cap}" : "")}" + (club.ScoutingSpent > 0 ? $"  ·  spent {Money.Format(club.ScoutingSpent)}" : "")); bp.AddToClassList("muted"); bp.style.marginLeft = 8; bud.Add(bp);
            head.Add(bud);
            page.Add(head);
            if (shortlist) page.Add(ShortlistTab(club)); else DatabaseTab(page, club);
            return page;
        }

        /// <summary>PLAYER DATABASE sekmesi (karar): havuzdaki bütün oyuncular tek listede. Sezonda dünyadaki herkes (kendi kadromuz — A takımı ve U21 — hariç); draft sürerken draft'ın bütün oyuncuları
        /// (World.InDraftScope; açık artırmada satılanlar ve insan kulübüne gidenler hariç) — başta + ADD / − REMOVE sütunu (PlayerCols.DraftAction: Draft sayfasındaki düğmenin aynısı, liste gönderildiyse kapalı),
        /// istek listesindekiler üstte (kalın turuncu çizgiyle ayrılır). Bilinen oyuncu (draft'ta herkese aynı küme; sezonda kulübün scout listesi) derecesiyle (FULL / GOOD / FAIR / POOR), ötekiler NONE görünür.
        /// Araç şeridi: ad araması (yazma durunca, SearchDelayMs) · "Scouted players only" kutusu (yalnız INFO'su NONE olmayanlar) · FILTER penceresi · süzgece uyan oyuncu sayısı · "Showing" grup seçimi
        /// (PlayerCols.Pager: 10.000 satırlık gruplar); sütun sıralaması; sıra seçilmemişken tahmini değere göre.</summary>
        private void DatabaseTab(VisualElement page, Club club)
        {
            bool draft = World.Draft.Active && !World.Draft.Resolved;
            var st = draft ? World.Draft.Seats[Boot.LocalSeat] : null;
            var all = (draft
                ? World.Players.Where(p => World.InDraftScope(p) && !World.Draft.SoldPlayerIds.Contains(p.Id) && !(p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman))
                : World.Players.Where(p => p.ClubId != club.Id)).ToList();

            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools"); tools.style.flexWrap = Wrap.Wrap;
            var search = new TextField { value = _dbSearch, tooltip = "Filter the database by name (at least 2 letters)" }; search.AddToClassList("draft-search");
            tools.Add(new Label("Name") { pickingMode = PickingMode.Ignore }); tools.Add(search);
            bool scoutedOnly = _dbScoutedOnly;
            var only = new Toggle { text = "Scouted players only", value = scoutedOnly }; only.AddToClassList("setup-toggle"); only.AddToClassList("tc-hide"); only.style.marginLeft = 12;
            tools.Add(only);
            page.Add(tools);

            var rows = new List<Player>();
            var keys = PlayerCols.DefaultKeys();
            MultiColumnListView lv = null;
            var note = new Label(); note.AddToClassList("muted"); note.style.marginTop = 4;
            List<Player> scouted = null;  // hakkında bilgi olan oyuncular (INFO'su NONE olmayanlar): kutu ilk işaretlendiğinde bir kez toplanır
            List<Player> cached = null;   // süzülmüş veritabanı, taban sırada (tahmini değer; aramada isabet): arama / kutu / FILTER değişince yeniden kurulur
            List<Player> shown = null;    // seçili grup (PlayerCols.Pager), sütun sırasına dizilmiş: grup ya da sıra değişince yeniden kurulur; draft'ta + ADD / − REMOVE yalnız üst satırları ayırır
            void Fill(bool recompute, bool regroup = false)
            {
                var tk = PlayerSearch.Tokens(_dbSearch); bool searching = tk.Sum(t => t.Length) >= 2;
                if (recompute || cached == null)
                {
                    // Önce kutu ve ad (ucuz: adlar önbellekli), FILTER yalnız kalanlarda; taban sıra tahmini değere göre, aramada isabete göre
                    if (scoutedOnly && scouted == null) scouted = all.Where(p => !Knowledge.Unscouted(World, club, p)).ToList();
                    var source = scoutedOnly ? scouted : all;
                    IEnumerable<Player> q = searching ? source.Where(p => PlayerSearch.Matches(p, tk)) : source;
                    var fresh = q.Where(_dbFilter.Match).ToList();
                    if (searching) fresh = PlayerSearch.Find(fresh, _dbSearch, int.MaxValue);   // eşleşmelerin hepsi: uzun liste gruplara bölünür (PlayerCols.Pager)
                    else fresh = fresh.OrderByDescending(p => Knowledge.ValueEstimate(World, club, p)).ThenBy(p => p.Name).ToList();
                    if (cached != null) _dbPager.Page = 0;   // arama / kutu / FILTER değişti: ilk grup (sayfa ilk kurulurken seçili grup korunur)
                    cached = fresh; shown = null;
                }
                if (regroup || shown == null) { shown = _dbPager.Slice(cached, all.Count); PlayerCols.Apply(shown, keys, _dbSort); }   // sütun sıralaması yalnız gösterilen grubu dizer (grup değişmez)
                rows.Clear();
                // Üst şeritte süzgece uyan oyuncu sayısı; listede seçili grup. Draft: istek listesindekiler her grupta üstte (kendi içinde aynı sütuna göre)
                if (st != null)
                {
                    var wish = new HashSet<int>(st.Wish);
                    var top = cached.Where(p => wish.Contains(p.Id)).ToList(); PlayerCols.Apply(top, keys, _dbSort);
                    rows.AddRange(top); rows.AddRange(shown.Where(p => !wish.Contains(p.Id)));
                }
                else rows.AddRange(shown);
                lv?.RefreshItems();
                if (st != null) note.text = $"{st.Wish.Count} on your draft list (top rows).";
            }
            void Fill0() => Fill(true);
            void Regroup() => Fill(false, true);   // grup ya da sütun sırası değişti: veritabanı yeniden süzülmez, gösterilen grup yeniden kurulur
            only.RegisterValueChangedCallback(e => { _dbScoutedOnly = scoutedOnly = e.newValue; Fill(true); });
            IVisualElementScheduledItem pending = null;
            search.RegisterValueChangedCallback(e =>
            {
                _dbSearch = e.newValue;
                if (pending == null) pending = search.schedule.Execute(Fill0);
                pending.ExecuteLater(SearchDelayMs);
            });
            tools.Add(_dbFilter.MakeButton(Fill0));   // OK → liste yerinde yenilenir
            _dbPager.AddTo(tools, () => { Regroup(); lv.schedule.Execute(() => { if (rows.Count > 0) lv.ScrollToItem(0); }); });   // oyuncu sayısı + "Showing" grubu; grup değişince liste başa döner

            var cols = new Columns();
            if (draft) cols.Add(PlayerCols.DraftAction(rows));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 210));
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows);   // VALUE (draft'ta + WAGE P/A · 1Y COST); scout listemizde olmayanın değeri aralık
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 180, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 130));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _dbSort, Regroup);   // sıra: yalnız gösterilen grup dizilir
            page.Add(lv);
            if (st != null) page.Add(note);   // yalnız draft'ta: istek listesindeki oyuncu sayısı (veritabanının sayısı üst şeritte)
            Fill(true);
            // Draft: + ADD / − REMOVE sayfayı yeniden kurmaz (liste başa kaymasın) — liste yerinde yenilenir, üst şerit güncellenir
            if (draft) PlayerCols.DraftChanged = () =>
            {
                if (lv.panel == null) { PlayerCols.DraftChanged = null; UIShell.Instance.Rebuild(); return; }   // sayfa değişmiş
                Fill(false);   // veritabanı yeniden süzülmez / sıralanmaz: istek listesindekiler üste alınır
                UIShell.Instance.RefreshTopbarPublic();
            };
        }

        /// <summary>SHORTLIST sekmesi: kısa listedeki oyuncular (değere göre) — ✕ (listeden çıkar), ad, mevki haritası, mevki, yaş, CA, PA, değer, maaş, 1 yıllık maliyet, kulüp, INFO.</summary>
        private VisualElement ShortlistTab(Club club)
        {
            var box = new VisualElement(); box.style.flexGrow = 1;
            var all = club == null ? new List<Player>() : club.ShortlistIds.Select(World.GetPlayer).Where(p => p != null).OrderByDescending(p => Knowledge.ValueEstimate(World, club, p)).ThenBy(p => p.Name).ToList();
            var rows = _slFilter.Apply(all);
            if (all.Count == 0) { box.Add(Muted("Shortlist is empty")); return box; }
            var ft = new VisualElement(); ft.AddToClassList("row"); ft.AddToClassList("tools"); ft.Add(Muted($"{rows.Count} of {all.Count}"));
            var fsp = new VisualElement(); fsp.AddToClassList("grow"); ft.Add(fsp); ft.Add(_slFilter.MakeButton(() => UIShell.Instance.Rebuild())); box.Add(ft);
            if (rows.Count == 0) { box.Add(Muted("No shortlisted player matches the filter.")); return box; }
            var cols = new Columns();
            cols.Add(RemoveCol(rows));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 210));
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows);   // VALUE € · WAGE P/A € · 1Y COST € (€ yalnız başlıkta)
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 180, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Info(rows));
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
            lv.style.flexGrow = 1;
            box.Add(lv);
            return box;
        }

        /// <summary>✕ sütunu: kısa listeden çıkarır (ShortlistCommand Add=false).</summary>
        private Column RemoveCol(List<Player> rows)
        {
            var c = new Column { name = "rm", title = "", width = 34, resizable = false, sortable = false }; SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var b = new Button { text = "✕", tooltip = "Remove from shortlist" }; b.AddToClassList("draft-btn"); b.AddToClassList("remove"); b.style.width = 26; b.style.paddingLeft = 0; b.style.paddingRight = 0;
                b.clicked += () =>
                {
                    if (!(b.userData is Player p)) return;
                    var r = Boot.Send(new ShortlistCommand { PlayerId = p.Id, Add = false });
                    UIShell.Instance.Toast(r.Message);
                    UIShell.Instance.Rebuild();
                };
                return b;
            };
            c.bindCell = (e, i) => { ((Button)e).userData = rows[i]; };
            return c;
        }
    }
}
