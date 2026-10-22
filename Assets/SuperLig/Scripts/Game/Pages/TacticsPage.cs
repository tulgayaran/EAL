using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using UnityEngine;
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
            // Maç günü: günün maçları sayfasına dönüş (akış adımı değişmez, üst düğme GO TO MATCH kalır)
            if (Session.MatchToday(club.Id) != null)
            {
                var back = new Button(() => UIShell.Instance.ShowPage("matchday")) { text = "‹  MATCH DAY" }; back.AddToClassList("tool-btn"); back.style.marginLeft = 0; back.style.marginRight = 10; row.Add(back);
            }

            var spacer = new VisualElement(); spacer.AddToClassList("grow"); row.Add(spacer);
            var problems = lu.Problems(World);
            var status = new Label(problems.Count == 0 ? $"{lu.StarterCount} of 11 starters · {lu.BenchCount} of {Lineup.BenchSize} substitutes" : string.Join(" · ", problems));
            status.AddToClassList("muted"); if (problems.Count > 0) status.style.color = AttrLow; row.Add(status);
            return row;
        }

        // ---------- Saha ----------
        private VisualElement PitchPanel(Club club, Lineup lu)
        {
            // 520 px panelde 500 px en, 600 px boy: 5'li satırda 80 px kartlar %10/30/50/70/90'da 100 px aralıkla (20 px boşluk) — 420 px'te 84 px aralık kartları iç içe sokuyordu; sağdaki kadro tablosunun payı daralır
            var w = Widget("LINEUP", out var body, 0f); w.style.width = 520; w.style.flexShrink = 0;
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
            var famLbl = VLbl("FAMILIARITY"); famLbl.tooltip = "Grows with Tactical training sessions on the tactic chosen under TRAINING › TACTIC FAMILIARITY (+1.5 per session) and +0.5 per match played with it; untrained tactics fade −0.25 a day; drops when you change style (halved), mentality (−10) or formation (−15). New saves start at 40–50%";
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

            // Maç talimatları: ayrı pencere (19 kaydırıcı karta sığmaz) — AUTO PICK'in altında INSTRUCTIONS düğmesi ve kaç talimatın varsayılandan farklı olduğu
            int set = t.Instr.Count(v => v != 0);
            var insBtn = new Button(() => ShowInstructionsModal(club)) { text = "INSTRUCTIONS", tooltip = (set == 0 ? "All instructions at the style's default" : $"{set} instruction{(set > 1 ? "s" : "")} set") + " — in and out of possession; saved as you change them, no familiarity cost" };
            insBtn.AddToClassList("tool-btn"); insBtn.AddToClassList("tac-auto"); insBtn.AddToClassList("tac-ins-btn"); body.Add(insBtn);
            return w;
        }

        /// <summary>Talimat penceresi (hafta içi): on dokuz kaydırıcı iki sütunda (IN POSSESSION / OUT OF POSSESSION); her kaydırma anında `TacticCommand` (SetInstruction) ile etkin yuvaya kaydedilir, aşinalığı etkilemez; CLOSE sayfayı yeniler.</summary>
        private void ShowInstructionsModal(Club club)
        {
            var t = club.Tactic;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = InstructionWindowWidth;
            var title = new Label($"MATCH INSTRUCTIONS — TACTIC {club.ActiveTactic + 1}"); title.AddToClassList("modal-title"); card.Add(title);
            card.Add(InstructionColumns(t.InstrCopy(), (i, lv) => { var r = Boot.Send(new TacticCommand { Op = TacticOp.SetInstruction, Slot = club.ActiveTactic, Instr = i, Level = lv }); if (!r.Ok) UIShell.Instance.Toast(r.Message); }));
            var note = new Label("Saved as you change them. The middle setting leaves the style's own value; instructions do not affect familiarity."); note.AddToClassList("muted"); note.style.fontSize = 11; note.style.marginTop = 4; note.style.whiteSpace = WhiteSpace.Normal; card.Add(note);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 10;
            var reset = new Button(() =>
            {
                foreach (var ins in Tactic.Instructions) if (t.Get(ins) != 0) { var r = Boot.Send(new TacticCommand { Op = TacticOp.SetInstruction, Slot = club.ActiveTactic, Instr = (int)ins, Level = 0 }); if (!r.Ok) { UIShell.Instance.Toast(r.Message); break; } }
                UIShell.Instance.CloseModal(); UIShell.Instance.Rebuild(); ShowInstructionsModal(club);
            }) { text = "RESET ALL" }; reset.AddToClassList("tool-btn"); reset.style.height = 32; actions.Add(reset);
            var close = new Button(() => { UIShell.Instance.CloseModal(); UIShell.Instance.Rebuild(); }) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.marginLeft = 10; close.style.height = 32; actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>Üç sütun (her biri 390 px): IN POSSESSION — BUILD-UP (6) · IN POSSESSION — FINAL THIRD (6) · OUT OF POSSESSION (7); MatchPage'in talimat penceresi de bunu kullanır. Pencere eni 1270 px.</summary>
        public const int InstructionWindowWidth = 1270;
        public static VisualElement InstructionColumns(int[] values, Action<int, int> onChange)
        {
            Label VLbl(string text) { var l = new Label(text); l.AddToClassList("tac-vlbl"); l.AddToClassList("tac-ins-group"); l.style.marginTop = 0; return l; }
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.style.alignItems = Align.FlexStart; cols.style.alignSelf = Align.Stretch; cols.style.justifyContent = Justify.Center;
            string[] titles = { "IN POSSESSION — BUILD-UP", "IN POSSESSION — FINAL THIRD", "OUT OF POSSESSION" };
            for (int g = 0; g < 3; g++)
            {
                var c = new VisualElement(); c.style.width = 390; c.style.flexShrink = 0; if (g < 2) c.style.marginRight = 24;
                c.Add(VLbl(titles[g])); c.Add(InstructionRows(values, g, onChange)); cols.Add(c);
            }
            return cols;
        }

        /// <summary>Talimat satırları (ekran sırası Tactic.Instructions; inPossession: topa sahipken olanlar, değilse top rakipteyken): üstte ad ve kademe adı, altta beş ya da üç kademeli kaydırıcı. onChange(talimat indeksi, kademe).
        /// Kademe adı kaydırırken anında güncellenir; MatchPage'in taktik penceresi de aynı satırları kullanır.</summary>
        /// <summary>Pencere grupları: 0 topa sahipken — kurulum (genişlik, tempo, direktlik, çalım, zaman geçirme, kaleci dağıtımı); 1 topa sahipken — son üçlük (geçiş, şut, orta, orta türü, odak, korner); 2 top rakipteyken.</summary>
        public static int GroupOf(Instruction i) => !Tactic.InPossession(i) ? 2 : i == Instruction.CounterAttack || i == Instruction.Shooting || i == Instruction.Crossing || i == Instruction.CrossType || i == Instruction.Focus || i == Instruction.Corners ? 1 : 0;

        public static VisualElement InstructionRows(int[] values, int group, Action<int, int> onChange)
        {
            var box = new VisualElement(); box.style.width = new Length(100, LengthUnit.Percent);
            foreach (var ins in Tactic.Instructions)
            {
                if (GroupOf(ins) != group) continue;
                int idx = (int)ins; var insC = ins;
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("tac-ins-row"); row.style.alignItems = Align.Center;
                // küçük saha resmi (Painter2D, yazı tipine ve görsel dosyasına bağlı değil): kademeye göre değişir
                var icon = new VisualElement { pickingMode = PickingMode.Ignore }; icon.AddToClassList("tac-ins-icon");
                icon.generateVisualContent += ctx => InstructionArt.Draw(ctx, insC, values[idx]);
                row.Add(icon);
                var right = new VisualElement(); right.style.flexGrow = 1; right.style.minWidth = 0;
                var head = new VisualElement(); head.AddToClassList("row"); head.style.justifyContent = Justify.SpaceBetween;
                var name = new Label(Tactic.InstructionLabel(ins)); name.AddToClassList("tac-ins-name"); head.Add(name);
                var lvl = new Label(Tactic.LevelLabel(ins, values[idx])); lvl.AddToClassList("tac-ins-level"); head.Add(lvl);
                right.Add(head);
                int r = Tactic.Range(ins); var sl = new SliderInt(-r, r) { value = values[idx] }; sl.AddToClassList("tac-ins-slider");   // beş ya da üç kademe
                sl.RegisterValueChangedCallback(ev => { values[idx] = ev.newValue; lvl.text = Tactic.LevelLabel(ins, ev.newValue); icon.MarkDirtyRepaint(); onChange?.Invoke(idx, ev.newValue); });
                right.Add(sl);
                row.Add(right);
                box.Add(row);
            }
            return box;
        }

        /// <summary>Talimat resimleri: 48×32 px küçük saha (hücum sağa), üstünde kademeye göre değişen bir işaret — genişlikte hücum hattının açıklığı, tempoda ok sayısı, savunma hattında hattın yeri…
        /// Painter2D ile çizilir; görsel dosyası ve yazı tipi gerektirmez.</summary>
        public static class InstructionArt
        {
            static readonly Color Line = new Color(1f, 1f, 1f, 0.35f), Mark = new Color(1f, 0.70f, 0.29f), Mark2 = new Color(0.47f, 0.67f, 1f);
            static float K = 1f;   // ölçek: 48 px taban enine göre (nokta yarıçapı, ok başı, çizgi kalınlığı)
            public static void Draw(MeshGenerationContext ctx, Instruction ins, int level)
            {
                var p = ctx.painter2D; var rc = ctx.visualElement.contentRect; float w = rc.width, h = rc.height; if (w < 8 || h < 8) return;
                K = w / 48f;
                float t = (level + Tactic.Range(ins)) / (2f * Tactic.Range(ins));   // 0 … 1
                // saha
                p.lineWidth = 1f; p.strokeColor = Line; p.fillColor = new Color(0.16f, 0.36f, 0.22f);
                Rect(p, 0.5f, 0.5f, w - 1, h - 1, true);
                p.strokeColor = Line; p.BeginPath(); p.MoveTo(new Vector2(w / 2, 1)); p.LineTo(new Vector2(w / 2, h - 1)); p.Stroke();
                Rect(p, 0.5f, h * 0.3f, w * 0.14f, h * 0.4f, false); Rect(p, w - 0.5f - w * 0.14f, h * 0.3f, w * 0.14f, h * 0.4f, false);
                p.lineWidth = 2f * K; p.strokeColor = Mark; p.fillColor = Mark;
                switch (ins)
                {
                    case Instruction.Width: { float sp = h * (0.10f + 0.36f * t); for (int i = -1; i <= 1; i++) Dot(p, w * 0.70f, h / 2 + i * sp, 2.2f); break; }
                    case Instruction.Tempo: { int n = 1 + (int)Math.Round(t * 4); for (int i = 0; i < n; i++) Chevron(p, w * 0.25f + i * w * 0.13f, h / 2, 4f); break; }
                    case Instruction.Directness: { Arrow(p, w * 0.22f, h / 2, w * (0.30f + 0.48f * t), h / 2); break; }
                    case Instruction.Dribbling: { float a = 1.5f + 4f * t; p.BeginPath(); p.MoveTo(new Vector2(w * 0.25f, h / 2)); for (int i = 1; i <= 6; i++) p.LineTo(new Vector2(w * 0.25f + i * w * 0.08f, h / 2 + (i % 2 == 0 ? a : -a))); p.Stroke(); break; }
                    case Instruction.TimeWasting: { float cx = w / 2, cy = h / 2, r = h * 0.32f; p.lineWidth = 1.5f * K; p.BeginPath(); p.Arc(new Vector2(cx, cy), r, 0, 360); p.Stroke(); double ang = -90 + 300 * t; p.BeginPath(); p.MoveTo(new Vector2(cx, cy)); p.LineTo(new Vector2(cx + r * 0.8f * (float)Math.Cos(ang * Math.PI / 180), cy + r * 0.8f * (float)Math.Sin(ang * Math.PI / 180))); p.Stroke(); break; }
                    case Instruction.CounterAttack: { if (level > 0) { Arrow(p, w * 0.2f, h * 0.42f, w * 0.85f, h * 0.42f); Arrow(p, w * 0.2f, h * 0.62f, w * 0.85f, h * 0.62f); } else if (level == 0) Arrow(p, w * 0.2f, h / 2, w * 0.8f, h / 2); else { Dot(p, w * 0.35f, h / 2, 2.5f); Dot(p, w * 0.5f, h * 0.3f, 2f); Dot(p, w * 0.5f, h * 0.7f, 2f); } break; }
                    case Instruction.Shooting: { float sx = w * (0.82f - 0.36f * t); Dot(p, sx, h / 2, 2.4f); p.lineWidth = 1.5f * K; p.BeginPath(); p.MoveTo(new Vector2(sx, h / 2)); p.LineTo(new Vector2(w - 1, h * 0.45f)); p.Stroke(); break; }
                    case Instruction.Crossing: { int n = 1 + (int)Math.Round(t * 2); for (int i = 0; i < n; i++) { float y0 = i == 0 ? h * 0.12f : i == 1 ? h * 0.88f : h * 0.5f; Curve(p, w * 0.72f, y0, w * 0.9f, h / 2); } break; }
                    case Instruction.CrossType: { float lift = h * (0.05f + 0.35f * t); p.lineWidth = 1.5f * K; p.BeginPath(); p.MoveTo(new Vector2(w * 0.7f, h * 0.9f)); p.BezierCurveTo(new Vector2(w * 0.8f, h * 0.9f - lift * 2.2f), new Vector2(w * 0.88f, h * 0.5f - lift), new Vector2(w * 0.92f, h * 0.5f)); p.Stroke(); break; }
                    case Instruction.Focus: { p.fillColor = new Color(1f, 0.70f, 0.29f, 0.45f); if (level == -2) Rect(p, w * 0.5f, 1, w * 0.5f - 1, h * 0.3f, true, false); else if (level == 2) Rect(p, w * 0.5f, h * 0.7f, w * 0.5f - 1, h * 0.3f - 1, true, false); else if (level == -1) { Rect(p, w * 0.5f, 1, w * 0.5f - 1, h * 0.3f, true, false); Rect(p, w * 0.5f, h * 0.7f, w * 0.5f - 1, h * 0.3f - 1, true, false); } else if (level == 1) Rect(p, w * 0.5f, h * 0.33f, w * 0.5f - 1, h * 0.34f, true, false); else Rect(p, w * 0.5f, h * 0.15f, w * 0.5f - 1, h * 0.7f, true, false); break; }
                    case Instruction.GkDistribution: { Dot(p, w * 0.1f, h / 2, 2.4f); Arrow(p, w * 0.14f, h / 2, w * (0.3f + 0.55f * t), h / 2 - h * 0.25f * t); break; }
                    case Instruction.Corners: { Dot(p, w - 2 * K, 2 * K, 2f); float tx = level == -2 ? w * 0.84f : level == -1 ? w * 0.92f : level == 1 ? w * 0.9f : level == 2 ? w * 0.74f : w * 0.88f, ty = level == -2 ? h * 0.16f : level == -1 ? h * 0.35f : level == 1 ? h * 0.66f : level == 2 ? h * 0.5f : h * 0.5f; Curve(p, w - 2 * K, 2 * K, tx, ty); break; }
                    case Instruction.Pressing: { float px = w * (0.30f + 0.45f * t); for (int i = -1; i <= 1; i++) Arrow(p, px - w * 0.14f, h / 2 + i * h * 0.28f, px, h / 2 + i * h * 0.12f); break; }
                    case Instruction.CounterPress: { if (level > 0) { Dot(p, w * 0.7f, h / 2, 2.2f); for (int i = -1; i <= 1; i += 2) Arrow(p, w * 0.5f, h / 2 + i * h * 0.3f, w * 0.64f, h / 2 + i * h * 0.08f); } else if (level == 0) Arrow(p, w * 0.5f, h / 2, w * 0.66f, h / 2); else { for (int i = -1; i <= 1; i += 2) Arrow(p, w * 0.6f, h / 2 + i * h * 0.25f, w * 0.3f, h / 2 + i * h * 0.25f); } break; }
                    case Instruction.DefensiveLine: { float lx = w * (0.18f + 0.40f * t); p.BeginPath(); p.MoveTo(new Vector2(lx, h * 0.12f)); p.LineTo(new Vector2(lx, h * 0.88f)); p.Stroke(); for (int i = -1; i <= 1; i++) Dot(p, lx, h / 2 + i * h * 0.3f, 2f); break; }
                    case Instruction.OffsideTrap: { float lx = w * (0.3f + 0.12f * t); p.BeginPath(); p.MoveTo(new Vector2(lx, h * 0.12f)); p.LineTo(new Vector2(lx, h * 0.88f)); p.Stroke(); p.fillColor = Mark2; Dot(p, lx + (level > 0 ? -5f : level < 0 ? 7f : 3f) * K, h / 2, 2.4f); if (level > 0) { p.fillColor = Mark; Arrow(p, lx + 2 * K, h * 0.5f, lx + 9 * K, h * 0.5f); } break; }
                    case Instruction.Tackling: { p.fillColor = Mark2; Dot(p, w * 0.5f, h / 2, 2.4f); p.fillColor = Mark; p.strokeColor = Mark; float d = (9f - 4f * t) * K; Dot(p, w * 0.5f - d, h / 2, 2.2f + 1.5f * t); p.lineWidth = (1f + 1.5f * t) * K; p.BeginPath(); p.MoveTo(new Vector2(w * 0.5f - d + 2 * K, h / 2)); p.LineTo(new Vector2(w * 0.5f - 2.5f * K, h / 2)); p.Stroke(); break; }
                    case Instruction.Marking: { for (int i = -1; i <= 1; i += 2) { p.fillColor = Mark2; Dot(p, w * 0.42f, h / 2 + i * h * 0.26f, 2.2f); p.fillColor = Mark; Dot(p, w * 0.42f - (9f - 6f * t) * K, h / 2 + i * h * 0.26f, 2.2f); } break; }
                    case Instruction.PreventGk: { p.fillColor = Mark2; Dot(p, w * 0.93f, h / 2, 2.4f); Dot(p, w * 0.78f, h * 0.3f, 2f); Dot(p, w * 0.78f, h * 0.7f, 2f); p.fillColor = Mark; float fx = w * (0.30f + 0.52f * t); Dot(p, fx, h * 0.3f, 2.2f); Dot(p, fx, h * 0.7f, 2.2f); break; }
                    default: break;
                }
            }
            static void Rect(Painter2D p, float x, float y, float w, float h, bool fill, bool stroke = true) { p.BeginPath(); p.MoveTo(new Vector2(x, y)); p.LineTo(new Vector2(x + w, y)); p.LineTo(new Vector2(x + w, y + h)); p.LineTo(new Vector2(x, y + h)); p.ClosePath(); if (fill) p.Fill(); if (stroke) p.Stroke(); }
            static void Dot(Painter2D p, float x, float y, float r) { p.BeginPath(); p.Arc(new Vector2(x, y), r * K, 0, 360); p.Fill(); }
            static void Chevron(Painter2D p, float x, float y, float s) { s *= K; p.BeginPath(); p.MoveTo(new Vector2(x - s * 0.6f, y - s)); p.LineTo(new Vector2(x + s * 0.4f, y)); p.LineTo(new Vector2(x - s * 0.6f, y + s)); p.Stroke(); }
            static void Arrow(Painter2D p, float x0, float y0, float x1, float y1)
            {
                p.BeginPath(); p.MoveTo(new Vector2(x0, y0)); p.LineTo(new Vector2(x1, y1)); p.Stroke();
                float dx = x1 - x0, dy = y1 - y0, l = (float)Math.Sqrt(dx * dx + dy * dy); if (l < 0.5f) return; dx /= l; dy /= l;
                float a = 4f * K, b = 2.5f * K; p.BeginPath(); p.MoveTo(new Vector2(x1, y1)); p.LineTo(new Vector2(x1 - dx * a - dy * b, y1 - dy * a + dx * b)); p.LineTo(new Vector2(x1 - dx * a + dy * b, y1 - dy * a - dx * b)); p.ClosePath(); p.Fill();
            }
            static void Curve(Painter2D p, float x0, float y0, float x1, float y1) { p.lineWidth = 1.5f * K; p.BeginPath(); p.MoveTo(new Vector2(x0, y0)); p.QuadraticCurveTo(new Vector2((x0 + x1) / 2 + 4, (y0 + y1) / 2), new Vector2(x1, y1)); p.Stroke(); Dot(p, x1, y1, 1.8f); }
        }

        /// <summary>Dolu kartların yatay konumu (FM gibi araları kapanır): kanat yerler (sütun 0/4) sabit %10/%90; satırın orta yerleri dolu olanlara göre eşit aralıklı —
        /// satırda kanat da doluysa %10–%90 arası (k+1) parçaya (4'lü defans: DCL %36,7 · DCR %63,3; 5'li: %30/%50/%70), kanat yoksa 1 → %50, 2 → %37/%63, 3 → %25/%50/%75.
        /// Tek stoper kalırsa ortaya gelir. Sürükleme sırasında kartlar yerinde kalır; kart bırakılınca yeni kadroya göre yeniden kapanır.</summary>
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
            cols.Add(SquadPage.RatingCol(rows, "l5av", "AV 5", 54, p => p.AvgRatingLast(5)));
            cols.Add(SquadPage.TextCol(rows, "apps", "APPS", 50, p => p.SubApps > 0 ? $"{p.Apps} ({p.SubApps})" : p.Apps.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "gls", "GLS", 40, p => p.Goals.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "ast", "AST", 40, p => p.Assists.ToString(), center: true));
            cols.Add(SquadPage.RatingCol(rows, "avr", "AV RAT", 58, p => p.AvgRating));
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
                    _pitch?.AddToClassList("dragging");   // kartlar yerinde kalır (eskiden sütun düzenine açılıyordu: üçlü defans sürüklerken kenara kayıyordu); boş halkalar kendi sütununda, kartın altında kalan halka bırakınca yine çalışır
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
            LayoutCards(columns: false);   // bırakınca kapanmış düzen (sütun düzenine geçilmediğinden çoğu zaman değişmez)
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
