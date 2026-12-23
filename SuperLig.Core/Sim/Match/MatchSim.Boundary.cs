using System;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // X=0/L ve Y=0/W dış kenarlardır. Z, yerde sıfır olan top yüksekliğidir.
        private const double BallRadius = 0.11, FrameRadius = 0.06, ReachFrame = BallRadius + FrameRadius;
        private const double GoalHalf = 3.66, GoalY0 = W / 2 - GoalHalf, GoalY1 = W / 2 + GoalHalf;
        private const double GoalHeight = 2.44, PostOffset = GoalHalf + FrameRadius;
        private const double BarZ = GoalHeight + FrameRadius - BallRadius;
        private enum Edge { None, Touch, End, Frame }

        // Tek ivmeli bir parça. Uçuşta eğri orta ve asıl yükseklik fonksiyonu korunur.
        private struct BallPath
        {
            public double X, Y, Z, DX, DY, DZ, QX, QY, QZ, Seconds, U0, DU;
            public double AtX(double u) => X + u * (DX + QX * u);
            public double AtY(double u) => Y + u * (DY + QY * u);
            public double AtZ(MatchSim sim, double u) => DU > 0 ? sim.FlightHeight(U0 + DU * u) : Z + u * (DZ + QZ * u);
        }

        private struct BoundaryHit
        {
            public Edge Edge;
            public double U, NX, NY, NZ;
        }

        // Bir eksende çizginin ötesine geçen ilk an. Eğri, aynı adımda sahaya geri dönebilir.
        private static double Crossing(double a, double d, double q)
        {
            if (a > 1e-10) return 2; // Dışarıdan kullanılan taç atışının girişini sayma.
            double end = q < 0 ? Clamp(-d / (2 * q), 0, 1) : 1;
            if (a + end * (d + q * end) <= 1e-10) return 2;
            if (a >= 0 && d >= 0) return 0;
            double root = Math.Sqrt(Math.Max(0, d * d - 4 * a * q));
            return Clamp(d >= 0 ? -2 * a / (d + root) : (root - d) / (2 * q), 0, 1);
        }

        private BoundaryHit FirstBoundary(BallPath p)
        {
            var hit = new BoundaryHit { U = 2 };
            double ex = p.AtX(1), ey = p.AtY(1);
            double minX = Math.Min(p.X, ex) - Math.Abs(p.QX) / 4;
            double maxX = Math.Max(p.X, ex) + Math.Abs(p.QX) / 4;
            double minY = Math.Min(p.Y, ey) - Math.Abs(p.QY) / 4;
            double maxY = Math.Max(p.Y, ey) + Math.Abs(p.QY) / 4;
            if (minY < -BallRadius || maxY > W + BallRadius)
            {
                hit.U = Math.Min(Crossing(-p.Y - BallRadius, -p.DY, -p.QY),
                    Crossing(p.Y - W - BallRadius, p.DY, p.QY));
                if (hit.U <= 1) hit.Edge = Edge.Touch;
            }
            if (minX > ReachFrame && maxX < L - ReachFrame) return hit;
            double end = Math.Min(Crossing(-p.X - BallRadius, -p.DX, -p.QX),
                Crossing(p.X - L - BallRadius, p.DX, p.QX));
            if (end < hit.U) { hit.U = end; hit.Edge = Edge.End; }
            if (minY > W / 2 + PostOffset + ReachFrame || maxY < W / 2 - PostOffset - ReachFrame) return hit;
            for (int i = 0; i < 2; i++)
            {
                if (i == 0 ? minX > ReachFrame : maxX < L - ReachFrame) continue;
                for (int part = -1; part <= 1; part++)
                    FindFrame(p, i * L, part, 0, Math.Min(1, hit.U), ref hit);
            }
            return hit;
        }

        // Direkler ve yatay kiriş sonlu eksenlerdir. Her alt aralığın tamamını kapsayan
        // kutu ile eleme, uç noktaları direği ıskalayan çok hızlı topları da yakalar.
        private void FindFrame(BallPath p, double line, int part, double lo, double hi, ref BoundaryHit hit)
        {
            double span = hi - lo, mid = (hi + lo) / 2;
            double dx = p.AtX(mid) - line, dy = p.AtY(mid) - W / 2;
            double bx = (Math.Abs(p.DX + 2 * mid * p.QX) + Math.Abs(p.QX) * span / 2) * span / 2;
            if (Math.Abs(dx) > ReachFrame + bx) return;
            double by = (Math.Abs(p.DY + 2 * mid * p.QY) + Math.Abs(p.QY) * span / 2) * span / 2;
            dy -= part == 0 ? Clamp(dy, -PostOffset, PostOffset) : part * PostOffset;
            if (Math.Abs(dy) > ReachFrame + by) return;
            double z = p.AtZ(this, mid);
            double dz = z - (part == 0 ? BarZ : Clamp(z, -BallRadius, BarZ));
            // En yüksek uçuş yayı 5 m, |dZ/du| < 16.
            double bz = (p.DU > 0 ? 16 * p.DU : Math.Abs(p.DZ + 2 * mid * p.QZ) + Math.Abs(p.QZ) * span / 2) * span / 2;
            if (part == 0 && Math.Abs(p.AtY(mid) - W / 2) + by <= PostOffset) by = 0;
            if (part != 0 && z + bz <= BarZ && z - bz >= -BallRadius) bz = 0;
            double x = Math.Max(0, Math.Abs(dx) - bx), y = Math.Max(0, Math.Abs(dy) - by), h = Math.Max(0, Math.Abs(dz) - bz);
            if (x*x + y*y + h*h > ReachFrame * ReachFrame) return;
            double distance = Math.Sqrt(dx*dx + dy*dy + dz*dz);
            // Temasın ardından aynı cismin içinden çıkarken ikinci kez yansıtma.
            if (distance + bx + by + bz < ReachFrame - 1e-9) return;
            if (span > 1e-9 && bx + by + bz > 1e-8)
            {
                FindFrame(p, line, part, lo, mid, ref hit);
                if (hit.U > mid) FindFrame(p, line, part, mid, hi, ref hit);
                return;
            }
            if (distance < 1e-9 || mid > hit.U) return;
            double dot = dx * (p.DX + 2 * mid * p.QX) + dy * (p.DY + 2 * mid * p.QY) + dz * PathSlopeZ(p, mid);
            if (dot >= -1e-9) return;
            hit = new BoundaryHit { Edge = Edge.Frame, U = mid, NX = dx / distance, NY = dy / distance, NZ = dz / distance };
        }

        private double PathSlopeZ(BallPath p, double u)
        {
            if (p.DU == 0) return p.DZ + 2 * u * p.QZ;
            double a = Math.Max(0, u - 0.0001), b = Math.Min(1, u + 0.0001);
            return (p.AtZ(this, b) - p.AtZ(this, a)) / (b - a);
        }

        private BallPath FlightPath()
        {
            double du = _segU - _segU0;
            double curve = _b.IsCross && _b.Lofted ? 4 * _b.CrossBend * du * du : 0;
            double qx = curve * (_b.FY1 - _b.FY0), qy = -curve * (_b.FX1 - _b.FX0);
            return new BallPath { X = _segX0, Y = _segY0, QX = qx, QY = qy,
                DX = _b.X - _segX0 - qx, DY = _b.Y - _segY0 - qy, U0 = _segU0, DU = du,
                Seconds = Math.Max(1e-6, du * (_b.FT1 - _b.FT0)) };
        }

        private void ResolveBoundary(BallPath p, BoundaryHit hit)
        {
            double u = hit.U;
            _b.X = p.AtX(u); _b.Y = p.AtY(u); _b.Z = Math.Max(0, p.AtZ(this, u));
            double vx = (p.DX + 2 * u * p.QX) / p.Seconds;
            double vy = (p.DY + 2 * u * p.QY) / p.Seconds;
            double vz = PathSlopeZ(p, u) / p.Seconds;
            if (hit.Edge != Edge.Frame) { LeavePitch(hit.Edge, vx, vy); return; }

            // Yalnız normal bileşen yön değiştirir. Temas topa hız eklemez.
            double impulse = 1.60 * (vx * hit.NX + vy * hit.NY + vz * hit.NZ);
            vx -= impulse * hit.NX; vy -= impulse * hit.NY; vz -= impulse * hit.NZ;
            _b.X += 1e-6 * hit.NX; _b.Y += 1e-6 * hit.NY; _b.Z = Math.Max(0, _b.Z + 1e-6 * hit.NZ);
            if (_b.State != BallState.Loose)
                Loose(_b.X, _b.Y, vx / BallK, vy / BallK, _b.LastTeam, _b.Z, vz / BallK, 8);
            else { _b.VX = vx; _b.VY = vy; _b.VZ = vz; _b.Extra = 0; }
        }

        // Hedefteki kaleciyle geri pasın göreli hareketini, sınır temasından önce karşılaştır.
        // Yalnızca ayağının eriştiği noktaya kadar ilerlet; normal kontrol/ıskalama hesabı sonra yapılır.
        private bool MeetBackPass(BallPath path, double until)
        {
            PS r = _b.Receiver;
            if (r == null || !r.Gk || !r.OnPitch || !KeeperReady(r) || r.Team != _b.LastTeam || _b.IsCross) return false;
            double t = path.Seconds / Dt;
            double dx = path.DX - (r.X - r.X0) * t, dy = path.DY - (r.Y - r.Y0) * t;
            double x = r.X0 - path.X, y = r.Y0 - path.Y;
            double speed2 = dx * dx + dy * dy;
            if (speed2 < 1e-10) return false;
            double u = Clamp((x * dx + y * dy) / speed2, 0, until);
            double gap = Dist(x, y, u * dx, u * dy);
            if (gap >= 1.45 || path.AtZ(this, u) > 1.3 || until <= 0) return false;
            if (u >= until) u = Math.Max(0, u - 1e-7);
            _b.X = path.AtX(u); _b.Y = path.AtY(u); _b.Z = path.AtZ(this, u);
            _b.FT1 = _b.FT0 + (path.U0 + u * path.DU) * (_b.FT1 - _b.FT0);
            return true;
        }

        // Kale önünde bir adımda oyuncunun erişim alanını baştan sona geçen serbest top.
        // Yatay hareket iki zemin teması arasında doğrusaldır, süreyi yavaşlamadan geri bul.
        private bool SweptPickup(BallPath path, double until)
        {
            double dx = path.AtX(until) - path.X, dy = path.AtY(until) - path.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-6) return false;
            dx /= length; dy /= length;
            double first = until;
            PS player = null;
            foreach (var p in _all)
            {
                if (!p.OnPitch || (p.Gk && !KeeperReady(p))) continue;
                double x = p.X - path.X, y = p.Y - path.Y;
                double along = dx * x + dy * y, lateral = dx * y - dy * x;
                if (along <= 0 || Math.Abs(lateral) >= 1.5) continue;
                double enter = along - Math.Sqrt(1.5 * 1.5 - lateral * lateral);
                if (enter < 0 || enter >= length) continue; // Başlangıçtaki mücadeleyi tekrarlama.
                double advance = path.DX * dx + path.DY * dy, q = path.QX * dx + path.QY * dy;
                double u = 2 * enter / (advance + Math.Sqrt(Math.Max(0, advance * advance + 4 * q * enter)));
                if (u >= first || path.AtZ(this, u) > 1.3) continue;
                first = u; player = p;
            }
            if (player == null) return false;
            _b.X = path.AtX(first); _b.Y = path.AtY(first); _b.Z = path.AtZ(this, first);
            Gain(player, player.Team != _b.LastTeam);
            return _b.State != BallState.Loose;
        }

        // Kaleci yuvarlanan topun peşinden koşmak yerine mevcut derinliğinde
        // yolunu kesmeye çalışır. Hız, ivme ve uzanma sınırları diğer koşularla aynıdır.
        private bool ReadRollingBall(PS keeper, out double x, out double y)
        {
            int side = keeper.Team;
            x = y = 0;
            if (_b.State != BallState.Loose || _b.Z > 1.3 || !KeeperReady(keeper)) return false;
            double bx = Gx(side, _b.X), by = Gy(side, _b.Y);
            double vx = side == 0 ? _b.VX : -_b.VX, vy = side == 0 ? _b.VY : -_b.VY;
            if (bx <= 0.2 || bx > 16.5 || vx >= 0) return false;
            double delta = -bx / vx;
            if (Math.Abs(by + delta * vy - W / 2) > PostOffset + ReachFrame) return false;
            double speed = Math.Sqrt(vx * vx + vy * vy);
            if (RollOn ? speed * delta > LooseTravel(30) : 2 * _b.RollDecel * BallK * BallK * delta > speed) return false;   // top kale çizgisine varmadan duruyor
            x = Clamp(Gx(side, keeper.X), 0.2, Math.Min(bx, 5.5));
            y = by + (x - bx) * vy / vx;
            return true;
        }

        private void LooseMove(double dt)
        {
            if (_b.State != BallState.Loose) return;
            double k2 = BallK * BallK, g = 9.81 * k2;
            double reach = (Math.Abs(_b.VX) + Math.Abs(_b.VY)) * dt + ReachFrame;
            if (_b.X > reach + 5.5 && _b.X < L - reach - 5.5 && _b.Y > reach && _b.Y < W - reach)
            { FreeMotion(dt); return; }
            // Zemine çarpma ve yatay hızın sıfırlanması ivmeyi değiştirir.
            while (dt > 1e-8)
            {
                if (_b.Z <= 0 && _b.VZ < -2 * BallK) _b.VZ *= -0.55;
                bool air = _b.Z > 0 || _b.VZ > 0.1 * BallK;
                if (!air) _b.VZ = 0;
                double ground = air ? (_b.VZ + Math.Sqrt(_b.VZ * _b.VZ + 2 * g * _b.Z)) / g : double.PositiveInfinity;
                double speed = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY);
                double decel = (air ? 0.6 : _b.RollDecel) * k2;
                // yuvarlanma kuralı (MatchBallRoll): yerdeki top 0,1 sn'lik alt adımlarla ilerler; alt adımın içinde yavaşlama sabittir (yol yine ikinci derece — sınır denetimi aynı)
                bool rollStep = !air && speed > 0 && RollOn; double hR = 0, r1 = 0, e1 = 0;
                if (rollStep) { hR = Math.Min(dt, 0.1); e1 = Math.Min(_b.Extra, speed); r1 = speed - e1; RollStep(ref r1, ref e1, hR); decel = (speed - (r1 + e1)) / hR; }
                double stop = speed > 0 && decel > 0 ? speed / decel : double.PositiveInfinity;
                double t = Math.Min(dt, Math.Min(ground, stop));
                if (rollStep) t = Math.Min(t, hR);
                double q = speed > 0 ? -0.5 * decel * t * t / speed : 0;
                var path = new BallPath { X = _b.X, Y = _b.Y, Z = _b.Z, Seconds = t,
                    DX = _b.VX * t, DY = _b.VY * t, DZ = _b.VZ * t,
                    QX = _b.VX * q, QY = _b.VY * q, QZ = air ? -g * t * t / 2 : 0 };
                var hit = FirstBoundary(path);
                if ((Math.Min(path.X, path.AtX(1)) < 5.5 || Math.Max(path.X, path.AtX(1)) > L - 5.5) &&
                    SweptPickup(path, Math.Min(1, hit.U))) return;
                if (hit.Edge != Edge.None && t > 1e-10)
                {
                    ResolveBoundary(path, hit);
                    if (_b.State != BallState.Loose) return;
                    dt -= Math.Max(t * hit.U, 1e-8);
                    continue;
                }
                _b.X = path.AtX(1); _b.Y = path.AtY(1);
                double keep = t >= stop ? 0 : 1 - t / stop;
                _b.VX *= keep; _b.VY *= keep;
                if (rollStep) _b.Extra = e1;
                if (air)
                {
                    _b.Z = t == ground ? 0 : Math.Max(0, path.AtZ(this, 1));
                    _b.VZ -= g * t;
                    if (t == ground) _b.VZ = _b.VZ < -2 * BallK ? -0.55 * _b.VZ : 0;
                }
                dt -= t;
            }
        }

        // Bir başlangıcın doğrudan gol kısıtı direğe veya yere çarpınca kalkmaz.
        private PS _lastTouch, _directTaker, _shotBlocker;
        private double _lastTouchAt = -1e9;   // topa son dokunuşun anı (KeeperGathers: kalecinin topu gördüğü süre)
        private bool _indirect, _noDirectGoal;

        private void TouchBall(PS player)
        {
            if (player == null) return;
            if (_directTaker != player) { _directTaker = null; _noDirectGoal = false; }
            _lastTouch = player; _lastTouchAt = _tm;
        }

        private void BeginDelivery(PS player, bool indirect)
        {
            TouchBall(player);
            _directTaker = player;
            _noDirectGoal = indirect;
        }

        /// <summary>Şut olmayan top (alıcısına varmayan pas, orta, uzaklaştırma, seken top) kaleye girerken kaleci yetişebiliyorsa topu alır — gol olmaz. Yetişme: topa son dokunulduğu
        /// andan beri geçen sürede kalecinin uzanabileceği mesafe (KeeperReach) çizgideki giriş noktasına yetiyorsa. Kaleci yerdeyse, topu az önce çeldiyse,
        /// geçildiyse ya da kalesinden uzaktaysa yetişemez: gol olur. Topu ayağında taşıyan oyuncunun kaleye girmesi bu kuralın dışındadır. Kura çekmez.</summary>
        private bool KeeperGathers(int end)
        {
            if (_b.IsShot || (_b.State != BallState.Loose && _b.State != BallState.Flight)) return false;
            var gk = _t[end].Gk;
            if (gk == null || !KeeperReady(gk)) return false;
            double lineX = end == 0 ? 0 : L, y = Clamp(_b.Y, W / 2 - GoalHalf, W / 2 + GoalHalf);
            if (Dist(gk.X, gk.Y, lineX, y) > KeeperReach(gk, Math.Max(0, _tm - _lastTouchAt), _b.Z, y)) return false;
            _b.X = end == 0 ? 0.25 : L - 0.25; _b.Y = y; _b.Z = 0;   // top çizginin hemen önünde durdurulur
            gk.X = gk.TX = _b.X; gk.Y = gk.TY = y; gk.VX = gk.VY = 0;
            Gain(gk, _b.LastTeam != gk.Team);
            return true;
        }

        private void LeavePitch(Edge edge, double vx, double vy)
        {
            if (_b.State == BallState.Dead) return;
            if (_lateP != null) { LateCall(false); return; }
            int last = _b.LastTeam;
            if (edge == Edge.Touch)
            {
                DbgThrowSrc[Math.Min(7, Math.Max(0, _looseSrc))]++;
                SetRestart(Restart.ThrowIn, 1 - last, Clamp(_b.X, 1, L - 1), _b.Y < 0 ? 0.2 : W - 0.2, 3.0);
                return;
            }
            int homeEnd = _b.X < 0 ? 0 : 1;
            bool own = last == homeEnd;
            if (Math.Abs(_b.Y - W / 2) + BallRadius <= GoalHalf && _b.Z + 2 * BallRadius <= GoalHeight &&
                (_directTaker == null || (!own && !_noDirectGoal)))
            {
                if (KeeperGathers(homeEnd)) return;
                int team = 1 - homeEnd;
                PS player = _lastTouch?.Team == last ? _lastTouch : null;
                ClearOffside();
                string name = player == null ? _t[last].In.Name : Surname(player.P.Name);
                RecordGoal(team, player, null, own ? MatchEventType.OwnGoal : MatchEventType.NonShotGoal,
                    LaneOf(team, _b.Y), ChanceType.BoxShot, 0, own ? name + " (OG)" : name);
                _scorer = own ? null : player;
                _celebKind = _rng.Next(5);
                _b.FX1 = _b.X; _b.FY1 = _b.Y; _b.FX0 = _b.X - vx * Dt; _b.FY0 = _b.Y - vy * Dt;
                _b.FT0 = _tm - Dt; _b.FT1 = _tm;
                BallIntoNet(team);
                AfterGoal(team);
            }
            else if (own)
            {
                DbgCornerSrc[_b.State == BallState.Loose ? Math.Min(13, Math.Max(0, _looseSrc)) : _b.State == BallState.Flight ? 14 : 15]++;
                SetRestart(Restart.Corner, 1 - homeEnd, homeEnd == 0 ? 0.3 : L - 0.3, _b.Y < W / 2 ? 0.3 : W - 0.3, 6.0);
            }
            else SetRestart(Restart.GoalKick, homeEnd, Gx(homeEnd, 5.5), W / 2, 4.0);
        }

        private bool ResolveCarry(PS h, double x, double y)
        {
            var p = new BallPath { X = x, Y = y, DX = _b.X - x, DY = _b.Y - y, Seconds = Dt };
            var hit = FirstBoundary(p);
            if (hit.Edge == Edge.None) return false;
            TouchBall(h);
            ResolveBoundary(p, hit);
            if (_b.State == BallState.Loose) LooseMove((1 - hit.U) * Dt);
            return true;
        }

        public int LooseRecoveries { get; private set; }
        public int UnreachableBalls { get; private set; }
        public double LastUnreachableAt { get; private set; }
        private bool _sentRunner, _reportedLoose;
        private void RecoverLooseBall()
        {
            if (_b.State != BallState.Loose || _tm - _looseSince < 15) return;
            PS runner = null;
            double best = double.PositiveInfinity;
            foreach (var p in _all)
            {
                if (!p.OnPitch || p.Gk && !KeeperReady(p)) continue;
                if (runner != null && !runner.Gk && p.Gk) continue;
                double distance = Dist(p.X, p.Y, _b.X, _b.Y);
                if (distance < best || (runner != null && runner.Gk && !p.Gk)) { best = distance; runner = p; }
            }
            if (runner != null)
            {
                if (!_sentRunner) { _sentRunner = true; LooseRecoveries++; }
                runner.TX = Clamp(_b.X, 0.2, L - 0.2); runner.TY = Clamp(_b.Y, 0.2, W - 0.2); runner.Sprint = true;
                if (_tm - _looseSince < 30) return;
            }
            if (_reportedLoose) return;
            _reportedLoose = true; UnreachableBalls++; LastUnreachableAt = _tm;
        }
    }
}
