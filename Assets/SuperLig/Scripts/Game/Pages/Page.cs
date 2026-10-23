using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Sol menüdeki bir sayfa. Alt sekmeleri varsa Tabs döner (yoksa şerit gizlenir — Home/Inbox/Competitions/Scouting).
    /// Sayfalar dünyayı okur; değiştirmek için GameBootstrap.Send(komut) kullanır.
    /// </summary>
    public abstract class Page
    {
        public abstract string Id { get; }
        public abstract string Title { get; }
        public abstract string Icon { get; }
        public virtual IReadOnlyList<string> Tabs => null;

        protected GameBootstrap Boot => GameBootstrap.Instance;
        protected World World => Boot.World;
        protected GameSession Session => Boot.Session;
        protected Club MyClub => Boot.MyClub;
        /// <summary>Tarih biçimleri için (oyun dili İngilizce).</summary>
        protected static CultureInfo Ui => UIShell.UiCulture;

        /// <summary>Sekme için içerik üret (sekme yoksa tab = null).</summary>
        public abstract VisualElement Build(string tab);

        // --- Yardımcılar ---
        protected static VisualElement Panel(string title, out VisualElement body)
        {
            var p = new VisualElement(); p.AddToClassList("panel");
            if (title != null) { var t = new Label(title); t.AddToClassList("panel-title"); p.Add(t); }
            body = new VisualElement(); p.Add(body);
            return p;
        }

        protected static Label Muted(string text) { var l = new Label(text); l.AddToClassList("muted"); return l; }

        protected static VisualElement Placeholder(string text)
        {
            var v = new VisualElement(); v.AddToClassList("placeholder"); v.AddToClassList("page");
            v.Add(new Label(text));
            return v;
        }

        protected static string PosClass(Position p) => p.Group() switch
        {
            PositionGroup.Goalkeeper => "gk", PositionGroup.Defender => "def", PositionGroup.Midfielder => "mid", _ => "fwd"
        };

        /// <summary>Nitelik rengi sınıfı (kaba): 15+ yeşil, 10–14 sarı, altı kırmızı. Moral/durum metinleri için.</summary>
        protected static string AttrClass(int fm) => fm >= 15 ? "attr-hi" : fm >= 10 ? "attr-mid" : "attr-lo";

        /// <summary>
        /// Nitelik rengi — üç sabit sınıf (geçiş yok): 16–20 parlak yeşil, 10–15 sarı, 1–9 kırmızı.
        /// Sayı ve değer çubuğu bu renkle boyanır (çubuk %28 saydam).
        /// </summary>
        public static readonly UnityEngine.Color AttrHigh = new UnityEngine.Color(0.43f, 0.87f, 0.43f);   // #6EDE6E parlak yeşil
        public static readonly UnityEngine.Color AttrMid  = new UnityEngine.Color(0.992f, 0.839f, 0.451f);   // #FDD673 (karar 2026-09-21, Tulga'nın seçtiği ton; önce #EFF33B → #E7A31E → #E0C060 → #FBBB1A denendi)
        public static readonly UnityEngine.Color AttrLow  = new UnityEngine.Color(0.86f, 0.27f, 0.20f);   // #DC4533 kırmızıya yakın (sarıyla kontrast)
        protected static UnityEngine.Color AttrColor(int fm) => fm >= 16 ? AttrHigh : fm >= 10 ? AttrMid : AttrLow;

        /// <summary>
        /// 5 yıldız kutusu (yarım yıldız = yarım dolu kutu). CA sarı, PA mavi; PA'da belirsizlik: alt sınıra kadar mavi,
        /// alt–üst arası beyaz (bilinmeyen kısım). SetStars ile değer güncellenir.
        /// </summary>
        /// <summary>Yıldız şekli (Resources/Stars/star.png, beyaz; renk USS tint ile). Yoksa kare kutuya düşer.</summary>
        private static UnityEngine.Texture2D _starTex; private static bool _starTried;
        private static UnityEngine.Texture2D StarTex { get { if (!_starTried) { _starTried = true; _starTex = UnityEngine.Resources.Load<UnityEngine.Texture2D>("Stars/star"); } return _starTex; } }

        protected static VisualElement MakeStars(double value, bool potential, int size = 11, double high = -1)
        {
            var box = new VisualElement(); box.AddToClassList("stars");
            var tex = StarTex;
            if (tex != null) size = (int)System.Math.Round(size * 1.45);   // yıldız şekli kareden büyük, aralık dar (USS .star.shape)
            for (int k = 0; k < 5; k++)
            {
                var s = new VisualElement(); s.AddToClassList("star"); if (potential) s.AddToClassList("pa"); if (tex != null) s.AddToClassList("shape");
                s.style.width = size; s.style.height = size;
                if (tex != null) s.style.backgroundImage = new StyleBackground(tex);       // boş yıldız (gri tint, USS)
                var u = new VisualElement(); u.AddToClassList("star-unk"); s.Add(u);     // [0] belirsiz (beyaz)
                var f = new VisualElement(); f.AddToClassList("star-fill"); s.Add(f);    // [1] kesin (sarı/mavi)
                if (tex != null)
                {
                    // Katmanın içinde tam boy yıldız görseli; katman genişliği (%) kırpar → yarım yıldız
                    foreach (var layer in new[] { u, f })
                    {
                        var img = new VisualElement(); img.AddToClassList("star-img");
                        img.style.width = size; img.style.height = size; img.style.backgroundImage = new StyleBackground(tex);
                        layer.Add(img);
                    }
                }
                box.Add(s);
            }
            SetStars(box, value, high);
            return box;
        }

        /// <summary>value = kesin (alt) sınır; high ≥ value verilirse arası beyaz çizilir.</summary>
        protected static void SetStars(VisualElement box, double value, double high = -1)
        {
            if (high < value) high = value;
            for (int k = 0; k < 5; k++)
            {
                float lo = (float)System.Math.Max(0.0, System.Math.Min(1.0, value - k)) * 100f;
                float hi = (float)System.Math.Max(0.0, System.Math.Min(1.0, high - k)) * 100f;
                box[k][0].style.width = Length.Percent(hi);
                box[k][1].style.width = Length.Percent(lo);
            }
            box.tooltip = high > value ? $"{value:0.0} – {high:0.0} stars (uncertain)" : value.ToString("0.0") + " stars";
        }

        /// <summary>Oyuncu sayfasını açar (herhangi bir listeden tıklamayla).</summary>
        protected static void OpenPlayer(Player p) { if (p != null) UIShell.Instance.Open(new PlayerPage(p)); }

        // --- Widget yerleşimi (Home, Player…): FM tarzı başlıklı kutular, satırlar halinde ---
        /// <summary>Widget satırı; sondakinin sağ boşluğu sıfırlanır (USS'de :last-child yok).</summary>
        protected static VisualElement Row(params VisualElement[] items)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("wrow");
            foreach (var it in items) row.Add(it);
            if (items.Length > 0) items[items.Length - 1].style.marginRight = 0;
            return row;
        }

        /// <summary>Dikey yığın (bir sütunda iki widget). Alt öğeler arası boşluk wrow ile aynı.</summary>
        protected static VisualElement Stack(float grow, params VisualElement[] items)
        {
            var col = new VisualElement(); col.AddToClassList("wcol");
            if (grow > 0) { col.style.flexGrow = grow; col.style.flexBasis = 0; }
            foreach (var it in items) { it.style.marginRight = 0; col.Add(it); }
            if (items.Length > 0) items[items.Length - 1].style.marginBottom = 0;
            return col;
        }

        /// <summary>Başlıklı widget kutusu. grow ≤ 0 → sabit genişlik (çağıran ayarlar).</summary>
        protected static VisualElement Widget(string title, out VisualElement body, float grow)
        {
            var w = new VisualElement(); w.AddToClassList("widget");
            if (grow > 0) { w.style.flexGrow = grow; w.style.flexBasis = 0; }
            if (title != null)
            {
                var head = new VisualElement(); head.AddToClassList("widget-head");
                var icon = new VisualElement(); icon.AddToClassList("widget-icon"); head.Add(icon);
                var t = new Label(title); t.AddToClassList("widget-title"); head.Add(t);
                w.Add(head);
            }
            body = new VisualElement(); body.AddToClassList("widget-body"); w.Add(body);
            return w;
        }

        protected static Label Line(string text, string cls = null)
        {
            var l = new Label(text); l.AddToClassList("wline");
            if (cls != null) l.AddToClassList(cls);
            return l;
        }

        /// <summary>Veri gelene kadar yer tutucu widget: ilk satır kalın, boş satır = boşluk, gerisi soluk.</summary>
        // ---------- Görseller: bütçe çubuğu ve mevki kutuları ----------
        /// <summary>Transfer bütçesi çubuğu: bonservis (turuncu) + maaş (mavi) + kalan (yeşil); aşımda kırmızı. Altında üç rakam kutusu.</summary>
        protected static VisualElement BudgetBar(long fees, long wages, long budget)
        {
            var box = new VisualElement(); box.style.marginTop = 8;
            long used = fees + wages; bool over = used > budget; long scale = System.Math.Max(1, System.Math.Max(budget, used));
            var bar = new VisualElement(); bar.AddToClassList("budget-bar"); bar.style.marginTop = 0; bar.style.height = 14;
            VisualElement Seg(string cls, long v) { var sg = new VisualElement(); sg.AddToClassList("budget-seg"); sg.AddToClassList(cls); sg.style.width = Length.Percent(UnityEngine.Mathf.Max(0f, 100f * v / scale)); bar.Add(sg); return sg; }
            Seg("fees", fees); Seg("wages", wages);
            if (over) Seg("over", 0); else Seg("reserve", budget - used);
            if (over) { var ov = new VisualElement(); ov.AddToClassList("budget-seg"); ov.AddToClassList("over"); ov.style.width = Length.Percent(100f * (used - budget) / scale); bar.Add(ov); }
            box.Add(bar);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.marginTop = 6; row.style.justifyContent = Justify.SpaceBetween;
            row.Add(Stat("FEES", Money.Format(fees), "fees"));
            row.Add(Stat("WAGES P/A", Money.Format(wages), "wages"));
            row.Add(Stat(over ? "OVER BY" : "LEFT", Money.Format(System.Math.Abs(budget - used)), over ? "over" : "reserve"));
            row[row.childCount - 1].style.marginRight = 0;
            box.Add(row);
            var tot = Muted($"{Money.Format(used)} of {Money.Format(budget)} transfer budget"); tot.style.marginTop = 2; tot.style.unityTextAlign = UnityEngine.TextAnchor.MiddleRight; box.Add(tot);
            return box;
        }

        protected static VisualElement Stat(string title, string value, string cls)
        {
            var t = new VisualElement(); t.AddToClassList("stat-tile"); t.AddToClassList(cls);
            var v = new Label(value); v.AddToClassList("stat-value"); t.Add(v);
            var l = new Label(title); l.AddToClassList("stat-title"); t.Add(l);
            return t;
        }

        /// <summary>Mevki kutuları: GK / D / M / F — mevki renkleriyle (PKD rozetleriyle aynı), büyük sayı.</summary>
        protected static VisualElement PositionTiles(IEnumerable<Player> players)
        {
            var all = players.Where(p => p != null).ToList(); players = all;
            var row = new VisualElement(); row.AddToClassList("row"); row.style.marginTop = 10; row.style.justifyContent = Justify.SpaceBetween;
            foreach (var (label, grp, cls) in new[] { ("GK", PositionGroup.Goalkeeper, "gk"), ("DEF", PositionGroup.Defender, "def"), ("MID", PositionGroup.Midfielder, "mid"), ("FWD", PositionGroup.Forward, "fwd") })
            {
                var t = new VisualElement(); t.AddToClassList("pos-tile"); t.AddToClassList(cls);
                var list = players.ToList();
                var n = new Label(list.Count(p => p.Position.Group() == grp).ToString()); n.AddToClassList("pos-tile-num"); t.Add(n);
                var l = new Label(label); l.AddToClassList("pos-tile-label"); t.Add(l);
                row.Add(t);
            }
            row[row.childCount - 1].style.marginRight = 0;
            return row;
        }


        /// <summary>Mevki kapsama planı (SquadCoverage): 14 rol dairesi — üstte o rolü oynayabilen (competent+) sayısı, dairede rol kodu, altında o yerdeki yıldız ortalaması
        /// (yarım yıldıza yuvarlı). Daire rengi o yerdeki yıldız ortalamasına göre (gri kimse yok · kırmızı &lt; 2½ · turuncu 2½ · sarı 3 · yeşil 3½ · koyu yeşil 4+); sağ üstteki rozetin RAKAMI derinliğe göre
        /// (kırmızı 1 · sarı 2 · yeşil 3+, soluk 0). İpucu: ortalama, kademe dağılımı ve ilk adlar (yıldızlarıyla).</summary>
        protected static VisualElement CoveragePlan(IEnumerable<Player> players, float height = 330, World world = null, Club viewer = null)
        {
            var entries = SuperLig.Core.Rating.SquadCoverage.Compute(players, world, viewer);   // world + viewer verilirse tanınmayan oyuncuların yıldızı aralık (beyaz kısım)
            var pitch = new VisualElement { pickingMode = PickingMode.Ignore }; pitch.AddToClassList("cov-pitch"); pitch.style.height = height;
            foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            float[] rowY = { 9f, 25.5f, 42f, 58.5f, 75f, 91f }; float[] colX = { 18f, 50f, 82f };
            foreach (var e in entries)
            {
                var cell = new VisualElement(); cell.AddToClassList("cov-cell");
                cell.style.position = UnityEngine.UIElements.Position.Absolute;
                cell.style.left = new Length(colX[e.Role.Col], LengthUnit.Percent); cell.style.top = new Length(rowY[e.Role.Row], LengthUnit.Percent);
                cell.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                // Daire + sağ üst köşesinde sayı rozeti (sayı dairenin üstünde ayrı satırken 320 px'lik planda alttaki sıranın yıldızlarıyla çakışıyordu)
                var wrap = new VisualElement { pickingMode = PickingMode.Ignore }; wrap.AddToClassList("cov-dotwrap");
                double avg = e.StarsHalf;   // daire rengi: yıldız ortalaması (tanınmayanlarda alt sınır)
                var dot = new Label(e.Role.Code); dot.AddToClassList("cov-dot"); dot.AddToClassList(e.Count == 0 ? "none" : avg >= 4.0 ? "s5" : avg >= 3.5 ? "s4" : avg >= 3.0 ? "s3" : avg >= 2.5 ? "s2" : "s1"); wrap.Add(dot);
                var n = new Label(e.Count.ToString()); n.AddToClassList("cov-count"); n.AddToClassList(e.Count == 0 ? "none" : e.Count == 1 ? "lo" : e.Count == 2 ? "mid" : "hi"); wrap.Add(n);   // rozetin rakamı: derinlik
                cell.Add(wrap);
                if (e.Count == 0) { var none = new Label("—"); none.AddToClassList("cov-pct"); cell.Add(none); }
                else { var st = MakeStars(e.StarsHalf, false, 9, e.Uncertain ? e.StarsHighHalf : -1); st.AddToClassList("cov-stars"); cell.Add(st); }
                string Rng(double lo, double hi) => hi > lo + 1e-9 ? $"{lo:0.#}–{hi:0.#}★" : $"{lo:0.#}★";
                string names = string.Join(", ", e.Players.Take(6).Select(x => $"{x.player.Name} {Rng(x.stars, x.starsHigh)} ({(x.rating >= 20 ? "N" : x.rating >= 15 ? "A" : "C")})")) + (e.Players.Count > 6 ? $" +{e.Players.Count - 6}" : "");
                cell.tooltip = $"{e.Role.Title}: {e.Count} can play here" + (e.Count > 0 ? $" — average {Rng(e.Stars, e.StarsHigh)} at this position ({e.Natural} natural, {e.Accomplished} accomplished, {e.Competent} competent)\n{names}" : "") + "\nStars = each player's rating at this position (weights of the position minus familiarity penalty), averaged; white part = players you do not know in full";
                pitch.Add(cell);
            }
            return pitch;
        }

        /// <summary>Para kutusu metni: "540K", "3.1M", "1.2B" (€ işareti yok).</summary>
        protected static string MoneyText(long v) => Money.Format(v).TrimStart('€');

        /// <summary>Para kutusu okuma: "540K" → 540.000, "3.1M"/"3,1M" → 3.100.000, "€2B" → 2 milyar; ek yoksa MİLYON sayılır ("3.1" → 3,1M). Geçersiz → 0.</summary>
        protected static long ParseMoney(string text) => ParseMoney(text, false);

        /// <summary>Maaş kutusu: ek yoksa 100 ve üstü BİN sayılır ("300" → 300K, "540" → 540K), altı milyon ("1.2" → 1,2M) — "300" yazıp €300M teklif etmesin.</summary>
        protected static long ParseWage(string text) => ParseMoney(text, true);

        private static long ParseMoney(string text, bool wage)
        {
            var t = (text ?? "").Trim().Replace("€", "").Replace(" ", "").Replace(',', '.').ToUpperInvariant();
            if (t.Length == 0) return 0;
            double mult = 0;
            if (t.EndsWith("K")) { mult = 1e3; t = t.Substring(0, t.Length - 1); }
            else if (t.EndsWith("M")) { mult = 1e6; t = t.Substring(0, t.Length - 1); }
            else if (t.EndsWith("B")) { mult = 1e9; t = t.Substring(0, t.Length - 1); }
            if (!double.TryParse(t, System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || d < 0) return 0;
            if (mult == 0) mult = wage && d >= 100 ? 1e3 : 1e6;
            return (long)System.Math.Round(d * mult / 10_000) * 10_000;
        }

        protected static VisualElement PlaceholderWidget(string title, params string[] lines)
        {
            var w = Widget(title, out var body, 1f);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) { var sp = new VisualElement(); sp.style.height = 6; body.Add(sp); continue; }
                body.Add(Line(lines[i], i == 0 ? "hdr-strong" : "muted"));
            }
            return w;
        }
    }

    /// <summary>Henüz tasarlanmamış sayfalar için: sekmeleri doğru, içerik boş.</summary>
    public sealed class PlaceholderPage : Page
    {
        private readonly string _id, _title, _icon; private readonly string[] _tabs;
        public PlaceholderPage(string id, string title, string icon, params string[] tabs) { _id = id; _title = title; _icon = icon; _tabs = tabs.Length == 0 ? null : tabs; }
        public override string Id => _id;
        public override string Title => _title;
        public override string Icon => _icon;
        public override IReadOnlyList<string> Tabs => _tabs;
        public override VisualElement Build(string tab) => Placeholder($"{_title}{(tab != null ? " › " + tab : "")} — not designed yet");
    }
}
