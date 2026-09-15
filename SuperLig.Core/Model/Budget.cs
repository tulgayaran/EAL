using System;
using System.Globalization;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyun başı bütçe dağılımı (tasarım: "İnsan takımları — oyun başı bütçe dağılımı"). Para birimi €.
    /// Herkese eşit toplam; menajer dört kalemi slider'la ayırır, kalan transfer/draft bütçesidir.
    /// Kalem sınırları toplamın yüzdesi; toplam ve yüzdeler GameConfig.json'dan (BudgetRules).
    /// </summary>
    public sealed class ClubBudget
    {
        public long Total { get; set; } = BudgetRules.DefaultTotal;
        /// <summary>Ana takım: transfer/draft bütçesi (kadro kurma).</summary>
        public long MainTeam { get; set; }
        public long Facilities { get; set; }
        public long Stadium { get; set; }
        public long Scout { get; set; }
        public long Coach { get; set; }
        public long Youth { get; set; }
        /// <summary>Kalan = nakit rezervi (maaş fonu, işletme giderleri).</summary>
        public long Reserve => Total - MainTeam - Facilities - Stadium - Scout - Coach - Youth;
        /// <summary>Dağılım yapıldı mı (oyun başı ekranından geçti).</summary>
        public bool Allocated { get; set; }

        public static ClubBudget Default(long total = 0)
        {
            if (total <= 0) total = BudgetRules.DefaultTotal;
            var b = new ClubBudget { Total = total };
            b.MainTeam = BudgetRules.MainTeam.Default(total);
            b.Facilities = BudgetRules.Facilities.Default(total);
            b.Stadium = BudgetRules.Stadium.Default(total);
            b.Scout = BudgetRules.Scout.Default(total);
            b.Coach = BudgetRules.Coach.Default(total);
            b.Youth = BudgetRules.Youth.Default(total);
            return b;
        }

        public ClubBudget Clone() => (ClubBudget)MemberwiseClone();
    }

    /// <summary>Bir kalemin sınırları (toplamın yüzdesi) ve varsayılanı.</summary>
    public sealed class BudgetItemRule
    {
        public string Name { get; }
        public double MinPct { get; }
        public double MaxPct { get; }
        public double DefaultPct { get; }
        public BudgetItemRule(string name, double minPct, double maxPct, double defaultPct) { Name = name; MinPct = minPct; MaxPct = maxPct; DefaultPct = defaultPct; }
        public long Min(long total) => Money.RoundStep((long)Math.Round(total * MinPct / 100.0));
        public long Max(long total) => Money.RoundStep((long)Math.Round(total * MaxPct / 100.0));
        public long Default(long total) => Money.RoundStep((long)Math.Round(total * DefaultPct / 100.0));
        public bool Allows(long total, long value) => value >= Min(total) && value <= Max(total);
    }

    /// <summary>
    /// Kurallar — GameConfig.json'dan okunur. Varsayılan: toplam €500M; ana takım %10–60 (vars. 40), tesis %5–25 (10), stad %0–30 (10),
    /// scout %2–15 (5), coach %2–15 (5), U21 %10–20 (10); kalan nakit rezervi ≥ %0. (Assistant manager ayrıca seçilecek, bütçede değil.)
    /// </summary>
    public static class BudgetRules
    {
        private static GameConfig C => GameConfig.Current;
        public static long DefaultTotal => C.StartingBudget;
        public static BudgetItemRule MainTeam => new BudgetItemRule("Main team (transfers)", C.MainTeamMinPct, C.MainTeamMaxPct, C.MainTeamDefaultPct);
        public static BudgetItemRule Facilities => new BudgetItemRule("Facilities", C.FacilitiesMinPct, C.FacilitiesMaxPct, C.FacilitiesDefaultPct);
        public static BudgetItemRule Stadium => new BudgetItemRule("Stadium expansion", C.StadiumMinPct, C.StadiumMaxPct, C.StadiumDefaultPct);
        public static BudgetItemRule Scout => new BudgetItemRule("Scouting", C.ScoutMinPct, C.ScoutMaxPct, C.ScoutDefaultPct);
        public static BudgetItemRule Coach => new BudgetItemRule("Coaching", C.CoachMinPct, C.CoachMaxPct, C.CoachDefaultPct);
        public static BudgetItemRule Youth => new BudgetItemRule("U21 academy", C.YouthMinPct, C.YouthMaxPct, C.YouthDefaultPct);
        public static double ReserveMinPct => C.ReserveMinPct;
        public static long ReserveMin(long total) => (long)Math.Round(total * ReserveMinPct / 100.0);

        /// <summary>Sıralı kalem listesi (ekran sırası) — kural + değer okuma/yazma.</summary>
        public static (BudgetItemRule rule, Func<ClubBudget, long> get, Action<ClubBudget, long> set)[] Items => new (BudgetItemRule, Func<ClubBudget, long>, Action<ClubBudget, long>)[]
        {
            (MainTeam, b => b.MainTeam, (b, v) => b.MainTeam = v),
            (Facilities, b => b.Facilities, (b, v) => b.Facilities = v),
            (Stadium, b => b.Stadium, (b, v) => b.Stadium = v),
            (Scout, b => b.Scout, (b, v) => b.Scout = v),
            (Coach, b => b.Coach, (b, v) => b.Coach = v),
            (Youth, b => b.Youth, (b, v) => b.Youth = v),
        };

        /// <summary>Dağılım geçerli mi; değilse İngilizce hata mesajı (UI'da gösterilir).</summary>
        public static bool Validate(ClubBudget b, out string error)
        {
            error = null;
            foreach (var (rule, get, _) in Items)
                if (!rule.Allows(b.Total, get(b))) { error = $"{rule.Name} must be between {Money.Format(rule.Min(b.Total))} and {Money.Format(rule.Max(b.Total))}"; return false; }
            if (b.Reserve < ReserveMin(b.Total)) { error = $"The six items exceed the total budget by {Money.Format(ReserveMin(b.Total) - b.Reserve)}"; return false; }
            return true;
        }
    }

    /// <summary>Para biçimi: € — "€500M", "€12.5M", "€850K". Slider adımı GameConfig.BudgetStep (varsayılan €0,5M).</summary>
    public static class Money
    {
        public static long Step => Math.Max(1, GameConfig.Current.BudgetStep);
        public static long RoundStep(long v) => (long)Math.Round(v / (double)Step) * Step;

        public static string Format(long v)
        {
            var inv = CultureInfo.InvariantCulture;
            string sign = v < 0 ? "-" : ""; v = Math.Abs(v);
            if (v >= 1_000_000_000) return sign + "€" + (v / 1e9).ToString(v % 100_000_000 == 0 ? "0.#" : "0.##", inv) + "B";
            if (v >= 1_000_000) return sign + "€" + (v / 1e6).ToString(v % 100_000 == 0 ? "0.#" : "0.##", inv) + "M";
            if (v >= 1_000) return sign + "€" + (v / 1e3).ToString("0.#", inv) + "K";
            return sign + "€" + v.ToString(inv);
        }
    }
}
