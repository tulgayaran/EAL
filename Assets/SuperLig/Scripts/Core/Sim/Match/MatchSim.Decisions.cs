using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        /// <summary>YÜKSEK HAT PAYI (0–1): rakibin ofsayt hattı (hücum eden takımın bakışı, kendi kalesinden m) MatchHighLineAt'in gerisindeyse 0, MatchHighLineSpan m daha yüksekteyse 1 — hattın arkasındaki alan büyüdükçe
        /// ara pas / aşırtma daha uzaktan, daha derindeki koşucuya, daha uzun koşu payıyla ve daha istekli oynanır (Decide, ThroughBall). MatchHighLineSpan 0: kapalı.</summary>
        private double HighLine(double oppLine) => _c.MatchHighLineSpan <= 0 ? 0 : Clamp((_c.MatchHighLineAt - oppLine) / _c.MatchHighLineSpan, 0, 1);

        private readonly List<(int kind, PS who, bool lofted, double u, double chance, double open, double recv)> _opts = new List<(int kind, PS who, bool lofted, double u, double chance, double open, double recv)>(24);   // Decide: seçenekler (karar başına yeniden kullanılır)
        private double[] _wBuf = new double[32]; private readonly List<PS> _gkCand = new List<PS>(11); private readonly List<double> _gkKey = new List<double>(11);   // topa sahip değilken destek rolleri: boş (salt okunur, paylaşılır)

        // Yakındaki arkadaş gerçekten uzaklaşırken boşalttığı alana yönel.
        // İkinci bir oyuncu aynı yere geliyorsa alan boş sayılmaz.
        // Pasör henüz dönemiyorsa kısa koşuyu erken tüketme. Markajcı
        // aynı noktaya daha önce varacaksa ayrılmak için başka yön ara.
        private double SeparationWindow(PS h, PS p, PS marker, double x, double y)
        {
            double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
            double eta = ReachTime(p, x, y, 0.8);
            if (FeedDelay(h, x, y) > Math.Min(1.65, eta + 0.50 - 0.45 * read)) return 0;
            double margin = ReachTime(marker, x, y, 0.8) - eta;
            return Clamp(0.55 + margin * (0.60 + 0.40 * read), 0, 1);
        }

        // Koşucunun görebileceği konum ve hızlar. Savunmacı adama uyup
        // koridordan gerçekten uzaklaşıyor mu, yoksa alanı tutuyor mu?
        private bool DrawsMarker(PS mover, TS opp, double x, double y)
        {
            foreach (var d in opp.Pitch)
            {
                if (d.Gk || _tm < d.BeatenUntil || Dist(mover, d) > 3.5) continue;
                double gap = Dist(d.X, d.Y, x, y);
                if (gap > 6 || mover.VX * d.VX + mover.VY * d.VY < 4) continue;
                if (Dist(d.X + 0.8 * d.VX, d.Y + 0.8 * d.VY, x, y) > gap + 1.5) return true;
            }
            return false;
        }

        private double VacatedSpace(PS h, PS p, double x, double y)
        {
            double space = 0;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q == p || q.Gk) continue;
                double dx = q.X - x, dy = q.Y - y, d2 = dx * dx + dy * dy;
                if (d2 > 100) continue;
                double next = Dist(q.X + q.VX * 0.85, q.Y + q.VY * 0.85, x, y);
                if (next < 4.5) return 0;
                double now = Math.Sqrt(d2);
                if (now >= 8 || dx * q.VX + dy * q.VY <= 0) continue;
                space = Math.Max(space, Clamp((next - now - 1) / 3, 0, 1) * Clamp((8 - now) / 4, 0, 1));
            }
            if (space <= 0) return 0;
            // Takım arkadaşı uzaklaşsa bile savunmacı yerinde kalmış olabilir.
            double room = PredictedRoom(_t[1 - h.Team], x, y, 0.85);
            return space * Clamp((room - 1.5) / 3, 0, 1)
                * (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.OffTheBall)) / 40.0;
        }

        // İki ayrı çıkış açısı ve destekler arası oynanabilir üçüncü pas.
        // Aynı doğruya veya yalnızca top sahibine açık iki hedef üçgen sayılmaz.

        /// <summary>Sürücünün önü açık mı: koşu yönünde (ux, uy) `ahead` m içinde, yanal `side` m içinde rakip saha oyuncusu yok.</summary>
        private bool FreeAhead(PS p, double ux, double uy, double ahead, double side)
        {
            foreach (var o in _t[1 - p.Team].Pitch) { if (o.Gk) continue; double ox = o.X - p.X, oy = o.Y - p.Y, al = ox * ux + oy * uy; if (al > -1.0 && al < ahead && Math.Abs(-ox * uy + oy * ux) < side) return false; }
            return true;
        }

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

        // Yalnızca görülen, oynanabilir bir servis belirgin biçimde daha iyi ise
        // hazırlanmış şutun önceliğini azalt. Kapalı pas yolu alternatif sayılmaz.
        private static double BetterFinish(PS h, double own, double service)
        {
            double gain = Clamp((service - own - 0.025) / 0.15, 0, 1);
            double reading = (h.A.Fm(Attr.Decisions) + h.A.Fm(Attr.Teamwork)) / 40.0;
            return gain * (0.25 + 0.65 * reading);
        }

        // Yakın savunmacı kalenin hangi bölümünü kapatıyor? Kaleciyi şut
        // kalitesi zaten değerlendiriyor. Yalnız top ile kale arasındaki oyuncular.
        /// <summary>ÖNÜ KAPALI MI (MatchShotShut): oyuncudan kale ortasına giden doğrultuda [0] m içinde, yanal olarak [1] + [2] × uzaklık m içinde duran rakip saha oyuncusu var mı (kaleye bakan dar koni).</summary>
        private bool FrontShut(PS h, TS opp)
        {
            var c = _c.MatchShotShut;
            double dx = (h.Team == 0 ? L : 0) - h.X, dy = 34 - h.Y, length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.1) return false;
            foreach (var p in opp.Pitch)
            {
                if (p.Gk || !p.OnPitch) continue;
                double x = p.X - h.X, y = p.Y - h.Y, along = (dx * x + dy * y) / length;
                if (along < 0.3 || along > c[0] || along >= length) continue;
                if (Math.Abs(dx * y - dy * x) / length <= c[1] + c[2] * along) return true;
            }
            return false;
        }

        private static double ShotScreen(PS h, TS opp)
        {
            double dx = (h.Team == 0 ? L : 0) - h.X;
            int closed = 0;
            for (int lane = -1; lane <= 1; lane++)
            {
                double dy = 34 + 2.9 * lane - h.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 0.1) continue;
                foreach (var p in opp.Pitch)
                {
                    if (p.Gk) continue;
                    double x = p.X - h.X, y = p.Y - h.Y;
                    double along = (dx * x + dy * y) / length;
                    if (along < 0.3 || along > 8 || along >= length) continue;
                    double across = Math.Abs(dx * y - dy * x) / length;
                    if (across > 0.55 + 0.045 * along) continue;
                    closed++;
                    break;
                }
            }
            return closed / 3.0;
        }

        // Kaleci topun önüne çıkmışsa, görüş ve pas süzgecini geçen yerden
        // seçeneklere bak. Vuruşu kolaylaştıran pasla kaleden uzaklaşmayı ayır.
        private double SquarePass(PS h, TS opp, double hx, double own, double shot)
        {
            if (KeeperScreen(h, opp.Gk, out _) <= 0) return 0;
            double best = 0;
            for (int i = 0; i < _opts.Count; i++)
            {
                var pass = _opts[i];
                if (pass.kind != 0 || pass.lofted || pass.who == null || pass.who.Gk) continue;
                var m = pass.who;
                double length = Dist(h, m);
                if (length > _c.MatchGoalMouthPassDist) continue;
                double x = m.X, y = m.Y;
                if (!h.MustPass && (HasPassRun(m) || m.BoxOn && m.VX * m.VX + m.VY * m.VY > 0.25))
                {
                    var aim = ShortAim(h, m, opp, length);
                    x = aim.x; y = aim.y;
                }
                double mx = Gx(h.Team, x), my = Gy(h.Team, y);
                if (mx > hx || mx < 88.5 || Math.Abs(my - 34) > 12) continue;
                if (NearestOutfield(opp.Index, x, y, 2.5) != null) continue;
                KeeperScreenAt(m, opp.Gk, mx, my, out bool covered);
                if (covered) continue;
                double distance = Dist(mx, my, L, 34);
                double target = XgAt(m, x, y, ChanceType.BoxShot, out _, out _);
                // Top yatay giderken kaleci yeni vuruş hattına dönebilir.
                double passTime = length / GroundSpeed(h, length);
                double space = GoalOpening(m, opp.Gk, mx, my, distance, out _, passTime);
                target += space * Math.Max(0, FinishMidpoint(_c.MatchKeeperCaughtFinish, target) - target);
                // Pasın ulaşma olasılığı koridoru zaten içerir. Alıcının çevresinde
                // topu kontrol edip vuracak kadar yer de kalmalı.
                double service = target * pass.chance * pass.recv;
                double gain = BetterFinish(h, own, service);
                if (gain <= 0) continue;
                pass.u += gain * Math.Max(0, shot - pass.u);
                _opts[i] = pass;
                best = Math.Max(best, gain);
            }
            return best;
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

        // Bekleyen kalabalık savunmaya karşı topu yeniden dolaştırma imkânı.
        // Açık oyunda, sabırlı ve yerleşmiş hücumlarla sınırlı.
        private bool CanRecycle(PS h, double hx) =>
            hx >= 66 && !h.Gk && !h.MustPass && _restart == Restart.None &&
            h.Own.D.Patience > 0 && !CounterActive(h.Team) && Packed(h.Team) >= 5;

        private double SwitchValue(PS h, PS m, TS opp, double flight)
        {
            // Uzun top yoldayken uzağa açılan kanadı savunmacı kapatabiliyor mu?
            double room = PredictedRoom(opp, m.X + m.VX * 0.6 * flight, m.Y + m.VY * 0.6 * flight, flight);
            double space = Clamp((room - 3) / 5, 0, 1);
            double pressure = ClosingPressure(h);
            double vision = (h.A.Fm(Attr.Vision) + h.A.Fm(Attr.Decisions)) / 40.0;
            double relief = pressure * space * (0.55 + 0.45 * vision);
            double repeat = Clamp(1 - (_tm - h.Own.LastSwitchAt) / 8, 0, 1) * (1 - pressure);
            // Savunma yeniden top tarafına kaymışsa son yön değişikliğinin
            // üzerinden geçen süre tek başına ters kanadı değersizleştirmez.
            if (space > 0 && (h.Y - 34) * (m.Y - 34) < 0)
            {
                int tilt = 0;
                foreach (var q in opp.Pitch)
                {
                    if (q.Gk || Math.Abs(q.Y - 34) < 4 || Math.Abs(q.X - m.X) > 27) continue;
                    tilt += (q.Y - 34) * (h.Y - 34) > 0 ? 1 : -1;
                }
                double shift = Clamp((tilt - 1) / 4.0, 0, 1) * space;
                relief += shift * vision;
                repeat *= 1 - shift;
            }
            return (0.28 + 0.32 * space + 0.62 * relief) * (1 - 0.48 * repeat);
        }

        // Scale the willingness to try a feasible action, never the result of the action.
        private double RoleChoice(PS p, int kind, PS target, bool lofted, PS defender)
        {
            double preference = 0;
            if (target != null)
            {
                // ROL GÜÇLENDİRME (karar, MatchRoleBoost): Advanced Playmaker yerden pasın adresidir ([2]), Advanced Forward ara pasın ([9]), Complete Forward havadan pasın ([10]).
                var rbt = _c.MatchRoleBoost;
                if (target.Role == PlayerRole.TargetForward && lofted) preference += 0.27;
                if (target.Role == PlayerRole.CompleteForward && lofted) preference += rbt[10];
                if (kind == 0 && !lofted && (target.Role == PlayerRole.DeepLyingPlaymaker || target.Role == PlayerRole.FalseNine)) preference += 0.13;
                if (kind == 0 && !lofted && target.Role == PlayerRole.AdvancedPlaymaker) preference += rbt[2];
                if (kind == 5 && target.Role == PlayerRole.ShadowStriker) preference += 0.16;
                if (kind == 5 && target.Role == PlayerRole.AdvancedForward) preference += rbt[9];
                if ((kind == 0 || kind == 5) && (p.Role == PlayerRole.FalseNine && target.Role == PlayerRole.ShadowStriker ||
                    p.Role == PlayerRole.TargetForward && target.Role == PlayerRole.Poacher))
                {
                    double gain = Gx(p.Team, target.X) - Gx(p.Team, p.X);
                    if (gain > 1 && gain < 17 && Dist(p, target) < 22 && !lofted)
                        preference += 0.17 * RoleWeight(p) * p.A.Fm(Attr.Decisions) / 20.0;
                }
                preference *= RoleWeight(target);
            }
            // Bir rol seçilmemiş olsa da oyuncu skor ve saati okur. Net gol
            // fırsatını, zorunlu pası ve açıkça sınırlanmış tercihleri bastırma.
            if (!p.Gk && !p.MustPass && (kind == 1 || kind == 2 || kind == 5))
            {
                double intent = ScoreIntent(p.Own);
                if (intent != 0)
                {
                    double x = Gx(p.Team, p.X);
                    var d = p.Own.D;
                    bool allowed = kind == 1 ? d.Dribble >= 0.5 :
                        kind == 5 ? d.Reception >= 0.5 : d.LongShot >= 0.5 && d.Patience <= 0.5 && x < L - 18;
                    if (allowed)
                    {
                        double read = (p.A.Fm(Attr.Decisions) + p.A.Fm(Attr.Teamwork)) / 40.0;
                        preference += intent * Clamp((x - 20) / 24, 0, 1) * (0.4 + 0.6 * read);
                    }
                }
            }
            if (p.Job == 0) return 1 + preference;
            bool creator = p.Role == PlayerRole.DeepLyingPlaymaker || p.Role == PlayerRole.AdvancedPlaymaker ||
                p.Role == PlayerRole.WidePlaymaker || p.Role == PlayerRole.FalseNine || p.Role == PlayerRole.BallPlayingDefender;
            bool wing = p.Role == PlayerRole.Winger || p.Role == PlayerRole.WingBack;
            // ROL GÜÇLENDİRME (karar, MatchRoleBoost): Ball Playing Defender hat geçen ileri pası ([1]; pay alıcının ne kadar ileride olduğuyla büyür: 8 m'de oyun kurucu payı 0,12, 20 m ve ötesinde [1]) ve baskısızken topu taşımayı
            // ([0]; 4,5 m içinde rakip yok, top 65 m'den geride) daha çok seçer; Advanced Playmaker ara pası ([3]; çarpanının tavanı [14]), Attacking Midfielder şutu ([4]) daha çok dener.
            var rb = _c.MatchRoleBoost;
            double pick = 0;
            if (kind == 0) pick = creator || p.Role == PlayerRole.TargetForward ? 0.12 : 0;
            if (kind == 0 && p.Role == PlayerRole.BallPlayingDefender && target != null)
            {
                double gain = Gx(p.Team, target.X) - Gx(p.Team, p.X);
                if (gain >= 8) pick = 0.12 + (rb[1] - 0.12) * Clamp((gain - 8) / 12, 0, 1);
            }
            if (kind == 5 && creator) pick = p.Role == PlayerRole.AdvancedPlaymaker ? rb[3] : 0.26;
            if (kind == 4 && wing) pick = 0.24;
            if (kind == 2) pick = creator ? -0.14 :
                p.Role == PlayerRole.Poacher || p.Role == PlayerRole.ShadowStriker || p.Role == PlayerRole.InsideForward ? 0.16 :
                p.Role == PlayerRole.AttackingMidfielder ? rb[4] : 0;
            if (kind == 1)
            {
                pick = wing || p.Role == PlayerRole.InvertedWinger || p.Role == PlayerRole.InsideForward ||
                    p.Role == PlayerRole.Mezzala || p.Role == PlayerRole.CompleteForward ? 0.22 :
                    creator || p.Role == PlayerRole.Anchor || p.Role == PlayerRole.TargetForward ? -0.16 : 0;
                if (p.Role == PlayerRole.BallPlayingDefender && defender == null && Gx(p.Team, p.X) < 65) pick = rb[0];
                if (defender != null)
                {
                    // A defender already facing the ball is harder to take on than one turning back.
                    double face = (defender.FaceX * (p.X - defender.X) + defender.FaceY * (p.Y - defender.Y)) / Math.Max(1, Dist(p, defender));
                    pick -= 0.16 * face * (0.5 + p.A.Fm(Attr.Decisions) / 40.0);
                }
            }
            if (kind == 1 || kind == 5 || kind == 2) pick += 0.085 * p.Intent;
            double top = kind == 5 && p.Role == PlayerRole.AdvancedPlaymaker && rb.Length > 14 ? Math.Max(1.50, rb[14]) : 1.50;
            return Clamp(1 + preference + pick * RoleWeight(p), 0.60, top);
        }

        // Bunlar tercih anındaki tahminler. Zar, sayaç ve oyuncu durumu yalnız uygulamada değişir.
        // Pas başarısı, alıcının topa zamanında ulaşıp kontrolü kazanmasıdır.
        private double ArrivalChance(PS receiver, TS opp, double x, double y, double time,
            double error, double lane, bool aerial, bool chip)
        {
            double margin = time - ReachTime(receiver, x, y, 1.0);
            double late = Clamp((-margin - 0.05) / 0.55, 0, 1);
            double radius = 2.8 + Clamp(margin, -0.5, 0.5);
            double delivery = 1 - DMath.Exp(-0.5 * radius * radius / Math.Max(0.08, error * error));
            double room = PredictedRoom(opp, x, y, time);
            double contest = Clamp((4.2 - room) / 3.2, 0, 1);
            double touch = Execution(receiver, 0.65 * receiver.A.Fm(Attr.FirstTouch)
                + 0.35 * receiver.A.Fm(Attr.Technique), contest);
            double control = 0.96 - 0.34 * contest + (touch - 12) * (0.006 + 0.018 * contest);
            if (aerial)
            {
                var rival = NearestOutfield(opp.Index, x, y, 7);
                if (rival != null)
                {
                    double duel = AerialChance(receiver, rival, x, y, time, 0.4);
                    control += contest * (duel - control);
                }
            }
            if (chip) control *= 0.78;
            double clear = aerial || chip ? 1 : 0.54 + 0.46 * lane;
            return Clamp(delivery * clear * control * (1 - 0.85 * late), 0.01, 0.99);
        }

        private double PassChance(PS h, PS m, TS opp, bool lofted, double x, double y, double lane)
        {
            double distance = Dist(h, m);
            bool hands = h.Gk && h.GkHands && !h.MustPass && !lofted && _gkKick != h && ThrowTo(h, m, distance);
            double speed = hands ? (10 + 0.14 * distance) * BallK : lofted
                ? 17 * (1 + _c.MatchTempoPass * (h.Own.D.Tempo - 0.5)) * BallK : GroundSpeed(h, distance);
            if (lofted || h.Gk || h.MustPass)
            {
                double lead = Math.Min(2.5, distance / speed) * 0.6;
                x = m.X + m.VX * lead; y = m.Y + m.VY * lead;
            }
            var pass = PassError(h, m, x, y, distance, lofted, hands, h.MustPass, h.Gk && (h.GkHands || _gkKick == h));
            double seconds = Math.Max(0.3 / BallK, Dist(h.X, h.Y, x, pass.y) / speed);
            double chance = ArrivalChance(m, opp, x, pass.y, seconds, pass.error, lane, lofted, false);
            // 48 maçlık ilk örneklemde uç değerler fazla ayrıştı. Uzun uçuşta boş alanın
            // bir kısmı kapanır, kötü hedefte ise alıcı hâlâ topa doğru hareket edebilir.
            if (lofted)
            {
                // Yüksek topun yolunu alıcı düzeltebilir. Savunmaya kalan ek süre
                // yüzünden boş görünen uzun top da kısa yer pası kadar güvenli olmaz.
                double miss = 1 - chance;
                return 0.81 * (1 - miss * miss * miss);
            }
            return chance + Math.Min(0.12, 0.44 * (0.86 - chance)) * Clamp(chance / 0.55, 0, 1);
        }

        // Alıcının ve savunmanın aynı noktaya ne zaman varabileceğini karşılaştır.
        private double PassRace(PS m, TS opp, double x, double y, double time)
        {
            double first = ReachTime(m, x, y, 1.5);
            double lead = 1;
            foreach (var rival in opp.Pitch)
            {
                if (rival.Gk && !KeeperReady(rival)) continue;
                if (Dist(rival.X, rival.Y, x, y) > 3 + 10 * time) continue;
                lead = Math.Min(lead, ReachTime(rival, x, y, 1.5) - first);
            }
            return Clamp(0.50 + 0.60 * lead, 0, 1);
        }

        // Merkezdeki stoperler derinde kalsa da geri dönmeyen bekin arkasına pas çıkabilir.
        private bool OpenFlankRun(PS h, PS m, TS opp, double hiLine)
        {
            if (!m.WideAtt || Math.Abs(m.Y - 34) < 16 || (m.Team == 0 ? m.VX : -m.VX) < 1.5 ||
                h.Gk || h.MustPass || h.Own.In.Tactic?.Get(Instruction.PassReception) < 0) return false;
            var target = ThroughAim(h, m, hiLine, false);
            if (target.run < 4) return false;
            double x = Gx(m.Team, Gx(m.Team, m.X) + target.run);
            if (LaneOpenTo(h, x, target.y, opp, 1.0, true) < 0.5) return false;
            double d = Dist(h.X, h.Y, x, target.y);
            double flight = d / (Clamp(13 + 0.12 * d, 12, 20) * BallK);
            return PredictedRoom(opp, x, target.y, flight) >= 4 && PassRace(m, opp, x, target.y, flight) > 0.60;
        }

        private double ThroughChance(PS h, PS m, TS opp, (double run, double y) point, bool chip, double lane, out double race)
        {
            double x = Gx(h.Team, Gx(h.Team, m.X) + point.run);
            double length = Dist(h.X, h.Y, x, point.y);
            double time = Math.Max(0.4, length / (chip ? 15 : Clamp(13 + 0.12 * length, 12, 20))) / BallK;
            var spread = ThroughError(h, m, point, chip, h.MustPass);
            double error = Math.Sqrt(0.5 * (spread.along * spread.along + spread.across * spread.across));
            double contact = ArrivalChance(m, opp, x, point.y, time, error, lane, false, chip);
            // Koşu yoluna atılan topta ilk dokunuşun yanında savunmacıyla yarış da var.
            // Aşırtmada rakip ancak iniş bölgesine yetişirse topu kesebilir.
            race = PassRace(m, opp, x, point.y, time);
            if (chip)
            {
                double landing = contact * (0.72 + 0.48 * race);
                // İlk sıçramaya önde gelen koşucu kısa düşen aşırtmayı da kontrol edebilir.
                return landing + 0.14 * (1 - landing) * race;
            }
            double corridor = LaneOpenTo(h, x, point.y, opp, 3.0, true);
            return contact * (0.35 + 0.22 * race + 0.20 * corridor);
        }

        // Orta türü daha seçilmedi. Yerden hat ve havada eşleşme aynı karışımla hesaba girer.
        private double CrossChance(PS h, TS opp)
        {
            double low = h.MustPass ? 0.25 : LowCrossChance(h);
            double delivery = Execution(h, h.Comp[(int)Comp.Cross], ClosingPressure(h));
            double best = 0, next = 0;
            foreach (var receiver in h.Own.Pitch)
            {
                if (receiver == h || receiver.Gk || Gx(h.Team, receiver.X) < 80 || Math.Abs(receiver.Y - 34) > 20) continue;
                var (high, ground) = CrossRoutes(h, receiver, opp);
                double route = (1 - low) * high + low * ground;
                next = Math.Max(next, Math.Min(best, route));
                best = Math.Max(best, route);
            }
            double early = Math.Max(0, _c.MatchEarlyCrossFrom - Gx(h.Team, h.X)) * _c.MatchEarlyCrossErr;
            double accuracy = Clamp((0.70 + 0.024 * (delivery - 12)) / (1 + early), 0.15, 0.97);
            // Orta bir bölgeye gider. Hedef değişebildiği için tek bir boş oyuncuya
            // verilen ağırlık, ayağa pasınkinden küçüktür.
            double routeQuality = best + 0.20 * (1 - best) * next;
            double reception = routeQuality * (0.82 - 0.34 * routeQuality);
            return Clamp(reception * accuracy * (1 - CrossBlockChance(CrossBlocker(h))), 0.01, 0.99);
        }

        // Taşımada seçilen yol, beklemede korunacak yakın alan. Yaklaşan rakibin göreli hızı önemlidir.
        /// <summary>YAKLAŞAN RAKİP (0–1): topu tutanın kale tarafındaki / hizasındaki (1 m geriye kadar), MatchApproach[0] m içindeki, geçilmemiş saha oyuncusu rakiplerden ona en çabuk varacak olanın baskısı —
        /// müdahale mesafesine (2 m) kalan süre = (uzaklık − 2) / yaklaşma hızı; süre 0'da 1, [1] sn ve üstünde 0. Yaklaşma hızı ikisinin bağıl hızıdır: duran savunmacının üstüne koşan sürücü de sayılır.</summary>
        private double ApproachPressure(PS h)
        {
            var ap = _c.MatchApproach; double peak = 0, hx = Gx(h.Team, h.X);
            foreach (var o in _t[1 - h.Team].Pitch)
            {
                if (o.Gk || _tm < o.BeatenUntil) continue;
                double x = o.X - h.X, y = o.Y - h.Y, d = Math.Sqrt(x * x + y * y);
                if (d > ap[0] || Gx(h.Team, o.X) < hx - 1.0) continue;
                double closing = -(x * (o.VX - h.VX) + y * (o.VY - h.VY)) / Math.Max(0.1, d);
                if (closing < 0.5) continue;
                peak = Math.Max(peak, Clamp(1 - Math.Max(0, d - 2.0) / closing / Math.Max(0.1, ap[1]), 0, 1));
            }
            return peak;
        }

        private double RetentionChance(PS h, TS opp, double x, double y, bool holding)
        {
            if (h.Gk && h.GkHands) return 0.99;
            double dx = Gx(h.Team, x) - h.X, dy = Gy(h.Team, y) - h.Y;
            double length = Math.Max(0.1, Math.Sqrt(dx * dx + dy * dy));
            double speed = Math.Min(holding ? 2 : 5, length / Dt);
            double danger = 0;
            foreach (var d in opp.Pitch)
            {
                if (_tm < d.BeatenUntil || d.Gk && !KeeperReady(d)) continue;
                double rx = d.X - h.X, ry = d.Y - h.Y;
                if (rx * rx + ry * ry > 100) continue;
                double vx = d.VX - speed * dx / length, vy = d.VY - speed * dy / length;
                double time = Clamp(-(rx * vx + ry * vy) / Math.Max(0.01, vx * vx + vy * vy), 0, Dt);
                double gap = Dist(rx + time * vx, ry + time * vy, 0, 0);
                double reach = Clamp((3.8 - gap) / 2.6, 0, 1);
                if (reach <= 0) continue;
                double protect = ShieldCarry(h, d, speed);
                if (holding) protect = 0.6 * protect + 0.2 * (h.A.Fm(Attr.Balance) + h.A.Fm(Attr.Strength));
                double defence = Eff(d, d.Comp[(int)(d.Gk ? Comp.GkStop : Comp.Defend)]);
                double loss = MatchRatings.Logistic(_c.MatchDuelSlope * (defence - Eff(h, protect)));
                danger = Math.Max(danger, reach * loss);
            }
            // Bir adım içinde temas her zaman müdahaleye dönüşmez. Topu saklarken
            // gövde koruması, hızlanırken ise topun açılması daha belirleyicidir.
            double risk = danger * (holding ? 0.32 : 0.34 + 0.33 * danger);
            return Clamp(0.99 - risk - 0.05 * RecoveryLoad(h), 0.01, 0.99);
        }

        private double ShotChance(PS h, TS opp, double distance, bool alone, double xg, double pressure)
        {
            double far = alone ? 0 : Clamp((distance - 12) / 12, 0, 1);
            var type = alone ? ChanceType.OneOnOne : ChanceType.BoxShot;
            double stride = StrikeMotion(h);
            double skill = ShotSkill(h, type, far, false) + Occasion(h, false)
                + stride * (0.16 * (h.A.Fm(Attr.Balance) - 12) + 0.08 * (h.A.Fm(Attr.Technique) - 12));
            double keeper = opp.Gk == null ? 3 : Eff(opp.Gk, opp.Gk.Comp[(int)Comp.GkStop]);
            double baseLogit = MatchRatings.Logit(xg * (1 - 0.32 * stride)) + _c.MatchFinishBias + far * _c.MatchLongShotBias;
            double chance = FinishChance(baseLogit, skill, keeper, pressure, false, false);
            if (opp.Gk == null || _tm < opp.Gk.FlapUntil || _tm < opp.Gk.DownUntil)
                chance += 0.55 * (1 - chance);
            return chance;
        }

        private static double DecisionReading(PS h) => 0.40 + 0.60 * Clamp((h.A.Fm(Attr.Decisions) - 1) / 19.0, 0, 1);

        // Eylemler aynı ödülü taşımaz. Örneğin bir şutun gol ihtimali ile bir pasın
        // isabet yüzdesi doğrudan yarışmaz. Kendi türündeki olağan başarıdan farkı,
        // mevcut taktik değeri sınırlı ölçüde değiştirir. Şutta konum zaten xG ile puanlandı.
        private static double DecisionWeight(PS h, int kind, bool air, double chance, double shotQuality)
        {
            double usual = kind switch
            {
                0 => air ? 0.75 : 0.88,
                1 => 0.91,
                2 => shotQuality,
                3 => 0.87,
                4 => 0.23,
                5 => air ? 0.32 : 0.45,
                _ => chance
            };
            double delta = chance - usual;
            if (kind == 2) delta = 0.38 * delta / (0.06 + usual);
            double reading = DecisionReading(h);
            // Risk alma isteği başarı tahminini değiştirmez. Sadece kayıptan kaçınmayı etkiler.
            double caution = delta < 0 ? 1.20 - 0.40 * h.Own.D.Risk : 1;
            return 1 + reading * Clamp(caution * delta, -0.40, 0.30);
        }

        private bool CanRelay(PS h, double quality, double pace)
        {
            int ti = h.Team;
            double hx = Gx(ti, h.X);
            if (hx >= 68 || h.Gk || h.MustPass) return false;
            // Yerleşik oyunda da yakın baskının arkasında görünen bir çıkış bulunabilir.
            if (ClosingPressure(h) < 0.30 && BlockRestored(ti, hx)) return false;
            double read = 0.5 * quality + (h.A.Fm(Attr.Vision) + h.A.Fm(Attr.Decisions)) / 80.0;
            if (read < 0.32 + 0.22 * pace + 0.16 * ClosingPressure(h) + 0.12 * Tire(h)) return false;
            double line = Math.Max(L / 2, Math.Max(hx, OffsideLine(ti)));
            foreach (var q in h.Own.Pitch)
            {
                double qx = Gx(ti, q.X), d = Dist(h, q);
                if (q.Gk || qx < hx + 6 || qx > line || d > 12 + 14 * read) continue;
                if ((q.X - h.X) * h.FaceX + (q.Y - h.Y) * h.FaceY < -0.15 * d) continue;
                if (LaneOpen(h, q, _t[1 - ti], false) > 0.65 &&
                    PredictedRoom(_t[1 - ti], q.X, q.Y, d / GroundSpeed(h, d)) > 3) return true;
            }
            return false;
        }

        // Taşıma sırasında rakip topa çıkınca boşalan pas açısını değerlendir.
        private static double ReleaseValue(PS h, PS m, double open, double recv, bool closing)
        {
            double gap = Clamp((open - 0.38) / 0.5, 0, 1) * Clamp((recv - 0.48) / 0.48, 0, 1);
            double draw = closing ? Clamp(h.CarryM / 5, 0, 1) * Clamp(Math.Abs(m.Y - h.Y) / 7, 0, 1) : 0;
            double read = (h.A.Fm(Attr.Vision) + h.A.Fm(Attr.Decisions)) / 40.0;
            return gap * (0.35 + 0.65 * read) * (0.55 + 0.85 * draw);
        }

        private double ClearanceRisk(PS h, double hx, double exit)
        {
            if (h.Gk || h.MustPass || h.Throwing || _restart != Restart.None || hx > 27 ||
                h.Own.In.Tactic?.Style != TacticStyle.ParkTheBus) return 0;
            var rival = NearestOutfield(1 - h.Team, h.X, h.Y, 3.8);
            if (rival == null) return 0;
            double press = Clamp((3.8 - Dist(h, rival)) / 2.6, 0, 1);
            double calm = (h.A.Fm(Attr.Composure) + h.A.Fm(Attr.Decisions)) / 40.0;
            return press * Clamp((27 - hx) / 12, 0, 1) * Clamp((0.75 - exit) / 0.45, 0, 1)
                * (1 - 0.48 * calm) * Clamp(1.35 - h.Own.D.Risk, 0.4, 1);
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
            ReassessBreak(h);
            BreakWatch(h);   // kontra sayılması (yalnız kayıt)
            var t = _t[h.Team]; var opp = _t[1 - h.Team];
            var pressOpp = Nearest(1 - h.Team, h.X, h.Y, h.Carrying && h.Committed ? 1.2 : 2.5);   // kararlı sürüşte rakip dibine gelmeden vazgeçmez
            var D = t.D;
            bool pressSoon = false; foreach (var o in opp.Pitch) if (Dist(o.X + o.VX * 0.6, o.Y + o.VY * 0.6, h.X, h.Y) < 2.5) { pressSoon = true; break; }   // presçi 0,6 sn içinde üstünde olacak: top ayakta bekletilmez, bir dokunuştan (0,5 sn) sonra hemen oynanır — pres gelmeden pas
            double oneTouch = (0.75 - 0.45 * h.A.Fm(Attr.Decisions) / 20.0) * (1.30 - 0.60 * D.Tempo);   // karar niteliği: iyi oyuncu 0,3 sn'de, zayıf 0,7 sn'de oynar; tempo: yüksekte pres gelmeden daha çabuk (×0,92), düşükte geç (×1,20) — oyalanıp yakalanır
            bool gkHands = h.GkHands || _gkKick == h || h.Throwing;
            // YAKLAŞAN RAKİP (karar, MatchApproach): rakip önden yaklaşırken (ApproachPressure ≥ [4]) top süren oyuncu kararını beklemeden yeniler (en çok [5] sn'de bir) — rakip dibine gelmeden pas seçeneğine bakar
            var ap = _c.MatchApproach; bool apOn = ap != null && ap.Length >= 6 && ap[0] > 0 && !h.Gk && !h.MustPass;
            double approach = apOn ? ApproachPressure(h) : 0;
            bool approachNow = apOn && approach >= ap[4] && h.Carrying && _tm - h.ReceivedAt >= oneTouch && _tm - h.DecideAt >= ap[5];
            if (_tm < h.NextDecision && (gkHands || !(pressOpp != null && _tm >= h.NextDecision - 0.8) && !(pressSoon && _tm - h.ReceivedAt >= oneTouch) && !approachNow)) return;
            h.DecideAt = _tm;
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
            void Add(int kind, PS target, bool air, double score, double chance, double lane = 0, double space = 0)
                => options.Add((kind, target, air, score, chance, lane, space));

            void Outlet(PS target, bool air, double score)
            {
                double lane = LaneOpen(h, target, opp, air);
                Add(0, target, air, score, PassChance(h, target, opp, air, target.X, target.Y, lane), lane);
            }
            bool sixYardZone = hx >= L - _c.MatchGoalMouthDepth && Math.Abs(hy - 34) < _c.MatchGoalMouthHalfWidth;   // kale ağzı (kale çizgisine MatchGoalMouthDepth m, orta çizgiden ± MatchGoalMouthHalfWidth m): kalabalıkta da vurur (taban fayda), şut yoksa pas
            bool boxFront = hx >= L - _c.MatchBoxFrontDepth && Math.Abs(hy - 34) < _c.MatchGoalMouthHalfWidth;
            bool actNow = false, shotOpt = false, zonePass = false; double runU = 0;
            bool inBoxH = hx > 88.5 && Math.Abs(hy - 34) < 20.16;      // ceza sahası içi: sürüş nadir ve kısa
            bool counter = CounterActive(h.Team);
            bool rapid = counter && CounterPlan(h.Team) && !h.Gk && !h.MustPass && hx < 70;
            double release = 0;   // geçiş: top yeni kazanıldı (kontra talimatı: pencere 2 / 4 / 6 sn; rakibin bloğu kurulmadıysa 12 sn'ye kadar sürer — CounterActive), ileri seçeneklere prim (düşük presli takımlar kontrayı daha çok sever)
            double cf = counter ? 1.0 + (0.15 + 0.3 * (1 - D.Press)) * (0.5 + 1.0 * D.Counter) : 1.0;   // ileri pas primi: Counter Attack (P 0,3, C 0,85) ×1,49, Control Possession (0,55 / 0,35) ×1,24, Gegenpress ×1,23
            double lcK = _c.MatchLongCarry != null && _c.MatchLongCarry.Length >= 8 && _c.MatchLongCarry[6] > 0 ? LongCarry(h) : 0;   // UZUN SÜRÜŞ (karar): yol uzadıkça kontranın sürüş primi ve geri pas cezası söner — top arkadaşa oynanır
            double bk = BreakOn(h.Team) ? BreakAdv(h) : 0;   // KONTRA — BİTİRME: sayı durumu elverişliyken (0,5 / 1) bekleme ve geri pas kısılır, ileri pas / ara pas / sürüş öne alınır (GameConfig.MatchBreak*)
            double cb = counter ? Math.Max(0.5, 1 - 0.5 * (D.Counter - 0.5) * 2) : 1.0;   // geçişte geri pas cezası: Counter Attack ×0,65, Park the Bus ×0,85, Control Possession ×1 — kontra geriye dönmez
            double oppLineH = OffsideLine(h.Team);
            double hiLine = HighLine(oppLineH); bool hlOn = _c.MatchHighLineSpan > 0;   // yüksek hat payı (ara pas / aşırtma)
            double oppLineSeen = oppLineH + Gauss() * (1.3 - 0.6 * h.A.Fm(Attr.Vision) / 20.0);   // pasçının gördüğü hat: ±0,7–1,3 m hata (Vision) — hattın ötesindeki koşucuya da pas çıkabilir (ofsayt); eskiden kusursuz görüyordu
            double thruLine = hlOn ? Math.Max(oppLineH, L / 2) : oppLineH, thruSeen = hlOn ? Math.Max(oppLineSeen, L / 2) : oppLineSeen;   // ara pasın çizgisi: hat orta çizginin gerisindeyse orta çizgi
            double xgH = hx > 66 && !h.Gk ? Xg(h, ChanceType.BoxShot, out _) : 0;   // topu tutanın şut xG'si: daha iyi yerdeki arkadaşa pas kıyası
            double screen = hx > 66 && !h.Gk ? ShotScreen(h, opp) : 0;
            // Kale önü geniş bir dikdörtgen. Savunmacı önünü kapattığında veya
            // açı çok daraldığında gerçek altıpas bitirişi gibi anında vurmaya zorlama.
            // Baskı altında ters yöne bakarak alınan top. Aynı anda 180 derece
            // dönüp şut çekmek yerine pas, top saklama ve dönüş seçenekleri kalır.
            bool turn = hx > 66 && pressured && BackToGoal(h) > 0.55 && Dist(hx, hy, L, 34) > 5.5;
            bool workAngle = boxFront && Dist(hx, hy, L, 34) > 5.5 &&
                (turn || screen >= 0.5 || xgH < 0.14 && (pressured || Math.Abs(hy - 34) > 6));
            double shotQuality = 0, insideOption = 0;
            double workBox = 1 - D.Shoot;   // şut talimatı: "work into box" 0,9 … "shoot on sight" 0,1
            bool recycle = CanRecycle(h, hx);
            // YARIM POZİSYONDA PAS (MatchShotPass): bırakma pasının "zayıf şut yeri" eşiği kuralın eşiğine çıkar (forvet net pozisyonda değilse geride boş duran arkadaşına bırakır).
            double layWeak = Math.Max(0.12, _c.MatchShotPass[0] * _c.MatchShotPass[2 + Math.Min(4, Math.Max(0, h.Row))]);
            // ÇEVREDEKİ BOŞ ARKADAŞA PAS — karar (MatchShotPass[7]–[10]; kolektif oyun: forvet yarım pozisyonda tek başına bitirmeye gitmez): net pozisyonu olmayan oyuncu (kuralın açık olduğu hatta,
            // xG < eşik) ceza sahasındayken yanında boş duran arkadaşına topu verir: alıcı 72 m'den ileride, [7] m içinde, kaleye ondan 3 m'den fazla yakın değil, en çok [10] m geride
            // (kanat oyuncusu [11] m: yanda kimse yoksa top kanada çıkar) ve [8] m içinde rakibi yok. Bu pas kale önünden dışarı / geri pas yasaklarından muaftır, ilerleme payı en az [9] sayılır
            // (pas yolu kesme pası kuralıyla ölçülür). [7] = 0: kapalı.
            var spA = _c.MatchShotPass;
            double aroundWeak = spA.Length > 11 && spA[7] > 0 ? spA[0] * spA[2 + Math.Min(4, Math.Max(0, h.Row))] : 0;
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
                bool layOff = !cutBack && inBoxH && (workAngle || pressured || xgH < layWeak) && !lofted && mx >= 78 && mx < hx && d <= 14 && Math.Abs(Gy(h.Team, m.Y) - 34) < 16 && (rp == null || Dist(rp, m) > 3.0);   // bırakma: baskı altında ya da zayıf şut yerinde (xG < 0,12), 3 m'de markajcısı olmayan arkadaşa — eskiden yalnız 6 m'de kimse yoksa (kalabalık ceza sahasında hiç çıkmıyordu, forvet her topa vuruyordu)
                bool around = !cutBack && !layOff && aroundWeak > 0 && inBoxH && xgH < aroundWeak && !lofted && !m.Gk && mx >= 72 && mx < hx + 3 && mx >= hx - (m.WideAtt ? spA[11] : spA[10]) && d <= spA[7]
                    && (rp == null || Dist(rp, m) > spA[8]);
                if (cutBack || layOff || around)
                {
                    pf = Math.Max(pf, cutBack ? 0.95 + 0.04 * Math.Max(0, 0.5 - D.CrossFreq) * 2 : layOff ? 0.90 : spA[9]);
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
                    if (recycle && switchPlay && (m.Y - 34) * (h.Y - 34) < 0)
                        u *= 1 + D.Patience * DecisionReading(h) * Clamp((PredictedRoom(opp, m.X, m.Y, flight) - 4) / 5, 0, 1);
                    if (u < 0.06) continue;
                }
                if (m.Gk) u *= pressured && hx < 30 ? 0.85 : 0.5;   // kaleciye geri pas: baskı altında kendi üçlüğünde doğal çıkış
                if (counter && prog > 0.2) u *= cf; else if (counter && prog < -0.15 && hx < 70) u *= cb;   // geçişte ileri prim / geri ceza (kendi 70 m'sinde)
                if (bk > 0) { if (prog > 0.1) u *= 1 + _c.MatchBreakForward * bk; else if (prog < -0.15 && !cutBack && !layOff) u *= 1 - (1 - _c.MatchBreakBack) * bk * (1 - lcK); }   // kontra bitirme: ileri pas primi, geri pas cezası (kesme / bırakma hariç)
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
                // Ofsayt pas anına, vuruş fırsatı koşucunun topla buluşacağı noktaya göre.
                bool arriving = movingPass && (m.BoxOn || HasPassRun(m));
                double meetX = arriving ? aim.x : m.X, meetY = arriving ? aim.y : m.Y;
                bool meetInside = Gx(h.Team, meetX) >= 88.5 && Math.Abs(meetY - 34) <= 20.16;
                if (xgH > 0 && mx > 78 && !lofted && d <= 22 && !m.Gk)
                {
                    double xgM = XgAt(m, meetX, meetY, ChanceType.BoxShot, out _, out _);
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
                // Çizgide sıkışınca serbest desteğe dönülebilir. Uzun geri pas ve
                // ceza sahasından çıkış sınırlarını, baskı altındaki hedefi koru.
                bool resetWide = recycle && hx > 80 && !inBoxH && !lofted && Math.Abs(hy - 34) > 14 &&
                    dxp < -3 && d <= 18 && open > 0.65 && recv > 0.8 && !cutBack &&
                    PredictedRoom(opp, aim.x, aim.y, d / GroundSpeed(h, d)) > 4;
                // Şut koridoru kapanmışsa yaydaki oyuncu da açık bir destek
                // noktasına dönebilir. Baskı altında topu rakibe doğru geri oynama.
                bool recycleCentre = !inBoxH && hx >= 76 && screen >= 0.5 && !lofted &&
                    dxp < -3 && d <= 16 && open > 0.65 && recv > 0.8 &&
                    PredictedRoom(opp, aim.x, aim.y, d / GroundSpeed(h, d)) > 4;
                if (resetWide || recycleCentre)
                    u = Math.Max(u, open * recv * (0.23 + 0.22 * D.Patience) * DecisionReading(h));
                else
                {
                    if (hx > 80 && dxp < -3 && dyp < -dxp && !cutBack && !layOff && !boxPass && !around) { if (hx >= 88 || !pressured) continue; u *= 0.25; }
                    if (hx > 80 && dxp < -12 && !cutBack && !(workAngle && layOff) && !around && !h.MustPass) continue;
                }
                // Ceza sahası içinden uzağa pas yok: ya şut, ya orta, ya 28 m içindeki ve 72 m'den ilerideki arkadaşa (kesme pası, ceza sahası önüne bırakma) — ceza sahasından ta geriye, orta sahaya pas yok; havadan pas da yok (orta ayrı seçenek)
                if (inBoxH && (mx < 72 || d > 28 || lofted) && !layOff) continue;
                // Sırtı dönük veya blok altındaki oyuncu, pas yolu ve kontrol
                // alanı varsa ceza yayı çevresindeki desteğe de bırakabilir.
                bool relief = workAngle && (layOff || cutBack) && !lofted && mx >= 82 &&
                    d <= 14 && open > 0.38 && recv > 0.65 &&
                    PredictedRoom(opp, aim.x, aim.y, d / GroundSpeed(h, d)) > 2.5;
                if (relief && Gx(h.Team, meetX) < 88.5)
                {
                    // Yaya bırakmak oyunu sürdürür ama kale önündeki bitiriş
                    // pası kadar değerli değildir. Seçimi baskı ve beceri ayırır.
                    double support = (h.A.Fm(Attr.Decisions) + h.A.Fm(Attr.Teamwork)) / 40.0;
                    u = open * recv * (0.12 + 0.17 * screen + 0.12 * D.Patience) * (0.45 + 0.70 * support);
                }
                if (boxFront && !relief && !around && (!meetInside ||
                    d > _c.MatchGoalMouthPassDist)) continue;
                if (hx > 76 && dxp >= -3 && dxp < 6 && dyp > 6) u *= 1.3 + 0.6 * Math.Max(0, D.Patience - 0.5);
                // Kapalı bir yerden pas, yalnızca seçenek sayısı çok olduğu için kura kazanmasın.
                bool toFeet = lofted || open > 0.08;
                bool through = (m.Row <= 1 || m.WideAtt) && mx > 30 && mx < 97
                    && mx <= thruSeen + 0.3 + lag && mx > hx + 3 && d < 42 + _c.MatchHighLineReach * hiLine
                    && (mx >= thruLine - 6 - _c.MatchHighLineDepth * hiLine ||
                        counter && d <= 32 && OpenFlankRun(h, m, opp, hiLine));
                if (!toFeet && !through) continue;
                var sight = PassSight(h, m, d, pressured, through, wallRun);
                if (!sight.player) continue;
                if (rapid && toFeet && !lofted && dxp > 4)
                {
                    double value = ReleaseValue(h, m, open, recv, pressured || pressSoon);
                    release = Math.Max(release, value);
                    u *= 1 + value;
                }
                if (toFeet && boxPass && meetInside)
                    insideOption = Math.Max(insideOption, service);
                // yaklaşan rakipte yakındaki boş arkadaşa yerden pas öne geçer (22 m içinde, alıcı serbest, hat açık, geri pas değil): × (1 + [3] × yaklaşma × talimat) — kısa pas ve yüksek tempo talimatı büyütür;
                // top geriye çevrilmez, baskının yanından / arkasından oynanır
                if (approach > 0 && toFeet && !lofted && d <= 22 && recv >= 0.6 && open >= 0.5 && prog > -0.1)
                    u *= 1 + ap[3] * approach * Clamp((1 + 0.6 * (0.5 - D.Direct)) * (0.8 + 0.4 * D.Tempo), 0.5, 1.6);
                if (toFeet) Add(0, m, lofted, u, PassChance(h, m, opp, lofted, aim.x, aim.y, open),
                    cutBack || layOff ? -open : open, recv);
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
                    ut *= focusPass * (0.7 + 0.6 * D.Reception);
                    ut *= Clamp(run / 4, 0.12, 1) * (0.4 + 0.6 * Clamp(PredictedRoom(opp, gx2, gy2, d / (16 * BallK)) / 4, 0, 1));
                    if (bk > 0) ut *= 1 + _c.MatchBreakForward * bk;   // kontra bitirme: ara pas primi
                    if (ut > 0)
                    {
                        var target = chip ? ThroughAim(h, m, hiLine, true) : leadPoint;
                        double chance = ThroughChance(h, m, opp, target, chip, openT, out double race);
                        // Hattın yüksek olması tek başına yetmez. Pas hattı geçmeli ve koşucu yetişebilmeli.
                        double beyond = Clamp((mx + target.run - thruLine) / 5, 0, 1);
                        ut *= 1 + _c.MatchHighLineUrge * hiLine * beyond * race;
                        if (approach > 0) ut *= 1 + ap[3] * approach;   // yaklaşan rakip: üstüne gelen savunmacının arkasına ara pas
                        Add(5, m, chip, ut, chance);
                    }
                }
            }
            // Taşıma: sabit 10 m ileri değil, açık bir koridora kısa koşu.
            var carry = CarryPoint(h, opp);
            // Sürüş uzunluğu: her oyuncunun doğal sürüş payı vardır (12 + 10 × taşıma/20 + 8 × risk m; kontrada +8) — yarısına kadar tam, sonra sürüş seçeneği eriyip pas öne geçer (taban 0,25):
            // tek oyuncu orta sahadan ceza sahasına 60 m sürmez, top arkadaşa oynanır. Peşindeki rakipler (4,5 m içinde, geride) sürüşü ayrıca caydırır (her biri −%15, en çok iki).
            double hTire = Tire(h);
            double carryCap = ((12 + 10 * h.Comp[(int)Comp.Carry] / 20.0 + 8 * D.Risk) * (hx > 52 && (h.Row <= 1 || h.WideAtt) ? 1.4 : 1.0) * (0.8 + 0.4 * D.Dribble) + (counter ? 4 + 8 * D.Counter : 0)) * (1 - 0.35 * hTire);   // yorgun oyuncu daha kısa sürer (pay −%35'e kadar), topu daha erken bırakır   // çalım talimatı: sürüş payı ×0,84 (Discourage) – 1,16 (Encourage)   // rakip yarı sahasındaki ileri oyuncu (kanat / forvet) daha uzun sürer (×1,4): kanat koşusu kalır, orta sahadan 60 m koşu kalmaz
            // SÜRÜŞ PAYI KISA (karar, MatchCarryCap): pay × [0], eriyen sürüş faydasının tabanı önü açıkken [1], kapalıyken [2] — top uzun sürülmez, arkadaşa oynanır.
            // Kontrada (geçiş / kontra bitirme) pay × [3], önü açıkken taban [4]: boş alana koşu sürer ama orta sahadan ceza sahasına tek başına gidilmez. [3] = 0: kontrada eski pay.
            var cc = _c.MatchCarryCap; bool ccBreak = counter || bk > 0, ccOn = cc != null && cc.Length >= 5 && cc[0] > 0 && (!ccBreak || cc[3] > 0);
            if (ccOn) carryCap *= ccBreak ? cc[3] : cc[0];
            double carryFade = h.CarryM <= 0.5 * carryCap ? 1.0 : Clamp(1 - (h.CarryM - 0.5 * carryCap) / carryCap, carry.space > 0.6 ? (ccOn ? (ccBreak ? cc[4] - (cc[4] - cc[1]) * lcK : cc[1]) : 0.45) : (ccOn ? cc[2] : 0.25), 1);   // önü açıkken (alan > 0,6) sürüş payı erise de taban 0,45: boş alanda duran / sürüklenen sürücü olmaz — pas yoksa koşu sürer
            int chasers = 0; foreach (var o in opp.Pitch) if (!o.Gk && Gx(h.Team, o.X) < hx && Dist(o, h) < 4.5) chasers++;
            {
                double u = (0.14 + 0.46 * carry.space + 0.30 * Math.Max(0, carry.space - 0.6) / 0.4) * (0.55 + 0.45 * h.Comp[(int)Comp.Carry] / 20.0)   // önü boşsa (alan > 0,6) sürüş güçlü seçenek
                    * (hx < 85 ? 1.0 : sixYardZone ? 0.1 : inBoxH ? 0.2 : Math.Abs(hy - 34) > 14 && hx < 96 ? 0.9 : 0.5) * (counter ? 0.9 + 0.25 * cf : 1.0) * (hx < 35 ? 0.8 + 0.4 * D.Risk : 1.0)   /* ceza sahası içinde sürüş nadir, altıpasta neredeyse hiç: tek dokunuş ya şut ya pas; kanattan çizgi dibine sürüş serbest (kesme pası için) */
                    * (Math.Abs(hy - 34) > 20 && hx > 40 && carry.space > 0.5 ? 1.0 + 0.35 * D.Width : 1.0)   // kanatta önü açık oyuncu çizgi boyunca sürer
                    * carryFade * (1 - 0.15 * Math.Min(2, chasers)) * (1 - 0.25 * hTire);   // yorgun oyuncu sürmeyi daha az seçer (−%25'e kadar): pas öne geçer
                if (_restart == Restart.None && _b.Holder == h && h.Gk) u = 0.02;
                u *= 0.75 + 0.5 * D.Dribble;   // çalım talimatı: taşıma faydası ×0,80 (Discourage) … ×1,20 (Encourage)
                // yaklaşan rakipte sürüş faydası düşer: × (1 − [2] × yaklaşma × çalım talimatı (Discourage ×1,4 … Encourage ×0,6) × beceri (zayıf çalımcı ×1,3 … iyi çalımcı ×0,7) × bölge), en çok −%85
                if (approach > 0)
                {
                    double shy = Clamp(1 + 1.0 * (0.5 - D.Dribble), 0.5, 1.5) * (1.3 - 0.6 * Clamp((h.A.Fm(Attr.Dribbling) - 8) / 10.0, 0, 1));
                    u *= 1 - Math.Min(0.85, ap[2] * approach * shy * (1 - 0.5 * Clamp((hx - 70) / 15, 0, 1)));   // ceza sahası çevresinde (70 → 85 m) pay yarıya iner: orada adam eksiltmek oyunun parçası
                }
                // ÖNÜ KAPALIYKEN PAS (karar): en açık koridor da darsa (alan < MatchCarryTightSpace: rakip yola 1 + 3,5 × alan m'den yakın) sürüş faydası düşer — alan 0'da × MatchCarryTightK × (0,7 + 0,6 × Dribbling/20),
                // eşiğe doğru 1'e çıkar: sürücü iki rakibin arasına dalmak yerine topu arkadaşına oynar (iyi çalımcı daha az çekinir).
                if (_c.MatchCarryTightSpace > 0 && carry.space < _c.MatchCarryTightSpace) { double tk = Clamp(_c.MatchCarryTightK * (0.7 + 0.6 * h.A.Fm(Attr.Dribbling) / 20.0), 0, 1); u *= tk + (1 - tk) * carry.space / _c.MatchCarryTightSpace; }
                u *= 1 - 0.30 * RecoveryLoad(h);
                u *= 1 - 0.42 * release;
                if (bk > 0 && carry.space > 0.4) u *= 1 + _c.MatchBreakForward * bk * (1 - lcK);   // kontra bitirme: önü açıkken sürüş primi
                if (hx > 40 && InFocus(t, h)) u *= 1 + _c.MatchFocusCarry;   // hücum odağı: odak alanındaki oyuncu rakip yarı sahasında daha çok sürer (×1,15) — hücum sorumluluğu
                Add(1, null, false, u, RetentionChance(h, opp, carry.x, carry.y, false));
            }
            // şut
            if (hx > 66 && !h.Gk && !turn)
            {
                double dgoal = Dist(hx, hy, L, 34);
                bool oneOnOne = IsOneOnOne(h, hx, dgoal);
                double xg = Xg(h, oneOnOne ? ChanceType.OneOnOne : ChanceType.BoxShot, out double shotPressure);
                double shotAng = Math.Abs(DMath.Atan2(GoalY1 - hy, L - hx) - DMath.Atan2(GoalY0 - hy, L - hx)) * 180 / Math.PI;   // kale açısı: 10°'nin altından (çizgi dibi, köşe) şut seçeneği yok — kesme pası / orta
                // zayıf pozisyondan şut yok (xG < 0,06): top çevrilir — baskı altında 0,03'e kadar iner; uzaktan şut (20 m üstü) ayrı: xG tabanında da denenir, sıklığı risk düğmesinden
                // İçeri kırma için gerçekten merkeze yönelen bir kanat oyuncusu gerekir.
                // Sadece pası yeni almış olmak veya çizgiye doğru koşmak yeterli değildir.
                double inward = (34 - h.Y) * h.VY / Math.Max(1, Math.Abs(34 - h.Y));
                bool cutIn = h.WideAtt && inward > 0.8 && (pressOpp == null || Dist(pressOpp, h) >= 1.8)
                    && dgoal >= 14 && dgoal <= 25 && Math.Abs(hy - 34) >= 4 && Math.Abs(hy - 34) <= 20
                    && hx >= 76 && (h.CarryM > 3 || _tm - h.ReceivedAt < 2.5);
                // Baskı, şut hattı ve savunma yerleşimi Xg içinde değerlendirilir.
                // Önceki şutlar aynı pozisyonda kararı değiştirmez.
                double q0 = _c.MatchShotXgMin;
                if (boxFront) foreach (var o in options) if (o.kind == 0 && o.u >= 0.02) { zonePass = true; break; }   // kale önünde ceza sahası içine verilebilecek pas var mı
                // Ceza yayı civarında şut seçeneği, uzak vuruş becerisi ve talimat
                // aynı mesafe geçişini kullanır. Bire birde uzak şut teşviki yoktur.
                double rangeMix = oneOnOne ? 0 : Clamp((dgoal - 13) / 7, 0, 1);
                // GERİDEN GELEN UZAKTAN DENER — karar (MatchLongShotRow): uzaktan şut isteği oyuncunun hattına göre çarpılır (forvet · hücum ortası / kanat · orta saha · ön libero / kanat bek · savunma) —
                // uzak şutun eşiği bu kadar bölünür, faydası ve uzaktan vuruş becerisinin payı bu kadar çarpılır. Etki 24 m'ye kadar tam, 30 m'de biter (çok uzaktan deneme artmaz).
                double rowUrge = 1 + (_c.MatchLongShotRow[Math.Min(4, Math.Max(0, h.Row))] - 1) * Clamp((30 - dgoal) / 6, 0, 1);
                double farMin = _c.MatchLongShotXgMin * (1 - 0.6 * Clamp((dgoal - 20) / 10.0, 0, 1)) / Math.Max(0.1, rowUrge);
                // Geriye kesilen topu değerlendirmeden şut seçeneğini eleme.
                // Yarı alanda vuruşa hazırlanabilmek açı, kontrol ve rakibe bağlı.
                // Çapraz geri pas ve yatay servis arasında keskin bir eşik yok.
                // Dıştan içeri gelen topu ileriye atılan veya dışa açılan pastan ayır.
                double setup = 0, age = _tm - h.ReceivedAt;
                if (age >= 0 && age < 2 && h.ReceivedFrom >= 0 && h.AssistFromX > 84 && dgoal < 22 && !_b.Throw)
                {
                    double back = h.AssistFromX - hx;
                    double wide = Math.Abs(h.AssistFromY - 34);
                    double across = Clamp((wide - Math.Abs(hy - 34)) / 8, 0, 1)
                        * Clamp((wide - 10) / 6, 0, 1) * Clamp((back + 3) / 5, 0, 1);
                    double drop = (wide > 12 || h.AssistFromX > 88.5) ? Clamp(back / 3, 0, 1) : 0;
                    double touch = (h.A.Fm(Attr.FirstTouch) + h.A.Fm(Attr.Technique)) / 40.0;
                    double set = 1 - Clamp(h.HeavyTouch + 0.45 * StrikeMotion(h), 0, 1);
                    setup = Math.Max(across, drop) * Clamp(2 - age, 0, 1) * set * (0.35 + 0.65 * touch)
                        * (1 - screen) * (1 - ClosingPressure(h));
                }
                double readyLane = 0;
                if (!oneOnOne && !boxFront && dgoal < 20)
                {
                    double control = (h.A.Fm(Attr.FirstTouch) + h.A.Fm(Attr.Technique)) / 40.0;
                    double room = (1 - screen) * (1 - ClosingPressure(h));
                    double sight = Clamp((shotAng - 10) / 7, 0, 1);
                    double balance = 1 - Clamp(h.HeavyTouch + 0.45 * StrikeMotion(h), 0, 1);
                    readyLane = sight * room * balance * (0.35 + 0.65 * control + 0.25 * setup * (1 - control));
                }
                double need = q0 + rangeMix * (farMin - q0);
                need += (farMin - need) * readyLane;
                // ÖNÜ KAPALIYKEN VURULMAZ — karar (MatchShotShut): oyuncunun dibinde, kale tarafında rakip saha oyuncusu duruyorsa (FrontShut) şut seçeneği yoktur — pas arar, topu çeker ya da yer açar;
                // önü açılınca vurur. Bire birde ve kaleye 5,5 m'den yakında (kale ağzı karambolü) uygulanmaz; kafa vuruşunu etkilemez. [0] = 0: kapalı.
                bool shut = _c.MatchShotShut[0] > 0 && !oneOnOne && dgoal > 5.5 && FrontShut(h, opp);
                // YARIM POZİSYONDA PAS — karar (MatchShotPass): pozisyonu zayıfsa (xG < [0] × hat payı) ve verebileceği bir pas varsa (faydası ≥ [1]) oyuncu vurmaz, pası verir. Hat payı sırayla
                // forvet · hücum ortası ve kanat · orta saha · ön libero ve kanat bek · savunma ([2]–[6]; 0: o hatta kural yok). Bire birde, kaleye 5,5 m'den yakında ve hazır gelen topta
                // (kesme pası / yandan servis) uygulanmaz; pas yoksa vurabilir. [0] = 0: kapalı.
                bool layOff = false;
                var sp = _c.MatchShotPass;
                if (sp[0] > 0 && !oneOnOne && dgoal > 5.5 && setup <= 0)
                {
                    double weak = sp[0] * sp[2 + Math.Min(4, Math.Max(0, h.Row))];
                    if (weak > 0 && xg < weak)
                        foreach (var o in options) if ((o.kind == 0 || o.kind == 5) && o.u >= sp[1]) { layOff = true; break; }
                }
                if (!shut && !layOff && dgoal < 34 && shotAng >= 10 && (sixYardZone && xg >= 0.3 * q0 || boxFront && !zonePass ||
                    xg >= need || pressured && xg >= 0.7 * q0 || cutIn && xg >= 0.35 * q0))
                {
                    double u = 1.3 * xg * (dgoal > 22 ? 0.5 + D.Risk : 1.0) + (hx > 88 ? 0.015 : 0)
                        + (!pressured && dgoal < 24 ? 0.02 : 0)
                        + (!pressured && dgoal > 20 ? 0.02 * D.Risk : 0);
                    if (!pressured && rangeMix > 0 && dgoal <= 30 && Math.Abs(hy - 34) < 16)
                    {
                        double power = Clamp((h.Comp[(int)Comp.LongShot] - 8) / 10.0, 0, 1);
                        u += rangeMix * 0.16 * rowUrge * power * power * Clamp((shotAng - 10) / 7, 0, 1);
                    }
                    if (!cutIn) u *= 1 + rangeMix * (_c.MatchLongShotUrge * rowUrge - 1);
                    if (!sixYardZone && xg < 0.18 && rangeMix < 1)
                    {
                        double clean = rangeMix + (1 - rangeMix) * readyLane;
                        u *= clean + (1 - clean) * 0.9 * Clamp(DMath.Pow(xg / 0.18, 1.5), 0.08, 1);
                    }
                    shotOpt = true;
                    if (sixYardZone && !workAngle) u = Math.Max(u, 0.30 * Clamp(shotAng / 25.0, 0.4, 1));   /* kale önünde kalabalıkta da vurur: taban fayda (dar açıda ×0,4'e kadar küçülür — çizgi dibinden içerideki arkadaşa pas öne geçer) — top sürülmez, oyalanılmaz */
                    if (cutIn)
                    {
                        double sk = rangeMix * h.Comp[(int)Comp.LongShot] + (1 - rangeMix) * h.Comp[(int)Comp.Finish];
                        double angle = Clamp((inward - 0.8) / 2.5, 0, 1) * Clamp((shotAng - 10) / 9, 0, 1);
                        double look = (0.20 + 0.24 * Clamp((sk - 10) / 8, 0, 1)) * angle * Clamp(xg / 0.09, 0, 1);
                        u += look * (dgoal > 19 && carry.space > 0.6 ? 0.25 : 0.50);
                    }
                    // Kontrol, boşluk ve daha iyi pas seçeneği ilk vuruş kararını birlikte belirler.
                    double better = oneOnOne ? 0 : BetterFinish(h, xg, insideOption);
                    if (setup > 0)
                    {
                        double ready = setup * Clamp(xg / 0.12, 0, 1) * (1 - better);
                        u += ready * (Math.Max(u * 2.5, 0.35) - u);
                    }
                    u *= 1 - 0.55 * better;
                    // Talimatı yalnızca bir defa, uzaktaki adayın tercihinde uygula.
                    if (rangeMix > 0 && !inBoxH)
                    {
                        double range = rangeMix * Clamp((dgoal - 16) / 6, 0, 1);
                        // Topun çıkış açısı ve baskı uzak vuruşu zorlaştırır.
                        // Temiz açı ve gerideyken alınan son dakika riski korunur.
                        double rush = Clamp(ClosingPressure(h) + 0.4 * StrikeMotion(h), 0, 1);
                        // Gerideyken son dakikalarda zor uzak şuta daha kolay gitme: insan menajerin takımında yok (karar; MatchScoreReadHuman[1] — skora göre kendiliğinden davranış değişmez).
                        double urgency = ScoreMargin(h.Team) < 0 && !(h.Own.In.Human && _c.MatchScoreReadHuman[1] <= 0) ? Clamp((MatchMinute - 78) / 12, 0, 1) : 0;
                        double difficulty = rangeMix * Clamp(0.75 * screen + 0.35 * rush, 0, 1);
                        u *= 1 - difficulty * DecisionReading(h) * (1 - 0.6 * urgency);
                        double view = Clamp((shotAng - 10) / 8, 0, 1);
                        double weight = Clamp(_c.MatchLongShotWill * 0.25, 0, 0.55);
                        double ask = (D.LongShot - 0.5) * 2 * range;
                        u *= 1 + ask * weight * (ask > 0 ? view * (pressured ? 0.5 : 1) : 1);
                    }
                    if (oneOnOne)
                    {   // Bire birde kaleci yakınsa oyalanma. Açık servis varsa vuruşla karşılaştır.
                        u = Math.Max(u * 1.3, 0.40); actNow = true;
                        var gkO = opp.Gk; bool gkAhead = gkO != null && gkO.OnPitch && Gx(h.Team, gkO.X) > hx;
                        if (gkAhead && Dist(gkO, h) <= Range(_c.MatchOneOnOneShootDist, 0)) u = Math.Max(u, 1.0);
                        else if (gkAhead && dgoal > _c.MatchOneOnOneRunFrom) runU = _c.MatchOneOnOneRunUrge;
                        if (gkAhead) u *= 1 - 0.42 * SquarePass(h, opp, hx, xg, u);
                    }
                    if (!oneOnOne && !sixYardZone)
                    {
                        // Sabırlı hücum, görülen ve ulaşılabilir bir iç pas varsa şutu erteleyebilir.
                        // Açık kalede veya güvenli bir alternatif yokken fırsatı koru.
                        double alternative = Clamp((insideOption - 0.75 * xg) / 0.15, 0, 1);
                        u *= 1 - 0.48 * Math.Max(0, D.Patience - 0.5) * alternative;
                        u *= ShotPreference(h, dgoal, xg, pressured);
                    }
                    if (workAngle && !oneOnOne)
                        u *= 1 - 0.55 * screen * DecisionReading(h);
                    if (Diag) { if (oneOnOne) DbgP(h, 5); if (sixYardZone) DbgP(h, 11); if (setup > 0) DbgP(h, 12); }
                    shotQuality = xg;
                    Add(2, null, false, u, ShotChance(h, opp, dgoal, oneOnOne, xg, shotPressure));
                }
            }
            // orta: kanattan son üçlükte
            double cfk = EarlyCrossBias(CrossHabit(h, D.CrossFreq), hx);   // erken orta alışkanlığı
            if (hx > 68 - 6 * cfk && Math.Abs(hy - 34) > 14 - 2 * cfk && !h.Gk)
            {
                int inBox = 0; foreach (var p in t.Pitch) if (p != h && Gx(h.Team, p.X) > 84 && Math.Abs(Gy(h.Team, p.Y) - 34) < 20) inBox++;
                if (inBox > 0) Add(4, null, true, 0.8 * (0.07 + 0.035 * Math.Min(3, inBox) + 0.09 * h.Comp[(int)Comp.Cross] / 20.0)
                    * (0.5 + D.Width) * (1 + 0.9 * cfk) * (hx > 88 ? 1.0 : hx > 78 ? 0.8 + 0.1 * cfk : 0.5 + 0.2 * cfk), CrossChance(h, opp));
            }
            // uzaklaştırma: kendi üçlüğünde baskı altında uzun top ileri
            if (hx < 30 && pressured && !h.Gk)
            {
                PS fw = null; double fwx = 0; foreach (var p in t.Pitch) { if (p.Gk || p == h) continue; double x = Gx(h.Team, p.X); if (x > L / 2 && x > Math.Min(oppLineSeen + 0.3, oppLineH + _c.MatchOffsideMaxMargin)) continue; if (fw == null || x > fwx) { fw = p; fwx = x; } }   // en ileri (eşitlikte sıradaki ilk) — hattın ötesinde kalmış forvete vurulmaz (eskiden en ileri oyuncu 3–7 m ofsayttayken de adresti)
                if (fw != null) Outlet(fw, true, 0.45 + 0.45 * D.Direct);   // baskı altında kendi üçlüğünde uzun top: top kaybından iyidir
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
                if (target != null) Outlet(target, true, (gkRestart ? 0.52 : 0.42) + _c.MatchDirectKeeper * (D.Direct - 0.5) + (shortFree ? 0 : 0.35) + (gkPressed ? 0.30 : 0));   // degaj: kale vuruşunda ve elindeki topta uzun seçenek güçlü (direktlik), kısa adres yoksa ya da baskı varsa kesin
            }
            if (boxFront && !workAngle && (shotOpt || zonePass)) actNow = true;
            if (actNow) options.RemoveAll(o => o.kind == 1);   // kale önünde / bire birde topla gezinme yok
            if (runU > 0) Add(1, null, true, runU, RetentionChance(h, opp, L, 34, false));   // kaleye koşu (taşıma seçeneği; "lofted" işareti = hedef kale ortası yönü)
            double twD = Tw(h.Team);
            double wait = (sixYardZone ? 0.02 : hx >= 88 ? 0.08 : pressured ? (hx > 76 ? 0.10 : 0.06) : (hx > 76 ? 0.30 : 0.20)) * (1 + _c.MatchTimeWasteHold * Math.Max(0, twD - 0.5) * 2 - 0.4 * Math.Max(0, 0.5 - twD) * 2) * Math.Max(0.1, 1 - _c.MatchTempoWait * (D.Tempo - 0.5) * 2);   // tempo: düşük tempoda bekleme ×1,7'ye kadar (topta oyalanma), yüksekte ×0,3'e kadar   // zaman geçirme: bekleme ×2,0 (More often) … ×0,6 (etkin değer 0)   // son 29 m'de geri pas yok: açılan yoksa topla yana sürüklenir, zorlama şut atmaz; ceza sahası içinde oyalanma yok
            if (carry.space > 0.6 && hx > 40 && !inBoxH) wait *= 0.25;   // önü boş sürücü beklemez / sürüklenmez: ya koşar ya oynar (gerçek maçta boş alanda duran yok)
            if (bk > 0) wait *= _c.MatchBreakHold;   // kontra: topla beklenmez (akış kesilmez) — sayı durumundan bağımsız
            var drift = !actNow && !h.MustPass ? SafeDrift(h, opp, 3.0) : (x: hx, y: hy);
            if (!actNow) Add(3, null, false, wait, RetentionChance(h, opp, drift.x, drift.y, true));   // bekleme: baskı altında neredeyse hiç; kale önünde / bire birde şut ya da pas varken hiç
            // Duran top vurucusu (taç, serbest vuruş, kale vuruşu) topu sürerek, bekleyerek ya da şutla başlayamaz: yalnız pas / ara pas / orta / degaj; hiç pas adayı yoksa en yakın arkadaşa
            if (h.MustPass)
            {
                options.RemoveAll(o => o.kind == 1 || o.kind == 2 || o.kind == 3);
                if (options.Count == 0) { PS nm = null; double nd = 0; foreach (var m in t.Pitch) { if (m == h || m.Gk) continue; double dd = Dist(m, h); if (nm == null || dd < nd) { nm = m; nd = dd; } } if (nm != null) Outlet(nm, Dist(nm, h) > 30, 0.3); }
            }
            if (hx < 27 && t.In.Tactic?.Style == TacticStyle.ParkTheBus)
            {
                double exit = 0;
                foreach (var o in options)
                    if (o.kind == 0 && !o.lofted && o.who != null)
                        exit = Math.Max(exit, o.chance * Clamp(Math.Abs(o.open) + 0.15, 0, 1));
                double risk = ClearanceRisk(h, hx, exit);
                if (risk > 0 && Rnd() < risk)
                {
                    if (Diag) DiagRelease(h);
                    h.Carrying = h.Committed = false;
                    Clearance(h);
                    return;
                }
            }
            // Görüş, uygunluk ve ağırlık süzgecini geçen adayları birlikte değerlendir.
            WeightOptions(h, shotQuality);
            OnPassMenu?.Invoke(ChoiceTemperature(h, pressured, pressSoon));
            if (options.Count == 0)
            {
                drift = SafeDrift(h, opp, 3.0);
                Add(3, null, false, wait, RetentionChance(h, opp, drift.x, drift.y, true));
            }   // güvence: seçeneksiz kalınmaz (pas verecek arkadaş yoksa bekler)
            double bestU = FilterOptions();
            // tempo: yüksek tempoda seçim aceleci (kura sıcaklığı ×1,4'e kadar — en iyi seçenek yerine eldekine oynar), düşükte seçici (×0,6'ya kadar)
            // Karar kalitesi seçeneklerin taktik puanlarını değiştirmez. Puanlar yakınsa iki tercih de
            // mümkündür. Baskı yaklaşırken belirgin biçimde kötü seçeneği elemek daha zorlaşır.
            int pick = PickOption(h, pressured, pressSoon, bestU);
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
            if (OnDecide != null)
            {
                var dbg = new List<(int, double, double, double, double)>(options.Count);
                foreach (var o in options)
                    dbg.Add((o.kind, o.u, o.who != null ? Gx(h.Team, o.who.X) : hx, o.open, o.recv));
                OnDecide(h.Team, hx, hy, dbg, o2.kind);
            }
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
                    h.TX = Gx(h.Team, drift.x); h.TY = Gy(h.Team, drift.y); h.NextDecision = _tm + 0.7; h.Carrying = false;
                    break;
                }
            }
        }

        private void WeightOptions(PS h, double shotQuality)
        {
            var options = _opts;
            var defender = h.Job == 0 ? null : Nearest(1 - h.Team, h.X, h.Y, 4.5);
            for (int i = 0; i < options.Count; i++)
            {
                var option = options[i];
                if (!h.MustPass)
                    option.u *= DecisionWeight(h, option.kind, option.lofted, option.chance, shotQuality);
                double role = RoleChoice(h, option.kind, option.who, option.lofted, defender);
                option.u *= PreferenceWeight(h, option.kind, option.lofted, option.who, option.chance, role);
                if (h.Preferences > PlayerPreference.ComeDeep)
                {   // topa sahipken alışkanlık primi (fayda birimi): artı prim eklenir; eksi prim (zayıf ayak) seçeneği sıfırın altına indirmez
                    double habit = HabitBonus(h, option.kind, option.lofted, option.who, option.chance, option.u);
                    if (habit > 0) option.u += habit;
                    else if (habit < 0) option.u = Math.Max(Math.Min(option.u, 0.001), option.u + habit);
                }
                if (option.kind == 0 && option.who != null && (option.who.Preferences & PlayerPreference.DictatesTempo) != 0)
                    option.u += TempoPull(h, option.lofted, option.chance, option.u);   // oyunu yönlendiren arkadaşa pas
                options[i] = option;
            }
        }

        // Test dinleyicisi aynı adayları farklı sınırlarla yeniden değerlendirebilir.
        public Action<double> OnPassMenu;

        private double FilterOptions()
        {
            var options = _opts;
            double bestU = options[0].u; foreach (var o in options) if (o.u > bestU) bestU = o.u;
            // Taban: 0,02'nin altındaki pas / ara pas / orta seçeneği kuraya girmez — bütün faydalar küçükken (ceza sahası kenarında baskıda: şut 0,05, bekleme 0,10) 0,01'lik saçma pas sıcaklık 0,12'yle %15 pay alıyordu.
            // (En iyinin %20'si gibi göreli taban denendi: hücumu keskinleştirdi — şut 23,5 → 30,5, gol 2,8 → 3,8 / maç — vazgeçildi; mutlak 0,02 tabanı yalnız saçmayı eler.)
            bool anyKeep = false; if (options.Count > 1) foreach (var o in options) if (!((o.kind == 0 || o.kind == 4 || o.kind == 5) && o.u < 0.02)) { anyKeep = true; break; }
            if (anyKeep) options.RemoveAll(o => (o.kind == 0 || o.kind == 4 || o.kind == 5) && o.u < 0.02);   // en az bir seçenek kalır (duran top vurucusunda yalnız paslar var)
            return bestU;
        }

        private int PickOption(PS h, bool pressured, bool pressSoon, double bestU) =>
            DrawOption(ChoiceTemperature(h, pressured, pressSoon), bestU, Rnd());

        private double ChoiceTemperature(PS h, bool pressured, bool pressSoon)
        {
            var D = h.Own.D;
            double judgement = Clamp((h.A.Fm(Attr.Decisions) - 12) / 10.0, -1, 1);
            // Soğukkanlılık yalnızca baskıdan gelen aceleyi etkiler. Boş alanda karar becerisi belirleyici.
            double hurry = h.MustPass || h.Gk ? (pressured ? 0.08 : pressSoon ? 0.04 : 0)
                : 0.12 * ClosingPressure(h) * (1 - 0.80 * ComposureEdge(h));
            double spread = 0.98 - 0.28 * judgement + hurry * (1 - judgement);
            return 0.12 * (1 + 0.4 * (D.Tempo - 0.5) * 2) * spread;
        }

        private int DrawOption(double tmp, double bestU, double draw)
        {
            var options = _opts;
            double sum = 0;
            if (_wBuf.Length < options.Count) _wBuf = new double[options.Count * 2]; var w = _wBuf;
            for (int i = 0; i < options.Count; i++) { w[i] = DMath.Exp((options[i].u - bestU) / tmp); sum += w[i]; }
            double r = draw * sum; int pick = options.Count - 1;
            for (int i = 0; i < options.Count; i++) { r -= w[i]; if (r <= 0) { pick = i; break; } }
            return pick;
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
            double z = FlightHeight(fraction);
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
            if (rx < 84) return false;
            // Uzak ortada kafayla doğrudan kaleyi bulmak güçleşir. İyi karar veren
            // oyuncu daha seçici, iyi kafacı ise aynı uzaklıktan daha isteklidir.
            // Şut seçilmezse mevcut top indirme ve kontrol akışı devam eder.
            double range = Clamp((Dist(rx, r.Y, L, 34) - 9) / 10, 0, 1);
            double caution = 0.56 + 0.015 * (12 - r.A.Fm(Attr.Heading))
                + 0.013 * (r.A.Fm(Attr.Decisions) - 12);
            double attempt = (_b.Chance == ChanceType.Corner ? 0.75 : 0.60) * (1 - range * caution);
            if (Rnd() < 1 - attempt) return false;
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
