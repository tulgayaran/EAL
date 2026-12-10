using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// WORLD (sol menünün son satırı; tasarım §11.15): öteki ülkelerin ligleri — arka plan ligleri (World.Leagues; §2.11). İki sekme:
    /// • OVERVIEW — sayfa 3 sütun × 2 satır, altı lig paneli (FM'in ülke panelleri gibi): Süper Lig · Bundesliga · Serie A · Ligue 1 · La Liga · Eredivisie (<see cref="FeaturedKeys"/>).
    ///   Kurulumda seçilmediği için oynanmayan ligin yerine oynanan başka bir lig gelir (karar): önce öteki 1. ligler, sonra alt ligler — kulüplerinin ortalama Best11'ine göre güçlüden zayıfa (<see cref="Featured"/>).
    ///   Panelde başlık (bayrak, lig adı, yayımlanmış tur), solda LEAGUE TABLE (POS · TEAM · P · GD · PTS; satır boyu 18 takım sığacak biçimde — <see cref="FitRows"/>; fazlası kendi içinde kayar), sağda oyuncu istatistiklerinin ilk üçü üst üste —
    ///   GOALS · AVERAGE RATING · ASSISTS (LeagueStats). Başlıklara tıklanınca ligin sayfası (CompetitionPage); tablodaki takıma tıklanınca kulübün sayfası, istatistik satırına tıklanınca oyuncunun sayfası.
    ///   Tablo haftada bir yayımlanır (League.Published).
    /// • ALL LEAGUES — oynanan bütün arka plan ligleri listesi, SEASON seçicisiyle (eskiden Competitions › Leagues sekmesiydi).
    /// </summary>
    public sealed class WorldPage : Page
    {
        public override string Id => "world";
        public override string Title => "World";
        public override string Icon => "🌍";
        private const string OverviewTab = "Overview", AllTab = "All Leagues";
        private int _leagueSeason;   // All Leagues sekmesinin SEASON seçicisi: 0 = süren sezon; > 0 = biten sezonun sayacı (SeasonArchive.Season)

        /// <summary>OVERVIEW'un panelleri, sırayla (karar): Türkiye (sol üst), Almanya, İtalya, Fransa, İspanya, Hollanda'nın 1. ligleri (lig kataloğunun anahtarları).</summary>
        public static readonly string[] FeaturedKeys = { "Turkey - Süper Lig", "Germany - Bundesliga", "Italy - Serie A", "France - Ligue 1", "Spain - La Liga", "Netherlands - Eredivisie" };
        /// <summary>Panel tablosunun satır boyu (karar; yalnız arayüz): 18 takım kaydırmadan sığsın — satır boyu tablonun paneldeki yerinin yüksekliğinden hesaplanır (<see cref="RowHeight"/>; en çok RowMax, en az RowMin);
        /// ligin takımı 18'den azsa o sayıya göre, 20 takımlı lig 18'ini gösterip kayar. TableHeadH: başlık satırı 28 px + 6 px pay (LeagueTable.BuildRows).</summary>
        private const int FitRows = 18; private const float RowMax = 27f, RowMin = 22f, TableHeadH = 34f;
        /// <summary>Panel ızgarası: sütun ve satır sayısı (3 × 2 = 6 panel).</summary>
        public const int GridColumns = 3, GridRows = 2;

        public override IReadOnlyList<string> Tabs => new[] { OverviewTab, AllTab };

        public override VisualElement Build(string tab)
        {
            if (World.Leagues.Count == 0) { var e = new VisualElement(); e.AddToClassList("page"); e.Add(Muted("No other league is played in this game.")); return e; }
            return tab == AllTab ? LeaguesList() : Overview();
        }

        /// <summary>OVERVIEW'un ligleri, panel sırasıyla: FeaturedKeys'te oynananlar yerinde; oynanmayanın yerine — sırayla — oynanan öteki liglerden en güçlüsü: önce 1. ligler, sonra öteki kademeler
        /// (her grupta kulüplerinin ortalama Best11'i yüksekten düşüğe). Oynanan lig altıdan azsa liste kısadır.</summary>
        public static List<League> Featured(World world)
        {
            var slots = FeaturedKeys.Select(k => world.GetLeague(k)).ToList();
            if (slots.All(l => l != null)) return slots;
            var used = new HashSet<string>(slots.Where(l => l != null).Select(l => l.Key), StringComparer.Ordinal);
            double Strength(League l) { var v = l.ClubIds.Select(world.GetClub).Where(c => c != null).Select(c => c.Best11(world)).Where(x => x > 0).ToList(); return v.Count == 0 ? 0 : v.Average(); }
            var subs = world.Leagues.Where(l => !used.Contains(l.Key)).Select(l => (l, s: Strength(l)))
                .OrderBy(x => x.l.Tier == 1 ? 0 : 1).ThenByDescending(x => x.s).ThenBy(x => x.l.Key, StringComparer.Ordinal).Select(x => x.l).ToList();
            int si = 0;
            for (int i = 0; i < slots.Count; i++) if (slots[i] == null && si < subs.Count) slots[i] = subs[si++];
            return slots.Where(l => l != null).ToList();
        }

        // ---------- OVERVIEW ----------
        private VisualElement Overview()
        {
            var root = new VisualElement(); root.AddToClassList("page"); root.AddToClassList("wl-page");
            var leagues = Featured(World);
            for (int r = 0; r < GridRows; r++)
            {
                var row = new VisualElement(); row.AddToClassList("wl-row"); if (r == GridRows - 1) row.style.marginBottom = 0;
                for (int c = 0; c < GridColumns; c++)
                {
                    int i = r * GridColumns + c;
                    var cell = i < leagues.Count ? LeagueBox(leagues[i]) : new VisualElement();   // boş hücre: paneller aynı eni korur
                    cell.AddToClassList("wl-cell"); if (c == GridColumns - 1) cell.style.marginRight = 0;
                    row.Add(cell);
                }
                root.Add(row);
            }
            return root;
        }

        /// <summary>Lig paneli: başlık (bayrak · lig adı ›, sağda "Matchday n of N"), altında solda LEAGUE TABLE, sağda oyuncu istatistikleri (LeagueStats).</summary>
        private VisualElement LeagueBox(League lg)
        {
            var today = World.Calendar.Today;
            var pub = lg.Published(today).ToList();
            int round = 0; foreach (var m in pub) if (m.Round > round) round = m.Round;
            void Open() => UIShell.Instance.Open(new CompetitionPage(lg));

            var box = new VisualElement(); box.AddToClassList("wl-panel");
            var head = new VisualElement(); head.AddToClassList("wl-head"); head.tooltip = "Open the league page — table, fixtures by matchday, player stats";
            head.Add(Flags.Icon(lg.Country, 24, 18));
            var name = new Label(lg.Name + "  ›") { pickingMode = PickingMode.Ignore }; name.AddToClassList("wl-name"); head.Add(name);
            var rd = new Label(round == 0 ? "Not started" : $"Matchday {round} of {lg.Fixture.RoundCount}") { pickingMode = PickingMode.Ignore }; rd.AddToClassList("wl-round"); head.Add(rd);
            head.RegisterCallback<ClickEvent>(_ => Open());
            box.Add(head);

            var body = new VisualElement(); body.AddToClassList("wl-body");
            // Sol: puan tablosu (yayımlanmış maçlardan; kendi içinde kayar)
            var left = new VisualElement(); left.AddToClassList("wl-table");
            left.Add(SubTitle("LEAGUE TABLE", Open));
            var rows = LeagueTable.Compute(World, MyClub.Id, lg.ClubIds.Select(World.GetClub).Where(c => c != null), pub);
            // Tablonun yeri (alt başlığın altında kalan boy). Tablo, yerin boyu belli olunca O BOYA GÖRE HESAPLANAN satır boyuyla kurulur; boy değişirse (pencere) yeniden kurulur.
            // Kurulmuş listenin satır boyu sonradan değiştirilmez: Unity içeriğin boyunu yeni değere çeker ama çizilmiş satırlar eski boyda kalır — 18 × 24 px'lik içeriğe 27 px'lik 16 satır sığıyor, son ikisi kesiliyordu.
            var slot = new VisualElement(); slot.AddToClassList("wl-table-slot");
            int fit = Math.Max(1, Math.Min(FitRows, rows.Count));
            float built = 0f;   // kurulu tablonun satır boyu (0 = tablo yok)
            slot.RegisterCallback<GeometryChangedEvent>(ev =>
            {
                float rowH = RowHeight(ev.newRect.height, fit);
                if (rowH <= 0f || Math.Abs(rowH - built) < 0.01f) return;
                built = rowH;
                slot.Clear();
                var table = LeagueTable.BuildRows(World, rows, pub, null, true, true, true);   // dar tablo: POS · TEAM · P · GD · PTS, TEAM esner
                table.style.height = StyleKeyword.Auto; table.style.flexGrow = 1; table.style.flexShrink = 1; table.style.minHeight = 0;
                if (table is MultiColumnListView mlv) mlv.fixedItemHeight = rowH;   // panele eklenmeden: satırlar bu boyla doğar
                slot.Add(table);
            });
            left.Add(slot);
            body.Add(left);
            // Sağ: oyuncu istatistiklerinin ilk üçü, üst üste
            body.Add(LeagueStats(lg, Open));
            box.Add(body);
            return box;
        }

        /// <summary>Panel tablosunun satır boyu: tablonun yerine (slotH) başlık satırıyla birlikte fit satır sığdıran en büyük boy, RowMin–RowMax arasında. Boy EKRAN PİKSELİNE hizalıdır
        /// (Unity sabit satır boyunu ekran pikseline yuvarlar; yukarı yuvarlanan 18 satır yeri taşırır, kaydırma çubuğu çıkardı): ekran pikseli = mantıksal px × arayüz ölçeği (GameBootstrap.EffectiveUiScale).
        /// Yer başlığa bile yetmiyorsa 0 (tablo kurulmaz).</summary>
        private static float RowHeight(float slotH, int fit)
        {
            if (float.IsNaN(slotH) || slotH <= TableHeadH) return 0f;
            float k = GameBootstrap.Instance != null ? GameBootstrap.Instance.EffectiveUiScale : 1f; if (k <= 0f) k = 1f;
            double px = Math.Floor((slotH - TableHeadH) * k / fit);   // ekran pikseliyle satır boyu
            px = Math.Max(Math.Ceiling(RowMin * k), Math.Min(Math.Floor(RowMax * k), px));
            return (float)(px / k);
        }

        /// <summary>Panel içi alt başlık ("LEAGUE TABLE ›", "GOALS ›" …): tıklanınca ligin sayfası.</summary>
        private static Label SubTitle(string text, Action open)
        {
            var t = new Label(text + " ›"); t.AddToClassList("wl-sub"); t.AddToClassList("link");
            t.RegisterCallback<ClickEvent>(_ => open());
            return t;
        }

        /// <summary>Panelin istatistik türleri (ligin sayfasındaki PLAYER STATS'ın ilk üçü): başlık, değer, biçim, en az puanlanmış maç (ortalama puan için 3).</summary>
        private static readonly (string title, Func<CompStats, double> f, string fmt, int minRated)[] StatCats =
        {
            ("GOALS", c => c.Goals, "0", 0), ("AVERAGE RATING", c => c.AvgRating, "0.00", 3), ("ASSISTS", c => c.Assists, "0", 0),
        };

        /// <summary>Panelin sağ sütunu: oyuncu istatistiklerinin ilk üçü — GOALS · AVERAGE RATING · ASSISTS üst üste. Ölçü ligin sayfasındaki PLAYER STATS'la aynıdır (CompetitionPage.Ranked): süren sezon,
        /// ligin kulüplerinin oyuncuları; değer çoktan aza, eşitlikte daha az dakika, sonra ad; eşit değerde sıra paylaşılır ("=2nd"). Satır: sıra · kulüp amblemi · oyuncu adı · değer — tıklanınca oyuncunun
        /// sayfası, sağ tık oyuncu menüsü. Başlıklar ligin sayfasını açar. Henüz değeri olan yoksa "—".</summary>
        private VisualElement LeagueStats(League lg, Action open)
        {
            var col = new VisualElement(); col.AddToClassList("wl-stats");
            int comp = (int)CompetitionKind.League;
            var players = lg.ClubIds.Select(World.GetClub).Where(c => c != null).SelectMany(c => World.PlayersOf(c).Concat(World.YouthOf(c)))
                .Select(p => (p, s: p.StatsIn(comp))).Where(x => x.s != null).ToList();
            foreach (var (title, f, fmt, minRated) in StatCats)
            {
                var sec = new VisualElement(); sec.AddToClassList("wl-stat-sec");
                sec.Add(SubTitle(title, open));
                var list = players.Where(x => x.s.Rated >= minRated && f(x.s) > 0).OrderByDescending(x => f(x.s)).ThenBy(x => x.s.Minutes).ThenBy(x => x.p.Name).ToList();
                string V(int i) => f(list[i].s).ToString(fmt, Ui);
                int shown = Math.Min(3, list.Count);
                if (shown == 0) { var none = Muted("—"); none.AddToClassList("wl-stat-none"); sec.Add(none); }
                for (int i = 0, rank = 1; i < shown; i++)
                {
                    string v = V(i);
                    if (i > 0 && v != V(i - 1)) rank = i + 1;
                    bool tied = (i > 0 && v == V(i - 1)) || (i + 1 < list.Count && v == V(i + 1));
                    sec.Add(StatRow(list[i].p, (tied ? "=" : "") + Ordinal(rank), v));
                }
                col.Add(sec);
            }
            return col;
        }

        /// <summary>İstatistik satırı: sıra · kulüp amblemi · oyuncu adı (kısalır) · değer.</summary>
        private VisualElement StatRow(Player pl, string rank, string val)
        {
            var club = pl.ClubId.HasValue ? World.GetClub(pl.ClubId.Value) : null;
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("wl-stat-row");
            var rk = new Label(rank); rk.AddToClassList("wl-stat-rank"); row.Add(rk);
            if (club != null) { var bd = ClubLogos.Badge(club, 16); bd.style.flexShrink = 0; bd.style.marginRight = 6; row.Add(bd); }
            var nm = new Label(pl.Name); nm.AddToClassList("wl-stat-name"); row.Add(nm);
            var v = new Label(val); v.AddToClassList("wl-stat-val"); row.Add(v);
            var pp = pl; row.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.AttachArea(row, pp);   // satırın her yerinde sağ tık
            return row;
        }

        private static string Ordinal(int n) => n % 100 >= 11 && n % 100 <= 13 ? n + "th" : n % 10 == 1 ? n + "st" : n % 10 == 2 ? n + "nd" : n % 10 == 3 ? n + "rd" : n + "th";

        // ---------- ALL LEAGUES ----------
        /// <summary>ALL LEAGUES (tasarım §2.11, §11.15): arka plan ligleri — ülke ve kademe sırasıyla bir satır: ülke, lig, kulüp sayısı, ligin günü, yayımlanmış tur / tur sayısı, lider ve puanı.
        /// Tablo ve skorlar haftada bir yayımlanır (pazar gün sonu): satırdaki tur ve lider son yayımın durumudur. Satıra tıklanınca ligin sayfası (CompetitionPage).
        /// SEASON seçicisi (arşivde lig kaydı olan sezon varsa; listenin üstünde): biten sezon seçilince satırlar o sezonun arşivinden (SeasonArchive.Leagues) — son sütunlarda şampiyon ve puanı;
        /// satıra tıklanınca ligin sayfası o sezonda açılır.</summary>
        private VisualElement LeaguesList()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page"); scroll.style.flexGrow = 1;
            var root = scroll.contentContainer;
            var today = World.Calendar.Today;
            VisualElement Row(bool head, string country, string league, string clubs, string day, string played, Club leader, string leaderText, string pts)
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("st-row");
                void Cell(string text, float w, bool center = false, bool strong = false)
                {
                    var l = new Label(text); l.style.width = w; l.style.flexShrink = 0; l.style.overflow = Overflow.Hidden; l.style.unityTextAlign = center ? UnityEngine.TextAnchor.MiddleCenter : UnityEngine.TextAnchor.MiddleLeft;
                    if (head) l.AddToClassList("tiny-title"); else if (strong) l.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold;
                    row.Add(l);
                }
                Cell(country, 190); Cell(league, 300, false, true); Cell(clubs, 70, true); Cell(day, 70, true); Cell(played, 90, true);
                if (head || leader == null) Cell(leaderText, 300);
                else { var ll = ClubLogos.NameWithLogo(leader, leader.DisplayName, 20, false, null); ll.style.width = 300; ll.style.flexGrow = 0; ll.style.flexShrink = 0; ll.style.flexBasis = StyleKeyword.Auto; row.Add(ll); }
                Cell(pts, 60, true);
                return row;
            }
            // SEASON seçicisi: süren sezon başta, ardından arşivde lig kaydı olan sezonlar (yeniden eskiye)
            var seasons = new List<(string label, int season)> { (World.SeasonLabel, 0) };
            for (int i = World.History.Count - 1; i >= 0; i--) if (World.History[i].Leagues.Count > 0) seasons.Add((World.History[i].Label, World.History[i].Season));
            if (!seasons.Any(x => x.season == _leagueSeason)) _leagueSeason = 0;
            if (seasons.Count > 1)
            {
                var bar = new VisualElement(); bar.AddToClassList("row"); bar.style.justifyContent = Justify.FlexEnd; bar.style.marginBottom = 6;
                var labels = seasons.Select(x => x.label).ToList();
                var sdd = new DropdownField(labels, Math.Max(0, seasons.FindIndex(x => x.season == _leagueSeason))) { tooltip = "Season" };
                sdd.AddToClassList("years-dd"); sdd.AddToClassList("tac-dd"); sdd.style.width = 120;
                sdd.RegisterValueChangedCallback(e => { int i = labels.IndexOf(e.newValue); if (i < 0) return; _leagueSeason = seasons[i].season; UIShell.Instance.Rebuild(); });
                bar.Add(sdd); root.Add(bar);
            }
            var past = _leagueSeason > 0 ? World.ArchiveOf(_leagueSeason) : null;
            if (past != null)
            {   // biten sezon: şampiyon ve puanı (son tablonun ilk satırı)
                root.Add(Row(true, "COUNTRY", "LEAGUE", "CLUBS", "", "PLAYED", null, "CHAMPIONS", "PTS"));
                foreach (var ls in past.Leagues.OrderBy(l => l.Country, StringComparer.Ordinal).ThenBy(l => l.Tier).ThenBy(l => l.Name, StringComparer.Ordinal))
                {
                    var champ = ls.ChampionId.HasValue ? World.GetClub(ls.ChampionId.Value) : null; var first = ls.Table.Count > 0 ? ls.Table[0] : null;
                    var row = Row(false, ls.Country, ls.Name, ls.Table.Count.ToString(), "", first == null ? "—" : first.P.ToString(), champ, "—", champ == null || first == null ? "—" : first.Pts.ToString());
                    var now = World.GetLeague(ls.Key); int season = past.Season;
                    if (now != null) { row.AddToClassList("link"); row.RegisterCallback<ClickEvent>(_ => UIShell.Instance.Open(new CompetitionPage(now, season))); }
                    root.Add(row);
                }
                return scroll;
            }
            root.Add(Row(true, "COUNTRY", "LEAGUE", "CLUBS", "DAY", "PLAYED", null, "LEADER", "PTS"));
            foreach (var lg in World.Leagues.OrderBy(l => l.Country, StringComparer.Ordinal).ThenBy(l => l.Tier).ThenBy(l => l.Name, StringComparer.Ordinal))
            {
                var pub = lg.Published(today).ToList();
                int round = 0; foreach (var m in pub) if (m.Round > round) round = m.Round;
                LeagueTable.Row top = null;
                if (pub.Count > 0) top = LeagueTable.Compute(World, MyClub.Id, lg.ClubIds.Select(id => World.GetClub(id)).Where(c => c != null), pub).FirstOrDefault();
                var leader = top == null ? null : World.GetClub(top.ClubId);
                var row = Row(false, lg.Country, lg.Name, lg.ClubIds.Count.ToString(), lg.Day.ToString().Substring(0, 3), $"{round} / {lg.Fixture.RoundCount}", leader, "—", top == null ? "—" : top.Pts.ToString());
                row.AddToClassList("link"); var open = lg; row.RegisterCallback<ClickEvent>(_ => UIShell.Instance.Open(new CompetitionPage(open)));
                root.Add(row);
            }
            return scroll;
        }

    }
}
