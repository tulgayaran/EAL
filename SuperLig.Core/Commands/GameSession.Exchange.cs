using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// TAKAS (karar; tasarım §9 "Takas"). Transfer teklifine ALICI kulübün oyuncusu eklenir (Model.BidItemKind.ExchangePlayer, N = oyuncu; teklif başına en çok GameConfig.TransferExchangeMax):
    /// anlaşma olursa o oyuncu satan kulübe geçer. Üç yönde çalışır — insan alıcı → yapay zekâ satıcı, insan alıcı → insan satıcı, yapay zekâ alıcı → insan satıcı (kulüp kendi oyuncusunu önerir:
    /// SaleAi.ExchangeOffer; insan satıcı karşı teklifinde alıcının oyuncusunu isteyebilir).
    ///   BACAKLAR: kulüpler anlaşınca (BidAgreed / SaleAgreed) her takas oyuncusu için ayrı bir teklif kaydı kurulur (ExchangeCreate): oyuncu, alan = ana teklifin satıcısı, veren = ana teklifin
    ///     alıcısı, bonservis 0, kalem ExchangeFor (N = ana teklif). Bacak olağan akışla yürür — takas oyuncusu YENİ KULÜBÜYLE SÖZLEŞME GÖRÜŞÜR: alan kulüp insansa menajeri oyuncunun menajeriyle
    ///     pazarlık eder (OpenContractTalks → sözleşme → oyuncunun kararı → ConfirmTransfer), yapay zekâysa satışlardaki gibi görüşme kurayla sonuçlanır (SaleConfirmsDaily: SaleTalksDays, SaleTalksFailPct).
    ///   BAĞ: bacaklar birlikte yaşar. Biri düşerse — oyuncu gitmek istemedi, sözleşmede anlaşılamadı, menajer masadan kalktı ya da onayda iptal etti, oyuncu başka kulübü seçti — hepsi düşer
    ///     (ExchangeCollapse: teklifler Lapsed, anlaşmalar Cancelled, onayda ayrılan bütçe geri döner, iki tarafa mesaj). Hiçbir bacak tek başına tamamlanmaz (ExchangeHold); hepsi hazır olunca
    ///     (alımda menajerin onayı, yapay zekâya gidişte sözleşme anlaşması) aynı gün tamamlanır — pencere açıksa o gün, değilse açılışta (ExchangeSweep).
    ///   ONAY: takasta satış bacağı için ayrı soru sorulmaz ("Confirm the sale" yok): menajerin kararı kendi alım bacağının onayıdır.
    /// Denetim (ExchangeSweep) her komuttan sonra ve gün ilerleyince çalışır. Kayıt biçimi değişmez: takas, teklif kalemlerinin iki yeni türüdür.
    /// </summary>
    public sealed partial class GameSession
    {
        private static bool BidDead(BidStatus s) => s == BidStatus.Rejected || s == BidStatus.Withdrawn || s == BidStatus.Lapsed || s == BidStatus.Blocked || s == BidStatus.Refused;

        /// <summary>Bacağın ana teklifi (kimliği); bacak değilse 0.</summary>
        public static int ExchangeParentId(TransferBid b) { var it = b?.Agreed?.Find(BidItemKind.ExchangeFor) ?? b?.Offer?.Find(BidItemKind.ExchangeFor); return it?.N ?? 0; }

        /// <summary>Teklifin ait olduğu takasın ana teklifi: bacaksa ana teklifi, anlaşılmış şartlarında takas oyuncusu varsa kendisi; takas değilse null.</summary>
        public TransferBid ExchangeMain(TransferBid b)
        {
            if (b == null) return null;
            int pid = ExchangeParentId(b); if (pid != 0) return GetBid(pid);
            return b.Agreed != null && b.Agreed.HasExchange ? b : null;
        }

        /// <summary>Takasın bütün teklif kayıtları: ana teklif + bacaklar.</summary>
        public List<TransferBid> ExchangeLegs(TransferBid main)
        {
            var l = new List<TransferBid> { main };
            l.AddRange(World.Bids.Where(c => c.Id != main.Id && ExchangeParentId(c) == main.Id));
            return l;
        }

        /// <summary>Anlaşma bir takasın parçası mı (ana teklifin ya da bir bacağın anlaşması).</summary>
        public bool ExchangeLeg(TransferDeal deal) => deal != null && deal.BidId != 0 && ExchangeMain(GetBid(deal.BidId)) != null;

        private TransferDeal LegDeal(TransferBid leg) => World.Deals.LastOrDefault(d => d.BidId == leg.Id && d.PlayerId == leg.PlayerId);

        private enum LegState { Pending, Ready, Done, Dead }

        /// <summary>Bacağın durumu: Done = oyuncu geçti; Dead = teklif ya da anlaşması düştü; Ready = sözleşme tamam ve alımda menajer onayladı (yapay zekâya gidişte oyuncu anlaştı); Pending = sürüyor.</summary>
        private LegState StateOf(TransferBid leg)
        {
            if (leg.Status == BidStatus.Completed) return LegState.Done;
            if (BidDead(leg.Status)) return LegState.Dead;
            var d = LegDeal(leg);
            if (d == null) return LegState.Pending;   // sözleşme görüşmesi henüz açılmadı (TalksOn)
            if (d.Status == DealStatus.Completed) return LegState.Done;
            if (d.Status == DealStatus.Cancelled || d.Status == DealStatus.Failed) return LegState.Dead;
            if (d.Status == DealStatus.Agreed && (d.Sale ? d.AgreedOn.HasValue : d.Confirmed)) return LegState.Ready;
            return LegState.Pending;
        }

        /// <summary>Anlaşma bir takasın parçası ve takasın bütün bacakları hazır değil: tek başına tamamlanmaz (CompleteDueDeals, ConfirmTransfer).</summary>
        private bool ExchangeHold(TransferDeal deal)
        {
            var main = deal != null && deal.BidId != 0 ? ExchangeMain(GetBid(deal.BidId)) : null; if (main == null) return false;
            foreach (var leg in ExchangeLegs(main)) { var st = StateOf(leg); if (st != LegState.Ready && st != LegState.Done) return true; }
            return false;
        }

        /// <summary>Oyuncu süren bir takasın parçası mı (açık bir teklifin masadaki şartlarında ya da anlaşılmış, tamamlanmamış bir takasta): aynı oyuncu iki takasa giremez.</summary>
        private bool ExchangeBusy(int playerId, int exceptBidId)
        {
            foreach (var b in World.Bids)
            {
                if (b.Id == exceptBidId) continue;
                if (b.Open && ((b.Offer != null && b.Offer.ExchangeIds.Contains(playerId)) || (b.Counter != null && b.Counter.ExchangeIds.Contains(playerId)))) return true;
                if (b.Status == BidStatus.Accepted && b.Agreed != null && b.Agreed.ExchangeIds.Contains(playerId)) return true;
            }
            return false;
        }

        /// <summary>Şartlardaki takas oyuncularının uygunluğu (teklif ve karşı teklif komutlarında): from = oyuncuları veren kulüp (ana teklifin alıcısı), to = alan kulüp (satıcısı). Hata metni ya da null.</summary>
        private string ExchangeCheck(Club from, Club to, BidTerms t, Player target, int exceptBidId)
        {
            if (t == null || !t.HasExchange) return null;
            if (from == null || to == null) return "invalid exchange";
            if (GameConfig.Current.TransferExchangeMax <= 0) return "Player exchanges are not available.";
            foreach (int id in t.ExchangeIds)
            {
                var x = World.GetPlayer(id);
                if (x == null || x.ClubId != from.Id) return $"{(x == null ? "That player" : x.Name)} is not a {from.Name} player.";
                if (target != null && x.Id == target.Id) return "invalid exchange";
                if (x.Retired || x.Retiring) return $"{x.Name} is retiring — he cannot be part of an exchange.";
                if (World.LoanLive(x.Id) != null) return $"{x.Name} is involved in a loan — he cannot be part of an exchange.";
                if (World.Deals.Any(d => d.PlayerId == x.Id && d.Status == DealStatus.Agreed && !d.Renewal)) return $"{x.Name} has already agreed a move.";
                if (ExchangeBusy(x.Id, exceptBidId)) return $"{x.Name} is already part of another exchange deal.";
            }
            return null;
        }

        /// <summary>Kulüpler anlaşırken takasın önündeki engel: takas oyuncusu artık veren kulüpte değil ya da alan kulübe gitmek istemiyor (ClubAppeal.Willing). Sebep metni ya da null.</summary>
        private string ExchangeBlocker(TransferBid main, BidTerms terms)
        {
            if (terms == null || !terms.HasExchange) return null;
            var from = World.GetClub(main.BuyerClubId); var to = World.GetClub(main.SellerClubId);
            foreach (int id in terms.ExchangeIds)
            {
                var x = World.GetPlayer(id);
                if (x == null || from == null || to == null || x.ClubId != from.Id || World.LoanLive(x.Id) != null || x.Retired) return $"{x?.Name ?? "The exchange player"} is no longer available for the exchange.";
                if (!ClubAppeal.Willing(World, x, to))
                {
                    GameLog.Event(World.Calendar.Today, $"takas — oyuncu gitmek istemedi ({from.Name} → {to.Name}, {x.Name}): {ClubAppeal.Describe(World, x, to)}");
                    return $"{x.Name} does not want to join {to.Name}.";
                }
            }
            return null;
        }

        /// <summary>Kulüpler anlaştı (ana teklif Accepted, Agreed yazıldı): her takas oyuncusu için bacak kurulur. Alan kulüp insansa oyuncunun menajeri ana teklifle aynı gün gelir (TalksOn;
        /// yoksa TransferContractDelayDays sonra — ProcessBids → OpenContractTalks); yapay zekâysa oyuncu o kulüple sözleşme görüşmesine başlar (satış kaydı, SaleInTalks — SaleConfirmsDaily).</summary>
        private void ExchangeCreate(TransferBid main)
        {
            if (main?.Agreed == null || !main.Agreed.HasExchange) return;
            var today = World.Calendar.Today; var p = World.GetPlayer(main.PlayerId);
            var from = World.GetClub(main.BuyerClubId); var to = World.GetClub(main.SellerClubId); if (from == null || to == null) return;
            foreach (int id in main.Agreed.ExchangeIds.ToList())
            {
                var x = World.GetPlayer(id); if (x == null) continue;
                var terms = new BidTerms { Fee = 0 }; terms.Items.Add(new BidItem { Kind = BidItemKind.ExchangeFor, N = main.Id });
                var leg = new TransferBid { Id = World.Bids.Count + 1, PlayerId = x.Id, BuyerClubId = to.Id, SellerClubId = from.Id, BuyerSeat = to.IsHuman ? to.Seat : -1, SellerSeat = from.IsHuman ? from.Seat : -1,
                                            Opened = today, Round = 1, Status = BidStatus.Accepted, Offer = terms, Agreed = terms.Clone(), ClosedOn = today,
                                            Response = $"{x.Name} moves to {to.Name} as part of the exchange for {p?.Name}." };
                leg.AddStep(today, from.Id, terms);
                World.Bids.Add(leg);
                if (to.IsHuman)
                {
                    int delay = Math.Max(1, MoraleModel.Pick(GameConfig.Current.TransferContractDelayDays, MoraleModel.Salt(World.Settings.Seed, 0xC0DE, leg.Id)));
                    leg.TalksOn = main.TalksOn ?? today.AddDays(delay);
                    GameLog.Event(today, $"takas — bacak ({to.Name} ← {from.Name}, {x.Name}; ana teklif {p?.Name}): sözleşme görüşmesi {leg.TalksOn:dd.MM.yyyy}");
                    if (DeadlineRush) OpenContractTalks(leg);   // pencerenin son günü: oyuncunun menajeri hemen gelir
                }
                else
                {
                    var deal = new TransferDeal { Id = World.Deals.Count + 1, Sale = true, PlayerId = x.Id, Seat = from.Seat, BuyerClubId = to.Id, SellerClubId = from.Id, Fee = 0, Wage = x.Wage, Opened = today,
                                                  Status = DealStatus.Agreed, BidId = leg.Id };   // AgreedOn / CompletesOn boş: oyuncu alan kulüple sözleşme görüşüyor
                    deal.ConfirmOn = today.AddDays(Math.Max(1, MoraleModel.Pick(GameConfig.Current.SaleTalksDays, MoraleModel.Salt(ConfirmSeed(deal), 12))));
                    if (DeadlineRush) deal.ConfirmOn = today;
                    World.Deals.Add(deal);
                    GameLog.Event(today, $"takas — bacak ({from.Name} → {to.Name}, {x.Name}; ana teklif {p?.Name}): oyuncu sözleşme görüşmesinde, sonuç {deal.ConfirmOn:dd.MM.yyyy}");
                }
            }
        }

        /// <summary>Takas düşer: yaşayan bütün bacaklar kapanır — teklifler Lapsed, süren görüşmeler ve anlaşmalar Cancelled (alımın onayında ayrılan bütçe geri döner), sorular kapanır;
        /// takasa giren insan menajerlere tek mesaj. Tamamlanmış bacağa dokunulmaz.</summary>
        private void ExchangeCollapse(TransferBid main, string reason)
        {
            var today = World.Calendar.Today; var seats = new HashSet<int>(); var names = new List<string>();
            foreach (var leg in ExchangeLegs(main))
            {
                if (leg.BuyerSeat >= 0 && leg.BuyerSeat < World.HumanSeats && SeatOccupied[leg.BuyerSeat]) seats.Add(leg.BuyerSeat);
                if (leg.SellerSeat >= 0 && leg.SellerSeat < World.HumanSeats && SeatOccupied[leg.SellerSeat]) seats.Add(leg.SellerSeat);
                var x = World.GetPlayer(leg.PlayerId); if (x != null) names.Add(x.Name);
                if (StateOf(leg) == LegState.Done) continue;
                foreach (var d in World.Deals.Where(d => d.BidId == leg.Id && d.PlayerId == leg.PlayerId && d.Active).ToList())
                {
                    if (!d.Sale && d.Confirmed) { var bc = World.GetClub(d.BuyerClubId); if (bc != null) bc.TransferBudget += ConfirmCost(d); }   // onayda ayrılan bütçe geri döner
                    if (d.Status == DealStatus.Talks && d.Talks != null) { d.Talks.Status = NegotiationStatus.Dropped; d.Talks.LastResponse = "The exchange deal is off."; }
                    d.Status = DealStatus.Cancelled; d.ConfirmOn = null; d.CompletesOn = null; d.Confirmed = false;
                    CloseConfirmQuestion(d);
                }
                if (!BidDead(leg.Status)) { leg.Status = BidStatus.Lapsed; leg.ClosedOn = today; leg.Response = reason; }
                leg.TalksOn = null; leg.ReplyOn = null;
                CloseBidQuestion(leg);
            }
            CloseContractQuestions();
            var p = World.GetPlayer(main.PlayerId);
            string who = string.Join(", ", names.Distinct());
            foreach (int s in seats)
                Post(s, InboxKind.Transfer, $"Exchange deal off: {p?.Name}", $"The exchange deal involving **{who}** is off: {reason} Everyone stays where he is.", BidLinkKey(main), playerId: main.PlayerId);
            GameLog.Event(today, $"takas DÜŞTÜ (ana teklif {main.Id}: {who}): {reason}");
        }

        private bool _exchangeSweeping;

        /// <summary>TAKAS DENETİMİ (her komuttan sonra ve gün ilerleyince): bir bacağı düşmüş takasın öteki bacakları düşer; bütün bacakları hazır olan takas birlikte tamamlanır — pencere açıksa
        /// bugün, değilse bütün bacaklara sıradaki açılış yazılır (CompleteDueDeals o gün tamamlar). Tamamlamadan önce oyuncuların hâlâ kulüplerinde olduğuna bakılır.</summary>
        private void ExchangeSweep()
        {
            if (_exchangeSweeping || World?.Bids == null || World.Calendar == null) return;
            _exchangeSweeping = true;
            try
            {
                var today = World.Calendar.Today;
                foreach (var main in World.Bids.Where(b => b.Agreed != null && b.Agreed.HasExchange).ToList())
                {
                    var legs = ExchangeLegs(main); var states = legs.Select(StateOf).ToList();
                    bool dead = states.Any(s => s == LegState.Dead), alive = states.Any(s => s == LegState.Pending || s == LegState.Ready);
                    if (!alive) continue;   // kapanmış takas
                    if (dead)
                    {
                        var lost = legs[states.FindIndex(s => s == LegState.Dead)]; var lp = World.GetPlayer(lost.PlayerId);
                        string why = !string.IsNullOrEmpty(lost.Response) && BidDead(lost.Status) && lost.Status != BidStatus.Lapsed ? lost.Response : $"the move of {lp?.Name ?? "one of the players"} has fallen through.";
                        ExchangeCollapse(main, char.ToUpperInvariant(why[0]) + why.Substring(1));
                        continue;
                    }
                    if (states.Any(s => s != LegState.Ready)) continue;   // süren bacak var (legs.Count == 1: bacak henüz kurulmadı — olmaz; tek başına ana teklif de hazır sayılmaz)
                    if (legs.Count < 2) continue;
                    if (legs.Any(l => { var x = World.GetPlayer(l.PlayerId); return x == null || x.ClubId != l.SellerClubId; })) { ExchangeCollapse(main, "One of the players has changed clubs."); continue; }
                    var day = TransferJoinDate();
                    foreach (var l in legs) { var d = LegDeal(l); if (d.Sale) { d.Confirmed = true; d.ConfirmOn = null; } d.CompletesOn = day; }
                    if (day.Date > today.Date) continue;
                    GameLog.Event(today, $"takas TAMAMLANIYOR (ana teklif {main.Id}): {string.Join(", ", legs.Select(l => World.GetPlayer(l.PlayerId)?.Name))}");
                    foreach (var l in legs)
                    {
                        var d = LegDeal(l); if (d == null || d.Status != DealStatus.Agreed) continue;
                        if (d.Sale) CompleteSale(d); else CompleteDeal(d);
                        SigningNews(d);
                    }
                }
            }
            finally { _exchangeSweeping = false; }
        }
    }
}
