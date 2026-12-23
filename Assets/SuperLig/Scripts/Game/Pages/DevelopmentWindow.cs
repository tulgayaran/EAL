using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// DEVELOPMENT penceresi (oyuncu sayfası › DEVELOPMENT kutusuna tıklayınca; FM'in Development › Attributes grafiği — tasarım §11.6). Veri: Sim.Development.History — niteliklerin ay ay
    /// değerleri (gelişim kaydı + hesaplanan dalgalanma; ilk aylık adımdan bir önceki aydan bugüne, en çok GameConfig.DevHistoryMonths ay).
    /// Solda oyuncunun nitelikleri üç grupta (saha oyuncusu Technical · Mental · Physical; kaleci Goalkeeping · Mental · Physical), ada göre: renk kutusu, ad, eğilim oku (seçili süreye göre
    /// yükseliyorsa sağ yukarı yeşil, düşüyorsa sağ aşağı kırmızı — Sim.Development.Trend, oyuncu sayfasındaki oklarla aynı) ve bugünkü değer (1–20). Satıra tıklanınca nitelik grafiğe eklenir / çıkar; açılışta mevkinin anahtar nitelikleri seçilidir (ağırlığı en yüksek 12'si).
    /// Sağda grafik: yatay eksen aylar, dikey eksen 0–20; her seçili niteliğin çizgisi kesirli ekran ölçeğinde (iç 1–99 → 1 + (iç − 1) / 5: tam kısmı oyuncu sayfasındaki sayı).
    /// Üstüne gelince o ayın dikey çizgisi ve üst satırda ay ile imlece en yakın çizginin niteliği ve o ayki değeri ("APR 2027 · Acceleration 14").
    /// Sağ üstte CHANGES SINCE seçicisi (Last month · 3 months · 6 months · 12 months · Start) okların karşılaştırdığı ayı belirler; açılışta 12 months (oyuncu sayfasındaki oklar). CLEAR seçimi boşaltır; Esc / dışarı tık / CLOSE kapatır.
    /// İskelet ve çizim LEAGUE POSITIONS penceresiyle ortaktır (lpw-* sınıfları, Painter2D).
    /// </summary>
    public static class DevelopmentWindow
    {
        /// <summary>Kesirli ekran ölçeği: iç değer 1–99 → 1,0 … 20,6 (61–65 → 13,0–13,8; tam kısmı ekrandaki sayı). Oyuncuda olmayan nitelik (0) → 0.</summary>
        public static float Scale(int v) => v <= 0 ? 0f : 1f + (v - 1) / 5f;

        private static readonly string[] SinceNames = { "Last month", "3 months", "6 months", "12 months", "Start" };
        private static readonly int[] SinceMonths = { 1, 3, 6, 12, int.MaxValue };

        /// <summary>Pencereyi açar. Henüz aylık adım atılmadıysa geçmiş tek noktadır (bugün): grafik her niteliği tek noktayla çizer ve okuma satırında ilk adımın günü yazar.</summary>
        public static void Show(World world, Player p)
        {
            var (first, vals) = Development.History(world, p);
            int n = vals.Length;
            var cur = vals[n - 1];

            var groups = AttrInfo.Groups.Where(g => g.name != "Goalkeeping" && g.name != "Technical").ToList();
            groups.Insert(0, AttrInfo.Groups.First(g => g.name == (p.IsGoalkeeper ? "Goalkeeping" : "Technical")));

            var sel = new List<Attr>();                          // seçim sırası (çizim sırası)
            var color = new Dictionary<Attr, Color>();
            void Add(Attr a)
            {
                int k = 0; while (k < 12 && color.Values.Contains(LeaguePositionsWindow.PaletteColor(k))) k++;
                color[a] = LeaguePositionsWindow.PaletteColor(k < 12 ? k : sel.Count);
                sel.Add(a);
            }
            void Remove(Attr a) { sel.Remove(a); color.Remove(a); }
            foreach (var (a, _) in RatingCalculator.WeightsOf(p.Position).OrderByDescending(x => x.w)) if (cur[(int)a] > 0 && sel.Count < 12 && !color.ContainsKey(a)) Add(a);   // açılışta mevkinin anahtar nitelikleri

            int since = Development.TrendMonths;   // okların karşılaştırdığı ay: bu kadar ay önce (açılışta oyuncu sayfasındaki okların süresi)

            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("lpw-card");
            var title = new Label($"DEVELOPMENT — {p.Name.ToUpperInvariant()}"); title.AddToClassList("modal-title"); title.style.alignSelf = Align.Center; card.Add(title);

            var top = new VisualElement(); top.AddToClassList("row"); top.AddToClassList("dvw-top"); card.Add(top);
            var topLabel = new Label("CHANGES SINCE"); topLabel.AddToClassList("dvw-top-label"); top.Add(topLabel);
            var dd = new DropdownField(SinceNames.ToList(), Math.Max(0, Array.IndexOf(SinceMonths, since))); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.style.width = 150; top.Add(dd);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1; body.style.alignItems = Align.Stretch; card.Add(body);

            // ---- Sol: nitelik listesi ----
            var listScroll = new ScrollView(ScrollViewMode.Vertical); listScroll.AddToClassList("lpw-list"); body.Add(listScroll);
            var rows = new Dictionary<Attr, (VisualElement row, VisualElement swatch, VisualElement arrow)>();
            // ---- Sağ: grafik ----
            var today = world.Calendar.Today.Date;
            string empty = n >= 2 ? null : $"First monthly update: {new DateTime(today.Year, today.Month, 1).AddMonths(1).ToString("d MMM yyyy", UIShell.UiCulture)}";
            var chart = Chart(first, vals, () => sel, a => color[a], empty, out var repaint);
            chart.style.flexGrow = 1; chart.style.flexBasis = 0; body.Add(chart);

            void Refresh()
            {
                var dirs = Development.TrendLevels(world, p, first, vals, since);   // kademe (+2 … −2): okun rengi ve eğimi
                foreach (var kv in rows)
                {
                    bool on = color.TryGetValue(kv.Key, out var col);
                    kv.Value.row.EnableInClassList("on", on);
                    kv.Value.swatch.style.backgroundColor = on ? col : new StyleColor(StyleKeyword.Null);
                    var bc = on ? col : new Color(0.59f, 0.6f, 0.66f);
                    kv.Value.swatch.style.borderTopColor = kv.Value.swatch.style.borderBottomColor = kv.Value.swatch.style.borderLeftColor = kv.Value.swatch.style.borderRightColor = bc;
                    PlayerPage.SetTrend(kv.Value.arrow, dirs[(int)kv.Key]);
                }
                repaint();
            }
            dd.RegisterValueChangedCallback(e => { int i = Array.IndexOf(SinceNames, e.newValue); if (i < 0) return; since = SinceMonths[i]; Refresh(); });

            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.justifyContent = Justify.FlexEnd;
            var clear = new Button(() => { sel.Clear(); color.Clear(); Refresh(); }) { text = "CLEAR" }; clear.AddToClassList("tool-btn"); clear.style.height = 32; clear.style.paddingLeft = 18; clear.style.paddingRight = 18; actions.Add(clear);
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.marginLeft = 10; close.style.height = 32; close.style.paddingLeft = 18; close.style.paddingRight = 18; actions.Add(close);
            card.Add(actions);

            // liste en sonda doldurulur: satır tıklaması Refresh'i çağırır (yukarıdaki her şey kurulmuş olmalı)
            foreach (var (gname, attrs) in groups)
            {
                var present = attrs.Where(a => cur[(int)a] > 0).OrderBy(a => AttrInfo.Name(a), StringComparer.Ordinal).ToList();
                if (present.Count == 0) continue;
                var head = new Label(gname.ToUpperInvariant()); head.AddToClassList("dvw-head"); listScroll.Add(head);
                foreach (var a in present)
                {
                    var row = new VisualElement(); row.AddToClassList("lpw-club");
                    var sw = new VisualElement { pickingMode = PickingMode.Ignore }; sw.AddToClassList("lpw-swatch"); row.Add(sw);
                    var nm = new Label(AttrInfo.Name(a)) { pickingMode = PickingMode.Ignore }; nm.AddToClassList("lpw-name"); nm.style.flexGrow = 1; nm.style.marginLeft = 0; row.Add(nm);
                    var ar = PlayerPage.TrendArrow(0); row.Add(ar);
                    int fm = Attributes.ToFm(cur[(int)a]);
                    var vl = new Label(fm.ToString()) { pickingMode = PickingMode.Ignore }; vl.AddToClassList("dvw-val"); vl.style.color = Page.AttrNumColor(fm); row.Add(vl);
                    var attr = a;
                    row.RegisterCallback<ClickEvent>(_ => { if (color.ContainsKey(attr)) Remove(attr); else Add(attr); Refresh(); });
                    listScroll.Add(row); rows[a] = (row, sw, ar);
                }
            }

            Refresh();
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>
        /// Nitelik grafiği (Painter2D): üstte okuma satırı (sabit yükseklik — grafik kaymaz), solda 0–20 ekseni, ortada çizim (5'er yatay çizgi, her ay silik dikey çizgi; seçili niteliklerin
        /// çizgileri, her ayın küçük noktası), altta ay ekseni ("4/27"; nokta sayısına göre her ay, iki ayda ya da üç ayda bir ve son ay). Üstüne gelince o ayın dikey çizgisi, imlece en yakın
        /// çizgi kalınlaşır ve okuma satırında ay + o niteliğin adı ve ekran değeri yazar. Seçim ve renkler çağırandan; repaint seçim değişince çağrılır.
        /// </summary>
        /// <param name="empty">Üstüne gelinmezken okuma satırında duran not (tek noktalı geçmişte ilk adımın günü); null: boş.</param>
        private static VisualElement Chart(int first, int[][] vals, Func<IList<Attr>> selected, Func<Attr, Color> colorOf, string empty, out Action repaint)
        {
            int n = vals.Length;
            var root = new VisualElement(); root.AddToClassList("lpw-chart");
            var readout = new VisualElement(); readout.AddToClassList("row"); readout.AddToClassList("lpw-readout"); root.Add(readout);

            var chartRow = new VisualElement(); chartRow.AddToClassList("row"); chartRow.AddToClassList("lpw-chart-row"); root.Add(chartRow);
            var yAxis = new VisualElement(); yAxis.AddToClassList("lpw-yaxis"); chartRow.Add(yAxis);
            for (int v = 0; v <= 20; v += 5)
            {
                var l = new Label(v.ToString()) { pickingMode = PickingMode.Ignore }; l.AddToClassList("lpw-axis-label"); l.AddToClassList("y");
                l.style.top = Length.Percent(100f - 5f * v); yAxis.Add(l);
            }
            var plot = new VisualElement(); plot.AddToClassList("lpw-plot"); chartRow.Add(plot);

            var xRow = new VisualElement(); xRow.AddToClassList("row"); xRow.AddToClassList("lpw-xrow"); root.Add(xRow);
            var xPad = new VisualElement(); xPad.AddToClassList("lpw-yaxis"); xRow.Add(xPad);
            var xAxis = new VisualElement(); xAxis.style.flexGrow = 1; xRow.Add(xAxis);
            int every = n <= 13 ? 1 : n <= 25 ? 2 : 3;
            for (int i = 0; i < n; i++)
            {
                if (!(i % every == 0 || i == n - 1) || (i != n - 1 && n - 1 - i < every)) continue;   // son aydan hemen önceki etiket çakışmasın
                var d = Development.MonthDate(first + i);
                var l = new Label($"{d.Month}/{d.Year % 100:00}") { pickingMode = PickingMode.Ignore }; l.AddToClassList("lpw-axis-label"); l.AddToClassList("x"); l.AddToClassList("dvw-x");
                l.style.left = Length.Percent(n <= 1 ? 50f : 100f * i / (n - 1)); xAxis.Add(l);
            }

            int hover = -1; Attr? hoverAttr = null;
            float X(float w, int i) => n <= 1 ? w / 2f : w * i / (n - 1f);   // tek nokta: ortada
            float Y(float h, float val) => h * (1f - Mathf.Clamp(val, 0f, 20f) / 20f);
            plot.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rc = ctx.visualElement.contentRect; float w = rc.width, h = rc.height;
                p.lineWidth = 1f;
                for (int v = 0; v <= 20; v++) { p.strokeColor = new Color(1, 1, 1, v == 0 || v == 20 ? 0.12f : v % 5 == 0 ? 0.08f : 0.025f); p.BeginPath(); p.MoveTo(new Vector2(0, Y(h, v))); p.LineTo(new Vector2(w, Y(h, v))); p.Stroke(); }
                for (int i = 1; i < n - 1; i++) { p.strokeColor = new Color(1, 1, 1, 0.045f); p.BeginPath(); p.MoveTo(new Vector2(X(w, i), 0)); p.LineTo(new Vector2(X(w, i), h)); p.Stroke(); }
                if (hover >= 0) { p.strokeColor = new Color(1, 1, 1, 0.30f); p.BeginPath(); p.MoveTo(new Vector2(X(w, hover), 0)); p.LineTo(new Vector2(X(w, hover), h)); p.Stroke(); }
                var sel = selected();
                foreach (var a in sel.Where(x => x != hoverAttr).Concat(sel.Where(x => x == hoverAttr)))   // imlecin gösterdiği çizgi en üstte
                {
                    int k = (int)a; var col = colorOf(a); bool hot = hoverAttr == a;
                    p.strokeColor = col; p.lineWidth = hot ? 3f : 1.8f; p.lineJoin = LineJoin.Round; p.lineCap = LineCap.Round;
                    p.BeginPath();
                    for (int i = 0; i < n; i++) { var pt = new Vector2(X(w, i), Y(h, Scale(vals[i][k]))); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); }
                    p.Stroke();
                    p.fillColor = col;
                    for (int i = 0; i < n; i++)
                    {
                        float r = i == hover ? (hot ? 4.5f : 3f) : n <= 1 ? 3.5f : n <= 40 ? 1.6f : 0f; if (r <= 0f) continue;
                        p.BeginPath(); p.Arc(new Vector2(X(w, i), Y(h, Scale(vals[i][k]))), r, 0f, 360f); p.Fill();
                    }
                }
            };

            void Readout()
            {
                readout.Clear();
                if (hover < 0) { if (empty != null) { var el = new Label(empty); el.AddToClassList("lpw-read"); readout.Add(el); } return; }
                var wl = new Label(Development.MonthDate(first + hover).ToString("MMM yyyy", UIShell.UiCulture).ToUpperInvariant()); wl.AddToClassList("lpw-week"); readout.Add(wl);
                if (hoverAttr == null) return;
                var a = hoverAttr.Value;
                var dot = new VisualElement(); dot.AddToClassList("lpw-dot"); dot.style.backgroundColor = colorOf(a); readout.Add(dot);
                var l = new Label($"{AttrInfo.Name(a)} {Attributes.ToFm(vals[hover][(int)a])}"); l.AddToClassList("lpw-read"); readout.Add(l);
            }

            plot.RegisterCallback<PointerMoveEvent>(e =>
            {
                float w = Mathf.Max(1f, plot.contentRect.width), h = Mathf.Max(1f, plot.contentRect.height);
                int i = n <= 1 ? 0 : Mathf.Clamp(Mathf.RoundToInt(e.localPosition.x / w * (n - 1)), 0, n - 1);
                Attr? best = null; float bestD = float.MaxValue;
                foreach (var a in selected()) { float dy = Mathf.Abs(Y(h, Scale(vals[i][(int)a])) - e.localPosition.y); if (dy < bestD) { bestD = dy; best = a; } }
                if (i == hover && best == hoverAttr) return;
                hover = i; hoverAttr = best; plot.MarkDirtyRepaint(); Readout();
            });
            plot.RegisterCallback<PointerLeaveEvent>(_ => { hover = -1; hoverAttr = null; plot.MarkDirtyRepaint(); Readout(); });

            repaint = () => { if (hoverAttr != null && !selected().Contains(hoverAttr.Value)) hoverAttr = null; plot.MarkDirtyRepaint(); Readout(); };
            Readout();
            return root;
        }
    }
}
