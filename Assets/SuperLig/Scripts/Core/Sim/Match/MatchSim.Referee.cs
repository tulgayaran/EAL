using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // Başlangıç konumları pas anında sabitlenir. Düdük ve vuruş yeri ise
        // oyuncunun topa ya da rakibe fiilen müdahale ettiği anda belirlenir.
        private readonly List<(PS player, double x, double y)> _offFrame =
            new List<(PS, double, double)>(22);
        private (double x, double y, double time) _offBall;
        private readonly List<(PS player, double margin)> _offPositions =
            new List<(PS, double)>(11);
        private PS _offP; private double _offX, _offY, _offMargin;
        /// <summary>BAYRAK HEMEN KALKAR — karar (MatchOffsideFlagDelay): pasın adresi pas anında ofsayttaysa yardımcı hakem top oyuncuya ulaşmasını beklemez; pastan MatchOffsideFlagDelay sn sonra (_offFlagAt),
        /// top hâlâ ona gidiyorsa ve pasın düşeceği yere ondan yakın rakip yoksa düdük çalar (oyuncular pas anındaki yerlerindedir: karar görülür). Rakip daha yakınsa beklenir: oyuncu topa dokunursa çalınır,
        /// rakip alırsa oyun sürer. Geç bayrak kurası o anda çekilir (_offLateOk: bayrak kalkmadı, top oyuncuya ulaşınca atak sürer). 0: bayrak top oyuncuya ulaşınca kalkar.</summary>
        private double _offFlagAt = -1; private PS _offLateOk;
        /// <summary>Geç bayrak: ofsayttaki oyuncu topu gol bölgesinde aldıysa bayrak hemen kalkmayabilir (LateRoll) — oyuncu topu alır ve atak sürer (_lateP, serbest vuruş noktası, pay, bitiş saati).
        /// Atak golle biterse top ağlara gider, sonra düdük: GOL İPTAL (_offGoal: iptal edilecek gol uçuşta / ağda; _offGoalAt: düdük saati). Top başka türlü ölürse ya da süre dolarsa ofsayt o zaman çalınır;
        /// rakip topu kaparsa oyun sürer.</summary>
        private bool _offGoal; private PS _lateP; private double _lateX, _lateY, _lateMargin, _lateUntil, _offGoalAt = -1;
        /// <summary>Kale vuruşunu kullanacak oyuncu (ExecuteRestart yazar): onun vuruşunda ofsayt aranmaz (kural: kale vuruşundan ofsayt olmaz). Vuruşla ya da top başkasına geçince düşer.</summary>
        private PS _gkKick;
        /// <summary>Ölçü: pas anında ofsaytta yakalanan alıcı sayısı (takım başına) — bir kısmı düdüğe dönmez (top ona ulaşmaz).</summary>
        public int[] OffsideFlagged { get; } = new int[2];

        /// <summary>Ev sahibinin stad doluluğu 0–1 (hakem eğilimi: dolu statta ev sahibine daha az, konuğa daha çok sarı).</summary>
        private bool _derby;
        private double HomeFill => _t[0].In.Home ? Clamp(_t[0].In.Crowd, 0, 1) : 0;

        private double OffsideLine(int team)
        {
            double first = -1, second = -1;
            foreach (var p in _t[1 - team].Pitch)
            {
                double x = Gx(team, p.X);
                if (x > first) { second = first; first = x; } else if (x > second) second = x;
            }
            return second >= 0 ? second : first >= 0 ? first : L;
        }

        // Karar, pasın çıkış noktasına ve o andaki gerçek oyuncu konumlarına dayanır.
        // Yalnızca aday işaretlenir. Topa katılım ve geç bayrak Gain / FlightResolve'da değerlendirilir.
        private void MarkOffside(PS h, PS m)
        {
            ClearOffside();
            bool goalKick = _gkKick == h;
            _gkKick = null;
            if (goalKick || _lateP != null) return;
            _offBall = (_b.X, _b.Y, _tm);
            foreach (var q in h.Own.Pitch) _offFrame.Add((q, q.X, q.Y));
            double last = -1, second = -1;
            foreach (var q in _t[1 - h.Team].Pitch)
            {
                _offFrame.Add((q, q.X, q.Y));
                double x = Gx(h.Team, q.X);
                if (x > last) { second = last; last = x; }
                else if (x > second) second = x;
            }
            double line = Math.Max(L / 2, Math.Max(Gx(h.Team, _offBall.x), second >= 0 ? second : last >= 0 ? last : L));
            if (Diag && m != null)
            {
                double delta = Gx(h.Team, m.X) - line;
                DbgOne[10]++; DbgOne[11] += delta; if (delta > -2) DbgOne[12]++;
            }
            // Pasın hedefi değişebilir. Pasif oyuncu yalnızca oyuna katılırsa cezalandırılır.
            foreach (var at in _offFrame)
            {
                var q = at.player;
                if (q.Team != h.Team) break;
                if (q == h) continue;
                double margin = Gx(h.Team, at.x) - line;
                if (margin <= 1e-6) continue;
                _offPositions.Add((q, margin));
                if (q != m) continue;
                if (Diag) DbgOne[13]++;
                OffsideFlagged[h.Team]++;
                _offP = q; _offX = q.X; _offY = q.Y; _offMargin = margin;
                if (_c.MatchOffsideFlagDelay > 0) _offFlagAt = _tm + _c.MatchOffsideFlagDelay;
            }
        }

        private void ClearOffside()
        {
            _offFrame.Clear();
            _offPositions.Clear();
            _offP = null; _offFlagAt = -1; _offLateOk = null;
        }

        // Uzak ve okunabilir pası oynama fırsatı varsa hatalı bir uzaklaştırma
        // da yeni faz başlatır. Yakın çarpma, uzanma ve kurtarış başlatmaz.
        private void DefenderContact(PS d, double elapsed, double reach)
        {
            if (_offPositions.Count == 0 || d.Team == _offPositions[0].player.Team ||
                _b.IsShot || _tm < d.DuelUntil || _tm < d.BeatenUntil || reach > 1.55) return;
            elapsed = Math.Min(elapsed, _tm - _offBall.time);
            double distance = Dist(_offBall.x, _offBall.y, _b.X, _b.Y);
            double speed = distance / Math.Max(0.01, elapsed);
            double read = (d.A.Fm(Attr.Anticipation) + d.A.Fm(Attr.Decisions)) / 40.0;
            double need = 0.62 - 0.22 * read + 0.18 * Clamp(speed / 22, 0, 1)
                + 0.22 * Clamp(reach - 0.7, 0, 1) + (_b.Lofted || _b.Chip || _b.Z > 0.8 ? 0.30 : 0);
            if (elapsed >= need && distance >= 4) ClearOffside();
        }

        private bool OffsideChallenge(PS opponent)
        {
            if (opponent == null || _offPositions.Count == 0 || _b.Z > 1.6 ||
                Dist(opponent.X, opponent.Y, _b.X, _b.Y) > 1.6) return false;
            foreach (var at in _offPositions)
            {
                var q = at.player;
                if (!q.OnPitch || q.Team == opponent.Team || Dist(q, opponent) > 1.7 ||
                    Dist(q.X, q.Y, _b.X, _b.Y) > 1.45) continue;
                double approach = q.VX * (_b.X - q.X) + q.VY * (_b.Y - q.Y);
                if (q == _b.Receiver || q.Chase || approach > 0.4) return OffsideInvolvement(q, false);
            }
            return false;
        }

        private bool ScreensKeeper(PS keeper)
        {
            if (keeper == null || !KeeperReady(keeper) || _offPositions.Count == 0) return false;
            double dx = _offBall.x - keeper.X, dy = _offBall.y - keeper.Y;
            double length = Math.Max(0.1, Math.Sqrt(dx * dx + dy * dy));
            foreach (var at in _offPositions)
            {
                var q = at.player;
                double x = q.X - keeper.X, y = q.Y - keeper.Y;
                double ahead = (x * dx + y * dy) / length;
                if (ahead > 0 && ahead < Math.Min(3, length - 0.5) &&
                    Math.Abs(x * dy - y * dx) < 0.32 * length)
                    return OffsideInvolvement(q, false);
            }
            return false;
        }

        private bool OffsideTouch(PS p) => OffsideInvolvement(p, true);

        private bool OffsideInvolvement(PS p, bool allowDelay)
        {
            foreach (var at in _offPositions)
            {
                if (at.player != p) continue;
                if (_offP != p) OffsideFlagged[p.Team]++;
                _offP = p; _offX = p.X; _offY = p.Y; _offMargin = at.margin;
                if (!allowDelay || !(p == _offLateOk || LateRoll(p))) { OffsideCall(); return true; }
                LateStart();
                break;
            }
            return false;
        }

        /// <summary>Ofsayt düdüğü: işaretli alıcı topla buluştu (bayrak hemen kalkar). Olay ve rakibe, alıcının pas anındaki yerinden serbest vuruş.</summary>
        private void OffsideCall()
        {
            var m = _offP; ClearOffside(); if (m == null) return;
            OffsideWhistle(m, _offX, _offY, _offMargin, false);
        }

        /// <summary>Bayrak geç mi kalkacak: ofsayttaki oyuncu topla gol bölgesinde (rakip kaleye MatchOffsideLateZone m içinde) buluştuysa %MatchOffsideLatePct — yardımcı hakem atağın sonunu bekler; daha geride hemen çalınır.</summary>
        private bool LateRoll(PS p) => Gx(p.Team, p.X) > L - _c.MatchOffsideLateZone && Rnd() < _c.MatchOffsideLatePct / 100.0;

        /// <summary>Geç bayrak başlar: ofsayttaki oyuncu topu aldı, bayrak kalkmadı — atak MatchOffsideLateSeconds sn'ye kadar sürer (gol olursa iptal; top ölürse ya da süre dolarsa ofsayt; rakip kaparsa oyun sürer).</summary>
        private void LateStart()
        {
            _lateP = _offP; _lateX = _offX; _lateY = _offY; _lateMargin = _offMargin; _lateUntil = _tm + Math.Max(1.0, _c.MatchOffsideLateSeconds); ClearOffside();
        }

        /// <summary>Geç bayrağın düdüğü: goal = top ağlardaydı (gol iptal).</summary>
        private void LateCall(bool goal)
        {
            var m = _lateP; _lateP = null; _offGoal = false; _offGoalAt = -1;
            if (goal) _scorer = null;   // sevinç yarıda kalır
            if (m == null) { if (goal && _lastShotTeam >= 0) SetRestart(Restart.GoalKick, 1 - _lastShotTeam, Gx(1 - _lastShotTeam, 5.5), 34, 4.0); return; }   // güvence: top ağda kalmaz
            OffsideWhistle(m, _lateX, _lateY, _lateMargin, goal);
        }

        /// <summary>Her adım: adresi ofsaytta olan pasın bayrağı (MatchOffsideFlagDelay) — süre dolduysa ve top hâlâ o oyuncuya gidiyorsa: pasın düşeceği yere ondan yakın rakip yoksa düdük (ya da geç bayrak
        /// kurası tutarsa bayrak iner, atak sürer); rakip daha yakınsa beklenir (dokunursa çalınır).</summary>
        private void EarlyOffsideTick()
        {
            if (_offFlagAt < 0 || _tm < _offFlagAt) return;
            _offFlagAt = -1;
            var p = _offP;
            if (p == null || !p.OnPitch || _b.State != BallState.Flight || _b.IsShot || _b.Receiver != p) return;
            double own = Dist(p.X, p.Y, _b.FX1, _b.FY1);
            foreach (var q in _t[1 - p.Team].Pitch) if (Dist(q.X, q.Y, _b.FX1, _b.FY1) < own) return;   // rakip topa daha yakın: bekle ve gör
            if (LateRoll(p)) { _offLateOk = p; return; }
            _offX = p.X; _offY = p.Y;
            OffsideCall();
        }

        /// <summary>Her adım: iptal edilecek gol ağdaysa düdük saatini bekler (top ağa girdikten 1,5 sn sonra); geç bayrağın süresi dolduysa (şut uçuşta değilken) ofsaytı çalar.</summary>
        private void LateOffsideTick()
        {
            if (_offGoalAt >= 0) { if (_tm >= _offGoalAt) LateCall(true); return; }
            if (_lateP == null || _offGoal) return;
            if (_tm >= _lateUntil && !(_b.State == BallState.Flight && _b.IsShot) && _b.State != BallState.Dead) LateCall(false);
        }

        /// <summary>Ofsayt olayı (Offside: takım = ofsayta düşen, oyuncu = alıcı, öteki = pası veren — biliniyorsa; Margin = hattın ötesindeki pay; Success = gol iptal edildi) ve rakibin serbest vuruşu.</summary>
        private void OffsideWhistle(PS m, double x, double y, double margin, bool goal)
        {
            _t[m.Team].Stats.Offsides++;
            Emit(MatchEventType.Offside, m.Team, lane: LaneOf(m.Team, y), phase: PhaseOf(m.Team, x), player: m.P.Id, other: !goal && _b.Passer != null && _b.Passer.Team == m.Team && _b.Passer != m ? _b.Passer.P.Id : -1, success: goal,
                text: goal ? $"Goal disallowed — offside: {Surname(m.P.Name)}" : $"Offside: {Surname(m.P.Name)}");
            _r.Events[_r.Events.Count - 1].Margin = margin;
            SetRestart(Restart.FreeKick, 1 - m.Team, x, y, 3.0);
            _indirect = true;
        }

        /// <summary>Müdahale talimatının faul çarpanı: Standard (düğme 0,5) 1; Stay on feet (0,1) MatchFoulStayFeet, Get stuck in (0,9) MatchFoulStuckIn — arası doğrusal (bağırışın kaydırdığı düğme de).</summary>
        private double FoulInstr(double tackle) { double k = (tackle - 0.5) / 0.4; return k < 0 ? 1 + (1 - _c.MatchFoulStayFeet) * k : 1 + (_c.MatchFoulStuckIn - 1) * k; }

        // Arkadan kovalamayı saha ekseninden değil topu taşıyanın gidiş yönünden ölç.
        private static bool ChasingFromBehind(PS h, PS d, double speed) =>
            speed > 3 && (d.X - h.X) * h.VX + (d.Y - h.Y) * h.VY < -0.5 * speed;

        private static double ChallengeRisk(PS h, PS d)
        {
            double dx = h.X - d.X, dy = h.Y - d.Y;
            double approach = ((d.VX - h.VX) * dx + (d.VY - h.VY) * dy) / Math.Max(0.25, Dist(h, d));
            double closing = Clamp((approach - 1) / 7, 0, 1);
            double control = (2 * d.A.Fm(Attr.Tackling) + d.A.Fm(Attr.Decisions) + d.A.Fm(Attr.Anticipation)) / 80.0;
            return Clamp(0.16 + closing * (0.85 - 0.3 * control) + 0.21 * Tire(d) - 0.23 * control, 0, 1);
        }

        private double FoulChance(PS h, PS d, bool fromBehind, bool inBox, bool marker)
        {
            var def = d.Own;
            // Pres talimatı müdahale sayısını etkiler. Tek müdahalenin maliyeti yaklaşma hızına bağlı.
            double contact = 1 + _c.MatchFoulPressK * (ChallengeRisk(h, d) - 0.35);
            double marking = marker ? (1 + _c.MatchFoulMarkK * (def.D.Mark - 0.5))
                * (0.85 + 0.3 * (1 - d.A.Fm(Attr.Marking) / 20.0)) : 1.0;
            double anger = 1 + _c.MatchAngerFoulK * d.Anger * (d.Rec.Yellow >= 1 ? _c.MatchAngerBookedK : 1.0);
            return Clamp(_c.MatchFoulPct / 100.0 * (inBox ? _c.MatchBoxFoulK : 0.30)
                * (0.6 + 0.4 * d.A.Fm(Attr.Aggression) / 20.0) * (0.8 + 0.4 * d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0)
                * (fromBehind ? 1.6 * (1 - 0.14 * Personality(d, HiddenAttr.Sportsmanship)) : 1.0)
                * FoulInstr(def.D.Tackle) * contact * marking
                * (d.Rec.Yellow >= 1 ? _c.MatchFoulBookedK : 1.0) * def.ShFoul * anger, 0, 1);
        }

        private (double red, double yellow) CardChances(PS h, PS d, MatchPhase phase, bool fromBehind)
        {
            if (_tm < _cardFrom) return (0, 0);   // ilk dakikalarda (maçın kart eşiğinden önce) faul karta dönmez
            double danger = ChallengeRisk(h, d) + (fromBehind ? 0.38 : 0);
            if (d.Pressing && CounterActive(h.Team)) danger += 0.12;
            double scale = Clamp(0.2 + danger, 0, 1.45);
            double redK = _c.MatchPressFoulRedK + (1 - _c.MatchPressFoulRedK) * scale;
            double yellowK = _c.MatchPressFoulYellowK + (1 - _c.MatchPressFoulYellowK) * scale;
            double dirt = d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0;
            double red = _cardBoost * _c.MatchRedPct / 100.0 * (0.5 + dirt) * redK;
            double yellow = _cardBoost * _c.MatchYellowPct / 100.0 * (0.7 + 0.6 * dirt) * yellowK
                * (phase == MatchPhase.Create ? 1.3 : 1.0) * (d.Own.In.Home ? 1.0 - 0.06 * HomeFill : 1.0 + 0.06 * HomeFill)
                * (d.Rec.Yellow >= 1 ? _c.MatchYellowBookedK : 1.0)
                * (1 + _c.MatchAngerCardK * d.Anger * (d.Rec.Yellow >= 1 ? _c.MatchAngerBookedK : 1.0));
            return (red, yellow);
        }

        private void Foul(TS att, TS def, PS a, PS d, MatchPhase phase, Lane lane, bool fromBehind = false)
        {
            def.Stats.Tackles++; def.Stats.Fouls++; d.Rec.Fouls++; d.Rec.Points -= 0.02; if (Diag) DbgDrib[att.Index, 5]++;
            a.Anger = Math.Min(1, a.Anger + _c.MatchAngerFouled * (fromBehind ? 1.5 : 1.0) * a.AngerK);   // faul yiyen sinirlenir (MatchAngerFouled; arkadan ×1,5; Aggression'a göre)
            var foul = Emit(MatchEventType.Foul, def.Index, lane: lane, phase: phase, player: d.P.Id, other: a.P.Id, text: $"Foul by {Surname(d.P.Name)} on {Surname(a.P.Name)}");
            var impact = RecordContact(foul, a, d, fromBehind);
            bool pressFoul = Gx(att.Index, a.X) < L / 2; // Sadece eski bölgesel istatistik için.
            var (red, yellow) = CardChances(a, d, phase, fromBehind);
            if (Diag) { DbgCard[def.Index, 0] += red; DbgCard[def.Index, d.Rec.Yellow >= 1 ? 2 : 1] += yellow; if (pressFoul) DbgCard[def.Index, 3]++; if (d.Rec.Yellow >= 1) DbgCard[def.Index, 4]++; }   // tanı: kart olasılıklarının toplamı (beklenen doğrudan kırmızı, sarı, ikinci sarı), pres faulü ve sarı kartlının faulü sayısı
            double r = Rnd();
            if (r < red) SendOff(def, d, "Red card", true);
            else if (r < red + yellow)
            {
                if (d.Rec.Yellow >= 1) SendOff(def, d, "Second yellow — red card", false);
                else { d.Rec.Yellow++; def.Stats.Yellows++; d.Rec.Points -= 0.10; Bump(d, -0.20); d.Anger = Math.Min(1, d.Anger + _c.MatchAngerOnYellow * d.AngerK); Emit(MatchEventType.YellowCard, def.Index, player: d.P.Id, text: $"Yellow card: {Surname(d.P.Name)}"); }
            }
            // Karttan sonra, duran topun kullanıcısı ve yerleşimi seçilmeden önce.
            CheckContact(impact);
            double ax = Gx(att.Index, a.X), ay = Gy(att.Index, a.Y);
            if (ax > 88.5 && Math.Abs(ay - 34) < 20.16) { _penFouler = d; SetRestart(Restart.Penalty, att.Index, Gx(att.Index, 94), 34, 4.0); _penFouler = null; }   // penaltı: kurulum BeginPenalty'de (geç bayrak sürüyorsa SetRestart ofsayt çalar — penaltı verilmez)
            else SetRestart(Restart.FreeKick, att.Index, a.X, a.Y, 4.0);
        }

        /// <summary>Ayıklama (harness): takımın saha oyuncularından (ileriden geriye: forvet, kanat…) k tanesini hemen oyundan atar — eksik adamla oyun ölçümü.</summary>
        public void DebugSendOff(int team, int k)
        {
            var t = _t[team];
            foreach (var p in t.Pitch.Where(x => !x.Gk).OrderBy(x => x.Row).ThenBy(x => Math.Abs(x.Col - 2)).Take(k).ToList()) SendOff(t, p, "Red card (debug)", true);
        }

        private void SendOff(TS t, PS p, string label, bool straight)
        {
            if (!p.OnPitch || p.Rec.Red) return;
            p.Rec.Dismissal = straight ? DismissalKind.StraightRed : DismissalKind.SecondYellow;
            p.Rec.Red = true; t.Stats.Reds++; p.Rec.Points -= 0.60;
            p.OnPitch = false; p.Rec.OffTime = _tm;
            foreach (var q in t.Pitch) Bump(q, -0.15);   // on kişi kalmak takımın moralini düşürür
            Emit(MatchEventType.RedCard, t.Index, player: p.P.Id, text: $"{label}: {Surname(p.P.Name)} ({t.Men} men)", dismissal: p.Rec.Dismissal);
            if (p.Gk) ReplaceKeeper(t); else AiHole(t, p.Slot);
            RefreshWide(t); ResetSupport(t);
            RefreshMenDials();
        }
    }
}
