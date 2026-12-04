using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Stad bölümü (tribün + kat): kapasite, bilet fiyatı (€, tam sayı) ve taban fiyat (BasePrice — talep modelinin "olağan" fiyatı; menajer fiyatı değiştirince
    /// talep bu tabana göre oranla tepki verir, bkz. Sim.Attendance). Kod: N/S/W/E (kuzey ve güney = uzun kenarlar, batı/doğu = kale arkası) + L/U (alt/üst kat).
    /// Karşılıklı tribünler eştir (kuzey ↔ güney, batı ↔ doğu; Stadium.MirrorCode): eş bölümler aynı taban fiyatı ve aynı bilet fiyatını taşır — dört fiyat grubu.
    /// </summary>
    public sealed class StadiumSection
    {
        public string Code { get; set; }
        public string Name { get; set; }
        public int Capacity { get; set; }
        public int Price { get; set; }
        public int BasePrice { get; set; }
        /// <summary>Bu sezon satılan kombine (sezonluk bilet) sayısı: bu koltuklar her ev lig maçında doludur, maç bileti olarak satılmaz (Sim.SeasonTickets).</summary>
        public int SeasonTickets { get; set; }
        public override string ToString() => $"{Code} {Name} {Capacity} €{Price}";
    }

    /// <summary>
    /// Stad: sekiz bölüm (dört tribün × iki kat); kapasite bölümlerin toplamıdır. İnsan kulüplerine oyun başında 50.000 kişilik stad verilir (GameConfig.StadiumCapacity);
    /// yapay zekâ kulüpleri gerçek stadının kapasitesini alır (Data.StadiumData; tabloda yoksa kadro değerinden üretilir). Bölüm payları sabittir. İnsan menajer FINANCES › Tickets sekmesinde
    /// bilet fiyatını DÖRT GRUPTA belirler (TicketPriceCommand): kuzey + güney alt kat, kuzey + güney üst kat, batı + doğu alt kat, batı + doğu üst kat — karşılıklı tribünler simetriktir,
    /// bir bölümün fiyatı eşine de yazılır. Yapay zekâ taban fiyatta kalır.
    /// </summary>
    public sealed class Stadium
    {
        public List<StadiumSection> Sections { get; } = new List<StadiumSection>();
        public int Capacity => Sections.Sum(s => s.Capacity);
        public StadiumSection Section(string code) => Sections.FirstOrDefault(s => s.Code == code);
        /// <summary>Kapasiteyle ağırlıklı ortalama bilet fiyatı (€).</summary>
        public double AveragePrice => Capacity == 0 ? 0 : Sections.Sum(s => (double)s.Capacity * s.Price) / Capacity;
        /// <summary>Tam dolu stadın bilet geliri (€).</summary>
        public long FullGate => Sections.Sum(s => (long)s.Capacity * s.Price);

        /// <summary>Bölüm şablonu: pay (toplam kapasitenin yüzdesi) ve taban fiyat. Karşılıklı tribünler eşit: kuzey ve güney (uzun kenarlar) pahalı, batı ve doğu (kale arkası) ucuz; alt kat üst kattan pahalı;
        /// ortalama ≈ €65 (dolu stad ≈ €3,25M). Kuzey / güney tabanı eski ayrı fiyatların (110 / 85 ve 80 / 60) ortasıdır: toplam gelir düzeyi aynı kalır.</summary>
        private static readonly (string code, string name, double share, int price)[] Template =
        {
            ("NL", "North Stand Lower", 15, 95), ("NU", "North Stand Upper", 11, 70),
            ("SL", "South Stand Lower", 15, 95), ("SU", "South Stand Upper", 11, 70),
            ("WL", "West Stand Lower", 14, 50), ("WU", "West Stand Upper", 10, 35),
            ("EL", "East Stand Lower", 14, 50), ("EU", "East Stand Upper", 10, 35),
        };

        public static Stadium Default(int capacity = 0)
        {
            if (capacity <= 0) capacity = GameConfig.Current.StadiumCapacity;
            var s = new Stadium();
            int left = capacity;
            for (int i = 0; i < Template.Length; i++)
            {
                var t = Template[i];
                int cap = i == Template.Length - 1 ? left : Math.Min(left, (int)Math.Round(capacity * t.share / 100.0 / 100) * 100);   // yüzlük yuvarlama; son bölüm kalanı alır; bölüm kalan koltuğu aşmaz (küçük stad)
                left -= cap;
                s.Sections.Add(new StadiumSection { Code = t.code, Name = t.name, Capacity = cap, Price = t.price, BasePrice = t.price });
            }
            return s;
        }

        /// <summary>Karşı tribündeki eş bölümün kodu — kuzey ↔ güney, batı ↔ doğu, aynı kat ("NL" ↔ "SL", "WU" ↔ "EU"); tanınmayan kodda null.</summary>
        public static string MirrorCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length != 2) return null;
            char m = code[0] == 'N' ? 'S' : code[0] == 'S' ? 'N' : code[0] == 'W' ? 'E' : code[0] == 'E' ? 'W' : '\0';
            return m == '\0' ? null : m.ToString() + code[1];
        }
        /// <summary>Bölümün eşi (karşı tribün, aynı kat); yoksa null.</summary>
        public StadiumSection Mirror(StadiumSection s) => s == null ? null : Section(MirrorCode(s.Code));
        /// <summary>Fiyat grubunun adı (iki eş bölüm): "North &amp; South Lower", "West &amp; East Upper"; tanınmayan kodda kodun kendisi.</summary>
        public static string PairName(string code)
        {
            if (MirrorCode(code) == null) return code ?? "";
            return (code[0] == 'N' || code[0] == 'S' ? "North & South " : "West & East ") + (code[1] == 'U' ? "Upper" : "Lower");
        }
        /// <summary>Grubun ilk bölümü mü (kuzey / batı) — listelerde grup bir kez yazılsın; eşi olmayan bölüm de ilk sayılır.</summary>
        public static bool IsPairLead(string code) => MirrorCode(code) == null || code[0] == 'N' || code[0] == 'W';

        /// <summary>Şablonun taban fiyatı (kayıt okuma ve eski kayıtlar için).</summary>
        public static int TemplateBasePrice(string code) { foreach (var t in Template) if (t.code == code) return t.price; return 45; }
        /// <summary>Bilet fiyatları 5'in katıdır (45 · 50 · 55…): en yakın kata yuvarlar (eski kayıttaki 48 / 34 → 50 / 35).</summary>
        public static int RoundTo5(int price) => (int)Math.Round(price / 5.0) * 5;
    }
}
