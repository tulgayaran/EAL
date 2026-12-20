using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Turnuva sayfası (FM "Competition › Overview" düzeni): Competitions'ta bir kupaya tıklayınca açılır, ‹ ile geri. Başlıkta ad, kupa sahibi ve final tarihi.
    /// Solda EVRE seçici (lig evresi / play-off / son 16 …) ve tablo — POS · INF (Q1–Q8 son 16, PI play-off) · TEAM · P W D L GD PTS, bölgeler yazı rengiyle (1–8 yeşil, 9–24 sarı, 25–36 soluk; Competitions sütunuyla aynı)
    /// (1–8 yeşil, 9–24 mavi); eleme evresi seçilince eşleşmeler. Sağda FIXTURES / RESULTS: maç günü gezgini (‹ ›) ile o günün bütün maçları; altında STATS
    /// (oyuncu kutuları: gol, ortalama not, asist, maçın adamı, gol yemeden, sarı kart, kırmızı kart; ilk üç, kulübüyle — kutu başlığı tıklanınca o türün tam listesi; takım kutuları: top ortalaması,
    /// pas isabeti, maç başına şut, maç başına xG, maç başına rakibin xG'si — süren sezonun maç sonu özetlerinden) — maç motoruyla dolar. Süper Lig için de aynı sayfa (38 hafta; tablonun altında LEAGUE POSITIONS — yalnız insan kulüplerinin sıra grafiği); FA Cup için tek geniş panel: tur seçici + seçili turun
    /// eşleşmeleri iki sütunda (kura sırası), sağda MY CUP RUN (tur tur rakip, tarih, sonuç), altta istatistikler
    /// (tek maç; yarı final rövanşlı) ve kulübün durumu (kupada / elendi). Carabao Cup aynı düzendedir (LeagueCupRoundsPanel / LeagueCupRunPanel: yarı final iki ayak, bay geçenler turun altında,
    /// kulübün girdiği tur); Community Shield'da tek panel — maçın günü, eşleşme ve sonuç (ShieldPanel) — ve istatistikler.
    /// SEASON seçicisi (başlıkta, RULES'un solunda; ilk sezon bitince çıkar): süren sezon ya da biten bir sezon — biten sezonda tablo, fikstür, evreler, play-off ve PLAYER STATS o sezonun arşivinden
    /// (World.History; tasarım §2.10) dolar; başlıkta "Champions / Winners: kulüp", lig tablosunun altında düşenler (Premier League) ya da çıkanlar (Championship). Süren sezonda başlıktaki Holders,
    /// bu sezonun kazananı belli olana kadar son biten sezonun kazananıdır.
    /// </summary>
    public sealed class CompetitionPage : Page
    {
        private readonly CompetitionKind _kind;
        private int _season;          // 0 = süren sezon; > 0 = biten bir sezonun sayacı (SeasonArchive.Season) — başlıktaki SEASON seçicisi; sayfanın bütün panelleri o sezonun arşivinden dolar
        private int _matchday;        // 0 = otomatik (oynanmamış ilk / son)
        private int _stage = -1;      // -1 = otomatik (mevcut evre); 0 = lig evresi, 1.. = Rounds[i-1]

        /// <summary>Arka plan ligi (tasarım §2.11): sayfa o ligin tablosunu, fikstürünü ve oyuncu istatistiklerini gösterir — tablo ve skorlar son yayıma kadar (League.Shown); RULES yoktur.
        /// SEASON seçicisi ligin arşivde kaydı olan sezonlarını sunar: biten sezonda son tablo (SeasonArchive.Leagues), başlıkta şampiyon, tablonun altında çıkanlar ve düşenler, PLAYER STATS o
        /// sezonun arşivinden; maçlar saklanmadığı için FIXTURES / RESULTS paneli yoktur.</summary>
        private readonly League _league;
        private Fixture _view;        // arka plan liginin yayımlanmış görünümü (Build'de kurulur): hafta içinde oynanmış maç oynanmamış görünür

        public CompetitionPage(CompetitionKind kind, int season = 0) { _kind = kind; _season = season; }
        public CompetitionPage(League league, int season = 0) { _kind = CompetitionKind.League; _league = league; _season = season; }
        public override string Id => _league != null ? "competition-league-" + _league.Key : "competition-" + _kind;
        public override string Title => _league != null ? _league.Name : EuroCompetition.KindName(_kind);
        public override string Icon => "🏆";

        // SEASON PREVIEW sekmesi (Premier League; tasarım §2.13, §11.10): seçili sezonun önizlemesi varsa sayfa iki sekmelidir — Overview (sayfanın kendisi) · Season Preview (sezon başındaki tahmin:
        // tahmini sıra, kulüp, şampiyonluk oranı, yanında o anki / son lig sırası). Önizlemesi olmayan sezonda (yayımlanmadan önce; eski kayıt) sayfa sekmesizdir.
        private const string OverviewTab = "Overview", PreviewTab = "Season Preview";
        private string _tab;   // gösterilen sekme (Build'de yazılır): SEASON seçimi değişince korunur
        /// <summary>Seçili sezonun önizlemesi (süren sezonda World.SeasonPreview, biten sezonda arşivdeki); Premier League dışında ve yayımlanmadıysa null.</summary>
        private SeasonPreview PreviewData
        {
            get
            {
                if (_kind != CompetitionKind.SuperLig || _league != null || Boot?.World == null) return null;
                if (_season > 0) return World.ArchiveOf(_season)?.Preview;
                var p = World.SeasonPreview; return p != null && p.Year == World.SeasonYear ? p : null;
            }
        }
        public override IReadOnlyList<string> Tabs => PreviewData != null ? new[] { OverviewTab, PreviewTab } : null;
        /// <summary>SEASON seçimi değişti: Premier League'de sekme çubuğu seçilen sezona göre yenilenir (UIShell.Show — önizlemesi olan sezonda Season Preview sekmesi çıkar, olmayanda kalkar);
        /// öbür yarışmalarda sayfa yerinde yeniden kurulur.</summary>
        private void SeasonChanged()
        {
            if (_kind == CompetitionKind.SuperLig && _league == null) UIShell.Instance.Show(this, PreviewData != null ? _tab : null);
            else UIShell.Instance.Rebuild();
        }

        /// <summary>Seçili sezonun arşivi (World.History; tasarım §2.10). Süren sezonda null: veriler dünyadan okunur.</summary>
        private SeasonArchive Arch => _season > 0 && _league == null ? World.ArchiveOf(_season) : null;
        /// <summary>Arka plan liginin seçili biten sezonu (SeasonArchive.Leagues). Süren sezonda ve ligin o sezon kaydı yoksa null.</summary>
        private LeagueSeason LeagueArch => _season > 0 && _league != null ? World.ArchiveOf(_season)?.LeagueOf(_league.Key) : null;
        private EuroCompetition Comp { get { var a = Arch; return _kind == CompetitionKind.ChampionsLeague ? (a != null ? a.ChampionsLeague : World.ChampionsLeague) : _kind == CompetitionKind.EuropaLeague ? (a != null ? a.EuropaLeague : World.EuropaLeague) : null; } }
        private bool IsLeagueKind => _kind == CompetitionKind.SuperLig || _kind == CompetitionKind.Championship || _kind == CompetitionKind.League;
        private Fixture LeagueFixture { get { if (_kind == CompetitionKind.League) return _view; var a = Arch; return _kind == CompetitionKind.Championship ? (a != null ? a.ChampionshipFixture : World.ChampionshipFixture) : (a != null ? a.Fixture : World.Fixture); } }
        private IEnumerable<Core.Model.Club> LeagueClubs
        {
            get
            {
                if (_kind == CompetitionKind.League)
                {
                    var la = LeagueArch; if (la != null) return la.Table.Select(r => World.GetClub(r.ClubId)).Where(c => c != null);
                    return _league == null ? Enumerable.Empty<Core.Model.Club>() : _league.ClubIds.Select(id => World.GetClub(id)).Where(c => c != null);
                }
                var a = Arch; if (a == null) return _kind == CompetitionKind.Championship ? World.ChampionshipClubs : World.SuperLigClubs;
                return (_kind == CompetitionKind.Championship ? a.ChampionshipClubIds : a.SuperLigClubIds).Select(id => World.GetClub(id)).Where(c => c != null);
            }
        }
        private DomesticCup Cup { get { if (_kind != CompetitionKind.FaCup) return null; var a = Arch; return a != null ? a.FaCup : World.FaCup; } }
        private LeagueCup LCup { get { if (_kind != CompetitionKind.LeagueCup) return null; var a = Arch; return a != null ? a.LeagueCup : World.LeagueCup; } }
        private CommunityShield Shield { get { if (_kind != CompetitionKind.CommunityShield) return null; var a = Arch; return a != null ? a.CommunityShield : World.CommunityShield; } }
        private ChampionshipPlayoff Playoff { get { var a = Arch; return a != null ? a.ChampionshipPlayoff : World.ChampionshipPlayoff; } }

        public override VisualElement Build(string tab)
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page"); scroll.style.flexGrow = 1;
            var root = scroll.contentContainer;
            _tab = tab;
            if (_season > 0 && World.ArchiveOf(_season) == null) _season = 0;   // arşivde olmayan sezon (başka kayıt yüklendi): süren sezon
            if (_season > 0 && _league != null && LeagueArch == null) _season = 0;   // lig o sezon oynanmadı: süren sezon
            _view = null;
            if (_kind == CompetitionKind.League && _season == 0)
            {   // yayımlanmış görünüm: son yayımdan sonra oynanmış maçın yerine oynanmamış kopyası
                var lgNow = _league == null ? null : World.GetLeague(_league.Key);
                if (lgNow != null)
                {
                    _view = new Fixture(); var todayV = World.Calendar.Today;
                    foreach (var vm in lgNow.Fixture.Matches) _view.Matches.Add(!vm.Played || League.Shown(vm, todayV) ? vm : new Match { Round = vm.Round, Date = vm.Date, HomeClubId = vm.HomeClubId, AwayClubId = vm.AwayClubId, Competition = vm.Competition });
                }
            }
            var comp = Comp;

            // Başlık
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("player-head");
            var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn"); head.Add(back);
            var titles = new VisualElement();
            var name = new Label(Title.ToUpperInvariant()); name.AddToClassList("player-name"); titles.Add(name);
            var cup = Cup; var lcup = LCup; var shield = Shield; var arch = Arch; var lf = IsLeagueKind ? LeagueFixture : null; var la = LeagueArch;
            // Arka plan ligi: biten sezonda şampiyon; süren sezonda son biten sezonun şampiyonu (Holders)
            string LeagueSub()
            {
                if (la != null) { var ch = la.ChampionId.HasValue ? World.GetClub(la.ChampionId.Value) : null; return $"{la.Country}  ·  {la.Table.Count} clubs · Champions: {ch?.DisplayName ?? "—"}"; }
                if (lf == null) return "";
                var last = World.History.Count > 0 ? World.History[World.History.Count - 1].LeagueOf(_league.Key) : null;
                var hd = last != null && last.ChampionId.HasValue ? World.GetClub(last.ChampionId.Value) : null;
                return $"{_league.Country}  ·  {LeagueClubs.Count()} clubs · {lf.RoundCount} matchdays" + (hd != null ? $" · Holders: {hd.DisplayName}" : "");
            }
            // Kupanın sahibi: süren sezonda bu sezonun kazananı (belli olduysa), yoksa son biten sezonunki (Holders); biten sezonda o sezonun kazananı (Champions / Winners)
            int? holder = arch != null ? arch.WinnerOf(_kind) : (cup?.WinnerId ?? lcup?.WinnerId ?? shield?.WinnerId ?? comp?.WinnerId ?? (World.History.Count > 0 ? World.History[World.History.Count - 1].WinnerOf(_kind) : null));
            string who = $"{(arch == null ? "Holders" : IsLeagueKind ? "Champions" : "Winners")}: {(holder.HasValue ? World.GetClub(holder.Value)?.DisplayName ?? "—" : "—")}";
            string sub = _kind == CompetitionKind.League ? LeagueSub()
                : _kind == CompetitionKind.SuperLig ? $"{LeagueClubs.Count()} clubs · {lf.RoundCount} matchdays · {who}"
                : _kind == CompetitionKind.Championship ? (lf == null ? "Not set up" : arch != null ? $"{LeagueClubs.Count()} clubs · {lf.RoundCount} matchdays · {who}" : $"{World.ChampionshipClubIds.Count} clubs · {lf.RoundCount} matchdays · Saturdays (some Tuesdays) · AI clubs only · top two and the play-off winners go up")
                : _kind == CompetitionKind.FaCup ? (cup == null ? "Draw after the draft" : $"{who}  ·  Final {cup.Dates[cup.Dates.Length - 1].ToString("d MMMM yyyy", Ui)} at Wembley  ·  64 clubs from the third round, single matches, no replays")
                : _kind == CompetitionKind.LeagueCup ? (lcup == null ? NoCupText(arch) : $"{who}  ·  Final {lcup.DateOf(LeagueCupStage.Final).ToString("d MMMM yyyy", Ui)} at Wembley  ·  single matches, two-legged semi-finals")
                : _kind == CompetitionKind.CommunityShield ? (shield == null ? NoCupText(arch) : $"{who}  ·  {shield.Date.ToString("d MMMM yyyy", Ui)} at Wembley  ·  league champions v FA Cup winners")
                : comp == null ? "Draw after the draft" : $"{who}  ·  Final {comp.Dates.Final.ToString("d MMMM yyyy", Ui)}  ·  36 clubs, Swiss-style league phase";
            var subL = new Label(sub); subL.AddToClassList("player-sub"); titles.Add(subL);
            if (_league == null) { var fl = CompLogos.Full(_kind, 96); if (fl != null) { fl.AddToClassList("comp-page-logo"); head.Add(fl); } }   // yarışmanın yazılı tam logosu (beyaz; FA Cup'ta ikon), adın solunda
            head.Add(titles);
            var hsp = new VisualElement(); hsp.AddToClassList("grow"); head.Add(hsp);
            // SEASON seçicisi (ilk sezon bitince çıkar): süren sezon başta, ardından biten sezonlar (yeniden eskiye); arka plan liginde yalnız ligin kaydı olan sezonlar
            var seasons = new List<(string label, int season)> { (World.SeasonLabel, 0) };
            for (int i = World.History.Count - 1; i >= 0; i--) if (_league == null || World.History[i].LeagueOf(_league.Key) != null) seasons.Add((World.History[i].Label, World.History[i].Season));
            if (seasons.Count > 1)
            {
                var labels = seasons.Select(x => x.label).ToList();
                var sdd = new DropdownField(labels, Math.Max(0, seasons.FindIndex(x => x.season == _season))) { tooltip = "Season" };
                sdd.AddToClassList("years-dd"); sdd.AddToClassList("tac-dd"); sdd.style.width = 120; sdd.style.alignSelf = Align.Center; sdd.style.marginRight = 10;
                sdd.RegisterValueChangedCallback(e => { int i = labels.IndexOf(e.newValue); if (i < 0) return; _season = seasons[i].season; _matchday = 0; _stage = -1; SeasonChanged(); });
                head.Add(sdd);
            }
            if (_league == null) { var rules = new Button(() => CompetitionRules.Show(_kind, World)) { text = "RULES", tooltip = "Format, qualification and what the winner gets" }; rules.AddToClassList("tool-btn"); rules.style.alignSelf = Align.Center; head.Add(rules); }
            root.Add(head);

            { var pvw = PreviewData; if (tab == PreviewTab && pvw != null) { root.Add(PreviewPanel(pvw)); return scroll; } }   // Season Preview sekmesi (Premier League)

            if (_kind == CompetitionKind.League && lf == null && la == null) { root.Add(Placeholder("This league is not played in this save.")); return scroll; }
            if (IsLeagueKind && lf == null && la == null) { root.Add(Placeholder(arch != null ? $"No Championship in {arch.Label}." : "The Championship is not set up in this save.")); return scroll; }
            if (!IsLeagueKind && comp == null && cup == null && lcup == null && shield == null) { root.Add(Placeholder(_kind == CompetitionKind.LeagueCup || _kind == CompetitionKind.CommunityShield ? NoCupText(arch) : arch != null ? $"Not played in {arch.Label}." : "The draw is made when the draft closes.")); return scroll; }

            var body = new VisualElement(); body.AddToClassList("row"); body.style.alignItems = Align.FlexStart;
            if (_kind == CompetitionKind.FaCup)
            {
                // FA Cup: solda tur seçici + seçili turun eşleşmeleri (iki sütun), sağda kulübün kupa yolu; altta oyuncu istatistikleri
                body.Add(CupRoundsPanel(cup));
                body.Add(CupRunPanel(cup));
                root.Add(body);
                root.Add(StatsPanel());
                return scroll;
            }
            if (_kind == CompetitionKind.LeagueCup)
            {
                // Carabao Cup: FA Cup sayfasının düzeni — tur seçici + eşleşmeler, sağda kulübün kupa yolu; altta oyuncu istatistikleri
                body.Add(LeagueCupRoundsPanel(lcup));
                body.Add(LeagueCupRunPanel(lcup));
                root.Add(body);
                root.Add(StatsPanel());
                return scroll;
            }
            if (_kind == CompetitionKind.CommunityShield)
            {
                root.Add(ShieldPanel(shield));
                root.Add(StatsPanel());
                return scroll;
            }
            body.Add(IsLeagueKind ? LeagueColumn() : EuroLeftPanel(comp));
            var right = new VisualElement(); right.style.flexGrow = 1; right.style.flexBasis = 0;
            if (la == null) right.Add(FixturesPanel(comp));   // arka plan liginin biten sezonu: maçlar saklanmaz
            right.Add(StatsPanel());
            body.Add(right);
            root.Add(body);
            return scroll;
        }

        // ---------- SEASON PREVIEW sekmesi (Premier League) ----------
        /// <summary>Sezon başındaki tahmin (Model.SeasonPreview): yayım günü ve önizleme tablosu — tahmini sıra, kulüp, şampiyonluk oranı; son sütunda kulübün o anki lig sırası (NOW; henüz maç
        /// oynamadıysa "–"), biten sezonda son sırası (FINISHED) — tahminin üstündeyse yeşil, altındaysa kırmızı.</summary>
        private VisualElement PreviewPanel(SeasonPreview pv)
        {
            var p = Panel("SEASON PREVIEW", out var b); p.style.width = 600; p.style.alignSelf = Align.FlexStart;
            var date = Muted(pv.Date.ToString("d MMMM yyyy", Ui)); date.style.marginBottom = 6; b.Add(date);
            var lf = LeagueFixture; var actual = new Dictionary<int, int>();
            if (lf != null) foreach (var r in LeagueTable.Compute(World, MyClub?.Id ?? -1, LeagueClubs, lf.Matches)) actual[r.ClubId] = r.P > 0 ? r.Rank : 0;
            b.Add(PreviewTable(World, pv, MyClub?.Id ?? -1, actual, Arch != null ? "FINISHED" : "NOW"));
            return p;
        }

        /// <summary>Önizleme tablosu (Season Preview sekmesi ve gelen kutusundaki sezon önizlemesi mesajı): başlık satırı + kulüp başına satır — tahmini sıra, amblem + ad (tıklanınca kulüp sayfası; insan
        /// kulübü mor, kendi kulübüm kalın ve satırı vurgulu), şampiyonluk oranı; actual verilirse son sütunda kulübün lig sırası (0 = henüz maç oynamadı: "–"; tahminden iyi yeşil, kötü kırmızı).
        /// Yalnız sıra ve oran yazar — güç ya da olasılık sayısı yazmaz.</summary>
        internal static VisualElement PreviewTable(World world, SeasonPreview pv, int myClubId, IDictionary<int, int> actual = null, string actualTitle = null)
        {
            Label Cell(string t, string cls) { var l = new Label(t) { pickingMode = PickingMode.Ignore }; l.AddToClassList("spv-cell"); l.AddToClassList(cls); return l; }
            var box = new VisualElement(); box.AddToClassList("spv-table");
            var head = new VisualElement(); head.AddToClassList("spv-row"); head.AddToClassList("head");
            head.Add(Cell("PRED", "spv-pos")); head.Add(Cell("CLUB", "spv-club-head")); head.Add(Cell("TITLE ODDS", "spv-odds")); if (actual != null) head.Add(Cell(actualTitle ?? "NOW", "spv-now"));
            box.Add(head);
            for (int i = 0; i < pv.Rows.Count; i++)
            {
                var r = pv.Rows[i]; var club = world.GetClub(r.ClubId);
                var row = new VisualElement(); row.AddToClassList("spv-row"); if (r.ClubId == myClubId) row.AddToClassList("mine");
                row.Add(Cell((i + 1).ToString(), "spv-pos"));
                var cc = new VisualElement(); cc.AddToClassList("spv-club");
                if (club != null) { var bd = ClubLogos.Badge(club, 20); bd.style.flexShrink = 0; bd.style.marginRight = 8; cc.Add(bd); }
                var n = new Label(club?.DisplayName ?? "—"); n.AddToClassList("spv-name");
                if (club != null)
                {
                    n.EnableInClassList("human", club.IsHuman); n.EnableInClassList("mine", club.Id == myClubId);
                    var c0 = club; n.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(c0));
                }
                cc.Add(n); row.Add(cc);
                row.Add(Cell(r.Odds, "spv-odds"));
                if (actual != null)
                {
                    int a = actual.TryGetValue(r.ClubId, out int av) ? av : 0;
                    var now = Cell(a > 0 ? a.ToString() : "–", "spv-now"); if (a > 0 && a < i + 1) now.AddToClassList("up"); else if (a > i + 1) now.AddToClassList("down");
                    row.Add(now);
                }
                box.Add(row);
            }
            return box;
        }

        // ---------- Sol: lig tablosu; Premier League'de altında insan menajerlerin sıra grafiği ----------
        private VisualElement LeagueColumn()
        {
            var col = new VisualElement(); col.style.width = 640; col.style.flexShrink = 0; col.style.marginRight = 10;
            col.Add(LeaguePanel());
            if (_kind == CompetitionKind.SuperLig) col.Add(HumanPositionsPanel());
            var po = Playoff; if (_kind == CompetitionKind.Championship && po != null) col.Add(PlayoffPanel(po));
            return col;
        }

        // ---------- Championship: play-off (tablonun altında; lig maçları bitince kurulur) ----------
        /// <summary>PLAY-OFFS: yarı finaller (iki ayak; solda ilk maçın ev sahibi) ve kurulduysa final (Wembley) — Avrupa kupası eşleşme satırlarıyla (TieRow); üstte günler, final bitince lige çıkan.</summary>
        private VisualElement PlayoffPanel(ChampionshipPlayoff po)
        {
            var p = Panel("PLAY-OFFS", out var b);
            b.Add(Line($"SEMI-FINALS  ·  {po.Dates[0].ToString("d MMM", Ui)} / {po.Dates[1].ToString("d MMM", Ui)}", "tiny-title"));
            foreach (var t in po.SemiFinals) b.Add(TieRow(t));
            var fl = Line($"FINAL  ·  {po.Dates[2].ToString("d MMM", Ui)}  ·  {DomesticCup.NeutralVenue.ToUpperInvariant()}", "tiny-title"); fl.style.marginTop = 10; b.Add(fl);
            if (po.Final != null) b.Add(TieRow(po.Final));
            if (po.WinnerId.HasValue) b.Add(Muted($"{World.GetClub(po.WinnerId.Value)?.DisplayName} are promoted to the Premier League."));
            return p;
        }

        private VisualElement LeaguePanel()
        {
            var p = Panel("TABLE", out var b);
            string Names(IEnumerable<int> ids) => string.Join(", ", ids.Select(id => World.GetClub(id)?.DisplayName).Where(n => n != null));
            var la = LeagueArch;
            if (la != null)
            {   // arka plan liginin biten sezonu: saklanan son tablo; altında çıkanlar ve düşenler
                b.Add(LeagueTable.BuildRows(World, LeagueTable.FromArchive(World, MyClub.Id, la.Table), null, null, false, false, false));
                if (la.PromotedIds.Count > 0) b.Add(Muted($"Promoted: {Names(la.PromotedIds)}"));
                if (la.RelegatedIds.Count > 0) b.Add(Muted($"Relegated: {Names(la.RelegatedIds)}"));
                return p;
            }
            b.Add(LeagueTable.Build(World, MyClub.Id, false, LeagueClubs, LeagueFixture.Matches, 0));
            var a = Arch;
            if (a != null)
            {   // biten sezon: tablonun altında çıkanlar ve düşenler (Championship) / düşenler (Premier League)
                if (_kind == CompetitionKind.Championship && a.PromotedIds.Count > 0) b.Add(Muted($"Promoted: {Names(a.PromotedIds)}"));
                if (_kind == CompetitionKind.Championship && a.ChampionshipRelegatedIds.Count > 0) b.Add(Muted($"Relegated: {Names(a.ChampionshipRelegatedIds)}"));
                if (_kind == CompetitionKind.SuperLig && a.RelegatedIds.Count > 0) b.Add(Muted($"Relegated: {Names(a.RelegatedIds)}"));
            }
            else if (_kind == CompetitionKind.Championship) b.Add(Muted("Top two go up automatically; 3rd–6th play off for the third place."));
            return p;
        }

        /// <summary>LEAGUE POSITIONS: yalnız insan menajerlerin kulüplerinin hafta hafta lig sırası (LeaguePositionsWindow.Chart; kendi kulübüm başta, renkler büyük pencerenin açılışıyla aynı;
        /// seçim yok). Üstüne gelince o haftanın sıraları, gelinmezken oynanan son haftanınkiler (lejant).</summary>
        private VisualElement HumanPositionsPanel()
        {
            var p = Panel("LEAGUE POSITIONS", out var b);
            var clubs = LeagueClubs.ToList(); var matches = LeagueFixture.Matches.ToList();
            var rk = LeaguePositionsWindow.Compute(World, MyClub.Id, clubs, matches);
            var ids = LeaguePositionsWindow.HumanIds(MyClub.Id, clubs).Where(rk.ByClub.ContainsKey).ToList();
            var chart = LeaguePositionsWindow.Chart(World, MyClub.Id, rk, () => ids, id => LeaguePositionsWindow.PaletteColor(ids.IndexOf(id)), true, out _);
            chart.AddToClassList("lpw-embed"); b.Add(chart);
            return p;
        }

        // ---------- Sol: Avrupa — evre seçici + tablo / eşleşmeler ----------
        private VisualElement EuroLeftPanel(EuroCompetition comp)
        {
            var p = Panel(null, out var b); p.style.width = 640; p.style.flexShrink = 0; p.style.marginRight = 10;
            // Evre seçici
            var stages = new List<string> { "League phase" }; stages.AddRange(comp.Rounds.Select(r => r.Name));
            int cur = _stage < 0 ? (comp.Rounds.Count) : Math.Min(_stage, stages.Count - 1);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 8;
            var lbl = new Label("STAGES"); lbl.AddToClassList("panel-title"); lbl.style.marginBottom = 0; lbl.style.marginRight = 12; row.Add(lbl);
            var dd = new DropdownField(stages, cur); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.style.width = 260;
            dd.RegisterValueChangedCallback(e => { _stage = stages.IndexOf(e.newValue); UIShell.Instance.Rebuild(); });
            row.Add(dd);
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); row.Add(spacer);
            if (comp.Has(MyClub.Id)) row.Add(Muted($"{MyClub.DisplayName}: {Ordinal(comp.RankOf(MyClub.Id))}"));
            b.Add(row);

            if (cur == 0)
            {
                b.Add(EuroTableFull(comp));
                b.Add(Muted("Q = round of 16 · PI = knockout play-off"));
            }
            else
            {
                var rd = comp.Rounds[cur - 1];
                b.Add(Line(rd.Name.ToUpperInvariant(), "tiny-title"));
                foreach (var t in rd.Ties) b.Add(TieRow(t));
            }
            return p;
        }

        // ---------- FA Cup: tur seçici + seçili turun eşleşmeleri (iki sütun, kura sırasıyla) ----------
        private VisualElement CupRoundsPanel(DomesticCup cup)
        {
            var p = Panel(null, out var b); p.style.flexGrow = 1; p.style.flexBasis = 0; p.style.marginRight = 10;
            var stages = cup.Rounds.Select(r => r.Name).ToList();
            int cur = _stage < 0 ? stages.Count - 1 : Math.Min(_stage, stages.Count - 1);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 8;
            var lbl = new Label("STAGES"); lbl.AddToClassList("panel-title"); lbl.style.marginBottom = 0; lbl.style.marginRight = 12; row.Add(lbl);
            var dd = new DropdownField(stages, cur); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.style.width = 260;
            dd.RegisterValueChangedCallback(e => { _stage = stages.IndexOf(e.newValue); UIShell.Instance.Rebuild(); });
            row.Add(dd);
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); row.Add(spacer);
            var rd = cup.Rounds[cur];
            row.Add(Muted($"{rd.Ties[0].First.Date.ToString("dddd d MMMM yyyy", Ui)}{(rd.Ties[0].Second != null ? " / " + rd.Ties[0].Second.Date.ToString("d MMMM", Ui) : "")}  ·  kick off {(rd.Stage == CupStage.Final ? "17:00" : "20:00")}{(rd.Stage >= CupStage.SemiFinals ? "  ·  " + DomesticCup.NeutralVenue : "")}  ·  {rd.Ties.Count} {(rd.Ties.Count == 1 ? "match" : "ties")}"));
            b.Add(row);
            // Eşleşmeler kura sırasıyla; uzun turlar iki sütun (64 → 16 satır)
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.style.alignItems = Align.FlexStart;
            int half = rd.Ties.Count > 8 ? (rd.Ties.Count + 1) / 2 : rd.Ties.Count;
            for (int c = 0; c < (rd.Ties.Count > 8 ? 2 : 1); c++)
            {
                var col = new VisualElement(); col.style.flexGrow = 1; col.style.flexBasis = 0; if (c == 0 && rd.Ties.Count > 8) col.style.marginRight = 24;
                foreach (var t in rd.Ties.Skip(c * half).Take(half)) col.Add(TieRow(t, cup: true));   // turun günü üstteki satırda: oynanmamış maçta ortada "v"
                cols.Add(col);
            }
            b.Add(cols);
            b.Add(Muted(rd.Stage == CupStage.SemiFinals ? (rd.Ties[0].Second != null ? "Two legs; aggregate decides, then extra time and penalties." : "Single match at Wembley (neutral venue — no home advantage); a draw goes to extra time and penalties.") : rd.Stage == CupStage.Final ? "One-off final at Wembley (neutral venue); a draw goes to extra time and penalties." : "Single match, no replay; a draw goes to extra time and penalties. The next round is drawn when this one is complete. First drawn plays at home."));
            return p;
        }

        // ---------- FA Cup: kulübün kupa yolu ----------
        private VisualElement CupRunPanel(DomesticCup cup)
        {
            var p = Panel("MY CUP RUN", out var b); p.style.width = 380; p.style.flexShrink = 0;
            if (!cup.Has(MyClub.Id)) { b.Add(Muted(Arch != null ? "Not in the cup." : "Not in the cup this season.")); return p; }
            foreach (var rd in cup.Rounds)
            {
                var t = rd.Ties.FirstOrDefault(x => x.HighId == MyClub.Id || x.LowId == MyClub.Id);
                if (t == null) break;
                bool home = t.LowId == MyClub.Id; var opp = World.GetClub(home ? t.HighId : t.LowId);
                b.Add(Line(rd.Name.ToUpperInvariant(), "tiny-title"));
                var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 4;
                var who = ClubLogos.NameWithLogo(opp, $"{(home ? "v" : "at")} {opp?.DisplayName}", 26, false, "wline"); who.Q<Label>().AddToClassList("link"); who.Q<Label>().style.marginBottom = 0; who.Q<Label>().style.whiteSpace = WhiteSpace.NoWrap;
                var oc = opp; who.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(oc)); row.Add(who);
                string when = t.Second == null ? t.First.Date.ToString("d MMM", Ui) : $"{t.First.Date.ToString("d MMM", Ui)} / {t.Second.Date.ToString("d MMM", Ui)}";
                string res = t.Second == null ? (t.First.Played ? $"{(home ? t.First.HomeGoals : t.First.AwayGoals)} - {(home ? t.First.AwayGoals : t.First.HomeGoals)}" : when)
                    : t.Complete ? $"{t.GoalsOf(MyClub.Id)} - {t.GoalsOf(opp?.Id ?? -1)} agg" : when;
                var r = new Label(res); r.AddToClassList("wline"); r.style.marginBottom = 0; r.style.marginLeft = 8; r.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold; row.Add(r);
                if (t.Decided)
                {
                    bool won = t.WinnerId == MyClub.Id;
                    var v = new Label(won ? (rd.Stage == CupStage.Final ? "CHAMPIONS" : "Through") + (t.PenaltyWinnerId.HasValue ? $" ({PensText(t)})" : "") : "Out" + (t.PenaltyWinnerId.HasValue ? $" ({PensText(t)})" : ""));
                    v.AddToClassList("wline"); v.style.marginBottom = 0; v.style.marginLeft = 10; v.style.color = won ? AttrHigh : AttrLow; v.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold; row.Add(v);
                }
                b.Add(row);
            }
            var ko = cup.KnockedOut(MyClub.Id);
            if (ko != null) { var l = Line($"Knocked out in the {ko.Value.round.Name.ToLowerInvariant()} by {World.GetClub(ko.Value.tie.WinnerId.Value)?.DisplayName}.", "muted"); l.style.marginTop = 6; b.Add(l); }
            else if (cup.Stage == CupStage.Finished && cup.WinnerId == MyClub.Id) { var l = Line(Arch != null ? "FA Cup winners." : "FA Cup winners — Europa League next season.", "muted"); l.style.marginTop = 6; l.style.color = AttrHigh; b.Add(l); }
            else if (cup.CurrentRound != null && !cup.CurrentRound.Ties.Any(x => x.HighId == MyClub.Id || x.LowId == MyClub.Id)) { var l = Line("In the draw for the next round.", "muted"); l.style.marginTop = 6; b.Add(l); }
            else { var l = Line("Still in the cup.", "muted"); l.style.marginTop = 6; b.Add(l); }
            return p;
        }

        /// <summary>Carabao Cup / Community Shield kurulmamış sezonun yazısı: biten sezonda "oynanmadı"; süren sezonda draft kapanmadıysa kura bekleniyor, kapandıysa (eski kayıt) gelecek sezon başlar.</summary>
        private string NoCupText(SeasonArchive arch) => arch != null ? $"Not played in {arch.Label}." : World.Draft != null && World.Draft.Resolved ? "Not played this season — it starts next season." : "The draw is made when the draft closes.";

        // ---------- Carabao Cup: tur seçici + seçili turun eşleşmeleri (iki sütun, kura sırasıyla; bay geçenler altta) ----------
        private VisualElement LeagueCupRoundsPanel(LeagueCup cup)
        {
            var p = Panel(null, out var b); p.style.flexGrow = 1; p.style.flexBasis = 0; p.style.marginRight = 10;
            var stages = cup.Rounds.Select(r => r.Name).ToList();
            int cur = _stage < 0 ? stages.Count - 1 : Math.Min(_stage, stages.Count - 1);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 8;
            var lbl = new Label("STAGES"); lbl.AddToClassList("panel-title"); lbl.style.marginBottom = 0; lbl.style.marginRight = 12; row.Add(lbl);
            var dd = new DropdownField(stages, cur); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.style.width = 260;
            dd.RegisterValueChangedCallback(e => { _stage = stages.IndexOf(e.newValue); UIShell.Instance.Rebuild(); });
            row.Add(dd);
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); row.Add(spacer);
            var rd = cup.Rounds[cur]; bool two = rd.Stage == LeagueCupStage.SemiFinals, final = rd.Stage == LeagueCupStage.Final;
            string when = two ? $"{cup.DateOf(rd.Stage, 1).ToString("dddd d MMMM yyyy", Ui)} / {cup.DateOf(rd.Stage, 2).ToString("d MMMM", Ui)}" : cup.DateOf(rd.Stage).ToString("dddd d MMMM yyyy", Ui);
            row.Add(Muted($"{when}  ·  kick off 20:00{(final ? "  ·  " + DomesticCup.NeutralVenue : "")}  ·  {rd.Ties.Count} {(rd.Ties.Count == 1 ? "match" : "ties")}"));
            b.Add(row);
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.style.alignItems = Align.FlexStart;
            int half = rd.Ties.Count > 8 ? (rd.Ties.Count + 1) / 2 : rd.Ties.Count;
            for (int c = 0; c < (rd.Ties.Count > 8 ? 2 : 1); c++)
            {
                var col = new VisualElement(); col.style.flexGrow = 1; col.style.flexBasis = 0; if (c == 0 && rd.Ties.Count > 8) col.style.marginRight = 24;
                foreach (var t in rd.Ties.Skip(c * half).Take(half)) col.Add(TieRow(t, cup: !two));   // tek maçlı turda gün üstteki satırda: oynanmamış maçta ortada "v"; yarı finalde iki ayağın günleri
                cols.Add(col);
            }
            b.Add(cols);
            if (rd.Byes.Count > 0) { var by = Muted("Byes: " + string.Join(", ", rd.Byes.Select(id => World.GetClub(id)?.DisplayName))); by.style.whiteSpace = WhiteSpace.Normal; by.style.marginTop = 6; b.Add(by); }
            b.Add(Muted(two ? "Two legs; aggregate decides, then penalties. The first club drawn plays the first leg at home."
                : final ? "One-off final at Wembley (neutral venue); a draw goes to penalties."
                : "Single match; a draw goes to penalties. The next round is drawn when this one is complete. First drawn plays at home."));
            return p;
        }

        // ---------- Carabao Cup: kulübün kupa yolu ----------
        private VisualElement LeagueCupRunPanel(LeagueCup cup)
        {
            var p = Panel("MY CUP RUN", out var b); p.style.width = 380; p.style.flexShrink = 0;
            if (!cup.Has(MyClub.Id)) { b.Add(Muted(Arch != null ? "Not in the cup." : "Not in the cup this season.")); return p; }
            foreach (var rd in cup.Rounds)
            {
                var t = cup.TieOf(rd, MyClub.Id);
                if (t == null) { if (rd.Byes.Contains(MyClub.Id)) { b.Add(Line(rd.Name.ToUpperInvariant(), "tiny-title")); b.Add(Muted("Bye")); } continue; }
                bool home = t.LowId == MyClub.Id, neutral = LeagueCup.IsNeutral(t.First); var opp = World.GetClub(home ? t.HighId : t.LowId);
                b.Add(Line(rd.Name.ToUpperInvariant(), "tiny-title"));
                var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 4;
                var who = ClubLogos.NameWithLogo(opp, $"{(home || neutral || t.Second != null ? "v" : "at")} {opp?.DisplayName}", 26, false, "wline"); who.Q<Label>().AddToClassList("link"); who.Q<Label>().style.marginBottom = 0; who.Q<Label>().style.whiteSpace = WhiteSpace.NoWrap;
                var oc = opp; who.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(oc)); row.Add(who);
                string when = t.Second == null ? t.First.Date.ToString("d MMM", Ui) : $"{t.First.Date.ToString("d MMM", Ui)} / {t.Second.Date.ToString("d MMM", Ui)}";
                string res = t.Second == null ? (t.First.Played ? $"{t.GoalsOf(MyClub.Id)} - {t.GoalsOf(opp?.Id ?? -1)}" : when)
                    : t.Complete ? $"{t.GoalsOf(MyClub.Id)} - {t.GoalsOf(opp?.Id ?? -1)} agg" : when;
                var r = new Label(res); r.AddToClassList("wline"); r.style.marginBottom = 0; r.style.marginLeft = 8; r.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold; row.Add(r);
                if (t.Decided)
                {
                    bool won = t.WinnerId == MyClub.Id;
                    var v = new Label(won ? (rd.Stage == LeagueCupStage.Final ? "CHAMPIONS" : "Through") + (t.PenaltyWinnerId.HasValue ? $" ({PensText(t)})" : "") : "Out" + (t.PenaltyWinnerId.HasValue ? $" ({PensText(t)})" : ""));
                    v.AddToClassList("wline"); v.style.marginBottom = 0; v.style.marginLeft = 10; v.style.color = won ? AttrHigh : AttrLow; v.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold; row.Add(v);
                }
                b.Add(row);
            }
            var ko = cup.KnockedOut(MyClub.Id); var enters = cup.EntersAt(MyClub.Id);
            if (ko != null) { var l = Line($"Knocked out in the {ko.Value.round.Name.ToLowerInvariant()} by {World.GetClub(ko.Value.tie.WinnerId.Value)?.DisplayName}.", "muted"); l.style.marginTop = 6; b.Add(l); }
            else if (cup.Stage == LeagueCupStage.Finished && cup.WinnerId == MyClub.Id) { var l = Line("Carabao Cup winners.", "muted"); l.style.marginTop = 6; l.style.color = AttrHigh; b.Add(l); }
            else if ((int)cup.Stage < (int)enters) { var l = Line($"Enters in the {LeagueCup.StageName(enters).ToLowerInvariant()} on {cup.DateOf(enters).ToString("d MMMM", Ui)}.", "muted"); l.style.marginTop = 6; b.Add(l); }
            else if (cup.CurrentRound != null && cup.TieOf(cup.CurrentRound, MyClub.Id) == null && !cup.CurrentRound.Byes.Contains(MyClub.Id)) { var l = Line("In the draw for the next round.", "muted"); l.style.marginTop = 6; b.Add(l); }
            else { var l = Line("Still in the cup.", "muted"); l.style.marginTop = 6; b.Add(l); }
            return p;
        }

        // ---------- Community Shield: tek maç ----------
        private VisualElement ShieldPanel(CommunityShield sh)
        {
            var p = Panel("THE MATCH", out var b);
            var m = sh.Tie.First;
            b.Add(Muted($"{m.Date.ToString("dddd d MMMM yyyy", Ui)}  ·  kick off 20:00  ·  {DomesticCup.NeutralVenue}"));
            var tr = TieRow(sh.Tie, cup: true); tr.style.marginTop = 6; tr.style.marginBottom = 6; b.Add(tr);
            b.Add(Muted("League champions v FA Cup winners. Single match at Wembley (neutral venue); a draw goes to penalties."));
            return p;
        }

        private VisualElement EuroTableFull(EuroCompetition comp)
        {
            var rows = comp.Standings();
            var cols = new Columns();
            void Col(string cname, string title, float w, Func<EuroCompetition.Standing, string> f, bool center = true, char res = LeagueTable.NoResult)
            {
                var c = new Column { name = cname, title = title, width = w };
                SquadPage.Header(c, center);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); if (res != LeagueTable.NoResult) LeagueTable.ResultsHover(l, res, World, comp.League, null); return l; };
                c.bindCell = (e, i) =>
                {
                    var l = (Label)e; var r = rows[i]; l.text = f(r); l.userData = r.ClubId;
                    l.EnableInClassList("human", World.GetClub(r.ClubId)?.IsHuman == true); l.EnableInClassList("mine", r.ClubId == MyClub.Id);
                    l.EnableInClassList("euro-z1", r.Zone == 1); l.EnableInClassList("euro-z2", r.Zone == 2); l.EnableInClassList("euro-z3", r.Zone == 3);
                };
                cols.Add(c);
            }
            Col("pos", "POS", 44, r => Ordinal(r.Rank));
            Col("inf", "INF", 40, r => r.Zone == 1 ? "Q" + r.Rank : r.Zone == 2 ? "PI" : "");
            {
                var c = new Column { name = "team", title = "TEAM", width = 250 };
                SquadPage.Header(c, false);
                c.makeCell = ClubLogos.TeamCell;
                c.bindCell = (e, i) =>
                {
                    var r = rows[i]; var club = World.GetClub(r.ClubId); ClubLogos.Bind(e, club);
                    e.EnableInClassList("human", club?.IsHuman == true); e.EnableInClassList("mine", r.ClubId == MyClub.Id);
                    e.EnableInClassList("euro-z1", r.Zone == 1); e.EnableInClassList("euro-z2", r.Zone == 2); e.EnableInClassList("euro-z3", r.Zone == 3);
                };
                cols.Add(c);
            }
            Col("p", "P", 36, r => r.P.ToString());
            Col("w", "W", 36, r => r.W.ToString(), res: 'W'); Col("d", "D", 36, r => r.D.ToString(), res: 'D'); Col("l", "L", 36, r => r.L.ToString(), res: 'L');   // üstüne gelince: o maçlar (LeagueTable.ResultsHover)
            Col("gd", "GD", 44, r => r.GD.ToString()); Col("pts", "PTS", 48, r => r.Pts.ToString());
            var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 27, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly, selectionType = SelectionType.Single };
            SquadPage.FixHeader(lv);
            lv.style.height = 27 * rows.Count + 28 + 6;
            lv.selectionChanged += objs => { var r = objs.OfType<EuroCompetition.Standing>().FirstOrDefault(); if (r != null) lv.schedule.Execute(() => UIShell.Instance.OpenClub(World.GetClub(r.ClubId))); };
            return lv;
        }

        /// <summary>İnsan kulüpleri mor (human), kendi kulübümüz mor + kalın (mine) — bütün listelerde aynı.</summary>
        private void Mark(VisualElement l, Core.Model.Club c)
        {
            if (l == null || c == null) return;
            if (c.IsHuman) l.AddToClassList("human");
            if (c.Id == MyClub.Id) l.AddToClassList("mine");
            l.AddToClassList("link"); l.pickingMode = PickingMode.Position; var cc = c; l.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(cc));   // ad tıklanır → kulüp sayfası (NameWithLogo etiketi varsayılan olarak tıklanmaz)
        }

        /// <summary>Penaltıyla biten eşleşmenin notu: atış skoru kazanan önde ("4-3 pens"); atışı yazılmamış eski kayıtta yalnız "pens".</summary>
        private static string PensText(Tie t)
        {
            var dm = t?.Second ?? t?.First;
            return dm != null && dm.HasShootout ? $"{Math.Max(dm.PensHome, dm.PensAway)}-{Math.Min(dm.PensHome, dm.PensAway)} pens" : "pens";
        }

        private VisualElement TieRow(Tie t, bool cup = false)
        {
            var hi = World.GetClub(t.HighId); var lo = World.GetClub(t.LowId);
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fx-row");
            var a = ClubLogos.NameWithLogo(lo, lo?.DisplayName, 26, true, "fx-home"); Mark(a.Q<Label>(), lo); row.Add(a);
            var dm = t.Second ?? t.First;   // belirleyici maç (rövanş, yoksa tek maç): uzatma oynandıysa skora " aet"
            string score = $"{t.GoalsOf(t.LowId)} - {t.GoalsOf(t.HighId)}" + (dm != null && dm.Played && dm.ExtraTime && !dm.HasShootout ? " aet" : "");   // her zaman soldaki (LowId) – sağdaki (HighId) kulübe göre (tek maçlı finalde ev sahibi HighId)
            string mid = t.Second == null ? (t.First.Played ? score : cup ? "v" : t.First.Date.ToString("d MMM", Ui))
                : t.Complete ? score : t.First.Played ? $"{score}  ·  2nd {t.Second.Date.ToString("d MMM", Ui)}" : $"{t.First.Date.ToString("d MMM", Ui)} · {t.Second.Date.ToString("d MMM", Ui)}";
            var m = new Label(mid); m.AddToClassList("fx-score"); row.Add(m);
            var bl = ClubLogos.NameWithLogo(hi, hi?.DisplayName, 26, false, "fx-away"); Mark(bl.Q<Label>(), hi); row.Add(bl);
            // tur atlayan yazılmaz (karar): skor söyler. Yalnız penaltıyla biten eşleşmede skor eşittir — orada kazanan sağda yazar
            if (t.Decided && t.PenaltyWinnerId.HasValue) { var w = new Label($"→ {World.GetClub(t.WinnerId.Value)?.DisplayName} ({PensText(t)})"); w.AddToClassList("fx-note"); row.Add(w); }
            return row;
        }

        // ---------- Sağ: maç günü gezgini ----------
        private VisualElement FixturesPanel(EuroCompetition comp)
        {
            var p = Panel("FIXTURES / RESULTS", out var b);
            // Maç günleri: lig → 1..38; Avrupa → lig evresi 1..8 + kurulmuş eleme turları (her ayak ayrı gün)
            var days = new List<(string title, DateTime date, List<Match> matches)>();
            if (IsLeagueKind)
            {
                // Lig fikstürü açıklanmadıysa (draft sürüyor ya da "fixtures released" haberi gelmedi — GameSession.FixturesOut) süren sezonun maç günleri gösterilmez: panel "No fixtures."
                bool hidden = Arch == null && (_kind == CompetitionKind.SuperLig || _kind == CompetitionKind.Championship) && !Session.FixturesOut(Boot.LocalSeat);
                int rounds = hidden ? 0 : LeagueFixture.RoundCount;
                for (int r = 1; r <= rounds; r++) { var ms = LeagueFixture.Round(r).ToList(); days.Add(($"Matchday {r}", ms[0].Date, ms)); }
                // Championship: lig maçlarının ardından play-off günleri (kurulduysa) — her ayak ayrı gün, final tek maç
                var po = Playoff;
                if (_kind == CompetitionKind.Championship && po != null)
                    foreach (var g in po.AllMatches.GroupBy(m => m.Date.Date).OrderBy(g => g.Key)) { var ms = g.ToList(); days.Add((EuroCompetition.MatchLabel(ms[0]), g.Key, ms)); }
            }
            else
            {
                for (int md = 1; md <= EuroCompetition.LeagueMatchdays; md++) { var ms = comp.League.Where(m => m.Round == md).ToList(); days.Add(($"League phase · Matchday {md}", ms[0].Date, ms)); }
                foreach (var rd in comp.Rounds)
                {
                    var first = rd.Ties.Select(t => t.First).Where(m => m != null).ToList();
                    var second = rd.Ties.Select(t => t.Second).Where(m => m != null).ToList();
                    if (first.Count > 0) days.Add((rd.Stage == EuroStage.Final ? "Final" : rd.Name + " · 1st leg", first[0].Date, first));
                    if (second.Count > 0) days.Add((rd.Name + " · 2nd leg", second[0].Date, second));
                }
            }
            if (days.Count == 0) { b.Add(Muted("No fixtures.")); return p; }
            int auto = days.FindIndex(d => d.matches.Any(m => !m.Played)); if (auto < 0) auto = days.Count - 1;
            int idx = _matchday > 0 ? Math.Min(_matchday - 1, days.Count - 1) : auto;
            var day = days[idx];

            var nav = new VisualElement(); nav.AddToClassList("row"); nav.style.alignItems = Align.Center; nav.style.marginBottom = 6;
            var title = new Label($"{day.date.ToString("dddd d MMMM yyyy", Ui)}"); title.AddToClassList("hdr-strong"); title.style.fontSize = 13; nav.Add(title);
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); nav.Add(spacer);
            var prev = new Button(() => { _matchday = idx; UIShell.Instance.Rebuild(); }) { text = "‹" }; prev.AddToClassList("tool-btn"); prev.SetEnabled(idx > 0); nav.Add(prev);
            var next = new Button(() => { _matchday = idx + 2; UIShell.Instance.Rebuild(); }) { text = "›" }; next.AddToClassList("tool-btn"); next.SetEnabled(idx < days.Count - 1); nav.Add(next);
            b.Add(nav);
            b.Add(Muted($"{day.title.ToUpperInvariant()} — KICK OFF {(IsLeagueKind ? "15:00" : "20:00")}"));
            var myClub = MyClub;
            foreach (var m in day.matches.OrderBy(m => myClub != null && (m.HomeClubId == myClub.Id || m.AwayClubId == myClub.Id) ? 0 : 1).ThenBy(m => LatestScoresPage.ListRank(World, m)).ThenBy(m => World.GetClub(m.HomeClubId)?.DisplayName))   // kendi maçım, insan menajerlerin maçları (her yarışmada), sonra ev sahibinin adına göre
            {
                var h = World.GetClub(m.HomeClubId); var a = World.GetClub(m.AwayClubId);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fx-row");
                var hl = ClubLogos.NameWithLogo(h, h?.DisplayName, 26, true, "fx-home"); Mark(hl.Q<Label>(), h); row.Add(hl);
                var sc = new Label(m.Played ? $"{m.HomeGoals} - {m.AwayGoals}{m.ResultNote}" : "v"); sc.AddToClassList("fx-score"); if (!m.Played) sc.AddToClassList("muted"); row.Add(sc);   // uzatma " aet", atışlar " (4-3 p)"
                var al = ClubLogos.NameWithLogo(a, a?.DisplayName, 26, false, "fx-away"); Mark(al.Q<Label>(), a); row.Add(al);
                b.Add(row);
            }
            return p;
        }

        // ---------- Sağ alt: oyuncu istatistikleri (maç motoruyla) ----------
        /// <summary>İstatistik türü: başlık, tam listedeki sütun başlığı, değer, biçim, en az puanlanmış maç (ortalama puan için 3); Total: tam listenin sonunda yarışmanın toplamı yazar (kartlar).</summary>
        private sealed class StatCat
        {
            public string Title, Col, Fmt; public Func<CompStats, double> F; public int MinRated; public bool Total;
            public StatCat(string title, string col, Func<CompStats, double> f, string fmt, int minRated, bool total = false) { Title = title; Col = col; F = f; Fmt = fmt; MinRated = minRated; Total = total; }
        }
        private static readonly StatCat[] Cats =
        {
            new StatCat("GOALS", "GLS", c => c.Goals, "0", 0), new StatCat("AVERAGE RATING", "AV RAT", c => c.AvgRating, "0.00", 3), new StatCat("ASSISTS", "AST", c => c.Assists, "0", 0),
            new StatCat("PLAYER OF THE MATCH", "POM", c => c.MotM, "0", 0), new StatCat("CLEAN SHEETS", "CS", c => c.CleanSheets, "0", 0), new StatCat("YELLOW CARDS", "YEL", c => c.Yellows, "0", 0, true),
            new StatCat("RED CARDS", "RED", c => c.Reds, "0", 0, true),
        };

        /// <summary>Kulübün bu yarışmadaki sezon toplamları (takım kutularının kaynağı — TeamTotalsNow): sayılan maç, şut, maç başına top yüzdelerinin toplamı, pas ve isabetli pas, kendi xG'si ve rakiplerinin ona karşı xG'si.</summary>
        private sealed class TeamTotals { public Core.Model.Club Club; public int P, Shots, PossGames, Passes, PassesOk; public double Poss, Xg, XgA; }
        /// <summary>Takım istatistiği türü: başlık, tam listedeki sütun başlığı, değer (kulübün sezon toplamlarından), biçim ve sonek ("%").</summary>
        private sealed class TeamCat
        {
            public string Title, Col, Fmt, Suffix; public Func<TeamTotals, double> F;
            public TeamCat(string title, string col, Func<TeamTotals, double> f, string fmt, string suffix) { Title = title; Col = col; F = f; Fmt = fmt; Suffix = suffix; }
        }
        /// <summary>Takım kutuları (FM'in takım istatistikleri), oyuncu kutularının ardından: top ortalaması · pas isabeti · maç başına şut · maç başına xG · maç başına rakiplerin xG'si (karar: xG'ler maç başınadır — sezon toplamı büyük ve maç sayısına bağlı görünüyordu).</summary>
        private static readonly TeamCat[] TeamCats =
        {
            new TeamCat("AVERAGE POSSESSION", "POSS", t => t.PossGames == 0 ? double.NaN : t.Poss / t.PossGames, "0", "%"), new TeamCat("PASS COMPLETION", "PASS %", t => t.Passes == 0 ? 0 : 100.0 * t.PassesOk / t.Passes, "0", "%"),
            new TeamCat("SHOTS PER GAME", "SH/G", t => t.P == 0 ? 0 : (double)t.Shots / t.P, "0.00", ""), new TeamCat("xG PER GAME", "xG/G", t => t.P == 0 ? 0 : t.Xg / t.P, "0.00", ""), new TeamCat("xG AGAINST PER GAME", "xGA/G", t => t.P == 0 ? 0 : t.XgA / t.P, "0.00", ""),
        };
        private static string TeamText(TeamCat cat, TeamTotals t) => cat.F(t).ToString(cat.Fmt, Ui) + cat.Suffix;

        /// <summary>Bu yarışmanın kulüplerinin sezon toplamları — yarışmanın oynanmış maçlarının MAÇ SONU ÖZETLERİNDEN (Match.Summary; oyuncu istatistikleriyle aynı maçlar: maçın yarışması bu yarışma).
        /// null = takım kutusu yok: arka plan liginin sayfasında (karar: o sayfada yalnız oyuncu kutuları) ve biten sezonda — arşivde özet yalnız insan kulüplerinin maçlarında kalır (SeasonArchive.Capture).</summary>
        private List<TeamTotals> TeamTotalsNow()
        {
            if (_season > 0 || _kind == CompetitionKind.League) return null;
            var by = new Dictionary<int, TeamTotals>();
            foreach (var m in World.MainMatches())
            {
                if (m.Competition != _kind || !m.Played || m.Summary == null) continue;
                for (int side = 0; side < 2; side++)
                {
                    int id = side == 0 ? m.HomeClubId : m.AwayClubId;
                    if (!by.TryGetValue(id, out var t)) { var c = World.GetClub(id); if (c == null) continue; by[id] = t = new TeamTotals { Club = c }; }
                    var own = m.Summary.Teams[side]; var opp = m.Summary.Teams[1 - side];
                    double possession = m.Summary.PossessionPercent(side);
                    if (possession >= 0) { t.Poss += possession; t.PossGames++; }
                    t.P++; t.Shots += own.Shots; t.Passes += own.Passes; t.PassesOk += own.PassesOk; t.Xg += own.Xg; t.XgA += opp.Xg;
                }
            }
            return by.Values.ToList();
        }

        /// <summary>Türün kulüp sırası: değer çoktan aza (xG AGAINST PER GAME'de de — en çok pozisyon veren üstte), eşitlikte ad. Sıra numarası yazılan değer eşitse paylaşılır (=2nd).</summary>
        private List<(TeamTotals t, int rank, bool tied)> RankedTeams(TeamCat cat, List<TeamTotals> totals)
        {
            var list = totals.Where(t => t.P > 0 && !double.IsNaN(cat.F(t))).OrderByDescending(t => cat.F(t)).ThenBy(t => t.Club.DisplayName, StringComparer.Ordinal).ToList();
            var res = new List<(TeamTotals, int, bool)>(list.Count);
            for (int i = 0, rank = 1; i < list.Count; i++)
            {
                string v = TeamText(cat, list[i]);
                if (i > 0 && v != TeamText(cat, list[i - 1])) rank = i + 1;
                bool tied = (i > 0 && v == TeamText(cat, list[i - 1])) || (i + 1 < list.Count && v == TeamText(cat, list[i + 1]));
                res.Add((list[i], rank, tied));
            }
            return res;
        }

        /// <summary>Bu yarışmada türün değeri olan bütün oyuncular, sıralı: değer (çoktan aza), eşitlikte daha az dakika, sonra ad. Sıra numarası eşit değerde paylaşılır (=3rd).
        /// Oyuncunun bugünkü kulübü gösterilir (sezon içinde kulüp değiştirdiyse yeni kulübü). Biten sezonda kaynak o sezonun arşividir (SeasonArchive.Players), kulüp sezonun son günündeki kulübü (StatClub).</summary>
        private List<(Player p, CompStats s, int rank, bool tied)> Ranked(StatCat cat)
        {
            int comp = (int)_kind; var a = Arch; var la = LeagueArch;
            var laClubs = la == null ? null : new HashSet<int>(la.Table.Select(r => r.ClubId));   // arka plan liginin biten sezonu: o sezon bu ligin kulüplerinde bitiren oyuncular
            var src = la != null ? World.ArchiveOf(_season).Players.Where(ps => laClubs.Contains(ps.ClubId)).Select(ps => (pl: World.GetPlayer(ps.PlayerId), s: ps.StatsIn(comp))).Where(x => x.pl != null)
                : a != null ? a.Players.Select(ps => (pl: World.GetPlayer(ps.PlayerId), s: ps.StatsIn(comp))).Where(x => x.pl != null)
                : _kind == CompetitionKind.League ? LeagueClubs.SelectMany(c => World.PlayersOf(c).Concat(World.YouthOf(c))).Select(pl => (pl: pl, s: pl.StatsIn(comp)))   // arka plan ligi: yalnız bu ligin kulüplerinin oyuncuları
                : World.Players.Select(pl => (pl: pl, s: pl.StatsIn(comp)));
            var list = src.Where(x => x.s != null && x.s.Rated >= cat.MinRated && cat.F(x.s) > 0)
                .OrderByDescending(x => cat.F(x.s)).ThenBy(x => x.s.Minutes).ThenBy(x => x.pl.Name).ToList();
            var res = new List<(Player, CompStats, int, bool)>(list.Count);
            for (int i = 0, rank = 1; i < list.Count; i++)
            {
                string v = cat.F(list[i].s).ToString(cat.Fmt);
                if (i > 0 && v != cat.F(list[i - 1].s).ToString(cat.Fmt)) rank = i + 1;
                bool tied = (i > 0 && v == cat.F(list[i - 1].s).ToString(cat.Fmt)) || (i + 1 < list.Count && v == cat.F(list[i + 1].s).ToString(cat.Fmt));
                res.Add((list[i].pl, list[i].s, rank, tied));
            }
            return res;
        }

        /// <summary>İstatistik satırındaki kulüp: süren sezonda oyuncunun bugünkü kulübü, biten sezonda o sezonun son günündeki kulübü (arşivden); kulüpsüzse null.</summary>
        private Core.Model.Club StatClub(Player pl)
        {
            var a = Arch ?? (LeagueArch != null ? World.ArchiveOf(_season) : null);
            if (a == null) return pl.ClubId.HasValue ? World.GetClub(pl.ClubId.Value) : null;
            var ps = a.Of(pl.Id); return ps != null && ps.ClubId >= 0 ? World.GetClub(ps.ClubId) : null;
        }

        /// <summary>STATS: üçer üçer dizilen kutular — önce OYUNCU kutuları, ardından TAKIM kutuları (on iki kutu, dört satır).
        /// Oyuncu kutuları: bu yarışmanın sezon ilk üçleri (oyuncu başına yarışma kaydı, Player.CompStats): gol, puan ortalaması (en az 3 puanlanmış maç), asist, maçın oyuncusu,
        /// gol yemeden biten maç, sarı kart, kırmızı kart — sıra · ad · kulüp (amblem + ad) · değer; satır tıklanınca oyuncu sayfası, kulüp adı tıklanınca kulüp sayfası.
        /// Takım kutuları (TeamCats; süren sezonda, arka plan ligi dışında — TeamTotalsNow): kulüplerin ilk üçü — sıra · amblem · kulüp · değer; satır tıklanınca kulüp sayfası.
        /// Kutunun başlığı tıklanınca o türün tam listesi açılır (ShowStatList / ShowTeamList).</summary>
        private VisualElement StatsPanel()
        {
            var p = Panel("STATS", out var b);
            var grid = new VisualElement(); grid.AddToClassList("row"); grid.style.flexWrap = Wrap.Wrap;
            bool any = false;
            void Box(string title, string tip, Action open, out VisualElement body)
            {
                var w = Widget(title, out body, 0f); w.style.width = Length.Percent(32); w.style.marginRight = 6; w.style.marginBottom = 6;
                var head = w.Q<Label>(className: "widget-title");
                if (head != null) { head.text = title + "  ›"; head.AddToClassList("link"); head.tooltip = tip; head.RegisterCallback<ClickEvent>(_ => open()); }
                grid.Add(w);
            }
            foreach (var cat in Cats)
            {
                var cc = cat;
                Box(cat.Title, $"All players — {cat.Title.ToLowerInvariant()} in the {Title}", () => ShowStatList(cc), out var body);
                var top = Ranked(cat).Take(3).ToList(); any |= top.Count > 0;
                for (int i = 0; i < 3; i++)
                {
                    if (i >= top.Count) { body.Add(Line($"{Ordinal(i + 1)}   —", "muted")); continue; }
                    var (pl, st, rank, tied) = top[i];
                    body.Add(StatRow(pl, (tied ? "=" : "") + Ordinal(rank), cat.F(st).ToString(cat.Fmt)));
                }
            }
            var totals = TeamTotalsNow();
            if (totals != null)
                foreach (var cat in TeamCats)
                {
                    var cc = cat;
                    Box(cat.Title, $"All clubs — {cat.Title.ToLowerInvariant()} in the {Title}", () => ShowTeamList(cc, totals), out var body);
                    var top = RankedTeams(cat, totals).Take(3).ToList(); any |= top.Count > 0;
                    for (int i = 0; i < 3; i++)
                    {
                        if (i >= top.Count) { body.Add(Line($"{Ordinal(i + 1)}   —", "muted")); continue; }
                        var (tt, rank, tied) = top[i];
                        body.Add(TeamRow(tt, (tied ? "=" : "") + Ordinal(rank), TeamText(cat, tt)));
                    }
                }
            b.Add(grid);
            if (!any && Arch == null && LeagueArch == null) b.Add(Muted("Statistics fill in as matches are played."));
            return p;
        }

        /// <summary>Özet satırı: sıra · oyuncu adı (kısalır) · kulüp amblemi + adı (kısalır) · değer. İnsan kulüpleri mor, kendi kulübüm kalın.</summary>
        private VisualElement StatRow(Player pl, string rank, string val)
        {
            var club = StatClub(pl);
            bool human = club?.IsHuman == true, mine = club != null && club.Id == MyClub.Id;
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("cs-row");
            var rk = new Label(rank); rk.AddToClassList("cs-rank"); row.Add(rk);
            var nm = new Label(pl.Name) { tooltip = pl.Name }; nm.AddToClassList("cs-name"); nm.EnableInClassList("human", human); nm.EnableInClassList("mine", mine); PlayerMenu.Attach(nm, pl); row.Add(nm);
            var cl = new VisualElement(); cl.AddToClassList("row"); cl.AddToClassList("cs-club");
            if (club != null) { var bd = ClubLogos.Badge(club, 16); bd.style.flexShrink = 0; bd.style.marginRight = 5; cl.Add(bd); }
            var cn = new Label(club?.DisplayName ?? "No club") { tooltip = club?.DisplayName }; cn.AddToClassList("cs-club-name"); cn.EnableInClassList("human", human); cl.Add(cn);
            if (club != null) { cn.AddToClassList("link"); var c0 = club; cn.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); UIShell.Instance.OpenClub(c0); }); }
            row.Add(cl);
            var v = new Label(val); v.AddToClassList("cs-val"); row.Add(v);
            var pp = pl; row.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.AttachArea(row, pp);   // satırın her yerinde sağ tık
            return row;
        }

        /// <summary>Takım kutusunun satırı: sıra · kulüp amblemi · kulüp adı (kısalır) · değer; tıklanınca kulübün sayfası. İnsan kulüpleri mor, kendi kulübüm kalın.</summary>
        private VisualElement TeamRow(TeamTotals t, string rank, string val)
        {
            var club = t.Club;
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("cs-row");
            var rk = new Label(rank); rk.AddToClassList("cs-rank"); row.Add(rk);
            var bd = ClubLogos.Badge(club, 16); bd.style.flexShrink = 0; bd.style.marginRight = 6; row.Add(bd);
            var nm = new Label(club.DisplayName) { tooltip = club.DisplayName }; nm.AddToClassList("cs-name"); nm.EnableInClassList("human", club.IsHuman); nm.EnableInClassList("mine", club.Id == MyClub.Id); row.Add(nm);
            var v = new Label(val); v.AddToClassList("cs-val"); row.Add(v);
            row.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(club));
            return row;
        }

        /// <summary>Tam takım listesinin satırı: sıra (değer sırasıyla, eşitlikte paylaşılır) ve özgün yeri (sıralama kaldırılınca geri döner).</summary>
        private sealed class TeamRowData { public TeamTotals T; public int Rank; public bool Tied; public int Idx; }
        /// <summary>Takım listesi penceresinin eni ve listenin en çok boyu (yalnız arayüz): POS 56 + CLUB (esner) + P 56 + değer 90; 24 kulüp kaydırmadan sığar.</summary>
        private const float TeamCardW = 560f, TeamListMaxH = 700f;

        /// <summary>Tam takım listesi penceresi (takım kutusunun başlığı tıklanınca): bu yarışmada maçı sayılan bütün kulüpler — POS (eşitlikte paylaşılır) · CLUB (amblem + ad) · P (sayılan maç) · değer.
        /// Sütun başlığına tıklayınca o sütuna göre sıralanır (sıra numarası kulüpte kalır); satır tıklanınca pencere kapanır, kulübün sayfası açılır. Esc / dışarı tık / CLOSE kapatır.</summary>
        private void ShowTeamList(TeamCat cat, List<TeamTotals> totals)
        {
            var rows = RankedTeams(cat, totals).Select((r, i) => new TeamRowData { T = r.t, Rank = r.rank, Tied = r.tied, Idx = i }).ToList();
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("cs-card"); card.style.width = TeamCardW;
            var t = new Label($"{cat.Title} — {Title.ToUpperInvariant()}"); t.AddToClassList("modal-title"); t.style.alignSelf = Align.Center; card.Add(t);
            var sub = new Label(rows.Count == 0 ? "Nobody yet — statistics fill in as matches are played." : $"{rows.Count} club{(rows.Count == 1 ? "" : "s")} this season · click a column to sort · click a club for its page");
            sub.AddToClassList("cs-sub"); card.Add(sub);
            if (rows.Count > 0)
            {
                var cols = new Columns();
                void Col(string cname, string title, float w, Func<TeamRowData, string> f, bool bold = false)
                {
                    var c = new Column { name = cname, title = title, width = w, sortable = true };
                    SquadPage.Header(c, true);
                    c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("num"); if (bold) l.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold; return l; };
                    c.bindCell = (e, i) => { ((Label)e).text = f(rows[i]); };
                    cols.Add(c);
                }
                Col("pos", "POS", 56, r => (r.Tied ? "=" : "") + Ordinal(r.Rank));
                {
                    var c = new Column { name = "club", title = "CLUB", width = 280, sortable = true, stretchable = true };
                    SquadPage.Header(c, false);
                    c.makeCell = ClubLogos.TeamCell;
                    c.bindCell = (e, i) =>
                    {
                        var club = rows[i].T.Club; ClubLogos.Bind(e, club, club.DisplayName);
                        e.EnableInClassList("human", club.IsHuman); e.EnableInClassList("mine", club.Id == MyClub.Id);
                    };
                    cols.Add(c);
                }
                Col("p", "P", 56, r => r.T.P.ToString());
                Col("val", cat.Col, 90, r => TeamText(cat, r.T), true);
                // Sıralama anahtarları (sütun adı → anahtar); eşitlikte özgün sıra
                var keys = new Dictionary<string, Func<TeamRowData, IComparable>>
                {
                    ["pos"] = r => r.Idx,
                    ["club"] = r => r.T.Club.DisplayName,
                    ["p"] = r => r.T.P,
                    ["val"] = r => cat.F(r.T),
                };
                var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 27, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly, selectionType = SelectionType.Single, sortingMode = ColumnSortingMode.Custom };
                lv.columnSortingChanged += () =>
                {
                    var d = lv.sortedColumns.FirstOrDefault();
                    List<TeamRowData> sorted;
                    if (d == null || !keys.TryGetValue(d.columnName, out var key)) sorted = rows.OrderBy(r => r.Idx).ToList();   // sıralama kaldırıldı → değer sırası
                    else sorted = d.direction == SortDirection.Descending ? rows.OrderByDescending(key).ThenBy(r => r.Idx).ToList() : rows.OrderBy(key).ThenBy(r => r.Idx).ToList();
                    rows.Clear(); rows.AddRange(sorted); lv.ClearSelection(); lv.RefreshItems();
                };
                SquadPage.FixHeader(lv);
                lv.style.height = Math.Min(TeamListMaxH, 27 * rows.Count + 28 + 6);
                lv.selectionChanged += objs =>
                {
                    if (lv.selectedIndex < 0 || lv.selectedIndex >= rows.Count) return;
                    var club = rows[lv.selectedIndex].T.Club;
                    lv.schedule.Execute(() => { UIShell.Instance.CloseModal(); UIShell.Instance.OpenClub(club); });
                };
                card.Add(lv);
            }
            var act = new VisualElement(); act.AddToClassList("row"); act.AddToClassList("modal-actions"); act.style.marginTop = 14;
            var cb = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; cb.AddToClassList("setup-btn"); cb.AddToClassList("compact"); act.Add(cb);
            card.Add(act);
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>Tam listenin satırı: sıra (değer sırasıyla, eşitlikte paylaşılır) ve özgün yeri (sıralama kaldırılınca geri döner).</summary>
        private sealed class StatRowData { public Player P; public CompStats S; public int Rank; public bool Tied; public int Idx; }
        /// <summary>Kart listesinin takım görünümündeki satır: kulüp, toplam, sıra (eşitlikte paylaşılır).</summary>
        private sealed class TeamCardRow { public Core.Model.Club Club; public double V; public int Rank; public bool Tied; public int Idx; }
        private static bool s_cardsPerTeam;   // kart listelerinde SHOW PER TEAM işareti (yalnız arayüz; pencere kapanıp açılınca korunur)
        private const int StatListMax = 100;

        /// <summary>Tam liste penceresi (özet kutusunun başlığı tıklanınca): bu yarışmada türün değeri olan oyuncuların ilk 100'ü — POS (eşitlikte paylaşılır, "=3rd") · PLAYER · CLUB (amblem + ad) ·
        /// APPS (ilk 11 (yedekten)) · gol listesinde MIN/G (gol başına dakika) · değer; sarı ve kırmızı kart listesinin sonunda TOTAL (yarışmanın toplamı). Sütun başlığına tıklayınca o sütuna göre sıralanır (ilk tık / ikinci tık yön değiştirir; sıra numarası oyuncuda kalır);
        /// satır tıklanınca pencere kapanır, oyuncu sayfası açılır. Esc / dışarı tık / CLOSE kapatır.
        /// Sarı ve kırmızı kart listesinde SHOW PER TEAM kutusu (karar): işaretliyken liste kulüp başınadır — POS · CLUB · toplam (bütün oyuncuların kartları satırdaki kulübüne yazılır — StatClub; toplam TOTAL ile aynı),
        /// sütunlar sıralanır, satır tıklanınca kulüp sayfası açılır.</summary>
        private void ShowStatList(StatCat cat)
        {
            var all = Ranked(cat);
            var rows = all.Take(StatListMax).Select((r, i) => new StatRowData { P = r.p, S = r.s, Rank = r.rank, Tied = r.tied, Idx = i }).ToList();
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("cs-card");
            var arch = Arch ?? (LeagueArch != null ? World.ArchiveOf(_season) : null);
            var t = new Label($"{cat.Title} — {Title.ToUpperInvariant()}{(arch != null ? " " + arch.Label : "")}"); t.AddToClassList("modal-title"); t.style.alignSelf = Align.Center; card.Add(t);
            string count = all.Count > StatListMax ? $"Top {StatListMax} of {all.Count} players" : $"{all.Count} player{(all.Count == 1 ? "" : "s")}";
            var sub = new Label(all.Count == 0 ? (arch != null ? "Nobody." : "Nobody yet — statistics fill in as matches are played.") : $"{count} {(arch != null ? "in " + arch.Label : "this season")}{(cat.MinRated > 0 ? $" · at least {cat.MinRated} rated matches" : "")} · click a column to sort · click a player for his profile");
            sub.AddToClassList("cs-sub"); card.Add(sub);
            string playersSub = sub.text;
            var body = new VisualElement();   // liste: oyuncular ya da (kart listelerinde, SHOW PER TEAM işaretliyken) kulüpler
            if (cat.Total && all.Count > 0)
            {   // kartlar: takım bazında görünüm (karar) — işaret pencere kapanıp açılınca korunur
                var per = new Toggle { text = "Show per team", value = s_cardsPerTeam }; per.AddToClassList("setup-toggle"); per.AddToClassList("tc-hide"); per.style.alignSelf = Align.FlexStart; per.style.marginLeft = 0; per.style.marginBottom = 6;
                per.RegisterValueChangedCallback(e => { s_cardsPerTeam = e.newValue; body.Clear(); if (s_cardsPerTeam) TeamsView(); else PlayersView(); });
                card.Add(per);
            }
            card.Add(body);
            void TeamsView()
            {
                // Kulüp başına toplam: listedeki bütün oyuncuların (ilk 100'le sınırlı değil) değeri, satırdaki kulübüne (StatClub — süren sezonda bugünkü kulübü) yazılır; toplam TOTAL satırıyla aynıdır
                var by = new Dictionary<int, (Core.Model.Club c, double v)>();
                foreach (var x in all) { var c = StatClub(x.p); if (c == null) continue; by[c.Id] = (c, (by.TryGetValue(c.Id, out var cur) ? cur.v : 0) + cat.F(x.s)); }
                var list = by.Values.OrderByDescending(x => x.v).ThenBy(x => x.c.DisplayName, StringComparer.Ordinal).ToList();
                var trows = new List<TeamCardRow>(list.Count);
                for (int i = 0, rank = 1; i < list.Count; i++)
                {
                    if (i > 0 && list[i].v != list[i - 1].v) rank = i + 1;
                    bool tied = (i > 0 && list[i].v == list[i - 1].v) || (i + 1 < list.Count && list[i].v == list[i + 1].v);
                    trows.Add(new TeamCardRow { Club = list[i].c, V = list[i].v, Rank = rank, Tied = tied, Idx = i });
                }
                sub.text = $"{trows.Count} club{(trows.Count == 1 ? "" : "s")} {(arch != null ? "in " + arch.Label : "this season")} · click a column to sort · click a club for its page";
                var cols = new Columns();
                {
                    var c = new Column { name = "pos", title = "POS", width = 56, sortable = true }; SquadPage.Header(c, true);
                    c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("num"); return l; };
                    c.bindCell = (e, i) => ((Label)e).text = (trows[i].Tied ? "=" : "") + Ordinal(trows[i].Rank);
                    cols.Add(c);
                }
                {
                    var c = new Column { name = "club", title = "CLUB", width = 480, sortable = true }; SquadPage.Header(c, false);
                    c.makeCell = ClubLogos.TeamCell;
                    c.bindCell = (e, i) => { var club = trows[i].Club; ClubLogos.Bind(e, club, club.DisplayName); e.EnableInClassList("human", club.IsHuman); e.EnableInClassList("mine", club.Id == MyClub.Id); };
                    cols.Add(c);
                }
                {
                    var c = new Column { name = "val", title = cat.Col, width = 66, sortable = true }; SquadPage.Header(c, true);
                    c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("num"); l.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold; return l; };
                    c.bindCell = (e, i) => ((Label)e).text = trows[i].V.ToString(cat.Fmt);
                    cols.Add(c);
                }
                var tkeys = new Dictionary<string, Func<TeamCardRow, IComparable>> { ["pos"] = r => r.Idx, ["club"] = r => r.Club.DisplayName, ["val"] = r => r.V };
                var tlv = new MultiColumnListView(cols) { itemsSource = trows, fixedItemHeight = 27, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly, selectionType = SelectionType.Single, sortingMode = ColumnSortingMode.Custom };
                tlv.columnSortingChanged += () =>
                {
                    var d = tlv.sortedColumns.FirstOrDefault();
                    List<TeamCardRow> sorted;
                    if (d == null || !tkeys.TryGetValue(d.columnName, out var key)) sorted = trows.OrderBy(r => r.Idx).ToList();
                    else sorted = d.direction == SortDirection.Descending ? trows.OrderByDescending(key).ThenBy(r => r.Idx).ToList() : trows.OrderBy(key).ThenBy(r => r.Idx).ToList();
                    trows.Clear(); trows.AddRange(sorted); tlv.ClearSelection(); tlv.RefreshItems();
                };
                SquadPage.FixHeader(tlv);
                tlv.style.height = Math.Min(540, 27 * trows.Count + 28 + 6);
                tlv.selectionChanged += objs =>
                {
                    if (tlv.selectedIndex < 0 || tlv.selectedIndex >= trows.Count) return;
                    var club = trows[tlv.selectedIndex].Club;
                    tlv.schedule.Execute(() => { UIShell.Instance.CloseModal(); UIShell.Instance.OpenClub(club); });
                };
                body.Add(tlv);
            }
            void PlayersView()
            {
                sub.text = playersSub;
                if (rows.Count == 0) return;
                Core.Model.Club ClubOf(StatRowData r) => StatClub(r.P);
                var cols = new Columns();
                void Col(string cname, string title, float w, Func<StatRowData, string> f, bool center = true, bool bold = false)
                {
                    var c = new Column { name = cname, title = title, width = w, sortable = true };
                    SquadPage.Header(c, center);
                    c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); if (bold) l.style.unityFontStyleAndWeight = UnityEngine.FontStyle.Bold; if (cname == "player") PlayerMenu.AttachCell(l); return l; };
                    c.bindCell = (e, i) =>
                    {
                        var l = (Label)e; var r = rows[i]; l.text = f(r); l.userData = r.P;
                        var club = ClubOf(r);
                        l.EnableInClassList("human", club?.IsHuman == true && cname == "player"); l.EnableInClassList("mine", club != null && club.Id == MyClub.Id && cname == "player");
                    };
                    cols.Add(c);
                }
                Col("pos", "POS", 56, r => (r.Tied ? "=" : "") + Ordinal(r.Rank));
                Col("player", "PLAYER", 250, r => r.P.Name, false);
                {
                    var c = new Column { name = "club", title = "CLUB", width = 230, sortable = true };
                    SquadPage.Header(c, false);
                    c.makeCell = ClubLogos.TeamCell;
                    c.bindCell = (e, i) =>
                    {
                        var club = ClubOf(rows[i]); ClubLogos.Bind(e, club, club?.DisplayName ?? "No club");
                        e.EnableInClassList("human", club?.IsHuman == true); e.EnableInClassList("mine", club != null && club.Id == MyClub.Id);
                    };
                    cols.Add(c);
                }
                Col("apps", "APPS", 76, r => r.S.SubApps > 0 ? $"{r.S.Apps} ({r.S.SubApps})" : r.S.Apps.ToString());
                bool goals = cat.Col == "GLS";
                if (goals) Col("ming", "MIN/G", 66, r => r.S.Goals > 0 ? (r.S.Minutes / r.S.Goals).ToString() : "—");
                Col("val", cat.Col, 66, r => cat.F(r.S).ToString(cat.Fmt), true, true);

                // Sıralama anahtarları (sütun adı → anahtar); eşitlikte özgün sıra
                var keys = new Dictionary<string, Func<StatRowData, IComparable>>
                {
                    ["pos"] = r => r.Idx,
                    ["player"] = r => r.P.Name,
                    ["club"] = r => ClubOf(r)?.DisplayName ?? "",
                    ["apps"] = r => r.S.Played * 1000 + r.S.Apps,   // toplam maç, eşitlikte ilk 11
                    ["ming"] = r => r.S.Goals > 0 ? r.S.Minutes / r.S.Goals : int.MaxValue,
                    ["val"] = r => cat.F(r.S),
                };
                var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 27, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly, selectionType = SelectionType.Single, sortingMode = ColumnSortingMode.Custom };
                lv.columnSortingChanged += () =>
                {
                    var d = lv.sortedColumns.FirstOrDefault();
                    List<StatRowData> sorted;
                    if (d == null || !keys.TryGetValue(d.columnName, out var key)) sorted = rows.OrderBy(r => r.Idx).ToList();   // sıralama kaldırıldı → değer sırası
                    else sorted = d.direction == SortDirection.Descending ? rows.OrderByDescending(key).ThenBy(r => r.Idx).ToList() : rows.OrderBy(key).ThenBy(r => r.Idx).ToList();
                    rows.Clear(); rows.AddRange(sorted); lv.ClearSelection(); lv.RefreshItems();
                };
                SquadPage.FixHeader(lv);
                PlayerMenu.AttachList(lv, o => (o as StatRowData)?.P);   // satırın her yerinde sağ tık
                lv.style.height = Math.Min(540, 27 * rows.Count + 28 + 6);
                lv.selectionChanged += objs =>
                {
                    if (lv.selectedIndex < 0 || lv.selectedIndex >= rows.Count) return;
                    var pl = rows[lv.selectedIndex].P;
                    lv.schedule.Execute(() => { if (UIShell.Instance.PopupOpen) { lv.ClearSelection(); return; } UIShell.Instance.CloseModal(); OpenPlayer(pl); });   // ada sağ tıkta menü açık kalır
                };
                body.Add(lv);
            }
            if (cat.Total && s_cardsPerTeam && all.Count > 0) TeamsView(); else PlayersView();
            if (cat.Total && rows.Count > 0)
            {   // kartlar: listenin sonunda yarışmanın toplamı (listede görünmeyenler dâhil bütün oyuncular; iki görünümde de aynı)
                var tr = new VisualElement(); tr.AddToClassList("cs-list-total");
                var tl = new Label("TOTAL"); tl.AddToClassList("cs-total"); tr.Add(tl);
                var tv = new Label(all.Sum(x => cat.F(x.s)).ToString(cat.Fmt)); tv.AddToClassList("cs-total-val"); tr.Add(tv);
                if (27 * rows.Count + 34 > 540) tr.style.paddingRight = 12;   // liste kayıyorsa kaydırma çubuğu payı (yalnız arayüz)
                card.Add(tr);
            }
            var act = new VisualElement(); act.AddToClassList("row"); act.AddToClassList("modal-actions"); act.style.marginTop = 14;
            var cb = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; cb.AddToClassList("setup-btn"); cb.AddToClassList("compact"); act.Add(cb);
            card.Add(act);
            UIShell.Instance.ShowModal(card);
        }

        private static string Ordinal(int n) => n % 100 >= 11 && n % 100 <= 13 ? n + "th" : n % 10 == 1 ? n + "st" : n % 10 == 2 ? n + "nd" : n % 10 == 3 ? n + "rd" : n + "th";
    }
}
