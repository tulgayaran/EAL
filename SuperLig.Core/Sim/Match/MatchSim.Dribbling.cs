using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        private void DribbleBall(PS h, double ux, double uy)
        {
            if (h.TapAt == _tm) return;
            double speed = Dist(h.VX, h.VY, 0, 0);
            double running = Clamp((speed - 1) / 6, 0, 1);
            double skill = (2 * h.A.Fm(Attr.Dribbling) + h.A.Fm(Attr.Technique) + h.A.Fm(Attr.Balance)) / 80.0;
            var defender = NearestOutfield(1 - h.Team, h.X, h.Y, 4.0);
            double crowd = defender == null ? 0 : Clamp((4 - Dist(h, defender)) / 2.2, 0, 1);
            bool rolling = _tm - h.TapAt <= Dt;
            h.TapAt = _tm;
            if (rolling)
            {
                double decel = Math.Max(0, 1 - Dt * 1.8 / Math.Max(0.1, Dist(h.RollX, h.RollY, 0, 0)));
                double beforeX = _b.X, beforeY = _b.Y;
                _b.X += h.RollX * Dt * (1 + decel) / 2;
                _b.Y += h.RollY * Dt * (1 + decel) / 2;
                if (ResolveCarry(h, beforeX, beforeY)) return;
                h.RollX *= decel; h.RollY *= decel;
                h.TapStride += Dist(h.X, h.Y, h.X0, h.Y0);
                double gap = Dist(h.X, h.Y, _b.X, _b.Y);
                if (gap > 3.1 || gap > 1.55 && CanStealTouch(h))
                {
                    Loose(_b.X, _b.Y, h.RollX / BallK, h.RollY / BallK, h.Team);
                    TryLoosePickup();
                    return;
                }
                if (gap > 0.65 && gap < 2.25 && h.TapStride < 1.15 + 3.4 * running - crowd
                    && (_b.X - h.X) * ux + (_b.Y - h.Y) * uy > 0.45
                    && _b.X > 0.2 && _b.X < L - 0.2 && _b.Y > 0.2 && _b.Y < W - 0.2) return;
            }
            h.TapStride = 0;
            // DOKUNUŞ GİDECEĞİ YÖNE (karar, MatchChaseTouch): yeni dokunuş topu koşu yönüne değil sürüş hedefine doğru iter; koşu yönünden en çok, oyuncunun o hızda bir adımda dönebileceği kadar ayrılır —
            // tan(açı) = ivme × adım × [2] / hız, en çok [3]°: hızlı koşan geniş kavisle, yavaşlayan keskin döner. Trigonometri yok (yalnız karekök; [3] için DMath): eşzamanlı oyunda bit bit aynı.
            var cht = _c.MatchChaseTouch;
            if (cht != null && cht.Length >= 4 && cht[0] > 0)
            {
                double qx = h.TX - h.X, qy = h.TY - h.Y, ql = Math.Sqrt(qx * qx + qy * qy);
                if (ql > 1.5)
                {
                    qx /= ql; qy /= ql;
                    double capRad = Clamp(cht[3], 1, 89) * DMath.PI / 180, tanMax = DMath.Sin(capRad) / DMath.Cos(capRad);
                    double tan = Math.Min(tanMax, RunAcceleration(h, Tire(h)) * Dt * cht[2] / Math.Max(0.5, speed)), cs = 1 / Math.Sqrt(1 + tan * tan), sn = tan * cs;
                    if (ux * qx + uy * qy >= cs) { ux = qx; uy = qy; }
                    else { double sg = ux * qy - uy * qx >= 0 ? 1 : -1, rx = ux * cs - uy * sn * sg, ry = uy * cs + ux * sn * sg; ux = rx; uy = ry; }
                }
            }
            double reach = 0.74 + running * (1.0 + 0.64 * (1 - skill)) * (1 - 0.65 * crowd);
            double side = h.P.PreferredFoot == Foot.Left ? -1.0 : 1.0;
            if (defender != null && crowd > 0.25)
                side = (defender.Y - h.Y) * ux - (defender.X - h.X) * uy > 0 ? -1 : 1;
            else if (h.TapSide != 0 && h.P.WeakFoot >= 3) side = -h.TapSide;
            h.TapSide = (int)side;
            double lateral = side * (0.18 + 0.26 * crowd * skill);
            _b.X = Clamp(h.X + ux * reach - uy * lateral, 0.2, L - 0.2);
            _b.Y = Clamp(h.Y + uy * reach + ux * lateral, 0.2, W - 0.2);
            _b.Z = 0;
            double roll = speed + running * (0.8 - 0.6 * skill);
            h.RollX = ux * roll; h.RollY = uy * roll;
        }

        private bool CanStealTouch(PS h)
        {
            var d = NearestOutfield(1 - h.Team, _b.X, _b.Y, 0.85);
            return d != null && _tm >= d.BeatenUntil && _tm >= d.DuelUntil;
        }

        private double BackToGoal(PS h)
        {
            if (h == null || h.Gk || h.ReceivedFrom < 0 || h.AssistFromX < 0 || _tm - h.ReceivedAt >= 1.5) return 0;
            double x = Gx(h.Team, h.X), y = Gy(h.Team, h.Y);
            double gx = L - x, gy = W / 2 - y, goal = Math.Max(1, Math.Sqrt(gx * gx + gy * gy));
            double dx = x - h.AssistFromX, dy = y - h.AssistFromY;
            double source = (dx * gx + dy * gy) / (goal * Math.Max(3, Math.Sqrt(dx * dx + dy * dy)));
            double v = (h.Team == 0 ? 1 : -1) * (h.VX * gx + h.VY * gy) / goal;
            double moving = Clamp(Math.Sqrt(h.VX * h.VX + h.VY * h.VY) / 3, 0, 1);
            double back = (1 - moving) * source - Clamp(v / 3, -1, 1);
            if (h.FaceX != 0 || h.FaceY != 0)
                back = -(h.Team == 0 ? 1 : -1) * (h.FaceX * gx + h.FaceY * gy) / goal;
            return Clamp((back - 0.25) / 0.75, 0, 1) * Clamp(1.5 - (_tm - h.ReceivedAt), 0, 1);
        }

        /// <summary>Çalım: topla süren oyuncu (orta / son üçlükte, kendi 40 m'si dışında), 2,6 m içinde yanında ya da arkasında kovalayan rakip varken, 8 sn'de bir, Dribbling'e göre %5–25 olasılıkla yön kırar:
        /// taşıma (Carry) bileşiği ile rakibin savunma bileşiği düellosu (sürücüye +0,3 logit ilk hamle payı). Kazanırsa rakip 1 sn "geçilmiş" (yavaş, dönemez), sürücü koridorların en açığına — kaleye yakın olana — 8 m kararlı sürüşle koşar;
        /// kaybederse top rakibin ayağına / açığa çıkar (%50). İkili mücadele olayı yazılır (Success = hücumcu kazandı); puan ±0,03 / −0,02.</summary>

        // Bir önceki fiziksel mücadelenin etkisi kısa sürede söner. Yanından geçilen oyuncu buna dahil değildir.
        private double RecoveryLoad(PS h)
        {
            if (_tm - h.LastChallenge >= 2.5) return 0;
            double balance = (h.A.Fm(Attr.Balance) + h.A.Fm(Attr.Agility)) / 40.0;
            double recovery = 1.05 + 0.8 * (1 - balance) + 0.6 * Tire(h);
            return Clamp(1 - (_tm - h.LastChallenge) / recovery, 0, 1) * (1.15 - 0.5 * balance);
        }

        // Dengesiz hamle için hem gerçek yaklaşma hızı hem de topun
        // müdahale ayağından uzakta, taşıyıcının kontrolünde olması gerekir.
        private double TackleOverrun(PS h, PS d)
        {
            if (d.Gk || d.Own.D.Tackle <= 0.5 || _tm - h.TapAt > Dt) return 0;
            double distance = Dist(h, d);
            if (distance < 0.1) return 0;
            double approach = ((h.X - d.X) * d.VX + (h.Y - d.Y) * d.VY) / distance;
            double close = Clamp((approach - 1) / 4, 0, 1);
            if (close == 0) return 0;
            double control = Clamp((1.9 - Dist(h.X, h.Y, _b.X, _b.Y)) / 0.8, 0, 1);
            double outside = Clamp((Dist(d.X, d.Y, _b.X, _b.Y) - 0.8) / 0.9, 0, 1);
            double skill = (h.A.Fm(Attr.Agility) + h.A.Fm(Attr.Technique) + h.A.Fm(Attr.Dribbling)) / 60.0;
            double balance = (d.A.Fm(Attr.Balance) + d.A.Fm(Attr.Anticipation)) / 40.0;
            return 2 * (d.Own.D.Tackle - 0.5) * close * control * outside * skill
                * (1 - 0.6 * balance) * (1 - 0.4 * Tire(h));
        }

        private double TackleTiming(PS h, PS d)
        {
            if (_tm - h.TapAt > Dt) return 0;
            double reach = Dist(d.X, d.Y, _b.X, _b.Y);
            double gap = Dist(h.X, h.Y, _b.X, _b.Y);
            return Clamp((gap - 1.1) * 0.8 + (0.9 - reach) * 0.7, -1, 1);
        }

        // Omuzla aldatmada iki çıkışı da kontrol et. Savunmacının basış yönü ters tarafı açabilir.
        private (double x, double y, double wrongWay) FeintRoute(PS h, PS d, TS opp, double speed)
        {
            double ux = h.VX / speed, uy = h.VY / speed;
            double across = ux * (d.Y - h.Y) - uy * (d.X - h.X);
            double momentum = ux * d.VY - uy * d.VX;
            double best = double.NegativeInfinity;
            (double x, double y, double wrongWay) route = default;
            for (int side = -1; side <= 1; side += 2)
            {
                double x = h.X + 3.4 * ux - 2.5 * side * uy, y = h.Y + 3.4 * uy + 2.5 * side * ux;
                if (x < 1 || x > L - 1 || y < 1 || y > W - 1 || Nearest(h.Team, x, y, 1.7) != null) continue;
                double room = PredictedRoom(opp, x, y, 0.7);
                if (room < 1.9) continue;
                double wrongWay = Clamp(-side * momentum / 4, -1, 1);
                double score = Math.Min(4, room) - side * across + 1.3 * wrongWay;
                if (score > best) { best = score; route = (x, y, wrongWay); }
            }
            return route;
        }

        private static double FeintIntent(PS h, double wrongWay)
        {
            double skill = (2 * h.A.Fm(Attr.Dribbling) + h.A.Fm(Attr.Flair) + h.A.Fm(Attr.Agility)) / 80.0;
            double role = h.WideAtt ? 1.18 : h.Row >= 3 ? 0.68 : h.Row == 2 ? 0.90 : 1;
            return Clamp((0.04 + 0.19 * skill) * role * (0.6 + 0.8 * h.Own.D.Dribble)
                * (1 + 0.42 * wrongWay) * (1 - 0.42 * Tire(h)), 0, 0.55);
        }

        // Bire bir hareketler ana seçimden önce denenir. Karar becerisi eşleşmenin
        // deneme sıklığına etkisini belirler, kazanma kurasına ikinci kez eklenmez.
        private static double DuelIntent(PS h, double intent, double win, double usual)
        {
            double reading = DecisionReading(h);
            return Clamp(intent * (1 + reading * Clamp(win - usual, -0.45, 0.45)), 0, 1);
        }

        // Sert kesim farklı becerilerin aynı sonuca yığılmasına yol açıyordu.
        // Son sekiz yüzde puanında eğim kesintisiz azalır, ayardaki tavan aşılmaz.
        public Action<double> OnDribbleEstimate;
        private double DribbleChance(double chance)
        {
            OnDribbleEstimate?.Invoke(chance);
            return CapDribble(chance, _c.MatchDribbleWinMax);
        }

        private static double CapDribble(double chance, double limit)
        {
            limit = Clamp(limit, 0, 1);
            double width = Math.Min(0.08, Math.Min(limit, 1 - limit));
            double excess = chance - (limit - width);
            if (width <= 0 || excess <= 0) return Math.Min(chance, limit);
            return limit - width * DMath.Exp(-excess / width);
        }

        /// <summary>Bir adım içinde iki oyuncunun birbirine en çok yaklaştığı uzaklık (adım başı X0 / Y0 → adım sonu X / Y, doğrusal).</summary>
        private static double SweptGap(PS h, PS d)
        {
            double rx0 = d.X0 - h.X0, ry0 = d.Y0 - h.Y0, vx = (d.X - h.X) - rx0, vy = (d.Y - h.Y) - ry0, vv = vx * vx + vy * vy;
            double u = vv < 1e-9 ? 1 : Clamp(-(rx0 * vx + ry0 * vy) / vv, 0, 1);
            return Dist(rx0 + u * vx, ry0 + u * vy, 0, 0);
        }

        /// <summary>Savunmacı adımın başında topla koşan oyuncunun önünde miydi: şimdiki ya da bir önceki adımdaki koşu yönüne (yumuşatılmış hızdan geri çözülür) göre, yönle arası MatchTackleInPathCos'tan dar.</summary>
        private bool WasInFront(PS h, PS d, double speed)
        {
            double rx = d.X0 - h.X0, ry = d.Y0 - h.Y0, rl = Math.Max(0.1, Math.Sqrt(rx * rx + ry * ry)), c = _c.MatchTackleInPathCos;
            if (rx * h.VX + ry * h.VY > c * speed * rl) return true;
            double px = (h.SVX - 0.55 * h.VX) / 0.45, py = (h.SVY - 0.55 * h.VY) / 0.45, pl = Math.Sqrt(px * px + py * py);
            return pl > 2.0 && rx * px + ry * py > c * pl * rl;
        }

        /// <summary>KARŞIDAN ÇALIMIN TAVANI (MatchHeadOn): çalım becerisi (2 × Dribbling + Flair + Agility) / 4, [3] ve altında [1], [4] ve üstünde [2] (arada doğrusal); MatchDribbleWinMax'ı aşmaz.</summary>
        private double HeadOnCap(PS h)
        {
            var ho = _c.MatchHeadOn;
            double skill = (2 * h.A.Fm(Attr.Dribbling) + h.A.Fm(Attr.Flair) + h.A.Fm(Attr.Agility)) / 4.0;
            double k = Clamp((skill - ho[3]) / Math.Max(0.1, ho[4] - ho[3]), 0, 1);
            return Math.Min(_c.MatchDribbleWinMax, ho[1] + (ho[2] - ho[1]) * k);
        }

        private double HeadOnChance(PS h, double chance)
        {
            OnDribbleEstimate?.Invoke(chance);
            return CapDribble(chance, HeadOnCap(h));
        }

        private bool TryFeint(PS h, TS t, TS opp, double hx, double hy)
        {
            if (!h.Carrying || h.Gk || h.MustPass || _restart != Restart.None || _tm < h.FeintCd || hx < 40) return false;
            double hv = Math.Sqrt(h.VX * h.VX + h.VY * h.VY); if (hv < 2.0) return false;
            PS ch = null; double bd = 2.6;
            foreach (var o in opp.Pitch)
            {
                if (o.Gk || _tm < o.BeatenUntil) continue;
                double d = Dist(o, h); if (d >= bd) continue;
                double along = ((o.X - h.X) * h.VX + (o.Y - h.Y) * h.VY) / (hv * Math.Max(0.1, d));   // koşu yönünde rakibin yeri: önde (> 0,7) ise çalım değil ikili mücadele / karar
                if (along < -0.65 && (o.VX * h.VX + o.VY * h.VY) <= hv * hv) continue;
                bd = d; ch = o;
            }
            if (ch == null) return false;
            var exit = FeintRoute(h, ch, opp, hv);
            if (exit.x == 0) return false;
            h.FeintCd = _tm + 1.2 + 0.8 * Tire(h);
            double A = Eff(h, 0.60 * h.Comp[(int)Comp.Carry] + 0.18 * h.A.Fm(Attr.Balance)
                + 0.12 * h.A.Fm(Attr.Agility) + 0.10 * h.A.Fm(Attr.Flair));
            double Dd = Eff(ch, 0.78 * DuelSkill(ch) + 0.22 * ch.A.Fm(Attr.Anticipation));
            A += 2.6 * exit.wrongWay - 3.5 * RecoveryLoad(h);
            // karşıdaki rakibe yön kırma da karşıdan çalımdır (MatchHeadOn): ek zorluk ve beceri tavanı
            var ho = _c.MatchHeadOn; bool frontF = ho != null && ho.Length >= 6 && ho[0] >= 0
                && (((ch.X - h.X) * h.VX + (ch.Y - h.Y) * h.VY) > _c.MatchTackleInPathCos * hv * Math.Max(0.1, bd)
                    || WasInFront(h, ch, hv));
            double rawWin = MatchRatings.Logistic(MatchRatings.Logit(0.50) + _c.MatchDuelSlope * (A - Dd) + _c.MatchDribbleBias - (frontF ? ho[0] : 0));
            double pWin = frontF ? HeadOnChance(h, rawWin) : DribbleChance(rawWin);
            double intent = DuelIntent(h, FeintIntent(h, exit.wrongWay), pWin, 0.50) * KnockPastUrge(h, ch, opp, exit.x, exit.y, hv);   // topu rakibin arkasına atıp koşma alışkanlığı
            if (Rnd() > Math.Min(0.55, intent)) return false;
            OnSkillSample?.Invoke(h.P.Id, "Balance", pWin);
            bool win = Rnd() < pWin;
            if (Diag && hx > 52.5) { DbgWidth[h.Team, 10]++; if (win) DbgWidth[h.Team, 11]++; }
            if (Diag) { DbgDrib[h.Team, 2]++; DbgP(h, 9); if (win) { DbgDrib[h.Team, 3]++; DbgP(h, 10); _dribWinAt = _tm; _dribWinTeam = h.Team; } }
            var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
            MatchEvent duel;
            if (win)
            {
                ErrorReaction(ch, h.X, h.Y, false);
                ch.BeatenUntil = _tm + StumbleTime(ch, h, 0.85 + 0.35 * exit.wrongWay); StartPursuit(ch, h); ch.FeintBeatenAt = _tm; h.BeatN++; h.LastChallenge = _tm; _passFront.Remove(ch);
                // yön kırma: açık koridorlardan kaleye en yakın olanı (CarryPoint zaten kaleye yönelimi ödüllendirir), 8 m kararlı sürüş
                h.TX = exit.x; h.TY = exit.y; h.NextDecision = _tm + 1.2; h.Carrying = true; h.Committed = true;
                duel = CleanDuel(h, ch, false, phase, lane, _chain != null && _chain.Highlight >= 1 ? $"{Surname(h.P.Name)} skips past {Surname(ch.P.Name)}" : "");
            }
            else
            {
                CreditCover(ch, h);
                if (Diag) DbgTempo[h.Team, 2]++;
                h.BeatenUntil = _tm + 1.0; h.TackleCd = _tm + 3.0;
                duel = CleanDuel(h, ch, true, phase, lane, _chain != null && _chain.Highlight >= 1 ? $"{Surname(ch.P.Name)} reads the feint and takes the ball off {Surname(h.P.Name)}" : "");
                { var sq = Squirt(); DefenderWon(ch, Range(_c.MatchTackleKeep, 0.5), sq.vx, sq.vy, 7); }
            }
            // Uzakta yapılan yön aldatması veya kalecinin yanından geçiş tek başına temas değildir.
            if (h.BlockedBy == ch || bd <= BodyGap)
                CheckContact(RecordContact(duel, h, ch, false));
            return true;
        }

        /// <summary>KALECİYİ ÇALIMLAMA (karar): kaleciyle karşı karşıya kalan oyuncu (IsOneOnOne), kaleci önünde ve MatchOneOnOneShootDist'in üst sınırı içindeyken, sahiplikte bir kez, MatchRoundTry aralığında
        /// (Dribbling + Flair 8 → alt uç, 18 → üst uç; çalım talimatı ×0,6–1,4) kaleciyi geçmeyi dener. Düello: sürüş bileşiği − kalecinin kurtarış bileşiği, eşitte MatchRoundBase (MatchDuelSlope).
        /// Kazanırsa kaleci 2 sn geçilmiş sayılır, oyuncu kalecinin yanından (kendi tarafına 3 m, kaleciyi 1,5 m geçerek) kararlı sürer ve sonraki kararında boş kaleye vurur (RoundedUntil — Shoot:
        /// isabet MatchRoundFinish); kaybederse kaleci topu ayağından alır. İkili mücadele olayı yazılır (ekranda iki daire vurgulanır).</summary>
        private bool TryRoundKeeper(PS h, TS t, TS opp, double hx, double hy)
        {
            if (h.Gk || h.MustPass || _restart != Restart.None || _tm < h.RoundCd || hx <= 84) return false;
            var gk = opp.Gk; if (gk == null || !KeeperReady(gk)) return false;
            var rs = _c.MatchOneOnOneShootDist; double reach = rs != null && rs.Length > 0 ? rs[rs.Length - 1] : 9;
            double gd = Dist(gk, h), gkx = Gx(h.Team, gk.X), gky = Gy(h.Team, gk.Y);
            if (gkx <= hx + 1.0 || gd > reach || gd < 2.0) return false;   // kaleci önünde ve menzilde (dibindeyse çalım için geç: şut)
            if (!IsOneOnOne(h, hx, Dist(hx, hy, L, 34))) return false;
            h.RoundCd = _tm + 20.0;
            double skill = (h.A.Fm(Attr.Dribbling) + h.A.Fm(Attr.Flair)) / 2.0;
            double pTry = LerpC(_c.MatchRoundTry, new[] { 8.0, 18.0 }, skill, 0) * (0.6 + 0.8 * t.D.Dribble);
            double A = Eff(h, h.Comp[(int)Comp.Carry]), G = Eff(gk, gk.Comp[(int)Comp.GkStop]);
            double usual = Clamp(_c.MatchRoundBase, 0.05, 0.95);
            double pWin = MatchRatings.Logistic(MatchRatings.Logit(usual) + _c.MatchDuelSlope * (A - G));
            if (Rnd() > DuelIntent(h, pTry, pWin, usual)) return false;
            bool win = Rnd() < pWin;
            _duelA = h.P.Id; _duelB = gk.P.Id;
            var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
            if (_chain != null) _chain.Highlight = Math.Max(_chain.Highlight, 3);   // kaleciyle bire bir hamle her zaman haylayt
            if (win)
            {
                gk.BeatenUntil = _tm + 2.0;
                double side = Math.Abs(hy - gky) < 0.3 ? (Rnd() < 0.5 ? 1 : -1) : hy > gky ? 1 : -1;   // kalecinin hangi yanındaysa o yandan geçer
                double nx = Clamp(gkx + 1.5, hx + 1.0, L - 2.5), ny = Clamp(gky + side * 3.0, 34 - 10, 34 + 10);
                h.TX = Gx(h.Team, nx); h.TY = Gy(h.Team, ny); h.Carrying = true; h.Committed = true; h.BurstUntil = _tm + 1.0;
                h.NextDecision = _tm + Clamp(Dist(hx, hy, nx, ny) / 6.5, 0.5, 1.0); h.RoundedUntil = h.NextDecision + 1.5;
                CleanDuel(h, gk, false, phase, lane, $"{Surname(h.P.Name)} rounds {Surname(gk.P.Name)}!", 0.05, 0.03);
            }
            else
            {
                Bump(gk, 0.10); Bump(h, -0.15);
                h.BeatenUntil = _tm + 1.0; h.TackleCd = _tm + 3.0;
                CleanDuel(h, gk, true, phase, lane, $"{Surname(h.P.Name)} tries to go round {Surname(gk.P.Name)} — the keeper smothers the ball", 0.10, 0.05);
                _intercept = gk.P.Id; Gain(gk, true);
            }
            return true;
        }

        /// <summary>Taşıma koridoru: beş açıda (±56°) önce 7 m'lik koridor ölçülür; koridor açıksa koşu uzar (alan 1 → 14 m: uzun sürüş), kapalıysa kısa kalır.</summary>
        private (double x, double y, double space) CarryPoint(PS h, TS opp)
        {
            int ti = h.Team; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            double best = double.NegativeInfinity, bx = hx, by = hy, bestSpace = 0;
            for (int i = -2; i <= 2; i++)
            {
                double angle = i * 28 * Math.PI / 180, cx = Clamp(hx + DMath.Cos(angle) * 7, 2, L - 2), cy = Clamp(hy + DMath.Sin(angle) * 7, 2, W - 2);
                if (Dist(hx, hy, cx, cy) < 2) continue;   // çizgide yerinde koşma seçeneği oluşmasın
                double room = 8;
                foreach (var o in opp.Pitch)
                {
                    double ox = Gx(ti, o.X), oy = Gy(ti, o.Y);
                    // Arkada kalan rakip yolu kapatmaz; yolun başındaki ve sonundaki rakipler hesaba katılır.
                    if (ox < hx - 1.0) continue;
                    room = Math.Min(room, SegDist(ox, oy, hx, hy, cx, cy));
                }
                double space = Clamp((room - 1.0) / 3.5, 0, 1);   // 1 m'de kapalı, 4,5 m'de tam açık
                // kaleye yönelim: son üçlükte (60 m+) açık koridor kaleye bakıyorsa primli — kanattaki sürücü yanında engel yokken dümdüz çizgi dibine koşmaz, içeri kırıp kaleye yönelir
                double gdx = L - hx, gdy = 34 - hy, gdl = Math.Sqrt(gdx * gdx + gdy * gdy), align = gdl < 1 ? 0 : (DMath.Cos(angle) * gdx + DMath.Sin(angle) * gdy) / gdl;
                // içeri kırma: kanat hücumcusu son üçlükte (66–94 m), kenardayken (orta çizgiye 10 m+) içeri (orta çizgiye doğru) giden koridora prim — koridor yarı açıksa bile çizgi dibine inmek yerine yarı alana kırar, oradan şut (§11.5 içeri kırma şutu);
                // koridor kapalıysa (alan < 0,3) prim erir, kanat çizgi boyunca sürer. Ölçü: kanatların son üçlük kararlarının %75'i kenarda, %18'i yarı alandaydı; kanat maçta 1–2 şut atıyordu (gerçek 3–4)
                double inward = h.WideAtt && hx > 66 && hx < 94 && Math.Abs(hy - 34) > 10 ? 0.40 * Math.Max(0, DMath.Sin(angle) * (hy < 34 ? 1 : -1)) * (0.4 + 0.6 * space) : 0;
                double score = space + 0.12 * (cx - hx) / 7 - 0.03 * Math.Abs(i) + (hx > 60 ? 0.22 : 0.06) * Math.Max(0, align) * space + inward
                    + LaneHabit(h, hy, cy, i) * space;   // top sürme koridoru alışkanlığı (sol / sağ / orta)
                if (score > best)
                {
                    // açık koridorda koşu uzar: 7 m'nin ötesi de boşsa 14 m'ye kadar (uzun sürüş)
                    double len = 7;
                    if (space > 0.45)
                    {
                        double fx = Clamp(hx + DMath.Cos(angle) * 14, 2, L - 2), fy = Clamp(hy + DMath.Sin(angle) * 14, 2, W - 2), room2 = 8;
                        foreach (var o in opp.Pitch) { double ox = Gx(ti, o.X), oy = Gy(ti, o.Y); if (ox < hx - 1.0) continue; room2 = Math.Min(room2, SegDist(ox, oy, cx, cy, fx, fy)); }
                        len = room2 > 4 ? 14 : room2 > 2.5 ? 10 : 7;
                    }
                    best = score; bx = Clamp(hx + DMath.Cos(angle) * len, 2, L - 2); by = Clamp(hy + DMath.Sin(angle) * len, 2, W - 2); bestSpace = space;
                }
            }
            return (bx, by, bestSpace);
        }

        /// <summary>Topla hareketi sürdürecek güvenli yön (her yöne sekiz aday, 4 m): rakiplerden uzak, geriye de olur; ileri hafif primli. Topu tutan hiçbir zaman dikilmez.
        /// KONTROLDE YÖN (karar, MatchTouchForward; allowForward = false, saha oyuncusu): ilk dokunuşta (firstTouch; [3] = 1 ise karar beklerken de) ileri yönler, yolun [0] m içinde rakip yoksa açılır — baskısız oyuncu yana değil ileri yürür.
        /// Yön puanına [1] × cos eklenir (ileri > yan > geri), eşit yönlerde sahanın içi çizgiye yeğlenir (orta eksene uzaklığın metresi başına −[2]). [1] = [2] = 0 iken eşit kalan yönlerden hep ilki (takımın sağı) seçilir.</summary>
        private (double x, double y) SafeDrift(PS h, TS opp, double len, double forwardBias = 0.3, bool allowForward = true, bool firstTouch = false)
        {
            int ti = h.Team; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            var tf = _c.MatchTouchForward; bool control = !allowForward && !h.Gk && tf != null && tf.Length >= 4;
            bool touch = control && tf[0] > 0 && (firstTouch || tf[3] > 0);
            double best = double.NegativeInfinity, bx = hx + 1, by = hy;
            for (int k = 0; k < 8; k++)
            {
                double angle = k * Math.PI / 4, cx = Clamp(hx + DMath.Cos(angle) * len, 2, L - 2), cy = Clamp(hy + DMath.Sin(angle) * len, 2, W - 2);
                if (Dist(hx, hy, cx, cy) < 1.5) continue;
                if (!allowForward && !touch && DMath.Cos(angle) > 0.5) continue;   // ileri yönler kapalı (yana / geriye kontrol)
                double room = 9, mate = 9;
                foreach (var o in opp.Pitch) room = Math.Min(room, SegDist(o.X, o.Y, Gx(ti, hx), Gy(ti, hy), Gx(ti, cx), Gy(ti, cy)));
                foreach (var q in _t[ti].Pitch) if (q != h) mate = Math.Min(mate, Dist(q.X, q.Y, Gx(ti, cx), Gy(ti, cy)));
                if (touch && DMath.Cos(angle) > 0.5 && room < tf[0]) continue;   // ileri yol açık değil: yana / geriye
                double score = Math.Min(room, 6) + forwardBias * DMath.Cos(angle) - (cx < 8 ? 3 : 0) - Math.Max(0, 5 - mate) * 0.8;   // yön serbest (ileri hafif primli), kendi kale önüne geri sürme yok, takım arkadaşının dibine sürüklenme yok
                if (control) score += tf[1] * DMath.Cos(angle) - tf[2] * Math.Abs(cy - 34);
                if (score > best) { best = score; bx = cx; by = cy; }
            }
            return (bx, by);
        }

        // =====================================================================
        // Top sürerken rakibi geçme ve denge
        // =====================================================================
        private PS _runRecv;   // koşusunun yoluna pas verilen alıcı (Pass): topla aynı anda varır ve alınca koşusunu sürdürür; topu alınca / yeni pasta sıfırlanır
        private PS _passH; private readonly List<PS> _passFront = new List<PS>();
        /// <summary>YAKINDAN GEÇİLEN RAKİP (her adım, top ayaktayken): topu tutanın önünde (takım bakışıyla 0,3 m+ ileride) ve MatchPassedNear (3 m) içinde görülen rakip, sonra 1 m+ geride kalırsa "geçilmiş" sayılır —
        /// mücadele olsun olmasın (yanından koşup geçmek de): BeatN gözlem sayacı artar. Mücadeleyle geçilen rakip orada sayılır, listeden çıkar (iki kez sayılmaz). Kaleci sayılmaz.
        /// Liste sahiplikle başlar (Gain: _passH = null). Kura kullanmaz.</summary>
        private void TrackPassed(PS h)
        {
            if (_passH != h) { _passH = h; _passFront.Clear(); }
            double hx = Gx(h.Team, h.X), near = _c.MatchPassedNear; if (near <= 0) return;
            foreach (var o in _t[1 - h.Team].Pitch)
            {
                if (o.Gk) continue;
                double ox = Gx(h.Team, o.X);
                if (ox - hx > 0.3 && Dist(o, h) < near) { if (!_passFront.Contains(o)) _passFront.Add(o); }
                else if (hx - ox > 1.0 && _passFront.Remove(o))
                {
                    h.BeatN++;
                    if (o.Pressing && Dist(o, h) < near + 2)
                        OpenTransition(h, o, h.X, h.Y, false, 4);
                }
            }
        }

        // Topu vücuduyla saklayan oyuncu hızından çok dengesine ve gücüne dayanır.
        private static double ShieldCarry(PS h, PS d, double speed)
        {
            double carry = h.Comp[(int)Comp.Carry], gap = Dist(h, d);
            double facing = Math.Sqrt(h.FaceX * h.FaceX + h.FaceY * h.FaceY);
            if (gap < 0.01 || gap >= 1.85 || facing < 0.1) return carry;
            double front = ((d.X - h.X) * h.FaceX + (d.Y - h.Y) * h.FaceY) / (gap * facing);
            double weight = Clamp((1.85 - gap) / 0.8, 0, 1) * Clamp(0.23 - 0.25 * front, 0, 0.42)
                * (1 - 0.55 * Clamp((speed - 2) / 4, 0, 1));
            double protection = 0.6 * h.A.Fm(Attr.Balance) + 0.4 * h.A.Fm(Attr.Strength);
            return carry + weight * (protection - carry);
        }

        private static double StumbleTime(PS loser, PS winner, double seconds)
        {
            double contact = Clamp((2.0 - Dist(loser, winner)) / 0.9, 0, 1);
            return seconds * (1 + contact * 0.018 * (12 - loser.A.Fm(Attr.Balance)));
        }
    }
}
