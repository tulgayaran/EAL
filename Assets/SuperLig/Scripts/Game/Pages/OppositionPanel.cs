using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;
using Color = UnityEngine.Color;
using Vector2 = UnityEngine.Vector2;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// RAKİP RAPORU paneli (karar; tasarım §9.2 "Rakip raporu"): Inbox'ta maç günü mesajının altında çizilir (InboxPage.FillBody — mesajın maç anahtarından). Hesap çekirdektedir
    /// (Sim.OppositionReport.Build: rakibin o maçtan önce oynanmış maçlarının özetlerinden; rakibin taktiğine bakılmaz). Raporu RAKİP ANALİZİNDEKİ SCOUT hazırlar (Scouting › Assignments):
    /// mesaj düştüğünde görevde scout yoksa (InboxMessage.OppositionReport false) rapor yerine tek satır yazı çizilir. Mesajın altındaki panel KISADIR — saha, dizilişler,
    /// öne çıkanlar ve sağ altta DETAILED REPORT düğmesi; grafikler düğmenin açtığı PENCEREDEDİR (OpenDetails: tek tam sayfa, kaydırma yok — üçer karo iki sıra; Esc / dışarı tık / CLOSE kapatır).
    /// Panel:
    ///   EXPECTED LINE-UP — küçük diziliş sahası (maç ekranının diziliş panelindeki kartlar ve yerleşim): rakibin en çok başladığı şekil, her yerde en çok ilk 11 başlayan oyuncu; boş yer gri kart.
    ///   FORMATIONS USED — şekil · süre payı · o şekille başlanan maç · o şekilde bulunan net pozisyon (en çok MaxShapes satır).
    ///   KEY PLAYERS — en golcü, en çok asist, en yüksek puan ortalaması (ad tıklanır).
    /// Pencere (üstte rapor başlığı ve renk açıklaması — rakip · kapsamın ortalaması · kendi kulübüm):
    ///   ATTACK / DEFENCE — iki RADAR (Painter2D): her sayı bir eksen, rakibin çokgeni (camgöbeği) kapsamın ortalamasının çokgeninin (turuncu) üstünde; eksende kapsamın en kötü kulübü içte, en iyisi
    ///     dışta ("azı iyi" sayılar ters çevrilir — şekil büyüdükçe takım iyidir). Eksenin yanında ad ve iki sayı (rakip · ortalama); ipucu sayının uzun adıdır. Altında özet cümleleri (sayısız).
    ///   DAĞILIMLAR — kapsamın bütün kulüpleri armalarıyla iki sayıya göre (gol beklentisi, hücum verimi, savunma verimi) ve kapsamın forvetleri nokta nokta (90 dakikada şut × gol): eksen sayıları,
    ///     ortalama çizgileri (çeyrekler), köşelerde çeyrek yazıları (iki eksende iyi yeşil, karışık sarı, kötü kırmızı — çizim alanının üst ve alt şeridinde; dikey eksen o kadar uzatılır, noktalar
    ///     yazıların üstüne çıkmaz), başlığın altında rakibin düştüğü çeyrek. Rakip camgöbeği halkalı, kendi kulübüm beyaz halkalı; arma kulübü, nokta oyuncuyu açar (pencere kapanır; ipucu yalnız addır).
    /// Sayılacak maç yoksa (sezonun ilk maçı) ya da rapor hazırlanmamışsa tek satır yazı. Kendi kulübümün oynamadığı maçta panel yoktur.
    /// </summary>
    public static class OppositionPanel
    {
        private const int MaxShapes = 4;   // yalnız arayüz: diziliş tablosunun satır sınırı
        // yalnız arayüz — DETAILED REPORT penceresi: bir sıradaki karo sayısı. Ölçüler tasarım alanına (2226 × 1252) göredir: pencere 2040 px (iç en 1982), karo 640 px, iki sıra ≈ 1065 px boy
        private const int GridCols = 3;
        // yalnız arayüz — radar: kutu (eni karonun eni — USS .opp-tile), yarıçap, kapsamın en kötü kulübünün merkeze uzaklığı (yarıçapın payı), eksen yazısının çokgene uzaklığı, halka sayısı
        private const float RadarW = 640f, RadarH = 360f, RadarR = 125f, RadarInner = 0.12f, RadarLabelGap = 16f;
        private const int RadarRings = 4;
        // yalnız arayüz — dağılım: çizim alanının yüksekliği, üstte ve altta çeyrek yazılarına ayrılan şerit, eksenin iki ucunda bırakılan pay (aralığın oranı), hedef eksen adımı sayısı,
        // arma boyları (öteki kulüpler · kendi kulübüm · rakip)
        private const float PlotH = 360f, QuadBand = 34f, BadgeSize = 20f, BadgeMine = 24f, BadgeFocus = 28f;
        private const double AxisPad = 0.10;
        private const int AxisSteps = 4;
        // yalnız arayüz — renkler: rakip (camgöbeği), kapsamın ortalaması (turuncu), kendi kulübüm (beyaz)
        private static readonly Color TeamCol = new Color(0.19f, 0.84f, 0.78f), AvgCol = new Color(0.94f, 0.58f, 0.20f), MineCol = new Color(1f, 1f, 1f, 0.9f);
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <param name="prepared">Mesaj raporu taşıyor mu (InboxMessage.OppositionReport — mesaj düştüğünde rakip analizinde scout vardı).</param>
        public static VisualElement Build(World w, Club mine, Match match, bool prepared)
        {
            if (w == null || mine == null || match == null || (match.HomeClubId != mine.Id && match.AwayClubId != mine.Id)) return null;
            var opp = w.GetClub(match.HomeClubId == mine.Id ? match.AwayClubId : match.HomeClubId); if (opp == null) return null;
            var rep = prepared ? OppositionReport.Build(w, opp, match) : null;

            var box = new VisualElement(); box.AddToClassList("opp-box");
            var head = new VisualElement(); head.AddToClassList("opp-head");
            var badge = ClubLogos.Badge(opp, 26); if (badge != null) { badge.style.marginRight = 8; badge.style.flexShrink = 0; head.Add(badge); }
            head.Add(Text("OPPOSITION REPORT", "opp-title"));
            head.Add(Text(rep != null && rep.HasData ? $"{opp.DisplayName}  ·  {rep.Scope}  ·  {rep.Matches} {(rep.Matches == 1 ? "match" : "matches")}" : opp.DisplayName, "opp-sub"));
            box.Add(head);
            if (rep == null) { box.Add(Text("No opposition scout was assigned for this match.", "opp-none")); return box; }
            if (!rep.HasData) { box.Add(Text("No matches to report on yet.", "opp-none")); return box; }

            var top = new VisualElement(); top.AddToClassList("opp-cols"); top.AddToClassList("top");   // sağ sütun sahanın boyuna uzar: DETAILED REPORT düğmesi sağ altta
            var left = new VisualElement(); left.AddToClassList("opp-col"); left.AddToClassList("opp-pitch-col");
            left.Add(Text(rep.Expected != null ? $"EXPECTED LINE-UP  ·  {rep.Expected.Name}" : "EXPECTED LINE-UP", "opp-cap"));
            left.Add(Pitch(w, rep));
            top.Add(left);

            var right = new VisualElement(); right.AddToClassList("opp-col");
            right.Add(Text("FORMATIONS USED", "opp-cap"));
            right.Add(Row(true, "FORMATION", "TIME", "STARTED", "CHANCES"));
            foreach (var s in rep.Shapes.Take(MaxShapes))
                right.Add(Row(false, s.Name, (s.Share * 100).ToString("0", Inv) + "%", s.Started.ToString(Inv), s.BigChances.ToString(Inv)));
            if (rep.Keys.Count > 0)
            {
                var cap = Text("KEY PLAYERS", "opp-cap"); cap.AddToClassList("next"); right.Add(cap);
                foreach (var k in rep.Keys)
                {
                    var p = w.GetPlayer(k.PlayerId); if (p == null) continue;
                    var row = new VisualElement(); row.AddToClassList("opp-row");
                    row.Add(Text(k.Label, "opp-cell", "dim"));
                    var name = Text(p.Name, "opp-cell", "link"); var pp = p; name.RegisterCallback<ClickEvent>(_ => UIShell.Instance.Open(new PlayerPage(pp))); PlayerMenu.AttachArea(name, pp); row.Add(name);
                    row.Add(Text(k.Value, "opp-num", "wide"));
                    right.Add(row);
                }
            }
            if (rep.Attack.Count >= 3 || rep.Defence.Count >= 3 || rep.Charts.Count > 0)
            {   // grafikler ayrı pencerede: düğme sağ sütunun dibinde (sahanın alt kenarı hizasında)
                var gap = new VisualElement(); gap.style.flexGrow = 1; right.Add(gap);
                var more = new Button(() => OpenDetails(w, mine, opp, rep)) { text = "DETAILED REPORT" }; more.AddToClassList("tool-btn"); more.AddToClassList("opp-more"); right.Add(more);
            }
            top.Add(right);
            box.Add(top);

            return box;
        }

        /// <summary>DETAILED REPORT penceresi (UIShell.ShowModal; .oppw-card): başlık satırı (amblem, OPPOSITION REPORT, rakip · kapsam · maç sayısı; sağda renk açıklaması), altında karolar
        /// GridCols'luk sıralarla — iki radar (en az üç eksen: çokgen), sonra dağılımlar —, en altta CLOSE. Ölçüler sabittir: tasarım alanında kaydırmasız sığar.</summary>
        private static void OpenDetails(World w, Club mine, Club opp, OppositionReport rep)
        {
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("oppw-card");
            var head = new VisualElement(); head.AddToClassList("opp-head");
            var badge = ClubLogos.Badge(opp, 26); if (badge != null) { badge.style.marginRight = 8; badge.style.flexShrink = 0; head.Add(badge); }
            head.Add(Text("OPPOSITION REPORT", "opp-title"));
            head.Add(Text($"{opp.DisplayName}  ·  {rep.Scope}  ·  {rep.Matches} {(rep.Matches == 1 ? "match" : "matches")}", "opp-sub"));
            head.Add(Legend((TeamCol, opp.DisplayName, false), (AvgCol, $"{rep.Scope} average", false), (MineCol, mine.DisplayName, true)));
            card.Add(head);

            var tiles = new List<VisualElement>();
            if (rep.Attack.Count >= 3) tiles.Add(Radar("ATTACK", rep.Attack, rep.AttackNotes));
            if (rep.Defence.Count >= 3) tiles.Add(Radar("DEFENCE", rep.Defence, rep.DefenceNotes));
            foreach (var ch in rep.Charts) tiles.Add(Scatter(w, opp, mine, ch));
            for (int i = 0; i < tiles.Count; i += GridCols)
            {
                var row = new VisualElement(); row.AddToClassList("opp-grid");
                for (int k = i; k < Math.Min(i + GridCols, tiles.Count); k++) { if (k > i) tiles[k].AddToClassList("next"); row.Add(tiles[k]); }
                card.Add(row);
            }

            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.justifyContent = Justify.FlexEnd;
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; close.style.paddingLeft = 18; close.style.paddingRight = 18; actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

        private static Label Text(string text, params string[] classes)
        {
            var l = new Label(text); foreach (var c in classes) l.AddToClassList(c);
            return l;
        }

        /// <summary>Tablo satırı: ilk hücre esner (ad), ötekiler sabit enli sayı hücreleri.</summary>
        private static VisualElement Row(bool header, string first, params string[] nums)
        {
            var row = new VisualElement(); row.AddToClassList("opp-row"); if (header) row.AddToClassList("head");
            row.Add(Text(first, "opp-cell"));
            foreach (var n in nums) row.Add(Text(n, "opp-num"));
            return row;
        }

        /// <summary>Renk açıklaması (pencerenin başlık satırının sağında): renkli nokta (ring ise içi boş halka — dağılımlardaki arma halkası) + ad.</summary>
        private static VisualElement Legend(params (Color col, string text, bool ring)[] items)
        {
            var row = new VisualElement(); row.AddToClassList("opp-legend");
            foreach (var (col, text, ring) in items)
            {
                var item = new VisualElement(); item.AddToClassList("opp-legend-item");
                var dot = new VisualElement(); dot.AddToClassList("opp-legend-dot");
                if (ring) { dot.AddToClassList("ring"); dot.style.borderTopColor = dot.style.borderBottomColor = dot.style.borderLeftColor = dot.style.borderRightColor = col; }
                else dot.style.backgroundColor = col;
                item.Add(dot); item.Add(Text(text, "opp-legend-text"));
                row.Add(item);
            }
            return row;
        }

        private static Color ToneColor(int tone) => tone > 0 ? Page.AttrHigh : tone < 0 ? Page.AttrLow : Page.AttrMid;

        // ---------- radar ----------
        /// <summary>Radar karosu: başlık, çokgenler (DrawRadar), her eksenin ucunda ad + rakibin sayısı (camgöbeği) + ortalama (turuncu), altında özet cümleleri (ilki genel yargı).</summary>
        private static VisualElement Radar(string title, List<OppositionReport.StatRow> rows, List<string> notes)
        {
            var tile = new VisualElement(); tile.AddToClassList("opp-tile");
            tile.Add(Text(title, "opp-cap"));
            int n = rows.Count;
            var team = rows.Select(r => (float)r.Scale(r.Value)).ToArray(); var avg = rows.Select(r => (float)r.Scale(r.Average)).ToArray();
            var box = new VisualElement(); box.AddToClassList("opp-radar"); box.style.width = RadarW; box.style.height = RadarH;
            box.generateVisualContent += ctx => DrawRadar(ctx, team, avg);
            float cx = RadarW / 2f, cy = RadarH / 2f;
            for (int i = 0; i < n; i++)
            {
                var r = rows[i];
                double ang = (-90 + i * 360.0 / n) * Math.PI / 180.0; float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang);
                bool mid = Math.Abs(c) < 0.2f;   // tam üstteki / alttaki eksen: yazı ortalı
                var lab = new VisualElement(); lab.AddToClassList("opp-ax"); lab.AddToClassList(mid ? "mid" : c > 0 ? "right" : "left");
                lab.style.position = UnityEngine.UIElements.Position.Absolute;
                lab.style.left = cx + (RadarR + RadarLabelGap) * c; lab.style.top = cy + (RadarR + RadarLabelGap) * s;
                // yazı çokgenden dışarı doğru durur: sağdaki sola yaslı, soldaki sağa yaslı; üstteki yukarı, alttaki aşağı
                lab.style.translate = new Translate(Length.Percent(mid ? -50 : c > 0 ? 0 : -100), Length.Percent(s < -0.8f ? -100 : s > 0.8f ? 0 : -50));
                lab.Add(Text(r.Short, "opp-ax-name"));
                var nums = new VisualElement(); nums.AddToClassList("opp-ax-nums");
                var tv = Text(r.Value.ToString(r.Format, Inv) + r.Suffix, "opp-ax-v"); tv.style.color = TeamCol; nums.Add(tv);
                var av = Text(r.Average.ToString(r.Format, Inv) + r.Suffix, "opp-ax-v", "avg"); av.style.color = AvgCol; nums.Add(av);
                lab.Add(nums);
                lab.tooltip = r.Label;
                box.Add(lab);
            }
            tile.Add(box);
            for (int i = 0; i < notes.Count; i++) { var l = Text(notes[i], "opp-note"); if (i == 0) l.AddToClassList("head"); tile.Add(l); }
            return tile;
        }

        /// <summary>Radar çizimi: halkalar ve eksenler, sonra ortalamanın ve rakibin çokgeni (dolgu + çizgi + köşe noktaları). Değerler 0…1 (0 = kapsamın en kötüsü, 1 = en iyisi).</summary>
        private static void DrawRadar(MeshGenerationContext ctx, float[] team, float[] avg)
        {
            var p = ctx.painter2D; int n = team.Length;
            var c = new Vector2(RadarW / 2f, RadarH / 2f);
            Vector2 Pt(int i, float r) { double ang = (-90 + i * 360.0 / n) * Math.PI / 180.0; return c + new Vector2((float)Math.Cos(ang), (float)Math.Sin(ang)) * r; }
            float Rad(float t) => RadarR * (RadarInner + (1f - RadarInner) * t);
            p.lineJoin = LineJoin.Miter; p.lineWidth = 1f;
            for (int k = RadarRings; k >= 1; k--)
            {
                float r = RadarR * k / RadarRings;
                p.fillColor = new Color(1f, 1f, 1f, 0.025f); p.strokeColor = new Color(1f, 1f, 1f, k == RadarRings ? 0.30f : 0.10f);
                p.BeginPath(); p.MoveTo(Pt(0, r)); for (int i = 1; i < n; i++) p.LineTo(Pt(i, r)); p.ClosePath(); p.Fill(); p.Stroke();
            }
            p.strokeColor = new Color(1f, 1f, 1f, 0.10f);
            for (int i = 0; i < n; i++) { p.BeginPath(); p.MoveTo(c); p.LineTo(Pt(i, RadarR)); p.Stroke(); }
            void Poly(float[] v, Color col)
            {
                p.fillColor = new Color(col.r, col.g, col.b, 0.20f); p.strokeColor = col; p.lineWidth = 2f; p.lineJoin = LineJoin.Round;
                p.BeginPath(); p.MoveTo(Pt(0, Rad(v[0]))); for (int i = 1; i < n; i++) p.LineTo(Pt(i, Rad(v[i]))); p.ClosePath(); p.Fill(); p.Stroke();
                p.fillColor = col;
                for (int i = 0; i < n; i++) { p.BeginPath(); p.Arc(Pt(i, Rad(v[i])), 3f, 0f, 360f); p.Fill(); }
            }
            Poly(avg, AvgCol); Poly(team, TeamCol);
        }

        // ---------- dağılım ----------
        /// <summary>Eksen aralığı: noktaların en küçüğü ve en büyüğü, iki uçta AxisPad kadar pay; adım 1 · 2 · 5'in onluk katı (yaklaşık AxisSteps aralık).</summary>
        private static (double lo, double hi, double step) Axis(double min, double max)
        {
            if (max - min < 1e-9) { double half = Math.Max(0.5, Math.Abs(max) * 0.1); min -= half; max += half; }
            double pad = (max - min) * AxisPad, lo = min - pad, hi = max + pad;
            double raw = (hi - lo) / AxisSteps, mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), f = raw / mag;
            return (lo, hi, (f < 1.5 ? 1 : f < 3.5 ? 2 : f < 7.5 ? 5 : 10) * mag);
        }
        private static List<double> Ticks(double lo, double hi, double step)
        {
            var list = new List<double>();
            for (double t = Math.Ceiling(lo / step - 1e-9) * step; t <= hi + 1e-9; t += step) list.Add(Math.Abs(t) < 1e-9 ? 0 : t);
            return list;
        }
        private static string TickText(double v, double step, string suffix) => v.ToString(step >= 1 ? "0" : step >= 0.1 ? "0.0" : "0.00", Inv) + suffix;

        /// <summary>Dağılım karosu (pencerede): başlık, rakibin çeyreği (tonunun renginde; forvetlerde odaktaki oyuncunun adıyla), dikey eksenin adı, çizim alanı (sol ve altta eksen sayıları), yatay eksenin adı.
        /// Noktalar çizim alanının çocuklarıdır (yüzdeyle konumlanır): kulüp grafiğinde arma, forvet grafiğinde nokta — önce ötekiler, sonra kendi kulübüm, en üstte rakip.</summary>
        private static VisualElement Scatter(World w, Club opp, Club mine, OppositionReport.Chart ch)
        {
            var tile = new VisualElement(); tile.AddToClassList("opp-tile");
            tile.Add(Text(ch.Title, "opp-cap"));
            string who = ch.Players && ch.Note.Length > 0 ? w.GetPlayer(ch.FocusPlayerId)?.Name : null;
            var note = Text(who != null ? $"{who}:  {ch.Note}" : ch.Note, "opp-quad-note"); note.style.color = ToneColor(ch.Tone); tile.Add(note);
            tile.Add(Text(ch.YLabel, "opp-axis-title"));

            var (x0, x1, xs) = Axis(ch.Dots.Min(d => d.X), ch.Dots.Max(d => d.X)); var (yl, yh, ys) = Axis(ch.Dots.Min(d => d.Y), ch.Dots.Max(d => d.Y));
            double ext = (yh - yl) * QuadBand / (PlotH - 2 * QuadBand), y0 = yl - ext, y1 = yh + ext;   // dikey eksen çeyrek yazılarının şeritleri kadar uzar: noktalar şeritlere çıkmaz
            float FX(double v) => (float)((v - x0) / (x1 - x0) * 100.0);
            float FY(double v) => (float)((1.0 - (v - y0) / (y1 - y0)) * 100.0);
            var xt = Ticks(x0, x1, xs); var yt = Ticks(yl, yh, ys);   // eksen sayıları yalnız noktaların aralığında (şeritlerde sayı yok)

            var row = new VisualElement(); row.AddToClassList("opp-plot-row");
            var yax = new VisualElement(); yax.AddToClassList("opp-yaxis"); yax.style.height = PlotH;
            foreach (var t in yt)
            {
                var l = Text(TickText(t, ys, ch.YSuffix), "opp-tick"); l.style.position = UnityEngine.UIElements.Position.Absolute;
                l.style.right = 6; l.style.top = Length.Percent(FY(t)); l.style.translate = new Translate(Length.Percent(0), Length.Percent(-50));
                yax.Add(l);
            }
            row.Add(yax);

            var plot = new VisualElement(); plot.AddToClassList("opp-plot"); plot.style.height = PlotH;
            var gx = xt.Select(FX).ToArray(); var gy = yt.Select(FY).ToArray(); float mx = FX(ch.XMid), my = FY(ch.YMid);
            plot.generateVisualContent += ctx => DrawPlot(ctx, gx, gy, mx, my);
            plot.Add(Quad(ch, false, true, "tl")); plot.Add(Quad(ch, true, true, "tr")); plot.Add(Quad(ch, false, false, "bl")); plot.Add(Quad(ch, true, false, "br"));
            int Layer(OppositionReport.Dot d) => d.ClubId == opp.Id ? 2 : d.ClubId == mine.Id ? 1 : 0;
            foreach (var d in ch.Dots.OrderBy(Layer))
            {
                int layer = Layer(d); VisualElement el;
                if (ch.Players)
                {
                    var pl = w.GetPlayer(d.PlayerId); if (pl == null) continue;
                    el = new VisualElement(); el.AddToClassList("opp-pdot"); if (layer == 2) el.AddToClassList("focus"); else if (layer == 1) el.AddToClassList("mine");
                    var pc = w.GetClub(d.ClubId); el.tooltip = pc != null ? $"{pl.Name}  ·  {pc.DisplayName}" : pl.Name;
                    var pp = pl; el.RegisterCallback<ClickEvent>(_ => { UIShell.Instance.CloseModal(); UIShell.Instance.Open(new PlayerPage(pp)); }); PlayerMenu.AttachArea(el, pp);
                    if (layer == 2) { var nm = Text(MatchPage.Short(pl.Name), "opp-pdot-name"); nm.pickingMode = PickingMode.Ignore; if (FX(d.X) > 70f) nm.AddToClassList("lt"); el.Add(nm); }   // rakibin forveti: adı yanında (sağ kenara yakınsa solunda)
                }
                else
                {
                    var club = w.GetClub(d.ClubId); if (club == null) continue;
                    el = new VisualElement(); el.AddToClassList("opp-cdot"); if (layer == 2) el.AddToClassList("focus"); else if (layer == 1) el.AddToClassList("mine");
                    var bd = ClubLogos.Badge(club, layer == 2 ? BadgeFocus : layer == 1 ? BadgeMine : BadgeSize); if (bd != null) el.Add(bd);
                    el.tooltip = club.DisplayName;
                    var cc = club; el.RegisterCallback<ClickEvent>(_ => { UIShell.Instance.CloseModal(); UIShell.Instance.OpenClub(cc); });
                }
                el.style.position = UnityEngine.UIElements.Position.Absolute;
                el.style.left = Length.Percent(FX(d.X)); el.style.top = Length.Percent(FY(d.Y));
                el.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                plot.Add(el);
            }
            row.Add(plot);
            tile.Add(row);

            var xax = new VisualElement(); xax.AddToClassList("opp-xaxis");
            foreach (var t in xt)
            {
                var l = Text(TickText(t, xs, ch.XSuffix), "opp-tick"); l.style.position = UnityEngine.UIElements.Position.Absolute;
                l.style.top = 3; l.style.left = Length.Percent(FX(t)); l.style.translate = new Translate(Length.Percent(-50), Length.Percent(0));
                xax.Add(l);
            }
            tile.Add(xax);
            tile.Add(Text(ch.XLabel, "opp-axis-title", "x"));
            return tile;
        }

        /// <summary>Çeyrek yazısı (çizim alanının köşesi): üstte dikey eksenin, altta yatay eksenin o yarıdaki yazısı; renk çeyreğin tonu.</summary>
        private static VisualElement Quad(OppositionReport.Chart ch, bool xHigh, bool yHigh, string corner)
        {
            var q = new VisualElement { pickingMode = PickingMode.Ignore }; q.AddToClassList("opp-quad"); q.AddToClassList(corner);
            var col = ToneColor(ch.ToneOf(xHigh, yHigh));
            foreach (var s in new[] { yHigh ? ch.YHigh : ch.YLow, xHigh ? ch.XHigh : ch.XLow }) { var l = Text(s, "opp-quad-text"); l.pickingMode = PickingMode.Ignore; l.style.color = col; q.Add(l); }
            return q;
        }

        /// <summary>Çizim alanı: eksen adımlarında silik ızgara, solda ve altta eksen çizgisi, noktaların ortalamasında çeyrek çizgileri. Konumlar yüzdedir (0 sol / üst).</summary>
        private static void DrawPlot(MeshGenerationContext ctx, float[] gx, float[] gy, float mx, float my)
        {
            var p = ctx.painter2D; var rc = ctx.visualElement.contentRect; float w = rc.width, h = rc.height; if (w < 8 || h < 8) return;
            void Line(float ax, float ay, float bx, float by) { p.BeginPath(); p.MoveTo(new Vector2(ax, ay)); p.LineTo(new Vector2(bx, by)); p.Stroke(); }
            p.lineWidth = 1f; p.strokeColor = new Color(1f, 1f, 1f, 0.06f);
            foreach (var x in gx) Line(x / 100f * w, 0, x / 100f * w, h);
            foreach (var y in gy) Line(0, y / 100f * h, w, y / 100f * h);
            p.strokeColor = new Color(1f, 1f, 1f, 0.28f); Line(0, 0, 0, h); Line(0, h, w, h);
            p.strokeColor = new Color(1f, 1f, 1f, 0.50f); Line(mx / 100f * w, 0, mx / 100f * w, h); Line(0, my / 100f * h, w, my / 100f * h);
        }

        /// <summary>Muhtemel 11'in sahası: maç ekranının diziliş panelindeki kartlar ve yerleşim (MatchPage.CardPositions / ColX / RowY) — kartta yer kodu ve kısaltılmış ad; oyuncusu bulunamayan yer gri.</summary>
        private static VisualElement Pitch(World w, OppositionReport rep)
        {
            var pitch = new VisualElement(); pitch.AddToClassList("mp-form-pitch"); pitch.AddToClassList("opp-pitch");
            foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            var xs = MatchPage.CardPositions(rep.Eleven.Select(e => e.Slot));
            foreach (var e in rep.Eleven)
            {
                var slot = Lineup.Slot(e.Slot); if (slot == null) continue;
                var p = e.PlayerId != 0 ? w.GetPlayer(e.PlayerId) : null;
                var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("mp-fcard"); card.AddToClassList(p != null ? SquadPage.SlotGroupClass(slot.Code) : "vacant");
                var head = new VisualElement(); head.AddToClassList("tac-card-head"); head.AddToClassList("mp-fcard-head");
                var code = new Label(slot.Code); code.AddToClassList("tac-card-code"); head.Add(code); card.Add(head);
                var name = new Label(p != null ? MatchPage.Short(p.Name) : "—"); name.AddToClassList("tac-card-name"); name.AddToClassList("mp-fcard-name"); card.Add(name);
                if (p != null) { card.tooltip = p.Name; var pp = p; card.RegisterCallback<ClickEvent>(_ => UIShell.Instance.Open(new PlayerPage(pp))); PlayerMenu.AttachArea(card, pp); }
                card.style.position = UnityEngine.UIElements.Position.Absolute;
                card.style.left = new Length(xs.TryGetValue(slot.Code, out var px) ? px : MatchPage.ColX[slot.Col], LengthUnit.Percent);
                card.style.top = new Length(MatchPage.RowY[slot.Row], LengthUnit.Percent);
                card.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                pitch.Add(card);
            }
            return pitch;
        }
    }
}
