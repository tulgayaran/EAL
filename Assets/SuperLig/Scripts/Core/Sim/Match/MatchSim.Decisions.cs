using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // Tek taramada oyuncuyu fark etmek ile önündeki boşluğu görmek ayrı eşiklerdir.
        // Görüş pasın teknik başarısını veya taktik puanını değiştirmez.
        private (bool player, bool run) PassSight(PS h, PS m, double distance, bool pressured, bool through, bool wallRun)
        {
            if (h.MustPass || h.Gk) return (true, true);
            double facing = h.FaceX == 0 && h.FaceY == 0 ? 1 :
                ((m.X - h.X) * h.FaceX + (m.Y - h.Y) * h.FaceY) / distance;
            double blind = Clamp((0.45 - facing) / 1.35, 0, 1) * Clamp((distance - 12) / 12, 0, 1);
            double difficulty = 0.65 * blind + 0.22 * Clamp((distance - 21) / 21, 0, 1);
            if (difficulty == 0 && !through) return (true, true);

            double fresh = Clamp((2.5 - (_tm - h.ReceivedAt)) / 2, 0, 1);
            double miss = (1 - 0.85 * h.A.Fm(Attr.Vision) / 20.0)
                * (0.48 + 0.32 * fresh + (pressured ? 0.20 : 0));
            if (wallRun || _tm < m.ReqUntil) miss *= 0.55;
            double scan = Rnd();
            return (scan >= miss * difficulty, scan >= miss * Math.Min(1, difficulty + 0.32));
        }

        // Yalnızca kısa, fark edilmiş pas seçeneklerine uygulanır. Pasın kalitesi ile
        // şut kalitesini kıyasla. Kapalı kanalda takım oyunu tek başına yeterli değildir.
        private static double BoxPassPreference(PS h, double own, double target, double lane, double space)
        {
            double advantage = Clamp((target * lane * (0.55 + 0.45 * space) - own) / 0.18, -1, 1);
            double judgement = (h.A.Fm(Attr.Decisions) - 10) / 10.0;
            double teamwork = (h.A.Fm(Attr.Teamwork) - 10) / 10.0;
            return 1 + 0.16 * teamwork + (0.18 + 0.18 * judgement) * advantage;
        }

        private double ShotPreference(PS h, double distance, double xg, bool pressured)
        {
            double far = Clamp((distance - 16) / 8, 0, 1);
            double skill = (1 - far) * h.A.Fm(Attr.Finishing) + far * h.A.Fm(Attr.LongShots);
            double decision = (h.A.Fm(Attr.Decisions) - 10) / 10.0;
            double margin = Clamp((xg - 0.13) / 0.13, -1, 1);
            double quality = (skill - 12) / 10;
            // Öne geçme fırsatı ile zorlama şutu ayır. Son dakikalarda gerideyken risk al.
            bool chasing = h.Team == 0 ? _r.HomeGoals < _r.AwayGoals : _r.AwayGoals < _r.HomeGoals;
            double urgency = chasing ? Clamp((MatchMinute - 75) / 15, 0, 1) : 0;
            double stress = pressured ? 0.06 * (12 - h.A.Fm(Attr.Composure)) / 10.0 : 0;
            return Clamp(1 + 0.10 * quality + 0.16 * decision * margin + 0.10 * urgency - stress, 0.65, 1.35);
        }

        private double SwitchValue(PS h, PS m, TS opp, double flight)
        {
            // Uzun top yoldayken uzağa açılan kanadı savunmacı kapatabiliyor mu?
            double room = PredictedRoom(opp, m.X + m.VX * 0.6 * flight, m.Y + m.VY * 0.6 * flight, flight);
            double space = Clamp((room - 3) / 5, 0, 1);
            double pressure = ClosingPressure(h);
            double vision = (h.A.Fm(Attr.Vision) + h.A.Fm(Attr.Decisions)) / 40.0;
            double relief = pressure * space * (0.55 + 0.45 * vision);
            double repeat = Clamp(1 - (_tm - h.Own.LastSwitchAt) / 8, 0, 1) * (1 - pressure);
            return (0.28 + 0.32 * space + 0.62 * relief) * (1 - 0.48 * repeat);
        }

        // Scale the willingness to try a feasible action, never the result of the action.
        private double RoleChoice(PS p, int kind, PS target, bool lofted, PS defender)
        {
            double preference = 0;
            if (target != null)
            {
                if (target.Role == PlayerRole.TargetForward && lofted) preference += 0.27;
                if (kind == 0 && !lofted && (target.Role == PlayerRole.DeepLyingPlaymaker ||
                    target.Role == PlayerRole.AdvancedPlaymaker || target.Role == PlayerRole.FalseNine)) preference += 0.13;
                if (kind == 5 && (target.Role == PlayerRole.AdvancedForward || target.Role == PlayerRole.ShadowStriker)) preference += 0.16;
                if ((kind == 0 || kind == 5) && (p.Role == PlayerRole.FalseNine && target.Role == PlayerRole.ShadowStriker ||
                    p.Role == PlayerRole.TargetForward && target.Role == PlayerRole.Poacher))
                {
                    double gain = Gx(p.Team, target.X) - Gx(p.Team, p.X);
                    if (gain > 1 && gain < 17 && Dist(p, target) < 22 && !lofted)
                        preference += 0.17 * RoleWeight(p) * p.A.Fm(Attr.Decisions) / 20.0;
                }
                preference *= RoleWeight(target);
            }
            if (p.Job == 0) return 1 + preference;
            bool creator = p.Role == PlayerRole.DeepLyingPlaymaker || p.Role == PlayerRole.AdvancedPlaymaker ||
                p.Role == PlayerRole.WidePlaymaker || p.Role == PlayerRole.FalseNine || p.Role == PlayerRole.BallPlayingDefender;
            bool wing = p.Role == PlayerRole.Winger || p.Role == PlayerRole.WingBack;
            double pick = 0;
            if (kind == 0) pick = creator || p.Role == PlayerRole.TargetForward ? 0.12 : 0;
            if (kind == 5 && creator) pick = 0.26;
            if (kind == 4 && wing) pick = 0.24;
            if (kind == 2) pick = creator ? -0.14 :
                p.Role == PlayerRole.Poacher || p.Role == PlayerRole.ShadowStriker || p.Role == PlayerRole.InsideForward ? 0.16 : 0;
            if (kind == 1)
            {
                pick = wing || p.Role == PlayerRole.InvertedWinger || p.Role == PlayerRole.InsideForward ||
                    p.Role == PlayerRole.Mezzala || p.Role == PlayerRole.CompleteForward ? 0.22 :
                    creator || p.Role == PlayerRole.Anchor || p.Role == PlayerRole.TargetForward ? -0.16 : 0;
                if (defender != null)
                {
                    // A defender already facing the ball is harder to take on than one turning back.
                    double face = (defender.FaceX * (p.X - defender.X) + defender.FaceY * (p.Y - defender.Y)) / Math.Max(1, Dist(p, defender));
                    pick -= 0.16 * face * (0.5 + p.A.Fm(Attr.Decisions) / 40.0);
                }
            }
            if (kind == 1 || kind == 5 || kind == 2)
            {
                double late = Clamp((_tm - 3600) / 1500, 0, 1);
                pick += 0.085 * p.Intent - 0.12 * late * Math.Sign(ScoreMargin(p.Team));
            }
            return Clamp(1 + preference + pick * RoleWeight(p), 0.60, 1.50);
        }

        private void Decide()
        {
            var h = _b.Holder; if (h == null) return;
            if (!h.Gk && _tm < h.ControlUntil && h.HeavyTouch > 0.6
                && Dist(h.X, h.Y, _b.X, _b.Y) > 1.5 && CanStealTouch(h))
            {
                Loose(_b.X, _b.Y, 0, 0, h.Team);
                TryLoosePickup();
                return;
            }
            if (_tm < h.ControlUntil) return;
            BreakWatch(h);   // kontra sayılması (yalnız kayıt)
            var t = _t[h.Team]; var opp = _t[1 - h.Team];
            var pressOpp = Nearest(1 - h.Team, h.X, h.Y, h.Carrying && h.Committed ? 1.2 : 2.5);   // kararlı sürüşte rakip dibine gelmeden vazgeçmez
            var D = t.D;
            bool pressSoon = false; foreach (var o in opp.Pitch) if (Dist(o.X + o.VX * 0.6, o.Y + o.VY * 0.6, h.X, h.Y) < 2.5) { pressSoon = true; break; }   // presçi 0,6 sn içinde üstünde olacak: top ayakta bekletilmez, bir dokunuştan (0,5 sn) sonra hemen oynanır — pres gelmeden pas
            double oneTouch = (0.75 - 0.45 * h.A.Fm(Attr.Decisions) / 20.0) * (1.30 - 0.60 * D.Tempo);   // karar niteliği: iyi oyuncu 0,3 sn'de, zayıf 0,7 sn'de oynar; tempo: yüksekte pres gelmeden daha çabuk (×0,92), düşükte geç (×1,20) — oyalanıp yakalanır
            bool gkHands = h.GkHands || _gkKick == h || h.Throwing;
            if (_tm < h.NextDecision && (gkHands || !(pressOpp != null && _tm >= h.NextDecision - 0.8) && !(pressSoon && _tm - h.ReceivedAt >= oneTouch))) return;
            double hx = Gx(h.Team, h.X), hy = Gy(h.Team, h.Y);
            bool pressured = pressOpp != null;
            if (h.Throwing) { ThrowIn(h, t, opp, hx, hy); return; }   // taç: elden atış, kendi seçimi (menzil, serbest adam, ilerleme)
            if (!h.Gk && !h.MustPass && _tm <= h.RoundedUntil && hx > 84)
            {   // kaleciyi geçti (TryRoundKeeper): boş kaleye vurur
                PS asstR = null; if (_tm - h.ReceivedAt < 4.0 && h.ReceivedFrom >= 0) foreach (var q in _all) if (q.P.Id == h.ReceivedFrom) { asstR = q; break; }
                if (Diag) DiagRelease(h);
                Shoot(h, ChanceType.OneOnOne, asstR); return;
            }
            if (TryFeint(h, t, opp, hx, hy)) return;
            if (TryRoundKeeper(h, t, opp, hx, hy)) return;   // kaleciyle karşı karşıya: kaleciyi çalımlama denemesi
            var options = _opts; options.Clear();   // 0 pas · 1 taşıma · 2 şut · 3 bekleme · 4 orta · 5 ara pas (tampon karar başına yeniden kullanılır)
            var dbg = OnDecide != null ? new List<(int kind, double u, double mx, double open, double recv)>() : null;
            bool sixYardZone = hx >= L - _c.MatchGoalMouthDepth && Math.Abs(hy - 34) < _c.MatchGoalMouthHalfWidth;   // kale ağzı (kale çizgisine MatchGoalMouthDepth m, orta çizgiden ± MatchGoalMouthHalfWidth m): kalabalıkta da vurur (taban fayda), şut yoksa pas
            bool boxFront = hx >= L - _c.MatchBoxFrontDepth && Math.Abs(hy - 34) < _c.MatchGoalMouthHalfWidth;       // kale önü (kale ağzını da kapsar, MatchBoxFrontDepth m): topla gezinme ve bekleme yok, ceza sahası DIŞINA pas yok — ya şut ya ceza sahasındaki arkadaşa pas (pas yoksa zayıf pozisyonda da vurur)
            bool actNow = false, shotOpt = false, zonePass = false; double runU = 0;   // actNow: sürüş (gezinme) ve bekleme seçenek değil; zonePass: kale önünden ceza sahası içine verilebilecek pas var; runU > 0: bire birde kaleci uzakta — kaleye doğru kısa koşu seçeneği ve faydası
            bool inBoxH = hx > 88.5 && Math.Abs(hy - 34) < 20.16;      // ceza sahası içi: sürüş nadir ve kısa
            bool counter = CounterActive(h.Team);   // geçiş: top yeni kazanıldı (kontra talimatı: pencere 2 / 4 / 6 sn; rakibin bloğu kurulmadıysa 12 sn'ye kadar sürer — CounterActive), ileri seçeneklere prim (düşük presli takımlar kontrayı daha çok sever)
            double cf = counter ? 1.0 + (0.15 + 0.3 * (1 - D.Press)) * (0.5 + 1.0 * D.Counter) : 1.0;   // ileri pas primi: Counter Attack (P 0,3, C 0,85) ×1,49, Control Possession (0,55 / 0,35) ×1,24, Gegenpress ×1,23
            double bk = BreakOn(h.Team) ? BreakAdv(h) : 0;   // KONTRA — BİTİRME: sayı durumu elverişliyken (0,5 / 1) bekleme ve geri pas kısılır, ileri pas / ara pas / sürüş öne alınır (GameConfig.MatchBreak*)
            double cb = counter ? Math.Max(0.5, 1 - 0.5 * (D.Counter - 0.5) * 2) : 1.0;   // geçişte geri pas cezası: Counter Attack ×0,65, Park the Bus ×0,85, Control Possession ×1 — kontra geriye dönmez
            double oppLineH = OffsideLine(h.Team);
            double hiLine = HighLine(oppLineH); bool hlOn = _c.MatchHighLineSpan > 0;   // yüksek hat payı (ara pas / aşırtma)
            double oppLineSeen = oppLineH + Gauss() * (1.3 - 0.6 * h.A.Fm(Attr.Vision) / 20.0);   // pasçının gördüğü hat: ±0,7–1,3 m hata (Vision) — hattın ötesindeki koşucuya da pas çıkabilir (ofsayt); eskiden kusursuz görüyordu
            double thruLine = hlOn ? Math.Max(oppLineH, L / 2) : oppLineH, thruSeen = hlOn ? Math.Max(oppLineSeen, L / 2) : oppLineSeen;   // ara pasın çizgisi: hat orta çizginin gerisindeyse orta çizgi
            double xgH = hx > 66 && !h.Gk ? Xg(h, ChanceType.BoxShot, out _) : 0;   // topu tutanın şut xG'si: daha iyi yerdeki arkadaşa pas kıyası
            double insideOption = 0;
            double workBox = 1 - D.Shoot;   // şut talimatı: "work into box" 0,9 … "shoot on sight" 0,1
            foreach (var m in t.Pitch)
            {
                if (m == h) continue;
                double d = Dist(h, m);
                if (d < 4 || d > 55) continue;
                if (m.Gk && !(hx < 35 && pressured)) continue;
                double mx = Gx(h.Team, m.X);
                // Pasçı hızlanan koşucunun çıkışını son baktığı konuma göre tahmin eder.
                double scanDelay = 0.46 - 0.20 * h.A.Fm(Attr.Vision) / 20.0 - 0.10 * h.A.Fm(Attr.Decisions) / 20.0;
                double lag = Clamp((h.Team == 0 ? m.VX : -m.VX) * (scanDelay + (pressured ? 0.12 : 0)), 0, 1.5);
                if (mx > L / 2 && mx > Math.Max(hx, oppLineSeen) + 0.3 + lag) continue;
                if (mx > L / 2 && mx > Math.Max(hx, oppLineH) + _c.MatchOffsideMaxMargin) continue;   // bariz ofsayttaki arkadaş adres değil (pasçı hattı yanlış görse de): ofsayt kılpayı kalır
                bool lofted = d > 34 - _c.MatchDirectAir * (D.Direct - 0.5);   // direkt oyunda daha kısa mesafeden havadan (28–40 m)
                bool movingPass = !lofted && !h.Gk && !h.MustPass && (HasPassRun(m) || m.VX * m.VX + m.VY * m.VY > 0.25);
                var aim = movingPass ? ShortAim(h, m, opp, d) : (x: m.X, y: m.Y, open: LaneOpen(h, m, opp, lofted));
                double open = aim.open;
                var rp = Nearest(1 - h.Team, m.X, m.Y, 6.0);
                double recv = rp == null ? 1.0 : 0.30 + 0.25 * D.Risk + (0.70 - 0.25 * D.Risk) * Clamp((Dist(rp, m) - 2.0) / 4.0, 0, 1);   // alıcı baskısı: 2 m'de markajlı (0,30–0,55), 6 m'de serbest
                if (h.Gk && !lofted)
                {
                    double room = OutletRoom(h, m, d / GroundSpeed(h, d));
                    recv *= 0.45 + 0.55 * Clamp((room - 1) / 4, 0, 1);
                }
                if (movingPass)
                {
                    double room = PredictedRoom(opp, aim.x, aim.y, d / GroundSpeed(h, d));
                    recv = 0.30 + 0.25 * D.Risk + (0.70 - 0.25 * D.Risk) * Clamp((room - 2.0) / 4.0, 0, 1);
                }
                if (lofted)
                {
                    // havadan pasta alıcının serbestliği uçuş süresine göre: top 2–3 sn havada kalır, 6 + 6 × uçuş m içindeki rakip (5 m/s ile) inişe yetişir — "boş" uzak kanat adamı top inene kadar kapanır
                    // (ölçü: 46 m'lik kanat değişimlerinin %61'inde inişte 2,5 m'de rakip vardı, kontrol %42)
                    double tf = d / (17.0 * BallK); var rpL = Nearest(1 - h.Team, m.X, m.Y, 6.0 + 6.0 * tf);
                    if (rpL != null) recv = Math.Min(recv, 0.30 + 0.70 * Clamp((Dist(rpL, m) - 2.0 - 5.0 * tf) / 4.0, 0, 1));
                }
                if (mx > 84 && rp != null && Dist(rp, m) < 2.0) recv *= 0.8;
                // sıkışıklık (genişlik talimatı): dar hücumda rakip yarı sahasındaki orta koridor (|y − 34| < 14) kalabalıktır — alıcının serbestliği ×(1 − 0,5 (0,5 − W)⁺) (Very narrow ×0,86, Narrow ×0,92; geniş oyunda ek yok — açılan alan rakip bloğunun genişlemesinden gelir); "play is more congested"
                if (mx > 52.5 && Math.Abs(Gy(h.Team, m.Y) - 34) < 14 && D.Width < 0.5) recv *= 1 - 0.5 * (0.5 - D.Width);
                double prog = (Gx(h.Team, m.X) - hx) / 30.0;
                double pf = 0.52 + (_c.MatchDirectProgress[0] + _c.MatchDirectProgress[1] * D.Direct) * Clamp(prog, -1, 1) + (Gx(h.Team, m.X) > 70 && prog > 0.1 ? 0.10 : 0);   // ilerleme ödülü MatchDirectProgress [taban, pas uzunluğu düğmesiyle artış]: direkt takımda biraz büyük, kısa oynayanda biraz küçük — pas uzunluğu pasın nasıl ileri gittiğini değiştirir, ileri gitme isteğini az oynatır; son üçlüğe ileri pas primli
                // kesme pası (cut-back): kanattan / çizgi dibinden ceza sahası önüne ya da penaltı noktasına gelen arkadaşa yerden geri pas — en iyi pozisyonlardan biri, geri pas cezası yok
                bool cutBack = (hx > 84 && Math.Abs(hy - 34) > 12 || hx > 92 && Math.Abs(hy - 34) > 6) && mx > 76 && mx < 94 && Math.Abs(Gy(h.Team, m.Y) - 34) < 14 && mx < hx && !lofted;   // çizgi dibinden / yarı alandan ceza sahası ortasına geri kesme
                // bırakma (lay-off): ceza sahası içinde baskı altındaki oyuncu (rakip 2,5 m'de) topu ceza yayı / penaltı noktası çevresindeki boş arkadaşa geri bırakır (14 m içinde, 78 m'den ileride, orta çizgiden 16 m içinde): şut ona
                bool layOff = !cutBack && inBoxH && (pressured || xgH < 0.12) && !lofted && mx >= 78 && mx < hx && d <= 14 && Math.Abs(Gy(h.Team, m.Y) - 34) < 16 && (rp == null || Dist(rp, m) > 3.0);   // bırakma: baskı altında ya da zayıf şut yerinde (xG < 0,12), 3 m'de markajcısı olmayan arkadaşa — eskiden yalnız 6 m'de kimse yoksa (kalabalık ceza sahasında hiç çıkmıyordu, forvet her topa vuruyordu)
                if (cutBack || layOff)
                {
                    pf = Math.Max(pf, cutBack ? 0.95 + 0.04 * Math.Max(0, 0.5 - D.CrossFreq) * 2 : 0.90);
                    // kesme / bırakma hattı: savunmacılar kaleye dönük geri adımdadır, top arkalarından geçer — yetişme payı 1,5 m/s, 1 m'de kapalı 4 m'de açık (normal pas kuralıyla kalabalık ceza sahasında hat hiç açılmıyor, kesme pası hiç çıkmıyordu)
                    double md = GroundLaneMinD(h, _b.X, _b.Y, aim.x, aim.y, opp, m, 1.5);
                    open = Math.Max(open, Clamp((md - 1.0) / 3.0, 0, 1));
                }
                // kanat değişimi: boş duran uzak kanattaki arkadaşa (yanal 20 m+, 50 m'ye kadar) havadan pas — kolektif ilerlemenin ana aracı: uzun pas cezası ve havadan cezası hafif (blok topun yanına yığılmışken uzak kanat boştur)
                bool switchPlay = lofted && rp == null && Math.Abs(Gy(h.Team, m.Y) - hy) >= 20 && Math.Abs(Gy(h.Team, m.Y) - 34) > 14 && d <= 50 && mx > 30 && prog > -0.2;
                double distF = switchPlay ? 0.50 : d > 35 ? Math.Max(0.04, (rp == null ? 0.47 : 0.37) + _c.MatchDirectLong * (D.Direct - 0.5)) : d < 10 ? 0.6 + 0.04 * d : 1.0;   // çok kısa pas da, çok uzun pas da az tercih; boş alıcıya uzun pas daha kabul edilir
                double q = 0.75 + 0.25 * m.Comp[(int)Comp.Create] / 20.0;
                if (rp == null && prog > 0.2) pf += 0.10;   // boş duran ileri arkadaş: ilerleme primi (top boşa oynanır, sürülmez)
                double u = open * recv * pf * distF * q;
                if (lofted) { double dl = _c.MatchDirectLoft * (D.Direct - 0.5); u *= Math.Max(0.05, switchPlay ? 0.52 + 0.2 * dl : rp == null ? 0.405 + 0.25 * dl : 0.29 + 0.22 * dl); }
                if (lofted && Math.Abs(m.Y - h.Y) >= 25 && !h.MustPass)
                {
                    double flight = d / (17 * (1 + _c.MatchTempoPass * (D.Tempo - 0.5)) * BallK);
                    u *= SwitchValue(h, m, opp, flight);
                    if (u < 0.06) continue;
                }
                if (m.Gk) u *= pressured && hx < 30 ? 0.85 : 0.5;   // kaleciye geri pas: baskı altında kendi üçlüğünde doğal çıkış
                if (counter && prog > 0.2) u *= cf; else if (counter && prog < -0.15 && hx < 70) u *= cb;   // geçişte ileri prim / geri ceza (kendi 70 m'sinde)
                if (bk > 0) { if (prog > 0.1) u *= 1 + _c.MatchBreakForward * bk; else if (prog < -0.15 && !cutBack && !layOff) u *= 1 - (1 - _c.MatchBreakBack) * bk; }   // kontra bitirme: ileri pas primi, geri pas cezası (kesme / bırakma hariç)
                if (counter && prog > 0.2 && d > 25) u *= 1 + _c.MatchCounterOutlet * (D.Counter - 0.5) * 2;   // geçişte uzun çıkış pası (25 m+ ileri): Counter-attack'ta ×1,6'ya kadar prim, Hold shape'te ×0,4'e kadar ceza — kazanılan top hemen ileriye / tutulur
                if (prog > 0.27 && hx < 55 && _chain != null && _tm - _chain.StartSecond > 12) u *= 1.25;   // ilerleme dürtüsü: sahiplik 12 sn'yi geçmiş, top hâlâ kendi yarı sahasında — ileri (8 m+) seçeneklere prim (baskı yokken sonsuz top çevirme olmasın)
                if (h.CarryM > 10 && prog > 0.1) u *= 1 + 0.25 * Math.Min(1, (h.CarryM - 10) / 15);   // sürüşten sonra topu bırakma: 10 m'den uzun sürenin ileri pasına +%25'e kadar prim (kolektif oyun)
                if (Math.Abs(Gy(h.Team, m.Y) - 34) > 20 && rp == null && prog > -0.15 && mx > 30) u *= 0.90 + 0.50 * D.Width;   // kanatta boş adam: kanat değişimi / kanada açılma (genişlik düğmesi: Very narrow ×1,00, Normal ×1,13, Very wide ×1,25, Wing Play ×1,30)
                // genişlik talimatı pas uzunluğunda: dar → kısa pas (< 12 m) ×(1 + 0,7 (0,5 − W)) (Very narrow ×1,20), uzun pas (> 25 m) ×(1 − 0,7 (0,5 − W)) (×0,80); geniş tersi (Very wide kısa ×0,87, uzun ×1,13) — "kısa pas seçeneği çok / kanat değişimi zor"
                if (d < 12) u *= 1 + 0.7 * (0.5 - D.Width); else if (d > 25 && !switchPlay) u *= 1 - 0.7 * (0.5 - D.Width);   // kanat değişiminin kendi çarpanı var (yukarıda), iki kez sayılmaz
                if (d < 15 && prog > -0.1) u *= 1 + 0.6 * (0.5 - D.Direct);   // direktlik: kısa oyunda 15 m içindeki geri olmayan pas ×(1 + 0,6 (0,5 − D)) (Much shorter ×1,29, Control Possession ×1,15, Counter Attack ×0,88) — "retain the ball" ama kısa paslarla ilerler, geriye çevirmez
                else if (prog < -0.15 && hx < 60 && D.Direct < 0.5 && !pressured) u *= 1 - 0.5 * (0.5 - D.Direct);   // kısa oyunda baskısız geri pas (5 m+) ×(1 − 0,5 (0,5 − D)) (Much shorter ×0,75): top geriye çevrilip durmaz, kısa adımlarla ilerler
                // hücum odağı talimatı (rakip yarı sahasında): sol / sağ kanat — alıcının yanal konumuna göre ±%25 (çizgide tam); kanatlar / orta — kenardaki alıcı ±%30, ortadaki ∓%30 (aynı çarpan ara pasa da)
                double focusPass = 1.0;
                if (mx > 40 && (D.FocusSide != 0 || D.FocusWide != 0))
                {
                    double my0 = Gy(h.Team, m.Y), lat = Clamp((my0 - 34) / 30.0, -1, 1), wideness = Math.Min(1, Math.Abs(my0 - 34) / 24.0);
                    focusPass = (1 + _c.MatchFocusPass * D.FocusSide * lat) * (1 + _c.MatchFocusWidePass * D.FocusWide * (2 * wideness - 1)); u *= focusPass;
                }
                // İlerlemeden aynı iki oyuncu arasında hemen gidip gelen paslar az değerlidir; baskıdan çıkış hâlâ seçilebilir.
                bool wallRun = m.P.Id == h.ReceivedFrom && _tm < m.RunUntil && Gx(h.Team, m.RunX) > hx + 3 && hx > _c.MatchOneTwoFrom;   // pası veren ver-kaç koşusunda ve koşusu topu tutanın önüne çıkıyor: duvar pası
                if (m.P.Id == h.ReceivedFrom && _tm - h.ReceivedAt < 6 && mx < hx + 3 && !wallRun)
                    u *= pressured ? 0.80 : 0.55;
                // duvar pası: pası veren ver-kaç koşusundaysa ve koşusu topu tutanın önüne çıkıyorsa ona yerden pas × (1 + MatchOneTwoPass) — bir-iki ile ilerlenir, ceza sahasına girilir
                if (wallRun && !lofted) u *= 1 + _c.MatchOneTwoPass;
                // koşu yoluna pas (karar): boşluğa istek koşusu yapan arkadaşa yerden pas × (1 + MatchReqRunPass) — top koşana gider
                if (!lofted && _tm < m.ReqUntil) u *= 1 + _c.MatchReqRunPass;
                // Ceza sahası çevresinde arkadaşa pas ("topu ceza sahasında işle"): son üçlükte 22 m içindeki, 78 m'den ilerideki arkadaşın yerindeki xG topu tutanınkinin en az %45'iyse (talimata göre %33–57) pasın faydası alıcının ŞUT faydasıyla yarışır
                // (daha iyi yerdeyse — ×1,15+ — tam, benzer yerdeyse (%70+) ×0,75, daha geride / dar açıdaysa ×0,55: penaltı noktasına geri bırakma, yan pas) — 1,3 × xG_alıcı × hat (kesme pası hat kuralı: savunmacılar geri adımda, 1 m'de kapalı 4 m'de açık)
                // × (0,55 + 0,45 × alıcı serbestliği) × (0,7 + 0,8 × work-into-box). Geri pas yasağından muaf (ceza sahası içinden penaltı noktasına / ceza yayına bırakma). Şut talimatı: "work into box" ×1,42, normal ×1,1, "shoot on sight" ×0,78.
                // Eskiden ceza sahası çevresindeki yan pas ilerleme getirmediğinden faydası ~0,1'de kalıyor, kalabalıkta hat açıklığı 0,08'in altında kalınca aday bile olmuyor, şut (1,3 × xG + 0,07) hep kazanıyordu: forvet her girişte vuruyordu.
                double service = 0;
                bool boxPass = false;
                if (xgH > 0 && mx > 78 && !lofted && d <= 22 && !m.Gk)
                {
                    double xgM = Xg(m, ChanceType.BoxShot, out _);
                    if (xgM > Math.Max(0.04, xgH * (0.6 - 0.3 * workBox)))   // eşik şut talimatıyla: normal %45, "work into box" %33 (geri bırakma da olur), "shoot on sight" %57
                    {
                        double openB = Math.Max(open, Clamp((GroundLaneMinD(h, _b.X, _b.Y, aim.x, aim.y, opp, m, 1.5) - 1.0) / 3.0, 0, 1));
                        double rel = xgM >= xgH * 1.15 ? 1.0 : xgM >= xgH * 0.7 ? 0.75 : 0.55;
                        // Görülen pasın değeri alıcının alanına, pas yoluna ve verenin tercihlerine bağlı.
                        service = xgM * openB * (0.55 + 0.45 * recv);
                        double passPreference = BoxPassPreference(h, xgH, xgM, openB, recv);
                        u = Math.Max(u, 1.3 * service * (0.7 + 0.8 * workBox) * rel * passPreference);
                        open = openB;
                        boxPass = true;
                    }
                }
                // Son 29 m'den (ceza sahası önü ve içi) tam geriye pas yok: geriye 3 m'den fazla ve yana açılmadan (geri > yan) gelen adrese pas verilmez — yana, çapraz ileri ya da şut;
                // kesme pası (çizgi dibinden ceza sahası önüne) ayrıdır. Ceza sahası önünde baskı altındaysa son çare olarak ×0,25; ceza sahası içinden hiç.
                double dxp = mx - hx, dyp = Math.Abs(Gy(h.Team, m.Y) - hy);
                if (hx > 80 && dxp < -3 && dyp < -dxp && !cutBack && !layOff && !boxPass) { if (hx >= 88 || !pressured) continue; u *= 0.25; }
                if (hx > 80 && dxp < -12 && !cutBack && !h.MustPass) continue;   // son 25 m'den 12 m'den fazla geriye pas yok (baskıda da): ceza sahası kenarından 30 m geriye, uzak kanattaki arkadaşa pas atılıyordu — bırakma yakındakine (lay-off), uzağa değil
                // Ceza sahası içinden uzağa pas yok: ya şut, ya orta, ya 28 m içindeki ve 72 m'den ilerideki arkadaşa (kesme pası, ceza sahası önüne bırakma) — ceza sahasından ta geriye, orta sahaya pas yok; havadan pas da yok (orta ayrı seçenek)
                if (inBoxH && (mx < 72 || d > 28 || lofted) && !layOff) continue;
                if (boxFront && (mx < 88.5 || Math.Abs(Gy(h.Team, m.Y) - 34) > 20.16 || d > _c.MatchGoalMouthPassDist)) continue;   // kale önünden ceza sahası DIŞINA pas yok: ya şut ya ceza sahası içindeki yakın arkadaşa (MatchGoalMouthPassDist m içinde)
                if (hx > 76 && dxp >= -3 && dxp < 6 && dyp > 6) u *= 1.3 + 0.6 * Math.Max(0, D.Patience - 0.5);
                // Kapalı bir yerden pas, yalnızca seçenek sayısı çok olduğu için kura kazanmasın.
                bool toFeet = lofted || open > 0.08;
                bool through = (m.Row <= 1 || m.WideAtt) && mx > 30 && mx < 97 && mx >= thruLine - 6 - _c.MatchHighLineDepth * hiLine
                    && mx <= thruSeen + 0.3 + lag && mx > hx + 3 && d < 42 + _c.MatchHighLineReach * hiLine;
                if (!toFeet && !through) continue;
                var sight = PassSight(h, m, d, pressured, through, wallRun);
                if (!sight.player) continue;
                if (toFeet && boxPass && mx >= 88.5 && Math.Abs(Gy(h.Team, m.Y) - 34) < 20.16)
                    insideOption = Math.Max(insideOption, service);
                if (toFeet) { options.Add((0, m, lofted, u)); if (OnDecide != null) dbg.Add((0, u, mx, cutBack || layOff ? -open : open, recv)); }   // ayıklama: kesme / bırakma adayında açıklık eksi işaretli
                // ara pas: hatta yapışmış ileri oyuncuya hattın arkasına (koşuyla buluşur); risk hız ve hat açıklığıyla
                // YÜKSEK HAT: hat orta çizginin gerisindeyse geçerli çizgi orta çizgidir (kendi yarısındaki koşucu ofsayt olmaz); hat yüksekse (HighLine) daha derindeki koşucu, daha uzaktan, daha uzun koşu payıyla
                if (through && sight.run)
                {
                    var leadPoint = ThroughAim(h, m, hiLine, false);
                    double run = leadPoint.run;
                    double gx2 = Gx(h.Team, mx + run), gy2 = leadPoint.y;
                    double openT = LaneOpenTo(h, gx2, gy2, opp, 1.0, true);   // ara pas hattı: hattaki savunmacılar topa dönük ve geri adımda, yetişme payı saniyede 1 m (normal pasta 4) — eski payla hattın arası hiç açılmıyor, maçta 1 yerden ara pas oluyordu; kesme uçuşta fiziksel olarak çözülür
                    double pace = 0.6 + 0.4 * m.Comp[(int)Comp.Pace] / 20.0;
                    double gate = 0.45 - 0.25 * D.Risk; bool chip = openT < gate && oppLineH < 72 && d > 15 && d < 36 + _c.MatchHighLineReach * hiLine && run >= 6;   // hat kapalıysa ve hattın arkasında alan varsa: aşırtma (havadan, kesilemez; alıcı koşarak alır); 36 m'den uzağa ve hattın arkasında 6 m'den az yer varken aşırtılmaz
                    // aşırtma bir yarış: alıcının dibindeki (6 m) rakip yarışa önde başlar — 1 m'de ×0,25, 5 m'de serbest; koşuda olan alıcı (ileri 2 m/s+) ×1,3, duran ×0,45 — duran forvete aşırtma nadir; taban 0,22 (0,35'te maçta 22 aşırtma oluyordu, hedef ~12)
                    var rpT = Nearest(1 - h.Team, m.X, m.Y, 6.0);
                    double chipF = !chip ? 1.0 : (rpT == null ? 1.0 : Clamp((Dist(rpT, m) - 1.0) / 4.0, 0.25, 1.0)) * ((m.VX * (h.Team == 0 ? 1 : -1)) > 2.0 ? 1.3 : 0.45);
                    double ut = (chip ? 0.22 : openT < gate ? 0 : 0.85 * openT) * chipF * pace * (0.48 + 0.27 * Math.Min(1, (mx + run - 60) / 40)) * cf * (0.8 + 0.2 * h.Comp[(int)Comp.Create] / 20.0) * (0.7 + 0.6 * D.Risk) * (chip ? 0.8 + 0.2 * h.Comp[(int)Comp.BuildUp] / 20.0 : 1.0) * (m.Row == 0 ? 0.75 : 1.25);   // ara pas: kanat / hücum ortasının koşusu da adres (forvet ×0,75, diğerleri ×1,25)
                    ut *= focusPass * (0.7 + 0.6 * D.Reception) * (1 + _c.MatchHighLineUrge * hiLine);   // hücum odağı: ara pas da odak alanındaki koşucuya (orta koridor / kanat); pas alımı: Pass to feet ×0,7 (az ara pas), Pass into space ×1,3; yüksek hattın arkası: × (1 + MatchHighLineUrge × pay)
                    ut *= Clamp(run / 4, 0.12, 1) * (0.4 + 0.6 * Clamp(PredictedRoom(opp, gx2, gy2, d / (16 * BallK)) / 4, 0, 1));
                    if (bk > 0) ut *= 1 + _c.MatchBreakForward * bk;   // kontra bitirme: ara pas primi
                    if (ut > 0) options.Add((5, m, chip, ut));
                }
            }
            // Taşıma: sabit 10 m ileri değil, açık bir koridora kısa koşu.
            var carry = CarryPoint(h, opp);
            // Sürüş uzunluğu: her oyuncunun doğal sürüş payı vardır (12 + 10 × taşıma/20 + 8 × risk m; kontrada +8) — yarısına kadar tam, sonra sürüş seçeneği eriyip pas öne geçer (taban 0,25):
            // tek oyuncu orta sahadan ceza sahasına 60 m sürmez, top arkadaşa oynanır. Peşindeki rakipler (4,5 m içinde, geride) sürüşü ayrıca caydırır (her biri −%15, en çok iki).
            double hTire = Tire(h);
            double carryCap = ((12 + 10 * h.Comp[(int)Comp.Carry] / 20.0 + 8 * D.Risk) * (hx > 52 && (h.Row <= 1 || h.WideAtt) ? 1.4 : 1.0) * (0.8 + 0.4 * D.Dribble) + (counter ? 4 + 8 * D.Counter : 0)) * (1 - 0.35 * hTire);   // yorgun oyuncu daha kısa sürer (pay −%35'e kadar), topu daha erken bırakır   // çalım talimatı: sürüş payı ×0,84 (Discourage) – 1,16 (Encourage)   // rakip yarı sahasındaki ileri oyuncu (kanat / forvet) daha uzun sürer (×1,4): kanat koşusu kalır, orta sahadan 60 m koşu kalmaz
            double carryFade = h.CarryM <= 0.5 * carryCap ? 1.0 : Clamp(1 - (h.CarryM - 0.5 * carryCap) / carryCap, carry.space > 0.6 ? 0.45 : 0.25, 1);   // önü açıkken (alan > 0,6) sürüş payı erise de taban 0,45: boş alanda duran / sürüklenen sürücü olmaz — pas yoksa koşu sürer
            int chasers = 0; foreach (var o in opp.Pitch) if (!o.Gk && Gx(h.Team, o.X) < hx && Dist(o, h) < 4.5) chasers++;
            {
                double u = (0.14 + 0.46 * carry.space + 0.30 * Math.Max(0, carry.space - 0.6) / 0.4) * (0.55 + 0.45 * h.Comp[(int)Comp.Carry] / 20.0)   // önü boşsa (alan > 0,6) sürüş güçlü seçenek
                    * (hx < 85 ? 1.0 : sixYardZone ? 0.1 : inBoxH ? 0.2 : Math.Abs(hy - 34) > 14 && hx < 96 ? 0.9 : 0.5) * (counter ? 0.9 + 0.25 * cf : 1.0) * (hx < 35 ? 0.8 + 0.4 * D.Risk : 1.0)   /* ceza sahası içinde sürüş nadir, altıpasta neredeyse hiç: tek dokunuş ya şut ya pas; kanattan çizgi dibine sürüş serbest (kesme pası için) */
                    * (Math.Abs(hy - 34) > 20 && hx > 40 && carry.space > 0.5 ? 1.0 + 0.35 * D.Width : 1.0)   // kanatta önü açık oyuncu çizgi boyunca sürer
                    * carryFade * (1 - 0.15 * Math.Min(2, chasers)) * (1 - 0.25 * hTire);   // yorgun oyuncu sürmeyi daha az seçer (−%25'e kadar): pas öne geçer
                if (_restart == Restart.None && _b.Holder == h && h.Gk) u = 0.02;
                u *= 0.75 + 0.5 * D.Dribble;   // çalım talimatı: taşıma faydası ×0,80 (Discourage) … ×1,20 (Encourage)
                // ÖNÜ KAPALIYKEN PAS (karar): en açık koridor da darsa (alan < MatchCarryTightSpace: rakip yola 1 + 3,5 × alan m'den yakın) sürüş faydası düşer — alan 0'da × MatchCarryTightK × (0,7 + 0,6 × Dribbling/20),
                // eşiğe doğru 1'e çıkar: sürücü iki rakibin arasına dalmak yerine topu arkadaşına oynar (iyi çalımcı daha az çekinir).
                if (_c.MatchCarryTightSpace > 0 && carry.space < _c.MatchCarryTightSpace) { double tk = Clamp(_c.MatchCarryTightK * (0.7 + 0.6 * h.A.Fm(Attr.Dribbling) / 20.0), 0, 1); u *= tk + (1 - tk) * carry.space / _c.MatchCarryTightSpace; }
                u *= 1 - 0.30 * RecoveryLoad(h);
                if (bk > 0 && carry.space > 0.4) u *= 1 + _c.MatchBreakForward * bk;   // kontra bitirme: önü açıkken sürüş primi
                if (hx > 40 && InFocus(t, h)) u *= 1 + _c.MatchFocusCarry;   // hücum odağı: odak alanındaki oyuncu rakip yarı sahasında daha çok sürer (×1,15) — hücum sorumluluğu
                options.Add((1, null, false, u));
            }
            // şut
            if (hx > 66 && !h.Gk)
            {
                double dgoal = Dist(hx, hy, L, 34);
                bool oneOnOne = IsOneOnOne(h, hx, dgoal);
                double xg = Xg(h, oneOnOne ? ChanceType.OneOnOne : ChanceType.BoxShot, out _);
                double shotAng = Math.Abs(DMath.Atan2(GoalY1 - hy, L - hx) - DMath.Atan2(GoalY0 - hy, L - hx)) * 180 / Math.PI;   // kale açısı: 10°'nin altından (çizgi dibi, köşe) şut seçeneği yok — kesme pası / orta
                // zayıf pozisyondan şut yok (xG < 0,06): top çevrilir — baskı altında 0,03'e kadar iner; uzaktan şut (20 m üstü) ayrı: xG tabanında da denenir, sıklığı risk düğmesinden
                // içeri kırma şutu: kanat hücumcusu yarı alanda (orta çizgiye 5–20 m), kaleye 14–26 m, 78 m'den ileride, baskısız, topu sürerek (3 m+) ya da yeni (2 sn) almışken — Salah / Saka tipi ters kanat vuruşu; eşik 0,35 × şut eşiği (0,067; 18 m'den uzakta uzaktan şut eşiği de geçerli), faydası uzaktan şut / bitiricilik niteliğiyle (aşağıda)
                bool cutIn = h.WideAtt && (pressOpp == null || Dist(pressOpp, h) >= 1.8) && dgoal >= 14 && dgoal <= 25 && Math.Abs(hy - 34) >= 4 && Math.Abs(hy - 34) <= 20 && hx >= 76 && (h.CarryM > 3 || _tm - h.ReceivedAt < 2.5);
                // Baskı, şut hattı ve savunma yerleşimi Xg içinde değerlendirilir.
                // Önceki şutlar aynı pozisyonda kararı değiştirmez.
                double q0 = _c.MatchShotXgMin;
                if (boxFront) foreach (var o in options) if (o.kind == 0 && o.u >= 0.02) { zonePass = true; break; }   // kale önünde ceza sahası içine verilebilecek pas var mı
                if (dgoal < 34 && shotAng >= 10 && (sixYardZone && xg >= 0.3 * q0 || boxFront && !zonePass || xg >= q0 || pressured && xg >= 0.7 * q0 || dgoal > 18 && xg >= _c.MatchLongShotXgMin * (1 - 0.6 * Clamp((dgoal - 20) / 10.0, 0, 1)) || cutIn && xg >= 0.35 * q0))   /* uzaktan şut (18 m+) kendi eşiğiyle (MatchLongShotXgMin; 20 m'den 30 m'ye ×1 → ×0,4: uzaklaştıkça xG doğal olarak düşer, 25–28 m'den de denenir): ceza sahası eşiği yükselince uzaktan şut azalmasın */   /* altıpas çevresinde eşik düşük (×0,3): kalabalıkta bile şut seçenek */
                {
                    double u = 1.3 * xg * (dgoal > 22 ? 0.5 + D.Risk : 1.0) + (hx > 88 ? 0.015 : 0)
                        + (!pressured && dgoal < 24 ? 0.02 : 0)
                        + (!pressured && dgoal > 20 ? 0.02 * D.Risk : 0);
                    if (!pressured && dgoal >= 18 && dgoal <= 30 && Math.Abs(hy - 34) < 16)
                    {
                        double power = Clamp((h.Comp[(int)Comp.LongShot] - 8) / 10.0, 0, 1);
                        u += 0.16 * power * power * Clamp((shotAng - 10) / 7, 0, 1);
                    }
                    if (dgoal > 18 && !cutIn) u *= _c.MatchLongShotUrge;   // uzaktan şut isteği (18 m+): şut hacminin ceza sahası dışına düşen payı
                    if (dgoal <= 18 && !sixYardZone && xg < 0.18)
                        u *= 0.9 * Clamp(DMath.Pow(xg / 0.18, 1.5), 0.08, 1);
                    shotOpt = true;
                    if (sixYardZone) u = Math.Max(u, 0.30 * Clamp(shotAng / 25.0, 0.4, 1));   /* kale önünde kalabalıkta da vurur: taban fayda (dar açıda ×0,4'e kadar küçülür — çizgi dibinden içerideki arkadaşa pas öne geçer) — top sürülmez, oyalanılmaz */
                    if (cutIn) { double sk = Math.Max(h.Comp[(int)Comp.LongShot], h.Comp[(int)Comp.Finish]); u = Math.Max(u, (0.28 + 0.30 * Clamp((sk - 10) / 8.0, 0, 1)) * Clamp(xg / 0.05, 0.5, 1.2) * (dgoal > 19 && carry.space > 0.6 ? 0.5 : 1.0)); }   // önü açıkken (koridor alanı > 0,6) 19 m'den uzaktan vurmaz, biraz daha sokulur   // içeri kırma şutu: nitelik 10'da 0,28, 18'de 0,58 (şut talimatı ×0,68–1,32; xG 0,03'te ×0,6, 0,06+'da ×1,2) — kanat çizgi dibine inmek yerine yarı alandan vurur
                    // kesme pasına / bırakmaya gelişine vuruş: çizgi dibinden (84 m+, dışarıdan) geriye gelen pası ya da ceza sahasından bırakılan topu 2 sn içinde alan oyuncu, kaleye 22 m içindeyse ilk dokunuşta vurur (×2,5, en az 0,35) — top yeniden çevrilmez
                    bool setUp = _tm - h.ReceivedAt < 2.0 && h.AssistFromX > 0 && h.AssistFromX > hx + 1 && dgoal < 22 && (h.AssistFromX > 84 && Math.Abs(h.AssistFromY - 34) > 12 || h.AssistFromX > 88.5 && Math.Abs(h.AssistFromY - 34) < 20.16);
                    if (setUp) u = Math.Max(u * 2.5, 0.35);
                    // Talimatı yalnızca bir defa, uzaktaki adayın tercihinde uygula.
                    if (dgoal > 18 && !inBoxH && !oneOnOne)
                    {
                        double range = Clamp((dgoal - 18) / 4, 0, 1);
                        double view = Clamp((shotAng - 10) / 8, 0, 1);
                        double weight = Clamp(_c.MatchLongShotWill * 0.25, 0, 0.55);
                        double ask = (D.LongShot - 0.5) * 2 * range;
                        u *= 1 + ask * weight * (ask > 0 ? view * (pressured ? 0.5 : 1) : 1);
                    }
                    if (oneOnOne)
                    {   // bire bir: kaleci vuruş mesafesine (MatchOneOnOneShootDist, karar başına kurayla) girdiyse hemen vurur — dibine kadar sokulmaz; kaleci daha uzaktaysa ve kaleye MatchOneOnOneRunFrom m'den uzaksa kaleye koşar (0,5 sn sonra yeniden bakar)
                        u = Math.Max(u * 1.3, 0.40); actNow = true;
                        var gkO = opp.Gk; bool gkAhead = gkO != null && gkO.OnPitch && Gx(h.Team, gkO.X) > hx;
                        if (gkAhead && Dist(gkO, h) <= Range(_c.MatchOneOnOneShootDist, 0)) u = Math.Max(u, 1.0);
                        else if (gkAhead && dgoal > _c.MatchOneOnOneRunFrom) runU = _c.MatchOneOnOneRunUrge;
                    }
                    if (!oneOnOne && !sixYardZone)
                    {
                        // Sabırlı hücum, görülen ve ulaşılabilir bir iç pas varsa şutu erteleyebilir.
                        // Açık kalede veya güvenli bir alternatif yokken fırsatı koru.
                        double alternative = Clamp((insideOption - 0.75 * xg) / 0.15, 0, 1);
                        u *= 1 - 0.48 * Math.Max(0, D.Patience - 0.5) * alternative;
                        u *= ShotPreference(h, dgoal, xg, pressured);
                    }
                    if (Diag) { if (oneOnOne) DbgP(h, 5); if (sixYardZone) DbgP(h, 11); if (setUp) DbgP(h, 12); }
                    options.Add((2, null, false, u));
                }
            }
            // orta: kanattan son üçlükte
            double cfk = EarlyCrossBias(D.CrossFreq, hx);
            if (hx > 68 - 6 * cfk && Math.Abs(hy - 34) > 14 - 2 * cfk && !h.Gk)
            {
                int inBox = 0; foreach (var p in t.Pitch) if (p != h && Gx(h.Team, p.X) > 84 && Math.Abs(Gy(h.Team, p.Y) - 34) < 20) inBox++;
                if (inBox > 0) options.Add((4, null, true, 0.8 * (0.07 + 0.035 * Math.Min(3, inBox) + 0.09 * h.Comp[(int)Comp.Cross] / 20.0)
                    * (0.5 + D.Width) * (1 + 0.9 * cfk) * (hx > 88 ? 1.0 : hx > 78 ? 0.8 + 0.1 * cfk : 0.5 + 0.2 * cfk)));
            }
            // uzaklaştırma: kendi üçlüğünde baskı altında uzun top ileri
            if (hx < 30 && pressured && !h.Gk)
            {
                PS fw = null; double fwx = 0; foreach (var p in t.Pitch) { if (p.Gk || p == h) continue; double x = Gx(h.Team, p.X); if (x > L / 2 && x > Math.Min(oppLineSeen + 0.3, oppLineH + _c.MatchOffsideMaxMargin)) continue; if (fw == null || x > fwx) { fw = p; fwx = x; } }   // en ileri (eşitlikte sıradaki ilk) — hattın ötesinde kalmış forvete vurulmaz (eskiden en ileri oyuncu 3–7 m ofsayttayken de adresti)
                if (fw != null) options.Add((0, fw, true, 0.45 + 0.45 * D.Direct));   // baskı altında kendi üçlüğünde uzun top: top kaybından iyidir
            }
            // kaleci dağıtımı: kısa seçenek boşsa (25 m içinde, 6 m'de rakip yok) kısa; değilse orta üçlükteki en iyi kafacıya uzun (Direct uzunu sever)
            if (h.Gk)
            {
                bool shortFree = false;
                foreach (var m in t.Pitch)
                {
                    if (m == h || m.Gk) continue;
                    double distance = Dist(h, m);
                    if (distance >= 4 && distance < 25 && LaneOpen(h, m, opp, false) > 0.45 &&
                        OutletRoom(h, m, distance / GroundSpeed(h, distance)) >= 5)
                    { shortFree = true; break; }
                }
                var gc = _gkCand; gc.Clear(); var gk2 = _gkKey; gk2.Clear();
                bool noOff = _gkKick == h;   // kale vuruşunda ofsayt yoktur
                foreach (var m in t.Pitch) { if (m == h || m.Gk) continue; double x = Gx(h.Team, m.X); if (!noOff && x > L / 2 && x > Math.Min(oppLineSeen + 0.3, oppLineH + _c.MatchOffsideMaxMargin)) continue; if (x > 30 && x < 78) { gc.Add(m); gk2.Add(-x); } }
                SortByKey(gc, gk2);   // en ileriden geriye (kararlı)
                PS target = null; double tbest = 0; for (int k = 0; k < gc.Count && k < 4; k++) { double v = gc[k].Comp[(int)Comp.Aerial] + gc[k].Comp[(int)Comp.Heading]; if (target == null || v > tbest) { target = gc[k]; tbest = v; } }   // en ileri dört oyuncudan en iyi kafacı
                bool gkRestart = noOff || h.GkHands;
                bool gkPressed = !gkRestart && ClosingPressure(h) > 0.25;
                if (target != null) options.Add((0, target, true, (gkRestart ? 0.52 : 0.42) + _c.MatchDirectKeeper * (D.Direct - 0.5) + (shortFree ? 0 : 0.35) + (gkPressed ? 0.30 : 0)));   // degaj: kale vuruşunda ve elindeki topta uzun seçenek güçlü (direktlik), kısa adres yoksa ya da baskı varsa kesin
            }
            if (boxFront && (shotOpt || zonePass)) actNow = true;   // kale önü: şut ya da ceza sahası içine pas varken gezinme ve bekleme yok (ikisi de yoksa — çizgi dibinde dar açı, yanında kimse yok — sürer)
            if (actNow) options.RemoveAll(o => o.kind == 1);   // kale önünde / bire birde topla gezinme yok
            if (runU > 0) options.Add((1, null, true, runU));   // kaleye koşu (taşıma seçeneği; "lofted" işareti = hedef kale ortası yönü)
            double twD = Tw(h.Team);
            double wait = (sixYardZone ? 0.02 : hx >= 88 ? 0.08 : pressured ? (hx > 76 ? 0.10 : 0.06) : (hx > 76 ? 0.30 : 0.20)) * (1 + _c.MatchTimeWasteHold * Math.Max(0, twD - 0.5) * 2 - 0.4 * Math.Max(0, 0.5 - twD) * 2) * Math.Max(0.1, 1 - _c.MatchTempoWait * (D.Tempo - 0.5) * 2);   // tempo: düşük tempoda bekleme ×1,7'ye kadar (topta oyalanma), yüksekte ×0,3'e kadar   // zaman geçirme: bekleme ×2,0 (More often) … ×0,6 (etkin değer 0)   // son 29 m'de geri pas yok: açılan yoksa topla yana sürüklenir, zorlama şut atmaz; ceza sahası içinde oyalanma yok
            if (carry.space > 0.6 && hx > 40 && !inBoxH) wait *= 0.25;   // önü boş sürücü beklemez / sürüklenmez: ya koşar ya oynar (gerçek maçta boş alanda duran yok)
            if (bk > 0) wait *= _c.MatchBreakHold;   // kontra: topla beklenmez (akış kesilmez) — sayı durumundan bağımsız
            if (!actNow) options.Add((3, null, false, wait));   // bekleme: baskı altında neredeyse hiç; kale önünde / bire birde şut ya da pas varken hiç
            // Duran top vurucusu (taç, serbest vuruş, kale vuruşu) topu sürerek, bekleyerek ya da şutla başlayamaz: yalnız pas / ara pas / orta / degaj; hiç pas adayı yoksa en yakın arkadaşa
            if (h.MustPass)
            {
                options.RemoveAll(o => o.kind == 1 || o.kind == 2 || o.kind == 3);
                if (options.Count == 0) { PS nm = null; double nd = 0; foreach (var m in t.Pitch) { if (m == h || m.Gk) continue; double dd = Dist(m, h); if (nm == null || dd < nd) { nm = m; nd = dd; } } if (nm != null) options.Add((0, nm, Dist(nm, h) > 30, 0.3)); }
            }
            // Pas seçenekleri en iyi dörde indirilir: sekiz güvenli pas tek taşıma / şut seçeneğine sekiz oyla üstün gelmesin.
            {   // faydaya göre (azalan, eşitlikte giriş sırası — OrderByDescending gibi) ilk dört pas / ara pas kalır, gerisi çıkar; seçeneklerin sırası korunur
                var defender = h.Job == 0 ? null : Nearest(1 - h.Team, h.X, h.Y, 4.5);
            for (int i = 0; i < options.Count; i++)
            {
                var option = options[i];
                option.u *= RoleChoice(h, option.kind, option.who, option.lofted, defender);
                options[i] = option;
            }
            var pi = _passIdx; pi.Clear(); var pk = _passKey; pk.Clear();
                for (int i = 0; i < options.Count; i++) if (options[i].kind == 0 || options[i].kind == 5) { pi.Add(i); pk.Add(-options[i].u); }
                if (pi.Count > 4)
                {
                    SortByKey(pi, pk);
                    if (_drop.Length < options.Count) _drop = new bool[options.Count * 2];
                    Array.Clear(_drop, 0, options.Count); for (int k = 4; k < pi.Count; k++) _drop[pi[k]] = true;
                    int wpos = 0; for (int i = 0; i < options.Count; i++) if (!_drop[i]) options[wpos++] = options[i];
                    options.RemoveRange(wpos, options.Count - wpos);
                }
            }
            if (options.Count == 0) options.Add((3, null, false, wait));   // güvence: seçeneksiz kalınmaz (pas verecek arkadaş yoksa bekler)
            double bestU = wait; foreach (var o in options) if (o.u > bestU) bestU = o.u;
            // Taban: 0,02'nin altındaki pas / ara pas / orta seçeneği kuraya girmez — bütün faydalar küçükken (ceza sahası kenarında baskıda: şut 0,05, bekleme 0,10) 0,01'lik saçma pas sıcaklık 0,12'yle %15 pay alıyordu.
            // (En iyinin %20'si gibi göreli taban denendi: hücumu keskinleştirdi — şut 23,5 → 30,5, gol 2,8 → 3,8 / maç — vazgeçildi; mutlak 0,02 tabanı yalnız saçmayı eler.)
            bool anyKeep = false; if (options.Count > 1) foreach (var o in options) if (!((o.kind == 0 || o.kind == 4 || o.kind == 5) && o.u < 0.02)) { anyKeep = true; break; }
            if (anyKeep) options.RemoveAll(o => (o.kind == 0 || o.kind == 4 || o.kind == 5) && o.u < 0.02);   // en az bir seçenek kalır (duran top vurucusunda yalnız paslar var)
            // tempo: yüksek tempoda seçim aceleci (kura sıcaklığı ×1,4'e kadar — en iyi seçenek yerine eldekine oynar), düşükte seçici (×0,6'ya kadar)
            // Karar kalitesi seçeneklerin taktik puanlarını değiştirmez. Puanlar yakınsa iki tercih de
            // mümkündür. Baskı yaklaşırken belirgin biçimde kötü seçeneği elemek daha zorlaşır.
            double judgement = Clamp((h.A.Fm(Attr.Decisions) - 12) / 10.0, -1, 1);
            // Soğukkanlılık yalnızca baskıdan gelen aceleyi etkiler. Boş alanda karar becerisi belirleyici.
            double hurry = h.MustPass || h.Gk ? (pressured ? 0.08 : pressSoon ? 0.04 : 0)
                : 0.12 * ClosingPressure(h) * (1 - 0.80 * ComposureEdge(h));
            double spread = 0.98 - 0.28 * judgement + hurry * (1 - judgement);
            double tmp = 0.12 * (1 + 0.4 * (D.Tempo - 0.5) * 2) * spread, sum = 0;
            if (_wBuf.Length < options.Count) _wBuf = new double[options.Count * 2]; var w = _wBuf;
            for (int i = 0; i < options.Count; i++) { w[i] = DMath.Exp((options[i].u - bestU) / tmp); sum += w[i]; }
            double r = Rnd() * sum; int pick = options.Count - 1;
            for (int i = 0; i < options.Count; i++) { r -= w[i]; if (r <= 0) { pick = i; break; } }
            var o2 = options[pick];
            if (Diag && h.WideAtt && hx > 68)
            {   // ölçüm: kanat hücumcusunun son üçlükteki kararları — bölge (0 kenar |y−34| > 20 · 1 yarı alan 12–20 · 2 orta < 12) × tür (0 pas 1 taşıma 2 şut 3 bekleme 4 orta 5 ara pas), şut seçeneği var mıydı, baskı
                int zone = Math.Abs(hy - 34) > 20 ? 0 : Math.Abs(hy - 34) > 12 ? 1 : 2; int kind = Math.Min(5, Math.Max(0, o2.kind));
                System.Threading.Interlocked.Increment(ref DbgWing[zone * 6 + kind]);
                System.Threading.Interlocked.Increment(ref DbgWing[32 + (h.Row >= 2 ? 3 : 0) + zone]); if (kind == 2) System.Threading.Interlocked.Increment(ref DbgWing[38 + (h.Row >= 2 ? 3 : 0) + zone]); if (h.Row >= 2) DbgWing[44] += (long)hx; else DbgWing[45] += (long)hx;
                if (options.Any(o => o.kind == 2)) System.Threading.Interlocked.Increment(ref DbgWing[18 + zone]);
                if (pressured) System.Threading.Interlocked.Increment(ref DbgWing[21 + zone]);
                if (hx > 88.5 && Math.Abs(hy - 34) < 20.16) System.Threading.Interlocked.Increment(ref DbgWing[24]);
                if (zone == 1 && hx >= 76 && (pressOpp == null || Dist(pressOpp, h) >= 1.8)) { System.Threading.Interlocked.Increment(ref DbgWing[27]); double dg0 = Dist(hx, hy, L, 34); if (dg0 >= 14 && dg0 <= 28) System.Threading.Interlocked.Increment(ref DbgWing[28]); if (dg0 >= 14 && dg0 <= 28 && (h.CarryM > 3 || _tm - h.ReceivedAt < 2.5)) { System.Threading.Interlocked.Increment(ref DbgWing[25]); if (o2.kind == 2) System.Threading.Interlocked.Increment(ref DbgWing[26]); var so = options.FirstOrDefault(o => o.kind == 2); DbgWing[29] += (long)(100 * so.u); DbgWing[30] += (long)(100 * bestU); } }
            }
            if (OnDecide != null) { foreach (var o in options) if (o.kind != 0) dbg.Add((o.kind, o.u, o.who != null ? Gx(h.Team, o.who.X) : hx, 0, 0)); OnDecide(h.Team, hx, hy, dbg, o2.kind); }
            if (KeepFrames)
            {   // maç kaydı: seçilen ve en iyi beş seçenek (tür, hedef, fayda)
                var sb = new System.Text.StringBuilder();
                foreach (var o in options.OrderByDescending(o => o.u).Take(5)) { if (sb.Length > 0) sb.Append(", "); sb.Append(DecisionLabel(o.kind)); if (o.who != null) sb.Append("→").Append(Surname(o.who.P.Name)); if (o.lofted && (o.kind == 0 || o.kind == 5)) sb.Append("(air)"); sb.Append(' ').Append(o.u.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); }
                Decisions.Add(new SimDecision { T = _tm, Player = h.P.Id, Kind = o2.kind, Target = o2.who?.P.Id ?? -1, U = o2.u, Options = sb.ToString() });
            }
            if (Diag) { if (o2.kind == 0 || o2.kind == 2 || o2.kind == 4 || o2.kind == 5) DiagRelease(h); if (hx > 52.5 && !h.MustPass) { DbgTempo[h.Team, 7]++; if (o2.kind == 3) DbgTempo[h.Team, 6]++; } }
            bool restartPass = h.MustPass;
            switch (o2.kind)
            {
                case 0: h.MustPass = false; Pass(h, o2.who, o2.lofted, restartPass); break;
                case 1:
                {
                    if (Diag) DbgDrib[h.Team, 0]++;
                    if (o2.lofted)
                    {   // bire bir koşusu (kaleci uzakta): kale ortasına doğru 5 m kararlı sürüş, 0,5 sn sonra yeni karar (kaleci vuruş mesafesine girince şut ya da çalım)
                        double dlg = Math.Max(0.1, Dist(hx, hy, L, 34));
                        h.TX = Gx(h.Team, Math.Min(hx + (L - hx) / dlg * 5.0, L - 3)); h.TY = Gy(h.Team, hy + (34 - hy) / dlg * 5.0);
                        h.NextDecision = _tm + 0.5; h.Carrying = true; h.Committed = true;
                        break;
                    }
                    h.TX = Gx(h.Team, carry.x); h.TY = Gy(h.Team, carry.y);
                    if (bk > 0 && carry.space > 0.5 && !inBoxH) { var sD = BreakStride(hx, hy, carry.x, carry.y); h.TX = Gx(h.Team, sD.x); h.TY = Gy(h.Team, sD.y); }   // KONTRA — uzun adım: önü açık sürücü ara noktada frenlemez
                    h.NextDecision = _tm + (inBoxH ? 0.6 : (h.CarryM > 8 ? 1.2 : 2.0) * Math.Max(0.35, 1 + _c.MatchTempoDecide * (0.5 - D.Tempo))); h.Carrying = true; h.Committed = carry.space > 0.55 && !inBoxH && h.CarryM < 10;   // ceza sahasında sürüş kısa: 0,6 sn sonra yeni karar; 8 m'den uzun sürüşte karar sıklaşır (1,2 sn), 10 m'den sonra kararlı sürüş yok (pres yaklaşınca yeniden bakar)
                    break;
                }
                case 2: { PS asst = null; if (_tm - h.ReceivedAt < 4.0 && h.ReceivedFrom >= 0) foreach (var q in _all) if (q.P.Id == h.ReceivedFrom) { asst = q; break; } Shoot(h, ChanceType.BoxShot, asst); break; }   // açık oyun asisti: 4 sn içinde pası veren
                case 4: h.MustPass = false; Cross(h, false, restartPass); break;
                case 5: h.MustPass = false; ThroughBall(h, o2.who, o2.lofted, restartPass); break;
                default:   // bekleme: dikilmez, topla güvenli yöne (yana / geriye de olur) 4 m sürüklenir, 0,7 sn sonra yeni karar
                {
                    var drift = SafeDrift(h, opp, 3.0);
                    h.TX = Gx(h.Team, drift.x); h.TY = Gy(h.Team, drift.y); h.NextDecision = _tm + 0.7; h.Carrying = false;
                    break;
                }
            }
        }

        private static string DecisionLabel(int kind) => kind switch { 0 => "pass", 1 => "carry", 2 => "shot", 3 => "wait", 4 => "cross", 5 => "through", _ => "?" };

        /// <summary>Ortadan gelen topu alan oyuncu kale yakınsa kafa/şut vurur.</summary>
        // İniş noktasında Z sıfırdır. Oyuncunun uçuş çizgisine en yakın
        // olduğu anda, alçalan topun ayakla karşılanabildiği aralığı bul.
        private bool VolleyWindow(PS r)
        {
            if (!_b.IsCross || !_b.Lofted || _b.Throw || _b.Chip || _b.Chance == ChanceType.Corner ||
                r.Gk || r == _b.Passer || Gx(r.Team, r.X) < 88.5 || Math.Abs(r.Y - 34) > 14) return false;
            double dx = _b.FX1 - _b.FX0, dy = _b.FY1 - _b.FY0;
            double fraction = ((r.X - _b.FX0) * dx + (r.Y - _b.FY0) * dy) / Math.Max(1, dx * dx + dy * dy);
            if (fraction < 0.75 || fraction >= 1 ||
                Dist(r.X, r.Y, _b.FX0 + dx * fraction, _b.FY0 + dy * fraction) > 0.95) return false;
            double z = ApexZ() * DMath.Sin(Math.PI * fraction);
            return z >= 0.20 && z <= 1.25;
        }

        private double VolleyChoice(PS r)
        {
            double look = Xg(r, ChanceType.BoxShot, out _);
            double readiness = 0.55 + 0.018 * (r.A.Fm(Attr.Technique) - 12)
                + 0.008 * (r.A.Fm(Attr.Balance) - 12);
            return Clamp(readiness, 0.1, 0.80) * Clamp(look / Math.Max(0.08, _c.MatchShotXgMin), 0, 1);
        }

        private bool HeaderChance(PS r)
        {
            double rx = Gx(r.Team, r.X);
            if (!_b.Lofted) return false;   // yerden orta: kafa yok — alıcı topu alır, gelişine vuruş kuralı (§11) karar verir
            if (rx < 84 || Rnd() < (_b.Chance == ChanceType.Corner ? 0.25 : 0.40)) return false;   // %40 (kornerde %25): kafayla indirir, oyun sürer
            double thr = 0.6 * _c.MatchShotXgMin;
            double hxg = Xg(r, _b.Chance == ChanceType.Corner ? ChanceType.Corner : ChanceType.Header, out _);
            if (hxg < thr && Rnd() > Clamp(hxg / thr, 0.25, 1)) return false;
            if (_b.Assist != null) { _b.Assist.Rec.ChancesCreated++; _b.Assist.Rec.Points += 0.08; }
            if (Diag && _b.FootTag >= 3 && _b.FootTagBy == _b.Passer && _b.FootTagAt == _b.FT0) { int o = _b.FootTag == 3 ? 6 : 10; DbgFoot[o]++; DbgFoot[o + 1] += (long)(1000 * Xg(r, ChanceType.Header, out _)); }
            var assist = _b.Assist; var type = _b.Chance == ChanceType.Corner ? ChanceType.Corner : ChanceType.Header;
            _b.State = BallState.Held; _b.Holder = r; _b.LastTeam = r.Team;
            Shoot(r, type, assist);
            return true;
        }
    }
}
