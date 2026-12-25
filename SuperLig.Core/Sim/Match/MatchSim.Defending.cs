using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // İlk baskı aşıldığında boş kalan iç koridora en uygun tek oyuncu döner.
        // Presçi, markajcı ve pas kesmeye çıkan oyuncu kendi görevini sürdürür.
        private (PS player, double x, double y) RecoveryCover(TS t, PS holder, in DefenceShape shape)
        {
            int ti = t.Index;
            double bx = shape.BallX, by = shape.BallY;
            double drive = holder == null ? 0 : (ti == 0 ? -holder.VX : holder.VX);
            double x = Math.Max(10, bx - 7 - Clamp(0.6 * drive, 0, 4));
            double y = 34 + (by - 34) * 0.48;
            double best = double.MaxValue;
            PS cover = null;
            foreach (var p in t.Pitch)
            {
                if (p.Gk || p == shape.First || _tm < p.BeatenUntil) continue;
                double px = Gx(ti, p.X + 0.5 * p.VX), py = Gy(ti, p.Y + 0.5 * p.VY);
                if (px < bx - 2 && Dist(px, py, x, y) < 6) return default;
                if (p.Row == 0 || p.Row == 4 && p.Col > 0 && p.Col < 4 ||
                    p == shape.Second || p == shape.Third || t.Antic.ContainsKey(p) ||
                    t.Marks.ContainsKey(p) || px < x - 4 || px > bx + 17) continue;
                if (p.Row == 1 && (p.Intent > 0 || shape.CounterReady && t.D.CounterPress >= 0.5)) continue;
                double distance = Dist(px, py, x, y);
                if (distance > 23) continue;
                double read = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Decisions)) / 60.0;
                double cost = distance + 4 * Tire(p) - 4 * read - 2 * WorkDrive(p) + 3 * p.Intent;
                if (cost < best) { best = cost; cover = p; }
            }
            return (cover, x, y);
        }

        // Koşucunun peşinde markaj noktasına yaklaşırken fren yaparız. Gözlenen
        // koşu sürüyorsa hedefi kale tarafında, koşucunun varacağı yere taşı.
        private void TrackBreakRun(PS p, PS runner, double bx, double onside, ref double tx, ref double ty)
        {
            int ti = p.Team;
            double drive = ti == 0 ? -runner.VX : runner.VX;
            double depth = Gx(ti, runner.X);
            if (drive <= 1.5 || depth < 8 || depth > 54 || Math.Abs(runner.Y - 34) > 21 ||
                depth > bx - 2 || depth + 0.5 < onside || Gx(ti, p.X) < depth - 6) return;

            double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Marking) +
                p.A.Fm(Attr.Decisions) + p.A.Fm(Attr.Positioning)) / 80.0;
            double lead = 0.65 + 0.75 * read - FocusDelay(p);
            double goalSide = Math.Max(6, depth - drive * lead - 1.5);
            double need = Clamp((drive - 1.5) / 3, 0, 1);
            tx -= need * Clamp(tx - goalSide, 0, 6);
            double lane = Gy(ti, runner.Y + runner.VY * lead);
            ty += need * Clamp(lane + Clamp(34 - lane, -1, 1) - ty, -3, 3);
            if (Gx(ti, p.X) - tx > 4 - 2 * read) p.Sprint = true;
        }

        // Rakibin seçili oyun stilinden bağımsız olarak canlı top kaybını ve bloğun
        // yeniden kurulup kurulmadığını oku. Kaleci, duran top ve şut bu evreyi başlatmaz.
        private bool RecoveringBlock(TS t, PS holder, double bx)
        {
            double age = _tm - t.LostAt;
            if (age < 0 || age >= 12 || bx < 18 || bx > 74 || _restart != Restart.None ||
                _b.LastTeam == t.Index || _b.IsShot || holder != null && holder.Gk ||
                _b.State != BallState.Held && _b.State != BallState.Flight) return false;
            return !BlockRestored(1 - t.Index, L - bx);
        }

        // İleri çıkan bek dönmeden stoperlerin hiza referansını öne çekmemeli.
        private static bool InRecoveryLine(PS p, double bx, bool recovering) =>
            !recovering || Gx(p.Team, p.X) <= bx + 1;

        // Bir karedeki savunmacılar aynı pres görevlerini ve hat derinliğini kullanır.
        private struct DefenceShape
        {
            public double BallX, BallY, Ahead, BackSum, Step;
            public int Backs;
            public PS First, Second, Third;
            public bool CounterReady, CounterMark, Recovering;
            public (PS outlet, double x, double y) SecondScreen, ThirdScreen;
        }

        // Serbest kalan savunmacı iç koridora daralır. Topa en yakın bek
        // kanadı tutar. Bu kayma markaj veya baskı görevlerini bozmaz.
        private static void NarrowBlock(PS p, double bx, double by, double line, ref double x, ref double y)
        {
            if (p.Row == 0 || p.Own.D.Line >= 0.5 || bx >= 60) return;
            double shape = Clamp((60 - bx) / 15, 0, 1) * Clamp((0.5 - p.Own.D.Line) / 0.16, 0, 1);
            double awareness = (p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Teamwork)) / 40.0;
            double weight = shape * (0.4 + 0.55 * awareness) * (1 - 0.3 * p.Distract);
            bool ballSide = (p.HY - 34) * (by - 34) > 0;
            double width = ballSide ? 13 + 0.32 * Math.Abs(by - 34) : 12;
            double offset = Clamp((by - 34) * 0.22, -5, 5);
            double lane = 34 + offset + (p.Col - 2) * width / 2;
            y += weight * Clamp(lane - y, -6, 6);
            double gap = p.Row == 1 ? 12 : p.Row == 2 ? 8 : p.Row == 3 ? 5 : 0;
            x -= weight * Clamp(x - line - gap, 0, 6);
        }

        // İlk oyuncu seken topa gider, bir takım arkadaşı arkasını kapatır.
        private static PS SecondCover(TS t, PS first, double x, double y)
        {
            PS cover = null;
            double best = 13;
            foreach (var q in t.Pitch)
            {
                if (q == first || q.Gk || q.Row < 2 || t.Marks.ContainsKey(q) || Gx(t.Index, q.X) > x + 5) continue;
                double cost = Dist(q.X, q.Y, Gx(t.Index, x), Gy(t.Index, y))
                    + (q.Row == 4 ? 3 : 0) - 0.08 * q.A.Fm(Attr.Anticipation);
                if (cost < best) { best = cost; cover = q; }
            }
            return cover;
        }

        private bool DefendPosition(PS p, TS t, PS holder, in DefenceShape shape,
            double positioning, double shapeError, ref double tx, ref double ty)
        {
            int ti = t.Index;
            var opp = _t[1 - ti];
            var D = t.D;
            var pitch = t.Pitch;
            var antic = t.Antic;
            var marked = t.Marked;
            var markOf = t.Marks;
            double bx = shape.BallX, by = shape.BallY, bxAhead = shape.Ahead;
            var press1 = shape.First;
            var press2 = shape.Second;
            var press3 = shape.Third;
            bool holdPos = false;
            p.SupportHolder = -1;
            // Destekli karşı preste kısa süre yer tut. Eski hücum hedefine koşma.
            if (shape.CounterReady && p.Row <= 1 && p != press1 && p != press2 && p != press3 && !antic.ContainsKey(p) && !markOf.ContainsKey(p) && D.CounterPress >= 0.5 && _tm - t.LostAt < 1.0 + 3.0 * D.CounterPress && _b.State != BallState.Dead
                && (_c.MatchCpHoldRange <= 0 || D.CounterPress < 0.6 || Dist(p.X, p.Y, _b.X, _b.Y) < _c.MatchCpHoldRange)) { holdPos = true; p.Sprint = false; }   // geçiş gecikmesi: karşı pres talimatıyla 1 / 2,5 / 4 sn (presçi, pas okuyan ve karşı pres markajcısı hariç); karşı presli takımda yalnız topa MatchCpHoldRange m içindekiler yerini korur, uzaktakiler hemen döner
            double squeeze = _c.MatchReceptionSqueeze * (0.5 - opp.D.Reception) * 2 + _c.MatchLongShotSit * (opp.D.LongShot - 0.5) * 2;   // + rakibin uzaktan şut talimatı: Encourage'a karşı hat yukarı, Discourage'a karşı derin
            if (D.CounterPress < 0.5 && _tm - t.LostAt < 4.0) squeeze -= _c.MatchRegroupDrop * (0.5 - D.CounterPress) * 2;   // Regroup: top kaybından sonraki 4 sn hat MatchRegroupDrop m daha derin kurulur (şekle çekilir; "protects against counter-attack")   // rakibin pas alımı: ayağa oynayan rakibe karşı hat 3 m yukarı (alan sıkıştırılır, hattın arkasına koşu yok), boşluğa oynayana karşı 3 m geri (koşulara karşı)
            double line = Clamp(bxAhead - (18 - 8 * D.Press) + (D.Line - 0.5) * _c.MatchLineShift + squeeze, 11, 44 + 12 * D.Press + (D.Line - 0.5) * _c.MatchLineCap + Clamp((bxAhead - 62) * 0.25, 0, 8) + t.BlockVar);   // en ileri hat prese göre 44–56 m, rakip topu kendi kalesine doğru götürdükçe 8 m'ye kadar yükselir (kaleciye kadar basma), evre sapması ±7 (sabit 50 = orta çizgi: rakip kurulumda hat çizgide dikilip yana kayıyor, ısı haritasında duvar oluyordu)   // savunma hattı talimatı: (Line − 0,5) × MatchLineShift (19: ±7,6 m), en ileri hat (Line − 0,5) × MatchLineCap (10: ±4 m) kayar
            // Savunma, topu geriye taşıyan rakibe karşı birlikte çıkabilir. Hedef değişir, adımı Move atar.
            line += TimedLineStep(p, holder, shape.Step);
            double gapK = 1 - _c.MatchLineCompact * (D.Line - 0.5) * 2;   // savunma hattı talimatı hatlar arası boşluğu da ayarlar: yüksek hat sıkıştırır (Much higher ×0,8), derin hat önünde alan bırakır (Much lower ×1,2) — "compacts / creates space in front of the defence"
            if (p.Row >= 3) tx = Math.Min(tx, line + p.Slack * shapeError);
            else if (p.Row == 2) tx = Math.Min(tx, line + (bx < 30 ? 6 + 4 * D.Press : 9 + 7 * D.Press) * gapK);   // orta saha hattın 9–16 m önünde: blok sıkı; top kendi üçlüğümüzdeyken hatta yapışır
            else if (p.Row == 1) tx = Math.Min(tx, line + (8 + 12 * D.Press) * gapK);   // hücum ortası ve kanatlar savunmada orta sahanın hemen önüne iner (4-2-3-1 → 4-4-1-1): forvetle aynı noktaya yığılmaz; düşük preste daha derin
            else tx = Math.Min(tx, line + 10 + 18 * D.Press);   // forvetler: düşük preste blokla birlikte geri (hat + 13 m: orta çizgi civarı, rakibin kurulumuna basmaz), yüksek preste önde kalır (hat + 24 m)
            // Orta saha, geride kalan savunma hattını bekler. Özel görevler aşağıda öncelikli.
            if (shape.Backs >= 2 && bx > 28 && p.Row == 2 && p.Col >= 1 && p.Col <= 3)
            {
                double spacing = (10 + 6 * D.Press) * gapK;
                double excess = tx - shape.BackSum / shape.Backs - spacing;
                double sync = 0.5 * (positioning + (p.A.Fm(Attr.Teamwork) - 1) / 19.0);
                tx -= Clamp(excess, 0, 6) * (0.25 + 0.75 * sync);
            }
            bool farBack = holder != null && !holder.Gk && bx > 26 && Math.Abs(by - 34) > 14
                && p.Row == 4 && (p.Col == 0 || p.Col == 4) && (p.HY - 34) * (by - 34) < 0;
            double laneY = ty;
            // Kale önünde gecikme yok. Diğer bölgelerde dönüş sprintinin başlangıcı kişisel.
            double recoveryGap = bx <= 25 ? 4 : 4 - 2 * WorkDrive(p) + Tire(p);
            if (Gx(ti, p.X) > tx + recoveryGap && (p.Row >= 2 || D.CounterPress < 0.5 && _tm - t.LostAt < 4.0)) p.Sprint = true;   // geçiş savunması: hedefinin önünde kalmış defans / orta saha koşarak geri döner; Regroup'ta top kaybından sonraki 4 sn ileri oyuncular da ("recover to defensive shape quicker")
            else if (_c.MatchRecoverySprint > 0 && p.Row <= 1 && !holdPos && Gx(ti, p.X) > bx + 3 && Gx(ti, p.X) > tx + recoveryGap && CounterActive(1 - ti)) p.Sprint = true;   // toparlanma sprinti: rakip kontradayken topun gerisinde kalmış ileri oyuncu (geçiş gecikmesi bitince) koşarak döner — pres takımı yorulur
            p.Pressing = p == press1 || p == press2 || p == press3;
            p.DbgRole = (byte)(p == press1 ? 1 : p == press2 || p == press3 ? 2 : antic.ContainsKey(p) ? 3 : markOf.ContainsKey(p) ? 4 : p == _b.Receiver ? 5 : 0);
            if (p != press1) { p.CoverMode = false; p.CoverMix = 0; }
            // KAÇAN ADAMIN ÖNÜNE GİRİLİR (karar): topu süren rakibin önü boşsa (topun kale tarafında yakınında savunmacı yok), kale tarafındaki oyunculardan kademe noktasına en yakını
            // — presçi seçilmiş olsa da — topa dalmaz, sürenle kale arasına girer: top–kale doğrultusunda topun 5–9 m gerisi + yandan gelişi kadar pay (yana ne kadar uzaksa o kadar derine koşar:
            // sürücüden ÖNCE varır, yandan çarpmaz). Önüne geçince olağan pres / örtme kuralları sürer (frenli yaklaşma, yerleşmiş savunmacı).
            if (_c.MatchBreakCover[0] > 0 && IsBreakCover(p, ti, pitch, markOf, antic, holder, bx, by, out double kx, out double ky))
            {
                tx = kx; ty = ky; p.CoverMode = false; p.CoverMix = 0;
                p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4; p.DbgRole = 8;
            }
            else if (p == press1)
            {
                // Top sürülüyorsa koşuyu öngör, pas verildiyse yetişilebilen noktayı kapat.
                double lead = _b.Holder != null ? 0.6 : 0.0;
                if (_b.State == BallState.Flight && !_b.IsShot)
                {
                    var meet = PassTarget(p);
                    tx = Gx(ti, meet.x); ty = Gy(ti, meet.y);
                    // KARŞILAMA (karar): yerden pası kesemeyen presçi alıcının üstüne dalmaz. Uzaktan geliyorsa (topun ineceği noktaya 3 m'den uzak; 7 m'de tam) ve kale tarafındaysa noktanın
                    // MatchPressStandoff m kale tarafında karşılar, alıcının ilk dokunuşunu bekler (eskiden varış noktasına tam hızla koşuyor, alıcı ilk dokunuşta dönünce arkasında kalıyordu: bek 10 m'lik
                    // emniyet payını harcıyordu). Yakındaki presçi (3 m içinde) alıcının dibinde kalır. İkisi de fren mesafesiyle yavaşlayarak varır. Havadan pasta hava topuna çıkar (varış noktası, koşarak).
                    var receiver = _b.Receiver;
                    if (receiver != null && receiver.Team != ti && !_b.Lofted && !_b.Chip && !_b.Throw && meet.x == _b.FX1 && meet.y == _b.FY1)
                    {
                        double away = Dist(Gx(ti, p.X), Gy(ti, p.Y), tx, ty), off = _c.MatchPressStandoff * Clamp((away - 3) / 4, 0, 1);
                        GoalDir(tx, ty, out double sgx, out double sgy);
                        if (off > 0 && (Gx(ti, p.X) - tx) * sgx + (Gy(ti, p.Y) - ty) * sgy > 0) { tx += sgx * off; ty += sgy * off; }
                        p.Arrive = true;   // varış: fren mesafesiyle yavaşlar (Movement)
                    }
                }
                else if (_b.Holder != null)
                {
                    p.Arrive = true;   // topu tutana gelen presçi fren mesafesiyle yavaşlayarak varır (Movement)
                    // Presçi her zaman topu tutanla KENDİ KALESİ arasında durur: hedefler kale doğrultusu (g, GoalDir) üzerinde kurulur — kanatta bile "kale tarafı" taç çizgisi değil, kaleye bakan taraftır
                    double hxg = Gx(ti, _b.Holder.X), hyg = Gy(ti, _b.Holder.Y);
                    GoalDir(hxg, hyg, out double ggx, out double ggy);
                    double nnx = -ggy, nny = ggx;   // g'ye dik: iç yan (saha ortasına, y=34'e bakan taraf); top ortadaysa presçinin bulunduğu yan
                    double rx = Gx(ti, p.X) - hxg, ry = Gy(ti, p.Y) - hyg;
                    if (Math.Abs(hyg - 34) > 8.0 ? nny * (34 - hyg) < 0 : rx * nnx + ry * nny < 0) { nnx = -nnx; nny = -nny; }   // ortada (±8 m) iki yan da olur: presçinin bulunduğu yan
                    double along = rx * ggx + ry * ggy, latP = rx * nnx + ry * nny, dh = Dist(p, _b.Holder);
                    bool goalSide = along > 0.3;
                    double hv = Math.Sqrt(_b.Holder.VX * _b.Holder.VX + _b.Holder.VY * _b.Holder.VY);
                    double hvx = Gx(ti, _b.Holder.X + _b.Holder.SVX) - hxg, hvy = Gy(ti, _b.Holder.Y + _b.Holder.SVY) - hyg;   // yumuşatılmış hız: sürücünün her adımdaki yön sapması presçinin hedefini sağa sola sektirmez
                    // Uzaktan (4 m+) gelen presçi topla koşana (2 m/s+) KESİŞME noktasına koşar: kendi hızıyla (azami ×0,9) oraya vardığı anda sürücü de orada olacak (0,6–2,5 sn öngörü, 4 yineleme) — sabit 0,6 sn öngörüyle
                    // yandan gelen stoper sürücünün o anki yerine koşuyor, sürücü geçmiş oluyor, stoper arkasından taç çizgisine savruluyordu (Como: Škriniar Kühn'ün arkasından çizgiye)
                    double lead2 = dh < 3.5 && goalSide ? (hv > 2.0 ? 0.3 : 0.0) : lead;   // yakında ve kale tarafında: öngörü kısa (topu tutan koşuyorsa 0,3 sn) — gölge gibi izler, üstünden geçmez (son 3,5 m'de hız hedefe uzaklıkla frenlenir)
                    if (dh >= 4.0 && hv > 2.0)
                    {
                        double vp = Math.Max(3.0, p.MaxSpeed * 0.9), tI = dh / vp, pxg0 = Gx(ti, p.X), pyg0 = Gy(ti, p.Y);
                        for (int it = 0; it < 4; it++) tI = Dist(pxg0, pyg0, hxg + hvx * tI, hyg + hvy * tI) / vp;
                        lead2 = Clamp(tI, 0.6, 2.5);
                    }
                    double sideBias = PressSide(p, _b.Holder, hxg, hyg, dh);
                    double shade = 0.3 + sideBias * Math.Sign(nny);
                    tx = hxg + hvx * lead2 + ggx * 1.5 + nnx * shade;
                    ty = hyg + hvy * lead2 + ggy * 1.5 + nny * shade;   // jokey noktası: topu tutanın 1,5 m kale tarafı (kale ortası doğrultusunda), hafif iç yanda (0,3 m: iç omuz noktasıyla aynı hizaya yakın — geçişte yanal sıçrama yok)
                    // arkadan gelen presçi (eksende, |yan| < 1,5 m) topu tutanın üstünden geçmez, taç tarafından da dolanmaz: İÇ yanından (1,6 m, 0,3 m geride) kale tarafına geçer; dış yandaysa önce arkasından iç yana (1 m geride). Yanı zaten açık olan (≥ 1,5 m) öncü hedefe koşar
                    bool wideChase = Math.Abs(hyg - 34) > 12;   // kanatta: iç omuz kuralı her zaman (taç tarafına savrulma); ortada: yalnız eksende arkadan gelen (eski kural), dış yandan gelen doğrudan jokey noktasına
                    // Arkadan gelen ama yetişemeyen presçi (1 m+ geride, 2,2 m'den uzak, topu tutan 3 m/s+ koşuyor, kapanma hızı < 0,4 m/s): peşinden aynı hızla koşmaz — kale tarafına çapraz "örtme" koşusu yapar:
                    // hedef topu tutanın 0,8 sn sonraki yerinin 3,5 m kale tarafı (kale ortası doğrultusu), 1 m iç yan. Kanatta ortanın / kesme pasının açısını kapatır; sürücü içeri kırınca önünde durur.
                    double pvx = Gx(ti, p.X + p.SVX) - Gx(ti, p.X), pvy = Gy(ti, p.Y + p.SVY) - Gy(ti, p.Y);
                    double closing = hv > 0.1 ? (pvx * hvx + pvy * hvy) / Math.Max(0.1, Math.Sqrt(hvx * hvx + hvy * hvy)) - hv : 0;
                    // histerezis: örtmeye girmek için 1 m+ geride / 2,2 m+ uzak / kapanma < 0,4; çıkmak için hizaya gelmek (−0,3), 1,8 m'ye yaklaşmak, sürücünün yavaşlaması (2,5 m/s) ya da kapanmanın 1 m/s'yi aşması — eşikte bir örtmeye bir iç omuza atlayan hedef (yalpalama) olmaz
                    // "geride" ölçüsü sürücünün KOŞU yönüne göre (kale doğrultusuna göre değil: kanatta içeriden gelen kovalayan kale doğrultusunda "önde" sayılıp örtmeden düşüyor, hedef arkasına / taç tarafına atlıyordu)
                    double hvl = Math.Sqrt(hvx * hvx + hvy * hvy), hux = hvl > 0.5 ? hvx / hvl : -ggx, huy = hvl > 0.5 ? hvy / hvl : -ggy;   // koşu yönü (duruyorsa kaleye doğru)
                    double alongRun = rx * hux + ry * huy;   // presçi sürücünün koşu yönünde kaç m önde (+) / geride (−)
                    bool justBeaten = _c.MatchChaseBehind > 0 && p.FollowOf == _b.Holder && _tm < p.FollowUntil && hv > 2.0 && alongRun < -0.3 && dh < 6.0;   // geçildiği sürücüyü kovalayan (çalım / müdahale kaybı; FollowUntil): peşinden gelir — iç omuz, örtmeye ya da öne koşmaz
                    if (justBeaten) p.CoverMode = false;
                    else if (!p.CoverMode) p.CoverMode = hv > 3.0 && dh > 2.2 && (alongRun < -1.0 && closing < 0.4 || alongRun < 0.5 && closing < -0.5);   // yalnız açıkça yavaş kalan (kapanma < −0,5 m/s) örtmeye geçer; aynı hızda ya da yetişen kovalayan peşinden gelir, öne dolanmaz (eskiden 1 m geride ve kapanma < 0,4'te de örtmeye koşuyordu: sürücünün etrafından dolanıyordu)
                    else if (alongRun > -0.3 || dh < 1.8 || hv < 2.5 || closing > 1.0) p.CoverMode = false;
                    bool cover = p.CoverMode;
                    p.CoverMix += ((cover ? 1.0 : 0.0) - p.CoverMix) * 0.35;   // örtme hedefine 3 adımda geçilir, bir anda 6 m yana sıçranmaz (içeri–dışarı yalpalama bundandı)
                    double cLat = Math.Abs(rx * (-huy) + ry * hux) < 1.3 && alongRun < 0 ? 2.2 : 1.6;   // örtme noktasının iç yan payı: tam arkasından gelen 2,2 m (yolu gövde yarıçapının 1,3 m dışından geçer, gövde engeli dolandırmaz), yandan gelen 1,6 m
                    double cvx = hxg + hvx * 0.8 + ggx * 3.5 + nnx * cLat, cvy = hyg + hvy * 0.8 + ggy * 3.5 + nny * cLat;   // örtme noktası
                    bool chaseBehind = justBeaten;   // yeni geçilmiş kovalayan: peşinden gelir — iç omuz hedefi, öne dolanma yok (iç yandan açıyla gelse de); geride kalan ama geçilmemiş kovalayan örtme koşusuyla (2,2 m iç yandan) kale tarafına döner, omuz omuza olan daha hızlıysa 1,6 m iç yandan öne geçer
                    if (cover) { tx = cvx; ty = cvy; p.JockeyMix = 1; }
                    else if (dh < 6.0 && along < 1.5 && latP < 1.5 || chaseBehind)   // iç yandan açıyla gelen (iç yan 1,5 m+) doğrudan öndeki jokey noktasına koşar: yolu gövdeden geçmez; iç omuz (arkadaki nokta) yalnız eksendeki ve dış yandaki kovalayana — içeriden gelen kovalayan önce sürücünün arkasına koşup sonra yanına çıkıyordu
                    {
                        // Arkadan / yandan gelen presçi hedefi topu tutanın İÇ omzu (1,6 m iç yan, 0,3 m geride; dış yandaysa 1 m geride): öndeki jokey noktasına giden yol topu tutanın gövdesinden geçiyordu,
                        // gövde engeli presçiyi dış yana (taç tarafına) savuruyordu. Geçiş yumuşak: along −0,5'te tamamen iç omuz, +1,0'da tamamen jokey noktası — eşik titremesi yok (kovalayanın sağa sola ufak hareketleri bundandı).
                        // Topla kaçanı (hızlı uzaklaşanı) da aynı noktadan kovalar: ileriye kestirme yok, önce iç omuz.
                        double gswT = Clamp((along + 0.8) / 0.8, 0, 1), ga = latP < -0.5 ? -1.0 : -0.3;   // 0,8 m geride tamamen iç omuz, hizada tamamen jokey noktası (yetişince öne geçer: gövde engeli ve müdahale)
                        // Geçilen / koşu yönünde geride kalan kovalayan (sürücü 2 m/s+, 0,3 m+ geride) PEŞİNDEN gelir: hedefi iç omuz, öndeki jokey noktasına geçmez — daha hızlı olsa da sürücünün iç yanından dolanıp önüne çıkmaz
                        // (eskiden yetişen kovalayan jokey noktasını hedefleyip gövde engeliyle teğetten dolanıyordu: "rakibi geçip etrafından dolaşma"); hizaya gelince (−0,3 m) ya da sürücü yavaşlayınca jokey noktası geri gelir, müdahale omuzdan / arkadan
                        if (chaseBehind) gswT = 0; else if (dh < 3.0 && closing > 0.3 && along < -0.3) gswT = Math.Max(gswT, 0.8);   // yetişmiş ve daha hızlı kovalayan (kapanma > 0,3 m/s) iç omuzda asılı kalmaz: öndeki jokey noktasını hedefler, iç yanından geçip kale tarafına çıkar (gövde engeli teğetten kaydırır) — geçilmiş kovalayan hariç (peşinden gelir)
                        if (p.JockeyMix < 0 || along > 0.3 && !chaseBehind) p.JockeyMix = along > 0.3 && !chaseBehind ? 1 : gswT; else p.JockeyMix += (gswT - p.JockeyMix) * (chaseBehind ? 0.5 : 0.25);   // kale tarafındaki presçi doğrudan jokey noktasında (eskiden karışım 0'dan başlayıp 3 adım iç omuza — topu tutanın 1 m GERİSİNE — gönderiyor, öndeki presçi adamın üstünden geçip arkasında kalıyordu); yeni presçi başlangıç karışımını yerine göre alır
                        double gsw = p.JockeyMix;   // yumuşatılmış karışım: arkadan gelen presçi bir öne bir arkaya düşerken hedef yanal sektirmez
                        double bx2 = hxg + ggx * ga + nnx * 1.6, by2 = hyg + ggy * ga + nny * 1.6;   // iç omuz 1,6 m yanda: 1,2 m'de nokta gövde yarıçapının (1,3 m) içinde kalıyor, gövde engeli presçiyi dış yana (taç tarafına) savuruyordu
                        tx = tx * gsw + bx2 * (1 - gsw); ty = ty * gsw + by2 * (1 - gsw);
                    }
                    else p.JockeyMix = 1;
                    if (p.JockeyMix < 0) p.JockeyMix = 1;
                    if (!cover && p.CoverMix > 0.01) { tx = tx * (1 - p.CoverMix) + cvx * p.CoverMix; ty = ty * (1 - p.CoverMix) + cvy * p.CoverMix; }   // örtmeden çıkışta da yumuşak
                    // hedef topu tutanın gövde yarıçapının (1,3 m) içine düşmez: iç omuz ile jokey noktası karışımı gövdeden geçiyordu, gövde engeli presçiyi teğetten dış yana savuruyordu (yalpalama) — 1,5 m'ye itilir
                    { double ddx = tx - hxg, ddy = ty - hyg, dd = Math.Sqrt(ddx * ddx + ddy * ddy); if (dd < 1.5) { if (dd < 0.05) { ddx = nnx; ddy = nny; dd = 1; } tx = hxg + ddx / dd * 1.5; ty = hyg + ddy / dd * 1.5; } }
                    if (Math.Abs(hyg - 34) > 12 && Math.Abs(ty - 34) > Math.Abs(hyg - 34) - 0.3) ty = 34 + Math.Sign(hyg - 34) * (Math.Abs(hyg - 34) - 0.3);   // kanatta hedef asla taç tarafına düşmez: en dışta topu tutanın hizası (0,3 m içeride)   // 1,6 m: müdahale menzilinde kalır, dairenin merkezinden geçmez; topla kaçana (2,5 m/s+) dolanma yok — düz, sabit kovalar (müdahale arkadan / yandan)
                    // Karşılayan presçi (sürücünün koşu yönünde önünde — ±60° koni — ve 7 m içinde, sürücü 1,5 m/s+ ona doğru geliyor) dönüp kaçmaz: öngörü noktası koşu yönünde arkasına düşse de yerini tutar,
                    // adımda en çok 0,3 m geri (yavaş gerileme) — yanal olarak top–kale doğrultusuna kayar; sürücü gelince müdahale / gövde engeli. Kısıt sürücünün koşu yönünde uygulanır (kale doğrultusunda değil: kanatta hedefi taç tarafına itiyordu).
                    if (hv > 1.5 && dh < 7.0 && dh > 2.5 && alongRun / dh > 0.5)   // 2,5 m içinde uygulanmaz: omzuna gelmiş sürücünün önünde donup kalan presçi (müdahale beklemesinde) geçiliyordu (Como: Oliveira durdu, Moreno yanından geçti)
                    {
                        double pxg = Gx(ti, p.X), pyg = Gy(ti, p.Y), adv = (tx - pxg) * hux + (ty - pyg) * huy;   // hedefin presçiye göre sürücü yönünde kaçışı (m)
                        if (adv > 0.3) { tx -= hux * (adv - 0.3); ty -= huy * (adv - 0.3); }
                    }
                }
                else { tx = bx; ty = by; }
                p.Sprint = true;
            }
            else if (antic.TryGetValue(p, out var ap)) { tx = ap.x; ty = ap.y; p.Sprint = true; }   // pası okur: çizgiye adım atar
            else if ((p == press2 && shape.SecondScreen.outlet != null) || (p == press3 && shape.ThirdScreen.outlet != null))
            {
                var screen = p == press2 ? shape.SecondScreen : shape.ThirdScreen;
                tx = screen.x; ty = screen.y;
                p.Sprint = Dist(Gx(ti, p.X), Gy(ti, p.Y), tx, ty) > 3;
            }
            else if (p == press2)
            {
                double px0 = Gx(ti, p.X), depth = bx < 25 ? 4 : 7, side = bx < 25 ? 3 : 4;   // kendi üçlüğümüzde daha yakın örtme (4 m, 3 m yan)
                tx = bx - depth; ty = by + (by > 34 ? -side : side);
                if (bx < 25 && px0 < bx && px0 > bx - 6) tx = Math.Max(tx, px0 - 0.5);   // ceza sahasında zaten topun kale tarafındaysa kalesine doğru geri koşmaz: durur, kapatır
                p.Sprint = Dist(p.X, p.Y, Gx(ti, bx), Gy(ti, by)) < 8;
            }   // ikinci presçi örter: topun 7 m gerisi, 4 m yanı — topu tutanın üstüne gitmez; 8 m'den uzaksa koşar, sprint etmez (uzaktan füze gibi gelen yok)
            else if (p == press3) { tx = bx - 5; ty = by + (by > 34 ? 5 : -5); p.Sprint = Dist(p.X, p.Y, Gx(ti, bx), Gy(ti, by)) < 10; }   // üçüncü presçi öbür yanı kapatır: topun 5 m gerisi, ikinci presçinin karşı tarafı
            else if (markOf.TryGetValue(p, out var mark))
            {
                (tx, ty) = MarkTarget(p, mark, holder, bx, by, shape.CounterMark, positioning, farBack, laneY);
            }
            else if (FbEngageNow(p, ti, out var engT, out double engX, out double engY, out bool engFlight))
            {
                // Top tarafındaki bek, kanattaki topu tutana ÇIKAR: kale doğrultusunda 6 m önünde durur ve onunla geri geri gelir (hafif iç yanda: dışarı gösterir) — hatla birlikte 15–20 m geriye koşup kanat oyuncusunu serbest bırakmaz.
                // Pas kanada UÇARKEN de çıkar (alıcıya, topun varış noktasına göre): top ayağa gelene kadar hatla 10–15 m geri kaçıp sonra 17 m yandan koşmaz — kanat oyuncusu topu aldığında bek zaten önündedir.
                // Markajı varsa (yukarıdaki dal) adamında kalır; presçiyse zaten topa gider.
                double hxg = engX, hyg = engY;
                GoalDir(hxg, hyg, out double ggx, out double ggy);
                double nnx = -ggy, nny = ggx; if (nny * (34 - hyg) < 0) { nnx = -nnx; nny = -nny; }   // iç yan
                double hv = engFlight ? 0 : Math.Sqrt(engT.SVX * engT.SVX + engT.SVY * engT.SVY), stand = engFlight ? 6.0 : 7.5 + 0.4 * hv;   // koşan sürücüye biraz daha uzaktan (8–10 m): kanat oyuncusunu durdurur, üstüne çullanmaz; uçuşta varış noktasının 6 m kale tarafı
                tx = hxg + ggx * stand + nnx * 1.0; ty = hyg + ggy * stand + nny * 1.0;
                tx = Math.Max(tx, 6);   // kale çizgisine 6 m'den çok yaklaşmaz
                p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6;
                p.DbgRole = 7;
            }
            else if (!p.Gk && p.Row <= 2 && holder != null && !holder.Gk && bx < 55 && Dist(p, holder) < 8.0 && Gx(ti, p.X) < bx + 3.0)
            {
                // Toparlanma koşusu: kendi yarı sahamızda topu tutanın 8 m içindeki (ve ondan ileride olmayan) orta saha / hücum oyuncusu şekil yerine (çoğu kez topun tersine, orta sahaya) koşmaz — topun 5 m kale tarafına, 2,5 m iç yanına koşar (ikinci presçinin örtme noktası).
                // Eskiden presçiliği başkasına geçen oyuncu bir anda dönüp ters yöne koşuyordu (Como: Oliveira, Moreno kaleye giderken 10 m öteye yürüdü).
                tx = bx - 5; ty = by + (by > 34 ? -2.5 : 2.5); p.Sprint = true; p.DbgRole = 9;
            }
            else if (p.Row == 4 && p.Col >= 1 && p.Col <= 3 && bx < 32 && holder != null && !holder.Gk && IsCoverCb(p, ti, pitch, press1, press2, press3, markOf, antic, bx, by))
            {
                // Boşta kalan (adam almayan, pres yapmayan) stoperlerden top–kale doğrusuna en yakını topla KALE ARASINA girer: kale doğrultusunda topun 5–9 m gerisi (kaleye uzaklığın %40'ı), kale çizgisine 5,5 m'den yakın değil.
                // Eskiden stoper hattın yerine koşuyordu: sürücü ceza sahası köşesine inerken ball-side stoper 13 m geride ve 9 m yanda duruyor, sürücüyle kale arasında kimse kalmıyordu.
                GoalDir(bx, by, out double cgx, out double cgy);
                double cov = Clamp(0.40 * Dist(bx, by, 0, 34), 5, 9);
                tx = Math.Max(bx + cgx * cov, 5.5);
                ty = Clamp(CoverLane(p, holder, tx, by + cgy * cov), 2, W - 2);
                p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4; p.DbgRole = 8;
            }
            else if (farBack)
            {
                // Ters kanada uzun pas ihtimalinde bek, merkezi tamamen boşaltmadan açılır.
                double side = p.HY < 34 ? -1 : 1, watch = 0;
                foreach (var q in opp.Pitch)
                {
                    if (q.Gk || q == holder || Gx(ti, q.X) > bx + 2 || marked.Contains(q)) continue;
                    double width = side * (Gy(ti, q.Y + q.VY * 0.5) - 34);
                    if (width > 16) watch = Math.Max(watch, width - side * (ty - 34) - 5);
                }
                ty += side * Math.Min(6, watch) * (0.35 + 0.65 * positioning);
            }
            // UZAK BEK İÇERİ KAPANIR (karar): top öbür kanatta ve kalemize MatchFarBackTuck[0] m içindeyken görevi olmayan (pres, markaj, kademe yok) uzak taraftaki bek / kanat beki
            // (1) bloğun yana kaymasını beklemeden alır — oyun kanat değiştirince blok saniyede 2 m kayar, bek o sürede eski hizasında çizgi boyunca geri koşardı;
            // (2) en gerideki rakibin (ya da topun) [2] m kale tarafından ve kendi stoperlerinin hizasından derine inmez — tutacak adamı olmayan bek şeklin dibine (kale çizgisine 6–9 m) inip
            // bütün rakipleri önünde bırakmaz. Yalnız yukarı çeker (şekil zaten yukarıdaysa dokunmaz); kale çizgisine 5,5 m'den yakın değil. [1]: topun orta eksene en az yan uzaklığı. [0] = 0: kapalı.
            if (p.DbgRole == 0 && !holdPos && _c.MatchFarBackTuck[0] > 0 && p.Row >= 3 && (p.Col == 0 || p.Col == 4)
                && bx < _c.MatchFarBackTuck[0] && Math.Abs(by - 34) > _c.MatchFarBackTuck[1] && (p.HY - 34) * (by - 34) < 0)
            {
                ty = Clamp(ty + (by - 34) * 0.45 - t.ShapeSide, 4, W - 4);   // blok kaymasının hedefi (Positioning: wantedSide), gecikmesiz
                double deep = bx, own = 1e9;
                foreach (var q in opp.Pitch) if (!q.Gk) deep = Math.Min(deep, Gx(ti, q.X));
                foreach (var q in pitch) if (q != p && q.Row == 4 && q.Col >= 1 && q.Col <= 3) own = Math.Min(own, Gx(ti, q.X));
                tx = Math.Max(tx, Math.Max(5.5, Math.Min(deep - _c.MatchFarBackTuck[2], own)));
                if (Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6) p.Sprint = true;
            }
            if (p.DbgRole == 0 && !holdPos && holder != null && !holder.Gk)
            {
                if (!farBack && t.In.Tactic?.Style == TacticStyle.ParkTheBus)
                    NarrowBlock(p, bx, by, line, ref tx, ref ty);
                // Baskı altındaki rakip topu kaybetmeden önce pas açısı hazırla.
                if (CounterPlan(ti) && p.Row == 0 && p.Intent >= 0 && bx > 20 && bx < 55 &&
                    press1 != null && Dist(press1, holder) < 3.5)
                {
                    double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
                    tx += read * Clamp(Math.Max(L / 2, OffsideLine(ti)) - tx - 1, 0, 6);
                    double side = p.Col == 2 ? (by < 34 ? 1 : -1) : Math.Sign(p.Col - 2);
                    ty += read * Clamp(34 + side * 9 - ty, -5, 5);
                }
                // Serbest dönüşte önce iç koridoru kapat. Baskı, markaj ve pas kesme
                // görevleri bu hedefin önündedir.
                if (shape.Recovering && p.Row >= 2 && !farBack && Gx(ti, p.X) > bx)
                {
                    double read = (p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Anticipation) +
                        p.A.Fm(Attr.Teamwork)) / 60.0;
                    double depth = 4 + 4 * read + 2 * (1 - D.CounterPress);
                    double inside = 34 + (by - 34) * Clamp((bx - depth) / bx, 0, 1);
                    ty += Clamp(inside - ty, -9, 9) * (0.25 + 0.70 * read);
                    tx = Math.Min(tx, bx - depth);
                    if (Gx(ti, p.X) - tx > recoveryGap) p.Sprint = true;
                }
            }
            return holdPos;
        }

        // "Kale tarafı" doğrultusu (takım bakışı): noktadan kendi kale ortasına giden yön ile düz geri (kale çizgisine dik) yönün ortalaması — kanatta hem çizgiyi kapatır hem yarım adım içeride durur; taç tarafına asla düşmez
        /// <summary>Kaçan adamın önüne girecek oyuncu p mi (ve hedefi): topu süren rakip kalemize MatchBreakCover[0] m'den yakın, kalemize [1] m/sn'den hızlı geliyor ve topun kale tarafında [2] m içinde
        /// savunmacımız yok (kaleci, geçilmiş oyuncu sayılmaz). Aday: topun kale tarafındaki, adam tutmayan / pas okumayan oyunculardan kademe noktasına en yakını. Kademe noktası: kale doğrultusunda
        /// topun clamp(0,40 × kaleye uzaklık; 5–9) m gerisi + MatchBreakCover[3] × oyuncunun top–kale doğrusuna yan uzaklığı. [0] = 0: kapalı.</summary>
        private bool IsBreakCover(PS p, int ti, List<PS> pitch, Dictionary<PS, PS> markOf, Dictionary<PS, (double x, double y)> antic, PS holder, double bx, double by, out double tx, out double ty)
        {
            tx = ty = 0;
            if (holder == null || holder.Gk || holder.Team == ti || bx >= _c.MatchBreakCover[0] || p.Gk) return false;
            double drive = ti == 0 ? -holder.VX : holder.VX; if (drive < _c.MatchBreakCover[1]) return false;
            foreach (var q in pitch) { if (q.Gk || _tm < q.BeatenUntil) continue; if (Gx(ti, q.X) < bx - 1 && Dist(q.X, q.Y, _b.X, _b.Y) < _c.MatchBreakCover[2]) return false; }
            GoalDir(bx, by, out double cgx, out double cgy); double cov = Clamp(0.40 * Dist(bx, by, 0, 34), 5, 9);
            PS best = null; double bd = double.MaxValue, bestX = 0, bestY = 0;
            foreach (var q in pitch)
            {
                double qx = Gx(ti, q.X), qy = Gy(ti, q.Y);
                if (q.Gk || markOf.ContainsKey(q) || antic.ContainsKey(q) || _tm < q.BeatenUntil || qx >= bx - 1) continue;
                double side = Math.Abs((qx - bx) * cgy - (qy - by) * cgx), reach = cov + _c.MatchBreakCover[3] * side;
                double cx = Math.Max(bx + cgx * reach, 5.5), cy = Clamp(by + cgy * reach, 2, W - 2), d = Dist(qx, qy, cx, cy);
                if (d < bd) { bd = d; best = q; bestX = cx; bestY = cy; }
            }
            if (best != p) return false;
            tx = bestX; ty = bestY; return true;
        }

        /// <summary>Örtücü stoper: satır 4'ün orta yerlerindeki (DCL/DC/DCR), presçi / ikinci presçi / pas okuyucu / markajcı olmayan, geçilmemiş stoperlerden KADEME NOKTASINA (topun kale tarafında 5–9 m — çağıranın hedefiyle aynı nokta)
        /// en yakını p ise doğru. Karar: topu sürenin önüne oraya en yakın stoper (top tarafındaki) çıkar, merkezdeki yerinde kalır. Eskiden top–kale ortası doğrusuna en yakın stoper seçiliyordu: top kanattayken
        /// merkezdeki stoper kanada koşuyor, top tarafındaki yerinde bekliyor, merkeze koşan forvet boş kalıyordu.</summary>
        private bool IsCoverCb(PS p, int ti, List<PS> pitch, PS press1, PS press2, PS press3, Dictionary<PS, PS> markOf, Dictionary<PS, (double x, double y)> antic, double bx, double by)
        {
            if (bx * bx + (34 - by) * (34 - by) < 1) return false;
            GoalDir(bx, by, out double cgx, out double cgy);
            double cov = Clamp(0.40 * Dist(bx, by, 0, 34), 5, 9), cx = Math.Max(bx + cgx * cov, 5.5), cy = by + cgy * cov;
            PS best = null; double bd = double.MaxValue;
            foreach (var q in pitch)
            {
                if (q.Gk || q.Row != 4 || q.Col < 1 || q.Col > 3 || q == press1 || q == press2 || q == press3 || markOf.ContainsKey(q) || antic.ContainsKey(q) || _tm < q.BeatenUntil) continue;
                double d = Dist(Gx(ti, q.X), Gy(ti, q.Y), cx, cy);
                if (q.Role == PlayerRole.Cover && press1?.Role == PlayerRole.Stopper) d -= 2 * RoleWeight(q);
                if (d < bd) { bd = d; best = q; }
            }
            return best == p;
        }

        /// <summary>Top tarafındaki bek kanattaki topu tutana çıkar mı: bek / kanat beki (sütun 0/4, satır ≥ 3), topu tutan kendi kanadında (|y − 34| > 12), kalemize 60 m içinde, 20 m'den yakın ve bek onun kale tarafında (2 m+). Presçi, pas okuyucu ve markajcı değilse (önceki dallar).</summary>
        /// <summary>Top tarafındaki bek kanattaki topa çıkar mı: hedef oyuncu (topu tutan ya da uçuştaki pasın alıcısı) ve topun yeri / varış noktası (takım bakışı). Uçuşta menzil 26 m (öngörü: pas kanada gidince bek beklemez, hatla geri kaçmaz), topu tutana 20 m.</summary>
        private bool FbEngage(PS p, PS target, double hxg, double hyg, bool flight, int ti)
        {
            if (target == null || target.Gk) return false;
            if (!((p.Col == 0 || p.Col == 4) && p.Row >= 3)) return false;
            if ((hyg < 34) != (p.HY < 34)) return false;
            if (Math.Abs(hyg - 34) <= 12) return false;
            if (hxg >= 60) return false;
            if (Dist(p.X, p.Y, Gx(ti, hxg), Gy(ti, hyg)) >= (flight ? 26 : 20)) return false;
            if (Gx(ti, p.X) >= hxg - 2) return false;
            return true;
        }
        /// <summary>Bek çıkışı için hedef: topu tutan (ayakta) ya da uçuştaki pasın (şut değil) alıcısı; top yeri / varış noktası takım bakışıyla.</summary>
        private bool FbEngageNow(PS p, int ti, out PS target, out double hxg, out double hyg, out bool flight)
        {
            target = null; hxg = hyg = 0; flight = false;
            if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.Team != ti) { target = _b.Holder; hxg = Gx(ti, target.X); hyg = Gy(ti, target.Y); return FbEngage(p, target, hxg, hyg, false, ti); }
            if (_b.State == BallState.Flight && !_b.IsShot && _b.Receiver != null && _b.Receiver.Team != ti) { target = _b.Receiver; flight = true; hxg = Gx(ti, _b.FX1); hyg = Gy(ti, _b.FY1); return FbEngage(p, target, hxg, hyg, true, ti); }
            return false;
        }

        // Hattın gerisinde kalan tek bir bek bile tuzağı bozabilir.
        // Karar yalnızca hedefi etkiler. Ofsayt, pas anındaki gerçek konumdan okunur.
        private double TimedLineStep(PS p, PS holder, double step)
        {
            if (step <= 0 || p.Row != 4 || holder == null) return step;
            // Her savunmacı kendi işaretini okur. Ofsayt yine gerçek konumdan hesaplanır.
            double delay = 1.2 * CoordinationGap(p);
            return delay <= 0 ? step : step * Clamp(CueAge(holder) / delay, 0, 1);
        }

        private double LineStep(TS team, PS holder, double depth, double threat)
        {
            if (holder == null || holder.Team == team.Index || holder.Gk || team.D.Line <= 0.5 ||
                depth < 20 || depth >= L / 2 || threat > 0.15 || _tm - team.LostAt < 2) return 0;
            double space = Gx(team.Index, holder.X) - depth;
            double retreat = (team.Index == 0 ? holder.VX : -holder.VX) / 3;
            if (space < 6 || space > 36 || retreat <= 0) return 0;
            double weakest = 1;
            int count = 0;
            foreach (var q in team.Pitch)
            {
                if (q.Row != 4 || q.Gk) continue;
                double lag = depth - Gx(team.Index, q.X);
                if (lag > 4 || _tm < q.BeatenUntil || _tm < q.DuelUntil) return 0;
                if (lag < -6) continue;
                double timing = (q.A.Fm(Attr.Teamwork) + q.A.Fm(Attr.Anticipation)
                    + q.A.Fm(Attr.Positioning)) / 60.0;
                weakest = Math.Min(weakest, (0.45 + 0.55 * timing) * (1 - 0.4 * Tire(q))
                    * Clamp(1 - Math.Max(0, lag - 1) / 3, 0, 1));
                count++;
            }
            if (count < 3) return 0;
            return Math.Min(L / 2 - depth, weakest * Clamp(retreat, 0, 1)
                * (team.D.Line - 0.5) * 2 * _c.MatchOffsideStepUp);
        }

        private readonly List<PS> _tackleCand = new List<PS>(11); private readonly List<double> _tackleKey = new List<double>(11);   // Tackles: en yakın iki savunmacı (adım başına yeniden kullanılır)

        private bool ClosesOutlet(PS p, PS holder, TS opp, double x, double y, double nx, double ny)
        {
            int team = p.Team;
            double gx = Gx(team, x), gy = Gy(team, y);
            if (Dist(holder.X, holder.Y, gx, gy) > 24 || PredictedRoom(opp, gx, gy, 0.5) < 2.5) return false;
            return LaneOpenTo(holder, Gx(team, nx), Gy(team, ny), opp) < 0.10 &&
                LaneOpenTo(holder, gx, gy, opp) > 0.35;
        }

        // Bindirmenin arkasında kaç rakibin gerçekten boşta kalacağını değerlendir.
        private static bool SpareDefender(PS p, TS opp, double bx) =>
            CoverBalance(p.Own, opp, bx, p) > 0;

        private static int CoverBalance(TS team, TS opp, double bx, PS excluded)
        {
            int spare = 0;
            foreach (var q in team.Pitch)
                if (q != excluded && !q.Gk && Gx(team.Index, q.X + q.VX) < bx - 5 && Math.Abs(q.Y - 34) < 21) spare++;
            foreach (var r in opp.Pitch)
                if (!r.Gk && Gx(team.Index, r.X + r.VX) < bx - 5 && Math.Abs(r.Y - 34) < 24) spare--;
            return spare;
        }

        // Yerleşik hücumda gerideki rakipler ile onları karşılayabilecek oyuncuları
        // aynı anda değerlendir. Eksilen kademe yalnızca yeni katılımı sınırlar.
        private double AttackCommitment(TS t, TS opp, double bx, PS holder)
        {
            // Çok düşük katılımda kalan çıkış seçeneğini bütünüyle söndürme.
            double baseDepth = t.D.Forward;
            double room = Math.Min(1, 4 * Math.Min(baseDepth, 1 - baseDepth));
            double depth = baseDepth + room * ScoreIntent(t);
            if (bx < 38) return depth;
            int spare = CoverBalance(t, opp, bx, holder);
            double reserve = Clamp(3 - 4 * depth, 0, 2);
            double shortage = Clamp(reserve - spare, 0, 2);
            return depth - Math.Min(0.11, 0.20 * depth) * shortage * Clamp((bx - 38) / 12, 0, 1);
        }

        private static bool ProtectStopper(PS cover, PS press, double x, double y) =>
            press != null && press.Role == PlayerRole.Stopper && cover.Role == PlayerRole.Cover &&
            Dist(cover.X, cover.Y, x, y) > 4 && Gx(cover.Team, x) > 13;

        private static (double x, double y) CoverChannel(PS cover, PS press, double x, double y)
        {
            double read = (cover.A.Fm(Attr.Positioning) + cover.A.Fm(Attr.Anticipation)) / 40.0;
            double channel = 34 + 0.55 * (Gy(cover.Team, press.Y) - 34);
            double depth = Gx(cover.Team, press.X) - 3 - read;
            return (x + Clamp(depth - x, -3, 0), y + Clamp(channel - y, -6, 6) * (0.45 + 0.55 * read));
        }

        /// <summary>Kesilen orta kale çizgisinden çıkar (korner): top savunmacıdan (blk) havalanır ve kendi kale çizgisinin 1,5–3,5 m arkasına, ortanın kesildiği hizanın 0–4 m kanat tarafına düşer
        /// (kalenin içinden geçmez: direğin en az 1,5 m dışı) — Clearance'ın kale arkasına uzaklaştırmasıyla aynı uçuş (alıcısız, havadan, 15 m/s × top hızı çarpanı); yere inince OutOfPlay korneri verir
        /// (son dokunan savunan). Olasılığı Cross'ta: MatchCrossBlockCorner (ortacının kale çizgisine uzaklığına göre).</summary>
        private void CrossBlockBehind(PS blk, PS h)
        {
            // Yakın mesafedeki blok pas anını değiştirmez.
            double side = h.Y < 34 ? -1 : 1;
            double tx = Gx(blk.Team, -1.5 - 2.0 * Rnd()), ty = Clamp(_b.Y + side * 4.0 * Rnd(), 1.0, W - 1.0);
            if (Math.Abs(ty - 34) < GoalHalf + 1.5) ty = 34 + side * (GoalHalf + 1.5);
            _b.State = BallState.Flight; _b.PassFlight = false; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.6 / BallK, Dist(_b.X, _b.Y, tx, ty) / (15.0 * BallK));
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = false; _b.Receiver = null; _b.Passer = blk; _b.LastTeam = blk.Team; TouchBall(blk); _kick = true;
            _crossBlockT1 = _b.FT1;
        }
        private double _crossBlockT1 = -1;   // kesilen ortadan sapan uçuşun bitiş anı: yere inince sahipsiz topun kaynağı 1 (kesilen orta) yazılır — ölçüm (DbgCornerSrc)

        private void Clearance(PS d)
        {
            ClearOffside();   // rakibin kontrollü uzaklaştırması
            double tx, ty;
            double gxd = Gx(d.Team, d.X);
            bool wideD = Math.Abs(d.Y - 34) > 10, pressedD = Nearest(1 - d.Team, d.X, d.Y, 3.0) != null;
            if (gxd < 18 && Rnd() < (gxd < 12 ? _c.MatchClearBehind[0] : _c.MatchClearBehind[1])) { tx = Gx(d.Team, -1.5 - 2.0 * Rnd()); ty = 34 + (d.Y < 34 ? -1 : 1) * (GoalHalf + 1.5 + 6.0 * Rnd()); }   // kendi kalesinin arkasına uzaklaştırır (direğin dışından, havadan): top çizgiyi geçince korner — MatchClearBehind: kendi 12 m'sinde %36, 12–18 m'de %14 (maç başına korner sayısı buradan ve MatchCrossBlockCorner'dan ayarlanır)
            else if (wideD && (pressedD || gxd < 40) && Rnd() < _c.MatchClearTouch) { tx = Gx(d.Team, gxd + 8 + Rnd() * 14); ty = d.Y < 34 ? -1.5 - 2.0 * Rnd() : W + 1.5 + 2.0 * Rnd(); }   // kanatta (|y − 34| > 10) baskı altında ya da kendi 40 m'sinde: topu taça çıkarır (güvenli uzaklaştırma — rakibin tacı)
            else { tx = Gx(d.Team, Gx(d.Team, d.X) + 18 + Rnd() * 12); ty = Clamp(d.Y + Gauss() * 12, -3, W + 3); }   // yanal sapma σ 12 m: kanattan uzaklaştırma kendiliğinden de taça gidebilir (çizgiden 12 m'de %16)
            _b.State = BallState.Flight; _b.PassFlight = false; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.6 / BallK, Dist(d.X, d.Y, tx, ty) / (15.0 * BallK));
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = false; _b.Receiver = null; _b.Passer = d; _b.LastTeam = d.Team; TouchBall(d); _kick = true;
            if (_chain == null || _chain.Team != d.Team) StartChain(d.Team);
        }

        /// <summary>Savunmacı topu kesti / müdahaleyi kazandı: kendi ceza sahasındaysa top rakibin önüne düşmez — ya alır (%45) ya uzaklaştırır (%40), yalnız %15 boş top; sahanın kalanında eski oran (alır / 2–4 m açığa çıkar).
        /// Ölçü: forvetin şutlarının takım-maç başına 1,65'i kesilen pasın sekmesinden, 0,68'i kazanılan müdahalenin açığa çıkan topundan geliyordu (ceza sahasında boş top hep forvete kalıyordu).</summary>
        private void DefenderWon(PS d, double gainP, double vx, double vy, int src)
        {
            bool ownBox = Gx(d.Team, _b.X) < 21 && Math.Abs(_b.Y - 34) < 20.16;
            double r = Rnd();
            // çizgi dibindeki mücadele (MatchTouchZone 5 m): top MatchDuelTouch (%70) ile taça çıkar — çoğu savunmacıdan (hücum edenin tacı, %65), kalanı hücumcudan
            if (!ownBox && Math.Min(_b.Y, W - _b.Y) < _c.MatchTouchZone && Rnd() < _c.MatchDuelTouch)
            {
                double vyOut = (_b.Y < 34 ? -1 : 1) * (3.0 + 2.0 * Rnd());
                if (Rnd() < 0.65 || _lastTouch == null) TouchBall(d);
                Loose(_b.X, _b.Y, vx * 0.4, vyOut, _lastTouch.Team, 0, 0, src);
                return;
            }
            TouchBall(d);
            if (ownBox) { if (r < 0.45) Gain(d, true); else if (r < 0.85) { _b.Holder = null; Clearance(d); } else Loose(_b.X, _b.Y, vx, vy, d.Team, 0, 0, src); }
            else if (r < gainP) Gain(d, true); else Loose(_b.X, _b.Y, vx, vy, d.Team, 0, 0, src);
        }

        // İlk hamlede geciken oyuncunun erişebildiği mesafe azalır. Yerleşmiş blok etkilenmez.
        private double TackleReach(PS h, PS d, bool dribbling, bool blocked)
        {
            double radius = dribbling ? 2.3 : 2.0;
            if (blocked) return radius;
            double sudden = Math.Max(Clamp(1.25 - (_tm - h.ReceivedAt), 0, 1), dribbling ? 0.65 : 0);
            double read = (d.A.Fm(Attr.Anticipation) + d.A.Fm(Attr.Tackling)) / 40.0;
            return radius - sudden * RhythmGap(d) * (0.32 - 0.18 * read);
        }

        // Her sonuç tek olaydır. Faul, deneme sayılır ama iki tarafa da temiz mücadele puanı vermez.
        /// <summary>MÜCADELE BECERİSİ — karar (MatchDuelSkill): ikili mücadelenin (müdahale) ve çalım karşılamanın SONUCUNU savunmacının topu alma becerisi belirler: [0] × Tackling + [1] × Anticipation
        /// + [2] × Strength + [3] × Decisions + [4] × Aggression (paylar; toplamı 1). Genel savunma puanı (Comp.Defend: Marking, Concentration… dâhil) pas kesmede, orta bloklamada, şut baskısında ve
        /// tepki süresinde kalır — Marking'in kendi işi adamı yakın tutmak ve koşuyu izlemektir, mücadelenin sonucuna ayrıca girmez. [0] = 0: kapalı (mücadele de genel savunma puanıyla).</summary>
        private double DuelSkill(PS d)
        {
            var w = _c.MatchDuelSkill;
            return w[0] <= 0 ? d.Comp[(int)Comp.Defend]
                : w[0] * d.A.Fm(Attr.Tackling) + w[1] * d.A.Fm(Attr.Anticipation) + w[2] * d.A.Fm(Attr.Strength) + w[3] * d.A.Fm(Attr.Decisions) + w[4] * d.A.Fm(Attr.Aggression);
        }

        private MatchEvent CleanDuel(PS h, PS d, bool defenderWon, MatchPhase phase, Lane lane,
            string text, double reward = 0.03, double cost = 0.02)
        {
            d.Own.Stats.Tackles++;
            if (defenderWon) d.Own.Stats.TacklesWon++; else h.Own.Stats.Dribbles++;
            var winner = defenderWon ? d : h;
            var loser = defenderWon ? h : d;
            winner.Rec.DuelsWon++; loser.Rec.DuelsLost++;
            winner.Rec.Points += reward; loser.Rec.Points -= cost;
            return Emit(MatchEventType.Tackle, h.Team, lane: lane, phase: phase,
                player: h.P.Id, other: d.P.Id, success: !defenderWon, text: text);
        }

        /// <summary>YERLEŞMİŞ SAVUNMACI (karar): topu tutanın kale tarafında duran ve ona göre yavaş hareket eden (göreli hız 2,5 m/s'nin altı) savunmacı müdahale fırsatını daha sık bulur
        /// (× (1 + MatchSetTackle)). Presçi artık adamına fren yaparak geldiğinden (Movement.ApproachSpeed) koşarak dalıp gelen savunmacının tesadüfî müdahalesi azalır; karşılayıp bekleyen savunmacı
        /// onun yerini alır.</summary>
        private double SetDefender(PS d, PS h)
        {
            if (_c.MatchSetTackle <= 0 || d.Gk) return 1;
            double rvx = d.VX - h.VX, rvy = d.VY - h.VY;
            if (rvx * rvx + rvy * rvy > 2.5 * 2.5) return 1;
            int ti = d.Team; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            GoalDir(hx, hy, out double gx, out double gy);
            return (Gx(ti, d.X) - hx) * gx + (Gy(ti, d.Y) - hy) * gy > 0.3 ? 1 + _c.MatchSetTackle : 1;
        }

        private void Tackles()
        {
            var h = _b.Holder; if (h == null || _restart != Restart.None) return;
            TrackPassed(h);
            if (h.GkHands || _gkKick == h) return;
            var att = _t[h.Team]; var def = _t[1 - h.Team];
            bool holderInBox = Gx(h.Team, h.X) > 88.5 && Math.Abs(Gy(h.Team, h.Y) - 34) < 20.16;
            var tc = _tackleCand; tc.Clear(); var tk = _tackleKey; tk.Clear();
            foreach (var x in def.Pitch) if (!x.Gk || holderInBox && KeeperReady(x)) { tc.Add(x); tk.Add(Dist(x, h)); }
            SortByKey(tc, tk);   // en yakın iki savunmacı (kararlı sıra)
            double lcT = holderInBox ? 0 : LongCarry(h); var lcc = _c.MatchLongCarry;   // UZUN SÜRÜŞ (karar): ceza sahası dışında, yol uzadıkça rakip daha çabuk dalar
            PS tc0 = tc.Count > 0 ? tc[0] : null, tc1 = tc.Count > 1 ? tc[1] : null;   // döngüden önce sabitlenir (eski ToList kopyası gibi)
            for (int ti2 = 0; ti2 < 2; ti2++)   // kaleci de ceza sahasındaki topu tutana ayağına dalar
            {
                var d = ti2 == 0 ? tc0 : tc1; if (d == null) break;
                if (_b.State != BallState.Held || _b.Holder != h) break;
                bool inBox = holderInBox;
                bool sixYard = Gx(h.Team, h.X) >= 96 && Math.Abs(Gy(h.Team, h.Y) - 34) < 12;   // altıpas çevresi: savunmacı beklemez, hemen uzanır
                if (d.FeintBeatenAt == _tm) continue;   // az önce geçilen aynı savunmacı bir daha müdahale edemez
                bool blocked = h.BlockedBy == d;   // topu tutan bu savunmacının gövdesine takıldı: geçmek için ikili mücadele (bekleme süresi aranmaz, %60)
                if (!blocked && (_tm < d.TackleCd - (inBox ? 3.0 : 0) - (lcT > 0 ? lcc[4] * lcT : 0) || _tm < d.BeatenUntil)) continue;   // ceza sahasında bekleme süresi 2 sn (dışarıda 5)
                // sürücüye karşı ikili mücadele: top ayakta hızlı ilerlerken (3 m/s'den hızlı) önündeki savunmacı 2,3 m'den müdahaleye girer, fırsat ×1,5
                double hSpeed = Math.Sqrt(h.VX * h.VX + h.VY * h.VY);
                bool fromBehind = ChasingFromBehind(h, d, hSpeed);
                bool dribbling = h.Carrying && hSpeed > 3.0 && !fromBehind;
                // KARŞIDAN ÇALIM ZOR (karar, MatchHeadOn): koşu yolunun önündeki (adımın başında — şimdiki ya da bir önceki adımdaki koşu yönüne göre: son anda yana kırmak karşıdan çalımı yandan mücadele yapmaz — ya da şimdi; yönle arası MatchTackleInPathCos'tan dar) savunmacıya karşı topla koşan oyuncunun (3 m/sn+) kazanma olasılığı ayrıca düşer ([0] logit)
                // ve tavanı çalım becerisine bağlanır (HeadOnCap: [1] … [2]) — karşıdan geleni geçmek becerikli oyuncunun işidir; yan yana koşuda olağan kural sürer.
                // ADIM İÇİNDE GEÇİLEN: adımın başında yolun önünde olan savunmacının yanından sürücü adım içinde erişim mesafesinden geçtiyse (adım sonunda en çok [5] m açılmışken) müdahale yine olur —
                // yarım saniyelik adımda 3,5 m koşan sürücü, kare anlarında erişimde görünmediği için mücadelesiz geçmez.
                var ho = _c.MatchHeadOn; bool hoOn = ho != null && ho.Length >= 6 && ho[0] >= 0;
                double gapNow = Dist(d, h);
                bool startFront = hoOn && hSpeed > 3.0 && WasInFront(h, d, hSpeed);
                bool swept = startFront && ho[5] > 0 && !inBox && !blocked && h.Carrying && gapNow <= 2.3 + ho[5] && SweptGap(h, d) < gapNow - 0.05;
                if (startFront && h.Carrying) { fromBehind = false; dribbling = true; }
                bool front = startFront || hoOn && dribbling && ((d.X - h.X) * h.VX + (d.Y - h.Y) * h.VY) > _c.MatchTackleInPathCos * hSpeed * Math.Max(0.1, gapNow);
                double behindF = fromBehind ? 0.35 + 0.5 * d.A.Fm(Attr.Tackling) / 20.0 : 1.0;   // arkadan: 0,35–0,85 (iyi Tackling yetişip alır, zayıfı yanından koşar)
                // karşı pres: pencerede (2 + 4 CounterPress sn), rakip yarı sahasında (topu tutan kendi kalesine 50 m içinde) karşı presli savunmacı (CounterPress ≥ 0,6) topu yeni alana hemen dalar ("beş saniye kuralı"): bekleme yok, fırsat × (1 + MatchCpTackle × karşı pres payı)

                bool cpTackle = CounterTackle(def, h);
                double cpBoost = cpTackle ? 1 + _c.MatchCpTackle * (def.D.CounterPress - 0.5) * 2 : 1.0;
                // Temiz ilk kontrolde temkinli ol, top açıldığında olağan müdahale sıklığına yaklaş.
                double just = _tm - h.ReceivedAt < 1.0 && !inBox && !dribbling && !cpTackle ? 0.5 + 0.5 * TouchCue(h) : 1.0;
                double caught = fromBehind && Dist(d, h) < 1.9 ? 2.0 : 1.0;   // arkadan yetişen (1,9 m) hemen dalar (fırsat ×2: ortalama ~2 sn içinde): aynı hızda arkasında koşup durmaz
                double hard = (0.6 + 0.8 * def.D.Tackle) * DiveUrge(d, def.D.Tackle);   // müdahaleye dalma alışkanlığı · müdahale talimatı: fırsat ×0,68 (Stay on feet: durur, eşlik eder) … ×1,32 (Get stuck in: adamına girer)
                bool marker = def.Marks.TryGetValue(d, out var myMan) && myMan == h;   // markajcı kendi adamına: markaj talimatı sıkıysa daha çok dalar (Man-to-man ×1,24, Zonal ×0,76); müdahale başına faulü az değişir (MatchFoulMarkK)
                if (marker) hard *= 0.7 + 0.6 * def.D.Mark;
                // YOLDAKİ SAVUNMACI (karar): ceza sahası dışında, topla koşan sürücünün koşu yönünde (yönle arası MatchTackleInPathCos'tan dar: 0,5 = 60°) duran savunmacı kuraya kalmaz — fırsatı en az MatchTackleInPath
                // (× müdahale talimatı, en çok 1: Stay on feet 0,68): sürücü 2,3 m'lik alanı tek adımda geçtiğinden savunmacıların yarısı hiç dalmadan geçiliyordu (ölçü: maçta yakından geçilen 128 rakibin 81'i mücadelesiz)
                bool inPath = swept || dribbling && !inBox && ((d.X - h.X) * h.VX + (d.Y - h.Y) * h.VY) > _c.MatchTackleInPathCos * hSpeed * Math.Max(0.1, Dist(d, h));
                // Geri çekilme ikinci presçiyi geride tutar. İlk presçi,
                // önü kesilen taşıyıcı ve ayağından çıkan top için olağan
                // erişim, zamanlama ve faul kontrolleri yine geçerlidir.
                if (def.Regrouping && d != def.Press1 && !blocked && !inPath &&
                    Dist(d.X, d.Y, _b.X, _b.Y) >= Dist(h.X, h.Y, _b.X, _b.Y)) continue;
                double chance = blocked ? 0.60 : (sixYard ? 0.55 : inBox ? 0.30 : 0.20) * (dribbling ? 2.4 : 1.0) * just * behindF * caught * hard * cpBoost * SetDefender(d, h);
                if (inPath && !blocked) chance = Math.Max(chance, _c.MatchTackleInPath * Math.Min(1.0, hard));
                bool lcSide = lcT > 0 && !blocked && !fromBehind;   // arkadan gelen olağan kuralla dalar (faul kapısı açılmaz); yanındaki / önündeki kuraya kalmaz
                if (lcSide) chance = Math.Max(chance, lcc[3] * lcT * Math.Min(1.0, hard));
                if ((swept ? SweptGap(h, d) : gapNow) > TackleReach(h, d, dribbling, blocked) + (lcSide ? lcc[7] * lcT : 0) || Rnd() > chance) continue;   // her adımda değil: müdahale fırsatı (%20; sürücüye ×1,8); altıpasta hemen (kale önünde topu tutan 3 rakibin arasında 2 sn dolaşamaz)
                d.TackleCd = _tm + 5.0;
                double A = Eff(h, ShieldCarry(h, d, hSpeed)), D = Eff(d, DuelSkill(d));
                double timing = dribbling && !swept ? TackleTiming(h, d) : 0;
                double overrun = dribbling && !blocked ? TackleOverrun(h, d) : 0;
                if (dribbling) D += 3.6 * timing + 3.5 * RecoveryLoad(h) - 2.5 * overrun;
                if (lcT > 0) D += lcc[5] * lcT;   // uzun sürüşte top ayaktan açılır: mücadele savunmacıya döner
                // ÇALIM TABANI (karar): topla savunmacının üstüne giden sürücü (dribbling) eşit nitelikte %50 değil lojistik(MatchDribbleBias) = %40 kazanır (gerçek lig ortalaması %37), tavanı MatchDribbleWinMax;
                double p = MatchRatings.Logistic(MatchRatings.Logit(0.50) + _c.MatchDuelSlope * (D - A) - _c.MatchTackleRash * (def.D.Tackle - 0.5) * 2 - (dribbling ? _c.MatchDribbleBias : 0) + (front ? ho[0] : 0));
                if (dribbling) p = 1 - (front ? HeadOnChance(h, 1 - p) : DribbleChance(1 - p));
                else if (front) p = 1 - HeadOnChance(h, 1 - p);   // topu koşarken yeni alan oyuncu da karşıdaki savunmacıyı aynı tavanla geçer
                bool defWins = Rnd() < p;
                var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
                h.DuelUntil = d.DuelUntil = _tm + 0.5; _duelA = h.P.Id; _duelB = d.P.Id;   // mücadele anı: ikisi de bir adım yerinde (ekranda vurgulanır)
                if (Rnd() < FoulChance(h, d, fromBehind, inBox, marker))
                {
                    Foul(att, def, h, d, phase, lane, fromBehind);
                    return;
                }
                var duel = CleanDuel(h, d, defWins, phase, lane, defWins && _chain != null && _chain.Highlight >= 1
                    ? $"{Surname(d.P.Name)} wins the ball from {Surname(h.P.Name)}" : "");
                var impact = RecordContact(duel, h, d, fromBehind);
                if (defWins)
                {
                    Bump(d, 0.03); Bump(h, -0.03);
                    if (Diag) { DbgTempo[h.Team, 2]++; if (dribbling) DbgDrib[h.Team, 4]++; }
                }
                else
                {
                    Bump(h, 0.03); Bump(d, -0.03);
                    h.BeatN++; h.LastChallenge = _tm; _passFront.Remove(d);
                }
                if (defWins) CreditCover(d, h);
                if (defWins) { h.BeatenUntil = _tm + StumbleTime(h, d, 1.5 + 0.20 * timing); h.TackleCd = _tm + 3.0; var sq = Squirt(); DefenderWon(d, Range(_c.MatchTackleKeep, 0.35), sq.vx, sq.vy, 7); }   /* müdahaleyi kazanan çoğunlukla topu ayağına alır (MatchTackleKeep); alamazsa top açığa seker (rastgele yöne) */   // topu kaptıran 1,5 sn dönemez, 3 sn geri müdahale edemez (pinpon olmasın)
                else { ErrorReaction(d, h.X, h.Y, false); d.BeatenUntil = _tm + StumbleTime(d, h, (0.25 + 1.5 * def.D.Tackle) * (1 - 0.28 * timing) + 0.45 * overrun); StartPursuit(d, h); h.NextDecision = Math.Min(h.NextDecision, _tm + 0.3); }   // geçilen savunmacı yerinden çıkmış sayılır: Get stuck in 1,6 sn ("defenders drawn out of position"), Standard 1,0, Stay on feet 0,4 (ayakta kalır, kale tarafında)
                CheckContact(impact);
            }
        }
    }
}
