using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// Oyun başı kurulum ekranları (açılıştan sonra, kabuktan önce; tam ekran katman):
    ///   1) Kaç menajer? (1–4; 1 = tek kişilik) → seçilince dünya arka planda kurulmaya başlar (gerçek kulüp sayısı 20 − N)
    ///   2) Her menajer için sırayla: kimlik (menajer adı, kulüp adı, kısa ad, renkler, stad) → bütçe dağılımı (4 slider, kalan = transfer)
    ///   3) Dünya hazırsa kurulum uygulanır (GameBootstrap.FinishSetup) ve kabuk açılır.
    /// Test dönemi: sıcak koltuk — herkes aynı ekranda sırayla girer.
    /// </summary>
    public sealed class SetupFlow : MonoBehaviour
    {
        public sealed class SeatSetup
        {
            public string ManagerName, ClubName, ShortName, PrimaryColor, SecondaryColor, StadiumName;
            public ClubBudget Budget;
        }
        public sealed class SetupData { public int Count; public SeatSetup[] Seats; }

        /// <summary>Renk paleti (forma/rozet). Ad ekranda tooltip.</summary>
        public static readonly (string name, string hex)[] Palette =
        {
            ("Red", "#C0392B"), ("Blue", "#1F5FBF"), ("Navy", "#1B2A6B"), ("Green", "#1E8449"), ("Yellow", "#F1C40F"), ("Orange", "#E67E22"),
            ("Purple", "#6C3483"), ("Black", "#111111"), ("White", "#FFFFFF"), ("Claret", "#7B1F3A"), ("Sky blue", "#5DADE2"), ("Teal", "#148F77"),
            ("Pink", "#E91E63"), ("Grey", "#7F8C8D"),
        };

        private VisualElement _root, _overlay, _card;
        private SetupData _data;
        private int _seat;
        private Action<SetupData> _onDone;

        public void Begin(VisualElement root, Action<SetupData> onDone)
        {
            _root = root; _onDone = onDone;
            _overlay = new VisualElement { name = "setup" }; _overlay.AddToClassList("setup");
            _card = new VisualElement(); _card.AddToClassList("setup-card");
            _overlay.Add(_card);
            _root.Add(_overlay);
            ShowCountPage();
        }

        // ---------- 1) Kaç menajer ----------
        private void ShowCountPage()
        {
            _card.Clear();
            _card.Add(Title("HOW MANY MANAGERS?"));
            _card.Add(Note("Play alone against the league, or 2–4 managers in turn on this screen (test mode)."));
            var row = new VisualElement(); row.AddToClassList("setup-row"); row.style.justifyContent = Justify.Center; row.style.marginTop = 24;
            for (int n = 1; n <= 4; n++)
            {
                int count = n;
                var b = new Button(() => OnCountChosen(count)) { text = count.ToString(), tooltip = count == 1 ? "Solo: you against 19 real clubs" : $"{count} managers, {20 - count} real clubs" };
                b.AddToClassList("setup-bigbtn");
                row.Add(b);
            }
            _card.Add(row);
            if (GameBootstrap.Instance != null && GameBootstrap.Instance.HasSave)
            {
                var load = new Button(() => UIShell.Instance.LoadFromSetup()) { text = "LOAD SAVED GAME  ▶" };
                load.AddToClassList("setup-btn"); load.AddToClassList("secondary"); load.style.marginTop = 24; load.style.alignSelf = Align.Center;
                _card.Add(load);
                var desc = GameBootstrap.Instance.SaveDescription();
                if (!string.IsNullOrEmpty(desc)) { var dl = Note(desc); dl.style.alignSelf = Align.Center; _card.Add(dl); }
            }
        }

        /// <summary>Kurulumu iptal eder (kayıt yüklendi): ekranı kaldırır, geri çağrı yapılmaz.</summary>
        public void Cancel()
        {
            _onDone = null;
            _overlay?.RemoveFromHierarchy();
            Destroy(this);
        }

        private void OnCountChosen(int count)
        {
            _data = new SetupData { Count = count, Seats = new SeatSetup[count] };
            for (int s = 0; s < count; s++)
                _data.Seats[s] = new SeatSetup
                {
                    ManagerName = $"Manager {s + 1}", ClubName = $"Team {s + 1}", ShortName = $"TM{s + 1}",
                    PrimaryColor = Palette[s * 3 % Palette.Length].hex, SecondaryColor = "#FFFFFF", StadiumName = "", Budget = ClubBudget.Default()
                };
            GameBootstrap.Instance.BuildWorldAsync(count);   // dünya arka planda kurulurken kimlik/bütçe girilir
            _seat = 0;
            ShowIdentityPage();
        }

        // ---------- 2a) Kimlik ----------
        private void ShowIdentityPage()
        {
            var d = _data.Seats[_seat];
            _card.Clear();
            _card.Add(Title($"MANAGER {_seat + 1} OF {_data.Count}"));
            _card.Add(Note("Your name, your club and its colours. Press NEXT to set the budget."));

            var manager = Field("Manager name", d.ManagerName, v => d.ManagerName = v);
            var club = Field("Club name", d.ClubName, v =>
            {
                d.ClubName = v;
                if (!_shortEdited) { d.ShortName = Core.Commands.GameSession.MakeShortName(v); _shortField.SetValueWithoutNotify(d.ShortName); }
                UpdateBadge(d);
            });
            _shortEdited = false;
            var shortF = Field("Short name (3 letters)", d.ShortName, v => { _shortEdited = true; d.ShortName = v.ToUpperInvariant(); UpdateBadge(d); }, maxLength: 3);
            _shortField = shortF.Q<TextField>();
            var stadium = Field("Stadium name (optional)", d.StadiumName, v => d.StadiumName = v);
            _card.Add(manager); _card.Add(club); _card.Add(shortF); _card.Add(stadium);

            // Renkler + rozet önizleme
            var colors = new VisualElement(); colors.AddToClassList("setup-row"); colors.style.alignItems = Align.FlexStart;
            var left = new VisualElement(); left.style.flexGrow = 1;
            left.Add(SwatchRow("Primary colour", d.PrimaryColor, hex => { d.PrimaryColor = hex; UpdateBadge(d); }));
            left.Add(SwatchRow("Secondary colour", d.SecondaryColor, hex => { d.SecondaryColor = hex; UpdateBadge(d); }));
            colors.Add(left);
            _badge = new VisualElement(); _badge.AddToClassList("setup-badge");
            _badgeText = new Label(); _badgeText.AddToClassList("setup-badge-text"); _badge.Add(_badgeText);
            var badgeBox = new VisualElement(); badgeBox.AddToClassList("setup-badgebox"); badgeBox.Add(_badge);
            badgeBox.Add(Note("badge preview"));
            colors.Add(badgeBox);
            _card.Add(colors);
            UpdateBadge(d);

            var buttons = new VisualElement(); buttons.AddToClassList("setup-row"); buttons.style.justifyContent = Justify.FlexEnd; buttons.style.marginTop = 18;
            var next = new Button(() =>
            {
                if (string.IsNullOrWhiteSpace(d.ManagerName)) d.ManagerName = $"Manager {_seat + 1}";
                if (string.IsNullOrWhiteSpace(d.ClubName)) d.ClubName = $"Team {_seat + 1}";
                if (string.IsNullOrWhiteSpace(d.ShortName)) d.ShortName = Core.Commands.GameSession.MakeShortName(d.ClubName);
                ShowBudgetPage();
            }) { text = "NEXT  ▶" };
            next.AddToClassList("setup-btn");
            buttons.Add(next);
            _card.Add(buttons);
        }

        private bool _shortEdited;
        private TextField _shortField;
        private VisualElement _badge; private Label _badgeText;

        private void UpdateBadge(SeatSetup d)
        {
            if (_badge == null) return;
            _badge.style.backgroundColor = ParseColor(d.PrimaryColor, Color.blue);
            _badge.style.borderTopColor = _badge.style.borderBottomColor = _badge.style.borderLeftColor = _badge.style.borderRightColor = ParseColor(d.SecondaryColor, Color.white);
            _badgeText.text = string.IsNullOrEmpty(d.ShortName) ? "" : d.ShortName;
            _badgeText.style.color = ParseColor(d.SecondaryColor, Color.white);
        }

        private VisualElement SwatchRow(string label, string current, Action<string> onPick)
        {
            var box = new VisualElement(); box.AddToClassList("setup-field");
            box.Add(new Label(label) { pickingMode = PickingMode.Ignore });
            var row = new VisualElement(); row.AddToClassList("swatch-row");
            var swatches = new List<VisualElement>();
            foreach (var (name, hex) in Palette)
            {
                var sw = new VisualElement { tooltip = name }; sw.AddToClassList("swatch");
                sw.style.backgroundColor = ParseColor(hex, Color.grey);
                sw.EnableInClassList("selected", string.Equals(hex, current, StringComparison.OrdinalIgnoreCase));
                string h = hex;
                sw.RegisterCallback<ClickEvent>(_ =>
                {
                    foreach (var o in swatches) o.RemoveFromClassList("selected");
                    sw.AddToClassList("selected");
                    onPick(h);
                });
                swatches.Add(sw); row.Add(sw);
            }
            box.Add(row);
            return box;
        }

        // ---------- 2b) Bütçe ----------
        private static readonly Dictionary<string, string> ItemHints = new Dictionary<string, string>
        {
            ["Facilities"] = "Training ground level → player development, fewer injuries",
            ["Scouting"] = "Scout level 1–5 for the whole game → better draft list mix, narrower CA/PA/attribute ranges on unknown players, later: faster scout reports",
            ["Coaching"] = "Coach quality → training efficiency",
            ["U21 academy"] = "How much you can spend on young players (U21 list)",
        };

        private void ShowBudgetPage()
        {
            var d = _data.Seats[_seat];
            var b = d.Budget;
            _card.Clear();
            _card.Add(Title($"BUDGET — {d.ClubName.ToUpperInvariant()}"));
            _card.Add(Note($"Total budget {Money.Format(b.Total)}. Five sliders, each within its own limits; together they cannot exceed the total (a slider stops when the money runs out). " +
                           "TRANSFER BUDGET is one pot that pays transfer fees AND player wages through the season; anything left unallocated is added to it on confirm. Assistant manager is chosen separately later."));

            var remaining = new Label(); remaining.AddToClassList("budget-remaining");
            var error = new Label(); error.AddToClassList("budget-error");
            var rows = new List<(BudgetItemRule rule, Slider slider, Label value, Func<long> get)>();
            var items = BudgetRules.Items;
            long total = b.Total;
            long transfer = b.Transfer;                       // slider değeri (ekran); onayda dağıtılmayan kalan da buna eklenir (ClubBudget.Transfer = Total − kalemler)
            long TransferMin() => BudgetRules.TransferMin(total);
            long Others() => items.Sum(it => it.get(b));
            long Unallocated() => total - transfer - Others();

            // Yığılmış çubuk: dört kalem kendi renginde, dağıtılmayan gri, transfer yeşil (en sonda)
            var bar = new VisualElement(); bar.AddToClassList("budget-bar");
            var segColors = new[] { "#3B5BDB", "#148F77", "#E67E22", "#5DADE2" };
            var segs = new List<VisualElement>();
            for (int i = 0; i < segColors.Length; i++) { var sg = new VisualElement(); sg.AddToClassList("budget-seg"); sg.style.backgroundColor = ParseColor(segColors[i], Color.grey); bar.Add(sg); segs.Add(sg); }
            var freeSeg = new VisualElement(); freeSeg.AddToClassList("budget-seg"); freeSeg.AddToClassList("free"); bar.Add(freeSeg);
            var transferSeg = new VisualElement(); transferSeg.AddToClassList("budget-seg"); transferSeg.AddToClassList("reserve"); bar.Add(transferSeg);
            var legend = new VisualElement(); legend.AddToClassList("row"); legend.style.flexWrap = Wrap.NoWrap; legend.style.marginTop = 4; legend.style.justifyContent = Justify.SpaceBetween;
            void LegendItem(string text, string cls, string color)
            {
                var item = new VisualElement(); item.AddToClassList("row"); item.style.alignItems = Align.Center; item.style.marginRight = 10;
                var dot = new VisualElement(); dot.AddToClassList("legend-dot"); if (cls != null) dot.AddToClassList(cls); if (color != null) dot.style.backgroundColor = ParseColor(color, Color.grey); item.Add(dot);
                var lbl = new Label(text); lbl.AddToClassList("legend-label"); item.Add(lbl);
                legend.Add(item);
            }
            int li = 0;
            foreach (var (rule, _, _) in items) LegendItem(rule.Name, null, segColors[li++]);
            LegendItem("Unallocated → transfer budget", "free", null);
            LegendItem("Transfer budget", "reserve", null);

            Slider transferSlider = null; Label transferValue = null;
            var deco = new Dictionary<Slider, (VisualElement fill, VisualElement block)>();   // slider süsü: solda kalem rengi, sağda ulaşılamayan kısım kırmızı
            void Refresh()
            {
                foreach (var (rule, slider, value, get) in rows)
                {
                    long v = get();
                    value.text = $"{Money.Format(v)}   ({100.0 * v / total:0.#}%)";
                    slider.SetValueWithoutNotify(v / 1e6f);
                    long reach = Math.Min(rule.Max(total), total - transfer - (Others() - v));   // para bitince slider burada durur
                    UpdateDeco(deco[slider], slider, v, reach);
                }
                transferValue.text = $"{Money.Format(transfer)}   ({100.0 * transfer / total:0.#}%)";
                transferSlider.SetValueWithoutNotify(transfer / 1e6f);
                UpdateDeco(deco[transferSlider], transferSlider, transfer, Math.Min((long)Math.Round(transferSlider.highValue * 1e6), total - Others()));
                transferSeg.style.width = Length.Percent(Mathf.Max(0f, 100f * transfer / total));
                int k = 0;
                foreach (var (_, get, _) in items) segs[k++].style.width = Length.Percent(Mathf.Max(0f, 100f * get(b) / total));
                long free = Unallocated();
                freeSeg.style.width = Length.Percent(Mathf.Max(0f, 100f * free / total));
                remaining.text = $"REMAINING: {Money.Format(free)}   ({100.0 * free / total:0.#}%)";   // dağıtılmayan; onayda transfer bütçesine eklenir
                bool ok = BudgetRules.Validate(b, out var err);
                remaining.EnableInClassList("bad", !ok);
                transferSeg.EnableInClassList("bad", !ok);
                error.text = ok ? "" : err;
            }

            VisualElement MakeRow(string title, string hintText, Slider slider, out Label value)
            {
                var row = new VisualElement(); row.AddToClassList("budget-row");
                var head = new VisualElement(); head.AddToClassList("setup-row"); head.style.justifyContent = Justify.SpaceBetween;
                var name = new Label(title); name.AddToClassList("budget-name");
                value = new Label(); value.AddToClassList("budget-value");
                head.Add(name); head.Add(value);
                row.Add(head);
                slider.AddToClassList("budget-slider");
                row.Add(slider);
                var hint = new Label(hintText); hint.AddToClassList("budget-hint");
                row.Add(hint);
                return row;
            }

            // Transfer bütçesi slider'ı (en üstte): diğerleri gibi — kalan para elverdiği kadar, en az TransferMinPct
            long transferMax = total - items.Sum(it => it.rule.Min(total));
            transferSlider = new Slider(TransferMin() / 1e6f, transferMax / 1e6f) { value = transfer / 1e6f };
            deco[transferSlider] = Decorate(transferSlider, ParseColor("#4CD964", Color.green));
            transferSlider.RegisterValueChangedCallback(e =>
            {
                long v = Money.RoundStep((long)Math.Round(e.newValue * 1e6));
                long maxAllowed = total - Others();               // kalemler dolu: para bitince slider durur
                v = Math.Max(TransferMin(), Math.Min(Math.Min(transferMax, maxAllowed), v));
                transfer = v;
                Refresh();
            });
            var tRow = MakeRow("TRANSFER BUDGET", $"{Money.Format(TransferMin())} – {Money.Format(transferMax)}   (at least {BudgetRules.TransferMinPct:0}%)", transferSlider, out transferValue);
            tRow.AddToClassList("transfer");
            _card.Add(tRow);

            foreach (var (rule, get, set) in items)
            {
                var slider = new Slider(rule.Min(total) / 1e6f, rule.Max(total) / 1e6f) { value = get(b) / 1e6f };
                deco[slider] = Decorate(slider, ParseColor(segColors[rows.Count], Color.grey));
                var r = rule; var g = get; var st = set;
                slider.RegisterValueChangedCallback(e =>
                {
                    long v = Money.RoundStep((long)Math.Round(e.newValue * 1e6));
                    v = Math.Max(r.Min(total), Math.Min(r.Max(total), v));
                    long maxAllowed = total - transfer - (Others() - g(b));   // kalan para elverdiği kadar; transfer slider'ı yerinden oynamaz
                    if (v > maxAllowed) v = Math.Max(r.Min(total), Money.RoundStep(maxAllowed));
                    st(b, v);
                    Refresh();
                });
                // Karar 2026-09-21: kalem açıklaması ekranda değil (ItemHints ipucunda kalır), yalnızca alt–üst sınır
                var row = MakeRow(rule.Name.ToUpperInvariant(), $"{Money.Format(rule.Min(total))} – {Money.Format(rule.Max(total))}   ({rule.MinPct:0.#}% – {rule.MaxPct:0.#}%)", slider, out var value);
                if (ItemHints.TryGetValue(rule.Name, out var h)) row.tooltip = h;
                row.AddToClassList("colored"); row.style.borderLeftColor = ParseColor(segColors[rows.Count], Color.grey);   // çubuktaki rengiyle aynı sol şerit
                rows.Add((rule, slider, value, () => g(b)));
                _card.Add(row);
            }
            _card.Add(bar);
            _card.Add(legend);
            _card.Add(remaining);
            _card.Add(error);
            Refresh();

            var buttons = new VisualElement(); buttons.AddToClassList("setup-row"); buttons.style.justifyContent = Justify.SpaceBetween; buttons.style.marginTop = 12;
            var back = new Button(ShowIdentityPage) { text = "◀  BACK" }; back.AddToClassList("setup-btn"); back.AddToClassList("secondary");
            var confirm = new Button(() =>
            {
                if (!BudgetRules.Validate(b, out var err)) { error.text = err; return; }
                b.Allocated = true;
                _seat++;
                if (_seat < _data.Count) ShowIdentityPage(); else Finish();
            }) { text = _seat + 1 < _data.Count ? "CONFIRM — NEXT MANAGER  ▶" : "CONFIRM — START THE GAME  ▶" };
            confirm.AddToClassList("setup-btn");
            buttons.Add(back); buttons.Add(confirm);
            _card.Add(buttons);
        }

        // ---------- 3) Bitir ----------
        private void Finish()
        {
            _card.Clear();
            _card.Add(Title("PREPARING THE WORLD…"));
            var note = Note("Drawing the league, building squads and fixtures.");
            _card.Add(note);
            var boot = GameBootstrap.Instance;
            IVisualElementScheduledItem poll = null;
            poll = _card.schedule.Execute(() =>
            {
                if (boot.Session == null) return;
                poll.Pause();
                _overlay.RemoveFromHierarchy();
                var done = _onDone; _onDone = null;
                Destroy(this);
                done?.Invoke(_data);
            }).Every(100);
        }

        // ---------- slider süsü ----------
        /// <summary>Slider rayına iki katman ekler: soldan değere kadar kalem rengi (fill), ulaşılamayan sağ kısım kırmızı (block).</summary>
        private static (VisualElement fill, VisualElement block) Decorate(Slider s, Color color)
        {
            var tracker = s.Q("unity-tracker") ?? s;
            var fill = new VisualElement(); fill.AddToClassList("slider-fill"); fill.style.backgroundColor = color; fill.pickingMode = PickingMode.Ignore; tracker.Add(fill);
            var block = new VisualElement(); block.AddToClassList("slider-block"); block.pickingMode = PickingMode.Ignore; tracker.Add(block);
            return (fill, block);
        }

        private static void UpdateDeco((VisualElement fill, VisualElement block) d, Slider s, long value, long reach)
        {
            double lo = s.lowValue * 1e6, hi = s.highValue * 1e6, span = hi - lo;
            float pv = span > 0 ? Mathf.Clamp01((float)((value - lo) / span)) : 0f;
            float pr = span > 0 ? Mathf.Clamp01((float)((reach - lo) / span)) : 1f;
            if (pr < pv) pr = pv;
            d.fill.style.width = Length.Percent(100f * pv);
            d.block.style.left = Length.Percent(100f * pr);
            d.block.style.width = Length.Percent(100f * (1f - pr));
            d.block.style.display = pr >= 0.999f ? DisplayStyle.None : DisplayStyle.Flex;
        }

        // ---------- yardımcılar ----------
        private static Label Title(string t) { var l = new Label(t); l.AddToClassList("setup-title"); return l; }
        private static Label Note(string t) { var l = new Label(t); l.AddToClassList("setup-note"); return l; }

        private static VisualElement Field(string label, string value, Action<string> onChange, int maxLength = 40)
        {
            var box = new VisualElement(); box.AddToClassList("setup-field");
            box.Add(new Label(label) { pickingMode = PickingMode.Ignore });
            var tf = new TextField { value = value ?? "", maxLength = maxLength };
            tf.AddToClassList("setup-input");
            tf.RegisterValueChangedCallback(e => onChange(e.newValue));
            box.Add(tf);
            return box;
        }

        public static Color ParseColor(string hex, Color fallback) => ColorUtility.TryParseHtmlString(hex ?? "", out var c) ? c : fallback;
    }
}
