using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        private enum BallState { Held, Flight, Loose, Dead }

        private sealed class Ball
        {
            public BallState State = BallState.Dead; public double X = L / 2, Y = W / 2, Z, VX, VY; public PS Holder; public int LastTeam;
            public double CrossBend;
            public PS PressedBy; // Açık oyun pası çıktığında gerçekten baskı yapan rakip.
            public double FX0, FY0, FX1, FY1, FT0, FT1, PX, PY, VZ; /* VZ: boşta topun düşey hızı (sekme) */ public double Extra, RollVs; /* MatchBallRoll — Extra: boşa giden yerden pasın henüz sönmemiş fazla hızı (m/sn, top hızı çarpanlı; topun hızının içindedir); RollVs: bu topta yavaşlamanın azalmaya başladığı hız (çarpanlı; 0: sabit yavaşlama) */ public double RollDecel = 3.0; /* sahipsiz topun yerdeki yavaşlaması (m/sn²; top başına kura — GameConfig.MatchBallRollDecel) */ public bool Lofted, IsShot, IsCross, Chip, Switch, Central, Rushed, Throw, PassFlight; /* Throw: taç atışı — elden, alçak yay (çıkış 1,95 m), ofsayt yok, kısa taçta (15 m altı) hava düellosu değil kontrol */ public HashSet<PS> Rolled = new HashSet<PS>(); public PS Receiver, Passer; public ShotOutcome Outcome; public ChanceType Chance; public PS Assist; public double DeliveryMul = 1; /* ortanın kalitesi: bu ortadan / kornerden vurulan kafanın xG çarpanı — korner tehlikesi, ters ayakla orta (Cross kurar, Xg okur) */ public byte FootTag; public PS FootTagBy; public double FootTagAt; /* ölçüm (Diag): bu vuruşun ayak sınıfı — 1 / 2 stoper kendi / ters tarafında pas, 3 / 4 kendi / ters ayakla açık oyun ortası (DbgFoot) */
        }

        /// <summary>Top hızı çarpanı (GameConfig.MatchBallSpeed; ≤ 0 → 1): bütün uçuşlar ve serbest top bu kat hızlı (aynı yol, süre / k).</summary>
        private double BallK => _c.MatchBallSpeed > 0 ? _c.MatchBallSpeed : 1.0;
        /// <summary>Pas okuma payı: top MatchBallSpeed kat hızlı gider, savunmacının bacağı aynı kalır — top ona varana kadar geçen sürenin (k − 1) × MatchBallRead katı kadar daha yol almış sayılır
        /// (1 = hızlanan topun savunmadan aldığı sürenin tamamı geri verilir: kesme geometrisi top hızı 1 iken neyse o; 0 = pay yok). Kesme denetimi (FlightResolve) ve pasçının hat tahmini aynı payı kullanır.</summary>
        private double ReadK => Math.Max(0, _c.MatchBallRead) * (BallK - 1);

        /// <summary>Açığa seken top (kazanılan müdahale / kesilen pas ayağa alınamadıysa): rastgele yöne, MatchLooseSquirt m/sn — topun boşa düştüğü okunur (eskiden kazananın hücum yönüne 2–4 m/sn yuvarlanıyor,
        /// oyuncu 1–2 sn peşinden koşarken "topu uzaktan sürüyor" gibi görünüyordu).</summary>
        private (double vx, double vy) Squirt() { double a = Rnd() * 2 * Math.PI, s = Range(_c.MatchLooseSquirt, 3); return (DMath.Cos(a) * s, DMath.Sin(a) * s); }

        // =====================================================================
        // Top
        // =====================================================================
        private void UpdateBall()
        {
            switch (_b.State)
            {
                case BallState.Held:
                    if (_b.Holder == null || !_b.Holder.OnPitch) { Loose(_b.X, _b.Y, 0, 0, _b.LastTeam); break; }
                    // Önceki adım sonunda top zaten yerleştirildi. Sürüş yalnız hareketten sonra ilerler.
                    if (!_b.Holder.Carrying) SyncBallPosition();
                    break;
                case BallState.Flight: FlightTick(); break;
                case BallState.Loose:
                    LooseMove(Dt);
                    TryLoosePickup();
                    break;
                case BallState.Dead:
                    NetBallTravel();   // gol: top ağın içinde seker ve durur
                    if (_pendingKickOff)
                    {
                        // gol sonrası: sevinç bitince herkes santra yerine YÜRÜR (top da ortaya taşınır); herkes yerine varınca ya da en geç 20 sn sonra başlama vuruşu — ışınlanma yok
                        if (!_kickOffWalk) { if (_tm >= _restartAt) BeginKickOffWalk(_restartTeam); }
                        else { DeadBallTravel(); if (_tm >= _walkUntil || _all.All(p => !p.OnPitch || Dist(p.X, p.Y, Gx(p.Team, p.KX), Gy(p.Team, p.KY)) < 1.5)) { _pendingKickOff = _kickOffWalk = false; SetKickOff(_restartTeam, false);
                            _goalWaitEnd = _tm + Math.Max(0, _c.MatchDeadGoal);
                            if (_c.MatchDeadGoal > 0) { double w0 = _restartAt - _tm; _wasteFrom = _tm; _wasteUntil = _tm + _c.MatchDeadGoal + Math.Max(0, w0 - 3.0); _restartAt += _c.MatchDeadGoal; } } }   // gol sonrası: herkes santra yerine dönünce, vuruştan önce geçen gerçek süre (GameConfig.MatchDeadGoal; ekranda hızlı sarılır, son 3 sn olağan hızda)
                        break;
                    }
                    if (_restart == Restart.Penalty) { PenaltyTick(); break; }   // penaltı: diziliş, vurucunun gelişi, gerilme ve vuruş (kendi akışı)
                    if (_restart != Restart.None)
                    {
                        if (_restart == Restart.FreeKick && _wall.Count > 0) { bool gone = false; foreach (var w in _wall) if (!w.OnPitch) { gone = true; break; } if (gone) RebuildWall(); }
                        DeadBallTravel();
                        // vuruş, vurucu topun 2,5 m'sine gelince (en çok 5 sn ek bekleme): uzaktaki vurucu topa ışınlanmaz, koşarak gelir
                        bool takerReady = _restart == Restart.KickOff || _taker == null || !_taker.OnPitch || Dist(_taker.X, _taker.Y, _restartX, _restartY) < 2.5;
                        if (_restart == Restart.GoalKick && _gkReadyAt < 0 && takerReady && _tm >= _deadEnd) _gkReadyAt = _tm;   // kale vuruşu: top yerinde, kaleci başında — hazırlık başlar
                        if (_restart == Restart.GoalKick && _gkReadyAt >= 0)
                        {
                            double kickAt = _gkReadyAt + _gkHold;
                            if (_gkExtra > 0.05 && _wasteUntil < kickAt) { _wasteFrom = kickAt; _wasteUntil = kickAt + _gkExtra; }   // zaman geçirmenin fazlası hazırlıktan sonra (ekranda hızlı)
                            if (_tm >= kickAt + _gkExtra) ExecuteRestart();
                        }
                        else if (_tm >= _restartAt && (takerReady && SetPieceReady() || _tm >= _restartAt + 5.0 + (_restart == Restart.GoalKick ? _gkHold + _gkExtra : 0))) ExecuteRestart();   // baraj sıraya girmeden / adam tutanlar yerine gelmeden vuruş yapılmaz (aynı 5 sn üst sınırla)
                    }
                    break;
            }
        }

        /// <summary>Sahipsiz topun dt saniyelik hareketi: yuvarlanma, sekme, yavaşlama (oyun dışı ve alma denetimi çağıranda). Tam adımda (Dt) ve boşa inen topun indiği adımın kalanında (FlightResolve → _landRem) kullanılır.</summary>
        private void FreeMotion(double dt)
        {
            double k2 = BallK * BallK, g = 9.81 * k2;   // top hızı çarpanı: hız Loose'ta × k, yavaşlama ve yer çekimi × k² → aynı yol, süre / k
            // sekme: havadan gelen top yere çarpıp %55 ile yeniden havalanır (iniş hızı 2 m/s'nin altındaysa yerde kalır), her sekmede alçalır. Yere çarpma anı adımın içinde çözümlenir:
            // yer çekimi yalnız havada geçen süre için uygulanır — adım sonundaki hızla sekme hesaplansaydı top 0,5 m'lik sonsuz bir sekmeye girip saniyelerce yavaşlamadan yuvarlanıyordu
            bool airborne = _b.Z > 0 || _b.VZ > 0.1 * BallK || _b.VZ < -2.0 * BallK; double tRem = dt, tAir = 0;
            while (airborne && tRem > 1e-6)
            {
                double tHit = (_b.VZ + Math.Sqrt(_b.VZ * _b.VZ + 2 * g * Math.Max(0, _b.Z))) / g;   // yere çarpma anı (z + vz·t − ½·g·t² = 0)
                if (tHit > tRem) { _b.Z += _b.VZ * tRem - 0.5 * g * tRem * tRem; _b.VZ -= g * tRem; tAir += tRem; tRem = 0; }
                else { double vHit = _b.VZ - g * tHit; tAir += tHit; tRem -= tHit; _b.Z = 0; _b.VZ = vHit < -2.0 * BallK ? -vHit * 0.55 : 0; airborne = _b.VZ > 0.1 * BallK; }
            }
            if (_b.Z < 0) _b.Z = 0;
            double sp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY);
            if (sp <= 0) return;
            if (RollOn)
            {   // yuvarlanma kuralı (MatchBallRoll): havadaki bölüm eskisi gibi, yerdeki bölüm alt adımlarla
                double ex = Math.Min(_b.Extra, sp), roll = sp - ex, way = 0;
                if (tAir > 0) { double el = Math.Min(tAir, roll / (0.6 * k2)), nx = Math.Max(0, roll - el * 0.6 * k2); way += 0.5 * (roll + nx) * el + ex * tAir; roll = nx; }
                way += RollAdvance(ref roll, ref ex, dt - tAir);
                _b.X += _b.VX * (way / sp); _b.Y += _b.VY * (way / sp);
                double ns = roll + ex; _b.VX *= ns / sp; _b.VY *= ns / sp; _b.Extra = ex;
                return;
            }
            // Önce havadaki, sonra yerdeki bölümü hız azalışıyla birlikte hesapla.
            // Adım içinde duran top, oyuncunun kovaladığı v²/(2a) noktasını geçmemeli.
            double speed = sp;
            double Segment(double seconds, double decel)
            {
                if (seconds <= 0 || speed <= 0) return 0;
                double elapsed = decel > 0 ? Math.Min(seconds, speed / decel) : seconds;
                double next = Math.Max(0, speed - elapsed * decel);
                double distance = 0.5 * (speed + next) * elapsed;
                speed = next;
                return distance;
            }
            double travel = Segment(tAir, 0.6 * k2) + Segment(dt - tAir, _b.RollDecel * k2);
            _b.X += _b.VX * (travel / sp); _b.Y += _b.VY * (travel / sp);
            _b.VX *= speed / sp; _b.VY *= speed / sp;
        }

        /// <summary>YUVARLANMA — karar (MatchBallRoll {eşik, pay, artık, sönme}): yerdeki sahipsiz top sabit frenle bir anda durmaz. Hızı eşiğin üstündeyken eskisi gibi yavaşlar (RollDecel); eşiğin
        /// (min([0], [1] × sahipsiz kaldığı andaki hızı) m/sn) altına inince yavaşlaması hızıyla orantılı küçülür (RollDecel × hız / eşik + [2]) — top ağır ağır yuvarlanmayı sürdürür, saniyeler sonra durur.
        /// Boşa giden yerden pas hedefinde bir anda yavaşlamaz: MatchLooseKeep ile kesilen hız "fazla hız" (Extra) olarak topta kalır ve [3] sn'de söner. [0] = 0: kural kapalı.</summary>
        private bool RollOn => _c.MatchBallRoll[0] > 0;
        /// <summary>Yerdeki sahipsiz topun h sn'lik alt adımı. roll: yuvarlanma hızı, extra: fazla hız (ikisi de top hızı çarpanlı m/sn). Dönen: gidilen yol. Yalnız dört işlem — iki bilgisayarda aynı sonuç.</summary>
        private double RollStep(ref double roll, ref double extra, double h)
        {
            double k = BallK, d = _b.RollDecel * k * k, vs = _b.RollVs, r0 = roll, e0 = extra;
            if (vs < 1e-6) roll = Math.Max(0, r0 - d * h);
            else if (r0 > vs) roll = Math.Max(vs, r0 - d * h);
            else { roll = (r0 - _c.MatchBallRoll[2] * k * k * h) / (1 + d / vs * h); if (roll < 0) roll = 0; }
            double tau = _c.MatchBallRoll[3] / k;
            extra = tau > 1e-6 && e0 > 0 ? e0 / (1 + h / tau) : 0; if (extra < 0.02 * k) extra = 0;
            return 0.5 * (r0 + roll + e0 + extra) * h;
        }
        private double RollAdvance(ref double roll, ref double extra, double seconds)
        {
            if (seconds <= 1e-9 || roll + extra <= 0) return 0;
            int n = (int)Math.Ceiling(seconds / 0.1 - 1e-9); if (n < 1) n = 1;
            double h = seconds / n, way = 0;
            for (int i = 0; i < n && roll + extra > 0; i++) way += RollStep(ref roll, ref extra, h);
            return way;
        }
        /// <summary>Sahipsiz topun yerde, şimdiki hızıyla, verilen sürede gideceği yol (durursa durduğu yere kadar). Yalnız RollOn iken kullanılır.</summary>
        private double LooseTravel(double seconds)
        {
            double sp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY), ex = Math.Min(_b.Extra, sp), roll = sp - ex;
            return RollAdvance(ref roll, ref ex, seconds);
        }

        // Ayaktaki topun motor koordinatları. Ekrandaki daire düzeltmesi ayrı kalır.
        private void HeldBallDir(PS h, out double ux, out double uy)
        {
            double vl = Math.Sqrt(h.VX * h.VX + h.VY * h.VY);
            if (h.Gk || vl < 0.5) { ux = h.Team == 0 ? 1 : -1; uy = 0; return; }
            ux = h.VX / vl; uy = h.VY / vl;
        }
        private static double ReceivingSide(PS p, double fromX, double fromY)
        {
            double dx = fromX - p.X, dy = fromY - p.Y;
            double fx = p.FaceX, fy = p.FaceY;
            if (fx == 0 && fy == 0) fx = p.Team == 0 ? 1 : -1;
            return (fx * dy - fy * dx) / Math.Max(1, Math.Sqrt((fx * fx + fy * fy) * (dx * dx + dy * dy)));
        }

        // Karşıdan gelen top gövdenin önünde görülür. Arkadan ve yandan
        // gelen sert toplarda görüş ve ayağı hazırlama süresi azalır.
        private double IncomingTurn(PS p)
        {
            double dx = _b.FX0 - _b.FX1, dy = _b.FY0 - _b.FY1;
            double fx = p.FaceX, fy = p.FaceY;
            double norm = Math.Sqrt((dx * dx + dy * dy) * (fx * fx + fy * fy));
            return norm < 0.01 ? 0 : Clamp(0.5 - 0.5 * (dx * fx + dy * fy) / norm, 0, 1);
        }

        private void FirstContact(PS p)
        {
            double quality = Clamp((0.65 * p.A.Fm(Attr.FirstTouch) + 0.25 * p.A.Fm(Attr.Technique)
                + 0.10 * p.A.Fm(Attr.Balance) - 1) / 19, 0, 1);
            double spill = Clamp(p.HeavyTouch, 0, 1);
            double ix = _b.FX1 - _b.FX0, iy = _b.FY1 - _b.FY0;
            double len = Math.Max(0.1, Math.Sqrt(ix * ix + iy * iy));
            double pace = Clamp(len / Math.Max(0.1, _b.FT1 - _b.FT0) / 24, 0, 1);
            double speed = Dist(p.VX, p.VY, 0, 0);
            double ux = speed > 1.5 ? p.VX / speed : p.FaceX;
            double uy = speed > 1.5 ? p.VY / speed : p.FaceY;
            if (ux == 0 && uy == 0) ux = p.Team == 0 ? 1 : -1;
            double incoming = Clamp(0.12 + 0.45 * (1 - quality) * pace + spill * 0.60, 0, 1);
            double dx = (1 - incoming) * ux + incoming * ix / len;
            double dy = (1 - incoming) * uy + incoming * iy / len;
            var rival = NearestOutfield(1 - p.Team, p.X, p.Y, 3.0);
            if (rival != null)
            {
                double away = quality * (1 - spill) / Math.Max(1, Dist(p, rival));
                dx += (p.X - rival.X) * away; dy += (p.Y - rival.Y) * away;
            }
            double gap = _c.MatchTouchGapBase + (1 - quality) * (_c.MatchTouchGapSkill + _c.MatchTouchGapPace * pace) + spill * _c.MatchTouchGapHeavy;
            double adjustment = (1 - quality) * pace * (0.6 * IncomingTurn(p) + 0.4 * ClosingPressure(p));
            gap += _c.MatchTouchGapPace * adjustment;
            double scale = gap / Math.Max(0.25, Math.Sqrt(dx * dx + dy * dy));
            p.TouchX = dx * scale; p.TouchY = dy * scale;
            // Temiz gelen yer pasını önceden gördüğü açık koridora tek dokunuşla
            // aktarabilir. Seçim ve uygulama yine normal karar ve pas sürecinde.
            if (spill < 0.25 && !_b.Lofted && !_b.Chip && !_b.Throw
                && (CounterPlan(p.Team) && CounterActive(p.Team) || rival != null && ClosingPressure(p) >= 0.30)
                && CanRelay(p, quality, pace))
                p.NextDecision = _tm;
            // Kafa vuruşu ve vole daha önce çözülür. Yüksek topun ayağa
            // indirilmesinde normal ilk kontrol süresi atlanamaz.
            bool instant = !_b.Lofted && !_b.Chip && p.NextDecision <= _tm && spill < 0.4;
            double settle = instant ? 0 : _c.MatchTouchSettleBase + (1 - quality) * (_c.MatchTouchSettleSkill + _c.MatchTouchSettlePace * pace) + _c.MatchTouchSettleHeavy * spill;
            if (!instant) settle += _c.MatchTouchSettlePace * adjustment + RhythmGap(p) * (0.045 + 0.075 * pace + (rival != null ? 0.05 : 0));
            p.ControlUntil = _tm + settle;
            // Kontrollü ilk dokunuştan sonra aynı boşluğa adım at. Savunmacı oyundan düşmüş sayılmaz.
            if (rival != null && !instant && !p.Committed && _tm >= p.RunOnUntil && spill < 0.4
                && Gx(p.Team, p.X) < 84 && p.NextDecision > _tm + Dt)
            {
                double norm = Math.Max(0.1, Dist(0, 0, p.TouchX, p.TouchY));
                double x = p.X + 2.5 * p.TouchX / norm, y = p.Y + 2.5 * p.TouchY / norm;
                double clearance = PredictedRoom(_t[1 - p.Team], x, y, 0.6);
                if (x > 2 && x < L - 2 && y > 1 && y < W - 1 && clearance > Dist(p, rival) + 0.35
                    && Nearest(p.Team, x, y, 1.6) == null)
                {
                    double weight = quality * (1 - spill) * Clamp((3 - Dist(p, rival)) / 1.5, 0, 1);
                    p.TX += weight * (x - p.TX);
                    p.TY += weight * (y - p.TY);
                }
            }
            p.NextDecision = Math.Max(p.ControlUntil, p.NextDecision + (instant ? 0 : 0.32 * (0.55 - quality) + 0.35 * spill));
        }

        private void SyncBallPosition()
        {
            if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.OnPitch)
            {
                var h = _b.Holder; HeldBallDir(h, out double ux, out double uy);
                if (h.Throwing) { _b.X = Clamp(h.X, 0.2, L - 0.2); _b.Y = Clamp(h.Y, 0.2, W - 0.2); _b.Z = ThrowRelease; return; }
                if (!h.Gk && h.ReceivedFrom >= 0 && (_tm < h.ControlUntil || _tm == h.ReceivedAt))
                {
                    _b.X = Clamp(h.X + h.TouchX, 0.2, L - 0.2);
                    _b.Y = Clamp(h.Y + h.TouchY, 0.2, W - 0.2);
                    _b.Z = 0;
                    return;
                }
                if (h.Carrying && !h.Gk && _restart == Restart.None)
                {
                    DribbleBall(h, ux, uy);
                    return;
                }
                _b.X = Clamp(h.X + ux * 1.4, 0.2, L - 0.2); _b.Y = Clamp(h.Y + uy * 1.4, 0.2, W - 0.2); _b.Z = 0;
            }
            else if (_b.State == BallState.Flight && (_kick || _b.Throw && _b.FT0 == _tm))
            {
                _b.X = _b.FX0; _b.Y = _b.FY0; _b.Z = _b.Throw ? ThrowRelease : _b.IsShot && _shot != null ? _shot.Intent.Z : 0;
            }
        }

        /// <summary>Ölü top yol üstünde ilerler (kilometre taşları arası doğrusal).</summary>
        private void DeadBallTravel()
        {
            if (_deadPath.Count < 2) return;
            var last = _deadPath[_deadPath.Count - 1];
            if (_tm >= last.t) { _b.X = last.x; _b.Y = last.y; return; }
            for (int i = 1; i < _deadPath.Count; i++)
            {
                var a = _deadPath[i - 1]; var b = _deadPath[i];
                if (_tm > b.t) continue;
                double u = b.t <= a.t ? 1 : Clamp((_tm - a.t) / (b.t - a.t), 0, 1);
                _b.X = a.x + (b.x - a.x) * u; _b.Y = a.y + (b.y - a.y) * u; return;
            }
        }

        private double _segX0, _segY0, _segU0, _segU; private bool _flightPending;
        private double _landRem;   // boşa inen topun, indiği adımda yuvarlanacağı kalan süre (sn; FlightResolve yazar, Step kullanır)
        /// <summary>Uçuştaki top ilerletilir; kesme ve varış oyuncular hareket ettikten sonra çözülür (<see cref="FlightResolve"/>): rakibin topla kesişmesi, ekranın da gösterdiği gibi, adım başı → adım sonu doğrusal yolunda aranır.</summary>
        private void FlightTick()
        {
            double u = _b.FT1 <= _b.FT0 ? 1 : Clamp((_tm - _b.FT0) / (_b.FT1 - _b.FT0), 0, 1);
            double u0 = _b.FT1 <= _b.FT0 ? 1 : Clamp((_tm - Dt - _b.FT0) / (_b.FT1 - _b.FT0), 0, 1);
            _segX0 = _b.FX0 + (_b.FX1 - _b.FX0) * u0; _segY0 = _b.FY0 + (_b.FY1 - _b.FY0) * u0;   // bir önceki adımdaki yer (pas çizgisi üstünde): top adımda 7 m gider, kesme topun geçtiği parçaya bakar
            _b.X = _b.FX0 + (_b.FX1 - _b.FX0) * u; _b.Y = _b.FY0 + (_b.FY1 - _b.FY0) * u;
            // Duran top ortasında ayak kavisi uçuşun iki ucunda sıfırdır. Müdahale de aynı yayı izler.
            if (_b.IsCross && _b.Lofted && _b.CrossBend != 0)
            {
                double dx = _b.FX1 - _b.FX0, dy = _b.FY1 - _b.FY0;
                double before = 4 * u0 * (1 - u0) * _b.CrossBend, now = 4 * u * (1 - u) * _b.CrossBend;
                _segX0 -= dy * before; _segY0 += dx * before;
                _b.X -= dy * now; _b.Y += dx * now;
            }
            _b.Z = FlightHeight(u);
            _segU0 = u0; _segU = u; _flightPending = true;
        }

        private const double ThrowRelease = 1.95;

        // z(u) = tepe − (a − (a+b)u)². Taç elden çıkar ve varışta zemine değer.
        // İniş eğimi aynı yayın türevidir. Böylece sekmede normal pas yüksekliği kullanılmaz.
        private double ThrowHeight(double u, out double landingSlope)
        {
            double length = Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1);
            double peak = Clamp(ThrowRelease + 0.002 * length * length, 2.05, 3.8);
            double a = Math.Sqrt(peak - ThrowRelease), b = Math.Sqrt(peak);
            landingSlope = 2 * b * (a + b);
            double offset = a - (a + b) * u;
            return Math.Max(0, peak - offset * offset);
        }

        private double FlightHeight(double u)
        {
            if (_b.Throw) return ThrowHeight(u, out _);
            if (_b.IsShot && _shot != null) return ShotHeight(u);
            double peak = _b.Lofted || _b.Chip ? ApexZ() : _b.IsShot ? 0.6 : 0.3;
            return peak * DMath.Sin(u * Math.PI);
        }

        private double ApexZ()
        {
            double d = Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1);
            return _b.Lofted ? Clamp(0.13 * d, 2.0, 5.0) : _b.Chip ? Clamp(0.10 * d, 2.2, 3.5) : 0;
        }

        // Arama alanı yalnız aday belirler. Adım sonu yerine topun
        // ulaştığı andaki oyuncu konumuyla teması doğrula.
        private bool CanMeetDelivery(PS p)
        {
            const double reach = 1.45;
            double after = Clamp((_tm - _b.FT1) / Dt, 0, 1);
            return Dist(p.X + (p.X0 - p.X) * after, p.Y + (p.Y0 - p.Y) * after, _b.X, _b.Y) <= reach;
        }

        private static double CushionFraction(double skill, double control, double roll)
        {
            double excess = Clamp((roll - control) / Math.Max(0.001, 1 - control), 0, 1);
            return (1 - excess) * Clamp(skill / 20, 0, 1);
        }

        // Koşuya çıkarılan pas alıcının ayağından geçip hedefte tekrar
        // aranmasın. İki hareketin aynı andaki en yakın noktasını kullan.
        private double ReceiverMeeting(BallPath path, double boundary)
        {
            var receiver = _b.Receiver;
            if (!_b.PassFlight || _b.Throw || _b.Chip || _b.Lofted || _b.IsCross ||
                receiver == null || receiver.Gk || !receiver.OnPitch || receiver.Team != _b.LastTeam ||
                _tm < receiver.BeatenUntil) return double.PositiveInfinity;
            double step = Clamp(path.Seconds / Dt, 0, 1);
            double x = receiver.X0 - path.X, y = receiver.Y0 - path.Y;
            double dx = path.DX - (receiver.X - receiver.X0) * step;
            double dy = path.DY - (receiver.Y - receiver.Y0) * step;
            double speed2 = dx * dx + dy * dy;
            if (speed2 < 1e-8) return double.PositiveInfinity;
            double u = (x * dx + y * dy) / speed2;
            if (u <= 0 || u >= 1 || u >= boundary || Dist(x, y, u * dx, u * dy) > 1.45)
                return double.PositiveInfinity;
            return u;
        }

        private void FlightResolve()
        {
            if (!_flightPending) return; _flightPending = false;
            if (_b.State != BallState.Flight) return;
            double u = _segU, px0 = _segX0, py0 = _segY0;
            if (_b.IsShot)
            {
                if (_shot != null) ResolveShotFlight(FlightPath());
                return;
            }
            // yerden pas rakibin içinden geçmez: topun bu adımda geçtiği çizgiye 1,2 m içinde olan rakibe top çarpar (MatchInterceptBody), 1,6 m'ye kadar uzanıp keser (MatchInterceptNear × savunma niteliği), 2,4 m'ye kadar son uzanış (MatchInterceptFar × nitelik); uzanan her rakip pas başına bir kez dener
            // savunmacının yeri pas okuma payıyla (ReadK) sayılır: top hızlandı diye pasın önüne geçme süresi kısalmaz
            var path = FlightPath();
            var boundary = FirstBoundary(path);
            double meeting = ReceiverMeeting(path, boundary.U);
            bool aerial = _b.Lofted || _b.Chip;
            if (!aerial || u > 0.5)
            {
                var att = _t[_b.LastTeam];
                double segment = Clamp((_segU - _segU0) * (_b.FT1 - _b.FT0) / Dt, 0, 1);
                foreach (var d in _t[1 - _b.LastTeam].Pitch)
                {
                    if (aerial && _b.Z > 1.6) break;
                    // Ceza alanına inen yüksek orta için tek müdahale kararı KeeperClaim'de verilir.
                    if (d.Gk && (!KeeperReady(d) || KeeperCross(d.Team))) continue;
                    // Öngörü oyuncunun koşusunu değiştirir. Temas anında iki cismi de
                    // aynı zaman kesitinde ölç, savunmacının gelecekteki yerini kullanma.
                    double svx = _b.X - px0, svy = _b.Y - py0;
                    double dvx = (d.X - d.X0) * segment, dvy = (d.Y - d.Y0) * segment;
                    double rx = svx - dvx, ry = svy - dvy, speed2 = rx * rx + ry * ry;
                    if (speed2 < 1e-8) continue;
                    double tp2 = ((d.X0 - px0) * rx + (d.Y0 - py0) * ry) / speed2;
                    if (tp2 < 0 || tp2 > 1) continue;
                    double dxT = d.X0 + dvx * tp2, dyT = d.Y0 + dvy * tp2;
                    if (tp2 >= boundary.U || tp2 > meeting) continue;
                    double dd = Dist(dxT, dyT, px0 + svx * tp2, py0 + svy * tp2);
                    if (dd > 2.4) continue;
                    if (Dist(dxT, dyT, _b.FX0, _b.FY0) < 1.0) continue;
                    // Adım sonundaki sıfır yükseklik, topun rakibin üzerinden geçtiği anı temsil etmez.
                    double contactU = _segU0 + (_segU - _segU0) * tp2;
                    double contactZ = aerial ? FlightHeight(contactU) : _b.Z;
                    if (aerial && (contactU < 0.5 || contactZ > 1.6)) continue;
                    // havadan ortada inişe yakın (1,6 m ve altı) savunmacının topa uzanması: 3 m içinde hücumcu varsa serbest kesme değil hava düellosu (varışta çözülür) — eskiden ceza sahasındaki ortaların %45'i düellosuz uzaklaştırılıyordu
                    if (_b.IsCross && _b.Lofted) { var na = Nearest(_b.LastTeam, dxT, dyT, 3.0); if (na != null && na != _b.Passer && !na.Gk) continue; }   // topun ÇIKIŞ noktasının üstündeki (1 m) presçi: top ayaktan yanından çıkar (perdeleme); 1 m'den uzaktaki her rakip hattın üstündeyse topa çarpar — LaneOpen aynı kuralla hattı kapalı sayar
                    if (_b.Receiver != null && Dist(d, _b.Receiver) < 2.0)
                    {
                        // alıcının dibindeki markajcı: alıcının hizasında ya da arkasındaysa kesmez (kontrol düellosu); pas hattında alıcının ÖNÜNDEYSE top ona çarpar
                        double fvx = _b.FX1 - _b.FX0, fvy = _b.FY1 - _b.FY0, fl = Math.Sqrt(fvx * fvx + fvy * fvy);
                        double sD = ((dxT - _b.FX0) * fvx + (dyT - _b.FY0) * fvy) / Math.Max(0.1, fl), sR = ((_b.Receiver.X - _b.FX0) * fvx + (_b.Receiver.Y - _b.FY0) * fvy) / Math.Max(0.1, fl);   // pas hattı boyunca konum
                        if (fl < 0.1 || sD >= sR - 0.8) continue;
                    }
                    bool body = dd < 1.2;   // top gövdesinden (daire yarıçapı 1,15 m) geçiyor: fiziksel engel — geçilmiş sayılsa da, daha önce uzanıp kaçırmış olsa da top ona çarpar
                    if (!body)
                    {
                        if (_tm < d.BeatenUntil || _b.Rolled.Contains(d)) continue;
                        _b.Rolled.Add(d);
                        if (Diag) { DbgIcpt[5]++; if (_t[d.Team].Antic.ContainsKey(d)) DbgIcpt[6]++; }
                    }
                    double q = MatchRatings.Logistic(0.13 * (Eff(d, d.Comp[(int)Comp.Defend]) - 10));
                    double p = body ? _c.MatchInterceptBody : dd < 1.6 ? _c.MatchInterceptNear * q : _c.MatchInterceptFar * q;   // gövdesine çarpar (1,2 m) · uzanır (1,6 m; savunma niteliği kadar) · son uzanış (2,4 m) — GameConfig
                    if (Rnd() < p)
                    {
                        if (Diag) { DbgIcpt[body ? 0 : dd < 1.6 ? 1 : 2]++; if (_t[d.Team].Antic.ContainsKey(d)) DbgIcpt[7]++; }
                        // TOP DEĞDİĞİ YERDEN SEKER (karar — Motor §6.2): kesme, topun bu adımda geçtiği parçanın savunmacıya en yakın noktasında olur; top oraya alınır — sekme, uzaklaştırma ve kapma oradan başlar.
                        // Adım sonundaki yerinde bırakılırsa (top adımda ≈ 9 m gider) top savunmacının metrelerce ilerisinde, boşlukta yön değiştirir. Zar çekmez.
                        _b.X = px0 + svx * tp2; _b.Y = py0 + svy * tp2; _b.Z = contactZ;
                        if (OffsideChallenge(d)) return;
                        DefenderContact(d, contactU * (_b.FT1 - _b.FT0), dd);
                        d.Rec.DuelsWon++; d.Rec.Points += 0.03; _t[d.Team].Stats.Interceptions++; if (_b.Passer != null) { _b.Passer.Rec.DuelsLost++; _b.Passer.Rec.Points -= 0.02; }
                        if (Diag) { double cd = Dist(_b.X, _b.Y, d.X, d.Y); System.Threading.Interlocked.Increment(ref DbgCut[0]); System.Threading.Interlocked.Add(ref DbgCut[1], (long)(cd * 100)); if (cd > 3) System.Threading.Interlocked.Increment(ref DbgCut[2]); if (cd > 5) System.Threading.Interlocked.Increment(ref DbgCut[3]); }
                        InterceptedPassReaction();
                    _intercept = d.P.Id; FlightEnd(3, -1, dd);
                        Emit(MatchEventType.Interception, att.Index, lane: LaneOf(att.Index, _b.Y), phase: PhaseOf(att.Index, _b.X), player: _b.Passer?.P.Id ?? -1, other: d.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"Intercepted by {Surname(d.P.Name)}" : "");
                        if (body) DefenderWon(d, 0.35, (d.Team == 0 ? 1 : -1) * 2.5 + Gauss() * 2.0, Gauss() * 3.0, 1);   /* gövdeye çarpan top rastgele seker */
                        else
                        {
                            var sq = Squirt(); DefenderWon(d, Range(_c.MatchInterceptKeep, 0.55), sq.vx, sq.vy, 1);
                        }   // uzanıp kesen çoğunlukla ayağına alır (MatchInterceptKeep); alamazsa top açığa seker
                        return;
                    }
                }
            }
            if (meeting < 1)
            {
                _b.FT1 = _b.FT0 + (path.U0 + meeting * path.DU) * (_b.FT1 - _b.FT0);
                _b.X = _b.FX1 = path.AtX(meeting);
                _b.Y = _b.FY1 = path.AtY(meeting);
                u = 1;
            }
            else if (boundary.Edge != Edge.None && MeetBackPass(path, boundary.U)) u = 1;
            else if (boundary.Edge != Edge.None)
            {
                FlightEnd(4, -1, -1);
                ResolveBoundary(path, boundary);
                if (_b.State == BallState.Loose)
                {
                    double remaining = (1 - boundary.U) * path.Seconds + Math.Max(0, _tm - _b.FT1);
                    LooseMove(Math.Min(Dt, remaining));
                }
                return;
            }
            if (u < 1) return;
            // varış: alıcı yakındaysa kontrol; havadan topta en yakın rakiple hava düellosu
            var r = _b.Receiver;
            if (r != null && r.Gk && !KeeperReady(r)) r = null;
            int defending = 1 - _b.LastTeam;
            double radius = _b.Lofted ? 3.0 : 2.6;
            var oppNear = Nearest(defending, _b.X, _b.Y, radius);
            if (oppNear != null && oppNear.Gk && (!KeeperReady(oppNear) || KeeperCross(defending)))
                oppNear = NearestOutfield(defending, _b.X, _b.Y, radius);
            // ortada topa en yakın hücumcu topa gider (adres olarak seçilen kafacı değil): ceza sahasındaki kim yakınsa o atlar — eskiden adres 3,2 m'den uzaktaysa yanındaki arkadaşı dururken top savunmacıya kalıyordu (ortaların %60'ı düellosuz uzaklaştırılıyordu)
            if (_b.IsCross && _b.LastTeam >= 0) { var nr = Nearest(_b.LastTeam, _b.X, _b.Y, 4.0); if (nr != null && !nr.Gk && nr != _b.Passer && (r == null || Dist(nr.X, nr.Y, _b.X, _b.Y) < Dist(r.X, r.Y, _b.X, _b.Y))) r = nr; }
            // hava düellosu: ortada her zaman; havadan pasta yalnızca rakip topa alıcı kadar yakınsa (1 m pay) — top önce alıcının ayağına düşüyorsa düello değil kontrol
            // Bekleyen ofsayt: pas ofsayttaki alıcıya ulaştı (topa oynayacak — hava topuna çıkacak ya da kontrol edecek): düdük
            if (_b.IsCross && _b.Lofted && r != null && !CanMeetDelivery(r) && !VolleyWindow(r)) r = null;
            if (OffsideChallenge(oppNear)) return;
            bool shortThrow = _b.Throw && Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1) < _c.MatchThrowAerialFrom;   // kısa taç (15 m altı) ayağa / göğse gelir: hava düellosu değil kontrol; uzun taç ceza sahasına kafa topu
            // KALECİ HAVA TOPUNDA (karar): kendi ceza sahasına havadan inen topun (orta, korner, uzun top, uzun taç) MatchKeeperClaimReach m içindeki kaleci topa ELİYLE çıkar — saha oyuncusu gibi kafa düellosuna
            // girmez (KeeperClaim: tutar, yumruklar ya da ıskalar). Iskalarsa top öteki oyuncular arasında çözülür (kaleci düelloda sayılmaz) ve kale bir süre boştur (FlapUntil).
            if (_b.Lofted && !shortThrow && _b.LastTeam >= 0 && _c.MatchKeeperClaimReach > 0)
            {
                var gkD = _t[1 - _b.LastTeam].Gk;
                if (gkD != null && CanClaim(gkD))
                {
                    if (OffsideChallenge(gkD) || KeeperClaim(gkD)) return;
                    oppNear = NearestOutfield(1 - _b.LastTeam, _b.X, _b.Y, 3.0);
                }
            }
            if (_b.IsCross && _b.Lofted && oppNear != null && !oppNear.Gk && !CanMeetDelivery(oppNear))
                oppNear = null;
            // Alçalan topla daha önce buluşabilen oyuncu uzaktan kafa düellosuna giremez.
            if (_b.IsCross && _b.Lofted && r != null && oppNear != null && !CanMeetDelivery(r))
                r = null;
            if (_b.Lofted && !shortThrow && r != null && r.OnPitch && Dist(r.X, r.Y, _b.X, _b.Y) < (_b.IsCross ? 4.0 : 3.2) && oppNear != null && (_b.IsCross || Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) < Dist(r.X, r.Y, _b.X, _b.Y) + 1.6))   // ortada hücumcu topa 4 m'den atlar (koşarak gelir)
            {
                if (OffsideInvolvement(r, false)) return;
                double pa = AerialChance(r, oppNear, _b.X, _b.Y, 0, (_b.IsCross ? (_b.Chance == ChanceType.Corner ? _c.MatchCornerAerialBias : 0.60) : 0.4));   // savunan hava topunda avantajlı (ortada: eşit oyuncuda hücumcu %35; kornerde koşarak gelen hücumcu %39 — 0,75 / 0,55'ti: ortaların yalnız %11'i şuta dönüyordu, gerçek ~%20)
                bool ok = Rnd() < pa; FlightEnd(ok ? 1 : 2, Dist(r.X, r.Y, _b.X, _b.Y), Dist(oppNear.X, oppNear.Y, _b.X, _b.Y));
                if (Diag && !_b.IsCross) { DbgDir[_b.LastTeam, 7]++; if (ok) DbgDir[_b.LastTeam, 8]++; }
                Emit(MatchEventType.LongBall, _b.LastTeam, lane: LaneOf(_b.LastTeam, _b.Y), phase: PhaseOf(_b.LastTeam, _b.X), player: r.P.Id, other: oppNear.P.Id, success: ok);
                if (ok) { r.Rec.DuelsWon++; oppNear.Rec.DuelsLost++; r.Rec.Points += 0.03; oppNear.Rec.Points -= 0.02; _t[_b.LastTeam].PassesOk++; if (Diag) DbgFootOk(); if (Diag) { if (_b.Rushed) DbgTempo[_b.LastTeam, 8]++; if (_b.Switch) DbgWidth[_b.LastTeam, 4]++; if (_b.Central) DbgWidth[_b.LastTeam, 9]++; } if (KeepFrames) PassLog.Add(((float)_tm, (byte)_b.LastTeam, true)); if (_b.IsCross) { _aerialLoser = oppNear; bool headed = HeaderChance(r); _aerialLoser = null; if (!headed) KnockDown(r); } else Gain(r, false); }
                else { oppNear.Rec.DuelsWon++; r.Rec.DuelsLost++; oppNear.Rec.Points += 0.03; r.Rec.Points -= 0.02; if (_b.IsCross || Rnd() < 0.65) Clearance(oppNear); else { DefenderContact(oppNear, _b.FT1 - _b.FT0, Dist(oppNear.X, oppNear.Y, _b.X, _b.Y)); TouchBall(oppNear); Loose(_b.X, _b.Y, Gauss() * 2.5, Gauss() * 2.5, oppNear.Team, 1.6, 1.5, 2); } }   // ikinci top: kafadan seken top havada   // kaybedilen hava topu: üçte biri ikinci top
                return;
            }
            // Yerden pasın hedefi bir arama noktasıdır. Ulaşılmayan top yuvarlanmaya
            // devam eder. Alıcı ve rakip saha oyuncusu için aynı temas mesafesi geçerli.
            bool ground = !_b.Lofted && !_b.Chip && !_b.Throw;
            double cushion = 0;
            if (r != null && r.OnPitch && (!ground || r.Gk || CanMeetDelivery(r)) &&
                (meeting < 1 || Dist(r.X, r.Y, _b.X, _b.Y) < 3.0))
            {
                // Topa ilk anda yetişemeyen savunmacı, alıcının yanında olabilir.
                // Müdahale topa, ilk kontrol baskısı ise alıcıya göre ölçülür.
                var close = NearestOutfield(defending, r.X, r.Y, 4.0);
                double od = close == null ? 99 : Dist(close, r);
                if (oppNear != null && oppNear.Gk) od = Math.Min(od, Dist(oppNear, r));
                // varışta rakibin ayağı topun üstündeyse (1 m) top ona da çarpar: üçte bir onun (savunma niteliğine göre; alıcı topa daha yakın) — pas markajcının dairesinin içinden alıcıya geçmez
                if (oppNear != null && !_b.Lofted && Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) < 1.0 && CanMeetDelivery(oppNear))
                {
                    double pw = 0.7 * MatchRatings.Logistic(0.10 * (Eff(oppNear, oppNear.Comp[(int)Comp.Defend]) - Eff(r, r.Comp[(int)Comp.Carry])));
                    if (Rnd() < pw) { DefenderContact(oppNear, _b.FT1 - _b.FT0, Dist(oppNear.X, oppNear.Y, _b.X, _b.Y)); if (Diag) DbgIcpt[3]++; InterceptedPassReaction(); FlightEnd(3, Dist(r.X, r.Y, _b.X, _b.Y), Dist(oppNear.X, oppNear.Y, _b.X, _b.Y)); _intercept = oppNear.P.Id; _t[oppNear.Team].Stats.Interceptions++; Emit(MatchEventType.Interception, _b.LastTeam, lane: LaneOf(_b.LastTeam, _b.Y), phase: PhaseOf(_b.LastTeam, _b.X), player: _b.Passer?.P.Id ?? -1, other: oppNear.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"Intercepted by {Surname(oppNear.P.Name)}" : ""); DefenderWon(oppNear, Range(_c.MatchInterceptKeep, 0.5), Gauss() * 2.5, Gauss() * 2.5, 3); return; }
                }
                // Hızlı, havadan veya ters taraftan gelen topun kontrolü daha güç. Beceriyi sadece hata payına uygula.
                double flightM = Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1);
                double incoming = flightM / Math.Max(0.1, _b.FT1 - _b.FT0);
                // Gelen topun tarafı, takımın hücum yönü yerine alıcının gövdesine göre ölçülür.
                double lateral = ReceivingSide(r, _b.FX0, _b.FY0);
                double weakSide = Clamp(r.P.PreferredFoot == Foot.Left ? lateral : -lateral, 0, 1);
                double awkward = weakSide * Math.Max(0, 5 - r.P.WeakFoot) / 4.0;
                double turn = IncomingTurn(r) * Clamp(incoming / 24, 0, 1);
                double difficulty = Clamp((incoming - 12) / 10, 0, 1) + (od < 3 ? 0.7 : 0)
                    + (_b.Lofted || _b.Chip ? 0.7 : 0) + 0.6 * turn;
                double touch = Execution(r, 0.65 * r.A.Fm(Attr.FirstTouch) + 0.35 * r.A.Fm(Attr.Technique),
                    Clamp((4 - od) / 2.5, 0, 1));
                // Yalnız rakibin getirdiği ek kontrol kaybını değiştir. Sert top, zayıf ayak ve
                // ilk dokunuş becerisi üzerindeki etkiler ayrıca hesaplanıyor.
                double contactLoss = od < 1.5 ? 0.35 : od < 3.0 ? 0.15 : 0;
                double ctrl = 0.97 * (1 - contactLoss * (1 - 0.22 * ComposureEdge(r))) * (Gx(r.Team, r.X) > 84 && od < 3.0 ? 0.85 : 1.0)
                    * (_b.Lofted && !_b.Chip && od < 4.0 ? 0.80 : 1.0) * (_b.Chip ? 0.78 : 1.0);
                double error = (1 - ctrl) * Clamp(1 + (12 - touch) * (0.022 + 0.009 * difficulty), 0.55, 1.55)
                    + 0.008 * difficulty + 0.043 * awkward * Math.Min(1, difficulty);
                if (!_b.IsCross && _b.Passer != null && _b.Passer.Team == r.Team) error *= 1 + 0.4 * (_t[r.Team].D.Tempo - 0.5);
                ctrl = Clamp(1 - error * (1 - r.Prep.Control), 0.02, 0.999);
                OnSkillSample?.Invoke(r.P.Id, "WeakFoot", ctrl);
                double roll = Rnd();
                bool lowCross = oppNear == null && VolleyWindow(r);
                bool volley = lowCross && Rnd() < VolleyChoice(r);
                if (!volley && !_b.IsCross && _b.Passer != null && _b.Passer.Team == r.Team)
                    OnFirstControl?.Invoke((_b.Passer.P.Id, r.P.Id, ctrl, roll < ctrl));
                if (volley || roll < ctrl)
                {
                    if (OffsideTouch(r)) return;
                    FlightEnd(0, Dist(r.X, r.Y, _b.X, _b.Y), od); _t[_b.LastTeam].PassesOk++;
                    if (Diag) { DbgFootOk(); if (_b.Rushed) DbgTempo[_b.LastTeam, 8]++; if (_b.Switch) DbgWidth[_b.LastTeam, 4]++; if (_b.Central) DbgWidth[_b.LastTeam, 9]++; }
                    if (KeepFrames) PassLog.Add(((float)_tm, (byte)_b.LastTeam, true));
                    PressBeaten();
                    if (volley)
                    {
                        _b.State = BallState.Held; _b.Holder = r; _b.LastTeam = r.Team;
                        r.ReceivedAt = _tm; r.CarryM = 0;
                        r.AssistFromX = Gx(r.Team, _b.FX0); r.AssistFromY = Gy(r.Team, _b.FY0);
                        Shoot(r, ChanceType.BoxShot, _b.Assist);
                        return;
                    }
                    if (_b.IsCross && !lowCross && HeaderChance(r)) return;
                    // Ortaya hedeflenen oyuncu yerine arkadaşı yetişmişse ilk kontrol
                    // ve pas bağlantısı topu gerçekten karşılayan oyuncuya aittir.
                    if (_b.IsCross) _b.Receiver = r;
                    Gain(r, false, TouchExposure(ctrl - roll, touch, difficulty, awkward));
                    return;
                }
                if (ground && !_b.IsCross && _b.PassFlight)
                {
                    // Topa yetişememek ve kontrolü kaçırmak farklıdır. Temas varsa
                    // vuruşun bir kısmı sönümlenir, kalan hız ayağın hareketini de taşır.
                    if (OffsideTouch(r)) return;
                    TouchBall(r);
                    cushion = CushionFraction(touch, ctrl, roll);
                }
            }
            if (oppNear != null && (!ground || oppNear.Gk || CanMeetDelivery(oppNear)) && Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) < (_b.IsCross || Gx(1 - _b.LastTeam, _b.X) < 21 ? 2.6 : 1.8)) { if (Diag && !_b.IsCross && !_b.Lofted) DbgIcpt[4]++; FlightEnd(3, r != null ? Dist(r.X, r.Y, _b.X, _b.Y) : -1, Dist(oppNear.X, oppNear.Y, _b.X, _b.Y)); if (_b.IsCross) Clearance(oppNear); else Gain(oppNear, true); return; }
            {
                FlightEnd(4, r != null ? Dist(r.X, r.Y, _b.X, _b.Y) : -1, oppNear != null ? Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) : -1);
                double ft = Math.Max(0.5, (_b.FT1 - _b.FT0) * BallK), keep = _b.Lofted || _b.Chip ? Range(_c.MatchLoftedLandKeep, 0.45) : Range(_c.MatchLooseKeep, 0.25);   // uçuş süresi çarpansız birimde (Loose hızları × k yapar); yerden pas boşa gidince top hızının MatchLooseKeep payıyla yuvarlanmayı sürdürür (eskiden 0,25: varış noktasında "löp" diye duruyordu)
                double slope = Math.PI * ApexZ();
                if (_b.Throw) ThrowHeight(1, out slope);
                // Kavisli ortanın son teğeti, çıkış ile hedefi birleştiren doğrudan farklıdır.
                double dx = _b.FX1 - _b.FX0, dy = _b.FY1 - _b.FY0;
                double bend = _b.IsCross && _b.Lofted ? 4 * _b.CrossBend : 0;
                double impact = slope / ft;
                double landAt = _b.FT1;
                double vx = (dx + bend * dy) / ft * keep, vy = (dy - bend * dx) / ft * keep;
                if (cushion > 0)
                {
                    vx += (r.VX / BallK - vx) * cushion;
                    vy += (r.VY / BallK - vy) * cushion;
                }
                Loose(_b.X, _b.Y, vx, vy, _b.LastTeam, 0, impact > 2 ? 0.55 * impact : 0,
                    landAt == _crossBlockT1 ? 1 : r != null && Dist(r.X, r.Y, _b.X, _b.Y) < 3.0 ? 4 : 5);
                // boşa giden yerden pas hedefte bir anda yavaşlamaz (MatchBallRoll[3]): MatchLooseKeep ile kesilen hız "fazla hız" olarak topta kalır, [3] sn'de söner — top hedefi uçuş hızıyla geçer
                if (RollOn && _c.MatchBallRoll[3] > 0 && ground && cushion <= 0 && keep > 1e-6 && keep < 1)
                {
                    double spR = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY), exR = spR / keep * (1 - keep);
                    if (spR > 1e-6) { _b.Extra = exR; _b.VX *= (spR + exR) / spR; _b.VY *= (spR + exR) / spR; }
                }
                _landRem = Clamp(_tm - landAt, 0, Dt);   // top varış anında (FT1, adımın içinde) indi: adımın kalanı kadar yuvarlanır (Step) — iniş noktasında adım sonunu bekleyip sonra birden hızlanmaz   // havadan gelen top yere çarpıp seker (iniş hızının %55'i)
            }
        }

        /// <summary>Mevcut serbest topun başlangıç zamanı (koşu ve erişim takibi).</summary>
        private double _looseSince;
        /// <summary>Sahipsiz topu 1,5 m içindeki en yakın alır (yumrukladığı şutun ardından yerde olan kaleci hariç — PS.DownUntil); iki rakip neredeyse aynı uzaklıktaysa yazı-tura (adım kabalığı bir takımı kayırmasın). 1,3 m'den yüksekteki top alınmaz (düşmesi beklenir).
        /// Hem top ilerledikten sonra (adım başı) hem oyuncular yürüdükten sonra (adım sonu) denenir: topa varan oyuncu aynı adımda alır — bir adım gecikmeyle topun bir sonraki yerine koşup duruyordu.</summary>
        private void TryLoosePickup()
        {
            if (_b.State != BallState.Loose || _b.Z > 1.3) return;
            // Kontrol edilemeyen pası tam temas anında tekrar ayağa bağlama.
            // Adımın kalanı kadar ilerleyen topa herkes yeniden müdahale edebilir.
            if (_looseSrc == 4 && _looseSince == _tm &&
                Dist(_b.X, _b.Y, _b.FX1, _b.FY1) < 1e-6) return;
            PS near = null, second = null; double nd = 1.5, sd = 1.5;
            foreach (var p in _all) if (p.OnPitch && (!p.Gk || KeeperReady(p))) { double d = Dist(p.X, p.Y, _b.X, _b.Y); if (d < nd) { second = near; sd = nd; nd = d; near = p; } else if (d < sd) { sd = d; second = p; } }   // yerdeki kaleci (az önce yumrukladı) topu alamaz — sektirdiği top aynı anda yine eline geçiyordu
            if (near != null && second != null && second.Team != near.Team &&
                (OffsideChallenge(near) || OffsideChallenge(second))) return;
            if (near != null && second != null && second.Team != near.Team && sd - nd < 0.6 && Rnd() < 0.5) near = second;
            if (near != null) Gain(near, false);
        }
        private void PossessionChanged(int lostTeam)
        {
            _turnoverAt = _t[lostTeam].LostAt = _tm;
            _pressBrokenTeam = -1;
            _t[lostTeam].BlockVar = Clamp(Gauss() * 3.5, -7, 7);
            foreach (var p in _all)
            {
                p.PhaseDX = Clamp(Gauss() * 3.0, -6, 6);
                p.PhaseDY = Clamp(Gauss() * 2.5, -5, 5);
                // Aynı zamanlama hatası ya erken ya geç çıkış üretir. Her adımda yeni kura yok.
                double sample = Gauss(), gap = RhythmGap(p);
                double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
                p.RunErr = Math.Max(0, sample * (2.2 - 1.2 * p.A.Fm(Attr.Anticipation) / 20.0 + 0.65 * gap * (1 - 0.5 * read)));
                p.RunDelay = Clamp(-sample, 0, 2) * 0.23 * gap * (1 - 0.5 * read);
                p.RunErr *= (1 - p.Prep.Run) * OrganisationError(p);
                p.RunDelay *= (1 - p.Prep.Run) * OrganisationError(p);
            }
        }

        private float _freeX = float.NaN, _freeY = float.NaN;   // bu adımda alınan sahipsiz topun alındığı andaki yeri (kareye yazılır, her karede sıfırlanır)
        private int _looseSrc; private void Loose(double x, double y, double vx, double vy, int lastTeam, double z = 0, double vz = 0, int src = 0) { _looseSrc = src; _looseSince = _tm; _sentRunner = _reportedLoose = false; _b.RollDecel = Range(_c.MatchBallRollDecel, 3.0); _b.Extra = 0; _b.RollVs = _c.MatchBallRoll[0] > 0 ? Math.Min(_c.MatchBallRoll[0], _c.MatchBallRoll[1] * Math.Sqrt(vx * vx + vy * vy)) * BallK : 0; _b.State = BallState.Loose; _b.Holder = null; _b.Receiver = null; _b.X = x; _b.Y = y; _b.Z = z; _b.VZ = vz * BallK; _b.VX = vx * BallK; _b.VY = vy * BallK;   /* hızlar çarpansız verilir, top hızı çarpanıyla (BallK) */ _b.LastTeam = lastTeam; _b.IsShot = false; _b.IsCross = false; }

        // Zamanlama ve erişim teması belirler. Kazanılan topun yönünü ShotSkill çözer.
        // Karar anında uçuş süresi kadar koşabilirler. Top indiğinde kalan süre sıfır.
        private double AerialChance(PS attacker, PS defender, double x, double y, double time, double bias)
        {
            double Jump(PS p)
            {
                double reach = 0.50 * p.A.Fm(Attr.JumpingReach) + 0.20 * p.A.Fm(Attr.Strength)
                    + 0.20 * p.A.Fm(Attr.Anticipation) + 0.10 * p.A.Fm(Attr.Bravery)
                    + MatchRatings.HeightBonus(p.P);
                double late = Clamp(ReachTime(p, x, y, 0.85) - time, 0, 1.2);
                return 0.13 * Eff(p, Clamp(reach, 1, 20)) - 1.35 * late;
            }
            return MatchRatings.Logistic(Jump(attacker) - Jump(defender) - bias);
        }

        // Bir hava mücadelesinde ilk teması kazanmak ayakla kontrol değildir.
        // Kafa şutu çıkmadığında ikinci topa her iki takım da yetişebilir.
        private void KnockDown(PS winner)
        {
            double line = Math.Max(Gx(winner.Team, _b.X), OffsideLine(winner.Team));
            double vision = (winner.A.Fm(Attr.Vision) + winner.A.Fm(Attr.Teamwork)) / 40.0;
            PS target = null;
            double best = 0;
            foreach (var q in winner.Own.Pitch)
            {
                if (q == winner || q.Gk || Gx(winner.Team, q.X) > line) continue;
                double d = Dist(q.X, q.Y, _b.X, _b.Y);
                if (d < 2 || d > 5 + 6 * vision) continue;
                var marker = NearestOutfield(1 - winner.Team, q.X, q.Y, 5);
                double room = marker == null ? 5 : Dist(marker, q);
                double score = room - 0.25 * d;
                if (score > best) { best = score; target = q; }
            }
            MarkOffside(winner, target);
            double touch = (winner.A.Fm(Attr.Heading) + winner.A.Fm(Attr.Balance)) / 40.0;
            double dx = target == null ? _b.FX0 - _b.X : target.X - _b.X;
            double dy = target == null ? _b.FY0 - _b.Y : target.Y - _b.Y;
            double speed = target == null ? 3.0 : Clamp(Dist(target.X, target.Y, _b.X, _b.Y) * 0.82, 3, 7);
            double scale = speed / Math.Max(0.1, Math.Sqrt(dx * dx + dy * dy));
            double scatter = (target == null ? 3.0 : 2.2) * (1.15 - touch);
            TouchBall(winner);
            Loose(_b.X, _b.Y, dx * scale + scatter * Gauss(), dy * scale + scatter * Gauss(), winner.Team, 1.75, -0.5, 2);
            _b.Passer = winner;
            _b.Assist = null;
        }

        // Aynı kontrol zarının sınırda kalan başarılı kısmı. Başarısız kontrolde top zaten serbest.
        private static double TouchExposure(double margin, double skill, double difficulty, double awkward)
        {
            double window = Clamp(0.09 + 0.055 * difficulty + 0.045 * awkward + 0.008 * (12 - skill), 0.035, 0.30);
            return Clamp(1 - margin / window, 0, 1);
        }

        // İlk hareket adımından önce pas yönü, sonrasında gövde yönü belirleyicidir.

        /// <summary>Oyuncu topu alır: sahiplik değişiyorsa yeni zincir.</summary>
        private void Gain(PS p, bool turnover, double heavyTouch = 0)
        {
            // Bekleyen ofsayt: işaretli alıcı topu aldıysa düdük (top onun olmaz); başkası aldıysa ofsayt düşer (oyun sürer)
            if (OffsideTouch(p)) return;
            OnPossessionOrRestart?.Invoke(p.Team, false);
            TouchBall(p);
            ClearOffside();
            if (_lateP != null && p.Team != _lateP.Team && !_offGoal) _lateP = null;   // geç bayrak sürerken rakip topu aldı: bayrak kalkmaz, oyun sürer
            bool outside = p.Gk && (!KeeperCanHandle(p, _b.X, _b.Y) ||
                Gx(p.Team, p.X) > 16.5 || Math.Abs(p.Y - W / 2) > 20.16);
            _gkKick = null;
            _keeperDelayFrom = _keeperDelayEnd = -1;
            // Pası verenin kimliğini yalnızca gerçekten bu alıcıya gelen takım içi pasta hatırla.
            p.ReceivedFrom = _b.State == BallState.Flight && _b.Receiver == p && _b.Passer != null && _b.Passer.Team == p.Team
                ? _b.Passer.P.Id : -1;
            // Topu tuttuğu pozisyon ile ayakla oynanan geri pası ve yeniden başlatmaları ayır.
            if (p.ReceivedFrom >= 0 && !_b.IsShot && !_b.Throw && _restart == Restart.None && _lateP != p)
                ObserveConnection(_b.Passer, p, _b.FX0, _b.FY0);
            bool backPass = _b.LastTeam == p.Team && _b.PassFlight && (_b.State == BallState.Flight ||
                _b.State == BallState.Loose && (_looseSrc == 4 || _looseSrc == 5));
            p.GkHands = p.Gk && !outside && p.ReceivedFrom < 0 && !backPass && _restart == Restart.None;
            p.HeavyTouch = p.ReceivedFrom >= 0 ? heavyTouch : 0;
            p.ControlUntil = -1e9;
            p.TapAt = -1e9; p.TapSide = 0;
            p.PendingThird = null;
            p.ReceivedAt = _tm; p.CarryM = 0; p.BeatN = 0; p.LastChallenge = -1e9; _passH = null; bool inStride = _runRecv == p; _runRecv = null; p.MustPass = false; p.Throwing = false; p.RunUntil = p.ReqUntil = p.ShakeUntil = -1e9; p.RunOnUntil = -1e9; p.RoundedUntil = -1e9;
            if (Diag) { DbgP(p, 8); double gx1 = Gx(p.Team, p.X), gy1 = Gy(p.Team, p.Y); if (gx1 > 84 && Math.Abs(gy1 - 34) < 20) DbgP(p, 7); }
            if (Diag && _dbgFirstPass == 2 && _dbgLostTeam >= 0 && p.Team != _dbgLostTeam) { if (p.ReceivedFrom >= 0) DbgCp[_dbgLostTeam, 11]++; _dbgFirstPass = 3; }   // kazananın ilk pası tamamlandı (takım arkadaşı aldı) / kesildi
            if (Diag) p.GainKind = p.ReceivedFrom >= 0 ? 0 : _b.State == BallState.Loose && _b.LastTeam == p.Team && _tm - _lastShotTm < 5.0 ? 1 : _b.State == BallState.Loose && _tm - _lastCrossTm < 5.0 ? 2 : _b.State == BallState.Loose ? 3 : 4;
            if (Diag) p.LooseSrc = _b.State == BallState.Loose ? _looseSrc : -1;
            if (Diag && p.Row == 0 && !p.Gk) { double gx0 = Gx(p.Team, p.X), gy0 = Gy(p.Team, p.Y); System.Threading.Interlocked.Increment(ref DbgShot[14]); if (gx0 > 84 && Math.Abs(gy0 - 34) < 20) { System.Threading.Interlocked.Increment(ref DbgShot[15]); if (p.GainKind != 0 && p.GainKind != 4) System.Threading.Interlocked.Increment(ref DbgShot[7]); } }
            if (p.ReceivedFrom >= 0) { p.AssistFromX = Gx(p.Team, _b.FX0); p.AssistFromY = Gy(p.Team, _b.FY0); } else p.AssistFromX = -1;
            if (_b.State == BallState.Loose) { _freeX = (float)_b.X; _freeY = (float)_b.Y; }   // kayıt: sahipsiz topun alındığı yer (SimFrame.FreeX)
            _b.State = BallState.Held; _b.Holder = p; _b.Receiver = null; _b.Z = 0; _b.IsShot = false; _b.IsCross = false;
            double twG = Tw(p.Team);
            double tf = Math.Max(0.35, 1 + _c.MatchTempoDecide * (0.5 - _t[p.Team].D.Tempo)) * (1 + 0.5 * Math.Max(0, twG - 0.5) * 2 - 0.2 * Math.Max(0, 0.5 - twG) * 2)
                * (_chain == null || _chain.Team != p.Team || CounterActive(p.Team) ? 1 - 0.35 * (_t[p.Team].D.Counter - 0.5) * 2 : 1);   // topu kazanan oyuncunun kendisi de geçiştedir: yeni sahiplik (ve _turnoverAt) aşağıda başlar — eskiden CounterActive önceki sahipliğin saatine bakıyordu, kazananın ilk kararı geçiş çarpanını almıyordu   // kontra talimatı: geçişte karar ×0,65 (kontra) … ×1,35 (topu tut)   // tempo: yüksekte biraz daha çabuk karar; zaman geçirme: karar ×1,5'e kadar yavaş (hiç: ×0,8)
            p.NextDecision = _tm + (turnover ? 0.6 + Rnd() * 0.8 : 0.8 + Rnd() * 1.0) * tf * (1.12 - 0.25 * p.A.Fm(Attr.Decisions) / 20.0) + FocusDelay(p); p.Carrying = false; p.Committed = false;   // karar niteliği: iyi oyuncu daha çabuk (×0,87), zayıf daha geç (×1,1)
            double gxp = Gx(p.Team, p.X), goalD = Dist(gxp, Gy(p.Team, p.Y), L, 34);
            bool brkStart = !p.Gk && _restart == Restart.None && _chain != null && _chain.Team != p.Team && gxp < L / 2 && BreakTrigger(p);   // KONTRA: kendi yarı sahasında canlı kazanılan top, rakip eksik yakalandı
            bool shootingZone = !p.Gk && gxp > 84 && goalD < 22;   // kale önünde topu alan bekleyip durmaz: tek dokunuşla ya da bir sürüşle hemen karar (şut)
            bool sixYard = !p.Gk && gxp >= L - _c.MatchGoalMouthDepth && Math.Abs(Gy(p.Team, p.Y) - 34) < _c.MatchGoalMouthHalfWidth;   // kale ağzı (GameConfig.MatchGoalMouthDepth / HalfWidth — Decide'daki bölgeyle aynı)
            bool boxFrontG = !p.Gk && gxp >= L - _c.MatchBoxFrontDepth && Math.Abs(Gy(p.Team, p.Y) - 34) < _c.MatchGoalMouthHalfWidth;   // kale önü (Decide'daki bölgeyle aynı)
            if (boxFrontG) p.NextDecision = _tm;   // kale önünde topu alan AYNI ADIMDA karar verir: gelişine vurur ya da ceza sahasındaki arkadaşına verir — topu alıp yarım saniye duran, kalecinin kaleye dönmesini bekleyen forvet yok (eskiden karar bir sonraki adımdaydı)
            else if (shootingZone && IsOneOnOne(p, gxp, goalD)) p.NextDecision = _tm;   // kaleciyle karşı karşıya topu alan aynı adımda karar verir (şut): "pas gelince şak" — eskiden 0,2–0,6 sn + adım, ekranda 1 sn bekliyordu
            else if (shootingZone) p.NextDecision = _tm + 0.2 + Rnd() * 0.4;
            else if (!p.Gk && gxp > 72 && goalD < 32 && Blockers(p) == 0 && NearestOutfield(1 - p.Team, p.X, p.Y, 4.0) == null) p.NextDecision = _tm + 0.1 + Rnd() * 0.2;   // hattın arkasına çıkan (önü boş, 30 m içinde): bir adımda karar — sürer ya da vurur
            // SAKİN KURULUM: kendi yarı sahasında, MatchBuildUpFree m içinde rakip yokken ve geçiş anı değilken topu alan acele etmez — karar süresi × MatchBuildUpHold (kura); baskı gelirse beklemez (Decide)
            if (!p.Gk && _restart == Restart.None && gxp < L / 2 && !CounterActive(p.Team) && NearestOutfield(1 - p.Team, p.X, p.Y, _c.MatchBuildUpFree) == null)
                p.NextDecision = _tm + (p.NextDecision - _tm) * Range(_c.MatchBuildUpHold, 1.0);
            if (p.Gk)
            {
                // kaleci: topu ELLE aldıysa (kurtarış, boş top, rakibin topu — takım arkadaşının pası değil) olduğu yerde durur, 3–4,5 sn elinde tutar (takım açılır, dağılır), sonra degaj ya da pas; ayağına gelen geri pası çabuk oynar (0,8–1,4 sn). Elinde topla gezmez.
                p.TX = p.X; p.TY = p.Y; p.Carrying = false; p.Committed = false;
                if (p.GkHands)
                {
                    double twK = Math.Max(0, twG - 0.5) * 2 * _c.MatchTimeWasteKeeperSec;   // zaman geçirme: elinde + MatchTimeWasteKeeperSec sn (More often) … −2 sn (etkin değer 0: geride acele)
                    p.NextDecision = _tm + Math.Max(1.5, 3.0 + Rnd() * 1.5 + twK - Math.Max(0, 0.5 - twG) * 4);
                    _keeperDelayFrom = p.NextDecision - twK;
                    _keeperDelayEnd = p.NextDecision;
                    if (twK > 0.05) { _wasteFrom = p.NextDecision - twK; _wasteUntil = p.NextDecision; }   // fazladan tutma: ekranda hızlı sarılır (SimFrame.Waste)
                }
                else p.NextDecision = _tm + 0.8 + Rnd() * 0.6;
            }
            if (!p.Gk && _restart == Restart.None)
            {
                // topu alan durmaz: karar gelene kadar topla hareket eder — önü açıksa koridora sürer (varınca karar), kapalıysa rakipten uzağa yana / geriye kayar; kale önünde kaleye doğru 2 m
                if (shootingZone)
                {
                    double gxg = p.Team == 0 ? L : 0, dgx = gxg - p.X, dgy = 34 - p.Y, dl = Math.Max(0.1, Math.Sqrt(dgx * dgx + dgy * dgy)), stp = sixYard ? 1.5 : 3.5;
                    p.TX = Clamp(p.X + dgx / dl * stp, 2, L - 2); p.TY = Clamp(p.Y + dgy / dl * stp, 1, W - 1); p.Carrying = false;
                    p.RunOnUntil = p.NextDecision + Dt;   // karar gelene kadar koşusunu sürdürür (Move: sürüş temposu) — eskiden 2 m'lik hedefe yürüme temposuyla (×0,48) gidiyor, kalecinin önünde yavaşlamış görünüyordu
                }
                else
                {
                    // kontrol dokunuşu: koşusunun devamında 1 m, sonra rakipten uzağa yana / geriye 2,5 m (yarım dönüşle alma) — ileri gidiş yalnızca karar fonksiyonunun taşıma seçeneğiyle
                    var opp = _t[1 - p.Team];
                    double vl = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                    var c0 = (p.Row <= 1 || p.WideAtt) && gxp > 52 && Math.Abs(Gy(p.Team, p.Y) - 34) > 15 ? CarryPoint(p, opp) : (x: 0.0, y: 0.0, space: 0.0);   // kanattaki ileri oyuncu (kanat orta sahası ve tek kanat adamı bek de)
                    // KONTRA — HEMEN SÜRÜŞ: kontradaki takımın oyuncusu (topu şimdi kazanan da) önü boş topu alınca durup kontrol etmez, hemen koridora sürer (kararlı) ve kararını çabuk verir (GameConfig.MatchBreakSpace / MatchBreakDecide)
                    var cB = _c.MatchBreakSpace > 0 && (brkStart || BreakOn(p.Team)) ? CarryPoint(p, opp) : (x: 0.0, y: 0.0, space: 0.0);
                    if (cB.space > _c.MatchBreakSpace && _c.MatchBreakSpace > 0)
                    {
                        var sB = BreakStride(gxp, Gy(p.Team, p.Y), cB.x, cB.y);
                        p.TX = Gx(p.Team, sB.x); p.TY = Gy(p.Team, sB.y); p.Carrying = true; p.Committed = true;
                        p.NextDecision = _tm + (p.NextDecision - _tm) * Clamp(_c.MatchBreakDecide, 0.1, 1);
                    }
                    else if (inStride && vl > 2.0)
                    {   // koşusunun yoluna gelen pası alan (istek koşusu, ver-kaç) koşusunu sürdürür: karar gelene kadar aynı yönde 3 m, hızını koruyarak — topu durup almaz
                        p.TX = Clamp(p.X + p.VX / vl * 3.0, 2, L - 2); p.TY = Clamp(p.Y + p.VY / vl * 3.0, 1, W - 1); p.Carrying = false; p.RunOnUntil = p.NextDecision + Dt;
                    }
                    else if (c0.space > 0.6)
                    {   // ileri oyuncu rakip yarı sahasında önü boş topu alırsa durmaz, hemen sürer (kararlı) — yalnız kanatta: ortadaki forvet / orta saha için de denendi (alan > 0,85), şut 12,4 → 15,3–15,8 / maç, xG +0,2–0,6; vazgeçildi (serbest koşu hızlanması yeter)
                        p.TX = Gx(p.Team, c0.x); p.TY = Gy(p.Team, c0.y); p.Carrying = true; p.Committed = true;
                    }
                    else
                    {
                        var d0 = SafeDrift(p, opp, 2.5, 0.0, false, true);
                        double sx = Gx(p.Team, d0.x) - p.X, sy = Gy(p.Team, d0.y) - p.Y;
                        if (vl > 1.0) { sx += p.VX / vl * 1.0; sy += p.VY / vl * 1.0; }
                        p.TX = Clamp(p.X + sx, 2, L - 2); p.TY = Clamp(p.Y + sy, 1, W - 1); p.Carrying = false;
                    }
                }
            }
            if (_chain == null || _chain.Team != p.Team)
            {
                if (Diag && _chain != null && _chain.Team != p.Team)
                {   // ayıklama: rakip yarı sahasındaki top kaybı → 5 sn içinde orada geri kazanıldı mı (karşı pres ölçüsü, kaybeden takımın hesabına)
                    if (_dbgLostTeam == p.Team && _tm - _dbgLostAt <= 5.0 && Gx(p.Team, p.X) > 52.5) DbgWidth[p.Team, 5]++;
                    int lost = _chain.Team; double lx = Gx(lost, _b.X);
                    if (lx > 52.5) { DbgWidth[lost, 6]++; _dbgLostAt = _tm; _dbgLostTeam = lost; _dbgSnap = false; _dbgSnapAt = _tm; _dbgSnapTeam = lost; _dbgFirstPass = 1; } else { _dbgLostTeam = -1; _dbgFirstPass = 0; }
                    if (_dbgLostTeam >= 0 && !p.Gk) DbgCp[lost, 5 + (p.Row >= 3 ? 0 : p.Row == 2 ? 1 : 2)]++;   // topu kazanan: defans / orta saha / ileri oyuncu
                    if (_restart == Restart.None && !p.Gk) { DbgDir[lost, lx < 35 ? 0 : lx <= 70 ? 1 : 2]++; if (lx < 35) { _dirLostAt = _tm; _dirLostTeam = lost; } else _dirLostTeam = -1; }
                }
                bool live = _chain != null && _restart == Restart.None && !p.Gk;   // ayıklama: canlı top kazanma (duran top / kaleci değil)
                StartChain(p.Team);
                _brkOn = _brkLive = brkStart; _brkAt = _tm; _brkX0 = Gx(p.Team, p.X); if (brkStart && KeepFrames) Breaks.Add((_tm, p.Team));   // KONTRA başladı (BreakTrigger): kurallar BreakOn ile, sayılması BreakWatch ile
                _cntOwnHalf = Diag && live && Gx(p.Team, p.X) < 52.5; if (_cntOwnHalf) DbgCounter[p.Team, 0]++;   // kendi yarı sahasında canlı top kazanma: kontra fırsatı
            }
            _b.LastTeam = p.Team;
            if (outside && _restart == Restart.None && p.ReceivedFrom < 0)
            {
                SweepRelease(p);
                return;
            }
            if (!p.Gk && _restart == Restart.None && p.NextDecision > _tm)
                p.NextDecision += ActionDelay(p, ClosingPressure(p));
            if (p.ReceivedFrom >= 0 && !_b.Lofted && !_b.Chip && !_b.Throw && _restart == Restart.None)
            {
                ReturnWindow(_b.Passer, p);
                ThirdMan(_b.Passer, p);
            }
            if (!p.Gk && p.ReceivedFrom >= 0 && _restart == Restart.None)
            {
                FirstContact(p);
                SyncBallPosition();
            }
            double tx = Gx(p.Team, p.X);
            if (tx > 70 && _chain.Highlight < 1) { _chain.Highlight = 1; _t[p.Team].Stats.FinalThirdEntries++; if (_cntOwnHalf && _tm - _chain.StartSecond <= 12) DbgCounter[p.Team, 1]++; if (Diag) { DiagEntry(p.Team, tx); DbgLane[p.Team, (int)LaneOf(p.Team, p.Y)]++; } }
        }

        /// <summary>Ölü top yolu: top ışınlanmaz — önce (gerekirse) çizgiden dışarı çıkar, sonra vuruş noktasına taşınır (zaman, x, y kilometre taşları).</summary>
        private readonly List<(double t, double x, double y)> _deadPath = new List<(double, double, double)>();
    }
}
