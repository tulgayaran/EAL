using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// MANAGER RANKING penceresi (Home › MANAGER RANKING başlığındaki "›" açar): insan menajerlerin başarı puanı sezon sezon, iki grafikte (Sim.ManagerRanking.History).
    /// ÜSTTE "TOTAL": birikimli toplam · ALTTA "SEASON": her sezonun kendi puanı (karar: sütun değil, o da çizgi) — iki grafik aynı biçimde çizilir (Lines): menajer başına bir çizgi; biten sezonun
    /// noktası dolu, süren sezonunki içi boş halka (puan sezon sonunda kesinleşir); kendi çizgim kalın ve en üstte; eksi puan sıfır çizgisinin altına iner. İki grafiğin yatay ekseni aynıdır (sezonlar 1 … GameConfig.SuccessChartSeasons; oyun daha uzun sürerse uzar) ve alt alta hizalıdır; dikey eksenleri ayrıdır.
    /// Renk koltuğa bağlıdır (oturumdan oturuma değişmez). Solda menajerler son toplamlarına göre dizili: renk, amblem, ad, kısa kulüp adı, o sezonun puanı (PTS) ve o sezonun sonundaki toplam (TOTAL);
    /// grafiklerden birinin üstüne gelince o sezon iki grafikte de işaretlenir ve soldaki sayılar o sezonu gösterir (başlık "SEASON n"). Esc / dışarı tık / CLOSE kapatır.
    /// SOL ALTTA "POINTS": puan tablosu — hangi başarı kaç puan (PointsTable): PL lig sırası → puan (1 … 6 ve küme düşme hattı; eksi puan kırmızı), TP menajerler arası fark kuralı,
    /// kupalar W / RU / SF / QF sütunlarıyla (Champions League, Europa League, FA Cup, Carabao Cup, Community Shield). Oyunda henüz olmayan yarışmanın satırı soluktur.
    /// Satırlar ve puanlar Sim.ManagerRanking.LeagueTable / CupTable'dan (GameConfig.Success*).
    /// </summary>
    public static class ManagerRankingWindow
    {
        /// <summary>Çizgi / sütun renkleri, koltuk sırasıyla (koyu zeminde birbirinden ayrılır).</summary>
        private static readonly Color[] Palette =
        {
            new Color(0.55f, 0.62f, 0.95f), new Color(1.00f, 0.66f, 0.25f), new Color(0.40f, 0.85f, 0.55f), new Color(0.95f, 0.40f, 0.45f),
            new Color(0.35f, 0.85f, 0.90f), new Color(0.98f, 0.86f, 0.35f), new Color(0.95f, 0.55f, 0.78f), new Color(0.80f, 0.55f, 0.95f),
        };
        private static readonly Color Back = new Color(0.094f, 0.098f, 0.133f);   // pencere zemini (içi boş nokta bununla doldurulur)
        private const float Pad = 60f;                                              // ilk ve son sezon kenardan içeride: uçtaki noktalar ve halkalar grafiğin kenarına yapışmaz
        private const float AxisW = 44f;                                            // dikey eksen etiketlerinin eni

        /// <summary>Dikey eksen ölçeği: 0 hep içeride; en çok maxTicks aralık verecek "yuvarlak" adım.</summary>
        private static (int min, int max, int step) Scale(IEnumerable<int> values, int maxTicks)
        {
            var all = values.DefaultIfEmpty(0).ToList(); int lo = Math.Min(0, all.Min()), hi = Math.Max(0, all.Max());
            int step = 10; foreach (int st in new[] { 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 2500, 5000 }) { step = st; if ((hi - lo) / (double)st <= maxTicks) break; }
            int min = (int)Math.Floor(lo / (double)step) * step, max = (int)Math.Ceiling(hi / (double)step) * step; if (max == min) max = min + step;
            return (min, max, step);
        }

        /// <summary>Puan tablosu (pencerenin sol altı): PL — lig sırası başlığı ve altında puanı; TP — menajerler arası fark kuralı; kupalar — ad ve W / RU / SF / QF puanları (0 = "–").
        /// Oyunda henüz olmayan yarışmanın satırı soluk (CupPoints.Active = false).</summary>
        private static VisualElement PointsTable(World world)
        {
            var cfg = GameConfig.Current; var box = new VisualElement(); box.AddToClassList("mrw-points");
            var head = new Label("POINTS"); head.AddToClassList("mrw-pt-head"); box.Add(head);
            VisualElement Row(string cls = null) { var r = new VisualElement(); r.AddToClassList("mrw-pt-row"); if (cls != null) r.AddToClassList(cls); box.Add(r); return r; }
            Label Add(VisualElement row, string text, string cls, string tip = null) { var l = new Label(text); l.AddToClassList(cls); if (tip != null) l.tooltip = tip; row.Add(l); return l; }

            // PL: lig sırası → puan (üstte sıra, altında puan)
            var league = ManagerRanking.LeagueTable(world.SuperLigClubs.Count(), cfg);
            var lh = Row("mrw-pt-cap"); Add(lh, "PL", "mrw-pt-code", "Premier League position"); foreach (var lg in league) Add(lh, lg.Label, "mrw-pt-lg");
            var lv = Row(); Add(lv, "", "mrw-pt-code"); foreach (var lg in league) Add(lv, lg.Points.ToString(GameConfig.Culture), "mrw-pt-lg").EnableInClassList("mrw-pt-neg", lg.Points < 0);
            // TP: menajerler arası lig puanı farkı
            var tp = Row("mrw-pt-tp"); Add(tp, "TP", "mrw-pt-code", "Teams' points"); Add(tp, $"+{cfg.SuccessGapPerPoint.ToString(GameConfig.Culture)} per league point clear of each manager below", "mrw-pt-note");
            // Kupalar: şampiyon · ikinci · yarı final · çeyrek final
            var ch = Row("mrw-pt-cap"); Add(ch, "", "mrw-pt-name");
            Add(ch, "W", "mrw-pt-cell", "Winner"); Add(ch, "RU", "mrw-pt-cell", "Runner-up"); Add(ch, "SF", "mrw-pt-cell", "Semi-final"); Add(ch, "QF", "mrw-pt-cell", "Quarter-final");
            foreach (var cup in ManagerRanking.CupTable(cfg))
            {
                var r = Row(cup.Active ? null : "mrw-pt-off"); Add(r, cup.Name, "mrw-pt-name");
                foreach (int v in cup.Points) Add(r, v == 0 ? "–" : v.ToString(GameConfig.Culture), "mrw-pt-cell");
            }
            return box;
        }

        public static void Show(World world, int myClubId)
        {
            var series = ManagerRanking.History(world);                                  // son toplamı büyük olan önce (soldaki liste)
            int filled = series.Count == 0 ? 0 : series.Max(x => x.Totals.Count);        // noktası olan son sezon
            int seasons = Math.Max(2, Math.Max(GameConfig.Current.SuccessChartSeasons, filled));
            Color ColorOf(ManagerRanking.Series x) => Palette[Math.Abs(x.Seat) % Palette.Length];
            var scT = Scale(series.SelectMany(x => x.Totals), 6); var scS = Scale(series.SelectMany(x => x.Seasons), 6);

            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("mrw-card");
            var title = new Label("MANAGER RANKING"); title.AddToClassList("modal-title"); title.style.alignSelf = Align.Center; card.Add(title);
            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1; body.style.alignItems = Align.Stretch; card.Add(body);

            // ---- Sol: menajerler (son toplama göre) — o sezonun puanı ve toplam ----
            var list = new VisualElement(); list.AddToClassList("mrw-list"); body.Add(list);
            var headRow = new VisualElement(); headRow.AddToClassList("mrw-headrow"); list.Add(headRow);
            var head = new Label(); head.AddToClassList("mrw-head"); headRow.Add(head);
            { var h1 = new Label("PTS"); h1.AddToClassList("mrw-colhead"); h1.AddToClassList("pts"); headRow.Add(h1); var h2 = new Label("TOTAL"); h2.AddToClassList("mrw-colhead"); headRow.Add(h2); }
            var ptsOf = new Dictionary<int, Label>(); var totalOf = new Dictionary<int, Label>();
            foreach (var sr in series)
            {
                var club = world.GetClub(sr.ClubId); bool mine = sr.ClubId == myClubId;
                var row = new VisualElement(); row.AddToClassList("mrw-row");
                var sw = new VisualElement(); sw.AddToClassList("mrw-swatch"); sw.style.backgroundColor = ColorOf(sr); row.Add(sw);
                if (club != null) { var bd = ClubLogos.Badge(club, 20, 8); bd.style.flexShrink = 0; row.Add(bd); }
                var nm = new Label(string.IsNullOrEmpty(sr.Manager) ? LeagueTable.Short(sr.Club) : sr.Manager); nm.AddToClassList("mrw-name"); nm.EnableInClassList("mine", mine); row.Add(nm);
                var cl = new Label(string.IsNullOrEmpty(sr.Manager) ? "" : LeagueTable.Short(sr.Club)); cl.AddToClassList("mrw-club"); row.Add(cl);
                var pv = new Label(); pv.AddToClassList("mrw-pts"); row.Add(pv);
                var tv = new Label(); tv.AddToClassList("mrw-val"); tv.EnableInClassList("mine", mine); row.Add(tv);
                ptsOf[sr.ClubId] = pv; totalOf[sr.ClubId] = tv; list.Add(row);
            }
            // ---- Sol alt: puan tablosu (hangi başarı kaç puan) — menajer listesinin altındaki boşlukta, pencerenin dibine yaslı ----
            { var gap = new VisualElement(); gap.style.flexGrow = 1; list.Add(gap); }
            list.Add(PointsTable(world));

            // ---- Sağ: iki grafik alt alta (aynı yatay eksen) ----
            var right = new VisualElement(); right.style.flexGrow = 1; right.style.flexBasis = 0; body.Add(right);
            int hover = 0;
            float X(float w, int season) => Pad + (w - 2 * Pad) * (season - 1) / (seasons - 1f);

            // Grafik bloğu: küçük başlık, dikey eksen etiketleri + çizim alanı, altında sezon numaraları. Çizim alanını döndürür.
            VisualElement Chart(string name, (int min, int max, int step) sc)
            {
                var cap = new Label(name); cap.AddToClassList("mrw-chart-title"); right.Add(cap);
                var chartRow = new VisualElement(); chartRow.AddToClassList("row"); chartRow.AddToClassList("lpw-chart-row"); chartRow.style.flexBasis = 0; right.Add(chartRow);
                var yAxis = new VisualElement(); yAxis.AddToClassList("lpw-yaxis"); yAxis.style.width = AxisW; chartRow.Add(yAxis);
                for (int tick = sc.min; tick <= sc.max; tick += sc.step)
                {
                    var yl = new Label(tick.ToString(GameConfig.Culture)) { pickingMode = PickingMode.Ignore }; yl.AddToClassList("lpw-axis-label"); yl.AddToClassList("y");
                    yl.style.top = Length.Percent(100f * (sc.max - tick) / (sc.max - sc.min)); yAxis.Add(yl);
                }
                var area = new VisualElement(); area.AddToClassList("lpw-plot"); chartRow.Add(area);
                var xRow = new VisualElement(); xRow.AddToClassList("row"); xRow.AddToClassList("lpw-xrow"); right.Add(xRow);
                var xPad = new VisualElement(); xPad.AddToClassList("lpw-yaxis"); xPad.style.width = AxisW; xRow.Add(xPad);
                var xAxis = new VisualElement(); xAxis.style.flexGrow = 1; xAxis.style.marginLeft = Pad; xAxis.style.marginRight = Pad; xRow.Add(xAxis);
                for (int season = 1; season <= seasons; season++)
                {
                    var xl = new Label(season.ToString(GameConfig.Culture)) { pickingMode = PickingMode.Ignore }; xl.AddToClassList("lpw-axis-label"); xl.AddToClassList("x"); xl.EnableInClassList("mrw-now", season == filled);
                    xl.style.left = Length.Percent(100f * (season - 1) / (seasons - 1)); xAxis.Add(xl);
                }
                return area;
            }
            // Ortak zemin: yatay ızgara (0 çizgisi belirgin), sezon çizgileri (üstüne gelinen belirgin)
            void Grid(Painter2D p, float w, float h, (int min, int max, int step) sc)
            {
                p.lineWidth = 1f;
                for (int tick = sc.min; tick <= sc.max; tick += sc.step) { float y = h * (sc.max - tick) / (float)(sc.max - sc.min); p.strokeColor = new Color(1, 1, 1, tick == 0 ? 0.18f : 0.05f); p.BeginPath(); p.MoveTo(new Vector2(0, y)); p.LineTo(new Vector2(w, y)); p.Stroke(); }
                for (int season = 1; season <= seasons; season++) { p.strokeColor = new Color(1, 1, 1, season == hover ? 0.30f : 0.05f); p.BeginPath(); p.MoveTo(new Vector2(X(w, season), 0)); p.LineTo(new Vector2(X(w, season), h)); p.Stroke(); }
            }

            // Çizgi grafiği (iki grafik de): menajer başına bir çizgi, sezon noktaları — biten sezon dolu, süren sezon içi boş halka; kendi çizgim kalın ve en üstte; üstüne gelinen sezonun noktaları büyür
            void Lines(MeshGenerationContext ctx, (int min, int max, int step) sc, Func<ManagerRanking.Series, List<int>> valuesOf)
            {
                var p = ctx.painter2D; var rc = ctx.visualElement.contentRect; float w = rc.width, h = rc.height;
                float Y(int v) => h * (sc.max - v) / (float)(sc.max - sc.min);
                Grid(p, w, h, sc);
                foreach (var sr in series.Where(x => x.ClubId != myClubId).Concat(series.Where(x => x.ClubId == myClubId)))   // kendi çizgim en üstte
                {
                    var vals = valuesOf(sr); var col = ColorOf(sr); bool me = sr.ClubId == myClubId; int n = vals.Count; if (n == 0) continue;
                    if (n > 1)
                    {
                        p.strokeColor = col; p.lineWidth = me ? 3f : 2f; p.lineJoin = LineJoin.Round; p.lineCap = LineCap.Round;
                        p.BeginPath(); for (int i = 0; i < n; i++) { var lp = new Vector2(X(w, i + 1), Y(vals[i])); if (i == 0) p.MoveTo(lp); else p.LineTo(lp); }
                        p.Stroke();
                    }
                    for (int i = 0; i < n; i++)
                    {
                        var pt = new Vector2(X(w, i + 1), Y(vals[i])); bool live = sr.Live && i == n - 1; float rad = (me ? 5f : 4f) + (i + 1 == hover ? 1.5f : 0f);
                        p.fillColor = live ? Back : col; p.BeginPath(); p.Arc(pt, rad, 0f, 360f); p.Fill();
                        if (live) { p.strokeColor = col; p.lineWidth = me ? 2.6f : 2f; p.BeginPath(); p.Arc(pt, rad, 0f, 360f); p.Stroke(); }
                    }
                }
            }

            // ---- Üst: birikimli toplam ----
            var plotT = Chart("TOTAL", scT);
            plotT.generateVisualContent += ctx => Lines(ctx, scT, sr => sr.Totals);

            // ---- Alt: her sezonun kendi puanı (o da çizgi) ----
            var plotS = Chart("SEASON", scS);
            plotS.generateVisualContent += ctx => Lines(ctx, scS, sr => sr.Seasons);

            void Readout()
            {
                int season = hover > 0 ? hover : filled;
                head.text = season <= 0 ? "" : $"SEASON {season}";
                foreach (var sr in series)
                {
                    bool has = season >= 1 && season <= sr.Totals.Count;
                    if (ptsOf.TryGetValue(sr.ClubId, out var pl)) pl.text = has ? sr.Seasons[season - 1].ToString(GameConfig.Culture) : "–";
                    if (totalOf.TryGetValue(sr.ClubId, out var tl)) tl.text = has ? sr.Totals[season - 1].ToString(GameConfig.Culture) : "–";
                }
            }
            void Track(VisualElement area)
            {
                area.RegisterCallback<PointerMoveEvent>(e =>
                {
                    float w = Mathf.Max(1f, area.contentRect.width - 2 * Pad);
                    int season = Mathf.Clamp(Mathf.RoundToInt((e.localPosition.x - Pad) / w * (seasons - 1)) + 1, 1, Math.Max(1, filled));
                    if (season == hover) return;
                    hover = season; plotT.MarkDirtyRepaint(); plotS.MarkDirtyRepaint(); Readout();
                });
                area.RegisterCallback<PointerLeaveEvent>(_ => { hover = 0; plotT.MarkDirtyRepaint(); plotS.MarkDirtyRepaint(); Readout(); });
            }
            Track(plotT); Track(plotS);

            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.justifyContent = Justify.FlexEnd;
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; close.style.paddingLeft = 18; close.style.paddingRight = 18; actions.Add(close);
            card.Add(actions);

            Readout();
            UIShell.Instance.ShowModal(card);
        }
    }
}
