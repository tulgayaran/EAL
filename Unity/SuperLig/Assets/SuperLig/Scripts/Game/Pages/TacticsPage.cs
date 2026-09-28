using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// TACTICS › Overview (ilk sürüm: yalnızca diziliş ve kadro; stil/mentalite/talimatlar sonra). Solda yeşil saha — 6 satır, 24 olası yer
    /// (forvet STL·STC·STR · WL·AMCL·AMC·AMCR·WR · ML·MCL·MC·MCR·MR · WBL·DML·DMC·DMR·WBR · DL·DCL·DC·DCR·DR · GK), 11'i dolu; ortada yedekler S1…S9; sağda kadro tablosu.
    /// Etkileşim yalnızca SÜRÜKLE-BIRAK: saha kartı, yedek satırı ya da tablodaki bir satır tutulup başka bir kartın / bir yerin / bir yedek slotunun üstüne bırakılır
    /// (doluysa yer değişir, boşsa taşınır; diziliş = dolu yerler). Boş yerler normalde görünmez, sürükleme başlayınca halkalar belirir. Tek tık (sahada, yedekte, tabloda) oyuncu sayfasını açar;
    /// sağ tık oyuncuyu kadro dışına alır. Sahanın SOLUNDA dikey TACTIC kartı: 3 taktik yuvası (Club.Tactics; her birinin stili, mentalitesi, dizilişi/kadrosu ve aşinalığı var),
    /// aşinalık çubuğu, STYLE / MENTALITY / FORMATION açılır listeleri ve AUTO PICK — saha böylece gerçek oranına yakın dar ve uzun kalır. Hamleler LineupCommand / TacticCommand ile çekirdeğe gider.
    /// </summary>
    public sealed class TacticsPage : Page
    {
        public override string Id => "tactics";
        public override string Title => "Tactics";
        public override string Icon => "◈";
        public override IReadOnlyList<string> Tabs => new[] { "Overview" };

        // Sürükle-bırak: bırakma hedefleri (eleman → yer kodu), hayalet kart, sürüklenen oyuncu
        private readonly List<(VisualElement el, string code)> _targets = new List<(VisualElement, string)>();
        private VisualElement _page, _pitch, _ghost;
        private int _dragId = -1; private bool _dragging; private UnityEngine.Vector2 _downPos;

        private static readonly float[] ColX = { 10f, 30f, 50f, 70f, 90f };
        private static readonly float[] RowY = { 9f, 25.5f, 42f, 58.5f, 75f, 91f };

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            _page = page; _targets.Clear(); _ghost = null; _dragId = -1; _dragging = false;
            var players = World.PlayersOf(club).ToList();
            if (players.Count < 11) { page.Add(Placeholder("Tactics open once you have a squad (at least 11 players).")); return page; }
            if (club.Lineup == null) Boot.Send(new LineupCommand { Op = LineupOp.AutoPick });
            var lu = club.Lineup;

            page.Add(HeaderRow(club, lu));
            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            body.Add(ControlsPanel(club, lu));
            body.Add(PitchPanel(club, lu));
            body.Add(BenchPanel(club, lu));
            body.Add(TablePanel(club, lu, players));
            page.Add(body);
            return page;
        }

        // ---------- Üst şerit: başlık, diziliş seçici, AUTO PICK, durum ----------
        private VisualElement HeaderRow(Club club, Lineup lu)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("tools"); row.style.alignItems = Align.Center;
            var title = new Label("TACTICS"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; row.Add(title);

            var spacer = new VisualElement(); spacer.AddToClassList("grow"); row.Add(spacer);
            var problems = lu.Problems(World);
            var status = new Label(problems.Count == 0 ? $"{lu.StarterCount} of 11 starters · {lu.BenchCount} of {Lineup.BenchSize} substitutes" : string.Join(" · ", problems));
            status.AddToClassList("muted"); if (problems.Count > 0) status.style.color = AttrLow; row.Add(status);
            return row;
        }

        // ---------- Saha ----------
        private VisualElement PitchPanel(Club club, Lineup lu)
        {
            // Saha 105×68 oranına yakın: 420 px panelde ~400 px en, 600 px boy (5'li satırda 80 px kartlar 84 px aralıkla)
            var w = Widget("LINEUP", out var body, 0f); w.style.width = 420; w.style.flexShrink = 0;
            var pitch = new VisualElement(); pitch.AddToClassList("tac-pitch"); _pitch = pitch;
            // Çizgiler: orta çizgi, orta yuvarlak, ceza sahaları, kale alanları
            foreach (var cls in new[] { "tac-half", "tac-circle", "tac-box-top", "tac-box-bottom", "tac-six-top", "tac-six-bottom" }) { var l = new VisualElement(); l.AddToClassList(cls); l.pickingMode = PickingMode.Ignore; pitch.Add(l); }

            var x = CardPositions(lu); _cardBySlot.Clear();
            foreach (var slot in Lineup.Pitch)
            {
                var pid = lu.PlayerAt(slot.Code);
                VisualElement el = pid.HasValue ? PlayerCard(World.GetPlayer(pid.Value), slot, lu) : EmptySlot(slot);
                if (pid.HasValue) _cardBySlot[slot.Code] = el;
                el.style.position = UnityEngine.UIElements.Position.Absolute;
                el.style.left = new Length(pid.HasValue && x.TryGetValue(slot.Code, out var px) ? px : ColX[slot.Col], LengthUnit.Percent);
                el.style.top = new Length(RowY[slot.Row], LengthUnit.Percent);
                el.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                pitch.Add(el);
            }
            body.Add(pitch);
            return w;
        }

        /// <summary>Sahanın solundaki dikey TACTIC kartı: 3 yuva (1·2·3; etkin olan vurgulu), aşinalık çubuğu, STYLE / MENTALITY / FORMATION açılır listeleri, AUTO PICK.
        /// Stil değişince aşinalık yarıya iner, mentalite −10, diziliş −15; etkin taktik her gün +1,5 (Unfamiliar → Awkward → Competent → Accomplished → Fluid).</summary>
        private VisualElement ControlsPanel(Club club, Lineup lu)
        {
            var t = club.Tactic;
            var w = Widget("TACTIC", out var body, 0f); w.style.width = 216; w.style.flexShrink = 0;
            Label VLbl(string text, bool first = false) { var l = new Label(text); l.AddToClassList("tac-vlbl"); if (first) l.style.marginTop = 0; return l; }

            // Yuvalar
            var slots = new VisualElement(); slots.AddToClassList("row"); slots.style.marginBottom = 4;
            for (int i = 0; i < club.Tactics.Length; i++)
            {
                int slot = i; var ti = club.Tactics[i];
                var b = new Button(() => { var r = Boot.Send(new TacticCommand { Op = TacticOp.Select, Slot = slot }); if (!r.Ok) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); }) { text = (i + 1).ToString() };
                b.AddToClassList("tac-slot"); if (i == club.ActiveTactic) b.AddToClassList("active");
                b.tooltip = $"Tactic {i + 1}: {ti.StyleName} · {ti.MentalityName} · {ti.Lineup?.FormationName ?? "no lineup yet"} · familiarity {ti.Familiarity:0}% ({ti.FamiliarityLabel})";
                if (i == club.Tactics.Length - 1) b.style.marginRight = 0;
                slots.Add(b);
            }
            body.Add(slots);

            // Aşinalık
            var famLbl = VLbl("FAMILIARITY"); famLbl.tooltip = "Grows daily while the tactic is active (≈ 2 months to full); drops when you change style (halved), mentality (−10) or formation (−15)";
            body.Add(famLbl);
            var famRow = new VisualElement(); famRow.AddToClassList("row"); famRow.style.alignItems = Align.Center;
            var bar = new VisualElement(); bar.AddToClassList("tac-fam-bar");
            var fill = new VisualElement(); fill.AddToClassList("tac-fam-fill"); fill.style.width = new Length((float)t.Familiarity, LengthUnit.Percent);
            fill.style.backgroundColor = t.Familiarity >= 70 ? AttrHigh : t.Familiarity >= 45 ? AttrMid : AttrLow;
            bar.Add(fill); famRow.Add(bar);
            var famPct = new Label($"{t.Familiarity:0}%"); famPct.AddToClassList("tac-fam-txt"); famPct.style.minWidth = 40; famRow.Add(famPct);
            body.Add(famRow);
            var famName = new Label(t.FamiliarityLabel); famName.AddToClassList("tac-fam-name"); body.Add(famName);

            // Stil
            body.Add(VLbl("STYLE"));
            var styles = Tactic.Styles.Select(Tactic.StyleLabel).ToList();
            var ddStyle = new DropdownField(styles, styles.IndexOf(t.StyleName)) { tooltip = "Tactical style — the team's game plan (match effects arrive with the match engine); changing it halves familiarity" };
            ddStyle.AddToClassList("years-dd"); ddStyle.AddToClassList("tac-dd");
            ddStyle.RegisterValueChangedCallback(e => { var r = Boot.Send(new TacticCommand { Op = TacticOp.SetStyle, Slot = club.ActiveTactic, Style = e.newValue }); if (!r.Ok) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); });
            body.Add(ddStyle);

            // Mentalite
            body.Add(VLbl("MENTALITY"));
            var ments = Tactic.Mentalities.Select(Tactic.MentalityLabel).ToList();
            var ddMent = new DropdownField(ments, ments.IndexOf(t.MentalityName)) { tooltip = "Mentality — how much risk the team takes; changing it costs 10 familiarity" };
            ddMent.AddToClassList("years-dd"); ddMent.AddToClassList("tac-dd");
            ddMent.RegisterValueChangedCallback(e => { var r = Boot.Send(new TacticCommand { Op = TacticOp.SetMentality, Slot = club.ActiveTactic, Mentality = e.newValue }); if (!r.Ok) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); });
            body.Add(ddMent);

            // Diziliş
            body.Add(VLbl("FORMATION"));
            var names = Lineup.Formations.Select(f => f.name).ToList();
            string cur = lu.FormationName;
            if (!names.Contains(cur)) names.Insert(0, cur + " (custom)");
            var ddForm = new DropdownField(names, names.Contains(cur) ? names.IndexOf(cur) : 0) { tooltip = "Formation — starters are re-fitted to the new shape; drag a player to an empty spot to make your own. Changing it costs 15 familiarity" };
            ddForm.AddToClassList("years-dd"); ddForm.AddToClassList("tac-dd");
            ddForm.RegisterValueChangedCallback(e =>
            {
                var f = (e.newValue ?? "").Split(' ')[0];
                if (!Lineup.Formations.Any(x => x.name == f)) return;
                var r = Boot.Send(new LineupCommand { Op = LineupOp.SetFormation, Formation = f });
                if (!r.Ok) UIShell.Instance.Toast(r.Message);
                UIShell.Instance.Rebuild();
            });
            body.Add(ddForm);

            // Otomatik seçim
            var auto = new Button(() => { var r = Boot.Send(new LineupCommand { Op = LineupOp.AutoPick }); if (!r.Ok) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); }) { text = "AUTO PICK", tooltip = "Best XI + 9 substitutes by ability, in the current formation" };
            auto.AddToClassList("tool-btn"); auto.AddToClassList("tac-auto"); body.Add(auto);
            return w;
        }

        /// <summary>Dolu kartların yatay konumu (FM gibi araları kapanır): kanat yerler (sütun 0/4) sabit %10/%90; satırın orta yerleri dolu olanlara göre eşit aralıklı —
        /// satırda kanat da doluysa %10–%90 arası (k+1) parçaya (4'lü defans: DCL %36,7 · DCR %63,3; 5'li: %30/%50/%70), kanat yoksa 1 → %50, 2 → %37/%63, 3 → %25/%50/%75.
        /// Tek stoper kalırsa ortaya gelir. Sürükleme sırasında kartlar kendi sütununa döner (boş yerlerin halkaları açıkta kalsın diye); bırakınca yeniden kapanır.</summary>
        private static Dictionary<string, float> CardPositions(Lineup lu, bool columns = false)
        {
            var pos = new Dictionary<string, float>();
            for (int r = 0; r < Lineup.Rows; r++)
            {
                var occ = Lineup.Pitch.Where(sl => sl.Row == r && lu.PlayerAt(sl.Code).HasValue).OrderBy(sl => sl.Col).ToList();
                if (columns) { foreach (var sl in occ) pos[sl.Code] = ColX[sl.Col]; continue; }
                bool wide = occ.Any(sl => sl.Col == 0 || sl.Col == 4);
                var central = occ.Where(sl => sl.Col >= 1 && sl.Col <= 3).ToList();
                foreach (var sl in occ) if (sl.Col == 0) pos[sl.Code] = 10f; else if (sl.Col == 4) pos[sl.Code] = 90f;
                int k = central.Count;
                for (int i = 0; i < k; i++)
                    pos[central[i].Code] = wide ? 10f + 80f * (i + 1) / (k + 1) : k == 1 ? 50f : k == 2 ? (i == 0 ? 37f : 63f) : 25f + 25f * i;
            }
            return pos;
        }

        private readonly Dictionary<string, VisualElement> _cardBySlot = new Dictionary<string, VisualElement>();

        /// <summary>Kartları yeniden yerleştirir: sürüklerken sütun düzeni, değilse kapanmış düzen.</summary>
        private void LayoutCards(bool columns)
        {
            var lu = MyClub?.Lineup; if (lu == null) return;
            var x = CardPositions(lu, columns);
            foreach (var kv in _cardBySlot) if (x.TryGetValue(kv.Key, out var px)) kv.Value.style.left = new Length(px, LengthUnit.Percent);
        }

        /// <summary>Sahadaki oyuncu kartı: üstte yer kodu (mevki grubunun rengi), altta ad; mevkisi tutmuyorsa turuncu "!". Tık → oyuncu sayfası; sürükle → taşı; sağ tık → kadro dışı.</summary>
        private VisualElement PlayerCard(Player p, PitchSlot slot, Lineup lu)
        {
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList(SquadPage.SlotGroupClass(slot.Code));
            var head = new VisualElement(); head.AddToClassList("tac-card-head");
            var code = new Label(slot.Code); code.AddToClassList("tac-card-code"); head.Add(code);
            card.Add(head);
            var name = new Label(ShortName(p.Name)); name.AddToClassList("tac-card-name"); card.Add(name);
            // Yerdeki yıldız: oyuncunun bu yerde (aşinalık cezasıyla) gücü; ana mevkisinden farklı bir rol oynuyorsa altında hangi mevki
            var (bestPos, bestOvr) = PositionFit.BestAtSlot(p, slot);
            double starsHere = StarRating.FromOvr(bestOvr);
            var fam = PositionFit.FamiliarityAtSlot(p, slot);   // WBL/WBR: türetilmiş kanat bek kademesi
            var stars = MakeStars(starsHere, false, 9); stars.AddToClassList("tac-card-stars"); stars.pickingMode = PickingMode.Ignore; card.Add(stars);
            card.tooltip = $"{p.Name} · {PositionFormat.Fm(p.Position, p.AltPositions)} · {p.Age} · {slot.Title}\n{starsHere:0.0}★ here ({PositionFit.Label(fam).ToLowerInvariant()}{(fam != Familiarity.Natural ? $" — {p.CurrentStars:0.0}★ in his own position" : "")})\nDrag to move · click: player page · right-click: drop from squad";
            RightClickDrops(card, p);
            Draggable(card, _ => p, OpenPlayer);
            _targets.Add((card, slot.Code));
            return card;
        }

        /// <summary>Boş yer: halka + kod; yalnızca sürükleme sırasında görünür (USS: .tac-pitch.dragging .tac-empty).</summary>
        private VisualElement EmptySlot(PitchSlot slot)
        {
            var box = new VisualElement(); box.AddToClassList("tac-empty");
            var dot = new VisualElement(); dot.AddToClassList("tac-empty-dot"); box.Add(dot);
            var code = new Label(slot.Code); code.AddToClassList("tac-empty-code"); box.Add(code);
            box.tooltip = slot.Title;
            _targets.Add((box, slot.Code));
            return box;
        }

        // ---------- Yedekler ----------
        private VisualElement BenchPanel(Club club, Lineup lu)
        {
            var w = Widget($"SUBS · {lu.BenchCount}/{Lineup.BenchSize}", out var body, 0f); w.style.width = 150; w.style.flexShrink = 0;
            for (int i = 1; i <= Lineup.BenchSize; i++)
            {
                string code = "S" + i;
                var pid = lu.PlayerAt(code);
                var row = new VisualElement(); row.AddToClassList("tac-sub");
                if (pid.HasValue)
                {
                    var p = World.GetPlayer(pid.Value);
                    var badge = new Label(code); badge.AddToClassList("slot-badge"); badge.AddToClassList("bench"); badge.style.width = 30; row.Add(badge);
                    var col = new VisualElement(); col.style.flexGrow = 1; col.style.marginLeft = 6; col.style.justifyContent = Justify.Center;
                    var name = new Label(ShortName(p.Name)); name.AddToClassList("tac-sub-name"); col.Add(name);
                    var pos = new Label(PositionFormat.Fm(p.Position, p.AltPositions)); pos.AddToClassList("tac-sub-pos"); col.Add(pos);
                    row.Add(col);
                    row.tooltip = $"{p.Name} · {p.Age}\nDrag onto the pitch or another player · click: player page · right-click: drop from squad";
                    RightClickDrops(row, p);
                    Draggable(row, _ => p, OpenPlayer);
                }
                else
                {
                    row.AddToClassList("empty");
                    var badge = new Label(code); badge.AddToClassList("slot-badge"); badge.AddToClassList("out"); badge.style.width = 30; row.Add(badge);
                    var name = new Label("—"); name.AddToClassList("tac-sub-pos"); name.style.marginLeft = 6; row.Add(name);
                    row.tooltip = "Empty bench slot — drop a player here";
                }
                _targets.Add((row, code));
                body.Add(row);
            }
            return w;
        }

        // ---------- Kadro tablosu ----------
        private VisualElement TablePanel(Club club, Lineup lu, List<Player> players)
        {
            var w = Widget("SQUAD", out var body, 1f); w.style.marginRight = 0; body.style.flexGrow = 1;
            var rows = players.OrderBy(p => Lineup.Order(lu.SlotOf(p.Id))).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name).ToList();
            // Sıkışık sütunlar (sayfada taktik stili / mentalite paneline yer kalsın): PKD · INF · NAME · POS · CA · PA · CON · SHP · MOR · LAST 5 · AV 5 · APPS · GLS · AST · AV RAT
            var cols = new Columns();
            cols.Add(SquadPage.SlotCol(rows, lu));
            cols.Add(SquadPage.InfCol(rows));
            cols.Add(SquadPage.TextCol(rows, "name", "NAME", 140, p => p.Name));
            cols.Add(SquadPage.TextCol(rows, "pos", "POS", 96, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.StarCol(rows, "ca", "CA", p => { var code = lu.SlotOf(p.Id); if (Lineup.IsBenchCode(code) || code == "-" ) return Knowledge.CaRange(World, MyClub, p); double st = PositionFit.StarsAtSlot(p, code); return (st, st); }, false, 80));   // ilk 11: yerdeki yıldız
            cols.Add(PlayerCols.Pa(rows, 80));
            cols.Add(SquadPage.IconCol(rows, "con", "CON", p => p.Condition, "Condition"));
            cols.Add(SquadPage.IconCol(rows, "shp", "SHP", p => p.Sharpness, "Match sharpness"));
            cols.Add(SquadPage.MoraleCol(rows));   // FM ok göstergesi (Squad ile aynı)
            cols.Add(SquadPage.Last5Col(rows, 84, "LAST 5"));
            cols.Add(SquadPage.TextCol(rows, "l5av", "AV 5", 46, p => p.RecentRatings.Count == 0 ? "-" : p.AvgRatingLast(5).ToString("0.00"), p => p.RecentRatings.Count == 0 ? "dim" : SquadPage.RatingClass(p.AvgRatingLast(5)), center: true));
            cols.Add(SquadPage.TextCol(rows, "apps", "APPS", 50, p => p.SubApps > 0 ? $"{p.Apps} ({p.SubApps})" : p.Apps.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "gls", "GLS", 40, p => p.Goals.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "ast", "AST", 40, p => p.Assists.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "avr", "AV RAT", 54, p => p.RecentRatings.Count == 0 ? "-" : p.AvgRating.ToString("0.00"), p => p.RecentRatings.Count == 0 ? "dim" : SquadPage.RatingClass(p.AvgRating), center: true));
            var lv = SquadPage.MakeList(rows, cols, openOnClick: false);   // tık/sürükle aşağıda kendi işleyicimizle (listenin seçimi yalnızca vurgu)
            // İmlecin altındaki satır: kaydırma içeriğinin yerel koordinatı / sabit satır yüksekliği (içerik kaydırmayı içerir; başlık içeriğin dışında)
            Player RowAt(UnityEngine.Vector2 worldPos)
            {
                var sv = lv.Q<ScrollView>(); if (sv == null) return null;
                var local = sv.contentContainer.WorldToLocal(worldPos);
                if (local.y < 0) return null;
                int idx = (int)(local.y / lv.fixedItemHeight);
                return idx >= 0 && idx < rows.Count ? rows[idx] : null;
            }
            lv.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 1) return;
                var pp = RowAt(e.position); if (pp == null) return;
                e.StopImmediatePropagation(); lv.schedule.Execute(() => DropPlayer(pp));
            }, TrickleDown.TrickleDown);
            Draggable(lv, RowAt, OpenPlayer);   // satırı tut → sahaya / yedeğe sürükle; kaymadan bırak → oyuncu sayfası
            body.Add(lv);
            body.Add(Muted("Drag a row onto the pitch or the bench to put the player in the squad. Click opens the player; right-click drops him from the squad."));
            return w;
        }

        // ---------- Sürükle-bırak ----------
        /// <summary>Elemanı sürüklenebilir yapar. pick: basılan noktadaki oyuncu (kart/satırda sabit, tabloda satırdan). Basılı tutup 5 px'den çok kayınca hayalet kart belirir ve sahadaki boş
        /// yerler görünür; bırakınca altındaki hedefe (kart / boş yer / yedek slotu) taşınır. Kaymadıysa onClick(oyuncu) — oyuncu sayfası (olay dışında).</summary>
        private void Draggable(VisualElement el, Func<UnityEngine.Vector2, Player> pick, Action<Player> onClick)
        {
            el.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                var p = pick(e.position); if (p == null) return;
                _dragId = p.Id; _dragging = false; _downPos = e.position;
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (_dragId < 0) return;
                if (!_dragging)
                {
                    if (((UnityEngine.Vector2)e.position - _downPos).magnitude < 5f) return;
                    _dragging = true;
                    el.CapturePointer(e.pointerId);
                    var p = World.GetPlayer(_dragId);
                    _ghost = new VisualElement(); _ghost.AddToClassList("tac-ghost"); _ghost.pickingMode = PickingMode.Ignore;
                    var name = new Label(ShortName(p?.Name ?? "")); name.AddToClassList("tac-ghost-name"); _ghost.Add(name);
                    _page.Add(_ghost);
                    _pitch?.AddToClassList("dragging");
                    LayoutCards(columns: true);   // halkalar açıkta kalsın
                }
                var local = _page.WorldToLocal(e.position);
                _ghost.style.left = local.x - 44; _ghost.style.top = local.y - 20;
                foreach (var (t, _) in _targets) t.EnableInClassList("drop-hover", t.worldBound.Contains(e.position));
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerUpEvent>(e =>
            {
                if (_dragId < 0) return;
                int id = _dragId; bool wasDrag = _dragging;
                if (el.HasPointerCapture(e.pointerId)) el.ReleasePointer(e.pointerId);
                EndDrag();
                if (!wasDrag) { var cp = World.GetPlayer(id); if (cp != null && onClick != null) el.schedule.Execute(() => onClick(cp)); return; }
                string code = null;
                foreach (var (t, c) in _targets) if (t.worldBound.Contains(e.position)) { code = c; break; }
                if (code == null) return;                             // hedef dışına bırakıldı → hiçbir şey
                if (MyClub.Lineup.SlotOf(id) == code) return;         // kendi yerine
                var r = Boot.Send(new LineupCommand { Op = LineupOp.MoveTo, PlayerId = id, Slot = code });   // doluysa yer değiştirir, boşsa taşır
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                el.schedule.Execute(() => UIShell.Instance.Rebuild());
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerCaptureOutEvent>(_ => { if (_dragId >= 0) EndDrag(); });
        }

        private void EndDrag()
        {
            _dragId = -1; _dragging = false;
            if (_ghost != null) { _ghost.RemoveFromHierarchy(); _ghost = null; }
            _pitch?.RemoveFromClassList("dragging");
            LayoutCards(columns: false);
            foreach (var (t, _) in _targets) t.EnableInClassList("drop-hover", false);
        }

        /// <summary>Sağ tık (PointerDown, düğme 1; ContextClickEvent çalışma zamanında gelmiyor) → kadro dışı. Yeniden çizim olay dışında.</summary>
        private void RightClickDrops(VisualElement el, Player p)
        {
            el.RegisterCallback<PointerDownEvent>(e => { if (e.button == 1) { e.StopImmediatePropagation(); el.schedule.Execute(() => DropPlayer(p)); } }, TrickleDown.TrickleDown);
        }

        /// <summary>Oyuncuyu kadro dışına alır (sahadaysa yeri boşalır, yedekse yedekler yeniden numaralanır). Zaten kadro dışıysa bir şey yapmaz.</summary>
        private void DropPlayer(Player p)
        {
            if (MyClub.Lineup == null || MyClub.Lineup.SlotOf(p.Id) == "-") { UIShell.Instance.Toast($"{p.Name} is not in the matchday squad"); return; }
            var r = Boot.Send(new LineupCommand { Op = LineupOp.Drop, PlayerId = p.Id });
            if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
            UIShell.Instance.Toast($"{p.Name} dropped from the squad");
            UIShell.Instance.Rebuild();
        }

        /// <summary>Kartta ad: uzun adlarda ilk adın baş harfi ("K. Mbappé"); 14 karakterden kısa ad olduğu gibi.</summary>
        private static string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length <= 14) return name;
            var parts = name.Split(' ');
            if (parts.Length < 2) return name;
            return parts[0].Substring(0, 1) + ". " + string.Join(" ", parts.Skip(1));
        }
    }
}
