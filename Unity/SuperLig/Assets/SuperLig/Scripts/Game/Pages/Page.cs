using System.Collections.Generic;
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
        /// Nitelik rengi (FM gibi, karar 2026-09-12): 1–9 kırmızı (koyudan parlağa), 10–15 turuncudan sarıya,
        /// 16–20 gittikçe parlayan yeşil. Sayı ve değer çubuğu bu renkle boyanır.
        /// </summary>
        protected static UnityEngine.Color AttrColor(int fm)
        {
            static UnityEngine.Color Mix(UnityEngine.Color a, UnityEngine.Color b, float t) => UnityEngine.Color.Lerp(a, b, UnityEngine.Mathf.Clamp01(t));
            if (fm >= 16) return Mix(new UnityEngine.Color(0.36f, 0.68f, 0.36f), new UnityEngine.Color(0.55f, 1.00f, 0.50f), (fm - 16) / 4f);   // 16 → 20
            if (fm >= 10) return Mix(new UnityEngine.Color(1.00f, 0.55f, 0.20f), new UnityEngine.Color(0.98f, 0.90f, 0.35f), (fm - 10) / 5f);   // 10 → 15
            return Mix(new UnityEngine.Color(0.60f, 0.15f, 0.15f), new UnityEngine.Color(1.00f, 0.33f, 0.33f), (fm - 1) / 8f);                    // 1 → 9
        }

        /// <summary>5 yıldız kutusu (yarım yıldız = yarım dolu kutu). CA sarı, PA mavi. SetStars ile değer güncellenir.</summary>
        protected static VisualElement MakeStars(double value, bool potential, int size = 11)
        {
            var box = new VisualElement(); box.AddToClassList("stars");
            for (int k = 0; k < 5; k++)
            {
                var s = new VisualElement(); s.AddToClassList("star"); if (potential) s.AddToClassList("pa");
                s.style.width = size; s.style.height = size;
                var f = new VisualElement(); f.AddToClassList("star-fill"); s.Add(f);
                box.Add(s);
            }
            SetStars(box, value);
            return box;
        }

        protected static void SetStars(VisualElement box, double value)
        {
            for (int k = 0; k < 5; k++)
            {
                float pct = (float)System.Math.Max(0.0, System.Math.Min(1.0, value - k)) * 100f;
                box[k][0].style.width = Length.Percent(pct);
            }
            box.tooltip = value.ToString("0.0") + " stars";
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
