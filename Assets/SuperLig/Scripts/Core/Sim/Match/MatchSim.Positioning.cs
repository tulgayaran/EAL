using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        private void Behave()
        {
            bool dead = _b.State == BallState.Dead;
            // ayıklama: rakip yarı sahasındaki top kaybından 5 sn sonra topun durumu (kaybedenin hesabına): 0 kaybeden geri aldı, 1 rakipte rakip yarı sahasında, 2 rakipte kaybedenin yarı sahasında, 3 duran top, 4 boş top
            if (Diag && _dbgSnapTeam >= 0 && !_dbgSnap && _tm - _dbgSnapAt >= 5.0)
            {
                _dbgSnap = true; int lt = _dbgSnapTeam;
                int k = dead ? 3 : _b.State == BallState.Loose ? 4 : _b.LastTeam == lt ? 0 : Gx(lt, _b.X) > 52.5 ? 1 : 2;
                DbgCp[lt, k]++;
            }
            if (dead && PenaltyPending) { PenaltyBehave(); return; }   // penaltı: herkes kendi yerine yürür (şekil, pres, koşu kuralları işlemez)
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti]; var opp = _t[1 - ti]; var D = t.D;
                foreach (var q0 in t.Pitch) { q0.PrevTX = q0.TX; q0.PrevTY = q0.TY; }   // kararlılık: adımın başındaki hedef (CommitTargets)
                bool inPoss = _b.LastTeam == ti;
                double bx = Gx(ti, _b.X), by = Gy(ti, _b.Y);
                // Savunma topun 1,5 sn sonraki yerine göre durur (öngörü): uçuştaki topun varış yönü, taşınan topun hız yönü — hat ve blok topla birlikte değil, toptan önce çekilir (hat gerideyken forvetler ceza sahasına girebilir)
                double bvx = _b.State == BallState.Flight && _b.FT1 > _b.FT0 ? (_b.FX1 - _b.FX0) / (_b.FT1 - _b.FT0) : _b.State == BallState.Held && _b.Holder != null ? _b.Holder.VX : _b.VX;
                double bxAhead = Math.Min(bx, Gx(ti, _b.X + bvx * 1.5));
                bool kickOff = dead && (_restart == Restart.KickOff || _kickOffWalk);
                bool celeb = dead && _scorer != null;
                // Gerçek ofsayt sınırı: kaleci dahil sondan ikinci rakip; top daha ilerideyse sınır toptur.
                double oppLine = OffsideLine(ti);
                var holder = _b.State == BallState.Held ? _b.Holder : null;
                var pitch = t.Pitch;   // önbellekli liste (Behave OnPitch değiştirmez); salt okunur
                var looseNear = _b.State == BallState.Loose ? NearestOutfield(ti, _b.X, _b.Y, 999) : null;   // en yakın SAHA oyuncusu (kaleci kendi kararıyla çıkar — en yakın kaleciyken takımdan kimse topa gitmiyor, top boşta bekliyordu)   // her takımın en yakını her uzaklıktan kovalar (kimse gitmeyince top 5 sn sonra birine ışınlanıyordu)
                var (press1, press2, press3, cpReady, broken) = SelectPressers(t, holder, bx, inPoss, dead);
                // Pas okuma (savunmada, yerden pas havadayken): pas çizgisinin kalan parçasına 7 m içinde olan en yakın iki savunmacı çizgiye koşar (kesmeye gider) — kesme görünür olur
                var antic = t.Antic; antic.Clear();
                if (!inPoss && !dead && _b.State == BallState.Flight && !_b.Lofted && !_b.Chip && !_b.Throw && !_b.IsShot)
                {
                    double ex1 = Gx(ti, _b.FX1), ey1 = Gy(ti, _b.FY1), sx0 = bx, sy0 = by, svx = ex1 - sx0, svy = ey1 - sy0, sl2 = svx * svx + svy * svy;
                    if (sl2 > 144)   /* 12 m'den uzun paslarda */
                    {   // pas çizgisine 7 m içinde, yetişebilecek (4 m/s, topun oraya varış süresi) en yakın iki savunmacı — uzaklığa göre kararlı sıralama
                        var cand = t.AnticCand; cand.Clear(); var ck = t.KeyBuf; ck.Clear();
                        foreach (var q in pitch)
                        {
                            if (q.Gk || q == press1 || _tm < q.BeatenUntil || _b.Rolled.Contains(q)) continue;
                            double qx = Gx(ti, q.X), qy = Gy(ti, q.Y); double tt = Clamp(((qx - sx0) * svx + (qy - sy0) * svy) / sl2, 0.05, 0.95); double cx = sx0 + svx * tt, cy = sy0 + svy * tt, d = Dist(qx, qy, cx, cy);
                            double available = Math.Max(0, _b.FT1 - _tm) * tt * (1 + ReadK) - PassReadDelay(q);
                            if (d < 7 && (_b.Receiver == null || Dist(q, _b.Receiver) > 3.5)
                                && CanMeetPass(q, Gx(ti, cx), Gy(ti, cy), available))
                            { cand.Add((q, cx, cy)); ck.Add(d); }
                        }
                        SortByKey(cand, ck);
                        for (int k = 0; k < cand.Count && k < 2; k++) antic[cand[k].q] = (cand[k].cx, cand[k].cy);
                    }
                    TrackDelivery(t, press1);
                }
                // Aşırtma havadayken: varış noktasına yetişebilecek (7 m/s, kalan uçuş + 0,8 sn) en yakın iki savunmacı oraya sprint atar — alıcıyla yarış; yetişen varışta dibinde olur (kontrol zor, müdahale). Uzun hava topunda değil: orada hava düellosu var, iki adamı her uzun topta koşturmak şekli bozuyordu (maçta 300 uzun top)
                // Acele pas da normal yörünge okumasına tabidir.
                if (!inPoss && !dead && _b.State == BallState.Flight && _b.Chip && _b.Receiver != null && !_b.IsCross && !_b.IsShot)
                {
                    double ex1 = Gx(ti, _b.FX1), ey1 = Gy(ti, _b.FY1), tRem = Math.Max(0, _b.FT1 - _tm);
                    var cand = t.AnticCand; cand.Clear(); var ck = t.KeyBuf; ck.Clear();
                    foreach (var q in pitch)
                    {
                        if (q.Gk || q == press1 || _tm < q.BeatenUntil || antic.ContainsKey(q)) continue;
                        double d = Dist(Gx(ti, q.X), Gy(ti, q.Y), ex1, ey1);
                        if (d < 7.0 * (tRem + 0.8) && d < 24) { cand.Add((q, ex1, ey1)); ck.Add(d); }
                    }
                    SortByKey(cand, ck);
                    for (int k = 0; k < cand.Count && k < 2; k++) antic[cand[k].q] = (ex1, ey1);
                }
                if (inPoss && holder != null && !dead)
                    foreach (var p in pitch)
                        if (p != holder && HasPassRun(p)) ReviewRun(holder, p, opp);
                // Bağlantı koptuğunda eski üçlüye koşmaya devam etme. Alıcı seçildiyse topu izler.
                // Top havadayken holder boş olsa da doğru alıcıya giden koşu sürer.
                bool delivering = t.ThirdRunner != null && _b.State == BallState.Flight && !_b.IsShot
                    && _b.Passer == t.ThirdLink && _b.Receiver == t.ThirdRunner;
                if (delivering) t.ThirdRunner.ReqUntil = Math.Max(t.ThirdRunner.ReqUntil, _b.FT1 + Dt);
                if (t.ThirdRunner != null && (dead || !inPoss || !delivering && holder != t.ThirdLink
                    || !t.ThirdRunner.OnPitch || _tm >= t.ThirdRunner.ReqUntil))
                {
                    t.ThirdRunner.ReqUntil = -1e9;
                    t.ThirdRunner = t.ThirdLink = null;
                }
                // Destek üçgeni: geride emniyet, ileride bağlantı, yanda çıkış. Diğerleri dizilişi tutar.
                if (inPoss && !dead && holder != null && holder.PendingThird != null)
                {
                    var first = holder.PendingThird;
                    if (_tm - holder.ReceivedAt > 2.5 || !first.OnPitch) holder.PendingThird = null;
                    else if (holder.NextDecision - _tm < 1.5)
                    {
                        holder.PendingThird = null;
                        ThirdMan(first, holder);
                    }
                }
                var units = UnitShape.Read(t, bx);
                var support = inPoss && holder != null ? SupportRoles(t, holder, pitch) : NoSupport;
                bool counterNow = inPoss && CounterActive(ti);   // geçiş sürüyor (kontra): koşucular sprintle
                double attackForward = inPoss && !dead && !counterNow && !_b.IsShot &&
                    (holder != null && !holder.Gk || _b.State == BallState.Flight)
                    ? AttackCommitment(t, opp, bx, holder) : D.Forward;
                var arriving = inPoss && !dead && holder != null && !holder.Gk && bx > 45
                    ? LateMidfielder(holder, opp, support, oppLine, attackForward, counterNow) : null;
                var supportTargets = t.SupportTargets; supportTargets.Clear();
                var runners = t.Runners;
                // İlk pas sırasında blok yeniden yerleşsin. Önceden verilmiş pas ve destek koşuları korunur.
                bool settleShape = inPoss && HoldShape(ti) && _tm - _turnoverAt < 3 && bx < 70;
                if (inPoss && !settleShape && holder != null && bx > (counterNow ? 15 : 28) && bx < 82 && !holder.Gk && (counterNow || Nearest(1 - ti, holder.X, holder.Y, 3.0) == null))   // geçişte koşucular daha geriden ve topu tutan baskıdayken de çıkar (kontra: ileri oyuncular hemen hatta)
                {   // kanat hücumcusu (kanat orta sahası, tek kanat adamı bek) da hattın arkasına koşar
                    var rc = t.RunCand; rc.Clear(); var rk = t.KeyBuf; rk.Clear();
                    // Koşu önceliği çizgiye uzaklığa, açık kanala ve oyuncunun harekete hazır olmasına bağlı.
                    double runLine = Math.Max(L / 2, Math.Max(oppLine, bx));
                    foreach (var p in pitch)
                    {
                        if (p == holder || p.Gk || HasPassRun(p) || support.ContainsKey(p)) continue;
                        // Koşu taahhüdünü bozma. Bağlantı kopmuşsa ilk fırsatta
                        // yeniden en öne göndermek yerine pas açısı bulmasına izin ver.
                        if (p == units.Striker && !counterNow && _tm >= p.RunnerUntil &&
                            WaitForSupport(p, in units, bx, holder)) continue;
                        if (p.Row > 1 && !p.WideAtt && !((p.Role == PlayerRole.BoxToBox || JoinsRuns(p)) && bx >= 48)) continue;   // ileri çıkma alışkanlığı olan orta saha da koşu adayı
                        if (p.Row >= 3 && p.Intent < 0) continue;
                        double gap = runLine - Gx(ti, p.X);
                        if (gap < -_c.MatchOffsideMaxMargin) continue;
                        double speed = ti == 0 ? p.VX : -p.VX;
                        double movement = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation) - 24) / 16.0;
                        double space = 6;
                        foreach (var defender in opp.Pitch)
                            if (!defender.Gk && Gx(ti, defender.X) > Gx(ti, p.X) - 2)
                                space = Math.Min(space, Dist(defender.X, defender.Y, Gx(ti, runLine), p.Y));
                        double priority = Math.Abs(gap) + Math.Abs(p.Y - _b.Y) * 0.12 + 8 * Tire(p)
                            - 2.4 * movement - 0.45 * space - 0.3 * speed - (runners.Contains(p) ? 2.0 : 0);
                        if (p.Job != 0)
                        {
                            // ROL GÜÇLENDİRME (karar, MatchRoleBoost): hat arkasına koşuda Advanced Forward ilk tercihtir ([7]); Attacking Midfielder ([5]) ve Complete Forward ([11]) da öne alınır.
                            var rb = _c.MatchRoleBoost;
                            double run = p.Role == PlayerRole.FalseNine || p.Role == PlayerRole.AdvancedPlaymaker ? -4 :
                                p.Role == PlayerRole.AdvancedForward ? rb[7] : p.Role == PlayerRole.ShadowStriker ? 2.8 :
                                p.Role == PlayerRole.AttackingMidfielder ? rb[5] : p.Role == PlayerRole.CompleteForward ? rb[11] : 0;
                            priority -= RoleWeight(p) * (run + p.Intent * 1.4);
                        }
                        priority -= RunHabit(p);   // savunma arkasına koşma / ileri çıkma alışkanlığı
                        rc.Add(p); rk.Add(priority);
                    }
                    // KOŞU TAAHHÜDÜ (GameConfig.MatchRunCommit sn): seçilen koşucu süresi dolana kadar koşucu kalır — sıralama her adım yeniden yapılır ama başlamış koşu yarıda kesilmez (aday olmaktan çıkan koşucu düşer)
                    for (int k = runners.Count - 1; k >= 0; k--) if (!(_tm < runners[k].RunnerUntil && rc.Contains(runners[k]))) runners.RemoveAt(k);
                    SortByKey(rc, rk);
                    int nRun = counterNow ? (D.Counter >= 0.6 ? 2 : D.Counter <= 0.3 ? 0 : 1) : (attackForward >= 0.5 ? 2 : 1);   // geçişte koşucu sayısı geçiş düğmesinden: Counter-attack (C ≥ 0,6) iki koşucu hatta, Hold shape (C ≤ 0,3) hiç (şekil korunur); yerleşik hücumda ileri düğmesinden
                    if (BreakOn(ti)) nRun = Math.Max(nRun, (int)_c.MatchBreakRunners);   // KONTRA: en az MatchBreakRunners koşucu hatta (şekli koruyan takım da — kontra başladıysa çıkılır)
                    if (D.Reception >= 0.75) nRun = Math.Min(3, nRun + 1);   // pas alımı: Pass into space bir koşucu daha (en çok 3) — "make runs into space"; Pass to feet koşucuya dokunmaz (ara pas payı düşer, koşucu da eksilince pozisyon üretimi çöküyordu)
                    if (counterNow && t.In.Tactic?.Style == TacticStyle.ParkTheBus &&
                        t.In.Tactic.Get(Instruction.CounterAttack) == 0 && D.Forward <= 0.45 && D.Reception < 0.75)
                        nRun = Math.Min(1, nRun);
                    for (int k = 0; k < rc.Count && runners.Count < nRun; k++)
                    {
                        bool freeLane = true;
                        foreach (var other in runners)
                            if (Math.Abs(other.Y - rc[k].Y) < RunSeparation(rc[k], other) &&
                            !(counterNow && CounterPlan(ti) && SplitChannel(rc[k], other) != 0)) { freeLane = false; break; }
                        if (freeLane && !runners.Contains(rc[k])) { runners.Add(rc[k]); rc[k].RunnerUntil = _tm + _c.MatchRunCommit; }
                    }
                }
                else
                {   // koşu başlatma koşulu yok (top sahibine baskı, bölge, pas havada): yeni koşu başlamaz, taahhüdü süren koşu devam eder
                    bool keep = inPoss && !dead && !settleShape && (holder != null ? !holder.Gk : _b.State == BallState.Flight && !_b.IsShot && _b.Receiver != null && _b.Receiver.Team == ti);   // arkadaşa giden pas havadayken de koşu sürer
                    for (int k = runners.Count - 1; k >= 0; k--) { var q = runners[k]; if (!(keep && _tm < q.RunnerUntil && q != holder && q != _b.Receiver && q.OnPitch && !HasPassRun(q) && !support.ContainsKey(q))) runners.RemoveAt(k); }
                }
                // Bir oyuncu savunmacıyı dışarı çekmeyi denerken diğeri merkeze girer.
                // Karar: top kanattayken (orta beklenirken) forvet kale önünden çıkmaz — çekme koşusu yalnız top ortadayken (MatchRotationWide kapalıyken; kanat kararı histerezisli: 15 m'de açılır, 13 m'de kapanır).
                { double offBall = Math.Abs(by - 34); if (offBall > 15) t.BoxWideH = true; else if (offBall < 13) t.BoxWideH = false; }
                var rotation = inPoss && !dead && bx > 68 && holder != null && !holder.Gk && (_c.MatchRotationWide || !t.BoxWideH)
                    ? BoxRotation(holder, opp, support, by, oppLine) : (pull: (PS)null, arrive: (PS)null);
                bool wideAttack = inPoss && !dead && holder != null && !holder.Gk && bx > 72 && Math.Abs(by - 34) > 14;
                var edge = wideAttack && rotation.arrive == null &&
                    (attackForward >= 0.5 || CanRecycle(holder, bx) && SpareDefender(holder, opp, bx))
                    ? CutbackSupport(holder, opp, support, bx, by, oppLine) : (player: (PS)null, x: 0.0, y: 0.0);
                bool canArrive = attackForward >= 0.5 && edge.player != null && bx >= 83 && holder.NextDecision <= _tm + 1.5;
                double arrivalLimit = Math.Max(bx, oppLine) - 0.8;
                var late = canArrive ? LateBoxRun(holder, opp, support, edge.player, arrivalLimit)
                    : (player: (PS)null, x: 0.0, y: 0.0);
                if (canArrive && late.player == null && arrivalLimit >= 89.5)
                {
                    var outlet = EdgeOutlet(holder, opp, support);
                    if (outlet.player != null)
                    {
                        late = LateBoxRun(holder, opp, support, outlet.player, arrivalLimit);
                        if (late.player != null) edge = outlet;
                    }
                }
                double bxAttAhead = Math.Max(bx, Gx(ti, _b.X + bvx * 1.2));   // hücumda blok topun 1,2 sn sonraki yerine göre çıkar (öngörü: ileri pas havadayken herkes yürümeye başlar, top varınca blok 10 m geride kalmaz)
                double wantedShift = kickOff || celeb ? 0 : inPoss ? Clamp((bxAttAhead - 36) * (0.62 + 0.25 * attackForward), -7, 46)   /* hücumda blok topu izler (0,62–0,87): top 75 m'deyken stoper ≈ 50, orta saha ≈ 65 m — daha sıkı izleme (0,75–0,95) atağı sürdürülebilir kılıp şut sayısını 27'den 38'e çıkarıyordu */   // hücumda blok en çok 7 m geri: top kendi ceza sahasında kazanılınca defans hattı 10 m'de kurulur (kale çizgisine / köşeye çökülmez), bekler önde açılır
                    : Clamp(Clamp(bxAhead - (22 - 8 * D.Press) + (D.Line - 0.5) * _c.MatchLineShift + _c.MatchReceptionSqueeze * (0.5 - opp.D.Reception) * 2 + _c.MatchLongShotSit * (opp.D.LongShot - 0.5) * 2 - (D.CounterPress < 0.5 && _tm - t.LostAt < 4.0 ? _c.MatchRegroupDrop * (0.5 - D.CounterPress) * 2 : 0), 9, 50 + (D.Line - 0.5) * _c.MatchLineCap + t.BlockVar) - 17, -24, 36);   // rakibin uzaktan şut talimatı: Encourage'a karşı blok 1 m yukarı (şutçuyu kapatır), Discourage'a karşı 1 m derin ("allows other team to sit deeper")   // rakibin pas alımına göre blok ±3 m (ayağa oynayana karşı sıkışır)   // savunma hattı talimatı: blok (Line − 0,5) × MatchLineShift m (19: ±7,6), üst sınırı (Line − 0,5) × MatchLineCap m (10: ±4) kayar   // savunma bloğu topla yükselir: savunma hattı topun 14–22 m gerisinde (Press yüksekse yakın), kale çizgisine 9 m'den çok yaklaşmaz — top 20 m'deyken altıpasa çökülmez, alan savunulur (önde kalan boş adam alınır); en ileri orta çizgi
                // DERİN SERBEST VURUŞTA BLOK GERİ ÇEKİLİR — karar (MatchDeepKickDrop): rakibin kendi sahasının derinliğinden kullanacağı serbest vuruşta (ofsayt vuruşu dâhil) vuruşu kullanmayan takım rakip
                // yarı sahaya yerleşmez, kendi sahasına doğru çekilir: vuruş, rakibin hücum ettiği kaleye [1] m'den uzaksa blok kayması [2] m içinde [3] m'ye iner (pres düğmesiyle ± [4] m; olağan tavan 33 m —
                // savunma hattı orta çizgide). Top oyuna girince blok olağan kuralla yeniden çıkar. [0] = 0: kapalı.
                var dkd = _c.MatchDeepKickDrop;
                if (dkd[0] > 0 && dead && !kickOff && !celeb && _restart == Restart.FreeKick && ti != _restartTeam)
                {
                    double kickFar = L - Gx(_restartTeam, _restartX);
                    if (kickFar > dkd[1])
                        wantedShift = Math.Min(wantedShift, 33 - (33 - dkd[3] - dkd[4] * (D.Press - 0.5) * 2) * Clamp((kickFar - dkd[1]) / Math.Max(1, dkd[2]), 0, 1));
                }
                double wantedSide = kickOff ? 0 : (by - 34) * (inPoss ? 0.15 : 0.45) + (inPoss && bx > 35 ? _c.MatchFocusLean * D.FocusSide : 0);   // hücum odağı bir kanattaysa (Left / Right wing) takım top orta / son üçlükteyken o yana MatchFocusLean m kayar   // savunmada blok topa doğru kayar (topun yanal sapmasının %45'i): kanattaki topa karşı yakın taraf kalabalık, uzak taraf daralır
                t.ShapeShift += Clamp((wantedShift - t.ShapeShift) * 0.5, -4, 4);   // blok merkezi adımda en fazla 4 m (8 m/sn) kayar: hızlı ileri toplarda savunma geri koşar, ışınlanmaz
                t.BallXS = kickOff || dead ? bx : t.BallXS + Clamp(((inPoss ? bxAttAhead : bx) - t.BallXS) * 0.5, -3.5, 3.5);   // hücumda öngörülü (topun 1,2 sn sonraki yeri): bek pas havadayken koşmaya başlar
                t.ShapeSide += Clamp((wantedSide - t.ShapeSide) * 0.35, -1, 1);
                var assignment = AssignMarkers(t, inPoss, dead, bx, holder, press1, press2, press3, cpReady);
                press2 = assignment.second;
                bool cpMark = assignment.counterMark;
                var marked = t.Marked;
                var markOf = t.Marks;
                // orta havadayken: adres dışındaki en yakın hücumcu da topun ineceği yere koşar (12 m içinde, yetişebilecekse) — ceza sahasındaki ikinci adam topa atlar, orta savunmacıya düellosuz kalmaz
                bool recovering = !inPoss && !dead && RecoveringBlock(t, holder, bx);
                var screen2 = cpMark ? ScreenOutlet(press2, holder, null) : BuildScreen(press1, press2, holder, bx);
                if (recovering && !cpMark && screen2.outlet == null)
                    screen2 = RecoveryScreen(press1, press2, holder);
                var screen3 = cpMark ? ScreenOutlet(press3, holder, screen2.outlet) : default;
                PS crossMate = null;
                if (inPoss && _b.State == BallState.Flight && _b.IsCross && _b.Receiver != null)
                {
                    double ex1 = _b.FX1, ey1 = _b.FY1, tRem = Math.Max(0, _b.FT1 - _tm), bd = 12;
                    foreach (var q in pitch) { if (q.Gk || q == _b.Receiver || q == _b.Passer) continue; double d = Dist(q.X, q.Y, ex1, ey1); if (d < bd && d < 7.0 * (tRem + 0.6)) { bd = d; crossMate = q; } }
                }
                // Baskıya çıkanları dışarıda bırak. Geri dörtlünün mevcut derinliğini aynı kareden oku.
                double backSum = 0;
                int backCount = 0;
                if (!inPoss && !dead)
                    foreach (var mate in pitch)
                    {
                        if (mate.Gk) continue;
                        if (mate.Row != 4 || mate == press1 || mate == press2 || mate == press3 || !InRecoveryLine(mate, bx, recovering)) continue;
                        backSum += Gx(ti, mate.X); backCount++;
                    }
                double organisation = !inPoss && !dead ? Organisation(t) : 0;
                // Topla yüzü kaleye dönük, baskı görmeyen pasör ile hatta hızlanan oyuncu birlikte tehlike yaratır.
                // Bütün savunmacılar aynı kareyi okur. Pas verildikten sonra tahmin yerine mevcut görevleri izlerler.
                double backDepth = backCount > 0 ? backSum / backCount : 0, depthThreat = 0;
                if (backCount >= 2 && holder != null && !holder.Gk && holder.Team != ti && backDepth > 19
                    && bx > backDepth + 5 && bx < backDepth + 37)
                {
                    double forward = ti == 0 ? -1 : 1;
                    double ready = Clamp(forward * holder.FaceX, 0, 1) * (1 - ClosingPressure(holder))
                        * Clamp(1 + forward * holder.VX / 3, 0, 1);
                    if (ready > 0)
                        foreach (var runner in opp.Pitch)
                        {
                            if (runner == holder || runner.Gk) continue;
                            double gap = Gx(ti, runner.X) - backDepth;
                            if (gap < -1 || gap > 10 || Math.Abs(runner.Y - holder.Y) > 32) continue;
                            double approaching = Clamp((forward * runner.VX - 1.5) / 3.5, 0, 1);
                            depthThreat = Math.Max(depthThreat, ready * approaching * Clamp((10 - gap) / 6, 0, 1));
                        }
                }
                // Extra cover behind the ball allows a lone wing-back to go earlier.
                // Use the current positions, including custom shapes and live reshuffles.
                double secondX = Math.Max(4, bx - 5), secondY = by + Clamp(34 - by, -4, 4);
                var secondCover = looseNear != null && bx < 36 && t.In.Tactic?.Style == TacticStyle.ParkTheBus
                    ? SecondCover(t, looseNear, secondX, secondY) : null;
                bool pivotCover = units.Screen;
                // Gerideyken kurulmuş bloğa karşı yalnız bir merkez orta saha
                // forvete yaklaşır. Diziliş, talimatlar ve savunma görevleri sabit.
                PS link = null;
                if (inPoss && !dead && holder != null && bx > 40 && bx < 78 && !counterNow &&
                    CounterPlan(ti) && ScoreMargin(ti) < 0 && !(t.In.Human && _c.MatchScoreReadHuman[2] <= 0)   // insan menajerin takımında yok (karar; MatchScoreReadHuman[2])
                    && BlockRestored(ti, bx))
                    foreach (var q in pitch)
                        if (q.Row == 2 && q.Col > 0 && q.Col < 4 && q != holder && q.Intent >= 0 &&
                            !support.ContainsKey(q) && !runners.Contains(q) &&
                            (link == null || Gx(ti, q.X) > Gx(ti, link.X))) link = q;
                bool settled = inPoss && !dead && !_b.IsShot && !counterNow && !settleShape &&
                    (_b.State == BallState.Held || _b.State == BallState.Flight) && t.BallXS > 52;
                var drop = inPoss && !dead && !counterNow && !_b.IsShot && t.BallXS >= 30
                    ? DroppingPivot(t, holder, _b.Receiver) : null;
                double security = settled ? SecurityLine(t, opp, t.BallXS) : 0;
                double stepUp = backCount >= 3 ? LineStep(t, holder, backDepth, depthThreat) : 0;
                var attack = new AttackShape
                {
                    BallX = bx, BallY = by, OffsideLine = oppLine, Shift = kickOff || celeb ? 0 : t.ShapeShift,
                    Forward = attackForward, Wide = wideAttack, Counter = counterNow, Settled = settled, Support = support,
                    Arriving = arriving, CrossMate = crossMate, Rotation = rotation, Edge = edge, Late = late,
                    Far = wideAttack && rotation.arrive == null
                        ? FarPost(holder, opp, settled, bx, by, Math.Max(bx, oppLine) - 0.8, support)
                        : default
                };
                var cover = inPoss && !dead && !counterNow && !settleShape && !_b.IsShot &&
                    (_b.State == BallState.Held || _b.State == BallState.Flight)
                    ? MidfieldCover(t, in units, in attack, holder, security) : default;
                double onside = recovering && holder != null ? Math.Min(L / 2, Math.Min(bx, L - OffsideLine(1 - ti))) : 0;
                var defence = new DefenceShape
                {
                    BallX = bx, BallY = by, Ahead = bxAhead, BackSum = backSum, Backs = backCount, Step = stepUp,
                    First = press1, Second = press2, Third = press3, CounterReady = cpReady, CounterMark = cpMark,
                    SecondScreen = screen2, ThirdScreen = screen3, Recovering = recovering
                };
                var recovery = recovering ? RecoveryCover(t, holder, in defence) : default;
                if (inPoss && !dead) AssignBoxSpots(t, holder, attack.BallY, attack.Wide);
                foreach (var p in pitch)
                {
                    double tx, ty; p.Pressing = false;
                    if (p.Gk)
                    {
                        PositionKeeper(p, t, holder, bx, by, inPoss, dead, kickOff);
                        continue;
                    }
                    // takım şekli: blok topla birlikte kayar — hücumda top takımın ortasında kalır (forvetler 15–25 m önde, defans 25–35 m geride), savunmada daha derin ve dar
                    double shift = kickOff || celeb ? 0 : t.ShapeShift;
                    double lat = kickOff ? 0 : t.ShapeSide * (p.Row == 2 ? 1.25 : p.Row == 1 ? 0.9 : 1.0);   // yanal kayma satıra göre: orta saha topa daha çok kayar, ileri oyuncular daha az (blok eğilir; herkes aynı çizgide kaymaz)
                    // Hücum şeklinin eni genişlik düğmesiyle (WidthK): MatchWidthShape[0] + [1] × W (0,55 + 1,05 W: Very narrow ×0,77 … Very wide ×1,27; Wing Play ×1,39), hücum odağıyla × (1 + MatchFocusSpread × FocusWide).
                    // Savunmada blok dar (34–48 m, prese göre) ama RAKİBİN hücum genişliği bloğu çeker: ×(1 + 0,25 × (rakip W − 0,5)) — geniş hücum savunmayı açar (Very wide +5 %, Wing Play +8 %), dar hücum bloğu sıkıştırır (−7 %)
                    double wide = inPoss ? WidthK(D) : (0.50 + 0.20 * D.Press) * (1 + 0.25 * (_t[1 - ti].D.Width - 0.5));
                    double positioning = (p.A.Fm(Attr.Positioning) - 1) / 19.0;
                    double shapeError = inPoss || dead ? 1 : (1.45 - 0.85 * positioning - 0.12 * organisation - 0.10 * KeeperGuidance(p)) * (1 - p.Prep.Shape) * OrganisationError(p);
                    double phaseK = inPoss ? 1.0 : 0.5 * shapeError;
                    tx = p.HX + shift + p.PhaseDX * phaseK;
                    ty = Clamp(34 + (p.HY - 34) * wide + lat + p.PhaseDY * phaseK, 4, W - 4);
                    if (inPoss && !dead && !_b.IsShot)
                        tx += _c.MatchFocusForward * FocusAdvance(p, attackForward);
                    if (kickOff) { tx = p.KX; ty = p.KY; }
                    p.Sprint = false; p.Arrive = false;
                    if (!inPoss || dead) p.RunUntil = p.ReqUntil = p.ShakeUntil = -1e9;
                    bool holdPos = false, boxRun = false, passRun = false, supporting = false;
                    double runLimit = Math.Max(L / 2, Math.Max(oppLine, bx)) - 0.8;
                    bool rotating = p == rotation.pull || p == rotation.arrive;
                    bool boxTarget = rotating || p == edge.player || p == late.player;
                    // Koşunun son hedefi AttackPosition içinde belli olur. Önceki
                    // hedef yalnızca yeni bir pas veya koşu görevi yoksa korunur.
                    bool plannedBox = boxTarget;
                    bool depthRun = !rotating && inPoss && !dead && holder != null && !holder.Gk && runners.Contains(p);
                    bool carryRun = !depthRun && inPoss && !dead && holder == null && p != _b.Receiver && runners.Contains(p);   // KOŞU TAAHHÜDÜ: pas havadayken koşucu son hedefine koşmayı sürdürür
                    if (depthRun)
                    {
                        // Pas hazırlığında fren mesafesini hesaba kat. Zamanlama hatası aynı hücum boyunca sabit.
                        double timing = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
                        double risk = 1 + _c.MatchLineOffside * (opp.D.Line - 0.5) * 2;
                        double early = Clamp(p.RunErr * risk * (_c.MatchOffsideEarly / 7.0), 0, 3);
                        double lineX = Gx(ti, runLimit);
                        double wait = FeedDelay(holder, lineX, p.Y);
                        double release = Clamp(1.35 - wait - p.RunDelay, 0, 1);
                        double speed = Math.Max(0, ti == 0 ? p.VX : -p.VX);
                        double approach = Clamp(speed / 6.0, 0, 1);
                        // Hızlı gelen koşucu, pas gecikecekse çizgiye varmadan yavaşlar.
                        // Fren payı tek başına koşucuyu geriye döndürmez.
                        double brake = speed * speed / (3.2 * RunAcceleration(p, Tire(p)));
                        double roomToLine = Math.Max(0, runLimit - Gx(ti, p.X));
                        double buffer = Math.Min(roomToLine, Math.Min(2.2, brake) * timing * (1 - release));
                        runLimit += early + release * (3.0 - 2.1 * timing + approach * 1.2) - buffer;
                    }
                    if (!inPoss && !dead)
                    {
                        holdPos = DefendPosition(p, t, holder, in defence, positioning, shapeError, ref tx, ref ty);
                    }
                    else if (inPoss && !dead)
                    {
                        (boxRun, passRun, supporting, boxTarget) = AttackPosition(
                            p, t, holder, in attack, runLimit, depthRun, rotating, boxTarget, ref tx, ref ty);
                    }
                    bool deliveryRun = !plannedBox && boxTarget && p.Row == 1 && tx >= 84 &&
                        !HasPassRun(p) && !supporting && !p.Gk && holder != null;
                    if (plannedBox && !p.BoxOn || deliveryRun) p.BoxUntil = _tm + _c.MatchRunCommit;
                    bool carryBox = !boxTarget && !passRun && !depthRun && p.BoxOn && _tm < p.BoxUntil &&
                        inPoss && !dead && p != holder && p != _b.Receiver && p != crossMate &&
                        (holder != null ? !supporting && !holder.Gk :
                         _b.State == BallState.Flight && !_b.IsShot && _b.Receiver != null && _b.Receiver.Team == ti);
                    p.BoxOn = plannedBox || deliveryRun || carryBox;
                    if (celeb)
                    {
                        if (p.Team == _scorer.Team)
                        {
                            // kutlama türleri (golde seed'den seçilir): 0 köşe bayrağı · 1 tribün önü (çizgi) · 2 kale önü · 3 diz kayma, halka · 4 yedek kulübesi
                            bool near = Gy(ti, _b.Y) > 34;   // golün atıldığı taraf (takım bakışı)
                            double cx, cy;
                            switch (_celebKind)
                            {
                                case 0: cx = 100; cy = near ? 64 : 4; break;
                                case 1: cx = 86; cy = near ? 66 : 2; break;
                                case 2: cx = 99; cy = near ? 46 : 22; break;
                                case 3: cx = 84; cy = 34; break;
                                default: cx = 54; cy = 1.5; break;
                            }
                            if (p == _scorer) { tx = cx; ty = cy; p.Sprint = true; }
                            else if (!p.Gk)
                            {
                                // takım golü atanın çevresinde toplanır: halka (3–5 m), herkes kendi açısında
                                double sx = Gx(ti, _scorer.X), sy = Gy(ti, _scorer.Y);
                                double ang = p.Idx * 1.91 + _celebKind, r = 3.0 + (p.Idx % 3) * 1.0;
                                tx = sx + DMath.Cos(ang) * r; ty = sy + DMath.Sin(ang) * r; p.Sprint = true;
                            }
                        }
                    }
                    if (_b.State == BallState.Loose && p == looseNear)
                    {
                        // topun bulunduğu yere değil, varacağı yere koşar: topun hızı × (uzaklık / 7 m/s, en çok MatchLooseLeadMax sn), durma yolunu (v² / 2a; a = topun yuvarlanma yavaşlaması) aşmaz — aynı hızla arkasından koşan bir türlü alamıyordu
                        double bsp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY), pd = Dist(p.X, p.Y, _b.X, _b.Y);
                        double run = bsp < 0.1 ? 0 : RollOn ? LooseTravel(Math.Min(_c.MatchLooseLeadMax, pd / 7.0)) : Math.Min(bsp * bsp / (2.0 * _b.RollDecel * BallK * BallK), bsp * Math.Min(_c.MatchLooseLeadMax, pd / 7.0));
                        tx = Gx(ti, Clamp(_b.X + (bsp < 0.1 ? 0 : _b.VX / bsp * run), 0.3, L - 0.3)); ty = Gy(ti, Clamp(_b.Y + (bsp < 0.1 ? 0 : _b.VY / bsp * run), 0.3, W - 0.3)); p.Sprint = true;
                    }
                    if (dead && _restart == Restart.GoalKick && ti == _restartTeam && p.Row <= 1 && !p.Gk) { tx = Math.Max(tx, Math.Min(oppLine - 1, 50)); }   // kale vuruşunda ileri oyuncular orta sahada bekler: degaj adresi
                    if (dead && _restart == Restart.ThrowIn && !p.Gk && p != _taker)
                    {
                        // taç: iki arkadaş topa gelir (ileride 8 m / 4 m içeride, geride 6 m / 5 m içeride — atış adresi), rakipte onlara en yakın ikisi 1,5 m kale tarafında durur (adam alma ölü topta çalışmaz)
                        double rxT = Gx(ti, _restartX), ryT = Gy(ti, _restartY), inw = ryT < 34 ? 1 : -1;
                        int mi = _throwMates.IndexOf(p);
                        if (ti == _restartTeam && mi >= 0) { tx = Clamp(rxT + (mi == 0 ? 8 : -6), 2, L - 2); ty = Clamp(ryT + inw * (mi == 0 ? 4 : 5), 1.5, W - 1.5); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6; }
                        else if (ti != _restartTeam && _throwMates.Count > 0)
                        {
                            PS mate = null; double md = 99; foreach (var m in _throwMates) { double dm = Dist(p.X, p.Y, m.X, m.Y); if (dm < md && NearestMarker(m) == p) { md = dm; mate = m; } }
                            if (mate != null) { tx = Gx(ti, mate.X) - 1.5; ty = Gy(ti, mate.Y); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6; }
                        }
                    }
                    if (dead && p == _taker && !kickOff)
                    {
                        tx = Gx(ti, _restartX) - 0.8; ty = Gy(ti, _restartY);
                        if (_restart == Restart.ThrowIn) { tx = Gx(ti, _restartX); ty = Gy(ti, _restartY < 34 ? -0.9 : W + 0.9); }   // taç atıcısı çizginin dışına yürür
                        // serbest vuruş / penaltı: vurucu topun 4 m gerisinde bekler (kaleye göre), son 0,9 sn'de topa koşar — vuruş hamlesi görünür
                        if ((_restart == Restart.FreeKick || _restart == Restart.Penalty) && _tm < _restartAt - 0.9)
                        {
                            double gxT = Gx(ti, _restartX), gyT = Gy(ti, _restartY), ux = L - gxT, uy = 34 - gyT, ul = Math.Sqrt(ux * ux + uy * uy); if (ul < 0.1) { ux = 1; uy = 0; ul = 1; }
                            tx = gxT - ux / ul * 4.0; ty = gyT - uy / ul * 4.0;
                        }
                        else if (_restart == Restart.FreeKick || _restart == Restart.Penalty) p.Sprint = true;
                        else p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 8;   // korner / taç / kale vuruşu: uzaktaki vurucu koşarak gelir (8 m içinde yürür)
                    }
                    else if (dead && _restart == Restart.FreeKick && ti != _restartTeam && _wall.Contains(p))
                    {
                        int wi = _wall.IndexOf(p); double off = (wi - (_wall.Count - 1) / 2.0) * WallGap;   // omuz omuza
                        tx = Gx(ti, _wallX + _wallPX * off); ty = Gy(ti, _wallY + _wallPY * off); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4;
                    }
                    else if (dead && (_restart == Restart.Corner || (_restart == Restart.FreeKick && L - Gx(_restartTeam, _restartX) < 42)))
                    {
                        // korner / son üçlük serbest vuruşu: hücumun ileri oyuncuları ceza sahasına, savunmanın gerideki oyuncuları önlerine
                        bool att = ti == _restartTeam;
                        double fkDist = _restart == Restart.FreeKick ? L - Gx(_restartTeam, _restartX) : 0;
                        bool cbUp = att && p.Row == 4 && p.Col >= 1 && p.Col <= 3 && fkDist < 30 && CornerCb(t, p);   // kornerde (ve yakın serbest vuruşta) iki stoper ceza sahasına çıkar (kafa topu: defans golleri buradan) — üçüncüsü / bekler geride kalır
                        if (att && (p.Row <= 2 || cbUp) && p != _taker)
                        {
                            int k = p.Col;
                            if (fkDist >= 30) { tx = Math.Min(oppLine - 1.0, 88) - 1.5 * ((k + p.Row) % 3); ty = 34 + 3.5 * (((k * 3 + p.Row * 2) % 5) - 2); }   // 30–42 m serbest vuruş: ileri oyuncular ceza sahası önünde hat hizasında sık bir küme (orta gelince içeri koşarlar)
                            else if (AttSetPieceSpot(t, p, fkDist, out double spx, out double spy)) { tx = spx; ty = spy; if (cbUp) p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 8; }   // korner / yakın serbest vuruş: ceza sahasının içine dağılım; stoperler penaltı noktası ile altıpas arasında
                        }
                        else if (att && p.SpBack) { tx = p.SpX; ty = p.SpY; p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 8; }   // korner: geride kalan bek ceza sahası köşesinin gerisinde (SetPieceMarks)
                        else if (att && _restart == Restart.FreeKick && FreeKickRestSpot(t, p, fkDist, oppLine, out double rsx, out double rsy)) { tx = rsx; ty = rsy; p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 8; }   // serbest vuruş: bekler kısa pas seçeneği / öbür kanat, ön libero ceza yayının gerisinde
                        else if (!att && !p.Gk && (p.SpMark != null || p.SpZone >= 0 || p.SpPost))
                        {   // duran top savunması (SetPieceMarks): adam tutan, tuttuğu rakibin yerine göre durur — ceza sahasındaki rakibi kale tarafından, dışındakini topla arasından; artan savunmacı ceza yayının önünde
                            if (p.SpPost) { tx = Gx(ti, p.SpX); ty = Gy(ti, p.SpY); }   // korner: bek direkte bekler (sol bek sol direk, sağ bek sağ direk)
                            else if (p.SpMark != null)
                            {
                                double spAx = Gx(ti, p.SpFixed ? p.SpX : p.SpMark.X), spAy = Gy(ti, p.SpFixed ? p.SpY : p.SpMark.Y);   // kendi bakışım: kalem x = 0
                                double spGx = -spAx, spGy = 34 - spAy, spGl = Math.Max(0.1, Math.Sqrt(spGx * spGx + spGy * spGy));
                                if (spAx < 16.5 && Math.Abs(spAy - 34) < 20.16)
                                {
                                    double markGap = _c.MatchSetPieceMarkGap * (1 - p.Prep.Delivery);
                                    tx = spAx + spGx / spGl * markGap; ty = spAy + spGy / spGl * markGap;
                                }
                                else
                                {
                                    double spBx = Gx(ti, _restartX) - spAx, spBy = Gy(ti, _restartY) - spAy, spBl = Math.Max(0.1, Math.Sqrt(spBx * spBx + spBy * spBy));
                                    double spMx = 0.6 * spBx / spBl + 0.4 * spGx / spGl, spMy = 0.6 * spBy / spBl + 0.4 * spGy / spGl, spMl = Math.Max(0.1, Math.Sqrt(spMx * spMx + spMy * spMy));
                                    tx = spAx + spMx / spMl * _c.MatchSetPieceCoverDist; ty = spAy + spMy / spMl * _c.MatchSetPieceCoverDist;
                                }
                            }
                            else { int spZ = p.SpZone; tx = 19 + 2.0 * (spZ / 3); ty = 34 + (spZ % 3 == 0 ? 0 : spZ % 3 == 1 ? -7 : 7); }
                            // Kısa korneri savunan oyuncu top oyuna girmeden köşeye
                        // sokulmaz. Alıcıya dönük, kale tarafında bir hedef seç.
                        if (_restart == Restart.Corner && p.SpMark != null && p.SpMark == _nearCorner)
                        {
                            // Karar: kısa korneri savunan adamın dibinde beklemez — onunla kale arasında, MatchCornerShortGap m geride durur (kale ortası doğrultusunda); topa 9,5 m'den yakın olmaz.
                            double sax = Gx(ti, p.SpFixed ? p.SpX : p.SpMark.X), say = Gy(ti, p.SpFixed ? p.SpY : p.SpMark.Y), sgx = -sax, sgy = 34 - say, sgl = Math.Max(0.1, Math.Sqrt(sgx * sgx + sgy * sgy));
                            tx = sax + sgx / sgl * _c.MatchCornerShortGap; ty = say + sgy / sgl * _c.MatchCornerShortGap;
                            double cx = Gx(ti, _restartX), cy = Gy(ti, _restartY);
                            double dx = Math.Max(6, tx) - cx;
                            double space = Math.Sqrt(Math.Max(0, 9.5 * 9.5 - dx * dx));
                            ty = cy < 34 ? Math.Max(ty, cy + space) : Math.Min(ty, cy - space);
                        }
                        tx = Clamp(tx, p.SpPost ? 0.3 : 1.0, L - 1.0); ty = Clamp(ty, 1.5, W - 1.5);
                            p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > (p.SpPost ? 3 : 6);   // direğe giden bek son metrelere kadar koşar (vuruş onu bekler)
                        }
                        else if (!att && p.Row >= 2 && fkDist >= 30) { int k = p.Col; tx = fkDist >= 30 ? 15 - 1.2 * ((k + p.Row) % 3) : 7 + 4 * DMath.Sin(k * 1.3 + p.Row); ty = fkDist >= 30 ? 34 + 3.5 * (((k * 3 + p.Row * 3) % 5) - 2) : 24 + 20 * ((k + p.Row * 3) % 5) / 4.0; }   // savunma: uzak serbest vuruşta ceza sahası çizgisinde hat, yakında ceza sahası içi
                        else if (!att && !p.Gk && _restart == Restart.FreeKick && fkDist >= 30 && p.Row <= 1 && !p.SpUp && _c.MatchFreeKickScreen > 0)
                        {
                            // İKİNCİ HAT (karar; 30–42 m serbest vuruş): ileride yalnız forvet kalır (SpUp — SetPieceMarks). Kalan ileri oyuncular (kanatlar, on numara, ikinci forvet) takım şeklinde topun
                            // ilerisinde beklemez: ceza sahası çizgisindeki hattın MatchFreeKickScreen m önünde, kendi koridorlarında ikinci hattı kurar (topun en az 10 m kale tarafında; barajın içine girmez).
                            double sbx = Gx(ti, _restartX), sby = Gy(ti, _restartY);
                            tx = Math.Min(15 + _c.MatchFreeKickScreen, sbx - 10);
                            ty = Clamp(34 + (p.HY - 34) * 0.55 + (sby - 34) * 0.25, 4, W - 4);
                            if (_wall.Count > 0)
                            {
                                double wx = Gx(ti, _wallX), wy = Gy(ti, _wallY), clear = (_wall.Count - 1) / 2.0 * WallGap + 2.0;
                                if (Math.Abs(tx - wx) < 3 && Math.Abs(ty - wy) < clear) ty = Clamp(wy + (ty >= wy ? clear : -clear), 4, W - 4);
                            }
                            p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 8;
                        }
                    }
                    bool chasing = p == looseNear || p == press1 || p == press2 || p == press3 || p == _b.Receiver || p == crossMate || (dead && p == _taker) || antic.ContainsKey(p);
                    p.Chase = chasing;
                    bool actor = chasing || p == holder || celeb || kickOff || (dead && _restart == Restart.FreeKick && _wall.Contains(p)) || (dead && (_restart == Restart.Corner || _restart == Restart.FreeKick) && ti != _restartTeam && (p.SpMark != null || p.SpZone >= 0 || p.SpPost));   // baraj üyesi, duran topta adam tutan ve direkteki bek tam yerinde durur (gürültü yok)
                    bool timedRun = !actor && inPoss && !dead && (boxTarget || carryBox || passRun || depthRun || carryRun || (!boxRun && _tm < p.ShakeUntil));
                    if (supporting && holder != null && !actor && !timedRun && !boxRun && p != _b.Receiver
                        && p != crossMate && support.ContainsKey(p) && p.FbRule == 0 && Dist(p, holder) > 5)
                    {
                        // Saklanan destek noktası aynı kalsın. Yeni bağlantıyı okurken koşu yönünü koru.
                        double wait = LinkDelay(p, holder) - CueAge(holder);
                        if (wait > 0)
                        {
                            tx = Math.Min(runLimit, Gx(ti, p.X + p.VX * Math.Min(wait, 0.3)));
                            ty = Gy(ti, p.Y + p.VY * Math.Min(wait, 0.3));
                            p.Sprint = false;
                        }
                    }
                    // Bek koşuya bağlanır: hücumda bekin hedefini belirleyen kural (itiş / bindirme / içeriden koşu / kanat gerisi / kanat dışı) değişince yeni hedef ancak önceki hedefe 2 m yaklaşmışsa ya da 2 sn geçmişse alınır;
                    // yoksa eski hedefte kalır (ofsayt çizgisinin gerisinde). Kurallar her adımda yeniden değerlendirilince bek iki hedef arasında sekiyor, %42 sprintle hedefinden 10 m uzakta kalıyordu — gerçek bek koşusuna karar verir, bitirir
                    if (inPoss && !actor && !timedRun && !supporting && p.Row >= 3 && (p.Col == 0 || p.Col == 4) && p.FbRule != 0 && p.FbRulePrev != 0 && p.FbRule != p.FbRulePrev && !support.ContainsKey(p))
                    {
                        if (_tm < p.FbCommit && Dist(Gx(ti, p.RawTX2), Gy(ti, p.RawTY2), p.X, p.Y) > 2.0) { tx = Math.Min(p.RawTX2, Math.Max(oppLine, bx) - 0.8); ty = p.RawTY2; p.FbRule = p.FbRulePrev; }
                        else p.FbCommit = _tm + 2.0;
                    }
                    bool shapeTask = settled && !actor && !timedRun && !boxRun && !holdPos && !supporting &&
                        p != _b.Receiver && p != crossMate && !support.ContainsKey(p) && p.Row >= 3 &&
                        ((p.Col > 0 && p.Col < 4) || (by - 34) * (p.HY - 34) < -180);
                    // UZAK BEK GERİDE ANCAK GEREKTİĞİNDE (karar, MatchFarBackFree): yerleşik atakta top öbür kanattayken uzak bek stoperlerin önündeki emniyet yerine çekilir (BehindAttack). Topun gerisinde o olmadan da
                    // rakipten en az [0] fazla adamımız varsa (CoverBalance) çekilmez: topun [2] m gerisine kadar çıkar, kanatta pas adresi olur. Fazlalık [1]'e inince yeniden geriye döner (arada karar değişmez). [2] = 0: kapalı.
                    bool freeBack = false;
                    if (shapeTask && (p.Col == 0 || p.Col == 4) && _c.MatchFarBackFree[2] > 0)
                    {
                        int spare = CoverBalance(t, opp, bx, p);
                        if (spare >= _c.MatchFarBackFree[0]) p.RestFree = true; else if (spare <= _c.MatchFarBackFree[1]) p.RestFree = false;
                        freeBack = p.RestFree;
                    }
                    else p.RestFree = false;
                    if (freeBack) { shapeTask = false; tx = Math.Min(tx, t.BallXS - _c.MatchFarBackFree[2]); }
                    if (shapeTask)
                    {
                        var point = BehindAttack(p, security, t.BallXS, by);
                        double blend = Clamp((t.BallXS - 52) / 13, 0, 1);
                        tx += (point.x - tx) * blend;
                        ty += (point.y - ty) * blend;
                    }
                    p.RawTX2 = tx; p.RawTY2 = ty;
                    // Rakibi karşılama, kademe ve yakın destek hedefini rol kaymasıyla bozma.
                    if ((p.Job != 0 || p.LoneWide) && (inPoss || p.DbgRole == 0) && !dead && !actor && !timedRun && !holdPos && !p.Pressing && !boxRun &&
                        !markOf.ContainsKey(p) && !antic.ContainsKey(p) && !supporting && p != _b.Receiver)
                    {
                        var offset = PlannedOffset(p, inPoss, bx);
                        double freedom = support.ContainsKey(p) ? 0.4 : 1;
                        if (p.LoneWide)
                        {
                            double settle = Clamp((_tm - _turnoverAt) / 4, 0, 1);
                            if (inPoss)
                            {
                                // Delay an unsupported overlap on regaining possession.
                                double push = pivotCover ? 2.5 : -2.0;
                                tx += freedom * (settle * push - (1 - settle) * (pivotCover ? 0 : 4));
                            }
                            else if (!cpReady && _tm - t.LostAt < 4)
                                tx -= 3.0 * (1 - settle);
                        }
                        tx += offset.x * freedom;
                        ty = Clamp(ty + offset.y * freedom, 3, W - 3);
                        if (inPoss) tx = Math.Min(tx, runLimit);
                    }
                    if (inPoss && !dead && !actor && !timedRun && !boxRun && !holdPos && !supporting &&
                        !shapeTask && !settleShape && !passRun && p != _b.Receiver && p != crossMate && p.FbRule == 0 &&
                        !support.ContainsKey(p) && !_b.IsShot && _restart == Restart.None && !HasPassRun(p))
                    {
                        double oldX = tx, oldY = ty;
                        (tx, ty) = LinkPosition(p, holder, opp, bx, by, tx, ty, runLimit);
                        (tx, ty) = SeparateJobs(p, holder, opp, bx, tx, ty, runLimit);
                        // Rol gereği yer değiştirirken daha önce açılmış kısa pas yolunu kaybetme.
                        if (holder != null && (oldX != tx || oldY != ty) &&
                            ClosesOutlet(p, holder, opp, oldX, oldY, tx, ty))
                        { tx = oldX; ty = oldY; }
                    }
                    if (!actor && !timedRun && !holdPos && !boxRun && !p.Pressing && p != _b.Receiver &&
                        p != crossMate && !markOf.ContainsKey(p) && !antic.ContainsKey(p))
                    {
                        if (drop != null && (p == drop || p.Row == 4 && p.Col > 0 && p.Col < 4))
                        {
                            double baseX = settled ? security : Clamp(17 + shift, 16, 30);
                            var next = SplitBacks(p, drop, baseX, by, tx, ty);
                            double weight = Clamp((t.BallXS - 30) / 12, 0, 1);
                            tx += (Math.Min(next.x, runLimit) - tx) * weight;
                            ty += (next.y - ty) * weight;
                            shapeTask = true;
                        }
                        if (p == secondCover)
                    {
                        tx = secondX; ty = secondY;
                        shapeTask = true;
                    }
                    if (p == link && !supporting && !HasPassRun(p))
                    {
                        double advance = Clamp((MatchMinute - 30) / 45, 0.25, 1) * (0.5 + attackForward);
                        tx = Math.Min(runLimit, tx + advance * Clamp(bx + 7 - tx, 0, 7));
                    }
                    if (!dead && holder != null && !holder.Gk && !supporting && !support.ContainsKey(p) &&
                        !HasPassRun(p) && p != link && p != secondCover && p != drop &&
                        (inPoss ? !counterNow && !settleShape && p != arriving : p.DbgRole == 0))
                        UnitPosition(p, in units, inPoss, bx, by, runLimit, backDepth,
                            cpReady || _tm - t.LostAt < 4, arriving, ref tx, ref ty);
                    if (p == cover.player && cover.weight > 0 && !supporting && !HasPassRun(p) && p != link)
                    {
                        // Pas için açılmış koridoru kapatma, zaten geride olanı ileri zorlama.
                        double nx = tx - cover.weight * Clamp(tx - cover.x, 0, 24);
                        double ny = ty + cover.weight * Clamp(cover.y - ty, -14, 14);
                        if (holder == null || !ClosesOutlet(p, holder, opp, tx, ty, nx, ny))
                        {
                            tx = nx; ty = ny;
                            shapeTask = true;
                        }
                    }
                    if (settled && !actor && !timedRun && !boxRun && !supporting && !HasPassRun(p) &&
                        BalanceFlank(p, bx, by, security, ref tx, ref ty)) shapeTask = true;
                    if (!dead && !inPoss && !chasing && holder != null && p.DbgRole != 7 &&
                            t.Concern.To != null && ScreenConnection(p, holder, bx, ref tx, ref ty))
                            shapeTask = true;
                        if (!dead && !inPoss && bx < 54 && p.DbgRole != 7 && ProtectStopper(p, press1, _b.X, _b.Y))
                        {
                            (tx, ty) = CoverChannel(p, press1, tx, ty);
                            shapeTask = true;
                        }
                    }
                    // MarkTarget aynı oyuncunun sapmasını markaj becerisine göre
                    // zaten uygular. Genel diziliş hatasını ikinci kez ekleme.
                    if (!actor && !timedRun && !supporting && !shapeTask && !markOf.ContainsKey(p))
                    { tx += p.NoiseX * shapeError; ty += p.NoiseY * shapeError; }
                    if (!inPoss && !dead && holder != null && !holder.Gk && p.Row == 4 && !p.Pressing &&
                        backCount >= 3 && bx > 26 && InRecoveryLine(p, bx, recovering) && !antic.ContainsKey(p) && !chasing && p.DbgRole != 7)
                    {
                        double ownDepth = Gx(ti, p.X);
                        double otherDepth = (backSum - ownDepth) / (backCount - 1);
                        // Arkadaki koşucuyu izlerken tek başına geriye kaçıp çizgiyi bozma.
                        // Top savunma hattına ulaştıysa veya pas çıktıysa doğrudan koşucuyu takip et.
                        if (bx > otherDepth + 6)
                        {
                            double correction = Clamp(otherDepth - tx, -4, 4);
                            if (markOf.ContainsKey(p))
                            {
                                double depth = otherDepth - (2.2 - 1.9 * positioning);
                                if (tx < depth) tx += Math.Min(depth - tx, 4) * (0.45 + 0.5 * positioning + 0.3 * p.Prep.Shape);
                            }
                            else tx += correction * (0.1 + 0.55 * positioning);
                        }
                    }
                    if (Diag) DbgDriftAll++;
                    // Serbest hareket yalnız ŞEKİL modunda (koşucu, destekçi, ceza sahası koşusu, markaj, sıyrılma, ver-kaç, ölü top dışında): savunmadaki hat oyuncusunun boyuna sapması ×0,3 (hat bozulmaz)
                    if (!actor && !timedRun && !supporting && !shapeTask && !dead && !celeb && !kickOff && !boxRun && !runners.Contains(p) && !support.ContainsKey(p) && !markOf.ContainsKey(p) && _tm >= p.ShakeUntil && _tm >= p.RunUntil)
                    {
                        tx += p.DriftX * (!inPoss && p.Row >= 3 && bx < 40 ? 0.3 : 1.0); ty = Clamp(ty + p.DriftY, 3, W - 3); if (Diag) DbgDriftOn++;   // savunmada hat yalnız top kalemize 40 m içindeyken sıkı (boyuna sapma ×0,3); uzaktaki topa karşı hat da dalgalanır
                        if (p.Row <= 2 && inPoss) tx = Math.Min(tx, runLimit);
                    }
                    // Yerel ayrışma: bütün komşuların etkisini tek, sınırlı bir düzeltmede topla.
                    // Ardışık olarak komşunun öbür tarafına ışınlanan hedefler ve dizilişi bozan zincirleme itme yok.
                    bool intercepting = _b.State == BallState.Flight && !_b.IsShot && (p == press1 || antic.ContainsKey(p));
                    if ((carryRun || carryBox) && !actor) { tx = Gx(ti, p.TX); ty = Gy(ti, p.TY); if (Dist(p.X, p.Y, p.TX, p.TY) > 6) p.Sprint = true; }   // pas havada: son koşu hedefi korunur
                    if (!timedRun && !supporting && !intercepting && !dead && !celeb && p != holder && p != _b.Receiver && p != looseNear)
                    {
                        // Son bölgede markajcı, takım arkadaşından sekiz metre uzaklaşmak
                        // uğruna koşucusunu bırakmasın. Çarpışma ve koşu yolu kuralları sürer.
                        bool tracking = !inPoss && markOf.TryGetValue(p, out var runner)
                            && Gx(ti, runner.X) < 38 && Math.Abs(runner.Y - 34) < 24;
                        double minSp = tracking ? 3 : actor ? 4 : 8, ax = 0, ay = 0;
                        double px0 = Gx(ti, p.X), py0 = Gy(ti, p.Y), mvx = tx - px0, mvy = ty - py0, mvl = Math.Sqrt(mvx * mvx + mvy * mvy);
                        foreach (var q in pitch)
                        {
                            if (q == p || q.Gk) continue;
                            // topu tutana göre 1 sn sonraki yeri ve 10 m: topla ilerleyenin yoluna kimse girmez (yanında koşan, dibine gelen olmaz)
                            bool qHold = q == holder; double lead = qHold ? 1.0 : 0.0, minQ = qHold ? 10 : minSp;
                            double qx = Gx(ti, q.X + q.VX * lead), qy = Gy(ti, q.Y + q.VY * lead), ddx = tx - qx, ddy = ty - qy, dq = Math.Sqrt(ddx * ddx + ddy * ddy);
                            if (dq < minQ)
                            {
                                if (dq < 0.1) { ddx = 0; ddy = p.Idx < q.Idx ? -1 : 1; dq = 1; }   // aynı noktadaki iki oyuncu zıt yönlere açılır
                                ax += ddx / dq * (minQ - dq); ay += ddy / dq * (minQ - dq);
                            }
                            // hedefler de çakışmasın (ikisi aynı noktaya koşmasın): rakibin hedefine göre yarım ağırlıkla
                            double qtx = Gx(ti, q.TX), qty = Gy(ti, q.TY), tdx = tx - qtx, tdy = ty - qty, dt2 = Math.Sqrt(tdx * tdx + tdy * tdy);
                            if (dt2 < minSp && !q.Gk) { if (dt2 < 0.1) { tdx = 0; tdy = p.Idx < q.Idx ? -1 : 1; dt2 = 1; } ax += tdx / dt2 * (minSp - dt2) * 0.5; ay += tdy / dt2 * (minSp - dt2) * 0.5; }
                            // Hedefte yer paylaşımı yukarıda çözülür. Yolda yalnız aynı yönde koşanlar ayrışır.
                            if (mvl > 6 && !actor)
                            {
                                double ux = mvx / mvl, uy = mvy / mvl;
                                double side = LaneSeparation(p, q, ti == 0 ? ux : -ux, ti == 0 ? uy : -uy);
                                ax -= uy * side; ay += ux * side;
                            }
                        }
                        double al = Math.Sqrt(ax * ax + ay * ay), k = al > 4.5 ? 4.5 / al : 1;
                        tx += ax * k; ty += ay * k;
                    }
                    // Boşa kaçma: hücumda topsuz oyuncunun hedefi bir rakibin 5 m içine düşüyorsa rakipten uzağa (5 − uzaklık, en çok 4 m) açılır — pas alınabilir yerde durur, markajcının dibinde beklemez
                    if (inPoss && !timedRun && !supporting && !dead && p != holder && p != _b.Receiver && p != looseNear && !boxRun)
                    {
                        var no = Nearest(1 - ti, Gx(ti, tx), Gy(ti, ty), 5.0);
                        if (no != null)
                        {
                            double ox = Gx(ti, no.X), oy = Gy(ti, no.Y), dd = Dist(tx, ty, ox, oy), push = Math.Min(4.0, 5.0 - dd);
                            double ux = dd > 0.1 ? (tx - ox) / dd : -1, uy = dd > 0.1 ? (ty - oy) / dd : (p.HY > 34 ? 1 : -1);
                            tx += ux * push; ty = Clamp(ty + uy * push, 2, W - 2);
                        }
                    }
                    // Çullanma yok: presçi olmayan savunmacının hedefi topu tutanın 4 m içine düşüyorsa kale tarafına 4 m'ye çekilir (ikili mücadele presçinin işi; diğerleri pas hatlarını ve alanı tutar)
                    if (!inPoss && !dead && !chasing && holder != null && bx > 30)
                    {
                        double hx0 = Gx(ti, holder.X), hy0 = Gy(ti, holder.Y), dh = Dist(tx, ty, hx0, hy0);
                        if (dh < 4.0) { double ux = dh > 0.1 ? (tx - hx0) / dh : -1, uy = dh > 0.1 ? (ty - hy0) / dh : 0; if (ux > -0.3) { ux = -0.8; uy = Math.Sign(uy == 0 ? 1 : uy) * 0.6; } tx = hx0 + ux * 4.0; ty = hy0 + uy * 4.0; }
                    }
                    // Topu tutanın dibinden koşup geçme yok: presçi olmayan savunmacının yolu topu tutanın 2,2 m yakınından geçiyorsa yolunu 3 m'den geçecek şekilde yana kaydırır (dolanır, üstünden geçmez)
                    if (!inPoss && !dead && (!chasing || p == press2 || p == press3) && holder != null && !p.Gk)   // ikinci presçi de (örtme noktasına giderken) topu tutanın üstünden geçmez
                    {
                        double hx0 = Gx(ti, holder.X), hy0 = Gy(ti, holder.Y), px0 = Gx(ti, p.X), py0 = Gy(ti, p.Y);
                        double mvx = tx - px0, mvy = ty - py0, ml = Math.Sqrt(mvx * mvx + mvy * mvy);
                        if (ml > 1.0)
                        {
                            double tt = Clamp(((hx0 - px0) * mvx + (hy0 - py0) * mvy) / (ml * ml), 0, 1);
                            double cx = px0 + mvx * tt, cy = py0 + mvy * tt, dPath = Dist(hx0, hy0, cx, cy);
                            if (tt > 0.05 && tt < 0.95 && dPath < 2.2)
                            {
                                double nx = cx - hx0, ny = cy - hy0, nl = Math.Sqrt(nx * nx + ny * ny); if (nl < 0.1) { nx = -mvy / ml; ny = mvx / ml; nl = 1; }
                                nx /= nl; ny /= nl;
                                double sideShift = (3.0 - dPath) / Math.Max(0.3, 1 - tt);   // hedef, yol topu tutanın 3 m yanından geçecek kadar kayar
                                // dolanma yanı: topu tutanla kendi kalemiz arasından (g'ye bakan yan) — yol şimdilik öbür yandaysa ve topu tutan en az 3 m ilerideyse hedef karşı yana kayar (taç tarafından dolanmaz)
                                GoalDir(hx0, hy0, out double pgx, out double pgy);
                                if (nx * pgx + ny * pgy < -0.2 && tt * ml > 3.0) { double cross = (3.0 + dPath) / Math.Max(0.3, 1 - tt); if (cross < 8.0) { nx = -nx; ny = -ny; sideShift = cross; } }
                                tx += nx * sideShift; ty += ny * sideShift;
                            }
                        }
                    }
                    // Kendi yarı sahasında ofsayt yok. Hedefteki hata, koşucunun fiziksel hız sınırını değiştirmez.
                    if (inPoss && !dead && p != holder && p != _b.Receiver && p != looseNear && p.Row <= 2)
                        tx = Math.Min(tx, runLimit);
                    // İKİNCİ DALGA (karar, MatchSetPieceHold): duran top kullanıldıktan sonra ceza yayının önündeki artan savunmacı, görevi yoksa yerini tutar (StartSetPieceHold).
                    if (!inPoss && !dead && !chasing && !holdPos && !p.Gk && p.DbgRole == 0 && p.SpZone >= 0 && SetPieceHold(ti, bx))
                    { int spZ = p.SpZone; tx = 19 + 2.0 * (spZ / 3); ty = 34 + (spZ % 3 == 0 ? 0 : spZ % 3 == 1 ? -7 : 7); p.Sprint = false; }
                    // TOPUN ÖNÜNDEKİ OYUNCU GERİYE KOŞTURULMAZ (karar, MatchNoBackRun): takım toptayken, hedef hangi kuraldan gelirse gelsin, oyuncuyu topu tutanın (pas havadaysa alıcının) gerisine koşturamaz.
                    // Topu tutanın [2] m ve daha fazla önündeki oyuncu olduğu derinlikte kalır; hizasındaki oyuncu en çok [1] m gerisine iner (arası doğrusal); zaten daha gerideki oyuncu daha geriye gitmez.
                    // Kapsam dışı: stoperler, kaleci, topa giden oyuncular ve bilerek kurulan emniyet düzeni (kademe, uzak bekin emniyet yeri, stoperlerin açılması). Ofsayt sınırı geçerlidir. [0] = 0: kapalı.
                    if (_c.MatchNoBackRun[0] > 0 && inPoss && !dead && p != holder && !p.Gk && !actor && !shapeTask && !(p.Row == 4 && p.Col > 0 && p.Col < 4))
                    {
                        var lead = holder ?? (_b.State == BallState.Flight && !_b.IsShot && _b.Receiver != null && _b.Receiver.Team == ti ? _b.Receiver : null);
                        if (lead != null && lead != p)
                        {
                            double pxN = Gx(ti, p.X), hxN = Gx(ti, lead.X), deepN = hxN - _c.MatchNoBackRun[1];
                            double floorN = pxN <= deepN || pxN >= hxN + _c.MatchNoBackRun[2] ? pxN
                                : deepN + (pxN - deepN) * Clamp((pxN - hxN) / Math.Max(0.1, _c.MatchNoBackRun[2]), 0, 1);
                            if (tx < floorN) tx = Math.Max(tx, Math.Min(floorN, runLimit));
                        }
                    }
                    // HAT, ÜSTÜNE GELEN TOPA ÇIKMAZ (karar, MatchLineHold): savunma hattının yeri topun yerinden hesaplanır (blok kayması); topu tutan rakip baskısızken ve bize doğru gelirken / dururken de hat
                    // "topun gerisindeki yerine" öne çıkıyor, rakip sürmeye başlayınca aynı hızla geri kaçıyordu. Topu tutan rakibin [0] m içinde bizden kimse yoksa, kendi kalesine doğru [1] m/s'den hızlı gitmiyorsa
                    // ve savunma hattı oyuncusunun en çok [3] m önündeyse, hat oyuncusunun (şekilde ya da örtücü) hedefi bulunduğu yerin [2] m'den fazla önünde olamaz: yerinde kalır ya da çekilir. [0] = 0: kapalı.
                    if (_c.MatchLineHold[0] > 0 && !inPoss && !dead && holder != null && !holder.Gk && p.Row == 4 && !p.Gk && !actor && (p.DbgRole == 0 || p.DbgRole == 8))
                    {
                        double pxL = Gx(ti, p.X), hxL = Gx(ti, holder.X), hvL = ti == 0 ? holder.VX : -holder.VX;
                        if (tx > pxL + _c.MatchLineHold[2] && hxL > pxL && hxL - pxL <= _c.MatchLineHold[3] && hvL <= _c.MatchLineHold[1]
                            && Nearest(ti, holder.X, holder.Y, _c.MatchLineHold[0]) == null)
                        { tx = pxL + _c.MatchLineHold[2]; p.LineHeld = true; }   // kararlılık (CommitTargets) bu geri çekmeyi "az önce kabul edilen öne çıkışın tersi" diye bekletmez
                    }
                    if (holdPos) { p.TX = p.X; p.TY = p.Y; continue; }
                    if (!p.Gk)
                    {
                        // Altıpası savunurken şeklin alt sınırı markajcıyı hücumcunun
                        // arkasına çekmesin. Pas çıkmadan ofsayttaki koşucu için hat bozulmaz.
                        double minX = 6;
                        if (!inPoss && !dead && tx < minX && markOf.TryGetValue(p, out var inside) &&
                            Math.Abs(inside.Y - 34) < 11 && Gx(ti, inside.X) < 10 &&
                            (bx <= Gx(ti, inside.X) || _b.State == BallState.Flight && _b.Receiver == inside ||
                             Gx(ti, inside.X) >= L - OffsideLine(inside.Team)))
                            minX = 0.3;
                        bool onLine = chasing || dead && (p.SpPost && _restart == Restart.Corner ||
                            _restart == Restart.FreeKick && ti != _restartTeam && _wall.Contains(p));
                        tx = onLine ? Clamp(tx, 0.3, L - 0.3) : Clamp(tx, minX, 101);
                    }
                    // Geçilen savunmacı peşinden gelir (MatchChaseBehind): çalımla / müdahalede geçildiği sürücü topu tutuyorsa ve 10 m içindeyse (geçilme + azim ve yorgunluğa bağlı takip süresince) başka role (markaj, şekil, toparlanma) geçip
                    // sürücünün önüne / etrafından koşmaz — dönüp arkasından kovalar: sürücünün 0,3 sn sonraki yerinin 1,2 m gerisi, 1,0 m kendi yanı (bulunduğu yan; eksendeyse iç yan), sprint. Geçilmiş sayıldığı sürede yavaş döner (hız ×0,45),
                    // sonra yetişirse omuzdan / arkadan müdahale eder (arkadan müdahale faulü ×1,6). Eskiden geçilen savunmacı 1 sn presten çıkarılıp markaj / şekil hedefine gönderiliyor, sürücünün yanından öne koşuyordu.
                    bool following = false;
                    if (_c.MatchChaseBehind > 0 && !inPoss && !dead && holder != null && p.FollowOf == holder && _tm < p.FollowUntil && !p.Gk && Dist(p, holder) < 10.0)
                    {
                        double hvl1 = Math.Sqrt(holder.VX * holder.VX + holder.VY * holder.VY), fux = hvl1 > 0.5 ? holder.VX / hvl1 : (holder.Team == 0 ? 1 : -1), fuy = hvl1 > 0.5 ? holder.VY / hvl1 : 0;
                        double fside = -(p.X - holder.X) * fuy + (p.Y - holder.Y) * fux; if (Math.Abs(fside) < 0.3) fside = (34 - holder.Y) * fux >= 0 ? 1 : -1;
                        double fsg = Math.Sign(fside), fx = holder.X + holder.VX * 0.3 - fux * 1.2 - fuy * fsg * 1.0, fy = holder.Y + holder.VY * 0.3 - fuy * 1.2 + fux * fsg * 1.0;
                        tx = Gx(ti, fx); ty = Gy(ti, fy); p.Sprint = true; p.Chase = true; p.CoverMode = false; p.DbgRole = 10; following = true;
                    }
                    else if (p.FollowOf != null && (_tm >= p.FollowUntil || holder != p.FollowOf)) p.FollowOf = null;
                    // Topu tutanın gövdesinden geçen yol yok (MatchNoPathThrough): koşan sürücünün (2 m/s+) 3 m içinde ARKASINDA kalan savunmacının hedefi onun öbür yanında / önünde kalıyorsa (yol gövde yarıçapının 1,3 m içinden geçer) gövdeye çarpıp teğetten dolanmaz —
                    // kendi yanındaki omuz noktasını hedefler (koşu yönüne göre 1,6 m yanda, 0,3 m geride); top ilerleyince yol açılır, hedef geri gelir. Rol değişimi (presçi → markajcı / toparlanma) sürücünün etrafından dolandırmaz.
                    if (_c.MatchNoPathThrough > 0 && !following && !inPoss && !dead && holder != null && !p.Gk && holder.Team != ti && p != holder)
                    {
                        double gxT = Gx(ti, tx), gyT = Gy(ti, ty), hx0 = holder.X + holder.VX * 0.3, hy0 = holder.Y + holder.VY * 0.3;
                        if (Dist(p.X, p.Y, hx0, hy0) < 3.0)
                        {
                            double sx = gxT - p.X, sy = gyT - p.Y, sl2 = sx * sx + sy * sy;
                            if (sl2 > 0.25)
                            {
                                double tp = ((hx0 - p.X) * sx + (hy0 - p.Y) * sy) / sl2;
                                double hvl0 = Math.Sqrt(holder.VX * holder.VX + holder.VY * holder.VY), ux0 = hvl0 > 0.5 ? holder.VX / hvl0 : (holder.Team == 0 ? 1 : -1), uy0 = hvl0 > 0.5 ? holder.VY / hvl0 : 0;   // sürücünün koşu yönü (duruyorsa hücum yönü)
                                bool behindH = hvl0 > 2.0 && (p.X - holder.X) * ux0 + (p.Y - holder.Y) * uy0 < -0.3;   // yalnız koşan sürücünün arkasında kalan savunmacı (önündeki / yanındaki karşılayan gövde engeliyle kayar — jokey)
                                if (behindH && tp > 0 && tp < 1 && Dist(p.X + sx * tp, p.Y + sy * tp, hx0, hy0) < 1.3)
                                {
                                    double side = -(p.X - holder.X) * uy0 + (p.Y - holder.Y) * ux0; if (Math.Abs(side) < 0.2) side = (34 - holder.Y) * ux0 >= 0 ? 1 : -1;   // savunmacının bulunduğu yan (eksendeyse iç yan)
                                    double sg = Math.Sign(side), ox = holder.X - ux0 * 0.3 - uy0 * sg * 1.6, oy = holder.Y - uy0 * 0.3 + ux0 * sg * 1.6;
                                    tx = Gx(ti, ox); ty = Gy(ti, oy); if (Diag) DbgPathThrough[ti]++;
                                }
                            }
                        }
                    }
                    if (stepUp > 0 && p.Row == 4 && !actor && !following && !p.Pressing && p.DbgRole != 7)
                        tx = Math.Max(tx, Math.Min(backDepth + TimedLineStep(p, holder, stepUp), Gx(ti, p.X) + 2));
                    if (depthThreat > 0 && p.Row == 4 && !actor && !following && !p.Pressing && p.DbgRole != 7)
                    {
                        // Yüksek hat daha çok risk alır. Geç okuyan stoperin kademe payı daha azdır.
                        double read = 0.55 * positioning + 0.45 * p.A.Fm(Attr.Anticipation) / 20.0;
                        double coverDepth = backDepth - (1.5 + 3.5 * read) * (1.15 - 0.45 * D.Line);
                        tx -= depthThreat * (0.45 + 0.55 * read) * Clamp(tx - coverDepth, 0, 6);
                    }
                    if (inPoss && !dead && !actor && !timedRun && p != _b.Receiver && p != crossMate &&
                        p.FbRule != 0 && p.FbRulePrev != 0 && !holdPos && !boxRun && !_b.IsShot)
                    {
                        // A switch, a retreat to defend or a live run takes priority over settling.
                        double x = Gx(ti, p.X), y = Gy(ti, p.Y);
                        bool supportingSide = (by - 34) * (p.HY < 34 ? -1 : 1) > 6;
                        if (supportingSide && p.FbRule == 1 && bx > x + 4 && x < runLimit - 1)
                        {
                            double vx = ti == 0 ? p.VX : -p.VX;
                            tx = CheckRunDepth(x, vx, tx, bx, runLimit);
                            if (Math.Abs(ty - y) < 2 && Math.Abs(tx - x) < 3 &&
                                PredictedRoom(opp, p.X, p.Y, 0.6) > 2) ty = y;
                        }
                        if (p.FbRule != 2 && p.FbRule != 3 && p.FbRulePrev == p.FbRule &&
                            Math.Abs(tx - x) < 2 && Math.Abs(ty - y) < 2 && x < runLimit)
                        { tx = x; ty = y; p.Sprint = false; }
                    }
                    p.FbRulePrev = p.FbRule; p.FbRule = 0;
                    // Geri dönüş kararı eski ileri koşuyla karışmasın. Hız ve ivme Move'da korunur.
                    if (!inPoss && !dead && !actor && !following && p.Row <= 1 && (broken || _tm - t.LostAt < 4)
                        && tx < Gx(ti, p.X) && Gx(ti, p.TX) > Gx(ti, p.X)) p.TX = p.X;
                    if (p == recovery.player && !actor && !following && !holdPos &&
                        (p.DbgRole == 0 || p.DbgRole == 9))
                    {
                        double read = (p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Teamwork) +
                            p.A.Fm(Attr.Decisions)) / 60.0;
                        double weight = Clamp(0.35 + 0.65 * read + 0.15 * WorkDrive(p) - 0.2 * Tire(p), 0, 1);
                        tx -= weight * Clamp(tx - recovery.x, 0, 14);
                        ty += weight * Clamp(recovery.y - ty, -15, 15);
                        if (Gx(ti, p.X) > tx + 4 - 2 * WorkDrive(p)) p.Sprint = true;
                    }
                    if (recovering && !actor && !following && !holdPos && p.DbgRole == 4 &&
                        markOf.TryGetValue(p, out var tracked) && (!cpMark || Dist(tracked.X, tracked.Y, _b.X, _b.Y) >= _c.MatchCpMarkRange))
                        TrackBreakRun(p, tracked, bx, onside, ref tx, ref ty);
                    Target(p, ti, tx, ty, actor || following || timedRun ? 0 : p.React);
                    if (inPoss && !dead && !actor && !timedRun && holder != null)
                        SteadyShape(p, runLimit);
                    if (inPoss && !dead && !actor && !timedRun && !boxRun && !holdPos &&
                        p != crossMate && !_b.IsShot && p.FbRulePrev != 0)
                        SettleFullback(p, _b.Receiver, runLimit);
                }
                CommitTargets(t, holder, dead);
            }
        }

        /// <summary>KARARLILIK (karar: oyuncu seçtiği yöne sadık kalır — her adımda fikir değiştirmez). Topla doğrudan işi olmayan oyuncunun hedefi bir adımda MatchCommit[0] m'den fazla oynarsa:
        /// (1) değişiklik bir adım bekletilir — bir sonraki adımda da aynı yöne isteniyorsa kabul edilir (tek adımlık sıçrama oyuncuyu yerinden oynatmaz);
        /// (2) kabul edilen değişikliğin tersine dönüş MatchCommit[1] sn içinde kabul edilmez (oyuncu eski hedefine 2 m'den yakın değilse) — başladığı koşuyu sürdürür.
        /// Hemen uygulanır: topu tutan değiştiğinde / top oyuncudan çıkıp alındığında (herkes için), duran topta, kalecide, topu tutanda, alıcıda, sahipsiz topu kovalayanda, presçide, pas okuyanda,
        /// markajcıda, topa çıkan bekte, geçilmiş presçide, pas koşusundaki oyuncuda ve öne çıkması durdurulan hat oyuncusunda (MatchLineHold). [0] = 0: kapalı.</summary>
        private void CommitTargets(TS t, PS holder, bool dead)
        {
            double jump = _c.MatchCommit[0], dwell = _c.MatchCommit[1];
            if (jump <= 0) return;
            bool fresh = dead || holder != t.CommitHolder || (int)_b.State != t.CommitBall;
            t.CommitHolder = holder; t.CommitBall = (int)_b.State;
            foreach (var p in t.Pitch)
            {
                double jx = p.TX - p.PrevTX, jy = p.TY - p.PrevTY; bool big = jx * jx + jy * jy > jump * jump;
                bool held = p.LineHeld; p.LineHeld = false;
                bool free = fresh || held || p.Gk || p == holder || p == _b.Receiver || p.Chase || p.Pressing || p.Throwing || HasPassRun(p)
                    || p.DbgRole == 1 || p.DbgRole == 3 || p.DbgRole == 4 || p.DbgRole == 5 || p.DbgRole == 7 || p.DbgRole == 10;
                if (free) { if (big) { p.JumpT = _tm; p.JumpDX = jx; p.JumpDY = jy; } p.PendT = -1e9; continue; }
                if (!big) continue;
                bool going = _tm - p.JumpT < 1.5 * Dt && jx * p.JumpDX + jy * p.JumpDY > 0;   // kabul edilmiş değişikliğin devamı (hedef aynı yöne kayıyor)
                bool seen = _tm - p.PendT < 1.5 * Dt && jx * p.PendDX + jy * p.PendDY > 0;     // geçen adımda da aynı yöne istenmişti
                bool reversal = _tm - p.JumpT <= dwell && jx * p.JumpDX + jy * p.JumpDY < 0 && Dist(p.X, p.Y, p.PrevTX, p.PrevTY) > 2;
                if (reversal || !(going || seen)) { p.PendDX = jx; p.PendDY = jy; p.PendT = _tm; p.TX = p.PrevTX; p.TY = p.PrevTY; continue; }
                p.JumpT = _tm; p.JumpDX = jx; p.JumpDY = jy; p.PendT = -1e9;
            }
        }

        private static double RunSeparation(PS p, PS partner) =>
            7 - CoordinationGap(p) - CoordinationGap(partner);

        private static readonly Dictionary<PS, int> NoSupport = new Dictionary<PS, int>();

        // Şekil hedefi koşucunun arkasına geçerse önce frenle. Son adımın gerçek
        // Takım koordinatında 1 geri destek, 2 dıştan bindirme, 3 iç koridor.
        // İki stoperin merkezde kalması kanat arkasını tek başına güvenceye almaz.
        // Oyuncunun mevcut görevinden beklenen bağlantı. Rakibin rol listesini okumaz.
        private enum Link { None, Goal, Back, Distributor, Screen, Relay, Maker, Outside, Inside, Runner, Wall }
        private static Link LinkOf(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Goalkeeper: case PlayerRole.SweeperKeeper: return Link.Goal;
                case PlayerRole.CentralDefender: case PlayerRole.Stopper: case PlayerRole.Cover: return Link.Back;
                case PlayerRole.BallPlayingDefender: case PlayerRole.DeepLyingPlaymaker: return Link.Distributor;
                case PlayerRole.Anchor: case PlayerRole.HalfBack: case PlayerRole.InvertedFullBack: return Link.Screen;
                case PlayerRole.CentralMidfielder: case PlayerRole.BoxToBox:
                case PlayerRole.BallWinningMidfielder: return Link.Relay;
                case PlayerRole.AdvancedPlaymaker: case PlayerRole.WidePlaymaker: return Link.Maker;
                case PlayerRole.Winger: case PlayerRole.FullBack: case PlayerRole.WingBack: return Link.Outside;
                case PlayerRole.InvertedWinger: case PlayerRole.InsideForward:
                case PlayerRole.Mezzala: case PlayerRole.AttackingMidfielder: return Link.Inside;
                case PlayerRole.AdvancedForward: case PlayerRole.ShadowStriker:
                case PlayerRole.Poacher: case PlayerRole.PressingForward: return Link.Runner;
                case PlayerRole.TargetForward: case PlayerRole.FalseNine: case PlayerRole.CompleteForward: return Link.Wall;
                default: return Link.None;
            }
        }

        // Boş bir koridora açılma. Mevcut görev hedefinin yalnızca bir kısmını kaydır.
        private static (double x, double y) LinkPosition(PS p, PS h, TS opp, double bx, double by,
            double x, double y, double limit)
        {
            if (h == null || h == p || h.Team != p.Team || p.Job == 0 || h.Job == 0 || bx > 90) return (x, y);
            var role = LinkOf(p.Role);
            var source = LinkOf(h.Role);
            double ax = x, ay = y, side = p.HY < 34 ? -1 : 1;
            double wing = by < 34 ? -1 : 1;
            double width = Math.Abs(by - 34);
            if (source == Link.Goal && bx < 23 && p.Row == 4 && p.Col > 0 && p.Col < 4)
            {
                // Kaleci kısa çıkarken iki stoper açılır. Üçlüde merkezdeki yerini korur.
                if (p.Col == 2) return (x, y);
                ax = bx + (role == Link.Distributor ? 14 : 10);
                ay = 34 + side * (h.Role == PlayerRole.SweeperKeeper ? 19 : 16);
            }
            else if ((source == Link.Back || source == Link.Distributor) && bx < 54 &&
                     (role == Link.Screen || role == Link.Relay || role == Link.Distributor) && p.Row < 4)
            {
                if (p.Role == PlayerRole.HalfBack || Math.Abs(bx - x) > 28) return (x, y);
                // Çapraz çıkış ve önde ikinci bir pas istasyonu.
                ax = bx + (role == Link.Relay ? 19 : 11);
                ay = Clamp(by + (by < 34 ? 10 : -10), 23, 45);
                if (p.Col != 2) ay = 34 + side * (role == Link.Screen ? 12 : 9);
            }
            else if (bx >= 35 && width > 12 && source == Link.Outside && p.Row <= 2 &&
                     (role == Link.Inside || role == Link.Relay || role == Link.Maker) && side == wing)
            {
                ax = bx + (role == Link.Inside && p.Intent >= 0 ? 6 : -7);
                ay = 34 + wing * Clamp(width - 10, 5, 15);
            }
            else if ((source == Link.Inside || source == Link.Screen) && role == Link.Outside &&
                     p.Row < 3 && bx > 35 && (side == wing || width < 8))
            {
                ax = bx + 10 + 3 * p.Intent;
                ay = 34 + side * 27;
            }
            else if ((source == Link.Wall || source == Link.Maker || source == Link.Relay) &&
                     role == Link.Runner && p.Intent >= 0 && bx > 42 && Math.Abs(x - bx) < 23)
            {
                ax = bx + 13;
                ay = 34 + (p.Col == 2 ? -wing : side) * 9;
            }
            else if ((source == Link.Runner || source == Link.Inside) && bx > 48 &&
                     (role == Link.Wall || role == Link.Maker) && Math.Abs(bx - x) < 19)
            {
                ax = bx - 6;
                ay = 34 + (width < 6 ? side * 8 : wing * 4);
            }
            else return (x, y);
            if (p.Intent < 0 && p.Row < 4) ax = Math.Min(x, ax);
            ax = Clamp(ax, 6, limit);
            double read = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.OffTheBall)) / 40.0;
            var d = p.Own.D;
            double blend = (0.36 + 0.52 * read) * RoleWeight(p);
            if (source == Link.Goal || source == Link.Back || source == Link.Distributor)
                blend *= 1.15 - 0.6 * d.Direct;
            else if (role == Link.Runner)
                blend *= Clamp(0.36 + 0.42 * d.Forward + 0.32 * d.Direct + 0.24 * d.Reception, 0.45, 1.1);
            if (role == Link.Outside) ay = 34 + side * (20 + 10 * d.Width);
            double nx = Math.Min(limit, x + blend * Clamp(ax - x, -7, 7));
            double ny = Clamp(y + blend * Clamp(ay - y, -8, 8), 3, W - 3);
            if (Dist(nx, ny, bx, by) < 5 || !FreeChannel(p, h, opp, nx, ny)) return (x, y);
            return (nx, ny);
        }

        // Aynı görevi isteyen iki oyuncudan daha geride olan veya destek veren açı değiştirir.
        // İkisi de hücum görevindeyse ikisi de ileride kalır. Eksik emniyet kendiliğinden oluşmaz.
        private static (double x, double y) SeparateJobs(PS p, PS h, TS opp, double bx, double x, double y, double limit)
        {
            if (p.Job == 0 || h == null || p == h || p.Gk || bx < 24 || bx > 89) return (x, y);
            var job = LinkOf(p.Role);
            PS other = null;
            double gap = 10, ox = 0, oy = 0;
            foreach (var q in p.Own.Pitch)
            {
                if (q == p || q.Gk || q == h || q.Job == 0 || Math.Abs(p.Row - q.Row) > 3) continue;
                double qx = Gx(p.Team, q.X + 0.8 * q.VX), qy = Gy(p.Team, q.Y + 0.8 * q.VY);
                if (Math.Abs(x - qx) > gap || Math.Abs(y - qy) > 7) continue;
                double d = Dist(x, y, qx, qy);
                if (d >= gap) continue;
                var role = LinkOf(q.Role);
                if (job != role && !(job == Link.Screen && role == Link.Distributor) &&
                    !(job == Link.Relay && (role == Link.Inside || role == Link.Screen)) &&
                    !(job == Link.Inside && (role == Link.Runner || role == Link.Outside))) continue;
                if (job == role && (p.Intent > q.Intent || p.Intent == q.Intent &&
                    (p.Row < q.Row || p.Row == q.Row && p.P.Id < q.P.Id))) continue;
                other = q; gap = d; ox = qx; oy = qy;
            }
            if (other == null) return (x, y);
            double sign = p.HY < other.HY ? -1 : p.HY > other.HY ? 1 : (oy > 34 ? -1 : 1);
            double ax = x, ay = y;
            if (job == Link.Outside)
            {
                // Çizgi doluysa bek içten destekler, iki hücum görevi geri pas istasyonunu garanti etmez.
                ay = oy + (oy > 34 ? -9 : 9);
                ax = ox - (p.Intent > 0 ? 3 : 9);
            }
            else if (job == Link.Inside || job == Link.Runner || job == Link.Wall)
            {
                ay = oy + sign * 10;
                ax = ox + (p.Intent > 0 ? 2 : -5);
            }
            else
            {
                ay = oy + sign * (job == Link.Back ? 13 : 9);
                ax = job == Link.Back ? x : ox - (p.Intent < 0 ? 7 : 4);
            }
            double read = (p.A.Fm(Attr.Decisions) + p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Anticipation)) / 60.0;
            double w = (0.22 + 0.74 * read) * RoleWeight(p) * Clamp((10 - gap) / 5, 0, 1);
            double nx = Math.Min(limit, x + Clamp(ax - x, -8, p.Intent < 0 ? 0 : 5) * w);
            double ny = Clamp(y + Clamp(ay - y, -10, 10) * w, 3, W - 3);
            if (Dist(nx, ny, ox, oy) <= gap || Dist(nx, ny, Gx(p.Team, h.X), Gy(p.Team, h.Y)) < 5 ||
                !FreeChannel(p, other, opp, nx, ny)) return (x, y);
            return (nx, ny);
        }

        private static bool Playmaker(PS p) => p.Role == PlayerRole.AdvancedPlaymaker ||
            p.Role == PlayerRole.DeepLyingPlaymaker || p.Role == PlayerRole.WidePlaymaker;

        // Only use a channel which is free now and at the first step of the run.
        private static bool FreeChannel(PS p, PS partner, TS opp, double x, double y)
        {
            double gx = Gx(p.Team, x), gy = Gy(p.Team, y);
            if (PredictedRoom(opp, gx, gy, 0.75) < 2.6) return false;
            foreach (var mate in p.Own.Pitch)
                if (mate != p && mate != partner && !mate.Gk &&
                    Dist(gx, gy, mate.X + 0.7 * mate.VX, mate.Y + 0.7 * mate.VY) < 5) return false;
            return true;
        }

        // Team-space targets, recomputed from this possession only. Never reserve a lane across turnovers.
        private bool PartnerMove(PS p, PS holder, TS opp, double bx, double by, double limit,
            ref double x, ref double y)
        {
            if (p.Job == 0 || p == holder || p == _b.Receiver || HasPassRun(p) || _b.IsShot ||
                _b.IsCross || _restart != Restart.None) return false;
            int ti = p.Team;
            double px = Gx(ti, p.X), py = Gy(ti, p.Y);
            double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation)) / 40.0;
            if (p.Role == PlayerRole.Poacher)
            {
                // Approach the expected knock-down while the ball travels. Do not contest the
                // same header. A controlled lay-off allows a second run beyond the target man.
                bool flight = _b.State == BallState.Flight && _b.Lofted;
                var target = flight ? _b.Receiver : holder;
                if (target == null || target.Team != ti || target.Role != PlayerRole.TargetForward) return false;
                double tx = Gx(ti, flight ? _b.FX1 : target.X), ty = Gy(ti, flight ? _b.FY1 : target.Y);
                if (tx < 45 || tx > 94 || Math.Abs(tx - px) > 25 || Math.Abs(ty - py) > 23) return false;
                double lane = py < ty || py == ty && p.Col < 2 ? -1 : 1;
                double run = Math.Min(limit, tx + (flight ? 1 + 3 * read : 5 + 5 * read));
                for (int j = 0; j < 2; j++)
                {
                    double ay = Clamp(ty + lane * (j == 0 ? 6 : -6), 6, W - 6);
                    if (Math.Abs(ay - ty) < 4 || Math.Abs(ay - py) > 18 || !FreeChannel(p, target, opp, run, ay)) continue;
                    x = run; y = ay; return true;
                }
                return false;
            }
            if (holder == null || holder.Gk || bx < 36 || bx > 83) return false;
            if (Playmaker(p))
            {
                // Keep the nearest playmaker available. The second one offers a different angle.
                foreach (var q in p.Own.Pitch)
                {
                    if (q == p || q == holder || !Playmaker(q) || Dist(p, q) > 15) continue;
                    double d = Dist(p, holder), other = Dist(q, holder);
                    if (d < other || d == other && p.P.Id < q.P.Id) continue;
                    double qx = Gx(ti, q.X), qy = Gy(ti, q.Y);
                    if (Dist(qx, qy, x, y) > 10) continue;
                    double lane = py < qy || py == qy && p.Col < 2 ? -1 : 1;
                    double ay = Clamp(qy + 10 * lane, 6, W - 6);
                    double ax = Clamp(qx + (p.Intent < 0 || p.Row > q.Row ? -6 : 6), 22, limit);
                    if (Dist(ax, ay, qx, qy) < 8 || Dist(ax, ay, bx, by) < 5 || !FreeChannel(p, q, opp, ax, ay)) continue;
                    x = ax; y = ay; return true;
                }
                return false;
            }
            bool dropping = p.Role == PlayerRole.FalseNine;
            if (!dropping && p.Role != PlayerRole.ShadowStriker) return false;
            foreach (var q in p.Own.Pitch)
            {
                if (q.Role != (dropping ? PlayerRole.ShadowStriker : PlayerRole.FalseNine)) continue;
                double qx = Gx(ti, q.X), qy = Gy(ti, q.Y);
                if (Math.Abs(px - qx) > 26 || Math.Abs(py - qy) > 23) continue;
                double lane = by < 34 ? -1 : 1;
                double ax, ay;
                if (dropping)
                {
                    if (q == holder || limit < bx + 8) continue;
                    ax = Math.Min(limit - 6, bx + 5 + 3 * read);
                    ay = 34 + 6 * lane;
                    if (Dist(ax, ay, qx, qy) < 5 || Dist(ax, ay, bx, by) < 5) continue;
                }
                else
                {
                    if (q != holder && (qx > limit - 4 || Math.Abs(qx - bx) > 16)) continue;
                    ax = Math.Min(limit, qx + 7 + 7 * read);
                    ay = 34 + (qy < 34 ? 4 : -4);
                    if (ax < qx + 4 || ax < px - 2) continue;
                }
                if (!FreeChannel(p, q, opp, ax, ay)) continue;
                x = ax; y = ay; return true;
            }
            return false;
        }
    }
}
