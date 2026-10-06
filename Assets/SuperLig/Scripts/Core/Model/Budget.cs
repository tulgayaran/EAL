using System;
using System.Globalization;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyun başı bütçe dağılımı (tasarım: "İnsan takımları — oyun başı bütçe dağılımı"). Para birimi €.
    /// Herkese eşit toplam; menajer dört kalemi slider'la ayırır, kalan transfer bütçesidir (tek kasa: bonservis + sezon içi maaşlar).
    /// Kalem sınırları toplamın yüzdesi; toplam ve yüzdeler GameConfig.json'dan (BudgetRules).
    /// </summary>
    public sealed class ClubBudget
    {
        public long Total { get; set; } = BudgetRules.DefaultTotal;
        public long Facilities { get; set; }
        public long Scout { get; set; }
        public long Coach { get; set; }
        public long Youth { get; set; }
        /// <summary>Kalan = TRANSFER bütçesi (bonservis + maaşlar, tek kasa). Ayrı slider yok: dağıtılmayan her şey buraya.</summary>
        public long Transfer => Total - Facilities - Scout - Coach - Youth;
        /// <summary>Dağılım yapıldı mı (oyun başı ekranından geçti).</summary>
        public bool Allocated { get; set; }

        public static ClubBudget Default(long total = 0)
        {
            if (total <= 0) total = BudgetRules.DefaultTotal;
            var b = new ClubBudget { Total = total };
            b.Facilities = BudgetRules.Facilities.Default(total);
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
    /// Kurallar — GameConfig.json'dan okunur. Varsayılan (toplantı kararı 2026-09-21): toplam €500M; tesis €10–30M (%2–6, vars. 4), scout €5–20M (%1–4, vars. 2,5),
    /// coach €10–25M (%2–5, vars. 3,5), U21 €5–30M (%1–6, vars. 3,5); kalan = transfer bütçesi ≥ %10 (vars. 86,5 = €432,5M) — bonservis ve maaşlar bu tek kasadan. Stad genişleme sonraki sezonlarda.
    /// </summary>
    public static class BudgetRules
    {
        private static GameConfig C => GameConfig.Current;
        public static long DefaultTotal => C.StartingBudget;
        public static BudgetItemRule Facilities => new BudgetItemRule("Facilities", C.FacilitiesMinPct, C.FacilitiesMaxPct, C.FacilitiesDefaultPct);
        public static BudgetItemRule Scout => new BudgetItemRule("Scouting", C.ScoutMinPct, C.ScoutMaxPct, C.ScoutDefaultPct);
        public static BudgetItemRule Coach => new BudgetItemRule("Coaching", C.CoachMinPct, C.CoachMaxPct, C.CoachDefaultPct);
        public static BudgetItemRule Youth => new BudgetItemRule("U21 academy", C.YouthMinPct, C.YouthMaxPct, C.YouthDefaultPct);
        public static double TransferMinPct => C.TransferMinPct;
        public static long TransferMin(long total) => (long)Math.Round(total * TransferMinPct / 100.0);

        /// <summary>Sıralı kalem listesi (ekran sırası) — kural + değer okuma/yazma.</summary>
        public static (BudgetItemRule rule, Func<ClubBudget, long> get, Action<ClubBudget, long> set)[] Items => new (BudgetItemRule, Func<ClubBudget, long>, Action<ClubBudget, long>)[]
        {
            (Facilities, b => b.Facilities, (b, v) => b.Facilities = v),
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
            if (b.Transfer < TransferMin(b.Total)) { error = $"Transfer budget must stay at least {Money.Format(TransferMin(b.Total))} ({TransferMinPct:0}% of the total)"; return false; }
            return true;
        }
    }

    /// <summary>Para biçimi: € — "€500M", "€12.5M", "€850K". Slider adımı GameConfig.BudgetStep (varsayılan €0,5M).</summary>
    public static class Money
    {
        public static long Step => Math.Max(1, GameConfig.Current.BudgetStep);
        public static long RoundStep(long v) => (long)Math.Round(v / (double)Step) * Step;

        /// <summary>Bonservis / piyasa değeri adımı (bütçe slider'ının €0,5M'sinden ince — karar: €1,5M'lik oyuncuda €0,5M adım pazarlığı imkânsız kılıyordu):
        /// &lt; €10M → 10K (€1,44M), &lt; €100M → 100K (€23,7M), üstü 500K. Teklif kutusu da 10K'ya yuvarlar.</summary>
        public static long FeeStep(long v) => v < 10_000_000 ? 10_000 : v < 100_000_000 ? 100_000 : 500_000;
        public static long RoundFee(long v) { long s = FeeStep(v); return Math.Max(s, (long)Math.Round(v / (double)s) * s); }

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
