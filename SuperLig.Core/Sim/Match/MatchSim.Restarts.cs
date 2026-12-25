using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        private enum Restart { None, KickOff, GoalKick, Corner, ThrowIn, FreeKick, Penalty }

        /// <summary>Kornerde ceza sahasına çıkan stoperler: satır 4'ün iç yerlerindeki en iyi iki kafacı (Heading + Jumping); üçüncüsü geride kalır.</summary>
        /// <summary>Korner / yakın serbest vuruşta (kale çizgisine 30 m içinde) HÜCUM oyuncusunun duran top yeri (hücum bakışı): ileri oyuncular ve orta saha (satır ≤ 2) ceza sahasına dağılır, iki stoper penaltı noktası ile
        /// altıpas arasına çıkar. Vurucu, kaleci ve geride kalanlar (bekler, üçüncü stoper, ön libero) için false — onlar takım şeklinde kalır; kornerde bekler SetPieceMarks'ın verdiği yere (ceza sahası köşelerinin gerisi, SpBack) gider.
        /// Behave ve SetPieceMarks aynı yeri buradan alır.</summary>
        private bool AttSetPieceSpot(TS t, PS p, double fkDist, out double tx, out double ty)
        {
            tx = ty = 0; if (p.Gk || p == _taker) return false;
            if (_restart == Restart.Corner && (p == _nearCorner || p == _edgeCorner))
            {
                bool near = p == _nearCorner;
                tx = near ? 99 : 82;
                ty = 34 + (Gy(t.Index, _restartY) < 34 ? -1 : 1) * (near ? 30 : 12);
                return true;
            }
            bool cbUp = p.Row == 4 && p.Col >= 1 && p.Col <= 3 && fkDist < 30 && CornerCb(t, p);
            if (!(p.Row <= 2 || cbUp)) return false;
            int k = p.Col;
            if (cbUp) { tx = 93 + 1.5 * (k % 2); ty = 34 + (k <= 1 ? -5 : k == 2 ? 2 : 6); }   // stoperler penaltı noktası ile altıpas arasında (yakın / uzak direk)
            else { tx = 90 + 4 * DMath.Sin(k * 1.7 + p.Row); ty = 24 + 20 * ((k + p.Row * 2) % 5) / 4.0; }   // ceza sahasının içine dağılım
            if (_restart == Restart.FreeKick && _wall.Count > 0)
            {   // serbest vuruşta hücum oyuncusu barajın içinde / dibinde durmaz: baraj ortasına 4 m'den yakın yer, barajdan uzağa (kale tarafına doğru) 4 m'ye itilir — baraj tek sıra okunur
                double wx = Gx(p.Team, _wallX), wy = Gy(p.Team, _wallY), rx = tx - wx, ry = ty - wy, rl = Math.Sqrt(rx * rx + ry * ry);
                if (rl < 4.0) { if (rl < 0.1) { rx = 1; ry = 0; rl = 1; } tx = wx + rx / rl * 4.0; ty = wy + ry / rl * 4.0; }
            }
            return true;
        }

        /// <summary>SERBEST VURUŞTA BEKLER VE ÖN LİBERO (karar; kale çizgisine 42 m içindeki serbest vuruş, hücum eden takım): ceza sahasına çıkmayan bekler / kanat bekleri ve ön libero takım şeklinde
        /// geride (stoper hizasında, topun 25–30 m gerisinde) beklemez. Top tarafındaki bek vurucunun kısa pas seçeneğidir: topun [0] m gerisinde, [1] m dış yanında. Uzak bek öbür kanatta açıkta bekler:
        /// topun [2] m gerisinde (kale çizgisine [3] m'den yakın değil), orta eksene [4] m. Ön libero — stoperler geride kalıyorsa (30–42 m; 30 m içinde iki stoper ceza sahasına çıkar, ön libero geride
        /// kalır) — ceza yayının gerisinde dönen topu bekler: kale çizgisine [5] m, top tarafına 4 m (ofsayt çizgisinin 2 m gerisinde; topa 8 m'den yakın değil); birden çok ön libero varsa ilki çıkar.
        /// Stoperler geride kalır. Yerler hücum bakışıyla (kalemiz x = 0). MatchFreeKickRest[0] = 0: kapalı.</summary>
        private bool FreeKickRestSpot(TS t, PS p, double fkDist, double oppLine, out double x, out double y)
        {
            x = y = 0; var c = _c.MatchFreeKickRest;
            if (c == null || c.Length < 6 || c[0] <= 0 || p.Gk || p == _taker || p.Row < 3 || fkDist >= 42) return false;
            double bx = Gx(t.Index, _restartX), by = Gy(t.Index, _restartY); int side = by >= 34 ? 1 : -1;
            if (p.Col == 0 || p.Col == 4)
            {
                if ((p.HY >= 34 ? 1 : -1) == side) { x = Math.Min(bx - c[0], L - 22); y = Clamp(by + side * c[1], 3, W - 3); }
                else { x = Math.Min(bx - c[2], L - c[3]); y = 34 - side * c[4]; }
                return true;
            }
            if (p.Row != 3 || fkDist < 30) return false;
            foreach (var q in t.Pitch) if (q != p && q != _taker && q.Row == 3 && q.Col >= 1 && q.Col <= 3 && q.Idx < p.Idx) return false;
            x = Math.Min(L - c[5], oppLine - 2); y = 34 + side * 4;
            if (Dist(x, y, bx, by) < 8) x = bx - 8;
            return true;
        }

        /// <summary>DURAN TOP SAVUNMASI (korner ve kale çizgisine 30 m içindeki serbest vuruş; karar: ileride yalnız forvet kalır, herkes ceza sahasına döner ve ADAM TUTAR — ceza sahasında boş rakip kalmaz).
        /// İleride kalan: en ilerideki MatchSetPieceStayUp saha oyuncusu (satırı en küçük olan). Barajdakiler barajda. Kalan savunmacılar rakiplere dağıtılır: kale çizgisine MatchSetPieceMarkDepth m içindeki her hücum
        /// oyuncusu (vurucu hariç) — yeri duran top yeriyse o yer, takım şeklinde kalıyorsa o anki yeri — kaleye yakınlık sırasıyla, kendisine en yakın boştaki savunmacıyı alır. Artan savunmacı olursa ceza yayının
        /// önünde bekler (dönen top). Yerler Behave'de: ceza sahasındaki rakip kale tarafından (MatchSetPieceMarkGap m), dışındaki rakip topla arasından (MatchSetPieceCoverDist m) tutulur.
        /// KORNERDE: savunmanın bekleri direklerde bekler (sol bek sol direk, sağ bek sağ direk — SpPost; tutulacak rakip adam tutabilecek savunmacıdan çoksa topa uzak direkten başlayarak markaja döner);
        /// yalnız kale çizgisine MatchCornerMarkDepth m içindeki rakip (ceza sahasına çıkanlar) tutulur — geride kalan rakip adam adama tutulmaz. Hücumun geride kalan bekleri ceza sahası köşelerinin gerisine gelir (SpBack).</summary>
        private void SetPieceMarks(int team, double x, double y, Restart kind)
        {
            var at = _t[team]; var df = _t[1 - team];
            double fkDist = kind == Restart.FreeKick ? L - Gx(team, x) : 0;
            if (kind == Restart.FreeKick && fkDist >= 42) return;
            var free = new List<PS>(); foreach (var d in df.Pitch) if (!d.Gk && !_wall.Contains(d)) free.Add(d);
            for (int u = 0; u < _c.MatchSetPieceStayUp && free.Count > 0; u++)
            {   // ileride kalan: en ilerideki (satırı en küçük; eşitlikte kadro sırası)
                PS up = null; foreach (var d in free) if (up == null || d.Row < up.Row || d.Row == up.Row && d.Idx < up.Idx) up = d;
                up.SpUp = true; free.Remove(up);
            }
            if (kind == Restart.FreeKick && fkDist >= 30) return;   // 30–42 m serbest vuruş: adam paylaşımı yok (ceza sahası çizgisinde hat + önünde ikinci hat — Behave); ileride kalan yukarıda belli oldu
            double gxD = team == 0 ? L : 0;   // savunulan kale (genel koordinat)
            bool corner = kind == Restart.Corner;
            if (corner) CornerSupport(at, y);
            // KORNER — hücumun geride kalan bekleri (satır 3–4'ün kenar yerleri: DL / DR, WBL / WBR): çizgi dibinde ve orta sahada beklemez, ceza sahası köşelerinin gerisine gelir (dönen top) —
            // kale çizgisine MatchCornerBackDepth m, orta eksene MatchCornerBackWide m (korner başına kura; sol bek solda, sağ bek sağda). Yeri hücum bakışıyla SpX / SpY'de (SpBack).
            if (corner && _c.MatchCornerBackDepth != null && _c.MatchCornerBackDepth.Length > 0 && _c.MatchCornerBackWide != null && _c.MatchCornerBackWide.Length > 0)
                foreach (var a in at.Pitch)
                {
                    if (a.Gk || a == _taker || a.Row < 3 || a.Row > 4 || (a.Col != 0 && a.Col != 4)) continue;
                    double depth = Range(_c.MatchCornerBackDepth), wide = Range(_c.MatchCornerBackWide);
                    a.SpBack = true; a.SpX = L - depth; a.SpY = a.Col == 0 ? 34 - wide : 34 + wide;
                }
            // KORNER — savunmanın bekleri direklerde bekler: sol bek sol direk, sağ bek sağ direk (takım bakışı; bek yoksa o kenarın kanat beki, o da yoksa direk boş) — kale çizgisinin MatchCornerPostDepth m önünde,
            // direğin MatchCornerPostInside m içinde (korner başına kura). Yeri genel koordinatla SpX / SpY'de (SpPost).
            var posts = new List<PS>();
            if (corner && _c.MatchCornerPostDepth != null && _c.MatchCornerPostDepth.Length > 0)
                for (int side = 0; side < 2; side++)
                {
                    PS pm = null; foreach (var d in free) if (d.Col == (side == 0 ? 0 : 4) && d.Row >= 3 && d.Row <= 4 && (pm == null || d.Row > pm.Row)) pm = d;
                    if (pm == null) continue;
                    double depth = Range(_c.MatchCornerPostDepth), inside = Range(_c.MatchCornerPostInside, 0.4);
                    pm.SpPost = true; pm.SpX = Gx(1 - team, depth); pm.SpY = Gy(1 - team, side == 0 ? GoalY0 + inside : GoalY1 - inside);
                    free.Remove(pm); posts.Add(pm);
                }
            double markDepth = corner ? _c.MatchCornerMarkDepth : _c.MatchSetPieceMarkDepth;   // kornerde yalnız ceza sahasına çıkanlar tutulur: geride kalan rakip (bekler, üçüncü stoper, ön libero) adam adama tutulmaz
            var atts = new List<PS>(); var ax = new List<double>(); var ay = new List<double>(); var fix = new List<bool>(); var key = new List<double>();
            foreach (var a in at.Pitch)
            {
                if (a.Gk || a == _taker) continue;
                bool f = AttSetPieceSpot(at, a, fkDist, out double sx, out double sy);
                if (!f && a.SpBack) { f = true; sx = a.SpX; sy = a.SpY; }
                double px = f ? Gx(team, sx) : a.X, py = f ? Gy(team, sy) : a.Y;
                if (Math.Abs(gxD - px) > markDepth) continue;
                atts.Add(a); ax.Add(px); ay.Add(py); fix.Add(f); key.Add(Dist(px, py, gxD, 34));
            }
            // ceza sahasında boş rakip kalmaz: tutulacak rakip adam tutabilecek savunmacıdan çoksa direkteki bek markaja döner (önce topa uzak direk)
            while (posts.Count > 0 && free.Count < atts.Count)
            {
                PS rel = posts[0]; foreach (var q in posts) if (Dist(q.SpX, q.SpY, x, y) > Dist(rel.SpX, rel.SpY, x, y)) rel = q;
                rel.SpPost = false; posts.Remove(rel); free.Add(rel);
            }
            var order = new List<int>(); for (int i = 0; i < atts.Count; i++) order.Add(i);
            SortByKey(order, new List<double>(key));   // kaleye en yakın rakip önce (kararlı sıra)
            foreach (int i in order)
            {
                if (free.Count == 0) break;
                PS best = null; double bd = 1e9; foreach (var d in free) { double dd = Dist(d.X, d.Y, ax[i], ay[i]); if (dd < bd) { bd = dd; best = d; } }
                best.SpMark = atts[i]; best.SpFixed = fix[i]; best.SpX = ax[i]; best.SpY = ay[i]; free.Remove(best);
            }
            for (int z = 0; z < free.Count; z++) free[z].SpZone = z;
        }

        /// <summary>Baraj üyesi beklerken sahadan çıktıysa (değişiklik, kırmızı kart, sakatlık) yeri boş kalmaz: baraj noktasına en yakın, barajda olmayan saha oyuncusu girer, sıra yana göre yeniden dizilir
        /// ve adam paylaşımı yenilenir (barajdan çıkan / baraja giren hesaba katılır).</summary>
        private void RebuildWall()
        {
            int n = _wall.Count, def = 1 - _restartTeam;
            _wall.RemoveAll(w => !w.OnPitch);
            foreach (var d in _t[def].Pitch.Where(d => !d.Gk && !_wall.Contains(d)).OrderBy(d => Dist(d.X, d.Y, _wallX, _wallY)).ThenBy(d => d.Idx).Take(n - _wall.Count).ToList()) _wall.Add(d);
            var line = _wall.OrderBy(d => (d.X - _wallX) * _wallPX + (d.Y - _wallY) * _wallPY).ThenBy(d => d.Idx).ToList(); _wall.Clear(); _wall.AddRange(line);
            foreach (var q in _all) { q.SpMark = null; q.SpUp = false; q.SpPost = false; q.SpBack = false; q.SpZone = -1; }
            SetPieceMarks(_restartTeam, _restartX, _restartY, Restart.FreeKick);
        }

        /// <summary>Duran top kurulumu tamam mı: baraj üyeleri sıradaki yerlerinde (baraj tek sıra, düz çizgi), direkteki bekler direğin 1 m'sinde, adam tutanlar yerlerinin 4 m'sinde (vuruş bunu bekler; üst sınır vurucununkiyle aynı).</summary>
        private bool SetPieceReady()
        {
            if (_restart != Restart.Corner && _restart != Restart.FreeKick) return true;
            foreach (var p in _t[1 - _restartTeam].Pitch)
            {
                bool wall = _restart == Restart.FreeKick && _wall.Contains(p);
                if (!wall && p.SpMark == null && p.SpZone < 0 && !p.SpPost) continue;
                if (Dist(p.X, p.Y, p.TX, p.TY) > (wall ? 0.1 : p.SpPost ? 1.0 : 4.0)) return false;
            }
            return true;
        }

        private static bool CornerCb(TS t, PS p)
        {
            int better = 0; double me = p.Comp[(int)Comp.Heading] + 0.5 * p.A.Fm(Attr.JumpingReach);
            foreach (var q in t.Pitch) { if (q == p || q.Gk || q.Row != 4 || q.Col < 1 || q.Col > 3) continue; double v = q.Comp[(int)Comp.Heading] + 0.5 * q.A.Fm(Attr.JumpingReach); if (v > me || v == me && q.Idx < p.Idx) better++; }
            return better < 2;
        }

        // Tek zaman çizelgesi: bir aralığın yalnızca bir nedeni ve bir telafi
        // oranı var. Kayıt maç motoruna aittir, eski raporların biçimi değişmez.
        private readonly List<(int period, string reason, double from, double until, bool afterBoard, double credit)> _stops
            = new List<(int, string, double, double, bool, double)>();
        public IReadOnlyList<(int period, string reason, double from, double until, bool afterBoard, double credit)> Stoppages => _stops;
        private double _periodCredit, _restartDelay, _goalWaitEnd, _keeperDelayFrom, _keeperDelayEnd;
        private bool _announced;
        private void ResetStoppages()
        {
            _stops.Clear();
            StartPeriodClock();
        }

        private void StartPeriodClock()
        {
            _periodCredit = _restartDelay = 0;
            _announced = false;
            _goalWaitEnd = _keeperDelayFrom = _keeperDelayEnd = _wasteFrom = _wasteUntil = -1;
            _pendingKickOff = _kickOffWalk = false;
        }

        // [şimdi, sonraki adım) aralığı. Henüz gerçekleşmeyen bir beklemeyi
        // peşinen yazma. Devre değişiminde kesirler ve açık beklemeler sıfırlanır.
        private void TrackStoppage()
        {
            if (_b.State != BallState.Dead)
            {
                if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.GkHands)
                    DelayOverlap("Keeper", "KeeperDelay", _keeperDelayFrom, _keeperDelayEnd);
                return;
            }
            if (_pendingKickOff || _restart == Restart.KickOff && _tm < _goalWaitEnd)
            {
                LogDelay("Goal", _tm, _pendingKickOff ? _tm + Dt : Math.Min(_tm + Dt, _goalWaitEnd), 1);
                if (!_pendingKickOff && _tm + Dt > _goalWaitEnd) LogDelay("KickOff", _goalWaitEnd, _tm + Dt, 0);
                return;
            }
            if (_restart == Restart.Penalty) { LogDelay("Penalty", _tm, _tm + Dt, 1); return; }
            // Oyuncu değişimi pencere başına kalan gerçek duruşu kapsar.
            // İkinci değişiklik, diğer takım ya da oyalanma tekrar eklenmez.
            if (_t[0].LastStop == _stop || _t[1].LastStop == _stop)
            {
                LogDelay("Substitution", _tm, _tm + Dt, 1);
                return;
            }
            string kind = _restart == Restart.Corner ? "Corner" : _restart == Restart.FreeKick ? "FreeKick" :
                _restart == Restart.GoalKick ? "GoalKick" : _restart == Restart.ThrowIn ? "ThrowIn" :
                _restart == Restart.KickOff ? "KickOff" : "Dead";
            double end = _restartAt;
            if (_restart == Restart.GoalKick)
            {
                // Kaleci henüz topa ulaşmadıysa fazladan bekleme başlamamıştır.
                if (_gkReadyAt < 0) { LogDelay(kind, _tm, _tm + Dt, 0); return; }
                end = _gkReadyAt + _gkHold + _gkExtra;
            }
            DelayOverlap(kind, "RestartDelay", end - _restartDelay, end);
        }

        private void DelayOverlap(string normal, string extra, double from, double until)
        {
            double a = Math.Max(_tm, from), b = Math.Min(_tm + Dt, until);
            if (a >= b) { LogDelay(normal, _tm, _tm + Dt, 0); return; }
            if (a > _tm) LogDelay(normal, _tm, a, 0);
            LogDelay(extra, a, b, Clamp(_c.MatchTimeWasteAddedPct / 100.0, 0, 1));
            if (b < _tm + Dt) LogDelay(normal, b, _tm + Dt, 0);
        }

        private void LogDelay(string reason, double from, double until, double share)
        {
            double credit = (until - from) * share;
            int last = _stops.Count - 1;
            if (last >= 0 && _stops[last].period == _period && _stops[last].reason == reason &&
                _stops[last].afterBoard == _announced && _stops[last].until == from)
            {
                var prev = _stops[last];
                _stops[last] = (_period, reason, prev.from, until, _announced, prev.credit + credit);
            }
            else _stops.Add((_period, reason, from, until, _announced, credit));
            if (credit <= 0) return;
            int before = (int)(_periodCredit + 1e-8);
            _periodCredit += credit;
            int add = (int)(_periodCredit + 1e-8) - before;
            if (add == 0) return;
            if (_period == 0) { _half1 += add; _r.FirstHalfSeconds = _half1; }
            if (_period == 2) _etEnd1 += add;
            _r.TotalSeconds += add;
        }

        private void AnnounceTime()
        {
            if (_announced) return;
            int start = _period == 0 ? 0 : _period == 1 ? _r.FirstHalfSeconds :
                _period == 2 ? _r.EtStartSeconds : _r.EtHalfSeconds;
            int minutes = _period < 2 ? 45 : Math.Max(1, _c.ExtraTimeHalfMinutes);
            if (_tm < start + 60 * Math.Max(0, minutes - Math.Max(0, _c.MatchAddedBoardLead))) return;
            _announced = true; // Sıfır da kesin bir ilan. Sonraki duruşlar yalnız bitişi uzatır.
            int board = (int)((_periodCredit + 1e-8) / 60);
            if (_period == 0) _r.AddedFirst = board;
            else if (_period == 1) _r.AddedSecond = board;
            else if (_period == 2) _r.AddedEt1 = board;
            else _r.AddedEt2 = board;
        }

        /// <summary>Zaman geçirmenin fazlasının aralığı (motor saati): duran topun zaman geçirmeyle uzayan kısmı ya da kalecinin topu fazladan tutması — kayıtta SimFrame.Waste (ekran hızlı sarar).</summary>
        private double _wasteFrom = -1, _wasteUntil = -1;
        /// <summary>Kale vuruşu: top noktaya konup kaleci başına geldiği an (_gkReadyAt; −1 = henüz değil), sonrasındaki hazırlık (_gkHold; GameConfig.MatchGoalKickHold kura), zaman geçirmenin fazlası (_gkExtra — hazırlıktan sonra,
        /// ekranda hızlı sarılır) ve topun noktaya varış anı (_deadEnd).</summary>
        private double _gkReadyAt = -1, _gkHold, _gkExtra, _deadEnd;
        /// <summary>Duran topun gerçek süresi (sn, motor saati): kurulum beklemesinden sonra maç saatinden yenen ek süre — taç, kale vuruşu, serbest vuruş, korner (GameConfig.MatchDead*). Ekranda hızlı sarılır (SimFrame.Waste),
        /// uzatmaya eklenmez. Top oyunda kalma süresini ve sahiplik sayısını gerçeğe yaklaştırır: çok duran top doğuran oyun (hızlı, dikine, presli) daha çok süre kaybeder.</summary>
        private double DeadTime(Restart k) => k == Restart.ThrowIn ? _c.MatchDeadThrowIn : k == Restart.GoalKick ? _c.MatchDeadGoalKick : k == Restart.FreeKick ? _c.MatchDeadFreeKick : k == Restart.Corner ? _c.MatchDeadCorner : 0;

        private void SetRestart(Restart kind, int team, double x, double y, double wait)
        {
            // Geç bayrak sürerken top öldü (aut, korner, kale vuruşu, faul): ofsayt şimdi çalınır — o duran top yerine rakibin serbest vuruşu
            if (_lateP != null && kind != Restart.KickOff) { LateCall(false); return; }
            OnPossessionOrRestart?.Invoke(team, kind == Restart.ThrowIn);
            if (kind == Restart.KickOff)
            {
                _lateP = null; _offGoal = false; _offGoalAt = -1;
                // Devre biterken taç henüz kullanılmamışsa saha dışı iznini yeni santraya taşıma.
                foreach (var p in _all) { p.Throwing = false; p.OutsideUntil = -1e9; }
            }
            _indirect = _noDirectGoal = false; _lastTouch = _directTaker = null;
            double fx = _b.X, fy = _b.Y; ClearOffside();   // top öldü: bekleyen ofsayt düşer
            _b.State = BallState.Dead; _b.Holder = null; _b.Receiver = null; _b.Z = 0; _b.VX = _b.VY = 0; _b.IsShot = false; _b.IsCross = false;
            // Duran topta karşı pres ve toparlanma pencereleri taşınmaz.
            _turnoverAt = _t[0].LostAt = _t[1].LostAt = -1e9;
            _pressBrokenTeam = -1;
            if (kind != Restart.KickOff) wait += 1.5;   // duran topta vurucu topun başında 1,5 sn daha bekler (diziliş görülür, vuruş aceleye gelmez)
            if (kind == Restart.FreeKick && L - Gx(team, x) < 30) wait = Math.Max(wait, _c.MatchSetPieceSetupSec);   // kale çizgisine 30 m içindeki serbest vuruş: baraj kurulur, adamlar paylaşılır, hücum yerini alır — kornerle aynı kurulum süresi
            double twR = Tw(team);
            double twX = Math.Max(0, twR - 0.5) * 2 * _c.MatchTimeWasteRestart, travel = wait;   // travel: topun noktaya gelişi oyalanmayla uzamaz (top yerine konur, vurucu bekler)
            _keeperDelayFrom = _keeperDelayEnd = _goalWaitEnd = _wasteFrom = _wasteUntil = -1;
            _restartDelay = Math.Max(0, wait * twX);
            double baseWait = wait;
            wait *= 1 + twX - 0.25 * Math.Max(0, 0.5 - twR) * 2;   // zaman geçirme: duran top beklemesi × (1 + MatchTimeWasteRestart) (More often) … ×0,75 (etkin değer 0: geride acele; Never 0,5 — nötr)
            if (kind == Restart.GoalKick)
            {   // kale vuruşu: top noktaya konup kaleci başına gelince MatchGoalKickHold sn hazırlanır, sonra vurur (hemen vurmaz); zaman geçirmenin fazlası bu hazırlıktan SONRA gelir (penceresi o an kurulur)
                _gkHold = Range(_c.MatchGoalKickHold, 4.3); _gkExtra = Math.Max(0, wait - baseWait) + DeadTime(kind); _gkReadyAt = -1; wait = baseWait;
            }
            else { wait += DeadTime(kind); if (wait > baseWait + 0.05) { _wasteFrom = _tm + baseWait; _wasteUntil = _tm + wait; } }   // zaman geçirmeyle uzayan kısım ve duran topun gerçek süresi (DeadTime): ekranda hızlı sarılır (SimFrame.Waste)
            _stop++;   // Her gerçek yeniden başlatma kendi değişiklik penceresidir.
            _restart = kind; _restartTeam = team; _restartX = x; _restartY = y; _restartAt = _tm + wait; _b.LastTeam = team;
            // yol: korner / kale vuruşunda top sahadaysa önce kale çizgisinin dışına (direğin yanından), sonra noktaya; taç ve başlama vuruşunda doğrudan
            _deadPath.Clear(); _deadPath.Add((_tm, fx, fy));
            double tEnd = _tm + Math.Max(0.6, Math.Min(wait, travel) - 0.8); _deadEnd = tEnd;
            if ((kind == Restart.Corner || kind == Restart.GoalKick) && fx >= 0 && fx <= L)
            {
                bool rightGoal = kind == Restart.Corner ? x > L / 2 : x > L / 2;
                double ox = rightGoal ? L + 1.5 : -1.5, oy = fy < 34 ? Math.Min(fy, GoalY0 - 1.5) : Math.Max(fy, GoalY1 + 1.5);
                _deadPath.Add((_tm + 0.6, ox, oy));
            }
            _deadPath.Add((tEnd, x, y));

            DbgRestart[(int)kind]++;
            if (kind == Restart.Corner) { _t[team].Stats.Corners++; Emit(MatchEventType.Corner, team, lane: LaneOf(team, y), phase: MatchPhase.Create, text: $"Corner to {_t[team].In.Name}"); }
            PrepareTaker(team, x, y, kind);
            if (_chain == null || _chain.Team != team) StartChain(team);
            ArrangeRestart(team, x, y, kind);
            if (kind == Restart.Penalty) BeginPenalty(team, fx, fy);
        }

        private void PrepareTaker(int team, double x, double y, Restart kind)
        {
            // vuruşu yapan: menajerin duran top listesinde sahadaki ilk oyuncu (ListedTaker — penaltı, korner, kaleye MatchFreeKickFarDist m'den yakın serbest vuruş); liste yoksa kornerde sahadaki en iyi korner bileşiği (uzaklığa bakılmaz: kornerci bellidir, bayrağa o gider — karar),
            // serbest vuruşta en iyi serbest vuruş, yoksa en yakın
            var t = _t[team];
            double fkW = kind == Restart.FreeKick && Dist(Gx(team, x), Gy(team, y), L, 34) < _c.MatchFreeKickFarDist ? 0.3 : 0.6;   // kaleye 42 m içindeki serbest vuruşta uzmanlık için 30 m'den gelinir (puan başına 3,3 m), uzakta yakındaki alır
            _taker = ListedTaker(t, kind, x, y) ?? (kind == Restart.Corner ? (t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.Corner]).FirstOrDefault() ?? t.Pitch.Where(p => !p.Gk).OrderBy(p => Dist(p.X, p.Y, x, y)).FirstOrDefault())
                   : kind == Restart.FreeKick ? t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.FreeKick] - Dist(p.X, p.Y, x, y) * fkW).FirstOrDefault()
                   : kind == Restart.Penalty ? t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.Penalty]).FirstOrDefault()
                   : kind == Restart.GoalKick ? t.Gk
                   : t.Pitch.Where(p => !p.Gk).OrderBy(p => Dist(p.X, p.Y, x, y)).FirstOrDefault());
            if (_taker == null) _taker = t.Pitch.FirstOrDefault();
            // taç: atıcıya en yakın iki saha oyuncusu topa gelir (Behave: biri 8 m ileride 4 m içeride, biri 6 m geride 5 m içeride) — atışın adresi olur; yorum satırı yok (maçta ~40 taç)
            _throwMates.Clear();
            if (kind == Restart.ThrowIn) { foreach (var m in t.Pitch.Where(p => !p.Gk && p != _taker).OrderBy(p => Dist(p.X, p.Y, x, y)).Take(2)) _throwMates.Add(m); if (_taker != null) _taker.OutsideUntil = _restartAt + 6.0; }   // atıcı beklerken de çizginin dışına geçebilir
        }

        private void ArrangeRestart(int team, double x, double y, Restart kind)
        {
            // BARAJ (serbest vuruş; karar: yere göre 2–4 kişi yeter, kalan savunmacılar adam tutar): doğrudan vuruş menzilinde (kaleye 30 m, orta çizgiden 18 m içinde) ortada ve yakında (25 m, ±10 m) MatchWallCentral,
            // menzilin kalanında MatchWallShot; ortanın açılacağı yerlerde (kenar ya da 30–38 m) MatchWallWide, 38–46 m'de MatchWallFar; daha uzakta yok. Topun 9,15 m kale tarafında, top–kale ortası doğrusuna dik,
            // omuz omuza — baraj noktasına en yakın saha oyuncuları, sıradaki yerlerini bulundukları yana göre alır (birbirinin önünden geçmezler: baraj hemen sıraya girer).
            _wall.Clear(); _spHoldTeam = -1;
            foreach (var q in _all) { q.SpMark = null; q.SpUp = false; q.SpPost = false; q.SpBack = false; q.SpZone = -1; }
            if (kind == Restart.FreeKick)
            {
                double fxg = Gx(team, x), fyg = Gy(team, y), dg = Dist(fxg, fyg, L, 34);
                bool shotRange = dg < 30 && Math.Abs(fyg - 34) < 18;
                int n = shotRange ? (dg < 25 && Math.Abs(fyg - 34) < 10 ? _c.MatchWallCentral : _c.MatchWallShot) : dg < 38 ? _c.MatchWallWide : dg < 46 ? _c.MatchWallFar : 0;
                if (n > 0)
                {
                    double gxG = team == 0 ? L : 0, ux = gxG - x, uy = 34 - y, ul = Math.Sqrt(ux * ux + uy * uy); if (ul < 0.1) { ux = team == 0 ? 1 : -1; uy = 0; ul = 1; }
                    _wallX = x + ux / ul * 9.15; _wallY = y + uy / ul * 9.15; _wallPX = -uy / ul; _wallPY = ux / ul;
                    // sıra saha içinde kalır: uç yerler çizgilerin dışına taşıyorsa (kale çizgisi / taç dibindeki serbest vuruş) baraj kendi çizgisi boyunca içeri kayar — üyeler üst üste binmez
                    double half = (n - 1) / 2.0 * WallGap + 0.5, lo = -1e9, hi = 1e9;
                    if (Math.Abs(_wallPX) > 1e-6) { double a = -_wallX / _wallPX, b = (L - _wallX) / _wallPX; lo = Math.Max(lo, Math.Min(a, b)); hi = Math.Min(hi, Math.Max(a, b)); }
                    if (Math.Abs(_wallPY) > 1e-6) { double a = -_wallY / _wallPY, b = (W - _wallY) / _wallPY; lo = Math.Max(lo, Math.Min(a, b)); hi = Math.Min(hi, Math.Max(a, b)); }
                    double slide = lo + half > hi - half ? (lo + hi) / 2 : Clamp(0, lo + half, hi - half);
                    _wallX += _wallPX * slide; _wallY += _wallPY * slide;
                    foreach (var d in _t[1 - team].Pitch.Where(d => !d.Gk).OrderBy(d => Dist(d.X, d.Y, _wallX, _wallY)).Take(n).OrderBy(d => (d.X - _wallX) * _wallPX + (d.Y - _wallY) * _wallPY).ThenBy(d => d.Idx)) _wall.Add(d);
                }
            }
            if (kind == Restart.Corner || kind == Restart.FreeKick) SetPieceMarks(team, x, y, kind);
        }

        // =====================================================================
        // Penaltı kurulumu
        // =====================================================================
        /// <summary>Ceza sahası çevresindeki yerler, penaltı noktasına göre (hücum bakışı: dx geriye eksi, dy yana; m). Ön sıra: ceza yayının 0,9 m dışında beş yer (0°, ±20°, ±40° — nokta 9,15 m) ve ceza sahası çizgisinin
        /// 0,9 m dışında, yayın iki yanında dörder yer (3 m arayla). Arka sıra (ön sıra dolunca): yayın 3,5 m dışında dört, çizginin 3,5 m dışında altı yer. Komşu yerler en az 3 m ayrık (takım arkadaşları 2,2 m'den yakın duramaz).</summary>
        private static readonly (double dx, double dy, bool back)[] PenaltySpots =
        {
            (-10.05, 0, false), (-9.44, 3.44, false), (-9.44, -3.44, false), (-7.70, 6.46, false), (-7.70, -6.46, false),
            (-6.4, 9.5, false), (-6.4, -9.5, false), (-6.4, 12.5, false), (-6.4, -12.5, false), (-6.4, 15.5, false), (-6.4, -15.5, false), (-6.4, 18.5, false), (-6.4, -18.5, false),
            (-12.46, 2.20, true), (-12.46, -2.20, true), (-10.96, 6.33, true), (-10.96, -6.33, true),
            (-9.0, 11.0, true), (-9.0, -11.0, true), (-9.0, 14.0, true), (-9.0, -14.0, true), (-9.0, 17.0, true), (-9.0, -17.0, true),
        };
        private const double PenaltyBackCost = 6.0;   // arka sıradaki yer ön sıradakinden bu kadar metre "uzak" sayılır (ön sıra önce dolar)

        /// <summary>Ceza sahası çevresine dizilenler: vuran takımın ileri oyuncuları ve orta sahası (satır ≤ 2), savunan takımın forvetleri dışındaki saha oyuncuları (satır ≥ 1). Ötekiler geride kalır (PenaltyGuard).</summary>
        private static bool PenaltyLines(PS p, int attTeam) => !p.Gk && (p.Team == attTeam ? p.Row <= 2 : p.Row >= 1);

        /// <summary>Geride kalanların yeri (genel koordinat): vuran takımın ön liberosu ceza sahasının 14 m gerisinde, bekleri ve stoperleri orta çizginin önünde (kontra emniyeti), kalecisi kendi ceza sahasının önünde;
        /// savunan takımın forvetleri orta çizginin kendi tarafında (kontra adresi).</summary>
        private (double x, double y, bool slot) PenaltyGuard(PS p, int attTeam)
        {
            double tx, ty;
            if (p.Gk) { tx = 18; ty = 34; }
            else if (p.Team == attTeam) { bool wide = p.Col == 0 || p.Col == 4; tx = p.Row == 3 ? 74 : wide ? 64 : 57; ty = 34 + (p.HY - 34) * (p.Row == 3 ? 0.5 : 0.8); }
            else { tx = 42; ty = 34 + (p.HY - 34) * 0.6; }
            return (Gx(p.Team, tx), Gy(p.Team, ty), false);
        }

        /// <summary>Oyuncuya yer: dizilenlerdense en yakın boş yer (arka sıra PenaltyBackCost m uzak sayılır), yer kalmadıysa ya da geride kalanlardansa emniyet yeri. Kurulum sürerken oyuna giren oyuncu da buradan yer alır.</summary>
        private (double x, double y, bool slot) PenaltyPlace(PS p)
        {
            if (PenaltyLines(p, _restartTeam))
            {
                int bs = -1; double best = double.MaxValue;
                for (int s = 0; s < _penSlots.Count; s++)
                {
                    if (_penUsed[s]) continue;
                    double c = Dist(p.X, p.Y, _penSlots[s].x, _penSlots[s].y) + (_penSlots[s].back ? PenaltyBackCost : 0);
                    if (c < best) { best = c; bs = s; }
                }
                if (bs >= 0) { _penUsed[bs] = true; return (_penSlots[bs].x, _penSlots[bs].y, true); }
            }
            return PenaltyGuard(p, _restartTeam);
        }

        /// <summary>Penaltı verildi (SetRestart): olay yazılır ("Penalty to …" — takım = penaltıyı kazanan, oyuncu = vurucu, öteki = faulü yapan; maç ekranının PENALTY afişi), düdük sonrası duraksama, işaretteki bekleme
        /// ve gerilme mesafesi çekilir (MatchPenaltyHold / Pause / RunUp), top duraksamadan sonra MatchPenaltyBallTime sn'de noktaya taşınır, dizilenlere yer dağıtılır: her adımda birbirine en yakın (oyuncu, boş yer) çifti
        /// eşlenir — yakındaki yakın yeri alır, kimse sahayı boydan boya geçmez.</summary>
        private void BeginPenalty(int team, double fx, double fy)
        {
            _penState = 0; _penStateAt = _tm; _penTaker = _taker; _penGoAt = 0;
            _penHoldUntil = _tm + Between(_c.MatchPenaltyHold); _penPause = Between(_c.MatchPenaltyPause); _penRunUp = Between(_c.MatchPenaltyRunUp);
            _deadPath.Clear(); _deadPath.Add((_tm, fx, fy)); _deadPath.Add((_penHoldUntil, fx, fy)); _deadPath.Add((_penHoldUntil + Math.Max(0.5, _c.MatchPenaltyBallTime), _restartX, _restartY));
            Emit(MatchEventType.Penalty, team, lane: Lane.Centre, phase: MatchPhase.Create, player: _taker?.P.Id ?? -1, other: _penFouler?.P.Id ?? -1,
                text: _taker != null ? $"Penalty to {_t[team].In.Name}! {Surname(_taker.P.Name)} to take it" : $"Penalty to {_t[team].In.Name}!");
            _penSlots.Clear(); _penUsed.Clear(); _penPos.Clear();
            foreach (var sp in PenaltySpots) { _penSlots.Add((Gx(team, 94 + sp.dx), Gy(team, 34 + sp.dy), sp.back)); _penUsed.Add(false); }
            var cand = new List<PS>(22);
            foreach (var t in _t) foreach (var p in t.Pitch) if (p != _taker && PenaltyLines(p, team)) cand.Add(p);
            while (cand.Count > 0)
            {
                int bi = -1, bs = -1; double best = double.MaxValue;
                for (int i = 0; i < cand.Count; i++)
                    for (int s = 0; s < _penSlots.Count; s++)
                    {
                        if (_penUsed[s]) continue;
                        double c = Dist(cand[i].X, cand[i].Y, _penSlots[s].x, _penSlots[s].y) + (_penSlots[s].back ? PenaltyBackCost : 0);
                        if (c < best) { best = c; bi = i; bs = s; }
                    }
                if (bi < 0) break;   // yer kalmadı: kalanlar emniyet yerine (PenaltyBehave → PenaltyPlace)
                _penUsed[bs] = true; _penPos[cand[bi]] = (_penSlots[bs].x, _penSlots[bs].y, true); cand.RemoveAt(bi);
            }
        }

        /// <summary>Aralıktan kura: { alt, üst } (tek değer verilmişse o).</summary>
        private double Between(double[] range) => range == null || range.Length == 0 ? 0 : range.Length == 1 ? range[0] : range[0] + Rnd() * Math.Max(0, range[1] - range[0]);

        /// <summary>Nokta penaltıda yasak bölgede mi: ceza sahasının içi ya da penaltı noktasının 9,15 m içi (vuran takımın hücum yönüne göre).</summary>
        private bool InPenaltyZone(double x, double y)
        {
            double ax = Gx(_restartTeam, x), ay = Gy(_restartTeam, y);
            return ax > 88.5 && Math.Abs(ay - 34) < 20.16 || Dist(ax, ay, 94, 34) < 9.15;
        }

        /// <summary>Diziliş tamam mı: vurucu ve savunan kaleci dışında yasak bölgede kimse yok, dizilenler yerlerinin 2 m içinde, kaleci çizgisinde.</summary>
        private bool PenaltyReady()
        {
            foreach (var t in _t)
                foreach (var p in t.Pitch)
                {
                    if (p == _taker) continue;
                    if (p.Gk && p.Team != _restartTeam) { if (Dist(p.X, p.Y, Gx(p.Team, 0.6), Gy(p.Team, 34)) > 1.5) return false; continue; }
                    if (InPenaltyZone(p.X, p.Y)) return false;
                    if (_penPos.TryGetValue(p, out var pos) && pos.slot && Dist(p.X, p.Y, pos.x, pos.y) > 2.0) return false;
                }
            return true;
        }

        /// <summary>Penaltının akışı (ölü top adımı): 0 düdük sonrası duraksama (herkes olduğu yerde) → 1 herkes yerine yürür, vurucu topun başına gelir (diziliş tamamlanınca, en geç MatchPenaltySetupMax sn sonra) →
        /// 2 vurucu MatchPenaltyRunUp m gerilir → 3 işarette MatchPenaltyPause sn bekler → 4 topa koşar ve vurur. Vurucu oyundan çıkarsa (sakatlık) topa en yakın arkadaşı alır, akış topa gelişten yeniden başlar.</summary>
        private void PenaltyTick()
        {
            DeadBallTravel();
            var att = _t[_restartTeam];
            if (_taker == null || !_taker.OnPitch) _taker = ListedTaker(att, Restart.Penalty, _restartX, _restartY) ?? NearestTaker(att);
            if (_taker != _penTaker) { _penTaker = _taker; if (_penState > 1) { _penState = 1; _penStateAt = _tm; } }
            if (_taker == null) { ExecuteRestart(); return; }
            double back = _restartTeam == 0 ? -1 : 1, since = _tm - _penStateAt;
            switch (_penState)
            {
                case 0:
                    if (_tm >= _penHoldUntil) { _penState = 1; _penStateAt = _tm; }
                    break;
                case 1:
                {
                    bool atBall = Dist(_taker.X, _taker.Y, _restartX + back * 1.0, _restartY) < 1.0, ballThere = since >= Math.Max(0.5, _c.MatchPenaltyBallTime);
                    if (atBall && ballThere && (PenaltyReady() || since >= _c.MatchPenaltySetupMax) || since >= _c.MatchPenaltySetupMax + 8.0) { _penState = 2; _penStateAt = _tm; }
                    break;
                }
                case 2:
                    PenaltyMark(out double mx, out double my);
                    if (Dist(_taker.X, _taker.Y, mx, my) < 0.4 || since >= 5.0) { _penState = 3; _penStateAt = _tm; _penGoAt = _tm + _penPause; }
                    break;
                case 3:
                    if (_tm >= _penGoAt) { _penState = 4; _penStateAt = _tm; }
                    break;
                default:
                    if (Dist(_taker.X, _taker.Y, _restartX + back * 0.8, _restartY) < 0.9 || since >= 3.0) ExecuteRestart();
                    break;
            }
        }

        /// <summary>Vurucunun gerildiği işaret: topun MatchPenaltyRunUp m gerisinde, 1,2 m yanda (oyuncuya göre sol / sağ — herkes aynı açıdan gelmez).</summary>
        private void PenaltyMark(out double x, out double y)
        {
            double back = _restartTeam == 0 ? -1 : 1, side = _taker != null && _taker.Idx % 2 == 0 ? 1 : -1;
            x = _restartX + back * _penRunUp; y = _restartY + side * 1.2;
        }

        /// <summary>Penaltıda herkesin hedefi (Behave yerine): duraksamada olduğu yer; vurucu akışın adımına göre topun başı / işaret / top; savunan kaleci çizgisinin ortası; ötekiler kendi yerleri (PenaltyPlace).
        /// Hız Move'da: yürüyüş (MatchPenaltyWalkPace), uzaktan gelen hafif koşu (MatchPenaltyJogPace), vurucunun son koşusu MatchPenaltyRunPace.</summary>
        private void PenaltyBehave()
        {
            int at = _restartTeam; double back = at == 0 ? -1 : 1; bool hold = _penState == 0;
            foreach (var t in _t)
                foreach (var p in t.Pitch)
                {
                    p.Sprint = false; p.Chase = true; p.Pressing = false; p.CoverMode = false; p.Carrying = false;
                    double gx, gy;
                    if (hold) { gx = p.X; gy = p.Y; }
                    else if (p == _taker)
                    {
                        if (_penState == 2 || _penState == 3) PenaltyMark(out gx, out gy);
                        else { gx = _restartX + back * (_penState >= 4 ? 0.8 : 1.0); gy = _restartY; }
                    }
                    else if (p.Gk && t.Index != at) { gx = Gx(t.Index, 0.6); gy = Gy(t.Index, 34); }
                    else
                    {
                        if (!_penPos.TryGetValue(p, out var pos)) { pos = PenaltyPlace(p); _penPos[p] = pos; }
                        gx = pos.x; gy = pos.y;
                    }
                    p.TX = gx; p.TY = gy;
                }
        }
        private readonly List<PS> _wall = new List<PS>(); private double _wallX, _wallY, _wallPX, _wallPY;   // baraj: üyeler, merkez (genel koordinat), dik yön
        private const double WallGap = 1.3;   // barajda iki üyenin arası (omuz omuza), m

        private void SetKickOff(int team, bool shape = true)
        {
            SetRestart(Restart.KickOff, team, L / 2, W / 2, 3.0);
            _taker = KickOffTaker(team);
            if (shape) foreach (var t in _t) KickOffShape(t, t.Index == team);
            foreach (var t in _t) foreach (var p in t.Pitch) { p.X = Gx(t.Index, p.KX); p.Y = Gy(t.Index, p.KY); p.TX = p.X; p.TY = p.Y; p.VX = p.VY = 0; }
            _scorer = null;
        }

        /// <summary>MENAJERİN DURAN TOP LİSTESİ (Squad › Set Pieces; MatchTeamInput.SetPieces): penaltıda, kornerde ve kaleye MatchFreeKickFarDist m'den yakın serbest vuruşta listedeki sırayla sahadaki ilk oyuncu
        /// (kaleci de olabilir). Liste yoksa, boşsa ya da listeden sahada kimse yoksa null — motor kendi seçer. Kura çekmez (listesiz takımın maçı aynı kalır).</summary>
        private PS ListedTaker(TS t, Restart kind, double x, double y)
        {
            var lists = t.In.SetPieces; if (lists == null) return null;
            int k = kind == Restart.Penalty ? (int)SetPieceKind.Penalty : kind == Restart.FreeKick ? (int)SetPieceKind.FreeKick : kind == Restart.Corner ? (int)SetPieceKind.Corner : -1;
            if (k < 0 || k >= lists.Length || lists[k] == null || lists[k].Length == 0) return null;
            if (kind == Restart.FreeKick && Dist(Gx(t.Index, x), Gy(t.Index, y), L, 34) >= _c.MatchFreeKickFarDist) return null;   // uzak serbest vuruş: topa en yakın (oyun çabuk başlar)
            foreach (int id in lists[k]) foreach (var p in t.Pitch) if (p.P.Id == id && p.OnPitch) return p;
            return null;
        }

        /// <summary>Bekleyen duran topun vurucusu düşünce (değişiklik, kırmızı): topa en yakın saha oyuncusu; kale vuruşunda kaleci; kimse yoksa listenin ilki.</summary>
        private PS NearestTaker(TS t) => _restart == Restart.GoalKick && t.Gk != null && t.Gk.OnPitch ? t.Gk
            : t.Pitch.Where(p => !p.Gk).OrderBy(p => Dist(p.X, p.Y, _restartX, _restartY)).FirstOrDefault() ?? t.Pitch.FirstOrDefault();

        private PS KickOffTaker(int team) => _t[team].Pitch.Where(p => !p.Gk).OrderBy(p => p.Row).ThenBy(p => Math.Abs(p.Col - 2)).FirstOrDefault();

        /// <summary>Gol sonrası santraya dönüş: sevinç biter, diziliş kurulur, herkes yerine yürür / koşar (Behave: kickOff hedefi), top 5 sn'de ağdan santra noktasına taşınır. Herkes 1,5 m içine gelince (en geç 20 sn) SetKickOff aynı dizilişle başlatır.</summary>
        private void BeginKickOffWalk(int team)
        {
            _kickOffWalk = true; _walkUntil = _tm + 20.0; _scorer = null;
            _taker = KickOffTaker(team);
            foreach (var t in _t) KickOffShape(t, t.Index == team);
            _deadPath.Clear(); _deadPath.Add((_tm, _b.X, _b.Y)); _deadPath.Add((_tm + 5.0, L / 2, W / 2));
        }

        /// <summary>Başlama vuruşu dizilişi (FM düzeni; takım bakışı, orta çizgi x = 50). Vuran takım: forvet santra noktasında; diğer forvet, hücum ortası, orta saha ve ön libero santra yuvarlağının kenarında 6,5–8 m geride
        /// (tek merkez oyuncu vuranın tam arkasına değil çaprazına); kanatlar orta çizgide 21 m açıkta; bekler 14 m geride açıkta; stoperler 19,5 m geride. Karşı takım: iki forvet yuvarlağın kenarında (2,5 m geride, ±9 m), tek forvet
        /// yuvarlağın önünde (9,5 m geride, ortada); hücum ortası 10 m (tek forvetin arkasındaysa 13,5 m), orta saha 11,5 m, ön libero 14 m; kanat ve kanat bekleri 13 m geride 21 m açıkta, dörtlü savunmanın bekleri 17 m geride 18 m açıkta,
        /// stoperler 19 m geride (ikili ±7 m, üçlü ±12 m). Kaleci ceza noktası civarında (vuran 12 m, karşı 9 m). Takım arkadaşları en az 4 m ayrık (gerekirse derin olan geriye alınır); karşı takımda kimse yuvarlağın içine girmez.</summary>
        private void KickOffShape(TS t, bool kicking)
        {
            var list = t.Pitch.OrderBy(p => p.Row).ThenBy(p => Math.Abs(p.HY - 34)).ToList();
            foreach (var p in list) { p.KX = 0; p.KY = 0; }
            // her santra biraz farklı: oyuncu başına yer sapması (derinlik σ 1,2 m, yan σ 1,5 m; vurucu ve kaleci hariç), vuran takımda yarı yarıya ikinci bir oyuncu (en yakın ileri oyuncu) vurucunun yanında durur
            PS second = kicking && Rnd() < 0.5 ? t.Pitch.Where(q => q != _taker && !q.Gk && q.Row <= 1 && q.Col != 0 && q.Col != 4).OrderBy(q => q.Row).ThenBy(q => Math.Abs(q.HY - 34)).FirstOrDefault() : null;
            double secondSide = Rnd() < 0.5 ? 1 : -1;
            foreach (var p in list)
            {
                double dy = p.HY - 34, depth, lat; bool wide = p.Col == 0 || p.Col == 4;
                int inner = t.Pitch.Count(q => q.Row == p.Row && q.Col != 0 && q.Col != 4);
                if (p.Gk) { depth = L / 2 - (kicking ? 12 : 9); lat = 0; }
                else if (kicking && p == _taker) { depth = 0.8; lat = 0; }
                else if (kicking && p == second) { depth = 1.2; lat = secondSide * 2.2; }
                else if (kicking)
                {
                    if (wide) { depth = p.Row <= 1 ? 1.0 : p.Row == 2 ? 5 : 14; lat = dy * 0.84; }
                    else
                    {
                        switch (p.Row) { case 0: depth = 7; lat = dy * 0.55; break; case 1: depth = 7.5; lat = dy * 0.8; break; case 2: depth = 8; lat = dy * 0.8; break; case 3: depth = 6.5; lat = dy * 0.8; break; default: depth = 19.5; lat = dy * 0.65; break; }
                        if (Math.Abs(lat) < 1 && p.Row <= 3) lat = p.Row % 2 == 0 ? 5 : -5;
                    }
                }
                else
                {
                    bool loneSt = t.Pitch.Count(q => q.Row == 0) == 1;
                    if (wide) { depth = p.Row >= 4 ? 17 : 13; lat = dy * (p.Row >= 4 ? 0.72 : 0.84); }
                    else switch (p.Row)
                    {
                        case 0: if (inner == 1) { depth = 9.5; lat = 0; } else { depth = 2.5; lat = dy * 0.84; } break;
                        case 1: depth = loneSt ? 13.5 : 10; lat = dy * 0.8; break;
                        case 2: depth = 11.5; lat = dy * 0.8; break;
                        case 3: depth = 14; lat = dy * 0.8; break;
                        default: depth = 19; lat = dy * 0.65; break;
                    }
                }
                if (!p.Gk && p != _taker && p != second) { depth += Clamp(Gauss() * 1.2, -2.5, 2.5); lat += Clamp(Gauss() * 1.5, -3.0, 3.0); }
                double x = L / 2 - depth, y = Clamp(34 + lat, 2, W - 2);
                for (int k = 0; k < 12; k++)
                {
                    bool clash = false;
                    foreach (var q in list) { if (q == p || q.KX == 0 && q.KY == 0) continue; if (Dist(x, y, q.KX, q.KY) < (p == second || q == second ? 2.0 : 4.0)) { clash = true; break; } }
                    if (!kicking && !p.Gk && Dist(x, y, L / 2, 34) < 9.4) clash = true;
                    if (!clash) break;
                    x -= 1.0;
                }
                p.KX = x; p.KY = y;
            }
            foreach (var p in list) { if (p.KX > L / 2 - 0.8) p.KX = L / 2 - 0.8; }
        }

        // İnsan ve AI için aynı kural. Skor taktiği doğrudan değiştirmez.
        // Zaman geçirme de sahaya ulaşmış talimattan ve mentaliteden gelir.
        private double Tw(int ti) => _t[ti].D.TimeWaste;

        // Aynı destek noktaları hem koşuyu hem rakibin markajını yönlendirir.
        // Az oyuncuyla oynarken en az bir ceza alanı koşucusu kalsın.
        private PS _nearCorner, _edgeCorner;
        private void CornerSupport(TS t, double y)
        {
            int near = Gy(t.Index, y) < 34 ? 0 : 4;
            var options = t.Pitch.Where(p => !p.Gk && p != _taker && p.Row <= 2).ToList();
            // KISA KORNER ADRESİ HER KORNERDE ÇIKMAZ (karar): köşeye yaklaşan oyuncu kornerlerin MatchCornerShortChance kadarında vardır (kura korner başına bir kez);
            // ötekilerde o oyuncu da ceza sahasına girer, savunmadan da kimse köşeye çıkmaz.
            bool shortOn = Rnd() < _c.MatchCornerShortChance;
            _nearCorner = options.Count < 2 || !shortOn ? null : options.Where(p => p.Row > 0)
                .OrderBy(p => Math.Abs(p.Col - near)).ThenByDescending(p => p.Comp[(int)Comp.Create])
                .ThenBy(p => p.Idx).FirstOrDefault();
            _edgeCorner = options.Count < 3 ? null : options.Where(p => p != _nearCorner && p.Row > 0)
                .OrderByDescending(p => p.Comp[(int)Comp.LongShot] + p.Comp[(int)Comp.BuildUp])
                .ThenBy(p => p.Idx).FirstOrDefault();
        }

        // Olasılıklar yalnız vuruş seçimine aittir. İsabet, topun uçuşu,
        // savunma müdahalesi ve ilk kontrol normal motor tarafından çözülür.
        private void TakeSetPiece(PS h, bool corner)
        {
            var opp = _t[1 - h.Team];
            int ti = h.Team;
            double x = Gx(ti, h.X), lateral = Math.Abs(h.Y - 34), distance = Dist(x, lateral, L, 0);
            if (!corner && distance >= _c.MatchFreeKickFarDist)
            {
                h.NextDecision = _tm; h.MustPass = true; return;
            }
            double shot = 0, high = 0, shortBall = 0, edge = 0;
            PS runner = null, support = null, outlet = null, shortMan = null;
            bool lift = false;
            if (!corner && !_indirect && distance < 30 && lateral < 18)
            {
                // Yakın ve merkezde daha geniş açı. Yerine ulaşmamış baraj
                // oyuncularını şut koridorunu kapatmış kabul etme.
                double angle = Clamp((L - x) / Math.Max(1, distance), 0, 1);
                double range = Clamp((32 - distance) / 13, 0, 1);
                double skill = Clamp((h.Comp[(int)Comp.FreeKick] - 4) / 15, 0, 1);
                int screen = 0;
                foreach (var d in _wall)
                    if (d.OnPitch && Dist(d.X, d.Y, _wallX, _wallY) <= 3.5) screen++;
                shot = (0.12 + 3.4 * skill * skill) * (0.18 + range) * angle * angle / (1 + 0.18 * screen);
            }

            double line = corner ? L : Math.Max(Gx(ti, _b.X), OffsideLine(ti));
            double delivery = Clamp(h.Comp[(int)(corner ? Comp.Corner : Comp.Cross)] / 20, 0, 1);
            foreach (var p in h.Own.Pitch)
            {
                if (p == h || p.Gk) continue;
                double px = Gx(ti, p.X), side = Math.Abs(p.Y - 34);
                if (px > line) continue;
                double d = Dist(h, p);
                if (px >= 83 && side <= 15 && d > 5)
                {
                    var meet = CrossMeet(h, p, false);
                    var marker = NearestOutfield(opp.Index, meet.x, meet.y, 5);
                    double air = marker == null ? 0.9 : AerialChance(p, marker, meet.x, meet.y, meet.time, 0.60);
                    double heading = Clamp(p.Comp[(int)Comp.Heading] / 20, 0, 1);
                    double quality = (0.22 + air) * (0.28 + 1.5 * heading * heading) * meet.fit
                        * (0.45 + delivery) * (0.5 + h.Own.D.CrossFreq);
                    if (opp.Gk != null && KeeperReady(opp.Gk))
                        quality *= 1 - 0.6 * Clamp((7 - Dist(opp.Gk.X, opp.Gk.Y, meet.x, meet.y)) / 5, 0, 1);
                    if (quality > high) { high = quality; runner = p; }
                }

                bool near = d >= 4 && d <= 18 && (!corner || side > 19);
                bool top = px >= 76 && px < 88 && side <= 15 && d >= 5 && d <= 40;
                if (!near && !top) continue;
                double room = PredictedRoom(opp, p.X, p.Y, d / GroundSpeed(h, d));
                if (room <= 1.5) continue;
                double lane = LaneOpen(h, p, opp, false);
                // Yay boşsa yerden kapalı koridorun üzerinden, yüksek pasla da ulaşılabilir.
                double loft = top && !near ? LaneOpen(h, p, opp, true) * (0.3 + 0.35 * delivery) : 0;
                bool chip = loft > lane;
                lane = Math.Max(lane, loft);
                if (lane <= 0) continue;
                if (corner && near && p == _nearCorner) shortMan = p;   // kısa korner adresi yerinde ve pas yolu açık
                double open = lane * Clamp((room - 1.5) / 4, 0, 1);
                double build = Clamp(p.Comp[(int)Comp.BuildUp] / 20, 0, 1);
                double value = open * (1.1 - 0.55 * h.Own.D.Direct) * (0.45 + build);
                if (near && value > shortBall) { shortBall = value; support = p; }
                if (top && !near)
                {
                    value *= 0.30 + 0.7 * Clamp(p.Comp[(int)Comp.LongShot] / 20, 0, 1);
                    if (value > edge) { edge = value; outlet = p; lift = chip; }
                }
            }

            // KISA KORNER KULLANILIR (karar): vurucunun yanına adam geldiyse korner de öyle kullanılır — adres yerindeyse ve pas yolu açıksa top ona verilir (MatchCornerShortPlay olasılıkla), oyun paslaşarak sürer.
            if (shortMan != null && Rnd() < _c.MatchCornerShortPlay) { RestartPass(h, shortMan, true); return; }
            // CEZA SAHASI ÇEVRESİNDEKİ SERBEST VURUŞ ORTALANIR — karar (MatchFreeKickPlay): kaleye yakın serbest vuruşta şut ya da orta seçeneği varken yandaki arkadaşa kısa pasın ağırlığı × [0],
            // ceza yayındaki arkadaşa pasın ağırlığı × [1] — vuruş ceza sahasına gider, geriye kısa pas seyrektir. Kornere uygulanmaz. [0] = [1] = 1: kapalı.
            if (!corner && (high > 0 || shot > 0)) { shortBall *= _c.MatchFreeKickPlay[0]; edge *= _c.MatchFreeKickPlay[1]; }
            double sum = shot + high + shortBall + edge;
            if (sum <= 0)
            {
                // Dolu koridor veya eksik kadro: gerçek bir takım arkadaşına
                // geri dön. Uygun alıcı yoksa olağan pas kararını bekle.
                var back = h.Own.Pitch.Where(p => p != h && Gx(ti, p.X) <= line)
                    .OrderBy(p => Dist(h, p) + (p.Gk ? L : 0)).ThenBy(p => p.Idx).FirstOrDefault();
                if (back == null) { h.NextDecision = _tm; h.MustPass = true; return; }
                RestartPass(h, back, corner);
                return;
            }
            double draw = Rnd() * sum;
            if (draw < shot) { Shoot(h, ChanceType.FreeKick, null); return; }
            if (draw < shot + high) { DeliverCross(h, corner, true, runner); return; }
            bool useShort = draw < shot + high + shortBall;
            RestartPass(h, useShort ? support : outlet, corner, !useShort && lift);
        }

        private void RestartPass(PS h, PS receiver, bool corner, bool lift = false)
        {
            // Kornerin ilk pası da ofsayt istisnasına girer. Sonraki vuruşta
            // normal kurallar geçerli. Serbest vuruşta istisna yok.
            ReleasePass(h, receiver, lift || Dist(h, receiver) > 40, true, corner);
        }

        /// <summary>İKİNCİ DALGA (karar, MatchSetPieceHold): korner ya da yakın serbest vuruş kullanıldıktan sonra ceza yayının önünde bekleyen artan savunmacılar (SpZone — SetPieceMarks) hemen dizilişe dağılmaz;
        /// top rakipteyken ve kalemize [1] m içindeyken, en çok [0] sn yerlerini tutar (vuruş kısa kullanılırsa ceza sahası önü boşalmaz). Top kazanılınca (StartChain), yeni duran topta (ArrangeRestart),
        /// top uzaklaşınca ya da süre dolunca biter. Görev alan (pres, pas okuma, markaj, kademe) oyuncu yerinden çıkar — Behave.</summary>
        private void StartSetPieceHold()
        {
            var sh = _c.MatchSetPieceHold;
            if (sh == null || sh.Length < 2 || sh[0] <= 0) { _spHoldTeam = -1; return; }
            _spHoldTeam = 1 - _restartTeam; _spHoldUntil = _tm + sh[0];
        }

        private bool SetPieceHold(int team, double bx)
        {
            if (_spHoldTeam != team) return false;
            if (_tm >= _spHoldUntil || bx >= _c.MatchSetPieceHold[1]) { _spHoldTeam = -1; return false; }
            return true;
        }

        private void ExecuteRestart()
        {
            var kind = _restart; var t = _t[_restartTeam];
            if (kind == Restart.KickOff) _halfKick = false;   // ikinci yarı başladı: devre arası aralığı kapandı
            var taker = _taker != null && _taker.OnPitch ? _taker : ListedTaker(t, kind, _restartX, _restartY) ?? NearestTaker(t);   // vurucu sahadan çıktıysa listedeki sıradaki, yoksa topa en yakın saha oyuncusu (kaleci değil — kale vuruşu dışında)
            if (taker == null) { _restart = Restart.None; Loose(_restartX, _restartY, 0, 0, _restartTeam); return; }
            // Zaman geçirmenin bedeli: etkin zaman geçirme 0,5'in üstündeyken her duran topta (başlama vuruşu ve penaltı dışında) vurucu geciktirmeden sarı kart görebilir — MatchDelayYellowPct × (tw − 0,5) × 2 (%); takım başına maçta en çok bir
            if (kind != Restart.KickOff && kind != Restart.Penalty && !t.DelayBooked && _tm >= _cardFrom)   // ilk dakikalarda kart yok
            {
                double twk = Tw(_restartTeam);
                if (twk > 0.5 && Rnd() < _c.MatchDelayYellowPct / 100.0 * (twk - 0.5) * 2)
                {
                    t.DelayBooked = true;
                    if (taker.Rec.Yellow >= 1)
                    {
                        SendOff(t, taker, "Second yellow — red card (delaying the restart)", false);
                        // Aynı duruş devam eder. Köşe sayısı, değişiklik penceresi ve gecikme kartı tekrarlanmaz.
                        _restartAt = _tm + 2.0;
                        _gkReadyAt = -1;
                        _gkExtra = _restartDelay = 0;
                        _wasteFrom = _wasteUntil = -1;
                        PrepareTaker(_restartTeam, _restartX, _restartY, kind);
                        ArrangeRestart(_restartTeam, _restartX, _restartY, kind);
                        return;
                    }
                    else { taker.Rec.Yellow++; t.Stats.Yellows++; taker.Rec.Points -= 0.10; Emit(MatchEventType.YellowCard, t.Index, player: taker.P.Id, text: $"Yellow card: {Surname(taker.P.Name)} — delaying the restart"); }
                }
            }
            _restart = Restart.None;
            if (kind == Restart.ThrowIn) { taker.X = _restartX; taker.Y = _restartY < 34 ? -0.9 : W + 0.9; taker.TX = taker.X; taker.TY = taker.Y; taker.Throwing = true; taker.OutsideUntil = _tm + 1.0; }   // taç: atıcı çizginin 0,9 m dışında, top çizginin üstünde elinde (Move'daki saha sınırı ona uygulanmaz)
            else { taker.X = _restartX + (taker.Team == 0 ? -0.8 : 0.8); taker.Y = Clamp(_restartY, 0.5, W - 0.5); }   // durur: top hücum yönünde önüne konur (koşu yönünde geriye sıçramaz)
            taker.VX = taker.VY = 0;
            taker.GkHands = false;
            _b.X = _restartX; _b.Y = _restartY; _b.State = BallState.Held; _b.Holder = taker; _b.LastTeam = _restartTeam; _deadPath.Clear();
            BeginDelivery(taker, kind == Restart.ThrowIn || _indirect);
            switch (kind)
            {
                case Restart.KickOff:
                {
                    var m = t.Pitch.Where(p => p != taker && !p.Gk).OrderBy(p => Dist(p, taker)).FirstOrDefault();
                    if (m != null) Pass(taker, m, false, true); else taker.NextDecision = _tm;
                    break;
                }
                case Restart.Corner: StartSetPieceHold(); TakeSetPiece(taker, true); break;
                case Restart.Penalty: Shoot(taker, ChanceType.Penalty, null); break;
                case Restart.FreeKick: StartSetPieceHold(); TakeSetPiece(taker, false); break;
                case Restart.ThrowIn: taker.NextDecision = _tm + 0.4; taker.MustPass = true; break;   // taç: 0,4 sn sonra elden atış (ThrowIn — Decide'ın başında)
                default: taker.NextDecision = _tm + 0.5; taker.MustPass = true; if (kind == Restart.GoalKick) _gkKick = taker; break;   // kale vuruşu: pasla başlar (sürüş, bekleme ve şut yok); ofsayt yok (_gkKick)
            }
        }
    }
}
