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
        /// FA Cup yeşil) yalnızca alttaki lejantta; satırlar turnuvanın renginde hafifçe tonlu, turnuva sütunu dolgusuz, açık renkli kalın yazı; H yeşil / A kırmızı; sonuç G/B/M yeşil / sarı / kırmızı; geçmiş maçlar soluk, bugün ▶.</summary>
        private sealed class FxRow { public Match M; public string Header; }
        private static readonly string[] Classes = { "fx-sl", "fx-el", "fx-cl", "fx-fa", "fx-fr", "past", "today", "win", "draw", "loss", "home", "away", "comp", "fx-month", "human" };

        private VisualElement Fixtures()
        {
            var root = new VisualElement(); root.AddToClassList("page");
            var matches = World.MatchesOf(MyClub.Id).ToList();   // lig + Avrupa + FA Cup, tarih sırasıyla
            var today = World.Calendar.Today.Date;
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
            string CompClass(Match m) => m.Competition == CompetitionKind.SuperLig ? "fx-sl" : m.Competition == CompetitionKind.EuropaLeague ? "fx-el" : m.Competition == CompetitionKind.ChampionsLeague ? "fx-cl" : m.Competition == CompetitionKind.Friendly ? "fx-fr" : "fx-fa";
            void Col(string name, string title, float w, Func<Match, string> f, bool center = false, Action<Label, Match> style = null, bool headerText = false)
            {
                var c = new Column { name = name, title = title, width = w };
                SquadPage.Header(c, center);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("fx-cell"); if (center) l.AddToClassList("num"); return l; };
                c.bindCell = (e, i) =>
                {
                    var l = (Label)e; var r = rows[i];
                    foreach (var k in Classes) l.RemoveFromClassList(k);
                    if (r.Header != null) { l.text = headerText ? r.Header : ""; l.AddToClassList("fx-month"); return; }
                    var m = r.M; l.text = f(m);
                    l.AddToClassList(CompClass(m));
                    if (m.Date.Date < today) l.AddToClassList("past"); else if (m.Date.Date == today) l.AddToClassList("today");
                    style?.Invoke(l, m);
                };
                cols.Add(c);
            }
            Col("date", "DATE", 150, m => (m.Date.Date == today ? "▶ " : "") + m.Date.ToString("ddd dd MMM", Ui), false, null, true);
            Col("time", "TIME", 56, m => m.IsLeague || m.Competition == CompetitionKind.Friendly ? "15:00" : "20:00", true);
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
                    var m = r.M; var opp = World.GetClub(m.HomeClubId == MyClub.Id ? m.AwayClubId : m.HomeClubId);
                    ClubLogos.Bind(e, opp); e.userData = opp;
                    e.AddToClassList(CompClass(m));
                    if (m.Date.Date < today) e.AddToClassList("past"); else if (m.Date.Date == today) e.AddToClassList("today");
                    if (opp?.IsHuman == true) e.AddToClassList("human");
                };
                cols.Add(c);
            }
            Col("venue", "VENUE", 56, m => m.HomeClubId == MyClub.Id ? "H" : "A", true, (l, m) => l.AddToClassList(m.HomeClubId == MyClub.Id ? "home" : "away"));
            Col("res", "RESULT", 80, m => m.Played ? $"{m.HomeGoals} - {m.AwayGoals}" : "", true, (l, m) =>
            {
                if (!m.Played) return;
                int my = m.HomeClubId == MyClub.Id ? m.HomeGoals : m.AwayGoals, opp = m.HomeClubId == MyClub.Id ? m.AwayGoals : m.HomeGoals;
                l.AddToClassList(my > opp ? "win" : my == opp ? "draw" : "loss");
            });
            Col("comp", "COMPETITION", 150, m => EuroCompetition.KindName(m.Competition).ToUpperInvariant(), true, (l, m) => l.AddToClassList("comp"));
            Col("round", "ROUND", 220, m => EuroCompetition.MatchLabel(m));
            var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 30, showAlternatingRowBackgrounds = AlternatingRowBackground.None };
            SquadPage.FixHeader(lv);
            lv.style.flexGrow = 1;
            // Sıradaki maçın ayına kaydır
            int first = rows.FindIndex(r => r.M != null && r.M.Date.Date >= today);
            if (first > 0) { int hdr = rows.FindLastIndex(first, r => r.Header != null); lv.schedule.Execute(() => lv.ScrollToItem(Math.Max(0, hdr))).ExecuteLater(50); }
            root.Add(lv);
            var legend = new VisualElement(); legend.AddToClassList("row"); legend.style.marginTop = 6; legend.style.alignItems = Align.Center;
            foreach (var (txt, cls) in new[] { ("PREMIER LEAGUE", "fx-sl"), ("EUROPA LEAGUE", "fx-el"), ("CHAMPIONS LEAGUE", "fx-cl"), ("FA CUP", "fx-fa"), ("FRIENDLY", "fx-fr") })
            {
                var b = new Label(txt); b.AddToClassList("fx-legend"); b.AddToClassList(cls); legend.Add(b);
            }
            var sp = new VisualElement(); sp.AddToClassList("grow"); legend.Add(sp);
            var arrange = new Button(ShowFriendlyDialog) { text = "ARRANGE FRIENDLY  ▶", tooltip = "Pick an opponent and a free date" }; arrange.AddToClassList("setup-btn"); arrange.AddToClassList("compact"); legend.Add(arrange);
            root.Add(legend);
            return root;
        }

        // ---------- Hazırlık maçı penceresi ----------
        private int _frSelected = -1; private int _frDay = -1; private bool _frHome = true;

        /// <summary>ARRANGE A FRIENDLY: solda karışık güçte 30 aday (güne göre sabit liste), sağda tarih (yarından itibaren 90 gün, maç günleri hariç), HOME/AWAY, ARRANGE;
        /// altta ayarlanmış hazırlık maçları (iptal ✕). Yardımcı antrenörün sezon öncesi maçları gelen kutusundaki Yes/No sorusuyla ayarlanır (GameSession.Ask).</summary>
        private void ShowFriendlyDialog()
        {
            var club = MyClub; var today = World.Calendar.Today.Date;
            var cands = Friendlies.CandidatesFor(World, club, World.Calendar.DayIndex * 31 + club.Id);
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide"); card.style.width = 860;
            var t = new Label("ARRANGE A FRIENDLY"); t.AddToClassList("modal-title"); t.style.alignSelf = Align.Center; card.Add(t);
            var body = new VisualElement(); body.AddToClassList("row"); body.style.alignItems = Align.FlexStart;

            // Sol: adaylar
            var left = new VisualElement(); left.style.flexGrow = 1; left.style.flexBasis = 0; left.style.marginRight = 16;
            left.Add(Line("OPPONENTS — 30 clubs of mixed strength, compared with your squad (a new list every day)", "tiny-title"));
            var list = new ScrollView(ScrollViewMode.Vertical); list.style.height = 360; list.AddToClassList("fr-list");
            var rowsEl = new List<VisualElement>();
            Label status = null; Button arrangeBtn = null; Label pick = null;
            void RefreshSel()
            {
                for (int i = 0; i < rowsEl.Count; i++) rowsEl[i].EnableInClassList("selected", i == _frSelected);
                var opp = _frSelected >= 0 && _frSelected < cands.Count ? cands[_frSelected] : null;
                pick.text = opp == null ? "Pick an opponent from the list" : $"{(_frHome ? "v" : "at")} {opp.Name}";
                string err = opp == null ? "" : _frDay < 0 ? "Pick a date" : Friendlies.Validate(World, club, opp, World.Settings.SeasonStart.Date.AddDays(_frDay));
                status.text = err ?? ""; arrangeBtn.SetEnabled(opp != null && _frDay >= 0 && err == null);
            }
            for (int i = 0; i < cands.Count; i++)
            {
                var c = cands[i]; int idx = i;
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fr-row"); row.style.alignItems = Align.Center;
                var badge = ClubLogos.Badge(c, 26, 8); badge.style.marginRight = 8; row.Add(badge);
                var name = new Label(c.Name); name.AddToClassList("fr-name"); row.Add(name);
                var where = new Label($"{c.Country} · {c.LeagueName}"); where.AddToClassList("fr-where"); row.Add(where);
                var (lbl, lvl) = Friendlies.Strength(World, club, c);   // bize göre: Much stronger … Much weaker
                var str = new Label(lbl); str.AddToClassList("fr-str"); str.style.color = lvl > 0 ? AttrHigh : lvl == 0 ? AttrMid : AttrLow;
                str.tooltip = $"Best XI {c.Best11(World):0} v yours {club.Best11(World):0}"; row.Add(str);
                row.RegisterCallback<ClickEvent>(_ => { _frSelected = idx; RefreshSel(); });
                list.Add(row); rowsEl.Add(row);
            }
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
                var opp = cands[_frSelected];
                var r = Boot.Send(new FriendlyCommand { OpponentClubId = opp.Id, Day = _frDay, Home = _frHome });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) { _frSelected = -1; UIShell.Instance.CloseModal(); UIShell.Instance.Rebuild(); } else { status.text = r.Message; }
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
                var l = Line($"{m.Date.ToString("ddd d MMM", Ui)}  ·  {(home ? "v" : "at")} {opp?.Name}", null); l.style.marginBottom = 0; l.style.flexGrow = 1; row.Add(l);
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

    /// <summary>Competitions: menajerin bu sezon oynadığı turnuvalar, üç sütun — SÜPER LİG (tam tablo) · kulübün AVRUPA kupası (Europa League ya da Champions League:
    /// evre, torba/sıra, eleme turları, kendi maçları, bölgeli tablo; Avrupa'da değilse kısa not + iki kupayı görüntüleme bağlantısı) · FA CUP (format açık nokta).
    /// Her sütun başlığı turnuva sayfasını (CompetitionPage) açar. Avrupa kupaları draft kapanışında kurulur; ondan önce "draw after the draft".</summary>
    public sealed class CompetitionsPage : Page
    {
        public override string Id => "competitions";
        public override string Title => "Competitions";
        public override string Icon => "🏆";

        public override VisualElement Build(string tab)
        {
            var root = new VisualElement(); root.AddToClassList("page"); root.AddToClassList("row");
            var p1 = Panel(null, out var b1); p1.style.width = 600; p1.style.marginRight = 10; p1.style.flexShrink = 0; root.Add(p1);
            b1.Add(Head("PREMIER LEAGUE", CompetitionKind.SuperLig));
            b1.Add(Muted("Board target: —   Performance: —"));
            b1.Add(LeagueTable.Build(World, MyClub.Id));
            // Championship (bir alt lig; yapay zekâ): başlık + ilk 6 (özet) — tam tablo ve maçlar OPEN ile Competition sayfasında
            if (World.ChampionshipFixture != null)
            {
                var ch = Head("CHAMPIONSHIP", CompetitionKind.Championship); ch.style.marginTop = 14; b1.Add(ch);
                b1.Add(Muted($"{World.ChampionshipClubIds.Count} clubs · {World.ChampionshipFixture.RoundCount} matchdays · AI clubs only — promotion and relegation at the end of the season. Top six:"));
                b1.Add(LeagueTable.Build(World, MyClub.Id, true, World.ChampionshipClubs, World.ChampionshipFixture.Matches, 6));
            }
            // Avrupa: yalnızca kulübün oynadığı kupa (bir kulüp iki Avrupa kupasında birden oynamaz); öbür kupa VIEW ile izlenir
            var mine = World.EuroCompetitions.FirstOrDefault(c => c.Has(MyClub.Id));
            if (mine != null) root.Add(EuroPanel(mine, mine.Name.ToUpperInvariant(), mine.Kind));
            else if (World.EuropaLeague == null) root.Add(EuroPanel(null, "EUROPE", CompetitionKind.EuropaLeague));
            else
            {
                var p = Panel(null, out var b); p.style.flexGrow = 1; p.style.flexBasis = 0; p.style.marginRight = 10; root.Add(p);
                var t = new Label("EUROPE"); t.AddToClassList("panel-title"); b.Add(t);
                b.Add(Muted("Not in Europe this season. Qualify through the league (1st–4th Champions League, 5th–7th Europa League) or by winning the FA Cup."));
                foreach (var c in World.EuroCompetitions)
                {
                    var kind = c.Kind;
                    var open = new Button(() => UIShell.Instance.Open(new CompetitionPage(kind))) { text = $"VIEW {c.Name.ToUpperInvariant()}  ▶" }; open.AddToClassList("tool-btn"); open.style.marginTop = 8; open.style.marginLeft = 0; open.style.alignSelf = Align.FlexStart; b.Add(open);
                }
            }
            root.Add(CupPanel(World.FaCup));
            return root;
        }

        /// <summary>FA CUP sütunu: tur, kulübün eşleşmesi ya da elendiği tur, çekilmiş turlar (bizimki vurgulu), kupa hakkında not.</summary>
        private VisualElement CupPanel(DomesticCup cup)
        {
            var p = Panel(null, out var b); p.style.flexGrow = 1; p.style.flexBasis = 0; p.style.marginRight = 10;
            b.Add(Head("FA CUP", CompetitionKind.FaCup));
            if (cup == null) { b.Add(Muted("The draw is made when the draft closes (64 clubs: all of the Premier League and 44 from the lower divisions; single-match knockout).")); return p; }
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1;
            scroll.Add(Line(cup.Stage == CupStage.Finished ? $"Champions: {World.GetClub(cup.WinnerId ?? 0)?.Name}" : cup.CurrentRound.Name, "hdr-strong"));
            var ko = cup.KnockedOut(MyClub.Id);
            if (ko != null) { var l = Line($"Knocked out in the {ko.Value.round.Name.ToLowerInvariant()} by {World.GetClub(ko.Value.tie.WinnerId.Value)?.Name} ({ko.Value.tie.Aggregate}{(ko.Value.tie.PenaltyWinnerId.HasValue ? ", pens" : "")})", "muted"); l.style.color = AttrLow; scroll.Add(l); }
            else if (cup.Stage != CupStage.Finished)
            {
                var t = cup.CurrentRound.Ties.FirstOrDefault(x => x.HighId == MyClub.Id || x.LowId == MyClub.Id);
                if (t != null)
                {
                    bool home = t.LowId == MyClub.Id; var opp = World.GetClub(home ? t.HighId : t.LowId);
                    var l = Line($"{(home ? "v" : "at")} {opp?.Name}{(t.Complete ? "   " + t.Aggregate : "")}", "hdr-strong");   // tarih yok: eşleşme satırlarında zaten yazar
                    var mine = ClubLogos.NameWithLogo(opp, l.text, 26, false, "hdr-strong"); mine.style.flexGrow = 0; mine.style.marginBottom = 6;
                    var ml = mine.Q<Label>(); ml.AddToClassList("link"); ml.pickingMode = PickingMode.Position; ml.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(opp)); scroll.Add(mine);
                }
            }
            // Turlar: eşleşmeler fikstür satırı gibi (amblem 26, satır 30; insan kulüpleri mor; adlar tıklanır)
            foreach (var rd in cup.Rounds.AsEnumerable().Reverse())
            {
                if (rd != cup.CurrentRound || cup.Stage == CupStage.Finished) scroll.Add(Line(rd.Name.ToUpperInvariant(), "tiny-title"));   // mevcut turun başlığı üstte zaten var; tarih yazılmaz
                foreach (var t in rd.Ties) scroll.Add(TieRow(t));
            }
            b.Add(scroll);
            return p;
        }

        /// <summary>Kupa eşleşme satırı (Competitions özeti): alt sıradaki (ev sahibi) sağa dayalı amblemli, skor/tarih ortada, üst sıradaki solda; kazanan varsa notu.</summary>
        private VisualElement TieRow(Tie t)
        {
            var hi = World.GetClub(t.HighId); var lo = World.GetClub(t.LowId);
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fx-row");
            var a = ClubLogos.NameWithLogo(lo, lo?.Name, 26, true, "fx-home"); MarkClub(a.Q<Label>(), lo); row.Add(a);
            string mid = t.Second == null ? (t.First.Played ? $"{t.First.HomeGoals} - {t.First.AwayGoals}" : t.First.Date.ToString("d MMM", Ui))
                : t.Complete ? $"{t.GoalsOf(t.LowId)} - {t.GoalsOf(t.HighId)}" : t.First.Played ? $"{t.First.HomeGoals} - {t.First.AwayGoals}  ·  2nd {t.Second.Date.ToString("d MMM", Ui)}" : $"{t.First.Date.ToString("d MMM", Ui)} · {t.Second.Date.ToString("d MMM", Ui)}";
            var m = new Label(mid); m.AddToClassList("fx-score"); if (!t.First.Played) m.AddToClassList("muted"); row.Add(m);
            var bl = ClubLogos.NameWithLogo(hi, hi?.Name, 26, false, "fx-away"); MarkClub(bl.Q<Label>(), hi); row.Add(bl);
            if (t.Decided) { var w = new Label($"→ {World.GetClub(t.WinnerId.Value)?.Name}{(t.PenaltyWinnerId.HasValue ? " (pens)" : "")}"); w.AddToClassList("fx-note"); row.Add(w); }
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

        /// <summary>Sütun başlığı + RULES (kurallar penceresi) + OPEN (turnuva sayfası); başlığa tıklamak da sayfayı açar.</summary>
        private VisualElement Head(string title, CompetitionKind kind)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 6;
            var t = new Label(title); t.AddToClassList("panel-title"); t.AddToClassList("link"); t.style.marginBottom = 0; t.tooltip = "Open the competition page";
            t.RegisterCallback<ClickEvent>(_ => UIShell.Instance.Open(new CompetitionPage(kind)));
            row.Add(t);
            var sp = new VisualElement(); sp.AddToClassList("grow"); row.Add(sp);
            var rules = new Button(() => CompetitionRules.Show(kind, World)) { text = "RULES", tooltip = "Format, qualification and what the winner gets" }; rules.AddToClassList("tool-btn"); rules.style.marginLeft = 0; row.Add(rules);
            var open = new Button(() => UIShell.Instance.Open(new CompetitionPage(kind))) { text = "OPEN  ▶", tooltip = "Table, fixtures by matchday, stages, player stats" }; open.AddToClassList("tool-btn"); row.Add(open);
            return row;
        }

        private VisualElement EuroPanel(EuroCompetition comp, string title, CompetitionKind kind)
        {
            var p = Panel(null, out var b); p.style.flexGrow = 1; p.style.flexBasis = 0; p.style.marginRight = 10;
            b.Add(Head(title, kind));
            if (comp == null) { b.Add(Muted("The draw is made when the draft closes (36 clubs, Swiss-style league phase).")); return p; }
            bool mine = comp.Has(MyClub.Id);
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1;
            string stage = comp.Stage == EuroStage.LeaguePhase ? $"League phase · matchday {Math.Min(8, comp.LeagueMatchdaysPlayed + 1)} of 8" : EuroCompetition.StageName(comp.Stage);
            var stageL = Line(stage, "hdr-strong"); scroll.Add(stageL);
            if (comp.Stage == EuroStage.Finished && comp.WinnerId.HasValue) scroll.Add(Line($"Champions: {World.GetClub(comp.WinnerId.Value)?.Name}", "hdr-strong"));

            // Tablo en üstte
            scroll.Add(Line("TABLE", "tiny-title"));
            scroll.Add(EuroTable.Build(World, comp, MyClub.Id));

            // Eleme turları (varsa) — son tur en üstte
            foreach (var rd in comp.Rounds.AsEnumerable().Reverse())
            {
                scroll.Add(Line(rd.Name.ToUpperInvariant(), "tiny-title"));
                foreach (var t in rd.Ties)
                {
                    var hi = World.GetClub(t.HighId); var lo = World.GetClub(t.LowId);
                    string res = t.Second == null ? (t.First.Played ? $"{t.First.HomeGoals}-{t.First.AwayGoals}" : t.First.Date.ToString("d MMM", Ui))
                        : t.Complete ? $"agg {t.Aggregate}" : $"{t.First.Date.ToString("d MMM", Ui)} · {t.Second.Date.ToString("d MMM", Ui)}";
                    string win = t.Decided ? $"  → {World.GetClub(t.WinnerId.Value)?.Name}{(t.PenaltyWinnerId.HasValue ? " (pens)" : "")}" : "";
                    var l = Line($"{lo?.Name} v {hi?.Name}   {res}{win}", t.HighId == MyClub.Id || t.LowId == MyClub.Id ? "hdr-strong" : "muted");
                    scroll.Add(l);
                }
            }

            // Öbür Avrupa kupası (izleme): VIEW düğmesi — bu sezon insan kulübü Şampiyonlar Ligi'nde olmadığından tablo ve maçlar buradan açılır
            foreach (var other in World.EuroCompetitions.Where(c => c != comp))
            {
                var ok = other.Kind;
                var open = new Button(() => UIShell.Instance.Open(new CompetitionPage(ok))) { text = $"VIEW {other.Name.ToUpperInvariant()}  ▶", tooltip = "Table, fixtures and stages" }; open.AddToClassList("tool-btn"); open.style.marginTop = 10; open.style.marginLeft = 0; open.style.alignSelf = Align.FlexStart;
                scroll.Add(open);
            }
            // Kendi maçları (lig evresi) — tablonun altında
            if (mine)
            {
                scroll.Add(Line("MY LEAGUE PHASE", "tiny-title"));
                foreach (var m in comp.League.Where(m => m.HomeClubId == MyClub.Id || m.AwayClubId == MyClub.Id).OrderBy(m => m.Round))
                {
                    bool home = m.HomeClubId == MyClub.Id; var opp = World.GetClub(home ? m.AwayClubId : m.HomeClubId);
                    string res = m.Played ? $"{(home ? m.HomeGoals : m.AwayGoals)}-{(home ? m.AwayGoals : m.HomeGoals)}" : "";
                    var l = Line($"MD{m.Round}  {m.Date.ToString("dd/MM", Ui)}  {(home ? "H" : "A")}  {opp?.Name}   {res}", m.Played ? null : "muted");
                    l.AddToClassList("link"); var oc = opp; l.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(oc));
                    scroll.Add(l);
                }
            }
            b.Add(scroll);
            return p;
        }

    }

    /// <summary>Avrupa kupası lig evresi tablosu (36 satır; bölge rengi: 1–8 yeşil, 9–24 sarı, 25–36 kırmızı; kendi kulübü vurgulu; takıma tıklayınca kadro).</summary>
    public static class EuroTable
    {
        public static VisualElement Build(Core.Model.World world, EuroCompetition comp, int myClubId)
        {
            var rows = comp.Standings();
            var cols = new Columns();
            void Col(string name, string title, float w, System.Func<EuroCompetition.Standing, string> f, bool center = true)
            {
                var c = new Column { name = name, title = title, width = w };
                SquadPage.Header(c, center);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); return l; };
                c.bindCell = (e, i) =>
                {
                    var l = (Label)e; var r = rows[i]; l.text = f(r);
                    l.EnableInClassList("human", world.GetClub(r.ClubId)?.IsHuman == true); l.EnableInClassList("mine", r.ClubId == myClubId);
                    l.EnableInClassList("euro-z1", r.Zone == 1); l.EnableInClassList("euro-z2", r.Zone == 2); l.EnableInClassList("euro-z3", r.Zone == 3);
                };
                cols.Add(c);
            }
            Col("pos", "POS", 40, r => r.Rank.ToString());
            {
                var c = new Column { name = "team", title = "TEAM", width = 190 };
                SquadPage.Header(c, false);
                c.makeCell = ClubLogos.TeamCell;
                c.bindCell = (e, i) =>
                {
                    var r = rows[i]; var club = world.GetClub(r.ClubId); ClubLogos.Bind(e, club);
                    e.EnableInClassList("human", club?.IsHuman == true); e.EnableInClassList("mine", r.ClubId == myClubId);
                    e.EnableInClassList("euro-z1", r.Zone == 1); e.EnableInClassList("euro-z2", r.Zone == 2); e.EnableInClassList("euro-z3", r.Zone == 3);
                };
                cols.Add(c);
            }
            Col("p", "P", 32, r => r.P.ToString());
            Col("w", "W", 32, r => r.W.ToString()); Col("d", "D", 32, r => r.D.ToString()); Col("l", "L", 32, r => r.L.ToString());
            Col("gd", "GD", 40, r => r.GD.ToString()); Col("pts", "PTS", 44, r => r.Pts.ToString());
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
