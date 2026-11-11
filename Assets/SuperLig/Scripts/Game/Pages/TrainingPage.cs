using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmasın

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// TRAINING: FM'deki gibi gün gün takvim — her hafta bir satır, her gün bir sütun; günde iki hücre (AM / PM). Hücreler renkli (Physical kırmızı · Attacking yeşil ·
    /// Defending mavi · Technical turkuaz · Tactical mor · Possession koyu sarı · Match Practice turuncu · Rest gri); seçilmemiş hücre koyu ve "Choose a training…" yazar
    /// (oyun başında hepsi böyledir; pazartesi hafta dolmadan gün ilerlemez). Maç günü iki hücrenin yerini tek maç hücresi alır (hepsi Süper Lig mavisi; turnuva adı yazıda; rakip amblemi, H/A, sonuç) ve boyanamaz.
    /// Geçmiş günler soluk ve kilitli, bugün başlığı turuncu. Boyama: paletten fırça seç, hücreye tıkla ya da basılı tutup sürükle; sağ tık = Rest.
    /// Onay yoktur: her fırça darbesi (tıklama ya da sürükleme) bırakılınca boyanan günler tek TrainingCommand ile hemen çekirdeğe gider (sürükleme sırasında
    /// işaretçi takvime kilitlenir, altındaki hücre panel.Pick ile bulunur). » = o haftanın düzenini sezon sonuna kadar tekrarla; DEFAULTS = gelecek günleri hafta içi
    /// şablonuna döndür — ikisi de hemen uygulanır. Sağda seans açıklamaları, önümüzdeki 7 gün özeti ve taktik aşinalığı projeksiyonu.
    /// </summary>
    public sealed class TrainingPage : Page
    {
        public override string Id => "training";
        public override string Title => "Training";
        public override string Icon => "⚑";
        public override IReadOnlyList<string> Tabs => new[] { "Calendar", "Individual" };

        private const int CellH = 30, HeadH = 20, Gap = 2, MaxWeeks = 60;
        private static readonly Color PastGrey = new Color(0.27f, 0.28f, 0.32f);
        private bool _scrolledToWeek;   // geçmiş hücreler: seans rengi yerine tek gri (yazısı kalır), geçmiş haftalar takvimde durur

        private readonly Dictionary<int, (TrainingSession am, TrainingSession pm)> _edits = new Dictionary<int, (TrainingSession, TrainingSession)>();   // süren fırça darbesinin günleri (bırakınca gönderilir)
        private TrainingSession _brush = TrainingSession.Tactical;
        private TrainingSession _strokeBrush; private int _strokePointer = -1;

        private sealed class Cell { public int Day; public DayOfWeek Dow; public bool Pm; public bool Past; public VisualElement El; public Label Txt; }
        private readonly List<Cell> _cells = new List<Cell>();
        private readonly Dictionary<VisualElement, Cell> _cellOf = new Dictionary<VisualElement, Cell>();
        private readonly Dictionary<TrainingSession, Button> _brushBtns = new Dictionary<TrainingSession, Button>();
        private Label _status;
        private Action _refreshSide;
        private Club _club; private DateTime _today; private HashSet<int> _matchDays;

        public static Color SessionColor(TrainingSession s) => s switch
        {
            TrainingSession.Physical => new Color(0.84f, 0.27f, 0.25f),     // #D64541 kırmızı
            TrainingSession.Attacking => new Color(0.18f, 0.63f, 0.26f),    // #2EA043 yeşil
            TrainingSession.Defending => new Color(0.20f, 0.47f, 0.78f),    // #3478C8 mavi
            TrainingSession.Tactical => new Color(0.56f, 0.27f, 0.68f),     // #8E44AD mor
            TrainingSession.Possession => new Color(0.85f, 0.64f, 0.0f),     // #D9A400 koyu sarı
            TrainingSession.Technical => new Color(0.13f, 0.62f, 0.62f),     // #219E9E turkuaz
            TrainingSession.MatchPractice => new Color(0.91f, 0.39f, 0.11f), // #E8641B turuncu (maç hücresi artık mavi olduğundan turuncu serbest)
            TrainingSession.None => new Color(0.16f, 0.17f, 0.21f),          // seçilmemiş: koyu zemin
            _ => new Color(0.34f, 0.35f, 0.41f)                             // #565A68 gri
        };
        /// <summary>Maç hücresi rengi — turnuvadan bağımsız Süper Lig mavisi (#3B5BDB); Europa turuncusu Possession sarısıyla karışıyordu.</summary>
        private static readonly Color MatchColor = new Color(0.23f, 0.36f, 0.86f);

        private int DayIndexOf(DateTime d) => (d.Date - World.Settings.SeasonStart.Date).Days;
        private (TrainingSession am, TrainingSession pm) Shown(int day, DayOfWeek dow) => _edits.TryGetValue(day, out var e) ? e : _club.Training.Get(day, dow, template: false);   // insan kulübü: seçilmemiş gün None

        public override VisualElement Build(string tab)
        {
            _scrolledToWeek = false;
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            if (club == null) { page.Add(Placeholder("No club.")); return page; }
            if (tab == "Individual") { page.Add(IndividualPanel(club)); return page; }
            _club = club; _today = World.Calendar.Today.Date;
            _edits.Clear(); _strokePointer = -1;
            _cells.Clear(); _cellOf.Clear(); _brushBtns.Clear();
            var matches = World.MatchesOf(club.Id).ToList();
            _matchDays = new HashSet<int>(matches.Select(m => DayIndexOf(m.Date)));
            var matchByDay = new Dictionary<int, Match>(); foreach (var m in matches) if (!matchByDay.ContainsKey(DayIndexOf(m.Date))) matchByDay[DayIndexOf(m.Date)] = m;

            // Başlık satırı
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("tools"); head.style.alignItems = Align.Center;
            var title = new Label("TRAINING"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var next = matches.Where(m => !m.Played && m.Date.Date >= _today).OrderBy(m => m.Date).FirstOrDefault();
            string nextText = "No match scheduled";
            if (next != null)
            {
                bool home = next.HomeClubId == club.Id; var opp = World.GetClub(home ? next.AwayClubId : next.HomeClubId);
                int days = (next.Date.Date - _today).Days;
                nextText = $"Next match: {next.Date.ToString("ddd d MMM", Ui)} — {(home ? "v" : "at")} {opp?.Name} · {EuroCompetition.KindName(next.Competition)}  ({(days <= 0 ? "today" : days == 1 ? "tomorrow" : days + " days")})";
            }
            head.Add(Muted(nextText));
            // Sağ üstte teknik ekip: koç sayıları ve alan çarpanları (StaffEffects; tıklanınca Staff sayfası)
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); head.Add(spacer);
            var bud = new VisualElement(); bud.AddToClassList("row"); bud.style.alignItems = Align.Center; bud.AddToClassList("link"); bud.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage("staff"));
            var bl = new Label("COACHING STAFF"); bl.AddToClassList("panel-title"); bl.style.marginBottom = 0; bl.style.marginRight = 8; bud.Add(bl);
            int nCo = StaffEffects.Count(World, club, StaffRole.Coach), nGk = StaffEffects.Count(World, club, StaffRole.GkCoach), nFi = StaffEffects.Count(World, club, StaffRole.FitnessCoach), nPh = StaffEffects.Count(World, club, StaffRole.Physio);
            var bv = new Label($"{nCo + nGk + nFi + nPh} coaches"); bv.AddToClassList("budget-big"); bud.Add(bv);
            var cf = StaffEffects.CoachFactors(World, club);
            var bp = new Label($"{nCo} general · {nGk} goalkeeping · {nFi} fitness · {nPh} physio  ·  training ×{cf.Average():0.00} (att {cf[0]:0.00} · def {cf[1]:0.00} · pos {cf[2]:0.00} · tec {cf[3]:0.00} · phy {cf[4]:0.00})"); bp.AddToClassList("muted"); bp.style.marginLeft = 8; bud.Add(bp);
            head.Add(bud);
            page.Add(head);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            body.Add(CalendarPanel(club, matchByDay));
            body.Add(SidePanel(club));
            page.Add(body);
            RefreshAll();
            return page;
        }

        // ---------- Takvim ----------
        private VisualElement CalendarPanel(Club club, Dictionary<int, Match> matchByDay)
        {
            var w = Widget("TRAINING CALENDAR", out var body, 1f); w.style.flexShrink = 1;
            body.style.flexGrow = 1; body.style.flexShrink = 1;   // kaydırma alanı widget'ın kalan yüksekliğini alsın

            // Palet + araçlar
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.style.alignItems = Align.Center; tools.style.marginBottom = 8; tools.style.flexWrap = Wrap.Wrap;   // dar pencerede DEFAULTS alt satıra sarar, kesilmez
            var bl = Line("BRUSH", "tiny-title"); bl.style.marginTop = 0; bl.style.marginBottom = 0; bl.style.marginRight = 4; tools.Add(bl);
            foreach (var s in TrainingSchedule.All)
            {
                var ss = s;
                var b = new Button(() => { _brush = ss; RefreshBrushes(); }) { text = TrainingSchedule.Label(s).ToUpperInvariant(), tooltip = TrainingSchedule.Description(s) };
                b.AddToClassList("trn-brush"); b.style.backgroundColor = SessionColor(s); tools.Add(b); _brushBtns[s] = b;
            }
            var sp = new VisualElement(); sp.AddToClassList("grow"); tools.Add(sp);
            var defaults = new Button(SetDefaults) { text = "DEFAULTS", tooltip = "Put every future day back on the weekday template" }; defaults.AddToClassList("tool-btn"); defaults.style.marginTop = 2; defaults.style.marginBottom = 2; tools.Add(defaults);
            var clear = new Button(ClearNextWeek) { text = "CLEAR NEXT WEEK", tooltip = "Empty every session of next week (Monday to Sunday)" }; clear.AddToClassList("tool-btn"); clear.style.marginTop = 2; clear.style.marginBottom = 2; clear.style.marginLeft = 6; tools.Add(clear);
            body.Add(tools);

            // Haftalar: sezon başının pazartesisinden sezon sonuna (son maç haftası) kadar — geçmiş haftalar silinmez, gri kalır; açılışta bugünün haftasına kayar
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.flexShrink = 1;
            HookPainting(scroll);
            var seasonStart = _today.AddDays(-World.Calendar.DayIndex);
            var monday = seasonStart.AddDays(-(((int)seasonStart.DayOfWeek + 6) % 7));
            VisualElement thisWeekRow = null;
            var lastMatch = matchByDay.Count > 0 ? matchByDay.Values.Max(m => m.Date.Date) : _today.AddDays(7 * 12);
            int weeks = Mathf.Clamp((lastMatch - monday).Days / 7 + 1, 4, MaxWeeks);
            int todayIdx = World.Calendar.DayIndex;
            for (int wk = 0; wk < weeks; wk++)
            {
                var weekStart = monday.AddDays(7 * wk);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("trn-week");
                if (_today >= weekStart && _today < weekStart.AddDays(7)) thisWeekRow = row; else if (weekStart.AddDays(7) <= _today) row.AddToClassList("past");
                // Sol: hafta no + tekrar düğmesi + AM/PM etiketleri
                var left = new VisualElement(); left.AddToClassList("trn-wk");
                var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center; top.style.height = HeadH;
                var no = new Label($"W{wk + 1}"); no.AddToClassList("trn-wkno"); top.Add(no);
                var ws = weekStart;
                var rep = new Button(() => RepeatWeek(ws)) { text = "»", tooltip = "Repeat this week's pattern for the rest of the season (match days skipped)" }; rep.AddToClassList("trn-rep"); top.Add(rep);
                left.Add(top);
                var am = new Label("AM"); am.AddToClassList("trn-half"); left.Add(am);
                var pm = new Label("PM"); pm.AddToClassList("trn-half"); left.Add(pm);
                row.Add(left);
                for (int d = 0; d < 7; d++)
                {
                    var date = weekStart.AddDays(d); int idx = DayIndexOf(date); bool past = idx < todayIdx;
                    var col = new VisualElement(); col.AddToClassList("trn-daycol"); if (d == 6) col.style.marginRight = 0;
                    var hd = new Label(date.ToString("ddd d MMM", Ui)); hd.AddToClassList("trn-day");
                    if (date == _today) hd.AddToClassList("today"); else if (past) hd.AddToClassList("past");
                    col.Add(hd);
                    if (matchByDay.TryGetValue(idx, out var m)) col.Add(MatchCell(club, m, past));
                    else { col.Add(MakeCell(idx, date.DayOfWeek, false, past)); col.Add(MakeCell(idx, date.DayOfWeek, true, past)); }
                    row.Add(col);
                }
                scroll.Add(row);
            }
            if (thisWeekRow != null) { var tw = thisWeekRow; scroll.RegisterCallback<GeometryChangedEvent>(_ => { if (tw.layout.height > 0 && scroll.contentContainer.layout.height > 0 && !_scrolledToWeek) { _scrolledToWeek = true; scroll.scrollOffset = new Vector2(0, Mathf.Max(0, tw.layout.yMin - 6)); } }); }   // açılışta bugünün haftası üstte
            body.Add(scroll);
            _status = Line("", "muted"); _status.style.marginTop = 6; _status.style.marginBottom = 0; body.Add(_status);
            return w;
        }

        private VisualElement MakeCell(int day, DayOfWeek dow, bool pm, bool past)
        {
            var el = new VisualElement(); el.AddToClassList("trn-cell"); if (past) el.AddToClassList("past");
            var txt = new Label(); txt.AddToClassList("trn-cell-txt"); txt.pickingMode = PickingMode.Ignore; el.Add(txt);
            var c = new Cell { Day = day, Dow = dow, Pm = pm, Past = past, El = el, Txt = txt };
            _cells.Add(c); _cellOf[el] = c;
            return el;
        }

        /// <summary>Fırça darbesi: basınca altındaki hücre boyanır ve işaretçi takvime kilitlenir; hareket ederken altındaki hücreler (panel.Pick) boyanır; bırakınca darbe tek komutla gönderilir.</summary>
        private void HookPainting(VisualElement grid)
        {
            Cell CellAt(UnityEngine.Vector2 pos) { var el = grid.panel?.Pick(pos); return el != null && _cellOf.TryGetValue(el, out var c) && !c.Past ? c : null; }
            grid.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 && e.button != 1) return;
                var c = CellAt(e.position); if (c == null) return;
                _strokeBrush = e.button == 1 ? TrainingSession.Rest : _brush; _strokePointer = e.pointerId;
                Paint(c, _strokeBrush);
                grid.CapturePointer(e.pointerId);
                e.StopPropagation();
            });
            grid.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (_strokePointer != e.pointerId || !grid.HasPointerCapture(e.pointerId)) return;
                var c = CellAt(e.position); if (c != null) Paint(c, _strokeBrush);
            });
            grid.RegisterCallback<PointerUpEvent>(e =>
            {
                if (_strokePointer != e.pointerId) return;
                if (grid.HasPointerCapture(e.pointerId)) grid.ReleasePointer(e.pointerId);
                _strokePointer = -1; Flush();
            });
            grid.RegisterCallback<PointerCaptureOutEvent>(_ => { if (_strokePointer >= 0) { _strokePointer = -1; Flush(); } });
        }

        private VisualElement MatchCell(Club club, Match m, bool past)
        {
            var el = new VisualElement(); el.AddToClassList("trn-cell"); el.AddToClassList("match"); if (past) el.AddToClassList("past");
            el.style.backgroundColor = past ? PastGrey : MatchColor;   // bütün maçlar aynı mavi (turnuva rengi seans renkleriyle karışıyordu; turnuva adı yazıda); geçmiş maç gri (skoru yazıda)
            bool home = m.HomeClubId == club.Id; var opp = World.GetClub(home ? m.AwayClubId : m.HomeClubId);
            var logo = ClubLogos.Logo(opp, 30);
            if (logo != null) { logo.style.position = UnityEngine.UIElements.Position.Absolute; logo.style.left = 6; logo.style.top = 16; el.Add(logo); el.style.paddingLeft = 36; el.style.paddingRight = 36; }
            // Turnuva adı + tur: "SÜPER LİG · MATCHDAY 5", "EUROPA LEAGUE · MATCHDAY 1", "CHAMPIONS LEAGUE · PLAY-OFF · 1ST LEG", "FA CUP · FIRST ROUND"
            string round = m.Competition == CompetitionKind.SuperLig ? $"Matchday {m.Round}" : m.Competition == CompetitionKind.FaCup ? DomesticCup.MatchLabel(m) : EuroCompetition.MatchLabel(m).Replace("League phase · ", "");
            string label = (m.Competition == CompetitionKind.Friendly ? "FRIENDLY" : $"{EuroCompetition.KindName(m.Competition)} · {round}").ToUpperInvariant();
            var comp = new Label(label); comp.AddToClassList("trn-mcomp"); el.Add(comp);
            var who = new Label($"{(home ? "v" : "at")} {opp?.Name ?? "?"}"); who.AddToClassList("trn-mopp"); el.Add(who);
            string note = m.Played ? $"{(home ? m.HomeGoals : m.AwayGoals)}–{(home ? m.AwayGoals : m.HomeGoals)}  {(m.HomeGoals == m.AwayGoals ? "D" : (m.HomeGoals > m.AwayGoals) == home ? "W" : "L")}" : home ? "HOME · no training" : "AWAY · no training";
            var n = new Label(note); n.AddToClassList("trn-mnote"); el.Add(n);
            el.tooltip = $"{EuroCompetition.KindName(m.Competition)} — {m.Date.ToString("dddd d MMMM", Ui)}";
            var oc = opp; if (oc != null) el.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(oc));
            return el;
        }

        // ---------- Boyama ----------
        private void Paint(Cell c, TrainingSession s)
        {
            var cur = Shown(c.Day, c.Dow);
            var nv = c.Pm ? (cur.am, s) : (s, cur.pm);
            if (nv == cur) return;
            SetDay(c.Day, c.Dow, nv);
            foreach (var x in _cells) if (x.Day == c.Day) RefreshCell(x);
            _refreshSide?.Invoke();
        }

        /// <summary>Günü ekrandaki hedefe getirir; kulüpteki değerle aynıysa darbeden düşer.</summary>
        private void SetDay(int day, DayOfWeek dow, (TrainingSession am, TrainingSession pm) v)
        {
            if (_club.Training.Get(day, dow, template: false) == v) _edits.Remove(day); else _edits[day] = v;
        }

        /// <summary>Darbede biriken günleri tek TrainingCommand ile gönderir; reddedilirse hücreler kulüpteki değere döner.</summary>
        private void Flush()
        {
            if (_edits.Count == 0) return;
            var days = _edits.Keys.OrderBy(d => d).ToArray();
            var r = Boot.Send(new TrainingCommand { Days = days, Am = days.Select(d => _edits[d].am).ToArray(), Pm = days.Select(d => _edits[d].pm).ToArray() });
            if (!r.Ok) UIShell.Instance.Toast(r.Message);
            _edits.Clear();
            RefreshAll();
        }

        private void SetDefaults()
        {
            foreach (var c in _cells.Where(x => !x.Pm && x.Day >= World.Calendar.DayIndex)) SetDay(c.Day, c.Dow, TrainingSchedule.DefaultFor(c.Dow));
            Flush();
        }

        /// <summary>Gelecek haftayı (bugünden sonraki ilk pazartesiden pazara) boşaltır: maçsız günlerin iki seansı da silinir. O pazartesi hafta doldurulmadan gün ilerlemez (AskTrainingWeeks).</summary>
        private void ClearNextWeek()
        {
            var monday = _today.AddDays(7 - (((int)_today.DayOfWeek + 6) % 7));
            int first = DayIndexOf(monday), last = first + 6;
            foreach (var c in _cells.Where(x => !x.Pm && x.Day >= first && x.Day <= last && !_matchDays.Contains(x.Day))) SetDay(c.Day, c.Dow, (TrainingSession.None, TrainingSession.None));
            Flush();
            UIShell.Instance.Toast($"Week of {monday.ToString("d MMM", Ui)} cleared");
        }

        /// <summary>weekStart haftasının düzenini (haftanın gününe göre; o hafta maç günüyse şablon) sonraki haftaların gelecek, maçsız günlerine kopyalar.</summary>
        private void RepeatWeek(DateTime weekStart)
        {
            var pattern = new Dictionary<DayOfWeek, (TrainingSession am, TrainingSession pm)>();
            for (int d = 0; d < 7; d++)
            {
                var date = weekStart.AddDays(d); int idx = DayIndexOf(date);
                pattern[date.DayOfWeek] = _matchDays.Contains(idx) ? TrainingSchedule.DefaultFor(date.DayOfWeek) : Shown(idx, date.DayOfWeek);   // kaynak haftada maç günüyse şablon
            }
            int firstNext = DayIndexOf(weekStart.AddDays(7));
            foreach (var c in _cells.Where(x => !x.Pm && x.Day >= firstNext && x.Day >= World.Calendar.DayIndex))
                if (pattern[c.Dow].am != TrainingSession.None && pattern[c.Dow].pm != TrainingSession.None) SetDay(c.Day, c.Dow, pattern[c.Dow]);   // boş gün kopyalanmaz
            Flush();
            UIShell.Instance.Toast($"Week of {weekStart.ToString("d MMM", Ui)} repeated for the following weeks");
        }

        private void RefreshAll() { foreach (var c in _cells) RefreshCell(c); RefreshBrushes(); RefreshStatus(); }

        private void RefreshCell(Cell c)
        {
            var v = Shown(c.Day, c.Dow); var s = c.Pm ? v.pm : v.am;
            c.El.style.backgroundColor = c.Past ? PastGrey : SessionColor(s);
            c.El.EnableInClassList("none", s == TrainingSession.None);
            c.Txt.text = TrainingSchedule.Label(s);
        }

        private void RefreshBrushes() { foreach (var kv in _brushBtns) kv.Value.EnableInClassList("active", kv.Key == _brush); }

        private void RefreshStatus()
        {
            bool filled = Session.TrainingWeekFilled(_club);
            _status.text = filled ? "This week is complete. Every week must be filled by Monday — the day will not advance until it is. DEFAULTS fills every future day with the weekday template."
                                  : "Choose a session for every empty cell this week — the day will not advance on Monday until the week is complete. DEFAULTS fills every future day with the weekday template.";
            _refreshSide?.Invoke();
        }

        // ---------- INDIVIDUAL: oyuncu listesi + iki bireysel antrenman sütunu (NEW POSITION · ADDITIONAL FOCUS) ----------
        private readonly PlayerFilter _indFilter = new PlayerFilter();   // FILTER penceresi
        private VisualElement IndividualPanel(Club club)
        {
            var root = new VisualElement(); root.style.flexGrow = 1;
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("tools"); head.style.alignItems = Align.Center;
            var title = new Label("INDIVIDUAL TRAINING"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var hsp = new VisualElement(); hsp.AddToClassList("grow"); head.Add(hsp);
            head.Add(_indFilter.MakeButton(() => UIShell.Instance.Rebuild()));   // FILTER penceresi (ilk takım + U21 listesi)
            root.Add(head);

            var rows = _indFilter.Apply(World.PlayersOf(club).OrderBy(p => p.Position).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name));
            var youth = _indFilter.Apply(World.YouthOf(club).OrderBy(p => p.Position).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name));
            var youthIds = new HashSet<int>(youth.Select(p => p.Id));
            rows.AddRange(youth);

            var cols = new Columns();
            cols.Add(SquadPage.TextCol(rows, "sq", "SQUAD", 56, p => youthIds.Contains(p.Id) ? "U21" : "First", p => youthIds.Contains(p.Id) ? "dim" : null, center: true));
            cols.Add(PlayerCols.Name(rows, 190));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 46, p => p.Age.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PositionCol(rows));
            cols.Add(SquadPage.TextCol(rows, "prog", "PROGRESS", 140, p => p.LearningPosition == null ? "—" : $"{p.LearningProgress:0}%  ·  ~{IndividualTraining.DaysLeft(p, StaffEffects.IndividualFactor(World, MyClub, p))} days", p => p.LearningPosition == null ? "dim" : "attr-hi", center: true));   // antrenör çarpanı hızı çarpar
            cols.Add(FocusCol(rows));
            cols.Add(SquadPage.TextCol(rows, "fprog", "PROGRESS", 170, FocusProgressText, p => p.FocusAttr == null ? "dim" : "attr-hi", center: true));
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false);
            root.Add(lv);
            return root;
        }

        private string FocusProgressText(Player p)
        {
            if (p.FocusAttr == null) return "—";
            int fm = p.Attributes.Fm(p.FocusAttr.Value);
            return $"{fm} → {fm + 1}  ·  {IndividualTraining.FocusStepPercent(p):0}%  ·  ~{IndividualTraining.FocusDaysToNextStep(p, StaffEffects.IndividualFactor(World, MyClub, p))} days";   // antrenör çarpanı (teknik ekip; kaleciye kaleci koçu) hızı çarpar
        }

        /// <summary>NEW POSITION sütunu: "None" + öğrenilebilecek mevkiler; seçim hemen IndividualTrainingCommand (Target=Position) ile gider.</summary>
        private Column PositionCol(List<Player> rows)
        {
            var c = new Column { name = "newpos", title = "NEW POSITION", width = 240, resizable = true, sortable = false };
            SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var cell = new VisualElement(); cell.AddToClassList("cell"); cell.style.paddingLeft = 4; cell.style.justifyContent = Justify.Center;
                var dd = new DropdownField(new List<string> { "None" }, 0); dd.AddToClassList("years-dd"); dd.AddToClassList("ind-dd"); dd.style.width = 226;
                dd.RegisterValueChangedCallback(ev =>
                {
                    if (!(dd.userData is Player p)) return;
                    Position? target = null;
                    foreach (var opt in IndividualTraining.Options(p)) if (Choice(p, opt) == ev.newValue) { target = opt; break; }
                    var r = Boot.Send(new IndividualTrainingCommand { PlayerId = p.Id, Target = IndividualTarget.Position, NewPosition = target });
                    UIShell.Instance.Toast(r.Message);
                    UIShell.Instance.Rebuild();
                });
                cell.Add(dd);
                return cell;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var dd = e.Q<DropdownField>();
                var choices = new List<string> { "None" }; choices.AddRange(IndividualTraining.Options(p).Select(o => Choice(p, o)));
                dd.choices = choices; dd.userData = p;
                dd.SetValueWithoutNotify(p.LearningPosition.HasValue ? Choice(p, p.LearningPosition.Value) : "None");
                dd.SetEnabled(choices.Count > 1);
                dd.tooltip = p.Position == Position.GK ? "Goalkeepers do not retrain" : "Position to work on — below accomplished goes to accomplished, accomplished goes to natural";
            };
            return c;
        }
        /// <summary>Açılır liste satırı: "D (L) · competent → accomplished" (bugünkü kademe → hedef kademe).</summary>
        private static string Choice(Player p, Position pos) => $"{IndividualTraining.Label(pos)} · {PositionRatingGen.Level(p.PosRating(pos)).ToLowerInvariant()} → {PositionRatingGen.Level(IndividualTraining.TargetRating(p, pos)).ToLowerInvariant()}";

        /// <summary>ADDITIONAL FOCUS sütunu: "None" + geliştirilebilecek nitelikler (grup sırasıyla, yanında bugünkü değer); seçim hemen IndividualTrainingCommand (Target=Attribute) ile gider.</summary>
        private Column FocusCol(List<Player> rows)
        {
            var c = new Column { name = "focus", title = "ADDITIONAL FOCUS", width = 190, resizable = true, sortable = false };
            SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var cell = new VisualElement(); cell.AddToClassList("cell"); cell.style.paddingLeft = 4; cell.style.justifyContent = Justify.Center;
                var dd = new DropdownField(new List<string> { "None" }, 0); dd.AddToClassList("years-dd"); dd.AddToClassList("ind-dd"); dd.style.width = 176;
                dd.RegisterValueChangedCallback(ev =>
                {
                    if (!(dd.userData is Player p)) return;
                    Attr? target = null;
                    foreach (var opt in IndividualTraining.FocusOptions(p)) if (FocusChoice(p, opt) == ev.newValue) { target = opt; break; }
                    var r = Boot.Send(new IndividualTrainingCommand { PlayerId = p.Id, Target = IndividualTarget.Attribute, FocusAttr = target });
                    UIShell.Instance.Toast(r.Message);
                    UIShell.Instance.Rebuild();
                });
                cell.Add(dd);
                return cell;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var dd = e.Q<DropdownField>();
                var choices = new List<string> { "None" }; choices.AddRange(IndividualTraining.FocusOptions(p).Select(a => FocusChoice(p, a)));
                if (p.FocusAttr.HasValue && !choices.Contains(FocusChoice(p, p.FocusAttr.Value))) choices.Add(FocusChoice(p, p.FocusAttr.Value));   // 20'ye yaklaşan odak listeden düşmüş olsa da seçili kalır
                dd.choices = choices; dd.userData = p;
                dd.SetValueWithoutNotify(p.FocusAttr.HasValue ? FocusChoice(p, p.FocusAttr.Value) : "None");
                dd.SetEnabled(choices.Count > 1);
                dd.tooltip = "Attribute to develop (current value shown)";
            };
            return c;
        }
        private static string FocusChoice(Player p, Attr a) => $"{AttrInfo.Name(a)}  {p.Attributes.Fm(a)}";

        // ---------- Sağ panel ----------
        private VisualElement SidePanel(Club club)
        {
            // Sağ sütun kaydırılır: kutular sıkışıp üst üste binmez (her kutu flexShrink 0)
            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            scroll.style.width = 330; scroll.style.flexShrink = 0; scroll.style.marginLeft = 8;
            var col = scroll.contentContainer; col.AddToClassList("wcol"); col.style.marginRight = 0;

            var sum = Widget("NEXT 7 DAYS", out var sb, 0f); sum.style.marginRight = 0; sum.style.flexShrink = 0;
            var bar = new VisualElement(); bar.AddToClassList("trn-sum-bar");
            var segs = new Dictionary<TrainingSession, VisualElement>();
            foreach (var s in TrainingSchedule.All) { var sg = new VisualElement(); sg.AddToClassList("trn-sum-seg"); sg.style.backgroundColor = SessionColor(s); bar.Add(sg); segs[s] = sg; }
            sb.Add(bar);
            var sumTxt = Line("", "trn-sum-txt"); sb.Add(sumTxt);
            col.Add(sum);

            // TAKIM ANTRENMANI: yedi seans türü, her satırda seviye çubuğu (0–100) — dolu = bugün, beyaz çizgi = nötr seviye (yalnız beş alan: nötr planın dengesi, TeamTraining.Neutral), SARI çizgi = ekrandaki takvimle
            // 7 gün sonrası, sağda yön oku. Beş alan: takımın alan seviyesi (TeamTraining.LevelsOf / DayTick). Tactical: çalışılan taktiğin aşinalığı (Tactic.ProjectFamiliarity). Match Practice: kadronun ortalama maç formu
            // (TeamTraining.SquadSharpness / ProjectSharpness). Ekranda sayı yok; sayılar ipucunda. Altında sıradaki maça beklenen etki ve haftalık yük. Home'daki TEAM TRAINING LEVELS aynı düzendir.
            var tt = Widget("TEAM TRAINING · NEXT 7 DAYS", out var ttBody, 0f); tt.style.marginRight = 0; tt.style.flexShrink = 0;
            var ttRows = new List<(TrainingSession session, VisualElement fill, VisualElement proj, Label txt)>();
            foreach (var ses in TeamTraining.DisplayRows)
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 4;
                var nm = new Label(TrainingSchedule.Label(ses)); nm.AddToClassList("trn-eff-name"); nm.style.width = 108; nm.style.fontSize = 14; row.Add(nm);
                var abar = new VisualElement(); abar.AddToClassList("tac-fam-bar"); abar.style.width = 100; abar.style.flexGrow = 0; abar.style.overflow = Overflow.Visible;
                var afill = new VisualElement(); afill.AddToClassList("tac-fam-fill"); afill.style.backgroundColor = SessionColor(ses); abar.Add(afill);
                if (TeamTraining.AreaOf(ses) is TrainingArea na)
                {   // beyaz nötr çizgisi yalnız beş alanda (Tactical ve Match Practice'in nötr seviyesi yok)
                    var neutralMark = new VisualElement(); neutralMark.AddToClassList("ht-mark"); neutralMark.AddToClassList("neutral"); neutralMark.style.left = Length.Percent((float)TeamTraining.Neutral[(int)na]); abar.Add(neutralMark);
                }
                var projMark = new VisualElement(); projMark.AddToClassList("ht-mark"); projMark.AddToClassList("proj"); abar.Add(projMark);   // sarı: 7 gün sonrası (boyadıkça güncellenir)
                row.Add(abar);
                var atxt = new Label(); atxt.AddToClassList("tac-fam-txt"); atxt.style.unityTextAlign = TextAnchor.MiddleLeft; atxt.style.whiteSpace = WhiteSpace.NoWrap; atxt.style.fontSize = 16; row.Add(atxt);
                ttBody.Add(row); ttRows.Add((ses, afill, projMark, atxt));
            }
            var ttMatch = new Label(); ttMatch.AddToClassList("muted"); ttMatch.style.fontSize = 12; ttMatch.style.marginTop = 4; ttMatch.style.whiteSpace = WhiteSpace.Normal; ttBody.Add(ttMatch);
            var ttLoad = new Label(); ttLoad.AddToClassList("muted"); ttLoad.style.fontSize = 12; ttLoad.style.whiteSpace = WhiteSpace.Normal; ttBody.Add(ttLoad);
            col.Add(tt);

            var fam = Widget("TACTIC FAMILIARITY · NEXT 7 DAYS", out var fb, 0f); fam.style.marginRight = 0; fam.style.marginBottom = 0; fam.style.flexShrink = 0;
            var famHint = new Label("TRAIN: the tactic worked on in Tactical sessions this week (● = played in matches)"); famHint.AddToClassList("muted"); famHint.style.fontSize = 10; famHint.style.marginBottom = 6; famHint.style.whiteSpace = WhiteSpace.Normal; fb.Add(famHint);
            var famTxt = new List<(int slot, Label txt)>(); var trainBtns = new List<(int slot, Button btn)>();
            for (int i = 0; i < club.Tactics.Length; i++)
            {
                var t = club.Tactics[i]; int slot = i;
                var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 6;
                var tb = new Button(() =>
                {
                    var r = Boot.Send(new TrainingTacticCommand { Slot = slot });
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                    foreach (var (s2, b2) in trainBtns) b2.EnableInClassList("active", s2 == club.TrainedTactic);
                    _refreshSide?.Invoke();
                }) { text = "TRAIN", tooltip = $"Train tactic {i + 1} this week: Tactical sessions raise its chosen style and mentality (+1.5 per session); the others fade −0.25 a day, never below their starting level" };
                tb.AddToClassList("tool-btn"); tb.AddToClassList("trn-tac-btn"); tb.EnableInClassList("active", i == club.TrainedTactic); row.Add(tb); trainBtns.Add((i, tb));
                var name = new Label($"{i + 1}{(i == club.ActiveTactic ? " ●" : "")}  {t.StyleName} · {t.Lineup?.FormationName ?? "–"}"); name.AddToClassList("trn-eff-name"); name.style.width = 130; row.Add(name);
                var fbar = new VisualElement(); fbar.AddToClassList("tac-fam-bar"); fbar.style.width = 70; fbar.style.flexGrow = 0;
                var fill = new VisualElement(); fill.AddToClassList("tac-fam-fill"); fill.style.width = Length.Percent((float)t.Familiarity);
                fill.style.backgroundColor = t.Familiarity >= 70 ? AttrHigh : t.Familiarity >= 45 ? AttrMid : AttrLow; fbar.Add(fill); row.Add(fbar);
                var txt = new Label(); txt.AddToClassList("tac-fam-txt"); txt.style.unityTextAlign = TextAnchor.MiddleLeft; row.Add(txt);
                famTxt.Add((i, txt));
                fb.Add(row);
            }
            col.Add(fam);

            _refreshSide = () =>
            {
                // Önümüzdeki 7 gün: seans sayıları (maç günü = seans yok) ve taktik projeksiyonu
                var counts = new Dictionary<TrainingSession, int>(); foreach (var s in TrainingSchedule.All) counts[s] = 0;
                int matchDays = 0; double trainedGain = 0, activeGain = 0, otherLoss = 0; double coachF = StaffEffects.TacticalFactor(World, club);   // çalışılan yuva: seanslarla (× antrenör çarpanı); etkin (oynanan) yuva: maç günü +0,5, diğer günler −0,25 (çalışılan değilse); diğerleri −0,25/gün
                for (int d = 0; d < 7; d++)
                {
                    var date = _today.AddDays(d); int idx = DayIndexOf(date);
                    if (_matchDays.Contains(idx)) { matchDays++; trainedGain += Tactic.DailyChange(true, 0); activeGain += Tactic.MatchGain; otherLoss += Tactic.DailyChange(false, 0); continue; }
                    var (a, p) = Shown(idx, date.DayOfWeek);
                    if (a != TrainingSession.None) counts[a]++; if (p != TrainingSession.None) counts[p]++;   // seçilmemiş seans sayılmaz (None palette yok → sözlükte anahtarı yok)
                    trainedGain += Tactic.DailyChange(true, TrainingSchedule.TacticalUnits(a) + TrainingSchedule.TacticalUnits(p), coachF);   // Tactical 1, Match Practice 1/3; × antrenör
                    activeGain += Tactic.DailyChange(false, 0); otherLoss += Tactic.DailyChange(false, 0);
                }
                int total = counts.Values.Sum();
                foreach (var kv in segs) { int n = counts[kv.Key]; kv.Value.style.width = Length.Percent(total == 0 ? 0 : 100f * n / total); kv.Value.style.display = n == 0 ? DisplayStyle.None : DisplayStyle.Flex; }
                sumTxt.text = string.Join("   ", TrainingSchedule.All.Where(s => counts[s] > 0).Select(s => $"{TrainingSchedule.Label(s)} {counts[s]}")) + (matchDays > 0 ? $"   ·   {matchDays} match day{(matchDays == 1 ? "" : "s")}" : "");
                // Takım antrenmanı projeksiyonu: bugünkü seviyeler, ekrandaki takvimle 7 gün (maç günü yalnız erime), sıradaki maç gününe kadar olan seviyelerin maç etkisi
                {
                    var c0 = GameConfig.Current; var coach = StaffEffects.CoachFactors(World, club);   // alan başına antrenör çarpanı
                    var lvNow = TeamTraining.LevelsOf(club); var lv7 = (double[])lvNow.Clone(); double[] lvMatch = null; int matchIn = -1; int loadSum = 0, trainDays = 0;
                    for (int d = 0; d < 7; d++)
                    {
                        var date = _today.AddDays(d); int idx = DayIndexOf(date); bool mdx = _matchDays.Contains(idx);
                        if (mdx && lvMatch == null) { lvMatch = (double[])lv7.Clone(); matchIn = d; }
                        var (a, p) = mdx ? (TrainingSession.None, TrainingSession.None) : Shown(idx, date.DayOfWeek);
                        TeamTraining.DayTick(lv7, a, p, mdx, coach);
                        if (!mdx) { loadSum += TeamTraining.Load(a) + TeamTraining.Load(p); trainDays++; }
                    }
                    var effNow = TeamTraining.EffectOf(lvNow); var eff7 = TeamTraining.EffectOf(lv7); var effMatch = lvMatch != null ? TeamTraining.EffectOf(lvMatch) : null;
                    double Pct(TrainingArea a, TrainingEffect e) => a switch { TrainingArea.Attacking => c0.TrainAttackPct, TrainingArea.Defending => c0.TrainDefendPct, TrainingArea.Possession => c0.TrainPossessionPct, TrainingArea.Technical => c0.TrainTechnicalPct, _ => c0.TrainPhysicalEnergyPct } * e.Get(a);
                    string What(TrainingArea a) => a switch { TrainingArea.Attacking => "finishing", TrainingArea.Defending => "tackling", TrainingArea.Possession => "passing", TrainingArea.Technical => "dribbling", _ => "energy loss" };
                    // Sayı ve yüzde yok (karar): yalnız ok — yükseliyor ▲ yeşil, sabit → beyaz, düşüyor ▼ kırmızı (7 günde ±1 seviyeden az = sabit); sayılar ipucunda
                    string Arrow(double delta, double dead) => delta > dead ? "▲" : delta < -dead ? "▼" : "→";
                    UnityEngine.Color ArrowColor(double delta, double dead) => delta > dead ? AttrHigh : delta < -dead ? AttrLow : UnityEngine.Color.white;
                    string Hex(UnityEngine.Color c) => UnityEngine.ColorUtility.ToHtmlStringRGB(c);
                    // Maç formu projeksiyonu (Match Practice satırı): ekrandaki takvimle 7 gün — maç günü etkin dizilişin ilk 11'i tam maç, yedekler oynamamış; maçsız gün erime + idman maçı seansları (TeamTraining.ProjectSharpness)
                    var shDays = new List<(int dayIndex, bool matchDay, int practice)>();
                    for (int d = 0; d < 7; d++)
                    {
                        var date = _today.AddDays(d); int idx = DayIndexOf(date); bool mdx = _matchDays.Contains(idx);
                        var (a, p) = mdx ? (TrainingSession.None, TrainingSession.None) : Shown(idx, date.DayOfWeek);
                        shDays.Add((idx, mdx, (a == TrainingSession.MatchPractice ? 1 : 0) + (p == TrainingSession.MatchPractice ? 1 : 0)));
                    }
                    double shNow = TeamTraining.SquadSharpness(World, club), sh7 = TeamTraining.ProjectSharpness(World, club, shDays);
                    var trainedTac = club.Tactics[club.TrainedTactic];   // Tactical satırı: çalışılan taktiğin aşinalığı; çalışılan ve oynanan aynıysa maç günleri −0,25 yerine +0,5
                    double famNow = trainedTac.Familiarity, famGain = trainedGain + (club.TrainedTactic == club.ActiveTactic ? matchDays * (Tactic.MatchGain - Tactic.DailyChange(true, 0)) : 0), fam7 = trainedTac.ProjectFamiliarity(famGain);
                    foreach (var (ses, afill, aproj, atxt) in ttRows)
                    {
                        int n = counts.TryGetValue(ses, out var cnt) ? cnt : 0;
                        double now, later; string tip;
                        if (TeamTraining.AreaOf(ses) is TrainingArea ar)
                        {
                            now = lvNow[(int)ar]; later = lv7[(int)ar]; double pe = Pct(ar, eff7); bool phys = ar == TrainingArea.Physical;
                            tip = $"{TrainingSchedule.Label(ses)}: {n} session{(n == 1 ? "" : "s")} in the next 7 days. Level {now:0} today → {later:0} in 7 days (neutral {TeamTraining.Neutral[(int)ar]:0}). In a match: {What(ar)} {(phys ? (pe >= 0 ? "−" : "+") : (pe >= 0 ? "+" : "−"))}{Math.Abs(pe):0.0}% (today {(phys ? (Pct(ar, effNow) >= 0 ? "−" : "+") : (Pct(ar, effNow) >= 0 ? "+" : "−"))}{Math.Abs(Pct(ar, effNow)):0.0}%)";
                        }
                        else if (ses == TrainingSession.Tactical)
                        {
                            now = famNow; later = fam7;
                            tip = $"Tactical: {n} session{(n == 1 ? "" : "s")} in the next 7 days. Trained tactic {club.TrainedTactic + 1} ({trainedTac.StyleName} · {trainedTac.Lineup?.FormationName ?? "–"}): familiarity {now:0} today → {later:0} in 7 days. +{Tactic.SessionGain} per session × coaching {coachF:0.00}, −{Tactic.DecayPerDay} on days without one{(club.TrainedTactic == club.ActiveTactic ? $", +{Tactic.MatchGain} on match days" : "")}.";
                        }
                        else
                        {
                            now = shNow; later = sh7;
                            tip = $"Match Practice: {n} session{(n == 1 ? "" : "s")} in the next 7 days. Squad match sharpness {now:0} today → {later:0} in 7 days: +{c0.TrainMatchPracticeSharpness} per session up to {c0.TrainMatchPracticeSharpnessCap}, −{TeamTraining.SharpnessRestLoss} every {TeamTraining.SharpnessRestEveryDays} days without a match; a full match +{TeamTraining.SharpnessStarterGain}, unused subs −{TeamTraining.SharpnessBenchLoss}. Each session also adds a quarter session to the four skill areas and +{Tactic.MatchGain} familiarity.";
                        }
                        afill.style.width = Length.Percent((float)Math.Max(0, Math.Min(100, now)));
                        aproj.style.left = Length.Percent((float)Math.Max(0, Math.Min(100, later)));
                        atxt.text = Arrow(later - now, 1.0); atxt.style.color = ArrowColor(later - now, 1.0);
                        atxt.tooltip = tip; afill.parent.tooltip = tip;
                    }
                    if (effMatch != null)
                    {
                        // Maça etki: alan adı + ok (nötrün üstü ▲ yeşil yardım, altı ▼ kırmızı zarar, nötr → beyaz); sayılar ipucunda
                        var parts = TeamTraining.All.Select(a => { double pe = Pct(a, effMatch); bool phys = a == TrainingArea.Physical; double good = phys ? -pe : pe; return $"{What(a)} <color=#{Hex(ArrowColor(good, 0.05))}>{Arrow(good, 0.05)}</color>"; });
                        ttMatch.text = $"Next match {(matchIn == 0 ? "today" : matchIn == 1 ? "tomorrow" : $"in {matchIn} days")}: " + string.Join(" · ", parts);
                        ttMatch.tooltip = string.Join("\n", TeamTraining.All.Select(a => { double pe = Pct(a, effMatch); bool phys = a == TrainingArea.Physical; return $"{What(a)} {(phys ? (pe >= 0 ? "−" : "+") : (pe >= 0 ? "+" : "−"))}{Math.Abs(pe):0.0}%"; }));
                    }
                    else { ttMatch.text = "No match in the next 7 days."; ttMatch.tooltip = ""; }
                    double perDay = trainDays == 0 ? 0 : (double)loadSum / trainDays;
                    string lvl = perDay < 1.5 ? "Low" : perDay < 3.0 ? "Normal" : perDay < 4.5 ? "High" : "Very high";
                    // Yük: yalnız kademe sözcüğü (Low · Normal · High turuncu · Very high kırmızı); yük / gün, sakatlık riski ve antrenör çarpanı ipucunda
                    ttLoad.text = $"Training load: <color=#{Hex(perDay < 3.0 ? UnityEngine.Color.white : perDay < 4.5 ? AttrMid : AttrLow)}>{lvl}</color>";
                    if (perDay >= 3.0) ttLoad.style.color = perDay >= 4.5 ? AttrLow : AttrMid; else ttLoad.style.color = StyleKeyword.Null;
                    ttLoad.tooltip = $"Load {perDay:0.0} per day (template ≈ 2.3) · injury risk ≈ ×{perDay / 2.3:0.0} of the template · coaching ×{coach.Average():0.00} (your coaches). Each session has a load (Rest 0 · Tactical, Technical, Possession 1 · Attacking, Defending 2 · Physical, Match Practice 3); training injuries follow the daily load, the player's proneness and low condition; Rest and match days carry no training risk.";
                }
                foreach (var (slot, txt) in famTxt)
                {
                    var t = club.Tactics[slot]; int trained = club.TrainedTactic;
                    double d = slot == trained ? trainedGain + (slot == club.ActiveTactic ? matchDays * (Tactic.MatchGain - Tactic.DailyChange(true, 0)) : 0) : slot == club.ActiveTactic ? activeGain : otherLoss;   // çalışılan ve oynanan aynıysa maç günleri +0,5
                    txt.text = t.FamiliarityLabel;   // sayı yok (karar): yalnız kademe adı, rengi 7 günlük gidiş (yükseliyor yeşil, düşüyor kırmızı); aşinalık ve 7 günlük değişim ipucunda
                    txt.style.color = d > 0 ? AttrHigh : AttrLow;
                    txt.tooltip = $"Familiarity {t.Familiarity:0} — {(d >= 0 ? "+" : "")}{d:0.0} in the next 7 days with this schedule";
                }
            };
            return scroll;
        }
    }
}
