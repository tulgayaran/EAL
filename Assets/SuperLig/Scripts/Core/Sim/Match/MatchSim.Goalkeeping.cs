using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        private void PositionKeeper(PS p, TS t, PS holder, double bx, double by, bool inPoss, bool dead, bool kickOff)
        {
            double tx, ty;
            int ti = t.Index;
            var D = t.D;
            var pitch = t.Pitch;
            // yanal yer: topa doğru kayar ama KALEYİ BOŞALTMAZ — kale ortasından en çok MatchKeeperSideMax m (direklerin içinde): top kanattayken yakın direkte durur.
            // (Sınırsızken top taç çizgisindeyken kaleci direğin 7–8 m dışında bekliyor, ortaya gelen pasta / ortada kale boş kalıyordu.)
            double sideMax = _c.MatchKeeperSideMax;
            if (dead && _restart == Restart.Corner && ti != _restartTeam)
            {   // korner: topun geldiği (yakın) direkte bek bekliyorsa kaleci direğe yaslanmaz — kale ortasından en çok MatchCornerKeeperSide m açılır (direkteki adamla üst üste durmaz)
                bool nearPost = false; foreach (var q in pitch) if (q.SpPost && (Gy(ti, q.SpY) > 34) == (by > 34)) nearPost = true;
                if (nearPost) sideMax = Math.Min(sideMax, _c.MatchCornerKeeperSide);
            }
            // Eksantriklik risk tercihidir. Daha ileride beklemek arkadaki alanı büyütür.
            double flairRisk = (p.A.Fm(Attr.Eccentricity) - 10) / 10.0;
            double rushRead = (p.A.Fm(Attr.RushingOut) - 11) / 10.0;
            double react = 0.34 - 0.17 * rushRead + KeeperTimingDelay(p, true);
            // Çıkışta ilk adım, ters yöne frenleme ve yorgunluk da süreye dahil.
            double upfield = Math.Max(0, _c.MatchKeeperUpfield * (1 + 0.20 * flairRisk) + KeeperRange(p));
            tx = 1.5 + upfield * Clamp((bx - _c.MatchKeeperUpfieldFrom) / Math.Max(1.0, _c.MatchKeeperUpfieldSpan), 0, 1);
            ty = 34 + Clamp((by - 34) * 0.40, -sideMax, sideMax);
            if (!dead && bx > 55 && p != holder) OnSkillSample?.Invoke(p.P.Id, "Eccentricity", Gx(ti, p.X));
            if (!dead && _tm < p.DownUntil)
            {
                p.Sprint = p.Chase = p.GkRush = p.GkSweep = p.GkClaim = false;
                p.TX = p.X; p.TY = p.Y;
                return;
            }
            if (p == holder) { Target(p, ti, Gx(ti, p.TX), Gy(ti, p.TY), 0); p.Sprint = false; return; }
            // kale vuruşu: vurucu kaleci topun konduğu yere (0,8 m gerisine) gider — öbür kaleci kuralları kale vuruşunda onu kale çizgisinde tutuyor, vuruş her seferinde 5 sn'lik üst sınırı bekliyordu
            if (dead && _restart == Restart.GoalKick && ti == _restartTeam && p == _taker)
            {
                double kx = Gx(ti, _restartX) - 0.8, ky = Gy(ti, _restartY);
                Target(p, ti, kx, ky, 0); p.Sprint = Dist(Gx(ti, p.X), Gy(ti, p.Y), kx, ky) > 8; return;
            }
            bool closeDown = false;
            if (holder != null && holder.Team != ti && !inPoss && bx < 20 && Math.Abs(by - 34) < 16 && KeeperReady(p))
            {
                double depth = KeeperDepth(p, holder, bx, by);
                double lateral = (by - 34) * depth / Math.Max(0.2, bx);
                // Kale çizgisi dibinde şut hattı yakın direkten geçer.
                double post = Clamp((2 - bx) / 2, 0, 1);
                ty = 34 + Clamp(lateral + post * (by - 34 - lateral), -sideMax, sideMax);
                tx = depth;
                closeDown = bx < 14 && depth > Gx(ti, p.X) + 1.4;
            }
            // PASI GEÇ OKUMA (karar: arada kaleci yanda kalır): rakibin kale önüne (kendi kale çizgime 20 m, orta çizgiden 14 m içine) attığı pas / orta çıktığı anda kaleci yanal yerini MatchKeeperReadDelay sn
            // (aralık, pas başına kurayla; kurtarış bileşiği 18 olan kaleci ×0,76, 10 olan ×1,0) korur, sonra topu izler — hızlı ara pas ve kesme pasında kaleye dönemeden şut gelir (Shoot: kaleci yanda kalmış)
            if (_b.State == BallState.Flight && !_b.IsShot && _b.LastTeam != ti)
            {
                if (_b.FT0 != p.GkReadFT0)
                {
                    p.GkReadFT0 = _b.FT0; p.GkReadUntil = -1e9;
                    if (Gx(ti, _b.FX1) < 20 && Math.Abs(Gy(ti, _b.FY1) - 34) < 14) { p.GkReadUntil = _tm + Range(_c.MatchKeeperReadDelay, 0) * (1.3 - 0.6 * Eff(p, p.Comp[(int)Comp.GkStop]) / 20.0); p.GkHoldY = Gy(ti, p.TY); }
                }
                if (_tm < p.GkReadUntil) ty = p.GkHoldY;
            }
            double lx = _b.State == BallState.Flight ? Gx(ti, _b.FX1) : bx, ly = _b.State == BallState.Flight ? Gy(ti, _b.FY1) : by;   // uçuşta varış noktası
            // kaleci çıkışı (20 m içinde, şut değil): topa RAKİPTEN ÖNCE varacaksa çıkar — kalecinin varış süresi (uzaklık / 6,5 m/s + 0,3 sn karar payı) topun inişinden (kalan uçuş) ya da
            // en yakın rakibin / alıcının varışından (uzaklık / 7 m/s) kısaysa; top dibindeyse (3 m) her zaman. Eskiden varış 12 m içindeyse her pasa çıkıyordu: ceza sahasındaki rakibe giden
            // kesme pasına 8 m çıkıp şutu boş kaleye yiyor, "kaleci yokken top çizgiden geri dönüyor"du; çıkışı büsbütün kısmak da (alıcıdan 2 m yakın şartı) aşırtma ve ortalarda süpürücüyü kaldırıp golü artırıyordu
            double gdl = Dist(p.X, p.Y, Gx(ti, lx), Gy(ti, ly));
            var oppL = Nearest(1 - ti, Gx(ti, lx), Gy(ti, ly), 99);
            double oppTime = oppL == null ? 99 : ReachTime(oppL, Gx(ti, lx), Gy(ti, ly), 1.3);
            if (_b.State == BallState.Flight && _b.Receiver != null && _b.Receiver.Team != ti)
                oppTime = Math.Min(oppTime, ReachTime(_b.Receiver, Gx(ti, lx), Gy(ti, ly), 1.3));
            double tBall = _b.State == BallState.Flight ? Math.Max(0, _b.FT1 - _tm) : 0;
            // ARKADAŞI ÖNCE VARACAKSA ÇIKMAZ (karar: kaleci yanında savunmacısı varken topa boşuna çıkmaz): topun ineceği / durduğu yere en yakın saha oyuncusu arkadaşı (uzaklık / 7 m/sn) kaleciden
            // (uzaklık / 6,5 m/sn + 0,3 sn) önce varacaksa kaleci yerinde kalır — top o arkadaşınındır. Top dibine (3 m) düşüyorsa ya da pas kendisine geliyorsa alır.
            var mateL = NearestOutfield(ti, Gx(ti, lx), Gy(ti, ly), 99);
            double arrival = ReachTime(p, Gx(ti, lx), Gy(ti, ly), 1.6) + react;
            bool mateFirst = mateL != null && !(_b.State == BallState.Flight && _b.Receiver == p) &&
                ReachTime(mateL, Gx(ti, lx), Gy(ti, ly), 1.3) < arrival;
            double nearRange = 20 + _c.MatchLineSweep * (D.Line - 0.5) * 2 + 2 * rushRead + KeeperRange(p);
            bool incomingCross = _b.State == BallState.Flight && _b.IsCross && _b.Lofted && _b.LastTeam != ti;
            bool ready = KeeperReady(p);
            bool rush = ready && !incomingCross && !dead && _b.State != BallState.Held && lx < nearRange && !(_b.State == BallState.Flight && _b.IsShot)
                && (gdl < 3.0 || !mateFirst && arrival < Math.Max(tBall, oppTime));
            // Kaleci, yüksek ortayı savunmacıya bırakma ya da üstlenme kararını bir kez verir.
            if (!ready || !incomingCross || p.GkClaimEv != _b.FT0) p.GkClaim = false;
            if (ready && !dead && incomingCross && _c.MatchKeeperClaimDepth > 0)
            {
                if (!p.GkClaim && p.GkClaimEv != _b.FT0)
                {
                    p.GkClaimEv = _b.FT0;
                    double command = (p.A.Fm(Attr.CommandOfArea) - 11) / 10.0;
                    double reach = _c.MatchKeeperClaimDepth * (1 + 0.14 * command);
                    if (lx < reach && Math.Abs(ly - 34) < _c.MatchKeeperClaimWide && arrival - 0.10 * command < tBall)
                    {
                        double chance = Clamp(Range(_c.MatchKeeperClaimWill, 0) * (1 + 0.32 * command), 0, 1);
                        OnSkillSample?.Invoke(p.P.Id, "CommandOfArea", chance);
                        if (Rnd() < chance) { p.GkClaim = true; _r.KeeperClaims[ti]++; }
                    }
                }
                if (p.GkClaim) rush = true;
            }
            // YUVARLANAN TOPA ÇIKIŞ (karar; kurasız): yukarıdaki kıyas sahipsiz topun O ANKİ yerine göredir — topu arkadan kovalayan rakip o noktaya hep daha yakındır; kaleci kendisine doğru yuvarlanan
            // topa çıkmaz, rakip topa yetişip kaleciyi çizgide bulurdu. Yuvarlanan sahipsiz topta (1 m/sn+) kaleci topun YOLUNA bakar: kendisinin ve rakibin topa yol üstünde ilk yetişeceği an (KeeperMeetsRoll).
            // Buluşma yeri yakın menzildeyse ve kaleci rakipten önce ya da en çok MatchKeeperMeetSlack sn sonra varacaksa çıkar (çıkmışsa pay +0,4 sn: kararından dönmez); hedefi buluşma yeridir.
            // Arkadaşı topa hem ondan hem rakipten önce varacaksa çıkmaz. Aynı anda varırlarsa top ikili mücadeleyle paylaşılır (kaleci alır ya da rakip kaleciyi geçer). MatchKeeperMeetSlack < 0: kapalı.
            bool meet = false; double meetRX = 0, meetRY = 0;
            if (!rush && ready && !dead && !kickOff && _b.State == BallState.Loose && _c.MatchKeeperMeetSlack >= 0 && bx < nearRange + 20
                && KeeperMeetsRoll(p, ti, nearRange, react, _c.MatchKeeperMeetSlack + (p.GkRush ? 0.4 : 0), out meetRX, out meetRY)) { meet = true; rush = true; }
            if (rush && !p.GkRush) { _r.KeeperRushes[ti]++; if (_b.State == BallState.Flight && _b.IsCross) _r.KeeperRushCross[ti]++; }
            p.GkRush = rush;
            if (rush) { tx = meet ? meetRX : lx; ty = meet ? meetRY : ly; p.Sprint = true; } else p.Sprint = closeDown;
            // SÜPÜRÜCÜ ÇIKIŞI — UZUN TOP (karar: kaleci savunmanın arkasına atılan topa çıkar; kesin hesapla değil TAHMİNLE karar verir, bazen yanılır). Yakın menzilin (yukarıdaki çıkış) ötesinde,
            // kale çizgisine MatchKeeperSweepRange (+ hat payı) m ve orta eksene MatchKeeperSweepWide m içine inecek / orada yuvarlanan sahipsiz top ya da rakibin havadan / ara pası (şut ve orta değil):
            // top başına TEK karar. Kendi varışını (uzaklık / 6,5 m/sn + 0,3 sn) en yakın rakibin ve en yakın arkadaşının varışıyla kıyaslar; arkadaşı ondan önce varacaksa (top arkadaşının) çıkmaz. Rakibin varışını
            // ± MatchKeeperSweepError sn hatayla tahmin eder (kura; sezgisi — Anticipation + Decisions — iyi kalecide hata küçük): rakibi geç sanarsa boşa çıkar, erken sanarsa yerinde kalır.
            // Yetişeceğini düşünüyorsa MatchKeeperSweepWill olasılıkla çıkar ve KARARINDAN DÖNMEZ: top birinin ayağına geçene / oyun durana kadar topa koşar. Ceza sahası dışında topa ilk varırsa
            // ayağıyla uzaklaştırır (Gain → Clearance); rakip önce varırsa kale boştur.
            bool sweep = false;
            if (p.GkSweep && (!ready || dead || _b.State == BallState.Held || _b.State == BallState.Flight && (_b.IsShot || _b.LastTeam == ti))) p.GkSweep = false;
            if (ready && !dead && !kickOff && _b.State != BallState.Held && _c.MatchKeeperSweepRange > 0 && !(_b.State == BallState.Flight && (_b.IsShot || _b.IsCross || _b.LastTeam == ti)))
            {
                double nearR = nearRange, farR = _c.MatchKeeperSweepRange + _c.MatchLineSweep * (D.Line - 0.5) * 2 + 2 * flairRisk;
                double sx = lx, sy = ly;   // topun varacağı yer (kendi bakışım): uçuşta iniş noktası, sahipsiz topta yuvarlanıp varacağı yer
                if (_b.State == BallState.Loose)
                {
                    double bsp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY), pd = Dist(p.X, p.Y, _b.X, _b.Y);
                    double run = bsp < 0.1 ? 0 : RollOn ? LooseTravel(Math.Min(_c.MatchLooseLeadMax, pd / 6.5)) : Math.Min(bsp * bsp / (2.0 * _b.RollDecel * BallK * BallK), bsp * Math.Min(_c.MatchLooseLeadMax, pd / 6.5));
                    sx = Gx(ti, Clamp(_b.X + (bsp < 0.1 ? 0 : _b.VX / bsp * run), 0.3, L - 0.3)); sy = Gy(ti, Clamp(_b.Y + (bsp < 0.1 ? 0 : _b.VY / bsp * run), 0.3, W - 0.3));
                }
                double evId = _b.State == BallState.Flight ? _b.FT0 : -1 - _looseSince;
                if (!p.GkSweep && !rush && evId != p.GkSweepEv && sx >= nearR && sx < farR && Math.Abs(sy - 34) < _c.MatchKeeperSweepWide)
                {
                    p.GkSweepEv = evId;
                    double gX = Gx(ti, sx), gY = Gy(ti, sy), tMe = ReachTime(p, gX, gY, 1.3) + react;
                    var o1 = Nearest(1 - ti, gX, gY, 99); double tOpp = o1 == null ? 99 : ReachTime(o1, gX, gY, 1.3);
                    if (_b.State == BallState.Flight && _b.Receiver != null && _b.Receiver.Team != ti) tOpp = Math.Min(tOpp, ReachTime(_b.Receiver, gX, gY, 1.3));
                    var m1 = NearestOutfield(ti, gX, gY, 99); double tMate = m1 == null ? 99 : ReachTime(m1, gX, gY, 1.3);
                    double judge = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)) / 2.0;
                    double err = Range(_c.MatchKeeperSweepError, 0) * (1.4 - 0.8 * judge / 20.0)
                        * (1 - 0.18 * rushRead) * (1 - p.Prep.Keeper) * (Rnd() < 0.5 ? -1 : 1);
                    double will = SweepChance(p, tMe, tMate, Math.Max(tBall, tOpp), err,
                        Range(_c.MatchKeeperSweepWill, 0) * (1 + 0.18 * rushRead));
                    if (will > 0 && Rnd() < will) { p.GkSweep = true; _r.KeeperSweeps[ti]++; if (tMe >= Math.Max(tBall, tOpp)) _r.KeeperSweepWrong[ti]++; }
                }
                if (p.GkSweep) { if (sx > farR + 10) p.GkSweep = false; else { sweep = true; tx = sx; ty = sy; p.Sprint = true; } }
            }
            if (_b.State == BallState.Flight && _b.IsShot && _b.LastTeam != ti && _shot != null)
            {
                // Penaltıda önceden seçtiği tarafa, açık oyunda topu okuyabildiği andan itibaren uzanır.
                bool penalty = _shot.Type == ChanceType.Penalty;
                double readAfter = _c.MatchKeeperReactBase - _c.MatchKeeperReactReflex * p.A.Fm(Attr.Reflexes) / 20
                    + KeeperTimingDelay(p, false) + FocusDelay(p) * 0.35;
                double elapsed = _tm - _b.FT0;
                tx = Gx(ti, p.X); ty = Gy(ti, p.Y); p.Sprint = false;
                if (elapsed > (penalty ? 0 : readAfter))
                {
                    double goalY = penalty ? Gy(ti, _shot.DiveY) : Clamp(ly, GoalY0 - 1, GoalY1 + 1);
                    ty += (goalY - ty) * Clamp((elapsed - (penalty ? 0 : readAfter)) / Dt, 0, 1);
                    p.Sprint = true;
                }
            }
            if (ReadRollingBall(p, out double meetX, out double meetY))
            {
                tx = meetX; ty = meetY; p.Sprint = true; rush = true;
            }
            p.Chase = rush || sweep;
            if (!rush && !sweep && !dead && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > _c.MatchKeeperRecoverSprint) p.Sprint = true;   // yerinden uzakta kalan kaleci (boşa çıkış, geri dönüş) kalesine koşarak döner
            if (kickOff) { tx = p.KX; ty = p.KY; }
            Target(p, ti, tx, ty, 0);
        }

        private static void GoalDir(double x, double y, out double gx, out double gy)
        {
            gx = -x; gy = 34 - y; double l = Math.Sqrt(gx * gx + gy * gy); if (l < 0.5) { gx = -1; gy = 0; l = 1; }
            gx = gx / l - 1.0; gy /= l; l = Math.Sqrt(gx * gx + gy * gy); gx /= l; gy /= l;
        }

        // Kalecinin uyarıları yakındaki savunmacıların hatayı düzeltmesine yardım eder.
        private double KeeperDepth(PS keeper, PS carrier, double bx, double by)
        {
            // Kaleci ile top arasındaki savunmacı, şut hattını kapattığı ölçüde çıkış ihtiyacını azaltır.
            int ti = keeper.Team;
            double cover = 0;
            foreach (var mate in keeper.Own.Pitch)
            {
                if (mate.Gk || _tm < mate.BeatenUntil) continue;
                double mx = Gx(ti, mate.X);
                if (mx < 0 || mx >= bx) continue;
                double offset = Math.Abs(Gy(ti, mate.Y) - 34 - (by - 34) * mx / bx);
                cover = Math.Max(cover, Clamp((2.8 - offset) / 2.1, 0, 1));
            }
            double central = Clamp(1 - Math.Abs(by - 34) / (bx + 3), 0, 1);
            double towards = Clamp((ti == 0 ? -carrier.VX : carrier.VX) / 6, -1, 1);
            double timing = (0.6 * keeper.A.Fm(Attr.OneOnOnes) + 0.4 * keeper.A.Fm(Attr.RushingOut) - 11) / 10;
            double advance = (0.6 + 0.30 * bx) * central * (1 - 0.64 * cover)
                * (1 + 0.18 * timing + 0.17 * towards);
            double depth = Math.Min(6.5, 1.0 + advance);
            depth = 1.5 + (depth - 1.5) * Clamp((20 - bx) / 5, 0, 1);
            return Math.Min(depth, Math.Max(0.1, bx * 0.78));
        }

        // Kaleci ritmi şuta tepki ve topa çıkışta farklı sürelerle kendini gösterir.
        // Süre uzadıkça kurtarış erişiminin fiziksel sınırı değişmez.
        private static double KeeperTimingDelay(PS gk, bool leavingLine)
        {
            double gap = RhythmGap(gk);
            double read = (gk.A.Fm(Attr.Anticipation) + gk.A.Fm(leavingLine ? Attr.RushingOut : Attr.Reflexes)) / 40.0;
            return gap * (0.55 + 0.45 * gap) * (leavingLine ? 0.18 : 0.055) * (1.15 - 0.40 * read);
        }

        private bool KeeperReady(PS gk) => gk.OnPitch && _tm >= gk.DownUntil &&
            _tm >= gk.FlapUntil && _tm >= gk.BeatenUntil;

        private bool KeeperCross(int team) => _b.IsCross && _b.Lofted &&
            Gx(team, _b.FX1) < 16.5 && Math.Abs(_b.FY1 - 34) < 20.16;

        private bool CanClaim(PS gk)
        {
            if (!KeeperReady(gk) || Gx(gk.Team, _b.X) >= 16.5 || Math.Abs(_b.Y - 34) >= 20.16) return false;
            double reach = _c.MatchKeeperClaimReach;
            // Çıkmadığı bir ortada yalnızca hemen yanına inen topa uzanabilir.
            if (_b.IsCross && !(gk.GkClaim && gk.GkClaimEv == _b.FT0))
                reach = Math.Min(reach, 1.05 + 0.035 * gk.A.Fm(Attr.AerialReach));
            return Dist(gk.X, gk.Y, _b.X, _b.Y) < reach;
        }

        private double KeeperGuidance(PS p)
        {
            var gk = p.Own.Gk;
            if (p.Row < 3 || gk == null || gk == p || !KeeperReady(gk)) return 0;
            double local = Clamp((34 - Dist(gk, p)) / 18, 0, 1);
            double guidance = (gk.A.Fm(Attr.Communication) - 11) / 10.0;
            if (_b.State == BallState.Flight && _b.LastTeam != p.Team && KeeperCross(p.Team))
            {
                double near = Clamp((14 - Dist(p.X, p.Y, _b.FX1, _b.FY1)) / 10, 0, 1);
                guidance += 0.55 * near * (gk.A.Fm(Attr.CommandOfArea) - 11) / 10.0;
            }
            return local * guidance;
        }

        /// <summary>Yuvarlanan sahipsiz topla BULUŞMA: topun yolu 0,25 sn adımlarla (en çok 5 sn; yavaşlama RollDecel × BallK², durunca yerinde) izlenir. Kalecinin topa ilk yetişeceği an
        /// (ReachTime 1,6 m + tepki payı) bulunur; o ana kadar rakiplerin ve saha oyuncusu arkadaşlarının ilk yetişme anı da (ReachTime 1,3 m). Kaleci çıkar: buluşma yeri yakın menzildeyse,
        /// rakipten en çok slack sn sonra varıyorsa ve arkadaşı topa hem ondan hem rakipten önce varmıyorsa. Top oyun alanından çıkıyorsa iz orada biter. x, y: buluşma yeri (kalecinin bakışıyla).</summary>
        private bool KeeperMeetsRoll(PS gk, int ti, double nearRange, double react, double slack, out double x, out double y)
        {
            x = y = 0;
            double sp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY);
            if (sp < 1.0 || _b.Z > 1.3) return false;   // duran / havadaki top: olağan kıyas
            double ux = _b.VX / sp, uy = _b.VY / sp, dec = _b.RollDecel * BallK * BallK, stop = dec > 1e-6 ? sp / dec : 99;
            double tK = -1, tO = 99, tM = 99, kx = 0, ky = 0;
            var opp = _t[1 - ti].Pitch; var own = _t[ti].Pitch;
            bool rollOn = RollOn; double eR = Math.Min(_b.Extra, sp), rR = sp - eR, runR = 0;   // yuvarlanma kuralı (MatchBallRoll): yol aynı alt adımlarla izlenir
            for (int i = 1; i <= 20 && tK < 0; i++)
            {
                double tau = 0.25 * i, te = Math.Min(tau, stop), run = sp * te - 0.5 * dec * te * te;
                if (rollOn) { runR += RollAdvance(ref rR, ref eR, 0.25); run = runR; }
                double px = _b.X + ux * run, py = _b.Y + uy * run;
                if (px < 0 || px > L || py < 0 || py > W) break;
                if (tO > 98) foreach (var o in opp) if (ReachTime(o, px, py, 1.3) <= tau) { tO = tau; break; }
                if (tM > 98) foreach (var m in own) if (!m.Gk && ReachTime(m, px, py, 1.3) <= tau) { tM = tau; break; }
                if (ReachTime(gk, px, py, 1.6) + react <= tau) { tK = tau; kx = px; ky = py; }
            }
            if (tK < 0 || tK > tO + slack || tM <= tK && tM <= tO) return false;
            x = Gx(ti, kx); y = Gy(ti, ky);
            return x < nearRange;
        }

        // Sınırdaki yarışta risk alma eğilimi ile süre tahminindeki hatayı ayır.
        private static double SweepChance(PS gk, double me, double mate, double race, double error, double willingness)
        {
            double margin = race - me;
            if (mate < me || margin < -0.55) return 0;
            double risk = (gk.A.Fm(Attr.Eccentricity) - 10) / 10.0;
            double close = Clamp(1 - Math.Abs(margin) / 1.1, 0, 1);
            if (margin + error + 0.28 * risk * close <= 0) return 0;
            return Clamp(willingness * (1 + 0.25 * risk * close), 0, 1);
        }

        private void SweepRelease(PS keeper)
        {
            keeper.GkSweep = false;
            var opponents = _t[1 - keeper.Team];
            double time = 99;
            foreach (var rival in opponents.Pitch)
            {
                if (!rival.OnPitch || (rival.Gk && !KeeperReady(rival))) continue;
                double arrival = ReachTime(rival, _b.X, _b.Y, 1.5);
                time = Math.Min(time, Math.Max(arrival, rival.BeatenUntil - _tm));
            }
            double control = (keeper.A.Fm(Attr.FirstTouch) + keeper.A.Fm(Attr.Composure)
                + keeper.A.Fm(Attr.Decisions)) / 60.0;
            double release = 0.55 - 0.30 * control;
            if (time > release)
            {
                PS best = null;
                double score = 0;
                foreach (var m in keeper.Own.Pitch)
                {
                    if (m == keeper || m.Gk || !m.OnPitch || _tm < m.BeatenUntil) continue;
                    double d = Dist(keeper, m), depth = Gx(keeper.Team, m.X);
                    if (d < 4 || d > 24 || depth > L / 2 || depth < Gx(keeper.Team, keeper.X) - 2) continue;
                    double flight = d / GroundSpeed(keeper, d);
                    double lead = Math.Min(2.5, flight) * 0.6;
                    double x = m.X + lead * m.VX, y = m.Y + lead * m.VY;
                    if (x < 1 || x > L - 1 || y < 1 || y > W - 1) continue;
                    double lane = GroundLaneOpen(GroundLaneMinD(keeper, _b.X, _b.Y, x, y, opponents, m));
                    double room = OutletRoom(keeper, m, flight);
                    if (lane < 0.55 || room < 4) continue;
                    double value = lane + 0.10 * room - 0.025 * d;
                    if (value > score) { best = m; score = value; }
                }
                if (best != null)
                {
                    OnSweepDecision?.Invoke(keeper.Team, "pass", time);
                    Pass(keeper, best, false, false);
                    return;
                }
                double settle = 0.85 - 0.40 * control;
                if (time > release + settle + Dt)
                {
                    OnSweepDecision?.Invoke(keeper.Team, "settle", time);
                    keeper.NextDecision = _tm + settle;
                    return;
                }
            }
            OnSweepDecision?.Invoke(keeper.Team, "clear", time);
            _r.KeeperSweepClears[keeper.Team]++;
            Clearance(keeper);
        }

        private static double KeeperRange(PS p) =>
            (p.Role == PlayerRole.SweeperKeeper ? 3.0 + 1.2 * p.Intent :
             p.Role == PlayerRole.Goalkeeper ? -1.6 : 0) * RoleWeight(p);

        /// <summary>KALECİ HAVADAN TOPA ÇIKTI (kendi ceza sahasında, top MatchKeeperClaimReach m içinde). Başarı: lojistik(MatchKeeperClaimBias + MatchKeeperClaimSlope × (kaleci hava bileşiği − 12) −
        /// MatchKeeperClaimCrowd × topun 3 m içindeki rakip sayısı). Başarırsa MatchKeeperClaimCatch + MatchKeeperCatchSlope × (hava − 12) − MatchKeeperCatchCrowd × rakip olasılıkla TUTAR (top elinde),
        /// yoksa YUMRUKLAR (Punch: ikinci top). Başaramazsa ISKALAR: false döner — top öteki oyuncular arasında çözülür, kale MatchKeeperFlapTime sn boş sayılır (o sürede vurulan kafa boş kaleye).</summary>
        // Teması kazandıktan sonraki tercih. Yumruklama eğilimi kalecinin
        // erişimini artırmaz. Kalabalıkta iki elle tutma daha risklidir.
        private double CatchChoice(PS gk, int crowd)
        {
            double handling = Eff(gk, gk.A.Fm(Attr.Handling));
            double punch = (gk.A.Fm(Attr.Punching) - 11) / 10.0;
            return Clamp(_c.MatchKeeperClaimCatch + _c.MatchKeeperCatchSlope * (handling - 12)
                - _c.MatchKeeperCatchCrowd * crowd - (0.09 + 0.05 * Math.Min(2, crowd)) * punch, 0.05, 0.95);
        }

        private bool KeeperClaim(PS gk)
        {
            int at = _b.LastTeam; double s = Eff(gk, gk.Comp[(int)Comp.GkAerial]);
            int n = 0; foreach (var o in _t[at].Pitch) if (o != _b.Passer && !o.Gk && Dist(o.X, o.Y, _b.X, _b.Y) < 3.0) n++;
            double pOk = Clamp(MatchRatings.Logistic(_c.MatchKeeperClaimBias + _c.MatchKeeperClaimSlope * (s - 12) - _c.MatchKeeperClaimCrowd * n), 0.05, 0.99);
            if (Rnd() >= pOk) { gk.FlapUntil = _tm + _c.MatchKeeperFlapTime; _r.KeeperFlaps[gk.Team]++; gk.Rec.Points -= 0.05; return false; }
            bool catches = Rnd() < CatchChoice(gk, n);
            string who = Surname(gk.P.Name); bool tell = _chain != null && _chain.Highlight >= 1;
            _intercept = gk.P.Id; _t[gk.Team].Stats.Interceptions++; gk.Rec.DuelsWon++; gk.Rec.Points += 0.03;
            FlightEnd(3, -1, Dist(gk.X, gk.Y, _b.X, _b.Y));
            Emit(MatchEventType.Interception, at, lane: LaneOf(at, _b.Y), phase: PhaseOf(at, _b.X), player: _b.Passer?.P.Id ?? -1, other: gk.P.Id, success: false, text: tell ? (catches ? $"{who} comes out and claims it" : $"{who} punches clear") : "");
            if (catches) { _r.KeeperCatches[gk.Team]++; Gain(gk, true); }
            else { _r.KeeperPunches[gk.Team]++; Punch(gk); }
            return true;
        }

        /// <summary>Kaleci topu yumruklar: top havadan MatchKeeperPunch m öteye, sahaya doğru (0–60° yana; çoğunlukla topun geldiği kanada) uçar — adresi yoktur, indiği yerde ikinci top.</summary>
        private void Punch(PS gk)
        {
            ClearOffside();   // ortayı bilinçli yumruklayarak uzaklaştırma
            double dist = Range(_c.MatchKeeperPunch, 12), side = _b.Y < 34 ? -1 : 1; if (Rnd() < 0.35) side = -side;
            double fx = 0.5 + 0.5 * Rnd(), fy = Math.Sqrt(Math.Max(0, 1 - fx * fx)) * side;
            double tx = Gx(gk.Team, Gx(gk.Team, _b.X) + dist * fx), ty = Clamp(_b.Y + dist * fy, -3, W + 3);
            _b.State = BallState.Flight; _b.PassFlight = false; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.6 / BallK, dist / (13.0 * BallK));
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = false; _b.Receiver = null; _b.Passer = gk; _b.LastTeam = gk.Team; TouchBall(gk); _kick = true;
            if (_chain == null || _chain.Team != gk.Team) StartChain(gk.Team);
        }

        /// <summary>Kalede duran sahadan çıktı (kırmızı kart, sakatlık) ya da kale boş kaldı: yapay zekâ kulübü yedek kaleciyi bir saha oyuncusunun yerine sokar; insan takımında motor yedek kullanmaz —
        /// sahada (başka yerde oynayan) kaleci varsa o, yoksa en uzun saha oyuncusu kaleye geçer; menajer istediği oyuncuyu kaleye alabilir (ApplyMove / ApplySub). gone: sakatlanıp çıkan (Gaps) —
        /// boşluğu kaleye geçenin boşalttığı yerdir (Holes).</summary>
        private void ReplaceKeeper(TS t, PS gone = null)
        {
            var sub = t.In.Human || gone != null ? null : t.Bench.FirstOrDefault(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper);
            if (sub != null && CanSub(t))
            {
                var victim = t.Pitch.Where(x => !x.Gk).OrderBy(x => Eff(x, x.Comp[(int)Comp.Defend] + x.Comp[(int)Comp.Create])).First();
                string victimSlot = victim.Slot; Substitute(t, victim, sub, "GK"); AiHole(t, victimSlot); return;
            }
            var stand = t.Pitch.Where(x => !x.Gk).OrderByDescending(x => x.P.IsGoalkeeper ? 1 : 0).ThenByDescending(x => x.P.HeightCm + x.Comp[(int)Comp.Aerial]).FirstOrDefault();   // sahada oynayan kaleci önce
            if (stand != null)
            {
                string from = stand.Slot; if (gone != null && t.Gaps.Contains(gone)) t.Holes[gone.P.Id] = from;
                if (!t.In.Human && gone == null) t.StandSlot = from;
                PlaceInSlot(stand, Lineup.Slot("GK"));
                stand.HX = 5; stand.HY = 34;
                RefreshWide(t); ResetSupport(t);
                Emit(MatchEventType.Substitution, t.Index, player: stand.P.Id, text: $"{Surname(stand.P.Name)} goes in goal"); if (gone == null && t.StandSlot == null) AiHole(t, from);
            }
        }
    }
}
