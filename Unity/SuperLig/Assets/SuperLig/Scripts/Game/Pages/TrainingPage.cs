using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// TRAINING: bir sonraki maça kadar geçerli tek plan (gün gün değil). %100'lük hafta on dilime bölünür — TEAM: Attacking · Possession · Defending;
    /// INDIVIDUAL: Physical · Technical · Set pieces · Recovery; TACTICS: Tactic 1 · 2 · 3 (aşinalık o dilimle büyür). Kaydırıcılar 5'er adım, toplam 100'ü aşamaz
    /// (para bitince duran bütçe kaydırıcıları gibi); altta yığılmış çubuk ve kalan yüzde, hazır planlar (Balanced · Attacking · Defensive · Match prep · Rest),
    /// yoğunluk (Light · Normal · Intense) ve APPLY (TrainingCommand). Sağda alanların ne yaptığı ve taktiklerin bu planla günlük aşinalık değişimi.
    /// </summary>
    public sealed class TrainingPage : Page
    {
        public override string Id => "training";
        public override string Title => "Training";
        public override string Icon => "⚑";
        public override IReadOnlyList<string> Tabs => new[] { "Overview" };

        private TrainingPlan _plan;           // ekrandaki çalışma kopyası (APPLY'a kadar kulübe yazılmaz)
        private bool _dirty;
        private readonly List<(int slot, Label txt)> _tacticTxt = new List<(int, Label)>();   // sağ paneldeki günlük değişim yazıları (kaydırıcı oynarken güncellenir)

        private static readonly string[] AreaColors = { "#2C8C54", "#3470BE", "#E67E22", "#148F77", "#7C54B8", "#F1C40F", "#7F8C8D", "#FFB24A", "#E09A3A", "#B87A2A" };
        private static readonly TrainingArea[] TeamAreas = { TrainingArea.Attacking, TrainingArea.Possession, TrainingArea.Defending };
        private static readonly TrainingArea[] IndividualAreas = { TrainingArea.Physical, TrainingArea.Technical, TrainingArea.SetPieces, TrainingArea.Recovery };
        private static readonly TrainingArea[] TacticAreas = { TrainingArea.Tactic1, TrainingArea.Tactic2, TrainingArea.Tactic3 };

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            if (club == null) { page.Add(Placeholder("No club.")); return page; }
            if (_plan == null || !_dirty) { _plan = club.Training.Clone(); _dirty = false; }
            _tacticTxt.Clear();

            // Başlık satırı: ad + bir sonraki maç
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("tools"); head.style.alignItems = Align.Center;
            var title = new Label("TRAINING"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var next = World.Fixture.Of(club.Id).Where(m => !m.Played).OrderBy(m => m.Date).FirstOrDefault();
            string nextText = "No match scheduled";
            if (next != null)
            {
                bool home = next.HomeClubId == club.Id; var opp = World.GetClub(home ? next.AwayClubId : next.HomeClubId);
                int days = (next.Date.Date - World.Calendar.Today.Date).Days;
                nextText = $"Next match: {next.Date.ToString("ddd d MMM", Ui)} — {(home ? "v" : "at")} {opp?.Name}  ({(days <= 0 ? "today" : days == 1 ? "tomorrow" : days + " days")})";
            }
            head.Add(Muted(nextText));
            var spacer = new VisualElement(); spacer.AddToClassList("grow"); head.Add(spacer);
            head.Add(Muted("One plan until the next match. Split the week across the areas (5% steps, total 100%), pick the intensity, then APPLY."));
            page.Add(head);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            body.Add(PlanPanel(club));
            body.Add(Stack(1f, EffectsPanel(club), TacticPanel(club)));
            page.Add(body);
            return page;
        }

        // ---------- Plan paneli ----------
        private VisualElement PlanPanel(Club club)
        {
            var w = Widget("TRAINING PLAN", out var body, 0f); w.style.width = 560; w.style.flexShrink = 0;
            var sliders = new Dictionary<TrainingArea, (Slider slider, Label value, VisualElement fill, VisualElement block)>();
            var segs = new Dictionary<TrainingArea, VisualElement>();
            Label remaining = null; Button apply = null; Label status = null;
            var intensityBtns = new Dictionary<TrainingIntensity, Button>();

            int Others(TrainingArea a) => _plan.Total - _plan[a];

            void Refresh()
            {
                foreach (var kv in sliders)
                {
                    int v = _plan[kv.Key];
                    kv.Value.slider.SetValueWithoutNotify(v);
                    kv.Value.value.text = v + "%";
                    int reach = Math.Min(100, 100 - Others(kv.Key));   // kalan hafta kadar; ötesi kırmızı
                    float pv = v / 100f, pr = Mathf.Max(pv, reach / 100f);
                    kv.Value.fill.style.width = Length.Percent(100f * pv);
                    kv.Value.block.style.left = Length.Percent(100f * pr); kv.Value.block.style.width = Length.Percent(100f * (1f - pr));
                    kv.Value.block.style.display = pr >= 0.999f ? DisplayStyle.None : DisplayStyle.Flex;
                }
                foreach (var kv in segs) kv.Value.style.width = Length.Percent(_plan[kv.Key]);
                int total = _plan.Total, left = 100 - total;
                remaining.text = left == 0 ? "WEEK FULLY PLANNED — 100%" : left > 0 ? $"UNALLOCATED: {left}%" : $"OVER BY {-left}%";
                remaining.EnableInClassList("bad", left != 0);
                foreach (var kv in intensityBtns) kv.Value.EnableInClassList("active", kv.Key == _plan.Intensity);
                foreach (var (slot, txt) in _tacticTxt) SetTacticText(txt, club.Tactics[slot], _plan.TacticShare(slot));
                bool same = Enumerable.Range(0, TrainingPlan.AreaCount).All(i => _plan.Shares[i] == club.Training.Shares[i]) && _plan.Intensity == club.Training.Intensity;
                _dirty = !same;
                apply.SetEnabled(left == 0 && !same);
                status.text = same ? "This plan is in effect." : left == 0 ? "Changes not applied yet." : "Allocate the whole week (100%) to apply.";
            }

            void Group(string name, TrainingArea[] areas)
            {
                body.Add(Line(name, "tiny-title"));
                foreach (var a in areas)
                {
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("trn-row"); row.style.alignItems = Align.Center;
                    var lbl = new Label(AreaLabel(a, club)); lbl.AddToClassList("trn-name"); lbl.tooltip = TrainingPlan.Description(a); row.Add(lbl);
                    var slider = new Slider(0, 100) { value = _plan[a] }; slider.AddToClassList("trn-slider"); slider.style.flexGrow = 1;
                    var tracker = slider.Q("unity-tracker") ?? slider;
                    var fill = new VisualElement(); fill.AddToClassList("slider-fill"); fill.style.backgroundColor = SetupFlow.ParseColor(AreaColors[(int)a], Color.grey); fill.pickingMode = PickingMode.Ignore; tracker.Add(fill);
                    var block = new VisualElement(); block.AddToClassList("slider-block"); block.pickingMode = PickingMode.Ignore; tracker.Add(block);
                    var area = a;
                    slider.RegisterValueChangedCallback(e =>
                    {
                        int v = Mathf.RoundToInt(e.newValue / TrainingPlan.Step) * TrainingPlan.Step;
                        int max = 100 - Others(area);
                        if (v > max) v = Mathf.Max(0, max / TrainingPlan.Step * TrainingPlan.Step);
                        _plan[area] = Mathf.Clamp(v, 0, 100);
                        Refresh();
                    });
                    row.Add(slider);
                    var val = new Label(); val.AddToClassList("trn-value"); row.Add(val);
                    body.Add(row);
                    sliders[a] = (slider, val, fill, block);
                }
            }
            Group("TEAM", TeamAreas);
            Group("INDIVIDUAL", IndividualAreas);
            Group("TACTICS", TacticAreas);

            // Yığılmış çubuk + kalan
            var bar = new VisualElement(); bar.AddToClassList("budget-bar"); bar.style.marginTop = 12;
            foreach (var a in TrainingPlan.Areas)
            {
                var sg = new VisualElement(); sg.AddToClassList("budget-seg"); sg.style.backgroundColor = SetupFlow.ParseColor(AreaColors[(int)a], Color.grey); bar.Add(sg); segs[a] = sg;
            }
            body.Add(bar);
            remaining = new Label(); remaining.AddToClassList("budget-remaining"); remaining.style.fontSize = 13; body.Add(remaining);

            // Hazır planlar
            body.Add(Line("PRESETS", "tiny-title"));
            var presets = new VisualElement(); presets.AddToClassList("row");
            int pi = 0;
            foreach (var name in TrainingPlan.Presets)
            {
                var n = name;
                var b = new Button(() => { _plan.CopyFrom(TrainingPlan.Preset(n)); Refresh(); }) { text = name.ToUpperInvariant() };
                b.AddToClassList("tool-btn"); b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.marginLeft = pi++ == 0 ? 0 : 6; presets.Add(b);
            }
            body.Add(presets);

            // Yoğunluk
            body.Add(Line("INTENSITY", "tiny-title"));
            var irow = new VisualElement(); irow.AddToClassList("row");
            int ii = 0;
            foreach (TrainingIntensity i in Enum.GetValues(typeof(TrainingIntensity)))
            {
                var it = i;
                var b = new Button(() => { _plan.Intensity = it; Refresh(); }) { text = TrainingPlan.IntensityLabel(i).ToUpperInvariant(), tooltip = i == TrainingIntensity.Light ? "Gains ×0.75; condition kept, fewer injuries" : i == TrainingIntensity.Intense ? "Gains ×1.25; costs condition, higher injury risk" : "Gains ×1" };
                b.AddToClassList("tool-btn"); b.AddToClassList("trn-int"); b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.marginLeft = ii++ == 0 ? 0 : 6; irow.Add(b);
                intensityBtns[i] = b;
            }
            body.Add(irow);

            // Uygula
            status = Line("", "muted"); status.style.marginTop = 10; body.Add(status);
            apply = new Button(() =>
            {
                var r = Boot.Send(new TrainingCommand { Shares = (int[])_plan.Shares.Clone(), Intensity = _plan.Intensity });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) { _dirty = false; UIShell.Instance.Rebuild(); } else Refresh();
            }) { text = "APPLY  ▶" };
            apply.AddToClassList("setup-btn"); apply.style.marginTop = 6; body.Add(apply);
            Refresh();
            return w;
        }

        private static string AreaLabel(TrainingArea a, Club club)
        {
            int slot = (int)a - (int)TrainingArea.Tactic1;
            if (slot >= 0 && slot < club.Tactics.Length)
            {
                var t = club.Tactics[slot];
                return $"{TrainingPlan.Label(a)}{(slot == club.ActiveTactic ? " ●" : "")}  {t.StyleName} · {t.Lineup?.FormationName ?? "–"}";
            }
            return TrainingPlan.Label(a);
        }

        // ---------- Sağ: açıklamalar ve taktik aşinalığı ----------
        private VisualElement EffectsPanel(Club club)
        {
            var w = Widget("WHAT EACH AREA DOES", out var body, 1f);
            foreach (var a in TeamAreas.Concat(IndividualAreas))
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.FlexStart; row.style.marginBottom = 4;
                var dot = new VisualElement(); dot.AddToClassList("legend-dot"); dot.style.backgroundColor = SetupFlow.ParseColor(AreaColors[(int)a], Color.grey); dot.style.marginTop = 4; row.Add(dot);
                var name = new Label(TrainingPlan.Label(a)); name.AddToClassList("trn-eff-name"); row.Add(name);
                var desc = Line(TrainingPlan.Description(a), "muted"); desc.style.flexGrow = 1; desc.style.flexShrink = 1; desc.style.marginBottom = 0; row.Add(desc);
                body.Add(row);
            }
            var note = Line("Match effects arrive with the match engine; tactic familiarity already works. Intensity scales all gains (Light ×0.75, Intense ×1.25).", "muted"); note.style.marginTop = 6; body.Add(note);
            return w;
        }

        private VisualElement TacticPanel(Club club)
        {
            var w = Widget("TACTIC FAMILIARITY WITH THIS PLAN", out var body, 0f);
            for (int i = 0; i < club.Tactics.Length; i++)
            {
                var t = club.Tactics[i];
                int share = _plan.TacticShare(i);
                var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginBottom = 6;
                var name = new Label($"{i + 1}{(i == club.ActiveTactic ? " ●" : "")}  {t.StyleName} · {t.MentalityName} · {t.Lineup?.FormationName ?? "–"}"); name.AddToClassList("trn-eff-name"); name.style.width = 300; row.Add(name);
                var bar = new VisualElement(); bar.AddToClassList("tac-fam-bar"); bar.style.width = 120; bar.style.flexGrow = 0;
                var fill = new VisualElement(); fill.AddToClassList("tac-fam-fill"); fill.style.width = Length.Percent((float)t.Familiarity);
                fill.style.backgroundColor = t.Familiarity >= 70 ? AttrHigh : t.Familiarity >= 45 ? AttrMid : AttrLow; bar.Add(fill); row.Add(bar);
                var txt = new Label(); txt.AddToClassList("tac-fam-txt"); txt.style.unityTextAlign = TextAnchor.MiddleLeft; SetTacticText(txt, t, share); row.Add(txt);
                _tacticTxt.Add((i, txt));
                body.Add(row);
            }
            body.Add(Line("● = active tactic. A tactic with 0% loses 0.25 a day; 30% ≈ +1.5 a day (full in about two months).", "muted"));
            return w;
        }

        private void SetTacticText(Label txt, Tactic t, int share)
        {
            double d = Tactic.DailyChange(share, _plan.IntensityFactor);
            txt.text = $"{t.Familiarity:0}% {t.FamiliarityLabel}   {(d >= 0 ? "+" : "")}{d:0.00}/day ({share}%)";
            txt.style.color = d > 0 ? AttrHigh : AttrLow;
        }
    }
}
