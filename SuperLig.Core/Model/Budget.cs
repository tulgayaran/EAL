using System;
using System.Globalization;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// KURULUŞ BÜTÇESİ (Finans §1; karar). Para birimi €. Her insan kulübüne iki bütçe verilir: TRANSFER BÜTÇESİ (GameConfig.StartingBudget) ve yıllık PERSONEL BÜTÇESİ (StaffBudgetDefault —
    /// teknik ekip ve scoutların yıllık maaş tavanı). Toplamları (Total) sabittir; menajer aralarında TEK KAYDIRICIYLA para kaydırır: Transfer = Total − Staff (personel bütçesine eklenen
    /// transfer bütçesinden düşer, tersi de). Bu sınıf kurulumdaki seçimi tutar (Club.Budget); oyun içindeki güncel değerler Club.TransferBudget ve Club.StaffBudget'tadır ve kaydırıcı
    /// oyun boyunca açıktır (SetBudgetCommand; FINANCES).
    /// Facilities kurulumda sorulmaz: her kulüpte GameConfig'teki sabit değerdir (FacilitiesDefault → aylık tesis gideri, Sim.Finance) ve bütçelerden düşmez.
    /// Scout, Coach ve Youth alanları kayıt düzeni için durur, her zaman 0'dır (U21 kadroları insan kulüplerine eşit dağıtılır — WorldGen.YouthAcademy.Distribute).
    /// </summary>
    public sealed class ClubBudget
    {
        /// <summary>Transfer bütçesi + personel bütçesi (kurulumdaki toplam; kaydırıcı toplamı değiştirmez).</summary>
        public long Total { get; set; } = BudgetRules.DefaultTotal;
        public long Facilities { get; set; }
        public long Scout { get; set; }
        public long Coach { get; set; }
        public long Youth { get; set; }
        /// <summary>Personel bütçesi (kurulumda seçilen): teknik ekip ve scoutların yıllık maaş tavanı (StaffBudgetMin–Max).</summary>
        public long Staff { get; set; }
        /// <summary>Kurulumdaki TRANSFER bütçesi: toplam − personel bütçesi (draft bonservisleri + ilk yıl maaşları).</summary>
        public long Transfer => Total - Staff;
        /// <summary>Bütçe seçildi mi (oyun başı ekranından geçti).</summary>
        public bool Allocated { get; set; }

        public static ClubBudget Default(long total = 0)
        {
            if (total <= 0) total = BudgetRules.DefaultTotal;
            return new ClubBudget { Total = total, Facilities = BudgetRules.Facilities, Staff = Math.Min(total, BudgetRules.StaffDefault) };
        }

        public ClubBudget Clone() => (ClubBudget)MemberwiseClone();
    }

    /// <summary>
    /// Bütçe kuralları — GameConfig.json'dan okunur. Toplam = transfer bütçesi (StartingBudget, €700M) + personel bütçesi (StaffBudgetDefault, €10M/yıl); kaydırıcı personel bütçesini
    /// StaffBudgetMin–StaffBudgetMax (€2M–€40M) arasında, StaffBudgetStep (€1M) adımıyla oynatır; transfer bütçesi toplamdan kalanıdır. Oyun içinde aralık duruma göre daralır (<see cref="StaffRange"/>).
    /// </summary>
    public static class BudgetRules
    {
        private static GameConfig C => GameConfig.Current;
        public static long DefaultTotal => C.StartingBudget + C.StaffBudgetDefault;
        /// <summary>Kaydırıcının adımı (GameConfig.StaffBudgetStep) ve o adıma yuvarlama.</summary>
        public static long Step => Math.Max(1, C.StaffBudgetStep);
        public static long RoundStep(long v) => (long)Math.Round(v / (double)Step) * Step;
        public static long StaffMin => RoundStep(Math.Max(0, C.StaffBudgetMin));
        public static long StaffMax => Math.Max(StaffMin, RoundStep(C.StaffBudgetMax));
        public static long StaffDefault => Math.Max(StaffMin, Math.Min(StaffMax, RoundStep(C.StaffBudgetDefault)));
        /// <summary>Kurulumda sorulmayan sabit kuruluş değeri (her insan kulübünde aynı).</summary>
        public static long Facilities => C.FacilitiesDefault;
        public const string YearlyWages = "yearly wages";

        /// <summary>Kaydırıcının aralığı (personel bütçesi, kaydırıcı adımına yuvarlı): alt uç = max(StaffMin, personelin yıllık maaş toplamı — adıma YUKARI yuvarlı), üst uç =
        /// min(StaffMax, şimdiki personel bütçesi + harcanabilir transfer parası — adıma aşağı yuvarlı); üst uç alt ucun altına inmez.</summary>
        public static (long min, long max) StaffRange(long staffNow, long transferFree, long committedWages)
        {
            long step = Step;
            long lo = Math.Max(StaffMin, (Math.Max(0, committedWages) + step - 1) / step * step);
            long hi = Math.Min(StaffMax, (staffNow + Math.Max(0, transferFree)) / step * step);
            return (lo, Math.Max(lo, hi));
        }

        /// <summary>Kurulumdaki seçim geçerli mi; değilse İngilizce hata mesajı (ekranda gösterilir).</summary>
        public static bool Validate(ClubBudget b, out string error)
        {
            error = null;
            if (b.Staff < StaffMin || b.Staff > StaffMax) { error = $"Staff budget must be between {Money.Format(StaffMin)} and {Money.Format(StaffMax)}"; return false; }
            if (b.Transfer < 0) { error = "Transfer budget cannot be negative"; return false; }
            return true;
        }
    }

    /// <summary>Para biçimi: € — "€500M", "€12.5M", "€850K". Step / RoundStep: kredi tutarlarının adımı (GameConfig.BudgetStep, €1M); iki bütçenin kaydırıcısının adımı BudgetRules.Step'tir.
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
