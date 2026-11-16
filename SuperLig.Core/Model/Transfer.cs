using System;

namespace SuperLig.Core.Model
{
    /// <summary>Talks = pazarlık sürüyor · Agreed = sözleşme imzalandı (alımda önce menajerin onayı beklenir — TransferDeal.Confirmed —, onaylanınca ilk açık transfer gününde tamamlanır) ·
    /// Completed = oyuncu geldi · Cancelled = menajer vazgeçti, onay adımında iptal etti (TransferDeal.CalledOff) ya da başkası kaptı · Failed = menajer masadan kalktı.</summary>
    public enum DealStatus { Talks, Agreed, Completed, Cancelled, Failed }

    /// <summary>
    /// Sezon içi transfer (insan kulübü → başka kulübün oyuncusu ya da serbest oyuncu; Sale = true: insan kulübünün oyuncusunun yapay zekâ kulübüne satışı). FM'deki gibi pencere kapalıyken de görüşülür.
    /// ALIM: sözleşme imzalanınca (Agreed) para ayrılmaz ve oyuncu gelmez — transfer menajerin onayını bekler: ConfirmOn günü yanıt zorunlu soru gelir (ACCEPT / DELAY / CANCEL; GameSession.ConfirmTransfer).
    /// ACCEPT: garanti bonservis + imza parası + menajer ücreti transfer bütçesinden ayrılır (Confirmed), oyuncu ilk açık transfer gününde (pencere açıksa o gün) kadroya katılır; para o gün kasadan çıkar
    /// ve satan kulübe geçer. DELAY: soru ertelenir (DelaysLeft). CANCEL: anlaşma düşer (Cancelled + CalledOff), oyuncu o sezon bu kulüple görüşmez.
    /// Pazarlık kuralları draft'takiyle aynı (Sim.Negotiator, Talks). Aynı oyuncu için başka bir insan kulübü önce anlaşırsa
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
        /// <summary>Oyuncunun katılacağı gün (pencere açılışı; pencere açıksa onay günü — satışta anlaşma günü). Alımda menajer onaylayana kadar boştur.</summary>
        public DateTime? CompletesOn { get; set; }
        // --- alımın onay adımı (GameSession.ConfirmTransfer) ---
        /// <summary>Menajer transferi onayladı: tutar transfer bütçesinden ayrıldı, CompletesOn yazıldı.</summary>
        public bool Confirmed { get; set; }
        /// <summary>Onay sorusunun geleceği gün (imzada ve her ertelemede yazılır; onay ya da iptalden sonra boş).</summary>
        public DateTime? ConfirmOn { get; set; }
        /// <summary>Kalan erteleme hakkı (imzada GameConfig.TransferConfirmDelays aralığından).</summary>
        public int DelaysLeft { get; set; }
        /// <summary>Menajer transferi onay adımında iptal etti (Status = Cancelled).</summary>
        public bool CalledOff { get; set; }
        /// <summary>Sözleşme imzalandı, menajerin onayı bekleniyor.</summary>
        public bool AwaitingConfirm => !Sale && Status == DealStatus.Agreed && !Confirmed;
        /// <summary>Satış: yapay zekâ kulübünün (BuyerClubId) insan kulübünün (SellerClubId, Seat) oyuncusuna teklifi — Talks = gelen kutusunda yanıt bekliyor, Agreed = kabul edildi (pencere açılınca gider), Completed = gitti, Cancelled = reddedildi.</summary>
        public bool Sale { get; set; }
        /// <summary>Kulüple anlaşılan teklif (TransferBid.Id; 0 = yok — serbest oyuncu ya da satış): bonservis ve ek kalemler oradan; bu kayıt oyuncuyla sözleşme görüşmesidir.</summary>
        public int BidId { get; set; }
        /// <summary>Sözleşme görüşmesi (Sim.ContractAi; tasarım §9 "Sözleşme ekranı"): Offer menajerin son teklifi, Counter oyuncunun menajerinin masadaki şartları (açılışta istedikleri,
        /// sonra karşı teklifi; görüşme bitince null), Agreed imzalanan sözleşme. Maaş ve süre anlaşmada Wage / Years'a da yazılır.</summary>
        public ContractOffer Offer { get; set; }
        public ContractOffer Counter { get; set; }
        public ContractOffer Agreed { get; set; }
        /// <summary>Oyuncunun menajerinin kendi ücretinin masadaki isteği (0 = yazılmadı: açılış isteği — Sim.ContractAi.AgentFeeNow) ve bu görüşmede isteğini kaç kez indirdiği
        /// (ücreti isteğinin altında bulduğu her karşı teklifte bir; en çok GameConfig.ContractAgentFeeDrops).</summary>
        public long AgentAsk { get; set; }
        public int AgentDrops { get; set; }
        /// <summary>Oyuncunun sözleşme süresi isteği (yıl; 0 = yazılmadı: açılış isteği — Sim.ContractAi.YearsAskNow): bundan kısa teklifi imzalamaz. YearsPush: teklifin art arda kaç tur isteğin altında kaldığı
        /// (ContractYearsHold tura varınca menajer bir yıl iner ve sayaç sıfırlanır); YearsDrops: bu görüşmede süre isteğini kaç kez indirdiği (en çok ContractYearsDrops).</summary>
        public int YearsAsk { get; set; }
        public int YearsPush { get; set; }
        public int YearsDrops { get; set; }
        public bool Active => Status == DealStatus.Talks || Status == DealStatus.Agreed;
    }
}
