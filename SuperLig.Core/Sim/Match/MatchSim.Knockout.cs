using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // =====================================================================
        // Uzatma ve penaltı atışları (eleme berabere bitince; kural MatchTeamInput.Knockout)
        // =====================================================================
        /// <summary>Eleme berabere mi: bu maçın skoru + ilk ayağın golleri (tek maçta 0) iki takımda eşit (deplasman golü kuralı yok).</summary>
        private bool Level() => _r.HomeGoals + _ko.HomeCarry == _r.AwayGoals + _ko.AwayCarry;

        /// <summary>90 dakika berabere bitti, kural uzatmalı: ara düdüğü (oyunun 90+ dakikasına yazılır), ExtraTimeHalfMinutes dakikalık iki yarı + yarı başına ek süre (kura), sahadakilere ExtraTimeRest enerji,
        /// takımlara ExtraTimeSubs ek değişiklik ve ExtraTimeWindows ek duraklama (kullanılmamış haklar devreder; aradaki değişiklik duraklama sayılmaz). Ara bir SAHİPLİK SINIRIDIR (ExtraTimeChain —
        /// devre arası gibi: canlı ekran burada bekler, aranın komutları uzatma başlamadan uygulanır). Uzatmanın ilk yarısını ev sahibi başlatır (ekran aynalamaz: ev sahibi yine sağa hücum eder).</summary>
        private void StartExtraTime()
        {
            Emit(MatchEventType.ExtraTime, -1, text: $"End of normal time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}" + AggText() + " — extra time to follow");
            _period = 2; _r.EtStartSeconds = (int)_tm;
            int half = 60 * Math.Max(1, _c.ExtraTimeHalfMinutes);
            _etLen1 = half + 60 * RangeInt(_c.ExtraTimeAddedFirst); _etLen2 = half + 60 * RangeInt(_c.ExtraTimeAddedSecond);
            _etEnd1 = _tm + _etLen1; _r.TotalSeconds = (int)_tm + _etLen1 + _etLen2;
            foreach (var t in _t)
            {
                t.SubsLeft += Math.Max(0, _c.ExtraTimeSubs); t.WindowsLeft += Math.Max(0, _c.ExtraTimeWindows);
                foreach (var p in t.All) if (p.OnPitch) { p.Energy = Math.Min(p.Base, p.Energy + _c.ExtraTimeRest); LogEnergy(p); }
                t.ShoutAt = -1e9;   // arada yeniden konuşulur
            }
            _etChain = ++_chainNo; _halfKick = true;
            SetKickOff(0);
            _b.X = L / 2; _b.Y = W / 2; _deadPath.Clear();
        }

        /// <summary>Uzatmanın devre arası (bekleme yok): düdük, ikinci yarı ExtraTimeHalfMinutes + ek süre; deplasman başlatır, ekran aynalanır (takımlar yer değiştirir).</summary>
        private void EtHalfTime()
        {
            Emit(MatchEventType.EtHalfTime, -1, text: $"Half-time in extra time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
            _period = 3; _r.EtHalfSeconds = (int)_tm; _r.TotalSeconds = (int)_tm + _etLen2;
            EndChain(); _halfKick = true;
            SetKickOff(1);
            _b.X = L / 2; _b.Y = W / 2; _deadPath.Clear();
        }

        /// <summary>Rövanşta iki maçın toplamı (yorum satırı için): " (3-3 on aggregate)"; tek maçta boş.</summary>
        private string AggText() => _ko != null && _ko.SecondLeg ? $" ({_r.HomeGoals + _ko.HomeCarry}-{_r.AwayGoals + _ko.AwayCarry} on aggregate)" : "";

        /// <summary>Oyun bitti, eleme berabere: düdük, oyunun süreleri ve puanları kesinleşir (Finish — atışlar istatistiğe ve puana girmez), atışların sahiplik numarası açılır (ShootoutChain: menajerlerin
        /// atıcı sırası bununla damgalanır). Sahne bir sonraki adımda kurulur (ShootoutStep: önce sıra komutları uygulanır). Hangi kaleye atılacağı ve ilk atan takım kurayla.</summary>
        private void StartShootout()
        {
            Emit(MatchEventType.PenaltiesStart, -1, text: $"{(_period == 3 ? "End of extra time" : "Full-time")}: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}" + AggText() + " — it goes to penalties");
            _lastPlay = _period; _period = 4; _r.ShootoutSeconds = (int)_tm; _chain = null; _halfKick = false;
            Finish();
            _penChain = ++_chainNo; _soPhase = 0;
            _restart = Restart.None; _taker = null; _wasteFrom = _wasteUntil = -1; ClearOffside(); _lateP = null; _offGoal = false;
            _b.State = BallState.Dead; _b.Holder = _b.Receiver = null; _b.IsShot = _b.IsCross = _b.Lofted = _b.Chip = false; _b.Z = _b.VX = _b.VY = 0; _deadPath.Clear();
            _soRight = _rng.Next(2) == 0; _soFirst = _rng.Next(2);
            _r.ShootoutFirst = _soFirst; _r.PensHome = _r.PensAway = 0;
        }

        /// <summary>Menajerin atıcı sırası (GameSession.MatchCmdShootoutOrder; A = oyuncu, B = sıra 0…): sonraki komut aynı sırayı ya da aynı oyuncuyu ezer.</summary>
        public void ApplyShootoutOrder(int team, int playerId, int rank)
        {
            if (rank < 0 || rank > 30) return;
            var t = _t[team];
            foreach (var k in t.PenRank.Where(kv => kv.Value == rank).Select(kv => kv.Key).ToList()) t.PenRank.Remove(k);
            t.PenRank[playerId] = rank;
        }

        /// <summary>Otomatik atıcı sırası (yapay zekâ ve sıra vermeyen menajer; atıcı penceresinin başlangıç sırası): sahadakiler — önce duran top listesindeki penaltıcılar listedeki sırayla, sonra penaltı
        /// bileşiği (o anki enerjiyle) + soğukkanlılığın beşte biri büyük olandan; kaleci en sonda.</summary>
        public List<int> AutoShootoutOrder(int team) => AutoOrder(_t[team]).Select(p => p.P.Id).ToList();
        private List<PS> AutoOrder(TS t)
        {
            var listed = t.In.SetPieces != null && t.In.SetPieces.Length > (int)SetPieceKind.Penalty ? t.In.SetPieces[(int)SetPieceKind.Penalty] : null;
            int Li(PS p) { if (listed == null) return int.MaxValue; int i = Array.IndexOf(listed, p.P.Id); return i < 0 ? int.MaxValue : i; }
            return t.Pitch.OrderBy(p => p.Gk ? 1 : 0).ThenBy(Li).ThenByDescending(p => Eff(p, p.Comp[(int)Comp.Penalty]) + 0.2 * p.A.Fm(Attr.Composure)).ThenBy(p => p.P.Id).ToList();
        }
        /// <summary>Takımın atış sırası: menajerin sıraladıkları (sahada olanlar, sıra numarasıyla), sonra kalanlar otomatik sırayla.</summary>
        private List<PS> ShootoutOrder(TS t)
        {
            var mine = t.Pitch.Where(p => t.PenRank.ContainsKey(p.P.Id)).OrderBy(p => t.PenRank[p.P.Id]).ToList();
            mine.AddRange(AutoOrder(t).Where(p => !mine.Contains(p)));
            return mine;
        }

        private double GoalX => _soRight ? L : 0;
        private double Toward => _soRight ? 1 : -1;
        private double SpotX => GoalX - Toward * 11;
        private int SoTeam(int kick) => kick % 2 == 0 ? _soFirst : 1 - _soFirst;
        /// <summary>Atışlar bitti mi (IFAB Kural 10): ShootoutKicks'er atıştan önce öteki takım kalan atışlarıyla yetişemiyorsa; ikisi de ShootoutKicks atınca gol farkı varsa; sonra eşit sayıda atışta fark varsa.</summary>
        private bool SoDecided(int[] taken, int[] goals)
        {
            int n = Math.Max(1, _c.ShootoutKicks);
            if (taken[0] <= n && taken[1] <= n)
            {
                if (goals[0] + (n - taken[0]) < goals[1] || goals[1] + (n - taken[1]) < goals[0]) return true;
                return taken[0] == n && taken[1] == n && goals[0] != goals[1];
            }
            return taken[0] == taken[1] && goals[0] != goals[1];
        }
        /// <summary>Bekleme yeri: atmayanlar orta çizginin kale tarafında yan yana (ev sahibi bir yanda, deplasman öbür yanda); atan takımın kalecisi kale çizgisiyle ceza sahası çizgisinin kesiştiği yerde.</summary>
        private (double x, double y) SoHome(PS p)
        {
            int ti = p.Team; var t = _t[ti];
            if (p.Gk && p == t.Gk) return (GoalX - Toward * 0.6, W / 2 + (ti == 0 ? -1 : 1) * 21.0);
            int k = _soOrder[ti].IndexOf(p); if (k < 0) k = 11 + t.Pitch.IndexOf(p);
            return (L / 2 + Toward * 1.5, W / 2 + (ti == 0 ? -1 : 1) * (1.0 + 1.1 * k));
        }
        /// <summary>Oyuncuyu hedefe doğru hızla yürütür (adımda en çok hız × Dt; varınca durur).</summary>
        private bool SoMove(PS p, double tx, double ty, double speed)
        {
            double d = Dist(p.X, p.Y, tx, ty), s = speed * Dt; p.TX = tx; p.TY = ty;
            if (d <= s || d < 1e-6) { p.VX = d < 1e-6 ? 0 : (tx - p.X) / Dt; p.VY = d < 1e-6 ? 0 : (ty - p.Y) / Dt; p.X = tx; p.Y = ty; return true; }
            p.VX = (tx - p.X) / d * speed; p.VY = (ty - p.Y) / d * speed; p.X += p.VX * Dt; p.Y += p.VY * Dt; return false;
        }

        /// <summary>
        /// PENALTI ATIŞLARI — sahne ve sonuç (adım adım; yalnız insan gözü için yürür, sonuç atış anında çekilir). Kurulum: iki takımın sırası (ShootoutOrder), sahadaki sayılar eşit değilse kalabalık takım
        /// sırasının sonundaki saha oyuncularını çıkarır; herkes atmadan kimse ikinci kez atmaz (sıra baştan döner). Atış: atıcı bekleme yerinden noktaya yürür (ShootoutWalkSpeed), topu koyar, gerilir
        /// (MatchPenaltyRunUp) ve bekler (ShootoutSetSeconds + MatchPenaltyPause), koşup vurur; kaleci çizgide. Gol olasılığı maç içi penaltının hesabıdır, baskı soğukkanlılıkla ölçeklenir
        /// (GameConfig.ShootoutPressure / ShootoutMustScorePressure / ShootoutComposureSlope); kaçan atış kurtarış, direk ya da dışarı. Atıştan sonra ShootoutAfterSeconds sn sahne durur; sonuç olayı
        /// (MatchEventType.Shootout) top yerine varınca yazılır. Bitince atış skoru rapora, düdük (FullTime) ve maç biter.
        /// </summary>
        private void ShootoutStep()
        {
            if (_soPhase == 0)
            {
                for (int ti = 0; ti < 2; ti++) _soOrder[ti].Clear();
                for (int ti = 0; ti < 2; ti++) _soOrder[ti].AddRange(ShootoutOrder(_t[ti]));
                int n = Math.Min(_soOrder[0].Count, _soOrder[1].Count);
                for (int ti = 0; ti < 2; ti++)
                    while (_soOrder[ti].Count > n) { int i = _soOrder[ti].FindLastIndex(p => !p.Gk); _soOrder[ti].RemoveAt(i >= 0 ? i : _soOrder[ti].Count - 1); }
                _soKick = 0; _soPhase = 1; _soAt = _tm; _soPrev = null; SoNextTaker();
            }
            double walk = Math.Max(1.0, _c.ShootoutWalkSpeed);
            var keeper = _soKeeper; var taker = _soTaker; double sy = W / 2;
            // atmayanlar bekleme yerlerinde (atış sırasında yürüyenler dışında), kaleci çizgide
            foreach (var t in _t) foreach (var p in t.Pitch)
            {
                if (p == taker || p == keeper) continue;
                var (hx, hy) = SoHome(p); SoMove(p, hx, hy, p == _soPrev || p.Gk ? walk : walk * 0.8);
            }
            double since = _tm - _soAt;
            switch (_soPhase)
            {
                case 1:   // atıcı noktaya yürür (top ayağında), kaleci çizgiye
                {
                    bool kIn = keeper == null || SoMove(keeper, GoalX - Toward * 0.4, sy, walk * 1.4);   // kaleci öbür kaleden gelebilir: hafif koşu
                    bool tIn = SoMove(taker, SpotX - Toward * 0.6, sy, walk);
                    _b.X = taker.X + Toward * 0.6; _b.Y = taker.Y; _b.Z = 0; _b.State = BallState.Dead;
                    if (tIn && kIn || since > 25) { _soPhase = 2; _soAt = _tm; _soRunY = sy + (_rng.Next(2) == 0 ? -1.2 : 1.2); _soRunBack = Between(_c.MatchPenaltyRunUp); _soWait = Math.Max(0.5, _c.ShootoutSetSeconds) + Between(_c.MatchPenaltyPause); }
                    break;
                }
                case 2:   // top noktada; atıcı gerilir ve bekler
                {
                    _b.X = SpotX; _b.Y = sy; _b.Z = 0; _b.State = BallState.Dead;
                    if (keeper != null) SoMove(keeper, GoalX - Toward * 0.4, sy, walk);
                    bool back = SoMove(taker, SpotX - Toward * _soRunBack, _soRunY, 1.6);
                    if (back && since >= _soWait) { _soPhase = 3; _soAt = _tm; }
                    break;
                }
                case 3:   // koşu ve vuruş
                {
                    if (keeper != null) SoMove(keeper, GoalX - Toward * 0.4, sy, walk);
                    if (SoMove(taker, SpotX - Toward * 0.4, sy, 5.0) || since > 3) SoKick();
                    break;
                }
                case 4:   // top yolda: kaleye / kalecide / dışarıda — sonuç yazılır
                {
                    _b.X = _soBx; _b.Y = _soBy; _b.Z = _soBz; _b.State = BallState.Dead; _b.IsShot = false; _b.Lofted = false;
                    if (keeper != null) SoMove(keeper, GoalX - Toward * (_soOut == ShotOutcome.Saved ? 1.0 : 0.4), _soKy, 12.0);
                    SoResult(); _soPhase = 5; _soAt = _tm;
                    break;
                }
                default:   // atıştan sonra sahne durur; sonra sıradaki atış ya da son
                {
                    _b.Z = 0;   // top yere iner (ağda / dışarıda)
                    if (since < Math.Max(0.5, _c.ShootoutAfterSeconds)) break;
                    if (SoDecided(_soTaken, _soGoals)) { SoEnd(); return; }
                    _soKick++; _soPrev = taker; SoNextTaker(); _soPhase = 1; _soAt = _tm;
                    break;
                }
            }
        }

        private void SoNextTaker()
        {
            int ti = SoTeam(_soKick); var ord = _soOrder[ti];
            _soTaker = ord.Count == 0 ? _t[ti].Pitch.FirstOrDefault() : ord[_soNext[ti] % ord.Count]; _soNext[ti]++;
            _soKeeper = _t[1 - ti].Gk ?? _t[1 - ti].Pitch.FirstOrDefault();
        }

        /// <summary>Vuruş anı: sonuç çekilir (gol / kurtarış / direk / dışarı), topun ve kalecinin gideceği yer görüntü için seçilir; top bir adım uçar (SimFrame: vuruş, şut).</summary>
        private void SoKick()
        {
            var taker = _soTaker; var keeper = _soKeeper; int ti = taker.Team;
            var att = _t[ti]; double fin = Execution(taker, taker.Comp[(int)Comp.Penalty], 0); double finC = fin > 15 ? 15 + (fin - 15) * 0.5 : fin;
            double gkv = keeper == null ? 3 : Eff(keeper, keeper.Comp[(int)Comp.GkStop]);
            // kaçırırsa takım elenir mi (bu atış "atmak zorunda"): kaçmış sayıp bakılır — kaçan atış ancak atanın aleyhine bitirebilir
            var tk = (int[])_soTaken.Clone(); tk[ti]++;
            _soMust = SoDecided(tk, _soGoals);
            double compo = taker.A.Fm(Attr.Composure) + Occasion(taker, true);
            double press = (_c.ShootoutPressure + (_soMust ? _c.ShootoutMustScorePressure : 0)) * Clamp(1 + _c.ShootoutComposureSlope * (10 - compo) / 10.0, 0.1, 2.0);
            double q = MatchRatings.Logistic(MatchRatings.Logit(_c.MatchXg[(int)ChanceType.Penalty]) + _c.MatchFinishSlope * (finC - 12) - _c.MatchKeeperSlope * (gkv - 12) - press);
            q = Clamp(q, 0.30, 0.95);
            _soGoal = Rnd() < q;
            _soOut = _soGoal ? ShotOutcome.Goal : Rnd() < Clamp(_c.ShootoutSaveShare + 0.02 * (gkv - 12), 0.3, 0.85) ? ShotOutcome.Saved : Rnd() < 0.3 ? ShotOutcome.Post : ShotOutcome.Missed;
            // görüntü: köşe (sol / orta / sağ), yükseklik; kalecinin atladığı yan
            int side = Rnd() < 0.16 ? 0 : Rnd() < 0.5 ? -1 : 1; double gy = W / 2;
            double ty = gy + side * (1.6 + 1.5 * Rnd()), tz = 0.15 + 1.9 * Rnd();
            int dive = _soOut == ShotOutcome.Saved ? side : (Rnd() < 0.62 ? (side == 0 ? (Rnd() < 0.5 ? -1 : 1) : -side) : side);
            _soKy = gy + dive * 2.4;
            switch (_soOut)
            {
                case ShotOutcome.Goal: _soBx = GoalX + Toward * 1.2; _soBy = ty; _soBz = Math.Min(tz, 2.0); break;
                case ShotOutcome.Saved: _soBx = GoalX - Toward * (2.5 + 3.0 * Rnd()); _soBy = gy + side * (2.0 + 2.0 * Rnd()); _soBz = 0; if (side == 0) _soKy = gy; break;
                case ShotOutcome.Post: _soBx = GoalX - Toward * (4.0 + 4.0 * Rnd()); _soBy = gy + (side == 0 ? 1 : side) * (2.5 + 3.0 * Rnd()); _soBz = 0; break;
                default: { bool over = Rnd() < 0.45; _soBx = GoalX + Toward * 3.0; _soBy = over ? ty : gy + (side == 0 ? 1 : side) * (4.3 + 1.5 * Rnd()); _soBz = over ? 3.0 + Rnd() : tz; break; }
            }
            _b.X = SpotX; _b.Y = W / 2; _b.Z = 0; _b.State = BallState.Flight; _b.PassFlight = false; _b.IsShot = true; _b.Lofted = _soBz > 1.0; _b.Passer = taker; _b.Receiver = null; _kick = true;
            _soPhase = 4; _soAt = _tm;
        }

        /// <summary>Atışın sonucu: sayaçlar, rapordaki atış skoru (ev – deplasman) ve olay.</summary>
        private void SoResult()
        {
            var taker = _soTaker; int ti = taker.Team;
            _soTaken[ti]++; if (_soGoal) _soGoals[ti]++;
            _r.PensHome = _soGoals[0]; _r.PensAway = _soGoals[1];
            string sc = $" ({_soGoals[0]}-{_soGoals[1]})", who = Surname(taker.P.Name), gk = _soKeeper != null ? Surname(_soKeeper.P.Name) : "the keeper";
            string text = _soOut switch
            {
                ShotOutcome.Goal => $"{who} scores" + sc,
                ShotOutcome.Saved => $"{who}'s penalty is saved by {gk}" + sc,
                ShotOutcome.Post => $"{who} hits the post" + sc,
                _ => (_soBz > 2.5 ? $"{who} blazes it over" : $"{who} puts it wide") + sc,
            };
            Emit(MatchEventType.Shootout, ti, lane: Lane.Centre, phase: MatchPhase.Shot, player: taker.P.Id, other: _soKeeper?.P.Id ?? -1, success: _soGoal, chance: ChanceType.Penalty, outcome: _soOut, text: text);
        }

        /// <summary>Atışlar bitti: kazanan, son düdük, maç biter.</summary>
        private void SoEnd()
        {
            _r.PensHome = _soGoals[0]; _r.PensAway = _soGoals[1]; _r.ShootoutEndSeconds = (int)Math.Ceiling(_tm);
            int w = _soGoals[0] > _soGoals[1] ? 0 : 1;
            Emit(MatchEventType.FullTime, -1, text: $"{(w == 0 ? _r.HomeName : _r.AwayName)} win {Math.Max(_soGoals[0], _soGoals[1])}-{Math.Min(_soGoals[0], _soGoals[1])} on penalties");
            Done = true;
        }
    }
}
