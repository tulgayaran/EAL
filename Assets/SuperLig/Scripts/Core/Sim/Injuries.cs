using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Sakatlıklar. Bugün işleyen kısım: sezon başı sakatlıkları ve iyileşme takvimi; maç içi sakatlık maç motoruyla gelecek.
    ///
    /// Sezon başı (draft kapanınca, kadrolar belli olunca) her insan kulübünün A takımına 4–5 sakat verilir: yarısı (yukarı yuvarlanır) HAFİF 4–6 hafta,
    /// biri AĞIR 2–3 ay, kalanlar ORTA 6–8 hafta; en çok bir kaleci. Seed + kulüp id ile deterministik (ağda her kopya aynı). Sakatlanan oyuncular taktik
    /// kadrolarından düşer (Quick Pick sakatları zaten atlar); gelen kutusuna "Pre-season medical" mesajı düşer (adlar tıklanır).
    ///
    /// Gösterim: kesin süre yoktur. Aralık = sınıf penceresi (hafif 28–42 gün, orta 42–56, ağır 60–90) eksi geçen gün ile, kalan günün etrafındaki
    /// daralan pencerenin kesişimi: yarı genişlik u = u0 × kalan / toplam (u0 hafif 7, orta 7, ağır 15), merkez = kalan + kayma (kayma = (tuz/100 − 0,5) × u,
    /// sakatlığa özgü sabit oran; böylece aralığın ortası gerçek günü ele vermez). Gerçek gün her zaman aralığın içindedir. Yazım: ≥ 60 gün → ay, ≥ 21 → hafta,
    /// altı → gün, ≤ 3 → "a few days". Her gün ilerleyişinde süresi dolan oyuncu iyileşir (mesaj).
    ///
    /// Kondisyon ve maç formu: sakatlanınca ikisi de düşer — kondisyon hafif 35–45, orta 25–35, ağır 15–25; maç formu hafif 30–40, orta 20–30, ağır 10–20.
    /// Tedavi süresince kondisyon günde +1 toparlar (en çok 75); maç formu maç oynamadan yerinde sayar, iyileşince "missing match fitness" ile döner.
    /// Listelerde sakat oyuncunun CON dairesi yerine artı (+) işareti çıkar (hafif turuncu, orta/ağır kırmızı).
    /// </summary>
    public static class Injuries
    {
        public static readonly string[] LightNames = { "Sprained ankle", "Bruised ribs", "Tight hamstring", "Groin strain", "Twisted knee", "Bruised foot" };
        public static readonly string[] MediumNames = { "Hamstring tear", "Calf strain", "Torn ankle ligaments", "Broken toe", "Thigh strain" };
        public static readonly string[] SeriousNames = { "Torn hamstring", "Dislocated shoulder", "Broken wrist", "Damaged knee cartilage", "Torn calf muscle" };

        /// <summary>Sınıf penceresi (gün) ve başlangıç yarı genişliği.</summary>
        public static (int min, int max, int halfWidth) Window(InjurySeverity s) => s switch
        {
            InjurySeverity.Light => (28, 42, 7),
            InjurySeverity.Medium => (42, 56, 7),
            _ => (60, 90, 15)
        };

        public static string SeverityLabel(InjurySeverity s) => s switch { InjurySeverity.Light => "Light", InjurySeverity.Medium => "Medium", _ => "Serious" };

        public static Injury Make(InjurySeverity s, DateTime start, Random rng)
        {
            var (min, max, _) = Window(s);
            var names = s == InjurySeverity.Light ? LightNames : s == InjurySeverity.Medium ? MediumNames : SeriousNames;
            return new Injury { Severity = s, Name = names[rng.Next(names.Length)], Start = start.Date, TotalDays = min + rng.Next(max - min + 1), Salt = rng.Next(101) };
        }

        /// <summary>Sakatlığı oyuncuya yazar: kondisyon ve maç formu ağırlığa göre düşer.</summary>
        public static void Apply(Player p, Injury inj, Random rng)
        {
            p.Injury = inj;
            int sev = (int)inj.Severity;                       // 0 hafif · 1 orta · 2 ağır
            p.Condition = 35 - 10 * sev + rng.Next(11);        // 35–45 · 25–35 · 15–25
            p.Sharpness = 30 - 10 * sev + rng.Next(11);        // 30–40 · 20–30 · 10–20
        }

        public const int RecoveryConditionCap = 75;

        /// <summary>Sezon başı sakatlıkları: kulübün A takımından 4–5 oyuncu. Dönüş: sakatlananlar (mesaj için).</summary>
        public static List<Player> SeedClub(World world, Club club, DateTime today, int seed)
        {
            var rng = new Random(unchecked(seed * 29 + club.Id * 1013 + 77));
            var squad = world.PlayersOf(club).Where(p => p.Injury == null).ToList();
            var picked = new List<Player>();
            if (squad.Count < 12) return picked;
            int n = 4 + rng.Next(2);                       // 4–5
            int light = (n + 1) / 2, serious = 1, medium = n - light - serious;
            var order = squad.OrderBy(_ => rng.Next()).ToList();
            bool gk = false;
            foreach (var p in order)
            {
                if (picked.Count >= n) break;
                if (p.IsGoalkeeper) { if (gk) continue; gk = true; }
                picked.Add(p);
            }
            var sev = new List<InjurySeverity>();
            for (int i = 0; i < light; i++) sev.Add(InjurySeverity.Light);
            for (int i = 0; i < medium; i++) sev.Add(InjurySeverity.Medium);
            for (int i = 0; i < serious; i++) sev.Add(InjurySeverity.Serious);
            sev = sev.OrderBy(_ => rng.Next()).ToList();
            for (int i = 0; i < picked.Count; i++)
            {
                Apply(picked[i], Make(sev[i], today, rng), rng);
                foreach (var t in club.Tactics) t.Lineup?.Drop(picked[i].Id);   // sakat oyuncu kadrodan düşer
            }
            return picked.OrderBy(p => p.Injury.Severity).ThenBy(p => p.Name).ToList();
        }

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

        /// <summary>"4–6 weeks", "2–3 months", "10–14 days", "a few days"; iyileştiyse "fit".</summary>
        public static string Label(Injury inj, DateTime today)
        {
            var (low, high) = Range(inj, today);
            if (high <= 0) return "fit";
            if (high <= 3) return "a few days";
            if (high < 21) return low == high ? $"{low} days" : $"{low}–{high} days";
            if (low >= 60) { int m1 = low / 30, m2 = (high + 29) / 30; return m1 == m2 ? $"about {m1} months" : $"{m1}–{m2} months"; }
            int w1 = Math.Max(1, low / 7), w2 = (high + 6) / 7;
            return w1 == w2 ? $"about {w1} weeks" : $"{w1}–{w2} weeks";
        }

        public static string OutFor(Injury inj, DateTime today) => "out for " + Label(inj, today);

        /// <summary>Gün ilerleyince: sakatların kondisyonu günde +1 toparlar (en çok 75); süresi dolanlar iyileşir (kondisyon en az 70, maç formu olduğu gibi — maç oynamadan gelmez). Dönüş: iyileşenler.</summary>
        public static List<Player> DayTick(World world, Club club, DateTime today)
        {
            var healed = new List<Player>();
            foreach (var p in world.PlayersOf(club).Concat(world.YouthOf(club)))
            {
                if (p.Injury == null) continue;
                if (p.Injury.DaysLeft(today) <= 0) { p.Injury = null; p.Condition = Math.Max(p.Condition, 70); healed.Add(p); }
                else if (p.Condition < RecoveryConditionCap) p.Condition++;
            }
            return healed;
        }
    }
}
