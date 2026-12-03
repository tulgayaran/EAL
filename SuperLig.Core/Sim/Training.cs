using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Antrenman seansı türü (takvim hücresi). Match hücresi saklanmaz — maç günü takvimden gelir, o güne antrenman konmaz. None = seçilmemiş ("Choose a training…").</summary>
    public enum TrainingSession : byte { Physical, Attacking, Defending, Tactical, Possession, Rest, Technical, MatchPractice, None }

    /// <summary>
    /// Antrenman takvimi — FM'deki gibi gün gün, her günde iki seans (sabah / öğleden sonra). Menajer takvim ızgarasında hücreleri boyar (TrainingCommand).
    /// İnsan kulübünde ayarlanmamış gün BOŞTUR ("Choose a training…"); her hafta pazartesi (ve oyunun ilk günü) o haftanın maçsız günleri dolmadan gün ilerlemez
    /// (GameSession.TrainingWeekFilled; gelen kutusuna MUST RESPOND mesajı). Yapay zekâ kulüpleri fikstüre bakan planla çalışır (PlanFor: maçın ertesi günü dinlenme, maça yaklaştıkça hafifleyen yük; yakında maç yoksa hafta içi şablonu). Maç günü antrenman yoktur.
    /// Etkiler: Tactical → taktik aşinalığı (seansın çalışmasında seçilen diziliş / stil / mentalite — TacticalWork; TacticFamiliarity); Attacking / Defending / Possession / Technical / Physical → takımın BEŞ ALAN SEVİYESİ (TeamTraining:
    /// maça seans değil seviye yansır); Match Practice → maç formu, dört beceri alanına küçük pay; Rest → kondisyon. Her seansın kondisyon yükü ve antrenman sakatlığı riski var (TeamTraining).
    /// </summary>
    /// <summary>Bir Tactical seansının ÇALIŞMASI: o seansta ne çalışılacağı — diziliş (Lineup.Formations sırası), stil (TacticStyle), mentalite (Mentality); −1 = seçilmedi.
    /// Her Tactical seansında TrainingSchedule.WorksPerSession (1) çalışma vardır (TrainingPlanCommand). Src ayarın KAYNAĞIDIR (yalnız ekran: TACTIC FAMILIARITY kutusunda hangi düğmenin sarı
    /// olduğu; kazanca etkisi yok): SrcCustom (0) elle seçildi (CUSTOM), 1–3 taktik yuvasından kopya (1 = Tactic 1 — Club.Tactics sırası + 1), SrcPrev (−1) bir önceki ayarlı Tactical seansından kopya.</summary>
    public struct TacticalWork
    {
        public int Form, Style, Ment, Src;
        public const int SrcCustom = 0, SrcPrev = -1;
        public static TacticalWork Empty => new TacticalWork { Form = -1, Style = -1, Ment = -1, Src = SrcCustom };
        public bool Complete => Form >= 0 && Style >= 0 && Ment >= 0;
        public bool Blank => Form < 0 && Style < 0 && Ment < 0;
        public int Get(FamArea a) => a == FamArea.Formation ? Form : a == FamArea.Style ? Style : Ment;
        public TacticalWork With(FamArea a, int v) { var w = this; if (a == FamArea.Formation) w.Form = v; else if (a == FamArea.Style) w.Style = v; else w.Ment = v; return w; }
    }

    public sealed class TrainingSchedule
    {
        /// <summary>Bir Tactical seansındaki çalışma sayısı: tek — seansın bütün kazancı (GameConfig.FamSessionGain × antrenör) o çalışmanın dizilişine, stiline ve mentalitesine.</summary>
        public const int WorksPerSession = 1;
        /// <summary>Tactical seanslarının ayarı: anahtar gün × 2 + yarı (0 sabah, 1 öğleden sonra) → WorksPerSession çalışma. Ayarı olmayan Tactical seansı BOŞTUR (ekranda gri, "select tactic"):
        /// günü gelince hiçbir şey kazandırmaz; menajer günü ilerletmeden önce doldurur (GameSession.TacticalPlanProblem). Kazanç günü gelince, O ANDAKİ ayarla işlenir — o güne kadar değiştirilebilir.</summary>
        private readonly Dictionary<int, TacticalWork[]> _plans = new Dictionary<int, TacticalWork[]>();
        public static int PlanKey(int day, int half) => day * 2 + (half != 0 ? 1 : 0);
        /// <summary>Seansın çalışmaları (ayarlanmamışsa null).</summary>
        public TacticalWork[] Plan(int day, int half) => _plans.TryGetValue(PlanKey(day, half), out var p) ? p : null;
        public TacticalWork Work(int day, int half, int work) { var p = Plan(day, half); return p != null && work >= 0 && work < p.Length ? p[work] : TacticalWork.Empty; }
        public void SetWork(int day, int half, int work, TacticalWork w)
        {
            if (work < 0 || work >= WorksPerSession) return;
            int k = PlanKey(day, half);
            if (!_plans.TryGetValue(k, out var p)) { p = new TacticalWork[WorksPerSession]; for (int i = 0; i < p.Length; i++) p[i] = TacticalWork.Empty; _plans[k] = p; }
            p[work] = w;
            bool blank = true; foreach (var x in p) if (!x.Blank) { blank = false; break; }
            if (blank) _plans.Remove(k);
        }
        /// <summary>Seansın çalışması tam mı (üçü de seçili).</summary>
        public bool PlanComplete(int day, int half) { var p = Plan(day, half); if (p == null) return false; foreach (var x in p) if (!x.Complete) return false; return true; }
        public IEnumerable<(int day, int half, TacticalWork[] works)> PlanEntries => _plans.OrderBy(kv => kv.Key).Select(kv => (kv.Key / 2, kv.Key % 2, kv.Value));
        public int PlanCount => _plans.Count;
        /// <summary>Günün seansları değişince: artık Tactical olmayan yarının ayarı silinir.</summary>
        private void PrunePlans(int day)
        {
            _days.TryGetValue(day, out var v); bool has = _days.ContainsKey(day);
            if (!has || v.am != TrainingSession.Tactical) _plans.Remove(PlanKey(day, 0));
            if (!has || v.pm != TrainingSession.Tactical) _plans.Remove(PlanKey(day, 1));
        }

        /// <summary>Gün → (sabah, öğleden sonra). Anahtar: sezon başından itibaren gün sayısı (GameCalendar.DayIndex ile aynı eksen).</summary>
        private readonly Dictionary<int, (TrainingSession am, TrainingSession pm)> _days = new Dictionary<int, (TrainingSession, TrainingSession)>();

        public IEnumerable<(int day, TrainingSession am, TrainingSession pm)> Entries => _days.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value.am, kv.Value.pm));
        public int Count => _days.Count;

        /// <summary>Haftanın gününe göre varsayılan (lig pazar): Pzt fizik/hücum · Sal taktik/savunma · Çar pas/teknik · Per hücum/taktik · Cum maç pratiği/savunma · Cmt maç pratiği/pas · Paz dinlenme.
        /// Haftada 12 seans: Attacking 2, Defending 2, Possession 2, Tactical 2, Technical 1, Physical 1, Match Practice 2 (+ pazar dinlenme) — nötr planın (TeamTraining.NeutralPlan: Physical 1, Match Practice 2, beş alan 1,8'er)
        /// tam sayılı yaklaşığı. Yakınında maç olmayan günlerde yapay zekâ bununla çalışır (PlanFor); insan kulübünde DEFAULTS düğmesi bununla doldurur.</summary>
        public static (TrainingSession am, TrainingSession pm) DefaultFor(DayOfWeek dow) => dow switch
        {
            DayOfWeek.Monday => (TrainingSession.Physical, TrainingSession.Attacking),
            DayOfWeek.Tuesday => (TrainingSession.Tactical, TrainingSession.Defending),
            DayOfWeek.Wednesday => (TrainingSession.Possession, TrainingSession.Technical),
            DayOfWeek.Thursday => (TrainingSession.Attacking, TrainingSession.Tactical),
            DayOfWeek.Friday => (TrainingSession.MatchPractice, TrainingSession.Defending),
            DayOfWeek.Saturday => (TrainingSession.MatchPractice, TrainingSession.Possession),
            _ => (TrainingSession.Rest, TrainingSession.Rest)
        };

        /// <summary>Yakında maç yok (PlanFor'un sinceLast / toNext girdisi).</summary>
        public const int NoMatch = 999;

        /// <summary>FİKSTÜRE BAKAN PLAN (karar) — yapay zekâ kulüpleri ve, vekil / otomatik oynatmada, menajerin seçmediği günler. sinceLast = kulübün son maçından bu yana geçen gün, toNext = sıradaki maçına kalan gün
        /// (yoksa NoMatch). Sıra: (1) maçtan sonraki GameConfig.AiTrainRestAfter gün → AiTrainAfter (Rest / Rest); seat = insan kulübü (vekil / otomatik oynatma) → AiTrainSeatAfter (Tactical / Rest: aşinalık çalışılır).
        /// (2) Maça AiTrainPlan'ın kapsadığı kadar gün kaldıysa o günün çifti — maça 1 gün: Possession / Technical · 2: Attacking / Defending · 3: Possession / Defending · 4: Match Practice / Attacking ·
        /// 5: Match Practice / Physical (ağır seanslar — Physical, Match Practice — maça en uzak iki günde; maça 2 gün kala Attacking / Defending: sık maçta da iki alan çalışılır; maçtan önceki gün yalnız sakin seanslar). (3) Yakında maç yoksa hafta içi şablonu (DefaultFor). Maçlar 7 gün arayla oynanırken haftanın içeriği şablonla aynıdır
        /// (Attacking 2, Defending 2, Possession 2, Technical 1, Physical 1, Match Practice 2), yalnız iki Tactical'ın yerinde iki Rest vardır ve sıra maça göredir; sık maçta gün azaldıkça önce ağır seanslar düşer.</summary>
        public static (TrainingSession am, TrainingSession pm) PlanFor(DayOfWeek dow, int sinceLast, int toNext, bool seat = false)
        {
            var c = GameConfig.Current;
            if (sinceLast >= 1 && sinceLast <= c.AiTrainRestAfter) { var a = seat ? c.AiTrainSeatAfter : c.AiTrainAfter; if (a != null && a.Length >= 2) return (Coded(a[0]), Coded(a[1])); }
            var plan = c.AiTrainPlan;
            if (plan != null && toNext >= 1 && toNext * 2 <= plan.Length) return (Coded(plan[toNext * 2 - 2]), Coded(plan[toNext * 2 - 1]));
            return DefaultFor(dow);
        }
        /// <summary>Ayar dosyasındaki seans kodu (TrainingSession sırası: 0 Physical · 1 Attacking · 2 Defending · 3 Tactical · 4 Possession · 5 Rest · 6 Technical · 7 Match Practice); geçersiz kod Rest.</summary>
        private static TrainingSession Coded(int v) => v >= 0 && v < (int)TrainingSession.None ? (TrainingSession)v : TrainingSession.Rest;

        /// <summary>Gün iki seansıyla ayarlı mı (None sayılmaz).</summary>
        public bool IsSet(int day) => _days.TryGetValue(day, out var v) && v.am != TrainingSession.None && v.pm != TrainingSession.None;
        /// <summary>Günün seansları: ayarlıysa o; değilse template = true → hafta içi şablonu, false → (None, None) (insan kulübü: "Choose a training…").</summary>
        public (TrainingSession am, TrainingSession pm) Get(int day, DayOfWeek dow, bool template = true) => _days.TryGetValue(day, out var v) ? v : template ? DefaultFor(dow) : (TrainingSession.None, TrainingSession.None);
        /// <summary>Günün seansları, fikstüre bakan planla: ayarlıysa o; değilse PlanFor (yapay zekâ; seat = vekil / otomatik oynatmadaki insan kulübü).</summary>
        public (TrainingSession am, TrainingSession pm) Get(int day, DayOfWeek dow, int sinceLast, int toNext, bool seat) => _days.TryGetValue(day, out var v) ? v : PlanFor(dow, sinceLast, toNext, seat);
        public void Set(int day, TrainingSession am, TrainingSession pm) { _days[day] = (am, pm); PrunePlans(day); }
        public void Clear(int day) { _days.Remove(day); PrunePlans(day); }
        public void Clear() { _days.Clear(); _plans.Clear(); }

        /// <summary>O günkü Tactical seansı sayısı (0–2); maç gününde 0. Match Practice aşinalık kazandırmaz (karar: ayarı seçilen tek seans Tactical). template: ayarlanmamış günde şablon sayılsın mı.</summary>
        public int TacticalSessions(int day, DayOfWeek dow, bool matchDay, bool template = true)
        {
            if (matchDay) return 0;
            var (am, pm) = Get(day, dow, template);
            return (am == TrainingSession.Tactical ? 1 : 0) + (pm == TrainingSession.Tactical ? 1 : 0);
        }

        /// <summary>Palet sırası (None hariç).</summary>
        public static readonly TrainingSession[] All = { TrainingSession.Physical, TrainingSession.Attacking, TrainingSession.Defending, TrainingSession.Technical, TrainingSession.Tactical, TrainingSession.Possession, TrainingSession.MatchPractice, TrainingSession.Rest };

        public static string Label(TrainingSession s) => s switch
        {
            TrainingSession.Physical => "Physical", TrainingSession.Attacking => "Attacking", TrainingSession.Defending => "Defending",
            TrainingSession.Tactical => "Tactical", TrainingSession.Possession => "Possession", TrainingSession.Technical => "Technical",
            TrainingSession.MatchPractice => "Match Practice", TrainingSession.None => "Choose a training…", _ => "Rest"
        };

        /// <summary>Seansın etkileri (fırça kutusunun üstüne gelince açılan etiket — TrainingPage): (ne, ok — artı yukarı, eksi aşağı, sayısı ok sayısı —, iyi mi). Rakam yok.
        /// Beceriler tek okla (MatchSim.ApplyTraining'in etkilediği bileşikler); kondisyon, seansın kondisyon aralığının yönüyle; sakatlık riski yük kadar okla (1–3; Rest'te satır yok).</summary>
        public static List<(string what, int arrows, bool good)> Effects(TrainingSession s)
        {
            var l = new List<(string what, int arrows, bool good)>();
            switch (s)
            {
                case TrainingSession.Physical: l.Add(("Energy loss in matches", -1, true)); break;
                case TrainingSession.Attacking: l.Add(("Finishing, long shots, headers, penalties", 1, true)); l.Add(("Creativity", 1, true)); break;
                case TrainingSession.Defending: l.Add(("Tackling, marking, positioning", 1, true)); l.Add(("Defensive headers", 1, true)); l.Add(("Pressing", 1, true)); break;
                case TrainingSession.Possession: l.Add(("Build-up passing", 1, true)); l.Add(("Creativity", 1, true)); l.Add(("Pass errors", -1, true)); l.Add(("Rushed passes", -1, true)); break;
                case TrainingSession.Technical: l.Add(("Dribbling, crossing", 1, true)); l.Add(("Free kicks", 1, true)); l.Add(("Control errors", -1, true)); break;
                case TrainingSession.Tactical: l.Add(("Tactic familiarity", 1, true)); break;
                case TrainingSession.MatchPractice: l.Add(("Match sharpness", 1, true)); l.Add(("Attacking, defending, possession, technical", 1, true)); break;
                case TrainingSession.None: return l;
            }
            var r = TeamTraining.ConditionRange(s);
            if (r != null && r.Length > 0) { double mid = (r[0] + r[r.Length - 1]) / 2; if (mid != 0) l.Add(("Condition", mid > 0 ? 1 : -1, mid > 0)); }
            int load = TeamTraining.Load(s);
            if (load > 0) l.Add(("Injury risk", load, false));
            return l;
        }
    }

    /// <summary>Beş alan seviyesi (0–100) ve maça yansıması.</summary>
    public enum TrainingArea : byte { Attacking, Defending, Possession, Technical, Physical }

    /// <summary>
    /// Takım antrenmanının maça etkisi. Kulüp başına beş ALAN SEVİYESİ (0–100): Attacking · Defending · Possession · Technical · Physical. Her seans kendi alanına azalan getiriyle puan ekler
    /// (kazanım × (1 − seviye/100) × antrenör çarpanı; kazanım beceri alanlarında TrainSessionGain, Physical'da TrainPhysicalSessionGain — Gain), her alan her gün biraz erir (yarı ömür: dört beceri alanı TrainHalfLifeDays = 10 gün, Physical TrainPhysicalHalfLifeDays = 42 gün — beceri alanlarında seviye son bir ayın çalışmasını gösterir: bütün haftası tek alana verilen çalışmanın etkisi 30 gün sonra ≈ %1'e iner; hafta başındaki seans hafta sonu maçında hâlâ sayılır).
    /// Match Practice dört beceri alanına çeyrek seans ekler. Maç günü seans yok (yalnız erime).
    ///
    /// NÖTR NOKTA = NÖTR PLANIN DENGESİ (Neutral, NeutralPlan): 7 günün 1'i dinlenme, kalan 6 gün × 2 = 12 yuva; 2 yuva Match Practice, 1 yuva Physical, kalan 9 yuva beş alana (Attacking, Defending,
    /// Possession, Technical, Tactical) eşit — 1,8'er (GameConfig.TrainNeutral*). Bu haftalık paylarla (seans / 7 gün gün, Match Practice'in çeyrek payları dâhil, antrenör ×1) ulaşılan denge seviyesi "etkisiz" (%0) sayılır; motor bu seviyelerde
    /// antrenmansız kalibrasyonla aynı oynar. Normalize değer (Normalized): seviye ≥ nötr → (seviye − nötr) / (100 − nötr) ∈ [0, 1]; altında → (seviye − nötr) / nötr × 0,5 ∈ [−0,5, 0] — hiç çalışılmayan alan
    /// en çok tavan etkinin yarısı kadar eksi verir. Maça etki (TrainingEffect; motorda takımın bileşiklerine ve birkaç takım çarpanına): Attacking → Finish / LongShot / Heading / Penalty ×(1 + TrainAttackPct% × a),
    /// Create ×(1 + ½); Defending → Defend ×(1 + TrainDefendPct% × d), Aerial ×(1 + ¾), Press ×(1 + ½); Possession → BuildUp ×(1 + TrainPossessionPct% × p), Create ×(1 + ½), pas sapması ×(1 − TrainPassErrPct% × p),
    /// aceleci pas olasılığı ×(1 − TrainRushedPct% × p); Technical → Carry / Cross ×(1 + TrainTechnicalPct% × t), FreeKick ×(1 + 1¼), kontrol hatası ×(1 − TrainControlErrPct% × t); Physical → enerji kaybı ×(1 − TrainPhysicalEnergyPct% × f).
    ///
    /// Yük ve kondisyon: Load Rest 0 · Tactical / Technical / Possession 1 · Attacking / Defending 2 · Physical / Match Practice 3; ConditionMod seans başına aralıktan kurayla (GameConfig.TrainCond*): Rest [+2, +4] · yük 1 olanlar [0, +1] · Attacking / Defending [−2, −1] · Physical [−3, −2] · Match Practice [−4, −3].
    /// Antrenman sakatlığı (GameSession.DailyCondition): maç olmayan günde her sağlıklı oyuncu için olasılık TrainingInjuryPerMille/1000 × günün yükü × yatkınlık (0,5–1,5) × (1 + max(0, 75 − kondisyon)/25);
    /// ağırlık %60 çok hafif · %25 hafif · %12 orta · %3 ağır. Şablonla kulüp başına sezonda ~2–3, dinlenmesiz ağır programla ~6–8.
    /// Antrenör çarpanı (Sim.StaffEffects): teknik ekibin niteliklerinden alan başına ×1,00 → ×1,30 (her kulüpte kendi ekibinden; personeli olmayan kulüp ve personelsiz oyun ×1,00); takım seanslarının kazanımını (alanın koçları),
    /// taktik aşinalığının seans kazancını (Tactic.DailyChange; Tactical) ve bireysel antrenmanın iki hızını (IndividualTraining; Technical + Mental, kalecide kaleci koçu) çarpar; erime, maçla gelen aşinalık ve
    /// Match Practice'in maç formu katkısı çarpılmaz.
    /// Match Practice: maç formu seans başına +TrainMatchPracticeSharpness (en çok TrainMatchPracticeSharpnessCap'e kadar), aşinalık +0,5 (TacticalUnits 1/3).
    /// </summary>
    public static class TeamTraining
    {
        public const int Areas = 5;
        public const double MatchPracticeShare = 0.25;   // dört beceri alanına çeyrek seans

        public static readonly TrainingArea[] All = { TrainingArea.Attacking, TrainingArea.Defending, TrainingArea.Possession, TrainingArea.Technical, TrainingArea.Physical };

        public static string Label(TrainingArea a) => a switch { TrainingArea.Attacking => "Attacking", TrainingArea.Defending => "Defending", TrainingArea.Possession => "Possession", TrainingArea.Technical => "Technical", _ => "Physical" };

        public static TrainingSession SessionOf(TrainingArea a) => a switch { TrainingArea.Attacking => TrainingSession.Attacking, TrainingArea.Defending => TrainingSession.Defending, TrainingArea.Possession => TrainingSession.Possession, TrainingArea.Technical => TrainingSession.Technical, _ => TrainingSession.Physical };
        /// <summary>Seansın alanı (beş alan seansı); Tactical, Match Practice, Rest, None → null (alan seviyesi yok).</summary>
        public static TrainingArea? AreaOf(TrainingSession s) => s switch { TrainingSession.Attacking => TrainingArea.Attacking, TrainingSession.Defending => TrainingArea.Defending, TrainingSession.Possession => TrainingArea.Possession, TrainingSession.Technical => TrainingArea.Technical, TrainingSession.Physical => TrainingArea.Physical, _ => (TrainingArea?)null };
        /// <summary>Ekranlardaki TEAM TRAINING satır sırası: beş alan, Tactical, Match Practice.</summary>
        public static readonly TrainingSession[] DisplayRows = { TrainingSession.Attacking, TrainingSession.Defending, TrainingSession.Possession, TrainingSession.Technical, TrainingSession.Physical, TrainingSession.Tactical, TrainingSession.MatchPractice };

        /// <summary>Seansın kondisyon yükü (sakatlık riski): Rest / None 0 · Tactical, Technical, Possession 1 · Attacking, Defending 2 · Physical, Match Practice 3.</summary>
        public static int Load(TrainingSession s) => s switch
        {
            TrainingSession.Rest => 0, TrainingSession.None => 0,
            TrainingSession.Tactical => 1, TrainingSession.Technical => 1, TrainingSession.Possession => 1,
            TrainingSession.Attacking => 2, TrainingSession.Defending => 2,
            _ => 3
        };

        /// <summary>Seansın kondisyon etkisi aralığı (GameConfig.TrainCond*): Rest · sakin (Tactical / Technical / Possession) · Attacking / Defending · Physical · Match Practice; seçilmemiş seans etkisiz (null).</summary>
        public static double[] ConditionRange(TrainingSession s)
        {
            var c = GameConfig.Current;
            return s switch
            {
                TrainingSession.Rest => c.TrainCondRest,
                TrainingSession.Tactical => c.TrainCondCalm, TrainingSession.Technical => c.TrainCondCalm, TrainingSession.Possession => c.TrainCondCalm,
                TrainingSession.Attacking => c.TrainCondAttDef, TrainingSession.Defending => c.TrainCondAttDef,
                TrainingSession.Physical => c.TrainCondPhysical, TrainingSession.MatchPractice => c.TrainCondMatchPractice,
                _ => null
            };
        }
        /// <summary>Seansın o günkü kondisyon etkisi: aralıktan u ∈ [0, 1) ile (Fitness.DailyGain oyuncu ve gün başına kurayla çağırır; 0,5 = ortalama).</summary>
        public static double ConditionMod(TrainingSession s, double u) => Fitness.Between(ConditionRange(s), u);
        /// <summary>Ekran yazısı: "+2…+4", "0…+1", "−2…−1" (tek değerse yalnız o).</summary>
        public static string ConditionText(TrainingSession s)
        {
            var r = ConditionRange(s);
            static string Sg(double v) => v > 0 ? $"+{v:0.#}" : v < 0 ? $"−{-v:0.#}" : "0";
            if (r == null || r.Length == 0) return "0";
            double lo = Math.Min(r[0], r[r.Length - 1]), hi = Math.Max(r[0], r[r.Length - 1]);
            return lo == hi ? Sg(lo) : $"{Sg(lo)}…{Sg(hi)}";
        }

        public static double HalfLife(TrainingArea a) => a == TrainingArea.Physical ? GameConfig.Current.TrainPhysicalHalfLifeDays : GameConfig.Current.TrainHalfLifeDays;
        /// <summary>Seans kazanımı (× (1 − seviye/100)): beceri alanları TrainSessionGain, Physical TrainPhysicalSessionGain.</summary>
        public static double Gain(TrainingArea a) => a == TrainingArea.Physical ? GameConfig.Current.TrainPhysicalSessionGain : GameConfig.Current.TrainSessionGain;
        /// <summary>Günlük erime payı: 1 − 0,5^(1/yarı ömür).</summary>
        public static double Decay(TrainingArea a) => 1.0 - Math.Pow(0.5, 1.0 / Math.Max(1.0, HalfLife(a)));

        /// <summary>Seansın alanlara payı: kendi alanı 1; Match Practice dört beceri alanına 0,25; Tactical / Rest / None 0.</summary>
        public static IEnumerable<(TrainingArea area, double share)> Shares(TrainingSession s)
        {
            switch (s)
            {
                case TrainingSession.Attacking: yield return (TrainingArea.Attacking, 1); break;
                case TrainingSession.Defending: yield return (TrainingArea.Defending, 1); break;
                case TrainingSession.Possession: yield return (TrainingArea.Possession, 1); break;
                case TrainingSession.Technical: yield return (TrainingArea.Technical, 1); break;
                case TrainingSession.Physical: yield return (TrainingArea.Physical, 1); break;
                case TrainingSession.MatchPractice:
                    yield return (TrainingArea.Attacking, MatchPracticeShare); yield return (TrainingArea.Defending, MatchPracticeShare);
                    yield return (TrainingArea.Possession, MatchPracticeShare); yield return (TrainingArea.Technical, MatchPracticeShare); break;
            }
        }

        /// <summary>Bir günün seviye güncellemesi: önce erime (her gün), sonra maç değilse seansların kazanımı (azalan getiri: × (1 − seviye/100), antrenör çarpanı — tek sayı bütün alanlara).</summary>
        public static void DayTick(double[] levels, TrainingSession am, TrainingSession pm, bool matchDay, double coach)
            => DayTick(levels, am, pm, matchDay, Enumerable.Repeat(coach, Areas).ToArray());

        /// <summary>Alan başına antrenör çarpanıyla (StaffEffects.CoachFactors: alanın koçlarının niteliği).
        /// trace (takım günlüğü — GameLog.Team): verilirse (Areas boyunda) her alanın hesabı adım adım yazılır — dünkü seviye − erime = …, her seans için + kazanım [kazanç × antrenör × pay × (1 − seviye/100)] = …;
        /// hesabı değiştirmez.</summary>
        public static void DayTick(double[] levels, TrainingSession am, TrainingSession pm, bool matchDay, double[] coachByArea, string[] trace = null)
        {
            for (int i = 0; i < Areas; i++)
            {
                double before = levels[i];
                levels[i] = Math.Max(0, levels[i] * (1.0 - Decay((TrainingArea)i)));
                if (trace != null && i < trace.Length)
                    trace[i] = $"{before:0.00} − {before - levels[i]:0.00} erime (günde %{100 * Decay((TrainingArea)i):0.00}, yarı ömür {HalfLife((TrainingArea)i):0.#} gün) = {levels[i]:0.00}";
            }
            if (matchDay) return;
            int half = 0;
            foreach (var s in new[] { am, pm })
            {
                foreach (var (area, share) in Shares(s))
                {
                    int i = (int)area; double cf = coachByArea != null && i < coachByArea.Length ? coachByArea[i] : 1.0, g = Gain(area) * cf, l0 = levels[i];
                    levels[i] = Math.Min(100, levels[i] + g * share * (1.0 - levels[i] / 100.0));
                    if (trace != null && i < trace.Length)
                        trace[i] += $" · {(half == 0 ? "sabah" : "öğleden sonra")} {TrainingSchedule.Label(s)} +{levels[i] - l0:0.00} [{Gain(area):0.##} × antrenör {cf:0.000} × pay {share:0.##} × (1 − {l0:0.00}/100)] = {levels[i]:0.00}";
                }
                half++;
            }
        }

        /// <summary>Takım günlüğü: alanın normalize değerinin (−0,5 … +1) motordaki karşılığı — MatchSim.ApplyTraining ile aynı çarpanlar (GameConfig Train…Pct), tek satır. Create hem Attacking'in hem
        /// Possession'ın çarpanını alır (ikisi çarpılır).</summary>
        public static string MatchEffectText(TrainingArea a, double v)
        {
            var c = GameConfig.Current;
            string X(double pct, double k = 1.0) => "×" + (1.0 + pct / 100.0 * k * v).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            switch (a)
            {
                case TrainingArea.Attacking: return $"Finish / LongShot / Heading / Penalty {X(c.TrainAttackPct)} · Create {X(c.TrainAttackPct, 0.5)}";
                case TrainingArea.Defending: return $"Defend {X(c.TrainDefendPct)} · Aerial {X(c.TrainDefendPct, 0.75)} · Press {X(c.TrainDefendPct, 0.5)}";
                case TrainingArea.Possession: return $"BuildUp {X(c.TrainPossessionPct)} · Create {X(c.TrainPossessionPct, 0.5)} · pas sapması {X(-c.TrainPassErrPct)} · aceleci pas {X(-c.TrainRushedPct)}";
                case TrainingArea.Technical: return $"Carry / Cross {X(c.TrainTechnicalPct)} · FreeKick {X(c.TrainTechnicalPct, 1.25)} · kontrol hatası {X(-c.TrainControlErrPct)}";
                default: return $"enerji kaybı {X(-c.TrainPhysicalEnergyPct)}";
            }
        }

        private static double[] _neutral; private static (double, double, double, double, int, int, int) _neutralKey;

        /// <summary>Nötr planın haftalık seans payı: Rest / None 0 (dinlenme günleri yuva dışı), Match Practice TrainNeutralMatchPractice, Physical TrainNeutralPhysical, beş alan (Attacking, Defending, Possession,
        /// Technical, Tactical) kalan yuvaları eşit paylaşır: ((7 − TrainNeutralRestDays) × 2 − MP − Physical) / 5 → 1,8.</summary>
        public static double NeutralPlan(TrainingSession s)
        {
            var c = GameConfig.Current;
            double slots = Math.Max(0, 7 - c.TrainNeutralRestDays) * 2.0;
            double mp = Math.Min(slots, Math.Max(0, c.TrainNeutralMatchPractice)), ph = Math.Min(slots - mp, Math.Max(0, c.TrainNeutralPhysical));
            double each = Math.Max(0, slots - mp - ph) / 5.0;
            return s switch { TrainingSession.MatchPractice => mp, TrainingSession.Physical => ph, TrainingSession.Rest => 0, TrainingSession.None => 0, _ => each };
        }

        /// <summary>Nötr planın dengesi (nötr nokta): haftalık paylar günlere eşit yayılır (seans / 7 kesirli kazanım; Match Practice dört beceri alanına çeyrek), 60 hafta döndürülür, antrenör çarpanı 1. Ayarlar değişirse yeniden hesaplanır.</summary>
        public static double[] Neutral
        {
            get
            {
                var c = GameConfig.Current; var key = (c.TrainSessionGain, c.TrainPhysicalSessionGain, c.TrainHalfLifeDays, c.TrainPhysicalHalfLifeDays, c.TrainNeutralRestDays, c.TrainNeutralMatchPractice, c.TrainNeutralPhysical);
                if (_neutral != null && _neutralKey.Equals(key)) return _neutral;
                var perDay = new double[Areas];   // alan başına günlük seans eşdeğeri
                foreach (TrainingSession s in Enum.GetValues(typeof(TrainingSession)))
                    foreach (var (area, share) in Shares(s)) perDay[(int)area] += NeutralPlan(s) * share / 7.0;
                var lv = new double[Areas];
                for (int d = 0; d < 420; d++)
                    for (int i = 0; i < Areas; i++) { lv[i] = Math.Max(0, lv[i] * (1.0 - Decay((TrainingArea)i))); lv[i] = Math.Min(100, lv[i] + Gain((TrainingArea)i) * perDay[i] * (1.0 - lv[i] / 100.0)); }
                _neutral = lv; _neutralKey = key;
                return _neutral;
            }
        }

        /// <summary>Yeni seviye dizisi (nötr).</summary>
        public static double[] NewLevels() => (double[])Neutral.Clone();

        /// <summary>Kulübün seviyeleri (yoksa nötrle kurulur — eski kayıt, yeni kulüp).</summary>
        public static double[] LevelsOf(Club club) => club.TrainingLevels ?? (club.TrainingLevels = NewLevels());

        /// <summary>Normalize etki: nötr 0; tavan +1; taban −0,5.</summary>
        public static double Normalized(double level, TrainingArea a)
        {
            double n = Neutral[(int)a];
            return level >= n ? (n >= 100 ? 0 : (level - n) / (100 - n)) : (n <= 0 ? 0 : (level - n) / n * 0.5);
        }

        /// <summary>Kulübün ortalama antrenör çarpanı (beş alanın ortalaması; StaffEffects.CoachFactors) — ekran özetleri için; motor alan başına çarpanı kullanır. Dünya verilmezse ×1,0.</summary>
        public static double CoachFactor(World world, Club club) => world == null || club == null ? 1.0 : StaffEffects.CoachFactors(world, club).Average();

        /// <summary>ESKİ: Coaching bütçesinden çarpan — bütçe kalemi kaldırıldı, her zaman 1,0 (çağıranlar StaffEffects'e geçti; uyumluluk için duruyor).</summary> ve bireysel antrenman kazançlarını çarpar.</summary>
        public static double CoachFactor(Club club) => 1.0;

        // ---------- Maç formu (oyuncu başına 0–100; kurallar tek yerde — GameSession.DailyCondition / ApplyResult ve ekranların 7 günlük projeksiyonu aynı adımları kullanır) ----------
        /// <summary>Maç günü: ≥ SharpnessFullMinutes dakika oynayan +SharpnessStarterGain, ≥ SharpnessPartMinutes dakika +SharpnessSubGain, daha az +SharpnessCameoGain; maç kadrosunda olup oynamayan −SharpnessBenchLoss; kadro dışı değişmez.
        /// Maçsız gün: her SharpnessRestEveryDays günde bir (gün indeksi bölünüyorsa) −SharpnessRestLoss; Match Practice seansı başına +TrainMatchPracticeSharpness, antrenman tavanı TrainMatchPracticeSharpnessCap (zaten üstündeyse değişmez). Sakat oyuncu hiç değişmez.</summary>
        public const int SharpnessStarterGain = 6, SharpnessSubGain = 3, SharpnessCameoGain = 1, SharpnessBenchLoss = 1, SharpnessRestLoss = 1, SharpnessRestEveryDays = 2, SharpnessFullMinutes = 60, SharpnessPartMinutes = 20;

        /// <summary>Maç oynayan oyuncunun maç formu (dakikaya göre).</summary>
        public static int SharpnessAfterMatch(int sharpness, int minutes) => Math.Min(100, sharpness + (minutes >= SharpnessFullMinutes ? SharpnessStarterGain : minutes >= SharpnessPartMinutes ? SharpnessSubGain : SharpnessCameoGain));
        /// <summary>Maç kadrosunda olup oynamayan oyuncunun maç formu.</summary>
        public static int SharpnessAfterBench(int sharpness) => Math.Max(0, sharpness - SharpnessBenchLoss);
        /// <summary>Maçsız günün maç formu: önce erime (gün indeksine göre), sonra idman maçı seansları (tavana kadar).</summary>
        public static int SharpnessAfterRestDay(int sharpness, int dayIndex, int practice)
        {
            var c = GameConfig.Current;
            if (dayIndex % SharpnessRestEveryDays == 0) sharpness = Math.Max(0, sharpness - SharpnessRestLoss);
            if (practice > 0 && sharpness < c.TrainMatchPracticeSharpnessCap) sharpness = Math.Min(c.TrainMatchPracticeSharpnessCap, sharpness + c.TrainMatchPracticeSharpness * practice);
            return sharpness;
        }

        /// <summary>Kadronun ortalama maç formu (sakat olmayan oyuncular; kimse yoksa 0).</summary>
        public static double SquadSharpness(World world, Club club)
        {
            double sum = 0; int n = 0;
            foreach (var pid in club.PlayerIds) { var p = world.GetPlayer(pid); if (p == null || p.Injured) continue; sum += p.Sharpness; n++; }
            return n == 0 ? 0 : sum / n;
        }

        /// <summary>Kadro ortalama maç formunun projeksiyonu: günler sırayla (gün indeksi, maç günü mü, o gün kaç Match Practice seansı). Maç günü etkin taktiğin dizilişi okunur — ilk 11 tam maç oynamış sayılır (+SharpnessStarterGain),
        /// yedekler oynamamış (−SharpnessBenchLoss), dizilişte olmayanlar değişmez; diziliş yoksa kimse değişmez. Maçsız günler SharpnessAfterRestDay. Sakatlar bugünkü değerleriyle kalır (ortalamaya girer, değişmez).</summary>
        public static double ProjectSharpness(World world, Club club, IEnumerable<(int dayIndex, bool matchDay, int practice)> days)
        {
            var lineup = club.Tactics != null && club.ActiveTactic >= 0 && club.ActiveTactic < club.Tactics.Length ? club.Tactics[club.ActiveTactic]?.Lineup : null;
            var vals = new List<(int id, int s)>();
            foreach (var pid in club.PlayerIds) { var p = world.GetPlayer(pid); if (p == null || p.Injured) continue; vals.Add((p.Id, p.Sharpness)); }
            if (vals.Count == 0) return 0;
            foreach (var (dayIndex, matchDay, practice) in days)
                for (int i = 0; i < vals.Count; i++)
                {
                    var (id, s) = vals[i];
                    if (matchDay)
                    {
                        if (lineup == null) continue;
                        if (lineup.IsStarter(id)) s = SharpnessAfterMatch(s, SharpnessFullMinutes);
                        else if (lineup.Slots.ContainsKey(id)) s = SharpnessAfterBench(s);
                    }
                    else s = SharpnessAfterRestDay(s, dayIndex, practice);
                    vals[i] = (id, s);
                }
            return vals.Average(v => v.s);
        }

        /// <summary>Maça etki paketi: kulübün bugünkü seviyelerinden (motor bunu okur; null = nötr).</summary>
        public static TrainingEffect EffectOf(Club club) => EffectOf(LevelsOf(club));
        public static TrainingEffect EffectOf(double[] levels)
        {
            var e = new TrainingEffect();
            for (int i = 0; i < Areas; i++) e.Set((TrainingArea)i, Normalized(levels[i], (TrainingArea)i));
            return e;
        }
    }

    /// <summary>Takımın maça giren antrenman etkisi: beş alanın normalize değeri (−0,5 … +1; 0 nötr). Motor (MatchSim.Build) bileşik ve takım çarpanlarına çevirir; null = nötr.</summary>
    public sealed class TrainingEffect
    {
        public double Attacking, Defending, Possession, Technical, Physical;
        public double Get(TrainingArea a) => a switch { TrainingArea.Attacking => Attacking, TrainingArea.Defending => Defending, TrainingArea.Possession => Possession, TrainingArea.Technical => Technical, _ => Physical };
        public void Set(TrainingArea a, double v) { switch (a) { case TrainingArea.Attacking: Attacking = v; break; case TrainingArea.Defending: Defending = v; break; case TrainingArea.Possession: Possession = v; break; case TrainingArea.Technical: Technical = v; break; default: Physical = v; break; } }
        public bool IsNeutral => Attacking == 0 && Defending == 0 && Possession == 0 && Technical == 0 && Physical == 0;
        public static readonly TrainingEffect None = new TrainingEffect();
    }
}
