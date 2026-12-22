using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        /// <summary>Ara pasın koşu payı (hattın arkasına kaç m): 14 m + MatchHighLineRun × yüksek hat payı; kale çizgisine 6 m'den fazla yaklaşmaz.</summary>
        // Karar ve vuruş aynı koşu hattını kullanır. İvme ve frenleme, ulaşılabilir mesafeyi sınırlar.
        private (double run, double y) ThroughAim(PS h, PS m, double hi, bool chip)
        {
            double dir = h.Team == 0 ? 1 : -1;
            double limit = Math.Max(0, Math.Min(14 + _c.MatchHighLineRun * hi, L - 6 - Gx(h.Team, m.X)));
            double tire = Tire(m), cap = SprintLimit(m, tire, false), accel = RunAcceleration(m, tire);
            double dy = Clamp(m.VY / Math.Max(3, Math.Abs(m.VX)), -0.85, 0.85);
            double dx = 1 / Math.Sqrt(1 + dy * dy);
            dy *= dx;
            double v = Clamp(m.VX * dir * dx + m.VY * dy, -cap, cap);
            double run = 0, y = m.Y;
            for (int i = 0; i < 3; i++)
            {
                double d = Dist(h.X, h.Y, m.X + dir * run, y);
                double flight = d / ((chip ? 15 : Clamp(13 + 0.12 * d, 12, 20)) * BallK);
                double reach = RunAdvance(m, v, cap, accel, flight);
                run = Clamp(dx * Math.Max(0, reach) + 0.65, 0, limit);
                y = Clamp(m.Y + run * dy / dx, 1, W - 1);
            }
            return (run, y);
        }

        private (double x, double y, double open) ShortAim(PS h, PS m, TS opp, double distance)
        {
            if (HasPassRun(m)) return RunAim(h, m, opp, distance);
            double lead = Math.Min(2.5, distance / GroundSpeed(h, distance)) * (0.35 + 0.5 * h.Own.D.Reception);
            double x = Clamp(m.X + m.VX * lead, 0.5, L - 0.5);
            double y = Clamp(m.Y + m.VY * lead, _c.MatchPassInset, W - _c.MatchPassInset);
            // Ceza sahasına yapılan koşuda hız vektörünü hedefin ötesine uzatma.
            // Pasörün görüşü ve ayağa/boşa tercihi, koşuyu ne kadar önden göreceğini belirler.
            if (m.BoxOn && distance <= 28 && Gx(m.Team, m.X) > 76)
            {
                double dx = m.TX - m.X, dy = m.TY - m.Y;
                double route = Math.Sqrt(dx * dx + dy * dy);
                if (m.VX * dx + m.VY * dy > 0)
                {
                    var meet = RunPoint(h, m, m.TX, m.TY, distance, 0);
                    double read = (h.A.Fm(Attr.Vision) + h.A.Fm(Attr.Decisions)) / 40.0;
                    double weight = Clamp(0.35 + 0.5 * h.Own.D.Reception + 0.25 * read, 0, 1);
                    if (route > 0.1)
                    {
                        double along = Math.Min(route, Dist(m.X, m.Y, meet.x, meet.y) * weight);
                        x = m.X + dx * along / route;
                        y = m.Y + dy * along / route;
                    }
                    else { x = m.TX; y = m.TY; }
                }
            }
            double open = GroundLaneOpen(GroundLaneMinD(h, _b.X, _b.Y, x, y, opp, m));
            if (open < 0.5 && Dist(x, y, m.X, m.Y) > 1)
            {
                double feet = LaneOpen(h, m, opp, false);
                if (feet > open + 0.25) return (m.X, m.Y, feet);
            }
            return (x, y, open);
        }

        private static double PassScatter(PS h, PS m, double pressure)
        {
            double pair = h.Own.In.Training?.Pair(h.P.Id, m.P.Id) ?? 0;
            return (1 - h.Prep.Pass) * (1 - 0.04 * pair * Clamp(pressure, 0, 1));
        }

        private bool CanMeetPass(PS p, double x, double y, double seconds) =>
            ReachTime(p, x, y, 1.0) <= Math.Max(0, seconds);

        // FlightTick topu ilerlettikten sonra ilk harekete karar verilir. Pası tanıma süresini
        // sadece bu ilk adımın zaman bütçesinden düş. Sonraki adımlarda aynı pas zaten görüldü.
        private double PassReadDelay(PS p)
        {
            if (_tm - _b.FT0 > Dt) return 0;
            return 0.24 * (20 - p.A.Fm(Attr.Anticipation)) / 19.0;
        }

        private (double x, double y) PassTarget(PS p)
        {
            double remaining = _b.FT1 - _tm;
            if (remaining > 0 && !_b.Lofted && !_b.Chip && !_b.Throw)
            {
                double dx = _b.FX1 - _b.X, dy = _b.FY1 - _b.Y;
                double delay = PassReadDelay(p);
                int n = Math.Min(48, 1 + (int)Math.Sqrt(dx * dx + dy * dy));
                for (int k = 1; k < n; k++)
                {
                    double f = (double)k / n, x = _b.X + dx * f, y = _b.Y + dy * f;
                    if (CanMeetPass(p, x, y, remaining * f - delay)) return (x, y);
                }
            }
            return (_b.FX1, _b.FY1);
        }

        private (double along, double across) ThroughError(PS h, PS m, (double run, double y) point, bool chip, bool restart)
        {
            double mx = Gx(h.Team, m.X), run = point.run;
            double pressure = restart ? 0 : ClosingPressure(h);
            double errT = (0.5 + 1.1 * (1 - Execution(h, h.Comp[(int)Comp.Create], pressure) / 20.0))
                * (1 + _c.MatchReceptionErr * Clamp((run - 5) / 14, 0, 1));
            errT *= 1 + 0.018 * (12 - h.A.Fm(Attr.Technique));
            // Aşırtma pasın boyuna hatası oyun kurma becerisine ve 20 metreyi aşan mesafeye bağlı.
            // Yerden ara pasın şiddeti de sapabilir. Uzaklık ve koşu payı büyüdükçe
            // zamanlama güçleşir. Mevcut boyuna hata kurasını her iki pas türü paylaşır.
            double length = Dist(h.X, h.Y, Gx(h.Team, mx + run), point.y);
            double passing = Clamp(Execution(h, h.A.Fm(Attr.Passing), pressure), 1, 20);
            double errL = chip
                ? 1.5 + 2.5 * (1.0 - Execution(h, h.Comp[(int)Comp.BuildUp], pressure) / 20.0) + 0.06 * Math.Max(0, Dist(h.X, h.Y, Gx(h.Team, mx + run), m.Y) - 20)
                : (0.25 + 0.027 * length + 0.055 * run) * (1.65 - 0.065 * passing);
            if (!restart && !h.Gk)
            {
                double scale = DeliveryError(h) * (1 + 0.22 * FootCost(h, Gx(h.Team, mx + run), point.y, ClosingPressure(h)));
                errT *= scale; errL *= scale;
            }
            return (errL, errT);
        }

        /// <summary>Ara pas: alıcının hattın arkasındaki koşu noktasına yerden pas (alıcı koşarak buluşur; pas anında ofsayt kontrolü — MarkOffside).</summary>
        private void ThroughBall(PS h, PS m, bool chip, bool restart)
        {
            if (Diag) DbgThru[h.Team, chip ? 1 : 0]++;
            double mx = Gx(h.Team, m.X);
            var point = ThroughAim(h, m, HighLine(OffsideLine(h.Team)), chip);
            double run = point.run;
            var (errL, errT) = ThroughError(h, m, point, chip, restart);
            double aimX = Gx(h.Team, mx + run);
            var (tx, ty) = DeliveryPoint(h, m, aimX, point.y, errL, errT, false, false);
            MarkOffside(h, m);
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (Diag) DbgFirstPass(h, Dist(h.X, h.Y, tx, ty));
            _b.Switch = false; _b.Central = false; _b.Rushed = false; if (Diag) DiagPass(h, m);
            double d = Dist(_b.X, _b.Y, tx, ty); double speed = (chip ? 15.0 : Clamp(13.0 + 0.12 * d, 12, 20)) * BallK;
            SamplePass(h, tx, ty, restart ? "restart" : "through");
            OnPassExecution?.Invoke((h.Team, h.P.Id, m.P.Id, false, false, aimX, point.y, tx, ty));
            _b.State = BallState.Flight; _b.PassFlight = true; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.4 / BallK, d / speed);
            _b.Lofted = false; _b.Chip = chip; _b.IsShot = false; _b.IsCross = false; _b.Throw = false; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; TouchBall(h); _kick = true; _thru = !chip;
            _b.PressedBy = restart ? null : PressAtRelease(h);
            _runRecv = run > 1 ? m : null;
            h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Yerden pas koridoru: kesme menziliyle uyumlu risk, 3,5 m'den sonra açık hat.</summary>
        private static double GroundLaneOpen(double distance) => distance < 2.0 ? 0.0 : Clamp((distance - 2.0) / 3.5, 0, 1);   // 2 m içinde rakip = gövde + uzanma: kapalı; 5,5 m'de tam açık

        /// <summary>Pas hattının açıklığı (noktaya): rakiplerin doğruya en yakın uzaklığı.</summary>
        /// <summary>Bir noktaya yerden pas hattının açıklığı (destek noktası seçimi, ara pas): <see cref="LaneOpen"/> ile aynı kural — hat topun yerinden başlar, topun üstündeki presçi sayılmaz, yakın rakipler yarım saniye sonraki yerleriyle de bakılır.</summary>
        private double LaneOpenTo(PS h, double bx, double by, TS opp, double reach = 4.0, bool through = false, PS skip = null)
        {
            double ax = _b.Holder == h ? _b.X : h.X, ay = _b.Holder == h ? _b.Y : h.Y;
            double md = GroundLaneMinD(h, ax, ay, bx, by, opp, null, reach, skip);
            return through ? Clamp((md - 1.0) / 3.0, 0, 1) : GroundLaneOpen(md);   // ara pas hattı: 1 m içinde rakip kapalı, 4 m'de tam açık (sert vurulur; kesme uçuşta fiziksel olarak çözülür)
        }

        private double GroundSpeed(PS h, double distance) =>
            Clamp(12 + 0.14 * distance, 10, 22) * (1 + _c.MatchTempoPass * (h.Own.D.Tempo - 0.5)) * BallK;

        // Kısa bir öngörüden sonra rakibin aynı hızla koşacağını varsayma.
        private static double PredictedRoom(TS opp, double x, double y, double time)
        {
            double room = 9, lead = Clamp(time, 0, 0.85);
            foreach (var o in opp.Pitch)
            {
                double future = Dist(x, y, o.X + o.VX * lead, o.Y + o.VY * lead);
                room = Math.Min(room, Math.Min(future, Dist(x, y, o.X, o.Y) + lead));
            }
            return room;
        }

        private double RunAdvance(PS p, double v, double cap, double accel, double time)
        {
            double brake = Math.Min(time, Math.Max(0, -v / (1.6 * accel)));
            var run = SpeedUp(Math.Max(0, v), cap, _c.MatchAccelSplit * p.MaxSpeed, accel, time - brake);
            return brake * (v + 0.8 * accel * brake) + run.distance;
        }

        // Öne atılan topun yolunu iki kez tahmin et.
        private (double x, double y, double time) RunPoint(PS h, PS p, double x, double y, double distance, double delay)
        {
            double dx = x - p.X, dy = y - p.Y, route = Math.Sqrt(dx * dx + dy * dy);
            double speed = GroundSpeed(h, distance), flight = distance / speed;
            if (route < 0.1) return (p.X, p.Y, delay + flight);
            dx /= route; dy /= route;
            double tire = Tire(p), accel = RunAcceleration(p, tire);
            double cap = SprintLimit(p, tire, false);
            double v = Clamp(p.VX * dx + p.VY * dy, -cap, cap), advance = 0;
            for (int k = 0; k < 2; k++)
            {
                double t = delay + flight * _c.MatchRunLead;
                advance = Clamp(RunAdvance(p, v, cap, accel, t), 0, route);
                flight = Dist(h.X, h.Y, p.X + dx * advance, p.Y + dy * advance) / speed;
            }
            return (p.X + dx * advance, p.Y + dy * advance, delay + flight);
        }

        // Bakış yönü saklanmadığından topa yönelme ve koşu doğrultusundan tahmin et.
        // Kör omuz sadece yer seçiminde avantajdır, savunmacının müdahalesini engellemez.
        private static double BlindSide(PS h, PS p, PS marker, double x, double y)
        {
            if (marker == null || marker.Gk) return 0;
            double dx = x - marker.X, dy = y - marker.Y;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 2 || d >= 8) return 0;
            double bx = h.X - marker.X, by = h.Y - marker.Y;
            double b = Math.Sqrt(bx * bx + by * by);
            if (b < 1) return 0;
            double speed = Math.Sqrt(marker.VX * marker.VX + marker.VY * marker.VY);
            double turn = 0.45 * Math.Min(1, speed / 5);
            double fx = (1 - turn) * bx / b + turn * marker.VX / Math.Max(1, speed);
            double fy = (1 - turn) * by / b + turn * marker.VY / Math.Max(1, speed);
            if (marker.FaceX != 0 || marker.FaceY != 0)
            {
                fx = 0.70 * marker.FaceX + 0.30 * bx / b;
                fy = 0.70 * marker.FaceY + 0.30 * by / b;
            }
            double back = -(dx * fx + dy * fy) / (d * Math.Sqrt(fx * fx + fy * fy));
            double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation)) / 40.0;
            double track = (marker.A.Fm(Attr.Marking) + marker.A.Fm(Attr.Concentration)) / 40.0;
            return Clamp(2 * back, 0, 1) * Clamp((8 - d) / 3, 0, 1) * read * (1 - 0.55 * track);
        }

        // Hattın ötesine çıkmadan yakın koridorları karşılaştır. Savunmacının tam
        // arkasına saklanıp pas yolunu kapatmak, açık bir omuzdan daha iyi sayılmaz.
        private static double SplitChannel(PS p, PS other)
        {
            double y = Gy(p.Team, p.Y), otherY = Gy(p.Team, other.Y);
            if (p.Row != 0 || other.Row != 0 || Math.Abs(y - otherY) >= 7) return 0;
            int sign = y == otherY ? (p.Idx < other.Idx ? -1 : 1) : (y < otherY ? -1 : 1);
            return sign * Math.Min(4, (8 - Math.Abs(y - otherY)) * 0.5);
        }

        private double? DepthLane(PS h, PS p, TS opp, double tx, double ty, List<PS> runners)
        {
            int team = p.Team;
            double py = Gy(team, p.Y), baseY = py + Clamp(ty - py, -2.5, 2.5);
            double split = 0;
            if (CounterPlan(team) && CounterActive(team))
                foreach (var q in runners)
                    if (p != q && (split = SplitChannel(p, q)) != 0) break;
            if (split != 0) baseY = Clamp(py + split, 3, W - 3);
            double x = Gx(team, tx), bestY = baseY, best = double.NegativeInfinity;
            if (Dist(h, p) > 34 || Dist(p.X, p.Y, x, p.Y) > 16) return baseY;
            for (int k = 0; k < 3; k++)
            {
                double cy = k == 0 ? baseY : py + (k == 1 ? -3.5 : 3.5);
                if (cy < 2 || cy > W - 2) continue;
                if (split != 0 && (cy - py) * split <= 0) continue;
                double y = Gy(team, cy);
                bool taken = false;
                foreach (var q in runners)
                    if (q != p && Math.Abs(cy - Gy(team, q.Y) - (split != 0 ? SplitChannel(q, p) : 0)) < 5) { taken = true; break; }
                if (!taken)
                    foreach (var q in h.Own.Pitch)
                        if (q != h && q != p && CutsAcrossRun(p, x, y, q, 5)) { taken = true; break; }
                if (taken) continue;
                double open = LaneOpenTo(h, x, y, opp, 2.5);
                var marker = Nearest(opp.Index, x, y, 8);
                double room = marker == null ? 8 : Dist(x, y, marker.X, marker.Y);
                double score = 1.4 * open + 0.14 * room + 1.25 * open * BlindSide(h, p, marker, x, y)
                    + 0.90 * open * VacatedSpace(h, p, x, y)
                    - 0.08 * Math.Abs(y - p.TY) - 0.08 * Math.Abs(cy - baseY);
                if (score > best) { best = score; bestY = cy; }
            }
            return double.IsNegativeInfinity(best) ? (double?)null : bestY;
        }

        // Pasöre ait bekleme süresi ile topu düzeltme ve dönüş süresi aynı anda işler.
        // Koşucu pası öngörür, pasörün gerçek karar saati değişmez.
        private double FeedDelay(PS h, double x, double y)
        {
            double wait = Math.Max(0, Math.Max(h.NextDecision, h.DuelUntil) - _tm);
            double dx = x - h.X, dy = y - h.Y;
            double back = Clamp(-(h.FaceX * dx + h.FaceY * dy) / Math.Max(1, Math.Sqrt(dx * dx + dy * dy)), 0, 1);
            double touch = TouchCue(h);
            if (back == 0 && touch == 0) return wait;
            double control = (h.A.Fm(Attr.FirstTouch) + h.A.Fm(Attr.Technique)) / 40.0;
            double turn = (h.A.Fm(Attr.Agility) + h.A.Fm(Attr.Decisions)) / 40.0;
            double setup = touch * (1.05 - 0.55 * control) + back * (0.95 - 0.5 * turn);
            if (NearestOutfield(1 - h.Team, h.X, h.Y, 2.5) != null) setup *= 1.4;
            return Math.Max(wait, setup);
        }

        private double RunOption(PS h, PS p, double x, double y, TS opp)
        {
            double delay = FeedDelay(h, x, y);
            // Bu süre dolduğunda pas isteme koşusu bitmiş olacak. Sonraki adımda yeniden bak.
            if (delay >= Clamp(Dist(p.X, p.Y, x, y) / 6, 1.5, 2.5)) return 0;
            var meet = RunPoint(h, p, x, y, Dist(h, p), delay);
            double lane = LaneOpenTo(h, meet.x, meet.y, opp);
            double end = LaneOpenTo(h, x, y, opp);
            if (lane < 0.15 || end < 0.20) return 0;
            double room = PredictedRoom(opp, x, y, meet.time);
            double atBall = PredictedRoom(opp, meet.x, meet.y, meet.time);
            if (room < _c.MatchReqRunRoom || atBall < 2.5) return 0;
            foreach (var q in h.Own.Pitch)
            {
                if (q == p || q == h) continue;
                double gap = Dist(q.X, q.Y, x, y);
                double next = Dist(q.X + q.VX * 0.8, q.Y + q.VY * 0.8, x, y);
                if (next < 4) return 0;
                // Takım arkadaşı ve onu izleyen rakip alanı terk ediyorsa ikinci
                // koşuyu yalnızca şu anki uzaklığa bakarak iptal etme.
                if (gap < 5 && (next < 5.5 || next - gap < 1.5 || meet.time < 0.8 ||
                    !DrawsMarker(q, opp, x, y))) return 0;
                if (CutsAcrossRun(p, x, y, q, 6)) return 0;
            }
            double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)) / 60.0;
            double weight = 0.25 + 0.55 * read;
            var marker = Nearest(opp.Index, x, y, 8);
            return (1 - weight) * (end + room / 9) + weight * (lane + atBall / 9)
                + 0.8 * lane * VacatedSpace(h, p, x, y) + 0.8 * end * BlindSide(h, p, marker, x, y);
        }

        // Karar ve vuruş aynı adresi kullanır. Koşu yolu kapandıysa ayağa pas seçeneği kalır.
        private (double x, double y, double open) RunAim(PS h, PS m, TS opp, double distance)
        {
            bool request = _tm < m.ReqUntil;
            var point = RunPoint(h, m, request ? m.ReqX : m.RunX, request ? m.ReqY : m.RunY, distance, 0);
            double open = LaneOpenTo(h, point.x, point.y, opp);
            double feet = LaneOpen(h, m, opp, false);
            if (feet > open + 0.25 || (feet >= open && PredictedRoom(opp, point.x, point.y, point.time) < 2.0))
                return (m.X, m.Y, feet);
            return (point.x, point.y, open);
        }

        /// <summary>Yerden pas hattına rakiplerin en yakın (yetişme payı düşülmüş) uzaklığı. Topun üstündeki (1 m) rakip sayılmaz; alıcının (verilmişse) hizasındaki / arkasındaki markajcı sayılmaz.</summary>
        private double GroundLaneMinD(PS h, double ax, double ay, double bx, double by, TS opp, PS receiver, double reach = 4.0, PS skip = null)
        {
            double vx = bx - ax, vy = by - ay; double len2 = vx * vx + vy * vy; if (len2 < 0.01) return 99;
            double len = Math.Sqrt(len2), minD = 99, readK = ReadK;
            foreach (var o in opp.Pitch)
            {
                if (o == skip) continue;
                bool near = Dist(o, h) < 6;
                for (int k = 0; k < (near ? 2 : 1); k++)
                {
                    double ox = o.X + (k == 1 ? o.VX * 0.5 : 0), oy = o.Y + (k == 1 ? o.VY * 0.5 : 0);
                    double t = ((ox - ax) * vx + (oy - ay) * vy) / len2;
                    if (t < 0.02 || t > 1.0 || Dist(ox, oy, ax, ay) < 1.0) continue;
                    if (receiver != null && Dist(ox, oy, bx, by) < 2.0 && t * len >= len - 0.8) continue;
                    double tb = t * len / (15.0 * BallK) * (1 + readK);   // topun o noktaya varış süresi + savunmacının pas okuma payı
                    double px = ax + vx * t, py = ay + vy * t; double d = Math.Max(0, Dist(ox, oy, px, py) - reach * tb);
                    if (d < minD) minD = d;
                }
            }
            return minD;
        }

        /// <summary>Pas hattının açıklığı: rakiplerin pas doğrusuna en yakın uzaklığı (havadan pasta yalnızca varış bölgesi).</summary>
        private double LaneOpen(PS h, PS m, TS opp, bool lofted)
        {
            double ax = _b.Holder == h ? _b.X : h.X, ay = _b.Holder == h ? _b.Y : h.Y, bx = m.X, by = m.Y;   // hat topun bulunduğu yerden başlar (oyuncunun 1,4 m önü) — uçuş da oradan başlar
            if (!lofted) return GroundLaneOpen(GroundLaneMinD(h, ax, ay, bx, by, opp, m));
            double vx = bx - ax, vy = by - ay; double len2 = vx * vx + vy * vy; if (len2 < 0.01) return 1;
            double minD = 99, tf = Math.Min(2.0, Math.Sqrt(len2) / 17.0);   // uçuş süresi (en çok 2 sn): rakipler varışa kadar koşar — varış bölgesi şimdiki VE o zamanki yerlerle ölçülür (kötüsü)
            foreach (var o in opp.Pitch)
            {
                for (int k = 0; k < 2; k++)
                {
                    double ox = o.X + (k == 1 ? o.VX * tf : 0), oy = o.Y + (k == 1 ? o.VY * tf : 0);
                    double t = ((ox - ax) * vx + (oy - ay) * vy) / len2;
                    if (t < 0.75 || t > 1.0) continue;   // havadan pasta yalnızca varış bölgesi
                    double px = ax + vx * t, py = ay + vy * t; double d = Dist(ox, oy, px, py);
                    if (d < minD) minD = d;
                }
            }
            return Clamp(minD / 4.5, 0, 1);
        }

        /// <summary>Taç menzilini uzun taç becerisi ve güç belirler. Önce 6 m ötesindeki serbest alıcılar değerlendirilir.
        /// × ilerleme (0,6 + 0,3 × ileri/20 m) × uzaklık (8 m altı ×0,7, 18 m üstü ×0,8) × içeri (çizgiden 3 m+ içerideki alıcı ×1,1) × yaratıcılık; ×(0,85 + 0,3 kura). Rakip ceza sahasına (hx > 80, 15 m+) uzun taç: kafası iyi alıcı ×1,3.
        /// Aday yoksa en yakın arkadaşa. Ofsayt yoktur. Yorum satırı ve olay yok — maçta ~40 taç.</summary>
        private void ThrowIn(PS h, TS t, TS opp, double hx, double hy)
        {
            double range = _c.MatchThrowRange * (0.64 + 0.45 * h.A.Fm(Attr.LongThrows) / 20.0 + 0.18 * h.A.Fm(Attr.Strength) / 20.0);
            PS best = null; double bu = -1;
            foreach (var m in t.Pitch)
            {
                if (m == h || m.Gk) continue;
                double d = Dist(h, m); if (d < 6 || d > range) continue;   // 6 m'den yakına taç atılmaz (atış görünsün: 9 m/s'yle 0,7 sn+ havada)
                var rp = Nearest(1 - h.Team, m.X, m.Y, 6.0);
                double recv = rp == null ? 1.0 : 0.3 + 0.7 * Clamp((Dist(rp, m) - 2.0) / 4.0, 0, 1);
                double mx = Gx(h.Team, m.X), my = Gy(h.Team, m.Y);
                double u = recv * (0.6 + 0.3 * Clamp((mx - hx) / 20.0, -1, 1)) * (d < 8 ? 0.7 : d > 18 ? 0.8 : 1.0) * (Math.Abs(my - 34) < Math.Abs(hy - 34) - 3 ? 1.1 : 1.0) * (0.8 + 0.2 * m.Comp[(int)Comp.Create] / 20.0);
                if (hx > 80 && d >= _c.MatchThrowAerialFrom && mx > 88.5 && Math.Abs(my - 34) < 20.16) u *= 0.8 + 0.5 * m.Comp[(int)Comp.Aerial] / 20.0;   // uzun taç ceza sahasına: kafası iyi alıcıya
                u *= 0.85 + 0.3 * Rnd();
                if (u > bu) { bu = u; best = m; }
            }
            if (best == null) { double nd = 1e9; foreach (var m in t.Pitch) { if (m == h || m.Gk) continue; double d = Dist(h, m); if (d < nd) { nd = d; best = m; } } }
            if (best == null) { h.Throwing = false; h.MustPass = false; Loose(_b.X, _b.Y, 0, 0, h.Team); return; }
            Throw(h, best);
        }

        /// <summary>Taç atışında uzaklık arttıkça isabette uzun taç becerisi daha fazla önem taşır.
        /// kısa taç (MatchThrowAerialFrom 15 m altı) varışta hava düellosu değil kontrol. Pas sayılır (pas isabeti tutarlı kalsın), vuruş sesi yok (Kick bayrağı yok), ofsayt yok. Atıcı 1 sn içinde sahaya girer.</summary>
        private void Throw(PS h, PS m)
        {
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false));
            double d0 = Dist(h, m), speed = 9.0 * BallK, lead = Math.Min(2.0, d0 / speed) * 0.6;
            double tx = m.X + m.VX * lead, ty = m.Y + m.VY * lead;
            double longShare = Clamp((d0 - 6) / 12, 0, 1);
            double accuracy = (1 - longShare) * h.A.Fm(Attr.Passing) + longShare * h.A.Fm(Attr.LongThrows);
            double err = (0.4 + 0.6 * (1.0 - Eff(h, accuracy) / 20.0)) * t.ShErr;
            OnSkillSample?.Invoke(h.P.Id, "LongThrows", d0);
            tx += Gauss() * err; ty += Gauss() * err;
            tx = Clamp(tx, 0.5, L - 0.5); ty = Clamp(ty, 1.0, W - 1.0);
            double d = Dist(_b.X, _b.Y, tx, ty);
            SamplePass(h, tx, ty, "throw");
            _b.State = BallState.Flight; _b.PassFlight = true; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.4 / BallK, d / speed);
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = true; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; TouchBall(h); _thru = false;
            h.Throwing = false; h.MustPass = false; h.OutsideUntil = _tm + 1.0; h.TX = h.X; h.TY = h.Y;
        }

        // Yalnız baskıdan gelen ek sapmayı ölçekle. Boş alandaki teknik hata korunur.
        private double PassStress(PS h) => 1 - 0.60 * ComposureEdge(h);

        private double DeliveryError(PS h) =>
            1 + ClosingPressure(h) * PassStress(h) * Math.Max(0, _c.MatchPressedPassErr - 1);

        private double OutletRoom(PS gk, PS receiver, double seconds)
        {
            double lead = Math.Min(2.5, seconds) * 0.6;
            return PredictedRoom(_t[1 - gk.Team], receiver.X + receiver.VX * lead,
                receiver.Y + receiver.VY * lead, seconds);
        }

        private bool ThrowTo(PS gk, PS receiver, double distance)
        {
            if (distance > 25 || Gx(gk.Team, gk.X) > 16.5 || Math.Abs(gk.Y - 34) > 20.16) return false;
            double time = distance / ((10 + 0.14 * distance) * BallK);
            double room = OutletRoom(gk, receiver, time);
            double advantage = gk.A.Fm(Attr.Throwing) - gk.A.Fm(Attr.Kicking);
            return room >= 2.5 && distance <= Clamp(20 + 0.50 * advantage + 0.6 * (room - 5), 9, 25);
        }

        // Hesap salt okunur. Sapma örneği ve ayak etiketi yalnız pas gerçekten verilirse yazılır.
        private (double error, double y, double pressure, double sensitivity, double footRush, int cbSide, double sample)
            PassError(PS h, PS m, double tx, double ty, double d0, bool lofted, bool byHand, bool restart, bool protectedRelease)
        {
            var t = h.Own;
            double passing = h.Gk ? 0.8 * h.A.Fm(Attr.Kicking) + 0.2 * h.A.Fm(Attr.Passing) : h.A.Fm(Attr.Passing);
            double shortPass = byHand ? 0.85 * h.A.Fm(Attr.Throwing) + 0.15 * h.A.Fm(Attr.Composure)
                : h.Gk ? 0.45 * h.A.Fm(Attr.Kicking) + 0.35 * h.A.Fm(Attr.Passing) + 0.20 * h.A.Fm(Attr.Composure)
                : h.Comp[(int)Comp.BuildUp];
            // Yerden pasın zorluğu 25 metrede bir anda değişmesin. Elle dağıtım ve kaleci vuruşu ayrı kalır.
            bool openPlay = !h.Gk && !restart;
            double pressure = protectedRelease ? 0 : openPlay || h.Gk ? ClosingPressure(h)
                : Nearest(1 - h.Team, h.X, h.Y, 2.0) != null ? 1 : 0;
            double rangeWeight = lofted ? 1 : byHand ? 0 : Clamp((d0 - 19) / 12, 0, 1);
            double shortError = 0.8 * (1.35 - 0.7 * Execution(h, shortPass, pressure) / 20.0) * (0.7 + 0.6 * t.D.Tempo);
            double longError = (0.8 + 1.8 * (1 - Execution(h, passing, pressure) / 20.0)) * (0.78 + 0.45 * t.D.Tempo)
                * (lofted && d0 > 30 ? 1 + (d0 - 30) / 40.0 : 1.0);
            double err = rangeWeight >= 1 ? longError : shortError + (longError - shortError) * rangeWeight;
            double inset = lofted ? 2.0 * _c.MatchPassInset : _c.MatchPassInset; if (ty < inset) ty = inset; else if (ty > W - inset) ty = W - inset;   // taç çizgisinin dibindeki alıcıya pas içeriden (yerden MatchPassInset 1,5 m, havadan iki katı): sapan pas taça çıkar — alıcı içeri adım atar
            // STOPER TARAFI (karar): DCL'deki sağ ayaklı / DCR'deki sol ayaklı stoper ters tarafta oynar — aceleci (hatalı) pas olasılığı eksik zayıf ayak yıldızı başına MatchFootSideRushed artar (5★: fark yok; ortadaki DC etkilenmez).
            int cbSide = h.Row == 4 && (h.Col == 1 || h.Col == 3) ? ((h.Col == 1) == (h.P.PreferredFoot == Foot.Left) ? 1 : 2) : 0;
            double footRush = 1;
            err *= t.ShErr * (openPlay ? PassScatter(h, m, pressure) : 1);
            if (!lofted && !h.Gk && !restart)
                err *= 1 + 0.25 * _c.MatchReceptionErr * Clamp((Dist(tx, ty, m.X, m.Y) - 3) / 6, 0, 1);
            if (t.D.Counter > 0.5 && Gx(h.Team, m.X) > Gx(h.Team, h.X) + 6 && CounterActive(h.Team)) err *= 1 + _c.MatchCounterPassErr * (t.D.Counter - 0.5) * 2;   // kontrada aceleyle verilen ileri pas daha çok sapar (Counter-attack ×1,25'e kadar): "top kaybetme olasılığı artar"
            double sensitivity = openPlay || h.Gk ? PassStress(h) : 1;
            if (openPlay)
            {
                double awkward = FootCost(h, tx, ty, pressure);
                err *= 1 + 0.22 * awkward;
                if (cbSide != 0) footRush += _c.MatchFootSideRushed * 4 * awkward * pressure;
                if (!lofted && m.P.Id == h.ReceivedFrom && _tm < m.RunUntil && _tm - h.ReceivedAt <= Dt)
                    err *= 1 + TouchCue(h) * (0.30 + 0.25 * pressure);
            }
            if (h.Gk)
            {
                err *= 1 + pressure * sensitivity * (_c.MatchPressedPassErr - 1);
            }
            else if (pressure > 0 || rangeWeight > 0)
            {
                double technique = 12 - h.A.Fm(Attr.Technique);
                double free = 1 + 0.016 * technique * rangeWeight;
                double tight = (1 + 0.022 * technique) * (1 + sensitivity * (_c.MatchPressedPassErr - 1));
                // İyi teknik presin zararını azaltabilir, pres pası daha isabetli yapamaz.
                if (openPlay) tight = Math.Max(free, tight);
                err *= free + pressure * (tight - free);
            }
            // Talimat kimin ne kadar yaklaşacağını belirler. Pas hatası gerçek baskıdan gelir.
            // Yakın mesafede de teknik ve mesafe farkı vardır. Uzun pasın
            // mesafe/teknik etkisi yukarıdaki uzun pas bileşeninde zaten var.
            if (openPlay)
                err *= 1 + (1 - rangeWeight) * (0.008 * (12 - h.A.Fm(Attr.Technique)) * (1 - pressure)
                    + 0.20 * Clamp((d0 - 14) / 14, -1, 1));
            double sample = err;
            var mk = NearestOutfield(1 - h.Team, m.X, m.Y, 2.5);
            if (mk != null && _tm >= mk.BeatenUntil)
            {
                double contact = Clamp((2.5 - Dist(mk, m)) / 1.7, 0, 1);
                double quality = mk.A.Fm(Attr.Marking) / 20.0;
                err *= 1 + _c.MatchMarkRecvErr * contact * (0.1 + 0.3 * quality);
            }
            // aceleye gelen pas (tempo): yüksek tempoda pasların bir bölümü yanlış ağırlıkta / yanlış yöne çıkar — olasılık 0,015 + 0,06 × (T − 0,5) × 2 (T 0,5: %1,5 · 0,64: %3,2 · ≤ 0,375: 0) × (1,3 − 0,6 × kurma/20) × (baskıda ×1,6); top alıcının yanındaki rakibe doğru gider, hız ×0,6–1,3 — "more likely to be rushed into a bad pass"
            return (err, ty, pressure, sensitivity, footRush, cbSide, sample);
        }

        // Önce koşu veya ayağa pas hedefi seçilir. Güç ve yön sapması, sahaya
        // göre değil topun gidiş doğrultusunda, iki bağımsız örnekle uygulanır.
        private (double x, double y) DeliveryPoint(PS h, PS m, double x, double y,
            double depthError, double sideError, bool rushed, bool byHand)
        {
            double dx = x - _b.X, dy = y - _b.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            double ux = length > 0.01 ? dx / length : (h.Team == 0 ? 1 : -1);
            double uy = length > 0.01 ? dy / length : 0;
            double crossing = Clamp(Math.Abs(m.VY * ux - m.VX * uy) / 7, 0, 1);
            double across = byHand ? 0 : Clamp(Math.Abs(h.VY * ux - h.VX * uy) / 7, 0, 1);
            double back = byHand ? 0 : Clamp(-(h.VX * ux + h.VY * uy) / 7, 0, 1);
            double depth = Gauss() * depthError * (1.08 + 0.20 * back) * (rushed ? 2.6 : 1);
            double lateral = Gauss() * sideError * (0.90 + 0.20 * across + 0.15 * crossing) * (rushed ? 2.1 : 1);
            return (x + ux * depth - uy * lateral, y + uy * depth + ux * lateral);
        }

        private void Pass(PS h, PS m, bool lofted, bool restart) => ReleasePass(h, m, lofted, restart, false);

        private void ReleasePass(PS h, PS m, bool lofted, bool restart, bool corner)
        {
            double d0 = Dist(h, m);
            if (!restart && !h.MustPass) CreditClosedLane(h, m);
            bool protectedRelease = h.Gk && (h.GkHands || _gkKick == h);
            bool byHand = h.Gk && h.GkHands && !restart && !lofted && _gkKick != h && ThrowTo(h, m, d0);
            h.GkHands = false;
            if (corner) ClearOffside(); else MarkOffside(h, m);   // ofsaytsa pas yine oynanır: düdük alıcı topla buluşunca
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (Diag) DbgFirstPass(h, Dist(h, m));
            if (lofted && Math.Abs(Gy(h.Team, m.Y) - Gy(h.Team, h.Y)) >= 25) t.LastSwitchAt = _tm;   // kanat değişimi sayacı
            _b.Switch = Math.Abs(m.Y - h.Y) >= 25 && Dist(h, m) >= 25;
            if (Diag) DiagPass(h, m);
            // alıcının önüne: topun uçuş süresi kadar ilerisine (alıcı koşarak buluşur)
            double speed = lofted ? 17.0 * (1 + _c.MatchTempoPass * (t.D.Tempo - 0.5)) * BallK : GroundSpeed(h, d0);
            if (byHand) speed = (10 + 0.14 * d0) * BallK;
            if (Diag) { DbgTp[h.Team, 2] += speed; DbgTp[h.Team, 3]++; }
            double lead = Math.Min(2.5, d0 / speed) * 0.6;   // alıcının yetişebileceği kadar öne (pas alımı talimatı buna dokunmaz: ayağa oynamak için öndeki payı yarılamak topu alıcının arkasına düşürüyordu — pas isabeti ve şut düşmüştü)
            double tx = m.X + m.VX * lead, ty = m.Y + m.VY * lead;
            _runRecv = null;
            if (!lofted && !h.Gk && !restart && !h.MustPass && (HasPassRun(m) || m.VX * m.VX + m.VY * m.VY > 0.25))
            {
                var aim = ShortAim(h, m, _t[1 - h.Team], d0);
                if (HasPassRun(m)) DbgReq[_tm < m.ReqUntil ? 1 : 3]++;
                tx = aim.x; ty = aim.y;
                if (HasPassRun(m) && Dist(tx, ty, m.X, m.Y) > 0.5) _runRecv = m;
            }
            // isabet pas verenin niteliğinden: kısa pas (25 m içinde, yerden) kurma bileşiğiyle (ağırlıklı kısa pas) σ 0,52–0,94 m; uzun / havadan pas uzun pas niteliğiyle σ 0,8–2,4 m — düşük tempo daha isabetli
            bool openPlay = !h.Gk && !restart;
            var spread = PassError(h, m, tx, ty, d0, lofted, byHand, restart, protectedRelease);
            double err = spread.error, pressure = spread.pressure, sensitivity = spread.sensitivity;
            double footRush = spread.footRush;
            int cbSide = spread.cbSide;
            ty = spread.y;
            _b.FootTag = (byte)cbSide; _b.FootTagBy = h; _b.FootTagAt = _tm; if (Diag && cbSide != 0) DbgFoot[cbSide == 1 ? 0 : 2]++;
            if (h.Gk) OnSkillSample?.Invoke(h.P.Id, byHand ? "Throwing" : "Kicking", spread.sample);
            else if (pressure > 0 || lofted || d0 > 19) OnSkillSample?.Invoke(h.P.Id, "Technique", spread.sample);
            double rushFactor = 1 + pressure * sensitivity * (_c.MatchPressedRushed - 1);
            // Talimatın ek riski ancak alıcının koşusuna oynanıyorsa geçerli.
            // Duran adama aynı hedefle atılan iki pas aynı acele hatasına sahip.
            bool intoRun = (m.VX * m.VX + m.VY * m.VY > 0.25 || HasPassRun(m))
                && Dist(tx, ty, m.X, m.Y) > 0.5;
            double receptionRisk = intoRun ? 1 + _c.MatchReceptionErr * (t.D.Reception - 0.5) : 1;
            bool rushed = !h.MustPass && Rnd() < Clamp(0.015 + 0.06 * (t.D.Tempo - 0.5) * 2, 0, 0.1) * (1.3 - 0.6 * Eff(h, h.Comp[(int)Comp.BuildUp]) / 20.0) * rushFactor * (openPlay ? 1 - pressure * h.Prep.Rush : 1) * receptionRisk * footRush;   // pas alımı: aceleci pas Pass to feet ×0,75, Pass into space ×1,25 ("more likely to give the ball away")
            double aimX = tx, aimY = ty;
            if (rushed)
            {
                speed *= 0.6 + 0.7 * Rnd();
                if (Diag) { DbgTempo[h.Team, 5]++; if (cbSide != 0) DbgFoot[cbSide == 1 ? 12 : 13]++; }
            }
            (tx, ty) = DeliveryPoint(h, m, aimX, aimY, err, err, rushed, byHand);
            double d = Dist(_b.X, _b.Y, tx, ty);
            SamplePass(h, tx, ty, restart ? "restart" : byHand ? "keeper" : "pass");
            OnPassExecution?.Invoke((h.Team, h.P.Id, m.P.Id,
                !h.MustPass && Math.Min(m.Y, W - m.Y) < _c.MatchTouchZone && Gx(h.Team, m.X) > Gx(h.Team, h.X) + 4,
                rushed, aimX, aimY, tx, ty));
            _b.State = BallState.Flight; _b.PassFlight = true; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.3 / BallK, d / speed);
            _b.Lofted = lofted; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Throw = false; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; TouchBall(h); if (byHand) BeginDelivery(h, true); _kick = !byHand; _thru = false; _b.Rushed = rushed;
            _b.PressedBy = restart || byHand ? null : PressAtRelease(h);
            if (lofted && d > 30) t.Stats.LongBalls++;
            if (!lofted && d0 < 20) OneTwo(h, m);
            if (h.Gk) { t.GkPasses++; if (lofted) t.GkLong++; }
            h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Orta (korner / kanat / serbest vuruş): ceza sahasına havadan; varışta hava düellosu, kazanan kafayı vurur.</summary>
        private static double EarlyCrossBias(double frequency, double depth) =>
            (frequency - 0.5) * 2 * Clamp((88 - depth) / 10, 0, 1);

        private PS CrossBlocker(PS h)
        {
            foreach (var o in _t[1 - h.Team].Pitch)
                if (!o.Gk && _tm >= o.BeatenUntil && Dist(o, h) < 1.8 && Gx(h.Team, o.X) > Gx(h.Team, h.X) - 0.5)
                    return o;
            return null;
        }

        private double CrossBlockChance(PS blocker) => blocker == null ? 0 :
            Clamp(_c.MatchCrossBlock * (0.6 + 0.8 * Eff(blocker, blocker.Comp[(int)Comp.Defend]) / 20.0), 0, 1);

        // Aynı hedef için karar, orta türü ve alıcı seçiminde aynı eşleşmeyi kullan.
        private double CrossTime(double d, bool low) =>
            Math.Max((low ? 0.5 : 0.8) / BallK, d / ((low ? 22.0 : 16.0) * BallK));

        // Hareketli alıcı için uçuş süresi ve koşu mesafesi birbirine bağlı.
        // Pasın atıldığı andaki hızını kullan, koşunun sonunu aşma.
        private (double x, double y, double time, double fit) CrossMeet(PS h, PS p, bool low)
        {
            double time = CrossTime(Dist(h, p), low);
            double dx = p.TX - p.X, dy = p.TY - p.Y, route = Math.Sqrt(dx * dx + dy * dy);
            double along = route > 0.1 ? (dx * p.VX + dy * p.VY) / route : 0;
            double x = p.X, y = p.Y;
            if (p.BoxOn && along > 0.5)
            {
                for (int i = 0; i < 2; i++)
                {
                    double f = Math.Min(1, along * time / route);
                    x = p.X + f * dx; y = p.Y + f * dy;
                    time = CrossTime(Dist(h.X, h.Y, x, y), low);
                }
            }
            else
            {
                double lead = Math.Min(time, 1.1);
                x += p.VX * lead; y += p.VY * lead;
            }
            double gx = Gx(h.Team, Clamp(Gx(h.Team, x), 88, 97)), gy = Clamp(y, 26, 42);
            return (gx, gy, time, Clamp(1 - Dist(x, y, gx, gy) / 9, 0, 1));
        }

        private (double high, double ground) CrossRoutes(PS h, PS receiver, TS opp)
        {
            var air = CrossMeet(h, receiver, false);
            var low = CrossMeet(h, receiver, true);
            double x = air.x, y = air.y, flight = air.time;
            double room = PredictedRoom(opp, x, y, flight);
            double contest = Clamp((5.5 - room) / 4.5, 0, 1);
            var marker = NearestOutfield(opp.Index, x, y, 7);
            double high = 0.87;
            if (marker != null)
                high += contest * (AerialChance(receiver, marker, x, y, flight, 0.60) - high);
            if (opp.Gk != null && KeeperReady(opp.Gk))
                high *= 1 - 0.62 * Clamp((7 - Dist(opp.Gk.X, opp.Gk.Y, x, y)) / 5, 0, 1);
            double pressure = Clamp((5.5 - PredictedRoom(opp, low.x, low.y, low.time)) / 4.5, 0, 1);
            double ground = (0.18 + 0.72 * LaneOpenTo(h, low.x, low.y, opp, 2.5)) * (1 - 0.45 * pressure);
            double finish = (receiver.Comp[(int)Comp.Finish] - receiver.Comp[(int)Comp.Heading]) / 20;
            return (high * air.fit, ground * low.fit * Clamp(1 + finish, 0.65, 1.30));
        }

        private double LowCrossChance(PS h)
        {
            double depth = Gx(h.Team, h.X);
            double chance = 0.25 + 0.25 * Clamp((depth - 80) / 12, 0, 1);
            double high = 0, ground = 0;
            foreach (var r in h.Own.Pitch)
            {
                if (r.Gk || r == h || Gx(h.Team, r.X) < 80 || Math.Abs(r.Y - 34) > 20) continue;
                var route = CrossRoutes(h, r, _t[1 - h.Team]);
                high = Math.Max(high, route.high);
                ground = Math.Max(ground, route.ground);
            }
            double read = (h.A.Fm(Attr.Decisions) + h.A.Fm(Attr.Vision)) / 40.0;
            return Clamp(chance + (0.36 + 0.40 * read) * (ground - high), 0.08, 0.85);
        }

        private void Cross(PS h, bool corner, bool setPiece = false) => DeliverCross(h, corner, setPiece, null);

        private void DeliverCross(PS h, bool corner, bool setPiece, PS selected)
        {
            var t = _t[h.Team]; var D = t.D;
            bool low = selected == null && !corner && Rnd() < (setPiece ? 0.25 : LowCrossChance(h));
            // hedef: nitelik (kafa / bitirme) + YER — boşta olan (3 m'de rakip yok) +6, uzak direk tarafındaki +3 (ortacıdan uzak taraf), rastgele 6: en iyi kafacı her ortanın adresi olmaz, boştaki kanat / hücum ortası da bulur
            double hy0 = Gy(h.Team, h.Y);
            var target = selected ?? t.Pitch.Where(p => p != h && !p.Gk && Gx(h.Team, p.X) > 80)
                .OrderByDescending(p => (corner || setPiece ? 0 : 16 * (low ? CrossRoutes(h, p, _t[1 - h.Team]).ground : CrossRoutes(h, p, _t[1 - h.Team]).high))
                    + (low ? p.Comp[(int)Comp.Finish] : p.Comp[(int)Comp.Heading]) * 0.7 + (Nearest(1 - h.Team, p.X, p.Y, 3.0) == null ? 6 : 0) + ((Gy(h.Team, p.Y) > 34) != (hy0 > 34) ? 3 : 0) + Rnd() * 6).FirstOrDefault()
                      ?? t.Pitch.Where(p => p != h && !p.Gk).OrderByDescending(p => Gx(h.Team, p.X)).FirstOrDefault();
            if (target == null) { h.NextDecision = _tm; return; }
            if (corner) ClearOffside(); else MarkOffside(h, target);
            // blok: ortacının 1,8 m içindeki, kaleye doğru önündeki savunmacı ortayı MatchCrossBlock × (0,6 + 0,8 × Defend/20) ile gövdesine alır — top çizgiye doğru seker (3–7 m/s, 1,5–8 m: çizgi dibinden taç, içeriden sahipsiz top); kornerde yok
            if (!corner)
            {
                var blk = CrossBlocker(h);
                if (blk != null && Rnd() < CrossBlockChance(blk))
                {
                    t.Crosses++; _t[blk.Team].Stats.Interceptions++; blk.Rec.Points += 0.02; _intercept = blk.P.Id;
                    double byl = L - Gx(h.Team, h.X);   // ortacının kale çizgisine uzaklığı
                    DbgCrossBlock[byl < 6 ? 0 : byl < 12 ? 1 : byl < 18 ? 2 : byl < 25 ? 3 : 4]++;
                    Emit(MatchEventType.Interception, h.Team, lane: LaneOf(h.Team, h.Y), phase: PhaseOf(h.Team, h.X), player: h.P.Id, other: blk.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"{Surname(blk.P.Name)} blocks the cross" : "");
                    // kesilen ortadan korner (karar): çizgiye yakın kesilen ortanın çoğu, uzaktakinin azı savunmacıdan kale çizgisinin arkasına sapar (MatchCrossBlockCorner) — gerçekte kornerlerin en büyük kaynağı
                    if (Rnd() < LerpC(_c.MatchCrossBlockCorner, _c.MatchCrossBlockCornerDist, byl, 0)) CrossBlockBehind(blk, h);
                    else { double outY = (h.Y < 34 ? -1 : 1) * (3.0 + 4.0 * Rnd()); TouchBall(blk); _b.Holder = null; Loose(_b.X, _b.Y, (h.Team == 0 ? -1 : 1) * (1.0 + 2.0 * Rnd()), outY, blk.Team, 0, 0, 1); }
                    h.NextDecision = _tm + 0.5; h.TX = h.X; h.TY = h.Y;
                    return;
                }
            }
            // orta: sapma orta niteliğinden — Crossing 20 → σ 1,2 m, 10 → σ 2,5 m, 5 → σ 3,2 m (2 + 3,5 × (1 − nitelik/20) idi: ortaların %44'ü hücumcudan 4 m uzağa düşüp düellosuz uzaklaştırılıyordu, şuta dönen orta %11 — gerçek ~%20); ceza sahasının içinde kalır
            double errC = 1.2 + 2.6 * (1.0 - Execution(h, h.Comp[(int)(corner ? Comp.Corner : Comp.Cross)], corner || setPiece ? 0 : ClosingPressure(h)) / 20.0);   // kornerde korner bileşiği (Corners ağırlıklı), açık oyunda ve serbest vuruşta orta bileşiği
            // KORNER TEHLİKESİ: korneri atanın korner bileşiği bu kornerden vurulan kafanın xG'sini çarpar — 1 + MatchCornerDangerSlope × (bileşik − MatchCornerDangerRef), en az 0 (Xg okur; ortalama kornercide 1)
            _b.DeliveryMul = corner ? Math.Max(0, 1 + _c.MatchCornerDangerSlope * (h.Comp[(int)Comp.Corner] - _c.MatchCornerDangerRef)) : 1;
            double hx0 = Gx(h.Team, h.X); if (!corner && hx0 < _c.MatchEarlyCrossFrom) errC *= 1 + _c.MatchEarlyCrossErr * (_c.MatchEarlyCrossFrom - hx0);   // erken orta (74 m gerisinden): uzun uçuş, sapma ×(1 + 0,05 × (74 − x)) — 68 m'den ×1,3, 63 m'den ×1,55; erken orta çok ama isabetsiz (Hit early crosses: hacim ↑, kalite ↓)
            // Ters ayak ortanın sapmasını artırır. Aynı kusur kafacının bitiriciliğine yeniden uygulanmaz.
            int crossFoot = corner || setPiece ? 0 : ((hy0 < 34) == (h.P.PreferredFoot == Foot.Left) ? 3 : 4);
            if (corner || setPiece) errC *= 1 - h.Prep.Delivery;
            else if (!h.Gk) errC *= DeliveryError(h);
            _b.FootTag = (byte)crossFoot; _b.FootTagBy = h; _b.FootTagAt = _tm; if (Diag && crossFoot != 0) DbgFoot[crossFoot == 3 ? 4 : 8]++;
            // teslim bölgesi: ceza sahasında dokuz aday nokta (yakın direk, penaltı noktası, uzak direk, altıpas ve ceza yayı önü); puan = 4 m içindeki takım arkadaşı − 1,3 × rakip (+ kafacıya yakınlık) — en iyisine, orta niteliğinden sapmayla
            double bestS = double.NegativeInfinity, cx = 94, cy = 34;
            var meet = CrossMeet(h, target, low);
            bool running = !corner && !setPiece && target.BoxOn && meet.fit > 0 &&
                (target.TX - target.X) * target.VX + (target.TY - target.Y) * target.VY > 0;
            double forward = Gx(h.Team, meet.x), side = Gy(h.Team, meet.y);
            int zone = (forward >= 95 ? 0 : forward >= 90.5 ? 3 : 6) + 1
                + (side > 38 ? 1 : side < 30 ? -1 : 0) * (hy0 > 34 ? 1 : -1);
            // Seçilen koşucuya ortala. Boş bir bölgeye ikinci bir hedef seçme.
            if (selected != null) { cx = forward; cy = side; }
            else for (int k = 0; k < 9; k++)
            {
                double px = k < 3 ? 97 : k < 6 ? 93 : 88, py = 34 + (k % 3 - 1) * 8 * (Gy(h.Team, h.Y) > 34 ? 1 : -1);
                // Dokuz bölgeyi koru. Koşucunun bölgesinde sabit merkez yerine
                // buluşma noktasını ve o noktadaki boşluğu değerlendir.
                if (running && k == zone) { px = forward; py = side; }
                double gx2 = Gx(h.Team, px), gy2 = Gy(h.Team, py); double sc = 0;
                foreach (var q in t.Pitch)
                {
                    if (q == h || q.Gk) continue;
                    double dq = running && q == target ? Dist(meet.x, meet.y, gx2, gy2) : Dist(q.X, q.Y, gx2, gy2);
                    if (dq < 4) sc += 1 + (q == target ? 0.5 : 0) + 0.1 * (4 - dq);
                }
                foreach (var q in _t[1 - h.Team].Pitch) { double dq = Dist(q.X, q.Y, gx2, gy2); if (dq < 4) sc -= 1.3 + 0.1 * (4 - dq); }
                sc += Rnd() * 0.3;
                if (low && k < 3) sc -= 0.8;
                if (!corner && !setPiece)
                {
                    // Koşu yoluna kes. Kalabalık yakın direk yerine boşta kalan
                    // koşucuya yönel, yerden pasta kapalı koridoru tercih etme.
                    double lead = Math.Min(meet.time, 1.1);
                    double gap = running ? Dist(meet.x, meet.y, gx2, gy2)
                        : Dist(target.X + target.VX * lead, target.Y + target.VY * lead, gx2, gy2);
                    sc += 1.55 * Clamp(1 - gap / 10, 0, 1);
                    if (low) sc += 0.85 * LaneOpenTo(h, gx2, gy2, _t[1 - h.Team], 2.5);
                }   // yerden orta altıpasa değil, penaltı noktasına / ceza sahası önüne
                if (sc > bestS) { bestS = sc; cx = px; cy = py; }
            }
            if (!corner && !setPiece)
                errC *= 1 + 0.22 * FootCost(h, Gx(h.Team, cx), Gy(h.Team, cy), ClosingPressure(h));
            cx = Clamp(cx + Gauss() * errC, 88, 101); cy = Clamp(cy + Gauss() * errC, 16, W - 16);
            double tx = Gx(h.Team, cx), ty = Gy(h.Team, cy);
            double d = Dist(h.X, h.Y, tx, ty);
            SamplePass(h, tx, ty, corner ? "corner" : setPiece ? "restart" : "cross");
            _b.State = BallState.Flight; _b.PassFlight = true; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + CrossTime(d, low);
            // Hazırlanmış vuruşta tercih edilen ayağa yerleşilebilir. Çizginin dışına taşmayacak kadar kavis ver.
            _b.CrossBend = 0;
            if ((corner || setPiece) && !low)
            {
                double span = Math.Abs(_b.FY1 - _b.FY0);
                double bend = Math.Min(0.025 + 0.0015 * h.A.Fm(Attr.Technique), 0.22 * Math.Abs(_b.FX1 - _b.FX0) / Math.Max(1, span));
                _b.CrossBend = h.P.PreferredFoot == Foot.Left ? -bend : bend;
            }
            _b.Lofted = !low; _b.Chip = false; _b.IsShot = false; _b.IsCross = true; _b.Throw = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Receiver = target; _b.Passer = h; _b.LastTeam = h.Team; TouchBall(h); _b.Assist = h; _b.Chance = corner ? ChanceType.Corner : ChanceType.Header; _kick = true; _thru = false; _lastCrossTm = _tm;   // yerden orta: alıcı kafa vurmaz, ilk dokunuşta şut (kesme pası kuralı: AssistFromX)
            t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (!corner) t.Crosses++; h.TX = h.X; h.TY = h.Y;
        }
    }
}
