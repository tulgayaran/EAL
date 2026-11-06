using System;

namespace SuperLig.Core.Model
{
    /// <summary>Talks = pazarlık sürüyor · Agreed = anlaşıldı, pencere açılınca tamamlanır · Completed = oyuncu geldi · Cancelled = menajer vazgeçti ya da başkası kaptı · Failed = menajer masadan kalktı.</summary>
    public enum DealStatus { Talks, Agreed, Completed, Cancelled, Failed }

    /// <summary>
    /// Sezon içi transfer teklifi (insan kulübü → yapay zekâ kulübünün oyuncusu ya da serbest oyuncu; Sale = true: yapay zekâ kulübü → insan kulübünün listedeki oyuncusu). FM'deki gibi pencere kapalıyken de görüşülür:
    /// anlaşılınca bonservis transfer bütçesinden hemen ayrılır (kasa; maaş aylık ödenir), oyuncu bir sonraki pencere açılışında (pencere açıksa hemen) kadroya katılır;
    /// bonservis o gün bakiyeden çıkar ve satan kulübe geçer. Pazarlık kuralları draft'takiyle aynı (Sim.Negotiator, Talks). Aynı oyuncu için başka bir insan kulübü önce anlaşırsa
    /// öteki görüşmeler iptal olur; menajer masadan kalkarsa oyuncu o sezon bu kulüple bir daha görüşmez (Club.RefusedPlayerIds).
    /// </summary>
    public sealed class TransferDeal
    {
        public int Id { get; set; }
        public int PlayerId { get; set; }
        public int Seat { get; set; }
        public int BuyerClubId { get; set; }
        public int? SellerClubId { get; set; }
        public Negotiation Talks { get; set; }
        public long Fee { get; set; }
        public long Wage { get; set; }
        public int Years { get; set; } = 3;
        public DealStatus Status { get; set; } = DealStatus.Talks;
        public DateTime Opened { get; set; }
        public DateTime? AgreedOn { get; set; }
        /// <summary>Oyuncunun katılacağı gün (pencere açılışı; anlaşma anında pencere açıksa o gün).</summary>
        public DateTime? CompletesOn { get; set; }
        /// <summary>Satış: yapay zekâ kulübünün (BuyerClubId) insan kulübünün (SellerClubId, Seat) oyuncusuna teklifi — Talks = gelen kutusunda yanıt bekliyor, Agreed = kabul edildi (pencere açılınca gider), Completed = gitti, Cancelled = reddedildi.</summary>
        public bool Sale { get; set; }
        public bool Active => Status == DealStatus.Talks || Status == DealStatus.Agreed;
    }
}
