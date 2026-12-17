using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    /// <summary>
    /// MAÇ MOTORU (§9) — top sahipliği zinciri modeli. Maç, sırayla el değiştiren top sahipliklerinden oluşur; her sahiplik bir zincirdir:
    /// kurma (kendi üçlüğü) → ilerleme (orta) → yaratma (son üçlük) → şut. Her adım bir oyuncu–oyuncu düellosudur: hücum edenin bileşiği + takımın o
    /// koridordaki gücü, savunanınkine karşı lojistikle yarışır (MatchRatings). Stil/mentalite düğmeleri (tempo, direktlik, genişlik, pres, risk, ileri sayı)
    /// adımların hangi koridorda, kaç adımda ve ne riskle atıldığını; rakibin düğmeleri de topu nerede kaybettiğinizde ne olacağını (yüksek pres, kontra)
    /// belirler. Şut: pozisyon türünün temel xG'si + bitirici–kaleci–baskı düellosu. Rastgelelik: her düello zar, takım günlük formu, oyuncu tutarlılığı,
    /// ev sahibi/seyirci çarpanı. Yorgunluk enerjiyi eritir; fauller, kartlar, sakatlıklar, otomatik değişiklikler. Aynı girdi + seed → aynı maç.
    /// Çıktı: olay akışı (2D görsel ve yorum), zincirler (haylayt seçimi), istatistikler, oyuncu puanları.
    /// </summary>
    public sealed class MatchEngine
    {
        // ---------- iç durum ----------
        private sealed class PS
        {
            public Player P; public int Team; public string Slot; public int Row; public double[] Lane; public double[] Comp;
            public double Fam, Noise, Energy, Base; public bool OnPitch, Gk; public PlayerMatch Rec;
            public bool IsWide => Lane[0] >= 0.9 || Lane[2] >= 0.9;
        }
        private sealed class TS
        {
            public MatchTeamInput In; public int Index; public List<PS> All = new List<PS>(); public List<PS> Bench = new List<PS>();
            public MatchRatings.Dials D; public double DayForm, Boost, Coord = 1.0; public int SubsLeft = 5; public TeamStats Stats; public int Men => All.Count(p => p.OnPitch);
            public IEnumerable<PS> Pitch => All.Where(p => p.OnPitch);
            public PS Gk => All.FirstOrDefault(p => p.OnPitch && p.Gk);
            public int LastSubCheckSec = 0;
        }

        private readonly World _world;
        private readonly GameConfig _c;
        private Random _rng;
        private MatchReport _r;
        private TS[] _t;
        private int _sec, _chainNo, _half1, _half2;
        private MatchChain _chain;
        private bool _halfTime;
        private int _team; private MatchPhase _phase; private bool _counter;
        private List<MatchCommandRecord> _cmds = new List<MatchCommandRecord>();

        public MatchEngine(World world) { _world = world; _c = GameConfig.Current; }

        // ---------- canlı erişim (maç günü ekranı) ----------
        public MatchReport Report => _r;
        public int Clock => _sec;
        public bool Done { get; private set; }
        public bool Started => _r != null;
        /// <summary>Bir sonraki top sahipliğinin sırası — maç içi komutlar bu sıraya bağlanır.</summary>
        public int NextChain => _chainNo + 1;
        /// <summary>Devre arası işlendi mi (ilk yarının gerçek süresi ancak bundan sonra kesindir: yarıyı taşan sahiplik uzatmaya sayılır).</summary>
        public bool HalfTimeReached => _halfTime;
        public int SubsLeft(int team) => _t[team].SubsLeft;
        public MatchRatings.Dials Dials(int team) => _t[team].D;
        public IEnumerable<LivePlayer> Live(int team) => _t[team].All.Select(p => new LivePlayer { PlayerId = p.P.Id, Slot = p.Slot, OnPitch = p.OnPitch, Gk = p.Gk, Used = p.Rec.OnSecond >= 0, Row = p.Row, Energy = p.Energy, Rec = p.Rec });

        /// <summary>Maç seed'i: dünya seed'i + tarih + kulüpler (her kopyada aynı).</summary>
        public static int SeedFor(World world, Match m) => unchecked(world.Settings.Seed * 1_000_003 + world.MatchSalt * 48271 + (int)(m.Date.Ticks / TimeSpan.TicksPerDay) * 7919 + m.HomeClubId * 131 + m.AwayClubId * 17 + (int)m.Competition * 3 + m.Round);

        // =====================================================================
        /// <summary>Maçı baştan sona oynar (gün sonu simülasyonu).</summary>
        public MatchReport Play(MatchTeamInput home, MatchTeamInput away, int seed, IEnumerable<MatchCommandRecord> commands = null)
        {
            Begin(home, away, seed, commands);
            while (Step()) { }
            return _r;
        }

        /// <summary>Maçı kurar ve başlangıç vuruşunu yazar; Step ile sahiplik sahiplik ilerler (canlı ekran).</summary>
        public void Begin(MatchTeamInput home, MatchTeamInput away, int seed, IEnumerable<MatchCommandRecord> commands = null)
        {
            _rng = new Random(seed);
            _r = new MatchReport { Seed = seed, HomeName = home.Name ?? home.Club?.Name ?? "Home", AwayName = away.Name ?? away.Club?.Name ?? "Away" };
            _t = new[] { Build(home, 0), Build(away, 1) };
            _sec = 0; _chainNo = 0; Done = false; _halfTime = false;
            _cmds = commands?.OrderBy(c => c.Chain).ToList() ?? new List<MatchCommandRecord>();
            _half1 = 45 * 60 + 60 * (1 + _rng.Next(3)); _half2 = 45 * 60 + 60 * (2 + _rng.Next(5));
            _r.FirstHalfSeconds = _half1; _r.TotalSeconds = _half1 + _half2;
            Emit(MatchEventType.KickOff, 0, text: $"Kick-off: {_r.HomeName} v {_r.AwayName}");
            _team = 0; _phase = MatchPhase.BuildUp; _counter = false;   // ev sahibi başlar
        }

        /// <summary>Bir top sahipliği (gerekirse önce devre arası). Kayıtlı komutlar sahiplik sırasına gelince uygulanır. Maç bitince false.</summary>
        public bool Step()
        {
            if (_r == null || Done) return false;
            if (!_halfTime && _sec >= _half1)
            {
                _halfTime = true; _r.FirstHalfSeconds = _sec; _r.TotalSeconds = _sec + _half2;   // yarıyı taşan sahiplik uzatmaya sayılır; zaman geri gitmez
                Emit(MatchEventType.HalfTime, -1, text: $"Half-time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
                foreach (var t in _t) foreach (var p in t.All) if (p.OnPitch) p.Energy = Fitness.HalfTimeEnergy(p.P, p.Base, p.Energy, p.Rec.Injury.HasValue);
                _team = 1; _phase = MatchPhase.BuildUp; _counter = false;   // ikinci yarıyı deplasman başlatır
            }
            // kayıtlı komutlar (gün sonu tekrarı): bu sahiplikten önce
            while (_cmds.Count > 0 && _cmds[0].Chain <= _chainNo + 1)
            {
                var c = _cmds[0]; _cmds.RemoveAt(0);
                int team = _t[0].In.Club != null && _t[0].In.Club.Id == c.ClubId ? 0 : _t[1].In.Club != null && _t[1].In.Club.Id == c.ClubId ? 1 : -1;
                if (team < 0) continue;
                if (c.Kind == 0) ApplySub(team, c.A, c.B, out _);
                else ApplyTactic(team, (TacticStyle)c.A, (Mentality)c.B);
            }
            (_team, _phase, _counter) = Possession(_team, _phase, _counter);
            AutoSubs();
            if (_sec >= _r.TotalSeconds)
            {
                _sec = _r.TotalSeconds;
                Emit(MatchEventType.FullTime, -1, text: $"Full-time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
                Finish(); Done = true;
                return false;
            }
            return true;
        }

        /// <summary>Menajer değişikliği: çıkan sahada, giren yedekte ve daha önce girmemiş, hak var. Kaleci yalnızca kaleciyle.</summary>
        public bool ApplySub(int team, int outId, int inId, out string error)
        {
            error = null;
            var t = _t[team];
            var outP = t.All.FirstOrDefault(p => p.P.Id == outId && p.OnPitch);
            var inP = t.All.FirstOrDefault(p => p.P.Id == inId && !p.OnPitch && p.Rec.OnSecond < 0);
            if (outP == null) { error = "That player is not on the pitch."; return false; }
            if (inP == null) { error = "That player is not available on the bench."; return false; }
            if (t.SubsLeft <= 0) { error = "No substitutions left."; return false; }
            if (outP.Gk != inP.P.IsGoalkeeper) { error = outP.Gk ? "Only a goalkeeper can replace the goalkeeper." : "A goalkeeper can only replace the goalkeeper."; return false; }
            Substitute(t, outP, inP, outP.Slot);
            return true;
        }

        /// <summary>Menajer taktik değişikliği: stil/mentalite düğmeleri yeniden (eski motor; aşinalık değişmez — yarılanma kuralı kaldırıldı).</summary>
        public void ApplyTactic(int team, TacticStyle style, Mentality mentality)
        {
            var t = _t[team]; var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 };
            double fam = tac.Familiarity;
            var nt = new Tactic { Style = style, Mentality = mentality, Familiarity = fam };
            t.In.Tactic = nt;
            t.D = MatchRatings.DialsOf(nt);
            if (t.Men < 11) t.D.Forward = Math.Max(0, t.D.Forward - 0.15 * (11 - t.Men));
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
            ts.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, input.Tactic?.Familiarity ?? 100)) / 100.0;   // taktik aşinalığı: uyum
            var players = input.Players ?? (input.Club != null ? _world.PlayersOf(input.Club).ToList() : new List<Player>());
            var byId = players.ToDictionary(p => p.Id);
            var lineup = input.Lineup;
            if (lineup == null || lineup.StarterCount < 11)
            {
                lineup = input.Club != null ? Lineup.AutoPick(_world, input.Club) : lineup;
            }
            foreach (var kv in lineup.Slots.OrderBy(k => Lineup.Order(k.Value)))
            {
                if (!byId.TryGetValue(kv.Key, out var p)) continue;
                bool pitch = Lineup.IsPitchCode(kv.Value);
                var slot = Lineup.Slot(kv.Value);
                var ps = new PS
                {
                    P = p, Team = index, Slot = kv.Value, Row = slot?.Row ?? 5, Lane = MatchRatings.LaneWeights(kv.Value), Comp = MatchRatings.Compute(p),
                    Fam = pitch ? MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(p, slot)) : 1.0,
                    Noise = 1.0 + Gauss() * (0.01 + 0.06 * (1.0 - p.Hidden.Fm(HiddenAttr.Consistency) / 20.0)),
                    Base = Fitness.StartEnergy(p), Gk = slot != null && slot.IsGk, OnPitch = pitch,
                    Rec = new PlayerMatch { PlayerId = p.Id, Team = index, Slot = kv.Value, Started = pitch, OnSecond = pitch ? 0 : -1 },
                };
                ps.Energy = ps.Base;
                ts.All.Add(ps);
                if (!pitch) ts.Bench.Add(ps);
                _r.Players.Add(ps.Rec);
            }
            return ts;
        }

        private double Gauss() { double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble(); return Math.Sqrt(-2.0 * DMath.Log(u1)) * DMath.Cos(2.0 * Math.PI * u2); }
        private double Rnd() => _rng.NextDouble();

        /// <summary>Oyuncunun anlık etkin bileşiği: statik puan × aşinalık × enerji × form × moral × tutarlılık × takım günü × ev sahibi.</summary>
        private double Eff(PS p, double comp)
        {
            var t = _t[p.Team];
            return comp * p.Fam * MatchRatings.EnergyFactor(p.Energy) * MatchRatings.SharpnessFactor(p.P.Sharpness) * MatchRatings.MoraleFactor(p.P.Morale) * p.Noise * t.DayForm * t.Boost * t.Coord;
        }

        // =====================================================================
        // Top sahipliği zinciri
        // =====================================================================
        private (int team, MatchPhase phase, bool counter) Possession(int team, MatchPhase phase, bool counter)
        {
            var att = _t[team]; var def = _t[1 - team];
            _chain = new MatchChain { Index = ++_chainNo, Team = team, StartSecond = _sec, StartPhase = phase, Counter = counter };
            _r.Chains.Add(_chain); att.Stats.Chains++;
            if (counter) att.Stats.Counters++;
            var lane = PickLane(att, def, phase);
            Emit(MatchEventType.Possession, team, lane: lane, phase: phase, text: counter ? "Counter-attack" : "");
            bool wide = lane != Lane.Centre;
            int start = _sec;
            // sonraki sahipliğin varsayılanı: rakip kendi kurmasından başlar
            int nextTeam = 1 - team; MatchPhase nextPhase = MatchPhase.BuildUp; bool nextCounter = false;

            for (int guard = 0; guard < 12; guard++)
            {
                if (phase == MatchPhase.BuildUp)
                {
                    Tick(0, att);
                    if (Rnd() < att.D.Direct * 0.9)
                    {
                        // Uzun top: hedef forvet (hava) vs stoper (hava)
                        var target = Pick(att, MatchPhase.Create, lane, true, c => c[(int)Comp.Aerial], rowBias: 0);
                        var stopper = Pick(def, MatchPhase.Create, lane, false, c => c[(int)Comp.Aerial]);
                        if (target == null) { nextPhase = MatchPhase.Create; break; }
                        if (stopper == null) { phase = MatchPhase.Create; continue; }
                        att.Stats.LongBalls++;
                        bool ok = Duel(att, def, target, stopper, MatchPhase.Progress, lane, _c.MatchBaseLongBall, c => c[(int)Comp.Aerial], c => c[(int)Comp.Aerial], counter, MatchEventType.LongBall, pressScale: 0.7 + 0.5 * def.D.Press);
                        if (ok) { phase = MatchPhase.Create; continue; }
                        nextPhase = MatchPhase.Progress; break;               // ikinci top orta sahada rakibe
                    }
                    var a = Pick(att, phase, lane, true, c => MatchRatings.AttackComp(c, phase, wide, false));
                    var d = Pick(def, phase, lane, false, c => MatchRatings.DefendComp(c, phase, wide), pressScale: 0.4 + 0.8 * def.D.Press);
                    if (a == null) { nextPhase = MatchPhase.Create; break; }
                    if (d == null) { phase = MatchPhase.Progress; continue; }
                    if (Duel(att, def, a, d, phase, lane, _c.MatchBaseBuildUp, c => MatchRatings.AttackComp(c, phase, wide, false), c => MatchRatings.DefendComp(c, phase, wide), counter, MatchEventType.Step, pressScale: 0.4 + 0.8 * def.D.Press))
                    { phase = MatchPhase.Progress; continue; }
                    // yüksek preste kaybedilen top: rakip son üçlükte başlar
                    nextPhase = Rnd() < def.D.Press ? MatchPhase.Create : MatchPhase.Progress; break;
                }
                if (phase == MatchPhase.Progress)
                {
                    Tick(1, att);
                    var a = Pick(att, phase, lane, true, c => MatchRatings.AttackComp(c, phase, wide, false));
                    var d = Pick(def, phase, lane, false, c => MatchRatings.DefendComp(c, phase, wide));
                    if (a == null) { nextPhase = MatchPhase.Create; break; }
                    if (d == null) { phase = MatchPhase.Create; att.Stats.FinalThirdEntries++; continue; }
                    if (Duel(att, def, a, d, phase, lane, _c.MatchBaseProgress, c => MatchRatings.AttackComp(c, phase, wide, false), c => MatchRatings.DefendComp(c, phase, wide), counter, MatchEventType.Step))
                    { phase = MatchPhase.Create; att.Stats.FinalThirdEntries++; if (_chain.Highlight < 1) _chain.Highlight = 1; continue; }
                    if (FoulCheck(att, def, a, d, phase, lane)) { continue; }    // faul: sahiplik sürer (serbest vuruş)
                    nextPhase = MatchPhase.Progress; break;
                }
                if (phase == MatchPhase.Create)
                {
                    Tick(2, att);
                    var a = Pick(att, phase, lane, true, c => MatchRatings.AttackComp(c, phase, wide, false));
                    var d = Pick(def, phase, lane, false, c => MatchRatings.DefendComp(c, phase, wide), compact: 1.0 + 0.25 * (1.0 - def.D.Press));
                    if (a == null) { nextPhase = MatchPhase.Create; break; }
                    if (d == null) { a.Rec.ChancesCreated++; if (!Chance(att, def, a, lane, wide)) break; continue; }
                    if (Duel(att, def, a, d, phase, lane, _c.MatchBaseCreate, c => MatchRatings.AttackComp(c, phase, wide, false), c => MatchRatings.DefendComp(c, phase, wide), counter, MatchEventType.Step, compact: 1.0 + 0.25 * (1.0 - def.D.Press)))
                    {
                        a.Rec.ChancesCreated++; a.Rec.Points += 0.10;
                        bool again = Chance(att, def, a, lane, wide);
                        if (again) { phase = MatchPhase.Create; continue; }    // korner → yeniden pozisyon
                        break;                                                  // sahiplik bitti (gol / kurtarış / dışarı)
                    }
                    if (FoulCheck(att, def, a, d, phase, lane))
                    {
                        // son üçlükte faul: penaltı ya da serbest vuruş
                        if (lane == Lane.Centre && Rnd() < 0.07) { Shot(att, def, null, ChanceType.Penalty, Pick(att, MatchPhase.Create, lane, true, c => c[(int)Comp.Penalty], rowBias: -1) ?? a, lane); break; }
                        if (Rnd() < 0.45) { Shot(att, def, null, ChanceType.FreeKick, Pick(att, MatchPhase.Create, lane, true, c => c[(int)Comp.FreeKick], rowBias: -1) ?? a, lane); break; }
                        continue;
                    }
                    // yaratamadı: riskliyse uzaktan şut dener
                    if (Rnd() < 0.22 * att.D.Risk + 0.04) { Shot(att, def, null, ChanceType.LongShot, a, lane); break; }
                    // top kaybı: rakip kontraya çıkabilir (ileri çok oyuncu + direkt rakip)
                    double pc = Math.Max(0, Math.Min(0.8, 0.5 * def.D.Direct + 0.5 * att.D.Forward - 0.25));
                    if (Rnd() < pc) { nextPhase = MatchPhase.Progress; nextCounter = true; }
                    break;
                }
                break;
            }
            Tick(4, att);
            _chain.EndSecond = _sec;
            att.Stats.PossessionSeconds += _sec - start;
            Fatigue(_sec - start);
            InjuryCheck();
            return (nextTeam, nextPhase, nextCounter);
        }

        private Lane PickLane(TS att, TS def, MatchPhase phase)
        {
            // Öncelik genişlik düğmesinden; sonra koridor güç oranı (akıllı taktik: zayıf koridora yüklen)
            double wideP = 0.30 + 0.45 * att.D.Width;
            double[] prior = { wideP / 2, 1 - wideP, wideP / 2 };
            double[] w = new double[3];
            for (int l = 0; l < 3; l++)
            {
                var lane = (Lane)l; bool wide = l != 1;
                double a = TeamLane(att, phase, lane, true, c => MatchRatings.AttackComp(c, phase, wide, false), out _);
                double d = TeamLane(def, phase, lane, false, c => MatchRatings.DefendComp(c, phase, wide), out _);
                w[l] = prior[l] * DMath.Exp(0.15 * (a - d));
            }
            double r = Rnd() * (w[0] + w[1] + w[2]);
            return r < w[0] ? Lane.Left : r < w[0] + w[1] ? Lane.Centre : Lane.Right;
        }

        /// <summary>Takımın koridor gücü evrede: ağırlıklı ortalama × kapsama (ağırlık toplamı 1,2'nin altındaysa ceza).</summary>
        private double TeamLane(TS t, MatchPhase phase, Lane lane, bool attack, Func<double[], double> comp, out double cover, double pressScale = 1.0, double compact = 1.0)
        {
            double sw = 0, sv = 0; bool wide = lane != Lane.Centre;
            foreach (var p in t.Pitch)
            {
                if (p.Gk && !(attack && phase == MatchPhase.BuildUp)) continue;
                double w = p.Lane[(int)lane] * (attack ? MatchRatings.AttackWeight(phase, p.Row, wide) : MatchRatings.DefendWeight(phase, p.Row));
                if (p.Gk) w = 0.3;
                if (w <= 0) continue;
                sw += w; sv += w * Eff(p, comp(p.Comp)) * (p.Gk ? 1 : 1);
            }
            cover = sw;
            if (sw <= 0) return 4;
            double avg = sv / sw;
            double covF = Math.Sqrt(Math.Min(1.0, sw / 1.2));
            double fwd = attack && phase == MatchPhase.Create ? 0.65 + 0.7 * t.D.Forward : 1.0;   // ileri çıkan sayı: az oyuncuyla yaratmak zor
            return avg * covF * (attack ? fwd : pressScale * compact);
        }

        /// <summary>Evre/koridor için oyuncu seçimi: ağırlık = koridor × evre × bileşik (rowBias: forvete/creator'a eğim).</summary>
        private PS Pick(TS t, MatchPhase phase, Lane lane, bool attack, Func<double[], double> comp, double pressScale = 1.0, double compact = 1.0, int rowBias = 99)
        {
            bool wide = lane != Lane.Centre;
            var cands = new List<(PS p, double w)>();
            foreach (var p in t.Pitch)
            {
                if (p.Gk) continue;
                double w = p.Lane[(int)lane] * (attack ? MatchRatings.AttackWeight(phase, p.Row, wide) : MatchRatings.DefendWeight(phase, p.Row));
                if (rowBias == 0) w = (p.Row == 0 ? 1.0 : p.Row == 1 ? 0.5 : 0.1) * Math.Max(0.2, p.Lane[(int)lane] + 0.3);
                if (rowBias == -1) w = 1.0;   // duran top: en iyi vurucu
                if (w <= 0) continue;
                double v = comp(p.Comp);
                cands.Add((p, rowBias == -1 ? DMath.Pow(v, 6) : w * DMath.Pow(Math.Max(1, v), 2)));
            }
            if (cands.Count == 0) return t.Pitch.FirstOrDefault(p => !p.Gk) ?? t.Pitch.FirstOrDefault();   // takımda saha oyuncusu yoksa null (çağıran ele alır)
            double tot = cands.Sum(c => c.w), r = Rnd() * tot;
            foreach (var c in cands) { r -= c.w; if (r <= 0) return c.p; }
            return cands[cands.Count - 1].p;
        }

        /// <summary>Düello: P = lojistik(logit(taban) + eğim × (A − D)); A = 0,6 oyuncu + 0,4 takım koridoru. Kontrada savunma × 0,7.</summary>
        private bool Duel(TS att, TS def, PS a, PS d, MatchPhase phase, Lane lane, double basePr, Func<double[], double> ac, Func<double[], double> dc, bool counter, MatchEventType type, double pressScale = 1.0, double compact = 1.0)
        {
            double A = 0.6 * Eff(a, ac(a.Comp)) + 0.4 * TeamLane(att, phase, lane, true, ac, out _);
            if (phase != MatchPhase.Create && type == MatchEventType.Step) A += 1.0 * (0.5 - att.D.Direct);   // sabırlı pas oyunu topu daha az kaybeder
            double D = 0.6 * Eff(d, dc(d.Comp)) + 0.4 * TeamLane(def, phase, lane, false, dc, out _, pressScale, compact);
            if (counter) D *= 1.0 - 0.40 * def.D.Forward;   // kontra: rakip ileri çıkmıştı
            if (def.Men < 11) D *= 1.0 - 0.06 * (11 - def.Men);
            double p = MatchRatings.Logistic(MatchRatings.Logit(basePr) + _c.MatchDuelSlope * (A - D));
            bool ok = Rnd() < p;
            if (ok) { a.Rec.DuelsWon++; d.Rec.DuelsLost++; a.Rec.Points += 0.04; d.Rec.Points -= 0.03; } else { d.Rec.DuelsWon++; a.Rec.DuelsLost++; d.Rec.Points += 0.04; a.Rec.Points -= 0.03; }
            Emit(type, att.Index, lane: lane, phase: phase, player: a.P.Id, other: d.P.Id, success: ok);
            return ok;
        }

        // =====================================================================
        // Pozisyon ve şut
        // =====================================================================
        /// <summary>Yaratma başarılı: pozisyon türü seçilir, şutör ve savunmacı belirlenir, şut atılır. Dönüş: korner kazanıldıysa true (zincir sürer).</summary>
        private bool Chance(TS att, TS def, PS creator, Lane lane, bool wide)
        {
            ChanceType type;
            double r = Rnd();
            if (wide) { double h = 0.55 - 0.25 * att.D.Width, cb = 0.25 + 0.15 * att.D.Width; type = r < h ? ChanceType.Header : r < h + cb ? ChanceType.CutBack : ChanceType.BoxShot; }
            else
            {
                double oneOnOne = 0.22 + 0.15 * att.D.Direct;
                type = r < oneOnOne ? ChanceType.OneOnOne : r < oneOnOne + 0.45 ? ChanceType.BoxShot : r < oneOnOne + 0.58 ? ChanceType.CutBack : ChanceType.Header;
            }
            PS shooter = type switch
            {
                ChanceType.Header => Pick(att, MatchPhase.Create, Lane.Centre, true, c => c[(int)Comp.Heading], rowBias: 0),
                ChanceType.OneOnOne => Pick(att, MatchPhase.Create, Lane.Centre, true, c => 0.6 * c[(int)Comp.Finish] + 0.4 * c[(int)Comp.Pace], rowBias: 0),
                ChanceType.CutBack => Pick(att, MatchPhase.Create, Lane.Centre, true, c => c[(int)Comp.Finish]),
                _ => Rnd() < 0.5 ? creator : Pick(att, MatchPhase.Create, Lane.Centre, true, c => c[(int)Comp.Finish], rowBias: 0),
            };
            if (shooter == creator && type == ChanceType.Header) shooter = Pick(att, MatchPhase.Create, Lane.Centre, true, c => c[(int)Comp.Heading], rowBias: 0);
            if (shooter == null) return false;
            var outcome = Shot(att, def, creator == shooter ? null : creator, type, shooter, lane);
            if (outcome == ShotOutcome.Goal) return false;
            // Korner: kafa/cut-back pozisyonu gol olmadıysa bir olasılıkla köşe vuruşu (yeni pozisyon: korner)
            if (Rnd() < (type == ChanceType.Header || type == ChanceType.CutBack || outcome == ShotOutcome.Blocked ? 0.55 : outcome == ShotOutcome.Saved ? 0.30 : 0.0))
            {
                att.Stats.Corners++;
                Emit(MatchEventType.Corner, att.Index, lane: lane, phase: MatchPhase.Create, text: $"Corner to {att.In.Name}");
                var taker = Pick(att, MatchPhase.Create, lane, true, c => c[(int)Comp.Cross], rowBias: -1);
                var header = Pick(att, MatchPhase.Create, Lane.Centre, true, c => c[(int)Comp.Heading], rowBias: 0);
                if (taker == null || header == null) return false;
                if (header == taker) header = att.Pitch.Where(p => !p.Gk && p != taker).OrderByDescending(p => p.Comp[(int)Comp.Heading]).FirstOrDefault() ?? taker;
                var o2 = Shot(att, def, taker, ChanceType.Corner, header, Lane.Centre);
                if (o2 != ShotOutcome.Goal && Rnd() < 0.15) return true;   // korner kornere
            }
            return false;
        }

        /// <summary>Şut: q = lojistik(logit(xG) + bitirici − kaleci − baskı); sonra isabet / kurtarış / dışarı / blok.</summary>
        private ShotOutcome Shot(TS att, TS def, PS assist, ChanceType type, PS shooter, Lane lane)
        {
            Tick(3, att);
            double xg = _c.MatchXg[(int)type];
            double fin = type switch
            {
                ChanceType.Header => shooter.Comp[(int)Comp.Heading], ChanceType.Corner => shooter.Comp[(int)Comp.Heading],
                ChanceType.LongShot => shooter.Comp[(int)Comp.LongShot], ChanceType.Penalty => shooter.Comp[(int)Comp.Penalty], ChanceType.FreeKick => shooter.Comp[(int)Comp.FreeKick],
                _ => shooter.Comp[(int)Comp.Finish],
            };
            fin = Eff(shooter, fin);
            var gk = def.Gk;
            double gkv = gk == null ? 3 : Eff(gk, type == ChanceType.Header || type == ChanceType.Corner ? gk.Comp[(int)Comp.GkAerial] : gk.Comp[(int)Comp.GkStop]);
            PS marker = type == ChanceType.Penalty || type == ChanceType.FreeKick ? null : Pick(def, MatchPhase.Create, Lane.Centre, false, c => type == ChanceType.Header || type == ChanceType.Corner ? c[(int)Comp.Aerial] : c[(int)Comp.Defend]);
            double pressure = marker == null ? 0 : Eff(marker, type == ChanceType.Header || type == ChanceType.Corner ? marker.Comp[(int)Comp.Aerial] : marker.Comp[(int)Comp.Defend]) - 12;
            if (def.Men < 11) pressure -= 1.5 * (11 - def.Men);
            double q = MatchRatings.Logistic(MatchRatings.Logit(xg) + _c.MatchFinishSlope * (fin - 12) - _c.MatchKeeperSlope * (gkv - 12) - _c.MatchPressureSlope * pressure);
            q = Math.Max(0.005, Math.Min(0.95, q));
            att.Stats.Shots++; att.Stats.Xg += q; shooter.Rec.Shots++;
            _chain.Shot = true; _chain.Xg = Math.Max(_chain.Xg, q);
            if (q >= 0.20) { att.Stats.BigChances++; _chain.Highlight = Math.Max(_chain.Highlight, 3); } else _chain.Highlight = Math.Max(_chain.Highlight, 2);
            ShotOutcome outcome;
            if (Rnd() < q) outcome = ShotOutcome.Goal;
            else
            {
                double onTarget = 0.25 + 0.015 * (fin - 10);
                if (type == ChanceType.Penalty) onTarget = 0.9;
                if (Rnd() < onTarget) { outcome = ShotOutcome.Saved; if (gk != null) { gk.Rec.Saves++; gk.Rec.Points += q >= 0.20 ? 0.30 : 0.15; } att.Stats.OnTarget++; shooter.Rec.OnTarget++; shooter.Rec.Points += 0.03; }
                else if (type != ChanceType.Penalty && type != ChanceType.FreeKick && type != ChanceType.LongShot && Rnd() < 0.35) { outcome = ShotOutcome.Blocked; att.Stats.Blocked++; }
                else outcome = ShotOutcome.Missed;
            }
            string who = Surname(shooter.P.Name), kind = ChanceLabel(type);
            if (outcome != ShotOutcome.Goal && q >= 0.20) shooter.Rec.Points -= 0.15;   // büyük pozisyon kaçtı
            if (outcome == ShotOutcome.Goal)
            {
                att.Stats.OnTarget++; att.Stats.Goals++; shooter.Rec.OnTarget++;
                if (att.Index == 0) _r.HomeGoals++; else _r.AwayGoals++;
                shooter.Rec.Goals++; shooter.Rec.Points += type == ChanceType.Penalty ? 0.30 : 0.50;
                if (assist != null) { assist.Rec.Assists++; assist.Rec.Points += 0.30; }
                foreach (var p in def.Pitch) p.Rec.Points -= p.Gk ? 0.20 : p.Row >= 3 ? 0.08 : 0.03;   // yenilen gol
                _chain.Goal = true; _chain.Highlight = 4;
                Emit(MatchEventType.Goal, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: true, chance: type, xg: q, outcome: outcome,
                    text: $"GOAL! {who} ({kind}{(assist != null ? ", assist " + Surname(assist.P.Name) : "")}) — {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
            }
            else
            {
                string how = outcome == ShotOutcome.Saved ? $"saved by {(gk != null ? Surname(gk.P.Name) : "the keeper")}" : outcome == ShotOutcome.Blocked ? "blocked" : "off target";
                Emit(MatchEventType.Chance, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: false, chance: type, xg: q, outcome: outcome,
                    text: $"{who} — {kind}, {how}");
            }
            return outcome;
        }

        private static string ChanceLabel(ChanceType t) => t switch
        {
            ChanceType.Header => "header", ChanceType.OneOnOne => "one on one", ChanceType.CutBack => "cut-back", ChanceType.BoxShot => "shot from inside the box",
            ChanceType.LongShot => "long shot", ChanceType.Penalty => "penalty", ChanceType.FreeKick => "free kick", _ => "corner",
        };
        private static string Surname(string name) { int i = name.LastIndexOf(' '); return i < 0 ? name : name.Substring(i + 1); }

        // =====================================================================
        // Fauller, kartlar, sakatlıklar, değişiklikler, yorgunluk
        // =====================================================================
        /// <summary>Savunan düelloyu kazandıysa faul olasılığı (agresiflik, Dirtiness). Faul: sahiplik hücum edende kalır; sarı / ikinci sarı / kırmızı.</summary>
        private bool FoulCheck(TS att, TS def, PS a, PS d, MatchPhase phase, Lane lane)
        {
            double p = _c.MatchFoulPct / 100.0 * (0.6 + 0.4 * d.P.Attributes.Fm(Attr.Aggression) / 20.0) * (0.8 + 0.4 * d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0);
            if (Rnd() >= p) return false;
            def.Stats.Fouls++; d.Rec.Fouls++; d.Rec.Points -= 0.02;
            Emit(MatchEventType.Foul, def.Index, lane: lane, phase: phase, player: d.P.Id, other: a.P.Id, text: $"Foul by {Surname(d.P.Name)} on {Surname(a.P.Name)}");
            double red = _c.MatchRedPct / 100.0 * (0.5 + d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0);
            double yellow = _c.MatchYellowPct / 100.0 * (0.7 + 0.6 * d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0) * (phase == MatchPhase.Create ? 1.3 : 1.0) * (def.In.Home ? 0.95 : 1.05) * (d.Rec.Yellow >= 1 ? 0.40 : 1.0);   // sarısı olan dikkatli
            double r = Rnd();
            if (r < red) SendOff(def, d, "Red card", straight: true);
            else if (r < red + yellow)
            {
                if (d.Rec.Yellow >= 1) SendOff(def, d, "Second yellow — red card", straight: false);
                else { d.Rec.Yellow++; def.Stats.Yellows++; d.Rec.Points -= 0.10; Emit(MatchEventType.YellowCard, def.Index, player: d.P.Id, text: $"Yellow card: {Surname(d.P.Name)}"); }
            }
            Tick(4, att);
            return true;
        }

        private void SendOff(TS t, PS p, string label, bool straight)
        {
            p.Rec.Red = true; t.Stats.Reds++; p.Rec.Points -= 0.60;
            p.OnPitch = false; p.Rec.OffSecond = _sec;
            Emit(MatchEventType.RedCard, t.Index, player: p.P.Id, text: $"{label}: {Surname(p.P.Name)} ({t.Men} men)");
            t.D.Forward = Math.Max(0, t.D.Forward - 0.15);
            if (p.Gk) ReplaceKeeper(t);
        }

        /// <summary>Kaleci çıktı: yedek kaleci varsa ve değişiklik hakkı varsa girer; yoksa en uygun saha oyuncusu kaleye (GkStop düşük).</summary>
        private void ReplaceKeeper(TS t)
        {
            var sub = t.Bench.FirstOrDefault(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper);
            if (sub != null && t.SubsLeft > 0)
            {
                var victim = t.Pitch.Where(x => !x.Gk).OrderBy(x => Eff(x, x.Comp[(int)Comp.Defend] + x.Comp[(int)Comp.Create])).First();
                Substitute(t, victim, sub, "GK");
                return;
            }
            var stand = t.Pitch.Where(x => !x.Gk).OrderByDescending(x => x.P.HeightCm + x.Comp[(int)Comp.Aerial]).FirstOrDefault();
            if (stand != null) { stand.Gk = true; stand.Slot = "GK"; stand.Row = 5; stand.Lane = new[] { 0.0, 0.0, 0.0 }; Emit(MatchEventType.Substitution, t.Index, player: stand.P.Id, text: $"{Surname(stand.P.Name)} goes in goal"); }
        }

        private void InjuryCheck()
        {
            foreach (var t in _t)
            {
                if (Rnd() >= _c.MatchInjuryPerMille / 1000.0) continue;
                var pitch = t.Pitch.ToList(); if (pitch.Count == 0) continue;
                // yorgun ve sakatlığa yatkın oyuncu daha olası
                var w = pitch.Select(p => (0.5 + p.P.Hidden.Fm(HiddenAttr.InjuryProneness) / 20.0) * (1.0 + (100 - p.Energy) / 100.0)).ToList();
                double r = Rnd() * w.Sum(); PS hit = pitch[pitch.Count - 1];
                for (int i = 0; i < pitch.Count; i++) { r -= w[i]; if (r <= 0) { hit = pitch[i]; break; } }
                double s = Rnd(); var sev = s < 0.65 ? InjurySeverity.Light : s < 0.92 ? InjurySeverity.Medium : InjurySeverity.Serious;
                hit.Rec.Injury = sev;
                Emit(MatchEventType.Injury, t.Index, player: hit.P.Id, text: $"{Surname(hit.P.Name)} is injured ({Injuries.SeverityLabel(sev).ToLowerInvariant()})");
                // değişiklik: aynı bölgeye en uygun yedek; hak yoksa sahada kalır (enerji çöker) ya da kaleciyse yerine geçilir
                var sub = BestSub(t, hit);
                if (sub != null && t.SubsLeft > 0) Substitute(t, hit, sub, hit.Slot);
                else if (hit.Gk) { hit.OnPitch = false; hit.Rec.OffSecond = _sec; ReplaceKeeper(t); }
                else if (sev != InjurySeverity.Light || t.SubsLeft == 0 && Rnd() < 0.5) { hit.OnPitch = false; hit.Rec.OffSecond = _sec; }
                else hit.Energy = Math.Min(hit.Energy, 45);
            }
        }

        private PS BestSub(TS t, PS outP)
        {
            var slot = Lineup.Slot(outP.Slot);
            return t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper == outP.Gk)
                .OrderByDescending(b => slot == null ? b.P.Ovr : PositionFit.BestAtSlot(b.P, slot.Code).ovr)
                .FirstOrDefault();
        }

        private void Substitute(TS t, PS outP, PS inP, string slotCode)
        {
            outP.OnPitch = false; outP.Rec.OffSecond = _sec;
            var slot = Lineup.Slot(slotCode);
            inP.OnPitch = true; inP.Rec.OnSecond = _sec; inP.Slot = slotCode; inP.Row = slot?.Row ?? 5; inP.Lane = MatchRatings.LaneWeights(slotCode); inP.Gk = slot != null && slot.IsGk;
            inP.Fam = slot == null ? 1.0 : MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(inP.P, slot));
            t.SubsLeft--;
            Emit(MatchEventType.Substitution, t.Index, player: inP.P.Id, other: outP.P.Id, text: $"Substitution ({t.In.Name}): {Surname(inP.P.Name)} for {Surname(outP.P.Name)}");
        }

        /// <summary>Otomatik değişiklikler (yapay zekâ ve maç günü ekranı gelene kadar insan takımları): 60'tan sonra her ~5 dakikada yorgun/zayıf oyuncu; en çok 5.</summary>
        private void AutoSubs()
        {
            if (_sec < 58 * 60) return;
            foreach (var t in _t)
            {
                if (t.SubsLeft <= 0 || _sec - t.LastSubCheckSec < 300) continue;
                t.LastSubCheckSec = _sec;
                if (_sec > _r.TotalSeconds - 6 * 60) continue;
                var tired = t.Pitch.Where(p => !p.Gk && p.Energy < 62 - 0.1 * (_sec / 60 - 60)).OrderBy(p => p.Energy).FirstOrDefault();
                if (tired == null) continue;
                var sub = BestSub(t, tired);
                if (sub == null) continue;
                // yedek yerinde daha kötüyse ve fark büyükse girmesin
                double outV = Eff(tired, tired.Comp[(int)Comp.BuildUp] + tired.Comp[(int)Comp.Defend]);
                double inV = Eff(sub, sub.Comp[(int)Comp.BuildUp] + sub.Comp[(int)Comp.Defend]);
                if (inV < outV * 0.85) continue;
                Substitute(t, tired, sub, tired.Slot);
            }
        }

        private void Fatigue(int seconds)
        {
            if (seconds <= 0) return;
            foreach (var t in _t)
            {
                double press = 1.0 + 0.3 * t.D.Press;
                foreach (var p in t.Pitch)
                {
                    double rate = _c.MatchFatiguePerMinute * (1.3 - 0.6 * p.P.Attributes.Fm(Attr.Stamina) / 20.0) * (p.Gk ? 0.3 : press);
                    p.Energy = Math.Max(0, p.Energy - rate * seconds / 60.0);
                }
            }
        }

        private void Tick(int step, TS t)
        {
            double f = 1.35 - 0.7 * t.D.Tempo;
            double hold = step <= 1 ? 7.0 * (1.0 - t.D.Direct) * (1.0 - t.D.Tempo) : 0;   // sabırlı pas: top sahipliği süresi
            _sec += (int)Math.Round((_c.MatchStepSeconds[step] * f + hold) * (0.8 + 0.4 * Rnd()));
        }

        // =====================================================================
        private void Emit(MatchEventType type, int team, Lane lane = Lane.Centre, MatchPhase phase = MatchPhase.BuildUp, int player = -1, int other = -1, bool success = false, ChanceType chance = ChanceType.BoxShot, double xg = 0, ShotOutcome outcome = ShotOutcome.Missed, string text = "")
        {
            var e = new MatchEvent { Second = Math.Min(_sec, _r.TotalSeconds), Type = type, Team = team, Lane = lane, Phase = phase, PlayerId = player, OtherId = other, Success = success, Chance = chance, Xg = xg, Outcome = outcome, Chain = _chain?.Index ?? 0, Text = text, HomeGoals = _r.HomeGoals, AwayGoals = _r.AwayGoals };
            _r.Events.Add(e);
            if (_chain != null && type != MatchEventType.KickOff && type != MatchEventType.HalfTime && type != MatchEventType.FullTime) _chain.Events.Add(e);
        }

        /// <summary>Maç sonu: puanlara sonuç (galibiyet +0,15 · beraberlik +0,05 · yenilgi −0,10), gol yememe (kaleci/defans +0,20), kısa süre oynayanda etkiler ×0,6; enerji.</summary>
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
    }
}
