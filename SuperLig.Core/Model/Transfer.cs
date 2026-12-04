using System;

namespace SuperLig.Core.Model
{
    /// <summary>Talks = pazarlık sürüyor · Agreed = sözleşme imzalandı (alımda önce menajerin onayı beklenir — TransferDeal.Confirmed —, onaylanınca ilk açık transfer gününde tamamlanır);
    /// satışta bonservis anlaşıldı (oyuncu alıcı kulüple sözleşme görüşür, sonra satan menajerin onayı beklenir — TransferDeal.SaleInTalks / SaleAwaitingConfirm) ·
    /// Completed = oyuncu geldi / gitti · Cancelled = menajer vazgeçti, onay adımında iptal etti (TransferDeal.CalledOff), satışta oyuncu alıcı kulüple sözleşmede anlaşamadı ya da başkası kaptı ·
    /// Failed = menajer masadan kalktı.</summary>
    public enum DealStatus { Talks, Agreed, Completed, Cancelled, Failed }

    /// <summary>
    /// Sezon içi transfer (insan kulübü → başka kulübün oyuncusu ya da serbest oyuncu; Sale = true: insan kulübünün oyuncusunun yapay zekâ kulübüne satışı). FM'deki gibi pencere kapalıyken de görüşülür.
    /// ALIM: sözleşme imzalanınca (Agreed) para ayrılmaz ve oyuncu gelmez — transfer menajerin onayını bekler: ConfirmOn günü yanıt zorunlu soru gelir (ACCEPT / DELAY / CANCEL; GameSession.ConfirmTransfer).
    /// ACCEPT: garanti bonservis + imza parası + menajer ücreti transfer bütçesinden ayrılır (Confirmed), oyuncu ilk açık transfer gününde (pencere açıksa o gün) kadroya katılır; para o gün kasadan çıkar
    /// ve satan kulübe geçer. DELAY: soru ertelenir (DelaysLeft). CANCEL: anlaşma düşer (Cancelled + CalledOff), oyuncu o sezon bu kulüple görüşmez.
    /// SATIŞ (Sale; yapay zekâ alıcının teklifi kabul edildi — BidId): oyuncu hemen gitmez. Önce alıcı kulüple sözleşme görüşür (SaleInTalks; ConfirmOn = görüşmenin biteceği gün, GameConfig.SaleTalksDays):
    /// o gün küçük olasılıkla anlaşamaz (SaleTalksFailPct) — satış düşer, oyuncu kalır; anlaşırsa (AgreedOn yazılır) satan menajere aynı yanıt zorunlu soru gelir (SaleAwaitingConfirm; ACCEPT / DELAY / CANCEL;
    /// GameSession.ConfirmSale). ACCEPT: Confirmed, CompletesOn yazılır — oyuncu ilk açık transfer gününde (pencere açıksa o gün) gider, bonservis o gün kasaya girer. DELAY: soru ertelenir (DelaysLeft; alımla aynı
    /// haklar ve süre). CANCEL: satış düşer (Cancelled + CalledOff), oyuncu kalır.
    /// OYUNCUNUN SEÇİMİ (GameSession.PlayerChoice; tasarım §9 "Oyuncunun seçimi"): imza oyuncuyu bağlamaz — soru gününe (karar günü) kadar başka insan kulüpleri de onunla anlaşabilir, yapay zekâ
    /// kulübü de talip olabilir (World.AiMoves). Karar günü oyuncu anlaştığı kulüplerden birini seçer (Chosen; rakip yoksa kendiliğinden); soru yalnız seçilen kulübün menajerine gelir, ötekilerin
    /// anlaşması, teklifi ve görüşmesi düşer.
    /// Pazarlık kuralları draft'takiyle aynı (Sim.Negotiator, Talks). Menajer masadan kalkarsa oyuncu o sezon bu kulüple bir daha görüşmez (Club.RefusedPlayerIds).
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
        /// <summary>Alımda sözleşmenin imzalandığı gün; satışta oyuncunun alıcı kulüple sözleşmede anlaştığı gün (görüşme sürerken boş — SaleInTalks).</summary>
        public DateTime? AgreedOn { get; set; }
        /// <summary>Oyuncunun katılacağı / gideceği gün (pencere açılışı; pencere açıksa onay günü). Menajer onaylayana kadar boştur (alımda ve satışta).</summary>
        public DateTime? CompletesOn { get; set; }
        // --- onay adımı: alımda GameSession.ConfirmTransfer, satışta GameSession.ConfirmSale ---
        /// <summary>Menajer transferi onayladı: CompletesOn yazıldı (alımda tutar transfer bütçesinden ayrıldı).</summary>
        public bool Confirmed { get; set; }
        /// <summary>Onay sorusunun geleceği gün (alımda imzada, satışta bonservis anlaşmasında — o gün oyuncunun sözleşme görüşmesi biter — ve her ertelemede yazılır; onay ya da iptalden sonra boş).</summary>
        public DateTime? ConfirmOn { get; set; }
        /// <summary>Kalan erteleme hakkı (GameConfig.TransferConfirmDelays aralığından; alımda imzada, satışta bonservis anlaşmasında).</summary>
        public int DelaysLeft { get; set; }
        /// <summary>Menajer transferi onay adımında iptal etti (Status = Cancelled).</summary>
        public bool CalledOff { get; set; }
        /// <summary>Alım: karar günü oyuncu bu kulübü seçti (rakip yoksa kendiliğinden) — onay sorusu bundan sonra gelir. İmzadan karar gününe kadar boştur: başka kulüpler de oyuncuyla anlaşabilir (kayıt v133).</summary>
        public bool Chosen { get; set; }
        /// <summary>Oyuncu bu kulübe bağlandı: satış anlaşması; alımda oyuncu bu kulübü seçti ya da menajer transferi onayladı. Bağlı oyuncuya başka kulüp teklif veremez, onunla görüşemez.</summary>
        public bool Bound => Status == DealStatus.Agreed && (Sale || Confirmed || Chosen);
        /// <summary>Alım: sözleşme imzalandı, menajerin onayı bekleniyor.</summary>
        public bool AwaitingConfirm => !Sale && Status == DealStatus.Agreed && !Confirmed;
        /// <summary>Satış: yapay zekâ kulübünün (BuyerClubId) insan kulübünün (SellerClubId, Seat) oyuncusunu alması — Agreed = bonservis anlaşıldı (SalePending: onaylanmadı; onaylanınca CompletesOn günü gider),
        /// Completed = gitti, Cancelled = düştü (oyuncu sözleşmede anlaşamadı ya da menajer iptal etti — CalledOff).</summary>
        public bool Sale { get; set; }
        /// <summary>Satış: bonservis anlaşıldı, satış henüz onaylanmadı (gidiş günü yazılmadı).</summary>
        public bool SalePending => Sale && Status == DealStatus.Agreed && !Confirmed && !CompletesOn.HasValue;
        /// <summary>Satış: oyuncu alıcı kulüple sözleşme görüşüyor (ConfirmOn günü biter).</summary>
        public bool SaleInTalks => SalePending && !AgreedOn.HasValue;
        /// <summary>Satış: oyuncu alıcı kulüple anlaştı, satan menajerin onayı bekleniyor.</summary>
        public bool SaleAwaitingConfirm => SalePending && AgreedOn.HasValue;
        /// <summary>Kulüple anlaşılan teklif (TransferBid.Id; 0 = yok — serbest oyuncu ya da satış): bonservis ve ek kalemler oradan; bu kayıt oyuncuyla sözleşme görüşmesidir.</summary>
        public int BidId { get; set; }
        /// <summary>SÖZLEŞME YENİLEME (kendi oyuncumla görüşme): satan ve alan kulüp aynıdır. Anlaşılınca hemen yürürlüğe girer — onay adımı ve katılım günü yoktur (GameSession.CompleteRenewal).</summary>
        public bool Renewal => !Sale && SellerClubId.HasValue && SellerClubId.Value == BuyerClubId;
        /// <summary>ÖN SÖZLEŞME (sözleşmesinin son aylarındaki, kulübünün uzatmayacağı oyuncuyla bedelsiz anlaşma — GameSession.PreContractOpen): kulübe teklif yoktur (BidId 0, bonservis 0);
        /// oyuncu sözleşmesi bitince, sıradaki sezonun ilk günü katılır.</summary>
        public bool PreContract => !Sale && BidId == 0 && SellerClubId.HasValue && SellerClubId.Value != BuyerClubId;
        /// <summary>Bonservissiz imza (serbest oyuncu ya da ön sözleşme): oyuncunun menajeri serbest oyuncu gibi pazarlık eder.</summary>
        public bool FreeSigning => !SellerClubId.HasValue || PreContract;
        /// <summary>Alım yapay zekâ kulübündendi ve oyuncu katıldı: satan kulübe gelen ikame oyuncu (GameSession.AiSquadsDaily — gidene en benzer profil; 0 = henüz aranmadı / gerekmez,
        /// SquadFiller.NoReplacement = arandı, bulunamadı; kayıt v115).</summary>
        public int ReplacementId { get; set; }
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

    /// <summary>YAPAY ZEKÂ KULÜPLERİ ARASINDAKİ TRANSFER (Sim.AiClubs; World.AiTransfers — Transfer News'in kaynağı): oyuncu, geldiği kulüp (0 = serbest oyuncu), gittiği kulüp,
    /// bonservis ve gün. Görüşme ve onay adımı yoktur: karar günü oyuncu geçer. Süren ve bir önceki sezonun kayıtları tutulur.</summary>
    public sealed class AiTransfer
    {
        public int Id { get; set; }
        public int PlayerId { get; set; }
        public int FromClubId { get; set; }
        public int ToClubId { get; set; }
        public long Fee { get; set; }
        public DateTime Date { get; set; }
    }

    /// <summary>BEKLEYEN YAPAY ZEKÂ ALIMI — YAPAY ZEKÂ TALİBİ (World.AiMoves): kulüpler anlaştı ama oyuncuyla bir insan menajerin teklifi ya da görüşmesi sürüyor — menajere haber gider; oyuncu
    /// DueOn günü (karar günü) anlaştığı kulüpler arasında seçer (GameSession.PlayerChoice): bu kulübü seçerse transfer o gün gerçekleşir, insan kulübünü seçerse ya da oyuncu kulüp değiştirirse düşer.
    /// SellerClubId 0 = serbest oyuncu. Bonservis alıcının sanal bütçesinde ayrılmış sayılır.</summary>
    public sealed class AiMove
    {
        public int PlayerId { get; set; }
        public int BuyerClubId { get; set; }
        public int SellerClubId { get; set; }
        public long Fee { get; set; }
        public DateTime Since { get; set; }
        public DateTime DueOn { get; set; }
    }
}
