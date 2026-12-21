using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Antrenman seansı türü (takvim hücresi). Match hücresi saklanmaz — maç günü takvimden gelir, o güne antrenman konmaz. None = seçilmemiş ("Choose a training…").</summary>
    public enum TrainingSession : byte { Physical, Attacking, Defending, Tactical, Possession, Rest, Technical, MatchPractice, None = 8, SetPieces = 9, Goalkeeping = 10 }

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

        /// <summary>VARSAYILAN HAFTA (karar; GameConfig.TrainDefaultWeek — pazartesiden pazara, gün başına sabah ve öğleden sonra seans kodu; lig pazar oynanır): Pzt Rest / Attacking · Sal Tactical / Physical ·
        /// Çar Defending / Technical · Per Attacking / Tactical · Cum Match Practice / Defending · Cmt Technical / Possession · Paz Rest / Rest. Haftada 11 seans: Physical 1, Attacking 2, Defending 2,
        /// Possession 1, Technical 2, Tactical 2, Match Practice 1 — maçın ertesi sabahı dinlenme, Physical salı öğleden sonra, maçtan önceki gün yalnız sakin seanslar. NÖTR PLAN BU HAFTADIR
        /// (TeamTraining.NeutralPlan: alan seviyelerinin nötr noktası bu haftanın dengesi). Yakınında maç olmayan günlerde yapay zekâ bununla çalışır (PlanFor); insan kulübünde COPY DEFAULTS TO
        /// seçilen haftayı bununla doldurur. Dizi eksikse gün Rest / Rest.</summary>
        public static (TrainingSession am, TrainingSession pm) DefaultFor(DayOfWeek dow)
        {
            var w = GameConfig.Current.TrainDefaultWeek; int i = (((int)dow + 6) % 7) * 2;   // pazartesi 0 … pazar 6
            return w != null && i + 1 < w.Length ? (Coded(w[i]), Coded(w[i + 1])) : (TrainingSession.Rest, TrainingSession.Rest);
        }

        /// <summary>Yakında maç yok (PlanFor'un sinceLast / toNext girdisi).</summary>
        public const int NoMatch = 999;

        /// <summary>FİKSTÜRE BAKAN PLAN (karar) — yapay zekâ kulüpleri ve, vekil / otomatik oynatmada, menajerin seçmediği günler. sinceLast = kulübün son maçından bu yana geçen gün, toNext = sıradaki maçına kalan gün
        /// (yoksa NoMatch). Sıra: (1) maçtan sonraki GameConfig.AiTrainRestAfter gün → AiTrainAfter (Rest / Rest); seat = insan kulübü (vekil / otomatik oynatma) → AiTrainSeatAfter (Tactical / Rest: aşinalık çalışılır).
        /// (2) Maça AiTrainPlan'ın kapsadığı kadar gün kaldıysa o günün çifti — maça 1 gün: Technical / Possession · 2: Attacking / Defending · 3: Technical / Defending · 4: Match Practice / Attacking ·
        /// 5: Rest / Physical (ağır seanslar — Physical, Match Practice — maça en uzak iki günde; maça 2 gün kala Attacking / Defending: sık maçta da iki alan çalışılır; maçtan önceki gün yalnız sakin seanslar). (3) Yakında maç yoksa varsayılan hafta (DefaultFor). Maçlar 7 gün arayla oynanırken haftanın içeriği varsayılan haftayla aynıdır
        /// (Attacking 2, Defending 2, Possession 1, Technical 2, Physical 1, Match Practice 1), yalnız iki Tactical'ın yerinde Rest vardır ve sıra maça göredir; sık maçta gün azaldıkça önce ağır seanslar düşer.</summary>
        public static (TrainingSession am, TrainingSession pm) PlanFor(DayOfWeek dow, int sinceLast, int toNext, bool seat = false)
        {
            var c = GameConfig.Current;
            if (sinceLast >= 1 && sinceLast <= c.AiTrainRestAfter) { var a = seat ? c.AiTrainSeatAfter : c.AiTrainAfter; if (a != null && a.Length >= 2) return (Coded(a[0]), Coded(a[1])); }
            var plan = c.AiTrainPlan;
            if (plan != null && toNext >= 1 && toNext * 2 <= plan.Length) return (Coded(plan[toNext * 2 - 2]), Coded(plan[toNext * 2 - 1]));
            return DefaultFor(dow);
        }
        /// <summary>YAPAY ZEKÂNIN ANTRENMAN KALIBI (GameConfig.AiTrainPatterns'ın bir satırı; seçim Sim.AiTraining): haftanın türü (Mode: 0 normal · 1 defansif · 2 hücum), maçın ertesi gününün çifti (After)
        /// ve maça kalan güne göre çiftler (Day[1] maçtan önceki gün … Day[5] maça beş gün kala). Tactical: kalıptaki Tactical seans sayısı (kulübün alışkanlığıyla eşleşir).</summary>
        public sealed class AiPattern
        {
            public int Mode, Tactical; public string Text;
            public (TrainingSession am, TrainingSession pm) After;
            public readonly (TrainingSession am, TrainingSession pm)[] Day = new (TrainingSession, TrainingSession)[AiPatternDays + 1];
        }
        /// <summary>Bir kalıbın kapsadığı maç öncesi gün sayısı (maça 1 … 5 gün; daha uzakta varsayılan hafta).</summary>
        public const int AiPatternDays = 5;
        private static string[] _aiPatSrc; private static List<AiPattern> _aiPat = new List<AiPattern>();
        /// <summary>Ayar dosyasındaki kalıplar, çözülmüş (dizi değişince yeniden). Satır biçimi: "tür: ertesi-gün  5-gün  4-gün  3-gün  2-gün  1-gün", her gün "sabah-öğleden sonra" —
        /// ör. "normal: Rest-Tactical Physical-Attacking MatchPractice-Defending Technical-Tactical Attacking-Defending Technical-Possession". Tür: normal / defensive / attacking (ilk harf yeter).
        /// Seans adları ilk harflerinden tanınır (büyük / küçük harf fark etmez): Phy · Att · Def · Tac · Pos · Rest · Tec · MP (MatchPractice). Bozuk satır (gün sayısı yanlış, tanınmayan ad) atlanır;
        /// geçerli kalıp kalmazsa yapay zekâ eski tek planla çalışır (PlanFor — AiTrainAfter + AiTrainPlan).</summary>
        public static List<AiPattern> AiPatterns()
        {
            var src = GameConfig.Current.AiTrainPatterns;
            if (ReferenceEquals(src, _aiPatSrc)) return _aiPat;
            var list = new List<AiPattern>();
            if (src != null) foreach (var line in src) { var p = ParsePattern(line); if (p != null) list.Add(p); }
            _aiPat = list; _aiPatSrc = src;
            return list;
        }
        private static AiPattern ParsePattern(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            int k = line.IndexOf(':'); if (k <= 0) return null;
            string kind = line.Substring(0, k).Trim().ToLowerInvariant(); if (kind.Length == 0) return null;
            int mode = kind[0] == 'd' ? AiTraining.Defensive : kind[0] == 'a' ? AiTraining.Attacking : kind[0] == 'n' ? AiTraining.Normal : -1; if (mode < 0) return null;
            var days = line.Substring(k + 1).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (days.Length != AiPatternDays + 1) return null;
            var p = new AiPattern { Mode = mode, Text = line.Trim() };
            for (int i = 0; i < days.Length; i++)
            {
                var half = days[i].Split('-'); if (half.Length != 2) return null;
                var am = Named(half[0]); var pm = Named(half[1]); if (am == TrainingSession.None || pm == TrainingSession.None) return null;
                if (i == 0) p.After = (am, pm); else p.Day[AiPatternDays + 1 - i] = (am, pm);   // satırda sıra: ertesi gün, 5 gün kala … 1 gün kala
                if (am == TrainingSession.Tactical) p.Tactical++; if (pm == TrainingSession.Tactical) p.Tactical++;
            }
            return p;
        }
        /// <summary>Kalıp satırındaki seans adı (ilk harflerinden); tanınmazsa None.</summary>
        private static TrainingSession Named(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant();
            if (s.StartsWith("phy")) return TrainingSession.Physical; if (s.StartsWith("att")) return TrainingSession.Attacking; if (s.StartsWith("def")) return TrainingSession.Defending;
            if (s.StartsWith("tac")) return TrainingSession.Tactical; if (s.StartsWith("pos")) return TrainingSession.Possession; if (s.StartsWith("res")) return TrainingSession.Rest;
            if (s.StartsWith("tec")) return TrainingSession.Technical; if (s.StartsWith("mp") || s.StartsWith("mat")) return TrainingSession.MatchPractice;
            if (s.StartsWith("set")) return TrainingSession.SetPieces;
            if (s.StartsWith("gk") || s.StartsWith("goal")) return TrainingSession.Goalkeeping;
            return TrainingSession.None;
        }
        /// <summary>KALIPLI PLAN (yapay zekâ kulübü): maçtan sonraki GameConfig.AiTrainRestAfter gün kalıbın ertesi gün çifti; maça AiPatternDays gün ve daha az kaldıysa o günün çifti; daha uzakta varsayılan hafta.
        /// Kalıp yoksa (null) eski tek plan.</summary>
        public static (TrainingSession am, TrainingSession pm) PlanFor(DayOfWeek dow, int sinceLast, int toNext, AiPattern pattern)
        {
            if (pattern == null) return PlanFor(dow, sinceLast, toNext, false);
            if (sinceLast >= 1 && sinceLast <= GameConfig.Current.AiTrainRestAfter) return pattern.After;
            if (toNext >= 1 && toNext <= AiPatternDays) return pattern.Day[toNext];
            return DefaultFor(dow);
        }
        /// <summary>Kulübün o güne elle yazılmış seansı var mı (menajerin takvimi).</summary>
        public bool TryGet(int day, out (TrainingSession am, TrainingSession pm) v) => _days.TryGetValue(day, out v);
        /// <summary>Ayar dosyasındaki seans kodu (TrainingSession sırası: 0 Physical · 1 Attacking · 2 Defending · 3 Tactical · 4 Possession · 5 Rest · 6 Technical · 7 Match Practice); geçersiz kod Rest.</summary>
        private static TrainingSession Coded(int v) => v >= 0 && v <= (int)TrainingSession.Goalkeeping && v != (int)TrainingSession.None ? (TrainingSession)v : TrainingSession.Rest;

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
        public static readonly TrainingSession[] All = { TrainingSession.Physical, TrainingSession.Attacking, TrainingSession.Defending, TrainingSession.Technical, TrainingSession.Tactical, TrainingSession.Possession, TrainingSession.MatchPractice, TrainingSession.SetPieces, TrainingSession.Goalkeeping, TrainingSession.Rest };

        public static string Label(TrainingSession s) => s switch
        {
            TrainingSession.Physical => "Physical", TrainingSession.Attacking => "Attacking", TrainingSession.Defending => "Defending",
            TrainingSession.Tactical => "Tactical", TrainingSession.Possession => "Possession", TrainingSession.Technical => "Technical",
            TrainingSession.MatchPractice => "Match Practice",
            TrainingSession.SetPieces => "Set Pieces", TrainingSession.Goalkeeping => "Goalkeeping",
            TrainingSession.None => "Choose a training…", _ => "Rest"
        };

        /// <summary>Seansın etkileri (fırça kutusunun üstüne gelince açılan etiket — TrainingPage): (ne, ok — artı yukarı, eksi aşağı, sayısı ok sayısı —, iyi mi). Rakam yok.
        /// Beceriler tek okla (MatchSim.ApplyTraining'in etkilediği bileşikler); kondisyon, seansın kondisyon aralığının yönüyle; sakatlık riski yük kadar okla (1–3; Rest'te satır yok).</summary>
        public static List<(string what, int arrows, bool good)> Effects(TrainingSession s)
        {
            var l = new List<(string what, int arrows, bool good)>();
            switch (s)
            {
                case TrainingSession.Physical: l.Add(("Energy loss in matches", -1, true)); break;
                case TrainingSession.Attacking: l.Add(("Run timing and box movement", 1, true)); break;
                case TrainingSession.Defending: l.Add(("Defensive shape and cover", 1, true)); break;
                case TrainingSession.Possession: l.Add(("Passing options", 1, true)); l.Add(("Rushed passes under pressure", -1, true)); break;
                case TrainingSession.Technical: l.Add(("Pass and control errors", -1, true)); break;
                case TrainingSession.Tactical: l.Add(("Tactic familiarity", 1, true)); break;
                case TrainingSession.MatchPractice: l.Add(("Match sharpness", 1, true)); l.Add(("Attacking, defending, possession, technical", 1, true)); break;
                case TrainingSession.SetPieces: l.Add(("Corner and free-kick delivery", 1, true)); l.Add(("Set-piece marking", 1, true)); break;
                case TrainingSession.Goalkeeping: l.Add(("Keeper handling and sweep timing", 1, true)); break;
                case TrainingSession.None: return l;
            }
            var r = TeamTraining.ConditionRange(s);
            if (r != null && r.Length > 0) { double mid = (r[0] + r[r.Length - 1]) / 2; if (mid != 0) l.Add(("Condition", mid > 0 ? 1 : -1, mid > 0)); }
            int load = TeamTraining.Load(s);
            if (load > 0) l.Add(("Injury risk", load, false));
            return l;
        }
    }

    /// <summary>
    /// YAPAY ZEKÂ KULÜPLERİNİN ANTRENMAN PROGRAMI (karar) — kulübe ve rakibe göre kalıp seçimi (kalıplar GameConfig.AiTrainPatterns; günlere dağıtım TrainingSchedule.PlanFor).
    /// (1) TACTICAL ALIŞKANLIĞI (TacticalHabit): her kulüp haftada 1, 2 ya da 3 Tactical seans yapar — kulübe sabit, dünya seed'i + kulüpten kurayla (paylar GameConfig.AiTrainTacticalShare).
    /// İnsan menajer gibi yapay zekâ da slotlarının bir kısmını aşinalığa harcar (eskiden o slotlar Rest'ti); seans sayısı haftalık stil aşinalığı kazancını çarpar (AiTactics.WeeklyStyleTraining).
    /// (2) HAFTANIN TÜRÜ (WeekMode) sıradaki maça göre: kadro gücü farkı (Best11) ve ev / deplasman — rakip belirgin güçlüyse DEFANSİF hafta (deplasmanda GameConfig.AiTrainGapEasy, evde AiTrainGapHard puan fark yeter),
    /// rakip belirgin zayıfsa HÜCUM haftası (evde AiTrainGapEasy, deplasmanda AiTrainGapHard); tarafsız sahada ikisinin ortası. Temkinli menajer defansife AiTrainGapProfile puan daha kolay, hücuma o kadar zor geçer;
    /// cesur menajer tersi. BİLGİ KURALI: rakibin stiline, mentalitesine, talimatlarına bakılmaz — yalnız kadro gücü ve saha.
    /// Denge kuralı (Balanced): ihmal edilen alan (defansif haftada Attacking, hücum haftasında Defending) nötrün AiTrainNeglect kadar altına indiyse o gün normal kalıp.
    /// (3) KALIP (PatternFor): türü ve Tactical sayısı tutan kalıplardan biri, maç başına kurayla (seed + kulüp + maç günü) — aynı kulüp haftadan haftaya değişir. Tutan yoksa o türde Tactical sayısı en yakın olanlar.
    /// Hepsi dünyanın o anki halinden hesaplanır (saklanmaz): her makinede aynı. Vekil / otomatik oynatmadaki insan kulübü bu programı kullanmaz (eski tek plan — TrainingSchedule.PlanFor, seat).
    /// </summary>
    public static class AiTraining
    {
        public const int Normal = 0, Defensive = 1, Attacking = 2;
        private const int ItHabit = 201, ItPick = 202;   // kuranın kalemleri (MoraleModel / Fitness kalemleriyle çakışmaz)

        /// <summary>Kulübün haftalık Tactical seans alışkanlığı (1–3): paylar GameConfig.AiTrainTacticalShare (1 seans · 2 seans · 3 seans yüzdeleri).</summary>
        public static int TacticalHabit(World world, Club club)
        {
            var sh = GameConfig.Current.AiTrainTacticalShare; if (club == null || sh == null || sh.Length == 0) return 2;
            double sum = 0; foreach (var v in sh) sum += Math.Max(0, v); if (sum <= 0) return 2;
            double u = MoraleModel.Unit(MoraleModel.Salt(world.Settings.Seed, club.Id, 0, ItHabit)) * sum, acc = 0;
            for (int i = 0; i < sh.Length; i++) { acc += Math.Max(0, sh[i]); if (u < acc) return i + 1; }
            return sh.Length;
        }

        /// <summary>Kadro gücü farkı (kulüp − rakip, Best11 puanı) ve saha: (fark, ev sahibi mi, tarafsız mı); maç ya da güç bilinmiyorsa null.</summary>
        public static (double gap, bool home, bool neutral)? Context(World world, Club club, Match next)
        {
            if (club == null || next == null) return null;
            bool home = next.HomeClubId == club.Id; var opp = world.GetClub(home ? next.AwayClubId : next.HomeClubId); if (opp == null) return null;
            double mine = club.Best11(world), theirs = opp.Best11(world); if (mine <= 0 || theirs <= 0) return null;
            return (mine - theirs, home, DomesticCup.IsNeutral(next));
        }

        /// <summary>Sıradaki maça hazırlık haftasının türü: Normal · Defensive · Attacking — güç farkı ve sahadan (ModeFor), sonra denge kuralı (Balanced).</summary>
        public static int WeekMode(World world, Club club, Match next)
        {
            var x = Context(world, club, next); if (x == null) return Normal;
            return Balanced(ModeFor(x.Value.gap, x.Value.home, x.Value.neutral, AiTactics.ProfileOf(world, club)), club.TrainingLevels);
        }
        /// <summary>Güç farkı (kulüp − rakip), saha ve menajer karakterinden haftanın türü (eşikler GameConfig.AiTrainGapEasy / AiTrainGapHard / AiTrainGapProfile).</summary>
        public static int ModeFor(double gap, bool home, bool neutral, AiProfile prof)
        {
            var c = GameConfig.Current;
            double easy = c.AiTrainGapEasy, hard = c.AiTrainGapHard, mid = (easy + hard) / 2;
            double defAt = neutral ? mid : home ? hard : easy, attAt = neutral ? mid : home ? easy : hard;
            if (prof == AiProfile.Cautious) { defAt -= c.AiTrainGapProfile; attAt += c.AiTrainGapProfile; } else if (prof == AiProfile.Bold) { defAt += c.AiTrainGapProfile; attAt -= c.AiTrainGapProfile; }
            defAt = Math.Max(0.5, defAt); attAt = Math.Max(0.5, attAt);
            return -gap >= defAt ? Defensive : gap >= attAt ? Attacking : Normal;
        }
        /// <summary>DENGE KURALI: tek yönlü hafta öteki alanı ihmal eder (defansif hafta Attacking'i, hücum haftası Defending'i). İhmal edilen alanın seviyesi nötrün GameConfig.AiTrainNeglect kadar altına
        /// indiyse (normalize değer ≤ −AiTrainNeglect) o gün normal kalıpla çalışılır: her hafta güçlü rakiple oynayan kulüp hücumunu, her hafta zayıf rakiple oynayan kulüp savunmasını eritmez.
        /// levels yoksa (kurulmamış kulüp) nötr sayılır.</summary>
        public static int Balanced(int mode, double[] levels)
        {
            if (mode == Normal || levels == null || levels.Length < TeamTraining.Areas) return mode;
            var area = mode == Defensive ? TrainingArea.Attacking : TrainingArea.Defending;
            return TeamTraining.Normalized(levels[(int)area], area) <= -GameConfig.Current.AiTrainNeglect ? Normal : mode;
        }

        /// <summary>Sıradaki maça hazırlığın kalıbı (yoksa null: eski tek plan). Maç yoksa (sezon sonu) normal tür.</summary>
        public static TrainingSchedule.AiPattern PatternFor(World world, Club club, Match next)
        {
            var all = TrainingSchedule.AiPatterns(); if (all.Count == 0 || club == null) return null;
            int mode = WeekMode(world, club, next), habit = TacticalHabit(world, club);
            var cand = new List<TrainingSchedule.AiPattern>();
            foreach (var p in all) if (p.Mode == mode && p.Tactical == habit) cand.Add(p);
            if (cand.Count == 0)
            {   // türü tutan, Tactical sayısı en yakın olanlar (o türde hiç kalıp yoksa normal tür, o da yoksa hepsi)
                var pool = all.Where(p => p.Mode == mode).ToList(); if (pool.Count == 0) pool = all.Where(p => p.Mode == Normal).ToList(); if (pool.Count == 0) pool = all;
                int best = pool.Min(p => Math.Abs(p.Tactical - habit));
                cand = pool.Where(p => Math.Abs(p.Tactical - habit) == best).ToList();
            }
            int key = next == null ? 0 : (next.Date.Date - world.Settings.SeasonStart.Date).Days;
            int i = (int)(MoraleModel.Unit(MoraleModel.Salt(world.Settings.Seed, club.Id, key, ItPick)) * cand.Count);
            return cand[Math.Max(0, Math.Min(cand.Count - 1, i))];
        }

        /// <summary>Yapay zekâ kulübünün o günkü iki seansı: sıradaki maçın kalıbından, maça kalan güne göre.</summary>
        public static (TrainingSession am, TrainingSession pm) SessionsFor(World world, Club club, DayOfWeek dow, int sinceLast, int toNext, Match next)
        {
            var plan = TrainingSchedule.PlanFor(dow, sinceLast, toNext, PatternFor(world, club, next));
            // Maç sonrası dinlenme ve taktik çalışmaları korunur. Bir maç döngüsünde
            // en fazla bir teknik seans aynı yükte bir uzmanlık çalışmasına ayrılır.
            if (next == null || club == null || sinceLast <= GameConfig.Current.AiTrainRestAfter || toNext != 3) return plan;
            int cycle = ((next.Date.Date - world.Settings.SeasonStart.Date).Days / 7 + club.Id) % 3;
            if (cycle == 0) return plan;
            var drill = cycle == 1 ? TrainingSession.SetPieces : TrainingSession.Goalkeeping;
            if (plan.am == TrainingSession.Technical) plan.am = drill;
            else if (plan.pm == TrainingSession.Technical) plan.pm = drill;
            return plan;
        }
    }

    // Oyuncuya ait maçlık hazırlık. Sıfır, hiçbir düzeltme yapılmaması demektir.
    public readonly struct MatchPreparation
    {
        public readonly double Run, Shape, Support, Rush, Control, Pass, Energy;
        public readonly double Delivery, Keeper;

        public MatchPreparation(TrainingEffect effect, double attendance, bool keeper, Player player, double? drillReadiness = null, bool requireAttendance = false)
        {
            this = default;
            if (effect == null || attendance <= 0) return;
            var c = GameConfig.Current;
            double Scale(double level, double setting, double cap)
                => Math.Max(-0.5, Math.Min(1, level)) * Math.Min(1, attendance)
                    * Math.Min(cap, Math.Max(0, setting)) / 100.0;
            Energy = Scale(effect.Physical, c.TrainPhysicalEnergyPct, 5);
            if (player != null)
            {
                // Özel çalışma kendi gününün yoklamasını kullanır. Aynı eksik
                // günü ikinci kez genel katılım oranıyla çarpma.
                double ready = drillReadiness ?? attendance;
                if (keeper && player.Position == Position.GK) Keeper = ready * effect.Drill(player, true, requireAttendance);
                else if (!keeper) Delivery = ready * effect.Drill(player, false, requireAttendance);
            }
            if (keeper) return;
            Run = Scale(effect.Attacking, c.TrainAttackPct, 12);
            Shape = Scale(effect.Defending, c.TrainDefendPct, 12);
            Support = Scale(effect.Possession, c.TrainPossessionPct, 8);
            Rush = Scale(effect.Possession, c.TrainRushedPct, 8);
            Pass = Scale(effect.Technical, Math.Min(c.TrainPassErrPct, c.TrainTechnicalPct), 4);
            Control = Scale(effect.Technical, c.TrainControlErrPct, 6);
        }
    }

    public enum TrainingArea : byte { Attacking, Defending, Possession, Technical, Physical }

    /// <summary>
    /// Takım antrenmanının maça etkisi. Kulüp başına beş ALAN SEVİYESİ (0–100): Attacking · Defending · Possession · Technical · Physical. Her seans kendi alanına azalan getiriyle puan ekler
    /// (kazanım × (1 − seviye/100) × antrenör çarpanı; kazanım beceri alanlarında TrainSessionGain, Physical'da TrainPhysicalSessionGain — Gain), her alan her gün biraz erir (yarı ömür: dört beceri alanı TrainHalfLifeDays = 10 gün, Physical TrainPhysicalHalfLifeDays = 42 gün — beceri alanlarında seviye son bir ayın çalışmasını gösterir: bütün haftası tek alana verilen çalışmanın etkisi 30 gün sonra ≈ %1'e iner; hafta başındaki seans hafta sonu maçında hâlâ sayılır).
    /// Match Practice dört beceri alanına çeyrek seans ekler. Maç günü seans yok (yalnız erime).
    ///
    /// NÖTR NOKTA = NÖTR PLANIN DENGESİ (Neutral, NeutralPlan). NÖTR PLAN VARSAYILAN HAFTADIR (karar; TrainingSchedule.DefaultFor, GameConfig.TrainDefaultWeek): haftada Physical 1, Attacking 2, Defending 2,
    /// Possession 1, Technical 2, Tactical 2, Match Practice 1. Bu haftalık sayılarla (seans / 7 gün gün, Match Practice'in çeyrek payları dâhil, antrenör ×1) ulaşılan denge seviyesi "etkisiz" (%0) sayılır; motor bu seviyelerde
    /// antrenmansız kalibrasyonla aynı oynar. Normalize değer (Normalized): seviye ≥ nötr → (seviye − nötr) / (100 − nötr) ∈ [0, 1]; altında → (seviye − nötr) / nötr × 0,5 ∈ [−0,5, 0] — hiç çalışılmayan alan
    /// en çok tavan etkinin yarısı kadar eksi verir. Maç hazırlığı yalnız ilgili olayın hatasını veya hareket tercihini değiştirir.
    /// Ham yetenekler ve maç bileşikleri aynı kalır. Sınırlar MatchPreparation içinde tek yerde uygulanır.
    ///
    /// Yük ve kondisyon: Load Rest 0 · Tactical / Technical / Possession 1 · Attacking / Defending 2 · Physical / Match Practice 3; ConditionMod seans başına aralıktan kurayla (GameConfig.TrainCond*): Rest [+2, +4] · yük 1 olanlar [0, +1] · Attacking / Defending [−2, −1] · Physical [−3, −2] · Match Practice [−4, −3].
    /// Antrenman sakatlığı (GameSession.DailyCondition): maç olmayan günde her sağlıklı oyuncu için olasılık TrainingInjuryPerMille/1000 × günün yükü × yatkınlık (0,5–1,5) × (1 + max(0, 75 − kondisyon)/25);
    /// ağırlık %60 çok hafif · %25 hafif · %12 orta · %3 ağır. Şablonla kulüp başına sezonda ~2–3, dinlenmesiz ağır programla ~6–8.
    /// Antrenör çarpanı (Sim.StaffEffects): teknik ekibin niteliklerinden alan başına ×1,00 → ×1,30 (her kulüpte kendi ekibinden; personeli olmayan kulüp ve personelsiz oyun ×1,00); takım seanslarının kazanımını (alanın koçları),
    /// taktik aşinalığının seans kazancını (Tactic.DailyChange; Tactical) ve bireysel antrenmanın iki hızını (IndividualTraining; Technical + Mental, kalecide kaleci koçu) çarpar; erime, maçla gelen aşinalık ve
    /// Match Practice'in maç formu katkısı çarpılmaz.
    /// Match Practice: maç formu ilk seansta +TrainMatchPracticeSharpness, ikincide yarısı (en çok TrainMatchPracticeSharpnessCap'e kadar), aşinalık +0,5 (TacticalUnits 1/3).
    /// </summary>
    public static class TeamTraining
    {
        // Altyapı için ayrı program. Maç pratiği resmî süre üretmez ve A takımının
        // maç hazırlığına yazılmaz. İki çalışmanın arasında toparlanma günü bulunur.
        public static (TrainingSession am, TrainingSession pm) YouthSessions(DayOfWeek day, bool holiday)
        {
            if (holiday) return (TrainingSession.Rest, TrainingSession.Rest);
            switch (day)
            {
                case DayOfWeek.Monday: return (TrainingSession.Physical, TrainingSession.Technical);
                case DayOfWeek.Tuesday: return (TrainingSession.Defending, TrainingSession.Tactical);
                case DayOfWeek.Wednesday:
                case DayOfWeek.Saturday: return (TrainingSession.MatchPractice, TrainingSession.Rest);
                case DayOfWeek.Thursday: return (TrainingSession.Technical, TrainingSession.Rest);
                case DayOfWeek.Friday: return (TrainingSession.Attacking, TrainingSession.Possession);
                default: return (TrainingSession.Rest, TrainingSession.Rest);
            }
        }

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
            TrainingSession.SetPieces => 1, TrainingSession.Goalkeeping => 1,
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
            TrainingSession.SetPieces => c.TrainCondCalm, TrainingSession.Goalkeeping => c.TrainCondCalm,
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
        public static double Decay(TrainingArea a) => 1.0 - DMath.Pow(0.5, 1.0 / Math.Max(1.0, HalfLife(a)));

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

        /// <summary>Tam katılımda, ilgili olay için referans etki.</summary>
        public static string MatchEffectText(TrainingArea a, double v)
        {
            var e = new TrainingEffect();
            e.Set(a, v);
            var prep = new MatchPreparation(e, 1, false, null);
            string X(double k) => "×" + (1 - k).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            switch (a)
            {
                case TrainingArea.Attacking: return $"koşu zamanlama hatası {X(prep.Run)}";
                case TrainingArea.Defending: return $"hat yerleşim hatası {X(prep.Shape)}";
                case TrainingArea.Possession: return $"destek açısı ağırlığı {X(-prep.Support)} · tam baskıda acele pas {X(prep.Rush)}";
                case TrainingArea.Technical: return $"açık oyun pas sapması {X(prep.Pass)} · kontrol hatası {X(prep.Control)}";
                default: return $"enerji kaybı {X(prep.Energy)}";
            }
        }

        private static double[] _neutral; private static (double, double, double, double, long) _neutralKey;

        /// <summary>Nötr planın haftalık seans sayısı = VARSAYILAN HAFTADAKİ seans sayısı (TrainingSchedule.DefaultFor; GameConfig.TrainDefaultWeek): Physical 1, Attacking 2, Defending 2, Possession 1,
        /// Technical 2, Tactical 2, Match Practice 1; Rest / None 0.</summary>
        public static double NeutralPlan(TrainingSession s)
        {
            if (s == TrainingSession.Rest || s == TrainingSession.None) return 0;
            int n = 0;
            for (int d = 0; d < 7; d++) { var (am, pm) = TrainingSchedule.DefaultFor((DayOfWeek)d); if (am == s) n++; if (pm == s) n++; }
            return n;
        }

        /// <summary>Nötr planın dengesi (nötr nokta): haftalık paylar günlere eşit yayılır (seans / 7 kesirli kazanım; Match Practice dört beceri alanına çeyrek), 60 hafta döndürülür, antrenör çarpanı 1. Ayarlar değişirse yeniden hesaplanır.</summary>
        public static double[] Neutral
        {
            get
            {
                var c = GameConfig.Current; long wk = 0; if (c.TrainDefaultWeek != null) foreach (int v in c.TrainDefaultWeek) wk = unchecked(wk * 11 + v + 1);   // varsayılan haftanın izi
                var key = (c.TrainSessionGain, c.TrainPhysicalSessionGain, c.TrainHalfLifeDays, c.TrainPhysicalHalfLifeDays, wk);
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
        public const int SharpnessRestLoss = 1, SharpnessRestEveryDays = 2;

        // Süre katkısı yalnız sonda yuvarlanır. Uzatmada ve peş peşe maçlarda getirisi azalır.
        // Hazırlık maçında rekabet daha düşük. Eksik ritim, oynadıkça daha hızlı kapanır.
        public static int SharpnessAfterMatch(int sharpness, int minutes, bool friendly = false, int priorMinutes = 0, bool returning = false)
        {
            int start = Math.Max(0, Math.Min(100, sharpness));
            double duration = Math.Max(0, Math.Min(90, minutes)) + 0.45 * Math.Max(0, Math.Min(30, minutes - 90));
            double saturation = Math.Min(1, Math.Max(0, priorMinutes - 90) / 180.0);
            var c = GameConfig.Current;
            double gain = duration / c.SharpnessGainMinutes * (friendly ? c.SharpnessFriendlyShare : 1.0) * (1 - c.SharpnessBusyCut * saturation);
            if (returning) gain *= c.SharpnessReturnShare;
            gain *= 1 + c.SharpnessLowBonus * Math.Max(0, c.SharpnessLowFrom - start) / c.SharpnessLowFrom;
            return Math.Min(100, start + (int)Math.Round(gain, MidpointRounding.AwayFromZero));
        }

        // Süre almayan tüm sağlıklı oyuncular aynı gün sonu kaybına tabidir.
        // İkinci idman maçı yarım katkı verir. Yüksek ritim idman tavanına geri çekilmez.
        public static int SharpnessAfterRestDay(int sharpness, int dayIndex, int practice)
        {
            var c = GameConfig.Current;
            // Maçsız bir haftanın kaybı ritim düştükçe azalır. Düzenli 20–30 dakikalık
            // katkılar, çok düşük ritimde haftalık kaybı karşılayabilmeli.
            var rd = c.SharpnessRestDays;
            int interval = rd != null && rd.Length >= 4 ? Math.Max(1, sharpness >= 60 ? rd[0] : sharpness >= 40 ? rd[1] : sharpness >= 20 ? rd[2] : rd[3])
                : sharpness >= 60 ? SharpnessRestEveryDays : sharpness >= 40 ? 3 : sharpness >= 20 ? 5 : 9;
            if (dayIndex % interval == 0) sharpness = Math.Max(0, sharpness - SharpnessRestLoss);
            int cap = Math.Min(100, c.TrainMatchPracticeSharpnessCap);
            if (practice > 0 && sharpness < cap)
            {
                int unit = Math.Max(0, c.TrainMatchPracticeSharpness);
                sharpness = Math.Min(cap, sharpness + unit + (practice > 1 ? unit / 2 : 0));
            }
            return sharpness;
        }

        // ---------- OYUNCU BAŞINA DİNLENME (karar; Player.RestUntilDay — TRAINING › Individual › REST) ----------
        /// <summary>Oyuncu o gün dinleniyor mu (takım antrenmanına çıkmıyor). Yalnız insan kulübünün A takımında sayılır (çağıran kulübe bakar).</summary>
        public static bool Resting(Player p, int dayIndex) => p != null && p.RestUntilDay >= dayIndex;
        /// <summary>Kalan dinlenme günü (bugün dâhil; dinlenmiyorsa 0).</summary>
        public static int RestDaysLeft(World world, Player p) => world == null || p == null ? 0 : Math.Max(0, p.RestUntilDay - world.Calendar.DayIndex + 1);
        /// <summary>Sağlıklı ve idmana katılan A takım oyuncularının tüm kadroya oranı.</summary>
        public static double Participation(World world, Club club, int dayIndex)
        {
            if (world == null || club == null) return 1;
            int squad = 0, present = 0;
            foreach (int id in club.PlayerIds)
            {
                var p = world.GetPlayer(id);
                if (p == null) continue;
                squad++;
                if (!p.Injured && !(club.IsHuman && Resting(p, dayIndex))) present++;
            }
            return squad == 0 ? 0 : (double)present / squad;
        }

        // Eski kayıtlarda yoklama geçmişi yok. Katılımı, bilinen son dinlenme,
        // transfer tarihi ve kademeli dönüş yükünden yaklaşık olarak hesapla.
        public static double Readiness(Player p, DateTime date, int day, double returnLoad, bool human)
        {
            if (p == null || p.Injured) return 0;
            double joined = p.JoinedOn.HasValue ? Math.Min(1, Math.Max(0, (date.Date - p.JoinedOn.Value.Date).Days / 14.0)) : 1;
            double rest = !human || p.RestUntilDay < 0 ? 1 : 0.75 + Math.Min(4, Math.Max(0, day - p.RestUntilDay - 1)) / 16.0;
            return joined * rest * ReturnReadiness(returnLoad);
        }

        internal static double ReturnReadiness(double returnLoad)
        {
            return 1 - 0.7 * Math.Min(1, Math.Max(0, returnLoad));
        }

        // Etki penceresi son 14 takvim günüdür. Yalnız A takımın çalıştığı
        // günleri paydada tut. Aynı gün yeniden yazılırsa son bilgi geçerlidir.
        internal static void RecordAttendance(Player p, int day, bool trained)
        {
            if (day < 0 || day < p.SquadWorkDay) return;
            int shift = Math.Min(14, day - p.SquadWorkDay);
            p.SquadWorkDays = (ushort)(((p.SquadWorkDays << shift) & 0x3fff) | 1);
            p.SquadAttended = (ushort)(((p.SquadAttended << shift) & 0x3ffe) | (trained ? 1 : 0));
            p.SquadWorkDay = day;
        }

        internal static bool? Attended(Player p, int day)
        {
            int lag = p.SquadWorkDay - day;
            if (day < 0 || lag < 0 || lag >= 14 || (p.SquadWorkDays & (1 << lag)) == 0) return null;
            return (p.SquadAttended & (1 << lag)) != 0;
        }

        public static double SquadAttendance(Player p, int matchDay, bool youth)
        {
            int known = 0, present = 0;
            for (int i = 1; i <= 14; i++)
            {
                bool? at = Attended(p, matchDay - i);
                if (!at.HasValue) continue;
                known++;
                if (at.Value) present++;
            }
            // Eski kayıt veya hiç çalışma yok. Genç takıma kanıtsız katkı verme.
            return known > 0 ? (double)present / known : youth ? 0 : 1;
        }

        public static double[] DayFactors(World world, Club club, int dayIndex, double[] coachByArea)
        {
            double part = Participation(world, club, dayIndex);
            if (part >= 1.0 || coachByArea == null) return coachByArea;
            var f = new double[coachByArea.Length]; for (int i = 0; i < f.Length; i++) f[i] = coachByArea[i] * part;
            return f;
        }

        /// <summary>Kadronun ortalama maç formu (sakat olmayan oyuncular; kimse yoksa 0).</summary>
        public static double SquadSharpness(World world, Club club)
        {
            double sum = 0; int n = 0;
            foreach (var pid in club.PlayerIds) { var p = world.GetPlayer(pid); if (p == null || p.Injured) continue; sum += p.Sharpness; n++; }
            return n == 0 ? 0 : sum / n;
        }

        /// <summary>Sağlıklı kadro için tahmin. Etkin ilk 11 her maçta 90 dakika oynar.
        /// Takvimdeki maç türü, son yedi günlük süreler ve tahmin edilen önceki maçlar hesaba girer.</summary>
        public static double ProjectSharpness(World world, Club club, IEnumerable<(int dayIndex, bool matchDay, int practice)> days)
        {
            var lineup = club.Tactics != null && club.ActiveTactic >= 0 && club.ActiveTactic < club.Tactics.Length ? club.Tactics[club.ActiveTactic]?.Lineup : null;
            var vals = new List<(int id, int s)>(); var restUntil = new List<int>();
            foreach (var pid in club.PlayerIds) { var p = world.GetPlayer(pid); if (p == null || p.Injured) continue; vals.Add((p.Id, p.Sharpness)); restUntil.Add(club.IsHuman ? p.RestUntilDay : -1); }
            if (vals.Count == 0) return 0;
            var projected = new List<int>();
            foreach (var (dayIndex, matchDay, practice) in days)
            {
                var date = world.Settings.SeasonStart.Date.AddDays(dayIndex);
                var loads = matchDay ? Fitness.RecentLoads(world, date, new HashSet<int>(club.PlayerIds)) : null;
                bool friendly = matchDay && world.MatchesOf(club.Id).Any(m => m.Date.Date == date && m.Competition == CompetitionKind.Friendly);
                int prior = matchDay ? 90 * projected.Count(d => d < dayIndex && dayIndex - d <= 7) : 0;
                for (int i = 0; i < vals.Count; i++)
                {
                    var (id, s) = vals[i];
                    if (matchDay)
                    {
                        if (lineup != null && lineup.IsStarter(id))
                        {
                            loads.TryGetValue(id, out var recent);
                            s = SharpnessAfterMatch(s, 90, friendly, prior + recent.WeekMinutes, projected.Count == 0 && recent.EarlyReturn(world.GetPlayer(id)));
                        }
                        else s = SharpnessAfterRestDay(s, dayIndex, 0);
                    }
                    else s = SharpnessAfterRestDay(s, dayIndex, restUntil[i] >= dayIndex ? 0 : practice);
                    vals[i] = (id, s);
                }
                if (matchDay) projected.Add(dayIndex);
            }
            return vals.Average(v => v.s);
        }

        // Son 42 gün. Yeni satırlarda sahada aynı anda geçirilen süre, eski kayıtlarda
        // mevcut dakika tahmini kullanılır. Antrenman günlerinin ağırlığı değişmez.
        public static TrainingEffect EffectOf(World world, Club club, DateTime date)
        {
            var effect = EffectOf(club);
            var days = new HashSet<int>();
            foreach (var match in world.MatchesOf(club.Id).Distinct())
            {
                int ago = (date.Date - match.Date.Date).Days;
                if (ago < 1 || ago > 42) continue;
                days.Add(ago);
                if (!match.Played || match.Summary == null) continue;
                int side = match.HomeClubId == club.Id ? 0 : 1;
                var lines = match.Summary.Players;
                int legacyLength = lines.Any(x => !x.HasInterval) && lines.Any(x => x.Minutes > 90) ? 120 : 90;
                var team = lines.Where(x => x.Team == side && (x.HasInterval ? x.OffSecond > x.OnSecond : x.Minutes > 0)).ToArray();
                for (int i = 0; i < team.Length; i++)
                {
                    var a = team[i];
                    for (int j = 0; j < i; j++)
                    {
                        var b = team[j];
                        double seconds = MatchPlayerLine.SharedSeconds(a, b, legacyLength, out bool estimated);
                        if (seconds <= 0 && !estimated) continue;
                        var first = world.GetPlayer(a.PlayerId);
                        var second = world.GetPlayer(b.PlayerId);
                        if (first == null || second == null || first.JoinedOn?.Date > match.Date.Date || second.JoinedOn?.Date > match.Date.Date) continue;
                        effect.Record(a.PlayerId, b.PlayerId, Math.Min(90, seconds / 60.0) * (43 - ago) / 42.0, estimated);
                    }
                }
            }
            int day = (date.Date - world.Settings.SeasonStart.Date).Days;
            for (int ago = 1; ago <= 14 && day >= ago; ago++)
            {
                if (days.Contains(ago) || !club.Training.TryGet(day - ago, out var plan)) continue;
                void Add(TrainingSession session)
                {
                    if (!Special(session)) return;
                    bool keeper = session == TrainingSession.Goalkeeping;
                    double staff = keeper ? StaffEffects.Factor(StaffEffects.JobQuality(world, club, CoachJob.Goalkeeping))
                        : StaffEffects.TacticalFactor(world, club);
                    effect.RecordDrill(date.Date.AddDays(-ago), day - ago, club.IsHuman, keeper, staff * (15 - ago) / 14.0);
                }
                Add(plan.am);
                Add(plan.pm);
            }
            return effect;
        }

        public static bool Special(TrainingSession s) => s == TrainingSession.SetPieces || s == TrainingSession.Goalkeeping;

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
        // Yalnız maç girdisinde tutulur. Takvim kaydından yeniden oluşturulur.
        private List<(DateTime date, int day, bool human, bool keeper, double weight)> _drills;
        internal void RecordDrill(DateTime date, int day, bool human, bool keeper, double weight)
        {
            if (_drills == null) _drills = new List<(DateTime, int, bool, bool, double)>();
            _drills.Add((date, day, human, keeper, weight));
        }

        public double Drill(Player player, bool keeper, bool requireAttendance = false)
        {
            if (_drills == null || player == null || player.Injured) return 0;
            double units = 0;
            foreach (var d in _drills)
            {
                if (keeper != d.keeper || player.JoinedOn?.Date > d.date) continue;
                // Eski kayıtlarda yalnız son izin bitişi var. İzin, ayarlardaki
                // azami süreden önceki çalışmaları geçersiz kılamaz.
                bool? attended = TeamTraining.Attended(player, d.day);
                if (attended == false || (requireAttendance && !attended.HasValue)) continue;
                if (attended == null && d.human && TeamTraining.Resting(player, d.day)
                    && player.RestUntilDay - d.day < Math.Max(1, GameConfig.Current.PlayerRestMaxDays)) continue;
                units += d.weight;
            }
            return 0.08 * units / (2 + units);
        }

        private Dictionary<(int, int), double> _pairs;
        private HashSet<(int, int)> _estimatedPairs;
        public bool PairEstimated(int a, int b) => _estimatedPairs?.Contains((Math.Min(a, b), Math.Max(a, b))) == true;
        internal void Record(int a, int b, double minutes, bool estimated = false)
        {
            if (estimated)
            {
                if (_estimatedPairs == null) _estimatedPairs = new HashSet<(int, int)>();
                _estimatedPairs.Add((Math.Min(a, b), Math.Max(a, b)));
            }
            if (minutes <= 0) return;
            if (_pairs == null) _pairs = new Dictionary<(int, int), double>();
            var key = (Math.Min(a, b), Math.Max(a, b));
            _pairs.TryGetValue(key, out double previous);
            _pairs[key] = previous + minutes;
        }

        public double Pair(int a, int b) => _pairs != null && _pairs.TryGetValue((Math.Min(a, b), Math.Max(a, b)), out double minutes)
            ? minutes / (minutes + 270) : 0;

        public double Attacking, Defending, Possession, Technical, Physical;
        public double Get(TrainingArea a) => a switch { TrainingArea.Attacking => Attacking, TrainingArea.Defending => Defending, TrainingArea.Possession => Possession, TrainingArea.Technical => Technical, _ => Physical };
        public void Set(TrainingArea a, double v) { switch (a) { case TrainingArea.Attacking: Attacking = v; break; case TrainingArea.Defending: Defending = v; break; case TrainingArea.Possession: Possession = v; break; case TrainingArea.Technical: Technical = v; break; default: Physical = v; break; } }
        public bool IsNeutral => _drills == null && _pairs == null && Attacking == 0 && Defending == 0 && Possession == 0 && Technical == 0 && Physical == 0;
        public static readonly TrainingEffect None = new TrainingEffect();
    }
}
