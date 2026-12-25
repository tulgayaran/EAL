using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        private static string ChanceLabel(ChanceType t) => t switch
        {
            ChanceType.Header => "header", ChanceType.OneOnOne => "one on one", ChanceType.CutBack => "cut-back", ChanceType.BoxShot => "shot from inside the box",
            ChanceType.LongShot => "long shot", ChanceType.Penalty => "penalty", ChanceType.FreeKick => "free kick", _ => "corner",
        };

        // Aynı hedefte kurtarış ve golün farkı sabittir. Ortalama kaleci için
        // beklenen net katkı sıfırdır. Kalecinin kendi hatası gol cezasını hafifletmez.
        private static double KeeperShotPoints(double difficulty, bool saved, bool exposed)
        {
            if (exposed && !saved) difficulty = Math.Min(difficulty, 0.45);
            return 0.40 * (Clamp(difficulty, 0, 1) - (saved ? 0 : 1));
        }

        // 7.1. --screen71 100, 2.500 maç, 47.999 şut. Ayrı lojistik
        // tahminler. Tür başına sabit, ortak eğim ve ayakla vuruş mesafesi.
        // xG ortalama oyuncuyu, q gerçek vuruşu ve kaleciyi temsil eder.
        // Tür sabitleri vuruş hatası ölçeği 2 ve penaltı uzanışı 0,76 iken (GameConfig.MatchShotErrorScale, MatchPenaltyReach) 1.000 maçın şutlarına oturtuldu:
        // türün xG ve q toplamı o türün gol sayısına eşit (penaltıda dörtte üç).
        // Bu değerlerle gol kurası çekilmez. Hedef hatası ve top yolu henüz bilinmiyor.
        private static (double xg, double q) ShotForecast(ChanceType type, double distance,
            double danger, double chance, bool open)
        {
            var intercept = type switch
            {
                ChanceType.Header => (-0.621224, -0.469244),
                ChanceType.OneOnOne => (-0.796004, -0.839491),
                ChanceType.CutBack => (-0.031712, -0.051581),
                ChanceType.BoxShot => (-0.266947, -0.199376),
                ChanceType.LongShot => (-0.402141, -0.379128),
                ChanceType.Penalty => (0.171557, 0.212955),
                ChanceType.FreeKick => (-1.344465, -1.275429),
                ChanceType.Corner => (-2.374650, -2.446376),
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };
            bool foot = type == ChanceType.BoxShot || type == ChanceType.CutBack;
            double range = foot ? Clamp((distance - 11) / 8, -1, 1) : 0;
            double far = foot ? Clamp((distance - 11) / 6, 0, 1) : 0;
            double x = intercept.Item1 + 0.806655 * MatchRatings.Logit(Clamp(danger, 0.000001, 0.999999))
                - 0.133920 * range - 0.972370 * far + (open ? 0.532992 : 0);
            double q = intercept.Item2 + 0.832662 * MatchRatings.Logit(Clamp(chance, 0.000001, 0.999999))
                - 0.036243 * range - 1.029652 * far + (open ? 0.536710 : 0);
            return (MatchRatings.Logistic(x), MatchRatings.Logistic(q));
        }

        /// <summary>Kaleyi bulan vuruşun ortalama kaleciye karşı değeri. Geçerli hedef yoksa değer yoktur.
        /// Sonucu değiştirmez. Hedef ve hız katsayıları ortak, taban oranı vuruş türüne bağlı.</summary>
        public static double? ExpectedOnTarget(double xg, ChanceType type, double offset, double height, double speed)
        {
            if (!(xg > 0 && xg < 1 && Math.Abs(offset) <= 3.66 && height >= 0 && height <= 2.44 && speed > 0 && speed <= 32))
                return null;

            double baseline = type switch
            {
                ChanceType.Header => 2.714545, ChanceType.OneOnOne => 1.566329,
                ChanceType.CutBack => 1.413194, ChanceType.BoxShot => 1.518942,
                ChanceType.LongShot => 1.720029, ChanceType.Penalty => -0.049277,
                ChanceType.FreeKick => 2.104563, ChanceType.Corner => 2.953541,
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };
            return MatchRatings.Logistic(baseline + 1.160466 * MatchRatings.Logit(xg)
                + 0.851013 * (Math.Abs(offset) - 2) + 0.801346 * Math.Max(0, height - 1.5)
                + 0.0855919 * (speed - 22));
        }

        // =====================================================================
        // Şut
        // =====================================================================
        // Taktikler pas, koşu, pres ve savunma yerleşimini değiştirir. Vuruşta aynı etkiyi yeniden sayma.

        // Vurucu ile iki direk arasındaki koniyi kalecinin derinliğinde kes.
        // Çizgiden uzaklaşan ama hâlâ şutun önündeki kaleci kaleyi boş bırakmış sayılmaz.
        private double KeeperScreen(PS s, PS keeper, out bool inLane) =>
            KeeperScreenAt(s, keeper, Gx(s.Team, s.X), Gy(s.Team, s.Y), out inLane);

        private double KeeperScreenAt(PS s, PS keeper, double sx, double sy, out bool inLane)
        {
            inLane = false;
            if (keeper == null || !keeper.OnPitch || _tm < keeper.DownUntil ||
                _tm < keeper.FlapUntil || _tm < keeper.BeatenUntil || _tm <= s.RoundedUntil) return 0;
            double depth = L - Gx(s.Team, keeper.X), span = L - sx;
            if (depth < 0 || depth >= span || span < 0.1) return 0;
            double fraction = 1 - depth / span;
            double lateral = Math.Abs(Gy(s.Team, keeper.Y) - (sy + (34 - sy) * fraction));
            double half = 0.5 * (GoalY1 - GoalY0) * fraction;
            inLane = lateral <= half + 0.45;
            double centred = Clamp(1 - lateral / (half + 0.45), 0, 1);
            return centred * Clamp((depth - 2) / Math.Max(1, span - 2), 0, 1);
        }

        /// <summary>xG: uzaklık ve kale açısı; baskı; tür (kafa, penaltı, serbest vuruş sabit tabanlı).</summary>
        // Kaleci yana açıldığında görünen kale. Aday pası değerlendirirken de
        // aynı geometriyi kullan, vuruşun rastgele sonucunu önceden üretme.
        private double GoalOpening(PS shooter, PS gk, double sx, double sy, double dg, out double open, double passTime = 0)
        {
            double gdp = Math.Max(0, L - Gx(shooter.Team, gk.X)), sdp = Math.Max(0.1, L - sx);
            double travel = Clamp(1 - gdp / sdp, 0, 1);
            double idealY = sy + (34 - sy) * travel;
            double cover = _c.MatchKeeperCaughtSpeed * Math.Max(0, passTime + dg * travel / (24.0 * BallK) - _c.MatchKeeperCaughtReact);
            double half = 0.5 * (GoalY1 - GoalY0) * travel;
            double gap = Math.Abs(Gy(shooter.Team, gk.Y) - idealY) - _c.MatchKeeperCaughtTol - cover;
            open = _c.MatchKeeperCaughtSpan > 0 ? Clamp(gap / (half + _c.MatchKeeperCaughtSpan), 0, 1) : 0;
            if (open <= 0) return 0;
            // Dar açı ve şut hattındaki savunmacılar, kaleci yetişemese de zorlaştırır.
            double angle = Math.Abs(DMath.Atan2(GoalY1 - sy, sdp) - DMath.Atan2(GoalY0 - sy, sdp));
            double view = Clamp(angle / (40 * Math.PI / 180), 0, 1) / (1 + 0.55 * BlockersAt(shooter, sx, sy));
            return open * view * (1 - 0.35 * ClosingPressure(shooter));
        }

        private static double FinishMidpoint(double[] r, double fallback) =>
            r == null || r.Length == 0 ? fallback : r.Length == 1 ? r[0] : (r[0] + r[1]) * 0.5;

        private double Xg(PS s, ChanceType type, out double pressure) => Xg(s, type, out pressure, out _);

        private double Xg(PS s, ChanceType type, out double pressure, out double geometry) =>
            XgAt(s, s.X, s.Y, type, out pressure, out geometry);

        // Şut ve olası pasın buluşma noktası aynı açı ve baskı hesabını kullanır.
        private double XgAt(PS s, double x, double y, ChanceType type, out double pressure, out double geometry)
        {
            double sx = Gx(s.Team, x), sy = Gy(s.Team, y);
            // Kalecinin savunmacı puanını ikinci kez markaj baskısı olarak kullanma.
            var m = NearestOutfield(1 - s.Team, x, y, 3.5);
            double md = m == null ? 99 : Dist(m.X, m.Y, x, y);
            pressure = m == null ? 0 : Eff(m, m.Comp[(int)Comp.Defend]) - 12;
            if (type == ChanceType.Penalty) { pressure = 0; return geometry = _c.MatchXg[(int)ChanceType.Penalty]; }
            if (type == ChanceType.FreeKick) { pressure = 0; return geometry = LerpC(_c.MatchFreeKickXg, _c.MatchFreeKickXgDist, Dist(sx, sy, L, 34), _c.MatchXg[(int)ChanceType.FreeKick]); }   // serbest vuruş: uzaklığa göre (MatchFreeKickXgDist arasında MatchFreeKickXg — yakından yüksek, 30 m'den düşük)
            double dg = Dist(sx, sy, L, 34);
            double a0 = DMath.Atan2(GoalY0 - sy, L - sx), a1 = DMath.Atan2(GoalY1 - sy, L - sx);
            double ang = Math.Abs(a1 - a0) * 180 / Math.PI;
            double xg = 0.86 * DMath.Exp(-0.105 * dg) * (0.20 + 0.80 * Math.Min(1, ang / 40));   // Dar açıda gol olasılığı düşer, kesme pası öne çıkar.
            geometry = xg;
            if (type == ChanceType.Header) xg *= 0.6 * _b.DeliveryMul; else if (type == ChanceType.Corner) xg *= _c.MatchCornerHeaderXg * _b.DeliveryMul;   // kafa: ×0,6 (gerçek kafa xG ~0,07–0,10; ×0,5 ile korner golü neredeyse yoktu)
            if (type == ChanceType.OneOnOne) xg *= (1 + 0.5 * Clamp((dg - 6) / 14.0, 0, 1)) * _c.MatchOneOnOneXg;   // bire bir: uzaktan (20 m) ×1,5'e kadar — kaleciyle karşı karşıya kalan forvet gerçekte ~%40 gol atar; uzaklık modeli 16 m'de 0,2 veriyordu
            if (_b.Holder == s && _tm - s.ReceivedAt < 0.7) xg *= 0.85;
            if (type != ChanceType.Header && type != ChanceType.Corner)
                xg *= 1 - 0.12 * IncomingStrike(s);   // tek dokunuşla (aceleyle) vuruş: isabet düşer
            bool outBox = sx < 88.5 || Math.Abs(sy - 34) > 20.16;   // ceza sahası dışı (16,5–18 m arası da): uzaktan şut çarpanı
            if (dg > 30) xg *= 0.8; else if (dg > 18 || outBox) xg *= _c.MatchLongShotXg;   // uzaktan şut (18 m+; 22'ydi — kanadın içeri kırıp vurduğu 18–22 m de dahil): gerçek dönüşüm ~%3,5 (eskiden ×0,7 ve kaleci payıyla %1,3'e iniyordu)
            if (md < 1.5) xg *= 0.60; else if (md < 2.5) xg *= 0.75; else if (md < 3.5) xg *= 0.92;   // markajcı üstündeyse (1,5 m) vuruş zor, 2,5 m'de baskı altında, 3,5 m'de hafif — çarpanlar üst üste binince penaltı noktasından baskılı şut 0,03'e iniyordu (gerçek 0,06–0,08)
            int crowd = 0; foreach (var o in _t[1 - s.Team].Pitch) if (!o.Gk && Dist(o.X, o.Y, x, y) < 3.5) crowd++;
            if (crowd >= 2) xg *= 0.85;   // kalabalık ceza sahası: ikinci savunmacı da yakınsa
            // Ceza yayı çevresinde boş vuruş ve önündeki oyuncuların etkisi
            // 18 metre çizgisinin iki yanında da kademeli değişir.
            double edge = Clamp((20 - dg) / 4, 0, 1);
            if (crowd == 0 && m == null && type != ChanceType.Header && type != ChanceType.Corner && type != ChanceType.OneOnOne)
                xg *= 1 + 0.20 * edge;
            xg /= 1 + (0.10 + 0.10 * edge) * BlockersAt(s, sx, sy);
            // Bire bir için boşluk primi zaten verildi. Kaleci yaklaştıkça görünen kale daralır.
            double quality = Clamp(xg, 0.01, 0.6);
            if (type == ChanceType.OneOnOne || type == ChanceType.BoxShot || type == ChanceType.CutBack)
                quality *= 1 - 0.56 * KeeperScreenAt(s, _t[1 - s.Team].Gk, sx, sy, out _);
            return quality;
        }

        /// <summary>Şut çizgisinde duran rakip saha oyuncuları (kaleye giden koniyi kapatanlar).</summary>
        /// <summary>En yakın RAKİP SAHA OYUNCUSU (kaleci hariç) verilen uzaklık içinde; yoksa null.</summary>
        private PS NearestOutfield(int team, double x, double y, double within)
        {
            PS best = null; double bd = within;
            foreach (var p in _t[team].Pitch) { if (p.Gk) continue; double d = Dist(p.X, p.Y, x, y); if (d < bd) { bd = d; best = p; } }
            return best;
        }

        /// <summary>Bire bir: kaleye 20 m içinde (x &gt; 84), savunma hattının ARKASINA çıkmış — kale tarafında (x'inin 1 m gerisinden ileride) 10 m yanal uzaklıkta hiçbir rakip saha oyuncusu yok, 3 m'sinde de yok — yalnız kaleciyle karşı karşıya.
        /// Şut türü, xG çarpanı ve alınca anında karar buna bağlı. (Yalnız "konide ve 3 m'de adam yok" ölçüsü maçta 11 bire bir sayıyordu; gerçek 0,5–1.)</summary>
        private bool IsOneOnOne(PS s, double sx, double dg)
        {
            if (s.Gk || sx <= 84 || dg >= 20) return false;
            double sy = Gy(s.Team, s.Y);
            foreach (var o in _t[1 - s.Team].Pitch)
            {
                if (o.Gk) continue;
                double ox = Gx(s.Team, o.X), oy = Gy(s.Team, o.Y);
                if (Dist(o, s) < 4.0) return false;
                if (ox > sx - 3.0 && Math.Abs(oy - sy) < 10.0) return false;   // hizasında (3 m geriye kadar) ya da kale tarafında, yakın koridorda savunmacı var: bire bir değil
            }
            return true;
        }

        private int Blockers(PS s) => BlockersAt(s, Gx(s.Team, s.X), Gy(s.Team, s.Y));

        private int BlockersAt(PS s, double sx, double sy)
        {
            double dx = L - sx, dy = 34 - sy, d = Math.Sqrt(dx * dx + dy * dy); if (d < 1) return 0;
            int n = 0;
            foreach (var o in _t[1 - s.Team].Pitch)
            {
                if (o.Gk) continue;
                double ox = Gx(s.Team, o.X) - sx, oy = Gy(s.Team, o.Y) - sy; double along = (ox * dx + oy * dy) / d; if (along < 0.5 || along > d - 1) continue;
                double across = Math.Abs(ox * dy - oy * dx) / d; if (across < 1.2 + 3.0 * along / d) n++;
            }
            return n;
        }

        // Vuruş hattının hangi tarafında top var? Zaman kazanan oyuncu tercih ettiği ayağa çekebilir.
        private double FootCost(PS p, double tx, double ty, double pressure)
        {
            if (_b.Holder != p || p.Gk) return 0;
            double dx = tx - p.X, dy = ty - p.Y, dist = Math.Max(0.1, Dist(p.X, p.Y, tx, ty));
            double side = (dx * (_b.Y - p.Y) - dy * (_b.X - p.X)) / dist;
            double opposite = Clamp((p.P.PreferredFoot == Foot.Left ? side : -side) / 0.75, 0, 1);
            double turn = p.FaceX == 0 && p.FaceY == 0 ? 0 :
                Clamp(1 - (p.FaceX * dx + p.FaceY * dy) / dist, 0, 1);
            double rush = Math.Max(pressure, Clamp(1 - (_tm - p.ReceivedAt) / 1.3, 0, 1));
            double weak = opposite * Clamp((5 - p.P.WeakFoot) / 4.0, 0, 1);
            return (weak + 0.4 * turn) * (0.25 + 0.75 * rush) * (1.2 - p.A.Fm(Attr.Technique) / 50.0);
        }

        // Destek ayağı için gereken düzeltme, hız ve kaleye çapraz hareketle artar.
        // Pozisyon hesabında yalnız hareket var. Vuruşu ne kadar iyi uyguladığı ayrıca çözülür.
        private static double StrikeMotion(PS s)
        {
            double speed = Math.Sqrt(s.VX * s.VX + s.VY * s.VY);
            if (speed <= 1.5) return 0;
            double dx = (s.Team == 0 ? L : 0) - s.X, dy = 34 - s.Y;
            double toward = (dx * s.VX + dy * s.VY) / (speed * Math.Max(0.1, Math.Sqrt(dx * dx + dy * dy)));
            return Clamp((speed - 1.5) / 4.5, 0, 1) * (1 - 0.5 * Clamp(toward, 0, 1));
        }

        // Gain normal kontrolde IsCross'u temizler. Burada ancak doğrudan vuruşta kalır.
        // Top şut hattını kesiyorsa vuruş anını tutturmak zorlaşır. Ayağa yerleşince
        // pasın önceki yönü etkisizdir. Uçuşun sabit uçlarını kullan, oyuncunun koşusunu değil.
        private double IncomingStrike(PS s)
        {
            double age = _tm - s.ReceivedAt;
            if (_b.Holder != s || age < 0 || age >= 1.2 || _b.Throw ||
                (s.ReceivedFrom < 0 && !IsVolley(s, ChanceType.BoxShot))) return 0;
            double dx = _b.FX1 - _b.FX0, dy = _b.FY1 - _b.FY0;
            double gx = (s.Team == 0 ? L : 0) - s.X, gy = 34 - s.Y;
            double lateral = Math.Abs(dx * gy - dy * gx) / Math.Max(0.1, Math.Sqrt(gx * gx + gy * gy));
            double speed = lateral / Math.Max(0.1, _b.FT1 - _b.FT0);
            return Clamp(speed / 20, 0, 1) * (1 - age / 1.2);
        }

        private bool IsVolley(PS s, ChanceType type) =>
            type == ChanceType.BoxShot && _b.IsCross && _b.Lofted && _b.Holder == s;

        // Vole, alçalarak gelen ortada kontrol yerine seçilir. Yerdeki topta
        // yakın, sakin bitiriş plaseyi, mesafe ve daralan süre sert vuruşu öne çıkarır.


        private ShotStyle ChooseStrike(PS s, ChanceType type, double distance, bool rounded)
        {
            if (type == ChanceType.Penalty || type == ChanceType.FreeKick ||
                type == ChanceType.Header || type == ChanceType.Corner) return ShotStyle.Other;
            if (IsVolley(s, type)) return ShotStyle.Volley;
            double poise = 0.45 * s.A.Fm(Attr.Composure) + 0.35 * s.A.Fm(Attr.Finishing)
                + 0.20 * s.A.Fm(Attr.Technique);
            double power = 0.65 * s.A.Fm(Attr.LongShots) + 0.35 * s.A.Fm(Attr.Strength);
            double place = 0.77 - 0.60 * Clamp((distance - 7) / 18, 0, 1)
                + 0.025 * (poise - power) - 0.22 * ClosingPressure(s)
                - 0.12 * IncomingStrike(s) + (rounded ? 0.18 : 0);
            return Rnd() < Clamp(place, 0.06, 0.96) ? ShotStyle.Placed : ShotStyle.Driven;
        }

        // Kalecinin kale merkezine giden hat üzerindeki konumunu vuruş anında oku.
        // Rastgele seçilen köşe, görüş açısı ve temas kalitesi ölçüsünde değişir.
        private static double HeaderTarget(int team, PS keeper, double x, double y,
            double target, double skill, double pressure)
        {
            double control = 0.45 * Clamp((skill - 10) / 10, 0, 1) / (1 + Math.Max(0, pressure));
            double offset = target - W / 2;
            if (keeper == null) return target - offset * control;
            double fraction = Clamp((Gx(team, keeper.X) - x) / Math.Max(0.1, L - x), 0, 1);
            double gap = Gy(team, keeper.Y) - (y + (W / 2 - y) * fraction);
            if (fraction <= 0 || Math.Abs(gap) > GoalHalf * fraction + 1)
                return target - offset * control;
            double side = Math.Sign(offset - gap * control);
            double corner = side * (GoalHalf - 1.1);
            return target + (corner - offset) * control;
        }

        /// <summary>SERBEST VURUŞ NİŞANI — karar (MatchFreeKickAim): vurucu kurayla düşen yanın köşesine nişan alır (direğin [1] m içi; çekiş serbest vuruş becerisine göre — 6'da yok, 18'de tam) ve
        /// topu BARAJIN ÜSTÜNDEN aşırtır: nişan çizgisi barajdan geçiyorsa nişan yüksekliği, barajın en uzun adamını (boy + sıçrama) [2] m payla aşacak kadar yükselir (üst direğin altına kadar);
        /// yetmezse topun kavisi yükselir (en çok [3] m — dönen değer). İsabeti vuruş hatası belirler (hata çarpanı [0]). Yeni kura çekilmez. [0] = 0: kapalı (nişan rastgele, hata ×0,76).</summary>
        private double FreeKickTarget(int team, double x, double y, double skill, ref double aimY, ref double aimHeight)
        {
            var c = _c.MatchFreeKickAim;
            double control = Clamp((skill - 6) / 12, 0, 1);
            double corner = W / 2 + (aimY >= W / 2 ? 1 : -1) * (GoalHalf - c[1]);
            aimY += (corner - aimY) * control;
            double need = 0, at = 0;
            foreach (var p in _wall)
            {
                if (!p.OnPitch || p.Team == team || p.Gk) continue;
                double f = (Gx(team, p.X) - x) / Math.Max(0.1, L - x);
                if (f <= 0.05 || f >= 0.95 || Math.Abs(Gy(team, p.Y) - (y + f * (aimY - y))) > 1.60) continue;   // barajın yanından geçecek top da (vuruş hatası payı) yüksekten gider
                double top = p.P.HeightCm * 0.01 + BallRadius + 0.015 * p.A.Fm(Attr.JumpingReach) + c[2];
                if (top > need) { need = top; at = f; }
            }
            if (need <= 0) return 0;
            double hump = 4 * at * (1 - at);
            aimHeight = Math.Max(aimHeight, Math.Min(2.15, (need - 1.48 * hump) / at));
            double z = at * aimHeight + 1.48 * hump;
            return z >= need ? 0 : Math.Min(c[3], (need - at * aimHeight) / hump);
        }

        /// <summary>NİŞAN SEÇİMİ — karar (MatchShotPick): ayakla vuruşta nişan kurayla çekilir (kale genişliğinde rastgele), sonra vurucunun becerisine göre kayar. Beceri = 0,6 × Finishing + 0,4 × Composure
        /// (yorgunluk, moral ve baskıyla — Execution). Nötr becerinin ([2]) ÜSTÜNDE vurucu kalecinin kapattığı yanı görür ve açık köşeye nişan alır: çekiş = [0] × (beceri − [2]) / ([3] − [2]) / (1 + [1] × baskı),
        /// köşe hedefi direğin [4] … [5] m içinde. ALTINDA nişan kalecinin kapattığı yere kayar ("kalecinin üstüne vurdu"): pay = [6] × ([2] − beceri) / ([2] − [7]). Kalecinin kapattığı yer: vurucudan kaleciye
        /// çizilen doğrunun kale çizgisini kestiği nokta; kaleci tam ortadaysa açık yan kuranın düştüğü yandır. Kale boşsa (kaleci çıkmış / geçilmiş) usta bitirici ortaya nişan alır. Kafa vuruşu
        /// (HeaderTarget), penaltı ve serbest vuruş kendi kuralıyla. Yeni kura çekilmez. [0] = 0: kapalı.</summary>
        private double FootTarget(PS s, PS keeper, bool open, double x, double y, double target, double pressure)
        {
            var c = _c.MatchShotPick;
            double see = TopSkill(Execution(s, 0.6 * s.A.Fm(Attr.Finishing) + 0.4 * s.A.Fm(Attr.Composure), pressure));   // üst düzey bitiricilik (MatchFinishTop): nötr değerin üstü yarı sayılır
            double level = see >= c[2] ? Clamp((see - c[2]) / Math.Max(0.1, c[3] - c[2]), 0, 1) : -Clamp((c[2] - see) / Math.Max(0.1, c[2] - c[7]), 0, 1);
            double offset = target - W / 2;
            if (keeper == null || open) return level > 0 ? target - offset * c[0] * level : target;   // boş kale: usta ortaya yuvarlar
            double fraction = Clamp((Gx(s.Team, keeper.X) - x) / Math.Max(0.1, L - x), 0, 1);
            if (fraction <= 0.02) return target;   // kaleci vurucunun gerisinde / hizasında: görülecek kapalı yan yok
            double cover = y + (Gy(s.Team, keeper.Y) - y) / fraction, lean = cover - W / 2;
            if (level <= 0)
                return target + (Clamp(cover, W / 2 - GoalHalf + 0.5, W / 2 + GoalHalf - 0.5) - target) * c[6] * -level;   // zayıf bitirici: kalecinin üstüne
            double control = c[0] * level / (1 + c[1] * Math.Max(0, pressure));
            double side = Math.Abs(lean) < 0.25 ? (offset >= 0 ? 1 : -1) : -Math.Sign(lean);
            double corner = W / 2 + side * (GoalHalf - (c[4] + (c[5] - c[4]) * level));
            return target + (corner - target) * control;
        }

        /// <summary>ÜST DÜZEY BİTİRİCİLİK (MatchFinishTop): beceri [0]'ın üstünde [1] katı sayılır; [0] = 0: kapalı.</summary>
        private double TopSkill(double skill)
        {
            var c = _c.MatchFinishTop;
            return c[0] > 0 && skill > c[0] ? c[0] + (skill - c[0]) * c[1] : skill;
        }

        private double ShotSkill(PS s, ChanceType type, double longWeight, bool rounded)
        {
            if (type == ChanceType.Header || type == ChanceType.Corner)
                return Execution(s, 0.75 * s.A.Fm(Attr.Heading) + 0.15 * s.A.Fm(Attr.Balance)
                    + 0.10 * s.A.Fm(Attr.Bravery), ClosingPressure(s));
            if (type == ChanceType.Penalty) return Execution(s, s.Comp[(int)Comp.Penalty], 0);
            if (type == ChanceType.FreeKick) return Execution(s, s.Comp[(int)Comp.FreeKick], 0);
            // Baskıda soğukkanlılık daha belirleyici. Ağırlıkların toplamını
            // ve antrenmanın vuruş üzerindeki etkisini koru.
            double stress = ClosingPressure(s);
            var keeper = _t[1 - s.Team].Gk;
            if (type == ChanceType.OneOnOne && !rounded && keeper != null && Gx(s.Team, keeper.X) > Gx(s.Team, s.X)
                && _tm >= keeper.DownUntil && _tm >= keeper.FlapUntil && _tm >= keeper.BeatenUntil)
            {
                double rush = Clamp((10 - Dist(s, keeper)) / 7, 0, 1);
                stress = Math.Max(stress, 0.75 + 0.25 * rush);
            }
            double longShot = s.Comp[(int)Comp.LongShot] + (0.18 * stress - 0.10) * 0.75
                * (s.A.Fm(Attr.Composure) - s.A.Fm(Attr.LongShots));
            // Topsuz oyun ve sezgi şut fırsatını yaratır. Aynı konumda ayakla
            // vuruş kalitesini yeniden artırmasınlar. Top yeni alındıysa ilk
            // dokunuş, yerleştikten sonra teknik daha çok ağırlık taşır.
            bool volley = IsVolley(s, type);
            double touch = volley ? 0 : 0.15 * Clamp(1 - (_tm - s.ReceivedAt) / 1.5, 0, 1);
            double finish = ((0.50 - 0.18 * stress) * s.A.Fm(Attr.Finishing)
                           + (0.10 + 0.18 * stress) * s.A.Fm(Attr.Composure)
                           + (0.40 - touch) * s.A.Fm(Attr.Technique)
                           + touch * s.A.Fm(Attr.FirstTouch));
            double skill = finish + longWeight * (longShot - finish);
            if (volley) skill += 0.18 * (s.A.Fm(Attr.Technique) - 12);
            double contact = volley ? s.A.Fm(Attr.Technique) :
                0.6 * s.A.Fm(Attr.FirstTouch) + 0.4 * s.A.Fm(Attr.Technique);
            skill += 0.14 * IncomingStrike(s) * (contact - 12);
            return Execution(s, skill - 2.6 * FootCost(s, Gx(s.Team, L), 34, stress), stress);
        }

        // Vuruşun kaleci düzlemine varışında uzanabileceği yatay mesafe.
        private double KeeperReach(PS gk, double seconds, double height, double targetY, ChanceType? kind = null)
        {
            double reflex = gk.A.Fm(Attr.Reflexes) / 20.0, agility = gk.A.Fm(Attr.Agility) / 20.0;
            double reaction = _c.MatchKeeperReactBase - _c.MatchKeeperReactReflex * reflex + 0.045 * Tire(gk) + 0.35 * FocusDelay(gk) + KeeperTimingDelay(gk, false);
            // YER TUTMA — karar (MatchKeeperSet): iyi yer tutan kaleci şuta HAZIR yakalanır (ağırlığı dengede, ayakları yerde), hamlesi erken başlar; kötü yer tutan hâlâ yer ararken yakalanır, geç kalır:
            // tepki süresi [0] × ([1] − Positioning) / 8 sn uzar / kısalır ([1] nötr değer: ligin ortalama kalecisi aynı kalır). Vuruşlarda geçerlidir (penaltı hariç: kaleci çizgide hazır bekler). [0] = 0: kapalı.
            if (kind != null && kind != ChanceType.Penalty && _c.MatchKeeperSet[0] > 0) reaction += _c.MatchKeeperSet[0] * (_c.MatchKeeperSet[1] - gk.A.Fm(Attr.Positioning)) / 8.0;
            // KORNERDE KALABALIK — karar (MatchCornerKeeperLate): korner kafasında kaleci topu geç görür (önü kalabalık, vuruş yakından ve aniden gelir): tepkisi bu kadar saniye gecikir. 0: kapalı.
            if (kind == ChanceType.Corner && _c.MatchCornerKeeperLate > 0) reaction += _c.MatchCornerKeeperLate;
            double time = Math.Max(0, seconds - reaction);
            double build = Clamp((gk.P.HeightCm - 182) / 100.0, -0.15, 0.20);
            double span = _c.MatchKeeperSpanBase + build + _c.MatchKeeperSpanReflex * reflex + Math.Min(_c.MatchKeeperDiveMax, time * (_c.MatchKeeperDiveSpeed + _c.MatchKeeperDiveAgility * agility));
            double vertical = Math.Max(0, height - (1.28 + 0.42 * gk.A.Fm(Attr.AerialReach) / 20.0 + build));
            // BİRE BİR — karar (MatchKeeperOneOnOne): bire bir vuruşta kalecinin kapattığı alan One on Ones'a bağlıdır — uzanması [0] × (One on Ones − [1]) / 8 m büyür ya da küçülür
            // (kendini büyütme, doğru anda yere yatma); [1] nötr değerdir (ortalama kaleci aynı kalır). Öbür vuruşlarda etkisi yoktur. [0] = 0: kapalı.
            if (kind == ChanceType.OneOnOne && _c.MatchKeeperOneOnOne[0] > 0) span += _c.MatchKeeperOneOnOne[0] * (gk.A.Fm(Attr.OneOnOnes) - _c.MatchKeeperOneOnOne[1]) / 8.0;
            // Hamlenin ürettiği hız zaten dalış mesafesine dahil. Sadece vuruştan önceki
            // yanal hız kaleciye ek mesafe sağlayabilir veya ters ayakta bırakabilir.
            bool inFlight = _shot != null && _keeperAtKick == gk.P.Id;
            double v = inFlight ? _keeperStartVY : gk.VY;
            double y = inFlight ? _keeperStartY : gk.Y;
            double momentum = Clamp(v * Math.Sign(targetY - y) * Math.Min(0.2, seconds), -0.55, 0.55);
            if (_tm < gk.DownUntil)
            {
                double grounded = Clamp((gk.DownUntil - _tm) / Math.Max(0.15, seconds), 0, 1);
                span *= 1 - 0.40 * grounded;
                vertical += 0.3 * grounded;
            }
            return Clamp(span + momentum - vertical * 0.58, 0.28, _c.MatchKeeperReachMax);
        }

        private static double CatchChance(PS keeper, double basis, double stretch, double speed)
        {
            double handling = (keeper.A.Fm(Attr.Handling) - 12) / 10.0;
            return Clamp(basis + 0.17 * handling - 0.27 * Math.Max(0, stretch - 0.45)
                - 0.012 * (speed - 21) + 0.25 * keeper.Prep.Keeper, 0.03, 0.94);
        }

        private double _saveStretch, _blockOffset;

        private static double FreeKickZ(double height, double fraction) =>
            height * fraction + 1.48 * DMath.Sin(Math.PI * fraction);

        private (double chance, double fraction) WallContact(int team, double sx, double sy, double aim, double height)
        {
            double best = 0, where = 0;
            foreach (var player in _wall)
            {
                if (!player.OnPitch || player.Team == team || player.Gk) continue;
                double fraction = (Gx(team, player.X) - sx) / Math.Max(0.1, L - sx);
                if (fraction <= 0 || fraction >= 1) continue;
                double gap = Math.Abs(Gy(team, player.Y) - (sy + fraction * (aim - sy)));
                if (gap > 0.75) continue;
                double reach = player.P.HeightCm / 100.0 + 0.015 * player.A.Fm(Attr.JumpingReach);
                double contact = Clamp((0.75 - gap) / 0.42, 0, 1)
                    * Clamp((reach + 0.18 - FreeKickZ(height, fraction)) / 0.35, 0, 1);
                if (contact > best) { best = contact; where = fraction; }
            }
            return (Clamp(best * _c.MatchFreeKickWall, 0, 1), where);
        }

        // Aynı ayar sınırları içinde kalır. Sabit veya kapalı aralıkları korur.
        private double ParryRange(double[] range, double fallback, double bias)
        {
            if (range == null || range.Length < 2) return Range(range, fallback);
            double u = Rnd();
            u += Clamp(bias, -0.95, 0.95) * u * (1 - u);
            return range[0] + (range[1] - range[0]) * u;
        }

        private double FinishChance(double baseLogit, double finC, double gkv, double pressure, bool freeKick, bool header)
        {
            double q = MatchRatings.Logistic(baseLogit
                + (freeKick ? _c.MatchFreeKickSlope : header ? _c.MatchHeaderSlope : _c.MatchFinishSlope) * (finC - 12)
                - _c.MatchKeeperSlope * (gkv - 12) - _c.MatchPressureSlope * pressure);
            return Clamp(q, 0.005, 0.95);
        }

        private static double PlacedControl(PS shooter) =>
            Clamp((shooter.A.Fm(Attr.Technique) + shooter.A.Fm(Attr.Composure)) / 40.0, 0, 1);

        // Vuruşta yalnız niyet ve tahmin hazırlanır. Kalıcı sonuç temasla oluşur.
        private void Shoot(PS shooter, ChanceType type, PS assist)
        {
            if (_shot != null) return;
            var att = _t[shooter.Team]; var def = _t[1 - shooter.Team];
            double sx = Gx(shooter.Team, shooter.X), sy = Gy(shooter.Team, shooter.Y);
            double dg = Dist(sx, sy, L, 34);
            // Geç bayrakta uçuş oynatılır, iptal edilen aksiyon maç ve oyuncu istatistiklerine yazılmaz.
            MarkOffside(shooter, null);
            if (ScreensKeeper(def.Gk)) return;
            bool lateShot = _lateP != null && _lateP.Team == att.Index;
            if (Diag && !lateShot) { DiagShot(shooter); if (_dirLostTeam == 1 - shooter.Team && _tm - _dirLostAt <= 10.0) { DbgDir[_dirLostTeam, 3]++; DbgDir[_dirLostTeam, 4] += (long)(1000 * Xg(shooter, type, out _)); } if (_dribWinTeam == shooter.Team && _tm - _dribWinAt <= 6.0) { DbgDrib[shooter.Team, 6]++; DbgDrib[shooter.Team, 7] += (long)(1000 * Xg(shooter, type, out _)); } }
            // pozisyon türü: kesme pası = çizgi dibinden / yarı alandan (84 m+, orta çizgiden 12 m+ dışarıdan) geriye gelen pasla 3 sn içinde ceza sahası önünde / içinde vuruş; bire bir; uzaktan; ceza sahası şutu
            bool fromCutBack = assist != null && _tm - shooter.ReceivedAt < 3.0 && shooter.AssistFromX > 84 && Math.Abs(shooter.AssistFromY - 34) > 12 && shooter.AssistFromX > sx + 1 && dg < 22;
            bool outside = sx < 88.5 || Math.Abs(sy - 34) > 20.16;   // ceza sahası dışından vuruş: uzaktan şut niteliği (LongShot bileşiği) sayılır
            bool rounded = type == ChanceType.OneOnOne && _tm <= shooter.RoundedUntil; shooter.RoundedUntil = -1e9;   // kaleciyi geçip vuruyor (TryRoundKeeper)
            if (type == ChanceType.BoxShot && !IsVolley(shooter, type)) type = dg > 25 ? ChanceType.LongShot : fromCutBack ? ChanceType.CutBack : IsOneOnOne(shooter, sx, dg) || sx > 94 && dg < 9 && NearestOutfield(1 - shooter.Team, shooter.X, shooter.Y, 4.0) == null && Blockers(shooter) == 0 ? ChanceType.OneOnOne : ChanceType.BoxShot;   // bire bir: kaleciyle karşı karşıya (konide ve 3 m'de saha oyuncusu yok), eskiden yalnız altıpas çevresi (94 m+, 9 m) sayılıyordu
            if (!lateShot && Diag && type == ChanceType.OneOnOne) { DbgOne[0]++; DbgOne[1] += dg; if (_tm - shooter.ReceivedAt < 1.0) DbgOne[2]++; if (shooter.AssistFromX > 0 && shooter.AssistFromX < sx - 8) DbgOne[3]++; if (shooter.CarryM > 5) DbgOne[4]++; if (Math.Abs(sy - 34) > 12) DbgOne[5]++; if (shooter.ReceivedFrom < 0) DbgOne[6]++; if (_b.LastTeam != shooter.Team) DbgOne[7]++; if (shooter.AssistFromX > 84 && Math.Abs(shooter.AssistFromY - 34) > 12) DbgOne[8]++; if (sx > 94) DbgOne[9]++; }
            if (!lateShot && Diag)
            {
                DbgP(shooter, 0);
                if (type == ChanceType.Penalty || type == ChanceType.FreeKick || type == ChanceType.Corner) DbgP(shooter, 6);
                else { if (assist != null) DbgP(shooter, 1); else DbgP(shooter, 2); if (shooter.CarryM > 5) DbgP(shooter, 3); if (_tm - shooter.ReceivedAt < 1.0) DbgP(shooter, 4); if (type == ChanceType.Header) DbgP(shooter, 14); }
            }
            double xg = Xg(shooter, type, out double pressure, out double geometry);
            double stride = type == ChanceType.BoxShot || type == ChanceType.CutBack ||
                type == ChanceType.OneOnOne || type == ChanceType.LongShot ? StrikeMotion(shooter) : 0;
            xg *= 1 - 0.32 * stride;
            if (IsVolley(shooter, type)) xg *= 0.78;
            if (!lateShot && Diag && shooter.WideAtt && type != ChanceType.Penalty && type != ChanceType.FreeKick) { var mdp = Nearest(1 - shooter.Team, shooter.X, shooter.Y, 3.5); DbgWing[46]++; DbgWing[47] += (long)(dg * 10); DbgWing[48] += (long)(Math.Abs(sy - 34) * 10); DbgWing[49] += Blockers(shooter) * 10; if (mdp != null && Dist(mdp, shooter) < 2.5) DbgWing[50]++; if (sx > 88.5 && Math.Abs(sy - 34) < 20.16) DbgWing[52]++; if (_tm - shooter.ReceivedAt < 0.7) DbgWing[53]++; DbgWing[51] += (long)(xg * 1000); }
            if (!lateShot && Diag) { System.Threading.Interlocked.Increment(ref DbgShot[0]); if (shooter.Row == 0) { System.Threading.Interlocked.Increment(ref DbgShot[1]); System.Threading.Interlocked.Increment(ref DbgShot[2 + shooter.GainKind]); if (sx > 99 && Math.Abs(sy - 34) < 10) System.Threading.Interlocked.Increment(ref DbgShot[8]); if (xg < 0.08) System.Threading.Interlocked.Increment(ref DbgShot[9]); if (_tm - shooter.ReceivedAt < 1.0) System.Threading.Interlocked.Increment(ref DbgShot[10]); if (shooter.CarryM > 5) System.Threading.Interlocked.Increment(ref DbgShot[11]); if (type == ChanceType.Header || type == ChanceType.Corner) System.Threading.Interlocked.Increment(ref DbgShot[12]); if (_tm - _lastShotTm < 5.0) System.Threading.Interlocked.Increment(ref DbgShot[13]); } if (shooter.Row == 0 && shooter.LooseSrc >= 0) System.Threading.Interlocked.Increment(ref DbgShot2[shooter.LooseSrc]); _lastShotTm = _tm; }
            // Ceza alanı çizgisi vuruş gücünü aniden değiştirmez. 12–24 m arasında ayakla
            // vuruşta uzak şut tekniğine geç. Bire bir, kafa ve duran top kendi tekniğini kullanır.
            double longWeight = type == ChanceType.BoxShot || type == ChanceType.CutBack || type == ChanceType.LongShot
                ? Clamp((dg - 12) / 12, 0, 1) : 0;
            double fin = ShotSkill(shooter, type, longWeight, rounded) + Occasion(shooter, type == ChanceType.Penalty);
            fin += stride * (0.16 * (shooter.A.Fm(Attr.Balance) - 12) + 0.08 * (shooter.A.Fm(Attr.Technique) - 12));
            // ÜST DÜZEY BİTİRİCİLİK — karar (MatchFinishTop): vuruşun kendisinde (isabet, topun hızı, nişan) beceri [0]'ın üstünde [1] katı sayılır — 15 ve 0,5 ile 19 → 17, 20 → 17,5
            // (kimse her pozisyonu gole çevirmez); [0]'a kadar değişmez. Ayakla vuruş, kafa ve penaltıda geçerlidir; serbest vuruşta uygulanmaz. Raporlanan tahmin (q) ham beceriyle kalır.
            double hit = type == ChanceType.FreeKick ? fin : TopSkill(fin);
            var gk = def.Gk;
            double gkv = gk == null ? 3 : Eff(gk, type == ChanceType.Header || type == ChanceType.Corner ? gk.Comp[(int)Comp.GkAerial] : gk.Comp[(int)Comp.GkStop]);
            bool freeKick = type == ChanceType.FreeKick;   // serbest vuruş: vurucunun niteliği tam sayılır (15 üstü yarılanmaz, yıldız freni yok), eğimi ayrı (MatchFreeKickSlope) — iyi frikikçi belirgin fark eder
            // Açık oyunda vuruş becerisi logit eğrisine tam girer. Yüksek olasılıklarda
            // marjinal getiri zaten azalır. Penaltı ve hava topları ayrı kalibrasyonunu korur.
            bool separateScale = type == ChanceType.Penalty || type == ChanceType.Header || type == ChanceType.Corner;
            double finC = separateScale && fin > 15 ? 15 + (fin - 15) * 0.5 : fin;
            bool header = type == ChanceType.Header || type == ChanceType.Corner;   // kafa vuruşu: eğimi ayrı (MatchHeaderSlope — kafacının niteliği belirgin fark eder); orta / serbest vuruş kafasına ayrı gol payı (MatchHeaderBias)
 // Eski ölçüm şemasındaki ceza alanı.
            double baseLogit = MatchRatings.Logit(xg) + (type == ChanceType.Penalty ? 0 : _c.MatchFinishBias)
                + longWeight * _c.MatchLongShotBias + (type == ChanceType.Header ? _c.MatchHeaderBias : 0);
            // Ortalama vurucu ve kaleci için pozisyon değeri. Korner tabanı yeni kafa vuruşunda
            // 3.252 korner denemesinin toplam gol olasılığına göre güncellendi.
            // Gerçek oyuncu, vuruş hedefi, baraj teması ve sonuç bu referansı değiştirmez.
            if (type != ChanceType.Penalty)
            {
                double reference = type switch
                {
                    ChanceType.FreeKick => -0.415,
                    ChanceType.Header => -0.18,
                    ChanceType.Corner => -0.164,
                    ChanceType.BoxShot => -0.137 - 0.19 * longWeight,
                    ChanceType.OneOnOne => -0.17,
                    _ => -0.24 - 0.19 * longWeight
                };
                xg = MatchRatings.Logistic(baseLogit + reference);
            }
            double q = FinishChance(baseLogit, finC, gkv, pressure, freeKick, header);
            // kaleci yerinde mi: şutun uçuş süresinde (uzaklık / 24 m/s) kaleye dönemeyecek kadar çıkmışsa kale boştur — izin 4,5 m (açı kapatan kalecinin normal yeri + uzanma) + 6 m/s × uçuş; kaleden uzaklaşırken koşuyorsa
            // dönüş payı (hızı × 0,6 sn) uzaklığa eklenir. Kaleyi bulan şut kurtarılamaz, goldür; boş kaleye nişan da daha iyi tutar (0,55 + 0,015 × (bitirici − 10)). Beklenen gol de buna göre: q + (1 − q) × isabet
            double gkOff = gk == null ? 99 : (L - 0.8) - Gx(shooter.Team, gk.X) + Math.Max(0, -(shooter.Team == 0 ? gk.VX : -gk.VX)) * 0.6;
            bool flap = gk != null && _tm < gk.FlapUntil && type != ChanceType.Penalty;   // kaleci havadan topu ıskaladı (KeeperClaim): kale boş
            bool gkClose = !rounded && !flap && gk != null && Dist(gk, shooter) < 4.0 && Gx(shooter.Team, gk.X) > sx;   // kaleci vurucunun dibinde ve kale tarafında: açıyı kapatmış, çıkık sayılmaz; kurtarış gövdesiyle olur
            KeeperScreen(shooter, gk, out bool inLane);
            bool gkOut = rounded || flap || type != ChanceType.Penalty && !gkClose && !inLane && gkOff > 4.5 + 6.0 * (dg / 24.0);
            // Rapor için kalecinin konumu şuttan önce bilinir. Tahmin, fiziksel sonucu seçmez.
            double Midpoint(double[] r) => FinishMidpoint(r, xg);
            if (gkOut) xg += (1 - xg) * 0.55;
            if (rounded) xg = Math.Max(xg, Midpoint(_c.MatchRoundFinish));
            if (gkOut) q = Clamp(q + (1 - q) * Clamp(0.55 + 0.015 * (fin - 10), 0.3, 0.8), 0.005, 0.97);
            if (rounded) q = Clamp(Math.Max(q, FinishMidpoint(_c.MatchRoundFinish, q)), 0.005, 0.97);   // kaleciyi geçen boş kaleye vurur: isabet MatchRoundFinish aralığından
            // Yana açılmış kaleci: kalenin hâlâ erişilebilen bölümünü ve şut yolunu koru.
            bool stranded = false;
            double openFinish = 1;
            if (!gkOut && !gkClose && gk != null && (type == ChanceType.BoxShot || type == ChanceType.CutBack || type == ChanceType.OneOnOne))
            {
                double space = GoalOpening(shooter, gk, sx, sy, dg, out double open);
                if (open > 0)
                {
                    double target = Midpoint(_c.MatchKeeperCaughtFinish);
                    double finish = FinishMidpoint(_c.MatchKeeperCaughtFinish, q) + 0.012 * (finC - 12);
                    openFinish = Math.Max(q, finish);
                    xg += space * Math.Max(0, target - xg);
                    q = Clamp(q + space * Math.Max(0, finish - q), 0.005, 0.97);
                    if (open >= 0.999) { gkOut = true; stranded = true; }
                }
            }
            // İkinci şutta avantaj, kalecinin ayağa kalkmasına kalan süre ve topun varış süresine bağlı.
            bool rebound = false;
            if (!gkOut && gk != null && _tm < gk.DownUntil && type != ChanceType.Penalty && type != ChanceType.FreeKick && type != ChanceType.Corner)
            {
                var dd = _c.MatchParryDownDist; double d0 = dd != null && dd.Length > 0 ? dd[0] : 8, d1 = dd != null && dd.Length > 1 ? dd[1] : d0;
                double near = d1 > d0 ? Clamp((d1 - dg) / (d1 - d0), 0, 1) : dg <= d0 ? 1 : 0;
                if (near > 0)
                {
                    double flight = Math.Max(0.3, Dist(shooter, gk) / (header ? 14 : 22)) / BallK;
                    double exposed = near * Clamp((gk.DownUntil - _tm) / flight, 0, 1);
                    xg += exposed * Math.Max(0, Midpoint(_c.MatchParryDownFinish) - xg);
                    q += exposed * Math.Max(0, FinishMidpoint(_c.MatchParryDownFinish, q) - q);
                    q = Clamp(q, 0.005, 0.97);
                    rebound = true;
                }
            }
            // Vuruş hedefi, isabet ve kalecinin müdahalesinden önce seçilir.
            xg = Clamp(xg, 0, 0.97);
            double speedAtKick = header ? 12 + 4 * Rnd() : type == ChanceType.Penalty ? 22 + 4 * Rnd()
                : freeKick ? 20 + 6 * Rnd() : Clamp(16 + 10 * hit / 20.0 + (dg > 20 ? 3 : 0) + Gauss() * 2.5, 14, 32);
            // Temiz kafa teması topun çıkış hızını artırır. Aynı gelen top için
            // temas farkı korunur, beceri şut dağılımını da etkilemeye devam eder.
            if (header) speedAtKick += 0.35 * (Clamp(hit, 8, 20) - 15);
            double startX = Gx(shooter.Team, _b.X), startY = Gy(shooter.Team, _b.Y);
            double aimY = 34 + (Rnd() * 2 - 1) * 3.42, aimHeight = 0.15 + 2.10 * Rnd();
            double lift = 0;
            if (header)
                aimY = HeaderTarget(shooter.Team, gk, startX, startY, aimY, hit, pressure);
            else if (freeKick && _c.MatchFreeKickAim[0] > 0)
                lift = FreeKickTarget(shooter.Team, startX, startY, fin, ref aimY, ref aimHeight);
            else if (_c.MatchShotPick[0] > 0 && type != ChanceType.Penalty && !freeKick)
                aimY = FootTarget(shooter, gk, gkOut, startX, startY, aimY, pressure);
            var strike = ChooseStrike(shooter, type, dg, rounded);
            if (strike == ShotStyle.Placed)
            {
                speedAtKick = Clamp(speedAtKick - 3.0, 13, 26);
                // İyi teknikle köşeyi ararken topu daha alçakta tutabilir.
                double control = PlacedControl(shooter);
                aimY += Math.Sign(aimY - 34) * (3.42 - Math.Abs(aimY - 34)) * 0.26 * control;
                aimHeight *= 0.80;
            }
            else if (strike == ShotStyle.Driven)
            {
                speedAtKick = Clamp(speedAtKick + 2.6 + 0.17 * (shooter.A.Fm(Attr.Strength) - 12), 16, 32);
                aimY = 34 + (aimY - 34) * 0.92;
            }
            else if (strike == ShotStyle.Volley)
            {
                speedAtKick = Clamp(speedAtKick + 0.16 * (shooter.A.Fm(Attr.Technique) - 12), 14, 30);
            }
            if (!lateShot && strike != ShotStyle.Other)
                OnSkillSample?.Invoke(shooter.P.Id, strike == ShotStyle.Placed ? "Placed" :
                    strike == ShotStyle.Driven ? "Driven" : "Volley", speedAtKick);
            double meetX = L, meetY = 34, stretch = 0;
            if (gk != null && !gkOut)
            {
                double keeperX = Gx(shooter.Team, gk.X);
                meetX = Math.Min(L, Math.Max(startX + 0.1, keeperX));
                double fraction = Clamp((meetX - startX) / Math.Max(0.1, L - startX), 0, 1);
                meetY = startY + (aimY - startY) * fraction;
                double seconds = Math.Max(0.3, Dist(startX, startY, meetX, meetY) / speedAtKick) / BallK;
                double y = Gy(shooter.Team, meetY);
                double z = freeKick ? FreeKickZ(aimHeight, fraction) : aimHeight * fraction;
                double reach = KeeperReach(gk, seconds, z, y, type);
                stretch = Dist(keeperX, gk.Y, meetX, y) / reach;
                // Kalecinin yetişememesi hem yanal açıklıkta hem uzanma zorluğunda sayılmasın.
                double placement = q * (-0.17 + 0.23 * Clamp(stretch, 0, 2.1));
                if (type == ChanceType.Penalty) placement *= 1 - q;
                if (openFinish < 1) placement = Math.Min(placement, 0.75 * Math.Max(0, openFinish - q));
                q = Clamp(q + placement, 0.005, 0.97);
            }
            var wall = freeKick ? WallContact(shooter.Team, startX, startY, aimY, aimHeight) : (chance: 0.0, fraction: 0.0);
            q *= 1 - wall.chance;
            var estimate = ShotForecast(type, dg, xg, q, gkOut);
            KickShot(new FlyingShot
            {
                Shooter = shooter, Assist = assist, Type = type, Cancel = lateShot, Flap = flap,
                Stranded = stranded, Rounded = rounded, Open = gkOut, Rebound = rebound,
                Outside = outside, Header = header, Geometry = geometry, Probability = estimate.q, Distance = dg, DangerAtKick = xg,
                Beaten = header && _c.MatchHeaderFree > 0 ? _aerialLoser : null, Lift = lift
            }, strike, aimY, aimHeight, estimate.xg, speedAtKick, hit, pressure, stride);
            // Topa sahip olma olayı, adımın ortasında oluşacak temastan önce yer almalı.
            if (!lateShot && (_chain == null || _chain.Team != shooter.Team)) StartChain(shooter.Team);
        }

        private void CompleteShot(FlyingShot shot, ShotOutcome outcome, double at, PS contact)
        {
            var start = shot.Intent;
            var shooter = shot.Shooter; var assist = shot.Assist; var type = shot.Type;
            var att = _t[shooter.Team]; var def = _t[1 - shooter.Team]; var gk = def.Gk;
            double xg = start.Xg, q = shot.Probability, dg = shot.Distance;
            bool header = shot.Header, freeKick = type == ChanceType.FreeKick, outside = shot.Outside;
            bool rounded = shot.Rounded, stranded = shot.Stranded, flap = shot.Flap, gkOut = shot.Open, rebound = shot.Rebound;
            double aimY = Gy(shooter.Team, shot.FramesHit > 0 ? _b.FY1 : start.AimY);
            double aimHeight = shot.FramesHit > 0 ? _b.Z : start.AimHeight;
            double speedAtKick = start.Speed, stretch = _saveStretch;
            _missOver = _b.Z + 2 * BallRadius > GoalHeight;
            _missWide = Math.Max(0, Math.Abs(_b.Y - W / 2) - GoalHalf);
            OnShotContext?.Invoke(outside, xg, 0);
            OnShotEstimate?.Invoke(att.Index, shot.Geometry, xg, q, false, outcome == ShotOutcome.Goal);
            att.Stats.Shots++; att.Stats.Xg += xg; shooter.Rec.Shots++;
            att.FlowShots.Add((_tm, xg));   // oyunun gidişi (MatchAiFlow): yapay zekâ menajerin okuduğu şut dengesi
            if (type != ChanceType.Penalty && !freeKick) ObserveChance(shooter, shot.DangerAtKick);
            if (Diag) { DbgPacked[att.Index, Math.Min(10, Packed(att.Index))]++; DbgPackedXg[att.Index, Math.Min(10, Packed(att.Index))] += xg; }
            if (_cntOwnHalf && _chain != null && _tm - _chain.StartSecond <= 15) { DbgCounter[att.Index, 2]++; DbgCounter[att.Index, 3] += (long)Math.Round(xg * 1000); _cntOwnHalf = false; }
            _chain.Shot = true; _chain.Xg = Math.Max(_chain.Xg, xg);
            if (xg >= 0.20) { att.Stats.BigChances++; _chain.Highlight = Math.Max(_chain.Highlight, 3); } else _chain.Highlight = Math.Max(_chain.Highlight, 2);
            if (assist != null && type != ChanceType.Header && type != ChanceType.Corner) { assist.Rec.ChancesCreated++; assist.Rec.Points += 0.08; }
            if ((freeKick || outside) && (outcome == ShotOutcome.Goal || outcome == ShotOutcome.Saved || outcome == ShotOutcome.Post)) _chain.Highlight = Math.Max(_chain.Highlight, 3);   // kaleyi bulan uzaktan şut / serbest vuruş her zaman haylayt
            string who = Surname(shooter.P.Name), kind = ChanceLabel(type);
            double? value = null;
            if ((outcome == ShotOutcome.Goal || outcome == ShotOutcome.Saved))
            {
                value = ExpectedOnTarget(xg, type, aimY - 34, aimHeight, speedAtKick);
                if (value.HasValue)
                {
                    _onTarget[att.Index].sum += value.Value;
                    _onTarget[att.Index].measured++;
                }
                else _onTarget[att.Index].missing++;
                if (gk != null && gk.OnPitch)
                {
                    double credit = KeeperShotPoints(value ?? xg, outcome == ShotOutcome.Saved,
                        flap || stranded);
                    gk.Rec.Points += credit;
                    OnSkillSample?.Invoke(gk.P.Id, outcome == ShotOutcome.Saved ? "SavePoints" : "ConcededPoints", credit);
                }
                OnTargetTrajectory?.Invoke(aimY - 34, aimHeight, speedAtKick, false);
            }
            if (outcome == ShotOutcome.Blocked) att.Stats.Blocked++;
            if (outcome == ShotOutcome.Saved)
            {
                gk.Rec.Saves++; att.Stats.OnTarget++; shooter.Rec.OnTarget++;
                shooter.Rec.Points += 0.02;
            }
            // Aynı fırsatı kaçırmak, bitiriciliği yüksek diye oyuncuya daha sık ceza getirmesin.
            // Algılanan tehlike ve moral, rapor kalibrasyonunu ikinci kez sahaya taşımasın.
            if (outcome != ShotOutcome.Goal && shot.DangerAtKick >= 0.20) { shooter.Rec.Points -= 0.15; Bump(shooter, -0.30); if (outcome == ShotOutcome.Saved && gk != null) Bump(gk, 0.15); }   // kaçan büyük pozisyon vurucuyu üzer (−0,30); büyük kurtarış kaleciyi canlandırır (+0,15)
            var lane = LaneOf(shooter.Team, shooter.Y);
            if (Diag && type != ChanceType.Penalty) { int db = dg < 6 ? 0 : dg < 11 ? 1 : dg < 16.5 ? 2 : dg < 20 ? 3 : dg < 25 ? 4 : 5; System.Threading.Interlocked.Increment(ref DbgDist[db]); if (outcome == ShotOutcome.Goal) System.Threading.Interlocked.Increment(ref DbgDist[6 + db]); if (shooter.Row == 0) System.Threading.Interlocked.Increment(ref DbgDist[12 + db]); else if (shooter.Row >= 2) System.Threading.Interlocked.Increment(ref DbgDist[18 + db]); }
            // Geç bayrak sürerken atılan gol sayılmaz: top ağlara gider (uçuş golle aynı), skor ve istatistik değişmez; top ağa girince düdük (ShotLanded → LateOffsideTick)
            if (outcome == ShotOutcome.Goal)
            {
                _scorer = shooter; _celebKind = _rng.Next(5);
                att.Stats.OnTarget++; shooter.Rec.OnTarget++;
                RecordGoal(att.Index, shooter, assist, MatchEventType.Goal, lane, type, xg,
                    $"{who} ({kind}{(assist != null ? ", assist " + Surname(assist.P.Name) : "")}{(rounded ? ", after rounding the keeper" : stranded ? ", with the keeper stranded" : flap ? ", after the keeper missed the cross" : gkOut ? ", into an empty net" : rebound ? ", on the rebound" : "")})");
            }
            else
            {
                if (outcome == ShotOutcome.Saved)
                {   // kurtarış türü topun kaleciye kadar gittiği yola göre (MatchSaveCatchDist arasında): yakından vurulan top tutulmaz, çoğu yumruklanır / gövdeden seker (MatchSaveCatch = tutma payı, MatchSaveTipShare = tutulmayanın kornere giden payı)
                    double travel = gk != null ? Math.Min(dg, Dist(gk, shooter)) : dg;
                    double pCatch = LerpC(_c.MatchSaveCatch, _c.MatchSaveCatchDist, travel, 0.45), pTip = LerpC(_c.MatchSaveTipShare, _c.MatchSaveCatchDist, travel, 0.545);
                    pCatch = CatchChance(gk, pCatch, stretch, speedAtKick);
                    double rs = Rnd(); _saveKind = rs < pCatch ? 0 : rs < pCatch + (1 - pCatch) * pTip ? 1 : 2;   // 0 tutar · 1 kornere çeler · 2 önüne yumruklar / çeler
                }
                string how = outcome == ShotOutcome.Saved ? (_saveKind == 0 ? $"caught by {(gk != null ? Surname(gk.P.Name) : "the keeper")}" : _saveKind == 1 ? $"tipped by {(gk != null ? Surname(gk.P.Name) : "the keeper")}" : $"punched clear by {(gk != null ? Surname(gk.P.Name) : "the keeper")}") : outcome == ShotOutcome.Blocked ? "blocked" : outcome == ShotOutcome.Post ? "hits the post" : _missOver ? "over the bar" : _missWide < 1.6 ? "just wide" : "wide";
                Emit(MatchEventType.Chance, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: false, chance: type, xg: xg, outcome: outcome, text: $"{who} — {kind}, {how}");
            }
            var e = _r.Events[_r.Events.Count - 1];
            e.Dist = dg;
            e.At = at; e.Second = (int)at;
            (e.Minute, e.Added) = _r.MinuteOf(e.Second, _period == 4 ? _lastPlay : _period);
            e.Measurement = new ShotMeasurement(q, value, gk != null && gk.OnPitch ? gk.P.Id : -1, at, false,
                start, contact?.P.Id ?? -1, _b.X, _b.Y, _b.Z);
            if (KeepFrames) _frameImpact = e.Measurement;
        }

        private double _lastGoalTm;   // Son gole verilen taktik ve ruh hâli tepkileri için.
        private bool _missOver; private double _missWide; private int _saveKind;   // son isabetsiz şut üstten mi (yorum ve uçuş yüksekliği); son kurtarışın türü (0 tutar · 1 kornere · 2 yumruk)
        private void BlockRebound(int team)
        {
            TouchBall(_shotBlocker);
            _intercept = _shotBlocker.P.Id;
            double dx = _b.FX1 - _b.FX0, dy = _b.FY1 - _b.FY0;
            double dt = Math.Max(0.001, (_b.FT1 - _b.FT0) * BallK);
            double side = Clamp(_blockOffset, -1, 1), nx = -Math.Sqrt(Math.Max(0, 1 - side * side));
            double vx = Math.Abs(dx) / dt, vy = (team == 0 ? dy : -dy) / dt;
            double dot = Math.Min(0, vx * nx + vy * side);
            double k = team == 0 ? 1 : -1;
            Loose(_b.X, _b.Y, k * (vx - 1.55 * dot * nx) * 0.55, k * (vy - 1.55 * dot * side) * 0.55,
                1 - team, _b.Z, Math.Min(3, 0.10 * vx), 10);
        }

        private const double NetDepth = 1.75, NetHalf = 3.40;
        private double _netT0 = -1; private readonly double[] _netX = new double[4], _netY = new double[4], _netZ = new double[4];
        private void BallIntoNet(int team)
        {
            // hücum eden takımın bakışıyla: kale çizgisi x = L, kale ortası y = 34
            double sx = Gx(team, _b.FX0), sy = Gy(team, _b.FY0), ex = Gx(team, _b.FX1), ey = Gy(team, _b.FY1);
            double dx = ex - sx, dy = ey - sy, len = Math.Sqrt(dx * dx + dy * dy);
            double speed = len / Math.Max(0.05, _b.FT1 - _b.FT0);
            if (len < 0.5 || dx / len < 0.05) { dx = 1; dy = 0; } else { dx /= len; dy /= len; }
            double y0 = Clamp(ey, 34 - NetHalf, 34 + NetHalf);
            double toBack = NetDepth / dx;
            double toSide = Math.Abs(dy) < 1e-6 ? double.MaxValue : ((dy > 0 ? 34 + NetHalf : 34 - NetHalf) - y0) / dy;
            bool side = toSide < toBack; double run = side ? toSide : toBack;
            double cx = L + dx * run, cy = y0 + dy * run, cz = Clamp(_b.Z, 0, 2.3);
            if (side) cx = Math.Max(cx, L + 0.6);   // direğin dibinden giren top yan ağa içeride değer
            double rdx = side ? dx : -dx, rdy = side ? -dy : dy;
            double back = Clamp(0.25 + 0.02 * speed, 0.35, 0.80), hop = Clamp(0.10 + 0.12 * cz, 0.10, 0.38);
            double KeepX(double x) => Clamp(x, L + 0.45, L + NetDepth);
            double KeepY(double y) => Clamp(y, 34 - NetHalf + 0.2, 34 + NetHalf - 0.2);
            _netX[0] = cx; _netY[0] = cy; _netZ[0] = cz;
            _netX[1] = KeepX(cx + rdx * back); _netY[1] = KeepY(cy + rdy * back); _netZ[1] = 0;
            _netX[2] = KeepX(cx + rdx * (back + 0.22)); _netY[2] = KeepY(cy + rdy * (back + 0.22)); _netZ[2] = hop;
            _netX[3] = KeepX(cx + rdx * (back + 0.35)); _netY[3] = KeepY(cy + rdy * (back + 0.35)); _netZ[3] = 0;
            for (int i = 0; i < 4; i++) { _netX[i] = Gx(team, _netX[i]); _netY[i] = Gy(team, _netY[i]); }
            _netT0 = _tm; _b.X = _netX[0]; _b.Y = _netY[0]; _b.Z = _netZ[0];
        }

        /// <summary>Ağdaki topun sonraki adımları (ölü top): çarpma noktası → yere iniş → küçük sekme → duruş, adım başına bir nokta. Santraya dönüş ya da başka bir duran top başlayınca biter.</summary>
        private void NetBallTravel()
        {
            if (_netT0 < 0) return;
            if (_restart != Restart.None || _kickOffWalk) { _netT0 = -1; return; }
            double s = (_tm - _netT0) / Dt; int i = (int)Math.Floor(s + 1e-9);
            if (i >= 3) { _b.X = _netX[3]; _b.Y = _netY[3]; _b.Z = 0; _netT0 = -1; return; }
            if (i < 0) i = 0;
            double u = Clamp(s - i, 0, 1);
            _b.X = _netX[i] + (_netX[i + 1] - _netX[i]) * u; _b.Y = _netY[i] + (_netY[i + 1] - _netY[i]) * u; _b.Z = _netZ[i] + (_netZ[i + 1] - _netZ[i]) * u;
        }

        // Şut, doğrudan içeri düşen pas ve kendi kalesine gol aynı takım skorunu günceller.
        private void RecordGoal(int team, PS player, PS assist, MatchEventType kind, Lane lane,
            ChanceType type, double xg, string description)
        {
            var att = _t[team]; var def = _t[1 - team];
            var scorer = kind == MatchEventType.OwnGoal ? null : player;
            if (_chain == null) StartChain(team);
            att.Stats.Goals++;
            if (att.Index == 0) _r.HomeGoals++; else _r.AwayGoals++;
            RecordScoreForRatings(att.Index);
            if (scorer != null)
            {
                scorer.Rec.Goals++;
                scorer.Rec.Points += type == ChanceType.Penalty ? 0.30 : 0.50;
            }
            _lastGoalTm = _tm;
            _lastGoalTeam = att.Index;
            if (CoastChanged()) RefreshMenDials();
            if (assist != null) { assist.Rec.Assists++; assist.Rec.Points += 0.30; }
            var fieldLeader = FieldLeader(def);
            foreach (var p in def.Pitch) { p.Rec.Points -= p.Gk ? 0 : p.Row >= 3 ? 0.12 : p.Row == 2 ? 0.08 : 0.05; Bump(p, ConcessionMood(p, fieldLeader)); if (_r.TotalSeconds - _tm < 600) p.Anger = Math.Min(1, p.Anger + 0.15 * p.AngerK); }   // son 10 dakikada yenen gol sinir de yapar   // yenilen gol bütün takımın puanını düşürür: kaleci 0,20, defans 0,12, orta saha 0,08, ileri 0,05; ruh hali: kaleci / savunma −0,30, ötekiler −0,18
            foreach (var p in att.Pitch) if (p != scorer) { p.Rec.Points += 0.04; Bump(p, p == assist ? 0.25 : 0.12); }   // atılan gol takım arkadaşlarına +0,04 (golcü 0,50, asist 0,30 ayrıca); ruh hali: golcü +0,50, asist +0,25, ötekiler +0,12
            if (scorer != null) Bump(scorer, 0.50);
            _chain.Goal = true; _chain.Highlight = 4;
            Emit(kind, team, lane: lane, phase: kind == MatchEventType.Goal ? MatchPhase.Shot : PhaseOf(team, _b.X),
                player: player?.P.Id ?? -1, other: assist?.P.Id ?? -1, success: true, chance: type, xg: xg, outcome: ShotOutcome.Goal,
                text: $"GOAL! {description} — {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
        }

        private void AfterGoal(int team)
        {
            _b.State = BallState.Dead; _b.Holder = null; _restart = Restart.None; _deadPath.Clear(); EndChain();
            double celLo = _c.MatchGoalCelebration != null && _c.MatchGoalCelebration.Length > 0 ? _c.MatchGoalCelebration[0] : 9, celHi = _c.MatchGoalCelebration != null && _c.MatchGoalCelebration.Length > 1 ? _c.MatchGoalCelebration[1] : celLo;
            _pendingKickOff = true; _restartTeam = 1 - team; _restartAt = _tm + celLo + Rnd() * Math.Max(0, celHi - celLo);
        }

        private void ShotLanded()
        {
            int team = _lastShotTeam; var def = _t[1 - team];
            switch (_b.Outcome)
            {
                case ShotOutcome.Blocked:
                    BlockRebound(team);
                    break;
                case ShotOutcome.Goal:
                    BallIntoNet(team);
                    AfterGoal(team);
                    break;
                case ShotOutcome.Saved:
                {
                    var gk = def.Gk; if (gk != null) { _intercept = gk.P.Id; TouchBall(gk); }   // kurtarış anı: kalecinin dairesi sarı halka, adı kırmızı
                    if (gk != null && _saveKind == 0) Gain(gk, true);   // tutar: topu 3–4,5 sn elinde tutar (Gain)
                    else if (_saveKind == 1)
                    {
                        // Parmak ucu müdahalesi temas noktasında başlar. Çıkış kararı çizgide verilir.
                        double side = _b.Y < W / 2 ? -1 : 1;
                        double lateral = 6 + 3 * Rnd();
                        double depth = Math.Max(0, L - Gx(team, _b.X));
                        double outside = GoalHalf + ReachFrame + 0.7 - Math.Abs(_b.Y - W / 2);
                        double forward = lateral * Math.Min(0.10 + 0.40 * Rnd(), depth / Math.Max(0.5, outside));
                        Loose(_b.X, _b.Y, team == 0 ? forward : -forward, side * lateral,
                            1 - team, _b.Z, 3.0 + 2.0 * Rnd(), 11);
                        if (gk != null) gk.DownUntil = _tm + 0.5;
                    }
                    else
                    {   // YUMRUKLAR / ÇELER (karar): top AÇILI seker — sahaya doğru eksenden MatchParryAngle derece (kale ortasının o yanına doğru; ortadaysa kurayla), MatchParrySpeed m/s, havadan (ikinci top).
                        double control = gk == null ? 0 : (gk.A.Fm(Attr.Handling) - 11) / 10.0;
                        double angleBias = control - 0.35 * (_saveStretch - 0.5);
                        double ang = ParryRange(_c.MatchParryAngle, 45, angleBias) * Math.PI / 180.0;
                        double spd = Range(_c.MatchParrySpeed, 8);
                        double side = Math.Abs(_b.Y - 34) < 0.5 ? (Rnd() < 0.5 ? -1 : 1) : (_b.Y < 34 ? -1 : 1);
                        if (gk != null)
                        {
                            double mobility = (0.65 * gk.A.Fm(Attr.Agility) + 0.35 * gk.A.Fm(Attr.Balance) - 11) / 10;
                            double effort = 0.8 * (_saveStretch - 0.5) + 0.4 * Tire(gk) - mobility;
                            gk.DownUntil = _tm + ParryRange(_c.MatchParryDown, 0, effort);
                        }
                        Loose(_b.X, _b.Y, (team == 0 ? -1 : 1) * spd * DMath.Cos(ang), side * spd * DMath.Sin(ang), 1 - team, _b.Z, 2.5, 9);
                    }
                    break;
                }
            }
        }
    }
}
