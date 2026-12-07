using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// FİYAT ETİKETİ (FM'in transfer değeri etiketi): sol ucu sivri, sivri ucunda deliği olan gri etiket; ortasında tek değer ("€12.5M") ya da aralık ("€4M - €5.8M").
    /// Bütün VALUE gösterimleri bunu kullanır (listeler, oyuncu sayfası, karşılaştırma, draft tabloları). Draft boyunca ve kendi oyuncularımızda tek değer;
    /// draft kapandıktan sonra başkasının oyuncusunda aralık (Knowledge.ValueRange). Çizim Painter2D ile; renkler USS özel özelliklerinden (.price-tag: --tag-fill, --tag-line, --tag-hole).
    /// </summary>
    public sealed class PriceTag : VisualElement
    {
        private static readonly CustomStyleProperty<Color> FillProp = new CustomStyleProperty<Color>("--tag-fill");
        private static readonly CustomStyleProperty<Color> LineProp = new CustomStyleProperty<Color>("--tag-line");
        private static readonly CustomStyleProperty<Color> HoleProp = new CustomStyleProperty<Color>("--tag-hole");
        private Color _fill = new Color(0.25f, 0.27f, 0.31f), _line = new Color(0.44f, 0.455f, 0.49f), _hole = new Color(0.094f, 0.10f, 0.13f);   // USS yüklenmeden önceki varsayılan = .price-tag değerleri (dolgu puan rozetinin grisi)
        private readonly Label _text;

        public PriceTag()
        {
            AddToClassList("price-tag");
            _text = new Label { pickingMode = PickingMode.Ignore }; _text.AddToClassList("price-tag-text"); Add(_text);
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(e =>
            {
                if (e.customStyle.TryGetValue(FillProp, out var f)) _fill = f;
                if (e.customStyle.TryGetValue(LineProp, out var l)) _line = l;
                if (e.customStyle.TryGetValue(HoleProp, out var h)) _hole = h;
                MarkDirtyRepaint();
            });
        }

        /// <summary>Etiketteki metin: tek değer ya da "alt - üst".</summary>
        public static string Text(long low, long high) => low == high ? Money.Format(low) : $"{Money.Format(low)} - {Money.Format(high)}";

        public void Set(long low, long high) => _text.text = Text(low, high);
        public void Set((long low, long high) r) => Set(r.low, r.high);

        /// <summary>Oyuncunun değeri bu menajerin gözüyle (Knowledge.ValueRange).</summary>
        public void Set(World world, Club viewer, Player p) => Set(Knowledge.ValueRange(world, viewer, p));

        /// <summary>Yeni etiket: oyuncunun değeriyle.</summary>
        public static PriceTag For(World world, Club viewer, Player p) { var t = new PriceTag(); t.Set(world, viewer, p); return t; }

        /// <summary>Satır tablolarında (.auc-row) aralık sığdıran geniş VALUE sütunu: başlık hücresine ve her satırın hücresine eklenir (.auc-num.auc-val-wide — PlayerCols.ValueRangeColW).</summary>
        public const string WideClass = "auc-val-wide";

        /// <summary>Tabloda aralık görünen oyuncu var mı (Knowledge.ValueIsRange): varsa VALUE sütunu geniştir (draft'ta arayarak listeye eklenen oyuncunun değeri aralıktır).</summary>
        public static bool AnyRange(World world, Club viewer, IEnumerable<Player> players) => players != null && players.Any(p => p != null && Knowledge.ValueIsRange(world, viewer, p));

        /// <summary>Satır tablolarının (açık artırma, pazarlık listeleri: .auc-row) sabit genişlikli VALUE hücresi: .auc-num genişliği; wide (tabloda aralık var — AnyRange) → WideClass.
        /// Etiket hücreyi doldurur: aynı sütundaki etiketler eşit boydadır.</summary>
        public static VisualElement RowCell(World world, Club viewer, Player p, bool wide = false)
        {
            var c = new VisualElement(); c.AddToClassList("auc-num"); c.AddToClassList("price-cell"); if (wide) c.AddToClassList(WideClass); c.Add(For(world, viewer, p)); return c;
        }

        /// <summary>Satır tablosunun VALUE başlık hücresine geniş sütun sınıfını ekler (wide ise) ve hücreyi döndürür.</summary>
        public static VisualElement Wide(VisualElement headerCell, bool wide) { if (wide) headerCell.AddToClassList(WideClass); return headerCell; }

        private void Draw(MeshGenerationContext mgc)
        {
            var r = contentRect; float w = r.width, h = r.height;
            if (w < 8 || h < 8) return;
            float tip = h * 0.42f, rad = Math.Min(3f, h / 4), e = 0.5f;   // sivri ucun boyu, sağ köşelerin yuvarlaklığı, yarım piksel (çizgi keskin)
            var p = mgc.painter2D;
            p.fillColor = _fill; p.strokeColor = _line; p.lineWidth = 1f;
            p.BeginPath();
            p.MoveTo(new Vector2(tip, e));
            p.LineTo(new Vector2(w - rad - e, e));
            p.ArcTo(new Vector2(w - e, e), new Vector2(w - e, rad + e), rad);
            p.LineTo(new Vector2(w - e, h - rad - e));
            p.ArcTo(new Vector2(w - e, h - e), new Vector2(w - rad - e, h - e), rad);
            p.LineTo(new Vector2(tip, h - e));
            p.LineTo(new Vector2(e, h / 2));
            p.ClosePath();
            p.Fill(); p.Stroke();
            // Delik: sivri ucun hemen içinde
            p.fillColor = _hole; p.strokeColor = _line;
            p.BeginPath(); p.Arc(new Vector2(tip * 0.78f, h / 2), Math.Max(1.5f, h * 0.1f), 0f, 360f); p.ClosePath(); p.Fill(); p.Stroke();
        }
    }
}
