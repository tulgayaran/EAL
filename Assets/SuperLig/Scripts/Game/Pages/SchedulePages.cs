using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>Schedule: Fixtures · Calendar (bkz. Şema 7).</summary>
    public sealed class SchedulePage : Page
    {
        public override string Id => "schedule";
        public override string Title => "Schedule";
        public override string Icon => "▦";
        public override IReadOnlyList<string> Tabs => new[] { "Fixtures", "Calendar" };

        public override VisualElement Build(string tab) => tab == "Calendar" ? Calendar() : Fixtures();

        /// <summary>Fikstür: lig + Avrupa + FA Cup tarih sırasıyla tek liste, AYA GÖRE bölümlü (ay başlığı satırı). Turnuva rozeti renkli (SL mavi, EL turuncu, CL lacivert,
        /// FA Cup yeşil, Championship gül) yalnızca alttaki lejantta; oynanmamış maçın satırı turnuvanın renginde tonlu, OYNANMIŞ MAÇIN SATIRI DOLGUSUZ (yazı sayfanın koyu zemininde — karar: renkli satırlar sıradaki maçtan başlar, sezonun neresinde olunduğu görülür);
        /// turnuva sütunu dolgusuz, açık renkli kalın yazı; H yeşil / A kırmızı; sonuç G/B/M yeşil / sarı / kırmızı; bugün ▶.</summary>
        private sealed class FxRow { public Match M; public string Header; }
        private static readonly string[] Classes = { "fx-sl", "fx-el", "fx-cl", "fx-fa", "fx-lc", "fx-cs", "fx-fr", "fx-ch", "past", "today", "win", "draw", "loss", "home", "away", "comp", "fx-month", "human" };

        private VisualElement Fixtures()
        {
            var root = new VisualElement(); root.AddToClassList("page");
            FillFixtures(root, World, MyClub, ShowFriendlyDialog);
            return root;
        }

        /// <summary>
        /// Bir kulübün fikstür listesi — kendi Schedule sayfam ve başka kulübün sayfasındaki FIXTURES sekmesi (ClubSquadPage) aynı listeyi çizer: o kulübün bütün maçları
        /// (World.MatchesOf: lig / Championship, Avrupa, FA Cup, hazırlık), H / A ve G / B / M o kulübe göre, rakibe tıklayınca rakibin sayfası; oynanmış maçın satırında başka bir yere
        /// tıklayınca listenin sağında maç özeti paneli (maç sonu sayıları ve oyuncu puanları — MatchPage.BuildSummaryPanel). <paramref name="arrangeFriendly"/>
        /// yalnız kendi kulübümde verilir: ARRANGE FRIENDLY düğmesi çıkar ve lejant sabittir; başka kulüpte lejant yalnız o kulübün oynadığı turnuvaları gösterir.
        /// </summary>
        internal static void FillFixtures(VisualElement root, World world, Club club, Action arrangeFriendly = null)
        {
            var today = world.Calendar.Today.Date;
            // lig + Avrupa + FA Cup, tarih sırasıyla; arka plan liginde son yayımdan sonra oynanmış maç oynanmamış görünür (League.Shown — yerine oynanmamış kopyası)
            // lig fikstürü açıklanmadıysa (draft sürüyor ya da "fixtures released" haberi gelmedi — GameSession.FixturesOut) lig maçları listede yoktur: liste haberle dolar
            var gbs = GameBootstrap.Instance; var shown = gbs?.Session != null ? gbs.Session.ShownMatchesOf(gbs.LocalSeat, club.Id) : world.MatchesOf(club.Id);
            var matches = shown.Select(m => !m.Played || League.Shown(m, today) ? m : new Match { Round = m.Round, Leg = m.Leg, Date = m.Date, HomeClubId = m.HomeClubId, AwayClubId = m.AwayClubId, Competition = m.Competition }).ToList();
            if (matches.Count == 0 && arrangeFriendly == null) { root.Add(Placeholder("No fixtures.")); return; }   // başka kulüp (kendi sayfamda boş liste de ARRANGE FRIENDLY ile çizilir)
            // Ay başlıkları
            var rows = new List<FxRow>();
            string lastMonth = null;
            foreach (var m in matches)
            {
                string mk = m.Date.ToString("MMMM yyyy", Ui).ToUpperInvariant();
                if (mk != lastMonth) { rows.Add(new FxRow { Header = mk }); lastMonth = mk; }
                rows.Add(new FxRow { M = m });
            }
            var cols = new Columns();
            Action<Match> openSummary = null;   // oynanmış maçın satırına (rakip hücresi dışında herhangi bir yere) tıklanınca: maç özeti paneli (aşağıda kurulur)
            bool Done(Match m) => m.Played || m.Date.Date < today;   // oynanmış (ya da günü geçmiş) maç: satırın turnuva rengi kalkar (.fx-cell.past)
            string CompClass(Match m) => m.Competition == CompetitionKind.SuperLig ? "fx-sl" : m.Competition == CompetitionKind.Championship || m.Competition == CompetitionKind.League ? "fx-ch" : m.Competition == CompetitionKind.EuropaLeague ? "fx-el" : m.Competition == CompetitionKind.ChampionsLeague ? "fx-cl" : m.Competition == CompetitionKind.Friendly ? "fx-fr" : m.Competition == CompetitionKind.LeagueCup ? "fx-lc" : m.Competition == CompetitionKind.CommunityShield ? "fx-cs" : "fx-fa";
            void Col(string name, string title, float w, Func<Match, string> f, bool center = false, Action<Label, Match> style = null, bool headerText = false)
            {
                var c = new Column { name = name, title = title, width = w };
                SquadPage.Header(c, center);
                c.makeCell = () =>
                {
                    var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("fx-cell"); if (center) l.AddToClassList("num");
                    l.RegisterCallback<ClickEvent>(_ => { if (l.userData is Match mm && mm.Played) openSummary?.Invoke(mm); });   // oynanmış maç: maç özeti paneli
                    return l;
                };
                c.bindCell = (e, i) =>
                {
                    var l = (Label)e; var r = rows[i];
                    foreach (var k in Classes) l.RemoveFromClassList(k);
                    l.userData = r.M;
                    if (r.Header != null) { l.text = headerText ? r.Header : ""; l.AddToClassList("fx-month"); return; }
                    var m = r.M; l.text = f(m);
                    l.AddToClassList(CompClass(m));
                    if (Done(m)) l.AddToClassList("past"); if (m.Date.Date == today) l.AddToClassList("today");
                    style?.Invoke(l, m);
                };
                cols.Add(c);
            }
            Col("date", "DATE", 150, m => (m.Date.Date == today ? "▶ " : "") + m.Date.ToString("ddd dd MMM", Ui), false, null, true);
            Col("time", "TIME", 56, m => m.IsLeague || m.Competition == CompetitionKind.Championship || m.Competition == CompetitionKind.League || m.Competition == CompetitionKind.Friendly ? "15:00" : "20:00", true);
            {
                // Rakip: küçük amblem + ad; insan rakip mor; satır zemini turnuva rengi; tıklanınca rakibin kulüp sayfası
                var c = new Column { name = "opp", title = "OPPOSITION", width = 230 };
                SquadPage.Header(c, false);
                c.makeCell = () =>
                {
                    var e = ClubLogos.TeamCell(); e.AddToClassList("fx-cell"); e.AddToClassList("link"); e.pickingMode = PickingMode.Position;
                    e.RegisterCallback<ClickEvent>(ev => { if (e.userData is Club cc) { ev.StopPropagation(); UIShell.Instance.OpenClub(cc); } });
                    return e;
                };
                c.bindCell = (e, i) =>
                {
                    var r = rows[i];
                    foreach (var k in Classes) e.RemoveFromClassList(k);
                    e.userData = null;
                    if (r.Header != null) { ClubLogos.Bind(e, null, ""); e.AddToClassList("fx-month"); return; }
                    var m = r.M; var opp = world.GetClub(m.HomeClubId == club.Id ? m.AwayClubId : m.HomeClubId);
                    ClubLogos.Bind(e, opp); e.userData = opp;
                    e.AddToClassList(CompClass(m));
                    if (Done(m)) e.AddToClassList("past"); if (m.Date.Date == today) e.AddToClassList("today");
                    if (opp?.IsHuman == true) e.AddToClassList("human");
                };
                cols.Add(c);
            }
            Col("venue", "VENUE", 56, m => m.HomeClubId == club.Id ? "H" : "A", true, (l, m) => l.AddToClassList(m.HomeClubId == club.Id ? "home" : "away"));
            Col("res", "RESULT", 110, m => m.Played ? $"{m.HomeGoals} - {m.AwayGoals}{m.ResultNote}" : "", true, (l, m) =>   // uzatma " aet", atışlar " (4-3 p)"
            {
                if (!m.Played) return;
                int my = m.HomeClubId == club.Id ? m.HomeGoals : m.AwayGoals, opp = m.HomeClubId == club.Id ? m.AwayGoals : m.HomeGoals;
                l.AddToClassList(my > opp ? "win" : my == opp ? "draw" : "loss");
            });
            {
                // Yarışma: yazısız logo (16 px, beyaz — satır zemini yarışmanın renginde) + ad, SOLA YASLI: bütün yarışmalarda (kupalar dâhil) logo ve ad aynı yerden başlar; logosu olmayan yarışmada
                // (Championship, hazırlık maçı) logo yuvası boş kalır — adlar hizalı
                var c = new Column { name = "comp", title = "COMPETITION", width = 170 };
                SquadPage.Header(c, false);
                c.makeCell = () =>
                {
                    var e = new VisualElement(); e.AddToClassList("cell"); e.AddToClassList("fx-cell"); e.AddToClassList("fx-comp-cell");
                    var ic = new Image { scaleMode = UnityEngine.ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore }; ic.AddToClassList("fx-comp-logo"); e.Add(ic);
                    var l = new Label { pickingMode = PickingMode.Ignore }; l.AddToClassList("fx-comp-text"); e.Add(l);
                    e.RegisterCallback<ClickEvent>(_ => { if (e.userData is Match mm && mm.Played) openSummary?.Invoke(mm); });   // oynanmış maç: maç özeti paneli
                    return e;
                };
                c.bindCell = (e, i) =>
                {
                    var r = rows[i]; var ic = (Image)e[0]; var l = (Label)e[1];
                    foreach (var k in Classes) e.RemoveFromClassList(k);
                    e.userData = r.M;
                    if (r.Header != null) { e.AddToClassList("fx-month"); l.text = ""; ic.image = null; ic.style.display = DisplayStyle.None; return; }   // ay başlığı satırı: yuva da yok
                    var m = r.M; l.text = EuroCompetition.KindName(m.Competition).ToUpperInvariant();
                    var tex = CompLogos.Tex(m.Competition, false, true); ic.image = tex; ic.style.display = DisplayStyle.Flex; ic.style.visibility = tex != null ? Visibility.Visible : Visibility.Hidden;   // logo yuvası hep yerinde (logosuzda görünmez): ad hep aynı x'ten başlar
                    e.AddToClassList("comp"); e.AddToClassList(CompClass(m));
                    if (Done(m)) e.AddToClassList("past"); if (m.Date.Date == today) e.AddToClassList("today");
                };
                cols.Add(c);
            }
            Col("round", "ROUND", 220, m => EuroCompetition.MatchLabel(m));
            var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 30, showAlternatingRowBackgrounds = AlternatingRowBackground.None };
            SquadPage.FixHeader(lv);
            lv.style.flexGrow = 1;
            // Sıradaki maçın ayına kaydır
            int first = rows.FindIndex(r => r.M != null && r.M.Date.Date >= today);
            if (first > 0) { int hdr = rows.FindLastIndex(first, r => r.Header != null); lv.schedule.Execute(() => lv.ScrollToItem(Math.Max(0, hdr))).ExecuteLater(50); }
            // Liste + maç özeti paneli yan yana: oynanmış maçın satırına tıklanınca sağda açılır (MatchPage.BuildSummaryPanel — skor, golcüler, maç sonu çubukları, oyuncu tabloları), CLOSE kapatır; başka satıra tıklanınca o maça geçer
            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1; body.style.minHeight = 0; body.style.alignItems = Align.Stretch;
            lv.style.flexBasis = 0; lv.style.minWidth = 0;
            body.Add(lv);
            var side = new VisualElement(); side.AddToClassList("fx-side-host"); side.style.display = DisplayStyle.None; body.Add(side);
            openSummary = m => { side.Clear(); side.Add(MatchPage.BuildSummaryPanel(world, m, () => { side.Clear(); side.style.display = DisplayStyle.None; })); side.style.display = DisplayStyle.Flex; };
            root.Add(body);
            // Lejant: kendi sayfamda sabit (Premier League · Europa League · Champions League · FA Cup · Carabao Cup · Friendly; Community Shield yalnız oynuyorsam); başka kulüpte yalnız o kulübün oynadığı turnuvalar (Championship kulübünde CHAMPIONSHIP)
            bool mine = arrangeFriendly != null;
            var legend = new VisualElement(); legend.AddToClassList("row"); legend.style.marginTop = 6; legend.style.alignItems = Align.Center;
            foreach (var (kind, txt, cls) in new[] { (CompetitionKind.SuperLig, "PREMIER LEAGUE", "fx-sl"), (CompetitionKind.Championship, "CHAMPIONSHIP", "fx-ch"), (CompetitionKind.League, (world.LeagueOf(club.Id)?.Name ?? "League").ToUpperInvariant(), "fx-ch"), (CompetitionKind.EuropaLeague, "EUROPA LEAGUE", "fx-el"), (CompetitionKind.ChampionsLeague, "CHAMPIONS LEAGUE", "fx-cl"), (CompetitionKind.FaCup, "FA CUP", "fx-fa"), (CompetitionKind.LeagueCup, "CARABAO CUP", "fx-lc"), (CompetitionKind.CommunityShield, "COMMUNITY SHIELD", "fx-cs"), (CompetitionKind.Friendly, "FRIENDLY", "fx-fr") })
            {
                if (mine && kind != CompetitionKind.CommunityShield ? kind == CompetitionKind.Championship : !matches.Any(m => m.Competition == kind)) continue;   // Community Shield: kendi sayfamda da yalnız oynuyorsam
                var lic = CompLogos.Icon(kind, 13);   // lejant: yarışmanın logosu (beyaz) + adı; logosuz yarışmada yalnız ad
                if (lic == null) { var b = new Label(txt); b.AddToClassList("fx-legend"); b.AddToClassList(cls); legend.Add(b); }
                else { var bx = new VisualElement(); bx.AddToClassList("fx-legend"); bx.AddToClassList(cls); bx.AddToClassList("fx-legend-logo"); lic.style.marginRight = 5; bx.Add(lic); var bl = new Label(txt); bl.AddToClassList("fx-legend-text"); bx.Add(bl); legend.Add(bx); }
            }
            if (mine)
            {
                var sp = new VisualElement(); sp.AddToClassList("grow"); legend.Add(sp);
                var arrange = new Button(arrangeFriendly) { text = "ARRANGE FRIENDLY  ▶", tooltip = "Pick an opponent and a free date" }; arrange.AddToClassList("setup-btn"); arrange.AddToClassList("compact"); legend.Add(arrange);
            }
            root.Add(legend);
        }

        // ---------- Hazırlık maçı penceresi ----------
        private int _frOppId = -1; private int _frDay = -1; private bool _frHome = true; private string _frSearch = "";

        /// <summary>ARRANGE A FRIENDLY: solda rakip listesi — arama kutusu boşken karışık güçte 30 aday (güne göre sabit liste), yazınca bütün çağrılabilir kulüpler
        /// (Friendlies.Eligible: insan menajerin kulübü değil, 11'ini çıkarabiliyor; Premier League dahil). Arama kulüp adında, liginde ve ülkesinde yapılır (aksan / büyük-küçük harf
        /// duyarsız, PlayerSearch.Normalize; boşlukla ayrılan her parça geçmeli); sıra: parça adın kelimesine eşit / kelime başında / adın içinde / yalnız lig-ülkede, sonra güçlüden
        /// zayıfa. Seçim kulüp kimliğiyle tutulur (arama değişse de kalır). Sağda tarih (yarından itibaren 90 gün, maç günleri hariç), HOME/AWAY, ARRANGE; altta ayarlanmış hazırlık
        /// maçları (iptal ✕). Yardımcı antrenörün sezon öncesi maçları gelen kutusundaki Yes/No sorusuyla ayarlanır (GameSession.Ask).</summary>
        private void ShowFriendlyDialog()
        {
            var club = MyClub; var today = World.Calendar.Today.Date;
            var cands = Friendlies.CandidatesFor(World, club, World.Calendar.DayIndex * 31 + club.Id);
            // Arama havuzu pencere açılınca bir kez kurulur: normalize ad ve kelimeleri, lig + ülke, Best XI
            var pool = World.Clubs.Where(c => Friendlies.Eligible(World, club, c)).Select(c =>
            {
                string n = SuperLig.Core.Data.PlayerSearch.Normalize(c.Name + (c.DisplayName != c.Name ? " " + c.DisplayName : ""));   // ekrandaki kısa adla da bulunur
                return (club: c, name: n, words: n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), where: SuperLig.Core.Data.PlayerSearch.Normalize($"{c.LeagueName} {c.Country}"), best: c.Best11(World));
            }).ToList();
            List<Club> Search(string q)
            {
                var tokens = SuperLig.Core.Data.PlayerSearch.Tokens(q);
                if (tokens.Length == 0) return cands;
                var hits = new List<(Club c, int score, double best)>();
                foreach (var e in pool)
                {
                    int score = 0; bool ok = true;
                    foreach (var tk in tokens)
                    {
                        int sc = -1;   // 3 kelimeye eşit · 2 kelime başında · 1 adın içinde · 0 yalnız lig / ülkede
                        foreach (var w in e.words) { if (w == tk) { sc = 3; break; } if (w.StartsWith(tk, StringComparison.Ordinal)) sc = Math.Max(sc, 2); }
                        if (sc < 0 && e.name.IndexOf(tk, StringComparison.Ordinal) >= 0) sc = 1;
                        if (sc < 0 && e.where.IndexOf(tk, StringComparison.Ordinal) >= 0) sc = 0;
                        if (sc < 0) { ok = false; break; }
                        score += sc;
                    }
                    if (ok) hits.Add((e.club, score, e.best));
                }
                return hits.OrderByDescending(h => h.score).ThenByDescending(h => h.best).ThenBy(h => h.c.DisplayName, StringComparer.Ordinal).Select(h => h.c).ToList();
            }
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide"); card.style.width = 860;
            var t = new Label("ARRANGE A FRIENDLY"); t.AddToClassList("modal-title"); t.style.alignSelf = Align.Center; card.Add(t);
            var body = new VisualElement(); body.AddToClassList("row"); body.style.alignItems = Align.FlexStart;

            // Sol: rakipler — başlık, arama kutusu (boşken günün 30 adayı) ve liste (ListView: arama yüzlerce kulüp döndürebilir, yalnız görünen satırlar kurulur)
            var left = new VisualElement(); left.style.flexGrow = 1; left.style.flexBasis = 0; left.style.marginRight = 16;
            var head = Line("", "tiny-title"); left.Add(head);
            var srow = new VisualElement(); srow.AddToClassList("row"); srow.style.alignItems = Align.Center; srow.style.marginBottom = 6;
            srow.Add(new Label("Search all clubs") { pickingMode = PickingMode.Ignore });
            var search = new TextField { value = _frSearch, tooltip = "Club name, league or country" }; search.AddToClassList("draft-search");
            search.style.width = StyleKeyword.Auto; search.style.flexGrow = 1; search.style.marginRight = 0; srow.Add(search);
            left.Add(srow);
            var shown = new List<Club>();
            Label status = null; Button arrangeBtn = null; Label pick = null;
            var list = new ListView { itemsSource = shown, fixedItemHeight = 34, selectionType = SelectionType.None };
            list.style.height = 328; list.AddToClassList("fr-list");
            list.makeItem = () =>
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fr-row"); row.style.alignItems = Align.Center;
                var badge = new VisualElement { pickingMode = PickingMode.Ignore }; badge.style.width = 26; badge.style.height = 26; badge.style.marginRight = 8; badge.style.flexShrink = 0; row.Add(badge);
                var name = new Label(); name.AddToClassList("fr-name"); row.Add(name);
                var where = new Label(); where.AddToClassList("fr-where"); row.Add(where);
                var str = new Label(); str.AddToClassList("fr-str"); row.Add(str);
                row.RegisterCallback<ClickEvent>(_ => { if (row.userData is Club c) { _frOppId = c.Id; list.RefreshItems(); RefreshSel(); } });
                return row;
            };
            list.bindItem = (v, i) =>
            {
                var c = shown[i]; v.userData = c;
                v[0].Clear(); v[0].Add(ClubLogos.Badge(c, 26, 8));
                ((Label)v[1]).text = c.DisplayName;
                ((Label)v[2]).text = $"{c.Country} · {c.LeagueName}";
                var (lbl, lvl) = Friendlies.Strength(World, club, c);   // bize göre: Much stronger … Much weaker
                var str = (Label)v[3]; str.text = lbl; str.style.color = lvl > 0 ? AttrHigh : lvl == 0 ? AttrMid : AttrLow;
                str.tooltip = "";   // güç yalnız sözle: Best XI rakamı gizlidir, ipucunda da yazılmaz
                v.EnableInClassList("selected", c.Id == _frOppId);
            };
            void Fill()
            {
                shown.Clear(); shown.AddRange(Search(_frSearch));
                bool q = SuperLig.Core.Data.PlayerSearch.Tokens(_frSearch).Length > 0;
                head.text = !q ? "OPPONENTS — 30 clubs of mixed strength, compared with your squad (a new list every day)"
                          : shown.Count == 0 ? "SEARCH — no club found" : $"SEARCH — {shown.Count} club{(shown.Count == 1 ? "" : "s")}";
                list.Rebuild();
                list.schedule.Execute(() => { if (shown.Count > 0) list.ScrollToItem(0); });
            }
            void RefreshSel()
            {
                var opp = _frOppId >= 0 ? World.GetClub(_frOppId) : null;
                pick.text = opp == null ? "Pick an opponent from the list" : $"{(_frHome ? "v" : "at")} {opp.DisplayName}";
                string err = opp == null ? "" : _frDay < 0 ? "Pick a date" : Friendlies.Validate(World, club, opp, World.Settings.SeasonStart.Date.AddDays(_frDay));
                status.text = err ?? ""; arrangeBtn.SetEnabled(opp != null && _frDay >= 0 && err == null);
            }
            search.RegisterValueChangedCallback(e => { _frSearch = e.newValue ?? ""; Fill(); });
            Fill();
            left.Add(list);
            body.Add(left);

            // Sağ: tarih, ev/deplasman, onay
            var right = new VisualElement(); right.style.width = 300; right.style.flexShrink = 0;
            right.Add(Line("DATE", "tiny-title"));
            var days = new List<int>(); var labels = new List<string>();
            var end = World.Calendar.Events.Where(e => e.Type == CalendarEventType.SeasonEnd).Select(e => e.Date.Date).DefaultIfEmpty(today.AddYears(1)).Min();
            for (int d = 1; d <= Friendlies.WindowDays; d++)
            {
                var date = today.AddDays(d); if (date >= end) break;
                if (World.MatchesOf(club.Id).Any(m => m.Date.Date == date)) continue;   // maç günleri listede yok
                days.Add(World.Calendar.DayIndex + d); labels.Add(date.ToString("ddd d MMM", Ui));
            }
            if (_frDay < 0 || !days.Contains(_frDay)) _frDay = days.Count > 0 ? days[0] : -1;
            var dd = new DropdownField(labels, Math.Max(0, days.IndexOf(_frDay))); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.style.width = 280;
            dd.RegisterValueChangedCallback(e => { int i = labels.IndexOf(e.newValue); _frDay = i >= 0 ? days[i] : -1; RefreshSel(); });
            right.Add(dd);
            right.Add(Muted("Free days only — your match days are left out. Kick off 15:00."));
            right.Add(Line("VENUE", "tiny-title"));
            var venue = new VisualElement(); venue.AddToClassList("row");
            Button homeB = null, awayB = null;
            void RefreshVenue() { homeB.EnableInClassList("active", _frHome); awayB.EnableInClassList("active", !_frHome); RefreshSel(); }
            homeB = new Button(() => { _frHome = true; RefreshVenue(); }) { text = "HOME" }; homeB.AddToClassList("tool-btn"); homeB.style.marginLeft = 0; homeB.style.flexGrow = 1; venue.Add(homeB);
            awayB = new Button(() => { _frHome = false; RefreshVenue(); }) { text = "AWAY" }; awayB.AddToClassList("tool-btn"); awayB.style.flexGrow = 1; venue.Add(awayB);
            right.Add(venue);
            pick = Line("", "hdr-strong"); pick.style.marginTop = 14; right.Add(pick);
            status = Line("", "muted"); status.style.color = AttrLow; right.Add(status);
            arrangeBtn = new Button(() =>
            {
                var opp = _frOppId >= 0 ? World.GetClub(_frOppId) : null; if (opp == null) return;
                var r = Boot.Send(new FriendlyCommand { OpponentClubId = opp.Id, Day = _frDay, Home = _frHome });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) { _frOppId = -1; _frSearch = ""; UIShell.Instance.CloseModal(); UIShell.Instance.Rebuild(); } else { status.text = r.Message; }
            }) { text = "ARRANGE  ▶" };
            arrangeBtn.AddToClassList("setup-btn"); arrangeBtn.AddToClassList("compact"); arrangeBtn.style.marginTop = 8; right.Add(arrangeBtn);

            // Ayarlanmış hazırlık maçları
            var mine = World.Friendlies.Where(m => (m.HomeClubId == club.Id || m.AwayClubId == club.Id) && !m.Played && m.Date.Date > today).OrderBy(m => m.Date).ToList();
            var arranged = Line("YOUR FRIENDLIES", "tiny-title"); arranged.style.marginTop = 16; right.Add(arranged);
            if (mine.Count == 0) right.Add(Muted("None arranged yet."));
            foreach (var m in mine)
            {
                bool home = m.HomeClubId == club.Id; var opp = World.GetClub(home ? m.AwayClubId : m.HomeClubId);
                var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 3;
                var l = Line($"{m.Date.ToString("ddd d MMM", Ui)}  ·  {(home ? "v" : "at")} {opp?.DisplayName}", null); l.style.marginBottom = 0; l.style.flexGrow = 1; row.Add(l);
                int day = (m.Date.Date - World.Settings.SeasonStart.Date).Days;
                var x = new Button(() => { var r = Boot.Send(new FriendlyCommand { Day = day, Cancel = true }); UIShell.Instance.Toast(r.Message); if (r.Ok) { UIShell.Instance.CloseModal(); UIShell.Instance.Rebuild(); ShowFriendlyDialog(); } }) { text = "✕", tooltip = "Cancel this friendly" };
                x.AddToClassList("tool-btn"); x.AddToClassList("danger"); x.style.width = 26; x.style.paddingLeft = 0; x.style.paddingRight = 0; row.Add(x);
                right.Add(row);
            }
            body.Add(right);
            card.Add(body);

            // Alt: kapat (yardımcı antrenörün sezon öncesi hazırlık maçları gelen kutusundaki soruyla ayarlanır)
            var foot = new VisualElement(); foot.AddToClassList("row"); foot.style.marginTop = 14; foot.style.alignItems = Align.Center;
            var fsp = new VisualElement(); fsp.AddToClassList("grow"); foot.Add(fsp);
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); foot.Add(close);
            card.Add(foot);
            UIShell.Instance.ShowModal(card);
            RefreshVenue();
        }

        private VisualElement Calendar()
        {
            var root = new VisualElement(); root.AddToClassList("page");
            var p = Panel($"CALENDAR — {World.Calendar.Today.ToString("MMMM yyyy", Ui)}", out var body); root.Add(p);
            var month = new DateTime(World.Calendar.Today.Year, World.Calendar.Today.Month, 1);
            var events = World.Calendar.Events.Where(e => e.Date.Year == month.Year && e.Date.Month == month.Month).ToList();
            for (int d = 1; d <= DateTime.DaysInMonth(month.Year, month.Month); d++)
            {
                var day = month.AddDays(d - 1);
                var evs = events.Where(e => e.Date.Day == d).Select(e => e.Text).ToList();
                bool today = day.Date == World.Calendar.Today.Date;
                var l = new Label($"{(today ? "▶ " : "   ")}{day.ToString("ddd dd", Ui)}   {string.Join(" · ", evs)}");
                if (!today && evs.Count == 0) l.AddToClassList("muted");
                if (evs.Count > 0) l.AddToClassList("attr-mid");
                body.Add(l);
            }
            root.Add(Muted("Month view skeleton: proper calendar grid and previous/next month navigation later."));
            return root;
        }
    }

    /// <summary>Competitions (FM'in Competitions düzeni): yan yana DÖRT sütun, eşit en — PREMIER LEAGUE · kulübün Avrupa kupası · FA CUP · öbür Avrupa kupası
    /// (Champions League'de: PL · CL · FA Cup · EL; Europa League'de: PL · EL · FA Cup · CL; Avrupa'da değilse PL · FA Cup · CL · EL). Her sütunun başında turnuvanın renginde BAŞLIK KARTI (ad ›, tıklayınca turnuva sayfası; sağda RULES), altında kısa durum (lig: sıra ve son beş maçın
    /// G/B/M kutucukları; Avrupa: evre ve kulübün sırası; kupa: tur, sıradaki maçın tarihi ve kulübün eşleşmesi iki büyük amblemle ya da elendiği tur), sonra kayan gövde: dar tablolar
    /// (kısa adlar — LeagueTable.Short), eleme eşleşmeleri, kulübün lig evresi maçları, Championship'in ilk altısı. Avrupa kupaları draft kapanışında kurulur; ondan önce "draw after the draft".
    /// İlk sezon bitince sayfa iki sekmelidir: This Season (dört sütun) · Past Seasons (biten sezonların özeti — PastSeasons; tasarım §11.10).</summary>
    public sealed class CompetitionsPage : Page
    {
        public override string Id => "competitions";
        public override string Title => "Competitions";
        public override string Icon => "🏆";
        private const string PastTab = "Past Seasons";
        /// <summary>Sekmeler: This Season · Past Seasons (arşivde en az bir sezon varsa — World.History); arşiv yoksa sayfa sekmesizdir. Öteki ülkelerin ligleri World sayfasındadır (WorldPage).</summary>
        public override IReadOnlyList<string> Tabs
        {
            get
            {
                if (Boot?.World == null) return null;
                if (World.History.Count == 0) return null;
                return new List<string> { "This Season", PastTab };
            }
        }

        /// <summary>THIS SEASON'DA MAÇ SONUCU YOKTUR (karar): sütunlar durumu, puan tablolarını ve oynanacak eşleşmeleri gösterir. Skor hiçbir yerde yazmaz — biten eşleşme listelenmez,
        /// elenme satırında ve "Winners" satırında skor / penaltı notu yoktur, puan tablolarında W / D / L kartı açılmaz (results: false). Sonuçlar turnuva sayfasındadır (başlık kartına tıklayınca).</summary>
        private static bool Open(Tie t) => t?.First != null && !t.Complete;

        public override VisualElement Build(string tab)
        {
            if (tab == PastTab && World.History.Count > 0) return PastSeasons();
            var root = new VisualElement(); root.AddToClassList("page"); root.AddToClassList("row"); root.style.alignItems = Align.Stretch;
            // Sütun sırası: kulübün oynadığı Avrupa kupası ikinci sütun, FA Cup üçüncü, öbür Avrupa kupası dördüncü (Champions League'de: PL · CL · FA Cup · EL; Europa League'de: PL · EL · FA Cup · CL);
            // Avrupa'da değilse FA Cup ikinci, sonra Champions League ve Europa League (PL · FA Cup · CL · EL). Kura öncesi (kupalar yok) aynı sıra boş sütunlarla.
            // FA Cup sütunu ikiye bölünür: üst yarı FA Cup, alt yarı CARABAO CUP; en sağdaki sütun da: üst yarı Avrupa kupası, alt yarı COMMUNITY SHIELD (Split).
            const string drawNote = "The draw is made when the draft closes (36 clubs, Swiss-style league phase).";
            VisualElement Euro(CompetitionKind kind)
            {
                var c = kind == CompetitionKind.ChampionsLeague ? World.ChampionsLeague : World.EuropaLeague;
                return c != null ? EuroColumn(c) : EmptyColumn(kind == CompetitionKind.ChampionsLeague ? "CHAMPIONS LEAGUE" : "EUROPA LEAGUE", kind, kind == CompetitionKind.ChampionsLeague ? "ucl" : "uel", drawNote);
            }
            var mine = World.EuroCompetitions.FirstOrDefault(c => c.Has(MyClub.Id));
            var cols = new List<VisualElement> { LeagueColumn() };
            if (mine != null)
            {
                var otherKind = mine.Kind == CompetitionKind.ChampionsLeague ? CompetitionKind.EuropaLeague : CompetitionKind.ChampionsLeague;
                cols.Add(EuroColumn(mine)); cols.Add(Split(CupColumn(World.FaCup), LeagueCupColumn(World.LeagueCup))); cols.Add(Split(Euro(otherKind), ShieldColumn(World.CommunityShield)));
            }
            else { cols.Add(Split(CupColumn(World.FaCup), LeagueCupColumn(World.LeagueCup))); cols.Add(Euro(CompetitionKind.ChampionsLeague)); cols.Add(Split(Euro(CompetitionKind.EuropaLeague), ShieldColumn(World.CommunityShield))); }
            cols[cols.Count - 1].style.marginRight = 0;
            foreach (var c in cols) root.Add(c);
            return root;
        }

        // ---------- PAST SEASONS ----------
        /// <summary>PAST SEASONS (tasarım §11.10): biten her sezon için bir panel, yeniden eskiye (World.History). Panelde beş sütun — PREMIER LEAGUE · CHAMPIONSHIP · FA CUP · CHAMPIONS LEAGUE · EUROPA LEAGUE;
        /// sütunun başında yarışmanın bandı (tıklayınca o sezonun yarışma sayfası — CompetitionPage, SEASON seçicisi o sezonda), altında sonuç satırları: ligde şampiyon (puanıyla) ve düşenler,
        /// Championship'te şampiyon, çıkanlar ve düşenler (League One'a; tasarım §2.11), kupalarda kazanan ve finalist; ardından insan menajerlerin kulüpleri (kendi kulübüm başta) — ligde sıra ve puan, kupalarda vardığı tur
        /// (FA Cup: elendiği tur; Avrupa: son oynadığı eleme turu ya da lig evresi sırası). FA CUP sütununun altında CARABAO CUP (kazanan, finalist, insan kulüplerinin elendiği tur), son sütunun altında
        /// COMMUNITY SHIELD (kazanan, kaybeden) — o sezon oynandıysa. Kulüp adı tıklanınca kulüp sayfası.</summary>
        private VisualElement PastSeasons()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page"); scroll.style.flexGrow = 1;
            var root = scroll.contentContainer;
            var humans = World.Clubs.Where(c => c.IsHuman).OrderBy(c => c.Id == MyClub.Id ? 0 : 1).ThenBy(c => c.Seat).ToList();
            for (int i = World.History.Count - 1; i >= 0; i--)
            {
                var a = World.History[i];
                var p = Panel(a.Label, out var b);
                var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.FlexStart;
                VisualElement Col(CompetitionKind kind, string title)
                {
                    var col = new VisualElement(); col.AddToClassList("ps-col");
                    col.Add(CompetitionBanner(kind, title, a.Season));
                    row.Add(col); return col;
                }
                Core.Model.Club C(int? id) => id.HasValue ? World.GetClub(id.Value) : null;
                void Clubs(VisualElement col, string label, IEnumerable<int> ids) { bool first = true; foreach (int id in ids) { col.Add(PastRow(first ? label : "", C(id), null)); first = false; } }
                void Gap(VisualElement col) { if (col.childCount > 1) col[col.childCount - 1].style.marginBottom = 8; }

                // Premier League: şampiyon, düşenler; insan kulüplerinin sırası ve puanı
                var pl = Col(CompetitionKind.SuperLig, "PREMIER LEAGUE");
                var table = LeagueTable.Compute(World, MyClub.Id, a.SuperLigClubIds.Select(id => World.GetClub(id)).Where(c => c != null), a.Fixture.Matches);
                var champ = C(a.WinnerOf(CompetitionKind.SuperLig)); var champRow = champ == null ? null : table.FirstOrDefault(r => r.ClubId == champ.Id);
                pl.Add(PastRow("Champions", champ, champRow == null ? null : $"{champRow.Pts} pts"));
                Clubs(pl, "Relegated", a.RelegatedIds);
                Gap(pl);
                foreach (var r in table.Where(r => r.Human)) pl.Add(PastRow(null, World.GetClub(r.ClubId), $"{Ordinal(r.Rank)}  ·  {r.Pts} pts"));

                // Championship: şampiyon ve çıkanlar
                var ch = Col(CompetitionKind.Championship, "CHAMPIONSHIP");
                if (a.ChampionshipFixture == null) ch.Add(Muted("—"));
                else
                {
                    var ctable = LeagueTable.Compute(World, MyClub.Id, a.ChampionshipClubIds.Select(id => World.GetClub(id)).Where(c => c != null), a.ChampionshipFixture.Matches);
                    var cchamp = C(a.WinnerOf(CompetitionKind.Championship)); var cr = cchamp == null ? null : ctable.FirstOrDefault(r => r.ClubId == cchamp.Id);
                    ch.Add(PastRow("Champions", cchamp, cr == null ? null : $"{cr.Pts} pts"));
                    Clubs(ch, "Promoted", a.PromotedIds);
                    Clubs(ch, "Relegated", a.ChampionshipRelegatedIds);
                }

                // FA Cup: kazanan, finalist; insan kulüplerinin vardığı tur
                var fa = Col(CompetitionKind.FaCup, "FA CUP");
                if (a.FaCup == null) fa.Add(Muted("—"));
                else
                {
                    fa.Add(PastRow("Winners", C(a.WinnerOf(CompetitionKind.FaCup)), null));
                    fa.Add(PastRow("Runners-up", C(a.RunnerUpOf(CompetitionKind.FaCup)), null));
                    Gap(fa);
                    foreach (var hc in humans.Where(c => a.FaCup.Has(c.Id)))
                    {
                        var ko = a.FaCup.KnockedOut(hc.Id);
                        fa.Add(PastRow(null, hc, a.FaCup.WinnerId == hc.Id ? "Winners" : ko == null ? "—" : ko.Value.round.Stage == CupStage.Final ? "Runners-up" : ko.Value.round.Name));
                    }
                }
                // Carabao Cup (FA Cup sütununun altında): kazanan, finalist; insan kulüplerinin elendiği tur
                if (a.LeagueCup != null)
                {
                    var lb = CompetitionBanner(CompetitionKind.LeagueCup, "CARABAO CUP", a.Season); lb.style.marginTop = 12; fa.Add(lb);
                    fa.Add(PastRow("Winners", C(a.WinnerOf(CompetitionKind.LeagueCup)), null));
                    fa.Add(PastRow("Runners-up", C(a.RunnerUpOf(CompetitionKind.LeagueCup)), null));
                    fa[fa.childCount - 1].style.marginBottom = 8;
                    foreach (var hc in humans.Where(c => a.LeagueCup.Has(c.Id)))
                    {
                        var ko = a.LeagueCup.KnockedOut(hc.Id);
                        fa.Add(PastRow(null, hc, a.LeagueCup.WinnerId == hc.Id ? "Winners" : ko == null ? "—" : ko.Value.round.Stage == LeagueCupStage.Final ? "Runners-up" : ko.Value.round.Name));
                    }
                }

                // Avrupa kupaları: kazanan, finalist; insan kulüplerinin vardığı tur (elemeye kalmadıysa lig evresi sırası)
                foreach (var kind in new[] { CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague })
                {
                    var col = Col(kind, kind == CompetitionKind.ChampionsLeague ? "CHAMPIONS LEAGUE" : "EUROPA LEAGUE");
                    var comp = kind == CompetitionKind.ChampionsLeague ? a.ChampionsLeague : a.EuropaLeague;
                    if (comp == null) { col.Add(Muted("—")); continue; }
                    col.Add(PastRow("Winners", C(a.WinnerOf(kind)), null));
                    col.Add(PastRow("Runners-up", C(a.RunnerUpOf(kind)), null));
                    Gap(col);
                    foreach (var hc in humans.Where(c => comp.Has(c.Id)))
                    {
                        string reach = comp.WinnerId == hc.Id ? "Winners" : null;
                        for (int k = comp.Rounds.Count - 1; k >= 0 && reach == null; k--)
                            if (comp.Rounds[k].Ties.Any(t => t.HighId == hc.Id || t.LowId == hc.Id)) reach = comp.Rounds[k].Stage == EuroStage.Final ? "Runners-up" : comp.Rounds[k].Name;
                        col.Add(PastRow(null, hc, reach ?? $"League phase  ·  {Ordinal(comp.RankOf(hc.Id))}"));
                    }
                }
                // Community Shield (son sütunun altında): kazanan, kaybeden
                if (a.CommunityShield != null)
                {
                    var last = row[row.childCount - 1];
                    var sb = CompetitionBanner(CompetitionKind.CommunityShield, "COMMUNITY SHIELD", a.Season); sb.style.marginTop = 12; last.Add(sb);
                    last.Add(PastRow("Winners", C(a.WinnerOf(CompetitionKind.CommunityShield)), null));
                    last.Add(PastRow("Runners-up", C(a.RunnerUpOf(CompetitionKind.CommunityShield)), null));
                }
                row[row.childCount - 1].style.marginRight = 0;
                b.Add(row);
                root.Add(p);
            }
            return scroll;
        }

        /// <summary>Past Seasons satırı: soluk etiket (label null ise yok; "" ise boş yer — üstteki etiketin devamı) · kulübün amblemi ve adı (tıklanır; insan kulübü mor, kendi kulübüm kalın) · sağda değer.
        /// Kulüp yoksa (final oynanmadı) ad yerine "—".</summary>
        private VisualElement PastRow(string label, Core.Model.Club club, string value)
        {
            var row = new VisualElement(); row.AddToClassList("ps-row");
            if (label != null) { var l = new Label(label); l.AddToClassList("ps-label"); row.Add(l); }
            if (club != null) { var bd = ClubLogos.Badge(club, 18); bd.style.flexShrink = 0; bd.style.marginRight = 6; row.Add(bd); }
            var n = new Label(club?.DisplayName ?? "—") { tooltip = club?.DisplayName }; n.AddToClassList("ps-club"); n.style.flexGrow = 1; n.style.flexShrink = 1; n.style.flexBasis = 0;
            if (club != null)
            {
                n.EnableInClassList("human", club.IsHuman); n.EnableInClassList("mine", club.Id == MyClub.Id);
                var c0 = club; n.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(c0));
            }
            row.Add(n);
            if (value != null) { var v = new Label(value); v.AddToClassList("ps-val"); row.Add(v); }
            return row;
        }

        // ---------- Sütun iskeleti ----------
        /// <summary>Sütun: eşit en (flex 1), başlık kartı + durum (sabit) + kayan gövde. big: sütun başı 90 px'lik bant ve yazılı tam logo; false: yarım sütunun alt yarısı (54 px'lik bant, ikon).</summary>
        private VisualElement MakeColumn(string title, CompetitionKind kind, string color, out VisualElement status, out ScrollView body, bool big = true)
        {
            var col = new VisualElement(); col.AddToClassList("comp-col");
            col.Add(Card(title, kind, color, big));   // sütun başı: 90 px'lik bant, yazılı tam logo
            status = new VisualElement(); status.AddToClassList("comp-status"); col.Add(status);
            body = new ScrollView(ScrollViewMode.Vertical); body.AddToClassList("comp-body"); col.Add(body);
            return col;
        }

        private VisualElement EmptyColumn(string title, CompetitionKind kind, string color, string text)
        {
            var col = MakeColumn(title, kind, color, out var st, out _);
            var m = Muted(text); m.style.whiteSpace = WhiteSpace.Normal; st.Add(m);
            return col;
        }

        /// <summary>Başlık kartı: turnuvanın renginde bant, yazılı tam logo + ad + "›" (tıklayınca turnuva sayfası), sağda RULES (Page.CompetitionBanner; rengi yarışmadan). big: sütun başı (90 px).</summary>
        private VisualElement Card(string title, CompetitionKind kind, string color, bool big = false) => CompetitionBanner(kind, title, 0, big);

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        // ---------- PREMIER LEAGUE ----------
        private VisualElement LeagueColumn()
        {
            var col = MakeColumn("PREMIER LEAGUE", CompetitionKind.SuperLig, "pl", out var st, out var body);
            var rows = LeagueTable.Compute(World, MyClub.Id, World.SuperLigClubs, World.Fixture.Matches);
            var me = rows.FirstOrDefault(r => r.Mine);
            var line = new VisualElement(); line.AddToClassList("row"); line.style.alignItems = Align.Center;
            if (me != null) { var pos = new Label(me.P == 0 ? "Season not started" : $"{Ordinal(me.Rank)}  ·  {me.Pts} pts"); pos.AddToClassList("comp-big"); line.Add(pos); }
            var sp = new VisualElement(); sp.AddToClassList("grow"); line.Add(sp);
            // son beş lig maçı: G yeşil · B sarı · M kırmızı kutucuk (eskiden yeniye)
            var last5 = World.Fixture.Matches.Where(m => m.Played && (m.HomeClubId == MyClub.Id || m.AwayClubId == MyClub.Id)).OrderBy(m => m.Date).ToList();
            foreach (var m in last5.Skip(Math.Max(0, last5.Count - 5)))
            {
                int gf = m.HomeClubId == MyClub.Id ? m.HomeGoals : m.AwayGoals, ga = m.HomeClubId == MyClub.Id ? m.AwayGoals : m.HomeGoals;
                var opp = World.GetClub(m.HomeClubId == MyClub.Id ? m.AwayClubId : m.HomeClubId);
                var chip = new Label(gf > ga ? "W" : gf == ga ? "D" : "L"); chip.AddToClassList("form-chip"); chip.AddToClassList(gf > ga ? "w" : gf == ga ? "d" : "l");
                chip.tooltip = $"{(m.HomeClubId == MyClub.Id ? "v" : "at")} {opp?.DisplayName}"; line.Add(chip);   // skor yazmaz (bu sayfada maç sonucu yok)
            }
            st.Add(line);
            body.Add(LeagueTable.Build(World, MyClub.Id, false, World.SuperLigClubs, World.Fixture.Matches, 0, narrow: true, results: false));   // W / D / L kartı açılmaz
            // Championship (bir alt lig; yapay zekâ): başlık bandı + ilk 6 — tam tablo ve maçlar banda tıklayınca
            if (World.ChampionshipFixture != null)
            {
                var ch = Card("CHAMPIONSHIP", CompetitionKind.Championship, "efl"); ch.AddToClassList("comp-card-sub"); body.Add(ch);   // öbür turnuvalar gibi başlık bandı (Premier League gibi açık zemin, lacivert yazı): tıklayınca turnuva sayfası, RULES'ta biçim
                body.Add(LeagueTable.Build(World, MyClub.Id, false, World.ChampionshipClubs, World.ChampionshipFixture.Matches, 6, narrow: true, results: false));
            }
            return col;
        }

        // ---------- AVRUPA ----------
        private VisualElement EuroColumn(EuroCompetition comp)
        {
            string color = comp.Kind == CompetitionKind.ChampionsLeague ? "ucl" : "uel";
            var col = MakeColumn(comp.Name.ToUpperInvariant(), comp.Kind, color, out var st, out var body);
            bool mine = comp.Has(MyClub.Id);
            string stage = comp.Stage == EuroStage.LeaguePhase ? $"League phase · matchday {Math.Min(8, comp.LeagueMatchdaysPlayed + 1)} of 8" : EuroCompetition.StageName(comp.Stage);
            if (comp.Stage == EuroStage.Finished && comp.WinnerId.HasValue) stage = $"Winners: {LeagueTable.Short(World.GetClub(comp.WinnerId.Value)?.DisplayName)}";
            var sl = new Label(stage); sl.AddToClassList("comp-big"); st.Add(sl);
            if (mine && comp.LeagueMatchdaysPlayed > 0) { var r = comp.RankOf(MyClub.Id); st.Add(Line($"{MyClub.DisplayName}: {Ordinal(r)} in the league phase{(r <= 8 ? " — last 16" : r <= 24 ? " — play-off" : " — out")}", "muted")); }
            else if (!mine && World.EuroCompetitions.All(c => !c.Has(MyClub.Id)) && comp.Kind == CompetitionKind.ChampionsLeague)   // Avrupa'da değilse: ilk Avrupa sütununda (CL) nasıl katılınır
            {   // İngiltere'nin yerleri (EuroDraw.Quota): Champions League ilk qc sıra, Europa League ligde sıradaki qe − 1 kulüp ve FA Cup şampiyonu
                var (qc, qe) = Core.WorldGen.EuroDraw.Quota(World.Settings.LeagueCountry);
                var ne = Line($"Not in Europe this season — qualify through the league (1st–{Ordinal(qc)} Champions League, {(qe - 1 > 1 ? $"{Ordinal(qc + 1)}–{Ordinal(qc + qe - 1)}" : Ordinal(qc + 1))} Europa League) or by winning the FA Cup.", "muted"); ne.style.whiteSpace = WhiteSpace.Normal; st.Add(ne); }

            body.Add(EuroTable.Build(World, comp, MyClub.Id, narrow: true, results: false));   // W / D / L kartı açılmaz
            // Eleme turları — son tur en üstte; yalnız oynanacak maçı kalan eşleşmeler (biten eşleşme ve skor turnuva sayfasında)
            foreach (var rd in comp.Rounds.AsEnumerable().Reverse())
            {
                var open = rd.Ties.Where(Open).ToList(); if (open.Count == 0) continue;
                var h = Line(rd.Name.ToUpperInvariant(), "tiny-title"); h.style.marginTop = 10; body.Add(h);
                foreach (var t in open) body.Add(TieRow(t));
            }
            // Kendi lig evresi maçları burada listelenmez (MY LEAGUE PHASE kalktı: fikstür Schedule'da, turnuva sayfasında da maç günü gezgini var; sütun boşuna kayıyordu)
            return col;
        }

        // ---------- FA CUP ----------
        private VisualElement CupColumn(DomesticCup cup)
        {
            var col = MakeColumn("FA CUP", CompetitionKind.FaCup, "fac", out var st, out var body);
            if (cup == null) { var m = Muted("The draw is made when the draft closes (64 clubs from the third round; single matches, no replays; semi-finals and final at Wembley)."); m.style.whiteSpace = WhiteSpace.Normal; st.Add(m); return col; }
            var ko = cup.KnockedOut(MyClub.Id);
            if (cup.Stage == CupStage.Finished) { var w = new Label($"Winners: {LeagueTable.Short(World.GetClub(cup.WinnerId ?? 0)?.DisplayName)}"); w.AddToClassList("comp-big"); st.Add(w); }
            else { var r = new Label(cup.CurrentRound.Name); r.AddToClassList("comp-big"); st.Add(r); }
            if (ko != null)
            {
                var l = Line($"Knocked out in the {ko.Value.round.Name.ToLowerInvariant()} by {World.GetClub(ko.Value.tie.WinnerId.Value)?.DisplayName}", "muted");   // skor yazmaz
                l.style.color = AttrLow; l.style.whiteSpace = WhiteSpace.Normal; st.Add(l);
            }
            else if (cup.Stage != CupStage.Finished)
            {
                var t = cup.CurrentRound.Ties.FirstOrDefault(x => x.HighId == MyClub.Id || x.LowId == MyClub.Id);
                if (Open(t)) st.Add(Matchup(t.First, t.LowId, t.HighId));   // sıradaki maç: iki büyük amblem (FM gibi); oynandıysa gösterilmez
            }
            // Turlar: son tur en üstte, başlıkta turun günü, eşleşmeler kısa adla (ortada "v" — tarih başlıkta); yalnız oynanacak eşleşmeler
            foreach (var rd in cup.Rounds.AsEnumerable().Reverse())
            {
                var open = rd.Ties.Where(Open).ToList(); if (open.Count == 0) continue;
                var h = Line($"{rd.Name.ToUpperInvariant()}  ·  {rd.Ties[0].First.Date.ToString("d MMM", Ui).ToUpperInvariant()}", "tiny-title"); h.style.marginTop = 8; body.Add(h);
                foreach (var t in open) body.Add(TieRow(t, cup: true));
            }
            return col;
        }

        /// <summary>İki yarıya bölünmüş sütun (eşit yükseklik): üstte top, altta bottom — FA Cup / Carabao Cup ve en sağdaki Avrupa kupası / Community Shield.</summary>
        private static VisualElement Split(VisualElement top, VisualElement bottom)
        {
            var box = new VisualElement(); box.AddToClassList("comp-split");
            top.AddToClassList("comp-half-top"); box.Add(top); box.Add(bottom);
            return box;
        }

        /// <summary>Kupası kurulmamış sezonun yazısı: draft kapanmadıysa kura bekleniyor; kapandıysa (eski kayıt) kupa gelecek sezon başlar.</summary>
        private string NoCupText() => World.Draft != null && World.Draft.Resolved ? "Not played this season — it starts next season." : "The draw is made when the draft closes.";

        // ---------- CARABAO CUP (FA Cup sütununun alt yarısı) ----------
        private VisualElement LeagueCupColumn(LeagueCup cup)
        {
            var col = MakeColumn("CARABAO CUP", CompetitionKind.LeagueCup, "lc", out var st, out var body, big: false);
            if (cup == null) { var m = Muted(NoCupText()); m.style.whiteSpace = WhiteSpace.Normal; st.Add(m); return col; }
            var ko = cup.KnockedOut(MyClub.Id);
            if (cup.Stage == LeagueCupStage.Finished) { var w = new Label($"Winners: {LeagueTable.Short(World.GetClub(cup.WinnerId ?? 0)?.DisplayName)}"); w.AddToClassList("comp-big"); st.Add(w); }
            else { var r = new Label(cup.CurrentRound.Name); r.AddToClassList("comp-big"); st.Add(r); }
            if (ko != null)
            {
                var l = Line($"Knocked out in the {ko.Value.round.Name.ToLowerInvariant()} by {World.GetClub(ko.Value.tie.WinnerId.Value)?.DisplayName}", "muted");   // skor yazmaz
                l.style.color = AttrLow; l.style.whiteSpace = WhiteSpace.Normal; st.Add(l);
            }
            else if (cup.Stage != LeagueCupStage.Finished && cup.Has(MyClub.Id))
            {
                var t = cup.TieOf(cup.CurrentRound, MyClub.Id);
                if (t != null) { var next = t.First.Played && t.Second != null ? t.Second : t.First; if (!next.Played) st.Add(Matchup(next, next.HomeClubId, next.AwayClubId)); }   // sıradaki maç (yarı finalde sıradaki ayak); oynandıysa gösterilmez
                else if ((int)cup.Stage < (int)cup.EntersAt(MyClub.Id)) { var l = Line($"{MyClub.DisplayName} enter in the {LeagueCup.StageName(cup.EntersAt(MyClub.Id)).ToLowerInvariant()} — {cup.DateOf(cup.EntersAt(MyClub.Id)).ToString("d MMM", Ui)}", "muted"); l.style.whiteSpace = WhiteSpace.Normal; st.Add(l); }
            }
            // Turlar: son tur en üstte, başlıkta turun günü (yarı finalde iki ayağın günleri); bay geçenler turun altında; yalnız oynanacak maçı kalan eşleşmeler (eşleşmeleri biten tur listelenmez)
            foreach (var rd in cup.Rounds.AsEnumerable().Reverse())
            {
                var open = rd.Ties.Where(Open).ToList(); if (open.Count == 0) continue;
                string when = rd.Ties.Count == 0 ? "" : "  ·  " + (rd.Ties[0].Second != null ? $"{rd.Ties[0].First.Date.ToString("d MMM", Ui)} / {rd.Ties[0].Second.Date.ToString("d MMM", Ui)}" : rd.Ties[0].First.Date.ToString("d MMM", Ui)).ToUpperInvariant();
                var h = Line($"{rd.Name.ToUpperInvariant()}{when}", "tiny-title"); h.style.marginTop = 8; body.Add(h);
                foreach (var t in open) body.Add(TieRow(t, cup: true));
                if (rd.Byes.Count > 0) { var by = Muted("Byes: " + string.Join(", ", rd.Byes.Select(id => LeagueTable.Short(World.GetClub(id)?.DisplayName)))); by.style.whiteSpace = WhiteSpace.Normal; body.Add(by); }
            }
            return col;
        }

        // ---------- COMMUNITY SHIELD (en sağdaki sütunun alt yarısı) ----------
        private VisualElement ShieldColumn(CommunityShield sh)
        {
            var col = MakeColumn("COMMUNITY SHIELD", CompetitionKind.CommunityShield, "cs", out var st, out var body, big: false);
            if (sh == null) { var m = Muted(NoCupText()); m.style.whiteSpace = WhiteSpace.Normal; st.Add(m); return col; }
            var t = sh.Tie;
            if (sh.Finished) { var w = new Label($"Winners: {LeagueTable.Short(World.GetClub(sh.WinnerId ?? 0)?.DisplayName)}"); w.AddToClassList("comp-big"); st.Add(w); }
            if (Open(t)) st.Add(Matchup(t.First, t.LowId, t.HighId));   // oynandıysa yalnız kazanan (skor ve penaltı notu yok)
            var note = Muted("League champions v FA Cup winners."); note.style.whiteSpace = WhiteSpace.Normal; body.Add(note);
            return col;
        }

        /// <summary>Sıradaki kupa maçı (yalnız oynanmamış maç için çağrılır — bu sayfada maç sonucu yok): tarih satırı, altında iki büyük amblem ve adları, ortada "v".</summary>
        private VisualElement Matchup(Match m, int homeId, int awayId)
        {
            var box = new VisualElement(); box.AddToClassList("comp-matchup");
            var d = Line($"{m.Date.ToString("ddd d MMM", Ui)}{(DomesticCup.IsNeutral(m) ? " · " + DomesticCup.NeutralVenue : "")}", "muted"); d.style.alignSelf = Align.Center; box.Add(d);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.justifyContent = Justify.Center;
            VisualElement Side(Club c)
            {
                var v = new VisualElement(); v.AddToClassList("comp-side");
                var b = ClubLogos.Badge(c, 56); if (b != null) { b.style.alignSelf = Align.Center; v.Add(b); }
                var n = new Label(LeagueTable.Short(c?.DisplayName)); n.AddToClassList("comp-side-name"); if (c != null && c.Id == MyClub.Id) n.AddToClassList("mine"); else if (c != null && c.IsHuman) n.AddToClassList("human");
                n.AddToClassList("link"); var cc = c; n.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(cc)); v.Add(n);
                return v;
            }
            row.Add(Side(World.GetClub(homeId)));
            var mid = new Label("v"); mid.AddToClassList("comp-vs"); row.Add(mid);
            row.Add(Side(World.GetClub(awayId)));
            box.Add(row);
            return box;
        }

        /// <summary>Eşleşme satırı (dar), yalnız oynanacak maçı kalan eşleşme için (Open — bu sayfada maç sonucu yok): soldaki kulüp (LowId) sağa dayalı (amblem 20), ortada sıradaki maçın günü
        /// (çift maçta ilk ayak oynandıysa rövanşın günü; kupada gün tur başlığındadır, ortada "v"), sağda öbürü (HighId); skor yazmaz. Kendi kulübümüz kalın, insan kulüpleri mor, adlar tıklanır.</summary>
        private VisualElement TieRow(Tie t, bool cup = false)
        {
            var hi = World.GetClub(t.HighId); var lo = World.GetClub(t.LowId);
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fx-row"); row.AddToClassList("comp-tie");
            var a = ClubLogos.NameWithLogo(lo, LeagueTable.Short(lo?.DisplayName), 20, true, "fx-home"); MarkClub(a.Q<Label>(), lo); row.Add(a);
            var next = t.First.Played && t.Second != null ? t.Second : t.First;   // sıradaki maç (çift maçta ilk ayak oynandıysa rövanş)
            var m = new Label(cup ? "v" : next.Date.ToString("d MMM", Ui)); m.AddToClassList("fx-score"); m.AddToClassList("comp-score"); m.AddToClassList("muted"); row.Add(m);
            var bl = ClubLogos.NameWithLogo(hi, LeagueTable.Short(hi?.DisplayName), 20, false, "fx-away"); MarkClub(bl.Q<Label>(), hi); row.Add(bl);
            return row;
        }

        /// <summary>Ad etiketi: insan kulübü mor, kendi kulübümüz kalın; tıklanınca kulüp sayfası.</summary>
        private void MarkClub(Label l, Club c)
        {
            if (l == null || c == null) return;
            if (c.IsHuman) l.AddToClassList("human");
            if (c.Id == MyClub.Id) l.AddToClassList("mine");
            l.AddToClassList("link"); l.pickingMode = PickingMode.Position; var cc = c; l.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(cc));
        }
    }

    /// <summary>Avrupa kupası lig evresi tablosu (36 satır; bölge rengi: 1–8 yeşil, 9–24 sarı, 25–36 kırmızı; kendi kulübü vurgulu; takıma tıklayınca kadro).</summary>
    public static class EuroTable
    {
        /// <param name="narrow">Competitions sütunu için dar sürüm (~320 px): sayı sütunları ~2/3, TEAM kısa adla ve esner.</param>
        /// <param name="live">Canlı skorlar (LATEST SCORES): lig evresinin günün maçları o anki skorlarıyla (EuroCompetition.Standings). fill: TEAM sütunu paneli doldurur (LeagueTable.PanelWidth'li sağ sütun).</param>
        /// <param name="results">false: W / D / L hücrelerinde maç kartı açılmaz (Competitions sayfası — orada maç sonucu yok).</param>
        public static VisualElement Build(Core.Model.World world, EuroCompetition comp, int myClubId, bool narrow = false, IEnumerable<(int home, int away, int hg, int ag)> live = null, bool fill = false, bool results = true)
        {
            var rows = comp.Standings(null, live);
            var cols = new Columns();
            float k = narrow ? 0.67f : 1f;
            void Col(string name, string title, float w, System.Func<EuroCompetition.Standing, string> f, bool center = true, char res = LeagueTable.NoResult)
            {
                var c = new Column { name = name, title = title, width = (float)Math.Round(w * k) };
                SquadPage.Header(c, center);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); if (results && res != LeagueTable.NoResult) LeagueTable.ResultsHover(l, res, world, comp.League, live); return l; };
                c.bindCell = (e, i) =>
                {
                    var l = (Label)e; var r = rows[i]; l.text = f(r); l.userData = r.ClubId;
                    l.EnableInClassList("human", world.GetClub(r.ClubId)?.IsHuman == true); l.EnableInClassList("mine", r.ClubId == myClubId);
                    l.EnableInClassList("euro-z1", r.Zone == 1); l.EnableInClassList("euro-z2", r.Zone == 2); l.EnableInClassList("euro-z3", r.Zone == 3);
                };
                cols.Add(c);
            }
            Col("pos", "POS", 40, r => r.Rank.ToString());
            {
                var c = new Column { name = "team", title = "TEAM", width = narrow ? 118 : 190, stretchable = narrow || fill };
                SquadPage.Header(c, false);
                c.makeCell = ClubLogos.TeamCell;
                c.bindCell = (e, i) =>
                {
                    var r = rows[i]; var club = world.GetClub(r.ClubId); ClubLogos.Bind(e, club, narrow ? LeagueTable.Short(club?.DisplayName) : null);
                    e.EnableInClassList("human", club?.IsHuman == true); e.EnableInClassList("mine", r.ClubId == myClubId);
                    e.EnableInClassList("euro-z1", r.Zone == 1); e.EnableInClassList("euro-z2", r.Zone == 2); e.EnableInClassList("euro-z3", r.Zone == 3);
                };
                cols.Add(c);
            }
            Col("p", "P", 32, r => r.P.ToString());
            Col("w", "W", 32, r => r.W.ToString(), res: 'W'); Col("d", "D", 32, r => r.D.ToString(), res: 'D'); Col("l", "L", 32, r => r.L.ToString(), res: 'L');   // üstüne gelince: o maçlar (LeagueTable.ResultsHover)
            Col("gd", "GD", narrow ? 45 : 40, r => r.GD.ToString()); Col("pts", "PTS", narrow ? 48 : 44, r => r.Pts.ToString());   // dar sürümde ×0,67 → 30 / 32
            var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 27, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly, selectionType = SelectionType.Single };
            SquadPage.FixHeader(lv);
            lv.style.height = 27 * rows.Count + 28 + 6;
            lv.selectionChanged += objs =>
            {
                var r = objs.OfType<EuroCompetition.Standing>().FirstOrDefault();
                if (r != null) lv.schedule.Execute(() => UIShell.Instance.OpenClub(world.GetClub(r.ClubId)));
            };
            return lv;
        }
    }
}
