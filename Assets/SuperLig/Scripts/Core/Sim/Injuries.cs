using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Sakatlıklar. Sezon başı sakatlıkları ve iyileşme takvimi burada; maç içi sakatlık maç motorundan gelir (şiddet dağılımı MatchSim'de), süre yine Make ile.
    ///
    /// Dört ağırlık sınıfı (gün penceresi): ÇOK HAFİF 7–24 (1–3 hafta), HAFİF 21–45 (3–6 hafta), ORTA 42–63 (6–9 hafta), AĞIR 60–90 (2–3 ay).
    ///
    /// Sezon başı (draft kapanınca, kadrolar belli olunca) bütün insan kulüpleri TEK PLANLA sakatlanır (SeedHumanClubs): sayı 4–5 ve ağırlık listesi her kulüp için aynıdır —
    /// bir ağır, bir ya da iki çok hafif, kalanlar hafif / orta (bir hafif; iki kaldıysa hafif + orta; üç kaldıysa hafif + orta + rastgele biri). Her yuva için ortak bir
    /// HEDEF YILDIZ çekilir (bütün insan kadrolarının yıldız havuzundan rastgele bir oyuncunun yıldızı) ve her kulüpte o hedefe en yakın yıldızlı oyuncu sakatlanır (eşitlikte
    /// rastgele; en çok bir kaleci). Böylece ağır sakatlık bir kulübün yıldız oyuncusuna denk geldiyse öbür insan kulüpleri de aynı ayarda bir oyuncu kaybeder; sakatlananların
    /// yıldızları kulüpler arasında az çok eşittir. Seed ile deterministik (ağda her kopya aynı). Sakatlanan oyuncular taktik kadrolarından düşer (Quick Pick sakatları zaten
    /// atlar); gelen kutusuna "Pre-season medical" mesajı düşer (adlar tıklanır).
    ///
    /// Gösterim: kesin süre yoktur. Aralık = sınıf penceresi eksi geçen gün ile, kalan günün etrafındaki daralan pencerenin kesişimi: yarı genişlik u = u0 × kalan / toplam
    /// (u0 çok hafif 5, hafif 7, orta 7, ağır 15), merkez = kalan + kayma (kayma = (tuz/100 − 0,5) × u, sakatlığa özgü sabit oran; böylece aralığın ortası gerçek günü ele vermez).
    /// Pencereler sınıf penceresinden dar olduğu için aynı sınıftaki iki sakatlık farklı aralık gösterir ("1–2 weeks" / "2–4 weeks", "3–5 weeks" / "4–7 weeks"). Gerçek gün her
    /// zaman aralığın içindedir. Yazım: alt sınır ≥ 60 gün → ay, alt sınır ≥ 7 → hafta, altı → gün, üst sınır ≤ 3 → "a few days". Her gün ilerleyişinde süresi dolan oyuncu iyileşir.
    ///
    /// Kondisyon ve maç formu: sakatlanınca ikisi de düşer — kondisyon çok hafif ve hafif en çok 70–80 (zaten düşükse değişmez), orta 25–35, ağır 15–25 (GameConfig.InjuryCondition*); ritim kaybı ağırlık ve kaçırılan günlere bağlıdır.
    /// Tedavi süresince kondisyon: çok hafif ve hafif sakatlıkta sağlıklı oyuncu gibi toparlanır (GameConfig.InjuryHealthyRecovery; Fitness.DailyRecovery — iğneyle oynayan oyuncu maça düşük kondisyonla çıkmaz),
    /// ama sakatlığın tavanını geçmez (ConditionCap: çok hafif 82–88, hafif 76–84 — GameConfig.InjuryReturnCondition*; sakatlık başına kura), orta ve ağırda günde +1 (en çok 75); ritim her geçen gün kademeli azalır.
    ///
    /// Dönüş yükü oyuncunun kondisyonuna, maç ritmine ve yakın dönemdeki sürelerine göre azalır.
    /// GameSession.ApplyResult gerçek maç süreleriyle kontrol eder. Yedek kalmak tek başına yükü sıfırlamaz.
    /// Listelerde sakat oyuncunun CON dairesi yerine artı (+) işareti çıkar (çok hafif / hafif turuncu, orta / ağır kırmızı).
    ///
    /// ENJEKSİYON (InjectionMatch, Aggravate): insan kulübünün çok hafif ya da hafif sakatı, kulübün sıradaki resmî maçında GameConfig.InjuryInjectionPct olasılıkla (%25; orta ve ağır
    /// sakatlıkta hak yok; oyuncu + maç + sakatlık başına sabit kura) enjeksiyonla oynayabilir: o maçın kadrosunda sakatlığı sorun sayılmaz (Lineup.Problems). Hak tek maçlıktır; kullanılmadıysa bir sonraki resmî
    /// maç için yeniden çekilir. SAKATLIK BAŞINA TEK İĞNE (karar): oyuncu o maçta oynarsa (sahaya çıkarsa) maç biter bitmez sakatlığı InjuryInjectionExtraDays (7–21) gün uzar ve sakatlık iğneli sayılır
    /// (Injury.InjectionUsed) — iyileşene kadar bir daha iğne hakkı çıkmaz; toplam süre sınıfının penceresini aşarsa sınıf büyür
    /// (çok hafif → hafif → orta → ağır). Yapay zekâ kulüpleri ve vekil enjeksiyon kullanmaz (kadroya yalnız uygun oyuncu alırlar). Hak kuradan yeniden hesaplanır; kayıtta yalnız sakatlığın iğneli olduğu durur (v112).
    /// </summary>
    public static class Injuries
    {
        public static readonly string[] MinorNames = { "Knock to the knee", "Dead leg", "Bruised thigh", "Sprained wrist", "Stiff back", "Twisted ankle" };
        public static readonly string[] LightNames = { "Sprained ankle", "Bruised ribs", "Tight hamstring", "Groin strain", "Twisted knee", "Bruised foot" };
        public static readonly string[] MediumNames = { "Hamstring tear", "Calf strain", "Torn ankle ligaments", "Broken toe", "Thigh strain" };
        public static readonly string[] SeriousNames = { "Torn hamstring", "Dislocated shoulder", "Broken wrist", "Damaged knee cartilage", "Torn calf muscle" };

        /// <summary>Sınıf penceresi (gün) ve başlangıç yarı genişliği.</summary>
        public static (int min, int max, int halfWidth) Window(InjurySeverity s)
        {
            var c = GameConfig.Current;
            var (d, hw) = s switch
            {
                InjurySeverity.Minor => (c.InjuryDaysMinor, 3),
                InjurySeverity.Light => (c.InjuryDaysLight, 7),
                InjurySeverity.Medium => (c.InjuryDaysMedium, 7),
                _ => (c.InjuryDaysSerious, 15)
            };
            int lo = d != null && d.Length > 0 ? Math.Max(1, d[0]) : 7, hi = d != null && d.Length > 1 ? Math.Max(lo, d[1]) : lo;
            return (lo, hi, hw);
        }

        /// <summary>Ağırlığın oyundaki (İngilizce) adı — süreye göre: Minor (çok hafif, 1–2 hafta) · Moderate (hafif, 2–6 hafta) · Serious (orta, 6–9 hafta) · Major (ağır, 2–3 ay); süreler GameConfig.InjuryDays*.
        /// Maç yorumu ("is injured (moderate)"), maç ekranının afişi ("MODERATE INJURY"), INF ipucu, oyuncu sayfası ve gelen kutusu bunu yazar; enum adları kayıt biçimi için aynı kalır.</summary>
        public static string SeverityLabel(InjurySeverity s) => s switch { InjurySeverity.Minor => "Minor", InjurySeverity.Light => "Moderate", InjurySeverity.Medium => "Serious", _ => "Major" };

        public enum Cause { Unspecified, Muscle, Contact }
        private static readonly string[][] MuscleNames =
        {
            new[] { "Tight calf", "Tight thigh", "Stiff back" },
            new[] { "Tight hamstring", "Groin strain" },
            new[] { "Hamstring tear", "Calf strain", "Thigh strain" },
            new[] { "Torn hamstring", "Torn calf muscle" }
        };
        private static readonly string[][] ContactNames =
        {
            new[] { "Knock to the knee", "Dead leg", "Bruised thigh", "Sprained wrist", "Twisted ankle" },
            new[] { "Sprained ankle", "Bruised ribs", "Twisted knee", "Bruised foot" },
            new[] { "Torn ankle ligaments", "Broken toe" },
            new[] { "Dislocated shoulder", "Broken wrist", "Damaged knee cartilage" }
        };

        // Ağırlaşma aynı olayın devamı. İlk olayın ikili mücadeleye katılan rakibini oku.
        public static Cause MatchCause(MatchReport report, int playerId)
        {
            var hit = report.Events.FirstOrDefault(e => e.Type == MatchEventType.Injury && e.PlayerId == playerId);
            return hit == null ? Cause.Unspecified : hit.OtherId >= 0 ? Cause.Contact : Cause.Muscle;
        }

        public static Injury Make(InjurySeverity s, DateTime start, Random rng, Cause cause = Cause.Unspecified)
        {
            var (min, max, _) = Window(s);
            var names = cause == Cause.Muscle ? MuscleNames[(int)s] : cause == Cause.Contact ? ContactNames[(int)s]
                : s == InjurySeverity.Minor ? MinorNames : s == InjurySeverity.Light ? LightNames : s == InjurySeverity.Medium ? MediumNames : SeriousNames;
            return new Injury { Severity = s, Name = names[rng.Next(names.Length)], Start = start.Date, TotalDays = min + rng.Next(max - min + 1), Salt = rng.Next(101) };
        }

        /// <summary>Sakatlığı oyuncuya yazar: kondisyon ve maç formu ağırlığa göre düşer. Kondisyon GameConfig.InjuryCondition* aralığından; sağlıklı gibi toparlanan sakatlıkta (InjuryHealthyRecovery — çok hafif, hafif)
        /// yalnız düşer (zaten düşükse — maçtan yorgun çıkan oyuncu — değişmez; sakatlığın tavanını da geçmez — ConditionCap), öbürlerinde o değere iner.</summary>
        public static void Apply(Player p, Injury inj, Random rng)
        {
            p.Injury = inj;
            p.BackFromInjury = false;
            int severity = (int)inj.Severity;
            var (lo, hi) = ConditionRange(inj.Severity);
            int cond = lo + rng.Next(hi - lo + 1);
            p.Condition = Math.Min(p.Condition, HealthyRecovery(inj.Severity) ? Math.Min(cond, ConditionCap(p, inj)) : cond);
            // Sakatlanmak düşük kondisyonu veya ritmi yükseltmez. Kısa kesinti sınırlı etki yapar. Aynı rastgele çekiliş sırası korunur.
            int disruption = severity + rng.Next(11) / 6;
            p.Sharpness = Math.Max(0, p.Sharpness - disruption);
        }

        /// <summary>Sakatlanınca kondisyonun indiği aralık (GameConfig.InjuryCondition*; en az 1, en çok 100).</summary>
        public static (int lo, int hi) ConditionRange(InjurySeverity s)
        {
            var c = GameConfig.Current;
            var (d, dlo, dhi) = s switch { InjurySeverity.Minor => (c.InjuryConditionMinor, 70, 80), InjurySeverity.Light => (c.InjuryConditionLight, 70, 80), InjurySeverity.Medium => (c.InjuryConditionMedium, 25, 35), _ => (c.InjuryConditionSerious, 15, 25) };
            int lo = Math.Max(1, Math.Min(100, d != null && d.Length > 0 ? d[0] : dlo)), hi = Math.Max(lo, Math.Min(100, d != null && d.Length > 1 ? d[1] : dhi));
            return (lo, hi);
        }

        /// <summary>Bu ağırlıktaki sakatlıkta kondisyon sağlıklı oyuncu gibi mi toparlanır (GameConfig.InjuryHealthyRecovery, ağırlık sırasıyla 1 / 0).</summary>
        public static bool HealthyRecovery(InjurySeverity s)
        {
            var a = GameConfig.Current.InjuryHealthyRecovery; int i = (int)s;
            return a != null && i < a.Length && a[i] != 0;
        }

        public const int RecoveryConditionCap = 75;

        /// <summary>Tedavi boyunca kondisyonun tavanı: sağlıklı gibi toparlanan sakatlıkta GameConfig.InjuryReturnConditionMinor / InjuryReturnConditionLight aralığından sakatlık başına kura (sakatlığın tuzu, oyuncu,
        /// başlangıç günü — her kopyada aynı; sınıf büyürse yeni sınıfın aralığı, aynı kura); orta ve ağırda RecoveryConditionCap (75). Oyuncu sakatlıktan bu tavanın altında döner.</summary>
        public static int ConditionCap(Player p, Injury inj)
        {
            if (inj == null) return 100;
            if (!HealthyRecovery(inj.Severity)) return RecoveryConditionCap;
            var c = GameConfig.Current;
            var r = inj.Severity == InjurySeverity.Minor ? c.InjuryReturnConditionMinor : inj.Severity == InjurySeverity.Light ? c.InjuryReturnConditionLight : null;
            if (r == null || r.Length == 0) return 100;
            int lo = Math.Max(1, Math.Min(100, r[0])), hi = Math.Max(lo, Math.Min(100, r.Length > 1 ? r[1] : r[0]));
            double u = MoraleModel.Unit(MoraleModel.Salt(inj.Salt, p.Id, inj.Start.Ticks / TimeSpan.TicksPerDay, ItCap));
            return Math.Min(hi, lo + (int)Math.Floor(u * (hi - lo + 1)));
        }
        private const int ItCap = 151;   // kuranın kalemi

        /// <summary>Sezon başı planı: sayı (4–5) ve ağırlık listesi — bütün insan kulüpleri için aynı. Bir ağır, 1–2 çok hafif, kalanlar hafif / orta.</summary>
        public static List<InjurySeverity> SeasonPlan(Random rng)
        {
            int n = 4 + rng.Next(2);
            int minor = 1 + rng.Next(2);
            var sev = new List<InjurySeverity> { InjurySeverity.Serious };
            for (int i = 0; i < minor; i++) sev.Add(InjurySeverity.Minor);
            int rest = n - minor - 1;                                   // 1–3
            sev.Add(InjurySeverity.Light);
            if (rest >= 2) sev.Add(InjurySeverity.Medium);
            if (rest >= 3) sev.Add(rng.Next(2) == 0 ? InjurySeverity.Light : InjurySeverity.Medium);
            return sev;
        }

        /// <summary>Sezon başı sakatlıkları, bütün insan kulüpleri birlikte: ortak plan ve her yuva için ortak hedef yıldız (insan kadrolarının yıldız havuzundan); her kulüpte hedefe
        /// en yakın yıldızlı sakatsız oyuncu sakatlanır (eşitlikte rastgele, en çok bir kaleci). Dönüş: kulüp id → sakatlananlar (mesaj için; ağırlık ve ad sırası).</summary>
        public static Dictionary<int, List<Player>> SeedHumanClubs(World world, IList<Club> clubs, DateTime today, int seed)
        {
            var result = new Dictionary<int, List<Player>>();
            var plan = new Random(unchecked(seed * 29 + 77));
            var sev = SeasonPlan(plan);
            var pool = clubs.SelectMany(c => world.PlayersOf(c)).Where(p => p.Injury == null && !p.IsGoalkeeper).Select(p => p.BaseStars).OrderBy(s => s).ToList();
            if (pool.Count == 0) return result;
            var targets = sev.Select(_ => pool[plan.Next(pool.Count)]).ToList();   // yuva başına hedef yıldız: havuzdan rastgele bir oyuncunun yıldızı
            foreach (var club in clubs)
            {
                var rng = new Random(unchecked(seed * 29 + club.Id * 1013 + 77));
                var squad = world.PlayersOf(club).Where(p => p.Injury == null).ToList();
                var picked = new List<Player>();
                result[club.Id] = picked;
                if (squad.Count < 12) continue;
                bool gk = false;
                for (int i = 0; i < sev.Count; i++)
                {
                    double target = targets[i];
                    var p = squad.Where(x => !picked.Contains(x) && !(x.IsGoalkeeper && gk)).OrderBy(x => Math.Abs(x.BaseStars - target)).ThenBy(_ => rng.Next()).FirstOrDefault();
                    if (p == null) break;
                    if (p.IsGoalkeeper) gk = true;
                    picked.Add(p);
                    Apply(p, Make(sev[i], today, rng), rng);
                    foreach (var t in club.Tactics) t.Lineup?.Drop(p.Id);   // sakat oyuncu kadrodan düşer
                }
                result[club.Id] = picked.OrderBy(p => p.Injury.Severity).ThenBy(p => p.Name).ToList();
            }
            return result;
        }

        /// <summary>Tek kulüp (testler / tek insanlı oyun): SeedHumanClubs'ın tek kulüplü hali.</summary>
        public static List<Player> SeedClub(World world, Club club, DateTime today, int seed) => SeedHumanClubs(world, new[] { club }, today, seed).TryGetValue(club.Id, out var l) ? l : new List<Player>();

        /// <summary>Gösterilen aralık (kalan gün, alt–üst). Gerçek kalan gün her zaman içindedir.</summary>
        public static (int low, int high) Range(Injury inj, DateTime today)
        {
            int left = inj.DaysLeft(today);
            if (left <= 0) return (0, 0);
            var (min, max, u0) = Window(inj.Severity);
            int elapsed = inj.DaysElapsed(today);
            double u = u0 * (double)left / Math.Max(1, inj.TotalDays);
            double shift = (inj.Salt / 100.0 - 0.5) * u;
            double lo = left + shift - u, hi = left + shift + u;
            lo = Math.Max(lo, min - elapsed); hi = Math.Min(hi, max - elapsed);   // sınıf penceresiyle kesişim
            int low = Math.Max(1, (int)Math.Floor(lo)), high = Math.Max(low, (int)Math.Ceiling(hi));
            if (left < low) low = left; if (left > high) high = left;
            return (low, high);
        }

        /// <summary>"1–2 weeks", "4–6 weeks", "2–3 months", "4–8 days", "a few days"; iyileştiyse "fit". Alt sınır bir haftayı bulunca hafta, 60 günü bulunca ay.</summary>
        public static string Label(Injury inj, DateTime today)
        {
            var (low, high) = Range(inj, today);
            if (high <= 0) return "fit";
            if (high <= 3) return "a few days";
            if (low < 7) return low == high ? $"{low} days" : $"{low}–{high} days";
            if (low >= 60) { int m1 = low / 30, m2 = (high + 29) / 30; return m1 == m2 ? $"about {m1} months" : $"{m1}–{m2} months"; }
            int w1 = low / 7, w2 = (high + 6) / 7;
            return w1 == w2 ? (w1 == 1 ? "about a week" : $"about {w1} weeks") : $"{w1}–{w2} weeks";
        }

        public static string OutFor(Injury inj, DateTime today) => "out for " + Label(inj, today);

        // ---------- Enjeksiyonla oynatma ----------

        /// <summary>Ağırlığa göre enjeksiyon olasılığı (%): GameConfig.InjuryInjectionPct [çok hafif, hafif, orta, ağır].</summary>
        public static double InjectionPct(InjurySeverity s)
        {
            var a = GameConfig.Current.InjuryInjectionPct; int i = (int)s;
            return a != null && i < a.Length ? a[i] : a != null && a.Length > 0 ? a[a.Length - 1] : 0;
        }

        /// <summary>Kulübün sıradaki resmî maçı (bugün ya da sonra, oynanmamış; hazırlık maçı sayılmaz); yoksa null.</summary>
        public static Match NextOfficialMatch(World w, int clubId)
        {
            Match best = null; var today = w.Calendar.Today.Date;
            foreach (var m in w.MatchesOf(clubId))
                if (!m.Played && m.Competition != CompetitionKind.Friendly && m.Date.Date >= today && (m.HomeClubId == clubId || m.AwayClubId == clubId)
                    && (best == null || m.Date < best.Date || m.Date == best.Date && (int)m.Competition < (int)best.Competition)) best = m;
            return best;
        }

        /// <summary>Sakat oyuncu bu maçta enjeksiyonla oynayabilir mi: insan kulübünün oyuncusu, bu sakatlıkla henüz iğneyle oynamadı (Injury.InjectionUsed — sakatlık başına tek iğne), ağırlığının olasılığı sıfır değil,
        /// maç kulübün sıradaki resmî maçı ve kura tuttu (oyuncu + maç + sakatlık başına sabit).</summary>
        public static bool InjectionFor(World w, Player p, Match m)
        {
            if (p?.Injury == null || p.Injury.InjectionUsed || m == null || m.Played || m.Competition == CompetitionKind.Friendly || !p.ClubId.HasValue || InjectionPct(p.Injury.Severity) <= 0) return false;   // sakatlık başına tek iğne (InjectionUsed)
            var club = w.GetClub(p.ClubId.Value); if (club == null || !club.IsHuman) return false;
            if (m.HomeClubId != club.Id && m.AwayClubId != club.Id) return false;
            var next = NextOfficialMatch(w, club.Id); if (next == null || next.Key != m.Key) return false;
            long salt = MoraleModel.Salt(MoraleModel.MatchSalt(w, m), 0x1A3C, p.Id, p.Injury.Start.Ticks / TimeSpan.TicksPerDay);
            return MoraleModel.Unit(salt) * 100.0 < InjectionPct(p.Injury.Severity);
        }

        /// <summary>Oyuncunun enjeksiyonla oynayabileceği maç (kulübün sıradaki resmî maçı, hak varsa); yoksa null. Arayüz: ipucu ve işaret.</summary>
        public static Match InjectionMatch(World w, Player p)
        {
            if (p?.Injury == null || !p.ClubId.HasValue) return null;
            var m = NextOfficialMatch(w, p.ClubId.Value);
            return m != null && InjectionFor(w, p, m) ? m : null;
        }

        /// <summary>İpucu satırı (arayüz): "Can play the next match with a painkilling injection — playing adds 1–3 weeks to his injury." (hafta aralığı GameConfig.InjuryInjectionExtraDays'ten).</summary>
        public static string InjectionHint() => $"Can play the next match with a painkilling injection — playing adds {InjectionWeeks()} to his injury.";

        /// <summary>İğneyle oynamanın uzattığı süre, hafta olarak ("1–3 weeks"; GameConfig.InjuryInjectionExtraDays'ten).</summary>
        public static string InjectionWeeks()
        {
            var d = GameConfig.Current.InjuryInjectionExtraDays; int lo = d != null && d.Length > 0 ? d[0] : 7, hi = d != null && d.Length > 1 ? d[1] : lo;
            int w1 = Math.Max(1, (int)Math.Round(lo / 7.0)), w2 = Math.Max(w1, (int)Math.Round(hi / 7.0));
            return $"{(w1 == w2 ? $"{w1}" : $"{w1}–{w2}")} week{(w2 == 1 ? "" : "s")}";
        }

        /// <summary>Enjeksiyonla oynadıktan sonra: sakatlık InjuryInjectionExtraDays gün uzar (salt: maç + oyuncu başına kura); toplam süre sınıf penceresini aşarsa sınıf büyür. Dönüş: eklenen gün.</summary>
        public static int Aggravate(Injury inj, long salt)
        {
            int extra = Math.Max(0, MoraleModel.Pick(GameConfig.Current.InjuryInjectionExtraDays, salt));
            inj.TotalDays += extra;
            while (inj.Severity < InjurySeverity.Serious && inj.TotalDays > Window(inj.Severity).max) inj.Severity++;
            return extra;
        }

        /// <summary>Gün ilerleyince: her sakatın iyileşmesi tedavi hızı kadar ilerler (StaffEffects.TreatmentRates — kulübün fizyoterapistlerinin kalitesi ve sayısı: 1,0–1,15 gün/gün,
        /// fizyosu olmayan sakat 1,0; personelsiz oyun 1,0), kondisyonu toparlar (çok hafif / hafif sağlıklı oyuncu gibi sakatlığın tavanına kadar — HealthyRecovery, ConditionCap; orta / ağır günde +1, en çok 75); ilerlemesi süresine ulaşan iyileşir (kondisyon en az 70, maç formu olduğu gibi — maç oynamadan gelmez; Player.BackFromInjury işaretlenir). Dönüş: iyileşenler.</summary>
        public static List<Player> DayTick(World world, Club club, DateTime today)
        {
            var healed = new List<Player>();
            var rates = StaffEffects.TreatmentRates(world, club, today);
            double recover = double.NaN;   // kondisyon koçlarının çarpanı (StaffEffects.RecoveryFactor) — sağlıklı gibi toparlanan sakat varsa bir kez
            foreach (var p in world.PlayersOf(club).Concat(world.YouthOf(club)))
            {
                if (p.Injury == null) continue;
                // Kısa kesinti ve zaten düşük ritim daha az kayba yol açar. İyileşme hızı ayrıca işler.
                int missed = (today.Date - p.Injury.Start.Date).Days;
                var sd = GameConfig.Current.InjurySharpnessDays;
                int interval = sd != null && sd.Length >= 4 ? Math.Max(1, p.Sharpness >= 60 ? sd[0] : p.Sharpness >= 30 ? sd[1] : p.Sharpness >= 15 ? sd[2] : sd[3])
                    : p.Sharpness >= 60 ? 1 : p.Sharpness >= 30 ? 2 : p.Sharpness >= 15 ? 3 : 5;
                if (missed > 0 && missed % (missed <= 7 ? 2 * interval : interval) == 0)
                    p.Sharpness = Math.Max(0, p.Sharpness - 1);
                p.Injury.Progress += (rates.TryGetValue(p.Id, out var r) ? r : 1.0) * Fitness.AgeHeal(p);   // yaş yükü: 30 üstü yıl başına −%4 (veteranın sakatlığı geç geçer)
                if (p.Injury.Healed) { p.Injury = null; p.Condition = Math.Max(p.Condition, 70); p.BackFromInjury = true; healed.Add(p); }   // dönüş yükü maç pratiğiyle azalır
                else if (HealthyRecovery(p.Injury.Severity))
                {   // çok hafif / hafif: sağlıklı oyuncu gibi (taban + açığın yüzdesi × kondisyon koçları × yaş; antrenman seansı etkisi yok), sakatlığın tavanına kadar (ConditionCap — üstündeyse yerinde kalır)
                    int cap = ConditionCap(p, p.Injury);
                    if (p.Condition < cap)
                    {
                        if (double.IsNaN(recover)) recover = StaffEffects.RecoveryFactor(world, club);
                        p.Condition = Math.Max(1, Math.Min(cap, p.Condition + Fitness.DailyRecovery(p, recover, world.Calendar.DayIndex, world.Settings.Seed)));
                    }
                }
                else if (p.Condition < RecoveryConditionCap) p.Condition++;
            }
            return healed;
        }
    }
}
