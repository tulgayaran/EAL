using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;
using Match = SuperLig.Core.Sim.Match;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// LEAGUE POSITIONS penceresi (Home › LEAGUE TABLE: "League Positions" yanındaki küçük ▶ ya da küçük grafiğin kendisi açar). Solda ligin bütün kulüpleri bugünkü sırayla (sıra, amblem, ad;
    /// insan kulüpleri mor, kendi kulübüm turuncu kalın) — tıklanan kulüp grafiğe eklenir / çıkar, seçilenin kutusu çizgisinin renginde. Sağda büyük sıra grafiği: her seçili kulübün her oynanmış
    /// haftanın sonundaki sırası (1 üstte, sonuncu altta; yatay eksen sezonun bütün haftaları, o haftaya kadar maçı olmayan kulübün noktası yok). Açılışta yalnız kendi kulübüm seçili.
    /// Grafiğin üstüne gelince o haftanın dikey çizgisi ve üst satırda seçili kulüplerin o haftaki sıraları. Renkler seçim sırasıyla paletten (çıkan kulübün rengi boşa düşer).
    /// CLEAR seçimi boşaltır; Esc / dışarı tık / CLOSE kapatır.
    /// </summary>
    public static class LeaguePositionsWindow
    {
        /// <summary>Çizgi renkleri (koyu zeminde birbirinden ayrılır); ilki küçük grafiğin mavisi. 12'den çok seçimde renkler yinelenir.</summary>
        private static readonly Color[] Palette =
        {
            new Color(0.55f, 0.62f, 0.95f), new Color(1.00f, 0.66f, 0.25f), new Color(0.40f, 0.85f, 0.55f), new Color(0.95f, 0.40f, 0.45f),
            new Color(0.80f, 0.55f, 0.95f), new Color(0.35f, 0.85f, 0.90f), new Color(0.98f, 0.86f, 0.35f), new Color(0.95f, 0.55f, 0.78f),
            new Color(0.65f, 0.82f, 0.40f), new Color(0.90f, 0.70f, 0.55f), new Color(0.60f, 0.80f, 1.00f), new Color(0.78f, 0.78f, 0.84f),
        };

        public static void Show(World world, int myClubId, string league, IList<Club> clubs, IList<Match> matches)
        {
            var played = matches.Where(m => m.Played).ToList();
            int maxRound = played.Count == 0 ? 0 : played.Max(m => m.Round);
            int rounds = Math.Max(Math.Max(maxRound, 2), matches.Count == 0 ? 38 : matches.Max(m => m.Round));
            int n = clubs.Count;

            // sıra[kulüp][hafta − 1]: o haftanın sonundaki sıra; o haftaya kadar maçı yoksa 0 (nokta çizilmez)
            var rank = clubs.ToDictionary(c => c.Id, _ => new int[maxRound]);
            for (int r = 1; r <= maxRound; r++)
            {
                var upTo = played.Where(m => m.Round <= r).ToList();
                var seen = new HashSet<int>(upTo.SelectMany(m => new[] { m.HomeClubId, m.AwayClubId }));
                foreach (var row in LeagueTable.Compute(world, myClubId, clubs, upTo))
                    if (seen.Contains(row.ClubId) && rank.TryGetValue(row.ClubId, out var arr)) arr[r - 1] = row.Rank;
            }
            var now = LeagueTable.Compute(world, myClubId, clubs, played);   // liste bugünkü sırayla

            var sel = new List<int>();                          // seçim sırası (çizim sırası; kendi kulübüm hep en üstte çizilir)
            var color = new Dictionary<int, Color>();
            void Add(int id)
            {
                int k = 0; while (k < Palette.Length && color.Values.Contains(Palette[k])) k++;
                color[id] = Palette[k < Palette.Length ? k : sel.Count % Palette.Length];
                sel.Add(id);
            }
            void Remove(int id) { sel.Remove(id); color.Remove(id); }
            if (rank.ContainsKey(myClubId)) Add(myClubId);

            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("lpw-card");
            var title = new Label($"LEAGUE POSITIONS — {league.ToUpperInvariant()}"); title.AddToClassList("modal-title"); title.style.alignSelf = Align.Center; card.Add(title);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1; body.style.alignItems = Align.Stretch; card.Add(body);

            // ---- Sol: kulüp listesi ----
            var listScroll = new ScrollView(ScrollViewMode.Vertical); listScroll.AddToClassList("lpw-list"); body.Add(listScroll);
            var rows = new Dictionary<int, (VisualElement row, VisualElement swatch)>();
            // ---- Sağ: üstte seçilenlerin o haftaki sıraları (üstüne gelince), grafik, eksenler ----
            var right = new VisualElement(); right.style.flexGrow = 1; right.style.flexBasis = 0; body.Add(right);
            var readout = new VisualElement(); readout.AddToClassList("row"); readout.AddToClassList("lpw-readout"); right.Add(readout);

            var chartRow = new VisualElement(); chartRow.AddToClassList("row"); chartRow.AddToClassList("lpw-chart-row"); right.Add(chartRow);
            var yAxis = new VisualElement(); yAxis.AddToClassList("lpw-yaxis"); chartRow.Add(yAxis);
            for (int k = 1; k <= n; k++)
            {
                var l = new Label(k.ToString()) { pickingMode = PickingMode.Ignore }; l.AddToClassList("lpw-axis-label"); l.AddToClassList("y");
                l.style.top = Length.Percent(n <= 1 ? 0 : 100f * (k - 1) / (n - 1)); yAxis.Add(l);
            }
            var plot = new VisualElement(); plot.AddToClassList("lpw-plot"); chartRow.Add(plot);

            var xRow = new VisualElement(); xRow.AddToClassList("row"); xRow.AddToClassList("lpw-xrow"); right.Add(xRow);
            var xPad = new VisualElement(); xPad.AddToClassList("lpw-yaxis"); xRow.Add(xPad);
            var xAxis = new VisualElement(); xAxis.style.flexGrow = 1; xRow.Add(xAxis);
            for (int r = 1; r <= rounds; r++)
            {
                if (!(r == 1 || r % 5 == 0 || (r == rounds && rounds % 5 > 2))) continue;   // 1, 5, 10 … ve son hafta (bir öncekiyle çakışmıyorsa)
                var l = new Label(r.ToString()) { pickingMode = PickingMode.Ignore }; l.AddToClassList("lpw-axis-label"); l.AddToClassList("x");
                l.style.left = Length.Percent(100f * (r - 1) / (rounds - 1)); xAxis.Add(l);
            }

            int hover = 0;
            float X(float w, int r) => w * (r - 1) / (rounds - 1f);
            float Y(float h, int k) => n <= 1 ? 0 : h * (k - 1) / (n - 1f);
            plot.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rc = ctx.visualElement.contentRect; float w = rc.width, h = rc.height;
                p.lineWidth = 1f;
                for (int k = 1; k <= n; k++) { p.strokeColor = new Color(1, 1, 1, k == 1 || k == n ? 0.12f : 0.045f); p.BeginPath(); p.MoveTo(new Vector2(0, Y(h, k))); p.LineTo(new Vector2(w, Y(h, k))); p.Stroke(); }
                for (int r = 5; r < rounds; r += 5) { p.strokeColor = new Color(1, 1, 1, 0.045f); p.BeginPath(); p.MoveTo(new Vector2(X(w, r), 0)); p.LineTo(new Vector2(X(w, r), h)); p.Stroke(); }
                if (hover > 0) { p.strokeColor = new Color(1, 1, 1, 0.30f); p.BeginPath(); p.MoveTo(new Vector2(X(w, hover), 0)); p.LineTo(new Vector2(X(w, hover), h)); p.Stroke(); }
                foreach (int id in sel.Where(x => x != myClubId).Concat(sel.Where(x => x == myClubId)))   // kendi kulübüm en üstte
                {
                    var arr = rank[id]; var col = color[id]; bool me = id == myClubId;
                    p.strokeColor = col; p.lineWidth = me ? 2.8f : 2f; p.lineJoin = LineJoin.Round; p.lineCap = LineCap.Round;
                    bool open = false; p.BeginPath();
                    for (int r = 1; r <= maxRound; r++)
                    {
                        if (arr[r - 1] == 0) { if (open) { p.Stroke(); p.BeginPath(); open = false; } continue; }
                        var pt = new Vector2(X(w, r), Y(h, arr[r - 1]));
                        if (!open) { p.MoveTo(pt); open = true; } else p.LineTo(pt);
                    }
                    if (open) p.Stroke();
                    p.fillColor = col; int lastR = 0;
                    for (int r = 1; r <= maxRound; r++)
                    {
                        if (arr[r - 1] == 0) continue; lastR = r;
                        p.BeginPath(); p.Arc(new Vector2(X(w, r), Y(h, arr[r - 1])), r == hover ? 4.5f : me ? 2.4f : 1.9f, 0f, 360f); p.Fill();
                    }
                    if (lastR > 0 && lastR != hover) { p.BeginPath(); p.Arc(new Vector2(X(w, lastR), Y(h, arr[lastR - 1])), 4f, 0f, 360f); p.Fill(); }
                }
            };

            void Readout()
            {
                readout.Clear();
                if (hover <= 0) return;
                var wk = new Label($"WEEK {hover}"); wk.AddToClassList("lpw-week"); readout.Add(wk);
                foreach (var id in sel.Where(x => hover <= maxRound && rank[x][hover - 1] > 0).OrderBy(x => rank[x][hover - 1]))
                {
                    var dot = new VisualElement(); dot.AddToClassList("lpw-dot"); dot.style.backgroundColor = color[id]; readout.Add(dot);
                    var c = world.GetClub(id);
                    var l = new Label($"{Ordinal(rank[id][hover - 1])} {c?.Name}"); l.AddToClassList("lpw-read"); readout.Add(l);
                }
            }

            plot.RegisterCallback<PointerMoveEvent>(e =>
            {
                float w = Mathf.Max(1f, plot.contentRect.width);
                int r = Mathf.Clamp(Mathf.RoundToInt(e.localPosition.x / w * (rounds - 1)) + 1, 1, rounds);
                if (r == hover) return;
                hover = r; plot.MarkDirtyRepaint(); Readout();
            });
            plot.RegisterCallback<PointerLeaveEvent>(_ => { hover = 0; plot.MarkDirtyRepaint(); Readout(); });

            void Refresh()
            {
                foreach (var kv in rows)
                {
                    bool on = color.TryGetValue(kv.Key, out var col);
                    kv.Value.row.EnableInClassList("on", on);
                    kv.Value.swatch.style.backgroundColor = on ? col : new StyleColor(StyleKeyword.Null);
                    var bc = on ? col : new Color(0.59f, 0.6f, 0.66f);
                    kv.Value.swatch.style.borderTopColor = kv.Value.swatch.style.borderBottomColor = kv.Value.swatch.style.borderLeftColor = kv.Value.swatch.style.borderRightColor = bc;
                }
                plot.MarkDirtyRepaint(); Readout();
            }

            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.justifyContent = Justify.FlexEnd;
            var clear = new Button(() => { sel.Clear(); color.Clear(); Refresh(); }) { text = "CLEAR" }; clear.AddToClassList("tool-btn"); clear.style.height = 32; clear.style.paddingLeft = 18; clear.style.paddingRight = 18; actions.Add(clear);
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.marginLeft = 10; close.style.height = 32; close.style.paddingLeft = 18; close.style.paddingRight = 18; actions.Add(close);
            card.Add(actions);

            // liste en sonda doldurulur: satır tıklaması Refresh'i çağırır (yukarıdaki her şey kurulmuş olmalı)
            foreach (var r in now)
            {
                var c = world.GetClub(r.ClubId); if (c == null) continue;
                var row = new VisualElement(); row.AddToClassList("lpw-club");
                var sw = new VisualElement { pickingMode = PickingMode.Ignore }; sw.AddToClassList("lpw-swatch"); row.Add(sw);
                var rk = new Label(r.Rank.ToString()) { pickingMode = PickingMode.Ignore }; rk.AddToClassList("lpw-rank"); row.Add(rk);
                var bd = ClubLogos.Badge(c, 18, 7); bd.pickingMode = PickingMode.Ignore; bd.style.flexShrink = 0; row.Add(bd);
                var nm = new Label(c.Name) { pickingMode = PickingMode.Ignore }; nm.AddToClassList("lpw-name"); nm.EnableInClassList("human", c.IsHuman); nm.EnableInClassList("mine", c.Id == myClubId); row.Add(nm);
                int id = c.Id;
                row.RegisterCallback<ClickEvent>(_ => { if (color.ContainsKey(id)) Remove(id); else Add(id); Refresh(); });
                listScroll.Add(row); rows[id] = (row, sw);
            }

            Refresh();
            UIShell.Instance.ShowModal(card);
        }

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");
    }
}
