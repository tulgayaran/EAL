using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    /// <summary>Canlı ekran için bir adımın görüntüsü: oyuncu yerleri (metre; sahada olmayan −1), top ve topu tutan.</summary>
    public sealed class SimFrame
    {
        public double T; public float[] X, Y; public float BallX, BallY, BallZ; public int Holder = -1, Receiver = -1; public bool Kick, Dead;   // Dead: top ölü (duran top bekleniyor / sevinç)   // Kick: bu adımda topa vuruldu (pas, orta, şut, uzaklaştırma)
    }

    /// <summary>
    /// Maç motoru 2 (§9.3): saniye adımlı 2D simülasyon. Saha 105×68 m, adım 0,5 sn, tamamen deterministik (seed + aynı komutlar → aynı maç).
    /// Her adımda: top (oyuncuda / uçuşta / boşta / ölü) → her oyuncunun davranış fonksiyonu hedef seçer (takım şekli + destek, boşa koşu, genişlik,
    /// ceza sahasına giriş; pres, örtme, adam alma, hat, kaleci) → hareket (Pace'ten azami hız, enerjiyle düşer) → topu tutanın karar fonksiyonu
    /// (pas / taşıma / şut / uzaklaştırma / bekleme; fayda = ilerleme × hat açıklığı × alıcı niteliği, softmax) → çözümler (pas yolunda kesme, kontrol,
    /// müdahale düellosu, faul/kart, hava topu, şut xG(uzaklık, açı, baskı) + bitirici − kaleci) → olaylar. Rapor biçimi (MatchReport, olaylar, zincir =
    /// kesintisiz sahiplik, puanlar, istatistik, komut kayıtları) eski motorla aynıdır. KeepFrames açıkken her adımın yerleri saklanır (canlı ekran).
    /// Stil ve mentalite davranış parametrelerine bağlıdır. Topsuz oyuncular diziliş genişliğini korur; destek noktaları
    /// geri / ileri / yan pas açılarına ayrılır, kısa süre tutulur. Hareket hızlanma, frenleme ve yerel ayrışmayla süreklidir.
    /// </summary>
    public sealed class MatchSim
    {
        public const double Dt = 0.5, L = 105, W = 68;
        private const double GoalY0 = 30.34, GoalY1 = 37.66;

        // =====================================================================
        // Durum
        // =====================================================================
        private sealed class PS
        {
            public Player P; public int Team; public string Slot; public int Row, Col; public bool Gk, OnPitch;
            public double X, Y, TX, TY, HX, HY, VX, VY;      // yer, hedef, ev (takım bakışı), hız
            public double MaxSpeed, Energy, Base, Fam, Noise; public double[] Comp; public PlayerMatch Rec;
            public double NextDecision, TackleCd, BeatenUntil; public bool Sprint; public int Idx;
            public double React, NoiseX, NoiseY, Slack; public bool Carrying, Chase, Committed, Idle;   // Idle: hedefine yakın, yerinde duruyor (1 m'de durur, 2,5 m'ye açılınca yürür)   // Committed: açık alana kararlı sürüş (rakip 1,5 m'ye gelmeden karar yenilenmez)   // Chase: bu adımda topa/rakibe koşuyor (varışta frenlemez)   // Carrying: son kararı taşıma/sürükleme (hedefe varınca yeni karar)   // şekil hedefine tepki süresi (sn), yavaş değişen kişisel sapma (m), savunma hattı payı (m)
            public int SupportHolder = -1, SupportRole; public double SupportX, SupportY, SupportUntil;
            public int ReceivedFrom = -1; public double ReceivedAt = -1e9;
        }
        private sealed class TS
        {
            public MatchTeamInput In; public int Index; public List<PS> All = new List<PS>(); public List<PS> Bench = new List<PS>();
            public MatchRatings.Dials D; public double DayForm, Boost, Coord = 1.0; public int SubsLeft = 5; public TeamStats Stats; public double LastSubCheck = -1e9;
            public int Men => All.Count(p => p.OnPitch);
            public IEnumerable<PS> Pitch => All.Where(p => p.OnPitch);
            public PS Gk => All.FirstOrDefault(p => p.OnPitch && p.Gk);
            public int Passes, PassesOk, Crosses; public double PossAcc;
            public double ShapeShift, ShapeSide;   // topla beraber bütün takımın aniden sıçramasını önleyen blok merkezi
            public int SupportFor = -1; public double SupportRefresh;
            public Dictionary<PS, int> Support = new Dictionary<PS, int>();
        }
        private enum BallState { Held, Flight, Loose, Dead }
        private enum Restart { None, KickOff, GoalKick, Corner, ThrowIn, FreeKick, Penalty }
        private sealed class Ball
        {
            public BallState State = BallState.Dead; public double X = L / 2, Y = W / 2, Z, VX, VY; public PS Holder; public int LastTeam;
            public double FX0, FY0, FX1, FY1, FT0, FT1, PX, PY, VZ; /* VZ: boşta topun düşey hızı (sekme) */ public bool Lofted, IsShot, IsCross, Chip; public HashSet<PS> Rolled = new HashSet<PS>(); public PS Receiver, Passer; public ShotOutcome Outcome; public ChanceType Chance; public PS Assist;
        }

        private readonly World _world; private readonly GameConfig _c;
        private Random _rng; private MatchReport _r; private TS[] _t; private readonly Ball _b = new Ball();
        private double _tm; private int _half1, _half2; private bool _halfTime;
        private MatchChain _chain; private int _chainNo;
        private List<MatchCommandRecord> _cmds = new List<MatchCommandRecord>();
        private Restart _restart; private int _restartTeam; private double _restartX, _restartY, _restartAt; private PS _taker;
        private PS _scorer; private int _lastShotTeam = -1, _celebKind; private bool _pendingKickOff, _kick; private double _turnoverAt = -1e9;
        private readonly List<PS> _all = new List<PS>();

        public MatchReport Report => _r;
        public int Clock => (int)_tm;
        public double Time => _tm;
        public bool Done { get; private set; }
        public int NextChain => _chainNo + 1;
        public bool HalfTimeReached => _halfTime;
        public int SubsLeft(int team) => _t[team].SubsLeft;
        public MatchRatings.Dials Dials(int team) => _t[team].D;
        public (int passes, int ok) PassStats(int team) => (_t[team].Passes, _t[team].PassesOk);
        public (int crosses, int longBalls) PlayStats(int team) => (_t[team].Crosses, _t[team].Stats.LongBalls);
        public IEnumerable<LivePlayer> Live(int team) => _t[team].All.Select(p => new LivePlayer { PlayerId = p.P.Id, Slot = p.Slot, OnPitch = p.OnPitch, Gk = p.Gk, Used = p.Rec.OnSecond >= 0, Row = p.Row, Energy = p.Energy, Rec = p.Rec });

        /// <summary>Canlı ekran: açıkken her adımın yerleri saklanır (yalnızca izlenen maçta).</summary>
        public bool KeepFrames { get; set; }
        public List<SimFrame> Frames { get; } = new List<SimFrame>();
        public IReadOnlyList<int> FrameIds => _all.Select(p => p.P.Id).ToList();
        /// <summary>t anından sonraki ilk karenin dizini (yoksa Frames.Count).</summary>
        public int FrameIndexAfter(double t)
        {
            int lo = 0, hi = Frames.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (Frames[mid].T <= t) lo = mid + 1; else hi = mid; }
            return lo;
        }
        /// <summary>t anındaki ve bir sonraki kare (ara değerleme için); yoksa null.</summary>
        public SimFrame FrameAt(double t, out SimFrame next)
        {
            next = null; if (Frames.Count == 0) return null;
            int lo = 0, hi = Frames.Count - 1;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (Frames[mid].T <= t) lo = mid; else hi = mid - 1; }
            if (lo + 1 < Frames.Count) next = Frames[lo + 1];
            return Frames[lo];
        }

        public MatchSim(World world) { _world = world; _c = GameConfig.Current; }

        /// <summary>Maç seed'i: dünya seed'i + maç tuzu + tarih + kulüpler + yarışma + tur (eski motorla aynı).</summary>
        public static int SeedFor(World world, Match m) => unchecked(world.Settings.Seed * 1_000_003 + world.MatchSalt * 48271 + (int)(m.Date.Ticks / TimeSpan.TicksPerDay) * 7919 + m.HomeClubId * 131 + m.AwayClubId * 17 + (int)m.Competition * 3 + m.Round);

        public MatchReport Play(MatchTeamInput home, MatchTeamInput away, int seed, IEnumerable<MatchCommandRecord> commands = null)
        {
            Begin(home, away, seed, commands);
            while (Step()) { }
            return _r;
        }

        public void Begin(MatchTeamInput home, MatchTeamInput away, int seed, IEnumerable<MatchCommandRecord> commands = null)
        {
            // Gün sonu aynı motoru birçok maçta kullanır: hiçbir hareket/top durumu önceki maçtan taşınmasın.
            Frames.Clear(); _deadPath.Clear(); _turnoverAt = _looseSince = -1e9;
            _pendingKickOff = _kick = false; _scorer = _taker = null; _lastShotTeam = -1;
            _restart = Restart.None; _restartAt = _restartX = _restartY = 0; _restartTeam = _celebKind = 0;
            _b.State = BallState.Dead; _b.X = L / 2; _b.Y = W / 2; _b.Z = _b.VX = _b.VY = 0;
            _b.Holder = _b.Receiver = _b.Passer = _b.Assist = null; _b.Rolled.Clear();
            _b.Lofted = _b.Chip = _b.IsShot = _b.IsCross = false;
            _rng = new Random(seed);
            _r = new MatchReport { Seed = seed, HomeName = home.Name ?? home.Club?.Name ?? "Home", AwayName = away.Name ?? away.Club?.Name ?? "Away" };
            _t = new[] { Build(home, 0), Build(away, 1) };
            _all.Clear(); foreach (var t in _t) foreach (var p in t.All) { p.Idx = _all.Count; _all.Add(p); }
            _tm = 0; _chainNo = 0; Done = false; _halfTime = false; _chain = null;
            _cmds = commands?.OrderBy(c => c.Chain).ToList() ?? new List<MatchCommandRecord>();
            _half1 = 45 * 60 + 60 * (1 + _rng.Next(3)); _half2 = 45 * 60 + 60 * (2 + _rng.Next(5));
            _r.FirstHalfSeconds = _half1; _r.TotalSeconds = _half1 + _half2;
            Emit(MatchEventType.KickOff, 0, text: $"Kick-off: {_r.HomeName} v {_r.AwayName}");
            SetKickOff(0);
            Record();
        }

        /// <summary>Bir adım (0,5 sn). Maç bitince false.</summary>
        public bool Step()
        {
            if (_r == null || Done) return false;
            _kick = false;
            // kayıtlı komutlar (gün sonu tekrarı): sahiplik sırası gelince
            while (_cmds.Count > 0 && _cmds[0].Chain <= _chainNo + 1)
            {
                var c = _cmds[0]; _cmds.RemoveAt(0);
                int team = _t[0].In.Club != null && _t[0].In.Club.Id == c.ClubId ? 0 : _t[1].In.Club != null && _t[1].In.Club.Id == c.ClubId ? 1 : -1;
                if (team < 0) continue;
                if (c.Kind == 0) ApplySub(team, c.A, c.B, out _); else ApplyTactic(team, (TacticStyle)c.A, (Mentality)c.B);
            }
            _tm += Dt;
            bool shotFlying = _b.State == BallState.Flight && _b.IsShot;
            if (!_halfTime && _tm >= _half1 && !shotFlying)
            {
                _halfTime = true; _r.FirstHalfSeconds = (int)_tm; _r.TotalSeconds = (int)_tm + _half2;
                Emit(MatchEventType.HalfTime, -1, text: $"Half-time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
                foreach (var t in _t) foreach (var p in t.All) if (p.OnPitch) p.Energy = Math.Min(p.Base, p.Energy + 5);
                EndChain();
                SetKickOff(1);
            }
            if (_tm >= _r.TotalSeconds && !shotFlying)
            {
                // Süre dolarken havada olan şutun bitmesini beklediysek saati geri sarma.
                _r.TotalSeconds = (int)Math.Ceiling(_tm); _tm = _r.TotalSeconds; EndChain();
                Emit(MatchEventType.FullTime, -1, text: $"Full-time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
                Finish(); Done = true; Record();
                return false;
            }
            UpdateBall();
            Behave();
            Move();
            if (_b.State == BallState.Held) { Decide(); Tackles(); }
            if (_chain != null) { _chain.EndSecond = (int)_tm; var ct = _t[_chain.Team]; ct.PossAcc += Dt; ct.Stats.PossessionSeconds = (int)ct.PossAcc; }
            InjuryCheck(); AutoSubs();
            // Karede top, hareketten önceki oyuncu yerinde kalmasın (yarım saniyelik geriden gelme).
            SyncBallPosition();
            Record();
            return true;
        }

        public bool ApplySub(int team, int outId, int inId, out string error)
        {
            error = null; var t = _t[team];
            var outP = t.All.FirstOrDefault(p => p.P.Id == outId && p.OnPitch);
            var inP = t.All.FirstOrDefault(p => p.P.Id == inId && !p.OnPitch && p.Rec.OnSecond < 0);
            if (outP == null) { error = "That player is not on the pitch."; return false; }
            if (inP == null) { error = "That player is not available on the bench."; return false; }
            if (t.SubsLeft <= 0) { error = "No substitutions left."; return false; }
            if (outP.Gk != inP.P.IsGoalkeeper) { error = outP.Gk ? "Only a goalkeeper can replace the goalkeeper." : "A goalkeeper can only replace the goalkeeper."; return false; }
            Substitute(t, outP, inP, outP.Slot);
            return true;
        }

        public void ApplyTactic(int team, TacticStyle style, Mentality mentality)
        {
            var t = _t[team]; var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 };
            double fam = tac.Familiarity; if (style != tac.Style) fam *= 0.5;
            var nt = new Tactic { Style = style, Mentality = mentality, Familiarity = fam };
            t.In.Tactic = nt; t.D = MatchRatings.DialsOf(nt);
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, fam)) / 100.0;
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: {Tactic.StyleLabel(style)} / {Tactic.MentalityLabel(mentality)}");
        }

        // =====================================================================
        // Kurulum
        // =====================================================================
        private TS Build(MatchTeamInput input, int index)
        {
            var ts = new TS { In = input, Index = index, Stats = _r.Stats[index], D = MatchRatings.DialsOf(input.Tactic ?? new Tactic { Familiarity = 100 }) };
            ts.DayForm = 1.0 + Gauss() * _c.MatchDayFormSd;
            ts.Boost = input.Home ? 1.0 + _c.MatchHomeBoost * Math.Max(0, Math.Min(1, input.Crowd)) : 1.0;
            ts.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, input.Tactic?.Familiarity ?? 100)) / 100.0;
            var players = input.Players ?? (input.Club != null ? _world.PlayersOf(input.Club).ToList() : new List<Player>());
            var byId = players.ToDictionary(p => p.Id);
            var lineup = input.Lineup;
            if (lineup == null || lineup.StarterCount < 11) lineup = input.Club != null ? Lineup.AutoPick(_world, input.Club) : lineup;
            var pitchSlots = lineup.Slots.Where(kv => Lineup.IsPitchCode(kv.Value)).Select(kv => kv.Value).ToList();
            var homes = Homes(pitchSlots);
            foreach (var kv in lineup.Slots.OrderBy(k => Lineup.Order(k.Value)))
            {
                if (!byId.TryGetValue(kv.Key, out var p)) continue;
                bool pitch = Lineup.IsPitchCode(kv.Value); var slot = Lineup.Slot(kv.Value);
                var ps = new PS
                {
                    P = p, Team = index, Slot = kv.Value, Row = slot?.Row ?? 5, Col = slot?.Col ?? 2, Comp = MatchRatings.Compute(p),
                    Fam = pitch ? MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(p, slot)) : 1.0,
                    Noise = 1.0 + Gauss() * (0.01 + 0.06 * (1.0 - p.Hidden.Fm(HiddenAttr.Consistency) / 20.0)),
                    Base = Math.Max(30, p.Condition), Gk = slot != null && slot.IsGk, OnPitch = pitch,
                    Rec = new PlayerMatch { PlayerId = p.Id, Team = index, Slot = kv.Value, Started = pitch, OnSecond = pitch ? 0 : -1 },
                };
                ps.Energy = ps.Base;
                ps.MaxSpeed = ps.Gk ? 6.0 : 5.4 + 2.8 * ps.Comp[(int)Comp.Pace] / 20.0;
                ps.React = 0.5 + 1.0 * Rnd() * (1.2 - 0.6 * ps.Comp[(int)Comp.Defend] / 20.0);   // iyi savunmacı daha çabuk tepki verir
                ps.Slack = Gauss() * 1.3; ps.NoiseX = Gauss() * 1.2; ps.NoiseY = Gauss() * 1.0;
                if (pitch && homes.TryGetValue(kv.Value, out var h)) { ps.HX = h.x; ps.HY = h.y; } else { ps.HX = 30; ps.HY = 34; }
                ps.X = Gx(index, ps.HX); ps.Y = Gy(index, ps.HY); ps.TX = ps.X; ps.TY = ps.Y;
                ts.All.Add(ps); if (!pitch) ts.Bench.Add(ps);
                _r.Players.Add(ps.Rec);
            }
            return ts;
        }

        /// <summary>Diziliş ev yerleri (takım bakışı, metre): satır → x (kaleci 5 · defans 17 · DM 27 · orta 36 · hücum ortası 44 · forvet 52), sütun → y (kanatlar 9/59, ortadakiler eşit aralık).</summary>
        private static Dictionary<string, (double x, double y)> Homes(IEnumerable<string> slots)
        {
            var res = new Dictionary<string, (double, double)>();
            foreach (var g in slots.Where(Lineup.IsPitchCode).GroupBy(s => Lineup.Slot(s).Row))
            {
                double x = g.Key switch { 5 => 5, 4 => 17, 3 => 27, 2 => 36, 1 => 44, _ => 52 };
                var codes = g.OrderBy(c => Lineup.Slot(c).Col).ToList();
                var inner = codes.Where(c => Lineup.Slot(c).Col != 0 && Lineup.Slot(c).Col != 4).ToList();
                foreach (var c in codes.Where(c => Lineup.Slot(c).Col == 0 || Lineup.Slot(c).Col == 4)) res[c] = (x, Lineup.Slot(c).Col == 0 ? 9 : 59);
                for (int i = 0; i < inner.Count; i++)
                {
                    double y = inner.Count == 1 ? 34 : inner.Count == 2 ? (i == 0 ? 23 : 45) : 16 + 36.0 * i / (inner.Count - 1);
                    if (g.Key == 5) y = 34;
                    res[inner[i]] = (x, y);
                }
            }
            return res;
        }

        private static double Gx(int team, double x) => team == 0 ? x : L - x;     // takım bakışı ↔ genel (involüsyon)
        private static double Gy(int team, double y) => team == 0 ? y : W - y;
        private double Gauss() { double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble(); return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2); }
        private double Rnd() => _rng.NextDouble();
        private static double Dist(double x0, double y0, double x1, double y1) { double dx = x1 - x0, dy = y1 - y0; return Math.Sqrt(dx * dx + dy * dy); }
        private static double Dist(PS a, PS b) => Dist(a.X, a.Y, b.X, b.Y);
        private static double Clamp(double v, double a, double b) => v < a ? a : v > b ? b : v;

        /// <summary>Anlık etkin bileşik: statik × aşinalık × enerji × form × moral × tutarlılık × takım günü × ev sahibi.</summary>
        private double Eff(PS p, double comp)
        {
            var t = _t[p.Team];
            return comp * p.Fam * MatchRatings.EnergyFactor(p.Energy) * MatchRatings.SharpnessFactor(p.P.Sharpness) * MatchRatings.MoraleFactor(p.P.Morale) * p.Noise * t.DayForm * t.Boost * t.Coord;
        }

        // =====================================================================
        // Top
        // =====================================================================
        private void UpdateBall()
        {
            switch (_b.State)
            {
                case BallState.Held:
                    if (_b.Holder == null || !_b.Holder.OnPitch) { Loose(_b.X, _b.Y, 0, 0, _b.LastTeam); break; }
                    {
                        // top oyuncunun önünde sürülür: hareket yönünde 1,4 m (duruyorsa hücum yönünde) — daire 2 m çapında, top dairenin dışında görünür
                        var h = _b.Holder; double vx = h.VX, vy = h.VY, vl = Math.Sqrt(vx * vx + vy * vy);
                        if (vl < 0.5) { vx = h.Team == 0 ? 1 : -1; vy = 0; vl = 1; }
                        _b.X = Clamp(h.X + vx / vl * 1.4, 0.2, L - 0.2); _b.Y = Clamp(h.Y + vy / vl * 1.4, 0.2, W - 0.2); _b.Z = 0;
                    }
                    break;
                case BallState.Flight: FlightTick(); break;
                case BallState.Loose:
                    _b.X += _b.VX * Dt; _b.Y += _b.VY * Dt;
                    // sekme: havadan gelen top yere çarpıp %55 ile yeniden havalanır, her sekmede alçalır; havadayken yer sürtünmesi yok
                    bool airborne = _b.Z > 0.05 || _b.VZ > 0.1;
                    if (airborne)
                    {
                        _b.Z += _b.VZ * Dt - 0.5 * 9.81 * Dt * Dt; _b.VZ -= 9.81 * Dt;
                        if (_b.Z <= 0) { _b.Z = 0; _b.VZ = _b.VZ < -2.0 ? -_b.VZ * 0.55 : 0; }
                    }
                    double sp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY);
                    if (sp > 0) { double ns = Math.Max(0, sp - (airborne ? 0.6 : 3.0) * Dt); _b.VX *= ns / sp; _b.VY *= ns / sp; }
                    if (OutOfPlay()) break;
                    if (_b.Z > 1.3) break;   // yüksekteki top alınmaz: düşmesi beklenir
                    // en yakın alır; iki rakip neredeyse aynı uzaklıktaysa yazı-tura (adım kabalığı bir takımı kayırmasın)
                    PS near = null, second = null; double nd = 1.5, sd = 1.5;
                    foreach (var p in _all) if (p.OnPitch) { double d = Dist(p.X, p.Y, _b.X, _b.Y); if (d < nd) { second = near; sd = nd; nd = d; near = p; } else if (d < sd) { sd = d; second = p; } }
                    if (near != null && second != null && second.Team != near.Team && sd - nd < 0.6 && Rnd() < 0.5) near = second;
                    if (near == null && _tm - _looseSince > 5.0) { near = null; double bd = 40; foreach (var p in _all) if (p.OnPitch) { double d = Dist(p.X, p.Y, _b.X, _b.Y); if (d < bd) { bd = d; near = p; } } }   // kimse gelmiyorsa en yakın alır (güvenlik)
                    if (near != null) { Gain(near, false); }
                    break;
                case BallState.Dead:
                    if (_pendingKickOff) { if (_tm >= _restartAt) { _pendingKickOff = false; SetKickOff(_restartTeam); } break; }
                    if (_restart != Restart.None) { DeadBallTravel(); if (_tm >= _restartAt) ExecuteRestart(); }
                    break;
            }
        }

        private void SyncBallPosition()
        {
            if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.OnPitch)
            {
                var h = _b.Holder; double speed = Math.Sqrt(h.VX * h.VX + h.VY * h.VY);
                double ux = speed > 0.5 ? h.VX / speed : h.Team == 0 ? 1 : -1;
                double uy = speed > 0.5 ? h.VY / speed : 0;
                _b.X = Clamp(h.X + ux * 1.4, 0.2, L - 0.2); _b.Y = Clamp(h.Y + uy * 1.4, 0.2, W - 0.2); _b.Z = 0;
            }
            else if (_kick && _b.State == BallState.Flight)
            {
                _b.X = _b.FX0; _b.Y = _b.FY0; _b.Z = 0;
            }
        }

        /// <summary>Ölü top yol üstünde ilerler (kilometre taşları arası doğrusal).</summary>
        private void DeadBallTravel()
        {
            if (_deadPath.Count < 2) return;
            var last = _deadPath[_deadPath.Count - 1];
            if (_tm >= last.t) { _b.X = last.x; _b.Y = last.y; return; }
            for (int i = 1; i < _deadPath.Count; i++)
            {
                var a = _deadPath[i - 1]; var b = _deadPath[i];
                if (_tm > b.t) continue;
                double u = b.t <= a.t ? 1 : Clamp((_tm - a.t) / (b.t - a.t), 0, 1);
                _b.X = a.x + (b.x - a.x) * u; _b.Y = a.y + (b.y - a.y) * u; return;
            }
        }

        private void FlightTick()
        {
            double u = _b.FT1 <= _b.FT0 ? 1 : Clamp((_tm - _b.FT0) / (_b.FT1 - _b.FT0), 0, 1);
            double u0 = _b.FT1 <= _b.FT0 ? 1 : Clamp((_tm - Dt - _b.FT0) / (_b.FT1 - _b.FT0), 0, 1);
            double px0 = _b.FX0 + (_b.FX1 - _b.FX0) * u0, py0 = _b.FY0 + (_b.FY1 - _b.FY0) * u0;   // bir önceki adımdaki yer (pas çizgisi üstünde): top adımda 7 m gider, kesme topun geçtiği parçaya bakar
            _b.X = _b.FX0 + (_b.FX1 - _b.FX0) * u; _b.Y = _b.FY0 + (_b.FY1 - _b.FY0) * u;
            _b.Z = _b.Lofted ? 4.5 * Math.Sin(u * Math.PI) : _b.Chip ? 3.0 * Math.Sin(u * Math.PI) : (_b.IsShot ? 0.6 : 0.3) * Math.Sin(u * Math.PI);
            if (_b.IsShot)
            {
                if (u >= 1) ShotLanded();
                return;
            }
            // yerden pas rakibin içinden geçmez: topun bu adımda geçtiği çizgiye 1,3 m içinde olan rakip neredeyse kesin keser (niteliğe göre), 2,2 m'ye kadar uzanıp dener; her rakip pas başına bir kez
            if (!_b.Lofted && !_b.Chip || u > 0.8)
            {
                var att = _t[_b.LastTeam];
                foreach (var d in _t[1 - _b.LastTeam].Pitch)
                {
                    if (_tm < d.BeatenUntil || _b.Rolled.Contains(d)) continue;
                    double dd = SegDist(d.X, d.Y, px0, py0, _b.X, _b.Y);
                    if (dd > 2.2 || _b.Z > 1.6) continue;
                    if (u < 0.3 && _b.Passer != null && Dist(d, _b.Passer) < 2.5) continue;   // ayağından yeni çıkan top: dibindeki rakip kesemez (o müdahale eder)
                    if (_b.Receiver != null && Dist(d, _b.Receiver) < 3.0) continue;   // alıcının dibindeki rakip kesmez, alıcıyla kontrol düellosuna girer
                    _b.Rolled.Add(d);
                    double q = MatchRatings.Logistic(0.13 * (Eff(d, d.Comp[(int)Comp.Defend]) - 10));
                    double p = dd < 1.3 ? 0.70 * q : 0.20 * q;
                    if (Rnd() < p)
                    {
                        d.Rec.DuelsWon++; d.Rec.Points += 0.04; if (_b.Passer != null) { _b.Passer.Rec.DuelsLost++; _b.Passer.Rec.Points -= 0.03; }
                        Emit(MatchEventType.Step, att.Index, lane: LaneOf(att.Index, _b.Y), phase: PhaseOf(att.Index, _b.X), player: _b.Passer?.P.Id ?? -1, other: d.P.Id, success: false);
                        if (Rnd() < 0.55) Gain(d, true); else Loose(_b.X, _b.Y, (d.Team == 0 ? 1 : -1) * 2.5, Gauss() * 1.5, d.Team);
                        return;
                    }
                }
            }
            if (u < 1) return;
            // varış: alıcı yakındaysa kontrol; havadan topta en yakın rakiple hava düellosu
            var r = _b.Receiver; var oppNear = Nearest(1 - _b.LastTeam, _b.X, _b.Y, 2.6);
            if (_b.Lofted && r != null && r.OnPitch && Dist(r.X, r.Y, _b.X, _b.Y) < 3.2 && oppNear != null)
            {
                double pa = MatchRatings.Logistic(0.13 * (Eff(r, r.Comp[(int)Comp.Aerial]) - Eff(oppNear, oppNear.Comp[(int)Comp.Aerial])) - (_b.IsCross ? 0.7 : 0.4));   // savunan hava topunda avantajlı (ortada daha çok)
                bool ok = Rnd() < pa;
                Emit(MatchEventType.LongBall, _b.LastTeam, lane: LaneOf(_b.LastTeam, _b.Y), phase: PhaseOf(_b.LastTeam, _b.X), player: r.P.Id, other: oppNear.P.Id, success: ok);
                if (ok) { r.Rec.DuelsWon++; oppNear.Rec.DuelsLost++; r.Rec.Points += 0.04; oppNear.Rec.Points -= 0.03; _t[_b.LastTeam].PassesOk++; if (_b.IsCross && HeaderChance(r)) return; Gain(r, false); }
                else { oppNear.Rec.DuelsWon++; r.Rec.DuelsLost++; oppNear.Rec.Points += 0.04; r.Rec.Points -= 0.03; if (_b.IsCross || Rnd() < 0.65) Clearance(oppNear); else Loose(_b.X, _b.Y, Gauss() * 2.5, Gauss() * 2.5, oppNear.Team, 1.6, 1.5); }   // ikinci top: kafadan seken top havada   // kaybedilen hava topu: üçte biri ikinci top
                return;
            }
            if (r != null && r.OnPitch && Dist(r.X, r.Y, _b.X, _b.Y) < 3.0)
            {
                double od = oppNear == null ? 99 : Dist(oppNear, r);
                double ctrl = 0.995 * (od < 1.5 ? 0.65 : od < 3.0 ? 0.85 : 1.0) * (0.95 + 0.05 * r.Comp[(int)Comp.Carry] / 20.0) * (Gx(r.Team, r.X) > 84 && od < 3.0 ? 0.85 : 1.0);   // baskı altında (ceza sahasında daha da) kontrol zor
                if (Rnd() < ctrl) { _t[_b.LastTeam].PassesOk++; PressBeaten(); if (_b.IsCross && HeaderChance(r)) return; Gain(r, false); return; }
            }
            if (oppNear != null && Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) < (_b.IsCross ? 2.6 : 1.8)) { if (_b.IsCross) Clearance(oppNear); else Gain(oppNear, true); return; }
            {
                double ft = Math.Max(0.5, _b.FT1 - _b.FT0), keep = _b.Lofted || _b.Chip ? 0.45 : 0.25;
                double hz = _b.Lofted ? 4.5 : _b.Chip ? 3.0 : 0;
                Loose(_b.X, _b.Y, (_b.FX1 - _b.FX0) / ft * keep, (_b.FY1 - _b.FY0) / ft * keep, _b.LastTeam, 0, hz > 0 ? 0.55 * Math.PI * hz / ft : 0);   // havadan gelen top yere çarpıp seker (iniş hızının %55'i)
            }
        }

        /// <summary>Pas tamamlanınca pasçının dibindeki (3,5 m) presçiler geçilmiş sayılır: 1,2 sn dönüş süresi (yarı hız, müdahale yok). Pres kırılınca alan açılır.</summary>
        private void PressBeaten()
        {
            var h = _b.Passer; if (h == null || _b.FX1 == _b.FX0 && _b.FY1 == _b.FY0) return;
            double along = Gx(h.Team, _b.FX1) - Gx(h.Team, _b.FX0); if (along < 4) return;   // yalnızca ileri pas
            foreach (var d in _t[1 - h.Team].Pitch) if (!d.Gk && Dist(d.X, d.Y, _b.FX0, _b.FY0) < 3.5 && Gx(h.Team, d.X) < Gx(h.Team, _b.FX1) - 2) d.BeatenUntil = Math.Max(d.BeatenUntil, _tm + 1.2);
        }

        /// <summary>Top sahada mı; değilse taç / kale vuruşu / korner.</summary>
        private bool OutOfPlay()
        {
            if (_b.Y < 0 || _b.Y > W) { int team = 1 - _b.LastTeam; SetRestart(Restart.ThrowIn, team, Clamp(_b.X, 1, L - 1), _b.Y < 0 ? 0.3 : W - 0.3, 3.0); return true; }
            if (_b.X < 0 || _b.X > L)
            {
                int goalTeam = _b.X < 0 ? 0 : 1;        // bu kalenin sahibi
                if (_b.LastTeam == goalTeam) { double cy = _b.Y < W / 2 ? 0.3 : W - 0.3; SetRestart(Restart.Corner, 1 - goalTeam, _b.X < 0 ? 0.3 : L - 0.3, cy, 6.0); }
                else SetRestart(Restart.GoalKick, goalTeam, Gx(goalTeam, 5.5), 34, 4.0);
                return true;
            }
            return false;
        }

        private double _looseSince;
        private void Loose(double x, double y, double vx, double vy, int lastTeam, double z = 0, double vz = 0) { _looseSince = _tm; _b.State = BallState.Loose; _b.Holder = null; _b.Receiver = null; _b.X = x; _b.Y = y; _b.Z = z; _b.VZ = vz; _b.VX = vx; _b.VY = vy; _b.LastTeam = lastTeam; _b.IsShot = false; _b.IsCross = false; }

        /// <summary>Oyuncu topu alır: sahiplik değişiyorsa yeni zincir.</summary>
        private void Gain(PS p, bool turnover)
        {
            // Pası verenin kimliğini yalnızca gerçekten bu alıcıya gelen takım içi pasta hatırla.
            p.ReceivedFrom = _b.State == BallState.Flight && _b.Receiver == p && _b.Passer != null && _b.Passer.Team == p.Team
                ? _b.Passer.P.Id : -1;
            p.ReceivedAt = _tm;
            _b.State = BallState.Held; _b.Holder = p; _b.Receiver = null; _b.Z = 0; _b.IsShot = false; _b.IsCross = false;
            double tf = 1.15 - 0.30 * _t[p.Team].D.Tempo;   // tempo: yüksekte biraz daha çabuk karar
            p.NextDecision = _tm + (turnover ? 0.8 + Rnd() * 0.9 : 1.1 + Rnd() * 1.2) * tf; p.Carrying = false; p.Committed = false;
            double gxp = Gx(p.Team, p.X), goalD = Dist(gxp, Gy(p.Team, p.Y), L, 34);
            bool shootingZone = !p.Gk && gxp > 84 && goalD < 22;   // kale önünde topu alan bekleyip durmaz: tek dokunuşla ya da bir sürüşle hemen karar (şut)
            bool sixYard = !p.Gk && gxp > 99 && Math.Abs(Gy(p.Team, p.Y) - 34) < 10;   // altıpas: oyalanma yok, ilk dokunuşta şut ya da pas
            if (sixYard) p.NextDecision = _tm + 0.05 + Rnd() * 0.15;
            else if (shootingZone) p.NextDecision = _tm + 0.2 + Rnd() * 0.4;
            if (!p.Gk && _restart == Restart.None)
            {
                // topu alan durmaz: karar gelene kadar topla hareket eder — önü açıksa koridora sürer (varınca karar), kapalıysa rakipten uzağa yana / geriye kayar; kale önünde kaleye doğru 2 m
                if (shootingZone)
                {
                    double gxg = p.Team == 0 ? L : 0, dgx = gxg - p.X, dgy = 34 - p.Y, dl = Math.Max(0.1, Math.Sqrt(dgx * dgx + dgy * dgy)), stp = sixYard ? 0.6 : 2.0;
                    p.TX = Clamp(p.X + dgx / dl * stp, 2, L - 2); p.TY = Clamp(p.Y + dgy / dl * stp, 1, W - 1); p.Carrying = false;
                }
                else
                {
                    // kontrol dokunuşu: koşusunun devamında 1 m, sonra rakipten uzağa yana / geriye 2,5 m (yarım dönüşle alma) — ileri gidiş yalnızca karar fonksiyonunun taşıma seçeneğiyle
                    var opp = _t[1 - p.Team];
                    double vl = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                    var c0 = p.Row <= 1 && gxp > 52 && Math.Abs(Gy(p.Team, p.Y) - 34) > 15 ? CarryPoint(p, opp) : (x: 0.0, y: 0.0, space: 0.0);   // kanattaki ileri oyuncu
                    if (c0.space > 0.6)
                    {   // ileri oyuncu rakip yarı sahasında önü boş topu alırsa durmaz, hemen sürer (kararlı)
                        p.TX = Gx(p.Team, c0.x); p.TY = Gy(p.Team, c0.y); p.Carrying = true; p.Committed = true;
                    }
                    else
                    {
                        var d0 = SafeDrift(p, opp, 2.5, 0.0, false);
                        double sx = Gx(p.Team, d0.x) - p.X, sy = Gy(p.Team, d0.y) - p.Y;
                        if (vl > 1.0) { sx += p.VX / vl * 1.0; sy += p.VY / vl * 1.0; }
                        p.TX = Clamp(p.X + sx, 2, L - 2); p.TY = Clamp(p.Y + sy, 1, W - 1); p.Carrying = false;
                    }
                }
            }
            if (_chain == null || _chain.Team != p.Team) { StartChain(p.Team); _turnoverAt = _tm; }
            _b.LastTeam = p.Team;
            double tx = Gx(p.Team, p.X);
            if (tx > 70 && _chain.Highlight < 1) { _chain.Highlight = 1; _t[p.Team].Stats.FinalThirdEntries++; }
        }

        private void StartChain(int team)
        {
            EndChain();
            _chain = new MatchChain { Index = ++_chainNo, Team = team, StartSecond = (int)_tm, StartPhase = PhaseOf(team, _b.X) };
            _r.Chains.Add(_chain); _t[team].Stats.Chains++;
            Emit(MatchEventType.Possession, team, lane: LaneOf(team, _b.Y), phase: _chain.StartPhase);
        }
        private void EndChain() { if (_chain != null) _chain.EndSecond = (int)_tm; }

        /// <summary>Ölü top yolu: top ışınlanmaz — önce (gerekirse) çizgiden dışarı çıkar, sonra vuruş noktasına taşınır (zaman, x, y kilometre taşları).</summary>
        private readonly List<(double t, double x, double y)> _deadPath = new List<(double, double, double)>();

        private void SetRestart(Restart kind, int team, double x, double y, double wait)
        {
            double fx = _b.X, fy = _b.Y;
            _b.State = BallState.Dead; _b.Holder = null; _b.Receiver = null; _b.Z = 0; _b.VX = _b.VY = 0; _b.IsShot = false; _b.IsCross = false;
            _restart = kind; _restartTeam = team; _restartX = x; _restartY = y; _restartAt = _tm + wait; _b.LastTeam = team;
            // yol: korner / kale vuruşunda top sahadaysa önce kale çizgisinin dışına (direğin yanından), sonra noktaya; taç ve başlama vuruşunda doğrudan
            _deadPath.Clear(); _deadPath.Add((_tm, fx, fy));
            double tEnd = _tm + Math.Max(0.6, wait - 0.8);
            if ((kind == Restart.Corner || kind == Restart.GoalKick) && fx >= 0 && fx <= L)
            {
                bool rightGoal = kind == Restart.Corner ? x > L / 2 : x > L / 2;
                double ox = rightGoal ? L + 1.5 : -1.5, oy = fy < 34 ? Math.Min(fy, GoalY0 - 1.5) : Math.Max(fy, GoalY1 + 1.5);
                _deadPath.Add((_tm + 0.6, ox, oy));
            }
            _deadPath.Add((tEnd, x, y));

            if (kind == Restart.Corner) { _t[team].Stats.Corners++; Emit(MatchEventType.Corner, team, lane: LaneOf(team, y), phase: MatchPhase.Create, text: $"Corner to {_t[team].In.Name}"); }
            // vuruşu yapan: kornerde en iyi orta, serbest vuruşta en iyi serbest vuruş, yoksa en yakın
            var t = _t[team];
            _taker = kind == Restart.Corner ? t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.Cross]).FirstOrDefault()
                   : kind == Restart.FreeKick ? t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.FreeKick] - Dist(p.X, p.Y, x, y) * 0.3).FirstOrDefault()
                   : kind == Restart.Penalty ? t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.Penalty]).FirstOrDefault()
                   : kind == Restart.GoalKick ? t.Gk
                   : t.Pitch.Where(p => !p.Gk).OrderBy(p => Dist(p.X, p.Y, x, y)).FirstOrDefault();
            if (_taker == null) _taker = t.Pitch.FirstOrDefault();
            if (_chain == null || _chain.Team != team) StartChain(team);
        }

        private void SetKickOff(int team)
        {
            foreach (var t in _t) foreach (var p in t.Pitch) { p.X = Gx(t.Index, Math.Min(50, p.HX * 0.92)); p.Y = Gy(t.Index, p.HY); p.TX = p.X; p.TY = p.Y; p.VX = p.VY = 0; }
            SetRestart(Restart.KickOff, team, L / 2, W / 2, 3.0);
            _taker = _t[team].Pitch.Where(p => !p.Gk).OrderBy(p => p.Row).ThenBy(p => Math.Abs(p.Col - 2)).FirstOrDefault();
            if (_taker != null) { _taker.X = L / 2 + (team == 0 ? -1.0 : 1.0); _taker.Y = W / 2; _taker.TX = _taker.X; _taker.TY = _taker.Y; }
            _scorer = null;
        }

        private void ExecuteRestart()
        {
            var kind = _restart; _restart = Restart.None; var t = _t[_restartTeam];
            var taker = _taker != null && _taker.OnPitch ? _taker : t.Pitch.FirstOrDefault();
            if (taker == null) { Loose(_restartX, _restartY, 0, 0, _restartTeam); return; }
            taker.X = _restartX + (taker.Team == 0 ? -0.8 : 0.8); taker.Y = Clamp(_restartY, 0.5, W - 0.5);
            _b.X = _restartX; _b.Y = _restartY; _b.State = BallState.Held; _b.Holder = taker; _b.LastTeam = _restartTeam; _deadPath.Clear();
            switch (kind)
            {
                case Restart.KickOff:
                {
                    var m = t.Pitch.Where(p => p != taker && !p.Gk).OrderBy(p => Dist(p, taker)).FirstOrDefault();
                    if (m != null) Pass(taker, m, false); else taker.NextDecision = _tm;
                    break;
                }
                case Restart.Corner: Cross(taker, true); break;
                case Restart.Penalty: Shoot(taker, ChanceType.Penalty, null); break;
                case Restart.FreeKick:
                {
                    double gx = Gx(taker.Team, taker.X), gy = Gy(taker.Team, taker.Y);
                    double dg = Dist(gx, gy, L, 34);
                    if (dg < 28 && Math.Abs(gy - 34) < 17) Shoot(taker, ChanceType.FreeKick, null);
                    else if (dg < 42) Cross(taker, false);
                    else taker.NextDecision = _tm;
                    break;
                }
                default: taker.NextDecision = _tm + 0.5; break;   // kale vuruşu, taç: normal karar (taç'ta şut yok)
            }
        }

        // =====================================================================
        // Davranış (hedef seçimi) ve hareket
        // =====================================================================
        private void Behave()
        {
            bool dead = _b.State == BallState.Dead;
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti]; var opp = _t[1 - ti]; var D = t.D;
                bool inPoss = _b.LastTeam == ti;
                double bx = Gx(ti, _b.X), by = Gy(ti, _b.Y);
                bool kickOff = dead && _restart == Restart.KickOff;
                bool celeb = dead && _scorer != null;
                // Gerçek ofsayt sınırı: kaleci dahil sondan ikinci rakip; top daha ilerideyse sınır toptur.
                double oppLine = OffsideLine(ti);
                var holder = _b.State == BallState.Held ? _b.Holder : null;
                var pitch = t.Pitch.ToList();
                var looseNear = _b.State == BallState.Loose ? Nearest(ti, _b.X, _b.Y, 20) : null;
                // presçiler (savunmada): topa en yakın iki saha oyuncusu
                PS press1 = null, press2 = null;
                if (!inPoss && !dead)
                {
                    // pres: tetik mesafesi 14–28 m (Press), ikinci presçi yalnızca Press ≥ 0,4; top kaybedildikten hemen sonra (geçiş) tetik Press ile 6 m'ye kadar uzar
                    double trigger = 14 + 14 * D.Press + (_tm - _turnoverAt < 4.0 ? 6 * D.Press : 0);
                    // havadan pasta ilk presçi varış noktasına gider (hava topunu karşılar), yerden pasta topa
                    bool air = _b.State == BallState.Flight && !_b.IsShot && _b.Lofted;
                    double px = air ? _b.FX1 : _b.X, py = air ? _b.FY1 : _b.Y;
                    foreach (var p in pitch.Where(p => !p.Gk).OrderBy(p => Dist(p.X, p.Y, px, py)).Take(2)) { if (press1 == null) press1 = p; else if (D.Press >= 0.4 || bx < 30) press2 = p; }   // kendi üçlüğümüzde ikinci presçi her zaman (ceza sahası savunması)
                    if (press1 != null && Dist(press1.X, press1.Y, px, py) > trigger) { press1 = null; press2 = null; }
                }
                // Destek üçgeni: geride emniyet, ileride bağlantı, yanda çıkış. Diğerleri dizilişi tutar.
                var support = inPoss && holder != null ? SupportRoles(t, holder, pitch) : new Dictionary<PS, int>();
                var supportTargets = new List<(double x, double y)>();
                var runners = new List<PS>();
                if (inPoss && holder != null && bx > 28 && bx < 82 && !holder.Gk && Nearest(1 - ti, holder.X, holder.Y, 3.0) == null)
                    foreach (var p in pitch.Where(p => p != holder && !p.Gk && p.Row <= 1 && !support.ContainsKey(p))
                        .OrderBy(p => Math.Abs(Gx(ti, p.X) - oppLine) + (p.Row == 0 ? 0 : 5) + Math.Abs(p.HY - by) * 0.15)
                        .Take(D.Forward >= 0.5 ? 2 : 1)) if (runners.Count == 0 || Math.Abs(runners[0].HY - p.HY) > 8) runners.Add(p);   // ikinci koşucu ayrı koridordan (aynı hizadaki forvet + hücum ortası yan yana hatta yapışmaz; ikincisi dizilişini tutar)
                double wantedShift = kickOff || celeb ? 0 : inPoss ? Clamp((bx - 36) * (0.55 + 0.25 * D.Forward), -20, 44)
                    : Clamp((bx - 36) * 0.65 + 3 - (7 - 6 * D.Press), -24, 36);   // savunma bloğu topla yükselir: top rakip yarı sahasındayken savunma hattı orta sahaya yakın, kendi üçlüğümüzdeyken topun 15 m gerisinde
                double wantedSide = kickOff ? 0 : (by - 34) * 0.15;
                t.ShapeShift += Clamp((wantedShift - t.ShapeShift) * 0.5, -4, 4);   // blok merkezi adımda en fazla 4 m (8 m/sn) kayar: hızlı ileri toplarda savunma geri koşar, ışınlanmaz
                t.ShapeSide += Clamp((wantedSide - t.ShapeSide) * 0.35, -1, 1);
                // adam alma (savunmada, top kendi üçlüğümüzde)
                var marked = new HashSet<PS>();
                foreach (var p in pitch)
                {
                    double tx, ty;
                    if (p.Gk)
                    {
                        tx = 1.5 + 4.0 * Clamp((bx - 45) / 60.0, 0, 1); ty = 34 + (by - 34) * 0.40;
                        if (p == holder) { Target(p, ti, Gx(ti, p.TX), Gy(ti, p.TY), 0); p.Sprint = false; continue; }
                        double lx = _b.State == BallState.Flight ? Gx(ti, _b.FX1) : bx, ly = _b.State == BallState.Flight ? Gy(ti, _b.FY1) : by;   // uçuşta varış noktası
                        bool rush = !dead && _b.State != BallState.Held && lx < 20 && (Nearest(ti, Gx(ti, lx), Gy(ti, ly), 99) == p || Dist(p.X, p.Y, Gx(ti, lx), Gy(ti, ly)) < 12 && !(_b.State == BallState.Flight && _b.IsShot));
                        if (rush) { tx = lx; ty = ly; p.Sprint = true; } else p.Sprint = false;
                        p.Chase = rush;
                        if (kickOff) { tx = 3; ty = 34; }
                        Target(p, ti, tx, ty, 0); continue;
                    }
                    // takım şekli: blok topla birlikte kayar — hücumda top takımın ortasında kalır (forvetler 15–25 m önde, defans 25–35 m geride), savunmada daha derin ve dar
                    double shift = kickOff || celeb ? 0 : t.ShapeShift;
                    double lat = kickOff ? 0 : t.ShapeSide;
                    double wide = inPoss ? 0.90 + 0.40 * D.Width : 0.60 + 0.25 * D.Press;
                    tx = p.HX + shift; ty = 34 + (p.HY - 34) * wide + lat;
                    if (kickOff) { tx = Math.Min(50, p.HX * 0.92); ty = p.HY; }
                    p.Sprint = false;
                    if (!inPoss && !dead)
                    {
                        p.SupportHolder = -1;
                        double line = Clamp(bx - (18 - 8 * D.Press), 11, 48);
                        if (p.Row >= 3) tx = Math.Min(tx, line + p.Slack);   // savunma hattı: topun 10–18 m gerisinde (Press yüksekse yüksek hat), en ileri orta çizgi; kişisel pay ±1,3 m
                        else if (p.Row == 2) tx = Math.Min(tx, line + (bx < 30 ? 6 + 4 * D.Press : 9 + 7 * D.Press));   // orta saha hattın 9–16 m önünde: blok sıkı; top kendi üçlüğümüzdeyken hatta yapışır
                        else if (p.Row == 1) tx = Math.Min(tx, line + 12 + 8 * D.Press);   // hücum ortası ve kanatlar savunmada orta sahanın hemen önüne iner (4-2-3-1 → 4-4-1-1): forvetle aynı noktaya yığılmaz
                        else tx = Math.Min(tx, line + 16 + 12 * D.Press);   // forvetler: düşük preste blokla birlikte geri (17 m), yüksek preste önde kalır (27 m)
                        if (Gx(ti, p.X) > tx + 4 && p.Row >= 2) p.Sprint = true;   // geçiş savunması: hedefinin önünde kalmış defans / orta saha koşarak geri döner
                        if (p == press1)
                        {
                            // topu tutanın önüne: topun 0,6 sn sonraki yeri; uçuşta varış noktası
                            double lead = _b.Holder != null ? 0.6 : 0.0;
                            if (_b.State == BallState.Flight && !_b.IsShot && _b.Lofted) { tx = Gx(ti, _b.FX1); ty = Gy(ti, _b.FY1); }
                            else if (_b.Holder != null) { tx = Gx(ti, _b.Holder.X + _b.Holder.VX * lead) - 2.1; ty = Gy(ti, _b.Holder.Y + _b.Holder.VY * lead); }   // topu tutanın 2 m kale tarafında durur, üstüne binmez
                            else { tx = bx; ty = by; }
                            p.Sprint = true;
                        }
                        else if (p == press2) { tx = bx - 7; ty = by + (by > 34 ? -4 : 4); p.Sprint = true; }   // ikinci presçi örter: topun 7 m gerisi, 4 m yanı — topu tutanın üstüne gitmez
                        else if ((p.Row >= 2 || p.Row == 1 && D.Press < 0.4) && bx < 32)
                        {
                            // ceza sahası çevresinde adam al: defans ve orta saha (düşük preste ikinci forvet de), kaleye 30 m içindeki rakip hücumcuları (en yakın, 10–12 m içinde) tutar
                            PS mark = null; double md = 10 + 4 * (0.5 - D.Press);
                            foreach (var o in opp.Pitch) { if (o.Gk || o.Row > (p.Row >= 3 ? 1 : 2) || marked.Contains(o) || Gx(ti, o.X) > 28) continue; double d = Dist(p, o); if (d < md) { md = d; mark = o; } }
                            if (mark != null)
                            {
                                // kale tarafında 2,2 m, top tarafında 0,8 m (pas hattını kapatır, üstüne yapışmaz)
                                marked.Add(mark); double mx2 = Gx(ti, mark.X), my2 = Gy(ti, mark.Y); double vx = bx - mx2, vy = by - my2, vl = Math.Sqrt(vx * vx + vy * vy); if (vl < 0.1) { vx = 0; vy = 0; vl = 1; }
                                tx = mx2 - 2.6 + vx / vl * 0.8; ty = my2 + vy / vl * 0.8;
                            }
                        }
                    }
                    else if (inPoss && !dead)
                    {
                        if (p == holder) { tx = Gx(ti, p.TX); ty = Gy(ti, p.TY); if (p.Carrying && Dist(p.X, p.Y, p.TX, p.TY) < 0.8) p.NextDecision = Math.Min(p.NextDecision, _tm); }   // taşıma hedefi kararla verildi; varınca yeni karar
                        else if (p == _b.Receiver) { tx = Gx(ti, _b.FX1); ty = Gy(ti, _b.FY1); p.Sprint = true; }
                        else
                        {
                            bool wing = p.Col == 0 || p.Col == 4; bool left = p.HY < 34;
                            double hx = holder != null ? Gx(ti, holder.X) : bx, hy = holder != null ? Gy(ti, holder.Y) : by;
                            // Hücum hatları topun gerisinde erimesin: önde derinlik, arada bağlantı, geride emniyet.
                            // Hücum hatları topun gerisinde erimesin (orta sahada kurulumda): önde derinlik, arada bağlantı, geride emniyet; son üçlükte ceza sahası kuralları geçerli.
                            if (!support.ContainsKey(p))
                            {
                                if (p.Row == 0) tx = Math.Max(tx, hx + 16);
                                else if (p.Row == 1) tx = Math.Max(tx, hx + (wing ? 2 : 8));   // kanat oyuncusu topla aynı hizaya inebilir (kanat değişimi için açık adres)
                                else if (p.Row == 2) tx = Math.Max(tx, hx - 5);
                            }
                            // genişlik: kanatlar top orta/son üçlükteyken çizgiye yakın durur (hücum enini açar)
                            if (wing && p.Row <= 2 && bx > 35) ty = left ? 14 - 10 * D.Width : 54 + 10 * D.Width;
                            // bindirme: aynı kanattaki kanat oyuncusu topla içeri girmişse bek dışından geçer
                            if (p.Row == 4 && wing && D.Forward >= 0.5 && !support.ContainsKey(p) && holder != null && holder != p && (hy < 34) == left && hx > 58 && Math.Abs(hy - 34) < 22 && (holder.Col == 0 || holder.Col == 4))
                            { tx = Math.Max(tx, hx + 10); ty = left ? 6 : 62; p.Sprint = true; }
                            // artçı savunma: iki stoper ve bir DM hücumda da geride kalır (kontraya karşı)
                            if ((p.Row == 4 && !wing) || (p.Row == 3 && p.Col == 2 && D.Forward < 0.7)) tx = Math.Min(tx, 38 + 12 * D.Forward + (bx - 36) * 0.3);
                            // bekler stoperlerle aynı çizgide beklemez: top orta / son üçlükteyken ileri çıkar — görevi stil ve mentaliteden (ileri + genişlik): Park the Bus topun 7 m gerisinde,
                            // Control Possession top hizasında, Wing Play / Gegenpress topun önünde; uzak kanattaki bek 8 m daha geride (içeri daralır); ofsayt çizgisi ve 88 m sınır
                            if (p.Row == 4 && wing && bx > 25)
                            {
                                double push = Clamp(0.4 + 0.8 * (D.Forward - 0.3) + 0.3 * (D.Width - 0.5), 0, 1);
                                bool nearSideFb = (by > 34) == (p.HY > 34);
                                double fb = bx - 10 + 22 * push - (nearSideFb ? 0 : 8);
                                tx = Math.Max(tx, Math.Min(fb, Math.Min(oppLine - 1, 88)));
                            }
                            if (support.TryGetValue(p, out int supportRole) && holder != null)
                            {
                                if (supportRole == 2) tx = Math.Max(tx, hx + 8);
                                var point = SupportPoint(p, holder, t, opp, tx, ty, supportRole, supportTargets, oppLine);
                                tx = point.x; ty = point.y; supportTargets.Add(point);
                            }
                            // Hat açma: destekçi / koşucu olmayan oyuncu pas hattındaki rakipten 3 m yana açılır.
                            if (!support.ContainsKey(p) && !runners.Contains(p) && holder != null && Dist(p, holder) < 30)
                            {
                                double lx = tx - hx, ly = ty - hy, ll = Math.Sqrt(lx * lx + ly * ly);
                                if (ll > 6)
                                {
                                    double side = 0; double bestD = 2.0;
                                    foreach (var o in opp.Pitch)
                                    {
                                        double ox = Gx(ti, o.X) - hx, oy = Gy(ti, o.Y) - hy; double tt = (ox * lx + oy * ly) / (ll * ll); if (tt < 0.1 || tt > 0.95) continue;
                                        double cross = (lx * oy - ly * ox) / ll; if (Math.Abs(cross) < bestD) { bestD = Math.Abs(cross); side = cross > 0 ? -1 : 1; }
                                    }
                                    if (side != 0) { tx += -ly / ll * 3 * side; ty += lx / ll * 3 * side; }
                                }
                            }
                            if (bx > 72 && p.Row <= (D.Forward >= 0.5 ? 2 : 1) && Math.Abs(by - 34) > 14)
                            {
                                // ceza sahasına giriş: forvet yakın direk, hücum ortası penaltı noktası, uzak kanat uzak direk
                                bool nearSide = (by > 34) == (p.HY > 34);
                                if (p.Row == 0 && !wing) { tx = 96 - 3 * Math.Abs(p.Col - 2); ty = (by > 34 ? 38 : 30) + 5 * (p.Col - 2); }   // aynı sıradaki forvetler ayrı noktalara
                                else if (p.Row == 1 && !wing) { tx = 88 - 2 * Math.Abs(p.Col - 2); ty = 34 + 6 * (p.Col - 2); }
                                else if (wing && !nearSide) { tx = 94; ty = by > 34 ? 26 : 42; }
                            }
                            // boşa koşu: topu tutan orta/son üçlükte ve baskısızken ileri oyuncular hatta yapışır (ara pas gelince hattın arkasına koşarlar)
                            if (runners.Contains(p))
                            {
                                tx = Math.Max(tx, oppLine - 1.0);
                                p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4;
                            }
                            // ofsayt: pas gelmeden hattın önüne geçme
                            if (p.Row <= 2) tx = Math.Min(tx, Math.Max(oppLine, bx) - 0.8);
                        }
                    }
                    if (celeb)
                    {
                        if (p.Team == _scorer.Team)
                        {
                            // kutlama türleri (golde seed'den seçilir): 0 köşe bayrağı · 1 tribün önü (çizgi) · 2 kale önü · 3 diz kayma, halka · 4 yedek kulübesi
                            bool near = Gy(ti, _b.Y) > 34;   // golün atıldığı taraf (takım bakışı)
                            double cx, cy;
                            switch (_celebKind)
                            {
                                case 0: cx = 100; cy = near ? 64 : 4; break;
                                case 1: cx = 86; cy = near ? 66 : 2; break;
                                case 2: cx = 99; cy = near ? 46 : 22; break;
                                case 3: cx = 84; cy = 34; break;
                                default: cx = 54; cy = 1.5; break;
                            }
                            if (p == _scorer) { tx = cx; ty = cy; p.Sprint = true; }
                            else if (!p.Gk)
                            {
                                // takım golü atanın çevresinde toplanır: halka (3–5 m), herkes kendi açısında
                                double sx = Gx(ti, _scorer.X), sy = Gy(ti, _scorer.Y);
                                double ang = p.Idx * 1.91 + _celebKind, r = 3.0 + (p.Idx % 3) * 1.0;
                                tx = sx + Math.Cos(ang) * r; ty = sy + Math.Sin(ang) * r; p.Sprint = true;
                            }
                        }
                    }
                    if (_b.State == BallState.Loose && p == looseNear) { tx = bx; ty = by; p.Sprint = true; }
                    if (dead && p == _taker && !kickOff) { tx = Gx(ti, _restartX) - 0.8; ty = Gy(ti, _restartY); }
                    else if (dead && (_restart == Restart.Corner || (_restart == Restart.FreeKick && L - Gx(_restartTeam, _restartX) < 42)))
                    {
                        // korner / son üçlük serbest vuruşu: hücumun ileri oyuncuları ceza sahasına, savunmanın gerideki oyuncuları önlerine
                        bool att = ti == _restartTeam;
                        if (att && p.Row <= 2 && p != _taker) { int k = p.Col; tx = 90 + 4 * Math.Sin(k * 1.7 + p.Row); ty = 24 + 20 * ((k + p.Row * 2) % 5) / 4.0; }
                        else if (!att && p.Row >= 2) { int k = p.Col; tx = 7 + 4 * Math.Sin(k * 1.3 + p.Row); ty = 24 + 20 * ((k + p.Row * 3) % 5) / 4.0; }
                    }
                    bool chasing = p == looseNear || p == press1 || p == press2 || p == _b.Receiver || (dead && p == _taker);
                    p.Chase = chasing;
                    bool actor = chasing || p == holder || celeb || kickOff;
                    if (!actor) { tx += p.NoiseX; ty += p.NoiseY; }
                    // Yerel ayrışma: bütün komşuların etkisini tek, sınırlı bir düzeltmede topla.
                    // Ardışık olarak komşunun öbür tarafına ışınlanan hedefler ve dizilişi bozan zincirleme itme yok.
                    if (!dead && !celeb && p != holder && p != _b.Receiver && p != looseNear)
                    {
                        double minSp = actor ? 3 : 7, ax = 0, ay = 0;
                        double px0 = Gx(ti, p.X), py0 = Gy(ti, p.Y), mvx = tx - px0, mvy = ty - py0, mvl = Math.Sqrt(mvx * mvx + mvy * mvy);
                        foreach (var q in pitch)
                        {
                            if (q == p || q.Gk) continue;
                            double qx = Gx(ti, q.X), qy = Gy(ti, q.Y), ddx = tx - qx, ddy = ty - qy, dq = Math.Sqrt(ddx * ddx + ddy * ddy);
                            if (dq < minSp)
                            {
                                if (dq < 0.1) { ddx = 0; ddy = p.Idx < q.Idx ? -1 : 1; dq = 1; }   // aynı noktadaki iki oyuncu zıt yönlere açılır
                                ax += ddx / dq * (minSp - dq); ay += ddy / dq * (minSp - dq);
                            }
                            // hedefler de çakışmasın (ikisi aynı noktaya koşmasın): rakibin hedefine göre yarım ağırlıkla
                            double qtx = Gx(ti, q.TX), qty = Gy(ti, q.TY), tdx = tx - qtx, tdy = ty - qty, dt2 = Math.Sqrt(tdx * tdx + tdy * tdy);
                            if (dt2 < minSp && !q.Gk) { if (dt2 < 0.1) { tdx = 0; tdy = p.Idx < q.Idx ? -1 : 1; dt2 = 1; } ax += tdx / dt2 * (minSp - dt2) * 0.5; ay += tdy / dt2 * (minSp - dt2) * 0.5; }
                            // omuz omuza koşu: şu an 3 m içindeki takım arkadaşıyla aynı yöne uzun koşuda yana açıl (koşu yönüne dik)
                            double cur = Dist(px0, py0, qx, qy);
                            if (cur < 3.0 && mvl > 8) { double side = p.Idx < q.Idx ? -1 : 1; ax += -mvy / mvl * 2.0 * side; ay += mvx / mvl * 2.0 * side; }
                        }
                        double al = Math.Sqrt(ax * ax + ay * ay), k = al > 2.5 ? 2.5 / al : 1;
                        tx += ax * k; ty += ay * k;
                    }
                    // Çullanma yok: presçi olmayan savunmacının hedefi topu tutanın 4 m içine düşüyorsa kale tarafına 4 m'ye çekilir (ikili mücadele presçinin işi; diğerleri pas hatlarını ve alanı tutar)
                    if (!inPoss && !dead && !chasing && holder != null && bx > 30)
                    {
                        double hx0 = Gx(ti, holder.X), hy0 = Gy(ti, holder.Y), dh = Dist(tx, ty, hx0, hy0);
                        if (dh < 4.0) { double ux = dh > 0.1 ? (tx - hx0) / dh : -1, uy = dh > 0.1 ? (ty - hy0) / dh : 0; if (ux > -0.3) { ux = -0.8; uy = Math.Sign(uy == 0 ? 1 : uy) * 0.6; } tx = hx0 + ux * 4.0; ty = hy0 + uy * 4.0; }
                    }
                    // Ayrışma düzeltmesi, topsuz ileri oyuncuyu ofsayt sınırının ötesine itmesin.
                    if (inPoss && !dead && p != holder && p != _b.Receiver && p != looseNear && p.Row <= 2)
                        tx = Math.Min(tx, Math.Max(oppLine, bx) - 0.8);
                    if (!p.Gk) tx = chasing ? Clamp(tx, 0.3, L - 0.3) : Clamp(tx, 6, 101);
                    Target(p, ti, tx, ty, actor ? 0 : p.React);
                }
            }
        }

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

        /// <summary>Destekçi kimliği her karede en yakına göre değişmez: top aynı oyuncudayken kısa süre sabit tutulur.</summary>
        private Dictionary<PS, int> SupportRoles(TS t, PS holder, List<PS> pitch)
        {
            if (t.SupportFor == holder.P.Id && _tm < t.SupportRefresh && t.Support.Keys.All(p => p.OnPitch && p != holder)) return t.Support;
            var result = new Dictionary<PS, int>(); int ti = t.Index;
            double hx = Gx(ti, holder.X), hy = Gy(ti, holder.Y);
            var candidates = pitch.Where(p => p != holder && !p.Gk && Dist(p, holder) < 36
                && !(p.Row == 0 && hx < 78)
                && !(p.Row == 4 && p.Col != 0 && p.Col != 4 && hx > 35)).ToList();
            // Emniyet: mümkünse orta / DM / bek; merkez stoper hücumda destek için öne çıkmaz.
            var safe = candidates.Where(p => p.Row >= 2).OrderBy(p =>
                Math.Abs(Gx(ti, p.X) - (hx - 12)) + Math.Abs(Gy(ti, p.Y) - hy) * 0.5
                + (Gx(ti, p.X) > hx ? 12 : 0)).FirstOrDefault();
            if (safe != null) result[safe] = 0;
            // En yakın üç oyuncunun tamamını geriye toplama: orta / hücum ortası bir ileri pas bağlantısı kurar.
            var link = candidates.Where(p => !result.ContainsKey(p) && p.Row <= 2).OrderBy(p =>
                Math.Abs(Gx(ti, p.X) - (hx + 10)) + Math.Abs(p.HY - hy) * 0.45
                + (p.Row == 0 ? 12 : 0)).FirstOrDefault();
            if (link != null) result[link] = 2;
            int side = hy < 12 ? 1 : hy > 56 ? -1 : link != null && link.HY < hy ? 1 : -1;
            var lateral = candidates.Where(p => !result.ContainsKey(p)).OrderBy(p =>
                Dist(p, holder) + Math.Abs(p.HY - (hy + side * 14)) * 0.65
                + ((p.HY - hy) * side < -3 ? 10 : 0)).FirstOrDefault();
            if (lateral != null) result[lateral] = side;
            // Az adam kalınca ileri bağlantı yoksa ikinci yan açı kullanılabilir.
            if (link == null)
            {
                var other = candidates.Where(p => !result.ContainsKey(p)).OrderBy(p => Dist(p, holder)
                    + Math.Abs(p.HY - (hy - side * 14)) * 0.65).FirstOrDefault();
                if (other != null) result[other] = -side;
            }
            t.Support = result; t.SupportFor = holder.P.Id; t.SupportRefresh = _tm + 3.0;
            return result;
        }

        /// <summary>Açık pas hattı + rakipten / arkadaştan uzaklık + mevki alanı. Destekler ileri, yan ve geri açıları paylaşır.</summary>
        private (double x, double y) SupportPoint(PS p, PS h, TS t, TS opp, double shapeX, double shapeY,
            int role, List<(double x, double y)> reserved, double line)
        {
            int ti = t.Index; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            double limit = Math.Max(hx, line) - 1.0;
            bool occupied = reserved.Any(q => Dist(q.x, q.y, p.SupportX, p.SupportY) < 6);
            if (p.SupportHolder == h.P.Id && p.SupportRole == role && _tm < p.SupportUntil
                && p.SupportX <= limit && !occupied && Nearest(1 - ti, Gx(ti, p.SupportX), Gy(ti, p.SupportY), 2.5) == null)
                return (p.SupportX, p.SupportY);
            double best = double.NegativeInfinity, bestX = shapeX, bestY = shapeY;
            for (int c = 0; c < 13; c++)
            {
                double cx, cy;
                if (c == 12) { cx = shapeX; cy = shapeY; }
                else if (role == 0) { cx = hx - 8 - 5 * (c % 3); cy = hy + (c / 3 - 1.5) * 7; }
                else if (role == 2) { cx = hx + 6 + 4 * (c % 3); cy = Clamp(34, hy - 14, hy + 14) + (c / 3 - 1.5) * 6; }
                else { cx = hx + (c % 4 == 0 ? -8 : c % 4 == 1 ? 0 : c % 4 == 2 ? 8 : 14); cy = hy + role * (9 + 5 * (c / 4)); }
                if (cx < 3 || cx > 101 || cy < 3 || cy > W - 3 || cx > limit) continue;
                double fromBall = Dist(hx, hy, cx, cy), tether = Dist(shapeX, shapeY, cx, cy);
                if (fromBall < 7 || fromBall > 34 || tether > (p.Row >= 3 ? 14 : 20)) continue;
                if (role == 0 && cx > hx - 4) continue;
                if (role == 2 && cx < hx + 5) continue;
                if (role != 0 && role != 2 && (cy - hy) * role < 5) continue;
                if (role != 0 && p.Row <= 1 && hx < 80 && cx < hx + 4) continue;
                // Kanat desteği içeri gelse de diğer kanada geçmez; dizilişin genişliğini kaybetmeyiz.
                if (p.Col == 0 && cy > 27 || p.Col == 4 && cy < 41) continue;
                double gx = Gx(ti, cx), gy = Gy(ti, cy);
                double open = LaneOpenTo(h, gx, gy, opp), enemy = 10;
                foreach (var o in opp.Pitch) enemy = Math.Min(enemy, Dist(o.X, o.Y, gx, gy));
                double crowd = 0;
                foreach (var q in t.Pitch) if (q != p && q != h)
                    crowd = Math.Max(crowd, Math.Max(0, 7 - Dist(q.X, q.Y, gx, gy)) / 7);
                foreach (var q in reserved) crowd = Math.Max(crowd, Math.Max(0, 9 - Dist(q.x, q.y, cx, cy)) / 9);
                double score = 1.5 * open + 0.8 * Math.Min(1, enemy / 7) - 1.6 * crowd - 0.025 * tether
                    - 0.012 * Dist(p.X, p.Y, gx, gy) + (role == 0 ? 0 : 0.28 * Clamp((cx - hx) / 14, -1, 1));
                if (enemy < 2.5) score -= 1;
                if (score > best) { best = score; bestX = cx; bestY = cy; }
            }
            p.SupportHolder = h.P.Id; p.SupportRole = role; p.SupportX = bestX; p.SupportY = bestY;
            p.SupportUntil = _tm + 1.8 + (p.Idx % 4) * 0.25;
            return (bestX, bestY);
        }

        /// <summary>Hedefi yazar; react > 0 ise eski hedeften yenisine o sürede kayar (herkes aynı anda, aynı yöne kıpırdamasın).</summary>
        private static void Target(PS p, int team, double tx, double ty, double react)
        {
            double gx = Gx(team, tx), gy = Gy(team, Clamp(ty, 1, W - 1));
            if (react <= 0) { p.TX = gx; p.TY = gy; return; }
            double k = Math.Min(1.0, Dt / react);
            p.TX += (gx - p.TX) * k; p.TY += (gy - p.TY) * k;
        }

        private void Move()
        {
            foreach (var p in _all)
            {
                if (!p.OnPitch) continue;
                if (((int)Math.Floor((_tm + p.Idx * 0.37) / 3.0)) != ((int)Math.Floor((_tm - Dt + p.Idx * 0.37) / 3.0))) { p.NoiseX = 0.75 * p.NoiseX + Gauss() * 0.35; p.NoiseY = 0.75 * p.NoiseY + Gauss() * 0.30; }
                double dx = p.TX - p.X, dy = p.TY - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
                bool sprint = p.Sprint || d > 18 || p == _b.Holder && d > 8;
                // tempo hedefe uzaklıkla sürekli değişir: yakın hedefe yürür (0,30), 10 m'den uzağa koşar (0,80), koşu istenmişse / çok uzaksa tam hız — herkes aynı hızda koşmaz
                double pace = sprint ? 1.0 : Clamp(0.30 + 0.05 * d, 0.30, 0.80);
                // yerinde durma: topla / rakiple ilgisi olmayan oyuncu hedefine 1 m yaklaşınca durur, hedef 2,5 m'den fazla uzaklaşınca yeniden yürür (sürekli kıpırdanma yok)
                bool actorNow = p.Chase || p == _b.Holder || p == _b.Receiver || p.Sprint;
                if (!actorNow) { if (p.Idle) { if (d > 2.5) p.Idle = false; } else if (d < 1.0) p.Idle = true; } else p.Idle = false;
                if (p.Idle) d = 0;
                double dribble = p == _b.Holder ? 0.70 + 0.10 * p.Comp[(int)Comp.Carry] / 20.0 + 0.08 * p.Comp[(int)Comp.Pace] / 20.0 : 1.0;   // topla koşmak yavaştır; iyi sürücü ve hızlı oyuncu daha az yavaşlar (0,70–0,88)
                double v = p.MaxSpeed * (0.75 + 0.25 * p.Energy / 100.0) * pace * dribble * (_tm < p.BeatenUntil ? 0.45 : 1.0);   // geçilen oyuncu dönerken yavaş
                // Varışta frenle; hız vektörü bir adımda ters dönmesin. Acceleration mevcut hız sınırına ek olarak kalkışı etkiler.
                double accel = 3.0 + 2.5 * p.P.Attributes.Fm(Attr.Acceleration) / 20.0;
                double wantedSpeed = d < 0.15 ? 0 : p.Chase ? Math.Min(v, d / Dt) : Math.Min(v, d / 0.85);   // topa / rakibe koşan frenlemez (son adımda tam hedefte durur, aşmaz): varış mesafesi müdahale menzilidir
                double wantVX = d > 0.01 ? dx / d * wantedSpeed : 0, wantVY = d > 0.01 ? dy / d * wantedSpeed : 0;
                double dvx = wantVX - p.VX, dvy = wantVY - p.VY, dv = Math.Sqrt(dvx * dvx + dvy * dvy);
                double oldSpeed = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                double rate = wantedSpeed < oldSpeed || p.VX * wantVX + p.VY * wantVY < 0 ? accel * 1.6 : accel;
                double k = dv < 0.001 ? 1 : Math.Min(1, rate * Dt / dv);
                p.VX += dvx * k; p.VY += dvy * k;
                double mx = p.VX * Dt, my = p.VY * Dt;
                if (d < 0.8 && mx * dx + my * dy > d * d) { mx = dx; my = dy; p.VX = p.VY = 0; }
                double step = Math.Sqrt(mx * mx + my * my);
                p.X = Clamp(p.X + mx, 0.2, L - 0.2); p.Y = Clamp(p.Y + my, 0.2, W - 0.2);
                p.Sprint = sprint || pace >= 0.85;
                // yorgunluk: koşulan metre (sprint pahalı), Stamina azaltır
                double stamina = p.P.Attributes.Fm(Attr.Stamina) / 20.0;
                p.Energy = Math.Max(0, p.Energy - step * (sprint ? 0.0075 : 0.0030) * (1.3 - 0.6 * stamina) * (p.Gk ? 0.4 : 1.0) - 0.0012 * Dt);
            }
            // Yalnızca gerçek yakın teması çöz: büyük daire itmeleri yerine adım başına küçük düzeltme.
            if (_b.State == BallState.Dead && _scorer != null) return;
            for (int i = 0; i < _all.Count; i++)
            {
                var a = _all[i]; if (!a.OnPitch) continue;
                for (int j = i + 1; j < _all.Count; j++)
                {
                    var b = _all[j]; if (!b.OnPitch) continue;
                    double dx = b.X - a.X, dy = b.Y - a.Y, d = Math.Sqrt(dx * dx + dy * dy);
                    double minD = a.Team == b.Team ? 1.5 : 1.2;
                    if (d >= minD) continue;
                    if (d < 0.01) { dx = 0.1 * ((i + j) % 2 == 0 ? 1 : -1); dy = 0.1; d = 0.141; }
                    double push = Math.Min(0.25, (minD - d) / 2), ux = dx / d, uy = dy / d;
                    bool aHold = _b.Holder == a || _b.Receiver == a, bHold = _b.Holder == b || _b.Receiver == b;
                    if (!aHold) { a.X -= ux * push * (bHold ? 2 : 1); a.Y -= uy * push * (bHold ? 2 : 1); }
                    if (!bHold) { b.X += ux * push * (aHold ? 2 : 1); b.Y += uy * push * (aHold ? 2 : 1); }
                    a.X = Clamp(a.X, 0.2, L - 0.2); a.Y = Clamp(a.Y, 0.2, W - 0.2);
                    b.X = Clamp(b.X, 0.2, L - 0.2); b.Y = Clamp(b.Y, 0.2, W - 0.2);
                }

            }
        }

        /// <summary>Noktanın (px,py) doğru parçasına (ax,ay)–(bx,by) uzaklığı.</summary>
        private static double SegDist(double px, double py, double ax, double ay, double bx, double by)
        {
            double vx = bx - ax, vy = by - ay, l2 = vx * vx + vy * vy; if (l2 < 1e-6) return Dist(px, py, ax, ay);
            double t = Clamp(((px - ax) * vx + (py - ay) * vy) / l2, 0, 1);
            return Dist(px, py, ax + vx * t, ay + vy * t);
        }

        private PS Nearest(int team, double x, double y, double within)
        {
            PS best = null; double bd = within;
            foreach (var p in _t[team].Pitch) { double d = Dist(p.X, p.Y, x, y); if (d < bd) { bd = d; best = p; } }
            return best;
        }

        // =====================================================================
        // Topu tutanın kararı
        // =====================================================================
        private void Decide()
        {
            var h = _b.Holder; if (h == null) return;
            var t = _t[h.Team]; var opp = _t[1 - h.Team];
            var pressOpp = Nearest(1 - h.Team, h.X, h.Y, h.Carrying && h.Committed ? 1.2 : 2.5);   // kararlı sürüşte rakip dibine gelmeden vazgeçmez
            var D = t.D;
            if (_tm < h.NextDecision && !(pressOpp != null && _tm >= h.NextDecision - 0.8)) return;
            double hx = Gx(h.Team, h.X), hy = Gy(h.Team, h.Y);
            bool pressured = pressOpp != null;
            var options = new List<(int kind, PS who, bool lofted, double u)>();   // 0 pas · 1 taşıma · 2 şut · 3 bekleme · 4 orta · 5 ara pas
            bool counter = _tm - _turnoverAt < 5.0;   // geçiş: top yeni kazanıldı, ileri seçeneklere prim (düşük presli takımlar kontrayı daha çok sever)
            double cf = counter ? 1.15 + 0.4 * (1 - D.Press) : 1.0;
            double oppLineH = OffsideLine(h.Team);
            foreach (var m in t.Pitch)
            {
                if (m == h) continue;
                double d = Dist(h, m);
                if (d < 4 || d > 55) continue;
                if (m.Gk && !(hx < 35 && pressured)) continue;
                double mx = Gx(h.Team, m.X);
                if (mx > L / 2 && mx > Math.Max(hx, oppLineH) + 0.3) continue;
                bool lofted = d > 40 - 12 * D.Direct;   // direkt oyunda daha kısa mesafeden havadan (28–40 m)
                double open = LaneOpen(h, m, opp, lofted);
                var rp = Nearest(1 - h.Team, m.X, m.Y, 6.0);
                double recv = rp == null ? 1.0 : 0.30 + 0.25 * D.Risk + (0.70 - 0.25 * D.Risk) * Clamp((Dist(rp, m) - 2.0) / 4.0, 0, 1);   // alıcı baskısı: 2 m'de markajlı (0,30–0,55), 6 m'de serbest
                if (mx > 84 && rp != null && Dist(rp, m) < 2.0) recv *= 0.8;
                double prog = (Gx(h.Team, m.X) - hx) / 30.0;
                double pf = 0.52 + (0.34 + 0.22 * D.Direct) * Clamp(prog, -1, 1) + (Gx(h.Team, m.X) > 70 && prog > 0.1 ? 0.15 : 0);   // direkt: ilerleme ödülü büyük; sabırlı: geri pas da iyi; son üçlüğe ileri pas primli
                // kesme pası (cut-back): kanattan / çizgi dibinden ceza sahası önüne ya da penaltı noktasına gelen arkadaşa yerden geri pas — en iyi pozisyonlardan biri, geri pas cezası yok
                bool cutBack = hx > 84 && Math.Abs(hy - 34) > 12 && mx > 76 && mx < 92 && Math.Abs(Gy(h.Team, m.Y) - 34) < 12 && !lofted;
                if (cutBack) pf = Math.Max(pf, 0.95);
                double distF = d > 35 ? 0.28 + 0.27 * D.Direct : d < 10 ? 0.6 + 0.04 * d : 1.0;   // çok kısa pas da, çok uzun pas da az tercih
                double q = 0.75 + 0.25 * m.Comp[(int)Comp.Create] / 20.0;
                double u = open * recv * pf * distF * q;
                if (lofted) u *= 0.25 + 0.25 * D.Direct;
                if (m.Gk) u *= 0.5;
                if (counter && prog > 0.2) u *= cf;
                if (Math.Abs(Gy(h.Team, m.Y) - 34) > 20 && rp == null && prog > -0.15 && mx > 30) u *= 1 + 0.30 * D.Width;   // kanatta boş adam: kanat değişimi / kanada açılma (genişlik düğmesi)
                // İlerlemeden aynı iki oyuncu arasında hemen gidip gelen paslar az değerlidir; baskıdan çıkış hâlâ seçilebilir.
                if (m.P.Id == h.ReceivedFrom && _tm - h.ReceivedAt < 6 && mx < hx + 3)
                    u *= pressured ? 0.80 : 0.55;
                // Kapalı bir yerden pas, yalnızca seçenek sayısı çok olduğu için kura kazanmasın.
                if (lofted || open > 0.08) options.Add((0, m, lofted, u));
                // ara pas: hatta yapışmış ileri oyuncuya hattın arkasına (koşuyla buluşur); risk hız ve hat açıklığıyla
                if (m.Row <= 1 && mx > 30 && mx < 97 && mx >= oppLineH - 6 && mx <= oppLineH + 0.3 && mx > hx + 3 && d < 42)
                {
                    double run = Math.Min(14, 105 - 6 - mx);
                    double gx2 = Gx(h.Team, mx + run), gy2 = m.Y;
                    double openT = LaneOpenTo(h, gx2, gy2, opp);
                    double pace = 0.6 + 0.4 * m.Comp[(int)Comp.Pace] / 20.0;
                    double gate = 0.45 - 0.25 * D.Risk; bool chip = openT < gate && oppLineH < 72 && d > 15;   // hat kapalıysa ve hattın arkasında alan varsa: aşırtma (havadan, kesilemez; alıcı koşarak alır)
                    double ut = (chip ? 0.62 : openT < gate ? 0 : openT) * pace * (0.48 + 0.27 * Math.Min(1, (mx + run - 60) / 40)) * cf * (0.8 + 0.2 * h.Comp[(int)Comp.Create] / 20.0) * (0.7 + 0.6 * D.Risk) * (chip ? 0.8 + 0.2 * h.Comp[(int)Comp.BuildUp] / 20.0 : 1.0);
                    if (ut > 0) options.Add((5, m, chip, ut));
                }
            }
            // Taşıma: sabit 10 m ileri değil, açık bir koridora kısa koşu.
            var carry = CarryPoint(h, opp);
            {
                double u = (0.14 + 0.46 * carry.space + 0.40 * Math.Max(0, carry.space - 0.6) / 0.4) * (0.55 + 0.45 * h.Comp[(int)Comp.Carry] / 20.0)   // önü boşsa (alan > 0,6) sürüş neredeyse kesin seçenek
                    * (hx < 85 ? 1.0 : 0.5) * (counter ? 0.9 + 0.25 * cf : 1.0) * (hx < 35 ? 0.8 + 0.4 * D.Risk : 1.0)
                    * (Math.Abs(hy - 34) > 20 && hx > 40 && carry.space > 0.5 ? 1.0 + 0.35 * D.Width : 1.0);   // kanatta önü açık oyuncu çizgi boyunca sürer
                if (_restart == Restart.None && _b.Holder == h && h.Gk) u = 0.02;
                options.Add((1, null, false, u));
            }
            // şut
            if (hx > 66 && !h.Gk)
            {
                double xg = Xg(h, ChanceType.BoxShot, out _);
                double dgoal = Dist(hx, hy, L, 34);
                if (dgoal < 34)
                {
                    double u = 2.4 * xg * (dgoal > 22 ? 0.5 + D.Risk : 1.0) + (hx > 88 ? 0.03 : 0)
                        + (!pressured && dgoal < 24 ? 0.04 : 0) + (options.All(o => o.u < 0.3) && xg > 0.05 ? 0.05 : 0);   // uzaktan şut risk düğmesiyle; boştaki oyuncu menzilde çeker
                    options.Add((2, null, false, u));
                }
            }
            // orta: kanattan son üçlükte
            if (hx > 68 && Math.Abs(hy - 34) > 14 && !h.Gk)
            {
                int inBox = t.Pitch.Count(p => p != h && Gx(h.Team, p.X) > 84 && Math.Abs(Gy(h.Team, p.Y) - 34) < 20);
                if (inBox > 0) options.Add((4, null, true, (0.16 + 0.06 * Math.Min(3, inBox) + 0.14 * h.Comp[(int)Comp.Cross] / 20.0) * (0.6 + 0.8 * D.Width) * (hx > 78 ? 1.0 : 0.7)));   // erken orta (68–78 m) daha az tercih
            }
            // uzaklaştırma: kendi üçlüğünde baskı altında uzun top ileri
            if (hx < 30 && pressured && !h.Gk)
            {
                var fw = t.Pitch.Where(p => !p.Gk && p != h).OrderByDescending(p => Gx(h.Team, p.X)).FirstOrDefault();
                if (fw != null) options.Add((0, fw, true, 0.30 + 0.45 * D.Direct));
            }
            // kaleci dağıtımı: kısa seçenek boşsa (25 m içinde, 6 m'de rakip yok) kısa; değilse orta üçlükteki en iyi kafacıya uzun (Direct uzunu sever)
            if (h.Gk)
            {
                bool shortFree = t.Pitch.Any(m => m != h && Dist(h, m) < 25 && Nearest(1 - h.Team, m.X, m.Y, 6.0) == null);
                var target = t.Pitch.Where(m => m != h && !m.Gk && Gx(h.Team, m.X) > 40 && Gx(h.Team, m.X) < 75).OrderByDescending(m => m.Comp[(int)Comp.Aerial] + m.Comp[(int)Comp.Heading]).FirstOrDefault();
                if (target != null) options.Add((0, target, true, 0.30 + 0.40 * D.Direct + (shortFree ? 0 : 0.35)));
            }
            double wait = pressured ? 0.06 : 0.20;
            options.Add((3, null, false, wait));   // bekleme: baskı altında neredeyse hiç
            // Pas seçenekleri en iyi dörde indirilir: sekiz güvenli pas tek taşıma / şut seçeneğine sekiz oyla üstün gelmesin.
            var passes = options.Where(o => o.kind == 0 || o.kind == 5).OrderByDescending(o => o.u).Skip(4).ToList();
            if (passes.Count > 0) options.RemoveAll(o => passes.Contains(o));
            double bestU = wait; foreach (var o in options) if (o.u > bestU) bestU = o.u;
            double tmp = 0.12, sum = 0; var w = new double[options.Count];
            for (int i = 0; i < options.Count; i++) { w[i] = Math.Exp((options[i].u - bestU) / tmp); sum += w[i]; }
            double r = Rnd() * sum; int pick = options.Count - 1;
            for (int i = 0; i < options.Count; i++) { r -= w[i]; if (r <= 0) { pick = i; break; } }
            var o2 = options[pick];
            switch (o2.kind)
            {
                case 0: Pass(h, o2.who, o2.lofted); break;
                case 1:
                {
                    h.TX = Gx(h.Team, carry.x); h.TY = Gy(h.Team, carry.y);
                    h.NextDecision = _tm + 2.0 * (1.15 - 0.30 * D.Tempo); h.Carrying = true; h.Committed = carry.space > 0.55;
                    break;
                }
                case 2: Shoot(h, ChanceType.BoxShot, null); break;
                case 4: Cross(h, false); break;
                case 5: ThroughBall(h, o2.who, o2.lofted); break;
                default:   // bekleme: dikilmez, topla güvenli yöne (yana / geriye de olur) 4 m sürüklenir, 0,7 sn sonra yeni karar
                {
                    var drift = SafeDrift(h, opp, 3.0);
                    h.TX = Gx(h.Team, drift.x); h.TY = Gy(h.Team, drift.y); h.NextDecision = _tm + 0.7; h.Carrying = false;
                    break;
                }
            }
        }

        /// <summary>Taşıma koridoru: beş açıda (±56°) önce 7 m'lik koridor ölçülür; koridor açıksa koşu uzar (alan 1 → 14 m: uzun sürüş), kapalıysa kısa kalır.</summary>
        private (double x, double y, double space) CarryPoint(PS h, TS opp)
        {
            int ti = h.Team; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            double best = double.NegativeInfinity, bx = hx, by = hy, bestSpace = 0;
            for (int i = -2; i <= 2; i++)
            {
                double angle = i * 28 * Math.PI / 180, cx = Clamp(hx + Math.Cos(angle) * 7, 2, L - 2), cy = Clamp(hy + Math.Sin(angle) * 7, 2, W - 2);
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
                double score = space + 0.12 * (cx - hx) / 7 - 0.03 * Math.Abs(i);
                if (score > best)
                {
                    // açık koridorda koşu uzar: 7 m'nin ötesi de boşsa 14 m'ye kadar (uzun sürüş)
                    double len = 7;
                    if (space > 0.45)
                    {
                        double fx = Clamp(hx + Math.Cos(angle) * 14, 2, L - 2), fy = Clamp(hy + Math.Sin(angle) * 14, 2, W - 2), room2 = 8;
                        foreach (var o in opp.Pitch) { double ox = Gx(ti, o.X), oy = Gy(ti, o.Y); if (ox < hx - 1.0) continue; room2 = Math.Min(room2, SegDist(ox, oy, cx, cy, fx, fy)); }
                        len = room2 > 4 ? 14 : room2 > 2.5 ? 10 : 7;
                    }
                    best = score; bx = Clamp(hx + Math.Cos(angle) * len, 2, L - 2); by = Clamp(hy + Math.Sin(angle) * len, 2, W - 2); bestSpace = space;
                }
            }
            return (bx, by, bestSpace);
        }

        /// <summary>Topla hareketi sürdürecek güvenli yön (her yöne sekiz aday, 4 m): rakiplerden uzak, geriye de olur; ileri hafif primli. Topu tutan hiçbir zaman dikilmez.</summary>
        private (double x, double y) SafeDrift(PS h, TS opp, double len, double forwardBias = 0.3, bool allowForward = true)
        {
            int ti = h.Team; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            double best = double.NegativeInfinity, bx = hx + 1, by = hy;
            for (int k = 0; k < 8; k++)
            {
                double angle = k * Math.PI / 4, cx = Clamp(hx + Math.Cos(angle) * len, 2, L - 2), cy = Clamp(hy + Math.Sin(angle) * len, 2, W - 2);
                if (Dist(hx, hy, cx, cy) < 1.5) continue;
                if (!allowForward && Math.Cos(angle) > 0.5) continue;   // ileri yönler kapalı (yana / geriye kontrol)
                double room = 9;
                foreach (var o in opp.Pitch) room = Math.Min(room, SegDist(o.X, o.Y, Gx(ti, hx), Gy(ti, hy), Gx(ti, cx), Gy(ti, cy)));
                double score = Math.Min(room, 6) + forwardBias * Math.Cos(angle) - (cx < 8 ? 3 : 0);   // yön serbest (ileri hafif primli), kendi kale önüne geri sürme yok
                if (score > best) { best = score; bx = cx; by = cy; }
            }
            return (bx, by);
        }

        /// <summary>Ara pas: alıcının hattın arkasındaki koşu noktasına yerden pas (alıcı koşarak buluşur; pas anında ofsayt kontrolü).</summary>
        private void ThroughBall(PS h, PS m, bool chip)
        {
            double mx = Gx(h.Team, m.X); double run = Math.Min(14, 105 - 6 - mx);
            double tx = Gx(h.Team, mx + run), ty = Clamp(m.Y + Gauss() * 1.0, 1, W - 1);
            if (!PassOffside(h, m)) return;
            var t = _t[h.Team]; t.Passes++;
            double d = Dist(h.X, h.Y, tx, ty); double speed = chip ? 15.0 : Clamp(13.0 + 0.12 * d, 12, 20);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = h.X; _b.FY0 = h.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.4, d / speed);
            _b.Lofted = false; _b.Chip = chip; _b.IsShot = false; _b.IsCross = false; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; _kick = true;
            h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Pas anında ofsayt: alıcı rakip yarı sahasında, topun ve sondan ikinci rakibin önündeyse rakibe serbest vuruş; false döner.</summary>
        private bool PassOffside(PS h, PS m)
        {
            double hx0 = Gx(h.Team, h.X), mx0 = Gx(h.Team, m.X);
            if (mx0 > 52.5 && mx0 > hx0 + 0.3)
            {
                var oppXs = _t[1 - h.Team].Pitch.Select(o => Gx(h.Team, o.X)).OrderByDescending(x => x).ToList();
                double line = oppXs.Count >= 2 ? oppXs[1] : oppXs.Count == 1 ? oppXs[0] : L;
                if (mx0 > line + 0.3)
                {
                    _t[h.Team].Stats.Offsides++;
                    Emit(MatchEventType.Turnover, 1 - h.Team, lane: LaneOf(h.Team, m.Y), phase: PhaseOf(h.Team, m.X), player: m.P.Id, text: $"Offside: {Surname(m.P.Name)}");
                    SetRestart(Restart.FreeKick, 1 - h.Team, m.X, m.Y, 3.0);
                    return false;
                }
            }
            return true;
        }

        /// <summary>Yerden pas koridoru: kesme menziliyle uyumlu risk, 3,5 m'den sonra açık hat.</summary>
        private static double GroundLaneOpen(double distance) => distance < 1.5 ? 0.03 : Clamp((distance - 1.5) / 3.5, 0, 1);

        /// <summary>Pas hattının açıklığı (noktaya): rakiplerin doğruya en yakın uzaklığı.</summary>
        private double LaneOpenTo(PS h, double bx, double by, TS opp)
        {
            double ax = h.X, ay = h.Y; double vx = bx - ax, vy = by - ay; double len2 = vx * vx + vy * vy; if (len2 < 0.01) return 1;
            double minD = 99;
            foreach (var o in opp.Pitch)
            {
                double t = ((o.X - ax) * vx + (o.Y - ay) * vy) / len2;
                if (t < 0.05 || t > 1.0) continue;
                double px = ax + vx * t, py = ay + vy * t; double d = Dist(o.X, o.Y, px, py);
                if (d < minD) minD = d;
            }
            return GroundLaneOpen(minD);
        }

        /// <summary>Pas hattının açıklığı: rakiplerin pas doğrusuna en yakın uzaklığı (havadan pasta yalnızca varış bölgesi).</summary>
        private double LaneOpen(PS h, PS m, TS opp, bool lofted)
        {
            double ax = h.X, ay = h.Y, bx = m.X, by = m.Y; double vx = bx - ax, vy = by - ay; double len2 = vx * vx + vy * vy; if (len2 < 0.01) return 1;
            double minD = 99;
            foreach (var o in opp.Pitch)
            {
                double t = ((o.X - ax) * vx + (o.Y - ay) * vy) / len2;
                if (t < (lofted ? 0.75 : 0.05) || t > 1.0) continue;
                double px = ax + vx * t, py = ay + vy * t; double d = Dist(o.X, o.Y, px, py);
                if (d < minD) minD = d;
            }
            return lofted ? Clamp(minD / 4.5, 0, 1) : GroundLaneOpen(minD);
        }

        private void Pass(PS h, PS m, bool lofted)
        {
            if (!PassOffside(h, m)) return;
            var t = _t[h.Team]; t.Passes++;
            // alıcının önüne: topun uçuş süresi kadar ilerisine (alıcı koşarak buluşur)
            double d0 = Dist(h, m);
            double speed = (lofted ? 17.0 : Clamp(12.0 + 0.14 * d0, 10, 22)) * (0.92 + 0.16 * t.D.Tempo);
            double lead = Math.Min(2.5, d0 / speed) * 0.6;   // alıcının yetişebileceği kadar öne
            double tx = m.X + m.VX * lead, ty = m.Y + m.VY * lead;
            double err = 0.8 * (1.35 - 0.7 * Eff(h, h.Comp[(int)Comp.BuildUp]) / 20.0) * (0.8 + 0.4 * t.D.Tempo);   // düşük tempo: daha isabetli
            tx += Gauss() * err; ty += Gauss() * err;
            tx = Clamp(tx, -0.5, L + 0.5); ty = Clamp(ty, -0.5, W + 0.5);
            double d = Dist(h.X, h.Y, tx, ty);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = h.X; _b.FY0 = h.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.3, d / speed);
            _b.Lofted = lofted; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; _kick = true;
            if (lofted && d > 30) t.Stats.LongBalls++;
            h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Orta (korner / kanat / serbest vuruş): ceza sahasına havadan; varışta hava düellosu, kazanan kafayı vurur.</summary>
        private void Cross(PS h, bool corner)
        {
            var t = _t[h.Team];
            var target = t.Pitch.Where(p => p != h && !p.Gk && Gx(h.Team, p.X) > 80).OrderByDescending(p => p.Comp[(int)Comp.Heading] + Rnd() * 6).FirstOrDefault()
                      ?? t.Pitch.Where(p => p != h && !p.Gk).OrderByDescending(p => Gx(h.Team, p.X)).FirstOrDefault();
            if (target == null) { h.NextDecision = _tm; return; }
            double tx = Gx(h.Team, 91 + Rnd() * 7), ty = Gy(h.Team, 26 + Rnd() * 16);
            double d = Dist(h.X, h.Y, tx, ty);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = h.X; _b.FY0 = h.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.8, d / 16.0);
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = true; _b.Receiver = target; _b.Passer = h; _b.LastTeam = h.Team; _b.Assist = h; _b.Chance = corner ? ChanceType.Corner : ChanceType.Header; _kick = true;
            t.Passes++; if (!corner) t.Crosses++; h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Ortadan gelen topu alan oyuncu kale yakınsa kafa/şut vurur.</summary>
        private bool HeaderChance(PS r)
        {
            double rx = Gx(r.Team, r.X);
            if (rx < 84 || Rnd() < 0.30) return false;   // %30: kafayla indirir, oyun sürer
            if (_b.Assist != null) { _b.Assist.Rec.ChancesCreated++; _b.Assist.Rec.Points += 0.10; }
            var assist = _b.Assist; var type = _b.Chance == ChanceType.Corner ? ChanceType.Corner : ChanceType.Header;
            _b.State = BallState.Held; _b.Holder = r; _b.LastTeam = r.Team;
            Shoot(r, type, assist);
            return true;
        }

        private void Clearance(PS d)
        {
            if (Gx(d.Team, d.X) < 12 && Rnd() < 0.18) { int att = 1 - d.Team; SetRestart(Restart.Corner, att, Gx(att, L - 0.3), d.Y < W / 2 ? 0.3 : W - 0.3, 6.0); return; }
            double tx = Gx(d.Team, Gx(d.Team, d.X) + 18 + Rnd() * 12), ty = Clamp(d.Y + Gauss() * 12, 2, W - 2);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = d.X; _b.FY0 = d.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.6, Dist(d.X, d.Y, tx, ty) / 15.0);
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Receiver = null; _b.Passer = d; _b.LastTeam = d.Team; _kick = true;
            if (_chain == null || _chain.Team != d.Team) StartChain(d.Team);
        }

        // =====================================================================
        // Müdahale, faul
        // =====================================================================
        private void Tackles()
        {
            var h = _b.Holder; if (h == null || _restart != Restart.None) return;
            var att = _t[h.Team]; var def = _t[1 - h.Team];
            foreach (var d in def.Pitch.Where(x => !x.Gk).OrderBy(x => Dist(x, h)).Take(2).ToList())
            {
                if (_b.State != BallState.Held || _b.Holder != h) break;
                if (_tm < d.TackleCd || _tm < d.BeatenUntil) continue;
                bool inBox = Gx(h.Team, h.X) > 88.5 && Math.Abs(Gy(h.Team, h.Y) - 34) < 20.16;
                // sürücüye karşı ikili mücadele: top ayakta hızlı ilerlerken (3 m/s'den hızlı) önündeki savunmacı 2,3 m'den müdahaleye girer, fırsat ×1,5
                bool dribbling = h.Carrying && Math.Sqrt(h.VX * h.VX + h.VY * h.VY) > 3.0 && Gx(h.Team, d.X) > Gx(h.Team, h.X) - 0.5;
                if (Dist(d, h) > (dribbling ? 2.3 : 2.0) || Rnd() > (inBox ? 0.18 : 0.28) * (dribbling ? 1.8 : 1.0)) continue;   // her adımda değil: müdahale fırsatı (ceza sahasında temkinli)
                d.TackleCd = _tm + 5.0;
                double A = Eff(h, h.Comp[(int)Comp.Carry]), D = Eff(d, d.Comp[(int)Comp.Defend]);
                double p = MatchRatings.Logistic(MatchRatings.Logit(0.45) + _c.MatchDuelSlope * (D - A));
                bool defWins = Rnd() < p;
                var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
                if (defWins) { d.Rec.DuelsWon++; h.Rec.DuelsLost++; d.Rec.Points += 0.04; h.Rec.Points -= 0.03; } else { h.Rec.DuelsWon++; d.Rec.DuelsLost++; h.Rec.Points += 0.04; d.Rec.Points -= 0.03; }
                Emit(MatchEventType.Step, h.Team, lane: lane, phase: phase, player: h.P.Id, other: d.P.Id, success: !defWins);
                // faul: müdahalede agresiflik ve Dirtiness'a göre
                double foul = _c.MatchFoulPct / 100.0 * (inBox ? 0.14 : 0.36) * (0.6 + 0.4 * d.P.Attributes.Fm(Attr.Aggression) / 20.0) * (0.8 + 0.4 * d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0);
                if (Rnd() < foul) { Foul(att, def, h, d, phase, lane); return; }
                if (defWins) { h.BeatenUntil = _tm + 1.5; h.TackleCd = _tm + 3.0; if (Rnd() < 0.6) Gain(d, true); else Loose(_b.X, _b.Y, (d.Team == 0 ? 1 : -1) * 2.0, Gauss() * 2.0, d.Team); }   // topu kaptıran 1,5 sn dönemez, 3 sn geri müdahale edemez (pinpon olmasın)
                else { d.BeatenUntil = _tm + 1.5; h.NextDecision = Math.Min(h.NextDecision, _tm + 0.3); }
            }
        }

        private void Foul(TS att, TS def, PS a, PS d, MatchPhase phase, Lane lane)
        {
            def.Stats.Fouls++; d.Rec.Fouls++; d.Rec.Points -= 0.02;
            Emit(MatchEventType.Foul, def.Index, lane: lane, phase: phase, player: d.P.Id, other: a.P.Id, text: $"Foul by {Surname(d.P.Name)} on {Surname(a.P.Name)}");
            double red = _c.MatchRedPct / 100.0 * (0.5 + d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0);
            double yellow = _c.MatchYellowPct / 100.0 * (0.7 + 0.6 * d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0) * (phase == MatchPhase.Create ? 1.3 : 1.0) * (def.In.Home ? 0.95 : 1.05) * (d.Rec.Yellow >= 1 ? 0.40 : 1.0);
            double r = Rnd();
            if (r < red) SendOff(def, d, "Red card", true);
            else if (r < red + yellow)
            {
                if (d.Rec.Yellow >= 1) SendOff(def, d, "Second yellow — red card", false);
                else { d.Rec.Yellow++; def.Stats.Yellows++; d.Rec.Points -= 0.10; Emit(MatchEventType.YellowCard, def.Index, player: d.P.Id, text: $"Yellow card: {Surname(d.P.Name)}"); }
            }
            double ax = Gx(att.Index, a.X), ay = Gy(att.Index, a.Y);
            if (ax > 88.5 && Math.Abs(ay - 34) < 20.16) SetRestart(Restart.Penalty, att.Index, Gx(att.Index, 94), 34, 4.0);
            else SetRestart(Restart.FreeKick, att.Index, a.X, a.Y, 4.0);
        }

        private void SendOff(TS t, PS p, string label, bool straight)
        {
            p.Rec.Red = true; t.Stats.Reds++; p.Rec.Points -= 0.60;
            p.OnPitch = false; p.Rec.OffSecond = (int)_tm;
            Emit(MatchEventType.RedCard, t.Index, player: p.P.Id, text: $"{label}: {Surname(p.P.Name)} ({t.Men} men)");
            if (p.Gk) ReplaceKeeper(t);
        }

        // =====================================================================
        // Şut
        // =====================================================================
        /// <summary>xG: uzaklık ve kale açısı; baskı; tür (kafa, penaltı, serbest vuruş sabit tabanlı).</summary>
        private double Xg(PS s, ChanceType type, out double pressure)
        {
            double sx = Gx(s.Team, s.X), sy = Gy(s.Team, s.Y);
            var m = Nearest(1 - s.Team, s.X, s.Y, 3.0);
            double md = m == null ? 99 : Dist(m, s);
            pressure = m == null ? 0 : Eff(m, m.Comp[(int)Comp.Defend]) - 12;
            if (type == ChanceType.Penalty) { pressure = 0; return _c.MatchXg[(int)ChanceType.Penalty]; }
            if (type == ChanceType.FreeKick) { pressure = 0; return _c.MatchXg[(int)ChanceType.FreeKick]; }
            double dg = Dist(sx, sy, L, 34);
            double a0 = Math.Atan2(GoalY0 - sy, L - sx), a1 = Math.Atan2(GoalY1 - sy, L - sx);
            double ang = Math.Abs(a1 - a0) * 180 / Math.PI;
            double xg = 0.78 * Math.Exp(-0.105 * dg) * (0.35 + 0.65 * Math.Min(1, ang / 35));
            if (type == ChanceType.Header || type == ChanceType.Corner) xg *= 0.5;
            if (_b.Holder == s && _tm - s.ReceivedAt < 0.7) xg *= 0.75;   // tek dokunuşla (aceleyle) vuruş: isabet düşer
            if (dg > 30) xg *= 0.5; else if (dg > 22) xg *= 0.7;
            if (md < 1.5) xg *= 0.55; else if (md < 3) xg *= 0.8;
            int crowd = 0; foreach (var o in _t[1 - s.Team].Pitch) if (!o.Gk && Dist(o, s) < 3.5) crowd++;
            if (crowd >= 2) xg *= 0.7;   // kalabalık ceza sahası: ikinci savunmacı da yakınsa
            xg /= 1 + 0.35 * Blockers(s);
            return Clamp(xg, 0.01, 0.6);
        }

        /// <summary>Şut çizgisinde duran rakip saha oyuncuları (kaleye giden koniyi kapatanlar).</summary>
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

        private void Shoot(PS shooter, ChanceType type, PS assist)
        {
            var att = _t[shooter.Team]; var def = _t[1 - shooter.Team];
            double sx = Gx(shooter.Team, shooter.X), sy = Gy(shooter.Team, shooter.Y);
            double dg = Dist(sx, sy, L, 34);
            if (type == ChanceType.BoxShot) type = dg > 25 ? ChanceType.LongShot : Math.Abs(sy - 34) > 12 && dg < 20 ? ChanceType.CutBack : sx > 94 && dg < 9 && Nearest(1 - shooter.Team, shooter.X, shooter.Y, 2.5) == null ? ChanceType.OneOnOne : ChanceType.BoxShot;
            double xg = Xg(shooter, type, out double pressure);
            double fin = Eff(shooter, type switch { ChanceType.Header => shooter.Comp[(int)Comp.Heading], ChanceType.Corner => shooter.Comp[(int)Comp.Heading], ChanceType.LongShot => shooter.Comp[(int)Comp.LongShot], ChanceType.Penalty => shooter.Comp[(int)Comp.Penalty], ChanceType.FreeKick => shooter.Comp[(int)Comp.FreeKick], _ => shooter.Comp[(int)Comp.Finish] });
            var gk = def.Gk;
            double gkv = gk == null ? 3 : Eff(gk, type == ChanceType.Header || type == ChanceType.Corner ? gk.Comp[(int)Comp.GkAerial] : gk.Comp[(int)Comp.GkStop]);
            if (def.Men < 11) pressure -= 1.5 * (11 - def.Men);
            double q = MatchRatings.Logistic(MatchRatings.Logit(xg) + _c.MatchFinishSlope * (fin - 12) - _c.MatchKeeperSlope * (gkv - 12) - _c.MatchPressureSlope * pressure);
            q = Clamp(q, 0.005, 0.95);
            att.Stats.Shots++; att.Stats.Xg += q; shooter.Rec.Shots++;
            if (_chain == null || _chain.Team != shooter.Team) StartChain(shooter.Team);
            _chain.Shot = true; _chain.Xg = Math.Max(_chain.Xg, q);
            if (q >= 0.20) { att.Stats.BigChances++; _chain.Highlight = Math.Max(_chain.Highlight, 3); } else _chain.Highlight = Math.Max(_chain.Highlight, 2);
            if (assist != null && type != ChanceType.Header && type != ChanceType.Corner) { assist.Rec.ChancesCreated++; assist.Rec.Points += 0.10; }
            ShotOutcome outcome;
            if (Rnd() < q) outcome = ShotOutcome.Goal;
            else
            {
                double onTarget = 0.28 + 0.015 * (fin - 10); if (type == ChanceType.Penalty) onTarget = 0.9;
                var blocker = type == ChanceType.Penalty || type == ChanceType.FreeKick ? null : Nearest(def.Index, shooter.X, shooter.Y, 2.5); int nb = blocker == null && type != ChanceType.Penalty && type != ChanceType.FreeKick ? Blockers(shooter) : 0;
                if (Rnd() < onTarget) { outcome = ShotOutcome.Saved; if (gk != null) { gk.Rec.Saves++; gk.Rec.Points += q >= 0.20 ? 0.30 : 0.15; } att.Stats.OnTarget++; shooter.Rec.OnTarget++; shooter.Rec.Points += 0.03; }
                else if ((blocker != null || nb > 0) && Rnd() < Math.Min(0.7, 0.30 + 0.15 * nb + (blocker != null ? 0.15 : 0))) { outcome = ShotOutcome.Blocked; att.Stats.Blocked++; }
                else outcome = ShotOutcome.Missed;
            }
            string who = Surname(shooter.P.Name), kind = ChanceLabel(type);
            if (outcome != ShotOutcome.Goal && q >= 0.20) shooter.Rec.Points -= 0.15;
            var lane = LaneOf(shooter.Team, shooter.Y);
            if (outcome == ShotOutcome.Goal)
            {
                att.Stats.OnTarget++; att.Stats.Goals++; shooter.Rec.OnTarget++;
                if (att.Index == 0) _r.HomeGoals++; else _r.AwayGoals++;
                shooter.Rec.Goals++; shooter.Rec.Points += type == ChanceType.Penalty ? 0.30 : 0.50;
                if (assist != null) { assist.Rec.Assists++; assist.Rec.Points += 0.30; }
                foreach (var p in def.Pitch) p.Rec.Points -= p.Gk ? 0.20 : p.Row >= 3 ? 0.08 : 0.03;
                _chain.Goal = true; _chain.Highlight = 4;
                Emit(MatchEventType.Goal, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: true, chance: type, xg: q, outcome: outcome,
                    text: $"GOAL! {who} ({kind}{(assist != null ? ", assist " + Surname(assist.P.Name) : "")}) — {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
            }
            else
            {
                string how = outcome == ShotOutcome.Saved ? $"saved by {(gk != null ? Surname(gk.P.Name) : "the keeper")}" : outcome == ShotOutcome.Blocked ? "blocked" : "off target";
                Emit(MatchEventType.Chance, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: false, chance: type, xg: q, outcome: outcome, text: $"{who} — {kind}, {how}");
            }
            // topun uçuşu: sonuca göre hedef
            double tx, ty; bool over = false;
            switch (outcome)
            {
                case ShotOutcome.Goal: tx = L + 1.2; ty = 34 + (Rnd() * 2 - 1) * 3.2; break;
                case ShotOutcome.Saved: tx = gk != null ? Gx(shooter.Team, gk.X) : L - 1.5; ty = gk != null ? Gy(shooter.Team, gk.Y) + (Rnd() * 2 - 1) * 1.5 : 34; break;
                case ShotOutcome.Blocked: tx = sx + 2.5; ty = sy + Gauss() * 1.5; break;
                default:   // dışarı: yarısı direğin yanından (en az 3,5 m dışarıdan — ekrandaki kale çizimi 10 m geniş, top kalenin içinden geçmiş görünmesin), yarısı üstten (kale ağzının üstünden aşar, 5–9 m geriye düşer)
                    if (Rnd() < 0.5) { tx = L + 1.5; ty = Rnd() < 0.5 ? GoalY0 - 3.5 - Rnd() * 7 : GoalY1 + 3.5 + Rnd() * 7; }
                    else { tx = L + 5 + Rnd() * 4; ty = 34 + (Rnd() * 2 - 1) * 3.0; over = true; }
                    break;
            }
            double gx = Gx(shooter.Team, tx), gy = Gy(shooter.Team, ty); double d = Dist(shooter.X, shooter.Y, gx, gy);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = shooter.X; _b.FY0 = shooter.Y; _b.FX1 = gx; _b.FY1 = gy; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.3, d / (type == ChanceType.Header || type == ChanceType.Corner ? 14.0 : 24.0));
            _b.Lofted = type == ChanceType.FreeKick; _b.Chip = over; /* üstten kaçan şut yükselir (aşırtma yüksekliği): gölgeyle okunur */ _b.IsShot = true; _b.IsCross = false; _b.Receiver = null; _b.Passer = shooter; _b.Outcome = outcome; _b.LastTeam = shooter.Team; _lastShotTeam = shooter.Team; _kick = true;
            shooter.TX = shooter.X; shooter.TY = shooter.Y; shooter.NextDecision = _tm + 2;
            if (outcome == ShotOutcome.Goal) { _scorer = shooter; _celebKind = _rng.Next(5); }
        }

        private void ShotLanded()
        {
            int team = _lastShotTeam; var def = _t[1 - team];
            switch (_b.Outcome)
            {
                case ShotOutcome.Goal:
                    // sevinç 7 sn (top ağda), sonra yiyen takım ortadan başlar
                    _b.State = BallState.Dead; _b.Holder = null; _restart = Restart.None; _deadPath.Clear(); EndChain();
                    _pendingKickOff = true; _restartTeam = 1 - team; _restartAt = _tm + 6 + Rnd() * 3;
                    break;
                case ShotOutcome.Saved:
                {
                    var gk = def.Gk;
                    if (gk != null && Rnd() < 0.60) { Gain(gk, true); gk.NextDecision = _tm + 2.5; }
                    else if (Rnd() < 0.45) SetRestart(Restart.Corner, team, Gx(team, L - 0.3), _b.Y < W / 2 ? 0.3 : W - 0.3, 6.0);
                    else Loose(_b.X - (team == 0 ? 6 : -6), Clamp(_b.Y + Gauss() * 5, 2, W - 2), (team == 0 ? -1 : 1) * 3, Gauss() * 2, team);
                    break;
                }
                case ShotOutcome.Blocked:
                    if (Rnd() < 0.22) SetRestart(Restart.Corner, team, Gx(team, L - 0.3), _b.Y < W / 2 ? 0.3 : W - 0.3, 6.0);
                    else Loose(_b.X, _b.Y, (team == 0 ? -1 : 1) * 3, Gauss() * 3, 1 - team);
                    break;
                default:
                    SetRestart(Restart.GoalKick, 1 - team, Gx(1 - team, 5.5), 34, 4.0);
                    break;
            }
        }
        // =====================================================================
        // Değişiklik, sakatlık, yorgunluk, bitiş
        // =====================================================================
        private void ReplaceKeeper(TS t)
        {
            var sub = t.Bench.FirstOrDefault(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper);
            if (sub != null && t.SubsLeft > 0)
            {
                var victim = t.Pitch.Where(x => !x.Gk).OrderBy(x => Eff(x, x.Comp[(int)Comp.Defend] + x.Comp[(int)Comp.Create])).First();
                Substitute(t, victim, sub, "GK"); return;
            }
            var stand = t.Pitch.Where(x => !x.Gk).OrderByDescending(x => x.P.HeightCm + x.Comp[(int)Comp.Aerial]).FirstOrDefault();
            if (stand != null) { stand.Gk = true; stand.Slot = "GK"; stand.Row = 5; stand.HX = 5; stand.HY = 34; Emit(MatchEventType.Substitution, t.Index, player: stand.P.Id, text: $"{Surname(stand.P.Name)} goes in goal"); }
        }

        private void InjuryCheck()
        {
            // sahiplik başına ‰1,3 ≈ 45 sn'de bir; adıma ölçekli
            double per = _c.MatchInjuryPerMille / 1000.0 * Dt / 45.0;
            foreach (var t in _t)
            {
                if (Rnd() >= per) continue;
                var pitch = t.Pitch.ToList(); if (pitch.Count == 0) continue;
                var w = pitch.Select(p => (0.5 + p.P.Hidden.Fm(HiddenAttr.InjuryProneness) / 20.0) * (1.0 + (100 - p.Energy) / 100.0)).ToList();
                double r = Rnd() * w.Sum(); PS hit = pitch[pitch.Count - 1];
                for (int i = 0; i < pitch.Count; i++) { r -= w[i]; if (r <= 0) { hit = pitch[i]; break; } }
                double s = Rnd(); var sev = s < 0.65 ? InjurySeverity.Light : s < 0.92 ? InjurySeverity.Medium : InjurySeverity.Serious;
                hit.Rec.Injury = sev;
                Emit(MatchEventType.Injury, t.Index, player: hit.P.Id, text: $"{Surname(hit.P.Name)} is injured ({Injuries.SeverityLabel(sev).ToLowerInvariant()})");
                var sub = BestSub(t, hit);
                if (sub != null && t.SubsLeft > 0) Substitute(t, hit, sub, hit.Slot);
                else if (hit.Gk) { hit.OnPitch = false; hit.Rec.OffSecond = (int)_tm; ReplaceKeeper(t); }
                else if (sev != InjurySeverity.Light || t.SubsLeft == 0 && Rnd() < 0.5) { hit.OnPitch = false; hit.Rec.OffSecond = (int)_tm; }
                else hit.Energy = Math.Min(hit.Energy, 45);
                if (_b.Holder == hit && !hit.OnPitch) Loose(_b.X, _b.Y, 0, 0, _b.LastTeam);
            }
        }

        private PS BestSub(TS t, PS outP)
        {
            var slot = Lineup.Slot(outP.Slot);
            return t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper == outP.Gk).OrderByDescending(b => slot == null ? b.P.Ovr : PositionFit.BestAtSlot(b.P, slot.Code).ovr).FirstOrDefault();
        }

        private void Substitute(TS t, PS outP, PS inP, string slotCode)
        {
            outP.OnPitch = false; outP.Rec.OffSecond = (int)_tm;
            var slot = Lineup.Slot(slotCode);
            inP.OnPitch = true; inP.Rec.OnSecond = (int)_tm; inP.Slot = slotCode; inP.Row = slot?.Row ?? 5; inP.Col = slot?.Col ?? 2; inP.Gk = slot != null && slot.IsGk;
            inP.HX = outP.HX; inP.HY = outP.HY; inP.X = Gx(t.Index, 52); inP.Y = Gy(t.Index, -0.5); inP.TX = outP.X; inP.TY = outP.Y;
            inP.Fam = slot == null ? 1.0 : MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(inP.P, slot));
            t.SubsLeft--;
            if (_b.Holder == outP) Loose(_b.X, _b.Y, 0, 0, _b.LastTeam);
            Emit(MatchEventType.Substitution, t.Index, player: inP.P.Id, other: outP.P.Id, text: $"Substitution ({t.In.Name}): {Surname(inP.P.Name)} for {Surname(outP.P.Name)}");
        }

        private void AutoSubs()
        {
            if (_tm < 58 * 60 || _b.State != BallState.Dead) return;
            foreach (var t in _t)
            {
                if (t.SubsLeft <= 0 || _tm - t.LastSubCheck < 300) continue;
                t.LastSubCheck = _tm;
                if (_tm > _r.TotalSeconds - 6 * 60) continue;
                var tired = t.Pitch.Where(p => !p.Gk && p.Energy < 62 - 0.1 * (_tm / 60 - 60)).OrderBy(p => p.Energy).FirstOrDefault();
                if (tired == null) continue;
                var sub = BestSub(t, tired); if (sub == null) continue;
                double outV = Eff(tired, tired.Comp[(int)Comp.BuildUp] + tired.Comp[(int)Comp.Defend]), inV = Eff(sub, sub.Comp[(int)Comp.BuildUp] + sub.Comp[(int)Comp.Defend]);
                if (inV < outV * 0.85) continue;
                Substitute(t, tired, sub, tired.Slot);
            }
        }

        private void Finish()
        {
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti]; int conceded = ti == 0 ? _r.AwayGoals : _r.HomeGoals; int scored = ti == 0 ? _r.HomeGoals : _r.AwayGoals;
                double result = scored > conceded ? 0.15 : scored < conceded ? -0.10 : 0.05;
                foreach (var p in t.All)
                {
                    var r = p.Rec; r.EnergyEnd = p.Energy;
                    if (p.OnPitch) r.OffSecond = -1;
                    if (r.OnSecond < 0) continue;
                    int mins = r.MinutesPlayed(_r.TotalSeconds);
                    if (conceded == 0 && (p.Gk || p.Row >= 3)) r.Points += 0.20;
                    r.Points += result;
                    if (mins < 30) r.Points *= 0.6;
                }
            }
        }

        // =====================================================================
        // Olaylar, kareler, yardımcılar
        // =====================================================================
        private void Emit(MatchEventType type, int team, Lane lane = Lane.Centre, MatchPhase phase = MatchPhase.BuildUp, int player = -1, int other = -1, bool success = false, ChanceType chance = ChanceType.BoxShot, double xg = 0, ShotOutcome outcome = ShotOutcome.Missed, string text = "")
        {
            var e = new MatchEvent { Second = Math.Min((int)_tm, _r.TotalSeconds), Type = type, Team = team, Lane = lane, Phase = phase, PlayerId = player, OtherId = other, Success = success, Chance = chance, Xg = xg, Outcome = outcome, Chain = _chain?.Index ?? 0, Text = text, HomeGoals = _r.HomeGoals, AwayGoals = _r.AwayGoals };
            _r.Events.Add(e);
            if (_chain != null && type != MatchEventType.KickOff && type != MatchEventType.HalfTime && type != MatchEventType.FullTime) _chain.Events.Add(e);
        }

        private void Record()
        {
            if (!KeepFrames) return;
            var f = new SimFrame { T = _tm, X = new float[_all.Count], Y = new float[_all.Count], BallX = (float)_b.X, BallY = (float)_b.Y, BallZ = (float)_b.Z, Holder = _b.Holder?.P.Id ?? -1, Receiver = _b.State == BallState.Flight ? (_b.Receiver?.P.Id ?? -1) : -1, Kick = _kick, Dead = _b.State == BallState.Dead };
            _kick = false;
            for (int i = 0; i < _all.Count; i++) { var p = _all[i]; f.X[i] = p.OnPitch ? (float)p.X : -1f; f.Y[i] = p.OnPitch ? (float)p.Y : -1f; }
            Frames.Add(f);
        }

        private static Lane LaneOf(int team, double y) { double ty = Gy(team, y); return ty < 22 ? Lane.Left : ty > 46 ? Lane.Right : Lane.Centre; }
        private static MatchPhase PhaseOf(int team, double x) { double tx = Gx(team, x); return tx < 35 ? MatchPhase.BuildUp : tx < 70 ? MatchPhase.Progress : MatchPhase.Create; }
        private static string ChanceLabel(ChanceType t) => t switch
        {
            ChanceType.Header => "header", ChanceType.OneOnOne => "one on one", ChanceType.CutBack => "cut-back", ChanceType.BoxShot => "shot from inside the box",
            ChanceType.LongShot => "long shot", ChanceType.Penalty => "penalty", ChanceType.FreeKick => "free kick", _ => "corner",
        };
        private static string Surname(string name) { int i = name.LastIndexOf(' '); return i < 0 ? name : name.Substring(i + 1); }
    }
}
