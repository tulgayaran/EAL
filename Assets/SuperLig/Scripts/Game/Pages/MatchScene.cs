using System;
using System.Collections.Generic;
using SuperLig.Core.Sim.Matches;
using UnityEngine;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Maç ekranının sahne katmanı (§11.15): motorun (MatchSim) sakladığı adım karelerini gösterim saatine göre ara değerler; yer yüzdeye çevrilir
    /// (x saha boyu, y saha eni; ev sahibi ilk yarı sağa hücum eder, devre arasında takımlar yer değiştirir — ikinci yarının kareleri aynalanır), hareket yönü, topu tutan (uçuşta alacak olan) ve topun havadaki yüksekliği verilir.
    /// Hareket motorun kendisidir; burada hiçbir karar verilmez.
    /// </summary>
    internal sealed class MatchScene
    {
        public sealed class Actor
        {
            public int Id; public bool OnPitch, Moving, Active;
            public float X, Y;          // yüzde
            public float DX, DY;        // hareket yönü (yüzde birimi; yumuşatılmış)
            public float SX, SY;        // yumuşatılmış hız (m / adım)
        }
        public readonly Dictionary<int, Actor> Actors = new Dictionary<int, Actor>();
        public float BallX = 50, BallY = 50, BallLift;
        public int Holder = -1;
        private int _lastTouch = -1; private double _lastTouchUntil = -1;
        // Ayaktaki topun çizim yönü ve geçiş payı (yalnız görüntü): yön yumuşatılır, top ayağa gelince / ayaktan çıkınca / tutan değişince çizilen yer sıçramaz, fark 0,3 sn'de erir
        private float _hdx = 1f, _hdy = 0f; private int _drawHolder = -1; private bool _hasLast; private float _lastBxp, _lastByp, _offX, _offY; private double _offT0 = -1, _offUntil = -1;
        private const float HeldDist = 1.4f, BlendSec = 0.3f, MaxBlendM = 4f;
        private const float TouchDist = 1.5f;   // sahipsiz topa değme uzaklığı (m): motorun alma yarıçapı (MatchSim.TryLoosePickup)

        private readonly MatchSim _sim;
        private IReadOnlyList<int> _ids;

        public MatchScene(MatchSim sim) { _sim = sim; }
        private Dictionary<int, int> _teamOf; private HashSet<int> _gkIds;   // oyuncu → takım, kaleciler (ayaktaki topun ekran yeri için)

        /// <summary>t: gösterim saati (maç saniyesi); dt: bir önceki çağrıdan beri geçen maç saniyesi (yön yumuşatma için; büyük değer anında yerleştirir).</summary>
        public void Update(double t, double dt = 0)
        {
            var f = _sim.FrameAt(t, out var next); if (f == null) return;
            if (_ids == null || _ids.Count != f.X.Length) _ids = _sim.FrameIds;
            float u = next == null || next.T <= f.T ? 0f : Mathf.Clamp01((float)((t - f.T) / (next.T - f.T)));
            // oyuncular kareler arasında Catmull-Rom eğrisiyle gider (önceki ve sonraki-sonraki kareyle): hız kare sınırında sıçramaz, hızlanma ve yavaşlama sürekli görünür; top düz çizgide (uçuş düzdür)
            var prev = _sim.FrameAt(f.T - 0.01, out _); SimFrame next2 = null; if (next != null) _sim.FrameAt(next.T + 0.01, out next2);
            if (prev == f) prev = null; if (next2 == next) next2 = null;
            bool mirror = _sim.HalfTimeReached && t >= _sim.Report.FirstHalfSeconds;   // ikinci yarı: takımlar yer değiştirir (motor kendi çerçevesinde kalır, görüntü aynalanır)
            float bx = f.BallX + ((next?.BallX ?? f.BallX) - f.BallX) * u, by = f.BallY + ((next?.BallY ?? f.BallY) - f.BallY) * u, bz = f.BallZ + ((next?.BallZ ?? f.BallZ) - f.BallZ) * u;
            if (f.Holder >= 0 && next != null && next.Holder == f.Holder && u > 0f && u < 1f)   // ayaktaki top, topu tutanla aynı eğride gider
            {
                float bseg = (next.BallX - f.BallX) * (next.BallX - f.BallX) + (next.BallY - f.BallY) * (next.BallY - f.BallY);
                bool pOk = prev != null && (prev.BallX - f.BallX) * (prev.BallX - f.BallX) + (prev.BallY - f.BallY) * (prev.BallY - f.BallY) < 36f, nOk = next2 != null && (next2.BallX - next.BallX) * (next2.BallX - next.BallX) + (next2.BallY - next.BallY) * (next2.BallY - next.BallY) < 36f;
                if (bseg > 0.0001f && bseg < 36f)
                {
                    float xp = pOk ? prev.BallX : 2f * f.BallX - next.BallX, yp = pOk ? prev.BallY : 2f * f.BallY - next.BallY, xn = nOk ? next2.BallX : 2f * next.BallX - f.BallX, yn = nOk ? next2.BallY : 2f * next.BallY - f.BallY;
                    float u2 = u * u, u3 = u2 * u;
                    bx = 0.5f * (2f * f.BallX + (-xp + next.BallX) * u + (2f * xp - 5f * f.BallX + 4f * next.BallX - xn) * u2 + (-xp + 3f * f.BallX - 3f * next.BallX + xn) * u3);
                    by = 0.5f * (2f * f.BallY + (-yp + next.BallY) * u + (2f * yp - 5f * f.BallY + 4f * next.BallY - yn) * u2 + (-yp + 3f * f.BallY - 3f * next.BallY + yn) * u3);
                }
            }
            // Sahipsiz top, oyuncu ona değene kadar KENDİ yolunda gider (duruyorsa durur): alındığı karede (next) top alanın önündeki yerdedir — iki kare arası düz çizilseydi top, oyuncu daha yanına gelmeden
            // onun önüne doğru kıpırdardı. Topun kendi yolu f → next.FreeX / FreeY (alındığı andaki yeri); değme anı: oyuncu ile top arasındaki uzaklığın TouchDist'in altına ilk indiği an (ikisi de kareler arası
            // düz yolda). O andan sonra top oyuncunundur (ayağın önünde çizilir, aradaki fark aşağıdaki geçişle erir). Değme anı bulunamazsa (top adım başında alınıp oyuncu uzaklaştıysa) düz çizim kalır.
            int early = -1;
            if (f.Holder < 0 && f.BallState == 2 && next != null && next.Holder >= 0 && !float.IsNaN(next.FreeX))
            {
                int hi = -1; for (int i = 0; i < _ids.Count; i++) if (_ids[i] == next.Holder) { hi = i; break; }
                if (hi >= 0 && f.X[hi] >= 0 && next.X[hi] >= 0)
                {
                    float rx = f.X[hi] - f.BallX, ry = f.Y[hi] - f.BallY, vx = (next.X[hi] - f.X[hi]) - (next.FreeX - f.BallX), vy = (next.Y[hi] - f.Y[hi]) - (next.FreeY - f.BallY);
                    float qa = vx * vx + vy * vy, qb = rx * vx + ry * vy, qc = rx * rx + ry * ry - TouchDist * TouchDist, uT = -1f;
                    if (qc <= 0f) uT = 0f;
                    else if (qa > 0.000001f) { float disc = qb * qb - qa * qc; if (disc >= 0f) { float u1 = (-qb - Mathf.Sqrt(disc)) / qa; if (u1 >= 0f && u1 <= 1f) uT = u1; } }
                    if (uT >= 0f)
                    {
                        if (u >= uT) early = next.Holder;
                        else { bx = f.BallX + (next.FreeX - f.BallX) * u; by = f.BallY + (next.FreeY - f.BallY) * u; }
                    }
                }
            }
            int nextHolder = next != null && f.Holder < 0 ? next.Holder : -1; float nhDist = 99f;   // topu bu kare sonunda alacak oyuncu: top dairesine değince (2 m) işaretlenir, kare sınırını beklemez
            for (int i = 0; i < _ids.Count; i++)
            {
                int id = _ids[i];
                if (!Actors.TryGetValue(id, out var a)) { a = new Actor { Id = id }; Actors[id] = a; }
                float x0 = f.X[i], y0 = f.Y[i];
                a.OnPitch = x0 >= 0;
                if (!a.OnPitch) continue;
                float x1 = next != null && next.X[i] >= 0 ? next.X[i] : x0, y1 = next != null && next.Y[i] >= 0 ? next.Y[i] : y0;
                float x = x0 + (x1 - x0) * u, y = y0 + (y1 - y0) * u;
                float seg = (x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0);
                if (seg > 0.0001f && seg < 36f && u > 0f && u < 1f)   // 6 m'den büyük sıçrama (ölü top taşınması) düz
                {
                    float xp = prev != null && prev.X[i] >= 0 && (prev.X[i] - x0) * (prev.X[i] - x0) + (prev.Y[i] - y0) * (prev.Y[i] - y0) < 36f ? prev.X[i] : x0 - (x1 - x0), yp = prev != null && prev.Y[i] >= 0 && (prev.X[i] - x0) * (prev.X[i] - x0) + (prev.Y[i] - y0) * (prev.Y[i] - y0) < 36f ? prev.Y[i] : y0 - (y1 - y0);
                    float xn = next2 != null && next2.X[i] >= 0 && (next2.X[i] - x1) * (next2.X[i] - x1) + (next2.Y[i] - y1) * (next2.Y[i] - y1) < 36f ? next2.X[i] : x1 + (x1 - x0), yn = next2 != null && next2.Y[i] >= 0 && (next2.X[i] - x1) * (next2.X[i] - x1) + (next2.Y[i] - y1) * (next2.Y[i] - y1) < 36f ? next2.Y[i] : y1 + (y1 - y0);
                    float u2 = u * u, u3 = u2 * u;
                    x = 0.5f * (2f * x0 + (-xp + x1) * u + (2f * xp - 5f * x0 + 4f * x1 - xn) * u2 + (-xp + 3f * x0 - 3f * x1 + xn) * u3);
                    y = 0.5f * (2f * y0 + (-yp + y1) * u + (2f * yp - 5f * y0 + 4f * y1 - yn) * u2 + (-yp + 3f * y0 - 3f * y1 + yn) * u3);
                }
                if (id == nextHolder) nhDist = Mathf.Sqrt((x - bx) * (x - bx) + (y - by) * (y - by));
                if (mirror) { x = (float)MatchSim.L - x; y = (float)MatchSim.W - y; }
                a.X = x / (float)MatchSim.L * 100f; a.Y = y / (float)MatchSim.W * 100f;
                float dx = x1 - x0, dy = y1 - y0; if (mirror) { dx = -dx; dy = -dy; }
                // yön yumuşatma: adım farkı her yarım saniyede sıçrar; ok 0,35 sn zaman sabitiyle yeni yöne döner (ani 180° çevrilme ve titreme yok)
                float k = dt >= 5 ? 1f : 1f - (float)Math.Exp(-Math.Max(0, dt) / 0.35);
                a.SX += (dx - a.SX) * k; a.SY += (dy - a.SY) * k;
                float d = Mathf.Sqrt(a.SX * a.SX + a.SY * a.SY);
                a.Moving = a.Moving ? d > 0.20f : d > 0.35f;   // adımda 0,35 m'den çok (≈ 0,7 m/s) → ok; 0,20'nin altına inince söner (titremesin)
                if (a.Moving && d > 0.001f) { a.DX = a.SX / (float)MatchSim.L * 100f / d; a.DY = a.SY / (float)MatchSim.W * 100f / d; }
            }
            if (mirror) { bx = (float)MatchSim.L - bx; by = (float)MatchSim.W - by; }
            float bxp = bx / (float)MatchSim.L * 100f, byp = by / (float)MatchSim.W * 100f; BallLift = Mathf.Clamp01(bz / 4.5f);
            // Ayaktaki top ekranda topu tutanın ÖNÜNDE, 1,4 m: yön = hücum yönü + koşu yönü × 0,8 × min(1, hız / 3 m/s) — hücum yönü hep ağır basar: pası karşılamaya geri koşan alıcıda bile top kalenin
            // tarafında kalır, hiç arkaya geçmez (eskiden koşu yönü alınıyordu: alıcı dönerken top dairenin çevresinde 180° dolanıyor, duruş/koşu eşiği her değişince sıçrıyordu). Yön 0,25 sn zaman sabitiyle
            // yumuşatılır. Yalnız görüntü: motorun top yeri (pas / hat hesapları) değişmez.
            int effHolder = f.Holder >= 0 ? f.Holder : early;   // topu tutan: karedeki ya da sahipsiz topa bu kare içinde değmiş olan
            Actor ha = null; bool held = effHolder >= 0 && Actors.TryGetValue(effHolder, out ha) && ha.OnPitch;
            if (held)
            {
                if (_teamOf == null) { _teamOf = new Dictionary<int, int>(); _gkIds = new HashSet<int>(); for (int tm = 0; tm < 2; tm++) foreach (var lp in _sim.Live(tm)) { _teamOf[lp.PlayerId] = tm; if (lp.Gk) _gkIds.Add(lp.PlayerId); } }
                int team = _teamOf.TryGetValue(effHolder, out var tt) ? tt : 0;
                float ax = (team == 0 ? 1f : -1f) * (mirror ? -1f : 1f), tx = ax, ty = 0f;   // ekranda ev sahibi ilk yarı sağa hücum eder
                float sp = Mathf.Sqrt(ha.SX * ha.SX + ha.SY * ha.SY);   // m / adım (adım 0,5 sn)
                if (!_gkIds.Contains(effHolder) && sp > 0.001f) { float wv = 0.8f * Mathf.Min(1f, sp * 2f / 3f); tx += ha.SX / sp * wv; ty += ha.SY / sp * wv; }
                float tl = Mathf.Sqrt(tx * tx + ty * ty); if (tl < 0.001f) { tx = ax; ty = 0f; tl = 1f; } tx /= tl; ty /= tl;
                bool fresh = effHolder != _drawHolder || dt >= 5;   // topu yeni alan: yön anında (eski tutanın yönü kalmasın)
                float kd = fresh ? 1f : 1f - (float)Math.Exp(-Math.Max(0, dt) / 0.25);
                _hdx += (tx - _hdx) * kd; _hdy += (ty - _hdy) * kd;
                float hl = Mathf.Sqrt(_hdx * _hdx + _hdy * _hdy); if (hl < 0.001f) { _hdx = ax; _hdy = 0f; } else { _hdx /= hl; _hdy /= hl; }
                bxp = ha.X + _hdx * HeldDist / (float)MatchSim.L * 100f; byp = ha.Y + _hdy * HeldDist / (float)MatchSim.W * 100f; if (early < 0) BallLift = 0f;   // kare içinde değilen top (early): yükseklik kare sonuna kadar inmeyi sürdürür (seken top birden yere yapışmaz)
            }
            // Geçiş: top ayağa geldi / ayaktan çıktı / tutan değişti → çizilen yer ile yeni hesaplanan yer arasındaki fark 0,3 sn'de erir (vuruşta top ayağın önünden çıkar, alışta varış noktasından ayağın önüne kayar; sıçrama yok).
            // 4 m'den büyük fark (ölü top taşınması, devre arası aynalama) karıştırılmaz.
            int hNow = held ? effHolder : -1;
            if (hNow != _drawHolder && _hasLast && dt < 5 && dt >= 0)
            {
                float ox = (_lastBxp - bxp) * (float)MatchSim.L / 100f, oy = (_lastByp - byp) * (float)MatchSim.W / 100f;
                if (ox * ox + oy * oy <= MaxBlendM * MaxBlendM) { _offX = _lastBxp - bxp; _offY = _lastByp - byp; _offT0 = t; _offUntil = t + BlendSec; } else _offUntil = -1;
            }
            _drawHolder = hNow;
            if (t >= _offT0 && t < _offUntil) { float wo = 1f - (float)((t - _offT0) / BlendSec); bxp += _offX * wo; byp += _offY * wo; }
            _lastBxp = bxp; _lastByp = byp; _hasLast = true;
            BallX = bxp; BallY = byp;
            // son dokunan: topa vuran (pas, orta, şut, uzaklaştırma — gelişine vuran da) ya da pası kesen 1,2 sn kırmızı kalır — kimin nereye vurduğu okunur; top yeni birine değince o alır
            if (f.Kicker >= 0 || f.Intercept >= 0) { _lastTouch = f.Kicker >= 0 ? f.Kicker : f.Intercept; _lastTouchUntil = f.T + 1.2; }
            Holder = early >= 0 ? early : nextHolder >= 0 && nhDist < 2.0f ? nextHolder : f.Holder >= 0 ? f.Holder : t < _lastTouchUntil ? _lastTouch : -1;   // yalnız topu gerçekten tutan (havadaki pasın alıcısı işaretlenmez: pas yolda kesilebilir); top ayağına değdiği anda — kareler arasında — kırmızıya döner
            foreach (var a in Actors.Values) a.Active = a.OnPitch && a.Id == Holder;
        }
    }
}
