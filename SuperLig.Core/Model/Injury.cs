using System;

namespace SuperLig.Core.Model
{
    /// <summary>Sakatlık ağırlığı: çok hafif 1–3 hafta (CON işareti turuncu) · hafif 3–6 hafta (turuncu) · orta 6–9 hafta (kırmızı) · ağır 2–3 ay (kırmızı). Kayıtta sayı yazılır (v44 öncesi kayıtta 0/1/2 = hafif/orta/ağır).</summary>
    public enum InjurySeverity { Minor, Light, Medium, Serious }

    /// <summary>
    /// Bir sakatlık. Gerçek süre (TotalDays) saklanır ama menajere hiç gösterilmez; ekranda yalnızca bir ARALIK vardır (Sim.Injuries.Range/Label):
    /// başta ağırlık sınıfının içinde sakatlığa özgü bir aralık ("1–2 weeks", "4–6 weeks"), gün geçtikçe daralır — kalan gün etrafında yarı genişliği kalan süreyle orantılı küçülen bir pencere
    /// (sınıf penceresiyle kesişimi), merkezi sakatlığa özgü sabit bir kaymayla gerçek günün üstüne oturmaz. Gerçek gün her zaman aralığın içindedir.
    /// </summary>
    public sealed class Injury
    {
        public string Name { get; set; } = "";
        public InjurySeverity Severity { get; set; }
        public DateTime Start { get; set; }
        /// <summary>Gerçek toplam süre (gün) — gizli.</summary>
        public int TotalDays { get; set; }
        /// <summary>Aralık merkezinin kayması için sakatlığa özgü tuz (0–100).</summary>
        public int Salt { get; set; }

        public DateTime End => Start.Date.AddDays(TotalDays);
        public int DaysLeft(DateTime today) => Math.Max(0, (End - today.Date).Days);
        public int DaysElapsed(DateTime today) => Math.Max(0, Math.Min(TotalDays, (today.Date - Start.Date).Days));
    }
}
