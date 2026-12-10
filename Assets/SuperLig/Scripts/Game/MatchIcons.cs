using SuperLig.Core.Sim.Matches;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// Maç ekranı kart işaretleri (Painter2D ile çizilir — yazı tipinde ⚽ gibi semboller yoktu, kartta boş kutu / hiçbir şey görünüyordu):
    /// gol = beyaz top (siyah orta beşgen, beş dikiş), asist = krampon (yandan görünüş, açık gövde, koyu kontur, üç çivi), oyuna giren = yeşil yukarı + kırmızı aşağı ok.
    /// İkisi de kare kutuya çizilir; boyut çağırandan.
    /// </summary>
    public static class MatchIcons
    {
        private static readonly Color Dark = new Color(0.08f, 0.09f, 0.11f);
        private static readonly Color BallWhite = new Color(0.97f, 0.97f, 0.97f);
        private static readonly Color BootBody = new Color(0.98f, 0.80f, 0.25f);   // altın sarısı krampon: topla karışmaz, koyu kartta okunur
        private static readonly Color SubIn = new Color(0.30f, 0.82f, 0.36f), SubOut = new Color(0.92f, 0.30f, 0.28f);   // oyuna giriş (yeşil, yukarı) / çıkış (kırmızı, aşağı)

        /// <summary>Gol işareti: top.</summary>
        public static VisualElement Ball(float size)
        {
            var el = Box(size, "Goal");
            el.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var r = ctx.visualElement.contentRect;
                float s = Mathf.Min(r.width, r.height); if (s <= 2) return;
                var c = new Vector2(r.width / 2f, r.height / 2f); float R = s / 2f - 0.7f;
                p.fillColor = BallWhite; p.BeginPath(); p.Arc(c, R, 0f, 360f); p.Fill();
                // orta beşgen ve kenara uzanan beş dikiş
                var v = new Vector2[5];
                for (int k = 0; k < 5; k++) { float a = (-90f + 72f * k) * Mathf.Deg2Rad; v[k] = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (R * 0.42f); }
                p.fillColor = Dark; p.BeginPath(); p.MoveTo(v[0]); for (int k = 1; k < 5; k++) p.LineTo(v[k]); p.ClosePath(); p.Fill();
                p.strokeColor = Dark; p.lineWidth = Mathf.Max(0.8f, s * 0.07f);
                for (int k = 0; k < 5; k++) { float a = (-90f + 72f * k) * Mathf.Deg2Rad; p.BeginPath(); p.MoveTo(v[k]); p.LineTo(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (R * 0.95f)); p.Stroke(); }
                p.lineWidth = Mathf.Max(0.8f, s * 0.08f); p.BeginPath(); p.Arc(c, R, 0f, 360f); p.Stroke();
            };
            return el;
        }

        /// <summary>Asist işareti: krampon (burun sağda).</summary>
        public static VisualElement Boot(float size)
        {
            var el = Box(size, "Assist");
            el.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var r = ctx.visualElement.contentRect;
                float w = r.width, h = r.height; if (w <= 2 || h <= 2) return;
                Vector2 P(float x, float y) => new Vector2(x * w, y * h);
                // gövde: topuk sol üstte (bilek ağzı), bağcık eğimi, burun sağ altta, düz taban
                p.BeginPath();
                p.MoveTo(P(0.10f, 0.14f));                                   // topuk üstü
                p.LineTo(P(0.40f, 0.14f));                                   // bilek ağzı
                p.LineTo(P(0.56f, 0.44f));                                   // bağcık eğimi
                p.BezierCurveTo(P(0.74f, 0.48f), P(0.96f, 0.54f), P(0.98f, 0.70f));   // burun üstü
                p.LineTo(P(0.96f, 0.80f));                                   // burun ucu
                p.LineTo(P(0.06f, 0.80f));                                   // taban
                p.BezierCurveTo(P(0.01f, 0.66f), P(0.02f, 0.30f), P(0.10f, 0.14f));   // topuk
                p.ClosePath();
                p.fillColor = BootBody; p.Fill();
                p.strokeColor = Dark; p.lineWidth = Mathf.Max(0.8f, h * 0.07f); p.lineJoin = LineJoin.Round; p.Stroke();
                // çiviler
                p.fillColor = Dark;
                foreach (float x in new[] { 0.16f, 0.48f, 0.80f }) { p.BeginPath(); p.MoveTo(P(x - 0.05f, 0.80f)); p.LineTo(P(x + 0.05f, 0.80f)); p.LineTo(P(x + 0.035f, 0.96f)); p.LineTo(P(x - 0.035f, 0.96f)); p.ClosePath(); p.Fill(); }
            };
            return el;
        }

        /// <summary>Ruh hali yüzü (kartın sol altı; FM'deki gibi): durum −3 … +3 (Shouts.MoodLabel) — renkli daire (kırmızı → sarı → yeşil), iki göz ve ağız (gülen / düz / somurtuk; Fired up'ta açık ağız); kaş çizilmez (FM'deki gibi);
        /// 4 Angry: koyu kırmızı, kısık gözler, sıkılmış ağız; 5 Distracted: mavi-gri, gözbebekleri yana kaymış beyaz gözler, küçük düz ağız. İpucu durumun adı ve açıklaması.</summary>
        public static VisualElement Face(int state, float size)
        {
            var el = Box(size, $"{Shouts.MoodLabel(state)} — {Shouts.MoodHint(state)}"); el.style.marginLeft = 0;
            el.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var r = ctx.visualElement.contentRect;
                float s = Mathf.Min(r.width, r.height); if (s <= 2) return;
                var c = new Vector2(r.width / 2f, r.height / 2f); float R = s / 2f - 0.6f;
                p.fillColor = state switch { 5 => new Color(0.56f, 0.64f, 0.72f), 4 => new Color(0.80f, 0.16f, 0.18f), 3 => new Color(0.15f, 0.77f, 0.42f), 2 => new Color(0.44f, 0.83f, 0.44f), 1 => new Color(0.66f, 0.85f, 0.43f), 0 => new Color(0.95f, 0.82f, 0.42f), -1 => new Color(0.95f, 0.70f, 0.29f), -2 => new Color(0.93f, 0.49f, 0.23f), _ => new Color(0.88f, 0.28f, 0.30f) };
                p.BeginPath(); p.Arc(c, R, 0f, 360f); p.Fill();
                p.strokeColor = Dark; p.lineWidth = Mathf.Max(0.8f, s * 0.08f); p.lineCap = LineCap.Round;
                p.BeginPath(); p.Arc(c, R, 0f, 360f); p.Stroke();
                float ex = s * 0.19f, ey = c.y - s * 0.10f, er = Mathf.Max(0.7f, s * 0.065f);
                if (state == 5)
                {   // dalgın: beyaz gözler, gözbebekleri yana kaymış, küçük düz ağız
                    p.fillColor = new Color(0.97f, 0.97f, 0.97f); p.BeginPath(); p.Arc(new Vector2(c.x - ex, ey), er * 1.9f, 0f, 360f); p.Fill(); p.BeginPath(); p.Arc(new Vector2(c.x + ex, ey), er * 1.9f, 0f, 360f); p.Fill();
                    p.fillColor = Dark; p.BeginPath(); p.Arc(new Vector2(c.x - ex + er * 1.1f, ey - er * 0.4f), er, 0f, 360f); p.Fill(); p.BeginPath(); p.Arc(new Vector2(c.x + ex + er * 1.1f, ey - er * 0.4f), er, 0f, 360f); p.Fill();
                    p.BeginPath(); p.MoveTo(new Vector2(c.x - s * 0.14f, c.y + s * 0.24f)); p.LineTo(new Vector2(c.x + s * 0.10f, c.y + s * 0.24f)); p.Stroke();
                    return;
                }
                if (state == 4)
                {   // öfkeli: kısık gözler (çizgi), sıkılmış düz ağız
                    p.lineWidth = Mathf.Max(0.9f, s * 0.10f);
                    p.BeginPath(); p.MoveTo(new Vector2(c.x - ex - er * 1.3f, ey)); p.LineTo(new Vector2(c.x - ex + er * 1.3f, ey)); p.MoveTo(new Vector2(c.x + ex - er * 1.3f, ey)); p.LineTo(new Vector2(c.x + ex + er * 1.3f, ey)); p.Stroke();
                    p.BeginPath(); p.MoveTo(new Vector2(c.x - s * 0.26f, c.y + s * 0.24f)); p.LineTo(new Vector2(c.x + s * 0.26f, c.y + s * 0.24f)); p.Stroke();
                    return;
                }
                // gözler
                p.fillColor = Dark;
                p.BeginPath(); p.Arc(new Vector2(c.x - ex, ey), er, 0f, 360f); p.Fill();
                p.BeginPath(); p.Arc(new Vector2(c.x + ex, ey), er, 0f, 360f); p.Fill();
                // ağız
                float mr = s * 0.30f;
                if (state == 3) { p.BeginPath(); p.Arc(new Vector2(c.x, c.y + s * 0.04f), mr, 15f, 165f); p.ClosePath(); p.Fill(); }   // açık ağız (gülen)
                else if (state == 2) { p.BeginPath(); p.Arc(new Vector2(c.x, c.y + s * 0.02f), mr, 20f, 160f); p.Stroke(); }
                else if (state == 1) { p.BeginPath(); p.Arc(new Vector2(c.x, c.y - s * 0.10f), mr * 1.4f, 50f, 130f); p.Stroke(); }   // hafif gülümseme
                else if (state == 0) { p.BeginPath(); p.MoveTo(new Vector2(c.x - s * 0.24f, c.y + s * 0.22f)); p.LineTo(new Vector2(c.x + s * 0.24f, c.y + s * 0.22f)); p.Stroke(); }
                else if (state == -1) { float my = c.y + s * 0.22f; p.BeginPath(); p.MoveTo(new Vector2(c.x - s * 0.24f, my)); p.BezierCurveTo(new Vector2(c.x - s * 0.10f, my - s * 0.10f), new Vector2(c.x + s * 0.10f, my + s * 0.10f), new Vector2(c.x + s * 0.24f, my)); p.Stroke(); }   // dalgalı (gergin)
                else if (state == -2) { p.BeginPath(); p.Arc(new Vector2(c.x, c.y + s * 0.42f), mr, 215f, 325f); p.Stroke(); }
                else { p.BeginPath(); p.Arc(new Vector2(c.x, c.y + s * 0.50f), mr * 1.1f, 222f, 318f); p.Stroke(); }   // derin somurtuk
            };
            return el;
        }

        /// <summary>Oyuncu değişikliği işareti (oyuna sonradan giren oyuncunun kartında): yan yana iki ok — solda yeşil yukarı (giriş), sağda kırmızı aşağı (çıkış); koyu kontur (yeşil sahada da okunur).</summary>
        public static VisualElement SubArrows(float size)
        {
            var el = Box(size, "Substitute");
            el.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var r = ctx.visualElement.contentRect;
                float w = r.width, h = r.height; if (w <= 2 || h <= 2) return;
                void Arrow(float cx, bool up, Color col)
                {
                    float hw = w * 0.22f, sw = w * 0.085f, top = h * 0.06f, bot = h * 0.94f, neck = up ? h * 0.50f : h * 0.50f;
                    float tip = up ? top : bot, tail = up ? bot : top;
                    p.BeginPath();
                    p.MoveTo(new Vector2(cx, tip)); p.LineTo(new Vector2(cx + hw, neck)); p.LineTo(new Vector2(cx + sw, neck)); p.LineTo(new Vector2(cx + sw, tail));
                    p.LineTo(new Vector2(cx - sw, tail)); p.LineTo(new Vector2(cx - sw, neck)); p.LineTo(new Vector2(cx - hw, neck)); p.ClosePath();
                    p.fillColor = col; p.Fill();
                    p.strokeColor = Dark; p.lineWidth = Mathf.Max(0.6f, w * 0.05f); p.lineJoin = LineJoin.Round; p.Stroke();
                }
                Arrow(w * 0.27f, true, SubIn); Arrow(w * 0.73f, false, SubOut);
            };
            return el;
        }

        private static VisualElement Box(float size, string tip)
        {
            var el = new VisualElement { pickingMode = PickingMode.Ignore, tooltip = tip };
            el.style.width = size; el.style.height = size; el.style.flexShrink = 0; el.style.marginLeft = 1;
            return el;
        }
    }
}
