using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Kale ağları (maç ekranı; yalnız görüntü): iki kalenin üst filesi ve top ağa çarpınca dalgalanan arka / yan ağlar. Sahanın tamamını kaplayan saydam bir katmandır (oyuncuların ve topun altında).
    /// Kale çerçevesi saha görselinde çizilidir; yeri görselin yüzdesiyle verilir (MatchPage.PitchArt.Goals: çerçeve çizgilerinin ortası). KARAR: ağ çerçeveden hiç ayrılmaz —
    /// üst file dört kenarında (kale çizgisi, arka demir, iki yan demir) bağlıdır, yalnız içi oynar; arka ve yan ağlar yukarıdan bakınca demirin altında kalır (görünmez), top çarpınca demire bağlı
    /// kalarak dışa kabarır, geri salınır ve söner: arka ağa çarpan topta arka ağ, yan ağa çarpan topta o yandaki ağ. Üst file aynı anda hafifçe o yana çekilir.
    /// </summary>
    internal sealed class GoalNets : VisualElement
    {
        private readonly float _lineL, _backL, _lineR, _backR, _top, _bot;   // görselin yüzdesi: sol kale çizgisi / arka demir · sağ kale çizgisi / arka demir · üst ve alt yan demir (çizgilerin ortası)
        private const float Cell = 3.2f;       // file gözü (ekran pikseli)
        private const float Life = 2.8f;       // dalgalanmanın süresi (sn)
        private const float Fade = 0.75f;      // sönme zaman sabiti (sn)
        private const float Beat = 1.8f;       // salınım (devir / sn)
        private const float RoofPull = 0.15f;  // üst filenin en büyük kayması (kale derinliğinin katı)
        private const float BackBulge = 0.25f, SideBulge = 0.42f;   // arka / yan ağın en büyük kabarması (kale derinliğinin katı; sert şutta tamamı) — arkada görselin kenarına kadar yer dardır
        private const float SwingIn = 0.45f;   // içe salınımın payı (dışa kabarmaya göre)
        private struct Wave { public float T0, X, Y, Amp; public int Goal, OutY; public bool Side; }
        private readonly List<Wave> _waves = new List<Wave>();
        private IVisualElementScheduledItem _tick;
        private static readonly Color NetColor = new Color(1f, 1f, 1f, 0.42f), CurtainColor = new Color(1f, 1f, 1f, 0.60f);
        private static readonly float[] Levels = { 0.45f, 0.8f, 1f };   // arka / yan ağın yatay telleri: yüksekliğe göre kabarma payı (demirde ve yerde 0, ortada 1)

        public GoalNets(float lineL, float backL, float lineR, float backR, float top, float bot)
        {
            _lineL = lineL; _backL = backL; _lineR = lineR; _backR = backR; _top = top; _bot = bot;
            pickingMode = PickingMode.Ignore;
            style.position = UnityEngine.UIElements.Position.Absolute; style.left = 0; style.top = 0; style.right = 0; style.bottom = 0;
            generateVisualContent += Draw;
        }

        /// <summary>Top ağa çarptı: xPct / yPct çarpma yeri (görselin yüzdesi), side = yan ağ (değilse arka ağ), power 0–1 (topun hızı).</summary>
        public void Hit(float xPct, float yPct, bool side, float power)
        {
            _waves.Add(new Wave { T0 = Time.realtimeSinceStartup, X = xPct, Y = yPct, Amp = 0.55f + 0.45f * Mathf.Clamp01(power), Goal = xPct < 50f ? 0 : 1, OutY = yPct < (_top + _bot) * 0.5f ? -1 : 1, Side = side });
            if (_waves.Count > 4) _waves.RemoveAt(0);
            if (_tick == null) _tick = schedule.Execute(Step).Every(16); else _tick.Resume();
            MarkDirtyRepaint();
        }

        private void Step()
        {
            float now = Time.realtimeSinceStartup;
            for (int i = _waves.Count - 1; i >= 0; i--) if (now - _waves[i].T0 > Life) _waves.RemoveAt(i);
            if (_waves.Count == 0 && _tick != null) _tick.Pause();
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            var rc = contentRect; if (rc.width < 10f || rc.height < 10f) return;
            var p = ctx.painter2D; p.lineWidth = 1f; p.lineJoin = LineJoin.Round;
            float now = Time.realtimeSinceStartup;
            for (int goal = 0; goal < 2; goal++)
            {
                float line = rc.width * (goal == 0 ? _lineL : _lineR) / 100f, back = rc.width * (goal == 0 ? _backL : _backR) / 100f, y0 = rc.height * _top / 100f, y1 = rc.height * _bot / 100f;
                float w = Mathf.Abs(back - line), h = y1 - y0; if (w < 3f || h < 6f) continue;
                p.strokeColor = NetColor; DrawRoof(p, rc, goal, line, back, y0, h, w, now);
                p.strokeColor = CurtainColor;
                for (int k = 0; k < _waves.Count; k++) if (_waves[k].Goal == goal) DrawCurtain(p, rc, _waves[k], line, back, y0, y1, w, now);
            }
        }

        /// <summary>Üst file: iç teller (kenar telleri çerçevenin kendisidir). u kale çizgisinden arka demire, v üst yan demirden alt yan demire 0–1.</summary>
        private void DrawRoof(Painter2D p, Rect rc, int goal, float line, float back, float y0, float h, float w, float now)
        {
            int nx = Mathf.Max(2, Mathf.RoundToInt(w / Cell)), ny = Mathf.Max(4, Mathf.RoundToInt(h / Cell));
            for (int j = 1; j < ny; j++)
            {   // kale çizgisine dik teller
                p.BeginPath();
                for (int i = 0; i <= nx; i++) { var v = Roof((float)i / nx, (float)j / ny, goal, line, back, y0, h, w, rc, now); if (i == 0) p.MoveTo(v); else p.LineTo(v); }
                p.Stroke();
            }
            for (int i = 1; i < nx; i++)
            {   // kale çizgisine koşut teller
                p.BeginPath();
                for (int j = 0; j <= ny; j++) { var v = Roof((float)i / nx, (float)j / ny, goal, line, back, y0, h, w, rc, now); if (j == 0) p.MoveTo(v); else p.LineTo(v); }
                p.Stroke();
            }
        }

        /// <summary>Üst file düğümünün yeri: dört kenarda bağlı (kayma 0), ortaya doğru serbest; çarpma yerinden uzaklaştıkça ve zamanla söner.</summary>
        private Vector2 Roof(float u, float v, int goal, float line, float back, float y0, float h, float w, Rect rc, float now)
        {
            float x = line + (back - line) * u, y = y0 + h * v;
            if (_waves.Count == 0) return new Vector2(x, y);
            float pin = Ease(u / 0.35f) * Ease((1f - u) / 0.35f) * Ease(v / 0.12f) * Ease((1f - v) / 0.12f);
            if (pin <= 0f) return new Vector2(x, y);
            float sigma = 0.36f * h, dx = 0f, dy = 0f;
            for (int k = 0; k < _waves.Count; k++)
            {
                var wv = _waves[k]; if (wv.Goal != goal) continue;
                float cx = rc.width * wv.X / 100f, cy = rc.height * wv.Y / 100f, d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                float a = wv.Amp * RoofPull * w * Mathf.Exp(-(d * d) / (sigma * sigma)) * Swing(now - wv.T0, d / (0.24f * h)) * pin;
                if (wv.Side) dy += wv.OutY * a; else dx += (back > line ? 1f : -1f) * a;
            }
            return new Vector2(x + dx, y + dy);
        }

        /// <summary>Topun çarptığı arka ya da yan ağ: demire iki ucundan ve boyunca bağlı perde; yukarıdan yalnız dışa kabardığı kadar görünür. Yatay teller demirle en çok kabaran tel arasında, dikey teller demirden o tele iner.</summary>
        private static void DrawCurtain(Painter2D p, Rect rc, Wave wv, float line, float back, float y0, float y1, float w, float now)
        {
            float t = now - wv.T0; if (t < 0f || t > Life) return;
            float len = wv.Side ? w : y1 - y0;
            float at = Mathf.Clamp01(wv.Side ? Mathf.Abs(rc.width * wv.X / 100f - line) / w : (rc.height * wv.Y / 100f - y0) / len);
            float reach = wv.Side ? 0.65f * w : 0.95f * w, hold = wv.Side ? 0.34f : 0.18f;   // kabarmanın eni (çarpma yerinin iki yanı) · iki uçta demire bağlı pay
            int n = 2 * Mathf.Max(6, Mathf.RoundToInt(len / Cell));   // göz başına iki nokta: eğri yumuşak
            var b = new float[n + 1]; float peak = 0f;
            for (int i = 0; i <= n; i++)
            {
                float s = (float)i / n, d = Mathf.Abs(s - at) * len / reach;
                float e = Swing(t, 0.9f * d); if (e < 0f) e *= SwingIn;
                b[i] = wv.Amp * (wv.Side ? SideBulge : BackBulge) * w * Mathf.Exp(-d * d) * e * Ease(s / hold) * Ease((1f - s) / hold);
                peak = Mathf.Max(peak, Mathf.Abs(b[i]));
            }
            if (peak < 0.35f) return;   // demirin altında: görünmez
            Vector2 At(int i, float g)
            {
                float s = (float)i / n;
                return wv.Side ? new Vector2(line + (back - line) * s, (wv.OutY < 0 ? y0 : y1) + wv.OutY * b[i] * g) : new Vector2(back + (back > line ? 1f : -1f) * b[i] * g, y0 + len * s);
            }
            for (int l = 0; l < Levels.Length; l++)
            {
                p.BeginPath();
                for (int i = 0; i <= n; i++) { var v = At(i, Levels[l]); if (i == 0) p.MoveTo(v); else p.LineTo(v); }
                p.Stroke();
            }
            for (int i = 2; i < n; i += 2)
            {
                if (Mathf.Abs(b[i]) < 0.35f) continue;
                p.BeginPath(); p.MoveTo(At(i, 0f)); p.LineTo(At(i, 1f)); p.Stroke();
            }
        }

        /// <summary>Zamanla salınım (+ dışa, − içe): top çarpınca hemen dolar, Beat ile salınır, Fade ile söner; lag dalganın çarpma yerinden yayılması (radyan).</summary>
        private static float Swing(float t, float lag) => t < 0f || t > Life ? 0f : (1f - Mathf.Exp(-t / 0.045f)) * Mathf.Exp(-t / Fade) * Mathf.Cos(2f * Mathf.PI * Beat * t - lag);

        private static float Ease(float k) { k = Mathf.Clamp01(k); return k * k * (3f - 2f * k); }
    }
}
