using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// OYUNCU SATIŞI — yapay zekâ alıcılar (tasarım §9 "Oyuncu satışı"; kararlar Sim.SaleAi). Yapay zekâ kulübü insan kulübünün oyuncusuna gerçek teklif getirir (TransferBid; BuyerSeat −1):
    /// satıcı teklif sayfasında kabul eder, reddeder ya da karşı teklif verir (RespondBid → RespondAiBid); kulüp karşı teklifi birkaç gün sonra yanıtlar (ProcessBids → AiBuyerReply:
    /// kabul, yükseltilmiş yeni teklif — sonuncusu son teklif — ya da çekilme). Teklifin üç kaynağı (AiSaleOffers, her gün): transfer listesi, listede olmayan oyuncuya kendiliğinden gelen teklif,
    /// kulüplere önerme (OfferToClubsCommand). İlk ikisinde kulüp ÖNCE İLGİLENİR (World.Interests; kadro listesinde Wnt rozeti), teklifini SaleInterestLeadDays gün sonra getirir; kulüplere önermede bekleme yoktur.
    /// Aynı oyuncuya birden çok kulübün teklifi açık olabilir; biriyle anlaşınca ötekiler ve bekleyen ilgiler düşer.
    /// DÜZ RET: reddedilen kulüp yükseltebiliyorsa SaleRejectReturnDays gün sonra biraz yükseltilmiş teklifle geri döner (RespondAiBid → TransferBid.Returning; ProcessBids → AiBuyerReturn).
    /// Anlaşma (SaleAgreed): yönetim denetimi yoktur — oyuncunun isteği yeniden sorulur (ClubAppeal.Willing), satış anlaşması kurulur (TransferDeal.Sale + BidId) ve oyuncu alıcı kulüple SÖZLEŞME GÖRÜŞMESİNE
    /// gider (TransferDeal.SaleInTalks; SaleTalksDays gün — bu sürede kulübümde kalır, oynar). Görüşme günü dolunca (SaleConfirmsDaily) küçük olasılıkla anlaşamaz (SaleTalksFailPct): satış düşer, oyuncu kalır.
    /// Anlaşırsa satan menajere yanıt zorunlu soru gelir (ACCEPT / DELAY / CANCEL — TransferConfirmCommand → ConfirmSale; alımın onay adımının aynası, erteleme hakkı ve süresi aynı):
    /// ACCEPT → oyuncu pencere açıksa o gün, değilse açılışta gider (CompleteSale: peşin bonservis kasaya, ek kalemler yükümlülüğe); DELAY → soru ertelenir, hak bitince reddedilir;
    /// CANCEL → satış düşer, oyuncu kalır, kulüp SaleRebidDays gün yeniden gelmez.
    /// </summary>
    public sealed partial class GameSession
    {
        /// <summary>Kulüp bu oyuncuya yeni teklif getirebilir mi: açık ya da anlaşılmış teklifi yok; son teklifi kapanalı (ret, çekilme, oyuncunun reddi) SaleRebidDays gün geçti.</summary>
        private bool CanBid(Club buyer, Player p)
        {
            var today = World.Calendar.Today; int wait = GameConfig.Current.SaleRebidDays;
            if (World.Bids.Any(b => b.BuyerClubId == buyer.Id && b.PlayerId == p.Id && (b.Open || b.Status == BidStatus.Accepted || b.ClosedOn.HasValue && (today.Date - b.ClosedOn.Value.Date).TotalDays < wait))) return false;
            return !World.Deals.Any(d => d.Sale && d.BidId == 0 && d.PlayerId == p.Id && d.BuyerClubId == buyer.Id && (d.Active || d.Status == DealStatus.Cancelled && (today.Date - d.Opened.Date).TotalDays < wait));
        }

        /// <summary>Kulübün bu oyuncuya bekleyen ilgisi (teklif günü gelmemiş); yoksa null.</summary>
        private SaleInterest InterestOf(Club buyer, Player p) => World.Interests.FirstOrDefault(i => i.PlayerId == p.Id && i.BuyerClubId == buyer.Id);

        /// <summary>İlgi doğar: kulüp teklifini SaleInterestLeadDays gün sonra getirir (SaleAi.InterestLead; ilgi başına kura). O güne kadar oyuncu kadro listesinde Wnt rozeti taşır.</summary>
        private void AddInterest(Club buyer, Club seller, Player p, string source)
        {
            var today = World.Calendar.Today; int lead = SaleAi.InterestLead(World, p, buyer);
            World.Interests.Add(new SaleInterest { PlayerId = p.Id, BuyerClubId = buyer.Id, SellerClubId = seller.Id, Since = today, BidOn = today.AddDays(lead) });
            GameLog.Event(today, $"ilgi — {source} ({buyer.Name} → {seller.Name}, {p.Name}): teklif günü {today.AddDays(lead):dd.MM.yyyy} ({lead} gün sonra)");
        }

        /// <summary>
        /// Her gün: insan kulüplerinin oyuncularına yapay zekâ teklifleri (menajeri olmayan / vekildeki kulübe gelmez; satışı anlaşılmış oyuncuya gelmez). Oyuncu başına sırayla:
        ///   1) KULÜPLERE ÖNERME — önermeden sonraki SaleOfferToClubsDays gün içinde ilgilenen her kulüp kendi gününde yanıtlar: tavanı fiyatın SaleOfferToClubsTake yüzdesini karşılıyorsa
        ///      kendi açılışını (listedeki gibi; fiyatı aşmaz) teklif eder, değilse ilgilenmez. Son gün hiç teklif gelmemişse menajere mesaj. Bekleme yok: teklif yanıt günü gelir.
        ///   2) LİSTEDE — SaleOfferDailyPct olasılıkla, ilgilenen kulüplerden sıradaki (teklif getirebilen, bekleyen ilgisi olmayan ve oyuncunun gitmeye razı olduğu) biri İLGİLENMEYE başlar (AddInterest).
        ///      Fiyat değerin SaleAskMaxPct %'sini aşıyorsa kimse ilgilenmez.
        ///   3) LİSTE DIŞI — ilgi listesinin her yuvası kendi kurasını çeker (SaleAi.ApproachRoll); kulüp benim kulübümden çekici (ClubAppeal.Of), oyuncu ilk 11'ine en az SaleApproachMinFit
        ///      katıyor ve oyuncu gitmeye razı olmalıdır — tutuyorsa İLGİLENMEYE başlar.
        ///   4) TEKLİF GÜNÜ GELEN İLGİLER (BidOn) — ilgi kapanır ve koşullar o günkü durumla yeniden bakılır: kulüp hâlâ uygun (uyum, kadro değeri), teklif getirebiliyor, oyuncu razı; oyuncu listedeyse
        ///      listedeki gibi (tavan listede aralığından; yazılmış fiyat açılışı sınırlar, fahiş fiyatta teklif yok), değilse liste dışı gibi (çekicilik ve SaleApproachMinFit; tavan liste dışı aralığından).
        ///      Tutuyorsa teklif açılır (OpenAiBid), tutmuyorsa ilgi söner. Süre 0 ise ilgi doğduğu gün teklife döner.
        /// Oyuncu kulüpten ayrıldıysa ya da satışı anlaşıldıysa bekleyen ilgileri silinir.
        /// Kulüplerin gücü ve kadro değeri günde bir kez, gerekince kurulur (SaleAi.ClubStats).
        /// </summary>
        private void AiSaleOffers()
        {
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return;
            var c = GameConfig.Current; var today = World.Calendar.Today;
            Dictionary<int, (double best, long value)> stats = null;
            int slots = SaleAi.MaxInterested(), lastDay = SaleAi.OfferLastDay();
            bool dl = DeadlineDay, anyMarket = !SaleAi.MarketOpensFrom(World).HasValue;   // pencerenin son günü: yeni ilgi doğmaz, kulüplere önermenin kalan yanıtları bugün gelir; pazar herkese kapalıysa hiçbir şey gelmez
            var marketOpen = new Dictionary<int, bool>();
            bool Market(Club x) => marketOpen.TryGetValue(x.Id, out var v) ? v : (marketOpen[x.Id] = SaleAi.MarketOpen(World, x));   // kulübün pazarı açık mı (SaleAi.MarketOpen) — günde bir kez
            World.Interests.RemoveAll(i => { var q = World.GetPlayer(i.PlayerId); return q == null || q.ClubId != i.SellerClubId; });   // oyuncu kulüpten ayrıldı
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || SeatAi[s]) continue;   // vekil oyuncu satmaz: menajer yokken teklif gelmez (tatilde gelir — yardımcı seçeneğe göre yanıtlar: AskBidOrHoliday)
                var club = World.GetHumanClub(s); if (club == null) continue;
                double myAppeal = double.NaN;
                foreach (var pid in club.PlayerIds.Concat(club.YouthPlayerIds).ToList())
                {
                    var p = World.GetPlayer(pid); if (p == null) continue;
                    if (p.Retiring) { World.Interests.RemoveAll(i => !i.Loan && i.PlayerId == p.Id); continue; }   // emeklilik: sezon sonunda bırakacak oyuncuya yapay zekâ kulüpleri teklif getirmez
                    if (World.LoanLive(p.Id) != null) { World.Interests.RemoveAll(i => !i.Loan && i.PlayerId == p.Id); continue; }   // kiralık gelmiş (benim değil) ya da kiralığı anlaşılmış oyuncu: transfer teklifi gelmez
                    if (World.Deals.Any(d => d.PlayerId == p.Id && (d.Status == DealStatus.Agreed || d.Sale && d.Status == DealStatus.Talks))) { World.Interests.RemoveAll(i => i.PlayerId == p.Id); foreach (var o in World.Bids.Where(b => b.PlayerId == p.Id && b.Returning)) o.ReplyOn = null; continue; }   // satışı anlaşıldı / başka kulüple imzaladı / yanıt bekleyen eski düzen teklif: bekleyen ilgiler ve geri dönüşler düşer
                    List<(Club club, double fit, long value)> list = null;
                    List<(Club club, double fit, long value)> Interested() => list ?? (list = SaleAi.Interested(World, p, stats ?? (stats = SaleAi.ClubStats(World))));

                    // 1) kulüplere önerme: yanıt günü gelen kulüpler
                    int since = p.OfferedOn.HasValue ? (int)(today.Date - p.OfferedOn.Value.Date).TotalDays : -1;
                    bool offering = since >= 0 && since <= lastDay;
                    if (offering && since >= 1 && anyMarket)
                    {
                        foreach (var x in Interested())
                        {
                            int rd = SaleAi.OfferReplyDay(World, p, x.club, p.OfferedOn.Value);
                            if ((dl ? rd < since : rd != since) || !Market(x.club) || !CanBid(x.club, p) || !ClubAppeal.Willing(World, p, x.club)) continue;   // son gün: yanıt günü gelmemiş kulüpler de bugün yanıtlar
                            long ceiling = Math.Min(SaleAi.Ceiling(World, p, x.club, x.fit, x.value, listed: true), AiClubs.Available(World, x.club));   // tavan kulübün kullanılabilir sanal bütçesini aşmaz
                            if (ceiling >= p.OfferPrice * SaleAi.OfferTake(World, p, x.club, p.OfferedOn.Value)) OpenAiBid(x.club, club, p, ceiling, listed: true, cap: p.OfferPrice, source: "kulüplere önerme");
                            else GameLog.Event(today, $"kulüplere önerme ({club.Name}, {p.Name}): {x.club.Name} ilgilenmedi — tavan {Money.Format(ceiling)}, fiyat {Money.Format(p.OfferPrice)}");
                        }
                        if ((since == lastDay || dl) && !World.Bids.Any(b => b.AiBuyer && b.PlayerId == p.Id && b.Opened.Date > p.OfferedOn.Value.Date))
                            Post(s, InboxKind.Transfer, $"No takers for {p.Name}", $"No club will pay **{Money.Format(p.OfferPrice)}** for **{p.Name}**.", playerId: p.Id);
                    }

                    // 2) listede: günde en çok bir kulüp ilgilenmeye başlar
                    if (p.TransferListed)
                    {
                        long ask = p.AskingPrice;   // 0 = fiyat yok: açılışı kulüp belirler
                        if (!dl && anyMarket && !(ask > 0 && ask > p.Value * c.SaleAskMaxPct / 100.0) && SaleAi.ListedRoll(World, p))   // fahiş fiyat: kimse aramaz
                            foreach (var x in Interested())
                            {
                                if (!Market(x.club) || !CanBid(x.club, p) || InterestOf(x.club, p) != null || !AiClubs.Affords(World, x.club, p, listed: true) || !ClubAppeal.Willing(World, p, x.club)) continue;   // pazarı kapalı kulüp, bütçesi açılış teklifine yetmeyen kulüp ve oyuncunun gitmek istemeyeceği kulüp ilgilenmez
                                AddInterest(x.club, club, p, "transfer listesi");
                                break;
                            }
                    }
                    // 3) liste dışı: kulüp kendiliğinden ilgilenir (kulüplere önerilirken gelmez — kulüpler zaten yanıtlıyor)
                    else if (!offering && !dl && anyMarket)
                        for (int i = 0; i < slots; i++)
                        {
                            if (!SaleAi.ApproachRoll(World, p, i)) continue;
                            var l = Interested(); if (i >= l.Count) continue;
                            var x = l[i];
                            if (!Market(x.club) || x.fit < c.SaleApproachMinFit || !CanBid(x.club, p) || InterestOf(x.club, p) != null || !AiClubs.Affords(World, x.club, p, listed: false)) continue;
                            if (double.IsNaN(myAppeal)) myAppeal = ClubAppeal.Of(World, club);
                            if (ClubAppeal.Of(World, x.club) <= myAppeal || !ClubAppeal.Willing(World, p, x.club)) continue;
                            AddInterest(x.club, club, p, "liste dışı");
                        }

                    // 4) teklif günü gelen ilgiler: kulüp vazgeçmiş olabilir (SaleAi.InterestFades — kura); vazgeçmediyse koşullar bugünkü durumla yeniden bakılır — tutuyorsa teklif, tutmuyorsa ilgi söner
                    foreach (var it in World.Interests.Where(i => !i.Loan && i.PlayerId == p.Id && i.BidOn.Date <= today.Date).ToList())   // kiralık ilgileri AiLoanOffers'ta
                    {
                        World.Interests.Remove(it);
                        var buyer = World.GetClub(it.BuyerClubId); if (buyer == null) continue;
                        if (SaleAi.InterestFades(World, it)) { GameLog.Event(today, $"ilgi söndü ({buyer.Name} → {club.Name}, {p.Name}): kulüp teklif getirmekten vazgeçti (kura)"); continue; }
                        string why = null; double fit = 0; (double best, long value) st = default;
                        if (!Market(buyer)) why = "kulübün pazarı kapalı (pencere dışı)";
                        else if (!(stats ?? (stats = SaleAi.ClubStats(World))).TryGetValue(buyer.Id, out st)) why = "kulüp alıcı değil";
                        else if ((fit = p.Ovr - st.best) < c.SaleFitLow || fit > c.SaleFitHigh || st.value < p.Value * c.SaleBuyerValueRatio) why = "uyum / kadro değeri tutmuyor";
                        else if (!CanBid(buyer, p)) why = "teklif getiremez (açık teklif ya da bekleme süresi)";
                        else if (!AiClubs.Affords(World, buyer, p, p.TransferListed)) why = "kulübün bütçesi açılış teklifine yetmiyor";
                        else if (!ClubAppeal.Willing(World, p, buyer)) why = "oyuncu gitmek istemez";
                        else if (p.TransferListed)
                        {
                            long ask = p.AskingPrice;
                            if (ask > 0 && ask > p.Value * c.SaleAskMaxPct / 100.0) why = "fahiş fiyat";
                            else OpenAiBid(buyer, club, p, SaleAi.Ceiling(World, p, buyer, fit, st.value, listed: true), listed: true, cap: ask, source: "transfer listesi");
                        }
                        else
                        {
                            if (double.IsNaN(myAppeal)) myAppeal = ClubAppeal.Of(World, club);
                            if (fit < c.SaleApproachMinFit || ClubAppeal.Of(World, buyer) <= myAppeal) why = "liste dışı koşulu tutmuyor (uyum / çekicilik)";
                            else OpenAiBid(buyer, club, p, SaleAi.Ceiling(World, p, buyer, fit, st.value, listed: false), listed: false, cap: 0, source: "liste dışı");
                        }
                        if (why != null) GameLog.Event(today, $"ilgi söndü ({buyer.Name} → {club.Name}, {p.Name}): {why}");
                    }
                }
            }
        }

        /// <summary>Yapay zekâ kulübünün teklifini açar: gizli tavan ve yükseltme hakkı teklife yazılır (rakip kulübün açık teklifi varsa tavan primli başlar), açılış şartları kurulur
        /// (SaleAi.OpenValue — piyasa değerinin altından; cap > 0 ise — yazılmış fiyat — onu aşmaz) ve satıcıya yanıt zorunlu soru düşer (AskBid; teklif sayfasında yanıtlanır).</summary>
        private TransferBid OpenAiBid(Club buyer, Club seller, Player p, long ceiling, bool listed, long cap, string source)
        {
            var today = World.Calendar.Today;
            long avail = AiClubs.Available(World, buyer);   // tek bütçe (karar): tavan kulübün kullanılabilir sanal bütçesini aşmaz — rakip primiyle de
            if (ceiling > avail) ceiling = avail;
            var bid = new TransferBid { Id = World.Bids.Count + 1, PlayerId = p.Id, BuyerClubId = buyer.Id, SellerClubId = seller.Id, BuyerSeat = -1, SellerSeat = seller.Seat, Opened = today, Round = 1, Status = BidStatus.Sent, Ceiling = ceiling };
            bid.MaxRounds = SaleAi.Rounds(World, bid, p);
            bool firstBid = !World.Bids.Any(b => b.PlayerId == p.Id && b.BuyerClubId == buyer.Id && b.SellerClubId == seller.Id);   // bu kulübün bu oyuncuya ilk teklifi: sızabilir (Rumour)
            World.Bids.Add(bid);
            SaleAi.Rival(World, bid);
            if (bid.Ceiling > avail) bid.Ceiling = avail;
            long target = SaleAi.OpenValue(World, bid, p, listed);
            if (cap > 0) target = Math.Min(target, cap);
            bid.Offer = SaleAi.BuildOffer(World, bid, p, target);
            {   // TAKASLI TEKLİF (karar): kulüp kurayla kendi oyuncusunu teklife ekler — oyuncunun kulübe maliyeti kadar peşin bonservis düşer; maliyet hedefi aşıyorsa takassız teklif kalır
                var exItem = SaleAi.ExchangeOffer(World, bid, p, seller, target, x => !World.Deals.Any(d => d.PlayerId == x.Id && d.Active) && !World.Bids.Any(b => b.PlayerId == x.Id && (b.Open || b.Status == BidStatus.Accepted)) && !ExchangeBusy(x.Id, 0));
                if (exItem != null)
                {
                    var withEx = bid.Offer.Clone(); withEx.Items.Add(exItem);
                    long over = TransferAi.CostOf(World, bid, p, withEx) - target;
                    if (over > 0) { long fee = Math.Max(0, withEx.Fee - over), fs = Money.FeeStep(Math.Max(1, fee)); withEx.Fee = fee / fs * fs; }
                    if (TransferAi.CostOf(World, bid, p, withEx) <= target) bid.Offer = withEx;
                }
            }
            bid.AddStep(today, buyer.Id, bid.Offer, bid.Final);   // teklif geçmişi
            bid.Response = $"{buyer.Name} offer {TransferAi.Describe(bid.Offer)} for {Surname(p.Name)}.";
            if (firstBid) Rumour(p, buyer, seller, loan: false, talks: false, bid.Offer);
            GameLog.Event(today, $"satış teklifi — {source} ({buyer.Name} → {seller.Name}, {p.Name}): {TransferAi.Describe(bid.Offer)}; değer {Money.Format(p.Value)}, tavan {Money.Format(bid.Ceiling)}{(bid.Bumped ? " (rakip primli)" : "")}, yükseltme hakkı {bid.MaxRounds}; uyum {p.Ovr - buyer.Best11(World):+0.0;-0.0}");
            AskBidOrHoliday(bid, p, buyer, seller, $"Offer for {p.Name} from {buyer.Name}",
                $"**{buyer.Name}** have made an offer for **{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}; market value {Money.Format(p.Value)}): **{TransferAi.Describe(bid.Offer)}**.");
            return bid;
        }

        /// <summary>Satıcıya teklif sorusu (AskBid; yanıt zorunlu). Menajer tatildeyse soru düşmez: yardımcı seçeneğe göre hemen yanıtlar (HolidayAnswerBid).</summary>
        private void AskBidOrHoliday(TransferBid bid, Player p, Club buyer, Club seller, string title, string body)
        {
            if (HolidayAnswerBid(bid, p, buyer, seller)) return;
            Ask(seller.Seat, InboxKind.Transfer, title, body, AskBid + bid.Id, playerId: p.Id);
        }

        /// <summary>Tatildeki menajerin yardımcısı yapay zekâ teklifini yanıtlar (HolidayBidAnswer — kabul ya da ret, karşı teklif yok; RespondAiBid ile, menajerin yanıtıyla aynı yoldan). Ret menajere bilgi mesajıyla
        /// bildirilir (kabulü SaleAgreed bildirir). Menajer tatilde değilse false.</summary>
        private bool HolidayAnswerBid(TransferBid bid, Player p, Club buyer, Club seller)
        {
            if (p == null || buyer == null || seller == null) return false;
            var a = HolidayBidAnswer(bid, p, seller); if (a == null) return false;
            if (bid.Offer != null && bid.Offer.HasExchange) a = 2;   // takaslı teklif: yardımcı gelecek oyuncuyla sözleşme görüşemez — reddeder
            string what = TransferAi.Describe(bid.Offer);
            GameLog.Event(World.Calendar.Today, $"tatil — yardımcının yanıtı ({seller.Name} → {buyer.Name}, {p.Name}): {(a == 1 ? "KABUL" : "RET")} {what} (teklifler {seller.MgrHoliday.Offers}{(seller.MgrHoliday.ListedOnly ? ", yalnız listedekiler" : "")})");
            RespondAiBid(bid, new TransferBidRespondCommand { Seat = seller.Seat, BidId = bid.Id, Action = a.Value }, p, buyer, seller);
            if (a == 2) Post(seller.Seat, InboxKind.Transfer, $"Offer for {p.Name} turned down", $"Your assistant turned down **{buyer.Name}**'s offer for **{p.Name}**: **{what}**.", BidLinkKey(bid), playerId: p.Id);
            return true;
        }

        /// <summary>İnsan satıcının yapay zekâ alıcıya yanıtı: 1 kabul → satış anlaşması (oyuncu alıcı kulüple sözleşme görüşmesine gider) · 2 ret · 3 karşı teklif (kulüp SaleReplyDays gün sonra yanıtlar; son teklife karşı teklif verilmez).
        /// Ligimizde oynamayan kulüple maç sayısı, gol ve yarışma başarısı ödemesi kararlaştırılamaz (o kulübün maçları oynatılmaz, kalem işlemez).</summary>
        private CommandResult RespondAiBid(TransferBid bid, TransferBidRespondCommand cmd, Player p, Club buyer, Club seller)
        {
            var today = World.Calendar.Today; string sur = Surname(p.Name);
            switch (cmd.Action)
            {
                case 1:
                    GameLog.Event(today, $"satış teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}): KABUL (menajer) {TransferAi.Describe(bid.Offer)}");
                    if (bid.Counter == null) RumourTalks(bid, p, buyer, seller);   // karşı teklifsiz kabul: kulüp oyuncuyla görüşmeye geçiyor
                    if (!SaleAgreed(bid, bid.Offer)) return CommandResult.Success($"Accepted — but the deal is off: {bid.Response}");
                    return CommandResult.Success($"Accepted — {sur} is in contract talks with {buyer.Name}.");
                case 2:
                    bid.Status = BidStatus.Rejected; bid.ClosedOn = today; bid.Response = $"You turned down {buyer.Name}'s offer for {sur}.";
                    // düz ret: kulüp yükseltebiliyorsa (hak, tavan / yazılmış fiyat) SaleRejectReturnDays gün sonra biraz yükseltilmiş teklifle geri döner (AiBuyerReturn); o güne kadar ilgisi sürer (Wnt)
                    bid.ReplyOn = !DeadlineDay && SaleAi.CanReturn(World, bid, p, p.TransferListed ? p.AskingPrice : 0) ? today.AddDays(SaleAi.ReturnDelay(World, bid, p)) : (DateTime?)null;   // pencerenin son günü: geri dönüşe gün yok
                    CloseBidQuestion(bid);
                    GameLog.Event(today, $"satış teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}): RET (menajer){(bid.ReplyOn.HasValue ? $" — kulüp {bid.ReplyOn:dd.MM.yyyy} günü yükseltilmiş teklifle dönecek" : " — kulüp dönmeyecek (son teklif / hak yok / üst sınırında)")}");
                    return CommandResult.Success($"Offer from {buyer.Name} rejected.");
                case 3:
                {
                    if (DeadlineDay) return CommandResult.Fail($"Deadline day — there is no time for a counter-offer: accept {buyer.Name}'s offer or reject it.");   // pencerenin son günü: kulübün yanıtına gün yok
                    if (bid.Final) return CommandResult.Fail($"{buyer.Name}'s offer is final — accept it or reject it.");
                    string err = TransferAi.Normalize(cmd.Terms); if (err != null) return CommandResult.Fail(err);
                    if (!TrackedBuyer(buyer) && cmd.Terms.Items.Any(i => i.Kind == BidItemKind.AfterApps || i.Kind == BidItemKind.PerApp || i.Kind == BidItemKind.AfterGoals || i.Kind == BidItemKind.CompetitionBonus))
                        return CommandResult.Fail($"{buyer.Name} do not play in your league — appearance, goal and competition payments cannot be agreed with them.");
                    err = ExchangeCheck(buyer, seller, cmd.Terms, p, bid.Id); if (err != null) return CommandResult.Fail(err);   // takas: alıcı kulübün oyuncuları istenebilir
                    var ct = cmd.Terms.Clone();
                    bid.Previous = bid.Offer; bid.Counter = ct; bid.Status = BidStatus.Countered;
                    bid.AddStep(today, seller.Id, ct);   // teklif geçmişi: satıcının karşı teklifi
                    RumourTalks(bid, p, buyer, seller);
                    bid.ReplyOn = today.AddDays(SaleAi.ReplyDelay(World, bid, p));
                    bid.Response = $"Your terms are with {buyer.Name}: {TransferAi.Describe(ct)}.";
                    CloseBidQuestion(bid);
                    GameLog.Event(today, $"satış teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}): KARŞI TEKLİF (menajer) {TransferAi.Describe(ct)} — maliyeti {Money.Format(TransferAi.CostOf(World, bid, p, ct))}, tavan {Money.Format(bid.Ceiling)}; yanıt {bid.ReplyOn:dd.MM.yyyy}");
                    return CommandResult.Success($"Counter-offer sent to {buyer.Name}.");
                }
                default: return CommandResult.Fail("invalid answer");
            }
        }

        /// <summary>Alıcı kulübün lig maçları oynatılıyor mu (ligimizin kulübü): maç sayısı, gol ve yarışma başarısı kalemleri yalnız böyle bir kulüpte işler (ObligationsAfterMatch, ObligationsSeasonEnd).</summary>
        public static bool TrackedBuyer(Club buyer) => buyer != null && buyer.InSuperLig;

        /// <summary>Yapay zekâ alıcının karşı teklife yanıtı (ProcessBids, yanıt günü; Sim.SaleAi.Reply): kabul → satış anlaşması; yükseltme → yeni teklif, satıcıya yeniden yanıt zorunlu soru
        /// (son teklifse yalnız kabul ya da ret); çekilme → teklif kapanır, satıcıya mesaj.</summary>
        private void AiBuyerReply(TransferBid bid)
        {
            var today = World.Calendar.Today;
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            if (p == null || buyer == null || seller == null || p.ClubId != seller.Id || bid.Counter == null) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; return; }
            bool seat = bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat];
            long asked = TransferAi.CostOf(World, bid, p, bid.Counter);
            var reply = SaleAi.Reply(World, bid);
            GameLog.Event(today, $"karşı teklife yanıt ({buyer.Name} → {seller.Name}, {p.Name}; tur {bid.Round}): {reply} — istenenin maliyeti {Money.Format(asked)}, tavan {Money.Format(bid.Ceiling)}{(bid.Bumped ? " (rakip primli)" : "")}{(reply == SaleReply.Raise ? "; yeni teklif " + TransferAi.Describe(bid.Offer) + (bid.Final ? " [son]" : "") : "")}");
            switch (reply)
            {
                case SaleReply.Accept: SaleAgreed(bid, bid.Counter); break;
                case SaleReply.Withdraw:
                    bid.Status = BidStatus.Withdrawn; bid.ClosedOn = today;
                    if (seat) Post(bid.SellerSeat, InboxKind.Transfer, $"{buyer.Name} pull out of the talks for {p.Name}", bid.Response, BidLinkKey(bid), playerId: p.Id);
                    break;
                default:
                    bid.Status = BidStatus.Sent; bid.ReplyOn = null;
                    if (seat) AskBidOrHoliday(bid, p, buyer, seller, bid.Final ? $"{buyer.Name}: final offer for {p.Name}" : $"{buyer.Name} improve their offer for {p.Name}", bid.Response);
                    break;
            }
        }

        /// <summary>Reddedilen yapay zekâ alıcının geri dönüşü (ProcessBids, dönüş günü; Sim.SaleAi.Return): oyuncu hâlâ kulüpte, transferi anlaşılmamış, menajer koltukta ve oyuncu o kulübe gitmeye razıysa
        /// kulüp teklifini biraz yükseltir — teklif yeniden açılır (Sent), satıcıya yanıt zorunlu soru düşer (son haktaysa son teklif: yalnız kabul ya da ret). Koşul tutmuyorsa ya da kulüp yükseltemiyorsa
        /// teklif reddedilmiş kalır (SaleRebidDays beklemesi ret gününden işler).</summary>
        private void AiBuyerReturn(TransferBid bid)
        {
            var today = World.Calendar.Today; bid.ReplyOn = null;
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            if (p == null || buyer == null || seller == null || p.ClubId != seller.Id) return;
            bool seat = bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat] && !SeatAi[bid.SellerSeat];
            long before = TransferAi.CostOf(World, bid, p, bid.Offer);
            string why = !seat ? "menajer yok / vekil"
                       : !SaleAi.MarketOpen(World, buyer) ? "kulübün pazarı kapalı (pencere dışı)"
                       : World.Deals.Any(d => d.PlayerId == p.Id && d.Status == DealStatus.Agreed) ? "oyuncunun transferi anlaşıldı"
                       : !ClubAppeal.Willing(World, p, buyer) ? "oyuncu gitmek istemez"
                       : !SaleAi.Return(World, bid, p.TransferListed ? p.AskingPrice : 0) ? "yükseltemiyor (hak / tavan / yazılmış fiyat)" : null;
            if (why != null) { GameLog.Event(today, $"geri dönüş yok ({buyer.Name} → {seller.Name}, {p.Name}): {why}"); return; }
            bid.Status = BidStatus.Sent; bid.ClosedOn = null;
            AskBidOrHoliday(bid, p, buyer, seller, bid.Final ? $"{buyer.Name}: final offer for {p.Name}" : $"{buyer.Name} come back for {p.Name}", bid.Response);
            GameLog.Event(today, $"geri dönüş ({buyer.Name} → {seller.Name}, {p.Name}; tur {bid.Round}{(bid.Final ? ", son" : "")}): {TransferAi.Describe(bid.Offer)} — maliyet {Money.Format(before)} → {Money.Format(TransferAi.CostOf(World, bid, p, bid.Offer))}, tavan {Money.Format(bid.Ceiling)}{(bid.Bumped ? " (rakip primli)" : "")}");
        }

        /// <summary>Yapay zekâ alıcıyla anlaşma: oyuncunun isteği yeniden sorulur (ClubAppeal.Willing) — gitmek istemiyorsa teklif Refused olur (false). İstiyorsa şartlar kesinleşir, satış anlaşması kurulur
        /// (TransferDeal.Sale, BidId; Fee = peşin bonservis), oyuncunun öteki teklifleri ve insan kulüpleriyle süren sözleşme görüşmeleri düşer. Oyuncu gitmez: alıcı kulüple sözleşme görüşmesi başlar
        /// (TransferDeal.SaleInTalks) — görüşmenin biteceği gün (ConfirmOn; SaleTalksDays) ve satan menajerin erteleme hakkı (DelaysLeft; TransferConfirmDelays) anlaşma başına kurayla yazılır; sonrası SaleConfirmsDaily.</summary>
        private bool SaleAgreed(TransferBid bid, BidTerms terms)
        {
            var today = World.Calendar.Today;
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            bool seat = bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat];
            CloseBidQuestion(bid);
            if (!ClubAppeal.Willing(World, p, buyer))
            {
                bid.Status = BidStatus.Refused; bid.ClosedOn = today; bid.Response = $"{p.Name} does not want to join {buyer.Name}.";
                GameLog.Event(today, $"satış — oyuncu gitmek istemedi ({seller.Name} → {buyer.Name}, {p.Name}): {ClubAppeal.Describe(World, p, buyer)}");
                if (seat) Post(bid.SellerSeat, InboxKind.Transfer, $"{p.Name} stays: he turns down {buyer.Name}", $"You agreed a fee with **{buyer.Name}**, but **{p.Name}** does not want to join them — he stays.", BidLinkKey(bid), playerId: p.Id);
                return false;
            }
            string exWhy = ExchangeBlocker(bid, terms);   // takas: kulübün vereceği oyuncu artık yok ya da bize gelmek istemiyor — anlaşma kurulmaz
            if (exWhy != null)
            {
                bid.Status = BidStatus.Refused; bid.ClosedOn = today; bid.Response = exWhy + " The exchange is off.";
                if (seat) Post(bid.SellerSeat, InboxKind.Transfer, $"Exchange deal off: {p.Name}", $"The exchange with **{buyer.Name}** for **{p.Name}** is off: {exWhy} He stays.", BidLinkKey(bid), playerId: p.Id);
                return false;
            }
            bid.Status = BidStatus.Accepted; bid.Agreed = terms.Clone(); bid.ClosedOn = today;
            string what = TransferAi.Describe(bid.Agreed);
            bid.Response = $"Fee agreed with {buyer.Name} for {Surname(p.Name)}: {what}.";
            var deal = new TransferDeal { Id = World.Deals.Count + 1, Sale = true, PlayerId = p.Id, Seat = bid.SellerSeat, BuyerClubId = buyer.Id, SellerClubId = seller.Id, Fee = bid.Agreed.Fee, Wage = p.Wage, Opened = today,
                                          Status = DealStatus.Agreed, BidId = bid.Id };   // AgreedOn / CompletesOn boş: sözleşme görüşmesi sürüyor, satış onaylanmadı
            deal.DelaysLeft = Math.Max(0, MoraleModel.Pick(GameConfig.Current.TransferConfirmDelays, MoraleModel.Salt(ConfirmSeed(deal), 11)));
            deal.ConfirmOn = today.AddDays(Math.Max(1, MoraleModel.Pick(GameConfig.Current.SaleTalksDays, MoraleModel.Salt(ConfirmSeed(deal), 12))));
            if (DeadlineRush) deal.ConfirmOn = today;   // pencerenin son günü: oyuncunun sözleşme sonucu ve onay sorusu hemen (aşağıda)
            World.Deals.Add(deal);
            LapseBids(p.Id, bid.Id, $"{p.Name} has agreed terms elsewhere", $"**{p.Name}** has agreed to join **{buyer.Name}**; your offer for him is off the table.");
            World.Interests.RemoveAll(i => i.PlayerId == p.Id);   // satışı anlaşıldı: bekleyen ilgiler düşer
            foreach (var o in World.Bids.Where(b => b.PlayerId == p.Id && b.Returning)) o.ReplyOn = null;   // reddedilip geri dönecek kulüpler de dönmez
            foreach (var o in World.Deals.Where(d => !d.Sale && d.PlayerId == p.Id && d.Status == DealStatus.Talks).ToList())   // insan kulüpleriyle süren sözleşme görüşmeleri
            {
                o.Status = DealStatus.Cancelled;
                if (o.Seat >= 0 && o.Seat < World.HumanSeats && SeatOccupied[o.Seat]) Post(o.Seat, InboxKind.Transfer, $"{p.Name} has agreed terms elsewhere", $"**{p.Name}** has agreed to join **{buyer.Name}**; your talks with him are over.", playerId: p.Id);
            }
            CloseContractQuestions();
            GameLog.Event(today, $"satış — BONSERVİS ANLAŞMASI ({seller.Name} → {buyer.Name}, {p.Name}): {what}; oyuncu sözleşme görüşmesinde, sonuç {deal.ConfirmOn:dd.MM.yyyy}; erteleme hakkı {deal.DelaysLeft}");
            if (seat) Post(bid.SellerSeat, InboxKind.Transfer, $"{p.Name}: fee agreed with {buyer.Name}", $"**{buyer.Name}** will pay **{what}** for **{p.Name}**. He is now in contract talks with them.", BidLinkKey(bid), playerId: p.Id);
            ExchangeCreate(bid);   // takas: kulübün vereceği oyuncu için bacak — oyuncu bizimle sözleşme görüşür (GameSession.Exchange.cs)
            if (DeadlineRush) SaleConfirmsDaily();
            return true;
        }

        // ---------- Satışın onay adımı (alımın onay adımının aynası: GameSession.Contracts.cs ConfirmTransfer) ----------

        /// <summary>Koltuğun onay bekleyen satışı (oyuncu alıcı kulüple anlaştı, menajer henüz onaylamadı); yoksa null.</summary>
        public TransferDeal PendingSaleConfirm(int seat, int playerId) => World.Deals.LastOrDefault(d => d.Seat == seat && d.PlayerId == playerId && d.SaleAwaitingConfirm);
        /// <summary>Satışın onay sorusu geldi mi (soru günü geçti): ACCEPT / DELAY / CANCEL ancak bundan sonra verilir.</summary>
        public bool SaleConfirmDue(TransferDeal deal) => deal != null && deal.SaleAwaitingConfirm && deal.ConfirmOn.HasValue && deal.ConfirmOn.Value.Date <= World.Calendar.Today.Date;

        /// <summary>
        /// Her gün: bonservisi anlaşılmış, onaylanmamış satışlar (TransferDeal.SalePending), günü gelenler (ConfirmOn).
        ///   1) SÖZLEŞME GÖRÜŞMESİ BİTER (SaleInTalks): satış başına SaleTalksFailPct aralığından çekilen olasılıkla oyuncu alıcı kulüple anlaşamaz — satış düşer (Cancelled), teklif Refused olur
        ///      (kulüp SaleRebidDays gün yeniden gelmez), oyuncu kalır, satan menajere mesaj. Anlaşırsa AgreedOn yazılır.
        ///   2) ONAY SORUSU (SaleAwaitingConfirm): satan menajere yanıt zorunlu soru (ActionKey "confirm:&lt;anlaşma id&gt;" — gelen kutusunda ACCEPT / DELAY / CANCEL; yanıtlanmadan gün ilerlemez).
        ///      Menajeri olmayan ya da vekildeki kulüpte soru menajer dönünce sorulur.
        /// Oyuncu artık satan kulüpte değilse ya da teklif düşmüşse satış düşer.
        /// </summary>
        private void SaleConfirmsDaily()
        {
            var today = World.Calendar.Today;
            foreach (var deal in World.Deals.Where(d => d.SalePending && d.ConfirmOn.HasValue && d.ConfirmOn.Value.Date <= today.Date).ToList())
            {
                var p = World.GetPlayer(deal.PlayerId); var buyer = World.GetClub(deal.BuyerClubId); var seller = deal.SellerClubId.HasValue ? World.GetClub(deal.SellerClubId.Value) : null;
                var bid = deal.BidId != 0 ? GetBid(deal.BidId) : null;
                bool seat = deal.Seat >= 0 && deal.Seat < World.HumanSeats && SeatOccupied[deal.Seat];
                if (p == null || buyer == null || seller == null || p.ClubId != seller.Id || (bid != null && bid.Status != BidStatus.Accepted))
                {
                    deal.Status = DealStatus.Cancelled; deal.ConfirmOn = null; CloseConfirmQuestion(deal);
                    if (bid != null && bid.Status == BidStatus.Accepted) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; }
                    GameLog.Event(today, $"satış düştü ({seller?.Name} → {buyer?.Name}, {p?.Name}): oyuncu artık kulüpte değil ya da teklif düştü");
                    continue;
                }
                string what = bid?.Agreed != null ? TransferAi.Describe(bid.Agreed) : Money.Format(deal.Fee);
                if (deal.SaleInTalks)
                {
                    double failPct = MoraleModel.PickD(GameConfig.Current.SaleTalksFailPct, MoraleModel.Salt(ConfirmSeed(deal), 13), 10);
                    double roll = MoraleModel.Unit(MoraleModel.Salt(ConfirmSeed(deal), 14)) * 100.0;
                    if (roll < failPct)
                    {
                        deal.Status = DealStatus.Cancelled; deal.ConfirmOn = null;
                        if (bid != null) { bid.Status = BidStatus.Refused; bid.ClosedOn = today; bid.Response = $"{p.Name} could not agree a contract with {buyer.Name}."; }
                        if (seat) Post(deal.Seat, InboxKind.Transfer, $"{p.Name} stays: no contract with {buyer.Name}", $"**{p.Name}** could not agree a contract with **{buyer.Name}** — the transfer is off.", bid != null ? BidLinkKey(bid) : null, playerId: p.Id);
                        GameLog.Event(today, $"satış — SÖZLEŞMEDE ANLAŞAMADI ({seller.Name} → {buyer.Name}, {p.Name}): kura {roll:0.0} < %{failPct:0.0}; oyuncu kalıyor");
                        continue;
                    }
                    deal.AgreedOn = today;
                    GameLog.Event(today, $"satış — oyuncu sözleşmede anlaştı ({seller.Name} → {buyer.Name}, {p.Name}): kura {roll:0.0} ≥ %{failPct:0.0}; satan menajerin onayı bekleniyor");
                }
                if (ExchangeLeg(deal)) { deal.ConfirmOn = null; continue; }   // takas: satış bacağına ayrı onay sorusu yok — bütün bacaklar hazır olunca birlikte tamamlanır (ExchangeSweep)
                if (!seat || SeatAi[deal.Seat]) continue;   // menajer yok / vekil: soru menajer dönünce sorulur
                if (OnHoliday(deal.Seat))   // tatil: teklif seçeneği satışa izinliyse (Reject all değil) yardımcı onaylar; değilse soru menajer dönünce sorulur
                {
                    if (seller.MgrHoliday.Offers != HolidayOffers.RejectAll)
                    {
                        GameLog.Event(today, $"tatil — yardımcı satışı onayladı ({seller.Name} → {buyer.Name}, {p.Name})");
                        ConfirmSale(deal.Seat, deal, new TransferConfirmCommand { Seat = deal.Seat, PlayerId = p.Id, Action = 1 });
                    }
                    continue;
                }
                string key = AskConfirm + deal.Id;
                if (Inbox[deal.Seat].Any(m => m.ActionKey == key && m.Answer == null)) continue;
                Ask(deal.Seat, InboxKind.Transfer, $"Confirm the sale: {p.Name}",
                    $"**{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}) has agreed a contract with **{buyer.Name}** and is ready to sign: **{what}**.",   // kalan erteleme hakkı gizlidir
                    key, playerId: p.Id);
            }
        }

        /// <summary>
        /// Satışın onay sorusunun yanıtı (TransferConfirmCommand; yalnız soru geldikten sonra):
        ///   1 ACCEPT — satış onaylanır (Confirmed): oyuncu ilk açık transfer gününde gider (pencere açıksa o an — CompleteSale); bonservis gidiş günü kasaya girer.
        ///   2 DELAY — kalan hak varsa soru TransferConfirmDelayDays gün ertelenir; hak bittiyse reddedilir ("… will not wait any longer"). Kalan hak menajere gösterilmez.
        ///   3 CANCEL — satış düşer (Cancelled + CalledOff), teklif Rejected olur (kulüp geri dönmez; SaleRebidDays gün yeniden gelmez), oyuncu kalır.
        /// </summary>
        private CommandResult ConfirmSale(int seat, TransferDeal deal, TransferConfirmCommand cmd)
        {
            if (!SaleConfirmDue(deal)) return CommandResult.Fail("The sale is not ready to be confirmed yet.");
            var today = World.Calendar.Today; var club = World.GetHumanClub(seat);
            var p = World.GetPlayer(deal.PlayerId); var buyer = World.GetClub(deal.BuyerClubId); var bid = deal.BidId != 0 ? GetBid(deal.BidId) : null;
            if (club == null || p == null || buyer == null || p.ClubId != club.Id) return CommandResult.Fail("There is no sale to confirm.");
            string sur = Surname(p.Name);
            switch (cmd.Action)
            {
                case 1:
                {
                    deal.Confirmed = true; deal.ConfirmOn = null; deal.CompletesOn = TransferJoinDate();   // pencere açıksa bugün, değilse sıradaki açılış
                    CloseConfirmQuestion(deal);
                    GameLog.Event(today, $"satış ONAY ({club.Name} → {buyer.Name}, {p.Name}): gidiş {deal.CompletesOn:dd.MM.yyyy}");
                    if (deal.CompletesOn.Value.Date <= today.Date) { CompleteSale(deal); SigningNews(deal); return CommandResult.Success($"Confirmed — {sur} has joined {buyer.Name}."); }
                    SigningNews(deal);   // imza haberi: ertesi gün herkese
                    Post(seat, InboxKind.Transfer, $"Sale confirmed: {p.Name}", $"**{p.Name}** leaves for **{buyer.Name}** when the transfer window opens on **{deal.CompletesOn.Value:d MMMM}**.", bid != null ? BidLinkKey(bid) : null, playerId: p.Id);
                    return CommandResult.Success($"Confirmed — {sur} leaves on {deal.CompletesOn.Value.ToString("d MMMM", GameConfig.Culture)}.");
                }
                case 2:
                    if (DeadlineDay) return CommandResult.Fail("Deadline day — the window closes tonight: confirm the sale or cancel it.");   // pencerenin son günü erteleme yok
                    if (deal.DelaysLeft <= 0) return CommandResult.Fail($"{buyer.Name} will not wait any longer — confirm the sale or cancel it.");   // kalan hak menajere gösterilmez: hak bitince DELAY reddedilir
                    deal.DelaysLeft--;
                    deal.ConfirmOn = today.AddDays(Math.Max(1, MoraleModel.Pick(GameConfig.Current.TransferConfirmDelayDays, MoraleModel.Salt(ConfirmSeed(deal), 15, deal.DelaysLeft))));
                    CloseConfirmQuestion(deal);
                    GameLog.Event(today, $"satış ERTELENDİ ({club.Name} → {buyer.Name}, {p.Name}): soru {deal.ConfirmOn:dd.MM.yyyy}, kalan hak {deal.DelaysLeft}");
                    return CommandResult.Success($"Decision on {sur} delayed until {deal.ConfirmOn.Value.ToString("d MMMM", GameConfig.Culture)}.");
                case 3:
                    deal.Status = DealStatus.Cancelled; deal.CalledOff = true; deal.ConfirmOn = null;
                    CloseConfirmQuestion(deal);
                    if (bid != null) { bid.Status = BidStatus.Rejected; bid.ClosedOn = today; bid.ReplyOn = null; bid.Response = $"You called off the sale of {sur} to {buyer.Name}."; }
                    GameLog.Event(today, $"satış İPTAL ({club.Name} → {buyer.Name}, {p.Name}): menajer onay adımında vazgeçti; oyuncu kalıyor");
                    return CommandResult.Success($"Sale of {sur} cancelled.");
                default: return CommandResult.Fail("invalid answer");
            }
        }

        /// <summary>Kulüplere önerme (OfferToClubsCommand): kendi A takımı ya da U21 oyuncusu, istenen fiyatla (0 = piyasa değeri; €0,1M katı). İlgilenen kulüpler SaleOfferToClubsDays gün içinde yanıtlar
        /// (AiSaleOffers); aynı oyuncu SaleOfferToClubsCooldown günde bir önerilir; bonservisi anlaşılmış (satışı süren ya da onaylanmış) oyuncu önerilemez. Oyuncu transfer listesine girmez.</summary>
        private CommandResult OfferToClubs(int seat, OfferToClubsCommand cmd)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var p = World.GetPlayer(cmd.PlayerId); if (p == null || p.ClubId != club.Id) return CommandResult.Fail("Not your player.");
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return CommandResult.Fail("Opens when the draft is over.");
            string sur = Surname(p.Name); var today = World.Calendar.Today;
            { var ln = World.LoanLive(p.Id); if (ln != null) return CommandResult.Fail(ln.ToClubId == club.Id ? $"{sur} is here on loan from {World.GetClub(ln.FromClubId)?.Name} — he is not yours to sell." : $"{sur} has already agreed to go out on loan."); }
            var sold = World.Deals.FirstOrDefault(d => d.PlayerId == p.Id && d.Status == DealStatus.Agreed);
            if (sold != null) return CommandResult.Fail(sold.SalePending ? $"{sur}'s move to {World.GetClub(sold.BuyerClubId)?.Name} is being finalised." : $"{sur} has already been sold to {World.GetClub(sold.BuyerClubId)?.Name}.");
            if (DeadlineDay) return CommandResult.Fail("Deadline day — clubs have no time left to answer.");   // yanıtlar ertesi günden gelir: pencere kapanmış olur
            { var from = SaleAi.MarketOpensFrom(World); if (from.HasValue) return CommandResult.Fail($"The transfer window is closed — clubs will not make offers before {from.Value.ToString("d MMMM", GameConfig.Culture)}."); }
            int wait = GameConfig.Current.SaleOfferToClubsCooldown;
            if (p.OfferedOn.HasValue && (today.Date - p.OfferedOn.Value.Date).TotalDays < wait)
                return CommandResult.Fail($"{sur} was offered to clubs on {p.OfferedOn.Value:d MMMM} — he can be offered again on {p.OfferedOn.Value.AddDays(wait):d MMMM}.");
            long price = cmd.Price <= 0 ? p.Value : Money.RoundOffer(cmd.Price);
            p.OfferedOn = today; p.OfferPrice = price;
            GameLog.Event(today, $"kulüplere önerme ({club.Name}): {p.Name} {Money.Format(price)} (değer {Money.Format(p.Value)})");
            return CommandResult.Success($"{sur} offered to clubs at {Money.Format(price)}.");
        }

        /// <summary>Oyuncu kulüplere önerildi ve yanıtlar hâlâ geliyor mu (oyuncu sayfası ve sağ tık menüsü).</summary>
        public bool OfferPending(Player p) => p != null && p.OfferedOn.HasValue && (World.Calendar.Today.Date - p.OfferedOn.Value.Date).TotalDays <= SaleAi.OfferLastDay();
        /// <summary>Oyuncunun yeniden kulüplere önerilebileceği gün (bekleme sürüyorsa); önerilebiliyorsa null.</summary>
        public DateTime? OfferAgainOn(Player p)
        {
            if (p == null || !p.OfferedOn.HasValue) return null;
            var next = p.OfferedOn.Value.Date.AddDays(GameConfig.Current.SaleOfferToClubsCooldown);
            return next > World.Calendar.Today.Date ? next : (DateTime?)null;
        }
    }
}
