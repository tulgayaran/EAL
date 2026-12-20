using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Kale ağları (maç ekranı; yalnız görüntü): iki kalenin içine çizilen ince file ve top ağa çarpınca çarptığı yerden yayılıp sönen dalgalanma.
    /// Sahanın tamamını kaplayan saydam bir katmandır (oyuncuların ve topun altında). Kale kutularının yeri saha görselinin yüzdesiyle verilir (MatchPage.PitchArt):
    /// kale çizgisi, arka ağ, iki direğin iç kenarı. Ağ kale çizgisinde (direklerde) bağlıdır; dalga arka ağa çarpan topta kalenin gerisine, yan ağa çarpan topta yana doğru kabarır.
    /// </summary>
    internal sealed class GoalNets : VisualElement
    {
        private readonly float _lineL, _backL, _lineR, _backR, _top, _bot;   // görselin yüzdesi: sol kale çizgisi / arka ağ · sağ kale çizgisi / arka ağ · üst ve alt direk (iç kenar)
        private const float Cell = 3.2f;    // file gözü (ekran pikseli)
        private const float Life = 1.3f;    // dalgalanmanın süresi (sn)
        private const float Swell = 0.34f;  // dalganın en büyük kabarması (kale derinliğinin katı; sert şutta tamamı)
        private const float Fade = 0.40f;   // sönme zaman sabiti (sn): büyüdükçe dalga geç söner
        private struct Wave { public float T0, X, Y, Amp; public int Goal, OutY; public bool Side; }
        private readonly List<Wave> _waves = new List<Wave>();
        private IVisualElementScheduledItem _tick;
        private static readonly Color NetColor = new Color(1f, 1f, 1f, 0.42f);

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
            var p = ctx.painter2D; p.lineWidth = 1f; p.strokeColor = NetColor; p.lineJoin = LineJoin.Round;
            float now = Time.realtimeSinceStartup;
            DrawGoal(p, rc, 0, _backL, _lineL, now);
            DrawGoal(p, rc, 1, _lineR, _backR, now);
        }

        /// <summary>Bir kalenin filesi: xa &lt; xb (görselin yüzdesi); kale çizgisi sol kalede xb, sağ kalede xa.</summary>
        private void DrawGoal(Painter2D p, Rect rc, int goal, float xa, float xb, float now)
        {
            float x0 = rc.width * xa / 100f, x1 = rc.width * xb / 100f, y0 = rc.height * _top / 100f, y1 = rc.height * _bot / 100f;
            float w = x1 - x0, h = y1 - y0; if (w < 3f || h < 6f) return;
            int nx = Mathf.Max(2, Mathf.RoundToInt(w / Cell)), ny = Mathf.Max(4, Mathf.RoundToInt(h / Cell));
            float lineX = goal == 0 ? x1 : x0;
            for (int j = 0; j <= ny; j++)
            {   // kale çizgisine dik teller
                float y = y0 + h * j / ny;
                p.BeginPath();
                for (int i = 0; i <= nx; i++) { var v = Moved(x0 + w * i / nx, y, goal, lineX, w, h, rc, now); if (i == 0) p.MoveTo(v); else p.LineTo(v); }
                p.Stroke();
            }
            for (int i = 0; i <= nx; i++)
            {   // kale çizgisine koşut teller (kale çizgisinin kendisi görselde çizilidir)
                float x = x0 + w * i / nx; if (Mathf.Abs(x - lineX) < 0.01f) continue;
                p.BeginPath();
                for (int j = 0; j <= ny; j++) { var v = Moved(x, y0 + h * j / ny, goal, lineX, w, h, rc, now); if (j == 0) p.MoveTo(v); else p.LineTo(v); }
                p.Stroke();
            }
        }

        /// <summary>File düğümünün dalgalarla kaymış yeri: çarpma yerinden uzaklaştıkça ve zamanla söner; kale çizgisine yakın düğümler az oynar.</summary>
        private Vector2 Moved(float x, float y, int goal, float lineX, float w, float h, Rect rc, float now)
        {
            if (_waves.Count == 0) return new Vector2(x, y);
            float hold = Mathf.Clamp01(Mathf.Abs(x - lineX) / (0.35f * w));
            float sigma = 0.38f * h, dx = 0f, dy = 0f;
            for (int k = 0; k < _waves.Count; k++)
            {
                var wv = _waves[k]; if (wv.Goal != goal) continue;
                float t = now - wv.T0; if (t < 0f || t > Life) continue;
                float cx = rc.width * wv.X / 100f, cy = rc.height * wv.Y / 100f;
                float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                float a = wv.Amp * Swell * w * Mathf.Exp(-(d * d) / (sigma * sigma)) * Mathf.Exp(-t / Fade) * Mathf.Cos(2f * Mathf.PI * 3.2f * t - d / (0.22f * h)) * hold;
                if (wv.Side) dy += wv.OutY * a; else dx += (goal == 0 ? -1f : 1f) * a;
            }
            return new Vector2(x + dx, y + dy);
        }
    }
}
