using System;

namespace SuperLig.Core.Model
{
    /// <summary>Sakatlık ağırlığı: çok hafif 1–2 hafta (CON işareti turuncu) · hafif 2–6 hafta (turuncu) · orta 6–9 hafta (kırmızı) · ağır 2–3 ay (kırmızı); süreler GameConfig.InjuryDays*. Kayıtta sayı yazılır (v44 öncesi kayıtta 0/1/2 = hafif/orta/ağır).
    /// Oyundaki adları süreye göredir (Sim.Injuries.SeverityLabel): Minor · Moderate · Serious · Major.</summary>
    public enum InjurySeverity { Minor, Light, Medium, Serious }

    /// <summary>
    /// Bir sakatlık. Gerçek süre (TotalDays) saklanır ama menajere hiç gösterilmez; iyileşme gün gün BİRİKİR (Progress: kulübün fizyoterapistlerinin tedavi hızıyla — Sim.StaffEffects.TreatmentRates,
    /// 1,0–1,15 gün/gün; fizyosu olmayan kulüpte ve personelsiz oyunda 1 gün/gün), Progress ≥ TotalDays olunca oyuncu iyileşir. Ekranda yalnızca bir ARALIK vardır (Sim.Injuries.Range/Label):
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
        /// <summary>Biriken iyileşme (gün; kayıt v80). Günde tedavi hızı kadar artar; TotalDays'e ulaşınca iyileşir.</summary>
        public double Progress { get; set; }

        public bool Healed => Progress >= TotalDays - 1e-9;
        /// <summary>Bağımsız kopya (maç kopyası — Player.MatchCopy).</summary>
        public Injury Copy() => (Injury)MemberwiseClone();
        /// <summary>Bu sakatlıkla iğneyle oynandı (karar: sakatlık başına tek iğne — Sim.Injuries.InjectionFor bir daha hak vermez; kayıt v112).</summary>
        public bool InjectionUsed { get; set; }
        /// <summary>Kalan gün (1 gün/gün hızla): toplam − ilerleme, yukarı yuvarlı.</summary>
        public int DaysLeft(DateTime today) => Math.Max(0, (int)Math.Ceiling(TotalDays - Progress - 1e-9));
        /// <summary>Geçen (iyileşen) gün: ilerleme, aşağı yuvarlı.</summary>
        public int DaysElapsed(DateTime today) => Math.Max(0, Math.Min(TotalDays, (int)Math.Floor(Progress + 1e-9)));
        /// <summary>Eski kayıt (v80 öncesi): ilerleme takvimden (başlangıçtan bugüne geçen gün).</summary>
        public void ProgressFromDates(DateTime today) => Progress = Math.Max(0, Math.Min(TotalDays, (today.Date - Start.Date).Days));
    }
}
