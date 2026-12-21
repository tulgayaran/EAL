using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        private (PS first, PS second, PS third, bool supported, bool broken) SelectPressers(
            TS t, PS holder, double bx, bool inPoss, bool dead)
        {
            int ti = t.Index;
            var D = t.D;
            var pitch = t.Pitch;
            PS press1 = null, press2 = null, press3 = null;
            bool cpReady = false;
            bool broken = !inPoss && !dead && bx > 34 && Rebuilding(ti);
            if (inPoss || dead) { t.Press1 = null; t.Regrouping = false; }
            if (!inPoss && !dead)
            {
                // Topun konumu, takımın baskı çizgisi ve geçiş anı temel mesafeyi belirler.
                bool oppHalf = bx > 55;
                bool cpWindow = !broken && _tm - _turnoverAt < 2.0 + 4.0 * D.CounterPress;   // karşı pres penceresi: top kaybından sonraki 2 / 4 / 6 sn
                double widthCp = cpWindow ? (0.5 - D.Width) * 20 : 0;   // dar hücum şekli top kaybında daha iyi karşı pres yeri: tetik + (0,5 − W) × 20 m (Very narrow +5,8 m, Very wide −3,8 m; iki yarı sahada da)
                double cpk = cpWindow ? (D.CounterPress - 0.5) * 2 : 0;   // karşı pres payı pencerede: −1 (Regroup) … +1 (Gegenpress + Counter-press)
                // karşı pres yeterli adam ister ("requires enough nearby players"): topa MatchCpNearbyRange m içinde MatchCpNearby saha oyuncusu yoksa karşı pres payı ve ikinci presçi düşer, takım şekle döner
                cpReady = cpWindow && CounterSupport(t, _b.X, _b.Y);
                // Dar yerleşim ve top kaybı bonusları iki yarı sahada da gerçek desteğe bağlı.
                // Yakın müdahale ve geri çekilme talimatı destek yokken de geçerli.
                if (!cpReady) { cpk = Math.Min(0, cpk); widthCp = Math.Min(0, widthCp); }
                if (cpk > 0 && _c.MatchTireCp > 0) { double tt = 0; int nn = 0; foreach (var q in pitch) if (!q.Gk) { tt += Tire(q); nn++; } if (nn > 0) cpk *= Math.Max(0, 1 - _c.MatchTireCp * tt / nn); }   // yorgun takım karşı pres yapamaz: pay × (1 − MatchTireCp × saha oyuncularının ortalama yorgunluğu)
                double trigger = (oppHalf
                    ? 3 + 12 * D.Press + (holder != null && _tm - holder.ReceivedAt < 1.0 ? (1 + 2 * D.Press) : 0) + _c.MatchCpTrigger * cpk   // rakip yarı sahasında seçici: düşük presli takım 7–12 m (blok kurar, rakibin kurulumuna basmaz), yüksek presli 15–21 m; karşı pres penceresinde ± 8 m (topu kaybettiği yerde geri ister / şekle döner)
                    : 14 + 14 * D.Press + (cpReady ? 6 * D.Press * 2 * D.CounterPress : 0) + _c.MatchLineTrigger * (D.Line - 0.5) * 2) + widthCp;   // karşı pres talimatı: top kaybından sonraki 2 / 4 / 6 sn'de tetik +0 / +6P / +12P; savunma hattı: yüksek hat kendi yarıda daha uzaktan basar (Much higher +4 m, Much lower −4 m — blok sıkı, rakip arada alan bulamaz)
                // Birden çok işaret aynı uzak oyuncuyu gereksiz yere sahadan koparmasın.
                double touch = (_c.MatchPressCueTouch + _c.MatchPressCueTouchPress * D.Press) * TouchCue(holder);   // GameConfig: pres işaretlerinin tetiğe eklediği metre (taban + pres payı)
                double back = (_c.MatchPressCueBack + _c.MatchPressCueBackPress * D.Press) * BackToGoal(holder);
                double trap = (_c.MatchPressCueTrap + _c.MatchPressCueTrapPress * D.Press) * TouchlineTrap(holder, t);
                trigger += Math.Min(_c.MatchPressCueMax + _c.MatchPressCueMaxPress * D.Press, touch + back + trap);
                // havadan pasta ilk presçi varış noktasına gider (hava topunu karşılar), yerden pasta topa
                bool air = _b.State == BallState.Flight && !_b.IsShot && (_b.Lofted || _b.Chip || _b.Throw);
                double px = air ? _b.FX1 : _b.X, py = air ? _b.FY1 : _b.Y;
                // Yavaş yerden pasta adayları topun biraz ilerisinde ara. Asıl kesişimi PassTarget sınar.
                double slowPass = SlowPassCue();
                if (slowPass > 0)
                {
                    double lead = slowPass * Math.Min(0.75, 0.7 / (_b.FT1 - _tm));
                    px += (_b.FX1 - px) * lead;
                    py += (_b.FY1 - py) * lead;
                    trigger += (_c.MatchPressCueSlow + _c.MatchPressCueSlowPress * D.Press) * slowPass;
                }
                // Hareketli rakipte önündeki yolu savun. Yan koşuda stoperi hattan çağırma.
                double drive = 0;
                if (holder != null)
                {
                    double speed = Math.Sqrt(holder.SVX * holder.SVX + holder.SVY * holder.SVY);
                    double lead = Clamp((speed - 1.5) * 0.32, 0, 1.15);
                    px = Clamp(holder.X + holder.SVX * lead, 0, L);
                    py = Clamp(holder.Y + holder.SVY * lead, 0, W);
                    drive = (ti == 0 ? -1 : 1) * holder.SVX;
                }
                double CbDelay(PS q) => q.Row == 4 && q.Col >= 1 && q.Col <= 3 && bx > 25
                    ? Clamp((4 - drive) / 2, 0, 1) * Clamp((Dist(q.X, q.Y, px, py) - 2) / 4, 0, 1) : 0;
                var byDist = t.ByDist; byDist.Clear(); var bdKey = t.KeyBuf; bdKey.Clear();
                // Yakın adaylar arasında pres becerisi ve yaklaşma yönü belirleyici. Tetik mesafesi gerçek metre olarak kalır.
                foreach (var p in pitch)
                {
                    if (p.Gk || _tm < p.BeatenUntil + 1.0) continue;
                    // Anahtar saniye cinsinden. Küçük üstünlükte mevcut presçi devam eder.
                    double eta = PressTime(p, px, py);
                    double continuity = p == t.Press1 ? (p.CoverMode ? _c.MatchPressKeepCover : _c.MatchPressKeepFirst) : 0;   // GameConfig: mevcut presçinin devamlılık payı (sn)
                    if (holder != null && Dist(p, holder) < 3.5)
                    {
                        // Rakip hâlâ önümüzde ve yakındaysa öngörü noktası arkamıza düştü diye presi bırakma.
                        double along = (p.X - holder.X) * holder.SVX + (p.Y - holder.Y) * holder.SVY;
                        if (along >= 0) eta = Math.Min(eta, PressTime(p, holder.X, holder.Y));
                    }
                    double readiness = Clamp((p.Comp[(int)Comp.Press] - 12) / 10, -1, 1);
                    byDist.Add(p);
                    bdKey.Add(eta + CbDelay(p) - _c.MatchPressSkillWeight * readiness - continuity - PressCommitment(p));
                }
                SortByKey(byDist, bdKey);   // geçilen oyuncu (ikili mücadeleyi kaybeden) 2 sn presçi olmaz: peşinden koşmaz, yerine / örtmeye döner — başkası basar
                // Pres sırası ile topa gerçekten yetişebilmek ayrı koşullar.
                bool protect = holder != null || (_b.State == BallState.Flight && !_b.IsShot && !air);
                // Rakip topu kontrol ederken taktik sınırında kalan oyuncunun çıkma isteği.
                // Boş topa ve kaleye yakın tehlikeye müdahale önceliği değişmez.
                double PressRange(PS q, double range)
                {
                    double extra = holder != null && !holder.Gk && bx > 25
                        ? Math.Min(range * 0.24 * D.Press, 2.5) * WorkDrive(q) : 0;
                    return (range + extra) * (1 - _c.MatchTirePress * Tire(q));
                }
                bool ReadsPress(PS p, bool support)
                {
                    // Yakın mücadeleyi, başlamış baskıyı ve kale önünü geciktirme.
                    if (holder == null || bx < 30 || p == t.Press1 || Dist(p, holder) <= 5) return true;
                    return CueAge(holder) >= (support ? 1.2 : 0.85) * CoordinationGap(p);
                }
                bool CanClose(PS candidate) => Dist(candidate.X, candidate.Y, px, py) <= PressRange(candidate, trigger)
                    && ReadsPress(candidate, false)
                    && (!protect || !LeavesGap(candidate, px, py));
                // İkinci ve üçüncü oyuncu, başka bir arkadaşının
                // hazır olmasıyla kendi tepki süresini atlayamaz.
                bool CanSupport(PS q, PS second)
                {
                    if (cpWindow && D.CounterPress >= 0.6 && bx > 45)
                    {
                        if (!CanJoinCounter(q, _b.X, _b.Y)) return false;
                    }
                    else if (!ReadsPress(q, true)) return false;
                    return !protect || (press1 != null && !LeavesGap(q, px, py, press1, second)
                        && !LeavesGap(press1, px, py, q, second)
                        && (second == null || !LeavesGap(second, px, py, press1, q)));
                }
                foreach (var candidate in byDist)
                    if (CanClose(candidate)) { press1 = candidate; break; }
                if (press1 != null && press1 != t.Press1) press1.JockeyMix = -1;
                bool cp2 = cpReady && D.CounterPress >= 0.6;
                // İkinci ve üçüncü presçi erişemezse sıradaki uygun adayı ara.
                if (press1 != null && (cp2 || (oppHalf ? D.Press >= 0.6 : D.Press >= 0.4 || bx < 30)))
                {
                    foreach (var p in byDist)
                    {
                        if (p == press1 || ProtectStopper(p, press1, px, py)) continue;
                        double supportK = 0.82 + 0.30 * p.A.Fm(Attr.Teamwork) / 20.0;
                        double reach = PressRange(p, (15 + (cp2 ? _c.MatchCpPress2 * cpk : 0)) * supportK);
                        if (Dist(p.X, p.Y, px, py) > reach || !CanSupport(p, null)) continue;
                        press2 = p; break;
                    }
                }
                if (cp2 && cpk > 0 && _c.MatchCpPress3 > 0 && press2 != null)
                    foreach (var p in byDist)
                    {
                        if (p == press1 || p == press2 || ProtectStopper(p, press1, px, py) || Dist(p.X, p.Y, px, py) > PressRange(p, _c.MatchCpPress3)) continue;
                        if (!CanSupport(p, press2)) continue;
                        press3 = p; break;
                    }
                if (press1 == null) { press2 = null; press3 = null; }
                if (holder != null && (holder.GkHands || _gkKick == holder)) { press1 = null; press2 = null; press3 = null; }   // kaleci topu elinde tutuyor: basılmaz (boşuna koşu yok), takım şekline döner
                t.Regrouping = oppHalf && _tm - _turnoverAt < 2.0 && D.CounterPress < 0.5;   // "regroup": top kaybından sonraki 2 sn rakip yarı sahasında ilk presçi yalnız yavaşlatır (jokey, müdahale yok — "slow down the ball-carrier"), ikinci presçi gelmez, şekil kurulur
                if (t.Regrouping || broken) { press2 = null; press3 = null; }
                t.Press1 = press1;
            }
            return (press1, press2, press3, cpReady, broken);
        }

        private PS PressAtRelease(PS h)
        {
            PS nearest = null;
            double range = 5.5;
            foreach (var p in _t[1 - h.Team].Pitch)
            {
                if (!p.Pressing || p.Gk || _tm < p.BeatenUntil) continue;
                double d = Dist(p, h);
                if (d < range) { nearest = p; range = d; }
            }
            return nearest;
        }

        private void PressBeaten()
        {
            var h = _b.Passer;
            if (h == null || _b.IsCross || _b.Throw || _b.Receiver == null) return;
            double x0 = Gx(h.Team, _b.FX0), x1 = Gx(h.Team, _b.FX1), along = x1 - x0;
            bool switched = Math.Abs(_b.FY1 - _b.FY0) >= 25 && along >= -4;
            if (along < 4 && !switched) return;
            var def = _t[1 - h.Team];
            bool counter = _c.MatchBreakTurn > 0 && along >= _c.MatchBreakPass && BreakOn(h.Team);
            int passed = 0;
            foreach (var d in def.Pitch)
            {
                if (d.Gk || Gx(h.Team, d.X) >= x1 - 2) continue;
                double dist = Dist(d.X, d.Y, _b.FX0, _b.FY0);
                if (along >= 4 && dist < 3.5) d.BeatenUntil = Math.Max(d.BeatenUntil, _tm + 1.2);
                if (Gx(h.Team, d.X) <= x0 - 2) continue;
                passed++;
                if (counter && dist <= along + 2)
                    d.BeatenUntil = Math.Max(d.BeatenUntil, _tm + _c.MatchBreakTurn);
            }
            if (_b.PressedBy == null || (!switched && passed < 2)) return;
            bool shortExit = along < _c.MatchPressBreakPass;
            if (shortExit && !switched && Math.Abs(_b.FY1 - _b.FY0) < 3) return;
            OpenTransition(h, _b.PressedBy, _b.FX1, _b.FY1, switched, shortExit ? 4 : 2.5);
        }

        private double TouchlineTrap(PS h, TS def)
        {
            if (h == null || h.Gk) return 0;
            double edge = Math.Min(h.Y, W - h.Y);
            if (edge >= 9) return 0;
            double inward = h.Y < W / 2 ? h.VY : -h.VY;
            double trap = Clamp((9 - edge) / 6, 0, 1) * Clamp(1 - inward / 3.0, 0, 1);
            if (trap <= 0) return 0;
            // İçeriye açık, kısa bir çıkış pası varsa çizgi tek başına güçlü bir tetik değildir.
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q.Gk || Math.Min(q.Y, W - q.Y) < edge + 4 || Dist(h, q) > 17) continue;
                if (NearestOutfield(def.Index, q.X, q.Y, 2.5) == null && LaneOpen(h, q, def, false) > 0.45)
                    return 0.25 * trap;
            }
            return trap;
        }

        // Birinci presçinin kademesini ikinci veya üçüncü presçi olarak tekrar kullanma.
        private bool LeavesGap(PS p, double x, double y, PS other = null, PS third = null)
        {
            int team = p.Team;
            double depth = Gx(team, p.X), target = Gx(team, x);
            if (p.Row < 2 || target < 22 || target < depth + 4 || Dist(p.X, p.Y, x, y) < 5) return false;
            bool central = p.Row == 4 && p.Col >= 1 && p.Col <= 3;
            if (!central && (depth > 48 || p.Row == 2 && depth > 36)) return false;

            // Yalnızca kale tarafındaki ve yakında müdahale edebilecek oyuncu kademe sayılır.
            bool Cover(PS q) => q != p && q != other && q != third && !q.Gk && _tm >= q.BeatenUntil;
            if (central)
            {
                bool protectedLane = false;
                foreach (var q in p.Own.Pitch)
                {
                    if (!Cover(q)) continue;
                    double behind = depth - Gx(team, q.X);
                    if (behind >= -1 && behind <= 15 && Math.Abs(q.Y - p.Y) < 10)
                    { protectedLane = true; break; }
                }
                if (!protectedLane) return true;
            }
            // Bek ve ön liberoda da bırakılacak koridora giren rakibe bak.
            foreach (var o in _t[1 - team].Pitch)
            {
                if (o.Gk || o == _b.Holder || o == _b.Receiver) continue;
                double ox = Gx(team, o.X + o.VX * 0.75), oy = o.Y + o.VY * 0.75;
                if (ox > depth + 2 || ox < depth - 9 || Math.Abs(oy - p.Y) > 6) continue;
                bool tracked = false;
                foreach (var q in p.Own.Pitch)
                    if (Cover(q) && Gx(team, q.X) <= ox + 2 && Dist(Gx(team, q.X), q.Y, ox, oy) <= 6)
                    { tracked = true; break; }
                if (!tracked) return true;
            }
            return false;
        }

        // Destek oyuncusu topa değil açık kısa pasın hattına yerleşir. Aynı hattı iki kez kapatma.
        // Savunma yönünden bakıldığında sağ ayaklı rakibin güçlü tarafı -Y'dir.
        // Çizgiye yaklaşınca içeri dönüşü kapat, kaleye yakınken açıyı koru.
        private static double PressSide(PS p, PS h, double bx, double by, double gap)
        {
            if (h.Gk || bx < 20 || gap <= 1.8) return 0;
            double read = (p.A.Fm(Attr.Decisions) + p.A.Fm(Attr.Positioning)) / 40.0;
            double wide = Clamp((Math.Abs(by - 34) - 14) / 12, 0, 1);
            if (p.Own.In.Tactic?.Style == TacticStyle.ParkTheBus && p.Own.D.Press < 0.5 && bx < 55)
                wide = Math.Max(wide, Clamp((Math.Abs(by - 34) - 1) / 6, 0, 1));
            double foot = (h.P.PreferredFoot == Foot.Right ? -1 : 1) * Clamp((5 - h.P.WeakFoot) / 4.0, 0, 1);
            return (0.40 + 0.60 * read) * Clamp((gap - 1.8) / 2, 0, 1)
                * (0.85 * foot * (1 - wide) + Math.Sign(34 - by) * wide);
        }

        // Birinci oyuncu topu yavaşlatırken ikinci oyuncu merkez koşusuna giden
        // ulaşılabilir pası gölgeler. Mevcut korumayı veya arka hattı boşaltmaz.
        private (PS outlet, double x, double y) RecoveryScreen(PS first, PS second, PS h)
        {
            if (first == null || second == null || h == null || h.Gk ||
                second.Own.Antic.ContainsKey(second) || Dist(first, h) > 9) return default;
            int ti = second.Team;
            double read = (second.A.Fm(Attr.Positioning) + second.A.Fm(Attr.Anticipation)
                + second.A.Fm(Attr.Decisions)) / 60.0;
            double best = 0, sx = 0, sy = 0;
            PS outlet = null;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q.Gk) continue;
                double lead = 0.25 + 0.5 * read;
                double x = q.X + q.VX * lead, y = q.Y + q.VY * lead;
                double progress = Gx(ti, h.X) - Gx(ti, x);
                if (progress < 4 || Math.Abs(y - 34) > 16) continue;
                double length = Dist(h.X, h.Y, x, y);
                if (length < 6 || length > 29) continue;
                double reach = Clamp(8 / length, 0.3, 0.7);
                double px = h.X + (x - h.X) * reach, py = h.Y + (y - h.Y) * reach;
                double eta = ReachTime(second, px, py, 1.2);
                if (eta > 1.1 + read || LeavesGap(second, px, py, first)) continue;
                bool covered = false;
                foreach (var mate in second.Own.Pitch)
                    if (mate != second && mate != first && !mate.Gk && _tm >= mate.BeatenUntil &&
                        (Dist(mate.X, mate.Y, px, py) < 3 || Dist(mate.X, mate.Y, x, y) < 2.5))
                    { covered = true; break; }
                double value = 8 + 0.3 * progress - 0.25 * Math.Abs(y - 34) - 3 * eta;
                if (covered || value <= best) continue;
                best = value; outlet = q; sx = Gx(ti, px); sy = Gy(ti, py);
            }
            return (outlet, sx, sy);
        }

        // Yerleşik yüksek preste ilk oyuncu topa yaklaşırken ikinci oyuncu
        // erişebileceği kısa pas yolunu keser. Var olan markaj görevini bozmaz.
        private (PS outlet, double x, double y) BuildScreen(PS first, PS second, PS holder, double bx)
        {
            if (second == null || first == null || holder == null || Dist(first, holder) > 7) return default;
            if (bx <= 43 && !holder.Gk && !second.Own.Antic.ContainsKey(second))
                return ScreenInside(second, first, holder);
            if (bx < 65 || second.Own.D.Press < 0.60) return default;
            return ScreenOutlet(second, holder, null);
        }

        // İlk savunmacı topa çıkarken ikinci oyuncu tehlikeli alıcının
        // önündeki pas yolunu kapatır. Markajcı kale tarafında kalabilir.
        private (PS outlet, double x, double y) ScreenInside(PS p, PS first, PS h)
        {
            double read = (p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Teamwork)) / 60.0;
            var def = p.Own;
            PS best = null;
            double risk = 0.30, sx = 0, sy = 0;
            foreach (var runner in h.Own.Pitch)
            {
                if (runner == h || runner.Gk) continue;
                if (!def.Marked.Contains(runner))
                {
                    // Yakındaki boş pas seçeneğini bırakıp ikinci bir markaja gitme.
                    if (Dist(p, runner) < 5 && Gx(p.Team, runner.X) < 27) return default;
                    continue;
                }
                if (runner.MarkDanger <= risk || Math.Abs(runner.Y - 34) > 13 ||
                    Gx(p.Team, runner.X) > 26) continue;
                double dx = runner.X + 0.5 * runner.VX - h.X, dy = runner.Y + 0.5 * runner.VY - h.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 6 || length > 28) continue;
                double f = Clamp(1 - 5 / length, 0.42, 0.72);
                double x = h.X + dx * f, y = h.Y + dy * f;
                if (Dist(p.X, p.Y, x, y) > (4 + 7 * read) * (1 - 0.4 * Tire(p)) ||
                    LeavesGap(p, x, y, first) || ReachTime(p, x, y, 1.2) > 2.2) continue;
                bool covered = false;
                foreach (var q in def.Pitch)
                    if (q != p && q != first && !q.Gk && _tm >= q.BeatenUntil && Dist(q.X, q.Y, x, y) < 2.5)
                    { covered = true; break; }
                if (covered) continue;
                best = runner; risk = runner.MarkDanger;
                sx = Gx(p.Team, x); sy = Gy(p.Team, y);
            }
            return (best, sx, sy);
        }

        private (PS outlet, double x, double y) ScreenOutlet(PS p, PS h, PS taken)
        {
            if (p == null || h == null || p.Row == 4 || h.Gk) return (null, 0, 0);
            double best = double.MaxValue, sx = 0, sy = 0;
            PS target = null;
            double read = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Anticipation)) / 60.0;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q == taken || q.Gk || p.Own.Marked.Contains(q)) continue;
                // Destekçi pası karşılarken alıcının hareketi sürer.
                double lead = 0.25 + 0.45 * read;
                double dx = Clamp(q.X + q.VX * lead, 0, L) - h.X;
                double dy = Clamp(q.Y + q.VY * lead, 0, W) - h.Y;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < 5 || d > 19) continue;
                if (taken != null && dx * (taken.X - h.X) + dy * (taken.Y - h.Y) > 0.80 * d * Dist(taken, h)) continue;
                double k = Math.Min(0.65, 8 / d);
                double x = h.X + dx * k, y = h.Y + dy * k;
                double move = Dist(p.X, p.Y, x, y);
                if (move > (6 + 6 * read) * (1 - 0.5 * Tire(p)) || LeavesGap(p, x, y, p.Own.Press1)) continue;
                bool covered = false;
                foreach (var mate in p.Own.Pitch)
                {
                    if (mate == p || mate.Gk || _tm < mate.BeatenUntil) continue;
                    double f = Clamp(((mate.X - h.X) * dx + (mate.Y - h.Y) * dy) / (d * d), 0.3, 1);
                    if (Dist(mate.X, mate.Y, h.X + f * dx, h.Y + f * dy) < 2.0) { covered = true; break; }
                }
                if (covered) continue;
                double progress = Gx(h.Team, q.X) - Gx(h.Team, h.X);
                double closeTime = ReachTime(p, x, y, 1.2);
                if (closeTime > 2.5) continue;
                double score = 0.45 * move + 2.2 * closeTime + 0.20 * d - 0.40 * read * progress;
                if (score < best) { best = score; target = q; sx = x; sy = y; }
            }
            return (target, Gx(p.Team, sx), Gy(p.Team, sy));
        }

        private bool Rebuilding(int defendingTeam) => _pressBrokenTeam == 1 - defendingTeam
            && _tm - _pressBrokenAt < Math.Min(2.0, _pressBrokenFor);

        private bool CounterTackle(TS def, PS h) =>
            !Rebuilding(def.Index) && def.D.CounterPress >= 0.6
            && _tm - _turnoverAt < 2.0 + 4.0 * def.D.CounterPress
            && Gx(def.Index, h.X) > 55 && _b.LastTeam == h.Team && CounterSupport(def, h.X, h.Y);

        private bool CounterSupport(TS def, double x, double y)
        {
            if (_c.MatchCpNearby <= 0) return true;
            int available = 0;
            foreach (var p in def.Pitch)
            {
                if (p.Gk || _tm < p.BeatenUntil + 1) continue;
                double reach = _c.MatchCpNearbyRange * (1 - _c.MatchTirePress * Tire(p));
                if (Dist(p.X, p.Y, x, y) < reach && CanJoinCounter(p, x, y)
                    && !LeavesGap(p, x, y) && ++available >= _c.MatchCpNearby) return true;
            }
            return false;
        }

        // İleri bölgede top kaybına birlikte tepki. Yakın müdahale, normal blok
        // savunması ve geri çekilme için takım arkadaşının işaretini bekleme.
        private bool CanJoinCounter(PS p, double x, double y)
        {
            double cp = p.Own.D.CounterPress;
            if (cp < 0.6 || Gx(p.Team, x) <= 45) return true;
            double distance = Dist(p.X, p.Y, x, y);
            if (distance <= 5) return true;
            double elapsed = _tm - _turnoverAt;
            double remaining = 2 + 4 * cp - elapsed;
            if (remaining <= 0) return true;

            // Oyuncu pas yönünü ve arkadaşının çıkışını okur. Yarım saniyelik
            // adımın ortasına göre karar ver. Yeni kura veya oyuncu durumu gerekmez.
            double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)
                + p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Positioning)) / 80.0;
            double unfamiliar = CoordinationGap(p);
            double delay = 0.70 + 1.15 * (0.60 - read) - 0.21 * WorkDrive(p) + 0.65 * unfamiliar;
            // Zaten doğru yöne çıkan destekçi daha erken katılır. Top yaklaştıkça
            // işareti bekleme süresi kademeli olarak sıfıra iner.
            double approach = (p.VX * (x - p.X) + p.VY * (y - p.Y)) / distance;
            delay = (delay - 0.20 * Clamp(approach / 5, -1, 1)) * Clamp((distance - 5) / 6, 0, 1);
            if (elapsed + 0.5 * Dt < delay) return false;

            // Örtme hedefi topun yaklaşık 8 m çevresinde (7 m geri, 4 m yan).
            // Pas hattı seçimi gibi en fazla 2,5 sn öngör. Koşu yönü, ivme ve
            // kalan enerji ReachTime içinde hesaba girer.
            return ReachTime(p, x, y, 8) <= Math.Min(2.5, remaining);
        }

        private double SlowPassCue()
        {
            if (_b.State != BallState.Flight || _b.IsShot || _b.IsCross || _b.Lofted || _b.Chip || _b.Throw
                || _b.Receiver == null || _b.FT1 <= _tm || _b.FT1 <= _b.FT0) return 0;
            double length = Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1);
            if (length < 5) return 0;
            double speed = length / (_b.FT1 - _b.FT0);
            double normal = Clamp(12 + 0.14 * length, 10, 22) * BallK;
            return Clamp((0.98 - speed / normal) / 0.20, 0, 1) * Clamp((_b.FT1 - _tm) / Dt, 0, 1);
        }

        private double TouchCue(PS h) => h == null || h.Gk || h.ReceivedFrom < 0 || _tm - h.ReceivedAt >= 1
            ? 0 : h.HeavyTouch;

        private double PressTime(PS p, double x, double y) => ReachTime(p, x, y, 1.5);

        private static double PressCommitment(PS p)
        {
            double bias = PressPriority(p);
            if (bias <= 0) return bias;
            var d = p.Own.D;
            // Tek başına önden baskı yapan oyuncu ile arkasındaki blok arasındaki boşluk.
            double nearest = 22;
            if (p.Row <= 1)
                foreach (var q in p.Own.Pitch)
                    if (q != p && !q.Gk && q.Row <= 3 && Gx(p.Team, q.X) <= Gx(p.Team, p.X))
                        nearest = Math.Min(nearest, Dist(p, q));
            double help = p.Row <= 1 ? Clamp((22 - nearest) / 12, 0, 1) : 1;
            return bias * Clamp(0.24 + 0.55 * d.Press + 0.20 * d.CounterPress + 0.34 * help, 0.32, 1.2);
        }

        private static double PressPriority(PS p)
        {
            double bias = p.Role switch
            {
                PlayerRole.PressingForward => 0.86,
                PlayerRole.BallWinningMidfielder => 0.78,
                PlayerRole.Stopper => 0.46,
                PlayerRole.BoxToBox => 0.24,
                PlayerRole.Cover => -0.65,
                PlayerRole.Anchor => -0.45,
                PlayerRole.HalfBack => -0.36,
                PlayerRole.Poacher => -0.32,
                PlayerRole.DeepLyingPlaymaker => -0.25,
                _ => 0
            };
            return bias * RoleWeight(p);
        }
    }
}
