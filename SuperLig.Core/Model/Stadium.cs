using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Stad bölümü (tribün + kat): kapasite, bilet fiyatı (€, tam sayı) ve taban fiyat (BasePrice — talep modelinin "olağan" fiyatı; menajer fiyatı değiştirince
    /// talep bu tabana göre oranla tepki verir, bkz. Sim.Attendance). Kod: N/S/W/E (kuzey = ana tribün, güney karşısı, batı/doğu = kale arkası) + L/U (alt/üst kat).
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
    /// yapay zekâ kulüpleri gerçek stadının kapasitesini alır (Data.StadiumData; tabloda yoksa kadro değerinden üretilir). Bölüm payları sabittir. İnsan menajer FINANCES › Tickets sekmesinde bölüm bölüm bilet fiyatı belirler (TicketPriceCommand); yapay zekâ taban fiyatta kalır.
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

        /// <summary>Bölüm şablonu: pay (toplam kapasitenin yüzdesi) ve taban fiyat. Kuzey (ana tribün) en pahalı, güney bir kademe altı, batı ve doğu (kale arkası) en ucuz ve eşit; alt kat üst kattan pahalı; ortalama ≈ €65 (dolu stad ≈ €3,25M).</summary>
        private static readonly (string code, string name, double share, int price)[] Template =
        {
            ("NL", "North Stand Lower", 15, 110), ("NU", "North Stand Upper", 11, 80),
            ("SL", "South Stand Lower", 15, 85), ("SU", "South Stand Upper", 11, 60),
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
                int cap = i == Template.Length - 1 ? left : (int)Math.Round(capacity * t.share / 100.0 / 100) * 100;   // yüzlük yuvarlama; son bölüm kalanı alır
                left -= cap;
                s.Sections.Add(new StadiumSection { Code = t.code, Name = t.name, Capacity = cap, Price = t.price, BasePrice = t.price });
            }
            return s;
        }

        /// <summary>Şablonun taban fiyatı (kayıt okuma ve eski kayıtlar için).</summary>
        public static int TemplateBasePrice(string code) { foreach (var t in Template) if (t.code == code) return t.price; return 45; }
        /// <summary>Bilet fiyatları 5'in katıdır (45 · 50 · 55…): en yakın kata yuvarlar (eski kayıttaki 48 / 34 → 50 / 35).</summary>
        public static int RoundTo5(int price) => (int)Math.Round(price / 5.0) * 5;
    }
}
