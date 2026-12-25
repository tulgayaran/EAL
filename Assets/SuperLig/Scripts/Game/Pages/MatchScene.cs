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
            public float VX, VY;        // o andaki hız (m / adım): dairenin gittiği eğrinin teğeti — ayaktaki top bu yönde çizilir
        }
        public readonly Dictionary<int, Actor> Actors = new Dictionary<int, Actor>();
        public float BallX = 50, BallY = 50, BallLift;
        // TOP DIŞARI ÇIKAR — karar, yalnız görüntü (motorun top yeri değişmez): kale çizgisini ya da taç çizgisini geçen top çizgide durmaz; geldiği yönde ve yükseklikte sahanın dışına doğru gitmeyi sürdürür
        // (üstten giden şut kalenin üstünden, yandan giden direğin yanından geçer), görselin kenarına varınca kaybolur (BallHidden) ve duran topun kullanılacağı yere konduğunda yeniden görünür.
        // Motor ölü topu çizgiyi geçtiği noktadan vuruş yerine taşır: ekranda top çizgiye çarpıp yapışıyor, üstten mi yandan mı çıktığı okunmuyordu. Gol olan top ağda kalır (bu kural ona uygulanmaz).
        public bool BallHidden;
        private const float OutEndM = 2.6f, OutSideM = 2.0f, OutMinSpeed = 3f, OutMaxSpeed = 32f, OutRest = 0.15f; private const double OutBackMin = 1.2, OutMaxSec = 12.0;
        // KALE AĞI (yalnız görüntü): gösterim golün karesine girince (şut uçuşundan sonraki ilk ölü kare; top kalenin içinde, ağa çarptığı yerde) sayaç artar — çarpma yeri (yüzde, ekran yönünde),
        // yan ağ mı (değilse arka ağ) ve topun hızı (0–1). MatchPage ağları bu anda dalgalandırır (GoalNets); tekrar gösteriminde de aynı kare yeniden tetikler.
        public int NetHitSeq; public float NetHitX, NetHitY, NetHitPower; public bool NetHitSide;
        private double _netFrameT = double.NaN;
        public int Holder = -1;
        private int _lastTouch = -1; private double _lastTouchUntil = -1;
        // Ayaktaki topun çizim yönü ve geçiş payı (yalnız görüntü): _hdx / _hdy topun oyuncuya göre yeri (HeldDist'in katı; koşarken birim boyda, dönüşte kısalır), top ayağa gelince / ayaktan çıkınca / tutan değişince çizilen yer sıçramaz, fark 0,3 sn'de erir
        private float _hdx = 1f, _hdy = 0f; private int _drawHolder = -1; private bool _hasLast; private float _lastBxp, _lastByp, _offX, _offY; private double _offT0 = -1, _offUntil = -1;
        private const float HeldDist = 1.4f, BlendSec = 0.3f, MaxBlendM = 4f;
        // Ayaktaki top koşu yönünün önünde (yalnız görüntü): güçlü ayağın yanına FootAngle°; yön DirTau sn zaman sabitiyle izlenir, en çok MaxSwing m/s kayar; koşu eşiği RunOn / RunOff m/s (histerezis)
        private const float FootAngle = 12f, DirTau = 0.12f, MaxSwing = 9f, RunOn = 0.5f, RunOff = 0.3f;
        private bool _hdRun;   // topu tutan koşuyor sayılıyor mu (eşik histerezisi)
        private float _offDur = BlendSec;   // geçişin süresi (sn): olağan 0,3; vuruşta uçuşun sonuna kadar
        // Vuruşa hazırlık (yalnız görüntü): topu tutan AimSec içinde vuracaksa top vuracağı yana geçer (vuruş AimFrames kare ileriye kadar aranır; başladığı an ve yer, vuruş anı, kimin vuruşu)
        private const int AimFrames = 2; private const float AimSec = 0.35f; private int _aimHolder = -1; private double _aimTk = -1, _aimT0; private float _aimFx, _aimFy;
        private const float TouchDist = 1.5f;   // sahipsiz topa değme uzaklığı (m): motorun alma yarıçapı (MatchSim.TryLoosePickup)

        private readonly MatchSim _sim;
        private IReadOnlyList<int> _ids;

        public MatchScene(MatchSim sim) { _sim = sim; }
        private Dictionary<int, int> _teamOf, _footOf; private HashSet<int> _gkIds;   // oyuncu → takım, güçlü ayak (+1 sağ, −1 sol), kaleciler (ayaktaki topun ekran yeri için)

        // ---------- HIZLI SARILAN SÜRE (karar, yalnız görüntü) ----------
        // Duran topun gerçek süresi ve zaman geçirmenin fazlası motor saatinden yanar; ekran o kareleri (SimFrame.Waste) hızlı sarar (MatchPage; GameConfig.MatchWasteScreenSpeed).
        // IŞINLANMA YOK (karar): oyuncular her an kendi karelerinden, gerçek hareketleriyle çizilir — sahne vuruş anına kesilmez, kimse yerine sıçramaz. Motorda oyuncular bu sürede yer değiştirir
        // (baraj kurulur, adamlar alınır): kareler tam hızla sarılınca herkes fırlardı. Bu yüzden sarma hızı o karede EN HIZLI hareket eden oyuncuya göre kısılır: ekranda kimse WasteMoveCap m/sn'den
        // hızlı görünmez. Herkes yerindeyken saat tam hızla (MatchWasteScreenSpeed) akar; biri koşuyorsa olağan hıza yakın — kurulum izlenir, bekleme sarılır.

        /// <summary>Hızlı sarılan sürede bir oyuncunun ekranda görünebileceği en yüksek hız (m/sn; oyun hızı ×1'e göre).</summary>
        private const double WasteMoveCap = 8.0;

        /// <summary>t anındaki sarma hızı (MatchPage saatini bununla ilerletir): hızlı sarılan karede GameConfig.MatchWasteScreenSpeed — o karede en hızlı hareket eden oyuncu ekranda WasteMoveCap m/sn'yi
        /// aşmayacak kadar kısılır (en az 1); hızlı sarılan kare değilse 1.</summary>
        public double WasteSpeed(double t)
        {
            var fr = _sim.Frames; int n = fr.Count, i = _sim.FrameIndexAfter(t) - 1;
            if (i < 0 || i >= n || !fr[i].Waste) return 1.0;
            double k = Math.Max(1.0, SuperLig.Core.Model.GameConfig.Current.MatchWasteScreenSpeed);
            if (i + 1 >= n) return k;
            var a = fr[i]; var b = fr[i + 1]; double dt = b.T - a.T; if (dt <= 0) return k;
            double far2 = 0; int m = Math.Min(a.X.Length, b.X.Length);
            for (int q = 0; q < m; q++) { if (a.X[q] < 0 || b.X[q] < 0) continue; double dx = b.X[q] - a.X[q], dy = b.Y[q] - a.Y[q], d2 = dx * dx + dy * dy; if (d2 > far2) far2 = d2; }
            double v = Math.Sqrt(far2) / dt;   // o karede en hızlı oyuncunun hızı (m/sn, motor saatiyle)
            return v <= 0.01 ? k : Math.Min(k, Math.Max(1.0, WasteMoveCap / v));
        }

        /// <summary>t anındaki hızlı sarılan karelerin bittiği an (sonraki ilk olağan kare); t hızlı sarılan karede değilse ya da son henüz üretilmediyse sonsuz. Ekran saati bu anı hızlı adımla aşmaz (MatchPage).</summary>
        public double WasteEnd(double t)
        {
            var fr = _sim.Frames; int n = fr.Count, i = _sim.FrameIndexAfter(t) - 1;
            if (i < 0 || i >= n || !fr[i].Waste) return double.MaxValue;
            int j = i + 1; while (j < n && fr[j].Waste) j++;
            return j < n ? fr[j].T : double.MaxValue;
        }

        /// <summary>VURUŞA HAZIRLIK — karar, yalnız görüntü: topu tutan (holder) en çok AimFrames kare (1 sn) içinde vuracaksa (pas, orta, şut, uzaklaştırma) vuruş anını ve topun gideceği yönü (motor çerçevesi,
        /// birim vektör) verir. Ekran topu koşu yönünün önünde çizer; vuruştan AimSec önce top vuracağı yana geçer (Update) — yana ya da geriye vuruş oyuncunun içinden çıkmaz.
        /// Vuruş karesi: Kick + Kicker = topu tutan + top uçuşta; yön o kareden bir sonrakine topun gittiği yöndür.</summary>
        private bool KickAhead(int idx, int holder, out double tk, out float kx, out float ky)
        {
            tk = 0; kx = ky = 0;
            var fr = _sim.Frames; int n = fr.Count;
            for (int j = idx + 1; j <= idx + AimFrames && j < n - 1; j++)
            {
                var k = fr[j];
                if (k.Kick && k.Kicker == holder && k.Holder < 0)
                {
                    float dx = fr[j + 1].BallX - k.BallX, dy = fr[j + 1].BallY - k.BallY, d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d < 0.5f) return false;
                    tk = k.T; kx = dx / d; ky = dy / d; return true;
                }
                if (k.Holder != holder) return false;   // top başkasına geçti / boşta kaldı / öldü
            }
            return false;
        }

        /// <summary>t anındaki uçuşun bittiği an (top bir oyuncuya, boşa ya da ölü topa varır; yeni bir vuruş — gelişine vuruş, kafa — de uçuşu bitirir). Uçuş yoksa t.</summary>
        private double FlightEnd(double t)
        {
            var fr = _sim.Frames; int n = fr.Count, i = _sim.FrameIndexAfter(t) - 1;
            if (i < 0 || i >= n || fr[i].BallState != 1) return t;
            int j = i + 1; while (j < n - 1 && j < i + 40 && fr[j].BallState == 1 && !fr[j].Kick) j++;
            return j < n ? fr[j].T : fr[n - 1].T;
        }

        /// <summary>Top dışarı çıktıysa (t anı o duran topun bekleme süresindeyse) çizilecek yeri verir: çizgiyi geçtiği noktadan (şutta gerçek geçiş anı ve yüksekliği — SimFrame.Impact; öbür toplarda ölü kare)
        /// geldiği hızla dışarı doğru; görselin kenarını geçince ya da top yerine konana kadar hidden. Top yerine konduğunda (ölü top durdu ya da oyun başladı; en erken OutBackMin sn sonra) false döner:
        /// kareler olağan çizilir. Durum tutmaz — aynı an hep aynı sonucu verir (tekrar gösterimi, geri sarma).</summary>
        private bool OutFlight(double t, out float x, out float y, out float z, out bool hidden)
        {
            x = y = z = 0f; hidden = false;
            var fr = _sim.Frames; int n = fr.Count, i = _sim.FrameIndexAfter(t) - 1;
            if (i < 0 || i >= n) return false;
            int k = i;
            if (fr[k].BallState != 3) { if (k + 1 < n && fr[k + 1].BallState == 3) k++; else return false; }   // şut çizgiyi iki kare arasında geçer: o adımın kalanında da çıkış çizilir
            else { int lim = 0; while (k > 0 && fr[k - 1].BallState == 3 && lim++ < 60) k--; }
            if (k <= 0 || fr[k - 1].BallState == 3) return false;
            SimFrame d = fr[k], p = fr[k - 1];
            float L = (float)MatchSim.L, W = (float)MatchSim.W;
            bool outEnd = d.BallX < 0f || d.BallX > L, outSide = d.BallY < 0f || d.BallY > W;
            if (!outEnd && !outSide) return false;                                                       // top sahada öldü (faul, ofsayt, santra)
            if ((d.BallX < -0.25f || d.BallX > L + 0.25f) && Mathf.Abs(d.BallY - 34f) < 3.8f) return false;   // ağdaki top (gol)
            var hit = d.Impact;
            bool shot = hit != null && p.BallState == 1 && p.IsShot && hit.Intent != null && hit.Arrival > p.T && hit.Arrival <= d.T && hit.Arrival > hit.Intent.KickedAt + 0.01;
            float cx, cy, vx, vy; double tOut;
            if (shot)
            {
                cx = (float)hit.ContactX; cy = (float)hit.ContactY; z = (float)hit.ContactZ; tOut = hit.Arrival;
                float fl = (float)(hit.Arrival - hit.Intent.KickedAt); vx = (cx - (float)hit.Intent.X) / fl; vy = (cy - (float)hit.Intent.Y) / fl;
            }
            else
            {
                cx = d.BallX; cy = d.BallY; z = ShownZ(p) * 0.5f; tOut = d.T;
                float st = (float)Math.Max(0.05, d.T - p.T); vx = (d.BallX - p.BallX) / st; vy = (d.BallY - p.BallY) / st;
            }
            if (t < tOut) return false;
            // dışarı doğru bileşen en az OutMinSpeed (yavaş yuvarlanarak çıkan top da kenara varır), hız en çok OutMaxSpeed
            float nx = outEnd ? (d.BallX < 0f ? -1f : 1f) : 0f, ny = outEnd ? 0f : (d.BallY < 0f ? -1f : 1f);
            float vn = vx * nx + vy * ny;
            if (vn < 0.5f) { vx = nx * OutMinSpeed; vy = ny * OutMinSpeed; }
            else if (vn < OutMinSpeed) { float kf = OutMinSpeed / vn; vx *= kf; vy *= kf; }
            float sp = Mathf.Sqrt(vx * vx + vy * vy); if (sp > OutMaxSpeed) { vx *= OutMaxSpeed / sp; vy *= OutMaxSpeed / sp; }
            // top yerine kondu mu: ölü top durdu ya da oyun başladı (en erken OutBackMin sn sonra)
            double tBack = tOut + OutMaxSec;
            for (int j = k + 1; j < n && j < k + 60; j++)
            {
                SimFrame a = fr[j], b = fr[j - 1];
                bool rest = a.BallState != 3 || Mathf.Abs(a.BallX - b.BallX) + Mathf.Abs(a.BallY - b.BallY) < OutRest;
                if (rest) { tBack = Math.Max(tOut + OutBackMin, a.BallState != 3 ? a.T : b.T); break; }
            }
            if (t >= tBack) return false;
            float dtS = (float)(t - tOut);
            x = cx + vx * dtS; y = cy + vy * dtS;
            float beyondEnd = Mathf.Max(-x, x - L), beyondSide = Mathf.Max(-y, y - W);
            hidden = beyondEnd > OutEndM || beyondSide > OutSideM;
            return true;
        }

        /// <summary>Karedeki topun EKRANDAKİ yüksekliği (m) — karar, yalnız görüntü: YERDEN giden top (uçuşta ve havadan değil: yerden pas, yerden şut, alçak orta) yükselmez. Motor bu toplara küçük bir yay verir
        /// (pas 0,3 m, şut 0,6 m; tepe uçuşun ortasında); ekranda top yüksekliğiyle yukarı kayıp büyüdüğünden yerden pas bir yay üstünde gidiyor gibi görünüyordu. Yalnız havadan gidenler (SimFrame.Lofted: uzun top,
        /// havadan orta, aşırtma, taç, havadan / üstten giden şut) ve seken boş top yükselir.</summary>
        private static float ShownZ(SimFrame fr) => fr.BallState == 1 && !fr.Lofted && !fr.IsShot ? 0f : fr.BallZ;

        /// <summary>t: gösterim saati (maç saniyesi); dt: bir önceki çağrıdan beri geçen maç saniyesi (yön yumuşatma için; büyük değer anında yerleştirir).</summary>
        public void Update(double t, double dt = 0)
        {
            var f = _sim.FrameAt(t, out var next); if (f == null) return;
            if (_ids == null || _ids.Count != f.X.Length) _ids = _sim.FrameIds;
            float u = next == null || next.T <= f.T ? 0f : Mathf.Clamp01((float)((t - f.T) / (next.T - f.T)));
            // oyuncular kareler arasında Catmull-Rom eğrisiyle gider (önceki ve sonraki-sonraki kareyle): hız kare sınırında sıçramaz, hızlanma ve yavaşlama sürekli görünür; top düz çizgide (uçuş düzdür)
            var prev = _sim.FrameAt(f.T - 0.01, out _); SimFrame next2 = null; if (next != null) _sim.FrameAt(next.T + 0.01, out next2);
            if (prev == f) prev = null; if (next2 == next) next2 = null;
            bool mirror = _sim.Report.Mirrored(t, _sim.HalfTimeReached);   // ikinci yarı ve uzatmanın ikinci yarısı: takımlar yer değiştirir (motor kendi çerçevesinde kalır, görüntü aynalanır)
            if (f.T != _netFrameT)
            {   // kare değişti: bu kare golün karesiyse ağ dalgalanır
                _netFrameT = f.T;
                float netDepth = f.BallX > 52.5f ? f.BallX - (float)MatchSim.L : -f.BallX;   // kale çizgisinin gerisi (m); ağ 1,75 m'de — üstten ya da yandan dışarı giden top bu kutuya düşmez
                if (f.BallState == 3 && prev != null && prev.BallState == 1 && prev.IsShot && Mathf.Abs(f.BallY - 34f) < 3.7f && netDepth > 0.3f && netDepth < 1.9f)
                {
                    float netRun = Mathf.Sqrt((f.BallX - prev.BallX) * (f.BallX - prev.BallX) + (f.BallY - prev.BallY) * (f.BallY - prev.BallY));
                    float netHx = mirror ? (float)MatchSim.L - f.BallX : f.BallX, netHy = mirror ? (float)MatchSim.W - f.BallY : f.BallY;
                    NetHitX = netHx / (float)MatchSim.L * 100f; NetHitY = netHy / (float)MatchSim.W * 100f; NetHitSide = netDepth < 1.7f;
                    NetHitPower = Mathf.Clamp01((netRun / Mathf.Max(0.1f, (float)(f.T - prev.T)) - 6f) / 16f);
                    NetHitSeq++;
                }
            }
            float z0 = ShownZ(f), bx = f.BallX + ((next?.BallX ?? f.BallX) - f.BallX) * u, by = f.BallY + ((next?.BallY ?? f.BallY) - f.BallY) * u, bz = z0 + ((next != null ? ShownZ(next) : z0) - z0) * u;   // yerden giden top yükselmez (ShownZ)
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
                float x1 = x0, y1 = y0;
                if (next != null && next.X[i] >= 0) { x1 = next.X[i]; y1 = next.Y[i]; }
                else if (next != null && _sim.SentOffSpot(i, next.T, out float sx1, out float sy1)) { x1 = sx1; y1 = sy1; }   // atıldığı adım: müdahale yerine kadar koşusu çizilir; oradan kırmızı kartla kenara yürümesini MatchPage çizer (_sentOff)
                float x = x0 + (x1 - x0) * u, y = y0 + (y1 - y0) * u;
                float seg = (x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0);
                float vx = seg < 36f ? x1 - x0 : 0f, vy = seg < 36f ? y1 - y0 : 0f;   // o andaki hız (m / adım): düz parçada adım farkı; 6 m'den büyük sıçrama koşu değildir
                if (seg > 0.0001f && seg < 36f && u > 0f && u < 1f)   // 6 m'den büyük sıçrama (ölü top taşınması) düz
                {
                    float xp = prev != null && prev.X[i] >= 0 && (prev.X[i] - x0) * (prev.X[i] - x0) + (prev.Y[i] - y0) * (prev.Y[i] - y0) < 36f ? prev.X[i] : x0 - (x1 - x0), yp = prev != null && prev.Y[i] >= 0 && (prev.X[i] - x0) * (prev.X[i] - x0) + (prev.Y[i] - y0) * (prev.Y[i] - y0) < 36f ? prev.Y[i] : y0 - (y1 - y0);
                    float xn = next2 != null && next2.X[i] >= 0 && (next2.X[i] - x1) * (next2.X[i] - x1) + (next2.Y[i] - y1) * (next2.Y[i] - y1) < 36f ? next2.X[i] : x1 + (x1 - x0), yn = next2 != null && next2.Y[i] >= 0 && (next2.X[i] - x1) * (next2.X[i] - x1) + (next2.Y[i] - y1) * (next2.Y[i] - y1) < 36f ? next2.Y[i] : y1 + (y1 - y0);
                    float u2 = u * u, u3 = u2 * u;
                    x = 0.5f * (2f * x0 + (-xp + x1) * u + (2f * xp - 5f * x0 + 4f * x1 - xn) * u2 + (-xp + 3f * x0 - 3f * x1 + xn) * u3);
                    y = 0.5f * (2f * y0 + (-yp + y1) * u + (2f * yp - 5f * y0 + 4f * y1 - yn) * u2 + (-yp + 3f * y0 - 3f * y1 + yn) * u3);
                    vx = 0.5f * ((-xp + x1) + 2f * (2f * xp - 5f * x0 + 4f * x1 - xn) * u + 3f * (-xp + 3f * x0 - 3f * x1 + xn) * u2);   // eğrinin teğeti: dairenin tam o anda gittiği yön
                    vy = 0.5f * ((-yp + y1) + 2f * (2f * yp - 5f * y0 + 4f * y1 - yn) * u + 3f * (-yp + 3f * y0 - 3f * y1 + yn) * u2);
                }
                if (id == nextHolder) nhDist = Mathf.Sqrt((x - bx) * (x - bx) + (y - by) * (y - by));
                if (mirror) { x = (float)MatchSim.L - x; y = (float)MatchSim.W - y; }
                a.X = x / (float)MatchSim.L * 100f; a.Y = y / (float)MatchSim.W * 100f;
                float dx = x1 - x0, dy = y1 - y0;   // kesilmiş bölümde 0: kimse kıpırdamaz, ok söner
                if (mirror) { dx = -dx; dy = -dy; vx = -vx; vy = -vy; }
                a.VX = vx; a.VY = vy;
                // yön yumuşatma: adım farkı her yarım saniyede sıçrar; ok 0,35 sn zaman sabitiyle yeni yöne döner (ani 180° çevrilme ve titreme yok)
                float k = dt >= 5 ? 1f : 1f - (float)Math.Exp(-Math.Max(0, dt) / 0.35);
                a.SX += (dx - a.SX) * k; a.SY += (dy - a.SY) * k;
                float d = Mathf.Sqrt(a.SX * a.SX + a.SY * a.SY);
                a.Moving = a.Moving ? d > 0.20f : d > 0.35f;   // adımda 0,35 m'den çok (≈ 0,7 m/s) → ok; 0,20'nin altına inince söner (titremesin)
                if (a.Moving && d > 0.001f) { a.DX = a.SX / (float)MatchSim.L * 100f / d; a.DY = a.SY / (float)MatchSim.W * 100f / d; }
            }
            // Çarpma iki örnek arasındaysa önce gerçek temas noktasına, sonra sekmeye git.
            var hit = next?.Impact;
            if (hit != null && hit.Arrival > f.T && hit.Arrival <= next.T)
            {
                bool inbound = t <= hit.Arrival;
                float part = Mathf.Clamp01((float)(inbound ? (t - f.T) / (hit.Arrival - f.T)
                    : (t - hit.Arrival) / Math.Max(1e-8, next.T - hit.Arrival)));
                float cx = (float)hit.ContactX, cy = (float)hit.ContactY, cz = (float)hit.ContactZ;
                bx = inbound ? Mathf.Lerp(f.BallX, cx, part) : Mathf.Lerp(cx, next.BallX, part);
                by = inbound ? Mathf.Lerp(f.BallY, cy, part) : Mathf.Lerp(cy, next.BallY, part);
                bz = inbound ? Mathf.Lerp(z0, cz, part) : Mathf.Lerp(cz, ShownZ(next), part);
            }
            // TOP DIŞARI ÇIKAR (yalnız görüntü): çizgiyi geçen top dışarı doğru gitmeyi sürdürür, kenarda kaybolur, yerine konunca yeniden görünür (OutFlight)
            BallHidden = false; bool outFly = OutFlight(t, out float ofx, out float ofy, out float ofz, out bool ofHide);
            if (outFly) { bx = ofx; by = ofy; bz = ofz; BallHidden = ofHide; }
            if (mirror) { bx = (float)MatchSim.L - bx; by = (float)MatchSim.W - by; }
            float bxp = bx / (float)MatchSim.L * 100f, byp = by / (float)MatchSim.W * 100f; BallLift = Mathf.Clamp01(bz / 4.5f);
            // AYAKTAKİ TOP EKRANDA KOŞU YÖNÜNÜN ÖNÜNDE — karar, yalnız görüntü (motorun top yeri, pas / hat hesapları değişmez): top, topu tutanın 1,4 m önünde, dairenin O ANDAKİ hareket yönünde
            // (eğrinin teğeti: Actor.VX / VY) ve güçlü ayağının yanına FootAngle° kaymış çizilir; yön DirTau zaman sabitiyle izlenir (en çok MaxSwing m/s) — düz koşuda top koşu yönünden FootAngle°,
            // dönerek koşarken en çok 20–30° yanda kalır. Duran oyuncuda (RunOff'un altı) top olduğu yanda kalır: eşik geçilince yön sıçramaz; topu dururken alan oyuncuda ve kalecide hücum yönündedir.
            // Yön vektörü normalleştirilmeden izlenir: oyuncu ters yöne dönünce top çevresinde dolanmaz, ayağının dibinden geçip yeni yönün önüne çıkar (topla dönüş).
            int effHolder = f.Holder >= 0 ? f.Holder : early;   // topu tutan: karedeki ya da sahipsiz topa bu kare içinde değmiş olan
            Actor ha = null; bool held = effHolder >= 0 && Actors.TryGetValue(effHolder, out ha) && ha.OnPitch;
            if (held)
            {
                if (_teamOf == null)
                {
                    _teamOf = new Dictionary<int, int>(); _footOf = new Dictionary<int, int>(); _gkIds = new HashSet<int>();
                    var world = GameBootstrap.Instance != null ? GameBootstrap.Instance.World : null;
                    for (int tm = 0; tm < 2; tm++)
                        foreach (var lp in _sim.Live(tm))
                        {
                            _teamOf[lp.PlayerId] = tm; if (lp.Gk) _gkIds.Add(lp.PlayerId);
                            var pl = world != null ? world.GetPlayer(lp.PlayerId) : null;
                            _footOf[lp.PlayerId] = pl != null && pl.PreferredFoot == SuperLig.Core.Model.Foot.Left ? -1 : 1;
                        }
                }
                int team = _teamOf.TryGetValue(effHolder, out var tt) ? tt : 0;
                float ax = (team == 0 ? 1f : -1f) * (mirror ? -1f : 1f);   // hücum yönü: ekranda ev sahibi ilk yarı sağa hücum eder
                bool fresh = effHolder != _drawHolder || dt >= 5;   // topu yeni alan: yön anında (eski tutanın yönü kalmasın)
                float stepSec = next != null && next.T > f.T ? (float)(next.T - f.T) : 0.5f;
                float vm = Mathf.Sqrt(ha.VX * ha.VX + ha.VY * ha.VY), sp = vm / stepSec;   // dairenin o andaki hızı (m / adım, m/s)
                bool gk = _gkIds.Contains(effHolder);
                if (fresh) _hdRun = false;
                _hdRun = !gk && vm > 0.001f && (_hdRun ? sp > RunOff : sp > RunOn);
                float tx, ty;
                if (_hdRun)
                {   // koşuyor: koşu yönü, güçlü ayağın yanına FootAngle° (ekranda y aşağı doğrudur: (−hy, hx) koşu yönünün sağıdır)
                    float hx = ha.VX / vm, hy = ha.VY / vm; int side = _footOf.TryGetValue(effHolder, out var fs) ? fs : 1;
                    float ca = Mathf.Cos(FootAngle * Mathf.Deg2Rad), sa = Mathf.Sin(FootAngle * Mathf.Deg2Rad) * side;
                    tx = hx * ca - hy * sa; ty = hy * ca + hx * sa;
                }
                else
                {   // duruyor: top olduğu yanda kalır (uzaklığı 1,4 m'ye döner); topu dururken alan ve kaleci: hücum yönü
                    float hl0 = Mathf.Sqrt(_hdx * _hdx + _hdy * _hdy);
                    if (fresh || gk || hl0 < 0.2f) { tx = ax; ty = 0f; } else { tx = _hdx / hl0; ty = _hdy / hl0; }
                }
                // VURUŞA HAZIRLIK: AimSec içinde vuracaksa top VURACAĞI yana geçer (oyuncu ile hedefin arasına; bulunduğu yerden oraya düz, yumuşak başlayıp yumuşak durarak — vuruş anında tam yerinde).
                // Geri pasta top ayağın dibinden geçip oyuncunun arkasına, çapraz şutta çaprazına gelir: top vuruş yönünde oyuncunun önünden çıkar. O ana kadar top koşu yönünün önündedir.
                double tk = 0; float kx = 0f, ky = 0f;
                bool aim = f.Holder == effHolder && KickAhead(_sim.FrameIndexAfter(t) - 1, effHolder, out tk, out kx, out ky) && tk - t <= AimSec;
                if (aim)
                {
                    if (mirror) { kx = -kx; ky = -ky; }
                    if (fresh || _aimHolder != effHolder || Math.Abs(_aimTk - tk) > 1e-6) { _aimHolder = effHolder; _aimTk = tk; _aimT0 = t; _aimFx = fresh ? kx : _hdx; _aimFy = fresh ? ky : _hdy; }
                    float q = tk <= _aimT0 ? 1f : Mathf.Clamp01((float)((t - _aimT0) / (tk - _aimT0))), sq = q * q * (3f - 2f * q);
                    _hdx = _aimFx + (kx - _aimFx) * sq; _hdy = _aimFy + (ky - _aimFy) * sq;
                }
                else
                {
                    _aimHolder = -1;
                    if (fresh) { _hdx = tx; _hdy = ty; }
                    else
                    {
                        float dts = (float)Math.Max(0, dt), kd = 1f - (float)Math.Exp(-dts / DirTau);
                        float ex = (tx - _hdx) * kd, ey = (ty - _hdy) * kd, el = Mathf.Sqrt(ex * ex + ey * ey), cap = MaxSwing / HeldDist * dts;   // büyük dönüşte (ters yöne koşu) top en çok MaxSwing m/s kayar: savrulmaz
                        if (el > cap && el > 0.0001f) { ex *= cap / el; ey *= cap / el; }
                        _hdx += ex; _hdy += ey;
                    }
                }
                bxp = ha.X + _hdx * HeldDist / (float)MatchSim.L * 100f; byp = ha.Y + _hdy * HeldDist / (float)MatchSim.W * 100f; if (early < 0) BallLift = 0f;   // kare içinde değilen top (early): yükseklik kare sonuna kadar inmeyi sürdürür (seken top birden yere yapışmaz)
            }
            // Geçiş: top ayağa geldi / ayaktan çıktı / tutan değişti → çizilen yer ile yeni hesaplanan yer arasındaki fark 0,3 sn'de erir (alışta varış noktasından ayağın önüne kayar; sıçrama yok); vuruşta uçuşun sonuna kadar (aşağıda).
            // 4 m'den büyük fark (ölü top taşınması, devre arası aynalama) karıştırılmaz.
            int hNow = held ? effHolder : -1;
            if (hNow != _drawHolder && _hasLast && dt < 5 && dt >= 0)
            {
                float ox = (_lastBxp - bxp) * (float)MatchSim.L / 100f, oy = (_lastByp - byp) * (float)MatchSim.W / 100f;
                if (ox * ox + oy * oy <= MaxBlendM * MaxBlendM)
                {
                    _offX = _lastBxp - bxp; _offY = _lastByp - byp; _offT0 = t; _offDur = BlendSec;
                    // VURUŞ (top ayaktan uçuşa çıktı) — karar: fark uçuşun SONUNA kadar eşit eşit erir → top çizildiği yerden varış noktasına DÜMDÜZ gider (0,3 sn'de erirken yolun başında kıvrım oluyordu)
                    if (hNow < 0 && _drawHolder >= 0 && f.BallState == 1) { float fl = (float)(FlightEnd(t) - t); if (fl > BlendSec) _offDur = fl; }
                    _offUntil = t + _offDur;
                }
                else _offUntil = -1;
            }
            _drawHolder = hNow;
            if (t >= _offT0 && t < _offUntil) { float wo = 1f - (float)((t - _offT0) / _offDur); bxp += _offX * wo; byp += _offY * wo; }
            _lastBxp = bxp; _lastByp = byp; _hasLast = true;
            BallX = bxp; BallY = byp;
            if (outFly && !BallHidden)
            {   // geçiş payı çizilen yeri kaydırmış olabilir: görselin kenarını geçen top görünmez
                float omx = bxp / 100f * (float)MatchSim.L, omy = byp / 100f * (float)MatchSim.W;
                BallHidden = Mathf.Max(-omx, omx - (float)MatchSim.L) > OutEndM || Mathf.Max(-omy, omy - (float)MatchSim.W) > OutSideM;
            }
            // son dokunan: topa vuran (pas, orta, şut, uzaklaştırma — gelişine vuran da) ya da pası kesen 1,2 sn kırmızı kalır — kimin nereye vurduğu okunur; top yeni birine değince o alır
            if (f.Kicker >= 0 || f.Intercept >= 0) { _lastTouch = f.Kicker >= 0 ? f.Kicker : f.Intercept; _lastTouchUntil = f.T + 1.2; }
            Holder = early >= 0 ? early : nextHolder >= 0 && nhDist < 2.0f ? nextHolder : f.Holder >= 0 ? f.Holder : t < _lastTouchUntil ? _lastTouch : -1;   // yalnız topu gerçekten tutan (havadaki pasın alıcısı işaretlenmez: pas yolda kesilebilir); top ayağına değdiği anda — kareler arasında — kırmızıya döner
            foreach (var a in Actors.Values) a.Active = a.OnPitch && a.Id == Holder;
        }
    }
}
