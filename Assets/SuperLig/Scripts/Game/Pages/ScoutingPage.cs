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
    /// Scouting: dört sekme — Player Database · Scout Reports · Assignments · Shortlist. Başlık şeridi (scout kadrosu) her sekmede aynıdır.
    /// • Player Database (<see cref="DatabaseTab"/>) — havuzdaki BÜTÜN oyuncular tek listede: sezonda kendi kadromuz dışındaki herkes; draft sürerken draft'ın bütün oyuncuları (Draft sayfasının
    ///   tablosuyla aynı veritabanı, herkese aynı; + ADD / − REMOVE ile istek listesine alınır). Üstte "Scouted players only" kutusu (karar: ayrı Known Players sekmesi yok; işaretsiz açılır): işaretliyken yalnız
    ///   hakkında bilgi olan oyuncular — INFO'su NONE olmayanlar (Knowledge.Unscouted değil): draft'ta bilinen 218 oyuncu; sezonda kulübün scout listesi, scout raporlarıyla ve görevlerle öğrenilenler,
    ///   tam bilinenler. Ad araması, FILTER penceresi (PlayerFilter: mevki, yaş, durum, bilgi derecesi, değer, maliyet, CA, PA) ve sütun sıralaması.
    /// • Scout Reports (<see cref="ReportsTab"/>) — hakkında rapor olan bütün oyuncular, raporun tarihiyle (Club.ScoutStamps: kulübün scout listesi — draft'ın bilinen oyuncuları — ve scoutların raporları; en yeni üstte). Rapor eskidikçe bilgi kademe kademe iner
    ///   (Sim.ScoutAge; tasarım §5.4): eskiyen raporun tarihi sarı, kademesi düşmüş raporunki kırmızıdır, yanında uyarı işareti durur.
    /// • Assignments (<see cref="AssignmentsTab"/>) — scoutların işleri tablo halinde (tasarım §5.4 "Scout işleri", §11.11): scout, kalite, Judging / Adaptability, iş, ayrıntı, rapor günü; işler satıra SAĞ TIKLA açılan
    ///   menüden verilir (ScoutJobsUi.MenuItems: Send on a Search… · Opposition Reports · Stop Assignment); işi olan scouta yeni iş önce sorulur. Üstte NEW SEARCH.
    /// • Shortlist — kısa liste (Club.ShortlistIds: oyuncu sayfasındaki ADD TO SHORTLIST ya da oyuncu adının sağ tık menüsüyle eklenir; ✕ ile çıkarılır, FILTER penceresi ayrı).
    /// </summary>
    public sealed class ScoutingPage : Page
    {
        public override string Id => "scouting";
        public override string Title => "Scouting";
        public override string Icon => "⌕";
        private const string ShortlistTabName = "Shortlist", DatabaseTabName = "Player Database", ReportsTabName = "Scout Reports", AssignmentsTabName = "Assignments";
        public override IReadOnlyList<string> Tabs => new[] { DatabaseTabName, ReportsTabName, AssignmentsTabName, ShortlistTabName };

        private readonly PlayerFilter _slFilter = new PlayerFilter();   // kısa listenin FILTER penceresi
        private readonly PlayerFilter _srFilter = new PlayerFilter();   // Scout Reports: FILTER penceresi ve sütun sırası (seçim yokken en yeni rapor üstte)
        private readonly PlayerCols.SortState _srSort = new PlayerCols.SortState();
        private string _dbSearch = "";                                    // Player Database: ad araması, FILTER ve sıralama (sekmenin kendi durumu)
        private readonly PlayerFilter _dbFilter = new PlayerFilter();
        private readonly PlayerCols.SortState _dbSort = new PlayerCols.SortState();
        private readonly PlayerCols.Pager _dbPager = new PlayerCols.Pager();   // araç şeridindeki oyuncu sayısı ve listenin seçili grubu (1–5,000 · 5,001–10,000 · …)
        /// <summary>"Scouted players only" kutusu: işaretsiz açılır (karar: Player Database kendi kadromuz dışındaki herkesi gösterir); menajerin seçimi sayfa yeniden çizilince korunur.</summary>
        private bool _dbScoutedOnly;
        private const long SearchDelayMs = 200;   // Player Database araması: son tuştan sonra bekleme (ms) — on binlerce oyuncu her harfte yeniden süzülmesin (yalnız arayüz)

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            PlayerCols.DraftChanged = null;

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            bool shortlist = tab == ShortlistTabName, reports = tab == ReportsTabName, jobs = tab == AssignmentsTabName;   // öteki her sekme adı: Player Database
            var title = new Label(shortlist ? "SCOUTING — SHORTLIST" : reports ? "SCOUTING — SCOUT REPORTS" : jobs ? "SCOUTING — ASSIGNMENTS" : "SCOUTING — PLAYER DATABASE"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            // Sağda scout kadrosu: sayı, seviye (StaffEffects), genel taramadaki scout sayısı, görevlere harcanan; tıklanınca Staff sayfası
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); head.Add(spacer);
            var bud = new VisualElement(); bud.AddToClassList("row"); bud.style.alignItems = Align.Center; bud.AddToClassList("link"); bud.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage("staff"));
            var bl = new Label("SCOUTS"); bl.AddToClassList("panel-title"); bl.style.marginBottom = 0; bl.style.marginRight = 8; bud.Add(bl);
            int nSc = StaffEffects.Count(World, club, StaffRole.Scout), nGen = StaffEffects.FreeScouts(World, club).Count;
            var bv = new Label($"{nSc} scouts"); bv.AddToClassList("budget-big"); bud.Add(bv);
            var bp = new Label($"scouting level {club.ScoutLevel:0.0} / 5  ·  {nGen} on general scouting" + (club.ScoutingSpent > 0 ? $"  ·  spent {Money.Format(club.ScoutingSpent)}" : "")); bp.AddToClassList("muted"); bp.style.marginLeft = 8; bud.Add(bp);
            head.Add(bud);
            page.Add(head);
            if (shortlist) page.Add(ShortlistTab(club)); else if (reports) page.Add(ReportsTab(club)); else if (jobs) page.Add(AssignmentsTab(club)); else DatabaseTab(page, club);
            return page;
        }

        /// <summary>PLAYER DATABASE sekmesi (karar): havuzdaki bütün oyuncular tek listede. Sezonda dünyadaki herkes (kendi kadromuz — A takımı ve U21 — hariç); draft sürerken draft'ın bütün oyuncuları
        /// (World.InDraftScope; açık artırmada satılanlar ve insan kulübüne gidenler hariç) — başta + ADD / − REMOVE sütunu (PlayerCols.DraftAction: Draft sayfasındaki düğmenin aynısı, liste gönderildiyse kapalı),
        /// istek listesindekiler üstte (kalın turuncu çizgiyle ayrılır). Bilinen oyuncu (draft'ta herkese aynı küme; sezonda kulübün scout listesi) derecesiyle (FULL / GOOD / FAIR / POOR), ötekiler NONE görünür.
        /// Araç şeridi: ad araması (yazma durunca, SearchDelayMs) · "Scouted players only" kutusu (yalnız INFO'su NONE olmayanlar) · FILTER penceresi · süzgece uyan oyuncu sayısı · "Showing" grup seçimi
        /// (PlayerCols.Pager: 5.000 satırlık gruplar); sütun sıralaması; sıra seçilmemişken tahmini değere göre.</summary>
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
            cols.Add(SquadPage.AgeCol(rows, 44));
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

        /// <summary>SCOUT REPORTS sekmesi (karar — tasarım §5.4 "Raporun eskimesi", §11.11): hakkında rapor olan bütün oyuncular (Club.ScoutStamps: kulübün scout listesi — draft'ın bilinen
        /// oyuncuları, ilk rapor —, iki haftalık raporlar, scout görevleri, ön scoutlama; kendi oyuncularım ve futbolu bırakanlar hariç). Player Database'in satır düzeni + SCOUTED (raporun tarihi — <see cref="DateCol"/>) + SCOUT (oyuncuya son rapor veren scout).
        /// En yeni rapor üstte (aynı günde tahmini değere göre); her sütun başlığa tıklanınca sıralanır (seçim sayfa yeniden çizilince korunur); FILTER penceresi ayrıdır, düğmesi araç şeridinin solunda (Player Database'teki gibi), yanında oyuncu sayısı.</summary>
        private VisualElement ReportsTab(Club club)
        {
            var box = new VisualElement(); box.style.flexGrow = 1;
            var all = club == null ? new List<Player>() : club.ScoutStamps.Keys.Select(World.GetPlayer).Where(p => p != null && !p.Retired && p.ClubId != club.Id).ToList();
            if (all.Count == 0) { box.Add(Muted("No scout reports yet")); return box; }
            DateTime DateOf(Player p) => club.ScoutStamps.TryGetValue(p.Id, out var st) && st != null ? st.Date : DateTime.MinValue;
            string ScoutOf(Player p) => club.ScoutViews.TryGetValue(p.Id, out var sv) && sv != null ? World.GetStaff(sv.ScoutId)?.Name ?? "" : "";
            var rows = _srFilter.Apply(all).OrderByDescending(DateOf).ThenByDescending(p => Knowledge.ValueEstimate(World, club, p)).ThenBy(p => p.Name).ToList();
            var ft = new VisualElement(); ft.AddToClassList("row"); ft.AddToClassList("tools");
            ft.Add(_srFilter.MakeButton(() => UIShell.Instance.Rebuild()));   // FILTER solda (Player Database'teki gibi), yanında süzgece uyan oyuncu sayısı
            var cnt = Muted($"{rows.Count} of {all.Count}"); cnt.style.marginLeft = 12; ft.Add(cnt); box.Add(ft);
            if (rows.Count == 0) { box.Add(Muted("No scouted player matches the filter.")); return box; }
            var keys = PlayerCols.DefaultKeys();
            keys["date"] = p => DateOf(p); keys["scout"] = p => ScoutOf(p);
            PlayerCols.Apply(rows, keys, _srSort);
            var cols = new Columns();
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 210));
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.AgeCol(rows, 44));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            PlayerCols.AddMoneyCols(cols, rows);   // VALUE € · WAGE P/A € · 1Y COST €
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value)?.DisplayName ?? "Free agent" : "Free agent", p => "dim"));
            cols.Add(DateCol(rows, club));
            cols.Add(SquadPage.TextCol(rows, "scout", "SCOUT", 150, ScoutOf));
            cols.Add(PlayerCols.Info(rows));
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _srSort);
            lv.style.flexGrow = 1;
            box.Add(lv);
            return box;
        }

        /// <summary>SCOUTED sütunu: raporun tarihi ("8 Nov 2026") ve uyarısı (ScoutAge.Warn) — eskiyen raporda tarih sarı, kademesi düşmüş raporda kırmızıdır; yanında aynı renkte "!" rozeti.
        /// İpucu yalnız sözdür (ömür ve kalan süre yazmaz).</summary>
        private Column DateCol(List<Player> rows, Club club)
        {
            var c = new Column { name = "date", title = "SCOUTED", width = 140, resizable = true, sortable = false }; SquadPage.Header(c, false);
            c.makeCell = () =>
            {
                var e = new VisualElement(); e.AddToClassList("cell"); e.AddToClassList("sr-cell");
                var d = new Label { pickingMode = PickingMode.Ignore }; d.AddToClassList("sr-date"); e.Add(d);
                var w = new Label("!") { pickingMode = PickingMode.Ignore }; w.AddToClassList("sr-warn"); e.Add(w);
                return e;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; int warn = ScoutAge.Warn(World, club, p.Id);
                ((Label)e[0]).text = club.ScoutStamps.TryGetValue(p.Id, out var st) && st != null ? st.Date.ToString("d MMM yyyy", Ui) : "";
                e.EnableInClassList("sr-old", warn == 1); e.EnableInClassList("sr-out", warn == 2);
                e.tooltip = warn == 1 ? "Report getting old" : warn == 2 ? "Report out of date" : null;
            };
            return c;
        }

        /// <summary>ASSIGNMENTS sekmesi (karar — tasarım §11.11 "Assignments"): kulübün scoutları tablo halinde, işe göre (rakip analizi, arama, oyuncu izleme, genel tarama), sonra kaliteye göre.
        /// Sütunlar: SCOUT (bayrak + ad) · QUALITY (yıldız) · JA · JP · ADA · JOB · DETAILS (aramanın tarifi; izlenen oyuncu — tıklanınca oyuncu sayfası; rakip ve maç günü) · REPORT (raporun günü;
        /// tam görevde yaklaşık süre; aramada şimdiye kadar bulunan). Satırda düğme yoktur (karar): satırın herhangi bir yerine SAĞ TIK scoutun menüsünü açar (ad üstüne gelince sarı —
        /// oyuncu adları gibi). Üstte NEW SEARCH (genel taramadaki en iyi scoutla açılır).</summary>
        private VisualElement AssignmentsTab(Club club)
        {
            var box = new VisualElement(); box.style.flexGrow = 1;
            if (club == null) return box;
            if (World.Draft.Active) { box.Add(Muted("Assignments open once the draft is over")); return box; }
            var rows = StaffEffects.Scouts(World, club).ToList();
            if (rows.Count == 0) { box.Add(Muted("You have no scouts — hire them on the Staff page")); return box; }
            int Ord(Staff x) => ScoutJobs.KindOf(club, x.Id) switch { ScoutJobKind.Opposition => 0, ScoutJobKind.Search => 1, ScoutJobKind.Player => 2, _ => 3 };
            rows = rows.OrderBy(Ord).ThenByDescending(x => x.Quality).ThenBy(x => x.Name).ToList();
            var today = World.Calendar.Today.Date;
            var next = World.MainMatches().Where(m => !m.Played && m.Competition != CompetitionKind.Friendly && (m.HomeClubId == club.Id || m.AwayClubId == club.Id) && m.Date.Date >= today)
                .OrderBy(m => m.Date).ThenBy(m => m.Key, StringComparer.Ordinal).FirstOrDefault();

            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools");
            var ns = new Button(() => ScoutJobsUi.OpenSearch()) { text = "NEW SEARCH", tooltip = "Send a scout to look for players" }; ns.AddToClassList("setup-btn"); ns.AddToClassList("compact"); ns.style.marginLeft = 0; tools.Add(ns);
            box.Add(tools);

            string Job(Staff x) => ScoutJobs.KindOf(club, x.Id) switch { ScoutJobKind.Opposition => "Opposition", ScoutJobKind.Search => "Search", ScoutJobKind.Player => "Player", _ => "General scouting" };
            string Details(Staff x)
            {
                switch (ScoutJobs.KindOf(club, x.Id))
                {
                    case ScoutJobKind.Opposition:
                        if (next == null) return "No competitive match ahead";
                        var opp = World.GetClub(next.HomeClubId == club.Id ? next.AwayClubId : next.HomeClubId);
                        return $"{opp?.DisplayName} — {next.Date.ToString("d MMM", Ui)}";
                    case ScoutJobKind.Player:
                        var a = ScoutJobs.PlayerJobOf(club, x.Id); var p = a != null ? World.GetPlayer(a.PlayerId) : null;
                        return p == null ? "" : $"{p.Name} — {(a.Full ? "until fully scouted" : "one week")}";
                    case ScoutJobKind.Search: var s = ScoutJobs.SearchOf(club, x.Id); return s != null ? ScoutJobs.Describe(World, s) : "";
                    default: return "";
                }
            }
            string Report(Staff x)
            {
                switch (ScoutJobs.KindOf(club, x.Id))
                {
                    case ScoutJobKind.Opposition:
                        return next == null ? "" : next.Date.ToString("d MMM", Ui);   // rakip raporu maç günü mesajıyla gelir
                    case ScoutJobKind.Player:
                        var a = ScoutJobs.PlayerJobOf(club, x.Id); if (a == null) return "";
                        int left = Math.Max(0, (a.Due.Date - today).Days);
                        return a.Full ? (left <= 5 ? "Any day now" : GameSession.ApproxDuration(left)) : a.Due.ToString("d MMM", Ui);
                    case ScoutJobKind.Search:
                        var s = ScoutJobs.SearchOf(club, x.Id); if (s == null) return "";
                        return s.Due.ToString("d MMM", Ui) + (s.Found.Count > 0 ? $"  ·  {s.Found.Count} found" : "");
                    default: return "";
                }
            }

            var cols = new Columns();
            {
                var c = new Column { name = "name", title = "SCOUT", width = 200, resizable = true, sortable = false }; SquadPage.LeftHeader(c);
                c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("cell"); w.AddToClassList("nat-cell"); var f = new VisualElement(); f.AddToClassList("flag"); w.Add(f); var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("player-link"); w.Add(l); return w; };   // ad: üstüne gelince sarı (sağ tık menüsü var)
                c.bindCell = (e, i) => { var x = rows[i]; Flags.Set(e[0], x.Nation); ((Label)e[1]).text = x.Name; e.tooltip = x.Nation; };
                cols.Add(c);
            }
            {
                var c = new Column { name = "q", title = "QUALITY", width = 112, resizable = false, sortable = false }; SquadPage.CenterHeader(c);
                c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("icon-cell"); return w; };
                c.bindCell = (e, i) => { e.Clear(); e.Add(StarsOf(rows[i].Stars, 10)); };
                cols.Add(c);
            }
            foreach (var (attr, code) in new[] { (StaffAttr.JudgingAbility, "JA"), (StaffAttr.JudgingPotential, "JP"), (StaffAttr.Adaptability, "ADA") })
            {
                var at = attr;
                var c = new Column { name = code, title = code, width = 46, resizable = false, sortable = false }; SquadPage.CenterHeader(c);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("num"); return l; };
                c.bindCell = (e, i) => { var l = (Label)e; int v = rows[i][at]; l.text = v.ToString(); l.EnableInClassList("attr-hi", v >= 16); l.EnableInClassList("attr-mid", v >= 10 && v < 16); l.EnableInClassList("attr-lo", v < 10); };
                c.bindHeader = h => { ((Label)h).text = code; h.tooltip = Staff.AttrLabel(at); };
                cols.Add(c);
            }
            cols.Add(SjText(rows, "job", "JOB", 140, Job, x => ScoutJobs.IsGeneral(club, x.Id) ? "dim" : null));
            {
                var c = new Column { name = "det", title = "DETAILS", width = 420, resizable = true, sortable = false }; SquadPage.LeftHeader(c);
                c.makeCell = () =>
                {
                    var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("sj-det");
                    l.RegisterCallback<ClickEvent>(_ => { if (l.userData is Player p) OpenPlayer(p); });
                    return l;
                };
                c.bindCell = (e, i) =>
                {
                    var x = rows[i]; var l = (Label)e; l.text = Details(x); l.tooltip = l.text;
                    var a = ScoutJobs.KindOf(club, x.Id) == ScoutJobKind.Player ? ScoutJobs.PlayerJobOf(club, x.Id) : null;
                    l.userData = a != null ? World.GetPlayer(a.PlayerId) : null; l.EnableInClassList("player-link", l.userData != null);
                };
                cols.Add(c);
            }
            cols.Add(SjText(rows, "rep", "REPORT", 150, Report, _ => "dim"));
            var lv = new MultiColumnListView(cols)
            {
                itemsSource = rows, fixedItemHeight = 34, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
                selectionType = SelectionType.None, sortingMode = ColumnSortingMode.None,
            };
            lv.style.flexGrow = 1;
            SquadPage.FixHeader(lv);
            // satıra sağ tık: scoutun menüsü (sağ tık PointerDown düğme 1 ile — ContextClickEvent çalışma zamanında gelmiyor; hücrelerden önce yakalanır)
            lv.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 1 || !(PlayerMenu.RowItemAt(lv, (UnityEngine.Vector2)e.position) is Staff x)) return;
                e.StopImmediatePropagation();
                PlayerMenu.ShowItems(ScoutJobsUi.MenuItems(club, x), e.position);
            }, TrickleDown.TrickleDown);
            box.Add(lv);
            return box;
        }

        /// <summary>Assignments tablosunun metin sütunu (sola yaslı; isteğe bağlı renk sınıfı).</summary>
        private static Column SjText(List<Staff> rows, string name, string title, float width, Func<Staff, string> text, Func<Staff, string> cls)
        {
            var c = new Column { name = name, title = title, width = width, resizable = true, sortable = false }; SquadPage.LeftHeader(c);
            c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); return l; };
            c.bindCell = (e, i) => { var x = rows[i]; var l = (Label)e; l.text = text(x); l.EnableInClassList("dim", cls?.Invoke(x) == "dim"); };
            return c;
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
            cols.Add(SquadPage.AgeCol(rows, 44));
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
