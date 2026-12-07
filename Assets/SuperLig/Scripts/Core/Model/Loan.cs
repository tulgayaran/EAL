using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>Kiralık oyuncuya verilen oynatma sözü (FM: Agreed Playing Time). Kayıtta ve ağda sayı olarak; yeni değer sona eklenir.
    /// Ayın "oynadı" sayılması bu söze bağlıdır (GameConfig.LoanPlayingShare: kulübün o ayki resmî maçlarının payı — Important Player ve Regular Starter'da İLK 11'de başladığı,
    /// Squad Player ve Impact Sub'da OYNADIĞI maçlar; söz yoksa bir maçta oynaması yeter).</summary>
    public enum LoanPlayingTime { None = 0, ImportantPlayer = 1, RegularStarter = 2, SquadPlayer = 3, ImpactSub = 4 }

    /// <summary>Kiralığın süresi: sezon sonuna kadar ya da kış penceresinin açılışına kadar (yalnız yaz döneminde seçilebilir).</summary>
    public enum LoanDuration { EndOfSeason = 0, UntilJanuary = 1 }

    /// <summary>
    /// Kiralık teklifinin şartları (FM "Loan Offer" sayfası; tasarım §9 "Kiralık"). Aylık ücret ve maaş payı AYA GÖRE işler: oyuncu o ay oynadıysa (oynatma sözüne göre — LoanPlayingTime)
    /// Playing, oynamadıysa Unused değerleri. Ücreti alan kulüp verene öder; maaş payı maaşın alan kulübün ödediği yüzdesidir (kalanı veren kulüp öder).
    /// Maddeler: oynatma sözü, tercih edilen mevki (seçilirse yalnız o mevkide oynadığı maç sayılır; −1 = yok). Seçenekler: kupa maçında oynayabilir, kendi kulübüne karşı oynayabilir,
    /// veren kulüp geri çağırabilir, alan kulüp kiralığı erken bitiremez.
    /// </summary>
    public sealed class LoanTerms
    {
        public long PlayingFee { get; set; }
        public long UnusedFee { get; set; }
        public int PlayingWagePct { get; set; }
        public int UnusedWagePct { get; set; }
        public LoanDuration Duration { get; set; }
        public LoanPlayingTime PlayingTime { get; set; }
        /// <summary>Tercih edilen mevki (Position sayısı); −1 = seçilmedi.</summary>
        public int PreferredPosition { get; set; } = -1;
        public bool CupMatches { get; set; } = true;
        public bool AgainstOwnTeam { get; set; }
        public bool Recall { get; set; }
        public bool NoTermination { get; set; }
        public LoanTerms Clone() => (LoanTerms)MemberwiseClone();
        /// <summary>Aylık paket (€): ücret + maaşın alan kulübün ödediği kısmı — oynadığı ay ve oynamadığı ay.</summary>
        public long PlayingPackage(long yearlyWage) => PlayingFee + yearlyWage / 12 * PlayingWagePct / 100;
        public long UnusedPackage(long yearlyWage) => UnusedFee + yearlyWage / 12 * UnusedWagePct / 100;
        public bool Same(LoanTerms o) => o != null && PlayingFee == o.PlayingFee && UnusedFee == o.UnusedFee && PlayingWagePct == o.PlayingWagePct && UnusedWagePct == o.UnusedWagePct && Duration == o.Duration
            && PlayingTime == o.PlayingTime && PreferredPosition == o.PreferredPosition && CupMatches == o.CupMatches && AgainstOwnTeam == o.AgainstOwnTeam && Recall == o.Recall && NoTermination == o.NoTermination;
    }

    /// <summary>
    /// Kiralık teklifi (TransferBid'in kiralık karşılığı; durumlar aynı — BidStatus): alan kulüp şartlarını gönderir, veren kulüp kabul eder, reddeder ya da karşı teklif verir; alan karşı teklifi kabul eder,
    /// düzenleyip yeniden gönderir ya da çekilir. Yönetim denetimi ve oyuncuyla sözleşme görüşmesi yoktur: kulüpler anlaşınca (Accepted) kiralık kurulur (PlayerLoan), oyuncu ilk açık transfer gününde gider
    /// (Completed). Üç yön: insan → yapay zekâ kulübü (Sim.LoanAi.Decide), yapay zekâ kulübü → insan (AiBuyer; Sim.LoanAi.Reply), insan → insan.
    /// </summary>
    /// <summary>Kiralık teklif geçmişinin bir adımı (LoanBid.Steps): alan kulübün teklifi ya da veren kulübün karşı teklifi (BidStep'in kiralık karşılığı).</summary>
    public sealed class LoanStep
    {
        public DateTime Date { get; set; }
        public int ClubId { get; set; }
        public bool Final { get; set; }
        public LoanTerms Terms { get; set; }
    }

    public sealed class LoanBid
    {
        public int Id { get; set; }
        public int PlayerId { get; set; }
        /// <summary>Alan (kiralayan) kulüp ve veren (oyuncunun sahibi) kulüp.</summary>
        public int BuyerClubId { get; set; }
        public int SellerClubId { get; set; }
        public int BuyerSeat { get; set; } = -1;
        public int SellerSeat { get; set; } = -1;
        public BidStatus Status { get; set; }
        public int Round { get; set; }
        public LoanTerms Offer { get; set; } = new LoanTerms();
        public LoanTerms Counter { get; set; }
        public LoanTerms Previous { get; set; }
        public LoanTerms Agreed { get; set; }
        public DateTime Opened { get; set; }
        public DateTime? ReplyOn { get; set; }
        public DateTime? ClosedOn { get; set; }
        // --- yapay zekâ veren kulübün pazarlık durumu (Sim.LoanAi.Decide; ilk yanıtta kurulur) ---
        /// <summary>Oyuncunun veren kulüpteki sınıfı (LoanAi.LoanClass; −1 = henüz kurulmadı).</summary>
        public int Class { get; set; } = -1;
        /// <summary>İstenen aylık paket (€): açılış, bugünkü (tur tur iner) ve taban.</summary>
        public long OpenAsk { get; set; }
        public long Ask { get; set; }
        public long AskFloor { get; set; }
        /// <summary>Veren kulübün kabul ettiği en düşük maaş payı (%).</summary>
        public int WageFloor { get; set; }
        public int MaxRounds { get; set; }
        public bool Final { get; set; }
        /// <summary>Kulüp görüşmeye girdi (fiyat söyledi): "kiralık değil" kurası bir daha çekilmez.</summary>
        public bool Talked { get; set; }
        // --- yapay zekâ alan kulübün pazarlık durumu (Sim.LoanAi.Reply; teklif açılırken kurulur). MaxRounds onda yükseltme hakkıdır. ---
        /// <summary>Gizli tavan: aylık paketin (oynadığı / oynamadığı ayın büyüğü) aşamayacağı tutar (€).</summary>
        public long Ceiling { get; set; }
        public string Response { get; set; } = "";
        public bool Open => Status == BidStatus.Sent || Status == BidStatus.Countered;
        public bool AiBuyer => BuyerSeat < 0 && SellerSeat >= 0;
        public LoanTerms Table => Status == BidStatus.Countered && Counter != null ? Counter : Offer;
        /// <summary>Şart geçmişi: masaya konan her teklif ve karşı teklif, sırasıyla (LoanStep; kayıtta v106'dan).</summary>
        public List<LoanStep> Steps { get; } = new List<LoanStep>();
        public void AddStep(DateTime date, int clubId, LoanTerms terms, bool final = false) { if (terms != null) Steps.Add(new LoanStep { Date = date, ClubId = clubId, Final = final, Terms = terms.Clone() }); }
    }

    /// <summary>Arranged = anlaşıldı, oyuncu pencere açılışını bekliyor · Active = oyuncu alan kulüpte · Ended = bitti (süre doldu, geri çağrıldı ya da erken bitirildi) · Cancelled = başlamadan düştü.</summary>
    public enum LoanStatus { Arranged = 0, Active = 1, Ended = 2, Cancelled = 3 }

    /// <summary>
    /// Kiralık sözleşmesi (World.Loans; akış GameSession.Loans.cs). Oyuncu Starts günü alan kulübün A takımına geçer (Player.ClubId = alan kulüp; sözleşmesi ve maaşı veren kulüpte kalır),
    /// Ends günü geri döner (FromYouth: U21 kadrosundan gittiyse oraya). Ay sayaçları her ay başında kapanır (LoansMonthly): alan kulübün o ayki resmî maçları (Matches), oyuncunun oynadıkları (Apps)
    /// ve ilk 11'de başladıkları (Starts) — söz tutulduysa ay "oynadı", tutulmadıysa "oynamadı" (Missed üst üste tutulmayan ay sayısı; GameConfig.LoanMissedMonths'a varınca veren kulüp geri çağırabilir).
    /// Maçları oynanmayan kulüpte (lig ve kupalarımızın dışında) ay kurayla belirlenir (Sim.LoanAi.SimPlayed).
    /// Yapay zekâ kulüpleri arasındaki kiralıkta (GameSession.AiLoansDaily) teklif kaydı yoktur (BidId 0) ve para akmaz.
    /// </summary>
    public sealed class PlayerLoan
    {
        public int Id { get; set; }
        public int PlayerId { get; set; }
        /// <summary>Veren (sahibi) kulüp ve alan kulüp.</summary>
        public int FromClubId { get; set; }
        public int ToClubId { get; set; }
        public int BidId { get; set; }
        public LoanTerms Terms { get; set; } = new LoanTerms();
        public LoanStatus Status { get; set; }
        public DateTime AgreedOn { get; set; }
        public DateTime Starts { get; set; }
        public DateTime Ends { get; set; }
        /// <summary>Oyuncu veren kulübün U21 kadrosundan gitti (dönüşte oraya yazılır; veren kulübün maaş payı U21 bütçesinden — kasayı oynatmaz).</summary>
        public bool FromYouth { get; set; }
        // ay sayaçları (ay başında sıfırlanır)
        public int Matches { get; set; }
        public int Apps { get; set; }
        public int Starts11 { get; set; }
        /// <summary>Sözün üst üste tutulmadığı ay sayısı.</summary>
        public int Missed { get; set; }
        /// <summary>Kiralık boyunca toplam: oynadığı ay / oynamadığı ay sayısı, alan kulüpte çıktığı maç.</summary>
        public int MonthsPlayed { get; set; }
        public int MonthsUnused { get; set; }
        public int TotalApps { get; set; }
        /// <summary>Bitiş nedeni (Ended iken; ekranda): "expired", "recalled", "terminated".</summary>
        public string EndReason { get; set; } = "";
        public bool Live => Status == LoanStatus.Arranged || Status == LoanStatus.Active;
    }
}
