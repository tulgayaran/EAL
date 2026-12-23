using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // Son net fırsatların etkisi zamanla söner. Zayıf bir uzak şut ya da gol sayacı
        // tek başına yeni bir savunma görevi oluşturmaz.
        private double RecentDanger(PS o) =>
            o.ChanceHeat * Clamp(1 - (_tm - o.LastChanceAt) / 900.0, 0, 1);

        // Maç içinde görülen başarılı paslar. Referanslar bu maça aittir, yeni Begin ile atılır.
        private struct SeenPass
        {
            public PS From, To;
            public int Chain, Lane;
            public double At, Weight;
            public bool Active => From != null && To != null && From.OnPitch && To.OnPitch;
        }

        private static int ThreatLane(int team, double y)
        {
            double local = Gy(team, y);
            return local < 21 ? -1 : local > 47 ? 1 : 0;
        }

        /// <summary>BAĞLANTI PERDESİ (karar): savunan takımın oyuncuları, rakibin son üçlükte TEKRAR EDEN pas bağlantısını (aynı pasçı → aynı alıcı, aynı koridor) görür — burada gözlem yazılır;
        /// duran topta gözden geçirilir (ReviewConnections), alıcı adam almada öne geçer (ConnectionPriority) ve pasçı topu alınca yakındaki boş bir oyuncu pas açısına kayar (ScreenConnection).
        /// Yalnız sahada görülen pasa bakar (rakibin talimatını bilmez), zar çekmez. İKİ TAKIMDA DA işler: yapay zekânın yönettiği takımda ve — MatchScreenHuman > 0 ise — insan menajerin takımında
        /// (oyuncunun sahada gördüğüne tepkisi; menajer talimatı değil). MatchScreenHuman 0: insan takımında kapalı.</summary>
        private void ObserveConnection(PS from, PS to, double startX, double startY)
        {
            if (from == null || from == to || from.Team != to.Team || from.Gk || to.Gk) return;
            var def = _t[1 - to.Team];
            if (def.In.Human && _c.MatchScreenHuman <= 0 || !from.OnPitch || !to.OnPitch) return;
            double x = Gx(to.Team, to.X), gain = x - Gx(to.Team, startX);
            bool inside = x > 76 && Math.Abs(startY - 34) - Math.Abs(to.Y - 34) > 9;
            // Çizgiye açılan bek-kanat verkaçlarında ikinci pas uzun olmayabilir.
            bool flank = x > 72 && gain >= 2 && Math.Abs(to.Y - 34) > 19
                && (from.Y - 34) * (to.Y - 34) > 0 && Math.Abs(startY - to.Y) >= 4
                && (from.Row >= 3) != (to.Row >= 3);
            if (x < 64 || gain < 6 && !inside && !flank) return;
            var list = def.Seen;
            while (list.Count > 0 && _tm - list[0].At > 960) list.RemoveAt(0);
            // Aynı hücumda aynı ikiliyi tek gözlem say.
            for (int i = list.Count - 1; i >= 0 && list[i].Chain == _chainNo; i--)
                if (list[i].From == from && list[i].To == to) return;
            list.Add(new SeenPass { From = from, To = to, Lane = ThreatLane(def.Index, to.Y), Chain = _chainNo,
                At = _tm, Weight = x > 79 || inside ? 1.40 : 1.0 });
        }

        private void ReviewConnections(TS t, int margin)
        {
            if (t.In.Human && _c.MatchScreenHuman <= 0 || _b.State != BallState.Dead || _tm < t.ReviewAfter) return;
            var profile = t.In.Human ? AiProfile.Balanced : t.In.AiProfile;   // insan takımında eşik nötr (menajerin kişiliği yok); kayıtta "players"
            string who = t.In.Human ? "players" : null;
            bool chase = margin < 0 && MatchMinute >= 72;
            double threshold = (profile == AiProfile.Cautious ? 1.85 : profile == AiProfile.Bold ? 2.55 : 2.15)
                + (chase ? 0.65 : margin > 0 ? -0.15 : 0);
            var list = t.Seen;
            SeenPass best = default;
            double top = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var pass = list[i];
                if (_tm - pass.At > 420) break;
                if (!pass.Active) continue;
                int hits = 1;
                double value = pass.Weight;
                for (int j = i - 1; j >= 0; j--)
                {
                    var older = list[j];
                    if (_tm - older.At > 960) break;
                    if (older.From != pass.From || older.To != pass.To || older.Lane != pass.Lane) continue;
                    hits++;
                    value += older.Weight * (1 - 0.6 * (_tm - older.At) / 960);
                }
                if (hits < 2) continue;
                bool keep = pass.From == t.Concern.From && pass.To == t.Concern.To && pass.Lane == t.Concern.Lane;
                if (keep) value += 0.38;
                if (value < threshold || value <= top) continue;
                top = value; best = pass;
            }
            var previous = t.Concern;
            if (previous.From == best.From && previous.To == best.To && previous.Lane == best.Lane) return;
            t.Concern = best;
            t.ReviewAfter = _tm + (best.To == null ? 90 : 240);
            if (best.To == null) TacLog(t.Index, "ADAPT", "Release extra cover and restore the normal block", who);
            else
            {
                string lane = best.Lane < 0 ? "left" : best.Lane > 0 ? "right" : "central";
                TacLog(t.Index, "ADAPT", $"Screen the {lane} channel for {Surname(best.From.P.Name)} to {Surname(best.To.P.Name)}", who);
            }
        }

        private double ConnectionPriority(TS def, PS holder, PS target)
        {
            var danger = def.Concern;
            if (def.In.Human && _c.MatchScreenHuman <= 0 || danger.To != target || !danger.Active ||
                ThreatLane(def.Index, target.Y) != danger.Lane) return 0;
            return holder == danger.From ? 4.5 : 1.6;
        }

        private bool ScreenConnection(PS p, PS holder, double bx, ref double x, ref double y)
        {
            var def = p.Own;
            var pass = def.Concern;
            if (def.In.Human && _c.MatchScreenHuman <= 0 || !pass.Active || holder != pass.From || bx > 62 || bx < 15 || p.Row < 2 ||
                p.Gk || ThreatLane(p.Team, pass.To.Y) != pass.Lane) return false;
            double hx = Gx(p.Team, holder.X), hy = Gy(p.Team, holder.Y);
            double rx = Gx(p.Team, pass.To.X + 0.55 * pass.To.VX), ry = Gy(p.Team, pass.To.Y + 0.55 * pass.To.VY);
            if (rx > hx + 3 || Dist(holder, pass.To) > 36) return false;
            // Tek bir yakın oyuncu pas açısına kayar. Stoperler hattı bozmaz.
            double ax = rx + 0.36 * (hx - rx), ay = ry + 0.36 * (hy - ry);
            double gx = Gx(p.Team, ax), gy = Gy(p.Team, ay);
            double d = Dist(p.X, p.Y, gx, gy);
            if (d > 13) return false;
            foreach (var q in def.Pitch)
            {
                if (q == p || q.Gk || q.Row < 2 || q.Pressing || def.Marks.ContainsKey(q) || def.Antic.ContainsKey(q)) continue;
                double other = Dist(q.X, q.Y, gx, gy);
                if (other < d || other == d && q.P.Id < p.P.Id) return false;
            }
            double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Positioning)) / 40.0;
            double shift = (0.25 + 0.52 * read) * Clamp((15 - d) / 7, 0, 1);
            x += shift * Clamp(ax - x, -4, p.Row == 4 ? 0.75 : 4);
            y = Clamp(y + shift * Clamp(ay - y, -6, 6), 3, W - 3);
            return true;
        }

        private void ObserveChance(PS o, double xg)
        {
            if (xg <= 0.08) return;
            o.ChanceHeat = Math.Min(1, RecentDanger(o) + Math.Min(0.65, (xg - 0.08) * 2));
            o.LastChanceAt = _tm;
        }

        private static bool CrossThreat(double bx, double by, double depth) =>
            bx < 30 && Math.Abs(by - 34) >= 15 && depth < 19;

        // Yalnızca gözlenen hareketi kullan. Yeni eşleşmelerde yakın tehditler
        // arasındaki sırayı değiştirir, markaj mesafesini veya görev sayısını artırmaz.
        private double PairedRunThreat(PS o, PS holder)
        {
            double forward = o.Team == 0 ? o.VX : -o.VX;
            if (forward <= 1.5 || _b.IsShot) return 0;
            double run = Clamp((forward - 1.5) / 3.5, 0, 1);
            if (_b.State == BallState.Flight && _b.Lofted && _b.Receiver != null &&
                _b.Receiver != o && _b.Receiver.Team == o.Team)
            {
                double gap = Dist(o.X + 0.7 * o.VX, o.Y + 0.7 * o.VY, _b.FX1, _b.FY1);
                return run * Clamp((13 - gap) / 7, 0, 1);
            }
            if (_b.State != BallState.Held || holder == null || holder.Team != o.Team || o == holder) return 0;
            double ahead = Gx(o.Team, o.X) - Gx(o.Team, holder.X);
            if (ahead < -4 || ahead > 15) return 0;
            double wide = holder.Y - 34, side = o.Y - 34;
            bool overlap = Math.Abs(wide) > 9 && wide * side > 0 && Math.Abs(side) > Math.Abs(wide) + 2;
            bool through = Math.Abs(wide) < 13 && Math.Abs(side) < 15 && ahead > 0 &&
                           Gx(o.Team, holder.X) > 63 && Math.Abs(side - wide) > 3;
            if (!overlap && !through) return 0;
            return run * Clamp((20 - Dist(o, holder)) / 9, 0, 1);
        }

        private double MarkingDanger(PS o, double depth, double width, bool cross)
        {
            double run = Clamp((o.Team == 0 ? o.VX : -o.VX) / 6, 0, 1);
            double central = Clamp((24 - Math.Abs(width - 34)) / 15, 0, 1);
            double close = Clamp((40 - depth) / 24, 0, 1);
            double strike = cross ? 0.55 * o.A.Fm(Attr.Heading) + 0.45 * o.A.Fm(Attr.JumpingReach)
                                  : o.A.Fm(Attr.Finishing);
            double quality = 0.45 * strike + 0.30 * o.A.Fm(Attr.OffTheBall)
                           + 0.15 * o.A.Fm(Attr.Anticipation) + 0.10 * o.A.Fm(Attr.Pace);
            double ability = Clamp((quality - 10) / 9.0, 0, 1);
            double space = (0.30 + 0.70 * central) * (0.15 + 0.85 * close);
            return Clamp(space * (0.55 * ability + 0.40 * RecentDanger(o) + 0.18 * run), 0, 1);
        }

        // Benzer uzaklıktaki iki adaydan koşuyu takip edebilen veya ortayı karşılayabilen.
        private static double MarkerFit(PS p, bool aerial) =>
            (0.45 * p.A.Fm(Attr.Marking) + 0.25 * p.A.Fm(Attr.Positioning)
             + 0.30 * p.A.Fm(aerial ? Attr.JumpingReach : Attr.Pace)) / 20.0;

        // Yerden derin pas çıkınca en yakın markajcı, hareket eden topun eski
        // konumuna ikinci presçi olarak dönmek yerine koşu yolunu savunabilir.
        private void TrackDelivery(TS team, PS first)
        {
            var runner = _b.Receiver;
            if (runner == null || !runner.OnPitch || runner.Gk || runner.Team == team.Index) return;
            int ti = team.Index;
            double end = Gx(ti, _b.FX1), depth = Gx(ti, runner.X);
            if (end > 30 || end < 0 || end + 5 > Gx(ti, _b.FX0) ||
                Math.Abs(_b.FY1 - 34) > 21 || depth < end - 2) return;

            PS cover = null;
            double best = double.MaxValue;
            foreach (var d in team.Pitch)
            {
                if (d.Gk || _tm < d.BeatenUntil || _b.Rolled.Contains(d)) continue;
                double gap = Dist(d, runner);
                if (gap > 5.5 || Gx(ti, d.X) > depth + 2) continue;
                if (team.Marks.TryGetValue(d, out var other) && other != runner &&
                    other.OnPitch && Dist(d, other) < gap) continue;
                double cost = PressTime(d, _b.FX1, _b.FY1) + 0.12 * gap + PassReadDelay(d);
                if (cost < best) { best = cost; cover = d; }
            }
            if (cover == null || cover == first || team.Antic.ContainsKey(cover)) return;

            var cut = PassTarget(cover);
            double read = (cover.A.Fm(Attr.Anticipation) + cover.A.Fm(Attr.Positioning)) / 40.0;
            double reaction = Clamp((_tm - _b.FT0 - FocusDelay(cover) - PassReadDelay(cover)) / 0.5, 0, 1);
            double lead = (0.45 + 0.55 * read) * reaction;
            if (lead <= 0) return;
            double ahead = Clamp(_b.FT1 - _tm, 0, 0.65);
            double x = runner.X + runner.VX * ahead, y = runner.Y + runner.VY * ahead;
            team.Antic[cover] = (Gx(ti, x + (cut.x - x) * lead), Gy(ti, y + (cut.y - y) * lead));
        }

        // Pasörün yönü ve aynı koridordaki ileri seçenek savunmaya ipucu verir.
        // Kaleye koşan oyuncunun önüne çıkmak için kale tarafını terk etme.
        private static double ReadOutlet(PS holder, PS target)
        {
            if (holder == null || holder.Gk || holder == target || holder.Team != target.Team ||
                ThreatLane(holder.Team, holder.Y) != ThreatLane(target.Team, target.Y)) return 0;
            double dx = target.X - holder.X, dy = target.Y - holder.Y;
            double ahead = holder.Team == 0 ? dx : -dx;
            if (ahead < 2 || ahead > 24 || Math.Abs(dy) > 12) return 0;
            double facing = (dx * holder.FaceX + dy * holder.FaceY) / Math.Sqrt(dx * dx + dy * dy);
            double drive = target.Team == 0 ? target.VX : -target.VX;
            return Clamp((facing - 0.5) * 2, 0, 1) * Clamp((3 - drive) / 1.5, 0, 1);
        }

        private static double OutletReadiness(PS p) =>
            (p.A.Fm(Attr.Marking) + p.A.Fm(Attr.Anticipation)) / 40.0;

        private static double RecoveryMarkCost(PS p, PS runner, double drive)
        {
            double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Positioning) +
                p.A.Fm(Attr.Marking)) / 60.0;
            const double lead = 0.6;
            double gap = Gx(p.Team, p.X + lead * p.VX) - Gx(p.Team, runner.X + lead * runner.VX);
            return Clamp(gap + 1, 0, 9) * Clamp((drive - 1.5) / 3, 0, 1) * (1.15 - 0.35 * read);
        }

        private (PS second, bool counterMark) AssignMarkers(TS t, bool inPoss, bool dead, double bx, PS holder,
            PS press1, PS press2, PS press3, bool cpReady)
        {
            int ti = t.Index;
            var opp = _t[1 - ti];
            var pitch = t.Pitch;
            var D = t.D;
            var antic = t.Antic;
            // Tehdit kapatma (savunmada, top kendi yarı sahamızda): topa sahip olmayan taraf boştaki adama pas atılmasını engelleyecek yerde durur.
            // Tehdit = topa 32 m içinde, kalemize 50 m içinde, topun 6 m gerisinden ileride (kaleye daha yakın) rakip (topu tutan hariç). Son 28 m'de her tehdit, daha uzakta yalnızca BOŞ olan
            // (2,5 m'sinde savunmacı yok) tehdit adam alınır. Eşleme küresel ve yapışkan: önce önceki adımın çiftleri (adam hâlâ tehditse ve savunmacı ondan 1,3 × erime uzaklığında) korunur,
            // kalan tehditler tehlike sırasıyla (kaleye yakın, topa yakın) en yakın boş savunmacıya bağlanır; her savunmacının erişimi Marking niteliğine göre 8–18 m (× defans 1,1, orta 1,0, ileri oyuncu 0,75):
            // zayıf markajcı uzaktaki adamı görmez (mükemmel savunma yok). En çok 5 adam alınır; presçiler ve pas okuyanlar almaz.
            var marked = t.Marked; marked.Clear();
            var markOf = t.MarksNext; markOf.Clear();   // çift tampon: önceki adımın eşlemesi t.Marks'ta okunur
            // Karşı pres markajı: pencerede (2 + 4 CounterPress sn) karşı presli takım (CounterPress ≥ 0,6) rakip yarı sahasında topun MatchCpMarkRange m içindeki çıkış adreslerini de alır (forvetler dâhil, 14 m erişim):
            // presçiler topa, ötekiler ilk pasın adreslerine — topu kazanan iki adam üstünde, pas hatları kapalıyken oynar (gegenpressing); pencere kapanınca şekle dönülür
            bool cpMark = cpReady && D.CounterPress >= 0.6 && bx > 45 && _tm - _turnoverAt < 2.0 + 4.0 * D.CounterPress;
            if (!inPoss && !dead && (bx < 80 || cpMark))
            {
                bool recovering = RecoveringBlock(t, holder, bx);
                double zonal = Clamp((0.5 - D.Mark) / 0.4, 0, 1);
                double man = Clamp((D.Mark - 0.5) / 0.4, 0, 1);
                double Tether(PS p) => (8 + 10 * p.A.Fm(Attr.Marking) / 20.0)
                    * (p.Row >= 3 ? 1.1 : p.Row == 2 ? 1.0 : 0.75) * (1 + 0.24 * man - 0.32 * zonal);
                double ballY = Gy(ti, _b.Y);
                double StarReach(PS o) => 1 + 5 * _c.MatchStarMarkReach * o.MarkDanger;
                bool InBoxT(PS o) => Gx(ti, o.X) < 18 && Math.Abs(Gy(ti, o.Y) - 34) < 20;   // ceza sahasındaki tehdit: defans erişimi ×1,5 (alan savunması: kim yakınsa alır)
                bool CpOutlet(PS o) => cpMark && Dist(o.X, o.Y, _b.X, _b.Y) < _c.MatchCpMarkRange;   // karşı pres penceresinde topun yakınındaki çıkış adresi
                bool CanMark(PS p) => !p.Gk && p != press1 && p != press2 && p != press3 && !antic.ContainsKey(p) && (cpMark || !(p.Row == 0 && D.Press >= 0.4));   // forvet yalnız düşük preste adam alır (karşı preste alır)
                // Bölge sınırında daha yakın bir arkadaş devralabilir. Ceza sahasında takibi bırakma.
                double ZoneCost(PS p, PS o)
                {
                    if (zonal == 0 || InBoxT(o) || CpOutlet(o)) return 0;
                    double lane = 34 + (p.HY - 34) * (0.50 + 0.20 * D.Press) + t.ShapeSide;
                    double dy = Math.Abs(Gy(ti, o.Y + o.VY * 0.5) - lane);
                    return zonal * Math.Max(0, dy - 6) * 0.75;
                }
                // Ceza sahasında eski eşleşme, yetişemeyen savunmacıya kilitlenmesin.
                // Başka koşuyu takip eden, pası okuyan veya prese çıkan oyuncuyu çekme.
                // Geçişte yalnız anlık uzaklık değil, koşucuyla kendi kalesi arasına
                // girebilme de eşleşme maliyetine yansır. Erişim mesafesi değişmez.
                // Karar: kaleye koşan adamı arkasından gelen değil, onunla kale arasındaki savunmacı alır. Koşucu topun MatchRunMarkBehind m gerisine kadar sayılır (topla aynı hizada merkeze koşan
                // forvet de koşucudur); eskiden yalnız topun 2 m+ ilerisindeki sayılıyordu: kanattan sürülen topun yanında koşan forveti peşindeki orta saha "tutuyor", kale tarafındaki boş stoper almıyordu.
                double RunCost(PS p, PS o)
                {
                    if (!recovering || CpOutlet(o)) return 0;
                    double drive = ti == 0 ? -o.VX : o.VX;
                    if (drive <= 1.5 || Gx(ti, o.X) > bx + _c.MatchRunMarkBehind || Math.Abs(o.Y - 34) > 21) return 0;
                    return RecoveryMarkCost(p, o, drive);
                }
                // KALE TARAFI (karar: adamı arkasından gelen değil, kale tarafındaki tutar). Tehlikeli bölgedeki rakipte (kalemize MatchMarkSideZone[1] m'den yakın, [0] m içinde tam) savunmacının
                // adamın gerisinde kalması eşleşme maliyetine eklenir: geride kalınan metre + 1 (en çok 9) × MatchMarkSide. Geri dönüş koşusundaki RunCost ile en büyüğü alınır (LagCost).
                double SideCost(PS p, PS o)
                {
                    if (_c.MatchMarkSide <= 0 || CpOutlet(o)) return 0;
                    double zone = Clamp((_c.MatchMarkSideZone[1] - Gx(ti, o.X)) / Math.Max(1.0, _c.MatchMarkSideZone[1] - _c.MatchMarkSideZone[0]), 0, 1);
                    return zone <= 0 ? 0 : Clamp(Gx(ti, p.X) - Gx(ti, o.X) + 1, 0, 9) * _c.MatchMarkSide * zone;
                }
                double LagCost(PS p, PS o) => Math.Max(RunCost(p, o), SideCost(p, o));
                PS BoxCover(PS p, PS o)
                {
                    if (!InBoxT(o)) return p;
                    bool beaten = _tm < p.BeatenUntil;
                    double distance = Dist(p, o);
                    if (!beaten && distance <= 4) return p;
                    double limit = beaten ? 6 : Math.Min(6, distance - 2.5 - 2 * CoordinationGap(p));
                    PS best = p;
                    foreach (var q in pitch)
                    {
                        if (q == p || q.Row < 2 || !CanMark(q) || _tm < q.BeatenUntil ||
                            markOf.ContainsKey(q) || t.Marks.ContainsKey(q)) continue;
                        double gap = Dist(q, o);
                        if (gap >= limit || Gx(ti, q.X) > Gx(ti, o.X) + 2) continue;
                        best = q;
                        limit = gap;
                    }
                    return best;
                }
                bool HandOver(PS p, PS o)
                {
                    // Adamının gerisinde kalan markajcı (maliyet 2+) adamın sahibi değildir: ceza sahasında da devredilir ve adam adama bağlılık payı (5 × (1 − bölge)) sayılmaz.
                    double lag = LagCost(p, o);
                    if ((zonal == 0 || InBoxT(o)) && lag < 2 || CpOutlet(o)) return false;
                    double current = Dist(p, o) + ZoneCost(p, o) + lag;
                    double margin = 2.5 + (lag >= 2 ? 0 : 5 * (1 - zonal)) + 2 * CoordinationGap(p);
                    foreach (var q in pitch)
                        if (q != p && CanMark(q) && !markOf.ContainsKey(q) && _tm >= q.BeatenUntil
                            && !t.Marks.ContainsKey(q) && Dist(q, o) < Tether(q)
                            && Dist(q, o) + ZoneCost(q, o) + LagCost(q, o) + margin < current) return true;
                    return false;
                }
                var threats = t.Threats; threats.Clear();
                foreach (var o in opp.Pitch)
                {
                    if (o.Gk || o == holder) continue;
                    double gxo = Gx(ti, o.X), dBall = Dist(o.X, o.Y, _b.X, _b.Y);
                    bool outlet = CpOutlet(o);
                    bool longTarget = o.Row <= 1 && gxo < 45;   // ileri oyuncu kalemize 45 m içindeyse topa uzak da olsa tehdit: uzun topun adresi — stoper üstünde durur, top ayağına "pat diye" oturmaz
                    if (!outlet && (gxo >= 50 || dBall >= 32 && !longTarget || gxo >= bx + 6 && gxo >= 30)) continue;   // topun 6 m gerisinden ileride; son 30 m'de topun gerisindeki de (kesme pası adresi)
                    if (gxo > 28 && man == 0 && !t.Marks.ContainsValue(o)) { bool covered = false; foreach (var q in pitch) if (!q.Gk && q != press1 && Dist(q, o) < 2.5) { covered = true; break; } if (covered) continue; }
                    o.MarkDanger = MarkingDanger(o, gxo, Gy(ti, o.Y), CrossThreat(bx, ballY, gxo));
                    double priority = outlet ? dBall - 20 : gxo + 0.5 * dBall - 3 * PairedRunThreat(o, holder)
                        - ConnectionPriority(t, holder, o);
                    threats.Add((priority - 5 * _c.MatchStarMarkPri * o.MarkDanger, o));
                }
                var threatSet = t.ThreatSet; threatSet.Clear(); foreach (var z in threats) threatSet.Add(z.o);
                // yapışkan: önceki çiftler
                foreach (var kv in t.Marks)
                {
                    var p = kv.Key; var o = kv.Value;
                    if (!p.OnPitch || !o.OnPitch || !threatSet.Contains(o) || !CanMark(p) || markOf.ContainsKey(p) || marked.Contains(o)) continue;
                    p = BoxCover(p, o);
                    if (_tm < p.BeatenUntil) continue;
                    if (HandOver(p, o) || Dist(p, o) + ZoneCost(p, o) > Math.Max(CpOutlet(o) ? 14 : 0, Tether(p)) * 1.3 * (InBoxT(o) && p.Row >= 3 ? 1.5 : 1.0) * (1 + _c.MatchFocusMark * ReadOutlet(holder, o) * OutletReadiness(p)) * StarReach(o)) continue;
                    markOf[p] = o; marked.Add(o);
                }
                var thSorted = t.ThreatsSorted; thSorted.Clear(); thSorted.AddRange(threats); var tk = t.KeyBuf; tk.Clear(); foreach (var z in thSorted) tk.Add(z.pri);
                SortByKey(thSorted, tk);   // tehlike sırası (kararlı: eşitlerde giriş sırası)
                foreach (var th in thSorted)
                {
                    if (markOf.Count >= (int)Math.Round(4 + 2 * D.Mark)) break;   // markaj talimatı: aynı anda adam alan sayısı Zonal 4 · Looser 5 · Normal 5 · Tighter 5 · Man-to-man 6 (bölge savunması az adam alır, şekli tutar; adam adama bir fazla adam üstünde — 7 denendi: blok dağılıyor, büyük pozisyon +%30)
                    var o = th.o; if (marked.Contains(o)) continue;
                    PS best = null; double bd = 99;
                    double reach0 = CpOutlet(o) ? 14 : 0;   // karşı pres adresi: 14 m erişim (forvetin kısa menzili bağlamaz)
                    double cue = _c.MatchFocusMark * ReadOutlet(holder, o);
                    double starReach = StarReach(o);
                    bool aerial = CrossThreat(bx, ballY, Gx(ti, o.X));
                    foreach (var p in pitch)
                    {
                        if (!CanMark(p) || markOf.ContainsKey(p) || _tm < p.BeatenUntil) continue;
                        double d = Dist(p, o) + ZoneCost(p, o);
                        if (d >= Math.Max(reach0, Tether(p)) * (InBoxT(o) && p.Row >= 3 ? 1.5 : 1.0)
                            * (1 + cue * OutletReadiness(p)) * starReach) continue;
                        double cost = d + LagCost(p, o) - _c.MatchStarMarkPri * o.MarkDanger * (MarkerFit(p, aerial) - 0.5);
                        if (cost < bd) { bd = cost; best = p; }
                    }
                    if (best != null) { markOf[best] = o; marked.Add(o); }
                }
                // CEZA SAHASINDA BOŞ ADAM KALMAZ (karar): ceza sahasındaki tehditlerden adam alınmamış ve kale tarafında MatchBoxPick[0] m içinde savunmacısı olmayan her rakibi, MatchBoxPick[1] m içindeki,
                // kale tarafında duran (en çok 1 m geride) görevsiz savunmacılardan (orta saha / defans) en yakını alır — adam sayısı sınırına bakılmaz. Eskiden sınır dolunca boş adamın yanındaki savunmacı seyrediyordu.
                if (!cpMark && _c.MatchBoxPick[1] > 0)
                    foreach (var th in thSorted)
                    {
                        var o = th.o; if (marked.Contains(o) || !InBoxT(o)) continue;
                        double gxo = Gx(ti, o.X), bd = _c.MatchBoxPick[1]; bool covered = false; PS best = null;
                        foreach (var q in pitch)
                        {
                            if (q.Gk || Gx(ti, q.X) > gxo + 1) continue;
                            double d = Dist(q, o);
                            if (d < _c.MatchBoxPick[0]) { covered = true; break; }
                            if (q.Row < 2 || !CanMark(q) || markOf.ContainsKey(q) || _tm < q.BeatenUntil) continue;
                            if (d < bd) { bd = d; best = q; }
                        }
                        if (!covered && best != null) { markOf[best] = o; marked.Add(o); }
                    }
                // Üçüncü adam kuralı: ilk presçi topu tutanın üstündeyse (4 m içinde) ikinci presçi de topa koşmaz — yakındaki BOŞ rakibi (pas seçeneğini, 18 m içinde, kendisine 12 m) alır, pas hattını keser;
                // yakında boş adam yoksa o da gelir, rakip sıkıştırılır (iki kişi zaten peşindeyken üçüncünün de topa koşması boş adam bırakıyordu)
                if (!cpMark && press2 != null && press1 != null && holder != null && Dist(press1, holder) < 4.0 && !markOf.ContainsKey(press2))
                {
                    PS bestO = null; double bdO = 99;
                    foreach (var o in opp.Pitch)
                    {
                        if (o.Gk || o == holder || marked.Contains(o)) continue;
                        double dho = Dist(o, holder), dpo = Dist(press2, o); if (dho > 18 || dpo > 12) continue;
                        if (LeavesGap(press2, o.X, o.Y, press1, press3)) continue;
                        bool covered = false; foreach (var q in pitch) if (!q.Gk && q != press2 && Dist(q, o) < 3.0) { covered = true; break; }
                        if (covered) continue;
                        if (dpo < bdO) { bdO = dpo; bestO = o; }
                    }
                    if (bestO != null) { markOf[press2] = bestO; marked.Add(bestO); press2 = null; }
                }
                t.MarksNext = t.Marks; t.Marks = markOf;   // yer değiştir: bu adımın eşlemesi önceki olur
            }
            else t.Marks.Clear();
            return (press2, cpMark);
        }

        // Sadece zaten kademeye seçilen stoper, gol yolunu tamamen terk etmeden
        // tehlikeli alıcıya kayar. Karşı tarafta boş koşucu varsa merkezi tutar.
        private double CoverLane(PS defender, PS holder, double depth, double centre)
        {
            if (_c.MatchStarMarkTight <= 0 || Math.Abs(Gy(defender.Team, holder.Y) - 34) < 6) return centre;
            var side = defender.Own;
            double risk = 0.30, gap = 0;
            // Sıralı kadro üzerinden tara. Eşit tehditte kayıt sırası belirleyici.
            foreach (var o in holder.Own.Pitch)
            {
                if (!side.Marked.Contains(o) || o.MarkDanger <= risk) continue;
                double dx = Gx(side.Index, o.X) - depth;
                double dy = Gy(side.Index, o.Y) - centre;
                if (dx < -6 || dx > 5 || Math.Abs(dy) > 10) continue;
                risk = o.MarkDanger;
                gap = dy;
            }
            if (Math.Abs(gap) < 1) return centre;
            foreach (var o in holder.Own.Pitch)
            {
                if (o == holder || o.Gk || side.Marked.Contains(o)) continue;
                double dy = Gy(side.Index, o.Y) - centre;
                if (dy * gap <= 0 && Math.Abs(dy) <= 9 && Gx(side.Index, o.X) <= depth + 4)
                    return centre;
            }
            double read = (defender.A.Fm(Attr.Positioning) + defender.A.Fm(Attr.Anticipation)) / 40.0;
            double shift = Math.Min(2.5, 5 * (risk - 0.30) * read);
            return centre + Clamp(gap * 0.5, -shift, shift);
        }

        private (double x, double y) MarkTarget(PS p, PS mark, PS holder, double bx, double by,
            bool cpMark, double positioning, bool farBack, double laneY)
        {
            int ti = p.Team;
            var D = _t[ti].D;
            double tx, ty;
            // kale tarafında 2,6 m (adamdan kale ortasına giden doğrultuda — kanattaki adamın taç tarafına değil, kaleye bakan tarafına), top tarafında 0,8 m (pas hattını kapatır, üstüne yapışmaz)
            double mx2 = Gx(ti, mark.X + mark.VX * 0.6), my2 = Gy(ti, mark.Y + mark.VY * 0.6); double vx = bx - mx2, vy = by - my2, vl = Math.Sqrt(vx * vx + vy * vy); if (vl < 0.1) { vx = 0; vy = 0; vl = 1; }   // adamın 0,6 sn sonraki yeri: hattın arkasına koşana markajcı bir adım geriden değil yanından gider
            // Savunmacı hareketli koşucunun topa yaklaşacağı yeri okur. Sadece
            // tehlikeli bölgede, kaleye yönelen ve savunma hattını henüz geçmemiş
            // oyuncuya erken dön. Pas çıktıktan sonra koşucuyu bırakma.
            double drive = ti == 0 ? -mark.VX : mark.VX;
            double depth = Gx(ti, mark.X);
            bool receiving = _b.State == BallState.Flight && !_b.IsShot && _b.Receiver == mark;
            if (!cpMark && drive > 1.5 && depth > 6 && depth < 41 && Math.Abs(my2 - 34) < 23 &&
                (receiving || holder != null && !holder.Gk && depth + 0.3 >= Math.Min(bx, L - OffsideLine(mark.Team))))
            {
                double timing = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Positioning)) / 40.0;
                double lead = Math.Max(0, 0.15 + 0.50 * timing - FocusDelay(p)) * Clamp((drive - 1.5) / 3.5, 0, 1);
                // Yüksek hat riski alındığında çizgi öncesi geri kaçış daha kısa.
                if (!receiving) lead *= (1.15 - 0.55 * D.Line) * (1 - 0.5 * ClosingPressure(holder));
                mx2 -= Math.Min(3.5, drive * lead);
                my2 += Clamp((ti == 0 ? mark.VY : -mark.VY) * lead, -1.2, 1.2);
            }
            GoalDir(mx2, my2, out double mgx, out double mgy);
            bool inBoxM = mx2 < 16.5 && Math.Abs(my2 - 34) < 20;   /* ceza sahası içinde yakın markaj (1,5 m kale tarafı + 1 m top tarafı ≈ 1,8 m — daireler üst üste binmez): pas ve şut baskı altında */
            double tightness = Clamp((D.Mark - 0.5) / 0.4, -1, 1);
            double mgs = (inBoxM ? 1.5 : 2.6) * (1 - (inBoxM ? 0.16 : 0.3) * tightness);
            double mbs = inBoxM ? 1.0 : 0.8;
            if (cpMark && Dist(mark.X, mark.Y, _b.X, _b.Y) < _c.MatchCpMarkRange) { mgs = 1.2; mbs = 1.8; }   // karşı pres adresi: pas hattında, adama yakın (1,2 m kale tarafı, 1,8 m top tarafı) — ilk pas kesilir ya da verilemez
            double read = OutletReadiness(p);
            if (!cpMark) mgs *= 1 - _c.MatchFocusMark * ReadOutlet(holder, mark) * read;
            // Her iki ekseni aynı oranda daralt. Sadece kale tarafını kısaltmak
            // karşı pres sırasında markajcıyı alıcıdan uzaklaştırabiliyor.
            double gapScale = 1 - Clamp(3 * _c.MatchStarMarkTight * mark.MarkDanger * read, 0, 0.30);
            mgs *= gapScale;
            mbs *= gapScale;
            tx = mx2 + mgx * mgs + vx / vl * mbs; ty = my2 + mgy * mgs + vy / vl * mbs;
            // İyi savunmacı pas kanalına erken yaklaşır. Markaj niteliği bire bir mesafe hatasını belirler.
            if (holder != null && !cpMark && vl > 4)
            {
                double shade = (positioning - 0.5) * (inBoxM ? 0.6 : 1.5);
                tx += vx / vl * shade; ty += vy / vl * shade;
            }
            // zayıf markajcı adamını tam bulamaz: kişisel sapma × MatchMarkSlop × (1 − Marking/20) × (0,5 + Mark) m — sıkı markajda sorumluluk büyür, Marking 8'le Man-to-man'de ~1,7 m yanlış yerde durur (adam serbest kalır), Marking 18'le 0,3 m
            double slop = _c.MatchMarkSlop * (1 - p.A.Fm(Attr.Marking) / 20.0) * (0.5 + D.Mark);
            tx += p.NoiseX * slop; ty += p.NoiseY * slop;
            // Kısa kalan serviste koşucunun ilerisine gitmek topu arkasında bırakabilir.
            // Sadece pas belirginleştiğinde ve top hâlâ bu eşleşmenin erişimindeyken yaklaş.
            if (receiving && !cpMark && !_b.Throw && depth < 23 && Math.Abs(my2 - 34) < 19)
            {
                double left = Math.Max(0, _b.FT1 - _tm);
                double arrival = Math.Min(0.8, left);
                double miss = Dist(mark.X + mark.VX * arrival, mark.Y + mark.VY * arrival, _b.FX1, _b.FY1);
                double seen = Clamp((_tm - _b.FT0 - FocusDelay(p)) / 0.55, 0, 1);
                double contest = Clamp((5 - miss) / 2.5, 0, 1) * Clamp((1.6 - left) / 0.8, 0, 1);
                double close = seen * contest * (0.20 + 0.65 * read);
                double dx = Gx(ti, _b.FX1) - tx, dy = Gy(ti, _b.FY1) - ty;
                double shift = close * Math.Min(1, 3.0 / Math.Max(0.1, Math.Sqrt(dx * dx + dy * dy)));
                tx += dx * shift;
                ty += dy * shift;
            }
            if (farBack && !inBoxM && mx2 > 22 && (my2 - 34) * (by - 34) < 0)
                ty += (laneY - ty) * (0.32 - 0.25 * tightness);
            p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 3;   // markajcı adamına koşar (ceza sahasına sprintle giren hücumcuyu yürüyerek kaybetmez)
            return (tx, ty);
        }
    }
}
