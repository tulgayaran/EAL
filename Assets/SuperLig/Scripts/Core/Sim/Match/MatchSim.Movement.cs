using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // =====================================================================
        // Hareket ve hedefe varış
        // =====================================================================
        private double RunAcceleration(PS p, double tire) =>
            (_c.MatchAccelBase + _c.MatchAccelSkill * p.P.Attributes.Fm(Attr.Acceleration) / 20.0) * (1 - _c.MatchAccelTireCut * tire);

        // Koşu, pres ve pas hesabında aynı iki evre. İlk ivme sürat tavanından bağımsızdır.
        private double LateAcceleration => _c.MatchAccelLate;
        private static double SprintLimit(PS p, double tire, bool chase)
        {
            double burst = chase ? 0.20 : 0.22;
            return p.MaxSpeed * (1 - p.Cfg.MatchTireSpeedFresh * (1 - p.Energy / 100.0)) * (1 - p.Cfg.MatchTireSpeedCut * tire)
                * (1 - burst * (1 - p.Burst) - 0.10 * tire);
        }

        private (double distance, double speed) SpeedUp(double v, double cap, double split, double accel, double time)
        {
            double early = Math.Min(time, Math.Max(0, Math.Min(split, cap) - v) / accel);
            double peak = Math.Min(cap, v + early * accel);
            double distance = (v + peak) * 0.5 * early;
            time -= early;
            double late = Math.Min(time, (cap - peak) / (accel * LateAcceleration));
            double end = Math.Min(cap, peak + late * accel * LateAcceleration);
            return (distance + (peak + end) * 0.5 * late + end * (time - late), end);
        }

        private double ReachTime(PS p, double x, double y, double radius)
        {
            double dx = x - p.X, dy = y - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d <= radius) return 0;
            double tire = Tire(p), accel = RunAcceleration(p, tire);
            double top = Math.Max(1, SprintLimit(p, tire, true));
            double v = Math.Min(top, (p.VX * dx + p.VY * dy) / d);
            double seconds = Math.Max(0, -v / (1.6 * accel));
            double left = d - radius - 0.5 * v * seconds;
            v = Math.Max(0, v);
            for (int phase = 0; phase < 2; phase++)
            {
                double end = phase == 0 ? Math.Min(top, _c.MatchAccelSplit * p.MaxSpeed) : top;
                if (end <= v) continue;
                double a = phase == 0 ? accel : accel * LateAcceleration;
                double duration = (end - v) / a, length = (v + end) * 0.5 * duration;
                if (left <= length) return seconds + (Math.Sqrt(v * v + 2 * a * left) - v) / a;
                seconds += duration; left -= length; v = end;
            }
            return seconds + left / top;
        }

        /// <summary>Hedefi yazar; react > 0 ise eski hedeften yenisine o sürede kayar (herkes aynı anda, aynı yöne kıpırdamasın).</summary>
        private void Target(PS p, int team, double tx, double ty, double react)
        {
            bool outside = p.Throwing || _tm < p.OutsideUntil;   // taç atıcısı çizginin dışında durabilir (−1,5 … W + 1,5)
            double gx = Gx(team, tx), gy = Gy(team, Clamp(ty, outside ? -1.5 : 1, outside ? W + 1.5 : W - 1));
            if (react <= 0) { p.TX = gx; p.TY = gy; return; }
            double k = Math.Min(1.0, Dt / react);
            p.TX += (gx - p.TX) * k; p.TY += (gy - p.TY) * k;
        }

        // Karar aralığı aynı kalır. Mesafeyi hesaplarken fren, hızlanma ve sabit hız
        // sürelerini ayır. Adımın son hızını yarım saniyenin tamamına uygulama.
        // Üstümüze gelen top sahibini geçmemek için yalnızca yaklaşma bileşenini azalt.
        /// <summary>Hedefe fren mesafesiyle varış: bu adımın SONUNDA olabileceği en yüksek kapanma hızı w — adımda alınan yol (v + w) / 2 × Dt ile w'den durma yolu w² / (2 × fren) toplamı hedefe kalan
        /// uzaklığı aşmaz (en geç frenleyen, hedefi geçmeyen hız): w = (−fren × Dt + √(fren² Dt² + 8 × fren × d − 4 × fren × Dt × v)) / 2. Fren = ivme × 1,6 × MatchPressBrake (Travel'in fren ivmesi;
        /// 1 = tam fren, küçüldükçe daha erken yavaşlar). v: şimdiki kapanma hızı (hız − recede); recede: hedefin (topu tutanın) kovalayandan uzaklaşma hızı — çağıran sonuca ekler.</summary>
        private double ApproachSpeed(PS p, double d, double recede, double accel)
        {
            double brake = accel * 1.6 * _c.MatchPressBrake;
            double closing = Math.Max(0, Math.Sqrt(p.VX * p.VX + p.VY * p.VY) - recede);
            double root = brake * brake * Dt * Dt + 8 * brake * d - 4 * brake * Dt * closing;
            return root <= 0 ? 0 : Math.Max(0, (Math.Sqrt(root) - brake * Dt) / 2);
        }

        private static (double x, double y) Contain(PS p, PS h, double vx, double vy)
        {
            double dx = h.X - p.X, dy = h.Y - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 0.1 || d > 5.5 || Gx(p.Team, p.X) > Gx(p.Team, h.X) + 0.3) return (vx, vy);
            dx /= d; dy /= d;
            double speed = vx * dx + vy * dy;
            double limit = Math.Max(0.5, (d - 1.35) / Dt + h.VX * dx + h.VY * dy);
            double excess = Math.Max(0, speed - limit);
            return (vx - dx * excess, vy - dy * excess);
        }

        // Azami hızı Pace, ona ne kadar yaklaşabileceğini top hâkimiyeti belirler.
        private double CarrySpeedFactor(PS p)
        {
            double skill = 0.50 * p.A.Fm(Attr.Dribbling) + 0.25 * p.A.Fm(Attr.Technique)
                + 0.15 * p.A.Fm(Attr.FirstTouch) + 0.10 * p.A.Fm(Attr.Balance);
            return _c.MatchCarrySpeedBase + _c.MatchCarrySpeedSkill * skill / 20.0;
        }

        private (double x, double y) Travel(PS p, double wantVX, double wantVY, double wantedSpeed, double accel)
        {
            double dvx = wantVX - p.VX, dvy = wantVY - p.VY, dv = Math.Sqrt(dvx * dvx + dvy * dvy);
            double oldSpeed = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
            bool reversing = p.VX * wantVX + p.VY * wantVY < 0;
            bool braking = wantedSpeed < oldSpeed || reversing;
            double rate = braking ? accel * 1.6 : accel;
            // Hızlı yön değişiminde frenleme ve denge. Düz koşudaki azami hız değişmez.
            if (oldSpeed > 2 && wantedSpeed > 1)
            {
                double cosine = (p.VX * wantVX + p.VY * wantVY) / (oldSpeed * wantedSpeed);
                double turn = Clamp(1 - cosine, 0, 1);
                rate *= 1 + turn * (_c.MatchTurnBrakeAgility * (p.A.Fm(Attr.Agility) - 12) + _c.MatchTurnBrakeBalance * (p.A.Fm(Attr.Balance) - 12));   // GameConfig
            }
            double mx = p.VX * Dt, my = p.VY * Dt;
            if (dv < 1e-8) return (mx, my);
            double ux = dvx / dv, uy = dvy / dv;
            if (!braking)
            {
                var run = SpeedUp(oldSpeed, oldSpeed + dv, _c.MatchAccelSplit * p.MaxSpeed, rate, Dt);
                double gain = run.speed - oldSpeed, advance = run.distance - oldSpeed * Dt;
                p.VX += ux * gain; p.VY += uy * gain;
                return (mx + ux * advance, my + uy * advance);
            }
            double first = reversing ? Clamp(-(p.VX * ux + p.VY * uy), 0, dv) : dv;
            double duration = Math.Min(Dt, first / rate);
            double change = duration * rate;
            double distance = change * (Dt - 0.5 * duration);
            if (reversing && duration < Dt)
            {
                double left = Dt - duration;
                double rise = Math.Min(left, (dv - first) / accel);
                distance += rise * accel * (left - 0.5 * rise);
                change += rise * accel;
            }
            p.VX += ux * change; p.VY += uy * change;
            return (mx + ux * distance, my + uy * distance);
        }

        // Yakın savunmada göğüs topa, uzun dönüş koşusunda güzergâha bakar.
        // Topun adım başı konumu kullanılır, iki takımın işlenme sırasına bağlı değildir.
        private bool FacePlay(PS p, double vx, double vy, double distance)
        {
            if (p.Gk || _b.State == BallState.Dead)
            {
                p.FaceX = p.FaceY = 0;
                return false;
            }
            double bx = _b.X - p.X, by = _b.Y - p.Y, ballSq = bx * bx + by * by;
            double speed = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
            bool defend = _b.Holder != null && p.Team != _b.Holder.Team && ballSq <= 15 * 15
                && (p.Team == 0 ? bx : -bx) >= -1 && distance < 7 && speed < 5.5;
            double x = vx, y = vy;
            if (defend || (_b.Receiver == p && _b.State == BallState.Flight && speed < 3.5))
            {
                x = bx; y = by;
                if (!defend && ballSq < 1) { x = _b.FX0 - p.X; y = _b.FY0 - p.Y; }
            }
            else if (speed > 2) { x = p.VX; y = p.VY; }
            else if (x * x + y * y < 0.1 && p != _b.Holder) { x = bx; y = by; }
            double len = Math.Sqrt(x * x + y * y);
            if (len < 0.05) return false;
            x /= len; y /= len;
            if (p.FaceX != 0 || p.FaceY != 0)
            {
                double cross = p.FaceX * y - p.FaceY * x;
                double dot = p.FaceX * x + p.FaceY * y;
                double agility = p.A.Fm(Attr.Agility) / 20.0;
                double limit = Dt * (_c.MatchFaceTurnRate + _c.MatchFaceTurnAgility * agility) * (1 - _c.MatchFaceTurnSpeedCut * Math.Min(1, speed / p.MaxSpeed));   // GameConfig: gövdenin adım başına dönüş sınırı
                if (dot < DMath.Cos(limit))
                {
                    double angle = cross < 0 ? -limit : limit;
                    x = p.FaceX * DMath.Cos(angle) - p.FaceY * DMath.Sin(angle);
                    y = p.FaceX * DMath.Sin(angle) + p.FaceY * DMath.Cos(angle);
                }
            }
            p.FaceX = x; p.FaceY = y;
            return defend;
        }

        private double DefensiveSpeed(PS p, double vx, double vy, double speed)
        {
            if (speed < 0.1) return speed;
            double forward = (vx * p.FaceX + vy * p.FaceY) / speed;
            double back = Math.Max(0, -forward);
            double top = SprintLimit(p, Tire(p), false);
            double balance = p.A.Fm(Attr.Balance) / 20.0;
            double retreat = _c.MatchBackSpeed + _c.MatchBackSpeedBalance * balance;   // GameConfig: geri ve yana hareketin azami hıza oranı
            double lateral = (vx * p.FaceY - vy * p.FaceX) / speed;
            double shuffle = _c.MatchSideSpeed + _c.MatchSideSpeedAgility * p.A.Fm(Attr.Agility) / 20.0 + _c.MatchSideSpeedBalance * balance;
            double cost = 1 + back * back * (1 / (retreat * retreat) - 1)
                + lateral * lateral * (1 / (shuffle * shuffle) - 1);
            return Math.Min(speed, top / Math.Sqrt(cost));
        }

        // İki ayak izi arasındaki sabit boşluktan ayrı, açık oyundaki gövde teması.
        private const double BodyGap = 0.62;

        private void StopNormal(PS p, double nx, double ny, double shift)
        {
            if (shift <= 1e-7) return;
            double before = Dist(p.X0, p.Y0, p.X, p.Y);
            p.X = Clamp(p.X - nx * shift, 0.2, L - 0.2);
            p.Y = Clamp(p.Y - ny * shift, 0.2, W - 0.2);
            // Temas yüzeyine doğru olan hızı sil. Adımın tersine dönen teğetsel bileşen varsa
            // oyuncunun yeniden dengelenmesi gerekir. Aynı yöndeki kayma ise korunur.
            double along = Math.Max(0, p.VX * nx + p.VY * ny);
            p.VX -= along * nx; p.VY -= along * ny;
            p.SVX -= 0.55 * along * nx; p.SVY -= 0.55 * along * ny;
            double dx = p.X - p.X0, dy = p.Y - p.Y0;
            double dot = p.VX * dx + p.VY * dy;
            if (along > 1e-6 && dot < -1e-6)
            {
                double cosine = dot / Math.Sqrt((p.VX * p.VX + p.VY * p.VY) * (dx * dx + dy * dy));
                double keep = 1 + 0.65 * cosine;
                p.SVX += 0.55 * (keep - 1) * p.VX; p.SVY += 0.55 * (keep - 1) * p.VY;
                p.VX *= keep; p.VY *= keep;
            }
            if (p == _b.Holder)
                p.CarryM = Math.Max(0, p.CarryM + Dist(p.X0, p.Y0, p.X, p.Y) - before);
        }

        // Temasta güç ve denge, mevcut adımın ne kadarını koruyabildiğini değiştirir.
        // Ek mesafe, topa sahip olma veya otomatik ikili mücadele sonucu üretmez.
        private static double Bracing(PS p, double nx, double ny)
        {
            double strength = p.A.Fm(Attr.Strength) / 20.0;
            double balance = p.A.Fm(Attr.Balance) / 20.0;
            double shoulder = 1 - Math.Abs(p.FaceX * nx + p.FaceY * ny);
            return (0.52 * strength + 0.38 * balance + 0.10 * shoulder) * (1 - 0.25 * Tire(p));
        }

        private bool BodyContact(PS a, PS b) => ResolvePair(a, b, BodyGap);

        private bool ResolvePair(PS a, PS b, double gap)
        {
            double x = b.X0 - a.X0, y = b.Y0 - a.Y0, ex = b.X - a.X, ey = b.Y - a.Y;
            if (x > gap && ex > gap || x < -gap && ex < -gap
                || y > gap && ey > gap || y < -gap && ey < -gap) return false;
            double vx = ex - x, vy = ey - y, dot = x * vx + y * vy;
            double start = x * x + y * y, radius2 = gap * gap;
            double nx = x, ny = y;
            if (start > radius2)
            {
                double v2 = vx * vx + vy * vy;
                if (dot >= 0 || v2 < 1e-10) return false;
                // İlk temas zamanı, iki doğrunun uzayda kesişmesinden farklıdır.
                double disc = dot * dot - v2 * (start - radius2);
                if (disc <= 0) return false;
                double t = (-dot - Math.Sqrt(disc)) / v2;
                if (t >= 1) return false;
                nx += t * vx; ny += t * vy;
            }
            double len = Math.Sqrt(nx * nx + ny * ny);
            if (len < 1e-6) return false;
            nx /= len; ny /= len;
            double missing = gap - ex * nx - ey * ny;
            if (missing < 1e-6) return false;
            double da = Math.Max(0, (a.X - a.X0) * nx + (a.Y - a.Y0) * ny);
            double db = Math.Max(0, (b.X0 - b.X) * nx + (b.Y0 - b.Y) * ny);
            double part = da + db < 1e-6 ? 0.5 : da / (da + db);
            double first = missing * part;
            if (a.Team != b.Team && da > 0 && db > 0 && missing < da + db)
            {
                double edge = Bracing(b, nx, ny) - Bracing(a, nx, ny);
                first = Clamp(first + edge * Math.Min(0.30, 0.45 * missing),
                    Math.Max(0, missing - db), Math.Min(da, missing));
            }
            double ax = a.X, ay = a.Y, bx = b.X, by = b.Y;
            StopNormal(a, nx, ny, first);
            StopNormal(b, -nx, -ny, missing - first);
            // Sınırda dışarı doğru atılamayan adımı diğer oyuncuya paylaştır.
            // Top saklamanın daha geniş mesafesini fiziksel itişe dönüştürme.
            if (gap == BodyGap)
            {
                double heldA = first - (ax - a.X) * nx - (ay - a.Y) * ny;
                double heldB = missing - first - (b.X - bx) * nx - (b.Y - by) * ny;
                if (heldA > 1e-6 && heldB <= 1e-6) StopNormal(b, -nx, -ny, Math.Min(heldA, 0.30));
                if (heldB > 1e-6 && heldA <= 1e-6) StopNormal(a, nx, ny, Math.Min(heldB, 0.30));
            }
            return true;
        }

        private void ShieldCarrier(PS holder)
        {
            if (holder == null || holder.GkHands || _tm < holder.DuelUntil) return;
            foreach (var defender in _t[1 - holder.Team].Pitch)
            {
                if (defender.Gk || _tm < defender.BeatenUntil || _tm < defender.DuelUntil) continue;
                double dx = defender.X0 - holder.X0, dy = defender.Y0 - holder.Y0;
                double start = Math.Sqrt(dx * dx + dy * dy);
                if (start < BodyGap) continue;
                double hx = holder.X, hy = holder.Y;
                // Bir önceki adımda yakın duranları geriye itme. Top sahibi geçilmiş rakibe takılmaz.
                if (!ResolvePair(holder, defender, Math.Min(1.3, start))) continue;
                if (holder.BlockedBy == null && dx * (hx - holder.X0) + dy * (hy - holder.Y0) > 0
                    && Dist(hx, hy, holder.X, holder.Y) > 0.05)
                    holder.BlockedBy = defender;
            }
        }

        // Aynı anda birden fazla komşu varsa düzeltmeleri tek vektörde topla.
        // Yumuşak yerleşim düzeltmesi, zorunlu gövde ayrımından önce uygulanır.
        private static void SpaceStep(PS p)
        {
            double d2 = p.SpaceX * p.SpaceX + p.SpaceY * p.SpaceY;
            if (d2 == 0) return;
            double k = d2 > 0.09 ? 0.30 / Math.Sqrt(d2) : 1;
            p.X = Clamp(p.X + k * p.SpaceX, 0.2, L - 0.2);
            p.Y = Clamp(p.Y + k * p.SpaceY, 0.2, W - 0.2);
            p.SpaceX = p.SpaceY = 0;
        }

        private void ResolveContacts()
        {
            // Sıra sabit. Kalabalıkta sonraki çiftin yer değiştirmesi önceki teması bozabilir.
            // Üçlü sıkışmada düzeltmeler birkaç tur sürebilir. İlk kararlı turda çık.
            for (int pass = 0; pass < 12; pass++)
            {
                bool changed = false;
                for (int i = 0; i < _all.Count; i++)
                {
                    PS a = _all[i];
                    if (!a.OnPitch || a.Throwing || a.Y < 0 || a.Y > W) continue;
                    for (int j = i + 1; j < _all.Count; j++)
                    {
                        PS b = _all[j];
                        if (!b.OnPitch || b.Throwing || b.Y < 0 || b.Y > W) continue;
                        if (BodyContact(a, b)) changed = true;
                    }
                }
                if (!changed) break;
            }
        }

        /// <summary>UZUN SÜRÜŞ (karar, MatchLongCarry): topu tutan saha oyuncusunun bu sahiplikte topla koştuğu yol [0] m'yi geçince 0'dan büyür, [1] m'de 1 olur (kaleci ve kural kapalıyken 0).
        /// Büyüdükçe: topla koşu yavaşlar (Move), yanındaki / peşindeki rakip daha çabuk ve daha uzaktan dalar, geçilen savunmacı yeniden dalar, ikili mücadele savunmacıya döner (Tackles),
        /// kontranın sürüş primi ve geri pas cezası söner (Decide) — tek oyuncu sahayı baştan başa geçmez.</summary>
        private double LongCarry(PS h)
        {
            var lc = _c.MatchLongCarry;
            if (lc == null || lc.Length < 8 || lc[0] <= 0 || h == null || h.Gk) return 0;
            return Clamp((h.CarryM - lc[0]) / Math.Max(1.0, lc[1] - lc[0]), 0, 1);
        }

        /// <summary>YALNIZ SÜRÜŞ (karar, MatchLoneCarry): topu tutan saha oyuncusu takımından kopmuş mu — [0] m içinde, topun en çok [1] m gerisinde arkadaşı yok; kale tarafında en az [2] rakip saha oyuncusu var
        /// (savunma yerleşik); [3] m içinde rakip yok (baskı / kovalayan yok); top [4] m'den geride; oyun akıyor, kontra değil. Böyle oyuncu depar atmaz (Move: tempo tavanı MatchCalmCarry), takım yetişir.</summary>
        private bool LoneCarry(PS h)
        {
            var lc = _c.MatchLoneCarry;
            if (lc == null || lc.Length < 5 || lc[0] <= 0 || h.Gk || _restart != Restart.None) return false;
            int team = h.Team; double hx = Gx(team, h.X);
            if (hx >= lc[4] || CounterActive(team) || BreakOn(team)) return false;
            int goalSide = 0;
            foreach (var o in _t[1 - team].Pitch)
            {
                if (o.Gk) continue;
                if (Dist(o, h) < lc[3]) return false;
                if (Gx(team, o.X) > hx + 1) goalSide++;
            }
            if (goalSide < lc[2]) return false;
            foreach (var q in _t[team].Pitch)
                if (q != h && !q.Gk && Dist(q, h) < lc[0] && Gx(team, q.X) > hx - lc[1]) return false;
            return true;
        }

        private void Move()
        {
            bool counterOn = _b.State != BallState.Dead && _b.LastTeam >= 0 && CounterActive(_b.LastTeam);   // topa sahip takım geçişte (kontra): hücumun ileri oyuncuları ve savunmanın gerisi canlı
            foreach (var p in _all)
            {
                if (!p.OnPitch) continue;
                if (((int)Math.Floor((_tm + p.Idx * 0.37) / 3.0)) != ((int)Math.Floor((_tm - Dt + p.Idx * 0.37) / 3.0))) { double ns = _b.LastTeam == p.Team ? 1.5 : 1.0; p.NoiseX = 0.75 * p.NoiseX + Gauss() * 0.35 * ns; p.NoiseY = 0.75 * p.NoiseY + Gauss() * 0.30 * ns; p.PaceNoise = 0.80 + 0.35 * Rnd(); }   // hücumda sapma ×1
                // Serbest hareket (yavaş sapma): her 6 sn'de yeni hedef (satıra göre genlik: forvet / hücum ortası 3,5 m · orta 3,0 · DM 2,5 · defans 1,8; kaleci yok; × gezme eğilimi; hücumda ×1,2, savunmada ×0,75), hedefe ≈ 8 sn'de yaklaşır —
                // şekil yerindeki oyuncu bir noktada dikilmez, çevresinde dolaşır (eskiden ısı haritası iki çizgiden ibaretti: blok topla ileri geri, yanal kayma; oyuncular robot gibi görünüyordu)
                if (!p.Gk && ((int)Math.Floor((_tm + p.Idx * 0.53) / 5.0)) != ((int)Math.Floor((_tm - Dt + p.Idx * 0.53) / 5.0)))
                {
                    double amp = (p.Row <= 1 ? 5.0 : p.Row == 2 ? 4.5 : p.Row == 3 ? 3.5 : 2.5) * p.Roam * (_b.LastTeam == p.Team ? 1.2 : 0.75);
                    p.DriftTX = Gauss() * amp * 0.8; p.DriftTY = Gauss() * amp;
                }
                p.DriftX += (p.DriftTX - p.DriftX) * 0.08; p.DriftY += (p.DriftTY - p.DriftY) * 0.08;   // (küçük gürültü: hücumda sapma ×1,5: şekil yerindeki oyuncu 3 sn'de bir yarım adım atar)
                double dx = p.TX - p.X, dy = p.TY - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
                bool holderNow = p == _b.Holder;
                bool sprint = p.Sprint || d > 18 || holderNow && d > 8;
                bool lone = holderNow && _c.MatchCalmCarry < 1 && LoneCarry(p);   // takımından kopmuş sürücü: depar yok, hafif tempo
                // tempo hedefe uzaklıkla sürekli değişir: yakın hedefe yürür (0,30), 10 m'den uzağa koşar (0,80), koşu istenmişse / çok uzaksa tam hız — herkes aynı hızda koşmaz;
                // topu tutan yürümez, en az tempolu koşuda (0,45) topla gider
                // Sürücünün hızlanması (topu önüne atıp koşma): topla sürerken hedefi 6 m'den uzaksa, 4 m içinde arkadan kovalayan varsa, önü açıksa (hız yönünde 9 m, ±3,5 m içinde rakip yok) ve deposu doluysa (> 0,5), bekleme süresi (5 sn) dolmuşsa
                // adımda %25–70 (Pace'e göre) olasılıkla 1,2–2,4 sn (Acceleration'a göre) hızlanır: tam hız, sürüş çarpanı +0,15 (en çok 0,95), depo iki kat hızlı boşalır — sürücü kovalayandan 1–3 m kopar; sonra toplar
                if (holderNow && p.Carrying && _tm >= p.BurstUntil && _tm >= p.BurstCd && p.Burst > 0.5 && d > 6 && _b.State == BallState.Held)
                {
                    double vl = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                    if (vl > 2.5)
                    {
                        double ux0 = p.VX / vl, uy0 = p.VY / vl; bool chased = false, open = true;
                        foreach (var o in _t[1 - p.Team].Pitch)
                        {
                            if (o.Gk) continue;
                            double ox = o.X - p.X, oy = o.Y - p.Y, alongO = ox * ux0 + oy * uy0, perpO = Math.Abs(-ox * uy0 + oy * ux0), od = Math.Sqrt(ox * ox + oy * oy);
                            if (alongO < 0 && od < 4.0) chased = true;
                            if (alongO > 0 && alongO < 9.0 && perpO < 3.5) open = false;
                        }
                        if (chased && open && Rnd() < (0.25 + 0.45 * p.Comp[(int)Comp.Pace] / 20.0) * (1 - 0.5 * Tire(p))) { p.BurstUntil = _tm + 1.2 + 1.2 * p.A.Fm(Attr.Acceleration) / 20.0; p.BurstCd = _tm + 5.0; }
                        // Serbest koşu (forvet, hücum ortası, kanat — satır ≤ 1 ya da kanat hücumcusu): rakip yarı sahasında (MatchFreeRunFrom m'den ileride) önü uzun açıksa (koşu yönünde MatchFreeRunOpen m, ±4 m rakip yok) kovalayan olmasa da topla hızlanır — hedefi 8 m+ uzakta; 2 sn, bekleme yok (önü açık kaldıkça sürer, depo tükenince biter)
                        else if (!chased && !lone && d > 8 && (p.Row <= 1 || p.WideAtt) && Gx(p.Team, p.X) > _c.MatchFreeRunFrom && FreeAhead(p, ux0, uy0, _c.MatchFreeRunOpen, 4.0) && Rnd() < (0.5 + 0.5 * p.Comp[(int)Comp.Pace] / 20.0) * (1 - 0.5 * Tire(p))) { p.BurstUntil = _tm + 2.0; p.BurstCd = _tm; p.FreeRunUntil = p.BurstUntil; }
                    }
                }
                bool bursting = holderNow && _tm < p.BurstUntil && !lone;
                if (bursting) sprint = true;
                // SAKİN KURULUM: kendi yarı sahasında, MatchBuildUpFree m içinde rakip yokken ve geçiş anı değilken topu tutan topla koşmaz — sürüş temposu en çok MatchCalmCarry (hafif koşu); baskı gelince / orta sahayı geçince normal sürüş
                bool calmCarry = lone || holderNow && !bursting && !p.Gk && _c.MatchCalmCarry < 1 && _restart == Restart.None && Gx(p.Team, p.X) < L / 2 && !CounterActive(p.Team) && NearestOutfield(1 - p.Team, p.X, p.Y, _c.MatchBuildUpFree) == null;
                if (calmCarry) sprint = false;
                double pace = sprint ? 1.0 : holderNow ? (p.Carrying || _tm <= p.RunOnUntil ? (d > 4 ? 1.0 : 0.80) : Clamp(0.38 + 0.05 * d, 0.38, 0.85)) : Clamp(0.30 + 0.05 * d, 0.30, 0.80);   // sürüş: koridor açıkken tam tempo (ara noktaya yaklaşırken yavaşlama yok; 3 m kala yeni hedef gelir), hedefin dibinde 0,80; bekleme / sürüklenme hedefe uzaklıkla yavaş
                if (holderNow && !sprint) pace *= 0.90 + 0.5 * (p.PaceNoise - 0.80);   // sürücünün temposu da dalgalanır (×0,90–1,075, 3 sn'de bir): topla koşan hep aynı hızda akmaz
                if (calmCarry) pace = Math.Min(pace, _c.MatchCalmCarry);
                // yerinde durma: topla / rakiple ilgisi olmayan oyuncu hedefine 1 m yaklaşınca durur, hedef 2,5 m'den fazla uzaklaşınca yeniden yürür (sürekli kıpırdanma yok)
                // BARAJ ÜYESİ sıradaki yerine TAM oturur (karar: baraj tek çizgidir — top–kale doğrusuna dik): yerinde durma eşiği ve sakin tempo ona işlemez, son 0,3 m'de yerine basar
                bool wallMan = _b.State == BallState.Dead && _restart == Restart.FreeKick && p.Team != _restartTeam && _wall.Contains(p);
                bool actorNow = p.Chase || holderNow || p == _b.Receiver || p.Sprint || wallMan;
                if (_kickOffWalk) { sprint = false; pace = Clamp(0.30 + 0.04 * d, 0.30, 0.55); actorNow = true; p.Chase = true; }
                // penaltı kurulumu: herkes yerine YÜRÜR (4 m içinde yürüyüş, 20 m'den uzaktan hafif koşu — arası doğrusal), vurucu son koşusunda MatchPenaltyRunPace; hedefte tam durur
                if (PenaltyPending) { sprint = false; actorNow = true; p.Chase = true; pace = p == _taker && _penState >= 4 ? _c.MatchPenaltyRunPace : _c.MatchPenaltyWalkPace + (_c.MatchPenaltyJogPace - _c.MatchPenaltyWalkPace) * Clamp((d - 4) / 16.0, 0, 1); }   // gol sonrası santraya dönüş: jog (≈ 4 m/s), uzaklık yavaşlatması yok, hedefte tam durur
                // SAKİN TEMPO (karar: herkes her an koşmaz — top uzaktayken ve oyun sakinken oyuncu yürür, atak gelişince / top yaklaşınca hızlanır). CANLILIK 0–1 = en büyüğü:
                //   (1) topa yakınlık — MatchCalmNear m içinde 1, MatchCalmFar m'den uzakta 0;
                //   (2) oyunun evresi — hücumda top takım bakışıyla MatchCalmAtt[0] m'de 0, MatchCalmAtt[1] m'den ileride 1 (ileri oyuncular ve orta saha tam; DM / kanat bek × MatchCalmBackK[0], defans × [1]:
                //       geridekiler atağa koşarak katılmaz); savunmada top MatchCalmDef[1] m'den uzaktayken 0, MatchCalmDef[0] m'den yakınken 1;
                //   (3) kontra (topa sahip takım geçişteyken — CounterActive): hücumun ileri oyuncuları ve orta sahası 1, savunmanın DM / defansı 1, savunmanın ilerideki oyuncuları en az 0,5.
                // ŞEKİL oyuncusu (topla / rakiple ilgisi yok): tempo tavanı MatchCalmPace … 0,80, tabanı MatchCalmFloor … 0,30 (canlılıkla doğrusal); × çalışkanlık. Canlılık 0,5'in altındayken uzak hedefe (18 m+) sprint atmaz,
                //   hücumda ileri çıkışın koşu tabanı işlemez. Savunan hat (satır ≥ 3) top MatchCalmLineDist m içindeyken hep canlı (hattını / adamını tutar). Duran topta 0,5.
                // KOŞU İSTENMİŞ oyuncu (destek, bindirme, hattın arkasına koşu, markaj, toparlanma — topa / rakibe doğrudan koşan değil): temposu MatchCalmRun … 1 (canlılıkla doğrusal) — sakin kurulumda bu koşular hafif tempoda yapılır.
                // Presçi, alıcı, sahipsiz topu kovalayan ve topu tutan (Chase / holder) bu kuralın dışındadır.
                double urg = 1;
                if (!holderNow && !p.Chase && p != _b.Receiver && !p.Gk && !_kickOffWalk && !PenaltyPending && !wallMan)
                {
                    double bd = Dist(p.X, p.Y, _b.X, _b.Y), bxT = Gx(p.Team, _b.X); bool mine = _b.LastTeam == p.Team, deadB = _b.State == BallState.Dead;
                    if (deadB) urg = 0.5;
                    else
                    {
                        double prox = 1 - Clamp((bd - _c.MatchCalmNear) / Math.Max(1.0, _c.MatchCalmFar - _c.MatchCalmNear), 0, 1);
                        double phase = mine ? Clamp((bxT - _c.MatchCalmAtt[0]) / Math.Max(1.0, _c.MatchCalmAtt[1] - _c.MatchCalmAtt[0]), 0, 1) * (p.Row <= 2 ? 1.0 : p.Row == 3 ? _c.MatchCalmBackK[0] : _c.MatchCalmBackK[1])
                                            : Clamp((_c.MatchCalmDef[1] - bxT) / Math.Max(1.0, _c.MatchCalmDef[1] - _c.MatchCalmDef[0]), 0, 1);
                        urg = Math.Max(prox, phase);
                    if (mine && p.Row >= 3 && !_b.IsShot && (_b.State == BallState.Held || _b.State == BallState.Flight))
                        urg = Math.Max(urg, SupportUrgency(p, bxT, Gy(p.Team, _b.Y), p.Team == 0 ? dx : -dx));
                        if (p.Row >= 3 && !mine && bd < _c.MatchCalmLineDist) urg = 1;
                        if (counterOn) { if (mine ? p.Row <= 2 : p.Row >= 3) urg = 1; else if (!mine) urg = Math.Max(urg, 0.5); }   // kontra: hücumun ileri oyuncuları koşar, savunmanın gerisi koşarak döner, ilerideki oyuncuları tempolu döner
                    }
                    if (p.Sprint)
                    {   // koşu istenmiş: sakin evrede hafif tempoda
                        if (!deadB && urg < 1) { pace = Math.Min(pace, _c.MatchCalmRun + (1 - _c.MatchCalmRun) * urg); if (urg < 0.5) sprint = false; }
                    }
                    else
                    {
                        if (sprint && urg < 0.5) sprint = false;
                        if (!sprint)
                        {
                            double cap = _c.MatchCalmPace + (0.80 - _c.MatchCalmPace) * urg, floor = _c.MatchCalmFloor + (0.30 - _c.MatchCalmFloor) * urg;
                            pace = Clamp(floor + 0.05 * d, floor, cap);
                            // takım topa sahipken İLERİ çıkış en az koşu temposunda (0,55–0,75): blok topla birlikte yükselir — yalnız oyun canlıyken (canlılık ≥ 0,5); sakin kurulumda blok yürüyerek / hafif koşuyla çıkar
                            double fwdD = (p.Team == 0 ? dx : -dx);
                            if (mine && fwdD > 4 && d > 4 && urg >= 0.5) pace = Math.Max(pace, Clamp(0.45 + 0.025 * d, 0.55, 0.75));
                        }
                    }
                }
                // arka arkaya koşu yok: topsuz oyuncu, 7 m içinde aynı yöne koşan ve önünde olan takım arkadaşı varsa yavaşlar (×0,6) — ikili açılır, arkadaki geriden gelir
                if (!(p.Chase || holderNow || p == _b.Receiver) && d > 3)
                {
                    double ux = dx / d, uy = dy / d;
                    foreach (var q in _t[p.Team].Pitch)
                    {
                        if (q == p || q.Gk) continue;
                        double qdx = q.X - p.X, qdy = q.Y - p.Y, qd = Math.Sqrt(qdx * qdx + qdy * qdy); if (qd > 7 || qd < 0.01) continue;
                        double qv = Math.Sqrt(q.VX * q.VX + q.VY * q.VY); if (qv < 2.0) continue;
                        if ((q.VX * ux + q.VY * uy) / qv > 0.8 && (qdx * ux + qdy * uy) / qd > 0.3) { pace *= 0.6; break; }
                    }
                }
                // yerinde durma: hücumda eşikler dar (0,5 m'de durur, 1,2 m'de yürür — topla oynayan takımda herkes küçük ayarlar yapar), savunmada geniş (1 / 2,5 m: alan tutan titremez); salınan ileri oyuncu hiç durmaz
                bool poss = _b.LastTeam == p.Team && _b.State != BallState.Dead;
                double idleOut = poss ? 1.2 : 2.5, idleIn = poss ? 0.5 : 1.0;
                if (urg < 1) { idleOut += (Math.Max(idleOut, _c.MatchCalmIdleOut) - idleOut) * (1 - urg); idleIn += (Math.Max(idleIn, _c.MatchCalmIdleIn) - idleIn) * (1 - urg); }   // sakin oyuncu daha geç kıpırdar: hedefi MatchCalmIdleOut m uzaklaşana kadar yürür (≈ 1 m/sn), koşmaz
                if (!actorNow) { if (p.Idle) { if (d > idleOut) p.Idle = false; } else if (d < idleIn) p.Idle = true; } else p.Idle = false;
                // yerinde duran oyuncu çakılı kalmaz: hedefi 0,5 m'den (hücumda 0,35) uzaklaşınca oraya YÜRÜR (≈ 1 m/s, hedefe yaklaşırken daha da yavaş) — savunma hattındaki stoperler blok yavaş kayarken 6–8 sn hiç kıpırdamadan duruyordu
                bool idleWalk = false;
                if (p.Idle) { if (d > (poss ? 0.35 : 0.5)) { idleWalk = true; sprint = false; pace = Math.Min(pace, 0.15); } else d = 0; }   // yürüyüş temposu: azami hızın %15'i ≈ 1 m/s
                // Koşu çeşitliliği: (1) tempo dalgalanması — koşan (sprint dışı) oyuncunun temposu 3 sn'de bir %80–115 arasında değişir (kimi tempolu koşar, kimi ağır); (2) sprint deposu — tam hızda koşan oyuncunun deposu boşalır
                // (hızı en yüksek hızının %70'ini aşarken, Stamina'ya göre 8–12 sn), hızı %78'e iner, yavaş koşarken (%60 altı) 8 sn'de dolar: uzun kovalamada ya da uzun koşuda adam yavaşlar, soluklanınca yeniden hızlanır
                if (!sprint && !holderNow) pace = Math.Min(1.0, pace * p.PaceNoise);
                // Uzaktaki diziliş noktasına giderken hız dalgalanması tek başına sprint başlatmasın.
                // Topa yarışan, markaja koşan veya pas bekleyen oyuncu bu sınıra takılmaz.
                if (!actorNow && !p.Gk && !sprint && _b.State != BallState.Dead)
                    pace = Math.Min(pace, 0.60 + 0.12 * urg);
                double stamina0 = p.A.Fm(Attr.Stamina) / 20.0, tire = Tire(p);
                double spd0 = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                // yorgun oyuncunun deposu iki kat hızlı boşalır, yarı hızda dolar; sprint tabanı 0,78 → 0,68 (yorgun presçi / kovalayan belirgin geride kalır)
                if (sprint && spd0 > 0.7 * p.MaxSpeed)
                    p.Burst = Math.Max(0, p.Burst - Dt * _c.MatchBurstDrain * (1.3 - 0.6 * stamina0) * (bursting ? 2.0 : 1.0) * (1 + tire) * (1 + 0.24 * p.Load.Fatigue));
                else if (p.Burst < 1 && spd0 < 0.6 * p.MaxSpeed)
                {
                    // Dayanıklılık tüketimi, doğal kondisyon iki efor arasındaki toparlanmayı belirler.
                    double recharge = _c.MatchBurstRecharge * (1 - 0.5 * tire) * (1 - 0.30 * p.Load.Fatigue) * (1 + _c.MatchBurstNatural * (p.A.Fm(Attr.NaturalFitness) - 12));
                    p.Burst = Math.Min(1, p.Burst + Dt * recharge);
                    OnSkillSample?.Invoke(p.P.Id, "NaturalFitness", recharge);
                }
                if (sprint) pace = Math.Min(pace, (p.Chase ? 0.80 : 0.78) - 0.10 * tire + (p.Chase ? 0.20 : 0.22) * p.Burst);   // topa / rakibe koşan (presçi, alıcı) deposu doluyken tam hız, boşalınca %80: yorulan kovalayan geride kalır
                double dribble = p == _b.Holder ? CarrySpeedFactor(p) : 1.0;
                if (bursting) dribble = _tm < p.FreeRunUntil ? Math.Min(1.0, dribble + _c.MatchFreeRunDribble) : Math.Min(0.95, dribble + 0.15);   // topla koşmak yavaştır; iyi sürücü ve hızlı oyuncu daha az yavaşlar (0,66–0,90): hızlı sürücüden yavaş kovalayan kopar, hızlı kovalayan yetişir; serbest koşuda topu önüne atar — sürüş çarpanı +MatchFreeRunDribble (0,22), en çok 1 (tam hız)
                else if (_c.MatchBreakCarry > 0 && p == _b.Holder && !p.Gk && p.Carrying && BreakOn(p.Team) && spd0 > 2.0 && FreeAhead(p, p.VX / spd0, p.VY / spd0, _c.MatchBreakOpen, 4.0)) dribble = Math.Min(0.97, dribble + _c.MatchBreakCarry);   // KONTRA — HIZ: kontrada önü açık sürücü topu önüne atıp koşar (GameConfig.MatchBreakCarry)
                if (p == _b.Holder) { double lcT = LongCarry(p); if (lcT > 0) dribble *= 1 - _c.MatchLongCarry[2] * lcT; }   // UZUN SÜRÜŞ: yol uzadıkça topla koşu yavaşlar — kovalayan yetişir, arkadaşlar yaklaşır
                // en yüksek hız: 100 enerjide tam, 72'ye kadar −%4'e kadar ufak düşüş (taze–dinç ayrımı), sonra yorgunlukla −%28'e kadar: 50 enerjide ×0,88, 35'te ×0,80, 20'de ×0,70 — taze giren oyuncu yorgun rakibinden gözle görülür hızlı
                double v = p.MaxSpeed * (1 - _c.MatchTireSpeedFresh * (1 - p.Energy / 100.0)) * (1 - _c.MatchTireSpeedCut * tire) * pace * dribble * (_tm < p.BeatenUntil ? 0.45 : 1.0);   // geçilen oyuncu dönerken yavaş
                // Varışta frenle; hız vektörü bir adımda ters dönmesin. Acceleration mevcut hız sınırına ek olarak kalkışı etkiler; yorgun oyuncu ağır kalkar (−%25'e kadar)
                double accel = RunAcceleration(p, tire);
                // FREN MESAFELİ YAKLAŞMA (karar): topu tutan rakibe gelen her kovalayan (presçiler, pas okuyan) ve pası karşılayan ilk presçi (p.Arrive) hedefine fren mesafesiyle yavaşlayarak varır —
                // ApproachSpeed. Eskiden hız sınırı "bir adımda durur" sayıyordu (uzaklık / 0,30 sn); atalet (Travel: fren = ivme × 1,6) 7–8 m/s'den durmaya 4–5 m ister: presçi topu tutanın
                // üstünden / yanından 3–5 m geçip gidiyor, durup dönene kadar sürücü kaçıyordu. MatchPressBrake 0 ise eski sınır.
                bool braked = _c.MatchPressBrake > 0 && !p.Gk && (p.Arrive || p.Chase && _b.State == BallState.Held && _b.Holder != null && _b.Holder.Team != p.Team);
                bool presserNear = p.Chase && _b.Holder != null && _b.Holder.Team != p.Team && Dist(p, _b.Holder) < (braked ? 10.0 : 3.5);   // topu tutana gelen presçi son 2 m'de frenler (hız ≤ uzaklık / 0,30 sn): üstünden geçip dolanmaz, müdahale menzilinde kalır
                double recede = 0;   // topu tutan presçiden uzaklaşıyorsa (topla kaçıyorsa) fren o hızın üstüne biner: arkadan yetişir, 2,5 m geride takılı kalmaz
                if (presserNear) { double ux = _b.Holder.X - p.X, uy = _b.Holder.Y - p.Y, ul = Math.Sqrt(ux * ux + uy * uy); if (ul > 0.1) recede = Math.Max(0, (_b.Holder.VX * ux + _b.Holder.VY * uy) / ul); }
                // kale önüne gelen pasın alıcısı (varış noktası rakip kaleye 22 m içinde) topla AYNI ANDA varacak hızla koşar: erken varıp durmaz, son adımda frenlemez, varış noktasında durmaz — topun geldiği anda
                // oradan koşarak geçer (kalan süre adımın BAŞINDAN ölçülür: top adımın ortasında gelirse oyuncu aynı hızla noktayı geçer), top ayağına koşusunun içinde gelir (gelişine vuruş)
                double arriveIn = Dt; bool runThrough = false;
                if (p == _b.Receiver && _b.State == BallState.Flight && !_b.IsShot) { double ex = Gx(p.Team, _b.FX1), ey = Gy(p.Team, _b.FY1); if ((ex > 84 && Dist(ex, ey, L, 34) < 22) || p == _runRecv) { arriveIn = Math.Max(0.1, _b.FT1 - (_tm - Dt)); runThrough = true; } }   // koşusunun yoluna pas gelen alıcı da (istek koşusu, ver-kaç — _runRecv) topla aynı anda varır, durmaz
                double wantedSpeed = d < 0.15 || p.Gk && _tm < p.DownUntil || _tm < p.DuelUntil ? 0 : braked ? Math.Min(v, recede + Math.Min(d / 0.30, ApproachSpeed(p, d, recede, accel))) : presserNear ? Math.Min(v, recede + d / 0.30) : p.Chase ? Math.Min(v, d / arriveIn) : Math.Min(v, d / (holderNow ? (p.Carrying || _tm <= p.RunOnUntil ? 0.45 : 0.75) : idleWalk ? 1.2 : 0.85));
                double ndx = d > 0.01 ? dx / d : 0, ndy = d > 0.01 ? dy / d : 0;
                // TOPA ÖNCE YETİŞ (karar, MatchChaseTouch): topu önüne atmış sürücü (top ayağından [0] m'den uzak, yuvarlanıyor) topuna yetişmeden başka yöne dönmez — hedef yönü topun bir adım sonraki yerinin
                // yönünden ayrışıyorsa (cos < [1]) topa koşar; yeni yöne, topa dokunduğu anda döner (DribbleBall). Eskiden hedef değişince hemen dönüyor, top 3,1 m açılıp rakipsiz kaçıyordu.
                var cht = _c.MatchChaseTouch;
                if (cht != null && cht.Length >= 4 && cht[0] > 0 && holderNow && p.Carrying && !p.Gk && _b.State == BallState.Held && _restart == Restart.None && _tm - p.TapAt <= Dt)
                {
                    double rl = Dist(p.RollX, p.RollY, 0, 0), dec = Math.Max(0, 1 - Dt * 1.8 / Math.Max(0.1, rl));
                    double ax = _b.X + p.RollX * Dt * (1 + dec) / 2 - p.X, ay = _b.Y + p.RollY * Dt * (1 + dec) / 2 - p.Y, al = Math.Sqrt(ax * ax + ay * ay);
                    if (Dist(p.X, p.Y, _b.X, _b.Y) > cht[0] && al > 0.3 && (ax * ndx + ay * ndy) / al < cht[1]) { ndx = ax / al; ndy = ay / al; }
                }
                double wantVX = ndx * wantedSpeed, wantVY = ndy * wantedSpeed;
                if (p == p.Own.Press1 && _b.Holder != null && p.Team != _b.Holder.Team)
                {
                    (wantVX, wantVY) = Contain(p, _b.Holder, wantVX, wantVY);
                    wantedSpeed = Math.Sqrt(wantVX * wantVX + wantVY * wantVY);
                }
                if (FacePlay(p, wantVX, wantVY, d) && wantedSpeed > 0.1)
                {
                    double capped = DefensiveSpeed(p, wantVX, wantVY, wantedSpeed);
                    wantVX *= capped / wantedSpeed;
                    wantVY *= capped / wantedSpeed;
                    wantedSpeed = capped;
                }
                double startVX = p.VX, startVY = p.VY;
                var (mx, my) = Travel(p, wantVX, wantVY, wantedSpeed, accel);
                p.SVX += (p.VX - p.SVX) * 0.55; p.SVY += (p.VY - p.SVY) * 0.55;
                // Sprinti yakındaki hedefe sabitleme. Sadece yavaşlayıp hedefe ulaşan oyuncu durur.
                if (!runThrough && d > 0 && d < 0.8 && p.VX * p.VX + p.VY * p.VY < 1
                    && (mx - dx) * (mx - dx) + (my - dy) * (my - dy) < 0.01)
                { mx = dx; my = dy; p.VX = p.VY = 0; }
                else if (wallMan && d < 0.3) { mx = dx; my = dy; p.VX = p.VY = 0; }   // baraj üyesi yerine basar: sıra düz
                double step = Math.Sqrt(mx * mx + my * my);
                if (holderNow) { p.CarryM += step; if (Diag) DbgDrib[p.Team, 1] += (long)(10 * step); }
                bool outside = p.Throwing || _tm < p.OutsideUntil;   // taç atıcısı çizginin dışında (−1,5 … W + 1,5): atışa kadar ve atıştan sonra 1 sn (içeri yürür, sıçramaz)
            double beforeX = p.X, beforeY = p.Y;
                p.X = Clamp(p.X + mx, 0.2, L - 0.2); p.Y = Clamp(p.Y + my, outside ? -1.5 : 0.2, outside ? W + 1.5 : W - 0.2);
            OnPlayerTravel?.Invoke(p.P.Id, Dist(beforeX, beforeY, p.X, p.Y), _b.State == BallState.Dead);
                p.Sprint = sprint || pace >= 0.85;
                // yorgunluk: koşulan metre, gerçek hıza göre (depar 5,5 m/s+ 0,0034 · koşu 3–5,5 m/s 0,0019 · yürüyüş 0,0012 enerji/m) + 0,0012/sn; Stamina ×0,7–1,3; kaleci ×0,4; maç formu ×1–1,35 (85 altı)
                // ölçek: saha oyuncusu 90 dakikada ~12,7 km koşar (sakin tempo: sürenin yarısı yürüyüş); metre maliyeti × MatchEnergyCostK (1,56): kısa koşu mesafesini dengeler — az koşan oyuncu daha az yorulmaz
                double stamina = p.A.Fm(Attr.Stamina) / 20.0, spd = step / Dt;
                // Karşı presin ek maliyeti yalnız top kaybından sonra prese çıkanlara uygulanır.
                // top bizdeyken koşu × (1 + MatchTempoRunCost × (Tempo − 0,5) × 2) (yalnız 0,5'in üstü: yüksek tempo yorar)
                var dE = _t[p.Team].D;
                bool counterPressing = p.Pressing && _b.State != BallState.Dead && _b.LastTeam != p.Team && dE.CounterPress > 0.5
                    && !Rebuilding(p.Team) && _tm - p.Own.LostAt < 2.0 + 4.0 * dE.CounterPress;
                double cpCost = counterPressing && _c.MatchCpRunCost > 0
                    ? 1 + _c.MatchCpRunCost * Math.Min(1, (dE.CounterPress - 0.5) * 2) : 1.0;
                // Presçinin hız kazanması ve koşu yönünü değiştirmesi, fiili hıza göre ek efor.
                if (p.Pressing && _b.State != BallState.Dead && _b.LastTeam != p.Team && step > 0)
                {
                    double endSpeed = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                    double gain = Clamp((endSpeed - spd0) / (5 * Dt), 0, 1);
                    double turn = Clamp((spd0 * endSpeed - startVX * p.VX - startVY * p.VY) / 16, 0, 1);
                    cpCost *= 1 + 0.16 * gain + 0.24 * turn;
                }
                p.Energy = Math.Max(0, p.Energy - (1 - p.Prep.Energy) * p.SharpTire * p.AgeTire * p.BackTire * (step * _c.MatchEnergyCostK * (1 + 0.12 * _t[p.Team].Missing) * (spd > 5.5 ? CostSprint : spd > 3.0 ? CostRun : CostWalk) * (1.3 - 0.6 * stamina) * (p.Gk ? 0.4 : 1.0) * (p.Pressing ? _c.MatchPressRunCost : 1.0) * cpCost * (_b.LastTeam == p.Team ? 1.0 + _c.MatchTempoRunCost * Math.Max(0, (dE.Tempo - 0.5) * 2) : 0.8 + 0.4 * dE.Press) + 0.0012 * Dt));
                if (Diag && !p.Gk) { double kk = spd > 5.5 ? CostSprint : spd > 3.0 ? CostRun : CostWalk; DbgRun[spd > 5.5 ? 0 : spd > 3.0 ? 1 : 2] += step; DbgRun[3] += Dt; DbgRun[4] += step * kk; DbgRun[5] += p.SharpTire * step * (1 + 0.12 * _t[p.Team].Missing) * kk * (1.3 - 0.6 * stamina) * (p.Pressing ? 1.2 : 1.0) * (_b.LastTeam == p.Team ? 1.0 : 0.8 + 0.4 * _t[p.Team].D.Press); DbgRun[6] += p.SharpTire * 0.0012 * Dt; DbgRun[7] += 1.3 - 0.6 * stamina; DbgRun[8] += p.SharpTire; DbgRun[9] += 1; }   // topsuz koşu pres düğmesiyle pahalı (×0,88 … ×1,12: çok pres yapan takım topsuz daha çok yorulur — FM: "has to work harder off the ball"), presçi ayrıca ×1,2 (durup kalkmalı koşu)
            }
            // Yalnızca gerçek yakın teması çöz: büyük daire itmeleri yerine adım başına küçük düzeltme.
            if (_b.State == BallState.Dead && _scorer != null) return;
            if (_b.State == BallState.Held) ShieldCarrier(_b.Holder);
            bool wallUp = _b.State == BallState.Dead && _restart == Restart.FreeKick && _wall.Count > 0;
            for (int i = 0; i < _all.Count; i++)
            {
                var a = _all[i]; if (!a.OnPitch) continue;
                for (int j = i + 1; j < _all.Count; j++)
                {
                    var b = _all[j]; if (!b.OnPitch) continue;
                    if (a.Throwing || b.Throwing) continue;   // taç atıcısı çizginin dışında: temas düzeltmesi onu içeri itmesin
                    double dx = b.X - a.X, dy = b.Y - a.Y, d = Math.Sqrt(dx * dx + dy * dy);
                    double minD = a.Team == b.Team ? 2.2 : 1.4;   // takım arkadaşları birbirine değmez (daire 2,3 m), rakiple omuz omuza olabilir
                    bool aWall = wallUp && _wall.Contains(a), bWall = wallUp && _wall.Contains(b);
                    if (aWall && bWall) minD = 1.2;   // barajda omuz omuza
                    if (d >= minD) continue;
                    if (d < 0.01) { dx = 0.1 * ((i + j) % 2 == 0 ? 1 : -1); dy = 0.1; d = 0.141; }
                    double push = Math.Min(0.30, (minD - d) / 2), ux = dx / d, uy = dy / d;
                    bool aHold = _b.Holder == a || _b.Receiver == a || (aWall && !bWall), bHold = _b.Holder == b || _b.Receiver == b || (bWall && !aWall);   // baraj üyesini barajda olmayan itemez (sıra bozulmaz): yanına gelen iki kat kayar
                    if (_b.State != BallState.Dead)
                    {
                        if (!aHold) { a.SpaceX -= ux * push; a.SpaceY -= uy * push; }
                        if (!bHold) { b.SpaceX += ux * push; b.SpaceY += uy * push; }
                        continue;
                    }
                    if (!aHold) { a.X -= ux * push * (bHold ? 2 : 1); a.Y -= uy * push * (bHold ? 2 : 1); }
                    if (!bHold) { b.X += ux * push * (aHold ? 2 : 1); b.Y += uy * push * (aHold ? 2 : 1); }
                    a.X = Clamp(a.X, 0.2, L - 0.2); a.Y = Clamp(a.Y, 0.2, W - 0.2);
                    b.X = Clamp(b.X, 0.2, L - 0.2); b.Y = Clamp(b.Y, 0.2, W - 0.2);
                }

            }
            if (_b.State != BallState.Dead)
            {
                foreach (var p in _all) if (p.OnPitch) SpaceStep(p);
                ResolveContacts();
            }
        }

        /// <summary>Koşu enerjisi (enerji / metre, gerçek hıza göre): depar 5,5 m/s+ · koşu 3–5,5 m/s · yürüyüş. Motor saha oyuncusuna 90 dakikada ~18 km koşturur (gerçek maçta ~11 km), bu yüzden metre başı değer
        /// gerçek maçtakinin yarısıdır (eski 0,0068 / 0,0038 / 0,0024 ile maç sonu enerjisi ~16'ya, oyuncuların yarısı 15'in altına iniyordu): maç formu yerinde, ortalama Stamina'lı oyuncu 100'den ~58'e iner.</summary>
        private const double CostSprint = 0.0034, CostRun = 0.0019, CostWalk = 0.0012;
    }
}
