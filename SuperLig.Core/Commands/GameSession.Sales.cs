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
    /// Anlaşma (SaleAgreed): yönetim denetimi ve sözleşme görüşmesi yoktur — oyuncunun isteği yeniden sorulur (ClubAppeal.Willing), satış anlaşması kurulur (TransferDeal.Sale + BidId),
    /// oyuncu pencere açıksa o gün, değilse açılışta gider (CompleteSale: peşin bonservis kasaya, ek kalemler yükümlülüğe).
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
            World.Interests.RemoveAll(i => { var q = World.GetPlayer(i.PlayerId); return q == null || q.ClubId != i.SellerClubId; });   // oyuncu kulüpten ayrıldı
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || SeatAi[s]) continue;   // vekil oyuncu satmaz: menajer yokken teklif gelmez
                var club = World.GetHumanClub(s); if (club == null) continue;
                double myAppeal = double.NaN;
                foreach (var pid in club.PlayerIds.Concat(club.YouthPlayerIds).ToList())
                {
                    var p = World.GetPlayer(pid); if (p == null) continue;
                    if (World.Deals.Any(d => d.PlayerId == p.Id && (d.Status == DealStatus.Agreed || d.Sale && d.Status == DealStatus.Talks))) { World.Interests.RemoveAll(i => i.PlayerId == p.Id); foreach (var o in World.Bids.Where(b => b.PlayerId == p.Id && b.Returning)) o.ReplyOn = null; continue; }   // satışı anlaşıldı / başka kulüple imzaladı / yanıt bekleyen eski düzen teklif: bekleyen ilgiler ve geri dönüşler düşer
                    List<(Club club, double fit, long value)> list = null;
                    List<(Club club, double fit, long value)> Interested() => list ?? (list = SaleAi.Interested(World, p, stats ?? (stats = SaleAi.ClubStats(World))));

                    // 1) kulüplere önerme: yanıt günü gelen kulüpler
                    int since = p.OfferedOn.HasValue ? (int)(today.Date - p.OfferedOn.Value.Date).TotalDays : -1;
                    bool offering = since >= 0 && since <= lastDay;
                    if (offering && since >= 1)
                    {
                        foreach (var x in Interested())
                        {
                            if (SaleAi.OfferReplyDay(World, p, x.club, p.OfferedOn.Value) != since || !CanBid(x.club, p) || !ClubAppeal.Willing(World, p, x.club)) continue;
                            long ceiling = SaleAi.Ceiling(World, p, x.club, x.fit, x.value, listed: true);
                            if (ceiling >= p.OfferPrice * SaleAi.OfferTake(World, p, x.club, p.OfferedOn.Value)) OpenAiBid(x.club, club, p, ceiling, listed: true, cap: p.OfferPrice, source: "kulüplere önerme");
                            else GameLog.Event(today, $"kulüplere önerme ({club.Name}, {p.Name}): {x.club.Name} ilgilenmedi — tavan {Money.Format(ceiling)}, fiyat {Money.Format(p.OfferPrice)}");
                        }
                        if (since == lastDay && !World.Bids.Any(b => b.AiBuyer && b.PlayerId == p.Id && b.Opened.Date > p.OfferedOn.Value.Date))
                            Post(s, InboxKind.Transfer, $"No takers for {p.Name}", $"No club will pay **{Money.Format(p.OfferPrice)}** for **{p.Name}**.", playerId: p.Id);
                    }

                    // 2) listede: günde en çok bir kulüp ilgilenmeye başlar
                    if (p.TransferListed)
                    {
                        long ask = p.AskingPrice;   // 0 = fiyat yok: açılışı kulüp belirler
                        if (!(ask > 0 && ask > p.Value * c.SaleAskMaxPct / 100.0) && SaleAi.ListedRoll(World, p))   // fahiş fiyat: kimse aramaz
                            foreach (var x in Interested())
                            {
                                if (!CanBid(x.club, p) || InterestOf(x.club, p) != null || !ClubAppeal.Willing(World, p, x.club)) continue;   // oyuncunun gitmek istemeyeceği kulüp ilgilenmez
                                AddInterest(x.club, club, p, "transfer listesi");
                                break;
                            }
                    }
                    // 3) liste dışı: kulüp kendiliğinden ilgilenir (kulüplere önerilirken gelmez — kulüpler zaten yanıtlıyor)
                    else if (!offering)
                        for (int i = 0; i < slots; i++)
                        {
                            if (!SaleAi.ApproachRoll(World, p, i)) continue;
                            var l = Interested(); if (i >= l.Count) continue;
                            var x = l[i];
                            if (x.fit < c.SaleApproachMinFit || !CanBid(x.club, p) || InterestOf(x.club, p) != null) continue;
                            if (double.IsNaN(myAppeal)) myAppeal = ClubAppeal.Of(World, club);
                            if (ClubAppeal.Of(World, x.club) <= myAppeal || !ClubAppeal.Willing(World, p, x.club)) continue;
                            AddInterest(x.club, club, p, "liste dışı");
                        }

                    // 4) teklif günü gelen ilgiler: koşullar bugünkü durumla yeniden bakılır — tutuyorsa teklif, tutmuyorsa ilgi söner
                    foreach (var it in World.Interests.Where(i => i.PlayerId == p.Id && i.BidOn.Date <= today.Date).ToList())
                    {
                        World.Interests.Remove(it);
                        var buyer = World.GetClub(it.BuyerClubId); if (buyer == null || it.Loan) continue;
                        string why = null; double fit = 0; (double best, long value) st = default;
                        if (!(stats ?? (stats = SaleAi.ClubStats(World))).TryGetValue(buyer.Id, out st)) why = "kulüp alıcı değil";
                        else if ((fit = p.Ovr - st.best) < c.SaleFitLow || fit > c.SaleFitHigh || st.value < p.Value * c.SaleBuyerValueRatio) why = "uyum / kadro değeri tutmuyor";
                        else if (!CanBid(buyer, p)) why = "teklif getiremez (açık teklif ya da bekleme süresi)";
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
            var bid = new TransferBid { Id = World.Bids.Count + 1, PlayerId = p.Id, BuyerClubId = buyer.Id, SellerClubId = seller.Id, BuyerSeat = -1, SellerSeat = seller.Seat, Opened = today, Round = 1, Status = BidStatus.Sent, Ceiling = ceiling };
            bid.MaxRounds = SaleAi.Rounds(World, bid, p);
            World.Bids.Add(bid);
            SaleAi.Rival(World, bid);
            long target = SaleAi.OpenValue(World, bid, p, listed);
            if (cap > 0) target = Math.Min(target, cap);
            bid.Offer = SaleAi.BuildOffer(World, bid, p, target);
            bid.Response = $"{buyer.Name} offer {TransferAi.Describe(bid.Offer)} for {Surname(p.Name)}.";
            Ask(seller.Seat, InboxKind.Transfer, $"Offer for {p.Name} from {buyer.Name}",
                $"**{buyer.Name}** have made an offer for **{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}; market value {Money.Format(p.Value)}): **{TransferAi.Describe(bid.Offer)}**.\n\nOpen the offer to **accept**, **reject** or **negotiate**. The day will not advance until you answer.",
                AskBid + bid.Id, playerId: p.Id);
            GameLog.Event(today, $"satış teklifi — {source} ({buyer.Name} → {seller.Name}, {p.Name}): {TransferAi.Describe(bid.Offer)}; değer {Money.Format(p.Value)}, tavan {Money.Format(bid.Ceiling)}{(bid.Bumped ? " (rakip primli)" : "")}, yükseltme hakkı {bid.MaxRounds}; uyum {p.Ovr - buyer.Best11(World):+0.0;-0.0}");
            return bid;
        }

        /// <summary>İnsan satıcının yapay zekâ alıcıya yanıtı: 1 kabul → satış anlaşması · 2 ret · 3 karşı teklif (kulüp SaleReplyDays gün sonra yanıtlar; son teklife karşı teklif verilmez).
        /// Ligimizde oynamayan kulüple maç sayısı, gol ve yarışma başarısı ödemesi kararlaştırılamaz (o kulübün maçları oynatılmaz, kalem işlemez).</summary>
        private CommandResult RespondAiBid(TransferBid bid, TransferBidRespondCommand cmd, Player p, Club buyer, Club seller)
        {
            var today = World.Calendar.Today; string sur = Surname(p.Name);
            switch (cmd.Action)
            {
                case 1:
                    GameLog.Event(today, $"satış teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}): KABUL (menajer) {TransferAi.Describe(bid.Offer)}");
                    if (!SaleAgreed(bid, bid.Offer)) return CommandResult.Success($"Accepted — but {sur} does not want to join {buyer.Name}. He stays.");
                    return CommandResult.Success(p.ClubId == buyer.Id ? $"Accepted — {sur} has joined {buyer.Name}." : $"Accepted — {sur} leaves for {buyer.Name} when the window opens.");
                case 2:
                    bid.Status = BidStatus.Rejected; bid.ClosedOn = today; bid.Response = $"You turned down {buyer.Name}'s offer for {sur}.";
                    // düz ret: kulüp yükseltebiliyorsa (hak, tavan / yazılmış fiyat) SaleRejectReturnDays gün sonra biraz yükseltilmiş teklifle geri döner (AiBuyerReturn); o güne kadar ilgisi sürer (Wnt)
                    bid.ReplyOn = SaleAi.CanReturn(World, bid, p, p.TransferListed ? p.AskingPrice : 0) ? today.AddDays(SaleAi.ReturnDelay(World, bid, p)) : (DateTime?)null;
                    CloseBidQuestion(bid);
                    GameLog.Event(today, $"satış teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}): RET (menajer){(bid.ReplyOn.HasValue ? $" — kulüp {bid.ReplyOn:dd.MM.yyyy} günü yükseltilmiş teklifle dönecek" : " — kulüp dönmeyecek (son teklif / hak yok / üst sınırında)")}");
                    return CommandResult.Success($"Offer from {buyer.Name} rejected.");
                case 3:
                {
                    if (bid.Final) return CommandResult.Fail($"{buyer.Name}'s offer is final — accept it or reject it.");
                    string err = TransferAi.Normalize(cmd.Terms); if (err != null) return CommandResult.Fail(err);
                    if (!TrackedBuyer(buyer) && cmd.Terms.Items.Any(i => i.Kind == BidItemKind.AfterApps || i.Kind == BidItemKind.PerApp || i.Kind == BidItemKind.AfterGoals || i.Kind == BidItemKind.CompetitionBonus))
                        return CommandResult.Fail($"{buyer.Name} do not play in your league — appearance, goal and competition payments cannot be agreed with them.");
                    var ct = cmd.Terms.Clone();
                    bid.Previous = bid.Offer; bid.Counter = ct; bid.Status = BidStatus.Countered;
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
                    if (seat) Ask(bid.SellerSeat, InboxKind.Transfer, bid.Final ? $"{buyer.Name}: final offer for {p.Name}" : $"{buyer.Name} improve their offer for {p.Name}",
                        $"{bid.Response}\n\nOpen the offer to **accept**{(bid.Final ? " or **reject**" : ", **reject** or **negotiate**")}. The day will not advance until you answer.", AskBid + bid.Id, playerId: p.Id);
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
                       : World.Deals.Any(d => d.PlayerId == p.Id && d.Status == DealStatus.Agreed) ? "oyuncunun transferi anlaşıldı"
                       : !ClubAppeal.Willing(World, p, buyer) ? "oyuncu gitmek istemez"
                       : !SaleAi.Return(World, bid, p.TransferListed ? p.AskingPrice : 0) ? "yükseltemiyor (hak / tavan / yazılmış fiyat)" : null;
            if (why != null) { GameLog.Event(today, $"geri dönüş yok ({buyer.Name} → {seller.Name}, {p.Name}): {why}"); return; }
            bid.Status = BidStatus.Sent; bid.ClosedOn = null;
            Ask(bid.SellerSeat, InboxKind.Transfer, bid.Final ? $"{buyer.Name}: final offer for {p.Name}" : $"{buyer.Name} come back for {p.Name}",
                $"{bid.Response}\n\nOpen the offer to **accept**{(bid.Final ? " or **reject**" : ", **reject** or **negotiate**")}. The day will not advance until you answer.", AskBid + bid.Id, playerId: p.Id);
            GameLog.Event(today, $"geri dönüş ({buyer.Name} → {seller.Name}, {p.Name}; tur {bid.Round}{(bid.Final ? ", son" : "")}): {TransferAi.Describe(bid.Offer)} — maliyet {Money.Format(before)} → {Money.Format(TransferAi.CostOf(World, bid, p, bid.Offer))}, tavan {Money.Format(bid.Ceiling)}{(bid.Bumped ? " (rakip primli)" : "")}");
        }

        /// <summary>Yapay zekâ alıcıyla anlaşma: oyuncunun isteği yeniden sorulur (ClubAppeal.Willing) — gitmek istemiyorsa teklif Refused olur (false). İstiyorsa şartlar kesinleşir, satış anlaşması kurulur
        /// (TransferDeal.Sale, BidId; Fee = peşin bonservis), oyuncunun öteki teklifleri ve insan kulüpleriyle süren sözleşme görüşmeleri düşer; pencere açıksa satış o an tamamlanır.</summary>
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
            bid.Status = BidStatus.Accepted; bid.Agreed = terms.Clone(); bid.ClosedOn = today;
            string what = TransferAi.Describe(bid.Agreed);
            bid.Response = $"Fee agreed with {buyer.Name} for {Surname(p.Name)}: {what}.";
            var tw = World.Calendar.TransferWindow(today);
            var deal = new TransferDeal { Id = World.Deals.Count + 1, Sale = true, PlayerId = p.Id, Seat = bid.SellerSeat, BuyerClubId = buyer.Id, SellerClubId = seller.Id, Fee = bid.Agreed.Fee, Wage = p.Wage, Opened = today,
                                          Status = DealStatus.Agreed, AgreedOn = today, BidId = bid.Id, CompletesOn = tw.open ? today : (tw.opens ?? today) };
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
            GameLog.Event(today, $"satış ANLAŞMA ({seller.Name} → {buyer.Name}, {p.Name}): {what}; gidiş {deal.CompletesOn:dd.MM.yyyy}");
            if (deal.CompletesOn.Value.Date <= today.Date) CompleteSale(deal);
            else if (seat) Post(bid.SellerSeat, InboxKind.Transfer, $"{p.Name}: sale agreed with {buyer.Name}", $"**{buyer.Name}** sign **{p.Name}** for **{what}**. He leaves when the transfer window opens on **{deal.CompletesOn.Value:d MMMM}**.", BidLinkKey(bid), playerId: p.Id);
            return true;
        }

        /// <summary>Kulüplere önerme (OfferToClubsCommand): kendi A takımı ya da U21 oyuncusu, istenen fiyatla (0 = piyasa değeri; €0,1M katı). İlgilenen kulüpler SaleOfferToClubsDays gün içinde yanıtlar
        /// (AiSaleOffers); aynı oyuncu SaleOfferToClubsCooldown günde bir önerilir; satışı anlaşılmış oyuncu önerilemez. Oyuncu transfer listesine girmez.</summary>
        private CommandResult OfferToClubs(int seat, OfferToClubsCommand cmd)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var p = World.GetPlayer(cmd.PlayerId); if (p == null || p.ClubId != club.Id) return CommandResult.Fail("Not your player.");
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return CommandResult.Fail("Opens when the draft is over.");
            string sur = Surname(p.Name); var today = World.Calendar.Today;
            var sold = World.Deals.FirstOrDefault(d => d.PlayerId == p.Id && d.Status == DealStatus.Agreed);
            if (sold != null) return CommandResult.Fail($"{sur} has already been sold to {World.GetClub(sold.BuyerClubId)?.Name}.");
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
