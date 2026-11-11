using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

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
    /// Kondisyon ve maç formu: sakatlanınca ikisi de düşer — kondisyon çok hafif 45–55, hafif 35–45, orta 25–35, ağır 15–25; maç formu 40–50 / 30–40 / 20–30 / 10–20.
    /// Tedavi süresince kondisyon günde +1 toparlar (en çok 75); maç formu maç oynamadan yerinde sayar, iyileşince "missing match fitness" ile döner.
    /// Listelerde sakat oyuncunun CON dairesi yerine artı (+) işareti çıkar (çok hafif / hafif turuncu, orta / ağır kırmızı).
    /// </summary>
    public static class Injuries
    {
        public static readonly string[] MinorNames = { "Knock to the knee", "Dead leg", "Bruised thigh", "Sprained wrist", "Stiff back", "Twisted ankle" };
        public static readonly string[] LightNames = { "Sprained ankle", "Bruised ribs", "Tight hamstring", "Groin strain", "Twisted knee", "Bruised foot" };
        public static readonly string[] MediumNames = { "Hamstring tear", "Calf strain", "Torn ankle ligaments", "Broken toe", "Thigh strain" };
        public static readonly string[] SeriousNames = { "Torn hamstring", "Dislocated shoulder", "Broken wrist", "Damaged knee cartilage", "Torn calf muscle" };

        /// <summary>Sınıf penceresi (gün) ve başlangıç yarı genişliği.</summary>
        public static (int min, int max, int halfWidth) Window(InjurySeverity s) => s switch
        {
            InjurySeverity.Minor => (7, 24, 5),
            InjurySeverity.Light => (21, 45, 7),
            InjurySeverity.Medium => (42, 63, 7),
            _ => (60, 90, 15)
        };

        public static string SeverityLabel(InjurySeverity s) => s switch { InjurySeverity.Minor => "Minor", InjurySeverity.Light => "Light", InjurySeverity.Medium => "Medium", _ => "Serious" };

        public static Injury Make(InjurySeverity s, DateTime start, Random rng)
        {
            var (min, max, _) = Window(s);
            var names = s == InjurySeverity.Minor ? MinorNames : s == InjurySeverity.Light ? LightNames : s == InjurySeverity.Medium ? MediumNames : SeriousNames;
            return new Injury { Severity = s, Name = names[rng.Next(names.Length)], Start = start.Date, TotalDays = min + rng.Next(max - min + 1), Salt = rng.Next(101) };
        }

        /// <summary>Sakatlığı oyuncuya yazar: kondisyon ve maç formu ağırlığa göre düşer.</summary>
        public static void Apply(Player p, Injury inj, Random rng)
        {
            p.Injury = inj;
            int sev = (int)inj.Severity - 1;                   // −1 çok hafif · 0 hafif · 1 orta · 2 ağır
            p.Condition = 35 - 10 * sev + rng.Next(11);        // 45–55 · 35–45 · 25–35 · 15–25
            p.Sharpness = 30 - 10 * sev + rng.Next(11);        // 40–50 · 30–40 · 20–30 · 10–20
        }

        public const int RecoveryConditionCap = 75;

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
            var pool = clubs.SelectMany(c => world.PlayersOf(c)).Where(p => p.Injury == null && !p.IsGoalkeeper).Select(p => p.CurrentStars).OrderBy(s => s).ToList();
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
                    var p = squad.Where(x => !picked.Contains(x) && !(x.IsGoalkeeper && gk)).OrderBy(x => Math.Abs(x.CurrentStars - target)).ThenBy(_ => rng.Next()).FirstOrDefault();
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

        /// <summary>Gün ilerleyince: her sakatın iyileşmesi tedavi hızı kadar ilerler (StaffEffects.TreatmentRates — insan kulübünde fizyoterapistlerin kalitesi ve sayısı: 0,85–1,15 gün/gün,
        /// fizyosu olmayan sakat 0,85; yapay zekâ ve personelsiz kayıt 1,0), kondisyonu günde +1 toparlar (en çok 75); ilerlemesi süresine ulaşan iyileşir (kondisyon en az 70, maç formu olduğu gibi — maç oynamadan gelmez). Dönüş: iyileşenler.</summary>
        public static List<Player> DayTick(World world, Club club, DateTime today)
        {
            var healed = new List<Player>();
            var rates = StaffEffects.TreatmentRates(world, club, today);
            foreach (var p in world.PlayersOf(club).Concat(world.YouthOf(club)))
            {
                if (p.Injury == null) continue;
                p.Injury.Progress += (rates.TryGetValue(p.Id, out var r) ? r : 1.0) * Fitness.AgeHeal(p);   // yaş yükü: 30 üstü yıl başına −%4 (veteranın sakatlığı geç geçer)
                if (p.Injury.Healed) { p.Injury = null; p.Condition = Math.Max(p.Condition, 70); healed.Add(p); }
                else if (p.Condition < RecoveryConditionCap) p.Condition++;
            }
            return healed;
        }
    }
}
