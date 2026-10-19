using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Sim
{
    /// <summary>Antrenman seansı türü (takvim hücresi). Match hücresi saklanmaz — maç günü takvimden gelir, o güne antrenman konmaz. None = seçilmemiş ("Choose a training…").</summary>
    public enum TrainingSession : byte { Physical, Attacking, Defending, Tactical, Possession, Rest, Technical, MatchPractice, None }

    /// <summary>
    /// Antrenman takvimi — FM'deki gibi gün gün, her günde iki seans (sabah / öğleden sonra). Menajer takvim ızgarasında hücreleri boyar (TrainingCommand).
    /// İnsan kulübünde ayarlanmamış gün BOŞTUR ("Choose a training…"); her hafta pazartesi (ve oyunun ilk günü) o haftanın maçsız günleri dolmadan gün ilerlemez
    /// (GameSession.TrainingWeekFilled; gelen kutusuna RESPONSE REQUIRED mesajı). Yapay zekâ kulüpleri hep hafta içi şablonuyla çalışır (Get(…, template: true)). Maç günü antrenman yoktur.
    /// Bugün işleyen etki taktik aşinalığıdır: etkin taktik her Tactical seansta +1,5 (iki seans → +3/gün), taktik seansı olmayan günde etkin taktik ve
    /// diğerleri −0,25 (Tactic.DayTick). Physical/Attacking/Defending/Possession/Rest etkileri maç motoru ve gelişim sistemiyle bağlanacaktır.
    /// </summary>
    public sealed class TrainingSchedule
    {
        /// <summary>Gün → (sabah, öğleden sonra). Anahtar: sezon başından itibaren gün sayısı (GameCalendar.DayIndex ile aynı eksen).</summary>
        private readonly Dictionary<int, (TrainingSession am, TrainingSession pm)> _days = new Dictionary<int, (TrainingSession, TrainingSession)>();

        public IEnumerable<(int day, TrainingSession am, TrainingSession pm)> Entries => _days.OrderBy(kv => kv.Key).Select(kv => (kv.Key, kv.Value.am, kv.Value.pm));
        public int Count => _days.Count;

        /// <summary>Haftanın gününe göre varsayılan (lig pazar): Pzt fizik/savunma · Sal hücum/taktik · Çar savunma/pas · Per hücum/savunma · Cum taktik/dinlenme · Cmt taktik/dinlenme · Paz dinlenme.
        /// Haftada 12 seans: Tactical 3, Defending 3, Attacking 2, Physical 1, Possession 1, Rest 2 (+ pazar) — fizik ve pas haftada birer, gerisi hücum/savunma.</summary>
        public static (TrainingSession am, TrainingSession pm) DefaultFor(DayOfWeek dow) => dow switch
        {
            DayOfWeek.Monday => (TrainingSession.Physical, TrainingSession.Defending),
            DayOfWeek.Tuesday => (TrainingSession.Attacking, TrainingSession.Tactical),
            DayOfWeek.Wednesday => (TrainingSession.Defending, TrainingSession.Possession),
            DayOfWeek.Thursday => (TrainingSession.Attacking, TrainingSession.Defending),
            DayOfWeek.Friday => (TrainingSession.Tactical, TrainingSession.Rest),
            DayOfWeek.Saturday => (TrainingSession.Tactical, TrainingSession.Rest),
            _ => (TrainingSession.Rest, TrainingSession.Rest)
        };

        /// <summary>Gün iki seansıyla ayarlı mı (None sayılmaz).</summary>
        public bool IsSet(int day) => _days.TryGetValue(day, out var v) && v.am != TrainingSession.None && v.pm != TrainingSession.None;
        /// <summary>Günün seansları: ayarlıysa o; değilse template = true → hafta içi şablonu (yapay zekâ), false → (None, None) (insan kulübü: "Choose a training…").</summary>
        public (TrainingSession am, TrainingSession pm) Get(int day, DayOfWeek dow, bool template = true) => _days.TryGetValue(day, out var v) ? v : template ? DefaultFor(dow) : (TrainingSession.None, TrainingSession.None);
        public void Set(int day, TrainingSession am, TrainingSession pm) => _days[day] = (am, pm);
        public void Clear(int day) => _days.Remove(day);
        public void Clear() => _days.Clear();

        /// <summary>O günkü taktik seansı sayısı (0–2); maç gününde 0. template: ayarlanmamış günde şablon sayılsın mı (yapay zekâ evet, insan hayır).</summary>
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

        /// <summary>Seansın ne yaptığı (sayfadaki açıklama; maç motoru gelene kadar planlanan etki).</summary>
        public static string Description(TrainingSession s) => s switch
        {
            TrainingSession.Physical => "Stamina, pace and strength — players tire less; costs condition on the day.",
            TrainingSession.Attacking => "Finishing, movement and crossing; long term the attacking attributes of forwards and wingers.",
            TrainingSession.Defending => "Shape, marking and tackling; long term the defensive attributes of defenders and midfielders.",
            TrainingSession.Tactical => "Familiarity with the trained tactic (chosen under TACTIC FAMILIARITY): +1.5 per session (two sessions = +3 a day). A day without it: −0.25; the tactic played in a match gains +0.5 that day.",
            TrainingSession.Possession => "Passing accuracy and composure under pressure; long term passing, vision and first touch.",
            TrainingSession.Technical => "Ball work — first touch, dribbling, passing, crossing, set pieces; long term the technical attributes.",
            TrainingSession.MatchPractice => "A practice match: match sharpness up, condition down; a little tactical familiarity.",
            TrainingSession.None => "No session chosen yet.",
            _ => "Rest and treatment: condition recovers, injury risk drops, no development."
        };
    }
}
