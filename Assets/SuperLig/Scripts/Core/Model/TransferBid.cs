using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>Teklifin ek kalemleri (FM: Additional Fees / Additional Clauses). Kayıtta ve ağda sayı olarak; yeni tür sona eklenir.</summary>
    public enum BidItemKind
    {
        // ek ödemeler
        Instalments = 1,        // Amount, Months: aylık eşit taksit, ilki katılımdan bir ay sonra
        AfterApps = 2,          // Amount, N: alan kulüpte N lig maçına çıkınca bir kez
        PerApp = 3,             // Amount (maç başına), N (üst sınır maç)
        AfterGoals = 4,         // Amount, N: N lig golünden sonra bir kez
        CompetitionBonus = 5,   // Amount, Achievement: sezon sonu gününde
        // maddeler
        NextSalePct = 6,        // Pct: sonraki satışın bonservisinden pay
        NextProfitPct = 7,      // Pct: sonraki satışın kârından (bonservis − bu transferin garanti bonservisi) pay
        BuyBack = 8,            // Amount: satan kulüp bu bedelle geri alabilir
        WageContribution = 9,   // Pct, Months: satan kulüp maaşın yüzdesini öder
        // takas (karar; GameSession.Exchange.cs)
        ExchangePlayer = 10,    // N = oyuncu kimliği: ALICI kulübün bu oyuncusu anlaşmanın parçası olarak satan kulübe geçer (teklif başına en çok GameConfig.TransferExchangeMax)
        ExchangeFor = 11,       // N = ana teklifin kimliği: bu teklif bir takasın bacağıdır — takas oyuncusunun satan kulübe geçişi, bonservisi 0 (oyun kurar; komutla gönderilemez)
    }

    /// <summary>Bonus After Competition Achievement kaleminin başarısı (alan kulübün sezon sonu durumu).</summary>
    public enum BidAchievement { LeagueTitle = 1, TopFour = 2, FaCup = 3, EuropeanCup = 4 }

    public sealed class BidItem
    {
        public BidItemKind Kind { get; set; }
        public long Amount { get; set; }
        public int N { get; set; }
        public int Pct { get; set; }
        public int Months { get; set; }
        public int Achievement { get; set; }
        public BidItem Clone() => (BidItem)MemberwiseClone();
        public bool IsFee => Kind <= BidItemKind.CompetitionBonus;
    }

    /// <summary>Bir teklifin şartları: bonservis + ek kalemler. Fee peşin kısımdır (katılım günü ödenir).</summary>
    public sealed class BidTerms
    {
        public long Fee { get; set; }
        public List<BidItem> Items { get; } = new List<BidItem>();
        public BidTerms Clone() { var t = new BidTerms { Fee = Fee }; foreach (var i in Items) t.Items.Add(i.Clone()); return t; }
        public BidItem Find(BidItemKind k) => Items.FirstOrDefault(i => i.Kind == k);
        /// <summary>Takas oyuncuları (ExchangePlayer kalemlerinin oyuncu kimlikleri, sırayla).</summary>
        public IEnumerable<int> ExchangeIds => Items.Where(i => i.Kind == BidItemKind.ExchangePlayer).Select(i => i.N);
        public bool HasExchange => Items.Any(i => i.Kind == BidItemKind.ExchangePlayer);
        /// <summary>Garanti bonservis: peşin + taksitlerin toplamı (transfer bütçesinden ayrılan tutar).</summary>
        public long Guaranteed => Fee + Items.Where(i => i.Kind == BidItemKind.Instalments).Sum(i => i.Amount);
        /// <summary>Koşullu ödemelerin en çok tutarı (hepsi gerçekleşirse).</summary>
        public long ConditionalMax => Items.Sum(i => i.Kind == BidItemKind.AfterApps || i.Kind == BidItemKind.AfterGoals || i.Kind == BidItemKind.CompetitionBonus ? i.Amount : i.Kind == BidItemKind.PerApp ? i.Amount * Math.Max(0, i.N) : 0);
    }

    /// <summary>Teklif geçmişinin bir adımı (TransferBid.Steps): bir kulübün masaya koyduğu şartlar — alıcının teklifi ya da satıcının karşı teklifi. ClubId öneren kulüp; Final: o kulübün son sözü
    /// (karşı teklifte satıcının son teklifi, yapay zekâ alıcıda son yükseltme). Teklif sayfasındaki ileri / geri okları bu adımları gezer (aynı oyuncu + alıcı + satıcının bütün teklifleri, sırayla).</summary>
    public sealed class BidStep
    {
        public DateTime Date { get; set; }
        public int ClubId { get; set; }
        public bool Final { get; set; }
        public BidTerms Terms { get; set; }
    }

    /// <summary>Sent = satan kulübün yanıtı bekleniyor · Countered = karşı teklif geldi, alıcının yanıtı bekleniyor · Accepted = kulüple anlaşıldı (oyuncuyla görüşme) ·
    /// Rejected = reddedildi · Withdrawn = alıcı çekildi · Lapsed = oyuncu başka kulüple anlaştı ya da görüşme düştü · Completed = oyuncu katıldı ·
    /// Blocked = satan kulüp kabul etti ama alıcının kurulu transferi engelledi (teklif oyuncunun değerinin ya da kulübün parasının çok üstünde) ·
    /// Refused = satan kulüp kabul etti ama oyuncu alıcı kulübe gelmek istemedi (Sim.ClubAppeal) ya da yapay zekâ alıcıyla sözleşme görüşmesinde anlaşamadı (satış kaydı — TransferDeal.Sale — vardır).</summary>
    public enum BidStatus { Sent = 0, Countered = 1, Accepted = 2, Rejected = 3, Withdrawn = 4, Lapsed = 5, Completed = 6, Blocked = 7, Refused = 8 }

    /// <summary>
    /// Kulübe transfer teklifi (FM düzeni): alıcı şartlarını gönderir (Offer), satan kulüp kabul eder, reddeder ya da karşı teklif verir (Counter); alıcı karşı teklifi kabul eder,
    /// düzenleyip yeniden gönderir ya da çekilir. Yapay zekâ satıcı ReplyOn günü yanıtlar (Sim.TransferAi); insan satıcıya gelen kutusunda yanıt zorunlu soru düşer.
    /// Kulüple anlaşılınca (Accepted) oyuncuyla sözleşme görüşmesi açılır (TransferDeal.BidId); oyuncu ilk açık transfer gününde katılır.
    /// YAPAY ZEKÂ ALICI (BuyerSeat −1, SellerSeat = insan satıcının koltuğu; Sim.SaleAi, GameSession.Sales.cs): kulüp teklifini getirir (Sent — satıcıya yanıt zorunlu soru), satıcı kabul eder,
    /// reddeder ya da karşı teklif verir (Countered; kulüp ReplyOn günü yanıtlar: kabul, yükseltilmiş yeni teklif ya da çekilme). Anlaşınca yönetim denetimi yoktur:
    /// satış anlaşması (TransferDeal.Sale, BidId) kurulur ve oyuncu alıcı kulüple sözleşme görüşmesine gider — anlaşamazsa teklif Refused olur (oyuncu kalır); anlaşırsa satan menajer satışı onaylar
    /// (ACCEPT / DELAY / CANCEL — iptalde teklif Rejected olur), oyuncu onaydan sonraki ilk açık transfer gününde gider (Completed).
    /// </summary>
    public sealed class TransferBid
    {
        public int Id { get; set; }
        public int PlayerId { get; set; }
        public int BuyerClubId { get; set; }
        public int SellerClubId { get; set; }
        /// <summary>Alıcının koltuğu (insan kulübü); satıcı insansa koltuğu, değilse −1.</summary>
        public int BuyerSeat { get; set; } = -1;
        public int SellerSeat { get; set; } = -1;
        public BidStatus Status { get; set; }
        /// <summary>Alıcının gönderdiği teklif sayısı (1 = ilk teklif).</summary>
        public int Round { get; set; }
        /// <summary>Alıcının son teklifi.</summary>
        public BidTerms Offer { get; set; } = new BidTerms();
        /// <summary>Satan kulübün son karşı teklifi (yoksa null).</summary>
        public BidTerms Counter { get; set; }
        /// <summary>Bir önceki şartlar (Previous Offer sekmesi): masadaki son şartlardan bir önceki.</summary>
        public BidTerms Previous { get; set; }
        /// <summary>Anlaşılan şartlar (Accepted'dan sonra).</summary>
        public BidTerms Agreed { get; set; }
        public DateTime Opened { get; set; }
        /// <summary>Yapay zekâ satıcının yanıt günü (Sent iken); yapay zekâ alıcının karşı teklife yanıt günü (Countered iken); reddedilen yapay zekâ alıcının yükseltilmiş teklifle
        /// geri döneceği gün (Rejected iken — Returning; dönmeyecekse null).</summary>
        public DateTime? ReplyOn { get; set; }
        public DateTime? ClosedOn { get; set; }
        /// <summary>Kulüple anlaşıldı, oyuncuyla sözleşme görüşmesi bu gün açılır (Accepted iken; açılınca null): menajerin gelen kutusuna yanıt zorunlu mesaj düşer (GameSession.AskContract).</summary>
        public DateTime? TalksOn { get; set; }
        /// <summary>Kura sırası (Sim.TransferAi.Seed): kulüp görüşmeye girmeden reddettiyse ("not for sale"), alıcının yeni teklifi son kuranın çekildiği teklifi (DrawBase) en az
        /// TransferAi.RedrawRaise kadar aşınca bir artar — yeni kuralar; aşmayan yeni teklif öncekinin sırasını taşır (aynı kuralar, aynı yanıt). Kulüp bir kez görüşmeye girdiyse (Talked)
        /// sıra artmaz: istediği fiyat sabit kalır.</summary>
        public int Draw { get; set; }
        /// <summary>Kulüp bu alıcıyla bu oyuncu için görüşmeye girdi (ilk tekliften reddetmedi: fiyat söyledi, teklifi düşük buldu ya da kabul etti). Sonraki tekliflere devredilir:
        /// "satılık mı" kurası bir daha çekilmez, kura sırası değişmez.</summary>
        public bool Talked { get; set; }
        /// <summary>Bu kura sırasının çekildiği teklifin ölçüsü (TransferAi.Worth; sıra artınca yenilenir, önceki tekliflerden devralınır): yeni kura için aşılması gereken taban.</summary>
        public long DrawBase { get; set; }
        // --- yapay zekâ satıcının pazarlık durumu (Sim.TransferAi; ilk yanıtta kurulur) ---
        /// <summary>Oyuncunun kulüpteki yeri (TransferAi.Standing; −1 = henüz kurulmadı).</summary>
        public int Standing { get; set; } = -1;
        /// <summary>İstenen değer: açılış ve bugünkü (tur tur iner); taban = açılışın yüzdesi.</summary>
        public long OpenAsk { get; set; }
        public long Ask { get; set; }
        public long AskFloor { get; set; }
        public int MaxRounds { get; set; }
        /// <summary>Kulüp son teklifini bildirdi: bundan sonra şartı karşılamayan teklif reddedilir. Yapay zekâ alıcıda: teklifi sonuncudur — satıcı kabul eder ya da reddeder (karşı teklif veremez).</summary>
        public bool Final { get; set; }
        // --- yapay zekâ alıcının pazarlık durumu (Sim.SaleAi; teklif açılırken kurulur). MaxRounds onda yükseltme hakkıdır. ---
        /// <summary>Gizli tavan (€): karşı teklifin maliyeti (TransferAi.CostOf) bunu aşmıyorsa kulüp kabul eder.</summary>
        public long Ceiling { get; set; }
        /// <summary>Rakip kulübün teklifi yüzünden tavan bir kez yükseltildi (GameConfig.SaleRivalBonus).</summary>
        public bool Bumped { get; set; }
        /// <summary>Son yanıtın metni (teklif sayfasının üstünde).</summary>
        public string Response { get; set; } = "";
        public bool Open => Status == BidStatus.Sent || Status == BidStatus.Countered;
        /// <summary>Alıcı yapay zekâ kulübü, satıcı insan (oyuncu satışı).</summary>
        public bool AiBuyer => BuyerSeat < 0 && SellerSeat >= 0;
        /// <summary>Reddedilen yapay zekâ alıcı geri dönecek: ReplyOn günü biraz yükseltilmiş teklifle yeniden gelir (GameSession.AiBuyerReturn). O güne kadar oyuncuyla ilgilenmeyi sürdürür (Wnt).</summary>
        public bool Returning => AiBuyer && Status == BidStatus.Rejected && ReplyOn.HasValue;
        /// <summary>Masadaki son şartlar: karşı teklif varsa o, yoksa alıcının teklifi.</summary>
        public BidTerms Table => Status == BidStatus.Countered && Counter != null ? Counter : Offer;
        /// <summary>Şart geçmişi: masaya konan her teklif ve karşı teklif, sırasıyla (BidStep; kayıtta v106'dan).</summary>
        public List<BidStep> Steps { get; } = new List<BidStep>();
        /// <summary>Geçmişe adım ekler (şartların kopyası).</summary>
        public void AddStep(DateTime date, int clubId, BidTerms terms, bool final = false) { if (terms != null) Steps.Add(new BidStep { Date = date, ClubId = clubId, Final = final, Terms = terms.Clone() }); }
    }

    /// <summary>
    /// Yapay zekâ kulübünün insan kulübünün oyuncusuna İLGİSİ — tekliften önceki dönem (tasarım §9 "Oyuncu satışı"; GameSession.Sales.cs): kulüp Since günü ilgilenmeye başlar
    /// (kadro listesinde Wnt rozeti; World.WantedBy), BidOn günü teklifini getirir — koşullar o gün yeniden bakılır, tutmuyorsa ilgi söner. Loan: kiralık ilgisi (değilse satın alma).
    /// </summary>
    public sealed class SaleInterest
    {
        public int PlayerId { get; set; }
        public int BuyerClubId { get; set; }
        public int SellerClubId { get; set; }
        public DateTime Since { get; set; }
        public DateTime BidOn { get; set; }
        public bool Loan { get; set; }
    }

    /// <summary>
    /// Tamamlanan transferin süren yükümlülüğü (teklif kalemi → yükümlülük): Payer öder, Payee alır. Tetikler: taksit ve maaş katkısı aylık (NextDue), maç sayısı / gol lig maçından sonra,
    /// yarışma başarısı sezon sonu gününde, sonraki satış payı oyuncu Payer'dan satılınca, geri alma bedeli Payee teklif edince. Oyuncu Payer'dan ayrılınca maç / gol / başarı kalemleri kapanır.
    /// </summary>
    public sealed class TransferObligation
    {
        public int Id { get; set; }
        public BidItemKind Kind { get; set; }
        public int PlayerId { get; set; }
        public int PayerClubId { get; set; }
        public int PayeeClubId { get; set; }
        public long Amount { get; set; }
        public int N { get; set; }
        public int Pct { get; set; }
        /// <summary>Kalan ay (taksit, maaş katkısı).</summary>
        public int MonthsLeft { get; set; }
        public int Achievement { get; set; }
        /// <summary>Sayaç: sayılan lig maçı / gol (AfterApps, PerApp, AfterGoals).</summary>
        public int Count { get; set; }
        /// <summary>Bu transferin garanti bonservisi (NextProfitPct'nin kâr tabanı).</summary>
        public long BaseFee { get; set; }
        public DateTime Start { get; set; }
        public DateTime? NextDue { get; set; }
        public bool Done { get; set; }
    }
}
