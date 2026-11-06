using System;
using System.Globalization;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyun başı bütçe dağılımı (tasarım: "İnsan takımları — oyun başı bütçe dağılımı"). Para birimi €.
    /// Herkese eşit toplam; menajer dört kalemi slider'la ayırır, kalan transfer bütçesidir (tek kasa: bonservis + sezon içi maaşlar).
    /// Kalem sınırları € olarak; toplam ve sınırlar GameConfig.json'dan (BudgetRules).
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

    /// <summary>Bir kalemin sınırları (€, toplamdan bağımsız) ve varsayılanı; toplamı aşamaz. Yüzdeler bilgi için (ekranda sınırların yanında).</summary>
    public sealed class BudgetItemRule
    {
        public string Name { get; }
        /// <summary>Ekranda adın yanına parantezle yazılan not ("initial investment": kuruluş yatırımı — toplamı gider değildir, aylık işletme payı yatırımın yüzdesidir; bkz. MonthlyPct).</summary>
        public string Note { get; }
        /// <summary>Aylık işletme gideri = yatırım × MonthlyPct / 100 (Sim.Finance.MonthlyAllocation); 0 = aylık pay yok (U21: U21 maaşları).</summary>
        public double MonthlyPct { get; }
        public long MinValue { get; }
        public long MaxValue { get; }
        public long DefaultValue { get; }
        public BudgetItemRule(string name, long min, long max, long def, string note = null, double monthlyPct = 0) { Name = name; MinValue = min; MaxValue = max; DefaultValue = def; Note = note; MonthlyPct = monthlyPct; }
        /// <summary>Ekran etiketi: ad + (not).</summary>
        public string Label => string.IsNullOrEmpty(Note) ? Name : $"{Name} ({Note})";
        public long Min(long total) => Money.RoundStep(Math.Min(MinValue, total));
        public long Max(long total) => Money.RoundStep(Math.Min(MaxValue, total));
        public long Default(long total) => Money.RoundStep(Math.Min(DefaultValue, total));
        public double MinPct(long total) => total <= 0 ? 0 : 100.0 * Min(total) / total;
        public double MaxPct(long total) => total <= 0 ? 0 : 100.0 * Max(total) / total;
        public bool Allows(long total, long value) => value >= Min(total) && value <= Max(total);
    }

    /// <summary>
    /// Kurallar — GameConfig.json'dan okunur. Varsayılan: toplam €800M; tesis €10–40M (vars. 25), scout €10–30M (vars. 20), coach €15–40M (vars. 30), U21 €10–35M (vars. 25);
    /// kalan = transfer bütçesi ≥ %20 (€160M; vars. €700M) — bonservis ve maaşlar bu tek kasadan. Stad genişleme sonraki sezonlarda.
    /// </summary>
    public static class BudgetRules
    {
        private static GameConfig C => GameConfig.Current;
        public static long DefaultTotal => C.StartingBudget;
        public const string InitialInvestment = "initial investment";
        public static BudgetItemRule Facilities => new BudgetItemRule("Facilities", C.FacilitiesMin, C.FacilitiesMax, C.FacilitiesDefault, InitialInvestment, C.FacilitiesMonthlyPct);
        public static BudgetItemRule Scout => new BudgetItemRule("Scouting", C.ScoutMin, C.ScoutMax, C.ScoutDefault, InitialInvestment, C.ScoutMonthlyPct);
        public static BudgetItemRule Coach => new BudgetItemRule("Coaching", C.CoachMin, C.CoachMax, C.CoachDefault, InitialInvestment, C.CoachMonthlyPct);
        public static BudgetItemRule Youth => new BudgetItemRule("U21 academy", C.YouthMin, C.YouthMax, C.YouthDefault, InitialInvestment);   // aylık payı yüzde değil: U21 maaşları / 12 (Sim.Finance.MonthlyAllocation)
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

    /// <summary>Para biçimi: € — "€500M", "€12.5M", "€850K". Slider adımı GameConfig.BudgetStep (varsayılan €0,5M).
    /// Oyuncu parası (bonservis, maaş) €0,1M katıdır (FeeStep / WageModel.Round): listeler €M'yi tek ondalıkla, işaretsiz gösterir (Plain) ve toplamlar gizli yuvarlama taşımaz.</summary>
    public static class Money
    {
        public static long Step => Math.Max(1, GameConfig.Current.BudgetStep);
        public static long RoundStep(long v) => (long)Math.Round(v / (double)Step) * Step;

        /// <summary>Bonservis / piyasa değeri adımı: &lt; €100M → €0,1M (listelerde tek ondalık: 1.4 · 23.7), üstü €0,5M. Teklif kutuları ve komutlar da bu adıma yuvarlar.</summary>
        public static long FeeStep(long v) => v < 100_000_000 ? 100_000 : 500_000;
        public static long RoundFee(long v) { long s = FeeStep(v); return Math.Max(s, (long)Math.Round(v / (double)s) * s); }
        /// <summary>İnsan teklifi (bonservis): 0 kalır (bedelsiz), üstü bonservis adımına yuvarlanır.</summary>
        public static long RoundOffer(long v) => v <= 0 ? 0 : RoundFee(v);

        /// <summary>Liste hücresi, € işaretsiz: milyon ve üstü tek ondalıkla "2.9M" / "12.0M" / "120.5M", milyon altı "300K" — € yalnızca sütun başlığında.</summary>
        public static string Plain(long v)
        {
            var inv = CultureInfo.InvariantCulture;
            string sign = v < 0 ? "-" : ""; v = Math.Abs(v);
            if (v >= 1_000_000) return sign + (v / 1e6).ToString("0.0", inv) + "M";
            if (v >= 1_000) return sign + (v / 1e3).ToString("0.#", inv) + "K";
            return sign + v.ToString(inv);
        }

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
