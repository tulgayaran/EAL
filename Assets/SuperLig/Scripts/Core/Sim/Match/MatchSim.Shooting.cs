using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // Aynı hedefte kurtarış ve golün farkı sabittir. Ortalama kaleci için
        // beklenen net katkı sıfırdır. Kalecinin kendi hatası gol cezasını hafifletmez.
        private static double KeeperShotPoints(double difficulty, bool saved, bool exposed, bool protectedGoal)
        {
            if (protectedGoal) return 0;
            if (exposed && !saved) difficulty = Math.Min(difficulty, 0.45);
            return 0.40 * (Clamp(difficulty, 0, 1) - (saved ? 0 : 1));
        }

        /// <summary>Kaleyi bulan vuruşun ortalama kaleciye karşı değeri. Geçerli hedef yoksa değer yoktur.
        /// Sonuç kurasını etkilemez. Hedef ve hız katsayıları ortak, taban oranı vuruş türüne bağlı.</summary>
        public static double? ExpectedOnTarget(double xg, ChanceType type, double offset, double height, double speed)
        {
            if (!(xg > 0 && xg < 1 && Math.Abs(offset) <= 3.66 && height >= 0 && height <= 2.44 && speed > 0 && speed <= 32))
                return null;

            // --quality16, fikstür 1–6, gol aralığı hariç. Tip başına lojistik sabit düzeltmesi
            // (sıfıra doğru daraltma 32, |z| >= 3). Penaltı için ek kayma desteklenmedi.
            // xG referansındaki değişimi ikinci kez saymamak için 0,54 × logit farkı çıkarıldı.
            double adjustment = type switch
            {
                ChanceType.Header => 0.392,
                ChanceType.Corner => 0.567,
                ChanceType.FreeKick => -0.246,
                ChanceType.BoxShot => -0.056,
                ChanceType.OneOnOne => -0.193,
                _ => 0
            };
            return MatchRatings.Logistic(0.396 + 0.540 * MatchRatings.Logit(xg)
                + 0.183 * Math.Abs(offset) + 0.071 * Math.Max(0, height - 1.5)
                + 0.027 * (speed - 22) + adjustment);
        }

        // =====================================================================
        // Şut
        // =====================================================================
        // Taktikler pas, koşu, pres ve savunma yerleşimini değiştirir. Vuruşta aynı etkiyi yeniden sayma.

        // Vurucu ile iki direk arasındaki koniyi kalecinin derinliğinde kes.
        // Çizgiden uzaklaşan ama hâlâ şutun önündeki kaleci kaleyi boş bırakmış sayılmaz.
        private double KeeperScreen(PS s, PS keeper, out bool inLane)
        {
            inLane = false;
            if (keeper == null || !keeper.OnPitch || _tm < keeper.DownUntil ||
                _tm < keeper.FlapUntil || _tm < keeper.BeatenUntil || _tm <= s.RoundedUntil) return 0;
            double sx = Gx(s.Team, s.X), sy = Gy(s.Team, s.Y);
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
        private double Xg(PS s, ChanceType type, out double pressure) => Xg(s, type, out pressure, out _);

        private double Xg(PS s, ChanceType type, out double pressure, out double geometry)
        {
            double sx = Gx(s.Team, s.X), sy = Gy(s.Team, s.Y);
            // Kalecinin savunmacı puanını ikinci kez markaj baskısı olarak kullanma.
            var m = NearestOutfield(1 - s.Team, s.X, s.Y, 3.5);
            double md = m == null ? 99 : Dist(m, s);
            pressure = m == null ? 0 : Eff(m, m.Comp[(int)Comp.Defend]) - 12;
            if (type == ChanceType.Penalty) { pressure = 0; return geometry = _c.MatchXg[(int)ChanceType.Penalty]; }
            if (type == ChanceType.FreeKick) { pressure = 0; return geometry = LerpC(_c.MatchFreeKickXg, _c.MatchFreeKickXgDist, Dist(sx, sy, L, 34), _c.MatchXg[(int)ChanceType.FreeKick]); }   // serbest vuruş: uzaklığa göre (MatchFreeKickXgDist arasında MatchFreeKickXg — yakından yüksek, 30 m'den düşük)
            double dg = Dist(sx, sy, L, 34);
            double a0 = DMath.Atan2(GoalY0 - sy, L - sx), a1 = DMath.Atan2(GoalY1 - sy, L - sx);
            double ang = Math.Abs(a1 - a0) * 180 / Math.PI;
            double xg = 0.86 * DMath.Exp(-0.105 * dg) * (0.20 + 0.80 * Math.Min(1, ang / 40));   // taban 0,89 (0,95'ti; sezon simülasyonunda maç başına 3,5 gol, 4–5 takım 100 golü geçiyordu → 0,80 ile 2,6–2,7; gol aralığı kuralı %10 düşürünce 0,86 ile yine 2,6; maç içi ruh hali %4 düşürünce 0,89; yapay zekâ menajerin talimatları ve maç içi hamleleri (geride Very Attacking, pres) oyunu açıp 3,2'ye çıkarınca yapay zekâ yumuşatıldı ve 0,86 ile 2,9–3,0 (Premier Lig gerçeği 2,9–3,3); 1,20 ile 4'ü aşıyordu)   // dar açı cezası sert: çizgi dibinden (4 m, 19°) 0,25 → kesme pası tercih edilir
            geometry = xg;
            if (type == ChanceType.Header) xg *= 0.6 * _b.DeliveryMul; else if (type == ChanceType.Corner) xg *= _c.MatchCornerHeaderXg * _b.DeliveryMul;   // kafa: ×0,6 (gerçek kafa xG ~0,07–0,10; ×0,5 ile korner golü neredeyse yoktu)
            if (type == ChanceType.OneOnOne) xg *= (1 + 0.5 * Clamp((dg - 6) / 14.0, 0, 1)) * _c.MatchOneOnOneXg;   // bire bir: uzaktan (20 m) ×1,5'e kadar — kaleciyle karşı karşıya kalan forvet gerçekte ~%40 gol atar; uzaklık modeli 16 m'de 0,2 veriyordu
            if (_b.Holder == s && _tm - s.ReceivedAt < 0.7) xg *= 0.85;   // tek dokunuşla (aceleyle) vuruş: isabet düşer
            bool outBox = sx < 88.5 || Math.Abs(sy - 34) > 20.16;   // ceza sahası dışı (16,5–18 m arası da): uzaktan şut çarpanı
            if (dg > 30) xg *= 0.8; else if (dg > 18 || outBox) xg *= _c.MatchLongShotXg;   // uzaktan şut (18 m+; 22'ydi — kanadın içeri kırıp vurduğu 18–22 m de dahil): gerçek dönüşüm ~%3,5 (eskiden ×0,7 ve kaleci payıyla %1,3'e iniyordu)
            if (md < 1.5) xg *= 0.60; else if (md < 2.5) xg *= 0.75; else if (md < 3.5) xg *= 0.92;   // markajcı üstündeyse (1,5 m) vuruş zor, 2,5 m'de baskı altında, 3,5 m'de hafif — çarpanlar üst üste binince penaltı noktasından baskılı şut 0,03'e iniyordu (gerçek 0,06–0,08)
            int crowd = 0; foreach (var o in _t[1 - s.Team].Pitch) if (!o.Gk && Dist(o, s) < 3.5) crowd++;
            if (crowd >= 2) xg *= 0.85;   // kalabalık ceza sahası: ikinci savunmacı da yakınsa
            else if (m == null && dg < 18 && type != ChanceType.Header && type != ChanceType.Corner && type != ChanceType.OneOnOne) xg *= 1.2;   // ceza sahasında serbest vurucu (3,5 m'de kimse yok): bire birin kendi çarpanı var
            xg /= 1 + (dg > 18 ? 0.10 : 0.20) * Blockers(s);   // 18 m'den uzakta blok cezası yarım (uzaklık modeli zaten kalabalığı içerir; gerçek uzaktan şut xG ~0,03)
            // Bire bir için boşluk primi zaten verildi. Kaleci yaklaştıkça görünen kale daralır.
            double quality = Clamp(xg, 0.01, 0.6);
            if (type == ChanceType.OneOnOne || type == ChanceType.BoxShot || type == ChanceType.CutBack)
                quality *= 1 - 0.56 * KeeperScreen(s, _t[1 - s.Team].Gk, out _);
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

        private int Blockers(PS s)
        {
            double sx = Gx(s.Team, s.X), sy = Gy(s.Team, s.Y); double dx = L - sx, dy = 34 - sy, d = Math.Sqrt(dx * dx + dy * dy); if (d < 1) return 0;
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
        private bool IsVolley(PS s, ChanceType type) =>
            type == ChanceType.BoxShot && _b.IsCross && _b.Lofted && _b.Holder == s;

        private double ShotSkill(PS s, ChanceType type, double longWeight, bool rounded)
        {
            if (type == ChanceType.Header || type == ChanceType.Corner) return Eff(s, s.Comp[(int)Comp.Heading]);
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
            return Execution(s, skill - 2.6 * FootCost(s, Gx(s.Team, L), 34, stress), stress);
        }

        // Vuruşun kaleci düzlemine varışında uzanabileceği yatay mesafe.
        private double KeeperReach(PS gk, double seconds, double height, double targetY)
        {
            double reflex = gk.A.Fm(Attr.Reflexes) / 20.0, agility = gk.A.Fm(Attr.Agility) / 20.0;
            double reaction = 0.265 - 0.14 * reflex + 0.045 * Tire(gk) + 0.35 * FocusDelay(gk) + KeeperTimingDelay(gk, false);
            double time = Math.Max(0, seconds - reaction);
            double build = Clamp((gk.P.HeightCm - 182) / 100.0, -0.15, 0.20);
            double span = 0.86 + build + 0.31 * reflex + Math.Min(2.3, time * (3.8 + 2.1 * agility));
            double vertical = Math.Max(0, height - (1.28 + 0.42 * gk.A.Fm(Attr.AerialReach) / 20.0 + build));
            double momentum = Clamp(gk.VY * Math.Sign(targetY - gk.Y) * Math.Min(0.2, seconds), -0.55, 0.55);
            if (_tm < gk.DownUntil)
            {
                double grounded = Clamp((gk.DownUntil - _tm) / Math.Max(0.15, seconds), 0, 1);
                span *= 1 - 0.40 * grounded;
                vertical += 0.3 * grounded;
            }
            return Clamp(span + momentum - vertical * 0.58, 0.28, 3.65);
        }

        private static double CatchChance(PS keeper, double basis, double stretch, double speed)
        {
            double handling = (keeper.A.Fm(Attr.Handling) - 12) / 10.0;
            return Clamp(basis + 0.17 * handling - 0.27 * Math.Max(0, stretch - 0.45)
                - 0.012 * (speed - 21) + 0.25 * keeper.Prep.Keeper, 0.03, 0.94);
        }

        private double _shotHeight, _saveStretch, _freeKickFraction, _freeKickHeight;

        private static double FreeKickZ(double height, double fraction) =>
            height * fraction + 1.48 * DMath.Sin(Math.PI * fraction);

        // Barajdaki her oyuncunun gerçek konumu ile vuruş hattının kesişimi.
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

        private void Shoot(PS shooter, ChanceType type, PS assist)
        {
            var att = _t[shooter.Team]; var def = _t[1 - shooter.Team];
            double sx = Gx(shooter.Team, shooter.X), sy = Gy(shooter.Team, shooter.Y);
            double dg = Dist(sx, sy, L, 34);
            // Geç bayrakta uçuş oynatılır, iptal edilen aksiyon maç ve oyuncu istatistiklerine yazılmaz.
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
            var gk = def.Gk;
            double gkv = gk == null ? 3 : Eff(gk, type == ChanceType.Header || type == ChanceType.Corner ? gk.Comp[(int)Comp.GkAerial] : gk.Comp[(int)Comp.GkStop]);
            bool freeKick = type == ChanceType.FreeKick;   // serbest vuruş: vurucunun niteliği tam sayılır (15 üstü yarılanmaz, yıldız freni yok), eğimi ayrı (MatchFreeKickSlope) — iyi frikikçi belirgin fark eder
            // Açık oyunda vuruş becerisi logit eğrisine tam girer. Yüksek olasılıklarda
            // marjinal getiri zaten azalır. Penaltı ve hava topları ayrı kalibrasyonunu korur.
            bool separateScale = type == ChanceType.Penalty || type == ChanceType.Header || type == ChanceType.Corner;
            double finC = separateScale && fin > 15 ? 15 + (fin - 15) * 0.5 : fin;
            bool header = type == ChanceType.Header || type == ChanceType.Corner;   // kafa vuruşu: eğimi ayrı (MatchHeaderSlope — kafacının niteliği belirgin fark eder); orta / serbest vuruş kafasına ayrı gol payı (MatchHeaderBias)
            if (!lateShot) OnShotContext?.Invoke(outside, xg, 0); // Eski ölçüm şemasındaki ceza alanı.
            double baseLogit = MatchRatings.Logit(xg) + (type == ChanceType.Penalty ? 0 : _c.MatchFinishBias)
                + longWeight * _c.MatchLongShotBias + (type == ChanceType.Header ? _c.MatchHeaderBias : 0);
            // Ortalama vurucu ve kaleci için pozisyon değeri. --quality16 ilk altı fikstür,
            // gol aralığı hariç. En az 3000 örnekte belirgin sapma olan üç sınıf düzeltildi.
            // Gerçek oyuncu, vuruş hedefi, baraj teması ve kura bu referansı değiştirmez.
            if (type != ChanceType.Penalty)
            {
                double reference = type switch
                {
                    ChanceType.FreeKick => -0.415,
                    ChanceType.Header => -0.18,
                    ChanceType.Corner => 0.006,
                    ChanceType.BoxShot => -0.137 - 0.19 * longWeight,
                    ChanceType.OneOnOne => -0.17,
                    _ => -0.24 - 0.19 * longWeight
                };
                xg = MatchRatings.Logistic(baseLogit + reference);
            }
            double q = MatchRatings.Logistic(baseLogit
                + (freeKick ? _c.MatchFreeKickSlope : header ? _c.MatchHeaderSlope : _c.MatchFinishSlope) * (finC - 12)
                - _c.MatchKeeperSlope * (gkv - 12) - _c.MatchPressureSlope * pressure);
            q = Clamp(q, 0.005, 0.95);
            // kaleci yerinde mi: şutun uçuş süresinde (uzaklık / 24 m/s) kaleye dönemeyecek kadar çıkmışsa kale boştur — izin 4,5 m (açı kapatan kalecinin normal yeri + uzanma) + 6 m/s × uçuş; kaleden uzaklaşırken koşuyorsa
            // dönüş payı (hızı × 0,6 sn) uzaklığa eklenir. Kaleyi bulan şut kurtarılamaz, goldür; boş kaleye nişan da daha iyi tutar (0,55 + 0,015 × (bitirici − 10)). Beklenen gol de buna göre: q + (1 − q) × isabet
            double gkOff = gk == null ? 99 : (L - 0.8) - Gx(shooter.Team, gk.X) + Math.Max(0, -(shooter.Team == 0 ? gk.VX : -gk.VX)) * 0.6;
            bool flap = gk != null && _tm < gk.FlapUntil && type != ChanceType.Penalty;   // kaleci havadan topu ıskaladı (KeeperClaim): kale boş
            bool gkClose = !rounded && !flap && gk != null && Dist(gk, shooter) < 4.0 && Gx(shooter.Team, gk.X) > sx;   // kaleci vurucunun dibinde ve kale tarafında: açıyı kapatmış, çıkık sayılmaz; kurtarış gövdesiyle olur
            KeeperScreen(shooter, gk, out bool inLane);
            bool gkOut = rounded || flap || type != ChanceType.Penalty && !gkClose && !inLane && gkOff > 4.5 + 6.0 * (dg / 24.0);
            // Rapor için kalecinin konumu şuttan önce bilinir. Oyuncu becerisi ve vuruş kurası yalnız q'yu etkiler.
            double Midpoint(double[] r) => r == null || r.Length == 0 ? xg : r.Length == 1 ? r[0] : (r[0] + r[1]) * 0.5;
            if (gkOut) xg += (1 - xg) * 0.55;
            if (rounded) xg = Math.Max(xg, Midpoint(_c.MatchRoundFinish));
            if (gkOut) q = Clamp(q + (1 - q) * Clamp(0.55 + 0.015 * (fin - 10), 0.3, 0.8), 0.005, 0.97);
            if (rounded) q = Clamp(Math.Max(q, Range(_c.MatchRoundFinish, q)), 0.005, 0.97);   // kaleciyi geçen boş kaleye vurur: isabet MatchRoundFinish aralığından
            // Yana açılmış kaleci: kalenin hâlâ erişilebilen bölümünü ve şut yolunu koru.
            bool stranded = false;
            double openFinish = 1;
            if (!gkOut && !gkClose && gk != null && (type == ChanceType.BoxShot || type == ChanceType.CutBack || type == ChanceType.OneOnOne))
            {
                double gdp = Math.Max(0, L - Gx(shooter.Team, gk.X)), sdp = Math.Max(0.1, L - sx);
                double travel = Clamp(1 - gdp / sdp, 0, 1);
                double idealY = sy + (34 - sy) * travel;
                double cover = _c.MatchKeeperCaughtSpeed * Math.Max(0, dg * travel / (24.0 * BallK) - _c.MatchKeeperCaughtReact);
                double half = 0.5 * (GoalY1 - GoalY0) * travel;
                double gap = Math.Abs(Gy(shooter.Team, gk.Y) - idealY) - _c.MatchKeeperCaughtTol - cover;
                double open = _c.MatchKeeperCaughtSpan > 0 ? Clamp(gap / (half + _c.MatchKeeperCaughtSpan), 0, 1) : 0;
                if (open > 0)
                {
                    // Dar açı ve şut hattındaki savunmacılar, kaleci yetişemese de zorlaştırır.
                    double angle = Math.Abs(DMath.Atan2(GoalY1 - sy, sdp) - DMath.Atan2(GoalY0 - sy, sdp));
                    double view = Clamp(angle / (40 * Math.PI / 180), 0, 1) / (1 + 0.55 * Blockers(shooter));
                    double space = open * view * (1 - 0.35 * ClosingPressure(shooter));
                    double target = Midpoint(_c.MatchKeeperCaughtFinish);
                    double finish = Range(_c.MatchKeeperCaughtFinish, q) + 0.012 * (finC - 12);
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
                    q += exposed * Math.Max(0, Range(_c.MatchParryDownFinish, q) - q);
                    q = Clamp(q, 0.005, 0.97);
                    rebound = true;
                }
            }
            // Vuruş hedefi, isabet ve kalecinin müdahalesinden önce seçilir.
            xg = Clamp(xg, 0, 0.97);
            double speedAtKick = header ? 12 + 4 * Rnd() : type == ChanceType.Penalty ? 22 + 4 * Rnd()
                : freeKick ? 20 + 6 * Rnd() : Clamp(16 + 10 * fin / 20.0 + (dg > 20 ? 3 : 0) + Gauss() * 2.5, 14, 32);
            double startX = Gx(shooter.Team, _b.X), startY = Gy(shooter.Team, _b.Y);
            double aimY = 34 + (Rnd() * 2 - 1) * 3.42, aimHeight = 0.15 + 2.10 * Rnd();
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
                double reach = KeeperReach(gk, seconds, z, y);
                stretch = Dist(keeperX, gk.Y, meetX, y) / reach;
                // Kalecinin yetişememesi hem yanal açıklıkta hem uzanma zorluğunda sayılmasın.
                double placement = q * (-0.17 + 0.23 * Clamp(stretch, 0, 2.1));
                if (type == ChanceType.Penalty) placement *= 1 - q;
                if (openFinish < 1) placement = Math.Min(placement, 0.75 * Math.Max(0, openFinish - q));
                q = Clamp(q + placement, 0.005, 0.97);
            }
            if (!lateShot)
            {
                att.Stats.Shots++; att.Stats.Xg += xg; shooter.Rec.Shots++;
                if (type != ChanceType.Penalty && !freeKick) ObserveChance(shooter, xg);
                if (Diag) { DbgPacked[att.Index, Math.Min(10, Packed(att.Index))]++; DbgPackedXg[att.Index, Math.Min(10, Packed(att.Index))] += xg; }
                if (_cntOwnHalf && _chain != null && _tm - _chain.StartSecond <= 15) { DbgCounter[att.Index, 2]++; DbgCounter[att.Index, 3] += (long)Math.Round(xg * 1000); _cntOwnHalf = false; }
                if (_chain == null || _chain.Team != shooter.Team) StartChain(shooter.Team);
                _chain.Shot = true; _chain.Xg = Math.Max(_chain.Xg, xg);
                if (xg >= 0.20) { att.Stats.BigChances++; _chain.Highlight = Math.Max(_chain.Highlight, 3); } else _chain.Highlight = Math.Max(_chain.Highlight, 2);
                if (assist != null && type != ChanceType.Header && type != ChanceType.Corner) { assist.Rec.ChancesCreated++; assist.Rec.Points += 0.08; }
            }
            ShotOutcome outcome;
            // Gol aralığı: son golden sonra 3–6 dk (golde çekilir) geçmeden gol olmaz — kura yine çekilir (akış aynı), "gol" çıkarsa şut kurtarılır / bloklanır / direkten döner (boş kalede direk):
            // üst üste bir dakika arayla goller gerçek dışı görünüyordu. İstatistikte xG ve isabet sayılır (büyük kurtarış).
            bool goalWindow = _tm - _lastGoalTm < _goalGap;
            var wall = freeKick ? WallContact(shooter.Team, startX, startY, aimY, aimHeight) : (chance: 0.0, fraction: 0.0);
            q *= 1 - wall.chance;
            double roll = Rnd();
            bool goalRoll = roll < q;
            if (!lateShot) OnShotEstimate?.Invoke(att.Index, geometry, xg, q, goalWindow, goalRoll);
            if (roll >= 1 - wall.chance) outcome = ShotOutcome.Blocked;
            else if (goalRoll && !goalWindow) outcome = ShotOutcome.Goal;
            else
            {
                // GOL OLMAYAN ŞUTUN SONU, uzaklığa göre (GameConfig.MatchShotMiss* / MatchShotBlock*): önce "dışarı mı?" — yakından nadir (altıpastan dışarı giden şut gerçek dışı duruyordu), uzaktan çoğu;
                // sonra önünde adam varsa blok; kalan kaleyi bulur ve kurtarılır. Eskiden uzaklıktan bağımsız üçte biri kurtarılıyor, kalanın çoğu dışarı gidiyordu (her bölgede %35–40 dışarı, isabet %44).
                bool setPiece = type == ChanceType.Penalty || type == ChanceType.FreeKick;
                // blokçu SAHA OYUNCUSUDUR (karar): vurucunun dibindeki kaleci blokçu sayılmaz — onun durdurduğu şut kurtarıştır (isabetli şut ve kurtarış yazılır; eskiden dibine girmiş kalecinin durdurduğu şutların çoğu "blok" yazılıyordu)
                var blocker = setPiece ? null : NearestOutfield(def.Index, shooter.X, shooter.Y, 2.5); int nb = setPiece ? 0 : Blockers(shooter);
                double pMiss = type == ChanceType.Penalty ? 0.10 : Clamp((ShotMissBase(dg) - _c.MatchShotMissSkill * (fin - 12) + (type == ChanceType.Header || type == ChanceType.Corner ? _c.MatchShotMissHeader : 0)) * (type == ChanceType.OneOnOne ? _c.MatchOneOnOneMiss : 1), 0.02, 0.90);   // bire birde dışarı atma daha seyrek (× MatchOneOnOneMiss): kaçan bire birin çoğu kaleci kurtarışı
                double pBlock = setPiece ? 0
                    : blocker != null || nb > 0 ? Math.Min(_c.MatchShotBlockMax, _c.MatchShotBlockBase + _c.MatchShotBlockPer * nb + (blocker != null ? _c.MatchShotBlockNear : 0)) : gkClose ? 0 : _c.MatchShotBlockFree;   // önünde saha oyuncusu yokken dibindeki kaleciye giden şut bloklanmaz: kurtarılır
                if (goalRoll && goalWindow && (gk == null || gkOut || stretch > 1)) outcome = ShotOutcome.Post;   // boş kaleye giden top gol aralığında direğe çarpar (kurtarış yok)
                else if (goalRoll && goalWindow && gk != null) outcome = ShotOutcome.Saved;
                else if (Rnd() < pMiss) outcome = Rnd() < 0.12 ? ShotOutcome.Post : ShotOutcome.Missed;   // dışarı giden şutların %12'si direğe çarpar
                else if (Rnd() < pBlock) outcome = ShotOutcome.Blocked;
                else if (!gkOut && gk != null && stretch <= 1) outcome = ShotOutcome.Saved;
                else outcome = Rnd() < 0.12 ? ShotOutcome.Post : ShotOutcome.Missed;   // kaleci çıkmışsa kurtarış yok: kaleyi bulan goldü (q'ya katıldı), kalanı dışarı
            }
            _missOver = outcome == ShotOutcome.Missed && Rnd() < 0.5;   // isabetsiz şutların yarısı üstten
            if (!lateShot && (freeKick || outside) && (outcome == ShotOutcome.Goal || outcome == ShotOutcome.Saved || outcome == ShotOutcome.Post)) _chain.Highlight = Math.Max(_chain.Highlight, 3);   // kaleyi bulan uzaktan şut / serbest vuruş her zaman haylayt
            double wideK = _c.MatchMissWideDist > 0 ? Clamp(dg / _c.MatchMissWideDist, 0.25, 1) : 1;   // yakından kaçan şut direğin dibinden kaçar: yandan kaçma payı uzaklıkla ölçeklenir (MatchMissWideDist m ve ötesinde tam, 5 m'den dörtte biri) — kalenin dibinden metrelerce auta giden şut yok
            double missR = Rnd(); _missWide = outcome == ShotOutcome.Missed && !_missOver ? (missR < 0.60 ? 0.4 + Rnd() * 1.2 : missR < 0.90 ? 1.6 + Rnd() * 1.9 : 3.5 + Rnd() * 2.5) * wideK : 0;   // yandan kaçan: %60 direği sıyırır (ekrandaki direğin 0,4–1,6 m dışından), %30 1,6–3,5 m, %10 3,5–6 m
            string who = Surname(shooter.P.Name), kind = ChanceLabel(type);
            // Aralık kuralıyla değişen sonuç, bitirici veya kaleci için beceri göstergesi değildir.
            bool protectedGoal = goalWindow && goalRoll;
            double? value = null;
            if (!lateShot && (outcome == ShotOutcome.Goal || outcome == ShotOutcome.Saved))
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
                        flap || stranded, protectedGoal);
                    gk.Rec.Points += credit;
                    OnSkillSample?.Invoke(gk.P.Id, protectedGoal ? "ProtectedSave" :
                        outcome == ShotOutcome.Saved ? "SavePoints" : "ConcededPoints", credit);
                }
                OnTargetTrajectory?.Invoke(aimY - 34, aimHeight, speedAtKick, goalWindow);
            }
            if (!lateShot && outcome == ShotOutcome.Blocked) att.Stats.Blocked++;
            if (!lateShot && outcome == ShotOutcome.Saved)
            {
                gk.Rec.Saves++; att.Stats.OnTarget++; shooter.Rec.OnTarget++;
                if (!protectedGoal)
                {
                    shooter.Rec.Points += 0.02;
                }
            }
            // Aynı fırsatı kaçırmak, bitiriciliği yüksek diye oyuncuya daha sık ceza getirmesin.
            if (!lateShot && !protectedGoal && outcome != ShotOutcome.Goal && xg >= 0.20) { shooter.Rec.Points -= 0.15; Bump(shooter, -0.30); if (outcome == ShotOutcome.Saved && gk != null) Bump(gk, 0.15); }   // kaçan büyük pozisyon vurucuyu üzer (−0,30); büyük kurtarış kaleciyi canlandırır (+0,15)
            var lane = LaneOf(shooter.Team, shooter.Y);
            if (!lateShot && Diag && type != ChanceType.Penalty) { int db = dg < 6 ? 0 : dg < 11 ? 1 : dg < 16.5 ? 2 : dg < 20 ? 3 : dg < 25 ? 4 : 5; System.Threading.Interlocked.Increment(ref DbgDist[db]); if (outcome == ShotOutcome.Goal) System.Threading.Interlocked.Increment(ref DbgDist[6 + db]); if (shooter.Row == 0) System.Threading.Interlocked.Increment(ref DbgDist[12 + db]); else if (shooter.Row >= 2) System.Threading.Interlocked.Increment(ref DbgDist[18 + db]); }
            // Geç bayrak sürerken atılan gol sayılmaz: top ağlara gider (uçuş golle aynı), skor ve istatistik değişmez; top ağa girince düdük (ShotLanded → LateOffsideTick)
            if (lateShot) _offGoal = outcome == ShotOutcome.Goal;
            else if (outcome == ShotOutcome.Goal)
            {
                att.Stats.OnTarget++; att.Stats.Goals++; shooter.Rec.OnTarget++;
                if (att.Index == 0) _r.HomeGoals++; else _r.AwayGoals++;
                RecordScoreForRatings(att.Index);
                shooter.Rec.Goals++; shooter.Rec.Points += type == ChanceType.Penalty ? 0.30 : 0.50;
                _lastGoalTm = _tm; _goalGap = 180 + Rnd() * 180; _lastGoalTeam = att.Index;   // sonraki gol en erken 3–6 dk sonra
                if (assist != null) { assist.Rec.Assists++; assist.Rec.Points += 0.30; }
                var fieldLeader = FieldLeader(def);
                foreach (var p in def.Pitch) { p.Rec.Points -= p.Gk ? 0 : p.Row >= 3 ? 0.12 : p.Row == 2 ? 0.08 : 0.05; Bump(p, ConcessionMood(p, fieldLeader)); if (_r.TotalSeconds - _tm < 600) p.Anger = Math.Min(1, p.Anger + 0.15 * p.AngerK); }   // son 10 dakikada yenen gol sinir de yapar   // yenilen gol bütün takımın puanını düşürür: kaleci 0,20, defans 0,12, orta saha 0,08, ileri 0,05; ruh hali: kaleci / savunma −0,30, ötekiler −0,18
                foreach (var p in att.Pitch) if (p != shooter) { p.Rec.Points += 0.04; Bump(p, p == assist ? 0.25 : 0.12); }   // atılan gol takım arkadaşlarına +0,04 (golcü 0,50, asist 0,30 ayrıca); ruh hali: golcü +0,50, asist +0,25, ötekiler +0,12
                Bump(shooter, 0.50);
                _chain.Goal = true; _chain.Highlight = 4;
                Emit(MatchEventType.Goal, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: true, chance: type, xg: xg, outcome: outcome,
                    text: $"GOAL! {who} ({kind}{(assist != null ? ", assist " + Surname(assist.P.Name) : "")}{(rounded ? ", after rounding the keeper" : stranded ? ", with the keeper stranded" : flap ? ", after the keeper missed the cross" : gkOut ? ", into an empty net" : rebound ? ", on the rebound" : "")}) — {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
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
                string how = outcome == ShotOutcome.Saved ? (_saveKind == 0 ? $"caught by {(gk != null ? Surname(gk.P.Name) : "the keeper")}" : _saveKind == 1 ? $"tipped behind by {(gk != null ? Surname(gk.P.Name) : "the keeper")}" : $"punched clear by {(gk != null ? Surname(gk.P.Name) : "the keeper")}") : outcome == ShotOutcome.Blocked ? "blocked" : outcome == ShotOutcome.Post ? "hits the post" : _missOver ? "over the bar" : _missWide < 1.6 ? "just wide" : "wide";
                Emit(MatchEventType.Chance, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: false, chance: type, xg: xg, outcome: outcome, text: $"{who} — {kind}, {how}");
            }
            var shotEvent = lateShot ? null : _r.Events[_r.Events.Count - 1];
            if (shotEvent != null) shotEvent.Dist = dg;   // şut olayı az önce yazıldı (gol / pozisyon): vuruş uzaklığı
            // topun uçuşu: sonuca göre hedef
            double tx, ty; bool over = _missOver;
            switch (outcome)
            {
                case ShotOutcome.Goal: tx = L; ty = aimY; break;
                case ShotOutcome.Post: tx = L; ty = Rnd() < 0.5 ? 34 - DrawnPost + 0.15 : 34 + DrawnPost - 0.15; break;   // çizili direğin iç yüzü: top oradan geri döner
                case ShotOutcome.Saved: tx = meetX; ty = meetY; break;
                case ShotOutcome.Blocked:
                    tx = freeKick ? startX + wall.fraction * (L - startX) : sx + 2.5;
                    ty = freeKick ? startY + wall.fraction * (aimY - startY) : sy + Gauss() * 1.5;
                    break;
                default:   // dışarı: yarısı direğin yanından — ekrandaki kale çizimi 10,6 m geniş (direkler orta çizgiden 5,3 m), top çizili direğin dışından geçer: %60 sıyırır (0,4–1,6 m), %30 1,6–3,5 m, %10 3,5–6 m —, yarısı üstten (kale ağzının üstünden aşar, 5–9 m geriye düşer)
                    if (!over) { tx = L + 1.5; ty = Rnd() < 0.5 ? 34 - DrawnPost - _missWide : 34 + DrawnPost + _missWide; }
                    else { tx = L + 6 + Rnd() * 5; ty = 34 + (Rnd() * 2 - 1) * 3.0; }
                    break;
            }
            double gx = Gx(shooter.Team, tx), gy = Gy(shooter.Team, ty); double d = Dist(shooter.X, shooter.Y, gx, gy);
            // şut hızı: kafa 12–16 m/s; penaltı 22–26; serbest vuruş 20–26; ayakla 16 + 10 × bitirici_etkin/20 (+3 uzaktan) ± 2,5 (Gauss), 14–32 m/s — her şut aynı hızda değil: plase yavaş, sert vuruş hızlı
            _saveStretch = outcome == ShotOutcome.Saved ? Clamp(stretch, 0, 1) : 0;
            _freeKickFraction = Clamp((tx - startX) / Math.Max(0.1, L - startX), 0, 1);
            _freeKickHeight = aimHeight;
            _shotHeight = outcome == ShotOutcome.Goal || outcome == ShotOutcome.Saved || freeKick && outcome == ShotOutcome.Blocked
                ? (freeKick ? FreeKickZ(aimHeight, _freeKickFraction) : aimHeight * _freeKickFraction) : 0;
            if (_shotHeight > 0) d = Dist(_b.X, _b.Y, gx, gy);
            double shotSpeed = speedAtKick;
            // Direk, blok ve kurtarıştan dönen toplarda şut anı esas alınır.
            MarkOffside(shooter, null);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = gx; _b.FY1 = gy; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.3 / BallK, d / (shotSpeed * BallK));
            if (shotEvent != null)
                shotEvent.Measurement = new ShotMeasurement(q, value, gk != null && gk.OnPitch ? gk.P.Id : -1,
                    _b.FT1, protectedGoal && outcome == ShotOutcome.Saved);
            _b.Lofted = type == ChanceType.FreeKick; _b.Chip = over; _b.Throw = false; /* üstten kaçan şut yükselir (aşırtma yüksekliği): gölgeyle okunur */ _b.IsShot = true; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Receiver = null; _b.Passer = shooter; _b.Outcome = outcome; _b.LastTeam = shooter.Team; _lastShotTeam = shooter.Team; _kick = true;
            shooter.TX = shooter.X; shooter.TY = shooter.Y; shooter.NextDecision = _tm + 2;
            if (outcome == ShotOutcome.Goal) { _scorer = shooter; _celebKind = _rng.Next(5); }
        }

        /// <summary>Gol olmayan şutun dışarı gitme olasılığının tabanı, uzaklığa göre (GameConfig.MatchShotMiss*: ≤ 5 m · 9 · 14 · 20 · 27 m+, arası doğrusal).</summary>
        private double ShotMissBase(double dg)
        {
            double Lerp(double a, double b, double t) => a + (b - a) * Clamp(t, 0, 1);
            if (dg <= 9) return Lerp(_c.MatchShotMissNear, _c.MatchShotMissClose, (dg - 5) / 4.0);
            if (dg <= 14) return Lerp(_c.MatchShotMissClose, _c.MatchShotMissBox, (dg - 9) / 5.0);
            if (dg <= 20) return Lerp(_c.MatchShotMissBox, _c.MatchShotMissEdge, (dg - 14) / 6.0);
            return Lerp(_c.MatchShotMissEdge, _c.MatchShotMissLong, (dg - 20) / 7.0);
        }

        private double _lastGoalTm, _goalGap;   // iki gol arası en az 3–6 dk (her golde yeniden çekilir): bu süre içinde kaleyi bulan şut gol olmaz — kurtarılır, bloklanır, direkten döner
        private bool _missOver; private double _missWide; private int _saveKind;   // son isabetsiz şut üstten mi (yorum ve uçuş yüksekliği); son kurtarışın türü (0 tutar · 1 kornere · 2 yumruk)
        private void ShotLanded()
        {
            int team = _lastShotTeam; var def = _t[1 - team];
            if (!_offGoal && _lateP != null && _lateP.Team == team) { LateCall(false); return; }
            switch (_b.Outcome)
            {
                case ShotOutcome.Post:
                {
                    // direkten döner: sahaya doğru 7–10 m/s, çapraz; %30 kale çizgisini geçer (kale vuruşu), gerisi oyunda boş top
                    double back = team == 0 ? -1 : 1; double vy = (_b.Y < 34 ? 1 : -1) * (2 + Rnd() * 4);
                    if (Rnd() < 0.30) SetRestart(Restart.GoalKick, 1 - team, Gx(1 - team, 5.5), 34, 4.0);
                    else Loose(_b.X + back * 0.8, _b.Y, back * (7 + Rnd() * 3), vy, team, 0.6, 1.5, 8);
                    break;
                }
                case ShotOutcome.Goal:
                    if (_offGoal)
                    {   // geç bayrak: top ağda, sevinç başlar — 1,5 sn sonra düdük (gol iptal, ofsayt); sahiplik düdüğe kadar sürer (olay o sahipliğe yazılır)
                        _b.State = BallState.Dead; _b.Holder = null; _restart = Restart.None; _deadPath.Clear(); _offGoalAt = _tm + 1.5;
                        break;
                    }
                    // sevinç (top ağda) GameConfig.MatchGoalCelebration aralığından (9–12 sn; eskiden 6–9 — kısa kalıyordu), sonra yiyen takım ortadan başlar
                    _b.State = BallState.Dead; _b.Holder = null; _restart = Restart.None; _deadPath.Clear(); EndChain();
                    double celLo = _c.MatchGoalCelebration != null && _c.MatchGoalCelebration.Length > 0 ? _c.MatchGoalCelebration[0] : 9, celHi = _c.MatchGoalCelebration != null && _c.MatchGoalCelebration.Length > 1 ? _c.MatchGoalCelebration[1] : celLo;
                    _pendingKickOff = true; _restartTeam = 1 - team; _restartAt = _tm + celLo + Rnd() * Math.Max(0, celHi - celLo);
                    break;
                case ShotOutcome.Saved:
                {
                    var gk = def.Gk; if (gk != null) _intercept = gk.P.Id;   // kurtarış anı: kalecinin dairesi sarı halka, adı kırmızı
                    if (gk != null && _saveKind == 0) Gain(gk, true);   // tutar: topu 3–4,5 sn elinde tutar (Gain)
                    else if (_saveKind == 1) DeflectBehind(team, 6 + 3 * Rnd(), 1.6, 3.0 + 2.0 * Rnd(), 0.65, 11);   // kornere çeler: top kalecinin elinden YANA, kale ağzının önünden geçip çizili direğin dışından çizgiyi aşar (en geç 0,65 sn'de: havada, alınamaz) — korner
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
                        Loose(_b.X, _b.Y, (team == 0 ? -1 : 1) * spd * DMath.Cos(ang), side * spd * DMath.Sin(ang), team, 1.0, 2.5, 9);
                    }
                    break;
                }
                case ShotOutcome.Blocked:
                    if (Rnd() < 0.40) DeflectBehind(team, 12 + 4 * Rnd(), 1.4, 4.0 + 2.0 * Rnd());   // bloktan sapan top direğin dışından çizginin arkasına (havada): yetişirse korner, yolda düşerse ikinci top (%40: korner sayısı gerçeğe yaklaşsın — eskiden maçta 3, gerçek ~10)
                    else Loose(_b.X, _b.Y, (team == 0 ? -1 : 1) * 3, Gauss() * 3, 1 - team, 0, 0, 10);
                    break;
                default:
                    SetRestart(Restart.GoalKick, 1 - team, Gx(1 - team, 5.5), 34, 4.0);
                    break;
            }
        }
    }
}
