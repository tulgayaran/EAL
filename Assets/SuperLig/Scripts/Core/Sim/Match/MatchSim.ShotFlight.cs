using System;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        private struct ShotHit
        {
            public PS Player;
            public bool Hands;
            public double U, Gap, Reach, Offset;
        }

        private static bool KeeperCanHandle(PS p, double x, double y) =>
            p.Gk && Gx(p.Team, x) <= 16.5 + BallRadius && Math.Abs(y - W / 2) <= 20.16 + BallRadius;

        private double _keeperStartY, _keeperStartVY;
        private int _keeperAtKick;

        private void RememberKeeper(PS keeper)
        {
            _keeperAtKick = keeper?.P.Id ?? -1;
            _keeperStartY = keeper?.Y ?? 0;
            _keeperStartVY = keeper?.VY ?? 0;
        }

        // Oyuncunun adım boyunca kaydettiği yolun, topun uçuşta kaldığı kısmını kullan.
        // Önce yatay kesişim aralığını bul, sonra yükseklik ve erişim koşullarını karşılaştır.
        private ShotHit FirstShotHit(BallPath path, double until)
        {
            var first = new ShotHit { U = until };
            foreach (var p in _t[1 - _lastShotTeam].Pitch)
            {
                if (!p.OnPitch) continue;
                // HAVA TOPUNU KAZANAN VURUR — karar (MatchHeaderFree): kafayı vuran, düelloyu kaybeden rakibin ÜSTÜNDEN vurmuştur; o rakip topu gövdesiyle kesemez (öbür oyuncular ve kaleci olağan).
                if (p == _shot?.Beaten) continue;
                bool keeper = p.Gk;
                bool wall = _b.Lofted && _wall.Contains(p);
                double start = _b.FT0 + path.U0 * (_b.FT1 - _b.FT0);
                double lead = Clamp((start - (_tm - Dt)) / Dt, 0, 1);
                double dx = path.X - p.X0 - lead * (p.X - p.X0);
                double dy = path.Y - p.Y0 - lead * (p.Y - p.Y0);
                double fraction = Math.Min(1, path.Seconds / Dt);
                double vx = path.DX - (p.X - p.X0) * fraction;
                double vy = path.DY - (p.Y - p.Y0) * fraction;
                // Kalecinin yana açılabilmesi ileriye aynı mesafede uzanması anlamına gelmez.
                double depth = keeper ? 0.65 : wall ? 0.40 : 0.35;
                double width = keeper ? _c.MatchKeeperReachMax : wall ? 0.43 : 0.38;
                double ax = dx / depth, ay = dy / width, bx = vx / depth, by = vy / width;
                double a = bx * bx + by * by, b = ax * bx + ay * by, c = ax * ax + ay * ay - 1;
                double det = b * b - a * c;
                if (det < 0 || (a < 1e-14 && c > 0)) continue;
                double root = Math.Sqrt(Math.Max(0, det));
                double lo = a < 1e-14 ? 0 : Math.Max(0, (-b - root) / a);
                double hi = a < 1e-14 ? 1 : Math.Min(1, (-b + root) / a);
                hi = Math.Min(hi, first.U);
                if (lo > hi || lo >= first.U) continue;
                double upper = p.P.HeightCm * 0.01 + BallRadius;
                if (wall) upper += 0.015 * p.A.Fm(Attr.JumpingReach);

                bool CanTouch(double u, out double reach)
                {
                    double z = path.AtZ(this, u);
                    double at = start + u * path.Seconds;
                    reach = width;
                    if (!keeper) return z <= upper && at >= p.BeatenUntil;
                    if (at < p.DownUntil || at < p.FlapUntil || at < p.BeatenUntil) return false;
                    if (!KeeperCanHandle(p, path.AtX(u), path.AtY(u)))
                    {
                        // Ceza alanı dışında diğer saha oyuncularıyla aynı gövde sınırı.
                        reach = 0.38;
                        double bodyX = (dx + vx * u) / 0.35, bodyY = (dy + vy * u) / reach;
                        return z <= upper && bodyX * bodyX + bodyY * bodyY <= 1;
                    }
                    double elapsed = Math.Max(0, at - (_shot?.Intent.KickedAt ?? _b.FT0));
                    double y = path.AtY(u);
                    double span = KeeperReach(p, elapsed, z, y, _shot?.Type);
                    if (_shot != null && _shot.Type == ChanceType.Penalty)
                    {
                        double dive = _shot.DiveY - _keeperStartY;
                        if (Math.Abs(dive) < 0.4 || (y - _keeperStartY) * dive < 0)
                            span = Math.Min(span, 0.66);
                        else span *= _c.MatchPenaltyReach;   // doğru köşe: köşesini önceden seçen kaleci direğin dibine yetişemez (GameConfig)
                    }
                    double rise = Math.Min(0.55, Math.Max(0, elapsed - 0.18) * 2.0);
                    if (z > upper + 0.20 + rise) return false;
                    // Koşuyla alınan mesafeyi dalış mesafesine ikinci kez ekleme.
                    if (p.P.Id == _keeperAtKick && Math.Abs(y - _keeperStartY) > span) return false;
                    reach = span;
                    double x = (dx + vx * u) / depth, lateral = (dy + vy * u) / span;
                    return x * x + lateral * lateral <= 1 + 1e-10;
                }

                // Dar bir temas aralığı yarım saniyelik iki karenin arasında kalabilir.
                int slices = Math.Max(8, (int)Math.Ceiling((hi - lo) * path.Seconds * 120));
                double previous = lo;
                for (int i = 0; i <= slices; i++)
                {
                    double u = lo + (hi - lo) * i / slices;
                    if (!CanTouch(u, out double reach)) { previous = u; continue; }
                    for (int j = 0; j < 16 && u - previous > 1e-8; j++)
                    {
                        double mid = (previous + u) / 2;
                        if (CanTouch(mid, out _)) u = mid; else previous = mid;
                    }
                    if (u >= first.U) break;
                    CanTouch(u, out reach);
                    double gap = dy + vy * u;
                    first = new ShotHit { Player = p, U = u, Gap = Math.Abs(gap), Reach = reach,
                        Hands = KeeperCanHandle(p, path.AtX(u), path.AtY(u)),
                        Offset = Clamp(gap * (_lastShotTeam == 0 ? 1 : -1) / reach, -1, 1) };
                    break;
                }
            }
            return first;
        }
        // İsteğe bağlı test ölçümü. Vuruşun başlangıç konumu ve savunma,
        // sonuçtan önce örneklenir. Oyun kaydına veya ağa gönderilmez.
        public Action<(int id, double x, double y, double nearest, bool marked, double keeperX,
            double keeperY, double skill, double pressure, bool open, double stride)> OnShotSetup;

        private sealed class FlyingShot
        {
            public ShotIntent Intent;
            public double DangerAtKick;
            public PS Shooter, Assist;
            public ChanceType Type;
            public bool Cancel, Flap, Stranded, Rounded, Open, Rebound, Outside, Header;
            public int FramesHit;
            public double ReboundZ, ReboundVZ;
            public double Geometry, Probability, Distance, Arc, DiveY;
            /// <summary>Kafa vuruşunda hava topunu kaybeden rakip (MatchHeaderFree): vuruşu gövdesiyle kesemez. Öbür vuruşlarda null.</summary>
            public PS Beaten;
            /// <summary>Serbest vuruşta barajı aşmak için gereken kavis yüksekliği (MatchFreeKickAim); 0: olağan kavis.</summary>
            public double Lift;
        }

        private FlyingShot _shot;
        /// <summary>Hava düellosunu az önce kaybeden rakip — yalnız düellonun hemen ardından vurulan kafa için tutulur (HeaderChance çağrısı boyunca).</summary>
        private PS _aerialLoser;
        private int _shotId;
        public ShotIntent CurrentShot => _shot?.Intent;
        private ShotMeasurement _frameImpact;

        private double ShotHeight(double u)
        {
            if (_shot.FramesHit > 0)
            {
                double t = u * (_b.FT1 - _b.FT0);
                return Math.Max(0, _shot.ReboundZ + t * (_shot.ReboundVZ - 4.905 * BallK * BallK * t));
            }
            var start = _shot.Intent;
            return Math.Max(0, (1 - u) * start.Z + u * start.AimHeight + _shot.Arc * 4 * u * (1 - u));
        }

        // Hedef ve vuruş hatası tek sefer üretilir. q yalnızca tahmindir.
        private void KickShot(FlyingShot shot, ShotStyle style, double targetY, double targetZ,
            double xg, double speed, double skill, double pressure, double stride)
        {
            int team = shot.Shooter.Team;
            var gk = _t[1 - team].Gk;
            RememberKeeper(gk);
            bool penalty = shot.Type == ChanceType.Penalty;
            bool free = shot.Type == ChanceType.FreeKick;
            double accuracy = Clamp(1 - 0.042 * (skill - 12), 0.60, 1.55);
            double error = accuracy * (0.52 + 0.115 * shot.Distance) *
                (1 + 0.16 * Clamp(pressure, 0, 2) + 0.18 * stride);
            if (style == ShotStyle.Placed) error *= 0.83;
            if (style == ShotStyle.Driven) error *= 1.06;
            if (shot.Header || style == ShotStyle.Volley) error *= 1.18;
            if (penalty)
            {
                // Vurucu köşe veya merkez seçer. Kaleci topun sapmasını görmeden hamlesine başlar.
                double side = targetY - W / 2;
                if (Math.Abs(side) > 0.40) targetY = W / 2 + Math.Sign(side) * (1.88 + 0.27 * Math.Abs(side));
                double read = gk == null ? 0 : 0.22 * gk.A.Fm(Attr.Anticipation) / 20;
                double cue = (Rnd() * 2 - 1) + read * Math.Sign(side);
                shot.DiveY = Gy(team, W / 2 + (Math.Abs(cue) < 0.16 ? 0 : 2.9 * Math.Sign(cue)));
                error = 0.76 * accuracy;
            }
            if (free) error *= _c.MatchFreeKickAim[0] > 0 ? _c.MatchFreeKickAim[0] : 0.76;   // serbest vuruş: top duruyor, vurucu hazır — hatası açık oyundan küçük (MatchFreeKickAim[0]; 0: eski değer 0,76)
            if (!penalty) error *= _c.MatchShotErrorScale;   // vuruş hatası ölçeği (GameConfig; penaltının hatası yukarıda ayrı kurulur)
            double aimY = targetY + error * Clamp(Gauss(), -3, 3);
            double height = Clamp(targetZ + 0.43 * error * Clamp(Gauss(), -3, 3), 0.03, 6);
            double startZ = shot.Header ? Clamp(Math.Max(_b.Z, 1.45), 1.45, 2.6)
                : style == ShotStyle.Volley ? Clamp(_b.Z, 0, 1.65) : 0;
            _b.FX0 = _b.X; _b.FY0 = _b.Y;
            _b.FX1 = Gx(team, L + BallRadius + 0.001); _b.FY1 = Gy(team, aimY);
            double travel = Math.Max(0.001, Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1) / speed);
            _b.FT0 = _tm; _b.FT1 = _tm + travel / BallK;
            shot.Arc = free ? Math.Max(1.48, shot.Lift) : Math.Min(2.8, 9.81 * travel * travel / 8);
            shot.Intent = new ShotIntent(++_shotId, _tm, style, _b.X, _b.Y, startZ, _b.FY1, height, speed, xg);
            if (OnShotSetup != null)
            {
                var defender = NearestOutfield(1 - team, shot.Shooter.X, shot.Shooter.Y, 105);
                OnShotSetup((shot.Intent.Id, Gx(team, shot.Shooter.X), Gy(team, shot.Shooter.Y),
                    defender == null ? 105 : Dist(defender, shot.Shooter),
                    _t[1 - team].Marks.ContainsValue(shot.Shooter),
                    gk == null ? -1 : Gx(team, gk.X), gk == null ? -1 : Gy(team, gk.Y),
                    skill, pressure, shot.Open, stride));
            }
            _shot = shot;
            _b.Z = startZ; _b.PassFlight = _b.Throw = _b.IsCross = _b.Chip = false;
            _b.Lofted = free; _b.IsShot = true; _b.Outcome = ShotOutcome.Pending;
            _b.State = BallState.Flight; _b.Holder = _b.Receiver = null; _b.Rolled.Clear();
            _b.Switch = _b.Central = _b.Rushed = false;
            _b.Passer = shot.Shooter; _lastShotTeam = _b.LastTeam = team; _kick = true;
            TouchBall(shot.Shooter);
            shot.Shooter.TX = shot.Shooter.X; shot.Shooter.TY = shot.Shooter.Y; shot.Shooter.NextDecision = _tm + 2;
        }

        private void ResolveShotFlight(BallPath path)
        {
            var shot = _shot;
            var boundary = FirstBoundary(path);
            var hit = FirstShotHit(path, boundary.U);
            if (hit.Player == null && boundary.Edge == Edge.None && _segU < 1) return;
            double u = Math.Min(1, Math.Min(boundary.U, hit.U));
            double time = Math.Min(_tm, Math.Max(shot.Intent.KickedAt + 1e-7,
                _b.FT0 + (path.U0 + path.DU * u) * (_b.FT1 - _b.FT0)));
            _b.X = path.AtX(u); _b.Y = path.AtY(u); _b.Z = path.AtZ(this, u);
            double remain = Clamp(_tm - time, 0, Dt);
            bool onGoal = Math.Abs(_b.FY1 - W / 2) + BallRadius <= GoalHalf &&
                ShotHeight(1) + 2 * BallRadius <= GoalHeight;
            ShotOutcome result;
            if (hit.Player != null)
            {
                result = hit.Hands && onGoal ? ShotOutcome.Saved : ShotOutcome.Blocked;
                _saveStretch = Clamp(hit.Gap / hit.Reach, 0, 1);
                _shotBlocker = hit.Player; _blockOffset = hit.Offset;
            }
            else if (boundary.Edge == Edge.Frame) result = ShotOutcome.Post;
            else if (boundary.Edge == Edge.End && Math.Abs(_b.Y - W / 2) + BallRadius <= GoalHalf &&
                _b.Z + 2 * BallRadius <= GoalHeight) result = ShotOutcome.Goal;
            else result = shot.FramesHit > 0 ? ShotOutcome.Post : ShotOutcome.Missed;

            if (boundary.Edge == Edge.Frame && result == ShotOutcome.Post)
            {
                // Yükseklik ve normal hız için uçuş verisini yansımadan önce koru.
                ResolveBoundary(path, boundary);
                double endX = Gx(_lastShotTeam, L + BallRadius + 0.001);
                double delay = _b.VX == 0 ? -1 : (endX - _b.X) / _b.VX;
                if (delay > 0 && delay <= Dt && shot.FramesHit < 3)
                {
                    // Doğrudan çizgiye seken top aynı vuruşun devamıdır.
                    shot.FramesHit++;
                    shot.ReboundZ = _b.Z; shot.ReboundVZ = _b.VZ;
                    _b.FX0 = _b.X; _b.FY0 = _b.Y;
                    _b.FX1 = endX; _b.FY1 = _b.Y + _b.VY * delay;
                    _b.FT0 = time; _b.FT1 = time + delay;
                    _b.State = BallState.Flight; _b.IsShot = true;
                    if (remain > 1e-7) { FlightTick(); FlightResolve(); }
                    return;
                }
            }
            _shot = null;
            _b.Outcome = result;
            if (shot.Cancel || _lateP != null)
            {
                if (result == ShotOutcome.Goal)
                {
                    _offGoal = true;
                    BallIntoNet(_lastShotTeam);
                    _b.State = BallState.Dead; _b.Holder = null; _restart = Restart.None; _deadPath.Clear();
                    _offGoalAt = _tm + 1.5;
                }
                else LateCall(false);
                return;
            }

            CompleteShot(shot, result, time, hit.Player);
            if (result == ShotOutcome.Post && _b.State == BallState.Loose)
                _landRem = remain;
            else if (result == ShotOutcome.Missed || result == ShotOutcome.Post)
                LeavePitch(boundary.Edge == Edge.Touch ? Edge.Touch : Edge.End, path.DX / path.Seconds, path.DY / path.Seconds);
            else
            {
                ShotLanded();
                if (_b.State == BallState.Loose) _landRem = remain;
            }
        }
    }
}
