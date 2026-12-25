using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        /// <summary>Destekçi kimliği her karede en yakına göre değişmez: top aynı oyuncudayken kısa süre sabit tutulur.</summary>
        // Birim yön ve oyuncu konumları saha koordinatında. Sonuç koşuya dik, işaretli metre.
        private static double LaneSeparation(PS p, PS q, double ux, double uy)
        {
            double dx = q.X - p.X, dy = q.Y - p.Y, d2 = dx * dx + dy * dy;
            if (d2 >= 49) return 0;
            double across = ux * dy - uy * dx;
            if (Math.Abs(across) >= 3) return 0;
            double along = ux * q.VX + uy * q.VY;
            if (along < 1.5 || ux * p.VX + uy * p.VY < 1.5) return 0;
            double alignment = along / Math.Sqrt(q.VX * q.VX + q.VY * q.VY);
            double spread = ux * (q.VY - p.VY) - uy * (q.VX - p.VX);
            if (alignment <= 0.8 || across * spread > 0.3) return 0;
            double side = Math.Abs(across) > 0.15 ? -Math.Sign(across) : (p.Idx < q.Idx ? -1 : 1);
            return side * 2.0 * (1 - Math.Abs(across) / 3) * (1 - d2 / 49) * (alignment - 0.8) / 0.2;
        }

        private bool HasPassRun(PS p) => _tm < p.ReqUntil || _tm < p.RunUntil;

        // Hedefleri farklı olsa bile iki koşucu aynı anda aynı koridora girebilir.
        // İlk başlayan koşu korunur. Farklı zamanlarda kesişen yollar serbesttir.
        private bool CutsAcrossRun(PS p, double x, double y, PS q, double spacing)
        {
            bool request = _tm < q.ReqUntil;
            if (!request && _tm >= q.RunUntil) return false;
            double qx = request ? q.ReqX : q.RunX, qy = request ? q.ReqY : q.RunY;
            if (Dist(x, y, qx, qy) < spacing) return true;
            double horizon = Math.Min(2.0, (request ? q.ReqUntil : q.RunUntil) - _tm);
            double start = Dist(p, q);
            if (start > 2.5 + (p.MaxSpeed + q.MaxSpeed) * horizon) return false;

            (double x, double y) At(PS r, double tx, double ty, double time)
            {
                double dx = tx - r.X, dy = ty - r.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 0.1) return (r.X, r.Y);
                double tire = Tire(r), accel = RunAcceleration(r, tire);
                double cap = SprintLimit(r, tire, false);
                double v = Clamp((r.VX * dx + r.VY * dy) / len, -cap, cap);
                double fraction = Clamp(RunAdvance(r, v, cap, accel, time) / len, 0, 1);
                return (r.X + dx * fraction, r.Y + dy * fraction);
            }
            for (double at = Dt; at <= horizon; at += Dt)
            {
                var a = At(p, x, y, at);
                var b = At(q, qx, qy, at);
                if (Dist(a.x, a.y, b.x, b.y) < Math.Min(2.5, start)) return true;
            }
            return false;
        }

        // Yalnızca top hâlâ arkadaşındayken değerlendir. Bir adımlık gölge koşuyu bozmaz.
        private void ReviewRun(PS h, PS p, TS opp)
        {
            bool request = _tm < p.ReqUntil;
            double x = request ? p.ReqX : p.RunX, y = request ? p.ReqY : p.RunY;
            var meet = RunPoint(h, p, x, y, Dist(h, p), Math.Min(1.5, FeedDelay(h, x, y)));
            bool blocked = (PredictedRoom(opp, x, y, meet.time) < 2 || LaneOpenTo(h, x, y, opp) < 0.05)
                && (PredictedRoom(opp, meet.x, meet.y, meet.time) < 2 || LaneOpenTo(h, meet.x, meet.y, opp) < 0.05);
            if (blocked && p.BlockedRunAt == _tm - Dt)
            {
                p.ReqUntil = p.RunUntil = -1e9;
                p.BlockedRunAt = -1e9;
                return;
            }
            p.BlockedRunAt = blocked ? _tm : -1e9;
        }

        // Topa, markaja veya belirli bir koşuya atanmamış oyuncuların sorumlulukları.
        // Her kararda sahadaki gerçek mevkileri oku. Oyuncu değişikliği, eksik kadro
        // ve kullanıcı dizilişi için hazır diziliş adlarına ihtiyaç yok.
        private struct UnitShape
        {
            public PS Left, Right, Centre, Striker, LeftMid, RightMid;
            public int Backs, Forwards, Wingers, WideMids, CentralMids;
            public bool Pivot, Screen, Ten;
            public bool SingleOutlet => Forwards == 1 && !Ten && Pivot && WideMids == 2 &&
                LeftMid != null && RightMid != null;

            public static UnitShape Read(TS t, double bx)
            {
                var s = new UnitShape();
                foreach (var q in t.Pitch)
                {
                    if (q.Gk) continue;
                    if (q.Col == 0 || q.Col == 4)
                    {
                        if (q.Col == 0 && (s.Left == null || q.Row < s.Left.Row)) s.Left = q;
                        if (q.Col == 4 && (s.Right == null || q.Row < s.Right.Row)) s.Right = q;
                        if (q.Row == 1) s.Wingers++;
                        if (q.Row == 2) s.WideMids++;
                    }
                    else if (q.Row == 4) s.Backs++;
                    else if (q.Row == 3)
                    {
                        s.Pivot = true;
                        if (!q.Pressing && Gx(t.Index, q.X) < bx - 3) s.Screen = true;
                    }
                    else if (q.Row == 2)
                    {
                        s.CentralMids++;
                        if (q.Col == 1) s.LeftMid = q;
                        if (q.Col == 2) s.Centre = q;
                        if (q.Col == 3) s.RightMid = q;
                    }
                    else if (q.Row == 1) s.Ten = true;
                    else if (q.Row == 0) { s.Forwards++; s.Striker = q; }
                }
                return s;
            }
        }

        private bool WaitForSupport(PS p, in UnitShape s, double bx, PS holder)
        {
            if (p.Job != 0 || !s.SingleOutlet || bx < 35 || bx > 64) return false;
            var d = p.Own.D;
            if (d.Reception >= 0.75 || d.Direct >= 0.75) return false;
            double px = Gx(p.Team, p.X);
            double gap = Math.Min(Dist(p, s.LeftMid), Dist(p, s.RightMid));
            // Derine atılacak pas menzile girdiyse veya içlerden biri yetiştiyse
            // koşuyu serbest bırak. Yüksek tempo ve ileri oyun daha erken çıkarır.
            if (px - bx <= 11 + 4 * d.Forward || gap <= 14 + 4 * d.Tempo) return false;
            // Hat arkasına hemen oynanabilecek bir top varsa desteği bekletme.
            var opp = _t[1 - p.Team];
            double x = Gx(p.Team, px + 5), y = Clamp(p.Y + 0.6 * p.VY, 3, W - 3);
            if (Dist(holder.X, holder.Y, x, y) <= 26 + 12 * d.Direct &&
                PredictedRoom(opp, x, y, 0.8) >= 3 &&
                LaneOpenTo(holder, x, y, opp, 3.0, true) >= 0.35) return false;
            return true;
        }

        private static void UnitPosition(PS p, in UnitShape s, bool attack, double bx, double by,
            double limit, double back, bool recovering, PS arriving, ref double x, ref double y)
        {
            if (p.Job != 0) return;
            var d = p.Own.D;
            double side = Math.Sign(p.Col - 2);
            double flank = side * (by - 34);
            var wide = side < 0 ? s.Left : s.Right;
            double sync = 0.35 + 0.65 * (p.A.Fm(Attr.Teamwork) +
                p.A.Fm(attack ? Attr.OffTheBall : Attr.Positioning)) / 40.0;
            if (attack)
            {
                // Ters bek geriden çıkarken üçüncü emniyet oyuncusu olur.
                // Oyun ilerleyip kanat çizgiyi tuttuğunda içte pas istasyonu olur.
                if (p.Row == 4 && flank < -5 && s.Pivot && s.Wingers == 2 && s.Backs == 2 &&
                    s.Forwards == 1 && wide != null && wide.Row == 1 && p.FbRule <= 1 &&
                    bx >= 18 && bx < 78 && Gx(p.Team, wide.X) > bx - 4)
                {
                    double build = Clamp((48 - bx) / 14, 0, 1);
                    double tuck = sync * Clamp((-flank - 5) / 9, 0, 1);
                    x -= tuck * build * Clamp(x - bx + 6, 0, 9);
                    double inside = 34 + side * (12 + 4 * d.Width);
                    y += tuck * Clamp(inside - y, -7, 7);
                }
                if (bx < 35 || bx > 82) return;
                double go = sync * (0.45 + 0.75 * d.Forward);
                // Bir iç oyuncu yaklaşıyorsa forvet derinliği korur. İkisi de çok
                // gerideyse, top ilerleyene kadar santrafor hat arasına gelir.
                if (s.SingleOutlet)
                {
                    if (p == s.Striker && bx < 65 && d.Reception < 0.75 && d.Direct < 0.75)
                    {
                        double mid = Math.Max(Gx(p.Team, s.LeftMid.X), Gx(p.Team, s.RightMid.X));
                        double gap = x - Math.Max(bx, mid) - (8 + 6 * d.Forward);
                        x -= sync * Clamp(gap, 0, 12);
                    }
                    else if (s.Screen && arriving == null && p == (by < 34 ? s.LeftMid : s.RightMid))
                    {
                        double target = Math.Min(Gx(p.Team, s.Striker.X) - 9, bx + 7);
                        double step = go * Clamp(target - x, 0, 9);
                        x = Math.Min(limit, x + step);
                        y += Clamp(34 + side * 6 - y, -step, step) * 0.7;
                    }
                }
                // Üç forvette dıştaki iki oyuncu kanat boşsa genişler.
                // Aynı koridora çıkan bir orta saha varsa içte pas açısı bırak.
                if (s.Forwards == 3 && p.Row == 0 && side != 0 && wide != null)
                {
                    double occupied = Clamp((Gx(p.Team, wide.X) - x + 18) / 12, 0, 1)
                        * Clamp((side * (Gy(p.Team, wide.Y) - 34) - 12) / 8, 0, 1);
                    double lane = 16 + 7 * d.Width - 7 * occupied;
                    y += sync * Clamp(34 + side * lane - y, -6, 6);
                }
                // Elmasın tabanı kademede kalır. Üç stoperli düzende aynı MC
                // topun gerisinden iki iç oyuncuya daha yakın destek olabilir.
                if (p == s.Centre && !s.Pivot && (s.Ten || s.Backs == 3))
                {
                    double depth = s.Backs == 3 ? 6 : 12;
                    x = Math.Min(limit, x + sync * Clamp(bx - depth - x, -6, 4));
                }
                if (p.LoneWide && s.Ten && s.Centre != null && s.Backs == 2 &&
                    Gx(p.Team, s.Centre.X) < bx - 4 && p.FbRule <= 1)
                {
                    double near = Clamp((flank - 2) / 10, 0, 1);
                    x = Math.Min(limit, x + go * near * Clamp(bx + 7 - x, 0, 7));
                    y += near * sync * Clamp(34 + side * (23 + 6 * d.Width) - y, -6, 6);
                }
                return;
            }

            if (s.Backs == 3 && s.Left?.Row == 3 && s.Right?.Row == 3)
            {
                // Top tarafındaki kanat beki dönene kadar yalnız dış stoper açılır.
                if (p.Row == 4 && flank > 7 && bx > 18)
                {
                    double gap = Clamp((Gx(p.Team, wide.X) - x - 5) / 11, 0, 1);
                    y += side * sync * gap * Clamp(flank - side * (y - 34) - 3, 0, 6);
                }
                // Perde yoksa hat daha az öne çıkar, uzak bek kayıpta içeri döner.
                if (!s.Screen && bx > 20 && (p.Row == 4 || p.LoneWide))
                {
                    x -= sync * (1 - d.Line) * Clamp((bx - 20) / 5, 0, 4);
                    if (p.LoneWide && recovering && flank < -5)
                    {
                        x -= 3 * sync;
                        y += sync * Clamp(34 + side * 15 - y, -5, 5);
                    }
                }
            }
            if (s.Pivot && s.Wingers == 2 && s.Forwards == 1 && !s.Ten &&
                s.LeftMid != null && s.RightMid != null && back > 0 && bx > back + 3 && !recovering)
            {
                // Yerleşik blokta kanatlar orta sahaya yaklaşır. Top ceza alanına
                // yaklaştıkça ön libero, önündeki hatla arasındaki boşluğu azaltır.
                double mid = (Gx(p.Team, s.LeftMid.X) + Gx(p.Team, s.RightMid.X)) * 0.5;
                mid = Clamp(mid, back + 5, back + 13);
                if (p.Row == 1) x += sync * Clamp(mid - x, -6, 0);
                if (p.Row == 3 && p.Col == 2)
                {
                    double screen = mid - Clamp((bx - 20) / 3, 0, 6);
                    x += sync * Clamp(Math.Min(bx - 3, screen) - x, 0, 6);
                }
            }
        }

        // A genuine two-centre-back base and two advancing full-backs are required.
        // If a midfielder receives the ball or one wing-back stays behind, do not pull him away.
        private static PS DroppingPivot(TS t, PS holder, PS receiver)
        {
            int backs = 0;
            bool left = false, right = false;
            PS pivot = null;
            foreach (var q in t.Pitch)
            {
                if (q.Gk || q.Row < 3) continue;
                if (q.Role == PlayerRole.HalfBack && q != holder && q != receiver && q.Col == 2) pivot = q;
                if (q.Row == 4 && q.Col > 0 && q.Col < 4) backs++;
                if (q.Intent > 0 || q.Role == PlayerRole.WingBack && q.Intent == 0)
                { left |= q.Col == 0; right |= q.Col == 4; }
            }
            return backs == 2 && left && right ? pivot : null;
        }

        private static (double x, double y) SplitBacks(PS p, PS pivot, double line, double by,
            double currentX, double currentY)
        {
            double centre = 34 + Clamp((by - 34) * 0.16, -4, 4);
            double read = RoleWeight(pivot);
            if (p == pivot)
                return (line + 1 + (1 - read) * 3, centre);
            double distance = Math.Abs(Gx(p.Team, pivot.X) - line);
            double width = 4 * read * Clamp((15 - distance) / 10, 0, 1);
            return (currentX, Clamp(currentY + Math.Sign(p.HY - 34) * width, 14, W - 14));
        }

        private static bool InsidePartner(PS p, PS holder)
        {
            if ((p.Role != PlayerRole.WingBack && p.Role != PlayerRole.FullBack) || p.Intent < 0) return false;
            if (holder.Col != p.Col || holder.Row > 2) return false;
            return holder.Role == PlayerRole.InsideForward || holder.Role == PlayerRole.InvertedWinger;
        }

        private static double CheckRunDepth(double x, double vx, double requested, double ball, double limit)
        {
            // Brake instead of immediately turning back on a short lay-off.
            if (Math.Abs(requested - x) < 5 && (requested - x) * vx < -0.2)
                return Math.Min(x, limit);
            return Math.Min(limit, ball - x > 18 ? Math.Max(requested, ball - 15) : requested);
        }

        // The rest defence moves with possession, but cannot advance through a free outlet.
        private static double SecurityLine(TS t, TS opp, double ball)
        {
            double line = Clamp(ball - 29 + 4 * (t.D.Forward - 0.5), 30, 48 + 10 * t.D.Line);
            foreach (var rival in opp.Pitch)
            {
                if (rival.Gk || Math.Abs(rival.Y - 34) > 23) continue;
                double x = Gx(t.Index, rival.X + 0.5 * rival.VX);
                if (x < 30 || x > line + 4) continue;
                line = Math.Min(line, Math.Max(L / 2 - 6, x - 2));
            }
            return line;
        }

        private static (double x, double y) BehindAttack(PS p, double line, double bx, double by)
        {
            double half = p.HY < 34 ? -1 : 1;
            double lean = Clamp((by - 34) * 0.28, -6, 6);
            double reading = (p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Anticipation)) / 40.0;
            double width = p.HY - 34;
            if (p.Col == 0 || p.Col == 4)
            {
                // Far full-back narrows towards the unprotected shoulder of his centre-back.
                double depth = 5 + 4 * p.Own.D.Forward + 4 * p.Intent * RoleWeight(p);
                double reach = p.Role == PlayerRole.InvertedFullBack ? 11 : 16 + 3 * p.Own.D.Width;
                return (Math.Min(bx - 9, line + depth), 34 + half * reach + lean * 0.35);
            }
            if (p.Row == 4)
            {
                double across = width * (0.78 + 0.18 * p.Own.D.Width) + lean * (0.55 + 0.45 * reading);
                return (line + (width * lean > 0 ? 0.8 : -0.8), 34 + across);
            }
            // Screen central counters and collect clearances one line above the centre-backs.
            double space = 9 + 5 * p.Own.D.Forward + 2 * reading;
            return (Math.Min(bx - 10, line + space), 34 + width * 0.67 + lean);
        }

        // GÖREV SAHİBİNİ KORU (karar, MatchJobKeep[3]): topun gerisindeki kademeyi tutan orta saha (son [1] sn içinde o işte), [3] m'den uzaktaki ileri göreve — ceza sahası önü desteği, geç koşu —
        // çağrılmaz: o gidince öbür orta saha kademeye geri koşmak zorunda kalır, ikisi yer değiştirir. [3] = 0: kapalı.
        private bool CoverKept(PS p, double travel)
        {
            var jk = _c.MatchJobKeep;
            return jk.Length > 3 && jk[3] > 0 && p == p.Own.CoverPrev && _tm - p.Own.CoverAt <= jk[1] && travel > jk[3];
        }

        // Ön liberosuz orta sahada topun gerisindeki pas bağlantısını ve merkez emniyetini
        // bir oyuncu üstlenir. Seçim, bireysel hedefler güncellenmeden önce yapılır.
        private (PS player, double x, double y, double weight) MidfieldCover(
            TS t, in UnitShape units, in AttackShape attack, PS holder, double line)
        {
            if (units.Pivot || units.CentralMids < 2 || _restart != Restart.None) return default;

            double ball = Math.Min(t.BallXS, attack.BallX);
            if (ball <= 40) return default;
            // Hücum orta çizgiye yaklaşırken mesafeyi aç. İki bek de çıktığında daha derinde kal.
            double progress = Clamp((ball - 40) / 16, 0, 1);
            if (!attack.Settled) line = SecurityLine(t, _t[1 - t.Index], ball);
            double left = 0, right = 0;
            foreach (var q in t.Pitch)
            {
                if (q.Gk || q.Row < 3 || (q.Col != 0 && q.Col != 4)) continue;
                double advance = Clamp((Gx(t.Index, q.X + 0.5 * q.VX) - line - 6) / 12, 0, 1);
                if (q.Col == 0) left = Math.Max(left, advance);
                else right = Math.Max(right, advance);
            }
            double exposed = Math.Min(left, right);
            double x = Math.Min(ball - 8 - 6 * progress, line + 7 + 5 * t.D.Forward) - 2 * exposed;
            double y = 34 + Clamp((attack.BallY - 34) * 0.22, -5, 5) * (1 - 0.5 * exposed);
            // GÖREV SAHİBİNİ KORU (karar, MatchJobKeep[2]): topun gerisindeki kademeyi tutan orta saha, son [1] sn içinde o işteyse puanından [2] m düşülür.
            var jkc = _c.MatchJobKeep; bool keepCover = jkc[2] > 0 && t.CoverPrev != null && _tm - t.CoverAt <= jkc[1];
            // KADEME GERİ KOŞTURMAZ (karar, MatchCoverHold): top [2] m'den ilerideyken topun [1] m'den fazla önündeki orta saha kademeye seçilmez; seçilen oyuncu topun [0] m gerisinden daha geriye çekilmez,
            // zaten daha gerideyse olduğu yerde kalır (aşağıda). Kademe noktası son üçlükte topun 25–30 m gerisinde kalıyor, işi alan oyuncu nerede olursa olsun oraya koşuyordu. [0] = 0: kapalı.
            var ch = _c.MatchCoverHold; bool coverHold = ch[0] > 0 && attack.BallX >= ch[2];
            PS best = null;
            double cost = double.MaxValue, weight = 0;
            foreach (var p in t.Pitch)
            {
                if (p.Gk || p.Row != 2 || p.Col == 0 || p.Col == 4 || p == holder || p == _b.Receiver ||
                    p == attack.CrossMate || p == attack.Arriving || p == attack.Rotation.pull ||
                    p == attack.Rotation.arrive || p == attack.Edge.player || p == attack.Late.player ||
                    t.Runners.Contains(p) || HasPassRun(p) || _tm < p.ShakeUntil ||
                    p.BoxOn && _tm < p.BoxUntil || attack.BallX >= _c.MatchMidAttack[5] && MidAttacker(p)) continue;

                if (coverHold && Gx(t.Index, p.X) > attack.BallX + ch[1]) continue;
                // İleri pas istasyonu ve önceden kararlaştırılmış koşular önceliklidir.
                bool outlet = attack.Support.TryGetValue(p, out int task);
                if (outlet && task != 0) continue;
                double fit = RoleWeight(p);
                double duty = p.Intent * fit;
                if (p.Role == PlayerRole.DeepLyingPlaymaker || p.Role == PlayerRole.BallWinningMidfielder)
                    duty -= 0.5 * fit;
                if (p.Role == PlayerRole.Mezzala || p.Role == PlayerRole.BoxToBox) duty += 0.5 * fit;
                double read = (p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Decisions) +
                    p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Anticipation)) / 80.0;
                double px = Gx(t.Index, p.X + 0.5 * p.VX), py = Gy(t.Index, p.Y + 0.5 * p.VY);
                double drive = WorkDrive(p);
                double score = Dist(px, py, x, y) + 8 * duty - 6 * read - 2 * drive;
                if (outlet) score -= 3;
                if (keepCover && p == t.CoverPrev) score -= jkc[2];
                if (score > cost || score == cost && best != null && p.P.Id > best.P.Id) continue;
                best = p;
                cost = score;
                weight = Clamp(0.42 + 0.70 * read + 0.12 * drive + 0.15 * exposed
                    - 0.30 * duty - 0.36 * (t.D.Forward - 0.5), 0.12, 1);
            }
            if (best != null) { t.CoverPrev = best; t.CoverAt = _tm; }
            if (best != null && coverHold) x = Math.Max(x, Math.Min(Gx(t.Index, best.X), attack.BallX - ch[0]));
            return (best, x, y, weight * progress);
        }

        // Top tarafındaki bek bindirirse diğer bek stoperle arasını daraltır.
        // Hücum görevi, tek kanat oyuncusu ve belirgin bir yön değişikliği korunur.
        private static bool BalanceFlank(PS p, double bx, double by, double line, ref double x, ref double y)
        {
            if (p.Own.In.Tactic?.Style != TacticStyle.WingPlay || p.Intent > 0 || p.LoneWide ||
                p.Row < 3 || (p.Col != 0 && p.Col != 4) || bx < 55 || (by - 34) * (p.HY - 34) >= 0) return false;
            double risk = 0;
            foreach (var q in p.Own.Pitch)
                if (!q.Gk && q.Row >= 3 && q.Col == 4 - p.Col)
                    risk = Math.Max(risk, Clamp((Gx(p.Team, q.X) - line - 7) / 11, 0, 1));
            if (risk <= 0) return false;
            double cover = risk * Clamp((Math.Abs(by - 34) - 9) / 9, 0, 1)
                * (0.42 + 0.58 * (p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Teamwork)) / 40.0);
            x -= cover * Clamp(x - line - 4, 0, 12);
            y += cover * Clamp(34 + Math.Sign(p.HY - 34) * 14 - y, -10, 10);
            return cover > 0;
        }

        private static (double x, double y) WeakWing(PS p, double bx, double by, double limit)
        {
            double side = p.HY < 34 ? -1 : 1;
            double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
            // Hold the switch until the ball is in crossing range. An inside forward goes earlier.
            double start = 72 + (p.Row == 2 ? 4 : 0) + (p.Role == PlayerRole.Winger ? 4 :
                p.Role == PlayerRole.InsideForward ? -5 : 0) - 3 * p.Intent * RoleWeight(p);
            double arrive = Clamp((bx - start + 4 * read) / 11, 0, 1) * Clamp((Math.Abs(by - 34) - 10) / 7, 0, 1);
            double wide = 15 + 9 * p.Own.D.Width;
            return (Math.Min(limit, Math.Min(84, bx + 5) + 10 * arrive),
                34 + side * (wide + (8 - wide) * arrive));
        }

        // The ball can outrun its support. Close a real gap using the player's own running
        // model. Ramp down over the last few metres instead of sprinting up to the ball.
        private static double SupportUrgency(PS p, double ballX, double ballY, double forward)
        {
            if (p.Row < 3 || forward <= 3 || ballX <= 35) return 0;
            double progress = Clamp((ballX - 35) / 22, 0, 1);
            double gap = Clamp((forward - 3) / 10, 0, 1);
            double work = (p.A.Fm(Attr.WorkRate) + p.A.Fm(Attr.Teamwork)) / 40.0;
            if (p.Col != 0 && p.Col != 4)
                return progress * gap * (p.Row == 3 ? 0.60 : 0.43) * (0.80 + 0.20 * work);
            double side = (ballY - 34) * (p.Col == 0 ? -1 : 1);
            double near = Clamp((side + 9) / 15, 0, 1);
            // UZAK KANAT BEKİ (karar): atak ilerlerken topun çok gerisinde kalmaz. Top öbür kanattayken bek sakin tempoda çıkar; ama topun MatchFarBackLag[0] m'den fazla gerisinde kaldıysa
            // ([1] m'de tam) koşarak yaklaşır — pay MatchFarBackRun (yakın kanat bekinin payı 1). Eskiden pay 0'dı: hızlı atakta uzak bek yürüyerek 40 m geride kalıyordu.
            double lag = ballX - Gx(p.Team, p.X);
            near = Math.Max(near, p.Cfg.MatchFarBackRun * Clamp((lag - p.Cfg.MatchFarBackLag[0]) / Math.Max(1.0, p.Cfg.MatchFarBackLag[1] - p.Cfg.MatchFarBackLag[0]), 0, 1));
            if (p.Intent < 0) near *= 0.8;
            double duty = p.Intent * RoleWeight(p);
            return progress * gap * near * Clamp(0.64 + 0.30 * work + 0.14 * duty - 0.22 * Tire(p), 0.25, 1);
        }

        // Offer a diagonal return pass. Do not displace the ball carrier or occupy a marked lane.
        private (double x, double y) BackPassOutlet(PS p, PS h, TS opp, double limit, double side,
            double hx, double hy, bool exposed)
        {
            // Arkası güvendeki bek bulunduğu derinliği bırakıp geri dönmez (topun [2] m gerisine kadar): yana açılıp pas açısı verir.
            double keep = !exposed && _c.MatchBackJoin[2] > 0 ? Math.Min(limit, Math.Min(Gx(p.Team, p.X), hx - _c.MatchBackJoin[2])) : 0;
            double depth = 9 - 2 * p.Intent * RoleWeight(p) + (exposed ? 4 : 0);
            double offset = p.HolderOut || p.Role == PlayerRole.InvertedFullBack ? -8 : 7;
            double bx = Math.Max(keep, Math.Min(limit, hx - depth)), by = Clamp(hy + side * offset, 4, W - 4);
            double best = double.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                double x = Math.Max(keep, Math.Min(limit, hx - depth - (i >= 2 ? 4 : 0)));
                double y = Clamp(hy + side * (i % 2 == 0 ? offset : -offset), 4, W - 4);
                if (Math.Abs(y - hy) < 3) continue;
                double gx = Gx(p.Team, x), gy = Gy(p.Team, y);
                bool taken = false;
                foreach (var mate in p.Own.Pitch)
                    if (mate != h && mate != p && !mate.Gk && Dist(mate.X + mate.VX * 0.5, mate.Y + mate.VY * 0.5, gx, gy) < 5)
                    { taken = true; break; }
                if (taken) continue;
                double space = Clamp(PredictedRoom(opp, gx, gy, 0.7) / 6, 0, 1);
                double score = LaneOpenTo(h, gx, gy, opp) + 0.45 * space - 0.012 * Dist(p.TX, p.TY, gx, gy)
                    - 0.09 * (i % 2) - (i >= 2 ? 0.10 : 0);
                if (score > best) { best = score; bx = x; by = y; }
            }
            return (bx, by);
        }

        // Topu tutana basan rakip (MatchBackJoin[0] m içindeki en yakın saha oyuncusu): onunla uğraşıyor, bekin koşu yolunu kapatmış ya da arkada boş kalmış sayılmaz.
        private PS CarrierPresser(PS h, TS opp)
        {
            PS near = null; double best = _c.MatchBackJoin[0];
            foreach (var q in opp.Pitch)
            {
                if (q.Gk) continue;
                double d = Dist(q, h);
                if (d < best) { best = d; near = q; }
            }
            return near;
        }

        private bool FlankExposed(PS p, TS opp, double px, double hx, double side, PS busy = null)
        {
            int team = p.Team;
            foreach (var q in opp.Pitch)
            {
                if (q.Gk || q == busy || (Gy(team, q.Y) - 34) * side < 14) continue;
                // Kendi kalesine doğru koşan rakip arkada bırakılmış tehlike değildir.
                if ((team == 0 ? q.VX : -q.VX) > _c.MatchBackJoin[1]) continue;
                double x = Gx(team, q.X);
                if (x < Math.Max(px - 13, hx - 27) || x > hx - 2) continue;
                bool covered = false;
                foreach (var back in p.Own.Pitch)
                {
                    if (back == p || back.Gk || Gx(team, back.X) > x + 1) continue;
                    if (Dist(back.X + 0.7 * back.VX, back.Y + 0.7 * back.VY,
                             q.X + 0.7 * q.VX, q.Y + 0.7 * q.VY) > 11) continue;
                    covered = true;
                    break;
                }
                if (!covered) return true;
            }
            return false;
        }

        // Yalnızca gerçek yerleşime bak. Yakındaki savunma merkeze toplanmışsa
        // çizgi koridoru dış koşuya elverişlidir. Geri dönen beki de hesaba kat.
        private static double OutsideRoom(PS p, TS opp, double hx, double side)
        {
            int inside = 0;
            double widest = 0;
            foreach (var q in opp.Pitch)
            {
                if (q.Gk) continue;
                double depth = Gx(p.Team, q.X + 0.8 * q.VX) - hx;
                if (depth < -4 || depth > 17) continue;
                double width = side * (Gy(p.Team, q.Y + 0.8 * q.VY) - 34);
                if (width < -5) continue;
                widest = Math.Max(widest, width);
                inside++;
            }
            return inside < 2 ? 0 : Clamp((20 - widest) / 8, 0, 1);
        }

        private static bool NeedsCover(PS p, TS opp, double bx) =>
            (p.Job != 0 ? p.Intent <= 0 : p.Own.D.Forward <= 0.60) && !SpareDefender(p, opp, bx);

        private (int rule, double x, double y) FullbackRoute(PS p, PS h, TS opp, double limit)
        {
            int team = p.Team;
            bool left = p.HY < 34;
            double hx = Gx(team, h.X), hy = Gy(team, h.Y), width = Math.Abs(hy - 34);
            bool cutsInside = InsidePartner(p, h);
            if (h.Gk || h.Row > 2 || hx < 48 || (hy < 34) != left || width < (cutsInside ? 6 : 11)) return (0, 0, 0);
            if (width > 20) p.HolderOut = true;
            else if (width < 15) p.HolderOut = false;
            var d = p.Own.D;
            double side = left ? -1 : 1, x = Math.Min(94, Math.Min(limit, hx + 5 + 6 * d.Forward));
            double px = Gx(team, p.X);
            int cover = 0;
            foreach (var q in p.Own.Pitch)
                if (q != p && !q.Gk && q.Row >= 2 && Gx(team, q.X) < hx - 4 && Math.Abs(q.Y - 34) < 23) cover++;
            double timing = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Decisions)) / 60.0;
            double intent = d.Forward + 0.20 * (timing - 0.5) - 0.20 * Tire(p)
                + RoleWeight(p) * (0.35 * p.Intent + (p.Role == PlayerRole.WingBack ? 0.16 : 0));
            double best = 0, by = 0;
            int rule = 0;
            var busy = CarrierPresser(h, opp);
            bool exposed = cover < 2 || FlankExposed(p, opp, px, hx, side, busy);
            if (!exposed && (p.Job != 0 || d.Forward <= 0.60) && !SpareDefender(p, opp, hx))
            {
                // Hücum görevli bek riski alabilir. Diğer görevler geride pas açısı sunar.
                if (p.Job == 0 || p.Intent <= 0) exposed = true;
                else intent -= 0.17 * timing;
            }
            // Do not abandon a clear run solely because a fast switch started it a few metres late.
            if (p.Job != 0)
                intent += 0.18 * (d.Width - 0.5) + 0.12 * (d.Tempo - 0.5) + 0.12 * (d.Risk - 0.5);
            if (cutsInside && width < 18) intent += 0.14 * RoleWeight(p);
            double outside = !exposed && width <= 21 && p.Role != PlayerRole.InvertedFullBack
                ? OutsideRoom(p, opp, hx, side) * d.Width * timing : 0;
            double reach = 16 + 7 * Clamp((intent - 0.43) * 2, 0, 1) * timing;
            if (!exposed && intent >= 0.43 && x >= hx + 3 && px >= hx - reach && px < hx + 12
                && (p.FbRulePrev == 2 || p.FbRulePrev == 3 || CueAge(h) >= 1.4 * LinkDelay(p, h)))
            {
                for (int k = 2; k <= 3; k++)
                {
                    bool outer = k == 2;
                    // Kanadı tek başına kullanan oyuncu, çizgiyi bir takım arkadaşı tutmuyorsa içeri girmez.
                    if (outer && p.Role == PlayerRole.InvertedFullBack) continue;
                    if (!outer && p.LoneWide && !p.HolderOut) continue;
                    double y = outer ? 34 + side * (26 + 5 * d.Width) : hy - side * 9;
                    if (Math.Abs(hy - y) < 5 || (outer && (y - hy) * side < 5)) continue;
                    double gx = Gx(team, x), gy = Gy(team, y);
                    double open = LaneOpenTo(h, gx, gy, opp, 3, false, busy);
                    if (open < 0.18 || PredictedRoom(opp, gx, gy, 0.9) < 3) continue;
                    bool crowded = false;
                    foreach (var q in p.Own.Pitch)
                        if (q != p && q != h && Dist(gx, gy, q.X + q.VX * 0.75, q.Y + q.VY * 0.75) < 5)
                        { crowded = true; break; }
                    if (crowded) continue;
                    double score = open + (outer != p.HolderOut ? 0.55 : 0) + (outer ? outside : 0)
                        + (outer && cutsInside ? 0.40 * RoleWeight(p) : 0)
                        + (p.FbRulePrev == k ? 0.20 : 0) - 0.02 * Dist(p.X, p.Y, gx, gy)
                        + 0.45 * VacatedSpace(h, p, gx, gy);
                    if (score > best) { rule = k; best = score; by = y; }
                }
            }
            if (rule != 0) return (rule, x, by);
            // Hat boş değilse veya arkada yeterli oyuncu yoksa çapraz geri pası koru.
            var outlet = BackPassOutlet(p, h, opp, limit, side, hx, hy, exposed);
            return (1, outlet.x, outlet.y);
        }

        // Geç koşu: pas bağlantısı ve merkez emniyeti dışında en fazla bir orta saha çıkar.
        // Kanat hücumunda bir merkez oyuncusu geriye pas açısı sunar. Emniyet oyuncusu yerinde kalır.
        private (PS player, double x, double y) CutbackSupport(PS h, TS opp, Dictionary<PS, int> support,
            double bx, double by, double line)
        {
            int team = h.Team;
            double x = Math.Min(Clamp(bx - 4, 81, 86), Math.Max(bx, line) - 0.8);
            if (x < 77) return default;
            double side = by < 34 ? -1 : 1;
            PS chosen = null;
            double best = double.NegativeInfinity, bestY = 0;
            foreach (var p in h.Own.Pitch)
            {
                if (p.Row != 2 || p.Col == 0 || p.Col == 4 || p.Gk || p == h || HasPassRun(p)
                    || p.Intent < 0 && Gx(team, p.X) < x - 1
                    || support.TryGetValue(p, out int role) && role == 0 || Gx(team, p.X) < x - 24) continue;
                double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Teamwork)) / 60.0;
                for (int i = 0; i < 3; i++)
                {
                    double y = 34 + side * (i == 0 ? 5 : i == 1 ? 0 : 9);
                    double gx = Gx(team, x), gy = Gy(team, y), gap = Dist(p.X, p.Y, gx, gy);
                    if (gap > 25 || PredictedRoom(opp, gx, gy, 0.8) < 1.8 || CoverKept(p, gap)) continue;
                    bool taken = false;
                    foreach (var q in h.Own.Pitch)
                        if (q != p && q != h && (Dist(q.X + q.VX * 0.7, q.Y + q.VY * 0.7, gx, gy) < 4
                            || CutsAcrossRun(p, gx, gy, q, 5))) { taken = true; break; }
                    if (taken) continue;
                    double open = LaneOpenTo(h, gx, gy, opp, 2.5);
                    double score = open + read - 0.05 * gap - 0.4 * Tire(p) - 0.16 * i;
                    // Kapalı pas yolunu cezalandır, ancak destek oyuncusu yol açılmadan da yerini alabilir.
                    if (score > best) { best = score; chosen = p; bestY = y; }
                }
            }
            return (chosen, x, bestY);
        }

        // Önce ters kanadın varacağı yeri belirle. On numara kanadın henüz
        // koşmaya başladığı yere bakarsa ikisi aynı stoperin yanına koşabilir.
        private (PS player, double x, double y) FarPost(PS h, TS opp, bool settled,
            double bx, double by, double limit, Dictionary<PS, int> support)
        {
            foreach (var p in h.Own.Pitch)
            {
                if (p == h || p.Row != 1 || (p.Col != 0 && p.Col != 4) ||
                    (by > 34) == (p.HY > 34) || HasPassRun(p) || h.Own.Runners.Contains(p)) continue;
                var point = settled && !support.ContainsKey(p) ? WeakWing(p, bx, by, limit)
                    : (x: Math.Min(94, limit), y: by > 34 ? 26.0 : 42.0);
                var lane = BoxLane(p, h, opp, point.x, point.y);
                return (p, lane.x, lane.y);
            }
            return default;
        }

        private (double x, double y) BoxLane(PS p, PS h, TS opp, double x, double y,
            (PS player, double x, double y) far = default)
        {
            int team = h.Team;
            double best = double.NegativeInfinity, bx = x, by = y;
            bool overlap = far.player != null && Dist(x, y, far.x, far.y) < 4;
            for (int k = 0; k < (overlap ? 5 : 3); k++)
            {
                // Markajdan sıyrılmak için önce yan boşluğu kullan, her seferinde geriye kaçma.
                double cx = x;
                double cy = k == 0 ? y : y + (k == 1 ? -3.0 : 3.0);
                // Daralan hatta yakın direkle uzak direk arasında geri pas açısı ara.
                if (k == 3) cy = 34;
                if (k == 4) { cx -= 3; cy = 34 + Math.Sign(y - 34) * 2; }
                double gx = Gx(team, cx), gy = Gy(team, cy);
                double room = PredictedRoom(opp, gx, gy, 0.85);
                bool taken = far.player != null && Dist(cx, cy, far.x, far.y) < 4;
                foreach (var q in h.Own.Pitch)
                    if (q != p && q != h && (Dist(q.X + q.VX * 0.6, q.Y + q.VY * 0.6, gx, gy) < 3.5
                        || CutsAcrossRun(p, gx, gy, q, 4))) { taken = true; break; }
                if (k == 0 && !taken && room >= 2.5) break;
                double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation)) / 40.0;
                double score = Math.Min(4, room) * (0.5 + read) - (taken ? 4 : 0) - (k == 0 ? 0 : 0.8);
                if (overlap)
                {
                    double open = LaneOpenTo(h, gx, gy, opp, 2.5);
                    score += open * read - 0.25 * (x - cx);
                }
                if (score > best) { best = score; bx = cx; by = cy; }
            }
            return (bx, by);
        }

        // İki oyuncu aynı koridora koşmasın. Ters kanat içeri girerken
        // forvet top tarafına açılır. Hat henüz derindeyse ofsayt sınırında kal.
        private static (double pullX, double pullY, double arriveX, double arriveY)
            RotationLanes(double by, double limit, bool flank)
        {
            double side = by > 34 ? 1 : -1;
            double arriveX = Math.Min(91, limit);
            return (Math.Min(85, arriveX - 3), 34 + side * (flank ? 7 : -7),
                arriveX, flank ? 34 - side * 2 : Math.Abs(by - 34) > 14 ? 34 + side * 3 : 34);
        }

        // Rakibin markaj kararı bağımsızdır. Sadece koşu çiftinin niyetini belirle.
        private (PS pull, PS arrive) BoxRotation(PS h, TS opp, Dictionary<PS, int> support, double by, double line)
        {
            int team = h.Team;
            double limit = Math.Max(line, Gx(team, h.X)) - 0.8;
            if (limit < 78) return default;
            PS striker = null, runner = null;
            foreach (var q in h.Own.Pitch)
                if (q.Row == 0 && q.Col == 2 && q != h && !q.Gk && !HasPassRun(q)
                    && Gx(team, q.X) >= 72 && Math.Abs(q.Y - 34) <= 8)
                { striker = q; break; }
            if (striker == null || NearestOutfield(opp.Index, striker.X, striker.Y, 3.5) == null)
                return default;

            double best = double.NegativeInfinity;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q == striker || q.Gk || q.Row < 1 || q.Row > 2 || HasPassRun(q)
                    || q.Intent < 0 || q.Row == 2 && h.Own.D.Forward < 0.5
                    || support.TryGetValue(q, out int role) && role == 0
                    || Gx(team, q.X) <= 65 || Gx(team, q.X) >= Gx(team, striker.X)
                    || NearestOutfield(opp.Index, q.X, q.Y, 2) != null) continue;
                bool flank = q.Col == 0 || q.Col == 4;
                if (flank && ((q.HY - 34) * (by - 34) >= 0 || q.Role == PlayerRole.Winger && q.Intent <= 0))
                    continue;
                double read = striker.A.Fm(Attr.Teamwork) + q.A.Fm(Attr.OffTheBall);
                if (read < 21) continue;
                var lanes = RotationLanes(by, limit, flank);
                double outX = Gx(team, lanes.pullX), outY = Gy(team, lanes.pullY);
                double inX = Gx(team, lanes.arriveX), inY = Gy(team, lanes.arriveY);
                double distance = Dist(q.X, q.Y, inX, inY);
                if (distance > 21 || PredictedRoom(opp, outX, outY, 0.8) < 2.5 ||
                    PredictedRoom(opp, inX, inY, 0.8) < 2.5) continue;
                bool taken = false;
                foreach (var mate in h.Own.Pitch)
                {
                    if (mate == q || mate == striker || mate.Gk) continue;
                    if (Dist(mate.X, mate.Y, outX, outY) < 4 || Dist(mate.X, mate.Y, inX, inY) < 3.5)
                    { taken = true; break; }
                }
                if (taken) continue;
                double score = read + 0.5 * q.A.Fm(Attr.Anticipation) - 0.45 * distance - 4 * Tire(q);
                if (score > best) { runner = q; best = score; }
            }
            return runner == null ? default : (striker, runner);
        }

        // Güvenli geri pası sağlayan orta saha zaten yay çevresindeyse,
        // ikinci oyuncu aynı işi yapmak yerine boşluğa geç koşu yapabilir.
        private (PS player, double x, double y) EdgeOutlet(PS h, TS opp, Dictionary<PS, int> support)
        {
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q.Row != 2 || q.Col == 0 || q.Col == 4 || HasPassRun(q) ||
                    !support.TryGetValue(q, out int role) || role != 0) continue;
                double x = Gx(h.Team, q.X), y = Gy(h.Team, q.Y);
                if (x < 77 || x > 86 || Math.Abs(y - 34) > 13 || x > Gx(h.Team, h.X) - 4 ||
                    Dist(h, q) > 25 || PredictedRoom(opp, q.X, q.Y, 0.7) < 3 ||
                    LaneOpenTo(h, q.X, q.Y, opp, 2.5) < 0.4) continue;
                return (q, x, y);
            }
            return default;
        }

        // İlk dalga savunmayı geriye götürünce, yaydaki destek ve emniyet yerinde kalır.
        private (PS player, double x, double y) LateBoxRun(PS h, TS opp, Dictionary<PS, int> support, PS edge, double limit)
        {
            int team = h.Team;
            double x = Math.Min(91, limit), gx = Gx(team, x);
            if (x < 89.5) return default;
            int inside = 0, cover = 0;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q.Gk || q == edge) continue;
                double px = Gx(team, q.X);
                if (px >= L - 16.5 && Math.Abs(q.Y - 34) <= 20.16) inside++;
                if (q.Row >= 3 && px < 77 && Math.Abs(q.Y - 34) < 22) cover++;
            }
            if (inside == 0 || inside > 3 || cover < 2) return default;
            // Top çizgideyken yay çevresindeki rakipleri kontraya çıkmış,
            // geri pas için kalan oyuncuyu da gerideki savunmacı sayma.
            // CoverBalance topun 5 m gerisini tarar. Kademeyi yukarıdaki 77 m ile sınırla.
            double coverLine = Math.Min(77 + 5, Gx(team, h.X));
            PS chosen = null;
            double best = 0.45, bestY = 0;
            foreach (var p in h.Own.Pitch)
            {
                if (p == h || p == edge || p.Row != 2 || p.Col == 0 || p.Col == 4 || HasPassRun(p)
                    || p.Intent < 0 || support.TryGetValue(p, out int role) && role == 0 ||
                    !SpareDefender(p, opp, coverLine)) continue;
                bool entered = Gx(team, p.X) >= L - 16.5 && Math.Abs(p.Y - 34) <= 20.16;
                if (entered ? inside < 2 || p.RawTX2 < 89.5 || Gx(team, p.X) > x + 1 : inside >= 3) continue;
                double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)) / 60.0;
                for (int i = -1; i <= 1; i++)
                {
                    double y = 34 + i * 5, gy = Gy(team, y), travel = Dist(p.X, p.Y, gx, gy);
                    if (travel > 11 + 7 * read || PredictedRoom(opp, gx, gy, 1) < 3 || CoverKept(p, travel)) continue;
                    double open = LaneOpenTo(h, gx, gy, opp, 2.5);
                    if (open < 0.2) continue;
                    bool taken = false;
                    foreach (var q in h.Own.Pitch)
                        if (q != p && q != h && (Dist(q.X + 0.7 * q.VX, q.Y + 0.7 * q.VY, gx, gy) < 4
                            || CutsAcrossRun(p, gx, gy, q, 4))) { taken = true; break; }
                    if (taken) continue;
                    double score = open + read + p.Prep.Run * open * read - 0.042 * travel - 0.45 * Tire(p) - Math.Abs(i) * 0.12;
                    if (score > best) { best = score; chosen = p; bestY = y; }
                }
            }
            return (chosen, x, bestY);
        }

        private PS LateMidfielder(PS h, TS opp, Dictionary<PS, int> support,
            double line, double forward, bool counter)
        {
            int team = h.Team;
            double hx = Gx(team, h.X), x = Math.Min(hx + 6 + 8 * forward, Math.Min(line - 1, 84));
            if (x < hx + 3) return null;
            PS chosen = null;
            double best = 1.45 - 0.6 * forward;
            foreach (var p in h.Own.Pitch)
            {
                if (p == h || p.Row != 2 || p.Col == 0 || p.Col == 4 || support.ContainsKey(p) || HasPassRun(p)) continue;
                // İleri çıkamayacak bir oyuncu, uygun arkadaşının koşusunu engellemesin.
                if (p.Intent < 0 || (!counter && forward < 0.35 && p.Intent == 0)) continue;
                double gx = Gx(team, x), gap = x - Gx(team, p.X);
                if (gap < 0 || gap > 22 || PredictedRoom(opp, gx, p.Y, 1) < 3 || CoverKept(p, gap)) continue;
                double open = LaneOpenTo(h, gx, p.Y, opp, 2.5);
                if (open < 0.15) continue;
                double space = VacatedSpace(h, p, gx, p.Y);
                double quality = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation)) / 60.0;
                double speed = team == 0 ? p.VX : -p.VX;
                double value = open + quality + space - 0.55 * Tire(p) + 0.07 * speed - 0.02 * gap;
                if (value > best) { best = value; chosen = p; }
            }
            return chosen;
        }

        // A pası verince B'nin dönüş pası için açık bir koridor varsa koşar.
        private void OneTwo(PS first, PS link)
        {
            int team = first.Team;
            double hx = Gx(team, first.X), hy = Gy(team, first.Y);
            double mx = Gx(team, link.X), my = Gy(team, link.Y);
            if (first.Gk || link.Gk || hx <= _c.MatchOneTwoFrom || mx <= hx - 3 ||
                (hx <= 60 && first.Row > 2 && first.Col != 0 && first.Col != 4)) return;
            double line = Math.Max(L / 2, Math.Max(mx, OffsideLine(team))) - 0.8;
            double x = Math.Min(Math.Min(line, 100), Math.Max(hx + 9, mx + _c.MatchOneTwoBeyond));
            if (x < hx + 4 || x - hx > 20) return;
            double best = 0, y = hy;
            var opp = _t[1 - team];
            for (int k = -1; k <= 1; k++)
            {
                double cy = hy + 5 * k;
                if (Math.Abs(cy - my) < 4 || cy < 3 || cy > W - 3) continue;
                double gx = Gx(team, x), gy = Gy(team, cy);
                double open = LaneOpenTo(link, gx, gy, opp, 3);
                if (open < 0.10 || PredictedRoom(opp, gx, gy, 1) < 2.5) continue;
                bool crowded = false;
                foreach (var q in first.Own.Pitch)
                    if (q != first && q != link && (Dist(q.X + q.VX * 0.75, q.Y + q.VY * 0.75, gx, gy) < 4 || CutsAcrossRun(first, gx, gy, q, 5)))
                    { crowded = true; break; }
                if (crowded) continue;
                double score = open + 0.5 * VacatedSpace(link, first, gx, gy) - 0.08 * Math.Abs(k);
                if (score > best) { best = score; y = cy; }
            }
            if (best <= 0) return;
            first.BlockedRunAt = -1e9;
            first.RunUntil = _tm + Clamp(Math.Max(_b.FT1 - _tm, (x - hx) / 6.0) + 1.0, 2.5, 3.5);
            first.RunX = Gx(team, x); first.RunY = Gy(team, y);
            DbgReq[2]++;
        }

        private void ReturnWindow(PS first, PS link)
        {
            if (_tm >= first.RunUntil || link.Gk || link.Carrying || link.NextDecision <= _tm + Dt) return;
            double remaining = Dist(first.X, first.Y, first.RunX, first.RunY);
            if (remaining < 1 || Dist(first, link) > 23) return;
            var opp = _t[1 - link.Team];
            var aim = RunAim(link, first, opp, Dist(first, link));
            if (aim.open < 0.30 || PredictedRoom(opp, aim.x, aim.y, Dt) < 2.5) return;
            // Oynanabilir duvar pasını erken gören oyuncu daha çabuk karar verebilir.
            // Kararı yine tüm seçenekler arasından verir, pas atmak zorunda değildir.
            double read = (link.A.Fm(Attr.FirstTouch) + link.A.Fm(Attr.Decisions)
                + link.A.Fm(Attr.Teamwork) + link.A.Fm(Attr.Vision)) / 80.0;
            double pressure = ClosingPressure(link);
            double awkward = FootCost(link, aim.x, aim.y, pressure);
            // İlk dokunuş açıldıysa, ters ayak ve rakip yaklaşımıyla tek pas penceresi daralır.
            read *= Clamp(1 - 0.55 * TouchCue(link) - 0.30 * awkward
                - 0.35 * pressure * (1 - link.A.Fm(Attr.Composure) / 20.0), 0.1, 1);
            double delay = link.NextDecision - _tm;
            link.NextDecision = _tm + Math.Max(Dt, delay * (1 - 0.60 * read * aim.open));
            first.RunUntil = Math.Max(first.RunUntil, Math.Min(_tm + 2.5, link.NextDecision + Dt));
        }

        // Çalım ve kaçan müdahale aynı takibi başlatır. Yeniden müdahale süresi değişmez.
        private void StartPursuit(PS p, PS holder)
        {
            p.FollowOf = holder;
            p.FollowUntil = p.BeatenUntil + _c.MatchFollowTime * (1 + 0.35 * WorkDrive(p) - 0.30 * Tire(p));
            // Kazanılmış çalım ve kaçan müdahale TrackPassed listesinden çıkarılır.
            // Top taşıyıcı baskıyı fiilen geride bıraktıysa aynı çıkış denetimini uygula.
            if (p.Pressing && Gx(holder.Team, holder.X) > Gx(holder.Team, p.X) + 1)
                OpenTransition(holder, p, holder.X, holder.Y, false, 4);
        }

        private void RequestRun(PS p, double x, double y)
        {
            p.BlockedRunAt = -1e9;
            p.ReqX = x; p.ReqY = y;
            p.ReqUntil = _tm + Clamp(Dist(p.X, p.Y, x, y) / 6, 1.5, 2.5);
            // Tekrar koşusu için kişisel bekleme değişir, takımın iki koşu arasındaki sınırı korunur.
            p.ReqCd = _tm + Range(_c.MatchReqRunCd, 7) * (1 + Tire(p)) * (1 - 0.15 * WorkDrive(p));
            p.Own.ReqCd = _tm + _c.MatchReqRunGap;
            DbgReq[0]++;
        }

        // A → B kontrol edildiğinde C, B'nin bir sonraki pasına açılır. Pası veya
        // sonucunu zorlamaz. Emniyet oyuncusu ve verkaç koridoru korunur.
        private static bool ShortBuild(TS t) =>
            t.In.Tactic?.Style == TacticStyle.ControlPossession && t.D.Direct < 0.5;

        private void ThirdMan(PS first, PS link)
        {
            TS t = link.Own, opp = _t[1 - link.Team];
            int team = link.Team;
            double hx = Gx(team, link.X), hy = Gy(team, link.Y);
            // Kısa çıkışta ilk pası kaleci de verebilir. Üçüncü oyuncu
            // emniyetteki stoper değil, pas yolu açık bir orta saha oyuncusu olur.
            bool build = ShortBuild(t) && hx < 40 && !CounterActive(team) && !(_tm - _turnoverAt < 3 && HoldShape(team));
            if (first == null || (first.Gk && !build) || link.Gk || first.Team != team || first == link
                || _c.MatchReqRunChance <= 0 || _tm < t.ReqCd || t.ThirdRunner != null
                || hx < (build ? Math.Min(20, _c.MatchReqRunFrom) : _c.MatchReqRunFrom) || hx > 82 || Dist(first, link) > 22) return;
            // Hedefi şimdiden ayırma. Top aynı oyuncudayken güncel pas açılarıyla tekrar bak.
            if (link.NextDecision - _tm >= 1.5)
            {
                link.PendingThird = first;
                return;
            }
            double limit = Math.Max(L / 2, Math.Max(OffsideLine(team), Gx(team, _b.X))) - 0.8;
            double read = (link.A.Fm(Attr.Vision) + link.A.Fm(Attr.Decisions)) / 40.0;
            PS runner = null;
            double best = 0, gx = 0, gy = 0;
            foreach (var p in t.Pitch)
            {
                if (p == first || p == link || p.Gk || p.Row > 2 || HasPassRun(p)
                    || _tm < p.ReqCd || _tm < p.ShakeUntil || _tm < p.BeatenUntil
                    || (t.Support.TryGetValue(p, out int role) && role == 0)) continue;
                double px = Gx(team, p.X), py = Gy(team, p.Y);
                if (px < hx - 4 || px > hx + 15 || Dist(link, p) > 23) continue;
                double quality = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 60.0;
                double x = Math.Min(limit, Math.Max(hx + 5, px + 5 + 4 * t.D.Forward));
                if (x - px < 4) continue;
                for (int k = -1; k <= 1; k++)
                {
                    double y = py + 4 * k;
                    if (y < 3 || y > W - 3 || Math.Abs(y - hy) < 4 || Dist(x, y, hx, hy) > 25) continue;
                    double cx = Gx(team, x), cy = Gy(team, y);
                    if ((cx - p.X) * p.VX + (cy - p.Y) * p.VY < -1.5 * Dist(cx, cy, p.X, p.Y)) continue;
                    if (_tm < first.RunUntil && Math.Abs(cy - first.RunY) < 6) continue;
                    double option = RunOption(link, p, cx, cy, opp);
                    if (option <= 0) continue;
                    double score = option + 0.75 * quality + 0.3 * read - 0.55 * Tire(p)
                        - 0.04 * Math.Abs(y - py) - 0.015 * Dist(link, p);
                    if (score > best) { best = score; runner = p; gx = cx; gy = cy; }
                }
            }
            // Eşik, pas isteyen takımın stili ve ileri koşu isteğine bağlıdır.
            if (runner == null || best < 2.3 - 0.45 * t.D.Reception - 0.25 * t.D.Forward) return;
            RequestRun(runner, gx, gy);
            t.ThirdRunner = runner; t.ThirdLink = link;
        }

        // yer değiştirmesini kullan. Yavaşlayınca yeni yöne dönebilir.
        // Bek destek açısını değiştirirken önce boyuna hızını sönümlesin.
        // Pas alıcısı, topa koşan oyuncu ve ofsayttan çıkan bek hemen dönebilir.
        private static void SettleFullback(PS p, PS receiver, double runLimit)
        {
            if (p == receiver || p.Chase || Gx(p.Team, p.X) >= runLimit || Math.Abs(p.VX) < 0.5) return;
            if ((p.TX - p.X) * p.VX < 0) p.TX = p.X;
        }

        private static void SteadyShape(PS p, double runLimit)
        {
            double dx = p.X - p.X0, dy = p.Y - p.Y0, d2 = dx * dx + dy * dy;
            if (d2 < 9 * Dt * Dt || dx * p.VX + dy * p.VY <= 0) return;
            double along = ((p.TX - p.X) * dx + (p.TY - p.Y) * dy) / d2;
            if (along >= 0) return;
            double tx = Gx(p.Team, p.TX - along * dx);
            if (p.Row <= 2) tx = Math.Min(tx, runLimit);
            p.TX = Gx(p.Team, Clamp(tx, 6, 101));
            p.TY = Clamp(p.TY - along * dy, 1, W - 1);
        }

        private Dictionary<PS, int> SupportRoles(TS t, PS holder, List<PS> pitch)
        {
            if (t.SupportFor == holder.P.Id && _tm < t.SupportRefresh) { bool ok = true; foreach (var k in t.Support.Keys) if (!k.OnPitch || k == holder || HasPassRun(k)) { ok = false; break; } if (ok) { if (t.SafePrev != null && t.Support.TryGetValue(t.SafePrev, out int keepRole) && keepRole == 0) t.SafeAt = _tm; return t.Support; } }
            var result = t.SupportSpare; result.Clear(); int ti = t.Index;   // çift tampon (yeni sözlük yerine): eski eşleme bu adımda artık okunmaz
            double hx = Gx(ti, holder.X), hy = Gy(ti, holder.Y);
            var candidates = t.SupCand; candidates.Clear();
            foreach (var p in pitch)
                if (p != holder && !p.Gk && !HasPassRun(p) && Dist(p, holder) < 36
                    && p.Row != 0                                                                     // forvet destek vermez: hatta kalır, ceza sahasını alır
                    && !((p.Col == 0 || p.Col == 4) && p.Row <= 1 && (p.HY > 34) != (hy > 34) && hx > 60)   // uzak kanat oyuncusu rakip yarı sahasında destek vermez: içeri girip uzak direği alır
                    && !(p.Row == 4 && p.Col != 0 && p.Col != 4 && hx > 35)
                    && !(hx >= _c.MatchMidAttack[5] && MidAttacker(p))) candidates.Add(p);   // hücum görevli orta saha top [5] m'yi geçince desteğe yazılmaz: ceza sahasına gider (MatchMidAttack)
            // Her rol: adaylar arasında puanı en küçük olan (eşitlikte aday sırasındaki ilk — OrderBy().FirstOrDefault() ile aynı)
            // Emniyet: mümkünse orta / DM / bek; merkez stoper hücumda destek için öne çıkmaz.
            // GÖREV SAHİBİNİ KORU (karar, MatchJobKeep): emniyetteki oyuncu, son [1] sn içinde o işteyse, yeniden seçimde maliyetinden [0] m düşülerek değerlendirilir — belirgin biçimde daha uygun biri çıkmadıkça görevinde kalır
            // (top kısa süre kaybedilip geri alınınca iki orta saha yer değiştirmez). [0] = 0: kapalı.
            var jk = _c.MatchJobKeep; bool keepSafe = jk[0] > 0 && t.SafePrev != null && _tm - t.SafeAt <= jk[1];
            PS safe = null; double bk = 0;
            foreach (var p in candidates) { if (p.Row < 2) continue; double k = Math.Abs(Gx(ti, p.X) - (hx - 12)) + Math.Abs(Gy(ti, p.Y) - hy) * 0.5
                + (Gx(ti, p.X) > hx ? 12 : 0) + (p.Row >= 3 && (p.Col == 0 || p.Col == 4) && hx > 30 ? 8 : 0); if (keepSafe && p == t.SafePrev) k -= jk[0]; if (safe == null || k < bk) { safe = p; bk = k; } }   // orta sahada emniyet önce DM / orta sahadan: bek topun 12 m gerisine çağrılmaz, kanatta ileride kalır (geri pas adresi stoper / DM)
            // TOPUN ÖNÜNDEKİ OYUNCU GERİYE KOŞTURULMAZ (karar, MatchNoBackRun): emniyet desteği topu tutanın [2] m'den fazla önündeki oyuncuya verilmez — gerisinde uygun aday yoksa emniyet boş kalır.
            if (safe != null && _c.MatchNoBackRun[0] > 0)
            {
                PS behind = null; double bb = 0;
                foreach (var p in candidates) { if (p.Row < 2 || Gx(ti, p.X) > hx + _c.MatchNoBackRun[2]) continue; double k = Math.Abs(Gx(ti, p.X) - (hx - 12)) + Math.Abs(Gy(ti, p.Y) - hy) * 0.5
                    + (Gx(ti, p.X) > hx ? 12 : 0) + (p.Row >= 3 && (p.Col == 0 || p.Col == 4) && hx > 30 ? 8 : 0); if (keepSafe && p == t.SafePrev) k -= jk[0]; if (behind == null || k < bb) { behind = p; bb = k; } }
                if (Gx(ti, safe.X) > hx + _c.MatchNoBackRun[2]) safe = behind;
            }
            if (safe != null) { result[safe] = 0; t.SafePrev = safe; t.SafeAt = _tm; }
            // En yakın üç oyuncunun tamamını geriye toplama: orta / hücum ortası bir ileri pas bağlantısı kurar.
            // ROL GÜÇLENDİRME (karar, MatchRoleBoost[12]): Attacking Midfielder bağlantıya en son çağrılır (maliyetine [12] × rol ağırlığı m eklenir) — topa gelmez, ileride kalır; başka aday yoksa yine o gelir.
            var rbS = _c.MatchRoleBoost; double shy = rbS.Length > 12 ? rbS[12] : 0;
            PS link = null;
            foreach (var p in candidates) { if (result.ContainsKey(p) || p.Row > 2) continue; double k = Math.Abs(Gx(ti, p.X) - (hx + 10)) + Math.Abs(p.HY - hy) * 0.45
                + (p.Row == 0 ? 12 : 0) + (p.Role == PlayerRole.AttackingMidfielder ? shy * RoleWeight(p) : 0); if (link == null || k < bk) { link = p; bk = k; } }
            // Bağlantı arayan forvet yalnız açık bir koridorda mevcut adayla yarışır.
            // Emniyet ve kanat adayları değişmez. Koşuya başlamış forvet geri çağrılmaz.
            foreach (var p in pitch)
            {
                if (p.Row != 0 || p.Col != 2 || p.Preferences == PlayerPreference.None) continue;
                double check = CheckToBall(p, holder);
                if (check <= 0) continue;
                double x = Gx(ti, hx + 11), y = p.Y;
                if (PredictedRoom(_t[1 - ti], x, y, 0.75) < 2.5 ||
                    LaneOpenTo(holder, x, y, _t[1 - ti]) < 0.25) continue;
                double cost = Math.Abs(Gx(ti, p.X) - (hx + 11)) + Math.Abs(p.HY - hy) * 0.45 + 12 * (1 - check);
                if (cost < (link == null ? 12 : Math.Min(12, bk))) { link = p; bk = cost; }
            }
            if (link != null) result[link] = 2;
            int side = hy < 12 ? 1 : hy > 56 ? -1 : link != null && link.HY < hy ? 1 : -1;
            PS lateral = null;
            foreach (var p in candidates) { if (result.ContainsKey(p)) continue; double k = Dist(p, holder) + Math.Abs(p.HY - (hy + side * 14)) * 0.65
                + ((p.HY - hy) * side < -3 ? 10 : 0); if (lateral == null || k < bk) { lateral = p; bk = k; } }
            if (lateral != null) result[lateral] = side;
            // İkinci ileri bağlantı (orta üçlükte): yan desteğin öbür yanında, 7–15 m önde ikinci bir kısa pas adresi — topu tutanın önünde iki adam olur, top sürülmez oynanır
            if (hx > 25 && hx < 78 && link != null)
            {
                PS link2 = null;
                foreach (var p in candidates) { if (result.ContainsKey(p) || p.Row > 2) continue; double k = Math.Abs(Gx(ti, p.X) - (hx + 9)) + Math.Abs(p.HY - (hy - side * 9)) * 0.45 + (p.Row == 0 ? 12 : 0) + (p.Role == PlayerRole.AttackingMidfielder ? shy * RoleWeight(p) : 0); if (link2 == null || k < bk) { link2 = p; bk = k; } }
                if (link2 != null) result[link2] = 3;
            }
            t.SupportSide = side;
            // Az adam kalınca ileri bağlantı yoksa ikinci yan açı kullanılabilir.
            if (link == null)
            {
                PS other = null;
                foreach (var p in candidates) { if (result.ContainsKey(p)) continue; double k = Dist(p, holder) + Math.Abs(p.HY - (hy - side * 14)) * 0.65; if (other == null || k < bk) { other = p; bk = k; } }
                if (other != null) result[other] = -side;
            }
            // Kalecinin gerisinde pas istasyonu arama. İki stoperi ayrı
            // açılara yerleştir, onların önünde bir bağlantı oyuncusu bırak.
            if (ShortBuild(t) && hx < 36 && (holder.Gk || holder.Row >= 3) && !CounterActive(ti))
            {
                PS pivot = null;
                if (holder.Gk && safe != null) result.Remove(safe);
                foreach (var q in candidates)
                {
                    if (holder.Gk && q.Row == 4 && (q.Col == 1 || q.Col == 3))
                        result[q] = q.Col == 1 ? -1 : 1;
                    if (q.Col != 2 || q.Row != 3 || q.Intent > 0 || q.Role == PlayerRole.HalfBack) continue;
                    if (pivot == null || Dist(q, holder) < Dist(pivot, holder)) pivot = q;
                }
                if (pivot != null && (holder.Gk || Gx(ti, pivot.X) > hx - 3)) result[pivot] = 2;
            }
            t.SupportSpare = t.Support; t.Support = result; t.SupportFor = holder.P.Id; t.SupportRefresh = _tm + 3.0;
            return result;
        }

        private double Triangle(PS h, double x, double y, double qx, double qy, TS opp)
        {
            double ax = x - h.X, ay = y - h.Y, bx = qx - h.X, by = qy - h.Y;
            double a = ax * ax + ay * ay, b = bx * bx + by * by;
            double edge = Dist(x, y, qx, qy);
            if (a < 36 || b < 36 || a > 576 || b > 576 || edge < 6 || edge > 26) return 0;
            double cos = (ax * bx + ay * by) / Math.Sqrt(a * b);
            if (cos > 0.82 || cos < -0.64) return 0;
            double open = Math.Min(LaneOpenTo(h, x, y, opp), LaneOpenTo(h, qx, qy, opp));
            if (open <= 0) return 0;
            double link = GroundLaneOpen(GroundLaneMinD(h, x, y, qx, qy, opp, null, 2.5));
            return Math.Min(link, open) * (1 - 0.55 * Math.Abs(cos - 0.35));
        }

        /// <summary>Açık pas hattı + rakipten / arkadaştan uzaklık + mevki alanı. Destekler ileri, yan ve geri açıları paylaşır.</summary>
        private (double x, double y) SupportPoint(PS p, PS h, TS t, TS opp, double shapeX, double shapeY,
            int role, List<(double x, double y)> reserved, double line)
        {
            int ti = t.Index; double hxA = Gx(ti, h.X), hyA = Gy(ti, h.Y), hx = hxA, hy = hyA;
            // DESTEK NOKTASI TOPU SÜRENLE İLERLER (karar, MatchSupportMove): nokta bir kez seçilip 2–2,5 sn sahada sabit kalıyordu; topu süren oyuncu o sürede noktaya kendisi varıyor, destekçi koştuğu yerde topun
            // yanında / gerisinde kalıyordu. Topu tutan [1] m/s'den hızlı sürüyorsa nokta onun [0] sn sonraki yerine göre seçilir; saklanan nokta her adımda topu tutanın yer değiştirmesinin [2] katı kadar kayar.
            var sm = _c.MatchSupportMove; bool smOn = sm[2] > 0;
            if (sm[0] > 0 && h.Carrying)
            {
                double hvx = ti == 0 ? h.VX : -h.VX, hvy = ti == 0 ? h.VY : -h.VY;
                if (hvx * hvx + hvy * hvy > sm[1] * sm[1]) { hx = Clamp(hxA + sm[0] * hvx, 1, L - 1); hy = Clamp(hyA + sm[0] * hvy, 1, W - 1); }
            }
            double limit = Math.Max(L / 2, Math.Max(hx, line)) - 1.0;
            // İki destek birbirine uzak olsa bile topa aynı dar açıdan görünebilir.
            bool SameLane(double cx, double cy)
            {
                double dx = cx - hx, dy = cy - hy;
                foreach (var q in reserved)
                {
                    double qx = q.x - hx, qy = q.y - hy;
                    double dot = dx * qx + dy * qy;
                    if (dot > 0 && dot * dot > 0.91 * (dx * dx + dy * dy) * (qx * qx + qy * qy)) return true;
                }
                return false;
            }
            double keepX = p.SupportX, keepY = p.SupportY;
            if (smOn && p.SupportHolder == h.P.Id) { keepX = Clamp(p.SupportX + sm[2] * (hxA - p.SupportHX), 3, 101); keepY = Clamp(p.SupportY + sm[2] * (hyA - p.SupportHY), 3, W - 3); }
            bool occupied = false;
            foreach (var q in reserved)
                if (Dist(q.x, q.y, keepX, keepY) < 6) { occupied = true; break; }
            if (p.SupportHolder == h.P.Id && p.SupportRole == role && _tm < p.SupportUntil
                && keepX <= limit && !occupied && !SameLane(keepX, keepY)
                && PredictedRoom(opp, Gx(ti, keepX), Gy(ti, keepY), 0.75) >= 2.5
                && GroundLaneMinD(h, _b.X, _b.Y, Gx(ti, keepX), Gy(ti, keepY), opp, null) >= 2.0)   // hattı kapanan destek noktası bırakılır, yenisi seçilir
            { p.SupportX = keepX; p.SupportY = keepY; p.SupportHX = hxA; p.SupportHY = hyA; return (keepX, keepY); }
            double best = double.NegativeInfinity, bestX = shapeX, bestY = shapeY;
            double ws = WidthK(t.D);   // destek noktalarının yanal açıklığı genişlik düğmesiyle (hücum şekliyle aynı ölçek): dar → arkadaşlar topa yakın (kısa pas seçeneği çok, sıkışık), geniş → açık (uzun, kanat değişimi)
            // Hızlı kısa oyunda yakındaki çözümü, direkt oyunda daha uzun bağlantıyı tercih et.
            double spacing = 13 + 6 * (t.D.Direct - 0.5) + (0.5 - t.D.Tempo) * (7 - 6 * t.D.Direct);
            bool build = ShortBuild(t) && hx < 36 && !CounterActive(ti);
            double check = role == 2 || role == 3 ? CheckToBall(p, h) : 0;
            bool split = build && h.Gk && p.Row == 4 && (p.Col == 1 || p.Col == 3);
            bool apex = build && p.Col == 2 && (p.Row == 2 || p.Row == 3) && role == 2;
            for (int c = 0; c < (split || apex ? 19 : 13); c++)
            {
                double cx, cy;
                if (c > 12)
                {
                    int j = c - 13;
                    cx = hx + (split ? 6 : 11) + 5 * (j / 3);
                    cy = split ? hy + role * (9 + 3 * (j % 3)) * ws :
                        Clamp(hy, 26, 42) + 4 * (j % 3 - 1);
                }
                else if (c == 12) { cx = shapeX; cy = shapeY; }
                else if (role == 0) { cx = hx - 8 - 5 * (c % 3); cy = hy + ws * (c / 3 < 2 ? -(7 + 7 * (c / 3)) : 7 + 7 * (c / 3 - 2)); }   /* emniyet hep çaprazda (yanal 7 / 14 m × genişlik): topu tutanın tam arkasına dizilen yok */
                else if (role == 2) { cx = hx + 6 + 4 * (c % 3); cy = Clamp(34, hy - 14, hy + 14) + ws * (c / 3 - 1.5) * 8; }
                else if (role == 3) { cx = hx + 7 + 4 * (c % 3); cy = hy - t.SupportSide * ws * (4 + 5 * (c / 3)); }   /* ikinci bağlantı: yan desteğin öbür yanında, 7–15 m önde, yanal 4–19 m × genişlik */
                else { cx = hx + (c % 4 == 0 ? -8 : c % 4 == 1 ? 0 : c % 4 == 2 ? 8 : 14); cy = hy + role * ws * (9 + 5 * (c / 4)); }
                if (cx < 3 || cx > 101 || cy < 3 || cy > W - 3 || cx > limit) continue;
                double fromBall = Dist(hx, hy, cx, cy), tether = Dist(shapeX, shapeY, cx, cy);
                if (fromBall < 7 || fromBall > 34 || tether > (p.Row >= 3 ? 14 : 20)) continue;
                if (split && cx < hx + 3) continue;
                if (role == 0 && cx > hx - 4) continue;
                if ((role == 2 || role == 3) && cx < hx + 5) continue;
                if (role != 0 && role != 2 && role != 3 && (cy - hy) * role < 5) continue;
                if (role != 0 && p.Row <= 1 && hx < 80 && cx < hx + 4) continue;
                // Stoper destek verirken yarı alandan dışarı çıkmaz (kenara açılan stoper yok).
                if (p.Row == 4 && p.Col != 0 && p.Col != 4 && Math.Abs(cy - 34) > 16) continue;
                // Kanat desteği içeri gelse de diğer kanada geçmez; dizilişin genişliğini kaybetmeyiz.
                if (p.Col == 0 && cy > 27 || p.Col == 4 && cy < 41) continue;
                double gx = Gx(ti, cx), gy = Gy(ti, cy);
                double open = LaneOpenTo(h, gx, gy, opp);
                double enemy = PredictedRoom(opp, gx, gy, 0.75);
                double crowd = 0;
                foreach (var q in t.Pitch) if (q != p && q != h)
                {
                    double near = Math.Min(Dist(q.X, q.Y, gx, gy), Dist(q.X + q.VX * 0.75, q.Y + q.VY * 0.75, gx, gy));
                    crowd = Math.Max(crowd, Math.Max(0, 7 - near) / 7);
                }
                foreach (var q in reserved) crowd = Math.Max(crowd, Math.Max(0, 9 - Dist(q.x, q.y, cx, cy)) / 9);
                double read = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Decisions)) / 40.0;
                double triangle = 0;
                if (open > 0 && enemy >= 2.5)
                    foreach (var q in reserved)
                        triangle = Math.Max(triangle, Triangle(h, gx, gy, Gx(ti, q.x), Gy(ti, q.y), opp));
                double score = 1.5 * open + 0.8 * Math.Min(1, enemy / 7) - 1.6 * crowd - 0.025 * tether
                    + (0.4 + read) * SupportWeight(p) * triangle + open * VacatedSpace(h, p, gx, gy)
                    - 0.052 * Dist(p.X, p.Y, gx, gy) + (role == 0 ? 0 : 0.28 * Clamp((cx - hx) / 14, -1, 1));
                if (role != 0) score -= 0.065 * Math.Min(7, Math.Abs(fromBall - spacing));
                if (check > 0 && open > 0.25 && enemy >= 2.5 && crowd < 0.45 && !SameLane(cx, cy))
                {
                    double retreat = Gx(ti, p.X) - cx;
                    score += 0.55 * check * Clamp(retreat / 6, 0, 1) * Clamp((18 - fromBall) / 7, 0, 1);
                }
                // İkinci pasın iki farklı yönde açık olması tek bir üçgenden
                // daha değerlidir. Kapalı bir ilk pası bu yüzden tercih etme.
                if (build && open > 0.2 && enemy >= 2.5)
                {
                    double left = 0, right = 0;
                    foreach (var q in t.Pitch)
                    {
                        if (q == p || q == h || q.Gk || q.Row < 2) continue;
                        double dx = q.X - gx, dy = q.Y - gy;
                        double dist2 = dx * dx + dy * dy;
                        if (dist2 < 36 || dist2 > 400) continue;
                        double turn = ((gx - h.X) * dy - (gy - h.Y) * dx) / fromBall;
                        if (Math.Abs(turn) < 4) continue;
                        double exit = GroundLaneOpen(GroundLaneMinD(h, gx, gy, q.X, q.Y, opp, null, 2.5));
                        if (turn < 0) left = Math.Max(left, exit); else right = Math.Max(right, exit);
                    }
                    score += read * open * (0.42 * Math.Max(left, right) + 0.78 * Math.Min(left, right));
                    if (apex) score += 0.84 * read * Clamp(1 - Math.Abs(cy - hy) / 9, 0, 1);
                }
                if (SameLane(cx, cy)) score -= (0.55 + 0.9 * read) * SupportWeight(p);
                if (enemy < 2.5) score -= 1;
                if (score > best) { best = score; bestX = cx; bestY = cy; }
            }
            // Hiçbir aday diziliş mesafesine sığmadığında da emniyet oyuncusu topun gerisinde kalır.
            if (double.IsNegativeInfinity(best))
            {
                bestX = Math.Min(shapeX, limit);
                if (role == 0) bestX = Clamp(Math.Min(bestX, hx - 8), 3, limit);
            }
            p.SupportHolder = h.P.Id; p.SupportRole = role; p.SupportX = bestX; p.SupportY = bestY; p.SupportHX = hxA; p.SupportHY = hyA;
            p.SupportUntil = _tm + 1.8 + (p.Idx % 4) * 0.25;
            return (bestX, bestY);
        }
    }
}
