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
    /// işaretçi takvime kilitlenir, altındaki hücre panel.Pick ile bulunur). KOPYALAMA (karar; araç şeridinde, hemen uygulanır): COPY DEFAULTS TO [Wn] — varsayılan haftayı
    /// (TrainingSchedule.DefaultFor) seçilen haftaya yazar, liste gelecek haftayla açılır ve her kopyadan sonra bir sonraki haftaya geçer; COPY [Wn] TO [Wm] — bir haftanın düzenini ve Tactical
    /// ayarlarını başka haftaya kopyalar, her kopyadan sonra iki liste de bir sonraki haftaya geçer. Gelecek haftaların satır başında, hafta numarasının yanında kırmızı ✕ o haftayı boşaltır (ClearWeek).
    /// Sağda önümüzdeki 7 gün özeti, takım antrenmanı seviyeleri ve TACTIC FAMILIARITY kutusu.
    /// TACTICAL SEANSI: her Tactical hücresinde tek çalışma vardır — diziliş, stil ve mentalite (TrainingPlanCommand). Ayarı eksik hücre GRİDİR ve altında "select tactic" yazar; Tactical hücreye ilk tık
    /// onu SEÇER (beyaz çerçeve; ayarı sağ alttaki TACTIC FAMILIARITY kutusunda açılır — kaynak düğmeleri 1 · 2 · 3 · CUSTOM ve COPY FROM PREV. TRAINING, altında üç satır: seçenek + aşinalık çubuğu), seçili hücreye
    /// ikinci tık fırçayla boyar. Tactical fırçasıyla boyanan hücre kendiliğinden seçilir. Varsayılan seçim yoktur; günü gelene kadar değiştirilebilir (kazanç o andaki ayarla işlenir), bugünün ayarsız
    /// seansı gün kilididir. COPY [Wn] TO [Wm] haftanın takvimiyle birlikte Tactical ayarlarını yalnız hedef haftaya kopyalar (TrainingPlanRepeatCommand).
    /// </summary>
    public sealed class TrainingPage : Page
    {
        public override string Id => "training";
        public override string Title => "Training";
        public override string Icon => "⚑";
        public override IReadOnlyList<string> Tabs => new[] { "Calendar", "Individual", "U21" };   // Individual: A takımının bireysel antrenmanı; U21: gençlerinki (ayrı sekme — karar)

        private const int CellH = 30, HeadH = 20, Gap = 2, MaxWeeks = 60;
        private static readonly Color PastGrey = new Color(0.27f, 0.28f, 0.32f);
        private bool _scrolledToWeek;   // geçmiş hücreler: seans rengi yerine tek gri (yazısı kalır), geçmiş haftalar takvimde durur

        private readonly Dictionary<int, (TrainingSession am, TrainingSession pm)> _edits = new Dictionary<int, (TrainingSession, TrainingSession)>();   // süren fırça darbesinin günleri (bırakınca gönderilir)
        private TrainingSession _brush = TrainingSession.Tactical;
        private TrainingSession _strokeBrush; private int _strokePointer = -1;

        private sealed class Cell { public int Day; public DayOfWeek Dow; public bool Pm; public bool Past; public VisualElement El; public Label Txt, Badge; }
        public static readonly Color UnsetGrey = new Color(0.37f, 0.38f, 0.44f);   // ayarı seçilmemiş Tactical seansı: gri, altında "select tactic"
        private int _selDay = int.MinValue; private bool _selPm;   // seçili Tactical seansı (ayarı TACTIC FAMILIARITY kutusunda)
        private Action _refreshPlan;
        private readonly List<Cell> _cells = new List<Cell>();
        private readonly Dictionary<int, (DayOfWeek dow, VisualElement fill)> _loadOf = new Dictionary<int, (DayOfWeek, VisualElement)>();   // maçsız günün yük çubuğu (boyadıkça yenilenir — RefreshLoad)
        private readonly Dictionary<VisualElement, Cell> _cellOf = new Dictionary<VisualElement, Cell>();
        private readonly Dictionary<TrainingSession, Button> _brushBtns = new Dictionary<TrainingSession, Button>();
        private Label _status;
        private Action _refreshSide;
        private bool IsTactical(Cell c) { var v = Shown(c.Day, c.Dow); return (c.Pm ? v.pm : v.am) == TrainingSession.Tactical; }
        private bool IsSel(Cell c) => c.Day == _selDay && c.Pm == _selPm;
        private void Select(Cell c)
        {
            _selDay = c == null ? int.MinValue : c.Day; _selPm = c != null && c.Pm;
            foreach (var x in _cells) x.El.EnableInClassList("sel", IsSel(x) && IsTactical(x));
            _refreshPlan?.Invoke();
        }
        private Club _club; private DateTime _today; private HashSet<int> _matchDays;
        private DateTime _firstMonday;   // takvimin ilk haftasının pazartesisi (W1; CalendarPanel kurar — kopyalama araçları hafta numarasından güne bununla gider)
        /// <summary>Kopyalama listelerinin seçili haftaları (0 tabanlı; -1 = seçilmedi): COPY DEFAULTS TO'nun hedefi (_defTo → gelecek hafta), COPY [Wn] TO [Wm]'in kaynağı ve hedefi (→ bu hafta, gelecek hafta).
        /// Her kopyadan sonra o düğmenin listeleri bir artar; gün değişince hepsi başa döner (_copyDay).</summary>
        private int _defTo = -1, _copyFrom = -1, _copyTo = -1, _copyDay = int.MinValue;
        private const float WeekDdWidth = 72f;   // hafta listelerinin eni — yalnız arayüz
        private const float CopyGap = 72f;       // COPY DEFAULTS TO [Wn] ile COPY [Wn] TO [Wm] gruplarının arası — yalnız arayüz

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
            if (tab == "Individual") { page.Add(IndividualPanel(club, false)); return page; }
            if (tab == "U21") { page.Add(IndividualPanel(club, true)); return page; }
            _club = club; _today = World.Calendar.Today.Date;
            _edits.Clear(); _strokePointer = -1;
            _cells.Clear(); _cellOf.Clear(); _brushBtns.Clear(); _loadOf.Clear();
            var matches = Session.ShownMatchesOf(Boot.LocalSeat, club.Id).ToList();   // lig fikstürü açıklanmadıysa lig maçları takvimde yok (GameSession.FixturesOut)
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
                nextText = $"Next match: {next.Date.ToString("ddd d MMM", Ui)} — {(home ? "v" : "at")} {opp?.DisplayName} · {EuroCompetition.KindName(next.Competition)}  ({(days <= 0 ? "today" : days == 1 ? "tomorrow" : days + " days")})";
            }
            head.Add(next != null ? CompLogos.Prefix(next.Competition, Muted(nextText), 16) : Muted(nextText));   // başta sıradaki maçın yarışmasının logosu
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
                var b = new Button(() => { _brush = ss; RefreshBrushes(); }) { text = TrainingSchedule.Label(s).ToUpperInvariant() };
                b.AddToClassList("trn-brush"); b.style.backgroundColor = SessionColor(s); tools.Add(b); _brushBtns[s] = b;
                b.RegisterCallback<MouseEnterEvent>(_ => UIShell.Instance?.ShowHover(b, BrushTip(ss)));   // üstüne gelince: etkilediği beceriler, kondisyon, sakatlık riski — oklarla
                b.RegisterCallback<MouseLeaveEvent>(_ => UIShell.Instance?.HideHover());
            }
            var sp = new VisualElement(); sp.AddToClassList("grow"); tools.Add(sp);
            // Haftalar: sezon başının pazartesisinden sezon sonuna (son maç haftası) kadar — geçmiş haftalar silinmez, gri kalır; açılışta bugünün haftasına kayar
            var seasonStart = _today.AddDays(-World.Calendar.DayIndex);
            var monday = seasonStart.AddDays(-(((int)seasonStart.DayOfWeek + 6) % 7));
            var lastMatch = matchByDay.Count > 0 ? matchByDay.Values.Max(m => m.Date.Date) : _today.AddDays(7 * 12);
            int weeks = Mathf.Clamp((lastMatch - monday).Days / 7 + 1, 4, MaxWeeks);
            int todayIdx = World.Calendar.DayIndex;
            _firstMonday = monday;

            // KOPYALAMA ARAÇLARI (karar): hafta listeleri satır başındaki numaralarla (W1, W2 …). Hedef listelerinde yalnız bu hafta ve sonrası vardır (geçmiş haftaya yazılmaz).
            int thisWk = Mathf.Clamp((_today - monday).Days / 7, 0, weeks - 1), nextWk = Math.Min(weeks - 1, thisWk + 1);
            var allWeeks = Enumerable.Range(0, weeks).Select(i => $"W{i + 1}").ToList();
            var futureWeeks = allWeeks.Skip(thisWk).ToList();
            DropdownField WeekDd(List<string> choices, int index, string tip)
            {
                var dd = new DropdownField(choices, Mathf.Clamp(index, 0, choices.Count - 1)) { tooltip = tip };
                dd.AddToClassList("years-dd"); dd.AddToClassList("trn-wk-dd"); dd.style.width = WeekDdWidth; dd.style.flexShrink = 0;
                return dd;
            }
            // Seçili haftalar: gün değiştiyse ya da seçim geçersizse başa (COPY DEFAULTS TO → gelecek hafta; COPY → bu hafta, gelecek hafta)
            bool newDay = _copyDay != todayIdx; _copyDay = todayIdx;
            if (newDay || _defTo < thisWk || _defTo >= weeks) _defTo = nextWk;
            if (newDay || _copyFrom < 0 || _copyFrom >= weeks || _copyTo < thisWk || _copyTo >= weeks) { _copyFrom = thisWk; _copyTo = nextWk; }
            // COPY DEFAULTS TO [Wn]: varsayılan hafta seçilen haftaya; her kopyadan sonra liste bir sonraki haftaya geçer
            var defDd = WeekDd(futureWeeks, _defTo - thisWk, "Week to fill");
            defDd.RegisterValueChangedCallback(e => { int i = futureWeeks.IndexOf(e.newValue); if (i >= 0) _defTo = thisWk + i; });
            var defaults = new Button(() =>
            {
                CopyDefaults(_defTo);
                _defTo = Math.Min(weeks - 1, _defTo + 1);
                defDd.SetValueWithoutNotify(futureWeeks[_defTo - thisWk]);
            }) { text = "COPY DEFAULTS TO", tooltip = "Fill the chosen week with the default week" };
            defaults.AddToClassList("tool-btn"); defaults.style.marginTop = 2; defaults.style.marginBottom = 2; tools.Add(defaults); tools.Add(defDd);
            // COPY [Wn] TO [Wm]: bir haftanın düzeni ve Tactical ayarları başka haftaya; her kopyadan sonra iki liste de bir sonraki haftaya geçer
            var fromDd = WeekDd(allWeeks, _copyFrom, "Week to copy from"); var toDd = WeekDd(futureWeeks, _copyTo - thisWk, "Week to copy to");
            fromDd.RegisterValueChangedCallback(e => { int i = allWeeks.IndexOf(e.newValue); if (i >= 0) _copyFrom = i; });
            toDd.RegisterValueChangedCallback(e => { int i = futureWeeks.IndexOf(e.newValue); if (i >= 0) _copyTo = thisWk + i; });
            var copy = new Button(() =>
            {
                if (!CopyWeek(_copyFrom, _copyTo)) return;
                _copyFrom = Math.Min(weeks - 1, _copyFrom + 1); _copyTo = Math.Min(weeks - 1, _copyTo + 1);
                fromDd.SetValueWithoutNotify(allWeeks[_copyFrom]); toDd.SetValueWithoutNotify(futureWeeks[_copyTo - thisWk]);
            }) { text = "COPY", tooltip = "Copy one week's sessions and Tactical settings to another week (match days skipped)" };
            copy.AddToClassList("tool-btn"); copy.style.marginTop = 2; copy.style.marginBottom = 2; copy.style.marginLeft = CopyGap; tools.Add(copy); tools.Add(fromDd);
            var toLbl = Line("TO", "tiny-title"); toLbl.style.marginTop = 0; toLbl.style.marginBottom = 0; toLbl.style.marginLeft = 6; toLbl.style.marginRight = 2; tools.Add(toLbl); tools.Add(toDd);
            body.Add(tools);

            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.flexShrink = 1;
            HookPainting(scroll);
            VisualElement thisWeekRow = null;
            for (int wk = 0; wk < weeks; wk++)
            {
                var weekStart = monday.AddDays(7 * wk);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("trn-week");
                if (_today >= weekStart && _today < weekStart.AddDays(7)) thisWeekRow = row; else if (weekStart.AddDays(7) <= _today) row.AddToClassList("past");
                // Sol: hafta no (kopyalama listelerindeki ad) + gelecek haftada kırmızı ✕ (haftayı boşalt) + AM/PM etiketleri
                var left = new VisualElement(); left.AddToClassList("trn-wk");
                var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center; top.style.height = HeadH;
                var no = new Label($"W{wk + 1}"); no.AddToClassList("trn-wkno"); top.Add(no);
                if (weekStart > _today)
                {   // yalnız gelecek haftalar: bu haftayı boşaltmak günleri seanssız geçirirdi (haftanın doluluğu pazartesi sorulur — GameSession.AskTrainingWeeks)
                    int wn = wk; var ws = weekStart;
                    var clr = new Button(() => ClearWeek(ws, wn)) { text = "✕", tooltip = "Clear this week" }; clr.AddToClassList("trn-clr"); top.Add(clr);
                }
                left.Add(top);
                var am = new Label("AM"); am.AddToClassList("trn-half"); left.Add(am);
                var pm = new Label("PM"); pm.AddToClassList("trn-half"); left.Add(pm);
                var ll = new Label("LOAD"); ll.AddToClassList("trn-half"); ll.AddToClassList("tw-loadlbl"); left.Add(ll);   // günün yük çubuğu (gelen kutusundaki takvimdeki gibi — LoadBar)
                row.Add(left);
                for (int d = 0; d < 7; d++)
                {
                    var date = weekStart.AddDays(d); int idx = DayIndexOf(date); bool past = idx < todayIdx;
                    var col = new VisualElement(); col.AddToClassList("trn-daycol"); if (d == 6) col.style.marginRight = 0;
                    var hd = new Label(date.ToString("ddd d MMM", Ui)); hd.AddToClassList("trn-day");
                    if (date == _today) hd.AddToClassList("today"); else if (past) hd.AddToClassList("past");
                    col.Add(hd);
                    bool matchDay = matchByDay.TryGetValue(idx, out var m);
                    if (matchDay) col.Add(MatchCell(club, m, past));
                    else { col.Add(MakeCell(idx, date.DayOfWeek, false, past)); col.Add(MakeCell(idx, date.DayOfWeek, true, past)); }
                    var (track, fill) = LoadBar(6, matchDay); if (past) track.AddToClassList("past"); col.Add(track);
                    if (!matchDay) { _loadOf[idx] = (date.DayOfWeek, fill); RefreshLoad(idx); }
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
            var sub = new Label("select tactic"); sub.AddToClassList("trn-cell-sub"); sub.pickingMode = PickingMode.Ignore; el.Add(sub);   // yalnız ayarı eksik Tactical hücrede görünür (.unset)
            var badge = new Label { pickingMode = PickingMode.Ignore }; badge.AddToClassList("trn-badge"); el.Add(badge);   // ayarlı Tactical hücrede sağda kaynak rozeti: 1 · 2 · 3 ya da CS (RefreshCell)
            var c = new Cell { Day = day, Dow = dow, Pm = pm, Past = past, El = el, Txt = txt, Badge = badge };
            _cells.Add(c); _cellOf[el] = c;
            return el;
        }

        /// <summary>Fırça darbesi: basınca altındaki hücre boyanır ve işaretçi takvime kilitlenir; hareket ederken altındaki hücreler (panel.Pick) boyanır; bırakınca darbe tek komutla gönderilir.
        /// Tactical hücreye ilk sol tık boyamaz, SEÇER (ayarı sağ altta açılır; geçmiş hücre de seçilir — salt okunur); seçili hücreye ikinci tık fırçayla boyar. Tactical fırçasıyla boyanan hücre seçilir.</summary>
        private void HookPainting(VisualElement grid)
        {
            Cell CellAt(UnityEngine.Vector2 pos, bool past = false) { var el = grid.panel?.Pick(pos); return el != null && _cellOf.TryGetValue(el, out var c) && (past || !c.Past) ? c : null; }
            grid.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 && e.button != 1) return;
                var c = CellAt(e.position, past: true); if (c == null) return;
                if (e.button == 0 && IsTactical(c) && !IsSel(c)) { Select(c); e.StopPropagation(); return; }
                if (c.Past) return;
                _strokeBrush = e.button == 1 ? TrainingSession.Rest : _brush; _strokePointer = e.pointerId;
                Paint(c, _strokeBrush);
                if (_strokeBrush == TrainingSession.Tactical) Select(c);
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
            var comp = new Label(label); comp.AddToClassList("trn-mcomp"); el.Add(TrnComp(m.Competition, comp));
            var who = new Label($"{(home ? "v" : "at")} {opp?.DisplayName ?? "?"}"); who.AddToClassList("trn-mopp"); el.Add(who);
            string note = m.Played ? $"{(home ? m.HomeGoals : m.AwayGoals)}–{(home ? m.AwayGoals : m.HomeGoals)}  {(m.HomeGoals == m.AwayGoals ? "D" : (m.HomeGoals > m.AwayGoals) == home ? "W" : "L")}" : home ? "HOME · no training" : "AWAY · no training";
            var n = new Label(note); n.AddToClassList("trn-mnote"); el.Add(n);
            el.tooltip = $"{EuroCompetition.KindName(m.Competition)} — {m.Date.ToString("dddd d MMMM", Ui)}";
            var oc = opp; if (oc != null) el.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(oc));
            return el;
        }

        // ---------- Gelen kutusundaki antrenman takvimi (salt okunur) ----------
        /// <summary>Günün yükü (0–6: sabah + öğleden sonra seansının yükü, TeamTraining.Load) çubuğunun rengi: hafif yeşil · orta sarı · ağır kırmızı (eşikler LoadMid / LoadHeavy); maç günü çubuğu dolu kırmızı.</summary>
        private const int LoadMid = 3, LoadHeavy = 5;

        /// <summary>Haftalık antrenman mesajının takvimi (GameSession.PostTrainingWeeks; InboxPage mesajın altına koyar): monday'den başlayan weeks hafta, her hafta başlıkta "THIS WEEK" / "NEXT WEEK"
        /// ve tarih aralığı; altında Training sayfasındaki düzen — solda AM · PM · LOAD, her gün bir sütun: gün başlığı (bugün turuncu), iki seans hücresi (seansın renginde ve adıyla; ayarı eksik Tactical
        /// gri + "select tactic"; seçilmemiş seans koyu), maç gününde tek maç hücresi (mavi, rakip amblemi, yarışma, v / at rakip, H/A ya da skor) ve günün YÜK çubuğu (0–6; maç günü dolu kırmızı).
        /// Takvim mesajın anının değil bugünün takvimidir; geçmiş günler soluk. Salt okunur: değişiklik Training sayfasında (GO TO TRAINING).</summary>
        internal static VisualElement WeeksCard(Club club, DateTime monday, int weeks)
        {
            var boot = GameBootstrap.Instance; var world = boot.World; var today = world.Calendar.Today.Date; int todayIdx = world.Calendar.DayIndex;
            int Idx(DateTime d) => (d.Date - world.Settings.SeasonStart.Date).Days;
            var matchByDay = new Dictionary<int, Match>(); foreach (var m in boot.Session.ShownMatchesOf(boot.LocalSeat, club.Id)) { int k = Idx(m.Date); if (!matchByDay.ContainsKey(k)) matchByDay[k] = m; }
            var card = new VisualElement(); card.AddToClassList("tw-card");
            for (int wk = 0; wk < weeks; wk++)
            {
                var ws = monday.Date.AddDays(7 * wk);
                var head = new Label($"{(wk == 0 ? "THIS WEEK" : wk == 1 ? "NEXT WEEK" : $"WEEK OF {ws.ToString("d MMM", UIShell.UiCulture).ToUpperInvariant()}")}  ·  {ws.ToString("d MMM", UIShell.UiCulture)} – {ws.AddDays(6).ToString("d MMM", UIShell.UiCulture)}");
                head.AddToClassList("tw-head"); card.Add(head);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("trn-week"); row.AddToClassList("tw-week");
                var left = new VisualElement(); left.AddToClassList("trn-wk"); left.AddToClassList("tw-left");
                var sp = new VisualElement(); sp.style.height = HeadH; left.Add(sp);
                foreach (var t in new[] { "AM", "PM" }) { var l = new Label(t); l.AddToClassList("trn-half"); left.Add(l); }
                var ll = new Label("LOAD"); ll.AddToClassList("trn-half"); ll.AddToClassList("tw-loadlbl"); left.Add(ll);
                row.Add(left);
                for (int d = 0; d < 7; d++)
                {
                    var date = ws.AddDays(d); int idx = Idx(date); bool past = idx < todayIdx;
                    var col = new VisualElement(); col.AddToClassList("trn-daycol"); if (d == 6) col.style.marginRight = 0; if (past) col.AddToClassList("tw-past");
                    var hd = new Label(date.ToString("ddd d MMM", UIShell.UiCulture)); hd.AddToClassList("trn-day"); if (date == today) hd.AddToClassList("today"); col.Add(hd);
                    int load; bool matchDay = matchByDay.TryGetValue(idx, out var m);
                    if (matchDay) { col.Add(WeeksMatchCell(world, club, m)); load = 6; }
                    else
                    {
                        var v = club.Training.Get(idx, date.DayOfWeek, template: false);
                        col.Add(WeeksSessionCell(club, idx, 0, v.am, past)); col.Add(WeeksSessionCell(club, idx, 1, v.pm, past));
                        load = TeamTraining.Load(v.am) + TeamTraining.Load(v.pm);
                    }
                    col.Add(LoadBar(load, matchDay).track);
                    row.Add(col);
                }
                card.Add(row);
            }
            return card;
        }

        /// <summary>Günün yük çubuğu (0–6, TeamTraining.Load): 0–2 yeşil, 3–4 sarı, 5–6 ve maç günü (dolu) kırmızı — Training sayfası ve gelen kutusundaki takvim.</summary>
        private static (VisualElement track, VisualElement fill) LoadBar(int load, bool matchDay)
        {
            var track = new VisualElement(); track.AddToClassList("tw-load");
            var fill = new VisualElement(); fill.AddToClassList("tw-load-fill"); track.Add(fill);
            SetLoad(fill, load, matchDay);
            return (track, fill);
        }
        private static void SetLoad(VisualElement fill, int load, bool matchDay)
        {
            if (matchDay) load = 6;
            fill.style.width = new Length(Mathf.Clamp01(load / 6f) * 100f, LengthUnit.Percent);
            fill.style.backgroundColor = matchDay || load >= LoadHeavy ? AttrLow : load >= LoadMid ? AttrMid : AttrHigh;
        }
        /// <summary>Training sayfasında maçsız günün yük çubuğu: gösterilen (boyanmış, henüz gönderilmemiş dahil) iki seansın yükü.</summary>
        private void RefreshLoad(int day)
        {
            if (!_loadOf.TryGetValue(day, out var l)) return;
            var v = Shown(day, l.dow); SetLoad(l.fill, TeamTraining.Load(v.am) + TeamTraining.Load(v.pm), false);
        }

        private static VisualElement WeeksSessionCell(Club club, int day, int half, TrainingSession s, bool past)
        {
            var el = new VisualElement(); el.AddToClassList("trn-cell"); el.pickingMode = PickingMode.Ignore;
            bool unset = s == TrainingSession.Tactical && !past && !club.Training.PlanComplete(day, half);
            el.style.backgroundColor = unset ? UnsetGrey : SessionColor(s);
            el.EnableInClassList("none", s == TrainingSession.None); el.EnableInClassList("unset", unset);
            var txt = new Label(TrainingSchedule.Label(s)); txt.AddToClassList("trn-cell-txt"); el.Add(txt);
            var sub = new Label("select tactic"); sub.AddToClassList("trn-cell-sub"); el.Add(sub);
            var plan = s == TrainingSession.Tactical && !unset ? club.Training.Plan(day, half) : null;   // ayarlı Tactical: sağda kaynak rozeti (Training sayfasındaki gibi — SrcBadge)
            if (plan != null && plan[0].Complete) { var badge = new Label(SrcBadge(club, plan[0])) { pickingMode = PickingMode.Ignore }; badge.AddToClassList("trn-badge"); badge.style.display = DisplayStyle.Flex; el.Add(badge); }
            return el;
        }

        /// <summary>Maç hücresinin yarışma satırı: yarışmanın logosu (12 px, beyaz) + "PREMIER LEAGUE · MATCHDAY 5", ortalı; yazı sığmazsa "…" ile kesilir. Logosuz yarışmada yalnız yazı.</summary>
        private static VisualElement TrnComp(CompetitionKind kind, Label comp)
        {
            var row = CompLogos.Prefix(kind, comp, 12, Justify.Center); if (row == comp) return comp;
            row.style.alignSelf = Align.Stretch; comp.style.alignSelf = Align.Auto; comp.style.flexShrink = 1; comp.style.minWidth = 0;
            return row;
        }

        private static VisualElement WeeksMatchCell(World world, Club club, Match m)
        {
            var el = new VisualElement(); el.AddToClassList("trn-cell"); el.AddToClassList("match"); el.style.backgroundColor = MatchColor;
            bool home = m.HomeClubId == club.Id; var opp = world.GetClub(home ? m.AwayClubId : m.HomeClubId);
            var logo = ClubLogos.Logo(opp, 26);
            if (logo != null) { logo.style.position = UnityEngine.UIElements.Position.Absolute; logo.style.left = 4; logo.style.top = 18; el.Add(logo); el.style.paddingLeft = 30; }
            string comp = m.Competition == CompetitionKind.Friendly ? "FRIENDLY" : EuroCompetition.KindName(m.Competition).ToUpperInvariant();
            var c = new Label(comp); c.AddToClassList("trn-mcomp"); el.Add(TrnComp(m.Competition, c));
            var who = new Label($"{(home ? "v" : "at")} {opp?.DisplayName ?? "?"}"); who.AddToClassList("trn-mopp"); el.Add(who);
            var n = new Label(m.Played ? $"{(home ? m.HomeGoals : m.AwayGoals)}–{(home ? m.AwayGoals : m.HomeGoals)}" : home ? "HOME" : "AWAY"); n.AddToClassList("trn-mnote"); el.Add(n);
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
            RefreshLoad(c.Day);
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

        /// <summary>COPY DEFAULTS TO [Wn]: varsayılan haftayı (TrainingSchedule.DefaultFor) wk haftasının gelecek, maçsız günlerine yazar — öteki haftalara dokunmaz. Tactical seanslarının ayarı seçilmez.</summary>
        private void CopyDefaults(int wk)
        {
            int first = DayIndexOf(_firstMonday.AddDays(7 * wk));
            foreach (var c in _cells.Where(x => !x.Pm && !x.Past && x.Day >= first && x.Day < first + 7)) SetDay(c.Day, c.Dow, TrainingSchedule.DefaultFor(c.Dow));
            Flush();
            UIShell.Instance.Toast($"Defaults copied to W{wk + 1}");
        }

        /// <summary>Hafta satırının ✕'i: monday haftasını (pazartesiden pazara; yalnız gelecek hafta) boşaltır — maçsız günlerin iki seansı da silinir, Tactical ayarlarıyla. O pazartesi hafta doldurulmadan gün ilerlemez (AskTrainingWeeks).</summary>
        private void ClearWeek(DateTime monday, int wk)
        {
            int first = DayIndexOf(monday), last = first + 6;
            foreach (var c in _cells.Where(x => !x.Pm && !x.Past && x.Day >= first && x.Day <= last && !_matchDays.Contains(x.Day))) SetDay(c.Day, c.Dow, (TrainingSession.None, TrainingSession.None));
            Flush();
            UIShell.Instance.Toast($"W{wk + 1} cleared");
        }

        /// <summary>COPY [Wn] TO [Wm]: from haftasının düzenini (haftanın gününe göre; o hafta maç günüyse varsayılan hafta) YALNIZ to haftasının gelecek, maçsız günlerine kopyalar — öteki haftalara dokunmaz;
        /// boş gün kopyalanmaz. Haftanın Tactical ayarları da hedef haftanın Tactical seanslarına gider (TrainingPlanRepeatCommand; ayarsız seans: son ayar). Aynı hafta seçildiyse kopyalanmaz (false).</summary>
        private bool CopyWeek(int from, int to)
        {
            if (from == to) { UIShell.Instance.Toast("Pick two different weeks"); return false; }
            var src = _firstMonday.AddDays(7 * from); var dst = _firstMonday.AddDays(7 * to);
            var pattern = new Dictionary<DayOfWeek, (TrainingSession am, TrainingSession pm)>();
            for (int d = 0; d < 7; d++)
            {
                var date = src.AddDays(d); int idx = DayIndexOf(date);
                pattern[date.DayOfWeek] = _matchDays.Contains(idx) ? TrainingSchedule.DefaultFor(date.DayOfWeek) : Shown(idx, date.DayOfWeek);   // kaynak haftada maç günüyse varsayılan hafta
            }
            int first = DayIndexOf(dst);
            foreach (var c in _cells.Where(x => !x.Pm && !x.Past && x.Day >= first && x.Day < first + 7))
                if (pattern[c.Dow].am != TrainingSession.None && pattern[c.Dow].pm != TrainingSession.None) SetDay(c.Day, c.Dow, pattern[c.Dow]);   // boş gün kopyalanmaz
            Flush();
            Boot.Send(new TrainingPlanRepeatCommand { WeekStart = DayIndexOf(src), To = first });
            RefreshAll();
            UIShell.Instance.Toast($"W{from + 1} copied to W{to + 1}");
            return true;
        }

        private void RefreshAll() { foreach (var c in _cells) RefreshCell(c); foreach (int d in _loadOf.Keys) RefreshLoad(d); RefreshBrushes(); RefreshStatus(); _refreshPlan?.Invoke(); }

        private void RefreshCell(Cell c)
        {
            var v = Shown(c.Day, c.Dow); var s = c.Pm ? v.pm : v.am; bool tac = s == TrainingSession.Tactical; int half = c.Pm ? 1 : 0;
            bool unset = tac && !c.Past && !_club.Training.PlanComplete(c.Day, half);   // ayarı eksik Tactical seansı: gri + "select tactic"
            c.El.style.backgroundColor = c.Past ? PastGrey : unset ? UnsetGrey : SessionColor(s);
            c.El.EnableInClassList("none", s == TrainingSession.None);
            c.El.EnableInClassList("unset", unset);
            c.El.EnableInClassList("sel", tac && IsSel(c));
            c.Txt.text = TrainingSchedule.Label(s);
            var plan = tac ? _club.Training.Plan(c.Day, half) : null;
            c.El.tooltip = plan == null ? "" : WorkText(plan[0]);
            bool badge = plan != null && !unset && plan[0].Complete;
            c.Badge.text = badge ? SrcBadge(_club, plan[0]) : ""; c.Badge.style.display = badge ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Ayarlı Tactical hücrenin sağındaki rozet — seansın kaynağı (TacticalWork.Src): taktik yuvasından seçildiyse yuvanın numarası ("1" · "2" · "3"), elle seçildiyse "CS" (custom);
        /// önceki seanstan kopyalandıysa çalışılan diziliş + stil + mentalite bugünkü yuvalardan birinin aynısıysa o yuvanın numarası, değilse "CS". Rozet Tactics sayfasının seçili yuva düğmesi gibi
        /// sarı üstüne siyah (.trn-badge); Training sayfasında ve gelen kutusundaki haftalık takvimde (WeeksSessionCell) aynı.</summary>
        private static string SrcBadge(Club club, TacticalWork w)
        {
            if (w.Src >= 1 && w.Src <= club.Tactics.Length) return w.Src.ToString();
            if (w.Src == TacticalWork.SrcPrev)
                for (int k = 0; k < club.Tactics.Length; k++)
                {
                    var t = club.Tactics[k];
                    if (t.Lineup != null && club.Familiarity.IndexOf(t.Lineup) == w.Form && (int)t.Style == w.Style && (int)t.Mentality == w.Ment) return (k + 1).ToString();
                }
            return "CS";
        }

        /// <summary>Fırça etiketi: başlık, altında satır satır ok + ne (TrainingSchedule.Effects); iyi yöndeki ok yeşil, kötü yöndeki kırmızı. Rakam yok.</summary>
        private static string BrushTip(TrainingSession s)
        {
            string Hex(UnityEngine.Color c) => UnityEngine.ColorUtility.ToHtmlStringRGB(c);
            var lines = TrainingSchedule.Effects(s).Select(x => $"<color=#{Hex(x.good ? AttrHigh : AttrLow)}>{new string(x.arrows > 0 ? '▲' : '▼', Math.Max(1, Math.Abs(x.arrows)))}</color> {x.what}");
            return $"<b>{TrainingSchedule.Label(s).ToUpperInvariant()}</b>\n" + string.Join("\n", lines);
        }
        private void RefreshBrushes() { foreach (var kv in _brushBtns) kv.Value.EnableInClassList("active", kv.Key == _brush); }

        private void RefreshStatus()
        {
            bool filled = Session.TrainingWeekFilled(_club);
            if (Holiday.On(World, _club.Id)) { _status.text = $"On holiday until {Holiday.Ends(World).ToString("d MMMM", UIShell.UiCulture)} — no training."; _refreshSide?.Invoke(); return; }   // tatil: seanslar işlemez, takvim sorulmaz
            _status.text = filled ? "This week is complete. Every week must be filled by Monday — the day will not advance until it is."
                                  : "Choose a session for every empty cell this week — the day will not advance on Monday until the week is complete.";
            _refreshSide?.Invoke();
        }

        // ---------- INDIVIDUAL · U21: oyuncu listesi + iki bireysel antrenman sütunu (NEW POSITION · ADDITIONAL FOCUS). A takımı Individual sekmesinde, U21 kendi sekmesinde (karar);
        // iki sekme aynı tablodur, her birinin FILTER'ı ve sıralaması ayrıdır (birindeki süzme ötekinin listesini gizlemez). ----------
        private readonly PlayerFilter _indFilter = new PlayerFilter(), _indFilterU21 = new PlayerFilter();   // FILTER penceresi (sekme başına)
        private readonly PlayerCols.SortState _indSort = new PlayerCols.SortState(), _indSortU21 = new PlayerCols.SortState();   // sütun sıralaması (başlığa tık; yeniden çizimde korunur; sekme başına)
        private VisualElement IndividualPanel(Club club, bool youth)
        {
            var filter = youth ? _indFilterU21 : _indFilter; var sort = youth ? _indSortU21 : _indSort;
            var root = new VisualElement(); root.style.flexGrow = 1;
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("tools"); head.style.alignItems = Align.Center;
            var title = new Label(youth ? "U21 INDIVIDUAL TRAINING" : "INDIVIDUAL TRAINING"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var hsp = new VisualElement(); hsp.AddToClassList("grow"); head.Add(hsp);
            head.Add(filter.MakeButton(() => UIShell.Instance.Rebuild()));   // FILTER penceresi (bu sekmenin listesi)
            root.Add(head);

            IEnumerable<Player> squad; if (youth) squad = World.YouthOf(club); else squad = World.PlayersOf(club);
            var rows = filter.Apply(squad.OrderBy(p => p.Position).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name));
            // AUTO PICK (karar): listede görünen oyuncuların BOŞ hücreleri tek komutla dolar (IndividualAutoCommand) — yeni mevki: oynadığı bölgeye bitişik, eğitim bitince en güçlü oynayacağı mevki;
            // ek odak: ana mevkisinin en ağırlıklı niteliklerinden kurayla. Süren çalışmaya dokunulmaz (değiştirmek ilerlemeyi sıfırlar).
            var auto = new Button(() =>
            {
                var r = Boot.Send(new IndividualAutoCommand { PlayerIds = rows.Select(p => p.Id).ToArray() });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) UIShell.Instance.Rebuild();
            }) { text = "AUTO PICK", tooltip = "Fills empty cells only" };
            auto.AddToClassList("tool-btn"); auto.style.marginLeft = 8;   // araç şeridi düğmesi (FILTER / CLEAR ile aynı boy)
            head.Add(auto);

            // Sıralama anahtarları (sütun adı → anahtar): ortak anahtarlar (ad, yaş, mevki, CA) + NEW POSITION ve ADDITIONAL FOCUS (seçilmemiş "None" bir uçta; seçilen mevki / nitelik adına göre),
            // iki PROGRESS (seçilmemiş bir uçta; ilerleme yüzdesine göre). Sıralama yokken liste mevki ve OVR sırasıyla.
            var keys = PlayerCols.DefaultKeys();
            keys["newpos"] = p => p.LearningPosition == null ? "" : IndividualTraining.Label(p.LearningPosition.Value);
            keys["prog"] = p => p.LearningPosition == null ? -1.0 : p.LearningProgress;
            keys["focus"] = p => p.FocusAttr == null ? "" : AttrInfo.Name(p.FocusAttr.Value);
            keys["fprog"] = p => p.FocusAttr == null ? -1.0 : IndividualTraining.FocusStepPercent(p);
            keys["con"] = p => p.Condition; keys["rest"] = p => TeamTraining.RestDaysLeft(World, p);   // A takımı: kondisyon ve kalan dinlenme günü
            PlayerCols.Apply(rows, keys, sort);

            var cols = new Columns();
            cols.Add(PlayerCols.Name(rows, 190));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 46, p => p.Age.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PositionCol(rows));
            // iki PROGRESS sütunu çubuktur (kırmızıdan parlak yeşile — SquadPage.ProgressCol); üstüne gelince yalnız söz: ne kadar ilerledi, ne kadar kaldı (karar: rakam ve yüzde yazılmaz)
            cols.Add(SquadPage.ProgressCol(rows, "prog", "PROGRESS", ProgW, p => p.LearningPosition == null ? (double?)null : p.LearningProgress, p => ProgressWords(p.LearningProgress, IndividualTraining.DaysLeft(p, StaffEffects.IndividualFactor(World, MyClub, p)))));   // antrenör çarpanı hızı çarpar
            cols.Add(FocusCol(rows));
            cols.Add(SquadPage.ProgressCol(rows, "fprog", "PROGRESS", ProgW, p => p.FocusAttr == null ? (double?)null : IndividualTraining.FocusStepPercent(p), FocusProgressText));
            if (!youth) { cols.Add(SquadPage.ConditionCol(rows, p => p.Condition)); cols.Add(RestCol(rows)); }   // A takımı: CON + REST (oyuncu başına dinlenme; U21 takım antrenmanında değil)
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false);
            PlayerCols.EnableSorting(lv, rows, keys, sort);
            root.Add(lv);
            return root;
        }

        private const float ProgW = 130;   // PROGRESS sütunlarının eni (yalnız arayüz)
        private string FocusProgressText(Player p)
        {
            if (p.FocusAttr == null) return "—";
            return ProgressWords(IndividualTraining.FocusStepPercent(p), IndividualTraining.FocusDaysToNextStep(p, StaffEffects.IndividualFactor(World, MyClub, p)));   // antrenör çarpanı (teknik ekip; kaleciye kaleci koçu) hızı çarpar
        }
        /// <summary>PROGRESS çubuğunun açıklaması — yalnız söz (karar: açıklamada rakam ve yüzde yok): ilerlemenin kademesi + kalan sürenin kabası. Eşikler yalnız arayüz.</summary>
        private static string ProgressWords(double percent, int daysLeft)
        {
            string done = percent < 10 ? "Just started" : percent < 35 ? "Early days" : percent < 65 ? "About halfway" : percent < 90 ? "Well on the way" : "Nearly there";
            string left = daysLeft <= 0 ? "" : daysLeft <= 4 ? "a few days to go" : daysLeft <= 10 ? "about a week to go" : daysLeft <= 24 ? "a few weeks to go" : daysLeft <= 45 ? "about a month to go" : daysLeft <= 120 ? "a few months to go" : "a long way to go";
            return left.Length == 0 ? done : done + " — " + left;
        }

        /// <summary>REST sütunu (A takımı; karar — oyuncu başına dinlenme): "None" + 1 … GameConfig.PlayerRestMaxDays gün; seçim hemen IndividualTrainingCommand (Target = Rest) ile gider. Dinlenen oyuncuda
        /// kalan gün seçili görünür (gün geçtikçe azalır). Sakat oyuncuda kapalı.</summary>
        private Column RestCol(List<Player> rows)
        {
            var c = new Column { name = "rest", title = "REST", width = RestW, resizable = true, sortable = false };
            SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var cell = new VisualElement(); cell.AddToClassList("cell"); cell.style.paddingLeft = 4; cell.style.justifyContent = Justify.Center;
                var dd = new DropdownField(new List<string> { "None" }, 0); dd.AddToClassList("years-dd"); dd.AddToClassList("ind-dd"); dd.style.width = RestW - 14;
                dd.RegisterValueChangedCallback(ev =>
                {
                    if (!(dd.userData is Player p)) return;
                    int days = 0, max = Math.Max(1, GameConfig.Current.PlayerRestMaxDays);
                    for (int d = 1; d <= max; d++) if (RestChoice(d) == ev.newValue) { days = d; break; }
                    var r = Boot.Send(new IndividualTrainingCommand { PlayerId = p.Id, Target = IndividualTarget.Rest, RestDays = days });
                    UIShell.Instance.Toast(r.Message);
                    UIShell.Instance.Rebuild();
                });
                cell.Add(dd);
                return cell;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var dd = e.Q<DropdownField>();
                int max = Math.Max(1, GameConfig.Current.PlayerRestMaxDays), left = Math.Min(max, TeamTraining.RestDaysLeft(World, p));
                var choices = new List<string> { "None" }; for (int d = 1; d <= max; d++) choices.Add(RestChoice(d));
                dd.choices = choices; dd.userData = p;
                dd.SetValueWithoutNotify(left > 0 ? RestChoice(left) : "None");
                dd.SetEnabled(!p.Injured);
                dd.tooltip = p.Injured ? "Injured" : "Days off team training";
            };
            return c;
        }
        private const float RestW = 110;   // REST sütununun eni (yalnız arayüz)
        private static string RestChoice(int days) => days == 1 ? "1 day" : $"{days} days";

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

            // TACTIC FAMILIARITY: seçili Tactical seansının ayarı — kaynak düğmeleri (1 · 2 · 3 · CUSTOM, COPY FROM PREV. TRAINING) ve üç satır: alan · seçili seçenek (açılır liste) · aşinalık çubuğu (PlanBox)
            var fam = Widget("TACTIC FAMILIARITY", out var fb, 0f); fam.style.marginRight = 0; fam.style.marginBottom = 0; fam.style.flexShrink = 0;
            _refreshPlan = () => PlanBox(club, fb);
            col.Add(fam);

            _refreshSide = () =>
            {
                // Önümüzdeki 7 gün: seans sayıları (maç günü = seans yok) ve taktik projeksiyonu
                var counts = new Dictionary<TrainingSession, int>(); foreach (var s in TrainingSchedule.All) counts[s] = 0;
                int matchDays = 0; double coachF = StaffEffects.TacticalFactor(World, club);
                for (int d = 0; d < 7; d++)
                {
                    var date = _today.AddDays(d); int idx = DayIndexOf(date);
                    if (_matchDays.Contains(idx)) { matchDays++; continue; }
                    var (a, p) = Shown(idx, date.DayOfWeek);
                    if (a != TrainingSession.None) counts[a]++; if (p != TrainingSession.None) counts[p]++;   // seçilmemiş seans sayılmaz (None palette yok → sözlükte anahtarı yok)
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
                        TeamTraining.DayTick(lv7, a, p, mdx, TeamTraining.DayFactors(World, club, idx, coach));   // × katılım payı (dinlenen oyuncular)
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
                    // Tactical satırı: ETKİN taktiğin birleşik aşinalığı (diziliş %40 + stil %40 + mentalite %20) — bugün ve 7 gün sonra (takvimdeki Tactical seansları o andaki ayarlarıyla, maç günleri etkin taktikle, günlük düşme: GameSession.ProjectFamiliarity)
                    var actTac = club.Tactic; var c1 = GameConfig.Current;
                    double famNow = club.Familiarity.Of(actTac), fam7 = Session.ProjectFamiliarity(club, 7).Of(actTac);
                    foreach (var (ses, afill, aproj, atxt) in ttRows)
                    {
                        int n = counts.TryGetValue(ses, out var cnt) ? cnt : 0;
                        double now, later; string tip;
                        if (TeamTraining.AreaOf(ses) is TrainingArea ar)
                        {
                            now = lvNow[(int)ar]; later = lv7[(int)ar];   // açıklamada seviye ve maç etkisi sayıyla yazılmaz (gizli rakam): yalnız yön
                            tip = $"{TrainingSchedule.Label(ses)}: {n} session{(n == 1 ? "" : "s")} in the next 7 days — level {(Math.Round(later) > Math.Round(now) ? "rising" : Math.Round(later) < Math.Round(now) ? "falling" : "steady")}";
                        }
                        else if (ses == TrainingSession.Tactical)
                        {
                            now = famNow; later = fam7;
                            tip = $"Tactical: {n} session{(n == 1 ? "" : "s")} in the next 7 days. Active tactic ({club.Familiarity.FormationLabel(actTac?.Lineup)} · {actTac?.StyleName} · {actTac?.MentalityName}): familiarity {TacticFamiliarity.Label(now).ToLowerInvariant()}" + (TacticFamiliarity.Label(later) != TacticFamiliarity.Label(now) ? $" → {TacticFamiliarity.Label(later).ToLowerInvariant()} in 7 days" : "");
                        }
                        else
                        {
                            now = shNow; later = sh7;
                            tip = $"Match Practice: {n} session{(n == 1 ? "" : "s")} in the next 7 days — squad match sharpness {(Math.Round(later) > Math.Round(now) ? "rising" : Math.Round(later) < Math.Round(now) ? "falling" : "steady")}";
                        }
                        afill.style.width = Length.Percent((float)Math.Max(0, Math.Min(100, now)));
                        aproj.style.left = Length.Percent((float)Math.Max(0, Math.Min(100, later)));
                        atxt.text = Arrow(later - now, 1.0); atxt.style.color = ArrowColor(later - now, 1.0);
                        atxt.tooltip = tip; afill.parent.tooltip = tip;
                    }
                    if (effMatch != null)
                    {
                        // Maça etki: alan adı + ok (nötrün üstü ▲ yeşil yardım, altı ▼ kırmızı zarar, nötr → beyaz: normalize etki ±0,0125'ten küçük — alanın tavanından bağımsız); sayılar ipucunda
                        var parts = TeamTraining.All.Select(a => { double nv = effMatch.Get(a); bool phys = a == TrainingArea.Physical; double good = phys ? -nv : nv; return $"{What(a)} <color=#{Hex(ArrowColor(good, 0.0125))}>{Arrow(good, 0.0125)}</color>"; });
                        ttMatch.text = $"Next match {(matchIn == 0 ? "today" : matchIn == 1 ? "tomorrow" : $"in {matchIn} days")}: " + string.Join(" · ", parts);
                        ttMatch.tooltip = "";   // etki satırda oklarla; yüzdesi yazılmaz (gizli rakam)
                    }
                    else { ttMatch.text = "No match in the next 7 days."; ttMatch.tooltip = ""; }
                    double perDay = trainDays == 0 ? 0 : (double)loadSum / trainDays;
                    string lvl = perDay < 1.5 ? "Low" : perDay < 3.0 ? "Normal" : perDay < 4.5 ? "High" : "Very high";
                    // Yük: yalnız kademe sözcüğü (Low · Normal · High turuncu · Very high kırmızı); yük / gün, risk çarpanı ve antrenör çarpanı hiçbir yerde yazılmaz (gizli rakam)
                    ttLoad.text = $"Training load: <color=#{Hex(perDay < 3.0 ? UnityEngine.Color.white : perDay < 4.5 ? AttrMid : AttrLow)}>{lvl}</color>";
                    if (perDay >= 3.0) ttLoad.style.color = perDay >= 4.5 ? AttrLow : AttrMid; else ttLoad.style.color = StyleKeyword.Null;
                    ttLoad.tooltip = "Training injuries follow the daily load, the player's proneness and low condition; Rest and match days carry no training risk.";
                }
            };
            return scroll;
        }

        /// <summary>TACTIC FAMILIARITY kutusunun içi. Seçili Tactical seansı (yoksa sıradaki — önce ayarı eksik olan) için: başlıkta gün · AM/PM ve ‹ › (önceki / sonraki Tactical seans); altında KAYNAK
        /// düğmeleri — 1 · 2 · 3 · CUSTOM (Tactics sayfasındaki taktik yuvası düğmeleriyle aynı renk ve ölçü), altında COPY FROM PREV. TRAINING; altında üç satır — alan adı · seçenek listesi ("—" = seçilmedi;
        /// dizilişte hazır dizilişler ve kulübün kayıtlı özel dizilişleri) · seçili seçeneğin aşinalık çubuğu (sayı ipucunda). 1 · 2 · 3 o taktiğin dizilişini (kayıtsız özel şekilse boş), stilini ve mentalitesini
        /// kopyalar (kurulmamış yuva kapalı); COPY FROM PREV. TRAINING bir önceki ayarlı Tactical seansının ayarını; listelerden elle yapılan değişiklik ayarı CUSTOM yapar. Seansın kaynağı (TacticalWork.Src) SARIDIR:
        /// kopyalanan taktik yuvası, COPY FROM PREV. TRAINING ya da CUSTOM; ayarsız seansta hiçbiri (CUSTOM kapalı). Seçim hemen TrainingPlanCommand ile gider.
        /// Geçmiş seans salt okunur. Takvimde Tactical seans yoksa etkin taktiğin üç seçeneği ve çubukları gösterilir.</summary>
        private void PlanBox(Club club, VisualElement box)
        {
            box.Clear();
            var famT = club.Familiarity;
            VisualElement Bar(out VisualElement fill) { var b = new VisualElement(); b.AddToClassList("tac-fam-bar"); fill = new VisualElement(); fill.AddToClassList("tac-fam-fill"); b.Add(fill); return b; }
            void SetBar(VisualElement bar, VisualElement fill, FamArea area, int idx)
            {
                double v = idx >= 0 && idx < famT.Values(area).Length ? famT.Values(area)[idx] : 0;
                fill.style.width = Length.Percent((float)Math.Max(0, Math.Min(100, v))); fill.style.backgroundColor = v >= 70 ? AttrHigh : v >= 45 ? AttrMid : AttrLow;
                bar.tooltip = idx < 0 ? "" : $"{famT.OptionName(area, idx)}: {TacticFamiliarity.Label(v).ToLowerInvariant()}";
            }
            string AllTip() => string.Join("\n", TacticFamiliarity.Areas.Select(a => TacticFamiliarity.AreaLabel(a) + ": " + string.Join(" · ", famT.Values(a).Select((v, i) => $"{famT.OptionName(a, i)} {TacticFamiliarity.Label(v).ToLowerInvariant()}"))));

            var tact = _cells.Where(IsTactical).OrderBy(c => c.Day).ThenBy(c => c.Pm).ToList();
            var sel = tact.FirstOrDefault(IsSel);
            if (sel == null)
            {   // seçim yok / artık Tactical değil: sıradaki Tactical seans (önce ayarı eksik olan)
                sel = tact.FirstOrDefault(c => !c.Past && !club.Training.PlanComplete(c.Day, c.Pm ? 1 : 0)) ?? tact.FirstOrDefault(c => !c.Past);
                _selDay = sel == null ? int.MinValue : sel.Day; _selPm = sel != null && sel.Pm;
                foreach (var x in _cells) x.El.EnableInClassList("sel", x == sel);
            }
            if (sel == null)
            {
                var t = club.Tactic; var hd0 = new Label("ACTIVE TACTIC"); hd0.AddToClassList("trn-plan-head"); hd0.tooltip = AllTip(); box.Add(hd0);
                foreach (var area in TacticFamiliarity.Areas)
                {
                    int idx = t == null ? -1 : area == FamArea.Formation ? famT.IndexOf(t.Lineup) : area == FamArea.Style ? (int)t.Style : (int)t.Mentality;
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("trn-plan-row");
                    var nm = new Label(TacticFamiliarity.AreaLabel(area)); nm.AddToClassList("trn-eff-name"); nm.style.width = 70; row.Add(nm);
                    var val = new Label(area == FamArea.Formation && idx < 0 && t?.Lineup != null ? t.Lineup.FormationName + " (custom)" : famT.OptionName(area, idx)); val.AddToClassList("trn-plan-val"); row.Add(val);   // kayıtsız özel şekil: satır sayıları + "(custom)", çubuğu boş
                    var bar = Bar(out var fill); SetBar(bar, fill, area, idx); row.Add(bar);
                    box.Add(row);
                }
                return;
            }

            int half = sel.Pm ? 1 : 0; int day = sel.Day;
            var live = club.Training.Get(day, sel.Dow, template: false); bool editable = !sel.Past && (sel.Pm ? live.pm : live.am) == TrainingSession.Tactical;   // darbe henüz gönderilmediyse (bırakınca gider) liste kapalı
            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center;
            var hd = new Label($"{_today.AddDays(day - World.Calendar.DayIndex).ToString("ddd d MMM", Ui)} · {(sel.Pm ? "PM" : "AM")}"); hd.AddToClassList("trn-plan-head"); hd.tooltip = AllTip(); head.Add(hd);
            var sp = new VisualElement(); sp.AddToClassList("grow"); head.Add(sp);
            var nav = tact.Where(c => !c.Past || c == sel).ToList(); int at = nav.IndexOf(sel);
            var prev = new Button(() => { if (at > 0) Select(nav[at - 1]); }) { text = "‹", tooltip = "Previous Tactical session" }; prev.AddToClassList("tool-btn"); prev.AddToClassList("trn-plan-nav"); prev.SetEnabled(at > 0); head.Add(prev);
            var next = new Button(() => { if (at >= 0 && at < nav.Count - 1) Select(nav[at + 1]); }) { text = "›", tooltip = "Next Tactical session" }; next.AddToClassList("tool-btn"); next.AddToClassList("trn-plan-nav"); next.SetEnabled(at >= 0 && at < nav.Count - 1); head.Add(next);
            box.Add(head);
            // KAYNAK düğmeleri: 1 · 2 · 3 (taktik yuvaları) · CUSTOM, altında COPY FROM PREV. TRAINING — seansın kaynağı (TacticalWork.Src) sarı
            Cell prevSet = null;
            for (int i = tact.IndexOf(sel) - 1; i >= 0 && prevSet == null; i--) if (club.Training.Plan(tact[i].Day, tact[i].Pm ? 1 : 0) != null) prevSet = tact[i];
            var srcBtns = new List<(Button btn, int src)>();
            Button custom = null;
            void MarkSrc()
            {
                bool set = club.Training.Plan(day, half) != null; int src = club.Training.Work(day, half, 0).Src;
                foreach (var (btn, v) in srcBtns) btn.EnableInClassList("active", set && v == src);
                custom.SetEnabled(editable && set);
            }
            void Apply(TacticalWork w)
            {
                var r = Boot.Send(new TrainingPlanCommand { Day = day, Half = half, Work = 0, Form = w.Form, Style = w.Style, Ment = w.Ment, Src = w.Src });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                RefreshCell(sel); _refreshSide?.Invoke(); _refreshPlan?.Invoke();
            }
            void Hover(VisualElement el, Func<string> text)
            {
                el.RegisterCallback<MouseEnterEvent>(_ => UIShell.Instance?.ShowHover(el, text()));
                el.RegisterCallback<MouseLeaveEvent>(_ => UIShell.Instance?.HideHover());
            }
            var srcRow = new VisualElement(); srcRow.AddToClassList("row"); srcRow.AddToClassList("trn-src");
            for (int i = 0; i < club.Tactics.Length; i++)
            {
                int slot = i;
                var b = new Button(() =>
                {
                    var t = club.Tactics[slot]; if (t.Lineup == null) return;
                    Apply(new TacticalWork { Form = famT.IndexOf(t.Lineup), Style = (int)t.Style, Ment = (int)t.Mentality, Src = slot + 1 });   // kayıtsız özel şekil: diziliş boş kalır (listeden seçilir)
                }) { text = (i + 1).ToString() };
                b.AddToClassList("tac-slot"); b.SetEnabled(editable && club.Tactics[i].Lineup != null);
                Hover(b, () => { var t = club.Tactics[slot]; return t.Lineup == null ? $"Tactic {slot + 1} — not set up" : $"Tactic {slot + 1}: {famT.FormationLabel(t.Lineup)} · {t.StyleName} · {t.MentalityName}"; });
                srcRow.Add(b); srcBtns.Add((b, slot + 1));
            }
            custom = new Button(() =>
            {
                if (club.Training.Plan(day, half) == null) return;
                var w = club.Training.Work(day, half, 0); w.Src = TacticalWork.SrcCustom; Apply(w);
            }) { text = "CUSTOM" };
            custom.AddToClassList("tac-slot"); custom.style.marginRight = 0;
            srcRow.Add(custom); srcBtns.Add((custom, TacticalWork.SrcCustom));
            box.Add(srcRow);
            var copyPrev = new Button(() =>
            {
                if (prevSet == null) return;
                var w = club.Training.Work(prevSet.Day, prevSet.Pm ? 1 : 0, 0); w.Src = TacticalWork.SrcPrev; Apply(w);
            }) { text = "COPY FROM PREV. TRAINING" };
            copyPrev.AddToClassList("tac-slot"); copyPrev.AddToClassList("trn-src-prev"); copyPrev.SetEnabled(editable && prevSet != null);
            if (prevSet != null) Hover(copyPrev, () => $"{_today.AddDays(prevSet.Day - World.Calendar.DayIndex).ToString("ddd d MMM", Ui)} {(prevSet.Pm ? "PM" : "AM")}: {WorkText(club.Training.Work(prevSet.Day, prevSet.Pm ? 1 : 0, 0))}");
            box.Add(copyPrev); srcBtns.Add((copyPrev, TacticalWork.SrcPrev));
            MarkSrc();

            var wk = club.Training.Work(day, half, 0);
            foreach (var area in TacticFamiliarity.Areas)
            {
                var ar = area;
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("trn-plan-row");
                var nm = new Label(TacticFamiliarity.AreaLabel(area)); nm.AddToClassList("trn-eff-name"); nm.style.width = 70; row.Add(nm);
                var choices = new List<string> { "—" }; for (int i = 0; i < famT.CountOf(area); i++) choices.Add(famT.OptionName(area, i));   // dizilişte hazır dizilişler + kulübün kayıtlı özel dizilişleri (Tactics › REGISTER)
                int cur = Math.Max(-1, Math.Min(choices.Count - 2, wk.Get(area)));
                var dd = new DropdownField(choices, cur + 1); dd.AddToClassList("years-dd"); dd.AddToClassList("trn-plan-dd"); dd.SetEnabled(editable);
                var bar = Bar(out var fill); SetBar(bar, fill, area, cur);
                dd.RegisterValueChangedCallback(e =>
                {
                    int idx = choices.IndexOf(e.newValue) - 1;
                    var w0 = club.Training.Work(day, half, 0).With(ar, idx); w0.Src = TacticalWork.SrcCustom;   // elle değişiklik: CUSTOM
                    var r = Boot.Send(new TrainingPlanCommand { Day = day, Half = half, Work = 0, Form = w0.Form, Style = w0.Style, Ment = w0.Ment, Src = w0.Src });
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); dd.SetValueWithoutNotify(choices[Math.Max(0, club.Training.Work(day, half, 0).Get(ar) + 1)]); return; }
                    SetBar(bar, fill, ar, idx); MarkSrc();
                    RefreshCell(sel); _refreshSide?.Invoke();   // hücre: ayar tamamlandıysa gri → mor; Tactical satırının 7 günlük gidişi
                });
                row.Add(dd); row.Add(bar);
                box.Add(row);
            }
        }

        /// <summary>Tactical çalışmasının kısa yazısı: diziliş · stil · mentalite ("—" = seçilmedi).</summary>
        private string WorkText(TacticalWork w) => $"{_club.Familiarity.OptionName(FamArea.Formation, w.Form)} · {TacticFamiliarity.OptionLabel(FamArea.Style, w.Style)} · {TacticFamiliarity.OptionLabel(FamArea.Mentality, w.Ment)}";
    }
}
