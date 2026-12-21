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
        // Maç başındaki kalite referansı
        // =====================================================================
        private bool _qOn; private double _qMean;   // kalite kontrastı: açık mı, maçın ilk 22'sinin OVR ortalaması

        /// <summary>KALİTE KONTRASTI (GameConfig.MatchQualityContrast = k; karar — Motor §3.6, §23.17): maç başında her oyuncunun bütün nitelikleri yuvarla((k − 1) × (OVR − maçın ilk 22'sinin OVR ortalaması))
        /// iç puan kayar (1–99'a kırpılır); bileşikler (Comp) ve motorun doğrudan okuduğu nitelikler (PS.A) bu kopyadan gelir. Denk takımların maçı değişmez, fark büyüdükçe güçlü taraf daha net üstün olur.
        /// k = 1: kapalı — oyuncunun kendi nitelikleri. Ortalama iki takımın kağıttaki ilk 11'indendir (Build ile aynı kadro çözümü); maç boyunca sabittir, yedek aynı ortalamayla girer. Zar çekmez.</summary>
        private void SetQualityMean(MatchTeamInput home, MatchTeamInput away)
        {
            _qOn = Math.Abs(_c.MatchQualityContrast - 1.0) > 1e-9; _qMean = 0;
            if (!_qOn) return;
            double sum = 0; int n = 0;
            foreach (var input in new[] { home, away })
            {
                var players = input.Players ?? (input.Club != null ? _world.PlayersOf(input.Club).Concat(_world.YouthOf(input.Club)).ToList() : new List<Player>());
                var byId = new Dictionary<int, Player>(); foreach (var q in players) byId[q.Id] = q;
                var lineup = input.Lineup;
                if (lineup == null || lineup.Slots.Count(kv => Lineup.IsPitchCode(kv.Value) && byId.ContainsKey(kv.Key)) < 11) lineup = input.Club != null ? Lineup.AutoPick(_world, input.Club) : lineup;
                if (lineup == null) continue;
                foreach (var kv in lineup.Slots.OrderBy(k => k.Key)) if (Lineup.IsPitchCode(kv.Value) && byId.TryGetValue(kv.Key, out var p)) { sum += p.Ovr; n++; }
            }
            if (n == 0) { _qOn = false; return; }
            _qMean = sum / n;
        }

        /// <summary>Oyuncunun maçtaki nitelikleri: kalite kontrastı kapalıyken ya da kayma 0 iken kendi nitelikleri, değilse kaydırılmış kopya (SetQualityMean).</summary>
        private Attributes QualityAttrs(Player p)
        {
            if (!_qOn) return p.Attributes;
            int d = (int)Math.Round((_c.MatchQualityContrast - 1.0) * (p.Ovr - _qMean));
            return d == 0 ? p.Attributes : p.Attributes.Shifted(d);
        }

        /// <summary>Yorgunluk 0–1: enerji 72'nin üstünde 0, 20'de 1 (doğrusal). Hareketin her yanına işler — en yüksek hız (−%28'e kadar), ivme (−%25), sprint deposu (iki kat hızlı boşalır, yarı hızda dolar; sprint tabanı −0,10),
        /// pres tetiği (−%40: yorgun presçi uzaktan koşmaz), ikinci presçi menzili, hattın arkasına koşucu seçimi (yorgun forvet sona kalır), markajdan sıyrılma sıklığı (bekleme ×2'ye kadar), sürüş payı (−%35) ve sürüş seçeneği (−%25), topla hızlanma (−%50).
        /// Maç sonunda ~50 enerjide (yorgunluk 0,42) hız ×0,88, pres menzili ×0,83; düşük dayanıklılıkta 35'te (0,71) hız ×0,80; taze giren oyuncu ×1,0 — fark gözle görülür.</summary>
        private static double Tire(PS p) => Clamp((p.Cfg.MatchTireFrom - p.Energy) / p.Cfg.MatchTireSpan, 0, 1);
        // Gönüllü koşulara katılım. Enerji azaldığında yüksek azmin ek katkısı da azalır.
        private static double WorkDrive(PS p)
        {
            double drive = Clamp((p.A.Fm(Attr.WorkRate) - 12) / 10.0, -1, 1);
            return drive > 0 ? drive * (1 - 0.65 * Tire(p)) : drive;
        }

        /// <summary>Anlık etkin bileşik: statik × aşinalık × enerji × moral × maç günü rastgelesi × form (son 5 maç × form yıldızı) × takım günü × ev sahibi.</summary>
        private double Eff(PS p, double comp) => Adjusted(p, comp, MatchRatings.EnergyFactor(p.Energy));

        // Ritim doğrudan hareketin zamanlamasına girer, tüm özellikleri çarpmaz.
        private static double RhythmGap(PS p) => Clamp((p.Cfg.MatchRhythmFull - p.P.Sharpness) / p.Cfg.MatchRhythmFull, 0, 1);

        // Kısa karar penceresinde hazırlık süresi önem kazanır. Anında vurma seçeneğini kapatma.
        private static double ActionDelay(PS p, double pressure) =>
            RhythmGap(p) * (0.035 + 0.16 * pressure) * (1.15 - 0.30 * p.A.Fm(Attr.Decisions) / 20.0);

        private double Execution(PS p, double skill, double pressure)
        {
            double loss = 1 - MatchRatings.EnergyFactor(p.Energy);
            double stress = Clamp(pressure, 0, 1);
            double timing = RhythmGap(p) * (_c.MatchRhythmExecOpen + _c.MatchRhythmExecPress * stress);
            return Adjusted(p, skill * (1 - timing), 1 - loss * (_c.MatchEnergyOpenShare + _c.MatchEnergyPressShare * stress));
        }

        private double Adjusted(PS p, double comp, double energy)
        {
            var t = _t[p.Team];
            return comp * p.Fam * energy * p.MoraleF * MatchRatings.MatchDay(p.Noise, t.DayForm) * p.Form * t.Boost * p.MoodF;
        }

        // 12 referans düzeyi. Bu değer teknik yeteneğin yerine geçmez.
        // Atanmamış gizli nitelik nötrdür. Rövanşta toplam skora bakılır.
        private static double Personality(PS p, HiddenAttr key)
        {
            var hidden = p.P.Hidden;
            return hidden == null || hidden[key] == 0 ? 0 : (hidden.Fm(key) - 10) / 10.0;
        }

        private double Occasion(PS p, bool penalty)
        {
            int margin = _r.HomeGoals - _r.AwayGoals;
            if (_ko != null) margin += _ko.HomeCarry - _ko.AwayCarry;
            double late = Math.Abs(margin) <= 1 ? Clamp(1 - (_r.TotalSeconds - _tm) / 900.0, 0, 1) : 0;
            // Baskı niteliği, aynı ortamda kimin sakin kalacağını belirler.
            // Yüksek seyirci doluluğu özellikle deplasmanda ve yakın skorda hissedilir.
            double crowd = HomeFill * (p.Team == 0 ? 0.10 : 0.30) * (Math.Abs(margin) <= 1 ? 1 : 0.35);
            double pressure = penalty ? 1 : late + (1 - late) * crowd;
            // Aynı maç hem derbi hem final olabilir. En yüksek ağırlık kullanılır.
            double big = _t[0].In.Final ? 1 : _derby ? 0.70 : 0;
            if (_ko != null) big = Math.Max(big, 0.50);
            if (big > 0) big += (1 - big) * pressure;
            if (pressure == 0 && big == 0) return 0;
            return 0.65 * pressure * Personality(p, HiddenAttr.Pressure)
                + 0.45 * big * Personality(p, HiddenAttr.ImportantMatches);
        }

        private double ComposureEdge(PS p) =>
            Clamp((p.A.Fm(Attr.Composure) - 12 + Occasion(p, false)) / 10.0, -1, 1);

        // Hemen yanındaki rakip ve önümüzdeki 0,35 sn içinde yaklaşacak rakip aynı tehdit değil.
        // Göreli hareketi kullan, birbirine paralel koşanları yaklaşan presçi sayma.
        private double ClosingPressure(PS h)
        {
            double peak = 0;
            foreach (var o in _t[1 - h.Team].Pitch)
            {
                if (_tm < o.BeatenUntil || (o.Gk && !KeeperReady(o))) continue;
                double x = o.X - h.X, y = o.Y - h.Y;
                double d2 = x * x + y * y;
                if (d2 > 81) continue;
                if (d2 <= 1.5 * 1.5) return 1;
                double vx = o.VX - h.VX, vy = o.VY - h.VY;
                double d = Math.Sqrt(d2);
                double t = Clamp(-(x * vx + y * vy) / Math.Max(0.01, vx * vx + vy * vy), 0, 0.35);
                double closing = t > 0 ? Dist(x + t * vx, y + t * vy, 0, 0) : d;
                peak = Math.Max(peak, Math.Max(3 - d, 0.65 * Math.Min(1.5, 3 - closing)) / 1.5);
            }
            return peak;
        }

        // Kalıcı bir kaptan alanı yok. Değişiklik ve kartlardan sonra yalnız
        // sahada kalan oyuncular arasından seçilir. Eşitlikte sabit sıra.
        private static PS FieldLeader(TS team)
        {
            PS best = null;
            foreach (var p in team.Pitch)
                if (best == null || p.A[Attr.Leadership] > best.A[Attr.Leadership] ||
                    p.A[Attr.Leadership] == best.A[Attr.Leadership] && p.P.Id < best.P.Id) best = p;
            return best;
        }

        private static double Organisation(TS team)
        {
            var leader = FieldLeader(team);
            if (leader == null) return 0;
            double total = 0;
            foreach (var p in team.Pitch) total += p.A.Fm(Attr.Leadership);
            double mean = total / team.Pitch.Count;
            return Clamp((0.65 * (mean - 11) + 0.35 * (leader.A.Fm(Attr.Leadership) - 14)) / 10, -1, 1);
        }

        private static double ConcessionMood(PS p, PS leader)
        {
            double loss = p.Gk || p.Row >= 4 ? -0.30 : -0.18;
            if (leader == null || p == leader) return loss;
            double support = Clamp((leader.A.Fm(Attr.Leadership) - 10) / 10.0, 0, 1);
            return loss * (1 - 0.20 * support);
        }

        // Mono ve .NET, işaretli sıfırı farklı biçimlendirebilir. Yalnızca
        // rapor metnini yuvarla. Ruh halinin sayısal değeri aynen kalır.
        private static string MoodText(double mood)
        {
            double rounded = Math.Round(mood, 2, MidpointRounding.AwayFromZero);
            return rounded == 0 ? "+0.00" : rounded.ToString("+0.00;-0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static double AngerSensitivity(PS p) =>
            (0.6 + 0.8 * p.A.Fm(Attr.Aggression) / 20.0) * (1 - 0.24 * Personality(p, HiddenAttr.Temperament));

        // =====================================================================
        // Ruh hali ve bağırışlar
        // =====================================================================
        private double _moodTick; private int _lastGoalTeam = -1;
        private static readonly double MoodDecayK = DMath.Exp(-Dt / 900.0), AngerDecayK = DMath.Exp(-Dt / 600.0);   // adım başına sönme: ruh hali 15 dk, öfke 10 dk zaman sabiti

        /// <summary>Ruh hali durumu (kartlardaki yüz): ≥ 0,55 Fired up · ≥ 0,22 Motivated · ≥ 0,08 Composed · (−0,08, 0,08) Calm · > −0,22 Nervous · > −0,50 Frustrated · Deflated.</summary>
        private static int MoodStateOf(double m) => m >= 0.55 ? 3 : m >= 0.22 ? 2 : m >= 0.08 ? 1 : m > -0.08 ? 0 : m > -0.22 ? -1 : m > -0.50 ? -2 : -3;
        /// <summary>Gösterilen durum: öfke ≥ 0,45 ve ruh hali Motivated'ın altındaysa Angry (4); dalgınlık ≥ 0,5 ve ruh hali Nervous–Composed arasındaysa Distracted (5); yoksa ruh hali durumu.</summary>
        private static int StateOf(PS p) { int m = MoodStateOf(p.Mood); if (p.Anger >= 0.45 && m <= 1) return 4; if (p.Distract >= 0.5 && m >= -1 && m <= 1) return 5; return m; }
        /// <summary>Ruh haline olay payı (duyarlılıkla ölçekli, ±1'de kesilir).</summary>
        private void Bump(PS p, double d) => p.Mood = Clamp(p.Mood + d * p.Sens, -1, 1);
        /// <summary>Oyuncunun t anındaki enerjisi (günlükten; yalnız KeepFrames — canlı ekran): motor ekranın önünde koşar (sonraki haylaytı bulmak için dakikalarca ilerleyebilir) —
        /// kondisyon çubuğu oyuncunun ilerideki sakatlığını (enerji 45'e iner) ekranda sakatlık görünmeden göstermesin. Günlük yoksa (kare tutulmayan maç) motorun şimdiki enerjisi.</summary>
        private static double EnergyAt(PS p, double t)
        {
            var log = p.EnergyLog; if (log == null || log.Count == 0) return p.Energy;
            int lo = 0, hi = log.Count - 1; if (log[0].t > t) return log[0].e;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (log[mid].t <= t) lo = mid; else hi = mid - 1; }
            return log[lo].e;
        }
        /// <summary>Oyuncunun t anındaki enerjisi (EnergyAt); oyuncu bu maçta yoksa NaN.</summary>
        public double EnergyAt(int playerId, double t) { foreach (var p in _all) if (p.P.Id == playerId) return EnergyAt(p, t); return double.NaN; }
        /// <summary>Enerji günlüğüne şimdiki değeri yazar (yalnız KeepFrames): 5 sn'lik örneklemeden ve ani değişimlerden (sakatlık, devre arası, oyuna giriş).</summary>
        private void LogEnergy(PS p) { if (KeepFrames) (p.EnergyLog ??= new List<(float, float)>(1200)).Add(((float)_tm, (float)p.Energy)); }
        private double _energyLogAt;

        /// <summary>t anındaki durum (günlükten): motor ekranın önünde koşar — gol ekranda görünmeden yüz gülmesin.</summary>
        private static int MoodAt(PS p, double t)
        {
            var log = p.MoodLog; if (log == null || log.Count == 0) return 0;
            for (int i = log.Count - 1; i >= 0; i--) if (log[i].t <= t) return log[i].s;
            return log[0].s;
        }
        /// <summary>Her adım: ruh hali moral tabanına doğru söner; 5 saniyede bir durum günlüğü, Berate'in gecikmeli tepkisi ve bağırış paylarının sönmesi (RefreshMenDials).</summary>
        // Topa dokunmasa da pres, markaj ve mücadele oyuncuyu oyunda tutar.
        private double FocusTarget(PS p, int lead)
        {
            double conc = p.A.Fm(Attr.Concentration) / 20.0;
            bool involved = p.Pressing || p.Chase || _tm < p.DuelUntil ||
                (p.Own.Marks.TryGetValue(p, out var runner) && runner.OnPitch && Dist(p, runner) < 6);
            double quiet = involved || p.Gk ? 0 : Clamp((_tm - p.LastTouch - 300) / 360.0, 0, 1);
            double late = _r.TotalSeconds - _tm < 900 ? 0.15 * (1 - conc) : 0;
            // Ceza alanı çevresindeki kesintisiz savunma uzadıkça dikkat
            // yükü artar. Top uzaklaştığında veya el değiştirdiğinde sona erer.
            if (!p.Gk && _chain != null && _chain.Team != p.Team && _b.State != BallState.Dead &&
                Gx(p.Team, _b.X) < 35 && Gx(p.Team, p.X) < 35)
            {
                double sustained = Clamp((_tm - _chain.StartSecond - 15) / 35, 0, 1);
                quiet += sustained * (0.08 + 0.20 * Tire(p)) * (1 - 0.8 * conc);
            }
            if (!involved) quiet += 0.25 * Tire(p) * (1 - 0.75 * conc);
            return Clamp((quiet + (lead >= 3 ? 0.4 : 0) + late) * (1.3 - 0.6 * conc), 0, 1);
        }

        private static double FocusDelay(PS p) =>
            p.Distract * (0.04 + 0.14 * (1 - p.A.Fm(Attr.Concentration) / 20.0))
            + (p.Gk ? 0 : 0.10 * Tire(p));

        // Yerinde bir uyarıdan on dakika sonra. Küçük nitelik farkları
        // tek başına tepkiyi bir uçtan diğerine taşımasın.
        // Rakip kaleye giden riskli paslar, ortalar, taçlar ve havadan uzun toplar
        // kısa pas hatası sayılmaz. Topun kaybedildiği yer, hatanın ağırlığını belirler.
        private void InterceptedPassReaction()
        {
            var p = _b.Passer;
            if (p == null || p.Team != _b.LastTeam || _b.IsCross || _b.Lofted || _b.Chip || _b.Throw ||
                _b.IsShot || Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1) > 25) return;
            ErrorReaction(p, _b.X, _b.Y, true);
        }

        private void ErrorReaction(PS p, double x, double y, bool pass)
        {
            if (!p.OnPitch || _tm - p.LastErrorAt < 45) return;
            double threat = Clamp((36 - Gx(p.Team, x)) / 24, 0, 1)
                * Clamp((30 - Math.Abs(y - 34)) / 18, 0, 1);
            if (threat <= 0) return;
            if (!pass)
            {
                // Baskıya çıkan oyuncunun arkasında kademe varsa sıradan bir
                // geçilme sayılır. Ek tepki yalnız kaleye doğrudan yol açıldığında var.
                double depth = Gx(p.Team, x);
                if (depth > 25 || threat < 0.35) return;
                foreach (var cover in p.Own.Pitch)
                {
                    if (cover == p || cover.Gk) continue;
                    double behind = depth - Gx(p.Team, cover.X);
                    if (behind < 0 || behind > 12) continue;
                    double pathY = y + (34 - y) * behind / Math.Max(1, depth);
                    if (Math.Abs(cover.Y - pathY) <= 5.5) return;
                }
            }
            p.LastErrorAt = _tm;
            double composure = Clamp((p.A.Fm(Attr.Composure) - 10) / 10.0, -1, 1);
            double reaction = threat * (1 - 0.30 * composure - 0.20 * Personality(p, HiddenAttr.Pressure));
            // Müdahalede zaten küçük bir ikili mücadele tepkisi var. Ek etki geçicidir.
            double loss = (pass ? 0.11 : 0.07) * reaction;
            Bump(p, -loss);
            p.Distract = Math.Max(p.Distract, 0.10 * reaction);
            OnSkillSample?.Invoke(p.P.Id, pass ? "PassErrorMood" : "DefensiveErrorMood", loss);
        }

        private static double FeedbackResponse(PS p)
        {
            double resolve = Clamp((p.A.Fm(Attr.Determination) - 7) / 10.0, 0, 1);
            return Clamp(-0.20 + 0.65 * resolve
                + 0.10 * Personality(p, HiddenAttr.Professionalism)
                + 0.07 * Personality(p, HiddenAttr.Ambition), -0.30, 0.50);
        }

        // Başlangıç morali MoraleF ile bir kez uygulanır. Maç içi etki başlangıçtan
        // sapmadır. Böylece aynı moral, maç günündeki tepkiyle yeniden ödüllendirilmez.
        private static double LiveMoodFactor(PS p) =>
            (1 + Clamp(p.Mood - p.MoodBase, -1, 1) * p.MoodW) * (1 - 0.01 * p.Distract - 0.02 * p.Anger);

        private void MoodTick()
        {
            foreach (var p in _all) if (p.OnPitch) { p.Mood = p.MoodBase + (p.Mood - p.MoodBase) * MoodDecayK; p.Anger *= AngerDecayK; p.MoodF = LiveMoodFactor(p); }
            if (_tm < _moodTick) return;
            _moodTick = _tm + 5.0;
            foreach (var p in _all)
            {
                if (!p.OnPitch) continue;
                // dalgınlık hedefi: saha oyuncusu 5 dakikadır topa dokunmadıysa yükselmeye başlar (11 dakikada 1); 3+ fark rahatlığı +0,4; son 15 dakika +0,15 × (1 − Concentration/20); Concentration düşükse ×1,3'e kadar, yüksekse ×0,7 — 30 sn zaman sabitiyle hedefe gider
                int diff = p.Team == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals;
                double target = FocusTarget(p, diff);
                p.Distract += (target - p.Distract) * 0.15;
                int st = StateOf(p); if (st != p.MoodState) { p.MoodState = st; p.MoodLog.Add(((float)_tm, (sbyte)st)); }
                if (Diag && ((int)_tm) % 30 == 0) System.Threading.Interlocked.Increment(ref DbgMood[st + 3]);
            }
            bool any = false;
            foreach (var t in _t)
            {
                if (t.BerateAt > -1e8 && _tm >= t.BerateAt)
                {
                    double heardAt = Math.Max(0, t.BerateAt - 600);
                    t.BerateAt = -1e9;
                    foreach (var p in t.Pitch)
                        if (p.Rec.OnSecond <= heardAt) Bump(p, FeedbackResponse(p) * t.BerateK);
                }
                if (t.ShUntil > -1e8) any = true;
            }
            if (any) RefreshMenDials();
        }

        // Koşu kaynaklı zorlanmada hazır oluş ve biriken yük, temasta rakiple mücadele belirleyici.
        private static double InjuryWeight(PS p)
        {
            double speed2 = p.VX * p.VX + p.VY * p.VY;
            double effort = speed2 > 30.25 ? 1.45 : speed2 > 9 ? 1.12 : 0.86;
            if (p.Pressing) effort *= 1.12;
            return (0.5 + p.P.Hidden.Fm(HiddenAttr.InjuryProneness) / 20.0)
                * (1.0 + (100 - p.Energy) / 100.0) * p.AgeRisk * p.BackRisk * p.Load.RiskFactor
                * effort * (p.Gk ? 0.5 : 1.0);
        }

        // İki futbolcu ve şiddet müdahale anında sabitlenir. Yorum, kart veya
        // yeniden başlatma olayı bu kaydı tekrar oluşturmaz.
        private readonly struct Contact
        {
            public readonly PS Attacker, Defender;
            public readonly int Id;
            public readonly double At;
            public readonly float Risk;
            public Contact(PS a, PS d, int id, double at, float risk)
            {
                Attacker = a; Defender = d; Id = id; At = at; Risk = risk;
            }
        }

        private Contact RecordContact(MatchEvent action, PS a, PS d, bool behind)
        {
            action.ContactId = ++ContactCount;
            action.ContactRisk = (float)Clamp(ChallengeRisk(a, d) + (behind ? 0.38 : 0), 0, 1);
            return new Contact(a, d, ContactCount, _tm, action.ContactRisk);
        }

        private static double ContactWeight(PS p) => p.Rec.Injury.HasValue
            ? 0 : 0.8 + p.P.Hidden.Fm(HiddenAttr.InjuryProneness) / 50.0;

        private int _lastContactChecked;

        private void CheckContact(Contact c)
        {
            // Anlık ve sıralı işlenir, sonraki adıma aktarılmaz.
            if (c.At != _tm || c.Id <= _lastContactChecked) return;
            _lastContactChecked = c.Id;
            if (_tm < _injuryFrom) return;   // ilk dakikalarda (maçın sakatlık eşiğinden önce) sakatlık yok
            double a = ContactWeight(c.Attacker), d = ContactWeight(c.Defender);
            // Eski temas payı, faul modelindeki nötr baskı düzeyinde (0,35) aynıdır.
            double chance = _injuryBoost * _c.MatchInjuryPerMille / 1000.0 * 0.27 * (1 + c.Risk - 0.35) * (a + d);
            if (chance <= 0 || Rnd() >= chance) return;
            bool attacker = Rnd() * (a + d) < a;
            InflictInjury(attacker ? c.Attacker : c.Defender,
                (attacker ? c.Defender : c.Attacker).P.Id, c.Id, c.Risk);
        }

        private void InflictInjury(PS hit, int other = -1, int contactId = 0, float risk = 0)
        {
            var t = hit.Own;
            double s = Rnd() * 100;
            var sev = s < _c.MatchInjuryMinorPct ? InjurySeverity.Minor
                : s < _c.MatchInjuryMinorPct + _c.MatchInjuryLightPct ? InjurySeverity.Light
                : s < _c.MatchInjuryMinorPct + _c.MatchInjuryLightPct + _c.MatchInjuryMediumPct ? InjurySeverity.Medium : InjurySeverity.Serious;
            hit.Rec.Injury = sev;
            hit.InjuredAt = _tm;
            string reason = contactId > 0 ? "is injured after contact" : "suffers a muscle injury";
            var ev = Emit(MatchEventType.Injury, t.Index, player: hit.P.Id, other: other,
                text: $"{Surname(hit.P.Name)} {reason} ({Injuries.SeverityLabel(sev).ToLowerInvariant()})" + (t.In.Human && sev > InjurySeverity.Light ? " — cannot continue" : ""));
            ev.Severity = sev;
            ev.ContactId = contactId; ev.ContactRisk = risk;
            if (!hit.OnPitch) return;   // aynı müdahalede ihraç edilen oyuncuya yedek giremez
            if (!t.In.Human) AiInjury(t, hit, sev > InjurySeverity.Light);
            else if (sev > InjurySeverity.Light) MedicalExit(t, hit);
            else { hit.Energy = Math.Min(hit.Energy, 45); LogEnergy(hit); }
        }

        // Yalnız top oyundayken geçen gerçek süre. Duruşların süresi sonraki adıma yüklenmez.
        private void InjuryCheck()
        {
            if (_b.State == BallState.Dead) return;
            double muscle = _injuryBoost * _c.MatchInjuryPerMille / 1000.0 * Dt / 45.0 * 0.50 / 11;
            bool early = _tm < _injuryFrom;   // ilk dakikalarda sakatlık yok: ne yeni sakatlık ne ağırlaşma kurası çekilir
            foreach (var t in _t)
            {
                var pitch = t.Pitch;
                ActivePlayerSeconds += pitch.Count * Dt;
                if (early) continue;
                double total = 0;
                foreach (var p in pitch)
                    if (!p.Rec.Injury.HasValue) total += InjuryWeight(p);
                if (total <= 0 || muscle <= 0 || Rnd() >= muscle * total) continue;
                double draw = Rnd() * total;
                foreach (var p in pitch)
                {
                    if (p.Rec.Injury.HasValue) continue;
                    draw -= InjuryWeight(p);
                    if (draw < 0) { InflictInjury(p); break; }
                }
            }

            if (early) return;
            // Yeni sakatlık aynı yarım saniyede ağırlaşmaz.
            foreach (var t in _t)
            {
                PS worse = null;
                foreach (var q in t.Pitch)
                {
                    if (q.InjuredAt == _tm || q.Rec.Injury == null || q.Rec.Injury.Value > InjurySeverity.Light) continue;
                    double pm = q.Rec.Injury.Value == InjurySeverity.Minor ? _c.MatchInjuryWorsenMinorPerMille : _c.MatchInjuryWorsenLightPerMille;
                    if (pm > 0 && Rnd() < pm / 1000.0 * Dt / 45.0) { worse = q; break; }
                }
                if (worse == null) continue;
                var to = Rnd() * 100 < _c.MatchInjuryWorsenSeriousPct ? InjurySeverity.Serious : InjurySeverity.Medium;
                worse.Rec.Injury = to;
                Emit(MatchEventType.Injury, t.Index, player: worse.P.Id, text: $"{Surname(worse.P.Name)}'s injury has got worse ({Injuries.SeverityLabel(to).ToLowerInvariant()}) — cannot continue");
                _r.Events[_r.Events.Count - 1].Severity = to;
                if (t.In.Human) MedicalExit(t, worse);
                else AiInjury(t, worse, true);
            }
        }
    }
}
